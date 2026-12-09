using JGraph.Api;
using JGraph.Core.Model;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The graphics leftovers of ADR 0395 on the making side (open item 369, ADR 0403): what selecting a
/// figure, an axes or a layout's tile does to the current figure and to the figure's visibility.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// R2025b's <c>figure(f)</c>, <c>figure(n)</c> and <c>axes(ax)</c> show the figure they select: a
    /// figure made with <c>'Visible', 'off'</c> reads <c>'on'</c> after it (probe p10a_cur2). The JGS
    /// dialect keeps a hidden figure hidden, as it always has.
    /// </summary>
    private static void ShowSelectedFigure369(FigureModel? figure)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || figure is null || figure.Visible)
        {
            return;
        }

        figure.Visible = true;
        JG.TouchFigure(figure);
    }

    /// <summary>
    /// R2025b's <c>nexttile(t)</c> for a layout in a figure that is not current makes that figure
    /// current, without showing it (probe p10a_cur2); <c>axes(t)</c> leaves the current figure alone.
    /// The JGS dialect keeps its refusal.
    /// </summary>
    private static void SelectLayoutFigure369(TiledLayoutModel? layout)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || layout?.Root.Parent is not FigureModel home // a nest's figure (open item 380)
            || (JG.CurrentFigureNumberOrZero > 0 && ReferenceEquals(JG.CurrentFigure, home))
            || !JgsHandleRegistry.EntryFor(home).HandleVisible)
        {
            return;
        }

        int number = JG.GetFigureNumber(home);
        if (number >= 1)
        {
            JG.Figure(number);
        }
    }

    /// <summary>
    /// R2025b's <c>nexttile</c> passes over the cells a spanning tile covers: after
    /// <c>nexttile(t, [1 2])</c> in a two-by-two grid the next two tiles take the second row, where
    /// this build put the next one under the span (fixture oi369_graphics_leftovers, <c>tl_span</c>).
    /// Only cells a tile spans past its own first are skipped; when every cell is covered the tile
    /// asked for stays. The JGS dialect counts as it always has.
    /// </summary>
    private static int PastSpans369(TiledLayoutModel layout, int tile)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || layout.Root.Parent is not FigureModel home)
        {
            return tile;
        }

        // The cells a nested layout stands in are taken too (open item 380, ADR 0416; probe pd).
        var covered = NestedCells380(layout);
        foreach (AxesModel placed in layout.Tiles)
        {
            if (placed.LayoutTile is not { } first || !home.Axes.Contains(placed)
                || (placed.LayoutRowSpan <= 1 && placed.LayoutColumnSpan <= 1))
            {
                continue;
            }

            int index = first - 1;
            (int row, int column) = layout.TileIndexing == TileIndexingMode.ColumnMajor
                ? (index % layout.Rows, index / layout.Rows)
                : (index / layout.Columns, index % layout.Columns);
            for (int r = row; r < Math.Min(layout.Rows, row + placed.LayoutRowSpan); r++)
            {
                for (int c = column; c < Math.Min(layout.Columns, column + placed.LayoutColumnSpan); c++)
                {
                    int cell = layout.TileIndexing == TileIndexingMode.ColumnMajor
                        ? (c * layout.Rows) + r + 1
                        : (r * layout.Columns) + c + 1;
                    if (cell != first)
                    {
                        covered.Add(cell);
                    }
                }
            }
        }

        int next = tile;
        for (int step = 0; step < layout.TileCount && covered.Contains(next); step++)
        {
            next = (next % layout.TileCount) + 1;
        }

        return covered.Contains(next) ? tile : next;
    }

    // --- what a maker leaves on its axes -----------------------------------------------------------

    /// <summary>
    /// The makers that leave the box at its default when they replace an axes, where this build's
    /// replacing reset turns it on as a 2-D maker does (R2025b, probe p10a_def; <c>plot3</c> has its
    /// own block, ADR 0395).
    /// </summary>
    private static readonly string[] BoxLeftWhenReplaced369 =
    [
        "scatter", "swarmchart", "scatter3", "surf", "surfc", "mesh", "meshc", "waterfall", "ribbon",
        "bar3", "stem3", "quiver3", "fill3", "fsurf", "fmesh", "fplot3", "comet",
    ];

    /// <summary>The makers that leave the grids off when they replace an axes, though they turn it 3-D.</summary>
    private static readonly string[] GridLeftWhenReplaced369 = ["fill3"];

    /// <summary>
    /// The 3-D makers that leave a held axes' view, grids and box as they found them: a 2-D axes stays
    /// 2-D (R2025b, probe p10a_def), where this build turned it 3-D with every grid on.
    /// </summary>
    private static readonly string[] HeldAxesKept369 =
    [
        "scatter3", "surf", "surfc", "mesh", "meshc", "waterfall", "ribbon", "bar3", "stem3", "quiver3",
        "fill3", "fsurf", "fmesh", "fplot3", "contour3",
    ];

    /// <summary>
    /// Wraps each maker of the three lists above, in the MATLAB dialect only, so it leaves its axes
    /// as R2025b's does (open item 369, ADR 0403). Sits just before <c>RefuseGroupsAtAxesVerbs</c> in
    /// the wrapper order, so the refusals of a group or a deleted target still come first.
    /// </summary>
    private static void SettleMakersAxes369(JgsEnvironment env, JgsRunningDialect dialect)
    {
        foreach (string name in BoxLeftWhenReplaced369.Union(HeldAxesKept369))
        {
            if (!env.Builtins.TryGet(name, out JgsValue existing) || existing.Type != JgsType.Function
                || existing.AsCallable is not BuiltinFunction inner)
            {
                continue;
            }

            bool boxLeft = BoxLeftWhenReplaced369.Contains(name);
            bool gridLeft = GridLeftWhenReplaced369.Contains(name);
            bool heldKept = HeldAxesKept369.Contains(name);
            JgsValue Settled(IReadOnlyList<JgsValue> args, Func<JgsValue> call) => dialect.IsMatlab
                ? SettleAxes369(args, boxLeft, gridLeft, heldKept, call)
                : call();

            env.Builtins.Register(name, JgsValue.Function(Wrapping(
                name,
                inner,
                (args, line, col) => Settled(args, () => inner.Call(args, line, col)),
                inner.MultiOutput is null
                    ? null
                    : (args, wanted, line, col) =>
                    {
                        JgsValue[]? outputs = null;
                        Settled(args, () =>
                        {
                            outputs = inner.MultiOutput(args, wanted, line, col);
                            return JgsValue.Null;
                        });
                        return outputs!;
                    })));
        }
    }

    /// <summary>One maker's call, and what it leaves on the axes it drew in (see the lists above).</summary>
    private static JgsValue SettleAxes369(
        IReadOnlyList<JgsValue> args, bool boxLeft, bool gridLeft, bool heldKept, Func<JgsValue> call)
    {
        AxesModel? named = args.Count > 0 && !IsTextScalar(args[0]) && JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? first)
            && first.Target is AxesModel given ? given : null;
        AxesModel? before = named ?? JG.CurrentAxesOrNull
            ?? (JG.CurrentFigureNumberOrZero > 0 && JG.CurrentFigure.Axes.Count > 0 ? JG.CurrentFigure.Axes[^1] : null);
        bool held = before is not null && before.Hold;
        bool was3D = before?.Is3D ?? false;
        (bool X, bool Y, bool Z) grid = before is null ? default : (before.Grid.ShowMajorX, before.Grid.ShowMajorY, before.Grid.ShowMajorZ);
        bool frame = before?.FrameVisible ?? false;

        JgsValue made = call();

        AxesModel? after = named ?? JG.CurrentAxesOrNull;
        if (after is null || after.IsPolar)
        {
            return made;
        }

        if (held && ReferenceEquals(after, before))
        {
            if (heldKept)
            {
                after.Is3D = was3D;
                after.Grid.ShowMajorX = grid.X;
                after.Grid.ShowMajorY = grid.Y;
                after.Grid.ShowMajorZ = grid.Z;
                after.FrameVisible = frame;
            }
        }
        else if (!after.Hold && !after.ReplaceChildrenOnly)
        {
            if (boxLeft)
            {
                after.FrameVisible = JgsGraphicsProperties.DefaultBox369(after);
            }

            if (gridLeft)
            {
                after.Grid.ShowMajorX = false;
                after.Grid.ShowMajorY = false;
                after.Grid.ShowMajorZ = false;
            }
        }

        return made;
    }
}
