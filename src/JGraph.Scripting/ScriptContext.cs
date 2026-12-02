using JGraph.Core.Model;

namespace JGraph.Scripting;

/// <summary>
/// The host services a script may use while it runs: where to write output, how to display a finished
/// figure, and the directory that relative file paths (e.g. <c>readcsv("data.csv")</c>) resolve against.
/// The engine passes this to the script's globals. The two callbacks are invoked from the engine's
/// background thread, so a UI host must marshal them onto its dispatcher.
/// </summary>
public sealed class ScriptContext
{
    /// <summary>Creates a context.</summary>
    /// <param name="output">Where script output is written.</param>
    /// <param name="showFigure">Invoked when the script calls <c>show()</c>, with the figure's number
    /// (1-based, MATLAB-style) and the figure to display.</param>
    /// <param name="workingDirectory">Base directory for relative file paths, or null to use the process directory.</param>
    public ScriptContext(IScriptOutput output, Action<int, FigureModel> showFigure, string? workingDirectory = null)
        : this(output, showFigure, workingDirectory, resolvePath: null)
    {
    }

    /// <summary>Creates a context whose relative file paths resolve through a workspace resolver.</summary>
    /// <param name="output">Where script output is written.</param>
    /// <param name="showFigure">Invoked when the script calls <c>show()</c>, with the figure's number
    /// (1-based, MATLAB-style) and the figure to display.</param>
    /// <param name="workingDirectory">Fallback base directory when <paramref name="resolvePath"/> is null.</param>
    /// <param name="resolvePath">Maps a script-supplied path to the path to open (e.g. probing the
    /// script's directory then the workspace root), or null to use <paramref name="workingDirectory"/>.</param>
    /// <param name="figureFiles">Figure save/load/export services, or null when the host offers none
    /// (the corresponding builtins then fail with a clear message).</param>
    /// <param name="audio">Audio playback for <c>sound(y, fs)</c>, or null when the host offers none
    /// (the builtin then fails with a clear message).</param>
    /// <param name="closeFigure">Invoked when the script calls <c>close</c>, with the figure's number,
    /// so the host can close the window it opened. Null when the host shows figures somewhere that
    /// cannot be closed (batch runs, tests).</param>
    public ScriptContext(
        IScriptOutput output,
        Action<int, FigureModel> showFigure,
        string? workingDirectory,
        Func<string, string>? resolvePath,
        IScriptFigureFiles? figureFiles = null,
        IScriptAudio? audio = null,
        Action<int>? closeFigure = null)
    {
        Output = output ?? throw new ArgumentNullException(nameof(output));
        ShowFigure = showFigure ?? throw new ArgumentNullException(nameof(showFigure));
        WorkingDirectory = workingDirectory;
        ResolvePath = resolvePath;
        FigureFiles = figureFiles;
        Audio = audio;
        CloseFigure = closeFigure;
    }

    /// <summary>The sink for script output.</summary>
    public IScriptOutput Output { get; }

    /// <summary>The callback that displays a figure produced by the script, keyed by its 1-based number
    /// so the host can reuse one window per figure across runs.</summary>
    public Action<int, FigureModel> ShowFigure { get; }

    /// <summary>The callback that closes the window showing a figure, or null when the host has none.</summary>
    public Action<int>? CloseFigure { get; }

    /// <summary>Figure save/load/export services, or null when the host offers none.</summary>
    public IScriptFigureFiles? FigureFiles { get; }

    /// <summary>Audio playback services, or null when the host offers none.</summary>
    public IScriptAudio? Audio { get; }

    /// <summary>
    /// The window <c>methodsview</c> and <c>libfunctionsview</c> show their table in, or null when the
    /// host has none and the table is printed instead (ADR 0183).
    /// </summary>
    public IScriptTableViewer? TableViewer { get; init; }

    /// <summary>
    /// The host's device panes, which <c>serialExplorer</c> opens, or null when the host has no
    /// windows and the call is refused (ADR 0197).
    /// </summary>
    public IScriptDeviceWindows? DeviceWindows { get; init; }

    /// <summary>
    /// The host's App Designer window, which <c>appdesigner</c> opens, or null when the host has no
    /// windows and the call is refused (designer plan DS2).
    /// </summary>
    public IScriptAppDesigner? AppDesigner { get; init; }

    /// <summary>
    /// The host's compiler apps, which <c>standaloneApplicationCompiler</c> and its siblings open, or
    /// null when the host has no windows and the call is refused (compiler and SDK plan, stage K19).
    /// </summary>
    public IScriptCompilerApps? CompilerApps { get; init; }

    /// <summary>
    /// The host's Comparison Tool, which <c>visdiff</c> opens without an output, or null when the host has no
    /// windows and the call is refused (App Designer window plan W14).
    /// </summary>
    public IScriptComparisonTool? ComparisonTool { get; init; }

    /// <summary>
    /// The compiled component this session runs, or null for an ordinary session. A deployed
    /// session answers <c>isdeployed</c> true, keeps its search path frozen, and calls its main
    /// function with the deployment's arguments (compiler and SDK plan, stage K1).
    /// </summary>
    public ScriptDeployment? Deployment { get; init; }

    /// <summary>The directory relative file paths resolve against, or null for the process directory.</summary>
    public string? WorkingDirectory { get; }

    /// <summary>
    /// The file the code being run came from, or null when it came from the prompt or from a
    /// string. It is what <c>mfilename</c> reports; the run entry points take a source id for the
    /// same purpose, but the batch launcher runs whole files through <c>RunAsync</c>, which does
    /// not carry one.
    /// </summary>
    public string? ScriptPath { get; init; }

    /// <summary>
    /// The width in characters of the console the run writes to, or null for a host with none. R2025b
    /// wraps a long error message in a report at its command window's width (180 under <c>-batch</c>,
    /// measured; open item 350, ADR 0385); a host that reports no width has nothing wrapped.
    /// </summary>
    public int? ConsoleWidth { get; init; }

    /// <summary>
    /// The height in lines of the console the run writes to, or null for a host with none: the second
    /// element of <c>get(0, 'CommandWindowSize')</c> and <c>matlab.desktop.commandwindow.size</c>, 45 under
    /// R2025b's <c>-batch</c> (measured; open item 357, ADR 0391).
    /// </summary>
    public int? ConsoleHeight { get; init; }

    /// <summary>
    /// Whether the run prints as R2025b's <c>matlab -batch</c> does (open item 357, ADR 0391): an error no
    /// catch took is written as its report (the message, the "Error in" blocks and their carets), and a
    /// warning on standard output, wrapped at <see cref="ConsoleWidth"/> with its backtrace under it. Only
    /// the <c>-batch</c> runner sets it.
    /// </summary>
    public bool BatchConsole { get; init; }

    /// <summary>
    /// The workspace path resolver script file access flows through, or null to resolve against
    /// <see cref="WorkingDirectory"/>. Invoked on the engine's background thread.
    /// </summary>
    public Func<string, string>? ResolvePath { get; }
}
