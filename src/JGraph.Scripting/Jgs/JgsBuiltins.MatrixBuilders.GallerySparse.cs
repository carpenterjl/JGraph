using System.Numerics;
using JGraph.Numerics.Sparse;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The five gallery families R2025b answers with a sparse matrix and builds from its arguments
/// alone (open item 368, ADR 0397; probe oi368 ga_*): <c>poisson</c>, <c>tridiag</c>,
/// <c>neumann</c>, <c>toeppen</c> and <c>dorr</c>, each the arithmetic of its file in
/// <c>toolbox/matlab/elmat/private</c> in that file's order, with <c>gallery.m</c>'s reading of the
/// arguments: a trailing <c>'single'</c> or <c>'double'</c> is the class (any other trailing word is
/// <c>invalidClassName</c>), else the class is the superior float of the arguments that carry values,
/// the size arguments are read as double, and the class name takes the family's last parameter slot
/// (so <c>gallery('poisson', 3, 4)</c> is <c>poisson(3, 'double')</c>). <c>wathen</c> stays refused:
/// its densities are drawn from the random stream.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>A family's parameter count with the class name (its file's <c>nargin</c>).</summary>
    private static int GallerySparseArity(string family) => family switch
    {
        "poisson" => 2,
        "neumann" => 2,
        "dorr" => 3,
        "tridiag" => 5,
        "toeppen" => 7,
        _ => -1,
    };

    /// <summary>The family answered, or null when it is not one of the five.</summary>
    private static JgsValue[]? GallerySparseFamily(string family, IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        int arity = GallerySparseArity(family);
        if (arity < 0)
        {
            return null;
        }

        var p = new List<JgsValue>(args.Count - 1);
        for (int i = 1; i < args.Count; i++)
        {
            p.Add(args[i]);
        }

        if (p.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:gallery:parametersRequired", "Not enough input arguments.");
        }

        // The arguments that decide the class (gallery.m's arg_inds), counted before the class name
        // comes off: tridiag's depend on whether its first argument is a vector.
        int len1 = GalleryLength(p[0]);
        int[] valueArgs = family switch
        {
            "dorr" => [1],
            "toeppen" => [1, 2, 3, 4, 5],
            "tridiag" when len1 > 1 => [0, 1, 2],
            "tridiag" when p.Count > 2 => [1, 2, 3],
            _ => [],
        };

        bool single;
        if (p[^1].IsCharMatrix || p[^1].Type == JgsType.String || IsTextScalar(p[^1]))
        {
            string word = TextOf(p[^1]);
            if (word is not ("single" or "double"))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:gallery:invalidClassName", "Invalid class name.");
            }

            single = word == "single";
            p.RemoveAt(p.Count - 1);
        }
        else
        {
            single = false;
            foreach (int k in valueArgs)
            {
                if (k < p.Count && p[k].NumericClass == JgsNumericClass.Single && !IsLogicalValue(p[k]))
                {
                    single = true;
                }
            }

            // The class name takes the last slot, over whatever argument stood there.
            if (p.Count >= arity)
            {
                p.RemoveRange(arity - 1, p.Count - (arity - 1));
            }
        }

        while (p.Count < arity - 1)
        {
            p.Add(JgsEmpty.Shaped(0, 0));
        }

        Complex[] Values(int k)
        {
            JgsValue v = p[k];
            Complex[] read = v.Type switch
            {
                JgsType.Number or JgsType.Bool => [new Complex(v.AsNumber, 0)],
                JgsType.Complex => [v.AsComplex],
                _ when v.Type == JgsType.Array && v.ArrayLength == 0 => [],
                _ => ColumnComplex($"gallery('{family}')", v, line, col),
            };

            // A value argument is cast to the class; a size or option to double.
            bool carries = Array.IndexOf(valueArgs, k) >= 0;
            return carries && single ? Array.ConvertAll(read, static z => new Complex((float)z.Real, (float)z.Imaginary)) : read;
        }

        switch (family)
        {
            case "poisson":
            {
                int n = GallerySize(Values(0), line, col);
                (int, int, Complex)[] s = TridiagonalToeplitz(n, -1, 2, -1, line, col);
                var a = new List<(int, int, Complex)>();
                Kron(a, Identity(n), n, s, n);
                Kron(a, s, n, Identity(n), n);
                return [GallerySparseValue(n * n, n * n, a, single)];
            }

            case "neumann":
            {
                Complex[] given = Values(0);
                int n1, n2;
                if (given.Length == 1)
                {
                    double m = Math.Sqrt(given[0].Real);
                    if (Math.Round(m) != m)
                    {
                        throw new JgsRuntimeException(line, col, "MATLAB:newmann:NNotPerfectSquare", "N must be a perfect square.");
                    }

                    n1 = n2 = (int)m;
                }
                else
                {
                    n1 = GallerySize([given[0]], line, col);
                    n2 = GallerySize([given[1]], line, col);
                }

                (int, int, Complex)[] t = TridiagonalToeplitz(n1, -1, 2, -1, line, col);
                if (n1 < 2)
                {
                    // T(1, 2) = -2 grows a 1-by-1 T, and T(n, n-1) then indexes column 0.
                    throw new JgsRuntimeException(line, col, "MATLAB:badsubscript", "Array indices must be positive integers or logical values.");
                }

                for (int k = 0; k < t.Length; k++)
                {
                    if ((t[k].Item1 == 0 && t[k].Item2 == 1) || (t[k].Item1 == n1 - 1 && t[k].Item2 == n1 - 2))
                    {
                        t[k].Item3 = -2;
                    }
                }

                var a = new List<(int, int, Complex)>();
                Kron(a, t, n1, Identity(n2), n2);
                Kron(a, Identity(n2), n2, t, n1);
                JgsValue answer = GallerySparseValue(n1 * n2, n1 * n2, a, single);
                return wanted >= 2 ? [answer, GallerySparseValue(n1, n1, [.. t], single)] : [answer];
            }

            case "tridiag":
            {
                // tridiag(n, x, y, z): empty x is (-1, 2, -1); empty z shifts the arguments along one.
                Complex[] n = Values(0), x = Values(1), y = Values(2), z = Values(3);
                if (x.Length == 0)
                {
                    x = [new Complex(-1, 0)];
                    y = [new Complex(2, 0)];
                    z = [new Complex(-1, 0)];
                }

                if (z.Length == 0)
                {
                    z = y;
                    y = x;
                    x = n;
                    if (single)
                    {
                        x = Array.ConvertAll(x, static v => new Complex((float)v.Real, (float)v.Imaginary));
                    }
                }

                if (Math.Max(x.Length, Math.Max(y.Length, z.Length)) == 1 && x.Length == 1 && y.Length == 1 && z.Length == 1)
                {
                    int order = GallerySize(n, line, col);
                    return [GallerySparseValue(order, order, TridiagonalToeplitz(order, x[0], y[0], z[0], line, col), single)];
                }

                if (y.Length != x.Length + 1 || y.Length != z.Length + 1)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:tridiag:InvalidVectorArgDim", "Dimensions of vector arguments are incorrect.");
                }

                return [GallerySparseValue(y.Length, y.Length, Tridiagonal(x, y, z), single)];
            }

            case "toeppen":
            {
                // ones(0, 1) makes a 0-by-5 band matrix, which spdiags takes for a 0-by-0 answer.
                if (Values(0) is [var zero] && zero == Complex.Zero)
                {
                    return [GallerySparseValue(0, 0, [], single)];
                }

                int n = GallerySize(Values(0), line, col);
                Complex Or(int k, double fallback) => Values(k) is [var v, ..] ? v : new Complex(fallback, 0);
                Complex[] bands = [Or(1, 1), Or(2, -10), Or(3, 0), Or(4, 10), Or(5, 1)];
                var a = new List<(int, int, Complex)>();
                for (int d = -2; d <= 2; d++)
                {
                    for (int j = 0; j < n; j++)
                    {
                        int i = j - d;
                        if (i >= 0 && i < n)
                        {
                            a.Add((i, j, bands[d + 2]));
                        }
                    }
                }

                return [GallerySparseValue(n, n, a, single)];
            }

            default: // dorr
            {
                int n = GallerySize(Values(0), line, col);
                Complex[] thetaGiven = Values(1);

                // dorr.m's default theta is 0.01 as a double: its cast(theta, classname) is discarded.
                double theta = thetaGiven.Length == 0 ? 0.01 : thetaGiven[0].Real;
                (double[] c, double[] d, double[] e) = DorrBands(n, theta, single && thetaGiven.Length > 0, single);
                if (wanted >= 2)
                {
                    JgsValue Column(double[] v)
                    {
                        JgsValue built = v.Length == 0 ? JgsEmpty.Shaped(0, 1) : JgsMatrix.FromColumnMajor(v, v.Length, 1);
                        return single ? JgsNumericClasses.Stamp(built, JgsNumericClass.Single) : built;
                    }

                    return [Column(c), Column(d), Column(e)];
                }

                if (n == 1)
                {
                    // tridiag(c, d, e) with c and e empty takes its scalar road, and x*ones(n-1, 1)
                    // multiplies an empty column by an empty size (R2025b's ga_dorr1).
                    throw new JgsRuntimeException(line, col, "MATLAB:innerdim",
                        "Incorrect dimensions for matrix multiplication. Check that the number of columns in the first matrix matches the number of rows in the second matrix. To operate on each element of the matrix individually, use TIMES (.*) for elementwise multiplication.");
                }

                Complex[] Complexes(double[] v) => Array.ConvertAll(v, static r => new Complex(r, 0));
                return [GallerySparseValue(n, n, Tridiagonal(Complexes(c), Complexes(d), Complexes(e)), single)];
            }
        }
    }

    private static int GalleryLength(JgsValue value) =>
        value.Type is JgsType.Number or JgsType.Bool or JgsType.Complex ? 1
        : value.Type == JgsType.Array ? (value.ArrayLength == 0 ? 0 : SizeDims(value).Max())
        : 1;

    /// <summary>
    /// A family's order, read as <c>ones(n - 1, 1)</c> reads it: a non-integer is refused, and an
    /// order below one leaves <c>spdiags</c> a band matrix of the wrong size.
    /// </summary>
    private static int GallerySize(Complex[] given, int line, int col)
    {
        double n = given.Length == 0 ? 0 : given[0].Real;
        if (n != Math.Floor(n) || double.IsInfinity(n))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:NonIntegerInput", "Size inputs must be integers.");
        }

        if (n < 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:spdiags:InvalidSizeBFourInput",
                "For the syntax spdiags(B,d,m,n), B must be a matrix of size min(m,n)-by-length(d), a row vector of length length(d), a column vector of length min(m,n), or a scalar.");
        }

        return (int)n;
    }

    /// <summary>The n-by-n Toeplitz tridiagonal with subdiagonal c, diagonal d and superdiagonal e.</summary>
    private static (int, int, Complex)[] TridiagonalToeplitz(int n, Complex c, Complex d, Complex e, int line, int col)
    {
        _ = line;
        _ = col;
        var sub = new Complex[Math.Max(n - 1, 0)];
        var diag = new Complex[n];
        var sup = new Complex[Math.Max(n - 1, 0)];
        Array.Fill(sub, c);
        Array.Fill(diag, d);
        Array.Fill(sup, e);
        return Tridiagonal(sub, diag, sup);
    }

    /// <summary>spdiags([[x; 0] y [0; z]], -1:1, n, n): x below the diagonal, z above it.</summary>
    private static (int, int, Complex)[] Tridiagonal(Complex[] x, Complex[] y, Complex[] z)
    {
        int n = y.Length;
        var a = new List<(int, int, Complex)>(3 * n);
        for (int j = 0; j < n; j++)
        {
            if (j + 1 < n)
            {
                a.Add((j + 1, j, x[j]));
            }

            a.Add((j, j, y[j]));
            if (j > 0)
            {
                a.Add((j - 1, j, z[j - 1]));
            }
        }

        return [.. a];
    }

    private static (int, int, Complex)[] Identity(int n)
    {
        var a = new (int, int, Complex)[n];
        for (int k = 0; k < n; k++)
        {
            a[k] = (k, k, Complex.One);
        }

        return a;
    }

    /// <summary>The entries of kron(A, B) for an <paramref name="na"/>- and an <paramref name="nb"/>-square pattern.</summary>
    private static void Kron(List<(int, int, Complex)> into, (int, int, Complex)[] a, int na, (int, int, Complex)[] b, int nb)
    {
        _ = na;
        foreach ((int ar, int ac, Complex av) in a)
        {
            foreach ((int br, int bc, Complex bv) in b)
            {
                into.Add(((ar * nb) + br, (ac * nb) + bc, av * bv));
            }
        }
    }

    /// <summary>A sparse answer: duplicates summed, zeros left out, single or double, real unless an entry is not.</summary>
    private static JgsValue GallerySparseValue(int rows, int cols, IReadOnlyList<(int, int, Complex)> entries, bool single)
    {
        bool complex = false;
        foreach ((int _, int _, Complex v) in entries)
        {
            complex |= v.Imaginary != 0;
        }

        if (complex)
        {
            JgsComplexSparse stored = JgsComplexSparse.FromTriplets(rows, cols, entries);
            return single ? SingleSparseOf(stored, keepFlag: true) : SparseOfComplex(stored, keepFlag: true);
        }

        var real = new (int, int, double)[entries.Count];
        for (int k = 0; k < real.Length; k++)
        {
            real[k] = (entries[k].Item1, entries[k].Item2, entries[k].Item3.Real);
        }

        CscMatrix matrix = CscMatrix.FromTriplets(rows, cols, real);
        return single ? SingleSparseOf(matrix) : JgsValue.Sparse(matrix);
    }

    /// <summary>
    /// dorr.m's three bands. In single every step rounds to single once (a single and a double meet
    /// in double, oi368 ga_dorr_single); <paramref name="singleTheta"/> says whether theta itself was cast, which the
    /// default 0.01 is not.
    /// </summary>
    private static (double[] C, double[] D, double[] E) DorrBands(int n, double theta, bool singleTheta, bool single)
    {
        double R(double v) => single ? (float)v : v;
        var c = new double[n];
        var e = new double[n];
        var d = new double[n];
        double h = 1.0 / (n + 1);
        int m = (int)Math.Floor((n + 1) / 2.0);
        double term = singleTheta ? (float)((float)theta / (h * h)) : theta / (h * h);
        for (int i = 1; i <= m; i++)
        {
            c[i - 1] = R(-term);
            e[i - 1] = R(c[i - 1] - ((0.5 - (i * h)) / h));
            d[i - 1] = R(-R(c[i - 1] + e[i - 1]));
        }

        for (int i = m + 1; i <= n; i++)
        {
            e[i - 1] = R(-term);
            c[i - 1] = R(e[i - 1] + ((0.5 - (i * h)) / h));
            d[i - 1] = R(-R(c[i - 1] + e[i - 1]));
        }

        return (c.Length > 1 ? c[1..] : [], d, e.Length > 1 ? e[..^1] : []);
    }
}
