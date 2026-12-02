using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Objects;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The graphics leftovers of ADR 0382 the builtins carry (open item 354, ADR 0395): what a
/// MATLAB-dialect <c>plot3</c> does to its axes.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// The mark a maker's refusal carries when R2025b leaves what the call made drawn: the wrapper
    /// that takes back a refused call's objects (<c>MakeWithProperties</c>) lets it through.
    /// </summary>
    internal const string KeepsWhatWasMade354 = "JGraph.KeepsWhatWasMade";

    /// <summary>
    /// A MATLAB-dialect histogram's <c>FaceColor</c> option (open item 354, ADR 0395; probe p9cc): a
    /// stairs histogram refuses any face but <c>'none'</c>, and R2025b leaves the histogram drawn,
    /// a stairs one with its face <c>'none'</c>, whichever order the options came in. The refusal is
    /// handed back to be thrown once the histogram is otherwise made, marked to be kept.
    /// </summary>
    private static JgsRuntimeException? WriteHistogramFaceKept354(HistogramPlot plot, JgsValue face, int line, int col)
    {
        try
        {
            JgsGraphicsProperties.WriteHistogramFace348(JgsHandleRegistry.EntryFor(plot), face, line, col);
            return null;
        }
        catch (JgsRuntimeException refusal) when (refusal.Identifier == "MATLAB:histogram:InvalidStairsFaceColor")
        {
            refusal.Data[KeepsWhatWasMade354] = true;
            return refusal;
        }
    }

    /// <summary>How deep this thread is in a MATLAB-dialect <c>plot3</c> that settles its axes afterwards.</summary>
    [ThreadStatic]
    private static int t_plot3Settling354;

    /// <summary>
    /// A MATLAB-dialect <c>plot3</c> (open item 354, ADR 0395; probe p9ca): into a held axes it keeps
    /// the view, the grid and the box as they were (a 2-D axes stays 2-D, the line seen from above);
    /// into a replaced axes it turns the view 3-D and leaves the grid and the box off, where this
    /// build's 3-D verbs turn both on. A cell as the first data argument is R2025b's refusal.
    /// </summary>
    private static JgsValue Plot3Settled354(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count > 0 && args[0].Type == JgsType.Cell)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:plot3:InvalidFirstInput", "Invalid data argument.");
        }

        AxesModel? before = JG.CurrentAxesOrNull;
        bool held = before is not null && JG.IsHolding;
        bool was3D = before?.Is3D ?? false;
        (bool X, bool Y, bool Z) grid = before is null ? default : (before.Grid.ShowMajorX, before.Grid.ShowMajorY, before.Grid.ShowMajorZ);
        bool frame = before?.FrameVisible ?? false;

        JgsValue made;
        t_plot3Settling354++;
        try
        {
            made = Plot3(args, line, col);
        }
        finally
        {
            t_plot3Settling354--;
        }

        AxesModel? after = JG.CurrentAxesOrNull;
        if (after is null || after.IsPolar)
        {
            return made;
        }

        if (held && ReferenceEquals(after, before))
        {
            after.Is3D = was3D;
            after.Grid.ShowMajorX = grid.X;
            after.Grid.ShowMajorY = grid.Y;
            after.Grid.ShowMajorZ = grid.Z;
            after.FrameVisible = frame;
        }
        else if (!after.Hold)
        {
            after.Grid.ShowMajor = false;
            after.FrameVisible = false;
        }

        return made;
    }
}
