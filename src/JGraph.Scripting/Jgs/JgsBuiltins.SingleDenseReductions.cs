namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>prod</c>, <c>cumsum</c>, <c>cumprod</c>, <c>var</c> and <c>std</c> of a dense real single
/// array in single, in R2025b's order (open item 368, ADR 0397; probes oi368 bits, bits2: 1,100
/// random vectors of 1 to a million elements and 40 shapes, every result matched by its bits).
/// A product down a column vector or along a row vector, or <c>'all'</c>, multiplies a run of fewer than 44 elements left
/// to right and a longer one in sum's four lanes (ADR 0394); a product down the columns of a matrix,
/// along any other dimension, over a vector of dimensions or with <c>'omitnan'</c> (NaN as one) is
/// a left fold per output. <c>cumsum</c> and <c>cumprod</c> are left folds, from the end for
/// <c>'reverse'</c>, a NaN under <c>'omitnan'</c> repeating the running value. <c>var</c> is
/// <c>var.m</c>'s arithmetic over sum's single sums, and <c>std</c> its square root.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>A real dense single array's elements and shape, or null for anything else.</summary>
    private static (double[] Values, int[] Dims)? RealSingleElements(JgsValue value, string name, int line, int col)
    {
        if (!IsDenseSingle(value) || value.Type == JgsType.Complex || IsComplexDense(value))
        {
            return null;
        }

        int[] dims = value.Type == JgsType.Array ? SizeDims(value) : [1, 1];
        double[] values = value.Type == JgsType.Array ? ToDoubles(name, value, line, col) : [value.AsNumber];
        return values.Length == 0 ? null : (values, dims);
    }

    /// <summary>
    /// The inner length, the count along <paramref name="along"/> (1-based, past the array's
    /// dimensions a count of one) and the outer length of a reduction, and the reduced shape.
    /// </summary>
    private static (int Inner, int Count, int Outer, int[] Shape) ReductionGeometry(int[] dims, int along)
    {
        int inner = 1, outer = 1;
        for (int d = 0; d < Math.Min(along - 1, dims.Length); d++)
        {
            inner *= dims[d];
        }

        int count = along - 1 < dims.Length ? dims[along - 1] : 1;
        for (int d = along; d < dims.Length; d++)
        {
            outer *= dims[d];
        }

        int[] shape = (int[])dims.Clone();
        if (along - 1 < shape.Length)
        {
            shape[along - 1] = 1;
        }

        return (inner, count, outer, shape);
    }

    /// <summary>
    /// A vector of dimensions as a leading block (every dimension up to the last named one is named
    /// or a singleton): the dimensions merged into one, reduced along the first. Null otherwise.
    /// </summary>
    private static int[]? LeadingBlockDims(int[] dims, int[] vecdim)
    {
        var named = new HashSet<int>(vecdim);
        int last = 0;
        for (int d = 1; d <= dims.Length; d++)
        {
            if (named.Contains(d))
            {
                last = d;
            }
        }

        if (last == 0)
        {
            return null;
        }

        for (int d = 1; d <= last; d++)
        {
            if (!named.Contains(d) && dims[d - 1] != 1)
            {
                return null;
            }
        }

        int merged = 1;
        for (int d = 0; d < last; d++)
        {
            merged *= dims[d];
        }

        int[] rest = dims.Skip(last).ToArray();
        return rest.Length == 0 ? [merged, 1] : [merged, .. rest];
    }

    private static JgsValue SingleAnswer(double[] values, int[] shape) =>
        JgsNumericClasses.Stamp(values.Length == 1 ? JgsValue.Number(values[0]) : JgsMatrix.FromColumnMajorDims(values, shape), JgsNumericClass.Single);

    /// <summary>
    /// <c>prod</c>, <c>cumsum</c> or <c>cumprod</c> of a dense real single array, or null to hand the
    /// call back (complex, empty, <c>'double'</c>, a vector of dimensions that is not a leading block,
    /// anything the parse left over).
    /// </summary>
    private static JgsValue? SingleDenseProductOrRun(
        string name, IReadOnlyList<JgsValue> args, int? dim, int[]? vecdim, JgsValue[] extra, bool all, bool omitNan, bool reverse, int line, int col)
    {
        if (extra.Length > 0 || RealSingleElements(args[0], name, line, col) is not var (values, dims)
            || args.Skip(1).Any(a => IsTextScalar(a) && TextOf(a).Equals("double", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        if (name == "prod")
        {
            bool folded = omitNan;
            int[]? keptShape = null;
            if (vecdim is not null)
            {
                if (LeadingBlockDims(dims, vecdim) is not { } merged)
                {
                    return null;
                }

                // The answer keeps the array's dimensions, each named one made 1 (oi368 sp_prod_vecdim3).
                keptShape = (int[])dims.Clone();
                foreach (int d in vecdim)
                {
                    if (d - 1 < keptShape.Length)
                    {
                        keptShape[d - 1] = 1;
                    }
                }

                dims = merged;
                dim = 1;
                folded = true;
            }

            if (all)
            {
                double whole = SingleRunProduct(values, 0, 1, values.Length, lanes: !omitNan, omitNan);
                return SingleAnswer([whole], [1, 1]);
            }

            int along = dim ?? DefaultReductionDim(dims);
            (int inner, int count, int outer, int[] shape) = ReductionGeometry(dims, along);
            // Lanes only down a column or along a row; a vector laid along a later dimension folds
            // (oi368 sp_prod_dim3_vec).
            bool vector = inner == 1 && outer == 1 && along <= 2;
            var answer = new double[inner * outer];
            for (int o = 0; o < outer; o++)
            {
                for (int i = 0; i < inner; i++)
                {
                    answer[(o * inner) + i] = SingleRunProduct(values, (o * inner * count) + i, inner, count, lanes: vector && !folded, omitNan);
                }
            }

            return SingleAnswer(answer, keptShape ?? shape);
        }

        if (all || vecdim is not null)
        {
            return null;
        }

        int alongRun = dim ?? DefaultReductionDim(dims);
        (int runInner, int runCount, int runOuter, _) = ReductionGeometry(dims, alongRun);
        bool product = name == "cumprod";
        var running = new double[values.Length];
        for (int o = 0; o < runOuter; o++)
        {
            for (int i = 0; i < runInner; i++)
            {
                float acc = product ? 1f : 0f;
                bool started = false;
                for (int step = 0; step < runCount; step++)
                {
                    int j = reverse ? runCount - 1 - step : step;
                    int at = (o * runInner * runCount) + (j * runInner) + i;
                    float v = (float)values[at];
                    if (!(omitNan && float.IsNaN(v)))
                    {
                        acc = !started ? v : product ? acc * v : acc + v;
                        started = true;
                    }

                    running[at] = acc;
                }
            }
        }

        return SingleAnswer(running, dims);
    }

    /// <summary>
    /// One run of a product, <paramref name="count"/> elements <paramref name="stride"/> apart: in
    /// sum's four lanes from 44 elements when <paramref name="lanes"/>, else left to right; NaN read
    /// as one under <paramref name="omitNan"/>.
    /// </summary>
    private static double SingleRunProduct(double[] x, int start, int stride, int count, bool lanes, bool omitNan)
    {
        float Read(int k)
        {
            float v = (float)x[start + (k * stride)];
            return omitNan && float.IsNaN(v) ? 1f : v;
        }

        if (!lanes || count < SingleLaneThreshold)
        {
            float p = 1f;
            for (int k = 0; k < count; k++)
            {
                p = k == 0 ? Read(0) : p * Read(k);
            }

            return p;
        }

        float a0 = 1f, a1 = 1f, a2 = 1f, a3 = 1f;
        int m = 0;
        for (; m + 3 < count; m += 4)
        {
            a0 *= Read(m);
            a1 *= Read(m + 1);
            a2 *= Read(m + 2);
            a3 *= Read(m + 3);
        }

        if (m < count) a0 *= Read(m++);
        if (m < count) a1 *= Read(m++);
        if (m < count) a2 *= Read(m);
        return ((a0 * a1) * a2) * a3;
    }

    /// <summary>
    /// R2025b's single sum of each output along <paramref name="along"/> (0 for every element),
    /// NaN as zero under <paramref name="omitNan"/>: a contiguous run in four lanes from 44, a strided
    /// one a left fold (ADR 0394).
    /// </summary>
    private static double[] SingleSumsAlong(double[] x, int[] dims, int along, bool omitNan, bool inDouble = false, bool lanes = true)
    {
        double Read(double v) => omitNan && double.IsNaN(v) ? 0 : v;
        if (along == 0)
        {
            return [SingleRunSum(Array.ConvertAll(x, Read), contiguous: lanes, inDouble)];
        }

        (int inner, int count, int outer, _) = ReductionGeometry(dims, along);
        var answer = new double[inner * outer];
        var run = new double[count];
        for (int o = 0; o < outer; o++)
        {
            for (int i = 0; i < inner; i++)
            {
                for (int j = 0; j < count; j++)
                {
                    run[j] = Read(x[(o * inner * count) + (j * inner) + i]);
                }

                answer[(o * inner) + i] = SingleRunSum(run, contiguous: lanes && inner == 1, inDouble);
            }
        }

        return answer;
    }

    /// <summary>A reduced value per output spread back over the reduced dimension (0: every element).</summary>
    private static double ReducedAt(double[] reduced, int[] dims, int along, int index)
    {
        if (along == 0)
        {
            return reduced[0];
        }

        (int inner, int count, _, _) = ReductionGeometry(dims, along);
        int o = index / (inner * count);
        int i = index % inner;
        return reduced[(o * inner) + i];
    }

    /// <summary>
    /// <c>var</c> or <c>std</c> of a dense real single array as <c>var.m</c> computes it, every step
    /// in single over R2025b's single sums; null hands the call back (complex, empty, an option or
    /// weight this reading does not take, a vector of dimensions that is not a leading block).
    /// </summary>
    private static JgsValue? SingleDenseSpread(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (RealSingleElements(args[0], name, line, col) is not var (x, dims))
        {
            return null;
        }

        return SpreadOf(name, args, x, null, dims, single: true, line, col);
    }

    /// <summary>
    /// <c>var</c> or <c>std</c> of a dense complex single or double array as <c>var.m</c> computes
    /// it, <c>abs(x - m).^2</c> over the sums (open item 378, ADR 0407): in single over R2025b's single
    /// sums, in double over left folds. Null hands the call back.
    /// </summary>
    private static JgsValue? ComplexDenseSpread(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        JgsValue given = args[0];
        if (!IsComplexDense(given) || !(given.NumericClass is JgsNumericClass.Double or JgsNumericClass.Single))
        {
            return null;
        }

        System.Numerics.Complex[] z = given.Type == JgsType.Array ? ColumnComplex(name, given, line, col) : [given.AsComplex];
        if (z.Length == 0)
        {
            return null;
        }

        int[] dims = given.Type == JgsType.Array ? SizeDims(given) : [1, 1];
        return SpreadOf(name, args, Array.ConvertAll(z, static v => v.Real), Array.ConvertAll(z, static v => v.Imaginary), dims,
            single: given.NumericClass == JgsNumericClass.Single, line, col);
    }

    /// <summary>var.m's options read for <see cref="SpreadAlong"/>; null for one it does not take.</summary>
    private static JgsValue? SpreadOf(
        string name, IReadOnlyList<JgsValue> args, double[] x, double[]? xi, int[] dims, bool single, int line, int col)
    {
        // The words first: var.m's four NaN flags, whole and case-blind here.
        bool omitNan = false;
        var rest = new List<JgsValue>();
        for (int k = 1; k < args.Count; k++)
        {
            if (IsTextScalar(args[k]) && TextOf(args[k]).ToLowerInvariant() is var word
                && word is "omitnan" or "includenan" or "omitmissing" or "includemissing")
            {
                omitNan = word is "omitnan" or "omitmissing";
                continue;
            }

            rest.Add(args[k]);
        }

        if (rest.Count > 2)
        {
            return null;
        }

        // The weight: 0 or 1 (or empty), or a real single or double vector.
        double[]? weights = null;
        double w = 0;
        bool weightSingle = false;
        if (rest.Count >= 1)
        {
            JgsValue given = rest[0];
            if (given.IsCharMatrix || given.Type is JgsType.String or JgsType.Complex || IsLogicalValue(given) || IsComplexDense(given)
                || !(given.NumericClass is JgsNumericClass.Double or JgsNumericClass.Single))
            {
                return null;
            }

            double[] read = given.Type == JgsType.Array ? ToDoubles(name, given, line, col) : [given.AsNumber];
            if (read.Length == 1 && read[0] is 0 or 1)
            {
                w = read[0];
            }
            else if (read.Length > 1)
            {
                weights = read;
                weightSingle = given.NumericClass == JgsNumericClass.Single;
            }
            else if (read.Length == 1)
            {
                return null;
            }
        }

        // A double array weighted in single answers single (var.m's w .* x): not measured.
        if (!single && weightSingle)
        {
            return null;
        }

        // The dimension: a number, 'all', or a vector of dimensions that is a leading block.
        int along;
        if (rest.Count == 2)
        {
            JgsValue d = rest[1];
            if (IsTextScalar(d) && TextOf(d).Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                along = 0;
            }
            else if (d.Type == JgsType.Number && d.AsNumber == Math.Floor(d.AsNumber) && d.AsNumber >= 1)
            {
                along = (int)d.AsNumber;
            }
            else if (d.Type == JgsType.Array && !d.IsCharMatrix && d.ArrayLength > 1 && weights is null)
            {
                int[] vecdim = Array.ConvertAll(ToDoubles(name, d, line, col), static v => (int)v);
                if (vecdim.Distinct().Count() != vecdim.Length || Array.Exists(vecdim, static v => v < 1)
                    || LeadingBlockDims(dims, vecdim) is not { } merged)
                {
                    return null;
                }

                int[] reducedShape = (int[])dims.Clone();
                foreach (int v in vecdim)
                {
                    if (v - 1 < reducedShape.Length)
                    {
                        reducedShape[v - 1] = 1;
                    }
                }

                JgsValue? onMerged = SpreadAlong(name, x, xi, merged, 1, w, null, false, omitNan, single);
                return onMerged is null ? null : Reshaped(onMerged, reducedShape);
            }
            else
            {
                return null;
            }
        }
        else
        {
            along = DefaultReductionDim(dims);
        }

        if (weights is not null && along == 0)
        {
            return null;
        }

        return SpreadAlong(name, x, xi, dims, along, w, weights, weightSingle, omitNan, single);
    }

    private static JgsValue Reshaped(JgsValue value, int[] shape)
    {
        if (value.Type != JgsType.Array)
        {
            return value;
        }

        value.ReshapeDims(shape);
        return value;
    }

    /// <summary>
    /// |z| of a single complex number in single: the square root of the exact sum of squares,
    /// rounded once (an infinite part makes it infinite, as hypot does).
    /// </summary>
    private static float SingleMagnitude(float re, float im)
    {
        if (float.IsInfinity(re) || float.IsInfinity(im))
        {
            return float.PositiveInfinity;
        }

        // The magnitude rounded once from double, which is exact for single parts. R2025b's single
        // abs is a vector library's and is off by an ulp here and there (oi378 p11: 4 of 257 values
        // matched no model, a fused or single-rounded sum included); a divergence (ADR 0407).
        return (float)Math.Sqrt(((double)re * re) + ((double)im * im));
    }

    /// <summary>
    /// var.m's two branches along one dimension (0: every element): in single for a single array,
    /// in double for a double one; <paramref name="xi"/> holds a complex array's imaginary parts.
    /// </summary>
    private static JgsValue? SpreadAlong(
        string name, double[] x, double[]? xi, int[] dims, int along, double w, double[]? weights, bool weightSingle, bool omitNan, bool single)
    {
        (int inner, int count, int outer, int[] shape) = along == 0 ? (1, x.Length, 1, new[] { 1, 1 }) : ReductionGeometry(dims, along);
        int outputs = inner * outer;
        var y = new double[outputs];

        // A complex element with a NaN part is missing as a whole (isnan of it is true).
        if (xi is not null && omitNan)
        {
            x = (double[])x.Clone();
            xi = (double[])xi.Clone();
            for (int k = 0; k < x.Length; k++)
            {
                if (double.IsNaN(x[k]) || double.IsNaN(xi[k]))
                {
                    x[k] = xi[k] = double.NaN;
                }
            }
        }

        double Round(double v) => single ? (float)v : v;
        double[] Sums(double[] a, bool omit) => single
            ? SingleSumsAlong(a, dims, along, omit)
            : SingleSumsAlong(a, dims, along, omit, inDouble: true, lanes: false);

        // abs(x - m).^2 of element k, m the mean of its output (re, im).
        double Spread2(int k, double[] mRe, double[]? mIm)
        {
            if (single)
            {
                float dr = (float)x[k] - (float)ReducedAt(mRe, dims, along, k);
                float a = xi is null ? Math.Abs(dr) : SingleMagnitude(dr, (float)xi[k] - (float)ReducedAt(mIm!, dims, along, k));
                return a * a;
            }

            double r = x[k] - ReducedAt(mRe, dims, along, k);
            double m = xi is null ? Math.Abs(r) : double.Hypot(r, xi[k] - ReducedAt(mIm!, dims, along, k));
            return m * m;
        }

        // The weighted values w .* x, real and imaginary parts.
        (double[] Re, double[]? Im) Weighted(Func<int, double> weightOf)
        {
            var re = new double[x.Length];
            double[]? im = xi is null ? null : new double[x.Length];
            for (int k = 0; k < x.Length; k++)
            {
                re[k] = single ? (float)weightOf(k) * (float)x[k] : weightOf(k) * x[k];
                if (im is not null)
                {
                    im[k] = single ? (float)weightOf(k) * (float)xi![k] : weightOf(k) * xi![k];
                }
            }

            return (re, im);
        }

        if (weights is null)
        {
            if (!omitNan)
            {
                int n = count;
                double denom = w == 0 ? (n > 1 ? n - 1 : n) : n;
                double[] mRe = Array.ConvertAll(Sums(x, false), s => Round(s / n));
                double[]? mIm = xi is null ? null : Array.ConvertAll(Sums(xi, false), s => Round(s / n));
                var squares = new double[x.Length];
                for (int k = 0; k < x.Length; k++)
                {
                    squares[k] = Spread2(k, mRe, mIm);
                }

                double[] total = Sums(squares, false);
                for (int k = 0; k < outputs; k++)
                {
                    y[k] = Round(total[k] / denom);
                }
            }
            else
            {
                var present = Array.ConvertAll(x, static v => double.IsNaN(v) ? 0.0 : 1.0);
                double[] counts = SingleSumsAlong(present, dims, along, false, inDouble: true);
                double[] sums = Sums(x, true);
                double[]? sumsIm = xi is null ? null : Sums(xi, true);
                var mRe = new double[outputs];
                double[]? mIm = xi is null ? null : new double[outputs];
                for (int k = 0; k < outputs; k++)
                {
                    mRe[k] = Round(sums[k] / counts[k]);
                    if (mIm is not null)
                    {
                        mIm[k] = Round(sumsIm![k] / counts[k]);
                    }
                }

                var squares = new double[x.Length];
                var finite = new double[x.Length];
                for (int k = 0; k < x.Length; k++)
                {
                    squares[k] = Spread2(k, mRe, mIm);
                    finite[k] = double.IsNaN(squares[k]) ? 0 : 1;
                }

                double[] total = Sums(squares, true);
                double[] kept = SingleSumsAlong(finite, dims, along, false, inDouble: true);
                for (int k = 0; k < outputs; k++)
                {
                    double n = counts[k];
                    double denom = w == 0 ? (n == 0 ? 0 : n == 1 ? 1 : n - 1) : n;
                    y[k] = kept[k] < n ? double.NaN : Round(total[k] / denom);
                }
            }
        }
        else
        {
            // var(x, w, dim): w normalized by its own sum (in its class, sum's lanes), then the
            // weighted mean and the weighted squares; under 'omitnan' a NaN takes its weight with it.
            if (weights.Length != count || Array.Exists(weights, static v => double.IsNaN(v) || v < 0))
            {
                return null;
            }

            if (!omitNan)
            {
                double wsum = SingleRunSum(weights, contiguous: single, inDouble: !weightSingle);
                var wn = Array.ConvertAll(weights, v => single ? (double)(float)(weightSingle ? (float)v / (float)wsum : v / wsum) : v / wsum);
                (double[] products, double[]? productsIm) = Weighted(k => wn[WeightIndex(dims, along, k)]);
                double[] m = Sums(products, false);
                double[]? mIm = productsIm is null ? null : Sums(productsIm, false);
                var squares = new double[x.Length];
                for (int k = 0; k < x.Length; k++)
                {
                    double weight = wn[WeightIndex(dims, along, k)];
                    squares[k] = single ? (float)weight * (float)Spread2(k, m, mIm) : weight * Spread2(k, m, mIm);
                }

                double[] total = Sums(squares, false);
                for (int k = 0; k < outputs; k++)
                {
                    y[k] = Round(total[k]);
                }
            }
            else
            {
                if (single && !weightSingle)
                {
                    return null;
                }

                var spread = new double[x.Length];
                for (int k = 0; k < x.Length; k++)
                {
                    spread[k] = double.IsNaN(x[k]) ? double.NaN : Round(weights[WeightIndex(dims, along, k)]);
                }

                double[] denom = Sums(spread, true);
                (double[] products, double[]? productsIm) = Weighted(k => spread[k]);
                double[] sums = Sums(products, true);
                double[]? sumsIm = productsIm is null ? null : Sums(productsIm, true);
                var m = new double[outputs];
                double[]? mIm = sumsIm is null ? null : new double[outputs];
                for (int k = 0; k < outputs; k++)
                {
                    m[k] = Round(sums[k] / denom[k]);
                    if (mIm is not null)
                    {
                        mIm[k] = Round(sumsIm![k] / denom[k]);
                    }
                }

                var wx2 = new double[x.Length];
                var flagged = new bool[outputs];
                for (int k = 0; k < x.Length; k++)
                {
                    wx2[k] = single ? (float)spread[k] * (float)Spread2(k, m, mIm) : spread[k] * Spread2(k, m, mIm);
                    if (double.IsNaN(wx2[k]) && !double.IsNaN(spread[k]))
                    {
                        flagged[OutputIndex(dims, along, k)] = true;
                    }
                }

                double[] total = Sums(wx2, true);
                for (int k = 0; k < outputs; k++)
                {
                    y[k] = flagged[k] ? double.NaN : Round(total[k] / denom[k]);
                }
            }
        }

        if (name == "std")
        {
            for (int k = 0; k < outputs; k++)
            {
                y[k] = Round(Math.Sqrt(y[k]));
            }
        }

        if (single)
        {
            return SingleAnswer(y, shape);
        }

        return y.Length == 1 ? JgsValue.Number(y[0]) : JgsMatrix.FromColumnMajorDims(y, shape);
    }

    /// <summary>The position along the reduced dimension of element <paramref name="index"/>.</summary>
    private static int WeightIndex(int[] dims, int along, int index)
    {
        (int inner, int count, _, _) = ReductionGeometry(dims, along);
        return (index / inner) % count;
    }

    /// <summary>The output element <paramref name="index"/> reduces into.</summary>
    private static int OutputIndex(int[] dims, int along, int index)
    {
        if (along == 0)
        {
            return 0;
        }

        (int inner, int count, _, _) = ReductionGeometry(dims, along);
        return ((index / (inner * count)) * inner) + (index % inner);
    }
}
