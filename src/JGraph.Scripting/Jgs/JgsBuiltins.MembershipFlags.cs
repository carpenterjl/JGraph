using System.Numerics;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>ismember</c>'s flags as R2025b's <c>ismember.m</c> reads them (open item 353, ADR 0394):
/// <c>'rows'</c>, <c>'legacy'</c> and <c>'R2012a'</c> matched by a case-blind prefix, each at most once,
/// <c>'legacy'</c> and <c>'R2012a'</c> not together and only last; <c>'legacy'</c> answers as
/// <c>private/ismemberlegacy.m</c> and <c>@cell/ismember.m</c> do (no class rule, the last occurrence
/// in <c>locb</c>); and <c>'rows'</c> of a scalar, which this build's set road refuses, answers.
/// Only plain operands (numeric, logical, char, a cell array of char) are read here; anything else
/// keeps the road it had.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>Registered after <see cref="WrapSparseFunctions"/>, outside every other ismember wrapper.</summary>
    private static void WrapMembershipFlags(JgsEnvironment env, JgsRunningDialect dialect)
    {
        if (!env.Builtins.TryGet("ismember", out JgsValue existing) || existing.Type != JgsType.Function
            || existing.AsCallable is not BuiltinFunction inner)
        {
            return;
        }

        JgsValue[]? Flagged(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
        {
            if (!dialect.IsMatlab || args.Count < 3 || args.Count > 4 || !PlainMember(args[0]) || !PlainMember(args[1]))
            {
                return null;
            }

            (bool rows, bool legacy, bool r2012a)? flags = MembershipFlagsOf(args, line, col);
            if (flags is not { } read)
            {
                return null;
            }

            if (read.legacy && (args[0].Type == JgsType.Cell) == (args[1].Type == JgsType.Cell))
            {
                return LegacyMembership(args[0], args[1], read.rows, wanted, line, col);
            }

            if (read.legacy)
            {
                return null; // a cell beside a char or a number: the road's own answer
            }

            // 'rows' of a scalar operand: the set road wants a matrix on both sides.
            if (read.rows && (IsScalarMember(args[0]) || IsScalarMember(args[1])) && args[0].Type != JgsType.Cell)
            {
                return ScalarRowsMembership(args[0], args[1], wanted, line, col);
            }

            JgsValue[] plain = read.rows ? [args[0], args[1], JgsValue.Str("rows")] : [args[0], args[1]];
            return inner.MultiOutput is { } many ? many(plain, wanted, line, col) : [inner.Call(plain, line, col)];
        }

        env.Builtins.Register("ismember", JgsValue.Function(new BuiltinFunction("ismember", (args, line, col) =>
            Flagged(args, 1, line, col) is { Length: > 0 } one ? one[0] : inner.Call(args, line, col))
        {
            MultiOutput = inner.MultiOutput is null ? null : (args, wanted, line, col) =>
                Flagged(args, wanted, line, col) ?? inner.MultiOutput(args, wanted, line, col),
            KeepsStringArguments = inner.KeepsStringArguments,
            BindsAnsAsStatement = inner.BindsAnsAsStatement,
            AutoCallsBare = inner.AutoCallsBare,
            KnowsWhenDiscarded = inner.KnowsWhenDiscarded,
            TakesOutputCount = inner.TakesOutputCount,
        }));
    }

    /// <summary>
    /// <c>sparse</c> with a string as a size, refused whatever the string holds (open item 353,
    /// ADR 0394; p9b sp_string*): <c>sparse(i, j, v, "c", 100)</c>, <c>sparse(i, j, v, "3", 4)</c> and
    /// <c>sparse("c", 3)</c> are <c>MATLAB:sparsfcn:negSizeOfSparse</c>. The wrapper keeps its string
    /// arguments to see them; the builtin underneath demotes a string scalar to char as before.
    /// Registered beside <see cref="WrapMembershipFlags"/>, outside every other sparse wrapper.
    /// </summary>
    private static void WrapSparseStringSizes(JgsEnvironment env, JgsRunningDialect dialect)
    {
        if (!env.Builtins.TryGet("sparse", out JgsValue existing) || existing.Type != JgsType.Function
            || existing.AsCallable is not BuiltinFunction inner)
        {
            return;
        }

        void Refuse(IReadOnlyList<JgsValue> args, int line, int col)
        {
            int[] sizes = args.Count switch
            {
                2 => [0, 1],
                5 or 6 => [3, 4],
                _ => [],
            };

            if (dialect.IsMatlab && Array.Exists(sizes, p => args[p].IsStringArray))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:sparsfcn:negSizeOfSparse",
                    "Sparse matrix sizes must be nonnegative integer scalars.");
            }
        }

        env.Builtins.Register("sparse", JgsValue.Function(new BuiltinFunction("sparse", (args, line, col) =>
        {
            Refuse(args, line, col);
            return inner.Call(args, line, col);
        })
        {
            MultiOutput = inner.MultiOutput is null ? null : (args, wanted, line, col) =>
            {
                Refuse(args, line, col);
                return inner.MultiOutput([.. args.Select(static a => a.IsStringArray && a.ArrayLength == 1 ? a.ElementAt(0) : a)], wanted, line, col);
            },
            KeepsStringArguments = true,
            BindsAnsAsStatement = inner.BindsAnsAsStatement,
            AutoCallsBare = inner.AutoCallsBare,
            KnowsWhenDiscarded = inner.KnowsWhenDiscarded,
            TakesOutputCount = inner.TakesOutputCount,
        }));
    }

    /// <summary>Numeric, logical or char, full; or a cell array of char rows.</summary>
    private static bool PlainMember(JgsValue value)
    {
        if (value.Type == JgsType.Cell)
        {
            return value.AsArray.All(static e => e.Type == JgsType.String && !e.IsStringArray && ClassOf(e, JgsDialect.Matlab) == "char");
        }

        string kind = ClassOf(value, JgsDialect.Matlab);
        return value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array or JgsType.String
            && !value.IsTime && !value.IsStringArray && value.Type != JgsType.Sparse
            && kind is "double" or "single" or "logical" or "char" or "int8" or "uint8" or "int16" or "uint16"
                or "int32" or "uint32" or "int64" or "uint64";
    }

    private static bool IsScalarMember(JgsValue value) => value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex;

    /// <summary>
    /// The trailing flags read as ismember.m reads them, or null when one is not text (the road
    /// underneath answers that). Refusals: <c>UnknownFlag</c>, <c>RepeatedFlag</c>,
    /// <c>BehaviorConflict</c>, <c>LegacyTrailing</c>, <c>R2012aTrailing</c>.
    /// </summary>
    private static (bool Rows, bool Legacy, bool R2012a)? MembershipFlagsOf(IReadOnlyList<JgsValue> args, int line, int col)
    {
        string[] names = ["rows", "legacy", "R2012a"];
        var at = new int[3];
        for (int i = 2; i < args.Count; i++)
        {
            if (!IsTextScalar(args[i]))
            {
                return null;
            }

            string flag = TextOf(args[i]);
            int found = -1;
            for (int k = 0; k < names.Length; k++)
            {
                if (flag.Length > 0 && names[k].StartsWith(flag, StringComparison.OrdinalIgnoreCase))
                {
                    found = k;
                    break;
                }
            }

            if (found < 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:UnknownFlag",
                    $"Unrecognized flag '{flag}'. Valid flags are 'rows', 'legacy'.");
            }

            if (at[found] != 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:RepeatedFlag",
                    $"You cannot specify the '{flag}' flag more than once.");
            }

            at[found] = i + 1;
        }

        if (at[1] != 0 && at[2] != 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:BehaviorConflict",
                "You can specify either 'legacy' or 'R2012a' but not both.");
        }

        if (at[1] != 0 && at[1] != args.Count)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:LegacyTrailing", "The 'legacy' flag must come last.");
        }

        if (at[2] != 0 && at[2] != args.Count)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:R2012aTrailing", "The 'R2012a' flag must come last.");
        }

        return (at[0] != 0, at[1] != 0, at[2] != 0);
    }

    /// <summary>One plain operand's elements column-major: numbers (a char as its codes) or texts.</summary>
    private static (Complex[]? Numbers, string[]? Texts, int[] Dims) MemberElements(JgsValue value, int line, int col)
    {
        int[] dims = value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex ? [1, 1] : SizeDims(value);
        if (value.Type == JgsType.Cell)
        {
            return (null, value.AsArray.Select(static e => TextOf(e)).ToArray(), dims);
        }

        if (value.Type == JgsType.String)
        {
            return (value.AsString.Select(static c => new Complex(c, 0)).ToArray(), null, dims);
        }

        Complex[] numbers = value.Type is JgsType.Number or JgsType.Bool ? [new Complex(value.AsNumber, 0)]
            : value.Type == JgsType.Complex ? [value.AsComplex]
            : value.IsCharMatrix ? Enumerable.Range(0, value.ArrayLength).Select(i => new Complex(value.ElementAt(i).AsNumber, 0)).ToArray()
            : ColumnComplex("ismember", value, line, col);
        return (numbers, null, dims);
    }

    /// <summary>
    /// ismemberlegacy.m (and @cell/ismember.m's legacy road): each element of A in S, NaN never; the
    /// location is the last occurrence. With <paramref name="rows"/>, whole rows, char padded with
    /// blanks; a row of A alone answers scalars.
    /// </summary>
    private static JgsValue[] LegacyMembership(JgsValue a, JgsValue s, bool rows, int wanted, int line, int col)
    {
        bool cellA = a.Type == JgsType.Cell;

        (Complex[]? na, string[]? ta, int[] dimsA) = MemberElements(a, line, col);
        (Complex[]? ns, string[]? ts, int[] dimsS) = MemberElements(s, line, col);

        if (!rows || cellA)
        {
            int count = na?.Length ?? ta!.Length;
            int countS = ns?.Length ?? ts!.Length;
            var found = new double[count];
            var where = new double[count];
            for (int i = 0; i < count; i++)
            {
                for (int k = countS - 1; k >= 0; k--)
                {
                    bool same = na is not null ? na[i] == ns![k] : ta![i] == ts![k];
                    if (same)
                    {
                        found[i] = 1;
                        where[i] = k + 1;
                        break;
                    }
                }
            }

            return Outputs(wanted, MaskOf(found, dimsA), count == 1 ? JgsValue.Number(where[0]) : JgsMatrix.FromColumnMajorDims(where, dimsA));
        }

        if (dimsA.Length > 2 || dimsS.Length > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:NotAMatrix", "Inputs must be matrices.");
        }

        int rowsA = dimsA[0], colsA = dimsA[1], rowsS = dimsS[0], colsS = dimsS[1];
        bool chars = a.IsCharMatrix || a.Type == JgsType.String;
        bool charS = s.IsCharMatrix || s.Type == JgsType.String;
        int width = colsA;
        if (chars && charS)
        {
            width = Math.Max(colsA, colsS);
        }
        else if (colsA != colsS && na!.Length > 0 && ns!.Length > 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:AandBColnumAgree",
                "Inputs A and B must have the same number of columns in the 'rows' case.");
        }

        Complex Cell(Complex[] flat, int r, int c, int height, int columns) =>
            c < columns ? flat[(c * height) + r] : new Complex(' ', 0);

        if ((rowsA == 0 || rowsS == 0) && (na!.Length == 0 || ns!.Length == 0))
        {
            JgsValue none = EmptyLogical(rowsA, 1);
            return Outputs(wanted, rowsA == 1 ? JgsValue.Bool(false) : none, JgsMatrix.FromColumnMajorDims(new double[rowsA], [rowsA, 1]));
        }

        var hit = new double[rowsA];
        var loc = new double[rowsA];
        for (int r = 0; r < rowsA; r++)
        {
            for (int k = rowsS - 1; k >= 0; k--)
            {
                bool same = true;
                for (int c = 0; c < width && same; c++)
                {
                    same = Cell(na!, r, c, rowsA, colsA) == Cell(ns!, k, c, rowsS, colsS);
                }

                if (same)
                {
                    hit[r] = 1;
                    loc[r] = k + 1;
                    break;
                }
            }
        }

        return rowsA == 1
            ? Outputs(wanted, JgsValue.Bool(hit[0] != 0), JgsValue.Number(loc[0]))
            : Outputs(wanted, MaskOf(hit, [rowsA, 1]), JgsMatrix.FromColumnMajorDims(loc, [rowsA, 1]));
    }

    /// <summary>
    /// ismember.m's 'rows' road where an operand is a scalar: whole rows compared, the first
    /// occurrence; a row of A alone answers scalars; columns that differ are <c>AandBColnumAgree</c>.
    /// </summary>
    private static JgsValue[] ScalarRowsMembership(JgsValue a, JgsValue b, int wanted, int line, int col)
    {
        string classA = ClassOf(a, JgsDialect.Matlab), classB = ClassOf(b, JgsDialect.Matlab);
        if (classA != classB && classA != "double" && classB != "double")
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:InvalidInputsDataType",
                $"Input A of class {classA} and input B of class {classB} must be the same class, unless one is double.");
        }

        (Complex[]? na, _, int[] dimsA) = MemberElements(a, line, col);
        (Complex[]? nb, _, int[] dimsB) = MemberElements(b, line, col);
        if (dimsA.Length > 2 || dimsB.Length > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:NotAMatrix", "Inputs must be matrices.");
        }

        int rowsA = dimsA[0], colsA = dimsA[1], rowsB = dimsB[0], colsB = dimsB[1];
        if (colsA != colsB)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:ISMEMBER:AandBColnumAgree",
                "Inputs A and B must have the same number of columns in the 'rows' case.");
        }

        var hit = new double[rowsA];
        var loc = new double[rowsA];
        for (int r = 0; r < rowsA; r++)
        {
            for (int k = 0; k < rowsB; k++)
            {
                bool same = true;
                for (int c = 0; c < colsA && same; c++)
                {
                    same = na![(c * rowsA) + r] == nb![(c * rowsB) + k];
                }

                if (same)
                {
                    hit[r] = 1;
                    loc[r] = k + 1;
                    break;
                }
            }
        }

        return rowsA == 1
            ? Outputs(wanted, JgsValue.Bool(hit[0] != 0), JgsValue.Number(loc[0]))
            : Outputs(wanted, MaskOf(hit, [rowsA, 1]), JgsMatrix.FromColumnMajorDims(loc, [rowsA, 1]));
    }
}
