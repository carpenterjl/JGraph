using System.Globalization;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>mat2str</c> of an int64 or uint64 array as R2025b's mat2str.m writes it (open item 358,
/// ADR 0390): whole digits by <c>%d</c>/<c>%u</c> unless a precision too short for the largest
/// magnitude is given, and under <c>'class'</c> each element at or past flintmax wrapped in its own
/// class call (<c>int64([int64(9.01e+15) 1.23e+04])</c>), a scalar so wrapped standing alone.
/// </summary>
/// <remarks>
/// The engine keeps int64 and uint64 values in doubles, so a value past 2^53 is written from the
/// double it is held in; a value at or past the class's end is the class's end
/// (<c>mat2str(intmax('uint64'))</c> is <c>18446744073709551615</c>, not the double's 2^64).
/// </remarks>
internal static partial class JgsBuiltins
{
    /// <summary>mat2str.m's writing of a real int64 or uint64 array (ADR 0390).</summary>
    private static string MatStrWideIntegers(JgsValue subject, int precision, bool precisionGiven, bool namesClass, int line, int col)
    {
        bool unsigned = subject.NumericClass == JgsNumericClass.UInt64;
        double[][] rows = subject.Type == JgsType.Number
            ? [[subject.AsNumber]]
            : JgsMatrix.ToRows("mat2str", subject, line, col);

        double largest = 0;
        foreach (double[] row in rows)
        {
            foreach (double v in row)
            {
                largest = Math.Max(largest, Math.Abs(v));
            }
        }

        // getNumOfDigits: the first n with largest <= 10^n.
        int digits = 1;
        while (digits < 20 && largest > Math.Pow(10, digits))
        {
            digits++;
        }

        bool whole = !precisionGiven || precision >= digits;
        const double flintmax = 9007199254740992.0;
        bool anyConversion = false;
        string Element(double v)
        {
            string text = whole ? WideIntegerDigits(v, unsigned) : OneNumber(v, precision);
            if (namesClass && Math.Abs(v) >= flintmax)
            {
                anyConversion = true;
                return (unsigned ? "uint64(" : "int64(") + text + ")";
            }

            return text;
        }

        var written = new List<string>(rows.Length);
        foreach (double[] row in rows)
        {
            written.Add(string.Join(" ", row.Select(Element)));
        }

        bool scalar = rows.Length == 1 && rows[0].Length == 1;
        string body = scalar ? written[0] : "[" + string.Join(";", written) + "]";
        return namesClass && !(scalar && anyConversion)
            ? (unsigned ? "uint64(" : "int64(") + body + ")"
            : body;
    }

    /// <summary>A whole number held in a double, in the digits of its 64-bit class, the class's end where the double passes it.</summary>
    private static string WideIntegerDigits(double value, bool unsigned)
    {
        if (unsigned)
        {
            return value >= 18446744073709551615.0 ? "18446744073709551615"
                : value <= 0 ? "0"
                : ((ulong)value).ToString(CultureInfo.InvariantCulture);
        }

        return value >= 9223372036854775807.0 ? "9223372036854775807"
            : value <= -9223372036854775808.0 ? "-9223372036854775808"
            : ((long)value).ToString(CultureInfo.InvariantCulture);
    }
}
