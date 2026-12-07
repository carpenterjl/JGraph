namespace JGraph.Scripting.Jgs;

/// <summary>
/// The mixed-class leftovers after ADR 0383 (open item 355, ADR 0390): <c>rem</c> and <c>mod</c> of a
/// duration, and <c>kron</c> of a categorical. Asked in MATLAB code only, from the wrappers
/// <c>WrapMixedClassVerbs</c> registers.
/// </summary>
/// <remarks>
/// Measured in R2025b 25.2 (lane 9E's probe_355 and probe_b2). The item's "rem and mod of a duration
/// are MATLAB:duration:InvalidNumericConversion" was the earlier probe's printing (it took
/// <c>double</c> of the duration answer): R2025b's duration has its own rem and mod.
/// <c>rem(hours(5), hours(2))</c> is <c>hours(1)</c>; a double or logical beside a duration counts days
/// (<c>rem(hours(5), 2)</c> is 5 hours, <c>rem(5, hours(2))</c> 0); text is read as a duration
/// (<c>'01:30:00'</c>; one that is not, <c>MATLAB:duration:AutoConvertString</c>); a complex double is
/// <c>MATLAB:datetime:ComplexNumeric</c>; any other class (an integer, a single, a cell, a struct, a
/// function handle, a table, a categorical after the duration) <c>MATLAB:duration:InvalidComparison</c>
/// naming both classes in order; a categorical before it <c>MATLAB:math:mustBeNumericCharOrLogical</c>;
/// a datetime keeps that refusal; a calendarDuration on either side is
/// <c>MATLAB:calendarDuration:UnsupportedMethod2Inputs</c>; a third argument
/// <c>MATLAB:TooManyInputs</c>. The sizes expand; the answer is a duration in the first duration's format.
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary><c>rem</c> or <c>mod</c> with a duration or calendarDuration operand, or null for the verb's own road.</summary>
    private static JgsValue? McDurationRemMod(bool modulo, IReadOnlyList<JgsValue> args, int line, int col)
    {
        string name = modulo ? "mod" : "rem";
        bool anyDuration = args.Any(static v => v.IsDuration);
        bool anyCalendar = args.Any(IsCalendarDuration);
        if (!anyDuration && !anyCalendar)
        {
            return null;
        }

        if (args.Count > 2 && anyDuration)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:TooManyInputs", "Too many input arguments.");
        }

        if (args.Count != 2)
        {
            return null;
        }

        JgsValue left = args[0];
        JgsValue right = args[1];
        if (anyCalendar)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:calendarDuration:UnsupportedMethod2Inputs",
                $"\"{name}\" is not supported between inputs of type \"{ClassOf(left, JgsDialect.Matlab)}\" and \"{ClassOf(right, JgsDialect.Matlab)}\".");
        }

        if (left.IsDatetime || right.IsDatetime)
        {
            return null; // mustBeNumericCharOrLogical, the verb wrapper's refusal
        }

        if (left.IsCategorical && !left.IsDuration)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical",
                "Invalid data type. Argument must be numeric, char, or logical.");
        }

        McOperand a = McDurationOperand(left, left, right, line, col);
        McOperand b = McDurationOperand(right, left, right, line, col);
        int[] size = McBroadcastDims(a.Dims, b.Dims) ?? throw McSizesDiffer(line, col);
        double[] values = McPairwise(a, b, size, modulo ? MatlabMod : MatlabRem);
        JgsValue built = Numbers(values);
        built.ReshapeDims(size);
        JgsTimeTag tag = (left.IsDuration ? left : right).TimeTag!;
        return built.MarkTime(tag);
    }

    /// <summary>One operand of a duration rem/mod as milliseconds, or R2025b's refusal of it.</summary>
    private static McOperand McDurationOperand(JgsValue value, JgsValue left, JgsValue right, int line, int col)
    {
        if (value.IsDuration)
        {
            return new McOperand(TimeMs(value), SizeDims(value), JgsNumericClass.Double, false, false);
        }

        // Text is read as hh:mm:ss or dd:hh:mm:ss, element by element (open item 364, ADR 0401).
        if (McDurationText(value, left, right, line, col) is { } text)
        {
            return text;
        }

        if (value.Type == JgsType.Sparse && value.IsComplexSparse)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:datetime:ComplexNumeric", "Numeric inputs to date and time arithmetic must be real.");
        }

        JgsValue plain = value.Type == JgsType.Sparse ? DenseValue(value) : value;
        bool doubleLike = plain.NumericClass == JgsNumericClass.Double
            && plain.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array
            && !plain.IsCategorical && !plain.IsTime;
        if (doubleLike && McAnyComplex(plain))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:datetime:ComplexNumeric", "Numeric inputs to date and time arithmetic must be real.");
        }

        if (doubleLike && McOperandOf(plain) is { } numbers)
        {
            return new McOperand(Array.ConvertAll(numbers.Values, static d => d * JgsTime.MsPerDay), numbers.Dims, JgsNumericClass.Double, false, false);
        }

        throw new JgsRuntimeException(line, col, "MATLAB:duration:InvalidComparison",
            $"Comparison is not defined between {ClassOf(left, JgsDialect.Matlab)} and {ClassOf(right, JgsDialect.Matlab)} arrays.");
    }

    /// <summary>
    /// Text beside a duration under rem or mod as R2025b's duration reads it (<c>compareUtil</c>,
    /// <c>detectFormatFromData</c>, <c>tryTextFormats</c>; open item 364, ADR 0401), or null for a
    /// value that is not text. A char row (the 0-by-0 char too), a string array of any size or a cell
    /// of char rows is a cellstr; a char matrix, any other char empty, or a cell holding anything else
    /// is <c>MATLAB:duration:InvalidComparison</c>. The formats are tried in turn, hh:mm:ss first unless
    /// the first element with a colon has three (dd:hh:mm:ss first then), and the first under which
    /// any element is finite answers, an element it does not read being NaN; elements that are all
    /// NaN, Inf or empty text answer as such; otherwise the first other element is
    /// <c>MATLAB:duration:AutoConvertString</c>.
    /// </summary>
    private static McOperand? McDurationText(JgsValue value, JgsValue left, JgsValue right, int line, int col)
    {
        string[] texts;
        int[] dims;
        if (value.IsStringArray)
        {
            dims = SizeDims(value);
            texts = new string[value.ArrayLength];
            for (int i = 0; i < texts.Length; i++)
            {
                string element = value.ElementAt(i).AsString;
                texts[i] = element == MissingSentinel ? "NaN" : element; // a missing string reads as NaN
            }
        }
        else if (value.Type == JgsType.String || value.IsCharMatrix)
        {
            int[] size = SizeDims(value);
            bool row = !value.IsCharMatrix && size.Length == 2 && (size[0] == 1 || (size[0] == 0 && size[1] == 0));
            if (!row)
            {
                throw McDurationNotComparable(left, right, line, col);
            }

            texts = [value.AsString];
            dims = [1, 1];
        }
        else if (value.Type == JgsType.Cell)
        {
            JgsValue[] cells = value.AsCell;
            if (Array.Exists(cells, static c => c.Type != JgsType.String || c.IsStringArray))
            {
                throw McDurationNotComparable(left, right, line, col);
            }

            texts = Array.ConvertAll(cells, static c => c.AsString);
            dims = SizeDims(value);
        }
        else
        {
            return null;
        }

        if (TryDurationTexts(texts, out double[] ms, out string? bad))
        {
            return new McOperand(ms, dims, JgsNumericClass.Double, false, false);
        }

        throw new JgsRuntimeException(line, col, "MATLAB:duration:AutoConvertString",
            $"Unable to convert the text '{bad}' to a duration value because its format was not recognized.");
    }

    /// <summary>
    /// R2025b's <c>tryTextFormats</c> over <c>getDetectionFormats</c>: hh:mm:ss first unless the first
    /// element with a colon has three (dd:hh:mm:ss first then); the first format under which any element is
    /// finite answers, an element it does not read being NaN; elements that are all NaN, Inf or empty text
    /// answer as such. False, with the first other element, when nothing reads (shared by open items 364
    /// and 373; ADR 0401, ADR 0408).
    /// </summary>
    private static bool TryDurationTexts(string[] texts, out double[] ms, out string? bad)
    {
        int firstColons = 0;
        foreach (string t in texts)
        {
            if (t.Contains(':'))
            {
                firstColons = t.Count(static ch => ch == ':');
                break;
            }
        }

        int[] parts = firstColons == 3 ? [4, 3] : [3, 4];
        bool[] literal = Array.ConvertAll(texts, static t => McLiteralNonFinite(t, out _));
        foreach (int count in parts)
        {
            ms = new double[texts.Length];
            bool anyFinite = false;
            for (int i = 0; i < texts.Length; i++)
            {
                ms[i] = McLiteralNonFinite(texts[i], out double special) ? special
                    : texts[i].Trim().TrimStart('-').Split(':').Length == count && JgsTime.TryParseDuration(texts[i], out double read) ? read
                    : double.NaN;
                anyFinite |= double.IsFinite(ms[i]);
            }

            if (anyFinite || Array.TrueForAll(literal, static l => l))
            {
                bad = null;
                return true;
            }
        }

        ms = [];
        int at = Array.FindIndex(literal, static l => !l);
        bad = at >= 0 ? texts[at] : null;
        return false;
    }

    /// <summary>Whether text is a literal NaN, Inf (signed) or empty, and the value it reads as.</summary>
    private static bool McLiteralNonFinite(string text, out double value)
    {
        string t = text.Trim();
        value = double.NaN;
        if (t.Length == 0 || t.Equals("NaN", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string unsigned = t.TrimStart('+', '-');
        if (unsigned.Equals("Inf", StringComparison.OrdinalIgnoreCase) && t.Length - unsigned.Length <= 1)
        {
            value = t.StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity;
            return true;
        }

        return false;
    }

    private static JgsRuntimeException McDurationNotComparable(JgsValue left, JgsValue right, int line, int col) =>
        new(line, col, "MATLAB:duration:InvalidComparison",
            $"Comparison is not defined between {ClassOf(left, JgsDialect.Matlab)} and {ClassOf(right, JgsDialect.Matlab)} arrays.");

    /// <summary>
    /// <c>kron(A, B)</c> with a categorical, as R2025b's kron.m forms it: the operands reshaped to
    /// 1-by-ma-by-1-by-na and mb-by-1-by-nb-by-1, multiplied by categorical/times
    /// (<see cref="JgsCategorical.Times"/>), and the product reshaped to (ma·mb)-by-(na·nb) (open item
    /// 355, ADR 0390). A char row of more than one character is not a row once reshaped, so it is
    /// R2025b's <c>TypeMismatch</c>.
    /// </summary>
    private static JgsValue McCategoricalKron(JgsValue left, JgsValue right, int line, int col)
    {
        int[] da = SizeDims(left);
        int[] db = SizeDims(right);
        JgsValue a = McReshapedForKron(left, [1, da[0], 1, da[1]], line, col);
        JgsValue b = McReshapedForKron(right, [db[0], 1, db[1], 1], line, col);
        JgsValue product = JgsCategorical.Times(a, b, line, col);
        JgsCategoricalTag tag = product.CategoricalTag!;
        double[] codes = JgsCategorical.CodesOf(product);
        JgsValue shaped = JgsCategorical.FromCodes(codes, da[0] * db[0], da[1] * db[1], tag);
        return shaped;
    }

    /// <summary>One kron operand in the four-dimensional shape kron.m reshapes it to, as a fresh value.</summary>
    private static JgsValue McReshapedForKron(JgsValue value, int[] dims, int line, int col)
    {
        if (value.IsCategorical)
        {
            JgsValue copy = JgsCategorical.FromCodes(JgsCategorical.CodesOf(value), 1, value.Type == JgsType.Array ? value.ArrayLength : 1, value.CategoricalTag!);
            copy.ReshapeDims(dims);
            return copy;
        }

        if (value.Type == JgsType.Cell)
        {
            JgsValue cell = JgsValue.Cell(Array.ConvertAll(value.AsCell, JgsValue.Share));
            cell.ReshapeDims(dims);
            return cell;
        }

        if ((value.Type == JgsType.String && !value.IsStringArray && value.AsString.Length != 1) || value.IsCharMatrix)
        {
            throw JgsCategorical.TimesMismatch(line, col);
        }

        return value;
    }
}
