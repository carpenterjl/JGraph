using System.Runtime.CompilerServices;
using JGraph.Core.Drawing;
using JGraph.Core.Model;
using JGraph.Objects;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// A line's <c>SeriesIndex</c> <c>'none'</c> in MATLAB code (open item 380, ADR 0419): no seat in the
/// axes' colour order, and while its colour is automatic the axes' ink (measured on chart and
/// primitive lines alike; this build's ink is its own, ADR 0230). A colour a script writes stays,
/// and reads <c>ColorMode</c> <c>'manual'</c>; a number written back gives the seat its colour again.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    /// <summary>The lines whose SeriesIndex is 'none'; the box says whether the colour is still the automatic grey.</summary>
    private static readonly ConditionalWeakTable<LinePlot, StrongBox<bool>> SeriesNone380 = new();

    /// <summary>
    /// The colour an automatic line with no seat takes: the axes' ink, which is this build's
    /// [0.251 0.251 0.251] where R2025b's is [33 33 33]/255, by the user's decision (ADR 0230).
    /// </summary>
    internal static readonly Color NoSeriesColor380 = Colors.DarkGray;

    /// <summary>Whether a line's SeriesIndex is 'none'.</summary>
    internal static bool IsSeriesNone380(GraphObject target) =>
        target is LinePlot line && SeriesNone380.TryGetValue(line, out _);

    /// <summary>Whether a line's colour is the automatic grey of a line with no seat.</summary>
    private static bool SeriesNoneAutoColor380(GraphObject target) =>
        target is LinePlot line && SeriesNone380.TryGetValue(line, out StrongBox<bool>? auto) && auto.Value;

    /// <summary>Gives up a line's seat: an automatic colour turns the grey, a written one stays.</summary>
    internal static void SetSeriesNone380(LinePlot line)
    {
        bool auto = line.Color is null || SeriesNoneAutoColor380(line);
        line.SeriesIndex = -1;
        if (auto)
        {
            line.Color = NoSeriesColor380;
        }

        SeriesNone380.AddOrUpdate(line, new StrongBox<bool>(auto));
    }

    /// <summary>A seat written back: the grey goes, so the seat's colour shows.</summary>
    private static void LeaveSeriesNone380(LinePlot line)
    {
        if (SeriesNone380.TryGetValue(line, out StrongBox<bool>? auto))
        {
            if (auto.Value)
            {
                line.Color = null;
            }

            SeriesNone380.Remove(line);
        }
    }

    /// <summary>A colour a script wrote to a line with no seat is its own from then on.</summary>
    internal static void NoteLineColorWritten380(GraphObject target)
    {
        if (target is LinePlot line && SeriesNone380.TryGetValue(line, out StrongBox<bool>? auto))
        {
            auto.Value = false;
        }
    }

    /// <summary>
    /// <c>ColorMode</c> <c>'auto'</c> on a line with no seat: the grey again.
    /// </summary>
    private static bool ReleaseSeriesNoneColor380(LinePlot line)
    {
        if (!SeriesNone380.TryGetValue(line, out StrongBox<bool>? auto))
        {
            return false;
        }

        line.Color = NoSeriesColor380;
        auto.Value = true;
        return true;
    }

    /// <summary>
    /// A MATLAB-dialect SeriesIndex written as text to a line: <c>'none'</c>, or R2025b's refusal.
    /// False when the value is a number, which the ordinary setter reads.
    /// </summary>
    private static bool WriteSeriesIndexWord380(LinePlot line, JgsValue value, int lineNo, int col)
    {
        if (!JgsBuiltins.IsTextScalar(value))
        {
            LeaveSeriesNone380(line);
            return false;
        }

        if (!JgsBuiltins.TextOf(value).Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            throw new JgsRuntimeException(lineNo, col, "MATLAB:datatypes:InvalidSeriesIndex",
                "Error setting property 'SeriesIndex' of class 'Line':\nValue must be a non-negative integer scalar less than intmax, or 'none'.");
        }

        SetSeriesNone380(line);
        return true;
    }
}
