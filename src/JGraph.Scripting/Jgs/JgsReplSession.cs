using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Scripting.Designer;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// A live interactive session for the JGS interpreter, in either dialect. Everything
/// <see cref="JgsRunner.Run"/> builds per run — the host globals, the built-in scope, the interpreter,
/// the <c>run()</c> include builtin — is built <em>once</em> here and reused for every statement, which
/// is what makes variables, functions and figures survive from one prompt to the next.
/// </summary>
/// <remarks>
/// Three things a one-shot run does are deliberately absent between statements, and only happen in
/// <see cref="Clear"/> or <see cref="DisposeAsync"/>: <c>JG.Reset()</c> (figures must stay open, and
/// <c>figure(1)</c> at the prompt must keep meaning the window it already opened), releasing packed
/// buffers (live variables still point at them), and rebuilding the built-in scope. See ADR 0035.
/// </remarks>
internal sealed class JgsReplSession : IScriptSession, IScriptAppRunner, IScriptDependencyAnalysis, IScriptDebuggerHost, IGraphicsEventSession, IWorkspaceCellEditor, JGraph.Scripting.Completion.IScriptCompletionSource, IScriptCodeLocator
{
    private readonly ScriptContext _context;
    private readonly JgsDialect _dialect;

    private JGraphScriptGlobals _globals = null!;
    private JgsEnvironment _environment = null!;
    private Interpreter _interpreter = null!;
    private JgsCallbackDispatcher _dispatcher = null!;
    private Dictionary<string, JgsValue> _pristine = null!;
    private bool _disposed;

    /// <summary>The session's interpreter — for tests that read its counters (M5's scopes).</summary>
    internal Interpreter Interpreter => _interpreter;

    /// <inheritdoc />
    /// <remarks>The session's current folder and workspace root first, which it finds files in before the path's folders.</remarks>
    public IReadOnlyList<string> PathFolders =>
        [.. (_interpreter.Host as JGraphScriptGlobals)?.ImplicitCodeFolders ?? [], .. _interpreter.FunctionPath?.Folders ?? []];

    /// <summary>1 while a statement or an event-pump run owns the interpreter (the two must not
    /// overlap — callbacks themselves run nested inside whichever of the two holds this).</summary>
    private int _busy;

    /// <summary>Creates a session and its first workspace. Resets the figure registry: a new session
    /// is a new workspace, and its figure numbers start from a known state.</summary>
    /// <param name="context">The host services for the session's whole lifetime.</param>
    /// <param name="dialect">The language variant every statement is parsed in.</param>
    /// <param name="language">The engine language name this session reports.</param>
    public JgsReplSession(ScriptContext context, JgsDialect dialect, string language)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _dialect = dialect ?? throw new ArgumentNullException(nameof(dialect));
        Language = language ?? throw new ArgumentNullException(nameof(language));
        Breakpoints = new Debug.JgsBreakpointStore();
        Debugger = Debug.JgsDebugSession.Attached(Breakpoints, _dialect, Language);
        Debugger.ActiveChanged += (_, _) => InstallDebugHook();
        JG.Reset();
        JgsHandleRegistry.Clear();
        Build();
    }

    /// <inheritdoc />
    public string Language { get; }

    /// <summary>
    /// The session's breakpoints (App Designer window plan W11): what <c>dbstop</c>, <c>dbclear</c> and
    /// <c>dbstatus</c> work on, what the host's editors show, what <see cref="Debugger"/> pauses at. They
    /// outlive <c>clear</c>, which rebuilds the interpreter.
    /// </summary>
    public Debug.JgsBreakpointStore Breakpoints { get; }

    /// <summary>
    /// The session's own debugger (W11): hooked into the interpreter while <see cref="Breakpoints"/> holds
    /// anything or a pause is wanted, it pauses whatever runs in the session - a typed statement, a run, an
    /// app's callback - and the host drives it through its Paused and Resumed events and its verbs.
    /// </summary>
    public Debug.JgsDebugSession Debugger { get; }

    /// <summary>Whether a one-shot debug run's hook holds the interpreter (<see cref="ExecuteFileAsync(string, string, IJgsDebugHook, CancellationToken)"/>): the session's own waits.</summary>
    private volatile bool _runHookInstalled;

    /// <summary>The hook the interpreter should carry now: the session's debugger's while it is active, else none.</summary>
    private IJgsDebugHook? ActiveHook => Debugger.IsActive ? Debugger.InterpreterHook : null;

    /// <summary>Puts the session's debugger's hook in, or takes it out, as the debugger's state asks - unless a one-shot run holds the interpreter with its own.</summary>
    private void InstallDebugHook()
    {
        if (!_runHookInstalled && _interpreter is { } interpreter)
        {
            interpreter.DebugHook = ActiveHook;
        }
    }

    // The editor's completion asks the console session for the names only it knows (ADR 0183): the
    // .NET types its assemblies added and the libraries it loaded. Clear rebuilds the interpreter
    // and the globals, so each question reads the current ones.
    private JGraph.Scripting.Completion.IScriptCompletionSource Names =>
        JGraph.Scripting.Jgs.Completion.InteropCompletion.For(_interpreter.NetTypes, () => OperatingSystem.IsWindows() ? _globals.Native : null);

    /// <inheritdoc />
    /// <remarks>The session's own packages and classes first (stage P5), then the .NET names.</remarks>
    public IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> Members(string qualifier)
    {
        IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> own = JGraph.Scripting.Jgs.Completion.PackageCompletion.Members(_interpreter, qualifier);
        IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> net = Names.Members(qualifier);
        return own.Count == 0 ? net : net.Count == 0 ? own : [.. own, .. net];
    }

    /// <inheritdoc />
    public IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> ClassMembers(string className) =>
        JGraph.Scripting.Jgs.Completion.PackageCompletion.ClassMembers(_interpreter, className);

    /// <inheritdoc />
    /// <remarks>
    /// The forms <c>edit</c> takes (stage P5): a path, a name on the path, <c>pkg.f</c>, <c>Thing/extent</c>,
    /// <c>+pkg/f</c>, <c>@Thing/extent</c>, a bare method name, and <c>Thing.extent</c> or <c>pkg.C.stat</c>
    /// read as the class's method file or else its class file. Null for a name no file stands for.
    /// </remarks>
    public string? LocateCodeFile(string name)
    {
        try
        {
            if (JgsCodeTree.DottedParts(name) is { } parts && _interpreter.FunctionPath is { } path)
            {
                if (path.FindDotted(name, out _) is { } member)
                {
                    return member;
                }

                if (parts.Length == 2 && path.ClassMethodFile(parts[0], parts[1]) is { } methodFile)
                {
                    return methodFile;
                }

                string owner = string.Join('.', parts[..^1]);
                return parts.Length > 2
                    ? path.FindDotted(owner, out _)
                    : path.FindAll(owner).FirstOrDefault();
            }

            return JgsBuiltins.ResolveCodeFile(_interpreter, _globals, name, partialPaths: true);
        }
        catch (Exception ex) when (ex is JgsRuntimeException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Libraries() => Names.Libraries();

    /// <inheritdoc />
    public IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> LibraryFunctions(string library) => Names.LibraryFunctions(library);

    /// <inheritdoc />
    /// <remarks>The machine's serial ports and the session's simulated ones, as <c>serialportlist</c> answers them.</remarks>
    public IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> DeviceNames(string function)
    {
        IReadOnlyList<JGraph.Scripting.Completion.CompletionItem> machine = JGraph.Scripting.Jgs.Completion.DeviceCompletion.MachineNames(function);
        if (function != "serialport" || _globals.DevicesOrNull is not { } devices)
        {
            return machine;
        }

        var simulated = devices.SimulatedPorts().Select(static p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (simulated.Count == 0)
        {
            return machine;
        }

        return
        [
            .. machine.Where(m => !simulated.Contains(m.Text))
                .Concat(simulated.Select(static name => JGraph.Scripting.Jgs.Completion.DeviceCompletion.PortItem(name, "simulated serial port")))
                .OrderBy(static i => i.Text, JGraph.Devices.Serial.NaturalOrder.Instance),
        ];
    }

    /// <summary>The session's base workspace, for tests that check what it holds.</summary>
    internal JgsEnvironment Workspace => _environment;

    /// <inheritdoc />
    public Task<ScriptRunResult> ExecuteAsync(string code, string sourceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(sourceId);
        ObjectDisposedException.ThrowIf(_disposed, this);
        // The token is deliberately not passed to ScriptThread.Run: Execute maps cancellation to a
        // failed result, and a token already cancelled at call time would otherwise cancel the task
        // instead.
        return ScriptThread.Run(() => Execute(code, sourceId, cancellationToken));
    }

    /// <inheritdoc />
    public Task<ScriptRunResult> ExecuteFileAsync(string code, string sourceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(sourceId);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ScriptThread.Run(() => Execute(code, sourceId, cancellationToken, asFile: true));
    }

    /// <summary>
    /// Runs a document under <paramref name="hook"/> — how a breakpointed F5 runs <em>inside</em> the
    /// console workspace rather than beside it. The hook is attached for exactly this file and taken
    /// off again after, so the next prompt runs at full speed; everything the file leaves behind
    /// stays, exactly as an undebugged run's would.
    /// </summary>
    /// <param name="code">The complete text of the file being run.</param>
    /// <param name="sourceId">The file's path, or "" for an unsaved document.</param>
    /// <param name="hook">The debugger to attach for this run.</param>
    /// <param name="cancellationToken">Interrupts the run, paused or not.</param>
    internal Task<ScriptRunResult> ExecuteFileAsync(
        string code, string sourceId, IJgsDebugHook hook, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(sourceId);
        ArgumentNullException.ThrowIfNull(hook);
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ScriptThread.Run(() => Execute(code, sourceId, cancellationToken, asFile: true, hook));
    }

    /// <summary>The sink a paused debugger's typed statements report their errors to.</summary>
    internal IScriptOutput Output => _context.Output;

    /// <inheritdoc />
    public string? ComposeCellAssignment(ScriptVariable variable, int row, int column, string text) =>
        JgsCellAssignment.Compose(variable, row, column, text, _dialect);

    /// <inheritdoc />
    public IReadOnlyList<ScriptVariable> GetVariables()
    {
        if (_disposed)
        {
            return Array.Empty<ScriptVariable>();
        }

        using JgsRunningDialect.HostScope hosted = Hosted(); // the pane shows the session's display, on whichever thread asks (ADR 0412)
        return JgsRunner.SnapshotGlobals(_environment, _pristine);
    }

    /// <summary>
    /// The session's dialect for host work on this thread until the scope ends (open item 328, ADR 0412):
    /// a statement, a component's call, an idle drain and the workspace listing read the session's
    /// dialect whatever another session built on the thread since left there.
    /// </summary>
    private JgsRunningDialect.HostScope Hosted() => _interpreter.RunningDialect.Host();

    /// <inheritdoc />
    public void Clear()
    {
        if (_disposed)
        {
            return;
        }

        ReleaseWorkspace();
        JG.Reset();
        JgsHandleRegistry.Clear();
        _interpreter.RunningDialect.End(); // the old workspace's session is over (ADR 0412)
        Build();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            JgsCallbackDispatcher.Install(null);
            ReleaseWorkspace();
            _interpreter.RunningDialect.End(); // no thread reads the session's dialect after it (open item 328, ADR 0412)
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public Task DrainGraphicsEventsAsync(Func<bool>? yieldRequested, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ScriptThread.Run(() => DrainGraphicsEvents(yieldRequested, cancellationToken));
    }

    /// <summary>
    /// An idle pump run: the same ceremony as a statement, wrapped around delivering queued events
    /// instead of parsing code. Losing the race to a real statement is fine — the events stay
    /// queued, and the host tries again when that statement finishes.
    /// </summary>
    private ScriptRunResult DrainGraphicsEvents(Func<bool>? yieldRequested, CancellationToken cancellationToken, bool timers = false)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return ScriptRunResult.Ok(0, Array.Empty<ScriptVariable>());
        }

        _dispatcher.StatementThreadId = Environment.CurrentManagedThreadId;
        using JgsRunningDialect.HostScope hosted = Hosted();
        try
        {
            _globals.BeginRun(null, null);
            _interpreter.BeginStatement(cancellationToken);
            _dispatcher.StatementToken = cancellationToken;
            try
            {
                _dispatcher.Drain(yieldRequested);
                if (timers)
                {
                    _interpreter.Timers?.Drain();
                }

                // .NET's events and delegates from other threads wait for an idle prompt as they do
                // for pause (ADR 0178).
                Net.NetCallbackQueue.DrainCurrent();
                Devices.DeviceEventQueue.DrainCurrent(); // and a device's callbacks (device classes plan)
            }
            catch (Debug.JgsDebugQuitException)
            {
                // Quit Debugging inside a callback (W11): the callback is unwound, the rest of the queue waits for the next drain.
                return ScriptRunResult.Ok(_globals.FiguresShown, GetVariables());
            }
            catch (OperationCanceledException)
            {
                return ScriptRunResult.Failed("Statement was cancelled.");
            }
            finally
            {
                _globals.ShowTouchedFigures();
            }

            return ScriptRunResult.Ok(_globals.FiguresShown, GetVariables());
        }
        finally
        {
            _dispatcher.StatementThreadId = null;
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private ScriptRunResult Execute(
        string code, string sourceId, CancellationToken cancellationToken, bool asFile = false, IJgsDebugHook? hook = null)
    {
        Interlocked.Exchange(ref _busy, 1);
        _dispatcher.StatementThreadId = Environment.CurrentManagedThreadId;
        // A one-shot debug run brings its own hook for this file; otherwise the session's debugger's
        // hook stays in while it is active (W11), so a breakpoint pauses a typed statement too.
        _runHookInstalled = hook is not null;
        _interpreter.DebugHook = hook ?? ActiveHook;
        using JgsRunningDialect.HostScope hosted = Hosted();
        try
        {
            hook?.RunStarting(_interpreter, _environment);
            return ExecuteCore(code, sourceId, cancellationToken, asFile);
        }
        finally
        {
            _runHookInstalled = false;
            _interpreter.DebugHook = ActiveHook;
            _dispatcher.StatementThreadId = null;
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>
    /// Calls the function <paramref name="name"/> with <paramref name="nargout"/> outputs, as a
    /// deployed component's client does (compiler and SDK plan, stage K4): resolved from the base
    /// workspace as <c>feval</c> resolves a name, under a statement's ceremony, on the calling thread,
    /// which is the runtime's engine thread. An error is thrown as the <see cref="JgsException"/> it
    /// was, for the runtime to hand its client; nothing is written to the console for it.
    /// </summary>
    internal JgsValue[] CallFunction(string name, IReadOnlyList<JgsValue> arguments, int nargout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(arguments);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Interlocked.Exchange(ref _busy, 1);
        _dispatcher.StatementThreadId = Environment.CurrentManagedThreadId;
        using JgsRunningDialect.HostScope hosted = Hosted(); // a builtin the client calls answers in the component's dialect (ADR 0412)
        try
        {
            _globals.BeginRun(null, null);
            _interpreter.BeginStatement(cancellationToken);
            _dispatcher.StatementToken = cancellationToken;
            _interpreter.AtPrompt = false;
            try
            {
                return JgsBuiltins.Feval(_interpreter, [JgsValue.Str(name), .. arguments], nargout, 0, 0);
            }
            finally
            {
                _globals.ShowTouchedFigures();
            }
        }
        finally
        {
            _dispatcher.StatementThreadId = null;
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>
    /// When the session's earliest running timer is next due, in <see cref="Environment.TickCount64"/>
    /// milliseconds, or null when none is running (stage K5).
    /// </summary>
    internal long? NextTimerDue => _interpreter.Timers?.NextDue;

    /// <summary>
    /// What a deployed component does between its client's calls (stage K5, <c>k5_client</c>: R2025b's
    /// runtime ran a component's timer while its client slept): the callbacks its windows queued are
    /// delivered and the timers that are due run, under a statement's ceremony, on the calling thread,
    /// which is the runtime's engine thread. A callback's error is reported as at an idle prompt.
    /// </summary>
    internal void RunIdle(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        DrainGraphicsEvents(null, cancellationToken, timers: true);
    }

    /// <summary>The app the designer's last Run of each file made (App Designer's <c>RunningApp</c>), by the file's full name.</summary>
    private readonly Dictionary<string, JgsValue> _designerApps = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public Task<ScriptRunResult> RunAppAsync(string fullFileName, bool singleInstance, CancellationToken cancellationToken) =>
        RunAppAsync(fullFileName, singleInstance, string.Empty, false, cancellationToken);

    /// <inheritdoc />
    public Task<byte[]?> CaptureAppAsync(string fullFileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fullFileName);
        ObjectDisposedException.ThrowIf(_disposed, this);
        string key = System.IO.Path.GetFullPath(fullFileName);
        return ScriptThread.Run(() =>
        {
            using JgsRunningDialect.HostScope hosted = Hosted();
            return DesignRun.Capture(_globals, key);
        });
    }

    /// <inheritdoc />
    public Task<Designer.DesignComponentCheck> CheckComponentAsync(string fullFileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fullFileName);
        ObjectDisposedException.ThrowIf(_disposed, this);
        string key = System.IO.Path.GetFullPath(fullFileName);
        return ScriptThread.Run(() =>
        {
            using JgsRunningDialect.HostScope hosted = Hosted();
            return Designer.DesignRun.CheckComponent(_interpreter, key);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<JGraph.Deploy.DependencyReport> AnalyzeDependenciesAsync(IReadOnlyList<string> files, bool topOnly, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        ObjectDisposedException.ThrowIf(_disposed, this);
        // On the script thread, as a statement runs: the analysis reads the interpreter's path and built-ins.
        return ScriptThread.Run(() =>
        {
            using JgsRunningDialect.HostScope hosted = Hosted();
            return JgsBuiltins.AnalyzeDependencies(_environment, _interpreter, _globals, files, topOnly);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ScriptRunResult> RunAppAsync(string fullFileName, bool singleInstance, string arguments, bool changeFolder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fullFileName);
        ArgumentNullException.ThrowIfNull(arguments);
        ObjectDisposedException.ThrowIf(_disposed, this);
        string key = System.IO.Path.GetFullPath(fullFileName);
        return ScriptThread.Run(() => Execute(
            () => DesignRun.Run(_interpreter, key, singleInstance, _designerApps.GetValueOrDefault(key), arguments, changeFolder,
                made =>
                {
                    if (made is null)
                    {
                        _designerApps.Remove(key);
                    }
                    else
                    {
                        _designerApps[key] = made;
                    }
                }),
            cancellationToken));
    }

    /// <summary>
    /// Runs <paramref name="work"/> on the interpreter under the prompt's ceremony (designer plan DS8:
    /// App Designer's Run): the busy flag, the statement's token, figures shown after, and a failure
    /// reported to the console and answered as a result, as a typed statement's is.
    /// </summary>
    private ScriptRunResult Execute(Action work, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _busy, 1);
        _dispatcher.StatementThreadId = Environment.CurrentManagedThreadId;
        using JgsRunningDialect.HostScope hosted = Hosted();
        try
        {
            _globals.BeginRun(null, null);
            return Guarded(work, string.Empty, cancellationToken);
        }
        finally
        {
            _dispatcher.StatementThreadId = null;
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private ScriptRunResult ExecuteCore(string code, string sourceId, CancellationToken cancellationToken, bool asFile)
    {
        _globals.BeginRun(asFile ? ScriptDirectoryOf(sourceId) : null, asFile ? sourceId : null);
        return Guarded(
            () =>
            {
                IReadOnlyList<Stmt> program = asFile && JgsPcode.IsPcode(sourceId)
                    ? JgsPcode.Load(sourceId) // an mcc -j program's main (K3b)
                    : Parser.Parse(code, sourceId, _dialect);
                _interpreter.AtPrompt = !asFile; // where 'clear import' is allowed (ADR 0176)

                // A deployed program's file runs the startup it was built with first, and its main
                // gets the command line's arguments (K1).
                ScriptDeployment? deployment = asFile ? _context.Deployment : null;
                if (deployment is not null)
                {
                    JgsDeployedMain.RunStartup(_interpreter, deployment);
                }

                _interpreter.Run(program);
                if (asFile)
                {
                    // A file that is nothing but function definitions is a MATLAB function file: running
                    // it means calling its main function. Prompt input never takes this branch.
                    JgsRunner.InvokeMainIfFunctionFile(program, _interpreter,
                        deployment is null ? null : JgsDeployedMain.Arguments(_interpreter, deployment));
                }
            },
            sourceId, cancellationToken);
    }

    /// <summary>Runs <paramref name="work"/> as one statement: its errors are the console's and the result's.</summary>
    private ScriptRunResult Guarded(Action work, string sourceId, CancellationToken cancellationToken)
    {
        _interpreter.BeginStatement(cancellationToken);
        _dispatcher.StatementToken = cancellationToken;
        try
        {
            work();
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Ok(_globals.FiguresShown, GetVariables());
        }
        catch (Exception ex) when (ScriptExitException.Unwrap(ex) is { } exit)
        {
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Exited(exit.ExitCode, _globals.FiguresShown, GetVariables());
        }
        catch (JgsException ex) when (_context.Deployment is not null)
        {
            // A deployed program's uncaught error: R2025b's report and exit code (K1).
            JgsDeployedMain.WriteReport(_context.Output, ex);
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Exited(ScriptDeployment.UncaughtErrorExitCode, _globals.FiguresShown, GetVariables());
        }
        catch (JgsException ex)
        {
            // A failed statement leaves the workspace as it stands — that is the point of a prompt.
            // Whatever ran before the error keeps its effect, exactly as MATLAB does.
            // A -batch -showfigures run's session prints what plain -batch prints: R2025b's report (open item 365, ADR 0399).
            ScriptDiagnostic diagnostic = ScriptDiagnostic.For(ex, sourceId);
            _context.Output.WriteError(JgsRunner.BatchReport(ex, _context, _interpreter) ?? diagnostic.ToString());
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Failed(ex.Message, new[] { diagnostic }, (ex as JgsRuntimeException)?.Identifier);
        }
        catch (Debug.JgsDebugQuitException)
        {
            // dbquit, Quit Debugging (W11): the paused statement is unwound and nothing is said of it, as R2025b says nothing.
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Ok(_globals.FiguresShown, GetVariables());
        }
        catch (OperationCanceledException)
        {
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Failed("Statement was cancelled.");
        }
        catch (Exception ex)
        {
            // A defect in this build, not in the statement (M76). A prompt above all must survive
            // one: the workspace stands, the session goes on, and the statement is reported failed.
            var diagnostic = new ScriptDiagnostic(0, 0,
                $"Internal error: {ex.GetType().Name}: {ex.Message}", IsError: true);
            _context.Output.WriteError(diagnostic.ToString());
            _globals.ShowTouchedFigures();
            return ScriptRunResult.Failed(diagnostic.Message, new[] { diagnostic });
        }
    }

    /// <summary>
    /// The folder a file run's relative paths are tried against. The source id is the document's path
    /// when it has one; an unsaved document passes an empty id and simply has no folder of its own.
    /// </summary>
    private static string? ScriptDirectoryOf(string sourceId) =>
        sourceId.Length > 0 && System.IO.Path.IsPathRooted(sourceId)
            ? System.IO.Path.GetDirectoryName(sourceId)
            : null;

    private void Build()
    {
        _globals = new JGraphScriptGlobals(_context);
        _environment = JgsBuiltins.CreateGlobals(_globals, CancellationToken.None, _dialect);

        // The interpreter's token is replaced per statement by BeginStatement; the one it is
        // constructed with only covers the (impossible) window before the first statement.
        // The echo goes where disp's text goes, so evalc captures it and the diary records it, as
        // MATLAB's do (ADR 0174 found evalc('x') answering '' while x's echo reached the console).
        JGraphScriptGlobals globals = _globals;
        _interpreter = new Interpreter(_environment, CancellationToken.None, hook: null,
            echo: line => globals.print(line), _dialect);
        _interpreter.Host = _globals;
        // The session's debugger follows the interpreter through clear's rebuild (W11); the debug
        // words reach the store and the debugger through the host.
        _globals.Breakpoints = Breakpoints;
        _globals.Debugger = Debugger;
        Debugger.Bind(_interpreter, _environment);
        _interpreter.DebugHook = ActiveHook;
        JgsRunner.DefineRunBuiltin(_environment, _interpreter, _globals);
        JgsBuiltins.RegisterEvalBuiltins(_environment, _interpreter, _globals);
        JgsBuiltins.RegisterSessionBuiltins(_environment, _globals);
        JgsWorkspaceIo.DefineSaveLoad(_environment, _globals, _interpreter,
            () => ReferenceEquals(_interpreter.CurrentFrame, _environment) ? UserVariables() : _interpreter.CurrentFrame.Variables.Where(p => !_interpreter.CurrentFrame.IsFunctionBinding(p.Key)).Select(p => (p.Key,p.Value)),
            () => _interpreter.CurrentFrame);
        JgsRunner.DefineWorkspaceBuiltins(_environment, _interpreter, _context.Output, () => _pristine);
        JgsBuiltins.RegisterDeploymentBuiltins(_environment, _interpreter, _globals); // last: a deployed session replaces some of the above (K1)
        _environment.Builtins.Seal();

        _pristine = _environment.Locals.ToDictionary(
            static p => p.Key, static p => p.Value, StringComparer.Ordinal);

        // A figure window outlives the run that drew it, so its clicks come back to this session —
        // queued, and delivered on the script thread. Nothing runs the interpreter on a window's
        // thread: a click during a running statement waits at the next drain point instead of being
        // dropped, and the callback gets the 16 MB script stack it was written for.
        _dispatcher = new JgsCallbackDispatcher(_globals, _context) { Interpreter = _interpreter };
        JgsCallbackDispatcher.Install(_dispatcher);
    }

    /// <summary>The user-created (or rebound) names and their values, the set <c>whos</c> lists.</summary>
    private IEnumerable<(string Name, JgsValue Value)> UserVariables()
    {
        foreach ((string name, JgsValue value) in _environment.Locals)
        {
            if (!_pristine.TryGetValue(name, out JgsValue? original) || !ReferenceEquals(original, value))
            {
                yield return (name, value);
            }
        }
    }

    private void ReleaseWorkspace()
    {
        _globals.CloseAllFiles();
        _globals.StopEchoServers();
        _globals.StopNativeHost(); // the console session's host ends with it (ADR 0180)
        JgsRunner.DisposeBuffers(UserVariables().Select(static pair => pair.Value));
    }

}
