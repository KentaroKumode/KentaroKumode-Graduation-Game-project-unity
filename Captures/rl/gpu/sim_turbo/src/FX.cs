// float の演算を CPU (.NET の SSE・IEEE の最近接偶数) と同じ値にする (D4 の補い・段取り 3)。
// GPU では掛けて足すを FMA にまとめられて丸めが分かれるので、 PTX の丸めを明示した命令 (.rn = まとめない) にする (RoundNearest が ILGPU の命令表に付ける)。
// カーネルの中の float の四則はここを通す (どこで float を計算しているかを grep で追えるように)。 比較・int との変換はそのままでよい (丸めが 1 通り)。
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace GpuSim
{
    public static class FX
    {
        // 素の演算で書く。 丸めの指定 (.rn) は RoundNearest が ILGPU の命令表に付ける (下)。 CudaAsm.Emit の out は結果をスタックに置いて読み直すので使わない
        //   (四則 1 回ごとに書き 2 回・読み 1 回が残り、 秘宝なしで 1 割遅かった・PORTING §8-2)
        public static float Mul(float a, float b) => a * b;
        public static float Add(float a, float b) => a + b;
        public static float Sub(float a, float b) => a - b;
        public static float Div(float a, float b) => a / b;

        static bool _rn;
        /// <summary>ILGPU の PTX の命令表 (PTXInstructions.BinaryArithmeticOperations・private) の float の mul / add / sub に丸めの指定 .rn を付ける。
        /// 指定の無い mul.f32 と add.f32 は、 ドライバーの JIT が FMA にまとめてよい (PTX の仕様)。 .rn を付けるとまとめない = CPU の値と同じ。 div は初めから div.rn。
        /// カーネルを作る前に 1 回 (Gpu.NewContext)。 表の形が変わっていたら止まる (ILGPU は 1.5.3 に固定・上げる時はここを見直す)。 値は SelfTest が毎回確かめる。</summary>
        public static void RoundNearest()
        {
            if (_rn) return;
            var t = typeof(ILGPU.Backends.PTX.PTXBackend).Assembly.GetType("ILGPU.Backends.PTX.PTXInstructions");
            var f = t?.GetField("BinaryArithmeticOperations", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var d = f?.GetValue(null) as System.Collections.Generic.Dictionary<(ILGPU.IR.Values.BinaryArithmeticKind, ILGPU.ArithmeticBasicValueType), string>;
            if (d == null) throw new System.Exception("ILGPU の PTX の命令表が見つからない (FX.RoundNearest・ILGPU の版を確かめる)");
            foreach (var (kind, op) in new[] { (ILGPU.IR.Values.BinaryArithmeticKind.Mul, "mul"), (ILGPU.IR.Values.BinaryArithmeticKind.Add, "add"), (ILGPU.IR.Values.BinaryArithmeticKind.Sub, "sub") })
                foreach (var (ty, sfx) in new[] { (ILGPU.ArithmeticBasicValueType.Float32, ".f32"), (ILGPU.ArithmeticBasicValueType.Float64, ".f64") })
                {
                    if (!d.TryGetValue((kind, ty), out string cur) || cur != op + sfx) throw new System.Exception("ILGPU の PTX の命令表が思った形でない: " + kind + " " + ty + " = " + cur);
                    d[(kind, ty)] = op + ".rn" + sfx;
                }
            _rn = true;
        }

        /// <summary>Mathf.CeilToInt (= (int)Math.Ceiling)。 |f| &lt; 2^31。</summary>
        public static int Ceil(float f) { int t = (int)f; if ((float)t < f) t++; return t; }
        /// <summary>Mathf.RoundToInt (= Math.Round の偶数丸め)。 |f| &lt; 2^24 (端数の引き算が厳密な範囲)。</summary>
        public static int RoundEven(float f)
        {
            int t = (int)f;
            float fr = Sub(f, (float)t);   // 厳密 (|f| < 2^24)
            if (fr > 0.5f || (fr == 0.5f && (t & 1) != 0)) t++;
            else if (fr < -0.5f || (fr == -0.5f && (t & 1) != 0)) t--;
            return t;
        }

        // ── 自己検査: 乱数の a, b, c で (a*b+c)・a/b・丸めを GPU と CPU で比べる ──
        static void TestKernel(Index1D i, ArrayView<float> a, ArrayView<float> b, ArrayView<float> c, ArrayView<float> o, ArrayView<int> oi)
        {
            o[i * 2] = Add(Mul(a[i], b[i]), c[i]);
            o[i * 2 + 1] = Div(a[i], b[i]);
            oi[i * 2] = RoundEven(Mul(a[i], 37f)); oi[i * 2 + 1] = Ceil(Mul(b[i], 13f));
        }

        public static int SelfTest(Accelerator acc, int n)
        {
            var r = new System.Random(3);
            var A = new float[n]; var B = new float[n]; var C = new float[n];
            for (int k = 0; k < n; k++)
            {
                A[k] = (float)(r.NextDouble() * 6 - 1); B[k] = (float)(r.NextDouble() * 3 + 0.01); C[k] = -A[k] * B[k] + (float)(r.NextDouble() * 1e-3);
                if (k % 7 == 0) A[k] = (float)System.Math.Round(A[k] * 8) / 8f;   // 半端 (x.5) を多く混ぜる
            }
            using var ga = acc.Allocate1D(A); using var gb = acc.Allocate1D(B); using var gc = acc.Allocate1D(C);
            using var go = acc.Allocate1D<float>(n * 2); using var goi = acc.Allocate1D<int>(n * 2);
            var k1 = acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<float>, ArrayView<float>, ArrayView<float>, ArrayView<float>, ArrayView<int>>(TestKernel);
            k1(n, ga.View, gb.View, gc.View, go.View, goi.View); acc.Synchronize();
            var O = go.GetAsArray1D(); var OI = goi.GetAsArray1D(); int bad = 0;
            for (int k = 0; k < n; k++)
            {
                float p = A[k] * B[k]; float s = p + C[k];
                if (System.BitConverter.SingleToInt32Bits(s) != System.BitConverter.SingleToInt32Bits(O[k * 2])) bad++;
                if (System.BitConverter.SingleToInt32Bits(A[k] / B[k]) != System.BitConverter.SingleToInt32Bits(O[k * 2 + 1])) bad++;
                if (UnityEngine.Mathf.RoundToInt(A[k] * 37f) != OI[k * 2]) bad++;
                if (UnityEngine.Mathf.CeilToInt(B[k] * 13f) != OI[k * 2 + 1]) bad++;
            }
            return bad;
        }
    }
}
