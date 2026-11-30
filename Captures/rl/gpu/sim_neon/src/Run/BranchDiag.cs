// [分岐の先読みの診断] 網 (Ultra) の手が、 その場面で本当に一番良い手かを、 数の力で調べる。
//   1. 元のラン N0 本を回し、 判断ごとの (口・候補の数・網の手・深さ) を集める
//   2. 候補が 2 つ以上の判断から M 場面を選ぶ
//   3. 場面ごとに、 候補 c (C 個まで・網の手は必ず入れる) × 写し k (K 本) のランを回す:
//      同じシードで頭から回し直し、 d 番目の判断だけ c に差し替え、 次のつなぎでランの乱数の塩を k で混ぜ替える (その先の未来が写しごとに変わる)。
//      塩 k は候補をまたいで同じ = 同じ未来の雑音で候補を比べる (対の比べ)。
//   4. 場面ごとに候補の撃破率を出し、 「網の手より良い手があるか」を偏りなく見積もる:
//      写しを偶数と奇数に分け、 片方で一番良い候補を選び、 もう片方で網の手との差を測る (選んだ半分で測ると、 運の良い候補を選ぶ分だけ上振れする)。
//   限り: 地図の並び・追跡者と使い魔の敵の表はホストがシードで先に作るので、 分岐の後も元のシードのまま (網はそれを見ない)。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GpuSim
{
    public static partial class RunDriver
    {
        internal static int[] LastTI; internal static float[] LastTF0; internal static int LastMaxDec;

        public static int Branch(string[] args)
        {
            int A(string k, int d) { int i = Array.IndexOf(args, k); return i >= 0 ? int.Parse(args[i + 1]) : d; }
            int n0 = A("--base", 2000), M = A("--points", 200), K = A("--k", 32), C = A("--cands", 4), B = A("--batch", 10000), seed0 = A("--seed0", 100000000), rs = A("--pick-seed", 12345);
            int oi = Array.IndexOf(args, "--out");
            string outDir = oi >= 0 ? args[oi + 1] : Path.Combine(Program.Work, "branch", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(outDir);
            if (UMode == 0) throw new Exception("--bot ultra か ultra-sample が要る");
            if (K % 2 != 0) throw new Exception("--k は偶数 (半分ずつで選ぶ・測る)");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var log = new StringBuilder();
            Serve = true;   // カーネルと置き場を回をまたいで持つ
            var tb = Setup("branch.log");

            // 1. 元のラン
            var baseIdx = Enumerable.Range(seed0, n0).ToArray();
            var bres = RunGpu(tb, baseIdx, Enumerable.Repeat(-1, n0).ToArray(), 8, log, out double g0, out _, capture: true);
            Console.Write(log); log.Clear();
            int md = LastMaxDec; var ti = LastTI; var tf0 = LastTF0;
            var pts = new List<(int run, int d, int port, int nc, int act, int depth)>();
            int baseVes = 0;
            for (int i = 0; i < n0; i++)
            {
                if (Vesca(bres[i])) baseVes++;
                if (bres[i].end.drv.stop != 0) continue;
                int nd = Math.Min(bres[i].udec, md);
                for (int d = 0; d < nd; d++)
                {
                    long o = ((long)i * md + d) * UltraGpu.TIStride;
                    int nc = ti[o + UltraGpu.TI_NCand];
                    if (nc >= 2) pts.Add((i, d, ti[o + UltraGpu.TI_Port], nc, ti[o + UltraGpu.TI_Act], (int)Math.Round(tf0[(long)i * md + d] * 8)));
                }
            }
            Console.WriteLine($"[branch] 元のラン {n0}・ヴェスカ {100.0 * baseVes / n0:F2}%・候補 2 つ以上の判断 {pts.Count}・GPU {g0:F1} 秒");

            // 2. 場面を選ぶ: 元のランで負けたランの場面を --lost-frac の割合まで多めに取り (勝ち負けが揺れて差が見える)、 集計で元の割合へ重みを戻す
            var rng = new Random(rs);
            int li = Array.IndexOf(args, "--lost-frac"); double lostFrac = li >= 0 ? double.Parse(args[li + 1], System.Globalization.CultureInfo.InvariantCulture) : 0.5;
            var lostSet = new HashSet<int>(Enumerable.Range(0, n0).Where(i => !Vesca(bres[i])));
            var pL = pts.Where(q => lostSet.Contains(q.run)).OrderBy(_ => rng.Next()).ToList();
            var pW = pts.Where(q => !lostSet.Contains(q.run)).OrderBy(_ => rng.Next()).ToList();
            int mL = Math.Min(pL.Count, (int)Math.Round(M * lostFrac)), mW = Math.Min(pW.Count, M - mL);
            var pick = pL.Take(mL).Concat(pW.Take(mW)).ToList();
            double shareL = pL.Count / (double)Math.Max(1, pts.Count);
            double wL = mL > 0 ? shareL / (mL / (double)pick.Count) : 0, wW = mW > 0 ? (1 - shareL) / (mW / (double)pick.Count) : 0;   // 元の割合へ戻す重み
            Console.WriteLine($"[branch] 場面の選び方: 負けたランから {mL}・勝ったランから {mW} (元の割合 負け {100 * shareL:F1}%・重み {wL:F3} / {wW:F3})");

            // 確かめ: 網の手のまま塩を混ぜずに回し直すと、 元のランと同じ終わりになるか (差し替えの口が道を変えないこと)
            {
                int nchk = Math.Min(200, pick.Count); var idx = new int[nchk]; var br = new int[nchk * UltraGpu.BrW];
                for (int j = 0; j < nchk; j++) { var q = pick[j]; idx[j] = baseIdx[q.run]; int o = j * UltraGpu.BrW; br[o + UltraGpu.BR_At] = q.d; br[o + UltraGpu.BR_Choice] = q.act; br[o + UltraGpu.BR_Salt] = 0; }
                var res = RunGpu(tb, idx, Enumerable.Repeat(-1, nchk).ToArray(), 8, log, out _, out _, br: br); log.Clear();
                int same = 0; for (int j = 0; j < nchk; j++) { var a = res[j]; var b = bres[pick[j].run]; if (a.rows.SequenceEqual(b.rows)) same++; }
                Console.WriteLine($"[branch] 確かめ: 網の手・塩なしの回し直し {same}/{nchk} が元のランと全行一致");
                if (same != nchk) Console.WriteLine("[branch] 注意: 回し直しが元のランとずれる (結果は信用できない)");
            }

            // 3. 写しのラン
            var jobs = new List<(int p, int c, int k)>();
            var candOf = new List<int[]>();
            for (int p = 0; p < pick.Count; p++)
            {
                var q = pick[p];
                var cs = Enumerable.Range(0, Math.Min(q.nc, C)).ToList(); if (!cs.Contains(q.act)) cs.Add(q.act);
                candOf.Add(cs.ToArray());
                foreach (int c in cs) for (int k = 0; k < K; k++) jobs.Add((p, c, k));
            }
            Console.WriteLine($"[branch] 場面 {pick.Count}・写しのラン {jobs.Count} (候補 {C} まで × 写し {K})・1 回 {B} ラン");
            var win = new Dictionary<(int p, int c), bool[]>();
            for (int p = 0; p < pick.Count; p++) foreach (int c in candOf[p]) win[(p, c)] = new bool[K];
            int replayBad = 0, shortC = 0, stopped = 0; double gpu = 0;
            for (int f = 0; f < jobs.Count; f += B)
            {
                int m = Math.Min(B, jobs.Count - f);
                var idx = new int[m]; var br = new int[m * UltraGpu.BrW];
                for (int j = 0; j < m; j++)
                {
                    var jb = jobs[f + j]; var q = pick[jb.p];
                    idx[j] = baseIdx[q.run];
                    int o = j * UltraGpu.BrW;
                    br[o + UltraGpu.BR_At] = q.d; br[o + UltraGpu.BR_Choice] = jb.c; br[o + UltraGpu.BR_Salt] = jb.k + 1; br[o + UltraGpu.BR_Policy] = -1;
                }
                var res = RunGpu(tb, idx, Enumerable.Repeat(-1, m).ToArray(), 8, log, out double g, out _, br: br);
                gpu += g; log.Clear();
                for (int j = 0; j < m; j++)
                {
                    var jb = jobs[f + j]; var q = pick[jb.p]; int o = j * UltraGpu.BrW;
                    if (br[o + UltraGpu.BR_Policy] != q.act || br[o + UltraGpu.BR_Nc] != q.nc) replayBad++;   // 頭から回し直して同じ場面に着いたか
                    if (jb.c >= br[o + UltraGpu.BR_Nc]) shortC++;
                    if (res[j].end.drv.stop != 0) stopped++;
                    win[(jb.p, jb.c)][jb.k] = Vesca(res[j]);
                }
                Console.WriteLine($"[branch] {f + m}/{jobs.Count} ラン・GPU 計 {gpu:F0} 秒・経過 {sw.Elapsed.TotalSeconds:F0} 秒");
            }

            // 4. 見積もり
            string[] portName = { "提示", "店", "イベント", "端子" };
            var tsv = new StringBuilder("point\tseed\tbase_lost\tdecision\tport\tdepth\tnc\tpolicy\tbest\tp_policy\tp_best\tgain_crossfit\tz_best_vs_policy\tp_by_cand\n");
            var rows = new List<(int port, int depth, double gain, bool sig, bool policyBest, double w, bool lost)>();
            for (int p = 0; p < pick.Count; p++)
            {
                var q = pick[p]; var cs = candOf[p];
                double P(int c, int par) { var w = win[(p, c)]; int s = 0, n = 0; for (int k = 0; k < K; k++) if (par < 0 || k % 2 == par) { n++; if (w[k]) s++; } return s / (double)n; }
                int Best(int par) => cs.OrderByDescending(c => P(c, par)).ThenBy(c => c == q.act ? 0 : 1).First();   // 同点なら網の手
                double gain = 0.5 * ((P(Best(0), 1) - P(q.act, 1)) + (P(Best(1), 0) - P(q.act, 0)));
                int bAll = Best(-1);
                // 対の差の z (同じ塩 k どうしの差)
                var dif = Enumerable.Range(0, K).Select(k => (win[(p, bAll)][k] ? 1 : 0) - (win[(p, q.act)][k] ? 1 : 0)).ToArray();
                double mu = dif.Average(), sd = Math.Sqrt(dif.Select(x => (x - mu) * (x - mu)).Sum() / Math.Max(1, K - 1)), z = sd > 0 ? mu / (sd / Math.Sqrt(K)) : 0;
                bool lost = lostSet.Contains(q.run);
                rows.Add((q.port, q.depth, gain, z > 2.5, bAll == q.act, lost ? wL : wW, lost));
                tsv.AppendLine($"{p}\t{baseIdx[q.run]}\t{(lost ? 1 : 0)}\t{q.d}\t{portName[q.port]}\t{q.depth}\t{q.nc}\t{q.act}\t{bAll}\t{P(q.act, -1):F3}\t{P(bAll, -1):F3}\t{gain:F4}\t{z:F2}\t" + string.Join(",", cs.Select(c => $"{c}:{P(c, -1):F3}")));
            }
            File.WriteAllText(Path.Combine(outDir, "points.tsv"), tsv.ToString(), new UTF8Encoding(false));

            var sum = new StringBuilder();
            sum.AppendLine($"分岐の先読みの診断・重み {UWeights}・BOT {BotName}・シード {seed0}〜");
            sum.AppendLine($"元のラン {n0} (ヴェスカ {100.0 * baseVes / n0:F2}%・1 ランの判断 平均 {bres.Average(g => g.udec):F1})・場面 {pick.Count}・候補 {C} まで・写し {K}・写しのラン {jobs.Count}・GPU {gpu:F0} 秒・全体 {sw.Elapsed.TotalSeconds:F0} 秒");
            sum.AppendLine($"確かめ: 回し直して同じ場面に着かなかった写し {replayBad}・候補が足りない {shortC}・止まった {stopped}");
            void Line(string nm, IEnumerable<(int port, int depth, double gain, bool sig, bool policyBest, double w, bool lost)> g0r)
            {
                var g = g0r.ToList(); if (g.Count == 0) return;
                // 重みつきの平均と、 その標準誤差 (重みつきの分散 / 実効の数)
                double W = g.Sum(x => x.w); if (W <= 0) return;
                double m = g.Sum(x => x.w * x.gain) / W;
                double v = g.Sum(x => x.w * x.w * (x.gain - m) * (x.gain - m)) / (W * W);
                double Wf(Func<(int port, int depth, double gain, bool sig, bool policyBest, double w, bool lost), bool> f) => 100.0 * g.Where(f).Sum(x => x.w) / W;
                var gl = g.Where(x => x.lost).ToList(); var gw = g.Where(x => !x.lost).ToList();
                sum.AppendLine($"  {nm}: 場面 {g.Count} (負け {gl.Count}・勝ち {gw.Count})・最良の手に替えた時の伸び (偏りなし・重みで元の割合) {100 * m:F3} ± {100 * Math.Sqrt(v):F3} pp/判断"
                    + $" [負けたランの場面 {(gl.Count > 0 ? 100 * gl.Average(x => x.gain) : 0):F2}・勝ったランの場面 {(gw.Count > 0 ? 100 * gw.Average(x => x.gain) : 0):F2}]・網の手が一番 {Wf(x => x.policyBest):F0}%・はっきり良い手がある {Wf(x => x.sig):F1}%");
            }
            Line("全体", rows);
            foreach (var gp in rows.GroupBy(r => r.port).OrderBy(x => x.Key)) Line("口 " + portName[gp.Key], gp);
            foreach (var gd in rows.GroupBy(r => r.depth).OrderBy(x => x.Key)) Line("深さ " + gd.Key, gd);
            sum.AppendLine("読み方: 伸びは「その 1 回の判断だけを、 写しで一番良かった手に替えた時の、 ヴェスカの撃破率の増え」。 半分で選び残り半分で測るので、 運の上振れは入らない (雑音で負にもなる)。");
            sum.AppendLine("  1 ランの判断の数を掛けた値は、 判断どうしが独立に足し合わさる時の上限の目安で、 実際の伸びはそれより小さい。");
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), sum.ToString(), new UTF8Encoding(false));
            Console.Write(sum);
            Console.WriteLine($"[branch] 書いた所: {outDir}");
            return 0;
        }

        static bool Vesca(GpuRun g) => g.end.drv.sawRift != 0;   // 行を書く所の印 (RunGpu が行を持つ時は行と同じかを確かめている)
    }
}
