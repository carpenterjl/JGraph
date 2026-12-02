using System.Numerics;
using JGraph.Numerics.Sparse;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>symamd</c> and <c>colamd</c> as R2025b answers them (open item 353, ADR 0394): R2025b's
/// <c>symamd.m</c> and <c>colamd.m</c> call <c>symamdmex</c>/<c>colamdmex</c>, SuiteSparse COLAMD
/// (<see cref="SuiteSparseColamd"/>) with its default knobs, and postorder the answer by the
/// elimination tree of <c>S(p,p)</c> (symamd) or the column elimination tree of <c>S(:,p)</c>
/// (colamd). JGS code keeps the exact minimum-degree <c>symamd</c> it always had.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// <c>p = symamd(S)</c>, <c>[p, stats] = symamd(S, knobs)</c> or the colamd forms. The input is
    /// read first (class, then dimensions, then symamd's square check), the knobs after it; a call of
    /// more than two arguments is <c>MATLAB:maxrhs</c> and of more than two outputs <c>MATLAB:maxlhs</c>.
    /// </summary>
    private static JgsValue[] ColamdOrdering(bool symmetric, IReadOnlyList<JgsValue> args, int wanted, int line, int col,
        Action<string>? print, int indexBase = 1)
    {
        string mex = symmetric ? "symamdmex" : "colamdmex";
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");
        }

        if (args.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:maxrhs", "Too many input arguments.");
        }

        if (wanted > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:maxlhs", "Too many output arguments.");
        }

        // The class and the dimensions, then the knobs, then symamd's square check (p9b sy_order_checks).
        (int rows, int cols, int[] ap, int[] ai) = ColamdPattern(mex, args[0], line, col);
        double[] knobs = args.Count == 2 ? ColamdKnobs(mex, args[1], line, col) : [];
        if (symmetric && rows != cols)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:symamdmex:InvalidInput4", "Matrix must be square.");
        }

        double denseRow = knobs.Length > 0 ? knobs[0] : SuiteSparseColamd.DefaultDense;
        double denseCol = !symmetric && knobs.Length > 1 ? knobs[1] : SuiteSparseColamd.DefaultDense;
        int spumoniAt = symmetric ? 1 : 2;
        bool spumoni = print is not null && knobs.Length > spumoniAt && knobs[spumoniAt] != 0;
        string method = symmetric ? "symamd" : "colamd";
        if (spumoni)
        {
            // The mex function's knob report, before the ordering (p9b_c).
            string G(double v) => JgsSprintf.FormatMatlab("%g", [JgsValue.Number(v)]);
            var text = new System.Text.StringBuilder($"\n{method} version 2.5, May 5, 2006:\n");
            if (symmetric)
            {
                text.Append(denseRow >= 0
                    ? $"knobs(1): {G(knobs[0])}, rows/cols with > max(16,{G(denseRow)}*sqrt(size(A,2))) entries removed\n"
                    : $"knobs(1): {G(knobs[0])}, no dense rows removed\n");
                text.Append($"knobs(2): {G(knobs[1])}, statistics and knobs printed\n");
            }
            else
            {
                text.Append(denseRow >= 0
                    ? $"knobs(1): {G(knobs[0])}, rows with > max(16,{G(denseRow)}*sqrt(size(A,2))) entries removed\n"
                    : $"knobs(1): {G(knobs[0])}, only completely dense rows removed\n");
                text.Append(denseCol >= 0
                    ? $"knobs(2): {G(knobs[1])}, cols with > max(16,{G(denseCol)}*sqrt(min(size(A))) entries removed\n"
                    : $"knobs(2): {G(knobs[1])}, only completely dense columns removed\n");
                text.Append($"knobs(3): {G(knobs[2])}, statistics and knobs printed\n");
            }

            print!(text.ToString());
        }

        long[] p = Array.ConvertAll(ap, static v => (long)v);
        long[] i = Array.ConvertAll(ai, static v => (long)v);
        var stats = new long[SuiteSparseColamd.StatsLength];
        long[] order = symmetric
            ? SuiteSparseColamd.Symamd(cols, p, i, denseRow, aggressive: true, stats)
            : SuiteSparseColamd.Colamd(rows, cols, p, i, denseRow, denseCol, aggressive: true, stats);

        if (spumoni)
        {
            // colamd's print_report for a matrix that was OK.
            print!($"\n{method} version 2.5, May 5, 2006: OK.  \n"
                + $"{method}: number of dense or empty rows ignored:           {stats[0]}\n"
                + $"{method}: number of dense or empty columns ignored:        {stats[1]}\n"
                + $"{method}: number of garbage collections performed:         {stats[2]}\n");
        }

        int[] perm = Array.ConvertAll(order, static v => (int)v);
        int[] post = symmetric
            ? Postorder(ColamdSymmetricEtree(cols, ap, ai, perm))
            : Postorder(ColamdColumnEtree(rows, cols, ap, ai, perm));

        var numbers = new double[perm.Length];
        for (int k = 0; k < perm.Length; k++)
        {
            numbers[k] = perm[post[k]] + indexBase;
        }

        JgsValue permutation = numbers.Length == 0 ? JgsEmpty.Shaped(1, 0) : Numbers(numbers);
        if (wanted < 2)
        {
            return [permutation];
        }

        // colamdmex/symamdmex hand stats back 1-based: stats(5) and stats(6) are moved up by one.
        var info = new double[SuiteSparseColamd.StatsLength];
        for (int k = 0; k < info.Length; k++)
        {
            info[k] = stats[k];
        }

        info[4]++;
        info[5]++;
        return [permutation, JgsMatrix.FromColumnMajor(info, 1, info.Length)];
    }

    /// <summary>
    /// The stored non-zeros' pattern, rows sorted, of a double, single or logical matrix (sparse or
    /// full, complex or real), as the mex function reads it after <c>sparse(S)</c>.
    /// </summary>
    private static (int Rows, int Cols, int[] Ap, int[] Ai) ColamdPattern(string mex, JgsValue a, int line, int col)
    {
        if (a.Type == JgsType.Sparse)
        {
            (int rows, int cols) = a.SparseExtent;
            if (a.IsComplexSparse)
            {
                JgsComplexSparse complex = a.AsComplexSparse;
                (int _, int[] cap, int[] cai) = PatternOf(cols, complex.ColumnStarts, complex.RowIndices, k => complex.Values[k] != Complex.Zero);
                return (rows, cols, cap, cai);
            }

            CscMatrix matrix = a.AsSparse;
            (int _, int[] sap, int[] sai) = PatternOf(cols, matrix.ColumnStarts, matrix.RowIndices, k => matrix.Values[k] != 0);
            return (rows, cols, sap, sai);
        }

        bool floatOrLogical = a.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array
            && !a.IsCharMatrix && !a.IsStringArray && !a.IsTime
            && (IsLogicalValue(a) || a.NumericClass is JgsNumericClass.Double or JgsNumericClass.Single);
        if (!floatOrLogical)
        {
            throw new JgsRuntimeException(line, col, $"MATLAB:{mex}:InvalidDataTypeForSparse", mex == "symamdmex"
                ? "Input array must be double, single, or logical."
                : "Input array must be of type double, single, or logical.");
        }

        int[] dims = SizeDims(a);
        if (dims.Length > 2)
        {
            throw new JgsRuntimeException(line, col, $"MATLAB:{mex}:InvalidInput2", "Input matrix must be 2-dimensional.");
        }

        Complex[] values = a.Type is JgsType.Number or JgsType.Bool ? [new Complex(a.AsNumber, 0)] : ColumnComplex(mex, a, line, col);
        int m = dims[0];
        int n = dims[1];
        var ap = new int[n + 1];
        var ai = new List<int>();
        for (int c = 0; c < n; c++)
        {
            for (int r = 0; r < m; r++)
            {
                if (values[(c * m) + r] != Complex.Zero)
                {
                    ai.Add(r);
                }
            }

            ap[c + 1] = ai.Count;
        }

        return (m, n, ap, [.. ai]);
    }

    /// <summary>The knobs: a real full double array (empty for the defaults), read element by element.</summary>
    private static double[] ColamdKnobs(string mex, JgsValue knobs, int line, int col)
    {
        bool realFullDouble = knobs.Type is JgsType.Number or JgsType.Array
            && !knobs.IsCharMatrix && !knobs.IsStringArray && !knobs.IsTime && !IsLogicalValue(knobs)
            && knobs.NumericClass == JgsNumericClass.Double
            && (knobs.Type == JgsType.Number || !IsComplexArray(knobs));
        if (!realFullDouble)
        {
            throw new JgsRuntimeException(line, col, $"MATLAB:{mex}:KnobMustBeDoubleRealDense", "Knobs must be a real full double array.");
        }

        return knobs.Type == JgsType.Number ? [knobs.AsNumber] : Array.ConvertAll(ColumnComplex(mex, knobs, line, col), static z => z.Real);
    }

    private static bool IsComplexArray(JgsValue value) =>
        value.IsPackedComplex || (value.Type == JgsType.Array && !value.IsPacked && value.AsArray.Any(static e => e.Type == JgsType.Complex));

    /// <summary>
    /// etree(S(p,p)) as symamd.m takes it: the elimination tree of the permuted matrix's upper
    /// triangle (rows above the diagonal in each column), roots marked -1.
    /// </summary>
    private static int[] ColamdSymmetricEtree(int n, int[] ap, int[] ai, int[] perm)
    {
        var inverse = new int[n];
        for (int k = 0; k < n; k++)
        {
            inverse[perm[k]] = k;
        }

        var parent = new int[n];
        var ancestor = new int[n];
        Array.Fill(parent, -1);
        Array.Fill(ancestor, -1);
        for (int k = 0; k < n; k++)
        {
            int old = perm[k];
            for (int q = ap[old]; q < ap[old + 1]; q++)
            {
                int i = inverse[ai[q]];
                while (i >= 0 && i < k)
                {
                    int next = ancestor[i];
                    ancestor[i] = k;
                    if (next < 0)
                    {
                        parent[i] = k;
                        break;
                    }

                    i = next;
                }
            }
        }

        return parent;
    }

    /// <summary>
    /// etree(S(:,p), 'col') as colamd.m takes it: the elimination tree of S(:,p)ᵀS(:,p), found
    /// without forming it (each row links the columns it touches, in order), roots marked -1.
    /// </summary>
    private static int[] ColamdColumnEtree(int m, int n, int[] ap, int[] ai, int[] perm)
    {
        var parent = new int[n];
        var ancestor = new int[n];
        var previous = new int[m];
        Array.Fill(parent, -1);
        Array.Fill(ancestor, -1);
        Array.Fill(previous, -1);
        for (int k = 0; k < n; k++)
        {
            int old = perm[k];
            for (int q = ap[old]; q < ap[old + 1]; q++)
            {
                int row = ai[q];
                int i = previous[row];
                while (i >= 0 && i < k)
                {
                    int next = ancestor[i];
                    ancestor[i] = k;
                    if (next < 0)
                    {
                        parent[i] = k;
                        break;
                    }

                    i = next;
                }

                previous[row] = k;
            }
        }

        return parent;
    }
}
