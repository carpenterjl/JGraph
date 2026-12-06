using System.Numerics;

using JGraph.Imaging;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// The elementary layer MATLAB scripts assume is always there: the numeric constants and limits
/// (<c>eps</c>, <c>realmax</c>, <c>intmax</c>, …), the type predicates (<c>isreal</c>, <c>isscalar</c>,
/// <c>class</c>, …), and the trigonometry beyond the six functions JGS started with — degree forms,
/// hyperbolics, and the reciprocal family. None of it needs machinery the value model does not
/// already have, which is why it arrives in one file.
/// </summary>
internal static partial class JgsBuiltins
{
    /// <summary>MATLAB's <c>eps</c>: the distance from 1.0 to the next double, 2⁻⁵².</summary>
    private const double DoubleEps = 2.220446049250313e-16;

    /// <summary>The single-precision <c>eps</c>, 2⁻²³ — what <c>eps('single')</c> reports.</summary>
    private const float SingleEps = 1.1920929e-07f;

    /// <summary>Registers the constants, limits, predicates, and trigonometry (M37).</summary>
    private static void RegisterElementaryBuiltins(JgsEnvironment env, JgsRunningDialect dialect)
    {
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        // MATLAB implements eps/realmax/intmax/… as zero-argument functions, so a bare mention is the
        // value (x = eps) while a call takes an argument (eps(x), intmax('int8')). AutoCallsBare gives
        // the first behaviour without giving up the second.
        void Constant(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body) { AutoCallsBare = true }));

        RegisterLimits(env, Constant, dialect);
        RegisterTypePredicates(env, Define, dialect);
        RegisterTrigonometry(Define);
    }

    // --- Constants and limits -------------------------------------------------------------------

    private static void RegisterLimits(
        JgsEnvironment env, Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Constant,
        JgsRunningDialect dialect)
    {
        // MATLAB spells these with capitals; JGS has always had the lowercase pair. Both stay: they
        // are the same value, and a MATLAB script writing Inf must not have to know about JGS.
        env.Builtins.RegisterConstant("Inf", JgsValue.Number(double.PositiveInfinity));
        env.Builtins.RegisterConstant("NaN", JgsValue.Number(double.NaN));

        // In MATLAB the two are constructors as well as constants, taking exactly the size arguments
        // zeros and ones take — Inf(n) is n-by-n, Inf(m, n) and Inf([m n]) are the same rectangle,
        // any number of dimensions is allowed, and a trailing class name or 'like' prototype names
        // the class to build it in. That is NdConstructorValue's whole job already, so both names
        // borrow it rather than growing a second shape reader beside it; only the fill differs, and
        // only the class tail is narrower, because an integer class holds neither value. Made bare
        // by AutoCallsBare, so a mention with no parentheses is still the plain scalar it always was.
        // JGS keeps its value bindings: nobody writes Inf(2, 2) there. A JGS session keeps them even
        // for the .m code it runs (V11, ADR 0172): a value binding cannot dispatch on the caller, and
        // replacing it with a function would change what JGS's own `inf` is.
        if (dialect.Session.IsMatlab)
        {
            Spreadable("Inf", double.PositiveInfinity);
            Spreadable("inf", double.PositiveInfinity);
            Spreadable("NaN", double.NaN);
            Spreadable("nan", double.NaN);
        }

        void Spreadable(string name, double fill) => Constant(name, (args, line, col) =>
        {
            JgsValue built = NdConstructorValue(name, args, line, col, () => fill);
            if (built.NumericClass.IsInteger())
            {
                throw new JgsRuntimeException(line, col,
                    $"{name}: a class argument must be 'double' or 'single' — no integer class holds a {name}.");
            }

            return built;
        });

        // The imaginary unit under both of its names. A script that uses i as a loop variable simply
        // shadows it, exactly as in MATLAB.
        env.Builtins.RegisterConstant("i", JgsValue.ComplexNum(Complex.ImaginaryOne));
        env.Builtins.RegisterConstant("j", JgsValue.ComplexNum(Complex.ImaginaryOne));
        env.Builtins.RegisterConstant("newline", JgsValue.Str("\n"));

        Constant("eps", (args, line, col) =>
        {
            // R2025b (open item 350, ADR 0385, measured): eps('single') is a single, eps('like', p) the eps of p's
            // class, and two inputs whose first is not "like" are MATLAB:eps:mustBeLike.
            if (dialect.IsMatlab && args.Count == 2)
            {
                if (!IsTextScalar(args[0]) || !TextOf(args[0]).Equals("like", StringComparison.OrdinalIgnoreCase))
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:eps:mustBeLike", "With two input arguments, the first argument must be \"like\".");
                }

                args = [JgsValue.Str(args[1].NumericClass == JgsNumericClass.Single ? "single" : "double")];
            }

            if (dialect.IsMatlab && args.Count == 1 && IsTextScalar(args[0]) && TextOf(args[0]) == "single")
            {
                return ToNumericClass("eps", JgsNumericClass.Single, JgsValue.Number(SingleEps), line, col);
            }

            ArityRange("eps", args, 0, 1, line, col);
            if (args.Count == 0)
            {
                return JgsValue.Number(DoubleEps);
            }

            if (args[0].Type == JgsType.String)
            {
                return JgsValue.Number(PrecisionOf("eps", args[0].AsString, line, col) ? DoubleEps : SingleEps);
            }

            // eps(x) is the spacing at x: the gap to the next representable double. BitIncrement
            // handles 0 (the smallest denormal) and the infinities (NaN) the way MATLAB does.
            // A single asks for the spacing of a single, answered as one: eps(single(1)) is 2^-23.
            if (args[0].NumericClass == JgsNumericClass.Single)
            {
                JgsValue spacing = MapNumeric("eps", args[0], static x =>
                {
                    float magnitude = MathF.Abs((float)x);
                    return MathF.BitIncrement(magnitude) - magnitude;
                }, line, col);
                return ToNumericClass("eps", JgsNumericClass.Single, spacing, line, col);
            }

            return MapNumeric("eps", args[0], static x =>
            {
                double magnitude = Math.Abs(x);
                return Math.BitIncrement(magnitude) - magnitude;
            }, line, col);
        });

        // A single's limit is a single in R2025b (open item 350, measured: realmax('single') is single).
        JgsValue Limit(bool single, double value, string name, int line, int col) =>
            single && dialect.IsMatlab ? ToNumericClass(name, JgsNumericClass.Single, JgsValue.Number(value), line, col) : JgsValue.Number(value);

        Constant("realmax", (args, line, col) =>
        {
            bool single = SinglePrecisionAsked("realmax", args, line, col);
            return Limit(single, single ? float.MaxValue : double.MaxValue, "realmax", line, col);
        });

        Constant("realmin", (args, line, col) =>
        {
            bool single = SinglePrecisionAsked("realmin", args, line, col);
            return Limit(single, single
                ? BitConverter.Int32BitsToSingle(0x00800000) // 2⁻¹²⁶, the smallest normalized float
                : BitConverter.Int64BitsToDouble(0x0010000000000000L), "realmin", line, col); // 2⁻¹⁰²², the double equivalent
        });

        Constant("flintmax", (args, line, col) =>
        {
            bool single = SinglePrecisionAsked("flintmax", args, line, col);
            return Limit(single, single ? 16777216.0 : 9007199254740992.0, "flintmax", line, col);
        });

        // MATLAB answers in the class it names (int32 with none), so arithmetic on the limit
        // saturates (open item 199, ADR 0355). JGS code keeps the plain double it always had; the
        // running dialect is read at the call (V11, ADR 0172).
        Constant("intmax", (args, line, col) => dialect.IsMatlab
            ? ClassedIntegerLimit("intmax", args, true, line, col)
            : JgsValue.Number(IntegerLimit("intmax", args, true, line, col)));
        Constant("intmin", (args, line, col) => dialect.IsMatlab
            ? ClassedIntegerLimit("intmin", args, false, line, col)
            : JgsValue.Number(IntegerLimit("intmin", args, false, line, col)));
    }

    /// <summary>
    /// <c>intmax</c> and <c>intmin</c> as R2025b answers them: <c>intmax</c>, <c>intmax(name)</c> and
    /// <c>intmax('like', p)</c>, each an integer of the class named, in R2025b's words when the name
    /// or the prototype is not an integer class.
    /// </summary>
    /// <remarks>
    /// Storage is a double with a class tag (ADR 0069), so <c>intmax('int64')</c> is the double
    /// 2^63 tagged int64 and <c>intmax('uint64')</c> the double 2^64 tagged uint64: the class's
    /// saturation point, which is exactly what <c>int64(2^63)</c> already held here, so the two
    /// compare equal as they do in R2025b. Neither can be held exactly; formatting them is the
    /// int64-past-2^53 divergence ADRs 0069 and 0156 record (ADR 0355).
    /// </remarks>
    private static JgsValue ClassedIntegerLimit(string name, IReadOnlyList<JgsValue> args, bool maximum, int line, int col)
    {
        ArityRange(name, args, 0, 2, line, col);
        string upper = name.ToUpperInvariant();
        JgsNumericClass numericClass = JgsNumericClass.Int32;
        if (args.Count == 1)
        {
            JgsNumericClass? named = IsTextScalar(args[0]) ? JgsNumericClasses.Parse(TextOf(args[0])) : null;
            if (named is not { } found || !found.IsInteger())
            {
                throw new JgsRuntimeException(line, col, $"MATLAB:{name}:invalidClassName",
                    $"Class name must be a class that supports {upper}, such as \"int64\" or \"uint64\".");
            }

            numericClass = found;
        }
        else if (args.Count == 2)
        {
            if (!IsTextScalar(args[0]) || !TextOf(args[0]).Equals("like", StringComparison.OrdinalIgnoreCase))
            {
                throw new JgsRuntimeException(line, col, $"MATLAB:{name}:mustBeLike",
                    "With two input arguments, the first argument must be \"like\".");
            }

            JgsValue prototype = args[1];
            if (prototype.Type is not (JgsType.Number or JgsType.Complex or JgsType.Array)
                || !prototype.NumericClass.IsInteger())
            {
                throw new JgsRuntimeException(line, col, $"MATLAB:{name}:invalidPrototype",
                    $"Argument following \"like\" must be a variable with a data type that supports {upper}, such as an int64 or uint64 variable.");
            }

            numericClass = prototype.NumericClass;
        }

        (double min, double max) = JgsNumericClasses.Range(numericClass);
        return JgsNumericClasses.Stamp(JgsValue.Number(maximum ? max : min), numericClass);
    }

    /// <summary>Whether a precision word names doubles; anything but 'double'/'single' is an error.</summary>
    private static bool PrecisionOf(string name, string word, int line, int col) => word switch
    {
        "double" => true,
        "single" => false,
        _ => throw new JgsRuntimeException(line, col, $"{name}: '{word}' is not a precision; use 'double' or 'single'."),
    };

    /// <summary>Reads the optional precision argument shared by realmax/realmin/flintmax.</summary>
    private static bool SinglePrecisionAsked(string name, IReadOnlyList<JgsValue> args, int line, int col)
    {
        ArityRange(name, args, 0, 1, line, col);

        // realmax(1) and realmax('int8') name no class it supports (R2025b, open item 350, measured).
        if (args.Count == 1 && JgsRunningDialect.ThreadIsMatlab
            && !(IsTextScalar(args[0]) && TextOf(args[0]) is "double" or "single"))
        {
            throw new JgsRuntimeException(line, col, $"MATLAB:{name}:invalidClassName",
                $"Class name must be a class that supports {name.ToUpperInvariant()}, such as \"double\" or \"single\".");
        }
        return args.Count == 1 && !PrecisionOf(name, Str(name, args, 0, line, col), line, col);
    }

    /// <summary>
    /// The largest or smallest value of a MATLAB integer class. JGraph has no integer types, so the
    /// limit comes back as a double — exact for every class except int64/uint64, whose extremes are
    /// beyond a double's 53-bit integer range.
    /// </summary>
    private static double IntegerLimit(string name, IReadOnlyList<JgsValue> args, bool maximum, int line, int col)
    {
        ArityRange(name, args, 0, 1, line, col);
        string type = args.Count == 1 ? Str(name, args, 0, line, col) : "int32";
        return type switch
        {
            "int8" => maximum ? sbyte.MaxValue : sbyte.MinValue,
            "int16" => maximum ? short.MaxValue : short.MinValue,
            "int32" => maximum ? int.MaxValue : int.MinValue,
            "int64" => maximum ? long.MaxValue : long.MinValue,
            "uint8" => maximum ? byte.MaxValue : 0,
            "uint16" => maximum ? ushort.MaxValue : 0,
            "uint32" => maximum ? uint.MaxValue : 0,
            "uint64" => maximum ? ulong.MaxValue : 0,
            _ => throw new JgsRuntimeException(line, col, $"{name}: '{type}' is not an integer class."),
        };
    }

    // --- Type predicates ------------------------------------------------------------------------

    private static void RegisterTypePredicates(
        JgsEnvironment env,
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define,
        JgsRunningDialect dialect)
    {
        void Predicate(string name, Func<JgsValue, bool> test) =>
            Define(name, (args, line, col) => { Arity(name, args, 1, line, col); return JgsValue.Bool(test(args[0])); });

        // isletter/isspace classify text, so a string argument is the usual one: each character
        // becomes one element of the mask. Numbers are read as character codes, as MATLAB does.
        void CharacterClass(string name, Func<char, bool> test) =>
            Define(name, (args, line, col) =>
            {
                Arity(name, args, 1, line, col);
                if (args[0].Type != JgsType.String)
                {
                    return MapToBool(name, args[0], x => test((char)(int)x), line, col);
                }

                string text = args[0].AsString;
                var mask = new JgsValue[text.Length];
                for (int k = 0; k < text.Length; k++)
                {
                    mask[k] = JgsValue.Bool(test(text[k]));
                }

                return JgsValue.Array(mask);
            });

        // The finiteness questions accept complex input — a complex value is infinite or NaN when
        // either part is (MATLAB's reading), which is what (Inf+1i*Inf)*(0+1i) needs to answer.
        void ElementwiseC(string name, Func<double, bool> test, Func<System.Numerics.Complex, bool> complexTest,
            JGraph.Numerics.PackedMath.MaskTest kernel) =>
            Define(name, (args, line, col) =>
            {
                Arity(name, args, 1, line, col);
                return MapToBool(name, args[0], test, line, col, complexTest, kernel);
            });

        ElementwiseC("isfinite", double.IsFinite,
            static c => double.IsFinite(c.Real) && double.IsFinite(c.Imaginary), JGraph.Numerics.PackedMath.MaskTest.IsFinite);
        ElementwiseC("isinf", double.IsInfinity,
            static c => double.IsInfinity(c.Real) || double.IsInfinity(c.Imaginary), JGraph.Numerics.PackedMath.MaskTest.IsInf);
        CharacterClass("isletter", char.IsLetter);
        CharacterClass("isspace", char.IsWhiteSpace);

        // Storage is always doubles, but a value remembers the class it was asked for (M47), so these
        // read the tag: isinteger is true exactly for a value that went through one of the eight
        // integer constructors, and isfloat is true for everything else numeric but a logical, which
        // is no more floating point than an integer is (R2025b: isfloat(true) is false; item 321).
        Predicate("isfloat", static v => IsNumericValue(v) && !IsLogicalValue(v) && !v.NumericClass.IsInteger());
        Predicate("isinteger", static v => v.NumericClass.IsInteger());
        // In the MATLAB dialect anything but a number, a char or a logical is not real, as R2025b
        // answers for a cell, struct, string, function handle, table, datetime or categorical (stage K8).
        // It keeps a string argument a string, which a predicate would see as char.
        env.Builtins.Register("isreal", JgsValue.Function(new BuiltinFunction("isreal", (args, line, col) =>
        {
            Arity("isreal", args, 1, line, col);
            JgsValue v = args[0];
            return JgsValue.Bool(!HasComplexPart(v)
                && (!dialect.IsMatlab || ClassOf(v, JgsDialect.Matlab) is "char" or "logical" or "double" or "single"
                    or "int8" or "uint8" or "int16" or "uint16" or "int32" or "uint32" or "int64" or "uint64"));
        })
        {
            KeepsStringArguments = true,
        }));
        // A struct is asked by extent like a cell, because since M65 it has one: a struct array is a
        // struct value that is not a 1-by-1, and answering isscalar for it would be the old lie in a
        // new place.
        // An object array and a table are asked by their size too (stage K9: k9describe of a 1-by-2
        // k9point array, and of a 2-by-2 table, which R2025b's isscalar calls no scalar).
        // A containers.Map is a Count-by-1 column to these four (open item 200, ADR 0351, measured).
        Predicate("isscalar", static v =>
            IsMatlabMapShape(v, out int mapCount) ? mapCount == 1
            : v.Type == JgsType.Array ? !v.IsNd && Extent(v) == 1
            : v.IsObjectArray || v.Type == JgsType.Table ? SizeDims(v).Aggregate(1, static (a, b) => a * b) == 1
            : v.Type is not (JgsType.Cell or JgsType.Struct) || Extent(v) == 1);
        Predicate("isvector", IsVectorShape);
        Predicate("ismatrix", static v => v.Type switch
        {
            JgsType.Array => !v.IsNd,
            JgsType.Image => v.AsImage.Channels == 1,
            _ => true,
        });

        // Arrays carry a shape now (ADR 0043), so these read it: a literal is 1-by-n and answers
        // isrow, and a transposed vector or a column of a matrix genuinely answers iscolumn.
        Predicate("isrow", static v => IsMatlabMapShape(v, out int mapCount) ? mapCount == 1 : IsRowShape(v));
        Predicate("iscolumn", static v => IsMatlabMapShape(v, out _) || IsColumnShape(v));

        Predicate("isstr", static v => v.Type == JgsType.String); // the pre-R2016 spelling of ischar
        Predicate("isstring", static v => v.IsStringArray);       // M63: true only for double-quoted text
        Predicate("iscellstr", static v =>
            v.Type == JgsType.Cell && Array.TrueForAll(v.AsCell, static e => e.Type == JgsType.String));

        // issorted(A) and issorted(A, dim). The answer is one logical whatever the shape — MATLAB
        // asks "is this array in order along that dimension", not "which of its slices are" — so this
        // cannot go through the column-wise reduction wrapper, which would hand back one answer per
        // slice. The dimension arrives as a whole number and defaults to the first non-singleton one,
        // which for a matrix is down the columns.
        Define("issorted", (args, line, col) =>
        {
            ArityRange("issorted", args, 1, 2, line, col);
            if (args[0].Type != JgsType.Array)
            {
                return JgsValue.Bool(true); // a single value is trivially in order
            }

            static bool Ordered(double[] values)
            {
                for (int k = 1; k < values.Length; k++)
                {
                    if (values[k] < values[k - 1])
                    {
                        return false;
                    }
                }

                return true;
            }

            if (args.Count == 1)
            {
                int[] shape = JgsMatrix.DimsOf(args[0]);
                if (shape.Length <= 1 || JgsMatrix.RowCount(args[0]) == 1 || JgsMatrix.ColCount(args[0]) == 1)
                {
                    return JgsValue.Bool(Ordered(ToDoubles("issorted", args[0], line, col)));
                }
            }

            int[] dims = JgsMatrix.DimsOf(args[0]);
            int dim = args.Count == 2
                ? Count("issorted", args, 1, line, col)
                : JgsMatrix.DefaultDim(dims);
            if (dim < 1)
            {
                throw new JgsRuntimeException(line, col,
                    $"issorted: the dimension must be a positive whole number, but was {dim}.");
            }

            double[] flat = FlattenColumnMajor("issorted", args[0], line, col);
            (double[][] slices, _) = JgsMatrix.SlicesAlong(flat, dims, dim);
            return JgsValue.Bool(Array.TrueForAll(slices, Ordered));
        });

        // isequal treats NaN as unequal to itself; these two are the variants that do not. The second
        // name is what isequaln was called before R2012a, and old scripts still use it.
        JgsValue NanEqual(string name, IReadOnlyList<JgsValue> args, int line, int col)
        {
            ArityRange(name, args, 2, int.MaxValue, line, col);
            return JgsValue.Bool(args.Skip(1).All(v => JgsStdlib.DeepEquals(args[0], v, nanEqual: true)));
        }

        Define("isequaln", (args, line, col) => NanEqual("isequaln", args, line, col));
        Define("isequalwithequalnans", (args, line, col) => NanEqual("isequalwithequalnans", args, line, col));

        Define("class", (args, line, col) =>
        {
            Arity("class", args, 1, line, col);
            return JgsValue.Str(ClassOf(args[0], dialect));
        });

        Define("isa", (args, line, col) =>
        {
            Arity("isa", args, 2, line, col);
            string wanted = Str("isa", args, 1, line, col);

            // A .NET value is its type, each base and interface, and a handle when it is a reference
            // type (ADR 0174); a NET.NetException is an MException (measured).
            if (args[0].Type == JgsType.External)
            {
                return JgsValue.Bool(args[0].AsExternal.IsA(wanted));
            }

            if (args[0].ClassName == Net.NetInvoke.NetExceptionClass
                && wanted is "MException" or "matlab.exception.ExternalException")
            {
                return JgsValue.True;
            }

            // A number that names a live graphics object is also R2025b's class of that object and
            // each class it derives from (U7, decision Q2): isa(fig, 'matlab.ui.Figure').
            if (JgsGraphicsClasses.TryIsA(args[0], wanted, out bool graphics))
            {
                return JgsValue.Bool(graphics);
            }

            string actual = ClassOf(args[0], dialect);
            JgsNumericClass? numericClass = JgsNumericClasses.Parse(actual);
            return JgsValue.Bool(wanted switch
            {
                // MATLAB accepts three category words alongside the class names themselves.
                "numeric" => numericClass is not null,
                "float" => numericClass is JgsNumericClass.Double or JgsNumericClass.Single,
                "integer" => numericClass?.IsInteger() == true,
                // Every handle is a 'handle' (V6): a classdef … < handle instance, and the builtin
                // handle classes — a timer, a containers.Map, a VideoWriter.
                "handle" => IsHandleClass(args[0]) || JgsUiEventData.IsBuiltinEventData(args[0])
                    || (args[0].Type == JgsType.Object && args[0].ObjectClass.IsHandle),
                // A class written < event.EventData is one (V6, #106), as the default event is.
                EventDataClassName => string.Equals(actual, wanted, StringComparison.Ordinal)
                    || JgsUiEventData.IsBuiltinEventData(args[0])
                    || (args[0].Type == JgsType.Object && args[0].ObjectClass.IsEventData),
                // A dynamic metaproperty is a metaproperty (open item 304, ADR 0396, probe p304).
                MetaPropertyClassName or "meta.property" when actual == DynamicMetaPropertyClassName => true,
                // An instance is one of each of its superclasses too (U6).
                // isa(o, 'C') under import pkg.C or pkg.*: the short name an import gives the class (P3, measured).
                _ => string.Equals(actual, wanted, StringComparison.Ordinal)
                    || (args[0].Type == JgsType.Object && (args[0].ObjectClass.IsA(wanted)
                        || (args[0].ObjectClass.Interpreter.ImportedClass(wanted, args[0].ObjectClass.Interpreter.CurrentFrame) is { } imported
                            && args[0].ObjectClass.IsA(imported.Name)))),
            });
        });

        Define("logical", (args, line, col) =>
        {
            Arity("logical", args, 1, line, col);
            if (args[0].Type == JgsType.External)
            {
                return Net.NetBuiltinConversions.Logical(args[0], line, col);
            }

            if (args[0].Type == JgsType.Array && args[0].ArrayLength == 0 && !args[0].IsStringArray)
            {
                return EmptyLogical(args[0].Rows, args[0].Cols); // an empty's kind is all that can say logical (V6)
            }

            return MapToBool("logical", args[0], static x => x != 0, line, col, kernel: JGraph.Numerics.PackedMath.MaskTest.NonZero);
        });

        // double(x) is how a script says "treat this as a number": it turns a logical mask or a
        // character code into arithmetic. single rounds to float precision but is still stored as a
        // double, since that is the only numeric storage JGraph has.
        Define("double", (args, line, col) =>
        {
            Arity("double", args, 1, line, col);
            return ToNumericClass("double", JgsNumericClass.Double, args[0], line, col);
        });

        Define("single", (args, line, col) =>
        {
            Arity("single", args, 1, line, col);
            return ToNumericClass("single", JgsNumericClass.Single, args[0], line, col);
        });

        Define("cast", (args, line, col) =>
        {
            ArityRange("cast", args, 2, 3, line, col);

            // cast(A, 'like', p) names a class by showing one rather than spelling it, which is how
            // a script stays in whatever class the data it is about to join already uses.
            if (args.Count == 3)
            {
                string like = Str("cast", args, 1, line, col);
                if (!string.Equals(like, "like", StringComparison.OrdinalIgnoreCase))
                {
                    throw new JgsRuntimeException(line, col,
                        $"cast: a third argument follows 'like', not '{like}'.");
                }

                JgsValue prototype = args[2];
                if (IsLogicalValue(prototype))
                {
                    return MapToBool("cast", args[0], static x => x != 0, line, col);
                }

                return prototype.Type == JgsType.String
                    ? JgsValue.Str(args[0].Type == JgsType.String ? args[0].AsString : args[0].Display())
                    : ToNumericClass("cast", prototype.NumericClass, args[0], line, col);
            }

            string target = Str("cast", args, 1, line, col);
            if (JgsNumericClasses.Parse(target) is JgsNumericClass numericClass)
            {
                return ToNumericClass("cast", numericClass, args[0], line, col);
            }

            return target switch
            {
                "logical" => MapToBool("cast", args[0], static x => x != 0, line, col, kernel: JGraph.Numerics.PackedMath.MaskTest.NonZero),
                "char" => JgsValue.Str(args[0].Type == JgsType.String ? args[0].AsString : args[0].Display()),
                _ => throw new JgsRuntimeException(line, col, $"cast: JGraph has no '{target}' class."),
            };
        });

        // The integer class constructors (M42): MATLAB conversion semantics — round half away from
        // zero, saturate at the class limits, NaN becomes 0 — on JGraph's double storage. M47 added
        // the tag that records which class was asked for, so class() now answers it and arithmetic
        // keeps the result inside the same class.
        foreach (string name in IntegerClassNames)
        {
            string self = name;
            JgsNumericClass numericClass = JgsNumericClasses.Parse(name)!.Value;
            Define(name, (args, line, col) =>
            {
                Arity(self, args, 1, line, col);
                return ToNumericClass(self, numericClass, args[0], line, col);
            });
        }
    }

    /// <summary>Converts one value into a numeric class and tags the result with it.</summary>
    /// <remarks>
    /// The tag rides on the wrapper <see cref="MapNumeric"/> has just built, which is always a fresh
    /// one — that is what keeps the single-wrapper invariant intact while the class changes.
    /// </remarks>
    private static JgsValue ToNumericClass(
        string name, JgsNumericClass numericClass, JgsValue value, int line, int col)
    {
        if (value.Type == JgsType.External)
        {
            return Net.NetBuiltinConversions.Numeric(name, numericClass, value, line, col);
        }

        // A char array converts through its codes, which is what makes double('A') 65. A string
        // is read as the number it spells — double("5") is 5 and double("abc") is NaN — which is
        // MATLAB's rule and the reason these constructors are string-aware: demoted to a char row
        // first, "5" was the code 53.
        JgsValue source = value.Type == JgsType.String ? CharactersAsCodes(value.AsString)
            : value.IsStringArray ? NumbersSpelledBy(value)
            : value;

        // double(z) and single(z) answer the complex number they were handed. A class conversion in
        // MATLAB is about which class holds the sample, not about projecting it onto the reals, and
        // the two floating classes are the only ones a complex sample lives in here — single rounds
        // both parts to float precision, double is the identity. Before this the whole family threw
        // "expects a number or numeric array, but got a complex", which cost every parity harness a
        // double() it could not write.
        if (!numericClass.IsInteger() && HoldsComplexSample(source))
        {
            JgsValue converted = MapComplexProducing(name, source,
                x => JgsNumericClasses.Convert(x, numericClass), Always,
                z => JgsValue.ComplexNum(Componentwise(z, x => JgsNumericClasses.Convert(x, numericClass))),
                line, col);
            converted.SetNumericClass(numericClass);
            return converted;
        }

        // int8(complex(1, 0)) is a real int8 in R2025b: a planar value with no imaginary part
        // converts as its real plane (open item 298, ADR 0364).
        if (numericClass.IsInteger())
        {
            source = RealPlaneOfZeroImag(source);
        }

        JgsValue result = MapNumeric(name, source, x => JgsNumericClasses.Convert(x, numericClass), line, col,
                                     rounding: JgsNumericClasses.RoundingFor(numericClass));
        result.SetNumericClass(numericClass);
        return result;
    }

    /// <summary>Whether a value carries a complex sample anywhere inside it.</summary>
    /// <remarks>
    /// Asked before the conversion rather than during it so the real path — every <c>double</c> of a
    /// logical mask, every <c>uint8</c> of an image — keeps the flat kernel it has had since M97 and
    /// learns nothing about complex numbers at all. A packed real buffer answers false without a
    /// look; only a boxed array is walked, and only until the first complex element.
    /// </remarks>
    private static bool HoldsComplexSample(JgsValue value)
    {
        if (value.Type == JgsType.Complex)
        {
            return true;
        }

        if (value.Type != JgsType.Array || value.IsPacked)
        {
            return false;
        }

        if (value.IsPackedComplex)
        {
            return true;
        }

        foreach (JgsValue element in value.AsArray)
        {
            if (HoldsComplexSample(element))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The eight MATLAB integer classes, each a constructor and an <c>.empty</c> static.</summary>
    private static readonly string[] IntegerClassNames =
        ["int8", "int16", "int32", "int64", "uint8", "uint16", "uint32", "uint64"];

    /// <summary>
    /// The statics a class-constructor builtin exposes through field access — today just
    /// <c>uint8.empty(m, n)</c> and friends (double/single included). The interpreter's member
    /// evaluation consults this before treating the dot as a struct access.
    /// </summary>
    internal static bool TryGetBuiltinStatic(string owner, string member, out JgsValue value)
    {
        // MException.last answers only at the command prompt, which a script never is (open item 357, ADR 0391, measured).
        if (owner == ExceptionClass && member == "last" && JgsRunningDialect.ThreadIsMatlab)
        {
            value = JgsValue.Function(new BuiltinFunction("MException.last", (_, line, col) =>
                throw new JgsRuntimeException(line, col, "MATLAB:MException:MustCallLastFromCommandLine",
                    "last() method can only be called from command prompt."))
            {
                AutoCallsBare = true,
            });
            return true;
        }

        // MException.empty(m, n): an MException array with no elements (open item 365, ADR 0399, measured).
        if (owner == ExceptionClass && member == "empty" && JgsRunningDialect.ThreadIsMatlab)
        {
            value = JgsValue.Function(new BuiltinFunction("MException.empty", (args, line, col) =>
            {
                int rows = args.Count > 0 ? Count("MException.empty", args, 0, line, col) : 0;
                int cols = args.Count > 1 ? Count("MException.empty", args, 1, line, col) : args.Count == 1 ? rows : 0;
                if (args.Count > 2 || rows * cols != 0 || rows < 0 || cols < 0)
                {
                    throw new JgsRuntimeException(line, col, "MATLAB:class:emptyMustBeZero",
                        "At least one dimension must be zero.");
                }

                return EmptyExceptionArray(rows, cols);
            })
            {
                AutoCallsBare = true,
            });
            return true;
        }

        if (member == "empty" && (owner is "double" or "single" or "logical" or "char" or "datetime" or "duration" or "string" or "cell" ||
            Array.IndexOf(IntegerClassNames, owner) >= 0))
        {
            value = JgsValue.Function(new BuiltinFunction($"{owner}.empty", (args, line, col) =>
            {
                var dims = new int[System.Math.Max(args.Count, 2)];
                bool hasZero = args.Count == 0;
                for (int i = 0; i < args.Count; i++)
                {
                    dims[i] = Count($"{owner}.empty", args, i, line, col);
                    if (dims[i] < 0)
                    {
                        throw new JgsRuntimeException(line, col, $"{owner}.empty: dimensions cannot be negative.");
                    }

                    hasZero |= dims[i] == 0;
                }

                if (args.Count == 1)
                {
                    dims[1] = dims[0]; // empty(n) means n-by-n, which must still be empty
                }

                if (!hasZero)
                {
                    throw new JgsRuntimeException(line, col,
                        $"{owner}.empty: at least one dimension must be zero.");
                }

                if (owner == "cell")
                {
                    JgsValue cell = JgsValue.Cell([]);
                    cell.Reshape(dims[0], dims[1]); // cell.empty is an empty cell (open item 121)
                    return cell;
                }

                JgsValue nothing = JgsMatrix.FromColumnMajorDims([], dims);
                return owner switch
                {
                    "datetime" => nothing.MarkTime(new JgsTimeTag(JgsTimeKind.Datetime, JgsTime.DefaultDatetimeFormat)),
                    "duration" => nothing.MarkTime(JgsTime.DurationTag()),
                    "string" => nothing.MarkStringArray(), // string.empty, a 0-by-0 string (open item 121)
                    _ => nothing,
                };
            })
            {
                AutoCallsBare = true, // double.empty with no parentheses is the empty, not the maker
            });
            return true;
        }

        // VideoWriter.getProfiles() (M108) reads off the constructor the same way, and for the same
        // reason: the dot never was a struct access.
        if (owner == VideoWriterClassName && member == "getProfiles")
        {
            value = VideoProfilesBuiltin();
            return true;
        }

        value = JgsValue.Null;
        return false;
    }

    /// <summary>Text as its character codes — what <c>double('A')</c> means.</summary>
    private static JgsValue CharactersAsCodes(string text)
    {
        // '' is 0-by-0 in MATLAB, and so is double('') — where a row of no codes would be 1-by-0.
        if (text.Length == 0)
        {
            return JgsEmpty.Zero();
        }

        var codes = new double[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            codes[i] = text[i];
        }

        return Numbers(codes);
    }

    /// <summary>The MATLAB class name of a value, as <c>class</c> reports it.</summary>
    /// <remarks>
    /// An image answers with its numeric class under MATLAB — <c>uint8</c> for a picture just read from
    /// a file — because that is what a <c>.m</c> script branches on. JGS has a first-class image type
    /// that is not a numeric array, and says so.
    /// <para>
    /// A plain number or array answers with the class it was asked for (M47): <c>uint8</c> once it
    /// has been through the constructor, <c>double</c> otherwise. Storage never changes — the tag is
    /// what carries the answer.
    /// </para>
    /// </remarks>
    internal static string ClassOf(JgsValue value, JgsDialect dialect) =>
        // A string array is asked about first of all, because it is an array of strings underneath
        // and every question below would answer for the array rather than for what it holds (M63).
        value.IsStringArray ? "string"
        // A char matrix is asked about next, and for the same reason again: it is an array of code
        // points underneath, so the numeric arm below answered 'double' for it (M105).
        : value.IsCharMatrix ? "char"
        // A time is asked about next, and for exactly the same reason: it is an array of milliseconds
        // underneath, so every question below would answer 'double' for it (M64).
        : value.IsCategorical ? "categorical" // the codes underneath are storage (open item 115)
        : value.IsTime ? TimeClassName(value)
        // A mask has to be asked about before the numeric class is, because logical is not one of
        // them: masks are structural (a Bool element, or a packed buffer of them), and adding a
        // Logical to JgsNumericClass would put a second, contradictory answer in the value.
        : IsLogicalValue(value) ? "logical" : value.Type switch
    {
        JgsType.Number or JgsType.Complex or JgsType.Array => value.NumericClass.MatlabName(),
        JgsType.String => "char",
        JgsType.Cell => "cell",
        // A transform or spatial reference is a struct carrying the name of the MATLAB class it
        // stands in for, so class(tform) answers 'affine2d' rather than the mechanism underneath.
        // The class name a struct carries (M62's MException) comes first: it is a property of the
        // value rather than a field inside it, so it cannot be spelled by accident the way a 'Type'
        // field can.
        JgsType.Struct => value.ClassName ?? TaggedClassOf(value) ?? "struct",
        JgsType.Function => "function_handle",
        JgsType.Table => value.AsTable.RowTimes is null ? "table" : "timetable", // a timetable is its own class (V6)
        JgsType.Image => dialect.IsMatlab ? value.AsImage.Class.MatlabName() : "image",
        JgsType.Sparse => value.NumericClass.MatlabName(), // sparsity is an attribute; double or single (open item 331)
        // An instance of a user class answers with its own class name (M68). It reads the same
        // property a tagged struct does, which is why this line is the whole of the change.
        JgsType.Object => value.ClassName ?? "object",
        JgsType.External => value.AsExternal.ClassName, // a .NET object, a metaclass, an assembly (ADR 0174)
        _ => "double",
    };

    private static bool IsNumericValue(JgsValue value) =>
        // A string array is an array of strings underneath, so it has to be excluded by name (M63) —
        // otherwise isnumeric(["a" "b"]) would answer for the container rather than what it holds.
        !value.IsStringArray
        // A char matrix is excluded for the same reason (M105): isnumeric('ab') is false in MATLAB,
        // and a stack of char rows is no more numeric than one of them is.
        && !value.IsCharMatrix
        // And a time is excluded for the same reason (M64): isnumeric(datetime) is false in MATLAB,
        // because the milliseconds underneath are storage rather than the value's meaning.
        && !value.IsTime
        && !value.IsCategorical
        && !value.IsLogicalSparse // a logical sparse matrix is logical (open item 331)
        && value.Type is JgsType.Number or JgsType.Complex or JgsType.Bool or JgsType.Array or JgsType.Sparse;

    /// <summary>
    /// Whether a value is a mask: a single true/false, an array of them, or an image an imaging
    /// builtin tagged logical. Both <c>islogical</c> and <c>class</c> read it, which is the point —
    /// they used to disagree, because only <c>islogical</c> looked inside an array and
    /// <c>class(mask)</c> answered <c>'double'</c>.
    /// </summary>
    /// <remarks>
    /// An empty array is not a mask. Every element of one satisfies any test you like, so the loop
    /// below would call <c>[]</c> logical and make <c>class([])</c> answer <c>'logical'</c> where
    /// MATLAB says <c>'double'</c> — the emptiness carries no type, so the default has to win.
    /// </remarks>
    internal static bool IsLogicalValue(JgsValue value)
    {
        if (value.Type == JgsType.Bool)
        {
            return true;
        }

        if (value.Type == JgsType.Image)
        {
            return value.AsImage.Class == JGraph.Imaging.ImageClass.Logical;
        }

        if (value.Type == JgsType.Sparse)
        {
            return value.IsLogicalSparse; // open item 331, ADR 0369
        }

        // An empty logical is one too: strcmp({}, {}) is a 0-by-0 logical (measured), which only the
        // kind can say once there are no elements to ask — and a boxed empty carries a kind for
        // exactly this, since it has nothing else to carry.
        return value.Type == JgsType.Array
            && (value.ArrayLength > 0
                ? AllOfType(value, JgsType.Bool)
                : value.PackedKind == JgsPackedKind.Bool);
    }

    /// <summary>Whether a value carries a non-zero imaginary part anywhere inside it.</summary>
    internal static bool HasComplexPart(JgsValue value)
    {
        if (value.Type == JgsType.Complex)
        {
            return value.AsComplex.Imaginary != 0;
        }

        // A complex sparse matrix is complex, as its flag says even with no imaginary part
        // (sparse(complex([1 0], 0)); open item 298, ADR 0364).
        if (value.IsComplexSparse)
        {
            return true;
        }

        if (value.Type != JgsType.Array || value.IsPacked)
        {
            return false;
        }

        // A planar complex array answers from its imaginary plane. Without this arm the question
        // threw rather than answered, and the arrays that carry one are exactly the ones anybody
        // would ask it about: isreal(fft(x)) has been an error since packing arrived (M96a).
        if (value.IsPackedComplex)
        {
            return value.AsPackedComplex.PreserveComplex || value.AsPackedComplex.Im.AsSpan().ContainsAnyExcept(0.0);
        }

        return Array.Exists(value.AsArray, HasComplexPart);
    }

    /// <summary>The element count of an array or cell; 1 for anything scalar.</summary>
    private static int Extent(JgsValue value) => value.Type switch
    {
        JgsType.Array => value.ArrayLength,
        JgsType.Cell => value.AsCell.Length,
        JgsType.Struct => value.AsStructArray.Length,
        _ => 1,
    };

    /// <summary>Whether a value is a vector: a scalar, or a 2-D array with a singleton dimension.</summary>
    private static bool IsVectorShape(JgsValue value)
    {
        if (value.Type == JgsType.Struct)
        {
            return value.Rows == 1 || value.Cols == 1;
        }

        if (value.Type == JgsType.Object)
        {
            return !value.IsObjectArray || (value.ArrayLength > 0 && (value.Rows == 1 || value.Cols == 1)); // an array of objects by its shape (open item 116)
        }

        if (value.Type is not (JgsType.Array or JgsType.Cell))
        {
            return true;
        }

        if (value.Type == JgsType.Cell)
        {
            return true;
        }

        return !value.IsNd
            && (JgsMatrix.RowCount(value) == 1 || JgsMatrix.ColCount(value) == 1);
    }

    /// <summary>Whether a value is a single row — a scalar, or a 2-D array whose row count is one.</summary>
    private static bool IsRowShape(JgsValue value) =>
        value.Type == JgsType.Struct ? value.Rows == 1
        : value.Type is not (JgsType.Array or JgsType.Cell) || value.Type == JgsType.Cell
        || (!value.IsNd && JgsMatrix.RowCount(value) == 1);

    /// <summary>Whether a value is a single column.</summary>
    private static bool IsColumnShape(JgsValue value) =>
        value.Type == JgsType.Struct
            ? value.Cols == 1
            : value.Type is not (JgsType.Array or JgsType.Cell)
            ? true
            : value.Type == JgsType.Cell
                ? Extent(value) == 1
                : !value.IsNd && JgsMatrix.ColCount(value) == 1;

    // --- Trigonometry ---------------------------------------------------------------------------

    private static void RegisterTrigonometry(Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> Define)
    {
        // Every one of these goes through MathX rather than Math1 (M81). The real expression is
        // untouched and still runs on the flat packed path whenever the whole array stays real; what
        // is added is a complex definition, reached either because a real argument left the function's
        // domain (asec of a half, acosh of nought) or because the argument was complex to begin with.
        //
        // The inverse reciprocals are written as the reciprocal of the inverse they are named after —
        // asec(z) is acos(1/z) — which is MATLAB's own definition and keeps one branch cut per family
        // rather than one per name.

        // Reciprocal trigonometry, radians.
        MathX(Define, "sec", static x => 1.0 / Math.Cos(x), Always, static z => Invert(Complex.Cos(z)));
        MathX(Define, "csc", static x => 1.0 / Math.Sin(x), Always, static z => Invert(Complex.Sin(z)));
        MathX(Define, "cot", static x => 1.0 / Math.Tan(x), Always, static z => Invert(Complex.Tan(z)));
        MathX(Define, "asec", static x => Math.Acos(1.0 / x), OutsideUnitOrZero, static z => ComplexAcos(Invert(z)));
        MathX(Define, "acsc", static x => Math.Asin(1.0 / x), OutsideUnitOrZero, static z => ComplexAsin(Invert(z)));
        MathX(Define, "acot", static x => Math.Atan(1.0 / x), Always, static z => Complex.Atan(Invert(z)));

        // Hyperbolics and their inverses.
        MathX(Define, "sinh", Math.Sinh, Always, Complex.Sinh);
        MathX(Define, "cosh", Math.Cosh, Always, Complex.Cosh);
        MathX(Define, "tanh", Math.Tanh, Always, Complex.Tanh);
        MathX(Define, "asinh", Math.Asinh, Always, ComplexAsinh);
        MathX(Define, "acosh", Math.Acosh, AtLeastOne, ComplexAcosh);
        MathX(Define, "atanh", Math.Atanh, InsideUnit, ComplexAtanh);
        MathX(Define, "sech", static x => 1.0 / Math.Cosh(x), Always, static z => Invert(Complex.Cosh(z)));
        MathX(Define, "csch", static x => 1.0 / Math.Sinh(x), Always, static z => Invert(Complex.Sinh(z)));
        MathX(Define, "coth", static x => 1.0 / Math.Tanh(x), Always, static z => Invert(Complex.Tanh(z)));
        MathX(Define, "asech", static x => Math.Acosh(1.0 / x), InsideUnitAndNonNegative, static z => ComplexAcosh(Invert(z)));
        MathX(Define, "acsch", static x => Math.Asinh(1.0 / x), Always, static z => ComplexAsinh(Invert(z)));
        MathX(Define, "acoth", static x => Math.Atanh(1.0 / x), OutsideUnitOrZero, static z => ComplexAtanh(Invert(z)));

        // Degree forms. Going through DegreeSine/DegreeCosine rather than multiplying by pi/180 is
        // what makes sind(180) exactly 0 and cosd(90) exactly 0, as MATLAB documents. A complex
        // argument has no such exact quarter-turns to preserve, so the complex arm converts and
        // defers to the radian definition.
        MathX(Define, "sind", DegreeSine, Always, static z => Complex.Sin(z * RadiansPerDegree));
        MathX(Define, "cosd", DegreeCosine, Always, static z => Complex.Cos(z * RadiansPerDegree));
        MathX(Define, "tand", static x => DegreeSine(x) / DegreeCosine(x), Always, static z => Complex.Tan(z * RadiansPerDegree));
        MathX(Define, "secd", static x => 1.0 / DegreeCosine(x), Always, static z => Invert(Complex.Cos(z * RadiansPerDegree)));
        MathX(Define, "cscd", static x => 1.0 / DegreeSine(x), Always, static z => Invert(Complex.Sin(z * RadiansPerDegree)));
        MathX(Define, "cotd", static x => DegreeCosine(x) / DegreeSine(x), Always, static z => Invert(Complex.Tan(z * RadiansPerDegree)));
        MathX(Define, "asind", static x => Math.Asin(x) * DegreesPerRadian, InsideUnit, static z => ComplexAsin(z) * DegreesPerRadian);
        MathX(Define, "acosd", static x => Math.Acos(x) * DegreesPerRadian, InsideUnit, static z => ComplexAcos(z) * DegreesPerRadian);
        MathX(Define, "atand", static x => Math.Atan(x) * DegreesPerRadian, Always, static z => Complex.Atan(z) * DegreesPerRadian);
        MathX(Define, "asecd", static x => Math.Acos(1.0 / x) * DegreesPerRadian, OutsideUnitOrZero, static z => ComplexAcos(Invert(z)) * DegreesPerRadian);
        MathX(Define, "acscd", static x => Math.Asin(1.0 / x) * DegreesPerRadian, OutsideUnitOrZero, static z => ComplexAsin(Invert(z)) * DegreesPerRadian);
        MathX(Define, "acotd", static x => Math.Atan(1.0 / x) * DegreesPerRadian, Always, static z => Complex.Atan(Invert(z)) * DegreesPerRadian);

        Define("atan2d", (args, line, col) =>
        {
            Arity("atan2d", args, 2, line, col);
            return Zip("atan2d", args[0], args[1], static (y, x) => Math.Atan2(y, x) * (180.0 / Math.PI), line, col);
        });
    }

    /// <summary>The sine of an angle in degrees, exact at every multiple of 90°.</summary>
    private static double DegreeSine(double degrees)
    {
        double folded = Math.IEEERemainder(degrees, 360.0);
        if (double.IsNaN(folded))
        {
            return double.NaN;
        }

        return folded switch
        {
            0.0 or 180.0 or -180.0 => 0.0,
            90.0 => 1.0,
            -90.0 => -1.0,
            _ => Math.Sin(folded * (Math.PI / 180.0)),
        };
    }

    /// <summary>The cosine of an angle in degrees, exact at every multiple of 90°.</summary>
    private static double DegreeCosine(double degrees)
    {
        double folded = Math.IEEERemainder(degrees, 360.0);
        if (double.IsNaN(folded))
        {
            return double.NaN;
        }

        return folded switch
        {
            90.0 or -90.0 => 0.0,
            0.0 => 1.0,
            180.0 or -180.0 => -1.0,
            _ => Math.Cos(folded * (Math.PI / 180.0)),
        };
    }
}
