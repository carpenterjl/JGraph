# ADR 0412 — The dialect a thread reads is scoped to the session that set it

## Status

Accepted, 2026-12-08. Open item 328, ADR 0362's "Still open" (chips wave 12, lane 12H).

## Context

- **The leftover.** `JgsRunningDialect.ThreadIsMatlab` is a `[ThreadStatic]` bool. Building a slot set it
  (`JgsBuiltins.CreateGlobals`, the `Interpreter` constructor over a bare workspace), every body entry
  set it, and every body exit set it to the slot's previous dialect - the session's. Nothing ever cleared
  it, so a thread that once built or ran a MATLAB session read MATLAB for good. ADR 0362 moved two readers
  that host code reaches (the plot-box hook, the MAT-file writer) to `ThreadRunsMatlab`; 424 mentions of
  `ThreadIsMatlab` remained in `src`.
- **Who reads it.** By file family: 266 in builtin bodies (`JgsBuiltins.*`), 115 in the graphics layer
  (`JgsGraphicsProperties.*`, the handle registry, the categorical charts, the annotation pane, figure
  chrome, ruler ticks), 18 in the interpreter's evaluation (`Interpreter.*`, `PackedOps`), 13 in values
  (`JgsValue`'s nested display and `IsTruthy`, `JgsValueColumn`, `JgsTime`, `JgsCategorical`, `JgsClass`),
  9 in files and output (`save`'s version, the `.fig` writer, `fopen`'s modes, the warning writer), 3 in
  `JgsRunner` (`whos`, the table constructors' names).
- **Where they are reached from.** The interpreter's evaluation only inside a body. Builtins from code (a
  body), and from host code three ways: a deployed component's client (`JgsReplSession.CallFunction`
  feval-ing a builtin by name on the runtime's engine thread), a C# caller holding a builtin's delegate
  (tests), and a session's own host work that calls one (`AnalyzeDependencies`). The graphics layer and
  the value display from code, and from host code on purpose: the app's Workspace pane
  (`GetVariables` on the UI thread, `JgsValue`'s nested summaries), a run's variable snapshot
  (`JgsRunner.SnapshotGlobals`), the App Designer canvas (`DesignRuntime` on the UI thread), the
  property inspector and window-made objects on the UI thread while the prompt session lives.
- **What went wrong.** Three things. (1) A session that ended - a one-shot `JgsRunner` run returning, a
  prompt session disposed or cleared, a component's session ended - left its dialect on every thread it
  had touched, so a builtin a C# caller reached there later read MATLAB. (2) The session built last on a
  thread decided for every session's host work there: a component's client calling a builtin on an
  engine thread where a JGS session was built after the component read JGS. (3) A session built inside a
  body (a nested run, a component a script uses) flipped the running code's dialect from its build on,
  and the inner session's last exit left the inner dialect behind for the rest of the outer builtin.

## Decision

### Body entries put back what the thread read (`JgsRunningDialect.Enter`, `Leave`, `Saved`)

`Interpreter.EnterDialect` calls the slot's `Enter(dialect)`, which returns what the thread read before
(the owning slot and its reading, `Saved`) and sets the thread to the entered code; `DialectContext`
carries it and its `Dispose` calls `Leave(previous, saved)`. The exit puts back the saved reading when the
slot it belonged to is alive, so code of one session running inside another's builtin hands the outer
code its own dialect back. With nothing live saved (a fresh thread, an ended session) the thread keeps
this slot's previous dialect, as it did before: the script thread reads the prompt session after a
statement, until that session ends. `t_entered`, the count `ThreadRunsMatlab` reads, moved into the same
two calls (the static `Enter()`/`Leave()` are gone).

### A session's host calls name their session (`JgsRunningDialect.Host`, `HostScope`)

`Host()` sets the thread to the slot's session dialect until the scope ends, and puts back what it read
as an exit does. It is not a body: `ThreadRunsMatlab` stays false in it. The host calls that take one:
`JgsReplSession`'s statement (`Execute`, both forms), `CallFunction` (a component's client), the idle drain
(`DrainGraphicsEvents`, timers and queued callbacks), `GetVariables` (the Workspace pane), the designer's
`Execute(Action)` and its three script-thread jobs (`CaptureAppAsync`, `CheckComponentAsync`,
`AnalyzeDependenciesAsync`); a whole `JgsRunner.Run` from its interpreter's construction to its `finally`
(the snapshot and the `-batch` error report included); and `DesignRuntime`'s `Scope`, which every one of
its operations enters.

### A session ends (`JgsRunningDialect.End`)

`End()` marks the slot ended. Outside every body a thread whose reading belongs to an ended slot reads
JGS: `ThreadIsMatlab` is `t_matlab && (t_entered > 0 || t_owner is not { _ended: true })`. The thread that
built the slot as host code is handed back the live slot it read before (`_displaced`), so a JGS session
built and ended after a live MATLAB one gives the thread back to MATLAB. Callers: `JgsRunner.Run`'s
`finally` for a plain run (a debugged run's workspace stays with its debug session), `JgsReplSession.Clear`
before its rebuild and `DisposeAsync` (so a component's `End` and a test's session disposal end it), and
`DesignRuntime.Dispose`. Code of an ended session that still runs (a callback, a timer) is a body and reads
its own dialect.

### A slot built by running code leaves the running code alone

The constructor sets the thread only when no body and no host call is running on it (`t_entered == 0` and
`t_hosted == 0`). A slot built by host code still makes the thread read its session until it ends - the
app's UI thread reads the prompt session it built, and a test's `new JgsRunningDialect(JgsDialect.Matlab)`
still stands in for a session's leftover. Setting `Current` directly still sets the thread (tests reset it
so).

### No reader was edited

Every reader keeps reading `ThreadIsMatlab`; none needed a reading of its own under the scoped rule. What
changed for them is only where the flag comes from: inside a body the code's dialect (unchanged, but now
exact across nested sessions), in a host call its session's, and elsewhere a live session's or JGS.

## Consequences

- New `ThreadDialectScopeTests` (8 cases): a thread whose MATLAB `JgsRunner` run ended reads JGS and the
  run's own `realsqrt`, called from C#, refuses `realsqrt(-1)` in JGS's words; a live MATLAB session keeps
  MATLAB on the thread that built it until it is disposed; the Workspace listing keeps the MATLAB nested
  display after a JGS slot is built on the thread; a component's `CallFunction` of a builtin answers in the
  component's dialect after a session of the other dialect was built (both ways); sessions built one after
  another hand the thread back as they end, out of order included; a session built and run inside another
  session's builtin leaves the outer code's dialect before, during and after (both ways); code of an ended
  session still runs in its dialect.
- The two-thread-statics read of `ThreadIsMatlab` costs a second thread-static read only when the thread
  reads MATLAB outside a body; inside a body it is one more compare. A body entry saves and restores two
  thread-statics where it set one.
- Host code on the UI thread still reads the live prompt session's dialect where it is not one of the
  host calls above (the property inspector, a `.fig` saved from a window, an object made by a window); it
  did so before, and ADR 0362's two readers ask `ThreadRunsMatlab`.

## Divergences

None opened or closed.

## Still open

- **Host code on the UI thread that is not session work** (a `.graph` read, an object a window makes, the
  property inspector) reads the live prompt session's dialect, as before. Scoping it strictly (no reading
  outside a body or a host call) needs each app path to name its session and a window check of each.
- **A slot ended on another thread than the one that built it** leaves the building thread reading JGS
  rather than the slot it displaced there.
