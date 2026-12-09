using JGraph.Core.Model;
using JGraph.Objects;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Open item 380 (ADR 0419): a MATLAB-dialect <c>feather</c> and <c>compass</c> read their arguments as
/// R2025b's <c>feather.m</c> and <c>compass.m</c> do, one real argument included, and <c>compass</c>
/// draws through <c>polar.m</c>'s steps into Cartesian axes: a background patch, a circle and a label
/// per radial tick, six spokes and twelve angle labels, all with hidden handles, then the arrows, the
/// axes hidden and its aspect ratio fixed. Each step is the MATLAB-dialect builtin a script would call,
/// so <c>line</c>, <c>text</c>, <c>patch</c> and <c>plot</c> make what they make for a script. The JGS
/// dialect keeps its own arrows.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// The axes' ink polar.m's theme colour gives the background's edge (R2025b's [33 33 33]/255, this
    /// build's own by the user's decision, ADR 0230), and the light grey of its circles and spokes.
    /// </summary>
    private static readonly double[] PolarEdgeGrey380 = [64 / 255.0, 64 / 255.0, 64 / 255.0]; // this build's ink (ADR 0230)
    private static readonly double[] PolarGridGrey380 = [0.851, 0.851, 0.851];

    /// <summary>A builtin called as a MATLAB script would call it, by its registered name.</summary>
    private static JgsValue CallBuiltin380(JgsEnvironment env, string name, int line, int col, params JgsValue[] args)
    {
        if (!env.Builtins.TryGet(name, out JgsValue function) || function.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col, $"compass: '{name}' is not available here.");
        }

        return function.AsCallable.Call(args, line, col);
    }

    /// <summary>A builtin called as a statement, asked for no outputs: <c>hold(cax, 'on')</c>, <c>axis(cax, 'off')</c>.</summary>
    private static void DoBuiltin380(JgsEnvironment env, string name, int line, int col, params JgsValue[] args)
    {
        if (!env.Builtins.TryGet(name, out JgsValue function) || function.Type != JgsType.Function)
        {
            throw new JgsRuntimeException(line, col, $"compass: '{name}' is not available here.");
        }

        JgsCallbacks.Invoke(function.AsCallable, args, line, col);
    }

    /// <summary>Whether a value is MATLAB's <c>isnumeric</c>: a number of any numeric class, not logical or text.</summary>
    private static bool IsNumeric380(JgsValue value) =>
        ClassOf(value, JgsDialect.Matlab) is "double" or "single" or "int8" or "uint8" or "int16" or "uint16"
            or "int32" or "uint32" or "int64" or "uint64";

    private static bool IsChar380(JgsValue value) => ClassOf(value, JgsDialect.Matlab) == "char";

    /// <summary>
    /// <c>datachk(x)</c> then <c>x(:)</c>: the value as full doubles, its real and imaginary parts in
    /// column order. A char reads its codes, a logical 0 and 1.
    /// </summary>
    private static (double[] Re, double[] Im) DataColumn380(JgsEnvironment env, JgsValue value, int line, int col)
    {
        JgsValue asDouble = CallBuiltin380(env, "double", line, col, value);
        double[] re = FlattenColumnMajor("datachk", CallBuiltin380(env, "real", line, col, asDouble), line, col);
        double[] im = FlattenColumnMajor("datachk", CallBuiltin380(env, "imag", line, col, asDouble), line, col);
        return (re, im);
    }

    /// <summary>
    /// <c>z = x + y·i</c> for two columns that may each be complex, as feather.m and compass.m form it:
    /// the arrows' along and across components.
    /// </summary>
    private static (double[] U, double[] V) Components380((double[] Re, double[] Im) x, (double[] Re, double[] Im) y)
    {
        var u = new double[x.Re.Length];
        var v = new double[x.Re.Length];
        for (int i = 0; i < u.Length; i++)
        {
            u[i] = x.Re[i] - y.Im[i];
            v[i] = x.Im[i] + y.Re[i];
        }

        return (u, v);
    }

    /// <summary>
    /// R2025b's <c>feather.m</c>: one argument is <c>real(z)</c> and <c>imag(z)</c>, two numeric ones the
    /// components; then an optional line spec (the call's parity says whether there is one) and
    /// name/value pairs.
    /// </summary>
    private static JgsValue MatlabFeather380(JgsEnvironment env, IReadOnlyList<JgsValue> args, int line, int col)
    {
        (AxesModel? named, IReadOnlyList<JgsValue> rest) = PeelAxes(args);
        int nargs = rest.Count;
        int numeric = nargs > 1 && IsNumeric380(rest[1]) ? 2 : 1;
        if (nargs < numeric)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        int positional = numeric + (nargs % 2 != numeric % 2 ? 1 : 0);
        for (int i = positional; i < nargs; i += 2)
        {
            if (!IsTextScalar(rest[i]))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:class:BadParamValuePairs", "Invalid parameter/value pair arguments.");
            }
        }

        if (IsChar380(rest[0]))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:feather:FirstNumericInput", "First argument must be numeric.");
        }

        var tail = new List<JgsValue>();
        if (positional != numeric)
        {
            JgsValue spec = rest[positional - 1];
            if (!IsTextScalar(spec) || (TextOf(spec).Length > 0 && !IsLineSpecWord(TextOf(spec))))
            {
                throw new JgsRuntimeException(line, col, "MATLAB:colstyle:InvalidLinespec", "Invalid LineSpec string.");
            }

            tail.Add(spec);
        }

        (double[] Re, double[] Im) x = DataColumn380(env, rest[0], line, col);
        (double[] Re, double[] Im) y = numeric == 1
            ? (x.Im, new double[x.Im.Length])
            : DataColumn380(env, rest[1], line, col);
        if (numeric == 1)
        {
            x = (x.Re, new double[x.Re.Length]);
        }

        if (x.Re.Length != y.Re.Length)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:feather:LengthMismatch", "X and Y must be the same length.");
        }

        (double[] u, double[] v) = Components380(x, y);
        for (int i = positional; i < nargs; i++)
        {
            tail.Add(rest[i]);
        }

        return OnAxes(named, () => MatlabArrowLines("feather", u, v, tail, line, col));
    }

    /// <summary>
    /// R2025b's <c>compass.m</c>: <c>compass(z)</c>, <c>compass(z, spec)</c>, <c>compass(u, v)</c> and
    /// <c>compass(u, v, spec)</c>, an axes first or not, at most four arguments. More than four is this
    /// build's own form, kept (ADR 0419): <c>(u, v[, spec])</c> then name/value pairs set on every arrow,
    /// <c>'ShowArrowHead'</c> among them.
    /// </summary>
    private static JgsValue MatlabCompass380(JgsEnvironment env, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count < 1)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        (AxesModel? named, IReadOnlyList<JgsValue> rest) = PeelAxes(args);
        if (rest.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        var options = new List<(string Name, JgsValue Value)>();
        string? spec = null;
        (double[] Re, double[] Im) x;
        (double[] Re, double[] Im) y;
        if (args.Count > 4)
        {
            // This build's own tail: past R2025b's narginchk only when what follows (u, v) reads as a
            // spec and name/value pairs.
            int at = 2;
            if (rest.Count < 3)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
            }

            if ((rest.Count - at) % 2 != 0)
            {
                if (!IsTextScalar(rest[at]))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
                }

                spec = TextOf(rest[at]);
                at++;
            }

            for (int i = at; i < rest.Count; i += 2)
            {
                if (!IsTextScalar(rest[i]))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:narginchk:tooManyInputs", "Too many input arguments.");
                }

                options.Add((TextOf(rest[i]), rest[i + 1]));
            }

            x = DataColumn380(env, rest[0], line, col);
            y = DataColumn380(env, rest[1], line, col);
        }
        else if (rest.Count == 1 || (rest.Count == 2 && IsTextScalar(rest[1])))
        {
            (double[] Re, double[] Im) z = DataColumn380(env, rest[0], line, col);
            x = (z.Re, new double[z.Re.Length]);
            y = (z.Im, new double[z.Im.Length]);
            spec = rest.Count == 2 ? TextOf(rest[1]) : null;
        }
        else
        {
            // compass.m's else branch takes the first three and leaves a fourth unread.
            x = DataColumn380(env, rest[0], line, col);
            y = DataColumn380(env, rest[1], line, col);
            if (rest.Count >= 3)
            {
                spec = IsTextScalar(rest[2]) ? TextOf(rest[2]) : null;
            }
        }

        if (x.Re.Length != y.Re.Length)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:compass:LengthMismatch", "X and Y must be same length.");
        }

        bool heads = true;
        var kept = new List<(string Name, JgsValue Value)>();
        foreach ((string name, JgsValue value) in options)
        {
            switch (name.ToLowerInvariant())
            {
                case "showarrowhead":
                    heads = JgsGraphicsProperties.ToOnOff("compass: ShowArrowHead", value, line, col);
                    break;
                case "autoscale" or "autoscalefactor" or "maxheadsize":
                    break; // the arrows are the readings and were never scaled
                default:
                    kept.Add((name, value));
                    break;
            }
        }

        (double[] u, double[] v) = Components380(x, y);
        return OnAxes(named, () => PolarArrows380(env, named, u, v, spec, heads, kept, line, col));
    }

    /// <summary>
    /// compass.m from <c>a = arrow * z</c> on, with polar.m's steps in between: the arrows turned to an
    /// angle and a radius by <c>cart2pol</c> and drawn back in Cartesian coordinates.
    /// </summary>
    private static JgsValue PolarArrows380(
        JgsEnvironment env,
        AxesModel? named,
        double[] u,
        double[] v,
        string? spec,
        bool heads,
        List<(string Name, JgsValue Value)> options,
        int line,
        int col)
    {
        double[] along = heads ? [0, 1, 0.8, 1, 0.8] : [0, 1];
        double[] across = heads ? [0, 0, 0.08, 0, -0.08] : [0, 0];
        int points = along.Length, m = u.Length;
        var theta = new double[points * m];
        var rho = new double[points * m];
        for (int k = 0; k < m; k++)
        {
            for (int p = 0; p < points; p++)
            {
                double re = (along[p] * u[k]) - (across[p] * v[k]);
                double im = (along[p] * v[k]) + (across[p] * u[k]);
                theta[(k * points) + p] = Math.Atan2(im, re);
                rho[(k * points) + p] = Math.Sqrt((re * re) + (im * im));
            }
        }

        JgsValue Str(string text) => JgsValue.Str(text);
        JgsValue Num(double value) => JgsValue.Number(value);
        JgsValue Call(string name, params JgsValue[] args) => CallBuiltin380(env, name, line, col, args);
        void Do(string name, params JgsValue[] args) => DoBuiltin380(env, name, line, col, args);

        // compass.m: cax = newplot(cax), with its NextPlot and hold state kept for the end.
        JgsValue cax = named is null ? Call("newplot") : Call("newplot", JgsHandleRegistry.For(named));
        if (JgsHandleRegistry.TryGet(cax, out JgsHandleEntry? axesEntry) && axesEntry.Target is AxesModel { IsPolar: true })
        {
            throw new JgsRuntimeException(line, col, "MATLAB:polar:PolarAxes",
                "POLAR is not compatible with the PolarAxes class. Use POLARPLOT instead.");
        }

        string next = TextOf(Call("get", cax, Str("NextPlot"))).ToLowerInvariant();
        bool held = ToDoubles("compass", Call("ishold", cax), line, col) is [not 0.0, ..];

        if (!held)
        {
            Do("hold", cax, Str("on"));

            // The largest finite radius sizes a square whose automatic limits and ticks set the rings.
            double maxRho = double.NaN;
            bool any = false;
            foreach (double r in rho)
            {
                if (!double.IsPositiveInfinity(r) && !double.IsNaN(r))
                {
                    maxRho = any ? Math.Max(maxRho, r) : r;
                    any = true;
                }
            }

            JgsValue square = any
                ? Call("line", Row([-maxRho, -maxRho, maxRho, maxRho]), Row([-maxRho, maxRho, maxRho, -maxRho]),
                    Str("Parent"), cax, Str("SeriesIndex"), Str("none"))
                : Call("line", JgsValue.Array([]), JgsValue.Array([]), Str("Parent"), cax, Str("SeriesIndex"), Str("none"));
            Do("set", cax, Str("DataAspectRatio"), Row([1, 1, 1]), Str("PlotBoxAspectRatioMode"), Str("auto"));
            double[] yLim = ToDoubles("compass", Call("get", cax, Str("YLim")), line, col);
            int ticks = ToDoubles("compass", Call("get", cax, Str("YTick")), line, col).Count(static t => t >= 0);
            Do("delete", square);

            double rmin = 0, rmax = yLim[1];
            int rticks = Math.Max(ticks - 1, 2);
            if (rticks > 5)
            {
                if (rticks % 2 == 0)
                {
                    rticks /= 2;
                }
                else if (rticks % 3 == 0)
                {
                    rticks /= 3;
                }
            }

            // A circle of 101 points, its axis points exactly on the axes.
            double[] th = ToDoubles("compass", Call("colon", Num(0), Num(Math.PI / 50), Num(2 * Math.PI)), line, col);
            var xunit = new double[th.Length];
            var yunit = new double[th.Length];
            for (int i = 0; i < th.Length; i++)
            {
                xunit[i] = Math.Cos(th[i]);
                yunit[i] = Math.Sin(th[i]);
            }

            int quarter = (th.Length - 1) / 4;
            foreach (int at in (int[])[quarter, 3 * quarter])
            {
                xunit[at] = 0;
            }

            foreach (int at in (int[])[0, 2 * quarter, 4 * quarter])
            {
                yunit[at] = 0;
            }

            double[] Scaled(double[] unit, double by) => [.. unit.Select(c => c * by)];

            // The background, unless the axes is see-through.
            if (!IsTextScalar(Call("get", cax, Str("Color"))))
            {
                JgsValue patch = Call("patch", Str("XData"), Row(Scaled(xunit, rmax)), Str("YData"), Row(Scaled(yunit, rmax)),
                    Str("HandleVisibility"), Str("off"), Str("Parent"), cax);
                Do("set", patch, Str("EdgeColor"), Row(PolarEdgeGrey380), Str("FaceColor"), Row([1, 1, 1]));
            }

            // A ring and a label per radial tick; the outer ring solid.
            JgsValue gridStyle = Call("get", cax, Str("GridLineStyle"));
            double c82 = Math.Cos(82 * Math.PI / 180), s82 = Math.Sin(82 * Math.PI / 180);
            double rinc = (rmax - rmin) / rticks;
            JgsValue ring = JgsValue.Null;
            foreach (double radius in ToDoubles("compass", Call("colon", Num(rmin + rinc), Num(rinc), Num(rmax)), line, col))
            {
                ring = Call("line", Row(Scaled(xunit, radius)), Row(Scaled(yunit, radius)), Str("LineStyle"), gridStyle,
                    Str("LineWidth"), Num(1), Str("HandleVisibility"), Str("off"), Str("Parent"), cax, Str("SeriesIndex"), Str("none"));
                Do("set", ring, Str("Color"), Row(PolarGridGrey380));
                Call("text", Num((radius + (rinc / 20)) * c82), Num((radius + (rinc / 20)) * s82),
                    Str("  " + TextOf(Call("num2str", Num(radius)))), Str("VerticalAlignment"), Str("bottom"),
                    Str("HandleVisibility"), Str("off"), Str("Parent"), cax);
            }

            if (ring.Type != JgsType.Null)
            {
                Do("set", ring, Str("LineStyle"), Str("-"));
            }

            // Six spokes, one line each, and their twelve labels in degrees.
            var cst = new double[6];
            var snt = new double[6];
            for (int i = 0; i < 6; i++)
            {
                double angle = (i + 1) * 2 * Math.PI / 12;
                cst[i] = Math.Cos(angle);
                snt[i] = Math.Sin(angle);
            }

            JgsValue Ends(double[] unit) => JgsMatrix.FromColumnMajor(
                [.. unit.SelectMany(c => (double[])[-c * rmax, c * rmax])], 2, unit.Length);
            JgsValue spokes = Call("line", Ends(cst), Ends(snt), Str("LineStyle"), gridStyle, Str("LineWidth"), Num(1),
                Str("HandleVisibility"), Str("off"), Str("Parent"), cax, Str("SeriesIndex"), Str("none"));
            Do("set", spokes, Str("Color"), Row(PolarGridGrey380));

            double rt = 1.1 * rmax;
            for (int i = 0; i < 6; i++)
            {
                // R2025b's text stands at its middle unless told; this build's text() at its bottom,
                // so the angle labels say it.
                Call("text", Num(rt * cst[i]), Num(rt * snt[i]), Str(((i + 1) * 30).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    Str("HorizontalAlignment"), Str("center"), Str("VerticalAlignment"), Str("middle"),
                    Str("HandleVisibility"), Str("off"), Str("Parent"), cax);
                string opposite = i == 5 ? "0" : (180 + ((i + 1) * 30)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                Call("text", Num(-rt * cst[i]), Num(-rt * snt[i]), Str(opposite),
                    Str("HorizontalAlignment"), Str("center"), Str("VerticalAlignment"), Str("middle"),
                    Str("HandleVisibility"), Str("off"), Str("Parent"), cax);
            }

            Do("view", cax, Num(2));
            Do("axis", cax, Row([-rmax, rmax, -1.15 * rmax, 1.15 * rmax]));
        }

        // The arrows back in Cartesian coordinates, a column each.
        JgsValue arrows;
        if (m == 0)
        {
            arrows = JgsMatrix.FromColumnMajor([], 0, 1);
        }
        else
        {
            var xx = new double[theta.Length];
            var yy = new double[theta.Length];
            for (int i = 0; i < theta.Length; i++)
            {
                xx[i] = rho[i] * Math.Cos(theta[i]);
                yy[i] = rho[i] * Math.Sin(theta[i]);
            }

            JgsValue xs = JgsMatrix.FromColumnMajor(xx, points, m);
            JgsValue ys = JgsMatrix.FromColumnMajor(yy, points, m);
            arrows = spec is null
                ? Call("plot", xs, ys, Str("Parent"), cax)
                : Call("plot", xs, ys, Str(spec), Str("Parent"), cax);
        }

        if (!held)
        {
            Do("set", cax, Str("DataAspectRatio"), Row([1, 1, 1]));
            Do("axis", cax, Str("off"));
            Do("set", cax, Str("NextPlot"), Str(next));
        }

        Do("set", Call("get", cax, Str("XLabel")), Str("Visible"), Str("on"));
        Do("set", Call("get", cax, Str("YLabel")), Str("Visible"), Str("on"));

        // compass.m: an arrow set without a spec shares the first one's seat.
        if (m > 0 && spec is null)
        {
            Do("set", arrows, Str("SeriesIndex"), Call("get", JgsValue.Number(ToDoubles("compass", arrows, line, col)[0]), Str("SeriesIndex")));
        }

        if (m > 0 && options.Count > 0)
        {
            foreach (double handle in ToDoubles("compass", arrows, line, col))
            {
                JgsHandleEntry entry = JgsHandleRegistry.Require(JgsValue.Number(handle), line, col);
                foreach ((string name, JgsValue value) in options)
                {
                    JgsGraphicsProperties.Set(entry, name, value, line, col);
                }
            }
        }

        if (!held)
        {
            Do("set", cax, Str("NextPlot"), Str(next));
        }

        return arrows;
    }

    /// <summary>
    /// A char index plane as R2025b's <c>ind2rgbPreProcess</c> reads it (open item 385, ADR 0419): its
    /// codes plus one, in its shape, as for any plane that is not floating. Null for anything else.
    /// </summary>
    private static JgsValue? Ind2rgbCharPlane385(JgsValue value)
    {
        if (ClassOf(value, JgsDialect.Matlab) != "char")
        {
            return null;
        }

        if (value.Type == JgsType.String)
        {
            string text = value.AsString;
            if (text.Length == 0)
            {
                return JgsMatrix.FromColumnMajorDims([], [0, 0]);
            }

            return JgsMatrix.FromColumnMajor([.. text.Select(static c => c + 1.0)], 1, text.Length);
        }

        var codes = new double[value.ArrayLength];
        for (int i = 0; i < codes.Length; i++)
        {
            codes[i] = value.ElementAt(i).AsNumber + 1;
        }

        return JgsMatrix.FromColumnMajorDims(codes, JgsMatrix.DimsOf(value));
    }
}
