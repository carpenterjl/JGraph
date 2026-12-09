using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using JGraph.Api;
using JGraph.Core.Drawing;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Objects;
using JGraph.Objects.Annotations;

namespace JGraph.Scripting.Jgs;

/// <summary>One named property of one kind of figure object, as a script sees it.</summary>
internal sealed class GraphicsProperty
{
    public GraphicsProperty(
        string name,
        Func<JgsHandleEntry, JgsValue> read,
        Action<JgsHandleEntry, JgsValue, int, int>? write = null)
    {
        Name = name;
        Read = read;
        Write = write;
    }

    /// <summary>The property's name in the spelling a script should see it printed in.</summary>
    public string Name { get; }

    public Func<JgsHandleEntry, JgsValue> Read { get; }

    /// <summary>Null when the property can be read but not written.</summary>
    public Action<JgsHandleEntry, JgsValue, int, int>? Write { get; }

    /// <summary>
    /// Whether <c>get(h)</c> and <c>set(h)</c> list the name. MATLAB's hidden properties — an older
    /// spelling, an internal — answer when named and are left out of the lists (U3).
    /// </summary>
    public bool Listed { get; init; } = true;

    /// <summary>
    /// The words the property takes, when it takes words: what <c>set(h, name)</c> answers and what
    /// <c>set(h)</c> lists beside the name (U3). Null for a property that takes something else.
    /// </summary>
    public IReadOnlyList<string>? Words { get; init; }

    /// <summary>
    /// When set, the objects of the table's type that have the property at all: one model can stand
    /// for two MATLAB classes, and a name only one of them has is neither listed nor answered by the
    /// other (U12: a toolbar button's ButtonPushedFcn and ValueChangedFcn).
    /// </summary>
    public Func<GraphObject, bool>? OnlyWhen { get; init; }
}

/// <summary>
/// The one description of what properties a figure object has and what its type is called. Everything
/// that names a property goes through here: the dot (<c>p.Color</c>), <c>get</c>/<c>set</c>, and
/// <c>findobj</c>'s filters.
/// <para>
/// The table for a given object is built from two layers. The lower one is <b>reflection over the
/// model's own browsable properties</b> — the very metadata the property inspector reads — so a plot
/// object added by a later milestone arrives with its whole property surface already reachable, and
/// cannot silently arrive without one. The upper one is a small <b>curated alias layer</b> giving the
/// MATLAB spellings for the things MATLAB names differently or splits apart: <c>XLim</c> is the
/// primary X ruler's range, <c>Position</c> is the axes' normalized bounds, <c>Color</c> on an axes is
/// its background, <c>Parent</c> and <c>Children</c> mint handles.
/// </para>
/// M51 hand-wrote one switch per kind of object, and M53 had to add a fourth for the shapes its
/// statistics verbs drew. This replaces all of them: the switch was a list that had to be extended by
/// hand every time the model grew, which is exactly the thing that goes stale.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, GraphicsProperty>> Tables = new();

    // --- Type names -----------------------------------------------------------------------------

    /// <summary>
    /// What <c>get(h, 'Type')</c> answers, in MATLAB's spelling where MATLAB has one. Anything not
    /// named here falls back to its own class name with the modelling suffix dropped, so a chart type
    /// added later gets a sensible answer without an edit — and one that is easy to correct if MATLAB
    /// happens to call it something else.
    /// </summary>
    public static string TypeNameOf(GraphObject target) => target switch
    {
        JgsGraphicsRoot => "root",
        JgsTextLabel => "text",
        JgsGraphicsGroup { Transforms: true } => "hgtransform",
        JgsGraphicsGroup => "hggroup",
        JgsAnnotationPane => "annotationpane",
        FigureModel => "figure",
        ContextMenuModel => "uicontextmenu",
        MenuItemModel => "uimenu",
        UiControlModel => "uicontrol",
        UiGridLayoutModel => "uigridlayout",
        UiTableModel => "uitable",
        UiTabGroupModel => "uitabgroup",
        UiTabModel => "uitab",
        UiToolbarModel => "uitoolbar",
        UiToolModel tool => tool.IsToggle ? "uitoggletool" : "uipushtool",
        UiTreeNodeModel => "uitreenode",
        UiComponentModel component => component.Kind switch
        {
            UiComponentKind.Label => "uilabel",
            UiComponentKind.Button => "uibutton",
            UiComponentKind.StateButton => "uistatebutton",
            UiComponentKind.EditField => "uieditfield",
            UiComponentKind.NumericEditField => "uinumericeditfield",
            UiComponentKind.TextArea => "uitextarea",
            UiComponentKind.DropDown => "uidropdown",
            UiComponentKind.ListBox => "uilistbox",
            UiComponentKind.CheckBox => "uicheckbox",
            UiComponentKind.RadioButton => "uiradiobutton",
            UiComponentKind.ToggleButton => "uitogglebutton",
            UiComponentKind.Slider => "uislider",
            UiComponentKind.RangeSlider => "uirangeslider",
            UiComponentKind.Spinner => "uispinner",
            UiComponentKind.Image => "uiimage",
            UiComponentKind.Knob => "uiknob",
            UiComponentKind.DiscreteKnob => "uidiscreteknob",
            UiComponentKind.Switch => "uiswitch",
            UiComponentKind.RockerSwitch => "uirockerswitch",
            UiComponentKind.ToggleSwitch => "uitoggleswitch",
            UiComponentKind.Gauge => "uigauge",
            UiComponentKind.LinearGauge => "uilineargauge",
            UiComponentKind.NinetyDegreeGauge => "uininetydegreegauge",
            UiComponentKind.SemicircularGauge => "uisemicirculargauge",
            UiComponentKind.Lamp => "uilamp",
            UiComponentKind.DatePicker => "uidatepicker",
            UiComponentKind.ColorPicker => "uicolorpicker",
            UiComponentKind.Tree => "uitree",
            UiComponentKind.CheckBoxTree => "uicheckboxtree",
            UiComponentKind.Html => "uihtml",
            _ => "uihyperlink",
        },
        UiOverlayModel => "uiprogressdlg",
        UiComponentContainerModel area => area.TypeName, // a custom component's (U10): its class, lower case
        UiButtonGroupModel => "uibuttongroup",
        UiProgressIndicatorModel => "uiprogressindicator",
        UiPanelModel => "uipanel",

        // A circle is a different class in MATLAB, and findobj(gcf, 'Type', 'polaraxes') is how a
        // script finds one. Here it is a mode, so the mode is what the name is read off — the same
        // shape of decision as a stairstep line below.
        AxesModel { IsPolar: true } => "polaraxes",
        AxesModel => "axes",
        AxisModel => "numericruler",
        TiledLayoutModel => "tiledlayout",
        TiledLayoutOptionsModel => "tiledlayoutoptions",
        InteractionModel interaction => interaction.Kind,
        AxesToolbarModel => "axestoolbar",
        AxesToolbarButtonModel button => button.Style == ToolbarButtonStyle.State
            ? "toolbarstatebutton"
            : "toolbarpushbutton",
        LegendModel => "legend",
        JgsLegendTitle => "legendtitle", // R2025b's has no Type; this names its row of classes (open item 141)
        JgsLayoutText => "layouttext", // nor has a tiled layout's text (open item 348, ADR 0382)
        ColorbarModel => "colorbar",
        BubbleLegendModel => "bubblelegend",
        GridModel => "grid",
        LightModel => "light",
        // A stairstep is a line with one property set, and MATLAB still names it separately — which
        // is the one place a type name here depends on the object rather than only on its class.
        LinePlot { Steps: not StepMode.None } => "stair",
        PlotObject animated when JgsBuiltins.AnimatedCapOf(animated) is not null => "animatedline", // open item 88
        LinePlot or Line3DPlot => "line",
        ScatterPlot or Scatter3DPlot => "scatter",
        BarPlot => "bar",
        AreaPlot => "area",
        PiePlot => "pie",
        HeatmapPlot => "heatmap",
        BoxChartPlot => "boxchart",
        StemPlot or Stem3DPlot => "stem",

        // MATLAB builds bar3 out of one surface per column and pie3 out of a surface per wedge, and
        // a script that looks for either goes looking for surfaces. Each of these is one object
        // rather than that handful, but the name it answers to is still the one MATLAB uses.
        Bar3DPlot or Pie3DPlot => "surface",
        HistogramPlot counted when JgsCategoricalCharts.IsCategoricalHistogram(counted) => "categoricalhistogram", // open item 126
        HistogramPlot => "histogram",
        PolarHistogramPlot => "histogram",
        ErrorBarPlot => "errorbar",
        SurfacePlot => "surface",
        ContourPlot => "contour",
        PatchPlot rectangle when JgsBuiltins.RectangleShapeOf(rectangle) is not null => "rectangle", // open item 88
        PatchPlot => "patch",
        QuiverPlot => "quiver",
        ImagePlot or RgbImagePlot => "image",
        // A label sized to what it says is a text object; one given a box of its own is a textbox,
        // which is the same reading as the arrows below and as the stairstep line above.
        TextAnnotation { Box: not null } => "textbox",
        TextAnnotation => "text",

        // MATLAB mints a distinct object for each shape of arrow, and a script looking for one asks
        // by that name. Here they are one object whose properties say which shape it is — the same
        // decision as the stairstep line above, and read the same way.
        ArrowAnnotation { Text.Length: > 0 } => "textarrow",
        ArrowAnnotation { ShowTailHead: true } => "doublearrow",
        ArrowAnnotation { ShowHead: false } => "line",
        ArrowAnnotation => "arrow",
        EllipseAnnotation => "ellipse",
        ShapeAnnotation => "rectangle",
        DataTipAnnotation => "datatip",

        // The small objects a plot hangs off itself: MATLAB reaches its legend switch and its data
        // tip rows through these two-step paths, and a script that knows the spelling knows the type.
        PlotAnnotationModel => "annotation",
        LegendEntryInfoModel => "legendentry",
        DataTipTemplateModel => "datatiptemplate",
        DataTipRowModel => "datatiptextrow",
        _ => FallbackTypeName(target.GetType()),
    };

    /// <summary>
    /// What a script reads from <c>Type</c>, and what <c>findobj</c>, <c>isgraphics</c> and
    /// <c>ancestor</c> match a type word against. In a MATLAB-dialect script a figure's annotation
    /// answers R2025b's shape word (open item 143, probe pa_groups); everything else, and every
    /// object in a JGS script, answers <see cref="TypeNameOf"/>, which is also the word this build
    /// keys its own tables by (the class rows, the <c>.fig</c> writer's words).
    /// </summary>
    public static string TypeWordOf(GraphObject target)
    {
        string type = TypeNameOf(target);
        if (target is not AnnotationObject { Parent: FigureModel } || !JgsRunningDialect.ThreadIsMatlab)
        {
            return type;
        }

        return type switch
        {
            "textbox" => "textboxshape",
            "rectangle" => "rectangleshape",
            "ellipse" => "ellipseshape",
            "line" => "lineshape",
            "arrow" => "arrowshape",
            "doublearrow" => "doubleendarrowshape",
            "textarrow" => "textarrowshape",
            _ => type,
        };
    }

    private static string FallbackTypeName(Type type)
    {
        string name = type.Name;
        foreach (string suffix in new[] { "Plot", "Model", "Annotation" })
        {
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal))
            {
                name = name[..^suffix.Length];
                break;
            }
        }

        return name.ToLowerInvariant();
    }

    // --- The figure tree ------------------------------------------------------------------------

    /// <summary>
    /// What <c>get(h, 'Children')</c> answers: the content of an object, not its furniture. An axes'
    /// children are the things drawn in it, not its rulers — a ruler is reached through
    /// <c>ax.XAxis</c>, which is where MATLAB puts it too.
    /// </summary>
    /// <summary>
    /// Records a group in the axes it was made in, which is where the model keeps it (open item 296):
    /// the renderer, the autoscaler and the document read it there, and so does every question a
    /// script asks of it.
    /// </summary>
    public static void Remember(JgsGraphicsGroup group) => group.Home?.AddGroup(group);

    /// <summary>
    /// The groups, for a deployed component's state held aside (stage K4). They live in their axes
    /// since open item 296, so there is nothing of a session's to hold aside.
    /// </summary>
    internal static object TakeGroups() => Array.Empty<JgsGraphicsGroup>();

    /// <summary>Puts back the groups <see cref="TakeGroups"/> took: nothing, since open item 296.</summary>
    internal static void PutGroups(object groups)
    {
    }

    /// <summary>A fresh run: the groups go with the figures they are in (open item 296).</summary>
    public static void ForgetGroups()
    {
    }

    /// <summary>
    /// The sweep's word that it did not reach some groups. A group lives in its axes since open item
    /// 296, so one the sweep did not reach went with its axes or its figure, or was deleted and taken
    /// out of its axes' list then.
    /// </summary>
    internal static void ForgetGroupsOutside(HashSet<GraphObject> live)
    {
    }

    /// <summary>
    /// The groups made straight in <paramref name="axes"/> (not in another group), oldest first, and
    /// every object a group in it holds; null for both when it has none - the common case, which
    /// costs a look at an empty list.
    /// </summary>
    private static (List<JgsGraphicsGroup>? Top, HashSet<GraphObject>? Held) GroupsIn(AxesModel axes)
    {
        IReadOnlyList<JgsGraphicsGroup> groups = axes.Groups;
        if (groups.Count == 0)
        {
            return (null, null);
        }

        List<JgsGraphicsGroup>? top = null;
        var held = new HashSet<GraphObject>(ReferenceEqualityComparer.Instance);
        foreach (JgsGraphicsGroup group in groups)
        {
            if (group.Outer is null)
            {
                (top ??= []).Add(group);
            }

            foreach (GraphObject member in group.Members)
            {
                held.Add(member);
            }
        }

        return (top, held);
    }

    /// <summary>
    /// What R2025b's replacing plot and <c>cla</c> do to an axes' groups (open item 166, probe
    /// pa_groups): each is deleted, with what it holds. Run before the axes empties, so a group's
    /// <c>DeleteFcn</c> and its members' run while they are still in the tree.
    /// </summary>
    internal static void DeleteGroupsIn(AxesModel axes)
    {
        List<JgsGraphicsGroup> doomed = [.. axes.Groups];
        if (doomed.Count == 0)
        {
            return;
        }

        foreach (JgsGraphicsGroup group in doomed.Where(static g => g.Outer is null))
        {
            GraphObjectLifecycle.NotifyDeleting(group);
        }

        // Marked whether or not a session listens, so isvalid answers false before the next sweep.
        foreach (JgsGraphicsGroup group in doomed)
        {
            GraphObjectLifecycle.TryBeginDeleting(group);
        }

        axes.RemoveGroups(doomed);
    }

    /// <summary>
    /// <c>delete(g)</c> of a group (open item 166): the group, the groups made in it, and what every
    /// one of them holds. <paramref name="remove"/> takes one member out of its axes as
    /// <c>delete</c> takes any drawn object.
    /// </summary>
    internal static void DeleteGroup(JgsGraphicsGroup group, Action<GraphObject> remove)
    {
        GraphObjectLifecycle.NotifyDeleting(group);
        var gone = new List<JgsGraphicsGroup>();
        void Take(JgsGraphicsGroup one)
        {
            gone.Add(one);
            foreach (GraphObject member in one.Members.ToList())
            {
                if (member is JgsGraphicsGroup inner)
                {
                    Take(inner);
                }
                else
                {
                    remove(member);
                }
            }
        }

        Take(group);
        group.Outer?.Release(group);
        foreach (JgsGraphicsGroup one in gone)
        {
            GraphObjectLifecycle.TryBeginDeleting(one);
        }

        group.Home?.RemoveGroups(gone);
    }

    /// <summary>
    /// An axes' drawn children, back to front, with its groups among them: a member of a group is
    /// the group's child and not the axes', and a group stands where it was made among the rest
    /// (R2025b lists <c>ax.Children</c> by when each was made, probe pa_groups).
    /// </summary>
    private static void AddDrawnChildren(List<GraphObject> children, AxesModel axes)
    {
        (List<JgsGraphicsGroup>? top, HashSet<GraphObject>? held) = GroupsIn(axes);

        // In a MATLAB-dialect script a text stands among the series where it was made, as R2025b's
        // children do (open item 380, ADR 0419: polar.m's rings and their labels); each list keeps
        // its own order, restacked or not.
        bool interleaved = JgsRunningDialect.ThreadIsMatlab;
        if (held is null)
        {
            if (interleaved)
            {
                children.AddRange(ByCreation(axes.Plots, axes.Annotations, axes.Lights));
                return;
            }

            children.AddRange(axes.Plots);
            children.AddRange(axes.Annotations);
            children.AddRange(axes.Lights);
            return;
        }

        var drawn = new List<GraphObject>();
        if (interleaved)
        {
            drawn.AddRange(ByCreation(
                [.. axes.Plots.Where(plot => !held.Contains(plot))],
                [.. axes.Annotations.Where(text => !held.Contains(text))],
                [.. axes.Lights.Where(light => !held.Contains(light))]));
        }
        else
        {
            drawn.AddRange(axes.Plots.Where(plot => !held.Contains(plot)));
            drawn.AddRange(axes.Annotations.Where(text => !held.Contains(text)));
            drawn.AddRange(axes.Lights.Where(light => !held.Contains(light)));
        }

        foreach (JgsGraphicsGroup group in top ?? [])
        {
            // Before the first object made after it; a group read back from a document stands where
            // it was saved, before the object its Seat names (open item 296).
            int at = drawn.FindIndex(other => other is not JgsGraphicsGroup && other.CreationOrder >= group.Seat);
            drawn.Insert(at < 0 ? drawn.Count : at, group);
        }

        children.AddRange(drawn);
    }

    /// <summary>The group holding <paramref name="target"/>, or null when nothing does.</summary>
    internal static JgsGraphicsGroup? GroupOwning(GraphObject target)
    {
        if (target is JgsGraphicsGroup)
        {
            return null; // a group's own parent is the group or axes it was made in
        }

        // A member is always in its group's axes, which keeps the group (open item 296).
        if (target.Parent is AxesModel axes)
        {
            foreach (JgsGraphicsGroup group in axes.Groups)
            {
                if (group.Members.Contains(target))
                {
                    return group;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Moves an object to a new owner: into a group, or from one axes to another. Anything else is
    /// refused by name rather than silently ignored, because a script that reparents and gets no
    /// error will believe it happened.
    /// </summary>
    /// <summary>
    /// <c>Parent = []</c> (open item 94, probe <c>probe_94</c>): moves the object, and what it holds,
    /// to the holder that object waits in (<see cref="JgsDetachedComponents"/>), which no window shows.
    /// False for an object R2025b's answer for was not recorded (a tree node), which keeps its refusal.
    /// </summary>
    private static bool Detach(JgsHandleEntry entry, int line, int col)
    {
        GraphObject target = entry.Target;
        if (JgsDetachedComponents.IsHolder(ParentOf(target)))
        {
            return true;
        }

        switch (target)
        {
            case UiTreeNodeModel:
                return false;
            case AxesModel:
                return TryReparentIntoContainer(entry, JgsHandleRegistry.EntryFor(JgsDetachedComponents.HolderFigure), line, col);
            case UiObject:
                return TryReparentIntoContainer(entry, JgsHandleRegistry.EntryFor(JgsDetachedComponents.Holder), line, col);
        }

        FigureModel? left = FigureOf(target);
        FigureModel holder = JgsDetachedComponents.HolderFigure;
        using (GraphObjectLifecycle.SuppressNotifications())
        {
            switch (target)
            {
                case ContextMenuModel menu:
                    (menu.Parent as FigureModel)?.ContextMenus.Remove(menu);
                    holder.ContextMenus.Add(menu);
                    break;
                case MenuItemModel item:
                    RemoveMenuItem(item);
                    holder.Menus.Add(item);
                    break;
                case UiToolbarModel bar:
                    (bar.Parent as FigureModel)?.Toolbars.Remove(bar);
                    holder.Toolbars.Add(bar);
                    break;
                case UiToolModel tool:
                    (tool.Parent as UiToolbarModel)?.Tools.Remove(tool);
                    JgsDetachedComponents.HolderToolbar.Tools.Add(tool);
                    break;
                default:
                    return false;
            }
        }

        if (left is not null)
        {
            JG.TouchFigure(left); // its window loses the menu or the bar
        }

        return true;
    }

    private static void Reparent(JgsHandleEntry entry, JgsValue value, int line, int col)
    {
        // Parent = [] takes an object out of its figure to wait for another, as R2025b does (open
        // item 94): a component, a panel, a grid, an axes, a menu, a context menu, a toolbar or a tool.
        if (JgsDetachedComponents.MeansNoParent(value) && Detach(entry, line, col))
        {
            return;
        }

        if (entry.Target is UiObject or AxesModel or UiTreeNodeModel && !JgsHandleRegistry.TryGetOrRoot(value, out _))
        {
            throw value.Type == JgsType.Array && value.ArrayLength == 0
                ? new JgsRuntimeException(line, col,
                    "An object with no parent cannot be kept in this build; delete it, or give it another parent.")
                : ComponentError(entry, "Parent", "MATLAB:hg:dt_conv:Matrix_to_HObject:BadHandle", "Value must be a handle.", line, col);
        }

        JgsHandleEntry owner = JgsHandleRegistry.Require(value, line, col);
        if (TryReparentIntoContainer(entry, owner, line, col))
        {
            return;
        }

        // Menus move between figures, context menus, and one another; every such move is a move.
        switch (entry.Target, owner.Target)
        {
            // A tree node goes under a tree or another node, and nowhere else (U9).
            case (UiTreeNodeModel movingNode, UiTreeModel or UiTreeNodeModel):
                MoveTreeNode(movingNode, owner.Target, null, after: true, line, col);
                return;
            case (UiTreeNodeModel, _) when JgsBuiltins.HoldsNothing(owner.Target):
                throw new JgsRuntimeException(line, col, "MATLAB:gbtobjects:Component",
                    $"{JgsGraphicsCallbackValues.ClassWord(owner.Target)} cannot be a parent.");
            case (UiTreeNodeModel, _):
                throw new JgsRuntimeException(line, col, "MATLAB:ui:TreeNode:invalidParent", "'Parent' must be a valid Tree object or TreeNode object.");
            case (ContextMenuModel movingMenu, FigureModel figureOwner):
                using (GraphObjectLifecycle.SuppressNotifications())
                {
                    (movingMenu.Parent as FigureModel)?.ContextMenus.Remove(movingMenu);
                    figureOwner.ContextMenus.Add(movingMenu);
                }

                return;
            case (MenuItemModel movingItem, ContextMenuModel menuOwner):
                using (GraphObjectLifecycle.SuppressNotifications())
                {
                    RemoveMenuItem(movingItem);
                    menuOwner.Items.Add(movingItem);
                }

                return;
            case (MenuItemModel movingItem, MenuItemModel itemOwner):
                // A menu cannot be put under one of its own entries.
                for (GraphObject? up = itemOwner; up is not null; up = up.Parent)
                {
                    if (ReferenceEquals(up, movingItem))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:container:InvalidParentToChild",
                            "You are trying to set the parent property to a descendant child object.");
                    }
                }

                using (GraphObjectLifecycle.SuppressNotifications())
                {
                    RemoveMenuItem(movingItem);
                    itemOwner.Items.Add(movingItem);
                }

                return;
            case (MenuItemModel movingItem, FigureModel barOwner):
                using (GraphObjectLifecycle.SuppressNotifications())
                {
                    RemoveMenuItem(movingItem);
                    barOwner.Menus.Add(movingItem);
                }

                JG.TouchFigure(barOwner);
                return;
            case (UiToolbarModel movingBar, FigureModel barFigure):
                using (GraphObjectLifecycle.SuppressNotifications())
                {
                    (movingBar.Parent as FigureModel)?.Toolbars.Remove(movingBar);
                    barFigure.Toolbars.Add(movingBar);
                }

                JG.TouchFigure(barFigure);
                return;
            case (UiToolModel movingTool, UiToolbarModel toolOwner):
                using (GraphObjectLifecycle.SuppressNotifications())
                {
                    (movingTool.Parent as UiToolbarModel)?.Tools.Remove(movingTool);
                    toolOwner.Tools.Add(movingTool);
                }

                return;
            case (ContextMenuModel or MenuItemModel or UiToolbarModel or UiToolModel, _):
                // What each of these belongs to, and nothing else, in R2025b's words.
                if (JgsBuiltins.HoldsNothing(owner.Target))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:gbtobjects:Component",
                        $"{JgsGraphicsCallbackValues.ClassWord(owner.Target)} cannot be a parent.");
                }

                throw entry.Target switch
                {
                    MenuItemModel => new JgsRuntimeException(line, col, "MATLAB:uimenu:InvalidParent",
                        "Parent must be a Figure, UIContextMenu, or another Menu"),
                    ContextMenuModel => new JgsRuntimeException(line, col, "MATLAB:Uicontextmenu:InvalidParent", "Parent must be a Figure"),
                    UiToolbarModel => new JgsRuntimeException(line, col, "MATLAB:uitoolbar:InvalidParent", "Parent must be a Figure"),
                    UiToolModel { IsToggle: true } => new JgsRuntimeException(line, col, "MATLAB:uitoggletool:InvalidParent", "Parent must be a Toolbar"),
                    _ => new JgsRuntimeException(line, col, "MATLAB:uipushtool:InvalidParent", "Parent must be a Toolbar"),
                };
        }

        // A text or a light in an axes joins a group as a drawn object does (open item 137).
        if (entry.Target is not (PlotObject or JGraph.Objects.Annotations.TextAnnotation { Parent: AxesModel } or LightModel))
        {
            throw new JgsRuntimeException(line, col,
                $"Only a drawn object can be given a new parent, and this handle names a {entry.TypeName}.");
        }

        GraphObject member = entry.Target;
        switch (owner.Target)
        {
            case JgsGraphicsGroup group:
                if (group.Home is { } home)
                {
                    MoveToAxes(member, home); // a group's members are in its axes
                }

                if (GroupOwning(member) is { } left && !ReferenceEquals(left, group))
                {
                    left.Release(member);
                }

                group.Admit(member);
                return;
            case AxesModel axes:
                if (GroupOwning(member) is { } owning)
                {
                    owning.Release(member);

                    // Out of a group into its own axes, it comes to the front of the axes' children
                    // as R2025b's does (probe pa_groups); its place among the drawn objects was the group's.
                    if (ReferenceEquals(member.Parent, axes))
                    {
                        BringToFront(member, axes);
                    }
                }

                MoveToAxes(member, axes);
                return;
            default:
                // R2025b's refusal in MATLAB code: "Line cannot be a child of Figure." (open item 380, ADR 0419).
                if (MatlabClassWord(member, full: false) is { } word)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:handle_graphics:exceptions:HandleGraphicsException",
                        $"{word} cannot be a child of {JgsGraphicsCallbackValues.ClassWord(owner.Target)}.");
                }

                throw new JgsRuntimeException(line, col,
                    $"A drawn object belongs to an axes or a group, not to a {owner.TypeName}.");
        }
    }

    /// <summary>
    /// Moves a drawn object, a text or a light into <paramref name="axes"/>. A move, not a deletion:
    /// the removal half must not run the object's DeleteFcn.
    /// </summary>
    private static void MoveToAxes(GraphObject member, AxesModel axes)
    {
        if (ReferenceEquals(member.Parent, axes))
        {
            return;
        }

        using (GraphObjectLifecycle.SuppressNotifications())
        {
            switch (member)
            {
                case PlotObject plot:
                    (plot.Parent as AxesModel)?.Plots.Remove(plot);
                    axes.Plots.Add(plot);
                    break;
                case JGraph.Objects.Annotations.TextAnnotation text:
                    (text.Parent as AxesModel)?.Annotations.Remove(text);
                    axes.Annotations.Add(text);
                    break;
                case LightModel light:
                    (light.Parent as AxesModel)?.Lights.Remove(light);
                    axes.Lights.Add(light);
                    break;
            }
        }
    }

    /// <summary>Moves a drawn object, a text or a light to the front of its own collection in its axes: a move, not a deletion.</summary>
    private static void BringToFront(GraphObject member, AxesModel axes)
    {
        using (GraphObjectLifecycle.SuppressNotifications())
        {
            switch (member)
            {
                case PlotObject plot when axes.Plots.IndexOf(plot) is var at and >= 0:
                    axes.Plots.Move(at, axes.Plots.Count - 1);
                    break;
                case JGraph.Objects.Annotations.TextAnnotation text when axes.Annotations.IndexOf(text) is var at and >= 0:
                    axes.Annotations.Move(at, axes.Annotations.Count - 1);
                    break;
                case LightModel light when axes.Lights.IndexOf(light) is var at and >= 0:
                    axes.Lights.Move(at, axes.Lights.Count - 1);
                    break;
            }
        }
    }

    /// <summary>Takes a menu item out of whichever items collection holds it.</summary>
    private static void RemoveMenuItem(MenuItemModel item)
    {
        switch (item.Parent)
        {
            case ContextMenuModel menu:
                menu.Items.Remove(item);
                break;
            case MenuItemModel owner:
                owner.Items.Remove(item);
                break;
            case FigureModel figure:
                figure.Menus.Remove(item);
                break;
        }
    }

    /// <summary>
    /// Several lists as one, oldest first, each keeping its own order: at every step the list
    /// whose next object was made earliest gives it up.
    /// </summary>
    private static List<GraphObject> ByCreation(params IReadOnlyList<GraphObject>[] lists)
    {
        var merged = new List<GraphObject>();
        var next = new int[lists.Length];
        while (true)
        {
            int from = -1;
            for (int i = 0; i < lists.Length; i++)
            {
                if (next[i] < lists[i].Count
                    && (from < 0 || lists[i][next[i]].CreationOrder < lists[from][next[from]].CreationOrder))
                {
                    from = i;
                }
            }

            if (from < 0)
            {
                return merged;
            }

            merged.Add(lists[from][next[from]++]);
        }
    }

    public static IReadOnlyList<GraphObject> ChildrenOf(GraphObject target)
    {
        var children = new List<GraphObject>();
        switch (target)
        {
            case JgsGraphicsGroup group:
                // A member deleted since it joined has left its axes, and the group with it.
                children.AddRange(group.Members.Where(member => member is JgsGraphicsGroup || member.Parent is not null));
                break;
            case JgsAnnotationPane pane:
                // A panel's or a tab's pane holds nothing here (open item 343, ADR 0376).
                if (!pane.InContainer)
                {
                    children.AddRange(pane.Figure.Annotations);
                }

                break;
            case JgsGraphicsRoot:
                // Every figure; a search or a listing leaves out the ones whose handles are hidden.
                children.AddRange(RootFigures(hidden: true));
                break;
            case FigureModel figure:
                // The axes placed in the figure itself; one placed in a panel is the panel's child. In a
                // MATLAB-dialect script a tiled layout stands among them for its tiles (open item 343, ADR 0376).
                AddFigureAxes(children, figure);

                // In a MATLAB-dialect script the annotations sit in a pane whose handle is hidden,
                // in front of the axes (open item 143, probe pa_pane).
                if (!JgsRunningDialect.ThreadIsMatlab)
                {
                    children.AddRange(figure.Annotations);
                }
                else if (JgsAnnotationPane.Listed(figure) is { } pane)
                {
                    children.Add(pane);
                }

                // Last, so they come first: Children is newest first, and R2025b lists every
                // component before every axes, whichever was made first (probe u2_tree). Menus,
                // context menus and toolbars stand among the components in the order they were
                // all made (probe u8_more); each list keeps the order it has, restacked or not.
                children.AddRange(ByCreation(figure.ContextMenus, figure.Menus, figure.Toolbars, figure.Components));
                break;
            case UiToolbarModel bar:
                children.AddRange(bar.Tools);
                break;
            case UiTabGroupModel pages:
                // A tab group's Children are its tabs in the order their headings stand, first
                // first, where every other list is newest first (R2025b, fixture u8_tabs).
                children.AddRange(pages.Components.Reverse());
                break;
            // A tree's children are its nodes and a node's its own, each list in the order it
            // stands, first first (U9, probe u9_behave).
            case UiTreeModel tree:
                children.AddRange(tree.Nodes);
                break;
            case UiTreeNodeModel node:
                children.AddRange(node.Nodes);
                break;
            case UiContainerModel container:
                AddContainerAxes348(children, container); // its tiled layout for its tiles (open item 348, ADR 0382)

                // A panel or a tab that held an axes has its own pane in a MATLAB-dialect script, in
                // front of its axes and behind its components (open item 343, ADR 0376; probe p7fc).
                if (JgsAnnotationPane.ListedIn(container) is { } containerPane)
                {
                    children.Add(containerPane);
                }

                children.AddRange(container.Components);
                break;

            // A tiled layout's tiles and their legends and colour bars, in a MATLAB-dialect script
            // (open item 343, ADR 0376).
            case TiledLayoutModel layout when JgsRunningDialect.ThreadIsMatlab:
                children.AddRange(LayoutChildren(layout));
                break;
            case ContextMenuModel menu:
                children.AddRange(menu.Items);
                break;
            case MenuItemModel item:
                children.AddRange(item.Items);
                break;
            case AxesModel axes:
                AddDrawnChildren(children, axes);

                // In a MATLAB-dialect script the legend and the colour bars are the children of the
                // axes' figure or panel, as R2025b's are (open item 297, probe p297b).
                if (!JgsRunningDialect.ThreadIsMatlab)
                {
                    children.AddRange(((GraphObject[])[axes.Legend, axes.Colorbar, axes.BubbleLegend]).Where(static f => f.Visible));
                }

                break;
        }

        return children;
    }

    /// <summary>
    /// What <c>allchild</c> lists: <see cref="ChildrenOf"/>, and for a figure in a MATLAB-dialect script
    /// its default menus and toolbar (open item 326, ADR 0372; probe p6b).
    /// </summary>
    internal static IReadOnlyList<GraphObject> AllChildrenOf(GraphObject target)
    {
        IReadOnlyList<GraphObject> children = ChildrenOf(target);
        return target is FigureModel figure && JgsFigureChrome.ListedFor(figure) is { Count: > 0 } chrome
            ? WithChrome(children, chrome)
            : children;
    }

    /// <summary>
    /// A figure's children, back first, with its default menus and toolbar standing behind its own
    /// components and in front of its axes and annotation pane, where R2025b's <c>allchild</c> lists
    /// them (probe p6b: a uimenu a script made, the toolbar, the six menus, the pane, the axes).
    /// </summary>
    private static List<GraphObject> WithChrome(IReadOnlyList<GraphObject> children, IReadOnlyList<GraphObject> chrome)
    {
        int at = 0;
        while (at < children.Count
            && children[at] is AxesModel or LegendModel or ColorbarModel or BubbleLegendModel or JgsAnnotationPane or AnnotationObject or TiledLayoutModel)
        {
            at++;
        }

        var all = new List<GraphObject>(children.Count + chrome.Count);
        for (int i = 0; i < at; i++)
        {
            all.Add(children[i]);
        }

        all.AddRange(chrome);
        for (int i = at; i < children.Count; i++)
        {
            all.Add(children[i]);
        }

        return all;
    }

    /// <summary>
    /// The axes a figure or a panel holds, oldest first, each followed in a MATLAB-dialect script by
    /// its shown legend, colour bar and bubble legend, oldest showing first: R2025b lists each axes'
    /// furniture just in front of it among its figure's children, newest first (open item 297, probe
    /// p297b).
    /// </summary>
    private static void AddAxesAndFurniture(List<GraphObject> children, IEnumerable<AxesModel> held)
    {
        bool matlab = JgsRunningDialect.ThreadIsMatlab;
        foreach (AxesModel axes in held)
        {
            children.Add(axes);
            if (matlab)
            {
                children.AddRange(FurnitureOf(axes));
            }
        }
    }

    /// <summary>An axes' shown legend, colour bar and bubble legend, in the order they were shown.</summary>
    private static IEnumerable<GraphObject> FurnitureOf(AxesModel axes)
    {
        var shown = new List<GraphObject>(3);
        foreach (GraphObject furniture in (GraphObject[])[axes.Legend, axes.Colorbar, axes.BubbleLegend])
        {
            if (furniture.Visible)
            {
                shown.Add(furniture);
            }
        }

        return shown.Count < 2 ? shown : shown.OrderBy(axes.ShownOrder);
    }

    /// <summary>
    /// What <c>findall</c> walks under an object in a MATLAB-dialect script, front first: its children
    /// and then, under an axes, the title, subtitle and labels a script has reached - its hidden
    /// children in R2025b. The rulers, the toolbar, the grid and the hidden legend and colour bars are
    /// an axes' parts there and no search reaches them (open item 297, probes p297, p297b).
    /// </summary>
    internal static IEnumerable<GraphObject> SearchedUnder(GraphObject target)
    {
        switch (target)
        {
            // A legend's title and a colour bar's label are no search's to reach (probe p297).
            case LegendModel or ColorbarModel or BubbleLegendModel:
                return [];

            // A figure's default menus and toolbar are reached from the first search on (open item
            // 326, ADR 0372).
            case FigureModel figure:
                _ = JgsFigureChrome.ListedFor(figure);
                return DescendantsOf(target).Reverse();
            case not AxesModel:
                return DescendantsOf(target).Reverse();
        }

        var axes = (AxesModel)target;
        IEnumerable<GraphObject> front = ChildrenOf(axes).Reverse();

        var labels = new List<GraphObject>();
        void Take(GraphObject owner, string role)
        {
            if (JgsTextLabel.Existing(owner).OfType<JgsTextLabel>().FirstOrDefault(label => label.Role == role) is { } label)
            {
                labels.Add(label);
            }
        }

        Take(axes, "Title");
        Take(axes, "Subtitle");
        foreach (AxisModel ruler in axes.XAxes.Concat(axes.YAxes).Append(axes.ZAxis))
        {
            Take(ruler, "Label");
        }

        return labels.Count == 0 ? front : front.Concat(labels);
    }

    /// <summary>
    /// Everything under an object, furniture included. This is what a search walks and what decides
    /// whether a handle is still alive; it is deliberately wider than <see cref="ChildrenOf"/> so that
    /// <c>findobj(fig, 'Type', 'numericruler')</c> finds something and a closed figure lets go of all
    /// of its parts, not just the drawn ones.
    /// </summary>
    public static IReadOnlyList<GraphObject> DescendantsOf(GraphObject target)
    {
        // A figure's default menus and toolbar, once a MATLAB-dialect script reached them, keep their
        // handles alive whatever runs the sweep (open item 326, ADR 0372).
        var all = target is FigureModel withChrome && JgsFigureChrome.ExistingFor(withChrome) is { Count: > 0 } chrome
            ? WithChrome(ChildrenOf(target), chrome)
            : new List<GraphObject>(ChildrenOf(target));
        if (target is AxesModel axes)
        {
            // The toolbar and its buttons are the axes' own parts, exactly as the rulers are. They
            // were missing here, so a script's handle to an axtoolbar or an axtoolbarbtn was reaped
            // by the first sweep after it was taken — its SelectionChangedFcn stopped firing and the
            // handle went dead — while the axes it belongs to was still on screen.
            all.Add(axes.Toolbar);
            all.AddRange(axes.Toolbar.Buttons);
            all.AddRange(axes.XAxes);
            all.AddRange(axes.YAxes);
            all.Add(axes.ZAxis);
            all.Add(axes.RAxis);
            all.Add(axes.ThetaAxis);
            all.Add(axes.Grid);
            if (!axes.Legend.Visible)
            {
                all.Add(axes.Legend);
            }

            if (!axes.Colorbar.Visible)
            {
                all.Add(axes.Colorbar);
            }

            if (!axes.BubbleLegend.Visible)
            {
                all.Add(axes.BubbleLegend);
            }
        }

        // A figure's dialogs are its own parts, not its children: they keep their handles while shown.
        if (target is FigureModel withDialogs)
        {
            all.AddRange(withDialogs.Overlays);

            // A pane a MATLAB-dialect script reached stays alive through a sweep run outside one.
            if (!JgsRunningDialect.ThreadIsMatlab && JgsAnnotationPane.Existing(withDialogs) is { } pane)
            {
                all.Add(pane);
            }

            // So does a tiled layout a MATLAB-dialect script made (open item 343, ADR 0376).
            if (!JgsRunningDialect.ThreadIsMatlab && withDialogs.TiledLayout is { } layout && MadeInMatlab(layout))
            {
                all.Add(layout);
            }
        }

        if (!JgsRunningDialect.ThreadIsMatlab && target is UiContainerModel holder && JgsAnnotationPane.ExistingIn(holder) is { } heldPane)
        {
            all.Add(heldPane);
        }

        all.AddRange(JgsTextLabel.Existing(target));
        return all;
    }

    // --- Reading and writing --------------------------------------------------------------------

    /// <summary>
    /// Every property name an object answers to: in a MATLAB-dialect script, in the order R2025b's
    /// <c>properties(h)</c> lists them, which is the order its <c>get(h)</c> and <c>set(h)</c> use too
    /// (open item 109); otherwise alphabetically.
    /// </summary>
    public static IReadOnlyList<string> NamesOf(GraphObject target)
    {
        var names = TableFor(target.GetType()).Values
            .Where(p => p.Listed && (p.OnlyWhen is null || p.OnlyWhen(target)) && !UnlistedForMatlab(target, p))
            .Select(static p => p.Name)
            .Concat(RecordedNames(target)) // R2025b's names the model lacks (open item 88)
            .Distinct(StringComparer.OrdinalIgnoreCase) // a recorded name the model came to keep is listed once
            .ToList();
        names.Sort(StringComparer.OrdinalIgnoreCase);
        if (JgsRunningDialect.ThreadIsMatlab && MembersOf(target) is { } members)
        {
            // A name R2025b does not list (a polar line's own) keeps its alphabetical place after them.
            var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < members.Properties.Length; i++)
            {
                order.TryAdd(members.Properties[i], i);
            }

            return [.. names.OrderBy(n => order.TryGetValue(n, out int at) ? at : int.MaxValue)];
        }

        return names;
    }

    /// <summary>
    /// R2025b's refusal of a name an object of <paramref name="sample"/>'s kind does not answer to as
    /// a creating call reads it (a start of a name stands for the name), or null when it answers:
    /// <c>plot</c> checks every name before it draws (open item 168).
    /// </summary>
    internal static JgsRuntimeException? RefusalOfName(GraphObject sample, string name, int line, int col) =>
        TryFind(sample, WholeName(sample, name), out _) ? null : Unknown(sample, name, line, col);

    public static bool TryFind(GraphObject target, string name, out GraphicsProperty property) =>
        (TableFor(target.GetType()).TryGetValue(name.ToLowerInvariant(), out property!)
            && (property.OnlyWhen is null || property.OnlyWhen(target))
            && !NotMatlabs(target, property))
        || TryRecorded(target, name, out property);

    /// <summary>
    /// Reads a property. <paramref name="dot"/> is a read through the dot, which in the MATLAB dialect
    /// refuses a name nothing answers to in the dot's words rather than <c>get</c>'s (open item 68).
    /// </summary>
    public static JgsValue Get(JgsHandleEntry entry, string name, int line, int col, bool dot = false)
    {
        if (!dot)
        {
            name = WholeName(entry.Target, name); // a start of a name through get (open item 86)
        }

        if (JgsCategoricalCharts.TryRead(entry, name, line, col, dot, out JgsValue categorical))
        {
            return AsSwitchState(entry.Target, name, categorical); // a categorical ruler's readings (open item 120)
        }

        if (!TryFind(entry.Target, name, out GraphicsProperty property))
        {
            JgsDynamicProperties.Prune(entry); // a property whose metaproperty was deleted is gone (ADR 0414)
            if (entry.AddedProperties is { } added && added.TryGetValue(name, out JgsValue? held))
            {
                return JgsDynamicProperties.ReadAdded(entry, name, held, line, col); // a GetMethod, a GetAccess (ADR 0414)
            }

            // Default, Factory and their <Class><Prop> names (open item 44).
            if (TryGetDefaultName(entry, name, line, col, out JgsValue defaulted))
            {
                return defaulted;
            }

            throw Unknown(entry.Target, name, line, col, reading: true, dot: dot);
        }

        return AsSwitchState(entry.Target, property.Name, property.Read(entry));
    }

    /// <summary>
    /// The on/off properties R2025b answers as <c>matlab.lang.OnOffSwitchState</c> (open item 132,
    /// probe_b22c over forty kinds of graphics object and probe_b22e over the app components): every
    /// property JGraph reads as 'on' or 'off' but HandleVisibility (which can be 'callback') and a
    /// uicontrol's or uitable's Enable (which can be 'inactive'), both char in R2025b.
    /// </summary>
    private static readonly HashSet<string> SwitchProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "AffectAutoLimits", "AlignVertexCenters", "AllowEmpty", "AutoResizeChildren", "AutoScale", "AutoUpdate",
        "BeingDeleted", "Box", "Checked", "Clipping", "ColorbarVisible", "ColumnRearrangeable", "DockControls",
        "Editable", "Editing", "Enable", "Fill", "FitBoxToText", "FontSmoothing", "GraphicsSmoothing", "HitTest",
        "Horizontal", "IntegerHandle", "Interruptible", "InvertHardcopy", "LowerLimitInclusive", "MinorTick",
        "Multiselect", "NumberTitle", "RGrid", "RMinorGrid", "RMinorTick", "Resize", "RoundFractionalValues",
        "RowStriping", "Scrollable", "Selected", "SelectionHighlight", "Separator", "ShowArrowHead",
        "ShowBaseLine", "ShowEmptyBins", "ShowHiddenHandles", "ShowOthers", "ShowText", "SnapToDataVertex",
        "State", "ThetaGrid", "ThetaMinorGrid", "ThetaMinorTick", "UpperLimitInclusive", "Visible", "WordWrap",
        "XGrid", "XMinorGrid", "XMinorTick", "YGrid", "YMinorGrid", "YMinorTick", "ZGrid", "ZMinorGrid", "ZMinorTick",
    };

    /// <summary>A property's reading as the MATLAB dialect answers it: an on/off word becomes the OnOffSwitchState member it names (open item 132).</summary>
    internal static JgsValue AsSwitchState(GraphObject target, string name, JgsValue value)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || value.Type != JgsType.String || value.IsStringArray
            || value.AsString is not ("on" or "off"))
        {
            return value;
        }

        bool switches = SwitchProperties.Contains(name)
            ? !(name.Equals("Enable", StringComparison.OrdinalIgnoreCase) && target is UiControlModel or UiTableModel)
            : name.Equals("Value", StringComparison.OrdinalIgnoreCase) && target is AxesToolbarButtonModel;
        return switches ? OnOffSwitchStateValue.Of(value.AsString == "on") : value;
    }

    /// <summary>Writes a property; <paramref name="dot"/> as <see cref="Get"/>'s.</summary>
    public static void Set(JgsHandleEntry entry, string name, JgsValue value, int line, int col, bool dot = false)
    {
        if (!dot)
        {
            name = WholeName(entry.Target, name); // a start of a name through set or a creating call (open item 86)
        }

        // A string scalar is text to every property but a uicontrol's Value, which refuses it as
        // a string (U3).
        if (value.IsStringArray && value.ArrayLength == 1
            && !(entry.Target is UiControlModel && name.Equals("Value", StringComparison.OrdinalIgnoreCase))
            && !KeepsStringScalar(entry.Target, name))
        {
            value = value.ElementAt(0);
        }

        // An OnOffSwitchState member is the 'on' or 'off' it names to every on/off property (open item 129).
        if (value.AsExternalOrNull() is OnOffSwitchStateValue { States.Length: 1 } member)
        {
            value = JgsValue.Str(member.Names[0]);
        }

        if (JgsCategoricalCharts.TryWrite(entry, name, value, line, col))
        {
            return; // a categorical ruler's writes (open item 120)
        }

        if (!TryFind(entry.Target, name, out GraphicsProperty property))
        {
            JgsDynamicProperties.Prune(entry); // a property whose metaproperty was deleted is gone (ADR 0414)
            if (entry.AddedProperties is { } added && added.ContainsKey(name))
            {
                if (JgsDynamicProperties.TryWriteAdded(entry, name, value, line, col))
                {
                    return; // a SetMethod, AbortSet; a SetAccess refuses (ADR 0414)
                }

                JgsLifetime.Pin(value); // the object holds it for as long as it likes
                added[name] = JgsValue.Share(value); // M2: the entry holds its own wrapper (open item 38)
                return;
            }

            if (TrySetDefaultName(entry, name, value, line, col)) // open item 44
            {
                return;
            }

            throw Unknown(entry.Target, name, line, col, dot: dot);
        }

        // 'factory' and 'default' as a value (open item 44).
        if (property.Write is not null && ResolveDefaultWord(entry, property, value, line, col) is { } worded)
        {
            value = worded;
        }

        if (property.Write is null)
        {
            // A component, a figure and the root refuse in R2025b's words (U2), and in a MATLAB-dialect
            // script so does every other object (open item 111).
            throw SpeaksAsComponent(entry.Target) || entry.Target is FigureModel or JgsGraphicsRoot || JgsRunningDialect.ThreadIsMatlab
                ? new JgsRuntimeException(line, col, "MATLAB:class:SetProhibited",
                    $"Unable to set the '{property.Name}' property of class ''{MatlabClassWord(entry.Target, full: false) ?? JgsGraphicsCallbackValues.ClassWord(entry.Target)}'' because it is read-only.")
                : new JgsRuntimeException(line, col,
                    $"'{property.Name}' can be read but not written on a {TypeNameOf(entry.Target)}.");
        }

        if (entry.Target is UiComponentModel or UiTreeNodeModel && SkipsEqualWrite(entry, property, value))
        {
            return;
        }

        RememberReplacedPrior354(entry, property); // what a replacing plot puts back (open item 354, ADR 0395)

        if (entry.EventListeners is not { Count: > 0 })
        {
            property.Write(entry, value, line, col);
            return;
        }

        // A write a listener hears (open item 56): PreSet, the write with the watch quiet, PostSet, and
        // then whatever else the write changed that someone watches.
        JgsBuiltins.FireGraphicsPropertyEvent(entry, property.Name, post: false);
        using (GraphicsPropertyWatch.Quiet())
        {
            property.Write(entry, value, line, col);
        }

        entry.Watch?.Refresh(property.Name);
        JgsBuiltins.FireGraphicsPropertyEvent(entry, property.Name, post: true);
        entry.Watch?.Check();
    }

    /// <summary>
    /// Whether the object answers to <paramref name="name"/> as a property a listener may name, and the
    /// property's own spelling (open item 56).
    /// </summary>
    internal static bool TryFindListed(JgsHandleEntry entry, string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? named)
    {
        named = TryFind(entry.Target, name, out GraphicsProperty property) ? property.Name : null;
        return named is not null;
    }

    /// <summary>
    /// The error for a name nothing answers to. It lists the near spellings rather than the whole
    /// surface, because a table of eighty names is not an answer to "you meant which of these?".
    /// </summary>
    private static JgsRuntimeException Unknown(GraphObject target, string name, int line, int col, bool reading = false, bool dot = false)
    {
        // Through the dot R2025b answers as for any object: no method, property or field when
        // reading, no public property when writing, the class named in full (open item 68).
        if (dot && JgsRunningDialect.ThreadIsMatlab && MatlabClassOf(target) is { } dotted)
        {
            return reading
                ? new JgsRuntimeException(line, col, "MATLAB:noSuchMethodOrField",
                    $"Unrecognized method, property, or field '{name}' for class '{dotted}'.")
                : new JgsRuntimeException(line, col, "MATLAB:noPublicFieldForClass",
                    $"Unrecognized property '{name}' for class '{dotted}'.");
        }

        // A legend's title keeps two names it does not let a script read (oi141_title T32, T35).
        if (!dot && reading && JgsRunningDialect.ThreadIsMatlab && target is JgsLegendTitle
            && (name.Equals("Position", StringComparison.OrdinalIgnoreCase) || name.Equals("HorizontalAlignment", StringComparison.OrdinalIgnoreCase)))
        {
            string kept = name.Equals("Position", StringComparison.OrdinalIgnoreCase) ? "Position" : "HorizontalAlignment";
            return new JgsRuntimeException(line, col, "MATLAB:class:GetProhibited", $"No public property '{kept}' for class ''Text''.");
        }

        // A ruler and a legend's title are got and set in R2025b's SetGet words, not a graphics
        // primitive's (probe_126b; oi141_title T3, T31).
        if (!dot && JgsRunningDialect.ThreadIsMatlab && target is AxisModel or JgsLegendTitle or JgsLayoutText && MatlabClassOf(target) is { } rulerClass)
        {
            return reading
                ? new JgsRuntimeException(line, col, "MATLAB:class:setgetPropertyNotFound",
                    $"Property {name} not found in class {rulerClass}, or is not present in all elements of the array of class {rulerClass}.")
                : new JgsRuntimeException(line, col, "MATLAB:class:InvalidProperty",
                    $"The name '{name}' is not an accessible property for an instance of class '{rulerClass}'.");
        }

        if (!dot && ProhibitedBubbleName(target, name, reading, line, col) is { } prohibited)
        {
            return prohibited;
        }

        // A component answers in R2025b's words (U1); the hint below is this build's own. R2025b
        // names the class in full when reading and by its last word when writing (U2).
        if (SpeaksAsComponent(target))
        {
            // R2025b's own words: the class by its last word when writing, in full when reading.
            string word = JgsGraphicsCallbackValues.ClassWord(target);
            string named = !reading ? word : FullClassOf(target);
            return new JgsRuntimeException(line, col, "MATLAB:hg:InvalidProperty",
                $"Unrecognized property {name} for class {named}.");
        }

        // Any other object R2025b's class names were recorded for says the same (open item 82).
        if (MatlabClassWord(target, full: reading) is { } classWord)
        {
            return new JgsRuntimeException(line, col, "MATLAB:hg:InvalidProperty",
                $"Unrecognized property {name} for class {classWord}.");
        }

        string type = TypeNameOf(target);
        List<string> near = NamesOf(target)
            .Where(candidate => Resembles(candidate, name))
            .Take(6)
            .ToList();

        string suggestion = near.Count > 0
            ? $" Did you mean {string.Join(", ", near)}?"
            : $" It answers to {NamesOf(target).Count} properties; ask get(h) for the list.";

        return new JgsRuntimeException(line, col, $"A {type} has no property '{name}'.{suggestion}");
    }

    /// <summary>A cheap near-miss: same start, same end, or one is contained in the other.</summary>
    private static bool Resembles(string candidate, string typed)
    {
        if (typed.Length < 2)
        {
            return false;
        }

        return candidate.Contains(typed, StringComparison.OrdinalIgnoreCase)
            || typed.Contains(candidate, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(typed[..2], StringComparison.OrdinalIgnoreCase);
    }

    // --- Building the table ---------------------------------------------------------------------

    public static IReadOnlyDictionary<string, GraphicsProperty> TableFor(Type type) =>
        Tables.GetOrAdd(type, Build);

    private static IReadOnlyDictionary<string, GraphicsProperty> Build(Type type)
    {
        var table = new Dictionary<string, GraphicsProperty>(StringComparer.OrdinalIgnoreCase);

        // A dialog over a figure answers to its own ten names and nothing else (U5).
        if (typeof(UiOverlayModel).IsAssignableFrom(type))
        {
            AddOverlayBlock(table);
            return table;
        }

        // So does a legend's title, to R2025b's 21 (open item 141): no Type, Tag or Position.
        if (type == typeof(JgsLegendTitle))
        {
            AddLegendTitleBlock(table);
            return table;
        }

        // And a tiled layout's text, to R2025b's 14 (open item 348, ADR 0382).
        if (type == typeof(JgsLayoutText))
        {
            AddLayoutTextBlock348(table);
            return table;
        }

        // A component's surface is curated whole (U1): its model's names are not MATLAB's.
        if (!typeof(UiObject).IsAssignableFrom(type))
        {
            AddReflected(type, table);
        }

        AddAliases(type, table);
        return table;
    }

    /// <summary>
    /// Every browsable property the model declares, addressed by its own name. A property whose type
    /// no bridge understands is left out rather than half-supported; the guardrail test in the suite
    /// is what keeps that list of exclusions short and deliberate.
    /// </summary>
    private static void AddReflected(Type type, IDictionary<string, GraphicsProperty> table)
    {
        foreach (PropertyInfo info in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (info.GetIndexParameters().Length > 0 || info.GetMethod is null || !info.CanRead)
            {
                continue;
            }

            if (info.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false })
            {
                continue;
            }

            if (!ValueBridge.Handles(info.PropertyType))
            {
                continue;
            }

            PropertyInfo captured = info;
            bool writable = captured.SetMethod is { IsPublic: true };

            // A colour that is allowed to be absent is MATLAB's 'none', and every object that has one
            // spells it that way: EdgeColor, FaceColor, a marker's fill. Reflection reached these
            // already but read them through the plain colour bridge, so 'none' came back as [] and
            // could not be written at all — set(p, 'EdgeColor', 'none') is one of the two or three
            // most-typed lines in MATLAB graphics. Naming the nullable case here fixes every such
            // property on every kind at once, and a colour that is *not* nullable still refuses the
            // word, because on those there is nothing for it to mean.
            if (Nullable.GetUnderlyingType(captured.PropertyType) == typeof(Color))
            {
                table[captured.Name] = new GraphicsProperty(
                    captured.Name,
                    entry => OptionalColorRow((Color?)captured.GetValue(entry.Target)),
                    writable
                        ? (entry, value, line, col) => captured.SetValue(
                            entry.Target, NoneOrColor(value, line, col, captured.Name))
                        : null);
                continue;
            }

            table[captured.Name] = new GraphicsProperty(
                captured.Name,
                entry => ValueBridge.ToValue(captured.GetValue(entry.Target)),
                writable
                    ? (entry, value, line, col) => captured.SetValue(
                        entry.Target,
                        ValueBridge.FromValue(captured.PropertyType, captured.Name, value, line, col))
                    : null);
        }
    }

    /// <summary>
    /// The MATLAB spellings, applied from the most general type to the most specific so that a
    /// specific one wins. These are the properties MATLAB names differently, splits differently, or
    /// computes — never a re-statement of something reflection already found.
    /// </summary>
    private static void AddAliases(Type type, IDictionary<string, GraphicsProperty> table)
    {
        Put(table, "Type", entry => JgsValue.Str(TypeWordOf(entry.Target)));
        Put(table, "Tag",
            entry => JgsValue.Str(entry.Target.Tag ?? string.Empty),
            (entry, value, line, col) => entry.Target.Tag = JgsBuiltins.StrOf("Tag", value, line, col));
        // M2: UserData is an entry, so it holds a counted share of what was set — through the
        // dotted write, which already shares, and through set(h, 'UserData', v), which did not.
        // Unset, it is R2025b's [] - 0-by-0 - in a MATLAB-dialect script (open item 109).
        Put(table, "UserData",
            entry => entry.Target.UserData is JgsValue stored ? stored
                : JgsRunningDialect.ThreadIsMatlab ? JgsEmpty.Zero() : JgsValue.Array([]),
            (entry, value, _, _) => entry.Target.UserData = JgsValue.Share(value));
        // Three states (U2): on, callback — seen only while a callback runs — and off. A figure
        // whose handle is hidden cannot stay the current one.
        Put(table, "HandleVisibility",
            entry => JgsValue.Str(entry.HandleVisibility),
            (entry, value, line, col) =>
            {
                entry.HandleVisibility = value.Type is JgsType.Bool or JgsType.Number
                    ? (value.IsTruthy ? "on" : "off")
                    : HandleVisibilityWords[Word(entry, "HandleVisibility", value, HandleVisibilityWords, HandleVisibilityWords, line, col)];
                if (entry.Target is FigureModel)
                {
                    JG.ReselectCurrent();
                }
            });
        // Writable, which is how an object joins a group: MATLAB says it at construction —
        // plot(x, y, 'Parent', g) — and this build says it afterwards, because a 'Parent' the
        // property table understands works for every drawn object at once, where a construction
        // option would have to be taught to each of the drawing verbs one at a time.
        Put(table, "Parent",
            entry => GroupOwning(entry.Target) is { } group
                ? JgsHandleRegistry.For(group) // a member's parent is its group, not the group's axes (open item 137)
                : JgsDetachedComponents.IsHolder(ParentOf(entry.Target))
                ? JgsValue.Array([]) // made with 'Parent', [] and not placed yet (open item 48)
                : ParentOf(entry.Target) is { } parent
                    ? JgsComponentContainers.ValueFor(parent) // inside a custom component, the component (U10)
                    : JgsValue.Array([]),
            (entry, value, line, col) => Reparent(entry, value, line, col));
        Put(table, "Children",
            entry => ChildrenList348(VisibleChildrenOf(entry.Target)), // a column in the MATLAB dialect (open item 348, ADR 0382)
            (entry, value, line, col) => SetChildren(entry, value, line, col));

        // The common callback and interaction block, on every object at once (M71). The callbacks
        // live on the handle entry — script-side state, gone when the object is — and the scalars
        // map onto what the model already tracks for its own interaction layer.
        AddCallbackSlot(table, "ButtonDownFcn",
            static entry => entry.ButtonDownFcn, static (entry, value) => entry.ButtonDownFcn = value);
        AddCallbackSlot(table, "CreateFcn",
            static entry => entry.CreateFcn, static (entry, value) => entry.CreateFcn = value);
        AddCallbackSlot(table, "DeleteFcn",
            static entry => entry.DeleteFcn, static (entry, value) => entry.DeleteFcn = value);
        Put(table, "Interruptible",
            entry => OnOff(entry.Interruptible),
            (entry, value, line, col) => entry.Interruptible = ToOnOff("Interruptible", value, line, col));
        Put(table, "BusyAction",
            entry => JgsValue.Str(entry.BusyActionQueues ? "queue" : "cancel"),
            (entry, value, line, col) => entry.BusyActionQueues =
                JgsBuiltins.StrOf("BusyAction", value, line, col).ToLowerInvariant() switch
                {
                    "queue" => true,
                    "cancel" => false,
                    var word => throw new JgsRuntimeException(line, col,
                        $"BusyAction is 'queue' or 'cancel', not '{word}'."),
                });
        Put(table, "Selected",
            entry => OnOff(entry.Target.IsSelected),
            (entry, value, line, col) => entry.Target.IsSelected = ToOnOff("Selected", value, line, col));
        Put(table, "SelectionHighlight",
            entry => OnOff(entry.Target.SelectionHighlight),
            (entry, value, line, col) =>
                entry.Target.SelectionHighlight = ToOnOff("SelectionHighlight", value, line, col));
        // HitTest is the model's Selectable: both mean "may a click land on this object", read by
        // the same shared hit test the figure window uses.
        Put(table, "HitTest",
            entry => OnOff(entry.Target.Selectable),
            (entry, value, line, col) => entry.Target.Selectable = ToOnOff("HitTest", value, line, col));
        Put(table, "PickableParts",
            entry => JgsValue.Str(entry.PickableParts),
            (entry, value, line, col) => entry.PickableParts =
                JgsBuiltins.StrOf("PickableParts", value, line, col).ToLowerInvariant() switch
                {
                    "visible" => "visible",
                    "all" => "all",
                    "none" => "none",
                    var word => throw new JgsRuntimeException(line, col,
                        $"PickableParts is 'visible', 'all' or 'none', not '{word}'."),
                });
        Put(table, "BeingDeleted", entry => OnOff(entry.Target.BeingDeleted));

        // The right-click menu an object shows, as a handle to a uicontextmenu. 'UIContextMenu' is
        // the spelling MATLAB used before R2020a; scripts still write it, so both name one slot.
        void PutContextMenu(string spelling) => Put(table, spelling,
            entry => entry.ContextMenu is { } menu ? JgsHandleRegistry.For(menu) : JgsValue.Array([]),
            (entry, value, line, col) =>
            {
                if (value.Type == JgsType.Array && value.ArrayLength == 0)
                {
                    entry.ContextMenu = null;
                    return;
                }

                JgsHandleEntry menu = JgsHandleRegistry.Require(value, line, col);
                if (menu.Target is not ContextMenuModel)
                {
                    throw new JgsRuntimeException(line, col,
                        $"{spelling} takes a uicontextmenu handle, and this handle names a {menu.TypeName}.");
                }

                entry.ContextMenu = menu.Target;
            });
        PutContextMenu("ContextMenu");
        PutContextMenu("UIContextMenu");

        // The menus, toolbars and tools of U8: R2025b's names, words and refusals.
        if (typeof(ContextMenuModel).IsAssignableFrom(type))
        {
            AddContextMenuBlock(table);
        }

        if (typeof(MenuItemModel).IsAssignableFrom(type))
        {
            AddMenuBlock(table);
        }

        if (typeof(UiToolbarModel).IsAssignableFrom(type))
        {
            AddUiToolbarBlock(table);
        }

        if (typeof(UiToolModel).IsAssignableFrom(type))
        {
            AddUiToolBlock(type, table);
        }

        // A tree node (U9): fifteen names and no rectangle.
        if (typeof(UiTreeNodeModel).IsAssignableFrom(type))
        {
            AddTreeNodeBlock(table);
        }

        if (typeof(UiObject).IsAssignableFrom(type))
        {
            AddUiObjectBlock(type, table);
        }

        if (typeof(UiTableModel).IsAssignableFrom(type))
        {
            AddUiTableBlock(table);
        }

        if (typeof(UiTabGroupModel).IsAssignableFrom(type))
        {
            AddUiTabGroupBlock(table);
        }

        if (typeof(UiTabModel).IsAssignableFrom(type))
        {
            AddUiTabBlock(table);
        }

        if (typeof(UiPanelModel).IsAssignableFrom(type))
        {
            AddUiPanelBlock(table);
        }

        if (typeof(UiButtonGroupModel).IsAssignableFrom(type))
        {
            AddUiButtonGroupBlock(table);
        }

        if (typeof(UiProgressIndicatorModel).IsAssignableFrom(type))
        {
            AddUiProgressIndicatorBlock(table);
        }

        if (typeof(UiControlModel).IsAssignableFrom(type))
        {
            AddUiControlBlock(table);
        }

        // A table is a component with a classic control's units and fonts: its block is its own.
        if ((typeof(UiComponentModel).IsAssignableFrom(type) && !typeof(UiTableModel).IsAssignableFrom(type))
            || typeof(UiGridLayoutModel).IsAssignableFrom(type))
        {
            AddUiComponentBlock(type, table);
        }

        if (typeof(UiObject).IsAssignableFrom(type))
        {
            AddComponentOptions(type, table);
        }

        if (typeof(JgsGraphicsGroup).IsAssignableFrom(type))
        {
            Put(table, "Matrix",
                entry => JgsBuiltins.MatrixToRows(((JgsGraphicsGroup)entry.Target).Matrix),
                (entry, value, line, col) =>
                {
                    var group = (JgsGraphicsGroup)entry.Target;
                    if (!group.Transforms)
                    {
                        throw new JgsRuntimeException(line, col,
                            "A plain group has no matrix; use hgtransform for one that moves its members.");
                    }

                    group.SetMatrix(JgsBuiltins.TransformMatrix("hgtransform", value, line, col));
                });

            // Hiding a group hides what is in it, which is most of what a group is for. The group's
            // Visible is its own: a member keeps its own and is not drawn while a group around it is
            // hidden, as in R2025b (open item 296, probe p296).
            Put(table, "Visible",
                entry => OnOff(entry.Target.Visible),
                (entry, value, line, col) => entry.Target.Visible = ToOnOff("Visible", value, line, col));

            // The words a legend row standing for the group shows (open item 313).
            Put(table, "DisplayName",
                entry => JgsValue.Str(((JgsGraphicsGroup)entry.Target).DisplayName),
                (entry, value, line, col) => ((JgsGraphicsGroup)entry.Target).DisplayName = JgsBuiltins.StrOf("DisplayName", value, line, col));
        }

        if (typeof(JgsGraphicsRoot).IsAssignableFrom(type))
        {
            // A rectangle of four numbers is not something the reflection bridge carries, and the
            // root has nothing but rectangles — so its whole surface is curated.
            AddRootBlock(table);
        }

        if (typeof(PlotObject).IsAssignableFrom(type))
        {
            // DisplayName is the legend text in MATLAB and the browser label here; a script naming a
            // series means both, which is why this one is not left to reflection.
            // In a MATLAB legend an unnamed series reads the name the legend gives it (open item 109).
            Put(table, "DisplayName",
                entry =>
                {
                    var plot = (PlotObject)entry.Target;
                    if (JgsRunningDialect.ThreadIsMatlab && plot.Axes is { Legend.NamesUnnamed: true } axes)
                    {
                        JgsBuiltins.RefreshLegend(axes.Legend);
                    }

                    return JgsValue.Str(plot.DisplayName);
                },
                (entry, value, line, col) => JgsBuiltins.SetDisplayName(
                    (PlotObject)entry.Target, JgsBuiltins.StrOf("DisplayName", value, line, col)));

            AddPlotWave(type, table);
        }

        if (typeof(XYPlot).IsAssignableFrom(type))
        {
            // M60: these could be read and not written, which is the sixth time this file has
            // carried half of a property — and the one that costs most, because moving a series by
            // writing its data is the ordinary way to redraw one without drawing it again. Writing
            // either coordinate keeps the other, since a series is set as a pair.
            Put(table, "XData",
                entry => SeriesRow((XYPlot)entry.Target, x: true),
                (entry, value, line, col) => SetSeriesData(entry, value, x: true, line, col));
            Put(table, "YData",
                entry => SeriesRow((XYPlot)entry.Target, x: false),
                (entry, value, line, col) => SetSeriesData(entry, value, x: false, line, col));
        }

        if (typeof(LinePlot).IsAssignableFrom(type))
        {
            Put(table, "Color",
                entry => ColorRow(JgsBuiltins.ResolveSeriesColor((LinePlot)entry.Target)),
                (entry, value, line, col) =>
                {
                    ((LinePlot)entry.Target).Color = JgsBuiltins.OptionColor(value, line, col, "line");
                    NoteLineColorWritten380(entry.Target); // open item 380, ADR 0419
                });
            Put(table, "LineStyle",
                entry => JgsValue.Str(JgsBuiltins.DashWord(((LinePlot)entry.Target).DashStyle)),
                (entry, value, line, col) =>
                {
                    var plot = (LinePlot)entry.Target;
                    plot.DashStyle = JgsBuiltins.ParseDashWord(
                        JgsBuiltins.StrOf("LineStyle", value, line, col), plot.DashStyle);
                });
            Put(table, "Marker",
                entry => JgsValue.Str(JgsBuiltins.MarkerWord(((LinePlot)entry.Target).Marker)),
                (entry, value, line, col) =>
                {
                    var plot = (LinePlot)entry.Target;
                    plot.Marker = JgsBuiltins.ParseMarkerWord(
                        JgsBuiltins.StrOf("Marker", value, line, col), plot.Marker);
                });
        }

        if (typeof(ScatterPlot).IsAssignableFrom(type))
        {
            // The cloud's colour, a JGraph name beside MATLAB's: what scatter's colour argument wrote.
            Put(table, "Color",
                entry => ColorRow(((ScatterPlot)entry.Target).DataColor ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target)),
                (entry, value, line, col) =>
                    ((ScatterPlot)entry.Target).DataColor = JgsBuiltins.OptionColor(value, line, col, "scatter"));

            // The per-point channels are plain arrays, which reflection does not carry, and the five
            // names MATLAB spells differently than the model does. A bubble chart is a scatter with
            // sizes here exactly as it is in MATLAB, so it answers to all of them.
            Put(table, "SizeData",
                entry => Row([.. ((ScatterPlot)entry.Target).SizeData ?? []]),
                (entry, value, line, col) => ((ScatterPlot)entry.Target).SizeData =
                    JgsBuiltins.ToDoubles("SizeData", value, line, col));
            Put(table, "ColorData",
                entry => Row([.. ((ScatterPlot)entry.Target).ColorData ?? []]),
                (entry, value, line, col) => ((ScatterPlot)entry.Target).ColorData =
                    JgsBuiltins.ToDoubles("ColorData", value, line, col));

            // CData is what MATLAB calls the colour channel, and what scatter's own colour argument
            // writes: a value per point, or the one colour the cloud is drawn in — the series colour
            // until one is given, as R2025b answers (open item 101).
            // As written while the chart is drawn from it, a colour per point included (open item 107).
            Put(table, "CData",
                entry => ((ScatterPlot)entry.Target) is var plot
                    ? JgsBuiltins.MarkerCDataValue(plot.WrittenColorData, plot.PointColors, plot.ColorData,
                        plot.DataColor ?? JgsBuiltins.PaletteColorFor(plot))
                    : JgsValue.Null,
                (entry, value, line, col) => JgsBuiltins.MarkerCData("scatter", (ScatterPlot)entry.Target, value, line, col, strict: false));
            Put(table, "Marker",
                entry => JgsValue.Str(JgsBuiltins.MarkerWord(((ScatterPlot)entry.Target).Marker)),
                (entry, value, line, col) =>
                {
                    var plot = (ScatterPlot)entry.Target;
                    plot.Marker = JgsBuiltins.ParseMarkerWord(
                        JgsBuiltins.StrOf("Marker", value, line, col), plot.Marker);
                });

            // R2025b's words: an edge follows the data ('flat') until it is given a colour or 'none',
            // and an interior is open ('none') until it is given a colour or 'flat'.
            Put(table, "MarkerFaceColor",
                entry => ((ScatterPlot)entry.Target) switch
                {
                    { FillFollowsData: true } => JgsValue.Str("flat"),
                    { Fill: { } fill } => ColorRow(fill),
                    _ => JgsValue.Str("none"),
                },
                (entry, value, line, col) => JgsBuiltins.MarkerFace("scatter", (ScatterPlot)entry.Target, value, line, col));
            Put(table, "MarkerEdgeColor",
                entry => ((ScatterPlot)entry.Target).Color is { } edge ? ColorRow(edge) : JgsValue.Str("flat"),
                (entry, value, line, col) => JgsBuiltins.MarkerEdge("scatter", (ScatterPlot)entry.Target, value, line, col));

            // The two transparencies, kept as written rather than in a colour's alpha byte (open item 102).
            Put(table, "MarkerFaceAlpha",
                entry => MarkerAlphaValue(((ScatterPlot)entry.Target).FaceAlpha),
                (entry, value, line, col) => ((ScatterPlot)entry.Target).FaceAlpha =
                    JgsBuiltins.MarkerAlpha("MarkerFaceAlpha", value, line, col, JgsBuiltins.MarkerClass((PlotObject)entry.Target)));
            Put(table, "MarkerEdgeAlpha",
                entry => MarkerAlphaValue(((ScatterPlot)entry.Target).EdgeAlpha),
                (entry, value, line, col) => ((ScatterPlot)entry.Target).EdgeAlpha =
                    JgsBuiltins.MarkerAlpha("MarkerEdgeAlpha", value, line, col, JgsBuiltins.MarkerClass((PlotObject)entry.Target)));

            Put(table, "LineWidth",
                entry => JgsValue.Number(((ScatterPlot)entry.Target).EdgeWidth),
                (entry, value, line, col) => ((ScatterPlot)entry.Target).EdgeWidth =
                    JgsBuiltins.NumOf("LineWidth", value, line, col));

            // The diameters the chart actually drew, which is what a script wants to check and cannot
            // work out from SizeData without repeating the scale by hand.
            Put(table, "BubbleDiameters", entry => Row(
                [.. Enumerable.Range(0, ((ScatterPlot)entry.Target).SizeData?.Count ?? 0)
                    .Select(((ScatterPlot)entry.Target).DiameterAt)]));

            // How far the spread moved each marker. MATLAB has no name for this — it says only how
            // wide the spread may be — but the offsets are the one part of a swarm chart a script
            // cannot work out for itself, and reading them is how it checks the chart it asked for.
            Put(table, "XJitterOffsets", entry => Row([.. ((ScatterPlot)entry.Target).XOffsets]));
            Put(table, "YJitterOffsets", entry => Row([.. ((ScatterPlot)entry.Target).YOffsets]));
        }

        if (typeof(PatchPlot).IsAssignableFrom(type))
        {
            // M58: a patch's vertices were unreachable, which fimplicit3 makes worth having — the
            // surface it draws is the whole answer, and a script can only check it by reading the
            // vertices back. Faces are answered the way a script wrote them, counting from one.
            // R2025b's shapes (open item 114, probe_114): one face is a column, several faces of one
            // size a column per face, a flat patch's ZData is empty, and each is written as R2025b
            // takes it: a vector makes one face over as many vertices as every coordinate has, a
            // matrix a face per column, and a longer coordinate grows the vertex list.
            Put(table, "XData", entry => PatchCoordinates(PatchOf(entry), 0),
                (entry, value, line, col) => WritePatchCoordinates(entry, value, 0, line, col));
            Put(table, "YData", entry => PatchCoordinates(PatchOf(entry), 1),
                (entry, value, line, col) => WritePatchCoordinates(entry, value, 1, line, col));
            Put(table, "ZData", entry => PatchCoordinates(PatchOf(entry), 2),
                (entry, value, line, col) => WritePatchCoordinates(entry, value, 2, line, col));
            Put(table, "Faces", entry => FaceTable(PatchOf(entry)), WritePatchFaces);

            // M59: 'Vertices' is the other half of the pair a script writes a patch with, and it was
            // missing while 'Faces' answered — so `patch('Faces', F, 'Vertices', V)` could be read
            // back only halfway. It is the table the verb was handed: n-by-2 for a flat patch, n-by-3
            // for one in space (open item 114).
            Put(table, "Vertices", entry => VertexTable(PatchOf(entry)), WritePatchVertices);

            // A number, or 'flat' or 'interp' to take the opacity from FaceVertexAlphaData, refused
            // as R2025b's patch refuses (open item 107).
            AddPatchAlpha(table, "FaceAlpha",
                patch => (patch.FaceAlpha, patch.FaceAlphaSource),
                (patch, alpha, source) =>
                {
                    patch.FaceAlpha = alpha;
                    patch.FaceAlphaSource = source;
                });
            AddPatchAlpha(table, "EdgeAlpha",
                patch => (patch.EdgeAlpha, patch.EdgeAlphaSource),
                (patch, alpha, source) =>
                {
                    patch.EdgeAlpha = alpha;
                    patch.EdgeAlphaSource = source;
                });
        }

        if (typeof(SurfacePlot).IsAssignableFrom(type))
        {
            // M58: a surface's readings were unreachable, which a function plotter makes worth having
            // — the only way to check where fsurf looked is to ask the surface it drew. A surface over
            // a rectangular grid answers with its two vectors; a parametric one with its two grids,
            // which is what MATLAB always answers with.
            // Writable since M78, because XDataMode has nothing to release without it: a surface that
            // could report whether its positions were counted out but not be given real ones would be
            // answering a question a script cannot act on. A parametric grid keeps its read-only
            // answer — its positions are a pair of matrices and replacing one alone is not a move.
            // A meshgrid pair reads back as the two matrices it was given (open item 314, ADR 0361).
            Put(table, "XData",
                entry => ((SurfacePlot)entry.Target).XGrid is { } grid
                    ? Grid(grid)
                    : ((SurfacePlot)entry.Target).XReadsAsGrid
                        ? SpreadRuler((SurfacePlot)entry.Target, alongX: true)
                        : Row(((SurfacePlot)entry.Target).X),
                (entry, value, line, col) => WriteSurfaceRuler(entry, value, line, col, alongX: true));
            Put(table, "YData",
                entry => ((SurfacePlot)entry.Target).YGrid is { } grid
                    ? Grid(grid)
                    : ((SurfacePlot)entry.Target).YReadsAsGrid
                        ? SpreadRuler((SurfacePlot)entry.Target, alongX: false)
                    : ((SurfacePlot)entry.Target).YColumn
                        ? JgsMatrix.FromColumnMajor(((SurfacePlot)entry.Target).Y, ((SurfacePlot)entry.Target).Y.Length, 1)
                        : Row(((SurfacePlot)entry.Target).Y),
                (entry, value, line, col) => WriteSurfaceRuler(entry, value, line, col, alongX: false));
            // Writable since M108: a surface whose heights could be read but not replaced left
            // set(h, 'ZData', Z) — the animation idiom — with nothing to write to, so a morphing
            // surface had to be drawn again from scratch every frame.
            Put(table, "ZData",
                entry => Grid(((SurfacePlot)entry.Target).Z),
                WriteSurfaceHeights);
            AddSurfaceBlock(table);

            // A surface's two colours are the one place where an absent colour does not mean 'none':
            // null there means 'take it from the colormap', which MATLAB spells 'flat'. Whether the
            // faces or the edges are drawn at all is the style, so that is what 'none' writes and
            // what it is read back from — set(s, 'FaceColor', 'none') on a surf turns it into a mesh
            // and set(s, 'EdgeColor', 'none') turns a surf into a filled sheet, which is exactly the
            // pair of things those two lines mean in MATLAB. Giving either one a real colour brings
            // its half back, so the round trip closes.
            AddSurfaceColor(table, "FaceColor",
                surface => surface.FaceColor,
                (surface, colour) => surface.FaceColor = colour,
                SurfaceStyle.Wireframe);
            AddSurfaceColor(table, "EdgeColor",
                surface => surface.EdgeColor,
                (surface, colour) => surface.EdgeColor = colour,
                SurfaceStyle.Filled,
                (surface, colormapped) => surface.ColormapEdges = colormapped);

            AddSurfaceAlphaData(table);
        }

        if (typeof(ImagePlot).IsAssignableFrom(type))
        {
            AddImageAlphaData(table);
            AddImageBlock(table);
        }

        if (typeof(ContourPlot).IsAssignableFrom(type))
        {
            // Writable since open item 113: R2025b redraws a contour whose ZData is replaced, and
            // counts its positions out again when they were counted in the first place.
            Put(table, "XData",
                entry => Row(((ContourPlot)entry.Target).X),
                (entry, value, line, col) =>
                {
                    var map = (ContourPlot)entry.Target;
                    double[] x = JgsBuiltins.ToDoubles("XData", value, line, col);
                    if (x.Length != map.Z.GetLength(1))
                    {
                        throw new JgsRuntimeException(line, col,
                            $"XData needs one value per column of ZData ({map.Z.GetLength(1)}), but got {x.Length}.");
                    }

                    map.SetData(x, map.Y, map.Z);
                    map.XImplied = false;
                });
            Put(table, "YData",
                entry => Row(((ContourPlot)entry.Target).Y),
                (entry, value, line, col) =>
                {
                    var map = (ContourPlot)entry.Target;
                    double[] y = JgsBuiltins.ToDoubles("YData", value, line, col);
                    if (y.Length != map.Z.GetLength(0))
                    {
                        throw new JgsRuntimeException(line, col,
                            $"YData needs one value per row of ZData ({map.Z.GetLength(0)}), but got {y.Length}.");
                    }

                    map.SetData(map.X, y, map.Z);
                    map.YImplied = false;
                });
            Put(table, "ZData",
                entry => Grid(((ContourPlot)entry.Target).Z),
                (entry, value, line, col) =>
                {
                    var map = (ContourPlot)entry.Target;
                    double[,] z = JgsBuiltins.Matrix("ZData", [value], 0, line, col);
                    double[] x = map.XImplied || map.X.Length != z.GetLength(1) ? Counted(z.GetLength(1)) : map.X;
                    double[] y = map.YImplied || map.Y.Length != z.GetLength(0) ? Counted(z.GetLength(0)) : map.Y;
                    if ((!map.XImplied && x.Length != map.X.Length) || (!map.YImplied && y.Length != map.Y.Length))
                    {
                        throw new JgsRuntimeException(line, col,
                            $"ZData is {z.GetLength(0)}x{z.GetLength(1)} but the grid is {map.Y.Length}x{map.X.Length}; write XData and YData first.");
                    }

                    map.SetData(x, y, z);
                });
            AddContourBlock(table);
        }

        if (typeof(Line3DPlot).IsAssignableFrom(type))
        {
            // M58: a line in space kept its three coordinates unreachable, so `get(h, 'ZData')` on a
            // plot3 handle named a property the object did not answer to while the same call on a
            // plot handle did. Reflection does not carry them because they are plain arrays behind
            // a SetData that takes all three at once; writing one keeps the other two.
            Put(table, "XData",
                entry => Row([.. ((Line3DPlot)entry.Target).X]),
                (entry, value, line, col) => SetLine3Data(entry, value, 0, line, col));
            Put(table, "YData",
                entry => Row([.. ((Line3DPlot)entry.Target).Y]),
                (entry, value, line, col) => SetLine3Data(entry, value, 1, line, col));
            Put(table, "ZData",
                entry => Row([.. ((Line3DPlot)entry.Target).Z]),
                (entry, value, line, col) => SetLine3Data(entry, value, 2, line, col));
        }

        if (typeof(Scatter3DPlot).IsAssignableFrom(type))
        {
            // A marker chart in space keeps its three coordinates as plain arrays, which reflection
            // does not carry; writing one of them redraws the cloud against the other two.
            Put(table, "XData",
                entry => Row([.. ((Scatter3DPlot)entry.Target).X]),
                (entry, value, line, col) => SetScatter3Data(entry, value, 0, line, col));
            Put(table, "YData",
                entry => Row([.. ((Scatter3DPlot)entry.Target).Y]),
                (entry, value, line, col) => SetScatter3Data(entry, value, 1, line, col));
            Put(table, "ZData",
                entry => Row([.. ((Scatter3DPlot)entry.Target).Z]),
                (entry, value, line, col) => SetScatter3Data(entry, value, 2, line, col));

            Put(table, "SizeData",
                entry => Row([.. ((Scatter3DPlot)entry.Target).SizeData ?? []]),
                (entry, value, line, col) => ((Scatter3DPlot)entry.Target).SizeData =
                    JgsBuiltins.ToDoubles("SizeData", value, line, col));
            // CData is a value per point or the cloud's one colour, the series colour until one is
            // given; the edges follow it, and the interiors too once filled (open item 101).
            Put(table, "CData",
                entry => ((Scatter3DPlot)entry.Target) is var cloud
                    ? JgsBuiltins.MarkerCDataValue(cloud.WrittenColorData, cloud.PointColors, cloud.ColorData,
                        cloud.Color ?? JgsBuiltins.PaletteColorFor(cloud))
                    : JgsValue.Null,
                (entry, value, line, col) => JgsBuiltins.MarkerCData("scatter3", (Scatter3DPlot)entry.Target, value, line, col, strict: false));
            AddNullableMode(table, "CDataMode",
                entry => ((Scatter3DPlot)entry.Target) is { ColorData: not null } or { Color: not null } or { PointColors: not null },
                entry => ((Scatter3DPlot)entry.Target).Color ??= JgsBuiltins.PaletteColorFor((PlotObject)entry.Target),
                entry =>
                {
                    var cloud = (Scatter3DPlot)entry.Target;
                    cloud.ColorData = null;
                    cloud.PointColors = null;
                    cloud.Color = null;
                });
            Put(table, "Marker",
                entry => JgsValue.Str(JgsBuiltins.MarkerWord(((Scatter3DPlot)entry.Target).Marker)),
                (entry, value, line, col) =>
                {
                    var cloud = (Scatter3DPlot)entry.Target;
                    cloud.Marker = JgsBuiltins.ParseMarkerWord(JgsBuiltins.StrOf("Marker", value, line, col), cloud.Marker);
                });
            // The 2-D chart's words and alphas (open item 107): an edge follows the data ('flat') until
            // it is given a colour or 'none'; an interior is open until given a colour or 'flat'.
            Put(table, "MarkerEdgeColor",
                entry => ((Scatter3DPlot)entry.Target).EdgeColor is { } edge ? ColorRow(edge) : JgsValue.Str("flat"),
                (entry, value, line, col) => JgsBuiltins.MarkerEdge("scatter3", (Scatter3DPlot)entry.Target, value, line, col));
            Put(table, "MarkerFaceColor",
                entry => ((Scatter3DPlot)entry.Target) switch
                {
                    { Filled: true } => JgsValue.Str("flat"),
                    { FaceColor: { } face } => ColorRow(face),
                    _ => JgsValue.Str("none"),
                },
                (entry, value, line, col) => JgsBuiltins.MarkerFace("scatter3", (Scatter3DPlot)entry.Target, value, line, col));
            Put(table, "MarkerFaceAlpha",
                entry => MarkerAlphaValue(((Scatter3DPlot)entry.Target).FaceAlpha),
                (entry, value, line, col) => ((Scatter3DPlot)entry.Target).FaceAlpha =
                    JgsBuiltins.MarkerAlpha("MarkerFaceAlpha", value, line, col, JgsBuiltins.MarkerClass((PlotObject)entry.Target)));
            Put(table, "MarkerEdgeAlpha",
                entry => MarkerAlphaValue(((Scatter3DPlot)entry.Target).EdgeAlpha),
                (entry, value, line, col) => ((Scatter3DPlot)entry.Target).EdgeAlpha =
                    JgsBuiltins.MarkerAlpha("MarkerEdgeAlpha", value, line, col, JgsBuiltins.MarkerClass((PlotObject)entry.Target)));
            Put(table, "BubbleDiameters", entry => Row(
                [.. Enumerable.Range(0, ((Scatter3DPlot)entry.Target).SizeData?.Count ?? 0)
                    .Select(((Scatter3DPlot)entry.Target).DiameterAt)]));

            Put(table, "XJitterOffsets", entry => Row([.. ((Scatter3DPlot)entry.Target).XOffsets]));
            Put(table, "YJitterOffsets", entry => Row([.. ((Scatter3DPlot)entry.Target).YOffsets]));
            Put(table, "ZJitterOffsets", entry => Row([.. ((Scatter3DPlot)entry.Target).ZOffsets]));
        }

        if (typeof(BubbleLegendModel).IsAssignableFrom(type))
        {
            // Location is MATLAB's name for which corner it sits in; the fractional placement behind
            // it is reached the same way the legend's is, which is to say by dragging or by Position.
            Put(table, "Location",
                entry => JgsValue.Str(JgsBuiltins.LegendLocationWord(((BubbleLegendModel)entry.Target).Position)),
                (entry, value, line, col) => ((BubbleLegendModel)entry.Target).Position =
                    JgsBuiltins.ParseLegendLocation(JgsBuiltins.StrOf("Location", value, line, col), line, col));
            Put(table, "Box",
                entry => OnOff(((BubbleLegendModel)entry.Target).ShowBorder),
                (entry, value, line, col) => ((BubbleLegendModel)entry.Target).ShowBorder =
                    ToOnOff("Box", value, line, col));
            Put(table, "FontSize",
                entry => JgsValue.Number(((BubbleLegendModel)entry.Target).TextStyle.FontSize),
                (entry, value, line, col) =>
                {
                    var model = (BubbleLegendModel)entry.Target;
                    model.TextStyle = model.TextStyle.WithSize(JgsBuiltins.NumOf("FontSize", value, line, col));
                });

            // What the legend says it is showing — the values under its bubbles, at the scale of the
            // axes it belongs to.
            Put(table, "BubbleValues", entry => Row(
                [.. ((BubbleLegendModel)entry.Target).ValuesFor(
                    (entry.Target.Parent as AxesModel)?.BubbleScale
                        ?? new BubbleScale(DataRange.Unit, BubbleScale.DefaultSizeRange))]));
            AddBubbleLegendBlock(table);
        }

        if (typeof(BarPlot).IsAssignableFrom(type))
        {
            AddSameColor(table, "Color", "FaceColor",
                entry => ((BarPlot)entry.Target).FillColor ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target),
                (entry, color) => ((BarPlot)entry.Target).FillColor = color,
                "bar");

            // The four bar properties this build spells differently than MATLAB does. Everything
            // else — FaceAlpha, Horizontal, EdgeColor — already reads under MATLAB's own name.
            Put(table, "LineWidth",
                entry => JgsValue.Number(((BarPlot)entry.Target).EdgeWidth),
                (entry, value, line, col) => ((BarPlot)entry.Target).EdgeWidth =
                    JgsBuiltins.NumOf("LineWidth", value, line, col));
            Put(table, "BarWidth",
                entry => JgsValue.Number(((BarPlot)entry.Target).BarWidthFraction),
                (entry, value, line, col) => ((BarPlot)entry.Target).BarWidthFraction =
                    JgsBuiltins.NumOf("BarWidth", value, line, col));
            Put(table, "BaseValue",
                entry => JgsValue.Number(((BarPlot)entry.Target).Baseline),
                (entry, value, line, col) => ((BarPlot)entry.Target).Baseline =
                    JgsBuiltins.NumOf("BaseValue", value, line, col));
            Put(table, "LineStyle",
                entry => JgsValue.Str(JgsBuiltins.DashWord(((BarPlot)entry.Target).Dash)),
                (entry, value, line, col) =>
                {
                    var plot = (BarPlot)entry.Target;
                    plot.Dash = JgsBuiltins.ParseDashWord(
                        JgsBuiltins.StrOf("LineStyle", value, line, col), plot.Dash);
                });

            // Refused out of range as R2025b refuses it, where the model would quietly clamp (item 107).
            Put(table, "FaceAlpha",
                entry => JgsValue.Number(((BarPlot)entry.Target).FaceAlpha),
                (entry, value, line, col) => ((BarPlot)entry.Target).FaceAlpha =
                    JgsBuiltins.CheckedAlpha("FaceAlpha", "Bar", value, JgsBuiltins.AlphaRefusal.Datatypes, line, col));
            Put(table, "EdgeAlpha",
                entry => JgsValue.Number(((BarPlot)entry.Target).EdgeAlpha),
                (entry, value, line, col) => ((BarPlot)entry.Target).EdgeAlpha =
                    JgsBuiltins.CheckedAlpha("EdgeAlpha", "Bar", value, JgsBuiltins.AlphaRefusal.Datatypes, line, col));
        }

        if (typeof(AreaPlot).IsAssignableFrom(type))
        {
            // Everything else an area has — FaceAlpha, BaseValue, ShowBaseLine — is already
            // reachable by reflection under the name MATLAB uses. Only the dash pattern is
            // spelled differently here than there (FaceColor is served in the M77 block, where an
            // unchosen fill learned to answer with the colour it is drawn in rather than 'none').
            Put(table, "LineStyle",
                entry => JgsValue.Str(JgsBuiltins.DashWord(((AreaPlot)entry.Target).Dash)),
                (entry, value, line, col) =>
                {
                    var plot = (AreaPlot)entry.Target;
                    plot.Dash = JgsBuiltins.ParseDashWord(
                        JgsBuiltins.StrOf("LineStyle", value, line, col), plot.Dash);
                });
        }

        if (typeof(PiePlot).IsAssignableFrom(type))
        {
            // A pie has no X and no Y, so the four things a script asks it about are the values it
            // was given, how far each wedge is pushed out, what is written beside them, and the
            // colours they came from. None of the four is a type reflection can carry.
            Put(table, "Values",
                entry => Row(((PiePlot)entry.Target).Values),
                (entry, value, line, col) => ((PiePlot)entry.Target).Values =
                    JgsBuiltins.ToDoubles("Values", value, line, col));
            Put(table, "Explode",
                entry => Row(((PiePlot)entry.Target).Explode ?? []),
                (entry, value, line, col) => ((PiePlot)entry.Target).Explode =
                    JgsBuiltins.ToDoubles("Explode", value, line, col));
            Put(table, "Labels",
                entry => JgsValue.Cell(Array.ConvertAll(WrittenLabels((PiePlot)entry.Target), JgsValue.Str)),
                (entry, value, line, col) => ((PiePlot)entry.Target).Labels =
                    TextRows("Labels", value, line, col));
            Put(table, "Colormap",
                entry => ValueBridge.ToValue(((PiePlot)entry.Target).Colormap),
                (entry, value, line, col) => ((PiePlot)entry.Target).Colormap =
                    (Colormap)ValueBridge.FromValue(typeof(Colormap), "Colormap", value, line, col)!);

            // MATLAB has no pie class: a pie is patches, and a script reaches a wedge through the
            // patch properties. Since M79 the wedges are one, so the whole block serves them.
            AddPieShapeBlock(table);
        }

        if (typeof(Pie3DPlot).IsAssignableFrom(type))
        {
            // The same four a flat pie answers with — none of them a type reflection can carry — and
            // the labels read back as what is written rather than as what was set, so an unlabelled
            // pie answers with its percentages.
            Put(table, "Values",
                entry => Row(((Pie3DPlot)entry.Target).Values),
                (entry, value, line, col) => ((Pie3DPlot)entry.Target).Values =
                    JgsBuiltins.ToDoubles("Values", value, line, col));
            Put(table, "Explode",
                entry => Row(((Pie3DPlot)entry.Target).Explode ?? []),
                (entry, value, line, col) => ((Pie3DPlot)entry.Target).Explode =
                    JgsBuiltins.ToDoubles("Explode", value, line, col));
            Put(table, "Labels",
                entry => JgsValue.Cell(Array.ConvertAll(
                    WrittenLabels((Pie3DPlot)entry.Target), JgsValue.Str)),
                (entry, value, line, col) => ((Pie3DPlot)entry.Target).Labels =
                    TextRows("Labels", value, line, col));
            Put(table, "Colormap",
                entry => ValueBridge.ToValue(((Pie3DPlot)entry.Target).Colormap),
                (entry, value, line, col) => ((Pie3DPlot)entry.Target).Colormap =
                    (Colormap)ValueBridge.FromValue(typeof(Colormap), "Colormap", value, line, col)!);
        }

        if (typeof(StemPlot).IsAssignableFrom(type))
        {
            // A stem left to the axes' ColorOrder reads the colour it is drawn in, as a bar's face
            // does, rather than the model's empty 'none' (open item 93).
            Put(table, "Color",
                entry => ColorRow(((StemPlot)entry.Target).Color ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target)),
                (entry, value, line, col) =>
                    ((StemPlot)entry.Target).Color = JgsBuiltins.OptionColor(value, line, col, "stem"));

            // MATLAB's stem calls the floor BaseValue and the model calls it Baseline. Both names
            // answer, rather than one of them being a near miss a script has to discover.
            Put(table, "BaseValue",
                entry => JgsValue.Number(((StemPlot)entry.Target).Baseline),
                (entry, value, line, col) => ((StemPlot)entry.Target).Baseline =
                    JgsBuiltins.NumOf("BaseValue", value, line, col));
        }

        if (typeof(Stem3DPlot).IsAssignableFrom(type))
        {
            Put(table, "BaseValue",
                entry => JgsValue.Number(((Stem3DPlot)entry.Target).Baseline),
                (entry, value, line, col) => ((Stem3DPlot)entry.Target).Baseline =
                    JgsBuiltins.NumOf("BaseValue", value, line, col));

            // A spatial stem carries its three coordinate arrays rather than a series, so the three
            // names a script reads them by have to be spelled out — and the dash pattern, which the
            // model calls a DashStyle and MATLAB calls a LineStyle.
            Put(table, "XData", entry => Row([.. ((Stem3DPlot)entry.Target).X]));
            Put(table, "YData", entry => Row([.. ((Stem3DPlot)entry.Target).Y]));
            Put(table, "ZData", entry => Row([.. ((Stem3DPlot)entry.Target).Z]));
            Put(table, "LineStyle",
                entry => JgsValue.Str(JgsBuiltins.DashWord(((Stem3DPlot)entry.Target).DashStyle)),
                (entry, value, line, col) =>
                {
                    var plot = (Stem3DPlot)entry.Target;
                    plot.DashStyle = JgsBuiltins.ParseDashWord(
                        JgsBuiltins.StrOf("LineStyle", value, line, col), plot.DashStyle);
                });
        }

        if (typeof(Bar3DPlot).IsAssignableFrom(type))
        {
            // The heights are a matrix, which is the one shape reflection cannot carry, and the row
            // positions answer with the counting numbers a bare bar3 stood the rows on rather than
            // with nothing — the same "say what was drawn" rule the contour's LevelList follows.
            Put(table, "ZData",
                entry => Grid(((Bar3DPlot)entry.Target).ZData),
                (entry, value, line, col) => ((Bar3DPlot)entry.Target).ZData =
                    JgsBuiltins.Matrix("ZData", [value], 0, line, col));
            Put(table, "YData",
                entry => Row(RowPositionsOf((Bar3DPlot)entry.Target)),
                (entry, value, line, col) => ((Bar3DPlot)entry.Target).RowPositions =
                    JgsBuiltins.ToDoubles("YData", value, line, col));
            Put(table, "Colormap",
                entry => ValueBridge.ToValue(((Bar3DPlot)entry.Target).Colormap),
                (entry, value, line, col) => ((Bar3DPlot)entry.Target).Colormap =
                    (Colormap)ValueBridge.FromValue(typeof(Colormap), "Colormap", value, line, col)!);
        }

        if (typeof(PolarHistogramPlot).IsAssignableFrom(type))
        {
            // The three arrays a polar histogram is made of. Writing any one of them re-counts or
            // re-cuts the others, which is the model's business — all this layer does is make sure
            // the names a call accepts are names a handle answers to.
            Put(table, "Data",
                entry => Row(((PolarHistogramPlot)entry.Target).Data),
                (entry, value, line, col) => ((PolarHistogramPlot)entry.Target).Data =
                    JgsBuiltins.ToDoubles("Data", value, line, col));
            Put(table, "BinEdges",
                entry => Row(((PolarHistogramPlot)entry.Target).BinEdges),
                (entry, value, line, col) => ((PolarHistogramPlot)entry.Target).BinEdges =
                    JgsBuiltins.ToDoubles("BinEdges", value, line, col));
            Put(table, "BinCounts",
                entry => Row(((PolarHistogramPlot)entry.Target).BinCounts),
                (entry, value, line, col) => ((PolarHistogramPlot)entry.Target).BinCounts =
                    JgsBuiltins.ToDoubles("BinCounts", value, line, col));
            Put(table, "BinLimits",
                entry => Row(((PolarHistogramPlot)entry.Target).BinLimits),
                (entry, value, line, col) => ((PolarHistogramPlot)entry.Target).BinLimits =
                    JgsBuiltins.ToDoubles("BinLimits", value, line, col));

            // What is drawn, as opposed to what was counted: the same numbers only while the
            // normalization is 'count'.
            Put(table, "Values", entry => Row(((PolarHistogramPlot)entry.Target).BinHeights));
        }

        if (typeof(QuiverPlot).IsAssignableFrom(type))
        {
            // The six arrays an arrow field is made of. The model hides them from the inspector — a
            // column of numbers is not a property row — so reflection cannot find them, and a script
            // that drew a compass or a feather has nothing else to ask about what it drew.
            for (int slot = 0; slot < ArrowFieldNames.Length; slot++)
            {
                int which = slot;
                Put(table, ArrowFieldNames[which],
                    entry => Row(ArrowField((QuiverPlot)entry.Target, which)),
                    (entry, value, line, col) => SetArrowField(entry, value, line, col, which));
            }

            AddQuiverBlock(table);
        }

        if (typeof(HeatmapPlot).IsAssignableFrom(type))
        {
            Put(table, "ColorData",
                entry => Grid(((HeatmapPlot)entry.Target).ColorData),
                (entry, value, line, col) =>
                {
                    var plot = (HeatmapPlot)entry.Target;
                    plot.ColorData = JgsBuiltins.HeatmapGrid(value, line, col);

                    // The rulers name one cell each, so a grid of a different size renames them.
                    plot.Axes?.LabelCells(plot);
                });
            Put(table, "XData",
                entry => Words(((HeatmapPlot)entry.Target).ColumnLabels()), // a column in R2025b (open item 120)
                (entry, value, line, col) => Rename(entry, value, line, col, x: true));
            Put(table, "YData",
                entry => Words(((HeatmapPlot)entry.Target).RowLabels()),
                (entry, value, line, col) => Rename(entry, value, line, col, x: false));
            Put(table, "Colormap",
                entry => ValueBridge.ToValue(((HeatmapPlot)entry.Target).Colormap),
                (entry, value, line, col) => ((HeatmapPlot)entry.Target).Colormap =
                    (Colormap)ValueBridge.FromValue(typeof(Colormap), "Colormap", value, line, col)!);

            // MATLAB always answers with limits, so the automatic ones are worked out rather than
            // reported as absent — and setting them is what makes them stop moving with the data.
            Put(table, "ColorLimits",
                entry => Row(((HeatmapPlot)entry.Target).EffectiveLimits().Min,
                    ((HeatmapPlot)entry.Target).EffectiveLimits().Max),
                (entry, value, line, col) =>
                {
                    double[] pair = JgsBuiltins.ToDoubles("ColorLimits", value, line, col);
                    ((HeatmapPlot)entry.Target).ColorLimits = pair.Length == 2 && pair[0] < pair[1]
                        ? new DataRange(pair[0], pair[1])
                        : throw new JgsRuntimeException(line, col,
                            "ColorLimits is two increasing numbers, such as [0 10].");
                });
            // MATLAB says all three of "off", "work it out" and a colour in this one property, so
            // the two words have to be read here rather than left to the colour bridge.
            Put(table, "CellLabelColor",
                entry => ((HeatmapPlot)entry.Target) switch
                {
                    { ShowCellLabels: false } => JgsValue.Str("none"),
                    { CellLabelColor: null } => JgsValue.Str("auto"),
                    var plot => ColorRow(plot.CellLabelColor!.Value),
                },
                (entry, value, line, col) =>
                    JgsBuiltins.SetCellLabelColor((HeatmapPlot)entry.Target, value, line, col));
            Put(table, "CellLabelFormat",
                entry => JgsValue.Str(((HeatmapPlot)entry.Target).CellLabelFormat ?? HeatmapPlot.DefaultCellLabelFormat),
                (entry, value, line, col) => ((HeatmapPlot)entry.Target).CellLabelFormat =
                    JgsRulerTicks.CellFormat(value, line, col));
            Put(table, "FontSize",
                entry => JgsValue.Number(((HeatmapPlot)entry.Target).CellLabelStyle.FontSize),
                (entry, value, line, col) =>
                {
                    var plot = (HeatmapPlot)entry.Target;
                    plot.CellLabelStyle = plot.CellLabelStyle.WithSize(
                        JgsBuiltins.NumOf("FontSize", value, line, col));
                });
            Put(table, "FontColor",
                entry => ColorRow(((HeatmapPlot)entry.Target).CellLabelStyle.Color),
                (entry, value, line, col) =>
                {
                    var plot = (HeatmapPlot)entry.Target;
                    plot.CellLabelStyle = plot.CellLabelStyle.WithColor(
                        JgsBuiltins.OptionColor(value, line, col, "heatmap"));
                });

            // A heatmap is a plot on ordinary axes here rather than MATLAB's chart container, so the
            // four properties that belong to the container answer for the axes it is drawn on.
            Put(table, "Title",
                entry => JgsValue.Str(Owner(entry)?.Title ?? string.Empty),
                (entry, value, line, col) => Owning(entry, line, col).Title =
                    JgsBuiltins.StrOf("Title", value, line, col));
            Put(table, "XLabel",
                entry => JgsValue.Str(Owner(entry)?.PrimaryXAxis.Label ?? string.Empty),
                (entry, value, line, col) => Owning(entry, line, col).PrimaryXAxis.Label =
                    JgsBuiltins.StrOf("XLabel", value, line, col));
            Put(table, "YLabel",
                entry => JgsValue.Str(Owner(entry)?.PrimaryYAxis.Label ?? string.Empty),
                (entry, value, line, col) => Owning(entry, line, col).PrimaryYAxis.Label =
                    JgsBuiltins.StrOf("YLabel", value, line, col));
            Put(table, "ColorbarVisible",
                entry => OnOff(Owner(entry)?.Colorbar.Visible ?? false),
                (entry, value, line, col) => Owning(entry, line, col).Colorbar.Visible =
                    ToOnOff("ColorbarVisible", value, line, col));
            AddHeatmapBlock(table);
        }

        if (typeof(BinScatterPlot).IsAssignableFrom(type))
        {
            // The readings, the edges and the counts are all read-only: the grid is worked out from
            // the readings, so a new set of them is a new chart rather than an edit to this one, and
            // the counts are the answer the chart exists to give.
            Put(table, "XData", entry => Row([.. ((BinScatterPlot)entry.Target).X]));
            Put(table, "YData", entry => Row([.. ((BinScatterPlot)entry.Target).Y]));
            Put(table, "XBinEdges", entry => Row([.. ((BinScatterPlot)entry.Target).XBinEdges]));
            Put(table, "YBinEdges", entry => Row([.. ((BinScatterPlot)entry.Target).YBinEdges]));
            Put(table, "Values", entry => Grid(((BinScatterPlot)entry.Target).Values));

            Put(table, "NumBins",
                entry => Row(((BinScatterPlot)entry.Target).NumBinsX, ((BinScatterPlot)entry.Target).NumBinsY),
                (entry, value, line, col) =>
                {
                    (int across, int up) = JgsBuiltins.BinCounts("NumBins", value, line, col);
                    var plot = (BinScatterPlot)entry.Target;
                    plot.NumBinsX = across;
                    plot.NumBinsY = up;
                });

            // MATLAB always answers with limits, so the ones taken from the readings are reported
            // rather than left absent — they are the ends of the edges either way.
            Put(table, "XLimits",
                entry => Ends(((BinScatterPlot)entry.Target).XBinEdges),
                (entry, value, line, col) => ((BinScatterPlot)entry.Target).XLimits =
                    JgsBuiltins.SpanOption("XLimits", value, line, col));
            Put(table, "YLimits",
                entry => Ends(((BinScatterPlot)entry.Target).YBinEdges),
                (entry, value, line, col) => ((BinScatterPlot)entry.Target).YLimits =
                    JgsBuiltins.SpanOption("YLimits", value, line, col));

            Put(table, "ShowEmptyBins",
                entry => OnOff(((BinScatterPlot)entry.Target).ShowEmptyBins),
                (entry, value, line, col) => ((BinScatterPlot)entry.Target).ShowEmptyBins =
                    ToOnOff("ShowEmptyBins", value, line, col));
            Put(table, "Colormap",
                entry => ValueBridge.ToValue(((BinScatterPlot)entry.Target).Colormap),
                (entry, value, line, col) => ((BinScatterPlot)entry.Target).Colormap =
                    (Colormap)ValueBridge.FromValue(typeof(Colormap), "Colormap", value, line, col)!);
        }

        if (typeof(Histogram2Plot).IsAssignableFrom(type))
        {
            // The readings and the counts are read-only for the reason a binned scatter's are: the
            // grid is worked out from the readings, so a new set of them is a new chart. Everything
            // that decides *how* the grid is cut is writable, because MATLAB lets a script change its
            // mind about the bins without redrawing.
            Put(table, "Data", entry => Grid(Readings((Histogram2Plot)entry.Target)));
            Put(table, "XBinEdges", entry => Row([.. ((Histogram2Plot)entry.Target).XBinEdges]));
            Put(table, "YBinEdges", entry => Row([.. ((Histogram2Plot)entry.Target).YBinEdges]));
            Put(table, "Values", entry => Grid(((Histogram2Plot)entry.Target).Values));
            Put(table, "BinCounts", entry => Grid(((Histogram2Plot)entry.Target).BinCounts));

            Put(table, "NumBins",
                entry => Row(
                    ((Histogram2Plot)entry.Target).NumBins.Across,
                    ((Histogram2Plot)entry.Target).NumBins.Up),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).NumBins =
                    JgsBuiltins.BinCounts("NumBins", value, line, col));

            Put(table, "BinWidth",
                entry => Row(
                    ((Histogram2Plot)entry.Target).BinWidth!.Value.Across,
                    ((Histogram2Plot)entry.Target).BinWidth!.Value.Up),
                (entry, value, line, col) =>
                {
                    double[] widths = JgsBuiltins.ToDoubles("BinWidth", value, line, col);
                    if (widths.Length is not (1 or 2) || Array.Exists(widths, w => !(w > 0)))
                    {
                        throw new JgsRuntimeException(line, col,
                            "BinWidth is one positive number or a positive pair.");
                    }

                    ((Histogram2Plot)entry.Target).BinWidth = (widths[0], widths[^1]);
                });

            Put(table, "XBinLimits",
                entry => Ends(((Histogram2Plot)entry.Target).XBinEdges),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).XBinLimits =
                    JgsBuiltins.SpanOption("XBinLimits", value, line, col));
            Put(table, "YBinLimits",
                entry => Ends(((Histogram2Plot)entry.Target).YBinEdges),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).YBinLimits =
                    JgsBuiltins.SpanOption("YBinLimits", value, line, col));

            Put(table, "BinMethod",
                entry => JgsValue.Str(((Histogram2Plot)entry.Target).BinMethod),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).BinMethod =
                    JgsBuiltins.StrOf("BinMethod", value, line, col));
            Put(table, "Normalization",
                entry => JgsValue.Str(((Histogram2Plot)entry.Target).Normalization),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).Normalization =
                    JgsBuiltins.StrOf("Normalization", value, line, col));

            Put(table, "DisplayStyle",
                entry => JgsValue.Str(
                    ((Histogram2Plot)entry.Target).DisplayStyle == Histogram2DisplayStyle.Tile
                        ? "tile"
                        : "bar3"),
                (entry, value, line, col) =>
                {
                    var plot = (Histogram2Plot)entry.Target;
                    plot.DisplayStyle = JgsBuiltins.StrOf("DisplayStyle", value, line, col)
                        .Equals("tile", StringComparison.OrdinalIgnoreCase)
                            ? Histogram2DisplayStyle.Tile
                            : Histogram2DisplayStyle.Bar3;

                    // The style is what decides how many dimensions the axes has, so changing it
                    // through get/set has to move the axes exactly as the verb's own option does.
                    if (Owner(entry) is { } axes)
                    {
                        axes.Is3D = plot.DisplayStyle == Histogram2DisplayStyle.Bar3;
                        axes.Colorbar.Visible = plot.DisplayStyle == Histogram2DisplayStyle.Tile;
                    }
                });

            // 'auto' is a colour that is not a colour: it means each box takes its own height's
            // place in the colormap, which is what the model stores as no colour at all.
            Put(table, "FaceColor",
                entry => ((Histogram2Plot)entry.Target).FaceColorWord is { } word
                    ? JgsValue.Str(word)
                    : ValueBridge.ToValue(((Histogram2Plot)entry.Target).FaceColor!.Value),
                (entry, value, line, col) =>
                {
                    var plot = (Histogram2Plot)entry.Target;
                    if (JgsBuiltins.IsTextScalar(value)
                        && Histogram2Plot.IsFaceColorWord(JgsBuiltins.TextOf(value)))
                    {
                        plot.FaceColorWord = JgsBuiltins.TextOf(value).ToLowerInvariant();
                    }
                    else
                    {
                        plot.FaceColor = JgsBuiltins.OptionColor(value, line, col, "FaceColor");
                    }
                });
            Put(table, "EdgeColor",
                entry => ((Histogram2Plot)entry.Target).EdgeColor is { } edge
                    ? ValueBridge.ToValue(edge)
                    : JgsValue.Str("none"),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).EdgeColor =
                    JgsBuiltins.IsTextScalar(value)
                    && JgsBuiltins.TextOf(value).Equals("none", StringComparison.OrdinalIgnoreCase)
                        ? null
                        : JgsBuiltins.OptionColor(value, line, col, "EdgeColor"));

            Put(table, "ShowEmptyBins",
                entry => OnOff(((Histogram2Plot)entry.Target).ShowEmptyBins),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).ShowEmptyBins =
                    ToOnOff("ShowEmptyBins", value, line, col));
            Put(table, "Colormap",
                entry => ValueBridge.ToValue(((Histogram2Plot)entry.Target).Colormap),
                (entry, value, line, col) => ((Histogram2Plot)entry.Target).Colormap =
                    (Colormap)ValueBridge.FromValue(typeof(Colormap), "Colormap", value, line, col)!);
        }

        if (typeof(BoxChartPlot).IsAssignableFrom(type))
        {
            // The observations and their grouping are plain arrays, which reflection does not carry,
            // and the three words MATLAB spells differently than the model does.
            Put(table, "XData",
                entry => Row(((BoxChartPlot)entry.Target).XData ?? []),
                (entry, value, line, col) => ((BoxChartPlot)entry.Target).XData =
                    JgsBuiltins.ToDoubles("XData", value, line, col));
            Put(table, "YData",
                entry => Row(((BoxChartPlot)entry.Target).YData),
                (entry, value, line, col) => ((BoxChartPlot)entry.Target).YData =
                    JgsBuiltins.ToDoubles("YData", value, line, col));
            Put(table, "MarkerStyle",
                entry => JgsValue.Str(JgsBuiltins.MarkerWord(((BoxChartPlot)entry.Target).MarkerStyle)),
                (entry, value, line, col) =>
                {
                    var plot = (BoxChartPlot)entry.Target;
                    plot.MarkerStyle = JgsBuiltins.ParseMarkerWord(
                        JgsBuiltins.StrOf("MarkerStyle", value, line, col), plot.MarkerStyle);
                });
            Put(table, "WhiskerLineStyle",
                entry => JgsValue.Str(JgsBuiltins.DashWord(((BoxChartPlot)entry.Target).WhiskerLineStyle)),
                (entry, value, line, col) =>
                {
                    var plot = (BoxChartPlot)entry.Target;
                    plot.WhiskerLineStyle = JgsBuiltins.ParseDashWord(
                        JgsBuiltins.StrOf("WhiskerLineStyle", value, line, col), plot.WhiskerLineStyle);
                });
            Put(table, "Orientation",
                entry => JgsValue.Str(((BoxChartPlot)entry.Target).Horizontal ? "horizontal" : "vertical"),
                (entry, value, line, col) => ((BoxChartPlot)entry.Target).Horizontal =
                    JgsBuiltins.BoxOrientationWord(value, line, col));

            // The summary the chart actually drew, which is the thing a script wants to check and
            // cannot work out from YData without repeating the quartile convention by hand.
            Put(table, "MedianValues",
                entry => Row([.. ((BoxChartPlot)entry.Target).Groups().Select(g => g.Summary.Median)]));
            Put(table, "BoxPositions",
                entry => Row([.. ((BoxChartPlot)entry.Target).Groups().Select(g => g.Position)]));

            // Both of these answered 'none' on a chart that plainly draws a fill, because the slot
            // behind them is empty until somebody chooses a colour and an empty colour slot reads as
            // no colour everywhere else. On a box chart empty means "the seat's", so that is what
            // they answer — the M78 lesson about a name answering the wrong thing, found the same
            // way, by running the form rather than counting it.
            Put(table, "BoxFaceColor",
                entry => ColorRow(((BoxChartPlot)entry.Target).BoxFaceColor
                    ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target)),
                (entry, value, line, col) => ((BoxChartPlot)entry.Target).BoxFaceColor =
                    JgsBuiltins.OptionColor(value, line, col, "boxchart"));
            Put(table, "MarkerColor",
                entry => ColorRow(((BoxChartPlot)entry.Target).MarkerColor
                    ?? ((BoxChartPlot)entry.Target).BoxFaceColor
                    ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target)),
                (entry, value, line, col) => ((BoxChartPlot)entry.Target).MarkerColor =
                    JgsBuiltins.OptionColor(value, line, col, "boxchart"));

            // The two colours a box chart takes from its seat until a script chooses one, read the
            // way M73 reads every other such pair: the mode is the state, not a second copy of it.
            AddNullableMode(table, "BoxFaceColorMode",
                entry => ((BoxChartPlot)entry.Target).BoxFaceColor is not null,
                entry => ((BoxChartPlot)entry.Target).BoxFaceColor =
                    ((BoxChartPlot)entry.Target).BoxFaceColor
                    ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target),
                entry => ((BoxChartPlot)entry.Target).BoxFaceColor = null);
            AddNullableMode(table, "MarkerColorMode",
                entry => ((BoxChartPlot)entry.Target).MarkerColor is not null,
                entry => ((BoxChartPlot)entry.Target).MarkerColor =
                    ((BoxChartPlot)entry.Target).MarkerColor
                    ?? ((BoxChartPlot)entry.Target).BoxFaceColor
                    ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target),
                entry => ((BoxChartPlot)entry.Target).MarkerColor = null);
        }

        if (typeof(PatchPlot).IsAssignableFrom(type))
        {
            AddSameColor(table, "Color", "FaceColor",
                entry => ((PatchPlot)entry.Target).FaceColor ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target),
                (entry, color) => ((PatchPlot)entry.Target).FaceColor = color,
                "patch",
                entry => ((PatchPlot)entry.Target).FaceVisible,
                (entry, on) => ((PatchPlot)entry.Target).FaceVisible = on);
            AddPatchMaterialBlock(table);
            AddPatchBlock(table);
        }

        if (typeof(ContourPlot).IsAssignableFrom(type))
        {
            Put(table, "LabelFormat", entry => entry.ContourLabelFormat ?? JgsValue.Str("%g"),
                (entry, value, line, col) =>
                {
                    var plot = (ContourPlot)entry.Target;
                    double[] levels = plot.ResolvedLevels;
                    var labels = new Dictionary<double,string>();
                    if (value.Type == JgsType.Function)
                    {
                        JgsValue result = value.AsCallable.Call([Row(levels)], line, col);
                        if (result.Type == JgsType.String && levels.Length == 1) labels[levels[0]] = result.AsString;
                        else
                        {
                            if (result.Type != JgsType.Array || result.ArrayLength != levels.Length)
                                throw new JgsRuntimeException(line, col, "LabelFormat callback must return one label per level.");
                            for (int i=0; i<levels.Length; i++) labels[levels[i]] = JgsBuiltins.StrOf("LabelFormat", result.ElementAt(i), line, col);
                        }
                    }
                    else
                    {
                        string format = JgsBuiltins.StrOf("LabelFormat", value, line, col);
                        foreach (double level in levels) labels[level] = JgsSprintf.FormatMatlab(format, [JgsValue.Number(level)]);
                    }
                    entry.ContourLabelFormat = value;
                    plot.FormattedLabels = labels;
                });
            // MATLAB calls the levels LevelList, and answers with the ones actually drawn rather than
            // with nothing when they were chosen automatically — which is what clabel needs to see.
            // A filled contour lists its minimum first (open item 113).
            Put(table, "LevelList",
                entry => Row(((ContourPlot)entry.Target).LevelList),
                (entry, value, line, col) => ((ContourPlot)entry.Target).Levels =
                    JgsBuiltins.ToDoubles("LevelList", value, line, col));
        }

        if (typeof(ConstantLinePlot).IsAssignableFrom(type))
        {
            Put(table, "Color",
                entry => ColorRow(((ConstantLinePlot)entry.Target).Color
                    ?? JgsBuiltins.PaletteColorFor((PlotObject)entry.Target)),
                (entry, value, line, col) =>
                    ((ConstantLinePlot)entry.Target).Color = JgsBuiltins.OptionColor(value, line, col, "line"));
            Put(table, "LineStyle",
                entry => JgsValue.Str(JgsBuiltins.DashWord(((ConstantLinePlot)entry.Target).Dash)),
                (entry, value, line, col) =>
                {
                    var plot = (ConstantLinePlot)entry.Target;
                    plot.Dash = JgsBuiltins.ParseDashWord(
                        JgsBuiltins.StrOf("LineStyle", value, line, col), plot.Dash);
                });

            // MATLAB says which ruler the line is constant against; here it is the direction it runs.
            Put(table, "InterceptAxis",
                entry => JgsValue.Str(((ConstantLinePlot)entry.Target).Direction == ConstantLineDirection.Vertical
                    ? "x"
                    : "y"),
                (entry, value, line, col) => ((ConstantLinePlot)entry.Target).Direction =
                    JgsBuiltins.StrOf("InterceptAxis", value, line, col).ToLowerInvariant() switch
                    {
                        "x" => ConstantLineDirection.Vertical,
                        "y" => ConstantLineDirection.Horizontal,
                        _ => throw new JgsRuntimeException(line, col, "InterceptAxis is 'x' or 'y'."),
                    });
            Put(table, "Alpha",
                entry => JgsValue.Number(((ConstantLinePlot)entry.Target).Opacity),
                (entry, value, line, col) => ((ConstantLinePlot)entry.Target).Opacity =
                    JgsBuiltins.NumOf("Alpha", value, line, col));

            // M79: the label's own font. It had none of its own until now — a line's label was drawn
            // at ten point in the line's colour and nothing could say otherwise — so the block goes
            // over the style slot, filling it from that default the first time a script writes to it.
            AddTextStyleBlock(table,
                entry => LabelStyleOf((ConstantLinePlot)entry.Target),
                (entry, style) => ((ConstantLinePlot)entry.Target).LabelStyle = style);

            AddWordProperty(table, "LabelOrientation",
                entry => ((ConstantLinePlot)entry.Target).LabelOrientation
                    == ConstantLineLabelOrientation.Horizontal ? "horizontal" : "aligned",
                (entry, word, line, col) => ((ConstantLinePlot)entry.Target).LabelOrientation = word switch
                {
                    "aligned" => ConstantLineLabelOrientation.Aligned,
                    "horizontal" => ConstantLineLabelOrientation.Horizontal,
                    _ => throw new JgsRuntimeException(
                        line, col, $"LabelOrientation is 'aligned' or 'horizontal', but got '{word}'."),
                });
        }

        if (typeof(ConstantRegionPlot).IsAssignableFrom(type))
        {
            AddConstantRegionBlock(table);
        }

        if (typeof(AxesModel).IsAssignableFrom(type))
        {
            AddAxesAliases(table);
            AddLayoutHandle(table, static entry => (AxesModel)entry.Target);
            AddInteractionsBlock(table);

            // The strip of buttons over the axes. Writing it takes another axes' toolbar, which is
            // the one thing MATLAB lets a script do with the property besides read it.
            Put(table, "Toolbar",
                entry => JgsHandleRegistry.For(((AxesModel)entry.Target).Toolbar),
                (entry, value, line, col) =>
                {
                    JgsHandleEntry given = JgsHandleRegistry.Require(value, line, col);
                    if (given.Target is not AxesToolbarModel toolbar)
                    {
                        throw new JgsRuntimeException(line, col,
                            "Toolbar is an axes toolbar — the object axtoolbar answers with.");
                    }

                    ((AxesModel)entry.Target).Toolbar = toolbar;
                });
        }

        if (typeof(TiledLayoutModel).IsAssignableFrom(type))
        {
            AddTiledLayoutBlock(table);
        }

        if (typeof(InteractionModel).IsAssignableFrom(type))
        {
            AddInteractionBlock(type, table);
        }

        if (typeof(AxesToolbarModel).IsAssignableFrom(type))
        {
            AddToolbarBlock(table);
        }

        if (typeof(AxesToolbarButtonModel).IsAssignableFrom(type))
        {
            AddToolbarButtonBlock(table);
        }

        if (typeof(TiledLayoutOptionsModel).IsAssignableFrom(type))
        {
            AddTilePlaceBlock(table);
        }

        if (typeof(AxisModel).IsAssignableFrom(type))
        {
            AddRulerAliases(table);
        }

        if (typeof(FigureModel).IsAssignableFrom(type))
        {
            // A figure's Color takes the word 'none', which is MATLAB's spelling of "there is no
            // page here" -- the figure is drawn without a background and an export writes what is
            // behind it as nothing at all. It reads back as the word, not as a triplet, because no
            // triplet means it.
            Put(table, "Color",
                entry => ((FigureModel)entry.Target).Background.IsTransparent
                    ? JgsValue.Str("none")
                    : ColorRow(((FigureModel)entry.Target).Background),
                (entry, value, line, col) =>
                {
                    var figure = (FigureModel)entry.Target;
                    figure.Background =
                        value.Type == JgsType.String
                        && value.AsString.Equals("none", StringComparison.OrdinalIgnoreCase)
                            ? JGraph.Core.Drawing.Colors.Transparent
                            : JgsBuiltins.OptionColor(value, line, col, "figure");
                    figure.BackgroundManual = true; // the theme leaves it alone (open item 40)
                });
            Put(table, "CurrentAxes", entry => ((FigureModel)entry.Target).Axes.Count > 0
                ? JgsHandleRegistry.For(JG.CurrentAxesOrNull is { } current && current.Parent == entry.Target ? current : ((FigureModel)entry.Target).Axes[^1])
                : JgsValue.Array([]));
            AddCallbackSlot(table, "CloseRequestFcn",
                static entry => entry.CloseRequestFcn, static (entry, value) => entry.CloseRequestFcn = value);
            AddCallbackSlot(table, "SizeChangedFcn",
                static entry => entry.SizeChangedFcn, static (entry, value) => entry.SizeChangedFcn = value);
            AddFigureBlock(table);
            AddFigureUnits(table);
        }

        if (typeof(LegendModel).IsAssignableFrom(type))
        {
            Put(table, "Location",
                entry => JgsValue.Str(JgsBuiltins.LegendLocationWord(((LegendModel)entry.Target).Position)),
                (entry, value, line, col) => ((LegendModel)entry.Target).Position =
                    JgsBuiltins.ParseLegendLocation(JgsBuiltins.StrOf("Location", value, line, col), line, col));
            AddCallbackSlot(table, "ItemHitFcn",
                static entry => entry.ItemHitFcn, static (entry, value) => entry.ItemHitFcn = value);
            // A row with no label of its own shows the series' DisplayName, which is what the legend
            // draws — so reading String answered empty strings for the ordinary case where a script
            // named its series rather than the legend.
            //
            // The rows are brought up to date first (U11): the renderer does that each frame, so a run
            // that draws nothing - every -batch run - read an empty String back from legend(…).
            Put(table, "String", entry =>
            {
                var legend = (LegendModel)entry.Target;
                if (legend.Parent is AxesModel owner)
                {
                    legend.SyncEntries(owner.Plots.Where(static p => p is JGraph.Rendering.ILegendItem && p.ShowsInLegend));
                }

                // A MATLAB script reads the rows the legend shows, each unnamed series by the name the
                // legend gives it (open item 109).
                bool matlab = JgsRunningDialect.ThreadIsMatlab;
                if (matlab)
                {
                    legend.NameUnnamedRows();
                }

                return JgsValue.Cell(legend.Entries
                    .Where(e => !matlab || e.Visible)
                    .Select(e => JgsValue.Str(
                        e.Label is { Length: > 0 } written ? written : e.Group?.DisplayName ?? e.Plot?.DisplayName ?? string.Empty))
                    .ToArray());
            }, (entry, value, line, col) => WriteLegendString((LegendModel)entry.Target, value, line, col));
            AddLegendBlock(table);
            AddMatlabLegendBlock(table);
        }

        if (typeof(ColorbarModel).IsAssignableFrom(type))
        {
            AddColorbarBlock(table);
        }

        if (typeof(AnnotationObject).IsAssignableFrom(type))
        {
            AddAnnotationAliases(type, table);
        }

        if (type == typeof(JgsTextLabel))
        {
            Put(table, "Parent", e => JgsHandleRegistry.For(((JgsTextLabel)e.Target).Owner is AxisModel ruler ? ruler.Parent! : ((JgsTextLabel)e.Target).Owner));
            Put(table, "String", e => ((JgsTextLabel)e.Target).ReadString(),
                (e,v,l,c) => ((JgsTextLabel)e.Target).WriteString(v,l,c));
            AddTextStyleBlock(table, e => ((JgsTextLabel)e.Target).CurrentStyle(), (e,v) => ((JgsTextLabel)e.Target).Style = v);
            Put(table, "Color", e => ColorRow(((JgsTextLabel)e.Target).Style.Color),
                (e,v,l,c) => ((JgsTextLabel)e.Target).Style = ((JgsTextLabel)e.Target).Style.WithColor(JgsBuiltins.OptionColor(v,l,c,"Color")));
            Put(table, "Rotation", e => JgsValue.Number(((JgsTextLabel)e.Target).Rotation),
                (e,v,l,c) => ((JgsTextLabel)e.Target).Rotation = Numbers("Rotation",v,1,l,c)[0]);

            // A ruler's label written visible is drawn even on an invisible axes, as imshow's are in
            // R2025b (open item 142); the ruler keeps the setting, so the renderer sees it.
            Put(table, "Visible",
                e => e.Target is JgsTextLabel { Owner: AxisModel ruler, IsSecondary: false } ? OnOff(ruler.LabelVisible ?? true) : OnOff(e.Target.Visible),
                (e, v, l, c) =>
                {
                    bool on = ToOnOff("Visible", v, l, c);
                    if (e.Target is JgsTextLabel { Owner: AxisModel ruler, IsSecondary: false })
                    {
                        ruler.LabelVisible = on;
                    }
                    else
                    {
                        e.Target.Visible = on;
                    }
                });
        }
        if (type == typeof(AxesModel))
        {
            foreach (string role in new[] { "Title", "Subtitle" })
                Put(table, role, e => JgsHandleRegistry.For(JgsTextLabel.For(e.Target, role)),
                    (e,v,l,c) => JgsTextLabel.For(e.Target, role).WriteString(v,l,c));
        }
        if (type == typeof(ColorbarModel) || type == typeof(AxisModel))
            Put(table, "Label", e => JgsHandleRegistry.For(JgsTextLabel.For(e.Target)),
                (e,v,l,c) => JgsTextLabel.For(e.Target).WriteString(v,l,c));

        AddPlotWaveNested(type, table);
        AddComputedNames(type, table); // open item 95
        AddLeftovers348(type, table); // open item 348, ADR 0382
    }

    /// <summary>
    /// The spellings an annotation answers to. MATLAB gives every annotation a <c>Position</c> in
    /// normalized figure units, and this is the one place that unit flip lives: MATLAB measures y up
    /// from the bottom of the figure and this model measures it down from the top, so a box written
    /// at y is read back at y and stored in between at <c>1 - y - height</c>.
    /// </summary>
    private static void AddAnnotationAliases(Type type, IDictionary<string, GraphicsProperty> table)
    {
        if (typeof(TextAnnotation).IsAssignableFrom(type))
        {
            // A label given as a cell of lines reads back as that cell, a column (U4).
            Put(table, "String",
                entry =>
                {
                    var text = (TextAnnotation)entry.Target;
                    if (!text.LinesAreCell)
                    {
                        return JgsValue.Str(text.Text);
                    }

                    string[] lines = text.Text.Length == 0 ? [] : text.Text.Split('\n');
                    JgsValue cell = JgsValue.Cell([.. lines.Select(static l => JgsValue.Str(l))]);
                    cell.Reshape(lines.Length, lines.Length == 0 ? 0 : 1);
                    return cell;
                },
                (entry, value, line, col) =>
                {
                    var text = (TextAnnotation)entry.Target;
                    text.Text = JgsBuiltins.AnnotationString("String", value, line, col);
                    text.LinesAreCell = value.Type == JgsType.Cell;
                });
            Put(table, "FontName",
                entry => JgsValue.Str(((TextAnnotation)entry.Target).FontFamily),
                (entry, value, line, col) => ((TextAnnotation)entry.Target).FontFamily =
                    JgsBuiltins.StrOf("FontName", value, line, col));

            // R2025b's text carries a DisplayName though no legend lists it (open item 112).
            Put(table, "DisplayName",
                entry => JgsValue.Str(((TextAnnotation)entry.Target).DisplayName),
                (entry, value, line, col) => ((TextAnnotation)entry.Target).DisplayName =
                    JgsBuiltins.StrOf("DisplayName", value, line, col));

            // Reflection would reach the enum under its own name and answer 'tex' either way, but
            // MATLAB's three words are the property's whole vocabulary and a wrong one should say so
            // by name rather than by listing the members of a C# type.
            Put(table, "Interpreter",
                entry => JgsValue.Str(
                    JgsBuiltins.InterpreterWord(((TextAnnotation)entry.Target).Interpreter)),
                (entry, value, line, col) => ((TextAnnotation)entry.Target).Interpreter =
                    JgsBuiltins.ParseInterpreter(
                        "text", JgsBuiltins.StrOf("Interpreter", value, line, col), line, col));
            Put(table, "BackgroundColor",
                entry => OptionalColorRow(((TextAnnotation)entry.Target).Background),
                (entry, value, line, col) => ((TextAnnotation)entry.Target).Background =
                    NoneOrColor(value, line, col, "textbox"));
            Put(table, "EdgeColor",
                entry => OptionalColorRow(((TextAnnotation)entry.Target).BorderColor),
                (entry, value, line, col) => ((TextAnnotation)entry.Target).BorderColor =
                    NoneOrColor(value, line, col, "textbox"));
            AddAnnotationPosition(
                table,
                entry =>
                {
                    var text = (TextAnnotation)entry.Target;
                    return text.Box is { } box
                        ? (new Point2D(box.Left, box.Top), new Point2D(box.Right, box.Bottom))
                        : (text.Position, text.Position);
                },
                (entry, a, b) =>
                {
                    var text = (TextAnnotation)entry.Target;
                    text.Position = a;
                    text.Box = Rect2D.FromCorners(a, b);
                });

            // A text in an axes — one with no box of its own, placed among the data or in device
            // units — is a point, [x y z], in the units it is placed in. The box above is an
            // annotation's, in fractions of the figure.
            GraphicsProperty boxed = table["Position"];
            Put(table, "Position",
                entry =>
                {
                    var text = (TextAnnotation)entry.Target;
                    return IsAxesText(text) ? Row(text.Position.X, text.Position.Y, text.DeviceUnits is null ? text.Z : 0) : boxed.Read(entry);
                },
                (entry, value, line, col) =>
                {
                    var text = (TextAnnotation)entry.Target;
                    if (!IsAxesText(text))
                    {
                        boxed.Write!(entry, value, line, col);
                        return;
                    }

                    double[] point = JgsBuiltins.ToDoubles("Position", value, line, col);
                    if (point.Length is not (2 or 3))
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:hg:shaped_arrays:Vector3Type",
                            "Error setting property 'Position' of class 'Text':\nValue must be a 2 or 3 element vector");
                    }

                    text.Position = new Point2D(point[0], point[1]);
                    text.Z = point.Length == 3 ? point[2] : 0;
                });
            AddTextBlock(table);
        }

        if (typeof(ArrowAnnotation).IsAssignableFrom(type))
        {
            Put(table, "String",
                entry => JgsValue.Str(((ArrowAnnotation)entry.Target).Text),
                (entry, value, line, col) => ((ArrowAnnotation)entry.Target).Text =
                    JgsBuiltins.AnnotationString("String", value, line, col));
            Put(table, "FontName",
                entry => JgsValue.Str(((ArrowAnnotation)entry.Target).FontFamily),
                (entry, value, line, col) => ((ArrowAnnotation)entry.Target).FontFamily =
                    JgsBuiltins.StrOf("FontName", value, line, col));

            // An arrow is measured by its two ends rather than by a box, which is how MATLAB spells
            // it too: X and Y are each a pair, tail first.
            Put(table, "X",
                entry => Row(((ArrowAnnotation)entry.Target).Start.X, ((ArrowAnnotation)entry.Target).End.X),
                (entry, value, line, col) =>
                {
                    var arrow = (ArrowAnnotation)entry.Target;
                    double[] pair = Numbers("X", value, 2, line, col);
                    arrow.Start = new Point2D(pair[0], arrow.Start.Y);
                    arrow.End = new Point2D(pair[1], arrow.End.Y);
                });
            Put(table, "Y",
                entry => Row(Up(((ArrowAnnotation)entry.Target).Start.Y), Up(((ArrowAnnotation)entry.Target).End.Y)),
                (entry, value, line, col) =>
                {
                    var arrow = (ArrowAnnotation)entry.Target;
                    double[] pair = Numbers("Y", value, 2, line, col);
                    arrow.Start = new Point2D(arrow.Start.X, Up(pair[0]));
                    arrow.End = new Point2D(arrow.End.X, Up(pair[1]));
                });
            AddAnnotationPosition(
                table,
                entry => Corners(((ArrowAnnotation)entry.Target).Start, ((ArrowAnnotation)entry.Target).End),
                (entry, a, b) =>
                {
                    var arrow = (ArrowAnnotation)entry.Target;
                    arrow.Start = a;
                    arrow.End = b;
                });
        }

        if (typeof(ShapeAnnotation).IsAssignableFrom(type))
        {
            Put(table, "FaceColor",
                entry => OptionalColorRow(((ShapeAnnotation)entry.Target).Fill),
                (entry, value, line, col) => ((ShapeAnnotation)entry.Target).Fill =
                    NoneOrColor(value, line, col, "shape"));
            Put(table, "Color",
                entry => OptionalColorRow(((ShapeAnnotation)entry.Target).Stroke),
                (entry, value, line, col) => ((ShapeAnnotation)entry.Target).Stroke =
                    NoneOrColor(value, line, col, "shape"));
            Put(table, "EdgeColor",
                entry => OptionalColorRow(((ShapeAnnotation)entry.Target).Stroke),
                (entry, value, line, col) => ((ShapeAnnotation)entry.Target).Stroke =
                    NoneOrColor(value, line, col, "shape"));
            AddAnnotationPosition(
                table,
                entry => Corners(((ShapeAnnotation)entry.Target).Corner1, ((ShapeAnnotation)entry.Target).Corner2),
                (entry, a, b) =>
                {
                    var shape = (ShapeAnnotation)entry.Target;
                    shape.Corner1 = a;
                    shape.Corner2 = b;
                });
        }
    }

    /// <summary>
    /// The <c>[x y w h]</c> reading of an annotation's two governing points, in MATLAB's units. The
    /// pair of callbacks is what differs per annotation kind; the flip and the box arithmetic do not.
    /// </summary>
    private static void AddAnnotationPosition(
        IDictionary<string, GraphicsProperty> table,
        Func<JgsHandleEntry, (Point2D A, Point2D B)> read,
        Action<JgsHandleEntry, Point2D, Point2D> write)
    {
        Put(table, "Position",
            entry =>
            {
                (Point2D a, Point2D b) = read(entry);
                double left = System.Math.Min(a.X, b.X);
                double width = System.Math.Abs(b.X - a.X);
                double height = System.Math.Abs(b.Y - a.Y);
                double bottom = Up(System.Math.Max(a.Y, b.Y));
                return Row(left, bottom, width, height);
            },
            (entry, value, line, col) =>
            {
                double[] box = Numbers("Position", value, 4, line, col);
                write(
                    entry,
                    new Point2D(box[0], Up(box[1] + box[3])),
                    new Point2D(box[0] + box[2], Up(box[1])));
            });
    }

    /// <summary>Whether a label is a text in an axes — a point — rather than a figure's annotation box.</summary>
    private static bool IsAxesText(TextAnnotation text) =>
        text.Box is null && (text.DeviceUnits is not null || text.Space == AnnotationSpace.Data);

    /// <summary>
    /// Flips one normalized y between MATLAB's origin and this model's. It is its own inverse, which
    /// is why reading and writing a position both call it and neither needs a second spelling.
    /// </summary>
    internal static double Up(double y) => 1 - y;

    private static (Point2D A, Point2D B) Corners(Point2D a, Point2D b) => (a, b);

    private static Point2D Anchor(Point2D a, Point2D b) => new(a.X, System.Math.Max(a.Y, b.Y));

    /// <summary>
    /// One half of a surface — its faces or its edges — under MATLAB's reading of the two colour
    /// properties. <paramref name="without"/> is the style that drops that half, which is what the
    /// word 'none' writes; 'flat' and 'interp' hand the colouring back to the colormap, and a real
    /// colour brings the half back if it had been dropped.
    /// </summary>
    private static void AddSurfaceColor(
        IDictionary<string, GraphicsProperty> table,
        string name,
        Func<SurfacePlot, Color?> read,
        Action<SurfacePlot, Color?> write,
        SurfaceStyle without,
        Action<SurfacePlot, bool>? colormapped = null)
    {
        Put(table, name,
            entry => ((SurfacePlot)entry.Target).Style == without ? JgsValue.Str("none")
                : read((SurfacePlot)entry.Target) is { } chosen ? ColorRow(chosen)
                : JgsValue.Str(((SurfacePlot)entry.Target).Shading == SurfaceShading.Interp ? "interp" : "flat"),
            (entry, value, line, col) =>
            {
                var surface = (SurfacePlot)entry.Target;
                if (value.Type == JgsType.String)
                {
                    string word = value.AsString;
                    if (word.Equals("none", StringComparison.OrdinalIgnoreCase))
                    {
                        surface.Style = without;
                        return;
                    }

                    // 'flat' and 'interp' both hand the colouring back to the colormap; they differ
                    // only in whether a cell's corners are blended, which is the shading.
                    if (word.Equals("flat", StringComparison.OrdinalIgnoreCase)
                        || word.Equals("interp", StringComparison.OrdinalIgnoreCase))
                    {
                        write(surface, null);
                        colormapped?.Invoke(surface, true);
                        surface.Shading = word.Equals("interp", StringComparison.OrdinalIgnoreCase)
                            ? SurfaceShading.Interp
                            : SurfaceShading.Flat;
                        Restore(surface, without);
                        return;
                    }
                }

                write(surface, JgsBuiltins.OptionColor(value, line, col, name));
                colormapped?.Invoke(surface, false);
                Restore(surface, without);
            });

        // Naming a colour for a half that is not being drawn asks for it back.
        static void Restore(SurfacePlot surface, SurfaceStyle without)
        {
            if (surface.Style == without)
            {
                surface.Style = SurfaceStyle.FilledWithWireframe;
            }
        }
    }

    private static JgsValue OptionalColorRow(Color? color) =>
        color is { } present ? ColorRow(present) : JgsValue.Str("none");

    /// <summary>A colour or the word 'none', which is how MATLAB turns a fill or an edge off.</summary>
    /// <summary>A marker chart's face or edge alpha as R2025b reads it: the number written, or 'flat' (NaN).</summary>
    private static JgsValue MarkerAlphaValue(double alpha) =>
        double.IsNaN(alpha) ? JgsValue.Str("flat") : JgsValue.Number(alpha);

    /// <summary>Whether a value is the word 'auto'.</summary>
    private static bool IsAutoWord(JgsValue value) =>
        value.Type == JgsType.String && value.AsString.Equals("auto", StringComparison.OrdinalIgnoreCase);

    private static Color? NoneOrColor(JgsValue value, int line, int col, string verb) =>
        value.Type == JgsType.String && value.AsString.Equals("none", StringComparison.OrdinalIgnoreCase)
            ? null
            : JgsBuiltins.OptionColor(value, line, col, verb);

    private static void AddAxesAliases(IDictionary<string, GraphicsProperty> table)
    {
        // Where the axes sits in a grid, when it sits in one (U5).
        Put(table, "Layout", LayoutValue, SetLayout);
        // Every y-facing spelling answers for the ruler yyaxis has made active, which is how MATLAB
        // reads them: on a two-sided axes, get(ax, 'YLim') is the side you are working on.
        AddLimit(table, "XLim", axes => axes.PrimaryXAxis);
        AddLimit(table, "YLim", axes => axes.ActiveYAxis);
        AddLimit(table, "ZLim", axes => axes.ZAxis);

        AddLabel(table, "XLabel", axes => axes.PrimaryXAxis);
        AddLabel(table, "YLabel", axes => axes.ActiveYAxis);
        AddLabel(table, "ZLabel", axes => axes.ZAxis);

        AddScale(table, "XScale", axes => axes.PrimaryXAxis);
        AddScale(table, "YScale", axes => axes.ActiveYAxis);
        AddScale(table, "ZScale", axes => axes.ZAxis);

        AddDirection(table, "XDir", axes => axes.PrimaryXAxis);
        AddDirection(table, "YDir", axes => axes.ActiveYAxis);
        AddDirection(table, "ZDir", axes => axes.ZAxis);

        AddTicks(table, "X", axes => axes.PrimaryXAxis);
        AddTicks(table, "Y", axes => axes.ActiveYAxis);
        AddTicks(table, "Z", axes => axes.ZAxis);

        // The angular rulers answer to the same spellings, which is what makes M54's tick and limit
        // machinery work on a circle without a second copy of any of it.
        AddLimit(table, "RLim", axes => axes.RAxis);
        AddLimit(table, "ThetaLim", axes => axes.ThetaAxis);
        AddLabel(table, "RLabel", axes => axes.RAxis);
        AddScale(table, "RScale", axes => axes.RAxis);
        AddDirection(table, "RDir", axes => axes.RAxis);
        AddTicks(table, "R", axes => axes.RAxis);
        AddTicks(table, "Theta", axes => axes.ThetaAxis);

        // A UIAxes documents exactly one property a plain axes does not: the fill behind the whole
        // cell, where Color fills the plot box (M84).
        //
        // It is served on every axes rather than only on a handle uiaxes made, because that is what
        // this table has always done — a plain axes already answers RLim, ThetaLim and ThetaDir, and
        // gating one name by the verb that built the object would be a rule with a single member.
        // A uiaxes reads 'none' until a script fills it (R2025b, probe u5_dialogs), and 'none'
        // written to any axes takes the fill away again.
        Put(table, "BackgroundColor",
            entry => Axes(entry).BackgroundColor is null && Axes(entry).ReplaceChildrenOnly
                ? JgsValue.Str("none")
                : ColorRow(Axes(entry).BackgroundColor ?? Axes(entry).Background),
            (entry, value, line, col) =>
                Axes(entry).BackgroundColor = value.Type == JgsType.String && value.AsString.Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : JgsBuiltins.OptionColor(value, line, col, "uiaxes"));

        // A name MATLAB does not document (M83), and the reason is that MATLAB's polar axes does not
        // turn: ThetaZeroLocation holds four compass points and a drag moves the chart by whatever
        // angle the pointer moved. It is here rather than left as window state so the rotation a
        // gesture makes can be read, set and saved — a view a script cannot describe is one a saved
        // figure cannot keep. Recorded as a divergence in ADR 0083.
        Put(table, "ThetaZeroOffset",
            entry => JgsValue.Number(Axes(entry).ThetaZeroOffset),
            (entry, value, line, col) =>
                Axes(entry).ThetaZeroOffset = JgsBuiltins.NumOf("ThetaZeroOffset", value, line, col));

        // MATLAB's polar axes spells the turn ThetaDir; the model calls it ThetaDirection, and both
        // are the same enum, so one is written in terms of the other rather than beside it.
        Put(table, "ThetaDir",
            entry => JgsValue.Str(Axes(entry).ThetaDirection == Core.Model.ThetaDirection.Clockwise
                ? "clockwise"
                : "counterclockwise"),
            (entry, value, line, col) => Axes(entry).ThetaDirection =
                JgsBuiltins.StrOf("ThetaDir", value, line, col).ToLowerInvariant() switch
                {
                    "clockwise" => Core.Model.ThetaDirection.Clockwise,
                    "counterclockwise" => Core.Model.ThetaDirection.CounterClockwise,
                    var word => throw new JgsRuntimeException(line, col,
                        $"ThetaDir is clockwise or counterclockwise, but got '{word}'."),
                });

        // R2025b takes an axes' own x or z ruler back and refuses any other, which belongs elsewhere
        // (open item 111); its YAxis is read-only.
        Put(table, "XAxis", entry => JgsHandleRegistry.For(Axes(entry).PrimaryXAxis),
            (entry, value, line, col) => KeepRuler(Axes(entry).PrimaryXAxis, "XAxis", value, line, col));
        // Under yyaxis both rulers, left first, as a column (R2025b, open item 106).
        Put(table, "YAxis", entry => Axes(entry).YAxes.Count > 1
            ? HandleColumn([.. Axes(entry).YAxes])
            : JgsHandleRegistry.For(Axes(entry).PrimaryYAxis));
        Put(table, "ZAxis", entry => JgsHandleRegistry.For(Axes(entry).ZAxis),
            (entry, value, line, col) => KeepRuler(Axes(entry).ZAxis, "ZAxis", value, line, col));
        Put(table, "RAxis", entry => JgsHandleRegistry.For(Axes(entry).RAxis));
        Put(table, "ThetaAxis", entry => JgsHandleRegistry.For(Axes(entry).ThetaAxis));

        // An axes without a legend answers [] in a MATLAB-dialect script, as R2025b's does (open item 109).
        Put(table, "Legend", entry => JgsRunningDialect.ThreadIsMatlab && !Axes(entry).Legend.Visible
            ? JgsEmpty.Zero()
            : JgsHandleRegistry.For(Axes(entry).Legend));

        // MATLAB always answers with limits, so the automatic ones are worked out rather than reported
        // as absent — and setting them is what makes them stop moving with the data.
        Put(table, "BubbleSizeLimits",
            entry => Row(Axes(entry).ResolveBubbleLimits().Min, Axes(entry).ResolveBubbleLimits().Max),
            (entry, value, line, col) =>
            {
                double[] pair = Numbers("BubbleSizeLimits", value, 2, line, col);
                Axes(entry).BubbleSizeLimits = pair[1] > pair[0]
                    ? new DataRange(pair[0], pair[1])
                    : throw new JgsRuntimeException(line, col,
                        "BubbleSizeLimits is two increasing numbers, such as [0 100].");
            });

        Put(table, "Color",
            entry => ColorRow(Axes(entry).Background),
            (entry, value, line, col) =>
            {
                Axes(entry).Background = JgsBuiltins.OptionColor(value, line, col, "axes");
                Axes(entry).BackgroundManual = true; // the theme leaves it alone (open item 40)
            });

        Put(table, "Box",
            entry => OnOff(Axes(entry).FrameVisible),
            (entry, value, line, col) => Axes(entry).FrameVisible = ToOnOff("Box", value, line, col));

        // A flat axes looks straight down, which R2025b's View says: [0 90] (open item 110). The angles
        // a 3-D verb or view(3) would use are kept for when it does. Written, the view is a 3-D one
        // unless it is that one, as view(2) and view(3) decide.
        Put(table, "View",
            entry => JgsRunningDialect.ThreadIsMatlab && !Axes(entry).Is3D && !Axes(entry).IsPolar
                ? Row(0, 90)
                : Row(Axes(entry).Azimuth, Axes(entry).Elevation),
            (entry, value, line, col) =>
            {
                double[] angles = Numbers("View", value, 2, line, col);
                Axes(entry).SetViewAngles(angles[0], angles[1]);
                if (JgsRunningDialect.ThreadIsMatlab && !Axes(entry).IsPolar)
                {
                    Axes(entry).Is3D = !(angles[0] == 0 && angles[1] == 90);
                }
            });

        Put(table, "NextPlot",
            entry => JgsValue.Str(Axes(entry).Hold ? "add" : Axes(entry).ReplaceChildrenOnly ? "replacechildren" : "replace"),
            (entry, value, line, col) =>
            {
                string word = JgsBuiltins.StrOf("NextPlot", value, line, col).ToLowerInvariant();
                Axes(entry).Hold = word switch
                {
                    "add" => true,
                    "replace" or "replacechildren" or "replaceall" => false,
                    _ => throw new JgsRuntimeException(line, col,
                        $"NextPlot is 'add' or 'replace', but got '{word}'."),
                };

                // 'replacechildren' keeps the title, the labels and the grid over a new plot (U5).
                if (word != "add")
                {
                    Axes(entry).ReplaceChildrenOnly = word == "replacechildren";
                }
            });

        // Each direction has its own grid switch since M73, as MATLAB's XGrid/YGrid/ZGrid do; the
        // old one-grid divergence is closed. `grid on` still speaks for all three at once through
        // the aggregate.
        Put(table, "XGrid",
            entry => OnOff(Axes(entry).Grid.ShowMajorX),
            (entry, value, line, col) => Axes(entry).Grid.ShowMajorX = ToOnOff("XGrid", value, line, col));
        Put(table, "YGrid",
            entry => OnOff(Axes(entry).Grid.ShowMajorY),
            (entry, value, line, col) => Axes(entry).Grid.ShowMajorY = ToOnOff("YGrid", value, line, col));
        Put(table, "ZGrid",
            entry => OnOff(Axes(entry).Grid.ShowMajorZ),
            (entry, value, line, col) => Axes(entry).Grid.ShowMajorZ = ToOnOff("ZGrid", value, line, col));

        AddAxesWave(table);
        AddAxesWaveTwo(table);
        AddAxesLayout(table);
    }

    /// <summary>
    /// <c>ax.XAxis = r</c> (open item 111, probe <c>probe_111b</c>): R2025b takes the axes' own ruler
    /// back and refuses another, which is connected elsewhere already.
    /// </summary>
    private static void KeepRuler(AxisModel own, string name, JgsValue value, int line, int col)
    {
        if (JgsHandleRegistry.TryGet(value, out JgsHandleEntry? given) && ReferenceEquals(given.Target, own))
        {
            return;
        }

        if (given?.Target is AxisModel)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:hg:TryingToReparentConnectedObject",
                "Trying to reparent an already connected internal component object.");
        }

        throw new JgsRuntimeException(line, col, $"'{name}' takes a ruler, the one the axes has.");
    }

    private static void AddRulerAliases(IDictionary<string, GraphicsProperty> table)
    {
        // Fitted before it is read, for the same reason ax.XLim is: while a ruler auto-scales, its
        // stored range is the placeholder it was created with, and ax.XAxis.Limits has to agree with
        // ax.XLim or one of the two spellings is lying.
        Put(table, "Limits",
            entry =>
            {
                AxisModel ruler = Ruler(entry);
                if (ruler.AutoScale && ruler.Parent is AxesModel owner)
                {
                    owner.RecomputeDataBounds();
                }

                return Row(ruler.Range.Min, ruler.Range.Max);
            },
            (entry, value, line, col) =>
            {
                double[] limits = Numbers("Limits", value, 2, line, col);
                AxisModel ruler = Ruler(entry);
                ruler.AutoScale = false;
                ruler.Range = new DataRange(limits[0], limits[1]);
            });

        // A categorical ruler's first name (open item 126): its categories, read and written where the
        // categorical ruler's readings are (JgsCategoricalCharts).
        table["Categories"] = new GraphicsProperty("Categories",
            entry => JgsCategorical.CategoriesColumn(new JgsCategoricalTag([.. Ruler(entry).RulerCategories ?? []], false, false)),
            (entry, value, line, col) => JgsCategoricalCharts.TryWrite(entry, "Categories", value, line, col))
        {
            OnlyWhen = static target => JgsRunningDialect.ThreadIsMatlab && target is AxisModel { RulerCategories: not null },
        };

        // The same six answers the tick verbs give, under the names a ruler wears in MATLAB.
        Put(table, "TickValues",
            entry => JgsRulerTicks.ReadValues(Ruler(entry)),
            (entry, value, line, col) => JgsRulerTicks.WriteValues("TickValues", Ruler(entry), value, line, col));
        Put(table, "TickLabels",
            entry => JgsRulerTicks.ReadLabels(Ruler(entry)),
            (entry, value, line, col) => JgsRulerTicks.WriteLabels("TickLabels", Ruler(entry), value, line, col));
        Put(table, "TickLabelRotation",
            entry => JgsRulerTicks.ReadAngle(Ruler(entry)),
            (entry, value, line, col) => JgsRulerTicks.WriteAngle("TickLabelRotation", Ruler(entry), value, line, col));
        table["TickLabelRotationMode"] = new GraphicsProperty("TickLabelRotationMode",
            entry => JgsRulerTicks.ReadAngleMode(Ruler(entry)),
            (entry, value, line, col) => JgsRulerTicks.WriteAngleMode("TickLabelRotationMode", Ruler(entry), value, line, col))
        {
            OnlyWhen = static _ => JgsRunningDialect.ThreadIsMatlab, // the labels' own turning (open item 126)
        };

        // Reached the model's .NET format property by reflection until open item 97, which wrote
        // '%.1f' into it raw and drew labels such as %10000001f.
        Put(table, "TickLabelFormat",
            entry => JgsRulerTicks.ReadFormat(Ruler(entry)),
            (entry, value, line, col) => JgsRulerTicks.WriteFormatProperty(Ruler(entry), value, line, col));

        Put(table, "Scale",
            entry => JgsValue.Str(Ruler(entry).Scale == AxisScaleType.Logarithmic ? "log" : "linear"),
            (entry, value, line, col) => Ruler(entry).Scale =
                RulerScale(Ruler(entry), JgsBuiltins.StrOf("Scale", value, line, col), line, col));

        Put(table, "Direction",
            entry => JgsValue.Str(Ruler(entry).Inverted ? "reverse" : "normal"),
            (entry, value, line, col) => Ruler(entry).Inverted =
                DirectionOf(JgsBuiltins.StrOf("Direction", value, line, col), line, col));

        // The same ink the axes' {X}Color spelling reads and writes, so ax.YAxis(2).Color and the
        // right side's YColor agree (open item 106).
        Put(table, "Color",
            entry => ColorRow(Ruler(entry).RulerColor ?? Ruler(entry).TickLabelStyle.Color),
            (entry, value, line, col) => Ruler(entry).Ink(JgsBuiltins.OptionColor(value, line, col, "ruler")));
        Put(table, "ColorMode",
            entry => RulerColorMode(Ruler(entry)),
            (entry, value, line, col) => SetRulerColorMode(Ruler(entry), "ColorMode", value, line, col));

        // Limits written by hand freeze the ruler, as XLimMode says on the axes.
        Put(table, "LimitsMode",
            entry => AutoManual(!Ruler(entry).AutoScale),
            (entry, value, line, col) =>
            {
                AxisModel ruler = Ruler(entry);
                bool manual = ToAutoManual("LimitsMode", value, line, col);
                if (manual && ruler.AutoScale && ruler.Parent is AxesModel owner)
                {
                    owner.RecomputeDataBounds();
                }

                ruler.AutoScale = !manual;
            });

        Put(table, "Label",
            entry => JgsHandleRegistry.For(JgsTextLabel.For(Ruler(entry))),
            (entry, value, line, col) => Ruler(entry).Label = JgsBuiltins.StrOf("Label", value, line, col));

        // A ruler handle is the only handle a script has for one side of a two-sided axes — plotyy
        // answers with two of them — so the axes-shaped spellings answer here too, on the ruler whose
        // direction they name and nowhere else.
        AddDirected(table, "XLim", AxisOrientation.Horizontal, "Limits");
        AddDirected(table, "YLim", AxisOrientation.Vertical, "Limits");
        AddDirected(table, "XColor", AxisOrientation.Horizontal, "Color");
        AddDirected(table, "YColor", AxisOrientation.Vertical, "Color");
        AddDirected(table, "XLabel", AxisOrientation.Horizontal, "Label");
        AddDirected(table, "YLabel", AxisOrientation.Vertical, "Label");
        AddDirected(table, "XScale", AxisOrientation.Horizontal, "Scale");
        AddDirected(table, "YScale", AxisOrientation.Vertical, "Scale");
    }

    /// <summary>
    /// Adds a letter-shaped spelling of a ruler property, which answers only on a ruler pointing the
    /// way the letter says. Reading <c>YLim</c> off an x ruler is a mistake worth naming rather than
    /// an alias worth honouring.
    /// </summary>
    private static void AddDirected(
        IDictionary<string, GraphicsProperty> table, string name, AxisOrientation direction, string underlying)
    {
        GraphicsProperty target = table[underlying];
        string spelling = name;

        JgsHandleEntry Checked(JgsHandleEntry entry, int line, int col)
        {
            if (Ruler(entry).Orientation != direction)
            {
                throw new JgsRuntimeException(line, col,
                    $"{spelling} names a {(direction == AxisOrientation.Horizontal ? "horizontal" : "vertical")} "
                    + $"ruler, and this handle is the other one. Its own limits and label answer to "
                    + $"Limits and Label.");
            }

            return entry;
        }

        table[spelling] = new GraphicsProperty(
            spelling,
            entry => target.Read(Checked(entry, 0, 0)),
            target.Write is null
                ? null
                : (entry, value, line, col) => target.Write(Checked(entry, line, col), value, line, col));
    }

    // --- Alias plumbing -------------------------------------------------------------------------

    private static AxesModel Axes(JgsHandleEntry entry) => (AxesModel)entry.Target;

    private static AxisModel Ruler(JgsHandleEntry entry) => (AxisModel)entry.Target;

    private static void Put(
        IDictionary<string, GraphicsProperty> table,
        string name,
        Func<JgsHandleEntry, JgsValue> read,
        Action<JgsHandleEntry, JgsValue, int, int>? write = null) =>
        table[name] = new GraphicsProperty(name, read, write);

    /// <summary>Says which words a property takes, for <c>set(h)</c> and <c>set(h, name)</c>.</summary>
    private static void Options(IDictionary<string, GraphicsProperty> table, string name, params string[] words)
    {
        if (table.TryGetValue(name, out GraphicsProperty? property))
        {
            table[name] = new GraphicsProperty(property.Name, property.Read, property.Write)
            {
                Listed = property.Listed,
                Words = words,
                OnlyWhen = property.OnlyWhen,
            };
        }
    }

    private static readonly string[] OnOffWords = ["on", "off"];

    /// <summary>
    /// What <c>set(h, name)</c> answers for a component (R2025b, probe <c>u3_set</c>): the words the
    /// property takes as a column cell, or an empty cell when it takes something else. A name that
    /// cannot be written, or that nothing answers to, is refused as a write would be.
    /// </summary>
    internal static JgsValue OptionsOf(JgsHandleEntry entry, string name, int line, int col)
    {
        name = WholeName(entry.Target, name); // set(h, 'Pos') lists Position's words (open item 86)
        if (!TryFind(entry.Target, name, out GraphicsProperty property))
        {
            throw Unknown(entry.Target, name, line, col);
        }

        if (!ListsAsWritable372(entry.Target, property))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:SetProhibited",
                $"Unable to set the '{property.Name}' property of class ''{JgsGraphicsCallbackValues.ClassWord(entry.Target)}'' because it is read-only.");
        }

        return WordsFor(entry.Target, property);
    }

    /// <summary>
    /// What <c>set(h)</c> answers for a component, or for any object R2025b's words were recorded for
    /// (open item 41): every listed, writable name with its words.
    /// </summary>
    internal static JgsValue OptionsOf(JgsHandleEntry entry)
    {
        var fields = new Dictionary<string, JgsValue>(StringComparer.Ordinal);
        foreach (string name in NamesOf(entry.Target))
        {
            if (TryFind(entry.Target, name, out GraphicsProperty property) && ListsAsWritable372(entry.Target, property))
            {
                fields[name] = WordsFor(entry.Target, property);
            }
        }

        // Then the visible properties App Designer's run added, which take anything (open item 372, ADR 0409).
        foreach (string name in ListedAddedProperties(entry))
        {
            fields.TryAdd(name, WordsCell(null));
        }

        return JgsValue.Struct(fields);
    }

    private static JgsValue WordsCell(IReadOnlyList<string>? words)
    {
        JgsValue cell = JgsValue.Cell([.. (words ?? []).Select(static word => JgsValue.Str(word))]);
        cell.Reshape(words?.Count ?? 0, words is { Count: > 0 } ? 1 : 0);
        return cell;
    }

    /// <summary>Leaves names out of what <c>get(h)</c> and <c>set(h)</c> list; they still answer.</summary>
    private static void Unlist(IDictionary<string, GraphicsProperty> table, params string[] names)
    {
        foreach (string name in names)
        {
            if (table.TryGetValue(name, out GraphicsProperty? property))
            {
                table[name] = new GraphicsProperty(property.Name, property.Read, property.Write)
                {
                    Listed = false,
                    Words = property.Words,
                    OnlyWhen = property.OnlyWhen,
                };
            }
        }
    }

    /// <summary>
    /// A callback property over an entry slot. Unset reads as <c>''</c>, as R2025b answers a callback
    /// nobody assigned (a figure's <c>CloseRequestFcn</c> reads <c>'closereq'</c>, the close it does
    /// when unset). A write takes any of MATLAB's three forms (U1, <see cref="JgsGraphicsCallbackValues"/>)
    /// and pins what it stores, because the slot holds it for as long as the object lives — an app
    /// object or a nested GUI function's workspace must outlive <c>clear app</c> and the end of the
    /// function that built the window. Writing never runs the callback: <c>CreateFcn</c> only fires at
    /// creation, and the others only when their event happens.
    /// </summary>
    private static void AddCallbackSlot(
        IDictionary<string, GraphicsProperty> table,
        string name,
        Func<JgsHandleEntry, JgsValue?> read,
        Action<JgsHandleEntry, JgsValue?> write) =>
        Put(table, name,
            entry => read(entry) ?? JgsValue.Str(name == "CloseRequestFcn" ? "closereq" : string.Empty),
            (entry, value, line, col) =>
            {
                JgsValue? stored = JgsGraphicsCallbackValues.Normalize(entry.Target, name, value, line, col);

                // A CloseRequestFcn is never "no callback" (u1_closereq): every empty form R2025b
                // stores as '' and runs, which does nothing and so keeps the figure open. closereq
                // is what an unset one does already; storing it would make every window's close wait
                // on the script thread for the same answer.
                if (name == "CloseRequestFcn")
                {
                    stored = stored is null ? JgsValue.Str(string.Empty)
                        : stored is { Type: JgsType.String } text && text.AsString.Equals("closereq", StringComparison.Ordinal)
                            ? null
                            : stored;
                }

                if (stored is not null)
                {
                    JgsLifetime.Pin(stored);
                }

                write(entry, stored);
            });

    /// <summary>Two spellings of one colour — MATLAB's <c>Color</c> and <c>FaceColor</c> on filled shapes.</summary>
    /// <summary>
    /// One colour under two spellings. <paramref name="shown"/> and <paramref name="show"/> are the
    /// fill's on/off switch where the object has one: MATLAB's <c>'none'</c> is not a colour but the
    /// absence of a fill, and an object that can be unfilled says so through that flag rather than by
    /// forgetting which colour it would use. Where they are not given the word still refuses, because
    /// on such an object there is nothing for it to mean.
    /// </summary>
    private static void AddSameColor(
        IDictionary<string, GraphicsProperty> table,
        string first,
        string second,
        Func<JgsHandleEntry, Color> read,
        Action<JgsHandleEntry, Color> write,
        string what,
        Func<JgsHandleEntry, bool>? shown = null,
        Action<JgsHandleEntry, bool>? show = null)
    {
        foreach (string name in new[] { first, second })
        {
            Put(table, name,
                entry => shown is not null && !shown(entry) ? JgsValue.Str("none") : ColorRow(read(entry)),
                (entry, value, line, col) =>
                {
                    if (show is not null && value.Type == JgsType.String
                        && value.AsString.Equals("none", StringComparison.OrdinalIgnoreCase))
                    {
                        show(entry, false);
                        return;
                    }

                    write(entry, JgsBuiltins.OptionColor(value, line, col, what));
                    show?.Invoke(entry, true);
                });
        }
    }

    /// <summary>
    /// The transparency of one colour, under the name MATLAB gives it. A colour that has not been
    /// chosen yet is fully opaque, which is what MATLAB answers too.
    /// </summary>
    private static void AddAlpha(
        IDictionary<string, GraphicsProperty> table,
        string name,
        Func<JgsHandleEntry, Color?> read,
        Action<JgsHandleEntry, Color> write)
    {
        Put(table, name,
            entry => JgsValue.Number((read(entry)?.A ?? 255) / 255.0),
            (entry, value, line, col) =>
            {
                double alpha = JgsBuiltins.NumOf(name, value, line, col);
                if (alpha is < 0 or > 1)
                {
                    throw new JgsRuntimeException(line, col, $"{name} is between 0 and 1, but got {alpha:G6}.");
                }

                write(entry, JgsBuiltins.WithAlpha(read(entry) ?? Colors.Black, alpha));
            });
    }

    /// <summary>
    /// A limit pair. Reading fits the axis first: while an axis auto-scales, the stored range is still
    /// the placeholder it was created with, and the limits a script means are the ones it would see
    /// drawn. That is the M51 lesson, and it is why this is not a plain reflected property.
    /// </summary>
    private static void AddLimit(
        IDictionary<string, GraphicsProperty> table, string name, Func<AxesModel, AxisModel> pick)
    {
        Func<AxesModel, AxisModel> chosen = pick;
        Put(table, name,
            entry =>
            {
                AxesModel axes = Axes(entry);
                AxisModel axis = chosen(axes);
                if (axis.AutoScale)
                {
                    axes.RecomputeDataBounds();
                }

                return Row(axis.Range.Min, axis.Range.Max);
            },
            (entry, value, line, col) =>
            {
                double[] limits = Numbers(name, value, 2, line, col);
                AxisModel axis = chosen(Axes(entry));
                axis.AutoScale = false;
                axis.Range = new DataRange(limits[0], limits[1]);
            });
    }

    /// <summary>
    /// An axes' tick properties for one direction — <c>XTick</c>, <c>XTickLabel</c>,
    /// <c>XTickLabelRotation</c>. These are the ruler's own answers reached through the axes, which is
    /// how MATLAB spells them and how nearly every script that touches ticks writes them.
    /// </summary>
    private static void AddTicks(
        IDictionary<string, GraphicsProperty> table, string letter, Func<AxesModel, AxisModel> pick)
    {
        Func<AxesModel, AxisModel> chosen = pick;

        Put(table, letter + "Tick",
            entry => JgsRulerTicks.ReadValues(chosen(Axes(entry))),
            (entry, value, line, col) =>
                JgsRulerTicks.WriteValues(letter + "Tick", chosen(Axes(entry)), value, line, col));

        Put(table, letter + "TickLabel",
            entry => JgsRulerTicks.ReadLabels(chosen(Axes(entry))),
            (entry, value, line, col) =>
                JgsRulerTicks.WriteLabels(letter + "TickLabel", chosen(Axes(entry)), value, line, col));

        Put(table, letter + "TickLabelRotation",
            entry => JgsRulerTicks.ReadAngle(chosen(Axes(entry))),
            (entry, value, line, col) =>
                JgsRulerTicks.WriteAngle(letter + "TickLabelRotation", chosen(Axes(entry)), value, line, col));
        table[letter + "TickLabelRotationMode"] = new GraphicsProperty(letter + "TickLabelRotationMode",
            entry => JgsRulerTicks.ReadAngleMode(chosen(Axes(entry))),
            (entry, value, line, col) =>
                JgsRulerTicks.WriteAngleMode(letter + "TickLabelRotationMode", chosen(Axes(entry)), value, line, col))
        {
            OnlyWhen = static _ => JgsRunningDialect.ThreadIsMatlab, // the labels' own turning (open item 126)
        };
    }

    private static void AddLabel(
        IDictionary<string, GraphicsProperty> table, string name, Func<AxesModel, AxisModel> pick)
    {
        Func<AxesModel, AxisModel> chosen = pick;
        Put(table, name,
            entry => JgsHandleRegistry.For(JgsTextLabel.For(chosen(Axes(entry)))),
            (entry, value, line, col) => chosen(Axes(entry)).Label = JgsBuiltins.StrOf(name, value, line, col));
    }

    private static void AddScale(
        IDictionary<string, GraphicsProperty> table, string name, Func<AxesModel, AxisModel> pick)
    {
        Func<AxesModel, AxisModel> chosen = pick;
        Put(table, name,
            entry => JgsValue.Str(chosen(Axes(entry)).Scale == AxisScaleType.Logarithmic ? "log" : "linear"),
            (entry, value, line, col) => chosen(Axes(entry)).Scale =
                RulerScale(chosen(Axes(entry)), JgsBuiltins.StrOf(name, value, line, col), line, col));
    }

    private static void AddDirection(
        IDictionary<string, GraphicsProperty> table, string name, Func<AxesModel, AxisModel> pick)
    {
        Func<AxesModel, AxisModel> chosen = pick;
        Put(table, name,
            entry => JgsValue.Str(chosen(Axes(entry)).Inverted ? "reverse" : "normal"),
            (entry, value, line, col) => chosen(Axes(entry)).Inverted =
                DirectionOf(JgsBuiltins.StrOf(name, value, line, col), line, col));
    }

    /// <summary>A ruler's scale as written; a categorical ruler refuses a log one as R2025b's does (open item 126).</summary>
    private static AxisScaleType RulerScale(AxisModel ruler, string word, int line, int col)
    {
        AxisScaleType scale = ScaleOf(word, line, col);
        return scale == AxisScaleType.Logarithmic && ruler.RulerCategories is not null && JgsRunningDialect.ThreadIsMatlab
            ? throw LogScaleRefused(line, col)
            : scale;
    }

    /// <summary>R2025b's refusal of a log scale on a ruler that cannot take one (probe_126).</summary>
    internal static JgsRuntimeException LogScaleRefused(int line, int col) =>
        new(line, col, "MATLAB:PolarAxes:LogScale", "The coordinate system or ruler class does not support log axis scale.");

    private static AxisScaleType ScaleOf(string word, int line, int col) => word.ToLowerInvariant() switch
    {
        "linear" => AxisScaleType.Linear,
        "log" => AxisScaleType.Logarithmic,
        _ => throw new JgsRuntimeException(line, col, $"A scale is 'linear' or 'log', but got '{word}'."),
    };

    private static bool DirectionOf(string word, int line, int col) => word.ToLowerInvariant() switch
    {
        "normal" => false,
        "reverse" => true,
        _ => throw new JgsRuntimeException(line, col, $"A direction is 'normal' or 'reverse', but got '{word}'."),
    };

    // --- Value shapes ---------------------------------------------------------------------------

    internal static JgsValue OnOff(bool on) => JgsValue.Str(on ? "on" : "off");

    /// <summary>A property whose value is the word 'on' or 'off' (or, forgivingly, a true/false).</summary>
    internal static bool ToOnOff(string what, JgsValue value, int line, int col)
    {
        if (value.Type is JgsType.Bool or JgsType.Number)
        {
            return value.IsTruthy;
        }

        string word = JgsBuiltins.StrOf(what, value, line, col);
        if (word.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (word.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        throw new JgsRuntimeException(line, col, $"{what} is 'on' or 'off', but got '{word}'.");
    }

    /// <summary>A colour as an [r g b] row, or the word 'none' for the no-colour <c>OptionColor</c> gives it.</summary>
    internal static JgsValue ColorRow(Color color) => color == Colors.Transparent
        ? JgsValue.Str("none")
        : JgsMatrix.FromColumnMajor([color.R / 255.0, color.G / 255.0, color.B / 255.0], 1, 3);

    internal static JgsValue Row(params double[] values) =>
        JgsMatrix.FromColumnMajor(values, 1, values.Length);

    private static JgsValue RectRow(Rect2D rect) => Row(rect.X, rect.Y, rect.Width, rect.Height);

    /// <summary>
    /// Writes one of a 3-D scatter's three coordinate arrays, keeping the other two. The model takes
    /// all three at once because a point needs all three to exist, so the two that were not written
    /// are handed straight back — and a length that does not match them is the model's own error.
    /// </summary>
    /// <summary>
    /// A patch's faces as a table, one row per face, counting the vertices from one — which is how a
    /// script wrote them and how MATLAB answers. A face with fewer corners than the widest one is
    /// padded with gaps, since a rectangular answer is the only kind a matrix can be.
    /// </summary>
    private static JgsValue FaceTable(PatchPlot patch)
    {
        IReadOnlyList<int[]> faces = patch.Faces;
        int widest = 0;
        foreach (int[] face in faces)
        {
            widest = System.Math.Max(widest, face.Length);
        }

        var table = new double[faces.Count, widest];
        for (int r = 0; r < faces.Count; r++)
        {
            for (int c = 0; c < widest; c++)
            {
                table[r, c] = c < faces[r].Length ? faces[r][c] + 1 : double.NaN;
            }
        }

        return Grid(table);
    }

    /// <summary>A patch's vertices as the table a script writes them in: n-by-2 flat, n-by-3 in space.</summary>
    private static JgsValue VertexTable(PatchPlot patch)
    {
        int count = patch.X.Count;
        int columns = patch.IsFlat ? 2 : 3;
        var table = new double[count, columns];
        for (int r = 0; r < count; r++)
        {
            table[r, 0] = patch.X[r];
            table[r, 1] = patch.Y[r];
            if (columns == 3)
            {
                table[r, 2] = patch.Z[r];
            }
        }

        return Grid(table);
    }

    /// <summary>How many vertices every face has, or null when the faces differ or there are none.</summary>
    private static int? UniformFaces(PatchPlot patch)
    {
        if (patch.Faces.Count == 0)
        {
            return null;
        }

        int size = patch.Faces[0].Length;
        foreach (int[] face in patch.Faces)
        {
            if (face.Length != size)
            {
                return null;
            }
        }

        return size;
    }

    /// <summary>
    /// A patch's coordinates as R2025b answers them (open item 114): one face is a column, several
    /// faces of one size a column per face (each face's own vertices, so a shared vertex appears in
    /// every face that uses it), and a flat patch's ZData is empty.
    /// </summary>
    private static JgsValue PatchCoordinates(PatchPlot patch, int which)
    {
        if (which == 2 && patch.IsFlat)
        {
            return JgsMatrix.FromColumnMajor([], 0, 0);
        }

        IReadOnlyList<double> values = which switch { 0 => patch.X, 1 => patch.Y, _ => patch.Z };
        if (patch.Faces.Count > 1 && UniformFaces(patch) is { } perFace)
        {
            var byFace = new double[perFace * patch.Faces.Count];
            for (int f = 0; f < patch.Faces.Count; f++)
            {
                for (int v = 0; v < perFace; v++)
                {
                    byFace[v + (f * perFace)] = values[patch.Faces[f][v]];
                }
            }

            return JgsMatrix.FromColumnMajor(byFace, perFace, patch.Faces.Count);
        }

        if (patch.Faces.Count == 1)
        {
            int[] face = patch.Faces[0];
            var own = new double[face.Length];
            for (int v = 0; v < face.Length; v++)
            {
                own[v] = values[face[v]];
            }

            return JgsMatrix.FromColumnMajor(own, own.Length, 1);
        }

        return JgsMatrix.FromColumnMajor([.. values], values.Count, values.Count == 0 ? 0 : 1);
    }

    /// <summary>
    /// Writes one coordinate of a patch as R2025b takes it (open item 114, probe_114c): a matrix is a
    /// face per column over consecutive vertices; a vector is one face over as many vertices as
    /// every coordinate has, the vertex list grown to the longest with NaN where a coordinate is
    /// short. A ZData write makes a flat patch one in space.
    /// </summary>
    private static void WritePatchCoordinates(JgsHandleEntry entry, JgsValue value, int which, int line, int col)
    {
        PatchPlot patch = PatchOf(entry);
        string name = which switch { 0 => "XData", 1 => "YData", _ => "ZData" };
        double[] written = JgsBuiltins.ToDoubles(name, value, line, col);
        double[][] coordinates = [[.. patch.X], [.. patch.Y], [.. patch.Z]];
        bool matrix = value.Type == JgsType.Array && value.Rows > 1 && value.Cols > 1;
        int perFace = matrix ? value.Rows : written.Length;
        int faceCount = matrix ? value.Cols : 1;

        // The other coordinates are read by face too, so a face-by-face write lands on the same
        // consecutive vertices every coordinate is rebuilt over.
        var rebuilt = new double[3][];
        for (int c = 0; c < 3; c++)
        {
            rebuilt[c] = c == which ? written : FlattenByFace(patch, coordinates[c]);
        }

        int longest = System.Math.Max(rebuilt[0].Length, System.Math.Max(rebuilt[1].Length, rebuilt[2].Length));
        int shortest = System.Math.Min(rebuilt[0].Length, System.Math.Min(rebuilt[1].Length, which == 2 || !patch.IsFlat ? rebuilt[2].Length : int.MaxValue));
        for (int c = 0; c < 3; c++)
        {
            if (rebuilt[c].Length < longest)
            {
                var padded = new double[longest];
                System.Array.Fill(padded, c == 2 && patch.IsFlat && which != 2 ? 0 : double.NaN);
                System.Array.Copy(rebuilt[c], padded, rebuilt[c].Length);
                rebuilt[c] = padded;
            }
        }

        int[][] faces;
        if (matrix)
        {
            faces = new int[faceCount][];
            for (int f = 0; f < faceCount; f++)
            {
                faces[f] = [.. Enumerable.Range(f * perFace, perFace)];
            }
        }
        else
        {
            faces = [[.. Enumerable.Range(0, System.Math.Min(shortest, longest))]];
        }

        try
        {
            patch.SetData(rebuilt[0], rebuilt[1], rebuilt[2], faces);
        }
        catch (ArgumentException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }

        if (which == 2)
        {
            patch.IsFlat = false;
        }
    }

    /// <summary>One coordinate laid out face by face, which is the order a write counts vertices in.</summary>
    private static double[] FlattenByFace(PatchPlot patch, double[] values)
    {
        if (patch.Faces.Count == 0)
        {
            return values;
        }

        var flat = new List<double>();
        foreach (int[] face in patch.Faces)
        {
            foreach (int vertex in face)
            {
                flat.Add(values[vertex]);
            }
        }

        return [.. flat];
    }

    /// <summary>Writes a patch's face table, counting vertices from one as a script does (open item 114).</summary>
    private static void WritePatchFaces(JgsHandleEntry entry, JgsValue value, int line, int col)
    {
        PatchPlot patch = PatchOf(entry);
        double[][] rows = JgsMatrix.ToRows("Faces", value, line, col);
        var faces = new int[rows.Length][];
        for (int f = 0; f < rows.Length; f++)
        {
            var indices = new List<int>();
            foreach (double raw in rows[f])
            {
                if (double.IsNaN(raw))
                {
                    continue;
                }

                int index = (int)System.Math.Round(raw) - 1;
                if (index < 0 || index >= patch.X.Count)
                {
                    throw new JgsRuntimeException(line, col,
                        $"Faces: face {f + 1} refers to vertex {raw}, but there are only {patch.X.Count}.");
                }

                indices.Add(index);
            }

            faces[f] = [.. indices];
        }

        patch.SetData([.. patch.X], [.. patch.Y], [.. patch.Z], faces);
    }

    /// <summary>
    /// Writes a patch's vertex table (open item 114): n-by-2 makes it flat, n-by-3 a patch in space;
    /// the faces are kept while they still fit the list, and otherwise become one face over it.
    /// </summary>
    private static void WritePatchVertices(JgsHandleEntry entry, JgsValue value, int line, int col)
    {
        PatchPlot patch = PatchOf(entry);
        double[][] rows = JgsMatrix.ToRows("Vertices", value, line, col);
        int columns = rows.Length == 0 ? 2 : rows[0].Length;
        if (columns is < 2 or > 3)
        {
            throw new JgsRuntimeException(line, col, $"Vertices has {columns} columns; it needs 2 (x, y) or 3 (x, y, z).");
        }

        var x = new double[rows.Length];
        var y = new double[rows.Length];
        var z = new double[rows.Length];
        for (int r = 0; r < rows.Length; r++)
        {
            x[r] = rows[r][0];
            y[r] = rows[r][1];
            z[r] = columns == 3 ? rows[r][2] : 0;
        }

        bool facesFit = patch.Faces.Count > 0 && patch.Faces.All(face => face.All(v => v < rows.Length));
        int[][] faces = facesFit ? [.. patch.Faces] : [[.. Enumerable.Range(0, rows.Length)]];
        patch.SetData(x, y, z, faces);
        patch.IsFlat = columns == 2;
    }

    /// <summary>
    /// Writes one coordinate of a flat series, keeping the other. A series is held as a pair, so
    /// the untouched half is read back out and handed in again — the same shape as the three-
    /// coordinate writer below.
    /// </summary>
    private static void SetSeriesData(
        JgsHandleEntry entry, JgsValue value, bool x, int line, int col)
    {
        var plot = (XYPlot)entry.Target;
        double[] written = JgsBuiltins.ToDoubles(x ? "XData" : "YData", value, line, col);
        double[] kept = Coordinates(plot, x: !x);

        // Positions the plot counted out for itself (XDataMode 'auto') are counted out again when
        // YData changes length (V6, #133, #150): p.YData(end + 1) = 4 and p.YData(2) = [] keep the
        // series drawable, as MATLAB keeps it.
        if (!x && written.Length != kept.Length && plot.XImplied)
        {
            kept = new double[written.Length];
            for (int i = 0; i < kept.Length; i++)
            {
                kept[i] = i + 1;
            }

            plot.SetData(kept, written);
            plot.XImplied = true;
            return;
        }

        if (written.Length != kept.Length)
        {
            throw new JgsRuntimeException(line, col,
                $"{(x ? "XData" : "YData")} has {written.Length} values where the series has {kept.Length}. "
                + "Both coordinates are written together — set them in one call, or draw the series again.");
        }

        plot.SetData(x ? written : kept, x ? kept : written);
    }

    /// <summary>One coordinate of a series as a plain array.</summary>
    private static double[] Coordinates(XYPlot plot, bool x)
    {
        var values = new double[plot.Data.Count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = x ? plot.Data.GetX(i) : plot.Data.GetY(i);
        }

        return values;
    }

    private static void SetLine3Data(
        JgsHandleEntry entry, JgsValue value, int which, int line, int col)
    {
        var plot = (Line3DPlot)entry.Target;
        double[] written = JgsBuiltins.ToDoubles(
            which switch { 0 => "XData", 1 => "YData", _ => "ZData" }, value, line, col);

        try
        {
            plot.SetData(
                which == 0 ? written : [.. plot.X],
                which == 1 ? written : [.. plot.Y],
                which == 2 ? written : [.. plot.Z]);
        }
        catch (ArgumentException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }
    }

    private static void SetScatter3Data(
        JgsHandleEntry entry, JgsValue value, int which, int line, int col)
    {
        var plot = (Scatter3DPlot)entry.Target;
        double[] written = JgsBuiltins.ToDoubles(
            which switch { 0 => "XData", 1 => "YData", _ => "ZData" }, value, line, col);

        double[] x = which == 0 ? written : [.. plot.X];
        double[] y = which == 1 ? written : [.. plot.Y];
        double[] z = which == 2 ? written : [.. plot.Z];

        try
        {
            plot.SetData(x, y, z);
        }
        catch (ArgumentException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }
    }

    /// <summary>The two ends of a run of bin edges, which is the span the bins fill.</summary>
    private static JgsValue Ends(IReadOnlyList<double> edges) =>
        edges.Count == 0 ? Row() : Row(edges[0], edges[^1]);

    internal static JgsValue HandleRow(IReadOnlyList<GraphObject> objects)
    {
        // MATLAB lists children most-recently-added first, and scripts index Children(1) expecting
        // the newest thing.
        var handles = new double[objects.Count];
        for (int i = 0; i < objects.Count; i++)
        {
            handles[i] = JgsHandleRegistry.For(objects[objects.Count - 1 - i]).AsNumber;
        }

        return JgsMatrix.FromColumnMajor(handles, 1, handles.Length);
    }

    /// <summary>
    /// The same row in the order the objects are held rather than reversed. Children are listed
    /// newest-first because that is what a script indexing <c>Children(1)</c> means; a list a script
    /// itself wrote — an axes' interactions — has to come back the way it went in.
    /// </summary>
    internal static JgsValue HandleList(IReadOnlyList<GraphObject> objects)
    {
        var handles = new double[objects.Count];
        for (int i = 0; i < objects.Count; i++)
        {
            handles[i] = JgsHandleRegistry.For(objects[i]).AsNumber;
        }

        return JgsMatrix.FromColumnMajor(handles, 1, handles.Length);
    }

    /// <summary>
    /// What a pie actually writes beside its wedges — the labels it was given, or the percentages it
    /// worked out. Reading back what is drawn rather than what was set is the useful answer here,
    /// and it is the same rule the contour's LevelList already follows.
    /// </summary>
    private static string[] WrittenLabels(PiePlot pie) =>
        WrittenLabels(pie.Slices(), pie.LabelOf);

    /// <summary>The same, for the raised pie, which divides the circle by the same arithmetic.</summary>
    private static string[] WrittenLabels(Pie3DPlot pie) =>
        WrittenLabels(pie.Slices(), pie.LabelOf);

    private static string[] WrittenLabels(
        IReadOnlyList<PieSlice> slices, Func<int, double, string> labelOf)
    {
        var labels = new string[slices.Count];
        for (int i = 0; i < slices.Count; i++)
        {
            labels[i] = labelOf(slices[i].Index, slices[i].Fraction);
        }

        return labels;
    }

    /// <summary>
    /// Where a 3-D bar chart's rows actually stand — the positions it was given, or the counting
    /// numbers it stood them on when it was given none.
    /// </summary>
    private static double[] RowPositionsOf(Bar3DPlot bars)
    {
        if (bars.RowPositions is { } given)
        {
            return given;
        }

        var counting = new double[bars.ZData.GetLength(0)];
        for (int r = 0; r < counting.Length; r++)
        {
            counting[r] = r + 1;
        }

        return counting;
    }

    /// <summary>A rows-by-columns grid of numbers, as the matrix a script would have written.</summary>
    private static JgsValue Grid(double[,] values) =>
        JgsMatrix.Build(values.GetLength(0), values.GetLength(1), (r, c) => values[r, c]);

    /// <summary>
    /// A bivariate histogram's readings as MATLAB's <c>Data</c>: one row per reading, x then y. A
    /// chart built from counts rather than readings has none, and answers the 0-by-2 MATLAB does.
    /// </summary>
    private static double[,] Readings(Histogram2Plot plot)
    {
        var pairs = new double[plot.XData.Count, 2];
        for (int i = 0; i < plot.XData.Count; i++)
        {
            pairs[i, 0] = plot.XData[i];
            pairs[i, 1] = plot.YData[i];
        }

        return pairs;
    }

    /// <summary>The six arrays of an arrow field, in the order the model takes them.</summary>
    private static readonly string[] ArrowFieldNames =
        ["XData", "YData", "ZData", "UData", "VData", "WData"];

    private static double[] ArrowField(QuiverPlot plot, int slot) => [.. slot switch
    {
        0 => plot.X,
        1 => plot.Y,
        2 => plot.Z,
        3 => plot.U,
        4 => plot.V,
        _ => plot.W,
    }];

    /// <summary>
    /// Replaces one of an arrow field's six arrays. They only mean anything together — an arrow needs
    /// a tail and a direction — so the whole set goes back at once, and a replacement of the wrong
    /// length is refused rather than leaving a field half rewritten.
    /// </summary>
    private static void SetArrowField(
        JgsHandleEntry entry, JgsValue value, int line, int col, int slot)
    {
        var plot = (QuiverPlot)entry.Target;
        double[][] fields =
            [.. Enumerable.Range(0, ArrowFieldNames.Length).Select(i => ArrowField(plot, i))];
        fields[slot] = JgsBuiltins.ToDoubles(ArrowFieldNames[slot], value, line, col);

        try
        {
            plot.SetData(fields[0], fields[1], fields[2], fields[3], fields[4], fields[5]);
        }
        catch (ArgumentException)
        {
            throw new JgsRuntimeException(line, col,
                $"{ArrowFieldNames[slot]}: an arrow field holds one value per arrow, so this needs "
                + $"{plot.X.Count} values rather than {fields[slot].Length}.");
        }
    }

    /// <summary>
    /// Renames a heatmap's columns or rows, and points the ruler at the new names — a name that is
    /// not on the ruler is not on the chart, however faithfully the plot remembers it.
    /// </summary>
    private static void Rename(JgsHandleEntry entry, JgsValue value, int line, int col, bool x)
    {
        var plot = (HeatmapPlot)entry.Target;
        string[] names = TextRows(x ? "XData" : "YData", value, line, col);
        int expected = x ? plot.Columns : plot.Rows;
        if (names.Length != expected)
        {
            throw new JgsRuntimeException(line, col,
                $"{(x ? "XData" : "YData")}: there are {names.Length} names but {expected} are needed.");
        }

        if (x)
        {
            plot.XData = names;
        }
        else
        {
            plot.YData = names;
        }

        plot.Axes?.LabelCells(plot);
    }

    /// <summary>The axes a chart is drawn on, when it is drawn on one.</summary>
    private static AxesModel? Owner(JgsHandleEntry entry) => (entry.Target as PlotObject)?.Axes;

    private static AxesModel Owning(JgsHandleEntry entry, int line, int col) =>
        Owner(entry) ?? throw new JgsRuntimeException(line, col,
            "this property belongs to the axes, and the chart is not on one.");

    /// <summary>A cell of char rows or an array of strings, as plain text.</summary>
    private static string[] TextRows(string what, JgsValue value, int line, int col)
    {
        JgsValue[] elements = value.Type switch
        {
            JgsType.Cell => value.AsCell,
            JgsType.Array when !value.IsPacked && !value.IsPackedComplex => value.BoxedElements(),
            JgsType.String => [value],
            _ => throw new JgsRuntimeException(line, col,
                $"{what} is a cell of char rows or an array of strings."),
        };

        var words = new string[elements.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            if (elements[i].Type != JgsType.String)
            {
                throw new JgsRuntimeException(line, col, $"{what}: element {i + 1} is not text.");
            }

            words[i] = elements[i].AsString;
        }

        return words;
    }

    private static JgsValue SeriesRow(XYPlot plot, bool x)
    {
        int count = plot.Data.Count;
        var values = new double[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = x ? plot.Data.GetX(i) : plot.Data.GetY(i);
        }

        return JgsMatrix.FromColumnMajor(values, 1, count);
    }

    private static double[] Numbers(string what, JgsValue value, int expected, int line, int col)
    {
        double[] numbers = JgsBuiltins.ToDoubles(what, value, line, col);
        if (numbers.Length != expected)
        {
            throw new JgsRuntimeException(line, col, $"{what} takes {expected} numbers, but got {numbers.Length}.");
        }

        return numbers;
    }

    /// <summary>
    /// The translation between a model property's CLR type and a script value. Everything the model
    /// actually uses for a browsable property is here; a type that is not is simply not exposed, which
    /// the guardrail test turns into a decision someone has to make rather than an omission.
    /// </summary>
    private static class ValueBridge
    {
        public static bool Handles(Type type)
        {
            Type bare = Nullable.GetUnderlyingType(type) ?? type;
            return bare == typeof(double) || bare == typeof(float) || bare == typeof(int)
                || bare == typeof(byte) || bare == typeof(bool) || bare == typeof(string)
                || bare == typeof(Color) || bare == typeof(Rect2D) || bare == typeof(DataRange)
                || bare == typeof(Vector3D) || bare == typeof(Size2D) || bare == typeof(Point2D)
                || bare == typeof(TextStyle) || bare == typeof(LineStyle)
                || bare == typeof((double, double)) || bare == typeof(Colormap)
                || bare.IsEnum;
        }

        public static JgsValue ToValue(object? clr) => clr switch
        {
            null => JgsValue.Array([]),
            double d => JgsValue.Number(d),
            float f => JgsValue.Number(f),
            int i => JgsValue.Number(i),
            byte b => JgsValue.Number(b),
            bool on => OnOff(on),
            string s => JgsValue.Str(s),
            Color color => ColorRow(color),
            Rect2D rect => Row(rect.X, rect.Y, rect.Width, rect.Height),
            DataRange range => Row(range.Min, range.Max),
            Vector3D v => Row(v.X, v.Y, v.Z),
            Size2D size => Row(size.Width, size.Height),
            Point2D point => Row(point.X, point.Y),
            TextStyle style => StyleStruct(style),
            LineStyle stroke => StrokeStruct(stroke),
            Colormap map => ColorRows(map.Stops),
            (double low, double high) => Row(low, high),
            Enum word => JgsValue.Str(word.ToString().ToLowerInvariant()),
            _ => JgsValue.Array([]),
        };

        public static object? FromValue(Type target, string what, JgsValue value, int line, int col)
        {
            Type bare = Nullable.GetUnderlyingType(target) ?? target;

            if (bare == typeof(double))
            {
                return JgsBuiltins.NumOf(what, value, line, col);
            }

            if (bare == typeof(float))
            {
                return (float)JgsBuiltins.NumOf(what, value, line, col);
            }

            if (bare == typeof(int))
            {
                return (int)System.Math.Round(JgsBuiltins.NumOf(what, value, line, col));
            }

            if (bare == typeof(byte))
            {
                return (byte)System.Math.Clamp(System.Math.Round(JgsBuiltins.NumOf(what, value, line, col)), 0, 255);
            }

            if (bare == typeof(bool))
            {
                return ToOnOff(what, value, line, col);
            }

            if (bare == typeof(string))
            {
                return JgsBuiltins.StrOf(what, value, line, col);
            }

            if (bare == typeof(Color))
            {
                return JgsBuiltins.OptionColor(value, line, col, what);
            }

            if (bare == typeof(Rect2D))
            {
                double[] box = Numbers(what, value, 4, line, col);
                return new Rect2D(box[0], box[1], box[2], box[3]);
            }

            if (bare == typeof(DataRange))
            {
                double[] pair = Numbers(what, value, 2, line, col);
                return new DataRange(pair[0], pair[1]);
            }

            if (bare == typeof(Vector3D))
            {
                double[] xyz = Numbers(what, value, 3, line, col);
                return new Vector3D(xyz[0], xyz[1], xyz[2]);
            }

            if (bare == typeof(Size2D))
            {
                double[] wh = Numbers(what, value, 2, line, col);
                return new Size2D(wh[0], wh[1]);
            }

            if (bare == typeof(Point2D))
            {
                double[] xy = Numbers(what, value, 2, line, col);
                return new Point2D(xy[0], xy[1]);
            }

            if (bare == typeof(TextStyle))
            {
                return StyleOf(what, value, line, col);
            }

            if (bare == typeof(LineStyle))
            {
                return StrokeOf(what, value, line, col);
            }

            if (bare == typeof((double, double)))
            {
                double[] pair = Numbers(what, value, 2, line, col);
                return (pair[0], pair[1]);
            }

            if (bare == typeof(Colormap))
            {
                double[][] rows = JgsMatrix.ToRows(what, value, line, col);
                var rgb = new double[rows.Length, 3];
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].Length != 3)
                    {
                        throw new JgsRuntimeException(line, col,
                            $"{what} is an n-by-3 matrix of red, green and blue in [0, 1].");
                    }

                    for (int c = 0; c < 3; c++)
                    {
                        rgb[i, c] = rows[i][c];
                    }
                }

                return Colormap.FromRows("custom", rgb);
            }

            if (bare.IsEnum)
            {
                string word = JgsBuiltins.StrOf(what, value, line, col);
                foreach (string candidate in Enum.GetNames(bare))
                {
                    if (candidate.Equals(word, StringComparison.OrdinalIgnoreCase))
                    {
                        return Enum.Parse(bare, candidate);
                    }
                }

                throw new JgsRuntimeException(line, col,
                    $"{what} is one of {string.Join(", ", Enum.GetNames(bare).Select(static n => n.ToLowerInvariant()))}, but got '{word}'.");
            }

            throw new JgsRuntimeException(line, col, $"{what} cannot be set from a {value.TypeName}.");
        }

        /// <summary>A font, as the five fields MATLAB spreads it across.</summary>
        private static JgsValue StyleStruct(TextStyle style) => JgsValue.Struct(
            new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                ["FontName"] = JgsValue.Str(style.FontFamily),
                ["FontSize"] = JgsValue.Number(style.FontSize),
                ["FontWeight"] = JgsValue.Str(style.Bold ? "bold" : "normal"),
                ["FontAngle"] = JgsValue.Str(style.Italic ? "italic" : "normal"),
                ["Color"] = ColorRow(style.Color),
            });

        /// <summary>A stroke, as the three fields MATLAB spreads it across.</summary>
        private static JgsValue StrokeStruct(LineStyle stroke) => JgsValue.Struct(
            new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                ["Color"] = ColorRow(stroke.Color),
                ["LineWidth"] = JgsValue.Number(stroke.Width),
                ["LineStyle"] = JgsValue.Str(JgsBuiltins.DashWord(stroke.Dash)),
            });

        private static LineStyle StrokeOf(string what, JgsValue value, int line, int col)
        {
            if (value.Type != JgsType.Struct)
            {
                throw new JgsRuntimeException(line, col,
                    $"{what} is a struct with Color, LineWidth and LineStyle.");
            }

            Dictionary<string, JgsValue> fields = value.AsStruct;
            var stroke = LineStyle.Default;
            if (fields.TryGetValue("Color", out JgsValue? color) && color is not null)
            {
                stroke = stroke.WithColor(JgsBuiltins.OptionColor(color, line, col, what));
            }

            if (fields.TryGetValue("LineWidth", out JgsValue? width) && width is not null)
            {
                stroke = stroke.WithWidth(JgsBuiltins.NumOf("LineWidth", width, line, col));
            }

            if (fields.TryGetValue("LineStyle", out JgsValue? dash) && dash is not null)
            {
                stroke = stroke.WithDash(JgsBuiltins.ParseDashWord(
                    JgsBuiltins.StrOf("LineStyle", dash, line, col), stroke.Dash));
            }

            return stroke;
        }

        /// <summary>A list of colours as the n-by-3 matrix MATLAB uses for a colormap.</summary>
        private static JgsValue ColorRows(IReadOnlyList<Color> colors)
        {
            var flat = new double[colors.Count * 3];
            for (int i = 0; i < colors.Count; i++)
            {
                flat[i] = colors[i].R / 255.0;
                flat[colors.Count + i] = colors[i].G / 255.0;
                flat[(2 * colors.Count) + i] = colors[i].B / 255.0;
            }

            return JgsMatrix.FromColumnMajor(flat, colors.Count, 3);
        }

        private static TextStyle StyleOf(string what, JgsValue value, int line, int col)
        {
            if (value.Type != JgsType.Struct)
            {
                throw new JgsRuntimeException(line, col,
                    $"{what} is a struct with FontName, FontSize, FontWeight, FontAngle and Color.");
            }

            Dictionary<string, JgsValue> fields = value.AsStruct;
            var style = TextStyle.Default;
            if (fields.TryGetValue("FontName", out JgsValue? name) && name is not null)
            {
                style = new TextStyle(style.Color, style.FontSize,
                    JgsBuiltins.StrOf("FontName", name, line, col), style.Bold, style.Italic);
            }

            if (fields.TryGetValue("FontSize", out JgsValue? size) && size is not null)
            {
                style = style.WithSize(JgsBuiltins.NumOf("FontSize", size, line, col));
            }

            if (fields.TryGetValue("FontWeight", out JgsValue? weight) && weight is not null)
            {
                style = style.WithBold(
                    JgsBuiltins.StrOf("FontWeight", weight, line, col)
                        .Equals("bold", StringComparison.OrdinalIgnoreCase));
            }

            if (fields.TryGetValue("Color", out JgsValue? color) && color is not null)
            {
                style = style.WithColor(JgsBuiltins.OptionColor(color, line, col, what));
            }

            return style;
        }
    }
}
