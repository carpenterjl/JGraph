using System.Runtime.CompilerServices;
using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Objects;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The graphics leftovers of ADR 0382 the property layer carries (open items 354 and 360, ADR 0395):
/// the root's <c>CurrentFigure</c> written, and what a replacing plot puts back on an axes.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    /// <summary>The last word of the property table after ADR 0382's (open item 354, ADR 0395).</summary>
    private static void AddLeftovers354(Type type, IDictionary<string, GraphicsProperty> table)
    {
        if (typeof(Line3DPlot).IsAssignableFrom(type))
        {
            AddLine3DColourAndSources354(table);
        }

        AddLeftovers369(type, table); // open item 369, ADR 0403
        AddLeftovers372(type, table); // open item 372, ADR 0409
        AddNestedLayout380(type, table); // open item 380, ADR 0416
    }

    // --- a 3-D line's colour and sources -----------------------------------------------------------------

    /// <summary>The coordinate modes a script turned to <c>'auto'</c> on a 3-D line; every other one reads <c>'manual'</c>.</summary>
    private static readonly ConditionalWeakTable<Line3DPlot, HashSet<string>> Line3DAutoModes354 = new();

    /// <summary>
    /// A MATLAB-dialect 3-D line reads its colour from the colour order until one is written, as a
    /// flat line does (R2025b: the axes' <c>ColorOrder</c> row of its place; this build read
    /// <c>'none'</c>), and answers <c>XDataSource</c>, <c>YDataSource</c>, <c>ZDataSource</c> (empty
    /// until written) and <c>XDataMode</c>, <c>ZDataMode</c> (<c>'manual'</c> until written), which
    /// <c>plot3</c>'s line has in R2025b (probe p9ca). The JGS dialect reads its colour as before.
    /// </summary>
    private static void AddLine3DColourAndSources354(IDictionary<string, GraphicsProperty> table)
    {
        if (table.TryGetValue("Color", out GraphicsProperty? colour))
        {
            table["Color"] = new GraphicsProperty(colour.Name,
                entry => JgsRunningDialect.ThreadIsMatlab
                    ? ColorRow(((Line3DPlot)entry.Target).Color ?? JgsBuiltins.PaletteColorFor((Line3DPlot)entry.Target))
                    : colour.Read(entry),
                colour.Write);
        }

        foreach (string name in (ReadOnlySpan<string>)["XDataSource", "YDataSource", "ZDataSource"])
        {
            if (!table.ContainsKey(name))
            {
                AddDataSources(table, name);
            }
        }

        foreach (string name in (ReadOnlySpan<string>)["XDataMode", "ZDataMode"])
        {
            if (table.ContainsKey(name))
            {
                continue;
            }

            string spelling = name;
            AddNullableMode(table, spelling,
                entry => !(Line3DAutoModes354.TryGetValue((Line3DPlot)entry.Target, out HashSet<string>? auto) && auto.Contains(spelling)),
                entry =>
                {
                    if (Line3DAutoModes354.TryGetValue((Line3DPlot)entry.Target, out HashSet<string>? auto))
                    {
                        auto.Remove(spelling);
                    }
                },
                entry => Line3DAutoModes354.GetOrCreateValue((Line3DPlot)entry.Target).Add(spelling));
        }
    }

    // --- the root's CurrentFigure ----------------------------------------------------------------------

    /// <summary>
    /// <c>set(groot, 'CurrentFigure', f)</c> (open item 360; probe p9ca): <c>f</c> becomes current
    /// without being raised, shown or touched otherwise; an empty value (<c>[]</c>, <c>gobjects(0)</c>)
    /// leaves no figure current, so the next <c>gcf</c> makes one; a figure whose handle is hidden (a
    /// <c>uifigure</c>) is taken and not made current; of several figures the first. A deleted figure
    /// is <c>MATLAB:class:InvalidHandle</c>, another graphics object
    /// <c>MATLAB:root:InvalidCurrentFigureHandle</c> and anything else R2025b's handle-type refusal.
    /// Both dialects.
    /// </summary>
    private static void SetRootCurrentFigure360(JgsValue value, int line, int col)
    {
        bool numeric = value.Type is JgsType.Number or JgsType.Array && !value.IsStringArray;
        if (numeric && value.Type == JgsType.Array && value.ArrayLength == 0)
        {
            JG.ClearCurrentFigure();
            return;
        }

        JgsValue first = numeric && value.Type == JgsType.Array ? value.ElementAt(0) : value;
        if (!(numeric || value.Type == JgsType.Object) || !JgsHandleRegistry.TryGet(first, out JgsHandleEntry? entry))
        {
            if (first.Type == JgsType.Number && (JgsHandleRegistry.WasHandle(first.AsNumber) || JgsHandleRegistry.RetiredClassOf(first) is not null))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:class:InvalidHandle", "Invalid or deleted object.");
            }

            throw new JgsRuntimeException(line, col, "MATLAB:datatypes:handleoremptydatatype:InvalidHGHandle",
                "Error setting property 'CurrentFigure' of class 'Root': The value set for this property must be a valid HG handle.");
        }

        if (entry.Target is not FigureModel figure)
        {
            string cls = MatlabClassOf(entry.Target) ?? FullClassOf(entry.Target);
            throw new JgsRuntimeException(line, col, "MATLAB:root:InvalidCurrentFigureHandle",
                $"{cls} handle passed to 'CurrentFigure' property - valid figure handle required");
        }

        int number = JG.GetFigureNumber(figure);
        if (number == 0 || !entry.HandleVisible || (JG.CanBeCurrent is { } allowed && !allowed(figure)))
        {
            return; // R2025b takes a uifigure and leaves the current figure as it was
        }

        JG.Figure(number);
    }

    // --- what a replacing plot puts back -------------------------------------------------------------

    /// <summary>
    /// What a MATLAB-dialect script's writes replaced on an axes, its rulers and its title and
    /// labels: per axes, per object written, the value each property read before its first write.
    /// A replacing plot and <c>cla reset</c> write them back (<see cref="RestoreReplacedPriors354"/>).
    /// </summary>
    private static readonly ConditionalWeakTable<AxesModel, Dictionary<GraphObject, Dictionary<string, JgsValue>>> ReplacedPriors354 = new();

    /// <summary>How deep this thread is in writing priors back, or in writes that are no script's (the defaults a new object takes).</summary>
    [ThreadStatic]
    private static int t_quietPriors354;

    /// <summary>
    /// What R2025b's replacing <c>newplot</c> and <c>cla reset</c> leave alone (probe p9cb): where the
    /// axes is and in what units, the tree, the objects hung on it, and what the plot itself sets.
    /// </summary>
    private static readonly HashSet<string> KeptOnReplace354 = new(StringComparer.OrdinalIgnoreCase)
    {
        "Position", "OuterPosition", "InnerPosition", "Units", "PositionConstraint", "ActivePositionProperty",
        "Parent", "Children", "Layout", "NextPlot", "Title", "Subtitle", "XLabel", "YLabel", "ZLabel",
        "XAxis", "YAxis", "ZAxis", "Legend", "Colorbar", "Toolbar", "Interactions",
        "ColorOrderIndex", "LineStyleOrderIndex", "SortMethod", "FontUnits", "String", "BeingDeleted",
        "CreateFcn", "DeleteFcn",
    };

    /// <summary>The ruler properties a replacing plot puts back: its look, not its data (open item 354, ADR 0395).</summary>
    private static readonly HashSet<string> RulerStyles354 = new(StringComparer.OrdinalIgnoreCase)
    {
        "Color", "ColorMode", "FontSize", "FontSizeMode", "FontName", "FontWeight", "FontAngle", "LineWidth",
        "TickDirection", "TickDirectionMode", "TickLength", "TickLabelInterpreter", "MinorTick", "Visible",
        "TickLabelRotation", "TickLabelRotationMode",
    };

    /// <summary>An axes' and a ruler's data properties, put back by their modes alone (open item 354, ADR 0395).</summary>
    private static readonly HashSet<string> RulerDataNames354 = new(StringComparer.OrdinalIgnoreCase)
    {
        "XLim", "YLim", "ZLim", "XTick", "YTick", "ZTick", "XTickLabel", "YTickLabel", "ZTickLabel",
        "XMinorTickValues", "YMinorTickValues", "ZMinorTickValues",
    };

    /// <summary>
    /// Remembers what a property read before a MATLAB-dialect script first wrote it, on an axes, one
    /// of its rulers or one of its texts (open item 354, ADR 0395): R2025b's replacing plot puts back
    /// everything but the axes' place (probe p9cb, 67 properties: the colour, fonts, line width, grid
    /// and tick styles, orders, colormap, limits' and ticks' modes, aspect ratios, interaction flags),
    /// and so does <c>cla reset</c>. A property with a mode is remembered with its mode, which is
    /// written back last. Only a script's writes count: a default a new object takes is not one.
    /// </summary>
    private static void RememberReplacedPrior354(JgsHandleEntry entry, GraphicsProperty property)
    {
        if (t_quietPriors354 > 0 || !JgsRunningDialect.ThreadIsMatlab || KeptOnReplace354.Contains(property.Name))
        {
            return;
        }

        AxesModel? axes = entry.Target switch
        {
            AxesModel own => own,
            AxisModel { Parent: AxesModel holder } => holder,
            JgsTextLabel { Owner: AxesModel holder } => holder,
            JgsTextLabel { Owner: AxisModel { Parent: AxesModel holder } } => holder,
            _ => null,
        };
        if (axes is null || axes.IsPolar || (entry.Target is AxisModel && !RulerStyles354.Contains(property.Name)))
        {
            return;
        }

        // A limit, a tick list or a tick label list is the ruler's data as much as the axes': it is
        // put back by its mode alone, which the replacing plot's own reset of the rulers completes. A
        // categorical or datetime ruler's values written back to the numeric one a reset makes would
        // be wrong in kind (oi_categorical_ruler).
        if (RulerDataNames354.Contains(property.Name))
        {
            if (TryFind(entry.Target, property.Name + "Mode", out GraphicsProperty dataMode) && dataMode.Write is not null)
            {
                Dictionary<GraphObject, Dictionary<string, JgsValue>> held = ReplacedPriors354.GetOrCreateValue(axes);
                if (!held.TryGetValue(entry.Target, out Dictionary<string, JgsValue>? modes))
                {
                    held[entry.Target] = modes = new Dictionary<string, JgsValue>(StringComparer.OrdinalIgnoreCase);
                }

                // 'auto', as on a fresh axes, whatever it read when first written: a categorical
                // ruler's writes set it without passing this table (oi_categorical_ruler).
                modes[dataMode.Name] = JgsValue.Str("auto");
            }

            return;
        }

        Dictionary<GraphObject, Dictionary<string, JgsValue>> written = ReplacedPriors354.GetOrCreateValue(axes);
        if (!written.TryGetValue(entry.Target, out Dictionary<string, JgsValue>? priors))
        {
            written[entry.Target] = priors = new Dictionary<string, JgsValue>(StringComparer.OrdinalIgnoreCase);
        }

        Remember(property);
        if (!property.Name.EndsWith("Mode", StringComparison.OrdinalIgnoreCase)
            && TryFind(entry.Target, property.Name + "Mode", out GraphicsProperty mode) && mode.Write is not null)
        {
            Remember(mode);
        }

        void Remember(GraphicsProperty named)
        {
            if (priors.ContainsKey(named.Name))
            {
                return;
            }

            // A limit's, a tick list's or a tick label list's mode written itself goes back to 'auto'.
            if (named.Name.EndsWith("Mode", StringComparison.OrdinalIgnoreCase)
                && RulerDataNames354.Contains(named.Name[..^4]))
            {
                priors[named.Name] = JgsValue.Str("auto");
                return;
            }

            try
            {
                JgsValue prior = named.Read(entry);
                JgsLifetime.Pin(prior);
                priors[named.Name] = JgsValue.Share(prior);
            }
            catch (JgsException)
            {
                // A property that cannot be read now is not put back.
            }
        }
    }

    /// <summary>
    /// Writes back what <see cref="RememberReplacedPrior354"/> kept for an axes, in a MATLAB-dialect
    /// script: a replacing plot (<c>JG.AxesEmptying</c>) and <c>cla reset</c>. A mode goes last, so a
    /// limit or a tick list written back is automatic again.
    /// </summary>
    internal static void RestoreReplacedPriors354(AxesModel axes)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || !ReplacedPriors354.TryGetValue(axes, out var written))
        {
            return;
        }

        ReplacedPriors354.Remove(axes);
        t_quietPriors354++;
        try
        {
            foreach (bool modes in (ReadOnlySpan<bool>)[false, true])
            {
                foreach ((GraphObject target, Dictionary<string, JgsValue> priors) in written)
                {
                    if (!JgsHandleRegistry.TryGetEntry(target, out JgsHandleEntry? entry))
                    {
                        entry = target is AxesModel ? JgsHandleRegistry.EntryFor(target) : null;
                    }

                    if (entry is null)
                    {
                        continue;
                    }

                    foreach ((string name, JgsValue prior) in priors)
                    {
                        if (name.EndsWith("Mode", StringComparison.OrdinalIgnoreCase) != modes
                            || !TryFind(target, name, out GraphicsProperty property) || property.Write is null)
                        {
                            continue;
                        }

                        try
                        {
                            property.Write(entry, prior, 0, 0);
                        }
                        catch (JgsException)
                        {
                            // A value the object no longer takes (its kind changed) is left as it is.
                        }
                    }
                }
            }
        }
        finally
        {
            t_quietPriors354--;
        }
    }

    /// <summary>Runs <paramref name="write"/> as no script's write: what it changes is not put back by a replacing plot.</summary>
    internal static void QuietPriors354(Action write)
    {
        t_quietPriors354++;
        try
        {
            write();
        }
        finally
        {
            t_quietPriors354--;
        }
    }
}
