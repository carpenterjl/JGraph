namespace JGraph.Scripting.Jgs;

/// <summary>
/// What a non-empty value converts to when it is written into a char or string array (open item 381, ADR 0418; probes
/// p12d1, p12d5): R2025b converts the right side by <c>char</c> or <c>string</c> first. A string array is <c>char</c>'s
/// N-D block of it, <c>[d1 L d2 ... dn]</c> with each string padded with blanks (<c>char(["a" "b"])</c> is 1-by-1-by-2),
/// so <c>x(1, 2) = "zz"</c> is the size refusal against 1-by-2 and <c>x(2:3) = ["y" "z"]</c> writes two characters; a
/// duration, datetime, calendar duration or categorical is its display text (<c>x(2:6) = seconds(1)</c> writes
/// <c>'1 sec'</c>, <c>s(2) = hours(1)</c> stores <c>"1 hr"</c>).
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>Whether a written value is a non-empty duration, datetime, calendar duration or categorical.</summary>
    private static bool IsTextConvertedWrite381(JgsValue rhs) =>
        (rhs.IsTime || rhs.IsCategorical || JgsBuiltins.IsCalendarDuration(rhs))
        && Array.TrueForAll(JgsBuiltins.SizeDims(rhs), static d => d > 0);

    /// <summary>The value a builtin conversion (<c>char</c> or <c>string</c>) makes of <paramref name="rhs"/>.</summary>
    private JgsValue ConvertedByBuiltin381(string name, JgsValue rhs, Node at) =>
        Globals.Builtins.TryGet(name, out JgsValue fn) && fn.Type == JgsType.Function
            ? fn.AsCallable.Call([rhs], at.Line, at.Column)
            : rhs;

    /// <summary>
    /// A right side written into a char array as the char R2025b converts it to: a non-empty string array as
    /// <see cref="CharOfStrings381"/>, a time, calendar duration or categorical by <c>char</c>, anything else as it came.
    /// </summary>
    private JgsValue CharWritten381(JgsValue rhs, Node at)
    {
        if (rhs.IsStringArray && rhs.ArrayLength > 0)
        {
            return CharOfStrings381(rhs, at);
        }

        return IsTextConvertedWrite381(rhs) ? ConvertedByBuiltin381("char", rhs, at) : rhs;
    }

    /// <summary>
    /// <c>char</c> of a non-empty string array as R2025b forms it: size <c>[d1 L d2 ... dn]</c> without trailing ones,
    /// <c>L</c> the longest string, the shorter ones padded with blanks; a scalar is its char row. A missing element is
    /// R2025b's refusal, naming it.
    /// </summary>
    private static JgsValue CharOfStrings381(JgsValue strings, Node at)
    {
        int[] dims = JgsBuiltins.SizeDims(strings);
        JgsValue[] elements = strings.BoxedElements();
        var texts = new string[elements.Length];
        int longest = 0;
        for (int e = 0; e < elements.Length; e++)
        {
            texts[e] = elements[e].AsString;
            if (JgsBuiltins.IsMissingText(texts[e]))
            {
                throw NotConvertible("string", "char", at, ("MATLAB:string:CannotConvertMissingElementToChar",
                    $"Conversion of element {e + 1} from <missing> to character vector is not supported."));
            }

            longest = Math.Max(longest, texts[e].Length);
        }

        if (texts.Length == 1)
        {
            return JgsValue.Str(texts[0]);
        }

        var shape = new List<int>(dims.Length + 1) { dims[0], longest };
        shape.AddRange(dims.Skip(1));
        while (shape.Count > 2 && shape[^1] == 1)
        {
            shape.RemoveAt(shape.Count - 1);
        }

        int[] charDims = [.. shape];
        if (longest == 0)
        {
            return JgsBuiltins.EmptyCharOfShape(charDims);
        }

        int first = dims[0];
        var codes = new double[texts.Length * longest];
        for (int e = 0; e < texts.Length; e++)
        {
            int row = e % first;
            int rest = e / first;
            for (int k = 0; k < longest; k++)
            {
                codes[row + (first * (k + (longest * rest)))] = k < texts[e].Length ? texts[e][k] : ' ';
            }
        }

        JgsValue block = JgsMatrix.FromColumnMajor(codes, charDims[0], codes.Length / charDims[0]);
        block.ReshapeDims(charDims);
        return block.MarkCharMatrix();
    }
}
