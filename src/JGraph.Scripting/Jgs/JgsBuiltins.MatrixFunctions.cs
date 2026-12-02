using System.Numerics;
using JGraph.Numerics.LinearAlgebra;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The matrix-function builtins the stress tests asked for (M42): <c>hilb</c>, <c>polyval</c>,
/// <c>peaks</c>, <c>cond</c>, and the complex LU behind complex <c>det</c>/<c>inv</c>.
/// <c>sqrtm</c> and <c>logm</c> were here as iterations over the full matrix until the every-row
/// plan's I4 (ADR 0329); they are registered beside <c>funm</c> now, over the Schur form.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>Registers the matrix-function builtins into <paramref name="env"/>.</summary>
    private static void RegisterMatrixFunctionBuiltins(JgsEnvironment env)
    {
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body,
            Func<IReadOnlyList<JgsValue>, int, int, int, JgsValue[]>? multi = null) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { MultiOutput = multi, KnowsWhenDiscarded = name is "peaks" or "membrane" }));

        Define("membrane", Membrane, (args, wanted, line, col) =>
        {
            if (wanted > 1) throw new JgsRuntimeException(line, col, "membrane returns one output.");
            JgsValue result = Membrane(args, line, col);
            if (wanted != 0) return [result];
            double[,] z = Matrix("membrane", [result], 0, line, col);
            int count = z.GetLength(0);
            var x = new double[count, count];
            var y = new double[count, count];
            for (int r = 0; r < count; r++)
                for (int c = 0; c < count; c++)
                {
                    x[r, c] = -1 + 2.0 * c / (count - 1);
                    y[r, c] = -1 + 2.0 * r / (count - 1);
                }
            JGraph.Api.JG.Surf(x, y, z);
            JGraph.Api.JG.Colormap("cool");
            return [];
        });

        Define("hilb", (args, line, col) =>
        {
            Arity("hilb", args, 1, line, col);
            int n = Count("hilb", args, 0, line, col);
            return JgsMatrix.Build(n, n, static (r, c) => 1.0 / (r + c + 1));
        });

        JgsValue[] PeaksGrids(IReadOnlyList<JgsValue> args, int line, int col)
        {
            ArityRange("peaks", args, 0, 2, line, col);
            JgsValue x, y;
            if (args.Count == 2) { x = args[0]; y = args[1]; }
            else
            {
                double[] coordinates;
                if (args.Count == 1 && args[0].Type == JgsType.Array && args[0].ArrayLength != 1)
                {
                    coordinates = ToDoubles("peaks", args[0], line, col);
                }
                else
                {
                    int n = args.Count == 1 ? Count("peaks", args, 0, line, col) : 49;
                    if (n < 2) throw new JgsRuntimeException(line, col, "peaks needs a grid of at least 2 points.");
                    coordinates = Enumerable.Range(0, n).Select(i => -3.0 + 6.0 * i / (n - 1)).ToArray();
                }
                x = JgsMatrix.Build(coordinates.Length, coordinates.Length, (r,c) => coordinates[c]);
                y = JgsMatrix.Build(coordinates.Length, coordinates.Length, (r,c) => coordinates[r]);
            }
            static double Z(double x, double y) =>
                (3 * (1 - x) * (1 - x) * System.Math.Exp(-(x * x) - ((y + 1) * (y + 1))))
                - (10 * ((x / 5) - (x * x * x) - (y * y * y * y * y)) * System.Math.Exp(-(x * x) - (y * y)))
                - (System.Math.Exp(-((x + 1) * (x + 1)) - (y * y)) / 3);

            return [x, y, Zip("peaks", x, y, Z, line, col)];
        }

        Define("peaks",
            (args, line, col) => PeaksGrids(args, line, col)[2],
            (args, wanted, line, col) =>
            {
                JgsValue[] grids = PeaksGrids(args, line, col);
                if (wanted == 0)
                {
                    JgsValue x = Zip("peaks", grids[0], grids[1], (a,b) => a, line, col);
                    JgsValue y = Zip("peaks", grids[0], grids[1], (a,b) => b, line, col);
                    JGraph.Api.JG.Surf(Matrix("peaks", [x], 0, line, col), Matrix("peaks", [y], 0, line, col), Matrix("peaks", grids, 2, line, col));
                    var axes = JGraph.Api.JG.Gca();
                    axes.Title = "Peaks"; axes.PrimaryXAxis.Label = "x"; axes.ActiveYAxis.Label = "y";
                    return [];
                }
                return wanted >= 3 ? grids : wanted == 2 ? grids[..2] : [grids[2]];
            });

        // ode45 lived here from M42 to M124; it is registered with the rest of its family now
        // (JgsBuiltins.OdeFamily.cs).
        Define("cond", (args, line, col) =>
        {
            ArityRange("cond", args, 1, 2, line, col);
            double[] a = SquareColumnMajorOf("cond", args[0], out int n, line, col);
            string p = args.Count == 2
                ? args[1].Type == JgsType.String ? args[1].AsString : NormName(Num("cond", args, 1, line, col))
                : "2";

            if (p == "2")
            {
                // Only the values, never a singular vector: the 2-norm condition number is the ratio
                // of the largest to the smallest, and asking for the factors would be most of the work
                // for none of the answer.
                double[] sigma = Svd.SingularValues(a, n, n);
                if (sigma.Length == 0)
                {
                    return JgsValue.Number(double.PositiveInfinity);
                }

                double largest = sigma.Max();
                double smallest = sigma.Min();
                return JgsValue.Number(smallest == 0 ? double.PositiveInfinity : largest / smallest);
            }

            // Measured before the factorization, which overwrites the matrix it is handed. All three
            // are O(n²) against its O(n³), so taking them all costs less than deciding not to.
            double one = DenseLinalg.OneNorm(n, n, a, n);
            double infinity = RowSumNorm(a, n);
            double frobenius = EuclideanNorm(a);

            LuDecomposition lu = LuDecomposition.FactorAdopting(a, n);
            if (lu.IsSingular)
            {
                return JgsValue.Number(double.PositiveInfinity);
            }

            double[] inverse = lu.InverseColumnMajor();
            return JgsValue.Number(p switch
            {
                "1" => one * DenseLinalg.OneNorm(n, n, inverse, n),
                "Inf" or "inf" => infinity * RowSumNorm(inverse, n),
                "fro" => frobenius * EuclideanNorm(inverse),
                _ => throw new JgsRuntimeException(line, col, "cond supports p = 1, 2, Inf, or 'fro'."),
            });
        });
    }

    // --- Complex square matrices (det/inv/trace) -----------------------------------------------

    /// <summary>
    /// Complex multiplication with C99 Annex G infinity recovery: a naive IEEE product of an
    /// infinite complex and a finite nonzero one produces NaN components (Inf·0 terms), where the
    /// standard — and MATLAB — say the result is infinite. The recovery reruns the products over
    /// direction vectors and scales by infinity.
    /// </summary>
    internal static Complex MultiplyC99(Complex x, Complex y)
    {
        Complex naive = x * y;
        if (!double.IsNaN(naive.Real) || !double.IsNaN(naive.Imaginary))
        {
            return naive;
        }

        static bool Infinite(Complex v) => double.IsInfinity(v.Real) || double.IsInfinity(v.Imaginary);
        if (!Infinite(x) && !Infinite(y))
        {
            return naive; // genuine NaNs stay NaNs
        }

        double a = x.Real, b = x.Imaginary, c = y.Real, d = y.Imaginary;
        if (Infinite(x))
        {
            a = System.Math.CopySign(double.IsInfinity(a) ? 1 : 0, a);
            b = System.Math.CopySign(double.IsInfinity(b) ? 1 : 0, b);
            if (double.IsNaN(c)) { c = System.Math.CopySign(0, c); }
            if (double.IsNaN(d)) { d = System.Math.CopySign(0, d); }
        }

        if (Infinite(y))
        {
            c = System.Math.CopySign(double.IsInfinity(c) ? 1 : 0, c);
            d = System.Math.CopySign(double.IsInfinity(d) ? 1 : 0, d);
            if (double.IsNaN(a)) { a = System.Math.CopySign(0, a); }
            if (double.IsNaN(b)) { b = System.Math.CopySign(0, b); }
        }

        return new Complex(
            double.PositiveInfinity * ((a * c) - (b * d)),
            double.PositiveInfinity * ((a * d) + (b * c)));
    }

    /// <summary>
    /// An elementwise product as R2025b forms it when one factor is real (open item 325, ADR 0370):
    /// a factor with no imaginary part is a real number, whose product with a complex one is not the
    /// promoted complex product <see cref="MultiplyC99"/> forms. Two complex factors are its.
    /// </summary>
    /// <remarks>
    /// Measured over every real factor in {Inf, -Inf, NaN, 0, -0, 2} against every complex one with
    /// parts in {0, -0, 1, Inf, -Inf, NaN} (216 cases, five spellings each, all alike; lane 6C's
    /// probe 5). For a real x and a complex a+bi: no imaginary part is the real product x·a; no real
    /// part is x·b imaginary, with a real part x·a unless x·b is not finite, when it is +0
    /// (<c>Inf*1i</c> is <c>0+Infi</c>, <c>NaN*1i</c> is <c>0+NaNi</c>); otherwise each part is
    /// multiplied, and a NaN in either makes both NaN, except that a signed zero times an infinity in
    /// both parts leaves one part zero by the sign of the three factors' product
    /// (<c>0*complex(Inf, Inf)</c> is <c>0+NaNi</c>, <c>-0*complex(Inf, Inf)</c> a real NaN).
    /// </remarks>
    /// <remarks>
    /// Two complex factors (open item 341, ADR 0377; lane 7D's probe 2, 2,205 pairs with parts in
    /// {0, -0, 1, Inf, -Inf, NaN, 2}): a factor with no real part is an imaginary number yi, whose
    /// product with a+bi is y times -b+ai by the rule above (two such factors are the real -b·y,
    /// or NaN for a NaN part); otherwise a NaN part makes both parts NaN, and an infinite factor
    /// takes C99's recovery with a part that comes out zero kept zero (<c>(1+1i)*complex(Inf, Inf)</c>
    /// is <c>0+Infi</c>). A zero imaginary part's sign joins the signed-zero rule above. Every pair
    /// agrees but for the sign of a zero part in 44 of them.
    /// </remarks>
    /// <remarks>
    /// The sign of a zero part (open item 349, ADR 0386; lane 8C's probe_mul, 5,184 pairs with parts in
    /// {0, -0, 1, -1, Inf, -Inf, NaN, 2}, a real side included, every zero's sign read): two factors
    /// with no imaginary part are the real product of their real parts; two finite factors are the
    /// plain (ac - bd) + (ad + bc)i, a real factor read as x + 0i, so <c>1 * complex(-0, -1)</c> is
    /// <c>0 - 1i</c>, not <c>-0 - 1i</c>. Only a product with an infinite or NaN part, or one that
    /// overflows, takes the rules above. Every pair agrees to the zero's sign.
    /// </remarks>
    internal static Complex MultiplyMatlab(Complex x, Complex y)
    {
        if (x.Imaginary == 0 && y.Imaginary == 0)
        {
            return new Complex(x.Real * y.Real, 0);
        }

        if (double.IsFinite(x.Real) && double.IsFinite(x.Imaginary) && double.IsFinite(y.Real) && double.IsFinite(y.Imaginary))
        {
            double plainRe = (x.Real * y.Real) - (x.Imaginary * y.Imaginary);
            double plainIm = (x.Real * y.Imaginary) + (x.Imaginary * y.Real);
            if (!double.IsNaN(plainRe) && !double.IsNaN(plainIm))
            {
                return new Complex(plainRe, plainIm);
            }
        }

        if (x.Imaginary == 0 && y.Imaginary != 0)
        {
            return RealTimesComplex(x.Real, y, double.IsNegative(x.Imaginary));
        }

        if (y.Imaginary == 0 && x.Imaginary != 0)
        {
            return RealTimesComplex(y.Real, x, double.IsNegative(y.Imaginary));
        }

        if (x.Imaginary == 0 && y.Imaginary == 0)
        {
            return new Complex(x.Real * y.Real, 0);
        }

        if (x.Real == 0 && y.Real == 0)
        {
            return double.IsNaN(x.Imaginary) || double.IsNaN(y.Imaginary)
                ? new Complex(double.NaN, double.NaN)
                : new Complex(-(x.Imaginary * y.Imaginary), 0);
        }

        if (x.Real == 0)
        {
            return RealTimesComplex(x.Imaginary, new Complex(-y.Imaginary, y.Real), false);
        }

        if (y.Real == 0)
        {
            return RealTimesComplex(y.Imaginary, new Complex(-x.Imaginary, x.Real), false);
        }

        if (double.IsNaN(x.Real) || double.IsNaN(x.Imaginary) || double.IsNaN(y.Real) || double.IsNaN(y.Imaginary))
        {
            return new Complex(double.NaN, double.NaN);
        }

        Complex naive = x * y;
        if (!double.IsNaN(naive.Real) && !double.IsNaN(naive.Imaginary))
        {
            return naive;
        }

        // C99's recovery over the direction vectors, a zero part staying zero; two finite factors
        // whose product overflowed are scaled to unit size, multiplied, and scaled back, so
        // complex(1e200, 1e200)^2 is 0+Infi as R2025b has it.
        static double Box(double v) => System.Math.CopySign(double.IsInfinity(v) ? 1 : 0, v);
        double a = x.Real, b = x.Imaginary, c = y.Real, d = y.Imaginary;
        bool xInfinite = double.IsInfinity(a) || double.IsInfinity(b);
        bool yInfinite = double.IsInfinity(c) || double.IsInfinity(d);
        if (!xInfinite && !yInfinite)
        {
            double sx = System.Math.Max(System.Math.Abs(a), System.Math.Abs(b));
            double sy = System.Math.Max(System.Math.Abs(c), System.Math.Abs(d));
            (a, b, c, d) = (a / sx, b / sx, c / sy, d / sy);
            double scaledRe = (a * c) - (b * d);
            double scaledIm = (a * d) + (b * c);
            return new Complex(scaledRe == 0 ? scaledRe : scaledRe * sx * sy, scaledIm == 0 ? scaledIm : scaledIm * sx * sy);
        }

        if (xInfinite)
        {
            (a, b) = (Box(a), Box(b));
        }

        if (yInfinite)
        {
            (c, d) = (Box(c), Box(d));
        }

        double re = (a * c) - (b * d);
        double im = (a * d) + (b * c);
        return new Complex(re == 0 ? re : double.PositiveInfinity * re, im == 0 ? im : double.PositiveInfinity * im);
    }

    /// <summary>
    /// A complex quotient as R2025b forms it (open item 341, ADR 0377; lane 7D's probe 2, 2,205
    /// pairs and 1,323 with one real side): a divisor with no imaginary part divides each part,
    /// a part that is zero staying zero when the other is not (<c>1i/0</c> is <c>0+Infi</c>); a
    /// divisor with no real part is that rule over the numerator turned by -i (<c>Inf/1i</c> is
    /// <c>0-Infi</c>); anything else is Smith's quotient, with C99's recovery for an infinite side
    /// when no part is NaN (<c>(1+1i)/complex(Inf, Inf)</c> is 0). Agrees but for the sign of a
    /// zero part in some pairs.
    /// </summary>
    internal static Complex DivideMatlab(Complex x, Complex y)
    {
        static Complex ByReal(double p, double q, double d) =>
            q == 0 ? new Complex(p / d, 0)
            : p == 0 ? new Complex(0, q / d)
            : new Complex(p / d, q / d);

        if (y.Imaginary == 0)
        {
            return ByReal(x.Real, x.Imaginary, y.Real);
        }

        if (y.Real == 0)
        {
            return ByReal(x.Imaginary, -x.Real, y.Imaginary);
        }

        Complex smith = SmithMatlab(x, y);
        double a = x.Real, b = x.Imaginary, c = y.Real, d = y.Imaginary;
        if (!double.IsNaN(smith.Real) || !double.IsNaN(smith.Imaginary)
            || double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c) || double.IsNaN(d))
        {
            return smith;
        }

        static double Box(double v) => System.Math.CopySign(double.IsInfinity(v) ? 1 : 0, v);
        if ((double.IsInfinity(a) || double.IsInfinity(b)) && double.IsFinite(c) && double.IsFinite(d))
        {
            (a, b) = (Box(a), Box(b));
            return new Complex(double.PositiveInfinity * ((a * c) + (b * d)), double.PositiveInfinity * ((b * c) - (a * d)));
        }

        if ((double.IsInfinity(c) || double.IsInfinity(d)) && double.IsFinite(a) && double.IsFinite(b))
        {
            (c, d) = (Box(c), Box(d));
            return new Complex(0.0 * ((a * c) + (b * d)), 0.0 * ((b * c) - (a * d)));
        }

        return smith;
    }

    /// <summary>
    /// Smith's quotient as R2025b forms it (open item 358, ADR 0390; lane 9E's probe_mul and
    /// probe_divbits): the d/c branch when <c>|c| &gt; |d|</c>, the c/d branch when
    /// <c>|c| &lt; |d|</c>, and a tie <c>|c| == |d|</c> as <c>(a·s + b·t) / |c|</c>,
    /// <c>(b·s - a·t) / |c|</c> with <c>s, t = ±0.5</c> by the signs of c and d. .NET's quotient sent
    /// a tie down the c/d branch, so <c>(1+1i)/(1-1i)</c> and <c>0/(-1+1i)</c> had a -0 real part.
    /// Every bit of 400 random quotients and every zero's sign of the finite ones over
    /// {0, -0, 1, -1, 2} agree.
    /// </summary>
    private static Complex SmithMatlab(Complex x, Complex y)
    {
        double a = x.Real, b = x.Imaginary, c = y.Real, d = y.Imaginary;
        double magnitudeRe = System.Math.Abs(c);
        double magnitudeIm = System.Math.Abs(d);
        if (magnitudeRe > magnitudeIm)
        {
            double s = d / c;
            double den = c + (s * d);
            return new Complex((a + (s * b)) / den, (b - (s * a)) / den);
        }

        if (magnitudeRe == magnitudeIm)
        {
            double s = c > 0 ? 0.5 : -0.5;
            double t = d > 0 ? 0.5 : -0.5;
            return new Complex(((a * s) + (b * t)) / magnitudeRe, ((b * s) - (a * t)) / magnitudeRe);
        }

        double r = c / d;
        double denominator = d + (r * c);
        return new Complex(((r * a) + b) / denominator, ((r * b) - a) / denominator);
    }

    /// <summary>A real number times a complex one with a non-zero imaginary part, as <see cref="MultiplyMatlab"/> describes.</summary>
    /// <param name="x">The real factor.</param>
    /// <param name="z">The complex factor.</param>
    /// <param name="negativeZeroImaginary">Whether the real factor is a complex number whose zero imaginary part is -0.</param>
    private static Complex RealTimesComplex(double x, Complex z, bool negativeZeroImaginary)
    {
        double a = z.Real;
        double b = z.Imaginary;
        if (a == 0)
        {
            double imaginary = x * b;
            return new Complex(double.IsFinite(imaginary) ? x * a : 0.0, imaginary);
        }

        double re = x * a;
        double im = x * b;
        if (!double.IsNaN(re) && !double.IsNaN(im))
        {
            return new Complex(re, im);
        }

        if (x == 0 && double.IsInfinity(a) && double.IsInfinity(b))
        {
            bool negative = double.IsNegative(x) ^ (a < 0) ^ (b < 0) ^ negativeZeroImaginary;
            return negative ? new Complex(double.NaN, 0) : new Complex(0, double.NaN);
        }

        return new Complex(double.NaN, double.NaN);
    }

    /// <summary>
    /// The matrix product when either operand holds complex elements — a boxed gather multiply
    /// with the same single-flip vector leniency the real path applies.
    /// </summary>
    internal static JgsValue ComplexMatrixProduct(JgsValue left, JgsValue right, int line, int col)
    {
        Complex[,] a = ComplexRectOf("'*'", left, line, col);
        Complex[,] b = ComplexRectOf("'*'", right, line, col);
        static Complex[,] Flip(Complex[,] m)
        {
            var t = new Complex[m.GetLength(1), m.GetLength(0)];
            for (int r = 0; r < m.GetLength(0); r++)
            {
                for (int c = 0; c < m.GetLength(1); c++)
                {
                    t[c, r] = m[r, c];
                }
            }

            return t;
        }

        if (a.GetLength(1) != b.GetLength(0))
        {
            bool rightIsVector = b.GetLength(0) == 1 || b.GetLength(1) == 1;
            bool leftIsVector = a.GetLength(0) == 1 || a.GetLength(1) == 1;
            if (rightIsVector)
            {
                b = Flip(b);
            }
            else if (leftIsVector)
            {
                a = Flip(a);
            }
        }

        if (a.GetLength(1) != b.GetLength(0))
        {
            throw new JgsRuntimeException(line, col,
                $"'*' needs inner dimensions to agree: the left has {a.GetLength(1)} columns and the right has {b.GetLength(0)} rows.");
        }

        int rows = a.GetLength(0);
        int cols = b.GetLength(1);
        Complex[,] product = JgsRunningDialect.ThreadIsMatlab && (HoldsNonFinite(a) || HoldsNonFinite(b))
            ? NonFiniteComplexProduct(a, b, !HasComplexElements(left), !HasComplexElements(right))
            : ComplexLinear.Multiply(a, b);

        // Every element boxes as a complex, real-valued sums included — the convention this
        // product has always had, as distinct from FromComplexRect's demotion to plain numbers.
        var elements = new JgsValue[rows * cols];
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                elements[(c * rows) + r] = JgsValue.ComplexNum(product[r, c]);
            }
        }

        return rows == 1 && cols == 1 ? elements[0] : JgsValue.Shaped(elements, rows, cols);
    }

    private static bool HoldsNonFinite(Complex[,] m)
    {
        foreach (Complex z in m)
        {
            if (!double.IsFinite(z.Real) || !double.IsFinite(z.Imaginary))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A matrix product with an Inf or NaN in it, as R2025b forms it (open item 341, ADR 0377): a real
    /// side multiplies each plane of the complex one as a real product, so <c>[Inf 1] * [1i; 1]</c> is
    /// <c>NaN+Infi</c> and <c>[1 1] * [complex(0, Inf); 1]</c> is <c>1+Infi</c>; two complex sides sum
    /// the plain complex products term by term. Each sum runs in order and multiplies every term,
    /// zeros included, so no backend's scaling by alpha or skipping of zeros changes an Inf or a NaN.
    /// </summary>
    private static Complex[,] NonFiniteComplexProduct(Complex[,] a, Complex[,] b, bool leftReal, bool rightReal)
    {
        int m = a.GetLength(0);
        int inner = a.GetLength(1);
        int n = b.GetLength(1);
        var product = new Complex[m, n];
        for (int r = 0; r < m; r++)
        {
            for (int c = 0; c < n; c++)
            {
                double re = 0;
                double im = 0;
                for (int k = 0; k < inner; k++)
                {
                    Complex x = a[r, k];
                    Complex y = b[k, c];
                    if (leftReal)
                    {
                        re += x.Real * y.Real;
                        im += x.Real * y.Imaginary;
                    }
                    else if (rightReal)
                    {
                        re += x.Real * y.Real;
                        im += x.Imaginary * y.Real;
                    }
                    else
                    {
                        re += (x.Real * y.Real) - (x.Imaginary * y.Imaginary);
                        im += (x.Real * y.Imaginary) + (x.Imaginary * y.Real);
                    }
                }

                product[r, c] = new Complex(re, im);
            }
        }

        return product;
    }

    /// <summary>
    /// MATLAB's words when <c>^</c> is handed a pair of shapes it cannot read as a base and an
    /// exponent — neither operand scalar, or a matrix that is not square.
    /// </summary>
    internal const string MPowerShapeRefusal =
        "Incorrect dimensions for raising a matrix to a power. Check that the matrix is square and "
        + "the power is a scalar. To operate on each element of the matrix individually, use POWER "
        + "(.^) for elementwise power.";

    /// <summary>
    /// MATLAB's words when <c>^</c> is handed an operand with more than two dimensions. It is a
    /// separate sentence from <see cref="MPowerShapeRefusal"/> there, and measured to be: an N-D
    /// array is refused for having pages rather than for the shape of any one of them.
    /// </summary>
    internal const string MPowerDimensionRefusal =
        "Arguments must be 2-D. To operate on each element of the matrix individually, use POWER "
        + "(.^) for elementwise power.";

    /// <summary>
    /// MATLAB's words when <c>^</c> is handed an integer class it will not work in. Integer
    /// <c>mpower</c> is defined only when both operands are scalar, whatever the shapes otherwise
    /// are, and this refusal is measured to come before the one about combining classes.
    /// </summary>
    internal const string MPowerIntegerRefusal =
        "MPOWER (^) is not fully supported for integer classes. Both arguments must be scalar. To "
        + "operate on each element of the matrix individually, use POWER (.^) for elementwise power.";

    /// <summary>
    /// <c>s ^ A</c>: a scalar raised to a square matrix, which is the matrix function
    /// <c>f(x) = s^x</c> and not the elementwise power this used to answer (M142).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The mirror case, <c>A ^ p</c>, has been the repeated product since the beginning; this is
    /// the other half of <c>mpower</c>, and until M142 it fell through to <c>.^</c> and answered
    /// <c>[2 4; 8 16]</c> for <c>2 ^ [1 2; 3 4]</c> — a wrong number rather than a refusal, which
    /// is the worst kind of divergence to leave standing.
    /// </para>
    /// <para>
    /// An integer class is refused before this is reached, by the operator itself, because the
    /// refusal covers <c>A ^ p</c> just as much and MATLAB puts it ahead of every other complaint
    /// the pair could draw.
    /// </para>
    /// </remarks>
    internal static JgsValue ScalarMatrixPower(JgsValue scalar, JgsValue matrix, int line, int col)
    {
        if (JgsMatrix.DimsOf(matrix).Length > 2)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:mpower:inputsMustBe2D", MPowerDimensionRefusal);
        }

        int rows = JgsMatrix.RowCount(matrix);
        int cols = JgsMatrix.ColCount(matrix);
        if (rows != cols)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:mpower:notScalarAndSquareMatrix", MPowerShapeRefusal);
        }

        if (rows == 0)
        {
            return JgsMatrix.BuildValues(0, 0, static (r, c) => JgsValue.Number(0));
        }

        Complex baseValue = ComplexRectOf("'^'", scalar, line, col)[0, 0];
        try
        {
            return FromComplexRect(MatrixFunction.ScalarPower(
                baseValue, ComplexSquareOf("'^'", matrix, line, col), MatlabPower));
        }
        catch (InvalidOperationException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }
    }

    /// <summary>
    /// <c>A ^ p</c> for a square matrix where the real repeated product does not serve: a power that
    /// is not a finite real whole number, which R2025b's mpower.m takes through the eigenvalues or
    /// the Schur–Padé algorithm, or a whole power of a complex matrix, which it takes by repeated
    /// squaring (open item 321, ADR 0365). The shape has been checked by the caller.
    /// </summary>
    internal static JgsValue MatrixScalarPower(JgsValue matrix, Complex exponent, bool wholePower, int line, int col)
    {
        if (JgsMatrix.RowCount(matrix) == 0)
        {
            return JgsMatrix.BuildValues(0, 0, static (r, c) => JgsValue.Number(0));
        }

        Complex[,] a = ComplexSquareOf("'^'", matrix, line, col);
        try
        {
            return FromComplexRect(wholePower
                ? FractionalMatrixPower.IntegerPower(a, exponent.Real)
                : FractionalMatrixPower.Evaluate(a, exponent, real: !HasComplexElements(matrix)));
        }
        catch (InvalidOperationException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }
    }

    /// <summary>
    /// One scalar raised to another under MATLAB's own domain rule, which is the rule <c>.^</c>
    /// already follows: a negative base with a whole exponent stays real, and everything else that
    /// leaves the reals answers a complex number rather than <c>Math.Pow</c>'s NaN.
    /// </summary>
    /// <remarks>
    /// Staying on <see cref="System.Math.Pow"/> where the answer is real is what makes
    /// <c>2 ^ [1 0; 0 3]</c> exactly <c>[2 0; 0 8]</c>: <c>Complex.Pow</c> would route the
    /// same question through <c>exp(λ·log(s))</c> and land a few ulps away.
    /// </remarks>
    private static Complex MatlabPower(Complex baseValue, Complex exponent) =>
        baseValue.Imaginary == 0 && exponent.Imaginary == 0
        && PowerStaysReal(baseValue.Real, exponent.Real)
            ? new Complex(System.Math.Pow(baseValue.Real, exponent.Real), 0)
            : Complex.Pow(baseValue, exponent);

    /// <summary>
    /// The matrix division when either operand holds complex elements — MATLAB's <c>A\B</c> (and
    /// <c>A/B</c>, which arrives as the transposed problem). A square system is solved outright; a
    /// rectangular one takes the same basic least-squares solution the real path takes, reporting
    /// the rank it settled on so the caller can say so when it fell short.
    /// </summary>
    internal static JgsValue ComplexMatrixSolve(JgsValue coefficients, JgsValue rhs, bool divide, int line, int col) =>
        ComplexMatrixSolve(coefficients, rhs, divide, line, col, out _, out _, out _, out _, out _);

    /// <inheritdoc cref="ComplexMatrixSolve(JgsValue, JgsValue, bool, int, int)"/>
    /// <remarks>
    /// A square system answers where it is singular, and reports how well it went in
    /// <paramref name="condition"/> and <paramref name="rcond"/> for the caller to warn with, as the
    /// real square solve does (open item 321, ADR 0365).
    /// </remarks>
    internal static JgsValue ComplexMatrixSolve(JgsValue coefficients, JgsValue rhs, bool divide, int line, int col,
        out int rank, out int limit, out double tolerance, out SquareCondition condition, out double rcond)
    {
        condition = SquareCondition.Fine;
        rcond = double.PositiveInfinity;
        string name = divide ? "'/'" : "'\\'";
        Complex[,] a = ComplexRectOf(name, coefficients, line, col);
        Complex[,] b = ComplexRectOf(name, rhs, line, col);

        if (divide)
        {
            // X·B = A is Bᵀ·Xᵀ = Aᵀ — the plain transpose, not the conjugate one.
            a = TransposePlain(a);
            b = TransposePlain(b);
        }
        else if (b.GetLength(0) == 1 && a.GetLength(0) > 1 && !IsMatrixValue(rhs))
        {
            // A vector right-hand side is a column, exactly as the real path reads one.
            b = TransposePlain(b);
        }

        int rows = a.GetLength(0);
        int cols = a.GetLength(1);
        if (b.GetLength(0) != rows)
        {
            throw new JgsRuntimeException(line, col,
                "Matrix dimensions do not agree for the division: the right-hand side must have as many rows as the matrix.");
        }

        limit = System.Math.Min(rows, cols);
        Complex[,] solution;
        if (rows == cols)
        {
            // R2025b warns and answers a singular complex system as it does a real one (measured).
            // A real matrix with a complex right-hand side is two real systems there, one for each
            // part, so its Inf and NaN are the real substitutions' ([1 2; 0 0] \ [1i; 2] is
            // [-Inf + NaN·i; Inf + NaN·i], where one complex solve would give NaN + NaN·i above).
            bool single = coefficients.NumericClass == JgsNumericClass.Single || rhs.NumericClass == JgsNumericClass.Single;
            bool diagonalAsUpper = divide && JgsRunningDialect.ThreadIsMatlab; // open item 341, ADR 0377
            condition = HasComplexElements(coefficients)
                ? ComplexSquareSystems.Solve(a, b, single, out solution, out rcond, diagonalAsUpper)
                : SolveRealByParts(a, b, single, out solution, out rcond, diagonalAsUpper);
            rank = cols;
            tolerance = 0.0;
        }
        else
        {
            // A rectangular complex system takes the basic solution, exactly as a real one does
            // (M140). The pivoted factorization was already in the numerics layer; refusing the
            // shape was never an answer MATLAB gives.
            //
            // The rank tolerance is ten times looser here than on the real path, which is measured
            // rather than reasoned about: `[1+1i 2 3; 2+2i 4 6] \ [1; 2]` warns at 4.468561e-14 in
            // R2025b where the same shape in reals warns at 4.468561e-15, and the factor holds
            // across every complex shape probed. The leading entry of a pivoted factorization is
            // the largest column norm, so the cut is known before the factorization runs.
            double cut = 10.0 * System.Math.Max(rows, cols) * DoubleSpacing * LargestColumnNorm(a);
            solution = HouseholderQr.BasicSolution(a, b, cut, out rank, out tolerance);
        }

        return FromComplexRect(divide ? TransposePlain(solution) : solution);
    }

    /// <summary>
    /// A real square matrix against a complex right-hand side: the real parts and the imaginary
    /// parts side by side as one real system, so the matrix is factored once.
    /// </summary>
    private static SquareCondition SolveRealByParts(Complex[,] a, Complex[,] b, bool single,
        out Complex[,] solution, out double rcond, bool diagonalAsUpper = false)
    {
        int n = a.GetLength(0);
        int nrhs = b.GetLength(1);
        var flat = new double[(long)n * n];
        for (int c = 0; c < n; c++)
        {
            for (int r = 0; r < n; r++)
            {
                flat[((long)c * n) + r] = a[r, c].Real;
            }
        }

        var parts = new double[(long)n * nrhs * 2];
        for (int c = 0; c < nrhs; c++)
        {
            for (int r = 0; r < n; r++)
            {
                parts[((long)c * n) + r] = b[r, c].Real;
                parts[((long)(nrhs + c) * n) + r] = b[r, c].Imaginary;
            }
        }

        SquareCondition condition = SquareSystems.Solve(flat, n, parts, nrhs * 2, out rcond, single, diagonalAsUpper);
        solution = new Complex[n, nrhs];
        for (int c = 0; c < nrhs; c++)
        {
            for (int r = 0; r < n; r++)
            {
                solution[r, c] = new Complex(parts[((long)c * n) + r], parts[((long)(nrhs + c) * n) + r]);
            }
        }

        return condition;
    }

    /// <summary>
    /// The largest column length, which is what column pivoting puts in the leading diagonal entry
    /// of R — so a rank tolerance can be found from the matrix itself, before any factoring.
    /// </summary>
    private static double LargestColumnNorm(Complex[,] a)
    {
        double largest = 0.0;
        for (int c = 0; c < a.GetLength(1); c++)
        {
            double sum = 0.0;
            for (int r = 0; r < a.GetLength(0); r++)
            {
                Complex entry = a[r, c];
                sum += (entry.Real * entry.Real) + (entry.Imaginary * entry.Imaginary);
            }

            largest = System.Math.Max(largest, System.Math.Sqrt(sum));
        }

        return largest;
    }

    private static Complex[,] TransposePlain(Complex[,] m)
    {
        var t = new Complex[m.GetLength(1), m.GetLength(0)];
        for (int r = 0; r < m.GetLength(0); r++)
        {
            for (int c = 0; c < m.GetLength(1); c++)
            {
                t[c, r] = m[r, c];
            }
        }

        return t;
    }

    /// <summary>A rectangular complex matrix read through <see cref="JgsMatrix"/> (numbers read as re+0i).</summary>
    private static Complex[,] ComplexRectOf(string name, JgsValue value, int line, int col)
    {
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return new Complex[1, 1] { { new Complex(value.AsNumber, 0) } };
        }

        if (value.Type == JgsType.Complex)
        {
            return new Complex[1, 1] { { value.AsComplex } };
        }

        int rows = JgsMatrix.RowCount(value);
        int cols = JgsMatrix.ColCount(value);
        var a = new Complex[rows, cols];
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                JgsValue element = JgsMatrix.At(value, r, c);
                a[r, c] = element.Type switch
                {
                    JgsType.Number or JgsType.Bool => new Complex(element.AsNumber, 0),
                    JgsType.Complex => element.AsComplex,
                    _ => throw new JgsRuntimeException(line, col,
                        $"{name} needs numbers, but element ({r}, {c}) was a {element.TypeName}."),
                };
            }
        }

        return a;
    }

    /// <summary>Whether any element of an array value is complex (a packed complex array always is).</summary>
    internal static bool HasComplexElements(JgsValue value)
    {
        if (value.Type == JgsType.Complex)
        {
            return true;
        }

        if (value.Type != JgsType.Array)
        {
            return false;
        }

        if (value.IsPackedComplex)
        {
            return true;
        }

        if (value.IsPacked)
        {
            return false;
        }

        foreach (JgsValue element in value.BoxedElements())
        {
            if (element.Type == JgsType.Complex || (element.Type == JgsType.Array && HasComplexElements(element)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A square complex matrix read through <see cref="JgsMatrix"/> (numbers read as re+0i).</summary>
    private static Complex[,] ComplexSquareOf(string name, JgsValue value, int line, int col)
    {
        int rows = JgsMatrix.RowCount(value);
        int cols = JgsMatrix.ColCount(value);
        if (value.Type != JgsType.Array || rows != cols)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs a square matrix, but got {rows}x{cols}.");
        }

        var a = new Complex[rows, cols];
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                JgsValue element = JgsMatrix.At(value, r, c);
                a[r, c] = element.Type switch
                {
                    JgsType.Number or JgsType.Bool => new Complex(element.AsNumber, 0),
                    JgsType.Complex => element.AsComplex,
                    _ => throw new JgsRuntimeException(line, col,
                        $"{name} needs numbers, but element ({r}, {c}) was a {element.TypeName}."),
                };
            }
        }

        return a;
    }

    /// <summary>det of a complex square matrix: the pivot product, signed by the row swaps.</summary>
    private static JgsValue ComplexDeterminant(string name, JgsValue value, int line, int col)
    {
        Complex[,] a = ComplexSquareOf(name, value, line, col);
        Complex determinant = ComplexLinear.Determinant(a);
        return determinant == Complex.Zero
            ? JgsValue.Number(0)
            : JgsValue.ComplexNum(determinant);
    }

    /// <summary>inv of a complex square matrix, through the active backend's z-routines.</summary>
    private static JgsValue ComplexInverse(string name, JgsValue value, int line, int col)
    {
        Complex[,] a = ComplexSquareOf(name, value, line, col);
        if (!ComplexLinear.TryInvert(a, out Complex[,] inverse))
        {
            throw new JgsRuntimeException(line, col, $"{name}: the matrix is singular to working precision.");
        }

        int n = a.GetLength(0);
        var elements = new JgsValue[n * n];
        for (int c = 0; c < n; c++)
        {
            for (int r = 0; r < n; r++)
            {
                elements[(c * n) + r] = JgsValue.ComplexNum(inverse[r, c]);
            }
        }

        return n == 1 ? elements[0] : JgsValue.Shaped(elements, n, n);
    }

    /// <summary>
    /// The name <c>cond</c> knows a numeric <c>p</c> by. Infinity needs spelling out: its round-trip
    /// text is "Infinity", which matches none of the words, so <c>cond(A, inf)</c> used to be
    /// refused while <c>cond(A, 'inf')</c> and <c>norm(A, inf)</c> were both accepted.
    /// </summary>
    private static string NormName(double p) =>
        double.IsPositiveInfinity(p) ? "inf" : p.ToString("R");

    /// <summary>The ∞-norm of an n-by-n column-major matrix: the largest absolute row sum.</summary>
    private static double RowSumNorm(ReadOnlySpan<double> a, int n)
    {
        double best = 0;
        for (int r = 0; r < n; r++)
        {
            double sum = 0;
            for (int c = 0; c < n; c++)
            {
                sum += Math.Abs(a[(c * n) + r]);
            }

            best = Math.Max(best, sum);
        }

        return best;
    }

    /// <summary>The Frobenius norm — the layout does not matter, only that every entry is counted.</summary>
    private static double EuclideanNorm(ReadOnlySpan<double> a)
    {
        double sum = 0;
        foreach (double x in a)
        {
            sum += x * x;
        }

        return Math.Sqrt(sum);
    }
}
