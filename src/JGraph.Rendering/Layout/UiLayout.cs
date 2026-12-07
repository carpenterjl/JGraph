using JGraph.Core.Model;
using JGraph.Core.Primitives;

namespace JGraph.Rendering.Layout;

/// <summary>
/// Where one control goes on the figure's surface, top-left origin, in DIPs. <c>Visible</c> is the
/// control's own and every ancestor's; <c>Clip</c> is the part of the surface its containers leave
/// it; <c>Occluders</c> are the panels stacked over it, which hide it where they cross it.
/// </summary>
public readonly record struct UiPlacement(
    UiControlFrame Control,
    Rect2D Box,
    bool Visible,
    Rect2D Clip,
    IReadOnlyList<Rect2D> Occluders,
    int Order = 0);

/// <summary>
/// Where one <c>uifigure</c> component goes (U5), as <see cref="UiPlacement"/> says of a classic
/// control. <c>Order</c> is its place in the painting order among controls and components alike.
/// </summary>
public readonly record struct UiComponentPlacement(
    UiComponentFrame Component,
    Rect2D Box,
    bool Visible,
    Rect2D Clip,
    IReadOnlyList<Rect2D> Occluders,
    int Order);

/// <summary>
/// Where the strip of a tab group's headings goes (U8): along one edge of the group's box. The
/// window puts the headings there; the renderer draws the group's box and the page that shows.
/// </summary>
public readonly record struct UiTabStripPlacement(
    UiTabGroupFrame Group,
    Rect2D Box,
    bool Visible,
    Rect2D Clip,
    IReadOnlyList<Rect2D> Occluders,
    int Order);

/// <summary>
/// Where one panel goes: its whole box, the inner area its children and axes are placed in, and the
/// part of the surface its ancestors leave it. <c>Depth</c> counts its container ancestors.
/// </summary>
public sealed record UiPanelPlacement(
    UiPanelFrame Panel,
    Rect2D Box,
    Rect2D Inner,
    Rect2D Clip,
    bool Visible,
    int Depth,
    IReadOnlyList<UiPanelPlacement> Children)
{
    /// <summary>
    /// For a grid: the cell of each axes placed in it, on the figure's surface — where the renderer
    /// draws that axes, so it follows a window being resized before its script has heard of it.
    /// </summary>
    public IReadOnlyDictionary<AxesModel, Rect2D>? AxesCells { get; init; }

    /// <summary>For a grid: the size its tracks, spacing and padding come to.</summary>
    public Size2D Content { get; init; }

    /// <summary>
    /// For a grid: how its tracks were laid out — each one's size and where it begins — which the
    /// visual designer draws the grid's cells from (designer plan, DS4).
    /// </summary>
    public UiGridArrangement? Grid { get; init; }

    /// <summary>
    /// For a grid: the rectangle on the surface its tracks are laid in — its viewport, moved by any
    /// scrolling — whose top-left corner the padding and the track starts count from.
    /// </summary>
    public Rect2D GridOrigin { get; init; }

    /// <summary>For a grid: its padding, MATLAB's <c>[left bottom right top]</c>.</summary>
    public IReadOnlyList<double> GridPadding { get; init; } = [];

    /// <summary>
    /// For a scrollable grid whose tracks do not fit: the bar along its right edge and the bar along
    /// its bottom, on the surface, and how far it is scrolled from the left and from the top. The
    /// part of it that shows what it holds is <see cref="Inner"/>.
    /// </summary>
    public Rect2D? VerticalBar { get; init; }

    /// <inheritdoc cref="VerticalBar" />
    public Rect2D? HorizontalBar { get; init; }

    /// <inheritdoc cref="VerticalBar" />
    public double ScrollX { get; init; }

    /// <inheritdoc cref="VerticalBar" />
    public double ScrollY { get; init; }

    /// <summary>
    /// For a scrollable panel whose children do not fit (open item 47): the part of its inner area
    /// that shows them, the bars aside. <see cref="Inner"/> is then the whole of the content, moved
    /// under the viewport, which is where the children and the panel's axes are placed.
    /// </summary>
    public Rect2D? Viewport { get; init; }
}

/// <summary>
/// A scrollable <c>uifigure</c> whose components do not fit (open item 47): the viewport, the size
/// of everything it holds, the bars along its edges, and how far it is scrolled from the left and
/// the top. The components and the figure's own axes are placed in the content, moved under the viewport.
/// </summary>
public readonly record struct UiScrollPlacement(
    Rect2D Viewport,
    Size2D Content,
    Rect2D? VerticalBar,
    Rect2D? HorizontalBar,
    double ScrollX,
    double ScrollY);

/// <summary>The layout of one frame at one figure size.</summary>
public sealed class UiLayoutResult
{
    private readonly Dictionary<UiContainerModel, UiPanelPlacement> _bySource;

    internal UiLayoutResult(
        IReadOnlyList<UiPlacement> controls,
        IReadOnlyList<UiComponentPlacement> components,
        IReadOnlyList<UiPanelPlacement> roots,
        Dictionary<UiContainerModel, UiPanelPlacement> bySource,
        IReadOnlyList<UiTabStripPlacement> tabStrips)
    {
        Controls = controls;
        Components = components;
        Panels = roots;
        _bySource = bySource;
        TabStrips = tabStrips;
    }

    /// <summary>The strip of headings of every tab group, in painting order (U8).</summary>
    public IReadOnlyList<UiTabStripPlacement> TabStrips { get; }

    /// <summary>Every <c>uifigure</c> component, in painting order (U5).</summary>
    public IReadOnlyList<UiComponentPlacement> Components { get; }

    /// <summary>Every control, in painting order.</summary>
    public IReadOnlyList<UiPlacement> Controls { get; }

    /// <summary>The figure's own panels, back to front; each holds the panels inside it.</summary>
    public IReadOnlyList<UiPanelPlacement> Panels { get; }

    /// <summary>How a scrollable figure is scrolled, or null when the figure does not scroll (open item 47).</summary>
    public UiScrollPlacement? FigureScroll { get; init; }

    /// <summary>The placement of a container, when the frame holds it.</summary>
    public UiPanelPlacement? Find(UiContainerModel? container) =>
        container is not null && _bySource.TryGetValue(container, out UiPanelPlacement? placement) ? placement : null;
}

/// <summary>
/// The pure layout of a frame (app-building plan, section A): from a <see cref="UiFrame"/> and the
/// size of the figure's drawable area to the rectangle each container and component occupies, what
/// clips it and whether it shows. The window's component layer and the renderer read the same
/// answer, and a window resize runs it again on the last frame without asking the script.
/// </summary>
public static class UiLayout
{
    /// <summary>
    /// MATLAB places a component by its bottom-left corner in its parent's inner area, in the
    /// component's own units (see <see cref="UiUnitConverter"/>); a pixel is a DIP and pixel 1 is the
    /// parent's edge.
    /// </summary>
    public static UiLayoutResult Compute(UiFrame frame, Size2D figure)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var surface = new Rect2D(0, 0, figure.Width, figure.Height);
        var walk = new Walk();

        // A scrollable uifigure places its components in the whole of what it holds, moved under
        // the viewport its bars leave (open item 47); it starts at its top, as a panel does.
        Rect2D area = surface;
        Rect2D clip = surface;
        UiScrollPlacement? figureScroll = null;
        if (frame.FigureScrollable)
        {
            (double right, double top) = ChildrenExtent(frame.Roots, figure);
            UiScrollMeasure measure = UiScrolling.Measure(figure, right, top);
            double scrollX = measure.ClampX(frame.FigureScrollX);
            double scrollY = measure.ClampY(frame.FigureScrollY);
            var viewport = new Rect2D(0, 0, measure.Viewport.Width, measure.Viewport.Height);
            area = new Rect2D(-scrollX, -scrollY, measure.Content.Width, measure.Content.Height);
            clip = viewport;
            figureScroll = new UiScrollPlacement(
                viewport,
                measure.Content,
                measure.Vertical ? new Rect2D(viewport.Width, 0, figure.Width - viewport.Width, viewport.Height) : null,
                measure.Horizontal ? new Rect2D(0, viewport.Height, viewport.Width, figure.Height - viewport.Height) : null,
                scrollX,
                scrollY);
        }

        IReadOnlyList<UiPanelPlacement> roots = walk.Place(frame.Roots, area, area, clip, visible: true, depth: 0, [], null);

        // A panel painted after a control, and not one of its ancestors, lies over it: the control is
        // a window element above the drawn surface, so it has to be cut away where the panel crosses.
        IReadOnlyList<Rect2D> Over(Rect2D box, int order, IReadOnlyList<UiPanelFrame> ancestors)
        {
            List<Rect2D>? occluders = null;
            foreach ((UiPanelPlacement panel, int panelOrder) in walk.Panels)
            {
                if (panelOrder > order && panel.Visible && !ancestors.Contains(panel.Panel)
                    && Intersect(panel.Box, panel.Clip) is { IsEmpty: false } shown
                    && Intersect(shown, box) is { IsEmpty: false })
                {
                    (occluders ??= []).Add(shown);
                }
            }

            return occluders ?? (IReadOnlyList<Rect2D>)[];
        }

        var controls = new List<UiPlacement>(walk.Controls.Count);
        foreach ((UiPlacement placement, int order, IReadOnlyList<UiPanelFrame> ancestors) in walk.Controls)
        {
            controls.Add(placement with { Occluders = Over(placement.Box, order, ancestors), Order = order });
        }

        var components = new List<UiComponentPlacement>(walk.Components.Count);
        foreach ((UiComponentPlacement placement, IReadOnlyList<UiPanelFrame> ancestors) in walk.Components)
        {
            components.Add(placement with { Occluders = Over(placement.Box, placement.Order, ancestors) });
        }

        var strips = new List<UiTabStripPlacement>(walk.TabStrips.Count);
        foreach ((UiTabStripPlacement placement, IReadOnlyList<UiPanelFrame> ancestors) in walk.TabStrips)
        {
            strips.Add(placement with { Occluders = Over(placement.Box, placement.Order, ancestors) });
        }

        return new UiLayoutResult(controls, components, roots, walk.BySource, strips) { FigureScroll = figureScroll };
    }

    /// <summary>
    /// How far right and how far up a container's children reach, in pixels from its inner area's
    /// bottom-left corner — what a scrollable container has to show (open item 47). A grid fills
    /// its parent and has no place of its own.
    /// </summary>
    private static (double Right, double Top) ChildrenExtent(IReadOnlyList<IUiNodeFrame> nodes, Size2D inner)
    {
        double right = 0;
        double top = 0;
        foreach (IUiNodeFrame node in nodes)
        {
            if (node is UiGridFrame)
            {
                continue;
            }

            // The far edge in R2025b's whole pixels (UiScrolling.Extent, open item 367).
            Rect2D box = UiUnitConverter.ToPixels(node.Position, node.Units, inner);
            right = System.Math.Max(right, UiScrolling.FarEdge(box.X, box.Width));
            top = System.Math.Max(top, UiScrolling.FarEdge(box.Y, box.Height));
        }

        return (right, top);
    }

    /// <summary>The controls of <see cref="Compute"/>, for a caller that wants nothing else.</summary>
    public static IReadOnlyList<UiPlacement> Place(UiFrame frame, Size2D figure) => Compute(frame, figure).Controls;

    private sealed class Walk
    {
        private int _order;

        public List<(UiPlacement Placement, int Order, IReadOnlyList<UiPanelFrame> Ancestors)> Controls { get; } = [];

        public List<(UiComponentPlacement Placement, IReadOnlyList<UiPanelFrame> Ancestors)> Components { get; } = [];

        public List<(UiPanelPlacement Panel, int Order)> Panels { get; } = [];

        public List<(UiTabStripPlacement Placement, IReadOnlyList<UiPanelFrame> Ancestors)> TabStrips { get; } = [];

        public Dictionary<UiContainerModel, UiPanelPlacement> BySource { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Places the nodes of one container. <paramref name="area"/> is where its children are
        /// placed; <paramref name="gridArea"/> is what a grid among them fills, which in a titled
        /// panel is a little less; <paramref name="cells"/>, when the container is itself a grid,
        /// is the cell it gave each node, as MATLAB's pixel rectangle in <paramref name="area"/>.
        /// </summary>
        public IReadOnlyList<UiPanelPlacement> Place(
            IReadOnlyList<IUiNodeFrame> nodes, Rect2D area, Rect2D gridArea, Rect2D clip, bool visible, int depth,
            IReadOnlyList<UiPanelFrame> ancestors, IReadOnlyList<Rect2D>? cells)
        {
            var panels = new List<UiPanelPlacement>();
            var size = new Size2D(area.Width, area.Height);
            for (int index = 0; index < nodes.Count; index++)
            {
                IUiNodeFrame node = nodes[index];
                Rect2D box;
                if (cells is not null)
                {
                    // A slider has its track of the cell, a knob, a switch, a lamp and a round gauge
                    // the largest of their shape that fits with what they draw round it (U9).
                    Rect2D cell = cells[index];
                    if (node is UiComponentFrame component)
                    {
                        cell = UiShapedCells.InCell(component, cell);
                    }

                    box = OnSurface(area, cell);
                }
                else if (node is UiGridFrame)
                {
                    box = gridArea;
                }
                else if (node is UiPanelFrame { FillsParent: true })
                {
                    box = area; // a tab is the whole of what its group leaves
                }
                else
                {
                    box = OnSurface(area, UiUnitConverter.ToPixels(node.Position, node.Units, size));
                }

                bool shown = visible && node.Visible;
                int order = _order++;
                switch (node)
                {
                    case UiControlFrame control:
                        Controls.Add((new UiPlacement(control, box, shown, clip, []), order, ancestors));
                        break;

                    case UiComponentFrame component:
                        Components.Add((new UiComponentPlacement(component, box, shown, clip, [], order), ancestors));
                        break;

                    case UiGridFrame grid:
                    {
                        IReadOnlyList<UiGridItem> items = grid.Items();

                        // A grid that scrolls shows what it holds through a viewport in its top-left
                        // corner, with a bar along each edge it overflows, and is moved under it. At
                        // design time no grid scrolls, as in App Designer.
                        UiGridScrolled scrolled = grid.Scrollable && !grid.DesignTime
                            ? UiGridMath.ArrangeScrolling(
                                grid.Rows, grid.Columns, grid.Padding, grid.RowSpacing, grid.ColumnSpacing,
                                new Size2D(box.Width, box.Height), items, grid.TabBorder)
                            : new UiGridScrolled(
                                UiGridMath.Arrange(
                                    grid.Rows, grid.Columns, grid.Padding, grid.RowSpacing, grid.ColumnSpacing,
                                    new Size2D(box.Width, box.Height), items, grid.DesignTime),
                                new Size2D(box.Width, box.Height), false, false);
                        UiGridArrangement arrangement = scrolled.Arrangement;
                        var viewport = new Rect2D(box.X, box.Y, scrolled.Viewport.Width, scrolled.Viewport.Height);
                        double scrollX = scrolled.Horizontal
                            ? System.Math.Clamp(grid.ScrollX, 0, System.Math.Max(0, arrangement.Content.Width - viewport.Width))
                            : 0;
                        double scrollY = scrolled.Vertical
                            ? System.Math.Clamp(grid.ScrollY, 0, System.Math.Max(0, arrangement.Content.Height - viewport.Height))
                            : 0;
                        var moved = new Rect2D(viewport.X - scrollX, viewport.Y - scrollY, viewport.Width, viewport.Height);

                        // A grid is drawn as a panel with no border and no title: its background.
                        var drawn = new UiPanelFrame(
                            grid.Source, new Rect2D(1, 1, box.Width, box.Height), UiUnits.Pixels, grid.Visible, UiEnable.On,
                            string.Empty, UiTitlePosition.LeftTop, UiBorderType.None, 0, grid.Background, null, null, null,
                            grid.Background, string.Empty, 12, false, false, new Thickness(0), grid.Children);
                        // At design time a grid's tracks are drawn past it when they overflow, as App
                        // Designer draws them; a running grid clips them at its viewport.
                        Rect2D gridClip = grid.DesignTime ? clip : Intersect(clip, viewport);
                        var within = new List<UiPanelFrame>(ancestors) { drawn };
                        int gridSlot = Panels.Count;
                        Panels.Add((null!, order));
                        IReadOnlyList<UiPanelPlacement> gridChildren = Place(
                            grid.Children, moved, moved, gridClip, shown, depth + 1, within,
                            [.. arrangement.Cells.Take(grid.Children.Count)]);
                        var axesCells = new Dictionary<AxesModel, Rect2D>(ReferenceEqualityComparer.Instance);
                        for (int a = 0; a < grid.Axes.Count; a++)
                        {
                            axesCells[grid.Axes[a].Source] = OnSurface(moved, arrangement.Cells[grid.Children.Count + a]);
                        }

                        var gridPlacement = new UiPanelPlacement(drawn, box, viewport, clip, shown, depth, gridChildren)
                        {
                            AxesCells = axesCells,
                            Content = arrangement.Content,
                            Grid = arrangement,
                            GridOrigin = moved,
                            GridPadding = grid.Padding,
                            VerticalBar = scrolled.Vertical
                                ? new Rect2D(box.X + viewport.Width, box.Y, box.Width - viewport.Width, viewport.Height)
                                : null,
                            HorizontalBar = scrolled.Horizontal
                                ? new Rect2D(box.X, box.Y + viewport.Height, viewport.Width, box.Height - viewport.Height)
                                : null,
                            ScrollX = scrollX,
                            ScrollY = scrollY,
                        };
                        Panels[gridSlot] = (gridPlacement, order);
                        BySource[grid.Source] = gridPlacement;
                        panels.Add(gridPlacement);
                        break;
                    }

                    case UiTabGroupFrame tabs:
                    {
                        // The group is drawn as a bordered box; its pages are panels in what the
                        // strip of headings and the border leave, and the strip is the window's.
                        Thickness edge = tabs.Insets;
                        var pageArea = new Rect2D(
                            box.X + edge.Left,
                            box.Y + edge.Top,
                            System.Math.Max(0, box.Width - edge.Left - edge.Right),
                            System.Math.Max(0, box.Height - edge.Top - edge.Bottom));
                        Rect2D strip = tabs.Location switch
                        {
                            UiTabLocation.Top => new Rect2D(box.X, box.Y, box.Width, System.Math.Min(box.Height, edge.Top)),
                            UiTabLocation.Bottom => new Rect2D(
                                box.X, pageArea.Y + pageArea.Height, box.Width, System.Math.Min(box.Height, edge.Bottom)),
                            UiTabLocation.Left => new Rect2D(box.X, box.Y, System.Math.Min(box.Width, edge.Left), box.Height),
                            _ => new Rect2D(pageArea.X + pageArea.Width, box.Y, System.Math.Min(box.Width, edge.Right), box.Height),
                        };
                        var shell = new UiPanelFrame(
                            tabs.Source, new Rect2D(1, 1, box.Width, box.Height), UiUnits.Pixels, tabs.Visible, UiEnable.On,
                            string.Empty, UiTitlePosition.LeftTop, UiBorderType.Line, 1, TabShellFill, null, TabShellEdge, TabShellEdge,
                            TabShellEdge, string.Empty, 12, false, false, edge, tabs.Children);
                        Rect2D pageClip = Intersect(clip, pageArea);
                        var under = new List<UiPanelFrame>(ancestors) { shell };
                        int shellSlot = Panels.Count;
                        Panels.Add((null!, order));
                        TabStrips.Add((new UiTabStripPlacement(tabs, strip, shown, clip, [], order), ancestors));
                        IReadOnlyList<UiPanelPlacement> pages =
                            Place(tabs.Children, pageArea, pageArea, pageClip, shown, depth + 1, under, null);
                        var shellPlacement = new UiPanelPlacement(shell, box, pageArea, clip, shown, depth, pages);
                        Panels[shellSlot] = (shellPlacement, order);
                        BySource[tabs.Source] = shellPlacement;
                        panels.Add(shellPlacement);
                        break;
                    }

                    case UiPanelFrame panel:
                    {
                        Thickness inset = panel.Insets;
                        var inner = new Rect2D(
                            box.X + inset.Left,
                            box.Y + inset.Top,
                            System.Math.Max(0, box.Width - inset.Left - inset.Right),
                            System.Math.Max(0, box.Height - inset.Top - inset.Bottom));

                        // A scrollable panel shows its children through a viewport in the top-left of
                        // its inner area, with a bar along each edge they overflow, and places them in
                        // the whole of what they reach, moved under it (open item 47). It starts at
                        // the top (probe_47).
                        Rect2D viewport = inner;
                        Rect2D childArea = inner;
                        UiScrollMeasure? scrolled = null;
                        double scrollX = 0;
                        double scrollY = 0;
                        if (panel.Scrollable)
                        {
                            // It scrolls its content box, which under a uifigure title is the band of a
                            // line shorter than its inner area (UiScrolling.MeasureContainer, ADR 0411).
                            if (panel.GridInsets is { } contentInset)
                            {
                                inner = new Rect2D(
                                    box.X + contentInset.Left,
                                    box.Y + contentInset.Top,
                                    System.Math.Max(0, box.Width - contentInset.Left - contentInset.Right),
                                    System.Math.Max(0, box.Height - contentInset.Top - contentInset.Bottom));
                            }

                            var innerSize = new Size2D(inner.Width, inner.Height);
                            (double right, double top) = ChildrenExtent(panel.Children, innerSize);
                            UiScrollMeasure measure = UiScrolling.Measure(innerSize, right, top, panel.FillsParent ? UiGridMath.TabGroupBorder : 0);
                            scrollX = measure.ClampX(panel.ScrollX);
                            scrollY = measure.ClampY(panel.ScrollY);
                            viewport = new Rect2D(inner.X, inner.Y, measure.Viewport.Width, measure.Viewport.Height);
                            childArea = new Rect2D(inner.X - scrollX, inner.Y - scrollY, measure.Content.Width, measure.Content.Height);
                            scrolled = measure;
                        }

                        Rect2D innerClip = Intersect(clip, viewport);
                        var inside = new List<UiPanelFrame>(ancestors) { panel };
                        int slot = Panels.Count;
                        Panels.Add((null!, order));
                        Thickness forGrid = panel.GridInsets ?? inset;
                        var gridInner = new Rect2D(
                            box.X + forGrid.Left,
                            box.Y + forGrid.Top,
                            System.Math.Max(0, box.Width - forGrid.Left - forGrid.Right),
                            System.Math.Max(0, box.Height - forGrid.Top - forGrid.Bottom));
                        IReadOnlyList<UiPanelPlacement> children =
                            Place(panel.Children, childArea, scrolled is null ? gridInner : childArea, innerClip, shown, depth + 1, inside, null);
                        var placement = new UiPanelPlacement(panel, box, childArea, clip, shown, depth, children)
                        {
                            Viewport = scrolled is null ? null : viewport,
                            Content = scrolled?.Content ?? default,
                            VerticalBar = scrolled is { Vertical: true }
                                ? new Rect2D(viewport.X + viewport.Width, viewport.Y, inner.Width - viewport.Width, viewport.Height)
                                : null,
                            HorizontalBar = scrolled is { Horizontal: true }
                                ? new Rect2D(viewport.X, viewport.Y + viewport.Height, viewport.Width, inner.Height - viewport.Height)
                                : null,
                            ScrollX = scrollX,
                            ScrollY = scrollY,
                        };
                        Panels[slot] = (placement, order);
                        BySource[panel.Source] = placement;
                        panels.Add(placement);
                        break;
                    }
                }
            }

            return panels;
        }
    }

    /// <summary>The grey a tab group's strip stands on, and the grey of the line round the group.</summary>
    private static readonly UiColor TabShellFill = new(240 / 255.0, 240 / 255.0, 240 / 255.0);

    private static readonly UiColor TabShellEdge = new(200 / 255.0, 200 / 255.0, 200 / 255.0);

    /// <summary>MATLAB's pixel rectangle in an area as a rectangle on the surface, Y downward.</summary>
    private static Rect2D OnSurface(Rect2D area, Rect2D pixels) => new(
        area.X + pixels.X - 1,
        area.Y + area.Height - (pixels.Y - 1) - pixels.Height,
        pixels.Width,
        pixels.Height);

    /// <summary>The overlap of two rectangles, empty when they do not meet.</summary>
    public static Rect2D Intersect(Rect2D a, Rect2D b)
    {
        double left = System.Math.Max(a.X, b.X);
        double top = System.Math.Max(a.Y, b.Y);
        double right = System.Math.Min(a.X + a.Width, b.X + b.Width);
        double bottom = System.Math.Min(a.Y + a.Height, b.Y + b.Height);
        return right > left && bottom > top ? new Rect2D(left, top, right - left, bottom - top) : new Rect2D(left, top, 0, 0);
    }

    /// <summary>
    /// The font a component names, as the machine has it: MATLAB's classic default MS Sans Serif is a
    /// bitmap font Windows maps to Microsoft Sans Serif, and Helvetica, the uifigure default, is Arial
    /// here. One table, so text is measured and drawn in the same face.
    /// </summary>
    public static string FontFamily(string name) => UiFonts.Family(name);
}
