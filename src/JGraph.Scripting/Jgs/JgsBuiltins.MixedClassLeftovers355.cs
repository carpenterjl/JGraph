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

        // A char row or a string scalar is read as hh:mm:ss or dd:hh:mm:ss ('1:30' is refused).
        if ((value.Type == JgsType.String && !value.IsStringArray) || (value.IsStringArray && value.ArrayLength == 1))
        {
            string text = value.IsStringArray ? value.ElementAt(0).AsString : value.AsString;
            if (text.Split(':').Length is not (3 or 4) || !JgsTime.TryParseDuration(text, out double ms))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:duration:AutoConvertString",
                    $"Unable to convert the text '{text}' to a duration value because its format was not recognized.");
            }

            return new McOperand([ms], [1, 1], JgsNumericClass.Double, false, false);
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
