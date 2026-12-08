// float の掛け算と丸めを 64 bit の整数だけで再現する (D4: GPU は掛けて足すを FMA にまとめて CPU と丸めが分かれるので、 float を使わない)。
// 扱うのは 0 以上の正規数だけ (戦闘の倍率はどれも正・値は 2^31 未満)。 本物の float と同じビットになることは SelfTest で確かめる。
namespace GpuSim
{
    public static class SoftF
    {
        /// <summary>p (0 以上) を 24 bit の仮数に丸める (最近接偶数)。 値 = p × 2^e。</summary>
        static void Round24(ref ulong p, ref int e)
        {
            if (p == 0) return;
            int len = 0; ulong q = p;
            if ((q >> 32) != 0) { len += 32; q >>= 32; }
            if ((q >> 16) != 0) { len += 16; q >>= 16; }
            if ((q >> 8) != 0) { len += 8; q >>= 8; }
            if ((q >> 4) != 0) { len += 4; q >>= 4; }
            if ((q >> 2) != 0) { len += 2; q >>= 2; }
            if ((q >> 1) != 0) { len += 1; q >>= 1; }
            len += (int)q;   // ビットの長さ
            if (len <= 24) return;
            int s = len - 24;
            ulong r = p >> s, rem = p & ((1UL << s) - 1), half = 1UL << (s - 1);
            if (rem > half || (rem == half && (r & 1) == 1)) r++;
            if (r == (1UL << 24)) { r >>= 1; s++; }
            p = r; e += s;
        }

        /// <summary>(float)x × f の値 (仮数 m・指数 e)。 x は 0 以上の int・f は 0 以上の正規の float のビット。</summary>
        public static void MulInt(uint fbits, int x, out ulong m, out int e)
        {
            ulong mx = (ulong)x; int ex = 0;
            Round24(ref mx, ref ex);   // int → float
            if (mx == 0 || (fbits & 0x7FFFFFFF) == 0) { m = 0; e = 0; return; }
            ulong mf = (fbits & 0x7FFFFF) | 0x800000; int ef = (int)((fbits >> 23) & 0xFF) - 150;
            m = mx * mf; e = ex + ef;
            Round24(ref m, ref e);
        }

        public static int Trunc(ulong m, int e) => e >= 0 ? (int)(m << e) : -e >= 64 ? 0 : (int)(m >> -e);

        public static int Ceil(ulong m, int e)
        {
            if (e >= 0) return (int)(m << e);
            if (-e >= 64) return m != 0 ? 1 : 0;
            int s = -e; ulong q = m >> s;
            if ((m & ((1UL << s) - 1)) != 0) q++;
            return (int)q;
        }

        /// <summary>Mathf.RoundToInt (= Math.Round の偶数丸め)。</summary>
        public static int RoundEven(ulong m, int e)
        {
            if (e >= 0) return (int)(m << e);
            if (-e >= 64) return 0;
            int s = -e; ulong q = m >> s, rem = m & ((1UL << s) - 1), half = 1UL << (s - 1);
            if (rem > half || (rem == half && (q & 1) == 1)) q++;
            return (int)q;
        }

        public static int MulTrunc(uint f, int x) { MulInt(f, x, out var m, out var e); return Trunc(m, e); }
        public static int MulCeil(uint f, int x) { MulInt(f, x, out var m, out var e); return Ceil(m, e); }
        public static int MulRound(uint f, int x) { MulInt(f, x, out var m, out var e); return RoundEven(m, e); }

        /// <summary>(float)x × f を float のビットへ (次の掛け算に渡す時)。</summary>
        public static uint MulToBits(uint f, int x)
        {
            MulInt(f, x, out var m, out var e);
            if (m == 0) return 0;
            return (uint)((e + 150) << 23) | (uint)(m & 0x7FFFFF);
        }

        /// <summary>a × b (どちらも float のビット) → float のビット。</summary>
        public static uint MulBits(uint a, uint b)
        {
            if ((a & 0x7FFFFFFF) == 0 || (b & 0x7FFFFFFF) == 0) return 0;
            ulong ma = (a & 0x7FFFFF) | 0x800000, mb = (b & 0x7FFFFF) | 0x800000;
            int e = (int)((a >> 23) & 0xFF) - 150 + (int)((b >> 23) & 0xFF) - 150;
            ulong m = ma * mb;
            Round24(ref m, ref e);
            return (uint)((e + 150) << 23) | (uint)(m & 0x7FFFFF);
        }

        /// <summary>float のビット f を丸める。 mode 0 = 切り捨て (int)・1 = 切り上げ・2 = 偶数丸め。</summary>
        public static int ToInt(uint f, int mode)
        {
            if ((f & 0x7FFFFFFF) == 0) return 0;
            ulong m = (f & 0x7FFFFF) | 0x800000; int e = (int)((f >> 23) & 0xFF) - 150;
            return mode == 0 ? Trunc(m, e) : mode == 1 ? Ceil(m, e) : RoundEven(m, e);
        }

        /// <summary>本物の float と同じ結果になるかを乱数で確かめる (起動時)。 食い違いの数を返す。</summary>
        public static int SelfTest(int n)
        {
            var r = new System.Random(7); int bad = 0;
            float[] fs = { 1.3f, 1.6f, 1.95f, 2.3f, 1.4f, 1.8f, 2.2f, 2.6f, 1.15f, 1.45f, 0.6f, 0.5f, 2f, 1.2f, 1.4f, 2.5f, 0.3f, 1.0000001f };
            for (int i = 0; i < n; i++)
            {
                float f = i < n / 2 ? fs[i % fs.Length] : (float)(r.NextDouble() * 4);
                int x = i % 3 == 0 ? r.Next(0, 200) : r.Next(0, 1 << 26);
                uint fb = (uint)System.BitConverter.SingleToInt32Bits(f);
                float p = (float)x * f;
                if (MulTrunc(fb, x) != (int)p) bad++;
                if (MulCeil(fb, x) != (int)System.Math.Ceiling(p)) bad++;
                if (MulRound(fb, x) != (int)System.Math.Round(p)) bad++;
                if (MulToBits(fb, x) != (uint)System.BitConverter.SingleToInt32Bits(p) && p != 0) bad++;
                float g = (float)(r.NextDouble() * 3);
                float q = f * g;
                if (MulBits(fb, (uint)System.BitConverter.SingleToInt32Bits(g)) != (uint)System.BitConverter.SingleToInt32Bits(q) && q != 0) bad++;
            }
            return bad;
        }
    }
}
