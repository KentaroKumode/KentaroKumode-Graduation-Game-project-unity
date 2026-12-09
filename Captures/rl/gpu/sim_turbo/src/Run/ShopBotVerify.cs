// [F-shop] 店の部屋の突き合わせ: 本物の記録 (--run-ref … --full) の行 MapNavigation > ShopVisit の RunSt を GPU の ShopBot.Visit に渡し、
// 次の行 ShopVisit > MapNavigation の RunSt と全部の欄 (入れ子の構造体も) を比べる。
//   --verify-run-shop <記録> [<記録> …] [--show N] [--bench 店数]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using AutoTest;
using GameLoop;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;

namespace GpuSim
{
    public static class ShopBotVerify
    {
        static void Kernel(Index1D i, ArrayView<RunSt> st, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, int n)
        {
            RunSt s = st[i];
            ShopBot.Visit(ref s, RT, RK, PT, ST, default(UltraCtx));
            st[i] = s;
        }

        static void KernelBench(Index1D i, ArrayView<RunSt> st, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, int n, ArrayView<int> sink)
        {
            RunSt s = st[i % n];
            ShopBot.Visit(ref s, RT, RK, PT, ST, default(UltraCtx));
            sink[i] = s.coins;
        }

        /// <summary>構造体の全部の欄を比べ、 最初に食い違った欄の道を返す (float はビットで)。</summary>
        public static string Diff(object a, object b, string path)
        {
            var t = a.GetType();
            if (t.IsPrimitive)
            {
                if (a is float fa) return BitConverter.SingleToInt32Bits(fa) == BitConverter.SingleToInt32Bits((float)b) ? null : $"{path}: 本物 {fa} GPU {b}";
                return a.Equals(b) ? null : $"{path}: 本物 {Fmt(a)} GPU {Fmt(b)}";
            }
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var d = Diff(f.GetValue(a), f.GetValue(b), path.Length == 0 ? f.Name : path + "." + f.Name);
                if (d != null) return d;
            }
            return null;
        }

        static string Fmt(object v) => v is ulong u ? "0x" + u.ToString("X") : v.ToString();

        static string ShelfText(ref ShopSt sh)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < sh.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref sh, i);
                int k = ShopGpu.SlotKind(v), id = ShopGpu.SlotId(v);
                string nm = id < 0 ? "-" : k == ShopGpu.KindCons ? RunTables.NameByConsId[id] : k == ShopGpu.KindDice ? RunTables.NameByDieId[id] : RunTables.NameByItemId[id];
                sb.Append($" [{i}]{nm}:{ShopGpu.SlotPrice(v)}{(ShopGpu.SlotDiscPct(v) > 0 ? "(-" + ShopGpu.SlotDiscPct(v) + "%)" : "")}{(ShopGpu.SlotSold(v) ? "売" : "")}");
            }
            sb.Append(" | 端子");
            for (int i = 0; i < sh.termCount; i++) { int ts = ShopGpu.GetTermRaw(ref sh, i); sb.Append($" {RunTables.NameByTermId[ShopGpu.TermTid(ts)]}:{ShopGpu.TermPrice(ts)}{(ShopGpu.TermSold(ts) ? "売" : "")}"); }
            sb.Append($" | リロール {sh.rerollCount}");
            return sb.ToString();
        }

        static string Owned(ref RunSt s)
        {
            var l = new List<string>();
            for (int i = 0; i < s.nfx; i++) l.Add(RunTables.NameByItemId[RunStOps.GetFx(ref s, i)]);
            var c = new List<string>();
            for (int k = 0; k < RunTables.RT[RTI.N_Cons]; k++) { int n = RunStOps.GetCons(ref s, k); if (n > 0) c.Add(RunTables.NameByConsId[k] + "×" + n); }
            return "秘宝 " + string.Join("・", l) + " / 消耗品 " + string.Join("・", c) + $" / 金 {s.coins} 物資 {s.provision}/{s.provisionCap} 素材 {s.weaponMaterials} 山札 {s.deckCount}";
        }

        public static int Run(string[] args)
        {
            var files = new List<string>(); int show = 3, bench = 0; string trace = null;
            for (int a = 1; a < args.Length; a++)
            {
                if (args[a] == "--show") show = int.Parse(args[++a]);
                else if (args[a] == "--bench") bench = int.Parse(args[++a]);
                else if (args[a] == "--trace") trace = args[++a];   // "<ラン>:<行>" の店だけ GPU の手順を出す
                else files.Add(args[a]);
            }
            RunRef.InitReal(Path.Combine(Program.Work, "shopverify.log"));
            var ar = RunRef.MakeRunner(0, 1, Path.Combine(RunRef.DataRoot, "out_shopverify"));
            ar.Begin(); ar.StopAllCoroutines();
            UnityEngine.Debug.unityLogger.logEnabled = false;
            MetaProgression.MetaProgressManager.Instance?.ResetAll();
            MetaAllocationPresets.ApplyLoadout(ar.rankMarginWorkerSpec, "gpu_ref");
            LearnedPriorityProvider.SwitchToChallengeScore(ar.botLearningBandOverride >= 0 ? ar.botLearningBandOverride : 0);
            TermBotTables.Check(ar); PassBotTables.Check(); ShopBotTables.Check(ar);
            RunTables.Build(); PassBotTables.Build(); ShopBotTables.Build(ar);

            // 店の対 (入口, 出口) を集める
            var ins = new List<RunSt>(); var outs = new List<RunSt>(); var where = new List<string>();
            int runs = 0, robbery = 0, junk = 0; var swAll = Stopwatch.StartNew();
            foreach (var f in files)
            {
                var rs = RunRef.Load(f, out _); RunRef.LoadFull(f + ".full", rs);
                runs += rs.Count;
                foreach (var r in rs)
                    for (int k = 0; k + 1 < r.snaps.Count; k++)
                    {
                        int pv = r.rows[k * RunRef.Run.RowW], ph = r.rows[k * RunRef.Run.RowW + 1];
                        if (pv != (int)GameManager.GamePhase.MapNavigation || ph != (int)GameManager.GamePhase.ShopVisit) continue;
                        int pv2 = r.rows[(k + 1) * RunRef.Run.RowW], ph2 = r.rows[(k + 1) * RunRef.Run.RowW + 1];
                        if (pv2 != (int)GameManager.GamePhase.ShopVisit || ph2 != (int)GameManager.GamePhase.MapNavigation) { robbery++; continue; }
                        if (r.snaps[k].runOver == ShopRef.JunkPassive || r.snaps[k].runOver == ShopRef.JunkCons) { junk++; Console.WriteLine($"  外した: ラン {r.index} 行 {k} runOver {r.snaps[k].runOver} junk {r.snaps[k].junk.n}"); continue; }
                        if (trace != null && trace != $"{r.index}:{k}") continue;
                        ins.Add(r.snaps[k]); outs.Add(r.snaps[k + 1]); where.Add($"{Path.GetFileName(f)} ラン {r.index} 行 {k}");
                    }
            }
            int n = ins.Count;
            Console.WriteLine($"[shop] {runs} ラン・店 {n} (店の後が地図でない {robbery}・秘宝の並びに秘宝でない品があり外した {junk})・準備 {swAll.Elapsed.TotalSeconds:F1} 秒");
            if (n == 0) return 1;

            // --trace: CPU の ILGPU で 1 店だけ回し、 手順を Interop.WriteLine で出す (CUDA の読み込みを待たない)
            using var ctx = trace != null ? Context.Create(b => b.CPU().IOOperations()) : Gpu.NewContext();
            using var dev = trace != null ? (Accelerator)ctx.CreateCPUAccelerator(0) : ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dRT = dev.Allocate1D(RunTables.RT); using var dRK = dev.Allocate1D(RunTables.RKTable);
            if (trace != null) ShopBotTables.ST[SBI.H_Trace] = 1;
            using var dPT = dev.Allocate1D(PassBotTables.PT); using var dST = dev.Allocate1D(ShopBotTables.ST);
            using var dS = dev.Allocate1D(ins.ToArray());
            var k1 = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, int>(Kernel);
            Console.WriteLine($"[shop] カーネルの読み込みまで {swAll.Elapsed.TotalSeconds:F1} 秒");
            var sw = Stopwatch.StartNew();
            k1(n, dS.View, dRT.View, dRK.View, dPT.View, dST.View, n); dev.Synchronize();
            double first = sw.Elapsed.TotalSeconds;
            var got = dS.GetAsArray1D();

            int ok = 0, shown = 0; var byField = new Dictionary<string, int>();
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                string d = Diff(outs[i], got[i], "");
                if (d == null) { ok++; continue; }
                string fld = d.Substring(0, d.IndexOf(':'));
                byField[fld] = byField.TryGetValue(fld, out int c) ? c + 1 : 1;
                if (shown++ < show)
                {
                    var a = ins[i]; var e = outs[i]; var g = got[i];
                    sb.AppendLine($"--- {where[i]}: {d}");
                    sb.AppendLine($"  入口: 深さ {a.depth} 画面の層 {a.currentFloor} {Owned(ref a)}");
                    sb.AppendLine($"  棚  :{ShelfText(ref a.shop)}");
                    sb.AppendLine($"  本物: {Owned(ref e)}");
                    sb.AppendLine($"  GPU : {Owned(ref g)}");
                }
            }
            string line = $"[shop] 店 {n}: 一致 {ok} / 食い違い {n - ok}・GPU 初回 {first:F2} 秒 (JIT 込み)" + (byField.Count > 0 ? "・欄: " + string.Join(" ", byField.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")) : "");
            Console.WriteLine(line); Console.Write(sb.ToString());

            if (bench > 0)
            {
                using var dSink = dev.Allocate1D<int>(bench);
                using var dS2 = dev.Allocate1D(ins.ToArray());
                var k2 = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, int, ArrayView<int>>(KernelBench);
                k2(Math.Min(bench, 1024), dS2.View, dRT.View, dRK.View, dPT.View, dST.View, n, dSink.View); dev.Synchronize();
                // 1 回の起動を 0.1 秒の目安で刻む
                int chunk = 8192; long done = 0; double maxLaunch = 0; var swb = Stopwatch.StartNew();
                while (done < bench)
                {
                    int m = (int)Math.Min(chunk, bench - done);
                    var t0 = swb.Elapsed.TotalSeconds;
                    k2(m, dS2.View, dRT.View, dRK.View, dPT.View, dST.View, n, dSink.View); dev.Synchronize();
                    double dt = swb.Elapsed.TotalSeconds - t0; if (dt > maxLaunch) maxLaunch = dt;
                    done += m;
                    if (dt < 0.025 && chunk < (1 << 22)) chunk *= 2; else if (dt > 0.1 && chunk > 1024) chunk /= 2;
                }
                double sec = swb.Elapsed.TotalSeconds;
                string bl = $"[shop] 速さ: {bench} 店 {sec:F2} 秒 = {bench / sec:F0} 店/秒 (GPU・1 本 = 1 店・最長の起動 {maxLaunch:F3} 秒)";
                Console.WriteLine(bl); line += "\n" + bl;
            }
            File.WriteAllText(Path.Combine(Program.Work, "out_shop.txt"), line + "\n" + sb, new UTF8Encoding(false));
            return ok == n ? 0 : 1;
        }
    }
}
