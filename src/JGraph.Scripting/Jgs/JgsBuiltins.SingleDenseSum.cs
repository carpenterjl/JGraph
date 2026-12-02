using System.Numerics;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>sum</c> and <c>mean</c> of a dense single array in single, the way R2025b adds (open item 353,
/// ADR 0394; probes p9b_sum, p9b_sum2, p9b_sum3). A run of fewer than 44 contiguous elements is a
/// left fold in single; from 44 on, element <c>i</c> goes to accumulator <c>i mod 4</c> and the four
/// are added <c>((a0 + a1) + a2) + a3</c>. A reduction whose elements are not contiguous (along the
/// second dimension of a matrix, the third of an N-D array) is a left fold per output. NaN under
/// <c>'omitnan'</c> counts as zero where it stands; the parts of a complex sum are summed apart;
/// <c>'double'</c> runs the same lanes in double. <c>sum(single([1e8 3 3]))</c> is 1e8, a thousand
/// <c>single(0.1)</c> 100.00024.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>R2025b's first length summed in four lanes rather than one (p9b_sum2: 43 folds, 44 lanes).</summary>
    private const int SingleLaneThreshold = 44;

    private static bool IsDenseSingle(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Complex or JgsType.Array
        && !value.IsCharMatrix && !value.IsStringArray && !value.IsTime && !IsLogicalValue(value)
        && value.NumericClass == JgsNumericClass.Single;

    /// <summary>
    /// <c>sum</c> or <c>mean</c> of a dense single array, or null to hand the call back to the
    /// general road (an empty array, a dimension past the array's, a vector of dimensions that is not
    /// a leading block, or anything the parse left over).
    /// </summary>
    private static JgsValue? SingleDenseReduction(
        string name, IReadOnlyList<JgsValue> args, int? dim, int[]? vecdim, JgsValue[] extra, bool all, bool omitNan, int line, int col)
    {
        if (extra.Length > 0 || !IsDenseSingle(args[0]))
        {
            return null;
        }

        JgsValue subject = args[0];
        int[] dims = subject.Type == JgsType.Array ? SizeDims(subject) : [1, 1];
        long total = 1;
        foreach (int d in dims)
        {
            total *= d;
        }

        if (total == 0)
        {
            return null;
        }

        if (vecdim is not null)
        {
            // A leading block of dimensions (every one of them up to k, the singletons aside) is a
            // contiguous run per output, as one dimension is; anything else takes the general road.
            var named = new HashSet<int>(vecdim);
            int last = 0;
            for (int d = 1; d <= dims.Length; d++)
            {
                if (named.Contains(d))
                {
                    last = d;
                }
            }

            for (int d = 1; d <= last; d++)
            {
                if (!named.Contains(d) && dims[d - 1] != 1)
                {
                    return null;
                }
            }

            if (last == 0)
            {
                return null;
            }

            if (last >= dims.Length || dims.Skip(last).All(static d => d == 1))
            {
                all = true;
            }
            else
            {
                dims = [(int)dims.Take(last).Aggregate(1L, static (p, d) => p * d), .. dims.Skip(last)];
                dim = 1;
            }
        }

        int along;
        if (all)
        {
            along = 0;
        }
        else
        {
            along = dim ?? DefaultReductionDim(dims);
            if (along > dims.Length)
            {
                return null;
            }
        }

        bool inDouble = args.Skip(1).Any(a => IsTextScalar(a) && TextOf(a).Equals("double", StringComparison.OrdinalIgnoreCase));
        Complex[] values = subject.Type == JgsType.Array ? ColumnComplex(name, subject, line, col) : [subject.AsComplex];
        bool complex = subject.Type == JgsType.Complex || values.Any(static z => z.Imaginary != 0);

        int inner = 1, count, outer = 1;
        int[] shape;
        if (all)
        {
            count = values.Length;
            shape = [1, 1];
        }
        else
        {
            for (int d = 0; d < along - 1; d++)
            {
                inner *= dims[d];
            }

            count = dims[along - 1];
            for (int d = along; d < dims.Length; d++)
            {
                outer *= dims[d];
            }

            shape = (int[])dims.Clone();
            shape[along - 1] = 1;
        }

        var answer = new Complex[inner * outer];
        var re = new double[count];
        var im = new double[count];
        for (int o = 0; o < outer; o++)
        {
            for (int i = 0; i < inner; i++)
            {
                int kept = 0;
                for (int j = 0; j < count; j++)
                {
                    Complex v = values[(o * inner * count) + (j * inner) + i];
                    bool nan = double.IsNaN(v.Real) || double.IsNaN(v.Imaginary);
                    if (omitNan && nan)
                    {
                        re[j] = 0;
                        im[j] = 0;
                        continue;
                    }

                    re[j] = v.Real;
                    im[j] = v.Imaginary;
                    kept++;
                }

                // A run along contiguous memory goes to the lanes; one strided across it is a fold.
                bool contiguous = inner == 1;
                double sumRe = SingleRunSum(re, contiguous, inDouble);
                double sumIm = complex ? SingleRunSum(im, contiguous, inDouble) : 0;
                if (name == "mean")
                {
                    int divisor = omitNan ? kept : count;
                    if (divisor == 0)
                    {
                        sumRe = double.NaN;
                        sumIm = complex ? double.NaN : 0;
                    }
                    else if (inDouble)
                    {
                        sumRe /= divisor;
                        sumIm /= divisor;
                    }
                    else
                    {
                        sumRe = (float)sumRe / (float)divisor;
                        sumIm = (float)sumIm / (float)divisor;
                    }
                }

                answer[(o * inner) + i] = new Complex(sumRe, sumIm);
            }
        }

        bool real = !complex || Array.TrueForAll(answer, static z => z.Imaginary == 0);
        JgsValue result = answer.Length == 1
            ? (real ? JgsValue.Number(answer[0].Real) : JgsValue.ComplexNum(answer[0]))
            : real
                ? JgsMatrix.FromColumnMajorDims(Array.ConvertAll(answer, static z => z.Real), shape)
                : JgsMatrix.FromElementsDims(Array.ConvertAll(answer, static z => JgsValue.ComplexNum(z)), shape);
        return inDouble ? result : JgsNumericClasses.Stamp(result, JgsNumericClass.Single);
    }

    /// <summary>
    /// <c>sparse(i, j, v)</c>'s duplicates with single values, each position summed in single in the
    /// order its entries arrive (p9b sp_dup_single: <c>[1e8 3 3]</c> at one place is 1e8). One
    /// triplet a position is left, at its first arrival.
    /// </summary>
    private static (int, int, double)[] SingleSummedDuplicates((int, int, double)[] triplets)
    {
        var at = new Dictionary<(int, int), int>();
        var kept = new List<(int, int, double)>(triplets.Length);
        foreach ((int r, int c, double v) in triplets)
        {
            if (at.TryGetValue((r, c), out int k))
            {
                kept[k] = (r, c, (float)kept[k].Item3 + (float)v);
            }
            else
            {
                at[(r, c)] = kept.Count;
                kept.Add((r, c, v));
            }
        }

        return [.. kept];
    }

    /// <summary>The same summing of duplicates for complex values, each part in single.</summary>
    private static (double[] I, double[] J, Complex[] V) SingleSummedDuplicates(double[] i, double[] j, Complex[] v)
    {
        var at = new Dictionary<(double, double), int>();
        var ki = new List<double>(i.Length);
        var kj = new List<double>(i.Length);
        var kv = new List<Complex>(i.Length);
        for (int t = 0; t < i.Length; t++)
        {
            if (at.TryGetValue((i[t], j[t]), out int k))
            {
                kv[k] = new Complex((float)kv[k].Real + (float)v[t].Real, (float)kv[k].Imaginary + (float)v[t].Imaginary);
            }
            else
            {
                at[(i[t], j[t])] = kv.Count;
                ki.Add(i[t]);
                kj.Add(j[t]);
                kv.Add(v[t]);
            }
        }

        return ([.. ki], [.. kj], [.. kv]);
    }

    /// <summary>The first dimension that is not 1, MATLAB's default for a reduction.</summary>
    private static int DefaultReductionDim(int[] dims)
    {
        for (int d = 0; d < dims.Length; d++)
        {
            if (dims[d] != 1)
            {
                return d + 1;
            }
        }

        return 1;
    }

    /// <summary>
    /// One run summed as R2025b sums it: a contiguous run of <see cref="SingleLaneThreshold"/> or
    /// more in four lanes, anything else left to right; in single, or in double for <c>'double'</c>.
    /// </summary>
    private static double SingleRunSum(double[] x, bool contiguous, bool inDouble)
    {
        if (inDouble)
        {
            if (!contiguous || x.Length < SingleLaneThreshold)
            {
                double s = 0;
                foreach (double v in x)
                {
                    s += v;
                }

                return s;
            }

            double d0 = 0, d1 = 0, d2 = 0, d3 = 0;
            int i = 0;
            for (; i + 3 < x.Length; i += 4)
            {
                d0 += x[i];
                d1 += x[i + 1];
                d2 += x[i + 2];
                d3 += x[i + 3];
            }

            if (i < x.Length) d0 += x[i++];
            if (i < x.Length) d1 += x[i++];
            if (i < x.Length) d2 += x[i];
            return ((d0 + d1) + d2) + d3;
        }

        if (!contiguous || x.Length < SingleLaneThreshold)
        {
            float s = 0;
            foreach (double v in x)
            {
                s += (float)v;
            }

            return s;
        }

        float a0 = 0, a1 = 0, a2 = 0, a3 = 0;
        int k = 0;
        for (; k + 3 < x.Length; k += 4)
        {
            a0 += (float)x[k];
            a1 += (float)x[k + 1];
            a2 += (float)x[k + 2];
            a3 += (float)x[k + 3];
        }

        if (k < x.Length) a0 += (float)x[k++];
        if (k < x.Length) a1 += (float)x[k++];
        if (k < x.Length) a2 += (float)x[k];
        return ((a0 + a1) + a2) + a3;
    }
}
