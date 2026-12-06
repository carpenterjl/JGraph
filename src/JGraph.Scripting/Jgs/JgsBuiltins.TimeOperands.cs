namespace JGraph.Scripting.Jgs;

/// <summary>
/// A datetime, a duration or a calendarDuration against an integer or a single (and a calendarDuration
/// against a char or under a power, a datetime or a duration against the logicals and chars R2025b
/// refuses), in R2025b's words (open item 366, ADR 0402; probe p10b4). R2025b refuses every one of these in
/// the time class's own method, so its refusal comes before the integer class's: <c>calmonths(3) +
/// int8(0)</c> is <c>MATLAB:calendarDuration:AdditionNotDefined</c>, where the integer refusal answered
/// first here. A double partner, and every pair R2025b computes, is the time arithmetic's own.
/// </summary>
internal static partial class JgsBuiltins
{
    private const string NumericCharOrLogical = "Invalid data type. Argument must be numeric, char, or logical.";

    /// <summary>R2025b's refusal of a time operand against an integer or a single, or null for every other pair.</summary>
    internal static (string Id, string Message)? TimeOperandRefusal(TokenType op, JgsValue left, JgsValue right)
    {
        bool calendar = IsCalendarDuration(left) || IsCalendarDuration(right);
        JgsValue time = calendar ? (IsCalendarDuration(left) ? left : right) : left.IsTime ? left : right;
        if (!calendar && !time.IsTime)
        {
            return null;
        }

        bool timeOnLeft = ReferenceEquals(time, left);
        JgsValue other = timeOnLeft ? right : left;
        if (other.IsTime || IsCalendarDuration(other) || other.IsStringArray || other.IsCategorical)
        {
            return null;
        }

        bool comparison = op is TokenType.EqualEqual or TokenType.BangEqual or TokenType.Less or TokenType.LessEqual
            or TokenType.Greater or TokenType.GreaterEqual;
        bool power = op is TokenType.Caret or TokenType.DotCaret;
        bool arithmetic = op is TokenType.Plus or TokenType.Minus or TokenType.Star or TokenType.DotStar or TokenType.Slash
            or TokenType.DotSlash or TokenType.Backslash or TokenType.DotBackslash || power;
        if (!comparison && !arithmetic)
        {
            return null;
        }

        bool text = other.Type == JgsType.String || other.IsCharMatrix;
        JgsNumericClass kind = text ? JgsNumericClass.Double : other.NumericClass;
        bool narrow = !text && other.Type is JgsType.Number or JgsType.Array && !IsLogicalValue(other)
            && (kind.IsInteger() || kind == JgsNumericClass.Single);

        // mpower with an integer array is R2025b's integerNotSupported, asked first (probe p10b4 dt_i8v_mpower).
        if (op == TokenType.Caret && narrow && kind.IsInteger() && other.Type == JgsType.Array && other.ArrayLength != 1)
        {
            return null;
        }

        string otherClass = ClassOf(other, JgsDialect.Matlab);
        string l = ClassOf(left, JgsDialect.Matlab);
        string r = ClassOf(right, JgsDialect.Matlab);
        if (calendar)
        {
            // A calendarDuration takes no integer, single or char partner, and no power of anything numeric.
            if (!narrow && !text && !(power && IsLogicalValue(other)))
            {
                return null;
            }

            return op switch
            {
                TokenType.Plus => ("MATLAB:calendarDuration:AdditionNotDefined", $"Addition is not defined between {l} and {r} arrays."),
                TokenType.Minus => ("MATLAB:calendarDuration:SubtractionNotDefined", $"Subtraction is not defined between {l} and {r} arrays."),
                TokenType.Star or TokenType.DotStar => ("MATLAB:calendarDuration:MultiplicationNotDefined",
                    $"Multiplication is not defined between calendarDuration and {otherClass} arrays."),
                _ => ("MATLAB:math:mustBeNumericCharOrLogical", NumericCharOrLogical),
            };
        }

        // A logical or a char partner is refused only where R2025b refuses it (probe p10b4): a duration takes
        // a char in no arithmetic (its comparisons parse the text) and a logical everywhere but as a divisor's
        // dividend or a power; a datetime takes a logical only added, or subtracted from it, and a char in
        // nothing but the sums and comparisons that parse it. A logical added to a duration stays this
        // dialect's refusal (ADR 0064).
        bool logical = IsLogicalValue(other);
        if (!narrow)
        {
            bool refused = time.IsDuration
                ? (text && !comparison)
                  || (logical && (power
                      || (op is TokenType.Slash or TokenType.DotSlash && !timeOnLeft)
                      || (op is TokenType.Backslash or TokenType.DotBackslash && timeOnLeft)))
                : (logical && op != TokenType.Plus && !(op == TokenType.Minus && timeOnLeft))
                  || (text && !comparison && op is not TokenType.Plus and not TokenType.Minus);
            if (!refused)
            {
                return null;
            }
        }

        if (time.IsDuration)
        {
            return op switch
            {
                TokenType.Plus => ("MATLAB:duration:AdditionNotDefined", $"Addition is not defined between {l} and {r} arrays."),
                TokenType.Minus => ("MATLAB:duration:SubtractionNotDefined", $"Subtraction is not defined between {l} and {r} arrays."),
                TokenType.Star or TokenType.DotStar => ("MATLAB:duration:MultiplicationNotDefined",
                    $"Multiplication is not defined between {l} and {r} arrays."),
                TokenType.Slash or TokenType.Backslash => ("MATLAB:duration:MatrixDivisionNotDefined",
                    "The denominator in matrix division for duration arrays must be a real scalar double value."),
                TokenType.DotSlash when timeOnLeft => ("MATLAB:duration:DivisionNotDefined", $"Division is not defined between {l} and {r} arrays."),
                TokenType.DotBackslash when !timeOnLeft => ("MATLAB:duration:DivisionNotDefined", $"Division is not defined between {l} and {r} arrays."),
                TokenType.DotSlash or TokenType.DotBackslash => ("MATLAB:duration:DurationDivisionNotDefined",
                    $"Cannot divide a {otherClass} array by a duration array."),
                _ when comparison => ("MATLAB:duration:InvalidComparison", $"Comparison is not defined between {l} and {r} arrays."),
                _ => ("MATLAB:math:mustBeNumericCharOrLogical", NumericCharOrLogical),
            };
        }

        return op switch
        {
            TokenType.Plus => ("MATLAB:datetime:AdditionNotDefined", $"Cannot add a datetime array and a {otherClass} array."),
            TokenType.Minus => ("MATLAB:datetime:SubtractionNotDefined", timeOnLeft
                ? $"Cannot subtract a {otherClass} array from a datetime array."
                : $"Cannot subtract a datetime array from a {otherClass} array."),
            _ when comparison => ("MATLAB:datetime:InvalidComparison", $"Comparison is not defined between {l} and {r} arrays."),
            _ => ("MATLAB:math:mustBeNumericCharOrLogical", NumericCharOrLogical),
        };
    }
}
