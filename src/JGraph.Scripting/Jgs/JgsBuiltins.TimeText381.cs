namespace JGraph.Scripting.Jgs;

/// <summary>
/// The rows ADR 0408 measured and left out of oi374 (open item 381, ADR 0418; probes p12d1 to p12d5): text beside a
/// datetime or duration in <c>isequal</c>, <c>isequaln</c>, <c>max</c> and <c>min</c>, read as the comparison reads it
/// (<c>datetime.isequalUtil</c>, <c>datetime.compareUtil</c>, <c>duration.compareUtil</c>); R2025b's datetime guesses for
/// text with no format (<see cref="JgsTimeGuess"/>); <c>MATLAB:dimagree</c> for a datetime size mismatch; the bit verbs,
/// <c>max(x, [], t)</c> and <c>mean(dt, t)</c> beside a table; and the argument checks of <c>realsqrt</c>,
/// <c>reallog</c> and <c>nextpow2</c>.
/// </summary>
internal static partial class JgsBuiltins
{
    private const string InvalidVecDimMessage381 =
        "Dimension argument must be a positive integer scalar, a vector of unique positive integers, or 'all'.";

    private const string BitOperandsMessage381 = "Operands to BIT Ops must be numeric.";

    /// <summary>What a hook decides: an answer, or the arguments the verb under it is asked with instead.</summary>
    private sealed record TimeTextHook381(JgsValue? Answer, IReadOnlyList<JgsValue>? Arguments);

    /// <summary>
    /// Wraps the verbs this item measured, MATLAB code only (registered last in <c>RegisterEvalBuiltins</c>, after
    /// <c>RegisterTableMath</c>, so asked before every earlier wrapper of the same names). Each hook either answers, rewrites the arguments for the verb
    /// under it, refuses, or passes the call through unchanged.
    /// </summary>
    private static void WrapTimeTextVerbs381(JgsEnvironment env)
    {
        void Wrap(string name, Func<IReadOnlyList<JgsValue>, int, int, TimeTextHook381?> hook)
        {
            if (!env.Builtins.TryGet(name, out JgsValue existing) || existing.Type != JgsType.Function
                || existing.AsCallable is not BuiltinFunction inner)
            {
                return;
            }

            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, (args, line, col) =>
                (JgsRunningDialect.ThreadIsMatlab ? hook(args, line, col) : null) switch
                {
                    { Answer: { } answer } => answer,
                    { Arguments: { } rewritten } => inner.Call(rewritten, line, col),
                    _ => inner.Call(args, line, col),
                })
            {
                // The hooks see a string scalar as one (realsqrt("a") is mustBeReal); the verb under them still gets its char.
                KeepsStringArguments = true,
                BindsAnsAsStatement = inner.BindsAnsAsStatement,
                AutoCallsBare = inner.AutoCallsBare,
                KnowsWhenDiscarded = inner.KnowsWhenDiscarded,
                TakesOutputCount = inner.TakesOutputCount,
                MultiOutput = inner.MultiOutput is null ? null : (args, wanted, line, col) =>
                    (JgsRunningDialect.ThreadIsMatlab ? hook(args, line, col) : null) switch
                    {
                        { Answer: { } answer } => [answer],
                        { Arguments: { } rewritten } => inner.CallMultiple(rewritten, wanted, line, col),
                        _ => inner.CallMultiple(args, wanted, line, col),
                    },
            }));
        }

        Wrap("isequal", static (args, line, col) => IsequalTimeText381(args, line, col));
        Wrap("isequaln", static (args, line, col) => IsequalTimeText381(args, line, col));
        Wrap("max", (args, line, col) => MinMaxTimeText381(env, args, line, col));
        Wrap("min", (args, line, col) => MinMaxTimeText381(env, args, line, col));
        foreach (string name in new[] { "mean", "median", "mode" })
        {
            string fn = name;
            Wrap(fn, (args, line, col) => DatetimeReductionOption381(fn, args, line, col));
        }

        Wrap("bitand", static (args, line, col) => BitOperands381("MATLAB:Bitand:operandsNotNumeric", args, line, col));
        Wrap("bitor", static (args, line, col) => BitOperands381("MATLAB:Bitor:operandsNotNumeric", args, line, col));
        Wrap("bitxor", static (args, line, col) => BitOperands381("MATLAB:bitxor:operandsNotNumeric", args, line, col));
        Wrap("bitcmp", static (args, line, col) => args.Count > 0 && args[0].Type == JgsType.Table
            ? throw new JgsRuntimeException(line, col, "MATLAB:bitcmp:firstArgNotInt", "Invalid data type. First argument must be integer or double.")
            : null);
        Wrap("realsqrt", static (args, line, col) => RealVerbOperand381(args, line, col));
        Wrap("reallog", static (args, line, col) => RealVerbOperand381(args, line, col));
        Wrap("nextpow2", (args, line, col) => NextPow2Operand381(env, args, line, col));
    }

    // --- the warning a hook gives -----------------------------------------------------------------

    /// <summary>A builtin's warning from code that has no host in hand: the running session's.</summary>
    private static void Warn381(string identifier, string text)
    {
        if ((JgsLifetime.Current?.Interpreter.Host ?? JgsCallbackDispatcher.Current?.Interpreter?.Host) is { } host)
        {
            Warn(host, identifier, text);
        }
    }

    // --- text beside a time ---------------------------------------------------------------------

    /// <summary>Whether a value is text or a cell, which a time's comparison reads or refuses.</summary>
    private static bool IsTextOrCell381(JgsValue value) =>
        !value.IsTime && !value.IsCategorical && (value.Type is JgsType.String or JgsType.Cell || value.IsStringArray || value.IsCharMatrix);

    /// <summary>
    /// <c>isequal</c> and <c>isequaln</c> with a datetime or a duration among text (probe p12d1 iq_*): each text is
    /// read beside the first time as <c>isequalUtil</c> reads it. Beside a datetime, text read as a duration, a char
    /// matrix or a cell that is not a cellstr is false (<c>InvalidComparison</c>), and text read as nothing is false
    /// with R2025b's <c>AutoConvertStrings</c> warning; beside a duration, text read as nothing is the refusal.
    /// </summary>
    private static TimeTextHook381? IsequalTimeText381(IReadOnlyList<JgsValue> args, int line, int col)
    {
        bool anyDatetime = args.Any(static a => a.IsDatetime);
        bool anyDuration = args.Any(static a => a.IsDuration);
        if (anyDatetime == anyDuration || args.Any(IsCalendarDuration) || !args.Any(IsTextOrCell381))
        {
            return null;
        }

        JgsValue prototype = args.First(a => anyDatetime ? a.IsDatetime : a.IsDuration);
        var rewritten = args.ToArray();
        for (int i = 0; i < rewritten.Length; i++)
        {
            if (!IsTextOrCell381(rewritten[i]))
            {
                continue;
            }

            if (!anyDatetime && !(rewritten[i].IsStringArray || (rewritten[i].Type == JgsType.String && !rewritten[i].IsCharMatrix) || IsCellstr381(rewritten[i])))
            {
                return null; // a duration beside a char matrix or a mixed cell keeps this build's answer
            }

            JgsValue left = prototype;
            JgsValue right = rewritten[i];
            try
            {
                TimeTextOperandsRead(TokenType.EqualEqual, ref left, ref right, line, col);
            }
            catch (JgsRuntimeException e) when (anyDatetime && e.Identifier is "MATLAB:datetime:CompareTimeOfDay" or "MATLAB:datetime:InvalidComparison")
            {
                return new(JgsValue.Bool(false), null);
            }
            catch (JgsRuntimeException e) when (anyDatetime && e.Identifier is "MATLAB:datetime:AutoConvertString" or "MATLAB:datetime:AutoConvertStrings")
            {
                Warn381("MATLAB:datetime:AutoConvertStrings", "Unable to convert text array to a datetime array because the format was not recognized.");
                return new(JgsValue.Bool(false), null);
            }

            rewritten[i] = right;
        }

        return new(null, rewritten);
    }

    private static bool IsCellstr381(JgsValue value) =>
        value.Type == JgsType.Cell && Array.TrueForAll(value.AsCell, static c => c.Type == JgsType.String && !c.IsStringArray && !c.IsCharMatrix);

    /// <summary>
    /// <c>max</c> and <c>min</c> of a datetime or a duration (probes p12d1 mx_*, p12d5 dm_mx_*): beside text, the text
    /// is read as the comparison reads it (<c>compareUtil</c>); two times whose sizes do not expand are
    /// <c>sizeDimensionsMustMatch</c>; a datetime pair takes no dimension. The one-array form refuses a table option
    /// (datetime) and an option text it does not know (duration) in their classes' words.
    /// </summary>
    private static TimeTextHook381? MinMaxTimeText381(JgsEnvironment env, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2)
        {
            return null;
        }

        JgsValue a = args[0];
        JgsValue b = args[1];
        bool unary = args.Count > 2 && IsPlainEmptyNumeric381(b);
        if (unary)
        {
            JgsValue option = args[2];
            if (a.IsDatetime && option.Type == JgsType.Table)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:UnknownNaNFlagAllLinearFlag",
                    "Argument must be 'all', 'linear' option, or missing value condition specified as 'omitmissing' or 'includemissing'.");
            }

            if (a.IsDuration && TextScalar381(option) is { } word && !IsMinMaxFlag381(word))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:duration:MinMaxUnknownOption",
                    "Argument must be 'all', 'linear', or missing value condition specified as 'omitmissing' or 'includemissing'.");
            }

            return null;
        }

        bool aTime = a.IsDatetime || a.IsDuration;
        bool bTime = b.IsDatetime || b.IsDuration;
        if (!aTime && !bTime)
        {
            return null;
        }

        JgsValue left = a;
        JgsValue right = b;
        bool changed = aTime != bTime && IsTextOrCell381(aTime ? b : a)
            && TimeTextOperandsRead(TokenType.Less, ref left, ref right, line, col);
        if (left.IsTime && right.IsTime && left.IsDatetime == right.IsDatetime && !IsCalendarDuration(left) && !IsCalendarDuration(right))
        {
            if (!SizesExpand381(left, right))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:sizeDimensionsMustMatch", "Arrays have incompatible sizes for this operation.");
            }

            if (left.IsDatetime && args.Count > 2 && IsDimensionArgument381(args[2]))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:TwoInWithDimCaseNotSupported",
                    "Dimension argument is not supported when two input arrays are provided.");
            }

            // Two times of different sizes expand to one another, as R2025b's methods do (max(d, {'a', 'b'})).
            if (!SizeDims(left).SequenceEqual(SizeDims(right)))
            {
                left = ExpandedTo381(env, left, right, line, col);
                right = ExpandedTo381(env, right, left, line, col);
                changed = true;
            }
        }

        return changed ? new(null, [left, right, .. args.Skip(2)]) : null;
    }

    /// <summary><paramref name="value"/> repeated along each dimension where it is 1 and <paramref name="other"/> is not.</summary>
    private static JgsValue ExpandedTo381(JgsEnvironment env, JgsValue value, JgsValue other, int line, int col)
    {
        int[] a = SizeDims(value);
        int[] b = SizeDims(other);
        int n = System.Math.Max(a.Length, b.Length);
        var factors = new double[n];
        bool any = false;
        for (int k = 0; k < n; k++)
        {
            int x = k < a.Length ? a[k] : 1;
            int y = k < b.Length ? b[k] : 1;
            factors[k] = x == 1 && y != 1 ? y : 1;
            any |= factors[k] != 1;
        }

        if (!any || !env.Builtins.TryGet("repmat", out JgsValue repmat) || repmat.Type != JgsType.Function)
        {
            return value;
        }

        return repmat.AsCallable.Call([value, Row(factors)], line, col);
    }

    /// <summary>Whether a value is a numeric or logical <c>[]</c> (<c>isnumeric(b) &amp;&amp; isequal(b, [])</c>).</summary>
    private static bool IsPlainEmptyNumeric381(JgsValue value) =>
        value.Type == JgsType.Array && !value.IsStringArray && !value.IsCharMatrix && !value.IsTime && !value.IsCategorical
        && value.ArrayLength == 0 && SizeDims(value) is [0, 0];

    /// <summary>The text of a char row or a string scalar, or null.</summary>
    private static string? TextScalar381(JgsValue value) =>
        value.IsStringArray ? (value.ArrayLength == 1 ? value.ElementAt(0).AsString : null)
        : value.Type == JgsType.String && !value.IsCharMatrix ? value.AsString
        : null;

    /// <summary>Whether a word starts one of the options a duration's max and min take (case ignored).</summary>
    private static bool IsMinMaxFlag381(string word) =>
        word.Length > 0 && new[] { "all", "linear", "omitnan", "includenan", "omitmissing", "includemissing" }
            .Any(flag => flag.StartsWith(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a value is a dimension argument: positive whole numbers, or <c>'all'</c>.</summary>
    private static bool IsDimensionArgument381(JgsValue value)
    {
        if (TextScalar381(value) is { } word)
        {
            return word.Equals("all", StringComparison.OrdinalIgnoreCase);
        }

        if (value.Type is not (JgsType.Number or JgsType.Array) || value.IsTime || value.IsCategorical || value.IsCharMatrix
            || IsLogicalValue(value) || (value.Type == JgsType.Array && value.ArrayLength == 0))
        {
            return false;
        }

        foreach (JgsValue element in value.Type == JgsType.Array ? value.BoxedElements() : [value])
        {
            double d = element.AsNumber;
            if (!(d >= 1 && d == System.Math.Floor(d) && double.IsFinite(d)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether two arrays' sizes expand to one another: every dimension equal, or one of them 1.</summary>
    private static bool SizesExpand381(JgsValue left, JgsValue right)
    {
        int[] a = SizeDims(left);
        int[] b = SizeDims(right);
        for (int k = 0; k < System.Math.Max(a.Length, b.Length); k++)
        {
            int x = k < a.Length ? a[k] : 1;
            int y = k < b.Length ? b[k] : 1;
            if (x != y && x != 1 && y != 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A sum or comparison of two times whose sizes do not expand (probes p12d1 dm_*, p12d5 dm_*): a datetime among
    /// them is <c>MATLAB:dimagree</c>, two durations <c>sizeDimensionsMustMatch</c>. Null when the sizes expand.
    /// </summary>
    internal static JgsRuntimeException? TimeSizeMismatch381(TokenType op, JgsValue left, JgsValue right, int line, int col)
    {
        if (!(op is TokenType.Plus or TokenType.Minus || IsTimeComparison(op))
            || !(left.IsDatetime || left.IsDuration) || !(right.IsDatetime || right.IsDuration) || SizesExpand381(left, right))
        {
            return null;
        }

        return left.IsDatetime || right.IsDatetime
            ? new JgsRuntimeException(line, col, "MATLAB:dimagree", "Matrix dimensions must agree.")
            : new JgsRuntimeException(line, col, "MATLAB:sizeDimensionsMustMatch", "Arrays have incompatible sizes for this operation.");
    }

    /// <summary>
    /// Texts read as R2025b's <c>datetime(s)</c> guesses them (<see cref="JgsTimeGuess"/>), with its
    /// <c>AmbiguousDateString</c> warning; null when the first readable text matches no format.
    /// </summary>
    private static double[]? GuessedDatetimeTexts381(string[] s, bool[] isBlank)
    {
        string[] trimmed = Array.ConvertAll(s, static t => t.Trim());
        if (!JgsTimeGuess.TryGuess(trimmed, isBlank, out double[] ms, out (string First, string Second)? ambiguous))
        {
            return null;
        }

        if (ambiguous is { } pair)
        {
            Warn381("MATLAB:datetime:AmbiguousDateString",
                $"Successfully converted the text to datetime using the format '{pair.First}', but the format is ambiguous and could also be '{pair.Second}'. To create datetimes from text with a specific format call:\n\n  datetime(textinput,'InputFormat',infmt)\n");
        }

        return ms;
    }

    // --- a table beside a time --------------------------------------------------------------------

    /// <summary>
    /// <c>mean</c>, <c>median</c> and <c>mode</c> of a datetime with a second argument that is no dimension (probes
    /// p12d1 tb_mean_d_t, p12d5 tb_mean_d_*): the datetime's method answers first, so a table, a cell, a struct, a
    /// duration or a number that is not a positive whole number is its <c>InvalidVecDim</c>, and a table after
    /// <c>'all'</c> is its <c>UnknownMeanOption</c>. Measured for mean; median and mode with a table.
    /// </summary>
    private static TimeTextHook381? DatetimeReductionOption381(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 2 || !args[0].IsDatetime)
        {
            return null;
        }

        JgsValue option = args[1];
        bool refused = args.Count == 2 && (option.Type == JgsType.Table
            || (name == "mean" && (option.Type is JgsType.Cell or JgsType.Struct || option.IsDuration
                || (option.Type is JgsType.Number or JgsType.Array && !option.IsTime && !option.IsCategorical && !option.IsStringArray
                    && !option.IsCharMatrix && !IsLogicalValue(option) && !(option.Type == JgsType.Array && option.ArrayLength == 0)
                    && !IsDimensionArgument381(option)))));
        if (refused)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:datetime:InvalidVecDim", InvalidVecDimMessage381);
        }

        // An option text mean does not know (p12d5 tb_mean_d_str, tb_mean_d_ch).
        if (name == "mean" && args.Count == 2 && TextScalar381(option) is { } flag
            && !(flag.Length > 0 && new[] { "all", "omitnan", "includenan", "omitmissing", "includemissing", "native", "default", "double" }
                .Any(known => known.StartsWith(flag, StringComparison.OrdinalIgnoreCase))))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:datetime:UnknownMeanOptionAllFlag",
                "Argument must be 'all', missing value condition specified as 'omitmissing', 'includemissing', or 'native', or 'default'.");
        }

        if (name == "mean" && args.Count == 3 && TextScalar381(option) is { } word && word.Equals("all", StringComparison.OrdinalIgnoreCase)
            && args[2].Type == JgsType.Table)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:datetime:UnknownMeanOption",
                "Argument must be missing value condition specified as 'omitmissing', 'includemissing', or 'native', or 'default'.");
        }

        return null;
    }

    /// <summary>
    /// <c>bitand</c>, <c>bitor</c> and <c>bitxor</c> with a table, a time or a categorical among the operands (probes
    /// p12d1 tb_bit*, p12d5 tb_bit_*): none defines the verb, so the builtin refuses them as not numeric.
    /// </summary>
    private static TimeTextHook381? BitOperands381(string identifier, IReadOnlyList<JgsValue> args, int line, int col)
    {
        int operands = System.Math.Min(args.Count, 2);
        for (int i = 0; i < operands; i++)
        {
            JgsValue v = args[i];
            if (v.Type == JgsType.Table || v.IsTime || v.IsCategorical || IsCalendarDuration(v))
            {
                throw new JgsRuntimeException(line, col, identifier, BitOperandsMessage381);
            }
        }

        return null;
    }

    // --- realsqrt, reallog, nextpow2 --------------------------------------------------------------------

    /// <summary>Whether R2025b's <c>isreal</c> refuses a value: a string array, cell, struct, datetime or categorical.</summary>
    private static bool IsNeverReal381(JgsValue value) =>
        value.IsStringArray || value.Type == JgsType.Cell || (value.Type == JgsType.Struct && !IsCalendarDuration(value))
        || value.IsDatetime || value.IsCategorical;

    /// <summary>
    /// <c>realsqrt</c> and <c>reallog</c> of a non-number (probe p12d1 rl_rs_*, rl_rl_*): their arguments block is
    /// <c>mustBeReal</c> then <c>mustBeFloat</c>, so a string, cell, struct, datetime or categorical is
    /// <c>mustBeReal</c> and a duration or calendar duration <c>mustBeFloat</c>. A table goes to its variables.
    /// </summary>
    private static TimeTextHook381? RealVerbOperand381(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count != 1 || args[0].Type == JgsType.Table)
        {
            return null;
        }

        JgsValue x = args[0];
        if (IsNeverReal381(x))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:validators:mustBeReal", "Invalid argument at position 1. Value must be real.");
        }

        if (x.IsDuration || IsCalendarDuration(x))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeFloat", "Invalid data type. Argument must be double or single.");
        }

        return null;
    }

    /// <summary>
    /// <c>nextpow2</c> of a non-number (probe p12d1 rl_np_*): a string, cell, struct, datetime, categorical or calendar
    /// duration is <c>mustBeNumericCharOrLogical</c>, a duration <c>mustBeFloat</c>; a char or logical is read as its
    /// codes and a complex number by its magnitude, answering a double.
    /// </summary>
    private static TimeTextHook381? NextPow2Operand381(JgsEnvironment env, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count != 1 || args[0].Type == JgsType.Table)
        {
            return null;
        }

        JgsValue x = args[0];
        if (IsNeverReal381(x) || IsCalendarDuration(x))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical", "Invalid data type. Argument must be numeric, char, or logical.");
        }

        if (x.IsDuration)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeFloat", "Invalid data type. Argument must be double or single.");
        }

        string? reader = x.Type == JgsType.String || x.IsCharMatrix || IsLogicalValue(x) ? "double"
            : McAnyComplex(x) ? "abs"
            : null;
        if (reader is null || !env.Builtins.TryGet(reader, out JgsValue fn) || fn.Type != JgsType.Function)
        {
            return null;
        }

        return new(null, [fn.AsCallable.Call([x], line, col)]);
    }
}
