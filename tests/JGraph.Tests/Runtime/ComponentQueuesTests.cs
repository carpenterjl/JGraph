using System.Reflection;
using JGraph.Api;
using JGraph.Deploy;
using JGraph.Devices.Simulation;
using JGraph.Runtime;
using JGraph.Scripting;
using JGraph.Scripting.Jgs.Net;
using JGraph.Tests.Scripting;
using Xunit;

namespace JGraph.Tests.Runtime;

/// <summary>
/// .NET's events and a device's callbacks per deployed component (open item 179, ADR 0388): two
/// components in one process each listen to a .NET object raising its event from another thread and
/// hold a simulated serial port whose bytes arrive from another thread. Each callback runs in the
/// component that set it up, whichever is live, or none, when it fires. A callback says where it ran
/// by the number of figures it sees, which is its component's own (one in a, two in b, K4).
/// No real port, socket or window is opened: the port is <c>jgraph.internal.devicesim</c>'s.
/// </summary>
[Collection("JG facade")]
public sealed class ComponentQueuesTests : IDisposable
{
    private static readonly string NetAssembly = Path.Combine(
        AppContext.BaseDirectory, "MatlabParity", "fixtures", "interop", "JGraph.Interop.TestAssembly.dll");

    private readonly RecordingScriptOutput _output = new();
    private readonly string _root =
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jgraph-k179-" + Guid.NewGuid().ToString("N"))).FullName;

    private readonly string _key = "k179." + Guid.NewGuid().ToString("N");
    private readonly string? _cacheBefore = Environment.GetEnvironmentVariable("MCR_CACHE_ROOT");

    public ComponentQueuesTests()
    {
        JG.Reset();
        Environment.SetEnvironmentVariable("MCR_CACHE_ROOT", Path.Combine(_root, "cache"));
        Assert.True(JgRuntime.Initialize(RuntimeOptions.None, _output), "a runtime was left running");
    }

    public void Dispose()
    {
        JgRuntime.Terminate();
        foreach (string tag in new[] { "A", "B" })
        {
            AppDomain.CurrentDomain.SetData(_key + tag + "|key", null);
        }

        Environment.SetEnvironmentVariable("MCR_CACHE_ROOT", _cacheBefore);
        JG.Reset();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is not worth failing a test over.
        }
    }

    /// <summary>
    /// A component of one function, k179: 'setup' makes its figures, listens to a .NET publisher it
    /// hands the test through the application domain's data, and opens a simulated serial port with
    /// a callback on every byte; 'wait' pauses. Each callback prints its component, what it heard and
    /// the figures it sees.
    /// </summary>
    private const string Source = """
        function out = k179(op, a1, a2, a3)
        global K179TAG
        persistent keep
        switch op
            case 'setup'
                K179TAG = a1;
                for k = 1:a2
                    figure('Visible', 'off');
                end
                NET.addAssembly(a3);
                p = JGTest.Publisher();
                lh = addlistener(p, 'Custom', @(s, e) heard(sprintf('net%g', e.Value)));
                System.AppDomain.CurrentDomain.SetData([a1 '|key'], p);
                jgraph.internal.devicesim('COM20');
                s = serialport('COM20', 9600);
                configureCallback(s, 'byte', 1, @(src, ~) heard(sprintf('dev%d', read(src, 1, 'uint8'))));
                keep = {p, lh, s};
                out = 'ready';
            case 'wait'
                pause(a1);
                out = 'waited';
            case 'figures'
                out = mat2str(numel(findall(groot, 'Type', 'figure')));
        end
        end

        function heard(what)
        global K179TAG
        fprintf('k179 %s %s figs=%d\n', K179TAG, what, numel(findall(groot, 'Type', 'figure')));
        end
        """;

    /// <summary>Builds a library archive of one file whose one public function is its name.</summary>
    private string Library(string component)
    {
        string source = Directory.CreateDirectory(Path.Combine(_root, "src_" + component)).FullName;
        string path = Path.Combine(source, "k179.m");
        File.WriteAllText(path, Source.ReplaceLineEndings("\n"));
        var build = new CtfBuild
        {
            ComponentName = component,
            TargetType = CtfTargetType.DotNetAssembly,
            Files = [(path, component + "/k179.m")],
            MatlabPath = [component],
            PublicFunctions = [new CtfFunction("k179", component + "/k179.m", [], [])],
            RuntimeOptions = [],
        };
        string archive = Path.Combine(_root, component + ".ctf");
        CtfArchiveWriter.Write(archive, build);
        return archive;
    }

    private static string Op(Component component, string op, params RuntimeValue[] args) =>
        Assert.IsType<RuntimeChar>(Assert.Single(component.Call("k179", 1, [RuntimeValue.Text(op), .. args]))).Characters;

    /// <summary>A component set up with its tag and figure count; answers its publisher and its simulated port's line.</summary>
    private (object Publisher, IPeerLink Line) SetUp(Component component, string tag, int figures)
    {
        // The component prints its tag (this test's key and the letter) and stores its publisher under it.
        Assert.Equal("ready", Op(component, "setup", RuntimeValue.Text(_key + tag), RuntimeValue.Scalar(figures), RuntimeValue.Text(NetAssembly)));
        object publisher = AppDomain.CurrentDomain.GetData(_key + tag + "|key") ?? throw new InvalidOperationException("no publisher");
        SimulatedLine line = component.RunOnEngine(session => session.Interpreter.Host!.Devices.SimulatedFor("COM20")!).GetAwaiter().GetResult();
        return (publisher, line);
    }

    /// <summary>Raises the publisher's Custom event with <paramref name="value"/>, from a thread of the test's.</summary>
    private static void RaiseElsewhere(object publisher, double value) =>
        Task.Run(() => publisher.GetType().GetMethod("RaiseCustom", BindingFlags.Public | BindingFlags.Instance)!
            .Invoke(publisher, [value, "k179"])).GetAwaiter().GetResult();

    /// <summary>Sends one byte from the simulated port's far end, from a thread of the test's.</summary>
    private static void SendElsewhere(IPeerLink line, byte value) =>
        Task.Run(() => line.Send([value])).GetAwaiter().GetResult();

    /// <summary>The output so far, read while the engine thread may be writing it.</summary>
    private string Text()
    {
        while (true)
        {
            try
            {
                return _output.NormalText.Replace("\r", string.Empty);
            }
            catch (InvalidOperationException)
            {
                // The engine thread wrote a line while it was read.
            }
        }
    }

    /// <summary>Waits, making no call, until every one of <paramref name="lines"/> has been printed.</summary>
    private void AwaitLines(params string[] lines)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            string text = Text();
            if (lines.All(line => text.Contains(line + "\n", StringComparison.Ordinal)))
            {
                return;
            }

            Thread.Sleep(20);
        }

        Assert.Fail("Not printed: " + string.Join(", ", lines.Where(line => !Text().Contains(line + "\n", StringComparison.Ordinal)))
            + "\nOutput:\n" + Text());
    }

    /// <summary>Lets the engine finish what was queued before, making no component live.</summary>
    private static void Settle() => JgRuntime.Engine(RuntimeOptions.None).Run(static () => 0).GetAwaiter().GetResult();

    [Fact]
    public void K179_AnEventAndADeviceCallbackBetweenCalls_RunInTheirOwnComponent_WhicheverIsLive()
    {
        using Component a = Component.Open(Library("K179A"));
        using Component b = Component.Open(Library("K179B"));
        (object pubA, IPeerLink lineA) = SetUp(a, "A", 1);
        (object pubB, IPeerLink lineB) = SetUp(b, "B", 2);
        string tagA = _key + "A";
        string tagB = _key + "B";

        // b is live: a's event and a's byte run in a, with no call made.
        Assert.Equal("2", Op(b, "figures"));
        RaiseElsewhere(pubA, 1);
        SendElsewhere(lineA, 7);
        AwaitLines($"k179 {tagA} net1 figs=1", $"k179 {tagA} dev7 figs=1");

        // a's while a is live (the drain made it so), then b's while a is.
        Assert.Equal("1", Op(a, "figures"));
        RaiseElsewhere(pubA, 2);
        SendElsewhere(lineA, 8);
        AwaitLines($"k179 {tagA} net2 figs=1", $"k179 {tagA} dev8 figs=1");
        Assert.Equal("1", Op(a, "figures"));
        RaiseElsewhere(pubB, 3);
        SendElsewhere(lineB, 9);
        AwaitLines($"k179 {tagB} net3 figs=2", $"k179 {tagB} dev9 figs=2");

        // Neither live: a third component of its own opened and closed leaves the process fresh.
        using (Component c = Component.Open(Library("K179C"), ownSession: true))
        {
            Assert.Equal("0", Op(c, "figures"));
        }

        Settle();
        RaiseElsewhere(pubA, 4);
        RaiseElsewhere(pubB, 5);
        SendElsewhere(lineB, 10);
        SendElsewhere(lineA, 11);
        AwaitLines($"k179 {tagA} net4 figs=1", $"k179 {tagB} net5 figs=2", $"k179 {tagB} dev10 figs=2", $"k179 {tagA} dev11 figs=1");

        // Nothing ran in the wrong component, and each component's figures are still its own.
        Assert.All(Text().Split('\n').Where(l => l.StartsWith("k179 ", StringComparison.Ordinal)), line =>
            Assert.EndsWith(line.Contains(tagA, StringComparison.Ordinal) ? "figs=1" : "figs=2", line, StringComparison.Ordinal));
        Assert.Equal(("1", "2"), (Op(a, "figures"), Op(b, "figures")));
    }

    [Fact]
    public async Task K179_DuringOneComponentsPause_OnlyItsOwnCallbacksRun_TheOthersWaitForTheirComponent()
    {
        using Component a = Component.Open(Library("K179A"));
        using Component b = Component.Open(Library("K179B"));
        (object pubA, IPeerLink lineA) = SetUp(a, "A", 1);
        (object pubB, IPeerLink lineB) = SetUp(b, "B", 2);
        string tagA = _key + "A";
        string tagB = _key + "B";

        // a pauses in a call; b's event and byte arrive during it, and so do a's.
        Task<string> waiting = Task.Run(() => Op(a, "wait", RuntimeValue.Scalar(1.5)));
        await Task.Delay(400);
        Assert.False(waiting.IsCompleted);
        RaiseElsewhere(pubB, 1);
        SendElsewhere(lineB, 2);
        RaiseElsewhere(pubA, 3);
        SendElsewhere(lineA, 4);

        // a's run inside a's pause; b's do not run there, in a's state, but once a's call is over, in b's.
        AwaitLines($"k179 {tagA} net3 figs=1", $"k179 {tagA} dev4 figs=1");
        Assert.False(waiting.IsCompleted, "the pause ended before a's own callbacks were seen");
        Assert.DoesNotContain($"k179 {tagB} ", Text(), StringComparison.Ordinal);
        Assert.Equal("waited", await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        AwaitLines($"k179 {tagB} net1 figs=2", $"k179 {tagB} dev2 figs=2");
    }

    [Fact]
    public async Task K179_AnEndedComponentsQueuedDelegate_ReleasesItsThreadWithAnError()
    {
        // The queue is the engine thread's until a component is made live: one of a component's own,
        // abandoned when the component ends, answers a waiting delegate's thread with an error.
        NetCallbackQueue queue = await JgRuntime.Engine(RuntimeOptions.None).Run(NetCallbackQueue.ForCurrentThread);
        Task<object?> called = Task.Run(() => queue.Call(() => 1.0, "a test delegate"));
        await Task.Delay(100);
        Assert.False(called.IsCompleted);
        await JgRuntime.Engine(RuntimeOptions.None).Run(static () =>
        {
            JGraph.Scripting.Jgs.JgsProcessState.AbandonLiveQueues();
            return 0;
        });
        InvalidOperationException ended = await Assert.ThrowsAsync<InvalidOperationException>(() => called.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("has ended", ended.Message, StringComparison.Ordinal);
    }
}
