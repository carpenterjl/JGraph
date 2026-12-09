using System.Runtime.CompilerServices;
using JGraph.Core.Model;
using JGraph.Core.Primitives;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// R2025b's tiled layout geometry for a MATLAB-dialect layout in a figure (open item 369, ADR 0403;
/// probes p10a_tl1 to p10a_tl6 and fixture oi369_graphics_leftovers): where the tiles' plot boxes sit
/// for each <c>TileSpacing</c> and <c>Padding</c>, the tiles' own decorations and the layout's text,
/// and the box each tile reads its automatic font at; and the layouts nested in its tiles (open item
/// 380, ADR 0416; probes pa to pe of lane 12B and fixture oi380_nested_layouts).
/// </summary>
/// <remarks>
/// <para>
/// In pixels of the layout's box, W by H. Each column's room on either side is the largest tight
/// inset of the tiles that start or end in it, and each row's likewise. The layout's inner box is
/// inset from its edges by, side by side (left, bottom, right, top):
/// <c>max(min(f·W or f·H, cap), inset + pad + text)</c>, where for <c>'loose'</c> padding f is
/// 0.13, 0.11, 0.095, 0.075, the cap 100 points and pad 8 points, and for <c>'compact'</c> f is 0.065,
/// 0.0475, 0.055, 0.0375, the cap 60 points and pad 4 points; <c>'tight'</c> and <c>'none'</c> (one
/// layout under two names) take the inset and the text alone. The gap between two columns is
/// <c>max(min(0.14·W/(n-1), 100 pt), insets + 8 pt)</c> for <c>'loose'</c> spacing and
/// <c>max(min(0.07·W/(n-1), 60 pt), insets + 4 pt)</c> for <c>'compact'</c>, the two facing insets
/// alone for <c>'tight'</c> and nothing for <c>'none'</c>; rows the same with H. The tiles share what
/// is left equally. A piece of layout text takes its height and 13/3 pixels: the title and subtitle at
/// the top, the x label at the bottom, the y label at the left.
/// </para>
/// <para>
/// A tile's automatic font is read, by the axes font rule, at the box its plot box and tight inset
/// would make in the default layout (<c>'loose'</c>, <c>'loose'</c>, no layout text): the same at
/// every spacing and padding (560 by 420, two by two, is 9 points under all sixteen pairs).
/// </para>
/// <para>
/// A layout nested in a tile is, to the layout it stands in, a tile whose insets are its own edge
/// tiles' insets (its first column's left, its last row's bottom and so on) plus its own text. Its
/// <c>Position</c> is the plot box that tile is given, and its own tiles fill that box exactly. Its
/// shares (the f·W of the padding and the 0.14·W of the gaps) are taken of its share box: the outer
/// layout's share box (the outermost layout's own box) divided by the outer grid and times the span,
/// 280 by 210 for any tile of a two-by-two layout in a 560 by 420 figure, whatever the outer spacing
/// or padding. Its <c>OuterPosition</c> is its <c>Position</c> grown by the padding those shares,
/// its edge insets and its text give. Its tiles' fonts are read at the default layout of its share
/// box. A nested layout's <c>Position</c> and <c>OuterPosition</c> are fractions of its outer layout's
/// <c>OuterPosition</c>, and its tiles' of its own; a nested layout may stand past its grid
/// (<c>Tile</c> 5 of a two-by-two), where the grid's rows and gaps go on.
/// </para>
/// </remarks>
internal static partial class JgsGraphicsProperties
{
    /// <summary>What the last arrangement of a layout left: its boxes and each tile's layout.</summary>
    private sealed class TileArrangement369
    {
        /// <summary>The layout's inner box (its <c>Position</c>), in figure pixels with Y downward.</summary>
        public Rect2D InnerPx;

        /// <summary>The box it was laid in (its <c>OuterPosition</c>), in figure pixels.</summary>
        public Rect2D OuterPx;

        /// <summary>What its <c>Position</c> is a fraction of: the figure, or its outer layout's <c>OuterPosition</c>.</summary>
        public Rect2D FramePx;

        public Size2D Area;
        public readonly Dictionary<AxesModel, AxesLayoutSnapshot> Tiles = new(ReferenceEqualityComparer.Instance);
    }

    private static readonly ConditionalWeakTable<TiledLayoutModel, TileArrangement369> Arrangements369 = new();

    [ThreadStatic]
    private static int t_arranging369;

    private const double Point369 = 4.0 / 3;

    /// <summary>One tile's place in the grid: its first row and column (from the top left) and its span.</summary>
    private readonly record struct TileCell369(AxesModel Axes, int Row, int Column, int Rows, int Columns);

    /// <summary>One layout of a nest, its axes tiles, the layouts in its tiles and its share box (open item 380).</summary>
    private sealed class Nest369
    {
        public required TiledLayoutModel Layout;
        public readonly List<TileCell369> Cells = [];
        public readonly List<(Nest369 Nest, int Row, int Column, int Rows, int Columns)> Inner = [];
        public Size2D Share;
    }

    /// <summary>A cell of a grid, axes or nested layout, as the arithmetic sees it.</summary>
    private readonly record struct Slot369(object Key, int Row, int Column, int Rows, int Columns);

    /// <summary>
    /// <see cref="TiledLayoutModel.ArrangeOverride"/>: lays a MATLAB-dialect layout's tiles out as
    /// R2025b does and answers true, or answers false for every layout this rule was not measured
    /// on, which keeps the model's own arithmetic: a JGS-dialect layout, one in a panel, one with no
    /// tiles, or one whose tiles are polar, 3-D, pinned, a <c>uiaxes</c> or carry a colour bar.
    /// </summary>
    internal static bool ArrangeR2025b369(TiledLayoutModel layout)
    {
        if (t_arranging369 > 0)
        {
            return Arrangements369.TryGetValue(layout, out _);
        }

        // A nested layout lays out with its whole nest (open item 380).
        if (layout.Outer is not null)
        {
            return ArrangeR2025b369(layout.Root) && Arrangements369.TryGetValue(layout, out _);
        }

        if (!Arranges369(layout, out FigureModel? figure, out Nest369? nest))
        {
            foreach (TiledLayoutModel member in layout.SelfAndNested)
            {
                if (Arrangements369.TryGetValue(member, out TileArrangement369? before))
                {
                    foreach (AxesModel tile in before.Tiles.Keys)
                    {
                        tile.AutoFontBox = null; // its own plot box again
                    }

                    Arrangements369.Remove(member);
                }
            }

            return false;
        }

        t_arranging369++;
        try
        {
            Compute369(nest, figure);
        }
        finally
        {
            t_arranging369--;
        }

        return true;
    }

    /// <summary>
    /// The layout a MATLAB-dialect tile reads its <c>Position</c>, <c>OuterPosition</c> and
    /// <c>TightInset</c> through, laid out afresh so what the tile holds now counts; null for any axes
    /// that is not such a tile.
    /// </summary>
    private static AxesLayoutSnapshot? TileLayout369(AxesModel axes)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || axes.LayoutTile is null
            || (axes.Parent as FigureModel)?.TiledLayout is not { } layout || layout.LayoutOf(axes) is not { } holder)
        {
            return null;
        }

        if (t_arranging369 > 0)
        {
            return null;
        }

        return ArrangeR2025b369(layout) && Arrangements369.TryGetValue(holder, out TileArrangement369? done)
            && done.Tiles.TryGetValue(axes, out AxesLayoutSnapshot snapshot)
                ? snapshot
                : null;
    }

    /// <summary>
    /// A MATLAB-dialect layout's inner box (its <c>Position</c>), as downward fractions of the figure, or
    /// for a nested layout of its outer layout's <c>OuterPosition</c>.
    /// </summary>
    private static Rect2D? LayoutInner369(TiledLayoutModel layout) =>
        JgsRunningDialect.ThreadIsMatlab && ArrangeR2025b369(layout)
        && Arrangements369.TryGetValue(layout, out TileArrangement369? done)
            ? Fraction369(done.InnerPx, done.FramePx)
            : null;

    /// <summary>A nested MATLAB-dialect layout's <c>OuterPosition</c>, as downward fractions of its outer layout's (open item 380).</summary>
    private static Rect2D? LayoutOuter380(TiledLayoutModel layout) =>
        JgsRunningDialect.ThreadIsMatlab && layout.Outer is not null && ArrangeR2025b369(layout)
        && Arrangements369.TryGetValue(layout, out TileArrangement369? done)
            ? Fraction369(done.OuterPx, done.FramePx)
            : null;

    private static Rect2D Fraction369(Rect2D box, Rect2D frame) => new(
        (box.X - frame.X) / frame.Width,
        (box.Y - frame.Y) / frame.Height,
        box.Width / frame.Width,
        box.Height / frame.Height);

    private static bool Arranges369(
        TiledLayoutModel layout,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FigureModel? figure,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Nest369? nest)
    {
        figure = null;
        nest = null;
        if (!JgsRunningDialect.ThreadIsMatlab || layout.Parent is not FigureModel home
            || ContainerOfLayout348(layout) is not null || home.IsUiFigure)
        {
            return false;
        }

        Nest369? Gather(TiledLayoutModel member)
        {
            var node = new Nest369 { Layout = member };
            foreach (AxesModel tile in member.Tiles)
            {
                if (!home.Axes.Contains(tile))
                {
                    continue; // a tile deleted since
                }

                if (tile.LayoutTile is not { } at || tile.IsPolar || tile.Is3D || tile.IsUiAxes || tile.InnerTarget is not null
                    || tile.PixelBounds is not null || tile.PlotBoxMargins is null || tile.Colorbar.Visible)
                {
                    return null;
                }

                int index = Math.Clamp(at, 1, Math.Max(1, member.TileCount)) - 1;
                (int row, int column) = member.TileIndexing == TileIndexingMode.ColumnMajor
                    ? (index % member.Rows, index / member.Rows)
                    : (index / member.Columns, index % member.Columns);
                int rows = Math.Clamp(tile.LayoutRowSpan, 1, member.Rows - row);
                int columns = Math.Clamp(tile.LayoutColumnSpan, 1, member.Columns - column);
                node.Cells.Add(new TileCell369(tile, row, column, rows, columns));
            }

            // A nested layout stands where its tile says, past the grid too (probe pc, tile5).
            foreach (TiledLayoutModel inner in member.Nested)
            {
                if (Gather(inner) is not { } child)
                {
                    return null;
                }

                int index = inner.LayoutTile - 1;
                (int row, int column) = member.TileIndexing == TileIndexingMode.ColumnMajor
                    ? (index % member.Rows, index / member.Rows)
                    : (index / member.Columns, index % member.Columns);
                node.Inner.Add((child, row, column, inner.LayoutRowSpan, inner.LayoutColumnSpan));
            }

            return node;
        }

        if (Gather(layout) is not { } found || (found.Cells.Count == 0 && found.Inner.Count == 0))
        {
            return false;
        }

        figure = home;
        nest = found;
        return true;
    }

    private static IEnumerable<Nest369> Members369(Nest369 node) =>
        node.Inner.SelectMany(static inner => Members369(inner.Nest)).Prepend(node);

    private static List<Slot369> Slots369(Nest369 node) =>
    [
        .. node.Cells.Select(static c => new Slot369(c.Axes, c.Row, c.Column, c.Rows, c.Columns)),
        .. node.Inner.Select(static i => new Slot369(i.Nest, i.Row, i.Column, i.Rows, i.Columns)),
    ];

    private static void Compute369(Nest369 root, FigureModel figure)
    {
        Size2D area = figure.Size is { Width: > 0, Height: > 0 } size ? size : new Size2D(560, 420);
        Rect2D bounds = root.Layout.Bounds;
        var box = new Rect2D(bounds.X * area.Width, bounds.Y * area.Height, bounds.Width * area.Width, bounds.Height * area.Height);

        // Each layout's share box: the outermost layout's own, divided down the nest (probes pb, pe).
        root.Share = new Size2D(box.Width, box.Height);
        void Share(Nest369 node)
        {
            foreach ((Nest369 child, _, _, int rows, int columns) in node.Inner)
            {
                child.Share = new Size2D(
                    node.Share.Width * columns / node.Layout.Columns,
                    node.Share.Height * rows / node.Layout.Rows);
                Share(child);
            }
        }

        Share(root);
        List<Nest369> members = [.. Members369(root)];
        var dones = members.ToDictionary(static m => m, m => new TileArrangement369 { Area = area });
        var insets = new Dictionary<AxesModel, Thickness>(ReferenceEqualityComparer.Instance);
        var plots = new Dictionary<AxesModel, Rect2D>(ReferenceEqualityComparer.Instance);
        void Measure()
        {
            foreach (TileCell369 cell in members.SelectMany(static m => m.Cells))
            {
                double width = plots.TryGetValue(cell.Axes, out Rect2D plot) ? plot.Width : cell.Axes.PlotAreaPixels().Width;
                insets[cell.Axes] = R2025bInset(cell.Axes, width);
            }
        }

        // What each slot of a layout needs: an axes its tight inset, a nested layout its edges and text.
        Dictionary<object, Thickness> Needs(Nest369 node, bool withText)
        {
            var needs = new Dictionary<object, Thickness>(ReferenceEqualityComparer.Instance);
            foreach (TileCell369 cell in node.Cells)
            {
                needs[cell.Axes] = insets[cell.Axes];
            }

            foreach ((Nest369 child, _, _, _, _) in node.Inner)
            {
                needs[child] = NestNeed369(child, Needs(child, withText), withText);
            }

            return needs;
        }

        // Each tile where it was placed, so its ticks are counted for the box it now has.
        void Apply(Nest369 node, Dictionary<object, Rect2D> placed, Rect2D canvas)
        {
            TileArrangement369 done = dones[node];
            foreach (TileCell369 cell in node.Cells)
            {
                Rect2D plot = plots[cell.Axes] = placed[cell.Axes];
                Thickness inset = insets[cell.Axes];
                var outer = new Rect2D(plot.X - inset.Left, plot.Y - inset.Top,
                    plot.Width + inset.Left + inset.Right, plot.Height + inset.Top + inset.Bottom);
                cell.Axes.NormalizedBounds = new Rect2D(
                    outer.X / area.Width, outer.Y / area.Height, outer.Width / area.Width, outer.Height / area.Height);
                cell.Axes.PlotBoxMargins = new Thickness(
                    inset.Left / outer.Width, inset.Top / outer.Height, inset.Right / outer.Width, inset.Bottom / outer.Height);
                done.Tiles[cell.Axes] = new AxesLayoutSnapshot(outer, plot, inset, canvas);
            }
        }

        // The font first, each layout's tiles at its share box's default layout, until no font or box moves.
        var fontPlots = new Dictionary<AxesModel, Rect2D>(ReferenceEqualityComparer.Instance);
        for (int pass = 0; pass < 4; pass++)
        {
            Measure();
            bool moved = false;
            foreach (Nest369 node in members)
            {
                Rect2D shareBox = ReferenceEquals(node, root) ? box : new Rect2D(0, 0, node.Share.Width, node.Share.Height);
                (_, _, Dictionary<object, Rect2D> placed) = Place380(
                    node.Layout, Slots369(node), Needs(node, withText: false), shareBox, node.Share, null,
                    TileSpacingMode.Loose, TilePaddingMode.Loose, default);
                foreach (TileCell369 cell in node.Cells)
                {
                    Rect2D plot = placed[cell.Axes];
                    Thickness inset = insets[cell.Axes];
                    moved |= !(fontPlots.TryGetValue(cell.Axes, out Rect2D before) && before.Equals(plot));
                    fontPlots[cell.Axes] = plot;
                    cell.Axes.AutoFontBox = new Size2D(plot.Width + inset.Left + inset.Right, plot.Height + inset.Top + inset.Bottom);
                    moved |= cell.Axes.ApplyAutoFont(1, 1);
                    plots[cell.Axes] = plot;
                }
            }

            if (!moved)
            {
                break;
            }
        }

        // Then the layouts as written, the outermost in its box and each nested one in the plot box
        // its tile was given, until no tile moves.
        for (int pass = 0; pass < 3; pass++)
        {
            Measure();
            var before = new Dictionary<AxesModel, Rect2D>(plots, ReferenceEqualityComparer.Instance);
            Lay(root, box, new Rect2D(0, 0, area.Width, area.Height), isRoot: true);
            if (members.SelectMany(static m => m.Cells).All(cell => before.TryGetValue(cell.Axes, out Rect2D was) && was.Equals(plots[cell.Axes])))
            {
                break;
            }
        }

        foreach (Nest369 node in members)
        {
            Arrangements369.AddOrUpdate(node.Layout, dones[node]);
        }

        void Lay(Nest369 node, Rect2D given, Rect2D frame, bool isRoot)
        {
            Dictionary<object, Thickness> needs = Needs(node, withText: true);
            Thickness text = LayoutText369(node.Layout);
            (Rect2D inner, Thickness padding, Dictionary<object, Rect2D> placed) = Place380(
                node.Layout, Slots369(node), needs, given, node.Share, isRoot ? null : given,
                node.Layout.TileSpacing, node.Layout.Padding, text);
            Rect2D outer = isRoot
                ? given
                : new Rect2D(given.X - padding.Left, given.Y - padding.Top,
                    given.Width + padding.Left + padding.Right, given.Height + padding.Top + padding.Bottom);
            TileArrangement369 done = dones[node];
            done.InnerPx = inner;
            done.OuterPx = outer;
            done.FramePx = frame;
            Apply(node, placed, isRoot ? frame : outer);
            if (!isRoot)
            {
                node.Layout.Bounds = new Rect2D(outer.X / area.Width, outer.Y / area.Height, outer.Width / area.Width, outer.Height / area.Height);
                node.Layout.TextBoxes = TextBoxes380(node, needs, inner, text, area);
            }

            foreach ((Nest369 child, _, _, _, _) in node.Inner)
            {
                Lay(child, placed[child], outer, isRoot: false);
            }
        }
    }

    /// <summary>
    /// What a nested layout needs of the layout it stands in, side by side: its edge tiles' insets (the
    /// first column's left, the last row's bottom, and so on) and its own text (probes pc, pe).
    /// </summary>
    private static Thickness NestNeed369(Nest369 node, Dictionary<object, Thickness> needs, bool withText)
    {
        (double left, double top, double right, double bottom) = Edges369(node.Layout, Slots369(node), needs);
        Thickness text = withText ? LayoutText369(node.Layout) : default;
        return new Thickness(left + text.Left, top + text.Top, right + text.Right, bottom + text.Bottom);
    }

    /// <summary>The largest inset on each outer edge of a grid, of the cells on it.</summary>
    private static (double Left, double Top, double Right, double Bottom) Edges369(
        TiledLayoutModel layout, List<Slot369> slots, Dictionary<object, Thickness> needs)
    {
        double left = 0, top = 0, right = 0, bottom = 0;
        foreach (Slot369 slot in slots)
        {
            if (slot.Row >= layout.Rows || slot.Column >= layout.Columns)
            {
                continue; // past the grid: on no edge of it
            }

            Thickness need = needs[slot.Key];
            left = slot.Column == 0 ? Math.Max(left, need.Left) : left;
            top = slot.Row == 0 ? Math.Max(top, need.Top) : top;
            right = slot.Column + slot.Columns >= layout.Columns ? Math.Max(right, need.Right) : right;
            bottom = slot.Row + slot.Rows >= layout.Rows ? Math.Max(bottom, need.Bottom) : bottom;
        }

        return (left, top, right, bottom);
    }

    /// <summary>
    /// Where a nested layout's text is drawn, in figure fractions: each piece in its band just outside
    /// its tiles' insets, the title and subtitle above them, the x label below and the y label to the
    /// left, across the layout's inner box.
    /// </summary>
    private static LayoutTextBoxes TextBoxes380(Nest369 node, Dictionary<object, Thickness> needs, Rect2D inner, Thickness text, Size2D area)
    {
        (double left, double top, _, double bottom) = Edges369(node.Layout, Slots369(node), needs);
        TiledLayoutModel layout = node.Layout;
        double Band(string role, string words, JGraph.Core.Drawing.TextStyle style) =>
            words.Length == 0 || !JgsLayoutText.For(layout, role).Shown
                ? 0
                : TickLabelTurn.Measure([words], style, automaticFont: false).Height + (13.0 / 3);
        double title = Band("Title", layout.Title, layout.TitleStyle);
        double subtitle = Band("Subtitle", layout.Subtitle, layout.SubtitleStyle);
        Rect2D Fraction(double x, double y, double width, double height) =>
            new(x / area.Width, y / area.Height, Math.Max(0, width) / area.Width, Math.Max(0, height) / area.Height);
        return new LayoutTextBoxes(
            Fraction(inner.X, inner.Y - top - subtitle - title, inner.Width, title),
            Fraction(inner.X, inner.Y - top - subtitle, inner.Width, subtitle),
            Fraction(inner.X, inner.Bottom + bottom, inner.Width, text.Bottom),
            Fraction(inner.X - left - text.Left, inner.Y, text.Left, inner.Height));
    }

    /// <summary>
    /// The room the layout's own text takes on each side (left, top, right, bottom): a piece's height
    /// in its style and 13/3 pixels (probe p10a_tl5: 24.33 for the 13-point title, 21.33 at 12 points,
    /// 34.33 at 20).
    /// </summary>
    private static Thickness LayoutText369(TiledLayoutModel layout)
    {
        double Band(string role, string words, JGraph.Core.Drawing.TextStyle style) =>
            words.Length == 0 || !JgsLayoutText.For(layout, role).Shown
                ? 0
                : TickLabelTurn.Measure([words], style, automaticFont: false).Height + (13.0 / 3);

        return new Thickness(
            Band("YLabel", layout.YLabel, layout.YLabelStyle),
            Band("Title", layout.Title, layout.TitleStyle) + Band("Subtitle", layout.Subtitle, layout.SubtitleStyle),
            0,
            Band("XLabel", layout.XLabel, layout.XLabelStyle));
    }

    /// <summary>
    /// The arithmetic of the remarks above: the layout's inner box, the padding around it and each
    /// slot's plot box, in figure pixels with Y downward, for the given insets, spacing, padding and
    /// text. The shares are taken of <paramref name="share"/>; the inner box is <paramref name="box"/>
    /// less the padding, or <paramref name="fixedInner"/> for a nested layout, whose tiles fill the
    /// plot box its outer layout gave it.
    /// </summary>
    private static (Rect2D Inner, Thickness Padding, Dictionary<object, Rect2D> Plots) Place380(
        TiledLayoutModel layout, List<Slot369> slots, Dictionary<object, Thickness> needs, Rect2D box, Size2D share,
        Rect2D? fixedInner, TileSpacingMode spacing, TilePaddingMode padding, Thickness text)
    {
        int rows = layout.Rows;
        int columns = layout.Columns;
        double[] left = new double[columns], right = new double[columns], top = new double[rows], bottom = new double[rows];
        foreach (Slot369 slot in slots)
        {
            if (slot.Row >= rows || slot.Column >= columns)
            {
                continue; // a nested layout past the grid counts in none of its rows or columns
            }

            Thickness inset = needs[slot.Key];
            int lastColumn = Math.Min(columns, slot.Column + slot.Columns) - 1;
            int lastRow = Math.Min(rows, slot.Row + slot.Rows) - 1;
            left[slot.Column] = Math.Max(left[slot.Column], inset.Left);
            right[lastColumn] = Math.Max(right[lastColumn], inset.Right);
            top[slot.Row] = Math.Max(top[slot.Row], inset.Top);
            bottom[lastRow] = Math.Max(bottom[lastRow], inset.Bottom);
        }

        double W = share.Width, H = share.Height;
        (double[] Share, double Cap, double Pad)? pad = padding switch
        {
            TilePaddingMode.Loose => (new[] { 0.13, 0.095, 0.075, 0.11 }, 100 * Point369, 8 * Point369),
            TilePaddingMode.Compact => (new[] { 0.065, 0.055, 0.0375, 0.0475 }, 60 * Point369, 4 * Point369),
            _ => null,
        };
        double Inset(int side, double dimension, double need, double words) => pad is { } p
            ? Math.Max(Math.Min(p.Share[side] * dimension, p.Cap), need + p.Pad + words)
            : need + words;
        double insetLeft = Inset(0, W, left[0], text.Left);
        double insetRight = Inset(1, W, right[columns - 1], text.Right);
        double insetTop = Inset(2, H, top[0], text.Top);
        double insetBottom = Inset(3, H, bottom[rows - 1], text.Bottom);

        double Gap(int count, double dimension, double facing) => spacing switch
        {
            TileSpacingMode.Loose => Math.Max(Math.Min(0.14 * dimension / (count - 1), 100 * Point369), facing + (8 * Point369)),
            TileSpacingMode.Compact => Math.Max(Math.Min(0.07 * dimension / (count - 1), 60 * Point369), facing + (4 * Point369)),
            TileSpacingMode.Tight => facing,
            _ => 0,
        };
        double[] across = new double[Math.Max(0, columns - 1)];
        for (int j = 0; j < across.Length; j++)
        {
            across[j] = Gap(columns, W, right[j] + left[j + 1]);
        }

        double[] down = new double[Math.Max(0, rows - 1)];
        for (int i = 0; i < down.Length; i++)
        {
            down[i] = Gap(rows, H, bottom[i] + top[i + 1]);
        }

        Rect2D inner = fixedInner ?? new Rect2D(box.X + insetLeft, box.Y + insetTop,
            Math.Max(0, box.Width - insetLeft - insetRight), Math.Max(0, box.Height - insetTop - insetBottom));
        double tileWidth = Math.Max(1e-6, (inner.Width - across.Sum()) / columns);
        double tileHeight = Math.Max(1e-6, (inner.Height - down.Sum()) / rows);

        // Past the grid the rows and columns go on, with the gap two empty ones would have.
        double GapsBefore(int index, double[] gaps, int count, double dimension) =>
            gaps.Take(index).Sum() + (Math.Max(0, index - gaps.Length) * Gap(count, dimension, 0));
        double X(int column) => inner.X + (column * tileWidth) + GapsBefore(column, across, columns, W);
        double Y(int row) => inner.Y + (row * tileHeight) + GapsBefore(row, down, rows, H);

        var plots = new Dictionary<object, Rect2D>(ReferenceEqualityComparer.Instance);
        foreach (Slot369 slot in slots)
        {
            double x = X(slot.Column);
            double y = Y(slot.Row);
            plots[slot.Key] = new Rect2D(x, y,
                X(slot.Column + slot.Columns - 1) + tileWidth - x, Y(slot.Row + slot.Rows - 1) + tileHeight - y);
        }

        return (inner, new Thickness(insetLeft, insetTop, insetRight, insetBottom), plots);
    }
}
