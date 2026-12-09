using JGraph.Data;
using System.Globalization;
using System.Numerics;
using System.Text;
using JGraph.Numerics;

using JGraph.Imaging;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// A tree-walking evaluator for the JGS language. It runs a parsed program against a global environment
/// (seeded with the built-ins), supporting variables, arrays, closures, control flow, and element-wise
/// numeric operators. Runaway scripts are bounded three ways: a per-statement step budget, a call-depth
/// limit, and a cooperative cancellation check — so even a tight <c>while true {}</c> loop is interruptible.
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>
    /// The statements a run may execute before it is stopped as runaway: none by default, as in
    /// R2025b, where a long script runs until it ends or is interrupted. The Stop button, Ctrl+C and
    /// a caller's token end a runaway loop through the cancellation check beside this one. The old
    /// 50 million ended legitimate work (open item 359: eight passes of the head2head scripts in one
    /// GUI Run). Settable so a test can place a limit inside a compiled loop (ADR 0160) and compare
    /// the state both roads leave.
    /// </summary>
    internal static long MaxSteps { get; set; } = long.MaxValue;

    // MATLAB's default RecursionLimit is 500; 512 gives ported code that depth with a little
    // headroom. Every script entry point runs on a ScriptThread 16 MB stack, so this limit trips
    // as a catchable script error long before the native stack is in danger.
    private const int MaxCallDepth = 512;

    /// <summary>The declaration of the function body currently executing (null at script level) —
    /// what <c>persistent</c> keys its storage by.</summary>
    private FnStmt? _currentFunction;

    /// <summary>
    /// Each function's persistent variables, surviving across calls for the session's life: a slot
    /// workspace a function, the one binding every frame of it reads and writes (M9, ADR 0166).
    /// </summary>
    private readonly Dictionary<FnStmt, JgsEnvironment> _persistents = [];

    /// <summary>
    /// The functions with a frame on the call stack, innermost last, once for each frame — what a
    /// <c>clear functions</c> asks before it resets a function's persistents or unloads its file.
    /// </summary>
    private readonly List<FnStmt> _activeFunctions = [];

    // The line each active function was called from, one for one with _activeFunctions: what the
    // frames an error did not unwind through - the catching function and its callers - report.
    private readonly List<int> _activeCallLines = [];

    /// <summary>
    /// The script files that are running, innermost last. A script's own functions live with the
    /// script, and R2025b clears none of them while it runs — they are idle on the call stack and
    /// still in use.
    /// </summary>
    private readonly List<string> _runningScripts = [];

    /// <summary>
    /// Names of functions JGS code has defined at the global scope. JGS keeps its lexical closures in
    /// the workspace, and this set is how <c>clear</c> tells them apart from a variable that merely
    /// holds a handle. The MATLAB dialect keeps a file's functions with the file (see
    /// <see cref="FunctionFile"/>), so nothing of its lands here.
    /// </summary>
    internal HashSet<string> ScriptFunctionNames { get; } = new(StringComparer.Ordinal);

    private readonly JgsEnvironment _globals;

    /// <summary>
    /// Where variables a <c>global</c> statement declared actually live.
    /// </summary>
    /// <remarks>
    /// MATLAB's global workspace is not its base workspace. A script's own <c>counter</c> and a
    /// <c>global counter</c> are two different variables, and storing globals in the base environment
    /// made them one — so a helper's <c>global counter</c> overwrote the script's local of that name.
    /// This scope has no parent, which is what keeps it unreachable except through a declaration.
    /// </remarks>
    private readonly JgsEnvironment _globalWorkspace = new();

    // The one place a name's meaning is decided (M145), and the file the running code came from,
    // which the resolver will read for a file's own functions and nothing else reads.
    private readonly JgsNameResolver _resolver;
    private string _currentFile = "";
    private FunctionFile? _currentStorage;

    // Every file's own functions by source id (M145, step 5): the main script's, each path file's,
    // each script's run by name. A function lives with its file and in no workspace, so the resolver
    // answers a name from the running file's storage and never by walking into another file's — or
    // the script's — workspace. Keyed the way the file system compares paths.
    private readonly Dictionary<string, FunctionFile> _files = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private CancellationToken _cancellationToken;
    private IJgsDebugHook? _hook;
    private readonly Action<string>? _echo;

    /// <summary>How many <c>try</c> bodies are executing, across frames: an error raised inside one is a caught error to the debugger (W11).</summary>
    private int _tryDepth;
    // 'end' resolves against the top entry: the extents of the value being subscripted, and which
    // subscript slot is being evaluated. Two entries make A(end, end) mean the last row and the last
    // column rather than the last element twice.
    private readonly List<IndexContext> _indexContext = new();

    /// <summary>
    /// One entry of the <c>end</c> stack: the extents of the value being subscripted - or how to
    /// read them, when the read runs script code and has to happen where <c>end</c> stands in the
    /// subscript (V6, #147: <c>o.p(idx_l():end)</c> on a property with a get method is
    /// <c>idx;get</c>, left to right) - and the subscript slot being evaluated.
    /// </summary>
    private sealed class IndexContext(int[]? extents, Func<int[]>? compute, int slot)
    {
        private int[]? _extents = extents;

        public int Slot => slot;

        /// <summary>The extents, read on the first <c>end</c> when they were given lazily.</summary>
        public int[] Extents => _extents ??= compute!();
    }

    private readonly Action _cancelCheck; // per-chunk poll inside packed operations
    private long _steps;
    private int _callDepth;

    // How deep in nested blocks execution is: 1 in the outermost block of the program being run.
    private int _blockDepth;

    /// <summary>
    /// Counts top-level statements: bumped once per statement of the outermost block, and not at
    /// all inside a loop body, a function, or a statement evaluated from within another. The file
    /// index re-reads folder times at most once per value of this, which is what makes "a file
    /// another program dropped is seen at the next prompt line" cost a loop nothing (M145).
    /// </summary>
    internal int StatementEpoch { get; private set; }

    /// <summary>
    /// The line of the statement running in the innermost frame: set by each block as a statement starts and put
    /// back to the call's line when a function returns. A built-in's warning reads it for its backtrace, which
    /// R2025b's <c>-batch</c> prints under the warning as it does under <c>warning(...)</c>'s (open item 365, ADR 0399).
    /// </summary>
    internal int StatementLine { get; private set; }

    /// <summary>Creates an interpreter over a prepared <paramref name="globals"/> environment.</summary>
    /// <param name="globals">The global environment, seeded with the built-ins.</param>
    /// <param name="cancellationToken">Checked cooperatively before every statement.</param>
    /// <param name="hook">The debug hook, or null for a plain full-speed run.</param>
    /// <param name="echo">Sink for MATLAB-style console echo of unsuppressed statement results, or
    /// null to disable echo entirely.</param>
    /// <param name="dialect">The language variant being run, or null for <see cref="JgsDialect.Jgs"/>.</param>
    public Interpreter(
        JgsEnvironment globals,
        CancellationToken cancellationToken,
        IJgsDebugHook? hook = null,
        Action<string>? echo = null,
        JgsDialect? dialect = null)
    {
        _globals = globals;
        CurrentFrame = globals;
        Lifetimes = new JgsLifetime(this);
        globals.InstallLifetimes(Lifetimes);
        _globalWorkspace.Lifetimes = Lifetimes;
        _resolver = new JgsNameResolver(this, _globalWorkspace);
        _cancellationToken = cancellationToken;
        _hook = hook;
        _echo = echo;

        // The running dialect is one slot shared with the built-ins registered into the workspace's
        // layer (V11, ADR 0172): CreateGlobals made it, and a bare layer gets one here. A workspace
        // built for one dialect cannot be run under another - the registrars already read theirs.
        JgsBuiltinLayer? layer = globals.HasBuiltinLayer ? globals.Builtins : null;
        if (layer?.Dialect is { } shared)
        {
            if (dialect is not null && dialect != shared.Session)
            {
                throw new InvalidOperationException(
                    $"The workspace was built for the {shared.Session.Name} dialect and cannot run {dialect.Name}.");
            }

            _running = shared;
        }
        else
        {
            _running = new JgsRunningDialect(dialect ?? JgsDialect.Jgs);
            if (layer is not null)
            {
                layer.Dialect = _running;
            }
        }

        // Packed operations run in ~4M-element chunks and poll this between chunks, so Stop
        // interrupts a 100M-element elementwise statement mid-flight instead of after it.
        _cancelCheck = () => _cancellationToken.ThrowIfCancellationRequested();

        // plus/minus/mldivide/… are the operators under function names, so only something that can
        // apply an operator may declare them. They go into the built-in layer under `globals` like
        // every other built-in, before the workspace owner seals it.
        JgsBuiltins.RegisterOperatorFunctions(globals, this);
    }

    private readonly JgsRunningDialect _running;

    /// <summary>
    /// The dialect of the code that is running; every JGS/MATLAB difference reads from it. Code
    /// carries its dialect (V11, ADR 0172): a function, an anonymous function, a script and a class
    /// method enter the dialect they were parsed in for their body, whoever calls them, so a
    /// <c>.m</c> function called from JGS indexes 1-based, binds its parameters by value and
    /// concatenates its brackets, and a JGS closure called from MATLAB code keeps JGS's meaning.
    /// </summary>
    public JgsDialect Dialect => _running.Current;

    /// <summary>
    /// The dialect the session was built with - the host's, which the prompt parses in and the
    /// shadowing warning reads; never what the running code means by an index or a bracket.
    /// </summary>
    internal JgsDialect SessionDialect => _running.Session;

    /// <summary>The slot the built-ins read the running dialect from; the interpreter-backed registrars capture it.</summary>
    internal JgsRunningDialect RunningDialect => _running;

    /// <summary>
    /// Makes <paramref name="dialect"/> the running one until the returned token is disposed, which
    /// puts the caller's back - a <c>using</c> at every entry into a body of code, so an exception
    /// or a cancellation unwinds it. The entries: a function body and its parameter binding, an
    /// anonymous body, a script run as the program or by name, a class default and validator, a
    /// constructor, and the paused debugger's prompt.
    /// </summary>
    internal DialectContext EnterDialect(JgsDialect dialect)
    {
        JgsDialect previous = _running.Current;
        // Code is running on this thread until the token goes (ADR 0362), and the thread reads what it
        // read before when it goes - another session's code around this one included (ADR 0412).
        JgsRunningDialect.Saved saved = _running.Enter(dialect);
        return new DialectContext(this, previous, saved);
    }

    /// <summary>The token <see cref="EnterDialect"/> hands out; disposing it restores the caller's dialect.</summary>
    internal readonly struct DialectContext(Interpreter interpreter, JgsDialect previous, JgsRunningDialect.Saved saved) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose() => interpreter._running.Leave(previous, saved);
    }

    /// <summary>
    /// The MATLAB search path, or null when this run has none (JGS, and hosts that never built one).
    /// The resolver asks it after the workspace, the running file's own functions, the built-in
    /// method table and the file's <c>private/</c> folder, and before the built-in layer — see
    /// <see cref="JgsNameResolver"/> for the order and <see cref="JgsFunctionPath"/> for the folders.
    /// </summary>
    internal JgsFunctionPath? FunctionPath { get; set; }

    /// <summary>The message of the last error a <c>try</c> caught — what <c>lasterr</c> reports.</summary>
    internal string LastError { get; set; } = string.Empty;

    /// <summary>The identifier of the last error a <c>try</c> caught, for <c>lasterror</c>.</summary>
    internal string LastErrorIdentifier { get; set; } = string.Empty;

    /// <summary>
    /// The frames an error unwound through, as the struct array <c>ME.stack</c> is (a real one since
    /// M65). An error raised at the top level unwound through nothing and gets an empty stack, which
    /// is MATLAB's answer too.
    /// </summary>
    /// <remarks>
    /// V6 (ADR 0167): the stack goes on past the catch. The frames the error unwound through come
    /// first; after them the function that caught it - at the line of the call it was waiting on -
    /// and that function's callers, each at the line it called from, as R2025b's stack does.
    /// <c>throwAsCaller</c> leaves out the frame that called it.
    /// </remarks>
    private JgsValue StackOf(JgsRuntimeException error) => StackOf(error, out _);

    /// <summary>
    /// <see cref="StackOf(JgsRuntimeException)"/>, and what its report needs beside the stack (open item 336,
    /// ADR 0378): each frame's report name where the stack's does not say it, and the anchor of the expression
    /// it ran - the frames the error left and the one that caught it, whose filters saw the error go by.
    /// </summary>
    private JgsValue StackOf(JgsRuntimeException error, out ReportInfo report)
    {
        var listed = new List<(string Name, string File, int Line)>(error.Frames.Count);
        var marks = new List<(string? Shown, ReportAnchor? Anchor)>(error.Frames.Count + 2);
        for (int f = 0; f < error.Frames.Count; f++)
        {
            (string name, string file, int at) = error.Frames[f];
            listed.Add((name, FileOfFrame(file), at));
            marks.Add((error.ShownNameAt(f), error.AnchorAt(f)));
        }

        if (error.DropsThrowingFrame && listed.Count > 0)
        {
            listed.RemoveAt(0);
            marks.RemoveAt(0);
        }

        int caught = error.Frames.Count; // the frame whose try caught the error, the first one still running
        int line = error.PendingLine;
        int other = _otherFrames.Count - 1;
        for (int i = _activeFunctions.Count - 1; i >= -1; i--)
        {
            // The anonymous bodies and scripts still running above function i (open item 334, ADR 0368).
            for (; OtherFrameDepth(other) == i + 1; other--)
            {
                (string otherName, string otherFile, int otherLine, int callLine) = OtherFrame(other, line);
                line = callLine;
                if (HiddenFrame(otherName))
                {
                    continue; // R2025b lists no frame for it (open item 336)
                }

                listed.Add((otherName, otherFile, otherLine));
                marks.Add((null, marks.Count == caught - (error.DropsThrowingFrame ? 1 : 0) ? error.AnchorAt(caught) : null));
            }

            if (i < 0)
            {
                break;
            }

            listed.Add((FrameNameOf(_activeFunctions[i]), FileOfFrame(_activeFunctions[i].SourceId), line));
            marks.Add((null, marks.Count == caught - (error.DropsThrowingFrame ? 1 : 0) ? error.AnchorAt(caught) : null));
            line = _activeCallLines[i];
        }

        // The script whose top level is running is a frame of its own in R2025b (open item 13): an
        // error at its top level has one frame naming it, and one deeper ends with it.
        if (Dialect.IsMatlab && MainScriptPath.Length > 0 && Path.GetExtension(MainScriptPath).Equals(".m", StringComparison.OrdinalIgnoreCase)
            && !listed.Exists(frame => frame.File.Equals(MainScriptPath, StringComparison.OrdinalIgnoreCase)
                && frame.Name == Path.GetFileNameWithoutExtension(MainScriptPath)))
        {
            listed.Add((Path.GetFileNameWithoutExtension(MainScriptPath), MainScriptPath, line));
            marks.Add((null, marks.Count == caught - (error.DropsThrowingFrame ? 1 : 0) ? error.AnchorAt(caught) : null));
        }

        var frames = new (string Name, int Line, string? Shown, ReportAnchor? Anchor)[listed.Count];
        for (int f = 0; f < frames.Length; f++)
        {
            frames[f] = (listed[f].Name, listed[f].Line, marks[f].Shown, marks[f].Anchor);
        }

        report = new ReportInfo(frames, error.ShowsRaisingFrame, error.PlacedOutsideFrame ? 0 : error.Line, error.Column);
        return JgsBuiltins.StackValue(listed);
    }

    /// <summary>
    /// The functions running now, innermost first, each with the line executing in it (<c>dbstack</c>, App
    /// Designer window plan W11): the innermost at <paramref name="line"/>, the line the call was made from,
    /// and every caller at the call it is waiting on; the script whose top level is running last, as
    /// <see cref="StackOf(JgsRuntimeException)"/> lists it for an error. Empty at a prompt with nothing running.
    /// </summary>
    internal List<(string Name, string File, int Line)> CurrentStack(int line)
    {
        var listed = new List<(string Name, string File, int Line)>();
        int other = _otherFrames.Count - 1;
        for (int i = _activeFunctions.Count - 1; i >= -1; i--)
        {
            // An anonymous body or a script run by name entered while function i was innermost sits
            // above it (open item 302, ADR 0366).
            for (; OtherFrameDepth(other) == i + 1; other--)
            {
                (string otherName, string otherFile, int otherLine, int callLine) = OtherFrame(other, line);
                line = callLine;
                if (!HiddenFrame(otherName)) // R2025b's dbstack leaves it out (open item 336)
                {
                    listed.Add((otherName, otherFile, otherLine));
                }
            }

            if (i < 0)
            {
                break;
            }

            FnStmt active = _activeFunctions[i];
            string name = AnyClasses && CurrentFrame.ClassContext is { } running && i == _activeFunctions.Count - 1 && running.DeclaresMethod(active)
                ? $"{running.StackName}.{active.Name}" // W.stkn for a method of pkg.W (P2, measured)
                : FrameNameOf(active);
            listed.Add((name, FileOfFrame(active.SourceId), line));
            line = _activeCallLines[i];
        }

        if (Dialect.IsMatlab && MainScriptPath.Length > 0 && Path.GetExtension(MainScriptPath).Equals(".m", StringComparison.OrdinalIgnoreCase)
            && !listed.Exists(frame => frame.File.Equals(MainScriptPath, StringComparison.OrdinalIgnoreCase)
                && frame.Name == Path.GetFileNameWithoutExtension(MainScriptPath)))
        {
            listed.Add((Path.GetFileNameWithoutExtension(MainScriptPath), MainScriptPath, line));
        }

        return listed;
    }

    /// <summary>The file this run's own code came from, for the frames whose code carries no source id.</summary>
    internal string MainScriptPath { get; set; } = string.Empty;

    private string FileOfFrame(string sourceId) => sourceId.Length > 0 ? sourceId : MainScriptPath;

    /// <summary>
    /// The environment of the innermost running function, or the globals when the script itself is
    /// running. It is the scope <c>eval</c> evaluates in and <c>exist</c>/<c>who</c> answer about,
    /// which is why it tracks function frames rather than every block.
    /// </summary>
    internal JgsEnvironment CurrentFrame { get; private set; } = null!;

    /// <summary>
    /// The frame that called the innermost running function, or null when nothing has been called and
    /// the script itself is running. This is the workspace <c>evalin('caller', …)</c> and
    /// <c>assignin('caller', …)</c> mean, and it is one frame of history rather than a full stack
    /// because one frame is the whole of what MATLAB's workspace words can name.
    /// </summary>
    internal JgsEnvironment? CallerFrame { get; private set; }

    /// <summary>
    /// The call expression that created the innermost function frame, or null at the top level.
    /// <c>inputname</c> reads its argument list to name the caller's variables.
    /// </summary>
    internal CallExpr? CurrentCall { get; private set; }

    /// <summary>
    /// The expression the running method was read off when the call was <c>obj.m(x)</c> - the
    /// receiver, which is the method's first argument and what <c>inputname(1)</c> names (V9.2,
    /// measured: <c>b.inp(x)</c> answers <c>b</c> then <c>x</c>, as <c>inp(b, x)</c> does).
    /// </summary>
    internal Expr? CurrentReceiver { get; private set; }

    /// <summary>The call being made right now, handed to the frame it is about to create.</summary>
    private CallExpr? _pendingCall;
    private Expr? _pendingReceiver;
    internal CallExpr? PendingCall => _pendingCall;

    /// <summary>
    /// Whether the innermost running code is a script - the main program, or a script file a
    /// function ran by name - rather than a function's body. <c>inputname</c> refuses there (V9.2).
    /// </summary>
    internal bool InScript => _inScript;

    /// <summary>
    /// The name of the function whose body is running, or empty in a script or at the top: what
    /// whos answers as each variable's <c>nesting.function</c> (open item 128).
    /// </summary>
    internal string RunningFunctionName => _inScript ? string.Empty : _currentFunction?.Name ?? string.Empty;

    private bool _inScript;

    /// <summary>The file a piece of code came from, or the main script's path for code with no file.</summary>
    internal string FileOfCode(string sourceId) => FileOfFrame(sourceId);

    /// <summary>
    /// Runs <paramref name="body"/> with <paramref name="call"/> as the pending call and puts the
    /// previous one back afterwards — how <c>builtin('table', A, B)</c> hands the <c>table</c>
    /// wrapper a call site without the selector in it, how <c>feval(f, x)</c> hands <c>f</c> the
    /// call minus itself (V9.2), and how a nested forward sees its own.
    /// </summary>
    internal T WithPendingCall<T>(CallExpr? call, Func<T> body)
    {
        CallExpr? previous = _pendingCall;
        Expr? previousReceiver = _pendingReceiver;
        _pendingCall = call;
        _pendingReceiver = null;
        try
        {
            return body();
        }
        finally
        {
            _pendingCall = previous;
            _pendingReceiver = previousReceiver;
        }
    }

    /// <summary>
    /// Hands the call site to the frame <paramref name="callee"/> is about to open (V9.2, ADR 0170):
    /// the written call, with the receiver of a dotted method call beside it, or nothing for a
    /// builtin that will call script code with no argument syntax of its own (<c>cellfun</c>,
    /// <c>arrayfun</c>, a callback), so that <c>inputname</c> in the callback answers '' as R2025b's
    /// does rather than reading the builtin's own arguments. <c>feval</c> forwards its own.
    /// </summary>
    private void SetPendingCall(IJgsCallable callee, CallExpr? call, Expr? receiver)
    {
        bool cleared = callee is BuiltinFunction { RunsScript: true, ForwardsCallSite: false }
            or NamedHandle { Captured: BuiltinFunction { RunsScript: true, ForwardsCallSite: false } };
        _pendingCall = cleared ? null : call;
        _pendingReceiver = cleared ? null : receiver;
    }

    /// <summary>The global environment — <c>evalin('base', …)</c>'s workspace.</summary>
    internal JgsEnvironment Globals => _globals;

    /// <summary>The exact-lifetime tracker of this run (V10, ADR 0171): what destroys a handle when its last holder goes.</summary>
    internal JgsLifetime Lifetimes { get; }

    /// <summary>
    /// How deep in nested blocks the running statement is — the depth a queued lifetime check is
    /// keyed by, so a temporary of a statement that is still running (a loop over a literal, a
    /// call's argument) is examined only once that statement has completed.
    /// </summary>
    internal int BlockDepth => _blockDepth;

    /// <summary>The run's host, where a destructor's failure is reported as a warning (V10); null in a bare interpreter.</summary>
    internal JGraphScriptGlobals? Host { get; set; }

    // The entry wrappers a write walked through on its way to the slot it wrote (V10): a tracked
    // value stored at the end of c{1}{2} makes c{1} tracked, and this is how c learns of it.
    private readonly List<JgsValue> _writeOwners = new();

    /// <summary>
    /// A store through the gate put something with an exact lifetime into a container reached
    /// through others: each owner on the way is scanned, so the outermost's death reaches it.
    /// </summary>
    private void NoteTrackedStore(JgsValue value)
    {
        if (_writeOwners.Count == 0 || !JgsLifetime.MayTrack(value))
        {
            return;
        }

        foreach (JgsValue owner in _writeOwners)
        {
            JgsLifetime.OwnerOfTrackedStore(owner, value);
        }

        _writeOwners.Clear();
    }

    /// <summary>
    /// The run's timers (V6, #105), drained at every statement boundary while one is armed — the
    /// drain point R2025b has too, where a <c>TimerFcn</c> due during a busy loop runs between two
    /// iterations. Set by the timer builtins' registrar; null in a run without them.
    /// </summary>
    internal JgsTimerScheduler? Timers { get; set; }

    /// <summary>The resolver every name goes through; the built-ins that take a name ask it too.</summary>
    internal JgsNameResolver Resolver => _resolver;

    /// <summary>
    /// The file the running code came from: the script's, a called function's, the closure's for an
    /// anonymous body, the class's for a property default — "" for code with no file behind it. A
    /// piece of interpreter state of its own, because most of the entries that evaluate code never
    /// swap the frame; see <see cref="EnterFile"/>.
    /// </summary>
    internal string CurrentFile => _currentFile;

    /// <summary>
    /// Makes <paramref name="file"/> the current file until the returned token is disposed, which
    /// puts the previous one back — a <c>using</c> at every entry, so an exception, a cancellation
    /// or a re-entrant call unwinds it. The entries: a function body, a script run by name, an
    /// anonymous body, a class default or validator, the paused debugger's prompt, and the run itself.
    /// </summary>
    internal FileContext EnterFile(string file)
    {
        string previous = _currentFile;
        FunctionFile? previousStorage = _currentStorage;
        SetFile(file);
        return new FileContext(this, previous, previousStorage);
    }

    /// <summary>The token <see cref="EnterFile"/> hands out; disposing it restores the file it replaced.</summary>
    internal readonly struct FileContext(Interpreter interpreter, string previous, FunctionFile? previousStorage) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose() => interpreter.RestoreFile(previous, previousStorage);
    }

    // The file and its storage move together: the storage is looked up once per entry rather than
    // once per name, and put back with the file. A file that has none yet — a class file, whose
    // methods are the class's and not the file's — gets empty storage, which is what carries its
    // private/ folder.
    private void SetFile(string file)
    {
        _currentFile = file;
        if (!_files.TryGetValue(file, out _currentStorage) && file.Length > 0)
        {
            _currentStorage = FileFor(file);
        }
    }

    private void RestoreFile(string file, FunctionFile? storage)
    {
        _currentFile = file;
        _currentStorage = storage;
    }

    // --- Function storage (M145, step 5) ----------------------------------------------------------

    /// <summary>The storage for <paramref name="sourceId"/>'s functions, made on first use.</summary>
    internal FunctionFile FileFor(string sourceId)
    {
        if (!_files.TryGetValue(sourceId, out FunctionFile? file))
        {
            file = new FunctionFile(sourceId, NewFileScope());
            _files[sourceId] = file;
            if (string.Equals(sourceId, _currentFile, StringComparison.Ordinal))
            {
                _currentStorage = file; // the running file just got storage: keep the cached pair true
            }
        }

        return file;
    }

    /// <summary>
    /// Fresh storage for <paramref name="sourceId"/>, replacing whatever an earlier load made — how a
    /// re-read of an edited file drops the functions the edit removed. A handle taken before keeps
    /// the <see cref="UserFunction"/> it holds, so it keeps working.
    /// </summary>
    internal FunctionFile ReplaceFile(string sourceId)
    {
        var file = new FunctionFile(sourceId, NewFileScope());
        _files[sourceId] = file;
        if (string.Equals(sourceId, _currentFile, StringComparison.Ordinal))
        {
            _currentStorage = file;
        }

        return file;
    }

    /// <summary>
    /// A scope for a file's functions — or a class's — to close over: a child of the built-in
    /// layer, not of the base workspace, so the walk from a frame reaches parameters, nested
    /// functions and built-ins and never a variable of the script. A workspace built without a
    /// layer (bare interpreters in tests) keeps the old parent.
    /// </summary>
    internal JgsEnvironment NewFileScope() => new(_globals.HasBuiltinLayer ? _globals.Builtins.Root : _globals);

    /// <summary>
    /// Hoists <paramref name="fn"/>, a file-level declaration of <paramref name="sourceId"/>, into
    /// that file's storage — or, for JGS, into the workspace, where its closures have always lived.
    /// </summary>
    internal void Hoist(FnStmt fn, string sourceId)
    {
        // Where a declaration lives is the declaring code's rule, not the running code's: the
        // debugger's live edit hoists a .m file's function while the run is paused in JGS.
        if (fn.Dialect.IsMatlab)
        {
            FunctionFile file = FileFor(sourceId);
            file.Declare(fn.Name, JgsValue.Function(new UserFunction(fn, file.Scope, this)));
        }
        else
        {
            _globals.DeclareFunction(fn.Name, JgsValue.Function(new UserFunction(fn, _globals, this)));
            ScriptFunctionNames.Add(fn.Name);
        }
    }

    /// <summary>
    /// Drops the persistent variables of every function that is not running — what <c>clear all</c>
    /// and <c>clear functions</c> do beside forgetting the loaded files, so the next call of a
    /// function starts its persistents empty as MATLAB's does.
    /// </summary>
    /// <remarks>
    /// A function whose file has a frame on the call stack keeps its slots (R2025b, #72): the frames
    /// hold the binding, not a copy of it, so dropping it under them would unbind a variable
    /// mid-statement, and MATLAB does not clear a function that is executing. Neither does it clear
    /// the functions of a script that is running.
    /// </remarks>
    internal void ForgetPersistents()
    {
        foreach (FnStmt owner in _persistents.Keys.ToList())
        {
            if (!IsFileActive(owner.SourceId))
            {
                _persistents.Remove(owner);
            }
        }
    }

    /// <summary>
    /// Drops the persistent variables of the functions <paramref name="file"/> defines, unless one of
    /// them is running — <c>clear name</c> for a function file. Answers whether the file was idle, so
    /// the caller knows it may be unloaded.
    /// </summary>
    internal bool ForgetPersistentsOf(string file)
    {
        if (IsFileActive(file))
        {
            return false;
        }

        foreach (FnStmt owner in _persistents.Keys.ToList())
        {
            if (JgsFunctionPath.PathComparer.Equals(owner.SourceId, file))
            {
                _persistents.Remove(owner);
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="file"/> is in use: a function it defines has a frame on the call
    /// stack, or it is a script that is running.
    /// </summary>
    internal bool IsFileActive(string file)
    {
        foreach (string script in _runningScripts)
        {
            if (JgsFunctionPath.PathComparer.Equals(script, file))
            {
                return true;
            }
        }

        foreach (FnStmt active in _activeFunctions)
        {
            if (JgsFunctionPath.PathComparer.Equals(active.SourceId, file))
            {
                return true;
            }
        }

        return false;
    }

    private void HoistAll(IReadOnlyList<Stmt> program, string sourceId)
    {
        foreach (Stmt statement in program)
        {
            if (statement is FnStmt fn)
            {
                Hoist(fn, sourceId);
            }
        }

        // A function file's main function is the file's answer to its own name, not a local
        // function of the file; see FunctionFile.MainName.
        if (Dialect.IsMatlab && JgsRunner.IsFunctionFile(program))
        {
            FileFor(sourceId).MainName = ((FnStmt)program[0]).Name;
        }
    }

    /// <summary>
    /// A file-level function of the running file — the local-function layer of the search order.
    /// <paramref name="isMain"/> says the function is a function file's main one, which the file
    /// answers to from outside and inside alike: the resolver puts it with the current-folder layer.
    /// </summary>
    internal bool TryGetFileFunction(string name, out JgsValue value, out string file, out bool isMain)
    {
        if (_currentStorage is { } current && current.TryGet(name, out value))
        {
            file = current.SourceId;
            isMain = current.IsMain(name);
            return true;
        }

        value = JgsValue.Null;
        file = "";
        isMain = false;
        return false;
    }

    /// <summary>
    /// The <c>private/</c> folder the running code may see, or null for code with no file — the
    /// private layer's one input, read off the file's storage so a call pays a field read.
    /// </summary>
    internal string? CurrentPrivateFolder => _currentStorage?.PrivateFolder;

    /// <summary>
    /// The <c>.m</c> stems of the running file's <c>private/</c> folder as <paramref name="index"/>
    /// knows them, or null when the code has no file — the per-call read, through the entry the
    /// file's storage keeps.
    /// </summary>
    internal IReadOnlySet<string>? CurrentPrivateStems(JgsFileIndex index)
    {
        if (_currentStorage is not { PrivateFolder: { } folder } file)
        {
            return null;
        }

        file.PrivateEntry ??= index.Track(folder);
        return index.StemsOf(file.PrivateEntry);
    }

    /// <summary>
    /// What <paramref name="sourceId"/> hoisted under <paramref name="name"/>, read by file rather
    /// than through the current one: the runner's call of a function file's main function and the
    /// debugger's live edit ask this. <paramref name="dialect"/> is the file's own: a MATLAB file's
    /// functions live in its storage, a JGS file's in the workspace.
    /// </summary>
    internal bool TryGetHoisted(string sourceId, string name, JgsDialect dialect, out JgsValue value)
    {
        if (dialect.IsMatlab)
        {
            if (_files.TryGetValue(sourceId, out FunctionFile? file) && file.TryGet(name, out value))
            {
                return true;
            }

            value = JgsValue.Null;
            return false;
        }

        return _globals.TryGet(name, out value) && value.Type == JgsType.Function;
    }

    /// <summary>
    /// Runs code that is a context of its own without being a function call — an anonymous body, a
    /// class property default — with <paramref name="env"/> as the current frame and
    /// <paramref name="file"/> as the current file, both put back on dispose, and one call level
    /// deeper: the debugger sees such a context as a frame named <paramref name="name"/>, and a
    /// function it calls records the context's workspace and file as what it was called from.
    /// </summary>
    private ContextScope EnterContext(JgsEnvironment env, string file, string name, int callLine)
    {
        if (++_callDepth > MaxCallDepth)
        {
            _callDepth--;
            throw new JgsRuntimeException(callLine, 0,
                $"Maximum recursion limit of {MaxCallDepth} reached.");
        }

        JgsEnvironment frame = CurrentFrame;
        string previousFile = _currentFile;
        FunctionFile? previousStorage = _currentStorage;
        SetFile(file);
        CurrentFrame = env;
        _hook?.EnterContext(name, file, callLine, env, frame, previousFile);
        return new ContextScope(this, frame, previousFile, previousStorage);
    }

    /// <summary>The token <see cref="EnterContext"/> hands out; disposing it leaves the context.</summary>
    private readonly struct ContextScope(
        Interpreter interpreter, JgsEnvironment frame, string previousFile, FunctionFile? previousStorage) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose()
        {
            interpreter.CurrentFrame = frame;
            interpreter.RestoreFile(previousFile, previousStorage);
            interpreter._callDepth--;
            interpreter._hook?.ExitContext();
        }
    }

    /// <summary>
    /// Evaluates <paramref name="expression"/> with <paramref name="env"/> as the current frame and
    /// <paramref name="file"/> as the current file, both put back afterwards — the pair a class
    /// property default runs under, so that a function it calls sees the default's own workspace as
    /// its caller and the class file as where the default's names come from.
    /// </summary>
    /// <param name="expression">The expression to evaluate.</param>
    /// <param name="env">The context's own workspace.</param>
    /// <param name="file">The file the context's names come from.</param>
    /// <param name="name">What the debugger shows the context as — the default's owner, the handle's text.</param>
    /// <param name="callLine">The line the context was entered from, for the debugger's stack.</param>
    /// <param name="dialect">The dialect the expression was written in, entered for its evaluation (V11).</param>
    internal JgsValue EvaluateInContext(
        Expr expression, JgsEnvironment env, string file, string name, int callLine, JgsDialect dialect)
    {
        using ContextScope context = EnterContext(env, file, name, callLine);
        using DialectContext code = EnterDialect(dialect); // after the hook: the frame it records is the caller's
        return Evaluate(expression, env);
    }

    /// <summary>
    /// Evaluates <paramref name="expression"/> asking for <paramref name="wanted"/> outputs, under the
    /// same pair as <see cref="EvaluateInContext"/> — how an anonymous handle runs its body: in its
    /// own workspace, which a function it calls then sees as its caller, and under the file the
    /// handle was made in, which is where the body's names come from.
    /// </summary>
    internal JgsValue[] EvaluateForOutputsInContext(
        Expr expression, int wanted, JgsEnvironment env, string file, string name, int callLine, JgsDialect dialect)
    {
        using ContextScope context = EnterContext(env, file, name, callLine);
        using DialectContext code = EnterDialect(dialect);
        return EvaluateForOutputs(expression, wanted, env);
    }

    /// <summary>
    /// Parses and runs <paramref name="code"/> in <paramref name="env"/>, returning the value of a
    /// trailing bare expression so <c>x = eval('1+1')</c> is 2. A parse failure becomes a runtime
    /// error at the call site, because from the script's point of view that is where it happened.
    /// </summary>
    internal JgsValue EvaluateSource(string code, JgsEnvironment env, int line, int column) =>
        EvaluateSource(code, env, line, column, asStatement: false);

    /// <summary>
    /// <see cref="EvaluateSource(string, JgsEnvironment, int, int)"/>, with <paramref name="asStatement"/>
    /// running the text's last line as the statement it is rather than as an expression whose
    /// value <c>eval</c> hands back (V9.1): <c>eval('np();')</c> asked for nothing gives <c>np</c>
    /// a nargout of 0 and binds <c>ans</c> as the written statement would, where
    /// <c>x = eval('np()')</c> asks the expression for one.
    /// </summary>
    internal JgsValue EvaluateSource(string code, JgsEnvironment env, int line, int column, bool asStatement, bool bareWordIsBuiltin = false)
    {
        // A class is defined by its file and nowhere else: R2025b refuses classdef in eval'd text
        // as a misused keyword, whole or not (open item 81, measured on stess_40).
        JgsRuntimeException ClassdefInEval() => new(line, column, "MATLAB:m_illegal_reserved_keyword_usage",
            "Error: Illegal use of reserved keyword \"classdef\".");
        string trimmed = code.TrimStart();
        if (Dialect.IsMatlab && trimmed.StartsWith("classdef", StringComparison.Ordinal)
            && (trimmed.Length == 8 || !(char.IsLetterOrDigit(trimmed[8]) || trimmed[8] == '_')))
        {
            throw ClassdefInEval();
        }

        IReadOnlyList<Stmt> program;
        try
        {
            // The text's lines count from the eval's own line: an error or a dbstack inside it
            // reports the line of the eval statement in the file (R2025b, measured in P1).
            program = Parser.Parse(code, sourceId: "eval", Dialect, firstLine: Math.Max(line, 1));
        }
        catch (JgsException ex)
        {
            // R2025b's eval puts "Error: " before an empty-subscript refusal, not before the others (ADR 0354).
            throw ex is JgsSyntaxException { Identifier: { } identifier }
                ? new JgsRuntimeException(line, column, identifier,
                    identifier == "MATLAB:m_empty_indices" ? "Error: " + ex.Message : ex.Message)
                : new JgsRuntimeException(line, column, ex.Message);
        }

        if (Dialect.IsMatlab && program.Any(static s => s is ClassdefStmt))
        {
            throw ClassdefInEval();
        }

        RefuseStaticWorkspaceAdds(program, env, line, column); // eval('pi = 7;') in a function with nested functions (open item 350)
        WarnEvalBindsLiteralWord(program, env, code); // eval('true = 7;') in a function that reads the built-in (open item 329)
        JgsValue result = JgsValue.Null;
        JgsEnvironment? outerEval = _evalEnv;
        _evalEnv = env; // the text's names resolve as text does, see InEvalText (P3)
        try
        {
            for (int i = 0; i < program.Count; i++)
            {
                if (!asStatement && i == program.Count - 1 && program[i] is ExprStmt tail && tail.Expression is not AssignExpr)
                {
                    if (bareWordIsBuiltin && program.Count == 1)
                    {
                        BareWordSkipsFile(code, tail.Expression); // x = eval('true') (open item 329, ADR 0368)
                    }

                    result = Evaluate(tail.Expression, env);
                    continue;
                }

                Execute(program[i], env);
            }
        }
        catch (JgsRuntimeException error) when (error.LeavesEvalText())
        {
            throw; // never reached: the report anchors at the eval call, not inside its text (open item 336)
        }
        finally
        {
            _evalEnv = outerEval;
        }

        return result;
    }

    /// <summary><see cref="EvaluateSourceIn"/> as a statement - <c>evalin('caller', 'np();')</c> asked for nothing (V9.1).</summary>
    internal void ExecuteSourceIn(string code, JgsEnvironment workspace, int line, int column)
    {
        JgsEnvironment frame = CurrentFrame;
        CurrentFrame = workspace;
        try
        {
            EvaluateSource(code, workspace, line, column, asStatement: true);
        }
        finally
        {
            CurrentFrame = frame;
        }
    }

    /// <summary>
    /// Runs <paramref name="code"/> in <paramref name="workspace"/> with that workspace installed as
    /// the current frame for the duration — <c>evalin</c>. A function the text calls then sees the
    /// named workspace as its caller, so its own <c>evalin</c>/<c>assignin('caller', …)</c> reach
    /// it. The file stays the evaluating function's: MATLAB resolves the text's function names from
    /// the file that called <c>evalin</c>, the same as <c>eval</c>, and only its variables from the
    /// target.
    /// </summary>
    internal JgsValue EvaluateSourceIn(string code, JgsEnvironment workspace, int line, int column, bool bareWordIsBuiltin = false)
    {
        JgsEnvironment frame = CurrentFrame;
        CurrentFrame = workspace;
        try
        {
            return EvaluateSource(code, workspace, line, column, asStatement: false, bareWordIsBuiltin);
        }
        finally
        {
            CurrentFrame = frame;
        }
    }

    /// <summary>
    /// Applies a binary operator to two already-evaluated values, for the builtins that are the
    /// function forms of the operators (<c>plus</c>, <c>mldivide</c>, …). The line and column stand in
    /// for the syntax node the operator normally reports errors against.
    /// </summary>
    internal JgsValue ApplyOperator(TokenType op, JgsValue left, JgsValue right, int line, int column) =>
        ApplyBinary(op, left, right, new PreEvaluated(JgsValue.Null) { Line = line, Column = column });

    /// <summary>
    /// MATLAB's <c>uplus(x)</c>, the function form of <see cref="UnaryPlus"/>: a string, cell, struct
    /// or function handle is refused rather than read as its char codes (open item 341, ADR 0377).
    /// </summary>
    internal JgsValue ApplyUplus(JgsValue operand, int line, int column) =>
        UnaryPlus(IsCharOperand(operand) ? CharCodes(operand) : operand,
            new PreEvaluated(JgsValue.Null) { Line = line, Column = column });

    /// <summary>Builds a range from already-evaluated bounds, for <c>colon(a, b)</c>.</summary>
    internal JgsValue BuildRange(JgsValue start, JgsValue? step, JgsValue stop, int line, int column) =>
        EvaluateRange(
            new RangeExpr(
                new PreEvaluated(start),
                step is { } increment ? new PreEvaluated(increment) : null,
                new PreEvaluated(stop))
            {
                Line = line,
                Column = column,
            },
            _globals);

    /// <summary>
    /// Rebinds this interpreter for the next statement of an interactive session: a fresh cancellation
    /// token (each prompt gets its own Stop) and a fresh step budget (the limit exists to catch one
    /// runaway statement, so it must not accumulate across a session that stays alive for hours).
    /// A one-shot run never calls this — its token and budget come from the constructor.
    /// </summary>
    /// <remarks>
    /// Safe because a session executes statements one at a time: <c>_cancelCheck</c> reads the field
    /// rather than capturing the token, so the new token takes effect for the whole next statement.
    /// </remarks>
    public void BeginStatement(CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken;
        _steps = 0;
    }

    /// <summary>
    /// The token that stops the statement running now: a builtin that waits on something outside the
    /// interpreter — a native call in the host (ADR 0180) — cancels its wait with it.
    /// </summary>
    internal CancellationToken Cancellation => _cancellationToken;

    /// <summary>
    /// The debug hook in force, attachable after construction so a long-lived session can run one
    /// file under the debugger and go back to full speed for the next prompt. Set only between
    /// statements: the block executor reads it on entry, and a hook that appears halfway through a
    /// block would see exits it never saw the entries of.
    /// </summary>
    internal IJgsDebugHook? DebugHook
    {
        get => _hook;
        set => _hook = value;
    }

    /// <summary>
    /// Runs <paramref name="program"/> in <paramref name="env"/> on behalf of a paused debugger — the
    /// <c>K&gt;&gt;</c> prompt. The interpreter thread is blocked at its gate, so the caller's thread
    /// borrows the interpreter: the token and step budget belong to the typed statement and are put
    /// back afterwards, as is the current frame, which <c>eval</c> and <c>who</c> read. The hook is
    /// still attached and must be told to stand aside by whoever owns it.
    /// </summary>
    /// <param name="program">The parsed statements.</param>
    /// <param name="env">The paused frame's environment to read and write.</param>
    /// <param name="file">The file the selected frame's code came from, for its names.</param>
    /// <param name="dialect">The dialect the selected frame's code was written in, which the typed
    /// statement was parsed in and runs under (V11): a pause inside a <c>.m</c> function reached
    /// from JGS evaluates 1-based, and an outer JGS frame selected from it evaluates as JGS.</param>
    /// <param name="cancellationToken">Interrupts the typed statement alone.</param>
    internal void RunWhilePaused(
        IReadOnlyList<Stmt> program, JgsEnvironment env, string file, JgsDialect dialect, CancellationToken cancellationToken)
    {
        CancellationToken runToken = _cancellationToken;
        long runSteps = _steps;
        JgsEnvironment runFrame = CurrentFrame;
        string runFile = _currentFile;
        FunctionFile? runStorage = _currentStorage;
        _cancellationToken = cancellationToken;
        _steps = 0;
        CurrentFrame = env;
        SetFile(file);
        using DialectContext code = EnterDialect(dialect);
        try
        {
            foreach (Stmt statement in program)
            {
                if (statement is FnStmt fn)
                {
                    env.DeclareFunction(fn.Name, JgsValue.Function(new UserFunction(fn, env, this)));
                }
            }

            Completion completion = ExecuteBlock(program, env);
            if (completion.Kind is CompletionKind.Break or CompletionKind.Continue)
            {
                throw new JgsRuntimeException(completion.Line, completion.Column,
                    $"'{(completion.Kind == CompletionKind.Break ? "break" : "continue")}' can only appear inside a loop.");
            }
        }
        finally
        {
            CurrentFrame = runFrame;
            RestoreFile(runFile, runStorage);
            _cancellationToken = runToken;
            _steps = runSteps;
        }
    }

    private enum CompletionKind
    {
        Normal,
        Break,
        Continue,
        Return,
    }

    /// <summary>
    /// Runs a whole program. Top-level function declarations are hoisted first — into the program's
    /// own file storage in the MATLAB dialect, into the workspace for JGS — so order does not matter.
    /// </summary>
    public void Run(IReadOnlyList<Stmt> program)
    {
        string file = FileOf(program);

        // The program runs in the dialect it was parsed in (V11, ADR 0172): a .m file reached by
        // run() from JGS indexes 1-based and auto-declares, and its functions hoist into its file.
        using DialectContext code = EnterDialect(DialectOf(program));
        HoistAll(program, file);
        HoistImports(program, _globals); // a script's imports hold from its first line (P3, measured)

        // The top level runs through the same block executor as everything else, so a debug hook sees
        // top-level statements too. (Reaching a hoisted FnStmt is a no-op; see the statement arm.)
        using FileContext entered = EnterFile(file);
        Completion completion;
        _runningScripts.Add(file);
        NoteScriptRun(file); // inmem lists it (open item 302)
        bool wasScript = _inScript;
        _inScript = true;
        JgsLifetime? outerLifetimes = JgsLifetime.Current;
        JgsLifetime.Current = Lifetimes;
        try
        {
            completion = ExecuteBlock(program, _globals);
        }
        finally
        {
            JgsLifetime.Current = outerLifetimes;
            _inScript = wasScript;
            _runningScripts.RemoveAt(_runningScripts.Count - 1);
        }

        if (completion.Kind is CompletionKind.Break or CompletionKind.Continue)
        {
            throw new JgsRuntimeException(completion.Line, completion.Column,
                $"'{(completion.Kind == CompletionKind.Break ? "break" : "continue")}' can only appear inside a loop.");
        }

        // A top-level 'return' simply ends the script.
    }

    /// <summary>The file a parsed program came from — the parser stamps every statement with it.</summary>
    private static string FileOf(IReadOnlyList<Stmt> program) => program.Count > 0 ? program[0].SourceId : "";

    /// <summary>The dialect a parsed program was written in - stamped on its statements; an empty program keeps the caller's.</summary>
    private JgsDialect DialectOf(IReadOnlyList<Stmt> program) => program.Count > 0 ? program[0].Dialect : Dialect;

    /// <summary>
    /// Runs a script file's statements in <paramref name="scope"/> — how a script named on the search
    /// path runs. MATLAB's rule is that a script shares the workspace of whatever called it, so this
    /// takes the caller's frame rather than making one; the file's own functions are hoisted into
    /// the file's storage, visible to the script's statements and to nothing else — not to the
    /// caller, whose same-named function they no longer overwrite, and not as nested functions of a
    /// caller that is a function. An error that escapes is attributed to <paramref name="sourceId"/>,
    /// the file's path, so it is not read as a line of the caller's. A <paramref name="callLine"/> of 0 or
    /// more is the line that named the script, and makes the run a frame of dbstack's (open item 302).
    /// </summary>
    internal void RunScriptFile(IReadOnlyList<Stmt> program, JgsEnvironment scope, string sourceId, int callLine = -1)
    {
        using DialectContext code = EnterDialect(DialectOf(program)); // the file's own dialect (V11)
        HoistAll(program, sourceId);

        // The workspace stays the caller's; only the file changes.
        using FileContext entered = EnterFile(sourceId);
        Completion completion;
        _runningScripts.Add(sourceId);
        bool wasScript = _inScript;
        _inScript = true;
        JgsLifetime? outerLifetimes = JgsLifetime.Current;
        JgsLifetime.Current = Lifetimes;

        // The script's imports are a list of its own over the workspace's, for its run alone: its
        // statements see them and the caller's list never shows them (P3, measured).
        JgsImports? outerImports = scope.Imports;
        scope.Imports = new JgsImports(dynamic: true) { Outer = outerImports };
        bool framed = callLine >= 0 && Dialect.IsMatlab;
        if (framed)
        {
            EnterScriptFrame(sourceId, callLine);
        }

        try
        {
            HoistImports(program, scope); // the whole file's, from its first line (measured)
            completion = ExecuteBlock(program, scope);
        }
        catch (JgsException error)
        {
            if (framed && error is JgsRuntimeException unwinding)
            {
                UnwindOtherFrame(unwinding); // the script is a frame of ME.stack (open item 334)
            }

            error.AttributeTo(sourceId);
            throw;
        }
        finally
        {
            scope.Imports = outerImports;
            JgsLifetime.Current = outerLifetimes;
            _inScript = wasScript;
            _runningScripts.RemoveAt(_runningScripts.Count - 1);
            if (framed)
            {
                LeaveOtherFrame();
            }
        }

        if (completion.Kind is CompletionKind.Break or CompletionKind.Continue)
        {
            throw new JgsRuntimeException(completion.Line, completion.Column,
                $"'{(completion.Kind == CompletionKind.Break ? "break" : "continue")}' can only appear inside a loop.");
        }
    }

    /// <summary>Runs a user function's body in <paramref name="local"/> and returns its result (or null).</summary>
    /// <param name="declaration">The function being invoked (carries its name, body, and source).</param>
    /// <param name="local">The call's local environment with parameters already bound.</param>
    /// <param name="callLine">The 1-based line of the call site, for the debugger's call stack.</param>
    public JgsValue ExecuteFunctionBody(FnStmt declaration, JgsEnvironment local, int callLine) =>
        ExecuteFunctionBody(declaration, local, callLine, null);

    /// <summary>
    /// Runs a function's body in <paramref name="local"/>, <paramref name="enter"/> first inside its
    /// frame: an <c>arguments</c> block's binding, whose refusals R2025b reports from the function
    /// itself (k9client: call.nv.named.*, handle.increment.nargout0).
    /// </summary>
    internal JgsValue ExecuteFunctionBody(FnStmt declaration, JgsEnvironment local, int callLine, Action? enter)
    {
        if (++_callDepth > MaxCallDepth)
        {
            _callDepth--;
            throw new JgsRuntimeException(callLine, 0,
                $"Maximum recursion limit of {MaxCallDepth} reached.");
        }

        // eval and friends work in the scope that called them, which is this frame while the body
        // runs and the caller's again the moment it returns. inputname wants the call site the same
        // way, so the pending node moves into the frame here and is cleared so a later frame with no
        // call expression behind it cannot inherit this one's.
        JgsEnvironment callerFrame = CurrentFrame;
        JgsEnvironment? callersCaller = CallerFrame;
        CallExpr? callerCall = CurrentCall;
        Expr? callerReceiver = CurrentReceiver;
        bool callerInScript = _inScript;
        FnStmt? callerFunction = _currentFunction;
        string callerFile = _currentFile;
        FunctionFile? callerStorage = _currentStorage;
        CurrentFrame = local;
        CallerFrame = callerFrame;
        CurrentCall = _pendingCall;
        CurrentReceiver = _pendingReceiver;
        _pendingCall = null;
        _pendingReceiver = null;
        _inScript = false;
        _currentFunction = declaration;
        _activeFunctions.Add(declaration);
        _activeCallLines.Add(callLine);
        SetFile(declaration.SourceId);
        JgsLifetime.Current ??= Lifetimes; // a function file run as the program enters here first (V10)

        // Nested functions hoist like top-level ones do in Run(): a handle taken before the nested
        // declaration line (increment = @doInc) must already resolve. Each closes over this call's
        // frame, which is what shares the parent's workspace with it, and is marked nested so its
        // own frame is no boundary however deep it sits (V7, ADR 0168).
        foreach (Stmt statement in declaration.Body)
        {
            if (statement is FnStmt nested)
            {
                nested.NestedIn ??= declaration; // its frame is outer/inner (open item 336)
                local.DeclareFunction(nested.Name, JgsValue.Function(new UserFunction(nested, local, this) { IsNested = true }));
            }
        }

        _hook?.EnterFunction(declaration, callLine, local, callerFrame, callerFile);

        // The body runs in the dialect the function was written in (V11, ADR 0172) - entered after
        // the hook, which records the caller's frame under the caller's dialect. The caller bound
        // the parameters under this dialect already (UserFunction.CallMultiple).
        using DialectContext code = EnterDialect(declaration.Dialect);
        try
        {
            // The body's imports hold wherever they are written (ADR 0176), so the frame takes them
            // before the first line runs.
            EnterImports(declaration, local);
            enter?.Invoke();
            Completion completion = ExecuteBlock(declaration.Body, local);
            _hook?.FunctionReturning(declaration, local, _callDepth); // a breakpoint on the function's end line (W11)
            return completion.Kind switch
            {
                CompletionKind.Return => completion.Value,
                CompletionKind.Break => throw new JgsRuntimeException(completion.Line, completion.Column,
                    "'break' can only appear inside a loop."),
                CompletionKind.Continue => throw new JgsRuntimeException(completion.Line, completion.Column,
                    "'continue' can only appear inside a loop."),
                _ => JgsValue.Null,
            };
        }
        catch (JgsRuntimeException error)
        {
            // The stack ME reports is built as the error unwinds, because by the time a catch sees it
            // every frame it passed through has already been torn down by the finally below. Each
            // frame records the line that was running in it: this one's own failing line for the
            // innermost, and the call it was waiting on for everything outside.
            // A method's frame is named Class.method, as R2025b's stack names it (U7, measured) - by
            // the class's short name for a class in a package (W.err for pkg.W, measured in P2).
            // A property's set or get method is one too (P7H.set.V, measured; open item 336).
            bool method = AnyClasses && local.ClassContext is { } running
                && (running.DeclaresMethod(declaration) || (declaration.Dialect.IsMatlab && IsAccessorName(declaration.Name)));
            string frameName = method
                ? $"{local.ClassContext!.StackName}.{declaration.Name}"
                : FrameNameOf(declaration);
            error.PushFrame(frameName, FileOfFrame(declaration.SourceId), callLine);

            // R2025b's report names a method by its whole class name: pk.C.stat for a static method,
            // pk.C/inst for an instance method and pk.C for the constructor (open item 336, measured).
            if (method)
            {
                JgsClass owner = local.ClassContext!;
                error.ShowLastFrameAs(owner.IsConstructor(declaration) ? owner.Name
                    : owner.IsStaticMethod(declaration) ? $"{owner.Name}.{declaration.Name}"
                    : $"{owner.Name}/{declaration.Name}");
            }

            error.AttributeTo(declaration.SourceId);
            throw;
        }
        finally
        {
            _activeFunctions.RemoveAt(_activeFunctions.Count - 1);
            _activeCallLines.RemoveAt(_activeCallLines.Count - 1);
            StatementLine = callLine; // the caller's statement runs on (open item 365)
            CurrentFrame = callerFrame;
            CallerFrame = callersCaller;
            CurrentCall = callerCall;
            CurrentReceiver = callerReceiver;
            _inScript = callerInScript;
            _currentFunction = callerFunction;
            RestoreFile(callerFile, callerStorage);
            _callDepth--;
            _hook?.ExitFunction();

            // The frame's variables are released at the caller's next statement boundary (V10,
            // ADR 0171) - the outputs it kept are bound by then - unless a nested function's
            // handle escaped, when the workspace lives on with the handle.
            Lifetimes.FrameExited(local);
        }
    }

    /// <summary>
    /// Runs a handle's destructor because its last holder went (V10, ADR 0171): the class's own
    /// <c>delete</c>, asked for nothing, then the mark and <c>ObjectBeingDestroyed</c>, as an
    /// explicit <c>delete(obj)</c> does them. A destructor that fails is a warning in R2025b's
    /// words (<c>MATLAB:class:DestructorError</c>), and the object is deleted all the same.
    /// </summary>
    internal void RunDestructor(JgsObject instance)
    {
        if (instance.Deleted)
        {
            return;
        }

        if (!instance.Class.TryMethod("delete", out ClassMethod? method) || method.Static)
        {
            instance.MarkDeleted();
            JgsBuiltins.FireObjectBeingDestroyed(instance);
            return;
        }

        var destructor = new DestructorCall(instance);
        try
        {
            JgsCallbacks.Invoke(destructor, [JgsValue.Object(instance)], 0, 0);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception failure) when (failure is JgsException || ScriptExitException.Unwrap(failure) is null)
        {
            string text = $"The following error was caught while executing '{instance.Class.Name}' class destructor:\n{failure.Message}";
            if (Host is { } host)
            {
                host.Warnings.ReportUnraisable(host, DestructorWarningId, text); // open item 306: silent in the error state
            }
        }
    }

    private const string DestructorWarningId = "MATLAB:class:DestructorError";

    /// <summary>
    /// Applies an <c>arguments</c> block to the frame the call has already bound: fills in defaults
    /// for what the caller left out, checks the declared size and class, and runs each validator.
    /// </summary>
    /// <remarks>
    /// It runs as an ordinary statement rather than as part of the call, which is what makes a
    /// default expression able to mention an earlier argument (<c>b = a * 2</c>) — by the time this
    /// line reaches b, a is bound. MATLAB defines it the same way and for the same reason.
    /// </remarks>
    private void ExecuteArguments(ArgumentsStmt statement, JgsEnvironment env)
    {
        // Outputs are checked when the function ends (UserFunction), not here.
        if (statement.Kind is ArgumentsKind.Output or ArgumentsKind.OutputRepeating)
        {
            return;
        }

        int line = statement.Line;
        int col = statement.Column;
        if (statement.Kind == ArgumentsKind.Repeating)
        {
            CheckRepeating(statement, env);
            return;
        }

        IReadOnlyList<string> parameters = env.Function?.Parameters ?? [];
        foreach (ArgumentSpec spec in statement.Arguments)
        {
            // A value that fails a line is reported at that line, as R2025b reports it.
            (line, col) = spec.Line > 0 ? (spec.Line, spec.Column) : (statement.Line, statement.Column);
            if (spec.Structure is { } structure)
            {
                CheckNameValue(spec, structure, env, line, col);
                continue;
            }

            // The frame's own bindings, not the whole chain: a parameter named after a builtin was
            // otherwise found in the global scope and took the builtin's function value instead of
            // its declared default.
            string prefix;
            if (!env.DeclaresLocally(spec.Name) || !env.TryGet(spec.Name, out JgsValue value))
            {
                if (spec.Default is null)
                {
                    // A call bound by its signature has already refused this in R2025b's words.
                    throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
                }

                value = Evaluate(spec.Default, env);
                prefix = DeclaredArgument.ForDefault(spec.Name);
            }
            else
            {
                int index = IndexOf(parameters, spec.Name);
                prefix = DeclaredArgument.AtPosition(index < 0 ? 1 : index + 1);
            }

            JgsValue checked_ = DeclaredArgument.Check(spec, value, prefix, line, col, _globals, this);
            env.Declare(spec.Name, checked_); // a declared class the value did not have yet, or the default
            RunValidators(spec.Validators, checked_, env, prefix);
        }
    }

    private static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++)
        {
            if (string.Equals(names[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// One name-value line (stage K9): the value passed, checked, or the default, or nothing, set as
    /// a field of the structure the function receives the pairs in. The structure is declared
    /// after every line, so a default can read an earlier field, and its fields come out in the
    /// order the lines declare them (R2025b: <c>nv1(2, "Label", "x", "Scale", 4)</c> answers
    /// <c>Scale,Label</c>).
    /// </summary>
    private void CheckNameValue(ArgumentSpec spec, string structure, JgsEnvironment env, int line, int col)
    {
        if (!env.DeclaresLocally(structure) || !env.TryGet(structure, out JgsValue holder) || holder.Type != JgsType.Struct)
        {
            holder = JgsValue.EmptyStruct();
        }

        var fields = new Dictionary<string, JgsValue>(holder.AsStruct, StringComparer.Ordinal);

        string prefix;
        JgsValue value;
        if (env.Arguments is { } binding
            && binding.NameValues.TryGetValue(structure, out Dictionary<string, JgsValue>? passed)
            && passed.TryGetValue(spec.Name, out JgsValue? given))
        {
            value = given!;
            prefix = DeclaredArgument.ForName(spec.Name);
        }
        else if (spec.Default is not null)
        {
            env.Declare(structure, JgsValue.Struct(fields));
            value = Evaluate(spec.Default, env);
            prefix = DeclaredArgument.ForDefault(spec.Name);
        }
        else
        {
            env.Declare(structure, JgsValue.Struct(fields));
            return;
        }

        JgsValue checked_ = DeclaredArgument.Check(spec, value, prefix, line, col, _globals, this);
        fields[spec.Name] = checked_;
        env.Declare(structure, JgsValue.Struct(fields));
        RunValidators(spec.Validators, checked_, env, prefix);
    }

    /// <summary>
    /// A <c>(Repeating)</c> block (stage K9): each parameter holds one element per group, checked
    /// against its line with the position the element had in the call.
    /// </summary>
    private void CheckRepeating(ArgumentsStmt statement, JgsEnvironment env)
    {
        ArgumentBinding? binding = env.Arguments;
        int start = binding?.RepeatingStart ?? 0;
        int size = binding?.GroupSize ?? statement.Arguments.Count;
        for (int j = 0; j < statement.Arguments.Count; j++)
        {
            ArgumentSpec spec = statement.Arguments[j];
            if (!env.DeclaresLocally(spec.Name) || !env.TryGet(spec.Name, out JgsValue held) || held.Type != JgsType.Cell)
            {
                continue;
            }

            JgsValue[] elements = [.. held.AsCell];
            for (int k = 0; k < elements.Length; k++)
            {
                string prefix = DeclaredArgument.AtPosition(start + (k * size) + j + 1);
                elements[k] = DeclaredArgument.Check(spec, elements[k], prefix, spec.Line > 0 ? spec.Line : statement.Line, spec.Column, _globals, this);
                if (spec.Validators.Count > 0)
                {
                    // A validator names the parameter, which in the line means this one element.
                    var element = new JgsEnvironment(env);
                    element.Declare(spec.Name, elements[k]);
                    RunValidators(spec.Validators, elements[k], element, prefix);
                }
            }

            env.Declare(spec.Name, JgsValue.Cell(elements));
        }
    }

    /// <summary>
    /// The <c>(Output)</c> block's lines applied to the outputs the function assigned (stage K9),
    /// every one of them whether asked for or not, as R2025b checks them (out2(3) with one output
    /// asked for still refuses its second); an output never assigned is the caller's refusal.
    /// </summary>
    internal void CheckOutputs(ArgumentsSignature signature, JgsEnvironment frame, int line, int col)
    {
        foreach (ArgumentSpec spec in signature.Outputs)
        {
            if (!frame.DeclaresLocally(spec.Name) || !frame.TryGet(spec.Name, out JgsValue value))
            {
                continue;
            }

            string prefix = DeclaredArgument.ForOutput(spec.Name);
            JgsValue checked_ = DeclaredArgument.Check(spec, value, prefix, line, col, _globals, this);
            frame.Declare(spec.Name, checked_);
            RunValidators(spec.Validators, checked_, frame, prefix);
        }
    }

    /// <summary>
    /// Runs one declaration's <c>mustBe…</c> validators over <paramref name="value"/> in
    /// <paramref name="env"/>. Shared by the <c>arguments</c> block and by class properties (M68),
    /// because MATLAB writes the two declarations with the same grammar and means the same by them.
    /// </summary>
    /// <summary>
    /// Runs an <c>arguments</c> line's validators (stage K9), a refusal carrying R2025b's
    /// <paramref name="prefix"/> in front of the validator's own sentence: "Invalid argument at
    /// position 1. Value must be positive."
    /// </summary>
    internal void RunValidators(IReadOnlyList<Expr> validators, JgsValue value, JgsEnvironment env, string prefix)
    {
        try
        {
            RunValidators(validators, value, env);
        }
        catch (JgsRuntimeException failure) when (failure.Frames.Count == 0)
        {
            throw new JgsRuntimeException(failure.Line, failure.Column, failure.Identifier, prefix + failure.Message);
        }
    }

    internal void RunValidators(IReadOnlyList<Expr> validators, JgsValue value, JgsEnvironment env)
    {
        foreach (Expr validator in validators)
        {
            // A bare name is the call MATLAB writes it as shorthand for; anything else is already
            // a call and is evaluated exactly as written, so mustBeMember(x, {'a','b'}) reads its
            // own argument out of the frame. A validator is asked for nothing (V9.1): mustBe…
            // has no outputs, and asking it for one is the refusal V9.3 makes.
            _ = validator is VariableExpr bare
                ? EvaluateForOutputs(
                    new CallExpr(bare, [new PreEvaluated(value)])
                        { Line = validator.Line, Column = validator.Column },
                    0, env)
                : EvaluateForOutputs(validator, 0, env);
        }
    }

    /// <summary>
    /// Binds a function's <c>persistent</c> names to its slots (initially <c>[]</c>). The slots are
    /// keyed by the function declaration, so every call — and every closure instance of a nested
    /// function — shares them, the way MATLAB persists per function, not per call.
    /// </summary>
    /// <remarks>
    /// The frame holds no value of its own for the name (M9, ADR 0166): it records where the name
    /// lives and every read and write goes there at once. Until V5 the frame took the slot's value
    /// at the declaration and wrote its own back when the call ended, so a recursive or re-entered
    /// call read the slot as it was before the outer call started, and the outer call's return
    /// overwrote whatever the inner one had kept (#17, #18).
    /// </remarks>
    private void ExecutePersistent(PersistentStmt statement, JgsEnvironment env)
    {
        if (_currentFunction is not FnStmt owner)
        {
            throw new JgsRuntimeException(statement.Line, statement.Column,
                "'persistent' is only valid inside a function.");
        }

        if (!_persistents.TryGetValue(owner, out JgsEnvironment? slots))
        {
            _persistents[owner] = slots = new JgsEnvironment { Lifetimes = Lifetimes };
        }

        foreach (string name in statement.Names)
        {
            if (!slots.DeclaresLocally(name))
            {
                slots.Declare(name, EmptyBracket());
            }

            env.DeclarePersistent(name, slots);
        }
    }

    // --- Statements ---------------------------------------------------------------------------

    private Completion ExecuteBlock(IReadOnlyList<Stmt> statements, JgsEnvironment env)
    {
        if (_hook is not null)
        {
            return ExecuteBlockHooked(statements, env);
        }

        // The plain path stays allocation-free and hook-free — full speed for normal runs.
        _blockDepth++;
        Stmt? running = null;
        try
        {
            foreach (Stmt statement in statements)
            {
                Tick();
                if (_blockDepth == 1)
                {
                    StatementEpoch++;
                }

                running = statement;
                StatementLine = statement.Line; // a built-in warning's backtrace (open item 365)
                Completion completion = Execute(statement, env);
                if (completion.Kind != CompletionKind.Normal)
                {
                    return completion;
                }
            }

            return Completion.Normal;
        }
        catch (JgsRuntimeException error) when (JgsRuntimeException.PlaceAtStatement(error, running))
        {
            throw; // never reached: the filter only places an error raised with no line (open item 306)
        }
        finally
        {
            _blockDepth--;
        }
    }

    private Completion ExecuteBlockHooked(IReadOnlyList<Stmt> statements, JgsEnvironment env)
    {
        // The block keeps the hook it began with: a session's debugger may be taken out of the
        // interpreter by a statement of this very block (dbclear all, W11), and the block still
        // owes it its exit.
        IJgsDebugHook hook = _hook!;
        var block = new BlockExecution(statements);
        hook.EnterBlock(block);
        _blockDepth++;
        try
        {
            for (int i = 0; i < block.Statements.Count; i++)
            {
                Tick();
                if (_blockDepth == 1)
                {
                    StatementEpoch++; // before the hook, so what the hook reads is read as this statement
                }

                // The hook may block (pause), edit the block's statement list in place (live edit),
                // or redirect execution (set next statement) by returning a jump index.
                if (hook.BeforeStatement(block, i, env, _callDepth) is int jump)
                {
                    i = jump - 1; // loop increment re-enters BeforeStatement at the jump target
                    continue;
                }

                Completion completion;
                StatementLine = block.Statements[i].Line; // a built-in warning's backtrace (open item 365)
                try
                {
                    completion = Execute(block.Statements[i], env);
                }
                catch (JgsRuntimeException error) when (JgsRuntimeException.PlaceAtStatement(error, block.Statements[i]))
                {
                    throw; // never reached: the filter only places an error raised with no line (open item 306)
                }
                catch (JgsRuntimeException error) when (!error.DebuggerSaw)
                {
                    // dbstop if error (W11): the innermost block the error passes through is the one
                    // whose statement failed; the hook pauses there with the frame standing, once.
                    error.DebuggerSaw = true;
                    hook.StatementFailed(block, i, env, _callDepth, error, _tryDepth > 0);
                    throw;
                }

                hook.AfterStatement(block, i, env, _callDepth);
                if (completion.Kind != CompletionKind.Normal)
                {
                    return completion;
                }
            }

            return Completion.Normal;
        }
        finally
        {
            _blockDepth--;
            hook.ExitBlock();
        }
    }

    private Completion Execute(Stmt statement, JgsEnvironment env)
    {
        switch (statement)
        {
            case LetStmt let:
                JgsValue letValue = Evaluate(let.Value, env);
                if (letValue.ScopePayload is not null)
                {
                    // M6/M17: a JGS binding keeps the wrapper itself and takes no counted share, so
                    // the payload is exposed — the count cannot say who can still read it (Z2 found
                    // `let` missing the mark CopyForBinding's JGS road sets).
                    letValue.MarkExposed();
                }

                env.Declare(let.Name, letValue);
                EchoBinding(let, let.Name, letValue);
                return Completion.Normal;

            case DestructuringLetStmt destructure:
                // A call to a name that can answer several things is asked for as many as the
                // statement names, which is what `let [b, a] = butter(4, 0.3)` has always meant and
                // what it now does. Before M134 the right-hand side was evaluated for one answer
                // and that answer was taken apart, which worked only while every such builtin
                // happened to pack its outputs into an array.
                if (destructure.Value is CallExpr wanting
                    && CalleeValue(wanting, env) is { Type: JgsType.Function } callee
                    && callee.AsCallable is BuiltinFunction { MultiOutput: not null } asking)
                {
                    var supplied = new JgsValue[wanting.Arguments.Count];
                    for (int i = 0; i < supplied.Length; i++)
                    {
                        supplied[i] = Evaluate(wanting.Arguments[i], env);
                    }

                    JgsValue[] answers = asking.CallMultiple(
                        supplied, destructure.Names.Count, destructure.Line, destructure.Column);
                    if (answers.Length >= destructure.Names.Count)
                    {
                        for (int n = 0; n < destructure.Names.Count; n++)
                        {
                            env.Declare(destructure.Names[n], answers[n]);
                            EchoBinding(destructure, destructure.Names[n], answers[n]);
                        }

                        return Completion.Normal;
                    }

                    throw new JgsRuntimeException(destructure.Line, destructure.Column,
                        $"'{wanting.Callee}' answers {answers.Length} value(s), but the 'let' names "
                        + $"{destructure.Names.Count}.");
                }

                JgsValue tuple = Evaluate(destructure.Value, env);
                if (tuple.Type != JgsType.Array)
                {
                    throw new JgsRuntimeException(destructure.Line, destructure.Column,
                        $"Destructuring 'let' needs an array on the right-hand side, but got a {tuple.TypeName}.");
                }

                if (tuple.ArrayLength != destructure.Names.Count)
                {
                    throw new JgsRuntimeException(destructure.Line, destructure.Column,
                        $"Destructuring 'let' names {destructure.Names.Count} variables, but the array has {tuple.ArrayLength} elements.");
                }

                for (int n = 0; n < destructure.Names.Count; n++)
                {
                    JgsValue part = tuple.ElementAt(n);
                    env.Declare(destructure.Names[n], part);
                    EchoBinding(destructure, destructure.Names[n], part);
                }

                return Completion.Normal;

            case ExprStmt expr:
                ExecuteExpressionStatement(expr, env);
                return Completion.Normal;

            case FnStmt fn:
                // Two cases, told apart by the storage: a file-level declaration was hoisted into its
                // file before the first statement ran and is a no-op here; anything else is a nested
                // function, declared into the frame of the function that holds it — one closure per
                // invocation, sharing that invocation's variables, visible to no other function.
                if (fn.Dialect.IsMatlab && FileFor(fn.SourceId).Holds(fn))
                {
                    return Completion.Normal;
                }

                env.DeclareFunction(fn.Name, JgsValue.Function(new UserFunction(fn, env, this)));
                if (ReferenceEquals(env, _globals))
                {
                    ScriptFunctionNames.Add(fn.Name);
                }

                return Completion.Normal;

            case IfStmt ifStmt:
                if (ConditionTruth(EvaluateOne(ifStmt.Condition, env, ListUse.Condition), ifStmt.Condition))
                {
                    return ExecuteBlock(ifStmt.Then, BlockScope(env));
                }

                return ifStmt.Else is not null
                    ? ExecuteBlock(ifStmt.Else, BlockScope(env))
                    : Completion.Normal;

            case WhileStmt whileStmt:
                return ExecuteWhile(whileStmt, env);

            case ForStmt forStmt:
                return ExecuteFor(forStmt, env);

            case ReturnStmt ret:
                return Completion.MakeReturn(ret.Value is null ? JgsValue.Null : Evaluate(ret.Value, env));

            case BreakStmt br:
                return Completion.MakeBreak(br.Line, br.Column);

            case ContinueStmt cont:
                return Completion.MakeContinue(cont.Line, cont.Column);

            case SwitchStmt switchStmt:
                return ExecuteSwitch(switchStmt, env);

            case TryStmt tryStmt:
                return ExecuteTry(tryStmt, env);

            case GlobalStmt globalStmt:
            {
                // The declaration belongs to the workspace that made it, which in MATLAB is the
                // function's own frame — 'global x' in one function leaves every other function's x
                // alone. JGS has no call boundary at all (see JgsEnvironment.IsCallBoundary), so
                // recording there would make the declaration die with the block that wrote it;
                // recording on the globals keeps the run-wide meaning JGS has always had.
                JgsEnvironment declaring = Dialect.MatlabFunctions ? env : _globals;
                foreach (string name in globalStmt.Names)
                {
                    declaring.DeclareGlobal(name);
                    if (!_globalWorkspace.Contains(name))
                    {
                        // MATLAB's answer for a global nobody has assigned yet is [], not an error.
                        _globalWorkspace.Declare(name, EmptyBracket());
                    }
                }

                return Completion.Normal;
            }

            case PersistentStmt persistentStmt:
                ExecutePersistent(persistentStmt, env);
                return Completion.Normal;

            case ImportStmt importStmt:
                ExecuteImport(importStmt);
                return Completion.Normal;

            case ArgumentsStmt arguments:
                try
                {
                    ExecuteArguments(arguments, env);
                }
                catch (JgsRuntimeException refused)
                {
                    throw refused.AsRaised(); // the function's own refusal, at the line it declares (stage K9)
                }

                return Completion.Normal;

            // A classdef defines the class and binds its name to the constructor (M68). Running the
            // class file itself is therefore how a class is defined, and a classdef written inside an
            // ordinary script works for the same reason — one statement, one meaning, no second path.
            case ClassdefStmt classdef:
                env.DeclareFunction(
                    classdef.Name,
                    DefineClass(classdef, new JgsEnvironment(_globals)).ConstructorValue);
                return Completion.Normal;

            case MultiAssignStmt multi:
                ExecuteMultiAssign(multi, env);
                return Completion.Normal;

            default:
                throw new JgsRuntimeException(statement.Line, statement.Column, "Unsupported statement.");
        }
    }

    /// <summary>
    /// Runs an expression statement with the MATLAB console conventions: a bare function name calls it
    /// with no arguments (<c>figure;</c>); a bare variable displays it; an unsuppressed assignment
    /// echoes the assigned variable; any other unsuppressed non-null result is bound to <c>ans</c> and
    /// echoed as <c>ans = …</c>.
    /// </summary>
    private void ExecuteExpressionStatement(ExprStmt statement, JgsEnvironment env)
    {
        Expr expression = statement.Expression;

        // obj@Superclass(…); - a superclass's constructor or method, asked for nothing (U6).
        if (expression is CallExpr { Callee: SuperRefExpr } reaching)
        {
            ExecuteSuperCallStatement(reaching, env);
            return;
        }

        // Value mode for the bare name: what the workspace walk, the files and the built-in layer
        // hold. A function definition from any layer - a file shadowing a built-in, `eps` with
        // eps.m present, a clear.m run as `clear;` - is called here asked for nothing (V9.1),
        // which is how a written statement calls it; until V9 a file's was left to the expression
        // walk, which asks for one and now refuses a file with no outputs.
        if (expression is VariableExpr name
            && _resolver.Value(name.Name, env) is { Found: true } held
            && (held.Layer is ResolutionLayer.Bound or ResolutionLayer.Nested or ResolutionLayer.Local
                or ResolutionLayer.Builtin or ResolutionLayer.BuiltinMethod || held.IsFunctionDefinition))
        {
            JgsValue existing = held.Value;
            if (existing.Type == JgsType.Function && (!Dialect.IsMatlab || held.IsFunctionDefinition))
            {
                // A name that both calls itself when mentioned bare and cares whether anyone wanted
                // the answer is told that nobody did, exactly as a written-out call would be (M99).
                // `optimset` on its own line prints the settings and `o = optimset` hands back the
                // structure, and without this arm the bare word took the first road to the second
                // road's answer and echoed `ans = struct(…)`.
                if (existing.AsCallable is BuiltinFunction
                    { KnowsWhenDiscarded: true, MultiOutput: not null } asked)
                {
                    asked.CallDiscarded([], statement.Line, statement.Column);
                    return;
                }

                // A bare name has no argument syntax and asks for nothing (V9.1): the callee sees
                // nargout 0 and ans takes the first output it made anyway.
                _pendingCall = null;
                _pendingReceiver = null;
                JgsValue called = Dialect.IsMatlab
                    ? FirstOrNull(existing.AsCallable is IJgsMultiCallable bare
                        ? bare.CallMultiple([], 0, statement.Line, statement.Column)
                        : [existing.AsCallable.Call([], statement.Line, statement.Column)])
                    : existing.AsCallable.Call(System.Array.Empty<JgsValue>(), statement.Line, statement.Column);
                if (BindsAns(existing))
                {
                    BindAns(statement, called, env, owned: MintsAnswer(existing.AsCallable));
                }

                return;
            }

            EchoBinding(statement, name.Name, existing);
            return;
        }

        // A call of a plain name that is not a bound value: Invoke mode end to end, here rather than
        // in the expression walk, because a few builtins draw when nothing was asked for and answer
        // numbers when something was — a distinction only the statement can make, and only once the
        // arguments' classes have said which layer answers (M145: `max([1 5 3]);` with max.m present
        // is the built-in's, `max({1});` the file's).
        if (expression is CallExpr named && named.Callee is VariableExpr calleeName)
        {
            if (!TryResolveCall(named, calleeName.Name, env, wanted: 0, out Resolution resolvedCall, out JgsValue[] given))
            {
                // A variable holding a handle, called as a statement - h(x); g(); - asks for zero
                // outputs like a written call (V9.1); a variable holding data is indexed below.
                // A .NET delegate called as a statement, a1(); - its Invoke asked for nothing (ADR 0178).
                if (Dialect.IsMatlab && resolvedCall.Layer == ResolutionLayer.Bound
                    && resolvedCall.Value.AsExternalOrNull() is NetObject { Target: Delegate } netDelegate)
                {
                    JgsValue[] invoked = Net.NetInvoke.Call(netDelegate.Type, "Invoke", netDelegate, EvaluateAll(named.Arguments, env), 0,
                        named.Line, named.Column, NetTypes);
                    if (invoked.Length > 0)
                    {
                        BindAns(statement, invoked[0], env, owned: false);
                    }

                    return;
                }

                if (Dialect.IsMatlab && resolvedCall.Layer == ResolutionLayer.Bound && resolvedCall.Value.Type == JgsType.Function)
                {
                    JgsValue[] outputs = InvokeFunctionValue(resolvedCall.Value, named, env, wanted: 0);
                    if (outputs.Length > 0 && BindsAns(resolvedCall.Value))
                    {
                        BindAns(statement, outputs[0], env, owned: MintsAnswer(resolvedCall.Value.AsCallable));
                    }

                    return;
                }
            }
            else if (resolvedCall.Value.AsCallable is JgsBuiltinForwarder forwarder)
            {
                _pendingCall = named;
                if (forwarder.CallAsStatement(given, named.Line, named.Column, out JgsValue forwarded))
                {
                    BindAns(statement, forwarded, env, owned: false);
                }

                return;
            }
            else if (resolvedCall.Value.AsCallable is BuiltinFunction
                { KnowsWhenDiscarded: true, MultiOutput: not null } knowing)
            {
                var holds = new ScopeHolds();
                try
                {
                    HoldForWholeCall(knowing, given, ref holds);
                    knowing.CallDiscarded(given, named.Line, named.Column);
                }
                finally
                {
                    holds.Release();
                }

                return;
            }
            else
            {
                // A statement asks for zero outputs (V9.1, ADR 0170): the callee - a user function,
                // a handle, feval, cellfun, a method - sees nargout 0, and ans takes the first
                // output it handed back anyway. JGS keeps its single-value call.
                IJgsCallable callee = resolvedCall.Value.AsCallable;
                SetPendingCall(callee, named, receiver: null);
                JgsValue answered = Dialect.IsMatlab
                    ? FirstOrNull(CallMultipleHeld(callee, given, 0, named.Line, named.Column))
                    : CallHeld(callee, given, named.Line, named.Column);
                if (BindsAns(resolvedCall.Value) || (Dialect.IsMatlab && JgsBuiltins.PrintsToFile(callee, given)))
                {
                    BindAns(statement, answered, env, owned: MintsAnswer(callee));
                }

                return;
            }
        }

        // A call whose callee is not a plain name - h(x), c{1}(x), s.f(x), obj.m(x) - asks for zero
        // outputs the same way (V9.1); a callee that turns out to be data is indexed as before.
        if (Dialect.IsMatlab && expression is CallExpr statementCall && statementCall.Callee is not VariableExpr
            && TryExecuteCallStatement(statement, statementCall, env))
        {
            return;
        }

        // A comma-separated list written as a statement shows each value as ans, ans keeping the
        // last: `s.f` on a 1-by-2 struct array, `c{:}` on a 1-by-2 cell (open item 30, measured);
        // a list of none shows nothing and leaves ans as it was (open item 98, measured).
        if (Dialect.IsMatlab && ListLength(expression, env) != 1)
        {
            foreach (JgsValue each in EvaluateAll([expression], env))
            {
                BindAns(statement, each, env, owned: false);
            }

            return;
        }

        JgsValue value = expression is MemberExpr bareMember && Dialect.IsMatlab
            ? EvaluateBareStatement(bareMember, env)
            : Evaluate(expression, env);
        switch (expression)
        {
            case AssignExpr assign when RootName(assign.Target) is string assigned:
                EchoVariable(statement, assigned, env);
                break;
            case IncDecExpr incDec when RootName(incDec.Target) is string bumped:
                EchoVariable(statement, bumped, env);
                break;
            case CallExpr call when !BindsAns(CalleeValue(call, env)):
                break;
            default:
                BindAns(statement, value, env, owned: MintsItsValue(expression));
                break;
        }
    }

    /// <summary>
    /// The statement form of a call whose callee is written as anything but a plain name: the
    /// callee is evaluated once; a function value is invoked asked for zero outputs, with the call
    /// site (and a dotted method's receiver) handed on, and <c>ans</c> takes the first output it
    /// handed back; anything else is indexed and bound as the expression walk would. False when
    /// the callee is data, with nothing evaluated twice.
    /// </summary>
    private bool TryExecuteCallStatement(ExprStmt statement, CallExpr call, JgsEnvironment env)
    {
        _readRanGetter = false;
        JgsValue callee = EvaluateCallee(call.Callee, env, call.Arguments);
        if (_readRanGetter && call.Callee is MemberExpr && AnyMentionsEnd(call.Arguments))
        {
            callee = EvaluateCallee(call.Callee, env, call.Arguments); // get;get for x = o.p(end) (V6, #147), as EvaluateCall
        }

        if (callee.Type == JgsType.Function)
        {
            JgsValue[] outputs = InvokeFunctionValue(callee, call, env, wanted: 0);
            if (outputs.Length > 0 && BindsAns(callee))
            {
                BindAns(statement, outputs[0], env, owned: MintsAnswer(callee.AsCallable));
            }

            return true;
        }

        BindAns(statement, CallOrIndexHeld(callee, call, env), env, owned: MintsItsValue(call));
        return true;
    }

    /// <summary>The first of a call's outputs, or null when it handed back none.</summary>
    private static JgsValue FirstOrNull(JgsValue[] outputs) => outputs.Length > 0 ? outputs[0] : JgsValue.Null;

    /// <summary>
    /// Invokes a function value asked for <paramref name="wanted"/> outputs, on the road every
    /// non-plain callee shares (V9): the receiver of a value object's method is held for the call
    /// when the arguments may run script code (M5), the arguments are evaluated, the output count
    /// is held against the callee after them (V9.3, as R2025b does for a handle), and the call site
    /// - with a dotted call's receiver - goes to the frame (V9.2, #78).
    /// </summary>
    private JgsValue[] InvokeFunctionValue(JgsValue callee, CallExpr call, JgsEnvironment env, int wanted)
    {
        var holds = new ScopeHolds();
        try
        {
            IJgsCallable target = callee.AsCallable;
            if (Dialect.CopyOnAssign && call.Arguments.Count > 0 && IsScopeTarget(callee) && !AllInert(call.Arguments, env))
            {
                var bound = (BoundMethod)target;
                target = bound.WithReceiverValue(Hold(bound.Receiver, ref holds));
            }

            JgsValue[] arguments = EvaluateAll(call.Arguments, env);
            JgsOutputDemand.Refuse(target, wanted, call.Line, call.Column);
            SetPendingCall(target, call, receiver: target is BoundMethod && call.Callee is MemberExpr member ? member.Target : null);
            JgsValue[] answers = CallMultipleHeld(target, arguments, wanted, call.Line, call.Column);
            foreach (JgsValue answer in answers)
            {
                holds.Keep(answer);
            }

            return answers;
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary>
    /// Whether a binding may adopt this callee's answer as its own wrapper (V2.2, M2): a user
    /// function's outputs are its frame's own entries, which die with the call, and a builtin on
    /// <see cref="JgsBuiltins.MintingBuiltins"/> has been shown to return only wrappers it minted.
    /// Anything else — an anonymous function handing back a capture, a builtin handing back an
    /// argument or a stored value — is shared at the binding, so its first write copies.
    /// </summary>
    private static bool MintsAnswer(IJgsCallable callee) => callee switch
    {
        UserFunction => true,
        BuiltinFunction builtin => builtin.MintsAnswer,
        NamedHandle named => named.Captured is UserFunction or BuiltinFunction { MintsAnswer: true },
        _ => false,
    };

    /// <summary>
    /// Invoke mode for a call of a plain name, end to end. Phase one asks the resolver with nothing
    /// evaluated, because what the parentheses mean depends on the answer: a <em>bound</em> value —
    /// a variable, one holding a handle included, or a built-in constant — is handed back for the
    /// caller to index, apply or call with the unevaluated arguments (<c>A(end)</c> needs them), and
    /// this returns false. Anything else is a function to call: the arguments are evaluated once,
    /// phase two runs the remaining layers with their classes — the built-in method table, the
    /// file's <c>private/</c>, a user method on the dominant object, the folders, the built-in —
    /// and this returns true with the callable in <paramref name="resolved"/>. A name nothing holds
    /// is the dialect's undefined-name error, at the callee.
    /// </summary>
    private bool TryResolveCall(
        CallExpr call, string name, JgsEnvironment env, int wanted, out Resolution resolved, out JgsValue[] given)
    {
        resolved = _resolver.Invoke(name, env);

        // Inside a function body nargin and nargout are the variables the call declared, and
        // MATLAB still reads `nargout('f')` there as the function of that name - the one name
        // whose variable and function forms share a spelling by design (V9, measured).
        if (Dialect.IsMatlab && resolved.Layer == ResolutionLayer.Bound && name is "nargin" or "nargout"
            && call.Arguments.Count == 1 && _resolver.BuiltinOf(name) is { Type: JgsType.Function } counting)
        {
            resolved = new Resolution(ResolutionLayer.Builtin, counting, null);
        }

        // pi, i and j are functions of no input in R2025b: pi(1), i(2), pi('single') are MATLAB:maxrhs, headed
        // "Error using pi" (open item 350, ADR 0385, measured); a variable of the name is indexed as ever.
        if (Dialect.IsMatlab && call.Arguments.Count > 0 && resolved.Layer == ResolutionLayer.Builtin
            && name is "pi" or "i" or "j" && resolved.Value.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(call.Line, call.Column, "MATLAB:maxrhs", "Too many input arguments.") { UsingName = name };
        }

        if (resolved.Layer == ResolutionLayer.Bound || (resolved.Found && resolved.Value.Type != JgsType.Function))
        {
            given = [];
            return false;
        }

        // A name nothing holds errors before its arguments are evaluated, unless a user class is
        // loaded, in which case an object among the arguments could still answer with a method.
        JgsValue[]? early = null;
        if (!resolved.Found && IsUnpassedParameter(name, env))
        {
            throw NotEnoughInputs(call.Callee);
        }

        if (!resolved.Found && !AnyClasses && !AnyNet)
        {
            // R2025b evaluates the arguments first and names the first one's class (measured, ADR
            // 0214): `nosuch(3)` is "Undefined function 'nosuch' for input arguments of type 'double'."
            if (!Dialect.IsMatlab || call.Arguments.Count == 0)
            {
                throw UndefinedError(name, call.Callee);
            }

            // Evaluating them can load the session's first class, whose method may be the answer:
            // area_of(holder_obj()) as the first line to name holder_obj (ADR 0220).
            // Arguments that expand to nothing (f(varargin{:}) with none) leave no class to name.
            early = EvaluateAll(call.Arguments, env);
            if (!AnyClasses && !AnyNet)
            {
                throw early.Length == 0 ? UndefinedError(name, call.Callee) : UndefinedForArguments(name, early[0], call.Callee);
            }
        }

        // A user function asked for more outputs than it declares is refused here, before its
        // arguments run - R2025b's order for a direct call (V9.3, measured: `x = none_out(bump())`
        // never runs bump). A builtin is held to its count after them, on the road.
        if (wanted > 0 && Dialect.IsMatlab && resolved.Found && resolved.Value.AsCallable is UserFunction declared)
        {
            JgsOutputDemand.Refuse(declared, wanted, call.Line, call.Column);
        }

        given = early ?? EvaluateAll(call.Arguments, env);
        resolved = _resolver.Invoke(name, resolved, given);
        if (!resolved.Found)
        {
            // With an object in front, R2025b names the class no method or function answered for
            // (U6, measured): a private method of a superclass ends here too.
            throw given.Length > 0 && Dialect.IsMatlab
                ? UndefinedForArguments(name, given[0], call.Callee)
                : UndefinedError(name, call.Callee);
        }

        return true;
    }

    /// <summary>
    /// Resolves a callee that is not a plain name (those are <see cref="TryResolveCall"/>'s).
    /// Identical to <see cref="Evaluate"/> except that a dotted name is resolved without the
    /// auto-call a bare mention gets: <c>containers.Map(k, v)</c> must hand the arguments to the
    /// constructor, not build an empty collection and then subscript it (M64).
    /// </summary>
    private JgsValue EvaluateCallee(Expr callee, JgsEnvironment env, IReadOnlyList<Expr>? arguments = null)
    {
        // What a callee names is then called or indexed, so a list there must be one (open item 98);
        // a subscript reading end asks for it as a reference, in R2025b's words (open item 123).
        if (callee is MemberExpr dotted)
        {
            ListUse use = arguments is not null && AnyMentionsEnd(arguments) ? ListUse.EndTarget : ListUse.Intermediate;
            return EvaluateMember(dotted, env, autoCall: false, use: use);
        }

        return EvaluateOne(callee, env, ListUse.Intermediate);
    }

    /// <summary>
    /// The value <c>@name</c> stands for in <paramref name="env"/> — Handle mode — or false when no
    /// function has the name. In the MATLAB dialect a <see cref="NamedHandle"/>, which calls through
    /// the resolver's own walk; in JGS the function value itself, as it always was.
    /// </summary>
    internal bool TryMakeHandle(string name, JgsEnvironment env, out JgsValue handle)
    {
        Resolution referenced = _resolver.Handle(name, env);
        if (!referenced.Found || referenced.Value.Type != JgsType.Function)
        {
            // @pkg.f: a handle to a package member (packages plan, P1). It names no file, as
            // R2025b's does not (functions(@pkg.f).file is '', measured).
            if (Dialect.IsMatlab && name.Contains('.', StringComparison.Ordinal)
                && _resolver.Dotted(name) is { Found: true } packaged && packaged.Value.Type == JgsType.Function)
            {
                handle = JgsValue.Function(new NamedHandle(name, packaged.Layer, packaged.Value.AsCallable, null, null, _resolver)
                {
                    Context = AnyClasses ? env.ClassContext : null,
                });
                return true;
            }

            // @Thing.staticOne: a handle to a class's static method, named in full (stage P4,
            // measured: nargin(@Thing.staticOne) is the method's count).
            if (Dialect.IsMatlab && AnyClasses && name.Contains('.', StringComparison.Ordinal) && ClassStatic(name) is { } classStatic)
            {
                handle = JgsValue.Function(new NamedHandle(name, ResolutionLayer.UserMethod, classStatic.Class.Callable(classStatic.Method), null, null, _resolver)
                {
                    Context = env.ClassContext,
                });
                return true;
            }

            // @System.Math.Max: a .NET static method group, or a type's constructor (ADR 0174).
            if (TryNetHandle(name, env, out handle))
            {
                return true;
            }

            // With a class loaded, a name nothing answers yet may be a method of the object the
            // handle is later called with (U6): @area in a script, before any shape exists. The
            // handle is made, as R2025b makes it, and a call nothing answers is the error.
            return Dialect.IsMatlab && AnyClasses && TryMethodHandle(name, env, out handle);
        }

        // A handle to a name an import reaches is the handle to the member itself: named in
        // full and naming no file, as @pkg.f is (P3, measured: func2str '@f' under import pkg.*
        // is 'pkg.f', and '@max' there 'pkg.max').
        if (Dialect.IsMatlab && referenced.Layer is ResolutionLayer.ExplicitImport or ResolutionLayer.WildcardImport
            && ImportFor(name, env, head: false) is { QualifiedName: { } qualified })
        {
            handle = JgsValue.Function(new NamedHandle(qualified, referenced.Layer, referenced.Value.AsCallable, null, null, _resolver)
            {
                Context = AnyClasses ? env.ClassContext : null,
            });
            return true;
        }

        handle = Dialect.IsMatlab
            ? JgsValue.Function(new NamedHandle(
                name, referenced.Layer, referenced.Value.AsCallable, referenced.File,
                _resolver.BuiltinOf(name)?.AsCallable, _resolver)
            {
                Context = AnyClasses ? env.ClassContext : null,
            })
            : referenced.Value;
        return true;
    }

    /// <summary>
    /// Loads <paramref name="name"/> from the MATLAB search path, ignoring the workspace. Not a
    /// resolution — the resolver owns the order — but the way a class file is loaded on the first
    /// mention of its name in a dotted expression, where evaluating the name would build an instance.
    /// JGS code asks too (V11, ADR 0172): a <c>.m</c> class file beside a JGS script answers a
    /// dotted mention of its name, and runs as MATLAB.
    /// </summary>
    private bool TryResolveOnPath(string name, out JgsValue value)
    {
        if (FunctionPath is { } path)
        {
            // A dotted name is a package member (P2: pkg.C loads under its qualified name), which
            // costs nothing while no search folder holds a package.
            if (!name.Contains('.', StringComparison.Ordinal))
            {
                return path.TryResolve(name, out value);
            }

            value = JgsValue.Null;
            return path.Index.AnyPackages && path.TryResolveDotted(name, out value, out _, out _);
        }

        value = JgsValue.Null;
        return false;
    }

    /// <summary>
    /// The value a call's plain-name callee holds in the workspace walk, or null — what a statement
    /// asks before deciding how to run the call. The disk is never touched: a path file is not a
    /// built-in, and the built-in flags are all the statement wants to know about.
    /// </summary>
    private JgsValue CalleeValue(CallExpr call, JgsEnvironment env) =>
        call.Callee is VariableExpr name ? _resolver.Lookup(name.Name, env).Value : JgsValue.Null;

    /// <summary>Whether a bare call of this value should bind and echo <c>ans</c> - a handle's target's flag (V9).</summary>
    private static bool BindsAns(JgsValue callee) =>
        callee.Type != JgsType.Function
        || (callee.AsCallable is NamedHandle { Captured: var captured } ? captured : callee.AsCallable) is not BuiltinFunction builtin
        || builtin.BindsAnsAsStatement;

    /// <summary>The variable name at the root of an assignment target (<c>x</c>, <c>x[i]</c>, <c>x(i)</c>).</summary>
    private static string? RootName(Expr target) => target switch
    {
        VariableExpr variable => variable.Name,
        IndexExpr index => RootName(index.Target),
        CallExpr call => RootName(call.Callee),
        BraceIndexExpr brace => RootName(brace.Target),
        MemberExpr member => RootName(member.Target),
        _ => null,
    };

    /// <summary>
    /// Binds a bare expression's non-null result to <c>ans</c> and echoes it when unsuppressed.
    /// <c>ans</c> lands in the scope the statement ran in: at the prompt that is the base workspace,
    /// but inside a function body it is the call frame, which dies with the call — as in MATLAB,
    /// where running a function file leaves the base workspace untouched.
    /// </summary>
    private void BindAns(Stmt statement, JgsValue value, JgsEnvironment env, bool owned)
    {
        if (value.Type == JgsType.Null)
        {
            return; // verbs like title(...) return nothing — no ans, no echo
        }

        // M2 (appendix A #3, #4): `ans` is an entry like any other, so it holds a wrapper of its
        // own — `C{1}; ans(1) = 7` used to write into the cell's slot. A minted answer is adopted.
        JgsValue bound = owned ? value : CopyForBinding(value);
        env.Declare("ans", bound);
        EchoBinding(statement, "ans", bound);
    }

    private void EchoVariable(Stmt statement, string name, JgsEnvironment env)
    {
        if (_echo is not null && !statement.Suppressed && env.TryGet(name, out JgsValue value))
        {
            EchoBinding(statement, name, value);
        }
    }

    private void EchoBinding(Stmt statement, string name, JgsValue value)
    {
        if (_echo is null || statement.Suppressed)
        {
            return;
        }

        // A class that defines disp says how its instances look, and the echo of a bare name has to
        // ask it too — otherwise `obj` and `disp(obj)` show different things (M68).
        if (AnyClasses && value.Type == JgsType.Object && !value.IsObjectArray && value.AsObject.Class.TryMethod("disp", out _))
        {
            _echo($"{name} =");
            TryObjectDisplay(value, statement.Line, statement.Column);
            return;
        }

        // An array of objects, and a uistyle, show on lines of their own as R2025b shows them
        // (open item 65): the name, a blank line, the display, a blank line.
        if (value.Type == JgsType.Object && (value.IsObjectArray || value.AsObject.Class.Name == JgsBuiltinClasses.Style))
        {
            _echo($"{name} = ");
            _echo(string.Empty);
            _echo(value.Display().TrimEnd('\n'));
            _echo(string.Empty);
            return;
        }

        // addprop's metaproperty echoes as R2025b's handle objects do: a blank line, the name, a blank
        // line, the display, a blank line (ADR 0414, probe pg3).
        if (value.Type == JgsType.Object && !value.IsObjectArray && value.AsObject.Class.Name == JgsDynamicProperties.ClassName)
        {
            _echo(string.Empty);
            _echo($"{name} = ");
            _echo(string.Empty);
            _echo(value.Display().TrimEnd('\n'));
            _echo(string.Empty);
            return;
        }

        // An OnOffSwitchState shows as R2025b's enumerations do (open item 129): the name, a blank
        // line, the header and the members, a blank line.
        if (value.AsExternalOrNull() is OnOffSwitchStateValue states)
        {
            _echo($"{name} = ");
            _echo(string.Empty);
            _echo(states.Display());
            _echo(string.Empty);
            return;
        }

        // A table of no variables is R2025b's empty line under its name (open item 128, probe_128).
        if (Dialect.IsMatlab && value.Type == JgsType.Table && value.AsTable.ColumnCount == 0)
        {
            _echo($"{name} =");
            _echo(string.Empty);
            _echo($"  {value.AsTable.RowCount}×0 empty <a href=\"matlab:helpPopup('table')\" style=\"font-weight:bold\">table</a>");
            _echo(string.Empty);
            return;
        }

        // A 0-by-0 function handle (a metaproperty's GetMethod) echoes as R2025b's (open item 379, ADR 0406).
        if (Dialect.IsMatlab && JgsBuiltins.IsEmptyFunctionHandle(value))
        {
            _echo(string.Empty); // R2025b opens this echo with a blank line (probe p379b)
            _echo($"{name} =");
            _echo(string.Empty);
            _echo($"  {JgsBuiltins.EmptyFunctionHandleSizeText(value)} empty <a href=\"matlab:helpPopup('function_handle')\" style=\"font-weight:bold\">function_handle</a> array"); // any size (open item 388)
            _echo(string.Empty);
            return;
        }

        // A vartype shows R2025b's description of the subscript under its name (open item 128).
        if (Dialect.IsMatlab && JgsBuiltins.IsVartype(value))
        {
            _echo($"{name} = ");
            _echo(string.Empty);
            _echo(JgsBuiltins.VartypeDisplay(value).TrimEnd('\n'));
            _echo(string.Empty);
            return;
        }

        // A value with a disp of its own echoes as a class that defines disp does (device classes plan, stage D10b).
        if (value.AsExternalOrNull() is IJgsOwnDisp own)
        {
            _echo($"{name} =");
            _echo(own.Disp());
            return;
        }

        // A categorical shows its size and class, then its names in R2025b's columns (open item 115).
        if (value.IsCategorical)
        {
            _echo($"{name} = ");
            _echo(string.Empty);
            _echo("  " + JgsCategorical.Header(value));
            _echo(string.Empty);
            string body = JgsCategorical.Format(value);
            if (body.Length > 0)
            {
                _echo(body.TrimEnd('\n'));
                _echo(string.Empty);
            }

            return;
        }

        _echo($"{name} = {EchoDisplay(value)}");
    }

    /// <summary>
    /// A budgeted one-line display for console echo: arrays stop emitting elements once the line is
    /// long enough and note the total count, so echoing a million-sample signal stays O(line length).
    /// </summary>
    private static string EchoDisplay(JgsValue value)
    {
        // A datetime or duration echoes through its own format: the budgeted run below reads its
        // elements without their tag and wrote a duration's milliseconds (open item 134).
        if (value.Type != JgsType.Array || (value.IsTime && JgsRunningDialect.ThreadIsMatlab))
        {
            return value.Display();
        }

        // A matrix is echoed by the same formatter disp uses, because its rows are the whole point of
        // it: the budgeted run below walks elements in column-major order and would show
        // [3 2 1 0; 4 5 6 7] as [3, 4, 2, 5, 1, 6, 0, 7], which is not the thing that was typed.
        // That formatter caps itself at a thousand elements and answers '[RxC matrix]' past it, so
        // echoing a large one stays bounded the same way this does.
        // complex(1, 0) echoes complex, as its display does (open item 298, ADR 0364).
        if (value.IsShaped || JgsBuiltins.IsZeroImagFlagged(value))
        {
            return value.Display();
        }

        const int Budget = 100;
        int count = value.ArrayLength;
        var sb = new StringBuilder("[");
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            if (sb.Length > Budget)
            {
                sb.Append("… (").Append(count).Append(" elements)");
                break;
            }

            JgsValue item = value.ElementAt(i);
            sb.Append(item.Type == JgsType.Array ? EchoDisplay(item) : item.Display());
        }

        return sb.Append(']').ToString();
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a variable of the current frame - <c>exist(name, 'var')</c>:
    /// a bound name that is not a function definition, or a global the frame linked that the
    /// global workspace still holds (V7).
    /// </summary>
    internal bool VariableExists(string name) =>
        CurrentFrame.IsGlobal(name)
            ? _globalWorkspace.Contains(name)
            : CurrentFrame.TryGet(name, out JgsValue found) && found.Type != JgsType.Function;

    /// <summary>Reads a variable of the current frame, a global it declared included (whos, open item 128).</summary>
    internal bool TryReadVariable(string name, out JgsValue value) => LookUp(name, CurrentFrame, out value);

    /// <summary>Reads a name, honouring any <c>global</c> declaration that redirects it.</summary>
    private bool LookUp(string name, JgsEnvironment env, out JgsValue value)
    {
        if (env.IsGlobal(name) && _globalWorkspace.TryGet(name, out value))
        {
            return true;
        }

        return env.TryGet(name, out value);
    }

    /// <summary>
    /// Whether a bare mention of what <paramref name="resolved"/> found calls it: in MATLAB every
    /// function definition (a variable holding a handle is a value); in JGS only a built-in that
    /// asked to be.
    /// </summary>
    private bool AutoCallsBare(Resolution resolved) =>
        resolved.Value.Type == JgsType.Function && (Dialect.IsMatlab
            ? resolved.IsFunctionDefinition
            : resolved.Value.AsCallable is BuiltinFunction { AutoCallsBare: true });

    /// <summary>
    /// The workspace a name's binding lives in: the global one where a <c>global</c> declaration
    /// reaching <paramref name="env"/> redirects it, and the scope itself otherwise.
    /// </summary>
    /// <remarks>
    /// A plain assignment has asked this since globals were given a workspace of their own, but the
    /// index and field writes went on reading and rebinding through <paramref name="env"/> — so a
    /// write that has to replace its container (<c>c{end + 1} = s</c>, <c>x(k) = []</c>, a struct
    /// array growing to fit) declared a fresh local in the frame that ran it and threw the whole
    /// value away when the frame ended. It failed in silence, because declaring a local is an
    /// ordinary thing for an assignment to do; only the numeric append looked right, and only
    /// because growing a vector in place mutates the value the global workspace already holds.
    /// </remarks>
    private JgsEnvironment ScopeOf(string name, JgsEnvironment env) =>
        env.IsGlobal(name) ? _globalWorkspace : env;

    /// <summary>
    /// Rebinds <paramref name="name"/> to a rebuilt value in whichever workspace holds it, declaring
    /// it there when nothing is bound yet — how every write that replaces its container ends.
    /// </summary>
    private void Rebind(string name, JgsValue value, JgsEnvironment env)
    {
        JgsEnvironment scope = ScopeOf(name, env);
        if (!scope.TryAssign(name, value))
        {
            scope.Declare(name, value);
        }
    }

    /// <summary>
    /// R2025b's refusal of a call nothing answers, naming the first argument's class (ADR 0214); an
    /// unsupported MATLAB function still says so by name.
    /// </summary>
    private JgsRuntimeException UndefinedForArguments(string name, JgsValue first, Node at) =>
        JgsBuiltins.IsUnsupportedMatlabFunction(name, out _)
            ? UndefinedError(name, at)
            : new JgsRuntimeException(at.Line, at.Column, "MATLAB:UndefinedFunction",
                $"Undefined function '{name}' for input arguments of type '{JgsBuiltins.ClassOf(first, JgsDialect.Matlab)}'.") { NamesNothing = true };

    /// <summary>
    /// Whether <paramref name="name"/> is a parameter of the MATLAB function whose frame this is that
    /// its caller did not pass: reading one is R2025b's MATLAB:minrhs (open item 123, measured).
    /// </summary>
    private bool IsUnpassedParameter(string name, JgsEnvironment env) =>
        Dialect.IsMatlab && env.Function is { } function && name != "varargin"
        && function.Parameters.Contains(name, StringComparer.Ordinal);

    private static JgsRuntimeException NotEnoughInputs(Node at) =>
        new(at.Line, at.Column, "MATLAB:minrhs", "Not enough input arguments.");

    /// <summary>The error for a name that resolves to nothing (see <see cref="Undefined"/>).</summary>
    private JgsRuntimeException UndefinedError(string name, Node at) =>
        Dialect.IsMatlab
            ? new JgsRuntimeException(at.Line, at.Column, "MATLAB:UndefinedFunction", Undefined(name)) { NamesNothing = true }
            : new JgsRuntimeException(at.Line, at.Column, Undefined(name));

    /// <summary>
    /// The message for a name that resolves to nothing, in the dialect's own vocabulary. A MATLAB
    /// function JGraph knows about but does not implement says so by name, which is a far better
    /// answer than "not recognized" when a script reaches for a toolbox that is not here.
    /// </summary>
    /// <remarks>
    /// The MATLAB dialect's error carries R2025b's identifier, <c>MATLAB:UndefinedFunction</c>, which
    /// a script can branch on (the .NET fixtures of ADR 0174 ask for it).
    /// </remarks>
    internal string Undefined(string name)
    {
        if (!Dialect.IsMatlab)
        {
            return $"'{name}' is not defined.";
        }

        return JgsBuiltins.IsUnsupportedMatlabFunction(name, out string what)
            ? $"'{name}' is not supported in JGraph ({what})."
            : $"Unrecognized function or variable '{name}'."; // R2025b's words (ADR 0214)
    }

    /// <summary>
    /// Whether a case matches: a .NET value on either side matches as <c>==</c> answers — an enum member
    /// its equal member, never its name (R2025b, probe4; ADR 0177) — and anything else as before.
    /// </summary>
    private static bool SwitchMatches(JgsValue subject, JgsValue candidate, Node at)
    {
        // A sparse value matches as the value it stands for: switch S(1, 1) (open item 331).
        static JgsValue Full(JgsValue value)
        {
            if (value.Type != JgsType.Sparse)
            {
                return value;
            }

            JgsValue dense = JgsBuiltins.SparseDense(value);
            return dense.Type == JgsType.Array && dense.ArrayLength == 1 ? dense.ElementAt(0) : dense;
        }

        subject = Full(subject);
        candidate = Full(candidate);

        // An enumeration member matches its member or its name (stage K9, measured).
        if (JgsBuiltins.IsEnumerationValue(subject) || JgsBuiltins.IsEnumerationValue(candidate))
        {
            return JgsBuiltins.EnumerationEquality(subject, candidate, true, at.Line, at.Column) is { Type: JgsType.Bool } named && named.AsBool;
        }

        // Text matches text as strcmp says, a string scalar and a char row alike: switch "row" takes
        // case 'row' (stage K9: every typed client's call of k9make passes a .NET string).
        if (JgsBuiltins.IsTextScalar(subject) && JgsBuiltins.IsTextScalar(candidate)
            && (subject.IsStringArray || candidate.IsStringArray))
        {
            string these = JgsBuiltins.TextOf(subject);
            string those = JgsBuiltins.TextOf(candidate);
            return !JgsBuiltins.IsMissingText(these) && !JgsBuiltins.IsMissingText(those) && string.Equals(these, those, StringComparison.Ordinal);
        }

        if (subject.Type == JgsType.Object && !subject.ObjectClass.IsHandle && !subject.ObjectClass.TryMethod("eq", out _))
        {
            // R2025b refuses a switch on a value object with no eq (open item 116).
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:badSwitchExpressionNoEq",
                $"SWITCH expressions cannot be of class {subject.ObjectClass.Name} because '==' (eq) is not defined for this class.");
        }

        if (subject.IsCategorical || candidate.IsCategorical)
        {
            // case 'a' on a categorical subject matches by name, as R2025b's switch does (open item 115).
            string?[]? these = JgsCategorical.TextNames(subject);
            string?[]? those = JgsCategorical.TextNames(candidate);
            return these is { Length: 1 } && those is { Length: 1 } && these[0] is not null && these[0] == those[0];
        }

        if (subject.Type != JgsType.External && candidate.Type != JgsType.External)
        {
            return JgsValue.AreEqual(subject, candidate);
        }

        // case 'on', case true and case {'on', 'off'} on an OnOffSwitchState (open item 129).
        if ((subject.AsExternalOrNull() ?? candidate.AsExternalOrNull()) is OnOffSwitchStateValue { States.Length: 1 } state)
        {
            return state.Equal(subject.AsExternalOrNull() is OnOffSwitchStateValue ? candidate : subject) is { Type: JgsType.Bool } said && said.AsBool;
        }

        // case midimsgtype.NoteOn, and case 'NoteOn', on a member (device classes plan, stage D10b).
        if (subject.AsExternalOrNull() is Devices.MidiTypeValue { IsScalar: true } member)
        {
            return member.Matches(candidate);
        }

        JgsValue same = Net.NetOperators.Apply(TokenType.EqualEqual, subject, candidate, at.Line, at.Column);
        return same.Type == JgsType.Bool && same.AsNumber != 0;
    }

    /// <summary>
    /// A MATLAB <c>switch</c>: the first arm whose value matches runs, arms never fall through, and
    /// <c>case {a, b}</c> matches any member of the cell.
    /// </summary>
    private Completion ExecuteSwitch(SwitchStmt statement, JgsEnvironment env)
    {
        JgsValue subject = EvaluateOne(statement.Subject, env, ListUse.Condition);
        foreach (SwitchCase arm in statement.Cases)
        {
            JgsValue candidate = Evaluate(arm.Value, env);
            bool matched = candidate.Type == JgsType.Cell
                ? System.Array.Exists(candidate.AsCell, alternative => SwitchMatches(subject, alternative, statement))
                : SwitchMatches(subject, candidate, statement);

            if (matched)
            {
                return ExecuteBlock(arm.Body, BlockScope(env));
            }
        }

        return statement.Otherwise is not null
            ? ExecuteBlock(statement.Otherwise, BlockScope(env))
            : Completion.Normal;
    }

    /// <summary>
    /// A MATLAB <c>try</c>/<c>catch</c>. It catches the script's own runtime errors only: cancellation,
    /// the step limit, and <c>exit</c> must still unwind, or a script could trap the user's Stop button.
    /// </summary>
    private Completion ExecuteTry(TryStmt statement, JgsEnvironment env)
    {
        // The body runs one try deeper, which is what tells dbstop if error from dbstop if caught error
        // (W11); the handler runs at the depth outside.
        _tryDepth++;
        Completion completion;
        try
        {
            completion = ExecuteBlock(statement.Body, BlockScope(env));
        }
        catch (JgsRuntimeException error)
        {
            _tryDepth--;
            return ExecuteHandler(statement, error, env);
        }
        catch (Exception fault) when (IsInternalFault(fault))
        {
            // A defect in this build — a bad cast, an index off the end — used to fly past every
            // catch in the script and end the run (audit 6.1). It is still reported as a defect, in
            // the words the top level uses, but a script that guarded the call gets to handle it.
            _tryDepth--;
            return ExecuteHandler(statement, new JgsRuntimeException(statement.Line, statement.Column,
                "JGraph:internalError", $"Internal error: {fault.GetType().Name}: {fault.Message}"), env);
        }
        catch
        {
            _tryDepth--;
            throw;
        }

        _tryDepth--;
        return completion;
    }

    /// <summary>The kinds of exception that mean a defect in the runtime rather than a way a run ends.</summary>
    private static bool IsInternalFault(Exception fault) => fault is InvalidCastException
        or IndexOutOfRangeException or NullReferenceException or InvalidOperationException
        or ArgumentException or FormatException or OverflowException or KeyNotFoundException;

    /// <summary>
    /// The report R2025b's <c>-batch</c> prints for an error no catch took (open item 357, ADR 0391): what
    /// <c>getReport</c> answers for it caught where the run began, wrapped at <paramref name="width"/>; null when
    /// it left no file frame (an error in the JGS command itself keeps its own diagnostic).
    /// </summary>
    internal string? UncaughtReport(JgsRuntimeException error, int? width)
    {
        JgsValue stack = StackOf(error, out ReportInfo report);
        if (stack.Type != JgsType.Struct || stack.AsStructArray.Length == 0)
        {
            return null;
        }

        JgsValue caught = error.Carried is JgsValue carried
            ? JgsBuiltins.CaughtException(carried, error.KeepsStack ? null : stack)
            : JgsBuiltins.MakeException(error.Identifier, error.Message, stack);
        JgsBuiltins.NoteReport(caught, report);
        if (error.Raised)
        {
            JgsBuiltins.MarkRaised(caught);
        }
        else if (error.UsingName is { } refused)
        {
            JgsBuiltins.MarkUsing(caught, refused);
        }

        return JgsBuiltins.MatlabReport(caught, width);
    }

    private Completion ExecuteHandler(TryStmt statement, JgsRuntimeException error, JgsEnvironment env)
    {
        // MATLAB remembers the last caught error for lasterr/lasterror, and this is where the
        // catching happens — recording it anywhere else would miss the runtime's own errors.
        LastError = error.Message;

        LastErrorIdentifier = error.Identifier;

        JgsEnvironment handler = BlockScope(env);
        if (statement.ErrorVariable is { } name)
        {
            // V6: a thrown MException arrives whole. rethrow keeps the stack it had; throw and
            // throwAsCaller take the stack of where they threw from. Anything else is built here.
            JgsValue stack = StackOf(error, out ReportInfo report);
            JgsValue caught = error.Carried is JgsValue carried
                ? JgsBuiltins.CaughtException(carried, error.KeepsStack ? null : stack)
                : JgsBuiltins.MakeException(error.Identifier, error.Message, stack);
            JgsBuiltins.NoteReport(caught, report); // getReport's "Error in" lines (open item 336)
            JgsBuiltins.MarkCaught(caught); // rethrow takes only a caught one (open item 357)
            if (error.Raised)
            {
                JgsBuiltins.MarkRaised(caught);
            }
            else if (error.UsingName is { } refused)
            {
                JgsBuiltins.MarkUsing(caught, refused); // getReport's "Error using warning" (open item 306)
            }

            handler.Declare(name, caught);
        }

        return ExecuteBlock(statement.Handler, handler);
    }

    /// <summary>
    /// A MATLAB multiple-output call: <c>[a, b] = size(x)</c>. Each target takes the output in its
    /// position; a <c>~</c> target discards one.
    /// </summary>
    private void ExecuteMultiAssign(MultiAssignStmt statement, JgsEnvironment env)
    {
        // One target can stand for several outputs: [varargout{1:nargout}] = f(...) asks for as many
        // as the range names, which is how a relay hands on exactly what it was asked for. Resolving
        // that has to happen before the call, because it is what the call's output count is.
        List<Expr?> targets = ExpandAssignmentTargets(statement, env);

        JgsValue[] outputs = EvaluateForOutputs(statement.Call, targets.Count, env, out IJgsCallable? callee);

        // M11: every output is held as a counted share before the first target is written, so
        // [v(1), b] = deal(7, v) binds b to the v the call answered rather than the one v(1) = 7
        // then wrote (#35). Each binding takes its own share; what is left — an output an error
        // stopped short of, a '~' — is given back here.
        var holds = new ScopeHolds();
        try
        {
            if (Dialect.CopyOnAssign)
            {
                for (int i = 0; i < outputs.Length; i++)
                {
                    outputs[i] = Hold(outputs[i], ref holds);
                }
            }

            for (int i = 0; i < targets.Count; i++)
            {
                if (targets[i] is not { } target)
                {
                    continue; // '~': the output was computed, and is deliberately dropped
                }

                if (i >= outputs.Length)
                {
                    // A builtin that handed back fewer than asked was asked for more than it has
                    // (V9.3: `[a, b, c] = max(x)` is MATLAB:maxlhs); anything else - a comma list,
                    // an anonymous body that is not a call - is the shortfall.
                    bool builtin = callee is BuiltinFunction or NamedHandle { Captured: BuiltinFunction };
                    throw !Dialect.IsMatlab
                        ? new JgsRuntimeException(statement.Line, statement.Column,
                            $"This call returns {outputs.Length} value(s), but {targets.Count} were asked for.")
                        : builtin
                            ? new JgsRuntimeException(statement.Line, statement.Column, "MATLAB:maxlhs", "Too many output arguments.")
                                { UsingName = callee!.Name }
                            : new JgsRuntimeException(statement.Line, statement.Column, "MATLAB:needMoreRhsOutputs",
                                "Insufficient number of outputs from right hand side of equal sign to satisfy assignment.");
                }

                var assignment = new AssignExpr(target, TokenType.Assign, new PreEvaluated(outputs[i]))
                {
                    Line = statement.Line,
                    Column = statement.Column,
                };
                AssignOneOfMany(assignment, env); // never a deletion (open item 366, ADR 0402)
            }

            // An unsuppressed [a, b] = ... echoes each target it wrote, in order, '~' skipped; a target
            // that stood for several slots ([c{:}] = ...) echoes its variable once (open item 21, measured).
            if (Dialect.IsMatlab && !statement.Suppressed)
            {
                foreach (Expr? written in statement.Targets)
                {
                    if (written is not null && RootName(written) is string root)
                    {
                        EchoVariable(statement, root, env);
                    }
                }
            }
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary>
    /// The assignment targets one for one with the outputs they take. Every target stands for itself
    /// except a brace index naming several slots, which becomes one single-slot target per slot.
    /// </summary>
    private List<Expr?> ExpandAssignmentTargets(MultiAssignStmt statement, JgsEnvironment env)
    {
        var expanded = new List<Expr?>(statement.Targets.Count);
        foreach (Expr? target in statement.Targets)
        {
            // V6: [st.f] = deal(v) - a struct array's field, or a handle array's property, is one
            // target an element (#30, #134).
            if (Dialect.IsMatlab && target is MemberExpr member && TryExpandFieldTargets(member, env, out List<Expr> each))
            {
                expanded.AddRange(each);
                continue;
            }

            if (target is not BraceIndexExpr { Indices.Count: 1 } brace)
            {
                expanded.Add(target);
                continue;
            }

            // The cell need not exist yet — varargout rarely does when the relay line runs — so the
            // subscript is measured against what is there, and writing past the end grows it.
            int length = brace.Target is VariableExpr named && LookUp(named.Name, env, out JgsValue held)
                && held.Type == JgsType.Cell ? held.AsCell.Length : 0;

            JgsValue? index = EvaluateIndexArgument(brace.Indices[0], length, env);

            // [c{:}] = f(...) stands for every slot the cell has: two for a 1-by-2 cell (open item 21).
            if (index is null && Dialect.IsMatlab && length > 0)
            {
                for (int slot = 0; slot < length; slot++)
                {
                    expanded.Add(new BraceIndexExpr(brace.Target, [new PreEvaluated(JgsValue.Number(slot + Dialect.IndexBase))])
                    {
                        Line = brace.Line,
                        Column = brace.Column,
                    });
                }

                continue;
            }

            if (index is null || index.Type != JgsType.Array)
            {
                expanded.Add(target); // one slot, or a ':' that the assignment itself will judge
                continue;
            }

            foreach (int slot in ComputePicks(index, Math.Max(length, index.ArrayLength), "cell", brace.Line, brace.Column))
            {
                expanded.Add(new BraceIndexExpr(
                    brace.Target,
                    [new PreEvaluated(JgsValue.Number(slot + Dialect.IndexBase))])
                {
                    Line = brace.Line,
                    Column = brace.Column,
                });
            }
        }

        return expanded;
    }

    /// <summary>
    /// <c>[st.f] = deal(v)</c>: a struct array's field on the left of a multiple assignment stands
    /// for one target an element - <c>st(1).f</c>, <c>st(2).f</c>, ... in linear order - and so does
    /// a graphics handle array's property, <c>[h.LineWidth] = deal(3)</c>. The subscript of
    /// <c>[st(2:3).f]</c> is evaluated once, here, and each target carries its position ready-made
    /// (M15); a position past the end grows the array, as <c>st(3).f = v</c> would. How many targets
    /// there are is what the call is asked for.
    /// </summary>
    /// <remarks>
    /// Only a stored path expands: a variable holding a struct array or a handle array, or
    /// subscripts and fields over a variable holding a struct or a cell, so that reading it to count
    /// the elements runs nothing. A scalar struct, a new variable named without a subscript and
    /// anything else keep the single target the ordinary road takes. MATLAB dialect only.
    /// </remarks>
    private bool TryExpandFieldTargets(MemberExpr member, JgsEnvironment env, out List<Expr> targets)
    {
        targets = [];
        if (TryExpandGridFieldTargets(member, env, out targets))
        {
            return true;
        }

        Expr container = member.Target;
        Expr? subscript = null;
        switch (member.Target)
        {
            case IndexExpr { Indices.Count: 1 } indexed:
                container = indexed.Target;
                subscript = indexed.Indices[0];
                break;
            case CallExpr { Arguments.Count: 1 } call:
                container = call.Callee;
                subscript = call.Arguments[0];
                break;
        }

        if (RootName(container) is not { } root)
        {
            return false;
        }

        bool exists = LookUp(root, env, out JgsValue rootValue);
        if (exists && rootValue.Type is not (JgsType.Struct or JgsType.Cell or JgsType.Object) && !IsHandleArrayValue(rootValue)
            && rootValue.AsExternalOrNull() is not IJgsExternalArray)
        {
            return false;
        }

        if (!exists && subscript is null)
        {
            return false;
        }

        int length = 0;
        if (exists)
        {
            JgsValue owner = Evaluate(container, env);
            if (owner.IsStructArray)
            {
                length = owner.AsStructArray.Length;
            }
            else if (owner.Type == JgsType.Struct)
            {
                length = 1;
            }
            else if (IsHandleArrayValue(owner))
            {
                length = owner.ArrayLength;
            }
            else if (owner.Type == JgsType.Object)
            {
                length = owner.IsObjectArray ? owner.ArrayLength : 1; // [a.p] = deal(...) over an array of objects (open item 116)
            }
            else if (owner.AsExternalOrNull() is IJgsExternalArray objects)
            {
                length = ExternalArrays.Count(objects); // [msgs.Timestamp] = deal(0) (stage D10b)
            }
            else
            {
                return false;
            }

            if (subscript is null && !owner.IsStructArray && length == 1)
            {
                return false; // one scalar struct or one handle: the ordinary road
            }
        }

        int[] positions;
        if (subscript is null)
        {
            positions = new int[length];
            for (int i = 0; i < length; i++)
            {
                positions[i] = i;
            }
        }
        else
        {
            JgsValue? index = EvaluateIndexArgument(subscript, length, env);
            if (index is null)
            {
                positions = [.. Enumerable.Range(0, length)];
            }
            else if (index.Type == JgsType.Number)
            {
                positions = [ToIndex(index, Math.Max(length, (int)index.AsNumber), member.Line, member.Column)];
            }
            else
            {
                // A position past the end grows the array, so the picks are measured against the
                // farthest one named rather than against the array as it is; a mask's length is
                // its own.
                int reach = length;
                for (int i = 0; i < index.ArrayLength; i++)
                {
                    JgsValue named = index.ElementAt(i);
                    reach = Math.Max(reach, named.Type == JgsType.Number ? (int)named.AsNumber : index.ArrayLength);
                }

                positions = ComputePicks(index, reach, "struct", member.Line, member.Column);
            }
        }

        string field = FieldName(member, env);
        foreach (int position in positions)
        {
            var element = new IndexExpr(container, [new PreEvaluated(JgsValue.Number(position + Dialect.IndexBase))])
            {
                Line = member.Line,
                Column = member.Column,
            };
            targets.Add(new MemberExpr(element, field, null) { Line = member.Line, Column = member.Column });
        }

        return true;
    }

    /// <summary>
    /// <c>[b(:, 1).p] = deal(v)</c> over a grid of objects (open item 116): the two subscripts are
    /// applied to a stand-in of the element positions, and each position picked is one target,
    /// <c>b(k).p</c> in linear order.
    /// </summary>
    private bool TryExpandGridFieldTargets(MemberExpr member, JgsEnvironment env, out List<Expr> targets)
    {
        targets = [];
        if (!Dialect.IsMatlab)
        {
            return false;
        }

        (Expr? root, IReadOnlyList<Expr>? indices) = member.Target switch
        {
            IndexExpr { Indices.Count: 2 } indexed => (indexed.Target, indexed.Indices),
            CallExpr { Arguments.Count: 2 } call => (call.Callee, call.Arguments),
            _ => (null, null),
        };
        if (root is not VariableExpr named || indices is null
            || !LookUp(named.Name, env, out JgsValue held) || held.Type != JgsType.Object || !held.IsObjectArray)
        {
            return false;
        }

        var positions = new JgsValue[held.ArrayLength];
        for (int i = 0; i < positions.Length; i++)
        {
            positions[i] = JgsValue.Number(i);
        }

        JgsValue picked = IndexInto(JgsMatrix.FromElements(positions, held.Rows, held.Cols), indices, member, env);
        int count = picked.Type == JgsType.Number ? 1 : picked.ArrayLength;
        string field = FieldName(member, env);
        for (int i = 0; i < count; i++)
        {
            int position = (int)(picked.Type == JgsType.Number ? picked : picked.ElementAt(i)).AsNumber;
            var element = new IndexExpr(root, [new PreEvaluated(JgsValue.Number(position + Dialect.IndexBase))])
            {
                Line = member.Line,
                Column = member.Column,
            };
            targets.Add(new MemberExpr(element, field, null) { Line = member.Line, Column = member.Column });
        }

        return true;
    }

    /// <summary>The object a handle, or a one-element array holding a handle, names.</summary>
    private static bool TryGetOneHandle(JgsValue value, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out JgsHandleEntry? entry)
    {
        // A custom component is a handle to builtins, but its dots are its class's (U10).
        if (value.Type == JgsType.Object)
        {
            entry = null;
            return false;
        }

        if (JgsHandleRegistry.TryGet(value, out entry))
        {
            return true;
        }

        return value.Type == JgsType.Array && value.ArrayLength == 1 && !value.IsStringArray
            && JgsHandleRegistry.TryGet(value.ElementAt(0), out entry);
    }

    /// <summary>Whether <paramref name="value"/> is an array of graphics handles.</summary>
    private static bool IsHandleArrayValue(JgsValue value) =>
        value.Type == JgsType.Array
        && value.ArrayLength > 0
        && JgsHandleRegistry.TryGet(value.ElementAt(0), out _);

    /// <summary>
    /// Evaluates a call that is expected to produce <paramref name="wanted"/> outputs. User functions
    /// hand back their named outputs; a builtin that knows how to produce several does so; anything
    /// else produces its single value.
    /// </summary>
    private JgsValue[] EvaluateForOutputs(Expr call, int wanted, JgsEnvironment env) =>
        EvaluateForOutputs(call, wanted, env, out _);

    /// <summary>
    /// <see cref="EvaluateForOutputs(Expr, int, JgsEnvironment)"/>, also naming the callable that
    /// answered in <paramref name="callee"/> - null for a comma list or an indexed value - so a
    /// multiple assignment can tell a builtin's shortfall (<c>MATLAB:maxlhs</c>) from the rest.
    /// </summary>
    private JgsValue[] EvaluateForOutputs(Expr call, int wanted, JgsEnvironment env, out IJgsCallable? callee)
    {
        try
        {
            return EvaluateForOutputsCore(call, wanted, env, out callee);
        }
        catch (JgsRuntimeException error) when (call is CallExpr or VariableExpr && error.AnchorAt(call))
        {
            throw; // never reached: the filter only anchors a frame's report (open item 336)
        }
    }

    private JgsValue[] EvaluateForOutputsCore(Expr call, int wanted, JgsEnvironment env, out IJgsCallable? callee)
    {
        callee = null;

        // [a, b] = f(x): Invoke mode for a plain name, the same two phases as the single-output
        // form, so a user method with two outputs, a file that shadows a built-in and the built-in
        // method the table keeps are all reachable here (M68, M145). A bound handle is called; a
        // bound value with data in it is indexed by the walk at the bottom.
        if (call is CallExpr invocation)
        {
            JgsValue held;
            if (invocation.Callee is VariableExpr name)
            {
                if (TryResolveCall(invocation, name.Name, env, wanted, out Resolution resolved, out JgsValue[] given))
                {
                    IJgsCallable target = resolved.Value.AsCallable;
                    callee = target;
                    JgsOutputDemand.Refuse(target, wanted, invocation.Line, invocation.Column); // a builtin, after its arguments (V9.3)
                    SetPendingCall(target, invocation, receiver: null);
                    return CallMultipleHeld(target, given, wanted, invocation.Line, invocation.Column);
                }

                held = resolved.Value;
            }
            else
            {
                held = EvaluateCallee(invocation.Callee, env, invocation.Arguments);
            }

            if (held.Type == JgsType.Function)
            {
                callee = held.AsCallable;
                return InvokeFunctionValue(held, invocation, env, wanted); // the site goes with it (V9.2, #78)
            }
        }

        // A bare name that auto-calls is still a call when several outputs are asked for, so
        // `[x, y, z] = sphere` means what `[x, y, z] = sphere()` does. Reading it as a value instead
        // would evaluate the name through the zero-argument path — drawing a sphere on the way — and
        // then report a shortfall, which is the wrong answer twice over.
        if (call is VariableExpr bare
            && _resolver.Value(bare.Name, env) is { Found: true } named
            && AutoCallsBare(named)
            && named.Value.AsCallable is IJgsMultiCallable zeroArgument)
        {
            callee = named.Value.AsCallable;
            JgsOutputDemand.Refuse(callee, wanted, bare.Line, bare.Column);
            return zeroArgument.CallMultiple(System.Array.Empty<JgsValue>(), wanted, bare.Line, bare.Column);
        }

        // [a, b] = pkg.two: a user package's member named bare is the call, asked for every output
        // (packages plan, P1).
        if (call is MemberExpr dottedUser && TryPackageCallable(dottedUser, env, out IJgsCallable? packagedUser))
        {
            callee = packagedUser;
            JgsOutputDemand.Refuse(callee, wanted, dottedUser.Line, dottedUser.Column);
            return CallMultipleHeld(callee, System.Array.Empty<JgsValue>(), wanted, dottedUser.Line, dottedUser.Column);
        }

        // The same for a package function named bare, `[disks, volumes] = jgraph.usb.storage`: the
        // dotted name is the call, asked for every output. The chain is walked through struct fields
        // alone, so nothing on the way is called or evaluated twice.
        if (call is MemberExpr dotted && PackageMember(dotted, env) is { Type: JgsType.Function } member
            && member.AsCallable is BuiltinFunction { AutoCallsBare: true, MultiOutput: not null } packaged)
        {
            callee = packaged;
            JgsOutputDemand.Refuse(callee, wanted, dotted.Line, dotted.Column);
            return packaged.CallMultiple(System.Array.Empty<JgsValue>(), wanted, dotted.Line, dotted.Column);
        }

        // [a, b] = matlab.desktop.commandwindow.size: a dotted built-in held under its whole name, named bare, is the
        // call asked for every output, as EvaluateMember reads it for one (open item 365, ADR 0399: R2025b's TooManyOutputs).
        if (call is MemberExpr wholeDotted && DottedName(wholeDotted) is { } wholeName && RootName(wholeDotted) is { } headName
            && (!LookUp(headName, env, out JgsValue headValue) || headValue is { Type: JgsType.Function, AsCallable: BuiltinFunction })
            && LookUp(wholeName, env, out JgsValue wholeValue)
            && wholeValue is { Type: JgsType.Function } && wholeValue.AsCallable is BuiltinFunction { AutoCallsBare: true, MultiOutput: not null } whole)
        {
            callee = whole;
            JgsOutputDemand.Refuse(callee, wanted, wholeDotted.Line, wholeDotted.Column);
            return whole.CallMultiple(System.Array.Empty<JgsValue>(), wanted, wholeDotted.Line, wholeDotted.Column);
        }

        // [a, b] = c{1:2} distributes a comma-separated list across the targets. It is not a call at
        // all, which is why it reaches this far: the list is the several values, already in order.
        if (call is BraceIndexExpr or MemberExpr)
        {
            return EvaluateSpread(call, env);
        }

        return [Evaluate(call, env)];
    }

    /// <summary>
    /// What a dotted chain of literal names (<c>jgraph.usb.storage</c>) names when every link but the
    /// last is a scalar struct, read field by field with nothing called; null for anything else.
    /// </summary>
    private JgsValue? PackageMember(MemberExpr dotted, JgsEnvironment env)
    {
        if (dotted.Field is not { } field)
        {
            return null;
        }

        JgsValue? owner = dotted.Target switch
        {
            VariableExpr root => _resolver.Value(root.Name, env) is { Found: true } named ? named.Value : null,
            MemberExpr inner => PackageMember(inner, env),
            _ => null,
        };
        return owner is { Type: JgsType.Struct, IsStructArray: false } && owner.AsStruct.TryGetValue(field, out JgsValue? value) ? value : null;
    }

    /// <summary>
    /// Evaluates <paramref name="expression"/> asking for <paramref name="wanted"/> outputs. This is
    /// how an anonymous handle passes an output count through to whatever it wraps, so that
    /// <c>[a, b] = f(x)</c> means the same thing whether <c>f</c> is <c>@minmax</c> or
    /// <c>@(x) minmax(x)</c>.
    /// </summary>
    internal JgsValue[] EvaluateForOutputsIn(Expr expression, int wanted, JgsEnvironment env) =>
        EvaluateForOutputs(expression, wanted, env);

    /// <summary>
    /// The environment an if/loop body runs in. JGS gives each block a scope of its own, so a variable
    /// declared inside one does not leak out; MATLAB has only function scope, where 'if c; x = 1; end'
    /// must leave x visible afterwards.
    /// </summary>
    private JgsEnvironment BlockScope(JgsEnvironment env) =>
        Dialect.FunctionScope ? env : new JgsEnvironment(env);

    private Completion ExecuteWhile(WhileStmt statement, JgsEnvironment env)
    {
        // A scalar-double loop compiles once and runs on registers (M98); anything the compiler or
        // the entry check refuses walks below, which is always correct.
        if (TryExecuteHotLoop(statement, env, steps: null, out Completion compiled))
        {
            return compiled;
        }

        while (ConditionTruth(EvaluateOne(statement.Condition, env, ListUse.Condition), statement.Condition))
        {
            IterationTick();
            Completion completion = ExecuteBlock(statement.Body, BlockScope(env));
            if (completion.Kind == CompletionKind.Break)
            {
                break;
            }

            if (completion.Kind == CompletionKind.Return)
            {
                return completion;
            }
        }

        return Completion.Normal;
    }

    private Completion ExecuteFor(ForStmt statement, JgsEnvironment env)
    {
        // A range written out in the loop head is stepped rather than built (M132). MATLAB's two
        // spellings really do differ: `v = 0:0.1:1` computes its second half backwards from the last
        // element, and `for x = 0:0.1:1` adds the step again each pass, so the seventh value of the
        // array and the seventh pass of the loop are one unit in the last place apart. A range is
        // also the only head the register compiler takes (M98).
        if (statement.Iterable is RangeExpr range)
        {
            return ExecuteForOverRange(statement, range, env);
        }

        // M5's loop-source scope: the loop walks the value its head named, so `for col = gm` with a
        // body writing gm(1, :) = 7 still binds the columns gm had (#9), and a `clear` in the body
        // cannot free what the loop has yet to visit (#15). The body is script code, so the source
        // is always held; the share is given back when the loop ends, however it ends.
        JgsValue source = EvaluateOne(statement.Iterable, env, ListUse.Condition);
        var holds = new ScopeHolds();
        try
        {
            return ExecuteForOverArray(statement, Dialect.CopyOnAssign ? Hold(source, ref holds) : source, env);
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary>Runs a <c>for</c> over an already-built value, which is every loop but a stepped one.</summary>
    private Completion ExecuteForOverArray(ForStmt statement, JgsValue iterable, JgsEnvironment env)
    {
        if (iterable.Type == JgsType.Cell)
        {
            return ExecuteForOverCell(statement, iterable, env);
        }

        // A containers.Map is not walked: R2025b's subsref refuses the column a for loop asks of it,
        // whatever its Count (open item 317, ADR 0358).
        if (JgsBuiltins.IsMatlabMapShape(iterable, out _))
        {
            throw JgsBuiltins.MapIncorrectIndexing(statement.Line, statement.Column);
        }

        // A struct array iterates element by element, each pass binding a 1-by-1 struct (M65) — so
        // `for s = stats` reads s.Area in the body, the way a MATLAB script writes it.
        if (iterable.Type == JgsType.Struct)
        {
            return ExecuteForOverStructs(statement, iterable, env);
        }

        // An array of objects walks its elements, a row's one at a time (open item 65).
        if (iterable.Type == JgsType.Object && iterable.IsObjectArray)
        {
            return ExecuteForOverObjects(statement, iterable, env);
        }

        // A char row walks its characters (V6.17): each pass binds a 1-by-1 char, the column a
        // one-row char array has, so `for c = 'abc'` is the loop over letters a MATLAB script writes.
        if (iterable.Type == JgsType.String)
        {
            return ExecuteForOverChars(statement, iterable.AsString, env);
        }

        // A lone number is the one-by-one array it stands for: `for k = np()` over a scalar
        // answer runs one pass (V9's fixture found the walk refusing it; #174).
        if (IsIndexableScalar(iterable))
        {
            iterable = OneElementArray(iterable);
        }

        // A midimsg array walks its columns, as a matrix does (device classes plan, stage D10b).
        if (iterable.AsExternalOrNull() is IJgsExternalArray objects && Dialect.IsMatlab)
        {
            return ExecuteForOverExternalArray(statement, objects, env);
        }

        // A .NET object is a scalar whose elements a loop would index, which R2025b refuses even for
        // an IEnumerable (measured, net_members; ADR 0175).
        if (iterable.Type == JgsType.External && Dialect.IsMatlab)
        {
            string className = iterable.AsExternal.ClassName;
            throw new JgsRuntimeException(statement.Line, statement.Column, "MATLAB:class:parenReferenceScalar",
                $"Indexing using parentheses to access elements of '{className}' objects is not supported.");
        }

        if (iterable.Type != JgsType.Array)
        {
            throw new JgsRuntimeException(statement.Line, statement.Column,
                $"'for' can only iterate over an array or a cell, but got a {iterable.TypeName}.");
        }

        // MATLAB iterates the COLUMNS of the loop expression: over a matrix the variable is each
        // n-by-1 column in turn, and over a vector (one row, or one column — a single column is a
        // single pass) that degenerates to the elementwise walk below. A 0-by-n source runs n
        // passes over 0-by-1 empties (V6.17, measured: zeros(0, 3) and strings(0, 3) both run three).
        int rowCount = JgsMatrix.RowCount(iterable);
        bool byColumns = (JgsMatrix.IsMatrix(iterable) && rowCount > 1)
            || (rowCount == 0 && iterable.ArrayLength == 0 && iterable.Cols > 0);
        int iterationCount = byColumns ? JgsMatrix.ColCount(iterable) : iterable.ArrayLength;
        int columnRows = byColumns ? rowCount : 0;
        if (iterationCount == 0)
        {
            return BindZeroTripVariable(statement, env);
        }

        // The class of what is being walked, read once rather than per pass: an element read out of
        // an array is a bare number, so `for i = int16(1):int16(4)` bound a double i under a value
        // that knew perfectly well it was an int16. The check is an enum comparison for the plain
        // double loops that are all anyone writes, and the stamp only happens where there is a class.
        JgsNumericClass walked = iterable.NumericClass;
        for (int index = 0; index < iterationCount; index++)
        {
            int column = index; // for the lambda below; 'index' is also the elementwise position
            JgsValue element = byColumns
                ? ColumnOfLoopSource(iterable, columnRows, column)
                : ElementOfLoopSource(iterable, index);
            if (walked != JgsNumericClass.Double)
            {
                element = JgsNumericClasses.Stamp(element, walked);
            }

            IterationTick();
            JgsEnvironment local = BlockScope(env);
            local.Declare(statement.Variable, element);
            Completion completion = ExecuteBlock(statement.Body, local);
            if (completion.Kind == CompletionKind.Break)
            {
                break;
            }

            if (completion.Kind == CompletionKind.Return)
            {
                return completion;
            }
        }

        return Completion.Normal;
    }

    /// <summary>
    /// One column of a <c>for</c> loop's source (V6.17): a string array's column is a string array
    /// and a char matrix's a char matrix, as the loop over <c>["a" "b"; "c" "d"]</c> binds 2-by-1
    /// strings and the loop over <c>['ab'; 'cd']</c> 2-by-1 chars (measured).
    /// </summary>
    private static JgsValue ColumnOfLoopSource(JgsValue source, int rows, int column)
    {
        JgsValue built = JgsMatrix.BuildValues(rows, 1, (r, _) => JgsMatrix.At(source, r, column));
        return source.IsStringArray ? built.MarkStringArray()
            : source.IsCharMatrix ? built.MarkCharMatrix()
            : built;
    }

    /// <summary>
    /// One element of a <c>for</c> loop's source when it walks elementwise (V6.17): a string array's
    /// element is bound as the 1-by-1 string around it, not the char row inside (measured), and a
    /// one-row char matrix's as a 1-by-1 char.
    /// </summary>
    private JgsValue ElementOfLoopSource(JgsValue source, int index)
    {
        JgsValue element = source.ElementAt(index);
        if (source.IsStringArray)
        {
            return JgsValue.StringScalar(element.AsString);
        }

        if (source.IsCharMatrix)
        {
            return JgsValue.Str(((char)element.AsNumber).ToString());
        }

        return CopyForBinding(element);
    }

    /// <summary>Runs a <c>for</c> over a char row, one character a pass (V6.17).</summary>
    /// <remarks>
    /// A char row is immutable, so the loop walks the text its head named however the body
    /// rebinds the variable it came from (M5's loop-source scope needs no hold here).
    /// </remarks>
    private Completion ExecuteForOverChars(ForStmt statement, string text, JgsEnvironment env)
    {
        if (text.Length == 0)
        {
            return BindZeroTripVariable(statement, env);
        }

        for (int index = 0; index < text.Length; index++)
        {
            IterationTick();
            JgsEnvironment local = BlockScope(env);
            local.Declare(statement.Variable, JgsValue.Str(text[index].ToString()));
            Completion completion = ExecuteBlock(statement.Body, local);
            if (completion.Kind == CompletionKind.Break)
            {
                break;
            }

            if (completion.Kind == CompletionKind.Return)
            {
                return completion;
            }
        }

        return Completion.Normal;
    }

    /// <summary>
    /// Runs a <c>for</c> whose loop expression is a range written out in the head, by stepping.
    /// </summary>
    /// <remarks>
    /// The bounds are read once, the count is the one the range itself would have, and the value
    /// bound each pass is the start plus the step that many times — which is what MATLAB does here
    /// and what the compiled loop was already doing. Everything else about the loop, including the
    /// class the bounds carry, is the walk's.
    /// </remarks>
    /// <summary>
    /// The three bounds of a stepped range as one evaluation left them: the doubles, the count
    /// <c>EvaluateRange</c> would have built, and the class the bounds carried (V8, ADR 0169).
    /// </summary>
    private readonly record struct RangeSteps(double Start, double Step, double Stop, long Count, JgsNumericClass Carried);

    /// <summary>
    /// Runs a <c>for</c> whose head is a range (V8, ADR 0169): the bounds run first, once, in the
    /// order written, and only then does the compiled road load its registers — against the
    /// environment as the bounds left it, since a bound may rebind, grow, clear or demote a vector
    /// the body writes, or shadow a builtin it calls (#37). A refused entry walks the very steps the
    /// bounds produced; nothing evaluates a bound twice, and a bound that throws throws before any
    /// road is chosen.
    /// </summary>
    private Completion ExecuteForOverRange(ForStmt statement, RangeExpr range, JgsEnvironment env)
    {
        JgsNumericClass carried = JgsNumericClass.Double;
        JgsValue startValue = Evaluate(range.Start, env);
        JgsValue stepValue = range.Step is null ? JgsValue.Number(1) : Evaluate(range.Step, env);
        JgsValue stopValue = Evaluate(range.Stop, env);
        if (startValue.TimeTag is not null || stepValue.TimeTag is not null || stopValue.TimeTag is not null
            || (Dialect.IsMatlab && (IsColonText(startValue) || IsColonText(stopValue) || IsColonText(stepValue))))
        {
            // A range of instants is a range of instants whichever spelling reaches it; the walk
            // over the built array is the one that knows how to carry the tag. So is a range of
            // characters, for c = 'a':'d' (open item 320).
            return ExecuteForOverArray(statement, RangeFromValues(range, startValue, stepValue, stopValue), env);
        }

        double start = RangeBoundValue(startValue, range.Start, "start", ref carried);
        double step = RangeBoundValue(stepValue, range.Step ?? range.Start, "step", ref carried);
        double stop = RangeBoundValue(stopValue, range.Stop, "stop", ref carried);
        RequireColonInClass(range, start, stop, carried);
        var steps = new RangeSteps(start, step, stop, HotLoopRangeCount(start, step, stop, range.Line, range.Column), carried);
        if (steps.Count == 0)
        {
            return BindZeroTripVariable(statement, env); // no road has anything to run
        }

        // A register is a double and has nowhere to put a class, so a loop over `int16(1):int16(4)`
        // would bind a double i where the walk binds an int16 — one construct with two answers
        // depending on a threshold nobody can see. The walk takes it instead.
        if (carried == JgsNumericClass.Double && TryExecuteHotLoop(statement, env, steps, out Completion compiled))
        {
            return compiled;
        }

        return ExecuteForOverSteps(statement, steps, env);
    }

    /// <summary>
    /// A <c>for</c> that ran no pass leaves its variable bound to the 0-by-0 double (V8, ADR 0169).
    /// Measured: an empty range, an integer range, a descending one, <c>[]</c>, a 1-by-0 double, an
    /// empty cell, char or string array all leave <c>[]</c> of class double, whatever the variable
    /// held before; a 0-by-3 source is not a zero-trip loop but three passes over 0-by-1 columns.
    /// </summary>
    private Completion BindZeroTripVariable(ForStmt statement, JgsEnvironment env)
    {
        BlockScope(env).Declare(statement.Variable, EmptyBracket()); // the [] the dialect writes
        return Completion.Normal;
    }

    /// <summary>The walk over a stepped range, from the bounds <see cref="ExecuteForOverRange"/> evaluated.</summary>
    private Completion ExecuteForOverSteps(ForStmt statement, RangeSteps steps, JgsEnvironment env)
    {
        (double start, double step, long count, JgsNumericClass carried) = (steps.Start, steps.Step, steps.Count, steps.Carried);
        for (long index = 0; index < count; index++)
        {
            JgsValue element = JgsValue.Number(start + (index * step));
            if (carried != JgsNumericClass.Double)
            {
                element = JgsNumericClasses.Stamp(element, carried);
            }

            IterationTick();
            JgsEnvironment local = BlockScope(env);
            local.Declare(statement.Variable, element);
            Completion completion = ExecuteBlock(statement.Body, local);
            if (completion.Kind == CompletionKind.Break)
            {
                break;
            }

            if (completion.Kind == CompletionKind.Return)
            {
                return completion;
            }
        }

        return Completion.Normal;
    }

    /// <summary>Runs a <c>for</c> whose loop expression is a cell array, column by column.</summary>
    /// <remarks>
    /// A cell iterates exactly the way a matrix does — one column per pass — but the bound value
    /// stays a cell, so a one-row cell binds a 1-by-1 cell each time and the body reads it with
    /// <c>x{1}</c> rather than <c>x</c>. That is what makes <c>for name = {'line', 'diamond'}</c> the
    /// ordinary way to walk a list of words; until M47 it was an error, and a script had to index a
    /// cell by hand to get the same loop.
    /// </remarks>
    private Completion ExecuteForOverCell(ForStmt statement, JgsValue iterable, JgsEnvironment env)
    {
        JgsValue[] elements = iterable.AsCell;
        int rows = System.Math.Max(iterable.Rows, 0);
        int cols = rows == 0 ? 0 : elements.Length / rows;
        if (cols == 0)
        {
            return BindZeroTripVariable(statement, env);
        }

        for (int c = 0; c < cols; c++)
        {
            var column = new JgsValue[rows];
            for (int r = 0; r < rows; r++)
            {
                column[r] = CopyForBinding(elements[r + (c * rows)]);
            }

            JgsValue element = JgsValue.Cell(column);
            element.Reshape(rows, 1);
            IterationTick();
            JgsEnvironment local = BlockScope(env);
            local.Declare(statement.Variable, element);
            Completion completion = ExecuteBlock(statement.Body, local);
            if (completion.Kind == CompletionKind.Break)
            {
                break;
            }

            if (completion.Kind == CompletionKind.Return)
            {
                return completion;
            }
        }

        return Completion.Normal;
    }

    // --- Expressions --------------------------------------------------------------------------

    private JgsValue Evaluate(Expr expression, JgsEnvironment env)
    {
        switch (expression)
        {
            case NumberLiteral number:
                return number.IntegerClass is { } integerClass
                    ? JgsNumericClasses.Stamp(JgsValue.Number(number.Value), integerClass) // 0x1F (open item 23)
                    : JgsValue.Number(number.Value);

            case ComplexLiteral imaginary:
                return JgsValue.ComplexNum(new Complex(0, imaginary.Imaginary));

            // A double-quoted literal is a string scalar in MATLAB and a plain string in JGS, whose
            // surface is frozen and which has never had a string type to mean anything else (M63).
            case StringLiteral str:
                return str.IsChar || !Dialect.HasStringArrays
                    ? JgsValue.Str(str.Value)
                    : JgsValue.StringScalar(str.Value);

            case BoolLiteral boolean:
                return boolean.Shadow == LiteralShadow.None
                    ? JgsValue.Bool(boolean.Value)
                    : ShadowableLiteral(boolean, env); // MATLAB's true and false are names (ADR 0363)

            case ArrayLiteral array:
                return EvaluateArrayLiteral(array, env);

            case MatrixLiteral matrix:
                return EvaluateMatrix(matrix, env);

            case RangeExpr range:
                return EvaluateRange(range, env);

            case EndExpr:
                if (_indexContext.Count == 0)
                {
                    throw new JgsRuntimeException(expression.Line, expression.Column,
                        "'end' is only valid inside an index expression, like x(end).");
                }

                // The stack holds the target's *extents* and which subscript is being evaluated;
                // 'end' is the last valid *index* along that dimension, which in a 0-based dialect
                // is one less than the extent and in a 1-based one is the extent itself.
                IndexContext context = _indexContext[^1];
                return JgsValue.Number(context.Extents[context.Slot] - 1 + Dialect.IndexBase);

            case AllExpr:
                throw new JgsRuntimeException(expression.Line, expression.Column,
                    "':' by itself is only valid as an index argument, like x(:).");

            case VariableExpr variable:
            {
                // Value mode. A function definition auto-invokes in a MATLAB value context — a
                // built-in constant, a local function, a file on the path ('setup' runs setup.m, and
                // @setup is how you ask for the handle instead). A variable, one holding a handle
                // included, is its value; callee position resolves through EvaluateCallee.
                Resolution resolved = _resolver.Value(variable.Name, env);
                if (!resolved.Found)
                {
                    // A name this frame declared global that the global workspace no longer holds
                    // was taken by 'clear global' (#158): R2025b says so, rather than "unknown".
                    throw env.IsGlobal(variable.Name)
                        ? ClearedVariable(variable.Name, variable)
                        : IsUnpassedParameter(variable.Name, env) ? NotEnoughInputs(variable)
                        : UndefinedError(variable.Name, variable);
                }

                if (!AutoCallsBare(resolved))
                {
                    return resolved.Value;
                }

                // `x = none_out` asks the function for one output it does not have (V9.3).
                if (Dialect.IsMatlab)
                {
                    JgsOutputDemand.Refuse(resolved.Value.AsCallable, 1, variable.Line, variable.Column);
                }

                return resolved.Value.AsCallable.Call(System.Array.Empty<JgsValue>(), variable.Line, variable.Column);
            }

            case PreEvaluated ready:
                return ready.Value;

            case UnaryExpr unary:
                return EvaluateUnary(unary, env);

            case LogicalExpr logical:
                return EvaluateLogical(logical, env);

            case BinaryExpr binary:
                return EvaluateBinary(binary, env);

            case IndexExpr index:
                return EvaluateIndex(index, env);

            case CallExpr call:
                return EvaluateCallAnchored(call, env);

            case AssignExpr assign:
                return EvaluateAssign(assign, env);

            case IncDecExpr incDec:
                return EvaluateIncDec(incDec, env);

            case TransposeExpr transpose:
                return EvaluateTranspose(transpose, env);

            case CellLiteral cell:
                return EvaluateCellLiteral(cell, env);

            case BraceIndexExpr brace:
                return EvaluateBraceIndex(brace, env);

            case MemberExpr member:
                return EvaluateMember(member, env);

            case AnonymousFnExpr anonymous:
                return JgsValue.Function(AnonymousFunction.Create(anonymous, env, this));

            case MetaClassExpr meta:
                return EvaluateMetaClass(meta, env);

            case SuperRefExpr reaching:
                return EvaluateSuperRef(reaching, env);

            case FunctionHandleExpr handle:
                // @obj.method on a variable holding an object is the method with that object in
                // hand (U6): R2025b's own reading, @(varargin)obj.method(varargin{:}), which is
                // also what func2str answers for it.
                if (AnyClasses && BoundMethodHandle(handle, env) is { } bound)
                {
                    return bound;
                }

                // Handle mode: never a variable, and a file as readily as a function in scope, or a
                // path function could be called but never passed to cellfun.
                if (TryMakeHandle(handle.Name, env, out JgsValue made))
                {
                    return made;
                }

                // A handle to a name nothing answers yet is made in R2025b and refused only when it is
                // called, as str2func's is (open items 17 and 73); the JGS dialect refuses it here.
                if (Dialect.IsMatlab)
                {
                    return UnansweredHandle(handle.Name, env);
                }

                throw new JgsRuntimeException(handle.Line, handle.Column,
                    $"'@{handle.Name}': there is no function called '{handle.Name}'.");

            default:
                throw new JgsRuntimeException(expression.Line, expression.Column, "Unsupported expression.");
        }
    }

    /// <summary>
    /// Evaluates a MATLAB colon range to an inclusive arithmetic sequence. The endpoint uses a small
    /// floating tolerance so <c>0:0.001:3</c> yields exactly 3001 points despite binary rounding.
    /// </summary>
    private JgsValue EvaluateRange(RangeExpr range, JgsEnvironment env)
    {
        if (RangeOfList(range, env) is { } listed)
        {
            return listed; // 1:s.f, c{:}:3 - a list's values are colon's arguments (open item 98)
        }

        JgsValue startValue = Evaluate(range.Start, env);
        JgsValue stepValue = range.Step is null ? JgsValue.Number(1) : Evaluate(range.Step, env);
        JgsValue stopValue = Evaluate(range.Stop, env);
        return RangeFromValues(range, startValue, stepValue, stopValue);
    }

    /// <summary>
    /// The colon's count: how many elements <c>start:step:stop</c> holds, or -1 when it is empty.
    /// One function so an affine index read (ADR 0159) counts what the materialised range would have.
    /// </summary>
    internal static long RangeCountOf(double start, double step, double stop)
    {
        double ratio = (stop - start) / step;
        if (double.IsNaN(ratio) || ratio < 0)
        {
            return -1;
        }

        const double MachineEpsilon = 2.220446049250313e-16;
        return (long)Math.Floor(ratio * (1 + (4 * MachineEpsilon))) + 1;
    }

    /// <summary>
    /// An integer-classed colon whose start or stop the class cannot hold is refused in the MATLAB
    /// dialect, as R2025b refuses <c>uint8(254):258</c> (open item 8); the step is not checked
    /// (<c>uint8(1):300:2</c> is 1 there). It used to saturate into a run of 255s.
    /// </summary>
    private void RequireColonInClass(RangeExpr range, double start, double stop, JgsNumericClass carried)
    {
        if (!Dialect.IsMatlab || !carried.IsInteger())
        {
            return;
        }

        (double low, double high) = JgsNumericClasses.Range(carried);
        if (start < low || start > high || stop < low || stop > high)
        {
            throw new JgsRuntimeException(range.Line, range.Column, "MATLAB:colon:OutOfRange",
                "Colon operands must be in the range of the data type.");
        }
    }

    /// <summary>The range from its three bounds already evaluated (in the order Start, Step, Stop).</summary>
    private JgsValue RangeFromValues(RangeExpr range, JgsValue startValue, JgsValue stepValue, JgsValue stopValue)
    {
        JgsNumericClass carried = JgsNumericClass.Double;
        if (startValue.IsCategorical || stopValue.IsCategorical || stepValue.IsCategorical)
        {
            throw new JgsRuntimeException(range.Line, range.Column, "MATLAB:colon:inputsMustBeNumericCharLogical",
                "Inputs must be numeric, char, or logical."); // open item 115
        }

        if (Dialect.IsMatlab)
        {
            RefuseColonClassMix(range, startValue, stepValue, stopValue, range.Step is not null); // ADR 0379
        }

        if (Dialect.IsMatlab && (IsColonText(startValue) || IsColonText(stopValue) || IsColonText(stepValue)))
        {
            return CharRange(range, startValue, stepValue, stopValue); // 'a':'c' (open item 320)
        }

        JgsTimeTag? time = startValue.TimeTag ?? stopValue.TimeTag ?? stepValue.TimeTag;
        double start = RangeBoundValue(startValue, range.Start, "start", ref carried);
        double step = RangeBoundValue(stepValue, range.Step ?? range.Start, "step", ref carried);
        double stop = RangeBoundValue(stopValue, range.Stop, "stop", ref carried);
        if (Dialect.IsMatlab && carried == JgsNumericClass.Double)
        {
            carried = ColonEmptyOperandClass(startValue, stepValue, stopValue); // int8([]):3 is an int8 1-by-0 (ADR 0379)
        }

        if (time is not null)
        {
            if (!startValue.IsTime) start *= JgsTime.MsPerDay;
            if (!stepValue.IsTime) step *= JgsTime.MsPerDay;
            if (!stopValue.IsTime) stop *= JgsTime.MsPerDay;
        }
        JgsValue Finish(JgsValue result) => time is null ? result : result.MarkTime(time);
        RequireColonInClass(range, start, stop, carried);

        // A zero step is an empty range in MATLAB (1:0:5 is 1-by-0, and a loop over it runs no
        // times; open item 9); the JGS dialect refuses it.
        if (step == 0 && !Dialect.IsMatlab)
        {
            throw new JgsRuntimeException(range.Line, range.Column, "A range step must not be zero.");
        }

        long count = step == 0 ? -1 : RangeCountOf(start, step, stop);
        if (count < 0)
        {
            // An empty range keeps its class in MATLAB: int8(5):1 is an empty int8 (open item 9).
            JgsValue empty = JgsValue.Array(System.Array.Empty<JgsValue>());
            return Finish(Dialect.IsMatlab ? JgsNumericClasses.Stamp(empty, carried) : empty);
        }

        // Packed ranges are 8 bytes/element and may spill to disk, so they get a far higher
        // ceiling (2 GB) than boxed ranges (whose ~48 bytes/element would exhaust the heap first).
        long limit = JgsPacking.Enabled ? 250_000_000 : 50_000_000;
        if (count > limit)
        {
            throw new JgsRuntimeException(range.Line, range.Column,
                $"This range would produce {count} elements — too many.");
        }

        if (JgsPacking.Enabled)
        {
            return Finish(JgsNumericClasses.Stamp(
                PackedOps.CreateRange(start, step, count, _cancelCheck), carried));
        }

        var values = new JgsValue[count];
        for (long i = 0; i < count; i++)
        {
            values[i] = JgsValue.Number(PackedMath.RangeElement(start, step, count, i));
        }

        return Finish(JgsNumericClasses.Stamp(JgsValue.Array(values), carried));
    }

    /// <summary>
    /// One end of a <em>nested</em> range inside a running compiled loop, where the class cannot be
    /// carried and cannot be refused either.
    /// </summary>
    /// <remarks>
    /// The outer loop refuses a classed range before it starts and lets the walk have it. This one
    /// is already running, its registers are doubles, and there is no way back out at this point, so
    /// a class written into a nested range is dropped here. It takes an explicit conversion inside a
    /// nested range inside an already-compiled scalar loop to reach this line, and it is recorded in
    /// ADR 0125 rather than left as a silent difference between two spellings of one loop.
    /// </remarks>
    private double RangeBound(Expr bound, string what, JgsEnvironment env)
    {
        JgsNumericClass dropped = JgsNumericClass.Double;
        return RangeBound(bound, what, env, ref dropped);
    }

    /// <summary>
    /// One end of a range, and the class it contributes.
    /// </summary>
    /// <remarks>
    /// A range takes its class from its ends, which is MATLAB's rule and was not this one's:
    /// <c>int16(1):int16(4)</c> is an int16 row there and was a double row here, because the three
    /// bounds were read straight through <c>AsNumber</c> and a number has no class. The combining
    /// order is concatenation's — an integer beats a single beats a double — because a range is the
    /// row those three would have made.
    /// </remarks>
    private double RangeBound(Expr bound, string what, JgsEnvironment env, ref JgsNumericClass carried)
    {
        return RangeBoundValue(Evaluate(bound, env), bound, what, ref carried);
    }

    private static double RangeBoundValue(JgsValue value, Expr bound, string what, ref JgsNumericClass carried)
    {
        // A sparse bound is the value it stands for: 1:S(2, 2) (open item 331).
        value = value.Type == JgsType.Sparse ? JgsBuiltins.SparseDense(value) : value;
        JgsNumericClass numericClass = value.NumericClass;

        // MATLAB has no 1-by-1 array that is not a scalar, so `1:N` reads N whether it was written
        // `3` or `[3]` or came back from an indexing that kept its brackets. An empty operand makes
        // an empty range there (1:[] is 1-by-0), and NaN is how a bound says so to the count below;
        // any other shape is refused in MATLAB's words, identifier and all.
        if (value.Type == JgsType.Array && !value.IsPackedComplex)
        {
            switch (value.ArrayLength)
            {
                case 1:
                    value = value.ElementAt(0);
                    break;
                case 0:
                    return double.NaN;
                default:
                    throw new JgsRuntimeException(bound.Line, bound.Column,
                        "MATLAB:colon:operandsNotRealScalar", "Colon operands must be real scalars.");
            }
        }

        if (!IsNumericScalar(value))
        {
            if (value.Type == JgsType.Object && JgsRunningDialect.ThreadIsMatlab)
            {
                throw new JgsRuntimeException(bound.Line, bound.Column, "MATLAB:colon:inputsMustBeNumericCharLogical",
                    "Inputs must be numeric, char, or logical."); // R2025b's words (open item 116)
            }

            throw new JgsRuntimeException(bound.Line, bound.Column,
                $"The {what} of a range must be a number, but got a {value.TypeName}.");
        }

        carried = JgsNumericClasses.CombineForConcat(
            carried, numericClass, "A range", bound.Line, bound.Column);
        return value.AsNumber;
    }

    /// <summary>
    /// Evaluates a bracketed literal as MATLAB concatenation: each element is a block, blocks in a
    /// row join left to right and must agree on height, and the rows stack and must agree on width.
    /// The result carries the shape that implies (ADR 0043).
    /// </summary>
    /// <remarks>
    /// One deliberate leniency, because a JGS vector carries no orientation: in a <em>stacked</em>
    /// literal whose blocks are all vectors, if any of them is a column then the rows are read as
    /// columns too. That is what keeps <c>[audio; zeros(k, 1)]</c> meaning "pad this signal" when
    /// the signal came from a reader that had no orientation to give it. Two genuine row vectors
    /// still stack into a 2-by-n matrix, because neither of them is a column.
    /// </remarks>
    private JgsValue EvaluateMatrix(MatrixLiteral matrix, JgsEnvironment env)
    {
        // M5: a block is held as a share while a later one runs script code (`[A; f()]`), until
        // the literal is assembled from them.
        var holds = new ScopeHolds();
        try
        {
            List<JgsValue[]> rows = EvaluateRows(matrix.Rows, env, ref holds);
            JgsValue assembled = AssembleMatrix(matrix, rows);
            if (Dialect.ConcatenatesBrackets && !assembled.IsTime && rows.Count > 0 && rows[0].Length > 0)
            {
                // [t1; t2] is a datetime as [t1 t2] is (M82); the first piece's format is kept (U9).
                JgsTimeTag? first = rows[0][0].TimeTag;
                if (first is not null && rows.All(row => Array.TrueForAll(row, e => e.TimeTag?.Kind == first.Kind)))
                {
                    assembled = assembled.MarkTime(JgsTime.ConcatTag(first, rows.SelectMany(static row => row)));
                }
            }

            holds.Keep(assembled); // a literal's answer is adopted, so a piece handed back stays counted
            return assembled;
        }
        finally
        {
            holds.Release();
        }
    }

    private JgsValue AssembleMatrix(Node matrix, List<JgsValue[]> rows)
    {
        // [on 'off'] is text: the members join as their names (open item 129).
        if (Dialect.IsMatlab && JgsBuiltins.TryOnOffWithText(rows, out IReadOnlyList<JgsValue[]> asText))
        {
            rows = [.. asText];
        }

        if (JoinExternalArrays(rows, matrix) is { } joined)
        {
            return joined; // [a; b] of midimsgs (device classes plan, stage D10b)
        }

        RefuseExternalJoin(rows.SelectMany(static row => row).ToArray(), matrix);
        if (Dialect.ConcatenatesBrackets && rows.Count == 1 && rows[0] is [{ Type: JgsType.External } only])
        {
            return only; // [p] is p, as a bracket around one value is that value
        }

        // An MException first, or a function handle beside one, takes the bracket (open item 375, ADR 0405).
        if (Dialect.IsMatlab && ExceptionTakesBracket(rows))
        {
            return ConcatenateExceptions(rows, matrix);
        }

        // An empty function handle takes the bracket as a handle does (open item 388, ADR 0413).
        if (Dialect.ConcatenatesBrackets && Dialect.IsMatlab && JgsBuiltins.EmptyFunctionHandleTakesBracket(rows))
        {
            return JoinFunctionHandles(rows, matrix);
        }

        // An N-D piece, or numbers, logicals and text of more than one kind, join by R2025b's class
        // and shape rules (open item 346, ADR 0386).
        if (Dialect.ConcatenatesBrackets && Dialect.IsMatlab
            && JgsBuiltins.TryMatlabBracketJoin(rows, matrix.Line, matrix.Column, out JgsValue matlabJoined))
        {
            return matlabJoined;
        }

        // A sparse piece makes the answer sparse, in the class the pieces combine to (open item 331,
        // ADR 0369).
        if (rows.Exists(static row => Array.Exists(row, static e => e.Type == JgsType.Sparse)))
        {
            return JgsBuiltins.ConcatenateSparse(rows, matrix.Line, matrix.Column);
        }

        // A table joins as a table (V6, #121): [T; U] stacks rows, [T U] puts variables side by
        // side, and a cell beside or below a table is read as a table first. Asked before every
        // other kind, because a cell in the bracket would otherwise take it.
        if (AnyTable(rows))
        {
            return ConcatenateTables(rows, matrix);
        }

        // Objects concatenate into an array of objects (open item 65), and a struct beside one is
        // converted through the class's constructor (open item 116), so objects are asked first.
        if (Dialect.ConcatenatesBrackets && AnyObject(rows))
        {
            return ConcatenateObjects(rows, matrix);
        }

        // A function handle is a class with no arrays (open item 129): a bracket holding one, empties
        // aside, is that handle; two are R2025b's refusal; a number, text or struct beside one is the
        // conversion R2025b tries and refuses.
        if (Dialect.ConcatenatesBrackets && Dialect.IsMatlab && rows.Any(static row => Array.Exists(row, static e => e.Type == JgsType.Function)))
        {
            return JoinFunctionHandles(rows, matrix);
        }

        // A categorical beside text or another categorical is a categorical (open item 115).
        if (Dialect.ConcatenatesBrackets && AnyCategorical(rows))
        {
            return ConcatenateCategoricals(rows, matrix);
        }

        // A containers.Map joins by its class's own verbs (open item 317, ADR 0358).
        if (Dialect.IsMatlab && JgsBuiltins.AnyMatlabMap(rows))
        {
            return JgsBuiltins.JoinMaps(rows, matrix.Line, matrix.Column);
        }

        // An MException beside MExceptions is an MException array (open item 365, ADR 0399).
        if (Dialect.IsMatlab && AnyException(rows))
        {
            return ConcatenateExceptions(rows, matrix);
        }

        // Structs concatenate into a struct array (M65) rather than through the numeric block
        // machinery, which read them as one element apiece and answered with a double.
        if (AnyStruct(rows))
        {
            return ConcatenateStructs(rows, matrix);
        }

        // A cell joins as a container too, and for the same reason (M68): the block measurement below
        // reads a cell as one element whatever its size, so [{}, {x}] came back with a phantom
        // element. Asked after structs because a bracket cannot sensibly hold both.
        if (Dialect.ConcatenatesBrackets && AnyCell(rows))
        {
            return ConcatenateCells(rows, matrix);
        }

        // A bracket holding any string array is a string array however many rows it has (M104). The
        // single-row path has joined them since M63, but a semicolon sent them to the numeric block
        // machinery below instead, which reads a string as one anonymous element — so ["a"; "b"]
        // came back as a 2-by-1 double whose class was double and whose contents no text function
        // would touch. Asked after cells, because a bracket cannot sensibly hold both.
        if (Dialect.ConcatenatesBrackets && AnyStringArray(rows))
        {
            return JgsBuiltins.ConcatenateStringArrays(rows, matrix.Line, matrix.Column);
        }

        // A bracket stacking char rows is a char matrix (M105): ['ab'; 'cd'] is 2-by-2 char. The block
        // machinery below reads a char row as one anonymous element, so a semicolon used to answer a
        // 2-by-1 double whose class was double — the same failure ["a"; "b"] had one milestone ago.
        if (Dialect.ConcatenatesBrackets && StacksCharRows(rows))
        {
            return ConcatenateCharRows(rows, matrix);
        }

        var shapes = new List<(int Height, int Width)[]>(rows.Count);
        foreach (JgsValue[] row in rows)
        {
            var rowShapes = new (int, int)[row.Length];
            for (int i = 0; i < row.Length; i++)
            {
                rowShapes[i] = BlockShape(row[i]);
            }

            shapes.Add(rowShapes);
        }

        if (rows.Count > 1)
        {
            ReadRowsAsColumns(shapes);
        }

        (int height, int width) = MeasureLiteral(rows, shapes, matrix, Dialect.IsMatlab);
        return height == 0 || width == 0
            ? StampLiteral(EmptyJoin(shapes, Dialect.IsMatlab && rows.Any(static r => r.Length > 0) && rows.All(static r => r.All(JgsBuiltins.IsLogicalValue))), rows, matrix)
            : StampLiteral(AssembleLiteral(rows, shapes, height, width), rows, matrix);
    }

    /// <summary>
    /// A bracket with a function handle in it (open item 129, probe_129): the empties leave, one
    /// handle alone is itself, two or more are <c>MATLAB:err_non_scalar_function_handles</c>, and
    /// anything else is R2025b's failed conversion to a handle, in its words.
    /// </summary>
    private static JgsValue JoinFunctionHandles(List<JgsValue[]> rows, Node at)
    {
        // A string, even an empty one, is R2025b's conversion of the handle to string, asked first (open item 388, probe p12f4).
        if (rows.Exists(static row => Array.Exists(row, static piece => piece.IsStringArray)))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:invalidConversion",
                "Conversion to string from function_handle is not possible.");
        }

        JgsValue[] kept = [.. rows.SelectMany(static row => row).Where(static piece => !IsDroppedInBracket(piece))];
        if (Array.Find(kept, static piece => piece.Type != JgsType.Function) is { } other)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:UnableToConvert",
                $"The following error occurred converting from {JgsBuiltins.ClassOf(other, JgsDialect.Matlab)} to function_handle:\nToo many output arguments.");
        }

        // Nothing but empties, an empty handle among them: the empty handle of the shape they join to,
        // which must not be wider or taller than one (open item 388, ADR 0413).
        return kept.Length == 0 ? JgsBuiltins.JoinEmptyFunctionHandles(rows, at.Line, at.Column)
            : kept.Length == 1 ? kept[0]
            : throw JgsBuiltins.NonScalarFunctionHandles(at.Line, at.Column);
    }

    /// <summary>What a bracket with nothing in it is worth (M96b).</summary>
    /// <remarks>
    /// In MATLAB it is the 0-by-0 empty, which is a different value from <c>zeros(1, 0)</c> — see
    /// <see cref="JgsEmpty"/> for why the difference is observable. An array minted with no shape
    /// asked for is a row, 1-by-0 when it holds nothing, so this has to say the shape out loud.
    ///
    /// JGS keeps the row. There a bracket is a list rather than a concatenation, and an empty list
    /// has been 1-by-0 since the language shipped.
    /// </remarks>
    private JgsValue EmptyBracket() =>
        Dialect.ConcatenatesBrackets ? JgsEmpty.Zero() : JgsValue.Array([]);

    /// <summary>
    /// The pieces of a bracket that actually join, which is every one of them that is not an empty
    /// array. When they are all empty nothing is dropped: the list would be gone, and the block
    /// machinery still has a shape to settle (see <see cref="EmptyJoin"/>).
    /// </summary>
    private static JgsValue[] WithoutEmpties(JgsValue[] elements)
    {
        IReadOnlyList<JgsValue> kept = JgsEmpty.WithoutEmpties(elements);
        return ReferenceEquals(kept, elements) ? elements : [.. kept];
    }

    /// <summary>
    /// The shape a bracket settles on when every block in it was empty: each row of blocks joins
    /// side by side, and the rows then stack (M96b). <see cref="JgsEmpty"/> owns both rules.
    /// </summary>
    private static JgsValue EmptyJoin(List<(int Height, int Width)[]> shapes, bool logical = false)
    {
        var joined = new List<(int Rows, int Cols)>(shapes.Count);
        foreach ((int Height, int Width)[] row in shapes)
        {
            if (row.Length > 0)
            {
                joined.Add(JgsEmpty.JoinAcross(Array.ConvertAll(row, static b => (b.Height, b.Width))));
            }
        }

        (int rows, int cols) = JgsEmpty.JoinDown(joined);

        // Empties that are all logical join as a logical one (open item 358, ADR 0390).
        return logical ? JgsBuiltins.EmptyLogical(rows, cols) : JgsEmpty.Shaped(rows, cols);
    }

    /// <summary>Gives an assembled literal the numeric class its pieces agree on (M47).</summary>
    /// <remarks>
    /// An integer class wins over the doubles beside it, so <c>[int8(1) 300]</c> is an int8 row whose
    /// second element saturates to 127 — the same rule concatenation follows in MATLAB.
    /// </remarks>
    private JgsValue StampLiteral(JgsValue assembled, List<JgsValue[]> rows, Node at)
    {
        JgsNumericClass numericClass = JgsNumericClass.Double;
        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue piece in row)
            {
                numericClass = JgsNumericClasses.CombineForConcat(
                    numericClass, piece.NumericClass, "A bracket literal", at.Line, at.Column);
            }
        }

        // A piece's zero-imaginary complex flag carries into the join (open item 298, ADR 0364).
        return JgsBuiltins.JoinKeepsComplexFlag(JgsNumericClasses.Stamp(assembled, numericClass), rows);
    }

    /// <summary>
    /// A single-row bracket literal. All-scalar elements — the overwhelmingly common case — build a
    /// plain row directly; anything containing an array is a horizontal concatenation and goes
    /// through the same block machinery a semicolon-rowed literal uses, so <c>[A, B]</c> joins two
    /// matrices side by side rather than nesting them.
    /// </summary>
    /// <summary>
    /// Builds a bracket literal, and gives the answer back its time tag when the pieces were times.
    /// </summary>
    /// <remarks>
    /// Concatenation mints a fresh value, and until M82 that dropped the tag: <c>[t1 t2]</c> came back
    /// as two plain millisecond counts and <c>class</c> said <c>double</c>. It is the same failure M64
    /// recorded as "a tag a builtin does not know about is lost" and M64 itself fixed for transpose —
    /// found again because <c>caldiff</c> and <c>between</c> take a datetime <em>array</em>, and
    /// <c>[t1 t2]</c> is how a script writes one.
    /// </remarks>
    private JgsValue EvaluateArrayLiteral(ArrayLiteral array, JgsEnvironment env)
    {
        // A row of number literals, [0 50], is the same row every time: once the walk below has
        // built it and it came out a plain packed double row of exactly those numbers, a fresh copy
        // of it is the answer (the every-row plan's I2, ADR 0325). Nothing in it can run script.
        if (array.NumericRow is NumericRowTemplate known && ReferenceEquals(known.Dialect, Dialect) && JgsPacking.Enabled)
        {
            return known.Fresh();
        }

        JgsValue answer = EvaluateArrayLiteralWalked(array, env);
        if (array.NumericRow is null && array.Elements.Count >= 2)
        {
            array.NumericRow = NumericRowTemplate.TryLearn(array, answer, Dialect) ?? (object)NumericRowTemplate.NotOne;
        }

        return answer;
    }

    /// <summary>What <see cref="EvaluateArrayLiteral"/> learned of a row of number literals.</summary>
    private sealed class NumericRowTemplate(double[] values, JgsDialect dialect)
    {
        /// <summary>The marker for a literal that is not a plain row of numbers, so it is not asked again.</summary>
        public static readonly object NotOne = new();

        public JgsDialect Dialect { get; } = dialect;

        public JgsValue Fresh()
        {
            JGraph.Numerics.NumericBuffer buffer = JgsPacking.Allocate(values.Length);
            values.CopyTo(buffer.AsSpan());
            GC.KeepAlive(buffer);
            JgsValue row = JgsValue.Packed(buffer, JgsPackedKind.Number);
            row.Reshape(1, values.Length);
            return row;
        }

        public static NumericRowTemplate? TryLearn(ArrayLiteral array, JgsValue built, JgsDialect dialect)
        {
            int n = array.Elements.Count;
            if (!JgsPacking.Enabled || !IsPlainDoubleArray(built) || built.Rows != 1 || built.Cols != n
                || built.ArrayLength != n)
            {
                return null;
            }

            var values = new double[n];
            ReadOnlySpan<double> got = built.AsBuffer.AsSpan();
            for (int i = 0; i < n; i++)
            {
                if (array.Elements[i] is not NumberLiteral { IntegerClass: null } literal
                    || BitConverter.DoubleToInt64Bits(literal.Value) != BitConverter.DoubleToInt64Bits(got[i]))
                {
                    return null;
                }

                values[i] = literal.Value;
            }

            return new NumericRowTemplate(values, dialect);
        }
    }

    private JgsValue EvaluateArrayLiteralWalked(ArrayLiteral array, JgsEnvironment env)
    {
        // M5's literal scope (`[gv, bump()]`, #6). The literal's answer is adopted by a binding, so
        // a piece the join hands back unchanged keeps its count rather than being released.
        var holds = new ScopeHolds();
        JgsValue[] elements;
        JgsValue built;
        try
        {
            elements = EvaluateAll(array.Elements, env, ref holds);
            built = BuildArrayLiteral(array, elements, env);
            holds.Keep(built);
        }
        finally
        {
            holds.Release();
        }

        if (Dialect.ConcatenatesBrackets && elements.Length > 0 && !built.IsTime)
        {
            JgsTimeTag? first = elements[0].TimeTag;
            if (first is not null && Array.TrueForAll(elements, e => e.TimeTag?.Kind == first.Kind))
            {
                built = built.MarkTime(JgsTime.ConcatTag(first, elements));
            }
        }

        return built;
    }

    private JgsValue BuildArrayLiteral(ArrayLiteral array, JgsValue[] elements, JgsEnvironment env)
    {
        // [on 'off'] is text: the members join as their names (open item 129).
        if (Dialect.IsMatlab && JgsBuiltins.TryOnOffWithText([elements], out IReadOnlyList<JgsValue[]> asText))
        {
            elements = asText[0];
        }

        if (JoinExternalArrays([elements], array) is { } joined)
        {
            return joined;
        }

        RefuseExternalJoin(elements, array);
        if (Dialect.ConcatenatesBrackets && elements is [{ Type: JgsType.External } only])
        {
            return only; // [p] is p, as a bracket around one value is that value
        }

        // An MException first, or a function handle beside one, takes the bracket (open item 375, ADR 0405).
        if (Dialect.IsMatlab && ExceptionTakesBracket([elements]))
        {
            return ConcatenateExceptions([elements], array);
        }

        // An empty function handle takes the bracket as a handle does (open item 388, ADR 0413).
        if (Dialect.ConcatenatesBrackets && Dialect.IsMatlab && JgsBuiltins.EmptyFunctionHandleTakesBracket([elements]))
        {
            // A literal of the one piece is that piece, [G03] the 0-by-3; horzcat(G03) joins it (probe p12f6).
            return array.Elements.Count == 1 && elements.Length == 1 ? elements[0] : JoinFunctionHandles([elements], array);
        }

        // An N-D piece, or numbers, logicals and text of more than one kind, join by R2025b's class
        // and shape rules (open item 346, ADR 0386).
        if (Dialect.ConcatenatesBrackets && Dialect.IsMatlab
            && JgsBuiltins.TryMatlabBracketJoin([elements], array.Line, array.Column, out JgsValue matlabJoined))
        {
            return matlabJoined;
        }

        bool concatenating = false;
        foreach (JgsValue element in elements)
        {
            concatenating |= element.Type == JgsType.Array;
        }

        // An empty array is omitted from a MATLAB concatenation, and it is omitted before the kind
        // of the join is decided as well as before its size is: ['SN:' []] is the char row 'SN:',
        // not a numeric block that happens to hold text (M96b). The empty still has its say about
        // the numeric class, which StampLiteral reads from `elements` further down — [int8([]) 3]
        // is an int8 — so only the type dispatch below reads the shortened list.
        JgsValue[] joinable = Dialect.ConcatenatesBrackets ? WithoutEmpties(elements) : elements;

        // A row of nothing but empties, one an empty char that is not '', is that char's shape:
        // [blanks(0), ''] is the 1-by-0 char (open item 31, measured).
        if (Dialect.ConcatenatesBrackets
            && Array.TrueForAll(joinable, static e => e.Type == JgsType.String && e.AsString.Length == 0 && !e.IsStringArray)
            && Array.Exists(elements, static e => e.IsCharMatrix && e.ArrayLength == 0 && e.Rows > 0))
        {
            return JgsBuiltins.EmptyChar(elements.Where(static e => e.IsCharMatrix).Max(static e => e.Rows), 0);
        }

        // In JGS a bracket literal is a list, so [[1, 2], [3, 4]] is a matrix by nesting — the
        // spelling its own scripts and guide have always used. Only MATLAB concatenates here.
        concatenating &= Dialect.ConcatenatesBrackets;

        // A sparse piece makes the row sparse (open item 331, ADR 0369).
        if (Dialect.ConcatenatesBrackets && Array.Exists(elements, static e => e.Type == JgsType.Sparse))
        {
            return JgsBuiltins.ConcatenateSparse([elements], array.Line, array.Column);
        }

        // A bracket holding any table joins tables (V6, #121): [T U] puts the variables side by
        // side, and a cell beside a table is read as a table. Asked before every other kind, as
        // the cell join below would otherwise take [T {3; 4}].
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0
            && Array.Exists(joinable, static e => e.Type == JgsType.Table))
        {
            return ConcatenateTables([joinable], array);
        }

        // A bracket holding any object makes an array of objects (open item 65): [s s2] is 1-by-2,
        // [s 1] holds Val116(1), and [s] is s. Asked before
        // structs, because a struct beside an object goes through its constructor (open item 121).
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0
            && Array.Exists(joinable, static e => e.Type == JgsType.Object))
        {
            return ConcatenateObjects([elements], array); // it leaves out its own empties: string.empty is converted
        }

        // A function handle is a class with no arrays (open item 129): one alone is itself, more are
        // R2025b's refusal. Asked before structs, which R2025b tries to convert to a handle.
        if (Dialect.ConcatenatesBrackets && Dialect.IsMatlab && Array.Exists(joinable, static e => e.Type == JgsType.Function))
        {
            return JoinFunctionHandles([joinable], array);
        }

        // A containers.Map joins by its class's own verbs, its empties included (open item 317, ADR 0358).
        if (Dialect.IsMatlab && JgsBuiltins.AnyMatlabMap([elements]))
        {
            return JgsBuiltins.JoinMaps([elements], array.Line, array.Column);
        }

        // An MException beside MExceptions is an MException array (open item 365, ADR 0399).
        if (Dialect.IsMatlab && AnyException([elements]))
        {
            return ConcatenateExceptions([elements], array);
        }

        // A bracket holding any struct concatenates into a struct array (M65). Asked before the
        // string and numeric joins for the same reason they are asked before each other: the type of
        // the pieces decides what the bracket means.
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0
            && Array.Exists(joinable, static e => e.Type == JgsType.Struct))
        {
            return ConcatenateStructs([joinable], array);
        }

        if (Dialect.ConcatenatesBrackets && joinable.Length > 0 && Array.Exists(joinable, static e => e.IsCategorical))
        {
            return ConcatenateCategoricals([joinable], array); // open item 115
        }

        // A bracket holding any cell joins the cells (M68), which the block machinery below cannot do:
        // it measures a cell as a single element, so an empty one left a phantom behind.
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0
            && Array.Exists(joinable, static e => e.Type == JgsType.Cell))
        {
            return ConcatenateCells([joinable], array);
        }

        // A bracket holding any string array is a string array (M63): ["a" "b"] is 1-by-2, and
        // ["a" 'b'] is too, because a char row joining a string becomes one of its elements rather
        // than being spliced character by character. This is MATLAB's rule and the reason a script
        // can build a list of labels without a cell. It is asked first, because the char-row join
        // below would otherwise swallow the mixed case.
        //
        // Through the block machinery rather than by running the pieces together, because a piece
        // may be taller than one row: [s s] where s is 2-by-1 is 2-by-2, and until M121 it was the
        // 1-by-4 that flattening every piece into one list makes of it. One row of blocks is what
        // the multi-row arm below has always done with each of its rows.
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0
            && Array.Exists(joinable, static e => e.IsStringArray))
        {
            return JgsBuiltins.ConcatenateStringArrays([joinable], array.Line, array.Column);
        }

        // Char rows join into one longer char row: ['SN:' id] is how a MATLAB script builds a label.
        // The test is on the values, not on how they were written: it used to require a single-quoted
        // literal among them, which was the only way to tell a char row from a double-quoted one
        // before strings had a type of their own — and which meant [a b], with both chars held in
        // variables, never joined at all.
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0
            && Array.TrueForAll(joinable, static e => e.Type == JgsType.String))
        {
            var text = new StringBuilder();
            foreach (JgsValue piece in joinable)
            {
                text.Append(piece.AsString);
            }

            return JgsValue.Str(text.ToString());
        }

        // A number joining char rows is the character it codes for (V6): ['ab' 67] is 'abC',
        // and the class of the join is char (measured). It was a two-element list of a text
        // and a number, whose class answered double.
        if (Dialect.ConcatenatesBrackets && joinable.Length > 1
            && Array.Exists(joinable, static e => e.Type == JgsType.String)
            && Array.TrueForAll(joinable, static e => e.Type == JgsType.String || IsPlainNumberRow(e)))
        {
            var text = new StringBuilder();
            foreach (JgsValue piece in joinable)
            {
                if (piece.Type == JgsType.String)
                {
                    text.Append(piece.AsString);
                    continue;
                }

                for (int i = 0; i < (piece.Type == JgsType.Array ? piece.ArrayLength : 1); i++)
                {
                    text.Append((char)(int)(piece.Type == JgsType.Array ? piece.ElementAt(i) : piece).AsNumber);
                }
            }

            return JgsValue.Str(text.ToString());
        }

        // A single row holding a char matrix joins side by side (M105): [A, A] is 2-by-6 char where A
        // is 2-by-3. The all-char-row join above has already taken the commoner case.
        if (Dialect.ConcatenatesBrackets && joinable.Length > 0 && StacksCharRows([joinable]))
        {
            return ConcatenateCharRows([joinable], array);
        }

        // [] itself lands here — nothing to concatenate, nothing to pack — and in MATLAB it is the
        // 0-by-0 empty rather than the 1-by-0 row an unshaped array would otherwise be. JGS's empty
        // list goes on down the ordinary road, so its storage is packed or boxed as it always was.
        if (elements.Length == 0 && Dialect.ConcatenatesBrackets)
        {
            return EmptyBracket();
        }

        var rows = new List<JgsValue[]> { elements };
        if (!concatenating)
        {
            JgsValue list = JgsPacking.Enabled && PackedOps.TryPackElements(elements, out JgsValue packed)
                ? packed
                : JgsValue.Array(elements);
            return StampLiteral(list, rows, array);
        }

        var shapes = new List<(int Height, int Width)[]> { new (int, int)[elements.Length] };
        for (int i = 0; i < elements.Length; i++)
        {
            shapes[0][i] = BlockShape(elements[i]);
        }

        (int height, int width) = MeasureLiteral(rows, shapes, array.Line, array.Column, Dialect.IsMatlab);
        return height == 0 || width == 0
            ? StampLiteral(EmptyJoin(shapes), rows, array)
            : StampLiteral(AssembleLiteral(rows, shapes, height, width), rows, array);
    }

    /// <summary>
    /// Joins the pieces of a bracket literal that holds at least one string array into a single row
    /// of strings (M63). A char row or a number joining them contributes one element, not one per
    /// character or one per number: <c>["a" 'bc' 3]</c> is 1-by-3, and the last two are the strings
    /// <c>"bc"</c> and <c>"3"</c>, which is MATLAB's rule and the reason this cannot reuse the
    /// numeric concatenation machinery below.
    /// </summary>
    /// <summary>A real number, or a one-row array of them, with no time on it — what joins a char row as characters.</summary>
    private static bool IsPlainNumberRow(JgsValue value)
    {
        if (value.IsTime)
        {
            return false;
        }

        if (value.Type == JgsType.Number)
        {
            return true;
        }

        if (value.Type != JgsType.Array || value.IsStringArray || value.IsCharMatrix || value.Rows != 1 || value.IsNd)
        {
            return false;
        }

        for (int i = 0; i < value.ArrayLength; i++)
        {
            if (value.ElementAt(i).Type != JgsType.Number)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether any row of a bracket literal holds a string array.</summary>
    private static bool AnyStringArray(List<JgsValue[]> rows)
    {
        foreach (JgsValue[] row in rows)
        {
            if (Array.Exists(row, static e => e.IsStringArray))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a bracket literal stacks char into a char matrix (M105): every piece is char, and
    /// either there is more than one bracket row or one of the pieces is already a char matrix.
    /// </summary>
    /// <remarks>
    /// A single row of nothing but char rows is left to the join above, which is the older and
    /// cheaper path and answers the same thing — <c>['ab' 'cd']</c> is the char row <c>'abcd'</c>.
    /// A bracket mixing char with numbers is left alone too: MATLAB reads the numbers as code points
    /// there, which this does not do and did not do before.
    /// </remarks>
    private static bool StacksCharRows(List<JgsValue[]> rows)
    {
        bool anyChar = false;
        bool anyMatrix = false;
        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue piece in row)
            {
                // An empty char other than '' (the 1-by-0 of blanks(0)) is char all the same, and its
                // shape is what a bracket of nothing else answers (open item 31).
                if (IsEmptyPiece(piece) && !piece.IsCharMatrix)
                {
                    continue;
                }

                // A number stacked with char rows is the character it codes for: ['a'; 66] is the
                // 2-by-1 char 'a';'B' (open item 124, measured).
                if (piece.Type != JgsType.String && !piece.IsCharMatrix)
                {
                    if (IsPlainNumberRow(piece))
                    {
                        continue;
                    }

                    return false;
                }

                anyChar = true;
                anyMatrix |= piece.IsCharMatrix;
            }
        }

        return anyChar && (anyMatrix || rows.Count > 1);
    }

    /// <summary>A row of numbers as the characters they code for.</summary>
    private static string CharsOfNumberRow(JgsValue piece)
    {
        if (piece.Type == JgsType.Number)
        {
            return ((char)(int)piece.AsNumber).ToString();
        }

        var text = new StringBuilder(piece.ArrayLength);
        for (int i = 0; i < piece.ArrayLength; i++)
        {
            text.Append((char)(int)piece.ElementAt(i).AsNumber);
        }

        return text.ToString();
    }

    /// <summary>Whether a bracket piece contributes nothing, and so is omitted from the join.</summary>
    private static bool IsEmptyPiece(JgsValue piece) =>
        (piece.Type == JgsType.Array && piece.ArrayLength == 0)
        || (piece.Type == JgsType.String && piece.AsString.Length == 0);

    /// <summary>
    /// Stacks char rows and char matrices into one char matrix (M105), the way MATLAB's own
    /// concatenation does: within a bracket row the blocks stand side by side and must agree on
    /// height, then the rows stack and must agree on width.
    /// </summary>
    /// <remarks>
    /// MATLAB pads nothing here — <c>['a'; 'bcd']</c> is an error, and only <c>char</c> and
    /// <c>strvcat</c> pad — so a width that does not line up is refused with MATLAB's own message
    /// rather than quietly filled with spaces.
    /// </remarks>
    private static JgsValue ConcatenateCharRows(List<JgsValue[]> rows, Node at)
    {
        var stacked = new List<string>();
        int width = -1;
        int emptyRows = 0;
        foreach (JgsValue[] row in rows)
        {
            List<string>? band = null;
            int emptyHeight = 0;
            foreach (JgsValue piece in row)
            {
                if (IsEmptyPiece(piece))
                {
                    // A 1-by-0 (or n-by-0) char holds rows of nothing: [blanks(0); blanks(0)] is
                    // 2-by-0 and [blanks(0); ''] is 1-by-0 (open item 31, measured).
                    if (piece.IsCharMatrix)
                    {
                        emptyHeight = System.Math.Max(emptyHeight, piece.Rows);
                    }

                    continue;
                }

                string[] block = piece.Type == JgsType.String ? [piece.AsString]
                    : piece.IsCharMatrix ? piece.CharMatrixRows()
                    : [CharsOfNumberRow(piece)];

                if (band is null)
                {
                    band = [.. block];
                    continue;
                }

                if (band.Count != block.Length)
                {
                    throw new JgsRuntimeException(at.Line, at.Column,
                        "MATLAB:catenate:dimensionMismatch",
                        "Dimensions of arrays being concatenated are not consistent.");
                }

                for (int i = 0; i < band.Count; i++)
                {
                    band[i] += block[i];
                }
            }

            if (band is null)
            {
                emptyRows += emptyHeight;
                continue;
            }

            if (width < 0)
            {
                width = band[0].Length;
            }
            else if (width != band[0].Length)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    "MATLAB:catenate:dimensionMismatch",
                    "Dimensions of arrays being concatenated are not consistent.");
            }

            stacked.AddRange(band);
        }

        // One row is a char row, which is what a bracket that stacked nothing is worth: ['ab'; []]
        // is the char row 'ab' in MATLAB, not a 1-by-2 char matrix wearing a tag.
        return stacked.Count switch
        {
            0 => JgsBuiltins.EmptyChar(emptyRows, 0),
            1 => JgsValue.Str(stacked[0]),
            _ => JgsValue.CharMatrix([.. stacked]),
        };
    }

    /// <summary>
    /// The block a value contributes to a literal. An empty array contributes no elements, but it
    /// keeps its own shape here rather than being flattened to 0-by-0: when every block is empty
    /// that shape is the only thing left to answer with, and <c>[zeros(0, 0), zeros(1, 0)]</c> is
    /// 1-by-0 in MATLAB where <c>[zeros(0, 0), zeros(0, 0)]</c> is 0-by-0 (M96b).
    /// </summary>
    private static (int Height, int Width) BlockShape(JgsValue value) =>
        value.Type != JgsType.Array ? (1, 1) : (JgsMatrix.RowCount(value), JgsMatrix.ColCount(value));

    /// <summary>Whether a block holds no elements, whatever shape it wears.</summary>
    private static bool IsEmptyBlock((int Height, int Width) shape) => shape.Height == 0 || shape.Width == 0;

    /// <summary>
    /// Applies the orientation-free-vector leniency described on <see cref="EvaluateMatrix"/>: turns
    /// every 1-by-n block into n-by-1 when the literal stacks vectors and at least one is a column.
    /// </summary>
    private static void ReadRowsAsColumns(List<(int Height, int Width)[]> shapes)
    {
        bool allVectors = true;
        bool anyColumn = false;
        foreach ((int Height, int Width)[] row in shapes)
        {
            foreach ((int height, int width) in row)
            {
                if (IsEmptyBlock((height, width)))
                {
                    continue;
                }

                allVectors &= height == 1 || width == 1;
                anyColumn |= width == 1 && height > 1;
            }
        }

        if (!allVectors || !anyColumn)
        {
            return;
        }

        foreach ((int Height, int Width)[] row in shapes)
        {
            for (int i = 0; i < row.Length; i++)
            {
                if (row[i].Height == 1 && row[i].Width > 1)
                {
                    row[i] = (row[i].Width, 1);
                }
            }
        }
    }

    /// <summary>Checks that the blocks tile a rectangle and returns its size.</summary>
    private static (int Height, int Width) MeasureLiteral(
        List<JgsValue[]> rows, List<(int Height, int Width)[]> shapes, Node at, bool matlab = false) =>
        MeasureLiteral(rows, shapes, at.Line, at.Column, matlab);

    /// <summary>R2025b's refusal of a bracket whose pieces do not fit together (ADR 0214).</summary>
    private static JgsRuntimeException CatenateMismatch(int line, int column) =>
        new(line, column, "MATLAB:catenate:dimensionMismatch", "Dimensions of arrays being concatenated are not consistent.");

    private static (int Height, int Width) MeasureLiteral(
        List<JgsValue[]> rows, List<(int Height, int Width)[]> shapes, int atLine, int atColumn, bool matlab = false)
    {
        int height = 0;
        int width = -1;
        for (int r = 0; r < rows.Count; r++)
        {
            int rowHeight = -1;
            int rowWidth = 0;
            for (int i = 0; i < shapes[r].Length; i++)
            {
                (int blockHeight, int blockWidth) = shapes[r][i];
                if (IsEmptyBlock((blockHeight, blockWidth)))
                {
                    continue; // [] contributes nothing, exactly as in MATLAB
                }

                if (rowHeight < 0)
                {
                    rowHeight = blockHeight;
                }
                else if (blockHeight != rowHeight)
                {
                    throw matlab
                        ? CatenateMismatch(atLine, atColumn)
                        : new JgsRuntimeException(atLine, atColumn,
                            $"Cannot join these side by side: row {r + 1} starts {rowHeight} rows tall but element {i + 1} is {blockHeight}x{blockWidth}.");
                }

                rowWidth += blockWidth;
            }

            if (rowHeight < 0)
            {
                continue; // a row of nothing but empties
            }

            if (width < 0)
            {
                width = rowWidth;
            }
            else if (rowWidth != width)
            {
                throw matlab
                    ? CatenateMismatch(atLine, atColumn)
                    : new JgsRuntimeException(atLine, atColumn,
                        $"Cannot stack these: the literal is {width} columns wide but row {r + 1} is {rowWidth}.");
            }

            height += rowHeight;
        }

        return (height, width < 0 ? 0 : width);
    }

    /// <summary>
    /// Writes the blocks into one column-major result. Packed numeric blocks — the case a padded
    /// signal hits — go straight into a double buffer; anything else boxes and then repacks.
    /// </summary>
    private JgsValue AssembleLiteral(
        List<JgsValue[]> rows, List<(int Height, int Width)[]> shapes, int height, int width)
    {
        bool numeric = true;
        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue value in row)
            {
                numeric &= value.Type == JgsType.Number
                    || (value.Type == JgsType.Array && value.IsPacked && value.PackedKind == JgsPackedKind.Number);
            }
        }

        if (numeric && JgsPacking.Enabled)
        {
            var flat = new double[height * width];
            FillLiteral(rows, shapes, height, (destination, element) => flat[destination] = element.AsNumber);
            return JgsMatrix.FromColumnMajor(flat, height, width);
        }

        var boxed = new JgsValue[height * width];
        FillLiteral(rows, shapes, height, (destination, element) => boxed[destination] = element);
        if (JgsPacking.Enabled && PackedOps.TryPackElements(boxed, out JgsValue packed))
        {
            packed.Reshape(height, width);
            return packed;
        }

        return JgsValue.Shaped(boxed, height, width);
    }

    private void FillLiteral(
        List<JgsValue[]> rows, List<(int Height, int Width)[]> shapes, int height, Action<int, JgsValue> write)
    {
        int rowOrigin = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            int colOrigin = 0;
            int rowHeight = 0;
            for (int i = 0; i < rows[r].Length; i++)
            {
                (int blockHeight, int blockWidth) = shapes[r][i];
                if (IsEmptyBlock((blockHeight, blockWidth)))
                {
                    continue;
                }

                JgsValue block = rows[r][i];
                for (int c = 0; c < blockWidth; c++)
                {
                    int destination = ((colOrigin + c) * height) + rowOrigin;
                    for (int row = 0; row < blockHeight; row++)
                    {
                        write(destination + row, ReadBlock(block, blockHeight, row, c));
                    }
                }

                colOrigin += blockWidth;
                rowHeight = blockHeight;
            }

            rowOrigin += rowHeight;
            _cancelCheck?.Invoke();
        }
    }

    /// <summary>
    /// Element <c>(row, col)</c> of a literal block, read against the height the literal settled on
    /// rather than the block's own — which is what makes an adapted row vector read as a column.
    /// </summary>
    private static JgsValue ReadBlock(JgsValue block, int blockHeight, int row, int col)
    {
        if (block.Type != JgsType.Array)
        {
            return block;
        }

        return JgsMatrix.IsNested(block)
            ? block.ElementAt(row).ElementAt(col)
            : block.ElementAt((col * blockHeight) + row);
    }

    private static void FlattenInto(JgsValue value, List<JgsValue> into)
    {
        if (value.Type == JgsType.Array)
        {
            int count = value.ArrayLength;
            for (int i = 0; i < count; i++)
            {
                FlattenInto(value.ElementAt(i), into);
            }
        }
        else
        {
            into.Add(value);
        }
    }

    private JgsValue EvaluateUnary(UnaryExpr unary, JgsEnvironment env) =>
        EvaluateUnary(unary, env, out _);

    private JgsValue EvaluateUnary(UnaryExpr unary, JgsEnvironment env, out bool owned)
    {
        JgsValue operand = EvaluateOne(unary.Operand, env, ListUse.Operand);
        JgsValue answer = ApplyUnary(unary, operand);
        owned = OwnsFreshResult(answer, operand, null);
        return answer;
    }

    /// <summary>The unary operator itself, on an already-evaluated operand.</summary>
    private JgsValue ApplyUnary(UnaryExpr unary, JgsValue operand)
    {
        // ~T is the table's not, variable by variable; -T and +T are refused (open item 364, ADR 0401).
        if (Dialect.IsMatlab && operand.Type == JgsType.Table)
        {
            if (unary.Op != TokenType.Bang)
            {
                throw JgsBuiltins.TableNotNumeric(unary.Line, unary.Column);
            }

            return JgsBuiltins.TableUnary("not", operand.AsTable, [], 1, (a, _) => [ApplyUnary(unary, a[0])],
                requiresSort: false, supportsDim: false, dropUnits: true, this, unary.Line, unary.Column)[0];
        }

        // -x and +x of a calendarDuration (open item 347, ADR 0384).
        if (Dialect.IsMatlab && unary.Op is TokenType.Minus or TokenType.Plus && JgsBuiltins.IsCalendarDuration(operand))
        {
            return JgsBuiltins.CalendarSign(operand, unary.Op == TokenType.Minus);
        }

        if (operand.Type == JgsType.Struct && JgsBuiltins.TryDecompositionUnary(
            unary.Op switch
            {
                TokenType.Minus => "uminus",
                TokenType.Plus => "uplus",
                _ => string.Empty,
            },
            operand, unary.Line, unary.Column, out JgsValue negated))
        {
            return negated;
        }

        if (operand.IsCategorical)
        {
            throw JgsCategorical.NotNumeric(unary.Line, unary.Column); // -c and ~c are R2025b's refusal (open item 115)
        }

        // ~on is off, a member still; -on is logical's minus (open item 129, probe_129b).
        if (operand.AsExternalOrNull() is OnOffSwitchStateValue states)
        {
            operand = unary.Op == TokenType.Bang
                ? OnOffSwitchStateValue.Of([.. states.States.Select(static s => !s)], states.Rows, states.Columns)
                : states.Logical();
            if (unary.Op == TokenType.Bang)
            {
                return operand;
            }
        }

        if (AnyClasses && TryUnaryOverload(unary.Op, operand, unary, out JgsValue overloaded))
        {
            return overloaded;
        }

        // A MATLAB char is its codes under - and ~ (-'a' is -97, ~'ab' is [0 0]; open item 2).
        if (Dialect.IsMatlab && IsCharOperand(operand))
        {
            operand = CharCodes(operand);
        }

        if (unary.Op == TokenType.Plus)
        {
            return UnaryPlus(operand, unary);
        }

        // MATLAB's -x refuses what +x refuses (open item 341, ADR 0377).
        if (Dialect.IsMatlab && unary.Op == TokenType.Minus && RefusesUnarySign(operand))
        {
            throw new JgsRuntimeException(unary.Line, unary.Column, "MATLAB:math:mustBeNumericCharOrLogical",
                "Invalid data type. Argument must be numeric, char, or logical.");
        }

        if (unary.Op == TokenType.Bang)
        {
            // MATLAB's ~ is element-wise over arrays (~mask negates the mask, M43); JGS keeps
            // its scalar truthiness reading of !arr.
            if (Dialect.IsMatlab && MatlabNotOperand(operand, unary.Line, unary.Column) is { } notEmpty)
            {
                return notEmpty; // a NaN or complex refused, an empty's logical empty (ADR 0379)
            }

            if (Dialect.IsMatlab && operand.Type == JgsType.Array)
            {
                return JgsBuiltins.MapToBool("~", operand, static x => x == 0, unary.Line, unary.Column,
                    kernel: PackedMath.MaskTest.IsZero);
            }

            if (Dialect.IsMatlab && operand.Type == JgsType.Sparse)
            {
                return JgsBuiltins.SparseNot(operand, unary.Line, unary.Column); // a logical sparse matrix (open item 331)
            }

            return JgsValue.Bool(!operand.IsTruthy);
        }

        if (operand.IsStringArray)
        {
            throw new JgsRuntimeException(unary.Line, unary.Column,
                "Invalid data type. Argument must be numeric, char, or logical.");
        }

        // -S is sparse, real or complex (open item 298, ADR 0364).
        if (operand.Type == JgsType.Sparse)
        {
            return JgsBuiltins.SparseNegated(operand);
        }

        // Minus: numeric negation, element-wise over arrays (complex included). Negation stays inside
        // the operand's class, so -uint8(5) saturates to 0 rather than escaping to a negative double.
        return JgsNumericClasses.Stamp(
            MapNumeric(operand, static v => -v, "-", unary.Line, unary.Column, static c => -c,
                PackedMath.UnaryOp.Negate),
            operand.NumericClass);
    }

    /// <summary>
    /// MATLAB's <c>+x</c>, which only the MATLAB parser keeps (open item 330, ADR 0370): R2025b's
    /// uplus, so a char or a logical is a double, the zero-imaginary flag is dropped
    /// (<c>+complex(1, 0)</c> is real), and a string, cell, struct or function handle is
    /// <c>MATLAB:math:mustBeNumericCharOrLogical</c>. A char has been read as its codes already. A
    /// sparse matrix, a time and anything else this does not judge is handed back as it came, as
    /// the parser that dropped the + handed it back.
    /// </summary>
    /// <summary>Whether MATLAB's <c>+x</c> and <c>-x</c> refuse an operand: a string, cell, struct or function handle.</summary>
    internal static bool RefusesUnarySign(JgsValue operand) =>
        operand.IsStringArray || operand.Type is JgsType.Cell or JgsType.Struct or JgsType.Function;

    private JgsValue UnaryPlus(JgsValue operand, Node unary)
    {
        if (RefusesUnarySign(operand))
        {
            throw new JgsRuntimeException(unary.Line, unary.Column, "MATLAB:math:mustBeNumericCharOrLogical",
                "Invalid data type. Argument must be numeric, char, or logical.");
        }

        bool numeric = operand.Type is JgsType.Number or JgsType.Bool or JgsType.Complex
            || (operand.Type == JgsType.Array && !operand.IsTime && !operand.IsCategorical);
        if (!numeric || operand.Type == JgsType.Sparse)
        {
            return operand;
        }

        // -0 + x is x to the bit, signed zeros included, in x's class.
        return ApplyBinary(TokenType.Plus, JgsValue.Number(-0.0), operand, unary);
    }

    private JgsValue EvaluateLogical(LogicalExpr logical, JgsEnvironment env)
    {
        JgsValue left = EvaluateOne(logical.Left, env, ListUse.Condition);
        if (logical.Op == TokenType.AmpAmp)
        {
            return ShortCircuitTruth(left, logical.Left)
                ? JgsValue.Bool(ShortCircuitTruth(EvaluateOne(logical.Right, env, ListUse.Condition), logical.Right))
                : JgsValue.False;
        }

        // ||
        return ShortCircuitTruth(left, logical.Left)
            ? JgsValue.True
            : JgsValue.Bool(ShortCircuitTruth(EvaluateOne(logical.Right, env, ListUse.Condition), logical.Right));
    }

    private JgsValue EvaluateBinary(BinaryExpr binary, JgsEnvironment env) =>
        EvaluateBinary(binary, env, out _);

    private JgsValue EvaluateBinary(BinaryExpr binary, JgsEnvironment env, out bool owned)
    {
        if (binary.Op == TokenType.Plus && binary.Left is BinaryExpr { Op: TokenType.Plus } spine
            && JgsBuiltins.StringConcatChain.Enabled)
        {
            return EvaluatePlusChain(binary, spine, env, out owned);
        }

        JgsValue left = EvaluateOperand(binary.Left, env, out bool leftFresh);

        // M5's operand scope: `gv + bump()` holds its left operand as a share while the right one
        // runs script code, so bump's write to gv detaches gv and the sum reads what gv was.
        if (Dialect.CopyOnAssign && IsHoldable(left) && !IsInert(binary.Right, env))
        {
            var holds = new ScopeHolds();
            try
            {
                JgsValue held = Hold(left, ref holds);
                bool heldFresh = leftFresh && ReferenceEquals(held, left); // a share is a second holder
                JgsValue heldRight = EvaluateOperand(binary.Right, env, out bool heldRightFresh);
                JgsReuse.Operands heldReuse = JgsReuse.Candidates(heldFresh, heldRightFresh);
                JgsValue heldAnswer = ApplyBinary(binary.Op, held, heldRight, binary, heldReuse);
                holds.Keep(heldAnswer); // an operator overload may hand its operand back
                owned = OwnsAnswer(heldAnswer, held, heldRight, heldReuse);
                return heldAnswer;
            }
            finally
            {
                holds.Release();
            }
        }

        JgsValue right = EvaluateOperand(binary.Right, env, out bool rightFresh);
        JgsReuse.Operands reuse = JgsReuse.Candidates(leftFresh, rightFresh);
        JgsValue answer = ApplyBinary(binary.Op, left, right, binary, reuse);
        owned = OwnsAnswer(answer, left, right, reuse);
        return answer;
    }

    // --- A chain of + built once (ADR 0156, stage 09b) --------------------------------------------

    /// <summary>
    /// <c>a + b + c + ...</c>, a left spine of <c>+</c> nodes, evaluated as the pairs evaluate it —
    /// each operand in order, each pair's operator applied the moment its right operand exists —
    /// except that a run of pairs joining text is handed to one
    /// <see cref="JgsBuiltins.StringConcatChain"/> and its answer built once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A pair joins the chain only when it would have gone straight to
    /// <see cref="JgsBuiltins.ConcatenateStrings"/>: one side a string array and neither side an
    /// operand that anything in <see cref="ApplyBinaryCore(TokenType, JgsValue, JgsValue, Node)"/>
    /// claims first (<see cref="JoinsAsText"/>). Every other pair — numbers, an object's overloaded
    /// <c>plus</c>, a time — is <see cref="ApplyBinary"/> exactly as before, with a pending chain
    /// built first to be its left side. So no operand is evaluated earlier or later than it was, no
    /// operand is read earlier or later than it was, and no error changes its text, its node or its
    /// place in the order; the plan's restriction to pure operands is not needed for any of that,
    /// and the benchmark's own operand, <c>string(ids')</c>, would not have met it.
    /// </para>
    /// <para>
    /// A chain of numbers pays one extra test per pair and nothing else, and its outermost pair
    /// still says whether its answer is fresh, so <see cref="EvaluateForBinding"/> keeps eliding
    /// the copy of <c>y = a + b + c</c> it elided before.
    /// </para>
    /// </remarks>
    private JgsValue EvaluatePlusChain(BinaryExpr outer, BinaryExpr spine, JgsEnvironment env, out bool owned)
    {
        JgsBuiltins.StringConcatChain? chain = null;
        var holds = new ScopeHolds(); // M5: each pair's left side, while its right side runs
        try
        {
            JgsValue? left = FoldPlus(spine, env, ref chain, ref holds, out bool leftFresh);
            if (left is not null)
            {
                JgsValue heldLeft = HoldAcross(left, outer.Right, env, ref holds);
                leftFresh &= ReferenceEquals(heldLeft, left); // a share is a second holder (Z2a)
                left = heldLeft;
            }

            JgsValue right = EvaluateOperand(outer.Right, env, out bool rightFresh);
            if (chain is not null)
            {
                if (JoinsAsText(right))
                {
                    chain.Append(right, outer.Line, outer.Column);
                    owned = false;
                    return chain.Build();
                }

                left = chain.Build();
                leftFresh = false;
            }

            JgsReuse.Operands reuse = JgsReuse.Candidates(leftFresh, rightFresh);
            JgsValue answer = ApplyBinary(outer.Op, left!, right, outer, reuse);
            holds.Keep(answer);
            owned = OwnsAnswer(answer, left!, right, reuse);
            return answer;
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary>
    /// M5: <paramref name="value"/> as a scope holds it while <paramref name="next"/> is evaluated —
    /// a counted share when <paramref name="next"/> may run script code, the value itself otherwise.
    /// </summary>
    private JgsValue HoldAcross(JgsValue value, Expr next, JgsEnvironment env, ref ScopeHolds holds) =>
        Dialect.CopyOnAssign && IsHoldable(value) && !IsInert(next, env) ? Hold(value, ref holds) : value;

    /// <summary><see cref="HoldAcross"/> for a list of expressions still to be evaluated.</summary>
    private JgsValue HoldAcrossAll(JgsValue value, IReadOnlyList<Expr> next, JgsEnvironment env, ref ScopeHolds holds) =>
        Dialect.CopyOnAssign && IsHoldable(value) && !AllInert(next, env) ? Hold(value, ref holds) : value;

    /// <summary>
    /// One inner node of a <c>+</c> spine: its answer, or null while a chain is pending in
    /// <paramref name="chain"/>.
    /// </summary>
    private JgsValue? FoldPlus(
        BinaryExpr node, JgsEnvironment env, ref JgsBuiltins.StringConcatChain? chain, ref ScopeHolds holds,
        out bool fresh)
    {
        bool leftFresh;
        JgsValue? left = node.Left is BinaryExpr { Op: TokenType.Plus } inner
            ? FoldPlus(inner, env, ref chain, ref holds, out leftFresh)
            : EvaluateOperand(node.Left, env, out leftFresh);
        if (left is not null)
        {
            JgsValue heldLeft = HoldAcross(left, node.Right, env, ref holds);
            leftFresh &= ReferenceEquals(heldLeft, left); // a share is a second holder (Z2a)
            left = heldLeft;
        }

        JgsValue right = EvaluateOperand(node.Right, env, out bool rightFresh);

        if (chain is not null)
        {
            if (JoinsAsText(right))
            {
                chain.Append(right, node.Line, node.Column);
                fresh = false;
                return null;
            }

            left = chain.Build();
            leftFresh = false;
            chain = null;
        }
        else if ((left!.IsStringArray || right.IsStringArray) && JoinsAsText(left) && JoinsAsText(right))
        {
            chain = new JgsBuiltins.StringConcatChain(left, right, node.Line, node.Column);
            fresh = false;
            return null;
        }

        JgsReuse.Operands reuse = JgsReuse.Candidates(leftFresh, rightFresh);
        JgsValue answer = ApplyBinary(node.Op, left!, right, node, reuse);
        fresh = OwnsAnswer(answer, left!, right, reuse);
        return answer;
    }

    /// <summary>
    /// Whether an operand meeting a string array under <c>+</c> reaches
    /// <see cref="JgsBuiltins.ConcatenateStrings"/> with nothing claiming the pair first: not a
    /// decomposition or other struct, not an object, not sparse, not a time.
    /// </summary>
    private static bool JoinsAsText(JgsValue operand) =>
        operand.Type is JgsType.String or JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Cell
        || (operand.Type == JgsType.Array && !operand.IsTime);

    // --- Taking an operator's answer rather than copying it (M110) ------------------------------

    /// <summary>
    /// Whether an operator's answer is a packed array that this evaluation alone can reach, so the
    /// name being bound to it may take it instead of copying its whole buffer.
    /// </summary>
    /// <remarks>
    /// <para>
    /// MATLAB's assignment copies containers, because <c>b = a; b(1) = 0</c> must leave <c>a</c>
    /// alone. It does not have to copy <c>y = sin(x) .* exp(-x) + sqrt(x)</c>: the buffer that
    /// arithmetic just minted is held by nothing but the expression that made it, and copying it is
    /// a whole extra pass over memory — about 60 ms at 400 MB, measured in M92.
    /// </para>
    /// <para>
    /// The whole safety argument is that this question is asked and answered on the stack. Nothing
    /// is written on the value, so no "this one is fresh" mark can outlive the statement, reach a
    /// builtin that stores its argument, and come back later attached to something a name already
    /// holds. The only caller is <see cref="EvaluateForBinding"/>, which is called by
    /// <see cref="EvaluateAssign"/> and by nothing else.
    /// </para>
    /// <para>
    /// The conditions are what make the answer provably unshared. It must be packed and non-empty,
    /// which is the only case worth eliding and the only one whose storage is a single buffer. The
    /// operands must be ordinary numbers or arrays: an object, a struct, a sparse matrix or a
    /// time-tagged array sends
    /// <see cref="ApplyBinaryCore(TokenType, JgsValue, JgsValue, Node)"/> off to an operator
    /// overload, a stored decomposition factor or the calendar arithmetic, and those may hand back
    /// a value some other name holds. And it must be a different wrapper over different
    /// storage from either operand, which is what rules out an operator that returns what it was
    /// given — <c>A^1</c>, a conjugate transpose of a real, a unary plus. Every remaining road
    /// through the operator (the packed kernels, implicit expansion, the matrix product and solve,
    /// the boxed fallback, the blocked transpose) allocates its answer, and the operands are the
    /// only values any of them can see.
    /// </para>
    /// <para>
    /// The last two conditions cannot fire on the code as it stands, and were kept anyway. A user
    /// function cannot hand back a wrapper another name holds, because a parameter is bound through
    /// <see cref="CopyForBinding"/> and an output name is assigned; the functions that do answer with
    /// what they were given are builtins written in C#, and a call is never elided. So the identity
    /// checks are not carrying today's correctness — the operand check is. They are here because the
    /// claim this method makes has to stay true of roads not yet built, and three reference
    /// comparisons are a cheap way to make the answer wrong loudly rather than quietly.
    /// </para>
    /// </remarks>
    private static bool OwnsFreshResult(JgsValue answer, JgsValue left, JgsValue? right)
    {
        if (!answer.IsPacked && !answer.IsPackedComplex)
        {
            return false; // a scalar, a string, a cell — CopyForBinding is already cheap or a no-op
        }

        if (answer.ArrayLength == 0)
        {
            return false; // nothing to save, and the shared empties are not worth reasoning about
        }

        if (!IsOrdinaryOperand(left) || (right is not null && !IsOrdinaryOperand(right)))
        {
            return false;
        }

        if (ReferenceEquals(answer, left) || (right is not null && ReferenceEquals(answer, right)))
        {
            return false;
        }

        return !answer.SharesStorageWith(left) && (right is null || !answer.SharesStorageWith(right));
    }

    /// <summary>
    /// Whether an operand keeps the operator on its numeric roads — the ones whose answer is always
    /// freshly allocated from the operands alone.
    /// </summary>
    private static bool IsOrdinaryOperand(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array
        && value.TimeTag is null
        && !value.IsStringArray;

    // --- Reusing a fresh temporary as the answer's storage (Z2a, ADR 0173) ----------------------

    /// <summary>
    /// An operand of an operator, saying whether its value is storage this evaluation alone holds:
    /// a nested operator's answer that was owned (<see cref="OwnsFreshResult"/>, or a reuse
    /// decided by this rule one level down). Such a temporary is dropped the moment the enclosing
    /// operator answers, so the enclosing operator may write its answer into it
    /// (<see cref="PackedOps.TryArithmetic"/>). A call, an index read and a bare name are never
    /// fresh here, for the reason <see cref="EvaluateForBinding"/> gives.
    /// </summary>
    private JgsValue EvaluateOperand(Expr expr, JgsEnvironment env, out bool fresh)
    {
        // An operator handed a list is a call of plus with the list as its arguments in R2025b:
        // `s.f + 1` on a 1-by-2 struct array is MATLAB:maxrhs (open item 30), on an empty one
        // MATLAB:minrhs (open item 98, measured).
        if (Dialect.IsMatlab && expr is MemberExpr or BraceIndexExpr)
        {
            fresh = false;
            return EvaluateOne(expr, env, ListUse.Operand);
        }

        switch (expr)
        {
            case BinaryExpr binary:
                return EvaluateBinary(binary, env, out fresh);
            case UnaryExpr unary:
                return EvaluateUnary(unary, env, out fresh);
            case TransposeExpr transpose:
                return EvaluateTranspose(transpose, env, out fresh);
            default:
                fresh = false;
                return Evaluate(expr, env);
        }
    }

    /// <summary>
    /// Whether an operator's answer is this evaluation's own, when the answer may have been written
    /// into a fresh operand: a reused answer shares its storage with that operand by construction,
    /// so ownership is decided from the <em>other</em> operand alone (ownership transfer); an
    /// answer that reused nothing is <see cref="OwnsFreshResult"/>'s question as before.
    /// </summary>
    private static bool OwnsAnswer(JgsValue answer, JgsValue left, JgsValue right, JgsReuse.Operands reuse)
    {
        if (reuse != JgsReuse.Operands.None && answer.IsPacked)
        {
            if ((reuse & JgsReuse.Operands.Left) != 0 && ReusedInto(answer, left))
            {
                return OwnsFreshResult(answer, right, null);
            }

            if ((reuse & JgsReuse.Operands.Right) != 0 && ReusedInto(answer, right))
            {
                return OwnsFreshResult(answer, left, null);
            }
        }

        return OwnsFreshResult(answer, left, right);
    }

    /// <summary>
    /// Whether <paramref name="answer"/> is a new wrapper over a fresh <paramref name="operand"/>'s
    /// storage. The operand was this evaluation's own, so whichever road put the answer there,
    /// nobody else holds that storage.
    /// </summary>
    private static bool ReusedInto(JgsValue answer, JgsValue operand) =>
        !ReferenceEquals(answer, operand) && IsOrdinaryOperand(operand) && answer.SharesStorageWith(operand);

    /// <summary>Applies a binary operator to already-evaluated operands (shared with compound assignment).</summary>
    /// <summary>
    /// Applies a binary operator, then puts the answer back into the numeric class its operands
    /// agree on (M47).
    /// </summary>
    /// <remarks>
    /// Only arithmetic takes a class: a comparison answers a logical whatever it compared, and
    /// <c>&amp;</c>/<c>|</c> likewise. The rule itself lives in
    /// <see cref="JgsNumericClasses.Combine"/>, and it is what makes <c>uint8(200) + uint8(100)</c>
    /// saturate at 255 instead of quietly becoming 300.
    /// </remarks>
    private JgsValue ApplyBinary(TokenType op, JgsValue left, JgsValue right, Node at,
                                 JgsReuse.Operands reuse = JgsReuse.Operands.None)
    {
        // A table or timetable operand is R2025b's table math, variable by variable (open item 364,
        // ADR 0401); asked first, so a char beside the table is the table's refusal, but a duration,
        // datetime, categorical or object on the left keeps its own road.
        if (Dialect.IsMatlab && (left.Type == JgsType.Table || right.Type == JgsType.Table) && !JgsBuiltins.TableMathYields(left, right))
        {
            return JgsBuiltins.TableOperator(op, left, right, (o, l, r) => ApplyBinary(o, l, r, at), Host, at.Line, at.Column);
        }

        // A time or categorical on the left of a table refuses it in its own class's words (open item
        // 374, ADR 0408); text beside a datetime or duration under a sum or a comparison is the time it
        // reads as, or R2025b's refusal (open item 373, ADR 0408).
        if (Dialect.IsMatlab && right.Type == JgsType.Table && JgsBuiltins.TimeTableOperatorName(op) is { } tableOpName
            && JgsBuiltins.TimeLeftOfTableRefusal(tableOpName, left, right, at.Line, at.Column) is { } timeTableRefusal)
        {
            throw timeTableRefusal;
        }

        if (Dialect.IsMatlab && (left.IsTime || right.IsTime) && JgsBuiltins.TimeTextOperands(op, ref left, ref right, at.Line, at.Column))
        {
            reuse = JgsReuse.Operands.None;
        }

        // A categorical compares by name and refuses arithmetic (open item 115); asked before a char
        // operand is read as its codes.
        if (left.IsCategorical || right.IsCategorical)
        {
            return JgsCategorical.Compare(op, left, right, at.Line, at.Column);
        }

        // An enumeration compares by name with its members and with text (stage K9), before a char
        // operand is read as its codes.
        if (op is TokenType.EqualEqual or TokenType.BangEqual
            && (JgsBuiltins.IsEnumerationValue(left) || JgsBuiltins.IsEnumerationValue(right))
            && JgsBuiltins.EnumerationEquality(left, right, op == TokenType.EqualEqual, at.Line, at.Column) is { } named)
        {
            return named;
        }

        // MException compares element by element by value and has no other operator (open item 375, ADR 0405).
        if (Dialect.IsMatlab && (JgsBuiltins.IsExceptionValue(left) || JgsBuiltins.IsExceptionValue(right)))
        {
            return op is TokenType.EqualEqual or TokenType.BangEqual
                ? JgsBuiltins.ExceptionEquality(left, right, op == TokenType.BangEqual, at.Line, at.Column)
                : throw JgsBuiltins.ExceptionOperandRefusal(left, right, at.Line, at.Column)!;
        }

        // A plain struct has no operators (open item 384, ADR 0417).
        if (Dialect.IsMatlab && JgsBuiltins.PlainStructOperandRefusal(op, left, right, at.Line, at.Column) is { } structRefusal)
        {
            throw structRefusal;
        }

        // An operator with a .NET value on either side is the type's own (ADR 0174): == and ~=
        // through op_Equality where the type defines one, reference identity otherwise.
        if (left.Type == JgsType.External || right.Type == JgsType.External)
        {
            // An OnOffSwitchState compares by name and is logical's otherwise (open item 129).
            if (JgsBuiltins.TryOnOffOperator(op, left, right, at.Line, at.Column, (o, l, r) => ApplyBinary(o, l, r, at), out JgsValue onOff))
            {
                return onOff;
            }

            // Identity, element by element, for == on device objects and their arrays (open item 36) —
            // before the midi road, whose general external-array refusal would otherwise take them.
            if (JgsBuiltins.IsDeviceValue(left.AsExternalOrNull()) || JgsBuiltins.IsDeviceValue(right.AsExternalOrNull()))
            {
                return JgsBuiltins.DeviceOperator(op, left, right, at.Line, at.Column);
            }

            // A midimsgtype member is an int32 with a name; a midimsg has no operators (stage D10b).
            if (JgsBuiltins.TryMidiOperator(op, left, right, at.Line, at.Column, (o, l, r) => ApplyBinary(o, l, r, at), out JgsValue midi))
            {
                return midi;
            }

            // p + n on a lib.pointer, identity for == (ADR 0182).
            if (JgsBuiltins.IsLibValue(left.AsExternalOrNull()) || JgsBuiltins.IsLibValue(right.AsExternalOrNull()))
            {
                return JgsBuiltins.LibOperator(op, left, right, at.Line, at.Column);
            }

            return Net.NetOperators.Apply(op, left, right, at.Line, at.Column);
        }

        // A string array joins text under + and answers a string whatever class the other side wears
        // ("abc" + int8(5) is "abc5", measured), and refuses every other arithmetic operator in
        // MATLAB's words. Deciding here keeps the class machinery below from stamping int8 on text.
        if (IsArithmetic(op) && (left.IsStringArray || right.IsStringArray))
        {
            if (op != TokenType.Plus)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    "Invalid data type. Argument must be numeric, char, or logical.");
            }

            return ApplyBinaryCore(op, left, right, at);
        }

        // A MATLAB char row or matrix is a vector of codes under every operator that has a numeric
        // or char partner (open item 2, measured in R2025b): 'a' + 1 is 98, 'abc' == 'abd' is
        // [1 1 0], '123' - '0' is [1 2 3]. + joins text only with a string, which took the branch
        // above. The JGS dialect keeps + joining text (decision D2, 2026-10-03).
        if (Dialect.IsMatlab && IsTextComparisonWithString(op, left, right) && _stringComparisonDepth == 0)
        {
            // A string array compared with anything compares text; its elements reach the operator
            // one at a time below as plain text, which must not be read as char codes.
            _stringComparisonDepth++;
            try
            {
                return ApplyBinary(op, left, right, at, reuse);
            }
            finally
            {
                _stringComparisonDepth--;
            }
        }

        // A time against an integer or a single is the time class's own refusal, before the integer
        // class's and before a char partner is read as codes (open item 366, ADR 0402).
        if (Dialect.IsMatlab && (left.IsTime || right.IsTime) && JgsBuiltins.TimeOperandRefusal(op, left, right) is { } timeRefusal)
        {
            throw new JgsRuntimeException(at.Line, at.Column, timeRefusal.Id, timeRefusal.Message);
        }

        if (Dialect.IsMatlab && _stringComparisonDepth == 0 && (IsCharOperand(left) || IsCharOperand(right))
            && IsCodeOperand(left) && IsCodeOperand(right))
        {
            left = IsCharOperand(left) ? CharCodes(left) : left;
            right = IsCharOperand(right) ? CharCodes(right) : right;
            reuse = JgsReuse.Operands.None;
        }
        else if (Dialect.IsMatlab && IsArithmetic(op)
            && ((IsCharOperand(left) && right.Type == JgsType.Cell) || (IsCharOperand(right) && left.Type == JgsType.Cell)))
        {
            // 'a' + {1} is no text join in MATLAB (measured).
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:math:mustBeNumericCharOrLogical",
                "Invalid data type. Argument must be numeric, char, or logical.");
        }

        // A sparse operand of any class takes the sparse road before the class machinery below, which
        // has no sparse storage to stamp (open item 331, ADR 0369).
        if (left.Type == JgsType.Sparse || right.Type == JgsType.Sparse)
        {
            return JgsBuiltins.SparseOperator(op, left, right, at, (o, l, r) => ApplyBinary(o, l, r, at));
        }

        // A NaN, a complex or a non-numeric operand of & or |, an integer compared with a complex
        // number, and an empty operand's logical empty (open items 340, 341; ADR 0379).
        if (Dialect.IsMatlab && IsRelationalOrLogical(op) && MatlabLogicalOperands(op, left, right, at) is { } logicalEmpty)
        {
            return logicalEmpty;
        }

        // An integer class combines only with its own class or a scalar double under every arithmetic
        // operator, and R2025b says so before it looks at the shapes: a logical, a single, another
        // integer class or a double array is MATLAB:mixedClasses, a complex partner
        // MATLAB:complexInts, and the matrix operators ask about their shapes first (open item 333,
        // ADR 0370). The powers are asked below, after their own mpower refusal.
        if (Dialect.IsMatlab && IsArithmetic(op) && op is not (TokenType.Caret or TokenType.DotCaret)
            && JgsBuiltins.IntegerPairRefusal(op, left, right) is { } integerRefusal)
        {
            throw new JgsRuntimeException(at.Line, at.Column, integerRefusal.Id, integerRefusal.Message);
        }

        // Two arrays whose shapes do not expand into each other, under an elementwise operator, are
        // R2025b's MATLAB:sizeDimensionsMustMatch before any kernel says so in its own words (ADR 0214).
        if (Dialect.IsMatlab && left.Type == JgsType.Array && right.Type == JgsType.Array
            && !left.IsStringArray && !right.IsStringArray && !left.IsTime && !right.IsTime
            && IsElementwiseOperator(op) && !Expandable(JgsMatrix.DimsOf(left), JgsMatrix.DimsOf(right)))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:sizeDimensionsMustMatch",
                "Arrays have incompatible sizes for this operation.");
        }

        if (left.NumericClass == JgsNumericClass.Double && right.NumericClass == JgsNumericClass.Double)
        {
            return ApplyBinaryCore(op, left, right, at, JgsNumericClass.Double, out _, reuse);
        }

        if (!IsArithmetic(op))
        {
            return ApplyBinaryCore(op, left, right, at);
        }

        // MATLAB defines mpower for an integer class only when both operands are scalar, and says
        // so before it says anything about combining an integer with a double — so the refusal has
        // to come ahead of Combine below, which would otherwise report the combination as the
        // problem and name the wrong fix (M142).
        if (Dialect.IsMatlab && op == TokenType.Caret
            && (left.NumericClass.IsInteger() || right.NumericClass.IsInteger())
            && !(IsScalarOperand(left) && IsScalarOperand(right)))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:mpower:integerNotSupported", JgsBuiltins.MPowerIntegerRefusal);
        }

        // A complex partner of an integer power is MATLAB:complexInts first (open item 333, ADR 0370).
        if (Dialect.IsMatlab && op is (TokenType.Caret or TokenType.DotCaret)
            && JgsBuiltins.IntegerPairRefusal(op, left, right) is { } powerRefusal)
        {
            throw new JgsRuntimeException(at.Line, at.Column, powerRefusal.Id, powerRefusal.Message);
        }

        // R2025b raises an integer only with its own class or a double: a single or a logical on
        // the other side, or another integer class, is MATLAB:mixedClasses for ^ and .^, empty or
        // not (measured: int32(4) .^ single(0.5), int8(2) .^ true, true ^ int8(2); open item 321).
        if (Dialect.IsMatlab && op is (TokenType.Caret or TokenType.DotCaret)
            && JgsBuiltins.PowerMixesClasses(left, right))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:mixedClasses",
                "Integers can only be combined with integers of the same class, or scalar doubles.");
        }

        JgsNumericClass numericClass =
            JgsNumericClasses.Combine(left, right, OperatorSymbol(op), at.Line, at.Column);

        // R2025b raises an integer only to a power that is a whole number and not negative: x.^0.5,
        // x.^-1 and x.^NaN are refused for an integer class on either side (open item 272, ADR 0355).
        // An empty base raises nothing, and R2025b answers it.
        if (Dialect.IsMatlab && op is (TokenType.Caret or TokenType.DotCaret) && numericClass.IsInteger()
            && !(left.Type == JgsType.Array && left.ArrayLength == 0)
            && !JgsBuiltins.IntegerPowerAllowed(right))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:integerPower",
                "Integers can only be raised to positive integral powers.");
        }

        JgsValue answer = ApplyBinaryCore(op, left, right, at, numericClass, out bool alreadyInClass);
        if (!alreadyInClass)
        {
            return JgsNumericClasses.Stamp(answer, numericClass);
        }

        // The packed kernel rounded and saturated every element as it wrote it, so all that is left
        // is the tag itself; converting again would be a second sweep over the whole array to write
        // back exactly what is already there.
        answer.SetNumericClass(numericClass);
        return answer;
    }

    /// <summary>
    /// A .NET object joins nothing, itself included: <c>[m m]</c> and <c>[s 'x']</c> are R2025b's
    /// <c>MATLAB:class:concatenationScalar</c> (ADR 0174). A bracket around one value is that value.
    /// </summary>
    private static void RefuseExternalJoin(JgsValue[] pieces, Node at)
    {
        if (pieces.Length > 1 && Array.Exists(pieces, static p => p.Type == JgsType.External))
        {
            JgsValue first = Array.Find(pieces, static p => p.Type == JgsType.External)!;
            (string Identifier, string Message)? overridden = first.AsExternal switch
            {
                Devices.DeviceObject { Class.ConcatenationRefusal: { } ofScalar } => ofScalar,
                Devices.DeviceArray { Class.ConcatenationRefusal: { } ofArray } => ofArray,
                _ => null,
            };
            if (overridden is { } refusal)
            {
                throw new JgsRuntimeException(at.Line, at.Column, refusal.Identifier, refusal.Message);
            }

            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:class:concatenationScalar",
                $"Concatenation of objects of class '{first.AsExternal.ClassName}' is not allowed.");
        }
    }

    /// <summary>
    /// A one-subscript write whose right side has another count of elements: R2025b's
    /// MATLAB:matrix:singleSubscriptNumelMismatch in the MATLAB dialect (ADR 0214), JGS's own sentence otherwise.
    /// </summary>
    private JgsRuntimeException AssignCountMismatch(int have, int want, Node at) => Dialect.IsMatlab
        ? new JgsRuntimeException(at.Line, at.Column, "MATLAB:matrix:singleSubscriptNumelMismatch",
            "Unable to perform assignment because the left and right sides have a different number of elements.")
        : new JgsRuntimeException(at.Line, at.Column, $"Cannot assign {have} values into {want} selected elements.");

    /// <summary>
    /// A two-subscript write whose right side does not fit the selection: R2025b's
    /// MATLAB:subsassigndimmismatch, naming both sizes, in the MATLAB dialect (ADR 0214).
    /// </summary>
    private JgsRuntimeException AssignShapeMismatch(JgsValue rhs, int rows, int cols, Node at) => Dialect.IsMatlab
        ? new JgsRuntimeException(at.Line, at.Column, "MATLAB:subsassigndimmismatch",
            $"Unable to perform assignment because the size of the left side is {rows}-by-{cols} and the size of the right side is "
            + (IsEmptyCharRow(rhs) ? "0-by-0." : $"{JgsMatrix.RowCount(rhs)}-by-{JgsMatrix.ColCount(rhs)}.")) // '' is 0-by-0 (ADR 0402)
        : new JgsRuntimeException(at.Line, at.Column, $"Cannot assign {rhs.ArrayLength} values into a {rows}x{cols} selection.");

    /// <summary>
    /// How many values a comma-separated list expression stands for, where that can be told without
    /// running anything: a field of a struct-array variable (<c>s.f</c>) or a brace index of a cell
    /// variable with one subscript (<c>c{:}</c>, <c>c{1:2}</c>). 1 for anything else (open item 30).
    /// </summary>
    private int ListLength(Expr expression, JgsEnvironment env)
    {
        switch (expression)
        {
            case MemberExpr { Target: VariableExpr owner } when LookUp(owner.Name, env, out JgsValue held)
                && held.Type == JgsType.Struct && held.IsStructArray:
                return held.AsStructArray.Length;
            case MemberExpr { Target: VariableExpr objectOwner } when LookUp(objectOwner.Name, env, out JgsValue objects)
                && objects.Type == JgsType.Object && objects.IsObjectArray:
                return objects.ArrayLength; // a.p over an array of objects (open item 116)
            case MemberExpr { Target: CallExpr or IndexExpr } picked when RootName(picked.Target) is { } root
                && LookUp(root, env, out JgsValue whole) && (whole.IsObjectArray || whole.IsStructArray):
                return -1; // a(1:2).p: how many the subscript picks is known once it is read (open item 121)
            case BraceIndexExpr { Target: VariableExpr owner, Indices.Count: 1 } brace when LookUp(owner.Name, env, out JgsValue cell)
                && cell.Type == JgsType.Cell:
                if (brace.Indices[0] is AllExpr)
                {
                    return cell.AsCell.Length;
                }

                return brace.Indices[0] is RangeExpr && IsInert(brace.Indices[0], env)
                    && EvaluateIndexArgument(brace.Indices[0], cell.AsCell.Length, env) is { Type: JgsType.Array } picks
                    ? picks.ArrayLength
                    : 1;
            default:
                return 1;
        }
    }

    /// <summary>The operators that pair elements, whatever the operands' shapes: never a matrix product or solve.</summary>
    private static bool IsElementwiseOperator(TokenType op) => op is TokenType.Plus or TokenType.Minus
        or TokenType.DotStar or TokenType.DotSlash or TokenType.DotBackslash or TokenType.DotCaret
        or TokenType.EqualEqual or TokenType.BangEqual or TokenType.Less or TokenType.LessEqual
        or TokenType.Greater or TokenType.GreaterEqual or TokenType.Amp or TokenType.Pipe;

    /// <summary>Whether two shapes expand into each other: each dimension equal, or one of them 1.</summary>
    private static bool Expandable(int[] left, int[] right)
    {
        for (int d = 0; d < Math.Max(left.Length, right.Length); d++)
        {
            int a = d < left.Length ? left[d] : 1;
            int b = d < right.Length ? right[d] : 1;
            if (a != b && a != 1 && b != 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>How deep this thread is inside a comparison with a string array, whose elements compare as text.</summary>
    [ThreadStatic]
    private static int _stringComparisonDepth;

    /// <summary>A MATLAB char row (a JGS string that is not a string array) or a char matrix.</summary>
    private static bool IsCharOperand(JgsValue value) =>
        (value.Type == JgsType.String && !value.IsStringArray) || (value.Type == JgsType.Array && value.IsCharMatrix);

    /// <summary>An operand a char's codes combine with: a number, a logical, a complex, a numeric or char array.</summary>
    private static bool IsCodeOperand(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex
        || (value.Type == JgsType.String && !value.IsStringArray)
        || (value.Type == JgsType.Array && !value.IsStringArray && !value.IsTime);

    /// <summary>A char compared with a string array is a text comparison, which the string side owns.</summary>
    private static bool IsTextComparisonWithString(TokenType op, JgsValue left, JgsValue right) =>
        (left.IsStringArray || right.IsStringArray) && op is TokenType.EqualEqual or TokenType.BangEqual
            or TokenType.Less or TokenType.LessEqual or TokenType.Greater or TokenType.GreaterEqual;

    /// <summary>
    /// A char row or matrix as the double array of its codes, in its shape: one character is the
    /// number, '' the 0-by-0 empty (open item 2).
    /// </summary>
    private static JgsValue CharCodes(JgsValue value)
    {
        if (value.Type == JgsType.String)
        {
            string text = value.AsString;
            if (text.Length == 1)
            {
                return JgsValue.Number(text[0]);
            }

            if (text.Length == 0)
            {
                return JgsMatrix.FromColumnMajorDims([], [0, 0]);
            }

            var codes = new double[text.Length];
            for (int i = 0; i < codes.Length; i++)
            {
                codes[i] = text[i];
            }

            return JgsMatrix.FromColumnMajor(codes, 1, codes.Length);
        }

        var values = new double[value.ArrayLength];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = value.ElementAt(i).AsNumber;
        }

        return JgsMatrix.FromColumnMajorDims(values, JgsMatrix.DimsOf(value));
    }

    /// <summary>The operators whose result carries a numeric class; everything else answers logical.</summary>
    private static bool IsArithmetic(TokenType op) => op is TokenType.Plus or TokenType.Minus
        or TokenType.Star or TokenType.Slash or TokenType.Backslash or TokenType.Caret
        or TokenType.DotStar or TokenType.DotSlash or TokenType.DotBackslash or TokenType.DotCaret;

    /// <summary>
    /// Whether an operand is written as a constant: number literals joined by arithmetic operators
    /// and signs, which R2025b folds when it reads the file (open item 341, ADR 0377).
    /// </summary>
    private static bool IsWrittenConstant(Expr operand) => operand switch
    {
        NumberLiteral number => number.IntegerClass is null,
        ArrayLiteral { Elements.Count: 1 } bracketed => IsWrittenConstant(bracketed.Elements[0]),
        MatrixLiteral { Rows: [{ Count: 1 } row] } => IsWrittenConstant(row[0]),
        UnaryExpr { Op: TokenType.Minus or TokenType.Plus } signed => IsWrittenConstant(signed.Operand),
        BinaryExpr { Op: TokenType.Plus or TokenType.Minus or TokenType.Star or TokenType.Slash or TokenType.DotStar
            or TokenType.DotSlash or TokenType.Caret or TokenType.DotCaret } arithmetic
            => IsWrittenConstant(arithmetic.Left) && IsWrittenConstant(arithmetic.Right),
        _ => false,
    };

    private JgsValue ApplyBinaryCore(TokenType op, JgsValue left, JgsValue right, Node at) =>
        ApplyBinaryCore(op, left, right, at, JgsNumericClass.Double, out _);

    /// <summary>
    /// <see cref="ApplyBinaryCore(TokenType, JgsValue, JgsValue, Node)"/>, told which numeric class
    /// the answer is owed so that the packed kernels can round into it as they compute (M97).
    /// </summary>
    /// <remarks>
    /// <paramref name="alreadyInClass"/> comes back true only where a kernel actually applied the
    /// class, which is the one road on which the caller may skip its own conversion. Every other
    /// road — a boxed fallback, a matrix operation, an expansion, a promotion to complex — answers
    /// false and is converted afterwards exactly as it always was.
    /// </remarks>
    private JgsValue ApplyBinaryCore(TokenType op, JgsValue left, JgsValue right, Node at,
                                     JgsNumericClass into, out bool alreadyInClass,
                                     JgsReuse.Operands reuse = JgsReuse.Operands.None)
    {
        alreadyInClass = false;

        // A decomposition object is a struct wearing a class name, so it has to claim the operator
        // before the struct is read as anything else. Its four operators are the reason it exists:
        // the backslash is the whole point of having factored the matrix.
        if ((left.Type == JgsType.Struct || right.Type == JgsType.Struct)
            && JgsBuiltins.TryDecompositionBinary(
                OperatorMethodName(op) ?? string.Empty, left, right, at.Line, at.Column,
                out JgsValue viaDecomposition))
        {
            return viaDecomposition;
        }

        // An operand that is an instance of a user class decides what the operator means (M68), and
        // has to decide before any numeric reading of the operands below — the same lesson M63 and
        // M64 each learnt one branch lower down.
        if (AnyClasses && TryOperatorOverload(op, left, right, at, out JgsValue overloaded))
        {
            return overloaded;
        }

        // Sparse operands route through their own kernels (M42) before any dense machinery sees them.
        if (left.Type == JgsType.Sparse || right.Type == JgsType.Sparse)
        {
            return JgsBuiltins.SparseOperator(op, left, right, at, (o, l, r) => ApplyBinary(o, l, r, at)); // open item 331
        }

        // Time arithmetic resolves before every numeric reading of the operands (M64), which has to
        // include the matrix forms below and not only the implicit expansion further down. A scalar
        // datetime is a 1-by-1 array of milliseconds, so `duration * duration` went to matrix
        // multiplication and answered with a number instead of being refused — the same shape of
        // mistake M63 made by putting string concatenation below expansion, one branch higher up.
        if (JgsBuiltins.IsTimeArithmetic(op, left, right))
        {
            return JgsBuiltins.TimeBinary(op, left, right, at.Line, at.Column,
                (o, a, b) => ApplyBinaryCore(o, a, b, at));
        }

        // MATLAB's '*', '/', '\' and '^' are matrix operations; only the dotted spellings are
        // elementwise. Everything below this point is elementwise, so the matrix forms resolve first.
        if (Dialect.IsMatlab)
        {
            // MATLAB's matrix operators read a 1-by-1 array as the scalar it was written from:
            // `[1]` and `1` are the same value, so `zeros(2, 3) * [1]` is a scaling and not a
            // product with a one-row right-hand side (M138). Which side has to be the scalar is
            // each operator's own business — `A / s` divides elementwise where `s / A` still
            // solves — so the two questions are asked once here and answered per operator by
            // ScalarForm below.
            bool leftScalar = IsScalarOperand(left);
            bool rightScalar = IsScalarOperand(right);

            bool ScalarForm(TokenType which) => which switch
            {
                TokenType.Star => leftScalar || rightScalar,
                TokenType.Slash => rightScalar,
                TokenType.Backslash or TokenType.Caret => leftScalar,
                _ => false,
            };

            // x .^ 1 hands a flagged array back complex, as R2025b does; a scalar, any other exponent
            // and an exponent of another class drop the flag (open item 330, ADR 0370). R2025b keeps
            // it only for a 1 written as a constant (x .^ 1, x .^ (2 - 1)); a 1 held in a variable or
            // answered by a call drops it like any other exponent (open item 341, ADR 0377).
            if (op == TokenType.DotCaret && right.NumericClass == JgsNumericClass.Double
                && (right.Type == JgsType.Number ? right.AsNumber == 1
                    : right.Type == JgsType.Array && right.ArrayLength == 1 && !right.IsPackedComplex
                      && !JgsBuiltins.IsLogicalValue(right) && right.ElementAt(0) is { Type: JgsType.Number } held && held.AsNumber == 1)
                && left.Type == JgsType.Array && left.ArrayLength > 1
                && (at is not BinaryExpr written || IsWrittenConstant(written.Right))
                && JgsBuiltins.IsZeroImagFlagged(left))
            {
                return JgsBuiltins.FlaggedToFirstPower(left);
            }

            if (op == TokenType.DotBackslash)
            {
                // a .\ b is b ./ a — elementwise division read the other way around. Mapping onto
                // './' (not '/') keeps the swapped operands off the matrix-division branch below.
                (left, right) = (right, left);
                (leftScalar, rightScalar) = (rightScalar, leftScalar);
                reuse = JgsReuse.Swapped(reuse);
                op = TokenType.DotSlash;
            }

            if (op == TokenType.Backslash)
            {
                // A 1-by-1 left-hand side is a scalar divisor rather than a system to solve, so
                // it takes the swap below exactly as a bare number does: `[2] \ A` is `A / 2`.
                if (left.Type == JgsType.Array && !ScalarForm(op))
                {
                    // A bare number on the right is the one-by-one it would be with brackets round
                    // it, and a one-row matrix has room for exactly that: `[1 2 3] \ 2` is one
                    // equation in three unknowns, which MATLAB solves rather than refuses (M140).
                    if (right.Type == JgsType.Array || rightScalar)
                    {
                        return MatrixOperation(op, left, right, at);
                    }

                    throw new JgsRuntimeException(at.Line, at.Column,
                        "'\\' expects a right-hand side with as many rows as the left matrix.");
                }

                // scalar \ x is x / scalar.
                (left, right) = (right, left);
                (leftScalar, rightScalar) = (rightScalar, leftScalar);
                reuse = JgsReuse.Swapped(reuse);
                op = TokenType.Slash;
            }

            if (op is TokenType.DotStar or TokenType.DotSlash or TokenType.DotCaret)
            {
                op = op switch
                {
                    TokenType.DotStar => TokenType.Star,
                    TokenType.DotSlash => TokenType.Slash,
                    _ => TokenType.Caret,
                };
            }
            else if (op == TokenType.Caret && leftScalar && !rightScalar && IsPowerExponentMatrix(right))
            {
                // `s ^ A` is the other half of mpower, and the half that had never been written: a
                // scalar raised to a matrix is the matrix function f(x) = s^x, not the elementwise
                // power this used to fall through to (M142). ScalarForm says the left side is the
                // scalar one for '^', which is exactly the shape that reaches here.
                return JgsBuiltins.ScalarMatrixPower(left, right, at.Line, at.Column);
            }
            else if (op == TokenType.Caret && !ScalarForm(op) && rightScalar && left.Type == JgsType.Array
                     && !IsMatrix(left) && JgsMatrix.RowCount(left) != JgsMatrix.ColCount(left))
            {
                // A vector (or an empty that is not 0-by-0) is no square matrix, and R2025b's mpower
                // says so rather than raising each element (open item 333, ADR 0370): [1 2 3] ^ 2 is
                // MATLAB:mpower:notScalarAndSquareMatrix. MatrixPower words the refusal.
                return MatrixPower(left, right, at);
            }
            else if (op == TokenType.Caret && !ScalarForm(op) && IsMatrix(left) && rightScalar)
            {
                // The exponent is read before the general matrix branch below, so a 1-by-1 array
                // raises a matrix to a power exactly as the number it holds does. A complex one
                // is a matrix power too, not the elementwise one it used to fall through to.
                return MatrixPower(left, right, at);
            }
            else if (op is TokenType.Star or TokenType.Slash or TokenType.Caret
                     && !ScalarForm(op)
                     && right.Type == JgsType.Array
                     && (left.Type == JgsType.Array || (op == TokenType.Slash && leftScalar)))
            {
                // A bare number is the one-by-one it would be with brackets round it on the left of
                // a division as much as on the right, which is the other half of M138's claim.
                // `2 / [1 2 3]` asks for the X with X·[1 2 3] = 2 and there is none, so MATLAB
                // refuses it where reading it elementwise quietly hands back three numbers; and
                // `2 / [1; 2]` does have one, the 1-by-2 `[0 1]`, which is not the 2-by-1 the
                // elementwise reading gave (M140).
                return MatrixOperation(op, left, right, at);
            }
        }

        // String concatenation resolves before implicit expansion, and has to (M63): a string array
        // is an array underneath, so "p" + ["1" "2"] would otherwise be expanded pair by pair, each
        // pair joined as char, and the answer reassembled as a plain array — the right text with the
        // wrong type. ConcatenateStrings does its own spreading, which is the same rule applied once.
        // A chain of + is built once on the promise that nothing above claims a pair of the operands
        // JoinsAsText lists (ADR 0156): a new claim above for one of them must take it off that list.
        if (op == TokenType.Plus && JgsBuiltins.ConcatenatesWithPlus(left, right))
        {
            return JgsBuiltins.ConcatenateStrings(left, right, at.Line, at.Column);
        }

        // A flagged operand's -0 imaginary part joins the product or quotient (open item 358, ADR 0390).
        if (Dialect.IsMatlab && TryFlaggedNegativeZeroBinary(op, left, right, out JgsValue signedZeros))
        {
            return signedZeros;
        }

        // MATLAB implicit expansion:two arrays of different shapes combine by expanding singleton
        // dimensions (a column plus a row is their outer sum; a 1x1 array behaves as a scalar).
        // The matrix operators resolved above, so everything reaching here is elementwise; nested
        // arrays keep their legacy recursion. Incompatible shapes throw inside Map with both named.
        if (left.Type == JgsType.Array && right.Type == JgsType.Array
            && !JgsMatrix.IsNested(left) && !JgsMatrix.IsNested(right)
            && !JgsBroadcast.SameShape(left, right))
        {
            return JgsBroadcast.Map(left, right, OperatorSymbol(op), at.Line, at.Column,
                (a, b) => ApplyBinary(op, a, b, at));
        }

        if (op is TokenType.Amp or TokenType.Pipe)
        {
            return ElementwiseLogical(op, left, right, at);
        }

        // A char row compared for equality is Equality's to answer in both storages (V6): against
        // numbers it compares its codes, which the packed kernel below does not know to do.
        if (op is TokenType.EqualEqual or TokenType.BangEqual
            && (left.Type == JgsType.String || right.Type == JgsType.String))
        {
            return Equality(left, right, negate: op == TokenType.BangEqual, at);
        }

        // Packed fast paths: SIMD kernels over flat buffers when an operand is packed and the
        // shapes fit; anything else falls through to the boxed code below unchanged. Ordering
        // comparisons check complex operands first so the boxed error still fires.
        if ((left.IsPacked || right.IsPacked)
            && left.Type != JgsType.Complex && right.Type != JgsType.Complex
            && !(op == TokenType.Plus
                 && (left.Type == JgsType.String || right.Type == JgsType.String
                     || JgsBuiltins.ConcatenatesWithPlus(left, right))))
        {
            if (PackedOps.MapArithmetic(op) is PackedMath.BinaryOp arithmetic
                && PackedOps.TryArithmetic(arithmetic, OperatorSymbol(op), left, right,
                                           JgsNumericClasses.RoundingFor(into), _cancelCheck,
                                           at.Line, at.Column, out JgsValue fast, reuse))
            {
                alreadyInClass = into != JgsNumericClass.Double;
                return fast;
            }

            if (PackedOps.MapComparison(op) is PackedMath.CompareOp comparison
                && PackedOps.TryCompare(comparison, OperatorSymbol(op), left, right, _cancelCheck, at.Line, at.Column, out fast))
            {
                return fast;
            }

            if (op is TokenType.EqualEqual or TokenType.BangEqual
                && PackedOps.TryEquality(left, right, op == TokenType.BangEqual, _cancelCheck, at.Line, at.Column, out fast))
            {
                return fast;
            }
        }

        // A complex side keeps its planes under + and - (the every-row plan's I11, ADR 0323).
        if (op is TokenType.Plus or TokenType.Minus
            && into == JgsNumericClass.Double
            && PackedOps.TryComplexAddSubtract(op == TokenType.Minus, left, right, _cancelCheck, out JgsValue planar))
        {
            return planar;
        }

        switch (op)
        {
            case TokenType.EqualEqual:
                return Equality(left, right, negate: false, at);
            case TokenType.BangEqual:
                return Equality(left, right, negate: true, at);
            case TokenType.Plus when left.Type == JgsType.String || right.Type == JgsType.String:
                return JgsValue.Str(left.Display() + right.Display());
            case TokenType.Plus:
                return NumericBinary(left, right, (a, b) => a + b, "+", at.Line, at.Column, static (a, b) => a + b);
            case TokenType.Minus:
                return NumericBinary(left, right, (a, b) => a - b, "-", at.Line, at.Column, static (a, b) => a - b);
            case TokenType.Star:
                return NumericBinary(left, right, (a, b) => a * b, "*", at.Line, at.Column,
                    Dialect.IsMatlab ? JgsBuiltins.MultiplyMatlab : JgsBuiltins.MultiplyC99);
            case TokenType.Slash:
                return NumericBinary(left, right, (a, b) => a / b, "/", at.Line, at.Column,
                    Dialect.IsMatlab ? JgsBuiltins.DivideMatlab : static (a, b) => a / b); // open item 341, ADR 0377
            case TokenType.Percent:
                return NumericBinary(left, right, (a, b) => a % b, "%", at.Line, at.Column);
            case TokenType.Caret:
                // The one operator with a domain (M81): a negative base and a fractional exponent
                // leave the reals, and Math.Pow answers NaN where MATLAB answers a complex number.
                return NumericBinary(left, right, PackedMath.Power, "^", at.Line, at.Column, JgsBuiltins.ComplexPower,
                    JgsBuiltins.PowerStaysReal);
            case TokenType.Less:
                return Compare(left, right, op, at, (a, b) => a < b);
            case TokenType.LessEqual:
                return Compare(left, right, op, at, (a, b) => a <= b);
            case TokenType.Greater:
                return Compare(left, right, op, at, (a, b) => a > b);
            case TokenType.GreaterEqual:
                return Compare(left, right, op, at, (a, b) => a >= b);
            default:
                throw new JgsRuntimeException(at.Line, at.Column, "Unsupported operator.");
        }
    }

    // --- Assignment expressions ---------------------------------------------------------------

    /// <summary>
    /// The value to store when binding a name, under the dialect's assignment semantics. MATLAB copies
    /// containers, so <c>b = a; b(1) = 0</c> leaves <c>a</c> alone; JGS shares the reference, which is
    /// cheaper and is what its own scripts already rely on. Applied at the three places a name is
    /// bound: assignment, a loop variable, and a function's arguments.
    /// </summary>
    public JgsValue CopyForBinding(JgsValue value)
    {
        // A .NET value type is a copy in both dialects, a reference type the same object (ADR 0174).
        if (value.Type == JgsType.External)
        {
            IJgsExternal copy = value.AsExternal.CopyForBinding();
            return ReferenceEquals(copy, value.AsExternal) ? value : JgsValue.External(copy);
        }

        if (!Dialect.CopyOnAssign
            || value.Type is not (JgsType.Array or JgsType.Cell or JgsType.Struct or JgsType.Object))
        {
            // M6/M17: a JGS binding keeps the caller's own wrapper — reference semantics, and no
            // counted holder — so the payload is exposed: the count cannot say who can still read
            // it, and the disposal walk must leave it alone (#152).
            if (!Dialect.CopyOnAssign)
            {
                value.MarkExposed();
            }

            return value; // scalars, strings and functions are immutable — nothing to copy
        }

        // An instance of a class written `classdef Name < handle` is a reference, so a second name for
        // it is the same object; an instance of an ordinary class is a value and is copied. That one
        // line is the whole of the difference, which is why the object model below knows nothing about
        // it (M68).
        if (value.Type == JgsType.Object)
        {
            if (value.IsObjectArray)
            {
                return JgsValue.Share(value); // an array of value objects is a value: a counted share, copied on the first write (open item 65)
            }

            if (value.AsObject.Class.IsHandle)
            {
                return value;
            }

            return JgsOwnership.Enabled
                ? JgsValue.Share(value)
                : JgsValue.Object(value.AsObject.Copy(this));
        }

        // A handle-class value is a reference, so binding a second name to it must not clone it:
        // two names for one containers.Map are one collection, which is the whole difference between
        // it and a dictionary (M64). This is also the rule M68's `classdef … < handle` needs, which
        // is why it is a named rule rather than a check for one class.
        if (JgsBuiltins.IsHandleClass(value))
        {
            return value;
        }

        // M2: the binding takes a counted share of the payload rather than a copy of it, and the
        // first write through either name copies (M3). `JGRAPH_COW=0` puts the eager copy back for
        // one milestone; the gates run either way, so the switch changes the cost, not the rules.
        return JgsOwnership.Enabled ? JgsValue.Share(value) : CopyContainer(value);
    }

    /// <summary>
    /// Whether this expression's value is storage it made here, held by nobody else (M2).
    /// </summary>
    /// <remarks>
    /// An entry that takes such a value adopts it instead of sharing it. Without the distinction
    /// every literal bound to a name would leave its payload counted as held by a temporary nobody
    /// can reach, and the name's first write would copy for no one.
    /// <para>
    /// A call is deliberately not on the list. A builtin may hand back a wrapper it was given, or
    /// one it had stored — <c>getappdata</c> and <c>deal</c> both do — and only V2.1's audit can
    /// say which. Until then a call's answer is shared, which costs one copy at the name's first
    /// write and never a wrong answer; today's engine copies at the binding instead, so the count
    /// of copies is unchanged.
    /// </para>
    /// </remarks>
    private static bool MintsItsValue(Expr expression) => expression is
        ArrayLiteral or MatrixLiteral or CellLiteral or RangeExpr or NumberLiteral or StringLiteral
        or BoolLiteral { Shadow: LiteralShadow.None } or ComplexLiteral or AnonymousFnExpr or FunctionHandleExpr;

    /// <summary>
    /// The value a write is aimed at, resolved through its entry rather than read out of it (M16).
    /// </summary>
    /// <remarks>
    /// A read hands back whatever wrapper an entry holds; a write has to reach the entry's own. The
    /// difference is M3: <c>t = s; s.x(1) = 5</c> shares one struct array between <c>s</c> and
    /// <c>t</c>, so resolving <c>s.x</c> for a write detaches the array, then the element
    /// dictionary, and hands back the wrapper that now belongs to <c>s</c> alone — the buffer under
    /// it still shared, so the element write detaches that too. Reading <c>s.x</c> instead would
    /// hand back the wrapper both names hold, and the write would land in both.
    /// <para>
    /// Only the shapes a write path can take are resolved here; anything else is evaluated as
    /// usual, which is what an expression that is not an entry — a call, a literal — has to be.
    /// </para>
    /// </remarks>
    private JgsValue EvaluateForWrite(Expr expr, JgsEnvironment env)
    {
        switch (expr)
        {
            case VariableExpr variable when LookUp(variable.Name, env, out JgsValue bound):
                return bound; // the entry's own wrapper: the setters detach its payload

            case MemberExpr member:
            {
                JgsValue owner = EvaluateForWrite(member.Target, env);
                string field = FieldName(member, env);

                // s.(['a';'b'])(2) = v names ab (open item 208); s.('1bad')(2) = v is refused (open item 202).
                if (owner.Type == JgsType.Struct && owner.ClassName is null && !owner.IsTime && !owner.IsCategorical)
                {
                    field = WritableFieldName(field, member);
                }

                if (owner.Type == JgsType.Struct && !owner.IsStructArray
                    && owner.WritableStruct().TryGetValue(field, out JgsValue? held))
                {
                    _writeOwners.Add(owner); // V10: a tracked store below makes the owner tracked too
                    return held;
                }

                if (owner.Type == JgsType.Object)
                {
                    RequirePassThrough(owner, field, member); // U6: the property is read, then set
                    if (owner.WritableFields().TryGetValue(field, out JgsValue? property))
                    {
                        _writeOwners.Add(owner);
                        return property;
                    }
                }

                break;
            }

            case BraceIndexExpr { Indices.Count: 1 } brace:
            {
                JgsValue owner = EvaluateForWrite(brace.Target, env);
                if (owner.Type == JgsType.Cell
                    && EvaluateIndexArgument(brace.Indices[0], owner.ArrayLength, env) is { } index
                    && index.Type == JgsType.Number)
                {
                    int slot = (int)index.AsNumber - Dialect.IndexBase;
                    JgsValue[] slots = owner.WritableCell();
                    if (slot >= 0 && slot < slots.Length)
                    {
                        _writeOwners.Add(owner);
                        return slots[slot];
                    }
                }

                break;
            }

            // s(k) on the way to a field (V6): the element is taken writable inside the array the
            // entry holds. Read instead, it is a selection over a share of the element, and
            // s(k).f(i) = v wrote into that and was lost without a word — alias or no alias.
            case CallExpr { Arguments.Count: 1 } call when IsEntryPath(call.Callee, env)
                && TryElementOfEntry(call.Callee, call.Arguments[0], env, out JgsValue? ofCall, out _):
                return ofCall!;
            case IndexExpr { Indices.Count: 1 } indexed when IsEntryPath(indexed.Target, env)
                && TryElementOfEntry(indexed.Target, indexed.Indices[0], env, out JgsValue? ofIndex, out _):
                return ofIndex!;
        }

        return Evaluate(expr, env);
    }

    /// <summary>Whether an expression is a path from a bound variable — something a write can resolve, not a call.</summary>
    private bool IsEntryPath(Expr expr, JgsEnvironment env) => expr switch
    {
        VariableExpr variable => LookUp(variable.Name, env, out _),
        MemberExpr member => IsEntryPath(member.Target, env),
        BraceIndexExpr brace => IsEntryPath(brace.Target, env),
        _ => false,
    };

    /// <summary>Evaluates one expression in <paramref name="env"/> — the entry point a callable body needs.</summary>
    public JgsValue EvaluateIn(Expr expression, JgsEnvironment env) => Evaluate(expression, env);

    private JgsValue CopyContainer(JgsValue value)
    {
        if (value.Type == JgsType.Cell)
        {
            JgsValue[] cell = value.AsCell;
            var copied = new JgsValue[cell.Length];
            for (int i = 0; i < copied.Length; i++)
            {
                copied[i] = CopyForBinding(cell[i]);
            }

            JgsValue copy = JgsValue.Cell(copied);
            copy.Reshape(value.Rows, value.Cols); // cells carry a shape too (M41)
            return copy;
        }

        if (value.Type == JgsType.Struct)
        {
            JgsStructArray source = value.AsStructArray;
            var copiedElements = new Dictionary<string, JgsValue>[source.Length];
            for (int i = 0; i < copiedElements.Length; i++)
            {
                var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
                foreach ((string name, JgsValue field) in source.Elements[i])
                {
                    fields[name] = CopyForBinding(field);
                }

                copiedElements[i] = fields;
            }

            JgsValue copiedStruct = JgsValue.StructArray(
                new JgsStructArray(copiedElements, source.EmptyFields), value.Rows, value.Cols);
            copiedStruct.SetClassName(value.ClassName); // an MException stays one when it is passed on

            // And a calendarDuration stays one (M82), for exactly the same reason: the tag is what
            // says this struct array is not a struct array, and a copy that drops it hands back the
            // storage instead of the type. It went unnoticed until a struct wore a time tag, because
            // a class name was the only tag a struct had ever carried.
            if (value.TimeTag is JgsTimeTag time)
            {
                copiedStruct.MarkTime(time);
            }

            return copiedStruct;
        }

        if (value.IsPacked)
        {
            // A fresh wrapper over a fresh buffer: the single-wrapper invariant holds, and the
            // previous-run disposal walk (which compares by reference) sees two distinct arrays.
            NumericBuffer source = value.AsBuffer;
            NumericBuffer copy = JgsPacking.Allocate(source.Length);
            source.AsSpan().CopyTo(copy.AsSpan());
            GC.KeepAlive(source);
            return KeepShape(value, JgsValue.Packed(copy, value.PackedKind));
        }

        if (value.IsPackedComplex)
        {
            JgsPackedComplex planes = value.AsPackedComplex;
            NumericBuffer re = JgsPacking.Allocate(planes.Length);
            NumericBuffer im = JgsPacking.Allocate(planes.Length);
            planes.Re.AsSpan().CopyTo(re.AsSpan());
            planes.Im.AsSpan().CopyTo(im.AsSpan());
            GC.KeepAlive(planes);
            return KeepShape(value, JgsValue.PackedComplexArray(new JgsPackedComplex(re, im, planes.PreserveComplex)));
        }

        JgsValue[] source2 = value.AsArray;
        var elements = new JgsValue[source2.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            // Nested arrays are copied too, and MATLAB copies the whole thing.
            elements[i] = source2[i].Type == JgsType.Array ? CopyContainer(source2[i]) : source2[i];
        }

        return KeepShape(value, JgsValue.Array(elements));
    }

    /// <summary>
    /// Gives a freshly built copy the shape and the numeric class of what it was copied from. Both
    /// live on the wrapper, so every path that mints a new wrapper has to carry them across or the
    /// copy silently becomes a flat row of doubles — which is exactly what a MATLAB-dialect binding
    /// does to every matrix it touches.
    /// </summary>
    private static JgsValue KeepShape(JgsValue source, JgsValue copy)
    {
        if (source.IsShaped || source.IsNd)
        {
            copy.TakeShapeOf(source);
        }

        return CarryValueTags(source, copy);
    }

    /// <summary>
    /// Gives a freshly built value the four tags that say what it <em>is</em> — its numeric class,
    /// whether it is a string array, whether it is a char matrix, and what kind of time it holds —
    /// without touching its shape.
    /// </summary>
    /// <remarks>
    /// This is the same trap M62's MException class name fell into and M63's string array fell into
    /// again: a tag that lives on the wrapper is lost by every path that mints a new one, and MATLAB's
    /// value semantics mint a new one constantly. Keeping the three together in one helper is what
    /// stops the next path from carrying two of them. Transpose is separate from
    /// <see cref="KeepShape"/> precisely because its shape is deliberately <em>not</em> the source's.
    /// </remarks>
    internal static JgsValue CarryValueTags(JgsValue source, JgsValue copy)
    {
        // A logical array emptied is an empty logical (V6): with no element left to say so, only
        // the empty's kind can, and a fresh empty has the default one.
        if (copy.Type == JgsType.Array && copy.ArrayLength == 0 && source.Type == JgsType.Array
            && !source.IsStringArray && JgsBuiltins.IsLogicalValue(source))
        {
            return JgsBuiltins.EmptyLogical(copy.Rows, copy.Cols);
        }

        copy.SetNumericClass(source.NumericClass);

        if (source.IsStringArray)
        {
            copy.MarkStringArray();
        }

        // A char matrix stays a char matrix through a transpose and through every copy (M105): A' is
        // 3-by-2 char, not 3-by-2 double. This is the fourth tag to land here for the reason the
        // remark above gives, and the first that a transpose can carry unchanged — its elements are
        // characters wherever they are moved to.
        if (source.IsCharMatrix)
        {
            copy.MarkCharMatrix();
        }

        if (source.TimeTag is JgsTimeTag time)
        {
            copy.MarkTime(time);
        }

        if (source.CategoricalTag is { } categories)
        {
            copy.MarkCategorical(categories); // a copy of a categorical is one (open item 115)
        }

        // A char value with one row is a char row, never a one-row char matrix — there is one
        // representation of a char row here and it is JgsType.String. Only a transpose can reach this
        // with a single row (A(:, 2)' is 1-by-2), and without the collapse it came back as an array no
        // text builtin would take.
        return source.IsCharMatrix ? JgsBuiltins.WrapCharMatrix(copy) : copy;
    }

    /// <summary>
    /// <see cref="CarryValueTags"/> for an array about to be given three or more dimensions: the
    /// same four tags, without the collapse of a one-row char matrix into a char row — the flat
    /// list the N-D road builds has one row only until it is reshaped.
    /// </summary>
    private static JgsValue CarryNdTags(JgsValue source, JgsValue copy)
    {
        copy.SetNumericClass(source.NumericClass);
        if (source.IsStringArray)
        {
            copy.MarkStringArray();
        }

        if (source.IsCharMatrix)
        {
            copy.MarkCharMatrix();
        }

        if (source.TimeTag is JgsTimeTag time)
        {
            copy.MarkTime(time);
        }

        if (source.CategoricalTag is { } categories)
        {
            copy.MarkCategorical(categories); // and through the shape-keeping copy (open item 115)
        }

        return copy;
    }

    /// <summary>
    /// Gives a rebuilt array the numeric class of the array it was rebuilt from, and only that.
    /// </summary>
    /// <remarks>
    /// What growth fills its new cells with is a numeric zero, and a numeric zero is a uint8 zero
    /// and an int8 zero and a single zero all at once — so the class carries, and MATLAB's grown
    /// uint8 is what comes back. It is not a character, a string or a date, so the other three tags
    /// <see cref="CarryValueTags"/> knows about deliberately do not travel this road: an array
    /// wearing a tag that says its elements are dates, over a cell holding the number nought, lies
    /// about itself in a way the forgetful version at least did not. Deletion has no new cells and
    /// no such trouble, and carries all four.
    /// </remarks>
    private static JgsValue KeepNumericClass(JgsValue source, JgsValue rebuilt)
    {
        rebuilt.SetNumericClass(source.NumericClass);
        return rebuilt;
    }

    /// <summary>Maps a compound-assignment token to the underlying binary operator.</summary>
    private static TokenType UnderlyingOp(TokenType op) => op switch
    {
        TokenType.PlusAssign => TokenType.Plus,
        TokenType.MinusAssign => TokenType.Minus,
        TokenType.StarAssign => TokenType.Star,
        TokenType.SlashAssign => TokenType.Slash,
        TokenType.PercentAssign => TokenType.Percent,
        _ => TokenType.Assign,
    };

    /// <summary>An empty pristine table, for a <see cref="JgsEnvironment.Forget"/> that reverts to nothing.</summary>
    private static readonly Dictionary<string, JgsValue> EmptyPristine = new();

    /// <summary>
    /// Evaluates an assignment's right-hand side, saying whether the answer is one this evaluation
    /// alone can reach — see <see cref="OwnsFreshResult"/>. Only the operator forms can say yes: a
    /// call, an index read or a bare name may all hand back something another name already holds,
    /// and the default answer is the copy that has always been made.
    /// </summary>
    private JgsValue EvaluateForBinding(Expr value, JgsEnvironment env, out bool owned)
    {
        switch (value)
        {
            case BinaryExpr binary:
                return EvaluateBinary(binary, env, out owned);
            case UnaryExpr unary:
                return EvaluateUnary(unary, env, out owned);
            case TransposeExpr transpose:
                return EvaluateTranspose(transpose, env, out owned);

            // A call of a plain name: adopted when the callee's answer is its own to give (V2.2,
            // M2). The call road records the answer it may adopt as it returns, and the outermost
            // call returns last, so the record is this call's — an inner call's answer, or a slot a
            // bound cell handed back when the name turned out to index rather than call, is not
            // the same object and is shared as before.
            case CallExpr { Callee: VariableExpr } call:
                _adoptableAnswer = null;
                JgsValue answer = Evaluate(call, env);
                owned = ReferenceEquals(_adoptableAnswer, answer);
                _adoptableAnswer = null;
                return answer;

            default:
                owned = MintsItsValue(value);
                return Evaluate(value, env);
        }
    }

    /// <summary>The last answer a call road returned from a callee whose answer a binding may adopt.</summary>
    private JgsValue? _adoptableAnswer;

    // --- v = v op E in place (Z2b, ADR 0173) ----------------------------------------------------

    /// <summary>
    /// <c>v = v op E</c>: the right-hand side runs exactly as <see cref="EvaluateBinary(BinaryExpr, JgsEnvironment, out bool)"/> runs it —
    /// the operands in order, the left one held while the right one may run script (M5) — and then,
    /// when <c>v</c>'s payload is the answer's shape and nobody else can see it, the kernel writes
    /// the answer over it and the binding stands; otherwise the answer is allocated and bound as
    /// <see cref="EvaluateAssign"/> binds every other answer. Every refusal is decided before the
    /// sweep, and the sweep takes no cancellation poll (<see cref="JgsReuse.InPlaceNoPollElements"/>).
    /// </summary>
    /// <remarks>
    /// What "nobody else can see it" is: the payload has one holder (M1), so no second name, cell
    /// slot, field, capture or scope shares it — the hold this road itself took is released first
    /// and the count read after; it carries no exposed mark (M6), so no JGS binding or retained
    /// store reads it uncounted; the other operand is not the same storage; the wrapper is still the
    /// binding the assignment would replace (<see cref="JgsEnvironment.WouldReplace"/>), so a
    /// right-hand side that rebound <c>v</c> sends the write to the allocating road; and no
    /// debugger hook is attached, so no paused prompt holds a view of it.
    /// </remarks>
    private JgsValue AssignUpdateToVariable(VariableExpr variable, BinaryExpr update, JgsEnvironment env)
    {
        bool targetOnLeft = update.Left is VariableExpr { } leftName && leftName.Name == variable.Name;
        JgsValue left = EvaluateOperand(update.Left, env, out bool leftFresh);
        var holds = new ScopeHolds();
        try
        {
            JgsValue heldLeft = left;
            if (IsHoldable(left) && !IsInert(update.Right, env))
            {
                heldLeft = Hold(left, ref holds);
                leftFresh &= ReferenceEquals(heldLeft, left);
            }

            JgsEnvironment scope = env.IsGlobal(variable.Name) ? _globalWorkspace : env;
            JgsValue right;
            bool rightFresh;
            if (targetOnLeft && update.Op is TokenType.Plus or TokenType.Minus
                && update.Right is BinaryExpr { Op: TokenType.Star or TokenType.DotStar } product)
            {
                // Z2d: `v = v ∓ X * Y`. The product's operands are evaluated as the product would
                // evaluate them (its left held while its right may run script); when one is a
                // scalar and the other an array of v's shape, one fused sweep writes v and the
                // product is never materialized. Otherwise the product is the operator's answer as
                // ever, and the update goes on below with it as the other operand.
                JgsValue x = EvaluateOperand(product.Left, env, out bool xFresh);
                JgsValue heldX = x;
                if (IsHoldable(x) && !IsInert(product.Right, env))
                {
                    heldX = Hold(x, ref holds);
                    xFresh &= ReferenceEquals(heldX, x);
                }

                JgsValue y = EvaluateOperand(product.Right, env, out bool yFresh);
                if (TryFusedUpdate(left, heldX, y, update.Op == TokenType.Minus, scope, variable.Name, ref holds))
                {
                    return left;
                }

                JgsReuse.Operands productReuse = JgsReuse.Candidates(xFresh, yFresh);
                right = ApplyBinary(product.Op, heldX, y, product, productReuse);
                holds.Keep(right);
                rightFresh = OwnsAnswer(right, heldX, y, productReuse);
            }
            else
            {
                right = EvaluateOperand(update.Right, env, out rightFresh);
            }

            JgsValue entry = targetOnLeft ? left : right;
            JgsValue other = targetOnLeft ? right : left;
            if (CanUpdateInPlace(entry, other, targetOnLeft, update.Op, out PackedMath.BinaryOp kernel)
                && IsMatlabWorkspace(scope) && scope.WouldReplace(variable.Name, entry))
            {
                // The hold was this road's own view of the payload; with it released, the count says
                // whether anything else still holds it (a capture, a slot, a scope further out).
                holds.Release();
                if (!entry.IsShared)
                {
                    UpdateInPlace(kernel, entry, other, targetOnLeft);
                    return entry;
                }
            }

            JgsReuse.Operands reuse = JgsReuse.Candidates(leftFresh, rightFresh);
            JgsValue answer = ApplyBinary(update.Op, heldLeft, right, update, reuse);
            holds.Keep(answer);
            JgsValue stored = OwnsAnswer(answer, heldLeft, right, reuse) ? answer : CopyForBinding(answer);
            if (!scope.TryAssign(variable.Name, stored))
            {
                if (Dialect.RequireLet)
                {
                    throw NotDefined(variable.Name, update);
                }

                scope.Declare(variable.Name, stored);
            }

            return stored;
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary>
    /// Z2d: <c>v ∓ X * Y</c> in one sweep over <c>v</c>'s own buffer, under Z2b's conditions on
    /// <c>v</c> and on the array operand, with the scalar operand a plain double. False, and nothing
    /// written, otherwise — the caller then computes the product as the operator does.
    /// </summary>
    private bool TryFusedUpdate(JgsValue entry, JgsValue x, JgsValue y, bool subtract,
                                JgsEnvironment scope, string name, ref ScopeHolds holds)
    {
        JgsValue array;
        double scalar;
        if (IsPlainDoubleScalar(y) && x.Type == JgsType.Array)
        {
            (array, scalar) = (x, y.AsNumber);
        }
        else if (IsPlainDoubleScalar(x) && y.Type == JgsType.Array)
        {
            (array, scalar) = (y, x.AsNumber);
        }
        else
        {
            return false;
        }

        if (!IsPlainDoubleArray(entry) || entry.IsExposed || !IsPlainDoubleArray(array)
            || array.SharesStorageWith(entry) || !JgsBroadcast.SameShape(entry, array))
        {
            return false;
        }

        int length = entry.ArrayLength;
        if (length < JgsReuse.MinElements || length > JgsReuse.InPlaceNoPollElements
            || !IsMatlabWorkspace(scope) || !scope.WouldReplace(name, entry))
        {
            return false;
        }

        // Every operand is a plain array or number now, so nothing between here and the end of the
        // statement can run script: the holds have done their work and the count may be read.
        holds.Release();
        if (entry.IsShared)
        {
            return false;
        }

        NumericBuffer dest = entry.WritableBuffer();
        PackedMath.ScaleAccumulate(dest, array.AsBuffer, scalar, subtract, dest, null, JgsReuse.InPlaceThreadElements);
        return true;
    }

    /// <summary>A number with no numeric class but double: an <c>int32(1)</c> scalar takes the classed road.</summary>
    private static bool IsPlainDoubleScalar(JgsValue value) =>
        value.Type == JgsType.Number && value.NumericClass == JgsNumericClass.Double;

    /// <summary>
    /// Z2b's refusals on the storage, every one decided before anything is written; whether the
    /// wrapper is still the binding the assignment replaces is the caller's (the walk asks
    /// <see cref="JgsEnvironment.WouldReplace"/>; a compiled loop's slot register is the binding).
    /// </summary>
    private static bool CanUpdateInPlace(JgsValue entry, JgsValue other, bool targetOnLeft, TokenType op,
                                         out PackedMath.BinaryOp kernel)
    {
        kernel = default;
        if (!IsPlainDoubleArray(entry) || entry.IsExposed)
        {
            return false; // the holder count is the caller's to read, after any hold of its own is released
        }

        int length = entry.ArrayLength;
        if (length < JgsReuse.MinElements || length > JgsReuse.InPlaceNoPollElements)
        {
            return false;
        }

        bool scalar = IsPlainDoubleScalar(other);
        if (!scalar && !(IsPlainDoubleArray(other) && !other.SharesStorageWith(entry) && JgsBroadcast.SameShape(entry, other)))
        {
            return false; // a classed scalar (int32(1)) or logical takes the classed road
        }

        switch (op)
        {
            case TokenType.Plus:
                kernel = PackedMath.BinaryOp.Add;
                break;
            case TokenType.Minus:
                kernel = PackedMath.BinaryOp.Subtract;
                break;
            case TokenType.DotStar:
            case TokenType.Star when scalar:
                kernel = PackedMath.BinaryOp.Multiply;
                break;
            case TokenType.DotSlash:
            case TokenType.Slash when scalar && targetOnLeft: // v / s; s / v is a matrix division
                kernel = PackedMath.BinaryOp.Divide;
                break;
            default:
                return false;
        }

        return true;
    }

    /// <summary>
    /// Z2b: whether no JGS code can hold an entry of <paramref name="scope"/> uncounted. A JGS
    /// binding keeps the wrapper itself (M17), a JGS list or field stores it, and a `run` from JGS
    /// writes a `.m` script's variables into the JGS caller's workspace — none of which the holder
    /// count sees. Every workspace of a MATLAB session is clean (a `.jgs` file run from MATLAB is
    /// parsed as MATLAB, ADR 0172), and so is a MATLAB function's own frame whoever called it: its
    /// locals are made by MATLAB code, its parameters are counted shares, and what it hands to JGS
    /// goes through a binding road that marks the payload exposed.
    /// </summary>
    private bool IsMatlabWorkspace(JgsEnvironment scope)
    {
        if (SessionDialect.IsMatlab)
        {
            return true;
        }

        for (JgsEnvironment? frame = scope; frame is not null; frame = frame.Parent)
        {
            if (frame.Function is { } function)
            {
                return function.Dialect.IsMatlab;
            }

            if (frame.IsCallBoundary)
            {
                return false;
            }
        }

        return false; // the base workspace of a JGS session, or the global one
    }

    /// <summary>A packed real double array with no tag of any kind and no growth slack.</summary>
    private static bool IsPlainDoubleArray(JgsValue value) =>
        value.Type == JgsType.Array && value.IsPacked && value.PackedKind == JgsPackedKind.Number
        && value.NumericClass == JgsNumericClass.Double && value.TimeTag is null
        && !value.IsStringArray && !value.IsCharMatrix && !value.HasGrowthCapacity;

    /// <summary>The sweep itself, into <paramref name="entry"/>'s own buffer, no poll, threaded from <see cref="JgsReuse.InPlaceThreadElements"/>.</summary>
    private static void UpdateInPlace(PackedMath.BinaryOp kernel, JgsValue entry, JgsValue other, bool targetOnLeft)
    {
        NumericBuffer dest = entry.WritableBuffer(); // M7's road; one holder, so this is the payload itself
        int threads = JgsReuse.InPlaceThreadElements;
        if (other.Type == JgsType.Number)
        {
            if (targetOnLeft)
            {
                PackedMath.BinaryScalarRight(kernel, dest, other.AsNumber, dest, PackedMath.Rounding.None, null, threads);
            }
            else
            {
                PackedMath.BinaryScalarLeft(kernel, other.AsNumber, dest, dest, PackedMath.Rounding.None, null, threads);
            }

            return;
        }

        NumericBuffer operand = other.AsBuffer;
        if (targetOnLeft)
        {
            PackedMath.Binary(kernel, dest, operand, dest, PackedMath.Rounding.None, null, threads);
        }
        else
        {
            PackedMath.Binary(kernel, operand, dest, dest, PackedMath.Rounding.None, null, threads);
        }
    }

    private JgsValue EvaluateAssignCore(AssignExpr assign, JgsEnvironment env) // EvaluateAssign: Interpreter.Deletions.cs (ADR 0402)
    {
        // M16: the target's shape decides the order of the write's parts. A paren index directly on
        // a variable runs its right-hand side first; every other shape runs its subscripts and
        // dynamic names first (#151). Only a part that can run script code can tell the orders
        // apart, so the parts are pre-evaluated — once, M15 — only when one of them is not inert;
        // the roads then resolve the target after every part has run (Interpreter.Writes.cs).
        Expr target = assign.Target;
        if (Dialect.IsMatlab && target is not VariableExpr)
        {
            RefuseEndOnNothing(target, env); // x(end+1) = v with no x (open item 356, ADR 0392)
        }

        bool parenOnVariable = IsParenOnVariable(target);
        if (target is not VariableExpr && !parenOnVariable
            && !(IsInert(assign.Value, env) && TargetIsInert(target, env)))
        {
            target = PrepareTarget(target, env);
        }

        // s.(f)(3) = 1 creates the field as s.a(3) = 1 does (open item 347, ADR 0384).
        if (Dialect.IsMatlab && target is not VariableExpr && !parenOnVariable)
        {
            target = WithInertNamesResolved(target, env);
        }

        // Z2b (ADR 0173): a plain `v = v op E` or `v = E op v` may write into v's own payload.
        if (assign.Op == TokenType.Assign && target is VariableExpr updated && assign.Value is BinaryExpr update
            && JgsReuse.Enabled && Dialect.CopyOnAssign && _hook is null && JgsReuse.IsUpdateShape(update, updated.Name))
        {
            return AssignUpdateToVariable(updated, update, env);
        }

        // A plain assignment may take an operator's freshly minted buffer rather than copy it; every
        // other right-hand side, and every compound assignment, goes through Evaluate as before.
        JgsValue rhs;
        bool owned;
        if (assign.Op == TokenType.Assign)
        {
            rhs = EvaluateForBinding(assign.Value, env, out owned);
        }
        else
        {
            rhs = Evaluate(assign.Value, env);
            owned = false;
        }

        if (parenOnVariable && !TargetIsInert(target, env))
        {
            target = PrepareTarget(target, env); // after the right-hand side, before the target is read
        }

        // obj.Item(0) = v on a .NET object writes into a method's answer (ADR 0175).
        if (AnyNet && target is CallExpr { Callee: MemberExpr netMember })
        {
            RefuseNetTemporary(netMember, env);
        }

        // x{:} = v with no x, s(2).a{2} = v without a (open item 356, ADR 0392).
        if (Dialect.IsMatlab && assign.Op == TokenType.Assign && target is not VariableExpr)
        {
            target = BraceOnNothing(target, env);
            RefuseDeletionOfNothing(target, assign, env); // s(2).a(3) = [] with no s, before the element road
        }

        // V6: a path through a computed level — a table's variable or its Properties — is get,
        // modify, set, and the rebuilt holder is stored back where it was read (Interpreter.Composite.cs).
        if (target is not VariableExpr
            && TryWriteThroughComputedLevel(target, assign, rhs, owned, env, out JgsValue through))
        {
            return through;
        }

        if (target is VariableExpr variable)
        {
            // A name this workspace declared 'global' is written where every scope that declared it
            // can see it.
            JgsEnvironment scope = env.IsGlobal(variable.Name) ? _globalWorkspace : env;
            JgsValue stored = rhs;
            if (assign.Op != TokenType.Assign)
            {
                if (!scope.TryGet(variable.Name, out JgsValue current))
                {
                    throw NotDefined(variable.Name, assign);
                }

                stored = ApplyBinary(UnderlyingOp(assign.Op), current, rhs, assign);
            }
            else
            {
                stored = owned ? stored : CopyForBinding(stored);
            }

            if (!Dialect.CopyOnAssign && stored.ScopePayload is not null)
            {
                stored.MarkExposed(); // M6: every JGS binding, an owned answer's included
            }

            if (!scope.TryAssign(variable.Name, stored))
            {
                // A first plain assignment declares the variable where 'let' is optional; where it is
                // required, not having one is the typo the requirement exists to catch.
                if (Dialect.RequireLet || assign.Op != TokenType.Assign)
                {
                    throw NotDefined(variable.Name, assign);
                }

                scope.Declare(variable.Name, stored);
            }

            return stored;
        }

        if (target is MemberExpr member)
        {
            if (Dialect.IsMatlab)
            {
                member = MemberOnNothing(member, env); // x(:).a = v with no x (open item 356, ADR 0392)
            }

            if (assign.Op != TokenType.Assign)
            {
                JgsValue current = EvaluateMember(member, env);
                return AssignToMember(member, ApplyBinary(UnderlyingOp(assign.Op), current, rhs, assign), env);
            }

            return AssignToMember(member, owned ? rhs : CopyForBinding(rhs), env);
        }

        if (target is BraceIndexExpr brace)
        {
            RefuseFieldIndexWrite(brace.Target, env); // s.a{3} = v on a number or a struct array (open item 347, ADR 0384)
            if (assign.Op != TokenType.Assign)
            {
                JgsValue current = EvaluateBraceIndex(brace, env);
                return AssignToBraceIndex(brace, ApplyBinary(UnderlyingOp(assign.Op), current, rhs, assign), env);
            }

            return AssignToBraceIndex(brace, owned ? rhs : CopyForBinding(rhs), env);
        }

        // An index write in either spelling: x(k) = v, x[0:n] = 0, x(mask) = v, x[:] = v. The parser
        // guarantees the only remaining target shapes are these two.
        (Expr container, IReadOnlyList<Expr> subscripts) = target switch
        {
            CallExpr paren => (paren.Callee, paren.Arguments),
            _ => (((IndexExpr)target).Target, ((IndexExpr)target).Indices),
        };

        // B(idx{:}) = 0 spreads the list into the subscripts; m(s.f) = 5 over an empty struct array
        // leaves none, which R2025b refuses (open item 98, measured).
        if (Dialect.IsMatlab && subscripts.Count > 0
            && SpreadSubscripts(subscripts, env) is var spread && !ReferenceEquals(spread, subscripts))
        {
            if (spread.Count == 0)
            {
                throw new JgsRuntimeException(assign.Line, assign.Column, "MATLAB:atLeastOneIndexIsRequired", "At least one index is required.");
            }

            subscripts = spread;
        }

        // 'end' reads the container before the write creates anything (M16 step 2): a cleared global
        // refuses here, a name never bound counts as empty, and a dot or brace on a value that has
        // neither is refused as the read it is, where the write itself would have created the field.
        if (AnyMentionsEnd(subscripts))
        {
            RefuseEndOfUnboundField(container, env); // s.a(end+1) = v with no s (open item 347, ADR 0384)
            TryReadContainer(container, env, out _);
        }

        RefuseFieldIndexWrite(container, env); // s.a(3) = v on a number or a struct array (open item 347, ADR 0384)
        if (Dialect.IsMatlab && assign.Op == TokenType.Assign && WriteIntoNothing(container, subscripts, assign, rhs, env) is { } intoNothing)
        {
            return intoNothing; // x(:) = v, x(3) = [] with no x (open item 356, ADR 0392)
        }

        // MATLAB conjures the variable an index write names: x(5) = 1 with no x makes [0 0 0 0 1],
        // the same grow-and-zero-fill an existing array gets. The write starts from [] and the growth
        // below does the rest; a write that then fails takes the conjured variable with it, so a bad
        // subscript does not leave an empty x behind. Where a first assignment must say 'let', it
        // still must — the typo net a bare plain assignment respects is not defeated by adding a
        // subscript — and a compound op reads before it writes, so x(5) += 1 on no x stays an error.
        // The conjuring happens here, after the right-hand side and the subscripts have run (M16):
        // a global one of them cleared is created afresh (#158), and a right-hand side that reads
        // the name it is written into still finds nothing there, as it should.
        RefuseStructIntoData(container, assign.Op, rhs, assign, env); // x = []; x(2) = s (open item 320)
        JgsEnvironment? conjuredScope = null;
        string? conjuredName = null;
        if (assign.Op == TokenType.Assign && !Dialect.RequireLet)
        {
            if (container is VariableExpr fresh && !LookUp(fresh.Name, env, out _))
            {
                conjuredScope = ScopeOf(fresh.Name, env);
                conjuredName = fresh.Name;

                // What is conjured is an empty of the kind being written: x(1) = "a" with no x is a
                // string array and c(1) = {5} a cell (measured), where x = []; x(1) = "a" is a double
                // holding NaN. The empty here is the difference between those two scripts.
                // In MATLAB code it is of the right-hand side's class (open item 347, ADR 0384).
                conjuredScope.Declare(conjuredName, ConjuredEmptyOf(rhs));
            }
            else if (container is MemberExpr { Field: not null } field && IsAbsentField(field, env))
            {
                // s.f(3) = 9 with no f: the field is created empty, and the struct on the way to it.
                AssignToMember(field, ConjuredEmptyOf(rhs), env);
            }
            else if (container is BraceIndexExpr slot && IsAbsentSlot(slot, env))
            {
                // c{3}(2) = 9 with two cells (or c = []): the cell grows to hold the slot, empty.
                AssignToBraceIndex(slot, EmptyOfKind(rhs), env);
            }
        }

        try
        {
            return IndexWrite(container, subscripts, assign.Op, rhs, assign, env);
        }
        catch when (conjuredScope is not null)
        {
            conjuredScope.Forget(conjuredName!, EmptyPristine);
            throw;
        }
    }

    /// <summary>
    /// The index-write roads by subscript count, under one scope for M10's shares: a right-hand
    /// side or subscript that is the target's own payload is held for the write's duration and
    /// given back here, however the write ends.
    /// </summary>
    private JgsValue IndexWrite(
        Expr container, IReadOnlyList<Expr> subscripts, TokenType op, JgsValue rhs, Node at, JgsEnvironment env)
    {
        // arr(i) = v on a .NET array writes the element in the array every name for it sees (ADR 0177).
        if (at is not BraceIndexExpr && container is VariableExpr named && LookUp(named.Name, env, out JgsValue bound)
            && bound.AsExternalOrNull() is NetObject { Target: Array array } netArray)
        {
            if (op != TokenType.Assign)
            {
                throw new JgsRuntimeException(at.Line, at.Column, "A .NET array element is written with '=' only.");
            }

            Net.NetArrays.Write(netArray, array, NetSubscripts(subscripts, at, env), Dialect.IndexBase, rhs, at.Line, at.Column);
            return rhs;
        }

        // a(i) = b on a midimsg array, a growth or a deletion included (device classes plan, stage D10b).
        if (IsExternalArrayWrite(container, rhs, at, env, out VariableExpr? arrayName, out JgsValue arrayBound))
        {
            return ExternalArrayWrite(arrayName!, arrayBound, subscripts, op, rhs, at, env);
        }

        var holds = new ScopeHolds();
        try
        {
            // b(r, c) = s on an array of objects takes the object road, which knows a grid (open item 116).
            // So does t(r, c, p) = s, past two subscripts (open item 121).
            JgsValue written = subscripts.Count >= 2 && op == TokenType.Assign && Dialect.IsMatlab
                && (WritesObjects(container, rhs, env) || (subscripts.Count == 2 && WritesCategorical(container, rhs, env)))
                ? AssignThroughIndex(container, subscripts, op, rhs, at, env, ref holds)
                : subscripts.Count switch
                {
                    2 => AssignTwoSubscripts(container, subscripts, op, rhs, at, env, ref holds),
                    > 2 => AssignNSubscripts(container, subscripts, op, rhs, at, env, ref holds),
                    _ => AssignThroughIndex(container, subscripts, op, rhs, at, env, ref holds),
                };

            // A datetime's default display follows what it holds (V6, #129): read back through the
            // same entry the road wrote, which is the grown wrapper when the write grew it.
            if (Dialect.IsMatlab && op == TokenType.Assign
                && (rhs.IsTime || rhs.Type is JgsType.String or JgsType.Cell || rhs.IsStringArray)
                && !IsDeletion(written) && EvaluateForWrite(container, env) is { IsDatetime: true } time)
            {
                RefreshDatetimeFormat(time, written);
            }

            return written;
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary>
    /// The rows and columns a two-subscript write selects. On the shapeless 0-by-0 a ':' has nothing
    /// to mean "every one of", and MATLAB takes its extent from the right side (M96b): both colons
    /// take the right side's own rows and columns, and a lone one takes as many as the right side
    /// has over the other subscript's count — A(:, 1) = 1:5 and A(:, [1 2]) = ones(1, 3, 2) are
    /// 5-by-1 and 3-by-2 in R2025b. Where that does not divide, the colon takes the right side's
    /// extent in its own place, which is the refusal it then meets.
    /// </summary>
    private (int[] Rows, int[] Cols) ShapelessPicks(
        bool shapeless, JgsValue? rowIndex, JgsValue? colIndex, int rows, int cols,
        int rhsRows, int rhsCols, int rhsCount, Node at)
    {
        if (!shapeless || (rowIndex is not null && colIndex is not null))
        {
            return (WritePicks(rowIndex, rows, at, 1), WritePicks(colIndex, cols, at, 2));
        }

        if (rowIndex is null && colIndex is null)
        {
            return (AllPicks(rhsRows), AllPicks(rhsCols));
        }

        if (rowIndex is null)
        {
            int[] colPicks = WritePicks(colIndex, cols, at, 2);
            return (AllPicks(LoneColonLength(rhsCount, colPicks.Length) ?? rhsRows), colPicks);
        }

        int[] rowPicks = WritePicks(rowIndex, rows, at, 1);
        return (rowPicks, AllPicks(LoneColonLength(rhsCount, rowPicks.Length) ?? rhsCols));
    }

    /// <summary>
    /// How many a lone ':' on an empty target selects: the right side's count over what the other
    /// subscripts select, when that divides; null when it does not.
    /// </summary>
    private static int? LoneColonLength(long rhsCount, long others) =>
        others > 0 && rhsCount % others == 0 ? (int)(rhsCount / others) : null;

    /// <summary>
    /// <c>A(i, j) = v</c>: a scalar right-hand side fills the selection, an array must match its
    /// shape. Writing past an edge grows the matrix and zero-fills, and <c>A(i, :) = []</c> deletes —
    /// both of which reallocate, so they need a plain variable to rebind.
    /// </summary>
    private JgsValue AssignTwoSubscripts(
        Expr target, IReadOnlyList<Expr> subscripts, TokenType op, JgsValue rhs, Node at, JgsEnvironment env,
        ref ScopeHolds holds)
    {
        JgsValue callee = EvaluateForWrite(target, env);
        if (Dialect.IsMatlab && callee.Type == JgsType.String)
        {
            return AssignIntoCharRow(target, callee, subscripts, op, rhs, at, env);
        }

        if (callee.Type == JgsType.Cell)
        {
            return AssignIntoCellParen(target, callee, subscripts, op, rhs, at, env, ref holds);
        }

        // b(r, c) = s, b(:, 1) = t and b(r, :) = [] on a struct array, and on the [] one starts
        // from: the numeric road over a stand-in of the positions (open item 286, ADR 0354).
        if (IsStructGridWrite(callee, rhs, op))
        {
            return AssignStructByStandIn(target, callee, subscripts, rhs, at, env);
        }

        // b(r, c) = s on a struct array, and on the [] one starts from (V6).
        if (op == TokenType.Assign && rhs.Type == JgsType.Struct && rhs.ClassName is null && !rhs.IsStructArray
            && ((callee.Type == JgsType.Struct && callee.ClassName is null)
                || (callee.Type == JgsType.Array && callee.ArrayLength == 0 && !callee.IsStringArray && !callee.IsTime)))
        {
            return AssignIntoStructGrid(target, callee, subscripts, rhs, at, env);
        }

        // V6 (#162): a scalar is the one-by-one array it reads as, so q = 1; q(3) = 5 grows it.
        if (callee.Type is JgsType.Number or JgsType.Bool or JgsType.Complex)
        {
            if (target is not VariableExpr)
            {
                return AssignIntoScalarEntry(target, callee, subscripts, op, rhs, at, env);
            }

            callee = Stored(target, OneElementArray(callee), at, env);
        }

        if (callee.Type == JgsType.Sparse)
        {
            return AssignIntoSparse(target, callee, subscripts, op, rhs, at, env);
        }

        // A sparse right-hand side written into anything else goes in as the values it stands for.
        if (rhs.Type == JgsType.Sparse)
        {
            rhs = JgsBuiltins.SparseDense(rhs); // complex, logical or single (open item 331)
        }

        if (callee.Type != JgsType.Array)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Cannot assign by index into a {callee.TypeName}; only arrays support element assignment.");
        }

        if (op == TokenType.Assign)
        {
            rhs = EmptyCharAsEmpty(callee, rhs); // x(2, :) = Q with Q = '' writes the 0-by-0 (open item 366, ADR 0402)
            rhs = ReconcileWrittenValue(callee, rhs, at);
        }

        int rows = JgsMatrix.RowCount(callee);
        int cols = JgsMatrix.ColCount(callee);
        int[] extents = [rows, cols];
        JgsValue? rowIndex = EvaluateIndexArgument(subscripts[0], extents, 0, env);
        JgsValue? colIndex = EvaluateIndexArgument(subscripts[1], extents, 1, env);
        HoldOverlap(callee, ref rhs, rowIndex, colIndex, ref holds); // M10, before anything is rebuilt

        if (op == TokenType.Assign && IsDeletion(rhs))
        {
            return DeleteSlice(target, callee, rowIndex, colIndex, rows, cols, at, env);
        }

        RefuseEmptyIntoShapelessGrid(callee, rhs, op, rowIndex, colIndex, at); // x = []; x(2, :) = zeros(0, 0) (ADR 0402)

        // A(:, j) = v on the shapeless 0-by-0 empty (M96b). ':' normally means "every one there is",
        // and there are none — but MATLAB grows here rather than writing nothing, taking the extent
        // from the right-hand side: out = []; out(:, 1) = [1; 2] is a 2-by-1. Only 0-by-0 does this.
        // zeros(0, 3) has a shape already, and A(:, 1) = 5 on it writes into no rows and stays 0-by-3.
        // A lone ':' takes as many as the right side has over the other subscript's count, not the
        // right side's extent in the same place: out = []; out(:, 1) = 1:5 is a 5-by-1, as R2025b
        // makes it, where reading the row count of 1:5 refused it.
        bool shapeless = rows == 0 && cols == 0;
        bool rhsArray = rhs.Type == JgsType.Array;
        (int Rows, int Cols)? spread = Dialect.IsMatlab && shapeless ? ShapelessColonExtents(rhs) : null; // ADR 0354
        (int[] rowPicks, int[] colPicks) = ShapelessPicks(
            shapeless, rowIndex, colIndex, rows, cols,
            spread?.Rows ?? (rhsArray ? JgsMatrix.RowCount(rhs) : 1), spread?.Cols ?? (rhsArray ? JgsMatrix.ColCount(rhs) : 1),
            rhsArray ? rhs.ArrayLength : 1, at);

        // M14: the count is held against the selection before the target grows, so a refused
        // write leaves the target as it was. In the MATLAB dialect the right side fits the block
        // by its extents, not its count (open item 285, ADR 0354), and a one-element array fills.
        if (Dialect.IsMatlab && rhsArray && rhs.ArrayLength == 1)
        {
            rhs = rhs.ElementAt(0);
        }

        bool scalarRhs = rhs.Type is not JgsType.Array;
        if (!scalarRhs)
        {
            int wanted = rowPicks.Length * colPicks.Length;
            if (Dialect.IsMatlab)
            {
                RefuseMisfit([rowPicks.Length, colPicks.Length], WrittenDims(rhs), shapeless, at);
            }
            else if (rhs.ArrayLength != wanted)
            {
                throw AssignShapeMismatch(rhs, rowPicks.Length, colPicks.Length, at);
            }
        }

        int neededRows = Math.Max(rows, Highest(rowPicks) + 1);
        int neededCols = Math.Max(cols, Highest(colPicks) + 1);
        if (neededRows > rows || neededCols > cols)
        {
            callee = Grow(target, callee, rows, cols, neededRows, neededCols, at, env);
            rows = neededRows;
        }

        // A nested matrix stores one array per row rather than one column-major run, so the flat slot
        // below would index the list of rows instead of the elements. The read path has always gone
        // through JgsMatrix.At, which knows both forms; the write path did not, and walked off the end
        // of the row list for any selection reaching past the row count — `A(1:2, 1:2) = 5` on a JGS
        // 4×4 crashed the interpreter outright rather than raising a script error.
        bool nested = JgsMatrix.IsNested(callee);

        for (int c = 0; c < colPicks.Length; c++)
        {
            for (int r = 0; r < rowPicks.Length; r++)
            {
                JgsValue source = scalarRhs ? rhs : rhs.ElementAt((c * rowPicks.Length) + r);
                if (nested)
                {
                    JgsValue row = callee.ElementAt(rowPicks[r]);
                    JgsValue nestedStored = op == TokenType.Assign
                        ? source
                        : ApplyBinary(UnderlyingOp(op), row.ElementAt(colPicks[c]), source, at);
                    WriteElement(row, colPicks[c], nestedStored);
                    continue;
                }

                int slot = rowPicks[r] + (colPicks[c] * rows);
                JgsValue stored = op == TokenType.Assign
                    ? source
                    : ApplyBinary(UnderlyingOp(op), callee.ElementAt(slot), source, at);
                WriteElement(callee, slot, stored);
            }
        }

        return rhs;
    }

    private static int Highest(int[] picks)
    {
        int highest = -1;
        foreach (int pick in picks)
        {
            highest = Math.Max(highest, pick);
        }

        return highest;
    }

    /// <summary>
    /// Subscript positions for a write. Unlike a read, an index past the end is not an error — it is
    /// how a matrix grows — so only the lower bound is checked here. A mask names the positions of
    /// its true entries and may be any length (M14, #62): the extent the write needs is the highest
    /// of them, so a mask longer than the array grows it and a shorter one writes what it names.
    /// <paramref name="position"/> is the subscript's 1-based position for the refusal's wording,
    /// or 0 for a linear subscript.
    /// </summary>
    private int[] WritePicks(JgsValue? index, int extent, Node at, int position = 0)
    {
        if (index is null)
        {
            return AllPicks(extent);
        }

        if (index.Type != JgsType.Array)
        {
            return [WriteIndex(index, at, position)];
        }

        if (IsLogicalIndex(index))
        {
            return MaskPicks(index);
        }

        int count = index.ArrayLength;
        var picks = new int[count];
        for (int i = 0; i < count; i++)
        {
            picks[i] = WriteIndex(index.ElementAt(i), at, position);
        }

        return picks;
    }

    private int WriteIndex(JgsValue position, Node at, int slotPosition = 0)
    {
        if (position.Type is not (JgsType.Number or JgsType.Bool))
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"An index must be a number, but got a {position.TypeName}.");
        }

        double raw = position.AsNumber;
        if (raw != Math.Floor(raw) || double.IsNaN(raw))
        {
            // A fractional subscript is the same refusal as one below one in MATLAB (open item 79).
            throw Dialect.IsMatlab
                ? BadWriteIndex(0, slotPosition, at)
                : new JgsRuntimeException(at.Line, at.Column, $"An index must be a whole number, not {raw}.");
        }

        int slot = (int)raw - Dialect.IndexBase;
        if (slot < 0)
        {
            throw BadWriteIndex((int)raw, slotPosition, at);
        }

        return slot;
    }

    /// <summary>
    /// Reallocates a matrix to a larger shape, zero-filling the new cells, and stores it back
    /// through the target's entry (<see cref="StoreBack"/>): a variable is rebound, a field or a
    /// cell element is written.
    /// </summary>
    private JgsValue Grow(
        Expr target, JgsValue current, int rows, int cols, int newRows, int newCols, Node at, JgsEnvironment env)
    {
        // MATLAB's copy-on-assign makes the bound wrapper uniquely owned, so a packed matrix can
        // grow in place with amortized capacity — the difference between seconds and hours for a
        // loop that grows one row and column per step. JGS shares wrappers between names, where
        // the rebuild-and-rebind below is the observable behavior scripts rely on.
        // A datetime grows with NaT, which the in-place road's zero fill is not (V6, #123).
        if (Dialect.CopyOnAssign && !current.IsDatetime && current.TryGrowInPlace(newRows, newCols))
        {
            return target is VariableExpr ? current : Stored(target, current, at, env);
        }

        var elements = new JgsValue[newRows * newCols];
        Array.Fill(elements, GrowthFill(current));
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                elements[r + (c * newRows)] = JgsMatrix.At(current, r, c);
            }
        }

        JgsValue grown = KeepTextKind(current, KeepNumericClass(current, JgsMatrix.FromElements(elements, newRows, newCols)));
        return Stored(target, grown, at, env);
    }

    /// <summary>
    /// <c>A(i, :) = []</c> and <c>A(:, j) = []</c>: MATLAB deletes whole rows or columns, and refuses
    /// anything else, because removing a lone element from a rectangle has no answer.
    /// </summary>
    private JgsValue DeleteSlice(
        Expr target, JgsValue current, JgsValue? rowIndex, JgsValue? colIndex, int rows, int cols, Node at, JgsEnvironment env)
    {
        bool deletingRows = colIndex is null;

        // x(:, :) = [] takes every row and keeps the columns: 1-by-3 is 0-by-3 (open item 366, ADR 0402: probe p10b1 *_e_cc).
        if (Dialect.IsMatlab && rowIndex is null && colIndex is null)
        {
            JgsValue rowless = CarryValueTags(current, JgsMatrix.BuildValues(0, cols, static (_, _) => JgsValue.Number(0)));
            StoreBack(target, rowless, at, env);
            return rowless;
        }

        if (deletingRows == (rowIndex is null))
        {
            throw Dialect.IsMatlab && rowIndex is not null
                ? NullAssignmentOneNonColon(at) // R2025b's words (ADR 0354)
                : new JgsRuntimeException(at.Line, at.Column,
                    "Deleting from a matrix takes a whole row or column: A(i, :) = [] or A(:, j) = [].");
        }

        RefuseNonPositive(deletingRows ? rowIndex! : colIndex!, deletingRows ? 1 : 2, at); // M14
        RefuseDeletionPastEnd(deletingRows ? rowIndex! : colIndex!, deletingRows ? rows : cols, at);
        int[] removed = deletingRows
            ? ComputePicks(AsIndexArray(rowIndex!), rows, "row", at.Line, at.Column)
            : ComputePicks(AsIndexArray(colIndex!), cols, "column", at.Line, at.Column);
        var drop = new HashSet<int>(removed);

        int[] keptRows = deletingRows ? Remaining(rows, drop) : AllPicks(rows);
        int[] keptCols = deletingRows ? AllPicks(cols) : Remaining(cols, drop);

        JgsValue trimmed = CarryValueTags(current, JgsMatrix.BuildValues(keptRows.Length, keptCols.Length,
            (r, c) => JgsMatrix.At(current, keptRows[r], keptCols[c])));
        StoreBack(target, trimmed, at, env);
        return trimmed;
    }

    /// <summary>
    /// Whether <c>A(k) = v</c> past the end may grow the array rather than refuse.
    /// </summary>
    /// <remarks>
    /// MATLAB refuses only where the answer would be ambiguous: a matrix with more than one row and
    /// more than one column has no obvious direction to grow in, and says so. Everything else grows
    /// — a row, a column, and every empty, including the shapeless 0-by-0 that <c>[]</c> is. That
    /// last one is why <c>out = []; out(3) = 7</c> works, which is how a great many MATLAB scripts
    /// fill a result they did not size in advance (M96b).
    ///
    /// The pre-shape nested form is refused whatever its size: it stores one array per row, so
    /// <see cref="GrowVector"/>'s element-by-element copy would read rows where it means elements.
    /// </remarks>
    private static bool GrowsByLinearIndex(JgsValue value) =>
        !JgsMatrix.IsNested(value)
        && (JgsMatrix.RowCount(value) <= 1 || JgsMatrix.ColCount(value) <= 1);

    /// <summary>
    /// Extends a vector to <paramref name="needed"/> elements, zero-filling, and rebinds the name —
    /// the <c>x(end + 1) = v</c> idiom. The vector keeps whichever orientation it already had.
    /// </summary>
    /// <remarks>
    /// And whichever class it already wore. A rebuild mints a fresh wrapper, the class lives on the
    /// wrapper, and only the packed in-place growth above keeps the one it was handed — so
    /// <c>uint8([10 20 30])</c> grown past its end came back a plain double array wherever the
    /// in-place path could not be taken, which is the whole of the boxed road and every N-D array on
    /// either.
    /// </remarks>
    private JgsValue GrowVector(Expr target, JgsValue current, int needed, Node at, JgsEnvironment env)
    {
        // Cols == 1 && Rows != 1 rather than Rows > 1: an empty column, zeros(0, 1), is a column
        // and grows downwards, where a 1-by-1 is not one and grows across (M96b).
        bool growsAsColumn = current.Cols == 1 && current.Rows != 1;
        if (Dialect.CopyOnAssign && !current.IsDatetime // NaT, not the in-place road's zero (V6, #123)
            && current.TryGrowInPlace(growsAsColumn ? needed : 1, growsAsColumn ? 1 : needed))
        {
            return target is VariableExpr ? current : Stored(target, current, at, env);
        }

        var elements = new JgsValue[needed];
        Array.Fill(elements, GrowthFill(current));
        for (int i = 0; i < current.ArrayLength; i++)
        {
            elements[i] = current.ElementAt(i);
        }

        JgsValue grown = KeepTextKind(current, KeepNumericClass(current, JgsMatrix.FromElements(
            elements, growsAsColumn ? needed : 1, growsAsColumn ? 1 : needed)));
        return Stored(target, grown, at, env);
    }

    /// <summary>
    /// What a slot an array grows into holds: zero, or the missing string for a string array
    /// (measured: x = ["a" "b"]; x(4) = "d" is ["a" "b" missing "d"]).
    /// </summary>
    /// <remarks>
    /// V6 (ADR 0167): the fill is the target's own kind's — <c>false</c> in a logical array and
    /// <c>NaT</c> in a datetime one (it was serial day 0, 30-Dec-1899; #123), where a duration, a
    /// char and every numeric class fill with zero (measured).
    /// </remarks>
    private static JgsValue GrowthFill(JgsValue current) =>
        current.IsStringArray ? JgsValue.Str(JgsBuiltins.MissingSentinel)
        : current.IsDatetime ? JgsValue.Number(JgsTime.NotATime)
        : JgsBuiltins.IsLogicalValue(current) ? JgsValue.Bool(false)
        : JgsValue.Number(0);

    /// <summary>
    /// Whether a right-hand side is the <c>[]</c> that deletes. MATLAB deletes for a 0-by-0 and nothing
    /// else: <c>x(2) = zeros(1, 0)</c>, <c>x(2) = strings(0)</c> and <c>x(2) = {}</c> are all count
    /// mismatches (measured). JGS keeps reading every empty array as the deletion it always was.
    /// </summary>
    private bool IsDeletion(JgsValue rhs) => rhs.Type == JgsType.Array && rhs.ArrayLength == 0 && !rhs.IsStringArray
        && (!Dialect.IsMatlab || (rhs.Rows == 0 && rhs.Cols == 0 && DeletionSyntaxAllows));

    /// <summary>A grown string array is still a string array; the tag lives on the wrapper a rebuild replaces.</summary>
    private static JgsValue KeepTextKind(JgsValue source, JgsValue rebuilt)
    {
        if (source.TimeTag is { } time)
        {
            rebuilt.MarkTime(time); // and a grown datetime or duration is still one (V6)
        }

        if (source.CategoricalTag is { } categories)
        {
            rebuilt.MarkCategorical(categories); // and a grown categorical (open item 115)
        }

        if (source.IsCharMatrix)
        {
            rebuilt.MarkCharMatrix(); // the boxed road's rebuild; the packed one grows in place
        }

        return source.IsStringArray ? rebuilt.MarkStringArray() : rebuilt;
    }

    /// <summary>
    /// <c>x(:) = []</c>: removes every element there is and rebinds (M96b). What is left is the
    /// shapeless empty whatever <c>x</c> was — a row, a column and a matrix all answer 0-by-0.
    /// </summary>
    private JgsValue DeleteEverything(Expr target, JgsValue current, Node at, JgsEnvironment env)
    {
        JgsValue emptied = CarryValueTags(current, EmptyBracket());
        StoreBack(target, emptied, at, env);
        return emptied;
    }

    /// <summary>
    /// <c>x(idx) = []</c>: removes the selected elements and rebinds. A matrix cannot lose a lone
    /// element and stay rectangular, so it takes a whole row or column instead.
    /// </summary>
    private JgsValue DeleteElements(Expr target, JgsValue current, JgsValue index, Node at, JgsEnvironment env)
    {
        RefuseNonPositive(index, 0, at); // M14: a bad subscript is refused before anything is rebuilt
        RefuseDeletionPastEnd(index, current.ArrayLength, at); // x(5) = [] on three (open item 366, ADR 0402)

        // Nothing to remove from something that is already empty, and rebuilding it would cost it
        // its shape: zeros(0, 3) would come back 1-by-0 and [] would stop being 0-by-0 (M96b).
        if (current.ArrayLength == 0)
        {
            return current;
        }

        // A matrix that loses elements by linear index or mask cannot stay rectangular, and MATLAB
        // answers with the row of what is left: A(A == 1) = [] on a 2-by-2 is 1-by-3 (measured).
        // Only the whole-row and whole-column forms, A(i, :) = [] and A(:, j) = [], keep a matrix.
        var removed = new HashSet<int>(ComputePicks(AsIndexArray(index), current.ArrayLength, "array", at.Line, at.Column));
        int[] kept = Remaining(current.ArrayLength, removed);
        var elements = new JgsValue[kept.Length];
        for (int i = 0; i < kept.Length; i++)
        {
            elements[i] = current.ElementAt(kept[i]);
        }

        bool wasColumn = current.Cols == 1 && current.Rows != 1;
        JgsValue trimmed = CarryValueTags(current, JgsMatrix.FromElements(
            elements, wasColumn ? elements.Length : 1, wasColumn ? 1 : elements.Length));
        StoreBack(target, trimmed, at, env);
        return trimmed;
    }

    /// <summary>A scalar subscript read as a one-element index array, so one code path covers both.</summary>
    private static JgsValue AsIndexArray(JgsValue index) =>
        index.Type == JgsType.Array ? index : JgsValue.Array([index]);

    private static int[] Remaining(int extent, HashSet<int> removed)
    {
        var kept = new List<int>(extent);
        for (int i = 0; i < extent; i++)
        {
            if (!removed.Contains(i))
            {
                kept.Add(i);
            }
        }

        return kept.ToArray();
    }

    /// <summary>
    /// Writes one element of an array value, through the class the array wears. Packed arrays take
    /// the fast path when the value's type matches the buffer's kind; any other write demotes the
    /// array to boxed in place first (all aliases share the wrapper, so they all see the demotion —
    /// semantics identical).
    /// </summary>
    /// <summary>
    /// Whether a MATLAB array holds numbers rather than logicals, so a logical stored into it keeps
    /// the array's class (open item 9). A MATLAB array is one class throughout, so a boxed one's first
    /// element says which; an empty one takes the class of what is stored, so it is not one.
    /// </summary>
    private static bool IsNumericContainer(JgsValue container) =>
        container.IsPacked ? container.PackedKind == JgsPackedKind.Number && container.ArrayLength > 0
        : container.IsPackedComplex
        || (container.Type == JgsType.Array && !container.IsStringArray && container.ArrayLength > 0
            && container.ElementAt(0).Type is JgsType.Number or JgsType.Complex);

    /// <summary>A logical scalar or array as the numbers 1 and 0 in its shape; anything else as it is.</summary>
    private static JgsValue LogicalAsNumbers(JgsValue value)
    {
        if (value.Type == JgsType.Bool)
        {
            return JgsValue.Number(value.AsBool ? 1 : 0);
        }

        bool logical = value.IsPacked
            ? value.PackedKind == JgsPackedKind.Bool
            : value.Type == JgsType.Array && !value.IsStringArray && !value.IsPackedComplex && value.ArrayLength > 0
              && value.AsArray.All(static element => element.Type == JgsType.Bool);
        if (!logical)
        {
            return value;
        }

        var numbers = new double[value.ArrayLength];
        for (int i = 0; i < numbers.Length; i++)
        {
            numbers[i] = value.ElementAt(i).AsNumber;
        }

        return JgsMatrix.Like(value, NumbersOf(numbers));
    }

    private void WriteElement(JgsValue container, int index, JgsValue value)
    {
        value = JgsNumericClasses.Storable(value, container.NumericClass);

        // MATLAB keeps the container's class: a logical stored into a numeric array is 1 or 0 of
        // that array (open item 9). The JGS dialect keeps its own mixed arrays.
        if (value.Type == JgsType.Bool && Dialect.IsMatlab && IsNumericContainer(container))
        {
            value = JgsValue.Number(value.AsBool ? 1 : 0);
        }

        if (container.IsPacked)
        {
            // SetPackedNumber, not AsBuffer: the growth-capacity write path must stay capacity-aware,
            // and AsBuffer's compaction guard would undo the amortized growth per element.
            if (container.PackedKind == JgsPackedKind.Number && value.Type == JgsType.Number)
            {
                container.SetPackedNumber(index, value.AsNumber);
                return;
            }

            if (container.PackedKind == JgsPackedKind.Bool && value.Type == JgsType.Bool)
            {
                container.SetPackedNumber(index, value.AsBool ? 1 : 0);
                return;
            }

            container.DemoteToBoxed();
        }
        else if (container.IsPackedComplex)
        {
            if (value.Type is JgsType.Number or JgsType.Complex)
            {
                container.SetPackedComplex(index, value.AsComplex); // a Number reads as re+0i
                return;
            }

            container.DemoteToBoxed();
        }

        container.SetSlot(index, value);
    }

    /// <summary>
    /// An index write (0-based), shared by <c>a[…] = v</c> and <c>a(…) = v</c>. The target and its
    /// single subscript evaluate exactly once, so <c>a[f(i)] += 1</c> calls <c>f</c> once; a scalar
    /// right-hand side broadcasts over the selection, an array right-hand side must match its length.
    /// Compound operators apply per element.
    /// </summary>
    /// <summary>Whether an indexed write lands on an object or an array of them: the variable holds one, or holds nothing and an object is written (open item 116).</summary>
    private bool WritesObjects(Expr container, JgsValue rhs, JgsEnvironment env)
    {
        if (container is not VariableExpr named)
        {
            return false;
        }

        if (!LookUp(named.Name, env, out JgsValue held))
        {
            return rhs.Type == JgsType.Object;
        }

        return held.Type == JgsType.Object
            || (rhs.Type == JgsType.Object && held.Type == JgsType.Array && held.ArrayLength == 0 && !held.IsStringArray && !held.IsTime);
    }

    private JgsValue AssignThroughIndex(
        Expr target, IReadOnlyList<Expr> subscripts, TokenType op, JgsValue rhs, Node at, JgsEnvironment env,
        ref ScopeHolds holds)
    {
        JgsValue callee = EvaluateForWrite(target, env);

        // c(k) = 'name' on a categorical rebuilds the codes and the categories together (open item 115);
        // q(3) = categorical(...) with no q, or q = [], starts one.
        if (callee.IsCategorical && op == TokenType.Assign)
        {
            return AssignIntoCategorical(target, callee, subscripts, rhs, at, env);
        }

        if (rhs.IsCategorical && op == TokenType.Assign
            && callee.Type == JgsType.Array && callee.ArrayLength == 0 && !callee.IsStringArray && !callee.IsTime)
        {
            return AssignIntoCategorical(target, JgsCategorical.FromCodes([], 0, 0, rhs.CategoricalTag!), subscripts, rhs, at, env);
        }

        // m(key) = value on a keyed collection writes the entry rather than an element (M64). It
        // writes in place, which is right for both: a Map is shared by every name bound to it, and a
        // dictionary was copied when this name was bound.
        if (JgsBuiltins.IsKeyedCollection(callee))
        {
            if (subscripts.Count != 1 || op != TokenType.Assign)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    "A keyed collection is written one key at a time, as m(key) = value.");
            }

            JgsValue key = Evaluate(subscripts[0], env);
            if (Dialect.IsMatlab && callee.ClassName == JgsBuiltins.DictionaryClassName)
            {
                // d(key) = [] removes a dictionary's entries (V6.17): the bare bracket alone, and a
                // key the dictionary does not have is nothing to remove (both measured). An empty
                // held in a variable, or of another shape, is a value, and a dictionary's value is
                // one element a key - refused in R2025b's words. A Map stores the empty as its value.
                if (at is AssignExpr { Value: ArrayLiteral { Elements.Count: 0 } })
                {
                    JgsBuiltins.Remove(callee, key);
                    return rhs;
                }

                if ((rhs.Type == JgsType.Array && rhs.ArrayLength != 1)
                    || (rhs.Type == JgsType.Cell && rhs.AsCell.Length != 1))
                {
                    throw new JgsRuntimeException(at.Line, at.Column,
                        "Dimensions of the key and value must be the same, or the value must be scalar.");
                }
            }

            // A Map converts or refuses the key and value by its KeyType and ValueType (ADR 0371).
            JgsValue entry = rhs;
            if (Dialect.IsMatlab && callee.ClassName == JgsBuiltins.MapClassName)
            {
                (key, entry) = JgsBuiltins.MapEntryAs(callee, key, rhs, at.Line, at.Column);
            }

            // M2 (appendix A #2): the collection's value is an entry, so it takes a counted share
            // in the MATLAB dialect and the caller's own wrapper in JGS (M17).
            JgsBuiltins.Put(
                callee, key,
                JgsBuiltins.RetainedForEntry(entry, Dialect.CopyOnAssign), at.Line, at.Column);
            return rhs;
        }

        // t(2) = s with no t, or with t = []: the empty is the struct array's empty (V6), and it
        // takes the fields of what is written into it, so the gap it grows across has them too.
        if (op == TokenType.Assign && rhs.Type == JgsType.Struct && rhs.ClassName is null
            && callee.Type == JgsType.Array && callee.ArrayLength == 0 && !callee.IsStringArray && !callee.IsTime)
        {
            return AssignIntoStruct(target,
                JgsValue.StructArray(new JgsStructArray([], rhs.AsStructArray.FieldNames), 0, 0), subscripts, rhs, at, env);
        }

        // S(k) = [] deletes elements from a struct array (M65); S(k) = otherStruct replaces them.
        // Both need a plain name to rebind, since the element list is rebuilt either way.
        if (callee.Type == JgsType.Struct && op == TokenType.Assign)
        {
            return AssignIntoStruct(target, callee, subscripts, rhs, at, env);
        }

        // a(k) = s on an object or an array of them, handles included, a(k) = [] off one, and
        // a(2) = s with a = [] or no a at all (open items 65 and 116): the element list is rebuilt
        // and stored back.
        if (op == TokenType.Assign && Dialect.IsMatlab
            && (callee.Type == JgsType.Object
                || (rhs.Type == JgsType.Object
                    && callee.Type == JgsType.Array && callee.ArrayLength == 0 && !callee.IsStringArray && !callee.IsTime)))
        {
            return AssignIntoObjectArray(target, callee, subscripts, rhs, at, env);
        }

        // c(k) = 'x' on a char row and c(k) = {v} on a cell are writes of their own kind; a string
        // array is an array underneath, and only has to be handed a plain element (audit 6.1).
        if (Dialect.IsMatlab && callee.Type == JgsType.String && subscripts.Count is 1 or 2)
        {
            return AssignIntoCharRow(target, callee, subscripts, op, rhs, at, env);
        }

        if (callee.Type == JgsType.Cell && subscripts.Count is 1 or 2)
        {
            return AssignIntoCellParen(target, callee, subscripts, op, rhs, at, env, ref holds);
        }

        // V6 (#162): a scalar is the one-by-one array it reads as, so q = 1; q(3) = 5 grows it.
        if (callee.Type is JgsType.Number or JgsType.Bool or JgsType.Complex)
        {
            if (target is not VariableExpr)
            {
                return AssignIntoScalarEntry(target, callee, subscripts, op, rhs, at, env);
            }

            callee = Stored(target, OneElementArray(callee), at, env);
        }

        if (callee.Type == JgsType.Sparse)
        {
            return AssignIntoSparse(target, callee, subscripts, op, rhs, at, env);
        }

        // A sparse right-hand side written into anything else goes in as the values it stands for.
        if (rhs.Type == JgsType.Sparse)
        {
            rhs = JgsBuiltins.SparseDense(rhs); // complex, logical or single (open item 331)
        }

        if (callee.Type != JgsType.Array)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Cannot assign by index into a {callee.TypeName}; only arrays support element assignment.");
        }

        if (subscripts.Count != 1)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "Index assignment takes one subscript (an index, a range, a mask, or ':') or two (a row and a column).");
        }

        if (op == TokenType.Assign)
        {
            rhs = ReconcileWrittenValue(callee, rhs, at);
        }

        JgsValue? index = EvaluateIndexArgument(subscripts[0], callee.ArrayLength, env);
        HoldOverlap(callee, ref rhs, index, null, ref holds); // M10, before any growth, demotion or write

        // x(idx) = [] removes those elements; x(n) = v past the end grows and zero-fills. Both
        // replace the value rather than writing into it, and store the result back through the
        // target's entry.
        if (op == TokenType.Assign && IsDeletion(rhs))
        {
            // x(:) = [] removes every element there is, and what is left is the shapeless empty
            // whatever x was — 0-by-0 for a row, a column and a matrix alike (M96b). ':' arrives here
            // as a null index, which is why this used to fall through to the write path and refuse
            // to "assign 0 values into 3 selected elements".
            return index is null
                ? DeleteEverything(target, callee, at, env)
                : DeleteElements(target, callee, index, at, env);
        }

        // What an integer or single array stores is what its class can hold. Rounding and saturating
        // the incoming value once, here, is what puts 255 into a uint8 rather than the 300 the script
        // wrote — and every write below, packed bulk scatter included, then has nothing left to do.
        // The class is read before the growth below because a rebuilt array is a fresh wrapper.
        JgsNumericClass storeClass = callee.NumericClass;
        if (op == TokenType.Assign)
        {
            rhs = JgsNumericClasses.Storable(rhs, storeClass);
        }

        // The positions the write names, computed once for every road below (M14: a write mask's
        // own rule, M15: the subscript's value read once), and the count held against them before
        // the target grows, so a refused write leaves the target as it was.
        int[]? picks = null;
        if (index is not null)
        {
            int needed;
            if (index.Type == JgsType.Array)
            {
                picks = WritePicks(index, callee.ArrayLength, at);
                needed = Highest(picks) + 1;
                if (op == TokenType.Assign && rhs.Type == JgsType.Array && rhs.ArrayLength != picks.Length)
                {
                    throw EmptyIntoShapeless(callee, rhs, at) ?? AssignCountMismatch(rhs.ArrayLength, picks.Length, at);
                }
            }
            else
            {
                needed = WriteIndex(index, at) + 1;

                // One slot takes one value. MATLAB refuses an array of any other length here, where
                // JGS nests it; storing a 1-by-1 string array whole is what put an array inside a
                // string array (audit 6.1), so the one element it holds is what goes in.
                if (Dialect.IsMatlab && op == TokenType.Assign && rhs.Type == JgsType.Array)
                {
                    if (rhs.ArrayLength != 1)
                    {
                        throw EmptyIntoShapeless(callee, rhs, at)
                            ?? new JgsRuntimeException(at.Line, at.Column, "MATLAB:matrix:singleSubscriptNumelMismatch", CountMismatch);
                    }

                    rhs = rhs.ElementAt(0);
                }
            }

            if (needed > callee.ArrayLength)
            {
                callee = GrowsByLinearIndex(callee)
                    ? GrowVector(target, callee, needed, at, env)
                    : throw new JgsRuntimeException(at.Line, at.Column,
                        $"Index {needed - 1 + Dialect.IndexBase} is past the end of a "
                        + $"{JgsMatrix.RowCount(callee)}x{JgsMatrix.ColCount(callee)} matrix; grow it with two subscripts, like A({needed}, 1).");
            }
        }

        if (Dialect.IsMatlab && op == TokenType.Assign && IsNumericContainer(callee))
        {
            rhs = LogicalAsNumbers(rhs);
        }

        if (callee.IsPacked)
        {
            if (TryPackedParenWrite(callee, index, picks, op, rhs, at, out JgsValue packedResult))
            {
                return packedResult;
            }

            // Outside the fast path (logical target, non-numeric right-hand side, …): demote in
            // place and run the boxed code below — every alias follows, semantics unchanged.
            callee.DemoteToBoxed();
        }
        else if (callee.IsPackedComplex)
        {
            if (TryPackedComplexParenWrite(callee, index, picks, op, rhs, at, out JgsValue complexResult))
            {
                return complexResult;
            }

            callee.DemoteToBoxed();
        }

        JgsValue[] array = callee.WritableArray(); // M7: the write gate, before any slot is touched

        // Scalar index: single-element write, no picks array needed.
        if (index is { Type: not JgsType.Array })
        {
            int single = ToIndex(index, array.Length, at.Line, at.Column);
            JgsValue stored = op == TokenType.Assign
                ? rhs
                : JgsNumericClasses.Storable(ApplyBinary(UnderlyingOp(op), array[single], rhs, at), storeClass);
            callee.SetSlot(single, stored); // V10: an object array's slot has a lifetime
            NoteTrackedStore(stored);
            return stored;
        }

        picks ??= AllPicks(array.Length);

        if (rhs.Type != JgsType.Array)
        {
            foreach (int pick in picks)
            {
                JgsValue stored = op == TokenType.Assign
                    ? rhs
                    : JgsNumericClasses.Storable(ApplyBinary(UnderlyingOp(op), array[pick], rhs, at), storeClass);
                callee.SetSlot(pick, stored);
            }

            NoteTrackedStore(rhs);
        }
        else
        {
            // BoxedElements, not AsArray: under M2 the right-hand side is a wrapper of its own,
            // so demoting the target no longer demotes it as well — it may still be packed.
            JgsValue[] source = rhs.BoxedElements();
            if (source.Length != picks.Length)
            {
                throw AssignCountMismatch(source.Length, picks.Length, at);
            }

            for (int i = 0; i < picks.Length; i++)
            {
                JgsValue stored = op == TokenType.Assign
                    ? source[i]
                    : JgsNumericClasses.Storable(
                        ApplyBinary(UnderlyingOp(op), array[picks[i]], source[i], at), storeClass);
                callee.SetSlot(picks[i], stored);
                NoteTrackedStore(stored);
            }
        }

        return rhs;
    }

    /// <summary>
    /// The packed-target paren write: numeric scalars and packed-number right-hand sides write
    /// straight into the buffer (bulk fill/scatter for plain assignment, a sequential
    /// read-modify-write loop for compound operators so aliasing and repeated picks behave exactly
    /// like the boxed loop). Returns false for shapes the boxed path must handle after demotion.
    /// </summary>
    private bool TryPackedParenWrite(JgsValue target, JgsValue? index, int[]? picks, TokenType op, JgsValue rhs, Node at, out JgsValue result)
    {
        result = rhs;
        if (target.PackedKind != JgsPackedKind.Number)
        {
            return false; // writes into logical masks are rare — demote and let the boxed path decide
        }

        bool simple = op == TokenType.Assign;
        bool rhsScalar = rhs.Type == JgsType.Number;
        bool rhsPacked = rhs.Type == JgsType.Array && rhs.IsPacked && rhs.PackedKind == JgsPackedKind.Number;
        if (!rhsScalar && !rhsPacked)
        {
            return false;
        }

        // Scalar index: a single-element write (an array right-hand side would nest, boxed-style).
        // Capacity-aware on purpose: touching AsBuffer here would compact a growth-capacity vector
        // on every iteration of the very x(i) = v loop this fast path exists for.
        if (index is { Type: not JgsType.Array })
        {
            if (!rhsScalar)
            {
                return false;
            }

            int single = ToIndex(index, target.ArrayLength, at.Line, at.Column);

            // A plain assignment arrived already in the target's class; a compound one is arithmetic
            // over two untagged samples and still owes the buffer a value the class can hold.
            double stored = simple
                ? rhs.AsNumber
                : JgsNumericClasses.Convert(
                    ApplyBinary(UnderlyingOp(op), target.ElementAt(single), rhs, at).AsNumber,
                    target.NumericClass);
            target.SetPackedNumber(single, stored);
            result = simple ? rhs : JgsValue.Number(stored);
            return true;
        }

        // M7: the write gate, then compaction — bulk writes want the buffer flat.
        NumericBuffer buffer = target.WritableBuffer();

        picks ??= AllPicks(buffer.Length); // the caller's positions (M14's mask rule), or every one

        if (rhsPacked && rhs.ArrayLength != picks.Length)
        {
            throw AssignCountMismatch(rhs.ArrayLength, picks.Length, at);
        }

        if (simple)
        {
            if (rhsScalar)
            {
                PackedMath.ScatterConstant(buffer, picks, rhs.AsNumber);
            }
            else
            {
                PackedMath.Scatter(buffer, picks, rhs.AsBuffer);
            }

            return true;
        }

        // Compound: sequential read-modify-write, identical in order (and therefore in aliasing
        // and repeated-pick behavior) to the boxed loop. Cancellation polls between stretches.
        Func<double, double, double> combine = UnderlyingOp(op) switch
        {
            TokenType.Plus => static (a, b) => a + b,
            TokenType.Minus => static (a, b) => a - b,
            TokenType.Star => static (a, b) => a * b,
            TokenType.Slash => static (a, b) => a / b,
            _ => static (a, b) => a % b, // Percent — the only remaining compound operator
        };

        NumericBuffer? source = rhsPacked ? rhs.AsBuffer : null;
        double scalarRhs = rhsScalar ? rhs.AsNumber : 0;
        PackedMath.Rounding into = JgsNumericClasses.RoundingFor(target.NumericClass);
        for (int i = 0; i < picks.Length; i++)
        {
            Span<double> span = buffer.AsSpan();
            span[picks[i]] = into.Apply(
                combine(span[picks[i]], source is null ? scalarRhs : source.AsSpan()[i]));
            if ((i & ((1 << 20) - 1)) == (1 << 20) - 1)
            {
                _cancelCheck();
            }
        }

        GC.KeepAlive(buffer);
        return true;
    }

    /// <summary>
    /// The packed-complex paren write: plain assignment of a number or complex scalar (broadcast
    /// over the selection) or of a matching packed array writes both planes in place — the
    /// <c>X(1:k) = 0</c> spectral-zeroing idiom without demoting a million-bin spectrum. Compound
    /// operators and other right-hand shapes return false for the demote-and-box fallback.
    /// </summary>
    private bool TryPackedComplexParenWrite(JgsValue target, JgsValue? index, int[]? picks, TokenType op, JgsValue rhs, Node at, out JgsValue result)
    {
        result = rhs;
        if (op != TokenType.Assign)
        {
            return false;
        }

        JgsPackedComplex planes = target.AsPackedComplex;
        bool rhsScalar = rhs.Type is JgsType.Number or JgsType.Complex;
        bool rhsPackedReal = rhs is { Type: JgsType.Array, IsPacked: true, PackedKind: JgsPackedKind.Number };
        bool rhsPackedComplex = rhs.Type == JgsType.Array && rhs.IsPackedComplex;
        if (!rhsScalar && !rhsPackedReal && !rhsPackedComplex)
        {
            return false;
        }

        // Scalar index: single-element write (array right-hand sides would nest, boxed-style).
        if (index is { Type: not JgsType.Array })
        {
            if (!rhsScalar)
            {
                return false;
            }

            int single = ToIndex(index, planes.Length, at.Line, at.Column);
            target.SetPackedComplex(single, rhs.AsComplex);
            return true;
        }

        picks ??= AllPicks(planes.Length);

        if (!rhsScalar && rhs.ArrayLength != picks.Length)
        {
            throw AssignCountMismatch(rhs.ArrayLength, picks.Length, at);
        }

        planes = target.WritablePlanes(); // M7: the write gate, before the scatter
        if (rhsScalar)
        {
            System.Numerics.Complex written = rhs.AsComplex;
            PackedMath.ScatterConstant(planes.Re, picks, written.Real);
            PackedMath.ScatterConstant(planes.Im, picks, written.Imaginary);
        }
        else if (rhsPackedReal)
        {
            PackedMath.Scatter(planes.Re, picks, rhs.AsBuffer);
            PackedMath.ScatterConstant(planes.Im, picks, 0);
        }
        else
        {
            JgsPackedComplex source = rhs.AsPackedComplex;
            PackedMath.Scatter(planes.Re, picks, source.Re);
            PackedMath.Scatter(planes.Im, picks, source.Im);
        }

        return true;
    }

    private static int[] AllPicks(int length)
    {
        var picks = new int[length];
        for (int i = 0; i < picks.Length; i++)
        {
            picks[i] = i;
        }

        return picks;
    }

    private JgsValue EvaluateIncDec(IncDecExpr incDec, JgsEnvironment env)
    {
        string symbol = incDec.Increment ? "++" : "--";
        double delta = incDec.Increment ? 1 : -1;

        if (incDec.Target is VariableExpr variable)
        {
            if (!env.TryGet(variable.Name, out JgsValue current))
            {
                throw NotDefined(variable.Name, incDec);
            }

            JgsValue updated = JgsValue.Number(RequireIncDecNumber(current, symbol, incDec) + delta);
            env.TryAssign(variable.Name, updated); // TryGet succeeded, so the binding exists
            return incDec.Prefix ? updated : current;
        }

        // x(k)++ / x[k]++ — one element of an array, in either spelling.
        (Expr targetExpr, IReadOnlyList<Expr> subscripts) = incDec.Target switch
        {
            CallExpr paren => (paren.Callee, paren.Arguments),
            _ => (((IndexExpr)incDec.Target).Target, ((IndexExpr)incDec.Target).Indices),
        };

        JgsValue container = Evaluate(targetExpr, env);
        if (container.Type != JgsType.Array || subscripts.Count is not (1 or 2))
        {
            throw new JgsRuntimeException(incDec.Line, incDec.Column,
                $"'{symbol}' by index needs an array and an index, like x(k){symbol} or A(i, j){symbol}.");
        }

        int single;
        if (subscripts.Count == 2)
        {
            int rows = JgsMatrix.RowCount(container);
            int[] extents = [rows, JgsMatrix.ColCount(container)];
            JgsValue? rowIndex = EvaluateIndexArgument(subscripts[0], extents, 0, env);
            JgsValue? colIndex = EvaluateIndexArgument(subscripts[1], extents, 1, env);
            if (rowIndex is null or { Type: JgsType.Array } || colIndex is null or { Type: JgsType.Array })
            {
                throw new JgsRuntimeException(incDec.Line, incDec.Column,
                    $"'{symbol}' needs a single element, not a slice.");
            }

            single = ToIndex(rowIndex, rows, incDec.Line, incDec.Column)
                + (ToIndex(colIndex, extents[1], incDec.Line, incDec.Column) * rows);
        }
        else
        {
            JgsValue? index = EvaluateIndexArgument(subscripts[0], container.ArrayLength, env);
            if (index is null || index.Type == JgsType.Array)
            {
                throw new JgsRuntimeException(incDec.Line, incDec.Column,
                    $"'{symbol}' needs a single element, not a slice.");
            }

            single = ToIndex(index, container.ArrayLength, incDec.Line, incDec.Column);
        }

        JgsValue previous = container.ElementAt(single);
        JgsValue bumped = JgsValue.Number(RequireIncDecNumber(previous, symbol, incDec) + delta);
        WriteElement(container, single, bumped);
        return incDec.Prefix ? bumped : previous;
    }

    private static double RequireIncDecNumber(JgsValue value, string symbol, Node at)
    {
        if (value.Type == JgsType.Number)
        {
            return value.AsNumber;
        }

        if (value.Type == JgsType.Bool)
        {
            return value.AsBool ? 1 : 0;
        }

        throw new JgsRuntimeException(at.Line, at.Column,
            $"'{symbol}' needs a number, but got a {value.TypeName}.");
    }

    private static JgsRuntimeException NotDefined(string name, Node at) =>
        new(at.Line, at.Column, $"'{name}' is not defined. Declare it first with 'let'.");

    /// <summary>Evaluates <c>target[…]</c>. Brackets never call: <c>f[x]</c> on a function is an error
    /// even though <c>f(x)</c> would invoke it — that distinction is the two forms' only difference.</summary>
    private JgsValue EvaluateIndex(IndexExpr indexExpr, JgsEnvironment env)
    {
        JgsValue target = EvaluateOne(indexExpr.Target, env, ListUse.Intermediate);
        if (target.Type == JgsType.Table)
        {
            return IndexTableParen(target, indexExpr.Indices, indexExpr, env);
        }

        if (IsIndexableScalar(target))
        {
            target = OneElementArray(target);
        }
        else if (target.AsExternalOrNull() is NetObject { Target: Array })
        {
            return IndexInto(target, indexExpr.Indices, indexExpr, env); // a .NET array's element (ADR 0177)
        }
        else if (target.Type is not (JgsType.Array or JgsType.String or JgsType.Image))
        {
            throw new JgsRuntimeException(indexExpr.Line, indexExpr.Column,
                target.Type == JgsType.Function
                    ? "Cannot index a function; call it with parentheses instead."
                    : $"Cannot index a {target.TypeName}.");
        }

        return IndexInto(target, indexExpr.Indices, indexExpr, env);
    }

    /// <summary>
    /// <see cref="EvaluateCall"/> under the exception filter that anchors a frame's report at the call an
    /// error left (open item 336, ADR 0378); the filter never catches, so the call pays nothing more.
    /// </summary>
    private JgsValue EvaluateCallAnchored(CallExpr call, JgsEnvironment env)
    {
        try
        {
            return EvaluateCall(call, env);
        }
        catch (JgsRuntimeException error) when (error.AnchorAt(call))
        {
            throw; // never reached: the filter only anchors
        }
    }

    private JgsValue EvaluateCall(CallExpr call, JgsEnvironment env)
    {
        // A plain name: Invoke mode, both phases (M145). A function — nested, local, a built-in
        // method the table keeps, a private file, a user method on the dominant object, a folder
        // file, the built-in — is called with the arguments evaluated once. A bound value falls
        // through to the meanings a call expression has for data: indexing, a keyed lookup, an
        // interpolant, a handle held in a variable.
        JgsValue callee;
        if (call.Callee is VariableExpr name)
        {
            if (TryResolveCall(call, name.Name, env, wanted: 1, out Resolution resolved, out JgsValue[] given))
            {
                IJgsCallable target = resolved.Value.AsCallable;
                JgsOutputDemand.Refuse(target, 1, call.Line, call.Column); // a builtin, after its arguments (V9.3)
                SetPendingCall(target, call, receiver: null);
                JgsValue answered = CallHeld(target, given, call.Line, call.Column);
                _adoptableAnswer = MintsAnswer(target) ? answered : null;
                return answered;
            }

            callee = resolved.Value;
        }
        else
        {
            _readRanGetter = false;
            callee = EvaluateCallee(call.Callee, env, call.Arguments);

            // x = o.p(end) on a property with a get method: R2025b reads the property once for the
            // end and once for the value (get;get), and the value is the second reading's (V6, #147).
            if (_readRanGetter && call.Callee is MemberExpr && AnyMentionsEnd(call.Arguments))
            {
                callee = EvaluateCallee(call.Callee, env);
            }
        }

        return CallOrIndexHeld(callee, call, env);
    }

    /// <summary>
    /// <see cref="CallOrIndex"/> under M5's scope when the arguments may run script code: the
    /// index target (`G(f())`, #155: the read sees G as it was when the read began) or the object
    /// a method was read off (`v.read(bump())` on a value object, #19) is held as a share until
    /// the read or the call is done.
    /// </summary>
    private JgsValue CallOrIndexHeld(JgsValue callee, CallExpr call, JgsEnvironment env)
    {
        if (Dialect.CopyOnAssign && call.Arguments.Count > 0 && IsScopeTarget(callee)
            && !AllInert(call.Arguments, env))
        {
            var holds = new ScopeHolds();
            try
            {
                callee = callee.Type == JgsType.Function
                    ? JgsValue.Function(((BoundMethod)callee.AsCallable).WithReceiverValue(
                        Hold(((BoundMethod)callee.AsCallable).Receiver, ref holds)))
                    : Hold(callee, ref holds);
                JgsValue read = CallOrIndex(callee, call, env);
                holds.Keep(read);
                return read;
            }
            finally
            {
                holds.Release();
            }
        }

        return CallOrIndex(callee, call, env);
    }

    /// <summary>
    /// Whether a callee is something M5 holds while a call's arguments run: data being indexed, or a
    /// method bound to a value object.
    /// </summary>
    private static bool IsScopeTarget(JgsValue callee) =>
        callee.Type == JgsType.Function
            ? callee.AsCallable is BoundMethod bound && IsHoldable(bound.Receiver)
            : IsHoldable(callee);

    /// <summary>
    /// The half of <see cref="EvaluateCall"/> after the callee is known: an index into data, a
    /// keyed lookup, an interpolant, or a call of a function value.
    /// </summary>
    private JgsValue CallOrIndex(JgsValue callee, CallExpr call, JgsEnvironment env)
    {
        // A(idx{:}), m(s.f): a list among the subscripts spreads into its place (open item 98).
        if (Dialect.IsMatlab && callee.Type != JgsType.Function
            && SpreadSubscripts(call.Arguments, env) is var spread && !ReferenceEquals(spread, call.Arguments))
        {
            if (spread.Count == 0)
            {
                return callee; // m(s.f) over an empty struct array is m(), which is m (measured)
            }

            call = new CallExpr(call.Callee, spread) { Line = call.Line, Column = call.Column };
        }

        // x() and s() on data are the value itself (open item 208, ADR 0354).
        if (call.Arguments.Count == 0 && IsEmptyCallTheValue(callee))
        {
            return callee;
        }

        // "Calling" an array, string, or image with subscripts is indexing, identical to the bracket
        // form — a scalar lookup, a bool-mask filter, an index-array/range gather, 'end', or ':'.
        if (callee.Type is JgsType.Array or JgsType.String or JgsType.Image)
        {
            return IndexInto(callee, call.Arguments, call, env);
        }

        // T(rows, vars) on a table selects a smaller table; T{rows, vars} takes the contents out.
        if (callee.Type == JgsType.Table)
        {
            return IndexTableParen(callee, call.Arguments, call, env);
        }

        // c(i) on a cell array selects a sub-cell; c{i} (the brace form) takes the contents out.
        if (callee.Type == JgsType.Cell && call.Arguments.Count > 1)
        {
            return IndexCellParenNd(callee, call.Arguments, call, env);
        }

        if (callee.Type == JgsType.Cell)
        {
            JgsValue[] elements = callee.AsCell;
            JgsValue? index = EvaluateIndexArgument(
                Single(call.Arguments, call, "Indexing a cell"), elements.Length, env);
            // M2: every slot of the selection is an entry of its own over the source's child, so it
            // takes a share — two slots holding one wrapper would both move when either detached.
            if (index is null)
            {
                // c(:) is the whole cell, as a column — the same flatten A(:) does for an array,
                // which this had never followed (M96b).
                JgsValue whole = JgsValue.Cell(System.Array.ConvertAll(elements, JgsValue.Share));
                if (whole.ArrayLength != 1)
                {
                    whole.Reshape(whole.ArrayLength, 1);
                }

                return whole;
            }

            if (index.Type == JgsType.Array)
            {
                int[] picks = ComputePicks(index, elements.Length, "cell", call.Line, call.Column);
                var selected = new JgsValue[picks.Length];
                for (int i = 0; i < picks.Length; i++)
                {
                    selected[i] = JgsValue.Share(elements[picks[i]]);
                }

                // Same shape rule as any other gather (M96b), so c([]) is a 0-by-0 cell rather than
                // the 1-by-0 row the fresh cell is minted as.
                return MatlabLinearPickShape(OrientGather(JgsValue.Cell(selected), callee, index), callee, index); // ADR 0417
            }

            return JgsValue.Cell([JgsValue.Share(elements[ToIndex(index, elements.Length, call.Line, call.Column)])]);
        }

        // A single number is a one-by-one array, so subscripting one is a read out of it: h(1) on a
        // lone handle, x(1) on a scalar reading. Found writing M57's stress script, where a chart verb
        // that drew one thing handed back one handle and h(1) — the spelling that works when it drew
        // several — could not read it back.
        if (IsIndexableScalar(callee) && call.Arguments.Count > 0)
        {
            return IndexInto(OneElementArray(callee), call.Arguments, call, env);
        }

        // m('key') on a keyed collection is a lookup (M64). It arrives here rather than at IndexInto
        // because a name followed by parentheses parses as a call until something says otherwise,
        // and for a Map nothing did: it read as a struct being called.
        if (JgsBuiltins.IsKeyedCollection(callee) && call.Arguments.Count == 1)
        {
            return JgsBuiltins.Lookup(callee, Evaluate(call.Arguments[0], env), call.Line, call.Column);
        }

        // F(xq, yq) on an interpolant reads the field it stands for (M129). It arrives here for the
        // same reason a Map lookup does — a name followed by parentheses parses as a call until
        // something says otherwise — and it has to be asked before the struct subscript below,
        // because an interpolant is a struct and F(1) would otherwise pick a struct out of it.
        if (JgsBuiltins.IsInterpolant(callee) && call.Arguments.Count > 0)
        {
            return JgsBuiltins.CallInterpolant(callee, EvaluateAll(call.Arguments, env), call.Line, call.Column);
        }

        // S(k) on a struct is a subscript, not a call (M65) — it arrives here for the same reason a
        // Map lookup does: a name followed by parentheses parses as a call until something says
        // otherwise. Before M65 nothing did, so S(2).a on a struct array reported it was not a
        // function.
        if (callee.Type == JgsType.Struct && call.Arguments.Count > 0)
        {
            return IndexStruct(callee, call.Arguments, call, env);
        }

        // G() of an empty function handle is G (open item 388, ADR 0413, probe p12f1).
        if (Dialect.IsMatlab && call.Arguments.Count == 0 && JgsBuiltins.IsEmptyFunctionHandle(callee))
        {
            return callee;
        }

        // S(i, j) on a sparse matrix is a subscript, arriving here for the same reason a struct array
        // and a keyed collection do: parentheses after a name read as a call until something says
        // otherwise, and until M66 nothing said so for sparse.
        if (JgsBuiltins.IsSparseSubscript(callee) && call.Arguments.Count > 0)
        {
            (int sparseRows, int sparseCols) = callee.SparseExtent; // real or complex (open item 298)
            int[] extents = SubscriptExtents([sparseRows, sparseCols], call.Arguments.Count);
            var indices = new JgsValue[call.Arguments.Count];
            for (int i = 0; i < indices.Length; i++)
            {
                JgsValue? index = EvaluateIndexArgument(call.Arguments[i], extents, i, env);
                indices[i] = index ?? JgsMatrix.FromColumnMajor(
                    AllPicks(extents[i]).Select(n => (double)(n + Dialect.IndexBase)).ToArray(), extents[i], 1);
            }
            return JgsBuiltins.SparseSubscript(callee, indices, Dialect, call.Line, call.Column);
        }

        // m(1) on a .NET object: R2025b refuses a paren index on one that has no indexer of its own,
        // and m() is the object itself (ADR 0174).
        if (callee.Type == JgsType.External)
        {
            // f(k) on the row serialportfind answers, in the JGS dialect: one whole number, as it
            // was before the row became an object array (ADR 0197; the JGS dialect is frozen).
            if (!Dialect.IsMatlab && callee.AsExternal is Devices.DeviceArray row)
            {
                return JgsBuiltins.DeviceArrayIndex(row, EvaluateAll(call.Arguments, env), call.Line, call.Column);
            }

            // a(i, …) on a midimsg or device object array: the elements picked (stage D10b, open item 36).
            if (callee.AsExternal is IJgsExternalArray objects)
            {
                return ExternalArrayRead(objects, callee, call.Arguments, call, env);
            }

            // arr(i) on a .NET array: its element, 1-based, end refused (ADR 0177).
            if (callee.AsExternal is NetObject { Target: Array array } netArray)
            {
                return Net.NetArrays.Read(netArray, array, NetSubscripts(call.Arguments, call, env), Dialect.IndexBase, NetTypes, call.Line, call.Column);
            }

            // s([1 1]) on one device object indexes it as the 1-by-1 array it is, a([1 1]) being
            // 1-by-2 of the same handle (probe_dev_arrays2, scalar_index_twice); in the JGS dialect
            // s(1) stays itself and nothing else indexes it.
            if (callee.AsExternal is Devices.DeviceObject one && call.Arguments.Count > 0)
            {
                if (Dialect.IsMatlab)
                {
                    return ExternalArrayRead(Devices.DeviceArray.Over(one), callee, call.Arguments, call, env);
                }

                if (EvaluateAll(call.Arguments, env).All(static i => i.Type is JgsType.Number or JgsType.Bool && i.AsNumber == 1))
                {
                    return callee;
                }
            }

            // d(x) on a .NET delegate: its Invoke, u() included (ADR 0178, probe5b).
            if (callee.AsExternal is NetObject { Target: Delegate } netDelegate)
            {
                return Net.NetInvoke.Call(netDelegate.Type, "Invoke", netDelegate, EvaluateAll(call.Arguments, env), 1,
                    call.Line, call.Column, NetTypes)[0];
            }

            if (call.Arguments.Count == 0)
            {
                return callee;
            }

            throw new JgsRuntimeException(call.Line, call.Column, "MATLAB:NET:UnsupportedIndexingCustom",
                $"Array indexing is not supported for objects of class '{callee.AsExternal.ClassName}'.");
        }

        // obj(1), obj(1, 1), obj(end), obj(:) and obj() on one object are that object, as on any
        // one-element array (U12: the property probe's h(1) on a uistyle); a(2) and a(1:2) on an
        // array of objects pick its elements (open item 65).
        if (callee.Type == JgsType.Object)
        {
            return IndexObject(callee, call, env);
        }

        if (callee.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(call.Line, call.Column, $"Cannot call a {callee.TypeName}; it is not a function.");
        }

        JgsValue[] arguments = EvaluateAll(call.Arguments, env);

        // One output is asked for here, and a callee with none refuses after its arguments ran
        // (V9.3). inputname reports the caller's variable name for an argument, so the call
        // expression has to reach the frame the call creates. Handing over the node itself costs
        // one field write — building a list of names here would cost an allocation on every call
        // in the language.
        IJgsCallable target = callee.AsCallable;
        if (Dialect.IsMatlab)
        {
            JgsOutputDemand.Refuse(target, 1, call.Line, call.Column);
        }

        SetPendingCall(target, call, receiver: target is BoundMethod && call.Callee is MemberExpr member ? member.Target : null);
        return CallHeld(target, arguments, call.Line, call.Column);
    }

    /// <summary>
    /// The one index read shared by <c>a[…]</c> and <c>a(…)</c>: one subscript indexes linearly
    /// (column-major over a matrix, ADR 0043), two name a row and a column. An image takes two or
    /// three. A string takes one.
    /// </summary>
    /// <summary>
    /// The one-by-one array a scalar is, kept in whatever numeric class the scalar was in so that
    /// <c>class(x(1))</c> answers what <c>class(x)</c> does.
    /// </summary>
    private static JgsValue OneElementArray(JgsValue scalar)
    {
        JgsValue array = JgsNumericClasses.Stamp(JgsValue.Array([scalar]), scalar.NumericClass);
        JgsValue grown = scalar.TimeTag is { } time ? array.MarkTime(time) : array; // a lone datetime grows as one (V6)
        return scalar.CategoricalTag is { } categories ? grown.MarkCategorical(categories) : grown; // and a lone categorical (open item 115)
    }

    /// <summary>
    /// Whether a value is a lone sample that a subscript reads out of as though it were the
    /// one-by-one array it is: a number, a logical, or a complex.
    /// </summary>
    /// <remarks>
    /// The complex arm arrived last. A complex <em>array</em> had always indexed, and every real
    /// scalar had always indexed, but a complex scalar fell past both tests to the arm that reports
    /// the value is not a function — so <c>z(1)</c> and the idiomatic flatten <c>z(:)</c> were
    /// refused for the one shape in between, and every verb that can answer a one-by-one complex
    /// (<c>roots([1 1i])</c>, <c>eig</c> of a one-by-one, <c>polyval</c> at a complex point) handed
    /// back something the next line could not subscript.
    /// </remarks>
    private static bool IsIndexableScalar(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex;

    private JgsValue IndexInto(JgsValue target, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        // a[i] on a .NET array in JGS: its element, from the dialect's first index (ADR 0177).
        if (target.AsExternalOrNull() is NetObject { Target: Array array } netArray)
        {
            return Net.NetArrays.Read(netArray, array, NetSubscripts(subscripts, at, env), Dialect.IndexBase, NetTypes, at.Line, at.Column);
        }

        // A selection out of a uint8 array is still uint8 (M47). The samples are already inside the
        // class, so stamping the wrapper the read produced costs nothing but keeps class(x(1)) right.
        if (target.NumericClass != JgsNumericClass.Double)
        {
            return JgsNumericClasses.Stamp(IndexIntoCore(target, subscripts, at, env), target.NumericClass);
        }

        // A selection out of a string array is a string array (M63), for the same reason: s(2) is
        // MATLAB's 1-by-1 string, not the char row inside it. Without this, indexing would quietly
        // demote every element the first time a script reached for one.
        if (target.IsStringArray)
        {
            JgsValue picked = IndexIntoCore(target, subscripts, at, env);
            return picked.Type == JgsType.String ? JgsValue.StringScalar(picked.AsString)
                : picked.Type == JgsType.Array && !picked.IsStringArray ? picked.MarkStringArray()
                : picked;
        }

        // A selection out of a char matrix is char (M105), and this one line is the whole of what
        // indexing needed: the shape, the gather and the bounds are the numeric array machinery,
        // because a char matrix *is* a numeric array of code points. All that a plain read loses is
        // that the codes are characters.
        if (target.IsCharMatrix)
        {
            return JgsBuiltins.WrapCharMatrix(IndexIntoCore(target, subscripts, at, env));
        }

        // A char row read with a row and a column, v(1, :) or v(:, 2), is read as the 1-by-N char
        // matrix it is (U9b): it fell through to the one-subscript refusal before.
        if (target.Type == JgsType.String && subscripts.Count >= 2)
        {
            return JgsBuiltins.WrapCharMatrix(IndexIntoCore(JgsValue.CharMatrix([target.AsString]), subscripts, at, env));
        }

        // A subscript into a keyed collection is a key, not a position (M64), so it resolves before
        // every positional reading below.
        if (IsKeyedRead(target))
        {
            if (subscripts.Count != 1)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    "A keyed collection takes one subscript: the key.");
            }

            return JgsBuiltins.Lookup(target, Evaluate(subscripts[0], env), at.Line, at.Column);
        }

        // A selection out of a datetime is a datetime (M64). The milliseconds the read picked out are
        // already right; what a plain read loses is only that they are a time, which is the one thing
        // the value was for.
        if (target.TimeTag is JgsTimeTag time)
        {
            return JgsBuiltins.WrapTime(IndexIntoCore(target, subscripts, at, env), time);
        }

        // A selection out of a categorical is a categorical over the same categories (open item 115).
        if (target.CategoricalTag is { } categories)
        {
            return JgsCategorical.Wrap(IndexIntoCore(target, subscripts, at, env), categories);
        }

        return IndexIntoCore(target, subscripts, at, env);
    }

    /// <summary>
    /// Whether a subscript into <paramref name="target"/> is a keyed lookup rather than a position
    /// (M64). A collection's subscript is its key, which is why the two cannot both be tried.
    /// </summary>
    private static bool IsKeyedRead(JgsValue target) => JgsBuiltins.IsKeyedCollection(target);

    private JgsValue IndexIntoCore(JgsValue target, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        if (target.Type == JgsType.Image)
        {
            return IndexImage(target, subscripts, at, env);
        }

        // S(k) picks elements out of a struct array (M65) — and out of a scalar struct, which is the
        // 1-by-1 case, so S(1) works on one the way MATLAB says it does.
        if (target.Type == JgsType.Struct)
        {
            return IndexStruct(target, subscripts, at, env);
        }

        if (subscripts.Count == 2 && target.Type == JgsType.Array)
        {
            return IndexTwoSubscripts(target, subscripts, at, env);
        }

        if (subscripts.Count > 2 && target.Type == JgsType.Array)
        {
            return IndexNSubscripts(target, subscripts, at, env);
        }

        if (subscripts.Count != 1)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Indexing a {target.TypeName} takes one subscript (an index, an index array, or a mask) or two (a row and a column).");
        }

        int length = target.Type == JgsType.String ? target.AsString.Length : target.ArrayLength;

        // x(a:s:b) on a packed array is a copy when the run can be proved (ADR 0159); the proof
        // failing hands the same evaluated bounds to the general gather below.
        // An N-D array's pages are kept in MATLAB code by the general gather (open item 384, ADR 0417).
        if (JgsAffineIndex.Enabled && target.IsPacked && subscripts[0] is RangeExpr affineRange && !(target.IsNd && Dialect.IsMatlab))
        {
            SubscriptSlot slot = EvaluateSlot(affineRange, [length], 0, env);
            return slot.IsAffine
                ? AffineGather(target, slot.Selector)
                : GatherOrIndex(target, slot.Index!, at.Line, at.Column);
        }

        JgsValue? index = EvaluateIndexArgument(subscripts[0], length, env);
        if (index is null)
        {
            // x(:) — every element, in storage order, as a column. MATLAB's one reliable way to
            // flatten, and for a shaped value it is a buffer clone rather than a gather.
            if (target.Type == JgsType.String)
            {
                // A JGS string is one value; a MATLAB char row is a row of characters, and (:) makes
                // it the column of them, as for any other row ('abc'(:) is 3-by-1).
                string text = target.AsString;
                return Dialect.IsMatlab && text.Length > 1 && !target.IsStringArray
                    ? JgsValue.CharMatrix([.. text.Select(static c => c.ToString())])
                    : target;
            }

            // A packed array in the MATLAB dialect is shared rather than copied (I6, ADR 0327): the
            // column is a second holder of the buffer, and whichever of the two is written first
            // takes its own copy then. Growth slack is storage the wrapper lays out itself, so an
            // array holding any is still cloned.
            bool shares = target.IsPacked && JgsOwnership.Enabled && JgsOwnership.ShareWholeColon
                && Dialect.CopyOnAssign && !target.HasGrowthCapacity;
            JgsValue all = shares ? JgsValue.SharedFlat(target)
                : target.IsPacked ? PackedOps.Clone(target, _cancelCheck)
                : target.IsPackedComplex ? PackedOps.CloneComplex(target, _cancelCheck)
                : JgsValue.Array((JgsValue[])target.AsArray.Clone());

            // != 1 rather than > 1: an empty flattens to a column too, so [](:) is 0-by-1 and not the
            // 1-by-0 row the clone came out as (M96b). A single element is already 1-by-1.
            if (all.ArrayLength != 1)
            {
                all.Reshape(all.ArrayLength, 1);
            }

            return all;
        }

        return GatherOrIndex(target, index, at.Line, at.Column);
    }

    /// <summary>
    /// <c>A(i, j)</c>: two scalars select an element, and any range, vector, mask or ':' in either
    /// slot selects the submatrix they name, with the shape that implies.
    /// </summary>
    private JgsValue IndexTwoSubscripts(JgsValue target, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        int rows = JgsMatrix.RowCount(target);
        int cols = JgsMatrix.ColCount(target);
        int[] extents = [rows, cols];

        SubscriptSlot rowSlot = EvaluateSlot(subscripts[0], extents, 0, env);
        SubscriptSlot colSlot = EvaluateSlot(subscripts[1], extents, 1, env);

        // M(k, :), M(:, a:b), M(a:b, c:d) on a packed matrix: a block copy per column when both
        // slots are proved affine runs (ADR 0159); one element is the element, as below.
        if (JgsAffineIndex.Enabled && target.IsPacked && rowSlot.IsAffine && colSlot.IsAffine)
        {
            if (rowSlot.Selector.Count == 1 && colSlot.Selector.Count == 1)
            {
                return JgsMatrix.At(target, rowSlot.Selector.Start, colSlot.Selector.Start);
            }

            return AffineGather(target, rows, rowSlot.Selector, colSlot.Selector);
        }

        bool rowScalar = rowSlot.Scalar;
        bool colScalar = colSlot.Scalar;
        int[] rowPicks = rowSlot.IsAffine ? rowSlot.Selector.Picks() : SubscriptPicks(rowSlot.Index, rows, "row", at);
        int[] colPicks = colSlot.IsAffine ? colSlot.Selector.Picks() : SubscriptPicks(colSlot.Index, cols, "column", at);

        if (rowScalar && colScalar)
        {
            return JgsMatrix.At(target, rowPicks[0], colPicks[0]);
        }

        if (TryPickGather(target, rows, rowPicks, colPicks, out JgsValue gathered))
        {
            return gathered;
        }

        return JgsMatrix.BuildValues(rowPicks.Length, colPicks.Length,
            (r, c) => JgsMatrix.At(target, rowPicks[r], colPicks[c]));
    }

    /// <summary>
    /// <c>A(i, j, k, …)</c>: three or more subscripts over an array. With as many subscripts as
    /// dimensions each addresses its own; with fewer, the trailing dimensions fold into the last
    /// subscript (MATLAB's rule); subscripts past the rank must be 1. The result's shape is the
    /// per-dimension pick counts, trailing singletons trimmed.
    /// </summary>
    private JgsValue IndexNSubscripts(JgsValue target, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        int count = subscripts.Count;
        int[] extents = SubscriptExtents(JgsMatrix.DimsOf(target), count);

        var picks = new int[count][];
        bool scalar = true;
        for (int i = 0; i < count; i++)
        {
            JgsValue? index = EvaluateIndexArgument(subscripts[i], extents, i, env);
            scalar &= index is { Type: not JgsType.Array };
            picks[i] = SubscriptPicks(index, extents[i], $"dimension-{i + 1}", at);
        }

        var strides = new int[count];
        int stride = 1;
        for (int i = 0; i < count; i++)
        {
            strides[i] = stride;
            stride *= extents[i];
        }

        if (scalar)
        {
            int slot = 0;
            for (int i = 0; i < count; i++)
            {
                slot += picks[i][0] * strides[i];
            }

            return target.ElementAt(slot);
        }

        var resultDims = new int[count];
        long total = 1;
        for (int i = 0; i < count; i++)
        {
            resultDims[i] = picks[i].Length;
            total *= picks[i].Length;
        }

        var elements = new JgsValue[total];
        var counter = new int[count]; // odometer over the result, column-major
        for (long n = 0; n < total; n++)
        {
            int slot = 0;
            for (int d = 0; d < count; d++)
            {
                slot += picks[d][counter[d]] * strides[d];
            }

            elements[n] = target.ElementAt(slot);
            for (int d = 0; d < count; d++)
            {
                if (++counter[d] < resultDims[d])
                {
                    break;
                }

                counter[d] = 0;
            }
        }

        JgsValue result = JgsMatrix.FromElements(elements, 1, elements.Length);
        result.ReshapeDims(resultDims);
        return result;
    }

    /// <summary>
    /// The extent each of <paramref name="count"/> subscripts indexes over: the matching dimension,
    /// with trailing dimensions folded into the last subscript when there are fewer subscripts than
    /// dimensions, and 1 beyond the array's rank.
    /// </summary>
    private static int[] SubscriptExtents(int[] dims, int count)
    {
        var extents = new int[count];
        for (int i = 0; i < count; i++)
        {
            extents[i] = i < dims.Length ? dims[i] : 1;
        }

        if (count < dims.Length)
        {
            long fold = 1;
            for (int i = count - 1; i < dims.Length; i++)
            {
                fold *= dims[i];
            }

            extents[count - 1] = (int)fold;
        }

        return extents;
    }

    /// <summary>
    /// <c>A(i, j, k, …) = v</c> for three or more subscripts: a scalar right-hand side fills the
    /// selection, an array must match its element count. Growth preserves existing coordinates.
    /// </summary>
    private JgsValue AssignNSubscripts(
        Expr target, IReadOnlyList<Expr> subscripts, TokenType op, JgsValue rhs, Node at, JgsEnvironment env,
        ref ScopeHolds holds)
    {
        JgsValue callee = EvaluateForWrite(target, env);

        // s(i, j, k) = t on a struct array (open item 286, ADR 0354).
        if (IsStructGridWrite(callee, rhs, op))
        {
            return AssignStructByStandIn(target, callee, subscripts, rhs, at, env);
        }

        if (callee.Type is JgsType.Number or JgsType.Bool or JgsType.Complex)
        {
            if (target is not VariableExpr)
            {
                return AssignIntoScalarEntry(target, callee, subscripts, op, rhs, at, env);
            }

            callee = Stored(target, OneElementArray(callee), at, env);
        }

        if (callee.Type == JgsType.Sparse)
        {
            return AssignIntoSparse(target, callee, subscripts, op, rhs, at, env);
        }

        // A sparse right-hand side written into anything else goes in as the values it stands for.
        if (rhs.Type == JgsType.Sparse)
        {
            rhs = JgsBuiltins.SparseDense(rhs); // complex, logical or single (open item 331)
        }

        if (callee.Type == JgsType.Cell)
        {
            return AssignIntoCellParen(target, callee, subscripts, op, rhs, at, env, ref holds);
        }

        // x = 'ab'; x(1, 2, 2) = 'c' takes the char row into a third dimension (V6, #53).
        if (Dialect.IsMatlab && callee.Type == JgsType.String && op == TokenType.Assign)
        {
            return AssignIntoCharRowAsMatrix(target, callee.AsString, subscripts, rhs, at, env);
        }

        if (callee.Type != JgsType.Array)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Cannot assign by index into a {callee.TypeName}; only arrays support element assignment.");
        }

        if (op == TokenType.Assign && IsDeletion(rhs))
        {
            return DeleteNdSlices(target, callee, subscripts, at, env);
        }

        if (op == TokenType.Assign)
        {
            rhs = ReconcileWrittenValue(callee, rhs, at);
        }

        int count = subscripts.Count;
        int[] extents = SubscriptExtents(JgsMatrix.DimsOf(callee), count);
        int[] grownExtents = (int[])extents.Clone();
        int[] rhsExtents = SubscriptExtents(JgsMatrix.DimsOf(rhs), count);

        // A ':' on an empty target takes its extent from the right side. A lone one takes as many
        // as the right side has over what the other subscripts select (A = []; A(:, 1, 2) = 1:5 is
        // 5-by-1-by-2); several take the right side's extents in turn. So the other subscripts are
        // counted first.
        var picks = new int[count][];
        var colons = new bool[count];
        bool emptyTarget = callee.ArrayLength == 0;
        long others = 1;
        for (int i = 0; i < count; i++)
        {
            JgsValue? index = EvaluateIndexArgument(subscripts[i], extents, i, env);
            HoldOverlap(callee, ref rhs, index, null, ref holds); // M10
            colons[i] = index is null;
            if (index is null && emptyTarget)
            {
                continue;
            }

            picks[i] = WritePicks(index, extents[i], at, i + 1);
            others *= picks[i].Length;
        }

        int? lone = emptyTarget && colons.Count(c => c) == 1
            ? LoneColonLength(rhs.Type == JgsType.Array ? rhs.ArrayLength : 1, others)
            : null;
        int rhsDimension = 0;
        for (int i = 0; i < count; i++)
        {
            picks[i] ??= AllPicks(lone ?? rhsExtents[Math.Min(rhsDimension, rhsExtents.Length - 1)]);
            if (colons[i] || picks[i].Length != 1) rhsDimension++;
            grownExtents[i] = Math.Max(extents[i], Highest(picks[i]) + 1);
        }

        var strides = new int[count];
        int stride = 1;
        for (int i = 0; i < count; i++)
        {
            strides[i] = stride;
            stride = checked(stride * grownExtents[i]);
        }

        long wanted = 1;
        foreach (int[] pick in picks)
        {
            wanted *= pick.Length;
        }

        bool scalarRhs = rhs.Type is not JgsType.Array || rhs.ArrayLength == 1;
        if (!scalarRhs && Dialect.IsMatlab)
        {
            // The right side fits the block by its extents (open item 285, ADR 0354).
            RefuseMisfit(System.Array.ConvertAll(picks, static p => p.Length), WrittenDims(rhs),
                emptyTarget && IsShapelessTarget(callee), at);
        }
        else if (!scalarRhs && rhs.ArrayLength != wanted)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Cannot assign {rhs.ArrayLength} values into a selection of {wanted} element(s).");
        }

        if (!extents.SequenceEqual(grownExtents) && wanted > 0)
        {
            var elements = new JgsValue[stride];
            System.Array.Fill(elements, GrowthFill(callee));
            for (int n = 0; n < callee.ArrayLength; n++)
            {
                int rest = n, slot = 0;
                for (int d = 0; d < count; d++)
                {
                    slot += (rest % extents[d]) * strides[d];
                    rest /= extents[d];
                }
                elements[slot] = callee.ElementAt(n);
            }
            // V6 (#52): every tag the target wears goes on to the grown array, not its numeric
            // class alone - a string array grown into a third dimension is still one.
            callee = CarryNdTags(callee, JgsMatrix.FromElements(elements, 1, elements.Length));
            callee.ReshapeDims(grownExtents);
            callee = Stored(target, callee, at, env);
        }

        var counter = new int[count];
        for (long n = 0; n < wanted; n++)
        {
            int slot = 0;
            for (int d = 0; d < count; d++)
            {
                slot += picks[d][counter[d]] * strides[d];
            }

            JgsValue source = rhs.Type == JgsType.Array ? rhs.ElementAt(scalarRhs ? 0 : (int)n) : rhs;
            JgsValue stored = op == TokenType.Assign
                ? source
                : ApplyBinary(UnderlyingOp(op), callee.ElementAt(slot), source, at);
            WriteElement(callee, slot, stored);

            for (int d = 0; d < count; d++)
            {
                if (++counter[d] < picks[d].Length)
                {
                    break;
                }

                counter[d] = 0;
            }
        }

        return rhs;
    }

    /// <summary>
    /// <c>A(:, :, k) = []</c> (V6): removes whole slices along the one dimension whose subscript is
    /// not a colon, and keeps every tag the array wears — a uint8 volume with a page deleted is a
    /// uint8 volume, a string array a string array.
    /// </summary>
    private JgsValue DeleteNdSlices(
        Expr target, JgsValue current, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        int count = subscripts.Count;
        int[] extents = SubscriptExtents(JgsMatrix.DimsOf(current), count);
        int along = -1;
        int[] drop = [];
        for (int i = 0; i < count; i++)
        {
            JgsValue? index = EvaluateIndexArgument(subscripts[i], extents, i, env);
            if (index is null)
            {
                continue;
            }

            RefuseNonPositive(index, i + 1, at);
            if (along >= 0)
            {
                throw Dialect.IsMatlab
                    ? NullAssignmentOneNonColon(at) // with R2025b's identifier (ADR 0354)
                    : new JgsRuntimeException(at.Line, at.Column, "A null assignment can have only one non-colon index.");
            }

            RefuseDeletionPastEnd(index, extents[i], at);
            along = i;
            drop = ComputePicks(AsIndexArray(index), extents[i], "dimension", at.Line, at.Column);
        }

        if (along < 0)
        {
            return DeleteEverything(target, current, at, env);
        }

        int[] kept = Remaining(extents[along], new HashSet<int>(drop));
        int[] shrunk = (int[])extents.Clone();
        shrunk[along] = kept.Length;
        int total = 1;
        foreach (int extent in shrunk)
        {
            total = checked(total * extent);
        }

        var elements = new JgsValue[total];
        var position = new int[count];
        for (int n = 0; n < total; n++)
        {
            int slot = 0, stride = 1;
            for (int d = 0; d < count; d++)
            {
                slot += (d == along ? kept[position[d]] : position[d]) * stride;
                stride *= extents[d];
            }

            elements[n] = current.ElementAt(slot);
            for (int d = 0; d < count; d++)
            {
                if (++position[d] < shrunk[d])
                {
                    break;
                }

                position[d] = 0;
            }
        }

        JgsValue rebuilt = CarryNdTags(current, JgsMatrix.FromElements(elements, 1, elements.Length));
        rebuilt.ReshapeDims(shrunk);
        StoreBack(target, rebuilt, at, env);
        return rebuilt;
    }

    /// <summary>
    /// One subscript slot resolved to 0-based positions along its dimension: null is ':', a scalar
    /// is a single position, and an array is a mask or a list of indices.
    /// </summary>
    private int[] SubscriptPicks(JgsValue? index, int extent, string dimension, Node at)
    {
        // A refusal names the subscript's position, as R2025b's does (open item 79).
        int saved = PackedOps.SubscriptPosition;
        PackedOps.SubscriptPosition = dimension switch
        {
            "row" => 1,
            "column" => 2,
            _ when dimension.StartsWith("dimension-", StringComparison.Ordinal)
                && int.TryParse(dimension.AsSpan("dimension-".Length), out int k) => k,
            _ => saved,
        };
        try
        {
            return index switch
            {
                null => AllPicks(extent),
                { Type: JgsType.Array } => ComputePicks(index, extent, dimension, at.Line, at.Column),
                _ => [ToIndex(index, extent, at.Line, at.Column)],
            };
        }
        finally
        {
            PackedOps.SubscriptPosition = saved;
        }
    }

    /// <summary>
    /// Reads from an image value: <c>img(r, c)</c>, <c>img(r, c, ch)</c>, or any of those with a range,
    /// a mask or <c>:</c> in a slot — in the dialect's own index base and its own intensity scale.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The index base and the scale were both wrong for MATLAB before M46. Subscripts ignored
    /// <see cref="Dialect"/> entirely, so a <c>.m</c> script's <c>img(1, 1)</c> quietly read the pixel
    /// diagonally in from the corner; and the sample came back in [0, 1] where MATLAB reports a
    /// <c>uint8</c> picture's pixels as 0–255. JGS keeps 0-based subscripts (ADR 0028) and its
    /// documented [0, 1] samples.
    /// </para>
    /// <para>
    /// Slicing (M46 wave L) is the third of those. Every subscript slot was required to be a single
    /// number, so <c>BW(:, 19:22)</c> on a mask that an imaging builtin had just returned was an
    /// error — while the same expression on the matrix that produced it worked. A picture and a
    /// matrix are the same thing under a subscript, so the slots now go through the ordinary
    /// <see cref="SubscriptPicks"/> path and a selection wider than one sample comes back as a
    /// matrix rather than a number.
    /// </para>
    /// </remarks>
    private JgsValue IndexImage(JgsValue callee, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        JGraph.Imaging.ImageBuffer image = callee.AsImage;

        // img(:) — every sample as a column, in MATLAB's column-major order. This is how a script
        // reduces over a whole picture (`sum(BW(:))`, `max(I(:))`), and without it the imaging
        // builtins that return a mask would be unusable in the idiom they exist to serve.
        if (subscripts.Count == 1 && EvaluateIndexArgument(subscripts[0], SampleCountOf(image), env) is null)
        {
            return FlattenImage(image);
        }

        if (subscripts.Count is not (2 or 3))
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "Index an image with img(row, col) for grayscale, img(row, col, channel) for colour, " +
                "or img(:) for every sample as a column.");
        }

        int[] extents = subscripts.Count == 3
            ? [image.Height, image.Width, image.Channels]
            : [image.Height, image.Width];

        int[] rows = SubscriptPicks(
            EvaluateIndexArgument(subscripts[0], extents, 0, env), image.Height, "image row", at);
        int[] cols = SubscriptPicks(
            EvaluateIndexArgument(subscripts[1], extents, 1, env), image.Width, "image column", at);
        int[] channels;
        if (subscripts.Count == 3)
        {
            channels = SubscriptPicks(
                EvaluateIndexArgument(subscripts[2], extents, 2, env), image.Channels, "image channel", at);
        }
        else if (image.Channels == 1)
        {
            channels = [0];
        }
        else
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"This image has {image.Channels} channels; read it with img(row, col, channel).");
        }

        if (rows.Length == 1 && cols.Length == 1 && channels.Length == 1)
        {
            double sample = image[rows[0], cols[0], channels[0]];
            GC.KeepAlive(image);
            return JgsValue.Number(Dialect.IsMatlab ? image.Class.ToNative(sample) : sample);
        }

        return SliceImage(image, rows, cols, channels);
    }

    /// <summary>
    /// A rectangular selection out of an image, laid out column-major as an ordinary numeric array —
    /// two-dimensional when one channel was picked, three when several were, which is the shape the
    /// rest of the imaging surface already reads.
    /// </summary>
    private JgsValue SliceImage(JGraph.Imaging.ImageBuffer image, int[] rows, int[] cols, int[] channels)
    {
        var flat = new double[(long)rows.Length * cols.Length * channels.Length];
        int k = 0;
        foreach (int ch in channels)
        {
            foreach (int c in cols)
            {
                foreach (int r in rows)
                {
                    double sample = image[r, c, ch];
                    flat[k++] = Dialect.IsMatlab ? image.Class.ToNative(sample) : sample;
                }
            }
        }

        GC.KeepAlive(image);
        int[] dims = channels.Length == 1
            ? [rows.Length, cols.Length]
            : [rows.Length, cols.Length, channels.Length];
        return JgsMatrix.FromColumnMajorDims(flat, dims);
    }

    private static int SampleCountOf(JGraph.Imaging.ImageBuffer image) =>
        (int)Math.Min(int.MaxValue, image.SampleCount);

    /// <summary>
    /// <c>img(:)</c> as a column vector. Storage here is row-major and interleaved, so the walk is
    /// written out rather than copied: MATLAB reads down each column of each colour plane in turn.
    /// </summary>
    private JgsValue FlattenImage(JGraph.Imaging.ImageBuffer image)
    {
        var flat = new double[SampleCountOf(image)];
        int k = 0;
        for (int ch = 0; ch < image.Channels; ch++)
        {
            for (int c = 0; c < image.Width; c++)
            {
                for (int r = 0; r < image.Height; r++)
                {
                    double sample = image[r, c, ch];
                    flat[k++] = Dialect.IsMatlab ? image.Class.ToNative(sample) : sample;
                }
            }
        }

        GC.KeepAlive(image);
        JgsValue column = NumbersOf(flat);
        if (flat.Length > 1)
        {
            column.Reshape(flat.Length, 1);
        }

        return column;
    }

    /// <summary>
    /// Evaluates a paren-index argument with <c>end</c> bound to <paramref name="targetLength"/>.
    /// Returns null for a lone ':' (select everything).
    /// </summary>
    private JgsValue? EvaluateIndexArgument(Expr argument, int targetLength, JgsEnvironment env) =>
        EvaluateIndexArgument(argument, [targetLength], 0, env);

    /// <summary>
    /// Evaluates one subscript with <c>end</c> bound to the extent of the slot it occupies.
    /// Returns null for a lone ':' (select everything along this dimension).
    /// </summary>
    private JgsValue? EvaluateIndexArgument(Expr argument, int[] extents, int slot, JgsEnvironment env) =>
        EvaluateIndexArgument(argument, new IndexContext(extents, null, slot), env);

    /// <summary>
    /// Evaluates one subscript with <c>end</c> bound to extents read only when an <c>end</c> is
    /// reached, in its place among the subscript's other parts (V6, #147).
    /// </summary>
    private JgsValue? EvaluateIndexArgument(Expr argument, Func<int[]> extents, int slot, JgsEnvironment env) =>
        EvaluateIndexArgument(argument, new IndexContext(null, extents, slot), env);

    private JgsValue? EvaluateIndexArgument(Expr argument, IndexContext context, JgsEnvironment env, bool named = false)
    {
        if (argument is AllExpr)
        {
            return null;
        }

        _indexContext.Add(context);
        try
        {
            // A colon with a fractional operand rounds, with R2025b's warning (open item 8).
            if (argument is RangeExpr range && Dialect.IsMatlab)
            {
                JgsValue startValue = Evaluate(range.Start, env);
                JgsValue stepValue = range.Step is null ? JgsValue.Number(1) : Evaluate(range.Step, env);
                JgsValue stopValue = Evaluate(range.Stop, env);
                JgsValue built = RoundedIndexRange(range, startValue, stepValue, stopValue)
                    ?? RangeFromValues(range, startValue, stepValue, stopValue);
                return !named && IsColonText(built) ? PositionalIndex(built, range) : built; // x('a':'c') (open item 320)
            }

            // A lone true or false is a one-element mask, as MATLAB reads it: x(true) is x(1) and
            // x(false) is empty (ADR 0174 met it in ix_flat, whose filter of one line is a scalar).
            JgsValue index = Evaluate(argument, env);
            if (!Dialect.IsMatlab)
            {
                return index;
            }

            // The char ':' is the colon, as in A(idx{:}) with idx = {2, ':'} (open item 98).
            if (index.Type == JgsType.String && !index.IsStringArray && index.AsString == ":")
            {
                return null;
            }

            // A sparse subscript is the value it stands for: x(S(2, 2)) a position, x(S > 1) a mask
            // (open item 331, ADR 0369).
            if (index.Type == JgsType.Sparse)
            {
                index = JgsBuiltins.SparseDense(index);
            }

            return index.Type == JgsType.Bool ? JgsValue.Shaped([index], 1, 1, JgsPackedKind.Bool)
                : named ? index
                : PositionalIndex(index, argument); // a char is its codes, a string or a cell refused (ADR 0354)
        }
        finally
        {
            _indexContext.RemoveAt(_indexContext.Count - 1);
        }
    }

    /// <summary>
    /// Resolves <c>target[index]</c> / <c>target(index)</c> for an array or string target: a scalar
    /// number selects one element; an all-bool array is a mask (must match the target's length); an
    /// all-number array gathers by index. Both spellings are 0-based (ADR 0028). Gathering a string
    /// yields a string.
    /// </summary>
    private JgsValue GatherOrIndex(JgsValue target, JgsValue index, int line, int column) =>
        target.Type == JgsType.String || index.Type != JgsType.Array && index.Type != JgsType.Bool
            ? GatherOrIndexCore(target, index, line, column)
            : MatlabLinearPickShape(GatherOrIndexCore(target, index, line, column), target, index); // open item 384, ADR 0417

    private JgsValue GatherOrIndexCore(JgsValue target, JgsValue index, int line, int column)
    {
        bool isString = target.Type == JgsType.String;
        int length = isString ? target.AsString.Length : target.ArrayLength;

        if (index.Type != JgsType.Array)
        {
            int single = ToIndex(index, length, line, column);
            return isString ? JgsValue.Str(target.AsString[single].ToString()) : target.ElementAt(single);
        }

        if (!isString && PackedOps.TryMaskGather(target, index, out JgsValue compacted))
        {
            return OrientGather(compacted, target, index);
        }

        int[] picks = ComputePicks(index, length, target.TypeName, line, column);
        if (isString)
        {
            // Nothing picked from a char row is the 1-by-0 char: the row's orientation wins, as for
            // any vector, and only a 0-by-0 index ([]) gives the 0-by-0 '' (open item 31, measured).
            if (picks.Length == 0 && Dialect.IsMatlab && !target.IsStringArray && !(index.Rows == 0 && index.Cols == 0))
            {
                return JgsValue.CharMatrix([string.Empty]);
            }

            var sb = new StringBuilder(picks.Length);
            foreach (int i in picks)
            {
                sb.Append(target.AsString[i]);
            }

            return JgsValue.Str(sb.ToString());
        }

        if (target.IsPacked)
        {
            return OrientGather(PackedOps.Gather(target, picks), target, index); // same packed kind
        }

        if (target.IsPackedComplex)
        {
            return OrientGather(PackedOps.GatherComplex(target, picks), target, index);
        }

        var gathered = new JgsValue[picks.Length];
        for (int i = 0; i < gathered.Length; i++)
        {
            gathered[i] = target.AsArray[picks[i]];
        }

        return OrientGather(JgsValue.Array(gathered), target, index);
    }

    /// <summary>
    /// MATLAB's shape rule for linear indexing. When the target and the index are both vectors the
    /// target's own orientation wins, which is what keeps <c>v(1:3)</c> looking like <c>v</c>.
    /// Otherwise the result takes the index's shape — except for a logical mask, which always
    /// gathers into a column, since the elements it picked out are scattered rather than laid out.
    /// </summary>
    private static JgsValue OrientGather(JgsValue result, JgsValue target, JgsValue index) =>
        OrientGather(result, target, index.Rows, index.Cols, IsLogicalIndex(index));

    /// <summary>The same rule from the index's shape alone, for a read that never materialised its index (ADR 0159).</summary>
    private static JgsValue OrientGather(JgsValue result, JgsValue target, int indexRows, int indexCols, bool logicalIndex)
    {
        // == 1 rather than <= 1: an empty gather obeys the same rule as any other, which is what
        // makes v([]) a 0-by-0 (the index's shape) where v(zeros(1, 0)) is a 1-by-0 (the vector's
        // orientation). Skipping it minted a plain 1-by-0 row for both (M96b).
        if (result.ArrayLength == 1)
        {
            return result;
        }

        bool targetIsVector = target.Rows == 1 || target.Cols == 1;
        bool indexIsVector = indexRows == 1 || indexCols == 1;

        if (targetIsVector && indexIsVector)
        {
            if (target.Cols == 1 && target.Rows > 1)
            {
                result.Reshape(result.ArrayLength, 1);
            }

            return result;
        }

        if (!indexIsVector && !logicalIndex)
        {
            // A numeric index matrix picks in its own column-major order, which is the order the
            // gather already produced, so the shape can simply be applied.
            result.Reshape(indexRows, indexCols);
            return result;
        }

        if (indexCols == 1 || !indexIsVector)
        {
            result.Reshape(result.ArrayLength, 1);
        }

        return result;
    }

    /// <summary>Whether an index value is a logical mask rather than a list of positions.</summary>
    private static bool IsLogicalIndex(JgsValue index) => index.IsPacked
        ? index.PackedKind == JgsPackedKind.Bool
        : index.Type == JgsType.Array && index.ArrayLength > 0
          && Array.TrueForAll(index.AsArray, static v => v.Type == JgsType.Bool);

    /// <summary>Resolves an index array (a mask or a list of indices) to 0-based element positions.</summary>
    private int[] ComputePicks(JgsValue index, int length, string targetName, int line, int column)
    {
        if (index.IsPacked)
        {
            return PackedOps.PicksFromPacked(index, length, targetName, Dialect.IndexBase, line, column);
        }

        if (index.IsPackedComplex)
        {
            return PackedOps.PicksFromPackedComplex(index, length, Dialect.IndexBase, line, column);
        }

        JgsValue[] selector = index.AsArray;
        var picks = new List<int>(selector.Length);
        if (selector.Length > 0 && Array.TrueForAll(selector, v => v.Type == JgsType.Bool))
        {
            int read = selector.Length;
            if (Dialect.IsMatlab && selector.Length != length)
            {
                read = PackedOps.MatlabMaskSpan(i => selector[i].AsBool, selector.Length, length, line, column);
            }
            else if (selector.Length != length)
            {
                throw new JgsRuntimeException(line, column,
                    $"A mask must match the {targetName} length (mask {selector.Length}, {targetName} {length}).");
            }

            for (int i = 0; i < read; i++)
            {
                if (selector[i].AsBool)
                {
                    picks.Add(i);
                }
            }
        }
        else if (Array.TrueForAll(selector, v => v.Type == JgsType.Number))
        {
            foreach (JgsValue position in selector)
            {
                picks.Add(ToIndex(position, length, line, column));
            }
        }
        else
        {
            throw new JgsRuntimeException(line, column,
                "An index array must be all numbers (indices) or all bools (a mask).");
        }

        return picks.ToArray();
    }

    // --- Numeric helpers ----------------------------------------------------------------------

    /// <summary>
    /// MATLAB's elementwise logical operators. Unlike <c>&amp;&amp;</c>/<c>||</c> they evaluate both
    /// sides and work over whole arrays, producing a mask.
    /// </summary>
    private JgsValue ElementwiseLogical(TokenType op, JgsValue left, JgsValue right, Node at)
    {
        bool and = op == TokenType.Amp;
        if (left.Type != JgsType.Array && right.Type != JgsType.Array)
        {
            return JgsValue.Bool(and ? left.IsTruthy && right.IsTruthy : left.IsTruthy || right.IsTruthy);
        }

        // The mask has to keep the operand's shape, the way every other elementwise operator does:
        // `A > 2 | A < 0` is a 4-by-6 answer about a 4-by-6 picture, not a row of twenty-four bools.
        string symbol = and ? "&" : "|";
        return ShapeLike(
            JgsValue.Array(Broadcast(left, right,
                (a, b) => JgsValue.Bool(and ? a != 0 && b != 0 : a != 0 || b != 0),
                symbol, at.Line, at.Column)),
            left, right);
    }

    /// <summary>
    /// MATLAB's matrix <c>*</c> for two arrays. JGraph's arrays are one-dimensional — a matrix is an
    /// array of row arrays, and a vector has no row/column orientation — so the shapes that can be
    /// resolved unambiguously are matrix×matrix and matrix×vector. Anything else is refused rather than
    /// guessed at: an elementwise answer where MATLAB would give a matrix product is a wrong number, and
    /// a wrong number is worse than an error.
    /// </summary>
    private JgsValue MatrixOperation(TokenType op, JgsValue left, JgsValue right, Node at)
    {
        // MATLAB multiplies the shapes as written: the inner dimensions agree or the product is
        // refused in R2025b's words (open item 79's batch, ADR 0214). The reorientation of a vector
        // below is JGS's; in the MATLAB dialect it answered [1;2;3] * [1;2] with an outer product.
        if (op == TokenType.Star && Dialect.IsMatlab && left.Type == JgsType.Array && right.Type == JgsType.Array
            && JgsMatrix.ColCount(left) != JgsMatrix.RowCount(right))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:innerdim",
                "Incorrect dimensions for matrix multiplication. Check that the number of columns in the first matrix "
                + "matches the number of rows in the second matrix. To operate on each element of the matrix "
                + "individually, use TIMES (.*) for elementwise multiplication.");
        }

        if (op == TokenType.Caret)
        {
            // Two matrices are neither a base with a scalar exponent nor a scalar with a matrix
            // one, which is the only complaint MATLAB has about them and now the only one made
            // here: the two shapes that '^' does read answer above, in MATLAB's own words (M142).
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:mpower:notScalarAndSquareMatrix", JgsBuiltins.MPowerShapeRefusal);
        }

        if (op == TokenType.Backslash)
        {
            // A\B: the solution of A·X = B. Complex operands take the boxed z-routine solve.
            if (JgsBuiltins.HasComplexElements(left) || JgsBuiltins.HasComplexElements(right))
            {
                JgsValue answer = JgsBuiltins.ComplexMatrixSolve(left, right, divide: false, at.Line, at.Column,
                    out int solvedRank, out int rankLimit, out double rankTolerance,
                    out JGraph.Numerics.LinearAlgebra.SquareCondition squareCondition, out double squareRcond);
                WarnIfSingular(squareCondition, squareRcond);
                WarnIfRankDeficient(solvedRank, rankLimit, rankTolerance);
                return answer;
            }

            double[] coefficients = ColumnMajorOf(left, out int rowsA, out int colsA, at);
            double[] rhs = ColumnMajorOf(right, out int rowsB, out int colsB, at);
            if (!IsMatrix(right) && rowsA != 1)
            {
                // A vector rhs is a column — and a contiguous vector is the same bytes either way
                // up, so saying so costs nothing.
                (rowsB, colsB) = (colsB, rowsB);
            }

            return MatrixSolve(coefficients, rowsA, colsA, rhs, rowsB, colsB, transposeResult: false, at,
                single: left.NumericClass == JgsNumericClass.Single || right.NumericClass == JgsNumericClass.Single);
        }

        if (op == TokenType.Slash)
        {
            // A/B: the solution of X·B = A, computed as (Bᵀ \ Aᵀ)ᵀ.
            if (JgsBuiltins.HasComplexElements(left) || JgsBuiltins.HasComplexElements(right))
            {
                JgsValue answer = JgsBuiltins.ComplexMatrixSolve(right, left, divide: true, at.Line, at.Column,
                    out int solvedRank, out int rankLimit, out double rankTolerance,
                    out JGraph.Numerics.LinearAlgebra.SquareCondition squareCondition, out double squareRcond);
                WarnIfSingular(squareCondition, squareRcond);
                WarnIfRankDeficient(solvedRank, rankLimit, rankTolerance);
                return answer;
            }

            double[] coefficients = TransposedColumnMajorOf(right, out int rowsA, out int colsA, at);
            double[] rhs = TransposedColumnMajorOf(left, out int rowsB, out int colsB, at);
            return MatrixSolve(coefficients, rowsA, colsA, rhs, rowsB, colsB, transposeResult: true, at,
                single: left.NumericClass == JgsNumericClass.Single || right.NumericClass == JgsNumericClass.Single);
        }

        // A'*A and A*A' are recognized syntactically — the way MATLAB recognizes its syrk
        // patterns — and computed one-triangle-then-mirrored, so the result is exactly symmetric
        // even under a blocked native kernel (a plain gemm's two triangles differ in their last
        // ulps, and ldl(A'*A) would refuse its own input). Reading an identifier twice is pure,
        // so the value evaluated for the transposed side is safely ignored.
        if (at is BinaryExpr syrk && syrk.Op == TokenType.Star)
        {
            if (syrk.Left is TransposeExpr { Operand: VariableExpr fromLeft } && syrk.Right is VariableExpr baseRight
                && fromLeft.Name == baseRight.Name
                && JgsLinalg.TrySymmetricProduct(right, transposeFirst: true, out JgsValue gram))
            {
                return gram;
            }

            if (syrk.Right is TransposeExpr { Operand: VariableExpr fromRight } && syrk.Left is VariableExpr baseLeft
                && baseLeft.Name == fromRight.Name
                && JgsLinalg.TrySymmetricProduct(left, transposeFirst: false, out JgsValue outer))
            {
                return outer;
            }
        }

        // Two packed real operands go to the provider in place — no rows, no copies (M88). The
        // bridge mirrors this method's shape rules exactly, so a script sees the same answers and
        // the same errors whichever path runs.
        if (JgsLinalg.TryMatrixProduct(left, right, at, out JgsValue fast))
        {
            return fast;
        }

        // Complex operands take the boxed complex product; the real fast path below is untouched.
        if (JgsBuiltins.HasComplexElements(left) || JgsBuiltins.HasComplexElements(right))
        {
            return JgsBuiltins.ComplexMatrixProduct(left, right, at.Line, at.Column);
        }

        // An empty operand has no first row for the jagged reader below to index, and [] * [] walked
        // off the end of the array outright (M96b). MATLAB still answers with a shape here: the inner
        // dimensions have to agree, and the product is rows(left)-by-cols(right) — which is not
        // always empty, since zeros(2, 0) * zeros(0, 3) is a 2-by-3 of zeros summed over nothing.
        if (left.ArrayLength == 0 || right.ArrayLength == 0)
        {
            return EmptyProduct(left, right, at);
        }

        double[][] a = JgsMatrix.ToRows("'*'", left, at.Line, at.Column);
        double[][] b = JgsMatrix.ToRows("'*'", right, at.Line, at.Column);
        bool leftIsVector = IsVector(left);
        bool rightIsVector = IsVector(right);

        // Two bare rows carry no orientation between them, so which product was meant is a guess.
        if (JgsMatrix.RowCount(left) == 1 && JgsMatrix.RowCount(right) == 1
            && left.ArrayLength > 1 && right.ArrayLength > 1)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "'*' between two row vectors is ambiguous: transpose one of them to say which product "
                + "you mean, or use '.*' for the elementwise product and dot(a, b) for the inner product.");
        }

        // A vector's orientation is often incidental — it came from a reader or a range that had
        // none to give. So the shapes as written are tried first, and only if they do not meet is a
        // vector turned the other way. A matrix is never reinterpreted: its shape is real.
        if (a[0].Length != b.Length)
        {
            if (rightIsVector)
            {
                b = TransposeRows(b);
            }
            else if (leftIsVector)
            {
                a = TransposeRows(a);
            }
        }

        int inner = a[0].Length;
        if (inner != b.Length)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Matrix dimensions do not agree for '*': the left has {inner} columns and the right has {b.Length} rows.");
        }

        int columns = b[0].Length;
        foreach (double[] row in b)
        {
            if (row.Length != columns)
            {
                throw new JgsRuntimeException(at.Line, at.Column, "Matrix rows must have equal lengths.");
            }
        }

        // The product runs on flat column-major buffers through the parallel kernel — the naive
        // per-element loop over jagged rows made a 1000x1000 product a minute-scale operation.
        int m = a.Length;
        var flatA = new double[(long)m * inner];
        for (int r = 0; r < m; r++)
        {
            double[] row = a[r];
            for (int k = 0; k < inner; k++)
            {
                flatA[(k * m) + r] = row[k];
            }
        }

        var flatB = new double[(long)inner * columns];
        for (int k = 0; k < inner; k++)
        {
            double[] row = b[k];
            for (int c = 0; c < columns; c++)
            {
                flatB[(c * inner) + k] = row[c];
            }
        }

        double[] product = JGraph.Numerics.LinearAlgebra.DenseProduct.ColumnMajor(flatA, m, inner, flatB, columns);
        return m == 1 && columns == 1
            ? JgsValue.Number(product[0]) // an inner product is a scalar, exactly as Build returned
            : JgsMatrix.FromColumnMajor(product, m, columns);
    }

    /// <summary>
    /// <c>A * B</c> where one of them holds nothing (M96b). The shape is the ordinary one —
    /// rows(A)-by-cols(B), with the inner dimensions still having to agree — and it is only empty
    /// when one of those two is zero: <c>zeros(2, 0) * zeros(0, 3)</c> is a 2-by-3 of zeros, each
    /// element a sum over no terms.
    /// </summary>
    private static JgsValue EmptyProduct(JgsValue left, JgsValue right, Node at)
    {
        int leftRows = JgsMatrix.RowCount(left);
        int leftCols = JgsMatrix.ColCount(left);
        int rightRows = JgsMatrix.RowCount(right);
        int rightCols = JgsMatrix.ColCount(right);

        if (leftCols != rightRows)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Matrix dimensions do not agree for '*': the left has {leftCols} columns and the right has {rightRows} rows.");
        }

        if (leftRows == 0 || rightCols == 0)
        {
            return JgsEmpty.Shaped(leftRows, rightCols);
        }

        return JgsMatrix.FromColumnMajor(new double[(long)leftRows * rightCols], leftRows, rightCols);
    }

    /// <summary>Jagged rows as a rectangular matrix, validating equal row lengths.</summary>
    private static double[,] Rect(double[][] rows, Node at)
    {
        int width = rows.Length == 0 ? 0 : rows[0].Length;
        var rect = new double[rows.Length, width];
        for (int r = 0; r < rows.Length; r++)
        {
            if (rows[r].Length != width)
            {
                throw new JgsRuntimeException(at.Line, at.Column, "Matrix rows must have equal lengths.");
            }

            for (int c = 0; c < width; c++)
            {
                rect[r, c] = rows[r][c];
            }
        }

        return rect;
    }

    /// <summary>
    /// MATLAB's rank-deficiency warning, when a division's factorization ran out of independent
    /// columns before the shape said it should.
    /// </summary>
    /// <remarks>
    /// The system still has an answer here — the basic solution — and MATLAB hands it back with
    /// this said out loud rather than refusing, so the warning is the only thing that tells a
    /// script the answer it got was one of many. It is raised by calling the script's own
    /// <c>warning</c>, which is what lets <c>lastwarn</c> report it and what a script that has
    /// redefined <c>warning</c> will see; the message is MATLAB's own text, down to the width the
    /// tolerance is printed at, because a script may well be reading it. What it is not is
    /// silenceable — <c>warning('off', …)</c> is accepted and ignored here, so this raises every
    /// time round a loop where MATLAB would raise it once and then stop.
    /// </remarks>
    private void WarnIfRankDeficient(int rank, int limit, double tolerance)
    {
        if (rank >= limit)
        {
            return;
        }

        string message = $"Rank deficient, rank = {rank}, tol = {tolerance,13:0.000000e+00}.";
        if (Host is { } host)
        {
            // Under R2025b's identifier, so warning('off', 'MATLAB:rankDeficientMatrix') reaches it (ADR 0355).
            JgsBuiltins.Warn(host, "MATLAB:rankDeficientMatrix", message);
            return;
        }

        if (_globals.TryGet("warning", out JgsValue warning) && warning.Type == JgsType.Function)
        {
            warning.AsCallable.Call([JgsValue.Str(message)], 0, 0);
            return;
        }

        _echo?.Invoke("Warning: " + message);
    }

    /// <summary>
    /// R2025b's warning for a square solve that was singular or nearly so, under its identifier so
    /// <c>warning('off'|'error', id)</c> reaches it (open item 307, ADR 0355).
    /// </summary>
    private void WarnIfSingular(JGraph.Numerics.LinearAlgebra.SquareCondition condition, double rcond)
    {
        if (condition == JGraph.Numerics.LinearAlgebra.SquareCondition.Fine)
        {
            return;
        }

        if (Host is { } host)
        {
            JgsBuiltins.WarnSquareCondition(host, condition, rcond);
            return;
        }

        _echo?.Invoke(condition == JGraph.Numerics.LinearAlgebra.SquareCondition.Singular
            ? "Warning: Matrix is singular to working precision."
            : "Warning: Matrix is close to singular or badly scaled. Results may be inaccurate.");
    }

    /// <summary>
    /// Runs the dense solver over column-major operands, translating its shape and rank complaints
    /// into script errors. Both arrays are the solver's to overwrite — they were built for it here.
    /// </summary>
    private JgsValue MatrixSolve(double[] a, int rowsA, int colsA, double[] b, int rowsB, int colsB,
        bool transposeResult, Node at, bool single = false)
    {
        if (rowsB != rowsA)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "Matrix dimensions do not agree for the division: the right-hand side must have as many rows as the matrix.");
        }

        try
        {
            double[] x;
            if (rowsA == colsA)
            {
                // A square system answers where it is singular, under R2025b's warning (open item 307).
                WarnIfSingular(JGraph.Numerics.LinearAlgebra.SquareSystems.Solve(a, rowsA, b, colsB, out double rcond, single,
                    diagonalAsUpper: transposeResult && Dialect.IsMatlab), rcond); // b / D runs backwards (open item 341, ADR 0377)
                x = b;
            }
            else
            {
                x = JGraph.Numerics.LinearAlgebra.Linear.Solve(a, rowsA, colsA, b, colsB,
                    out int rank, out double tolerance);
                WarnIfRankDeficient(rank, System.Math.Min(rowsA, colsA), tolerance);
            }

            if (!transposeResult)
            {
                return JgsBuiltins.FromColumnMajorRect(x, colsA, colsB);
            }

            var flipped = new double[x.Length];
            JgsLinalg.TransposeBlocked(x, flipped, colsA, colsB);
            return JgsBuiltins.FromColumnMajorRect(flipped, colsB, colsA);
        }
        catch (ArgumentException)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "Matrix dimensions do not agree for the division: the right-hand side must have as many rows as the matrix.");
        }
        catch (InvalidOperationException ex)
        {
            throw new JgsRuntimeException(at.Line, at.Column, ex.Message);
        }
    }

    /// <summary>
    /// A value as flat column-major doubles with the shape the matrix operators read it at — a
    /// vector is one row. A packed operand is one block copy; anything else travels the old road
    /// through jagged rows and raises the same complaints it always did.
    /// </summary>
    private double[] ColumnMajorOf(JgsValue value, out int rows, out int cols, Node at)
    {
        if (JgsLinalg.IsPlainPackedReal(value) && (long)value.Rows * value.Cols == value.ArrayLength)
        {
            rows = value.Rows;
            cols = value.Cols;
            double[] packed = GC.AllocateUninitializedArray<double>(value.ArrayLength);
            NumericBuffer buffer = value.AsBuffer;
            buffer.AsSpan(0, packed.Length).CopyTo(packed);
            GC.KeepAlive(buffer);
            return packed;
        }

        // A list of rows cannot say how wide a matrix with no rows in it is, so an empty operand
        // reads its shape off the value instead (M96b). Without this the boxed road answered 0-by-0
        // for zeros(0, 3) where the packed one answered 0-by-3, and the two lanes disagreed.
        if (value.Type == JgsType.Array && value.ArrayLength == 0)
        {
            rows = JgsMatrix.RowCount(value);
            cols = JgsMatrix.ColCount(value);
            return [];
        }

        double[][] jagged = AsRows(value);
        rows = jagged.Length;
        cols = rows == 0 ? 0 : jagged[0].Length;
        var flat = new double[(long)rows * cols];
        for (int r = 0; r < rows; r++)
        {
            if (jagged[r].Length != cols)
            {
                throw new JgsRuntimeException(at.Line, at.Column, "Matrix rows must have equal lengths.");
            }

            for (int c = 0; c < cols; c++)
            {
                flat[(c * rows) + r] = jagged[r][c];
            }
        }

        return flat;
    }

    /// <summary>The same, transposed — what <c>A/B</c> needs of both its operands.</summary>
    private double[] TransposedColumnMajorOf(JgsValue value, out int rows, out int cols, Node at)
    {
        double[] flat = ColumnMajorOf(value, out int sourceRows, out int sourceCols, at);
        rows = sourceCols;
        cols = sourceRows;
        if (sourceRows == 1 || sourceCols == 1)
        {
            return flat; // a contiguous vector is the same bytes either way up
        }

        var flipped = new double[flat.Length];
        JgsLinalg.TransposeBlocked(flat, flipped, sourceRows, sourceCols);
        return flipped;
    }

    /// <summary>MATLAB's <c>A^p</c>: an integer matrix power (negative p inverts first).</summary>
    private JgsValue MatrixPower(JgsValue matrix, JgsValue exponentValue, Node at)
    {
        // An N-D base is refused for having pages, not for the shape of one of them, and MATLAB
        // says so in its own sentence — the same one `s ^ A` draws for an N-D exponent (M142).
        if (JgsMatrix.DimsOf(matrix).Length > 2)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:mpower:inputsMustBe2D", JgsBuiltins.MPowerDimensionRefusal);
        }

        if (JgsMatrix.RowCount(matrix) != JgsMatrix.ColCount(matrix))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:mpower:notScalarAndSquareMatrix", JgsBuiltins.MPowerShapeRefusal);
        }

        // R2025b's mpower.m: a finite real whole power is repeated squaring, anything else goes
        // through the eigenvalues or the Schur-Pade algorithm, and so does a complex matrix's whole
        // power, which this engine squares in complex arithmetic (open item 321, ADR 0365).
        JgsValue held = exponentValue.Type == JgsType.Array ? exponentValue.ElementAt(0) : exponentValue;
        System.Numerics.Complex p = held.Type == JgsType.Complex ? held.AsComplex : new System.Numerics.Complex(held.AsNumber, 0);
        bool whole = p.Imaginary == 0 && double.IsFinite(p.Real) && System.Math.Round(p.Real) == p.Real;
        if (!whole || JgsBuiltins.HasComplexElements(matrix) || System.Math.Abs(p.Real) > int.MaxValue)
        {
            return JgsBuiltins.MatrixScalarPower(matrix, p, whole, at.Line, at.Column);
        }

        double exponent = p.Real;
        double[,] a = Rect(AsRows(matrix), at);
        try
        {
            return MatrixResult(JGraph.Numerics.LinearAlgebra.Linear.Power(a, (int)System.Math.Round(exponent)));
        }
        catch (InvalidOperationException) when (exponent < 0)
        {
            // A negative power of a singular matrix is Inf throughout in R2025b, with no warning
            // (measured: [1 2; 2 4] ^ -1 and ^ -2; open item 307, ADR 0355).
            int order = a.GetLength(0);
            return JgsMatrix.Build(order, order, static (_, _) => double.PositiveInfinity);
        }
        catch (InvalidOperationException ex)
        {
            throw new JgsRuntimeException(at.Line, at.Column, ex.Message);
        }
    }

    /// <summary>A rectangular result as a script value, carrying the shape it was computed at.</summary>
    private static JgsValue MatrixResult(double[,] matrix) =>
        JgsMatrix.Build(matrix.GetLength(0), matrix.GetLength(1), (r, c) => matrix[r, c]);

    // --- Cells and structs ----------------------------------------------------------------------

    /// <summary>
    /// Builds a cell array. Rows are flattened: JGraph's containers are one-dimensional, so a
    /// <c>{1, 2; 3, 4}</c> literal holds four elements in reading order.
    /// </summary>
    /// <summary>Builds a cell literal, rows and all.</summary>
    /// <remarks>
    /// A semicolon-rowed literal used to be flattened row by row into a single 1-by-n cell, so
    /// <c>{1, 'two'; 3, 'four'}</c> reported a size of 1-by-4 and <c>C{2,1}</c> was out of range
    /// (M47). Storage is column-major here as everywhere else, which is what makes <c>C{2}</c> the
    /// second element <em>down</em> and lets a cell iterate a column at a time.
    /// </remarks>
    private JgsValue EvaluateCellLiteral(CellLiteral literal, JgsEnvironment env)
    {
        // Each row is evaluated before its width is known, because a comma-separated list inside one
        // ({c{:}}) contributes as many entries as it names rather than the one it is written as.
        // M5: an element is held as a share while a later one runs script code; each slot below
        // takes its own share, and the scope's are given back once the cell is built.
        var holds = new ScopeHolds();
        try
        {
            return BuildCellLiteral(literal, EvaluateRows(literal.Rows, env, ref holds));
        }
        finally
        {
            holds.Release();
        }
    }

    private JgsValue BuildCellLiteral(CellLiteral literal, List<JgsValue[]> built)
    {
        int rows = literal.Rows.Count;
        int cols = rows == 0 ? 0 : built[0].Length;
        for (int r = 1; r < rows; r++)
        {
            if (built[r].Length != cols)
            {
                throw new JgsRuntimeException(literal.Line, literal.Column,
                    $"Every row of a cell literal needs the same number of entries; row {r + 1} has " +
                    $"{built[r].Length} where the first has {cols}.");
            }
        }

        var elements = new JgsValue[rows * cols];
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                // M2: each slot is an entry, so it holds a wrapper of its own over whatever the
                // element expression named — `c = {v}` must not follow a later write to `v`. An
                // element the row minted here is adopted instead, so a literal of literals counts
                // no holder that does not exist. A row that spread a comma list has more values
                // than expressions and every one of them is shared, which only over-counts.
                bool minted = built[r].Length == literal.Rows[r].Count && MintsItsValue(literal.Rows[r][c]);
                elements[r + (c * rows)] = minted ? built[r][c] : JgsValue.Share(built[r][c]);
            }
        }

        JgsValue cell = JgsValue.Cell(elements);

        // {} is the 0-by-0 empty cell, the same shape [] is (M96b). The parser always hands over one
        // row, so an empty literal arrives as 1-by-0 unless it is collapsed here; cell(0, 3) still
        // has its own shape, because that is the builtin's to give and not a literal's.
        if (elements.Length == 0)
        {
            (rows, cols) = (0, 0);
        }

        cell.Reshape(rows, cols);
        return cell;
    }

    /// <summary>Reads <c>c{i}</c> — the contents of a cell, where <c>c(i)</c> would give a cell back.</summary>
    private JgsValue EvaluateBraceIndex(BraceIndexExpr brace, JgsEnvironment env, ListUse use = ListUse.Value)
    {
        JgsValue target = EvaluateOne(brace.Target, env, ListUse.Intermediate);
        if (Dialect.CopyOnAssign && IsHoldable(target) && !AllInert(brace.Indices, env))
        {
            var holds = new ScopeHolds(); // M5's index-target scope, as for a paren read
            try
            {
                JgsValue read = BraceRead(Hold(target, ref holds), brace, env, use);
                holds.Keep(read);
                return read;
            }
            finally
            {
                holds.Release();
            }
        }

        return BraceRead(target, brace, env, use);
    }

    /// <summary><see cref="EvaluateBraceIndex"/> once its target is in hand.</summary>
    private JgsValue BraceRead(JgsValue target, BraceIndexExpr brace, JgsEnvironment env, ListUse use = ListUse.Value)
    {
        if (target.Type == JgsType.Table)
        {
            return IndexTableBrace(target, brace.Indices, brace, env);
        }

        // d{key} on a dictionary of cell values is the cell's content (V6, #136).
        if (target.Type == JgsType.Struct && target.ClassName == JgsBuiltins.DictionaryClassName)
        {
            JgsValue key = Evaluate(Single(brace.Indices, brace, "A dictionary's brace"), env);
            return JgsBuiltins.DictionaryBraceContent(JgsBuiltins.Lookup(target, key, brace.Line, brace.Column), brace.Line, brace.Column);
        }

        // s{i} on a string array is the char row inside, where s(i) is the 1-by-1 string around it
        // (M63) — the same distinction braces draw on a cell, which is why MATLAB spells it the same.
        if (target.IsStringArray)
        {
            JgsValue inside = IndexInto(target, brace.Indices, brace, env);
            return inside.IsStringArray && inside.ArrayLength == 1 ? inside.ElementAt(0) : inside;
        }

        // x{i} on a .NET value is R2025b's refusal, in its words (ADR 0177).
        if (target.Type == JgsType.External)
        {
            throw new JgsRuntimeException(brace.Line, brace.Column, "MATLAB:cellRefFromNonCell",
                "Brace indexing is not supported for variables of this type.");
        }

        if (target.IsCategorical)
        {
            // R2025b's own identifier for a categorical (open item 115).
            throw new JgsRuntimeException(brace.Line, brace.Column, "MATLAB:categorical:CellReferenceNotAllowed",
                "Cell contents reference from a non-cell array object.");
        }

        if (target.Type != JgsType.Cell)
        {
            // R2025b's words for every other kind in the MATLAB dialect (open item 16).
            throw Dialect.IsMatlab
                ? new JgsRuntimeException(brace.Line, brace.Column, "MATLAB:cellRefFromNonCell",
                    "Brace indexing is not supported for variables of this type.")
                : new JgsRuntimeException(brace.Line, brace.Column,
                    $"Braces index a cell array, but this is a {target.TypeName}. Use parentheses to index it.");
        }

        JgsValue[] elements = target.AsCell;

        // c{a(1:2).p} spreads the list into the subscripts, as a parenthesis does (open item 121).
        IReadOnlyList<Expr> indices = Dialect.IsMatlab ? SpreadSubscripts(brace.Indices, env) : brace.Indices;
        int[] slots = BraceSlots(target, indices, brace, env);

        // One value is wanted here and the subscripts must name one. A brace that names several is a
        // comma-separated list, which is a thing only an argument list, a bracket, or a multiple
        // assignment has room for — saying which of those is missing is more use than "bad index".
        if (slots.Length != 1)
        {
            // In the MATLAB dialect it is R2025b's list, and where the brace stands decides (open item 98).
            if (Dialect.IsMatlab)
            {
                return OneOfList(slots.Length, slots.Length > 0 ? elements[slots[0]] : null, brace, brace: true, use);
            }

            throw new JgsRuntimeException(brace.Line, brace.Column,
                $"This brace index names {slots.Length} elements where one value is wanted. A list of " +
                "several only fits an argument list, a bracket, or a multiple assignment.");
        }

        return elements[slots[0]];
    }

    // --- Comma-separated lists (M61) --------------------------------------------------------------

    /// <summary>
    /// The values an expression contributes to an argument list, a bracket, or a cell literal.
    /// Almost every expression contributes exactly one; <c>c{:}</c> and a struct array's field
    /// contribute as many as they name, which is what MATLAB calls a comma-separated list.
    /// </summary>
    /// <remarks>
    /// The list is deliberately not a <see cref="JgsValue"/>: it cannot be stored in a variable, and
    /// it lives only as long as it takes the caller to spread it. That is also MATLAB's rule, and
    /// keeping it out of the value model is what stops every one of the builtins having to learn
    /// about a kind of value that is never handed to one.
    /// </remarks>
    private JgsValue[] EvaluateSpread(Expr expr, JgsEnvironment env)
    {
        if (expr is BraceIndexExpr brace)
        {
            JgsValue target = EvaluateOne(brace.Target, env, ListUse.Intermediate);
            if (target.Type == JgsType.Cell)
            {
                // M5's index-target scope: the slots are read out of the cell as it was when the
                // subscripts began, whatever they do to the variable holding it.
                var holds = new ScopeHolds();
                int[] slots;
                try
                {
                    target = HoldAcrossAll(target, brace.Indices, env, ref holds);
                    slots = BraceSlots(target, brace.Indices, brace, env);
                }
                finally
                {
                    holds.Release();
                }

                JgsValue[] elements = target.AsCell;
                var spread = new JgsValue[slots.Length];
                for (int i = 0; i < slots.Length; i++)
                {
                    spread[i] = elements[slots[i]];
                }

                return spread;
            }
        }

        // A struct array's field is a list of that field across the elements, however the array was
        // reached: s.field, s(2:3).field, h.list.field, k{1}.field. What the target may be is said
        // in terms of the whole path rather than its last step — every step must be a subscript or a
        // field over a variable that already holds a struct or a cell. Such a path names stored
        // values and holds no call, so evaluating it to ask the question cannot run anything, which
        // is the restriction the single-name form was written for; a root that is a class instance
        // is left out of it, because a property read there is a call in all but spelling.
        // MATLAB dialect only: JGS has answered this with the collected row since M41 and that
        // surface is frozen.
        // V6: [h.LineWidth] over an array of graphics handles is one property read an element,
        // the list the assignment form [h.LineWidth] = deal(3) writes (#134).
        if (Dialect.IsMatlab
            && expr is MemberExpr over
            && over.Target is VariableExpr handleName
            && LookUp(handleName.Name, env, out JgsValue handles)
            && IsHandleArrayValue(handles)
            && handles.ArrayLength != 1)
        {
            string property = FieldName(over, env);
            var gathered = new JgsValue[handles.ArrayLength];
            for (int i = 0; i < gathered.Length; i++)
            {
                JgsHandleEntry entry = JgsHandleRegistry.Require(handles.ElementAt(i), over.Line, over.Column);
                gathered[i] = JgsGraphicsProperties.Get(entry, property, over.Line, over.Column);
            }

            return gathered;
        }

        // {ax.YAxis.Color} under yyaxis: a property that answers several handles spreads the same
        // way (open item 106). Every step is a property read, so asking cannot run anything.
        if (Dialect.IsMatlab
            && expr is MemberExpr overList
            && overList.Target is MemberExpr listed
            && TryResolveHandleTarget(listed.Target, env) is { } listOwner
            && JgsGraphicsProperties.TryFind(listOwner.Target, FieldName(listed, env), out _)
            && JgsGraphicsProperties.Get(listOwner, FieldName(listed, env), listed.Line, listed.Column) is { } listedHandles
            && IsHandleArrayValue(listedHandles)
            && listedHandles.ArrayLength != 1)
        {
            string property = FieldName(overList, env);
            var gathered = new JgsValue[listedHandles.ArrayLength];
            for (int i = 0; i < gathered.Length; i++)
            {
                JgsHandleEntry entry = JgsHandleRegistry.Require(listedHandles.ElementAt(i), overList.Line, overList.Column);
                gathered[i] = JgsGraphicsProperties.Get(entry, property, overList.Line, overList.Column);
            }

            return gathered;
        }

        if (Dialect.IsMatlab
            && expr is MemberExpr member
            && RootName(member.Target) is { } root
            && LookUp(root, env, out JgsValue holder)
            && holder.Type is JgsType.Struct or JgsType.Cell)
        {
            // Read once: the path is walked here, and if what it named is not a struct array after
            // all — h.list(2).b picks one element — the dot finishes on the value in hand rather
            // than sending the whole path round again, which would run a subscript's call twice.
            JgsValue owner = EvaluateOne(member.Target, env, ListUse.Intermediate);
            string field = FieldName(member, env);
            return owner.IsStructArray
                ? StructArrayFieldValues(owner, field, member)
                : owner.Type == JgsType.Object && owner.IsObjectArray
                    ? ObjectArrayFieldValues(owner, field, member) // [st.list.p] over objects a struct holds (open item 116)
                    : [MemberOf(owner, field, member, autoCall: true)];
        }

        // [f(x).p] over what a call answers: an array of structs or objects spreads, anything else is
        // its one member (open item 116). The call runs once, here.
        if (Dialect.IsMatlab && expr is MemberExpr answered
            && answered.Target is CallExpr { Callee: VariableExpr fn, Arguments.Count: > 0 }
            && (!LookUp(fn.Name, env, out JgsValue called) || called.Type == JgsType.Function))
        {
            JgsValue owner = EvaluateOne(answered.Target, env, ListUse.Intermediate);
            string field = FieldName(answered, env);
            return owner.IsStructArray
                ? StructArrayFieldValues(owner, field, answered)
                : owner.Type == JgsType.Object && owner.IsObjectArray
                    ? ObjectArrayFieldValues(owner, field, answered)
                    : [MemberOf(owner, field, answered, autoCall: true)];
        }

        // a.p over an array of objects is one property read an element (open item 116). The path is
        // read once here, so a get method runs once, and a lone object's dot finishes on that read.
        if (Dialect.IsMatlab && expr is MemberExpr objectMember
            && RootName(objectMember.Target) is { } objectRoot
            && LookUp(objectRoot, env, out JgsValue objectHolder) && objectHolder.Type == JgsType.Object)
        {
            JgsValue owner = EvaluateOne(objectMember.Target, env, ListUse.Intermediate);
            string property = FieldName(objectMember, env);
            return owner.Type == JgsType.Object && owner.IsObjectArray
                ? ObjectArrayFieldValues(owner, property, objectMember)
                : owner.IsStructArray
                    ? StructArrayFieldValues(owner, property, objectMember) // [v.list.f] over a struct array an object holds
                    : [MemberOf(owner, property, objectMember, autoCall: true)];
        }

        // [Class.empty.p] over what a class's static member answers (open item 116).
        if (Dialect.IsMatlab && expr is MemberExpr classMember && classMember.Target is MemberExpr inFront
            && inFront.Target is VariableExpr classRoot && !LookUp(classRoot.Name, env, out _)
            && TryClassInFront(inFront, env, autoCall: true, out JgsValue answeredByClass)
            && answeredByClass.Type == JgsType.Object && answeredByClass.IsObjectArray)
        {
            return ObjectArrayFieldValues(answeredByClass, FieldName(classMember, env), classMember);
        }

        // [msgs.Timestamp] over a midimsg array (device classes plan, stage D10b).
        if (Dialect.IsMatlab && expr is MemberExpr objectsMember && ExternalArraySpread(objectsMember, env) is { } spreadValues)
        {
            return spreadValues;
        }

        return [Evaluate(expr, env)];
    }

    /// <summary>
    /// Evaluates a whole argument or element list, spreading any comma-separated list inside it.
    /// </summary>
    private JgsValue[] EvaluateAll(IReadOnlyList<Expr> exprs, JgsEnvironment env)
    {
        // M5's argument-evaluation scope: while a later argument runs script code, every earlier
        // one is held as a counted share, and the scope ends with the list. What a callee does with
        // the list after that needs no scope — a user function binds its parameters through a
        // share of its own, a builtin that runs no script cannot see a write, and one that does is
        // held for the whole call by CallHeld.
        var holds = new ScopeHolds();
        try
        {
            return EvaluateAll(exprs, env, ref holds);
        }
        finally
        {
            holds.Release();
        }
    }

    /// <summary><see cref="EvaluateAll(IReadOnlyList{Expr}, JgsEnvironment)"/>, holding into a scope the caller owns.</summary>
    private JgsValue[] EvaluateAll(IReadOnlyList<Expr> exprs, JgsEnvironment env, ref ScopeHolds holds)
    {
        // Nothing in the list can spread, which is the overwhelmingly common case: evaluate straight
        // into the array the caller wanted rather than through a list that would be copied out again.
        if (!MightSpread(exprs))
        {
            var plain = new JgsValue[exprs.Count];
            int held = 0; // plain[..held] are already scope shares, or need none
            for (int i = 0; i < plain.Length; i++)
            {
                if (i > held && AnyHoldable(plain, held, i) && !IsInert(exprs[i], env))
                {
                    HoldAll(plain, held, i, ref holds);
                    held = i;
                }

                plain[i] = Evaluate(exprs[i], env);
            }

            return plain;
        }

        var spread = new List<JgsValue>(exprs.Count);
        int spreadHeld = 0;
        foreach (Expr expr in exprs)
        {
            if (spread.Count > spreadHeld && AnyHoldable(spread, spreadHeld, spread.Count) && !IsInert(expr, env))
            {
                for (int j = spreadHeld; j < spread.Count; j++)
                {
                    spread[j] = Hold(spread[j], ref holds);
                }

                spreadHeld = spread.Count;
            }

            spread.AddRange(EvaluateSpread(expr, env));
        }

        return [.. spread];
    }

    /// <summary>Whether a scope would take a share of any of <c>values[from..to]</c> (M5).</summary>
    private bool AnyHoldable(IList<JgsValue> values, int from, int to)
    {
        if (!Dialect.CopyOnAssign)
        {
            return false;
        }

        for (int i = from; i < to; i++)
        {
            if (IsHoldable(values[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Replaces <c>values[from..to]</c> with the shares a scope holds (M5).</summary>
    private void HoldAll(JgsValue[] values, int from, int to, ref ScopeHolds holds)
    {
        for (int i = from; i < to; i++)
        {
            values[i] = Hold(values[i], ref holds);
        }
    }

    /// <summary>
    /// Whether any expression in a list is shaped like one that could spread. This is a syntactic
    /// test, so it costs nothing to ask and is allowed to say yes to a brace that turns out to name
    /// exactly one element.
    /// </summary>
    private bool MightSpread(IReadOnlyList<Expr> exprs)
    {
        for (int i = 0; i < exprs.Count; i++)
        {
            if (exprs[i] is BraceIndexExpr
                || (Dialect.IsMatlab && exprs[i] is MemberExpr))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The storage slots a brace subscript list names: one linear subscript, or a row and a column
    /// over the cell's shape (column-major, like arrays). A subscript that names several — ':', a
    /// range, an index array, or a mask — names several slots, which is a comma-separated list.
    /// </summary>
    private int[] BraceSlots(JgsValue cell, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        JgsValue[] elements = cell.AsCell;
        if (subscripts.Count > 2)
        {
            return NdSlots(cell.Dims, subscripts, "cell", at, env);
        }

        if (subscripts.Count == 2)
        {
            int rows = cell.Rows;
            int cols = cell.Cols;
            int[] extents = [rows, cols];
            int[] rowPicks = BracePicks(
                EvaluateIndexArgument(subscripts[0], extents, 0, env), rows, "cell row", at, position: 1);
            int[] colPicks = BracePicks(
                EvaluateIndexArgument(subscripts[1], extents, 1, env), cols, "cell column", at, position: 2);

            // Column-major, so a two-subscript list runs down each column in turn — the same order
            // c(:) reads in, which is what makes c{:, 1} and c{:} agree on a single-column cell.
            var grid = new int[rowPicks.Length * colPicks.Length];
            int next = 0;
            foreach (int column in colPicks)
            {
                foreach (int row in rowPicks)
                {
                    grid[next++] = row + (column * rows);
                }
            }

            return grid;
        }

        return BracePicks(
            EvaluateIndexArgument(Single(subscripts, at, "A cell index"), elements.Length, env),
            elements.Length,
            "cell",
            at);
    }

    /// <summary>
    /// The storage slots three or more subscripts name over <paramref name="dims"/>, column-major
    /// (V6): what <c>c{1, 2, 2}</c> and <c>c(1, :, 2)</c> read.
    /// </summary>
    private int[] NdSlots(int[] dims, IReadOnlyList<Expr> subscripts, string what, Node at, JgsEnvironment env) =>
        NdSlots(dims, subscripts, what, at, env, out _);

    private int[] NdSlots(
        int[] dims, IReadOnlyList<Expr> subscripts, string what, Node at, JgsEnvironment env, out int[] shape)
    {
        int count = subscripts.Count;
        int[] extents = SubscriptExtents(dims, count);
        var picks = new int[count][];
        shape = new int[count];
        int total = 1;
        for (int i = 0; i < count; i++)
        {
            picks[i] = BracePicks(EvaluateIndexArgument(subscripts[i], extents, i, env), extents[i], what, at, position: i + 1);
            shape[i] = picks[i].Length;
            total = checked(total * picks[i].Length);
        }

        var slots = new int[total];
        var counter = new int[count];
        for (int n = 0; n < total; n++)
        {
            int slot = 0, stride = 1;
            for (int d = 0; d < count; d++)
            {
                slot += picks[d][counter[d]] * stride;
                stride *= extents[d];
            }

            slots[n] = slot;
            for (int d = 0; d < count; d++)
            {
                if (++counter[d] < picks[d].Length)
                {
                    break;
                }

                counter[d] = 0;
            }
        }

        return slots;
    }

    /// <summary>
    /// <c>c(i, j)</c> and <c>c(i, j, k)</c> on a cell (V6): the sub-cell the subscripts select, each
    /// slot a share of the source's child (M2). One subscript keeps the road it always had.
    /// </summary>
    private JgsValue IndexCellParenNd(JgsValue cell, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        int[] slots = NdSlots(cell.Dims, subscripts, "cell", at, env, out int[] shape);
        JgsValue[] source = cell.AsCell;
        var picked = new JgsValue[slots.Length];
        for (int i = 0; i < picked.Length; i++)
        {
            picked[i] = JgsValue.Share(source[slots[i]]);
        }

        JgsValue selected = JgsValue.Cell(picked);
        selected.ReshapeDims(shape);
        return selected;
    }

    /// <summary>
    /// The slots one brace subscript names along an extent: null is ':' (all of them), an array
    /// gathers or masks, and anything else is the single element it names. With several subscripts,
    /// <paramref name="position"/> is this one's place, which a MATLAB refusal names (open item 320).
    /// </summary>
    private int[] BracePicks(JgsValue? index, int extent, string targetName, Node at, int position = 0)
    {
        if (position > 0 && Dialect.IsMatlab && index is not null)
        {
            int saved = PackedOps.SubscriptPosition;
            PackedOps.SubscriptPosition = position;
            try
            {
                return BracePicks(index, extent, targetName, at);
            }
            finally
            {
                PackedOps.SubscriptPosition = saved;
            }
        }

        if (index is null)
        {
            var all = new int[extent];
            for (int i = 0; i < extent; i++)
            {
                all[i] = i;
            }

            return all;
        }

        if (index.Type == JgsType.Array)
        {
            return ComputePicks(index, extent, targetName, at.Line, at.Column);
        }

        return [ToIndex(index, extent, at.Line, at.Column)];
    }

    /// <summary>Reads <c>s.field</c> (or the dynamic <c>s.('field')</c>).</summary>
    /// <summary>Reads <c>target.field</c>.</summary>
    /// <param name="member">The dotted expression.</param>
    /// <param name="env">The scope to read in.</param>
    /// <param name="autoCall">
    /// Whether a field holding a self-calling builtin should be called on mention. True everywhere a
    /// dotted name stands for a value, and false in callee position, where the parentheses that
    /// follow are the call.
    /// </param>
    /// <param name="use">Where the dot stands, which decides a struct array's field (open item 98).</param>
    private JgsValue EvaluateMember(MemberExpr member, JgsEnvironment env, bool autoCall = true, ListUse use = ListUse.Value)
    {
        // pkg.f, pkg.sub.h: a +package folder's member (packages plan, P1, ADR 0307). Asked before the
        // class and .NET readings, because a file pkg.m beside +pkg - a function, or a class with a
        // Constant property f - never takes the dotted name from the package (measured, R2025b);
        // a variable pkg wins, which the reading checks for itself.
        if (TryPackageInFront(member, env, autoCall, out JgsValue onPackage))
        {
            return onPackage;
        }

        // `Circle.unit()` and `Circle.Sides` name the class, not an instance of it — and that has to
        // be settled before the target is evaluated, because evaluating a class name *builds* one
        // (the constructor auto-calls bare, which is what makes `c = Circle;` a default instance).
        // A variable of the same name holding data still wins, exactly as it does for a call.
        if (TryClassInFront(member, env, autoCall, out JgsValue onClass))
        {
            return onClass;
        }

        // function_handle.empty(m, n) names the class, which has no builtin here (open item 388, ADR 0413).
        if (Dialect.IsMatlab && member.Target is VariableExpr { Name: JgsBuiltins.FunctionHandleClassName }
            && !LookUp(JgsBuiltins.FunctionHandleClassName, env, out _))
        {
            JgsValue handleStatic = JgsBuiltins.FunctionHandleStatic(FieldName(member, env), member.Line, member.Column);
            return autoCall && handleStatic.AsCallable is BuiltinFunction handleMaker
                ? handleMaker.Call([], member.Line, member.Column)
                : handleStatic;
        }

        // System.Math.PI, JGTest.Members(2, 'm'): a dotted name whose head is a .NET namespace and
        // nothing else (ADR 0174). Asked before the target is evaluated, for the same reason a class
        // name is: evaluating a type's name would construct it.
        if (TryNetInFront(member, env, autoCall, out JgsValue onNet))
        {
            return onNet;
        }

        // appdesigner.customcomponent.configureMetadata(file): a dotted built-in whose head is a built-in
        // function of its own (App Designer window plan W15). The whole name is the one meant, as long as
        // no variable holds the head; read bare, a self-calling one calls itself.
        if (DottedName(member) is { } wholeName && RootName(member) is { } headName
            && LookUp(headName, env, out JgsValue headValue) && headValue is { Type: JgsType.Function } && headValue.AsCallable is BuiltinFunction
            && LookUp(wholeName, env, out JgsValue wholeValue) && wholeValue.Type == JgsType.Function)
        {
            return autoCall && wholeValue.AsCallable is BuiltinFunction { AutoCallsBare: true } wholeMaker
                ? wholeMaker.Call([], member.Line, member.Column)
                : wholeValue;
        }

        string field = FieldName(member, env);

        // midimsgtype.NoteOn and midicontrols.trace name the class, for the same reason (stage D10b).
        if (member.Target is VariableExpr { Name: "midimsgtype" or "midicontrols" } midiClass
            && LookUp(midiClass.Name, env, out JgsValue midiValue)
            && midiValue.Type == JgsType.Function && midiValue.AsCallable is BuiltinFunction { Name: "midimsgtype" or "midicontrols" })
        {
            return JgsBuiltins.MidiClassStatic(this, midiClass.Name, field, autoCall, member.Line, member.Column);
        }

        // A constructor's static member must be resolved before evaluating its bare name.
        // Otherwise uint8.empty invokes uint8() and VideoWriter.getProfiles invokes VideoWriter().
        if (member.Target is VariableExpr constructorName
            && LookUp(constructorName.Name, env, out JgsValue constructorValue)
            && constructorValue.Type == JgsType.Function
            && constructorValue.AsCallable is BuiltinFunction constructorBuiltin
            && JgsBuiltins.TryGetBuiltinStatic(constructorBuiltin.Name, field, out JgsValue constructorMember))
        {
            // Read bare, double.empty is the empty itself, as in R2025b (open item 121).
            return autoCall && Dialect.IsMatlab && constructorMember.AsCallable is BuiltinFunction { AutoCallsBare: true } maker
                ? maker.Call([], member.Line, member.Column)
                : constructorMember;
        }

        return MemberOf(EvaluateOne(member.Target, env, ListUse.Intermediate), field, member, autoCall, use);
    }

    /// <summary>The name at the head of a chain of plain dots (<c>a</c> of <c>a.b.c</c>); null for any other head.</summary>
    private static string? RootName(MemberExpr member) => member.Target switch
    {
        VariableExpr root => root.Name,
        MemberExpr inner => RootName(inner),
        _ => null,
    };

    /// <summary>
    /// What a dot names on a target that has already been read. Split out of
    /// <see cref="EvaluateMember"/> so a caller that had to read the target to find out what it is
    /// — the comma-separated list does — can finish the read rather than walk the path again.
    /// <paramref name="use"/> is where the dot stands, which decides what a struct array's field,
    /// a list, answers in the MATLAB dialect.
    /// </summary>
    private JgsValue MemberOf(JgsValue target, string field, MemberExpr member, bool autoCall, ListUse use = ListUse.Value)
    {
        // T.(2) names the second variable; a number names nothing else (open item 130).
        field = target.Type == JgsType.Table ? TableVariableAt(target.AsTable, field, member, writing: false) : RefuseNumberedField(field, member);

        // A table's dot reads a variable's column (M43): numeric columns come back as column
        // vectors, text columns as cells so T.Code{2} braces in.
        if (target.Type == JgsType.Table)
        {
            // T.Variables is every variable side by side, and T.Row the row names: the two
            // dimension names a dot answers to beside the variables (open item 128, probe_128d).
            if (Dialect.IsMatlab && TableDimensionDot(target.AsTable, field) is int dimension)
            {
                return dimension == 1
                    ? TableBraceValue(target.AsTable, AllPositions(target.AsTable.RowCount), AllPositions(target.AsTable.ColumnCount), member)
                    : JgsBuiltins.TableRowNamesValue(target.AsTable);
            }

            return JgsBuiltins.TableColumnValue(target.AsTable, field, member.Line, member.Column);
        }

        // obj.something on an instance of a user class is a property or a method (M68). A method
        // comes back with the object already in its hand, which is what makes obj.area() and
        // area(obj) the same call written two ways — and what lets the bare obj.area run it.
        if (target.Type == JgsType.Object)
        {
            // a.p on an array of objects is a comma-separated list, and a.m() a method over the
            // whole array (open item 116).
            if (target.IsObjectArray)
            {
                return ObjectArrayMember(target, field, member, autoCall, use);
            }

            return ObjectMember(target, field, member, autoCall);
        }

        // m.Value, s.Length, m.Describe on a .NET object; a metaclass's Name; an assembly's lists
        // (ADR 0174).
        if (target.Type == JgsType.External)
        {
            return ExternalMember(target, field, member, autoCall);
        }

        // A handle on a figure object is a number (M51), so a dot on one reads that object's
        // property rather than a struct field. A one-element array of handles — what findobj
        // answers for one match — is that handle, as a 1-by-1 is a scalar in MATLAB.
        if (TryGetOneHandle(target, out JgsHandleEntry? handle))
        {
            // A custom component's area answers as the component (U10): f.Children(1).Value.
            if (handle.Owner is { Deleted: false } component && JgsComponentContainers.TryState(component, out JgsComponentContainerState? state))
            {
                return ObjectMember(state.Self, field, member, autoCall);
            }

            // A name that is no property but one of the class's methods calls the builtin of that
            // name with the handle first, as obj.area does on a user object (open item 68): t.expand(),
            // h.sendEventToHTMLSource('x', 1), ln.delete.
            if (!JgsGraphicsProperties.Answers(handle, field) && JgsGraphicsProperties.IsMethodOf(handle.Target, field)
                && Globals.Builtins.TryGet(field, out JgsValue method) && method.Type == JgsType.Function)
            {
                var bound = new BoundMethod(method.AsCallable, target);
                return autoCall ? bound.Call([], member.Line, member.Column) : JgsValue.Function(bound);
            }

            return JgsBuiltins.GetHandleProperty(handle, field, member.Line, member.Column, dot: true);
        }

        // A deleted object's handle still names its class (open item 91).
        if (JgsGraphicsProperties.DotOnRetired(target, field, reading: true, member.Line, member.Column) is { } retired)
        {
            throw retired;
        }

        // Class-constructor statics (M42): uint8.empty(0, 5) reads a builtin off a builtin —
        // the dot never was a struct access.
        if (target.Type == JgsType.Function && target.AsCallable is BuiltinFunction builtinTarget
            && JgsBuiltins.TryGetBuiltinStatic(builtinTarget.Name, field, out JgsValue staticMember))
        {
            return staticMember;
        }

        // t.TimeZone, t.Format, t.Year (M82). A time value is a tagged array rather than a struct, so
        // it had no answer to a dot at all — and TimeZone is the name MATLAB writes for the one
        // question this milestone exists to make answerable. The check comes before the struct-array
        // one because a calendarDuration is a struct array underneath and its dotted names are its
        // own, not its storage's.
        if (target.IsTime)
        {
            return JgsBuiltins.GetTimeProperty(target, field, member.Line, member.Column);
        }

        // t.Period on a timer (V6, #105): a field read that refuses on a deleted timer and names an
        // unknown property in MATLAB's words rather than a struct's.
        if (JgsBuiltins.IsTimer(target))
        {
            return JgsBuiltins.GetTimerProperty(target, field, member.Line, member.Column);
        }

        // lh.Enabled on a listener (V6, #106): the same two refusals.
        if (JgsBuiltins.IsListener(target))
        {
            return JgsBuiltins.GetListenerProperty(target, field, member.Line, member.Column);
        }

        // m.v on a matfile (V6, #112): the variable, decoded from the file now.
        if (JgsBuiltins.IsMatFile(target))
        {
            return JgsBuiltins.GetMatFileMember(target, field, member.Line, member.Column);
        }

        // d.keys, d.numEntries on a dictionary call its verbs; d.Count is refused, because a
        // dictionary has no properties and its storage fields are not its own (V6.17, measured).
        if (target.Type == JgsType.Struct && target.ClassName == JgsBuiltins.DictionaryClassName)
        {
            return JgsBuiltins.DictionaryMember(target, field, member.Line, member.Column);
        }

        // A metaproperty's missing default raises, and a deep metaclass makes its lists (open item 319, ADR 0358).
        if (Dialect.IsMatlab && JgsBuiltins.IsMetadataValue(target)
            && JgsBuiltins.MetadataMember(target, field, this, member.Line, member.Column) is { } metadata)
        {
            return metadata;
        }

        // me.addCause(c), me.getReport, me.throw(): an MException's methods with a dot (open item 357, ADR 0391).
        if (Dialect.IsMatlab && JgsBuiltins.ExceptionDotMethod(target, field, Globals.Builtins, member.Line, member.Column) is { } exceptionMethod)
        {
            var bound = new BoundMethod(exceptionMethod, target);
            return autoCall ? bound.Call([], member.Line, member.Column) : JgsValue.Function(bound);
        }

        if (Dialect.IsMatlab && JgsBuiltins.ExceptionDotRefusal(target, field, member.Line, member.Column) is { } noMember)
        {
            throw noMember;
        }

        // S.field on an array reads that field across every element (M65). A 1-by-1 falls through to
        // the ordinary field read below, which is the same expression meaning the same thing. In the
        // MATLAB dialect the field is a list, and where it stands decides its one value (open item 98).
        if (target.IsStructArray)
        {
            if (Dialect.IsMatlab)
            {
                JgsValue[] listed = StructArrayFieldValues(target, field, member);
                return OneOfList(listed.Length, listed.Length > 0 ? listed[0] : null, member, brace: false, use);
            }

            return StructArrayField(target, field, member);
        }

        if (target.Type != JgsType.Struct)
        {
            if (Dialect.IsMatlab && target.IsCategorical)
            {
                throw new JgsRuntimeException(member.Line, member.Column, "MATLAB:categorical:FieldReferenceNotAllowed",
                    "Attempt to reference field of non-structure array."); // open item 123
            }

            // A string's dot is a method or a property it does not have (open item 208, measured).
            if (Dialect.IsMatlab && target.IsStringArray)
            {
                throw new JgsRuntimeException(member.Line, member.Column, "MATLAB:noSuchMethodOrField",
                    $"Unrecognized method, property, or field '{field}' for class 'string'.");
            }

            // R2025b's words for a dot on a number (measured, packages plan P1: pkg = 3; pkg.f(2)).
            throw Dialect.IsMatlab
                ? new JgsRuntimeException(member.Line, member.Column, "MATLAB:structRefFromNonStruct",
                    "Dot indexing is not supported for variables of this type.")
                : new JgsRuntimeException(member.Line, member.Column,
                    $"'.{field}' needs a struct, but this is a {target.TypeName}.");
        }

        if (target.AsStruct.TryGetValue(field, out JgsValue? value))
        {
            // A name no field may have, which only a struct made outside the language can hold, is
            // refused when a paren subscript reached the struct (open item 202, ADR 0351; ThroughParen).
            if (Dialect.IsMatlab && ThroughParen(member) && !JgsBuiltins.IsValidFieldName(field))
            {
                throw JgsBuiltins.InvalidFieldNameRead(field, member.Line, member.Column);
            }

            // A dotted name that stands for a value rather than a function calls itself on mention,
            // exactly as a bare name does (M37's AutoCallsBare). Without this `m = containers.Map;`
            // bound the constructor, and every later mention of m called it afresh — so m('x') = 10
            // wrote into a collection nobody kept, and the writes vanished without a word.
            if (autoCall && value.Type == JgsType.Function
                && value.AsCallable is BuiltinFunction { AutoCallsBare: true } constructor)
            {
                // A package function told its output count (jgraph.usb.tree) prints on a bare statement.
                if (constructor is { TakesOutputCount: true, MultiOutput: { } multi })
                {
                    JgsValue[] answers = multi([], BareWanted(member), member.Line, member.Column);
                    return answers.Length > 0 ? answers[0] : JgsValue.Null;
                }

                return constructor.Call([], member.Line, member.Column);
            }

            return value;
        }

        throw NoSuchField(field, member);
    }

    /// <summary>
    /// A dot that names no field: R2025b's identifier and sentence in the MATLAB dialect (measured,
    /// shrlib_structs, ADR 0182), JGraph's own in JGS.
    /// </summary>
    private JgsRuntimeException NoSuchField(string field, Node member) => Dialect.IsMatlab
        ? new JgsRuntimeException(member.Line, member.Column, "MATLAB:nonExistentField", $"Unrecognized field name \"{field}\".")
        : new JgsRuntimeException(member.Line, member.Column, $"This struct has no field '{field}'.");

    private string FieldName(MemberExpr member, JgsEnvironment env)
    {
        if (member.Field is { } literal)
        {
            return literal;
        }

        JgsValue name = Evaluate(member.FieldName!, env);
        if (name.Type != JgsType.String)
        {
            // A vartype is a subscript for parentheses and braces only (open item 128, probe_128).
            if (Dialect.IsMatlab && JgsBuiltins.IsVartype(name))
            {
                throw new JgsRuntimeException(member.Line, member.Column, "MATLAB:table:IllegalVarSubscript",
                    "A table variable name must be a string scalar or a character vector.");
            }

            if (Dialect.IsMatlab)
            {
                // A string scalar names a field as a char row does; anything else is a table's
                // variable number, or a subscript a table refuses in its own words, settled where the
                // dot meets what it is on (open item 130, probe_b22a).
                if (name.IsStringArray && name.ArrayLength == 1 && name.ElementAt(0).AsString != JgsBuiltins.MissingSentinel)
                {
                    return NameForDot(member, name.ElementAt(0).AsString, env); // cut past namelengthmax (ADR 0375)
                }

                // A missing string names nothing on anything, a table included; a string array of
                // any other size and a char matrix are settled where the dot meets what it is on
                // (open item 208, ADR 0351, measured).
                if (name.IsStringArray && name.ArrayLength == 1)
                {
                    throw new JgsRuntimeException(member.Line, member.Column, "MATLAB:string:MissingNotSupported",
                        "<missing> string element not supported.");
                }

                if (name.IsStringArray)
                {
                    return NumberedField + "A";
                }

                if (name.IsCharMatrix)
                {
                    var text = new System.Text.StringBuilder(name.ArrayLength);
                    for (int i = 0; i < name.ArrayLength; i++)
                    {
                        text.Append((char)(int)name.ElementAt(i).AsNumber); // column-major, as R2025b reads it
                    }

                    return NumberedField + "C" + text;
                }

                return name.Type == JgsType.Number && !name.IsTime
                    ? NumberedField + "#" + name.AsNumber.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    : name.Type == JgsType.Array && !name.IsStringArray && !name.IsCharMatrix && !name.IsTime && !name.IsCategorical
                        && Enumerable.Range(0, name.ArrayLength).All(i => name.ElementAt(i).Type == JgsType.Number)
                        ? NumberedField + "V"
                        : NumberedField + "S";
            }

            throw new JgsRuntimeException(member.Line, member.Column,
                $"A dynamic field name must be a string, but got a {name.TypeName}.");
        }

        return NameForDot(member, name.AsString, env); // cut past namelengthmax in the MATLAB dialect (ADR 0375)
    }

    /// <summary>
    /// A dynamic name past <c>namelengthmax</c>: cut for a struct (ADR 0375), whole for a table variable's dot, which
    /// R2025b refuses in the table's words (open item 356, ADR 0392; probe p9d2 t1, t17, t21, p9d4 q9).
    /// </summary>
    private string NameForDot(MemberExpr member, string text, JgsEnvironment env) =>
        text.Length > JgsBuiltins.NameLengthMax && Dialect.IsMatlab && member.Target is VariableExpr holder
            && LookUp(holder.Name, env, out JgsValue held) && held.Type == JgsType.Table
            ? text
            : JgsBuiltins.FieldNameWithinLimit(text);

    /// <summary>
    /// What <see cref="FieldName"/> answers for a dynamic name that is not text in the MATLAB dialect:
    /// this character (which no field name can hold), then <c>#</c> and the number, <c>V</c> for
    /// numbers that are not one, or <c>S</c> for anything else (open item 130).
    /// </summary>
    internal const string NumberedField = "\u0001";

    /// <summary>
    /// The variable a numbered dot names on <paramref name="table"/> (open item 130, probe_b22a):
    /// <c>T.(2)</c> is the second variable, and a write one past the last makes <c>Var</c>n; the
    /// refusals are R2025b's. A field that is a name is handed back as it is.
    /// </summary>
    private static string TableVariableAt(Table table, string field, Node at, bool writing)
    {
        if (!field.StartsWith(NumberedField, StringComparison.Ordinal))
        {
            return field;
        }

        if (field[1] is 'S' or 'A' or 'C') // a char matrix and a string array are no name to a table (open item 208)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:IllegalVarSubscript",
                "A table variable name must be a string scalar or a character vector.");
        }

        double index = field[1] == '#' ? double.Parse(field[2..], System.Globalization.CultureInfo.InvariantCulture) : double.NaN;
        if (!(index >= 1) || index != Math.Floor(index) || double.IsInfinity(index))
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:IllegalVarIndex",
                "A variable index must be a real positive integer.");
        }

        int width = table.ColumnCount;
        if (index <= width)
        {
            return table.ColumnNames[(int)index - 1];
        }

        if (!writing)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:VarIndexOutOfRange",
                "Variable index exceeds table dimensions.");
        }

        return index == width + 1
            ? "Var" + ((int)index).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:table:DiscontiguousVars",
                "Cannot create a table variable with a discontiguous index.");
    }

    /// <summary>
    /// A numbered dot on anything but a table: R2025b's refusal of a field name that is not text (open
    /// item 130). A char matrix names the field its characters spell in column order, and a string
    /// array of other than one element is refused in its own words (open item 208, ADR 0351, measured).
    /// </summary>
    private static string RefuseNumberedField(string field, Node at) =>
        !field.StartsWith(NumberedField, StringComparison.Ordinal) ? field
        : field[1] == 'C' ? field[2..]
        : field[1] == 'A'
            ? throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:index:dotParenArgsMustBeStringScalarOrCharacterVector",
                "Dynamic field or property name must be a string scalar or character vector.")
            : throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:mustBeFieldName",
                "Argument to dynamic structure reference must evaluate to a valid field name.");

    /// <summary>
    /// The name a struct write lands under, in the MATLAB dialect R2025b's refusal of one no field
    /// may have: <c>s.('1bad') = v</c> is <c>MATLAB:AddField:InvalidFieldName</c> (open item 202,
    /// ADR 0351, measured). A sentinel name is settled first, as <see cref="RefuseNumberedField"/> does.
    /// </summary>
    private string WritableFieldName(string field, Node at)
    {
        field = RefuseNumberedField(field, at);
        return Dialect.IsMatlab && !JgsBuiltins.IsValidFieldName(field)
            ? throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:AddField:InvalidFieldName", $"Invalid field name: '{field}'.")
            : field;
    }

    private static Expr Single(IReadOnlyList<Expr> subscripts, Node at, string what)
    {
        if (subscripts.Count != 1)
        {
            throw new JgsRuntimeException(at.Line, at.Column, $"{what} takes exactly one subscript.");
        }

        return subscripts[0];
    }

    /// <summary>
    /// Writes <c>s.field = v</c>, creating the struct — and any struct on the way to it — if it does
    /// not exist yet, which is how MATLAB scripts routinely build one up field by field.
    /// </summary>
    private JgsValue AssignToMember(MemberExpr member, JgsValue value, JgsEnvironment env)
    {
        // m.Channel = 3 and m(2).Timestamp = 1 on a midimsg array (device classes plan, stage D10b).
        if (TryAssignToExternalElement(member, value, env))
        {
            return value;
        }

        // A dotted write onto a handle sets a figure object's property (M51). This has to be asked
        // before the struct path, which would otherwise refuse the number or, worse, overwrite the
        // variable with a fresh struct.
        if (TryResolveHandleTarget(member.Target, env) is { } handle)
        {
            // A custom component's area is written as the component (U10): f.Children(1).Value = v.
            if (handle.Owner is { Deleted: false } component && JgsComponentContainers.TryState(component, out JgsComponentContainerState? state))
            {
                WriteProperty(state.Self, FieldName(member, env), value, member.Line, member.Column);
                return value;
            }

            JgsBuiltins.SetHandleProperty(handle, FieldName(member, env), value, member.Line, member.Column, dot: true);
            return value;
        }

        // A write onto a deleted object's handle is refused as R2025b refuses it (open item 91).
        if (member.Target is VariableExpr retiredTarget && LookUp(retiredTarget.Name, env, out JgsValue retiredHeld)
            && JgsGraphicsProperties.DotOnRetired(retiredHeld, FieldName(member, env), reading: false, member.Line, member.Column) is { } retired)
        {
            throw retired;
        }

        // A dotted write onto an instance of a user class sets a declared property, checked against
        // its declaration (M68). Asked before the struct path for the same reason the handle write is.
        if (TryAssignToObject(member, value, env))
        {
            return value;
        }

        // m.Value = 5 on a .NET object (ADR 0174), asked before the struct path for the same reason.
        if (TryAssignToNet(member, value, env))
        {
            return value;
        }

        // t.TimeZone = 'America/New_York' and t.Format = 'uuuu-MM-dd' (M82). A time value's tag is
        // mint-time only, so the write builds a new value and rebinds — which is also why it has to
        // name a variable rather than a nested expression, and says so when it does not.
        if (member.Target is VariableExpr timeTarget
            && LookUp(timeTarget.Name, env, out JgsValue held) && held.IsTime)
        {
            JgsValue rebuilt = JgsBuiltins.SetTimeProperty(
                held, FieldName(member, env), value, member.Line, member.Column);
            Rebind(timeTarget.Name, rebuilt, env);
            return value;
        }

        // T.Var = column replaces a table variable, or adds one. A Table holds its columns by value,
        // so the write is a rebuild-and-rebind like a time property's — and, like it, has to name a
        // variable. Asked before the struct path, which would otherwise refuse the table.
        if (member.Target is VariableExpr tableTarget
            && LookUp(tableTarget.Name, env, out JgsValue heldTable) && heldTable.Type == JgsType.Table)
        {
            // T.Variables = v writes every variable at once (open item 128).
            string tableField = TableVariableAt(heldTable.AsTable, FieldName(member, env), member, writing: true); // T.(2) = v (open item 130)
            Table rewritten = Dialect.IsMatlab && TableDimensionDot(heldTable.AsTable, tableField) == 1
                ? WriteTableVariablesWhole(heldTable.AsTable, value, member, env)
                : SetTableMember(heldTable.AsTable, tableField, value, whole: true, member);
            Rebind(tableTarget.Name, JgsValue.Table(rewritten), env);
            return value;
        }

        // t.Period = 0.5 on a timer (V6, #105): checked against the property table in MATLAB's words
        // — read-only names, ranges, callbacks, a running timer's Period. The value is already the
        // binding's share; a handle's fields are written in place.
        if (member.Target is VariableExpr timerTarget
            && LookUp(timerTarget.Name, env, out JgsValue heldTimer) && JgsBuiltins.IsTimer(heldTimer))
        {
            JgsBuiltins.SetTimerProperty(heldTimer, FieldName(member, env), value, retain: false, member.Line, member.Column);
            return value;
        }

        // A component's or a figure's event data is an object whose properties are read-only (open
        // item 69, recorded in u9b_bridge): e.EventName = 'x' is R2025b's SetProhibited, and a name it
        // does not have is no property of it.
        // So are a metaclass's and its members' (open item 196, ADR 0353: m.Name = 'x' on a matlab.metadata.Method).
        // So are an MException's (R2025b: ME.Correction = x, ME.message = x are SetProhibited; open item 318).
        // An MException array's elements are read-only too: arr(1).message = x (open item 365, ADR 0399, measured).
        Expr eventHolder = member.Target is CallExpr { Callee: VariableExpr called } ? called
            : member.Target is IndexExpr { Target: VariableExpr indexed } ? indexed : member.Target;
        if (Dialect.IsMatlab && eventHolder is VariableExpr eventTarget
            && LookUp(eventTarget.Name, env, out JgsValue heldEvent)
            && ((member.Target is VariableExpr && (JgsUiEventData.IsBuiltinEventData(heldEvent) || JgsBuiltins.IsMetadataValue(heldEvent)))
                || JgsBuiltins.IsExceptionValue(heldEvent)))
        {
            string eventField = FieldName(member, env);
            string className = heldEvent.ClassName!;
            throw (heldEvent.IsStructArray
                    ? heldEvent.AsStructArray.FieldNames.Contains(eventField, StringComparer.Ordinal)
                    : heldEvent.AsStruct.ContainsKey(eventField))
                ? new JgsRuntimeException(member.Line, member.Column, "MATLAB:class:SetProhibited",
                    $"Unable to set the '{eventField}' property of class ''{className[(className.LastIndexOf('.') + 1)..]}'' because it is read-only.")
                : new JgsRuntimeException(member.Line, member.Column, "MATLAB:noPublicFieldForClass",
                    $"Unrecognized property '{eventField}' for class '{className}'.");
        }

        // lh.Enabled = false on a listener (V6, #106): checked in MATLAB's words, written in place.
        if (member.Target is VariableExpr listenerTarget
            && LookUp(listenerTarget.Name, env, out JgsValue heldListener) && JgsBuiltins.IsListener(heldListener))
        {
            JgsBuiltins.SetListenerProperty(heldListener, FieldName(member, env), value, member.Line, member.Column);
            return value;
        }

        // y.('1bad') = v with no y refuses the name and leaves y undefined, as R2025b does; a y that
        // is there answers for itself first (open item 202, measured).
        string? named = member.Target is VariableExpr unborn && !LookUp(unborn.Name, env, out _)
            ? WritableFieldName(FieldName(member, env), member)
            : null;
        JgsValue container = ResolveStructForWrite(member.Target, env, out JgsStructArray? owner, member.Field);
        string field = named ?? WritableFieldName(FieldName(member, env), member); // open item 202
        Dictionary<string, JgsValue> fields = container.WritableStruct(); // M7: the write gate
        fields.TryGetValue(field, out JgsValue? replaced);
        fields[field] = value;

        // V10 (ADR 0171): the exact lifetime of what was there and what is now moves with the
        // write - counted for the entry's own array when the element was reached through a
        // temporary wrapper (s(k).f = v), for the container's wrapper otherwise - and the
        // containers on the way learn they hold something tracked.
        if (owner is not null)
        {
            JgsLifetime.StoredInto(owner, replaced, value);
        }
        else
        {
            JgsLifetime.Stored(container, replaced, value);
        }

        NoteTrackedStore(value);

        // Every element of a struct array has every field (M65), so writing S(2).b gives element one
        // a b as well, holding []. The old cell-of-structs could not hold that invariant, which is
        // why S(5).a = 9 used to leave four elements with no fields at all.
        owner?.EnsureField(field);
        return value;
    }

    /// <summary>
    /// The figure object a dotted write is aimed at, or null when the write is an ordinary struct
    /// field. Only a bound variable and a subscript into one are considered: anywhere else the target
    /// would have to be evaluated on the chance it is a handle, and evaluating twice is not free.
    /// </summary>
    private JgsHandleEntry? TryResolveHandleTarget(Expr expr, JgsEnvironment env)
    {
        switch (expr)
        {
            case VariableExpr variable when LookUp(variable.Name, env, out JgsValue bound):
                return TryGetOneHandle(bound, out JgsHandleEntry? entry) ? entry : null;

            // h(i).Color = c — a handle out of an array of them. A numeric array can hold nothing
            // but handles here, so a miss is an error rather than a fall-through to the struct path.
            case CallExpr { Arguments.Count: 1, Callee: VariableExpr callee } call
                when IsHandleArray(callee, env):
                return JgsHandleRegistry.Require(Evaluate(call, env), call.Line, call.Column);
            case IndexExpr { Indices.Count: 1, Target: VariableExpr target } indexed
                when IsHandleArray(target, env):
                return JgsHandleRegistry.Require(Evaluate(indexed, env), indexed.Line, indexed.Column);

            // c{k}.Visible = 'off' — a handle kept in a cell, which is how a script holds components
            // of different kinds (U5). Only a subscript that is a number or a name is looked at:
            // reading it here and again on the struct path must not run anything twice.
            case BraceIndexExpr { Indices: [NumberLiteral or VariableExpr], Target: VariableExpr holder } brace
                when LookUp(holder.Name, env, out JgsValue held) && held.Type == JgsType.Cell:
                return TryGetOneHandle(Evaluate(brace, env), out JgsHandleEntry? inCell) ? inCell : null;

            // ax.XAxis.Color = c, and h.Annotation.LegendInformation.IconDisplayStyle = 'off' — a
            // chain of properties that each answer a handle, which is how MATLAB spells the settings
            // an object keeps on a smaller object of its own. Every step is a property read, so
            // walking the chain cannot have a side effect; a name the owner does not answer to falls
            // through to the struct path and gets its ordinary error there.
            case MemberExpr inner when TryResolveHandleTarget(inner.Target, env) is { } owner
                && JgsGraphicsProperties.TryFind(owner.Target, FieldName(inner, env), out _):
                return JgsHandleRegistry.TryGet(
                    JgsGraphicsProperties.Get(owner, FieldName(inner, env), inner.Line, inner.Column),
                    out JgsHandleEntry? nested)
                    ? nested
                    : null;

            // app.Button.Text = 'Go' — a handle an object's property holds (U7), which is how every
            // line of an App Designer createComponents is written. The property is read as a dot
            // reads it, access and get method included; anything but a handle is left to the
            // struct path.
            case MemberExpr { Target: VariableExpr or MemberExpr } held when RootIsObject(held, env):
                return EvaluateMember(held, env, autoCall: false) is { Type: JgsType.Number } number
                    && JgsHandleRegistry.TryGet(number, out JgsHandleEntry? inObject)
                    ? inObject
                    : null;

            // s.button.Text = 'Go' — a handle a struct's field holds, as guihandles hands them out.
            // The write used to turn the field into a struct and leave the button alone.
            case MemberExpr inStruct when TryPeekStructField(inStruct, env, out JgsValue peeked):
                return peeked.Type == JgsType.Number && JgsHandleRegistry.TryGet(peeked, out JgsHandleEntry? inField)
                    ? inField
                    : null;

            // t.DataTipRows(1).Label = 'x' — one of a row of handles a property answered with.
            case CallExpr { Arguments.Count: 1, Callee: MemberExpr callee } nestedCall
                when TryResolveHandleTarget(callee.Target, env) is not null:
                return JgsHandleRegistry.TryGet(Evaluate(nestedCall, env), out JgsHandleEntry? one)
                    ? one
                    : null;

            default:
                return null;
        }
    }

    /// <summary>Whether a chain of dots starts at a variable that holds an object.</summary>
    private bool RootIsObject(MemberExpr chain, JgsEnvironment env)
    {
        Expr root = chain;
        while (root is MemberExpr member)
        {
            root = member.Target;
        }

        return AnyClasses && root is VariableExpr variable && LookUp(variable.Name, env, out JgsValue bound)
            && bound.Type == JgsType.Object;
    }

    /// <summary>
    /// What a chain of plain field names reads out of a variable holding a plain struct, when
    /// every field on the way is there: a look that runs nothing and creates nothing.
    /// </summary>
    private bool TryPeekStructField(MemberExpr chain, JgsEnvironment env, out JgsValue value)
    {
        value = JgsValue.Null;
        if (chain.Field is not { } field)
        {
            return false;
        }

        JgsValue holder;
        switch (chain.Target)
        {
            case VariableExpr variable when LookUp(variable.Name, env, out JgsValue bound):
                holder = bound;
                break;
            case MemberExpr inner when TryPeekStructField(inner, env, out JgsValue above):
                holder = above;
                break;
            default:
                return false;
        }

        return holder.Type == JgsType.Struct && holder.ClassName is null && !holder.IsStructArray
            && holder.AsStruct.TryGetValue(field, out value!);
    }

    // A property's one handle is an array of one: ax.XAxis(1).Color = c names it once the property's
    // value is in the scratch slot (open item 106). A variable holding 1 is left a number — figure 1
    // is handle 1, and v(1).f = x must not reach the figure.
    private bool IsHandleArray(VariableExpr variable, JgsEnvironment env) =>
        LookUp(variable.Name, env, out JgsValue value)
        && (IsHandleArrayValue(value)
            || (variable.Name == LevelSlot && value.Type == JgsType.Number && JgsHandleRegistry.TryGet(value, out _)));

    /// <summary>
    /// The struct a dotted write lands in.
    /// </summary>
    /// <param name="expr">The write's target expression — a name, a nested dot, or a subscript.</param>
    /// <param name="env">The scope to resolve in.</param>
    /// <param name="owner">
    /// The struct array the returned element belongs to, or null when the write is into a struct
    /// that stands alone. The caller needs it to give every sibling the field being written (M65):
    /// a struct array where one element has a field the others lack is not a value the type allows.
    /// </param>
    /// <param name="into">The field the caller writes into the answer (open item 320), named by a string's refusal.</param>
    /// <param name="last">Whether that field is the write's last one: a string refuses it as no property, and as no field to read on the way.</param>
    private JgsValue ResolveStructForWrite(Expr expr, JgsEnvironment env, out JgsStructArray? owner, string? into = null, bool last = true)
    {
        owner = null;
        switch (expr)
        {
            case VariableExpr variable:
                if (LookUp(variable.Name, env, out JgsValue existing))
                {
                    // [] is the empty of every container, a struct included: s = []; s.f = 1 is
                    // MATLAB's own way of starting one (and what a cleared-then-redeclared global
                    // holds, #158). In the MATLAB dialect an empty cell or char does as well (open
                    // item 320, measured: x = {}; x.f = 1 is a struct).
                    if ((existing.Type == JgsType.Array && existing.ArrayLength == 0 && !existing.IsStringArray) || IsEmptyDotHolder(existing))
                    {
                        JgsValue started = JgsValue.EmptyStruct();
                        Rebind(variable.Name, started, env);
                        return started;
                    }

                    if (existing.Type != JgsType.Struct && Dialect.IsMatlab && existing.IsCategorical)
                    {
                        throw new JgsRuntimeException(variable.Line, variable.Column, "MATLAB:categorical:FieldAssignmentNotAllowed",
                            "Attempt to assign field of non-structure array."); // open item 123
                    }

                    if (Dialect.IsMatlab && existing.IsStringArray)
                    {
                        throw StringFieldWriteRefusal(into, last, variable); // open item 320
                    }

                    if (existing.Type != JgsType.Struct)
                    {
                        throw FieldWriteRefusal(variable, RefusesDots(existing)
                            ? DotNotSupported
                            : $"Cannot set a field on '{variable.Name}': it is a {existing.TypeName}, not a struct.");
                    }

                    if (existing.IsStructArray)
                    {
                        throw Dialect.IsMatlab
                            ? ScalarStructRequired(existing, variable)
                            : new JgsRuntimeException(variable.Line, variable.Column,
                                $"'{variable.Name}' is a struct array, so a field write must name an element, like {variable.Name}(1).field = v.");
                    }

                    return existing;
                }

                JgsValue created = JgsValue.EmptyStruct();
                ScopeOf(variable.Name, env).Declare(variable.Name, created);
                return created;

            case MemberExpr nested:
                string field = FieldName(nested, env);

                // V6 (#137-#139): o.s.f = v, where the dot before the last is an object's property
                // holding a struct, lands in that property. The object is the entry's own (a value
                // object detached on the way, a handle the one object every holder shares); a
                // property it does not have is a refusal, not a struct conjured in its place.
                Dictionary<string, JgsValue> fields;
                JgsValue? child;
                if (ResolveObjectTarget(nested.Target, env) is { } holderObject)
                {
                    RequirePassThrough(holderObject, field, nested); // U6
                    fields = holderObject.WritableFields();
                    if (!fields.TryGetValue(field, out child))
                    {
                        throw new JgsRuntimeException(nested.Line, nested.Column,
                            $"'{holderObject.AsObject.Class.Name}' has no property '{field}'.");
                    }

                    if (child.Type != JgsType.Struct)
                    {
                        if (child.Type == JgsType.Array && child.ArrayLength == 0 && !child.IsStringArray)
                        {
                            child = JgsValue.EmptyStruct();
                            fields[field] = child;
                            return child;
                        }

                        throw new JgsRuntimeException(nested.Line, nested.Column,
                            RefusesDots(child) ? DotNotSupported : $"Cannot set a field on a {child.TypeName}.");
                    }

                    if (child.IsStructArray && Dialect.IsMatlab)
                    {
                        throw new JgsRuntimeException(nested.Line, nested.Column, "Scalar structure required for this assignment.");
                    }

                    return child;
                }

                JgsValue parent = ResolveStructForWrite(nested.Target, env, out _, field, last: false);
                field = WritableFieldName(field, nested); // s.('1bad').f = v (open item 202)

                // M3: the write detaches at every level on the way down, and the entry holds this
                // very dictionary, so the child handed back is the one the write will land in.
                fields = parent.WritableStruct();
                if (!fields.TryGetValue(field, out child) || child.Type != JgsType.Struct)
                {
                    // V6: a field that holds text, a number or a cell is not a struct to write a
                    // field onto, and R2025b says so. It was replaced by an empty struct without a
                    // word - st.t = 'ab'; st.t.f = 1 lost the text. The identifiers are the variable
                    // level's, and a string's refusal is its own (open item 320, measured).
                    if (child is not null && Dialect.IsMatlab && child.IsStringArray)
                    {
                        throw StringFieldWriteRefusal(into, last, nested);
                    }

                    if (child is not null && RefusesDots(child))
                    {
                        throw FieldWriteRefusal(nested, DotNotSupported);
                    }

                    child = JgsValue.EmptyStruct();
                    fields[field] = child;
                }
                else if (child.IsStructArray && Dialect.IsMatlab)
                {
                    throw ScalarStructRequired(child, nested); // open item 320: st.t.f = v over a struct array
                }

                return child;

            // S(k).field = v: one element of a struct array. The array is created or grown on sight —
            // S(100).A = [] preallocates a 100-element one — which is MATLAB's own idiom for
            // building struct arrays.
            case CallExpr { Arguments.Count: 1 } call when call.Callee is VariableExpr:
                return ResolveStructElementForWrite((VariableExpr)call.Callee, call.Arguments[0], call, env, out owner);

            // r(1, 1, 2).a = 5 (open item 127): several subscripts name one element of a struct
            // array through a stand-in of its positions, and the write goes on at that position.
            case CallExpr { Arguments.Count: > 1, Callee: VariableExpr gridName } grid
                when Dialect.IsMatlab && LookUp(gridName.Name, env, out JgsValue gridHeld) && gridHeld.Type == JgsType.Struct
                    && StructPositionWithin(gridHeld, grid.Arguments, grid, env) is { } gridPosition:
                return ResolveStructElementForWrite(
                    gridName,
                    new PreEvaluated(JgsValue.Number(gridPosition.AsNumber + Dialect.IndexBase)) { Line = grid.Line, Column = grid.Column },
                    grid, env, out owner);
            case IndexExpr { Indices.Count: 1 } indexed when indexed.Target is VariableExpr:
                return ResolveStructElementForWrite((VariableExpr)indexed.Target, indexed.Indices[0], indexed, env, out owner);

            // The same write one level deeper: `c{1}(2).f = v`, `s.inner(2).f = v`. The element
            // belongs to the array the entry holds, so it is taken writable inside that array —
            // reading `c{1}(2)` would hand back a selection holding the same dictionary (M2), and
            // the field write would detach the selection and go nowhere.
            case CallExpr { Arguments.Count: 1 } deep when TryElementOfEntry(
                deep.Callee, deep.Arguments[0], env, out JgsValue? elementOfCall, out owner):
                return elementOfCall!;
            case IndexExpr { Indices.Count: 1 } deepIndex when TryElementOfEntry(
                deepIndex.Target, deepIndex.Indices[0], env, out JgsValue? elementOfIndex, out owner):
                return elementOfIndex!;

            default:
                JgsValue evaluated = Evaluate(expr, env);
                if (evaluated.Type == JgsType.Struct && !evaluated.IsStructArray)
                {
                    return evaluated;
                }

                if (Dialect.IsMatlab && evaluated.IsCategorical)
                {
                    throw new JgsRuntimeException(expr.Line, expr.Column, "MATLAB:categorical:FieldAssignmentNotAllowed",
                        "Attempt to assign field of non-structure array."); // open item 123
                }

                // c{1}.a = v: R2025b's identifiers, as a variable's (open item 320, measured).
                bool plainStructs = evaluated.Type == JgsType.Struct && evaluated.ClassName is null;
                if (Dialect.IsMatlab && (plainStructs || evaluated.IsStringArray || RefusesDots(evaluated)))
                {
                    throw plainStructs ? ScalarStructRequired(evaluated, expr)
                        : evaluated.IsStringArray ? StringFieldWriteRefusal(into, last, expr)
                        : FieldWriteRefusal(expr, DotNotSupported);
                }

                throw new JgsRuntimeException(expr.Line, expr.Column,
                    evaluated.Type == JgsType.Struct
                        ? "Cannot set one field across a whole struct array — name an element first, like S(1).field = v."
                        : RefusesDots(evaluated) ? DotNotSupported
                        : $"Cannot set a field on a {evaluated.TypeName}.");
        }
    }

    /// <summary>0 to n-1 laid out in a struct array's own shape, a third dimension included: what several subscripts pick out of.</summary>
    private static JgsValue StructPositions(JgsValue structs)
    {
        int count = structs.AsStructArray.Length;
        var positions = new double[count];
        for (int i = 0; i < count; i++)
        {
            positions[i] = i;
        }

        return count == 1 ? OneElementArray(JgsValue.Number(0)) : JgsMatrix.FromColumnMajorDims(positions, structs.Dims);
    }

    /// <summary>
    /// The one position several subscripts name inside a struct array, or null when they pick more
    /// than one or reach past it: <c>t(2, 3).a = 5</c> on a 1-by-1 struct grows it on the roads that
    /// create, as it did before open item 127, and they say what a bad subscript is.
    /// </summary>
    private JgsValue? StructPositionWithin(JgsValue structs, IReadOnlyList<Expr> subscripts, Expr at, JgsEnvironment env)
    {
        try
        {
            return IndexInto(StructPositions(structs), subscripts, at, env) is { Type: JgsType.Number } position ? position : null;
        }
        catch (JgsRuntimeException)
        {
            return null;
        }
    }

    private const string DotNotSupported =
        "Unable to perform assignment because dot indexing is not supported for variables of this type.";

    private const string BraceNotSupported =
        "Unable to perform assignment because brace indexing is not supported for variables of this type.";

    /// <summary>
    /// Whether a field write onto <paramref name="held"/> is R2025b's dot-indexing refusal: text, a
    /// number, a logical, a cell, or an array that holds something. The empty <c>[]</c> is what a
    /// struct starts from, and an object, a handle, a table and a time value have dots of their own.
    /// </summary>
    /// <remarks>
    /// Open item 320 (measured): an empty cell or char starts a struct as <c>[]</c> does, and a function
    /// handle refuses as text does.
    /// </remarks>
    private bool RefusesDots(JgsValue held) =>
        Dialect.IsMatlab && !held.IsTime && !JgsHandleRegistry.TryGet(held, out _) && !IsEmptyDotHolder(held)
        && (held.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.String or JgsType.Cell or JgsType.Function
            || (held.Type == JgsType.Array && held.ArrayLength > 0));

    /// <summary>
    /// One element of a struct array an entry holds, taken writable inside that array (M3/M7).
    /// Answers false when the path is not a struct array, or when the element is past its end —
    /// growth needs a name to rebind, which is the plain-variable road's business.
    /// </summary>
    private bool TryElementOfEntry(
        Expr owner, Expr subscript, JgsEnvironment env, out JgsValue? element, out JgsStructArray? array)
    {
        element = null;
        array = null;
        JgsValue held = EvaluateForWrite(owner, env);
        if (held.Type != JgsType.Struct)
        {
            return false;
        }

        JgsStructArray payload = held.AsStructArray;
        JgsValue? index = EvaluateIndexArgument(subscript, payload.Length, env);
        if (index is not { Type: JgsType.Number } number
            || number.AsNumber != System.Math.Floor(number.AsNumber))
        {
            return false;
        }

        int slot = (int)number.AsNumber - Dialect.IndexBase;
        if (slot < 0 || slot >= payload.Length)
        {
            return false;
        }

        array = held.WritableStructArray();
        element = JgsValue.Struct(array.WritableElement(slot));
        return true;
    }

    /// <summary>
    /// The struct at position <paramref name="subscript"/> of the named struct array, creating the
    /// array (or growing it, or promoting an empty <c>[]</c>) as needed and replacing an empty
    /// placeholder element with a fresh struct. The element is returned by reference, so the caller's
    /// field write lands inside the array.
    /// </summary>
    private JgsValue ResolveStructElementForWrite(
        VariableExpr variable, Expr subscript, Node at, JgsEnvironment env, out JgsStructArray? owner)
    {
        bool defined = LookUp(variable.Name, env, out JgsValue existing);
        bool isStruct = defined && existing.Type == JgsType.Struct;

        // `end` inside the subscript counts the elements already there, so S(end+1).f = v appends —
        // the accumulation idiom that used to be refused because nothing told `end` what it was in.
        int elementCount = isStruct ? existing.AsStructArray.Length : 0;
        JgsValue? named = EvaluateIndexArgument(subscript, elementCount, env);

        // s(:).a = v and s(1:2).a = v fill one element only if they name one (open item 208, ADR 0354).
        if (Dialect.IsMatlab && (named is null || named.Type == JgsType.Array))
        {
            int[] picked = WritePicks(named, elementCount, at);
            named = picked.Length == 1
                ? JgsValue.Number(picked[0] + Dialect.IndexBase)
                : throw AssigningToSeveral(picked.Length, at);
        }

        JgsValue index = named
            ?? throw new JgsRuntimeException(at.Line, at.Column,
                "A struct-array element is named by one whole-number subscript, not ':'.");

        if (index.Type != JgsType.Number || index.AsNumber != System.Math.Floor(index.AsNumber))
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                "A struct-array element is named by one whole-number subscript.");
        }

        int slot = (int)index.AsNumber - Dialect.IndexBase;
        if (slot < 0)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Index {(int)index.AsNumber} is out of range (indexing is {Dialect.IndexBase}-based).");
        }

        if (!defined || (existing.Type == JgsType.Array && existing.ArrayLength == 0) || IsEmptyDotHolder(existing))
        {
            existing = JgsValue.StructArray(new JgsStructArray([]), 0, 0);
            isStruct = true;
        }
        else if (!isStruct && RefusesDots(existing))
        {
            throw FieldWriteRefusal(at, DotNotSupported); // s = 5; s(2).a = 1 (open item 347, ADR 0384)
        }
        else if (!isStruct)
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"Cannot index into '{variable.Name}' with a subscript and a field: it is a {existing.TypeName}.");
        }

        JgsStructArray payload = existing.AsStructArray;
        JgsValue array = existing;
        if (slot >= payload.Length)
        {
            // Growing fills the gap with elements carrying the array's fields, each holding [] —
            // MATLAB's rule that every element has every field, applied at the moment the gap appears.
            var grown = new Dictionary<string, JgsValue>[slot + 1];
            System.Array.Copy(payload.Elements, grown, payload.Length);

            // M2: growth builds a second array over the same element dictionaries. When another
            // entry still holds the array being grown, each carried element gains a holder; when
            // nobody does, the old array dies here and the elements simply move.
            if (existing.IsShared)
            {
                for (int i = 0; i < payload.Length; i++)
                {
                    JgsHolders.Share(grown[i]);
                }
            }

            // The fields come from what is already there, read before the gap exists: a half-filled
            // array has no element zero to ask.
            string[] fields = payload.FieldNames;
            for (int i = payload.Length; i < grown.Length; i++)
            {
                var filler = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
                foreach (string field in fields)
                {
                    filler[field] = JgsEmpty.Zero(); // [] is 0-by-0, as the fields of R2025b's gap elements are (V6)
                }

                grown[i] = filler;
            }

            payload = new JgsStructArray(grown, fields);

            // A column grows down its column; everything else grows along a row.
            bool column = existing.Cols == 1 && existing.Rows > 1;
            array = JgsValue.StructArray(payload,
                column ? grown.Length : 1, column ? 1 : grown.Length);
            array.SetClassName(existing.ClassName);
            Rebind(variable.Name, array, env);
        }

        // M3/M7: the element is detached inside the array it belongs to, so the wrapper handed
        // back writes where the write was aimed rather than into a copy of its own.
        Dictionary<string, JgsValue> element = array.WritableStructArray().WritableElement(slot);
        owner = array.AsStructArray;
        return JgsValue.Struct(element);
    }

    /// <summary>
    /// Writes <c>c{i} = v</c>. Assigning past the end grows the cell (filling the gap with empty
    /// arrays), which is what makes MATLAB's <c>c{end+1} = x</c> accumulation idiom work.
    /// </summary>
    private JgsValue AssignToBraceIndex(BraceIndexExpr brace, JgsValue value, JgsEnvironment env)
    {
        JgsValue target;
        VariableExpr? variable = brace.Target as VariableExpr;
        if (variable is null)
        {
            // A dot-chain target (s.a.b{r, c} = v, M43): the chain's cell is written in place —
            // member reads hand back the stored reference, so the struct sees the write — and a
            // write past its end grows it and stores the grown cell back through the chain (V3b).
            target = EvaluateForWrite(brace.Target, env);
        }
        else if (!LookUp(variable.Name, env, out target))
        {
            target = JgsValue.Cell(System.Array.Empty<JgsValue>());
            ScopeOf(variable.Name, env).Declare(variable.Name, target);
        }

        if (target.Type == JgsType.Array && target.ArrayLength == 0)
        {
            // [] is the empty of every container MATLAB has, so a brace write onto one makes a cell.
            // That is the value a 'global c' nobody has assigned holds — the declaration seeds the
            // empty — so without this the accumulation idiom would refuse the name it is written for.
            target = JgsValue.Cell(System.Array.Empty<JgsValue>());
            StoreBack(brace.Target, target, brace, env);
        }

        // w{k} = 'p' on a string array writes the string the char row spells, and only a char row
        // (measured: w{2} = "p" is refused). The write itself is the paren write of that row.
        if (target.IsStringArray)
        {
            if (Dialect.IsMatlab && JgsBuiltins.IsEmptyCharRow(value))
            {
                value = JgsValue.Str(string.Empty); // w{2} = char(zeros(1, 0)) is "" (open item 373, ADR 0410)
            }

            if (value.Type != JgsType.String)
            {
                throw Dialect.IsMatlab
                    ? new JgsRuntimeException(brace.Line, brace.Column, "MATLAB:string:UnsupportedCurlyAsgnValue", // open item 381, ADR 0418
                        "Curly brace assignment into a string expects a character vector.")
                    : new JgsRuntimeException(brace.Line, brace.Column,
                        "Curly brace assignment into a string expects a character vector.");
            }

            return IndexWrite(brace.Target, brace.Indices, TokenType.Assign, value, brace, env);
        }

        if (target.Type != JgsType.Cell)
        {
            throw Dialect.IsMatlab && target.Type is JgsType.Struct or JgsType.Number or JgsType.Bool or JgsType.Complex
                    or JgsType.String or JgsType.Array or JgsType.External
                ? new JgsRuntimeException(brace.Line, brace.Column, "MATLAB:cellAssToNonCell", BraceNotSupported) // open item 16
                : new JgsRuntimeException(brace.Line, brace.Column,
                    $"Braces assign into a cell array, but '{variable?.Name ?? "this"}' is a {target.TypeName}.");
        }

        // c{i, j, k} = v is the paren write of the one cell that holds v (V6): the N-subscript road
        // grows the cell and places the slot.
        if (brace.Indices.Count > 2)
        {
            RequireOneBracePlace(target, brace, env); // c{:, 1, 1} = v names several (open item 320)
            IndexWrite(brace.Target, brace.Indices, TokenType.Assign, JgsValue.Cell(new[] { value }), brace, env);
            return value;
        }

        JgsValue[] elements = target.WritableCell(); // M7: the write gate

        // C{r, c} writes through the cell's shape, growing it to reach a slot past an edge — to
        // r-by-c rectangle enclosing what was there and what was named, which is MATLAB's rule and
        // the one the accumulation idiom C{end + 1, 1} = v relies on. Growth needs a rebindable
        // name, so a cell reached through a field keeps the in-range write it has always had.
        if (brace.Indices.Count == 2)
        {
            int[] extents = [target.Rows, target.Cols];
            if (target.Rows * target.Cols == elements.Length
                && TryOneSubscript(brace.Indices[0], extents, 0, env, out int row)
                && TryOneSubscript(brace.Indices[1], extents, 1, env, out int column))
            {
                if (row < target.Rows && column < target.Cols)
                {
                    target.SetSlot(row + (column * target.Rows), value); // V10: the slot's lifetime moves with the write
                    NoteTrackedStore(value);
                    return value;
                }

                JgsValue widened = GrownCell(
                    target,
                    System.Math.Max(target.Rows, row + 1),
                    System.Math.Max(target.Cols, column + 1));
                widened.SetSlot(row + (column * widened.Rows), value);
                StoreBack(brace.Target, widened, brace, env);
                NoteTrackedStore(value);
                return value;
            }

            int[] slots = BraceSlots(target, brace.Indices, brace, env);
            if (slots.Length != 1 && Dialect.IsMatlab)
            {
                throw AssigningToSeveral(slots.Length, brace); // R2025b's words (open item 208, ADR 0354)
            }

            if (slots.Length != 1)
            {
                throw new JgsRuntimeException(brace.Line, brace.Column,
                    $"This brace index names {slots.Length} elements, and a brace assignment writes one. " +
                    "Assign to a paren index to write several at once.");
            }

            elements[slots[0]] = value;
            return value;
        }

        JgsValue? index = EvaluateIndexArgument(
            Single(brace.Indices, brace, "A cell index"), elements.Length, env);
        int position;
        if (Dialect.IsMatlab && (index is null || index.Type == JgsType.Array))
        {
            // c{:} = v and c{1:2} = v fill one place only if they name one (open item 208, ADR 0354).
            int[] named = WritePicks(index, elements.Length, brace);
            if (named.Length != 1)
            {
                throw AssigningToSeveral(named.Length, brace);
            }

            position = named[0];
        }
        else
        {
            if (index is null || index.Type != JgsType.Number)
            {
                throw new JgsRuntimeException(brace.Line, brace.Column, "A cell index must be a single number.");
            }

            position = (int)index.AsNumber - Dialect.IndexBase;
            if (position < 0)
            {
                throw new JgsRuntimeException(brace.Line, brace.Column,
                    $"Index {(int)index.AsNumber} is out of range (indexing is {Dialect.IndexBase}-based).");
            }
        }

        if (position >= elements.Length)
        {
            // One subscript grows along the dimension the cell already runs in: a column stays a
            // column, a row or an empty becomes a row, and a cell that is neither has no one
            // dimension to grow — which is what MATLAB refuses by name rather than picking for you.
            bool column = target.Cols == 1 && target.Rows != 1;
            if (elements.Length > 0 && target.Rows > 1 && target.Cols > 1)
            {
                throw new JgsRuntimeException(brace.Line, brace.Column,
                    "Attempt to grow array along ambiguous dimension.");
            }

            JgsValue grown = column
                ? GrownCell(target, System.Math.Max(target.Rows, position + 1), 1)
                : GrownCell(target, 1, System.Math.Max(elements.Length, position + 1));
            grown.SetSlot(position, value); // V10: the slot's lifetime moves with the write
            StoreBack(brace.Target, grown, brace, env);
            NoteTrackedStore(value);
            return value;
        }

        target.SetSlot(position, value);
        NoteTrackedStore(value);
        return value;
    }

    /// <summary>
    /// The single zero-based subscript an index expression names, or false where it names ':', a
    /// list, a mask, or anything that is not a whole position. Growth is defined for the one-slot
    /// write alone, so everything else is left to the in-range path, which already says what is
    /// wrong with it.
    /// </summary>
    private bool TryOneSubscript(
        Expr subscript, int[] extents, int which, JgsEnvironment env, out int position)
    {
        position = -1;
        JgsValue? index = EvaluateIndexArgument(subscript, extents, which, env);
        if (index is null || index.Type != JgsType.Number)
        {
            return false;
        }

        double named = index.AsNumber;
        if (named != System.Math.Truncate(named) || named < Dialect.IndexBase)
        {
            return false;
        }

        position = (int)named - Dialect.IndexBase;
        return true;
    }

    /// <summary>
    /// A cell of exactly <paramref name="rows"/> by <paramref name="cols"/> holding what
    /// <paramref name="cell"/> held, each element where its own subscripts put it. The slots that
    /// were not there before hold <c>[]</c>, which is what MATLAB fills a grown cell with.
    /// </summary>
    private static JgsValue GrownCell(JgsValue cell, int rows, int cols)
    {
        JgsValue[] held = cell.AsCell;
        int wasRows = cell.Rows;
        int wasCols = cell.Cols;
        if (wasRows * wasCols != held.Length)
        {
            // A cell that never had a shape put on it is the row its storage spells.
            (wasRows, wasCols) = held.Length == 0 ? (0, 0) : (1, held.Length);
        }

        var grown = new JgsValue[rows * cols];
        for (int i = 0; i < grown.Length; i++)
        {
            grown[i] = JgsMatrix.FromElements(System.Array.Empty<JgsValue>(), 0, 0); // the 0-by-0 [] MATLAB fills with
        }

        for (int c = 0; c < wasCols && c < cols; c++)
        {
            for (int r = 0; r < wasRows && r < rows; r++)
            {
                grown[r + (c * rows)] = held[r + (c * wasRows)];
            }
        }

        JgsValue answer = JgsValue.Cell(grown);
        answer.Reshape(rows, cols);
        return answer;
    }

    /// <summary>
    /// MATLAB's transpose: an r-by-c value becomes c-by-r, with <c>'</c> also conjugating. Now that
    /// arrays carry a shape (ADR 0043) this is finally true of vectors as well — <c>(0:0.1:1)'</c> is
    /// a real column, where it used to hand the same row back — so a transposed vector can be
    /// concatenated into a matrix and reports its own size. A scalar is its own transpose.
    /// </summary>
    private JgsValue EvaluateTranspose(TransposeExpr transpose, JgsEnvironment env) =>
        EvaluateTranspose(transpose, env, out _);

    private JgsValue EvaluateTranspose(TransposeExpr transpose, JgsEnvironment env, out bool owned)
    {
        JgsValue value = EvaluateOne(transpose.Operand, env, ListUse.Operand);
        JgsValue answer = ApplyTranspose(transpose, value);
        owned = OwnsFreshResult(answer, value, null);
        return answer;
    }

    /// <summary>The transpose itself, on an already-evaluated operand.</summary>
    private JgsValue ApplyTranspose(TransposeExpr transpose, JgsValue value)
    {
        // R2025b's table has no transpose (open item 364, ADR 0401).
        if (Dialect.IsMatlab && value.Type == JgsType.Table)
        {
            string verb = transpose.Conjugate ? "ctranspose" : "transpose";
            string cls = value.AsTable.RowTimes is null ? "table" : "timetable";
            throw new JgsRuntimeException(transpose.Line, transpose.Column, "MATLAB:table:UndefinedTransposeFunction",
                $"Undefined function '{verb}' for input arguments of type '{cls}'. Use the ROWS2VARS function instead.");
        }

        if (value.Type == JgsType.Object)
        {
            return JgsBuiltins.TransposeObjects(value); // a' over an array of objects (open item 116)
        }

        if (value.CategoricalTag is { } categories)
        {
            return JgsCategorical.Wrap(ApplyTranspose(transpose, JgsCategorical.ToDouble(value)), categories); // open item 115
        }

        if (value.AsExternalOrNull() is IJgsExternalArray objects)
        {
            return ExternalArrays.Value(ExternalArrays.Transposed(objects)); // a' on a midimsg array (stage D10b)
        }

        if (Dialect.IsMatlab && value.AsExternalOrNull() is Devices.DeviceObject)
        {
            return value; // s' on one device object is itself, the 1-by-1 transposed (probe_dev_arrays2)
        }

        if (value.Type == JgsType.Struct && JgsBuiltins.TryDecompositionUnary(
            transpose.Conjugate ? "ctranspose" : "transpose",
            value, transpose.Line, transpose.Column, out JgsValue turned))
        {
            return turned;
        }

        if (value.Type == JgsType.Complex)
        {
            return transpose.Conjugate ? JgsValue.ComplexNum(Complex.Conjugate(value.AsComplex)) : value;
        }

        // A transposed sparse matrix is a sparse matrix. It used to come back dense, which meant the
        // storage a script chose on purpose was silently discarded by a single quote.
        if (value.Type == JgsType.Sparse)
        {
            return value.IsComplexSparse
                ? JgsBuiltins.ComplexSparseTransposed(value, transpose.Conjugate) // open item 298
                : JgsBuiltins.SparseInClassOf(JgsValue.Sparse(value.AsSparse.Transpose()), value); // its class kept (open item 331)
        }

        // A quoted word is 1-by-n characters in MATLAB, so it stands up like any other row (M122).
        // It used to come back unturned, because a char row is one String value here rather than an
        // array — which made `keys'` a no-op that a script had no way to notice.
        if (value.Type == JgsType.String && Dialect.IsMatlab)
        {
            value = JgsValue.CharMatrix([value.AsString]);
        }

        // A cell stands on its side like any other array: {'a','b'}' is 2-by-1 (measured). It used
        // to come back unturned, because a cell is not an Array here.
        if (value.Type == JgsType.Cell)
        {
            JgsValue[] cells = value.AsCell;
            int cellRows = value.Rows;
            int cellCols = value.Cols;
            var stood = new JgsValue[cells.Length];
            for (int r = 0; r < cellRows; r++)
            {
                for (int c = 0; c < cellCols; c++)
                {
                    // M2: the turned cell's slots are entries of their own over the same children.
                    stood[c + (r * cellCols)] = JgsValue.Share(cells[r + (c * cellRows)]);
                }
            }

            JgsValue result = JgsValue.Cell(stood);
            result.Reshape(cellCols, cellRows);
            return result;
        }

        // A struct array stands on its side too (ADR 0354): s' came back unturned.
        if (value.Type == JgsType.Struct && (value.ClassName is null || JgsBuiltins.IsExceptionValue(value)) && value.IsStructArray && !value.IsNd)
        {
            return TransposedStructs(value);
        }

        // An N-D struct or MException array is refused as an N-D array is (open item 375, ADR 0405).
        if (Dialect.IsMatlab && value.Type == JgsType.Struct && (value.ClassName is null || JgsBuiltins.IsExceptionValue(value)) && value.IsNd)
        {
            throw JgsBuiltins.NdTransposeRefusal(transpose.Line, transpose.Column);
        }

        if (value.Type != JgsType.Array)
        {
            return value;
        }

        // A packed real matrix flips with a blocked span copy (M88) — the per-element rebuild
        // below allocates one wrapper per element, which at 2000² costs more than the multiply
        // the transpose usually feeds. Conjugation is moot for reals; tags still carry.
        if (JgsLinalg.TryTranspose(value, out JgsValue flipped))
        {
            return CarryValueTags(value, flipped);
        }

        int rows = JgsMatrix.RowCount(value);
        int columns = JgsMatrix.ColCount(value);
        if (value.IsPackedComplex)
        {
            var source = value.AsPackedComplex;
            var re = JgsPacking.Allocate(source.Length);
            var im = JgsPacking.Allocate(source.Length);
            for (int c = 0; c < columns; c++) for (int r = 0; r < rows; r++)
            {
                re.AsSpan()[r * columns + c] = source.Re.AsSpan()[c * rows + r];
                im.AsSpan()[r * columns + c] = source.Im.AsSpan()[c * rows + r] * (transpose.Conjugate ? -1 : 1);
            }
            var result = JgsValue.PackedComplexArray(new JgsPackedComplex(re, im, source.PreserveComplex));
            result.Reshape(columns, rows);
            return CarryValueTags(value, result);
        }
        var transposed = new JgsValue[rows * columns];
        for (int r = 0; r < rows; r++)
        {
            // Element (r, c) of the source lands at (c, r) of the result, whose column-major
            // position is c + r*columns — so the source row walks the result's storage in order.
            int origin = r * columns;
            for (int c = 0; c < columns; c++)
            {
                JgsValue element = JgsMatrix.At(value, r, c);
                transposed[origin + c] = transpose.Conjugate && element.Type == JgsType.Complex
                    ? JgsValue.ComplexNum(Complex.Conjugate(element.AsComplex))
                    : element;
            }
        }

        // A transposed value is the same kind of thing stood on its side: uint8 stays uint8, a string
        // array stays a string array, and a duration stays a duration. Transpose rebuilt the wrapper
        // and carried none of that until M64 found it — `timetable(seconds(1:3)', …)` stored raw
        // milliseconds, because the tag came off at the apostrophe rather than anywhere near the call.
        return CarryValueTags(value, ShapedFrom(transposed, columns, rows));
    }

    /// <summary>Packs freshly built elements if they are homogeneous, then applies the shape.</summary>
    private static JgsValue ShapedFrom(JgsValue[] elements, int rows, int cols)
    {
        if (JgsPacking.Enabled && PackedOps.TryPackElements(elements, out JgsValue packed))
        {
            packed.Reshape(rows, cols);
            return packed;
        }

        return JgsValue.Shaped(elements, rows, cols);
    }

    /// <summary>A copy of an array with every complex element conjugated.</summary>
    private JgsValue Conjugated(JgsValue value)
    {
        if (value.IsPacked)
        {
            return CopyContainer(value); // real numbers are their own conjugates
        }

        if (value.IsPackedComplex)
        {
            JgsPackedComplex planes = value.AsPackedComplex;
            NumericBuffer re = JgsPacking.Allocate(planes.Length);
            NumericBuffer im = JgsPacking.Allocate(planes.Length);
            planes.Re.AsSpan().CopyTo(re.AsSpan());
            Span<double> source = planes.Im.AsSpan();
            Span<double> target = im.AsSpan();
            for (int i = 0; i < source.Length; i++)
            {
                target[i] = -source[i];
            }

            GC.KeepAlive(planes);
            return KeepShape(value, JgsValue.PackedComplexArray(new JgsPackedComplex(re, im, planes.PreserveComplex)));
        }

        JgsValue[] source2 = value.AsArray;
        var conjugated = new JgsValue[source2.Length];
        for (int i = 0; i < conjugated.Length; i++)
        {
            conjugated[i] = source2[i].Type == JgsType.Complex
                ? JgsValue.ComplexNum(Complex.Conjugate(source2[i].AsComplex))
                : source2[i];
        }

        return KeepShape(value, JgsValue.Array(conjugated));
    }

    /// <summary>Whether a value is a matrix — see <see cref="JgsMatrix"/> for what that means now.</summary>
    private static bool IsMatrix(JgsValue value) => JgsMatrix.IsMatrix(value);

    /// <summary>
    /// Whether an operand is a scalar for MATLAB's matrix operators: a bare number or bool, or the
    /// 1-by-1 array that is the same value written with brackets (M138). Text, cells, structs and
    /// class instances are not — they carry their own meanings for these operators, settled higher up.
    /// </summary>
    private static bool IsScalarOperand(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex
        || (value.Type == JgsType.Array && value.ArrayLength == 1 && !value.IsStringArray
            && !JgsMatrix.IsNested(value)
            && value.ElementAt(0).Type is JgsType.Number or JgsType.Bool or JgsType.Complex);

    /// <summary>
    /// Whether an operand is the matrix half of <c>s ^ A</c> — an array of something other than the
    /// one element that would make it a scalar (M142).
    /// </summary>
    /// <remarks>
    /// A string array is left where it was, and so is everything that is not an array at all. A
    /// char <em>matrix</em> does reach here, because that is what it is underneath and because
    /// MATLAB reads one as its matrix of character codes: <c>2 ^ ['ab'; 'cd']</c> answers the same
    /// four numbers in both. A char <em>row</em> is a string here and never was an array, so it is
    /// refused below as it always was, where MATLAB refuses it for its shape.
    /// </remarks>
    private static bool IsPowerExponentMatrix(JgsValue value) =>
        value.Type == JgsType.Array && value.ArrayLength != 1 && !value.IsStringArray;

    /// <summary>The number an operand holds, whether it is a bare number or a 1-by-1 array of one.</summary>
    private static double ScalarValue(JgsValue value) =>
        value.Type == JgsType.Array ? value.ElementAt(0).AsNumber : value.AsNumber;

    /// <summary>Whether an array has a singleton dimension, so its orientation could be flipped.</summary>
    private static bool IsVector(JgsValue value) =>
        JgsMatrix.RowCount(value) == 1 || JgsMatrix.ColCount(value) == 1;

    private static double[][] TransposeRows(double[][] rows)
    {
        int height = rows.Length;
        int width = height == 0 ? 0 : rows[0].Length;
        var transposed = new double[width][];
        for (int c = 0; c < width; c++)
        {
            transposed[c] = new double[height];
            for (int r = 0; r < height; r++)
            {
                transposed[c][r] = rows[r][c];
            }
        }

        return transposed;
    }

    /// <summary>A numeric array or matrix as rows of doubles; a vector becomes a single row.</summary>
    private double[][] AsRows(JgsValue value) =>
        IsMatrix(value) ? JgsMatrix.ToRows("'*'", value, 0, 0) : [RowOf(value)];

    private double[] RowOf(JgsValue value)
    {
        // A bare number keeps nothing behind a reference, so it has no array to be asked the length
        // of — it is a row of one, and saying so here is what lets `[1 2 3] \ 2` read its
        // right-hand side as the one-by-one MATLAB reads it as (M140).
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return [value.AsNumber];
        }

        int length = value.ArrayLength;
        var row = new double[length];
        for (int i = 0; i < length; i++)
        {
            JgsValue element = value.ElementAt(i);
            if (element.Type is not (JgsType.Number or JgsType.Bool))
            {
                throw new JgsRuntimeException(0, 0, $"'*' needs numbers, but an element was a {element.TypeName}.");
            }

            row[i] = element.AsNumber;
        }

        return row;
    }

    /// <summary>Wraps a freshly built double[] as a numeric array value (adopted, not copied).</summary>
    private static JgsValue NumbersOf(double[] values)
    {
        if (JgsPacking.Enabled)
        {
            return JgsValue.Packed(ManagedBuffer.Adopt(values));
        }

        var boxed = new JgsValue[values.Length];
        for (int i = 0; i < boxed.Length; i++)
        {
            boxed[i] = JgsValue.Number(values[i]);
        }

        return JgsValue.Array(boxed);
    }

    private JgsValue Compare(JgsValue left, JgsValue right, TokenType opToken, Node at, Func<double, double, bool> op)
    {
        // Two calendar durations have no order (M82). Is a month longer than thirty days? Only once
        // you say which month, and there is no reference date in a comparison — so this is refused by
        // name rather than answered from the struct storage underneath, which would compare whatever
        // field happened to come first.
        if (JgsBuiltins.IsCalendarDuration(left) || JgsBuiltins.IsCalendarDuration(right))
        {
            throw new JgsRuntimeException(at.Line, at.Column,
                $"'{OperatorSymbol(opToken)}' cannot order two calendarDurations: a month is longer or shorter "
                + "than thirty days depending on which month it is. Add each to a datetime and compare those.");
        }

        // MATLAB orders complex numbers by their real parts alone, and discards the imaginary ones
        // without comment. That is a strange rule — 1+9i and 1-9i compare equal under it — but it is
        // the rule, and throwing instead meant a ported script stopped at a line MATLAB runs. The
        // orderings that do use the whole number are sort, max and min, which go by magnitude.
        if (left.Type == JgsType.Complex || right.Type == JgsType.Complex)
        {
            (left, right) = (RealPartOf(left), RealPartOf(right));
        }

        // Strings order by character code, which is MATLAB's rule for "a" < "b" (measured).
        if ((left.IsStringArray || right.IsStringArray)
            && (left.IsStringArray || left.Type == JgsType.String)
            && (right.IsStringArray || right.Type == JgsType.String))
        {
            return StringOrdering(left, right, opToken, at, op);
        }

        if (IsNumericScalar(left) && IsNumericScalar(right))
        {
            return JgsValue.Bool(op(left.AsNumber, right.AsNumber));
        }

        // Element-wise over arrays with scalar broadcasting, producing an array of bools (a mask).
        if (left.Type == JgsType.Array || right.Type == JgsType.Array)
        {
            string symbol = TokenText(opToken);
            return ShapeLike(
                JgsValue.Array(Broadcast(
                    left, right, (a, b) => JgsValue.Bool(op(a, b)), symbol, at.Line, at.Column, byRealPart: true)),
                left, right);
        }

        throw new JgsRuntimeException(at.Line, at.Column,
            $"Operator '{TokenText(opToken)}' needs two numbers, but got {left.TypeName} and {right.TypeName}.");
    }

    /// <summary>
    /// A value with its imaginary parts dropped, for the relational operators. An array is walked so
    /// that a mixed array — real numbers beside complex ones — compares element by element rather
    /// than refusing on the first complex entry it meets.
    /// </summary>
    private static JgsValue RealPartOf(JgsValue value)
    {
        if (value.Type == JgsType.Complex)
        {
            return JgsValue.Number(value.AsComplex.Real);
        }

        if (value.Type != JgsType.Array)
        {
            return value;
        }

        JgsValue[] source = value.BoxedElements();
        var parts = new JgsValue[source.Length];
        bool anyComplex = false;
        for (int i = 0; i < source.Length; i++)
        {
            anyComplex |= source[i].Type is JgsType.Complex or JgsType.Array;
            parts[i] = RealPartOf(source[i]);
        }

        if (!anyComplex)
        {
            return value;
        }

        var stripped = JgsValue.Array(parts);
        stripped.TakeShapeOf(value);
        return stripped;
    }

    /// <summary>
    /// Evaluates <c>==</c>/<c>!=</c>: element-wise (broadcasting a scalar) when either side is an
    /// array — so <c>ids == "ABC"</c> yields a mask — and a single bool otherwise. Mismatched element
    /// types compare unequal rather than throwing. Use <c>isequal</c> for whole-value equality.
    /// </summary>
    /// <summary>A real number, a logical, or an array that is neither text nor time.</summary>
    private static bool IsNumbers(JgsValue value)
    {
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return true;
        }

        if (value.Type != JgsType.Array || value.IsStringArray || value.IsCharMatrix || value.ArrayLength == 0)
        {
            return false;
        }

        if (value.IsPacked)
        {
            return true;
        }

        // A JGS list of texts is an array too, and compares text with text as it always did.
        foreach (JgsValue element in value.BoxedElements())
        {
            if (element.Type is not (JgsType.Number or JgsType.Bool))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether a char row and numbers have one element on a side, or as many on both.</summary>
    private static bool PairsUp(JgsValue left, JgsValue right)
    {
        static int CountOf(JgsValue value) => value.Type switch
        {
            JgsType.String => value.AsString.Length,
            JgsType.Array => value.ArrayLength,
            _ => 1,
        };

        int a = CountOf(left), b = CountOf(right);
        return a == 1 || b == 1 || a == b;
    }

    /// <summary>A char row as the numbers it codes for: one number for one character, a row of them otherwise.</summary>
    private static JgsValue CodesOf(string text) => text.Length == 1
        ? JgsValue.Number(text[0])
        : JgsValue.Array(System.Array.ConvertAll(text.ToCharArray(), static ch => JgsValue.Number(ch)));

    private static JgsValue Equality(JgsValue left, JgsValue right, bool negate, Node at)
    {
        // A string array compares its texts, and a missing string is equal to nothing, itself
        // included (measured): string(missing) == string(missing) is false and ~= is true.
        if (left.IsStringArray || right.IsStringArray)
        {
            return StringEquality(left, right, negate, at);
        }

        // A char row against numbers compares its character codes, one by one (V6): 'ab' == 97
        // is [true false], which is also what [1, 'x'] == 1 answers now that the bracket is the
        // char row R2025b makes of it. Text against text keeps the whole-text comparison.
        // Only where the sizes let them pair up; otherwise text stays unrelated to numbers, which
        // is false and never an error — the rule both storages and both dialects already share.
        if (((left.Type == JgsType.String && IsNumbers(right)) || (right.Type == JgsType.String && IsNumbers(left)))
            && PairsUp(left, right))
        {
            return Equality(
                left.Type == JgsType.String ? CodesOf(left.AsString) : left,
                right.Type == JgsType.String ? CodesOf(right.AsString) : right,
                negate, at);
        }

        if (left.Type != JgsType.Array && right.Type != JgsType.Array)
        {
            return JgsValue.Bool(AreEqual(left, right) != negate);
        }

        if (left.Type == JgsType.Array && right.Type == JgsType.Array)
        {
            JgsValue[] a = left.BoxedElements();
            JgsValue[] b = right.BoxedElements();
            if (a.Length != b.Length)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    $"Cannot apply '{(negate ? "!=" : "==")}' to arrays of different lengths ({a.Length} and {b.Length}).");
            }

            var pairwise = new JgsValue[a.Length];
            for (int i = 0; i < pairwise.Length; i++)
            {
                pairwise[i] = JgsValue.Bool(AreEqual(a[i], b[i]) != negate);
            }

            return ShapeLike(JgsValue.Array(pairwise), left, right);
        }

        // One side is a scalar; broadcast it across the array.
        JgsValue[] array = (left.Type == JgsType.Array ? left : right).BoxedElements();
        JgsValue scalar = left.Type == JgsType.Array ? right : left;
        var result = new JgsValue[array.Length];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = JgsValue.Bool(AreEqual(array[i], scalar) != negate);
        }

        return ShapeLike(JgsValue.Array(result), left, right);
    }

    /// <summary>The texts one side of a string comparison holds; null where a piece is not text or is missing.</summary>
    private static string?[] ComparableTexts(JgsValue side)
    {
        if (side.IsStringArray)
        {
            return Array.ConvertAll(side.BoxedElements(),
                static e => e.AsString == JgsBuiltins.MissingSentinel ? null : e.AsString);
        }

        if (side.Type == JgsType.String)
        {
            return [side.AsString == JgsBuiltins.MissingSentinel ? null : side.AsString];
        }

        if (side.Type == JgsType.Array)
        {
            return new string?[side.ArrayLength];
        }

        return [null];
    }

    /// <summary>The shape two sides of an elementwise string comparison answer in.</summary>
    private static (int Rows, int Cols) ComparisonShape(JgsValue left, JgsValue right, int leftCount, int rightCount, string symbol, Node at)
    {
        static (int, int) ShapeOf(JgsValue v) => v.Type == JgsType.Array ? (v.Rows, v.Cols) : (1, 1);
        if (leftCount == 1)
        {
            return ShapeOf(right);
        }

        if (rightCount == 1 || (ShapeOf(left) == ShapeOf(right)))
        {
            return ShapeOf(left);
        }

        throw new JgsRuntimeException(at.Line, at.Column,
            $"Cannot apply '{symbol}' to arrays of different sizes ({leftCount} and {rightCount}).");
    }

    /// <summary><c>==</c> and <c>~=</c> where a side is a string array.</summary>
    private static JgsValue StringEquality(JgsValue left, JgsValue right, bool negate, Node at)
    {
        string?[] a = ComparableTexts(left);
        string?[] b = ComparableTexts(right);
        (int rows, int cols) = ComparisonShape(left, right, a.Length, b.Length, negate ? "~=" : "==", at);
        int count = rows * cols;
        var flags = new JgsValue[count];
        for (int i = 0; i < count; i++)
        {
            string? x = a[a.Length == 1 ? 0 : i];
            string? y = b[b.Length == 1 ? 0 : i];
            bool same = x is not null && y is not null && string.Equals(x, y, StringComparison.Ordinal);
            flags[i] = JgsValue.Bool(same != negate);
        }

        if (count == 1 && rows == 1 && cols == 1)
        {
            return flags[0];
        }

        JgsValue mask = JgsValue.Array(flags);
        mask.Reshape(rows, cols);
        return mask;
    }

    /// <summary><c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c> and <c>&gt;=</c> between texts: by character code, false for a missing string.</summary>
    private static JgsValue StringOrdering(JgsValue left, JgsValue right, TokenType opToken, Node at, Func<double, double, bool> op)
    {
        string?[] a = ComparableTexts(left);
        string?[] b = ComparableTexts(right);
        (int rows, int cols) = ComparisonShape(left, right, a.Length, b.Length, TokenText(opToken), at);
        int count = rows * cols;
        var flags = new JgsValue[count];
        for (int i = 0; i < count; i++)
        {
            string? x = a[a.Length == 1 ? 0 : i];
            string? y = b[b.Length == 1 ? 0 : i];
            flags[i] = JgsValue.Bool(x is not null && y is not null && op(string.CompareOrdinal(x, y), 0));
        }

        if (count == 1 && rows == 1 && cols == 1)
        {
            return flags[0];
        }

        JgsValue mask = JgsValue.Array(flags);
        mask.Reshape(rows, cols);
        return mask;
    }

    /// <summary>The boxed twin of <c>PackedOps.KeepShape</c>: an elementwise result is the same
    /// shape as the operand it was computed over.</summary>
    /// <remarks>
    /// Every dimension, not just the first two. This read <c>IsShaped</c> alone and reshaped to
    /// <c>Rows</c>-by-<c>Cols</c>, which is MATLAB's own 2-D view of an N-D array — so a 2-by-3-by-4
    /// came back from <c>A * 1000</c> as a 2-by-12, on the boxed road only, while the packed kernels
    /// kept all three. A 1-by-1-by-4 was worse off still: its first dimension is 1, so it was not
    /// even recognised as a model and the answer came back a bare row.
    /// </remarks>
    private static JgsValue ShapeLike(JgsValue result, JgsValue left, JgsValue right)
    {
        JgsValue model = CarriesShape(left) ? left : CarriesShape(right) ? right : JgsValue.Null;
        return model.Type == JgsType.Array ? JgsMatrix.Like(model, result) : result;
    }

    /// <summary>Whether an operand has a shape worth handing on: a matrix, or anything N-D.</summary>
    private static bool CarriesShape(JgsValue value) =>
        value.Type == JgsType.Array && (value.IsShaped || value.IsNd);

    private static bool AreEqual(JgsValue left, JgsValue right) => JgsValue.AreEqual(left, right);

    /// <summary>
    /// Applies an arithmetic operator to two numbers, arrays or complex values.
    /// </summary>
    /// <remarks>
    /// <c>staysReal</c>, when supplied, names the pairs whose answer is a real number (M81); a pair
    /// outside it promotes to <c>complexOp</c>, which is what makes <c>(-8)^0.5</c> answer
    /// <c>2·sqrt(2)·i</c> rather than NaN. Only <c>^</c> supplies one — every other operator passes
    /// null and keeps the path it had.
    /// </remarks>
    private JgsValue NumericBinary(JgsValue left, JgsValue right, Func<double, double, double> op, string symbol, int line, int column, Func<Complex, Complex, Complex>? complexOp = null, Func<double, double, bool>? staysReal = null)
    {
        // A picture is a matrix of readings, and MATLAB has no other kind: 1 - I after a mat2gray is
        // ordinary arithmetic there and refused here until M72, so chaining an image-processing
        // result into plain maths needed a cast MATLAB never asks for. Reading it as numbers at the
        // operator rather than at every verb is what makes the whole family compose. A picture too
        // large to box declines and the refusal below still names the types, which is the honest
        // answer for an expression that would otherwise allocate a hundred million boxes.
        if (left.Type == JgsType.Image && JgsBuiltins.TryNumbersOf(left, Dialect, out JgsValue leftNumbers))
        {
            left = leftNumbers;
        }

        if (right.Type == JgsType.Image && JgsBuiltins.TryNumbersOf(right, Dialect, out JgsValue rightNumbers))
        {
            right = rightNumbers;
        }

        if (IsNumericScalar(left) && IsNumericScalar(right)
            && (staysReal is null || staysReal(left.AsNumber, right.AsNumber)))
        {
            return JgsValue.Number(op(left.AsNumber, right.AsNumber));
        }

        // Either side complex, or a real pair whose answer is not (and neither an array): promote and
        // apply the complex form.
        if (IsComplexOrNumeric(left) && IsComplexOrNumeric(right))
        {
            return JgsValue.ComplexNum(RequireComplexOp(complexOp, symbol, line, column)(left.AsComplex, right.AsComplex));
        }

        if (left.Type == JgsType.Array || right.Type == JgsType.Array)
        {
            return ShapeLike(
                JgsValue.Array(Broadcast(left, right, (a, b) => JgsValue.Number(op(a, b)), symbol, line, column, complexOp, staysReal: staysReal)),
                left, right);
        }

        throw new JgsRuntimeException(line, column,
            $"Operator '{symbol}' needs numbers or numeric arrays, but got {left.TypeName} and {right.TypeName}.");
    }

    private static bool IsComplexOrNumeric(JgsValue value) =>
        value.Type == JgsType.Complex || IsNumericScalar(value);

    private static Func<Complex, Complex, Complex> RequireComplexOp(Func<Complex, Complex, Complex>? complexOp, string symbol, int line, int column) =>
        complexOp ?? throw new JgsRuntimeException(line, column,
            $"Operator '{symbol}' is not defined for complex numbers.");

    /// <summary>
    /// Applies <paramref name="combine"/> pairwise over two arrays (equal lengths required) or an
    /// array and a scalar (broadcast). Elements must be numbers or bools (which read as 0/1) — or
    /// complex, when the operator supplies a <c>complexOp</c>.
    /// </summary>
    /// <remarks>
    /// <c>staysReal</c> names the pairs whose answer is real (M81). A real pair outside it takes the
    /// complex arm, so one negative base with a fractional exponent promotes its own element rather
    /// than the whole array — unlike the unary family, where the whole array promotes, because there
    /// every element takes the same function and here each pair is its own question.
    /// </remarks>
    private static JgsValue[] Broadcast(JgsValue left, JgsValue right, Func<double, double, JgsValue> combine, string symbol, int line, int column, Func<Complex, Complex, Complex>? complexOp = null, bool byRealPart = false, Func<double, double, bool>? staysReal = null)
    {
        // Nested arrays recurse, so matrices (arrays of row arrays) broadcast elementwise too:
        // M + M pairs rows, M + scalar spreads the scalar across every row.
        JgsValue Element(JgsValue a, JgsValue b) =>
            a.Type == JgsType.Array || b.Type == JgsType.Array
                ? JgsValue.Array(Broadcast(a, b, combine, symbol, line, column, complexOp, byRealPart, staysReal))

                // The relational operators order complex numbers by their real parts, which is what
                // byRealPart says: a complex element here is not an error but a number with an
                // imaginary part that this particular operator has no use for.
                : byRealPart && (a.Type == JgsType.Complex || b.Type == JgsType.Complex)
                    ? combine(
                        RequireComplex(a, symbol, line, column).Real,
                        RequireComplex(b, symbol, line, column).Real)
                : a.Type == JgsType.Complex || b.Type == JgsType.Complex
                    || (staysReal is not null && !staysReal(
                            RequireNumber(a, symbol, line, column), RequireNumber(b, symbol, line, column)))
                    ? JgsValue.ComplexNum(RequireComplexOp(complexOp, symbol, line, column)(
                        RequireComplex(a, symbol, line, column), RequireComplex(b, symbol, line, column)))
                    : combine(RequireNumber(a, symbol, line, column), RequireNumber(b, symbol, line, column));

        if (left.Type == JgsType.Array && right.Type == JgsType.Array)
        {
            JgsValue[] a = left.BoxedElements();
            JgsValue[] b = right.BoxedElements();
            if (a.Length != b.Length)
            {
                throw new JgsRuntimeException(line, column,
                    $"Cannot apply '{symbol}' to arrays of different lengths ({a.Length} and {b.Length}).");
            }

            var result = new JgsValue[a.Length];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = Element(a[i], b[i]);
            }

            return result;
        }

        // One side is a scalar; broadcast it across the array.
        bool arrayOnLeft = left.Type == JgsType.Array;
        JgsValue[] array = (arrayOnLeft ? left : right).BoxedElements();
        JgsValue scalar = arrayOnLeft ? right : left;
        var broadcast = new JgsValue[array.Length];
        for (int i = 0; i < broadcast.Length; i++)
        {
            broadcast[i] = arrayOnLeft ? Element(array[i], scalar) : Element(scalar, array[i]);
        }

        return broadcast;
    }

    private JgsValue MapNumeric(JgsValue value, Func<double, double> op, string symbol, int line, int column,
                                Func<Complex, Complex>? complexOp = null, PackedMath.UnaryOp? vectorOp = null)
    {
        if (IsNumericScalar(value))
        {
            return JgsValue.Number(op(value.AsNumber));
        }

        if (value.Type == JgsType.Complex && complexOp is not null)
        {
            return JgsValue.ComplexNum(complexOp(value.AsComplex));
        }

        if (value.Type == JgsType.Array)
        {
            if (value.IsPacked)
            {
                // The same arithmetic runs over the flat buffer — bit-identical results with no
                // per-element boxing (bools read as 0/1, and the result kind is Number, exactly as
                // the boxed branch produces). A named kernel gets there without a delegate call per
                // element as well (M92); the delegate is the fallback for operators without one.
                NumericBuffer dest = JgsPacking.Allocate(value.ArrayLength);
                if (vectorOp is { } kernel)
                {
                    PackedMath.UnaryTiered(kernel, value.AsBuffer, dest, _cancelCheck);
                }
                else
                {
                    PackedMath.Map(value.AsBuffer, dest, op, _cancelCheck);
                }

                return KeepShape(value, JgsValue.Packed(dest));
            }

            if (value.IsPackedComplex && complexOp is not null)
            {
                // A planar array maps both planes; the answer keeps no complex flag (ADR 0364).
                return KeepShape(value, JgsBuiltins.MapPlanesDroppingFlag(value.AsPackedComplex, complexOp));
            }

            JgsValue[] source = value.AsArray;
            var result = new JgsValue[source.Length];
            for (int i = 0; i < result.Length; i++)
            {
                // Recurse so nested arrays map elementwise as well.
                result[i] = MapNumeric(source[i], op, symbol, line, column, complexOp, vectorOp);
            }

            return KeepShape(value, JgsValue.Array(result));
        }

        throw new JgsRuntimeException(line, column, $"Operator '{symbol}' needs a number or numeric array, but got {value.TypeName}.");
    }

    /// <summary>Whether the value reads as a number in arithmetic: a number, or a bool (0/1).</summary>
    private static bool IsNumericScalar(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool;

    private static double RequireNumber(JgsValue value, string symbol, int line, int column)
    {
        if (!IsNumericScalar(value))
        {
            throw new JgsRuntimeException(line, column, $"Operator '{symbol}' needs numbers, but an array element was a {value.TypeName}.");
        }

        return value.AsNumber;
    }

    private static Complex RequireComplex(JgsValue value, string symbol, int line, int column)
    {
        if (!IsComplexOrNumeric(value))
        {
            throw new JgsRuntimeException(line, column, $"Operator '{symbol}' needs numbers, but an array element was a {value.TypeName}.");
        }

        return value.AsComplex;
    }

    /// <summary>
    /// An index value as a 0-based element position, counted from the dialect's base — 0 in JGS
    /// (ADR 0028), 1 in MATLAB. Both spellings, <c>a[i]</c> and <c>a(i)</c>, share it.
    /// </summary>
    private int ToIndex(JgsValue index, int length, int line, int column)
    {
        if (index.Type != JgsType.Number)
        {
            throw new JgsRuntimeException(line, column, $"An index must be a number, but got a {index.TypeName}.");
        }

        return PackedOps.ToIndex(index.AsNumber, length, Dialect.IndexBase, line, column);
    }

    private void Tick()
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (++_steps > MaxSteps)
        {
            throw new JgsRuntimeException(0, 0, "Step limit exceeded (the script ran too long — check for an infinite loop).");
        }

        // A statement boundary is a drain point for timers (V6, #105): a due callback runs here,
        // between two statements, and never inside one.
        if (Timers is { Armed: true } timers)
        {
            timers.Drain();
        }

        // And for destructors (V10, ADR 0171): what the statement before dropped the last holder
        // of, or made and never bound, is destroyed here — after that statement, before this one.
        if (Lifetimes.HasPending)
        {
            Lifetimes.Drain(_blockDepth);
        }

        if (_writeOwners.Count > 0)
        {
            _writeOwners.Clear();
        }

        // And for the window's components (app-building plan, U1): what the last statement changed
        // goes out as a frame, unless the previous frame is still on its way.
        ScriptComponentFrames.FlushIfChanged();
    }

    /// <summary>
    /// The boundary between two passes of a loop the walker runs: the same drain points as
    /// <see cref="Tick"/>, at the body's depth — the loop statement itself is still running, and
    /// what it made and holds (a cell literal it walks) must not be destroyed under it (V10).
    /// </summary>
    private void IterationTick()
    {
        _blockDepth++;
        try
        {
            Tick();
        }
        finally
        {
            _blockDepth--;
        }
    }

    private static string TokenText(TokenType type) => type switch
    {
        TokenType.Less => "<",
        TokenType.LessEqual => "<=",
        TokenType.Greater => ">",
        TokenType.GreaterEqual => ">=",
        _ => type.ToString(),
    };

    /// <summary>The user-facing symbol for a binary operator (matches the boxed paths' messages).</summary>
    private static string OperatorSymbol(TokenType type) => type switch
    {
        TokenType.Plus => "+",
        TokenType.Minus => "-",
        TokenType.Star => "*",
        TokenType.Slash => "/",
        TokenType.Percent => "%",
        TokenType.Caret => "^",
        _ => TokenText(type),
    };

    private readonly struct Completion
    {
        public static readonly Completion Normal = new(CompletionKind.Normal, JgsValue.Null, 0, 0);

        private Completion(CompletionKind kind, JgsValue value, int line, int column)
        {
            Kind = kind;
            Value = value;
            Line = line;
            Column = column;
        }

        public CompletionKind Kind { get; }

        public JgsValue Value { get; }

        public int Line { get; }

        public int Column { get; }

        public static Completion MakeReturn(JgsValue value) => new(CompletionKind.Return, value, 0, 0);

        public static Completion MakeBreak(int line, int column) => new(CompletionKind.Break, JgsValue.Null, line, column);

        public static Completion MakeContinue(int line, int column) => new(CompletionKind.Continue, JgsValue.Null, line, column);
    }
}
