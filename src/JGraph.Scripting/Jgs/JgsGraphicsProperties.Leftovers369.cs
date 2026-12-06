using JGraph.Core.Model;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The graphics leftovers of ADR 0395 in the property layer (open item 369, ADR 0403): the box and
/// grids a fresh MATLAB-dialect axes reads.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    /// <summary>
    /// R2025b's fresh axes (probe p10a_def): <c>Box</c>, <c>XGrid</c>, <c>YGrid</c> and <c>ZGrid</c> all
    /// <c>'off'</c>, whether <c>axes</c>, <c>gca</c>, <c>subplot</c>, <c>nexttile</c> or a maker that adds
    /// without replacing (<c>line</c>, <c>patch</c>, <c>text</c>, <c>rectangle</c>) made it, and in a
    /// <c>uiaxes</c>; the root's <c>factoryAxesBox</c> and <c>factoryAxesXGrid</c> read the same. A
    /// replacing 2-D maker turns the box on itself (this build's replacing reset), the 3-D makers turn
    /// the grids on. The JGS dialect keeps the box and grid it has always drawn. Runs before the
    /// figure takes the axes in, so a default held above it (<c>DefaultAxesBox</c>) still wins.
    /// </summary>
    private static void GiveMatlabFreshLook369(AxesModel axes)
    {
        if (!JgsRunningDialect.ThreadRunsMatlab)
        {
            return;
        }

        axes.FrameVisible = false;
        axes.Grid.ShowMajorX = false;
        axes.Grid.ShowMajorY = false;
        axes.Grid.ShowMajorZ = false;
    }

    /// <summary>
    /// The box an axes reads at its default: <c>DefaultAxesBox</c> held above it, or off. What a
    /// replacing maker that leaves the box alone (<c>scatter</c>, <c>surf</c>) leaves it at.
    /// </summary>
    internal static bool DefaultBox369(AxesModel axes)
    {
        if (HolderAbove(axes) is { } holder && NearestDefault(holder, "Axes", "Box") is { } held)
        {
            try
            {
                return ToOnOff("Box", held, 0, 0);
            }
            catch (JgsException)
            {
                // A default the axes cannot read is no default.
            }
        }

        return false;
    }

    /// <summary>
    /// What R2025b's replacing <c>newplot</c> puts back that this build's replacing reset writes as
    /// off whatever the defaults say: the three grids, at <c>DefaultAxesXGrid</c> and its kin when one
    /// is held above the axes (probe p10a_def). Runs after the reset, in a MATLAB-dialect script.
    /// </summary>
    internal static void ReapplyGridDefaults369(AxesModel axes)
    {
        if (!s_anyDefaults || HolderAbove(axes) is not { } holder)
        {
            return;
        }

        JgsHandleEntry? entry = null;
        foreach (string name in (string[])["XGrid", "YGrid", "ZGrid"])
        {
            if (NearestDefault(holder, "Axes", name) is not { } held)
            {
                continue;
            }

            t_quietPriors354++; // a default put back is no script's write (ADR 0395)
            try
            {
                Set(entry ??= JgsHandleRegistry.EntryFor(axes), name, held, 0, 0);
            }
            catch (JgsException)
            {
                // A default the axes cannot take is not the plot's failure.
            }
            finally
            {
                t_quietPriors354--;
            }
        }
    }

    /// <summary>
    /// The last word of the property table for open item 369, after ADR 0395's: a MATLAB-dialect
    /// tiled layout reads its inner box as <c>Position</c> and <c>InnerPosition</c>, and takes
    /// <c>'none'</c> for <c>Padding</c>, as R2025b's does (see <see cref="ArrangeR2025b369"/>).
    /// </summary>
    private static void AddLeftovers369(Type type, IDictionary<string, GraphicsProperty> table)
    {
        if (type != typeof(TiledLayoutModel))
        {
            return;
        }

        foreach (string name in (string[])["Position", "InnerPosition"])
        {
            if (table.TryGetValue(name, out GraphicsProperty? old))
            {
                table[name] = new GraphicsProperty(old.Name,
                    entry => LayoutInner369((TiledLayoutModel)entry.Target) is { } inner ? FlipRow(inner) : old.Read(entry),
                    old.Write)
                {
                    Listed = old.Listed, Words = old.Words, OnlyWhen = old.OnlyWhen,
                };
            }
        }

        if (table.TryGetValue("Padding", out GraphicsProperty? padding) && padding.Write is { } write)
        {
            table["Padding"] = new GraphicsProperty(padding.Name,
                padding.Read,
                (entry, value, line, col) =>
                {
                    if (JgsRunningDialect.ThreadIsMatlab && JgsBuiltins.IsTextScalar(value)
                        && JgsBuiltins.StrOf("Padding", value, line, col).Equals("none", StringComparison.OrdinalIgnoreCase))
                    {
                        var layout = (TiledLayoutModel)entry.Target;
                        layout.Padding = TilePaddingMode.None;
                        layout.Arrange();
                        return;
                    }

                    write(entry, value, line, col);
                })
            {
                Listed = padding.Listed, Words = padding.Words, OnlyWhen = padding.OnlyWhen,
            };
        }
    }

    /// <summary>A fresh axes for the factory table: R2025b's look in a MATLAB-dialect script.</summary>
    private static AxesModel FreshLookedAxes369()
    {
        var axes = new AxesModel();
        GiveMatlabFreshLook369(axes);
        return axes;
    }
}
