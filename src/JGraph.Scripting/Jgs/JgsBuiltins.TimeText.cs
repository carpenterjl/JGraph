namespace JGraph.Scripting.Jgs;

/// <summary>
/// Text beside a datetime or a duration under a sum or a comparison, read as R2025b reads it (open item
/// 373, ADR 0408; probe p11c1). A datetime's <c>plus</c>, <c>minus</c> and relational operators hand text
/// to <c>autoConvertStrings</c> (through <c>datetime.arithUtil</c> and <c>datetime.compareUtil</c>): the
/// text is a duration when <c>tryTextFormats</c> reads its first non-blank element, otherwise a datetime
/// in the datetime's display format or a format guessed from the text, in its time zone. A duration's
/// relational operators read text by <c>detectFormatFromData</c> (<see cref="McDurationText"/>); its sums
/// refuse text, a cell or a string array. A char matrix and a cell that is not a cellstr are no text to
/// a datetime: its own refusals name their class.
/// </summary>
internal static partial class JgsBuiltins
{
    private const string CompareTimeOfDayMessage =
        "Comparison between datetime and duration is not supported. To compare time of day, use the HOURS function, for example\n\n" +
        "    hours(datetime('now')) < 12\n\nor the TIMEOFDAY function, for example\n\n    timeofday(datetime('now')) < '12:30:00'";

    private static bool IsTimeComparison(TokenType op) => op is TokenType.EqualEqual or TokenType.BangEqual or TokenType.Less
        or TokenType.LessEqual or TokenType.Greater or TokenType.GreaterEqual;

    /// <summary>
    /// In MATLAB code, a datetime or duration beside text under <c>+</c>, <c>-</c> or a relational operator:
    /// the text replaced by the time it reads as, or R2025b's refusal. Two datetimes or two durations under a
    /// relational operator, text read or not, compare as their milliseconds, so an empty operand answers an
    /// empty logical and unequal sizes R2025b's <c>sizeDimensionsMustMatch</c> (fixture rows z2-z12). False
    /// (operands untouched) for every other pair.
    /// </summary>
    internal static bool TimeTextOperands(TokenType op, ref JgsValue left, ref JgsValue right, int line, int col)
    {
        bool changed = TimeTextOperandsRead(op, ref left, ref right, line, col);
        if (TimeSizeMismatch381(op, left, right, line, col) is { } mismatch)
        {
            throw mismatch;
        }

        if (IsTimeComparison(op) && left.IsTime && right.IsTime && left.IsDatetime == right.IsDatetime
            && !IsCalendarDuration(left) && !IsCalendarDuration(right))
        {
            left = Untagged(left);
            right = Untagged(right);
            return true;
        }

        return changed;
    }

    private static bool TimeTextOperandsRead(TokenType op, ref JgsValue left, ref JgsValue right, int line, int col)
    {
        bool sum = op is TokenType.Plus or TokenType.Minus;
        bool comparison = IsTimeComparison(op);
        if (!sum && !comparison)
        {
            return false;
        }

        if (left.IsDatetime != right.IsDatetime && !(left.IsDatetime ? right : left).IsTime)
        {
            bool timeOnLeft = left.IsDatetime;
            JgsValue moment = timeOnLeft ? left : right;
            JgsValue other = timeOnLeft ? right : left;
            if (!IsDatetimeText(other))
            {
                if (!other.IsCharMatrix && other.Type != JgsType.Cell)
                {
                    return false;
                }

                // A char matrix or a cell that is not a cellstr is no text to a datetime (probe p11c1 chm, cnum, cstr).
                string otherClass = ClassOf(other, JgsDialect.Matlab);
                throw op switch
                {
                    TokenType.Plus => new JgsRuntimeException(line, col, "MATLAB:datetime:AdditionNotDefined",
                        $"Cannot add a datetime array and a {otherClass} array."),
                    TokenType.Minus => new JgsRuntimeException(line, col, "MATLAB:datetime:SubtractionNotDefined", timeOnLeft
                        ? $"Cannot subtract a {otherClass} array from a datetime array."
                        : $"Cannot subtract a datetime array from a {otherClass} array."),
                    _ => new JgsRuntimeException(line, col, "MATLAB:datetime:InvalidComparison",
                        $"Comparison is not defined between {ClassOf(left, JgsDialect.Matlab)} and {ClassOf(right, JgsDialect.Matlab)} arrays."),
                };
            }

            JgsValue read;
            try
            {
                read = DatetimeTextOperand(other, moment, line, col);
            }
            catch (JgsRuntimeException e) when (op == TokenType.Plus && e.Identifier is "MATLAB:datetime:AutoConvertString" or "MATLAB:datetime:AutoConvertStrings")
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:AutoConvertStringAdd", "Unable to convert the text to duration for addition.");
            }

            if (comparison && read.IsDuration)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:CompareTimeOfDay", CompareTimeOfDayMessage);
            }

            if (op == TokenType.Plus && read.IsDatetime)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:DatetimeAdditionNotDefined", "Addition is not defined between datetime arrays.");
            }

            if (op == TokenType.Minus && !timeOnLeft && read.IsDuration)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:SubtractionNotDefined", "Cannot subtract a datetime array from a duration array.");
            }

            if (timeOnLeft)
            {
                right = read;
            }
            else
            {
                left = read;
            }

            return true;
        }

        if (left.IsDuration == right.IsDuration || left.IsDatetime || right.IsDatetime)
        {
            return false;
        }

        JgsValue span = left.IsDuration ? left : right;
        JgsValue partner = left.IsDuration ? right : left;
        bool textLike = partner.Type is JgsType.String or JgsType.Cell || partner.IsStringArray || partner.IsCharMatrix;
        if (!textLike || partner.IsTime || partner.IsCategorical)
        {
            return false;
        }

        if (sum)
        {
            // A duration's plus and minus read no text (datenumToMillis refuses it; probe p11c1).
            string l = ClassOf(left, JgsDialect.Matlab);
            string r = ClassOf(right, JgsDialect.Matlab);
            throw op == TokenType.Plus
                ? new JgsRuntimeException(line, col, "MATLAB:duration:AdditionNotDefined", $"Addition is not defined between {l} and {r} arrays.")
                : new JgsRuntimeException(line, col, "MATLAB:duration:SubtractionNotDefined", $"Subtraction is not defined between {l} and {r} arrays.");
        }

        McOperand text = McDurationText(partner, left, right, line, col)!;
        JgsValue built = Numbers(text.Values);
        built.ReshapeDims(text.Dims);
        built = built.MarkTime(span.TimeTag!);
        if (left.IsDuration)
        {
            right = built;
        }
        else
        {
            left = built;
        }

        return true;
    }

    /// <summary>Whether a value is text to a datetime (<c>matlab.internal.datatypes.isText</c>): a char row, a string array, a cellstr.</summary>
    private static bool IsDatetimeText(JgsValue value)
    {
        if (value.IsStringArray)
        {
            return true;
        }

        if (value.Type == JgsType.String && !value.IsCharMatrix)
        {
            int[] size = SizeDims(value);
            return size.Length == 2 && (size[0] == 1 || (size[0] == 0 && size[1] == 0));
        }

        return value.Type == JgsType.Cell && Array.TrueForAll(value.AsCell, static c =>
            c.Type == JgsType.String && !c.IsStringArray && !c.IsCharMatrix && SizeDims(c) is [1, _] or [0, 0]);
    }

    /// <summary>
    /// Text as R2025b's datetime <c>autoConvertStrings</c> reads it beside <paramref name="template"/>: a
    /// duration when its non-infinite elements read as one and the first element read is the first
    /// non-blank one, otherwise a datetime (the elements read as durations made NaT).
    /// </summary>
    private static JgsValue DatetimeTextOperand(JgsValue text, JgsValue template, int line, int col)
    {
        string[] s;
        bool[] missing;
        int[] dims;
        if (text.IsStringArray)
        {
            if (text.ArrayLength != 1)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:datetime:AutoConvertStringScalar",
                    "Multiple timestamps represented as text are not converted automatically. Convert using the datetime function, and optionally specify the 'Format' parameter.");
            }

            string only = text.ElementAt(0).AsString;
            missing = [only == MissingSentinel];
            s = [missing[0] ? string.Empty : only];
            dims = [1, 1];
        }
        else if (text.Type == JgsType.Cell)
        {
            s = Array.ConvertAll(text.AsCell, static c => c.AsString);
            missing = new bool[s.Length];
            dims = SizeDims(text);
        }
        else
        {
            s = [text.AsString];
            missing = [false];
            dims = [1, 1];
        }

        int n = s.Length;
        bool[] isInf = Array.ConvertAll(s, static t => t.ToLowerInvariant() is "inf" or "+inf" or "-inf");
        bool[] isNanLiteral = Array.ConvertAll(s, static t => t.ToLowerInvariant() is "nan" or "+nan" or "-nan");
        var isBlank = new bool[n];
        for (int i = 0; i < n; i++)
        {
            isBlank[i] = missing[i] || s[i].Length == 0;
        }

        bool anyReadable = false;
        for (int i = 0; i < n; i++)
        {
            anyReadable |= !isInf[i] && !isBlank[i];
        }

        if (anyReadable)
        {
            string[] finitePart = [.. s.Where((_, i) => !isInf[i])];
            if (TryDurationTexts(finitePart, out double[] partMs, out _))
            {
                var t = new double[n];
                for (int i = 0, k = 0; i < n; i++)
                {
                    t[i] = isInf[i] ? (s[i].StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity) : partMs[k++];
                }

                int firstConverted = 0, firstInf = 0, firstNonBlank = 0;
                for (int i = n - 1; i >= 0; i--)
                {
                    firstConverted = double.IsFinite(t[i]) || isNanLiteral[i] ? i + 1 : firstConverted;
                    firstInf = isInf[i] ? i + 1 : firstInf;
                    firstNonBlank = !isBlank[i] ? i + 1 : firstNonBlank;
                }

                if (firstConverted == firstNonBlank)
                {
                    // Built by t(~isinf) = duration(...) into nothing: a row, whatever the text's shape (probe p11c1 col).
                    JgsValue span = Numbers(t);
                    span.ReshapeDims([1, n]);
                    return span.MarkTime(JgsTime.DurationTag());
                }

                if (firstInf > firstConverted)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:datetime:CompareTimeOfDay", CompareTimeOfDayMessage);
                }

                for (int i = 0; i < n; i++)
                {
                    if (double.IsFinite(t[i]))
                    {
                        s[i] = "NaT";
                        isBlank[i] = false;
                    }
                }
            }
        }

        JgsTimeTag tag = template.TimeTag!;
        double[] values = DatetimeTexts(s, isBlank, isInf, tag.Format)
            ?? GuessedDatetimeTexts381(s, isBlank)
            ?? throw (n == 1
                ? new JgsRuntimeException(line, col, "MATLAB:datetime:AutoConvertString",
                    $"Unable to convert the text '{s[0]}' to a datetime value because its format was not recognized.")
                : new JgsRuntimeException(line, col, "MATLAB:datetime:AutoConvertStrings",
                    "Unable to convert text array to a datetime array because the format was not recognized."));
        if (tag.TimeZone is { Length: > 0 } zoneName && JgsTime.TryResolveZone(zoneName, out TimeZoneInfo zone))
        {
            for (int i = 0; i < values.Length; i++)
            {
                if (double.IsFinite(values[i]))
                {
                    values[i] = JgsTime.ToUtc(values[i], zone);
                }
            }
        }

        JgsValue moment = Numbers(values);
        moment.ReshapeDims(dims);
        return moment.MarkTime(tag);
    }

    /// <summary>Every element read in one format (or guessed with none), blanks and NaT as NaT, Inf as Inf; null when one does not read.</summary>
    private static double[]? DatetimeTexts(string[] s, bool[] isBlank, bool[] isInf, string? format)
    {
        var values = new double[s.Length];
        for (int i = 0; i < s.Length; i++)
        {
            if (isBlank[i])
            {
                values[i] = double.NaN;
            }
            else if (isInf[i])
            {
                values[i] = s[i].StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity;
            }
            else if (format is not null && JgsTimeGuess.Supports(format) && !string.Equals(s[i].Trim(), "NaT", StringComparison.OrdinalIgnoreCase))
            {
                // The display format read as ICU's strict parser reads it: 'MM/dd/yyyy' takes '1/2/2020' (open item 381, ADR 0418).
                if (!JgsTimeGuess.TryParse(s[i].Trim(), format, out values[i]))
                {
                    return null;
                }
            }
            else if (!JgsTime.TryParse(s[i], format, out values[i]))
            {
                return null;
            }
        }

        return values;
    }
}
