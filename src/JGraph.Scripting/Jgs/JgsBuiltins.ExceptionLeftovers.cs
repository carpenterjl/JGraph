namespace JGraph.Scripting.Jgs;

/// <summary>
/// MException leftovers after ADR 0399 (open item 375, ADR 0405): <c>==</c> and <c>~=</c> element by
/// element, the operators MException has no answer for, the conversion refusals' class names and
/// <c>nargin</c>/<c>nargout</c> of its methods, each as R2025b 25.2 was measured answering.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// <c>a == b</c> and <c>a ~= b</c> with an MException on either side, in MATLAB code (open item 375, ADR 0405,
    /// measured). Two MException arrays compare element by element by value - identifier, message, causes, stack
    /// and correction alike, so a copy is equal and a caught exception is not the one thrown - and must be the same
    /// size, with no expansion: <c>me == [me m2]</c> is <c>MATLAB:dimagree</c>. Beside a value of another class
    /// every element is unequal when the sizes agree (<c>[me m2] == [1 2]</c> is <c>[false false]</c>); an
    /// empty value answers a logical empty of its own size (<c>me == []</c> is 0-by-0, <c>me == zeros(1, 0)</c>
    /// 1-by-0); any other size is <c>MATLAB:dimagree</c>.
    /// </summary>
    internal static JgsValue ExceptionEquality(JgsValue left, JgsValue right, bool negate, int line, int col)
    {
        bool leftIs = IsExceptionValue(left);
        bool rightIs = IsExceptionValue(right);
        int[] leftSize = SizeDims(left);
        int[] rightSize = SizeDims(right);

        // A string array of any size is one value to MException's eq (open item 384, ADR 0417, measured: me ==
        // strings(0), me == ["a" "b"] and "a" == me are a 1-by-1 false, MException.empty == "a" a 0-by-0, and
        // [me m2] == "a" or == strings(1, 2) MATLAB:dimagree).
        if (leftIs != rightIs && (leftIs ? right : left).IsStringArray)
        {
            int[] own = leftIs ? leftSize : rightSize;
            int elements = own.Aggregate(1, static (a, d) => a * d);
            return elements == 0 ? McLogicalAnswer([], own)
                : elements == 1 ? McLogicalAnswer([negate], own)
                : throw new JgsRuntimeException(line, col, "MATLAB:dimagree", "Matrix dimensions must agree.");
        }

        if (!(leftIs && rightIs))
        {
            int[] other = leftIs ? rightSize : leftSize;
            if (other.Contains(0) && !(leftIs ? right : left).IsStringArray)
            {
                return McLogicalAnswer([], other);
            }
        }

        if (!SameSize(leftSize, rightSize))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:dimagree", "Matrix dimensions must agree.");
        }

        int count = 1;
        foreach (int d in leftSize)
        {
            count *= d;
        }

        var answers = new bool[count];
        for (int i = 0; i < count; i++)
        {
            bool same = leftIs && rightIs
                && SameException(left.AsStructArray.Elements[i], right.AsStructArray.Elements[i]);
            answers[i] = same != negate;
        }

        return McLogicalAnswer(answers, leftSize);
    }

    /// <summary>Whether two sizes are one size, trailing ones aside.</summary>
    private static bool SameSize(int[] a, int[] b)
    {
        int rank = Math.Max(a.Length, b.Length);
        for (int d = 0; d < rank; d++)
        {
            if ((d < a.Length ? a[d] : 1) != (d < b.Length ? b[d] : 1))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether two MException elements hold equal properties (R2025b's eq, measured).</summary>
    private static bool SameException(Dictionary<string, JgsValue> a, Dictionary<string, JgsValue> b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (KeyValuePair<string, JgsValue> field in a)
        {
            if (!b.TryGetValue(field.Key, out JgsValue? other) || !JgsStdlib.DeepEquals(field.Value, other))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// R2025b's refusal of an operator MException defines no answer for, in MATLAB code (open item 375, ADR 0405,
    /// measured: <c>me &lt; me</c>, <c>me &lt;= 1</c>, <c>1 &gt;= me</c>, <c>me + 1</c>, <c>~me</c>, <c>lt(me, me)</c>,
    /// <c>not(me)</c>): <c>MATLAB:math:mustBeNumericCharOrLogical</c>. Null when no operand is an MException.
    /// </summary>
    internal static JgsRuntimeException? ExceptionOperandRefusal(JgsValue left, JgsValue? right, int line, int col) =>
        IsExceptionValue(left) || (right is not null && IsExceptionValue(right))
            ? new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical",
                "Invalid data type. Argument must be numeric, char, or logical.")
            : null;

    /// <summary>
    /// R2025b's refusal of <c>s'</c> and <c>s.'</c> for an N-D struct or MException array (open item 375, ADR 0405,
    /// measured: <c>cat(3, s1, s2)'</c>, <c>cat(3, me, m2).'</c>).
    /// </summary>
    internal static JgsRuntimeException NdTransposeRefusal(int line, int col) =>
        new(line, col, "MATLAB:transpose:NDArray",
            "TRANSPOSE does not support N-D arrays. Use PAGETRANSPOSE/PAGECTRANSPOSE to transpose pages or PERMUTE to reorder dimensions of N-D arrays.");

    /// <summary>
    /// Whether a piece of a bracket holding an MException is left out of it: any empty of another class
    /// (R2025b, measured: <c>[me, zeros(1, 0)]</c>, <c>[me, struct([])]</c>, <c>[me, {}]</c> and <c>[me, '']</c> are
    /// <c>me</c>; open item 375, ADR 0405).
    /// </summary>
    internal static bool IsEmptyBesideException(JgsValue piece) =>
        !IsExceptionValue(piece)
        && piece.Type is not (JgsType.Function or JgsType.Object or JgsType.External or JgsType.Table)
        && SizeDims(piece).Contains(0);

    /// <summary>
    /// R2025b's class of a live graphics handle that is not a figure's number (a minted handle: <c>groot</c>, an axes, a
    /// uifigure), or null. A whole number stays a double, since it may as well be the number it is (open item 375,
    /// ADR 0405).
    /// </summary>
    internal static string? GraphicsClassOfHandle(JgsValue value) =>
        value.Type == JgsType.Number && value.AsNumber != Math.Floor(value.AsNumber)
        && JgsHandleRegistry.TryGet(value, out JgsHandleEntry? entry)
            ? JgsGraphicsClasses.ClassOf(entry.Target)
            : null;

    /// <summary>The class a conversion refusal names for a value: a minted graphics handle's own (open item 375, ADR 0405).</summary>
    internal static string ConversionClassOf(JgsValue value, JgsDialect dialect) =>
        GraphicsClassOfHandle(value) ?? ClassOf(value, dialect);

    /// <summary>
    /// R2025b's refusal of a bracket whose first piece is a graphics handle and which holds an MException: the
    /// MException is converted to the handle's class (open item 375, ADR 0405, measured: <c>[groot, me]</c> is
    /// <c>MATLAB:invalidConversion</c> "Conversion to matlab.ui.Root from MException is not possible.").
    /// </summary>
    internal static JgsRuntimeException ExceptionToHandleRefusal(string handleClass, int line, int col) =>
        new(line, col, "MATLAB:invalidConversion", $"Conversion to {handleClass} from MException is not possible.");

    /// <summary>
    /// R2025b's refusal of a value that is not an MException written into an MException array (open item 375, ADR 0405,
    /// measured: <c>a(2) = 1</c>, <c>a(2) = 'x'</c>, <c>a(2) = struct('a', 1)</c>, <c>a(2) = groot</c>).
    /// </summary>
    internal static JgsRuntimeException ExceptionAssignmentRefusal(JgsValue rhs, JgsDialect dialect, int line, int col) =>
        new(line, col, "MATLAB:UnableToConvert",
            $"Unable to perform assignment because value of type '{ConversionClassOf(rhs, dialect)}' is not convertible to 'MException'.");

    /// <summary>
    /// The names MException holds as its own methods, which R2025b's <c>nargin</c> and <c>nargout</c> refuse by name
    /// as no MATLAB file (<c>MATLAB:narginout:notValidMfile</c>) and through a handle as no function
    /// (<c>MATLAB:narginout:functionDoesnotExist</c>) - open item 375, ADR 0405, measured. <c>rethrow</c> is a
    /// function as well (nargin 1, nargout 0) and is not among them.
    /// </summary>
    private static readonly HashSet<string> ExceptionMethodNames = new(StringComparer.Ordinal)
    {
        "throw", "throwAsCaller", "getReport", "addCause", "addCorrection",
    };

    /// <summary>
    /// R2025b's refusal of <c>nargin</c>/<c>nargout</c> of an MException method, or null (open item 375, ADR 0405):
    /// <paramref name="byName"/> when it was asked by text. <c>MException</c> itself is refused by name only;
    /// <c>nargout(@MException)</c> answers -1 and <c>MException.last</c> is no file.
    /// </summary>
    internal static JgsRuntimeException? ExceptionMethodCountRefusal(string name, bool byName, int line, int col)
    {
        if (byName && (ExceptionMethodNames.Contains(name) || name is ExceptionClass or "MException.last"))
        {
            return new JgsRuntimeException(line, col, "MATLAB:narginout:notValidMfile", "Not a valid MATLAB file.");
        }

        return !byName && ExceptionMethodNames.Contains(name)
            ? new JgsRuntimeException(line, col, "MATLAB:narginout:functionDoesnotExist", $"Function {name} does not exist.")
            : null;
    }
}
