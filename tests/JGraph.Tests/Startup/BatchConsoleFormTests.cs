using JGraph.Api;
using JGraph.Scripting;
using JGraph.Scripting.Jgs;
using JGraph.Scripting.Startup;
using JGraph.Tests.Scripting;
using Xunit;

namespace JGraph.Tests.Startup;

/// <summary>
/// What <c>jgraph -batch</c> prints as R2025b's <c>matlab -batch</c> does (open item 357, ADR 0391, measured): an
/// uncaught error from MATLAB code as its report, a warning from MATLAB code on standard output with its backtrace,
/// wrapped at the 180-column console; and the console's size. JGS code keeps its own forms (ADR 0172).
/// </summary>
[Collection("JG facade")]
public class BatchConsoleFormTests : IDisposable
{
    private static readonly IScriptEngine[] Engines = { new JgsScriptEngine() };

    private readonly RecordingScriptOutput _output = new();
    private readonly string _directory =
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "jgraph-batch357-" + Guid.NewGuid().ToString("N"))).FullName;

    public BatchConsoleFormTests() => JG.Reset();

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        JG.Reset();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    [Fact]
    public async Task UncaughtErrorInMatlabCode_IsPrintedAsItsReport()
    {
        File.WriteAllText(Path.Combine(_directory, "b357err.m"), "disp('before')\nx = [1 2 3];\ny = x(5);\n");

        int code = await RunAsync("b357err");

        Assert.Equal(StartupExitCodes.ScriptError, code);
        Assert.Equal(
            "Index exceeds the number of array elements. Index must not exceed 3.\n\nError in b357err (line 3)\ny = x(5);\n    ^^^^",
            _output.Errors[0].ReplaceLineEndings("\n"));
        Assert.StartsWith("jgraph: script failed", _output.Errors[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ErrorRaisedInAFunction_HeadsTheReportWithIt()
    {
        File.WriteAllText(Path.Combine(_directory, "b357fn.m"),
            "function b357fn()\nb357inner(3);\nend\n\nfunction b357inner(n)\nerror('my:id', 'Inner failure %d', n);\nend\n");

        await RunAsync("b357fn");

        Assert.Equal(
            "Error using b357fn>b357inner (line 6)\nInner failure 3\n\nError in b357fn (line 2)\nb357inner(3);\n^^^^^^^^^^^^",
            _output.Errors[0].ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ErrorInTheJgsCommand_KeepsItsDiagnostic()
    {
        int code = await RunAsync("disp(nowhere)");

        Assert.Equal(StartupExitCodes.ScriptError, code);
        Assert.Contains("'nowhere' is not defined", _output.ErrorText);
        Assert.DoesNotContain("Error in", _output.ErrorText);
    }

    [Fact]
    public async Task WarningFromMatlabCode_GoesToStandardOutputWithItsBacktrace()
    {
        File.WriteAllText(Path.Combine(_directory, "b357warn.m"),
            "warning('my:w', 'A short warning %d', 7);\nb357help();\nwarning('off', 'backtrace');\nwarning('no trace');\n");
        File.WriteAllText(Path.Combine(_directory, "b357help.m"), "function b357help()\nwarning('From a function');\nend\n");

        int code = await RunAsync("b357warn");

        Assert.Equal(StartupExitCodes.Success, code);
        Assert.Equal(
            "Warning: A short warning 7\n> In b357warn (line 1)\nWarning: From a function\n> In b357help (line 2)\nIn b357warn (line 2)\nWarning: no trace\n",
            _output.NormalText.ReplaceLineEndings("\n"));
        Assert.Empty(_output.Errors);
    }

    [Fact]
    public async Task LongWarning_WrapsAtTheConsoleWidthWithItsPrefixCounted()
    {
        // R2025b keeps "Warning: " + 166 a's + " bbb" (179 characters) on a line and breaks one more (measured).
        File.WriteAllText(Path.Combine(_directory, "b357wrap.m"),
            "warning('off', 'backtrace');\nwarning([repmat('a', 1, 166) ' bbb']);\nwarning([repmat('a', 1, 167) ' bbb']);\n");

        await RunAsync("b357wrap");

        string[] lines = _output.NormalText.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal(179, lines[0].Length);
        Assert.Equal("Warning: " + new string('a', 167), lines[1]);
        Assert.Equal("bbb", lines[2]);
    }

    [Fact]
    public async Task WarningFromJgsCode_KeepsItsOwnForm()
    {
        int code = await RunAsync("warning('from jgs')");

        Assert.Equal(StartupExitCodes.Success, code);
        Assert.Contains("Warning: from jgs", _output.ErrorText);
        Assert.DoesNotContain("Warning", _output.NormalText);
    }

    [Fact]
    public async Task CommandWindowSize_IsTheBatchConsoles()
    {
        File.WriteAllText(Path.Combine(_directory, "b357size.m"),
            "disp(mat2str(get(0, 'CommandWindowSize')))\ndisp(mat2str(matlab.desktop.commandwindow.size))\n");

        await RunAsync("b357size");

        Assert.Equal("[180 45]\n[180 45]\n", _output.NormalText.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void CommandWindowSize_OfAHostWithNoConsoleIsTheDeployedDefault()
    {
        var output = new RecordingScriptOutput();
        var context = new ScriptContext(output, static (_, _) => { }, _directory);
        ScriptRunResult result = JgsRunner.Run(
            "disp(mat2str(matlab.desktop.commandwindow.size()))", context, default, sourceId: "", hook: null, JgsDialect.Matlab);

        Assert.True(result.Success, result.Message);
        Assert.Equal("[80 25]\n", output.NormalText.ReplaceLineEndings("\n"));
    }

    private Task<int> RunAsync(string statement) =>
        BatchRunner.RunAsync(
            new StartupOptions(StartupMode.Batch, statement, StartDirectory: _directory),
            Engines,
            _output,
            static (_, _) => { });
}
