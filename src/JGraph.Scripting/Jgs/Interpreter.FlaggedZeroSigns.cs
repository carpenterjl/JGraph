using System.Numerics;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The elementwise product and quotient of an operand that holds a flagged value with a -0
/// imaginary part (open item 358, ADR 0390).
/// </summary>
/// <remarks>
/// A flagged array (every imaginary part zero, isreal false; ADR 0364) keeps the sign of each zero
/// imaginary part in its plane (ADR 0386), but the boxed element road of <see cref="NumericBinary"/>
/// and <see cref="JgsBroadcast.Map"/> reads an element through <see cref="JgsValue.ComplexNum"/>,
/// which normalizes a zero imaginary part to a real number, so <c>complex(1, -0) * complex(-0, -1)</c>
/// was formed from <c>1 + 0i</c>. Measured in R2025b 25.2 (lane 9E's probe_mul: 5,184 products and
/// 5,184 quotients over parts {0, -0, 1, -1, Inf, -Inf, NaN, 2}, flagged -0 included, and the
/// scalar, array, expanded and function spellings): the factor's -0 joins the kernels
/// (<see cref="JgsBuiltins.MultiplyMatlab"/>, <see cref="JgsBuiltins.DivideMatlab"/>), which were
/// already right; two elements with no imaginary part are the real product or quotient, as on the
/// boxed road. Only an operand that actually holds a -0 imaginary part takes this road, so every
/// other operation keeps its own.
/// </remarks>
internal sealed partial class Interpreter
{
    /// <summary>
    /// <c>.*</c> or <c>./</c> (and their scalar <c>*</c> and <c>/</c> forms) with a flagged operand
    /// holding a -0 imaginary part, formed from the planes with implicit expansion; false hands the
    /// pair on unchanged.
    /// </summary>
    private static bool TryFlaggedNegativeZeroBinary(TokenType op, JgsValue left, JgsValue right, out JgsValue result)
    {
        result = JgsValue.Null;
        if (op is not (TokenType.Star or TokenType.Slash)
            || !(HoldsNegativeZeroImaginary(left) || HoldsNegativeZeroImaginary(right))
            || !IsPlanarReadable(left) || !IsPlanarReadable(right))
        {
            return false;
        }

        int[] dimsLeft = left.Type == JgsType.Array ? JgsMatrix.DimsOf(left) : [1, 1];
        int[] dimsRight = right.Type == JgsType.Array ? JgsMatrix.DimsOf(right) : [1, 1];
        int rank = Math.Max(dimsLeft.Length, dimsRight.Length);
        var outDims = new int[rank];
        var strideLeft = new long[rank];
        var strideRight = new long[rank];
        long runLeft = 1, runRight = 1, total = 1;
        for (int d = 0; d < rank; d++)
        {
            int l = d < dimsLeft.Length ? dimsLeft[d] : 1;
            int r = d < dimsRight.Length ? dimsRight[d] : 1;
            if (l != r && l != 1 && r != 1)
            {
                return false; // the size refusal is the ordinary road's to word
            }

            outDims[d] = l == 1 ? r : l;
            strideLeft[d] = l == 1 ? 0 : runLeft;
            strideRight[d] = r == 1 ? 0 : runRight;
            runLeft *= l;
            runRight *= r;
            total *= outDims[d];
        }

        bool multiply = op == TokenType.Star;
        var elements = new JgsValue[total];
        var counter = new int[rank];
        for (long n = 0; n < total; n++)
        {
            long slotLeft = 0, slotRight = 0;
            for (int d = 0; d < rank; d++)
            {
                slotLeft += counter[d] * strideLeft[d];
                slotRight += counter[d] * strideRight[d];
            }

            Complex a = PlanarElement(left, (int)slotLeft);
            Complex b = PlanarElement(right, (int)slotRight);
            elements[n] = a.Imaginary == 0 && b.Imaginary == 0
                ? JgsValue.Number(multiply ? a.Real * b.Real : a.Real / b.Real)
                : JgsValue.ComplexNum(multiply ? JgsBuiltins.MultiplyMatlab(a, b) : JgsBuiltins.DivideMatlab(a, b));
            for (int d = 0; d < rank; d++)
            {
                if (++counter[d] < outDims[d])
                {
                    break;
                }

                counter[d] = 0;
            }
        }

        if (total == 1 && left.Type != JgsType.Array && right.Type != JgsType.Array)
        {
            result = elements[0];
            return true;
        }

        result = JgsMatrix.FromElements(elements, 1, elements.Length);
        result.ReshapeDims(outDims);
        return true;
    }

    /// <summary>Whether a value is a flagged planar array with at least one -0 imaginary part.</summary>
    private static bool HoldsNegativeZeroImaginary(JgsValue value)
    {
        if (value.Type != JgsType.Array || !value.IsPackedComplex || !value.AsPackedComplex.PreserveComplex)
        {
            return false;
        }

        foreach (double im in value.AsPackedComplex.Im.AsSpan())
        {
            if (im == 0 && double.IsNegative(im))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether every element of a value reads as a number: a scalar, a planar array, or an array of numbers.</summary>
    private static bool IsPlanarReadable(JgsValue value)
    {
        if (value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex)
        {
            return true;
        }

        if (value.Type != JgsType.Array || value.IsStringArray || value.IsTime || JgsMatrix.IsNested(value))
        {
            return false;
        }

        if (value.IsPackedComplex || value.IsPacked)
        {
            return true;
        }

        for (int i = 0; i < value.ArrayLength; i++)
        {
            if (value.ElementAt(i).Type is not (JgsType.Number or JgsType.Bool or JgsType.Complex))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The k-th element as a complex number, a planar array's zero signs kept.</summary>
    private static Complex PlanarElement(JgsValue value, int k)
    {
        if (value.Type != JgsType.Array)
        {
            return value.AsComplex;
        }

        if (value.IsPackedComplex)
        {
            JgsPackedComplex planes = value.AsPackedComplex;
            return new Complex(planes.Re.AsSpan()[k], planes.Im.AsSpan()[k]);
        }

        return value.ElementAt(k).AsComplex;
    }
}
