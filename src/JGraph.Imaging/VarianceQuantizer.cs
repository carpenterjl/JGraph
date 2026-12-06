namespace JGraph.Imaging;

/// <summary>
/// Minimum variance colour quantization: Xiaolin Wu's quantizer (Graphics Gems II, "Efficient
/// Statistical Computations for Optimal Color Quantization"), which is what R2025b's compiled
/// <c>matlab.images.internal.cq</c> answers for <c>rgb2ind(RGB, n)</c> (open item 363, ADR 0400; every
/// box, colour and index of the fixture's cuts matches).
/// </summary>
/// <remarks>
/// The colours are counted in a 33-by-33-by-33 histogram of their top five bits a channel, with the
/// moments summed into cumulative tables. The box of all colours is cut in two along the channel and
/// at the plane that most reduces the summed squared error, then the box with the largest variance is
/// cut, until there are <c>n</c> boxes or no box can be cut (a box of one cell, or one whose variance is
/// zero). A box's colour is its pixels' mean in eight-bit levels, truncated (integer division), and a
/// pixel's index is its cell's box, in the order the boxes were made. The squared moments, the
/// variances and the cut scores are single precision, as Wu's code and cq keep them: in double, a
/// 300-colour cut of the fixture's 24-by-30 picture places two boxes differently from R2025b.
/// </remarks>
public static class VarianceQuantizer
{
    private const int Side = 33;

    private sealed class Box
    {
        public int R0;
        public int R1 = 32;
        public int G0;
        public int G1 = 32;
        public int B0;
        public int B1 = 32;
        public int Volume;
    }

    private enum Axis
    {
        Red,
        Green,
        Blue,
    }

    /// <summary>
    /// Cuts the colours of <paramref name="red"/>, <paramref name="green"/> and <paramref name="blue"/>
    /// (one entry a pixel, eight-bit levels) into at most <paramref name="colors"/> boxes.
    /// </summary>
    /// <returns>
    /// Each box's colour (eight-bit levels, one row a box) and each pixel's zero-based box, in the
    /// pixels' order. Fewer boxes than asked for when the colours cannot be cut further.
    /// </returns>
    public static (int[,] Map, int[] Indices) Quantize(byte[] red, byte[] green, byte[] blue, int colors)
    {
        ArgumentNullException.ThrowIfNull(red);
        ArgumentNullException.ThrowIfNull(green);
        ArgumentNullException.ThrowIfNull(blue);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(colors);
        int count = red.Length;
        int cells = Side * Side * Side;
        var weight = new long[cells];
        var momentR = new long[cells];
        var momentG = new long[cells];
        var momentB = new long[cells];
        var moment2 = new float[cells];
        var cellOf = new int[count];
        for (int p = 0; p < count; p++)
        {
            int r = red[p], g = green[p], b = blue[p];
            int at = Index((r >> 3) + 1, (g >> 3) + 1, (b >> 3) + 1);
            cellOf[p] = at;
            weight[at]++;
            momentR[at] += r;
            momentG[at] += g;
            momentB[at] += b;
            moment2[at] += (r * r) + (g * g) + (b * b);
        }

        Cumulate(weight, momentR, momentG, momentB, moment2);

        // Boxes are made one at a time, so a box past the cells that exist is never asked for.
        int wanted = (int)Math.Min(colors, (long)32 * 32 * 32);
        var boxes = new Box[wanted];
        for (int k = 0; k < wanted; k++)
        {
            boxes[k] = new Box();
        }

        var variance = new float[wanted];
        int next = 0;
        int made = wanted;
        for (int i = 1; i < wanted; i++)
        {
            if (Cut(boxes[next], boxes[i]))
            {
                variance[next] = boxes[next].Volume > 1 ? Variance(boxes[next]) : 0f;
                variance[i] = boxes[i].Volume > 1 ? Variance(boxes[i]) : 0f;
            }
            else
            {
                variance[next] = 0f;
                i--;
            }

            next = 0;
            float largest = variance[0];
            for (int k = 1; k <= i; k++)
            {
                if (variance[k] > largest)
                {
                    largest = variance[k];
                    next = k;
                }
            }

            if (largest <= 0f)
            {
                made = i + 1;
                break;
            }
        }

        var tag = new int[cells];
        var map = new int[made, 3];
        for (int k = 0; k < made; k++)
        {
            Box box = boxes[k];
            for (int r = box.R0 + 1; r <= box.R1; r++)
            {
                for (int g = box.G0 + 1; g <= box.G1; g++)
                {
                    for (int b = box.B0 + 1; b <= box.B1; b++)
                    {
                        tag[Index(r, g, b)] = k;
                    }
                }
            }

            long w = Volume(box, weight);
            if (w != 0)
            {
                map[k, 0] = (int)(Volume(box, momentR) / w);
                map[k, 1] = (int)(Volume(box, momentG) / w);
                map[k, 2] = (int)(Volume(box, momentB) / w);
            }
        }

        var indices = new int[count];
        for (int p = 0; p < count; p++)
        {
            indices[p] = tag[cellOf[p]];
        }

        return (map, indices);

        float Variance(Box box)
        {
            float dr = Volume(box, momentR), dg = Volume(box, momentG), db = Volume(box, momentB);
            return Volume(box, moment2) - (((dr * dr) + (dg * dg) + (db * db)) / Volume(box, weight));
        }

        bool Cut(Box first, Box second)
        {
            long wholeR = Volume(first, momentR), wholeG = Volume(first, momentG), wholeB = Volume(first, momentB);
            long wholeW = Volume(first, weight);
            (float maxR, int cutR) = Maximize(first, Axis.Red, first.R0 + 1, first.R1, wholeR, wholeG, wholeB, wholeW);
            (float maxG, int cutG) = Maximize(first, Axis.Green, first.G0 + 1, first.G1, wholeR, wholeG, wholeB, wholeW);
            (float maxB, int cutB) = Maximize(first, Axis.Blue, first.B0 + 1, first.B1, wholeR, wholeG, wholeB, wholeW);
            Axis axis;
            if (maxR >= maxG && maxR >= maxB)
            {
                axis = Axis.Red;
                if (cutR < 0)
                {
                    return false;
                }
            }
            else
            {
                axis = maxG >= maxR && maxG >= maxB ? Axis.Green : Axis.Blue;
            }

            second.R1 = first.R1;
            second.G1 = first.G1;
            second.B1 = first.B1;
            switch (axis)
            {
                case Axis.Red:
                    second.R0 = first.R1 = cutR;
                    second.G0 = first.G0;
                    second.B0 = first.B0;
                    break;
                case Axis.Green:
                    second.G0 = first.G1 = cutG;
                    second.R0 = first.R0;
                    second.B0 = first.B0;
                    break;
                default:
                    second.B0 = first.B1 = cutB;
                    second.R0 = first.R0;
                    second.G0 = first.G0;
                    break;
            }

            first.Volume = (first.R1 - first.R0) * (first.G1 - first.G0) * (first.B1 - first.B0);
            second.Volume = (second.R1 - second.R0) * (second.G1 - second.G0) * (second.B1 - second.B0);
            return true;
        }

        (float Max, int Cut) Maximize(Box box, Axis axis, int from, int to, long wholeR, long wholeG, long wholeB, long wholeW)
        {
            long baseR = Bottom(box, axis, momentR), baseG = Bottom(box, axis, momentG);
            long baseB = Bottom(box, axis, momentB), baseW = Bottom(box, axis, weight);
            float max = 0f;
            int cut = -1;
            for (int i = from; i < to; i++)
            {
                long halfR = baseR + Top(box, axis, i, momentR);
                long halfG = baseG + Top(box, axis, i, momentG);
                long halfB = baseB + Top(box, axis, i, momentB);
                long halfW = baseW + Top(box, axis, i, weight);
                if (halfW == 0)
                {
                    continue;
                }

                float score = Spread(halfR, halfG, halfB, halfW);
                halfR = wholeR - halfR;
                halfG = wholeG - halfG;
                halfB = wholeB - halfB;
                halfW = wholeW - halfW;
                if (halfW == 0)
                {
                    continue;
                }

                score += Spread(halfR, halfG, halfB, halfW);
                if (score > max)
                {
                    max = score;
                    cut = i;
                }
            }

            return (max, cut);
        }
    }

    /// <summary>A half's squared moments over its weight, in single precision as cq computes it.</summary>
    private static float Spread(long r, long g, long b, long w)
    {
        float fr = r, fg = g, fb = b;
        return ((fr * fr) + (fg * fg) + (fb * fb)) / w;
    }

    private static int Index(int r, int g, int b) => (((r * Side) + g) * Side) + b;

    /// <summary>Turns the histogram's cells into sums over every cell at or below each one.</summary>
    private static void Cumulate(long[] weight, long[] momentR, long[] momentG, long[] momentB, float[] moment2)
    {
        var area = new long[Side];
        var areaR = new long[Side];
        var areaG = new long[Side];
        var areaB = new long[Side];
        var area2 = new float[Side];
        for (int r = 1; r < Side; r++)
        {
            Array.Clear(area);
            Array.Clear(areaR);
            Array.Clear(areaG);
            Array.Clear(areaB);
            Array.Clear(area2);
            for (int g = 1; g < Side; g++)
            {
                long line = 0, lineR = 0, lineG = 0, lineB = 0;
                float line2 = 0;
                for (int b = 1; b < Side; b++)
                {
                    int at = Index(r, g, b);
                    line += weight[at];
                    lineR += momentR[at];
                    lineG += momentG[at];
                    lineB += momentB[at];
                    line2 += moment2[at];
                    area[b] += line;
                    areaR[b] += lineR;
                    areaG[b] += lineG;
                    areaB[b] += lineB;
                    area2[b] += line2;
                    int below = Index(r - 1, g, b);
                    weight[at] = weight[below] + area[b];
                    momentR[at] = momentR[below] + areaR[b];
                    momentG[at] = momentG[below] + areaG[b];
                    momentB[at] = momentB[below] + areaB[b];
                    moment2[at] = moment2[below] + area2[b];
                }
            }
        }
    }

    private static long Volume(Box c, long[] m) =>
        m[Index(c.R1, c.G1, c.B1)] - m[Index(c.R1, c.G1, c.B0)] - m[Index(c.R1, c.G0, c.B1)] + m[Index(c.R1, c.G0, c.B0)]
        - m[Index(c.R0, c.G1, c.B1)] + m[Index(c.R0, c.G1, c.B0)] + m[Index(c.R0, c.G0, c.B1)] - m[Index(c.R0, c.G0, c.B0)];

    private static float Volume(Box c, float[] m) =>
        m[Index(c.R1, c.G1, c.B1)] - m[Index(c.R1, c.G1, c.B0)] - m[Index(c.R1, c.G0, c.B1)] + m[Index(c.R1, c.G0, c.B0)]
        - m[Index(c.R0, c.G1, c.B1)] + m[Index(c.R0, c.G1, c.B0)] + m[Index(c.R0, c.G0, c.B1)] - m[Index(c.R0, c.G0, c.B0)];

    private static long Bottom(Box c, Axis axis, long[] m) => axis switch
    {
        Axis.Red => -m[Index(c.R0, c.G1, c.B1)] + m[Index(c.R0, c.G1, c.B0)] + m[Index(c.R0, c.G0, c.B1)] - m[Index(c.R0, c.G0, c.B0)],
        Axis.Green => -m[Index(c.R1, c.G0, c.B1)] + m[Index(c.R1, c.G0, c.B0)] + m[Index(c.R0, c.G0, c.B1)] - m[Index(c.R0, c.G0, c.B0)],
        _ => -m[Index(c.R1, c.G1, c.B0)] + m[Index(c.R1, c.G0, c.B0)] + m[Index(c.R0, c.G1, c.B0)] - m[Index(c.R0, c.G0, c.B0)],
    };

    private static long Top(Box c, Axis axis, int plane, long[] m) => axis switch
    {
        Axis.Red => m[Index(plane, c.G1, c.B1)] - m[Index(plane, c.G1, c.B0)] - m[Index(plane, c.G0, c.B1)] + m[Index(plane, c.G0, c.B0)],
        Axis.Green => m[Index(c.R1, plane, c.B1)] - m[Index(c.R1, plane, c.B0)] - m[Index(c.R0, plane, c.B1)] + m[Index(c.R0, plane, c.B0)],
        _ => m[Index(c.R1, c.G1, plane)] - m[Index(c.R1, c.G0, plane)] - m[Index(c.R0, c.G1, plane)] + m[Index(c.R0, c.G0, plane)],
    };
}
