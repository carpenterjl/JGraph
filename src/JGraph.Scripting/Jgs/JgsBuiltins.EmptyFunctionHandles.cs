namespace JGraph.Scripting.Jgs;

/// <summary>
/// R2025b's empty <c>function_handle</c> where ADR 0406 had not taken it (open item 388, ADR 0413,
/// probes p12f1 to p12f4): <c>function_handle.empty(...)</c>, a bracket of handles and empties,
/// indexing one, and its size in a display.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// <c>function_handle.X</c> in MATLAB code: <c>empty</c> is a maker that calls itself when read
    /// bare; any other name is R2025b's refusal (probe p12f3).
    /// </summary>
    internal static JgsValue FunctionHandleStatic(string member, int line, int col)
    {
        if (member != "empty")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:subscripting:classHasNoPropertyOrMethod",
                $"The class function_handle has no Constant property or Static method named '{member}'.");
        }

        return JgsValue.Function(new BuiltinFunction("function_handle.empty",
            (args, l, c) => EmptyFunctionHandleOfSize(EmptySizeArguments(args, l, c)))
        {
            AutoCallsBare = true,
        });
    }

    /// <summary>
    /// The size <c>function_handle.empty(...)</c> asks for, read as R2025b reads it (probes p12f1,
    /// p12f3): each argument numeric or logical (<c>MATLAB:class:RequireNumeric</c>), neither NaN nor
    /// Inf (<c>MATLAB:nonaninf</c>), whole (<c>MATLAB:NonIntegerInput</c>); a negative count is 0, an
    /// empty argument is 0, one scalar is n-by-n, one row is the whole size (a column is refused, and a
    /// vector beside other counts, <c>MATLAB:NonScalarInput</c>); trailing ones past the
    /// second dimension go, and one count must be zero (<c>MATLAB:class:emptyMustBeZero</c>).
    /// </summary>
    private static int[] EmptySizeArguments(IReadOnlyList<JgsValue> args, int line, int col)
    {
        var dims = new List<int>();
        foreach (JgsValue argument in args)
        {
            string cls = ClassOf(argument, JgsDialect.Matlab);
            if (!(cls is "double" or "single" or "logical" || Array.IndexOf(IntegerClassNames, cls) >= 0)
                || argument.Type is not (JgsType.Number or JgsType.Bool or JgsType.Array) || argument.IsStringArray)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:class:RequireNumeric", "Value must be numeric or logical.");
            }

            bool none = argument.Type == JgsType.Array && argument.ArrayLength == 0;
            bool scalar = argument.Type != JgsType.Array || argument.ArrayLength == 1;
            if (!none && !scalar && args.Count > 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:NonScalarInput", "Size inputs must be scalar.");
            }

            if (!none && !scalar && (argument.DimCount > 2 || argument.Rows != 1))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:NonIntegerInput", "Size vector should be a row vector with real elements.");
            }

            double[] values = none
                ? (args.Count == 1 ? [0, 0] : [0])
                : ToDoubles("function_handle.empty", argument, line, col);
            foreach (double value in values)
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:nonaninf", "NaN and Inf not allowed.");
                }

                if (value != System.Math.Floor(value))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:NonIntegerInput", "Size inputs must be integers.");
                }

                dims.Add(value < 0 ? 0 : (int)System.Math.Min(value, int.MaxValue));
            }
        }

        if (dims.Count == 0)
        {
            dims.AddRange([0, 0]);
        }
        else if (dims.Count == 1)
        {
            dims.Add(dims[0]);
        }

        while (dims.Count > 2 && dims[^1] == 1)
        {
            dims.RemoveAt(dims.Count - 1);
        }

        if (!dims.Contains(0))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:class:emptyMustBeZero", "At least one dimension must be zero.");
        }

        return [.. dims];
    }

    /// <summary>An empty function handle of any empty size: ADR 0406's 0-by-0 reshaped.</summary>
    internal static JgsValue EmptyFunctionHandleOfSize(IReadOnlyList<int> dims)
    {
        JgsValue empty = EmptyMetaArray(FunctionHandleClassName, [], 0, 0);
        empty.ReshapeDims(dims.Count == 1 ? [dims[0], 1] : dims); // trailing ones past the second go
        empty.SetClassName(FunctionHandleClassName);
        return empty;
    }

    /// <summary>
    /// Whether a bracket holds an empty function handle, or a handle beside a string (an empty one
    /// too, <c>[@sin, strings(1, 0)]</c>), and nothing that takes a bracket before a handle does (a
    /// table, an object, a sparse matrix, a .NET value): R2025b joins it as a handle (probes p12f1,
    /// p12f2, p12f4).
    /// </summary>
    internal static bool EmptyFunctionHandleTakesBracket(IReadOnlyList<JgsValue[]> rows)
    {
        bool empty = false;
        bool handle = false;
        bool text = false;
        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue piece in row)
            {
                if (piece.Type is JgsType.Table or JgsType.Object or JgsType.Sparse or JgsType.External)
                {
                    return false;
                }

                empty |= IsEmptyFunctionHandle(piece);
                handle |= piece.Type == JgsType.Function;
                text |= piece.IsStringArray;
            }
        }

        return empty || (handle && text);
    }

    /// <summary>
    /// A bracket of empties with an empty function handle among them (probe p12f2): the shape the
    /// empties join to by R2025b's rule for empties (<see cref="JgsEmpty.JoinAcross"/>,
    /// <see cref="JgsEmpty.JoinDown"/>), which must be 0-by-0, 1-by-0 or 0-by-1; any other, a third
    /// dimension included, is an array of handles and refused (<c>[G03, G]</c>, <c>[G10; G10]</c>).
    /// </summary>
    internal static JgsValue JoinEmptyFunctionHandles(IReadOnlyList<JgsValue[]> rows, int line, int col)
    {
        var joined = new List<(int Rows, int Cols)>(rows.Count);
        foreach (JgsValue[] row in rows)
        {
            if (row.Length == 0)
            {
                continue;
            }

            var blocks = new (int Rows, int Cols)[row.Length];
            for (int i = 0; i < row.Length; i++)
            {
                int[] dims = row[i].Type == JgsType.String ? [row[i].AsString.Length == 0 ? 0 : 1, row[i].AsString.Length] : row[i].Dims;
                if (dims.Length > 2)
                {
                    throw NonScalarFunctionHandles(line, col); // [G, zeros(1, 0, 2)], [function_handle.empty(0, 2, 3), G]
                }

                blocks[i] = (dims[0], dims[1]);
            }

            joined.Add(JgsEmpty.JoinAcross(blocks));
        }

        (int rowsOut, int colsOut) = JgsEmpty.JoinDown(joined);
        return rowsOut > 1 || colsOut > 1
            ? throw NonScalarFunctionHandles(line, col)
            : EmptyFunctionHandleOfSize([rowsOut, colsOut]);
    }

    /// <summary>An empty function handle's size as R2025b's displays write it (<c>0×3</c>, <c>0×2×3</c>).</summary>
    internal static string EmptyFunctionHandleSizeText(JgsValue value) => string.Join("×", value.Dims);
}
