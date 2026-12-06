using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Data;
using JGraph.Data.Import;
using JGraph.Scripting.Jgs;

namespace JGraph.Scripting;

/// <summary>
/// The object exposed to a running script. It holds the small set of host-backed helpers a script needs
/// that the static <see cref="JG"/> facade does not provide: reading tables, printing to the output
/// console, and displaying a figure. The C# engine surfaces these as top-level names (the globals type);
/// the Python engine injects the same helpers into the module scope. Everything else a script does — all
/// the plotting — goes through the ordinary <see cref="JG"/> API.
/// </summary>
public sealed class JGraphScriptGlobals
{
    private readonly ScriptContext _context;
    private readonly HashSet<int> _shownThisRun = new();
    private long _runStartStamp;
    private string? _runScriptDirectory;
    private string? _runScriptPath;
    private int _figuresShown;

    /// <summary>Creates the globals over a run's <paramref name="context"/>.</summary>
    public JGraphScriptGlobals(ScriptContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        BeginRun();
    }

    /// <summary>How many figures the current run has displayed.</summary>
    public int FiguresShown => Volatile.Read(ref _figuresShown);

    /// <summary>
    /// Which warnings are switched off and what the last one said: <c>warning</c> writes it and
    /// <c>lastwarn</c> reads it, and it outlives a run the way MATLAB's table outlives a script.
    /// </summary>
    internal JgsWarningState Warnings { get; } = new();

    /// <summary>
    /// The run's timers (V6, #105), installed by the timer builtins' registrar; null until then and
    /// in a host with no interpreter. The drain points (<c>pause</c>, <c>drawnow</c>, <c>getframe</c>)
    /// reach it here, so a callback only ever fires for the run that made its timer.
    /// </summary>
    internal JgsTimerScheduler? Timers { get; set; }

    /// <summary>
    /// Starts a new run: figure display is tracked per run, so a script that plots into figures it
    /// already opened in an earlier run displays them again — the MATLAB expectation, where running
    /// a script always leaves its figures on screen. A long-lived console session calls this for
    /// every statement and every F5.
    /// </summary>
    /// <param name="scriptDirectory">The folder of the file being run, tried first for its relative
    /// paths, or null for prompt input (which has no file to sit beside).</param>
    /// <param name="scriptPath">The file being run, which <c>mfilename</c> reports; null at the
    /// prompt, where MATLAB reports an empty name for the same reason.</param>
    internal void BeginRun(string? scriptDirectory = null, string? scriptPath = null)
    {
        lock (_shownThisRun)
        {
            _shownThisRun.Clear();
        }

        _runStartStamp = JG.TouchStamp;
        _runScriptDirectory = scriptDirectory;
        _runScriptPath = scriptPath;
        Volatile.Write(ref _figuresShown, 0);
    }

    /// <summary>The file the current run came from, or null when the code came from the prompt.</summary>
    internal string? RunScriptPath => _runScriptPath ?? _context.ScriptPath;

    /// <summary>The console's width in characters, or null when the host reports none (open item 350, ADR 0385).</summary>
    internal int? ConsoleWidth => _context.ConsoleWidth;

    /// <summary>The console's height in lines, or null when the host reports none (open item 357, ADR 0391).</summary>
    internal int? ConsoleHeight => _context.ConsoleHeight;

    /// <summary>Whether the run prints its warnings and its uncaught error as R2025b's <c>-batch</c> does (open item 357, ADR 0391).</summary>
    internal bool BatchConsole => _context.BatchConsole;

    /// <summary>
    /// The backtrace a warning raised at a line prints under it in <see cref="BatchConsole"/> form (open item 357,
    /// ADR 0391): <c>&gt; In f (line 3)</c> then <c>In g (line 9)</c> for each frame, or null when no file frame is
    /// running; with the second argument true, each frame as the hyperlinks R2025b's <c>evalc</c> captures (open item
    /// 365, ADR 0399). The interpreter's registrar installs it.
    /// </summary>
    internal Func<int, bool, string?>? WarningBacktrace { get; set; }

    /// <summary>
    /// The line of the statement running in the innermost frame, which a built-in's warning takes for its backtrace
    /// (open item 365, ADR 0399). The interpreter's registrar installs it.
    /// </summary>
    internal Func<int>? RunningLine { get; set; }

    /// <summary>The host's table window (<c>methodsview</c>), or null when the host prints the table (ADR 0183).</summary>
    internal IScriptTableViewer? TableViewer => _context.TableViewer;

    /// <summary>The host's device panes, or null when it has none (ADR 0197).</summary>
    internal IScriptDeviceWindows? DeviceWindows => _context.DeviceWindows;

    /// <summary>The host's App Designer window, or null when it has none (designer plan DS2).</summary>
    internal IScriptAppDesigner? AppDesigner => _context.AppDesigner;

    /// <summary>The host's Comparison Tool, or null without windows (App Designer window plan W14).</summary>
    internal IScriptComparisonTool? ComparisonTool => _context.ComparisonTool;

    /// <summary>The session's breakpoints, which <c>dbstop</c>, <c>dbclear</c> and <c>dbstatus</c> work on (App Designer window plan W11); a one-shot run gets a store of its own at the first word.</summary>
    internal Jgs.Debug.JgsBreakpointStore? Breakpoints
    {
        // A run with no session - a batch, a parity fixture - still keeps the breakpoints dbstop
        // sets, so dbstatus lists them as R2025b's -batch does (packages plan P1, measured); a
        // session installs its own store before anything runs.
        get => _breakpoints ??= new Jgs.Debug.JgsBreakpointStore();
        set => _breakpoints = value;
    }

    private Jgs.Debug.JgsBreakpointStore? _breakpoints;

    /// <summary>The session's own debugger, which the debug words ask whether it is paused (W11); null in a one-shot run.</summary>
    internal Jgs.Debug.JgsDebugSession? Debugger { get; set; }

    /// <summary>The host's compiler apps, or null when it has none (compiler and SDK plan, stage K19).</summary>
    internal IScriptCompilerApps? CompilerApps => _context.CompilerApps;

    // --- Output -----------------------------------------------------------------------------------

    /// <summary>Writes a value followed by a newline to the output console (C# scripts).</summary>
    public void print(object? value = null)
    {
        string text = Blanked(Format(value));
        if (_capture is { } buffer)
        {
            buffer.Append(text).Append('\n');
            return;
        }

        OutputHook?.Invoke();
        _context.Output.WriteLine(text);
        Record(text + "\n");
    }

    /// <summary>
    /// Told before a line or text reaches the output console, on the writing thread: App Designer's Pause on
    /// Output (W11), which pauses the statement displaying it. Captured output (<c>evalc</c>) is not output.
    /// </summary>
    internal Action? OutputHook { get; set; }

    /// <summary>Writes raw text (no newline) to the output console. Backs Python's redirected stdout.</summary>
    public void WriteOut(string text)
    {
        text = Blanked(text);
        if (_capture is { } buffer)
        {
            buffer.Append(text);
            return;
        }

        OutputHook?.Invoke();
        _context.Output.Write(text);
        Record(text);
    }

    /// <summary>
    /// Writes raw text to the error console from MATLAB code's file id 2 (<c>fprintf(2, ...)</c>,
    /// <c>fwrite(2, ...)</c>): into <c>evalc</c>'s capture while one runs, as R2025b's <c>evalc</c> takes
    /// what id 2 writes (open item 318, ADR 0378, measured), else to the error console.
    /// </summary>
    internal void WriteErrFromCode(string text)
    {
        text = Blanked(text);
        if (_capture is { } buffer)
        {
            buffer.Append(text);
            return;
        }

        WriteErr(text);
    }

    /// <summary>
    /// What the console shows of <paramref name="text"/>: R2025b's console and <c>evalc</c> show the
    /// NUL character as a blank (measured, open item 308, ADR 0352: <c>evalc('fprintf(''a%sb'',
    /// char(0))')</c> is <c>'a b'</c>, and so for disp, a display and a warning). A file written with
    /// fprintf keeps it. MATLAB-dialect code only; JGS writes what it was given.
    /// </summary>
    private static string Blanked(string text) =>
        Jgs.JgsRunningDialect.ThreadIsMatlab && text.Contains('\0', StringComparison.Ordinal) ? text.Replace('\0', ' ') : text;

    // --- Diary ------------------------------------------------------------------------------------

    private StreamWriter? _diary;

    /// <summary>The file <c>diary</c> is echoing to, or null when it is off.</summary>
    internal string? DiaryPath { get; private set; }

    /// <summary>
    /// Starts echoing console output to <paramref name="path"/>, appending to whatever is there.
    /// Appending rather than truncating is what makes a diary a record of a session rather than of
    /// its last few lines.
    /// </summary>
    internal void StartDiary(string path)
    {
        StopDiary();
        _diary = new StreamWriter(path, append: true);
        DiaryPath = path;
    }

    /// <summary>Stops echoing and closes the file.</summary>
    internal void StopDiary()
    {
        _diary?.Dispose();
        _diary = null;
        DiaryPath = null;
    }

    /// <summary>
    /// Copies console text into the diary. Text captured by <c>evalc</c> never reaches here, which
    /// is right: the diary is a transcript of what the session showed, and captured output was not
    /// shown to anyone.
    /// </summary>
    private void Record(string text)
    {
        if (_diary is { } writer)
        {
            writer.Write(text);
            writer.Flush();
        }
    }

    /// <summary>
    /// Where console output goes while <c>evalc</c> is running, or null for the console itself. An
    /// <c>evalc</c> inside another one captures into a buffer of its own, and the outer one sees only
    /// what the inner did not claim, as R2025b's do (open item 28, probe_28d).
    /// </summary>
    private StringBuilder? _capture;

    /// <summary>The buffers of the <c>evalc</c> calls an inner one interrupted, innermost on top.</summary>
    private readonly Stack<StringBuilder?> _outerCaptures = new();

    /// <summary>Starts capturing console output for <c>evalc</c>.</summary>
    internal void BeginCapture()
    {
        _outerCaptures.Push(_capture);
        _capture = new StringBuilder();
    }

    /// <summary>Stops capturing and returns everything written since <see cref="BeginCapture"/>.</summary>
    internal string EndCapture()
    {
        string captured = _capture?.ToString() ?? string.Empty;
        _capture = _outerCaptures.Count > 0 ? _outerCaptures.Pop() : null;
        return captured;
    }

    /// <summary>
    /// The directory <c>cd</c> has moved to, or null while the run is still in the folder it started
    /// in. Relative paths resolve against it first, which is what makes <c>cd</c> mean anything.
    /// </summary>
    private string? _currentDirectory;

    /// <summary>The working directory as <c>pwd</c> reports it.</summary>
    internal string CurrentDirectory =>
        _currentDirectory ?? RunFolder ?? _context.WorkingDirectory ?? Directory.GetCurrentDirectory();

    /// <summary>
    /// The working directory when the session has one of its own, or null when <c>pwd</c> is the
    /// process's — which is what a .NET call moves the process to first (ADR 0176).
    /// </summary>
    internal string? OwnDirectory => _currentDirectory ?? RunFolder ?? _context.WorkingDirectory;

    /// <summary>
    /// The running file's folder as the working directory: a file run's, except in a deployed
    /// session, whose program starts in the folder it was started from (K0: pwd is the caller's).
    /// </summary>
    private string? RunFolder => Deployment is null ? _runScriptDirectory : null;

    /// <summary>Moves to <paramref name="path"/>, which must already exist.</summary>
    internal void ChangeDirectory(string path)
    {
        string target = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(CurrentDirectory, path));
        if (!Directory.Exists(target))
        {
            throw new DirectoryNotFoundException($"There is no folder '{path}'.");
        }

        // R2025b's pwd after cd(tempdir) has no trailing separator; only a drive's root keeps one.
        _currentDirectory = Path.TrimEndingDirectorySeparator(target);
        NoteFileChanging(null); // the search folders have moved, so every cached view of them is suspect
    }

    /// <summary>
    /// Makes <paramref name="folder"/> the working directory until the returned token is disposed,
    /// which puts the previous one back — unless the code that ran meanwhile moved with <c>cd</c>,
    /// whose move then stands. This is MATLAB's <c>run</c> (measured in R2025b): a script named by
    /// path runs in its own folder, <c>pwd</c> says so inside it, the caller is back where it was
    /// afterwards, an error included, and a <c>cd</c> the script made is the caller's to keep. A
    /// folder that is already current is not entered, so nothing is invalidated for nothing.
    /// </summary>
    internal DirectoryScope EnterDirectory(string folder)
    {
        string? previous = _currentDirectory;
        string target = Path.GetFullPath(folder);
        if (PathsEqual(CurrentDirectory, target))
        {
            return default;
        }

        ChangeDirectory(target);
        return new DirectoryScope(this, previous, target);
    }

    /// <summary>The token <see cref="EnterDirectory"/> hands out; disposing it restores the folder it replaced.</summary>
    internal readonly struct DirectoryScope(JGraphScriptGlobals? globals, string? previous, string entered) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose()
        {
            if (globals is null || !PathsEqual(globals.CurrentDirectory, entered))
            {
                return; // nothing was entered, or the script moved on and its move stands
            }

            globals._currentDirectory = previous;
            globals.NoteFileChanging(null);
        }
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// Raised before the interpreter changes a file or folder, with the full path, or with null
    /// when everything under the search folders is to be re-read (<c>cd</c>, <c>rehash</c>). The
    /// function path's file index listens, so a script that writes <c>mean.m</c> is seen to have
    /// done so in the same statement (M145).
    /// </summary>
    internal event Action<string?>? FileChanging;

    /// <summary>Tells <see cref="FileChanging"/> listeners that <paramref name="path"/> is about to change.</summary>
    internal void NoteFileChanging(string? path) => FileChanging?.Invoke(path);

    /// <summary>
    /// The session's function path, once the path built-ins have made it: what <c>help</c> and
    /// <c>what</c>, registered without an interpreter in hand, read the <c>+package</c> folders
    /// through (packages plan, P1). Null in a workspace built without one.
    /// </summary>
    internal Jgs.JgsFunctionPath? FunctionPath { get; set; }

    /// <summary>
    /// The folders a bare <c>name.m</c> is looked for in before the search path proper, in the order
    /// <see cref="Resolve"/> tries them: where <c>cd</c> moved to, the running script's own folder,
    /// and the workspace root. Read live, because the first two move during a run.
    /// </summary>
    internal IEnumerable<string> ImplicitCodeFolders
    {
        get
        {
            // A deployed session finds code on its frozen path alone: R2025b's never finds a
            // function in the current folder, before a cd or after one (K0, path).
            if (Deployment is not null)
            {
                yield break;
            }

            if (_currentDirectory is { Length: > 0 } moved)
            {
                yield return moved;
            }

            if (_runScriptDirectory is { Length: > 0 } scriptDir)
            {
                yield return scriptDir;
            }

            yield return _context.WorkingDirectory is { Length: > 0 } root ? root : Directory.GetCurrentDirectory();
        }
    }

    /// <summary>Writes raw text (no newline) to the error console. Backs Python's redirected stderr.</summary>
    public void WriteErr(string text) => _context.Output.WriteErrorText(text);

    /// <summary>
    /// Writes a warning line: to the error console, or into <c>evalc</c>'s capture while one runs —
    /// R2025b's <c>evalc</c> answers the warnings its code raised (probe5w, ADR 0178).
    /// </summary>
    internal void WriteWarning(string text) => WriteWarning(text, line: null);

    /// <summary>
    /// <see cref="WriteWarning(string)"/> for a warning raised at <paramref name="line"/> of the code running
    /// now, whose backtrace a <c>-batch</c> run prints under it (open item 357, ADR 0391).
    /// </summary>
    internal void WriteWarning(string text, int? line) => WriteWarning(text, line, identifier: null, fromBuiltin: false);

    /// <summary>
    /// A built-in's warning (open item 365, ADR 0399): under its <paramref name="identifier"/>, which the verbose
    /// setting's line names, and with the backtrace of the statement running now, as R2025b prints one under the
    /// warnings its built-ins raise.
    /// </summary>
    internal void WriteBuiltinWarning(string text, string identifier) =>
        WriteWarning(text, RunningLine?.Invoke() is int at and > 0 ? at : null, identifier, fromBuiltin: true);

    /// <summary>
    /// <see cref="WriteWarning(string, int?)"/> with the warning's <paramref name="identifier"/> (null when the caller
    /// knows none), whose "(Type "warning off ..." ...)" line follows the message when the verbose setting is on, and
    /// whether a built-in raised it: R2025b's <c>evalc</c> captures a built-in's backtrace with a newline before its
    /// closing mark (open item 365, ADR 0399, measured).
    /// </summary>
    internal void WriteWarning(string text, int? line, string? identifier, bool fromBuiltin)
    {
        text = Blanked(text);
        bool matlab = Jgs.JgsRunningDialect.ThreadIsMatlab;
        bool verbose = matlab && identifier is not null && Warnings.IsOn("verbose");
        if (_capture is { } buffer)
        {
            if (matlab)
            {
                CaptureWarning(buffer, text, line, identifier, verbose, fromBuiltin);
                return;
            }

            buffer.Append(text).Append('\n');
            return;
        }

        // A deployed program's warnings go to standard output with the rest of what it prints
        // (K0, exit_warning).
        if (Deployment is not null)
        {
            print(text);
            return;
        }

        // The verbose setting's line, under the message (R2025b, measured: for a warning with no identifier too).
        string suppress = verbose ? $"\n(Type \"warning off {identifier}\" to suppress this warning.)" : string.Empty;

        // R2025b's -batch prints a warning on standard output, wrapped at the console's width with its
        // "Warning: " counted, and its backtrace (when on) as lines of its own under it (measured, open item 357).
        // A warning JGS code raises keeps JGraph's own form (ADR 0172: -batch runs a JGS session).
        // The marks around each part are left out (ADR 0391), but not the line end R2025b writes before the closing
        // one after a verbose line and after a built-in's backtrace: a blank line follows them (open item 365).
        if (BatchConsole && matlab)
        {
            string shown = (ConsoleWidth is { } width ? Jgs.JgsErrorReport.WrapToConsole(text, width) : text)
                + (verbose ? suppress + "\n" : string.Empty);
            if (line is { } at && Warnings.IsOn("backtrace") && WarningBacktrace?.Invoke(at, false) is { Length: > 0 } trace)
            {
                shown += "\n" + trace + (fromBuiltin ? "\n" : string.Empty);
            }

            print(shown);
            return;
        }

        WriteErr(text + suppress);
    }

    /// <summary>
    /// What R2025b's <c>evalc</c> captures for a warning MATLAB code raised (open item 365, ADR 0399, measured): the
    /// message between <c>[</c> + backspace and <c>]</c> + backspace + blank, its verbose line inside them with a
    /// newline after it, then, when backtrace is on and a file is running, the backtrace's frames as hyperlinks
    /// between the same marks, a built-in's with a newline before its closing mark. The marks are R2025b's colour
    /// codes, part of the text <c>evalc</c> answers.
    /// </summary>
    private void CaptureWarning(StringBuilder buffer, string text, int? line, string? identifier, bool verbose, bool fromBuiltin)
    {
        buffer.Append("[\b").Append(ConsoleWidth is { } width ? Jgs.JgsErrorReport.WrapToConsole(text, width) : text);
        if (verbose)
        {
            buffer.Append($"\n(Type \"<a href=\"matlab:warning off {identifier}\">warning off {identifier}</a>\" to suppress this warning.)\n");
        }

        buffer.Append("]\b \n");
        if (line is { } at && Warnings.IsOn("backtrace") && WarningBacktrace?.Invoke(at, true) is { Length: > 0 } linked)
        {
            buffer.Append("[\b").Append(linked).Append(fromBuiltin ? "\n" : string.Empty).Append("]\b \n");
        }
    }

    /// <summary>The compiled component this session runs, or null for an ordinary session (stage K1).</summary>
    internal ScriptDeployment? Deployment => _context.Deployment;

    /// <summary>The first file named <paramref name="name"/> in a folder of the deployment's frozen path, or null.</summary>
    internal string? FindOnFrozenPath(string name)
    {
        if (Deployment is not { } deployment || Path.IsPathRooted(name))
        {
            return null;
        }

        foreach (string folder in deployment.FrozenPath)
        {
            string candidate = Path.Combine(folder, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private Dictionary<string, JgsValue>? _runtimeUserData;

    /// <summary>
    /// What <c>setmcruserdata</c> stored, by key: the session's, starting from what the deployment's
    /// <c>-mcruserdata</c> switches set.
    /// </summary>
    internal Dictionary<string, JgsValue> RuntimeUserData =>
        _runtimeUserData ??= Deployment?.UserData.ToDictionary(
            static pair => pair.Key, static pair => JgsValue.Str(pair.Value), StringComparer.Ordinal)
            ?? new Dictionary<string, JgsValue>(StringComparer.Ordinal);

    // --- Table readers ----------------------------------------------------------------------------

    /// <summary>Reads a delimited-text (CSV/TSV) table, resolving a relative path against the working directory.</summary>
    public Table readcsv(string path) => Table.ReadCsv(Resolve(path));

    /// <summary>Reads a delimited-text table after discarding <paramref name="skipRows"/> leading lines
    /// (junk preamble — tester names, rig info — above the real header row).</summary>
    public Table readcsv(string path, int skipRows) =>
        Table.ReadCsv(Resolve(path), new ImportOptions { SkipRows = skipRows });

    /// <summary>Reads a table from an Excel <c>.xlsx</c> workbook.</summary>
    public Table readxlsx(string path) => Table.ReadXlsx(Resolve(path));

    /// <summary>Reads an <c>.xlsx</c> table after discarding <paramref name="skipRows"/> leading rows.</summary>
    public Table readxlsx(string path, int skipRows) =>
        Table.ReadXlsx(Resolve(path), new ImportOptions { SkipRows = skipRows });

    /// <summary>Reads a table from a file, using the workbook reader for <c>.xlsx</c> and the text reader otherwise.</summary>
    public Table readtable(string path) => readtable(path, 0);

    /// <summary>Reads a table by extension after discarding <paramref name="skipRows"/> leading rows.</summary>
    public Table readtable(string path, int skipRows)
    {
        string resolved = Resolve(path);
        ImportOptions? options = skipRows > 0 ? new ImportOptions { SkipRows = skipRows } : null;
        return resolved.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            ? Table.ReadXlsx(resolved, options)
            : Table.ReadCsv(resolved, options);
    }

    // --- Figure display ---------------------------------------------------------------------------

    /// <summary>Displays the current figure (MATLAB <c>show</c>/<c>drawnow</c>).</summary>
    public void show() => Display(JG.CurrentFigureNumber, JG.CurrentFigure);

    /// <summary>Displays a specific figure, registering it (next free number) if it has none yet.</summary>
    public void show(FigureModel figure)
    {
        if (figure is null)
        {
            show();
            return;
        }

        int number = JG.GetFigureNumber(figure);
        if (number == 0)
        {
            number = JG.RegisterFigure(figure);
        }

        Display(number, figure);
    }

    /// <summary>Displays the figure registered under <paramref name="number"/> (JGS <c>show(fig)</c>).</summary>
    public void show(int number)
    {
        if (!JG.TryGetFigure(number, out FigureModel figure))
        {
            throw new ArgumentException($"There is no figure {number}.", nameof(number));
        }

        Display(number, figure);
    }

    private void Display(int number, FigureModel figure)
    {
        lock (_shownThisRun)
        {
            _shownThisRun.Add(number);
        }

        // The window opens and reads the figure while the script waits for it (open item 361).
        using (JGraph.Core.Model.GraphicsGate.Park())
        {
            _context.ShowFigure(number, figure);
        }

        Interlocked.Increment(ref _figuresShown);
    }

    /// <summary>
    /// Displays every figure this run touched but has not shown yet — the MATLAB expectation, where
    /// <c>figure; plot(...)</c> opens a window by itself and re-running the script brings the window
    /// back. Called after a run finishes; a figure the run explicitly <c>show()</c>ed is not shown
    /// twice, and figures the run never touched (opened from a file, say) are left alone.
    /// </summary>
    internal void ShowTouchedFigures()
    {
        // Custom components' owed updates first (U10): a run's end, a statement's, an idle drain's
        // and a drawnow's all draw what the script left, as R2025b's do.
        Jgs.JgsComponentContainers.RunUpdates(this);

        // The components go first, so a window that opens below starts from the frame just taken.
        ScriptComponentFrames.Flush(force: true);
        foreach (int number in JG.FiguresTouchedSince(_runStartStamp))
        {
            bool alreadyShown;
            lock (_shownThisRun)
            {
                alreadyShown = _shownThisRun.Contains(number);
            }

            // A figure made with Visible 'off' gets no window (U1): nothing in the display path used
            // to read it, so figure('Visible','off') opened one anyway.
            if (!alreadyShown && JG.TryGetFigure(number, out FigureModel figure) && figure.Visible)
            {
                Display(number, figure);
            }
        }
    }

    /// <summary>
    /// Closes figure <paramref name="number"/>: drops it from the registry and asks the host to close
    /// the window it opened. Returns whether there was such a figure. A later <c>figure(n)</c> with the
    /// same number therefore builds a fresh figure and opens a fresh window, exactly as in MATLAB.
    /// </summary>
    internal bool CloseFigure(int number)
    {
        bool existed = JG.CloseFigure(number);
        lock (_shownThisRun)
        {
            _shownThisRun.Remove(number);
        }

        if (existed)
        {
            _context.CloseFigure?.Invoke(number);
        }

        return existed;
    }

    // --- Figure files -----------------------------------------------------------------------------

    /// <summary>The host's figure save/load/export services, or null when unavailable.</summary>
    internal IScriptFigureFiles? FigureFiles => _context.FigureFiles;

    /// <summary>Saves the current figure as a <c>.graph</c> document (overwriting silently).</summary>
    public void savefigure(string path) => savefigure(path, JG.CurrentFigure);

    /// <summary>Saves a specific figure as a <c>.graph</c> document.</summary>
    public void savefigure(string path, FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        RequireFigureFiles("savefigure").Save(figure, ResolveForWrite(path));
    }

    /// <summary>Loads a <c>.graph</c> document, registers it as a new numbered figure, makes it
    /// current, and returns it — plot verbs and <c>show()</c> then target it.</summary>
    public FigureModel loadfigure(string path)
    {
        FigureModel figure = RequireFigureFiles("loadfigure").Load(Resolve(path));
        JG.RegisterFigure(figure);
        return figure;
    }

    /// <summary>
    /// Loads the <c>.graph</c> document a MATLAB <c>.fig</c> this build wrote carries inside it
    /// (open item 77), from its text, and registers it as a new numbered figure as
    /// <see cref="loadfigure(string)"/> does. <paramref name="origin"/> is the file it came from,
    /// named in a refusal.
    /// </summary>
    internal FigureModel loadfigure(string document, string origin)
    {
        RequireFigureFiles("openfig");
        FigureModel figure;
        try
        {
            figure = JGraph.Serialization.GraphFormat.Deserialize(document);
        }
        catch (JGraph.Serialization.GraphFormatException ex)
        {
            throw new InvalidOperationException($"The copy of the figure inside '{origin}' could not be read: {ex.Message}", ex);
        }

        JG.RegisterFigure(figure);
        return figure;
    }

    /// <summary>Exports the current figure as an image; the format follows the extension.</summary>
    public void exportfigure(string path) => exportfigure(path, JG.CurrentFigure);

    /// <summary>Exports a specific figure as an image.</summary>
    public void exportfigure(string path, FigureModel figure, double scale = 1.0, Size2D? size = null)
    {
        ArgumentNullException.ThrowIfNull(figure);
        RequireFigureFiles("exportfigure").Export(figure, ResolveForWrite(path), scale, size);
    }

    // --- Ending the session -----------------------------------------------------------------------

    /// <summary>Stops the script and asks the host to exit with code 0.</summary>
    public void exit() => exit(0);

    /// <summary>Stops the script and asks the host to exit with <paramref name="code"/>.</summary>
    public void exit(int code) => throw new ScriptExitException(code);

    /// <summary>An alias for <see cref="exit()"/>.</summary>
    public void quit() => exit(0);

    /// <summary>An alias for <see cref="exit(int)"/>.</summary>
    public void quit(int code) => exit(code);

    // --- Audio ------------------------------------------------------------------------------------

    /// <summary>Reads a .wav file into normalized mono samples plus its sample rate (MATLAB <c>audioread</c>).</summary>
    public (double[] Samples, int SampleRate) audioread(string path) =>
        JGraph.Signal.WaveFile.Read(Resolve(path));

    /// <summary>Starts non-blocking playback of <paramref name="samples"/> (MATLAB <c>sound</c>).</summary>
    public void sound(double[] samples, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        IScriptAudio audio = _context.Audio
            ?? throw new InvalidOperationException("sound is not supported by this host.");
        audio.Play(samples, sampleRate);
    }

    /// <summary>
    /// Resolves a path for *writing*: a relative name lands in the working directory (the script's
    /// folder, or the workspace root). The read resolver (<see cref="Resolve"/>) is wrong for writes —
    /// it probes for an *existing* file and falls back to the bare name (the process directory) for a
    /// file that is only about to be created.
    /// </summary>
    internal string ResolveForWrite(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Path.IsPathRooted(path))
        {
            NoteFileChanging(path);
            return path;
        }

        // A file run writes beside the script, matching where its reads come from — unless the
        // script has moved with cd, which then wins.
        string? baseDirectory = _currentDirectory is { Length: > 0 } moved
            ? moved
            : _runScriptDirectory is { Length: > 0 } scriptDir
                ? scriptDir
                : _context.WorkingDirectory;
        string resolved = baseDirectory is { Length: > 0 } directory ? Path.Combine(directory, path) : path;
        NoteFileChanging(resolved);
        return resolved;
    }

    private IScriptFigureFiles RequireFigureFiles(string operation) =>
        _context.FigureFiles
            ?? throw new InvalidOperationException($"{operation} is not supported by this host.");

    // --- File handles (fopen/fclose and friends) --------------------------------------------------

    /// <summary>
    /// One open file: the stream, and the four things <c>fopen(fid)</c> is documented to answer
    /// about it. Before M76 only the stream was kept, so a script could open a file and then not
    /// ask this build what it had opened.
    /// </summary>
    internal sealed record FileEntry(
        FileStream Stream, string Path, string Permission, string MachineFormat, Encoding Encoding)
    {
        private Encoding _encoding = Encoding;
        private bool _detects;

        /// <summary>
        /// Whether the encoding is still to be detected from the file's bytes, the first time a reader or
        /// <c>fopen(fid)</c> asks for it: MATLAB code opened the file to read with no encoding named, and
        /// R2025b's <c>fopen</c> then detects one as <c>fileread</c> does (open item 318, ADR 0378).
        /// </summary>
        internal bool DetectsEncoding { get => _detects; init => _detects = value; }

        /// <summary>The encoding the file's text is read and written in.</summary>
        public Encoding Encoding
        {
            get
            {
                if (_detects)
                {
                    _detects = false;
                    _encoding = Detected(Stream) ?? _encoding;
                }

                return _encoding;
            }

            init => _encoding = value;
        }

        /// <summary>The encoding the whole file's bytes are in by R2025b's detection, the stream left where it was; null when it cannot be read.</summary>
        private static Encoding? Detected(FileStream stream)
        {
            if (!stream.CanRead || !stream.CanSeek)
            {
                return null;
            }

            long at = stream.Position;
            try
            {
                stream.Position = 0;
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                return Jgs.JgsSourceText.DetectedEncoding(bytes);
            }
            finally
            {
                stream.Position = at;
            }
        }
    }

    /// <summary>
    /// The name R2025b's <c>fopen(fid)</c> gives an encoding (open item 318, measured): <c>UTF-8</c>,
    /// <c>UTF-16LE</c>, <c>UTF-16BE</c>, <c>windows-1252</c>, <c>ISO-8859-1</c>, <c>US-ASCII</c>.
    /// </summary>
    internal static string MatlabEncodingName(Encoding encoding) => encoding is Jgs.JgsMatlabEncoding named
        ? named.MatlabName // Shift_JIS, iso-8859_11-2001, KSC_5601 (open item 350, ADR 0385)
        : encoding.WebName.ToLowerInvariant() switch
    {
        "utf-16" => "UTF-16LE",
        "utf-16be" => "UTF-16BE",
        "windows-1252" => "windows-1252",
        string other => other.ToUpperInvariant(),
    };

    private readonly Dictionary<int, FileEntry> _openFiles = new();
    private int _nextFileId = 3; // MATLAB reserves 0-2 for stdin/stdout/stderr

    /// <summary>
    /// The encoders <c>VideoWriter</c> has open, by the id its object carries. A live encoder holds an
    /// operating-system file handle and, for MPEG-4, a Media Foundation session, so it belongs to the
    /// run the way an <c>fopen</c> stream does rather than to the value a script is holding — a value
    /// gets copied, and two copies must not be two encoders.
    /// </summary>
    private readonly Dictionary<int, JGraph.Imaging.Codecs.IVideoEncoder> _videoWriters = new();
    private int _nextVideoWriterId = 1;

    /// <summary>Takes ownership of an open encoder and returns the id the script's object carries.</summary>
    internal int AddVideoWriter(JGraph.Imaging.Codecs.IVideoEncoder encoder)
    {
        ArgumentNullException.ThrowIfNull(encoder);
        int id = _nextVideoWriterId++;
        _videoWriters[id] = encoder;
        return id;
    }

    /// <summary>The encoder behind an id, or null when it was never opened or has been closed.</summary>
    internal JGraph.Imaging.Codecs.IVideoEncoder? VideoWriter(int id) =>
        _videoWriters.TryGetValue(id, out JGraph.Imaging.Codecs.IVideoEncoder? encoder) ? encoder : null;

    /// <summary>Finishes one encoder's file and forgets it. Doing it twice is not an error.</summary>
    internal void CloseVideoWriter(int id)
    {
        if (_videoWriters.Remove(id, out JGraph.Imaging.Codecs.IVideoEncoder? encoder))
        {
            encoder.Close();
        }
    }

    /// <summary>
    /// Opens a file for the <c>fopen</c> builtin and returns its id, or -1 when it cannot be opened —
    /// MATLAB's convention, so scripts can test <c>fid == -1</c>. A trailing 'b'/'t' is accepted and
    /// ignored, because everything here is binary-exact either way.
    /// </summary>
    internal (int Id, string Error) OpenFile(string path, string mode, string machineFormat, string encoding)
    {
        // MATLAB writes the letters in either order — "rb+" and "r+b" are the same request — so the
        // text flag is removed wherever it sits rather than trimmed off the end.
        string trimmed = mode.Replace("b", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("t", string.Empty, StringComparison.OrdinalIgnoreCase);

        Encoding chosen;
        try
        {
            chosen = EncodingNamed(encoding);
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException(ex.Message);
        }

        string format = MachineFormatNamed(machineFormat);

        try
        {
            FileStream stream = trimmed switch
            {
                "r" => new FileStream(Resolve(path), FileMode.Open, FileAccess.Read),
                "w" => new FileStream(ResolveForWrite(path), FileMode.Create, FileAccess.Write),
                "a" => new FileStream(ResolveForWrite(path), FileMode.Append, FileAccess.Write),
                "r+" => new FileStream(Resolve(path), FileMode.Open, FileAccess.ReadWrite),
                "w+" => new FileStream(ResolveForWrite(path), FileMode.Create, FileAccess.ReadWrite),
                "a+" => new AppendingFileStream(ResolveForWrite(path)), // reads anywhere, writes at the end (open item 350)
                "A" => new FileStream(ResolveForWrite(path), FileMode.Append, FileAccess.Write),
                "W" => new FileStream(ResolveForWrite(path), FileMode.Create, FileAccess.Write),
                _ => throw new ArgumentException($"the mode '{mode}' is not one it opens."),
            };

            int id = _nextFileId++;
            // R2025b's fopen(fid) names a permission with neither 'b' nor 't' as binary: 'a+' is 'ab+' (open item 350).
            string shown = Jgs.JgsRunningDialect.ThreadIsMatlab && mode.Length > 0 && !mode.Contains('b') && !mode.Contains('t')
                ? mode[..1] + "b" + mode[1..]
                : mode;
            _openFiles[id] = new FileEntry(stream, Resolve(path), shown, format, chosen)
            {
                // MATLAB code reading with no encoding named reads in the one R2025b's fopen detects
                // (open item 318, ADR 0378); JGS keeps UTF-8.
                DetectsEncoding = encoding.Length == 0 && stream.CanRead && trimmed is "r" or "r+" && Jgs.JgsRunningDialect.ThreadIsMatlab,
            };
            return (id, string.Empty);
        }
        catch (IOException ex)
        {
            return (-1, ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return (-1, ex.Message);
        }
    }

    /// <summary>The .NET encoding one of MATLAB's encoding names stands for.</summary>
    internal static Encoding EncodingNamed(string name)
    {
        if (name.Length == 0)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }

        // MATLAB code writes a character these three pages do not hold as R2025b's substitution byte 0x1A, not
        // '?'; their bytes read as before (open item 350, ADR 0385, measured).
        string word = name.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        if (Jgs.JgsRunningDialect.ThreadIsMatlab && word switch
            {
                "latin1" or "iso88591" => "ISO-8859-1",
                "windows1252" or "cp1252" => "windows-1252",
                "usascii" or "ascii" => "US-ASCII",
                _ => null,
            } is { } pageName
            && Jgs.JgsMatlabEncoding.Named(pageName) is { } table)
        {
            return table;
        }

        return word switch
        {
            "utf8" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            "latin1" or "iso88591" => Encoding.Latin1,

            // windows-1252 is the real code page and US-ASCII reads a byte past 127 as U+FFFD, as
            // R2025b's fopen reads them (open item 318, ADR 0378; ADR 0352 for fileread).
            "windows1252" or "cp1252" => Jgs.JgsWindows1252Encoding.Instance,
            "usascii" or "ascii" => Encoding.GetEncoding("us-ascii", EncoderFallback.ReplacementFallback, new DecoderReplacementFallback("�")),
            "utf16le" or "unicode" => Encoding.Unicode,
            "utf16be" => Encoding.BigEndianUnicode,

            // The other code pages R2025b's fopen knows, its own reading of each (open item 350, ADR 0385).
            _ when Jgs.JgsMatlabEncoding.Named(name) is { } page => page,
            _ => throw new ArgumentException(
                $"there is no encoding called '{name}' here. It reads UTF-8, ISO-8859-1, " +
                "windows-1252, US-ASCII, UTF-16LE and UTF-16BE."),
        };
    }

    /// <summary>
    /// A file <c>fopen</c> opened with <c>'a+'</c> (open item 350, ADR 0385, measured in R2025b): it reads anywhere,
    /// starts at the end, and every write goes to the end whatever <c>fseek</c> did, as C's <c>"a+"</c>.
    /// </summary>
    private sealed class AppendingFileStream : FileStream
    {
        internal AppendingFileStream(string path)
            : base(path, FileMode.OpenOrCreate, FileAccess.ReadWrite)
        {
            Seek(0, SeekOrigin.End); // ftell is the file's length at once
        }

        private void ToEnd() => Seek(0, SeekOrigin.End);

        public override void Write(byte[] buffer, int offset, int count)
        {
            ToEnd();
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ToEnd();
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            ToEnd();
            base.WriteByte(value);
        }
    }

    /// <summary>
    /// The byte order one of MATLAB's machine-format words names, as the word <c>fopen(fid)</c>
    /// answers with. The 64-bit spellings mean the same order and are accepted for that reason.
    /// </summary>
    internal static string MachineFormatNamed(string name) =>
        name.ToLowerInvariant() switch
        {
            "" or "n" or "native" => "ieee-le",
            "l" or "ieee-le" or "s" or "ieee-le.l64" => "ieee-le",
            "b" or "ieee-be" or "a" or "ieee-be.l64" => "ieee-be",
            _ => throw new ArgumentException(
                $"there is no machine format called '{name}'. It takes n, l (ieee-le) and b (ieee-be)."),
        };

    /// <summary>The stream behind a file id, or null when the id is not open.</summary>
    internal FileStream? FileFor(int id) =>
        _openFiles.TryGetValue(id, out FileEntry? file) ? file.Stream : null;

    /// <summary>Everything known about one open id, or null when it is not open.</summary>
    internal FileEntry? OpenFileFor(int id) =>
        _openFiles.TryGetValue(id, out FileEntry? file) ? file : null;

    /// <summary>The ids currently open, in the order they were opened — <c>fopen('all')</c>.</summary>
    internal IReadOnlyList<int> OpenFileIds
    {
        get
        {
            var ids = new List<int>(_openFiles.Keys);
            ids.Sort();
            return ids;
        }
    }

    /// <summary>Closes one file id; false when it was not open.</summary>
    internal bool CloseFile(int id)
    {
        if (!_openFiles.Remove(id, out FileEntry? file))
        {
            return false;
        }

        file.Stream.Dispose();
        return true;
    }

    /// <summary>Closes every open file — <c>fclose('all')</c>, and the session's own teardown.</summary>
    internal void CloseAllFiles()
    {
        foreach (FileEntry file in _openFiles.Values)
        {
            file.Stream.Dispose();
        }

        _openFiles.Clear();

        // A video the script never closed is finished rather than abandoned: MATLAB writes what was
        // written when the object goes out of scope, and a half-written container is not a video at
        // all. A codec that fails on the way out must not take the run's own result with it.
        foreach (JGraph.Imaging.Codecs.IVideoEncoder encoder in _videoWriters.Values)
        {
            try
            {
                encoder.Close();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
            {
                _context.Output.WriteError($"jgraph: a video file could not be finished — {ex.Message}");
            }
        }

        _videoWriters.Clear();
    }

    // --- The native host --------------------------------------------------------------------------

    private Jgs.Native.NativeSession? _native;

    /// <summary>
    /// The session's native library host (ADR 0180): made on the first native call, kept through
    /// <c>clear all</c>, and ended with the run or the console session by <see cref="StopNativeHost"/>.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal Jgs.Native.NativeSession Native => _native ??= new Jgs.Native.NativeSession();

    private Jgs.Devices.DeviceSession? _devices;

    /// <summary>The session's device objects and simulated ports (device classes plan).</summary>
    internal Jgs.Devices.DeviceSession Devices => _devices ??= new Jgs.Devices.DeviceSession(this);

    /// <summary>The device session if the script has made one: what another thread reads, since it must not make it.</summary>
    internal Jgs.Devices.DeviceSession? DevicesOrNull => _devices;

    private Jgs.Devices.ProjectSession? _projects;

    /// <summary>The session's open MATLAB project, if any (compiler and SDK plan, stage K20).</summary>
    internal Jgs.Devices.ProjectSession Projects => _projects ??= new Jgs.Devices.ProjectSession();

    /// <summary>
    /// Stops the echo servers <c>echotcpip</c> and <c>echoudp</c> started: they end with the run or the
    /// console session, as fopen's files do (R2025b's end with MATLAB).
    /// </summary>
    internal void StopEchoServers()
    {
        if (_devices is { } devices)
        {
            devices.EchoTcp?.Dispose();
            devices.EchoTcp = null;
            devices.EchoUdp?.Dispose();
            devices.EchoUdp = null;
            devices.StopBluetoothSimulation(); // and jgraph.internal.btsim's radio, the test door's
            devices.StopVisaSimulation(); // and jgraph.internal.visasim's instruments
        }
    }

    /// <summary>Ends the native host, if the session started one; every library it loaded goes with it.</summary>
    internal void StopNativeHost()
    {
        if (OperatingSystem.IsWindows())
        {
            _native?.Stop();
        }
    }

    /// <summary>Clears the output sink's display — the <c>clc</c> builtin. Sinks without a display ignore it.</summary>
    internal void ClearOutput() => _context.Output.Clear();

    /// <summary>The run's working directory (the workspace root, or the batch start folder), or null
    /// when the host supplied none — what <c>dir</c> and <c>path</c> report against.</summary>
    internal string? WorkingDirectory => _context.WorkingDirectory;

    /// <summary>Resolves a script-supplied path through the context's workspace resolver, falling back
    /// to the working directory. Also used by engine-level file access such as the JGS <c>run()</c>.</summary>
    internal string Resolve(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // A deployed program reads a relative name in the current folder, then on its frozen path,
        // where the files it was built with are (K0, path: fileread('inside.txt') read an -a file).
        if (!Path.IsPathRooted(path) && Deployment is not null)
        {
            string here = Path.Combine(CurrentDirectory, path);
            if (File.Exists(here) || Directory.Exists(here))
            {
                return here;
            }

            if (FindOnFrozenPath(path) is { } packaged)
            {
                return packaged;
            }
        }

        // Where cd has moved to comes first: a script that changed folder means files there.
        if (!Path.IsPathRooted(path) && _currentDirectory is { Length: > 0 } moved)
        {
            string inside = Path.Combine(moved, path);
            if (File.Exists(inside) || Directory.Exists(inside))
            {
                return inside;
            }
        }

        // A file run looks in the script's own folder first: `readcsv('data.csv')` in a script means
        // the copy sitting beside it, not one that happens to share its name at the workspace root.
        if (!Path.IsPathRooted(path) && _runScriptDirectory is { Length: > 0 } scriptDir)
        {
            string beside = Path.Combine(scriptDir, path);
            if (File.Exists(beside))
            {
                return beside;
            }
        }

        if (_context.ResolvePath is { } resolve)
            return resolve(path);
        return _context.WorkingDirectory is { Length: > 0 } baseDir && !Path.IsPathRooted(path)
            ? Path.Combine(baseDir, path)
            : path;
    }

    private static string Format(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
