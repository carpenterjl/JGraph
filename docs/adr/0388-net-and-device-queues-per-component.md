# ADR 0388 — .NET's events and a device's callbacks per deployed component

## Status

Accepted, 2026-12-01. Open item 179 (chips wave 9, lane 9G). Follows ADR 0261 (stage K5), whose
"Still open" named it.

## Context

K5 (ADR 0261) made the graphics callback queue part of what the JGraph Runtime moves out and in per
deployed component (`JgsProcessState`), so a click on a window runs in the component that owns the
window. The idle drain empties two more queues, and both were still the script thread's alone:

- **`NetCallbackQueue`** (ADR 0178): a listener's callback for a .NET event raised on another
  thread, and a delegate made from a function handle that another thread invoked.
- **`DeviceEventQueue`** (device classes plan): a device's `BytesAvailableFcn`, `ErrorOccurredFcn`,
  hot-plug and report callbacks, posted from reader threads.

Each is found through a thread-static, one per script thread, and a listener, delegate or device
object takes the queue of the thread that made it. The runtime runs every component's calls on one
engine thread, so every component shared one queue of each kind: a callback was drained by
whichever component was live at the drain point (another component's `pause`, or the next call's),
with that component's figures, handles, format and dispatcher in place. Between calls nothing drained
them at all: the runtime's idle work asked only whether the graphics queue held events, and nothing
woke the engine when .NET or a device queued work unless a window had been shown first (that is
what installs the event queue's pump).

What R2025b does was not measured here: it would take a .NET assembly built by R2025b's compiler,
whose programs this wave may not run. The decision follows ADR 0178 (R2025b runs such work at its idle
prompt) and ADR 0261 (between a client's calls is the runtime's idle prompt, measured there for a
timer, `k5_client`).

## Decision

### The two queues move with a component's state

- **`JgsProcessState`** takes the engine thread's .NET queue and device queue out with the rest
  (`NetCallbackQueue.TakeCurrent`, `DeviceEventQueue.TakeCurrent`) and puts them back
  (`PutCurrent`). The queues move as objects: a listener, a delegate or a device object keeps the
  queue of the component it was made in, so what it queues while that component is held aside waits
  in that component's queue, and a drain point (`pause`, `drawnow`, `getframe`, the idle drain)
  empties only the live component's.
- **`HasEvents`** of a state held aside counts what its .NET and device queues hold now, not only the
  window events taken out with it; **`LiveHasEvents`** asks the same of the live state.
- **Blocked in .NET stays the thread's.** The count of .NET calls the script thread is inside,
  which a delegate invoked on another thread reads to give up as `JGraph:NET:DelegateDeadlock`, is
  one per thread, shared by every component's queue on it: a delegate of a component held aside
  still gives up when the live component has the thread blocked in .NET, as it did with one queue.

### Between calls

- **The runtime's idle work** (`JgRuntime.RunIdle`) makes a component live and runs its idle drain
  when its .NET or device queue holds work, as for its windows' events.
- **A work pump.** `ScriptEventQueue.InstallWorkPump` is a second pump, poked when .NET or a device
  queues work and not when a window does, which leaves `PumpInstalled` (what `waitfor` reads to wait
  or return at once) alone. The runtime installs it when it starts, so the engine wakes to drain a
  component's .NET and device work between calls whether or not it shows windows.

### When a component ends

`ComponentSession.End` abandons the ending component's .NET and device queues
(`JgsProcessState.AbandonLiveQueues`): device events are dropped, and a delegate's thread waiting
on a request is released with an `InvalidOperationException` ("The component the script callback
belongs to has ended...") rather than left waiting for a drain that cannot come. A .NET object that
outlives the component and raises its event again finds the queue abandoned and nothing is queued.

### A single-session process

The application, `jgraph.exe` and the test lanes never take or put a process state, and never install
the work pump, so they keep one queue of each kind per script thread, drained as before.

## Consequences

- In the runtime, a component's .NET events, delegates and device callbacks now run between its
  client's calls, in that component's state, where before they waited for some later call's drain
  point, in whichever component's state was live. This holds for a process with one component too.
- During one component's call that pauses, only that component's .NET and device callbacks run; a
  callback of another component waits until the call is over, as a window's report about a component
  that is not live does (ADR 0261).

## Measured

- **`ComponentQueuesTests`** (3): two components in one process, each listening to a .NET publisher
  raising its event from a thread of the test's and holding a simulated serial port
  (`jgraph.internal.devicesim`) whose bytes arrive from a thread of the test's, one with one
  invisible figure and one with two. Each callback prints the figures it sees:
  - between calls, an event and a byte of `a`'s while `b` is live, while `a` is, `b`'s while `a`
    is, and both components' while neither is (a third component opened and closed), each run in
    its own component, with no call made;
  - during `a`'s `pause`, `a`'s run inside it and `b`'s only after it, in `b`'s state;
  - a waiting delegate's thread is released with an error when its component's queue is abandoned.

  With the queues left out of the swap and the work pump not installed, the first two fail as the
  item describes: nothing drains between calls, and `b`'s event runs inside `a`'s pause with `a`'s
  one figure.
- **The touched areas pass**: 230 tests in the runtime classes (`DesktopRoutingTests` among them),
  the .NET interop classes (stages 1 to 6), the wait, callback and batch-runner classes and the
  `serial_callbacks` fixture (its simulated port), in the packed and boxed lanes; and 64 in the
  uicontrol, dialog, menu, component and app classes whose events go through the pump.

## Divergences

None recorded: R2025b's answers in a process with more than one component were not measured.

## Still open

- **What R2025b does** with a component's .NET event or device callback that fires while another
  component's call pauses (runs it there, in its own workspace, or holds it until the call ends) was
  not measured; it needs a .NET assembly built by R2025b's compiler and a client that runs it.
- **Two components listening to one .NET object** share one subscription per object and event
  (`NetEventSubscription`, ADR 0178), which holds the queue of the component that listened first:
  both components' listeners run in that component's state. Giving each listener its own queue would
  separate them.
- **An event raised on the engine thread itself** (inside a .NET call the live component made) runs its
  listeners at once, in the live component's state, whichever component listened.
