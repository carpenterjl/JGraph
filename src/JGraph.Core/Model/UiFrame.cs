using JGraph.Core.Primitives;

namespace JGraph.Core.Model;

/// <summary>One node of a frame: a control, or a container with the nodes inside it.</summary>
public interface IUiNodeFrame
{
    /// <summary>MATLAB's <c>Position</c>, in <see cref="Units"/>.</summary>
    Rect2D Position { get; }

    UiUnits Units { get; }

    /// <summary>The node's own <c>Visible</c>; what shows is this and every ancestor's.</summary>
    bool Visible { get; }

    /// <summary>The node's cell, when its parent is a grid (U5).</summary>
    UiGridCell? Cell => null;

    /// <summary>The size the node asks for in a <c>'fit'</c> track of a grid (U5).</summary>
    Size2D Fit => default;

    /// <summary>What the node asks for once its cell has a size, when that changes it (open item 312); it reads only what was copied.</summary>
    Func<Size2D, Size2D>? FitIn => null;
}

/// <summary>
/// One <c>uicontrol</c> as a frame snapshot holds it: every value the window needs to draw and place
/// it, copied out of the model on the script thread, so the interface thread never reads a model the
/// script is writing. <c>Source</c> is there to route a user's action back and is never read;
/// <c>Position</c> is MATLAB's, in <c>Units</c>; <c>FontSize</c> is in pixels of 1/96 inch;
/// <c>UserWriteSeq</c> is the last user edit the model had taken.
/// </summary>
public sealed record UiControlFrame(
    UiControlModel Source,
    UiControlStyle Style,
    Rect2D Position,
    bool Visible,
    UiEnable Enable,
    UiText Text,
    UiHorizontalAlignment Alignment,
    UiColor? Background,
    UiColor? Foreground,
    string FontName,
    double FontSize,
    bool Bold,
    bool Italic,
    string Tooltip,
    long UserWriteSeq,
    UiUnits Units = UiUnits.Pixels,
    UiNumbers? Value = null,
    double Min = 0,
    double Max = 1,
    double StepSmall = 0.01,
    double StepLarge = 0.1,
    double ListboxTop = 1,
    UiImage? Image = null,
    bool InGroup = false,
    int FocusRequests = 0,
    string Tag = "") : IUiNodeFrame
{
    /// <summary>Whether <c>Max - Min</c> exceeds one: a multi-line edit field, a multiple-selection list.</summary>
    public bool IsMultiple => Max - Min > 1;

    /// <summary>The first element of <c>Value</c>, or NaN when it has none.</summary>
    public double Scalar => Value is { Data.Count: > 0 } value ? value.Data[0] : double.NaN;
}

/// <summary>
/// One <c>uipanel</c> as a frame snapshot holds it, with the nodes inside it in creation order.
/// <c>Insets</c> is how far its inner area stands in from each edge, in pixels, worked out on the
/// script thread by the model so that the window and a script's <c>InnerPosition</c> agree.
/// </summary>
public sealed record UiPanelFrame(
    UiContainerModel Source,
    Rect2D Position,
    UiUnits Units,
    bool Visible,
    UiEnable Enable,
    string Title,
    UiTitlePosition TitlePosition,
    UiBorderType BorderType,
    double BorderWidth,
    UiColor Background,
    UiColor? Foreground,
    UiColor? BorderColor,
    UiColor? Highlight,
    UiColor Shadow,
    string FontName,
    double FontSize,
    bool Bold,
    bool Italic,
    Thickness Insets,
    IReadOnlyList<IUiNodeFrame> Children,
    double? Fill = null,
    UiColor? FillColor = null,
    UiGridCell? Cell = null,
    Size2D Fit = default,
    Thickness? GridInsets = null) : IUiNodeFrame
{
    /// <summary>Whether the panel fills the area its parent gives its children: a tab does (U8).</summary>
    public bool FillsParent { get; init; }

    /// <summary>Whether the panel scrolls its children (open item 47), and how far it is scrolled from the left and the top of them.</summary>
    public bool Scrollable { get; init; }

    /// <inheritdoc cref="Scrollable" />
    public double ScrollX { get; init; }

    /// <inheritdoc cref="Scrollable" />
    public double ScrollY { get; init; }

    /// <summary>Whether the panel has no background of its own: a tab whose colour is <c>'none'</c>.</summary>
    public bool Clear { get; init; }
}

/// <summary>One tab's heading as a frame holds it.</summary>
public sealed record UiTabHeading(UiTabModel Source, string Title, UiColor? Foreground, string Tooltip, string Tag);

/// <summary>
/// One <c>uitabgroup</c> as a frame snapshot holds it (app-building plan, U8): where it is, which
/// edge its headings run along, the headings, which tab shows, and the tabs themselves as panels
/// that fill what the strip leaves — each visible only when it is the one showing.
/// </summary>
public sealed record UiTabGroupFrame(
    UiTabGroupModel Source,
    Rect2D Position,
    UiUnits Units,
    bool Visible,
    UiTabLocation Location,
    int Selected,
    IReadOnlyList<UiTabHeading> Headings,
    Thickness Insets,
    IReadOnlyList<IUiNodeFrame> Children,
    string Tooltip,
    string Tag,
    UiGridCell? Cell = null,
    Size2D Fit = default) : IUiNodeFrame;

/// <summary>
/// One axes placed in a grid, as the grid's frame holds it: where it sits and what it asks for. The
/// layout answers its cell, so the renderer can keep it there while a window is being resized.
/// </summary>
public sealed record UiAxesCellFrame(AxesModel Source, UiGridCell Cell, Size2D Fit);

/// <summary>
/// One <c>uigridlayout</c> as a frame snapshot holds it (app-building plan, U5): its tracks, its
/// padding and spacing, and the nodes and axes inside it with their cells and the sizes they ask
/// for — everything the layout needs to place them again at any size without asking the script.
/// </summary>
public sealed record UiGridFrame(
    UiGridLayoutModel Source,
    bool Visible,
    IReadOnlyList<UiGridTrack> Rows,
    IReadOnlyList<UiGridTrack> Columns,
    IReadOnlyList<double> Padding,
    double RowSpacing,
    double ColumnSpacing,
    UiColor Background,
    bool Scrollable,
    IReadOnlyList<IUiNodeFrame> Children,
    IReadOnlyList<UiAxesCellFrame> Axes,
    UiGridCell? Cell = null,
    Size2D Fit = default,
    double ScrollX = 0,
    double ScrollY = 0,
    bool DesignTime = false) : IUiNodeFrame
{
    /// <summary>A grid has no place of its own: it fills the area its parent gives it.</summary>
    public Rect2D Position => new(1, 1, 0, 0);

    public UiUnits Units => UiUnits.Pixels;

    /// <summary>The border of the tab group whose tab this grid fills (<see cref="UiGridLayoutModel.TabBorder"/>, open item 312); 0 anywhere else.</summary>
    public double TabBorder { get; init; }

    /// <summary>Everything placed in the grid as the arithmetic needs it: nodes first, then axes, each with its cell and what it asks for.</summary>
    public IReadOnlyList<UiGridItem> Items()
    {
        var items = new List<UiGridItem>(Children.Count + Axes.Count);
        foreach (IUiNodeFrame child in Children)
        {
            items.Add(new UiGridItem(child.Cell ?? new UiGridCell(1, 1), child.Fit, FitInOf(child)));
        }

        foreach (UiAxesCellFrame axes in Axes)
        {
            items.Add(new UiGridItem(axes.Cell, axes.Fit));
        }

        return items;
    }

    /// <summary>
    /// What a node asks for once its cell has a size, from the frame alone (open item 312, as
    /// <see cref="UiFit.FitIn"/> answers from the model): a wrapping component's own answer, a
    /// scrollable grid's fit size with the bars its cell gives it, a panel holding such a grid.
    /// </summary>
    public static Func<Size2D, Size2D>? FitInOf(IUiNodeFrame node) => node switch
    {
        UiGridFrame { Scrollable: true, DesignTime: false } grid => UiGridMath.ScrollingFitIn(
            grid.Rows, grid.Columns, grid.Padding, grid.RowSpacing, grid.ColumnSpacing, grid.Items(), grid.Fit, grid.TabBorder),
        UiPanelFrame panel => PanelFitIn(panel),
        _ => node.FitIn,
    };

    private static Func<Size2D, Size2D>? PanelFitIn(UiPanelFrame panel)
    {
        foreach (IUiNodeFrame inside in panel.Children)
        {
            if (inside is not UiGridFrame { Scrollable: true, DesignTime: false } grid)
            {
                continue;
            }

            Thickness inset = panel.GridInsets ?? panel.Insets;
            double across = inset.Left + inset.Right;
            double down = inset.Top + inset.Bottom;
            Func<Size2D, Size2D> inner = UiGridMath.ScrollingFitIn(
                grid.Rows, grid.Columns, grid.Padding, grid.RowSpacing, grid.ColumnSpacing, grid.Items(),
                new Size2D(panel.Fit.Width - across, panel.Fit.Height - down), grid.TabBorder);
            return cell =>
            {
                Size2D asked = inner(new Size2D(System.Math.Max(0, cell.Width - across), System.Math.Max(0, cell.Height - down)));
                return new Size2D(asked.Width + across, asked.Height + down);
            };
        }

        return null;
    }
}

/// <summary>
/// An immutable picture of a figure's components at one flush (app-building plan, section A): the
/// container tree with everything geometry and appearance depend on. The script thread takes it at a
/// flush point and hands it to the window, which lays it out and applies it; a window resize lays the
/// last one out again without asking the script.
/// </summary>
public sealed class UiFrame
{
    private UiFrame(FigureModel figure, long sequence, IReadOnlyList<IUiNodeFrame> roots)
    {
        Figure = figure;
        Sequence = sequence;
        Roots = roots;
        var controls = new List<UiControlFrame>();
        var components = new List<UiComponentFrame>();
        var tabGroups = new List<UiTabGroupFrame>();
        Flatten(roots, controls, components, tabGroups);
        Controls = controls;
        Components = components;
        TabGroups = tabGroups;
    }

    /// <summary>A frame with nothing in it.</summary>
    public static UiFrame Empty(FigureModel figure) => new(figure, 0, []);

    public FigureModel Figure { get; }

    /// <summary>Increases with every frame taken, process-wide; a later frame supersedes an earlier.</summary>
    public long Sequence { get; }

    /// <summary>The figure's own components, in creation order, which is also back-to-front.</summary>
    public IReadOnlyList<IUiNodeFrame> Roots { get; }

    /// <summary>Every control in the tree, depth first — the order they are painted in.</summary>
    public IReadOnlyList<UiControlFrame> Controls { get; }

    /// <summary>Every <c>uifigure</c> component in the tree, depth first (U5).</summary>
    public IReadOnlyList<UiComponentFrame> Components { get; }

    /// <summary>The dialogs laid over the figure — <c>uialert</c>, <c>uiconfirm</c>, <c>uiprogressdlg</c> — oldest first (U5).</summary>
    public IReadOnlyList<UiOverlayFrame> Overlays { get; private init; } = [];

    /// <summary>Every tab group in the tree, depth first (U8).</summary>
    public IReadOnlyList<UiTabGroupFrame> TabGroups { get; }

    /// <summary>The figure's menu bar: its top-level menus that show, left to right (U8).</summary>
    public IReadOnlyList<UiMenuFrame> Menus { get; private init; } = [];

    /// <summary>The figure's toolbars that show, top to bottom (U8).</summary>
    public IReadOnlyList<UiToolbarFrame> Toolbars { get; private init; } = [];

    /// <summary>The context menus a script has asked to open (<c>open(cm, x, y)</c>; U9), with how often and where.</summary>
    public IReadOnlyList<UiMenuOpenFrame> MenuOpens { get; private init; } = [];

    /// <summary>Whether the figure scrolls its components (open item 47), and how far it is scrolled from the left and the top of them.</summary>
    public bool FigureScrollable { get; private init; }

    /// <inheritdoc cref="FigureScrollable" />
    public double FigureScrollX { get; private init; }

    /// <inheritdoc cref="FigureScrollable" />
    public double FigureScrollY { get; private init; }

    private static long _sequence;

    /// <summary>Copies the figure's components. Call on the thread that writes the model.</summary>
    public static UiFrame Take(FigureModel figure)
    {
        ArgumentNullException.ThrowIfNull(figure);
        using (UiGridLayoutModel.Remembering())
        {
            return new UiFrame(figure, Interlocked.Increment(ref _sequence), TakeNodes(figure.Components))
            {
                FigureScrollable = figure.IsUiFigure && figure.Scrollable,
                FigureScrollX = figure.ScrollX,
                FigureScrollY = figure.ScrollY,
                Overlays = [.. figure.Overlays.Select(static overlay => overlay.Snapshot())],
                Menus = TakeMenus(figure.Menus),
                MenuOpens =
                [
                    .. figure.ContextMenus.Where(static menu => menu.OpenRequests > 0).Select(static menu =>
                        new UiMenuOpenFrame(menu, menu.OpenRequests, menu.OpenAt.X, menu.OpenAt.Y, TakeMenus(menu.Items))),
                ],
                Toolbars =
                [
                    .. figure.Toolbars.Where(static bar => bar.Visible).Select(static bar => new UiToolbarFrame(
                        bar,
                        bar.BackgroundColor,
                        bar.Tag ?? string.Empty,
                        [
                            .. bar.Tools.Where(static tool => tool.Visible).Select(static tool => new UiToolFrame(
                                tool, tool.IsToggle, tool.State, tool.Enable, tool.Separator, tool.Tooltip.Joined,
                                tool.Picture, tool.Tag ?? string.Empty, tool.UserWriteSeq)),
                        ])),
                ],
            };
        }
    }

    /// <summary>The entries of a menu that show, each with the entries under it.</summary>
    public static IReadOnlyList<UiMenuFrame> TakeMenus(IReadOnlyList<MenuItemModel> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var taken = new List<UiMenuFrame>(items.Count);
        foreach (MenuItemModel item in items)
        {
            if (item.Visible)
            {
                taken.Add(new UiMenuFrame(
                    item, item.Text, item.Checked, item.Enable, item.Separator, item.Accelerator, item.Tooltip,
                    item.ForegroundColor, item.Tag ?? string.Empty, TakeMenus(item.Items)));
            }
        }

        return taken;
    }

    private static List<IUiNodeFrame> TakeNodes(IReadOnlyList<UiObject> components)
    {
        var nodes = new List<IUiNodeFrame>(components.Count);
        foreach (UiObject component in components)
        {
            bool inGrid = component.Parent is UiGridLayoutModel;
            UiGridCell? cell = inGrid ? component.GridCell ?? new UiGridCell(1, 1) : null;
            Size2D fit = inGrid ? UiFit.Of(component) : default;
            switch (component)
            {
                case UiComponentModel leaf:
                    nodes.Add(leaf.Snapshot() with { Cell = cell, Fit = fit, FitIn = inGrid ? UiFit.WrapFitIn(leaf) : null });
                    break;

                case UiGridLayoutModel grid:
                    grid.PinAxes();
                    nodes.Add(new UiGridFrame(
                        grid,
                        grid.Visible,
                        grid.Rows,
                        grid.Columns,
                        grid.Padding,
                        grid.RowSpacing,
                        grid.ColumnSpacing,
                        grid.BackgroundColor,
                        grid.Scrollable,
                        TakeNodes(grid.Components),
                        [.. grid.ContainedAxes().Select(static axes =>
                            new UiAxesCellFrame(axes, axes.GridCell ?? new UiGridCell(1, 1), UiFit.Of(axes)))],
                        cell,
                        fit,
                        grid.ScrollX,
                        grid.ScrollY,
                        grid.Figure?.IsDesignTime == true)
                    {
                        TabBorder = grid.TabBorder(),
                    });
                    break;

                case UiControlModel control:
                    nodes.Add(new UiControlFrame(
                        control,
                        control.Style,
                        control.Position,
                        control.Visible,
                        control.Enable,
                        control.Text,
                        control.HorizontalAlignment,
                        control.BackgroundColor,
                        control.ForegroundColor,
                        control.FontName,
                        control.FontSizeInPixels(control.PixelPosition().Height),
                        control.FontWeight is "bold" or "demi",
                        control.FontAngle is "italic" or "oblique",
                        control.Tooltip.Joined,
                        control.UserWriteSeq,
                        control.Units,
                        control.Value,
                        control.Min,
                        control.Max,
                        control.SliderStepSmall,
                        control.SliderStepLarge,
                        control.ListboxTop,
                        control.Image,
                        control.GroupManaged && control.Parent is UiButtonGroupModel,
                        control.FocusRequests,
                        control.Tag ?? string.Empty));
                    break;

                case UiTabGroupModel tabs:
                {
                    List<UiTabModel> pages = [.. tabs.Tabs];
                    UiTabModel? showing = tabs.SelectedTab;
                    var pageFrames = new List<IUiNodeFrame>(pages.Count);
                    foreach (UiTabModel page in pages)
                    {
                        UiColor fill = page.BackgroundColor ?? UiPanelModel.DefaultBackground;
                        pageFrames.Add(new UiPanelFrame(
                            page, new Rect2D(1, 1, 0, 0), UiUnits.Pixels, ReferenceEquals(page, showing), page.Enable,
                            string.Empty, UiTitlePosition.LeftTop, UiBorderType.None, 0, fill, null, null, null, fill,
                            "Helvetica", 12, false, false, new Thickness(0), TakeNodes(page.Components))
                        {
                            FillsParent = true,
                            Clear = page.BackgroundColor is null,
                            Scrollable = page.Scrollable,
                            ScrollX = page.ScrollX,
                            ScrollY = page.ScrollY,
                        });
                    }

                    nodes.Add(new UiTabGroupFrame(
                        tabs,
                        tabs.Position,
                        tabs.Units,
                        tabs.Visible,
                        tabs.TabLocation,
                        showing is null ? -1 : pages.IndexOf(showing),
                        [.. pages.Select(static page => new UiTabHeading(
                            page, page.Title, page.ForegroundColor, page.Tooltip.Joined, page.Tag ?? string.Empty))],
                        tabs.Insets(),
                        pageFrames,
                        tabs.Tooltip.Joined,
                        tabs.Tag ?? string.Empty,
                        cell,
                        fit));
                    break;
                }

                case UiPanelModel panel:
                    nodes.Add(new UiPanelFrame(
                        panel,
                        panel.Position,
                        panel.Units,
                        panel.Visible,
                        panel.Enable,
                        panel.HasTitle ? panel.Title.Lines[0] : string.Empty,
                        panel.TitlePosition,
                        panel.BorderType,
                        panel.BorderWidth,
                        panel.BackgroundColor,
                        panel.ForegroundColor,
                        panel.BorderColor,
                        panel.HighlightColor,
                        panel.ShadowColor,
                        panel.FontName,
                        panel.FontSizeInPixels(),
                        panel.FontWeight is "bold" or "demi",
                        panel.FontAngle is "italic" or "oblique",
                        panel.Insets(),
                        TakeNodes(panel.Components),
                        panel is UiProgressIndicatorModel bar ? (bar.Indeterminate ? 1 : bar.Value) : null,
                        (panel as UiProgressIndicatorModel)?.ProgressColor,
                        cell,
                        fit,
                        panel.GridInsets())
                    {
                        Scrollable = panel.Scrollable,
                        ScrollX = panel.ScrollX,
                        ScrollY = panel.ScrollY,
                    });
                    break;
            }
        }

        return nodes;
    }

    private static void Flatten(
        IReadOnlyList<IUiNodeFrame> nodes, List<UiControlFrame> into, List<UiComponentFrame> components, List<UiTabGroupFrame> tabGroups)
    {
        foreach (IUiNodeFrame node in nodes)
        {
            switch (node)
            {
                case UiControlFrame control:
                    into.Add(control);
                    break;
                case UiComponentFrame component:
                    components.Add(component);
                    break;
                case UiPanelFrame panel:
                    Flatten(panel.Children, into, components, tabGroups);
                    break;
                case UiGridFrame grid:
                    Flatten(grid.Children, into, components, tabGroups);
                    break;
                case UiTabGroupFrame tabs:
                    tabGroups.Add(tabs);
                    Flatten(tabs.Children, into, components, tabGroups);
                    break;
            }
        }
    }
}

/// <summary>A context menu a script asked to show (U9): how many times so far, the point in the figure, and its entries then.</summary>
public sealed record UiMenuOpenFrame(ContextMenuModel Source, int Requests, double X, double Y, IReadOnlyList<UiMenuFrame> Items);
