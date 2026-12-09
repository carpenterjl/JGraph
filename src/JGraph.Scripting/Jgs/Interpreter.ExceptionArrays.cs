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
    /// Whether a bracket holding an MException is the MException's before any other class's road (open item 375,
    /// ADR 0405, measured): its first piece that is not left out is an MException (<c>[me, table(1)]</c>,
    /// <c>[me, obj]</c> and <c>[me, @sin]</c> convert the other piece to MException), or a function handle
    /// (<c>[@sin, me]</c> does too). A table or an object first keeps its own road (<c>[obj, me]</c> is an
    /// object array, <c>[table(1), me]</c> the table's refusal).
    /// </summary>
    private static bool ExceptionTakesBracket(List<JgsValue[]> rows)
    {
        if (!AnyException(rows))
        {
            return false;
        }

        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue piece in row)
            {
                if (!JgsBuiltins.IsEmptyBesideException(piece))
                {
                    return JgsBuiltins.IsExceptionValue(piece) || piece.Type == JgsType.Function;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// <c>cat(dim, ...)</c> past the second dimension with an MException among the pieces (open item 375, ADR 0405,
    /// measured): <c>cat(3, me, m2)</c> is a 1-by-1-by-2 MException array, <c>cat(4, ...)</c> a 1-by-1-by-1-by-2 one;
    /// a 0-by-0 piece of any class is left out (<c>cat(3, me, [])</c> and <c>cat(3, me, struct([]))</c> are
    /// <c>me</c>) and any other empty must fit (<c>cat(3, me, zeros(1, 0))</c> is
    /// <c>MATLAB:catenate:dimensionMismatch</c>); any other piece is converted to MException and refused, or, a
    /// graphics handle first, the MException is converted to its class.
    /// </summary>
    internal JgsValue ExceptionCatAlong(int dim, JgsValue[] pieces, int line, int col)
    {
        JgsBuiltins.RefuseDoubleBesideHandle(pieces, line, col); // cat(3, 1, groot, me) (open item 384, ADR 0417)
        var joined = new JgsValue[pieces.Length];
        bool seen = false;
        for (int i = 0; i < pieces.Length; i++)
        {
            JgsValue piece = pieces[i];
            if (JgsBuiltins.IsExceptionValue(piece))
            {
                joined[i] = piece;
                seen = true;
                continue;
            }

            int[] size = JgsBuiltins.SizeDims(piece);
            if (JgsBuiltins.IsEmptyBesideException(piece))
            {
                // An empty of another class stands as an empty MException array of its size.
                JgsValue empty = JgsBuiltins.EmptyExceptionArray(size[0], size.Length > 1 ? size[1] : 1);
                if (size.Length > 2)
                {
                    empty.ReshapeDims(size);
                }

                joined[i] = empty;
                continue;
            }

            if (!seen && JgsBuiltins.GraphicsClassOfHandle(piece) is { } handleClass)
            {
                throw JgsBuiltins.ExceptionToHandleRefusal(handleClass, line, col);
            }

            throw JgsBuiltins.ExceptionConversionRefusal(piece, Dialect, line, col);
        }

        JgsValue result = StructCatAlong(dim, joined, line, col);
        result.SetClassName(JgsBuiltins.ExceptionClassName);
        return result;
    }

    /// <summary>
    /// <c>[me m2]</c>, <c>[me; m2]</c>: the MExceptions joined as a struct array that keeps the class (R2025b, measured:
    /// <c>class([me, m2])</c> is MException, <c>[me, []]</c> is <c>me</c>). The 0-by-0 double <c>[]</c> is left out, as
    /// it is from any bracket; any other piece is converted to MException and refused as R2025b refuses it
    /// (<c>MATLAB:UnableToConvert</c>).
    /// </summary>
    private JgsValue ConcatenateExceptions(List<JgsValue[]> rows, Node at)
    {
        JgsBuiltins.RefuseDoubleBesideHandle(rows.SelectMany(static row => row), at.Line, at.Column); // [1, groot, me] (open item 384, ADR 0417)
        var kept = new List<IReadOnlyList<JgsValue>>(rows.Count);
        bool seen = false;
        foreach (JgsValue[] row in rows)
        {
            var pieces = new List<JgsValue>(row.Length);
            foreach (JgsValue piece in row)
            {
                if (JgsBuiltins.IsExceptionValue(piece))
                {
                    pieces.Add(piece);
                    seen = true;
                    continue;
                }

                // [me, []], [me, zeros(1, 0)], [me, {}], [me, ''] and [me, struct([])] are me (open item 375, ADR 0405).
                if (JgsBuiltins.IsEmptyBesideException(piece))
                {
                    continue;
                }

                // [groot, me] converts the MException to the handle's class (open item 375, ADR 0405).
                if (!seen && JgsBuiltins.GraphicsClassOfHandle(piece) is { } handleClass)
                {
                    throw JgsBuiltins.ExceptionToHandleRefusal(handleClass, at.Line, at.Column);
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
