namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>numgrid</c>, <c>nested</c> and <c>delsq</c> as R2025b's <c>numgrid.m</c>, <c>nested.m</c>
/// (with <c>private/nestdiss.m</c>) and <c>delsq.m</c> compute them (open item 353, ADR 0394): the
/// points of a region of an n-by-n grid numbered down the columns, a nested-dissection numbering of
/// the square, and the five-point negative Laplacian on a numbered grid.
/// </summary>
internal static partial class JgsBuiltins
{
    private static void RegisterSparseGridBuiltins(JgsEnvironment env, JgsRunningDialect dialect)
    {
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        Define("numgrid", (args, line, col) =>
        {
            ArityRange("numgrid", args, 2, 2, line, col);
            return NumberedGrid(args[0], args[1], line, col);
        });

        Define("nested", (args, line, col) =>
        {
            ArityRange("nested", args, 1, 1, line, col);
            return NestedGrid(GridCount("nested", args[0], line, col));
        });

        Define("delsq", (args, line, col) =>
        {
            ArityRange("delsq", args, 1, 1, line, col);
            return FivePointLaplacian(env, dialect, args[0], line, col);
        });
    }

    /// <summary>
    /// numgrid.m: <c>R == 'N'</c> first (a nested dissection numbering, any n), then
    /// <c>~(n &gt;= 2)</c> is <c>MATLAB:numgrid:InvalidNumberPoints</c>, then the region's test on
    /// the grid <c>x = ones(n,1)*[-1, (-(n-3):2:(n-3))/(n-1), 1]</c>, <c>y = flipud(x')</c>; a letter
    /// it does not know is <c>MATLAB:numgrid:InvalidRegionType</c>.
    /// </summary>
    private static JgsValue NumberedGrid(JgsValue region, JgsValue size, int line, int col)
    {
        if (RegionIs(region, 'N'))
        {
            return NestedGrid(GridCount("numgrid", size, line, col));
        }

        double count = size.Type is JgsType.Number or JgsType.Bool ? size.AsNumber : ToDoubles("numgrid", size, line, col) is [double only] ? only : double.NaN;
        if (!(count >= 2))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:numgrid:InvalidNumberPoints", "Invalid number of points.");
        }

        int n = GridCount("numgrid", size, line, col);

        // The row [-1, (-(n-3):2:(n-3))/(n-1), 1], every row of x; y is x' flipped top to bottom.
        var row = new double[n];
        row[0] = -1;
        for (int k = 1; k < n - 1; k++)
        {
            row[k] = (-(n - 3) + (2.0 * (k - 1))) / (n - 1);
        }

        row[n - 1] = 1;
        double X(int i, int j) => row[j];
        double Y(int i, int j) => row[n - 1 - i];

        Func<double, double, bool> inside;
        if (RegionIs(region, 'S'))
        {
            inside = static (x, y) => x > -1 && x < 1 && y > -1 && y < 1;
        }
        else if (RegionIs(region, 'L'))
        {
            inside = static (x, y) => x > -1 && x < 1 && y > -1 && y < 1 && (x > 0 || y > 0);
        }
        else if (RegionIs(region, 'C'))
        {
            inside = static (x, y) => x > -1 && x < 1 && y > -1 && y < 1 && ((x + 1) * (x + 1)) + ((y + 1) * (y + 1)) > 1;
        }
        else if (RegionIs(region, 'D'))
        {
            inside = static (x, y) => (x * x) + (y * y) < 1;
        }
        else if (RegionIs(region, 'A'))
        {
            inside = static (x, y) => (x * x) + (y * y) < 1 && (x * x) + (y * y) > 1.0 / 3;
        }
        else if (RegionIs(region, 'H'))
        {
            const double Rho = .75, Sigma = .75;
            inside = static (x, y) => ((x * x) + (y * y)) * ((x * x) + (y * y) - (Sigma * y)) < Rho * (x * x);
        }
        else if (RegionIs(region, 'B'))
        {
            inside = static (x, y) =>
            {
                double t = Math.Atan2(y, x);
                double r = Math.Sqrt((x * x) + (y * y));
                return r >= Math.Sin(2 * t) + (.2 * Math.Sin(8 * t)) && x > -1 && x < 1 && y > -1 && y < 1;
            };
        }
        else
        {
            throw new JgsRuntimeException(line, col, "MATLAB:numgrid:InvalidRegionType", "Invalid region type.");
        }

        // k = find(G); G = zeros(size(G)); G(k) = (1:length(k))': numbered down the columns.
        var grid = new double[n * n];
        double label = 0;
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                if (inside(X(i, j), Y(i, j)))
                {
                    grid[(j * n) + i] = ++label;
                }
            }
        }

        return JgsMatrix.FromColumnMajor(grid, n, n);
    }

    /// <summary>
    /// <c>R == letter</c> as an <c>if</c> reads it: true when every element equals the letter and
    /// there is at least one (a char array or a number compared by code, a string as a whole word).
    /// </summary>
    private static bool RegionIs(JgsValue region, char letter)
    {
        string kind = ClassOf(region, JgsDialect.Matlab);
        if (kind == "string")
        {
            return region.ArrayLength <= 1 && TextOf(region) == letter.ToString();
        }

        double[] codes = kind == "char" ? Array.ConvertAll(TextOf(region).ToCharArray(), static c => (double)c)
            : region.Type is JgsType.Number or JgsType.Bool ? [region.AsNumber]
            : region.Type == JgsType.Array ? ToDoubles("numgrid", region, 0, 0)
            : [];
        return codes.Length > 0 && codes.All(c => c == letter);
    }

    /// <summary>The grid's side as <c>ones(n,1)</c> and <c>zeros(n,n)</c> take it: a whole number.</summary>
    private static int GridCount(string name, JgsValue size, int line, int col)
    {
        double n = size.Type is JgsType.Number or JgsType.Bool ? size.AsNumber
            : ToDoubles(name, size, line, col) is [double only] ? only : double.NaN;
        if (double.IsNaN(n) || n != Math.Floor(n))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:NonIntegerInput", "Size inputs must be integers.");
        }

        return (int)Math.Max(0, Math.Min(n, int.MaxValue));
    }

    /// <summary>nested.m: <c>G = zeros(n,n); G(2:n-1,2:n-1) = nestdiss(zeros(n-2,n-2),0)</c>.</summary>
    private static JgsValue NestedGrid(int n)
    {
        var grid = new double[n * n];
        int inner = Math.Max(n - 2, 0);
        if (inner > 0)
        {
            var labels = new double[inner, inner];
            double next = 0;
            NestedDissect(labels, 0, inner, 0, inner, ref next);
            for (int j = 0; j < inner; j++)
            {
                for (int i = 0; i < inner; i++)
                {
                    grid[((j + 1) * n) + i + 1] = labels[i, j];
                }
            }
        }

        return JgsMatrix.FromColumnMajor(grid, n, n);
    }

    /// <summary>
    /// private/nestdiss.m on the block rows [r0, r1) by columns [c0, c1): a single row or column is
    /// numbered in order; otherwise the longer side is split at <c>fix((m+1)/2)</c>, the two halves
    /// numbered, then the separator.
    /// </summary>
    private static void NestedDissect(double[,] g, int r0, int r1, int c0, int c1, ref double p)
    {
        int m = r1 - r0;
        int n = c1 - c0;
        if (m < 1 || n < 1)
        {
            return;
        }

        if (m == 1)
        {
            for (int j = c0; j < c1; j++)
            {
                g[r0, j] = ++p;
            }
        }
        else if (n == 1)
        {
            for (int i = r0; i < r1; i++)
            {
                g[i, c0] = ++p;
            }
        }
        else if (m > n)
        {
            int m2 = (m + 1) / 2;
            NestedDissect(g, r0, r0 + m2 - 1, c0, c1, ref p);
            NestedDissect(g, r0 + m2, r1, c0, c1, ref p);
            NestedDissect(g, r0 + m2 - 1, r0 + m2, c0, c1, ref p);
        }
        else
        {
            int n2 = (n + 1) / 2;
            NestedDissect(g, r0, r1, c0, c0 + n2 - 1, ref p);
            NestedDissect(g, r0, r1, c0 + n2, c1, ref p);
            NestedDissect(g, r0, r1, c0 + n2 - 1, c0 + n2, ref p);
        }
    }

    /// <summary>
    /// delsq.m: each interior point p of G (its non-zeros) joined to itself with 4 and to each
    /// neighbour north, east, south and west (linear offsets -1, m, 1, -m) that is interior with -1,
    /// built as <c>sparse(i, j, s)</c>. A neighbour off the array is the index error G(p+k) makes.
    /// </summary>
    private static JgsValue FivePointLaplacian(JgsEnvironment env, JgsRunningDialect dialect, JgsValue grid, int line, int col)
    {
        double[] g = grid.Type is JgsType.Number or JgsType.Bool ? [grid.AsNumber] : ToDoubles("delsq", grid, line, col);
        int m = grid.Type == JgsType.Array ? JgsMatrix.RowCount(grid) : 1;
        var interior = new List<int>();
        for (int k = 0; k < g.Length; k++)
        {
            if (g[k] != 0)
            {
                interior.Add(k);
            }
        }

        var rows = new List<double>();
        var cols = new List<double>();
        var values = new List<double>();
        foreach (int p in interior)
        {
            rows.Add(g[p]);
            cols.Add(g[p]);
            values.Add(4);
        }

        foreach (int k in new[] { -1, m, 1, -m })
        {
            foreach (int p in interior)
            {
                int at = p + k;
                if (at < 0)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                        "Array indices must be positive integers or logical values.");
                }

                if (at >= g.Length)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:badsubscript",
                        $"Index exceeds the number of array elements. Index must not exceed {g.Length}.");
                }
            }

            foreach (int p in interior)
            {
                double q = g[p + k];
                if (q != 0)
                {
                    rows.Add(g[p]);
                    cols.Add(q);
                    values.Add(-1);
                }
            }
        }

        double shift = dialect.IndexBase - 1;
        JgsValue Column(List<double> items) => JgsMatrix.FromColumnMajor([.. items.Select(v => v + shift)], items.Count, 1);
        JgsValue s = JgsMatrix.FromColumnMajor([.. values], values.Count, 1);
        return CallBuiltin(env, "delsq", "sparse", [Column(rows), Column(cols), s], line, col);
    }
}
