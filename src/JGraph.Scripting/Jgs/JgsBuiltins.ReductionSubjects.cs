namespace JGraph.Scripting.Jgs;

/// <summary>
/// The reductions' first argument as R2025b reads it (open item 387, ADR 0415), each rule measured in
/// R2025b 25.2 (probes 12E p1-p3, fixture oi387_reduction_leftovers): a string array, a cell or a
/// struct is refused under each verb's own identifier (a string scalar reached the builtins as the
/// char row it holds, because they do not keep string arguments); a char subject is its character
/// codes, refused by the running reductions and by a 'native' sum or mean; var and std refuse an
/// integer array and integer or logical weights; median of char is char where the median is one
/// element; mean of a logical array asked for 'native' is double.
/// </summary>
internal static partial class JgsBuiltins
{
    private const string NumericOrLogicalWords = "Invalid data type. First argument must be numeric or logical.";
    private const string RunningWords = "Invalid data type. First input argument must be numeric or logical.";
    private const string NumericWords = "Invalid data type. First argument must be numeric.";
    private const string NumericCharLogicalWords = "Invalid data type. Argument must be numeric, char, or logical.";
    private const string ExtremeWords = "First input array is an invalid data type.";
    private const string NanLikeWords = "Argument following \"like\" must be a variable with a data type that supports NAN, such as a double or single variable.";
    private const string VarWeightsWords = "W must be a double or single vector of nonnegative weights, or a scalar 0 or 1.";

    /// <summary>The verbs whose first argument this file reads, each with R2025b's identifier and words for a string, cell or struct.</summary>
    private static readonly Dictionary<string, (string Id, string Words)> ReductionSubjectRefusals = new(StringComparer.Ordinal)
    {
        ["sum"] = ("MATLAB:sum:wrongInput", NumericOrLogicalWords),
        ["prod"] = ("MATLAB:prod:wrongInput", NumericOrLogicalWords),
        ["any"] = ("MATLAB:any:wrongInput", NumericOrLogicalWords),
        ["all"] = ("MATLAB:all:wrongInput", NumericOrLogicalWords),
        ["mean"] = ("MATLAB:sum:wrongInput", NumericOrLogicalWords),
        ["var"] = ("MATLAB:sum:wrongInput", NumericOrLogicalWords),
        ["std"] = ("MATLAB:sum:wrongInput", NumericOrLogicalWords),
        ["median"] = ("MATLAB:median:wrongInput", NumericWords),
        ["mode"] = ("MATLAB:mode:wrongInput", NumericWords),
        ["cumsum"] = ("MATLAB:cumsum:wrongInput", RunningWords),
        ["cumprod"] = ("MATLAB:cumprod:wrongInput", RunningWords),
        ["cummax"] = ("MATLAB:cummax:wrongInput", RunningWords),
        ["cummin"] = ("MATLAB:cummin:wrongInput", RunningWords),
        ["max"] = ("MATLAB:max:wrongInput", ExtremeWords),
        ["min"] = ("MATLAB:min:wrongInput", ExtremeWords),
        ["bounds"] = ("MATLAB:min:wrongInput", ExtremeWords),
        ["diff"] = ("MATLAB:math:mustBeNumericCharOrLogical", NumericCharLogicalWords),
        ["nnz"] = ("MATLAB:math:mustBeNumericCharOrLogical", NumericCharLogicalWords),
    };

    private static readonly string[] VarNanFlags = ["omitnan", "includenan", "omitmissing", "includemissing"];

    /// <summary>
    /// Wraps each verb of <see cref="ReductionSubjectRefusals"/> so MATLAB code meets R2025b's reading
    /// of its first argument. The wrapper keeps string arguments, so a string subject is seen as one,
    /// and hands the call on as it was (the verb underneath demotes a string scalar option as before).
    /// Registered after the R2025b refusals and before the table math, so a table still reaches each
    /// variable through the verb.
    /// </summary>
    internal static void RegisterReductionSubjects(JgsEnvironment env)
    {
        foreach (string verb in ReductionSubjectRefusals.Keys)
        {
            string name = verb;
            if (!env.Builtins.TryGet(name, out JgsValue existing) || existing.Type != JgsType.Function)
            {
                continue;
            }

            IJgsCallable inner = existing.AsCallable;
            JgsValue[] Both(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
            {
                bool charMedian = false;
                if (JgsRunningDialect.ThreadIsMatlab && args.Count > 0)
                {
                    charMedian = name == "median" && IsCharSubject(args[0]);
                    args = ReadReductionSubject(name, args, line, col);
                }

                int asked = inner is BuiltinFunction { TakesOutputCount: true } ? wanted : Math.Max(wanted, 1);
                JgsValue[] answers = inner is IJgsMultiCallable multi
                    ? multi.CallMultiple(args, asked, line, col)
                    : [inner.Call(args, line, col)];
                if (charMedian && answers.Length > 0 && MedianIsOneElement(args) && !IsLogicalValue(answers[0]))
                {
                    answers[0] = CharOfCodes(answers[0], line, col);
                }

                return answers;
            }

            var wrapper = new BuiltinFunction(name, (args, line, col) => Both(args, 1, line, col)[0])
            {
                MultiOutput = Both,
                KeepsStringArguments = true,
                BindsAnsAsStatement = inner is not BuiltinFunction { BindsAnsAsStatement: false },
                AutoCallsBare = inner is BuiltinFunction { AutoCallsBare: true },
                KnowsWhenDiscarded = inner is BuiltinFunction { KnowsWhenDiscarded: true },
                TakesOutputCount = inner is BuiltinFunction { TakesOutputCount: true },
            };
            env.Builtins.Register(name, JgsValue.Function(wrapper));
        }
    }

    /// <summary>Whether a value is char: a char row or a char matrix.</summary>
    private static bool IsCharSubject(JgsValue value) => value.Type == JgsType.String || value.IsCharMatrix;

    /// <summary>
    /// R2025b's reading of a reduction's arguments: refuses what it refuses, and hands back the
    /// arguments with a char subject as its codes.
    /// </summary>
    private static IReadOnlyList<JgsValue> ReadReductionSubject(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        JgsValue subject = args[0];
        (string id, string words) = ReductionSubjectRefusals[name];
        if (name == "nnz" && args.Count > 1)
        {
            return args; // nnz counts its arguments first (MATLAB:maxrhs)
        }

        if (subject.IsStringArray)
        {
            throw new JgsRuntimeException(line, col, id, words);
        }

        // A struct-backed class (a distribution object, a keyed collection, a tagged stand-in) answers
        // through the definition this wrapper stands in front of; only a plain struct is refused here.
        if (subject.Type == JgsType.Cell || (subject.Type == JgsType.Struct && IsPlainStructOperand(subject)))
        {
            // median and mode sort what they are given (median.m, mode.m): sort's own refusals.
            if (name is "median" or "mode")
            {
                throw subject.Type == JgsType.Cell
                    ? new JgsRuntimeException(line, col, "MATLAB:sort:InputType", "Input argument must be a cell array of character vectors.")
                    : new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction", "Undefined function 'sort' for input arguments of type 'struct'.");
            }

            throw new JgsRuntimeException(line, col, id, words);
        }

        if (name is "var" or "std")
        {
            CheckVarArguments(args, line, col);
        }

        bool native = args.Skip(1).Any(static a => IsTextScalar(a) && TextOf(a).Equals("native", StringComparison.OrdinalIgnoreCase));

        // mean of a logical array asked for 'native' is double (mean.m).
        if (name == "mean" && native && IsLogicalValue(subject))
        {
            return [subject, .. args.Skip(1).Select(static a =>
                IsTextScalar(a) && TextOf(a).Equals("native", StringComparison.OrdinalIgnoreCase) ? JgsValue.Str("double") : a)];
        }

        if (!IsCharSubject(subject))
        {
            return args;
        }

        int count = subject.Type == JgsType.String ? subject.AsString.Length : subject.ArrayLength;
        switch (name)
        {
            case "cumsum" or "cumprod" or "cummax" or "cummin":
                throw new JgsRuntimeException(line, col, id, words);
            case "sum" or "mean" when native:
                throw new JgsRuntimeException(line, col, "MATLAB:sum:nativeAccumOnChar", "Native accumulation on char array is not supported.");
            case "prod":
                return args; // prod's own reading (CheckedProdArguments)
            case "median" or "mode" when count == 0:
                throw new JgsRuntimeException(line, col, "MATLAB:NaN:invalidInputClass", NanLikeWords);
            case "median" when args.Skip(1).Any(static a => IsTextScalar(a) && TextOf(a).Equals("weights", StringComparison.OrdinalIgnoreCase)):
                throw new JgsRuntimeException(line, col, "MATLAB:weights:InvalidData",
                    "Weighting scheme is only supported when the first argument is double or single arrays.");
            case "mode":
                return args; // mode answers char itself
            case "var" or "std" when count == 0 && SizeDims(subject) is [0, 0] && !VarHasDimension(args):
                throw new JgsRuntimeException(line, col, "MATLAB:NaN:invalidInputClass", NanLikeWords);
        }

        var read = args.ToArray();
        read[0] = CodesOfChar(subject);
        return read; // a char second operand of max or min stays text: the verb's own refusals (wrongSecondInputText, secondInputDimAll)
    }

    /// <summary>
    /// var.m's checks before any arithmetic: an integer array is refused, weights other than an
    /// empty or a scalar 0 or 1 must be double or single, and a word that is no NaN flag is refused
    /// (unknownOption in the dimension's slot of a three-argument call, unknownFlag elsewhere).
    /// </summary>
    private static void CheckVarArguments(IReadOnlyList<JgsValue> args, int line, int col)
    {
        JgsValue subject = args[0];
        if (subject.Type is JgsType.Number or JgsType.Array && !IsCharSubject(subject) && !IsLogicalValue(subject)
            && subject.NumericClass.IsInteger())
        {
            throw new JgsRuntimeException(line, col, "MATLAB:var:integerClass", "Invalid data type. First input argument must be single or double.");
        }

        for (int k = 1; k < args.Count; k++)
        {
            if (!IsTextScalar(args[k]))
            {
                continue;
            }

            string word = TextOf(args[k]);
            bool flag = word.Length > 0 && Array.Exists(VarNanFlags, f => f.StartsWith(word, StringComparison.OrdinalIgnoreCase));
            bool all = word.Length > 0 && "all".StartsWith(word, StringComparison.OrdinalIgnoreCase);
            if (!flag && !all)
            {
                throw args.Count == 3 && k == 2
                    ? new JgsRuntimeException(line, col, "MATLAB:var:unknownOption", "Invalid option. Option must be 'omitnan', 'includenan', 'omitmissing' or 'includemissing'.")
                    : new JgsRuntimeException(line, col, "MATLAB:var:unknownFlag", "Invalid option. Option must be 'omitnan', 'includenan', 'omitmissing' or 'includemissing'.");
            }
        }

        if (args.Count < 2 || IsTextScalar(args[1]) || args[1].Type is not (JgsType.Number or JgsType.Bool or JgsType.Array) || args[1].IsCharMatrix)
        {
            return;
        }

        JgsValue weights = args[1];
        int count = weights.Type == JgsType.Array ? weights.ArrayLength : 1;
        if (count == 0)
        {
            return;
        }

        // isequal(w, 0) || isequal(w, 1) holds for any class, true among them.
        double first = (weights.Type == JgsType.Array ? weights.ElementAt(0) : weights).AsNumber;
        if (count == 1 && (first == 0 || first == 1))
        {
            return;
        }

        if (IsLogicalValue(weights) || weights.NumericClass.IsInteger())
        {
            throw new JgsRuntimeException(line, col, "MATLAB:var:invalidWgts", VarWeightsWords);
        }

        // A scalar weight other than 0 or 1 is one weight, refused unless one element is reduced
        // (var.m: numel(w) ~= n with a scalar w is invalidWgts; var('abc', 2)).
        if (count == 1 && weights.Type is JgsType.Number or JgsType.Array && VarReducedLength(args) is { } reduced && reduced != 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:var:invalidWgts", VarWeightsWords);
        }
    }

    /// <summary>How many elements var reduces into each answer along one named or default dimension; null for 'all' or a vector of dimensions.</summary>
    private static int? VarReducedLength(IReadOnlyList<JgsValue> args)
    {
        int[] dims = SizeDims(args[0]);
        if (args.Count >= 3 && !IsTextScalar(args[2]))
        {
            if (args[2].Type != JgsType.Number)
            {
                return null;
            }

            int named = (int)args[2].AsNumber;
            return named >= 1 && named <= dims.Length ? dims[named - 1] : 1;
        }

        if (args.Count >= 3 && "all".StartsWith(TextOf(args[2]), StringComparison.OrdinalIgnoreCase) && TextOf(args[2]).Length > 0)
        {
            return null;
        }

        int first = Array.FindIndex(dims, static d => d != 1);
        return first < 0 ? 1 : dims[first];
    }

    /// <summary>Whether a var or std call names a dimension (var.m's hasDim).</summary>
    private static bool VarHasDimension(IReadOnlyList<JgsValue> args) =>
        args.Count == 4 || (args.Count == 3 && (!IsTextScalar(args[2])
            || (TextOf(args[2]).Length > 0 && "all".StartsWith(TextOf(args[2]), StringComparison.OrdinalIgnoreCase))));

    /// <summary>A char row or matrix as the double array of its codes, in its shape; one code a number.</summary>
    private static JgsValue CodesOfChar(JgsValue text)
    {
        int[] dims = SizeDims(text);
        double[] codes;
        if (text.Type == JgsType.String)
        {
            codes = Array.ConvertAll(text.AsString.ToCharArray(), static c => (double)c);
        }
        else
        {
            codes = new double[text.ArrayLength];
            for (int i = 0; i < codes.Length; i++)
            {
                codes[i] = text.ElementAt(i).AsNumber;
            }
        }

        return codes.Length == 1 ? JgsValue.Number(codes[0]) : JgsMatrix.FromColumnMajorDims(codes, dims);
    }

    /// <summary>
    /// Whether median.m picks one element for each answer (char stays char) rather than averaging
    /// two (a double answer): the count of elements each answer is taken over is odd. <paramref name="args"/>
    /// holds the subject as its codes.
    /// </summary>
    private static bool MedianIsOneElement(IReadOnlyList<JgsValue> args)
    {
        int[] dims = SizeDims(args[0]);
        int Extent(int d) => d - 1 < dims.Length ? dims[d - 1] : 1;
        long over = 1;
        bool named = false;
        for (int k = 1; k < args.Count; k++)
        {
            JgsValue given = args[k];
            if (IsTextScalar(given))
            {
                if (TextOf(given).Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    over = dims.Aggregate(1L, static (a, b) => a * b);
                    named = true;
                }

                continue;
            }

            if (given.Type is JgsType.Number or JgsType.Array && !named)
            {
                int length = given.Type == JgsType.Array ? given.ArrayLength : 1;
                for (int i = 0; i < length; i++)
                {
                    over *= Extent((int)(given.Type == JgsType.Array ? given.ElementAt(i) : given).AsNumber);
                }

                named = true;
            }
        }

        if (!named)
        {
            int first = Array.FindIndex(dims, static d => d != 1);
            over = first < 0 ? 1 : dims[first];
        }

        return over % 2 == 1;
    }

    private const string BadCellSubscripts = "Cells of first input must contain real, full, numeric vectors of equal length.";

    /// <summary>
    /// accumarray's cell of subscript vectors (open item 387, ADR 0415), as R2025b reads it: an empty
    /// cell is <c>badIndInput</c>; each cell must hold a real, full, numeric (not logical, not char)
    /// vector, all of one length, else <c>badCellIndInput</c>; the values must be one value or one a
    /// subscript (<c>badSizeValInputCellInd</c>); the subscripts positive whole numbers
    /// (<c>nonPosIntIndValues</c>); a size, with two or more cells, one element a cell
    /// (<c>badSzInputCellInd</c>). Hands back the arguments with the cell replaced by the matrix whose
    /// columns are its vectors (one cell is a column, which takes a size of the form [N 1]).
    /// </summary>
    private static IReadOnlyList<JgsValue> AccumCellSubscripts(IReadOnlyList<JgsValue> args, int line, int col)
    {
        JgsValue[] parts = args[0].AsCell;
        int[] cellDims = SizeDims(args[0]);
        if (parts.Length == 0 || cellDims.Count(static d => d != 1) > 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badIndInput", "First input must be a real, full, numeric matrix or a cell vector.");
        }

        var columns = new double[parts.Length][];
        for (int k = 0; k < parts.Length; k++)
        {
            JgsValue part = parts[k];
            bool numeric = part.Type is JgsType.Number or JgsType.Array && !part.IsCharMatrix && !part.IsStringArray
                && !IsLogicalValue(part) && !IsComplexDense(part) && !part.IsTime && !part.IsCategorical;
            int[] partDims = numeric ? SizeDims(part) : [];
            int length = part.Type == JgsType.Array ? part.ArrayLength : 1;
            bool vector = length == 0 || (partDims.Length == 2 && (partDims[0] == 1 || partDims[1] == 1));
            if (!numeric || !vector)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badCellIndInput", BadCellSubscripts);
            }

            columns[k] = part.Type == JgsType.Number ? [part.AsNumber] : FlattenColumnMajor("accumarray", part, line, col)[..length];
            if (columns[k].Length != columns[0].Length)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badCellIndInput", BadCellSubscripts);
            }
        }

        int count = columns[0].Length;
        JgsValue values = args[1];
        int valueCount = values.Type == JgsType.String ? values.AsString.Length
            : values.Type is JgsType.Array or JgsType.Sparse ? MemberElementCount(values) : 1;
        if (valueCount != 1 && valueCount != count)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badSizeValInputCellInd",
                "Second input must be a vector with the same number of elements as each cell in the first input, or a scalar.");
        }

        foreach (double[] column in columns)
        {
            if (Array.Exists(column, static v => v < 1 || v != Math.Floor(v)))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:accumarray:nonPosIntIndValues", "First input must contain positive integer subscripts.");
            }
        }

        if (parts.Length > 1 && args.Count >= 3 && !(args[2].Type == JgsType.Array && args[2].ArrayLength == 0)
            && (args[2].Type == JgsType.Array ? args[2].ArrayLength : 1) != parts.Length)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:accumarray:badSzInputCellInd",
                "Third input must be a full row vector with one element for each cell of the first input.");
        }

        var flat = new double[count * parts.Length];
        for (int k = 0; k < parts.Length; k++)
        {
            columns[k].CopyTo(flat, k * count);
        }

        var read = args.ToArray();
        read[0] = count == 1 && parts.Length == 1 ? JgsValue.Number(flat[0]) : JgsMatrix.FromColumnMajorDims(flat, [count, parts.Length]);
        return read;
    }

    /// <summary>
    /// int2str.m's text of a real int64 or uint64 matrix in MATLAB code (open item 387, ADR 0415), which
    /// num2str.m hands an integer array to: a scalar is its digits (<c>%ld</c>, <c>%lu</c>), a matrix
    /// each row at <c>floor(log10(max(abs(x(:))))) + 3</c> characters an element, the blank columns
    /// every row shares trimmed from both ends. The digits are the class's (its end where the double
    /// holding the value passes it). Null for anything else, which keeps its road.
    /// </summary>
    private static JgsValue? WideIntegerWholeText(JgsValue subject)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || subject.NumericClass is not (JgsNumericClass.Int64 or JgsNumericClass.UInt64)
            || subject.Type is not (JgsType.Number or JgsType.Array) || subject.IsCharMatrix || subject.IsStringArray
            || IsComplexDense(subject) || subject.IsNd || (subject.Type == JgsType.Array && subject.ArrayLength == 0))
        {
            return null;
        }

        bool unsigned = subject.NumericClass == JgsNumericClass.UInt64;
        if (subject.Type == JgsType.Number || subject.ArrayLength == 1)
        {
            double only = subject.Type == JgsType.Number ? subject.AsNumber : subject.ElementAt(0).AsNumber;
            return JgsValue.Str(WideIntegerDigits(only, unsigned));
        }

        int rows = subject.Rows, cols = subject.Cols;
        double widest = 0;
        for (int i = 0; i < subject.ArrayLength; i++)
        {
            widest = Math.Max(widest, Math.Abs(subject.ElementAt(i).AsNumber));
        }

        int width = widest == 0 ? 3 : (int)Math.Floor(Math.Log10(widest)) + 3;
        var text = new string[rows];
        for (int r = 0; r < rows; r++)
        {
            var row = new System.Text.StringBuilder(width * cols);
            for (int c = 0; c < cols; c++)
            {
                row.Append(WideIntegerDigits(subject.ElementAt((c * rows) + r).AsNumber, unsigned).PadLeft(width));
            }

            text[r] = row.ToString();
        }

        // strtrim of a char matrix: the blank columns every row shares, at either end.
        int lead = text.Min(static t => t.Length - t.TrimStart(' ').Length);
        int trail = text.Min(static t => t.Length - t.TrimEnd(' ').Length);
        for (int r = 0; r < rows; r++)
        {
            text[r] = text[r][lead..(text[r].Length - trail)];
        }

        return rows == 1 ? JgsValue.Str(text[0]) : JgsValue.CharMatrix(text);
    }

    /// <summary>
    /// <c>string(x)</c> of a real int64 or uint64 array in MATLAB code (open item 387, ADR 0415): each
    /// element its class's digits. Null for anything else.
    /// </summary>
    private static JgsValue? WideIntegerStrings(JgsValue input)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || input.NumericClass is not (JgsNumericClass.Int64 or JgsNumericClass.UInt64)
            || input.Type is not (JgsType.Number or JgsType.Array) || input.IsCharMatrix || input.IsStringArray || IsComplexDense(input))
        {
            return null;
        }

        bool unsigned = input.NumericClass == JgsNumericClass.UInt64;
        if (input.Type == JgsType.Number)
        {
            return JgsValue.StringScalar(WideIntegerDigits(input.AsNumber, unsigned));
        }

        var texts = new JgsValue[input.ArrayLength];
        for (int i = 0; i < texts.Length; i++)
        {
            texts[i] = JgsValue.Str(WideIntegerDigits(input.ElementAt(i).AsNumber, unsigned));
        }

        return ShapedLike(input, texts).MarkStringArray();
    }

    /// <summary>A numeric answer as the char array of the codes it holds, in its shape.</summary>
    private static JgsValue CharOfCodes(JgsValue answer, int line, int col)
    {
        if (answer.Type == JgsType.Number)
        {
            return JgsValue.Str(((char)(int)answer.AsNumber).ToString());
        }

        if (answer.Type != JgsType.Array || answer.IsCharMatrix || answer.IsStringArray)
        {
            return answer;
        }

        int[] dims = SizeDims(answer);
        double[] codes = FlattenColumnMajor("median", answer, line, col)[..answer.ArrayLength];
        return dims.Length == 2 && dims[0] == 1 && codes.Length > 0
            ? JgsValue.Str(new string(Array.ConvertAll(codes, static v => (char)(int)v)))
            : JgsMatrix.FromColumnMajorDims(codes, dims).MarkCharMatrix();
    }
}
