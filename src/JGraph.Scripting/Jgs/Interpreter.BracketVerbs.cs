namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>horzcat</c>, <c>vertcat</c> and <c>cat</c> along the first two dimensions as the bracket they
/// spell (open item 124): in MATLAB <c>horzcat(a, b)</c> is <c>[a, b]</c> and <c>vertcat(a, b)</c> is
/// <c>[a; b]</c>, so cells, char rows, structs, strings, objects and categoricals join by the bracket's
/// rules rather than the numeric verb's, which refused anything but numbers.
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>
    /// The pieces joined as a bracket would join them: side by side when <paramref name="across"/>,
    /// else stacked one piece per row.
    /// </summary>
    internal JgsValue JoinAsBracket(IReadOnlyList<JgsValue> pieces, bool across, int line, int col)
    {
        JgsValue[] elements = [.. pieces];
        JgsValue built;
        if (across)
        {
            built = BuildArrayLiteral(new ArrayLiteral([]) { Line = line, Column = col }, elements, _globals);
        }
        else
        {
            var rows = new List<JgsValue[]>(elements.Length);
            foreach (JgsValue piece in elements)
            {
                rows.Add([piece]);
            }

            built = elements.Length == 0
                ? EmptyBracket()
                : AssembleMatrix(new MatrixLiteral([]) { Line = line, Column = col }, rows);
        }

        return WithTime(built, elements);
    }

    /// <summary>A grid of pieces joined as <c>[a b; c d]</c> joins them: each row side by side, the rows stacked.</summary>
    internal JgsValue JoinGrid(List<JgsValue[]> rows, int line, int col) =>
        rows.Count == 1
            ? JoinAsBracket(rows[0], across: true, line, col)
            : AssembleMatrix(new MatrixLiteral([]) { Line = line, Column = col }, rows);

    /// <summary>
    /// R2025b's cell2mat.m over a 2-D cell (open item 330, ADR 0370): nothing is <c>[]</c>, one
    /// piece is itself, and otherwise the bracket joins each column of pieces top to bottom and then
    /// the columns side by side, or each row side by side and then the rows top to bottom when there
    /// are fewer rows than columns — so the pieces keep their zero-imaginary flags as a bracket does.
    /// </summary>
    internal JgsValue CellContentsJoined(JgsValue cell, int line, int col)
    {
        JgsValue[] pieces = cell.AsCell;
        if (pieces.Length == 0)
        {
            return EmptyBracket();
        }

        if (pieces.Length == 1)
        {
            return pieces[0];
        }

        if (cell.IsNd)
        {
            return NdCellContentsJoined(cell, line, col);
        }

        int rows = Math.Max(cell.Rows, 1);
        int cols = pieces.Length / rows;
        bool byRows = rows < cols;
        int outer = byRows ? rows : cols;
        int inner = byRows ? cols : rows;
        var joined = new JgsValue[outer];
        for (int o = 0; o < outer; o++)
        {
            var run = new JgsValue[inner];
            for (int i = 0; i < inner; i++)
            {
                run[i] = byRows ? pieces[o + (i * rows)] : pieces[i + (o * rows)];
            }

            // One piece is itself, as cat of one array is (open item 341, ADR 0377).
            joined[o] = inner == 1 ? run[0] : JoinAsBracket(run, across: byRows, line, col);
        }

        return outer == 1 ? joined[0] : JoinAsBracket(joined, across: !byRows, line, col);
    }

    /// <summary>
    /// R2025b's cell2mat.m over an N-D cell (open item 349, ADR 0386): from the last dimension back to
    /// the second, the pieces along each are joined by <c>cat</c> along it, one join per position of
    /// the dimensions before it, and the column left is stacked by <c>cat(1, ...)</c>.
    /// </summary>
    private JgsValue NdCellContentsJoined(JgsValue cell, int line, int col)
    {
        int[] size = cell.Dims;
        JgsValue[] current = cell.AsCell;
        for (int dim = size.Length - 1; dim >= 1; dim--)
        {
            int lead = 1;
            for (int d = 0; d < dim; d++)
            {
                lead *= size[d];
            }

            int along = size[dim];
            var next = new JgsValue[lead];
            for (int m = 0; m < lead; m++)
            {
                var run = new JgsValue[along];
                for (int k = 0; k < along; k++)
                {
                    run[k] = current[m + (k * lead)];
                }

                next[m] = JoinAlongDimension(dim + 1, run, line, col);
            }

            current = next;
        }

        return JoinAlongDimension(1, current, line, col);
    }

    /// <summary><c>cat(dim, pieces{:})</c> in MATLAB code: the bracket along the first two dimensions, ADR 0386's engine past them.</summary>
    private JgsValue JoinAlongDimension(int dim, JgsValue[] pieces, int line, int col)
    {
        if (pieces.Length == 1)
        {
            return pieces[0];
        }

        // Struct arrays past the second dimension (open item 358, ADR 0390).
        if (dim > 2 && Array.TrueForAll(pieces, IsPlainStruct))
        {
            return StructCatAlong(dim, pieces, line, col);
        }

        // MException arrays past the second dimension: cell2mat of an N-D cell of them (open item 384, ADR 0417).
        if (dim > 2 && Array.TrueForAll(pieces, JgsBuiltins.IsExceptionValue))
        {
            return ExceptionCatAlong(dim, pieces, line, col);
        }

        if (dim > 2 && StructCatRefusal(pieces, line, col) is { } structRefusal)
        {
            throw structRefusal;
        }

        return dim <= 2
            ? JoinAsBracket(pieces, across: dim == 2, line, col)
            : JgsBuiltins.TryMatlabCatAlong(dim, pieces, line, col)
              ?? throw new JgsRuntimeException(line, col, "MATLAB:catenate:dimensionMismatch",
                  "Dimensions of arrays being concatenated are not consistent.");
    }

    private static JgsValue WithTime(JgsValue built, JgsValue[] elements)
    {
        // A datetime joins as a datetime, as it does in the bracket (M82).
        if (!built.IsTime && elements.Length > 0 && elements[0].TimeTag is { } first
            && Array.TrueForAll(elements, e => e.TimeTag?.Kind == first.Kind))
        {
            built = built.MarkTime(JgsTime.ConcatTag(first, elements));
        }

        return built;
    }
}

internal static partial class JgsBuiltins
{
    /// <summary>
    /// Puts the bracket under <c>horzcat</c>, <c>vertcat</c> and <c>cat(1|2, …)</c> for MATLAB code
    /// (open item 124). Registered after every other wrapper of the three, so it is asked first; JGS
    /// code keeps the numeric verbs it has always had.
    /// </summary>
    internal static void RegisterBracketVerbs(JgsEnvironment env, Interpreter interpreter)
    {
        // cell2mat of a cell holding objects is the bracket over its grid (open item 121, probe_121):
        // {a; a} is a 2-by-3 array of objects, and a foreign piece goes through the constructor.
        if (env.Builtins.TryGet("cell2mat", out JgsValue cellToMat) && cellToMat.Type == JgsType.Function)
        {
            IJgsCallable plain = cellToMat.AsCallable;
            env.Builtins.Register("cell2mat", JgsValue.Function(new BuiltinFunction("cell2mat", (args, line, col) =>
            {
                if (JgsRunningDialect.ThreadIsMatlab && args.Count == 1 && CellToMatRefusal(args[0], line, col) is { } refusal)
                {
                    throw refusal; // open item 341, ADR 0377
                }

                // A cell of MExceptions is joined as cell2mat.m joins it, an N-D one too (open item 384, ADR 0417).
                if (JgsRunningDialect.ThreadIsMatlab && args.Count == 1 && args[0].Type == JgsType.Cell
                    && args[0].AsCell.Length > 0 && Array.TrueForAll(args[0].AsCell, IsExceptionValue))
                {
                    return CellContentsChecked(interpreter, args[0], line, col);
                }

                // A piece with the zero-imaginary flag keeps it in the join (open item 330, ADR 0370),
                // and a cell of numbers, text or logicals is joined as R2025b's cell2mat.m joins it,
                // not flattened (open item 341, ADR 0377).
                if (JgsRunningDialect.ThreadIsMatlab && args.Count == 1 && args[0].Type == JgsType.Cell
                    && (!args[0].IsNd || Array.TrueForAll(args[0].AsCell, static e => IsMatlabCatPlain(e) || Interpreter.IsPlainStruct(e))) // an N-D cell of numbers and text (ADR 0386) or structs (ADR 0390)
                    && ((Array.Exists(args[0].AsCell, IsZeroImagFlagged) && !Array.Exists(args[0].AsCell, static e => e.Type == JgsType.Cell))
                        || Array.TrueForAll(args[0].AsCell, JoinsAsCellContents)))
                {
                    return CellContentsChecked(interpreter, args[0], line, col);
                }

                if (!JgsRunningDialect.ThreadIsMatlab || args.Count != 1 || args[0].Type != JgsType.Cell
                    || !args[0].AsCell.Any(static e => e.Type == JgsType.Object) || args[0].IsNd)
                {
                    return plain.Call(args, line, col);
                }

                JgsValue[] cells = args[0].AsCell;
                int rows = Math.Max(args[0].Rows, 1);
                int cols = cells.Length / rows;
                var grid = new List<JgsValue[]>(rows);
                for (int r = 0; r < rows; r++)
                {
                    var row = new JgsValue[cols];
                    for (int c = 0; c < cols; c++)
                    {
                        row[c] = cells[r + (c * rows)];
                    }

                    grid.Add(row);
                }

                return interpreter.JoinGrid(grid, line, col);
            })));
        }

        foreach (string name in new[] { "horzcat", "vertcat", "cat" })
        {
            if (!env.Builtins.TryGet(name, out JgsValue existing) || existing.Type != JgsType.Function)
            {
                continue;
            }

            IJgsCallable inner = existing.AsCallable;
            JgsValue Join(IReadOnlyList<JgsValue> args, int line, int col)
            {
                if (!JgsRunningDialect.ThreadIsMatlab)
                {
                    return inner.Call(args, line, col);
                }

                switch (name)
                {
                    case "horzcat":
                        return interpreter.JoinAsBracket(args, across: true, line, col);
                    case "vertcat":
                        // vertcat(m) of one map runs the class's method, which answers a new map (open item 317).
                        return args.Count == 1 && IsMatlabMapShape(args[0], out _)
                            ? JoinOneMap(args[0], vertical: true, line, col)
                            : interpreter.JoinAsBracket(args, across: false, line, col);
                    case "cat" when args.Count >= 2 && AnyMatlabMap([[.. args.Skip(1)]]):
                        return CatMaps(args, line, col);
                    default:
                        // cat's dimension and its numbers, logicals and text past the second
                        // dimension, by R2025b's rules (open item 346, ADR 0386).
                        if (args.Count == 0)
                        {
                            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
                        }

                        if (!AnyMatlabMap([[.. args.Skip(1)]]) && MatlabCatDimensionRefusal(args[0], line, col) is { } badDimension)
                        {
                            throw badDimension;
                        }

                        if (args.Count == 1)
                        {
                            return JgsEmpty.Zero();
                        }

                        // Function handles, an empty one among them, join by cat's own rule (open item 388, ADR 0413).
                        if (args[0].Type == JgsType.Number && Interpreter.CatTakesFunctionHandles([.. args.Skip(1)]))
                        {
                            return Interpreter.CatFunctionHandles((int)args[0].AsNumber, [.. args.Skip(1)], line, col);
                        }

                        // MException arrays past the second dimension (open item 375, ADR 0405).
                        if (args[0].Type == JgsType.Number && args[0].AsNumber > 2 && args[0].AsNumber == Math.Floor(args[0].AsNumber)
                            && args.Skip(1).Any(IsExceptionValue))
                        {
                            return interpreter.ExceptionCatAlong((int)args[0].AsNumber, [.. args.Skip(1)], line, col);
                        }

                        // Struct arrays past the second dimension, a lone one and 0-by-0 pieces of any class
                        // left out (open item 375, ADR 0405).
                        if (args[0].Type == JgsType.Number && args[0].AsNumber > 2 && args[0].AsNumber == Math.Floor(args[0].AsNumber)
                            && Interpreter.StructCatPieces([.. args.Skip(1)]) is { } structPieces)
                        {
                            return interpreter.StructCatAlong((int)args[0].AsNumber, structPieces, line, col);
                        }

                        // Struct arrays past the second dimension (open item 358, ADR 0390).
                        if (args[0].Type == JgsType.Number && args[0].AsNumber > 2 && args[0].AsNumber == Math.Floor(args[0].AsNumber)
                            && args.Count >= 3 && args.Skip(1).All(Interpreter.IsPlainStruct))
                        {
                            return interpreter.StructCatAlong((int)args[0].AsNumber, [.. args.Skip(1)], line, col);
                        }

                        if (args[0].Type == JgsType.Number && args[0].AsNumber > 2
                            && Interpreter.StructCatRefusal([.. args.Skip(1)], line, col) is { } structRefusal)
                        {
                            throw structRefusal;
                        }

                        if (args[0].Type == JgsType.Number && args[0].AsNumber > 2
                            && TryMatlabCatAlong((int)args[0].AsNumber, [.. args.Skip(1)], line, col) is { } along)
                        {
                            return along;
                        }

                        // cat(1|2, ...) with an empty that is not 0-by-0 leaves out only a 0-by-0 and
                        // refuses any other disagreement, where the bracket leaves every empty out
                        // (open item 358, ADR 0390).
                        if (args.Count >= 3 && args[0].Type == JgsType.Number && args[0].AsNumber is 1 or 2
                            && CatStrictlyDisagrees((int)args[0].AsNumber, [.. args.Skip(1)]))
                        {
                            throw new JgsRuntimeException(line, col, "MATLAB:catenate:dimensionMismatch",
                                "Dimensions of arrays being concatenated are not consistent.");
                        }

                        if (args.Count >= 2 && args[0].Type == JgsType.Number && args[0].AsNumber is 1 or 2)
                        {
                            return interpreter.JoinAsBracket([.. args.Skip(1)], across: args[0].AsNumber == 2, line, col);
                        }

                        // A sparse matrix has two dimensions (open item 331, R2025b's j_cat3).
                        if (args.Count >= 2 && args.Skip(1).Any(static a => a.Type == JgsType.Sparse))
                        {
                            throw new JgsRuntimeException(line, col, "MATLAB:catenate:sparseDimensionBad",
                                "Dimension for sparse matrix concatenation must be <= 2.");
                        }

                        return inner.Call(args, line, col);
                }
            }

            var wrapper = new BuiltinFunction(name, Join)
            {
                BindsAnsAsStatement = inner is not BuiltinFunction { BindsAnsAsStatement: false },
                AutoCallsBare = inner is BuiltinFunction { AutoCallsBare: true },
                KnowsWhenDiscarded = inner is BuiltinFunction { KnowsWhenDiscarded: true },

                // The bracket reads a string as a string ("a" beside "b" is a 1-by-2 string); the
                // JGS road hands the arguments to the inner verb, which demotes them as it always did.
                KeepsStringArguments = true,
            };

            env.Builtins.Register(name, JgsValue.Function(wrapper));
        }
    }
}
