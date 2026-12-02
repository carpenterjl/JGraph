namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>cat(1|2, ...)</c>'s strictness about empties in MATLAB code (open item 358, ADR 0390).
/// </summary>
/// <remarks>
/// Measured in R2025b 25.2 (lane 9E's probe_empty and probe_b2): where the bracket and
/// <c>vertcat</c>/<c>horzcat</c> leave an empty out (<c>[zeros(1, 0); 1 2 3]</c> is 1-by-3) or settle a
/// join of empties (<c>[zeros(0, 3); zeros(1, 0)]</c> is 0-by-3), <c>cat(1, ...)</c> and
/// <c>cat(2, ...)</c> leave out only a 0-by-0 and refuse any other disagreement as
/// <c>MATLAB:catenate:dimensionMismatch</c> — <c>cat(1, zeros(1, 0), [1 2 3])</c>,
/// <c>cat(1, zeros(0, 1), zeros(1, 0))</c>, <c>cat(1, cell(0, 1), cell(1, 0))</c> — for numbers,
/// logicals, chars and cells alike. A join with no empty but a 0-by-0 keeps the bracket's road.
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>Whether <c>cat(dim, pieces...)</c> holds an empty other than 0-by-0 and pieces that disagree.</summary>
    internal static bool CatStrictlyDisagrees(int dim, IReadOnlyList<JgsValue> pieces)
    {
        static bool Eligible(JgsValue v) =>
            v.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Cell
            || (v.Type == JgsType.String && !v.IsStringArray)
            || (v.Type == JgsType.Array && !v.IsStringArray && !v.IsTime && !v.IsCategorical);

        bool anyShapedEmpty = false;
        var kept = new List<int[]>(pieces.Count);
        foreach (JgsValue piece in pieces)
        {
            if (!Eligible(piece))
            {
                return false;
            }

            int[] dims = SizeDims(piece);
            bool empty = Array.Exists(dims, static d => d == 0);
            bool zeroByZero = dims.Length == 2 && dims[0] == 0 && dims[1] == 0;
            anyShapedEmpty |= empty && !zeroByZero;
            if (!zeroByZero)
            {
                kept.Add(dims);
            }
        }

        if (!anyShapedEmpty || kept.Count < 2)
        {
            return false;
        }

        int rank = Math.Max(dim, kept.Max(static d => d.Length));
        for (int d = 0; d < rank; d++)
        {
            if (d == dim - 1)
            {
                continue;
            }

            int first = d < kept[0].Length ? kept[0][d] : 1;
            foreach (int[] dims in kept)
            {
                if ((d < dims.Length ? dims[d] : 1) != first)
                {
                    return true;
                }
            }
        }

        return false;
    }
}
