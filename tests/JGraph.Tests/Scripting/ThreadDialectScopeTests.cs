using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using Xunit;

namespace JGraph.Tests.Scripting;

/// <summary>
/// Open item 328 (ADR 0412): <see cref="JgsRunningDialect.ThreadIsMatlab"/> no longer outlives the session
/// that set it. A thread whose MATLAB session has ended reads JGS outside a body, so a builtin a C#
/// caller reaches there answers as JGS; a live session, a session's host calls (the workspace listing,
/// a component's call of a builtin) and nested sessions of both dialects keep their answers.
/// <c>realsqrt(-1)</c> is the probe: MATLAB code is refused as <c>MATLAB:realsqrt:complexResult</c>, JGS
/// code in JGS's words with no identifier.
/// </summary>
[Collection("JG facade")]
public sealed class ThreadDialectScopeTests : IDisposable
{
    private const string MatlabRefusal = "MATLAB:realsqrt:complexResult";

    public ThreadDialectScopeTests()
    {
        JG.Reset();
        _ = new JgsRunningDialect(JgsDialect.Jgs); // start from a thread that reads JGS, whatever ran here before
    }

    public void Dispose()
    {
        _ = new JgsRunningDialect(JgsDialect.Jgs);
        JG.Reset();
        GC.SuppressFinalize(this);
    }

    private static ScriptContext Context() => new(new RecordingScriptOutput(), (_, _) => { });

    /// <summary>
    /// Waits for a session's work on this thread: what a thread reads is the question here, and an
    /// await may come back on another of the runner's threads.
    /// </summary>
    private static T Wait<T>(Task<T> task) => task.GetAwaiter().GetResult();

    private static void Wait(ValueTask task) => task.AsTask().GetAwaiter().GetResult();

    /// <summary>What <c>realsqrt(-1)</c> called from C# through <paramref name="workspace"/>'s builtin says: the identifier, or "" for JGS's words.</summary>
    private static string RealsqrtOfMinusOne(JgsEnvironment workspace)
    {
        Assert.True(workspace.TryGet("realsqrt", out JgsValue realsqrt));
        JgsRuntimeException refusal = Assert.Throws<JgsRuntimeException>(
            () => realsqrt.AsCallable.Call([JgsValue.Number(-1)], 0, 0));
        return refusal.Identifier;
    }

    [Fact]
    public void AThreadWhoseMatlabRunEndedCallsABuiltinAsJgs()
    {
        ScriptRunResult result = JgsRunner.Run("x = realsqrt(4);", Context(), default, sourceId: "", hook: null, JgsDialect.Matlab);
        Assert.True(result.Success, result.Message);

        // The run's session is over: the thread that ran it reads JGS, and the run's own builtin, called
        // from C#, answers as JGS. Before ADR 0412 the thread read MATLAB from then on.
        Assert.False(JgsRunningDialect.ThreadIsMatlab);
        JgsEnvironment ended = Assert.IsType<JgsEnvironment>(JgsRunner.LastCompletedRun);
        Assert.Equal(string.Empty, RealsqrtOfMinusOne(ended));
    }

    [Fact]
    public void ALiveSessionKeepsItsDialectUntilItIsDisposed()
    {
        var session = new JgsReplSession(Context(), JgsDialect.Matlab, "MATLAB");
        bool disposed = false;
        try
        {
            // The thread that built the session reads it, as the app's UI thread reads its prompt session.
            Assert.True(JgsRunningDialect.ThreadIsMatlab);
            Assert.False(JgsRunningDialect.ThreadRunsMatlab); // no MATLAB code is running here (ADR 0362)
            Assert.Equal(MatlabRefusal, RealsqrtOfMinusOne(session.Workspace));

            ScriptRunResult ran = Wait(session.ExecuteAsync("y = 2;", "", default));
            Assert.True(ran.Success, ran.Message);
            Assert.Equal(MatlabRefusal, RealsqrtOfMinusOne(session.Workspace));

            Wait(session.DisposeAsync());
            disposed = true;

            // The session is gone: this thread, and the script thread its statement ran on, read JGS.
            Assert.False(JgsRunningDialect.ThreadIsMatlab);
            Assert.Equal(string.Empty, RealsqrtOfMinusOne(session.Workspace));
        }
        finally
        {
            if (!disposed)
            {
                Wait(session.DisposeAsync());
            }
        }
    }

    [Fact]
    public void TheWorkspaceListingReadsItsSessionsDialectAfterAnotherSessionWasBuilt()
    {
        var session = new JgsReplSession(Context(), JgsDialect.Matlab, "MATLAB");
        try
        {
            ScriptRunResult ran = Wait(session.ExecuteAsync("c = {containers.Map()};", "", default));
            Assert.True(ran.Success, ran.Message);
            string shown = Assert.Single(session.GetVariables(), static v => v.Name == "c").DisplayValue;

            // A JGS session built on the thread since: the listing still shows the MATLAB session's display,
            // where host code outside it now reads JGS and shows the cell another way.
            JgsRunningDialect other = new(JgsDialect.Jgs);
            Assert.False(JgsRunningDialect.ThreadIsMatlab);
            Assert.Equal(shown, Assert.Single(session.GetVariables(), static v => v.Name == "c").DisplayValue);
            Assert.False(JgsRunningDialect.ThreadIsMatlab); // the listing gives the thread back what it read

            Assert.True(session.Workspace.TryGet("c", out JgsValue c));
            Assert.NotEqual(shown, ScriptVariable.Truncate(c.Display()));

            other.End(); // the thread reads the live MATLAB session again
            Assert.True(JgsRunningDialect.ThreadIsMatlab);
        }
        finally
        {
            Wait(session.DisposeAsync());
        }
    }

    [Fact]
    public void AComponentsCallOfABuiltinAnswersInTheComponentsDialect()
    {
        // A deployed component's session (MATLAB), and a JGS session built on the same thread after it:
        // the client's feval of a builtin answers in the component's dialect, not the last one built.
        var component = new JgsReplSession(Context(), JgsDialect.Matlab, "MATLAB");
        try
        {
            JgsRunningDialect other = new(JgsDialect.Jgs);
            JgsRuntimeException refusal = Assert.Throws<JgsRuntimeException>(
                () => component.CallFunction("realsqrt", [JgsValue.Number(-1)], 1, default));
            Assert.Equal(MatlabRefusal, refusal.Identifier);
            Assert.False(JgsRunningDialect.ThreadIsMatlab); // the call gives the thread back what it read

            JgsValue[] answer = component.CallFunction("realsqrt", [JgsValue.Number(9)], 1, default);
            Assert.Equal(3.0, answer[0].AsNumber);
            other.End();
        }
        finally
        {
            Wait(component.DisposeAsync());
        }

        // And the JGS dialect's own component answers as JGS whatever MATLAB session was built after it.
        var jgs = new JgsReplSession(Context(), JgsDialect.Jgs, "JGS");
        try
        {
            JgsRunningDialect matlab = new(JgsDialect.Matlab);
            JgsRuntimeException refusal = Assert.Throws<JgsRuntimeException>(
                () => jgs.CallFunction("realsqrt", [JgsValue.Number(-1)], 1, default));
            Assert.Equal(string.Empty, refusal.Identifier);
            matlab.End();
        }
        finally
        {
            Wait(jgs.DisposeAsync());
        }
    }

    [Fact]
    public void SessionsBuiltOneAfterAnotherHandTheThreadBackWhenTheyEnd()
    {
        JgsRunningDialect matlab = new(JgsDialect.Matlab);
        Assert.True(JgsRunningDialect.ThreadIsMatlab);

        JgsRunningDialect jgs = new(JgsDialect.Jgs);
        Assert.False(JgsRunningDialect.ThreadIsMatlab);

        jgs.End(); // the MATLAB session built before it is alive: the thread reads it again
        Assert.True(JgsRunningDialect.ThreadIsMatlab);

        matlab.End();
        Assert.False(JgsRunningDialect.ThreadIsMatlab);

        // Ended out of order: the later session still holds the thread, and reads JGS once it ends too.
        JgsRunningDialect first = new(JgsDialect.Matlab);
        JgsRunningDialect second = new(JgsDialect.Matlab);
        first.End();
        Assert.True(JgsRunningDialect.ThreadIsMatlab);
        second.End();
        Assert.False(JgsRunningDialect.ThreadIsMatlab);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASessionBuiltAndRunInsideAnotherSessionsCodeLeavesThatCodesDialect(bool outerIsMatlab)
    {
        JgsDialect outer = outerIsMatlab ? JgsDialect.Matlab : JgsDialect.Jgs;
        JgsDialect inner = outerIsMatlab ? JgsDialect.Jgs : JgsDialect.Matlab;
        bool? innerRead = null;
        bool? afterBuild = null;
        bool? afterInnerRun = null;
        bool? afterInnerEnd = null;

        JgsEnvironment outerWorkspace = JgsBuiltins.CreateGlobals(new JGraphScriptGlobals(Context()), default, outer);
        var outerInterpreter = new Interpreter(outerWorkspace, default, dialect: outer);
        outerWorkspace.Builtins.Register("nested_12h", JgsValue.Function(new BuiltinFunction("nested_12h", (_, _, _) =>
        {
            // A session made by running code: building it leaves the code's dialect alone.
            JgsEnvironment innerWorkspace = JgsBuiltins.CreateGlobals(new JGraphScriptGlobals(Context()), default, inner);
            var innerInterpreter = new Interpreter(innerWorkspace, default, dialect: inner);
            afterBuild = JgsRunningDialect.ThreadIsMatlab;
            innerWorkspace.Builtins.Register("probe_12h", JgsValue.Function(new BuiltinFunction("probe_12h", (_, _, _) =>
            {
                innerRead = JgsRunningDialect.ThreadIsMatlab;
                return JgsValue.Number(1);
            })));
            innerInterpreter.Run(Parser.Parse(inner.IsMatlab ? "q = probe_12h();" : "let q = probe_12h();", string.Empty, inner));
            afterInnerRun = JgsRunningDialect.ThreadIsMatlab;
            innerInterpreter.RunningDialect.End();
            afterInnerEnd = JgsRunningDialect.ThreadIsMatlab;
            return JgsValue.Bool(JgsRunningDialect.ThreadIsMatlab);
        })));

        outerInterpreter.Run(Parser.Parse(outer.IsMatlab ? "r = nested_12h();" : "let r = nested_12h();", string.Empty, outer));

        Assert.Equal(inner.IsMatlab, innerRead);
        Assert.Equal(outer.IsMatlab, afterBuild);
        Assert.Equal(outer.IsMatlab, afterInnerRun);
        Assert.Equal(outer.IsMatlab, afterInnerEnd);
        Assert.True(outerWorkspace.TryGet("r", out JgsValue r));
        Assert.Equal(outer.IsMatlab, r.IsTruthy);

        // Outside the outer run the thread reads the outer session, alive, and JGS once it ends.
        Assert.Equal(outer.IsMatlab, JgsRunningDialect.ThreadIsMatlab);
        outerInterpreter.RunningDialect.End();
        Assert.False(JgsRunningDialect.ThreadIsMatlab);
    }

    [Fact]
    public void CodeOfAnEndedSessionStillRunsInItsOwnDialect()
    {
        // A callback of a session that has ended (a figure's, a timer's) is code: its body reads its dialect.
        JgsEnvironment workspace = JgsBuiltins.CreateGlobals(new JGraphScriptGlobals(Context()), default, JgsDialect.Matlab);
        var interpreter = new Interpreter(workspace, default, dialect: JgsDialect.Matlab);
        bool? inside = null;
        workspace.Builtins.Register("probe_12h", JgsValue.Function(new BuiltinFunction("probe_12h", (_, _, _) =>
        {
            inside = JgsRunningDialect.ThreadIsMatlab;
            return JgsValue.Number(1);
        })));
        interpreter.RunningDialect.End();
        Assert.False(JgsRunningDialect.ThreadIsMatlab);

        interpreter.Run(Parser.Parse("q = probe_12h();", string.Empty, JgsDialect.Matlab));
        Assert.True(inside);
        Assert.False(JgsRunningDialect.ThreadIsMatlab);
    }
}
