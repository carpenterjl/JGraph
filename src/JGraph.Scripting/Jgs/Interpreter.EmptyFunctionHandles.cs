namespace JGraph.Scripting.Jgs;

/// <summary>
/// R2025b's empty <c>function_handle</c> in <c>cat</c> and under a subscript (open item 388, ADR 0413,
/// probes p12f1 to p12f6).
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>
    /// Whether <c>cat</c>'s pieces hold a function handle, empty or not, and nothing that takes the
    /// join before a handle does (a table, an object, a sparse matrix, a .NET value, an MException).
    /// </summary>
    internal static bool CatTakesFunctionHandles(IReadOnlyList<JgsValue> pieces)
    {
        bool any = false;
        foreach (JgsValue piece in pieces)
        {
            if (piece.Type is JgsType.Table or JgsType.Object or JgsType.Sparse or JgsType.External || JgsBuiltins.IsExceptionValue(piece))
            {
                return false;
            }

            any |= piece.Type == JgsType.Function || JgsBuiltins.IsEmptyFunctionHandle(piece);
        }

        return any;
    }

    /// <summary>
    /// <c>cat(dim, ...)</c> of function handles as R2025b answers it (probes p12f5, p12f6). A string is
    /// the conversion to string; anything else that is not an empty is the conversion to a handle.
    /// Then the pieces join as <c>cat</c> joins arrays, a handle standing as one element: a 0-by-0 is
    /// left out unless every piece is one, and the rest must agree but along <paramref name="dim"/>
    /// (<c>MATLAB:catenate:dimensionMismatch</c>: <c>cat(1, G03, @sin)</c>, where the bracket leaves
    /// the 0-by-3 out). One element is that handle; more, or an empty wider or taller than one, are an
    /// array of handles and refused (<c>cat(3, G, G)</c> is 0-by-0-by-2).
    /// </summary>
    internal static JgsValue CatFunctionHandles(int dim, IReadOnlyList<JgsValue> pieces, int line, int col)
    {
        if (pieces.Any(static piece => piece.IsStringArray))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:invalidConversion",
                "Conversion to string from function_handle is not possible.");
        }

        if (pieces.FirstOrDefault(static piece => piece.Type != JgsType.Function && !IsDroppedInBracket(piece)) is { } other)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:UnableToConvert",
                $"The following error occurred converting from {JgsBuiltins.ClassOf(other, JgsDialect.Matlab)} to function_handle:\nToo many output arguments.");
        }

        List<int[]> shapes = [.. pieces.Select(static piece => piece.Type == JgsType.Function ? new[] { 1, 1 }
            : piece.Type == JgsType.String ? [piece.AsString.Length == 0 ? 0 : 1, piece.AsString.Length]
            : piece.Dims)];
        List<int[]> kept = [.. shapes.Where(static shape => shape is not [0, 0])];
        if (kept.Count == 0)
        {
            kept = shapes;
        }

        int rank = Math.Max(dim, kept.Max(static shape => shape.Length));
        int[] joined = new int[rank];
        for (int i = 0; i < kept.Count; i++)
        {
            for (int d = 0; d < rank; d++)
            {
                int extent = d < kept[i].Length ? kept[i][d] : 1;
                if (d == dim - 1)
                {
                    joined[d] = i == 0 ? extent : joined[d] + extent;
                }
                else if (i == 0)
                {
                    joined[d] = extent;
                }
                else if (joined[d] != extent)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:catenate:dimensionMismatch",
                        "Dimensions of arrays being concatenated are not consistent.");
                }
            }
        }

        long count = joined.Aggregate(1L, static (product, extent) => product * extent);
        if (count == 1)
        {
            return pieces.First(static piece => piece.Type == JgsType.Function);
        }

        return count > 1 || joined.Any(static extent => extent > 1)
            ? throw JgsBuiltins.NonScalarFunctionHandles(line, col)
            : JgsBuiltins.EmptyFunctionHandleOfSize(joined);
    }

    /// <summary>
    /// A subscript into an empty function handle (probes p12f1, p12f4): the picks are an array's over a
    /// stand-in of its shape, and the answer is the empty handle of their shape (<c>G(:)</c> is 0-by-1,
    /// <c>G03(:, 2:3)</c> 0-by-2). R2025b's refusals say "array bounds": a linear subscript past the end
    /// is "Index exceeds array bounds.", and one by position names no bound when the bound is 0.
    /// </summary>
    private JgsValue IndexEmptyFunctionHandle(JgsValue target, IReadOnlyList<Expr> subscripts, Node at, JgsEnvironment env)
    {
        JgsValue picks;
        try
        {
            picks = IndexInto(JgsMatrix.FromColumnMajorDims([], target.Dims), subscripts, at, env);
        }
        catch (JgsRuntimeException refused) when (refused.Identifier == "MATLAB:badsubscript")
        {
            string message = refused.Message.StartsWith("Index exceeds the number of array elements.", StringComparison.Ordinal)
                ? "Index exceeds array bounds."
                : refused.Message.EndsWith(" Index must not exceed 0.", StringComparison.Ordinal)
                    ? refused.Message[..^" Index must not exceed 0.".Length]
                    : refused.Message;
            throw new JgsRuntimeException(refused.Line, refused.Column, refused.Identifier, message);
        }

        return JgsBuiltins.EmptyFunctionHandleOfSize(picks.Dims);
    }
}
