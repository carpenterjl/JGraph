namespace JGraph.Scripting.Jgs;

/// <summary>
/// MException arrays (open item 365, ADR 0399): a bracket holding an MException is an MException array, as R2025b's
/// class makes it, not the struct array its storage is.
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>Whether a bracket's pieces hold an MException (MATLAB dialect).</summary>
    private static bool AnyException(List<JgsValue[]> rows)
    {
        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue piece in row)
            {
                if (JgsBuiltins.IsExceptionValue(piece))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// <c>[me m2]</c>, <c>[me; m2]</c>: the MExceptions joined as a struct array that keeps the class (R2025b, measured:
    /// <c>class([me, m2])</c> is MException, <c>[me, []]</c> is <c>me</c>). The 0-by-0 double <c>[]</c> is left out, as
    /// it is from any bracket; any other piece is converted to MException and refused as R2025b refuses it
    /// (<c>MATLAB:UnableToConvert</c>).
    /// </summary>
    private JgsValue ConcatenateExceptions(List<JgsValue[]> rows, Node at)
    {
        var kept = new List<IReadOnlyList<JgsValue>>(rows.Count);
        foreach (JgsValue[] row in rows)
        {
            var pieces = new List<JgsValue>(row.Length);
            foreach (JgsValue piece in row)
            {
                if (JgsBuiltins.IsExceptionValue(piece))
                {
                    pieces.Add(piece);
                    continue;
                }

                if (piece.Type != JgsType.Struct && piece.Rows == 0 && piece.Cols == 0 && !piece.IsNd
                    && JgsBuiltins.ClassOf(piece, Dialect) == "double")
                {
                    continue; // [me, []] is me
                }

                throw JgsBuiltins.ExceptionConversionRefusal(piece, Dialect, at.Line, at.Column);
            }

            if (pieces.Count > 0)
            {
                kept.Add(pieces);
            }
        }

        JgsValue joined = kept.Count == 0 ? JgsBuiltins.EmptyExceptionArray(0, 0) : ConcatenateStructs(kept, at);
        joined.SetClassName(JgsBuiltins.ExceptionClassName);
        return joined;
    }
}
