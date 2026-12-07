using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Core.Primitives;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Containers, units and the screen (app-building plan, U2): the <c>uipanel</c>'s property surface,
/// <c>Units</c> on figures, axes and components, the root's real screen values, and the pieces of the
/// tree every handle verb shares. Words, coercions and refusals are R2025b's, measured headless in
/// <c>tools/matlab-checklist/ui-probes/u2</c>.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    private static readonly string[] BorderTypeWords = ["none", "line", "etchedin", "etchedout", "beveledin", "beveledout"];
    private static readonly string[] BorderTypeShown = ["none", "line"];
    private static readonly string[] TitlePositionWords =
        ["lefttop", "centertop", "righttop", "leftbottom", "centerbottom", "rightbottom"];

    private static readonly string[] HandleVisibilityWords = ["on", "callback", "off"];

    private static UiPanelModel Panel(JgsHandleEntry entry) => (UiPanelModel)entry.Target;

    /// <summary>The primary screen's size in pixels: what a figure's normalized units are fractions of.</summary>
    internal static Size2D ScreenExtent()
    {
        Rect2D primary = UiScreen.Primary;
        return new Size2D(primary.Width, primary.Height);
    }

    /// <summary>
    /// A warning from a property write, for <c>lastwarn</c> and the command window. A write made
    /// where no script is running (a test poking the table) has nowhere to say it, and says nothing.
    /// </summary>
    private static void PropertyWarning(string identifier, string text)
    {
        if (JgsCallbackDispatcher.Current?.Interpreter?.Host is { } host)
        {
            JgsBuiltins.Warn(host, identifier, text);
        }
    }

    // --- the tree ------------------------------------------------------------------------------

    /// <summary>
    /// The children a script sees: <see cref="ChildrenOf"/> less the ones whose handles are hidden,
    /// in the same back-to-front order.
    /// </summary>
    internal static IReadOnlyList<GraphObject> VisibleChildrenOf(GraphObject target)
    {
        // Under yyaxis an axes' Children are the active side's plots, as R2025b's are; findobj still
        // sees both sides (open item 106).
        int side = target is AxesModel { YAxes.Count: > 1 } twoSided ? twoSided.ActiveYAxisIndex : -1;
        var shown = new List<GraphObject>();
        foreach (GraphObject child in ChildrenOf(target))
        {
            if (side >= 0 && child is PlotObject plot && plot.YAxisIndex != side)
            {
                continue;
            }

            // A figure's default menu entry or tool no search has reached yet is hidden all the same
            // (open item 326, ADR 0372).
            if (JgsHandleRegistry.TryGetEntry(child, out JgsHandleEntry? entry) ? entry.HandleVisible : !(JgsFigureChrome.IsChrome(child) || child is JgsAnnotationPane))
            {
                shown.Add(child);
            }
        }

        return shown;
    }

    /// <summary>What MATLAB's <c>Parent</c> answers: an axes placed in a panel belongs to the panel.</summary>
    internal static GraphObject? ParentOf(GraphObject target) => target switch
    {
        // A tile of a panel's or a tab's layout is the layout's, the layout the container's, and a
        // layout's text the layout's (open item 348, ADR 0382).
        AxesModel { Container: not null } panelTile when JgsRunningDialect.ThreadIsMatlab && ContainerLayoutHolding348(panelTile) is { } panelLayout => panelLayout,
        TiledLayoutModel inContainer when ContainerOfLayout348(inContainer) is { } holder => holder,
        JgsLayoutText layoutText => layoutText.Layout,
        AxesModel { Container: { } container } => container,
        AxesModel tile when LayoutHolding(tile) is { } layout => layout, // a tile's is its layout (open item 343, ADR 0376)
        JgsGraphicsGroup group => (GraphObject?)group.Outer ?? group.Home, // the group or axes it was made in (items 89, 166)
        JgsAnnotationPane pane => pane.Owner,

        // A figure's default menus and toolbar stand in no list of its own (open item 326, ADR 0372).
        MenuItemModel or UiToolbarModel when JgsFigureChrome.OwnerOf(target) is { } chromeOwner => chromeOwner,

        // A legend and the colour bars are the children of their axes' figure or panel in a
        // MATLAB-dialect script, as R2025b's are (open item 297, probe p297b).
        LegendModel or ColorbarModel or BubbleLegendModel when JgsRunningDialect.ThreadIsMatlab && target.Parent is AxesModel owner
            => ParentOf(owner),

        // A figure's annotations sit in its hidden pane in a MATLAB-dialect script (open item 143).
        AnnotationObject { Parent: FigureModel figure } when JgsRunningDialect.ThreadIsMatlab => JgsAnnotationPane.For(figure),
        PlotObject or AnnotationObject or LightModel when GroupOwning(target) is { } group => group, // open item 166
        _ => target.Parent,
    };

    /// <summary>
    /// <c>set(h, 'Children', order)</c>: a permutation of the children, front first. Components and
    /// axes are two stacks — a component is always above an axes — so each is reordered among its own
    /// kind; an order that puts an axes above a component changes nothing and warns, as R2025b's does.
    /// </summary>
    private static void SetChildren(JgsHandleEntry entry, JgsValue value, int line, int col)
    {
        IReadOnlyList<GraphObject> current = ChildrenOf(entry.Target);
        var wanted = new List<GraphObject>();
        int count = value.Type == JgsType.Array ? value.ArrayLength : 1;
        for (int i = 0; i < count; i++)
        {
            JgsValue element = value.Type == JgsType.Array ? value.ElementAt(i) : value;
            if (!JgsHandleRegistry.TryGet(element, out JgsHandleEntry? child))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:hg:BadChildren",
                    "Children must be either be a valid double array or an object array.");
            }

            wanted.Add(child.Target);
        }

        // Hidden children are not in what a script read, so they are not expected in what it writes.
        var shown = new HashSet<GraphObject>(VisibleChildrenOf(entry.Target), ReferenceEqualityComparer.Instance);
        if (wanted.Count != shown.Count || wanted.Distinct(ReferenceEqualityComparer.Instance).Count() != wanted.Count
            || !wanted.All(shown.Contains))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:hg:BadChildrenPermutation",
                "Children may only be set to a permutation of itself.");
        }

        // A tree's and a node's children stand in the order given, first first (U9).
        if (entry.Target is UiTreeModel treeHolder)
        {
            Restack(treeHolder.Nodes, [.. wanted.OfType<UiTreeNodeModel>()]);
            return;
        }

        if (entry.Target is UiTreeNodeModel nodeHolder)
        {
            Restack(nodeHolder.Nodes, [.. wanted.OfType<UiTreeNodeModel>()]);
            return;
        }

        if (entry.Target is not IUiContainer holder)
        {
            throw new JgsRuntimeException(line, col,
                $"The order of a {entry.TypeName}'s children cannot be set in this build.");
        }

        bool seenAxes = false;
        foreach (GraphObject child in wanted)
        {
            seenAxes |= child is AxesModel;
            if (seenAxes && child is UiObject)
            {
                PropertyWarning("MATLAB:hg:default_child_strategy:IllegalPermutation", "Illegal permutation. No effect on view");
                return;
            }
        }

        // Front first in the script's list; back first in the model's. A tab group's are the
        // other way about: its tabs are listed, and held, in the order their headings stand.
        var components = entry.Target is UiTabGroupModel
            ? wanted.OfType<UiObject>().ToList()
            : wanted.OfType<UiObject>().Reverse().ToList();
        var axes = wanted.OfType<AxesModel>().Reverse().ToList();
        using (GraphObjectLifecycle.SuppressNotifications())
        {
            Restack(holder.Components, components);
            if (AxesHolder(entry.Target) is { } figure)
            {
                Restack(figure.Axes, axes);
            }
        }
    }

    /// <summary>Puts the named items of a collection in the given order, in the slots they hold.</summary>
    internal static void Restack<T>(GraphObjectCollection<T> collection, IReadOnlyList<T> ordered)
        where T : GraphObject
    {
        var slots = new List<int>();
        for (int i = 0; i < collection.Count; i++)
        {
            if (ordered.Contains(collection[i]))
            {
                slots.Add(i);
            }
        }

        // Moves rather than removals, so nothing is announced as deleted and no parent link drops.
        for (int k = 0; k < slots.Count; k++)
        {
            int from = collection.IndexOf(ordered[k]);
            if (from != slots[k])
            {
                collection.Move(from, slots[k]);
            }
        }

        if (slots.Count > 0)
        {
            collection[slots[0]].Invalidate(InvalidationKind.Ui);
        }
    }

    /// <summary>The figure whose axes list holds the axes of a figure or a container.</summary>
    internal static FigureModel? AxesHolder(GraphObject target) => target switch
    {
        FigureModel figure => figure,
        UiObject component => component.Figure,
        _ => null,
    };

    /// <summary>
    /// Moves a component or an axes into a figure or a container — a move, never a deletion. The
    /// newcomer goes to the front of its kind, as R2025b's does, and keeps its Position numbers.
    /// </summary>
    private static bool TryReparentIntoContainer(JgsHandleEntry entry, JgsHandleEntry owner, int line, int col)
    {
        if (entry.Target is not (UiObject or AxesModel))
        {
            return false;
        }

        string moving = JgsGraphicsCallbackValues.ClassWord(entry.Target);

        // A custom component takes nothing in once its setup is over (U10, probe u10_more).
        if (owner.Target is UiComponentContainerModel { InSetup: false } closed)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ui:componentcontainer:invalidParent", $"{closed.ClassName} cannot be a parent of {moving}.");
        }

        // A tab goes in a tab group, and a tab group takes nothing else (U8).
        bool tabInGroup = entry.Target is UiTabModel && owner.Target is UiTabGroupModel;
        bool misplaced = (entry.Target is UiTabModel) != (owner.Target is UiTabGroupModel);
        if (owner.Target is not IUiContainer holder || (misplaced && !tabInGroup))
        {
            if (entry.Target is AxesModel)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:handle_graphics:exceptions:HandleGraphicsException",
                    $"{(entry.Target is AxesModel { IsUiAxes: true } ? "UIAxes" : moving)} cannot be a child of {JgsGraphicsCallbackValues.ClassWord(owner.Target)}.");
            }

            if (JgsBuiltins.HoldsNothing(owner.Target))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:gbtobjects:Component",
                    $"{JgsGraphicsCallbackValues.ClassWord(owner.Target)} cannot be a parent.");
            }

            throw entry.Target switch
            {
                UiTabModel => new JgsRuntimeException(line, col, "MATLAB:uitab:InvalidParent", "Parent must be a TabGroup"),
                UiTabGroupModel => new JgsRuntimeException(line, col, "MATLAB:uitabgroup:InvalidParent", "Parent must be a figure, uipanel or a uitab"),
                UiTableModel => new JgsRuntimeException(line, col, "MATLAB:uitable:ParentMustBeFigureOrUIContainer", "Parent must be a Figure or any UIContainer"),
                UiControlModel => new JgsRuntimeException(line, col, "MATLAB:uicontrol:InvalidParent", "Parent must be a Figure or UITab or any UIContainer"),
                UiComponentModel or UiGridLayoutModel => new JgsRuntimeException(line, col, $"MATLAB:ui:{moving}:invalidParent",
                    "'Parent' must be a parent component, such as a uifigure object."),
                _ => new JgsRuntimeException(line, col, "MATLAB:uicontainer:InvalidParentFigure", "Parent must be a Figure or any UIContainer"),
            };
        }

        // A radio or toggle button lives in a button group and nowhere else (U5).
        if (entry.Target is UiRadioButtonModel or UiToggleButtonModel && holder is not UiButtonGroupModel)
        {
            throw new JgsRuntimeException(line, col, $"MATLAB:ui:{moving}:invalidClassForParent",
                "'Parent' value must be specified as a ButtonGroup object.");
        }

        if (entry.Target is UiContainerModel container && owner.Target is UiObject into && container.Holds(into))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:container:InvalidParentToChild",
                "You are trying to set the parent property to a descendant child object.");
        }

        FigureModel? newFigure = AxesHolder(owner.Target);
        using (GraphObjectLifecycle.SuppressNotifications())
        {
            switch (entry.Target)
            {
                case UiObject component:
                {
                    FigureModel? oldFigure = component.Figure;
                    List<AxesModel> held = component is UiContainerModel moved && oldFigure is not null
                        ? [.. oldFigure.Axes.Where(moved.Holds)]
                        : [];
                    // A button leaving a group it was selected in is deselected, and one arriving
                    // in a group is taken up by it (U3).
                    if (component is UiControlModel leaving && component.Parent is UiButtonGroupModel from)
                    {
                        from.Leaving(leaving);
                    }

                    // A tab that was showing hands the page to its neighbour (U8).
                    if (component is UiTabModel page && component.Parent is UiTabGroupModel pages)
                    {
                        pages.Leaving(page);
                    }

                    component.Container?.Components.Remove(component);
                    holder.Components.Add(component);
                    if (component is UiControlModel arriving && holder is UiButtonGroupModel into2)
                    {
                        into2.Added(arriving);
                    }

                    // A radio or toggle button arriving in a group joins it; anything arriving in
                    // a grid takes its next cell, and anything leaving one lets go of its cell (U5).
                    if (component is UiCaptionModel selectable and (UiRadioButtonModel or UiToggleButtonModel) && holder is UiButtonGroupModel joined)
                    {
                        JgsBuiltins.JoinGroup(joined, selectable);
                    }

                    GridMembershipChanged(component);

                    // The axes placed in a panel live in its figure's list, so they follow it to another.
                    if (newFigure is not null && !ReferenceEquals(oldFigure, newFigure))
                    {
                        foreach (AxesModel axes in held)
                        {
                            UiContainerModel? keep = axes.Container;
                            oldFigure!.Axes.Remove(axes);
                            newFigure.Axes.Add(axes);
                            axes.Container = keep;
                        }
                    }

                    break;
                }

                case AxesModel axes when newFigure is not null:
                    (axes.Parent as FigureModel)?.Axes.Remove(axes);
                    newFigure.Axes.Add(axes);
                    axes.Container = owner.Target as UiContainerModel;
                    GridMembershipChanged(axes);
                    break;
            }
        }

        if (newFigure is not null)
        {
            JG.TouchFigure(newFigure);
        }

        return true;
    }

    // --- units ---------------------------------------------------------------------------------

    private static UiUnits UnitsWord(JgsHandleEntry entry, JgsValue value, int line, int col) =>
        (UiUnits)Word(entry, "Units", value, UnitWords, UnitWords, line, col);

    private static JgsValue UnitsValue(UiUnits units) => JgsValue.Str(UnitWords[(int)units]);

    /// <summary>A figure's rectangle on the screen, as MATLAB's pixel rectangle.</summary>
    internal static Rect2D FigurePixels(FigureModel figure)
    {
        Point2D corner = FigureCorner(figure);
        return new(corner.X, corner.Y, figure.Size.Width, figure.Size.Height);
    }

    /// <summary>
    /// Where a figure's corner stands on the screen. A figure something has placed is where it was
    /// placed. One nothing has placed is where its window put it, once a window is up (the window's
    /// corner, the convention a placed one keeps). Before that, and with no window at all, it is
    /// where R2025b puts a new figure: across the middle of the primary screen with its top 202
    /// pixels below the screen's — measured [680 578 560 420] on 1920 by 1200, the figure at
    /// [363 278 1194 719] on the same screen, and [680 458 560 420] on 1920 by 1080. It was the
    /// origin until now, which no figure on a screen ever answers.
    /// </summary>
    internal static Point2D FigureCorner(FigureModel figure)
    {
        if (figure.PositionSpecified)
        {
            return figure.Position;
        }

        if (ScriptGraphicsCallbacks.WindowBoundsProvider?.Invoke(figure) is { } window)
        {
            return new Point2D(window.X, window.Y);
        }

        Rect2D screen = UiScreen.Primary;
        return new Point2D(
            screen.X - 1 + System.Math.Floor((screen.Width - figure.Size.Width) / 2),
            screen.Y - 1 + screen.Height - figure.Size.Height - 202);
    }

    /// <summary>Places a figure by MATLAB's pixel rectangle. A window is never less than a pixel.</summary>
    internal static void SetFigurePixels(FigureModel figure, Rect2D pixels)
    {
        // As one request, which a window acts on whatever it had: by the time it does, Size may
        // hold the viewport the window still had, and the corner may not have moved at all.
        figure.RequestPlacement(
            new Point2D(pixels.X, pixels.Y),
            new Size2D(System.Math.Max(1, pixels.Width), System.Math.Max(1, pixels.Height)));
    }

    /// <summary>
    /// Notes the size a figure or a container has now, as the size its next resize is measured
    /// from — what <c>AutoResizeChildren</c> scales by and what decides whether a
    /// <c>SizeChangedFcn</c> is due.
    /// </summary>
    internal static void RememberSize(GraphObject target)
    {
        Size2D size = target switch
        {
            FigureModel figure => figure.Size,
            UiObject component => new Size2D(component.PixelPosition().Width, component.PixelPosition().Height),
            _ => default,
        };
        JgsHandleRegistry.EntryFor(target).LastSize = (size.Width, size.Height);
    }

    private static void AddFigureUnits(IDictionary<string, GraphicsProperty> table)
    {
        foreach (string name in new[] { "Position", "InnerPosition", "OuterPosition" })
        {
            string captured = name;
            Put(table, captured,
                entry =>
                {
                    FigureModel figure = Figure(entry);

                    // The window's bounds with its title bar and border, when a window is there to
                    // ask. Headless there is no chrome, and R2025b answers the drawable area too.
                    Rect2D pixels = captured == "OuterPosition"
                        && ScriptGraphicsCallbacks.WindowBoundsProvider?.Invoke(figure) is { } outer
                            ? outer
                            : FigurePixels(figure);
                    return RectRow(UiUnitConverter.FromPixels(pixels, figure.Units, ScreenExtent()));
                },
                (entry, value, line, col) =>
                {
                    FigureModel figure = Figure(entry);
                    Rect2D box = ComponentPosition(entry, captured, value, line, col);
                    SetFigurePixels(figure, UiUnitConverter.ToPixels(box, figure.Units, ScreenExtent()));
                });
        }

        Put(table, "Units",
            entry => UnitsValue(Figure(entry).Units),
            (entry, value, line, col) => Figure(entry).Units = UnitsWord(entry, value, line, col));

        Put(table, "AutoResizeChildren",
            entry => OnOff(Figure(entry).AutoResizeChildren),
            (entry, value, line, col) =>
            {
                bool on = ComponentOnOff(entry, "AutoResizeChildren", value, line, col);
                Figure(entry).AutoResizeChildren = on;
                WarnIfResizeCallbackIsSilenced(entry, on);
            });

        Put(table, "Scrollable",
            entry => OnOff(Figure(entry).Scrollable),
            (entry, value, line, col) => Figure(entry).Scrollable = ComponentOnOff(entry, "Scrollable", value, line, col));
        AddScrollableViewportLocation(table); // open item 47

        Put(table, "IntegerHandle",
            entry => OnOff(Figure(entry).IntegerHandle),
            (entry, value, line, col) =>
            {
                FigureModel figure = Figure(entry);
                bool on = ComponentOnOff(entry, "IntegerHandle", value, line, col);
                if (on == figure.IntegerHandle)
                {
                    return;
                }

                if (on && JG.IsHiddenNumber(JG.GetFigureNumber(figure)))
                {
                    throw new JgsRuntimeException(line, col,
                        "A uifigure cannot be given a figure number in this build, so its IntegerHandle stays 'off'.");
                }

                figure.IntegerHandle = on;
                if (on)
                {
                    JgsHandleRegistry.ForgetMinted(figure);
                }
            });

        Put(table, "Number", entry =>
        {
            FigureModel figure = Figure(entry);
            return figure.IntegerHandle
                ? JgsValue.Number(JG.GetFigureNumber(figure))
                : JgsMatrix.FromColumnMajor([], 0, 0);
        });

        foreach (string name in new[] { "SizeChangedFcn", "ResizeFcn" })
        {
            AddResizeSlot(table, name);
        }
    }

    /// <summary>
    /// <c>SizeChangedFcn</c> (and its older name) on a figure or a container: the usual slot, with
    /// R2025b's warning when <c>AutoResizeChildren</c> is on, which silences it.
    /// </summary>
    private static void AddResizeSlot(IDictionary<string, GraphicsProperty> table, string name)
    {
        AddCallbackSlot(table, name, static entry => entry.SizeChangedFcn, static (entry, value) => entry.SizeChangedFcn = value);
        GraphicsProperty slot = table[name];
        Put(table, name, slot.Read, (entry, value, line, col) =>
        {
            slot.Write!(entry, value, line, col);
            WarnIfResizeCallbackIsSilenced(entry, entry.Target is IUiContainer { AutoResizeChildren: true });
        });
    }

    private static void WarnIfResizeCallbackIsSilenced(JgsHandleEntry entry, bool autoResize)
    {
        if (autoResize && entry.SizeChangedFcn is not null)
        {
            PropertyWarning("MATLAB:ui:containers:SizeChangedFcnDisabledWhenAutoResizeOn",
                "'SizeChangedFcn' callback will not execute while 'AutoResizeChildren' is set to 'on'.");
        }
    }

    // --- axes ----------------------------------------------------------------------------------

    /// <summary>
    /// An axes' plot box or cell as MATLAB's pixel rectangle in the area it is placed in. A rectangle
    /// pinned in absolute units is answered as pinned; the other one, and both while normalized, come
    /// from where the axes is drawn.
    /// </summary>
    internal static Rect2D AxesPixels(AxesModel axes, bool inner)
    {
        if (axes.PixelBounds is { } pinned && inner == (axes.InnerTarget is not null))
        {
            return pinned;
        }

        Size2D area = axes.ReferenceSize();
        Rect2D fraction;
        if (axes.PixelBounds is null)
        {
            fraction = inner ? InnerOf(axes) : OuterOf(axes);
        }
        else
        {
            AxesLayoutSnapshot layout = LayoutOf(axes);
            fraction = layout.Normalize(inner ? layout.PlotAreaPx : layout.OuterPx);
        }

        return new Rect2D(
            (fraction.X * area.Width) + 1,
            ((1 - fraction.Y - fraction.Height) * area.Height) + 1,
            fraction.Width * area.Width,
            fraction.Height * area.Height);
    }

    /// <summary>MATLAB's pixel rectangle as the downward-Y fractions the model keeps.</summary>
    private static Rect2D FractionOf(Rect2D pixels, Size2D area) => area.Width <= 0 || area.Height <= 0
        ? new Rect2D(0, 0, 1, 1)
        : new Rect2D(
            (pixels.X - 1) / area.Width,
            1 - (((pixels.Y - 1) + pixels.Height) / area.Height),
            pixels.Width / area.Width,
            pixels.Height / area.Height);

    private static JgsValue AxesRectValue(AxesModel axes, bool inner)
    {
        // An axes in a grid is where the grid put it (U5).
        (axes.Container as UiGridLayoutModel)?.PinAxes();
        if (axes.Units == UiUnits.Normalized)
        {
            return FlipRow(inner ? InnerOf(axes) : OuterOf(axes));
        }

        return RectRow(UiUnitConverter.FromPixels(AxesPixels(axes, inner), axes.Units, axes.ReferenceSize()));
    }

    private static void SetAxesRect(AxesModel axes, Rect2D value, bool inner)
    {
        Rect2D fraction;
        Rect2D? pinned = null;
        if (axes.Units == UiUnits.Normalized)
        {
            fraction = FlipRect(value);
        }
        else
        {
            Size2D area = axes.ReferenceSize();
            pinned = UiUnitConverter.ToPixels(value, axes.Units, area);
            fraction = FractionOf(pinned.Value, area);
        }

        if (inner)
        {
            axes.InnerTarget = fraction;
            axes.PositionConstraint = PositionConstraintType.InnerPosition;
        }
        else
        {
            axes.InnerTarget = null;
            axes.PositionConstraint = PositionConstraintType.OuterPosition;
            axes.NormalizedBounds = fraction;
        }

        axes.PixelBounds = pinned;
    }

    /// <summary>
    /// A script's <c>Units</c> write on an axes: it stays where it is. Leaving normalized pins the
    /// rectangle it is placed by in pixels, so a resize no longer moves it; coming back turns those
    /// pixels into fractions of the area as it is now.
    /// </summary>
    internal static void SetAxesUnits(AxesModel axes, UiUnits units)
    {
        if (units == axes.Units)
        {
            return;
        }

        Size2D area = axes.ReferenceSize();
        if (axes.Units == UiUnits.Normalized)
        {
            Rect2D fraction = axes.InnerTarget ?? axes.NormalizedBounds;
            axes.PixelBounds = new Rect2D(
                (fraction.X * area.Width) + 1,
                ((1 - fraction.Y - fraction.Height) * area.Height) + 1,
                fraction.Width * area.Width,
                fraction.Height * area.Height);
        }
        else if (units == UiUnits.Normalized && axes.PixelBounds is not null)
        {
            Rect2D fraction = axes.PlacementIn(area);
            if (axes.InnerTarget is not null)
            {
                axes.InnerTarget = fraction;
            }
            else
            {
                axes.NormalizedBounds = fraction;
            }

            axes.PixelBounds = null;
        }

        axes.Units = units;
    }

    // --- the root ------------------------------------------------------------------------------

    private static void AddRootBlock(IDictionary<string, GraphicsProperty> table)
    {
        // The real screens (U2), in the root's own Units: pixels count from 1 and every other unit
        // from 0, exactly as a component's position does.
        Put(table, "ScreenSize", entry =>
            RectRow(UiUnitConverter.FromPixels(UiScreen.Primary, ((JgsGraphicsRoot)entry.Target).Units, ScreenExtent())));
        Put(table, "MonitorPositions", entry =>
        {
            IReadOnlyList<Rect2D> monitors = UiScreen.Monitors;
            var data = new double[monitors.Count * 4];
            for (int i = 0; i < monitors.Count; i++)
            {
                Rect2D box = UiUnitConverter.FromPixels(monitors[i], ((JgsGraphicsRoot)entry.Target).Units, ScreenExtent());
                data[i] = box.X;
                data[monitors.Count + i] = box.Y;
                data[(2 * monitors.Count) + i] = box.Width;
                data[(3 * monitors.Count) + i] = box.Height;
            }

            return JgsMatrix.FromColumnMajor(data, monitors.Count, 4);
        });
        Put(table, "ScreenPixelsPerInch", static _ => JgsValue.Number(96));
        Put(table, "Units",
            entry => UnitsValue(((JgsGraphicsRoot)entry.Target).Units),
            (entry, value, line, col) => ((JgsGraphicsRoot)entry.Target).Units = UnitsWord(entry, value, line, col));
        Put(table, "ShowHiddenHandles",
            static _ => OnOff(JgsHandleRegistry.ShowHiddenHandles),
            (entry, value, line, col) =>
                JgsHandleRegistry.ShowHiddenHandles = ComponentOnOff(entry, "ShowHiddenHandles", value, line, col));

        // Empty when no figure is current: asking must not make one, as gcf would. A write makes a
        // figure current without raising or showing it (open item 360, ADR 0395).
        Put(table, "CurrentFigure", static _ =>
            JG.CurrentFigureNumberOrZero > 0 && JG.TryGetFigure(JG.CurrentFigureNumberOrZero, out FigureModel current)
                ? JgsHandleRegistry.For(current)
                : JgsMatrix.FromColumnMajor([], 0, 0),
            static (entry, value, line, col) => SetRootCurrentFigure360(value, line, col));
        Put(table, "Children", static _ => ChildrenList348(RootFigures(hidden: false))); // a column in the MATLAB dialect (open item 348, ADR 0382)

        // Four more R2025b lists (U12): what gcbo answers, read-only; the font a fixed-width text
        // default names; the pointer, in the root's Units, which a write moves; and a colour depth
        // that is only stored, as it is there.
        Put(table, "CallbackObject", static _ =>
            JgsGraphicsCallbackState.CallbackObject is { } running
                ? JgsComponentContainers.ValueFor(running)
                : JgsMatrix.FromColumnMajor([], 0, 0));
        Put(table, "FixedWidthFontName",
            static _ => JgsValue.Str(JgsGraphicsRoot.Instance.FixedWidthFontName),
            static (entry, value, line, col) =>
                JgsGraphicsRoot.Instance.FixedWidthFontName = JgsBuiltins.IsTextScalar(value)
                    ? JgsBuiltins.TextOf(value)
                    : throw ComponentError(entry, "FixedWidthFontName", "MATLAB:class:RequireString",
                        "Value must be a character vector or a string scalar.", line, col));
        Put(table, "PointerLocation",
            static entry =>
            {
                Point2D at = UiScreen.Pointer;
                Rect2D box = UiUnitConverter.FromPixels(
                    new Rect2D(at.X, at.Y, 0, 0), ((JgsGraphicsRoot)entry.Target).Units, ScreenExtent());
                return Row(box.X, box.Y);
            },
            static (entry, value, line, col) =>
            {
                if (value.Type is not (JgsType.Array or JgsType.Number) || value.Rows != 1 || value.Cols != 2)
                {
                    throw ComponentError(entry, "PointerLocation", "MATLAB:datatypes:Point2dDataType:ArrayShape",
                        "Input must be 1x2", line, col);
                }

                Rect2D box = UiUnitConverter.ToPixels(
                    new Rect2D(value.ElementAt(0).AsNumber, value.ElementAt(1).AsNumber, 0, 0),
                    ((JgsGraphicsRoot)entry.Target).Units, ScreenExtent());
                UiScreen.MovePointer(new Point2D(box.X, box.Y));
            });
        Put(table, "ScreenDepth",
            static _ => JgsValue.Number(JgsGraphicsRoot.Instance.ScreenDepth),
            static (entry, value, line, col) =>
                JgsGraphicsRoot.Instance.ScreenDepth = value.Type == JgsType.Number && double.IsFinite(value.AsNumber)
                    ? value.AsNumber
                    : throw ComponentError(entry, "ScreenDepth", "MATLAB:datatypes:InvalidDataType",
                        "Value must be a finite numeric scalar.", line, col));
    }

    /// <summary>The figures the root lists: every one, or only those whose handles show.</summary>
    internal static IReadOnlyList<GraphObject> RootFigures(bool hidden)
    {
        var figures = new List<GraphObject>();
        foreach (int number in JG.FigureNumbers)
        {
            if (JG.TryGetFigure(number, out FigureModel figure)
                && (hidden || !JgsHandleRegistry.TryGetEntry(figure, out JgsHandleEntry? entry) || entry.HandleVisible))
            {
                figures.Add(figure);
            }
        }

        return figures;
    }

    // --- uipanel -------------------------------------------------------------------------------

    private static void AddUiPanelBlock(IDictionary<string, GraphicsProperty> table)
    {
        // A panel has no TooltipString (the older spelling is a uicontrol's alone).
        table.Remove("TooltipString");

        Put(table, "Title",
            entry => TextValue(Panel(entry).Title),
            (entry, value, line, col) => Panel(entry).Title = ComponentText(entry, "Title", value, line, col));

        Put(table, "TitlePosition",
            entry => JgsValue.Str(TitlePositionWords[(int)Panel(entry).TitlePosition]),
            (entry, value, line, col) => Panel(entry).TitlePosition =
                (UiTitlePosition)Word(entry, "TitlePosition", value, TitlePositionWords, TitlePositionWords, line, col));

        Put(table, "BorderType",
            entry => JgsValue.Str(BorderTypeWords[(int)Panel(entry).BorderType]),
            (entry, value, line, col) =>
            {
                int word = Word(entry, "BorderType", value, BorderTypeWords, BorderTypeShown, line, col);
                Panel(entry).BorderType = (UiBorderType)word;
                if (word > 1)
                {
                    PropertyWarning("MATLAB:Uipanel:UnsupportedBorderType",
                        $"BorderType will not accept {BorderTypeWords[word]} in a future release. Use \"line\" or \"none\" instead.");
                }
            });

        Put(table, "BorderWidth",
            entry => JgsValue.Number(Panel(entry).BorderWidth),
            (entry, value, line, col) =>
            {
                double width = NumericScalar(entry, "BorderWidth", value, line, col);
                Panel(entry).BorderWidth = width < 0
                    ? throw new JgsRuntimeException(line, col, "MATLAB:hg:uipanel", "Border width cannot have negative values.")
                    : width;
            });

        Put(table, "BackgroundColor",
            entry => UiColorValue(Panel(entry).BackgroundColor),
            (entry, value, line, col) => Panel(entry).BackgroundColor =
                ComponentColor(entry, "BackgroundColor", value, line, col)
                ?? throw new JgsRuntimeException(line, col, "MATLAB:hg:ColorSpec_None",
                    $"Cannot set {JgsGraphicsCallbackValues.ClassWord(entry.Target)} BackgroundColor to 'none'."));
        Put(table, "ForegroundColor",
            entry => UiColorValue(Panel(entry).ForegroundColor),
            (entry, value, line, col) => Panel(entry).ForegroundColor = ComponentColor(entry, "ForegroundColor", value, line, col));
        Put(table, "BorderColor",
            entry => UiColorValue(Panel(entry).BorderColor),
            (entry, value, line, col) => Panel(entry).BorderColor = ComponentColor(entry, "BorderColor", value, line, col));
        Put(table, "HighlightColor",
            entry => UiColorValue(Panel(entry).HighlightColor),
            (entry, value, line, col) => Panel(entry).HighlightColor = ComponentColor(entry, "HighlightColor", value, line, col));
        Put(table, "ShadowColor",
            entry => UiColorValue(Panel(entry).ShadowColor),
            (entry, value, line, col) =>
            {
                if (ComponentColor(entry, "ShadowColor", value, line, col) is { } shade)
                {
                    Panel(entry).ShadowColor = shade;
                }

                PropertyWarning("MATLAB:Uipanel:UnsupportedProperty",
                    "ShadowColor will be removed in a future release. Use BorderColor instead.");
            });

        Put(table, "FontName",
            entry => JgsValue.Str(Panel(entry).FontName),
            (entry, value, line, col) => Panel(entry).FontName = FontNameOf(entry, value, line, col));
        Put(table, "FontSize",
            entry => JgsValue.Number(Panel(entry).FontSize),
            (entry, value, line, col) => Panel(entry).FontSize = FontSizeOf(entry, value, line, col));
        Put(table, "FontUnits",
            entry => JgsValue.Str(FontUnitWords[(int)Panel(entry).FontUnits]),
            (entry, value, line, col) =>
            {
                // A change of units keeps the size the title is drawn at: FontSize is re-expressed.
                UiPanelModel panel = Panel(entry);
                var units = (UiFontUnits)Word(entry, "FontUnits", value, FontUnitWords, FontUnitWords, line, col);
                double pixels = panel.FontSizeInPixels();
                panel.FontUnits = units;
                double one = panel.FontSizeInPixels() / panel.FontSize;
                panel.FontSize = one > 0 && double.IsFinite(one) ? pixels / one : panel.FontSize;
            });
        Put(table, "FontWeight",
            entry => JgsValue.Str(Panel(entry).FontWeight),
            (entry, value, line, col) => Panel(entry).FontWeight =
                FontWeightWords[Word(entry, "FontWeight", value, FontWeightWords, FontWeightShown, line, col)]);
        Put(table, "FontAngle",
            entry => JgsValue.Str(Panel(entry).FontAngle),
            (entry, value, line, col) => Panel(entry).FontAngle =
                FontAngleWords[Word(entry, "FontAngle", value, FontAngleWords, FontAngleShown, line, col)]);

        // A container is on or off; 'inactive' is a control's word.
        Put(table, "Enable",
            entry => OnOff(Panel(entry).Enable != UiEnable.Off),
            (entry, value, line, col) => Panel(entry).Enable =
                ComponentOnOff(entry, "Enable", value, line, col) ? UiEnable.On : UiEnable.Off);

        Put(table, "Scrollable",
            entry => OnOff(Panel(entry).Scrollable),
            (entry, value, line, col) => Panel(entry).Scrollable = ComponentOnOff(entry, "Scrollable", value, line, col));
        AddScrollableViewportLocation(table); // open item 47
        Put(table, "AutoResizeChildren",
            entry => OnOff(Panel(entry).AutoResizeChildren),
            (entry, value, line, col) =>
            {
                bool on = ComponentOnOff(entry, "AutoResizeChildren", value, line, col);
                Panel(entry).AutoResizeChildren = on;
                WarnIfResizeCallbackIsSilenced(entry, on);
            });
        Put(table, "Clipping",
            entry => OnOff(Panel(entry).Clipping),
            (entry, value, line, col) => Panel(entry).Clipping = ComponentOnOff(entry, "Clipping", value, line, col));

        // The inner area is a measurement, in the panel's own units and its parent's coordinates, in a
        // uifigure in whole pixels (open item 377, ADR 0411).
        Put(table, "InnerPosition", entry =>
        {
            UiPanelModel panel = Panel(entry);
            return RectRow(UiUnitConverter.FromPixels(panel.ReadInnerPixelRect(), panel.Units, panel.ReferenceSize()));
        });

        foreach (string name in new[] { "SizeChangedFcn", "ResizeFcn" })
        {
            AddResizeSlot(table, name);
        }

        // R2025b's Panel hides both: they answer when named and get(p) leaves them out (open item 82).
        Unlist(table, "ResizeFcn", "ShadowColor");

        // The grid's placement options arrive with uigridlayout (U5); until then there are none.
        // In a grid, where the panel sits (U5); anywhere else it has no layout options to take.
        Put(table, "Layout",
            LayoutValue,
            (entry, value, line, col) =>
            {
                if (GridOf(entry.Target) is null)
                {
                    throw ComponentError(entry, "Layout", "MATLAB:ui:datatypes:LayoutOptionsDatatype:InvalidClass",
                        "'Layout' value must be specified as a matlab.ui.layout.LayoutOptions object.", line, col);
                }

                SetLayout(entry, value, line, col);
            });
    }

    // --- uibuttongroup ---------------------------------------------------------------------------

    /// <summary>
    /// A progress indicator's own three names (R2025b, probe <c>u4_dialogs</c>): how far along it
    /// is, whether its length is unknown, and the colour of its filled part.
    /// </summary>
    private static void AddUiProgressIndicatorBlock(IDictionary<string, GraphicsProperty> table)
    {
        static UiProgressIndicatorModel Bar(JgsHandleEntry entry) => (UiProgressIndicatorModel)entry.Target;

        Put(table, "Value",
            entry => JgsValue.Number(Bar(entry).Value),
            (entry, value, line, col) =>
            {
                double[] given = JgsBuiltins.ToDoubles("Value", value, line, col);
                if (given.Length != 1 || !(given[0] >= 0 && given[0] <= 1))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:ui:ProgressIndicator:invalidValue",
                        "Error setting property 'Value' of class 'ProgressIndicator':\n'Value' must be a number between 0 and 1.");
                }

                Bar(entry).Value = given[0];
            });
        Put(table, "Indeterminate",
            entry => OnOff(Bar(entry).Indeterminate),
            (entry, value, line, col) => Bar(entry).Indeterminate = ComponentOnOff(entry, "Indeterminate", value, line, col));
        Put(table, "ProgressColor",
            entry => Row(Bar(entry).ProgressColor.R, Bar(entry).ProgressColor.G, Bar(entry).ProgressColor.B),
            (entry, value, line, col) =>
            {
                JGraph.Core.Drawing.Color colour = JgsBuiltins.OptionColor(value, line, col, "ProgressColor");
                Bar(entry).ProgressColor = new UiColor(colour.R / 255.0, colour.G / 255.0, colour.B / 255.0);
            });
    }

    /// <summary>
    /// What a <c>uibuttongroup</c> adds to a panel (U3): <c>SelectedObject</c>, and
    /// <c>SelectionChangedFcn</c> with its older spelling. R2025b's words and refusals (probe
    /// <c>u3_bgroup</c>).
    /// </summary>
    private static void AddUiButtonGroupBlock(IDictionary<string, GraphicsProperty> table)
    {
        Put(table, "SelectedObject",
            entry => JgsBuiltins.SelectedButton((UiButtonGroupModel)entry.Target) is { } chosen ? JgsHandleRegistry.For(chosen)
                : ((UiButtonGroupModel)entry.Target).SelectedObject is { } selected
                    ? JgsHandleRegistry.For(selected)
                    : JgsMatrix.FromColumnMajor([], 0, 0),
            (entry, value, line, col) =>
            {
                var group = (UiButtonGroupModel)entry.Target;

                // A group of uiradiobuttons or uitogglebuttons always has one selected (U5): none
                // cannot be asked for, and the one asked for takes the selection from the rest.
                List<UiCaptionModel> own = [.. group.Components.OfType<UiCaptionModel>().Where(static b => b is UiRadioButtonModel or UiToggleButtonModel)];
                if (own.Count > 0)
                {
                    JgsValue one = value.Type == JgsType.Array && !value.IsStringArray && value.ArrayLength > 0 ? value.ElementAt(0) : value;
                    if (one.Type != JgsType.Number || !JgsHandleRegistry.TryGet(one, out JgsHandleEntry? picked)
                        || picked.Target is not UiCaptionModel wanted || wanted is not (UiRadioButtonModel or UiToggleButtonModel))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:hg:InvalidSelectedObjectType",
                            "Must set the SelectedObject to a Radio Button or a Toggle Button.");
                    }

                    if (!ReferenceEquals(wanted.Parent, group))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:hg:InvalidSelectedObjectParent",
                            "SelectedObject must be a child of this UIButtonGroup.");
                    }

                    foreach (UiCaptionModel each in own)
                    {
                        each.Value = ReferenceEquals(each, wanted);
                    }

                    return;
                }

                if (value.Type == JgsType.Array && value.ArrayLength == 0)
                {
                    group.Select(null);
                    return;
                }

                // Of several handles the first is taken.
                JgsValue first = value.Type == JgsType.Array && !value.IsStringArray ? value.ElementAt(0) : value;
                if (first.Type != JgsType.Number || !JgsHandleRegistry.TryGet(first, out JgsHandleEntry? named))
                {
                    throw ComponentError(entry, "SelectedObject", "MATLAB:datatypes:handleoremptydatatype:InvalidHGHandle",
                        "The value set for this property must be a valid HG handle.", line, col);
                }

                if (named.Target is not UiControlModel button || !UiButtonGroupModel.IsButton(button))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:hg:InvalidSelectedObjectType",
                        "Must set the SelectedObject to a Radio Button or a Toggle Button.");
                }

                if (!ReferenceEquals(button.Parent, group))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:hg:InvalidSelectedObjectParent",
                        "SelectedObject must be a child of this UIButtonGroup.");
                }

                group.Select(button);
            });

        foreach (string name in new[] { "SelectionChangedFcn", "SelectionChangeFcn" })
        {
            AddCallbackSlot(table, name,
                static entry => entry.SelectionChangedFcn, static (entry, value) => entry.SelectionChangedFcn = value);
        }

        // R2025b answers an empty for Buttons whatever the group holds.
        Put(table, "Buttons", static _ => JgsMatrix.FromColumnMajor([], 0, 0));
        Unlist(table, "SelectionChangeFcn");
    }

    private static string FontNameOf(JgsHandleEntry entry, JgsValue value, int line, int col)
    {
        if (!JgsBuiltins.IsTextScalar(value))
        {
            throw ComponentError(entry, "FontName", "MATLAB:class:RequireString",
                "Value must be a character vector or a string scalar.", line, col);
        }

        string name = JgsBuiltins.TextOf(value);
        return name.Length > 0
            ? name
            : throw ComponentError(entry, "FontName", "MATLAB:class:MATLABConversionError",
                "Character vector value must not be empty", line, col);
    }
}
