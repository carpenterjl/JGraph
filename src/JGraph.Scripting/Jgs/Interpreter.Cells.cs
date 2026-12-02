namespace JGraph.Scripting.Jgs;

/// <summary>
/// Cell concatenation in a bracket literal: <c>[a, b]</c> and <c>[a; b]</c> where the pieces are cells.
/// </summary>
/// <remarks>
/// <para>
/// Before this, a cell in a bracket was measured as one element whatever its size, because the block
/// measurement asked only whether a piece was a numeric array. Two 1-by-1 cells joined into a 1-by-2
/// cell by accident, which is the right answer; every other case was wrong, and the one that mattered
/// was the empty cell. <c>[{}, {x}]</c> came back 1-by-<b>2</b> — a phantom leading element — which
/// made <c>acc = [acc, {value}]</c>, the ordinary way a MATLAB script grows a cell from nothing,
/// quietly build a list one longer than it should be. Found in M68, whose stress script grows a log
/// that way; it is not M68's own defect, and ADR 0068 records it as such.
/// </para>
/// <para>
/// The shape follows the struct-array rules M65 established, for the same reason: both are containers
/// whose elements are values rather than numbers, so neither can go through the numeric block
/// machinery. A cell joined with anything that is not a cell is refused, as MATLAB refuses it.
/// </para>
/// </remarks>
internal sealed partial class Interpreter
{
    /// <summary>Whether any piece of a bracket literal is a cell, so the bracket joins cells.</summary>
    private static bool AnyCell(List<JgsValue[]> rows)
    {
        foreach (JgsValue[] row in rows)
        {
            foreach (JgsValue piece in row)
            {
                if (piece.Type == JgsType.Cell)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Joins a bracket literal's rows of cells into one cell array.</summary>
    private JgsValue ConcatenateCells(IReadOnlyList<IReadOnlyList<JgsValue>> rows, Node at)
    {
        // Nothing but empty cells: the shape is JgsEmpty's, as for numbers ([cell(0, 3); cell(1, 0)]
        // is 0-by-3; open item 358, ADR 0390).
        if (Dialect.IsMatlab && rows.All(static r => r.All(static p => p.Type == JgsType.Cell && p.AsCell.Length == 0 && !p.IsNd)))
        {
            (int r, int c) = EmptyShapeOf(rows);
            JgsValue none = JgsValue.Cell([]);
            none.Reshape(r, c);
            return none;
        }

        var joined = new List<JgsValue>(rows.Count);
        foreach (IReadOnlyList<JgsValue> row in rows)
        {
            joined.Add(JoinCellsAcross(row, at));
        }

        return StackCellRows(joined, at);
    }

    /// <summary>
    /// One row of a bracket: cells side by side. Storage is column-major, so appending one piece's
    /// elements after another's is exactly the join; an empty cell contributes nothing at all, which
    /// is what makes growing from <c>{}</c> work.
    /// </summary>
    private JgsValue JoinCellsAcross(IReadOnlyList<JgsValue> pieces, Node at)
    {
        var elements = new List<JgsValue>();
        int rows = -1;
        int cols = 0;
        foreach (JgsValue piece in pieces)
        {
            // Anything else beside a cell is one element of it, as R2025b joins [{1} 2] into {1, 2}
            // and horzcat({1}, 2) with it; an empty numeric array is left out (open item 124).
            if (piece.Type != JgsType.Cell)
            {
                if (piece.Type == JgsType.Array && piece.ArrayLength == 0 && !piece.IsStringArray && !piece.IsCharMatrix)
                {
                    continue;
                }

                if (rows < 0)
                {
                    rows = 1;
                }
                else if (rows != 1)
                {
                    throw new JgsRuntimeException(at.Line, at.Column, "MATLAB:catenate:dimensionMismatch",
                        "Dimensions of arrays being concatenated are not consistent.");
                }

                elements.Add(JgsValue.Share(piece));
                cols++;
                continue;
            }

            JgsValue[] held = piece.AsCell;
            if (held.Length == 0)
            {
                continue;
            }

            if (rows < 0)
            {
                rows = piece.Rows;
            }
            else if (piece.Rows != rows)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    $"Cells joined side by side must have the same number of rows, not {rows} and {piece.Rows}.");
            }

            // M2: the joined cell's slots are entries of their own over the pieces' children, so
            // `D = [C, C]` holds two counted shares of each — not one wrapper in two slots.
            elements.AddRange(held.Select(JgsValue.Share));
            cols += piece.Cols;
        }

        return ShapedCell(elements, rows < 0 ? 0 : rows, cols);
    }

    /// <summary>
    /// Stacks the rows of a bracket one above another. Column-major storage makes this an interleave
    /// rather than an append: the result's first column holds every row block's first column in turn.
    /// </summary>
    private JgsValue StackCellRows(IReadOnlyList<JgsValue> rows, Node at)
    {
        var kept = new List<JgsValue>(rows.Count);
        int cols = -1;
        int height = 0;
        foreach (JgsValue row in rows)
        {
            if (row.AsCell.Length == 0)
            {
                continue;
            }

            if (cols < 0)
            {
                cols = row.Cols;
            }
            else if (row.Cols != cols)
            {
                throw new JgsRuntimeException(at.Line, at.Column,
                    $"Cells stacked one above another must have the same number of columns, not {cols} and {row.Cols}.");
            }

            kept.Add(row);
            height += row.Rows;
        }

        if (kept.Count == 1)
        {
            return kept[0];
        }

        if (kept.Count == 0 || cols <= 0)
        {
            return ShapedCell([], 0, 0);
        }

        var stacked = new JgsValue[height * cols];
        for (int column = 0; column < cols; column++)
        {
            int at_ = 0;
            foreach (JgsValue block in kept)
            {
                JgsValue[] held = block.AsCell;
                for (int r = 0; r < block.Rows; r++)
                {
                    // M2, as in JoinCellsAcross: a share per slot. A block that came out of that
                    // join is already the row's own and its shares move here with it; sharing
                    // again only over-counts, which costs a copy and never a leak.
                    stacked[at_ + r + (column * height)] = JgsValue.Share(held[r + (column * block.Rows)]);
                }

                at_ += block.Rows;
            }
        }

        return ShapedCell([.. stacked], height, cols);
    }

    /// <summary>The shape a bracket of empty pieces settles on: each row across, then the rows down (ADR 0390).</summary>
    private static (int Rows, int Cols) EmptyShapeOf(IReadOnlyList<IReadOnlyList<JgsValue>> rows)
    {
        var joined = new List<(int Rows, int Cols)>(rows.Count);
        foreach (IReadOnlyList<JgsValue> row in rows)
        {
            joined.Add(JgsEmpty.JoinAcross([.. row.Select(static p => (p.Rows, p.Cols))]));
        }

        return JgsEmpty.JoinDown(joined);
    }

    /// <summary>A cell of the given elements with the given shape; an empty one is 0-by-0.</summary>
    private static JgsValue ShapedCell(IReadOnlyList<JgsValue> elements, int rows, int cols)
    {
        JgsValue cell = JgsValue.Cell([.. elements]);
        cell.Reshape(elements.Count == 0 ? 0 : rows, elements.Count == 0 ? 0 : cols);
        return cell;
    }
}
