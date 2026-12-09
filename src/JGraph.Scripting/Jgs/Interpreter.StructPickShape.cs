namespace JGraph.Scripting.Jgs;

/// <summary>
/// The shape of a struct array's elements picked by one array of subscripts (open item 375, ADR 0405), as R2025b
/// 25.2 was measured answering for struct, MException and object arrays alike.
/// </summary>
internal sealed partial class Interpreter
{
    /// <summary>
    /// R2025b's shape for <c>s(k)</c> where <c>k</c> is an array: when <c>s</c> has one dimension that is not 1 and the
    /// subscripts have at most one, the picks lie along <c>s</c>'s dimension (<c>row(zeros(0, 1))</c> is 1-by-0,
    /// <c>col(1:0)</c> 0-by-1, a 1-by-1-by-2 array's <c>(1:0)</c> 1-by-1-by-0); otherwise they take the subscripts'
    /// shape (<c>s(1:0)</c> of a scalar or matrix is 1-by-0, <c>s([])</c> 0-by-0, <c>m([1 2; 3 4])</c> 2-by-2). A mask
    /// stands for <c>find</c> of it: a row of picks for a row mask, a column for any other, and 0-by-0 for a lone false
    /// (<c>row(false)</c> is 0-by-0, <c>m(false(2))</c> 0-by-1).
    /// </summary>
    private static int[] LinearPickShape(int[] targetDims, JgsValue index, int count)
    {
        int[] indexDims;
        if (JgsBuiltins.IsLogicalValue(index))
        {
            int[] maskDims = index.Type == JgsType.Array ? index.Dims : [1, 1];
            bool lone = Array.TrueForAll(maskDims, static d => d == 1);
            indexDims = lone ? (count == 0 ? [0, 0] : [1, 1])
                : maskDims.Length == 2 && maskDims[0] == 1 ? [1, count]
                : [count, 1];
        }
        else
        {
            indexDims = index.Type == JgsType.Array ? index.Dims : [1, 1];
        }

        int along = -1;
        int alongCount = 0;
        for (int d = 0; d < targetDims.Length; d++)
        {
            if (targetDims[d] != 1)
            {
                along = d;
                alongCount++;
            }
        }

        int indexSpread = 0;
        foreach (int d in indexDims)
        {
            indexSpread += d != 1 ? 1 : 0;
        }

        if (alongCount == 1 && indexSpread <= 1)
        {
            var shape = new int[Math.Max(2, targetDims.Length)];
            Array.Fill(shape, 1);
            shape[along] = count;
            return shape;
        }

        return indexDims;
    }

    /// <summary>
    /// The numeric engine's and a cell's linear pick in MATLAB code, put in R2025b's shape where the two-dimensional
    /// rule it was gathered by differs (open item 384, ADR 0417): a scalar's picks take the subscript's shape
    /// (<c>x([1; 1])</c> is 2-by-1, <c>x(zeros(0, 1))</c> 0-by-1), a lone <c>false</c> picks a 0-by-0, and an N-D
    /// subscript or an N-D array with one dimension that is not 1 keep their pages (<c>m(ones(1, 1, 2))</c> is
    /// 1-by-1-by-2, <c>zeros(1, 1, 2)</c>'s <c>(1:0)</c> 1-by-1-by-0). Every other pick keeps the shape it had. An
    /// empty pick out of a boxed logical array is a logical empty, as the packed lane's is.
    /// </summary>
    private JgsValue MatlabLinearPickShape(JgsValue result, JgsValue target, JgsValue index)
    {
        if (!Dialect.IsMatlab || result.Type is not (JgsType.Array or JgsType.Cell))
        {
            return result;
        }

        int count = result.ArrayLength;
        if (count == 0 && result.Type == JgsType.Array && !result.IsPacked && result.PackedKind != JgsPackedKind.Bool
            && target.Type == JgsType.Array && !target.IsPacked && JgsBuiltins.IsLogicalValue(target))
        {
            int[] emptyDims = result.Dims;
            result = JgsValue.Shaped([], 0, 0, JgsPackedKind.Bool);
            result.ReshapeDims(emptyDims);
        }

        if (count == 1)
        {
            return result;
        }

        bool shaped = target.Type is JgsType.Array or JgsType.Cell;
        bool indexArray = index.Type == JgsType.Array;
        bool loneMask = indexArray ? index.ArrayLength == 1 && JgsBuiltins.IsLogicalValue(index) : index.Type == JgsType.Bool;
        bool scalarTarget = !shaped || (!target.IsNd && target.Rows == 1 && target.Cols == 1);
        bool pages = (shaped && target.IsNd) || (indexArray && index.IsNd);
        if (!scalarTarget && !loneMask && !pages)
        {
            return result;
        }

        int[] targetDims = shaped ? target.Dims : [1, 1];
        int[] shape = LinearPickShape(targetDims, index, count);
        int[] now = result.Dims;
        if (!shape.AsSpan().SequenceEqual(now))
        {
            result.ReshapeDims(shape);
        }

        return result;
    }
}
