using System.Runtime.CompilerServices;
using JGraph.Core.Model;
using JGraph.Core.Primitives;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// R2025b's tiled layout geometry for a MATLAB-dialect layout in a figure (open item 369, ADR 0403;
/// probes p10a_tl1 to p10a_tl6 and fixture oi369_graphics_leftovers): where the tiles' plot boxes sit
/// for each <c>TileSpacing</c> and <c>Padding</c>, the tiles' own decorations and the layout's text,
/// and the box each tile reads its automatic font at.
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
/// </remarks>
internal static partial class JgsGraphicsProperties
{
    /// <summary>What the last arrangement of a layout left: its inner box and each tile's layout.</summary>
    private sealed class TileArrangement369
    {
        public Rect2D InnerPx;
        public Size2D Area;
        public readonly Dictionary<AxesModel, AxesLayoutSnapshot> Tiles = new(ReferenceEqualityComparer.Instance);
    }

    private static readonly ConditionalWeakTable<TiledLayoutModel, TileArrangement369> Arrangements369 = new();

    [ThreadStatic]
    private static int t_arranging369;

    private const double Point369 = 4.0 / 3;

    /// <summary>One tile's place in the grid: its first row and column (from the top left) and its span.</summary>
    private readonly record struct TileCell369(AxesModel Axes, int Row, int Column, int Rows, int Columns);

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

        if (!Arranges369(layout, out FigureModel? figure, out List<TileCell369>? cells))
        {
            if (Arrangements369.TryGetValue(layout, out TileArrangement369? before))
            {
                foreach (AxesModel tile in before.Tiles.Keys)
                {
                    tile.AutoFontBox = null; // its own plot box again
                }

                Arrangements369.Remove(layout);
            }

            return false;
        }

        t_arranging369++;
        try
        {
            Arrangements369.AddOrUpdate(layout, Compute369(layout, figure, cells));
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
            || (axes.Parent as FigureModel)?.TiledLayout is not { } layout || !layout.Tiles.Contains(axes))
        {
            return null;
        }

        if (t_arranging369 > 0)
        {
            return null;
        }

        return ArrangeR2025b369(layout) && Arrangements369.TryGetValue(layout, out TileArrangement369? done)
            && done.Tiles.TryGetValue(axes, out AxesLayoutSnapshot snapshot)
                ? snapshot
                : null;
    }

    /// <summary>A MATLAB-dialect layout's inner box (its <c>Position</c>), as downward fractions of the figure.</summary>
    private static Rect2D? LayoutInner369(TiledLayoutModel layout)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || !ArrangeR2025b369(layout)
            || !Arrangements369.TryGetValue(layout, out TileArrangement369? done))
        {
            return null;
        }

        return new Rect2D(
            done.InnerPx.X / done.Area.Width,
            done.InnerPx.Y / done.Area.Height,
            done.InnerPx.Width / done.Area.Width,
            done.InnerPx.Height / done.Area.Height);
    }

    private static bool Arranges369(
        TiledLayoutModel layout,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out FigureModel? figure,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<TileCell369>? cells)
    {
        figure = null;
        cells = null;
        if (!JgsRunningDialect.ThreadIsMatlab || layout.Parent is not FigureModel home
            || ContainerOfLayout348(layout) is not null || home.IsUiFigure)
        {
            return false;
        }

        var found = new List<TileCell369>();
        foreach (AxesModel tile in layout.Tiles)
        {
            if (!home.Axes.Contains(tile))
            {
                continue; // a tile deleted since
            }

            if (tile.LayoutTile is not { } at || tile.IsPolar || tile.Is3D || tile.IsUiAxes || tile.InnerTarget is not null
                || tile.PixelBounds is not null || tile.PlotBoxMargins is null || tile.Colorbar.Visible)
            {
                return false;
            }

            int index = Math.Clamp(at, 1, Math.Max(1, layout.TileCount)) - 1;
            (int row, int column) = layout.TileIndexing == TileIndexingMode.ColumnMajor
                ? (index % layout.Rows, index / layout.Rows)
                : (index / layout.Columns, index % layout.Columns);
            int rows = Math.Clamp(tile.LayoutRowSpan, 1, layout.Rows - row);
            int columns = Math.Clamp(tile.LayoutColumnSpan, 1, layout.Columns - column);
            found.Add(new TileCell369(tile, row, column, rows, columns));
        }

        if (found.Count == 0)
        {
            return false;
        }

        figure = home;
        cells = found;
        return true;
    }

    private static TileArrangement369 Compute369(TiledLayoutModel layout, FigureModel figure, List<TileCell369> cells)
    {
        Size2D area = figure.Size is { Width: > 0, Height: > 0 } size ? size : new Size2D(560, 420);
        Rect2D bounds = layout.Bounds;
        var box = new Rect2D(bounds.X * area.Width, bounds.Y * area.Height, bounds.Width * area.Width, bounds.Height * area.Height);
        var insets = new Dictionary<AxesModel, Thickness>(ReferenceEqualityComparer.Instance);
        var plots = new Dictionary<AxesModel, Rect2D>(ReferenceEqualityComparer.Instance);
        void Measure()
        {
            foreach (TileCell369 cell in cells)
            {
                double width = plots.TryGetValue(cell.Axes, out Rect2D plot) ? plot.Width : cell.Axes.PlotAreaPixels().Width;
                insets[cell.Axes] = R2025bInset(cell.Axes, width);
            }
        }

        var done = new TileArrangement369 { Area = area };

        // Each tile where it was placed, so its ticks are counted for the box it now has.
        void Apply(Dictionary<AxesModel, Rect2D> placed)
        {
            foreach (TileCell369 cell in cells)
            {
                Rect2D plot = plots[cell.Axes] = placed[cell.Axes];
                Thickness inset = insets[cell.Axes];
                var outer = new Rect2D(plot.X - inset.Left, plot.Y - inset.Top,
                    plot.Width + inset.Left + inset.Right, plot.Height + inset.Top + inset.Bottom);
                cell.Axes.NormalizedBounds = new Rect2D(
                    outer.X / area.Width, outer.Y / area.Height, outer.Width / area.Width, outer.Height / area.Height);
                cell.Axes.PlotBoxMargins = new Thickness(
                    inset.Left / outer.Width, inset.Top / outer.Height, inset.Right / outer.Width, inset.Bottom / outer.Height);
                done.Tiles[cell.Axes] = new AxesLayoutSnapshot(outer, plot, inset, new Rect2D(0, 0, area.Width, area.Height));
            }
        }

        // The font first, at the default layout's boxes, until no tile's font or box moves.
        for (int pass = 0; pass < 4; pass++)
        {
            Measure();
            (_, Dictionary<AxesModel, Rect2D> placed) = Place369(layout, cells, insets, box, TileSpacingMode.Loose, TilePaddingMode.Loose, default);
            bool moved = false;
            foreach (TileCell369 cell in cells)
            {
                Rect2D plot = placed[cell.Axes];
                Thickness inset = insets[cell.Axes];
                moved |= !(plots.TryGetValue(cell.Axes, out Rect2D before) && before.Equals(plot));
                cell.Axes.AutoFontBox = new Size2D(plot.Width + inset.Left + inset.Right, plot.Height + inset.Top + inset.Bottom);
                moved |= cell.Axes.ApplyAutoFont(1, 1);
            }

            Apply(placed);
            if (!moved)
            {
                break;
            }
        }

        Thickness text = LayoutText369(layout);
        for (int pass = 0; pass < 3; pass++)
        {
            Measure();
            (Rect2D inner, Dictionary<AxesModel, Rect2D> placed) = Place369(layout, cells, insets, box, layout.TileSpacing, layout.Padding, text);
            done.InnerPx = inner;
            bool same = cells.All(cell => plots.TryGetValue(cell.Axes, out Rect2D before) && before.Equals(placed[cell.Axes]));
            Apply(placed);
            if (same)
            {
                break;
            }
        }

        return done;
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
    /// The arithmetic of the remarks above: the layout's inner box and each tile's plot box, in figure
    /// pixels with Y downward, for the given insets, spacing, padding and text.
    /// </summary>
    private static (Rect2D Inner, Dictionary<AxesModel, Rect2D> Plots) Place369(
        TiledLayoutModel layout, List<TileCell369> cells, Dictionary<AxesModel, Thickness> insets, Rect2D box,
        TileSpacingMode spacing, TilePaddingMode padding, Thickness text)
    {
        int rows = layout.Rows;
        int columns = layout.Columns;
        double[] left = new double[columns], right = new double[columns], top = new double[rows], bottom = new double[rows];
        foreach (TileCell369 cell in cells)
        {
            Thickness inset = insets[cell.Axes];
            left[cell.Column] = Math.Max(left[cell.Column], inset.Left);
            right[cell.Column + cell.Columns - 1] = Math.Max(right[cell.Column + cell.Columns - 1], inset.Right);
            top[cell.Row] = Math.Max(top[cell.Row], inset.Top);
            bottom[cell.Row + cell.Rows - 1] = Math.Max(bottom[cell.Row + cell.Rows - 1], inset.Bottom);
        }

        double W = box.Width, H = box.Height;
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

        var inner = new Rect2D(box.X + insetLeft, box.Y + insetTop,
            Math.Max(0, W - insetLeft - insetRight), Math.Max(0, H - insetTop - insetBottom));
        double tileWidth = Math.Max(1e-6, (inner.Width - across.Sum()) / columns);
        double tileHeight = Math.Max(1e-6, (inner.Height - down.Sum()) / rows);
        double X(int column) => inner.X + (column * tileWidth) + across.Take(column).Sum();
        double Y(int row) => inner.Y + (row * tileHeight) + down.Take(row).Sum();

        var plots = new Dictionary<AxesModel, Rect2D>(ReferenceEqualityComparer.Instance);
        foreach (TileCell369 cell in cells)
        {
            double x = X(cell.Column);
            double y = Y(cell.Row);
            plots[cell.Axes] = new Rect2D(x, y,
                X(cell.Column + cell.Columns - 1) + tileWidth - x, Y(cell.Row + cell.Rows - 1) + tileHeight - y);
        }

        return (inner, plots);
    }
}
