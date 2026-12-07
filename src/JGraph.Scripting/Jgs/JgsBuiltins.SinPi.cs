using System.Numerics;

namespace JGraph.Scripting.Jgs;

/// <summary>
/// <c>sinpi(x)</c> and <c>cospi(x)</c>: sin(πx) and cos(πx) without the rounding of πx (open item 374,
/// ADR 0408; probe p11c2 spi*, sp_*, cp_*). The argument is folded by its nearest half-integer, exactly,
/// to |r| ≤ 1/4 and a quarter-turn count; the kernel sums the series in double-double, so the answer is
/// the correctly rounded value (R2025b's own kernel is within an ulp of it: 144 sinpi and 113 cospi
/// answers of 830 sampled values differ in the last bit, so the fixture writes 15 places). Every exact zero and ±1 is R2025b's: a zero
/// of sinpi carries the sign of x and a zero of cospi is +0; an integer past 2^52 is a zero or ±1.
/// </summary>
internal static partial class JgsBuiltins
{
    private const double PiHigh = Math.PI;
    private const double PiLow = 1.2246467991473532e-16;

    /// <summary>sin(πx) as R2025b's sinpi answers it.</summary>
    internal static double SinPi(double x)
    {
        if (!double.IsFinite(x))
        {
            return double.NaN;
        }

        double ax = Math.Abs(x);
        double result;
        if (ax >= 4503599627370496.0) // 2^52: an integer
        {
            result = 0.0;
        }
        else
        {
            double n = Math.Round(2 * ax, MidpointRounding.ToEven);
            double r = ax - (0.5 * n); // exact
            result = ((long)n & 3) switch
            {
                0 => SinPiKernel(r),
                1 => CosPiKernel(r),
                2 => 0.0 - SinPiKernel(r),
                _ => -CosPiKernel(r),
            };
        }

        return double.IsNegative(x) ? -result : result;
    }

    /// <summary>cos(πx) as R2025b's cospi answers it.</summary>
    internal static double CosPi(double x)
    {
        if (!double.IsFinite(x))
        {
            return double.NaN;
        }

        double ax = Math.Abs(x);
        if (ax >= 4503599627370496.0)
        {
            // An integer: odd only below 2^53.
            return ax < 9007199254740992.0 && Math.IEEERemainder(ax, 2.0) != 0 ? -1.0 : 1.0;
        }

        double n = Math.Round(2 * ax, MidpointRounding.ToEven);
        double r = ax - (0.5 * n);
        return ((long)n & 3) switch
        {
            0 => CosPiKernel(r),
            1 => 0.0 - SinPiKernel(r),
            2 => 0.0 - CosPiKernel(r),
            _ => SinPiKernel(r),
        };
    }

    /// <summary>sinpi of a complex number, from its parts: sinpi(a)cosh(πb) + i cospi(a)sinh(πb).</summary>
    internal static Complex SinPiComplex(Complex z) =>
        new(SinPi(z.Real) * Math.Cosh(Math.PI * z.Imaginary), CosPi(z.Real) * Math.Sinh(Math.PI * z.Imaginary));

    /// <summary>cospi of a complex number, from its parts: cospi(a)cosh(πb) − i sinpi(a)sinh(πb).</summary>
    internal static Complex CosPiComplex(Complex z) =>
        new(CosPi(z.Real) * Math.Cosh(Math.PI * z.Imaginary), -(SinPi(z.Real) * Math.Sinh(Math.PI * z.Imaginary)));

    /// <summary>sin(πr) for |r| ≤ 1/4: fl(πr) plus the series' remainder, the remainder taken in double-double.</summary>
    private static double SinPiKernel(double r)
    {
        if (r == 0)
        {
            return r;
        }

        double t = PiHigh * r;
        double e = Math.FusedMultiplyAdd(PiHigh, r, -t);
        (double ah, double al) = DdAdd(t, e, PiLow * r, 0); // πr in double-double
        (double a2h, double a2l) = DdMul(ah, al, ah, al);
        // sin a = a − a³/3! + a⁵/5! − …, the terms by a² / ((2k)(2k+1)), summed from the smallest.
        (double th, double tl) = (ah, al);
        var terms = new (double H, double L)[14];
        terms[0] = (th, tl);
        for (int k = 1; k < terms.Length; k++)
        {
            (th, tl) = DdMul(th, tl, a2h, a2l);
            (th, tl) = DdDiv(th, tl, -(2.0 * k) * ((2.0 * k) + 1));
            terms[k] = (th, tl);
        }

        (double sh, double sl) = (0.0, 0.0);
        for (int k = terms.Length - 1; k >= 1; k--)
        {
            (sh, sl) = DdAdd(sh, sl, terms[k].H, terms[k].L);
        }

        return DdAdd(ah, al, sh, sl).H;
    }

    /// <summary>cos(πr) for |r| ≤ 1/4: 1 plus the series' remainder, taken in double-double.</summary>
    private static double CosPiKernel(double r)
    {
        double t = PiHigh * r;
        double e = Math.FusedMultiplyAdd(PiHigh, r, -t);
        (double ah, double al) = DdAdd(t, e, PiLow * r, 0);
        (double a2h, double a2l) = DdMul(ah, al, ah, al);
        // cos a = 1 − a²/2! + a⁴/4! − …, the terms by a² / ((2k−1)(2k)).
        (double th, double tl) = (1.0, 0.0);
        var terms = new (double H, double L)[14];
        terms[0] = (th, tl);
        for (int k = 1; k < terms.Length; k++)
        {
            (th, tl) = DdMul(th, tl, a2h, a2l);
            (th, tl) = DdDiv(th, tl, -((2.0 * k) - 1) * (2.0 * k));
            terms[k] = (th, tl);
        }

        (double sh, double sl) = (0.0, 0.0);
        for (int k = terms.Length - 1; k >= 1; k--)
        {
            (sh, sl) = DdAdd(sh, sl, terms[k].H, terms[k].L);
        }

        return DdAdd(1.0, 0.0, sh, sl).H;
    }

    private static (double H, double L) DdTwoSum(double a, double b)
    {
        double s = a + b;
        double bb = s - a;
        double err = (a - (s - bb)) + (b - bb);
        return (s, err);
    }

    private static (double H, double L) DdAdd(double ah, double al, double bh, double bl)
    {
        (double s, double e) = DdTwoSum(ah, bh);
        e += al + bl;
        return DdTwoSum(s, e);
    }

    private static (double H, double L) DdMul(double ah, double al, double bh, double bl)
    {
        double p = ah * bh;
        double e = Math.FusedMultiplyAdd(ah, bh, -p) + ((ah * bl) + (al * bh));
        return DdTwoSum(p, e);
    }

    private static (double H, double L) DdDiv(double ah, double al, double b)
    {
        double q = ah / b;
        double rem = Math.FusedMultiplyAdd(-q, b, ah) + al;
        double q2 = rem / b;
        return DdTwoSum(q, q2);
    }
}
