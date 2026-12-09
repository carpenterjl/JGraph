using System.Globalization;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Open item 384 (ADR 0417): what ADR 0405 left of plain struct operators, the graphics handle beside a double in an
/// MException bracket and a table bracket's identifiers, each as R2025b 25.2 was measured answering.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// R2025b's refusal of an operator with a plain struct on either side, in MATLAB code (open item 384, ADR 0417,
    /// measured: <c>s == s</c>, <c>s ~= 1</c>, <c>s &lt; 1</c>, <c>1 &gt; s</c>, <c>s + 1</c>, <c>1 - s</c>, <c>s * 2</c>,
    /// <c>s .* 2</c>, <c>s / 2</c>, <c>2 \ s</c>, <c>s ^ 2</c>, <c>s .^ 2</c>, <c>s &amp; true</c>, <c>s | 1</c>,
    /// <c>s == 'a'</c>, <c>s == {1}</c>, <c>s == []</c>, <c>s == int8(1)</c>, <c>s == @sin</c>, <c>[s s] == [s s]</c>,
    /// <c>struct([]) == struct([])</c> and the function forms): <c>MATLAB:math:mustBeNumericCharOrLogical</c>. Null
    /// when neither side is a plain struct, and when the other side is a class whose own operator speaks first
    /// (a string, a time, a table, a categorical, an object, a .NET value, an MException) - those keep their roads.
    /// </summary>
    internal static JgsRuntimeException? PlainStructOperandRefusal(TokenType op, JgsValue left, JgsValue right, int line, int col)
    {
        if (op is not (TokenType.Plus or TokenType.Minus or TokenType.Star or TokenType.Slash or TokenType.Caret
            or TokenType.EqualEqual or TokenType.BangEqual or TokenType.Less or TokenType.LessEqual
            or TokenType.Greater or TokenType.GreaterEqual or TokenType.DotStar or TokenType.DotSlash
            or TokenType.DotCaret or TokenType.Backslash or TokenType.DotBackslash or TokenType.Amp or TokenType.Pipe))
        {
            return null;
        }

        bool leftIs = IsPlainStructOperand(left);
        bool rightIs = IsPlainStructOperand(right);
        if (!leftIs && !rightIs)
        {
            return null;
        }

        JgsValue other = leftIs ? right : left;
        string leftName = leftIs ? "struct" : ClassOf(left, JgsDialect.Matlab);
        string rightName = rightIs ? "struct" : ClassOf(right, JgsDialect.Matlab);

        // A string's and a time's comparisons refuse a struct in their own words (measured: s == "a", s ~= "a",
        // "a" == s, s < "a", s == ["a" "b"]; s == dt, s ~= dt, dt == s, s < dt; s == hours(1)).
        bool compares = op is TokenType.EqualEqual or TokenType.BangEqual or TokenType.Less;
        if (!(leftIs && rightIs) && compares && other.IsStringArray)
        {
            return new JgsRuntimeException(line, col, "MATLAB:string:ComparisonNotDefined",
                $"Comparison between {leftName} and {rightName} is not supported.");
        }

        if (!(leftIs && rightIs) && compares && other.IsTime && !IsCalendarDuration(other)
            && (TimeClassName(other) == "datetime" || op == TokenType.EqualEqual))
        {
            return new JgsRuntimeException(line, col, $"MATLAB:{TimeClassName(other)}:InvalidComparison",
                $"Comparison is not defined between {leftName} and {rightName} arrays.");
        }

        if (!(leftIs && rightIs) && OwnsItsOperators(other))
        {
            return null;
        }

        return new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical",
            "Invalid data type. Argument must be numeric, char, or logical.");
    }

    /// <summary>A struct whose class is <c>struct</c>: no tagged stand-in, keyed collection, interpolant or handle.</summary>
    private static bool IsPlainStructOperand(JgsValue value) =>
        value.Type == JgsType.Struct && value.ClassName is null && TaggedClassOf(value) is null
        && !IsKeyedCollection(value) && !IsInterpolant(value) && !IsHandleClass(value) && !IsCalendarDuration(value)
        && ClassOf(value, JgsDialect.Matlab) == "struct"; // a calendarDuration and other struct-backed classes keep their roads

    /// <summary>A value whose class answers an operator beside a struct in its own words (R2025b, measured).</summary>
    private static bool OwnsItsOperators(JgsValue value) =>
        value.IsStringArray || value.IsTime || value.IsCategorical || IsCalendarDuration(value)
        || value.Type is JgsType.Table or JgsType.Object or JgsType.External
        || (value.Type == JgsType.Struct && !IsPlainStructOperand(value));

    /// <summary>
    /// R2025b's refusal of a double or char beside a graphics handle in a bracket that holds an MException, before
    /// the MException is reached (open item 384, ADR 0417, measured): <c>[1, groot, me]</c>, <c>[groot, 1, me]</c>,
    /// <c>[1; groot; me]</c>, <c>horzcat(1, groot, me)</c> and <c>cat(3, 1, groot, me)</c> convert the double to a
    /// handle (<c>MATLAB:graphics:CannotConvertDoubleToHandle</c> "Cannot convert double value 1 to a handle", 2.5 for
    /// <c>[2.5, groot, me]</c>), and <c>['a', groot, me]</c> the char (<c>MATLAB:invalidConversion</c> "Conversion to
    /// matlab.ui.Root from char is not possible."). An MException first, or any other class before the handle, keeps
    /// ADR 0405's refusals. A figure's whole-number handle is a double here (this build's figure is its number).
    /// </summary>
    internal static void RefuseDoubleBesideHandle(IEnumerable<JgsValue> pieces, int line, int col)
    {
        string? handleClass = null;
        double? firstDouble = null;
        bool sawChar = false;
        foreach (JgsValue piece in pieces)
        {
            if (IsExceptionValue(piece))
            {
                // [1, groot, me] with figure 1 open: the 1 was a handle, and the MException is converted to
                // the handle's class (measured).
                if (handleClass is not null)
                {
                    throw ExceptionToHandleRefusal(handleClass, line, col);
                }

                return;
            }

            if (IsEmptyBesideException(piece))
            {
                continue;
            }

            if (GraphicsClassOfHandle(piece) is { } pieceClass)
            {
                if (sawChar)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:invalidConversion", $"Conversion to {pieceClass} from char is not possible.");
                }

                if (firstDouble is double before)
                {
                    throw DoubleToHandleRefusal(before, line, col);
                }

                handleClass ??= pieceClass;
                continue;
            }

            if (IsPlainDoublePiece(piece, out double first))
            {
                // A whole number that names a live figure converts to its handle (measured: [1, ax, me] with
                // figure 1 open names the axes' class).
                if (first == Math.Floor(first) && JgsHandleRegistry.TryGet(JgsValue.Number(first), out _))
                {
                    continue;
                }

                if (handleClass is not null)
                {
                    throw DoubleToHandleRefusal(first, line, col);
                }

                firstDouble ??= first;
                continue;
            }

            if (handleClass is null && ClassOf(piece, JgsDialect.Matlab) == "char")
            {
                sawChar = true;
                continue;
            }

            return; // any other class is ADR 0405's refusal
        }
    }

    private static JgsRuntimeException DoubleToHandleRefusal(double value, int line, int col) =>
        new(line, col, "MATLAB:graphics:CannotConvertDoubleToHandle",
            $"Cannot convert double value {value.ToString("G15", CultureInfo.InvariantCulture)} to a handle");

    /// <summary>A real double number or array with an element, that is not a minted graphics handle; its first element.</summary>
    private static bool IsPlainDoublePiece(JgsValue piece, out double first)
    {
        first = 0;
        if (piece.Type == JgsType.Number && piece.NumericClass == JgsNumericClass.Double)
        {
            first = piece.AsNumber;
            return true;
        }

        if (piece.Type == JgsType.Array && piece.ArrayLength > 0 && piece.NumericClass == JgsNumericClass.Double
            && !piece.IsStringArray && !piece.IsCharMatrix && !piece.IsTime && !piece.IsCategorical
            && ClassOf(piece, JgsDialect.Matlab) == "double" && piece.ElementAt(0) is { Type: JgsType.Number } head)
        {
            first = head.AsNumber;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The identifier of a table bracket's refusal of a piece that is neither a table nor a cell (open item 384,
    /// ADR 0417, measured): <c>[t, me]</c>, <c>[t, 5]</c>, <c>horzcat(t, me)</c> and <c>cat(2, t, me)</c> are
    /// <c>MATLAB:table:horzcat:InvalidInput</c>; <c>[t; me]</c>, <c>vertcat</c> and <c>cat(1, ...)</c>
    /// <c>MATLAB:table:vertcat:InvalidInput</c>.
    /// </summary>
    internal static string TableBracketRefusalId(bool across) =>
        across ? "MATLAB:table:horzcat:InvalidInput" : "MATLAB:table:vertcat:InvalidInput";

    /// <summary>
    /// <c>nargin</c> of a builtin as R2025b 25.2 answers it, for the 101 names of 225 common ones whose catalog count
    /// differed when measured (open item 384, ADR 0417; probe <c>pnargin</c>, by name and through a handle alike). A
    /// name not here still reads the catalog (ADR 0124's divergence, narrowed).
    /// </summary>
    private static readonly Dictionary<string, int> MeasuredMatlabInputCounts = new(StringComparer.Ordinal)
    {
        ["error"] = -1, ["warning"] = -1, ["display"] = 2, ["fprintf"] = -1, ["sprintf"] = -1, ["zeros"] = -1,
        ["ones"] = -1, ["eye"] = 4, ["rand"] = -1, ["randn"] = -1, ["randi"] = -1, ["max"] = 4, ["min"] = 4,
        ["size"] = -1, ["numel"] = -1, ["plot"] = -1, ["figure"] = -1, ["axes"] = -1, ["hold"] = -1, ["title"] = -1,
        ["xlabel"] = -1, ["ylabel"] = -1, ["legend"] = -1, ["cellfun"] = -1, ["arrayfun"] = -1, ["structfun"] = -1,
        ["assert"] = -1, ["str2num"] = -2, ["strcat"] = -1, ["horzcat"] = -1, ["vertcat"] = -1, ["cat"] = -1,
        ["sum"] = 4, ["prod"] = 4, ["cumsum"] = 4, ["mean"] = -3, ["median"] = -4, ["std"] = -1, ["var"] = 4,
        ["round"] = 5, ["sort"] = -1, ["unique"] = -1, ["feval"] = -1, ["deal"] = -1, ["struct"] = 1, ["cell"] = -1,
        ["setfield"] = -2, ["getfield"] = -2, ["mat2str"] = -2, ["repmat"] = -3, ["reshape"] = -1, ["regexp"] = -1,
        ["regexprep"] = -1, ["strsplit"] = -3, ["datetime"] = -2, ["table"] = -1, ["class"] = -1, ["isequal"] = -1,
        ["ismember"] = 4, ["setdiff"] = -1, ["union"] = -1, ["intersect"] = -1, ["num2cell"] = 2, ["char"] = -1,
        ["true"] = -1, ["false"] = -1, ["fopen"] = -1, ["textscan"] = -1, ["load"] = 2, ["save"] = 2, ["close"] = -1,
        ["drawnow"] = 1, ["nargchk"] = 1, ["narginchk"] = 3, ["nargoutchk"] = 3, ["lasterr"] = 2, ["print"] = -1,
        ["subplot"] = -1, ["surf"] = -1, ["mesh"] = -1, ["scatter"] = -1, ["bar"] = -1, ["histogram"] = -1,
        ["gradient"] = -2, ["cross"] = 3, ["dot"] = 3, ["dec2bin"] = -1, ["dec2hex"] = -1, ["strfind"] = -1,
        ["contains"] = -1, ["startsWith"] = -1, ["endsWith"] = -1, ["split"] = -2, ["join"] = -2, ["compose"] = -2,
        ["datestr"] = -2, ["weekday"] = -2, ["addpath"] = -1, ["rmpath"] = -1, ["which"] = 4, ["ls"] = -1,
    };
}
