using System.Runtime.CompilerServices;
using JGraph.Api;
using JGraph.Core.Model;
using JGraph.Core.Primitives;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The graphics leftovers of ADR 0403 in the property layer (open item 372, ADR 0409): a figure's own
/// <c>CurrentAxes</c> and the figure properties R2025b's <c>set(h)</c> lists as writable, the minor
/// ticks a scale turns on, and the names a MATLAB-dialect <c>set(h)</c> leaves out.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    /// <summary>The figure properties R2025b writes that this build only read before ADR 0409.</summary>
    private static readonly HashSet<string> FigureWritesMatlab372 = new(StringComparer.Ordinal)
    {
        "CurrentAxes", "CurrentObject", "CurrentPoint", "PointerShapeCData", "PointerShapeHotSpot",
    };

    /// <summary>A figure's pointer shape, as a MATLAB-dialect script last wrote it (16 or 32 square, column-major).</summary>
    private static readonly ConditionalWeakTable<FigureModel, double[]> PointerShapes372 = new();

    /// <summary>A figure's pointer hot spot, as a MATLAB-dialect script last wrote it.</summary>
    private static readonly ConditionalWeakTable<FigureModel, double[]> PointerHotSpots372 = new();

    /// <summary>
    /// Whether <c>set(h)</c> lists the property as one a script can write: it has a writer, and it is
    /// not one of the dialect's exceptions - R2025b's axes <c>NextSeriesIndex</c> is read-only, and the
    /// JGS dialect's figure keeps the five figure properties it only read (open item 372, ADR 0409).
    /// </summary>
    internal static bool ListsAsWritable372(object target, GraphicsProperty property) =>
        property.Write is not null
        && !(JgsRunningDialect.ThreadIsMatlab
            ? target is AxesModel && property.Name == "NextSeriesIndex"
            : target is FigureModel && FigureWritesMatlab372.Contains(property.Name));

    /// <summary>The last word of the property table for open item 372, after open item 369's.</summary>
    private static void AddLeftovers372(Type type, IDictionary<string, GraphicsProperty> table)
    {
        if (typeof(FigureModel).IsAssignableFrom(type))
        {
            AddFigureWrites372(table);
        }
        else if (typeof(AxesModel).IsAssignableFrom(type))
        {
            foreach (string letter in (string[])["X", "Y", "Z"])
            {
                ScaleTurnsMinorTicks372(table, letter + "Scale", letter + "MinorTick");
            }

            if (table.TryGetValue("NextSeriesIndex", out GraphicsProperty? next) && next.Write is { } write)
            {
                table["NextSeriesIndex"] = new GraphicsProperty(next.Name, next.Read, (entry, value, line, col) =>
                {
                    if (JgsRunningDialect.ThreadIsMatlab)
                    {
                        throw ReadOnly372(next.Name, "Axes", line, col);
                    }

                    write(entry, value, line, col);
                })
                {
                    Listed = next.Listed, Words = next.Words, OnlyWhen = next.OnlyWhen,
                };
            }
        }
        else if (typeof(AxisModel).IsAssignableFrom(type))
        {
            // A MATLAB-dialect ruler's MinorTick is its axes' XMinorTick (or Y, Z), where it was a
            // stand-in value of its own (probe pf: ax.XAxis.Scale = 'log' reads on in both).
            if (!table.ContainsKey("MinorTick"))
            {
                table["MinorTick"] = new GraphicsProperty("MinorTick",
                    entry => OnOff(Ruler(entry).ShowMinorTicks),
                    (entry, value, line, col) => Ruler(entry).ShowMinorTicks = ToOnOff("MinorTick", value, line, col))
                {
                    OnlyWhen = static _ => JgsRunningDialect.ThreadIsMatlab,
                };
            }

            ScaleTurnsMinorTicks372(table, "Scale", "MinorTick");
        }
    }

    private static JgsRuntimeException ReadOnly372(string name, string classWord, int line, int col) =>
        new(line, col, "MATLAB:class:SetProhibited",
            $"Unable to set the '{name}' property of class ''{classWord}'' because it is read-only.");

    /// <summary>
    /// R2025b's scale write (probes pe, pf): a ruler's minor ticks turn on when its scale becomes
    /// <c>'log'</c> and off when it becomes <c>'linear'</c>, whatever they were; writing the scale it
    /// already has leaves them. <c>axes('XScale', 'log', 'XMinorTick', 'off')</c> keeps them off, being
    /// two writes in order. The JGS dialect's scale leaves the minor ticks alone, as ever.
    /// </summary>
    private static void ScaleTurnsMinorTicks372(IDictionary<string, GraphicsProperty> table, string scaleName, string minorName)
    {
        if (!table.TryGetValue(scaleName, out GraphicsProperty? scale) || scale.Write is not { } write)
        {
            return;
        }

        table[scaleName] = new GraphicsProperty(scale.Name, scale.Read, (entry, value, line, col) =>
        {
            if (!JgsRunningDialect.ThreadIsMatlab)
            {
                write(entry, value, line, col);
                return;
            }

            string before = ScaleWord372(scale, entry);
            write(entry, value, line, col);
            string after = ScaleWord372(scale, entry);
            if (!string.Equals(before, after, StringComparison.OrdinalIgnoreCase)
                && TryFind(entry.Target, minorName, out GraphicsProperty minor) && minor.Write is { } turn)
            {
                turn(entry, JgsValue.Str(after.Equals("log", StringComparison.OrdinalIgnoreCase) ? "on" : "off"), line, col);
            }
        })
        {
            Listed = scale.Listed, Words = scale.Words, OnlyWhen = scale.OnlyWhen,
        };
    }

    private static string ScaleWord372(GraphicsProperty scale, JgsHandleEntry entry)
    {
        try
        {
            JgsValue word = scale.Read(entry);
            return word.Type == JgsType.String ? word.AsString : string.Empty;
        }
        catch (JgsException)
        {
            return string.Empty;
        }
    }

    // --- a figure's writes ---------------------------------------------------------------------------

    /// <summary>
    /// The figure properties R2025b's <c>set(h)</c> lists that this build only read (probe pg):
    /// <c>CurrentAxes</c> (the figure's own, kept apart from the session's, <see cref="JG.FigureCurrentAxes"/>),
    /// <c>CurrentObject</c>, <c>CurrentPoint</c>, <c>PointerShapeCData</c> and <c>PointerShapeHotSpot</c>,
    /// with R2025b's refusals. Writable in the MATLAB dialect only.
    /// </summary>
    private static void AddFigureWrites372(IDictionary<string, GraphicsProperty> table)
    {
        Replace372(table, "CurrentAxes",
            old => entry =>
            {
                var figure = (FigureModel)entry.Target;
                if (!JgsRunningDialect.ThreadIsMatlab || figure.Axes.Count == 0)
                {
                    return old(entry);
                }

                AxesModel? axes = JG.CurrentAxesOrNull is { } current && ReferenceEquals(current.Parent, figure)
                    ? current
                    : JG.FigureCurrentAxes(figure);
                return axes is null ? old(entry) : JgsHandleRegistry.For(axes);
            },
            (entry, value, line, col) =>
            {
                var figure = (FigureModel)entry.Target;
                if (IsEmptyValue(value))
                {
                    return; // R2025b's figure keeps a current axes while it has one
                }

                if (!JgsHandleRegistry.TryGet(value, out JgsHandleEntry? named))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:datatypes:handleoremptydatatype:InvalidHGHandle",
                        "Error setting property 'CurrentAxes' of class 'Figure': The value set for this property must be a valid HG handle.");
                }

                if (named.Target is not AxesModel axes || !ReferenceEquals(axes.Parent, figure))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:Figure:BadCurrentAxesInvalidChildHandle",
                        "Axes must be an existing child of figure.");
                }

                if (ReferenceEquals(JG.CurrentFigureOrNull, figure))
                {
                    JG.MakeCurrent(axes);
                }
                else
                {
                    JG.RememberAxes(axes);
                }
            });

        Replace372(table, "CurrentObject", static old => old,
            (entry, value, line, col) =>
            {
                if (IsEmptyValue(value))
                {
                    JgsGraphicsCallbackState.RecordClick(null);
                    return;
                }

                if (!JgsHandleRegistry.TryGet(value, out JgsHandleEntry? named) || named.Target is not GraphObject clicked)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:datatypes:handleoremptydatatype:InvalidHGHandle",
                        "Error setting property 'CurrentObject' of class 'Figure': The value set for this property must be a valid HG handle.");
                }

                JgsGraphicsCallbackState.RecordClick(clicked);
            });

        Replace372(table, "CurrentPoint", static old => old,
            (entry, value, line, col) =>
            {
                var figure = (FigureModel)entry.Target;
                if (value.Type is not (JgsType.Array or JgsType.Number or JgsType.Bool) || value.Rows != 1 || value.Cols != 2)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:datatypes:Point2dDataType:ArrayShape",
                        "Error setting property 'CurrentPoint' of class 'Figure': Input must be 1x2");
                }

                double[] point = JgsBuiltins.ToDoubles("CurrentPoint", value, line, col);
                figure.CurrentPointPx = new Point2D(point[0], figure.Size.Height - point[1]);
            });

        Replace372(table, "PointerShapeCData",
            old => entry => PointerShapes372.TryGetValue((FigureModel)entry.Target, out double[]? shape)
                ? JgsMatrix.FromColumnMajor((double[])shape.Clone(), shape.Length == 1024 ? 32 : 16, shape.Length == 1024 ? 32 : 16)
                : old(entry),
            (entry, value, line, col) =>
            {
                double[]? shape = value.Type == JgsType.Array && value.Rows == value.Cols
                    && value.Rows is 16 or 32 && !value.IsNd
                    ? JgsBuiltins.ToDoubles("PointerShapeCData", value, line, col)
                    : null;
                if (shape is null || shape.Any(static v => !double.IsNaN(v) && v is not (1 or 2)))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:hg:shaped_arrays:PointerShapeCDataPredicate",
                        "Error setting property 'PointerShapeCData' of class 'Figure': Value must be a 16x16 or 32x32 array containing only the values 1, 2 and NaN.");
                }

                PointerShapes372.AddOrUpdate((FigureModel)entry.Target, shape);
            });

        Replace372(table, "PointerShapeHotSpot",
            old => entry => PointerHotSpots372.TryGetValue((FigureModel)entry.Target, out double[]? spot)
                ? Row(spot[0], spot[1])
                : old(entry),
            (entry, value, line, col) =>
            {
                double[]? spot = value.Type == JgsType.Array && value.Rows == 1 && value.Cols == 2 && !value.IsNd
                    ? JgsBuiltins.ToDoubles("PointerShapeHotSpot", value, line, col)
                    : null;
                if (spot is null || spot.Any(static v => !(v >= 1 && v <= 32)))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:hg:shaped_arrays:PointerShapeHotSpotSize",
                        "Error setting property 'PointerShapeHotSpot' of class 'Figure': Value must be a 1x2 vector of type double in which both values are in the range [1 32].");
                }

                PointerHotSpots372.AddOrUpdate((FigureModel)entry.Target, spot);
            });
    }

    /// <summary>
    /// Gives a figure property a new reading and a writer that answers in the MATLAB dialect and
    /// refuses as read-only in the JGS dialect, as it did before ADR 0409.
    /// </summary>
    private static void Replace372(
        IDictionary<string, GraphicsProperty> table,
        string name,
        Func<Func<JgsHandleEntry, JgsValue>, Func<JgsHandleEntry, JgsValue>> read,
        Action<JgsHandleEntry, JgsValue, int, int> write)
    {
        if (!table.TryGetValue(name, out GraphicsProperty? old))
        {
            return;
        }

        Action<JgsHandleEntry, JgsValue, int, int>? previous = old.Write;
        table[name] = new GraphicsProperty(old.Name, read(old.Read), (entry, value, line, col) =>
        {
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                write(entry, value, line, col);
            }
            else if (previous is not null)
            {
                previous(entry, value, line, col);
            }
            else
            {
                throw ReadOnly372(old.Name, "Figure", line, col);
            }
        })
        {
            Listed = old.Listed, Words = old.Words, OnlyWhen = old.OnlyWhen,
        };
    }
}
