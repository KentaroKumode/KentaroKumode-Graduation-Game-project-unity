// 段取り 5 (流れ F・担当 post): 戦闘の後の区切りの突き合わせ。 本物の記録 (--run-ref … --full) の CombatEnd (局面 100) の行の RunSt と付け札を GPU に渡し、
// PostCombat.Step を局面ごとに回して、 続く行 (Combat > BattleResult・BattleResult > …・Reward > …) の RunSt の要約のハッシュと比べる。
//   --verify-post <記録> [ラン数の上限]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using GameLoop;
using ILGPU;
using ILGPU.Runtime;
using AutoTest;

namespace GpuSim
{
    /// <summary>本物の側: CombatEnd の付け札に足す場の情報 (RunRef の OnCombatEnd から呼ぶ)。</summary>
    public static class PostRef
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static FieldInfo _evF, _fmF;

        /// <summary>〈嵐読みの風見鶏〉: 勝ちの不安定化 (〈防嵐の天幕〉の半分込み) を足した後に、 今いる点が嵐の中か (区切りの突き合わせは地図を持たないので本物で数える)。</summary>
        static int VaneStorm(GameManager gm, MapSystem.FreeMove.FreeMapSim sim, RunState r, MapSystem.MapNode node)
        {
            if (sim.Dead) return 0;
            bool elite = node.EffectiveType == MapSystem.TileType.EliteBattle && !gm.InFamiliarCombat;
            int pts = MapSystem.FreeMove.Instability.PointsOf(gm.InPursuerCombat ? MapSystem.FreeMove.InstabilitySource.Pursuer
                : elite ? MapSystem.FreeMove.InstabilitySource.Elite : MapSystem.FreeMove.InstabilitySource.Battle);
            int cut = 0;
            if (r.OwnsPassive(ItemIds.MacroTent) && pts > 0)
            {
                int uses = r.tentDepth != r.Depth ? 0 : r.tentUses;
                if (uses < GameManager.TentActions) cut = pts - pts / 2;
            }
            int p2 = Math.Max(0, sim.Instability + pts - cut);
            var sched = (MapSystem.FreeMove.Storm.Schedule)typeof(MapSystem.FreeMove.FreeMapSim).GetProperty("StormSched", P).GetValue(sim);
            bool inS = sim.StormMode && sim.Me >= 0 && sim.Me < sim.Layout.Count
                       && MapSystem.FreeMove.Storm.InStorm(sim.Layout, sim.Me, MapSystem.FreeMove.Instability.TimeOf(p2, sim.Floor), sched);
            return inS ? PostCombat.CVaneStorm : 0;
        }

        public static string Tag(GameManager gm)
        {
            _evF ??= typeof(GameManager).GetField("returnToMapAfterEventCombat", P);
            _fmF ??= typeof(GameManager).GetField("inFalseMerchantCombat", P);
            var r = gm.Run; var mm = MapSystem.MapManager.Instance; var node = mm?.CurrentNode;
            int c = 0;
            if (node != null) c |= PostCombat.CNode;
            if ((bool)_evF.GetValue(gm)) c |= PostCombat.CEvent;
            if ((bool)_fmF.GetValue(gm)) c |= PostCombat.CFalseMerchant;
            if (gm.InPursuerCombat) c |= PostCombat.CPursuer;
            if (gm.InFamiliarCombat) c |= PostCombat.CFamiliar;
            if (r != null && r.shopRobberyInProgress) c |= PostCombat.CRobbery;
            var sim = gm.FreeMap;
            if (sim != null && sim.InstabilityMode) c |= PostCombat.CInstMode;
            if (sim != null && sim.InStorm(sim.Me)) c |= PostCombat.CInStorm;
            if (sim != null && sim.InstabilityMode && node != null && r != null) c |= VaneStorm(gm, sim, r, node);
            string ce = gm.CurrentEnemy?.id;
            if (ce == BossIds.Layer6Ash) c |= PostCombat.CAshKing;
            if (ce == BossIds.Layer5Hidden) c |= PostCombat.CHidden5;
            if (ce != null && ce.StartsWith(BossIds.Layer7Prefix)) c |= PostCombat.CLayer7;
            string cme = CombatSystem.CombatManager.Instance?.CurrentEnemy?.id;
            if (cme != null && cme.StartsWith(BossIds.Layer7Prefix)) c |= PostCombat.CL7Lose;
            if (RunSpec.Current != null) c |= PostCombat.CRunSpec;
            if ((r != null && r.pendingTerminalOffer != null && r.pendingTerminalOffer.Count > 0) || gm.PendingEventTerminalOffers.Count > 0) c |= PostCombat.CPendTerm;
            int nt = node != null ? (int)node.type : -1, et = node != null ? (int)node.EffectiveType : -1;
            int enc = BitConverter.SingleToInt32Bits(gm.CurrentEncounterRewardMultiplier);
            int pcd = gm.ActiveModifier != null ? gm.ActiveModifier.postCombatDamage : 0;
            return $";post={c},{nt},{et},{enc},{pcd}";
        }
    }

    public static class PostVerify
    {
        const int MaxOut = 3;

        static void Kernel(Index1D i, ArrayView<RunSt> st, ArrayView<PostCombatOut> co, ArrayView<PostCtx> cx,
            ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> PC, ArrayView<int> ML, ArrayView<RunSt> outS, ArrayView<int> outR)
        {
            RunSt s = st[i];
            PostCombatOut o = co[i]; PostCtx x = cx[i];
            int j = 0;
            for (; j < MaxOut; j++)
            {
                if (s.phase != RunPhase.Combat && s.phase != RunPhase.BattleResult && s.phase != RunPhase.Reward) break;
                int r = PostCombat.Step(ref s, o, x, RT, RK, PT, PC, ML, -1, default(UltraCtx));
                outS[i * MaxOut + j] = s;
                if (r != 0) { outR[i * 2] = j; outR[i * 2 + 1] = r; return; }
            }
            outR[i * 2] = j; outR[i * 2 + 1] = 0;
        }

        static Dictionary<string, string> ParseTag(string t)
        {
            var d = new Dictionary<string, string>();
            foreach (var kv in t.Split(';')) { int e = kv.IndexOf('='); if (e > 0) d[kv.Substring(0, e)] = kv.Substring(e + 1); }
            return d;
        }

        public static int Run(string file, int maxRuns)
        {
            var sw0 = Stopwatch.StartNew();
            RunRef.InitReal(Path.Combine(Program.Work, "postverify.log"));
            var ar = RunRef.MakeRunner(0, 1, Path.Combine(RunRef.DataRoot, "out_postverify"));
            ar.Begin(); ar.StopAllCoroutines();
            UnityEngine.Debug.unityLogger.logEnabled = false;
            MetaProgression.MetaProgressManager.Instance?.ResetAll();
            MetaAllocationPresets.ApplyLoadout(ar.rankMarginWorkerSpec, "gpu_ref");
            LearnedPriorityProvider.SwitchToChallengeScore(ar.botLearningBandOverride >= 0 ? ar.botLearningBandOverride : 0);
            TermBotTables.Check(ar); PassBotTables.Check();
            RunTables.Build(); PassBotTables.Build(); PostTables.Build();
            var RT = RunTables.RT; var PT = PassBotTables.PT; var PC = PostTables.PC;

            var runs = RunRef.Load(file, out _);
            RunRef.LoadFull(file + ".full", runs);
            if (maxRuns > 0 && runs.Count > maxRuns) runs = runs.Take(maxRuns).ToList();

            // 部屋 (CombatEnd の行) を集める
            var sts = new List<RunSt>(); var cos = new List<PostCombatOut>(); var cxs = new List<PostCtx>();
            var where = new List<(int run, int row)>();
            int nRows = 0;
            foreach (var r in runs)
            {
                int nr = r.rows.Count / RunRef.Run.RowW; nRows += nr;
                for (int k = 0; k < nr; k++)
                {
                    if (r.rows[k * RunRef.Run.RowW + 1] != RunRef.CombatEndPhase) continue;
                    var d = ParseTag(r.tags[k]);
                    int I(string n) => int.Parse(d[n], CultureInfo.InvariantCulture);
                    var o = new PostCombatOut { won = I("won"), fled = I("fled"), turns = I("turns"), php = I("php"), ehp = I("ehp"), emax = I("emax"), dealt = I("dealt"),
                        taken = I("taken"), heal = I("heal"), shield = I("shield"), hp0 = I("hp0"), elite = I("elite"), death = I("death") };
                    var pp = d["post"].Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                    var x = new PostCtx { ctx = pp[0], nodeType = pp[1], effType = pp[2], encMulBits = pp[3], enemyId = 0 };
                    var s0 = r.snaps[k];
                    if (s0.depth >= 0 && s0.depth <= 8 && PC[PCI.PostDmg + s0.depth] != pp[4]) throw new Exception($"層のデバフの戦闘後ダメージが表と違う: 深さ {s0.depth} 表 {PC[PCI.PostDmg + s0.depth]} 本物 {pp[4]}");
                    sts.Add(s0); cos.Add(o); cxs.Add(x); where.Add((r.index, k));
                }
            }
            int n = sts.Count;
            Console.WriteLine($"[post] {runs.Count} ラン・行 {nRows}・戦闘の終わり {n}・準備 {sw0.Elapsed.TotalSeconds:F1} 秒");

            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dRT = dev.Allocate1D(RT); using var dRK = dev.Allocate1D(RunTables.RKTable); using var dPT = dev.Allocate1D(PT); using var dPC = dev.Allocate1D(PC); using var dML = dev.Allocate1D(new int[1]);
            using var dS = dev.Allocate1D(sts.ToArray()); using var dCo = dev.Allocate1D(cos.ToArray()); using var dCx = dev.Allocate1D(cxs.ToArray());
            using var dOS = dev.Allocate1D<RunSt>(n * MaxOut); using var dOR = dev.Allocate1D<int>(n * 2);
            var k1 = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<PostCombatOut>, ArrayView<PostCtx>,
                ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>>(Kernel);
            k1(n, dS.View, dCo.View, dCx.View, dRT.View, dRK.View, dPT.View, dPC.View, dML.View, dOS.View, dOR.View); dev.Synchronize();   // 準備 (JIT)
            var sw = Stopwatch.StartNew();
            k1(n, dS.View, dCo.View, dCx.View, dRT.View, dRK.View, dPT.View, dPC.View, dML.View, dOS.View, dOR.View); dev.Synchronize();
            double gsec = sw.Elapsed.TotalSeconds;
            var outS = dOS.GetAsArray1D(); var outR = dOR.GetAsArray1D();

            var byRun = runs.ToDictionary(r => r.index);
            int ok = 0, bad = 0, stopped = 0, rowsOk = 0, handed = 0; var handN = new Dictionary<string, int>();
            var stopN = new int[PostCombat.NStops]; var stopTrans = new Dictionary<string, int>(); var endN = new Dictionary<string, int>();
            var diffN = new Dictionary<string, int>(); var sb = new System.Text.StringBuilder(); int shown = 0;
            string PN(int p) => p == RunRef.CombatEndPhase ? "CombatEnd" : ((GameManager.GamePhase)p).ToString();
            for (int i = 0; i < n; i++)
            {
                var (ri, k) = where[i]; var r = byRun[ri];
                int produced = outR[i * 2], why = outR[i * 2 + 1];
                string diff = null; int j = 0; bool handoff = false;
                for (; j < produced + (why != 0 ? 1 : 0) && j < MaxOut; j++)
                {
                    if (why != 0 && j == produced) break;   // 止まった Step の出力は比べない
                    int row = k + 1 + j;
                    if (row * RunRef.Run.RowW >= r.rows.Count) { diff = "本物の行が尽きた"; break; }
                    int b = row * RunRef.Run.RowW;
                    var g = outS[i * MaxOut + j];
                    ulong hr = (uint)r.rows[b + 4] | ((ulong)(uint)r.rows[b + 5] << 32);
                    ulong hg = RunSum.Hash(ref g);
                    if (hr != hg && g.post.flushArrival != 0 && r.rows[b + 1] != RunPhase.MapNavigation) { handoff = true; break; }   // 着いた点の起動 (取りまとめ役) まで本物が進んだ
                    if (hr != hg)
                    {
                        var rs = r.snaps[row];
                        diff = $"行 {PN(r.rows[b])}>{PN(r.rows[b + 1])}: " + (RunRefHarness.Compare(in rs, in g) ?? "Compare は一致 (ハッシュの他の欄)") + FieldDiff(rs, g);
                        break;
                    }
                    rowsOk++;
                }
                if (handoff)
                {
                    int b = (k + 1 + j) * RunRef.Run.RowW;
                    string key = $"着いた点の起動へ @ {PN(r.rows[b])}>{PN(r.rows[b + 1])}"; handN[key] = handN.TryGetValue(key, out int v) ? v + 1 : 1; handed++;
                    continue;
                }
                if (diff == null && why != 0)
                {
                    stopped++; stopN[why]++;
                    int b = (k + 1 + produced) * RunRef.Run.RowW;
                    string tr = b < r.rows.Count ? $"{PN(r.rows[b])}>{PN(r.rows[b + 1])}" : "?";
                    string key = PostCombat.StopNames[why] + " @ " + tr; stopTrans[key] = stopTrans.TryGetValue(key, out int v) ? v + 1 : 1;
                    continue;
                }
                if (diff == null)
                {
                    // 部屋の終わり: GPU の最後の局面と本物の次の行の局面
                    int last = k + produced; int b = last * RunRef.Run.RowW;
                    var g = outS[i * MaxOut + produced - 1];
                    if (b < r.rows.Count && r.rows[b + 1] != g.phase) diff = $"終わりの局面: 本物 {PN(r.rows[b + 1])} GPU {PN(g.phase)}";
                    else { ok++; string e = PN(g.phase); endN[e] = endN.TryGetValue(e, out int v) ? v + 1 : 1; continue; }
                }
                bad++;
                string dk = diff.Split(':')[0] + ":" + (diff.Split(':').Length > 1 ? diff.Split(':')[1].Split('=')[0] : "");
                diffN[dk] = diffN.TryGetValue(dk, out int dv) ? dv + 1 : 1;
                if (shown++ < 8) sb.AppendLine($"  ラン {ri} 行 {k} ({cos[i].won}/{cos[i].fled}・点 {cxs[i].nodeType}/{cxs[i].effType}・ctx {cxs[i].ctx}): {diff}");
            }
            var res = new System.Text.StringBuilder();
            res.AppendLine($"[post] 部屋 {n}: 一致 {ok}・食い違い {bad}・見張りで止めた {stopped}・着いた点の起動へ渡した {handed}・一致した行 {rowsOk}・GPU {n / gsec:F0} 部屋/秒 ({gsec * 1000:F2} ms)");
            res.AppendLine("  終わり: " + string.Join(" ", endN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (handed > 0) res.AppendLine("  渡した: " + string.Join(" / ", handN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            res.AppendLine("  止めた: " + string.Join(" / ", stopTrans.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (bad > 0) { res.AppendLine("  食い違いの種類: " + string.Join(" / ", diffN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}"))); res.Append(sb); }
            Console.Write(res.ToString());
            File.WriteAllText(Path.Combine(Program.Work, "out_post_" + Path.GetFileNameWithoutExtension(file) + ".txt"), res.ToString(), new System.Text.UTF8Encoding(false));
            return bad == 0 ? 0 : 1;
        }

        /// <summary>ハッシュに入る欄のうち、 Compare が見ない物の食い違い。</summary>
        static string FieldDiff(RunSt a, RunSt b)
        {
            var l = new List<string>();
            void C(string n, long x, long y) { if (x != y) l.Add($"{n} {x}/{y}"); }
            C("phase", a.phase, b.phase); C("php", a.php, b.php); C("coins", a.coins, b.coins); C("mat", a.weaponMaterials, b.weaponMaterials); C("prov", a.provision, b.provision);
            C("tBuff0", (long)a.tBuff0, (long)b.tBuff0); C("tDebuff0", (long)a.tDebuff0, (long)b.tDebuff0); C("conv", a.convictionStage, b.convictionStage);
            C("l6", a.layer6Unlocked, b.layer6Unlocked); C("l7", a.layer7Unlocked, b.layer7Unlocked); C("flags", (long)a.ownedFlags, (long)b.ownedFlags);
            C("termUp", a.terminalUpgrades, b.terminalUpgrades); C("lock", a.lockCount, b.lockCount);
            for (int k = 0; k < RK.CountUnindexed; k++) { int x = RunRng.GetCnt(ref a.rng, k), y = RunRng.GetCnt(ref b.rng, k); if (x != y) l.Add($"rng[{RK.KeyNames[k]}] {x}/{y}"); }
            return l.Count == 0 ? "" : "  (本物/GPU: " + string.Join(", ", l) + ")";
        }
    }
}
