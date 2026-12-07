using JGraph.Api;
using JGraph.Core.Model;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The graphics leftovers of ADR 0403 on the making side (open item 372, ADR 0409): what the plotting
/// functions set on the axes they draw in, and <c>fieldnames</c> of a graphics handle.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// R2025b's <c>fieldnames(h)</c> of a graphics handle (probe pc): the names <c>properties(h)</c> and
    /// <c>get(h)</c> list, the visible added ones last, as a column; an array's first element's, a deleted
    /// object's class's, and <c>fieldnames(h, '-full')</c> the same. Null for anything else, and in the
    /// JGS dialect, whose <c>fieldnames</c> refuses a handle as ever.
    /// </summary>
    private static JgsValue? FieldNamesOfHandle372(IReadOnlyList<JgsValue> args)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || args.Count is < 1 or > 2
            || !(args[0].Type == JgsType.Number || (args[0].Type == JgsType.Array && args[0].ArrayLength > 0))
            || (args.Count == 2 && !(IsTextScalar(args[1]) && TextOf(args[1]) == "-full")))
        {
            return null;
        }

        JgsValue first = args[0].Type == JgsType.Number ? args[0] : args[0].ElementAt(0);
        if (HandleMembers(first) is not { } members)
        {
            return null;
        }

        return CellColumn(members.Properties.Concat(AddedPropertyNames(first)));
    }

    // --- what a maker sets on its axes ---------------------------------------------------------------

    /// <summary>The makers that make an axis logarithmic, and which (R2025b, probes pb and pf).</summary>
    private static readonly Dictionary<string, (bool X, bool Y)> LogMakers372 = new(StringComparer.Ordinal)
    {
        ["loglog"] = (true, true), ["semilogx"] = (true, false), ["semilogy"] = (false, true),
    };

    /// <summary>
    /// The makers whose axes R2025b fits tightly, held or not: <c>XLimitMethod</c>, <c>YLimitMethod</c>
    /// and <c>ZLimitMethod</c> <c>'tight'</c> (probes pf and ph).
    /// </summary>
    private static readonly string[] TightMakers372 = ["contour", "contourf", "contour3", "surfc", "meshc"];

    /// <summary>The makers whose axes R2025b fits tightly only when they replace it (not held, not <c>'replacechildren'</c>).</summary>
    private static readonly string[] TightWhenReplacingMakers372 =
    [
        "histogram2", "fplot", "fplot3", "fimplicit", "fimplicit3", "fcontour", "fsurf", "fmesh",
    ];

    /// <summary>The makers that make the data units equal when they replace the axes: <c>DataAspectRatio</c> <c>[1 1 1]</c> (probe ph).</summary>
    private static readonly string[] EqualMakers372 = ["pie"];

    /// <summary>The makers that put the axes' grid and ticks over their plot: <c>Layer</c> <c>'top'</c> (probes pb and pf).</summary>
    private static readonly string[] TopLayerMakers372 = ["contour", "contourf", "contour3"];

    /// <summary>The polar makers that turn their axes' box on, as a replacing 2-D maker does (probe pb).</summary>
    private static readonly string[] BoxedPolarMakers372 = ["polarplot", "polarhistogram"];

    /// <summary>The makers that turn the y axis downward, held or not: <c>spy</c> (probe pf).</summary>
    private static readonly string[] ReversingMakers372 = ["spy"];

    /// <summary>
    /// Wraps each maker of the lists above, in the MATLAB dialect only, so it leaves its axes as
    /// R2025b's does (open item 372, ADR 0409). Sits just after <c>SettleMakersAxes369</c> in the
    /// wrapper order, before <c>RefuseGroupsAtAxesVerbs</c>, so the refusals of a group or a deleted
    /// target still come first.
    /// </summary>
    private static void SettleMakersAxes372(JgsEnvironment env, JgsRunningDialect dialect)
    {
        IEnumerable<string> names = LogMakers372.Keys.Concat(TightMakers372).Concat(TightWhenReplacingMakers372).Concat(EqualMakers372).Concat(TopLayerMakers372)
            .Concat(BoxedPolarMakers372).Concat(ReversingMakers372).Distinct(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!env.Builtins.TryGet(name, out JgsValue existing) || existing.Type != JgsType.Function
                || existing.AsCallable is not BuiltinFunction inner)
            {
                continue;
            }

            string verb = name;
            JgsValue Settled(IReadOnlyList<JgsValue> args, Func<JgsValue> call) => dialect.IsMatlab
                ? SettleAxes372(verb, args, call)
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

    /// <summary>One maker's call, and what R2025b's leaves on the axes it drew in (see the lists above).</summary>
    private static JgsValue SettleAxes372(string verb, IReadOnlyList<JgsValue> args, Func<JgsValue> call)
    {
        AxesModel? named = args.Count > 0 && !IsTextScalar(args[0]) && JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? first)
            && first.Target is AxesModel given ? given : null;
        AxesModel? before = named ?? JG.CurrentAxesOrNull
            ?? (JG.CurrentFigureNumberOrZero > 0 && JG.CurrentFigure.Axes.Count > 0 ? JG.CurrentFigure.Axes[^1] : null);
        bool held = before is not null && before.Hold;
        AxisScaleType? xScale = before?.PrimaryXAxis.Scale;
        AxisScaleType? yScale = before?.PrimaryYAxis.Scale;

        JgsValue made = call();

        AxesModel? after = named ?? JG.CurrentAxesOrNull;
        if (after is null)
        {
            return made;
        }

        bool intoHeld = held && ReferenceEquals(after, before);
        bool replacing = !intoHeld && !after.ReplaceChildrenOnly;
        JgsHandleEntry entry = JgsHandleRegistry.EntryFor(after);

        // Written as a script's writes are, so the next replacing plot and cla reset put each back,
        // as R2025b's newplot does (ADR 0395's priors).
        void Write(string name, JgsValue value)
        {
            try
            {
                JgsGraphicsProperties.Set(entry, name, value, 0, 0);
            }
            catch (JgsException)
            {
                // An axes that does not take the word (a polar one for a Cartesian name) is left as it is.
            }
        }

        void Plainly(string name, string word) => Write(name, JgsValue.Str(word));

        if (LogMakers372.TryGetValue(verb, out (bool X, bool Y) log) && !after.IsPolar)
        {
            if (intoHeld)
            {
                // A held axes keeps its scales: semilogx into a linear axes draws on it linearly.
                after.PrimaryXAxis.Scale = xScale ?? after.PrimaryXAxis.Scale;
                after.PrimaryYAxis.Scale = yScale ?? after.PrimaryYAxis.Scale;
            }
            else
            {
                if (log.X)
                {
                    Plainly("XMinorTick", "on");
                }

                if (log.Y)
                {
                    Plainly("YMinorTick", "on");
                }
            }
        }

        if (!after.IsPolar && (TightMakers372.Contains(verb) || (replacing && TightWhenReplacingMakers372.Contains(verb))))
        {
            Plainly("XLimitMethod", "tight");
            Plainly("YLimitMethod", "tight");
            Plainly("ZLimitMethod", "tight");
        }

        if (replacing && !after.IsPolar && TopLayerMakers372.Contains(verb))
        {
            Plainly("Layer", "top");
        }

        if (replacing && !after.IsPolar && EqualMakers372.Contains(verb))
        {
            Write("DataAspectRatio", JgsMatrix.FromColumnMajor([1.0, 1.0, 1.0], 1, 3));
        }

        if (!intoHeld && after.IsPolar && BoxedPolarMakers372.Contains(verb))
        {
            Plainly("Box", "on");
        }

        if (!after.IsPolar && ReversingMakers372.Contains(verb))
        {
            Plainly("YDir", "reverse");
        }

        return made;
    }
}
