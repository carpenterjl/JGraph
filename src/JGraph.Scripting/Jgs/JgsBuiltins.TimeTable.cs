namespace JGraph.Scripting.Jgs;

/// <summary>
/// A datetime, duration, calendarDuration or categorical on the left of a table or timetable is the
/// dispatching class (ADR 0401's <see cref="TableMathYields"/>), so its own method refuses the table in
/// its own words (open item 374, ADR 0408; probe p11c2): <c>seconds(1) + t</c> is
/// <c>MATLAB:duration:AdditionNotDefined</c>, <c>datetime + t</c> <c>MATLAB:datetime:AdditionNotDefined</c>,
/// <c>max(seconds(1), t)</c> the duration's <c>InvalidComparison</c>, <c>atan2(seconds(1), t)</c> the
/// builtin's <c>mustBeFloat</c>. Every refusal was measured over a table, a timetable, a table of durations
/// and a table of datetimes on the right, a scalar or a column on the left; each named the right side's
/// class and nothing else of it.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>The function name of an operator, for <see cref="TimeLeftOfTableRefusal"/>; null for one it has no row for.</summary>
    internal static string? TimeTableOperatorName(TokenType op) => op switch
    {
        TokenType.Plus => "plus",
        TokenType.Minus => "minus",
        TokenType.DotStar => "times",
        TokenType.Star => "mtimes",
        TokenType.DotSlash => "rdivide",
        TokenType.Slash => "mrdivide",
        TokenType.DotBackslash => "ldivide",
        TokenType.Backslash => "mldivide",
        TokenType.DotCaret => "power",
        TokenType.Caret => "mpower",
        TokenType.EqualEqual => "eq",
        TokenType.BangEqual => "ne",
        TokenType.Less => "lt",
        TokenType.LessEqual => "le",
        TokenType.Greater => "gt",
        TokenType.GreaterEqual => "ge",
        TokenType.Amp => "and",
        TokenType.Pipe => "or",
        _ => null,
    };

    /// <summary>
    /// R2025b's refusal of <paramref name="fn"/> with a time or categorical <paramref name="left"/> and a
    /// table or timetable <paramref name="right"/>, or null where this has no measured row (the call then
    /// goes on as before).
    /// </summary>
    internal static JgsRuntimeException? TimeLeftOfTableRefusal(string fn, JgsValue left, JgsValue right, int line, int col)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || !IsTabularValue(right) || IsTabularValue(left))
        {
            return null;
        }

        bool calendar = IsCalendarDuration(left);
        bool duration = !calendar && left.IsDuration;
        bool datetime = !calendar && left.IsDatetime;
        if (!calendar && !duration && !datetime)
        {
            return left.IsCategorical ? CategoricalLeftOfTable(fn, right, line, col) : null;
        }

        string l = calendar ? "calendarDuration" : duration ? "duration" : "datetime";
        string r = TabularClass(right);
        JgsRuntimeException Refuse(string id, string message) => new(line, col, id, message);
        JgsRuntimeException NotNumeric() => Refuse("MATLAB:math:mustBeNumericCharOrLogical", NumericCharOrLogical);
        JgsRuntimeException NotFloat() => Refuse("MATLAB:math:mustBeFloat", "Invalid data type. Argument must be double or single.");
        JgsRuntimeException Compare() => calendar ? NotNumeric()
            : Refuse($"MATLAB:{l}:InvalidComparison", $"Comparison is not defined between {l} and {r} arrays.");

        switch (fn)
        {
            case "plus":
                return datetime
                    ? Refuse("MATLAB:datetime:AdditionNotDefined", $"Cannot add a datetime array and a {r} array.")
                    : Refuse($"MATLAB:{l}:AdditionNotDefined", $"Addition is not defined between {l} and {r} arrays.");
            case "minus":
                return datetime
                    ? Refuse("MATLAB:datetime:SubtractionNotDefined", $"Cannot subtract a {r} array from a datetime array.")
                    : Refuse($"MATLAB:{l}:SubtractionNotDefined", $"Subtraction is not defined between {l} and {r} arrays.");
            case "times" or "mtimes":
                return datetime ? NotNumeric()
                    : Refuse($"MATLAB:{l}:MultiplicationNotDefined", $"Multiplication is not defined between {l} and {r} arrays.");
            case "rdivide":
                return duration ? Refuse("MATLAB:duration:DivisionNotDefined", $"Division is not defined between duration and {r} arrays.") : NotNumeric();
            case "mrdivide" or "mldivide":
                return duration
                    ? Refuse("MATLAB:duration:MatrixDivisionNotDefined", "The denominator in matrix division for duration arrays must be a real scalar double value.")
                    : NotNumeric();
            case "ldivide":
                return duration ? Refuse("MATLAB:duration:DurationDivisionNotDefined", $"Cannot divide a {r} array by a duration array.") : NotNumeric();
            case "mpower":
                return Refuse($"MATLAB:{l}:InvalidNumericConversion", l switch
                {
                    "duration" => "Undefined function 'double' for input arguments of type 'duration'. To convert from durations to numeric, use the SECONDS, MINUTES, HOURS, DAYS, or YEARS functions.",
                    "datetime" => "Undefined function 'double' for input arguments of type 'datetime'. To convert from datetimes to numeric, first subtract off a datetime origin, then convert to numeric using the SECONDS, MINUTES, HOURS, DAYS, or YEARS functions.",
                    _ => "Undefined function 'double' for input arguments of type 'calendarDuration'. To convert from calendar durations to numeric, use the SPLIT function or else use the CALDAYS, CALWEEKS, CALMONTHS, CALQUARTERS, or CALYEARS functions.",
                });
            case "power" or "and" or "or" or "xor":
                return NotNumeric();
            case "eq" or "ne" or "lt" or "le" or "gt" or "ge":
                return Compare();
            case "max" or "min" or "rem" or "mod":
                if (calendar)
                {
                    return Refuse("MATLAB:calendarDuration:UnsupportedMethod2Inputs",
                        $"\"{fn}\" is not supported between inputs of type \"calendarDuration\" and \"{r}\".");
                }

                return datetime && fn is "rem" or "mod" ? NotNumeric() : Compare();
            case "atan2" or "atan2d" or "pow2" or "hypot":
                return NotFloat();
            case "nthroot":
                return Refuse("MATLAB:nthroot:ComplexInput", "Both X and N must be real.");
            case "realpow":
                return Refuse("MATLAB:validators:mustBeReal", $"Invalid argument at position {(datetime ? 1 : 2)}. Value must be real.");
            case "round":
                return duration
                    ? Refuse("MATLAB:duration:units:InvalidUnit", "UNIT must be 'seconds', 'minutes', 'hours', 'days', 'years'.")
                    : datetime
                        ? Refuse("MATLAB:datetime:UseDateshiftMethod", "Undefined function 'round' for input arguments of type 'datetime'. Use the DATESHIFT function instead.")
                        : Refuse("MATLAB:round:FirstArg", "First argument must be a numeric, logical, or char array.");
            default:
                return null;
        }
    }

    /// <summary>A categorical on the left of a table under the functions measured (probe p11c2 ca_*): its comparisons, xor, round.</summary>
    private static JgsRuntimeException? CategoricalLeftOfTable(string fn, JgsValue right, int line, int col) => fn switch
    {
        "max" or "min" or "lt" or "le" or "gt" or "ge" => new(line, col, "MATLAB:categorical:InvalidComparisonTypes",
            $"Comparison is not defined between categorical and {TabularClass(right)} arrays."),
        "xor" => new(line, col, "MATLAB:math:mustBeNumericCharOrLogical", NumericCharOrLogical),
        "round" => new(line, col, "MATLAB:round:FirstArg", "First argument must be a numeric, logical, or char array."),
        _ => null,
    };
}
