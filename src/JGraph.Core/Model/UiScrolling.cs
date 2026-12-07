using JGraph.Core.Primitives;

namespace JGraph.Core.Model;

/// <summary>
/// What a scrollable container has to show and what it can show at once (open item 47): the
/// content, the viewport the bars leave, and how far either can scroll. Measured in R2025b
/// (probe <c>probe_47</c>; open item 367's probes <c>pb</c>, <c>pf</c>, <c>pg</c>): a panel's and a
/// figure's content reaches from their bottom-left corner up and right as far as the farthest
/// child's far edge, never below or left of it; the inner area itself is content; a bar is 17
/// pixels; a grid's content is its tracks (<see cref="UiGridMath"/>).
/// </summary>
/// <param name="Content">The size of everything there is to show.</param>
/// <param name="Viewport">The size of the part shown at once: the inner area less the bars.</param>
/// <param name="Vertical">Whether a bar runs down the right edge.</param>
/// <param name="Horizontal">Whether a bar runs along the bottom edge.</param>
public readonly record struct UiScrollMeasure(Size2D Content, Size2D Viewport, bool Vertical, bool Horizontal)
{
    /// <summary>How far the content can scroll across, in pixels; zero when it fits.</summary>
    public double MaxX => System.Math.Max(0, Content.Width - Viewport.Width);

    /// <summary>How far the content can scroll down, in pixels; zero when it fits.</summary>
    public double MaxY => System.Math.Max(0, Content.Height - Viewport.Height);

    /// <summary>An offset kept within what there is to scroll.</summary>
    public double ClampX(double x) => double.IsNaN(x) ? 0 : System.Math.Clamp(x, 0, MaxX);

    /// <inheritdoc cref="ClampX" />
    public double ClampY(double y) => double.IsNaN(y) ? 0 : System.Math.Clamp(y, 0, MaxY);
}

/// <summary>The arithmetic of scrolling a panel, a tab, a button group or a <c>uifigure</c> (open item 47).</summary>
public static class UiScrolling
{
    /// <summary>
    /// The thickness of a panel's, a tab's or a figure's scroll bar, 17 pixels as a grid's (open item
    /// 367: a 500-pixel child scrolls 202 pixels across a 298-pixel tab and 219 once a bar runs down
    /// its right, and probe_47's figure scrolls 216 and 136 with bars both ways).
    /// </summary>
    public const double BarSize = 17;

    /// <summary>
    /// Measures a container whose content reaches <paramref name="right"/> pixels across and
    /// <paramref name="top"/> pixels up from its inner area's bottom-left corner (<see cref="Extent"/>),
    /// as R2025b's <c>calculateScrollableState</c> does (open item 367): a direction whose content
    /// reaches past the inner area takes a bar; when only one does, the other takes one too unless its
    /// far edge and the bar, cut down to whole pixels, fit the inner area, and when they fit the content
    /// box gives the bar its room, so the content does not scroll that way. A tab
    /// (<paramref name="tabBorder"/>, its group's 1-pixel border) takes its group's border off the top
    /// and the bottom in the vertical test (<c>_contentBoxHackFcn</c>): 2 pixels of grace, as a grid
    /// in a tab has (open item 312). A 500-pixel-wide child in a 298-by-175 tab takes no vertical bar
    /// up to 160 pixels high and takes one from 161; in a borderless panel of that size from 159.
    /// </summary>
    public static UiScrollMeasure Measure(Size2D inner, double right, double top, double tabBorder = 0)
    {
        double width = System.Math.Max(inner.Width, right);
        double height = System.Math.Max(inner.Height, top);
        bool horizontal = width > inner.Width;
        bool vertical = height > inner.Height;
        if (horizontal && !vertical)
        {
            if (System.Math.Floor(top + BarSize - (2 * tabBorder)) <= inner.Height)
            {
                height -= BarSize;
            }
            else
            {
                vertical = true;
            }
        }

        if (vertical && !horizontal)
        {
            if (System.Math.Floor(right + BarSize) <= inner.Width)
            {
                width -= BarSize;
            }
            else
            {
                horizontal = true;
            }
        }

        var view = new Size2D(
            System.Math.Max(0, inner.Width - (vertical ? BarSize : 0)),
            System.Math.Max(0, inner.Height - (horizontal ? BarSize : 0)));
        return new UiScrollMeasure(new Size2D(System.Math.Max(0, width), System.Math.Max(0, height)), view, vertical, horizontal);
    }

    /// <summary>
    /// Where a child's far edge lies, from the content's edge, given MATLAB's 1-based start and its
    /// length: R2025b's bounding box, in the whole pixels the browser snaps it to, a half up (open
    /// item 367, probe <c>pg</c>: a child at y = 1 and 300 high scrolls 125 pixels in a 175-pixel
    /// panel, 300.5 high 126; one 175.4 high fits, 175.6 scrolls a pixel).
    /// </summary>
    public static double FarEdge(double start, double length) => System.Math.Floor(start - 1 + length + 0.5);

    /// <summary>How far right and how far up the children of a container reach, from its inner area's bottom-left corner.</summary>
    public static (double Right, double Top) Extent(IEnumerable<UiObject> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        double right = 0;
        double top = 0;
        foreach (UiObject child in children)
        {
            if (child is UiGridLayoutModel)
            {
                continue; // a grid fills its parent and has no place of its own
            }

            Rect2D box = child.PixelPosition();
            right = System.Math.Max(right, FarEdge(box.X, box.Width));
            top = System.Math.Max(top, FarEdge(box.Y, box.Height));
        }

        return (right, top);
    }

    /// <summary>
    /// A panel's, a tab's or a button group's measure, from its model. A panel scrolls its content
    /// box (<see cref="UiPanelModel.GridArea"/>), which under a title in a <c>uifigure</c> is the band
    /// of a line and its border shorter than <c>InnerPosition</c> (open item 377, ADR 0411: probe_47's
    /// panel shows 61.23 pixels at once, not 70).
    /// </summary>
    public static UiScrollMeasure MeasureContainer(UiContainerModel container)
    {
        ArgumentNullException.ThrowIfNull(container);
        (double right, double top) = Extent(container.Components);
        Size2D inner = container is UiPanelModel panel ? panel.GridArea() : container.InnerPixelSize;
        return Measure(inner, right, top, container is UiTabModel ? UiGridMath.TabGroupBorder : 0);
    }

    /// <summary>
    /// How far a panel, a tab or a button group can scroll down in the whole pixels a browser scrolls
    /// (open item 377, ADR 0411): the content's height less the viewport's, each rounded a half up. A
    /// titled panel's viewport is a fraction of a pixel: probe_47's 61.23 pixels over 169 of content
    /// scroll 108 (where the exact <see cref="UiScrollMeasure.MaxY"/> is 107.77), so its location at
    /// the bottom reads 0.77; a 9-pixel title's 64.92 pixels scroll 104 and read 1.08.
    /// </summary>
    public static double WholeMaxY(UiScrollMeasure measure) =>
        measure.MaxY <= 0
            ? 0
            : System.Math.Max(0, System.Math.Floor(measure.Content.Height + 0.5) - System.Math.Floor(measure.Viewport.Height + 0.5));

    /// <summary>A <c>uifigure</c>'s measure, from its model.</summary>
    public static UiScrollMeasure MeasureFigure(FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        (double right, double top) = Extent(figure.Components);
        return Measure(figure.Size, right, top);
    }

    /// <summary>
    /// A grid's measure: its tracks against its own rectangle, with its own 17-pixel bars. The browser
    /// scrolls whole pixels: content of a fractional size scrolls as far as its size rounded, a half
    /// up (R2025b, probe <c>p312c</c> of open item 312: 180.25 pixels in a 150-pixel viewport scroll
    /// 30, 180.5 scroll 31).
    /// </summary>
    public static UiScrollMeasure MeasureGrid(UiGridLayoutModel grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        UiGridScrolled scrolled = grid.Scrolled();
        Size2D content = scrolled.Arrangement.Content;
        return new UiScrollMeasure(
            new Size2D(System.Math.Floor(content.Width + 0.5), System.Math.Floor(content.Height + 0.5)),
            scrolled.Viewport,
            scrolled.Vertical,
            scrolled.Horizontal);
    }
}
