using System.Globalization;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// R2025b's reading of datetime text without an input format (open item 381, ADR 0418; probes p12d2 to p12d4):
/// <c>datetime/private/guessFormat.m</c> over the en_US list <c>matlab.internal.datetime.getFormatsForGuessing</c>
/// answers, parsed field by field as ICU's strict parser reads them. The first non-blank, non-NaT text picks the
/// format: the unambiguous formats first (a month name, a four-digit year first, <c>dd.MM.uuuu</c>), then the
/// month-first and day-first pairs (<c>MM/dd/uuuu</c> before <c>dd/MM/uuuu</c>, with the <c>AmbiguousDateString</c>
/// warning when every day could be a month), then the spreadsheet formats and the default ones. A number field
/// takes as many digits as are there (so <c>'1/2/20'</c> is the year 20) and must be in its range; a month name
/// field takes the full or the short English name.
/// </summary>
internal static class JgsTimeGuess
{
    private static readonly string[] MonthNames = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames[..12];

    private static readonly string[] MonthAbbreviations = CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedMonthNames[..12];

    private static readonly string[] TimeParts =
        ["", " HH:mm", " HH:mm:ss", " HH:mm:ss.SSS", " hh:mm aa", " hh:mm:ss aa", " hh:mm:ss.SSS aa"];

    /// <summary>The unambiguous formats, in the order R2025b tries them.</summary>
    private static readonly string[] Unambiguous = BuildUnambiguous();

    /// <summary>The month-first and day-first pairs.</summary>
    private static readonly (string First, string Second)[] AmbiguousPairs =
        [.. TimeParts.Select(static t => ("MM/dd/uuuu" + t, "dd/MM/uuuu" + t))];

    /// <summary>The spreadsheet formats and the default date and datetime formats, tried last.</summary>
    private static readonly string[] Extras =
        ["M/d/yyyy", "M/d/yyyy h:mm:ss aa", "M/d/yyyy h:mm:ss.SSS aa", "dd-MMM-uuuu", "dd-MMM-uuuu HH:mm:ss", "dd-MMM-uuuu HH:mm:ss.SSS"];

    private static string[] BuildUnambiguous()
    {
        var list = new List<string>();
        list.AddRange(TimeParts.Select(static t => "uuuu-MM-dd" + t));
        list.Add("uuuu-MM-dd'T'HH:mm:ss");
        list.Add("uuuu-MM-dd'T'HH:mm:ss.SSS");
        foreach (string date in new[] { "dd-MMM-uuuu", "uuuu-MMM-dd", "dd-MMMM-uuuu", "uuuu-MMMM-dd" })
        {
            list.AddRange(TimeParts.Select(t => date + t));
        }

        list.AddRange(["MMM-uuuu", "QQQ-uuuu", "MMMM-uuuu"]);
        foreach (string date in new[] { "MMM/dd/uuuu", "dd/MMM/uuuu", "MMMM/dd/uuuu", "dd/MMMM/uuuu", "dd.MM.uuuu", "MMM d, uuuu", "MMMM d, uuuu" })
        {
            list.AddRange(TimeParts.Select(t => date + t));
        }

        return [.. list];
    }

    /// <summary>
    /// The texts read as R2025b's <c>datetime(s)</c> reads them: false when the first readable text matches no format.
    /// Blank and <c>NaT</c> texts are NaT; texts after the first that do not match the chosen format are NaT.
    /// <paramref name="ambiguous"/> names the pair when R2025b warns that the reading is ambiguous.
    /// </summary>
    public static bool TryGuess(string[] texts, bool[] isBlank, out double[] ms, out (string First, string Second)? ambiguous)
    {
        ambiguous = null;
        ms = new double[texts.Length];
        int probe = -1;
        for (int i = 0; i < texts.Length; i++)
        {
            if (!isBlank[i] && !IsNonFiniteLiteral(texts[i]))
            {
                probe = i;
                break;
            }
        }

        if (probe < 0)
        {
            for (int i = 0; i < texts.Length; i++)
            {
                ms[i] = NonFinite(texts[i]);
            }

            return true;
        }

        foreach (string format in Unambiguous)
        {
            if (TryParse(texts[probe], format, out _))
            {
                ms = ReadAll(texts, isBlank, format, out _);
                return true;
            }
        }

        // guessFormat.m's pairs: the first format that reads the probe, then what each reads of all the texts.
        foreach ((string first, string second) in AmbiguousPairs)
        {
            if (TryParse(texts[probe], first, out _))
            {
                double[] one = ReadAll(texts, isBlank, first, out double[] days);
                if (Array.TrueForAll(one, static v => !double.IsNaN(v)))
                {
                    if (Array.TrueForAll(days, static d => d <= 12))
                    {
                        ambiguous = (first, second);
                    }

                    ms = one;
                    return true;
                }

                double[] two = ReadAll(texts, isBlank, second, out _);
                bool firstNotSecond = false, secondNotFirst = false;
                for (int i = 0; i < texts.Length; i++)
                {
                    firstNotSecond |= !double.IsNaN(one[i]) && double.IsNaN(two[i]);
                    secondNotFirst |= double.IsNaN(one[i]) && !double.IsNaN(two[i]);
                }

                if (firstNotSecond && secondNotFirst)
                {
                    break;
                }

                if (!firstNotSecond && !secondNotFirst)
                {
                    ambiguous = (first, second);
                }

                ms = secondNotFirst ? two : one;
                return true;
            }

            if (TryParse(texts[probe], second, out _))
            {
                double[] other = ReadAll(texts, isBlank, second, out _);
                if (!Array.TrueForAll(other, static v => !double.IsNaN(v)))
                {
                    double[] firstRead = ReadAll(texts, isBlank, first, out _);
                    bool firstSomewhere = false;
                    for (int i = 0; i < texts.Length; i++)
                    {
                        firstSomewhere |= double.IsNaN(other[i]) && !double.IsNaN(firstRead[i]);
                    }

                    if (firstSomewhere)
                    {
                        break;
                    }
                }

                ms = other;
                return true;
            }
        }

        foreach (string format in Extras)
        {
            if (TryParse(texts[probe], format, out _))
            {
                ms = ReadAll(texts, isBlank, format, out _);
                return true;
            }
        }

        return false;
    }

    /// <summary>Every text read in one format: blank and non-finite texts as themselves, failures as NaT; each one's day of the month.</summary>
    private static double[] ReadAll(string[] texts, bool[] isBlank, string format, out double[] days)
    {
        var values = new double[texts.Length];
        days = new double[texts.Length];
        for (int i = 0; i < texts.Length; i++)
        {
            days[i] = double.NaN;
            if (isBlank[i] || IsNonFiniteLiteral(texts[i]))
            {
                values[i] = NonFinite(texts[i]);
            }
            else if (TryParseCore(texts[i], format, out double v, out double day))
            {
                values[i] = v;
                days[i] = day;
            }
            else
            {
                values[i] = JgsTime.NotATime;
            }
        }

        return values;
    }

    /// <summary>Whether a text is <c>NaT</c>, <c>Inf</c>, <c>-Inf</c> or <c>+Inf</c> (case ignored).</summary>
    private static bool IsNonFiniteLiteral(string text) =>
        text.Trim().ToLowerInvariant() is "nat" or "inf" or "+inf" or "-inf";

    private static double NonFinite(string text) => text.Trim().ToLowerInvariant() switch
    {
        "inf" or "+inf" => double.PositiveInfinity,
        "-inf" => double.NegativeInfinity,
        _ => JgsTime.NotATime,
    };

    /// <summary>
    /// Whether every field of <paramref name="format"/> is one this parser reads: years, months (numbers and names),
    /// days, hours, minutes, seconds, fractions, the AM/PM marker, quarters and literals.
    /// </summary>
    public static bool Supports(string format)
    {
        foreach ((char letter, int _, string? _) in Tokens(format))
        {
            if (letter != '\0' && "uyMdHhmsSaQ".IndexOf(letter) < 0)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads <paramref name="text"/> in <paramref name="format"/> as ICU's strict parser does: every field in range,
    /// the whole text consumed. The storage value comes back in <paramref name="ms"/>.
    /// </summary>
    public static bool TryParse(string text, string format, out double ms) => TryParseCore(text, format, out ms, out _);

    private static bool TryParseCore(string text, string format, out double ms, out double dayOfMonth)
    {
        ms = JgsTime.NotATime;
        dayOfMonth = double.NaN;
        double year = double.NaN, month = 1, day = 1, hour = 0, minute = 0, second = 0, fraction = 0;
        int hour12 = -1;
        int pm = -1;
        bool haveDay = false;
        int at = 0;
        foreach ((char letter, int count, string? literal) in Tokens(format))
        {
            if (letter == '\0')
            {
                if (at + literal!.Length > text.Length || string.CompareOrdinal(text, at, literal, 0, literal.Length) != 0)
                {
                    return false;
                }

                at += literal.Length;
                continue;
            }

            switch (letter)
            {
                case 'u' or 'y':
                {
                    bool negative = letter == 'u' && at < text.Length && text[at] == '-';
                    int start = negative ? at + 1 : at;
                    if (!Digits(text, ref start, out long value, out _))
                    {
                        return false;
                    }

                    at = start;
                    year = negative ? -value : value;
                    break;
                }

                case 'M' when count >= 3:
                {
                    int found = MonthName(text, at, out int length);
                    if (found < 0)
                    {
                        return false;
                    }

                    month = found + 1;
                    at += length;
                    break;
                }

                case 'Q':
                {
                    if (count < 3 || at + 2 > text.Length || char.ToUpperInvariant(text[at]) != 'Q' || text[at + 1] is < '1' or > '4')
                    {
                        return false;
                    }

                    month = ((text[at + 1] - '1') * 3) + 1;
                    at += 2;
                    break;
                }

                case 'a':
                {
                    if (at + 2 > text.Length)
                    {
                        return false;
                    }

                    string marker = text.Substring(at, 2).ToUpperInvariant();
                    if (marker is not ("AM" or "PM"))
                    {
                        return false;
                    }

                    pm = marker == "PM" ? 1 : 0;
                    at += 2;
                    break;
                }

                case 'S':
                {
                    if (!Digits(text, ref at, out long value, out int digits))
                    {
                        return false;
                    }

                    fraction = value / System.Math.Pow(10, digits);
                    break;
                }

                default:
                {
                    if (!Digits(text, ref at, out long value, out _))
                    {
                        return false;
                    }

                    switch (letter)
                    {
                        case 'M' when value is >= 1 and <= 12:
                            month = value;
                            break;
                        case 'd' when value >= 1:
                            day = value;
                            haveDay = true;
                            break;
                        case 'H' when value <= 23:
                            hour = value;
                            break;
                        case 'h' when value is >= 1 and <= 12:
                            hour12 = (int)value;
                            break;
                        case 'm' when value <= 59:
                            minute = value;
                            break;
                        case 's' when value <= 59:
                            second = value;
                            break;
                        default:
                            return false;
                    }

                    break;
                }
            }
        }

        if (at != text.Length || double.IsNaN(year))
        {
            return false;
        }

        if (hour12 >= 0)
        {
            if (pm < 0)
            {
                return false;
            }

            hour = (hour12 % 12) + (pm == 1 ? 12 : 0);
        }

        if (haveDay && day > DaysInMonth(year, (int)month))
        {
            return false;
        }

        ms = JgsTime.FromComponents(year, month, day, hour, minute, second + fraction);
        dayOfMonth = day;
        return true;
    }

    private static double DaysInMonth(double year, int month)
    {
        bool leap = (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
        return month switch
        {
            2 => leap ? 29 : 28,
            4 or 6 or 9 or 11 => 30,
            _ => 31,
        };
    }

    /// <summary>The digits at <paramref name="at"/>, as many as there are.</summary>
    private static bool Digits(string text, ref int at, out long value, out int count)
    {
        value = 0;
        count = 0;
        while (at < text.Length && text[at] is >= '0' and <= '9' && count < 18)
        {
            value = (value * 10) + (text[at] - '0');
            at++;
            count++;
        }

        return count > 0;
    }

    /// <summary>The month whose full or short English name starts the text at <paramref name="at"/>, case ignored, the longest first.</summary>
    private static int MonthName(string text, int at, out int length)
    {
        for (int m = 0; m < 12; m++)
        {
            if (at + MonthNames[m].Length <= text.Length
                && string.Compare(text, at, MonthNames[m], 0, MonthNames[m].Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                length = MonthNames[m].Length;
                return m;
            }
        }

        for (int m = 0; m < 12; m++)
        {
            if (at + MonthAbbreviations[m].Length <= text.Length
                && string.Compare(text, at, MonthAbbreviations[m], 0, MonthAbbreviations[m].Length, StringComparison.OrdinalIgnoreCase) == 0)
            {
                length = MonthAbbreviations[m].Length;
                return m;
            }
        }

        length = 0;
        return -1;
    }

    /// <summary>A format's fields (letter and count) and literals (letter <c>'\0'</c>).</summary>
    private static IEnumerable<(char Letter, int Count, string? Literal)> Tokens(string format)
    {
        int i = 0;
        while (i < format.Length)
        {
            char c = format[i];
            if (c == '\'')
            {
                int end = format.IndexOf('\'', i + 1);
                if (end < 0)
                {
                    end = format.Length;
                }

                string quoted = format[(i + 1)..end];
                yield return ('\0', 0, quoted.Length == 0 ? "'" : quoted);
                i = end + 1;
                continue;
            }

            if (char.IsAsciiLetter(c))
            {
                int start = i;
                while (i < format.Length && format[i] == c)
                {
                    i++;
                }

                yield return (c, i - start, null);
                continue;
            }

            yield return ('\0', 0, c.ToString());
            i++;
        }
    }
}
