using JGraph.Api;
using JGraph.Scripting.Jgs.Devices;
using JGraph.Scripting.Jgs.Net;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The part of the engine's state that lives in statics but that R2025b keeps per deployed
/// component (compiler and SDK plan, stage K4): the figure registry, the graphics handles and what
/// they carry (groups, root defaults, detached components, the callback and click history), the
/// display <c>format</c>, the installed callback dispatcher, (stage K5) the callbacks its windows
/// queued that have not run yet, and (ADR 0388) the script thread's queues of .NET's work from other
/// threads and of its devices' callbacks.
/// </summary>
/// <remarks>
/// <para>
/// <c>record-k4.ps1</c> ran two instances of one R2025b .NET component and a second component in one
/// process (<c>recordings/k4_client.out.txt</c>): a figure one component made was not among the
/// second's, and <c>format long</c> in one left the other's short, while the two instances of one
/// component shared both. Everything else that differed per component (the workspace, globals,
/// persistent variables, the random stream, the warning state, the current folder, user data) is
/// already a session's own in JGraph.
/// </para>
/// <para>
/// The runtime runs every component's call on one engine thread, as R2025b serializes them, and
/// before a call for a component other than the last one it takes the last one's state out with
/// <see cref="Take"/> and puts this one's in with <see cref="Put"/>. Nothing here is safe to swap
/// while a call runs. <see cref="Take"/> and <see cref="Put"/> run on that thread: the .NET and
/// device queues are the calling thread's.
/// </para>
/// <para>
/// The .NET and device queues move as objects, not as their contents: a listener, a delegate or a
/// device object holds the queue of the component it was made in, so what it queues while that
/// component is held aside waits there, and <see cref="HasEvents"/> sees it.
/// </para>
/// </remarks>
internal sealed class JgsProcessState
{
    private readonly object _figures;
    private readonly object _handles;
    private readonly (JgsNumberFormat.Mode Current, bool Explicit) _format;
    private readonly JgsCallbackDispatcher? _dispatcher;
    private readonly GraphicsEvent[] _events;
    private readonly NetCallbackQueue? _net;
    private readonly DeviceEventQueue? _devices;

    private JgsProcessState(
        object figures, object handles, (JgsNumberFormat.Mode, bool) format, JgsCallbackDispatcher? dispatcher, GraphicsEvent[] events,
        NetCallbackQueue? net, DeviceEventQueue? devices)
    {
        _figures = figures;
        _handles = handles;
        _format = format;
        _dispatcher = dispatcher;
        _events = events;
        _net = net;
        _devices = devices;
    }

    /// <summary>
    /// Whether callbacks are waiting in this state, taken out: its windows' (as they were when it was
    /// taken), or .NET's and its devices' (queued since as well). They run when it is put back.
    /// </summary>
    public bool HasEvents => _events.Length > 0 || _net is { HasWork: true } || _devices is { HasWork: true };

    /// <summary>Whether callbacks are waiting for the live state, on the calling (engine) thread: what <see cref="HasEvents"/> asks of one taken out.</summary>
    public static bool LiveHasEvents =>
        ScriptEventQueue.Count > 0 || NetCallbackQueue.CurrentHasWork || DeviceEventQueue.CurrentHasWork;

    /// <summary>
    /// Moves the state out and leaves the process as a fresh session finds it: no figures, no
    /// handles, the default format, no dispatcher, no callbacks waiting, and no .NET or device queue
    /// on the calling thread.
    /// </summary>
    public static JgsProcessState Take()
    {
        JgsCallbackDispatcher? dispatcher = JgsCallbackDispatcher.Installed;
        JgsCallbackDispatcher.Install(null);
        object handles = JgsHandleRegistry.TakeState();
        object figures = JG.TakeState();
        return new JgsProcessState(
            figures, handles, JgsNumberFormat.Take(), dispatcher, ScriptEventQueue.Take(), NetCallbackQueue.TakeCurrent(), DeviceEventQueue.TakeCurrent());
    }

    /// <summary>Puts this state back in place of the process's, which <see cref="Take"/> should have moved out first.</summary>
    public void Put()
    {
        JG.PutState(_figures);
        JgsHandleRegistry.PutState(_handles);
        JgsNumberFormat.Put(_format);
        JgsCallbackDispatcher.Install(_dispatcher);
        ScriptEventQueue.Put(_events);
        NetCallbackQueue.PutCurrent(_net);
        DeviceEventQueue.PutCurrent(_devices);
        ScriptComponentFrames.Rescan();
    }

    /// <summary>
    /// Drops the .NET work and device callbacks the live state's queues hold, its component having
    /// ended (ADR 0388): nothing can drain them any more, and a delegate's thread waiting on one is
    /// released with an error. Engine thread, the ending component live.
    /// </summary>
    public static void AbandonLiveQueues()
    {
        NetCallbackQueue.TakeCurrent()?.Abandon();
        DeviceEventQueue.TakeCurrent()?.Clear();
    }
}
