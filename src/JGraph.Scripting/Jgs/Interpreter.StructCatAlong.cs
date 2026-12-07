namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>cat(dim, s1, s2, ...)</c> of struct arrays past the second dimension in MATLAB code, which
/// R2025b's cell2mat.m reaches for an N-D cell of structs (open item 358, ADR 0390).
/// </summary>
/// <remarks>
/// Measured in R2025b 25.2 (lane 9E's tstruct and probe_misc): <c>cat(3, s1, s2)</c> is a 1-by-1-by-2
/// struct array, <c>cat(4, ...)</c> a 1-by-1-by-1-by-2 one; a 0-by-0 piece is left out
/// (<c>cat(3, s1, struct('a', {}))</c> is <c>s1</c>); the field sets must agree in any order
/// (<c>MATLAB:catenate:structFieldBad</c>), the first piece's order kept and each element's values
/// read by name; every dimension but <c>dim</c> must agree (<c>MATLAB:catenate:dimensionMismatch</c>).
/// </remarks>
internal sealed partial class Interpreter
{
    /// <summary>Whether a value is a plain struct or struct array (no class, not an object).</summary>
    internal static bool IsPlainStruct(JgsValue value) => value.Type == JgsType.Struct && value.ClassName is null;

    /// <summary>
    /// R2025b's refusal of a struct joined past the second dimension with a piece that is not one:
    /// <c>cat(3, struct('a', 1), 5)</c> and <c>cat(3, 5, struct('a', 1))</c> both convert the double to
    /// a struct and fail (ADR 0390). Null when no piece is a plain struct or every one is.
    /// </summary>
    internal static JgsRuntimeException? StructCatRefusal(IReadOnlyList<JgsValue> pieces, int line, int col)
    {
        if (!pieces.Any(IsPlainStruct) || pieces.All(IsPlainStruct))
        {
            return null;
        }

        string other = JgsBuiltins.ClassOf(pieces.First(static p => !IsPlainStruct(p)), JgsDialect.Matlab);
        return new JgsRuntimeException(line, col, "MATLAB:UnableToConvert",
            $"The following error occurred converting from {other} to struct:\nConversion to struct from {other} is not possible.");
    }

    /// <summary>
    /// The pieces <c>cat(dim, ...)</c> past the second dimension joins as struct arrays, or null (open item 375, ADR 0405,
    /// measured): a lone struct is itself (<c>cat(3, s1)</c>); a double empty stands as an empty struct array of its
    /// size, so a 0-by-0 one is left out (<c>cat(3, s1, [])</c>, <c>cat(4, [], s1, [])</c>) and any other must fit
    /// (<c>cat(3, s1, zeros(1, 0))</c> is <c>MATLAB:catenate:dimensionMismatch</c>); <c>struct([])</c>, which has no
    /// fields, is left out without the field check (<c>cat(3, s1, struct([]))</c> is <c>s1</c>, where
    /// <c>struct('b', {})</c> is <c>MATLAB:catenate:structFieldBad</c>). Null when no piece is a plain struct or a
    /// piece is anything else, which keeps ADR 0390's roads.
    /// </summary>
    internal static JgsValue[]? StructCatPieces(JgsValue[] pieces)
    {
        static bool Fieldless(JgsValue piece) =>
            IsPlainStruct(piece) && piece.Dims is [0, 0] && piece.AsStructArray.FieldNames.Length == 0;

        static bool DoubleEmpty(JgsValue piece) =>
            piece.Type == JgsType.Array && piece.ArrayLength == 0 && !piece.IsCharMatrix && !piece.IsStringArray
            && !piece.IsTime && !piece.IsCategorical && JgsBuiltins.ClassOf(piece, JgsDialect.Matlab) == "double";

        if (pieces.Length == 0 || !Array.Exists(pieces, IsPlainStruct)
            || !Array.TrueForAll(pieces, p => IsPlainStruct(p) || DoubleEmpty(p)))
        {
            return null;
        }

        JgsValue? model = Array.Find(pieces, p => IsPlainStruct(p) && !Fieldless(p));
        List<string> fields = model is null ? [] : [.. model.AsStructArray.FieldNames];
        var stood = new JgsValue[pieces.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            JgsValue piece = pieces[i];
            if (IsPlainStruct(piece) && !Fieldless(piece))
            {
                stood[i] = piece;
                continue;
            }

            int[] dims = piece.Dims;
            JgsValue empty = BuildStructArray([], fields, dims[0], dims.Length > 1 ? dims[1] : 1);
            if (dims.Length > 2)
            {
                empty.ReshapeDims(dims);
            }

            stood[i] = empty;
        }

        return stood;
    }

    /// <summary>The struct arrays joined along <paramref name="dim"/> (3 or more), as R2025b's cat joins them.</summary>
    internal JgsValue StructCatAlong(int dim, JgsValue[] pieces, int line, int col)
    {
        var at = new ArrayLiteral([]) { Line = line, Column = col };
        var fields = new List<string>();
        var kept = new List<JgsValue>(pieces.Length);
        foreach (JgsValue piece in pieces)
        {
            JoinFields(fields, piece.AsStructArray.FieldNames, at);
            int[] dims = piece.Dims;
            if (dims.Length == 2 && dims[0] == 0 && dims[1] == 0)
            {
                continue;
            }

            kept.Add(piece);
        }

        if (kept.Count == 0)
        {
            // cat(3, struct('a', {}), struct('a', {})) is 0-by-0-by-2, as cat(3, [], []) is.
            JgsValue none = BuildStructArray([], fields, 0, 0);
            var emptyDims = new int[dim];
            emptyDims[dim - 1] = pieces.Length;
            none.ReshapeDims(emptyDims);
            return none;
        }

        if (kept.Count == 1)
        {
            return kept[0];
        }

        int rank = dim;
        foreach (JgsValue piece in kept)
        {
            rank = Math.Max(rank, piece.Dims.Length);
        }

        int[] Padded(JgsValue piece)
        {
            int[] dims = piece.Dims;
            var padded = new int[rank];
            for (int d = 0; d < rank; d++)
            {
                padded[d] = d < dims.Length ? dims[d] : 1;
            }

            return padded;
        }

        int[] first = Padded(kept[0]);
        int[] result = (int[])first.Clone();
        result[dim - 1] = 0;
        foreach (JgsValue piece in kept)
        {
            int[] dims = Padded(piece);
            for (int d = 0; d < rank; d++)
            {
                if (d != dim - 1 && dims[d] != first[d])
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:catenate:dimensionMismatch",
                        "Dimensions of arrays being concatenated are not consistent.");
                }
            }

            result[dim - 1] += dims[dim - 1];
        }

        int lead = 1;
        for (int d = 0; d < dim - 1; d++)
        {
            lead *= result[d];
        }

        int trail = 1;
        for (int d = dim; d < rank; d++)
        {
            trail *= result[d];
        }

        var elements = new List<Dictionary<string, JgsValue>>();
        for (int t = 0; t < trail; t++)
        {
            foreach (JgsValue piece in kept)
            {
                Dictionary<string, JgsValue>[] source = piece.AsStructArray.Elements;
                int block = lead * Padded(piece)[dim - 1];
                for (int i = 0; i < block; i++)
                {
                    elements.Add(source[(t * block) + i]);
                }
            }
        }

        int rows = result[0];
        JgsValue joined = BuildStructArray(elements, fields, rows, rows == 0 ? 0 : elements.Count / rows);
        joined.ReshapeDims(result);
        return joined;
    }
}
