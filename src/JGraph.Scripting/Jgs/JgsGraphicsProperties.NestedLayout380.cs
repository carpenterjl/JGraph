using JGraph.Core.Model;
using JGraph.Core.Primitives;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The property layer's part of a tiled layout nested in a tile (open item 380, ADR 0416): its
/// <c>Layout</c>, the place it holds in its outer layout, and its <c>OuterPosition</c> in its outer
/// layout's frame. Its <c>Position</c> and <c>InnerPosition</c> read through
/// <see cref="LayoutInner369"/>, which knows the frame.
/// </summary>
internal static partial class JgsGraphicsProperties
{
    /// <summary>The last word of the property table for open item 380, after open item 372's.</summary>
    private static void AddNestedLayout380(Type type, IDictionary<string, GraphicsProperty> table)
    {
        if (type != typeof(TiledLayoutModel))
        {
            return;
        }

        // A nested layout's Layout is its place, a TiledChartLayoutOptions (probe pa); a layout in a
        // figure or a panel keeps the empty answer.
        if (table.TryGetValue("Layout", out GraphicsProperty? place))
        {
            table["Layout"] = new GraphicsProperty(place.Name,
                entry => entry.Target is TiledLayoutModel { Outer: not null } nested
                    ? JgsHandleRegistry.For(nested.LayoutOptions)
                    : place.Read(entry),
                place.Write)
            {
                Listed = place.Listed, Words = place.Words, OnlyWhen = place.OnlyWhen,
            };
        }

        // A nested layout is held by its inner box, which its outer layout gives it (probe pa: R2025b
        // reads 'innerposition' there, 'outerposition' on a layout in a figure).
        if (table.TryGetValue("PositionConstraint", out GraphicsProperty? constraint))
        {
            table["PositionConstraint"] = new GraphicsProperty(constraint.Name,
                entry => entry.Target is TiledLayoutModel { Outer: not null } && JgsRunningDialect.ThreadIsMatlab
                    ? JgsValue.Str("innerposition")
                    : constraint.Read(entry),
                constraint.Write)
            {
                Listed = constraint.Listed, Words = constraint.Words, OnlyWhen = constraint.OnlyWhen,
            };
        }

        // In the MATLAB dialect its OuterPosition is the box its padding makes around its Position, as
        // a fraction of its outer layout's OuterPosition (probes pa, pc). A layout in a figure takes an
        // OuterPosition written, the box it lays its grid in (probe pd, frame_set); a nested one's is
        // its outer layout's to give, and stays read-only.
        if (table.TryGetValue("OuterPosition", out GraphicsProperty? outer))
        {
            table["OuterPosition"] = new GraphicsProperty(outer.Name,
                entry => LayoutOuter380((TiledLayoutModel)entry.Target) is { } box ? FlipRow(box) : outer.Read(entry),
                outer.Write ?? ((entry, value, line, col) =>
                {
                    var layout = (TiledLayoutModel)entry.Target;
                    if (layout.Outer is not null)
                    {
                        throw new JgsRuntimeException(line, col,
                            "A layout in a tile is placed by the layout it stands in; set its Layout.Tile and Layout.TileSpan.");
                    }

                    double[] given = Numbers("OuterPosition", value, 4, line, col);
                    layout.Bounds = FlipRect(new Rect2D(given[0], given[1], given[2], given[3]));
                    layout.Arrange();
                }))
            {
                Listed = outer.Listed, Words = outer.Words, OnlyWhen = outer.OnlyWhen,
            };
        }
    }

    /// <summary>
    /// R2025b's refusal of a value written to a <c>TiledChartLayoutOptions</c>' <c>Tile</c>, an axes'
    /// and a nested layout's alike (probe pg of lane 12B): a number that is not a whole one from 1 below
    /// <c>intmax</c>, and a logical. Null for any other value, which the setter goes on to read.
    /// </summary>
    internal static JgsRuntimeException? TileRefusal380(JgsValue value, int line, int col)
    {
        const string head = "Error setting property 'Tile' of class 'TiledChartLayoutOptions':\n";
        if (value.Type == JgsType.Bool)
        {
            return new JgsRuntimeException(line, col, "MATLAB:datatypes:TileDataType:ParseError", head + "Specified value is not a valid tile.");
        }

        if (value.Type == JgsType.Number && !(value.AsNumber >= 1 && value.AsNumber < int.MaxValue && Math.Floor(value.AsNumber) == value.AsNumber))
        {
            return new JgsRuntimeException(line, col, "MATLAB:datatypes:TileDataType:ValueNumber", head + "Tile must be a positive integer less than intmax.");
        }

        return null;
    }
}
