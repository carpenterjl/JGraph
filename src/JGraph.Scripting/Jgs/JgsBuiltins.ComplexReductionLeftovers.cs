using System.Numerics;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The complex and argument leftovers of item 378 (ADR 0407), each measured in R2025b 25.2: a
/// complex product step as R2025b's prod and cumprod take it, and prod's refusals of its first
/// argument and of its option words.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// One step of R2025b's complex prod or cumprod: <paramref name="acc"/> times <paramref name="z"/>.
    /// A factor whose imaginary part alone is zero is a real number and one whose real part alone is
    /// zero an imaginary number, and only the parts that are there are multiplied (prod([2 Inf+1i])
    /// is Inf+2i, prod([1i Inf]) is Inf*1i); two general factors, a zero among them, take the full
    /// (ac - bd) + (ad + bc)i. A single product rounds each of the four products and each sum to
    /// single (oi378 probes: 214 of 214 prefix products matched by their bits).
    /// </summary>
    private static Complex ComplexProductStep(Complex acc, Complex z, bool single)
    {
        static int Kind(Complex v) => v.Imaginary == 0 && v.Real != 0 ? 1 : v.Real == 0 && v.Imaginary != 0 ? 2 : 0;
        double Times(double p, double q) => single ? (float)p * (float)q : p * q;
        double Plus(double p, double q) => single ? (float)p + (float)q : p + q;

        double a = acc.Real, b = acc.Imaginary, c = z.Real, d = z.Imaginary;
        return (Kind(acc), Kind(z)) switch
        {
            (1, 1) => new Complex(Times(a, c), 0),
            (1, 2) => new Complex(0, Times(a, d)),
            (1, _) => new Complex(Times(a, c), Times(a, d)),
            (2, 1) => new Complex(0, Times(b, c)),
            (2, 2) => new Complex(-Times(b, d), 0),
            (2, _) => new Complex(-Times(b, d), Times(b, c)),
            (_, 1) => new Complex(Times(a, c), Times(b, c)),
            (_, 2) => new Complex(-Times(b, d), Times(a, d)),
            _ => new Complex(Plus(Times(a, c), -Times(b, d)), Plus(Times(a, d), Times(b, c))),
        };
    }

    private static readonly string[] ProdFlagWords = ["double", "native", "default", "omitnan", "includenan", "omitmissing", "includemissing"];

    /// <summary>
    /// R2025b's prod reads its arguments before any arithmetic (oi378 po_*): a char array of other
    /// than one character is <c>charInput</c> (one character is its code), a string or cell
    /// <c>wrongInput</c>; a word in the dimension's slot that is no option is <c>unknownOption</c>,
    /// anything after the dimension that is no flag <c>unknownFlag</c>, and two output classes or two
    /// NaN flags are refused. A <c>[]</c> in the dimension's slot is the default dimension. Hands back
    /// the arguments to reduce.
    /// </summary>
    private static IReadOnlyList<JgsValue> CheckedProdArguments(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count == 0)
        {
            return args;
        }

        JgsValue subject = args[0];
        if (subject.IsStringArray || subject.Type is JgsType.Cell or JgsType.Struct)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:prod:wrongInput", "Invalid data type. First argument must be numeric or logical.");
        }

        var checkedArgs = args.ToList();
        bool text = subject.Type == JgsType.String || subject.IsCharMatrix;
        if (text)
        {
            int length = subject.Type == JgsType.String ? subject.AsString.Length : subject.ArrayLength;

            // One character asked for 'native' is refused too (open item 387, ADR 0415: prod('a', 'native')).
            bool native = args.Skip(1).Any(static a => IsTextScalar(a) && TextOf(a).Equals("native", StringComparison.OrdinalIgnoreCase));
            if (length != 1 || native)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:prod:charInput", "PROD does not work with char inputs.");
            }

            checkedArgs[0] = JgsValue.Number(subject.Type == JgsType.String ? subject.AsString[0] : subject.ElementAt(0).AsNumber);
        }

        int outtypes = 0, nanFlags = 0;
        bool positional = false;
        for (int k = 1; k < args.Count; k++)
        {
            JgsValue given = args[k];
            if (IsTextScalar(given))
            {
                string word = TextOf(given).ToLowerInvariant();
                bool flag = Array.IndexOf(ProdFlagWords, word) >= 0;
                if (k == 1 && !flag && word != "all")
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:prod:unknownOption",
                        "Invalid option. Option must be 'all', 'double', 'native', 'default', 'omitnan', 'includenan', 'omitmissing' or 'includemissing'.");
                }

                if (k > 1 && !flag)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:prod:unknownFlag",
                        "Invalid option. Option must be 'double', 'native', 'default', 'omitnan', 'includenan', 'omitmissing' or 'includemissing'.");
                }

                positional |= k == 1 && word == "all";
                outtypes += word is "double" or "native" or "default" ? 1 : 0;
                nanFlags += word is "omitnan" or "includenan" or "omitmissing" or "includemissing" ? 1 : 0;
                continue;
            }

            if (k > 1 && positional)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:prod:unknownFlag",
                    "Invalid option. Option must be 'double', 'native', 'default', 'omitnan', 'includenan', 'omitmissing' or 'includemissing'.");
            }

            positional |= k == 1;
        }

        if (outtypes > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:prod:repeatedFlagOutType",
                "Invalid option combination. Can only set one of 'double', 'native', and 'default'.");
        }

        if (nanFlags > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:prod:repeatedFlagNaN",
                "Invalid option combination. Can only set one of 'omitnan', 'includenan', 'omitmissing' and 'includemissing'.");
        }

        // prod(x, [], ...) reduces along the default dimension (oi378 po_empty_dim).
        if (checkedArgs.Count >= 2 && checkedArgs[1].Type == JgsType.Array && checkedArgs[1].ArrayLength == 0
            && !checkedArgs[1].IsCharMatrix && !checkedArgs[1].IsStringArray)
        {
            checkedArgs.RemoveAt(1);
        }

        return checkedArgs;
    }

    /// <summary>
    /// R2025b's integer sum and prod asked for 'native' fold left to right and saturate at every step
    /// (oi378 probes: sum(int8([100;100;-50]),'native') is 77, prod(int8([100 2 -1]),'native') -127);
    /// 'all' and a leading block of dimensions fold the run in memory order. Null for anything else
    /// (a real dense integer array of 8 to 32 bits, a dimension, 'all' or a leading-block vector), which
    /// keeps the road it had.
    /// </summary>
    private static JgsValue? SaturatingNativeFold(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (name is not ("sum" or "prod") || args.Count < 2 || args[0].Type != JgsType.Array || args[0].IsCharMatrix
            || args[0].IsStringArray || args[0].IsPackedComplex || IsLogicalValue(args[0])
            || args[0].NumericClass is not (JgsNumericClass.Int8 or JgsNumericClass.UInt8 or JgsNumericClass.Int16
                or JgsNumericClass.UInt16 or JgsNumericClass.Int32 or JgsNumericClass.UInt32))
        {
            return null;
        }

        JgsNumericClass numericClass = args[0].NumericClass;
        int[] dims = args[0].Dims;
        bool native = false, all = false;
        int[]? named = null;
        for (int k = 1; k < args.Count; k++)
        {
            if (IsTextScalar(args[k]))
            {
                string word = TextOf(args[k]).ToLowerInvariant();
                native = word == "native" || (native && word is not ("double" or "default"));
                all |= word == "all";
                continue;
            }

            if (k != 1 || args[k].Type is not (JgsType.Number or JgsType.Array) || args[k].IsCharMatrix || args[k].IsStringArray)
            {
                return null;
            }

            double[] given = args[k].Type == JgsType.Number ? [args[k].AsNumber] : ToDoubles(name, args[k], line, col);
            if (given.Length == 0 || Array.Exists(given, static d => d < 1 || d != Math.Floor(d) || d > int.MaxValue))
            {
                return null;
            }

            named = Array.ConvertAll(given, static d => (int)d);
        }

        if (!native || args[0].ArrayLength == 0)
        {
            return null;
        }

        int along;
        int[] work;
        if (all)
        {
            (work, along) = ([args[0].ArrayLength, 1], 1);
        }
        else if (named is { Length: > 1 })
        {
            if (LeadingBlockDims(dims, named) is not { } merged)
            {
                return null;
            }

            (work, along) = (merged, 1);
        }
        else
        {
            along = named is { } one ? one[0] : JgsMatrix.DefaultDim(dims);
            work = dims;
        }

        if (along > work.Length)
        {
            return null; // a dimension past the last is the array itself, the old road answers it
        }

        int stride = 1;
        for (int d = 0; d < along - 1; d++)
        {
            stride *= work[d];
        }

        int count = work[along - 1];
        int outer = args[0].ArrayLength / (stride * count);
        double[] flat = ToDoubles(name, args[0], line, col);
        var folded = new double[stride * outer];
        bool product = name == "prod";
        for (int o = 0; o < outer; o++)
        {
            for (int i = 0; i < stride; i++)
            {
                int at = (o * count * stride) + i;
                double running = flat[at];
                for (int step = 1; step < count; step++)
                {
                    double next = flat[at + (step * stride)];
                    running = JgsNumericClasses.Convert(product ? running * next : running + next, numericClass);
                }

                folded[(o * stride) + i] = running;
            }
        }

        int[] shape = (int[])dims.Clone();
        if (all)
        {
            shape = [1, 1];
        }
        else
        {
            foreach (int d in named ?? [along])
            {
                if (d - 1 < shape.Length)
                {
                    shape[d - 1] = 1;
                }
            }
        }

        JgsValue answer = folded.Length == 1 ? JgsValue.Number(folded[0]) : JgsMatrix.FromColumnMajorDims(folded, shape);
        return JgsNumericClasses.Stamp(answer, numericClass);
    }
}
