using System.Globalization;

namespace JGraph.Scripting.Jgs;

/// <summary>Which of MATLAB's time types an array is carrying (M64, widened in M82).</summary>
internal enum JgsTimeKind : byte
{
    /// <summary>A point in time: <c>datetime</c>.</summary>
    Datetime,

    /// <summary>A signed length of time: <c>duration</c>.</summary>
    Duration,

    /// <summary>
    /// A length of time counted in calendar units: <c>calendarDuration</c> (M82). Unlike the other
    /// two this is not a count of milliseconds — a month has no fixed length — so it is the one kind
    /// whose storage is a struct array rather than a numeric one.
    /// </summary>
    CalendarDuration,
}

/// <summary>
/// What a time-tagged array remembers about itself: which of the two types it is, the format it
/// displays in, and — for a datetime — the zone it was read in.
/// </summary>
/// <remarks>
/// One record rather than three fields on <see cref="JgsValue"/>, because the three always travel
/// together: every path that carries the tag across a copy carries all of it or none, and a record
/// makes that impossible to get half-right.
/// </remarks>
/// <param name="Kind">Datetime or duration.</param>
/// <param name="Format">The display format, in MATLAB's own tokens.</param>
/// <param name="TimeZone">The zone name for a zoned datetime, or null for an unzoned one.</param>
/// <param name="FormatSet">Whether a script gave the format (<c>d.Format = …</c>, <c>'Format'</c> to the
/// constructor), which R2025b keeps through a write and a concatenation; a default one is worked out
/// again from the moments (open item 66).</param>
internal sealed record JgsTimeTag(JgsTimeKind Kind, string Format, string? TimeZone = null, bool FormatSet = false);

/// <summary>
/// The arithmetic, formatting and parsing behind <c>datetime</c> and <c>duration</c> (M64).
/// </summary>
/// <remarks>
/// <para>
/// <b>Storage is milliseconds, and the epoch is 1899-12-30.</b> A datetime is the number of
/// milliseconds since that instant; a duration is a signed count of milliseconds. Two consequences
/// pay for the choice. Whole milliseconds are exact in a double out to about 285,000 years, so
/// <c>seconds(1) + seconds(2) == seconds(3)</c> holds — which it does not if a duration is stored in
/// days, where the three sixteenths of a millisecond that fall off the end of the division make the
/// comparison false. And the epoch is the one <see cref="JGraph.Core.Model.DateTimeAxis"/> already
/// uses, so a datetime reaches the graphics pipeline by a single divide and reaches
/// <c>datenum</c> by a divide and an addition.
/// </para>
/// <para>
/// Nothing here knows about <see cref="JgsValue"/>'s shape or storage: a time value is an ordinary
/// numeric array wearing a <see cref="JgsTimeTag"/>, so indexing, growth, reshaping, masks and
/// concatenation are the array machinery that was already there, and only meaning is added.
/// </para>
/// </remarks>
internal static class JgsTime
{
    /// <summary>Milliseconds in a day — the divisor between this storage and an axis value.</summary>
    public const double MsPerDay = 86_400_000.0;

    /// <summary>Milliseconds in an hour.</summary>
    public const double MsPerHour = 3_600_000.0;

    /// <summary>Milliseconds in a minute.</summary>
    public const double MsPerMinute = 60_000.0;

    /// <summary>Milliseconds in a second.</summary>
    public const double MsPerSecond = 1000.0;

    /// <summary>
    /// The days MATLAB's serial date number counts before this epoch, so
    /// <c>datenum(1970, 1, 1) == 719529</c> here as it does there.
    /// </summary>
    public const double DatenumOffset = 693960.0;

    /// <summary>The instant milliseconds are counted from: the OLE automation epoch.</summary>
    public static readonly DateTime Epoch = new(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified);

    /// <summary>The milliseconds from this epoch to 1970-01-01, where R2025b's posix time starts.</summary>
    private const double PosixEpochMs = 25569 * MsPerDay;

    /// <summary>How far from 1970 R2025b starts writing a moment as its year and era alone: 2^52 ms (probe p10b6).</summary>
    private const double YearOnlyMs = 4503599627370496.0;

    /// <summary>MATLAB's default datetime display when a value has a time of day.</summary>
    public const string DefaultDatetimeFormat = "dd-MMM-uuuu HH:mm:ss";

    /// <summary>MATLAB's default datetime display when every value falls on midnight.</summary>
    public const string DateOnlyFormat = "dd-MMM-uuuu";

    /// <summary>MATLAB's default duration display.</summary>
    public const string DefaultDurationFormat = "hh:mm:ss";

    /// <summary>The missing datetime, <c>NaT</c> — and, in a duration, the missing length.</summary>
    public const double NotATime = double.NaN;

    // --- Conversion --------------------------------------------------------------------------

    /// <summary>The instant <paramref name="ms"/> stands for.</summary>
    /// <remarks>
    /// The rounding is to whole <em>ticks</em>, not to whole milliseconds: a hundred nanoseconds is
    /// the finest thing a <see cref="DateTime"/> can hold, and the storage carries the fraction to
    /// meet it. What used to lose sub-millisecond precision was never this conversion but the readers
    /// past it, which asked a <see cref="DateTime"/> for its whole-number <c>Millisecond</c> (M82).
    /// <para>
    /// The whole milliseconds and the fraction are turned into ticks apart: a moment near year 9999 is
    /// about 2.5e14 milliseconds, ten thousand times that is past where a double holds every tick, and
    /// the product lost thirteen microseconds of a whole second (open item 66).
    /// </para>
    /// </remarks>
    public static DateTime ToDateTime(double ms)
    {
        double whole = System.Math.Floor(ms);
        return Epoch.AddTicks(((long)whole * TimeSpan.TicksPerMillisecond)
            + (long)System.Math.Round((ms - whole) * TimeSpan.TicksPerMillisecond));
    }

    /// <summary>The storage value for <paramref name="moment"/>.</summary>
    public static double FromDateTime(DateTime moment) =>
        (moment - Epoch).Ticks / (double)TimeSpan.TicksPerMillisecond;

    /// <summary>
    /// The seconds-and-fraction a moment is at, to the finest resolution it holds.
    /// </summary>
    /// <remarks>
    /// <c>at.Second + at.Millisecond / 1000.0</c> is what <c>second</c>, <c>hms</c> and
    /// <c>datevec</c> used to compute, and <c>Millisecond</c> is a whole number — so a moment a
    /// half-millisecond past the second answered as though it were on it. Reading the tick remainder
    /// instead keeps everything the storage has (M82).
    /// </remarks>
    public static double SecondsOf(DateTime moment) =>
        (moment.Ticks % TimeSpan.TicksPerMinute) / (double)TimeSpan.TicksPerSecond;

    // --- Time zones (M82) ------------------------------------------------------------------------
    //
    // A zoned datetime stores milliseconds since the epoch **in UTC**, and the zone is a lens applied
    // on the way out. That is the only representation in which subtraction, comparison and sorting are
    // right without every operator learning about zones — the same one-choke-point move as M63's
    // string demotion and M64's PrepStrip. An unzoned datetime stores wall-clock, exactly as before,
    // so nothing that never mentions a zone changes at all.

    /// <summary>Resolved zones, by the name a script wrote. Lookup is not cheap and names repeat.</summary>
    /// <remarks>
    /// Ordinal since open item 209: R2025b tells <c>GMT</c> (UTC) from <c>gmt</c> (+00:00) and reads
    /// <c>Etc/GMT-2</c> but not <c>etc/gmt-2</c>.
    /// </remarks>
    private static readonly Dictionary<string, TimeZoneInfo> ResolvedZones = new(StringComparer.Ordinal);

    /// <summary>
    /// The exact offset of each fixed-offset zone made here. .NET's custom zones hold whole minutes
    /// within fourteen hours, and R2025b's fixed offsets reach 23:59:59 to the second, so the zone
    /// object carries the offset cut to that and this table carries the true one (open item 209).
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TimeZoneInfo, StrongBoxOffset> FixedOffsets = new();

    /// <summary>A boxed offset, the value type <see cref="FixedOffsets"/> needs.</summary>
    private sealed class StrongBoxOffset(TimeSpan value)
    {
        public TimeSpan Value { get; } = value;
    }

    /// <summary>
    /// The zone <paramref name="name"/> names, or false when nothing does.
    /// </summary>
    /// <remarks>
    /// Accepted: <c>'local'</c>, every spelling of UTC or of a fixed offset that R2025b reads
    /// (<see cref="JgsTimeZones.Read"/>), and an IANA or Windows zone id — .NET 8 resolves both on
    /// Windows. The name is not trimmed: R2025b refuses a zone with a space before or after it. An
    /// unrecognised name is refused by the caller rather than accepted and ignored, which is what it
    /// was until M82 and is the worse of the two failures: a script asking for a zone this build
    /// cannot find should be told so, not quietly given wall-clock arithmetic.
    /// </remarks>
    public static bool TryResolveZone(string name, out TimeZoneInfo zone)
    {
        lock (ResolvedZones)
        {
            if (ResolvedZones.TryGetValue(name, out TimeZoneInfo? cached))
            {
                zone = cached;
                return true;
            }
        }

        TimeZoneInfo? found = null;
        if (string.Equals(name, "local", StringComparison.OrdinalIgnoreCase))
        {
            found = TimeZoneInfo.Local;
        }
        else
        {
            switch (JgsTimeZones.Read(name, out string canonical, out TimeSpan offset, out _))
            {
                case ZoneReading.Fixed when canonical == "UTC":
                    found = TimeZoneInfo.Utc;
                    break;
                case ZoneReading.Fixed:
                    found = FixedZone(canonical, offset);
                    break;
                case ZoneReading.NotFixed:
                    try
                    {
                        found = TimeZoneInfo.FindSystemTimeZoneById(name);
                    }
                    catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
                    {
                        found = null;
                    }

                    break;
            }
        }

        if (found is null)
        {
            zone = TimeZoneInfo.Utc;
            return false;
        }

        lock (ResolvedZones)
        {
            ResolvedZones[name] = found;
        }

        zone = found;
        return true;
    }

    /// <summary>
    /// A zone with no daylight saving at <paramref name="offset"/>, named as R2025b names it.
    /// </summary>
    private static TimeZoneInfo FixedZone(string name, TimeSpan offset)
    {
        // Whole minutes within fourteen hours is all .NET will build; the true offset rides beside.
        long minutes = (long)offset.TotalMinutes;
        var held = TimeSpan.FromMinutes(System.Math.Clamp(minutes, -14 * 60, 14 * 60));
        TimeZoneInfo zone = TimeZoneInfo.CreateCustomTimeZone(name, held, name, name);
        FixedOffsets.AddOrUpdate(zone, new StrongBoxOffset(offset));
        return zone;
    }

    /// <summary>The offset from UTC of <paramref name="zone"/> at <paramref name="moment"/>, to the second for a fixed one.</summary>
    private static TimeSpan UtcOffset(TimeZoneInfo zone, DateTime moment) =>
        FixedOffsets.TryGetValue(zone, out StrongBoxOffset? exact) ? exact.Value : zone.GetUtcOffset(moment);

    /// <summary>The zone a tag names, or null for an unzoned value.</summary>
    public static TimeZoneInfo? ZoneOf(JgsTimeTag? tag) =>
        tag?.TimeZone is { Length: > 0 } name && TryResolveZone(name, out TimeZoneInfo zone) ? zone : null;

    /// <summary>The offset from UTC at a stored instant, for a zoned value.</summary>
    public static TimeSpan OffsetAt(double ms, TimeZoneInfo zone) =>
        UtcOffset(zone, DateTime.SpecifyKind(ToDateTime(WithinNetRange(ms)), DateTimeKind.Utc));

    /// <summary>
    /// A moment moved by whole four-hundred-year cycles into the years .NET holds, for a zone's
    /// offset at a year before 1 or past 9999, which the calendar repeats (open item 342, ADR 0375:
    /// <c>datetime(-5, 3, 1, 'TimeZone', 'UTC')</c> was refused as un-representable).
    /// </summary>
    private static double WithinNetRange(double ms)
    {
        double earliest = (DateTime.MinValue - Epoch).TotalMilliseconds + MsPerDay;
        double latest = (DateTime.MaxValue - Epoch).TotalMilliseconds - MsPerDay;
        if (ms >= earliest && ms <= latest)
        {
            return ms;
        }

        if (!double.IsFinite(ms))
        {
            return 0; // an infinite moment has no offset of its own; any reading leaves it infinite (open item 356)
        }

        return MovedHome(ms, CyclesOutOfRange(ms)); // in one step, a year of 1e10 included (open item 366, ADR 0402)
    }

    /// <summary>
    /// How many four-hundred-year cycles a moment lies past the years .NET holds: 0 inside them, otherwise the
    /// whole number of cycles that moves it to the years 2000 to 2399, found by an exact remainder rather than a
    /// walk, so that a year of 1e10 or 1e297 is read at once (open item 366, ADR 0402; it was clamped to four
    /// million years, which a walk could still afford).
    /// </summary>
    private static double CyclesOutOfRange(double ms)
    {
        double earliest = (DateTime.MinValue - Epoch).TotalMilliseconds + MsPerDay;
        double latest = (DateTime.MaxValue - Epoch).TotalMilliseconds - MsPerDay;
        if (!double.IsFinite(ms) || (ms >= earliest && ms <= latest))
        {
            return 0;
        }

        double home = (new DateTime(2000, 1, 1) - Epoch).TotalMilliseconds;
        double rest = (ms - home) % CycleMs;
        if (rest < 0)
        {
            rest += CycleMs;
        }

        return Math.Round((ms - (home + rest)) / CycleMs);
    }

    /// <summary>A moment moved by <see cref="CyclesOutOfRange"/> cycles: its wall clock in the years .NET holds.</summary>
    private static double MovedHome(double ms, double cycles)
    {
        if (cycles == 0)
        {
            return ms;
        }

        double home = (new DateTime(2000, 1, 1) - Epoch).TotalMilliseconds;
        double rest = (ms - home) % CycleMs;
        return home + (rest < 0 ? rest + CycleMs : rest);
    }

    /// <summary>
    /// The wall-clock moment a stored value reads as in its own zone — the lens every calendar
    /// reader looks through.
    /// </summary>
    /// <remarks>
    /// An unzoned value is its own wall clock and takes the same path it always did, which is what
    /// makes this safe to put in front of every accessor.
    /// </remarks>
    public static DateTime WallClock(double ms, JgsTimeTag? tag)
    {
        if (ZoneOf(tag) is not { } zone)
        {
            return ToDateTime(ms);
        }

        return ToDateTime(ms) + OffsetAt(ms, zone);
    }

    /// <summary>The milliseconds in four hundred Gregorian years, after which the calendar repeats.</summary>
    private const double CycleMs = 146097 * MsPerDay;

    /// <summary>
    /// The wall clock of a moment .NET may have no <see cref="DateTime"/> for (year 0, year 10000 and
    /// beyond): read <paramref name="cycles"/> whole four-hundred-year cycles back, so that its month,
    /// day, weekday, week and time of day are the moment's own and its year is
    /// <c>Year + 400 * cycles</c> (open item 66). A moment .NET can hold is read where it is.
    /// </summary>
    public static DateTime WallClock(double ms, JgsTimeTag? tag, out double cycles)
    {
        cycles = 0;
        if (!double.IsFinite(ms))
        {
            return DateTime.MinValue; // an infinite moment has no wall clock; its readers answer for it (open item 356)
        }

        // The cycles counted as a double and found in one step: a year of 1e10 has more of them than an int
        // holds, and a walk never reached it (open item 366, ADR 0402).
        cycles = CyclesOutOfRange(ms);
        return WallClock(MovedHome(ms, cycles), tag);
    }

    /// <summary>The year of a wall clock read <paramref name="cycles"/> cycles back.</summary>
    public static double YearOf(DateTime wall, double cycles) => wall.Year + (400 * cycles);

    /// <summary>
    /// The year of a moment, as a number of any size: a year past two billion has more cycles than an
    /// <see cref="int"/> counts (open item 366, ADR 0402: <c>year(datetime(1e10, 1, 1))</c> is 1e10). An infinite
    /// moment's year is its infinity.
    /// </summary>
    public static double YearNumber(double ms, JgsTimeTag? tag)
    {
        if (!double.IsFinite(ms))
        {
            return ms;
        }

        double moved = CyclesOutOfRange(ms);
        DateTime wall = WallClock(MovedHome(ms, moved), tag);

        // A moment a double can only hold to within its spacing there (8 s at the year 2^31) that rounded to
        // the last instant of a year is the first of the next: datetime(2147483647, 1, 1) is the year 2147483647,
        // which R2025b's wider storage holds exactly (open item 366, ADR 0402; probe p10b5 y14).
        double spacing = System.Math.Min(System.Math.BitIncrement(System.Math.Abs(ms)) - System.Math.Abs(ms), MsPerDay);
        int year = wall.Year < 9999 && wall.AddMilliseconds(spacing).Year != wall.Year ? wall.Year + 1 : wall.Year;
        return year + (400 * moved);
    }

    /// <summary>The storage of a wall clock read <paramref name="cycles"/> cycles back, moved home.</summary>
    public static double FromWallClock(DateTime wall, JgsTimeTag? tag, double cycles) =>
        FromWallClock(wall, tag) + (cycles * CycleMs);

    /// <summary>The storage value for a wall-clock moment read in <paramref name="tag"/>'s zone.</summary>
    /// <remarks>
    /// The inverse of <see cref="WallClock(double, JgsTimeTag?)"/>, and the asymmetry is real: the offset that applies is
    /// the one for the <em>local</em> reading, which is what <see cref="TimeZoneInfo.GetUtcOffset(DateTime)"/>
    /// answers for a moment of unspecified kind. An hour that a spring-forward skipped has no reading,
    /// and .NET resolves it the way MATLAB does — to the moment the clock jumped to.
    /// </remarks>
    public static double FromWallClock(DateTime wall, JgsTimeTag? tag)
    {
        if (ZoneOf(tag) is not { } zone)
        {
            return FromDateTime(wall);
        }

        DateTime unspecified = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        return FromDateTime(wall) - UtcOffset(zone, unspecified).TotalMilliseconds;
    }

    /// <summary>The storage a wall-clock reading in <paramref name="zone"/> stands for.</summary>
    public static double ToUtc(double wallMs, TimeZoneInfo zone) =>
        wallMs - UtcOffset(zone, DateTime.SpecifyKind(ToDateTime(WithinNetRange(wallMs)), DateTimeKind.Unspecified))
            .TotalMilliseconds;

    /// <summary>The storage value for a year/month/day and an optional time of day.</summary>
    /// <remarks>
    /// Months and days past the end of their range roll over, which is MATLAB's own behaviour and the
    /// reason <c>datetime(2024, 13, 1)</c> is January 2025 rather than an error. Building from
    /// January the 1st and adding is what gives that for free.
    /// </remarks>
    public static double FromComponents(double year, double month, double day, double hour, double minute, double second)
    {
        if (double.IsNaN(year) || double.IsNaN(month) || double.IsNaN(day)
            || double.IsNaN(hour) || double.IsNaN(minute) || double.IsNaN(second))
        {
            return NotATime;
        }

        // An infinite component makes an infinite moment in MATLAB code, of its sign; two of opposite signs NaT
        // (open item 356, ADR 0392; probe p9d2 d1 to d34, p9d4 q23), where the year was clamped here.
        if (JgsRunningDialect.ThreadIsMatlab && (double.IsInfinity(year) || double.IsInfinity(month) || double.IsInfinity(day)
            || double.IsInfinity(hour) || double.IsInfinity(minute) || double.IsInfinity(second)))
        {
            double[] parts = [year, month, day, hour, minute, second];
            bool up = parts.Any(double.IsPositiveInfinity), down = parts.Any(double.IsNegativeInfinity);
            return up && down ? NotATime : up ? double.PositiveInfinity : double.NegativeInfinity;
        }

        // A year .NET has no DateTime for — 0, which a date picker's lower limit is, or 10000 and
        // beyond — is built four hundred years on or back, which the Gregorian calendar repeats
        // exactly, and moved by that many days (U9).
        double whole = System.Math.Floor(year);
        if (JgsRunningDialect.ThreadIsMatlab && (whole < 1 || whole > 9999 || month < 1 || month > 13))
        {
            return FromAnyComponents(whole, month, day, hour, minute, second);
        }

        whole = System.Math.Clamp(whole, -4000000, 4000000);
        int blocks = 0;
        while (whole < 1)
        {
            whole += 400;
            blocks++;
        }

        while (whole > 9999)
        {
            whole -= 400;
            blocks--;
        }

        var start = new DateTime((int)whole, 1, 1);
        double ms = FromDateTime(start.AddMonths((int)month - 1)) - (blocks * 146097 * MsPerDay);
        return ms
            + ((day - 1) * MsPerDay)
            + (hour * MsPerHour)
            + (minute * MsPerMinute)
            + (second * MsPerSecond);
    }

    /// <summary>
    /// <see cref="FromComponents"/> for a year .NET has no <see cref="DateTime"/> for, or a month past its
    /// range, in MATLAB code: whole years of months fold into the year, and the year is built in the years
    /// 2000 to 2399 and moved by its four-hundred-year cycles in one step, so that <c>datetime(1e10, 1, 1)</c>
    /// is the year 1e10 (and <c>datetime(1e298, 1, 1)</c> the infinity its milliseconds overflow to) where the
    /// year was clamped to four million and a month past 120000 refused (open item 366, ADR 0402; probe p10b5).
    /// </summary>
    private static double FromAnyComponents(double whole, double month, double day, double hour, double minute, double second)
    {
        double months = System.Math.Truncate(month) - 1;
        double carried = System.Math.Floor(months / 12);
        whole += carried;
        months -= 12 * carried;
        double rest = whole % 400;
        double home = 2000 + (rest < 0 ? rest + 400 : rest);
        double cycles = (whole - home) / 400;
        double ms = FromDateTime(new DateTime((int)home, 1, 1).AddMonths((int)months)) + (cycles * CycleMs);
        return ms
            + ((day - 1) * MsPerDay)
            + (hour * MsPerHour)
            + (minute * MsPerMinute)
            + (second * MsPerSecond);
    }

    /// <summary>The axis value (OLE automation date) for a datetime's storage.</summary>
    public static double ToAxisValue(double ms) => ms / MsPerDay;

    /// <summary>The MATLAB serial date number for a datetime's storage.</summary>
    public static double ToDatenum(double ms) => (ms / MsPerDay) + DatenumOffset;

    /// <summary>The storage for a MATLAB serial date number.</summary>
    public static double FromDatenum(double serial) => (serial - DatenumOffset) * MsPerDay;

    // --- Formatting --------------------------------------------------------------------------

    /// <summary>Renders one storage value through its tag's own format.</summary>
    public static string Format(double ms, JgsTimeTag tag, CultureInfo? culture = null) =>
        tag.Kind == JgsTimeKind.Datetime ? FormatDatetime(ms, tag, culture) : FormatDuration(ms, tag.Format);

    private static string FormatDatetime(double ms, JgsTimeTag tag, CultureInfo? culture = null)
    {
        if (double.IsNaN(ms))
        {
            return "NaT";
        }

        // An infinite moment writes Inf or -Inf, as R2025b's does (open item 356, ADR 0392); the walk below
        // never ended on one.
        if (double.IsInfinity(ms))
        {
            return ms > 0 ? "Inf" : "-Inf";
        }

        // A moment before year 1, which the lower limit of a date picker is (R2025b reads it as
        // 01-Jan-0000; U9): .NET counts from year 1, so the moment is read four hundred years on,
        // which the Gregorian calendar repeats exactly, and the year is written back.
        // A day's margin at either end: at this magnitude a double cannot tell the last tick of
        // year 9999 from the first of 10000.
        // R2025b writes a moment more than 2^52 ms from 1970 as its year and era alone, whatever the format:
        // 262143 CE, 1000000 BCE, 1.0000e+10 CE (open item 366, ADR 0402; probe p10b5, p10b6).
        if (JgsRunningDialect.ThreadIsMatlab && System.Math.Abs(ms - PosixEpochMs) >= YearOnlyMs)
        {
            double whole = YearNumber(ms, tag);
            double size = System.Math.Abs(whole);
            string written = size < 1e10
                ? size.ToString("F0", CultureInfo.InvariantCulture)
                : size.ToString("0.0000e+00", CultureInfo.InvariantCulture);
            return written + (whole >= 1 ? " CE" : " BCE");
        }

        double cycles = CyclesOutOfRange(ms);
        int centuriesOn = (int)System.Math.Clamp(-4 * cycles, int.MinValue / 2, int.MaxValue / 2);
        ms = MovedHome(ms, cycles);

        // The wall clock in the value's own zone, which for an unzoned value is the stored moment
        // itself. Only the reading moves; the storage stays the instant (M82).
        DateTime moment = WallClock(ms, tag);
        int year = moment.Year - (100 * centuriesOn); // the moment's own year, 0 and before included (open item 342, ADR 0375)
        string net = ToNetFormat(WithNameTokens(WithZoneTokens(tag.Format, ms, tag), moment, culture ?? CultureInfo.InvariantCulture, year));

        // One letter alone is a standard format to .NET ('d' its short date); '%' makes it the
        // custom field it is in MATLAB's format (open item 316, ADR 0359).
        if (net.Length == 1 && char.IsAsciiLetter(net[0]))
        {
            net = "%" + net;
        }

        string text;
        try
        {
            text = moment.ToString(net, culture ?? CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            text = moment.ToString(ToNetFormat(DefaultDatetimeFormat), CultureInfo.InvariantCulture);
        }

        return text;
    }

    /// <summary>
    /// Replaces MATLAB's zone tokens with the literal text they stand for, before .NET sees the format.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The letters cannot be handed to .NET (its <c>zzz</c>), because the moment being formatted is a
    /// wall clock of unspecified kind and .NET would answer with the offset of the machine rather
    /// than of the zone the value carries. Each run of one letter is one field, as R2025b reads it
    /// (open item 209, probe209): <c>x</c> to <c>xxxxx</c> and <c>X</c> to <c>XXXXX</c> are ICU's
    /// ISO 8601 forms (<c>+02</c>, <c>+0200</c>, <c>+02:00</c>, then with seconds when there are
    /// some; the X forms print <c>Z</c> for zero) and six or more print nothing; <c>Z</c> to
    /// <c>ZZZ</c> is <c>+0200</c> with seconds when there are some, <c>ZZZZ</c> and six or more are
    /// <c>UTC+02:00</c>, <c>ZZZZZ</c> is <c>XXXXX</c>; <c>z</c> is <c>UTC</c> for the UTC zone,
    /// <c>GMT</c> for a zero fixed offset and <c>UTC+2</c> (<c>UTC-5:30</c>) for another, and the
    /// zone's name for a named zone, whose abbreviation this build does not have.
    /// </para>
    /// <para>
    /// An unzoned value prints a star for each letter, as R2025b's does. Quoted text is literal and
    /// is copied through untouched.
    /// </para>
    /// </remarks>
    private static string WithZoneTokens(string format, double ms, JgsTimeTag tag)
    {
        if (format.IndexOfAny(['Z', 'z', 'x', 'X']) < 0)
        {
            return format;
        }

        TimeZoneInfo? zone = ZoneOf(tag);
        TimeSpan at = zone is null ? TimeSpan.Zero : OffsetAt(ms, zone);
        string name = tag.TimeZone ?? string.Empty;
        bool isFixed = zone is not null && name != "UTC" && JgsTimeZones.TryOffsetOf(name, out _);
        var built = new System.Text.StringBuilder(format.Length + 8);
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i];
            if (c == '\'')
            {
                int close = format.IndexOf('\'', i + 1);
                int end = close < 0 ? format.Length : close + 1;
                built.Append(format, i, end - i);
                i = end;
                continue;
            }

            int run = 1;
            while (i + run < format.Length && format[i + run] == c)
            {
                run++;
            }

            i += run;
            if (c is not ('Z' or 'z' or 'x' or 'X'))
            {
                built.Append(c, run);
                continue;
            }

            string text;
            if (zone is null)
            {
                text = new string('*', run);
            }
            else
            {
                text = c switch
                {
                    'x' or 'X' => run switch
                    {
                        1 => JgsTimeZones.Iso(at, 0, 1, colons: false, utcZ: c == 'X'),
                        2 => JgsTimeZones.Iso(at, 1, 1, colons: false, utcZ: c == 'X'),
                        3 => JgsTimeZones.Iso(at, 1, 1, colons: true, utcZ: c == 'X'),
                        4 => JgsTimeZones.Iso(at, 1, 2, colons: false, utcZ: c == 'X'),
                        5 => JgsTimeZones.Iso(at, 1, 2, colons: true, utcZ: c == 'X'),
                        _ => string.Empty,
                    },
                    'Z' => run switch
                    {
                        <= 3 => JgsTimeZones.Iso(at, 1, 2, colons: false, utcZ: false),
                        5 => JgsTimeZones.Iso(at, 1, 2, colons: true, utcZ: true),
                        _ => JgsTimeZones.LongGmt(at),
                    },
                    _ => name == "UTC" ? "UTC" : isFixed ? JgsTimeZones.ShortGmt(at) : NamedZoneLetters(name, zone, ms, at),
                };
            }

            if (text.Length > 0)
            {
                built.Append('\'').Append(text).Append('\'');
            }
        }

        return built.ToString();
    }

    /// <summary>
    /// Replaces the month, weekday and AM/PM fields with the text R2025b prints for them, quoted,
    /// before .NET sees the format (open item 316, ADR 0359).
    /// </summary>
    /// <remarks>
    /// <c>y</c> and <c>u</c> alone are the whole year (.NET's <c>y</c> is the year mod 100);
    /// <c>M</c> is the month's number unpadded and six or more <c>M</c> it zero-padded to the run;
    /// <c>e</c> and <c>ee</c> are the weekday's number counted from Sunday as 1, in every locale
    /// (probe_tok). <c>MMM</c>, <c>MMMM</c>, <c>MMMMM</c>, <c>eee</c>, <c>eeee</c>, <c>eeeee</c>
    /// and <c>a</c> are the recorded names (<see cref="JgsLocaleNames"/>); a locale the table does
    /// not hold keeps .NET's, and without a locale only the narrow forms are replaced, .NET's
    /// invariant names being R2025b's en_US ones. <c>MM</c> stays .NET's. Quoted text is literal.
    /// </remarks>
    private static string WithNameTokens(string format, DateTime moment, CultureInfo culture, int year)
    {
        bool matlab = JgsRunningDialect.ThreadIsMatlab;
        if (format.IndexOfAny(['M', 'e', 'a', 'y', 'u']) < 0 && !(matlab && format.IndexOfAny(['G', 'Q', 'D', 'W']) >= 0))
        {
            return format;
        }

        bool invariant = culture.Name.Length == 0;
        JgsLocaleNames.Names? names = null;
        bool looked = false;
        System.Text.StringBuilder? built = null;
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i];
            if (c == '\'')
            {
                int close = format.IndexOf('\'', i + 1);
                int end = close < 0 ? format.Length : close + 1;
                built?.Append(format, i, end - i);
                i = end;
                continue;
            }

            int run = 1;
            while (i + run < format.Length && format[i + run] == c)
            {
                run++;
            }

            string? text = null;
            if (c is 'y' or 'u')
            {
                text = YearToken(c, run, year); // .NET's 'y' is the year mod 100, and it has no year before 1
            }
            else if (matlab && c is 'G' or 'Q' or 'D' or 'W')
            {
                text = c == 'G' && year < 1 ? "BCE" : EraQuarterDayWeek(c, run, moment, invariant || culture.TwoLetterISOLanguageName == "en");
            }
            else if (c is 'M' or 'e' or 'a')
            {
                bool named = (c == 'a' && !invariant) || (c != 'a' && run is 3 or 4 or 5 && (!invariant || run == 5));
                if (named && !looked)
                {
                    names = JgsLocaleNames.For(culture);
                    looked = true;
                }

                int day = (int)moment.DayOfWeek; // Sunday is 0
                text = c switch
                {
                    'M' when run == 1 => moment.Month.ToString(CultureInfo.InvariantCulture),
                    'M' when run >= 6 => moment.Month.ToString(new string('0', run), CultureInfo.InvariantCulture),
                    'M' when named && names is not null => run switch
                    {
                        3 => names.MonthsShort[moment.Month - 1],
                        4 => names.MonthsWide[moment.Month - 1],
                        _ => names.MonthsNarrow[moment.Month - 1],
                    },
                    'e' when run <= 2 => (day + 1).ToString(new string('0', run), CultureInfo.InvariantCulture),
                    'e' when named && names is not null => run switch
                    {
                        3 => names.DaysShort[day],
                        4 => names.DaysWide[day],
                        _ => names.DaysNarrow[day],
                    },
                    'a' when named && names is not null => names.Periods[moment.Hour < 12 ? 0 : 1],
                    _ => null,
                };
            }

            if (text is not null)
            {
                built ??= new System.Text.StringBuilder(format, 0, i, format.Length + 16);
                built.Append('\'').Append(text).Append('\'');
            }
            else
            {
                built?.Append(c, run);
            }

            i += run;
        }

        return built?.ToString() ?? format;
    }

    /// <summary>
    /// A year field as R2025b prints it (open item 342, ADR 0375, probe p7e2 y1 to y62): <c>u</c> is the
    /// signed year (0 is the year before 1, -5 prints <c>-5</c>, <c>uu</c> <c>-05</c>, <c>uuuu</c>
    /// <c>-0005</c>), <c>y</c> the year of the era (year 0 is 1 BCE, -5 is 6 BCE); two letters are the
    /// last two digits, any other count the whole number padded to the run. A year past 9999 is written
    /// whole.
    /// </summary>
    private static string YearToken(char letter, int run, int year)
    {
        int shown = letter == 'y' && year < 1 ? 1 - year : year;
        string sign = shown < 0 ? "-" : string.Empty;
        int magnitude = System.Math.Abs(shown);
        return run == 2
            ? sign + (magnitude % 100).ToString("00", CultureInfo.InvariantCulture)
            : sign + magnitude.ToString(new string('0', System.Math.Min(run, 9)), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The era, quarter, day-of-year and week-of-month fields as R2025b prints them (open item 325,
    /// ADR 0371, probes p6d2, p6d3), which .NET has no letter for: <c>G</c> in any count is <c>CE</c>;
    /// <c>Q</c> and <c>QQ</c> the quarter's number padded, <c>QQQ</c> <c>Q4</c> (in German too),
    /// <c>QQQQ</c> <c>4th quarter</c> in English (null elsewhere, unmeasured), five or more the
    /// number; <c>D</c> the day of the year and <c>W</c> the week of the month counted from the
    /// Sunday on or before the 1st, each padded to the run.
    /// </summary>
    private static string? EraQuarterDayWeek(char letter, int run, DateTime moment, bool english)
    {
        int quarter = ((moment.Month - 1) / 3) + 1;
        string padding = new('0', Math.Min(run, 9));
        return letter switch
        {
            'G' => "CE",
            'Q' when run <= 2 => quarter.ToString(padding, CultureInfo.InvariantCulture),
            'Q' when run == 3 => "Q" + quarter.ToString(CultureInfo.InvariantCulture),
            'Q' when run == 4 => english ? quarter switch { 1 => "1st", 2 => "2nd", 3 => "3rd", _ => "4th" } + " quarter" : null,
            'Q' => quarter.ToString(CultureInfo.InvariantCulture),
            'D' => moment.DayOfYear.ToString(padding, CultureInfo.InvariantCulture),
            _ => (((moment.Day - 1 + (int)new DateTime(moment.Year, moment.Month, 1).DayOfWeek) / 7) + 1).ToString(padding, CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// A named zone's <c>z</c> as R2025b prints it: the 'en' locale's abbreviation for the zone at
    /// that instant (<c>EST</c> or <c>EDT</c>), or, where the locale has none, the offset written
    /// <c>UTC+5:30</c>, and <c>UTC</c> alone at zero (ADR 0350).
    /// </summary>
    private static string NamedZoneLetters(string name, TimeZoneInfo zone, double ms, TimeSpan at)
    {
        bool daylight = zone.IsDaylightSavingTime(DateTime.SpecifyKind(ToDateTime(ms), DateTimeKind.Utc));
        if (JgsTimeZoneNames.Abbreviation(name, daylight) is { } abbreviation)
        {
            return abbreviation;
        }

        return at == TimeSpan.Zero ? "UTC" : JgsTimeZones.ShortGmt(at);
    }

    // --- datestr's own format language (ADR 0152) ------------------------------------------------
    //
    // `datestr` predates `datetime` and reads a different language from it: lower-case mm is the
    // month and upper-case MM the minute, where `datetime`'s tokens — Unicode's, which .NET shares —
    // have it the other way round. Reading one language as the other is how 'yyyy-mm-dd HH:MM:SS'
    // came out as 2026-35-12 14:09:25. There is no translation into .NET's tokens that works: QQ has
    // no counterpart there, and HH means two different hours depending on whether AM/PM appears
    // elsewhere in the format. So the language is walked directly.

    /// <summary>The format string one of <c>datestr</c>'s numbered formats stands for.</summary>
    /// <remarks>
    /// Recorded from R2025b for a moment in the afternoon of the third quarter, which tells every
    /// one of them apart. -1 is the default, which is what an out-of-table number is not.
    /// </remarks>
    public static string? DatestrPattern(int id) => id switch
    {
        -1 or 0 => "dd-mmm-yyyy HH:MM:SS",
        1 => "dd-mmm-yyyy",
        2 => "mm/dd/yy",
        3 => "mmm",
        4 => "m",
        5 => "mm",
        6 => "mm/dd",
        7 => "dd",
        8 => "ddd",
        9 => "d",
        10 => "yyyy",
        11 => "yy",
        12 => "mmmyy",
        13 => "HH:MM:SS",
        14 => "HH:MM:SS PM",
        15 => "HH:MM",
        16 => "HH:MM PM",
        17 => "QQ-yy",
        18 => "QQ",
        19 => "dd/mm",
        20 => "dd/mm/yy",
        21 => "mmm.dd,yyyy HH:MM:SS",
        22 => "mmm.dd,yyyy",
        23 => "mm/dd/yyyy",
        24 => "dd/mm/yyyy",
        25 => "yy/mm/dd",
        26 => "yyyy/mm/dd",
        27 => "QQ-yyyy",
        28 => "mmmyyyy",
        29 => "yyyy-mm-dd",
        30 => "yyyymmddTHHMMSS",
        31 => "yyyy-mm-dd HH:MM:SS",
        _ => null,
    };

    /// <summary>
    /// A moment written in <c>datestr</c>'s format language: <c>yyyy</c>/<c>yy</c> year,
    /// <c>QQ</c> quarter, <c>mmmm</c>/<c>mmm</c>/<c>mm</c>/<c>m</c> month, <c>dddd</c>/<c>ddd</c>
    /// weekday and <c>dd</c>/<c>d</c> day, <c>HH</c> hour, <c>MM</c> minute, <c>SS</c> second,
    /// <c>FFF</c> fraction, and <c>AM</c>/<c>PM</c> the marker. Anything else is written out.
    /// </summary>
    /// <remarks>
    /// <c>HH</c> is the 24-hour clock on its own and the 12-hour clock, right-aligned in two
    /// columns, when the format also carries an AM/PM marker — so <c>'HH:MM PM'</c> is " 2:35 PM"
    /// and <c>'HH:MM'</c> is "14:35". The marker is written upper-case however it was spelled, which
    /// is measured rather than chosen.
    /// </remarks>
    /// <remarks>
    /// <paramref name="year"/> is the moment's own year when <paramref name="moment"/> was read
    /// four hundred years on (a year before 100 or past 9999), and <paramref name="dayZero"/> writes
    /// R2025b's day 0 (open item 342, ADR 0375).
    /// </remarks>
    public static string FormatDatestr(DateTime moment, string format, int? year = null, bool dayZero = false)
    {
        bool twelveHour = HasMeridiem(format);
        var built = new System.Text.StringBuilder(format.Length + 8);
        int i = 0;
        while (i < format.Length)
        {
            if (IsMeridiemAt(format, i))
            {
                built.Append(moment.Hour < 12 ? "AM" : "PM");
                i += 2;
                continue;
            }

            char c = format[i];
            int run = 1;
            while (i + run < format.Length && format[i + run] == c)
            {
                run++;
            }

            i += run;
            switch (c)
            {
                case 'y':
                    // yyyy is the whole year, signed (R2025b's formatdate.m writes mod(year, 10000):
                    // 9999 for the year -1, 2345 for 12345; ADR 0375's divergence); yy its last two
                    // digits of the year's magnitude, as formatdate.m writes them.
                    int shownYear = year ?? moment.Year;
                    built.Append(run >= 4
                        ? (shownYear < 0 ? "-" : string.Empty) + System.Math.Abs(shownYear).ToString(new string('0', run), CultureInfo.InvariantCulture)
                        : (System.Math.Abs(shownYear) % 100).ToString(new string('0', run), CultureInfo.InvariantCulture));
                    break;
                case 'Q' when run >= 2:
                    built.Append('Q').Append(((moment.Month - 1) / 3) + 1);
                    break;
                case 'm':
                    built.Append(MonthToken(moment, run));
                    break;
                case 'd':
                    built.Append(dayZero && run == 2 ? "00" : DayToken(moment, run));
                    break;
                case 'H':
                    built.Append(twelveHour
                        ? HourOfTwelve(moment).ToString(CultureInfo.InvariantCulture).PadLeft(run)
                        : moment.Hour.ToString(new string('0', run), CultureInfo.InvariantCulture));
                    break;
                case 'M':
                    built.Append(moment.Minute.ToString(new string('0', run), CultureInfo.InvariantCulture));
                    break;
                case 'S':
                    built.Append(moment.Second.ToString(new string('0', run), CultureInfo.InvariantCulture));
                    break;
                case 'F':
                    built.Append(moment.ToString(new string('f', run), CultureInfo.InvariantCulture));
                    break;
                default:
                    built.Append(c, run);
                    break;
            }
        }

        return built.ToString();
    }

    /// <summary>Whether an AM/PM marker appears anywhere in a <c>datestr</c> format.</summary>
    private static bool HasMeridiem(string format)
    {
        for (int i = 0; i + 1 < format.Length; i++)
        {
            if (IsMeridiemAt(format, i))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the two characters at <paramref name="i"/> spell AM or PM, in either case.</summary>
    private static bool IsMeridiemAt(string format, int i) =>
        i + 1 < format.Length
        && (format[i] is 'A' or 'a' or 'P' or 'p')
        && (format[i + 1] is 'M' or 'm');

    /// <summary>The hour on the twelve-hour clock, with midnight and noon reading 12.</summary>
    private static int HourOfTwelve(DateTime moment) =>
        moment.Hour % 12 == 0 ? 12 : moment.Hour % 12;

    private static string MonthToken(DateTime moment, int run) => run switch
    {
        1 => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(moment.Month)[..1],
        2 => moment.Month.ToString("00", CultureInfo.InvariantCulture),
        3 => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(moment.Month),
        _ => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(moment.Month),
    };

    private static string DayToken(DateTime moment, int run) => run switch
    {
        1 => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(moment.DayOfWeek)[..1],
        2 => moment.Day.ToString("00", CultureInfo.InvariantCulture),
        3 => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName(moment.DayOfWeek),
        _ => CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(moment.DayOfWeek),
    };

    /// <summary>
    /// Translates MATLAB's date format tokens into .NET's. Only the tokens that differ are touched,
    /// which is why a format a script wrote for <c>datestr</c> in .NET tokens keeps working.
    /// </summary>
    /// <remarks>
    /// The substitution runs left to right over the string rather than as a set of replacements,
    /// because a replacement pass would rewrite the output of an earlier one: turning <c>uuuu</c>
    /// into <c>yyyy</c> and then <c>a</c> into <c>tt</c> is safe, but only because nothing produces
    /// an <c>a</c>. Scanning once removes the need to reason about that at all.
    /// </remarks>
    public static string ToNetFormat(string format)
    {
        var built = new System.Text.StringBuilder(format.Length + 4);
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i];

            // Text in quotes is literal in both languages and is copied through as it stands (U9:
            // a date picker's 'Date:' dd-MMM-uuuu), rather than read letter by letter.
            if (c == '\'')
            {
                int close = format.IndexOf('\'', i + 1);
                int end = close < 0 ? format.Length : close + 1;
                built.Append(format, i, end - i);
                i = end;
                continue;
            }

            int run = 1;
            while (i + run < format.Length && format[i + run] == c)
            {
                run++;
            }

            switch (c)
            {
                case 'u':
                    built.Append('y', run);          // uuuu is MATLAB's year; .NET spells it yyyy
                    break;
                case 'S':
                    built.Append('f', run);          // SSS is fractional seconds; .NET spells it fff
                    break;
                case 'E':
                case 'e':
                    built.Append('d', System.Math.Max(run, 3));  // EEE is the day name, .NET's ddd
                    break;
                case 'a':
                    built.Append("tt");              // a is AM/PM, .NET's tt
                    break;
                default:
                    built.Append(c, run);
                    break;
            }

            i += run;
        }

        return built.ToString();
    }

    private static string FormatDuration(double ms, string format)
    {
        if (JgsRunningDialect.ThreadIsMatlab)
        {
            return FormatDurationMatlab(ms, format);
        }

        if (double.IsNaN(ms))
        {
            return "NaN";
        }

        string sign = ms < 0 ? "-" : string.Empty;
        double magnitude = System.Math.Abs(ms);

        // The single-unit formats say how much of one unit the whole span is, so they do not divide
        // into parts at all: duration(25, 0, 0) in 'h' is 25, not 1 with a day carried off it.
        switch (format)
        {
            case "s":
                return Trimmed(ms / MsPerSecond) + " sec";
            case "m":
                return Trimmed(ms / MsPerMinute) + " min";
            case "h":
                return Trimmed(ms / MsPerHour) + " hr";
            case "d":
                return Trimmed(ms / MsPerDay) + " day";
            case "y":
                return Trimmed(ms / (MsPerDay * 365.2425)) + " yr";
        }

        double totalSeconds = magnitude / MsPerSecond;
        long wholeSeconds = (long)System.Math.Floor(totalSeconds);
        double fraction = totalSeconds - wholeSeconds;
        long seconds = wholeSeconds % 60;
        long totalMinutes = wholeSeconds / 60;
        long minutes = totalMinutes % 60;
        long totalHours = totalMinutes / 60;

        // Nine places rather than three (M82). A duration's storage carries the fraction exactly —
        // seconds(1.0005) round-trips — and it was only the display that stopped at milliseconds and
        // made the value look as though it had been rounded. The trailing-zero suppression of '#'
        // means nothing changes for a duration whose fraction fits in three places, which is every
        // one the frozen scripts print.
        string secondText = fraction > 0
            ? (seconds + fraction).ToString("00.#########", CultureInfo.InvariantCulture)
            : seconds.ToString("00", CultureInfo.InvariantCulture);

        return format switch
        {
            "hh:mm" => $"{sign}{totalHours:00}:{minutes:00}",
            "mm:ss" => $"{sign}{totalMinutes:00}:{secondText}",
            "dd:hh:mm:ss" =>
                $"{sign}{totalHours / 24:00}:{totalHours % 24:00}:{minutes:00}:{secondText}",

            // hh:mm:ss, and anything unrecognized. Hours are the whole span rather than a time of
            // day, so a duration of twenty-five hours reads 25:00:00 and not 01:00:00.
            _ => $"{sign}{totalHours:00}:{minutes:00}:{secondText}",
        };
    }

    /// <summary>
    /// A single-unit duration's number. Ten places rather than four (M82): <c>seconds(1.0005)</c> is
    /// stored exactly and used to print as <c>1.0005 sec</c> only by luck of fitting in four, while
    /// <c>seconds(1.000001)</c> printed as <c>1 sec</c>.
    /// </summary>
    private static string Trimmed(double value) =>
        value.ToString("0.##########", CultureInfo.InvariantCulture);

    /// <summary>
    /// A duration's text as R2025b writes it (open item 134, probe_b22a/b/d). A single-unit format is
    /// the number at five significant digits under format short (fifteen under long), fixed while the
    /// unrounded magnitude is in [1e-4, 1e5) and scientific outside it, so 99999.5 seconds is
    /// <c>100000 sec</c> and 1e5 is <c>1e+05 sec</c>; days and years take a plural except at exactly
    /// one. A clock format shows as many fraction digits as it has S letters, cut rather than rounded
    /// (3.7 seconds under hh:mm:ss is 03), and Inf and NaN stand alone.
    /// </summary>
    private static string FormatDurationMatlab(double ms, string format)
    {
        double? perUnit = format switch
        {
            "s" => MsPerSecond,
            "m" => MsPerMinute,
            "h" => MsPerHour,
            "d" => MsPerDay,
            "y" => MsPerDay * 365.2425,
            _ => null,
        };
        if (perUnit is { } unit)
        {
            double value = ms / unit;
            string number = ShortNumber(value);
            bool one = System.Math.Abs(value) == 1;
            string name = format switch
            {
                "s" => "sec",
                "m" => "min",
                "h" => "hr",
                "d" => one ? "day" : "days",
                _ => one ? "yr" : "yrs",
            };
            return number + " " + name;
        }

        if (double.IsNaN(ms))
        {
            return "NaN";
        }

        if (double.IsInfinity(ms))
        {
            return ms > 0 ? "Inf" : "-Inf";
        }

        int dot = format.IndexOf('.');
        string clock = dot < 0 ? format : format[..dot];
        int places = dot < 0 ? 0 : format.Length - dot - 1;
        string sign = ms < 0 ? "-" : string.Empty;
        decimal total = System.Math.Round((decimal)System.Math.Abs(ms), 6);
        decimal wholeSeconds = decimal.Floor(total / 1000m);
        decimal fractionMs = total - (wholeSeconds * 1000m);
        long seconds = (long)(wholeSeconds % 60m);
        long totalMinutes = (long)(wholeSeconds / 60m);
        long minutes = totalMinutes % 60;
        long totalHours = totalMinutes / 60;
        string fraction = places == 0
            ? string.Empty
            : "." + ((long)decimal.Floor(fractionMs * Pow10(places) / 1000m)).ToString(CultureInfo.InvariantCulture).PadLeft(places, '0');
        string text = clock switch
        {
            "hh:mm" => $"{totalHours:00}:{minutes:00}",
            "mm:ss" => $"{totalMinutes:00}:{seconds:00}{fraction}",
            // R2025b leaves the day out when there is none (open item 342, ADR 0375, probe p7e4 dd1 to dd16).
            "dd:hh:mm:ss" when totalHours < 24 => $"{totalHours:00}:{minutes:00}:{seconds:00}{fraction}",
            "dd:hh:mm:ss" => $"{totalHours / 24:00}:{totalHours % 24:00}:{minutes:00}:{seconds:00}{fraction}",
            _ => $"{totalHours:00}:{minutes:00}:{seconds:00}{fraction}",
        };
        return sign + text;

        static decimal Pow10(int n)
        {
            decimal p = 1m;
            for (int i = 0; i < n; i++)
            {
                p *= 10m;
            }

            return p;
        }
    }

    /// <summary>A duration's number as R2025b's display writes it: see <see cref="FormatDurationMatlab"/>.</summary>
    private static string ShortNumber(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "Inf" : "-Inf";
        }

        if (value == 0)
        {
            return "0";
        }

        int digits = JgsNumberFormat.Temporal is JgsNumberFormat.Mode.Long or JgsNumberFormat.Mode.LongE ? 15 : 5;
        double magnitude = System.Math.Abs(value);
        int exponent = (int)System.Math.Floor(System.Math.Log10(magnitude));
        if (System.Math.Pow(10, exponent) > magnitude)
        {
            exponent--; // Log10 rounded up across a power of ten
        }

        if (exponent >= -4 && exponent < digits)
        {
            string fixedText = magnitude.ToString("F" + System.Math.Max(0, digits - 1 - exponent).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (fixedText.Contains('.'))
            {
                fixedText = fixedText.TrimEnd('0').TrimEnd('.');
            }

            return (value < 0 ? "-" : string.Empty) + fixedText;
        }

        return (value < 0 ? "-" : string.Empty) + JgsSprintf.FormatAtPrecision(magnitude, digits);
    }

    // --- Parsing -----------------------------------------------------------------------------

    /// <summary>
    /// Reads <paramref name="text"/> as a datetime, either in an explicit
    /// <paramref name="inputFormat"/> or by trying the shapes MATLAB recognizes without being told.
    /// </summary>
    /// <returns>True when the text was a date, with the storage value in <paramref name="ms"/>.</returns>
    public static bool TryParse(string text, string? inputFormat, out double ms)
    {
        ms = NotATime;
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (string.Equals(trimmed, "NaT", StringComparison.OrdinalIgnoreCase))
        {
            return true;    // NaT is a datetime; its value is the missing one.
        }

        if (inputFormat is not null)
        {
            if (DateTime.TryParseExact(trimmed, ToNetFormat(inputFormat), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime exact))
            {
                ms = FromDateTime(exact);
                return true;
            }

            return false;
        }

        // The formats MATLAB tries for itself, most specific first. ISO order comes before the
        // day-first spellings so that 2024-01-15 is never read as a day of month.
        string[] guesses =
        [
            "uuuu-MM-dd HH:mm:ss", "uuuu-MM-dd'T'HH:mm:ss", "uuuu-MM-dd",
            "dd-MMM-uuuu HH:mm:ss", "dd-MMM-uuuu",
            "MM/dd/uuuu HH:mm:ss", "MM/dd/uuuu",
            "HH:mm:ss",
        ];

        foreach (string guess in guesses)
        {
            if (DateTime.TryParseExact(trimmed, ToNetFormat(guess), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime parsed))
            {
                ms = FromDateTime(parsed);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Reads <paramref name="text"/> as a duration written <c>hh:mm:ss</c>, <c>dd:hh:mm:ss</c> or
    /// <c>mm:ss</c>, which is what <c>duration('01:30:00')</c> means.
    /// </summary>
    public static bool TryParseDuration(string text, out double ms)
    {
        ms = NotATime;
        string trimmed = text.Trim();
        bool negative = trimmed.StartsWith('-');
        if (negative)
        {
            trimmed = trimmed[1..];
        }

        string[] parts = trimmed.Split(':');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        var values = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                return false;
            }
        }

        double total = parts.Length switch
        {
            2 => (values[0] * MsPerMinute) + (values[1] * MsPerSecond),
            3 => (values[0] * MsPerHour) + (values[1] * MsPerMinute) + (values[2] * MsPerSecond),
            _ => (values[0] * MsPerDay) + (values[1] * MsPerHour)
                 + (values[2] * MsPerMinute) + (values[3] * MsPerSecond),
        };

        ms = negative ? -total : total;
        return true;
    }

    // --- Tag defaults ------------------------------------------------------------------------

    /// <summary>
    /// The tag a freshly built datetime takes: date-only when every value falls on midnight, and the
    /// full display otherwise, which is the rule MATLAB's own constructors follow.
    /// </summary>
    public static JgsTimeTag DatetimeTag(ReadOnlySpan<double> values, string? timeZone = null)
    {
        var zoned = new JgsTimeTag(JgsTimeKind.Datetime, DefaultDatetimeFormat, timeZone);
        bool anyMoment = false;
        foreach (double ms in values)
        {
            if (double.IsNaN(ms))
            {
                continue;
            }

            // Midnight is a property of the wall clock, not of the stored instant: a zoned datetime
            // sitting on midnight in its own zone stores an offset instant, and testing the storage
            // would make every zoned date print a time of day it does not have (M82).
            anyMoment = true;

            // A moment R2025b writes as its year alone (2^52 ms and more from 1970) says nothing about a time of
            // day, which a double cannot hold there anyway: [datetime(1e10, 1, 1), datetime(2020, 1, 1)] is
            // date-only (open item 366, ADR 0402; probe p10b5 m11).
            if (JgsRunningDialect.ThreadIsMatlab && System.Math.Abs(ms - PosixEpochMs) >= YearOnlyMs)
            {
                continue;
            }

            if (WallClock(ms, zoned, out _).TimeOfDay != TimeSpan.Zero)
            {
                return zoned;
            }
        }

        // Only a moment can fall on midnight: an array holding nothing but NaT shows the full
        // format, as NaT itself does (V6; measured: d(:) = NaT).
        return anyMoment ? new JgsTimeTag(JgsTimeKind.Datetime, DateOnlyFormat, timeZone) : zoned;
    }

    /// <summary>
    /// The tag a concatenation of datetimes carries (U9): the first piece's when a script set its
    /// format, and otherwise the default worked out again from all the moments, whatever the later
    /// pieces show — <c>[d1 d2]</c> shows the time of day only <c>d2</c> has, and <c>[d1 y]</c> with
    /// <c>y.Format = 'yyyy'</c> shows <c>d1</c>'s date (open item 66, probe_66b).
    /// </summary>
    internal static JgsTimeTag ConcatTag(JgsTimeTag first, IEnumerable<JgsValue> pieces)
    {
        // Calendar durations joined write every unit any of them writes (open item 342, ADR 0375).
        if (first.Kind == JgsTimeKind.CalendarDuration)
        {
            string format = first.Format;
            foreach (JgsValue piece in pieces)
            {
                if (piece.TimeTag is { Kind: JgsTimeKind.CalendarDuration } tag)
                {
                    format = JgsBuiltins.CalendarFormatUnion(format, tag.Format);
                }
            }

            return first with { Format = format };
        }

        if (first.Kind != JgsTimeKind.Datetime || first.FormatSet || first.Format is not (DefaultDatetimeFormat or DateOnlyFormat))
        {
            return first;
        }

        var moments = new List<double>();
        foreach (JgsValue piece in pieces)
        {
            if (piece.TimeTag is not { } tag || tag.TimeZone != first.TimeZone)
            {
                return first;
            }

            moments.AddRange(JgsBuiltins.TimeMs(piece));
        }

        return DatetimeTag(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(moments), first.TimeZone);
    }

    /// <summary>The tag a freshly built duration takes.</summary>
    public static JgsTimeTag DurationTag(string format = DefaultDurationFormat) =>
        new(JgsTimeKind.Duration, format);
}
