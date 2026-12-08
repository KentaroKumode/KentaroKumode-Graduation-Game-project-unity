// [rest-c] 端子の流れの賽の口 (AxTerm の private を読む分だけ・本体は AxDie)。
using ILGPU;

namespace GpuSim
{
    public static partial class AxTerm
    {
        /// <summary>時計の賽の AddClockDiePlug (AutoRunner.Terminals.cs:1336) の後の候補の番号: 本物の記録 (RefSuper) は挿し直した slots と同じ候補の番号を書くので、 Enumerate の並びで探し直す。</summary>
        public static void ClockPlug(ArrayView<int> T, ref St s, Pk board, int m, int nd, int d0, int d1, int d2, ref int w0, ref int w1, ref int w2)
        {
            int a0 = w0, a1 = w1, a2 = w2;
            AxDie.ClockPlug(ref s, board, m, nd, d0, d1, d2, ref w0, ref w1, ref w2);
            if (a0 == w0 && a1 == w1 && a2 == w2) return;
            int radix = m + 1, total = 1, idx = 0;
            for (int i = 0; i < nd; i++) total *= radix;
            for (int code = 0; code < total; code++)
            {
                Decode(code, radix, nd, out int a, out int b, out int c);
                if (!CapOk(T, ref s, board, m, a, b, c)) continue;
                if (a == w0 && (nd < 2 || b == w1) && (nd < 3 || c == w2)) { s.lastCand = idx; return; }
                idx++;
            }
            s.lastCand = -1;
        }
    }
}
