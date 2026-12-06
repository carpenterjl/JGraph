using System.Numerics;
using JGraph.Numerics.Sparse;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>etree(A, mode)</c> as R2025b answers it (open item 368, ADR 0397; probe oi368 et_*): the
/// elimination tree of the upper triangle (<c>'sym'</c>, the default), of the lower triangle
/// (<c>'lo'</c>, which is <c>etree(A.')</c>), the column elimination tree, the tree of
/// <c>A'*A</c> found without forming it (<c>'col'</c>, any shape), and the row tree, that of
/// <c>A*A'</c> (<c>'row'</c>, <c>etree(A', 'col')</c>). The second output is the postorder, children
/// before their parent, smaller numbers first. A mode is a case-blind prefix of one of the four
/// words; the input is a double, single or logical matrix, sparse or full (an N-D array read as
/// <c>size(A,1)</c> rows), whose stored non-zeros are its pattern.
/// </summary>
internal static partial class JgsBuiltins
{
    private static readonly string[] EtreeModeWords = ["sym", "col", "row", "lo"];

    /// <summary><c>[p, q] = etree(A)</c> or <c>etree(A, mode)</c>, R2025b's checks and words.</summary>
    private static JgsValue[] EtreeWithMode(IReadOnlyList<JgsValue> args, int wanted, int indexBase, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:etree:InvalidNumberOfInputs", "Input argument \"A\" is undefined.");
        }

        if (args.Count > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:etree:TooManyInputs", "Too many input arguments.");
        }

        if (wanted > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:etree:InvalidNumberOfOutputs", "Too many output arguments.");
        }

        // The class first, then the mode, then the square check (oi368 et_order_mode_*).
        (int rows, int cols, int[] ap, int[] ai) = EtreePattern(args[0], line, col);
        string mode = args.Count == 2 ? EtreeMode(args[1], line, col) : "sym";
        if (mode is "sym" or "lo" && rows != cols)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:etree:InvalidInput", "Matrix must be square.");
        }

        int[] parent;
        switch (mode)
        {
            case "col":
                parent = ColumnEtree(rows, cols, ap, ai);
                break;
            case "row":
                (int[] tp, int[] ti) = TransposedPattern(rows, cols, ap, ai);
                parent = ColumnEtree(cols, rows, tp, ti);
                break;
            case "lo":
                (int[] lp, int[] li) = TransposedPattern(rows, cols, ap, ai);
                parent = UpperEtree(rows, lp, li);
                break;
            default:
                parent = UpperEtree(cols, ap, ai);
                break;
        }

        var parents = new double[parent.Length];
        for (int k = 0; k < parent.Length; k++)
        {
            parents[k] = parent[k] < 0 ? 0 : parent[k] + indexBase;
        }

        JgsValue p = parents.Length == 0 ? JgsEmpty.Shaped(1, 0) : JgsMatrix.FromColumnMajor(parents, 1, parents.Length);
        if (wanted < 2)
        {
            return [p];
        }

        int[] post = Postorder(parent);
        var order = new double[post.Length];
        for (int k = 0; k < post.Length; k++)
        {
            order[k] = post[k] + indexBase;
        }

        return [p, order.Length == 0 ? JgsEmpty.Shaped(1, 0) : JgsMatrix.FromColumnMajor(order, 1, order.Length)];
    }

    /// <summary>The mode word: text whose letters begin one of sym, col, row and lo, case ignored.</summary>
    private static string EtreeMode(JgsValue option, int line, int col)
    {
        if (IsTextScalar(option))
        {
            string text = TextOf(option);
            if (text.Length > 0)
            {
                foreach (string word in EtreeModeWords)
                {
                    if (text.Length <= word.Length && word.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                    {
                        return word;
                    }
                }
            }
        }

        throw new JgsRuntimeException(line, col, "MATLAB:etree:InvalidMode",
            "Second input argument must be 'sym', 'col', 'row', or 'lo'.");
    }

    /// <summary>
    /// The stored non-zeros of a double, single or logical matrix (sparse or full, real or complex),
    /// rows sorted in each column; an N-D array is read as <c>size(A,1)</c> rows.
    /// </summary>
    private static (int Rows, int Cols, int[] Ap, int[] Ai) EtreePattern(JgsValue a, int line, int col)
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
            throw new JgsRuntimeException(line, col, "MATLAB:CHOLMODext:UnsupportedTypeForSparse",
                "Input matrix must be of type double, single, or logical.");
        }

        int[] dims = a.Type == JgsType.Array ? SizeDims(a) : [1, 1];
        int m = dims[0];
        int n = 1;
        for (int d = 1; d < dims.Length; d++)
        {
            n *= dims[d];
        }

        Complex[] values = a.Type is JgsType.Number or JgsType.Bool ? [new Complex(a.AsNumber, 0)]
            : a.Type == JgsType.Complex ? [a.AsComplex]
            : m * n == 0 ? [] : ColumnComplex("etree", a, line, col);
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

    /// <summary>The pattern of the transpose, rows sorted in each column.</summary>
    private static (int[] Ap, int[] Ai) TransposedPattern(int rows, int cols, int[] ap, int[] ai)
    {
        var tp = new int[rows + 1];
        foreach (int r in ai)
        {
            tp[r + 1]++;
        }

        for (int r = 0; r < rows; r++)
        {
            tp[r + 1] += tp[r];
        }

        var next = (int[])tp.Clone();
        var ti = new int[ai.Length];
        for (int c = 0; c < cols; c++)
        {
            for (int q = ap[c]; q < ap[c + 1]; q++)
            {
                ti[next[ai[q]]++] = c;
            }
        }

        return (tp, ti);
    }

    /// <summary>The elimination tree of the upper triangle (rows above the diagonal), roots -1.</summary>
    private static int[] UpperEtree(int n, int[] ap, int[] ai)
    {
        var parent = new int[n];
        var ancestor = new int[n];
        Array.Fill(parent, -1);
        Array.Fill(ancestor, -1);
        for (int k = 0; k < n; k++)
        {
            for (int q = ap[k]; q < ap[k + 1]; q++)
            {
                int i = ai[q];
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
    /// The column elimination tree, that of <c>AᵀA</c>: each row links the columns it touches in
    /// order, so the product is never formed; roots -1.
    /// </summary>
    private static int[] ColumnEtree(int m, int n, int[] ap, int[] ai)
    {
        var identity = new int[n];
        for (int k = 0; k < n; k++)
        {
            identity[k] = k;
        }

        return ColamdColumnEtree(m, n, ap, ai, identity);
    }
}
