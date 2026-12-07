namespace JGraph.Scripting.Jgs;

/// <summary>
/// R2025b's empty sizes in a paren write (open item 373, ADR 0410; probes p11b1, p11b5): a value written into a
/// char array is converted by <c>char</c> first, so an empty string array is the empty char of <c>char</c>'s shape
/// (<c>strings(0)</c> is <c>0-by-0-by-0</c>) and an empty time or categorical the 0-by-0; an empty char of at most
/// one row written into a string, duration, datetime or categorical array is one empty text.
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>
    /// The size of the empty char R2025b's <c>char</c> makes of <paramref name="rhs"/>, or null when it is not an
    /// empty string array, time or categorical. A string array of size <c>[d1 d2 ... dn]</c> becomes
    /// <c>[d1 0 d2 ... dn]</c> without trailing ones, a column <c>[d1 0]</c> (probe p11b5 cs1 to cs32).
    /// </summary>
    private static int[]? EmptyCharShapeOf(JgsValue rhs)
    {
        int[] dims = JgsBuiltins.SizeDims(rhs);
        if (Array.Exists(dims, static d => d == 0) is false)
        {
            return null;
        }

        if (rhs.IsStringArray)
        {
            return JgsBuiltins.EmptyStringCharShape(dims);
        }

        return rhs.IsTime || rhs.IsCategorical || JgsBuiltins.IsCalendarDuration(rhs) ? [0, 0] : null;
    }

    /// <summary>
    /// An empty string array, time or categorical written by two subscripts into a char row: R2025b's size refusal
    /// against <c>char</c>'s shape of it, for a block that is not empty (probe p11b1 ez2, ez10, ez28, ez31, ez40).
    /// </summary>
    private void RefuseEmptyCharShapeIntoBlock(JgsValue rhs, int rowCount, int colCount, Node at)
    {
        if (Dialect.IsMatlab && rowCount * colCount != 0 && EmptyCharShapeOf(rhs) is { } shape)
        {
            throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:subsassigndimmismatch",
                $"Unable to perform assignment because the size of the left side is {rowCount}-by-{colCount} and the size of the right side is {string.Join("-by-", shape)}.");
        }
    }

    /// <summary>
    /// The value an empty written into a char matrix stands for in the MATLAB dialect: <c>char</c>'s empty of an
    /// empty string array, time or categorical (probe p11b5 cs26, cs35); any other value as it came.
    /// </summary>
    private JgsValue EmptyAsCharFor(JgsValue target, JgsValue rhs)
    {
        if (!Dialect.IsMatlab || !target.IsCharMatrix || EmptyCharShapeOf(rhs) is not { } shape)
        {
            return rhs;
        }

        return JgsBuiltins.EmptyCharOfShape(shape);
    }

    /// <summary>
    /// An empty char of at most one row (<c>char(zeros(1, 0))</c>, a <c>''</c> that does not delete) written into a
    /// string, duration, datetime or categorical array in the MATLAB dialect: the one empty text R2025b reads it as
    /// (probe p11b1 ez6 to ez9, ez19, ez21, ez34 to ez38; p11b5 cs37 to cs46). Any other value as it came.
    /// </summary>
    private JgsValue EmptyCharAsText(JgsValue target, JgsValue rhs)
    {
        bool takesText = target.IsStringArray || target.IsDatetime || target.IsDuration || target.IsCategorical;
        if (!Dialect.IsMatlab || !takesText || DeletionSyntaxAllows)
        {
            return rhs;
        }

        bool oneEmptyRow = (rhs.Type == JgsType.String && !rhs.IsCharMatrix && !rhs.IsStringArray && rhs.AsString.Length == 0)
            || (rhs.IsCharMatrix && rhs.ArrayLength == 0 && rhs.Dims.Length == 2 && rhs.Rows <= 1);
        return oneEmptyRow ? JgsValue.Str(string.Empty) : rhs;
    }
}
