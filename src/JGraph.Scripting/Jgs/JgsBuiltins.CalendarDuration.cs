using System.Globalization;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>calendarDuration</c> (M82): a length of time counted in calendar units, where a month is a month
/// whatever its length turns out to be.
/// </summary>
/// <remarks>
/// <para>
/// ADR 0064 refused this type, and the reason it gave was right: a month is not a fixed number of
/// milliseconds, so it cannot be one. What it did not say — because the storage did not exist yet — is
/// what a calendar duration <em>is</em> storage for. It needs three numbers per element (months, days
/// and a time of day), and M64's rule says where to put them: <em>a type here is a meaning attached to
/// storage that already knows how to be an array.</em>
/// </para>
/// <para>
/// M65 made struct arrays real, and a struct array is exactly that storage. So a calendar duration is
/// a <see cref="JgsType.Struct"/> array of <c>months</c>/<c>days</c>/<c>millis</c> wearing a
/// <see cref="JgsTimeTag"/> whose kind is <see cref="JgsTimeKind.CalendarDuration"/>. Shape, indexing,
/// growth, masks and concatenation are M65's machinery used again; only meaning is added. As with
/// <c>MException</c> in M68, the tag is what makes <c>isstruct</c> answer false: a tagged value is not
/// the thing its storage happens to be.
/// </para>
/// <para>
/// The three components do not collapse into each other and must not be allowed to. Adding a month to
/// the 31st of January is the 29th of February; adding thirty-one days is the 3rd of March. Keeping
/// them apart is the whole reason the type exists, which is also why the components are applied in
/// order — months, then days, then time — and why two calendar durations have no ordering.
/// </para>
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>The field names of one element, in the order the components are applied.</summary>
    private static readonly string[] CalendarFields = ["months", "days", "millis"];

    /// <summary>Whether a value is a calendar duration.</summary>
    internal static bool IsCalendarDuration(JgsValue value) =>
        value.TimeTag?.Kind == JgsTimeKind.CalendarDuration;

    /// <summary>Registers the calendar-duration constructors and the two verbs that answer with one.</summary>
    internal static void RegisterCalendarDurationBuiltins(JgsEnvironment env)
    {
        void Define(string name, Func<IReadOnlyList<JgsValue>, int, int, JgsValue> body) =>
            env.Builtins.Register(name, JgsValue.Function(new BuiltinFunction(name, body)));

        // The single-unit constructors. caldays and calweeks moved here from the unit family: they had
        // been plain durations, on the argument that an unzoned datetime has no daylight saving to
        // shorten a day. M82's zones made that argument expire, and MATLAB calls them calendar units.
        // calweeks and calquarters write in weeks and quarters, R2025b's 'ymwdt' and 'qmdt' (open item
        // 342, ADR 0375, probe p7e3 cv5, cv6).
        CalendarUnit(Define, "calyears", static n => (n * 12, 0.0));
        CalendarUnit(Define, "calquarters", static n => (n * 3, 0.0), "qmdt");
        CalendarUnit(Define, "calmonths", static n => (n, 0.0));
        CalendarUnit(Define, "calweeks", static n => (0.0, n * 7), "ymwdt");
        CalendarUnit(Define, "caldays", static n => (0.0, n));

        Define("calendarDuration", (args, line, col) =>
        {
            // R2025b's argument rules and its 'Format' option (open item 347, ADR 0384).
            if (JgsRunningDialect.ThreadIsMatlab && args.Count > 0)
            {
                string? givenFormat = CalendarConstructorOptions(args, out List<JgsValue> numbers, line, col);
                RefuseFractionalCalendarParts(numbers.Count == 1
                    ? (IsCalendarDuration(numbers[0]) ? [] : LeadingColumns(numbers[0], line, col))
                    : numbers.Take(5).SelectMany(a => ToDoubles("calendarDuration", a, line, col)), line, col);
                JgsValue made = CalendarDurationOf(numbers, line, col);
                return givenFormat is null ? made : made.MarkTime(new JgsTimeTag(JgsTimeKind.CalendarDuration, givenFormat));
            }

            return CalendarDurationOf(args, line, col);
        });

        // A date vector's year, month, day, hour and minute columns, the ones that must be whole.
        static IEnumerable<double> LeadingColumns(JgsValue matrix, int line, int col)
        {
            double[] flat = ToDoubles("calendarDuration", matrix, line, col);
            int rows = matrix.Type is JgsType.Number or JgsType.Bool ? 1 : JgsMatrix.RowCount(matrix);
            return flat.Take(rows * 5);
        }

        JgsValue CalendarDurationOf(IReadOnlyList<JgsValue> args, int line, int col)
        {
            ArityRange("calendarDuration", args, 1, 6, line, col);

            // calendarDuration(Y, M, D) and calendarDuration(Y, M, D, h, m, s) are MATLAB's two shapes,
            // and a single argument is a matrix of those rows — the same rule datetime follows.
            if (args.Count == 1)
            {
                return CalendarFromMatrix(args[0], line, col);
            }

            if (args.Count is not (3 or 6))
            {
                throw new JgsRuntimeException(line, col,
                    "calendarDuration expects a matrix of components, or Y, M, D, or Y, M, D, h, m, s.");
            }

            double[][] parts = new double[args.Count][];
            int length = 1;
            for (int i = 0; i < args.Count; i++)
            {
                parts[i] = ToDoubles("calendarDuration", args[i], line, col);
                length = System.Math.Max(length, parts[i].Length);
            }

            if (JgsRunningDialect.ThreadIsMatlab)
            {
                // An empty part too: calendarDuration(1, 1:0, 1) is a 1-by-0 (ADR 0371, probe p6d3).
                length = ComponentLength("calendarDuration", parts, args, line, col, out JgsValue shapeModel);
                if (length == 0)
                {
                    JgsValue none = JgsValue.StructArray(new JgsStructArray([], [.. CalendarFields]), 0, 0);
                    none.TakeShapeOf(shapeModel);
                    return none.MarkTime(new JgsTimeTag(JgsTimeKind.CalendarDuration, "ymdt"));
                }
            }

            var elements = new Dictionary<string, JgsValue>[length];
            for (int i = 0; i < length; i++)
            {
                double At(int c) => parts[c].Length == 1 ? parts[c][0] : parts[c][i];
                double months = (At(0) * 12) + At(1);
                double time = args.Count == 6
                    ? (At(3) * JgsTime.MsPerHour) + (At(4) * JgsTime.MsPerMinute) + (At(5) * JgsTime.MsPerSecond)
                    : 0;
                elements[i] = CalendarElement(months, At(2), time);
            }

            return CalendarValue(elements, args[0]);
        }

        // caldiff and between both answer with the calendar difference between two moments, and both
        // needed this type before they could exist. between takes the components it is asked for;
        // caldiff takes successive differences down a vector, as diff does.
        Define("caldiff", (args, line, col) =>
        {
            ArityRange("caldiff", args, 1, 2, line, col);
            JgsValue moments = RequireDatetime("caldiff", args[0], line, col);
            string components = args.Count == 2
                ? TextOfArgument("caldiff", args[1], line, col).ToLowerInvariant()
                : "ymdt";
            double[] source = TimeMs(moments);
            if (source.Length < 2)
            {
                return CalendarValue([], JgsValue.Number(0));
            }

            JgsTimeTag? tag = moments.TimeTag;
            var elements = new Dictionary<string, JgsValue>[source.Length - 1];
            for (int i = 0; i < elements.Length; i++)
            {
                elements[i] = CalendarBetween(source[i], source[i + 1], components, tag, line, col);
            }

            return CalendarValue(elements, JgsValue.Number(0));
        });

        Define("between", (args, line, col) =>
        {
            ArityRange("between", args, 2, 3, line, col);
            JgsValue from = RequireDatetime("between", args[0], line, col);
            JgsValue to = RequireDatetime("between", args[1], line, col);
            string components = args.Count == 3
                ? TextOfArgument("between", args[2], line, col).ToLowerInvariant()
                : "ymdt";

            double[] lower = TimeMs(from);
            double[] upper = TimeMs(to);
            int length = System.Math.Max(lower.Length, upper.Length);
            JgsTimeTag? tag = from.TimeTag;
            var elements = new Dictionary<string, JgsValue>[length];
            for (int i = 0; i < length; i++)
            {
                elements[i] = CalendarBetween(
                    lower.Length == 1 ? lower[0] : lower[i],
                    upper.Length == 1 ? upper[0] : upper[i],
                    components, tag, line, col);
            }

            return CalendarValue(elements, lower.Length >= upper.Length ? from : to);
        });

    }

    /// <summary>
    /// <c>split(cd, units)</c>: a calendar duration broken into the units asked for.
    /// </summary>
    /// <remarks>
    /// Reached from the text <c>split</c> rather than registered beside it, because MATLAB spells two
    /// different verbs the same way and the first argument is what tells them apart. Declaring a
    /// second <c>split</c> replaced the text one outright, which three string tests caught at once.
    /// </remarks>
    private static JgsValue SplitCalendar(JgsValue value, JgsValue wanted, int line, int col)
    {
        string[] units = TextElementsOf(wanted)
            ?? throw new JgsRuntimeException(line, col,
                "split: the units are text — 'years', 'months', 'days' or 'time', or a cell of them.");

        JgsStructArray payload = value.AsStructArray;
        var outputs = new JgsValue[units.Length];
        for (int u = 0; u < units.Length; u++)
        {
            string unit = units[u].Trim().ToLowerInvariant();
            var column = new double[payload.Length];
            for (int i = 0; i < payload.Length; i++)
            {
                (double months, double days, double millis) = ReadCalendar(payload, i);
                column[i] = unit switch
                {
                    "years" => System.Math.Truncate(months / 12),
                    "quarters" => System.Math.Truncate(months / 3),
                    "months" => months,
                    "weeks" => System.Math.Truncate(days / 7),
                    "days" => days,
                    "time" => millis,
                    _ => throw new JgsRuntimeException(line, col,
                        $"split: '{unit}' is not a calendar unit; it takes years, quarters, months, weeks, days or time."),
                };
            }

            outputs[u] = unit == "time"
                ? WrapTime(Numbers(column), JgsTime.DurationTag())
                : column.Length == 1 ? JgsValue.Number(column[0]) : Numbers(column);
        }

        return outputs.Length == 1 ? outputs[0] : JgsValue.Array(outputs);
    }

    /// <summary>Declares one single-unit calendar constructor, and its reader for the round trip.</summary>
    private static void CalendarUnit(
        Action<string, Func<IReadOnlyList<JgsValue>, int, int, JgsValue>> define,
        string name, Func<double, (double Months, double Days)> build, string format = "ymdt") =>
        define(name, (args, line, col) =>
        {
            Arity(name, args, 1, line, col);

            // Handed a calendar duration these read back rather than build, which is the unit family's
            // own two-way rule: caldays(caldays(3)) is 3.
            if (IsCalendarDuration(args[0]))
            {
                JgsStructArray payload = args[0].AsStructArray;
                var counts = new double[payload.Length];
                for (int i = 0; i < counts.Length; i++)
                {
                    (double months, double days, _) = ReadCalendar(payload, i);
                    (double perMonths, double perDays) = build(1);
                    counts[i] = perMonths != 0 ? months / perMonths : days / perDays;
                }

                return counts.Length == 1 ? JgsValue.Number(counts[0]) : Numbers(counts);
            }

            RefuseCalendarUnitData(name, args[0], line, col); // open item 347, ADR 0384
            double[] source = ToDoubles(name, args[0], line, col);
            var elements = new Dictionary<string, JgsValue>[source.Length];
            for (int i = 0; i < source.Length; i++)
            {
                (double months, double days) = build(source[i]);
                elements[i] = CalendarElement(months, days, 0);
            }

            return CalendarValue(elements, args[0], format);
        });

    /// <summary>One element: three numbers that do not collapse into each other.</summary>
    private static Dictionary<string, JgsValue> CalendarElement(double months, double days, double millis) =>
        new()
        {
            ["months"] = JgsValue.Number(months),
            ["days"] = JgsValue.Number(days),
            ["millis"] = JgsValue.Number(millis),
        };

    /// <summary>The three numbers of one element of a calendar duration's storage.</summary>
    internal static (double Months, double Days, double Millis) ReadCalendar(JgsStructArray payload, int index)
    {
        Dictionary<string, JgsValue> element = payload.Elements[index];
        // A gap a growth left holds [] in each field, which R2025b writes as 0d (open item 342, ADR 0375).
        double Read(string field) => element.TryGetValue(field, out JgsValue? value) && !JgsEmpty.IsEmptyArray(value) ? value.AsNumber : 0;
        return (Read("months"), Read("days"), Read("millis"));
    }

    /// <summary>A calendar duration over <paramref name="elements"/>, shaped like <paramref name="model"/>.</summary>
    /// <remarks>
    /// The display format is <paramref name="format"/>, else a calendar model's own, else <c>ymdt</c>
    /// (open item 342, ADR 0375): arithmetic on a span of weeks still writes weeks.
    /// </remarks>
    internal static JgsValue CalendarValue(Dictionary<string, JgsValue>[] elements, JgsValue model, string? format = null)
    {
        JgsValue built = JgsValue.StructArray(elements);
        // An empty one keeps its shape in MATLAB code, calmonths(zeros(1, 0)) a 1-by-0 (open item 347, ADR 0384).
        if (model.Type == JgsType.Array && model.ArrayLength == elements.Length
            && (elements.Length > 1 || (elements.Length == 0 && JgsRunningDialect.ThreadIsMatlab)))
        {
            built.TakeShapeOf(model);
        }

        format ??= model.TimeTag is { Kind: JgsTimeKind.CalendarDuration } tag ? tag.Format : "ymdt";
        return built.MarkTime(new JgsTimeTag(JgsTimeKind.CalendarDuration, format));
    }

    /// <summary>
    /// The display format two calendar durations combine to, in a sum or a concatenation: every unit
    /// either writes, in R2025b's order (probe p7e5: <c>caldays(10) + calweeks(0)</c> is <c>1w 3d</c>,
    /// <c>calmonths(15) + calquarters(0)</c> <c>1y 1q</c>, <c>[caldays(1) calweeks(1)]</c> writes weeks).
    /// </summary>
    internal static string CalendarFormatUnion(string left, string right)
    {
        var built = new System.Text.StringBuilder(6);
        foreach (char unit in "yqmwdt")
        {
            if (left.Contains(unit, StringComparison.Ordinal) || right.Contains(unit, StringComparison.Ordinal))
            {
                built.Append(unit);
            }
        }

        return built.ToString();
    }

    /// <summary>Reads a matrix of Y/M/D or Y/M/D/h/m/s rows as calendar durations.</summary>
    private static JgsValue CalendarFromMatrix(JgsValue matrix, int line, int col)
    {
        if (IsCalendarDuration(matrix))
        {
            return matrix;
        }

        int rows = JgsMatrix.RowCount(matrix);
        int cols = JgsMatrix.ColCount(matrix);
        if (matrix.Type is JgsType.Number or JgsType.Bool)
        {
            (rows, cols) = (1, 1);
        }

        if (cols is not (1 or 3 or 6))
        {
            throw new JgsRuntimeException(line, col,
                "calendarDuration: a single argument is a matrix of components with 1, 3 or 6 columns.");
        }

        double[] flat = ToDoubles("calendarDuration", matrix, line, col);
        var elements = new Dictionary<string, JgsValue>[rows];
        for (int r = 0; r < rows; r++)
        {
            double At(int c) => c < cols ? flat[(c * rows) + r] : 0;
            double months = cols == 1 ? 0 : (At(0) * 12) + At(1);
            double days = cols == 1 ? At(0) : At(2);
            double time = cols == 6
                ? (At(3) * JgsTime.MsPerHour) + (At(4) * JgsTime.MsPerMinute) + (At(5) * JgsTime.MsPerSecond)
                : 0;
            elements[r] = CalendarElement(months, days, time);
        }

        return CalendarValue(elements, JgsValue.Number(0));
    }

    /// <summary>
    /// The calendar difference between two moments, expressed in the components asked for.
    /// </summary>
    /// <remarks>
    /// Whole months first, then whole days, then whatever time is left — which is the order the
    /// components are applied in when the answer is added back, and the only order in which adding it
    /// back lands on the moment it was measured to.
    /// </remarks>
    private static Dictionary<string, JgsValue> CalendarBetween(
        double fromMs, double toMs, string components, JgsTimeTag? tag, int line, int col)
    {
        foreach (char c in components)
        {
            if (c is not ('y' or 'q' or 'm' or 'w' or 'd' or 't'))
            {
                throw new JgsRuntimeException(line, col,
                    $"between: '{components}' is not a set of components; it takes the letters y, q, m, w, d and t.");
            }
        }

        if (double.IsNaN(fromMs) || double.IsNaN(toMs))
        {
            return CalendarElement(double.NaN, double.NaN, double.NaN);
        }

        bool wantsMonths = components.Contains('y') || components.Contains('q') || components.Contains('m');
        bool wantsDays = components.Contains('d') || components.Contains('w');
        bool wantsTime = components.Contains('t');

        DateTime from = JgsTime.WallClock(fromMs, tag);
        DateTime to = JgsTime.WallClock(toMs, tag);
        int sign = to >= from ? 1 : -1;
        if (sign < 0)
        {
            (from, to) = (to, from);
        }

        double months = 0;
        if (wantsMonths)
        {
            months = ((to.Year - from.Year) * 12) + to.Month - from.Month;
            if (from.AddMonths((int)months) > to)
            {
                months--;
            }

            from = from.AddMonths((int)months);
        }

        double days = 0;
        if (wantsDays)
        {
            days = System.Math.Floor((to - from).TotalDays);
            from = from.AddDays(days);
        }

        double millis = wantsTime ? (to - from).TotalMilliseconds : 0;
        return CalendarElement(sign * months, sign * days, sign * millis);
    }

    // --- Arithmetic --------------------------------------------------------------------------------

    /// <summary>
    /// Applies a binary operator where at least one side is a calendar duration.
    /// </summary>
    /// <remarks>
    /// The four things a calendar duration can be in: added to or taken from another one, scaled by a
    /// number, added to a plain duration (which lands in the time component), and added to or taken
    /// from a datetime — which is the only one where the components stop being bookkeeping and become
    /// calendar arithmetic. Everything else is refused by name, because a calendar duration that
    /// quietly answered with an average month would be the exact failure ADR 0064 declined to build.
    /// </remarks>
    private static JgsValue CalendarBinary(
        TokenType op, string symbol, JgsValue left, JgsValue right, int line, int col)
    {
        bool leftIsCalendar = IsCalendarDuration(left);
        bool rightIsCalendar = IsCalendarDuration(right);

        // No comparison and no left division takes one in MATLAB code (open item 356, ADR 0392).
        if (JgsRunningDialect.ThreadIsMatlab && IsCalendarRefusal(op, left, right))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical", "Invalid data type. Argument must be numeric, char, or logical.");
        }

        if (leftIsCalendar && rightIsCalendar)
        {
            if (op is not (TokenType.Plus or TokenType.Minus))
            {
                throw new JgsRuntimeException(line, col,
                    $"'{symbol}' cannot combine two calendarDurations; add them or subtract them.");
            }

            int sign = op == TokenType.Minus ? -1 : 1;
            return CalendarZip(left, right, (a, b) => (
                a.Months + (sign * b.Months), a.Days + (sign * b.Days), a.Millis + (sign * b.Millis)));
        }

        // A datetime on either side of a plus, or on the left of a minus.
        if (left.IsDatetime || right.IsDatetime)
        {
            JgsValue moment = left.IsDatetime ? left : right;
            JgsValue span = left.IsDatetime ? right : left;
            if (op == TokenType.Plus || (op == TokenType.Minus && left.IsDatetime))
            {
                return CalendarShift(moment, span, op == TokenType.Minus ? -1 : 1);
            }

            throw new JgsRuntimeException(line, col, op == TokenType.Minus
                ? $"'{symbol}' cannot subtract a datetime from a calendarDuration; a length of time minus a point in time is nothing."
                : $"'{symbol}' cannot combine a datetime with a calendarDuration; add or subtract it instead.");
        }

        // A plain duration joins the time component, which is the component that is a count of
        // milliseconds and the only one it can join without inventing a month length.
        JgsValue calendar = leftIsCalendar ? left : right;
        JgsValue other = leftIsCalendar ? right : left;
        if (other.IsDuration)
        {
            if (op is not (TokenType.Plus or TokenType.Minus))
            {
                throw new JgsRuntimeException(line, col,
                    $"'{symbol}' cannot combine a calendarDuration with a duration; add or subtract it.");
            }

            double[] spans = TimeMs(other);
            int sign = op == TokenType.Minus ? (leftIsCalendar ? -1 : 1) : 1;
            JgsValue shifted = CalendarMap(calendar,
                (element, i) => (element.Months, element.Days,
                    element.Millis + (sign * (spans.Length == 1 ? spans[0] : spans[i]))));

            // duration - calendarDuration negates the calendar part as well as adding the span.
            return op == TokenType.Minus && !leftIsCalendar
                ? CalendarMap(shifted, static (e, _) => (-e.Months, -e.Days, e.Millis))
                : shifted;
        }

        if (other.IsTime)
        {
            throw new JgsRuntimeException(line, col,
                $"'{symbol}' cannot combine a calendarDuration with a {TimeClassName(other)}.");
        }

        // A number added or taken is that many days of the time component in MATLAB code (open item 356, ADR 0392).
        if (JgsRunningDialect.ThreadIsMatlab && op is TokenType.Plus or TokenType.Minus
            && CalendarPlusNumbers(op == TokenType.Minus, leftIsCalendar, calendar, other, line, col) is { } shiftedByDays)
        {
            return shiftedByDays;
        }

        // R2025b divides no calendarDuration and multiplies one by whole numbers only (open item 347,
        // ADR 0384, probe p8d2 r53, p8d3 u26 to u28); NaN and Inf scale it.
        if (JgsRunningDialect.ThreadIsMatlab && op is TokenType.Slash or TokenType.DotSlash or TokenType.Backslash or TokenType.DotBackslash)
        {
            throw new JgsRuntimeException(line, col, "MATLAB:math:mustBeNumericCharOrLogical", "Invalid data type. Argument must be numeric, char, or logical.");
        }

        if (JgsRunningDialect.ThreadIsMatlab && op is TokenType.Star or TokenType.DotStar
            && other.Type is JgsType.Number or JgsType.Bool or JgsType.Array && !other.IsStringArray
            && ToDoubles(symbol, other, line, col).Any(static f => double.IsFinite(f) && f != System.Math.Floor(f)))
        {
            throw new JgsRuntimeException(line, col, "MATLAB:calendarDuration:NonIntegerMultiplier",
                "Multiplication by non-integer values is not defined for calendarDuration arrays.");
        }

        // A plain number scales every component. MATLAB allows it, and it is the one operation where
        // the components do not need to know anything about each other.
        if (op is TokenType.Star or TokenType.DotStar
            || ((op is TokenType.Slash or TokenType.DotSlash) && leftIsCalendar))
        {
            double[] factors = ToDoubles(symbol, other, line, col);
            bool dividing = op is TokenType.Slash or TokenType.DotSlash;
            return CalendarMap(calendar, (element, i) =>
            {
                double by = factors.Length == 1 ? factors[0] : factors[i];
                double scale = dividing ? 1.0 / by : by;

                // A component that is zero stays zero under Inf in R2025b (calmonths(1) * Inf is Inf,
                // not NaN; open item 347, ADR 0384).
                double Scaled(double part) => part == 0 && JgsRunningDialect.ThreadIsMatlab && !double.IsNaN(scale) ? 0 : part * scale;
                return (Scaled(element.Months), Scaled(element.Days), Scaled(element.Millis));
            });
        }

        throw new JgsRuntimeException(line, col,
            $"'{symbol}' cannot combine a calendarDuration with a number: a calendar length has no units of its own. "
            + "Scale it by a number, or add a duration to say how much time to add.");
    }

    /// <summary>
    /// <c>c + x</c>, <c>x + c</c>, <c>c - x</c> and <c>x - c</c> for a double or logical <c>x</c>: R2025b adds
    /// <c>x</c> days to the time component, elementwise with implicit expansion, a NaN making the element NaN
    /// (open item 356, ADR 0392; probe p9d2 k6 to k39, p9d4 q10 to q16, q25 to q31, q47 to q49). Text, an
    /// integer or a single is R2025b's <c>AdditionNotDefined</c> or <c>SubtractionNotDefined</c>. Null for
    /// anything else, which keeps the refusal below.
    /// </summary>
    private static JgsValue? CalendarPlusNumbers(bool minus, bool calendarOnLeft, JgsValue calendar, JgsValue other, int line, int col)
    {
        bool text = other.Type == JgsType.String || other.IsStringArray || other.IsCharMatrix;
        bool numeric = other.Type is JgsType.Number or JgsType.Bool or JgsType.Array && !other.IsStringArray && !other.IsCharMatrix
            && !other.IsPackedComplex && !other.IsCategorical;
        if (text || (numeric && other.NumericClass != JgsNumericClass.Double && !IsLogicalValue(other)))
        {
            string otherClass = ClassOf(other, JgsDialect.Matlab);
            string pair = calendarOnLeft ? $"calendarDuration and {otherClass}" : $"{otherClass} and calendarDuration";
            throw minus
                ? new JgsRuntimeException(line, col, "MATLAB:calendarDuration:SubtractionNotDefined", $"Subtraction is not defined between {pair} arrays.")
                : new JgsRuntimeException(line, col, "MATLAB:calendarDuration:AdditionNotDefined", $"Addition is not defined between {pair} arrays.");
        }

        if (!numeric || (other.Type == JgsType.Array && other.ArrayLength > 0 && other.ElementAt(0).Type == JgsType.Complex))
        {
            return null;
        }

        double[] days = other.Type == JgsType.Array && other.ArrayLength == 0 ? [] : ToDoubles("+", other, line, col);
        int[] calendarDims = SizeDims(calendar), otherDims = SizeDims(other);
        if (calendarDims.Length > 2 || otherDims.Length > 2)
        {
            return null;
        }

        int Expanded(int a, int b) => a == b ? a : a == 1 ? b : b == 1 ? a
            : throw new JgsRuntimeException(line, col, "MATLAB:sizeDimensionsMustMatch", "Arrays have incompatible sizes for this operation.");
        int rows = Expanded(calendarDims[0], otherDims[0]), cols = Expanded(calendarDims[1], otherDims[1]);
        JgsStructArray parts = calendar.AsStructArray;
        var elements = new Dictionary<string, JgsValue>[rows * cols];
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                int Index(int[] dims) => (dims[0] == 1 ? 0 : r) + ((dims[1] == 1 ? 0 : c) * dims[0]);
                (double months, double whole, double millis) = ReadCalendar(parts, Index(calendarDims));
                double added = days[Index(otherDims)] * MsPerDayForCalendar;
                elements[r + (c * rows)] = double.IsNaN(added)
                    ? CalendarElement(double.NaN, double.NaN, double.NaN)
                    : calendarOnLeft
                        ? CalendarElement(months, whole, minus ? millis - added : millis + added)
                        : minus ? CalendarElement(-months, -whole, added - millis) : CalendarElement(months, whole, added + millis);
            }
        }

        return CalendarValue(elements, JgsMatrix.FromColumnMajorDims(new double[rows * cols], [rows, cols]), calendar.TimeTag?.Format ?? "ymdt");
    }

    /// <summary>A day of the time component, in its milliseconds.</summary>
    private const double MsPerDayForCalendar = 86_400_000.0;

    /// <summary>Applies a calendar duration to each moment: months, then days, then time.</summary>
    /// <remarks>
    /// The order is what makes the type worth having. Adding a month to the 31st of January is the
    /// 29th of February; adding thirty-one days is the 3rd of March. Doing the months first and
    /// letting <see cref="DateTime.AddMonths"/> clamp is MATLAB's rule as well as .NET's.
    /// </remarks>
    private static JgsValue CalendarShift(JgsValue moment, JgsValue span, int sign)
    {
        JgsTimeTag tag = moment.TimeTag!;
        double[] source = TimeMs(moment);
        JgsStructArray parts = span.AsStructArray;
        int length = System.Math.Max(source.Length, parts.Length);
        var values = new double[length];

        for (int i = 0; i < length; i++)
        {
            double ms = source.Length == 1 ? source[0] : source[i];
            (double months, double days, double millis) =
                ReadCalendar(parts, parts.Length == 1 ? 0 : i);
            if (double.IsNaN(ms) || double.IsNaN(months) || double.IsNaN(days) || double.IsNaN(millis))
            {
                values[i] = double.NaN;
                continue;
            }

            if (double.IsInfinity(ms))
            {
                values[i] = ms; // an infinite moment stays where it is (open item 356, ADR 0392; probe p9d4 q43)
                continue;
            }

            // Read where .NET holds the year, the months and days taken in whole four-hundred-year cycles first,
            // and moved back by those cycles: datetime(1e7, 1, 1) + calyears(5) is the year 10000005 (open item
            // 366, ADR 0402; probe p10b6), where the wall clock of a year past 9999 was read as no year at all.
            DateTime at = JgsTime.WallClock(ms, tag, out double cycles);
            int home = at.Year is < 1200 or > 6000 ? (int)System.Math.Floor((at.Year - 2000) / 400.0) : 0; // a zone's rules are read in the real year where .NET holds it
            at = at.AddYears(-400 * home);
            cycles += home;
            double shiftMonths = sign * System.Math.Truncate(months);
            double monthCycles = System.Math.Truncate(shiftMonths / 4800);
            double shiftDays = sign * days;
            double dayCycles = System.Math.Truncate(shiftDays / 146097);
            at = at.AddMonths((int)(shiftMonths - (4800 * monthCycles)));
            at = at.AddDays(shiftDays - (146097 * dayCycles));
            values[i] = JgsTime.FromWallClock(at, tag, cycles + monthCycles + dayCycles) + (sign * millis);
        }

        return TimeLike(source.Length >= parts.Length ? moment : JgsValue.Number(0), values, tag);
    }

    /// <summary>Maps every element of a calendar duration through <paramref name="map"/>.</summary>
    private static JgsValue CalendarMap(
        JgsValue value, Func<(double Months, double Days, double Millis), int, (double, double, double)> map)
    {
        JgsStructArray parts = value.AsStructArray;
        var elements = new Dictionary<string, JgsValue>[parts.Length];
        for (int i = 0; i < elements.Length; i++)
        {
            (double months, double days, double millis) = map(ReadCalendar(parts, i), i);
            elements[i] = CalendarElement(months, days, millis);
        }

        return CalendarValue(elements, value);
    }

    /// <summary>Pairs two calendar durations elementwise, broadcasting a scalar over an array.</summary>
    private static JgsValue CalendarZip(
        JgsValue left, JgsValue right,
        Func<(double Months, double Days, double Millis), (double Months, double Days, double Millis),
            (double, double, double)> combine)
    {
        JgsStructArray a = left.AsStructArray;
        JgsStructArray b = right.AsStructArray;
        int length = System.Math.Max(a.Length, b.Length);
        var elements = new Dictionary<string, JgsValue>[length];
        for (int i = 0; i < length; i++)
        {
            (double months, double days, double millis) = combine(
                ReadCalendar(a, a.Length == 1 ? 0 : i),
                ReadCalendar(b, b.Length == 1 ? 0 : i));
            elements[i] = CalendarElement(months, days, millis);
        }

        return CalendarValue(elements, a.Length >= b.Length ? left : right,
            CalendarFormatUnion(left.TimeTag?.Format ?? "ymdt", right.TimeTag?.Format ?? "ymdt"));
    }

    /// <summary>How one calendar duration writes itself, in MATLAB's own composition.</summary>
    internal static string FormatCalendar(double months, double days, double millis, string format = "ymdt")
    {
        if (double.IsNaN(months) || double.IsNaN(days) || double.IsNaN(millis))
        {
            return "NaN";
        }

        if (JgsRunningDialect.ThreadIsMatlab)
        {
            return FormatCalendarMatlab(months, days, millis, format);
        }

        var parts = new List<string>(4);
        double years = System.Math.Truncate(months / 12);
        double leftoverMonths = months - (years * 12);
        if (years != 0)
        {
            parts.Add(years.ToString("0.####", CultureInfo.InvariantCulture) + "y");
        }

        if (leftoverMonths != 0)
        {
            parts.Add(leftoverMonths.ToString("0.####", CultureInfo.InvariantCulture) + "mo");
        }

        if (days != 0)
        {
            parts.Add(days.ToString("0.####", CultureInfo.InvariantCulture) + "d");
        }

        if (millis != 0)
        {
            parts.Add(JgsTime.Format(millis, JgsTime.DurationTag()));
        }

        return parts.Count == 0 ? "0d" : string.Join(" ", parts);
    }

    /// <summary>
    /// A calendar duration as R2025b writes it (open item 342, ADR 0375, probes p7e3 and p7e5): the
    /// units its format names, each a count truncated toward zero with the rest carried to the next
    /// (years, quarters, months; weeks, days), a unit with a zero count left out; a time of day as
    /// <c>4h 5m 6s</c>, all three written when there is any time, the hours whole, the seconds to five
    /// significant digits as <c>%.5g</c> writes them; nothing at all is <c>0d</c>.
    /// </summary>
    private static string FormatCalendarMatlab(double months, double days, double millis, string format)
    {
        if (InfiniteCalendarText(months, days, millis) is { } infinite)
        {
            return infinite; // open item 347, ADR 0384
        }

        var parts = new List<string>(6);
        void Count(double count, string unit)
        {
            if (count != 0)
            {
                parts.Add(count.ToString("0.####", CultureInfo.InvariantCulture) + unit);
            }
        }

        double leftMonths = months;
        if (format.Contains('y', StringComparison.Ordinal))
        {
            double years = System.Math.Truncate(leftMonths / 12);
            leftMonths -= years * 12;
            Count(years, "y");
        }

        if (format.Contains('q', StringComparison.Ordinal))
        {
            double quarters = System.Math.Truncate(leftMonths / 3);
            leftMonths -= quarters * 3;
            Count(quarters, "q");
        }

        Count(leftMonths, "mo");
        double leftDays = days;
        if (format.Contains('w', StringComparison.Ordinal))
        {
            double weeks = System.Math.Truncate(leftDays / 7);
            leftDays -= weeks * 7;
            Count(weeks, "w");
        }

        Count(leftDays, "d");
        if (millis != 0)
        {
            double totalSeconds = millis / JgsTime.MsPerSecond;
            long hours = (long)System.Math.Truncate(totalSeconds / 3600);
            double rest = totalSeconds - (hours * 3600.0);
            long minutes = (long)System.Math.Truncate(rest / 60);
            double seconds = rest - (minutes * 60.0);
            string secondText = seconds.ToString("G5", CultureInfo.InvariantCulture).Replace('E', 'e');
            parts.Add($"{hours}h {minutes}m {secondText}s");
        }

        return parts.Count == 0 ? "0d" : string.Join(" ", parts);
    }
}
