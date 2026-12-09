using JGraph.Api;
using JGraph.Core.Model;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// A tiled layout nested in a tiled layout's tile (open item 380, ADR 0416): <c>tiledlayout(t, m, n)</c>
/// and <c>tiledlayout(t, 'flow')</c>, the tiles <c>nexttile</c> passes over or takes back from one, and
/// the figure a nest belongs to.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// <c>tiledlayout(t, m, n, ...)</c> and <c>tiledlayout(t, 'flow', ...)</c> with a tiled layout for
    /// its parent (R2025b, probes pa to pe of lane 12B): the new layout is a child of <c>t</c> standing
    /// in its tile 1 with a span of one (<c>t2.Layout.Tile</c> and <c>TileSpan</c> move it), takes
    /// nothing from <c>t</c> (a second one stands beside the first), and lays its own tiles out in the
    /// plot box its tile is given. Null when the call names no tiled layout.
    /// </summary>
    private static JgsValue? TiledLayoutInLayout380(IReadOnlyList<JgsValue> args, int line, int col)
    {
        bool parented = args.Count switch
        {
            >= 3 => args[1].Type != JgsType.String && args[2].Type != JgsType.String,
            2 => args[1].Type == JgsType.String,
            _ => false,
        };
        if (!parented || IsTextScalar(args[0]) || !JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? held)
            || held.Target is not TiledLayoutModel outer)
        {
            return null;
        }

        IReadOnlyList<JgsValue> rest = [.. args.Skip(1)];
        var layout = new TiledLayoutModel();
        int given;
        if (rest[0].Type == JgsType.String)
        {
            string word = Str("tiledlayout", rest, 0, line, col);
            if (!word.Equals("flow", StringComparison.OrdinalIgnoreCase))
            {
                throw new JgsRuntimeException(line, col,
                    $"tiledlayout takes a row and column count, or 'flow', but got '{word}'.");
            }

            layout.Flow = true;
            given = 1;
        }
        else
        {
            layout.Rows = Count("tiledlayout", rest, 0, line, col);
            layout.Columns = Count("tiledlayout", rest, 1, line, col);
            given = 2;
        }

        JgsHandleEntry entry = JgsHandleRegistry.EntryFor(layout);
        foreach ((string name, JgsValue value) in Pairs("tiledlayout", rest, given, line, col))
        {
            JgsGraphicsProperties.Set(entry, name, value, line, col);
        }

        outer.Nest(layout);
        JgsGraphicsProperties.LayoutMade(layout);
        JgsGraphicsProperties.MatlabLayoutTextStyles348(layout);
        layout.Arrange();
        if (HomeFigure380(layout) is { } home)
        {
            JG.TouchFigure(home);
        }

        return JgsHandleRegistry.For(layout);
    }

    /// <summary>The figure a layout's nest stands in, or null for a nest in a panel or one deleted.</summary>
    internal static FigureModel? HomeFigure380(TiledLayoutModel layout) => layout.Root.Parent as FigureModel;

    /// <summary>
    /// The cells of <paramref name="layout"/>'s grid a nested layout covers, each counted from one in the
    /// layout's own tile order (open item 380).
    /// </summary>
    private static HashSet<int> NestedCells380(TiledLayoutModel layout)
    {
        var cells = new HashSet<int>();
        foreach (TiledLayoutModel inner in layout.Nested)
        {
            foreach (int cell in CellsCovered380(layout, inner.LayoutTile, inner.LayoutRowSpan, inner.LayoutColumnSpan))
            {
                cells.Add(cell);
            }
        }

        return cells;
    }

    /// <summary>The grid cells a tile at <paramref name="tile"/> spanning rows by columns covers, within the grid.</summary>
    private static IEnumerable<int> CellsCovered380(TiledLayoutModel layout, int tile, int rowSpan, int columnSpan)
    {
        if (tile < 1 || tile > layout.TileCount)
        {
            yield break; // past the grid: no cell of it
        }

        int index = tile - 1;
        (int row, int column) = layout.TileIndexing == TileIndexingMode.ColumnMajor
            ? (index % layout.Rows, index / layout.Rows)
            : (index / layout.Columns, index % layout.Columns);
        for (int r = row; r < Math.Min(layout.Rows, row + rowSpan); r++)
        {
            for (int c = column; c < Math.Min(layout.Columns, column + columnSpan); c++)
            {
                yield return layout.TileIndexing == TileIndexingMode.ColumnMajor
                    ? (c * layout.Rows) + r + 1
                    : (r * layout.Columns) + c + 1;
            }
        }
    }

    /// <summary>
    /// R2025b's <c>nexttile(t, k)</c> on a cell a nested layout covers: the nested layout is deleted,
    /// with its tiles, and the new axes takes the cell (probe pd, count_onnested and count_onspan).
    /// MATLAB dialect only; the JGS dialect leaves the nested layout where it stands.
    /// </summary>
    private static void TakeNestedCells380(TiledLayoutModel layout, int tile, int rowSpan, int columnSpan)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || layout.Nested.Count == 0)
        {
            return;
        }

        var wanted = new HashSet<int>(CellsCovered380(layout, tile, rowSpan, columnSpan));
        foreach (TiledLayoutModel inner in layout.Nested.ToList())
        {
            if (CellsCovered380(layout, inner.LayoutTile, inner.LayoutRowSpan, inner.LayoutColumnSpan).Any(wanted.Contains))
            {
                RemoveLayout(inner);
            }
        }
    }
}
