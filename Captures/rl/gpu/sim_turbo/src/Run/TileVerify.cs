// 段取り 5 (流れ F・担当 tile): 区切りの突き合わせ。 本物の記録 (GPUSIM_ARRIVAL=1 の --run-ref … --full) の行の RunSt を GPU に渡し、
//   ランの始まり (Title > MapNavigation の行をラン番号だけから作る)・小部屋 (TreasureOpen / RestStop / FloorClear / RiftChoice … の行から 1 手)・
//   点に着いた所 (擬似の行 101 から ActivateArrival) を回して、 次の行の RunSt (要約のハッシュ・Compare・地図の中身) と比べる。
//   地図は CPU で (ラン番号, 深さ) から作る (GameRng.BeginRun → MapGenerator.Generate → FreeMapSim → MapLayoutBuilder.PackInto)。
//   --verify-tile <記録> [ラン数の上限]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using GameLoop;
using ILGPU;
using ILGPU.Runtime;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public static class TileVerify
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const int KStart = 0, KStep = 1, KArrive = 2;
        static readonly int[] Depths = { 0, 1, 3, 5, 6, 7 };

        static void Kernel(Index1D i, ArrayView<RunSt> st, ArrayView<int> kind, ArrayView<int> arg, ArrayView<int> arg2, ulong master,
            ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, ArrayView<RunSt> outS, ArrayView<int> outR)
        {
            RunSt s = st[i];
            int r;
            int k = kind[i];
            if (k == KStart) r = RunStart.Begin(ref s, master, arg[i], arg2[i], RT, RK, PT, TT, ML);
            else if (k == KStep) r = TileRoom.Step(ref s, arg[i], RT, RK, PT, TT, ML);
            else r = TileRoom.Arrive(ref s, arg[i], RT, RK, PT, TT, ML, default(UltraCtx));
            outS[i] = s; outR[i] = r;
        }

        /// <summary>AutoRunner.RunOne が GameHooks へ入れる地図の作りの口 (地図を CPU で作る前に同じ値にする)。</summary>
        public static void ApplyMapHooks(AutoTest.AutoRunner ar)
        {
            object F(string n) => typeof(AutoTest.AutoRunner).GetField(n, P)?.GetValue(ar) ?? throw new Exception("AutoRunner の欄が無い: " + n);
            GameHooks.PursuerLeavesTerritory = (bool)F("pursuerLeavesTerritory");
            GameHooks.TerritoryTreasure = (TerritoryTreasureKind)F("territoryTreasure");
            GameHooks.TerritoryKeepBypass = (bool)F("territoryKeepBypass");
            GameHooks.AshKingBeatenEver = (bool)F("ashKingBeatenEver");
            GameHooks.ToilMode = (EventSystem.TimedEffects.ToilMode)F("toilMode");
            GameHooks.StormEnabled = (bool)F("stormEnabled");
            GameHooks.StormClock = (StormClock)F("stormClock");
        }

        sealed class Wallet : IFreeMapWallet
        {
            public int Provision { get; set; } = 10;
            public int Hp { get; set; } = 100;
            public void SpendProvision(int amount) { Provision = Math.Max(0, Provision - amount); }
            public bool PayHp(int amount) { Hp = Math.Max(0, Hp - amount); return Hp <= 0; }
        }

        /// <summary>(ラン番号, 深さ) の地図を ML の slot 番目に作る。 層は深さの順に同じ乱数の塩から作る (本物のランと同じ順)。</summary>
        public static void BuildLayouts(int[] ml, int slot0, int runIndex)
        {
            GameRng.BeginRun(runIndex);
            for (int di = 0; di < Depths.Length; di++)
            {
                int d = Depths[di];
                var map = MapGenerator.Generate(d);
                if (!map.IsFreeMap) throw new Exception("航行の層でない: " + d);
                bool withFoe = FloorPlan.HasWanderer(d);
                var sim = new FreeMapSim(map.layout, new Wallet(), withFoe, withFoe ? FoeProfile.ForFloor(d) : null, null, FreeMapPerks.None);
                sim.ConfigureTerritory(!GameHooks.PursuerLeavesTerritory, GameHooks.TerritoryTreasure != TerritoryTreasureKind.None, GameHooks.TerritoryKeepBypass);
                sim.ConfigureStorm(GameHooks.StormClock);
                foreach (var n in map.GetAllNodes())
                {
                    if (n.type == TileType.Mystery || n.resolvedType != null) throw new Exception("[F-tile] ？マスがある (移していない)");
                    if (n.isFalseMerchant) throw new Exception("[F-tile] 偽の商人がある (移していない)");
                }
                MapLayoutBuilder.PackInto(ml, slot0 + di, map, sim);
            }
        }

        public static int SlotOf(int runSlot, int depth) => runSlot * Depths.Length + Array.IndexOf(Depths, depth);

        static string PN(int p) => p == RunRef.CombatEndPhase ? "CombatEnd" : p == RunRef.ArrivalPhase ? "Arrival" : p == RunRef.ArrivalEndPhase ? "ArrivalEnd" : p == RunRef.StartPhase ? "Start" : ((GameManager.GamePhase)p).ToString();

        public static int Run(string file, int maxRuns)
        {
            var sw0 = Stopwatch.StartNew();
            RunRef.InitReal(Path.Combine(Program.Work, "tileverify.log"));
            var ar = RunRef.MakeRunner(0, 1, Path.Combine(RunRef.DataRoot, "out_tileverify"));
            ar.Begin(); ar.StopAllCoroutines();
            UnityEngine.Debug.unityLogger.logEnabled = false;
            MetaProgression.MetaProgressManager.Instance?.ResetAll();
            AutoTest.MetaAllocationPresets.ApplyLoadout(ar.rankMarginWorkerSpec, "gpu_ref");
            AutoTest.LearnedPriorityProvider.SwitchToChallengeScore(ar.botLearningBandOverride >= 0 ? ar.botLearningBandOverride : 0);
            TermBotTables.Check(ar); PassBotTables.Check();
            ApplyMapHooks(ar);
            RunTables.Build(); PassBotTables.Build(); TileTables.Build(ar);
            var RT = RunTables.RT; var PT = PassBotTables.PT; var TT = TileTables.TT;
            Console.WriteLine("[tile] TT: " + string.Join(",", TT.Take(40)));

            var runs = RunRef.Load(file, out ulong master);
            RunRef.LoadFull(file + ".full", runs);
            if (maxRuns > 0 && runs.Count > maxRuns) runs = runs.Take(maxRuns).ToList();
            var ml = new int[runs.Count * Depths.Length * MLI.Stride];
            for (int ri = 0; ri < runs.Count; ri++) BuildLayouts(ml, ri * Depths.Length, runs[ri].index);
            Console.WriteLine($"[tile] 地図 {runs.Count * Depths.Length} 層を作った・{sw0.Elapsed.TotalSeconds:F1} 秒");

            var sts = new List<RunSt>(); var kinds = new List<int>(); var args = new List<int>(); var args2 = new List<int>();
            var where = new List<(int ri, int row)>();
            int W = RunRef.Run.RowW;
            for (int ri = 0; ri < runs.Count; ri++)
            {
                var r = runs[ri];
                int nr = r.rows.Count / W;
                for (int k = 0; k < nr; k++)
                {
                    int prev = r.rows[k * W], cur = r.rows[k * W + 1];
                    var s0 = r.snaps[k];
                    if (s0.map.floor >= 0) s0.map.layoutIdx = SlotOf(ri, s0.depth);
                    if (k == 0)
                    {
                        if (prev != RunPhase.Title || cur != RunRef.StartPhase) throw new Exception($"ラン {r.index} の最初の行がランの始まりの擬似の行でない");
                        sts.Add(default); kinds.Add(KStart); args.Add(r.index); args2.Add(SlotOf(ri, 0)); where.Add((ri, -1));
                    }
                    if (k + 1 >= nr) continue;
                    if (cur == RunRef.ArrivalPhase) { sts.Add(s0); kinds.Add(KArrive); args.Add(r.rows[k * W + 3]); args2.Add(0); where.Add((ri, k)); continue; }
                    if (cur == RunPhase.TreasureOpen || cur == RunPhase.TrapTriggered || cur == RunPhase.RestStop || cur == RunPhase.ExchangeTile
                        || cur == RunPhase.GateRitual || cur == RunPhase.FloorClear || cur == RunPhase.RiftChoice)
                    {
                        int next = -1;
                        if (cur == RunPhase.FloorClear) { int nd = RunFlow.DepthOf(s0.currentFloor + 1); if (Array.IndexOf(Depths, nd) >= 0) next = SlotOf(ri, nd); }
                        sts.Add(s0); kinds.Add(KStep); args.Add(next); args2.Add(0); where.Add((ri, k));
                    }
                }
            }
            var enemyIds = (Dictionary<string, short>)typeof(MapLayoutBuilder).GetField("_enemyIdMap", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            int n = sts.Count;
            Console.WriteLine($"[tile] {runs.Count} ラン・部屋 {n}・準備 {sw0.Elapsed.TotalSeconds:F1} 秒");

            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dRT = dev.Allocate1D(RT); using var dRK = dev.Allocate1D(RunTables.RKTable); using var dPT = dev.Allocate1D(PT); using var dTT = dev.Allocate1D(TT);
            using var dML = dev.Allocate1D(ml);
            using var dS = dev.Allocate1D(sts.ToArray()); using var dK = dev.Allocate1D(kinds.ToArray()); using var dA = dev.Allocate1D(args.ToArray()); using var dA2 = dev.Allocate1D(args2.ToArray());
            using var dOS = dev.Allocate1D<RunSt>(n); using var dOR = dev.Allocate1D<int>(n);
            var k1 = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ulong,
                ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>>(Kernel);
            k1(n, dS.View, dK.View, dA.View, dA2.View, master, dRT.View, dRK.View, dPT.View, dTT.View, dML.View, dOS.View, dOR.View); dev.Synchronize();
            var sw = Stopwatch.StartNew();
            k1(n, dS.View, dK.View, dA.View, dA2.View, master, dRT.View, dRK.View, dPT.View, dTT.View, dML.View, dOS.View, dOR.View); dev.Synchronize();
            double gsec = sw.Elapsed.TotalSeconds;
            var outS = dOS.GetAsArray1D(); var outR = dOR.GetAsArray1D();

            int ok = 0, bad = 0, stopped = 0, handedOk = 0, handedBad = 0;
            var stopN = new Dictionary<string, int>(); var okN = new Dictionary<string, int>(); var badN = new Dictionary<string, int>(); var handN = new Dictionary<string, int>(); var covN = new Dictionary<string, int>();
            var sb = new System.Text.StringBuilder(); int shown = 0; var shownN = new Dictionary<string, int>();
            void Inc(Dictionary<string, int> d, string key) => d[key] = d.TryGetValue(key, out int v) ? v + 1 : 1;
            for (int i = 0; i < n; i++)
            {
                var (ri, k) = where[i]; var r = runs[ri];
                int row = k + 1;   // 比べる行 (ランの始まりは 0 行目)
                int b = row * W;
                var g = outS[i]; int why = outR[i];
                string room = kinds[i] == KStart ? "始まり" : kinds[i] == KArrive ? $"着いた({(TileType)NodeTypeOf(ml, sts[i], args[i])})" : PN(r.rows[k * W + 1]);
                string key = room + " → " + PN(r.rows[b + 1]);
                if (why > 0 && why < TileRoom.NStops) { stopped++; Inc(stopN, TileRoom.StopNames[why] + " @ " + key); continue; }
                var e = r.snaps[row];
                if (e.map.floor >= 0) e.map.layoutIdx = SlotOf(ri, e.depth);
                ulong hr = (uint)r.rows[b + 4] | ((ulong)(uint)r.rows[b + 5] << 32);
                ulong hg = RunSum.Hash(ref g);
                string diff = null;
                if (hr != hg) diff = (RunRefHarness.Compare(in e, in g) ?? "Compare は一致 (ハッシュの他の欄)") + FieldDiff(e, g);
                else if (g.phase != r.rows[b + 1] && r.rows[b + 1] < 100) diff = $"局面: 本物 {PN(r.rows[b + 1])} GPU {PN(g.phase)}";
                else diff = MapDiff(e, g);
                bool handed = why >= TileRoom.HCombat;
                if (handed)
                {
                    // 渡した先の部屋の始まり (戦闘の数え・店の棚・イベントの抽選の乱数) は比べない: この担当の欄 (地図・数え) と乱数以外の Compare だけ
                    var e2 = e; e2.layerNormalFights = g.layerNormalFights; e2.rng = g.rng;
                    diff = RunRefHarness.Compare(in e2, in g) ?? MapDiff(e2, g);
                    if (diff == null && why == TileRoom.HCombat && g.tile.enc >= 0)
                    {
                        // 敵の決まり方 (FloorManager.EnsureEncounter = ML の点の 1 体目) と本物の戦闘の頭の行の敵
                        string tag = r.tags[row]; int ei = tag.IndexOf("enemy=");
                        string en = ei >= 0 ? tag.Substring(ei + 6).Split(';')[0] : "?";
                        int ob = g.map.layoutIdx * MLI.Stride + MLI.O_EncA, j2 = g.tile.enc;
                        int encA = (short)((ml[ob + (j2 >> 1)] >> ((j2 & 1) * 16)) & 0xFFFF);
                        int obB = g.map.layoutIdx * MLI.Stride + MLI.O_EncB; int encB = (short)((ml[obB + (j2 >> 1)] >> ((j2 & 1) * 16)) & 0xFFFF);
                        if (!enemyIds.TryGetValue(en, out short want) || (want != encA && want != encB)) diff = $"敵: 本物 {en} GPU の点の敵 {enemyIds.FirstOrDefault(x => x.Value == encA).Key}+{enemyIds.FirstOrDefault(x => x.Value == encB).Key} 帯 {(ml[g.map.layoutIdx * MLI.Stride + MLI.O_Bands + (j2 >> 2)] >> ((j2 & 3) * 8)) & 0xFF} 深さ {g.depth} tag {tag}";
                        else Inc(covN, "敵の決まり方");
                    }
                    if (diff == null) { handedOk++; Inc(handN, "一致 " + key); }
                    else { handedBad++; Inc(handN, "食い違い " + key + " : " + diff.Split(':')[0]); if (shown++ < 12) { var a1 = sts[i]; string cn(RunSt q) { var l2 = new List<string>(); for (int c = 0; c < RunStOps.MaxCons; c++) { int v = RunStOps.GetCons(ref q, c); if (v > 0) l2.Add(RunTables.NameByConsId.Length > c ? RunTables.NameByConsId[c] + v : "?" + c); } return string.Join(",", l2); }
                        sb.AppendLine($"  [渡し] ラン {r.index} 行 {k} {key}: {diff}  前 known {a1.map.knownMask:X} rev {a1.map.rev0:X} / 本物の後 known {e.map.knownMask:X} rev {e.map.rev0:X} scouted {e.map.scoutedMask:X} / 消耗品 前 {cn(a1)} 本物 {cn(e)} GPU {cn(g)} / tag {r.tags[row]}"); } }
                    continue;
                }
                if (diff == null)
                {
                    ok++; Inc(okN, key);
                    var a0 = sts[i];   // 通った枝の数え (区切りの突き合わせがどこまで踏んだか)
                    if (a0.map.treasureTaken == 0 && g.map.treasureTaken != 0) Inc(covN, "縄張りの宝");
                    if (g.junk.n > a0.junk.n) Inc(covN, "宝箱の消耗品");
                    if (g.nfx > a0.nfx && kinds[i] == KArrive) Inc(covN, "着いて秘宝を得た");
                    if (kinds[i] == KArrive && g.coins > a0.coins && g.nfx == a0.nfx) Inc(covN, "見送り換金");
                    if (k >= 0 && r.rows[k * W + 1] == RunPhase.RestStop)
                    {
                        if (g.map.turn > a0.map.turn) Inc(covN, "多めに休む");
                        else if (g.equippedWeaponId != a0.equippedWeaponId || g.weaponPlus != a0.weaponPlus) Inc(covN, "武器を鍛える");
                        else if (g.terminalUpgrades != a0.terminalUpgrades) Inc(covN, "端子の強化");
                        else if (g.deckCount < a0.deckCount) Inc(covN, "端子を抜く");
                        else Inc(covN, "休む");
                    }
                    continue;
                }
                bad++;
                Inc(badN, key + " : " + diff.Split(':')[0]);
                string sk = key + diff.Split(':')[0]; shownN[sk] = shownN.TryGetValue(sk, out int sv) ? sv + 1 : 1;
                if (shownN[sk] <= 3 && shown++ < 30) sb.AppendLine($"  ラン {r.index} 行 {k} {key}: {diff}");
            }
            var res = new System.Text.StringBuilder();
            res.AppendLine($"[tile] 部屋 {n}: 一致 {ok}・食い違い {bad}・見張りで止めた {stopped}・他の担当へ渡した {handedOk + handedBad} (渡す前まで一致 {handedOk}・違う {handedBad})・GPU {n / gsec:F0} 部屋/秒 ({gsec * 1000:F2} ms)");
            res.AppendLine("  一致: " + string.Join(" / ", okN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            res.AppendLine("  通った枝: " + string.Join(" / ", covN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (stopN.Count > 0) res.AppendLine("  止めた: " + string.Join(" / ", stopN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (handN.Count > 0) res.AppendLine("  渡した: " + string.Join(" / ", handN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (badN.Count > 0) res.AppendLine("  食い違いの種類: " + string.Join(" / ", badN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            res.Append(sb);
            Console.Write(res.ToString());
            File.WriteAllText(Path.Combine(Program.Work, "out_tile_" + Path.GetFileNameWithoutExtension(file) + ".txt"), res.ToString(), new System.Text.UTF8Encoding(false));
            return bad == 0 ? 0 : 1;
        }

        static int NodeTypeOf(int[] ml, RunSt s, int j)
        {
            if (s.map.layoutIdx < 0 || j < 0) return -1;
            int b = s.map.layoutIdx * MLI.Stride + MLI.O_Types;
            return (ml[b + (j >> 2)] >> ((j & 3) * 8)) & 0xFF;
        }

        /// <summary>ハッシュに入る欄のうち、 Compare が見ない物の食い違い。</summary>
        static string FieldDiff(RunSt a, RunSt b)
        {
            var l = new List<string>();
            void C(string n, long x, long y) { if (x != y) l.Add($"{n} {x}/{y}"); }
            C("phase", a.phase, b.phase); C("php", a.php, b.php); C("pmax", a.pmax, b.pmax); C("coins", a.coins, b.coins); C("mat", a.weaponMaterials, b.weaponMaterials); C("prov", a.provision, b.provision);
            C("nfx", a.nfx, b.nfx); C("tBuff0", (long)a.tBuff0, (long)b.tBuff0); C("tDebuff0", (long)a.tDebuff0, (long)b.tDebuff0); C("flags", (long)a.ownedFlags, (long)b.ownedFlags);
            C("termUp", a.terminalUpgrades, b.terminalUpgrades); C("lock", a.lockCount, b.lockCount); C("deckN", a.deckCount, b.deckCount);
            for (int k = 0; k < RK.CountUnindexed; k++) { int x = RunRng.GetCnt(ref a.rng, k), y = RunRng.GetCnt(ref b.rng, k); if (x != y) l.Add($"rng[{RK.KeyNames[k]}] {x}/{y}"); }
            return l.Count == 0 ? "" : "  (本物/GPU: " + string.Join(", ", l) + ")";
        }

        /// <summary>ハッシュに入らない欄 (地図・この担当の状態・秘宝の並びの消耗品・数え) の食い違い。</summary>
        static string MapDiff(RunSt a, RunSt b)
        {
            var l = new List<string>();
            void C(string n, long x, long y) { if (x != y) l.Add($"{n} {x}/{y}"); }
            C("tilesThisFloor", a.tilesThisFloor, b.tilesThisFloor); C("stepsSinceBattle", a.stepsSinceBattle, b.stepsSinceBattle); C("layerNormalFights", a.layerNormalFights, b.layerNormalFights);
            C("tentDepth", a.tentDepth, b.tentDepth); C("tentUses", a.tentUses, b.tentUses); C("nextLootMin", a.nextLootMinRarity, b.nextLootMinRarity);
            C("receipt", a.receiptRemovals, b.receiptRemovals); C("restBonus", a.nextRestHealBonusPct, b.nextRestHealBonusPct); C("crown", a.crownProvisionLocked, b.crownProvisionLocked);
            C("junkN", a.junk.n, b.junk.n); C("junk0", (long)a.junk.e0, (long)b.junk.e0); C("consSeen", a.tile.consSeen, b.tile.consSeen);
            C("cursed", (long)(a.cursed0 ^ a.cursed1 ^ a.cursed2 ^ a.cursed3 ^ a.cursed4 ^ a.cursed5 ^ a.cursed6 ^ a.cursed7), (long)(b.cursed0 ^ b.cursed1 ^ b.cursed2 ^ b.cursed3 ^ b.cursed4 ^ b.cursed5 ^ b.cursed6 ^ b.cursed7));
            if (a.map.floor >= 0 || b.map.floor >= 0)
            {
                var x = a.map; var y = b.map;
                C("map.floor", x.floor, y.floor); C("map.layout", x.layoutIdx, y.layoutIdx); C("map.n", x.nodeCount, y.nodeCount);
                C("map.me", x.me, y.me); C("map.lastArr", x.lastArrived, y.lastArrived); C("map.prev", x.prevNode, y.prevNode); C("map.turn", x.turn, y.turn); C("map.dead", x.dead, y.dead);
                C("map.known", (long)x.knownMask, (long)y.knownMask); C("map.done", (long)x.doneMask, (long)y.doneMask); C("map.scouted", (long)x.scoutedMask, (long)y.scoutedMask);
                C("map.relays", (long)x.relaysMask, (long)y.relaysMask); C("map.rev", (long)x.rev0, (long)y.rev0);
                C("map.hasFoe", x.hasFoe, y.hasFoe); C("map.foeAlive", x.foeAlive, y.foeAlive); C("map.foeNode", x.foeNode, y.foeNode); C("map.foeMode", x.foeMode, y.foeMode);
                C("map.lastSeen", x.lastSeen, y.lastSeen); C("map.lose", x.lose, y.lose); C("map.chase", x.chaseTurns, y.chaseTurns); C("map.chaseRest", x.chaseRest, y.chaseRest);
                C("map.patrol", x.patrol, y.patrol); C("map.sinceSummon", x.sinceSummon, y.sinceSummon); C("map.freeze", x.foeFreezeTurns, y.foeFreezeTurns); C("map.alertLure", x.alertLure, y.alertLure);
                C("map.fam", x.famCount, y.famCount); C("map.famPos", (long)x.famPos, (long)y.famPos); C("map.famTgt", (long)x.famTgt, (long)y.famTgt); C("map.famHound", x.famHoundMask, y.famHoundMask);
                C("map.lure", x.lureCount, y.lureCount); C("map.lureNode", (long)x.lureNode, (long)y.lureNode); C("map.lureTurn", (long)x.lureTurn, (long)y.lureTurn);
                C("map.contact", x.contact, y.contact); C("map.pending", x.pendingArrival, y.pendingArrival); C("map.treasure", x.treasureTaken, y.treasureTaken); C("map.freeMoves", x.freeMovesLeft, y.freeMovesLeft);
                C("map.inst", x.instability, y.instability); C("map.shift", x.stormShift, y.stormShift); C("map.beaconLeft", x.beaconLeft, y.beaconLeft);
                C("map.beacon", x.beacon, y.beacon); C("map.beaconG", x.beaconGranted, y.beaconGranted); C("map.goalward", x.goalwardSteps, y.goalwardSteps);
                C("map.perks", x.perksMask, y.perksMask); C("tile.act", (long)a.tile.actMask, (long)b.tile.actMask);
            }
            return l.Count == 0 ? null : "地図・数え: " + string.Join(", ", l);
        }
    }
}
