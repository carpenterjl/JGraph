namespace JGraph.Scripting.Jgs;

/// <summary>
/// The empty char R2025b's <c>char</c> makes of an empty string array (open item 373, ADR 0410; probe p11b5 cs1 to
/// cs32): a string array of size <c>[d1 d2 ... dn]</c> is a char of <c>[d1 L d2 ... dn]</c> without trailing ones,
/// where L is the longest text (none here), and a column <c>[d1 L]</c>, so <c>char(strings(0))</c> is 0-by-0-by-0.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>The size of <c>char</c> of an empty string array of size <paramref name="dims"/>.</summary>
    internal static int[] EmptyStringCharShape(int[] dims)
    {
        if (dims.Length == 2 && dims[1] == 1)
        {
            return [dims[0], 0];
        }

        var shape = new List<int>(dims.Length + 1) { dims[0], 0 };
        shape.AddRange(dims.Skip(1));
        while (shape.Count > 2 && shape[^1] == 1)
        {
            shape.RemoveAt(shape.Count - 1);
        }

        return [.. shape];
    }

    /// <summary>An empty char of any size: <see cref="EmptyChar"/> for two dimensions, an N-D one past them.</summary>
    internal static JgsValue EmptyCharOfShape(int[] shape)
    {
        if (shape.Length == 2)
        {
            return EmptyChar(shape[0], shape[1]);
        }

        JgsValue empty = JgsMatrix.FromColumnMajor([], 0, 0);
        empty.ReshapeDims(shape);
        return empty.MarkCharMatrix();
    }
}
