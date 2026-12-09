namespace JGraph.Scripting.Jgs;

/// <summary>
/// The dialect of the code that is running, as one slot the interpreter swaps at every entry into a
/// body of code and every built-in reads at the call (V11, ADR 0172). Code carries its dialect: a
/// function, an anonymous function, a script and a class method record the dialect of the file they
/// were parsed from, and every call enters that dialect for its body, restoring the caller's on
/// exit, an error included. What a built-in does with an index, a format string, a bracket or a
/// binding is a property of the code that called it, not of the session that registered it, so
/// the registrars capture this slot rather than the dialect the session was built with — which
/// stays readable as <see cref="Session"/> for the few things that are the session's own: the
/// prompt's parser, the completion engine, and the shadowing warning a JGS session never raises.
/// </summary>
/// <remarks>
/// The members mirror <see cref="JgsDialect"/>'s so a registrar's <c>dialect.IndexBase</c> reads
/// the running value unchanged, and the implicit conversion hands the running dialect to any helper
/// typed <see cref="JgsDialect"/> at the moment of the call.
/// </remarks>
internal sealed class JgsRunningDialect
{
    /// <summary>
    /// Creates the slot over the dialect the session was built with; the running dialect starts as it.
    /// A slot built by host code - no body of code and no session's host call running on the thread -
    /// makes the thread read its session until the session ends (<see cref="End"/>), which hands the
    /// thread back what it read before. One built by running code (a session made inside a body: a
    /// nested run, a component a script calls) leaves the running code's dialect alone (open item 328, ADR 0412).
    /// </summary>
    public JgsRunningDialect(JgsDialect session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Session = session;
        _current = session;
        if (t_entered == 0 && t_hosted == 0)
        {
            _builtOn = Environment.CurrentManagedThreadId;
            _displaced = t_owner is { _ended: false } owner ? owner : null;
            _displacedMatlab = _displaced is not null && t_matlab;
            t_owner = this;
            t_matlab = session.IsMatlab;
        }
    }

    /// <summary>The dialect the session was built with — the host's, never the running code's.</summary>
    public JgsDialect Session { get; }

    /// <summary>
    /// The dialect of the code running now; the interpreter swaps it at every body entry
    /// (<see cref="Enter"/>, <see cref="Leave"/>). Set directly, it also becomes what this thread reads.
    /// </summary>
    public JgsDialect Current
    {
        get => _current;
        set
        {
            _current = value;
            t_owner = this;
            t_matlab = value.IsMatlab;
        }
    }

    private JgsDialect _current = null!;

    /// <summary>Whether the session this slot belongs to has ended (<see cref="End"/>): a thread it was left on reads JGS.</summary>
    private volatile bool _ended;

    /// <summary>The thread that built the slot as host code, or 0; only that thread is handed back <see cref="_displaced"/> at the end.</summary>
    private readonly int _builtOn;

    /// <summary>The live slot the building thread read before this one, and its reading; the thread gets them back at <see cref="End"/>.</summary>
    private JgsRunningDialect? _displaced;

    private readonly bool _displacedMatlab;

    [ThreadStatic]
    private static bool t_matlab;

    /// <summary>The slot whose session <see cref="t_matlab"/> was last set for on this thread - a body entry, a host call, or the build.</summary>
    [ThreadStatic]
    private static JgsRunningDialect? t_owner;

    /// <summary>
    /// Whether the code this thread last entered is MATLAB's, for a static helper with no slot in hand
    /// (the arity checks, ADR 0214): set at every body entry and put back at its exit. Outside every
    /// body it is the reading of the live session that last ran code, made a host call, or was built
    /// on the thread, and JGS once that session has ended (open item 328, ADR 0412): a builtin a C#
    /// caller reaches on a thread whose MATLAB session is gone answers as JGS.
    /// </summary>
    internal static bool ThreadIsMatlab => t_matlab && (t_entered > 0 || t_owner is not { _ended: true });

    /// <summary>How many bodies of code this thread is inside now: the interpreter's entries count it.</summary>
    [ThreadStatic]
    private static int t_entered;

    /// <summary>How many of a session's host calls (<see cref="Host"/>) this thread is inside now.</summary>
    [ThreadStatic]
    private static int t_hosted;

    /// <summary>
    /// Whether MATLAB code is running on this thread now - <see cref="ThreadIsMatlab"/> inside a body
    /// the interpreter entered, and false outside every run (open items 155 and 164, ADR 0362).
    /// <see cref="ThreadIsMatlab"/> outside a body reads the live session the thread last served, so
    /// host code on the app's UI thread reads the prompt session's dialect. A reader reachable from
    /// code no script is running - the hook every new axes in the process passes through, the MAT-file
    /// writer's static API - asks this instead.
    /// </summary>
    internal static bool ThreadRunsMatlab => t_entered > 0 && t_matlab;

    /// <summary>What a thread read before an entry or a host call: put back when it ends.</summary>
    internal readonly record struct Saved(JgsRunningDialect? Owner, bool Matlab);

    /// <summary>
    /// Enters a body of code in <paramref name="dialect"/> on this thread: the slot runs it and the thread
    /// reads it until <see cref="Leave"/>, which takes the answer of this call.
    /// </summary>
    internal Saved Enter(JgsDialect dialect)
    {
        var saved = new Saved(t_owner, t_matlab);
        _current = dialect;
        t_owner = this;
        t_matlab = dialect.IsMatlab;
        t_entered++;
        return saved;
    }

    /// <summary>
    /// Leaves a body of code: the slot runs <paramref name="previous"/> again, and the thread reads what it
    /// read before the entry - the dialect of the code around it, another session's included.
    /// </summary>
    internal void Leave(JgsDialect previous, Saved saved)
    {
        _current = previous;
        t_entered--;
        Restore(saved, previous);
    }

    /// <summary>
    /// A session's host call on this thread (a statement, a component's call, an idle drain, a workspace
    /// listing, a one-shot run): the thread reads the session's dialect until the scope ends, whatever
    /// another session built on the thread since left there (open item 328, ADR 0412). Not a body of
    /// code: <see cref="ThreadRunsMatlab"/> stays false in it.
    /// </summary>
    internal HostScope Host()
    {
        var saved = new Saved(t_owner, t_matlab);
        t_owner = this;
        t_matlab = Session.IsMatlab;
        t_hosted++;
        return new HostScope(this, saved);
    }

    /// <summary>The token <see cref="Host"/> hands out; disposing it puts back what the thread read before.</summary>
    internal readonly struct HostScope(JgsRunningDialect slot, Saved saved) : IDisposable
    {
        /// <inheritdoc />
        public void Dispose()
        {
            if (slot is null)
            {
                return; // default: no scope was entered
            }

            t_hosted--;
            slot.Restore(saved, slot.Session);
        }
    }

    /// <summary>
    /// Puts back what the thread read before an entry or a host call. With nothing live before it (a fresh
    /// thread, or a session that has ended since), the thread keeps this slot's <paramref name="after"/> as
    /// its reading until this session ends - the prompt session's dialect for the UI thread's workspace
    /// display, as it read before ADR 0412.
    /// </summary>
    private void Restore(Saved saved, JgsDialect after)
    {
        if (saved.Owner is { _ended: false })
        {
            t_owner = saved.Owner;
            t_matlab = saved.Matlab;
        }
        else
        {
            t_owner = this;
            t_matlab = after.IsMatlab;
        }
    }

    /// <summary>
    /// Ends the session the slot belongs to (a one-shot run returning, a prompt session cleared or
    /// disposed, a designer runtime disposed): every thread it was left on reads JGS outside a body
    /// from now on, and the thread that built it reads again what it read before (open item 328, ADR 0412).
    /// Code that still runs in the slot later (a callback of the ended session) reads its own dialect.
    /// </summary>
    internal void End()
    {
        _ended = true;
        if (ReferenceEquals(t_owner, this) && t_entered == 0 && t_hosted == 0 && _builtOn == Environment.CurrentManagedThreadId)
        {
            t_owner = _displaced;
            t_matlab = _displaced is not null && _displacedMatlab;
        }

        _displaced = null;
    }

    /// <inheritdoc cref="JgsDialect.Name"/>
    public string Name => Current.Name;

    /// <inheritdoc cref="JgsDialect.IndexBase"/>
    public int IndexBase => Current.IndexBase;

    /// <inheritdoc cref="JgsDialect.RequireLet"/>
    public bool RequireLet => Current.RequireLet;

    /// <inheritdoc cref="JgsDialect.PercentComment"/>
    public bool PercentComment => Current.PercentComment;

    /// <inheritdoc cref="JgsDialect.QuoteTranspose"/>
    public bool QuoteTranspose => Current.QuoteTranspose;

    /// <inheritdoc cref="JgsDialect.CopyOnAssign"/>
    public bool CopyOnAssign => Current.CopyOnAssign;

    /// <inheritdoc cref="JgsDialect.MatlabFunctions"/>
    public bool MatlabFunctions => Current.MatlabFunctions;

    /// <inheritdoc cref="JgsDialect.MatlabBlocks"/>
    public bool MatlabBlocks => Current.MatlabBlocks;

    /// <inheritdoc cref="JgsDialect.CellBraceSyntax"/>
    public bool CellBraceSyntax => Current.CellBraceSyntax;

    /// <inheritdoc cref="JgsDialect.FunctionScope"/>
    public bool FunctionScope => Current.FunctionScope;

    /// <inheritdoc cref="JgsDialect.ConcatenatesBrackets"/>
    public bool ConcatenatesBrackets => Current.ConcatenatesBrackets;

    /// <inheritdoc cref="JgsDialect.IsMatlab"/>
    public bool IsMatlab => Current.IsMatlab;

    /// <inheritdoc cref="JgsDialect.HasStringArrays"/>
    public bool HasStringArrays => Current.HasStringArrays;

    /// <summary>The running dialect, for a helper typed <see cref="JgsDialect"/> — read at the call, never earlier.</summary>
    public static implicit operator JgsDialect(JgsRunningDialect running) => running.Current;
}
