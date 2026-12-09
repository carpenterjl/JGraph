using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using JGraph.Api;
using JGraph.Imaging;
using JGraph.Maths;
using JGraph.Numerics;
using JGraph.Signal;
using JGraph.Signal.Rf;
using JGraph.Core.Drawing;
using JGraph.Core.Model;
using JGraph.Core.Primitives;
using JGraph.Data;
using JGraph.Objects;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// Builds the global environment a JGS script runs in: the built-in functions. They mirror the JGraph
/// functional API — data helpers (<c>linspace</c>, <c>range</c>, element-wise math, reductions), table
/// readers, and the plotting verbs (<c>plot</c>, <c>title</c>, <c>legend</c>, <c>show</c>, …) — bridging to
/// the static <see cref="JG"/> facade and the host's <see cref="JGraphScriptGlobals"/>. This is the only IO
/// surface a JGS script has: there is no file, network, or reflection access beyond the table readers.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>
    /// Registers <paramref name="name"/> to dispatch on the calling code's dialect (V11, ADR 0172):
    /// MATLAB code reaches <paramref name="matlab"/> and JGS code the form already registered under the
    /// name - for the few names the two dialects give different meanings (<c>print</c>, <c>range</c>,
    /// <c>slice</c>, the constructors' shapes). Each road's flags come from that road's form: whether a
    /// bare mention calls is JGS's question, whether a statement binds <c>ans</c> and the
    /// several-output body are MATLAB's.
    /// </summary>
    private static void RegisterMatlabFormOver(
        JgsEnvironment env, JgsRunningDialect dialect, string name, BuiltinFunction matlab)
    {
        RegisterByDialect(env, dialect, name, matlab, RegisteredForm(env, name));
    }

    /// <summary>
    /// The converse of <see cref="RegisterMatlabFormOver"/>: the form already registered under
    /// <paramref name="name"/> is MATLAB's, and <paramref name="jgs"/> is what JGS code reaches
    /// (<c>seconds</c>, <c>datetime</c>).
    /// </summary>
    private static void RegisterJgsFormOver(
        JgsEnvironment env, JgsRunningDialect dialect, string name, BuiltinFunction jgs)
    {
        RegisterByDialect(env, dialect, name, RegisteredForm(env, name), jgs);
    }

    /// <summary>
    /// A wrapper over <paramref name="inner"/> that stands where the inner stood, flags included: a
    /// wrapper that dropped them made <c>fprintf(...)</c> as a JGS statement bind and echo <c>ans</c>
    /// once the formatters were wrapped in every session (V11). <paramref name="multi"/> replaces
    /// the inner's several-output body when the wrapper has one of its own.
    /// </summary>
    private static BuiltinFunction Wrapping(
        string name, IJgsCallable inner, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body,
        Func<IReadOnlyList<JgsValue>, int, int, int, JgsValue[]>? multi = null) =>
        inner is BuiltinFunction flags
            ? new BuiltinFunction(name, body)
            {
                BindsAnsAsStatement = flags.BindsAnsAsStatement,
                AutoCallsBare = flags.AutoCallsBare,
                KnowsWhenDiscarded = flags.KnowsWhenDiscarded,
                TakesOutputCount = flags.TakesOutputCount,
                MultiOutput = multi ?? flags.MultiOutput,
            }
            : new BuiltinFunction(name, body) { MultiOutput = multi };

    private static BuiltinFunction RegisteredForm(JgsEnvironment env, string name) =>
        env.TryGet(name, out JgsValue existing) && existing.Type == JgsType.Function
        && existing.AsCallable is BuiltinFunction registered
            ? registered
            : throw new InvalidOperationException($"'{name}' has no built-in registered to dispatch to.");

    private static void RegisterByDialect(
        JgsEnvironment env, JgsRunningDialect dialect, string name, BuiltinFunction matlab, BuiltinFunction jgs)
    {
        env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(
            name,
            (args, line, col) => dialect.IsMatlab ? matlab.Call(args, line, col) : jgs.Call(args, line, col))
        {
            AutoCallsBare = jgs.AutoCallsBare,
            BindsAnsAsStatement = matlab.BindsAnsAsStatement,
            MultiOutput = matlab.MultiOutput,
            TakesOutputCount = matlab.TakesOutputCount,
        }));
    }

    /// <summary>Creates the global scope over the run's <paramref name="host"/> helpers, seeded with every built-in.</summary>
    /// <param name="host">The run's host services.</param>
    /// <param name="cancellationToken">The run's cancellation token, so <c>pause(seconds)</c> stays interruptible.</param>
    /// <param name="sessionDialect">The session's language variant, or null for <see cref="JgsDialect.Jgs"/>.
    /// What a built-in does with an index, a format or a binding is decided at the call by the dialect
    /// of the code calling it (V11, ADR 0172), which starts as this one.</param>
    public static JgsEnvironment CreateGlobals(
        JGraphScriptGlobals host, CancellationToken cancellationToken = default, JgsDialect? sessionDialect = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        // The running dialect (V11, ADR 0172): one slot every registrar below captures, so a built-in
        // reads at the call the dialect of the code calling it - `find` from a .m function called
        // out of a JGS script answers 1-based - rather than the one the session was built with. The
        // interpreter that runs over this workspace swaps the slot at every body entry.
        var dialect = new JgsRunningDialect(sessionDialect ?? JgsDialect.Jgs);

        // Every built-in is registered into the layer; the scope handed back is the base workspace
        // sitting on it. `env` here is that workspace: the registrars below declare through its
        // layer and, where a body reads the environment (feval, exist, which), read the workspace.
        var layer = new JgsBuiltinLayer { Dialect = dialect };
        JgsEnvironment env = layer.Base;

        // One stream for the whole run, so `rng(7)` makes every later draw repeatable rather than
        // just the next one. Sparse used to keep a second, private generator; it shares this now.
        var random = new JgsRandomSource();

        // A new scope is a new console session: numeric display returns to its default precision.
        JgsNumberFormat.Reset();

        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        // For verbs that hand back a handle but print nothing as a bare statement (MATLAB `figure(1)`).
        void DefineSilent(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(
                new BuiltinFunction(name, body) { BindsAnsAsStatement = false }));

        // --- Constants -----------------------------------------------------------------------
        env.Builtins.RegisterConstant("pi", JgsValue.Number(System.Math.PI));
        // e is JGS's: MATLAB has none (exp(1) is its spelling), so a MATLAB script's bare e is R2025b's
        // refusal, and a file, local function or method named e is found and called as any name is
        // (open item 53). A function rather than a constant, so it ranks below them.
        env.Builtins.Register("e", JgsValue.Function(new BuiltinFunction("e", (args, line, col) =>
        {
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:UndefinedFunction", "Unrecognized function or variable 'e'.");
            }

            Arity("e", args, 0, line, col);
            return JgsValue.Number(System.Math.E);
        })
        {
            AutoCallsBare = true,
        }));
        env.Builtins.RegisterConstant("inf", JgsValue.Number(double.PositiveInfinity));
        env.Builtins.RegisterConstant("nan", JgsValue.Number(double.NaN));

        // --- Element-wise math ---------------------------------------------------------------
        //
        // Every one of these goes through MathX rather than Math1 (M81): the first three never leave
        // the reals for a real argument and carry a complex definition only so a complex argument has
        // somewhere to go, while asin, acos and log10 promote the moment an argument leaves their
        // domain. The rounding four apply their rule to both parts, which is MATLAB's answer.
        //
        // The trailing PackedMath op is the kernel that computes the real definition over a whole
        // buffer (M92) — the same arithmetic, without a delegate call per element. `round` names none
        // deliberately: MATLAB rounds away from zero and PackedMath.Round is the banker's rule, so
        // the two are different functions that happen to share a name.
        MathX(Define, "sin", System.Math.Sin, Always, Complex.Sin, PackedMath.UnaryOp.Sin);
        MathX(Define, "cos", System.Math.Cos, Always, Complex.Cos, PackedMath.UnaryOp.Cos);
        MathX(Define, "tan", System.Math.Tan, Always, Complex.Tan, PackedMath.UnaryOp.Tan);
        MathX(Define, "sinpi", SinPi, Always, SinPiComplex); // open item 374, ADR 0408
        MathX(Define, "cospi", CosPi, Always, CosPiComplex);
        MathX(Define, "asin", System.Math.Asin, InsideUnit, ComplexAsin);
        MathX(Define, "acos", System.Math.Acos, InsideUnit, ComplexAcos);
        MathX(Define, "atan", System.Math.Atan, Always, Complex.Atan);
        MathX(Define, "log10", System.Math.Log10, NonNegative, Complex.Log10, PackedMath.UnaryOp.Log10);
        MathX(Define, "floor", System.Math.Floor, Always, static z => Componentwise(z, System.Math.Floor),
            PackedMath.UnaryOp.Floor);
        MathX(Define, "ceil", System.Math.Ceiling, Always, static z => Componentwise(z, System.Math.Ceiling),
            PackedMath.UnaryOp.Ceiling);
        MathX(Define, "round", RoundAwayFromZero, Always, static z => Componentwise(z, RoundAwayFromZero));
        MathX(Define, "sign", static x => System.Math.Sign(x), Always, ComplexSign);

        // Complex-aware elementwise functions: real input behaves exactly as before, and complex
        // input takes the complex definition (abs = magnitude, angle = phase, conj = conjugate).
        // `plain` is the same answer as `complex` with the box taken off, and only the four whose
        // complex answer is always real can supply one. It is what lets abs(F) of a spectrum stay
        // in its planes: the boxed arm minted a JgsValue per element to discover it was a number.
        void MathC(string name, Func<double, double> real, Func<Complex, JgsValue> complex,
                   PackedMath.UnaryOp? vectorOp = null, Func<Complex, double>? plain = null) =>
            Define(name, (args, line, col) => { Arity(name, args, 1, line, col); return MapComplexAware(name, args[0], real, complex, line, col, vectorOp, plain); });

        MathC("abs", System.Math.Abs, static c => JgsValue.Number(Complex.Abs(c)), PackedMath.UnaryOp.Abs,
            static c => Complex.Abs(c));
        MathC("real", static x => x, static c => JgsValue.Number(c.Real), plain: static c => c.Real);
        MathC("imag", static _ => 0, static c => JgsValue.Number(c.Imaginary), plain: static c => c.Imaginary);
        MathC("angle", static x => x >= 0 ? 0 : System.Math.PI, static c => JgsValue.Number(c.Phase),
            plain: static c => c.Phase);
        MathC("conj", static x => x, static c => JgsValue.ComplexNum(Complex.Conjugate(c)));

        // Complex-producing elementwise functions (M42): real input stays on the flat real fast
        // path as long as the answer is real; sqrt(-4) and log(-1) hand back MATLAB's complex
        // results, and complex input takes the complex definition throughout. M81 moved the
        // registration helper itself into JgsBuiltins.ComplexDomain.cs so the other three files that
        // declare a Math1 of their own could reach it, and widened the family to everything else that
        // leaves the reals.
        MathX(Define, "exp", System.Math.Exp, Always, Complex.Exp, PackedMath.UnaryOp.Exp);
        MathX(Define, "log", System.Math.Log, NonNegative, Complex.Log, PackedMath.UnaryOp.Log);
        MathX(Define, "sqrt", SqrtPlusZero, NonNegative, ComplexSqrtPlusZero, PackedMath.UnaryOp.Sqrt);

        Define("pow", (args, line, col) =>
        {
            Arity("pow", args, 2, line, col);
            double exponent = Num("pow", args, 1, line, col);
            return MapNumeric("pow", args[0], x => System.Math.Pow(x, exponent), line, col);
        });

        Define("atan2", (args, line, col) =>
        {
            Arity("atan2", args, 2, line, col);
            return Zip("atan2", args[0], args[1], System.Math.Atan2, line, col);
        });

        // --- Array construction --------------------------------------------------------------
        Define("linspace", (args, line, col) =>
        {
            Arity("linspace", args, 3, line, col);
            double start = Num("linspace", args, 0, line, col);
            double stop = Num("linspace", args, 1, line, col);
            int count = Count("linspace", args, 2, line, col);
            if (count < 1)
            {
                throw new JgsRuntimeException(line, col, "linspace needs a count of at least 1.");
            }

            var result = new double[count];
            for (int i = 0; i < count; i++)
            {
                double t = count == 1 ? 0 : (double)i / (count - 1);
                result[i] = start + ((stop - start) * t);
            }

            return Numbers(result);
        });

        Define("range", (args, line, col) =>
        {
            ArityRange("range", args, 2, 3, line, col);
            double start = Num("range", args, 0, line, col);
            double stop = Num("range", args, 1, line, col);
            double step = args.Count == 3 ? Num("range", args, 2, line, col) : 1.0;
            if (step == 0)
            {
                throw new JgsRuntimeException(line, col, "range step must not be zero.");
            }

            var result = new List<double>();
            if (step > 0)
            {
                for (double v = start; v < stop; v += step)
                {
                    result.Add(v);
                }
            }
            else
            {
                for (double v = start; v > stop; v += step)
                {
                    result.Add(v);
                }
            }

            return Numbers(result.ToArray());
        });

        Define("zeros", (args, line, col) => Filled("zeros", args, 0.0, line, col));
        Define("ones", (args, line, col) => Filled("ones", args, 1.0, line, col));

        Define("rand", (args, line, col) =>
        {
            Arity("rand", args, 1, line, col);
            int count = Count("rand", args, 0, line, col);
            var result = new JgsValue[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = JgsValue.Number(random.NextDouble());
            }

            return JgsValue.Array(result);
        });

        // --- DSP and audio -------------------------------------------------------------------
        Define("fft", (args, line, col) =>
            OneDimensionalTransform("fft", args, inverse: false, line, col));

        Define("ifft", (args, line, col) =>
            OneDimensionalTransform("ifft", args, inverse: true, line, col));

        Define("fftshift", (args, line, col) =>
        {
            ArityRange("fftshift", args, 1, 2, line, col);
            return Rotated("fftshift", args, forward: true, line, col);
        });

        Define("ifftshift", (args, line, col) =>
        {
            ArityRange("ifftshift", args, 1, 2, line, col);
            return Rotated("ifftshift", args, forward: false, line, col);
        });

        env.Builtins.Register("filter", JgsValue.Function(new BuiltinFunction("filter",
            (args, line, col) => FilterAnswer(args, 1, line, col)[0])
        { MultiOutput = FilterAnswer }));

        Define("audioread", (args, line, col) =>
        {
            Arity("audioread", args, 1, line, col);
            string path = Str("audioread", args, 0, line, col);
            try
            {
                (double[] samples, int fs) = host.audioread(path);
                return JgsValue.Array([Numbers(samples), JgsValue.Number(fs)]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new JgsRuntimeException(line, col, $"audioread: cannot read '{path}': {ex.Message}");
            }
        });

        Define("sound", (args, line, col) =>
        {
            ArityRange("sound", args, 1, 2, line, col);
            int fs = args.Count == 2 ? Count("sound", args, 1, line, col) : 8192; // MATLAB's default rate
            try
            {
                host.sound(DoubleArray("sound", args, 0, line, col), fs);
            }
            catch (InvalidOperationException ex)
            {
                throw new JgsRuntimeException(line, col, ex.Message);
            }

            return JgsValue.Null;
        });

        Define("exit", (args, line, col) => Exit("exit", args, line, col));
        Define("quit", (args, line, col) => Exit("quit", args, line, col));

        // Four spellings since M87: a number of seconds, a bare wait for a key, and the on/off/query
        // switch. Only the bare one needs a window.
        Define("pause", (args, line, col) => Pause(args, cancellationToken, host.Timers, line, col));
        RegisterWaitingBuiltins(env, cancellationToken);
        RegisterUiWaitingBuiltins(env, host, cancellationToken);
        RegisterUiDialogBuiltins(env, host, cancellationToken);
        RegisterUiComponentBuiltins(env, host, cancellationToken);

        // --- Time & date ---------------------------------------------------------------------
        // A stopwatch handle is the high-resolution tick count taken relative to when these globals were
        // built — small enough to survive a round trip through a JGS number (double) without losing
        // precision. tic starts the default stopwatch and returns a handle; toc reads elapsed seconds
        // from the last bare tic or from a given handle. Dates use MATLAB serial date numbers, which are
        // .NET OLE Automation dates plus a fixed offset (so datenum(1970, 1, 1) == 719529, as in MATLAB).
        long stopwatchBase = System.Diagnostics.Stopwatch.GetTimestamp();
        double stopwatchFrequency = System.Diagnostics.Stopwatch.Frequency;
        double? defaultTicHandle = null;
        const double matlabDatenumOffset = 693960.0;

        double StopwatchTicksNow() => System.Diagnostics.Stopwatch.GetTimestamp() - stopwatchBase;

        double SerialFromComponents(double year, double month, double day, double hour, double minute, double second) =>
            new DateTime((int)System.Math.Clamp(year, 1, 9999), 1, 1)
                .AddMonths((int)month - 1)
                .AddDays(day - 1)
                .AddHours(hour)
                .AddMinutes(minute)
                .AddSeconds(second)
                .ToOADate() + matlabDatenumOffset;

        // Both auto-call on their bare names — 't0 = tic' stores a handle and 't = toc' stores the
        // elapsed seconds, not the functions. A bare 'tic' statement is silent, like MATLAB's.
        env.Builtins.Register("tic", JgsValue.Function(new BuiltinFunction("tic", (args, line, col) =>
        {
            Arity("tic", args, 0, line, col);
            double handle = StopwatchTicksNow();
            defaultTicHandle = handle;
            return JgsValue.Number(handle);
        })
        { AutoCallsBare = true, BindsAnsAsStatement = false }));

        env.Builtins.Register("toc", JgsValue.Function(new BuiltinFunction("toc", (args, line, col) =>
        {
            ArityRange("toc", args, 0, 1, line, col);
            double startTicks;
            if (args.Count == 1)
            {
                startTicks = Num("toc", args, 0, line, col);
            }
            else if (defaultTicHandle is double handle)
            {
                startTicks = handle;
            }
            else
            {
                throw new JgsRuntimeException(line, col, "toc: start a timer with tic first.");
            }

            return JgsValue.Number((StopwatchTicksNow() - startTicks) / stopwatchFrequency);
        })
        { AutoCallsBare = true }));

        // The four zero-argument clock readings auto-call on their bare names, like tic and toc above
        // and like every constant since M37. Without it `x = now` bound the *function* rather than the
        // time, so `datestr(now)` — the commonest date line anyone writes — failed complaining that it
        // had been handed a function. M64 found that by probing the surface it was about to build on.
        void DefineClock(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { AutoCallsBare = true }));

        DefineClock("clock", (args, line, col) =>
        {
            Arity("clock", args, 0, line, col);
            DateTime moment = DateTime.Now;
            return JgsValue.Array(
            [
                JgsValue.Number(moment.Year),
                JgsValue.Number(moment.Month),
                JgsValue.Number(moment.Day),
                JgsValue.Number(moment.Hour),
                JgsValue.Number(moment.Minute),
                JgsValue.Number(moment.Second + (moment.Millisecond / 1000.0)),
            ]);
        });

        DefineClock("now", (args, line, col) =>
        {
            Arity("now", args, 0, line, col);
            return JgsValue.Number(DateTime.Now.ToOADate() + matlabDatenumOffset);
        });

        Define("datenum", (args, line, col) =>
        {
            ArityRange("datenum", args, 1, 6, line, col);

            // A datetime is the shortest road to a serial date number, and the one a script that
            // mixes the new type with the old surface actually writes (M64).
            if (args.Count == 1 && args[0].IsDatetime)
            {
                double[] serials = System.Array.ConvertAll(TimeMs(args[0]), JgsTime.ToDatenum);
                return serials.Length == 1 ? JgsValue.Number(serials[0]) : Numbers(serials);
            }

            double[] components;
            if (args.Count == 1 && args[0].Type == JgsType.Array)
            {
                components = ToDoubles("datenum", args[0], line, col);
                if (components.Length is not (3 or 6))
                {
                    throw new JgsRuntimeException(line, col,
                        "datenum: a single vector must have 3 ([year, month, day]) or 6 ([..., hour, minute, second]) elements.");
                }
            }
            else if (args.Count is 3 or 6)
            {
                components = new double[args.Count];
                for (int i = 0; i < args.Count; i++)
                {
                    components[i] = Num("datenum", args, i, line, col);
                }
            }
            else
            {
                throw new JgsRuntimeException(line, col,
                    "datenum expects year, month, day (optionally hour, minute, second), or a single 3- or 6-element vector.");
            }

            double hour = components.Length > 3 ? components[3] : 0;
            double minute = components.Length > 4 ? components[4] : 0;
            double second = components.Length > 5 ? components[5] : 0;

            // A year .NET's OLE dates do not reach, before 100 or past 9999, is counted by the
            // calendar's own repeat, as a datetime is (open item 342, ADR 0375: datenum(0, 1, 1) is 1,
            // datenum(-1, 1, 1) -364; it was refused or clamped to year 1).
            if (JgsRunningDialect.ThreadIsMatlab && (components[0] < 100 || components[0] > 9999))
            {
                return JgsValue.Number(JgsTime.ToDatenum(JgsTime.FromComponents(components[0], components[1], components[2], hour, minute, second)));
            }

            return JgsValue.Number(SerialFromComponents(components[0], components[1], components[2], hour, minute, second));
        });

        Define("datestr", (args, line, col) =>
        {
            ArityRange("datestr", args, 0, 2, line, col);

            // Whatever the moments were written as, they reach the one formatter as serial date
            // numbers: datestr reads its own format language (ADR 0152) and reads it the same way
            // for a datetime as for a number, which is what R2025b does and what the two branches
            // this replaced disagreed about.
            if (args.Count >= 1 && args[0].Type == JgsType.String)
            {
                throw new JgsRuntimeException(line, col,
                    "datestr expects a serial date number or a datetime, not text.");
            }

            double[] serials = args.Count == 0
                ? [DateTime.Now.ToOADate() + matlabDatenumOffset]
                : args[0].IsDatetime
                    ? System.Array.ConvertAll(TimeMs(args[0]), JgsTime.ToDatenum)
                    : ToDoubles("datestr", args[0], line, col);

            var moments = new DateTime[serials.Length];
            var years = new int[serials.Length];
            var dayZero = new bool[serials.Length];
            for (int i = 0; i < serials.Length; i++)
            {
                double oaDate = serials[i] - matlabDatenumOffset;
                if (double.IsNaN(oaDate) || double.IsInfinity(oaDate))
                {
                    throw new JgsRuntimeException(line, col, "datestr: the serial date number is out of range.");
                }

                if (oaDate >= -657435.0 && oaDate <= 2958465.99999999)
                {
                    moments[i] = DateTime.FromOADate(oaDate);
                    years[i] = moments[i].Year;
                    continue;
                }

                if (!JgsRunningDialect.ThreadIsMatlab)
                {
                    throw new JgsRuntimeException(line, col, "datestr: the serial date number is out of range.");
                }

                // A moment before year 100 or past 9999 (open item 342, ADR 0375): read where the
                // calendar repeats, its year written as it is. A serial in [0, 1) is R2025b's day 0 of
                // January in year 0 (datevec(0) is [0 0 0 0 0 0], datestr(0) 00-Jan-0000).
                dayZero[i] = System.Math.Floor(serials[i]) == 0;
                double ms = System.Math.Round(JgsTime.FromDatenum(dayZero[i] ? serials[i] + 1 : serials[i])); // to the millisecond, as FromOADate reads one
                moments[i] = JgsTime.WallClock(ms, null, out double cycles);
                years[i] = (int)System.Math.Clamp(JgsTime.YearOf(moments[i], cycles), int.MinValue, int.MaxValue);
            }

            string shape = DatestrShape("datestr", args, moments, line, col, serials);

            // formatdate.m writes a year of two or four letters only, counted over the whole format
            // (open item 342, ADR 0375, probe p7e6: 'yyy', 'y mmm' and 'yy yyyy' are refused), reads
            // Y, D, f, h, q and s as y, d, F, H, Q and S, and refuses a field of the wrong count (open
            // item 347, ADR 0384).
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                shape = CanonicalDatestrFormat(shape, line, col);
            }

            string[] written = new string[moments.Length];
            for (int i = 0; i < moments.Length; i++)
            {
                written[i] = JgsTime.FormatDatestr(moments[i], shape, years[i], dayZero[i]);
            }
            return written.Length == 1 ? JgsValue.Str(written[0]) : PadIntoCharMatrix(written);
        });

        // datetime itself is registered by RegisterTimeBuiltins (M64), which replaced the placeholder
        // that used to live here and answer with a char row of the current time.
        DefineClock("date", (args, line, col) =>
        {
            Arity("date", args, 0, line, col);
            return JgsValue.Str(DateTime.Now.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture));
        });

        DefineClock("time", (args, line, col) =>
        {
            Arity("time", args, 0, line, col);
            return JgsValue.Number(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
        });

        Define("mod", (args, line, col) =>
        {
            Arity("mod", args, 2, line, col);
            double divisor = Num("mod", args, 1, line, col);
            // MATLAB mod: the result takes the divisor's sign (unlike C's %).
            return MapNumeric("mod", args[0], x => ScalarMod(x, divisor), line, col);
        });

        Define("size", (args, line, col) =>
        {
            if (args.Count == 0)
            {
                throw new JgsRuntimeException(line, col, "size needs a value to measure.");
            }

            // size(m, 'v') on a matfile (V6, #112): the variable's shape from the file's header.
            if (args.Count == 2 && IsMatFile(args[0]) && IsTextScalar(args[1]))
            {
                return Numbers([.. MatFileVariableDims(args[0], TextOf(args[1]), line, col).Select(static d => (double)d)]);
            }

            // A containers.Map's own size (open item 200, ADR 0351, measured): [Count 1], or one
            // number for one dimension, Count for the first and 1 past it. Its method takes one
            // dimension, a scalar, and no more.
            if (IsMatlabMapShape(args[0], out int mapCount))
            {
                if (args.Count > 2)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:maxrhs", "Too many input arguments.");
                }

                if (args.Count == 1)
                {
                    return Numbers([mapCount, 1]);
                }

                if (!(args[1].Type is JgsType.Number or JgsType.Bool || (args[1].Type == JgsType.Array && args[1].ArrayLength == 1 && !args[1].IsStringArray && !args[1].IsCharMatrix)))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:class:InvalidInputArgumentTypeSizeOrValue", "Invalid input argument for function 'size'.");
                }

                return JgsValue.Number(NumericVector("size", args[1], line, col)[0] == 1 ? mapCount : 1);
            }

            int[] dims = SizeDims(args[0]);

            // Dimensions past the value's rank are 1, exactly as in MATLAB.
            double Extent(double dim) => dim >= 1 && dim <= dims.Length ? dims[(int)dim - 1] : 1;

            if (args.Count == 1)
            {
                return JgsValue.Array(Array.ConvertAll(dims, static d => JgsValue.Number(d)));
            }

            // size(A, dim), size(A, [d1 d2]) and size(A, d1, d2) are three spellings of one question,
            // and the answer's shape follows the question's: one number in, one number out.
            var asked = new List<double>();
            for (int i = 1; i < args.Count; i++)
            {
                // A dimension outside the value's rank answers 1 rather than refusing, which is what
                // MATLAB does past the rank and what JGS callers have always got at the low end. The
                // leniency is deliberate: JGS is frozen, so a call that worked must keep working.
                foreach (double dim in NumericVector("size", args[i], line, col))
                {
                    asked.Add(dim);
                }
            }

            return asked.Count == 1
                ? JgsValue.Number(Extent(asked[0]))
                : Numbers([.. asked.Select(Extent)]);
        });

        // height and width are how a MATLAB script asks a table how big it is, and since R2020b
        // they answer for an ordinary array too — the first and second dimensions, nothing more.
        // A table's second dimension is its variable count, which is why size had to learn tables
        // at the same time: numel(T.SomeColumn) was the workaround for both.
        Define("height", (args, line, col) =>
        {
            Arity("height", args, 1, line, col);
            return JgsValue.Number(SizeDims(args[0])[0]);
        });

        Define("width", (args, line, col) =>
        {
            Arity("width", args, 1, line, col);
            int[] dims = SizeDims(args[0]);
            return JgsValue.Number(dims.Length > 1 ? dims[1] : 1);
        });

        Define("isempty", (args, line, col) =>
        {
            Arity("isempty", args, 1, line, col);

            // A containers.Map is empty when it holds no keys (open item 200, ADR 0351, measured).
            if (IsMatlabMapShape(args[0], out int mapCount))
            {
                return JgsValue.Bool(mapCount == 0);
            }

            return JgsValue.Bool(args[0].Type switch
            {
                JgsType.Null => true,
                JgsType.Array => args[0].ArrayLength == 0,
                JgsType.Cell => args[0].AsCell.Length == 0,
                // A struct with no fields is still one element, so it is not empty; a 0-by-0 struct
                // array is (M65). Before the type had a size there was nothing else to ask.
                JgsType.Struct => args[0].AsStructArray.Length == 0,
                JgsType.Object => args[0].IsObjectArray && args[0].ArrayLength == 0, // a 0-by-1 array of objects is (open item 65)
                JgsType.String => args[0].AsString.Length == 0,
                JgsType.Table => args[0].AsTable.RowCount == 0 || args[0].AsTable.ColumnCount == 0, // a 3-by-0 table is empty (open item 128)
                JgsType.Sparse => args[0].SparseExtent.Rows == 0 || args[0].SparseExtent.Cols == 0,
                _ => false,
            });
        });

        Define("disp", (args, line, col) =>
        {
            Arity("disp", args, 1, line, col);

            // A table of no variables shows nothing (open item 128, probe_128b).
            if (dialect.IsMatlab && args[0].Type == JgsType.Table && args[0].AsTable.ColumnCount == 0)
            {
                return JgsValue.Null;
            }

            // Nor does a 0-by-0 function handle (open item 379, ADR 0406, probe p379b).
            if (dialect.IsMatlab && IsEmptyFunctionHandle(args[0]))
            {
                return JgsValue.Null;
            }

            // A char matrix shows its rows, one per line, the way MATLAB's disp does and the way a
            // char row here already showed its bare text — the bracketed one-liner Display() gives is
            // for a value inside a larger message, not for the whole of what disp was asked to print.
            host.print(args[0].IsCharMatrix
                ? string.Join(System.Environment.NewLine, args[0].CharMatrixRows())
                : IsEnumerationValue(args[0]) ? EnumerationDisp(args[0]) // the names alone (stage K9, measured)
                : args[0].AsExternalOrNull() is IJgsOwnDisp own ? own.Disp() // a class's own disp (device classes plan, stage D10b)
                : dialect.IsMatlab && IsVartype(args[0]) ? VartypeDisplay(args[0])[..^1] // R2025b's subscript text (open item 128)
                : args[0].Display());
            return JgsValue.Null;
        });

        // --- Console and folder commands ------------------------------------------------------
        Define("clc", (args, line, col) =>
        {
            Arity("clc", args, 0, line, col);
            host.ClearOutput();
            return JgsValue.Null;
        });

        Define("format", (args, line, col) =>
        {
            ArityRange("format", args, 0, 1, line, col);
            if (args.Count == 0)
            {
                JgsNumberFormat.Reset();
                return JgsValue.Null;
            }

            string word = Str("format", args, 0, line, col).ToLowerInvariant();
            switch (word)
            {
                case "short" or "shortg":
                    JgsNumberFormat.Current = JgsNumberFormat.Mode.Short;
                    break;
                case "long" or "longg":
                    JgsNumberFormat.Current = JgsNumberFormat.Mode.Long;
                    break;
                case "shorte":
                    JgsNumberFormat.Current = JgsNumberFormat.Mode.ShortE;
                    break;
                case "longe":
                    JgsNumberFormat.Current = JgsNumberFormat.Mode.LongE;
                    break;
                case "compact" or "loose":
                    // The console already writes one line per result and never pads with blank
                    // lines, so the spacing words are accepted and change nothing.
                    break;
                default:
                    throw new JgsRuntimeException(line, col,
                        $"format does not recognize '{word}'. Try short, long, shortE, longE, compact, or loose.");
            }

            return JgsValue.Null;
        });

        // help prints its text when the answer is discarded and hands it back when one is asked for
        // (R2025b: h = help('pkg')); a code file's help and a package's listing are read from the
        // folders in the MATLAB dialect (packages plan, P1).
        string HelpText(IReadOnlyList<JgsValue> args, int line, int col)
        {
            // Several names are one topic, the names joined by spaces, which no file answers: R2025b's
            // help('a', 'b') is empty text, and printed it is "a b not found." (open item 310, ADR 0353).
            if (dialect.IsMatlab && args.Count > 1)
            {
                _ = HelpTopic(args, line, col);
                return string.Empty;
            }

            ArityRange("help", args, 0, 1, line, col);
            if (args.Count == 0)
            {
                return "Type help followed by a name, like: help plot\nFunctions: "
                    + string.Join(", ", JgsBuiltinCatalog.All.Select(static info => info.Name)) + "\n";
            }

            string name = Str("help", args, 0, line, col);

            // A code file on the path shadows a builtin of its name, its help included (open item 174, measured).
            if (dialect.IsMatlab && host.FunctionPath is { } shadowing && shadowing.Find(name) is not null && UserHelp(shadowing, name) is { } shadowed)
            {
                return shadowed;
            }

            JgsBuiltinInfo? info = JgsBuiltinCatalog.Find(name);
            if (info is not null)
            {
                return info.Signature + "\n  " + info.Summary + "\n";
            }

            IReadOnlyList<string> keywords = dialect.IsMatlab
                ? JgsBuiltinCatalog.MatlabKeywords
                : JgsBuiltinCatalog.Keywords;
            if (keywords.Contains(name, StringComparer.Ordinal))
            {
                return $"'{name}' is a language keyword.\n";
            }

            if (dialect.IsMatlab && host.FunctionPath is { } search && UserHelp(search, name) is { } text)
            {
                return text;
            }

            // R2025b answers a name it has no help for with no text, and prints that it was not
            // found (open item 174, measured).
            return dialect.IsMatlab ? string.Empty : $"No help found for '{name}'.\n";
        }

        // The topic help was asked for: its one name, or several joined by spaces (open item 310).
        static string HelpTopic(IReadOnlyList<JgsValue> args, int line, int col) =>
            string.Join(' ', args.Select((_, i) => Str("help", args, i, line, col)));

        env.Builtins.Register("help", JgsValue.Function(new BuiltinFunction(
            "help", (args, line, col) => JgsValue.Str(HelpText(args, line, col)))
        {
            AutoCallsBare = true,
            KnowsWhenDiscarded = true,
            BindsAnsAsStatement = false,
            MultiOutput = (args, wanted, line, col) =>
            {
                string text = HelpText(args, line, col);
                if (wanted != 0)
                {
                    return [JgsValue.Str(text)];
                }

                if (!dialect.IsMatlab)
                {
                    host.print(text.TrimEnd('\n'));
                }
                else if (text.Length == 0)
                {
                    // In -batch the documentation links print as their text (open item 174, measured).
                    string asked = HelpTopic(args, line, col);
                    host.WriteOut($"{asked} not found.\n\n    Search the documentation for {asked}\n       docsearch {asked}\n\n");
                }
                else
                {
                    host.WriteOut(text + "\n"); // R2025b prints the text and a blank line after it (measured)
                }

                return [JgsValue.Null];
            },
        }));

        // dir and ls answer when asked and print when not, so both carry KnowsWhenDiscarded: `dir` on
        // its own line is the listing a console session expects, and `d = dir(...)` is the struct
        // array (or, for ls, the char matrix) a script walks. AutoCallsBare is what makes the bare
        // word a call rather than a handle, so the discarded arm can be reached at all.
        string Queried(string name, IReadOnlyList<JgsValue> args, int line, int col)
        {
            if (args.Count > 1)
            {
                throw new JgsRuntimeException(line, col, $"{name}(pattern) expects at most one argument.");
            }

            return args.Count == 1 ? Str(name, args, 0, line, col) : string.Empty;
        }

        void DefineListing(
            string name,
            Func<JGraphScriptGlobals, string, int, int, JgsValue> answer,
            Func<JGraphScriptGlobals, string, string>? missing = null) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(
                name, (args, line, col) => answer(host, Queried(name, args, line, col), line, col))
            {
                AutoCallsBare = true,
                KnowsWhenDiscarded = true,
                MultiOutput = (args, wanted, line, col) =>
                {
                    string query = Queried(name, args, line, col);
                    if (wanted != 0)
                    {
                        return [answer(host, query, line, col)];
                    }

                    List<DirectoryEntry> entries = DirectoryEntries(host, name, query, line, col);
                    host.WriteOut(entries.Count == 0 && missing is not null
                        ? missing(host, query)
                        : FormatDirectoryListing(entries));
                    return [JgsValue.Null];
                },
            }));

        DefineListing("dir", ListDirectory);
        DefineListing("ls", ListNames, NotFoundNotice);

        // path itself is declared with the search-path builtins in RegisterPathBuiltins — the search
        // path is interpreter state, and the plain working-directory answer that used to live here
        // was shadowed by that declaration in every real session.

        // --- RF networks and transmission lines ----------------------------------------------
        // S-parameter networks are carried as tables (freq column, per-pair re/im columns, a
        // constant z0 column) so they flow through the existing table accessors; the math runs on
        // the JGraph.Signal.Rf domain type and converts back.
        Define("sparameters", (args, line, col) =>
        {
            Arity("sparameters", args, 1, line, col);
            string path = host.Resolve(Str("sparameters", args, 0, line, col));
            try
            {
                return JgsValue.Table(NetworkToTable(Touchstone.Read(path), "s"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new JgsRuntimeException(line, col, $"sparameters: cannot read '{path}': {ex.Message}");
            }
        });

        Define("rffreq", (args, line, col) =>
        {
            Arity("rffreq", args, 1, line, col);
            return NumbersCopy(TableSeries.GetNumbers(Tbl("rffreq", args, 0, line, col), "freq"));
        });

        Define("rfparam", (args, line, col) =>
        {
            Arity("rfparam", args, 3, line, col);
            Table table = Tbl("rfparam", args, 0, line, col);
            int i = Count("rfparam", args, 1, line, col);
            int j = Count("rfparam", args, 2, line, col);
            return FromComplexArray(ReadParam(table, i, j, line, col));
        });

        Define("s2z", (args, line, col) => ConvertNetwork("s2z", args, "z", NetworkConversions.SToZ, line, col));
        Define("s2y", (args, line, col) => ConvertNetwork("s2y", args, "y", NetworkConversions.SToY, line, col));
        Define("s2abcd", (args, line, col) => ConvertNetwork("s2abcd", args, "a", NetworkConversions.SToAbcd, line, col));
        Define("z2s", (args, line, col) => ConvertNetwork("z2s", args, "s", NetworkConversions.ZToS, line, col));
        Define("y2s", (args, line, col) => ConvertNetwork("y2s", args, "s", NetworkConversions.YToS, line, col));
        Define("abcd2s", (args, line, col) => ConvertNetwork("abcd2s", args, "s", NetworkConversions.AbcdToS, line, col));

        Define("cascadesparams", (args, line, col) =>
        {
            Arity("cascadesparams", args, 2, line, col);
            SParameterNetwork a = TableToNetwork(Tbl("cascadesparams", args, 0, line, col));
            SParameterNetwork b = TableToNetwork(Tbl("cascadesparams", args, 1, line, col));
            try
            {
                return JgsValue.Table(NetworkToTable(NetworkConversions.Cascade(a, b), "s"));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                throw new JgsRuntimeException(line, col, "cascadesparams: " + ex.Message);
            }
        });

        Define("gammain", (args, line, col) =>
        {
            ArityRange("gammain", args, 1, 2, line, col);
            SParameterNetwork net = TableToNetwork(Tbl("gammain", args, 0, line, col));
            Complex? zl = args.Count == 2 ? ComplexScalar("gammain", args, 1, line, col) : null;
            try
            {
                return FromComplexArray(NetworkConversions.GammaIn(net, zl));
            }
            catch (NotSupportedException ex)
            {
                throw new JgsRuntimeException(line, col, "gammain: " + ex.Message);
            }
        });

        Define("gammaout", (args, line, col) =>
        {
            ArityRange("gammaout", args, 1, 2, line, col);
            SParameterNetwork net = TableToNetwork(Tbl("gammaout", args, 0, line, col));
            Complex? zs = args.Count == 2 ? ComplexScalar("gammaout", args, 1, line, col) : null;
            try
            {
                return FromComplexArray(NetworkConversions.GammaOut(net, zs));
            }
            catch (NotSupportedException ex)
            {
                throw new JgsRuntimeException(line, col, "gammaout: " + ex.Message);
            }
        });

        Define("vswr", (args, line, col) =>
        {
            Arity("vswr", args, 1, line, col);
            return MapComplexAware("vswr", args[0],
                x => (1 + System.Math.Abs(x)) / (1 - System.Math.Abs(x)),
                c => JgsValue.Number((1 + Complex.Abs(c)) / (1 - Complex.Abs(c))), line, col);
        });

        Define("db", (args, line, col) =>
        {
            Arity("db", args, 1, line, col);
            return MapComplexAware("db", args[0],
                x => 20 * System.Math.Log10(System.Math.Abs(x)),
                c => JgsValue.Number(20 * System.Math.Log10(Complex.Abs(c))), line, col);
        });

        Define("rfplot", (args, line, col) => RfPlot(args, line, col));
        Define("smithplot", (args, line, col) => SmithPlot(args, line, col));

        Define("microstrip", (args, line, col) =>
        {
            Arity("microstrip", args, 3, line, col);
            try
            {
                (double z0, double eeff) = TransmissionLine.Microstrip(
                    Num("microstrip", args, 0, line, col),
                    Num("microstrip", args, 1, line, col),
                    Num("microstrip", args, 2, line, col));
                return JgsValue.Array([JgsValue.Number(z0), JgsValue.Number(eeff)]);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                throw new JgsRuntimeException(line, col, "microstrip: " + ex.Message);
            }
        });

        Define("microstripw", (args, line, col) =>
            LineCalc("microstripw", args, line, col, TransmissionLine.MicrostripWidth));
        Define("stripline", (args, line, col) =>
            LineCalc("stripline", args, line, col, TransmissionLine.Stripline));
        Define("striplinew", (args, line, col) =>
            LineCalc("striplinew", args, line, col, TransmissionLine.StriplineWidth));

        Define("wavelength", (args, line, col) =>
        {
            Arity("wavelength", args, 2, line, col);
            double eeff = Num("wavelength", args, 1, line, col);
            return MapNumeric("wavelength", args[0],
                f => TransmissionLine.GuidedWavelength(f, eeff), line, col);
        });

        // --- Reductions and inspection -------------------------------------------------------
        Define("length", (args, line, col) =>
        {
            Arity("length", args, 1, line, col);
            return args[0].Type switch
            {
                // MATLAB: the largest dimension (zero for anything empty), not the element count.
                // The pre-shape nested form keeps its JGS reading — a list's length is its item count.
                JgsType.Array when args[0].ArrayLength == 0 => JgsValue.Number(0),
                JgsType.Array when JgsMatrix.IsNested(args[0]) => JgsValue.Number(args[0].ArrayLength),
                JgsType.Array => JgsValue.Number(JgsMatrix.DimsOf(args[0]).Max()),
                JgsType.Cell => JgsValue.Number(args[0].AsCell.Length),
                JgsType.String => JgsValue.Number(args[0].AsString.Length),
                JgsType.External => JgsValue.Number(1), // a .NET object is 1-by-1 (ADR 0174)
                // length(m) on a containers.Map is its Count, as a double (V6.17, measured).
                JgsType.Struct when args[0].ClassName == MapClassName => JgsValue.Number(EntryCount(args[0])),
                // An empty struct array, an empty function handle among them, is zero long (open item 388, ADR 0413).
                JgsType.Struct when args[0].IsStructArray && args[0].AsStructArray.Length == 0 => JgsValue.Number(0),
                // A struct is a 1-by-1 struct array (M65), so it has a length like anything else.
                JgsType.Struct =>JgsValue.Number(System.Math.Max(args[0].Rows, args[0].Cols)),
                // An object is 1-by-1 and an array of objects its shape (open item 65).
                JgsType.Object => JgsValue.Number(args[0].IsObjectArray ? (args[0].ArrayLength == 0 ? 0 : System.Math.Max(args[0].Rows, args[0].Cols)) : 1),
                // A scalar is 1-by-1, so its longest dimension is 1 — the same answer size(7) gives.
                JgsType.Number or JgsType.Bool or JgsType.Complex => JgsValue.Number(1),
                _ => throw new JgsRuntimeException(line, col, $"length expects an array, cell, or string, but got a {args[0].TypeName}."),
            };
        });

        Define("sum", (args, line, col) => TryReduceImage("sum", args, line, col, out JgsValue imageSum)
            ? imageSum
            : TryPackedSpan(args, out NumericBuffer packedSum)
                ? JgsValue.Number(PackedMath.Sum(packedSum))
                : JgsValue.Number(ReduceKernels.GrainSum(ArrayOfNumbers("sum", args, line, col))));
        Define("mean", (args, line, col) =>
        {
            if (TryReduceImage("mean", args, line, col, out JgsValue imageMean))
            {
                return imageMean;
            }

            if (TryPackedSpan(args, out NumericBuffer packed))
            {
                // An average over nothing is NaN, not a refusal (M96b): mean([]) is NaN in MATLAB,
                // and a script that filtered its data down to nothing depends on getting a number
                // back rather than an error. Every reduction over nothing answers the same way its
                // fold's identity does — 0 for a sum, 1 for a product, NaN where there is no
                // sensible average.
                if (packed.Length == 0)
                {
                    return JgsValue.Number(double.NaN);
                }

                return JgsValue.Number(PackedMath.Sum(packed) / packed.Length);
            }

            double[] values = ArrayOfNumbers("mean", args, line, col);
            if (values.Length == 0)
            {
                return JgsValue.Number(double.NaN);
            }

            return JgsValue.Number(ReduceKernels.GrainSum(values) / values.Length);
        });

        Define("min", (args, line, col) => MinMax("min", args, line, col, takeMin: true));
        Define("max", (args, line, col) => MinMax("max", args, line, col, takeMin: false));

        Define("numel", (args, line, col) =>
        {
            if (args.Count > 1)
            {
                return JgsValue.Number(NumelIndexed(args, line, col));
            }

            Arity("numel", args, 1, line, col);
            return args[0].Type switch
            {
                JgsType.Array => JgsValue.Number(args[0].ArrayLength),
                JgsType.Cell => JgsValue.Number(args[0].AsCell.Length),
                JgsType.String => JgsValue.Number(args[0].AsString.Length),
                JgsType.Image => JgsValue.Number(args[0].AsImage.SampleCount),
                JgsType.Sparse => JgsValue.Number((double)args[0].SparseExtent.Rows * args[0].SparseExtent.Cols),
                JgsType.Struct => JgsValue.Number(args[0].AsStructArray.Length), // a struct is 1-by-1 (M65)
                JgsType.Object => JgsValue.Number(args[0].IsObjectArray ? args[0].ArrayLength : 1), // an object is 1-by-1, an array its elements (open item 65)
                JgsType.Number or JgsType.Bool or JgsType.Complex => JgsValue.Number(1), // a scalar is one element
                JgsType.External => JgsValue.Number(1), // a .NET object, a .NET array included, is 1-by-1 (ADR 0174)
                JgsType.Table when dialect.IsMatlab => JgsValue.Number((double)args[0].AsTable.RowCount * args[0].AsTable.ColumnCount), // height times width (open item 128)
                _ => throw new JgsRuntimeException(line, col, $"numel expects an array, cell, or string, but got a {args[0].TypeName}."),
            };
        });

        // --- Statistics ----------------------------------------------------------------------
        Define("std", (args, line, col) => JgsValue.Number(System.Math.Sqrt(SampleVariance("std", args, line, col))));
        Define("variance", (args, line, col) => JgsValue.Number(SampleVariance("variance", args, line, col)));

        // var is MATLAB's spelling of variance, and it takes the same weight. Both names are here
        // rather than one aliasing the other so the reduction wrapper can find each of them by name.
        Define("var", (args, line, col) => JgsValue.Number(SampleVariance("var", args, line, col)));
        // The median and the mode of nothing are NaN, for the same reason mean([]) is (M96b).
        Define("median", (args, line, col) => EmptyOrNumber(
            ArrayOfNumbers("median", args, line, col), JgsStdlib.Median));
        Define("mode", (args, line, col) => EmptyOrNumber(
            ArrayOfNumbers("mode", args, line, col), JgsStdlib.Mode));

        Define("percentile", (args, line, col) =>
        {
            Arity("percentile", args, 2, line, col);
            double p = Num("percentile", args, 1, line, col);
            if (p < 0 || p > 100)
            {
                throw new JgsRuntimeException(line, col, "percentile expects p between 0 and 100.");
            }

            double[] values = DoubleArray("percentile", args, 0, line, col);
            if (values.Length == 0)
            {
                throw new JgsRuntimeException(line, col, "percentile needs a non-empty array.");
            }

            return JgsValue.Number(JgsStdlib.Percentile(values, p));
        });

        Define("cumsum", (args, line, col) => Numbers(JgsStdlib.CumulativeSum(ArrayOfNumbers("cumsum", args, line, col))));
        Define("cumprod", (args, line, col) => Numbers(JgsStdlib.CumulativeProduct(ArrayOfNumbers("cumprod", args, line, col))));
        Define("diff", (args, line, col) => Numbers(JgsStdlib.Differences(ArrayOfNumbers("diff", args, line, col))));

        // --- Array operations ----------------------------------------------------------------
        Define("sort", (args, line, col) =>
        {
            if (args.Count == 0)
            {
                throw new JgsRuntimeException(line, col, "sort needs an array.");
            }

            ParsedArgs parsed = SortOptions.Parse(args, 1, line, col);
            bool descending = parsed.OneOf("ascend", "ascend", "descend", "asc", "desc") is "descend" or "desc";
            string missing = parsed.Word("MissingPlacement", "auto", "auto", "first", "last");
            string comparison = parsed.Word("ComparisonMethod", "auto", "auto", "real", "abs");
            return JgsValue.Array(
                SortElements(Arr("sort", parsed.Positional, 0, line, col), descending, missing, comparison, line, col)
                ?? throw new JgsRuntimeException(line, col, "sort needs an array of all numbers or all strings."));
        });

        Define("unique", (args, line, col) => UniqueParts(args, dialect, 1, line, col)[0]);

        Define("find", (args, line, col) =>
        {
            ArityRange("find", args, 1, dialect.IsMatlab ? 3 : 2, line, col);
            if (args[0].Type == JgsType.Sparse)
            {
                return args[0].IsComplexSparse
                    ? ComplexSparseFind(args[0].AsComplexSparse, 1, dialect)[0]
                    : SparseFind(args[0].AsSparse, 1, dialect, line, col)[0];
            }

            (int origin, int? wanted, bool fromEnd) = FindLimit("find", args, dialect, line, col);

            if (args[0].Type == JgsType.Array && args[0].IsPacked)
            {
                // Nonzero is truthy for numbers and bools alike (NaN != 0 is true) — same as IsTruthy.
                NumericBuffer haystack = args[0].AsBuffer;
                ReadOnlySpan<double> span = haystack.AsSpan();

                // Unlimited is the form nearly every script writes, and it is the one that can be
                // counted first and filled once (M92): a List of a few million positions spends most
                // of its time doubling and then hands over a copy of itself on the way out.
                if (wanted is null)
                {
                    NumericBuffer positions = JgsPacking.Allocate(PackedMath.CountNonZero(haystack));
                    Span<double> into = positions.AsSpan();
                    int next = 0;
                    for (int i = 0; i < span.Length; i++)
                    {
                        if (span[i] != 0)
                        {
                            into[next++] = i + origin;
                        }
                    }

                    GC.KeepAlive(haystack);
                    return FoundIndices(JgsValue.Packed(positions), args[0]);
                }

                var found = new List<double>();
                for (int i = 0; i < span.Length; i++)
                {
                    if (span[i] != 0)
                    {
                        found.Add(i + origin);
                    }
                }

                return FoundIndices(
                    NumbersCopy(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(
                        Limited(found, wanted, fromEnd))),
                    args[0]);
            }

            JgsValue[] elements = Arr("find", args, 0, line, col);
            var indices = new List<JgsValue>();
            for (int i = 0; i < elements.Length; i++)
            {
                if (elements[i].IsTruthy)
                {
                    indices.Add(JgsValue.Number(i + origin));
                }
            }

            return FoundIndices(JgsValue.Array([.. Limited(indices, wanted, fromEnd)]), args[0]);
        });

        Define("any", (args, line, col) =>
        {
            Arity("any", args, 1, line, col);
            if (args[0].Type == JgsType.Array && args[0].IsPacked)
            {
                ReadOnlySpan<double> span = args[0].AsBuffer.AsSpan();
                foreach (double v in span)
                {
                    if (v != 0)
                    {
                        return JgsValue.True;
                    }
                }

                return JgsValue.False;
            }

            return JgsValue.Bool(System.Array.Exists(Arr("any", args, 0, line, col), static v => v.IsTruthy));
        });

        Define("all", (args, line, col) =>
        {
            Arity("all", args, 1, line, col);
            if (args[0].Type == JgsType.Array && args[0].IsPacked)
            {
                ReadOnlySpan<double> span = args[0].AsBuffer.AsSpan();
                foreach (double v in span)
                {
                    if (v == 0)
                    {
                        return JgsValue.False;
                    }
                }

                return JgsValue.True; // empty is true, matching TrueForAll on an empty array
            }

            return JgsValue.Bool(System.Array.TrueForAll(Arr("all", args, 0, line, col), static v => v.IsTruthy));
        });

        Define("concat", (args, line, col) =>
        {
            if (args.Count < 2)
            {
                throw new JgsRuntimeException(line, col, $"concat expects at least 2 arguments, but got {args.Count}.");
            }

            var joined = new List<JgsValue>();
            foreach (JgsValue arg in args)
            {
                if (arg.Type == JgsType.Array)
                {
                    joined.AddRange(arg.BoxedElements());
                }
                else
                {
                    joined.Add(arg); // A scalar appends as one element: concat(a, 5).
                }
            }

            return JgsValue.Array(joined.ToArray());
        });

        Define("slice", (args, line, col) =>
        {
            ArityRange("slice", args, 2, 3, line, col);
            JgsValue[] source = Arr("slice", args, 0, line, col);
            int start = Count("slice", args, 1, line, col);
            int stop = args.Count == 3 ? Count("slice", args, 2, line, col) : source.Length;
            if (start < 0 || stop < start || stop > source.Length)
            {
                throw new JgsRuntimeException(line, col,
                    $"slice range [{start}, {stop}) is invalid for an array of length {source.Length}.");
            }

            var section = new JgsValue[stop - start];
            System.Array.Copy(source, start, section, 0, section.Length);
            return JgsValue.Array(section);
        });

        Define("indexof", (args, line, col) =>
        {
            Arity("indexof", args, 2, line, col);
            JgsValue[] elements = Arr("indexof", args, 0, line, col);
            for (int i = 0; i < elements.Length; i++)
            {
                if (JgsValue.AreEqual(elements[i], args[1]))
                {
                    return JgsValue.Number(i);
                }
            }

            return JgsValue.Number(-1);
        });

        Define("reverse", (args, line, col) =>
        {
            Arity("reverse", args, 1, line, col);

            // MATLAB's reverse is a text function — reverse('abc') is 'cba' — and flip is the one
            // for arrays. JGS had only the array form, so text is the addition (M63) and the array
            // form is kept because JGS's surface is frozen and scripts already call it.
            if (args[0].Type == JgsType.String)
            {
                char[] letters = args[0].AsString.ToCharArray();
                System.Array.Reverse(letters);
                return JgsValue.Str(new string(letters));
            }

            var reversed = (JgsValue[])Arr("reverse", args, 0, line, col).Clone();
            System.Array.Reverse(reversed);
            return JgsValue.Array(reversed);
        });

        Define("isnan", (args, line, col) =>
        {
            Arity("isnan", args, 1, line, col);
            return MapToBool("isnan", args[0], static x => double.IsNaN(x), line, col,
                static c => double.IsNaN(c.Real) || double.IsNaN(c.Imaginary), PackedMath.MaskTest.IsNaN);
        });

        Define("isequal", (args, line, col) =>
        {
            ArityRange("isequal", args, 2, int.MaxValue, line, col);

            // A custom component is its area's handle when set beside handles (U10, measured).
            static JgsValue Plain(JgsValue v) =>
                v.Type == JgsType.Object && JgsComponentContainers.TryEntry(v, out JgsHandleEntry? area) ? JgsHandleRegistry.For(area.Target) : v;
            bool mixed = args.Any(static v => v.Type == JgsType.Object) && args.Any(static v => v.Type != JgsType.Object);
            IReadOnlyList<JgsValue> compared = mixed ? [.. args.Select(Plain)] : args;
            return JgsValue.Bool(compared.Skip(1).All(v => JgsStdlib.DeepEquals(compared[0], v)));
        });

        Define("and", (args, line, col) => Logical2("and", args, line, col, static (a, b) => a && b));
        Define("or", (args, line, col) => Logical2("or", args, line, col, static (a, b) => a || b));
        Define("not", (args, line, col) =>
        {
            Arity("not", args, 1, line, col);
            if (args[0].Type != JgsType.Array)
            {
                return JgsValue.Bool(!args[0].IsTruthy);
            }

            JgsValue[] source = args[0].BoxedElements();
            var flipped = new JgsValue[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                flipped[i] = JgsValue.Bool(!source[i].IsTruthy);
            }

            return JgsValue.Array(flipped);
        });

        // --- Strings -------------------------------------------------------------------------
        Define("sprintf", (args, line, col) =>
        {
            if (args.Count < 1)
            {
                throw new JgsRuntimeException(line, col, "sprintf expects a format string first.");
            }

            args = PrintfArguments(args, 0, dialect!.IsMatlab);
            string format = Str("sprintf", args, 0, line, col);
            if (dialect!.IsMatlab)
            {
                RefusePrintfContainers(args, 1, line, col);
            }

            try
            {
                // MATLAB flattens array arguments and cycles the format over them; JGS stays strict.
                // MATLAB's answer is always a row, so nothing written is the 1-by-0 char (open item 31).
                string written = dialect!.IsMatlab
                    ? JgsSprintf.FormatMatlab(format, args.Skip(1).ToArray(), stringRules: true)
                    : JgsSprintf.Format(format, args.Skip(1).ToArray());
                return written.Length == 0 && dialect.IsMatlab ? EmptyChar(1, 0) : JgsValue.Str(written);
            }
            catch (FormatException ex)
            {
                throw new JgsRuntimeException(line, col, (ex as JgsSprintf.PrintfRefusal)?.Identifier ?? string.Empty, ex.Message);
            }
        });

        DefineSilent("fprintf", (args, line, col) =>
        {
            if (args.Count < 1)
            {
                throw new JgsRuntimeException(line, col, "fprintf expects a format string first.");
            }

            // A leading number is a file id: 1 = the console, 2 = the error console, 3+ = fopen.
            int start = 0;
            int fid = 1;
            if (args[0].Type is JgsType.Number or JgsType.Bool)
            {
                fid = (int)args[0].AsNumber;
                start = 1;
                if (args.Count < 2)
                {
                    throw new JgsRuntimeException(line, col, "fprintf expects a format string after the file id.");
                }
            }

            args = PrintfArguments(args, start, dialect!.IsMatlab);
            string format = Str("fprintf", args, start, line, col);
            if (dialect!.IsMatlab)
            {
                RefusePrintfContainers(args, start + 1, line, col);
            }

            string text;
            try
            {
                // MATLAB fprintf writes exactly what the format says — the newline comes from the
                // format's own \n, so this goes through the raw (no-newline) output seam. Array
                // arguments flatten and the format cycles under MATLAB, exactly like sprintf.
                text = dialect!.IsMatlab
                    ? JgsSprintf.FormatMatlab(format, args.Skip(start + 1).ToArray(), stringRules: true)
                    : JgsSprintf.Format(format, args.Skip(start + 1).ToArray());
            }
            catch (FormatException ex)
            {
                throw new JgsRuntimeException(line, col, (ex as JgsSprintf.PrintfRefusal)?.Identifier ?? string.Empty, ex.Message);
            }

            int written;
            switch (fid)
            {
                case 1:
                    host.WriteOut(text);
                    written = System.Text.Encoding.UTF8.GetByteCount(text);
                    break;
                case 2:
                    host.WriteErrFromCode(text); // evalc takes it, as R2025b's does (open item 318)
                    written = System.Text.Encoding.UTF8.GetByteCount(text);
                    break;
                default:
                    JGraphScriptGlobals.FileEntry entry = host.OpenFileFor(fid)
                        ?? throw new JgsRuntimeException(line, col, $"fprintf: {fid} is not an open file.");
                    byte[] bytes = entry.Encoding.GetBytes(text);
                    entry.Stream.Write(bytes, 0, bytes.Length);
                    entry.Stream.Flush(); // a reader sees the text while the file stays open, as R2025b's deployment script relies on (its help text file is built from before it is closed)
                    written = bytes.Length;
                    break;
            }

            // nbytes = fprintf(...) is a documented form; a bare fprintf still prints nothing extra,
            // which is what BindsAnsAsStatement being false is for.
            return JgsValue.Number(written);
        });

        Define("str", (args, line, col) => { Arity("str", args, 1, line, col); return JgsValue.Str(args[0].Display()); });

        Define("num", (args, line, col) =>
        {
            Arity("num", args, 1, line, col);
            // MATLAB str2double: unparseable text is NaN, so bad cells filter with isnan.
            return JgsValue.Number(double.TryParse(Str("num", args, 0, line, col).Trim(),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN);
        });

        Define("upper", (args, line, col) => CaseMapped("upper", args, static t => t.ToUpperInvariant(), line, col));
        Define("lower", (args, line, col) => CaseMapped("lower", args, static t => t.ToLowerInvariant(), line, col));
        Define("trim", (args, line, col) => { Arity("trim", args, 1, line, col); return JgsValue.Str(Str("trim", args, 0, line, col).Trim()); });

        Define("split", (args, line, col) =>
        {
            ArityRange("split", args, 1, 2, line, col);

            // MATLAB spells two different verbs the same way, and the first argument says which: text
            // splits on a separator, a calendarDuration breaks into its calendar units (M82). Asking
            // here rather than registering a second `split` is the difference between the two
            // meanings sharing a name and one of them quietly replacing the other.
            if (args.Count == 2 && IsCalendarDuration(args[0]))
            {
                return SplitCalendar(args[0], args[1], line, col);
            }

            string subject = Str("split", args, 0, line, col);
            string[] parts;
            if (args.Count == 1)
            {
                // MATLAB's default: split on runs of whitespace.
                parts = subject.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            }
            else
            {
                string separator = Str("split", args, 1, line, col);
                if (separator.Length == 0)
                {
                    throw new JgsRuntimeException(line, col, "split separator must not be empty.");
                }

                parts = subject.Split(separator, StringSplitOptions.None);
            }

            if (!dialect!.IsMatlab)
            {
                // JGS keeps the flat list it has always answered; only MATLAB has containers of text
                // to preserve, and only MATLAB reads the answer as a column.
                return JgsValue.Array(Array.ConvertAll(parts, JgsValue.Str));
            }

            // The pieces go into the container the subject arrived in — a char row into a cell, a
            // string into a string array — which is the one-to-many rule M104 already wrote down for
            // splitlines and extract. Until M121 this built a bare array of strings and left the tag
            // off, which is why `class(split('a,b', ','))` answered 'double'.
            return SpreadPieces(
                "split", ReadText(args[0], "First argument must be text.", line, col),
                [parts], "delimiters", line, col);
        });

        env.Builtins.Register("join", JgsValue.Function(new BuiltinFunction("join",
            (args, line, col) => Joined(args, dialect.IsMatlab, line, col))
        {
            // Read whole: a string(missing) delimiter answers a missing string where the bare
            // `missing` value is refused, and only the undemoted argument tells them apart.
            KeepsStringArguments = true,
        }));

        // MATLAB spells these with the interior capital, and one canonical spelling beats two.
        Define("startsWith", (args, line, col) =>
        {
            Arity("startsWith", args, 2, line, col);
            string opening = Str("startsWith", args, 0, line, col);
            if (IsOnePattern(args[1], out string oneOpening))
            {
                return JgsValue.Bool(opening.StartsWith(oneOpening, StringComparison.Ordinal));
            }

            // A plain loop rather than Array.Exists: that predicate captures `opening`, and a
            // closure built once per element is the whole cost of supporting the list.
            foreach (string pattern in PatternsOf("startsWith", args, 1, line, col))
            {
                if (opening.StartsWith(pattern, StringComparison.Ordinal))
                {
                    return JgsValue.Bool(true);
                }
            }

            return JgsValue.Bool(false);
        });

        Define("endsWith", (args, line, col) =>
        {
            Arity("endsWith", args, 2, line, col);
            string closing = Str("endsWith", args, 0, line, col);
            if (IsOnePattern(args[1], out string oneClosing))
            {
                return JgsValue.Bool(closing.EndsWith(oneClosing, StringComparison.Ordinal));
            }

            foreach (string pattern in PatternsOf("endsWith", args, 1, line, col))
            {
                if (closing.EndsWith(pattern, StringComparison.Ordinal))
                {
                    return JgsValue.Bool(true);
                }
            }

            return JgsValue.Bool(false);
        });

        Define("replace", (args, line, col) =>
        {
            Arity("replace", args, 3, line, col);
            // An empty pattern is found at every position, so replace('abc', '', 'X') is
            // 'XaXbXcX' — MATLAB's answer, and ReplacedAtOnce's, where .NET's Replace refuses it.
            if (IsOnePattern(args[1], out string onlyOld) && IsOnePattern(args[2], out string onlyNew))
            {
                return JgsValue.Str(ReplacedAtOnce(Str("replace", args, 0, line, col), [onlyOld], [onlyNew]));
            }

            string[] wanted = PatternsOf("replace", args, 1, line, col);
            return JgsValue.Str(ReplacedAtOnce(
                Str("replace", args, 0, line, col),
                wanted,
                ReplacementsFor("replace", args, 2, wanted, line, col)));
        });

        Define("contains", (args, line, col) =>
        {
            Arity("contains", args, 2, line, col);
            // Polymorphic: substring test on strings, membership test on arrays.
            if (args[0].Type == JgsType.String)
            {
                // Several patterns ask one question between them: MATLAB answers true when *any* of
                // them is in the text, which is why the loop stops at the first that is.
                string subject = args[0].AsString;
                if (IsOnePattern(args[1], out string onlyPattern))
                {
                    return JgsValue.Bool(subject.Contains(onlyPattern, StringComparison.Ordinal));
                }

                foreach (string pattern in PatternsOf("contains", args, 1, line, col))
                {
                    if (subject.Contains(pattern, StringComparison.Ordinal))
                    {
                        return JgsValue.Bool(true);
                    }
                }

                return JgsValue.Bool(false);
            }

            JgsValue[] haystack = Arr("contains", args, 0, line, col);
            return JgsValue.Bool(System.Array.Exists(haystack, v => JgsValue.AreEqual(v, args[1])));
        });

        // --- Table access --------------------------------------------------------------------
        Define("readcsv", (args, line, col) => ReadTable("readcsv", args, line, col, host.readcsv, host.readcsv));
        Define("readxlsx", (args, line, col) => ReadTable("readxlsx", args, line, col, host.readxlsx, host.readxlsx));
        Define("readtable", (args, line, col) => ReadTable("readtable", args, line, col, host.readtable, host.readtable));

        Define("colnames", (args, line, col) =>
        {
            Arity("colnames", args, 1, line, col);
            IReadOnlyList<string> names = Tbl("colnames", args, 0, line, col).ColumnNames;
            var result = new JgsValue[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                result[i] = JgsValue.Str(names[i]);
            }

            return JgsValue.Array(result);
        });

        Define("rowcount", (args, line, col) =>
        {
            Arity("rowcount", args, 1, line, col);
            return JgsValue.Number(Tbl("rowcount", args, 0, line, col).RowCount);
        });

        Define("textcolumn", (args, line, col) =>
        {
            Arity("textcolumn", args, 2, line, col);
            Table table = Tbl("textcolumn", args, 0, line, col);
            string name = Str("textcolumn", args, 1, line, col);
            if (!table.TryGetColumn(name, out TableColumn? textColumn))
            {
                throw new JgsRuntimeException(line, col,
                    $"The table has no column named '{name}'. Available: {string.Join(", ", table.ColumnNames)}.");
            }

            var result = new JgsValue[table.RowCount];
            for (int row = 0; row < result.Length; row++)
            {
                result[row] = JgsValue.Str(textColumn.IsMissing(row) ? "" : textColumn.GetText(row));
            }

            return JgsValue.Array(result);
        });

        Define("column", (args, line, col) =>
        {
            Arity("column", args, 2, line, col);
            Table table = Tbl("column", args, 0, line, col);
            string name = Str("column", args, 1, line, col);
            double[] values;
            try
            {
                values = TableSeries.GetNumbers(table, name);
            }
            catch (KeyNotFoundException ex)
            {
                throw new JgsRuntimeException(line, col, ex.Message);
            }

            // The table column may return its internal storage, so this copies — never adopts.
            return NumbersCopy(values);
        });

        // --- Output --------------------------------------------------------------------------
        Define("print", (args, line, col) =>
        {
            host.print(string.Join(" ", args.Select(a => a.Display())));
            return JgsValue.Null;
        });

        // --- Figure setup and plotting -------------------------------------------------------
        DefineSilent("figure", (args, line, col) =>
        {
            // figure(n) selects or makes figure n; a leading number is the only positional argument,
            // and everything after it is name/value. MATLAB writes the whole figure surface this way
            // — figure('Position', [...], 'Name', 'x') — so the pairs are handed to the same property
            // table set() writes through rather than to a hand-kept list of accepted names, which is
            // what makes every property the figure already answers to settable at construction.
            int first = 0;
            int? requested = null;
            if (args.Count > 0 && args[0].Type == JgsType.Number && args[0].AsNumber != System.Math.Floor(args[0].AsNumber)
                && JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? named) && named.Target is FigureModel unnumbered)
            {
                // A figure with no number (a uifigure, or one whose IntegerHandle is off): shown, and
                // made current only if its handle is visible — R2025b's figure(uf) leaves gcf alone.
                if ((args.Count - 1) % 2 != 0)
                {
                    throw new JgsRuntimeException(
                        line, col, "figure: every property after the figure number needs a value.");
                }

                if (named.HandleVisible)
                {
                    JG.Figure(JG.GetFigureNumber(unnumbered));
                }
                else
                {
                    JG.TouchFigure(unnumbered);
                }

                ShowSelectedFigure369(unnumbered);
                for (int i = 1; i < args.Count; i += 2)
                {
                    JgsGraphicsProperties.Set(named, Str("figure", args, i, line, col), args[i + 1], line, col);
                }

                return args[0];
            }

            if (args.Count > 0 && args[0].Type != JgsType.String)
            {
                requested = Count("figure", args, 0, line, col);
                if (requested < 1)
                {
                    throw new JgsRuntimeException(line, col, "Figure numbers start at 1.");
                }

                first = 1;
            }

            if ((args.Count - first) % 2 != 0)
            {
                throw new JgsRuntimeException(
                    line, col, "figure: every property after the figure number needs a value.");
            }

            // A new figure takes the root's DefaultFigure* as it is made (JG.FigureMade, open items 44 and 93).
            bool selectsExisting = false;
            if (requested is { } number)
            {
                selectsExisting = JG.FigureNumbers.Contains(number);
                JG.Figure(number);
            }
            else
            {
                JG.Figure();
            }

            FigureModel made = JG.CurrentFigure;
            JgsHandleEntry entry = JgsHandleRegistry.EntryFor(made);
            if (selectsExisting)
            {
                ShowSelectedFigure369(made);
            }

            for (int i = first; i < args.Count; i += 2)
            {
                JgsGraphicsProperties.Set(entry, Str("figure", args, i, line, col), args[i + 1], line, col);
            }

            // The size it was made with is the size its first resize is measured from (U2).
            if (requested is null)
            {
                JgsGraphicsProperties.RememberSize(made);
            }

            return JgsHandleRegistry.For(made);
        });
        DefineSilent("subplot", MatlabSubplot);
        // --- Tiled layouts (M43, made an object in M80) --------------------------------------------
        //
        // Until M80 this was three integers and a flag in this closure, which is why a script could
        // not name the layout: t.TileSpacing, nexttile(span) and tiledlayout(parent, …) all need a t.
        // The state now lives on the figure, and these two verbs are the doors to it.
        DefineSilent("tiledlayout", (args, line, col) =>
        {
            // A panel or a tab for its parent (open item 348, ADR 0382).
            if (TiledLayoutInContainer348(args, line, col) is { } inContainer)
            {
                return inContainer;
            }

            // A tiled layout for its parent: a layout in a tile (open item 380, ADR 0416).
            if (TiledLayoutInLayout380(args, line, col) is { } inLayout)
            {
                return inLayout;
            }

            (FigureModel figure, IReadOnlyList<JgsValue> rest) = PeelLayoutParent(args);
            var layout = new TiledLayoutModel();

            int given = 0;
            if (rest.Count > 0 && rest[0].Type == JgsType.String
                && !TiledLayoutOptionNames.Contains(rest[0].AsString, StringComparer.OrdinalIgnoreCase))
            {
                // tiledlayout('flow') lets the layout choose its own grid as tiles are asked for. A
                // fixed grid has to be chosen up front here, so 'flow' starts at one tile and
                // nexttile grows it — the same tiles in the same order, laid out once more often.
                string word = Str("tiledlayout", rest, 0, line, col);
                if (!word.Equals("flow", StringComparison.OrdinalIgnoreCase))
                {
                    throw new JgsRuntimeException(line, col,
                        $"tiledlayout takes a row and column count, or 'flow', but got '{word}'.");
                }

                layout.Flow = true;
                given = 1;
            }
            else if (rest.Count >= 2 && rest[0].Type != JgsType.String)
            {
                layout.Rows = Count("tiledlayout", rest, 0, line, col);
                layout.Columns = Count("tiledlayout", rest, 1, line, col);
                given = 2;
            }
            else if (rest.Count == 1)
            {
                throw new JgsRuntimeException(line, col,
                    "tiledlayout takes a row and column count, or 'flow'.");
            }

            JgsHandleEntry entry = JgsHandleRegistry.EntryFor(layout);
            foreach ((string name, JgsValue value) in Pairs("tiledlayout", rest, given, line, col))
            {
                JgsGraphicsProperties.Set(entry, name, value, line, col);
            }

            // R2025b's tiledlayout takes the axes and the layout the figure held (open item 343, ADR 0376).
            ClearForLayout(figure);
            figure.TiledLayout = layout;
            JgsGraphicsProperties.LayoutMade(layout);
            JgsGraphicsProperties.MatlabLayoutTextStyles348(layout); // R2025b's text defaults (open item 348, ADR 0382)
            return JgsHandleRegistry.For(layout);
        });
        // `ax = nexttile` with no brackets is the ordinary way to write it, so a bare name has to be
        // the tile it hands out rather than the function itself — the rule bubblesize follows, and
        // the one this verb did not need until M80 gave it something to hand back.
        env.Builtins.Register("nexttile", JgsValue.Function(new BuiltinFunction("nexttile", (args, line, col) =>
        {
            (TiledLayoutModel? named, IReadOnlyList<JgsValue> rest) = PeelLayout(args);
            TiledLayoutModel layout = named ?? CurrentLayout();
            SelectLayoutFigure369(named);
            if (named is not null && !ReferenceEquals(named.Root, JG.CurrentFigure.TiledLayout) // a nested one's nest (open item 380)
                && JgsGraphicsProperties.ContainerOfLayout348(named.Root) is null) // a panel's layout (open item 348, ADR 0382)
            {
                throw new JgsRuntimeException(line, col,
                    "nexttile(t, …) names a layout that is not the current figure's.");
            }

            ArityRange("nexttile", rest, 0, 2, line, col);

            // A span is a pair; a location is one number. Two arguments are always a location and a
            // span, which is the only reading that tells nexttile(2) from nexttile([1 2]).
            int rowSpan = 1;
            int columnSpan = 1;
            int? location = null;
            for (int i = 0; i < rest.Count; i++)
            {
                double[] given = ToDoubles("nexttile", rest[i], line, col);
                if (given.Length == 2 && (i > 0 || rest.Count == 1))
                {
                    rowSpan = WholeNumber("nexttile: span", given[0], line, col);
                    columnSpan = WholeNumber("nexttile: span", given[1], line, col);
                }
                else if (given.Length == 1)
                {
                    location = WholeNumber("nexttile: tilelocation", given[0], line, col);
                }
                else
                {
                    throw new JgsRuntimeException(line, col,
                        "nexttile takes a tile number, a [rows cols] span, or both.");
                }
            }

            return JgsHandleRegistry.For(PlaceTile(layout, location, rowSpan, columnSpan));
        })
        { BindsAnsAsStatement = false, AutoCallsBare = true }));

        // axis: the aspect/limits words plus the [xmin xmax ymin ymax] vector form.
        Define("axis", OnAxesArray((args, line, col) =>
        {
            ArityRange("axis", args, 0, 1, line, col);
            if (args.Count == 1 && args[0].Type == JgsType.String)
            {
                switch (args[0].AsString)
                {
                    case "image" or "equal" or "square":
                        JG.Gca().EqualAspect = true;
                        break;
                    case "normal":
                        JG.Gca().EqualAspect = false;
                        break;
                    // tight and padded are the limit-fitting policies M73 made real; they land on
                    // every ruler so the whole box tightens at once, as MATLAB's word does.
                    case "tight":
                        SetLimitMethod(JG.Gca(), Core.Model.LimitMethod.Tight);
                        break;
                    case "padded":
                        SetLimitMethod(JG.Gca(), Core.Model.LimitMethod.Padded);
                        break;
                    // MATLAB's own division of labour: Visible governs the axes' furniture — its
                    // background, rulers, ticks, grid and the two axis labels — and never its
                    // children or its title, so `axis off` clears the frame and leaves the picture.
                    case "off":
                        JG.Gca().Visible = false;
                        break;
                    case "on":
                        JG.Gca().Visible = true;
                        break;
                    case "ij" or "xy":
                        JG.Gca().PrimaryYAxis.Inverted = args[0].AsString == "ij";
                        break;
                    case "auto" or "manual":
                        JG.Gca().RecomputeDataBounds();
                        foreach (var ruler in JG.Gca().XAxes.Concat(JG.Gca().YAxes).Append(JG.Gca().ZAxis))
                            ruler.AutoScale = args[0].AsString == "auto";
                        break;

                    // vis3d stops MATLAB's box from being refitted as the camera turns. This
                    // projection refits every frame by design, so the word is accepted and the
                    // divergence is recorded rather than pretended away.
                    case "vis3d":
                        break;
                    default:
                        throw new JgsRuntimeException(line, col, $"axis: unknown option '{args[0].AsString}'.");
                }

                return JgsValue.Null;
            }

            if (args.Count == 0)
            {
                var axes = JG.Gca(); axes.RecomputeDataBounds();
                var limits = new List<double> { axes.PrimaryXAxis.Range.Min,axes.PrimaryXAxis.Range.Max,axes.PrimaryYAxis.Range.Min,axes.PrimaryYAxis.Range.Max };
                if (axes.Is3D) limits.AddRange([axes.ZAxis.Range.Min,axes.ZAxis.Range.Max]);
                return JgsMatrix.FromColumnMajor(limits.ToArray(),1,limits.Count);
            }
            if (args.Count == 1)
            {
                // MATLAB's three vector lengths, each a prefix of the next: the box in the plane,
                // the box in space, and the box plus the range the colormap is stretched over. A
                // script that draws a surface reaches for the six-element form to pin the height
                // axis, which is the whole reason it exists.
                double[] limits = ToDoubles("axis", args[0], line, col);
                if (limits.Length is not (4 or 6 or 8))
                {
                    throw new JgsRuntimeException(line, col,
                        "axis expects [xmin xmax ymin ymax], [xmin xmax ymin ymax zmin zmax], "
                        + "or [xmin xmax ymin ymax zmin zmax cmin cmax].");
                }

                JG.XLim(limits[0], limits[1]);
                JG.YLim(limits[2], limits[3]);
                if (limits.Length >= 6)
                {
                    JG.ZLim(limits[4], limits[5]);
                }

                if (limits.Length == 8)
                {
                    JG.CLim(limits[6], limits[7]);
                }
            }

            return JgsValue.Null;
        }));

        // shading: MATLAB drives this through the surface's FaceColor and EdgeColor, and so does
        // JGraph -- 'faceted' is flat faces with grid lines, 'flat' drops the lines, and 'interp'
        // additionally colors each corner and interpolates between them. A mesh keeps its lines
        // whatever the mode, since without them there would be nothing left to draw.
        // shading(ax, mode) names its axes (open item 167: pcolor's probes shade one).
        DefineSilent("shading", OnNamedAxes((args, line, col) =>
        {
            ArityRange("shading", args, 0, 1, line, col);
            string mode = args.Count == 1 ? args[0].AsString.ToLowerInvariant() : "faceted";
            SurfaceShading shading = mode switch
            {
                "faceted" or "flat" => SurfaceShading.Flat,
                "interp" => SurfaceShading.Interp,
                _ => throw new JgsRuntimeException(line, col, $"shading: unknown mode '{mode}'."),
            };

            // MATLAB's shading sorts an axes' surfaces into meshes and the rest by the same test
            // hidden uses, and a mesh takes only the edge half of the word: `shading interp` on a
            // mesh interpolates its wires and leaves its faces the background they were painted.
            // Without the test the verb filled every mesh in the axes and took the mesh away.
            AxesModel shaded = JG.Gca();
            foreach (SurfacePlot surface in shaded.Plots.OfType<SurfacePlot>())
            {
                surface.Shading = shading;
                if (IsMeshLike(shaded, surface))
                {
                    continue;
                }

                surface.Style = mode == "faceted" ? SurfaceStyle.FilledWithWireframe : SurfaceStyle.Filled;

                // R2025b's faceted edges are black; an edge left to the colormap stays as it reads here.
                if (mode == "faceted" && surface.EdgeColor is not null && JgsRunningDialect.ThreadIsMatlab)
                {
                    surface.EdgeColor = new JGraph.Core.Drawing.Color(0, 0, 0);
                }
            }

            return JgsValue.Null;
        }));

        // lighting: MATLAB's per-surface FaceLighting. 'none' opts a surface out; the other two decide
        // whether a facet takes one normal or interpolates its corners'. Nothing shows until a light
        // exists -- as in MATLAB, where a surf is flat colormap color until then.
        DefineSilent("lighting", (args, line, col) =>
        {
            ArityRange("lighting", args, 0, 1, line, col);
            string mode = args.Count == 1 ? args[0].AsString.ToLowerInvariant() : "flat";
            SurfaceLighting lighting = mode switch
            {
                "none" => SurfaceLighting.None,
                "flat" => SurfaceLighting.Flat,

                // MATLAB dropped Phong shading but still takes the word; it maps onto gouraud.
                "gouraud" or "phong" => SurfaceLighting.Gouraud,
                _ => throw new JgsRuntimeException(line, col, $"lighting: unknown mode '{mode}'."),
            };

            // Every lit object in the axes, not every surface: M72 gave patches the same shading, and
            // a verb that reached only one of the two classes is how an isosurface stayed flat while
            // the surf beside it lit up.
            foreach (ILitObject lit in JG.Gca().Plots.OfType<ILitObject>())
            {
                lit.FaceLighting = lighting;
            }

            return JgsValue.Null;
        });

        // material: the five reflectance coefficients, by preset name or as MATLAB's vector.
        DefineSilent("material", (args, line, col) =>
        {
            ArityRange("material", args, 0, 1, line, col);
            LightingModel material;
            if (args.Count == 0 || args[0].Type == JgsType.String)
            {
                string name = args.Count == 0 ? "default" : args[0].AsString;
                if (!LightingModel.TryGetByName(name, out material))
                {
                    throw new JgsRuntimeException(
                        line, col, $"material: unknown preset '{name}'. Use shiny, dull, metal, or default.");
                }
            }
            else
            {
                double[] v = ToDoubles("material", args[0], line, col);
                if (v.Length is < 3 or > 5)
                {
                    throw new JgsRuntimeException(
                        line,
                        col,
                        "material expects [ka kd ks], optionally with the specular exponent and color reflectance.");
                }

                LightingModel fallback = LightingModel.Default;
                material = new LightingModel(
                    v[0],
                    v[1],
                    v[2],
                    v.Length > 3 ? v[3] : fallback.SpecularExponent,
                    v.Length > 4 ? v[4] : fallback.SpecularColorReflectance);
            }

            foreach (ILitObject lit in JG.Gca().Plots.OfType<ILitObject>())
            {
                lit.Material = material;
            }

            return JgsValue.Null;
        });

        DefineSilent("light", Making(LightMade, OnNamedAxes((args, line, col) =>
        {
            var light = new LightModel();
            ApplyLightOptions("light", light, args, 0, line, col);
            JG.Gca().Lights.Add(light);
            return JgsHandleRegistry.For(light);
        })));

        // lightangle(az, el) places a light on the same spherical convention view() uses, so the two
        // read the same way: azimuth about the vertical axis, elevation toward the viewer.
        DefineSilent("lightangle", (args, line, col) =>
        {
            ArityRange("lightangle", args, 2, 2, line, col);
            double az = NumOf("lightangle: az", args[0], line, col) * System.Math.PI / 180;
            double el = NumOf("lightangle: el", args[1], line, col) * System.Math.PI / 180;
            JG.Gca().Lights.Add(new LightModel
            {
                Name = "Lightangle",
                Position = new Vector3D(
                    System.Math.Cos(el) * System.Math.Sin(az),
                    -System.Math.Cos(el) * System.Math.Cos(az),
                    System.Math.Sin(el)),
            });

            return JgsValue.Null;
        });

        // camlight: a light positioned relative to the camera -- 30 degrees right and up by default,
        // headlight for straight down the view axis. One documented divergence from MATLAB, which
        // freezes the world position at the call and so leaves its highlight behind on the first
        // drag: this light follows the camera, which is the useful reading for a figure you rotate.
        DefineSilent("camlight", (args, line, col) =>
        {
            ArityRange("camlight", args, 0, 3, line, col);
            double az = 30;
            double el = 30;
            var style = LightStyle.Infinite;
            int i = 0;

            if (i < args.Count && args[i].Type != JgsType.String)
            {
                if (args.Count - i < 2)
                {
                    throw new JgsRuntimeException(line, col, "camlight expects camlight(az, el).");
                }

                az = NumOf("camlight: az", args[i], line, col);
                el = NumOf("camlight: el", args[i + 1], line, col);
                i += 2;
            }
            else if (i < args.Count && !IsLightStyleWord(args[i].AsString))
            {
                switch (args[i].AsString.ToLowerInvariant())
                {
                    case "right":
                        break;
                    case "left":
                        az = -30;
                        break;
                    case "headlight":
                        az = 0;
                        el = 0;
                        break;
                    default:
                        throw new JgsRuntimeException(
                            line, col, $"camlight: unknown position '{args[i].AsString}'. Use right, left, or headlight.");
                }

                i++;
            }

            if (i < args.Count)
            {
                style = ParseLightStyle("camlight", args[i], line, col);
                i++;
            }

            if (i != args.Count)
            {
                throw new JgsRuntimeException(line, col, "camlight: too many arguments.");
            }

            JG.Gca().Lights.Add(new LightModel
            {
                Name = "Camlight",
                FollowsCamera = true,
                Style = style,
                Position = CameraLightPosition(az, el),
            });

            return JgsValue.Null;
        });

        DefineSilent("rotate3d", (args, line, col) =>
        {
            ArityRange("rotate3d", args, 0, 1, line, col);
            return JgsValue.Null;
        });

        // Silent: MATLAB's close answers whether the figures went only when an output is asked for,
        // so the bare command form — `close all` at the top of a script — prints nothing.
        DefineSilent("close", (args, line, col) =>
        {
            // close(v) on a VideoWriter finishes its file. It is told from close(figureNumber) by the
            // argument's class rather than by counting, so neither verb has to know about the other.
            if (TryCloseVideoWriter(host, args, line, col))
            {
                return JgsValue.Null;
            }

            // close(d) on a uiprogressdlg takes the dialog off its figure (U5).
            if (args.Count == 1 && args[0].Type == JgsType.Number
                && JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? dialog) && dialog.Target is UiOverlayModel overlay)
            {
                RemoveOverlay(overlay);
                JgsHandleRegistry.DropUnreachable();
                return JgsValue.Null;
            }

            JgsValue answer = CloseFigures(host, args, line, col);

            // Closing retires a figure, so every handle into it now names nothing. Letting go of them
            // here is what stops a long console session from holding on to every figure it ever drew.
            JgsHandleRegistry.DropUnreachable();
            return answer;
        });

        JgsValue CloseFigures(JGraphScriptGlobals graphicsHost, IReadOnlyList<JgsValue> args, int line, int col)
        {
            bool force = args.Any(a => a.Type == JgsType.String && a.AsString.Equals("force",StringComparison.OrdinalIgnoreCase));
            bool hidden = args.Any(a => a.Type == JgsType.String && a.AsString.Equals("hidden",StringComparison.OrdinalIgnoreCase));
            var inputs = args.Where(a => a.Type != JgsType.String || !new[] { "force", "hidden" }.Contains(a.AsString.ToLowerInvariant())).ToArray();
            var numbers = new List<int>();
            if (inputs.Length == 0) { if (JG.FigureNumbers.Count > 0) numbers.Add(JG.CurrentFigureNumber); }
            foreach (var input in inputs)
            {
                if (input.Type == JgsType.String)
                {
                    bool all = input.AsString.Equals("all",StringComparison.OrdinalIgnoreCase);
                    foreach (int n in JG.FigureNumbers)
                        if (JG.TryGetFigure(n,out var f) && (all || f.Name == input.AsString)
                            && (!all || hidden || force || !JgsHandleRegistry.TryGetEntry(f,out var e) || e.HandleVisible)) numbers.Add(n);
                }
                else foreach (double n in ToDoubles("close",input,line,col))
                {
                    // A handle, which for a numbered figure is its number and for any other is not.
                    if (!JgsHandleRegistry.TryGet(JgsValue.Number(n), out var named) || named.Target is not FigureModel closing)
                        throw JgsRunningDialect.ThreadIsMatlab
                            ? new JgsRuntimeException(line,col,"MATLAB:close:InvalidFigureHandle","Invalid figure handle.") // open item 83, measured
                            : new JgsRuntimeException(line,col,$"There is no figure {n} to close.");
                    numbers.Add(JG.GetFigureNumber(closing));
                }
            }
            bool success = true;
            foreach (int n in numbers.Distinct())
            {
                if (!JG.TryGetFigure(n,out var f)) continue;
                if (!force && JgsHandleRegistry.TryGetEntry(f,out var e) && e.CloseRequestFcn is not null)
                {
                    // Any of the three forms, run by the dispatcher with R2025b's event data (U1).
                    JgsCallbackDispatcher.Current?.FireCloseRequest(f);
                }
                else graphicsHost.CloseFigure(n);
                success &= !JG.TryGetFigure(n,out _);
            }
            return JgsValue.Number(success ? 1 : 0);
        }

        // The default close a CloseRequestFcn opts back into: deletes the figure whose callback is
        // running, or the current figure when called outside one — never asking CloseRequestFcn
        // again, or a callback whose body is closereq would ask itself forever. AutoCallsBare,
        // because its natural spelling is the bare word — @(src, event) closereq — and a bare name
        // in expression position is otherwise the function rather than a call of it.
        env.Builtins.Register("closereq", JgsValue.Function(new BuiltinFunction("closereq", (args, line, col) =>
        {
            Arity("closereq", args, 0, line, col);
            FigureModel? figure = FigureOf(JgsGraphicsCallbackState.CallbackObject);
            int number = figure is not null ? JG.GetFigureNumber(figure) : JG.CurrentFigureNumber;
            if (number > 0)
            {
                host.CloseFigure(number);
                JgsHandleRegistry.DropUnreachable();
            }

            return JgsValue.Null;
        })
        { AutoCallsBare = true, BindsAnsAsStatement = false }));

        DefineSilent("clf", (args,line,col) =>
        {
            ArityRange("clf",args,0,2,line,col);
            bool reset = args.Count > 0 && args[^1].Type == JgsType.String && args[^1].AsString.Equals("reset",StringComparison.OrdinalIgnoreCase);
            var rest = reset ? args.Take(args.Count-1).ToArray() : args.ToArray();
            if (rest.Length > 1) throw new JgsRuntimeException(line,col,"clf expects a figure and optional reset.");
            var figures = rest.Length == 0 ? new[] { JG.CurrentFigure } : ToDoubles("clf",rest[0],line,col).Select(n =>
                JgsHandleRegistry.TryGet(JgsValue.Number(n), out var named) && named.Target is FigureModel f ? f
                    : throw new JgsRuntimeException(line,col,$"There is no figure {n} to clear.")).ToArray();
            foreach (FigureModel figure in figures)
            {
            foreach (var child in JgsGraphicsProperties.ChildrenOf(figure).ToArray())
                // R2025b's clf reset lists the pane its axes made again at once (open item 343, ADR 0376; p7fc).
                if (reset && child is JgsAnnotationPane { InContainer: false } kept && JgsRunningDialect.ThreadIsMatlab && JgsAnnotationPane.CameWithAxes(figure))
                    foreach (var shape in JgsGraphicsProperties.ChildrenOf(kept).ToArray()) Remove(shape,host);
                // A pane no listing has minted is hidden all the same: a plain clf keeps it (ADR 0376; p7fc's pane_clf).
                else if (reset || (!JgsHandleRegistry.TryGetEntry(child,out var e) ? child is not JgsAnnotationPane : e.HandleVisible)) Remove(child,host);
                // A plain clf keeps the hidden annotation pane and deletes what is in it (open item 143, pa_pane).
                else if (child is JgsAnnotationPane pane)
                    foreach (var shape in JgsGraphicsProperties.ChildrenOf(pane).ToArray())
                        if (!JgsHandleRegistry.TryGetEntry(shape,out var s) || s.HandleVisible) Remove(shape,host);
            if (reset)
            {
                var fresh = new FigureModel();
                foreach (var property in typeof(FigureModel).GetProperties())
                    // R2025b's clf reset keeps MenuBar too (open item 326, ADR 0372; probe p6j).
                    if (property.CanWrite && property.Name is not ("Position" or "Size" or "PaperUnits" or "PaperPosition" or "PositionSpecified" or "ToolBar" or "WindowState" or "SelectionType" or "CurrentPointPx" or "IsUiFigure" or "IntegerHandle" or "Units" or "ComponentFrameInFlight")
                        && !(property.Name == "MenuBar" && JgsRunningDialect.ThreadIsMatlab))
                        property.SetValue(figure,property.GetValue(fresh));
                JgsHandleRegistry.ResetEntry(figure);
            }
            figure.TiledLayout = null;
            }
            JgsHandleRegistry.DropUnreachable();
            return rest.Length > 0 ? rest[0] : JgsHandleRegistry.For(figures[0]);
        });

        // Like gca below, the bare name has to be the answer: findobj(gcf, …) must be handed the
        // figure, not the function that would find it.
        env.Builtins.Register("gcf", JgsValue.Function(new BuiltinFunction("gcf", (args, line, col) =>
        {
            Arity("gcf", args, 0, line, col);

            // The current figure, or a new one: a figure whose handle is hidden is never it (U2).
            JG.ReselectCurrent();
            return JgsHandleRegistry.For(JG.CurrentFigure);
        })
        { AutoCallsBare = true }));

        // gca creates the figure and axes MATLAB would and hands back a handle on them, so both
        // `gca; xlabel('t')` and `ax = gca; xlabel(ax, 't')` behave the same way. Auto-calling on
        // the bare name is what makes the second form an axes rather than the builtin itself.
        env.Builtins.Register("gca", JgsValue.Function(new BuiltinFunction("gca", (args, line, col) =>
        {
            Arity("gca", args, 0, line, col);
            return JgsHandleRegistry.For(JG.Gca());
        })
        { AutoCallsBare = true, BindsAnsAsStatement = false }));

        // Every drawing verb hands back a handle and prints nothing as a bare statement, which is
        // MATLAB's rule: `plot(x, y)` on its own draws, and only `h = plot(x, y)` keeps the handle.
        // Registering them with Define instead would echo `ans = 1000000.5` at every unsuppressed
        // call — which is what `plot` did before M54, the one verb that already returned a handle.
        DefineSilent("plot", Making(PlotArgumentsMade, (args, line, col) => Plot(args, dialect, line, col)));
        DefineSilent("scatter", Making(ScatterMade, (args, line, col) => Scatter(args, line, col)));
        DefineSilent("stem", Making(StemMade, OnNamedAxes((args, line, col) => Stem(args, dialect, line, col))));
        DefineSilent("histogram", Making(HistogramMade, OnNamedAxes((args, line, col) => Histogram(args, line, col)))); // histogram(ax, x)

        // hist draws when nobody wanted the numbers and counts when somebody did, which is why it
        // is told when its answer is thrown away (M53 wave J's rule for ecdf).
        env.Builtins.Register("hist", JgsValue.Function(new BuiltinFunction("hist",
            (args, line, col) => Hist(args, 1, line, col)[0])
        {
            MultiOutput = Hist,
            KnowsWhenDiscarded = true,
            BindsAnsAsStatement = false,
        }));
        DefineSilent("errorbar", Making(ErrorBarMade, OnNamedAxes((args, line, col) => ErrorBar(args, line, col))));

        // --- 3D surfaces, contours, and images -----------------------------------------------
        Define("meshgrid", (args, line, col) => Grids("meshgrid", args, line, col));
        Define("ndgrid", (args, line, col) => Grids("ndgrid", args, line, col));

        DefineSilent("surf", OnNamedAxes((args, line, col) => Surface3D("surf", args, line, col,
            (x, y, z) => JG.Surf(x, y, z), z => JG.Surf(z), (x, y, z) => JG.Surf(x, y, z))));
        DefineSilent("mesh", OnNamedAxes((args, line, col) => Surface3D("mesh", args, line, col,
            (x, y, z) => JG.Mesh(x, y, z), z => JG.Mesh(z), (x, y, z) => JG.Mesh(x, y, z))));
        // R2025b's meshc is a mesh and a contour on the floor (open item 112); JGS's one surface
        // draws its own floor contours.
        DefineSilent("meshc", OnNamedAxes((args, line, col) => JgsRunningDialect.ThreadIsMatlab
            ? MatlabSurfaceWithContour("meshc", wireframe: true, args, line, col)
            : Surface3D("meshc", args, line, col,
                (x, y, z) => JG.MeshC(x, y, z),
                z =>
                {
                    SurfacePlot surface = JG.Mesh(z);
                    surface.ShowContourBelow = true;
                    return surface;
                },
                (x, y, z) => JG.MeshC(x, y, z))));

        // contour, contourf and contour3 are registered by RegisterDecorationBuiltins, which runs
        // later and wins. The pair that stood here was shadowed and never ran — found by M70 when
        // the target-form verifier reported a failure whose message came from the other body.

        DefineSilent("imagesc", Making(ImageMade, OnNamedAxes(
            (args, line, col) => DrawImage("imagesc", args, scaled: true, line, col))));

        DefineSilent("pcolor", Making(PcolorMade, OnNamedAxes((args, line, col) =>
        {
            // R2025b's pcolor is a flat surface (open item 167); a JGS script keeps its heatmap.
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                return MatlabPcolor(args, line, col);
            }

            ArityRange("pcolor", args, 1, 3, line, col);
            if (args.Count == 1)
            {
                // pcolor(C) lays the cells out on their own column and row numbers, which is the
                // grid meshgrid would have made. MATLAB documents it; this refused it until M70.
                double[,] cells = Matrix("pcolor", args, 0, line, col);
                return Handle(JG.Pcolor(
                    Ramp1(cells.GetLength(1)), Ramp1(cells.GetLength(0)), cells));
            }

            Arity("pcolor", args, 3, line, col);
            return Handle(JG.Pcolor(
                DoubleArray("pcolor", args, 0, line, col),
                DoubleArray("pcolor", args, 1, line, col),
                Matrix("pcolor", args, 2, line, col)));
        })));

        Define("zlabel", (args, line, col) => { Arity("zlabel", args, 1, line, col); JG.ZLabel(Str("zlabel", args, 0, line, col)); return JgsValue.Null; });
        // [az, el] = view(…) answers the two angles apart (open item 110).
        env.Builtins.Register("view", JgsValue.Function(
            new BuiltinFunction("view", OnNamedAxes(View))
            {
                AutoCallsBare = true,
                TakesOutputCount = true,
                MultiOutput = OnNamedAxesOutputs((args, wanted, line, col) =>
                {
                    JgsValue angles = View(args, line, col);
                    return wanted < 2 || angles.Type != JgsType.Array
                        ? [angles]
                        : [JgsValue.Number(angles.ElementAt(0).AsNumber), JgsValue.Number(angles.ElementAt(1).AsNumber)];
                }),
            }));

        // Bare `m = colormap` is the read, the way `x = eps` is a number (M37's AutoCallsBare);
        // the callee position stays exempt, so colormap(jet) still calls. The output count is
        // part of what it does (open item 293, ADR 0361): `c = colormap('gray')` answers the map
        // it set, as colormap.m's `if nargout == 1` does, and a statement that sets prints nothing.
        JgsValue[] ColormapCall(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
        {
            ArityRange("colormap", args, 0, 2, line, col);

            // A leading handle names what the map belongs to: an axes, or the figure whose axes fall
            // back on it. Without one it is the current figure in the MATLAB dialect, as colormap.m's
            // gcf is (ADR 0361), and the current axes in JGS, which is what it has always been.
            GraphObject? target = null;
            IReadOnlyList<JgsValue> rest = args;
            if (args.Count > 0 && args[0].Type != JgsType.String
                && JgsHandleRegistry.TryGet(args[0], out JgsHandleEntry? entry)
                && entry.Target is FigureModel or AxesModel)
            {
                target = entry.Target;
                rest = args.Skip(1).ToList();
            }
            else if (args.Count == 2)
            {
                throw new JgsRuntimeException(line, col,
                    "colormap(target, map) expects a figure or axes handle as its first argument.");
            }

            Colormap Held() => target switch
            {
                FigureModel figure => figure.Colormap ?? Colormap.Parula,
                AxesModel axes => axes.ResolveColormap() ?? Colormap.Parula,
                _ => dialect.IsMatlab ? JG.CurrentFigure.Colormap ?? Colormap.Parula : JG.CurrentColormap(),
            };

            // No map reads one back, which is what makes rgbplot(colormap) and
            // colormap(flipud(colormap)) mean anything.
            if (rest.Count == 0)
            {
                return [ColormapRowsOf(Held())];
            }

            try
            {
                Colormap chosen = rest[0].Type == JgsType.String
                    ? dialect.IsMatlab
                        ? MatlabNamedColormap(Str("colormap", rest, 0, line, col), line, col)
                        : NamedColormap(Str("colormap", rest, 0, line, col), line, col)

                    // An m-by-3 table of components in [0, 1], which is what every generator returns
                    // and so what `colormap(parula(64))` and `colormap(flipud(gray))` hand over.
                    : Colormap.FromRows("custom", Matrix("colormap", rest, 0, line, col));

                switch (target)
                {
                    case FigureModel figure:
                        SetFigureColormap(figure, chosen);
                        break;

                    case AxesModel axes:
                        axes.Colormap = chosen;
                        ReseedPlots(axes);
                        break;

                    default:
                        if (dialect.IsMatlab)
                        {
                            FigureModel current = JG.CurrentFigure;
                            target = current;
                            SetFigureColormap(current, chosen);
                        }
                        else
                        {
                            JG.Colormap(chosen);
                        }

                        break;
                }
            }
            catch (ArgumentException ex)
            {
                throw new JgsRuntimeException(line, col, ex.Message);
            }

            return wanted == 0 ? [] : [ColormapRowsOf(Held())];
        }

        env.Builtins.Register("colormap", JgsValue.Function(new BuiltinFunction(
            "colormap", (args, line, col) => ColormapCall(args, 1, line, col)[0])
        {
            AutoCallsBare = true,
            MultiOutput = ColormapCall,
            TakesOutputCount = true,
        }));

        // AutoCallsBare because 'h = colorbar;' — no parentheses, and the handle kept — is how MATLAB
        // documents it and how a script reaches the bar to label it. Without it the bare name bound
        // the builtin itself, so h was a function and every later property write refused.
        env.Builtins.Register("colorbar", JgsValue.Function(new BuiltinFunction("colorbar", OnNamedAxes((args, line, col) =>
        {
            JgsHandleEntry entry = JgsHandleRegistry.EntryFor(JG.Gca().Colorbar);

            // A new colour bar's own Tag in R2025b is 'Colorbar' (open item 326, ADR 0372); a pair
            // in the call writes over it.
            if (JgsRunningDialect.ThreadIsMatlab && !JG.Gca().Colorbar.Visible)
            {
                JG.Gca().Colorbar.Tag = "Colorbar";
            }

            if (args.Count >= 2 && args.Count % 2 == 0)
            {
                for (int i = 0; i < args.Count; i += 2)
                {
                    JgsGraphicsProperties.Set(entry, Str("colorbar", args, i, line, col), args[i + 1], line, col);
                }
                JG.Colorbar();
            }
            else if (args.Count == 1 && IsTextScalar(args[0])
                && TextOf(args[0]).ToLowerInvariant() is not ("on" or "off" or "toggle"))
            {
                if (TextOf(args[0]).Equals("delete", StringComparison.OrdinalIgnoreCase))
                {
                    JG.Colorbar(false);
                }
                else
                {
                    JgsGraphicsProperties.Set(entry, "Location", args[0], line, col);
                    JG.Colorbar();
                }
            }
            else
            {
                ArityRange("colorbar", args, 0, 1, line, col);
                JG.Colorbar(OnOff("colorbar", args, line, col, dialect, () => JG.Gca().Colorbar.Visible));
            }
            return JgsHandleRegistry.For(JG.Gca().Colorbar);
        }))
        {
            AutoCallsBare = true,
            BindsAnsAsStatement = false,
        }));

        DefineSilent("semilogy", Making(PlotArgumentsMade, OnNamedAxes((args, line, col) => Semilog("semilogy", args, dialect, line, col, logX: false, logY: true))));
        DefineSilent("semilogx", Making(PlotArgumentsMade, OnNamedAxes((args, line, col) => Semilog("semilogx", args, dialect, line, col, logX: true, logY: false))));
        DefineSilent("loglog", Making(PlotArgumentsMade, OnNamedAxes((args, line, col) => Semilog("loglog", args, dialect, line, col, logX: true, logY: true))));

        // Every axes-facing verb accepts a leading axes handle, MATLAB's title(ax, '…') form. The
        // named axes is made current only for the call, so gca does not move (M51).
        void DefineOnAxes(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            Define(name, (args, line, col) =>
            {
                (AxesModel? axes, IReadOnlyList<JgsValue> rest) = PeelAxes(args);
                return OnAxes(axes, () => body(rest, line, col));
            });

        DefineOnAxes("title", (args, line, col) => { Arity("title", args, 1, line, col); JG.Title(Str("title", args, 0, line, col)); return JgsValue.Null; });
        DefineOnAxes("xlabel", (args, line, col) => { Arity("xlabel", args, 1, line, col); JG.XLabel(Str("xlabel", args, 0, line, col)); return JgsValue.Null; });
        DefineOnAxes("ylabel", (args, line, col) => { Arity("ylabel", args, 1, line, col); JG.YLabel(Str("ylabel", args, 0, line, col)); return JgsValue.Null; });

        // Peeled here rather than by DefineOnAxes: R2025b refuses a polar axes in different words
        // when it was named than when it is merely current (probe_106).
        Define("yyaxis", (all, line, col) =>
        {
            (AxesModel? named, IReadOnlyList<JgsValue> args) = PeelAxes(all);
            if (named is { IsPolar: true })
            {
                throw new JgsRuntimeException(line, col, "MATLAB:graphics:yyaxis:NotAxesArgument",
                    "Axes argument must be a Cartesian Axes of type matlab.graphics.axis.Axes");
            }

            return OnAxes(named, () => YyAxisOnCurrent(args, line, col));
        });

        JgsValue YyAxisOnCurrent(IReadOnlyList<JgsValue> args, int line, int col)
        {
            Arity("yyaxis", args, 1, line, col);
            string side = Str("yyaxis", args, 0, line, col);
            bool right = side.Equals("right", StringComparison.OrdinalIgnoreCase);
            if (!right && !side.Equals("left", StringComparison.OrdinalIgnoreCase))
            {
                throw dialect.IsMatlab
                    ? new JgsRuntimeException(line, col, "MATLAB:axis:UnknownOption", $"Unknown command option {side}.")
                    : new JgsRuntimeException(line, col, $"yyaxis expects 'left' or 'right', but got '{side}'.");
            }

            if (JG.Gca().IsPolar)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:graphics:yyaxis:NotAxesGCA",
                    "The current Axes must be a Cartesian Axes of type matlab.graphics.axis.Axes");
            }

            JG.YyAxis(right);
            return JgsValue.Null;
        }

        DefineOnAxes("grid", (args, line, col) =>
        {
            ArityRange("grid", args, 0, 1, line, col);

            // 'grid minor' works the minor lines rather than the major ones, and toggles them the way
            // a bare 'grid' toggles the majors — the grid model has carried ShowMinor since it was
            // written, so the word was the only thing missing. MATLAB spells the explicit forms
            // 'minor on' / 'minor off' as two words, which a script writes as grid('minor', 'on').
            if (args.Count == 1 && args[0].Type == JgsType.String
                && args[0].AsString.Equals("minor", StringComparison.OrdinalIgnoreCase))
            {
                GridModel minor = JG.Gca().Grid;
                minor.ShowMinor = !minor.ShowMinor;
                return JgsValue.Null;
            }

            JG.Grid(OnOff("grid", args, line, col, dialect, () => JG.Gca().Grid.ShowMajor));
            return JgsValue.Null;
        });
        Define("hold", OnAxesArray((args, line, col) =>
        {
            ArityRange("hold", args, 0, 1, line, col);
            JG.Hold(OnOff("hold", args, line, col, dialect, () => JG.IsHolding));
            return JgsValue.Null;
        }));

        DefineSilent("legend", (args, line, col) =>
        {
            (AxesModel? axes, IReadOnlyList<JgsValue> rest) = PeelAxes(args);
            return OnAxes(axes, () => JgsRunningDialect.ThreadIsMatlab
                ? MatlabLegend(rest, host, line, col) // R2025b's verb (open item 109)
                : Legend(rest, line, col));
        });

        Define("linkaxes", (args, line, col) =>
        {
            ArityRange("linkaxes", args, 1, 2, line, col);
            var linked = new List<AxesModel>();
            JgsValue handles = args[0];
            int count = handles.Type == JgsType.Array ? handles.ArrayLength : 1;
            for (int i = 0; i < count; i++)
            {
                JgsValue element = handles.Type == JgsType.Array ? handles.ElementAt(i) : handles;
                JgsHandleEntry entry = JgsHandleRegistry.Require(element, line, col);
                if (entry.Target is not AxesModel axes)
                {
                    throw new JgsRuntimeException(line, col, "linkaxes wants handles to axes, such as the ones subplot hands back.");
                }

                linked.Add(axes);
            }

            string which = args.Count == 2 ? Str("linkaxes", args, 1, line, col) : "xy";
            AxisLinkMode mode = which.ToLowerInvariant() switch
            {
                "x" => AxisLinkMode.X,
                "y" => AxisLinkMode.Y,
                "xy" or "both" => AxisLinkMode.Both,
                "off" => AxisLinkMode.Both,
                _ => throw new JgsRuntimeException(line, col, $"linkaxes: '{which}' is not 'x', 'y', or 'xy'."),
            };

            JG.LinkAxes(mode, linked.ToArray());
            return JgsValue.Null;
        });

        Define("show", (args, line, col) =>
        {
            ArityRange("show", args, 0, 1, line, col);
            if (args.Count == 1)
            {
                int number = Count("show", args, 0, line, col);
                if (!JG.TryGetFigure(number, out _))
                {
                    throw new JgsRuntimeException(line, col, $"There is no figure {number} to show.");
                }

                host.show(number);
            }
            else
            {
                host.show();
            }

            return JgsValue.Null;
        });

        // --- Figure files --------------------------------------------------------------------
        Define("savefigure", (args, line, col) => FigureFile("savefigure", args, line, col,
            (path, figure) => host.savefigure(path, figure)));
        Define("exportfigure", (args, line, col) => FigureFile("exportfigure", args, line, col,
            (path, figure) => host.exportfigure(path, figure)));

        Define("loadfigure", (args, line, col) =>
        {
            Arity("loadfigure", args, 1, line, col);
            try
            {
                FigureModel figure = host.loadfigure(Str("loadfigure", args, 0, line, col));
                return JgsValue.Number(JG.GetFigureNumber(figure));
            }
            catch (Exception ex) when (ex is not (JgsException or OperationCanceledException))
            {
                throw new JgsRuntimeException(line, col, ex.Message);
            }
        });

        // --- Image processing (M24) — defined in JgsBuiltins.Imaging.cs ----------------------
        DefineImagingBuiltins(Define, host, random, dialect);

        // The living-graphics objects (M67) before the MATLAB names, because getpoints answers one
        // coordinate per output and the wrapper that gives it several is declared over there — and a
        // wrapper silently does nothing to a name that is not there yet.
        RegisterLivingGraphicsBuiltins(env);

        // --- MATLAB names (M28) — defined in JgsBuiltins.Matlab.cs ---------------------------
        // Registered last: the multiple-output forms wrap builtins declared above.
        RegisterMatlabBuiltins(env, host, random, dialect);

        // Shape/generation builtins may re-register MATLAB-shaped constructors, and the reduction
        // semantics wrap builtins the two calls above declared — order matters here.
        RegisterShapeBuiltins(env, random, dialect);
        RegisterLinearAlgebraBuiltins(env, dialect, host);
        RegisterMatrixFunctionBuiltins(env);
        RegisterSparseBuiltins(env, random);
        RegisterSparseOrderingBuiltins(env, dialect, host);
        RegisterGeneralizedBuiltins(env);
        RegisterDataTypeBuiltins(env, dialect);
        RegisterFileIoBuiltins(env, host);
        RegisterArchiveBuiltins(env, host); // zip and unzip (stage K3); gzip, gunzip, tar and untar (open item 171)
        RegisterSecretBuiltins(env, host); // getSecret and the vault's functions (stage K3b)
        RegisterElementaryBuiltins(env, dialect);
        RegisterNumericBuiltins(env);
        RegisterSpecialFunctionBuiltins(env);
        RegisterMatrixBuiltins(env);
        RegisterSchurBuiltins(env);
        RegisterTextBuiltins(env, host, dialect);
        RegisterArrayBuiltins(env, random, dialect);
        RegisterEnvironmentBuiltins(env, host);
        RegisterGeometryBuiltins(env);
        RegisterMatlabLogicalConstructors(env, dialect); // over the JGS true and false the line above declares
        RegisterColorControlBuiltins(env, dialect);
        RegisterCameraBuiltins(env);
        RegisterPrimitive3DBuiltins(env);
        RegisterHandleGraphicsBuiltins(env, host);
        RegisterUiBuiltins(env);
        RegisterUiTableAndBarBuiltins(env);
        RegisterRulerBuiltins(env);
        RegisterSurfaceVariantBuiltins(env, dialect);
        RegisterGraphics2DBuiltins(env, dialect, host);
        RegisterPolarBuiltins(env, dialect);
        RegisterMeshPlotBuiltins(env);
        RegisterChart3DBuiltins(env, host);
        RegisterDensityBuiltins(env);
        RegisterSwarmBuiltins(env);
        RegisterCompositionBuiltins(env);
        RegisterPanelCompositionBuiltins(env);

        // The function plotters draw with the verbs above, so they are declared after all of them.
        RegisterFunctionPlotBuiltins(env);

        // The volume verbs draw with those too, and several of them hand a shape to `patch`.
        RegisterVolumeBuiltins(env, host);

        // The figure-tooling verbs work on what the verbs above drew rather than drawing themselves.
        RegisterFigureToolBuiltins(env, host);
        RegisterFigureStateBuiltins(env, dialect);
        RegisterMotionBuiltins(env);

        // The paper verbs come after them because print takes the name over from the console verb
        // declared far above, and the last declaration of a name is the one a script reaches.
        RegisterPrinting(env, host, dialect);

        // After the plotting verbs it re-declares: the titling family gains its text options here,
        // and contour learns to answer with its matrix as well as its handle.
        RegisterDecorationBuiltins(env, dialect, host);

        // The camera verbs M45 left out, and the appearance commands that predate figure properties.
        RegisterCameraExtraBuiltins(env);
        RegisterLegacyAppearanceBuiltins(env, dialect);

        // After every other define, because three of these replace a name declared above; and before
        // the reductions, so rms is wrapped for a dimension the same way mean is.
        RegisterDataAnalysisBuiltins(env, dialect, host);
        RegisterSetOperations(env, dialect);

        // The preprocessing family (M66) after the data analysis it shares a binning rule with, so
        // discretize and histcounts cannot be given two different opinions about where a bin starts.
        RegisterPreprocessingBuiltins(env, dialect);
        RegisterNumericExtraBuiltins(env, host);

        // The Statistics Toolbox (M53), after the base names it replaces or leans on and before the
        // reductions, so a statistic that reduces columns is wrapped for a dimension exactly once.
        RegisterStatisticsBuiltins(env, host, random, dialect);
        RegisterOptimizeBuiltins(env, host);
        RegisterPolynomialBuiltins(env);
        RegisterInterpolationBuiltins(env, host);
        RegisterMatrixBuilderBuiltins(env, host);
        RegisterCleaningBuiltins(env);
        RegisterGroupingBuiltins(env);
        RegisterDataTrendBuiltins(env);
        RegisterTextPartBuiltins(env);
        RegisterCoordinateBuiltins(env);
        RegisterSpecfunPartBuiltins(env);
        RegisterMatfunBuiltins(env, host, random);
        RegisterMatfunSpectralBuiltins(env, host);
        RegisterDecompositionBuiltins(env, host);

        // After every imaging define, since these wrap builtins declared above.
        RegisterImagingMultiOutputForms(env, host, random, dialect);

        // The MATLAB reductions' dimension forms and max/min's are registered for every session (V11,
        // ADR 0172): the wrappers read the calling code's dialect at the call and hand a JGS call to
        // the form underneath, so a .m function called from a JGS session has MATLAB's sum(A, 2) and
        // JGS code keeps its own. MATLAB's slice cuts a volume where JGS's takes a piece of a list, so
        // that name dispatches. The graphics namespace is a constant - a name, not a behaviour that
        // could dispatch - and stays the MATLAB session's alone, as the spreadable Inf/NaN forms do.
        RegisterMatlabReductions(env, dialect);
        RegisterVolumeSlice(env, dialect);
        if (dialect.Session.IsMatlab)
        {
            RegisterGraphicsNamespace(env);
        }

        // Last of all: the distribution objects put a check in front of nine names declared above,
        // six of which the reductions have just wrapped for a dimension. Anywhere earlier and the
        // object check would sit under that wrapping rather than in front of it.
        RegisterDistributionObjectForms(env, random);

        // Last of all, after every define and every re-declaration. The editing family comes first
        // because its wrappers are what the marking pass must then find: both passes reach into the
        // finished environment, and a mark on a wrapper that was replaced afterwards is a mark on
        // nothing.
        // The time types and the keyed collections (M64) go in after every ordinary define, because
        // they replace placeholders declared above. Both dialects get them: every name here is new
        // but two, so for JGS this is a pure addition — which is what its freeze allows.
        RegisterDataOutBuiltins(Define, host);
        RegisterTimeBuiltins(env);
        RegisterTimePartBuiltins(env);
        RegisterKeyedCollectionBuiltins(env, dialect);
        RegisterVideoBuiltins(env, host);
        TimeAwareReductions(env);

        // The two that are NOT new keep their JGS meaning for JGS code. `seconds` answered with its
        // own argument (M43's stand-in: a duration was its count of seconds) and `datetime` answered
        // with a char row of the current moment. A JGS script that called either got that, and the
        // freeze says it must go on getting it — so the two names dispatch on the calling code's
        // dialect (V11, ADR 0172): a .m function run from a JGS session gets the duration and the
        // datetime, and JGS code what it always got.
        RegisterJgsFormOver(env, dialect, "seconds", new BuiltinFunction("seconds", (args, line, col) =>
        {
            Arity("seconds", args, 1, line, col);
            return MapNumeric("seconds", args[0], static x => x, line, col);
        }));

        RegisterJgsFormOver(env, dialect, "datetime", new BuiltinFunction("datetime", (args, line, col) =>
        {
            Arity("datetime", args, 0, line, col);
            return JgsValue.Str(DateTime.Now.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture));
        }));

        RegisterSolverBuiltins(env);
        RegisterOdeSolutionBuiltins(env);
        RegisterOdeFamilyBuiltins(env, host);
        RegisterOdeImplicitBuiltins(env, host);
        RegisterPdeBuiltins(env, host);
        RegisterQuadratureBuiltins(env, host);
        RegisterSparseKrylovBuiltins(env, host, dialect, random);
        RegisterScatteredDataBuiltins(env, host);
        RegisterBvpDdeBuiltins(env, host);

        // M132: the windows, generators, transforms and conversions of the Signal Processing
        // Toolbox. Four files rather than one because the four families share no grammar.
        RegisterSignalWindowBuiltins(env);
        RegisterSignalGeneratorBuiltins(env);
        RegisterSignalTransformBuiltins(env);
        RegisterSignalFramingBuiltins(env);

        // M133: filtering, coefficient conversions and multirate. Three files again, and again
        // because the three families share no grammar — a conversion reads coefficients, a filter
        // reads a signal, and a rate change reads both and a ratio.
        RegisterFilterConversionBuiltins(env);
        RegisterFilterPassBuiltins(env);
        RegisterMultirateBuiltins(env);

        // M134: design and analysis. The IIR designs are one pipeline behind five names, the FIR
        // ones are five different algorithms behind twenty, and the analysis names are what both
        // halves are checked with — three files because the three have nothing in common but their
        // subject.
        RegisterIirDesignBuiltins(env, host);
        RegisterFirDesignBuiltins(env, host);
        RegisterFilterAnalysisBuiltins(env);
        RegisterDesignFiltBuiltins(env, host);
        RegisterSpectralEstimateBuiltins(env);
        RegisterLegacySpectralBuiltins(env);
        RegisterParametricSpectralBuiltins(env);
        RegisterMultitaperBuiltins(env);
        RegisterLombScargleBuiltins(env);
        RegisterSpectralMeasureBuiltins(env);
        RegisterPeakMeasureBuiltins(env);
        RegisterBilevelBuiltins(env);
        RegisterAlignmentBuiltins(env);
        RegisterChangeDetectionBuiltins(env);
        RegisterShortTimeBuiltins(env);
        RegisterSynchrosqueezeBuiltins(env);
        RegisterSpectralDescriptorBuiltins(env);
        RegisterLinearPredictionBuiltins(env);
        RegisterModalBuiltins(env);
        RegisterVibrationBuiltins(env);
        RegisterOrderTrackingBuiltins(env);
        RegisterCosineTransformBuiltins(env);
        RegisterStringEditingBuiltins(env, dialect);
        RegisterStringArrayBuiltins(env);

        // After every define and after the other retrofits, so it wraps whichever wrapper each of
        // these six names ended up with (M121).
        MapTextSubjects(env);

        // Beneath the char-matrix marks, because this one hands the verb a char matrix it built and
        // re-tags the answer itself; the mark above reads the arguments the *script* wrote (M122).
        Rearrange(env, dialect);

        // Outside the shape retrofit, so a classed argument is read as the script wrote it and the
        // tag goes back on whatever that retrofit answered. The two never meet in practice — a char
        // row has no numeric class and a classed array has no text in it — but the order is the one
        // that stays right if they ever do (M123).
        CarryNumericClass(env);
        RefuseNonFloatSubjects(env, dialect); // outside the class carry: a refused class never reaches it (open item 299)

        // Last of all, so it wraps whichever wrapper each name ended up with (M105) — the same reason
        // the string-array marks are applied last.
        KeepCharMatrixKind(env);
        RegisterTableCompatibility(env, host);
        WrapShapeVerbsOverObjects(env); // after every verb is in, so an array of objects reaches each (open item 116)
        RegisterCategoricalBuiltins(env, text => host.print(text)); // over the verbs it teaches (open item 115)
        WrapSparseVerbs(env); // real, imag, abs, conj, nonzeros and nzmax of a sparse matrix (open item 298)
        WrapComplexFlagVerbs(env, dialect); // the zero-imaginary flag's verbs and ADR 0365's refusals (open items 330, 333)
        WrapMixedClassVerbs(env, dialect); // max/min/rem/mod/bit verbs/idivide's class rules, logical of a NaN (open items 340, 341; ADR 0379)
        WrapSparseFunctions(env); // the elementwise family and the class conversions over a sparse argument (open item 331)
        WrapMembershipFlags(env, dialect); // ismember's 'legacy' and 'R2012a' flags and 'rows' of a scalar (open item 353, ADR 0394)
        WrapSparseStringSizes(env, dialect); // sparse refuses a string as a size (open item 353, ADR 0394)
        WrapCalendarVerbs(env, dialect); // repmat, isnan, isinf, isfinite and ismissing of a calendarDuration (open item 347, ADR 0384)
        SettleMakersAxes369(env, dialect); // the box, grids and view a maker leaves on its axes (open item 369, ADR 0403)
        SettleMakersAxes372(env, dialect); // the minor ticks, limit methods, layer, polar box and y direction a maker sets (open item 372, ADR 0409)
        RefuseGroupsAtAxesVerbs(env); // last, round whatever each axes verb ended up as (open item 168)
        RefuseDeadTargetsAtAxesVerbs(env); // and a deleted object first (open item 313)

        return env;
    }

    /// <summary>Dispatches savefigure/exportfigure: (path) targets the current figure, (path, fig)
    /// a figure by 1-based handle. Host/IO failures become script diagnostics.</summary>
    private static JgsValue FigureFile(string name, IReadOnlyList<JgsValue> args, int line, int col,
        Action<string, FigureModel> apply)
    {
        ArityRange(name, args, 1, 2, line, col);
        string path = Str(name, args, 0, line, col);

        FigureModel figure;
        if (args.Count == 2)
        {
            int number = Count(name, args, 1, line, col);
            if (!JG.TryGetFigure(number, out figure))
            {
                throw new JgsRuntimeException(line, col, $"There is no figure {number}.");
            }
        }
        else
        {
            figure = JG.CurrentFigure;
        }

        try
        {
            apply(path, figure);
        }
        catch (Exception ex) when (ex is not (JgsException or OperationCanceledException))
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }

        return JgsValue.Null;
    }

    // --- Plotting dispatch -----------------------------------------------------------------------

    /// <summary>Option names <c>plot</c> recognizes as trailing name-value pairs (M42). The second
    /// row is the common callback and interaction block (M71), served by the property table rather
    /// than by cases here — one definition of each, however it is spelled into the object.</summary>
    private static readonly HashSet<string> PlotOptionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "LineWidth", "Color", "LineStyle", "Marker", "MarkerSize", "DisplayName", "HandleVisibility",
        "MarkerEdgeColor", "MarkerFaceColor", "MarkerIndices", "LineJoin", "AlignVertexCenters",
        "ButtonDownFcn", "CreateFcn", "DeleteFcn", "Interruptible", "BusyAction",
        "Selected", "SelectionHighlight", "HitTest", "PickableParts", "DurationTickFormat",
    };

    /// <summary>
    /// <c>legend</c>: either a list of names for the series in order (the old form), or a vector of
    /// line handles saying exactly which series to show and in what order, followed by
    /// <c>'Location', where</c> pairs. Hands back a handle on the legend so a script can go on to
    /// place it or give it a click callback.
    /// </summary>
    private static JgsValue Legend(IReadOnlyList<JgsValue> args, int line, int col)
    {
        var names = new List<string>();
        List<PlotObject>? chosen = null;
        LegendPosition? location = null;

        for (int i = 0; i < args.Count; i++)
        {
            if (args[i].Type == JgsType.String
                && args[i].AsString.Equals("Location", StringComparison.OrdinalIgnoreCase)
                && i + 1 < args.Count)
            {
                location = ParseLegendLocation(Str("legend", args, i + 1, line, col), line, col);
                i++;
                continue;
            }

            if (args[i].Type == JgsType.String)
            {
                names.Add(args[i].AsString);
                continue;
            }

            // A cell of char or a string array is a list of names, not a list of handles (M63).
            // Without this, legend({'a', 'b'}) — MATLAB's most common spelling — reached PlotsOf and
            // failed complaining about a figure handle, which is a message about the wrong thing
            // entirely. The string-array half is what a script written since R2016b passes.
            if (TextElementsOf(args[i]) is { Length: > 0 } labels)
            {
                names.AddRange(labels);
                continue;
            }

            chosen ??= [];
            chosen.AddRange(PlotsOf("legend", args[i], line, col));
        }

        LegendModel legend;
        if (chosen is not null)
        {
            legend = JG.Legend(JG.Gca(), chosen);
        }
        else
        {
            JG.Legend(names.ToArray());
            legend = JG.Gca().Legend;
        }

        if (location is { } position)
        {
            legend.Position = position;
        }

        return JgsHandleRegistry.For(legend);
    }

    private static JgsValue Plot(IReadOnlyList<JgsValue> args, JgsDialect dialect, int line, int col)
    {
        (AxesModel? target, args) = PeelAxes(args);
        return OnAxes(target, () => PlotCore(args, dialect, line, col));
    }

    /// <summary>
    /// The body every line-drawing verb shares. <paramref name="verb"/> only names the caller in its
    /// error messages; <paramref name="implicitX"/> is what the verb puts on the other axis when the
    /// call gave values alone, which is the one place <c>plot</c> and <c>polarplot</c> differ — sample
    /// numbers on square paper, angles round a circle.
    /// </summary>
    private static JgsValue PlotCore(
        IReadOnlyList<JgsValue> args,
        JgsDialect dialect,
        int line,
        int col,
        string verb = "plot",
        Func<int, double[]>? implicitX = null)
    {
        (args, List<(string Name, JgsValue Value)> options) = SplitPlotOptions(verb, args, line, col);

        // A time reaching a chart is turned into the number the axis speaks before anything below
        // sees it (M64), and the ruler is told afterwards what those numbers mean. The two halves
        // have to be separate: the drawing pipeline works in doubles from end to end, so the type
        // cannot travel through it — only the axis remembers.
        bool durationX = args.Count >= 2 && args[0].IsDuration;
        bool durationY = (args.Count == 1 ? args[0] : args[1]).IsDuration;
        string durationFormat = "hh:mm:ss";
        foreach (var option in options.Where(o => o.Name.Equals("DurationTickFormat", StringComparison.OrdinalIgnoreCase)))
        {
            durationFormat = StrOf("DurationTickFormat", option.Value, line, col);
            if (!System.Text.RegularExpressions.Regex.IsMatch(durationFormat, @"^(y|d|h|m|s|hh:mm|(?:dd:)?hh:mm:ss(?:\.S{1,9})?|mm:ss(?:\.S{1,9})?)$"))
                throw new JgsRuntimeException(line, col, "Invalid DurationTickFormat.");
        }
        options.RemoveAll(o => o.Name.Equals("DurationTickFormat", StringComparison.OrdinalIgnoreCase));
        (args, bool datesAlongX, bool datesAlongY) = ConvertTimesForPlot(args);

        var created = new List<LinePlot>();

        if (args.Count > 0 && args[0].Type == JgsType.Table)
        {
            if (args.Count == 2 && args[0].AsTable.RowTimes is { } rowTimes)
            {
                Table timetable = args[0].AsTable;
                Table plotting = new Table(new[] { rowTimes }.Concat(timetable.Columns).ToArray());
                bool holding = JG.IsHolding;
                try
                {
                    foreach (string variable in FieldNameList(verb, args[1], line, col))
                    {
                        created.Add(JG.Plot(plotting, rowTimes.Name, variable));
                        JG.Hold(true);
                    }
                }
                finally { JG.Hold(holding); }
                ApplyPlotOptions(verb, created, options, line, col);
                return HandlesFor(created);
            }
            ArityRange(verb, args, 3, 4, line, col);
            if (dialect.IsMatlab && verb == "plot")
            {
                // Variable numbers, several y variables, and each line keeping its table (open item 343, ADR 0376).
                created.AddRange(MatlabTablePlot(verb, args, line, col));
                ApplyPlotOptions(verb, created, options, line, col);
                return HandlesFor(created);
            }

            Table table = Tbl(verb, args, 0, line, col);
            string xColumn = Str(verb, args, 1, line, col);
            string yColumn = Str(verb, args, 2, line, col);
            string? spec = args.Count == 4 ? Str(verb, args, 3, line, col) : null;
            created.Add(JG.Plot(table, xColumn, yColumn, spec));
            ApplyPlotOptions(verb, created, options, line, col);
            return HandlesFor(created);
        }

        bool wasHolding = JG.IsHolding;
        try
        {
            switch (args.Count)
            {
                case 1:
                    PlotColumns(created, x: null, args[0], spec: null, dialect, verb, implicitX, line, col);
                    break;
                case 2 when args[1].Type == JgsType.String:
                    PlotColumns(
                        created, x: null, args[0], PlotSpecAt(verb, args, 1, line, col),
                        dialect, verb, implicitX, line, col);
                    break;
                case 2:
                    PlotColumns(created, args[0], args[1], spec: null, dialect, verb, implicitX, line, col);
                    break;
                case 3:
                    PlotColumns(
                        created, args[0], args[1], PlotSpecAt(verb, args, 2, line, col),
                        dialect, verb, implicitX, line, col);
                    break;
                default:
                    // Repeated (x, y[, spec]) groups — plot(t, a, 'b', t, b, 'r--').
                    int i = 0;
                    while (i < args.Count)
                    {
                        // A word where the next group's x should be is a misspelled option, near enough
                        // always: the split above only recognizes the names it knows, so a typo falls
                        // through to here, and saying "expects groups" would send the reader nowhere.
                        if (args[i].Type == JgsType.String)
                        {
                            throw new JgsRuntimeException(line, col,
                                $"{verb}: unknown option '{args[i].AsString}'. Use "
                                + $"{string.Join(", ", PlotOptionNames)}.");
                        }

                        if (i + 1 >= args.Count || args[i].Type != JgsType.Array || args[i + 1].Type != JgsType.Array)
                        {
                            throw new JgsRuntimeException(line, col,
                                $"{verb} expects (y), (x, y[, spec]) groups, "
                                + "or (table, xColumn, yColumn[, spec]).");
                        }

                        JgsValue x = args[i];
                        JgsValue y = args[i + 1];
                        string? groupSpec = null;
                        i += 2;
                        if (i < args.Count && args[i].Type == JgsType.String)
                        {
                            groupSpec = Str(verb, args, i, line, col);
                            if (!IsLineSpecWord(groupSpec))
                            {
                                // The split above only recognizes the option names it knows, so a
                                // misspelling falls through to here and would otherwise be read as a
                                // line spec — which ignores the letters it does not understand, and
                                // draws the chart as though nothing were wrong.
                                throw new JgsRuntimeException(line, col,
                                    $"{verb}: unknown option '{groupSpec}'. Use "
                                    + $"{string.Join(", ", PlotOptionNames)}.");
                            }

                            i++;
                        }

                        PlotColumns(created, x, y, groupSpec, dialect, verb, implicitX, line, col);
                    }

                    break;
            }
        }
        finally
        {
            JG.Hold(wasHolding);
        }

        ApplyPlotOptions(verb, created, options, line, col);

        if (created.Count > 0)
        {
            if (durationX) created[0].Axes!.PrimaryXAxis.DurationFormat = durationFormat;
            if (durationY) created[0].Axes!.ActiveYAxis.DurationFormat = durationFormat;
        }
        if ((datesAlongX || datesAlongY) && created.Count > 0)
        {
            AxesModel? axes = created[0].Axes;
            if (datesAlongX)
            {
                axes?.PrimaryXAxis.UseDateTime();
            }

            if (datesAlongY)
            {
                axes?.ActiveYAxis.UseDateTime();
            }
        }

        return HandlesFor(created);
    }

    /// <summary>
    /// Replaces every time argument with the numbers the axis works in, and says which of the two
    /// rulers should be told it is showing dates.
    /// </summary>
    /// <remarks>
    /// A datetime becomes an OLE automation date — the convention
    /// <see cref="JGraph.Core.Model.DateTimeAxis"/> has used since M6, which is exactly why the
    /// storage counts milliseconds from that same epoch: the conversion is one divide and the two
    /// halves of the build cannot drift apart. A duration becomes its number of days, which is the
    /// same divide, so a span plots against a date on the same scale.
    /// <para>
    /// Only the first two positions are read for the ruler, so the repeated-group form
    /// <c>plot(t1, a, t2, b)</c> takes its axis kind from the first group. Every group's numbers are
    /// still converted; it is only the label that comes from the first.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<JgsValue> Args, bool AlongX, bool AlongY) ConvertTimesForPlot(
        IReadOnlyList<JgsValue> args)
    {
        bool anyTime = false;
        foreach (JgsValue arg in args)
        {
            if (arg.IsTime || arg.IsCategorical)
            {
                anyTime = true;
                break;
            }
        }

        if (!anyTime)
        {
            return (args, false, false);
        }

        // A categorical goes to a chart as its codes, one a category (open item 115); the category
        // ruler R2025b draws over them is still open.
        var converted = new JgsValue[args.Count];
        for (int i = 0; i < args.Count; i++)
        {
            converted[i] = args[i].IsTime ? AxisNumbersFor(args[i]) : args[i].IsCategorical ? JgsCategorical.ToDouble(args[i]) : args[i];
        }

        // With one argument the values are y and the sample numbers are x; with two or more the
        // first is x. That is the same reading PlotColumns makes of the same arguments.
        bool alongX = args.Count >= 2 && args[0].IsDatetime;
        bool alongY = args.Count == 1 ? args[0].IsDatetime : args.Count >= 2 && args[1].IsDatetime;
        return (converted, alongX, alongY);
    }

    /// <summary>A time as the plain numbers an axis plots: days, from the same epoch.</summary>
    private static JgsValue AxisNumbersFor(JgsValue time)
    {
        double[] source = TimeMs(time);
        var values = new double[source.Length];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = source[i] / JgsTime.MsPerDay;
        }

        JgsValue built = Numbers(values);
        if (time.ArrayLength > 1 || time.IsShaped || time.IsNd)
        {
            built.TakeShapeOf(time);
        }

        return built;
    }

    /// <summary>
    /// The handles for the series a plot call made: one on its own, several as a column, which is
    /// the shape MATLAB gives back and the shape <c>h(i) = plot(…)</c> expects.
    /// </summary>
    private static JgsValue HandlesFor<T>(IReadOnlyList<T> created)
        where T : PlotObject
    {
        if (created.Count == 0)
        {
            return JgsValue.Array([]);
        }

        if (created.Count == 1)
        {
            return JgsHandleRegistry.For(created[0]);
        }

        var handles = new double[created.Count];
        for (int i = 0; i < created.Count; i++)
        {
            handles[i] = JgsHandleRegistry.For(created[i]).AsNumber;
        }

        return JgsMatrix.FromColumnMajor(handles, created.Count, 1);
    }

    /// <summary>
    /// The handle for the one series a drawing verb made. Every verb that draws hands one back, the
    /// way MATLAB's do: without it a script can reach a bar or a surface only by searching for it, and
    /// <c>set(h, …)</c> — the point of the whole milestone — would work on lines alone.
    /// </summary>
    private static JgsValue Handle(PlotObject plot) => JgsHandleRegistry.For(plot);

    /// <summary>
    /// One plot group. A matrix <paramref name="y"/> plots each column as its own series (MATLAB's
    /// rule — <c>plot(t, Y)</c> from ode45 draws every state), holding between series so they share
    /// the axes; a vector is one series.
    /// </summary>
    private static void PlotColumns(
        List<LinePlot> created,
        JgsValue? x,
        JgsValue y,
        string? spec,
        JgsDialect dialect,
        string verb,
        Func<int, double[]>? implicitX,
        int line,
        int col)
    {
        double[] Implicit(int n) => implicitX is null ? ImplicitX(dialect, n) : implicitX(n);
        if (dialect.IsMatlab && HasComplexElements(y))
        {
            var complex = ColumnComplex(verb,y,line,col);
            bool complexPlane = x is null;
            if (x is null) x = JgsMatrix.FromColumnMajorDims(complex.Select(z=>z.Real).ToArray(),SizeDims(y));
            y = JgsMatrix.FromColumnMajorDims(complex.Select(z=>complexPlane?z.Imaginary:z.Real).ToArray(),SizeDims(y));
        }
        if (dialect.IsMatlab && x is not null && HasComplexElements(x)) x = JgsMatrix.FromColumnMajorDims(ColumnComplex(verb,x,line,col).Select(z=>z.Real).ToArray(),SizeDims(x));
        double[]? xs = x is null ? null : DoubleArray(verb, [x], 0, line, col);

        bool matrixY = y.Type == JgsType.Array
            && JgsMatrix.RowCount(y) > 1 && JgsMatrix.ColCount(y) > 1;

        // A matrix of x the shape of the matrix of y pairs column with column, as R2025b's plot
        // and polarplot do (open item 112).
        bool pairedX = dialect.IsMatlab && matrixY && x is { Type: JgsType.Array }
            && JgsMatrix.RowCount(x) == JgsMatrix.RowCount(y) && JgsMatrix.ColCount(x) == JgsMatrix.ColCount(y);
        if (matrixY && (xs is null || pairedX || xs.Length == JgsMatrix.RowCount(y)))
        {
            int rows = JgsMatrix.RowCount(y);
            int columns = JgsMatrix.ColCount(y);
            for (int c = 0; c < columns; c++)
            {
                var series = new double[rows];
                double[]? paired = pairedX ? new double[rows] : null;
                for (int r = 0; r < rows; r++)
                {
                    JgsValue element = JgsMatrix.At(y, r, c);
                    if (element.Type is not (JgsType.Number or JgsType.Bool))
                    {
                        throw new JgsRuntimeException(line, col,
                            $"{verb} needs numbers, but element ({r}, {c}) was a {element.TypeName}.");
                    }

                    series[r] = element.AsNumber;
                    if (paired is not null)
                    {
                        paired[r] = JgsMatrix.At(x!, r, c).AsNumber;
                    }
                }

                LinePlot column = JG.Plot(paired ?? xs ?? Implicit(rows), series, spec);
                column.XImplied = xs is null;
                created.Add(column);
                JG.Hold(true);
            }

            return;
        }

        double[] ys = DoubleArray(verb, [y], 0, line, col);
        LinePlot drawn = JG.Plot(xs ?? Implicit(ys.Length), ys, spec);
        drawn.XImplied = xs is null;
        created.Add(drawn);
        JG.Hold(true);
    }

    /// <summary>
    /// Splits trailing name-value option pairs off a plot argument list. Options begin at the first
    /// string matching a recognized option name; everything before it is data and spec strings.
    /// </summary>
    private static (IReadOnlyList<JgsValue> Data, List<(string Name, JgsValue Value)> Options) SplitPlotOptions(
        string verb, IReadOnlyList<JgsValue> args, int line, int col)
    {
        int start = args.Count;
        for (int i = 0; i + 1 < args.Count; i++)
        {
            if (args[i].Type == JgsType.String && StartsPlotOptions(args[i].AsString))
            {
                start = i;
                break;
            }
        }

        if (start == args.Count)
        {
            return (args, []);
        }

        var data = new List<JgsValue>();
        for (int i = 0; i < start; i++)
        {
            data.Add(args[i]);
        }

        var options = new List<(string, JgsValue)>();
        for (int i = start; i < args.Count; i += 2)
        {
            if (args[i].Type != JgsType.String || i + 1 >= args.Count)
            {
                throw new JgsRuntimeException(line, col,
                    $"{verb} options come in name-value pairs, like {verb}(x, y, 'LineWidth', 2).");
            }

            options.Add((WholePlotOptionName(args[i].AsString), args[i + 1]));
        }

        return (data, options);
    }

    /// <summary>
    /// The line spec at <paramref name="index"/>: in a MATLAB-dialect script a word a spec cannot be
    /// is refused in R2025b's words (<c>plot(x, y, 'Tag')</c>, probe oi136_options), where
    /// <see cref="LineSpec.Parse"/> would skip the letters it does not know and draw.
    /// </summary>
    private static string PlotSpecAt(string verb, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        string spec = Str(verb, args, index, line, col);
        return JgsRunningDialect.ThreadIsMatlab && !IsLineSpecWord(spec) ? throw NotALineSpec(line, col) : spec;
    }

    private static JgsRuntimeException NotALineSpec(int line, int col) =>
        new(line, col, "MATLAB:plot:UnrecognizedLineStyleParameter", "Invalid color, marker, or line style.");

    /// <summary>
    /// Whether a word opens <c>plot</c>'s option tail: one of its names, or in the MATLAB dialect the
    /// start of one (R2025b takes <c>plot(x, y, 'LineW', 2)</c>, open item 86). A word a LineSpec could
    /// be (<c>'co'</c>, cyan circles) stays a spec, and one letter is never a start.
    /// </summary>
    private static bool StartsPlotOptions(string word) =>
        PlotOptionNames.Contains(word)
        || (JgsRunningDialect.ThreadIsMatlab && word.Length >= 2 && !IsLineSpecWord(word)
            && PlotOptionNames.Any(name => name.StartsWith(word, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The option a typed word means: itself, or the one name it starts; an ambiguous start is left for the property table to refuse in R2025b's words.</summary>
    private static string WholePlotOptionName(string word)
    {
        if (PlotOptionNames.Contains(word) || !JgsRunningDialect.ThreadIsMatlab)
        {
            return word;
        }

        string[] starts = [.. PlotOptionNames.Where(name => name.StartsWith(word, StringComparison.OrdinalIgnoreCase))];
        return starts.Length == 1 ? starts[0] : word;
    }

    /// <summary>
    /// Applies recognized name-value options to every series the call created. Color, line style
    /// and marker values ride through <see cref="LineSpec.Parse"/> so option spellings and spec
    /// characters cannot drift apart; unrecognized option names were filtered out before this.
    /// </summary>
    private static void ApplyPlotOptions(
        string verb, List<LinePlot> created, List<(string Name, JgsValue Value)> options, int line, int col)
    {
        // Every auto-coloured series takes a seat in the axes' cycle instead of having its colour
        // written down: the renderer resolves the seat at draw time, so a later colororder retints
        // it, while reading Color off the handle still answers the seat's colour. A non-default
        // LineStyleOrder styles the seat's lap of the palette, but never overrides a linespec.
        foreach (LinePlot plot in created)
        {
            // Under yyaxis a line given its colour still steps its side's line style (item 106).
            if (plot.Color is not null && plot.Axes is not { YAxes.Count: > 1 })
            {
                continue;
            }

            SeriesSlot seat = SeatSeries(plot);
            if (plot.Axes?.LineStyleOrder is not null
                && plot.DashStyle == DashStyle.Solid
                && plot.Marker == MarkerType.None)
            {
                plot.DashStyle = seat.Style.Dash;
                plot.Marker = seat.Style.Marker;

                // What the cycle hands out is not what a script chose, and LineStyleMode is exactly
                // that difference — so the flags the two setters raised come down again here.
                plot.LineStyleManual = false;
                plot.MarkerManual = false;
            }
        }

        foreach ((string name, JgsValue value) in options)
        {
            foreach (LinePlot plot in created)
            {
                switch (name.ToLowerInvariant())
                {
                    case "linewidth":
                        plot.LineWidth = NumOf($"{verb}: LineWidth", value, line, col);
                        break;
                    case "markersize":
                        plot.MarkerSize = NumOf($"{verb}: MarkerSize", value, line, col);
                        break;

                    // The five names M77 added. MarkerFaceColor in particular is the commonest
                    // spelling in MATLAB code and was refused by this verb until then.
                    case "markerfacecolor":
                        plot.MarkerFaceColor = value.Type == JgsType.String
                            && value.AsString.Equals("none", StringComparison.OrdinalIgnoreCase)
                                ? null
                                : OptionColor(value, line, col, verb);
                        break;
                    case "markeredgecolor":
                        plot.MarkerEdgeColor = OptionColor(value, line, col, verb);
                        break;
                    case "markerindices":
                        JgsGraphicsProperties.Set(
                            JgsHandleRegistry.EntryFor(plot), "MarkerIndices", value, line, col);
                        break;
                    case "linejoin":
                        JgsGraphicsProperties.Set(
                            JgsHandleRegistry.EntryFor(plot), "LineJoin", value, line, col);
                        break;
                    case "alignvertexcenters":
                        JgsGraphicsProperties.Set(
                            JgsHandleRegistry.EntryFor(plot), "AlignVertexCenters", value, line, col);
                        break;
                    case "displayname":
                        SetDisplayName(plot, StrOf($"{verb}: DisplayName", value, line, col));
                        break;
                    case "handlevisibility":
                        JgsHandleEntry entry = JgsHandleRegistry.Require(
                            JgsHandleRegistry.For(plot), line, col);
                        entry.HandleVisible = !StrOf($"{verb}: HandleVisibility", value, line, col)
                            .Equals("off", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "color":
                        plot.Color = OptionColor(value, line, col, verb);
                        break;
                    case "linestyle":
                        string style = StrOf($"{verb}: LineStyle", value, line, col);
                        plot.DashStyle = style.Equals("none", StringComparison.OrdinalIgnoreCase)
                            ? plot.DashStyle
                            : LineSpec.Parse(style).Dash ?? plot.DashStyle;
                        break;
                    case "marker":
                        string marker = StrOf($"{verb}: Marker", value, line, col);
                        plot.Marker = marker.Equals("none", StringComparison.OrdinalIgnoreCase)
                            ? JGraph.Core.Drawing.MarkerType.None
                            : LineSpec.Parse(marker).Marker ?? plot.Marker;
                        break;
                    case "buttondownfcn" or "createfcn" or "deletefcn" or "interruptible"
                        or "busyaction" or "selected" or "selectionhighlight" or "hittest"
                        or "pickableparts":
                        // The common block goes through the property table, so the option spelling
                        // and set(h, ...) cannot drift apart.
                        JgsGraphicsProperties.Set(
                            JgsHandleRegistry.Require(JgsHandleRegistry.For(plot), line, col),
                            name, value, line, col);
                        break;
                    default:
                        // A MATLAB-dialect start of a name that several names share ('Mark') reaches
                        // the property table, which refuses it in R2025b's words (open item 86);
                        // otherwise unreachable through SplitPlotOptions, which only collects known
                        // names — but a silent drop here is how a misspelling would go unnoticed.
                        if (JgsRunningDialect.ThreadIsMatlab)
                        {
                            JgsGraphicsProperties.Set(JgsHandleRegistry.EntryFor(plot), name, value, line, col);
                            break;
                        }

                        throw new JgsRuntimeException(line, col,
                            $"{verb}: unknown option '{name}'. Use {string.Join(", ", PlotOptionNames)}.");
                }
            }
        }

        // MATLAB's one moment for CreateFcn: given in the creating call, it runs now, after every
        // option is applied, with the new object as gcbo. set(h, 'CreateFcn', f) later only stores.
        if (options.Any(static option => option.Name.Equals("CreateFcn", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (LinePlot plot in created)
            {
                JgsCallbackDispatcher.Current?.FireCreateFcn(plot);
            }
        }
    }

    /// <summary>
    /// Applies MATLAB's <c>'Name', value</c> light options. Position is read in the projection's
    /// normalized cube space (the data box is [-0.5, 0.5] on every axis), not in data units — which is
    /// what stops a surface whose Z spans millions from lighting like a vertical wall.
    /// </summary>
    private static void ApplyLightOptions(
        string verb, LightModel light, IReadOnlyList<JgsValue> args, int start, int line, int col)
    {
        if ((args.Count - start) % 2 != 0)
        {
            throw new JgsRuntimeException(line, col, $"{verb}: options come in 'Name', value pairs.");
        }

        for (int i = start; i < args.Count; i += 2)
        {
            string name = StrOf($"{verb}: option name", args[i], line, col);
            JgsValue value = args[i + 1];
            switch (name.ToLowerInvariant())
            {
                case "position":
                    double[] p = ToDoubles($"{verb}: Position", value, line, col);
                    if (p.Length != 3)
                    {
                        throw new JgsRuntimeException(line, col, $"{verb}: Position is an [x y z] vector.");
                    }

                    light.Position = new Vector3D(p[0], p[1], p[2]);
                    break;
                case "color":
                    light.Color = OptionColor(value, line, col, verb);
                    break;
                case "style":
                    light.Style = ParseLightStyle(verb, value, line, col);
                    break;
                case "visible":
                    light.Visible = !StrOf($"{verb}: Visible", value, line, col)
                        .Equals("off", StringComparison.OrdinalIgnoreCase);
                    break;
                default:
                    throw new JgsRuntimeException(
                        line, col, $"{verb}: unknown option '{name}'. Use Position, Color, Style, or Visible.");
            }
        }
    }

    private static bool IsLightStyleWord(string text) =>
        text.Equals("infinite", StringComparison.OrdinalIgnoreCase)
        || text.Equals("local", StringComparison.OrdinalIgnoreCase);

    private static LightStyle ParseLightStyle(string verb, JgsValue value, int line, int col)
    {
        string style = StrOf($"{verb}: Style", value, line, col);
        return style.ToLowerInvariant() switch
        {
            "infinite" => LightStyle.Infinite,
            "local" => LightStyle.Local,
            _ => throw new JgsRuntimeException(
                line, col, $"{verb}: Style is 'infinite' or 'local', but got '{style}'."),
        };
    }

    /// <summary>
    /// A plot option color: a spec letter, a common color name, an [r g b] triplet in [0, 1], or
    /// <c>'none'</c> — R2025b's word for no colour at all, which it also takes as <c>'n'</c> or
    /// <c>'no'</c> (open item 100). No colour is <see cref="JGraph.Core.Drawing.Colors.Transparent"/>,
    /// which draws nothing and which <c>ColorRow</c> reads back as <c>'none'</c>.
    /// </summary>
    internal static JGraph.Core.Drawing.Color OptionColor(JgsValue value, int line, int col, string what = "plot")
    {
        if (value.Type == JgsType.String)
        {
            string text = value.AsString;
            if (IsNoneColorWord(text))
            {
                return JGraph.Core.Drawing.Colors.Transparent;
            }

            string letter = text.ToLowerInvariant() switch
            {
                "red" => "r", "green" => "g", "blue" => "b", "cyan" => "c",
                "magenta" => "m", "yellow" => "y", "black" => "k", "white" => "w",
                _ => text,
            };
            if (LineSpec.Parse(letter).Color is { } named)
            {
                return named;
            }

            if (HexColor(text) is { } hex)
            {
                return hex;
            }

            throw new JgsRuntimeException(line, col, $"{what}: unknown color '{text}'.");
        }

        // R2025b also takes [r g b a], drawing at that alpha and reading back [r g b] (open item 102).
        double[] triplet = ToDoubles($"{what}: Color", value, line, col);
        if (triplet.Length is not (3 or 4))
        {
            throw new JgsRuntimeException(line, col, $"{what}: a numeric Color is an [r g b] triplet in [0, 1].");
        }

        static byte Level(double v) => (byte)System.Math.Round(System.Math.Clamp(v, 0, 1) * 255);
        return new JGraph.Core.Drawing.Color(
            Level(triplet[0]), Level(triplet[1]), Level(triplet[2]), triplet.Length == 4 ? Level(triplet[3]) : (byte)255);
    }

    /// <summary>
    /// The legacy <c>numel(A, idx1, idx2, …)</c>: how many elements <c>A(idx1, idx2, …)</c> would
    /// have, which is what a struct array's <c>numel(s.f)</c> spreads into (open item 104, probe_104).
    /// R2025b counts each subscript without checking it — a number or a char row by its elements, a
    /// logical by its trues — and a colon by the extent it spans, the last one folding every
    /// dimension after it; a string or a cell is refused.
    /// </summary>
    private static double NumelIndexed(IReadOnlyList<JgsValue> args, int line, int col)
    {
        int[] dims = SizeDims(args[0]);
        int count = args.Count - 1;
        double total = 1;
        for (int k = 0; k < count; k++)
        {
            JgsValue index = args[k + 1];
            if (index.Type == JgsType.String && index.AsString == ":")
            {
                double span = 1;
                for (int d = k; d < (k == count - 1 ? dims.Length : k + 1); d++)
                {
                    span *= d < dims.Length ? dims[d] : 1;
                }

                total *= span;
            }
            else if (index.Type == JgsType.String && !index.IsStringArray)
            {
                total *= index.AsString.Length;
            }
            else if (index.Type is JgsType.Number or JgsType.Bool or JgsType.Complex or JgsType.Array
                && !index.IsStringArray)
            {
                total *= IsLogicalValue(index) ? CountTrue(index) : SizeDims(index).Aggregate(1.0, static (a, d) => a * d);
            }
            else
            {
                throw new JgsRuntimeException(line, col, "MATLAB:numel:BadSubscriptingIndex", "Bad subscripting index.");
            }
        }

        return total;

        static double CountTrue(JgsValue mask)
        {
            if (mask.Type == JgsType.Bool)
            {
                return mask.IsTruthy ? 1 : 0;
            }

            double trues = 0;
            for (int i = 0; i < mask.ArrayLength; i++)
            {
                trues += mask.ElementAt(i).IsTruthy ? 1 : 0;
            }

            return trues;
        }
    }

    /// <summary>Whether a colour word is <c>'none'</c> or a start of it, as R2025b reads one.</summary>
    internal static bool IsNoneColorWord(string text) =>
        text.Length > 0 && "none".StartsWith(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A <c>#RRGGBB</c> or <c>#RGB</c> string as a colour, or null if it is not one. MATLAB accepts
    /// hex wherever it accepts a colour name, and so does every Color option here.
    /// </summary>
    private static JGraph.Core.Drawing.Color? HexColor(string text)
    {
        if (text.Length is not (4 or 7) || text[0] != '#')
        {
            return null;
        }

        string digits = text[1..];
        foreach (char c in digits)
        {
            if (!Uri.IsHexDigit(c))
            {
                return null;
            }
        }

        // #RGB is the short form, each digit doubled, so #0F8 and #00FF88 are the same colour.
        int step = digits.Length / 3;
        byte Channel(int i)
        {
            string part = digits.Substring(i * step, step);
            int value = Convert.ToInt32(part, 16);
            return (byte)(step == 1 ? (value * 17) : value);
        }

        return JGraph.Core.Drawing.Color.FromRgb(Channel(0), Channel(1), Channel(2));
    }

    internal static double NumOf(string name, JgsValue value, int line, int col)
    {
        if (value.Type is not (JgsType.Number or JgsType.Bool))
        {
            throw new JgsRuntimeException(line, col, $"{name} expects a number, but got a {value.TypeName}.");
        }

        return value.AsNumber;
    }

    internal static string StrOf(string name, JgsValue value, int line, int col)
    {
        if (value.Type != JgsType.String)
        {
            throw new JgsRuntimeException(line, col, $"{name} expects a string, but got a {value.TypeName}.");
        }

        return value.AsString;
    }

    private static JgsValue XyOrTable(string name, IReadOnlyList<JgsValue> args, int line, int col,
        Func<double[], double[], PlotObject> arrays, Func<Table, string, string, PlotObject> table,
        bool valuesAlone = false)
    {
        if (args.Count > 0 && args[0].Type == JgsType.Table)
        {
            Arity(name, args, 3, line, col);
            return Handle(table(
                Tbl(name, args, 0, line, col), Str(name, args, 1, line, col), Str(name, args, 2, line, col)));
        }

        // bar(y) stands the values at 1, 2, 3, …, which is how a bar chart is most often written.
        if (valuesAlone && args.Count == 1)
        {
            double[] values = DoubleArray(name, args, 0, line, col);
            var positions = new double[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                positions[i] = i + 1;
            }

            return Handle(arrays(positions, values));
        }

        Arity(name, args, 2, line, col);
        return Handle(arrays(
            DoubleArray(name, args, 0, line, col), DoubleArray(name, args, 1, line, col)));
    }

    /// <summary>
    /// <c>scatter(x, y)</c> and everything MATLAB lets follow it — sizes, colours, <c>'filled'</c>, a
    /// marker spec and name/value pairs — on a named axes or the current one. The table form names
    /// the same two channels with variables instead of arrays and then reads exactly alike, which is
    /// what lets <c>scatter(tbl, 'a', 'b', 'filled')</c> mean what it says.
    /// </summary>
    private static JgsValue Scatter(IReadOnlyList<JgsValue> args, int line, int col)
    {
        (AxesModel? named, IReadOnlyList<JgsValue> rest) = PeelAxes(args);
        return OnAxes(named, () =>
        {
            // A channel naming several variables makes a chart for each (open item 313).
            if (TableRuns(rest, 2, line, col) is { } runs)
            {
                return ChartPerRun(runs, run =>
                {
                    (IReadOnlyList<JgsValue> one, ScatterSource? from) = PeelScatterTable("scatter", run, spatial: false, sized: false, line, col);
                    return Sourced(ScatterSeries("scatter", one, line, col), from);
                }, line, col);
            }

            (IReadOnlyList<JgsValue> data, ScatterSource? source) =
                PeelScatterTable("scatter", rest, spatial: false, sized: false, line, col);
            return Sourced(ScatterSeries("scatter", data, line, col), source);
        });
    }

    private static readonly OptionSpec StemOptions = new(
        "stem",
        Flags: ["filled"],
        Names:
        [
            "Color", "LineStyle", "LineWidth", "Marker", "MarkerSize", "MarkerEdgeColor",
            "MarkerFaceColor", "BaseValue", "ShowBaseLine", "DisplayName", "HandleVisibility",
        ]);

    /// <summary>
    /// <c>stem(y)</c>, <c>stem(x, y)</c>, either with <c>'filled'</c>, a LineSpec, and the option
    /// tail. Before M77 it took the two vectors and nothing else, so every appearance a script
    /// wanted had to be set afterwards through the handle.
    /// </summary>
    private static JgsValue Stem(IReadOnlyList<JgsValue> args, JgsDialect dialect, int line, int col)
    {
        if (dialect.IsMatlab)
        {
            args = WholeFilledWord(args);
        }

        // A LineSpec has to come off before the options are read: 'r--s' is not an option name, and
        // the parser is right to say so about every word that is not one.
        // It may sit anywhere among the words — stem(x, y, 'filled', 'r--s', 'LineWidth', 2) is
        // ordinary MATLAB.
        (IReadOnlyList<JgsValue> stemRest, string? spec) = PeelSpecFor(StemOptions, args);

        ParsedArgs parsed = StemOptions.Parse(stemRest, 2, line, col);
        IReadOnlyList<JgsValue> positional = parsed.Positional;

        if (positional.Count is < 1 or > 2)
        {
            throw new JgsRuntimeException(line, col, "stem expects (y) or (x, y), with an optional spec.");
        }

        JgsValue y = positional[^1];
        bool matrix = JgsMatrix.RowCount(y) > 1 && JgsMatrix.ColCount(y) > 1;
        int count = matrix ? JgsMatrix.ColCount(y) : 1;
        var created = new List<StemPlot>();
        bool held = JG.Gca().Hold;
        try
        {
            for (int c = 0; c < count; c++)
            {
                double[] heights = matrix ? Enumerable.Range(0, JgsMatrix.RowCount(y)).Select(r => JgsMatrix.At(y,r,c).AsNumber).ToArray() : ToDoubles("stem", y, line, col);
                JgsValue? x = positional.Count == 2 ? positional[0] : null;
                double[] positions = x is null ? ImplicitX(dialect, heights.Length)
                    : JgsMatrix.RowCount(x) > 1 && JgsMatrix.ColCount(x) > 1
                        ? Enumerable.Range(0, JgsMatrix.RowCount(x)).Select(r => JgsMatrix.At(x,r,c).AsNumber).ToArray()
                        : ToDoubles("stem", x, line, col);
                StemPlot plot = JG.Stem(positions, heights);
                plot.XImplied = x is null;

                // Under yyaxis a stem takes its side's colour and steps its line style (item 106).
                SeriesSlot? sideSeat = plot.Axes is { YAxes.Count: > 1 } ? SeatSeries(plot) : null;
                ApplyStemOptions(plot, spec, parsed, line, col);
                if (sideSeat is { } seat && parsed.Text("LineStyle") is null
                    && (spec is null || LineSpec.Parse(spec).Dash is null))
                {
                    plot.DashStyle = seat.Style.Dash;
                }
                created.Add(plot); JG.Hold(true);
            }
        }
        finally { JG.Hold(held); }
        return HandlesFor(created);
    }

    /// <summary>
    /// stem's leading words with any start of <c>filled</c>, in any case, written out whole: R2025b's
    /// parseparams reads <c>'f'</c>, <c>'fil'</c> and <c>'FILL'</c> as the flag (open item 326, ADR 0372).
    /// Only the first two words are leading ones (a flag and a line spec); a word after a pair's name
    /// is that pair's value.
    /// </summary>
    private static IReadOnlyList<JgsValue> WholeFilledWord(IReadOnlyList<JgsValue> args)
    {
        JgsValue[]? copy = null;
        int words = 0;
        for (int i = 0; i < args.Count && words < 2; i++)
        {
            if (!IsTextScalar(args[i]))
            {
                if (words > 0)
                {
                    break;
                }

                continue;
            }

            words++;
            string word = TextOf(args[i]);
            if (word.Length > 0 && word.Length < "filled".Length
                && "filled".StartsWith(word, StringComparison.OrdinalIgnoreCase))
            {
                copy ??= [.. args];
                copy[i] = JgsValue.Str("filled");
            }
        }

        return copy ?? args;
    }

    /// <summary>The spec first, then the named options, so a name always wins over a shorthand.</summary>
    private static void ApplyStemOptions(
        StemPlot plot, string? spec, ParsedArgs parsed, int line, int col)
    {
        if (spec is not null)
        {
            LineSpec drawn = LineSpec.Parse(spec);
            if (drawn.Color is { } color)
            {
                plot.Color = color;
            }

            if (drawn.Dash is { } dash)
            {
                plot.DashStyle = dash;
            }

            if (drawn.Marker is { } marker)
            {
                plot.Marker = marker;
            }
        }

        // MATLAB's 'filled' fills the markers with the stem's own colour.
        if (parsed.Has("filled"))
        {
            plot.MarkerFaceColor = plot.Color ?? PaletteColorFor(plot);

            // R2025b's 'filled' writes the face 'auto', which a MATLAB-dialect script reads back (open
            // item 343, ADR 0376); a face named in the call is its own.
            if (parsed.Named("MarkerFaceColor") is null)
            {
                JgsGraphicsProperties.MarkMarkerFaceAuto(plot);
            }
        }

        if (parsed.Named("Color") is { } stemColor)
        {
            plot.Color = OptionColor(stemColor, line, col, "stem");
        }

        if (parsed.Text("LineStyle") is { } dashWord)
        {
            plot.DashStyle = ParseDashWord(dashWord, plot.DashStyle);
        }

        if (parsed.Text("Marker") is { } markerWord)
        {
            plot.Marker = ParseMarkerWord(markerWord, plot.Marker);
        }

        if (parsed.Named("MarkerFaceColor") is { } face)
        {
            plot.MarkerFaceColor = face.Type == JgsType.String
                && face.AsString.Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : OptionColor(face, line, col, "stem");
        }

        if (parsed.Named("MarkerEdgeColor") is { } markerEdge)
        {
            plot.MarkerEdgeColor = OptionColor(markerEdge, line, col, "stem");
        }

        plot.LineWidth = parsed.Scalar("LineWidth", plot.LineWidth);
        plot.MarkerSize = parsed.Scalar("MarkerSize", plot.MarkerSize);
        plot.Baseline = parsed.Scalar("BaseValue", plot.Baseline);

        if (parsed.Text("ShowBaseLine") is { } shown)
        {
            plot.ShowBaseLine = !shown.Equals("off", StringComparison.OrdinalIgnoreCase);
        }

        if (parsed.Text("DisplayName") is { } label)
        {
            SetDisplayName(plot, label);
        }

        if (parsed.Text("HandleVisibility") is { } visibility)
        {
            JgsHandleRegistry.EntryFor(plot).HandleVisible =
                !visibility.Equals("off", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static readonly OptionSpec HistogramChartOptions = new(
        "histogram",
        Flags: [],
        Names:
        [
            "BinEdges", "BinCounts", "BinWidth", "BinLimits", "BinMethod", "NumBins", "Normalization",
            "DisplayStyle", "Orientation", "BarWidth", "FaceColor", "EdgeColor", "FaceAlpha",
            "EdgeAlpha", "LineWidth", "LineStyle", "DisplayName", "HandleVisibility",
            "DisplayOrder", "NumDisplayBins", "ShowOthers",
        ]);

    /// <summary>
    /// <c>histogram(x)</c> and everything round it: a bin count, a set of edges, counts taken
    /// somewhere else, a table column, a list of names, and the option tail every other chart verb
    /// has had since M42.
    /// <para>
    /// The bins are chosen by <c>histcounts</c>' own rule — the model calls the same kernel, so the
    /// bars a script draws and the numbers it checks them against are one arithmetic rather than two
    /// that agree by inspection. Before M77 this verb took a count and nothing else, and the ten
    /// equal bins it always cut were the only histogram this build could draw.
    /// </para>
    /// </summary>

    /// <summary>
    /// <c>upper</c> and <c>lower</c> over what MATLAB accepts (measured R2025b): a char row or
    /// matrix is mapped, a cell must hold char rows and is mapped element by element with its shape
    /// kept, and anything else — a number, a logical, a struct, a handle — is handed back untouched,
    /// which is what lets <c>strcmp(upper(dia), 'NAN')</c> ask a question of an argument that may
    /// be either. String arrays never arrive here: the elementwise wrapper maps them first.
    /// </summary>
    private static JgsValue CaseMapped(
        string name, IReadOnlyList<JgsValue> args, Func<string, string> map, int line, int col)
    {
        Arity(name, args, 1, line, col);
        JgsValue value = args[0];
        if (value.Type == JgsType.String)
        {
            return JgsValue.Str(map(value.AsString));
        }

        if (value.IsCharMatrix)
        {
            return JgsValue.CharMatrix(System.Array.ConvertAll(value.CharMatrixRows(), row => map(row)));
        }

        if (value.Type == JgsType.Cell)
        {
            JgsValue[] cells = value.AsCell;
            var mapped = new JgsValue[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i].Type != JgsType.String)
                {
                    throw new JgsRuntimeException(line, col, $"MATLAB:{name}:CellsMustContainChars",
                        "Cell elements must be character arrays.");
                }

                mapped[i] = JgsValue.Str(map(cells[i].AsString));
            }

            JgsValue cell = JgsValue.Cell(mapped);
            cell.Reshape(value.Rows, value.Cols);
            return cell;
        }

        return value;
    }

    // --- hist ---------------------------------------------------------------------------------------

    /// <summary>
    /// <c>[n, x] = hist(y, m)</c>, the legacy histogram, by MATLAB's own arithmetic (R2025b): a count
    /// <c>m</c> cuts the finite range of the data into <c>floor(m)</c> equal bins (a constant range
    /// is widened to one unit per bin about the value), a vector is the bin centres, and each bin
    /// takes the values above its lower edge up to and including its upper one, the outer two
    /// reaching to infinity. NaN is skipped; a matrix is counted column by column. With no output
    /// wanted the bins are drawn as bars instead.
    /// </summary>
    private static JgsValue[] Hist(IReadOnlyList<JgsValue> args, int wanted, int line, int col)
    {
        if (args.Count == 0)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:narginchk:notEnoughInputs", "Not enough input arguments.");
        }

        ArityRange("hist", args, 1, 2, line, col);
        static bool Numeric(JgsValue value) =>
            value.Type is JgsType.Number or JgsType.Bool
            || (value.Type == JgsType.Array && !value.IsStringArray && !value.IsCharMatrix);

        JgsValue y = args[0];
        if (!Numeric(y) || (args.Count == 2 && !Numeric(args[1])))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:hist:InvalidInput",
                "Input arguments must be numeric or a categorical array.");
        }

        double[] flat = FlattenColumnMajor("hist", y, line, col);
        bool matrix = y.Type == JgsType.Array && y.Rows > 1 && y.Cols > 1 && flat.Length > 0;
        int columns = matrix ? y.Cols : 1;
        int height = matrix ? y.Rows : flat.Length;

        int bins = 10;
        double[]? centers = null;
        bool centersDown = false;
        if (args.Count == 2)
        {
            double[] given = FlattenColumnMajor("hist", args[1], line, col);
            if (given.Length == 1)
            {
                double count = given[0];
                if (!(count >= 0) || double.IsInfinity(count))
                {
                    throw new JgsRuntimeException(line, col, "hist: the number of bins must be a non-negative number.");
                }

                bins = (int)System.Math.Floor(count);
            }
            else if (given.Length == 0)
            {
                throw new JgsRuntimeException(line, col, "hist: the bins are a count or a vector of centres.");
            }
            else
            {
                centers = given;
                centersDown = args[1].Type == JgsType.Array && args[1].Rows > 1;
                bins = centers.Length;
            }
        }

        // No data at all: MATLAB numbers the bins 1..m down a column and counts nothing.
        if (flat.Length == 0 && centers is null)
        {
            var numbered = new double[bins];
            for (int i = 0; i < bins; i++)
            {
                numbered[i] = i + 1;
            }

            return HistAnswers(new double[bins], numbered, 1, bins, xDown: true, wanted, line, col);
        }

        // The range is the whole matrix's, so every column is cut into the same bins and one set
        // of centres answers for all of them.
        double lo = double.PositiveInfinity;
        double hi = double.NegativeInfinity;
        foreach (double v in flat)
        {
            if (double.IsFinite(v))
            {
                lo = System.Math.Min(lo, v);
                hi = System.Math.Max(hi, v);
            }
        }

        if (lo > hi)
        {
            lo = hi = 0; // nothing finite: MATLAB centres the bins about zero
        }

        // The edges, from MATLAB's arithmetic: a count spaces them from the low end by the bin
        // width, centres put them half a gap above each centre.
        double[] edges = new double[bins + 1];
        double[] shared;
        if (centers is null)
        {
            if (lo == hi)
            {
                lo -= System.Math.Floor(bins / 2.0) + 0.5;
                hi += System.Math.Ceiling(bins / 2.0) - 0.5;
            }

            double width = (hi - lo) / bins;
            shared = new double[bins];
            for (int i = 0; i <= bins; i++)
            {
                edges[i] = lo + (width * i);
            }

            edges[bins] = hi;
            for (int i = 0; i < bins; i++)
            {
                shared[i] = edges[i] + (width / 2);
            }
        }
        else
        {
            double[] sorted = (double[])centers.Clone();
            System.Array.Sort(sorted);
            for (int i = 0; i < bins - 1; i++)
            {
                edges[i + 1] = sorted[i] + ((sorted[i + 1] - sorted[i]) / 2);
            }

            double first = bins > 1 ? sorted[0] - ((sorted[1] - sorted[0]) / 2) : sorted[0] - 0.5;
            double last = bins > 1 ? sorted[^1] + ((sorted[^1] - sorted[^2]) / 2) : sorted[^1] + 0.5;
            edges[0] = System.Math.Min(first, lo);
            edges[bins] = System.Math.Max(last, hi);
            shared = centers;
        }

        var counts = new double[bins * columns];
        for (int c = 0; c < columns; c++)
        {
            ReadOnlySpan<double> data = flat.AsSpan(c * height, height);

            // Bin k holds the values above edge k and at or below edge k + 1; the first and the
            // last bins also take everything beyond them.
            if (bins > 0)
            {
                foreach (double v in data)
                {
                    if (double.IsNaN(v))
                    {
                        continue;
                    }

                    int k = 0;
                    while (k < bins - 1 && edges[k + 1] < v)
                    {
                        k++;
                    }

                    counts[(c * bins) + k]++;
                }
            }

            if (wanted == 0 && bins > 0)
            {
                double[] column = new double[bins];
                System.Array.Copy(counts, c * bins, column, 0, bins);
                HistogramPlot bars = JG.Histogram(HistogramPlot.FromCounts(edges, column));
                // MATLAB's bars are a patch coloured through the colormap, which puts them at its
                // low end: parula's blue-violet, black-edged.
                bars.EdgeColor = Color.FromRgb(0, 0, 0);
                bars.FaceColor = (bars.Axes?.ResolveColormap() ?? Colormap.Parula).Sample(0);
            }
        }

        return HistAnswers(counts, shared, columns, bins, xDown: centersDown || matrix, wanted, line, col);
    }

    /// <summary>The counts, one row per column of data, and the centres, across or down.</summary>
    private static JgsValue[] HistAnswers(
        double[] counts, double[] centers, int columns, int bins, bool xDown, int wanted, int line, int col)
    {
        if (wanted == 0)
        {
            return [];
        }

        JgsValue n = columns == 1
            ? JgsMatrix.FromColumnMajor(counts, 1, bins)
            : JgsMatrix.FromColumnMajor(counts, bins, columns);
        if (wanted == 1)
        {
            return [n];
        }

        JgsValue x = xDown
            ? JgsMatrix.FromColumnMajor(centers, centers.Length, 1)
            : JgsMatrix.FromColumnMajor(centers, 1, centers.Length);
        return [n, x];
    }

    /// <summary>
    /// A histogram of categories counted already (open item 120): the bars stand on the counting
    /// numbers, one a category in the order given, and the options are histogram's own.
    /// </summary>
    internal static JgsValue CategoricalHistogram(
        AxesModel? named, IReadOnlyList<JgsValue> options, string[] categories, double[] counts, int line, int col) =>
        OnAxes(named, () =>
        {
            ParsedArgs parsed = HistogramChartOptions.Parse(options, 0, line, col);
            return Handle(HistogramTail(JG.Histogram(HistogramPlot.FromCategories(categories, counts)), parsed, line, col));
        });

    private static JgsValue Histogram(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count > 0 && args[0].Type == JgsType.Table)
        {
            ArityRange("histogram", args, 2, 3, line, col);
            int tableBins = args.Count == 3 ? Count("histogram", args, 2, line, col) : 10;
            return Handle(JG.Histogram(
                Tbl("histogram", args, 0, line, col), Str("histogram", args, 1, line, col), tableBins));
        }

        ParsedArgs parsed = HistogramChartOptions.Parse(args, 2, line, col);
        double[]? givenEdges = parsed.Vector("BinEdges");
        double[]? givenCounts = parsed.Vector("BinCounts");
        double[]? limits = parsed.Vector("BinLimits");
        double? width = parsed.Named("BinWidth") is null ? null : parsed.Scalar("BinWidth", 0);
        int? requested = parsed.Named("NumBins") is null
            ? null
            : (int)System.Math.Round(parsed.Scalar("NumBins", 10));
        string rule = parsed.Word(
            "BinMethod", "auto", "auto", "scott", "sturges", "sqrt", "fd", "integers");

        if (limits is { Length: not 2 })
        {
            throw new JgsRuntimeException(line, col, "histogram: 'BinLimits' takes a [low high] pair.");
        }

        if (width is { } step && (!(step > 0) || !double.IsFinite(step)))
        {
            throw new JgsRuntimeException(line, col, "histogram: 'BinWidth' must be positive.");
        }

        // A list of names is counted by name, and the bars stand on the counting numbers.
        if (parsed.Positional.Count > 0 && parsed.Positional[0].Type is JgsType.Cell)
        {
            string[] names = CellOfNames("histogram", parsed.Positional[0], line, col);
            (string[] distinct, double[] counts) = CountedByName(names);
            return Handle(HistogramTail(
                JG.Histogram(HistogramPlot.FromCategories(distinct, counts)), parsed, line, col));
        }

        double[]? data = null;
        if (givenCounts is not null)
        {
            if (parsed.Positional.Count > 0)
            {
                throw new JgsRuntimeException(line, col,
                    "histogram: 'BinCounts' is the counting already done, so there is no data to count.");
            }

            if (givenEdges is null)
            {
                throw new JgsRuntimeException(line, col,
                    "histogram: 'BinCounts' needs 'BinEdges' to say where the bins are.");
            }
        }
        else
        {
            if (parsed.Positional.Count == 0)
            {
                throw new JgsRuntimeException(line, col,
                    "histogram expects the values to count: histogram(x).");
            }

            data = HistogramReadings(parsed.Positional[0], line, col);
            if (parsed.Positional.Count == 2)
            {
                JgsValue second = parsed.Positional[1];
                if (second.Type is JgsType.Number or JgsType.Bool)
                {
                    requested = Count("histogram", parsed.Positional, 1, line, col);
                    if (requested < 1)
                    {
                        throw new JgsRuntimeException(line, col, "histogram needs at least one bin.");
                    }
                }
                else
                {
                    givenEdges = ToDoubles("histogram", second, line, col);
                }
            }
        }

        if (givenEdges is { Length: < 2 })
        {
            throw new JgsRuntimeException(line, col, "histogram: bin edges come in twos or more.");
        }

        if (givenEdges is not null && (requested is not null || width is not null || limits is not null))
        {
            throw new JgsRuntimeException(line, col,
                "histogram: bin edges already say where every bin is, so a count, width or limits "
                + "cannot be given too.");
        }

        // The readings are ranged and counted by histcounts' own kernels (the every-row plan's I10,
        // ADR 0331): a named count needs only the finite range, which is one threaded scan, and
        // the tally is cut into blocks across threads and added in bin order. The rule that picks
        // the edges and the rule that picks a bin are the ones they were.
        double[] edges;
        if (givenEdges is not null)
        {
            edges = givenEdges;
        }
        else if (data is not null && requested is { } named && width is null && limits is null)
        {
            (double low, double high, bool any) = PackedMath.FiniteRange(ManagedBuffer.Adopt(data));
            edges = any ? Binning.CountedEdges(low, high, named)
                : JgsRunningDialect.ThreadIsMatlab ? Binning.UnitEdges(named) // R2025b's 0:n (open item 327, ADR 0372)
                : Binning.CountedEdges(0, 1, named);
        }
        else
        {
            edges = Binning.EdgesFor(data!, requested, width, limits, rule);
        }

        HistogramPlot plot;
        if (data is null)
        {
            plot = HistogramPlot.FromCounts(edges, givenCounts!);
        }
        else if (HistogramEdgesRise(edges))
        {
            long[] tally = CountBins(ManagedBuffer.Adopt(data), edges, null, 1);
            var counted = new double[tally.Length];
            for (int k = 0; k < tally.Length; k++)
            {
                counted[k] = tally[k];
            }

            plot = HistogramPlot.Counted(data, edges, counted);
        }
        else
        {
            plot = new HistogramPlot(data, edges);
        }

        // The bins are settled: the rule and the limits are written down beside them, not applied
        // again. Setting them through the properties cut the bins a second time by the automatic
        // rule, which threw away a named count, a named width and named edges alike
        // (histogram(x, 200) drew the automatic rule's bins) and ranged and counted the readings
        // twice. R2025b reads the method of such a histogram back as 'manual'.
        // Named edges are named limits too: R2025b reads BinLimitsMode 'manual' (ADR 0361).
        bool named1 = givenEdges is not null || requested is not null || width is not null;
        plot.NameBinning(
            named1 ? "manual" : rule,
            limits ?? (givenEdges is not null && givenCounts is null ? [edges[0], edges[^1]] : null));

        return Handle(HistogramTail(JG.Histogram(plot), parsed, line, col));
    }

    /// <summary>
    /// The readings a histogram keeps, as one managed array: a packed array is copied grain by
    /// grain across threads into an array nobody has to zero first.
    /// </summary>
    private static double[] HistogramReadings(JgsValue given, int line, int col)
    {
        if (!given.IsPacked || given.IsPackedComplex || given.ArrayLength < ParallelKernels.MemoryBoundThreshold)
        {
            return FlattenColumnMajor("histogram", given, line, col);
        }

        NumericBuffer source = given.AsBuffer;
        double[] kept = GC.AllocateUninitializedArray<double>(source.Length);
        PackedMath.Copy(source, ManagedBuffer.Adopt(kept));
        GC.KeepAlive(given);
        return kept;
    }

    /// <summary>Whether every edge is above the one before it, which is what a tally needs.</summary>
    private static bool HistogramEdgesRise(double[] edges)
    {
        for (int i = 1; i < edges.Length; i++)
        {
            if (!(edges[i] > edges[i - 1]))
            {
                return false;
            }
        }

        return edges.Length >= 2;
    }

    /// <summary>How many times each name appears, in the order the names were first seen.</summary>
    private static (string[] Names, double[] Counts) CountedByName(IReadOnlyList<string> names)
    {
        var order = new List<string>();
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (!counts.ContainsKey(name))
            {
                order.Add(name);
                counts[name] = 0;
            }

            counts[name]++;
        }

        return ([.. order], [.. order.Select(name => counts[name])]);
    }

    /// <summary>The appearance options, applied after the bins are settled.</summary>
    private static HistogramPlot HistogramTail(HistogramPlot plot, ParsedArgs parsed, int line, int col)
    {
        plot.Normalization = parsed.Word(
            "Normalization", "count",
            "count", "countdensity", "cumcount", "probability", "pdf", "cdf") switch
        {
            "countdensity" => HistogramNormalization.CountDensity,
            "cumcount" => HistogramNormalization.Cumulative,
            "probability" => HistogramNormalization.Probability,
            "pdf" => HistogramNormalization.Density,
            "cdf" => HistogramNormalization.CumulativeProbability,
            _ => HistogramNormalization.Count,
        };

        plot.DisplayStyle = parsed.Word("DisplayStyle", "bar", "bar", "stairs") == "stairs"
            ? HistogramDisplayStyle.Stairs
            : HistogramDisplayStyle.Bar;
        plot.Orientation = parsed.Word("Orientation", "vertical", "vertical", "horizontal") == "horizontal"
            ? HistogramOrientation.Horizontal
            : HistogramOrientation.Vertical;

        // In the MATLAB dialect the colour words are the property's: 'auto', 'none', and a stairs
        // histogram's face refused unless 'none' (open item 348, ADR 0382; probe p8ec).
        if (JgsRunningDialect.ThreadIsMatlab && plot.DisplayStyle == HistogramDisplayStyle.Stairs)
        {
            JgsGraphicsProperties.HistogramMadeAsStairs348(plot);
        }

        JgsRuntimeException? stairsFace = null;
        if (parsed.Named("FaceColor") is { } face)
        {
            if (JgsRunningDialect.ThreadIsMatlab)
            {
                stairsFace = WriteHistogramFaceKept354(plot, face, line, col);
            }
            else
            {
                plot.FaceColor = OptionColor(face, line, col, "histogram");
            }
        }

        // R2025b's own edge, 33/255 grey half a point wide, on a histogram of bars; its stairs keep
        // their edge and take the width (open item 343, ADR 0376).
        if (JgsRunningDialect.ThreadIsMatlab)
        {
            if (plot.DisplayStyle == HistogramDisplayStyle.Bar)
            {
                plot.EdgeColor = MatlabFactoryEdge;
            }

            plot.LineWidth = MatlabFactoryEdgeWidth;
        }

        if (stairsFace is not null)
        {
            throw stairsFace; // the histogram stays drawn, as R2025b's does (open item 354, ADR 0395)
        }

        if (parsed.Named("EdgeColor") is { } edge)
        {
            plot.EdgeColor = JgsRunningDialect.ThreadIsMatlab
                ? JgsGraphicsProperties.HistogramColourWord348(JgsHandleRegistry.EntryFor(plot), "EdgeColor", edge, line, col) // open item 348
                : OptionColor(edge, line, col, "histogram");
        }

        plot.FaceAlpha = parsed.Scalar("FaceAlpha", plot.FaceAlpha);
        plot.EdgeAlpha = parsed.Scalar("EdgeAlpha", plot.EdgeAlpha);
        plot.LineWidth = parsed.Scalar("LineWidth", plot.LineWidth);
        plot.BarWidth = parsed.Scalar("BarWidth", plot.BarWidth);
        plot.NumDisplayBins = (int)System.Math.Round(parsed.Scalar("NumDisplayBins", plot.NumDisplayBins));
        plot.DisplayOrder = parsed.Word("DisplayOrder", "data", "data", "ascend", "descend") switch
        {
            "ascend" => CategoryDisplayOrder.Ascend,
            "descend" => CategoryDisplayOrder.Descend,
            _ => CategoryDisplayOrder.Data,
        };

        if (parsed.Text("ShowOthers") is { } others)
        {
            plot.ShowOthers = others.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        if (parsed.Text("LineStyle") is { } dash)
        {
            plot.LineStyle = ParseDashWord(dash, plot.LineStyle);
        }

        if (parsed.Text("DisplayName") is { } label)
        {
            SetDisplayName(plot, label);
        }

        if (parsed.Text("HandleVisibility") is { } visibility)
        {
            JgsHandleRegistry.EntryFor(plot).HandleVisible =
                !visibility.Equals("off", StringComparison.OrdinalIgnoreCase);
        }

        return plot;
    }

    /// <summary>
    /// <c>errorbar(y, err)</c>, <c>errorbar(x, y, err)</c>, <c>errorbar(x, y, neg, pos)</c>, each with
    /// an optional trailing <c>LineSpec</c>, and the table form.
    /// <para>
    /// Until M70 only the three-argument spelling ran; the other three refused by arity, which M69's
    /// form probe recorded. The asymmetric case needed nothing new below this: <c>ErrorBarPlot</c> has
    /// held a separate low and high array since M6 and the symmetric constructor passes the same one
    /// twice. The horizontal forms are a different matter and are refused by name — see below.
    /// </para>
    /// </summary>
    /// <summary>
    /// Takes the LineSpec out of a call that also has an option tail. It cannot simply be the last
    /// word, or the first word that looks like one: <c>'Marker', 's'</c> puts a perfectly good spec
    /// in the value slot, and peeling that would leave the option without its value. So the walk
    /// steps over each option name together with what follows it, and the spec is the first word
    /// left that spells one.
    /// </summary>
    private static (IReadOnlyList<JgsValue> Remaining, string? Spec) PeelSpecFor(
        OptionSpec spec, IReadOnlyList<JgsValue> args)
    {
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i].Type != JgsType.String)
            {
                continue;
            }

            string word = args[i].AsString;
            if (spec.Knows(word))
            {
                if (spec.KnowsName(word))
                {
                    i++;
                }

                continue;
            }

            if (!IsLineSpecWord(word))
            {
                continue;
            }

            return ([.. args.Take(i), .. args.Skip(i + 1)], word);
        }

        return (args, null);
    }

    private static readonly OptionSpec ErrorBarOptions = new(
        "errorbar",
        Flags: ["vertical", "horizontal", "both"],
        Names:
        [
            "CapSize", "Color", "LineStyle", "LineWidth", "Marker", "MarkerSize",
            "MarkerEdgeColor", "MarkerFaceColor", "DisplayName", "HandleVisibility",
        ]);

    /// <summary>The named options, applied after the spec so that a name always wins.</summary>
    private static void ApplyErrorBarOptions(
        ErrorBarPlot plot, ParsedArgs parsed, int line, int col)
    {
        if (parsed.Named("Color") is { } color)
        {
            plot.Color = OptionColor(color, line, col, "errorbar");
        }

        if (parsed.Text("LineStyle") is { } dash)
        {
            plot.DashStyle = ParseDashWord(dash, plot.DashStyle);
        }

        if (parsed.Text("Marker") is { } markerWord)
        {
            plot.Marker = ParseMarkerWord(markerWord, plot.Marker);
        }

        if (parsed.Named("MarkerFaceColor") is { } face)
        {
            plot.MarkerFaceColor = face.Type == JgsType.String
                && face.AsString.Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : OptionColor(face, line, col, "errorbar");
        }

        if (parsed.Named("MarkerEdgeColor") is { } edge)
        {
            plot.MarkerEdgeColor = OptionColor(edge, line, col, "errorbar");
        }

        plot.CapSize = parsed.Scalar("CapSize", plot.CapSize);
        plot.LineWidth = parsed.Scalar("LineWidth", plot.LineWidth);
        plot.MarkerSize = parsed.Scalar("MarkerSize", plot.MarkerSize);

        if (parsed.Text("DisplayName") is { } label)
        {
            SetDisplayName(plot, label);
        }

        if (parsed.Text("HandleVisibility") is { } visibility)
        {
            JgsHandleRegistry.EntryFor(plot).HandleVisible =
                !visibility.Equals("off", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static JgsValue ErrorBar(IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count > 0 && args[0].Type == JgsType.Table)
        {
            Arity("errorbar", args, 4, line, col);
            return Handle(JG.ErrorBar(Tbl("errorbar", args, 0, line, col), Str("errorbar", args, 1, line, col), Str("errorbar", args, 2, line, col), Str("errorbar", args, 3, line, col)));
        }

        // The LineSpec comes off first: it is a word and not an option name, and the parser is
        // right to refuse every word that is neither. The direction is an option word — it was
        // refused outright until M77, when the sideways whiskers were drawn for the first time.
        (IReadOnlyList<JgsValue> peeled, string? spec) = PeelSpecFor(ErrorBarOptions, args);
        ParsedArgs named = ErrorBarOptions.Parse(peeled, 6, line, col);
        string direction = named.Has("horizontal") ? "horizontal"
            : named.Has("both") ? "both"
            : "vertical";
        var rest = new List<JgsValue>(named.Positional);

        ArityRange("errorbar", rest, 2, 6, line, col);
        if (rest.Count == 5)
        {
            throw new JgsRuntimeException(line, col,
                "errorbar takes the sideways reaches in twos: errorbar(x, y, yneg, ypos, xneg, xpos).");
        }

        // A matrix of y draws a series per column, as R2025b's does (open item 112): every matrix
        // argument lends its column, a vector is shared by all. errorbar(y, err) puts the samples at
        // 1, 2, 3, ... — MATLAB's implicit x, and the same one plot(y) uses. The dialect's index
        // base does not enter into it: these are coordinates.
        JgsValue yValue = rest[rest.Count == 2 ? 0 : 1];
        int series = JgsMatrix.RowCount(yValue) > 1 && JgsMatrix.ColCount(yValue) > 1 ? JgsMatrix.ColCount(yValue) : 1;
        double[] Column(int index, int n)
        {
            JgsValue value = rest[index];
            if (series > 1 && JgsMatrix.RowCount(value) > 1 && JgsMatrix.ColCount(value) == series)
            {
                int rows = JgsMatrix.RowCount(value);
                var column = new double[rows];
                for (int r = 0; r < rows; r++)
                {
                    column[r] = JgsMatrix.At(value, r, n).AsNumber;
                }

                return column;
            }

            return DoubleArray("errorbar", rest, index, line, col);
        }

        var made = new List<ErrorBarPlot>();
        bool wasHolding = JG.IsHolding;
        try
        {
            for (int n = 0; n < series; n++)
            {
                double[] first = Column(0, n);
                double[] second = Column(1, n);
                (double[] xs, double[] ys, double[] neg, double[] pos) = rest.Count switch
                {
                    2 => (Ramp1(first.Length), first, second, second),
                    3 => (first, second, Column(2, n), Column(2, n)),
                    _ => (first, second, Column(2, n), Column(3, n)),
                };

                // errorbar(x, y, yneg, ypos, xneg, xpos) — the six-vector form, whose last pair
                // reaches sideways. The three-and-four-argument forms mean the direction word instead.
                double[]? left = rest.Count == 6 ? Column(4, n) : null;
                double[]? right = rest.Count == 6 ? Column(5, n) : null;
                if (direction != "vertical" && left is null)
                {
                    // 'horizontal' reads the one pair of magnitudes sideways instead of upright;
                    // 'both' reads them in both directions, which is what MATLAB draws for a
                    // single err vector.
                    left = neg;
                    right = pos;
                    if (direction == "horizontal")
                    {
                        (neg, pos) = (new double[xs.Length], new double[xs.Length]);
                    }
                }

                ErrorBarPlot plot = JG.ErrorBar(xs, ys, neg, pos);
                JG.Hold(true);
                plot.XImplied = rest.Count == 2;
                if (left is not null)
                {
                    plot.ErrorLeft = left;
                    plot.ErrorRight = right ?? left;
                }

                if (spec is not null)
                {
                    LineSpec parsed = LineSpec.Parse(spec);
                    if (parsed.Color is { } color)
                    {
                        plot.Color = color;
                    }

                    if (parsed.Dash is { } dash)
                    {
                        plot.DashStyle = dash;
                    }

                    if (parsed.Marker is { } marker)
                    {
                        plot.Marker = marker;
                    }

                    // 'o' alone is markers with no line, the same rule plot follows.
                    if (parsed.Dash is null && parsed.Marker is not null)
                    {
                        plot.ShowLine = false;
                    }
                }

                ApplyErrorBarOptions(plot, named, line, col);
                made.Add(plot);
            }
        }
        finally
        {
            JG.Hold(wasHolding);
        }

        return PieceRow(made);
    }

    /// <summary>
    /// Grows a colour grid to cover a surface that came back larger than the data it was built
    /// from, by repeating the border outwards.
    /// <para>
    /// <c>meshz</c> is the reason this exists: it hangs a skirt off the edge of the surface, so the
    /// grid it draws is two rows and two columns bigger than the <c>Z</c> it was handed, and
    /// <c>meshz(Z, C)</c> would otherwise refuse a colour array of exactly the documented size. The
    /// skirt takes the colour of the edge it hangs from, which is what MATLAB shows and the only
    /// reading that does not invent a value. A grid that is the right size already passes straight
    /// through, so every other verb is untouched.
    /// </para>
    /// </summary>
    private static double[,] SkirtColors(double[,] cData, double[,] z)
    {
        int rows = z.GetLength(0);
        int cols = z.GetLength(1);
        int haveRows = cData.GetLength(0);
        int haveCols = cData.GetLength(1);
        if (haveRows == rows && haveCols == cols)
        {
            return cData;
        }

        // Only a symmetric skirt is understood. Anything else is a size mismatch the model should
        // refuse by name rather than have papered over here.
        int padRows = (rows - haveRows) / 2;
        int padCols = (cols - haveCols) / 2;
        if (padRows < 0 || padCols < 0 || haveRows + (2 * padRows) != rows || haveCols + (2 * padCols) != cols)
        {
            return cData;
        }

        var grown = new double[rows, cols];
        for (int r = 0; r < rows; r++)
        {
            int sr = System.Math.Clamp(r - padRows, 0, haveRows - 1);
            for (int c = 0; c < cols; c++)
            {
                grown[r, c] = cData[sr, System.Math.Clamp(c - padCols, 0, haveCols - 1)];
            }
        }

        return grown;
    }

    /// <summary>
    /// Dispatches surf/mesh/meshc: (z) with a matrix, or (x, y, z) with either grid vectors, a
    /// meshgrid pair, or a genuinely parametric pair.
    /// </summary>
    private static JgsValue Surface3D(string name, IReadOnlyList<JgsValue> args, int line, int col,
        Func<double[], double[], double[,], PlotObject> full,
        Func<double[,], PlotObject> zOnly,
        Func<double[,], double[,], double[,], PlotObject> parametric,
        bool takesColorData = true)
    {
        // MATLAB's surf(Z, C) and surf(X, Y, Z, C) colour the surface by an array of their own
        // rather than by height. The trailing C is peeled here, once, because most verbs built on
        // this dispatcher document it and none of them read it before M70.
        //
        // surfl is the exception, and takesColorData is why it is spelled out rather than assumed:
        // its second argument is the light source's direction, so reading it as colour would take a
        // documented argument and quietly mean something else by it.
        // Every one of these verbs documents a trailing run of name/value pairs — surf(X, Y, Z,
        // 'FaceAlpha', 0.4, 'EdgeColor', 'none') is how a MATLAB script makes a surface translucent,
        // and this dispatcher took no options at all before M72. The names are handed to the same
        // property table set() writes through, so whatever the surface answers to is settable at
        // construction and an unknown name refuses by name. The data arguments are never strings, so
        // the first string is where the pairs begin.
        IReadOnlyList<JgsValue> options = [];
        for (int i = 1; i < args.Count; i++)
        {
            if (args[i].Type != JgsType.String)
            {
                continue;
            }

            if ((args.Count - i) % 2 != 0)
            {
                throw new JgsRuntimeException(
                    line, col, $"{name}: every property after the data needs a value.");
            }

            options = [.. args.Skip(i)];
            args = [.. args.Take(i)];
            break;
        }

        JgsValue? cData = null;
        if (takesColorData && args.Count is 2 or 4)
        {
            cData = args[^1];
            args = [.. args.Take(args.Count - 1)];
        }

        JgsValue Coloured(PlotObject drawn)
        {
            if (cData is not null && drawn is SurfacePlot surface)
            {
                try
                {
                    JgsValue colors = cData;
                    if (JgsMatrix.DimsOf(colors).Length <= 2)
                    {
                        double[,] original = Matrix(name, [colors], 0, line, col);
                        double[,] padded = SkirtColors(original, surface.Z);
                        if (!ReferenceEquals(original, padded))
                            colors = JgsMatrix.Build(padded.GetLength(0), padded.GetLength(1), (r,c) => padded[r,c]);
                    }
                    JgsGraphicsProperties.Set(JgsHandleRegistry.EntryFor(surface), "CData", colors, line, col);
                }
                catch (ArgumentException ex)
                {
                    throw new JgsRuntimeException(line, col, $"{name}: {ex.Message}");
                }
            }

            JgsValue handle = Handle(drawn);
            if (options.Count > 0)
            {
                JgsHandleEntry entry = JgsHandleRegistry.EntryFor(drawn);
                for (int i = 0; i < options.Count; i += 2)
                {
                    JgsGraphicsProperties.Set(
                        entry, StrOf(name, options[i], line, col), options[i + 1], line, col);
                }
            }

            return handle;
        }

        if (args.Count == 1)
        {
            return Coloured(AsR2025bMade(name, zOnly(Matrix(name, args, 0, line, col)), counted: true, gridShaped: false));
        }

        Arity(name, args, 3, line, col);
        double[,] z = Matrix(name, args, 2, line, col);
        try
        {
            // A full X/Y pair that is really a meshgrid collapses to its generating vectors, which is
            // the rectilinear fast path and what every surface built on `meshgrid` wants. A pair that
            // varies in both directions -- a sphere, a cylinder -- has no generating vectors to
            // collapse to and is carried through per vertex.
            bool gridShaped = false;
            if (IsFullGrid(args[0]) && IsFullGrid(args[1]))
            {
                double[,] xGrid = Matrix(name, args, 0, line, col);
                double[,] yGrid = Matrix(name, args, 1, line, col);
                if (!IsRectilinearGrid(xGrid, yGrid))
                {
                    return Coloured(AsR2025bMade(name, parametric(xGrid, yGrid, z), counted: false, gridShaped: false));
                }

                gridShaped = true;
            }

            return Coloured(AsR2025bMade(name, full(
                GridVector(name, args, 0, firstRow: true, line, col),
                GridVector(name, args, 1, firstRow: false, line, col),
                z), counted: false, gridShaped));
        }
        catch (ArgumentException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }
    }

    /// <summary>
    /// The readings R2025b's <c>surf</c>, <c>surface</c> and <c>mesh</c> give what they make, in the
    /// MATLAB dialect (open item 314, probe sf1; ADR 0361). Counted positions are 1 to n across and
    /// (1:m)' down, as surf.m and the surface built-in count them, not from 0. A meshgrid pair reads
    /// back as the two matrices it was, though it is drawn over its two vectors. The edges are half a
    /// point wide; a surf's and a surface's are the dark grey 33/255 rather than the colormap, and a
    /// mesh lights its edges and not its faces. The low-level <c>surface</c> holds what it was given:
    /// its positions and its colours read 'manual'. JGS's surfaces are what they were.
    /// </summary>
    private static PlotObject AsR2025bMade(string name, PlotObject made, bool counted, bool gridShaped)
    {
        if (!JgsRunningDialect.ThreadIsMatlab || made is not SurfacePlot surface
            || name is not ("surf" or "surface" or "mesh"))
        {
            return made;
        }

        if (counted)
        {
            int rows = surface.Z.GetLength(0), cols = surface.Z.GetLength(1);
            surface.SetData(Ramp1(cols), Ramp1(rows), surface.Z);
            surface.YColumn = true;
        }

        surface.XReadsAsGrid = gridShaped;
        surface.YReadsAsGrid = gridShaped;
        surface.EdgeWidth = 0.5;
        if (name == "mesh")
        {
            surface.FaceLighting = SurfaceLighting.None;
            surface.EdgeLighting = SurfaceLighting.Flat;
        }
        else if (surface.EdgeColor is null && !surface.ColormapEdges && surface.Style != SurfaceStyle.Wireframe)
        {
            surface.EdgeColor = PcolorEdgeColor;
        }

        if (name == "surface")
        {
            surface.XImplied = false;
            surface.YImplied = false;
            surface.CData ??= (double[,])surface.Z.Clone();
        }
        else
        {
            surface.XImplied = counted;
            surface.YImplied = counted;
        }

        return made;
    }

    /// <summary>Whether a grid argument arrived as a full matrix rather than a generating vector.</summary>
    private static bool IsFullGrid(JgsValue value) =>
        value.Type == JgsType.Array && value.Rows > 1 && value.Cols > 1;

    /// <summary>
    /// Whether an X/Y pair is what <c>meshgrid</c> produces: X the same down every column and Y the
    /// same across every row, so the pair carries no more information than two vectors. A NaN
    /// anywhere fails the comparison and keeps the grid parametric, which is the safe direction.
    /// </summary>
    private static bool IsRectilinearGrid(double[,] x, double[,] y)
    {
        int rows = x.GetLength(0);
        int cols = x.GetLength(1);
        if (y.GetLength(0) != rows || y.GetLength(1) != cols)
        {
            return false;
        }

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (x[r, c] != x[0, c] || y[r, c] != y[r, 0])
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// A grid coordinate argument as its generating vector: meshgrid's full X/Y matrices collapse
    /// to their first row/column (MATLAB accepts either form), a vector passes through.
    /// </summary>
    private static double[] GridVector(string name, IReadOnlyList<JgsValue> args, int index, bool firstRow, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type == JgsType.Array && value.Rows > 1 && value.Cols > 1)
        {
            int count = firstRow ? value.Cols : value.Rows;
            var vector = new double[count];
            for (int i = 0; i < count; i++)
            {
                // Column-major storage: element (r, c) sits at r + c*Rows.
                JgsValue element = value.ElementAt(firstRow ? i * value.Rows : i);
                vector[i] = element.AsNumber;
            }

            return vector;
        }

        return DoubleArray(name, args, index, line, col);
    }

    /// <summary>
    /// Dispatches contour/contourf/contour3. The three differ only in where the geometry ends up:
    /// flat lines, flat bands, or lines lifted to the height of the level each one traces.
    /// </summary>
    private static JgsValue Contour(
        string name, IReadOnlyList<JgsValue> args, JGraphScriptGlobals host, int line, int col, bool filled, bool elevated = false)
    {
        int firstWord = args.ToList().FindIndex(v => v.Type == JgsType.String);
        IReadOnlyList<JgsValue> options = firstWord < 0 ? [] : args.Skip(firstWord).ToArray();
        args = firstWord < 0 ? args : args.Take(firstWord).ToArray();
        string? spec = null;
        if (options.Count % 2 == 1) { spec = StrOf(name, options[0], line, col); options = options.Skip(1).ToArray(); }
        ArityRange(name, args, 1, 4, line, col);

        // contour(Z) and contour(Z, levels) index the grid by row and column, the way surf(Z) does.
        // Two arguments cannot be an x and a y, so which form was meant is never in doubt.
        bool gridded = args.Count >= 3;
        int levelSlot = gridded ? 3 : 1;

        double[,] z = Matrix(name, args, gridded ? 2 : 0, line, col);
        double[] x = gridded
            ? GridVector(name, args, 0, firstRow: true, line, col)
            : Counting(z.GetLength(1));
        double[] y = gridded
            ? GridVector(name, args, 1, firstRow: false, line, col)
            : Counting(z.GetLength(0));

        double[]? levels = args.Count > levelSlot
            ? args[levelSlot].Type is JgsType.Number or JgsType.Bool
                ? [args[levelSlot].AsNumber]
                : ToDoubles(name, args[levelSlot], line, col)
            : null;

        // A scalar fourth argument is a level COUNT: n evenly spaced levels across z's range. R2025b
        // reads every scalar as a count — floor(n) levels, none for 0, a refusal below — where JGS
        // keeps 1 and a fraction as a level of that value (open item 113).
        bool matlab = JgsRunningDialect.ThreadIsMatlab;
        bool counted = false;
        if (levels is { Length: 1 } && args[levelSlot].Type is JgsType.Number or JgsType.Bool
            && (matlab || (levels[0] >= 2 && levels[0] == System.Math.Floor(levels[0]))))
        {
            if (matlab && levels[0] < 0)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:contour:NMustNotBeNegative",
                    "Number of contour levels must not be negative.");
            }

            levels = CountedLevels(z, (int)System.Math.Floor(levels[0]));
            counted = true;
        }

        // R2025b lists a level once however often the vector names it ([5 5] is one level), and
        // says so when there is nothing to draw (open item 113).
        if (matlab && levels is not null && !counted)
        {
            levels = levels.Distinct().ToArray();
        }

        if (matlab && IsConstantField(z))
        {
            Warn(host, "MATLAB:contour:ConstantData", "Contour not rendered for constant ZData");
        }

        try
        {
            ContourPlot drawn = elevated ? JG.Contour3(x, y, z, levels)
                : filled ? JG.ContourF(x, y, z, levels)
                : JG.Contour(x, y, z, levels);

            // R2025b's automatic levels are the multiples of a round step (open item 113).
            drawn.RoundLevels = matlab;
            drawn.LevelsFromCount = counted;

            // Whether the positions were counted out of the grid is what XDataMode reports, and the
            // one-matrix form is exactly the case where they were.
            drawn.XImplied = !gridded;
            drawn.YImplied = !gridded;
            if (spec is not null)
            {
                LineSpec style = LineSpec.Parse(spec);
                if (style.Dash is { } dash) drawn.LineDash = dash;
                if (style.Color is { } color) drawn.LineColor = color;
            }
            for (int i = 0; i < options.Count; i += 2)
                JgsGraphicsProperties.Set(JgsHandleRegistry.EntryFor(drawn), StrOf(name, options[i], line, col), options[i+1], line, col);
            return Handle(drawn);
        }
        catch (ArgumentException ex)
        {
            throw new JgsRuntimeException(line, col, ex.Message);
        }
    }

    /// <summary>
    /// <paramref name="count"/> levels spaced evenly strictly inside the finite range of
    /// <paramref name="z"/> — what <c>contour(Z, n)</c> and <c>contourc(Z, n)</c> draw (R2025b's
    /// <c>linspace(min, max, n + 2)</c> without its ends), and nothing for a count of zero.
    /// </summary>
    internal static double[] CountedLevels(double[,] z, int count)
    {
        double zMin = double.PositiveInfinity, zMax = double.NegativeInfinity;
        foreach (double v in z)
        {
            if (double.IsFinite(v))
            {
                zMin = System.Math.Min(zMin, v);
                zMax = System.Math.Max(zMax, v);
            }
        }

        if (count <= 0 || !double.IsFinite(zMin) || !double.IsFinite(zMax))
        {
            return [];
        }

        var levels = new double[count];
        for (int i = 0; i < count; i++)
        {
            levels[i] = zMin + ((zMax - zMin) * (i + 1) / (count + 1));
        }

        return levels;
    }

    /// <summary>Whether every finite value of <paramref name="z"/> is the same one, or there is none.</summary>
    private static bool IsConstantField(double[,] z)
    {
        double zMin = double.PositiveInfinity, zMax = double.NegativeInfinity;
        foreach (double v in z)
        {
            if (double.IsFinite(v))
            {
                zMin = System.Math.Min(zMin, v);
                zMax = System.Math.Max(zMax, v);
            }
        }

        return !(zMax > zMin);
    }

    /// <summary>1, 2, … n — the coordinates a grid has when a verb was given heights and nothing else.</summary>
    private static double[] Counting(int n)
    {
        var values = new double[n];
        for (int i = 0; i < n; i++)
        {
            values[i] = i + 1;
        }

        return values;
    }

    /// <summary>
    /// The coordinates a drawing verb given heights alone plots them against: MATLAB counts its
    /// samples from 1, and JGS numbers everything from 0.
    /// </summary>
    /// <remarks>
    /// The <see cref="JG"/> facade cannot know which script asked, so its own implicit x has always
    /// been 0-based — which is right for a JGS script and one place to the left for a <c>.m</c> file.
    /// The caller that does know the dialect says so here. <c>bar</c> and <c>area</c> never had the
    /// problem because they build their own coordinates; <c>plot</c>, <c>stem</c> and <c>stairs</c>
    /// let the facade choose, and so drew <c>plot(y)</c> from 0 while <c>bar(y)</c> drew from 1 in
    /// the same figure.
    /// </remarks>
    private static double[] ImplicitX(JgsDialect dialect, int n)
    {
        if (dialect.IsMatlab)
        {
            return Counting(n);
        }

        var values = new double[n];
        for (int i = 0; i < n; i++)
        {
            values[i] = i;
        }

        return values;
    }

    /// <summary>
    /// <c>semilogx</c>, <c>semilogy</c> and <c>loglog</c>: <c>plot</c>, and then a logarithmic ruler
    /// on whichever axis the verb is named for.
    /// </summary>
    /// <remarks>
    /// These three used to read their own arguments, and read only three of them: a call carrying a
    /// name/value pair — <c>semilogy(x, y, '-o', 'LineWidth', 1.2)</c>, which is the form the
    /// documentation opens with — was refused for having five. They are not a different kind of
    /// drawing from <c>plot</c>; they are <c>plot</c> with a ruler changed afterwards, so they run
    /// <see cref="PlotCore"/> and inherit every form it accepts: repeated <c>(x, y, spec)</c> groups,
    /// the option list, a table and its two column names, and datetimes along either axis.
    ///
    /// <para>
    /// The scale is set after the drawing rather than before, because a verb drawn with <c>hold</c>
    /// off clears the axes and would take the ruler with it. The implicit x stays 1-based in both
    /// dialects, which is what these three have always counted from — <c>plot</c>'s 0-based JGS
    /// numbering would put a sample on a logarithmic x axis at a coordinate it has no room for.
    /// </para>
    /// </remarks>
    private static JgsValue Semilog(
        string name, IReadOnlyList<JgsValue> args, JgsDialect dialect, int line, int col,
        bool logX, bool logY)
    {
        JgsValue handles = PlotCore(args, dialect, line, col, verb: name, implicitX: Counting);

        AxesModel axes = JG.Gca();
        if (logX)
        {
            axes.PrimaryXAxis.Scale = AxisScaleType.Logarithmic;
        }

        if (logY)
        {
            axes.PrimaryYAxis.Scale = AxisScaleType.Logarithmic;
        }

        return handles;
    }

    // --- RF network table glue -------------------------------------------------------------------

    /// <summary>Projects an N-port network onto a table: a <c>freq</c> column, per-pair
    /// <c>{prefix}{i}{j}_re/_im</c> columns (ports 1-based), then a constant <c>z0</c> column.</summary>
    private static Table NetworkToTable(SParameterNetwork net, string prefix)
    {
        int points = net.PointCount;
        var columns = new List<TableColumn> { new NumberColumn("freq", (double[])net.Frequencies.Clone()) };
        for (int i = 0; i < net.Ports; i++)
        {
            for (int j = 0; j < net.Ports; j++)
            {
                var re = new double[points];
                var im = new double[points];
                for (int f = 0; f < points; f++)
                {
                    Complex value = net[f, i, j];
                    re[f] = value.Real;
                    im[f] = value.Imaginary;
                }

                columns.Add(new NumberColumn($"{prefix}{i + 1}{j + 1}_re", re));
                columns.Add(new NumberColumn($"{prefix}{i + 1}{j + 1}_im", im));
            }
        }

        var z0 = new double[points];
        System.Array.Fill(z0, net.ReferenceImpedance);
        columns.Add(new NumberColumn("z0", z0));
        return new Table(columns);
    }

    /// <summary>Rebuilds the network domain type from a network table, discovering the parameter prefix from its columns.</summary>
    private static SParameterNetwork TableToNetwork(Table table)
    {
        double[] frequencies = TableSeries.GetNumbers(table, "freq");
        double referenceImpedance = TableSeries.GetNumbers(table, "z0")[0];
        int ports = (int)System.Math.Round(System.Math.Sqrt((table.ColumnCount - 2) / 2.0));
        string prefix = ParameterPrefix(table);
        int points = frequencies.Length;
        var data = new Complex[points * ports * ports];
        for (int i = 0; i < ports; i++)
        {
            for (int j = 0; j < ports; j++)
            {
                double[] re = TableSeries.GetNumbers(table, $"{prefix}{i + 1}{j + 1}_re");
                double[] im = TableSeries.GetNumbers(table, $"{prefix}{i + 1}{j + 1}_im");
                for (int f = 0; f < points; f++)
                {
                    data[((f * ports) + i) * ports + j] = new Complex(re[f], im[f]);
                }
            }
        }

        return new SParameterNetwork(ports, referenceImpedance, frequencies, data);
    }

    /// <summary>The leading letters of the first parameter column (e.g. "s" from "s11_re"); "s" if none is found.</summary>
    private static string ParameterPrefix(Table table)
    {
        foreach (string name in table.ColumnNames)
        {
            if (name.Equals("freq", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("z0", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int end = 0;
            while (end < name.Length && char.IsLetter(name[end]))
            {
                end++;
            }

            if (end > 0)
            {
                return name[..end];
            }
        }

        return "s";
    }

    /// <summary>Reads the (i, j) parameter across frequency from a network table, with 1-based port numbers.</summary>
    private static Complex[] ReadParam(Table table, int i, int j, int line, int col)
    {
        string prefix = ParameterPrefix(table);
        try
        {
            double[] re = TableSeries.GetNumbers(table, $"{prefix}{i}{j}_re");
            double[] im = TableSeries.GetNumbers(table, $"{prefix}{i}{j}_im");
            var result = new Complex[re.Length];
            for (int f = 0; f < result.Length; f++)
            {
                result[f] = new Complex(re[f], im[f]);
            }

            return result;
        }
        catch (KeyNotFoundException)
        {
            throw new JgsRuntimeException(line, col,
                $"There is no parameter ({i}, {j}) in this network (columns: {string.Join(", ", table.ColumnNames)}).");
        }
    }

    private static JgsValue ConvertNetwork(
        string name, IReadOnlyList<JgsValue> args, string prefix,
        Func<SParameterNetwork, SParameterNetwork> convert, int line, int col)
    {
        Arity(name, args, 1, line, col);
        SParameterNetwork net = TableToNetwork(Tbl(name, args, 0, line, col));
        try
        {
            return JgsValue.Table(NetworkToTable(convert(net), prefix));
        }
        catch (NotSupportedException ex)
        {
            throw new JgsRuntimeException(line, col, $"{name}: " + ex.Message);
        }
    }

    private static JgsValue LineCalc(
        string name, IReadOnlyList<JgsValue> args, int line, int col, Func<double, double, double, double> calc)
    {
        Arity(name, args, 3, line, col);
        try
        {
            return JgsValue.Number(calc(
                Num(name, args, 0, line, col),
                Num(name, args, 1, line, col),
                Num(name, args, 2, line, col)));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JgsRuntimeException(line, col, $"{name}: " + ex.Message);
        }
    }

    /// <summary>Reads a complex-or-real scalar argument (for a load/source impedance).</summary>
    private static Complex ComplexScalar(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        return value.Type switch
        {
            JgsType.Number or JgsType.Bool => new Complex(value.AsNumber, 0),
            JgsType.Complex => value.AsComplex,
            _ => throw new JgsRuntimeException(line, col,
                $"{name} expects argument {index + 1} to be a number or complex value, but got a {value.TypeName}."),
        };
    }

    private static JgsValue RfPlot(IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange("rfplot", args, 1, 3, line, col);
        Table table = Tbl("rfplot", args, 0, line, col);
        double[] frequencies = TableSeries.GetNumbers(table, "freq");
        int ports = (int)System.Math.Round(System.Math.Sqrt((table.ColumnCount - 2) / 2.0));

        var pairs = new List<(int I, int J)>();
        if (args.Count == 3)
        {
            pairs.Add((Count("rfplot", args, 1, line, col), Count("rfplot", args, 2, line, col)));
        }
        else
        {
            for (int i = 1; i <= ports; i++)
            {
                for (int j = 1; j <= ports; j++)
                {
                    pairs.Add((i, j));
                }
            }
        }

        bool wasHolding = JG.IsHolding;
        try
        {
            foreach ((int i, int j) in pairs)
            {
                Complex[] parameter = ReadParam(table, i, j, line, col);
                var magnitudeDb = new double[parameter.Length];
                for (int f = 0; f < parameter.Length; f++)
                {
                    magnitudeDb[f] = 20 * System.Math.Log10(Complex.Abs(parameter[f]));
                }

                JG.Plot(frequencies, magnitudeDb).DisplayName = $"S{i}{j}";
                JG.Hold(true);
            }
        }
        finally
        {
            JG.Hold(wasHolding);
        }

        JG.XLabel("Frequency (Hz)");
        JG.YLabel("Magnitude (dB)");
        return JgsValue.Null;
    }

    private static JgsValue SmithPlot(IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange("smithplot", args, 1, 3, line, col);
        Complex[] gamma;
        if (args[0].Type == JgsType.Table)
        {
            Table table = Tbl("smithplot", args, 0, line, col);
            int i = args.Count >= 2 ? Count("smithplot", args, 1, line, col) : 1;
            int j = args.Count >= 3 ? Count("smithplot", args, 2, line, col) : 1;
            gamma = ReadParam(table, i, j, line, col);
        }
        else
        {
            gamma = ComplexArray("smithplot", args, 0, line, col);
        }

        var re = new double[gamma.Length];
        var im = new double[gamma.Length];
        for (int k = 0; k < gamma.Length; k++)
        {
            re[k] = gamma[k].Real;
            im[k] = gamma[k].Imaginary;
        }

        JG.SmithGamma(re, im);
        return JgsValue.Null;
    }

    // audit: mints — every arm builds its rows here or recurses into one that does (V2.2)
    private static JgsValue Filled(string name, IReadOnlyList<JgsValue> args, double value, int line, int col)
    {
        ArityRange(name, args, 1, 2, line, col);

        // A size vector spreads into dimensions: zeros(size(t)) with size = [1, n] (or [n]) gives a
        // flat n-vector; [r, c] with both > 1 gives a matrix.
        if (args.Count == 1 && args[0].Type == JgsType.Array)
        {
            double[] dimensions = DoubleArray(name, args, 0, line, col);
            return dimensions.Length switch
            {
                1 => FilledVector((int)dimensions[0], value, name, line, col),
                2 when dimensions[0] <= 1 || dimensions[1] <= 1 =>
                    FilledVector((int)System.Math.Max(dimensions[0] * dimensions[1], 0), value, name, line, col),
                2 => Filled(name, [JgsValue.Number(dimensions[0]), JgsValue.Number(dimensions[1])], value, line, col),
                _ => throw new JgsRuntimeException(line, col, $"{name} supports at most 2 dimensions."),
            };
        }

        int count = Count(name, args, 0, line, col);
        if (count < 0)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs a non-negative count.");
        }

        // Two arguments build a rows x cols matrix (an array of row arrays).
        if (args.Count == 2)
        {
            int cols = Count(name, args, 1, line, col);
            if (cols < 0)
            {
                throw new JgsRuntimeException(line, col, $"{name} needs a non-negative count.");
            }

            var rows = new JgsValue[count];
            for (int r = 0; r < count; r++)
            {
                rows[r] = FilledVector(cols, value, name, line, col);
            }

            return JgsValue.Array(rows);
        }

        return FilledVector(count, value, name, line, col);
    }

    private static JgsValue FilledVector(int count, double value, string name, int line, int col)
    {
        if (count < 0)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs a non-negative count.");
        }

        if (JgsPacking.Enabled)
        {
            var buffer = JgsPacking.Allocate(count);
            PackedMath.FillConstant(buffer, value);
            return JgsValue.Packed(buffer);
        }

        var result = new JgsValue[count];
        JgsValue element = JgsValue.Number(value);
        for (int i = 0; i < count; i++)
        {
            result[i] = element;
        }

        return JgsValue.Array(result);
    }

    private static JgsValue Reduce(string name, IReadOnlyList<JgsValue> args, int line, int col, Func<double, double, double> op, double seed)
    {
        double[] values = ArrayOfNumbers(name, args, line, col);
        double acc = seed;
        foreach (double v in values)
        {
            acc = op(acc, v);
        }

        return JgsValue.Number(acc);
    }

    /// <summary>
    /// The image fast path shared by sum/mean/min/max: a single image argument reduces straight over
    /// the sample span, so a megapixel image never boxes (and never hits im2mat's element cap).
    /// </summary>
    private static bool TryReduceImage(string name, IReadOnlyList<JgsValue> args, int line, int col, out JgsValue result)
    {
        result = JgsValue.Null;
        if (args.Count != 1 || args[0].Type != JgsType.Image)
        {
            return false;
        }

        ReadOnlySpan<double> pixels = args[0].AsImage.Pixels;
        if (pixels.Length == 0)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs a non-empty image.");
        }

        double total = 0;
        double lowest = double.PositiveInfinity;
        double highest = double.NegativeInfinity;
        foreach (double v in pixels)
        {
            total += v;
            lowest = System.Math.Min(lowest, v);
            highest = System.Math.Max(highest, v);
        }

        result = JgsValue.Number(name switch
        {
            "sum" => total,
            "mean" => total / pixels.Length,
            "min" => lowest,
            _ => highest,
        });
        return true;
    }

    private static JgsValue MinMax(string name, IReadOnlyList<JgsValue> args, int line, int col, bool takeMin)
    {
        if (TryReduceImage(name, args, line, col, out JgsValue image))
        {
            return image;
        }

        if (TryPackedSpan(args, out NumericBuffer packed))
        {
            if (packed.Length == 0)
            {
                throw new JgsRuntimeException(line, col, $"{name} needs at least one value.");
            }

            // Min and Max answer with one of their inputs, so the order they are folded in cannot
            // change the answer — including the two orderings a fold can see, NaN beating everything
            // and negative zero beating positive zero.
            return JgsValue.Number(takeMin ? PackedMath.Min(packed) : PackedMath.Max(packed));
        }

        double[] values;
        if (args.Count == 1 && args[0].Type == JgsType.Array)
        {
            values = DoubleArray(name, args, 0, line, col);
        }
        else
        {
            values = new double[args.Count];
            for (int i = 0; i < args.Count; i++)
            {
                values[i] = Num(name, args, i, line, col);
            }
        }

        if (values.Length == 0)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs at least one value.");
        }

        double best = values[0];
        for (int i = 1; i < values.Length; i++)
        {
            best = takeMin ? System.Math.Min(best, values[i]) : System.Math.Max(best, values[i]);
        }

        return JgsValue.Number(best);
    }

    /// <summary>Dispatches a reader builtin: (path) or (path, skiprows) discarding leading junk rows.</summary>
    private static JgsValue ReadTable(string name, IReadOnlyList<JgsValue> args, int line, int col,
        Func<string, Table> read, Func<string, int, Table> readSkipping)
    {
        ArityRange(name, args, 1, 2, line, col);
        string path = Str(name, args, 0, line, col);
        try
        {
            return JgsValue.Table(args.Count == 2
                ? readSkipping(path, Count(name, args, 1, line, col))
                : read(path));
        }
        catch (JGraph.Data.Import.ImportException ex)
        {
            // A missing or malformed file is a script error, not a process crash.
            throw new JgsRuntimeException(line, col, $"{name}: {ex.Message}");
        }
    }

    // --- Stdlib glue -----------------------------------------------------------------------------

    /// <summary>
    /// Wraps a double[] back into a JGS numeric array value. CONTRACT: the caller hands over a
    /// freshly built array — with packing enabled it is adopted as the value's backing storage
    /// without a copy, so a caller that kept writing through its own reference would corrupt the
    /// script's array. Use <see cref="NumbersCopy"/> for data that something else still owns.
    /// </summary>
    private static JgsValue Numbers(double[] values)
    {
        if (JgsPacking.Enabled)
        {
            return JgsValue.Packed(ManagedBuffer.Adopt(values));
        }

        var result = new JgsValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = JgsValue.Number(values[i]);
        }

        return JgsValue.Array(result);
    }

    /// <summary>A JGS numeric array copied from <paramref name="values"/> (safe for shared storage).</summary>
    private static JgsValue NumbersCopy(ReadOnlySpan<double> values)
    {
        if (JgsPacking.Enabled)
        {
            var buffer = JgsPacking.Allocate(values.Length);
            values.CopyTo(buffer.AsSpan());
            return JgsValue.Packed(buffer);
        }

        var result = new JgsValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = JgsValue.Number(values[i]);
        }

        return JgsValue.Array(result);
    }

    /// <summary>
    /// The variance behind <c>std</c>, <c>variance</c> and <c>var</c>, with MATLAB's weight argument:
    /// <c>0</c> (or absent, or <c>[]</c>) divides by n−1, <c>1</c> divides by n, and a vector of
    /// weights gives each observation its own say. <c>std(x, 1)</c> used to be read as "reduce along
    /// dimension 1" one layer up, which is the bug this argument exists to close.
    /// </summary>
    private static double SampleVariance(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange(name, args, 1, 2, line, col);
        double[] values = ArrayOfNumbers(name, [args[0]], line, col);

        // MATLAB answers 0 for one value under either normalization and NaN for none, rather than
        // refusing: a spread over a single reading is a real question with a boring answer.
        if (values.Length == 0)
        {
            return double.NaN;
        }

        if (values.Length == 1)
        {
            return 0;
        }

        if (args.Count < 2 || (args[1].Type == JgsType.Array && args[1].ArrayLength == 0))
        {
            return JgsStdlib.Variance(values);
        }

        if (args[1].Type is JgsType.Number or JgsType.Bool)
        {
            double flag = args[1].AsNumber;
            if (flag == 0)
            {
                return JgsStdlib.Variance(values);
            }

            if (flag != 1)
            {
                throw new JgsRuntimeException(line, col,
                    $"{name}: the weight must be 0 (divide by n-1), 1 (divide by n), or a vector of weights, but was {flag.ToString(CultureInfo.InvariantCulture)}.");
            }

            double mean = ReduceKernels.GrainSum(values) / values.Length;
            return ReduceKernels.GrainSquaredDeviations(values, mean) / values.Length;
        }

        double[] weights = ToDoubles(name, args[1], line, col);
        if (weights.Length != values.Length)
        {
            throw new JgsRuntimeException(line, col,
                $"{name}: the weight vector has {weights.Length} values but the data has {values.Length}.");
        }

        double total = weights.Sum();
        if (total <= 0 || weights.Any(static w => w < 0))
        {
            throw new JgsRuntimeException(line, col, $"{name}: the weights must be non-negative and add up to more than zero.");
        }

        double weightedMean = values.Select((v, i) => v * weights[i]).Sum() / total;
        return values.Select((v, i) => weights[i] * (v - weightedMean) * (v - weightedMean)).Sum() / total;
    }

    /// <summary>A statistic of a list of numbers, or NaN when the list holds none (M96b).</summary>
    private static JgsValue EmptyOrNumber(double[] values, Func<double[], double> statistic) =>
        JgsValue.Number(values.Length == 0 ? double.NaN : statistic(values));

    private static double[] NonEmpty(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        double[] values = ArrayOfNumbers(name, args, line, col);
        if (values.Length == 0)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs a non-empty array.");
        }

        return values;
    }

    /// <summary>
    /// find's result takes the orientation MATLAB gives it: a column when the subject is a matrix or
    /// a column, so <c>A(find(A &gt; 5))</c> comes back shaped the way the subject was searched.
    /// </summary>
    private static JgsValue FoundIndices(JgsValue indices, JgsValue subject)
    {
        // Finding nothing still answers with a shape (M96b), and the same rule decides it: a row
        // searched answers a row, everything else a column, and the shapeless 0-by-0 answers itself.
        // The > 1 test below never reached this, so every fruitless search came back a bare 1-by-0.
        if (indices.ArrayLength == 0)
        {
            int rows = JgsMatrix.RowCount(subject);
            int cols = JgsMatrix.ColCount(subject);
            (int foundRows, int foundCols) = rows == 0 && cols == 0 ? (0, 0) : rows == 1 ? (1, 0) : (0, 1);
            indices.Reshape(foundRows, foundCols);
            return indices;
        }

        if (indices.ArrayLength > 1 && (JgsMatrix.IsMatrix(subject) || subject.Cols == 1))
        {
            indices.Reshape(indices.ArrayLength, 1);
        }

        return indices;
    }

    internal static JgsValue MapToBool(string name, JgsValue value, Func<double, bool> test, int line, int col,
        Func<Complex, bool>? complexTest = null, PackedMath.MaskTest? kernel = null)
    {
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return JgsValue.Bool(test(value.AsNumber));
        }

        if (TryPackedMask(value, test, complexTest, kernel, out JgsValue packedMask))
        {
            return packedMask;
        }

        if (value.Type == JgsType.Complex && complexTest is not null)
        {
            return JgsValue.Bool(complexTest(value.AsComplex));
        }

        if (value.Type == JgsType.Array)
        {
            JgsValue[] source = value.BoxedElements();
            var result = new JgsValue[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                if (source[i].Type == JgsType.Array)
                {
                    // Recurse so a matrix (an array of rows) yields a matrix-shaped mask, matching
                    // how MapNumeric treats the same shape.
                    result[i] = MapToBool(name, source[i], test, line, col, complexTest);
                    continue;
                }

                if (source[i].Type == JgsType.Complex && complexTest is not null)
                {
                    result[i] = JgsValue.Bool(complexTest(source[i].AsComplex));
                    continue;
                }

                if (source[i].Type is not (JgsType.Number or JgsType.Bool))
                {
                    throw new JgsRuntimeException(line, col, $"{name} expects numeric array elements, but one was a {source[i].TypeName}.");
                }

                result[i] = JgsValue.Bool(test(source[i].AsNumber));
            }

            return JgsMatrix.Like(value, JgsValue.Array(result));
        }

        throw new JgsRuntimeException(line, col, $"{name} expects a number or numeric array, but got a {value.TypeName}.");
    }

    /// <summary>
    /// The mask of a packed array as a packed logical array, read where the storage lies: a known
    /// test runs as <see cref="PackedMath.Mask"/>'s vector kernel across the cores, any other on this
    /// thread one element at a time (a test may read the session, as the handle checks do). The boxed
    /// road made a value per element going in and a Bool per element coming out, and its boxed answer
    /// made every reduction after it boxed too (the every-row plan's I11, ADR 0323).
    /// </summary>
    private static bool TryPackedMask(JgsValue value, Func<double, bool> test, Func<Complex, bool>? complexTest,
        PackedMath.MaskTest? kernel, out JgsValue mask)
    {
        mask = JgsValue.Null;
        if (!JgsPacking.Enabled || value.Type != JgsType.Array || value.ArrayLength == 0)
        {
            return false;
        }

        NumericBuffer dest;
        if (value.IsPacked)
        {
            dest = JgsPacking.AllocateForOverwrite(value.ArrayLength);
            if (kernel is { } known)
            {
                PackedMath.Mask(known, value.AsBuffer, dest);
            }
            else
            {
                ReadOnlySpan<double> source = value.AsBuffer.AsSpan();
                Span<double> into = dest.AsSpan();
                for (int i = 0; i < source.Length; i++)
                {
                    into[i] = test(source[i]) ? 1.0 : 0.0;
                }
            }
        }
        else if (value.IsPackedComplex && complexTest is not null)
        {
            JgsPackedComplex planes = value.AsPackedComplex;
            ReadOnlySpan<double> re = planes.Re.AsSpan();
            ReadOnlySpan<double> im = planes.Im.AsSpan();
            dest = JgsPacking.AllocateForOverwrite(value.ArrayLength);
            Span<double> into = dest.AsSpan();
            for (int i = 0; i < re.Length; i++)
            {
                into[i] = complexTest(new Complex(re[i], im[i])) ? 1.0 : 0.0;
            }
        }
        else
        {
            return false;
        }

        GC.KeepAlive(value);
        mask = JgsValue.Packed(dest, JgsPackedKind.Bool);
        if (value.IsShaped || value.IsNd)
        {
            mask.TakeShapeOf(value);
        }

        return true;
    }

    /// <summary>Element-wise logic over truthiness, broadcasting a scalar across an array.</summary>
    private static JgsValue Logical2(string name, IReadOnlyList<JgsValue> args, int line, int col, Func<bool, bool, bool> op)
    {
        Arity(name, args, 2, line, col);
        JgsValue left = args[0];
        JgsValue right = args[1];

        if (left.Type != JgsType.Array && right.Type != JgsType.Array)
        {
            return JgsValue.Bool(op(left.IsTruthy, right.IsTruthy));
        }

        if (left.Type == JgsType.Array && right.Type == JgsType.Array)
        {
            JgsValue[] a = left.BoxedElements();
            JgsValue[] b = right.BoxedElements();
            if (a.Length != b.Length)
            {
                throw new JgsRuntimeException(line, col,
                    $"{name} cannot combine arrays of different lengths ({a.Length} and {b.Length}).");
            }

            var pairwise = new JgsValue[a.Length];
            for (int i = 0; i < pairwise.Length; i++)
            {
                pairwise[i] = JgsValue.Bool(op(a[i].IsTruthy, b[i].IsTruthy));
            }

            // In the left operand's shape: a matrix answered a flat row (open item 346, ADR 0383).
            return JgsMatrix.Like(left, JgsValue.Array(pairwise));
        }

        bool arrayOnLeft = left.Type == JgsType.Array;
        JgsValue[] array = (arrayOnLeft ? left : right).BoxedElements();
        bool scalar = (arrayOnLeft ? right : left).IsTruthy;
        var result = new JgsValue[array.Length];
        for (int i = 0; i < result.Length; i++)
        {
            bool element = array[i].IsTruthy;
            result[i] = JgsValue.Bool(arrayOnLeft ? op(element, scalar) : op(scalar, element));
        }

        return JgsMatrix.Like(arrayOnLeft ? left : right, JgsValue.Array(result));
    }

    // --- Argument helpers ------------------------------------------------------------------------

    // ScalarAsArray (M52) — why the four helpers below take a bare number where they ask for an array.
    //
    // A scalar is a 1-by-1 array. Rejecting one made sum(7), cumsum(5), diff(5) and every sibling an
    // error where MATLAB answers, and the error was never a considered decision: it was the guard that
    // stopped a scalar reaching AsArray and returning null. Promoting instead turns errors into
    // answers and cannot change an answer that already existed, because the builtins that mean
    // something different by a scalar branch on the type before they ever reach these helpers — the
    // elementwise max(a, b) form, the image reductions, the scalar constructors. Both dialects get it:
    // refusing a scalar was never part of the JGS surface.

    private static JgsValue[] Arr(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return [value]; // a scalar is a 1-by-1 array — see ScalarAsArray
        }

        if (value.Type != JgsType.Array)
        {
            throw new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be an array, but got a {value.TypeName}.");
        }

        // Packed inputs materialize a boxed copy here — read-only use, never worse than the
        // all-boxed world; the hot builtins bypass this with packed fast paths.
        return value.BoxedElements();
    }


    private static JgsValue MapNumeric(string name, JgsValue value, Func<double, double> f, int line, int col,
                                       PackedMath.UnaryOp? vectorOp = null,
                                       PackedMath.Rounding? rounding = null,
                                       PackedMath.CostClass cost = PackedMath.CostClass.Compute)
    {
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return JgsValue.Number(f(value.AsNumber));
        }

        if (value.Type == JgsType.Array)
        {
            if (value.IsPacked)
            {
                // Same arithmetic over the flat buffer: bit-identical results, no per-element boxing.
                var dest = JgsPacking.Allocate(value.ArrayLength);
                if (rounding is { } rule)
                {
                    // A numeric class is not one of Math's functions but a rule about the element,
                    // and the kernel that carries it needs no delegate to apply it (M97).
                    PackedMath.Round(value.AsBuffer, dest, rule);
                }
                else
                {
                    ApplyUnary(value.AsBuffer, dest, f, vectorOp, cost);
                }

                return JgsMatrix.Like(value, JgsValue.Packed(dest));
            }

            JgsValue[] source = value.AsArray;
            var result = new JgsValue[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                // Recurse so nested arrays map elementwise: sin(X) works on meshgrid output.
                result[i] = MapNumeric(name, source[i], f, line, col, vectorOp, rounding, cost);
            }

            return JgsMatrix.Like(value, JgsValue.Array(result));
        }

        throw new JgsRuntimeException(line, col, $"{name} expects a number or numeric array, but got a {value.TypeName}.");
    }

    /// <summary>
    /// Pairwise elementwise application over two arrays (atan2(y, x), hypot, besselj, gammainc).
    /// </summary>
    /// <remarks>
    /// The shape rule is <see cref="JgsBroadcast"/>'s, not one of this method's own: two operands of
    /// the same shape are walked side by side, a scalar is spread over the other, and anything else
    /// goes to the expansion engine the elementwise operators use — so <c>atan2</c> of a column and
    /// a row is their outer table, exactly as <c>./</c> of the same two is. Until M106 this compared
    /// <em>lengths</em> and answered <see cref="JgsValue.Packed"/> without a shape, which refused
    /// that call outright and flattened <c>hypot(A, 1)</c> of a matrix into a row.
    /// </remarks>
    private static JgsValue Zip(string name, JgsValue a, JgsValue b, Func<double, double, double> f, int line, int col,
                                PackedMath.CostClass cost = PackedMath.CostClass.Compute)
    {
        bool aScalar = a.Type is JgsType.Number or JgsType.Bool;
        bool bScalar = b.Type is JgsType.Number or JgsType.Bool;
        if (aScalar && bScalar)
        {
            return JgsValue.Number(f(a.AsNumber, b.AsNumber));
        }

        bool aArray = a.Type == JgsType.Array;
        bool bArray = b.Type == JgsType.Array;
        if (aArray && bArray && !JgsBroadcast.SameShape(a, b))
        {
            return JgsBroadcast.Map(a, b, name, line, col, (left, right) => Zip(name, left, right, f, line, col, cost));
        }

        // Packed fast paths: the same delegate over flat buffers (atan2 over a million samples
        // without a million boxes), through the kernel rather than a loop here, so the chunking and
        // the buffer-lifetime discipline are the ones every other packed operation gets (M92).
        // Shapes outside these fall through to the boxed recursion.
        if (a.IsPacked && b.IsPacked)
        {
            var dest = JgsPacking.Allocate(a.ArrayLength);
            PackedMath.Zip(a.AsBuffer, b.AsBuffer, dest, f, cost: cost);
            return JgsMatrix.Like(a, JgsValue.Packed(dest));
        }

        if (a.IsPacked && bScalar)
        {
            var dest = JgsPacking.Allocate(a.ArrayLength);
            PackedMath.ZipScalar(a.AsBuffer, b.AsNumber, dest, f, cost: cost);
            return JgsMatrix.Like(a, JgsValue.Packed(dest));
        }

        if (aScalar && b.IsPacked)
        {
            var dest = JgsPacking.Allocate(b.ArrayLength);
            PackedMath.ZipScalar(b.AsBuffer, a.AsNumber, dest, f, scalarOnLeft: true, cost: cost);
            return JgsMatrix.Like(b, JgsValue.Packed(dest));
        }

        if (aArray && bArray)
        {
            JgsValue[] left = a.BoxedElements();
            JgsValue[] right = b.BoxedElements();
            var paired = new JgsValue[left.Length];
            for (int i = 0; i < paired.Length; i++)
            {
                paired[i] = Zip(name, left[i], right[i], f, line, col, cost);
            }

            return JgsMatrix.Like(a, JgsValue.Array(paired));
        }

        if (aArray && bScalar)
        {
            JgsValue[] left = a.BoxedElements();
            var spread = new JgsValue[left.Length];
            for (int i = 0; i < spread.Length; i++)
            {
                spread[i] = Zip(name, left[i], b, f, line, col);
            }

            return JgsMatrix.Like(a, JgsValue.Array(spread));
        }

        if (aScalar && bArray)
        {
            JgsValue[] right = b.BoxedElements();
            var spread = new JgsValue[right.Length];
            for (int i = 0; i < spread.Length; i++)
            {
                spread[i] = Zip(name, a, right[i], f, line, col);
            }

            return JgsMatrix.Like(b, JgsValue.Array(spread));
        }

        throw new JgsRuntimeException(line, col,
            $"{name} expects numbers or numeric arrays, but got {a.TypeName} and {b.TypeName}.");
    }

    /// <summary>
    /// The packed-complex arm of <see cref="MapComplexAware"/>: zero-imaginary elements take the
    /// real path (they read as numbers when boxed), the rest take the complex path, and the result
    /// packs as a plain number array when no imaginary parts survive (abs/real/imag/angle) or as a
    /// planar complex array otherwise (conj).
    /// </summary>
    private static JgsValue MapPackedComplex(JgsPackedComplex source, Func<double, double> real,
        Func<Complex, JgsValue> complex, Func<Complex, double>? plain)
    {
        int count = source.Length;
        var reOut = JgsPacking.Allocate(count);
        Span<double> fromRe = source.Re.AsSpan();
        Span<double> fromIm = source.Im.AsSpan();

        if (plain is not null)
        {
            // Nothing this map can answer has an imaginary part, so nothing is minted to find that
            // out. The spectrum of four million samples used to build four million JgsValues here
            // on its way to abs(F), and reading the planes through AsSpan() once per element was
            // the other half of the price.
            // The maps that take this road (abs, real, imag, angle) are pure per element, so the
            // planes are cut across the cores; each element is the same call on the same operands,
            // so the answer is the same to the bit (the every-row plan's I11, ADR 0323).
            NumericBuffer sourceRe = source.Re;
            NumericBuffer sourceIm = source.Im;
            ParallelKernels.For(count, ParallelKernels.MemoryBoundThreshold, null, (start, len) =>
            {
                ReadOnlySpan<double> re = sourceRe.AsSpan(start, len);
                ReadOnlySpan<double> im = sourceIm.AsSpan(start, len);
                Span<double> into = reOut.AsSpan(start, len);
                for (int i = 0; i < len; i++)
                {
                    into[i] = im[i] == 0 ? real(re[i]) : plain(new Complex(re[i], im[i]));
                }
            });

            GC.KeepAlive(source);
            return JgsValue.Packed(reOut);
        }

        var imOut = JgsPacking.Allocate(count);
        Span<double> intoRe = reOut.AsSpan();
        Span<double> intoIm = imOut.AsSpan();
        bool anyImaginary = false;
        for (int i = 0; i < count; i++)
        {
            double re = fromRe[i];
            double im = fromIm[i];
            JgsValue mapped = im == 0 ? JgsValue.Number(real(re)) : complex(new Complex(re, im));
            if (mapped.Type == JgsType.Number)
            {
                intoRe[i] = mapped.AsNumber;
                intoIm[i] = 0;
            }
            else
            {
                Complex written = mapped.AsComplex;
                intoRe[i] = written.Real;
                intoIm[i] = written.Imaginary;
                anyImaginary = true;
            }
        }

        if (anyImaginary)
        {
            return JgsValue.PackedComplexArray(new JgsPackedComplex(reOut, imOut));
        }

        imOut.Dispose();
        return JgsValue.Packed(reOut);
    }

    /// <summary>
    /// A packed elementwise map, through the kernel that names the operation when there is one and
    /// the caller's delegate when there is not. Both compute the same answers: an operation reaches
    /// <see cref="PackedMath.UnaryTiered"/> only when its vector form is exact or its scalar form is
    /// the very <see cref="System.Math"/> function the delegate calls (M92).
    /// </summary>
    private static void ApplyUnary(NumericBuffer source, NumericBuffer dest,
                                   Func<double, double> f, PackedMath.UnaryOp? vectorOp,
                                   PackedMath.CostClass cost = PackedMath.CostClass.Compute)
    {
        if (vectorOp is { } op)
        {
            PackedMath.UnaryTiered(op, source, dest);
        }
        else
        {
            PackedMath.Map(source, dest, f, cost: cost);
        }
    }

    /// <summary>Elementwise map that takes the real path for numbers and the complex path for complex values.</summary>
    private static JgsValue MapComplexAware(string name, JgsValue value, Func<double, double> real, Func<Complex, JgsValue> complex, int line, int col,
                                            PackedMath.UnaryOp? vectorOp = null, Func<Complex, double>? plain = null)
    {
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return JgsValue.Number(real(value.AsNumber));
        }

        if (value.Type == JgsType.Complex)
        {
            return complex(value.AsComplex);
        }

        if (value.Type == JgsType.Array)
        {
            if (value.IsPacked)
            {
                // Every packed element is real, so only the real path applies — flat and box-free.
                var dest = JgsPacking.Allocate(value.ArrayLength);
                ApplyUnary(value.AsBuffer, dest, real, vectorOp);
                return JgsMatrix.Like(value, JgsValue.Packed(dest));
            }

            if (value.IsPackedComplex)
            {
                // real(F) of a complex matrix is the same matrix's real parts — shape and all.
                return JgsMatrix.Like(value, MapPackedComplex(value.AsPackedComplex, real, complex, plain));
            }

            JgsValue[] source = value.BoxedElements();
            var result = new JgsValue[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                result[i] = MapComplexAware(name, source[i], real, complex, line, col, vectorOp, plain);
            }

            return JgsMatrix.Like(value, JgsValue.Array(result));
        }

        throw new JgsRuntimeException(line, col, $"{name} expects a number or numeric array, but got a {value.TypeName}.");
    }

    /// <summary>
    /// An elementwise map whose real fast path can bail into complex answers: as long as every
    /// input satisfies <paramref name="staysReal"/> the packed flat path runs; the moment one does
    /// not (sqrt of a negative, log of a negative) the whole array maps through
    /// <paramref name="complexResult"/>, which is exactly MATLAB's promotion rule.
    /// </summary>
    private static JgsValue MapComplexProducing(string name, JgsValue value,
        Func<double, double> fastReal, Func<double, bool> staysReal, Func<Complex, JgsValue> complexResult,
        int line, int col, PackedMath.UnaryOp? vectorOp = null)
    {
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            double x = value.AsNumber;
            return staysReal(x) ? JgsValue.Number(fastReal(x)) : complexResult(new Complex(x, 0));
        }

        if (value.Type == JgsType.Complex)
        {
            return complexResult(value.AsComplex);
        }

        if (value.Type == JgsType.Array)
        {
            if (value.IsPacked && value.PackedKind == JgsPackedKind.Number)
            {
                var dest = JgsPacking.Allocate(value.ArrayLength);
                if (TryFlatRealMap(value.AsBuffer, dest, fastReal, staysReal, vectorOp))
                {
                    return JgsMatrix.Like(value, JgsValue.Packed(dest));
                }

                // One element left the reals, so the whole array promotes below and this buffer is
                // storage nobody will read.
                dest.Dispose();
            }

            JgsValue[] source = value.BoxedElements();
            var result = new JgsValue[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                result[i] = MapComplexProducing(name, source[i], fastReal, staysReal, complexResult, line, col, vectorOp);
            }

            return JgsMatrix.Like(value, JgsValue.Array(result));
        }

        throw new JgsRuntimeException(line, col, $"{name} expects a number or numeric array, but got a {value.TypeName}.");
    }

    /// <summary>One entry of a folder listing, before it is dressed as a struct or as a name.</summary>
    /// <remarks>
    /// <c>.</c> and <c>..</c> are entries like any other — MATLAB lists them, and a script that walks
    /// <c>dir</c> filters on <c>isdir</c> rather than on the count. Their <c>Folder</c> is still the
    /// folder they were found in, not the folder they point at.
    /// </remarks>
    private readonly record struct DirectoryEntry(
        string Name, string Folder, DateTime Written, long Bytes, bool IsDirectory);

    /// <summary>The fields <c>dir</c> answers with, in MATLAB's own order (M109).</summary>
    private static readonly string[] DirectoryFields = ["name", "folder", "date", "bytes", "isdir", "datenum"];

    /// <summary>The two entries the directory enumerator never yields but MATLAB always lists.</summary>
    private static readonly string[] DotEntries = [".", ".."];

    /// <summary>
    /// The entries <c>dir</c> and <c>ls</c> both list: a folder's contents, or the one file a plain
    /// name resolves to, sorted ordinally by name and including <c>.</c> and <c>..</c> whenever the
    /// pattern admits them. A folder that does not exist lists nothing rather than raising — that is
    /// MATLAB's answer, and it is what lets <c>isempty(dir(p))</c> stand in for "nothing there".
    /// </summary>
    private static List<DirectoryEntry> DirectoryEntries(
        JGraphScriptGlobals host, string name, string query, int line, int col)
    {
        // A ** folder is every folder below its parent and the parent itself, each listed by the rest
        // of the pattern in turn, parent first and then down the tree in name order (open item 188;
        // K7's and K8's probes list a build's files with fullfile(d, '**', '*')).
        string[] segments = query.Replace('\\', '/').Split('/');
        int deep = Array.IndexOf(segments, "**");
        if (deep >= 0)
        {
            string root = ResolveFolder(host, string.Join('/', segments[..deep]));
            string rest = string.Join('/', segments[(deep + 1)..]);
            var all = new List<DirectoryEntry>();
            void Walk(string folder)
            {
                all.AddRange(DirectoryEntries(host, name, Path.Combine(folder, rest.Length == 0 ? "*" : rest), line, col));
                IEnumerable<string> below;
                try
                {
                    below = Directory.EnumerateDirectories(folder).Order(StringComparer.Ordinal).ToList();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return;
                }

                foreach (string sub in below)
                {
                    Walk(sub);
                }
            }

            if (Directory.Exists(root))
            {
                Walk(root);
            }

            return all;
        }

        string directory;
        string pattern;
        string leaf = Path.GetFileName(query);
        if (query.Length == 0)
        {
            directory = ResolveFolder(host, string.Empty);
            pattern = "*";
        }
        else if (leaf.Contains('*', StringComparison.Ordinal) || leaf.Contains('?', StringComparison.Ordinal))
        {
            directory = ResolveFolder(host, Path.GetDirectoryName(query) ?? string.Empty);
            pattern = leaf;
        }
        else
        {
            // A plain name: a folder lists its contents; anything else is matched as a file name.
            string resolved = ResolveFolder(host, query);
            (directory, pattern) = Directory.Exists(resolved)
                ? (resolved, "*")
                : (Path.GetDirectoryName(resolved) ?? resolved, leaf);
        }

        var entries = new List<DirectoryEntry>();
        if (!Directory.Exists(directory))
        {
            return entries;
        }

        // The folder every entry reports is the one it was found in, spelled absolutely and without a
        // trailing separator — except at a root, where the separator is part of the name.
        string owner = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

        try
        {
            foreach (string self in DotEntries)
            {
                // .NET matches a real entry with the simple expression; the two that the enumerator
                // never yields have to be held against the same rule by hand, or `dir('*.m')` would
                // list them and `dir('folder')` would not.
                if (System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, self, ignoreCase: true))
                {
                    string target = self == "." ? directory : Path.Combine(directory, "..");
                    entries.Add(new DirectoryEntry(
                        self, owner, Directory.GetLastWriteTime(target), 0L, IsDirectory: true));
                }
            }

            foreach (string folder in Directory.EnumerateDirectories(directory, pattern))
            {
                entries.Add(new DirectoryEntry(
                    Path.GetFileName(folder), owner, Directory.GetLastWriteTime(folder), 0L, IsDirectory: true));
            }

            foreach (string file in Directory.EnumerateFiles(directory, pattern))
            {
                var info = new FileInfo(file);
                entries.Add(new DirectoryEntry(info.Name, owner, info.LastWriteTime, info.Length, IsDirectory: false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new JgsRuntimeException(line, col, $"{name}: cannot list '{directory}': {ex.Message}");
        }

        entries.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
        return entries;
    }

    /// <summary>
    /// The body of <c>dir</c>: MATLAB's struct array, one element per entry, carrying
    /// <c>name folder date bytes isdir datenum</c> as a column. An empty listing is a 0-by-1 struct
    /// array that still remembers the six fields, so <c>fieldnames(dir('nowhere'))</c> answers them.
    /// </summary>
    private static JgsValue ListDirectory(JGraphScriptGlobals host, string query, int line, int col)
    {
        List<DirectoryEntry> entries = DirectoryEntries(host, "dir", query, line, col);
        var elements = new Dictionary<string, JgsValue>[entries.Count];
        for (int i = 0; i < elements.Length; i++)
        {
            DirectoryEntry entry = entries[i];

            // MATLAB's date and datenum are the same instant, truncated to the whole second: the
            // string carries no fraction, so a datenum that did would disagree with it.
            DateTime whole = entry.Written.AddTicks(-(entry.Written.Ticks % TimeSpan.TicksPerSecond));
            elements[i] = new Dictionary<string, JgsValue>(StringComparer.Ordinal)
            {
                ["name"] = JgsValue.Str(entry.Name),
                ["folder"] = JgsValue.Str(entry.Folder),
                ["date"] = JgsValue.Str(whole.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture)),
                ["bytes"] = JgsValue.Number(entry.Bytes),
                ["isdir"] = JgsValue.Bool(entry.IsDirectory),
                ["datenum"] = JgsValue.Number(whole.ToOADate() + JgsTime.DatenumOffset),
            };
        }

        return JgsValue.StructArray(
            new JgsStructArray(elements, DirectoryFields), elements.Length, 1);
    }

    /// <summary>
    /// The listing <c>dir</c> and <c>ls</c> print when nobody asked for the answer: the names in
    /// ordinal order, laid out down the columns of a fixed-width grid, blank-line delimited.
    /// </summary>
    private static string FormatDirectoryListing(List<DirectoryEntry> entries)
    {
        if (entries.Count == 0)
        {
            return string.Empty;
        }

        int width = 2;
        foreach (DirectoryEntry entry in entries)
        {
            width = System.Math.Max(width, entry.Name.Length + 2);
        }

        int columns = System.Math.Max(1, DirectoryListingWidth / width);
        int rows = ((entries.Count - 1) / columns) + 1;

        var text = new System.Text.StringBuilder("\n");
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                // Column-major, which is what puts the alphabet down the page rather than across it.
                int index = (c * rows) + r;
                if (index < entries.Count)
                {
                    text.Append(entries[index].Name.PadRight(width));
                }
            }

            text.Append('\n');
        }

        return text.Append('\n').ToString();
    }

    /// <summary>
    /// The width the printed listing lays its columns out in. MATLAB asks its command window; JGraph's
    /// console has no width to ask for, so this is the classic terminal's 80.
    /// </summary>
    private const int DirectoryListingWidth = 80;

    /// <summary>
    /// The body of <c>ls</c>: the same entries <c>dir</c> lists, as the space-padded char matrix of
    /// their names. A query that names nothing answers a 0-by-0 char, and says so on the console when
    /// nobody caught the answer — which is where <c>ls</c> and <c>dir</c> differ in MATLAB as well.
    /// </summary>
    private static JgsValue ListNames(JGraphScriptGlobals host, string query, int line, int col) =>
        JgsValue.CharMatrix(
            [.. DirectoryEntries(host, "ls", query, line, col).Select(static e => e.Name)]);

    /// <summary>What <c>ls</c> says on the console about a name that matched nothing.</summary>
    private static string NotFoundNotice(JGraphScriptGlobals host, string query) =>
        $"'{(query.Length == 0 ? ResolveFolder(host, string.Empty) : query)}' not found. Check the path or file permissions.{'\n'}";

    /// <summary>Anchors a (possibly empty) relative folder to the current folder, the one <c>pwd</c>
    /// reports — where <c>cd</c> moved to, else the run's working directory. Patterns cannot go
    /// through the workspace resolver — it probes for existing files.</summary>
    /// <remarks>
    /// It anchored to the run's starting folder until open item 300 (ADR 0352), so after a
    /// <c>cd</c> every relative <c>dir</c> and <c>ls</c> — <c>dir(fullfile('rel', '**'))</c> among
    /// them — listed the folder the run began in, and usually nothing.
    /// </remarks>
    private static string ResolveFolder(JGraphScriptGlobals host, string path)
    {
        string baseDir = host.CurrentDirectory;
        return path.Length == 0 ? baseDir : Path.IsPathRooted(path) ? path : Path.Combine(baseDir, path);
    }

    /// <summary>
    /// The body of <c>exit</c>/<c>quit</c>: never returns. The request travels as an exception so it
    /// unwinds loops and function calls the way a script author expects "stop now" to.
    /// </summary>
    private static JgsValue Exit(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        // exit(code), exit('force') and exit(code, 'force'): 'force' skips a finish script, which
        // JGraph has none of, so it changes nothing here (K0, exit_quitforce: quit(5, 'force') ends 5).
        ArityRange(name, args, 0, 2, line, col);
        bool forced = args.Count > 0 && IsTextScalar(args[^1])
            && string.Equals(TextOf(args[^1]), "force", StringComparison.OrdinalIgnoreCase);
        int numbered = forced ? args.Count - 1 : args.Count;
        if (numbered > 1 || (args.Count == 2 && !forced))
        {
            throw new JgsRuntimeException(line, col, $"{name}: the second argument can only be 'force'.");
        }

        int code = numbered == 0 ? 0 : (int)Num(name, args, 0, line, col);
        throw new ScriptExitException(code);
    }

    private static void Arity(string name, IReadOnlyList<JgsValue> args, int count, int line, int col)
    {
        if (args.Count != count)
        {
            throw ArityRefusal(args.Count > count, line, col)
                ?? new JgsRuntimeException(line, col, $"{name} expects {count} argument(s), but got {args.Count}.");
        }
    }

    private static void ArityRange(string name, IReadOnlyList<JgsValue> args, int min, int max, int line, int col)
    {
        if (args.Count < min || args.Count > max)
        {
            throw ArityRefusal(args.Count > max, line, col)
                ?? new JgsRuntimeException(line, col, $"{name} expects between {min} and {max} argument(s), but got {args.Count}.");
        }
    }

    /// <summary>
    /// R2025b's MATLAB:maxrhs or MATLAB:minrhs when the calling code is MATLAB's (ADR 0214); null for
    /// JGS code, which keeps the sentence that names the builtin and the counts.
    /// </summary>
    private static JgsRuntimeException? ArityRefusal(bool tooMany, int line, int col) =>
        !JgsRunningDialect.ThreadIsMatlab ? null
        : tooMany ? new JgsRuntimeException(line, col, "MATLAB:maxrhs", "Too many input arguments.")
        : new JgsRuntimeException(line, col, "MATLAB:minrhs", "Not enough input arguments.");

    /// <summary>
    /// What <c>find</c>'s optional arguments mean, which is not the same question in the two dialects.
    /// MATLAB reads <c>find(X, k)</c> as "the first k of them", with <c>find(X, k, 'last')</c> for the
    /// other end. JGS reads the same slot as the index base, the escape hatch ADR 0028 §"find" put
    /// there so a script ported from MATLAB can ask for 1-based answers.
    /// </summary>
    /// <remarks>
    /// These readings cannot both be right, and MATLAB's has to win inside a <c>.m</c> file: a MATLAB
    /// script that wrote <c>find(mask, 1)</c> meant the first match and was silently getting every
    /// match instead, numbered from 1 — which is the same answer whenever there is exactly one, and a
    /// different one the moment there are two. The JGS reading stays put, because a JGS script that
    /// wrote it meant the base and would break.
    /// </remarks>
    private static (int Origin, int? Wanted, bool FromEnd) FindLimit(
        string name, IReadOnlyList<JgsValue> args, JgsDialect dialect, int line, int col)
    {
        if (!dialect.IsMatlab)
        {
            return (args.Count == 2 ? IndexOrigin(name, args, 1, line, col) : dialect.IndexBase, null, false);
        }

        int? wanted = null;
        if (args.Count >= 2)
        {
            wanted = Count(name, args, 1, line, col);
            if (wanted < 0)
            {
                throw new JgsRuntimeException(line, col,
                    $"{name}: the number of matches to keep must be zero or more, but was {wanted}.");
            }
        }

        bool fromEnd = false;
        if (args.Count == 3)
        {
            string direction = Str(name, args, 2, line, col);
            fromEnd = direction.Equals("last", StringComparison.OrdinalIgnoreCase)
                || (direction.Equals("first", StringComparison.OrdinalIgnoreCase)
                    ? false
                    : throw new JgsRuntimeException(line, col,
                        $"{name}: the direction must be 'first' or 'last', but got '{direction}'."));
        }

        return (dialect.IndexBase, wanted, fromEnd);
    }

    /// <summary>
    /// The first (or last) <paramref name="wanted"/> of <paramref name="found"/>, in order either way
    /// — MATLAB's <c>find(X, 2, 'last')</c> answers the last two ascending, not reversed.
    /// </summary>
    private static List<T> Limited<T>(List<T> found, int? wanted, bool fromEnd)
    {
        if (wanted is not { } keep || keep >= found.Count)
        {
            return found;
        }

        return fromEnd ? found.GetRange(found.Count - keep, keep) : found.GetRange(0, keep);
    }

    /// <summary>
    /// Reads an optional index-base argument: 0 (the JGS default) or 1 (MATLAB numbering). Only these
    /// two are accepted — an arbitrary offset would be a silent way to produce nonsense indices.
    /// </summary>
    internal static int IndexOrigin(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        double raw = Num(name, args, index, line, col);
        if (raw is not (0 or 1))
        {
            throw new JgsRuntimeException(line, col,
                $"{name}: the index base must be 0 (the default) or 1, not {raw.ToString(CultureInfo.InvariantCulture)}.");
        }

        return (int)raw;
    }

    /// <summary>
    /// Reads a scalar numeric argument, accepting a one-element numeric array as the number it holds.
    /// </summary>
    /// <remarks>
    /// MATLAB draws no distinction at all between <c>[1]</c> and <c>1</c>, and neither does the rest
    /// of this program — <c>isscalar([1])</c> is true, <c>numel([1])</c> is 1, <c>size([1])</c> is
    /// <c>[1 1]</c> — so refusing one here was this helper disagreeing with its own program. Every
    /// other refusal stands: an empty array, an array of two or more, a cell, a complex (which
    /// <c>round</c> and <c>circshift</c> both refuse in MATLAB, rather than taking the real part),
    /// and text. A one-element <em>logical</em> unwraps because a bare <c>true</c> has always been
    /// accepted here; a one-element <em>char</em> does not, because a bare <c>'a'</c> never was, and
    /// accepting the array while refusing the scalar would only move the inconsistency.
    /// </remarks>
    private static double Num(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return value.AsNumber;
        }

        if (TrySoleNumber(value, out double sole))
        {
            return sole;
        }

        // A 1-by-1 sparse matrix, what a subscript of one entry answers in MATLAB: zeros(S(2, 2), 1)
        // (open item 331, ADR 0369).
        if (TrySparseScalar(value, out double held))
        {
            return held;
        }

        throw (index == 0 ? Net.NetBuiltinConversions.NotNumeric(name, value, line, col) : null)
            ?? new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be a number, but got a {value.TypeName}.");
    }

    /// <summary>
    /// The one number a one-element numeric array holds, if that is what <paramref name="value"/> is.
    /// </summary>
    /// <remarks>
    /// The text arrays are excluded by name rather than by their element type, because a char matrix
    /// stores its code points as plain numbers: without the guard, <c>['a']</c> would be read as 97
    /// where the identical <c>'a'</c> is refused. The descent is for the older boxed shape, where a
    /// 1-by-1 matrix can be an array holding a one-element row; nothing in MATLAB makes a nest of
    /// one-element arrays mean anything but the number at the bottom of it. Two levels is as deep as
    /// any of that goes, and the bound is what stops the boxed <c>a = [1]; a(1) = a;</c> — which
    /// really does store the array inside itself — from being descended into for ever.
    /// </remarks>
    private static bool TrySoleNumber(JgsValue value, out double sole)
    {
        for (int depth = 0; depth < 4; depth++)
        {
            if (value.Type != JgsType.Array
                || value.ArrayLength != 1
                || value.IsStringArray
                || value.IsCharMatrix
                || value.IsPackedComplex)
            {
                break;
            }

            value = value.ElementAt(0);
            if (value.Type is JgsType.Number or JgsType.Bool)
            {
                sole = value.AsNumber;
                return true;
            }
        }

        sole = 0;
        return false;
    }

    /// <summary>The size of a value per dimension, as <c>size</c>, <c>height</c> and <c>width</c> read it.</summary>
    /// <remarks>
    /// N-D arrays report all of theirs, images report height-width-channels, a table reports its rows
    /// and its variable count, and everything else is a plain 2-D value.
    /// </remarks>
    internal static int[] SizeDims(JgsValue value) => value.Type switch
    {
        JgsType.Image when value.AsImage.Channels > 1 =>
            [value.AsImage.Height, value.AsImage.Width, value.AsImage.Channels],
        JgsType.Image => [value.AsImage.Height, value.AsImage.Width],

        // A string array reads its own shape and never the shape of what it holds (M63). Without
        // this, size("abc") answered 1-by-3 — the nested-array reading, which took the one string
        // inside for a row of three things — while numel and length both said 1.
        // Its own shape has every dimension it was given: a string array grown into a third one
        // is 1-by-2-by-2, not the 1-by-4 its folded columns read as (V6, #52).
        _ when value.IsStringArray => value.IsNd ? value.Dims : [value.Rows, value.Cols],
        JgsType.Array => JgsMatrix.DimsOf(value),
        // A char row with no characters in it is 0-by-0, which is what '' means in MATLAB and what
        // makes size('') answer [0 0] (M96b). MATLAB does keep a 1-by-0 char — blanks(0) is one —
        // but nothing here can tell the two apart, and '' is overwhelmingly the one scripts write.
        JgsType.String => value.AsString.Length == 0 ? [0, 0] : [1, value.AsString.Length],
        JgsType.Cell => value.IsNd ? value.Dims : [value.Rows, value.Cols], // a cell grown into a third dimension (V6)
        JgsType.Struct => value.IsNd ? value.Dims : [value.Rows, value.Cols], // a struct is 1-by-1 and a struct array is its shape (M65), N-D included (open item 127)
        JgsType.Object when value.IsObjectArray => value.IsNd ? value.Dims : [value.Rows, value.Cols], // its shape, N-D included (open items 65, 121)
        JgsType.Sparse => [value.SparseExtent.Rows, value.SparseExtent.Cols],
        JgsType.Table => [value.AsTable.RowCount, value.AsTable.ColumnCount],
        _ => [1, 1],
    };

    private static int Count(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        double raw = Num(name, args, index, line, col);
        if (raw != System.Math.Floor(raw) || double.IsNaN(raw) || double.IsInfinity(raw))
        {
            throw new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be a whole number.");
        }

        return (int)raw;
    }

    private static string Str(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type != JgsType.String)
        {
            throw new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be a string, but got a {value.TypeName}.");
        }

        return value.AsString;
    }

    private static Table Tbl(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type != JgsType.Table)
        {
            throw new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be a table, but got a {value.TypeName}.");
        }

        return value.AsTable;
    }

    private static ImageBuffer Img(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type != JgsType.Image)
        {
            throw new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be an image, but got a {value.TypeName}.");
        }

        return value.AsImage;
    }

    private static bool Truthy(IReadOnlyList<JgsValue> args, int index) => args[index].IsTruthy;

    /// <summary>
    /// Reads a MATLAB-style on/off switch. Command syntax turns <c>hold off</c> into <c>hold("off")</c>,
    /// and every non-empty string is truthy, so these switches must read the word rather than the
    /// truthiness. With no argument MATLAB toggles; JGS keeps its older "bare call turns it on".
    /// </summary>
    private static bool OnOff(
        string name, IReadOnlyList<JgsValue> args, int line, int col, JgsDialect dialect, Func<bool> current)
    {
        if (args.Count == 0)
        {
            return !dialect.MatlabFunctions || !current();
        }

        JgsValue value = args[0];
        if (value.Type == JgsType.String)
        {
            string word = value.AsString;
            if (word.Equals("on", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (word.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            throw new JgsRuntimeException(line, col, $"{name} expects 'on' or 'off', but got '{word}'.");
        }

        return value.IsTruthy;
    }

    private static double[] DoubleArray(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type is not (JgsType.Array or JgsType.Number or JgsType.Bool))
        {
            throw new JgsRuntimeException(line, col, $"{name} expects argument {index + 1} to be an array, but got a {value.TypeName}.");
        }

        return ToDoubles(name, value, line, col);
    }

    /// <summary>
    /// The flat storage behind a one-argument reduction, when the argument already is flat storage
    /// (M92). A packed array — numbers or logicals, both stored as doubles — hands its buffer over
    /// to be read where <see cref="ToDoubles(string, JgsValue, int, int)"/> would have copied the
    /// whole of it first; everything
    /// else answers false and takes the road it always took.
    /// </summary>
    /// <remarks>
    /// The reduction the caller then runs has to be the same fold the boxed path runs, not merely a
    /// fold with the same answer in exact arithmetic: <see cref="PackedMath.Sum"/> is a left fold in
    /// index order for this reason, and min and max are order-free.
    /// </remarks>
    private static bool TryPackedSpan(IReadOnlyList<JgsValue> args, out NumericBuffer buffer)
    {
        if (args.Count == 1 && args[0].Type == JgsType.Array && args[0].IsPacked)
        {
            buffer = args[0].AsBuffer;
            return true;
        }

        buffer = null!;
        return false;
    }

    private static double[] ArrayOfNumbers(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        Arity(name, args, 1, line, col);
        if (args[0].Type is not (JgsType.Array or JgsType.Number or JgsType.Bool))
        {
            throw Net.NetBuiltinConversions.NotNumeric(name, args[0], line, col)
                ?? new JgsRuntimeException(line, col, $"{name} expects an array, but got a {args[0].TypeName}.");
        }

        return ToDoubles(name, args[0], line, col);
    }

    /// <summary>
    /// Converts a JGS matrix — an array of equal-length numeric row arrays, e.g. the output of
    /// <c>meshgrid</c> or <c>zeros(r, c)</c> — to a <c>double[rows, cols]</c>. Ragged rows error.
    /// </summary>
    internal static double[,] Matrix(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type != JgsType.Array)
        {
            throw new JgsRuntimeException(line, col,
                $"{name} expects argument {index + 1} to be a matrix (an array of row arrays), but got a {value.TypeName}.");
        }

        if (!JgsMatrix.IsMatrix(value))
        {
            throw new JgsRuntimeException(line, col,
                $"{name} expects argument {index + 1} to be a matrix; build one with meshgrid, zeros(r, c), or a semicolon-rowed literal.");
        }

        // Packed storage goes straight into the rectangle: one pass over the buffer instead of a
        // jagged array built element by element and then copied again (M96b). The pass is a tiled
        // transpose rather than a strided loop, so a 2048-square image is read and written a
        // cache-sized tile at a time (08a, ADR 0155).
        if (value.IsPacked && value.PackedKind is JgsPackedKind.Number or JgsPackedKind.Bool)
        {
            int height = value.Rows;
            int width = value.Cols;
            var packed = new double[height, width];
            ReadOnlySpan<double> flat = value.AsBuffer.AsSpan(0, height * width);
            MatrixLayout.Transpose(flat, height, width, RowMajor(packed));
            GC.KeepAlive(value);
            return packed;
        }

        double[][] rows = JgsMatrix.ToRows(name, value, line, col);
        int cols = rows.Length == 0 ? 0 : rows[0].Length;
        var result = new double[rows.Length, cols];
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                result[r, c] = rows[r][c];
            }
        }

        return result;
    }

    /// <summary>A rectangular array's storage as one span; it is already contiguous and row-major.</summary>
    internal static Span<double> RowMajor(double[,] array) =>
        System.Runtime.InteropServices.MemoryMarshal.CreateSpan(
            ref System.Runtime.CompilerServices.Unsafe.As<byte, double>(
                ref System.Runtime.InteropServices.MemoryMarshal.GetArrayDataReference(array)),
            array.Length);

    /// <summary>xlim/ylim accept (min, max) or a single [min, max] array (MATLAB xlim([a, b])).</summary>
    private static (double Low, double High) LimitPair(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        if (args.Count == 1 && args[0].Type == JgsType.Array)
        {
            double[] pair = DoubleArray(name, args, 0, line, col);
            if (pair.Length != 2)
            {
                throw new JgsRuntimeException(line, col, $"{name} expects a two-element [min, max] array.");
            }

            return (pair[0], pair[1]);
        }

        Arity(name, args, 2, line, col);
        return (Num(name, args, 0, line, col), Num(name, args, 1, line, col));
    }

    /// <summary>A numeric vector argument: an array of numbers, or a scalar promoted to [x] (filter(h, 1, x)).</summary>
    private static double[] NumericVector(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type is JgsType.Number or JgsType.Bool)
        {
            return [value.AsNumber];
        }

        return DoubleArray(name, args, index, line, col);
    }

    /// <summary>Converts a JGS array to complex samples (numbers, bools, and complex values allowed).</summary>
    private static Complex[] ComplexArray(string name, IReadOnlyList<JgsValue> args, int index, int line, int col)
    {
        JgsValue value = args[index];
        if (value.Type == JgsType.Array && value.IsPacked)
        {
            ReadOnlySpan<double> span = value.AsBuffer.AsSpan();
            var complexes = new Complex[span.Length];
            for (int i = 0; i < span.Length; i++)
            {
                complexes[i] = new Complex(span[i], 0);
            }

            return complexes;
        }

        if (value.Type == JgsType.Array && value.IsPackedComplex)
        {
            JgsPackedComplex planes = value.AsPackedComplex;
            ReadOnlySpan<double> re = planes.Re.AsSpan();
            ReadOnlySpan<double> im = planes.Im.AsSpan();
            var complexes = new Complex[planes.Length];
            for (int i = 0; i < complexes.Length; i++)
            {
                complexes[i] = new Complex(re[i], im[i]);
            }

            return complexes;
        }

        JgsValue[] elements = Arr(name, args, index, line, col);
        var result = new Complex[elements.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            result[i] = elements[i].Type switch
            {
                JgsType.Number or JgsType.Bool => new Complex(elements[i].AsNumber, 0),
                JgsType.Complex => elements[i].AsComplex,
                _ => throw new JgsRuntimeException(line, col,
                    $"{name} expects numeric (or complex) samples, but element {i} was a {elements[i].TypeName}."),
            };
        }

        return result;
    }

    private static JgsValue FromComplexArray(Complex[] values)
    {
        if (JgsPacking.Enabled)
        {
            // All-real results pack as plain number arrays (the boxed form would be all Numbers,
            // via ComplexNum's zero-imaginary normalization); anything else packs planar.
            bool anyImaginary = false;
            foreach (Complex value in values)
            {
                if (value.Imaginary != 0)
                {
                    anyImaginary = true;
                    break;
                }
            }

            var re = JgsPacking.Allocate(values.Length);
            Span<double> reSpan = re.AsSpan();
            if (!anyImaginary)
            {
                for (int i = 0; i < values.Length; i++)
                {
                    reSpan[i] = values[i].Real;
                }

                return JgsValue.Packed(re);
            }

            var im = JgsPacking.Allocate(values.Length);
            Span<double> imSpan = im.AsSpan();
            for (int i = 0; i < values.Length; i++)
            {
                reSpan[i] = values[i].Real;
                imSpan[i] = values[i].Imaginary;
            }

            return JgsValue.PackedComplexArray(new JgsPackedComplex(re, im));
        }

        var result = new JgsValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = JgsValue.ComplexNum(values[i]);
        }

        return JgsValue.Array(result);
    }

    private static Complex[] PadOrTruncate(Complex[] input, int length, string name, int line, int col)
    {
        if (length < 1)
        {
            throw new JgsRuntimeException(line, col, $"{name} needs a positive transform length.");
        }

        if (length == input.Length)
        {
            return input;
        }

        var resized = new Complex[length];
        System.Array.Copy(input, resized, System.Math.Min(input.Length, length));
        return resized;
    }

    /// <summary>fftshift (forward: rotate by n−⌈n/2⌉) and ifftshift (its inverse), as new arrays.</summary>
    private static JgsValue[] Rotate(JgsValue[] source, bool forward)
    {
        int n = source.Length;
        if (n == 0)
        {
            return source;
        }

        int shift = forward ? n - ((n + 1) / 2) : (n + 1) / 2;
        var result = new JgsValue[n];
        for (int i = 0; i < n; i++)
        {
            result[i] = source[(i + n - shift) % n];
        }

        return result;
    }

    /// <summary>
    /// Which format a <c>datestr</c> call asked for: the one it spelled out, the one a number stands
    /// for, or — with nothing asked — the date alone when every moment is midnight and the date and
    /// time otherwise, which is R2025b's rule for the bare call.
    /// </summary>
    private static string DatestrShape(
        string name, IReadOnlyList<JgsValue> args, DateTime[] moments, int line, int col, double[]? serials = null)
    {
        if (args.Count < 2)
        {
            // Times of day alone, every serial in [0, 1) and not all whole, are datestr.m's format 16
            // (open item 342, ADR 0375: datestr(0.5) is 12:00 PM).
            if (serials is { Length: > 0 } && System.Array.TrueForAll(serials, static s => System.Math.Floor(s) == 0)
                && !System.Array.TrueForAll(serials, static s => s == System.Math.Floor(s)))
            {
                return JgsTime.DatestrPattern(16)!;
            }

            foreach (DateTime moment in moments)
            {
                if (moment.TimeOfDay != TimeSpan.Zero)
                {
                    return JgsTime.DatestrPattern(0)!;
                }
            }

            return JgsTime.DatestrPattern(1)!;
        }

        if (args[1].Type == JgsType.String)
        {
            return args[1].AsString;
        }

        double id = Num(name, args, 1, line, col);
        if (id != System.Math.Truncate(id) || JgsTime.DatestrPattern((int)id) is not { } numbered)
        {
            throw new JgsRuntimeException(line, col,
                $"{name}: {FormatNumber(id)} is not one of datestr's numbered formats.");
        }

        return numbered;
    }

    /// <summary>Numeric unpack of a whole array value: packed buffers bulk-copy, boxed arrays convert per element.</summary>
    internal static double[] ToDoubles(string name, JgsValue array, int line, int col)
    {
        if (array.IsPacked)
        {
            return array.AsBuffer.AsSpan().ToArray(); // both kinds are numeric doubles (bools are 0/1)
        }

        if (array.IsPackedComplex)
        {
            // Zero-imaginary elements read as plain numbers, so an all-real spectrum unpacks fine;
            // a truly complex element gets the boxed paths' exact guidance.
            JgsPackedComplex planes = array.AsPackedComplex;
            ReadOnlySpan<double> im = planes.Im.AsSpan();
            for (int i = 0; i < im.Length; i++)
            {
                if (im[i] != 0)
                {
                    throw new JgsRuntimeException(line, col,
                        $"{name} expects an array of numbers, but element {i} was a complex number — take abs(), real(), or imag() first.");
                }
            }

            return planes.Re.AsSpan().ToArray();
        }

        if (array.Type is JgsType.Number or JgsType.Bool)
        {
            return [array.AsNumber]; // a scalar is a 1-by-1 array — see ScalarAsArray
        }

        // A real sparse matrix reads as the values it stands for, in column-major order (open item
        // 331, ADR 0369): cell(1, S(1, 1)) and the other readers of a list of numbers.
        if (array.Type == JgsType.Sparse && !array.IsComplexSparse)
        {
            return array.AsSparse.ToColumnMajor();
        }

        if (array.Type != JgsType.Array)
        {
            // Without this a value reaches AsArray, which is null for anything else, and the caller
            // sees a NullReferenceException instead of being told what it actually passed.
            throw new JgsRuntimeException(line, col,
                $"{name} expects an array of numbers, but got a {array.TypeName}.");
        }

        return ToDoubles(name, array.AsArray, line, col);
    }

    private static double[] ToDoubles(string name, JgsValue[] elements, int line, int col)
    {
        // Bools read as 0/1, so a mask is a numeric array: sum(mask) counts its matches.
        var result = new double[elements.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            if (elements[i].Type == JgsType.Complex)
            {
                throw new JgsRuntimeException(line, col,
                    $"{name} expects an array of numbers, but element {i} was a complex number — take abs(), real(), or imag() first.");
            }

            if (elements[i].Type is not (JgsType.Number or JgsType.Bool))
            {
                throw new JgsRuntimeException(line, col, $"{name} expects an array of numbers, but element {i} was a {elements[i].TypeName}.");
            }

            result[i] = elements[i].AsNumber;
        }

        return result;
    }

    /// <summary>Points every ruler of an axes at one limit-fitting policy and refits at once.</summary>
    private static void SetLimitMethod(Core.Model.AxesModel axes, Core.Model.LimitMethod method)
    {
        foreach (Core.Model.AxisModel ruler in axes.XAxes)
        {
            ruler.LimitMethod = method;
        }

        foreach (Core.Model.AxisModel ruler in axes.YAxes)
        {
            ruler.LimitMethod = method;
        }

        axes.ZAxis.LimitMethod = method;
        axes.RAxis.LimitMethod = method;
        axes.RecomputeDataBounds();
    }

    /// <summary>
    /// What sprintf and fprintf work from, which keep string arguments (open item 306, ADR 0352): the
    /// format at <paramref name="formatAt"/> as its char row, and, on MATLAB's road, every value as it
    /// was given, so the formatter can refuse a string a numeric conversion meets as R2025b does.
    /// JGS's road demotes every string scalar, as the builtins always had them.
    /// </summary>
    private static IReadOnlyList<JgsValue> PrintfArguments(IReadOnlyList<JgsValue> args, int formatAt, bool matlab)
    {
        JgsValue[]? demoted = null;
        for (int i = 0; i < args.Count; i++)
        {
            if ((i == formatAt || !matlab) && IsStringScalar(args[i]))
            {
                demoted ??= [.. args];
                demoted[i] = args[i].ElementAt(0);
            }
        }

        return demoted ?? args;
    }

    /// <summary>
    /// R2025b's sprintf and fprintf refuse a cell or a struct among the values, before writing
    /// anything and whether or not a conversion would reach it (measured, open item 184):
    /// <c>sprintf('abc', {1})</c> is MATLAB:printf:invalidInputType.
    /// </summary>
    private static void RefusePrintfContainers(IReadOnlyList<JgsValue> args, int start, int line, int col)
    {
        for (int i = start; i < args.Count; i++)
        {
            JgsValue arg = args[i];
            string? kind = arg.Type == JgsType.Cell ? "cell"
                : arg.Type == JgsType.Struct && !arg.IsTime && !arg.IsCategorical && arg.ClassName is null or "struct" ? "struct"
                : null;
            if (kind is not null)
            {
                throw new JgsRuntimeException(line, col, "MATLAB:printf:invalidInputType",
                    $"Function is not defined for '{kind}' inputs.");
            }
        }
    }
}
