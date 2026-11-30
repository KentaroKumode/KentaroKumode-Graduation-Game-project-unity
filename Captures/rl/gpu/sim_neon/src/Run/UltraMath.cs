// F の前倒し (Ultra GPU): 自作 ExpD / ExpM1D / TanhF / LogD (ILGPU の tanh / log / exp を使わず、CPU の Math.* とビット一致を目指す)。
using System;
using System.Runtime.CompilerServices;
using ILGPU;

namespace GpuSim
{
    public static class UltraMath
    {
        const double InvLn2 = 1.44269504088896340736;
        const double Ln2H   = 0.6931471805599453094;
        const double Ln2L   = 2.319046813846299558e-17;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static double ExpD(double x)
        {
            if (x < -708.0) return 0.0;
            if (x > 709.0) return double.PositiveInfinity;
            if (x == 0.0) return 1.0;
            double kf = Math.Floor(x * InvLn2 + 0.5);
            int k = (int)kf;
            double r = (x - kf * Ln2H) - kf * Ln2L;
            double p = 1.0 + r * (1.0 + r * (0.5 + r * (0.16666666666666666 + r * (0.041666666666666664
                + r * (0.008333333333333333 + r * (0.001388888888888889 + r * (0.0001984126984126984
                + r * (2.48015873015873e-5 + r * (2.7557319223985893e-6 + r * (2.755731922398589e-7
                + r * (2.505210838544172e-8 + r * (2.08767569878681e-9 + r * 1.6059043836821613e-10))))))))))));
            return p * Interop.IntAsFloat(((ulong)(k + 1023)) << 52);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static double TanhD(double x)
        {
            if (x >= 19.1) return 1.0;
            if (x <= -19.1) return -1.0;
            double u = 2.0 * x;
            double au = u < 0.0 ? -u : u;
            if (au <= 0.35)
            {
                // expm1(u) = u * (1 + u/2 + u^2/6 + ...)
                double em1 = u * (1.0 + u * (0.5 + u * (0.16666666666666666 + u * (0.041666666666666664
                    + u * (0.008333333333333333 + u * (0.001388888888888889 + u * (0.0001984126984126984
                    + u * (2.48015873015873e-5 + u * (2.7557319223985893e-6 + u * (2.755731922398589e-7
                    + u * (2.505210838544172e-8 + u * 2.08767569878681e-9)))))))))));
                return em1 / (em1 + 2.0);
            }
            if (u > 0.0)
            {
                double e = ExpD(-u);
                return (1.0 - e) / (1.0 + e);
            }
            else
            {
                double e = ExpD(u);
                return (e - 1.0) / (e + 1.0);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float TanhF(float x)
        {
            if (x >= 10.0f) return 1.0f;
            if (x <= -10.0f) return -1.0f;
            return (float)TanhD((double)x);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static double LogD(double x)
        {
            if (x <= 0.0) return double.NegativeInfinity;
            if (x == 1.0) return 0.0;
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(x);
            int k = (int)((bits >> 52) & 0x7FFUL) - 1023;
            ulong mbits = (bits & 0x000FFFFFFFFFFFFFUL) | (1023UL << 52);
            double m = BitConverter.Int64BitsToDouble((long)mbits);
            // m in [1, 2) -> shift to [sqrt(0.5), sqrt(2))
            if (m >= 1.4142135623730951) { m *= 0.5; k++; }
            double u = (m - 1.0) / (m + 1.0);
            double u2 = u * u;
            double poly = 1.0 + u2 * (0.3333333333333333 + u2 * (0.2 + u2 * (0.14285714285714285
                + u2 * (0.1111111111111111 + u2 * (0.09090909090909091 + u2 * (0.07692307692307693
                + u2 * (0.06666666666666667 + u2 * 0.058823529411764705)))))));
            return 2.0 * u * poly + k * Ln2H + k * Ln2L;
        }
    }
}
