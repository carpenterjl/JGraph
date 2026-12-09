using JGraph.Api;
using System.Runtime.CompilerServices;
using JGraph.Core.Model;
using JGraph.Objects;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Open item 380 (ADR 0419): a MATLAB-dialect <c>line</c> makes R2025b's
/// <c>matlab.graphics.primitive.Line</c>, the chart line's names less its data modes, variables,
/// sources, data tip template and source table. A line given its data takes a seat in the axes'
/// colour order as <c>plot</c>'s do, unless the call names a <c>SeriesIndex</c>; one made from
/// properties alone (<c>line()</c>, <c>line('XData', x, ...)</c>) takes none and reads
/// <c>SeriesIndex</c> <c>'none'</c> in the axes' dark grey. Matrices make a line per column as
/// R2025b's do, and nothing resets the axes. <c>plot</c>'s lines and the JGS dialect's are unchanged.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>The lines <c>line</c> made in MATLAB code: R2025b's primitive class, not the chart line.</summary>
    private static readonly ConditionalWeakTable<PlotObject, object> PrimitiveLines380 = new();

    private static readonly object PrimitiveMark380 = new();

    /// <summary>Whether <c>line</c> made this object in MATLAB code (open item 380).</summary>
    internal static bool IsPrimitiveLine380(GraphObject target) =>
        target is PlotObject plot && PrimitiveLines380.TryGetValue(plot, out _);

    private static void MarkPrimitiveLine380(PlotObject plot) => PrimitiveLines380.AddOrUpdate(plot, PrimitiveMark380);

    /// <summary>R2025b's <c>line</c>: the property form or the data form, as the first argument says.</summary>
    private static JgsValue MatlabLine380(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count == 0 || IsTextScalar(args[0]))
        {
            // line('XData') is too few; line('XData', x, 'YData') an odd list (both measured).
            if (args.Count == 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:plot:minrhs", "Not enough input arguments.");
            }

            if (args.Count % 2 != 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:plot3:InvalidFirstInput", "Invalid data argument.");
            }

            bool seatGiven = false;
            int xCount = 2, yCount = 2;
            for (int i = 0; i < args.Count; i += 2)
            {
                string name = IsTextScalar(args[i]) ? TextOf(args[i]) : string.Empty;
                seatGiven |= name.Equals("SeriesIndex", StringComparison.OrdinalIgnoreCase);
                if (name.Equals("XData", StringComparison.OrdinalIgnoreCase))
                {
                    xCount = args[i + 1].Type == JgsType.Array || args[i + 1].Type == JgsType.Number ? args[i + 1].ArrayLength : xCount;
                }
                else if (name.Equals("YData", StringComparison.OrdinalIgnoreCase))
                {
                    yCount = args[i + 1].Type == JgsType.Array || args[i + 1].Type == JgsType.Number ? args[i + 1].ArrayLength : yCount;
                }
            }

            // R2025b keeps an XData and a YData of different lengths and draws nothing; this build's
            // line holds points, so it refuses them (ADR 0419).
            if (xCount != yCount)
            {
                throw new JgsRuntimeException(line, col, "JGraph:line:lengthMismatch",
                    "A line's XData and YData must be the same length in this build.");
            }

            JgsValue made = JgsGraphicsProperties.MakingLowLevel(() => LineFromProperties(args, line, col));
            foreach (JgsHandleEntry entry in EntriesMade(made))
            {
                if (entry.Target is PlotObject plot)
                {
                    MarkPrimitiveLine380(plot);
                    if (!seatGiven && plot is LinePlot drawn)
                    {
                        JgsGraphicsProperties.SetSeriesNone380(drawn);
                    }
                }
            }

            return made;
        }

        (IReadOnlyList<JgsValue> data, List<(string Name, JgsValue Value)> options) = SplitOptionsAt(args, 2);
        if (data.Count == 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:plot:minrhs", "Not enough input arguments.");
        }

        if (data.Count == 2 && (args.Count - data.Count) % 2 != 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:plot3:InvalidThirdInput", "Invalid data argument.");
        }

        if (data.Count is < 2 or > 3)
        {
            throw new JgsRuntimeException(line, col, "line expects (x, y) or (x, y, z), then 'Name', value options.");
        }

        bool seated = options.Exists(static o => o.Name.Equals("SeriesIndex", StringComparison.OrdinalIgnoreCase));
        List<double[][]> columns = LineColumns380(data, line, col);
        AxesModel axes = JG.Gca();
        var lines = new List<PlotObject>(columns.Count);
        try
        {
            foreach (double[][] one in columns)
            {
                // A line in space leaves the view where it was, as R2025b's line does; plot3 turns it.
                bool was3D = axes.Is3D;
                PlotObject plot = one.Length == 3 ? axes.AddLine3D(one[0], one[1], one[2]) : axes.AddLine(one[0], one[1]);
                axes.Is3D = was3D;
                MarkPrimitiveLine380(plot);
                lines.Add(plot);
                if (!seated)
                {
                    SeatSeries(plot);
                }

                JgsHandleEntry entry = JgsHandleRegistry.EntryFor(plot);
                foreach ((string name, JgsValue value) in options)
                {
                    JgsGraphicsProperties.Set(entry, name, value, line, col);
                }
            }
        }
        catch (ArgumentException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }

        return lines.Count == 0 ? JgsMatrix.FromColumnMajor([], 0, 1) : HandlesFor(lines);
    }

    /// <summary>
    /// The lines a data form makes, each its x, y (and z): vectors make one, matrices of one size a
    /// line per column, a vector beside them read down each column when its length is their height
    /// and along each row when it is their width (R2025b's <c>MATLAB:samelen</c> otherwise). Empty
    /// data makes none.
    /// </summary>
    private static List<double[][]> LineColumns380(IReadOnlyList<JgsValue> data, int line, int col)
    {
        var values = new double[data.Count][];
        var rows = new int[data.Count];
        var cols = new int[data.Count];
        for (int i = 0; i < data.Count; i++)
        {
            values[i] = FlattenColumnMajor("line", data[i], line, col);
            int[] dims = JgsMatrix.DimsOf(data[i]);
            rows[i] = dims.Length > 0 ? dims[0] : 1;
            cols[i] = values[i].Length / Math.Max(1, rows[i]);
        }

        JgsRuntimeException SameLength() => new(line, col, "MATLAB:samelen",
            "Specify the coordinates as vectors or matrices of the same size, or as a vector and a matrix that share the same length in at least one dimension.");

        if (values.All(static v => v.Length == 0))
        {
            return [];
        }

        bool Vector(int i) => rows[i] == 1 || cols[i] == 1;

        // A scalar beside a vector makes a line per point, as R2025b's line(1:2, 1) makes two.
        int longest = values.Max(static v => v.Length);
        if (longest > 1 && Enumerable.Range(0, data.Count).All(Vector)
            && values.Any(static v => v.Length == 1) && values.All(v => v.Length is 1 || v.Length == longest))
        {
            var points = new List<double[][]>(longest);
            for (int k = 0; k < longest; k++)
            {
                points.Add([.. values.Select(v => (double[])[v.Length == 1 ? v[0] : v[k]])]);
            }

            return points;
        }

        if (Enumerable.Range(0, data.Count).All(Vector))
        {
            if (values.Any(v => v.Length != values[0].Length))
            {
                throw SameLength();
            }

            return [values];
        }

        int matrix = Enumerable.Range(0, data.Count).First(i => !Vector(i));
        int height = rows[matrix], width = cols[matrix];
        bool down = true, across = true;
        for (int i = 0; i < data.Count; i++)
        {
            if (!Vector(i))
            {
                if (rows[i] != height || cols[i] != width)
                {
                    throw SameLength();
                }

                continue;
            }

            down &= values[i].Length == height;
            across &= values[i].Length == width;
        }

        if (!down && !across)
        {
            throw SameLength();
        }

        int count = down ? width : height;
        var made = new List<double[][]>(count);
        for (int k = 0; k < count; k++)
        {
            var one = new double[data.Count][];
            for (int i = 0; i < data.Count; i++)
            {
                if (Vector(i))
                {
                    one[i] = values[i];
                    continue;
                }

                one[i] = down
                    ? values[i][(k * height)..((k + 1) * height)]
                    : [.. Enumerable.Range(0, width).Select(c => values[i][(c * height) + k])];
            }

            made.Add(one);
        }

        return made;
    }
}
