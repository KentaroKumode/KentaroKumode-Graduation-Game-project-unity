// 段取り 5 (流れ E): 航行の BOT の突き合わせ。 本物の AutoRunner.DoNavigateFree を GameManager.NavOnly の層で 1 歩ずつ回し (戦闘などは即時のダミー)、
// 1 歩ごとの記録 (行動の種類・動いた先・MacroTarget の戻り値・各状態) を作る。 GPU は同じ層を NavBot.Step で回し、 1 歩ごとに記録を比べる。
//   --verify-run-e <層の数>                    本物と GPU を同じ処理で回して比べる
//   --nav-ref <from> <count> <ファイル>        本物の側だけ回して記録を書き出す (本物は 1 プロセス 1 スレッド・並べて回す用)
//   --verify-run-e-files <ファイル...>         書き出した記録を GPU で比べる
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using AutoTest;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public static class NavVerify
    {
        public const int NI = 22, TraceRows = 400, TStride = 1 + TraceRows * NavBot.TR;
        static readonly int[] Depths = { 0, 1, 3, 5, 6, 7 };
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        public sealed class Layers
        {
            public int n;
            public int[] ml, ne, ni, trace;
            public Layers(int n) { this.n = n; ml = new int[n * MLI.Stride]; ne = new int[n * Nav.E_Stride]; ni = new int[n * NI]; trace = new int[n * TStride]; }
        }

        // ── NF (本物から読む) ──
        public static float[] BuildNF(AutoRunner ar)
        {
            var t = typeof(AutoRunner);
            var nf = new float[Nav.F_Count];
            var hp = (float[])t.GetField("MacroHpPer10", PS).GetValue(null);
            var it = (float[])t.GetField("MacroItem", PS).GetValue(null);
            var pr = (float[])t.GetField("MacroPrice", PS).GetValue(null);
            for (int i = 0; i < 6; i++) { nf[Nav.F_HpPer10 + i] = hp[i]; nf[Nav.F_Item + i] = it[i]; nf[Nav.F_Price + i] = pr[i]; }
            float C(string name) => (float)t.GetField(name, PS).GetRawConstantValue();
            nf[Nav.F_GoldDisc] = C("MacroGoldDiscount"); nf[Nav.F_DeathCost] = C("MacroDeathCost"); nf[Nav.F_StepCost] = C("MacroStepCost"); nf[Nav.F_UnkW] = C("MacroUnknownWeight");
            nf[Nav.F_EliteDrop] = CombatRewards.EliteDropRate; nf[Nav.F_NormalDrop] = CombatRewards.NormalDropRate; nf[Nav.F_TreasRate] = CombatRewards.TreasurePassiveRate;
            nf[Nav.F_Ten] = 10f; nf[Nav.F_Five] = FreeMapParams.HpPerSupply; nf[Nav.F_Snow] = ar.navSnowball; nf[Nav.F_D6Mul] = ar.navD6HpWeightMul; nf[Nav.F_StormHpMul] = ar.navStormHpWeightMul;
            // GPU の式に焼いてある値・規則が本物の設定と同じか (違えば止める)
            void Expect(bool ok, string what) { if (!ok) throw new Exception("航行の BOT の設定が写した時と違う: " + what); }
            Expect(nf[Nav.F_DeathCost] == 3f, "MacroDeathCost"); Expect(C("MacroUnknownWeight") == 0.7f, "MacroUnknownWeight");
            Expect((int)t.GetField("MacroDepth", PS).GetRawConstantValue() == 5 && (int)t.GetField("MacroCandidates", PS).GetRawConstantValue() == 10 && (int)t.GetField("D6Layer", PS).GetRawConstantValue() == 4, "MacroDepth/Candidates/D6Layer");
            Expect(AutoRunner.FreeMapExitMargin == 1 && AutoRunner.MaxFreeMapActionsPerFloor == 120, "FreeMapExitMargin/MaxFreeMapActionsPerFloor");
            Expect((int)t.GetField("FoeAvoidHops", PS).GetRawConstantValue() == 2 && (int)t.GetField("LureEtaThreshold", PS).GetRawConstantValue() == 3 && (int)t.GetField("FreeMapStallActions", PS).GetRawConstantValue() == 10 && (int)t.GetField("FoeStillToStatic", PS).GetRawConstantValue() == 2, "FoeAvoidHops/LureEta/Stall/FoeStill");
            Expect(ar.wiringSkill == AutoRunner.WiringSkill.Super && ar.v3.macroPlan && ar.v3.superNav, "Super の旗");
            Expect(ar.navStormAware && ar.navStormExitDeath && ar.navStormFightModel && ar.navStormFightDeath && ar.navToilAware, "嵐の見方の口");
            Expect(!ar.freeNavScout && !ar.ablateFreeNav && ar.navFear == 0f && (ar.navFearMacro == 0f || ar.navFearMacro == -1f) && ar.navStormPointPrice == 0f && ar.navStormExitAtPts == 0 && !ar.navStormOracleBoss, "測定の口");
            Expect(ar.navD6HpFloorPct == 0 && !ar.navD6NoElite && !ar.navD6NoStormFight && ar.navD6PathFightCost == 0f && ar.territoryTreasureHpMargin >= 1f && ar.navTerritoryDetour == 3, "第 4 層・縄張りの口");
            Expect(ar.navSnowball > 0f, "navSnowball");
            Expect(!GameManager.SupplyLineUnlocked, "補給線");
            return nf;
        }

        static uint H(ref uint h) { h = h * 1664525U + 1013904223U; return h >> 8; }

        // ── 合成の「危険度」の学習値 (鍵の文字列だけで決まる) ──
        static void SeedDanger(IEnumerable<string> keys, string root)
        {
            var samples = new List<(string, double, bool)>();
            foreach (var k in keys)
            {
                uint h = 2166136261U;
                foreach (char c in k) h = (h ^ c) * 16777619U;
                if (h % 10 >= 7) continue;   // 3 割の鍵は学習値なし (層・種類の平均へ)
                double basev = 0.02 + (h >> 8) % 300 / 1000.0;
                uint g = h;
                int cnt = 40 + (int)(h % 20);
                for (int s = 0; s < cnt; s++)
                {
                    uint r = H(ref g);
                    double loss = basev * (0.4 + (r % 1000) / 800.0);
                    samples.Add((k, loss, (r % 29) == 0));
                }
            }
            EncounterDangerStats.Ingest(root, samples);
        }

        static string[] _ship; public static int CurLayer, CurStep, DbgLayer = int.Parse(Environment.GetEnvironmentVariable("NAV_DBGL") ?? "-1"), DbgStep = int.Parse(Environment.GetEnvironmentVariable("NAV_DBGS") ?? "-1");

        public static Layers RefLayers(int from, int count, AutoRunner ar, string work)
        {
            var gm = GameManager.Instance; var run = gm.Run; var mm = MapManager.Instance;
            var setPhase = typeof(GameManager).GetMethod("SetPhase", P);
            var doNav = typeof(AutoRunner).GetMethod("DoNavigateFree", P);
            var macro = typeof(AutoRunner).GetMethod("MacroTarget", P);
            var stormFor = typeof(AutoRunner).GetMethod("StormNavFor", P);
            var escF = typeof(AutoRunner).GetMethod("StormEscalationPerFight", P);
            var turnsF = typeof(AutoRunner).GetMethod("StormFightTurns", P);
            var toilF = typeof(AutoRunner).GetMethod("NavToilRewardless", P);
            var curF = typeof(AutoRunner).GetField("_cur", P);
            var rr = typeof(AutoRunner).GetNestedType("RunRec", BindingFlags.Public | BindingFlags.NonPublic);
            var cr = typeof(AutoRunner).GetNestedType("CombatRec", BindingFlags.Public | BindingFlags.NonPublic);
            var combatsF = rr.GetField("combats", P);

            GameRng.SetMasterSeed(Program.MasterSeed);
            GameHooks.StormEnabled = true; GameHooks.StormClock = StormClock.Instability; GameHooks.PursuerLeavesTerritory = false; GameHooks.TerritoryKeepBypass = true;
            UnityEngine.Debug.unityLogger.logEnabled = false;
            GameManager.NavOnly = true;
            if (Environment.GetEnvironmentVariable("NAV_NOPRUNE") == "1") ar.navFearMacro = -1f;

            // ── 1 巡目: 鍵を集めて学習値を作る ──
            var keys = new HashSet<string>();
            for (int i = from; i < from + count; i++)
            {
                int depth = Depths[i % Depths.Length];
                run.currentFloor = FloorPlan.OrdinalOf(depth);
                GameRng.BeginRun(i);
                mm.GenerateFloor(depth);
                foreach (var nd in mm.CurrentMap.GetAllNodes())
                {
                    FloorManager.EnsureEncounter(depth, nd);
                    string k = EncounterDangerStats.KeyOf(nd, depth); if (k != null) keys.Add(k);
                }
            }
            string root = Path.Combine(work, "danger_" + from);
            if (Directory.Exists(root)) Directory.Delete(root, true);
            SeedDanger(keys, root);

            var L = new Layers(count);
            var nf = BuildNF(ar);
            var fixedSurveys = typeof(AutoRunner).GetField("FreeNavSurveys", PS);
            int lureMode = 1;
            for (int li = 0; li < count; li++)
            {
                int i = from + li;
                int depth = Depths[i % Depths.Length];
                uint hh = (uint)(i * 2654435761U + 12345U);
                int pmax = 60 + (int)(H(ref hh) % 61);
                int php = Math.Max(1, pmax * (15 + (int)(H(ref hh) % 86)) / 100);
                int coins = (int)(H(ref hh) % 160);
                int cap = 5 + (int)(H(ref hh) % 6);
                int prov = (int)(H(ref hh) % (uint)(cap + 1));
                int lures = (int)(H(ref hh) % 4);
                bool vane = H(ref hh) % 3 == 0;
                int mats = (int)(H(ref hh) % 3);
                int toilLeft = H(ref hh) % 4 == 0 ? 1 + (int)(H(ref hh) % 3) : 0;
                int blk = (int)(H(ref hh) % 8);

                run.currentFloor = FloorPlan.OrdinalOf(depth);
                run.playerMaxHP = pmax; run.playerHP = php; run.coins = coins; run.provisionCap = cap; run.provision = prov; run.weaponMaterials = mats;
                run.ownedConsumables.Clear(); for (int k = 0; k < lures; k++) run.ownedConsumables.Add(ItemIds.Lure);
                run.ownedPassiveItems.Clear(); if (vane) run.ownedPassiveItems.Add(ItemIds.MacroVane);
                run.timedDebuffs.Clear(); if (toilLeft > 0) run.timedDebuffs[EventSystem.TimedEffects.BattleBoonRule.ToilName] = toilLeft;
                run.blockSeenSum = blk * 3; run.blockSeenCount = blk > 0 ? 3 : 0;
                // 嵐の「戦闘 1 回あたりの激化」と、 見た戦闘のターン数 (このランの記録)
                for (int s = 0; s < GameManager.InstabilityTotals.Length; s++) GameManager.InstabilityTotals[s] = 0;
                int nb = (int)(H(ref hh) % 5), ne = (int)(H(ref hh) % 3), np = (int)(H(ref hh) % 2), nesc = (int)(H(ref hh) % 7);
                GameManager.InstabilityTotals[(int)InstabilitySource.Battle] = nb * Instability.PointsOf(InstabilitySource.Battle);
                GameManager.InstabilityTotals[(int)InstabilitySource.Elite] = ne * Instability.PointsOf(InstabilitySource.Elite);
                GameManager.InstabilityTotals[(int)InstabilitySource.Pursuer] = np * Instability.PointsOf(InstabilitySource.Pursuer);
                GameManager.InstabilityTotals[(int)InstabilitySource.Escalation] = nesc * Instability.PointsOf(InstabilitySource.Escalation);
                var cur = Activator.CreateInstance(rr);
                var combats = combatsF.GetValue(cur);
                var addM = combats.GetType().GetMethod("Add");
                int nfights = (int)(H(ref hh) % 5);
                for (int k = 0; k < nfights; k++)
                {
                    var c = Activator.CreateInstance(cr);
                    cr.GetField("isFightEnd").SetValue(c, true); cr.GetField("isBoss").SetValue(c, false);
                    bool el = H(ref hh) % 3 == 0;
                    cr.GetField("encounterKey").SetValue(c, FloorPlan.OrdinalOf(depth) + "|" + (el ? "E" : "N") + "|x");
                    cr.GetField("turns").SetValue(c, 3 + (int)(H(ref hh) % 12));
                    cr.GetField("floor").SetValue(c, (H(ref hh) % 2) == 0 ? depth : (depth + 1));
                    addM.Invoke(combats, new[] { c });
                }
                curF.SetValue(ar, cur);

                GameRng.BeginRun(i);
                mm.GenerateFloor(depth);
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.MapNavigation });
                var map = mm.CurrentMap; var sim = mm.Sim;
                if (sim == null) throw new Exception("航行の層でない: " + depth);
                // 戻り値の固定: 層の中で変わらないことの見張り
                double esc = (double)escF.Invoke(ar, null);
                double tN = (double)turnsF.Invoke(ar, new object[] { run.Depth, 'N' }), tE = (double)turnsF.Invoke(ar, new object[] { run.Depth, 'E' });
                int toil0 = (int)toilF.Invoke(ar, new object[] { run });
                int floorHit = AutoRunner.EstimateFloorMaxHit(run);
                int toilDown = EventSystem.TimedEffects.BattleBoonRule.ToilCountsDown(GameHooks.ToilMode) ? 1 : 0;

                // 層の形・学習値
                MapLayoutBuilder.PackInto(L.ml, li, map, sim);
                BuildNe(L.ne, li, map, sim, depth);
                int perks = FreeMapGpu.PackPerks(sim.Perks.vision, sim.Perks.familiarSee, sim.Perks.beaconRange, sim.Perks.goalwardHalf, sim.Perks.ignoreSand, sim.Perks.hailHpCut > 0, sim.Perks.smokeCharges > 0, false, sim.Perks.sketchRadius > 0);
                int nb0 = li * NI;
                L.ni[nb0 + 0] = FloorPlan.OrdinalOf(depth); L.ni[nb0 + 1] = vane ? 1 : 0; L.ni[nb0 + 2] = mats; L.ni[nb0 + 3] = toil0; L.ni[nb0 + 4] = toilDown; L.ni[nb0 + 5] = floorHit;
                L.ni[nb0 + 6] = lures; L.ni[nb0 + 7] = pmax; L.ni[nb0 + 8] = php; L.ni[nb0 + 9] = coins; L.ni[nb0 + 10] = prov; L.ni[nb0 + 11] = cap;
                PutF64(L.ni, nb0 + 12, esc); PutF64(L.ni, nb0 + 14, tN); PutF64(L.ni, nb0 + 16, tE); L.ni[nb0 + 18] = perks; { ulong rv = 0; for (int v = 0; v < sim.Layout.Count; v++) if (map.GetNodeByIndex(v).revealed) rv |= 1UL << v; L.ni[nb0 + 20] = (int)(uint)(rv & 0xFFFFFFFFUL); L.ni[nb0 + 21] = (int)(uint)(rv >> 32); }
                L.ni[nb0 + 19] = (i == DbgLayer ? 2 : 0) | (Environment.GetEnvironmentVariable("NAV_NOPRUNE") == "1" ? 1 : 0);
                for (int v = 0; v < sim.Layout.Count; v++) if (sim.IsSunk(v)) throw new Exception("沈んだ点がある");

                // ── 回す ──
                int tb = li * TStride, rows = 0;
                var trace = L.trace;
                for (int step = 0; step < TraceRows; step++)
                {
                    int at = sim.Me; CurLayer = i; CurStep = step;
                    // MacroTarget の探り (本物の関数をそのまま・状態は変えない)
                    int probe = -2; int[] svS = { -2, 0, 0, 17, 0, 0, 0, 0, 0, 0, 0, 0 };
                    try
                    {
                        var sv = stormFor.Invoke(ar, new object[] { map, sim, true });
                        { var fl = typeof(AutoRunner).GetMethod("FightLookOf", PS); int lk = 17; foreach (var nd in map.GetAllNodes()) { var f = fl.Invoke(null, new object[] { nd, FloorPlan.OrdinalOf(run.Depth), run }); var ft = f.GetType(); lk = lk * 31 + (int)BitConverter.DoubleToInt64Bits((double)ft.GetField("mean").GetValue(f)) * 7 + (int)BitConverter.DoubleToInt64Bits((double)ft.GetField("lose").GetValue(f)) * 3 + (int)BitConverter.DoubleToInt64Bits((double)ft.GetField("sd").GetValue(f)); } svS[3] = lk; }
                        if (sv != null) { svS[5] = RealExit0(ar, sv, run, sim, at); RealProbes(ar, sv, run, sim, map, at, svS); }
                        svS[6] = RealCarry0(ar, sv, run, sim, at, map);
                        if (sv != null)
                        {
                            var svt = sv.GetType();
                            svS[0] = (int)svt.GetField("Boss").GetValue(sv); svS[1] = ((System.Collections.IList)svt.GetField("Candidates").GetValue(sv)).Count;
                            var eh = (int[])svt.GetField("ExitHops").GetValue(sv); int hsh = 17; for (int q = 0; q < eh.Length; q++) hsh = hsh * 31 + eh[q]; svS[2] = hsh; var inM = svt.GetMethod("InStormAt"); int h2 = 17; int p1 = FreeMapParams.InstabilityPhase1AtOf(run.Depth); for (int t = -1; t <= 36; t++) for (int q = 0; q < sim.Layout.Count; q++) h2 = h2 * 31 + ((bool)inM.Invoke(sv, new object[] { q, t + p1 }) ? 1 : 0); svS[7] = h2;
                        }
                        probe = (int)macro.Invoke(ar, new object[] { gm, mm, sim, map.layout, at, sim.HopsFrom(at), run, sv });
                    }
                    catch (Exception ex) { throw new Exception("MacroTarget の探りで例外: " + (ex.InnerException ?? ex)); }
                    if (svS[0] != -2 || svS[1] != 0) svS[4] = BitConverter.SingleToInt32Bits((float)typeof(AutoRunner).GetField("StormLastBest", P).GetValue(ar));
                    if (DbgLayer == i && DbgStep == step)
                    {
                        var svq = stormFor.Invoke(ar, new object[] { map, sim, true });
                        var tt = typeof(AutoRunner);
                        int nsup = (int)tt.GetMethod("NavSupply", PS).Invoke(null, new object[] { run, sim });
                        int ehq = svq != null ? ((int[])svq.GetType().GetField("ExitHops").GetValue(svq))[at] : sim.HopsFrom(map.layout.goal)[at];
                        int eshq = svq != null ? (int)tt.GetMethod("StormExitHp", PS).Invoke(null, new object[] { svq, at }) : 0;
                        int hws = (int)tt.GetMethod("HpWalkStepsAfterStorm", PS).Invoke(null, new object[] { run, mm, eshq });
                        { var fl2 = typeof(AutoRunner).GetMethod("FightLookOf", PS); var sbc = new System.Text.StringBuilder(); foreach (var nd in map.GetAllNodes()) { var f = fl2.Invoke(null, new object[] { nd, FloorPlan.OrdinalOf(run.Depth), run }); var ft = f.GetType(); sbc.Append($"{nd.index}:{(double)ft.GetField("mean").GetValue(f):F4}/{(double)ft.GetField("lose").GetValue(f):F4}/{(double)ft.GetField("sd").GetValue(f):F4}(t{(int)nd.EffectiveType}{(nd.revealed ? "r" : "")}{(nd.encounterRevealed ? "e" : "")}) "); } Console.Error.WriteLine("[cpu look] " + sbc); }
                        Console.Error.WriteLine($"[cpu] at {at} exitHops {ehq} stormHp {eshq} supply {nsup} hpWalk {hws} php {run.playerHP} coins {run.coins}");
                    }
                    long lures0 = AutoRunner.FreeNavLures[lureMode], sur0 = AutoRunner.FreeNavSurveys;
                    double esc1 = (double)escF.Invoke(ar, null);
                    if (esc1 != esc) throw new Exception("激化の値が層の中で変わった");
                    bool fin;
                    try { fin = (bool)doNav.Invoke(ar, new object[] { gm, mm }); }
                    catch (TargetInvocationException ex) { if (sim.Me == map.layout.goal || sim.Dead || gm.CurrentPhase != GameManager.GamePhase.MapNavigation) fin = false; else throw new Exception("DoNavigateFree で例外: " + ex.InnerException); }
                    int kind = AutoRunner.FreeNavLures[lureMode] > lures0 ? 2 : AutoRunner.FreeNavSurveys > sur0 ? 3 : fin ? 4 : 1;
                    int hop = kind == 1 ? sim.LastArrived : -1;
                    bool ended = false; int endReason = 0;
                    if (kind == 1)
                    {
                        if (sim.Dead) { ended = true; endReason = 2; }
                        else if (sim.Me == hop)
                        {
                            int ty = (int)map.GetNodeByIndex(hop).EffectiveType;
                            if (ty == (int)TileType.Boss || ty == (int)TileType.Gate) { ended = true; endReason = 1; }
                            else { DummyTile(run, sim, map, hop, ty); mm.SyncFreeKnowledge(); }
                        }
                    }
                    else if (kind == 3 && sim.Dead) { ended = true; endReason = 2; }
                    if (kind == 4) { ended = true; endReason = 4; }
                    MakeRow(trace, tb + 1 + rows * NavBot.TR, svS, kind, hop, kind == 1 || kind == 2 || kind == 3 ? probe : -2, sim, run, ended && endReason == 1, ended && endReason == 4, AutoRunner.FreeNavLures);
                    rows++;
                    if (ended) break;
                    if (gm.CurrentPhase != GameManager.GamePhase.MapNavigation) { throw new Exception("航行の途中で局面が変わった: " + gm.CurrentPhase); }
                }
                trace[tb] = rows;
                if (rows >= TraceRows) trace[tb] = -rows;   // 長すぎる (記録の上限)
                run.ownedConsumables.Clear(); run.ownedPassiveItems.Clear();
            }
            return L;
        }

        static void PutF64(int[] a, int i, double v) { ulong b = (ulong)BitConverter.DoubleToInt64Bits(v); a[i] = (int)(uint)(b & 0xFFFFFFFFUL); a[i + 1] = (int)(uint)(b >> 32); }

        /// <summary>即時のダミーの点の起動 (NavBot.Dummy と同じ規則)。</summary>
        static void DummyTile(RunState run, FreeMapSim sim, FloorMap map, int k, int ty)
        {
            var node = map.GetNodeByIndex(k);
            void Hp(int d) { int h = run.playerHP + d; if (h > run.playerMaxHP) h = run.playerMaxHP; if (h < 1) h = 1; run.playerHP = h; }
            if (ty == (int)TileType.Outpost) return;
            if (ty == (int)TileType.Shop)
            {
                while (run.provision < run.provisionCap && run.coins >= FreeMapParams.ProvisionPrice) { run.provision++; run.coins -= FreeMapParams.ProvisionPrice; }
                return;
            }
            if (node.activated) return;
            node.activated = true;
            switch (ty)
            {
                case (int)TileType.Battle: run.coins += 10; Hp(-Math.Max(1, run.playerMaxHP * 6 / 100)); sim.AddInstability(InstabilitySource.Battle, 1); break;
                case (int)TileType.EliteBattle: run.coins += 20; Hp(-Math.Max(1, run.playerMaxHP * 12 / 100)); sim.AddInstability(InstabilitySource.Elite, 1); break;
                case (int)TileType.Treasure: run.coins += 5; sim.AddInstability(InstabilitySource.Treasure, 1); break;
                case (int)TileType.Rest: Hp(run.playerMaxHP * 3 / 10); break;
                case (int)TileType.Trap: Hp(-2); break;
                case (int)TileType.SupplyDepot: run.provision = Math.Min(run.provisionCap, run.provision + 2); break;
            }
        }



        static void RealProbes(AutoRunner ar, object sv, RunState run, FreeMapSim sim, FloorMap map, int at, int[] o)
        {
            var t = typeof(AutoRunner);
            var ms = t.GetNestedType("MacroSim", BindingFlags.NonPublic | BindingFlags.Public);
            int layer = Math.Max(0, Math.Min(5, FloorPlan.OrdinalOf(run.Depth)));
            var ct = t.GetNestedType("StormCostCtx", BindingFlags.NonPublic | BindingFlags.Public);
            var ctx = Activator.CreateInstance(ct, P | BindingFlags.CreateInstance, null, new object[] { ar, sv, run, layer }, null);
            int n = sim.Layout.Count; int p0 = 0, p1 = 0, p2 = 0, p3 = 0;
            for (int k = 0; k < 4; k++)
            {
                int from = (at + k * 7) % n, c = (at * 3 + k * 11 + 1) % n;
                object m = Activator.CreateInstance(ms);
                void Set(string f, object v) => ms.GetField(f).SetValue(m, v);
                Set("hp", 0.3f + 0.1f * k); Set("coins", 50f); Set("supply", 5f); Set("cap", 8f); Set("pts", (float)(sim.Instability + k * 3)); Set("hpTail", true); Set("trackVar", true); Set("var", 0.01f * k);
                var node = map.GetNodeByIndex(c);
                var a = new object[] { from, c, node, m, 0f };
                bool ok = (bool)ct.GetMethod("Walk").Invoke(ctx, a); m = a[3]; float loss = (float)a[4];
                float F(string f) => (float)ms.GetField(f).GetValue(m);
                int B(float x) => BitConverter.SingleToInt32Bits(x);
                p0 = p0 * 31 + (ok ? 1 : 0); p0 = p0 * 31 + B(loss); p0 = p0 * 31 + B(F("hp")); p0 = p0 * 31 + B(F("pts")); p0 = p0 * 31 + B(F("stormMul")); p0 = p0 * 31 + B(F("stormAdd"));
                var a2 = new object[] { node, m }; ct.GetMethod("Arrive").Invoke(ctx, a2); m = a2[1];
                p1 = B(F("pts")); if (DbgLayer == CurLayer && DbgStep == CurStep) Console.Error.WriteLine($"[arr] k{k} node {c} type {node.EffectiveType} rev {node.revealed} before {sim.Instability + k * 3} after {F("pts")}");
                var ex = ct.GetMethod("ExitOf").Invoke(ctx, new object[] { c, m }); var et = ex.GetType();
                p2 = p2 * 31 + ((bool)et.GetField("reachable").GetValue(ex) ? 1 : 0); p2 = p2 * 31 + (int)BitConverter.DoubleToInt64Bits((double)et.GetField("hp").GetValue(ex)); p2 = p2 * 31 + (int)BitConverter.DoubleToInt64Bits((double)et.GetField("hpVar").GetValue(ex));
                float xc = (float)ct.GetMethod("ExitCost", new[] { et, ms }).Invoke(ctx, new object[] { ex, m });
                p3 = p3 * 31 + B(xc);
            }
            o[8] = p0; o[9] = p1; o[10] = p2; o[11] = p3;
        }

        static int RealExit0(AutoRunner ar, object sv, RunState run, FreeMapSim sim, int at)
        {
            var t = typeof(AutoRunner);
            var ms = t.GetNestedType("MacroSim", BindingFlags.NonPublic | BindingFlags.Public);
            object s0 = Activator.CreateInstance(ms);
            void Set(string f, object v) => ms.GetField(f).SetValue(s0, v);
            Set("hp", run.playerMaxHP > 0 ? (float)run.playerHP / run.playerMaxHP : 1f); Set("coins", (float)run.coins);
            Set("supply", (float)(run.provision + sim.FreeMovesLeft * FreeMapParams.MoveSupply)); Set("cap", (float)run.provisionCap);
            Set("toil", (int)t.GetMethod("NavToilRewardless", P).Invoke(ar, new object[] { run })); Set("pts", (float)sim.Instability);
            int layer = Math.Max(0, Math.Min(5, FloorPlan.OrdinalOf(run.Depth)));
            var ct = t.GetNestedType("StormCostCtx", BindingFlags.NonPublic | BindingFlags.Public);
            var ctx = Activator.CreateInstance(ct, P | BindingFlags.CreateInstance, null, new object[] { ar, sv, run, layer }, null);
            var args = new object[] { s0 };
            ct.GetMethod("Prepare").Invoke(ctx, args);
            s0 = args[0];
            float r = (float)ct.GetMethod("ExitCost", new[] { typeof(int), ms }).Invoke(ctx, new object[] { at, s0 });
            return BitConverter.SingleToInt32Bits(r);
        }

        static int RealCarry0(AutoRunner ar, object sv, RunState run, FreeMapSim sim, int at, FloorMap map)
        {
            int layer = Math.Max(0, Math.Min(5, FloorPlan.OrdinalOf(run.Depth)));
            var hp = (float[])typeof(AutoRunner).GetField("MacroHpPer10", PS).GetValue(null);
            int nl = layer + 1;
            float carryW = nl < hp.Length && run.playerMaxHP > 0 ? hp[nl] * 10f * FreeMapParams.HpPerSupply / (FreeMapParams.MoveSupply * (float)run.playerMaxHP) : 0f;
            int freeSupply = sim.FreeMovesLeft * FreeMapParams.MoveSupply;
            int toGoal;
            if (sv != null) toGoal = ((int[])sv.GetType().GetField("ExitHops").GetValue(sv))[at]; else toGoal = sim.HopsFrom(map.layout.goal)[at];
            float supply = run.provision + sim.FreeMovesLeft * FreeMapParams.MoveSupply;
            float c = toGoal == int.MaxValue ? 0f : carryW * Math.Max(0f, Math.Min((float)run.provisionCap, supply - freeSupply - toGoal * FreeMapParams.MoveSupply)) ;
            return BitConverter.SingleToInt32Bits(c);
        }

        static int MaskHash(ulong a, ulong b) { ulong x = a * 0x9E3779B97F4A7C15UL ^ (b + 0x7F4A7C15UL) * 0xC2B2AE3D27D4EB4FUL; return (int)(uint)(x >> 32 ^ x); }

        static void MakeRow(int[] t, int o, int[] svS, int kind, int hop, int macro, FreeMapSim sim, RunState run, bool atGoal, bool fin, long[] lureCnt)
        {
            ulong km = 0, sm = 0;
            for (int v = 0; v < sim.Layout.Count; v++) { if (sim.Known[v]) km |= 1UL << v; if (sim.Scouted[v]) sm |= 1UL << v; }
            t[o + 0] = kind; t[o + 1] = fin ? 0 : hop; t[o + 2] = macro; t[o + 3] = sim.Me; t[o + 4] = sim.Turn;
            t[o + 5] = atGoal ? 0 : run.playerHP; t[o + 6] = atGoal ? 0 : run.provision; t[o + 7] = sim.Instability; t[o + 8] = atGoal ? 0 : run.coins;
            t[o + 9] = sim.FoeNode | ((int)sim.FoeMode << 8) | ((sim.FoeAlive ? 1 : 0) << 12) | (((int)sim.Contact) << 13) | ((sim.Dead ? 1 : 0) << 15);
            int lc = 0; foreach (var c in run.ownedConsumables) if (c == ItemIds.Lure) lc++;
            t[o + 10] = atGoal ? 0 : lc; t[o + 11] = MaskHash(km, sm); t[o + 12] = svS[0]; t[o + 13] = svS[1]; t[o + 14] = svS[2]; t[o + 15] = svS[3]; t[o + 16] = svS[4]; t[o + 17] = svS[5]; t[o + 18] = svS[6]; t[o + 19] = svS[7]; t[o + 20] = svS[8]; t[o + 21] = svS[9]; t[o + 22] = svS[10]; t[o + 23] = svS[11];
        }

        internal static void BuildNe(int[] ne, int slot, FloorMap map, FreeMapSim sim, int depth)   // [F-run] 1 ラン通しの層の表 (RunDriver) からも呼ぶ
        {
            var L = map.layout;
            int e = slot * Nav.E_Stride;
            int ord = FloorPlan.OrdinalOf(depth);
            int layer = ord < 0 ? 0 : ord > 5 ? 5 : ord;
            ne[e + Nav.E_Ord] = ord;
            if (EncounterDangerStats.TryGetKind(layer, 'B', out _, out double bl)) { ne[e + Nav.E_HasB] = 1; PutF64(ne, e + Nav.E_BLose, bl); }
            foreach (var (kb, kc) in new[] { (Nav.E_KindN, 'N'), (Nav.E_KindE, 'E') })
            {
                if (EncounterDangerStats.TryGetKind(layer, kc, out double m, out double lo)) { ne[e + kb] = 1; PutF64(ne, e + kb + 1, m); PutF64(ne, e + kb + 3, lo); }
                if (EncounterDangerStats.TryGetKindSd(layer, kc, out double sd)) { ne[e + kb + 5] = 1; PutF64(ne, e + kb + 6, sd); }
            }
            for (int i = 0; i < L.Count; i++)
            {
                var nd = map.GetNodeByIndex(i);
                var ty = nd.EffectiveType;
                if (ty != TileType.Battle && ty != TileType.EliteBattle) continue;
                string key = EncounterDangerStats.KeyOf(nd, depth);
                if (key != null && EncounterDangerStats.TryGet(key, out _, out double m, out double sd, out double lo))
                {
                    int nb = e + Nav.E_Node + i * Nav.E_NodeStride;
                    ne[nb] = 1; PutF64(ne, nb + 1, m); PutF64(ne, nb + 3, lo); PutF64(ne, nb + 5, sd);
                }
            }
            if (L.storm)
            {
                var rings = Storm.OuterRings(L);
                for (int i = 0; i < L.Count; i++)
                {
                    int w = e + Nav.E_Ring + (i >> 2), sh = (i & 3) << 3;
                    ne[w] = (ne[w] & ~(0xFF << sh)) | ((rings[i] & 0xFF) << sh);
                    PutF64(ne, e + Nav.E_FinalRad + i * 2, Storm.FinalRadiusAt(L, i));
                }
            }
        }

        // =====================================================================
        //  GPU
        // =====================================================================
        public static void KernelInit(Index1D li0, int off, ArrayView<int> ML, ArrayView<int> NIv, ArrayView<byte> WB, ArrayView<RunSt> RS, ArrayView<NavSt> NSv, ArrayView<int> Out)
        {
            int li = li0 + off;
            int b = li * MLI.Stride, wb = li * Nav.WBN, ni = li * NI;
            RunSt rs = default;
            rs.pmax = NIv[ni + 7]; rs.php = NIv[ni + 8]; rs.coins = NIv[ni + 9]; rs.provision = NIv[ni + 10]; rs.provisionCap = NIv[ni + 11];
            FreeMapGpu.Init(ML, li, ref rs.map, NIv[ni + 18]);
            rs.map.rev0 = (((ulong)(uint)NIv[ni + 20]) | (((ulong)(uint)NIv[ni + 21]) << 32)) | rs.map.knownMask;
            NavSt ns = default;
            ns.noPrune = NIv[ni + 19] & 1; ns.dbg = (NIv[ni + 19] >> 1) & 1; ns.ord = NIv[ni + 0]; ns.vane = NIv[ni + 1]; ns.weaponMats = NIv[ni + 2]; ns.toil0 = NIv[ni + 3]; ns.toilDown = NIv[ni + 4]; ns.floorHit = NIv[ni + 5]; ns.lures = NIv[ni + 6];
            ns.esc = FreeMapGpu.ReadF64(NIv, ni + 12); ns.fturnsN = FreeMapGpu.ReadF64(NIv, ni + 14); ns.fturnsE = FreeMapGpu.ReadF64(NIv, ni + 16);
            NavBot.Begin(ref ns);
            ns.step = 0;
            Nav.BuildHd(ML, b, WB, wb);
            RS[li] = rs; NSv[li] = ns;
            Out[li * 8] = 0;
        }

        /// <summary>1 層を 1 歩だけ進めて、 本物の同じ歩の記録と比べる (1 回の起動を短くするため 1 歩ずつ)。</summary>
        static void KernelStep(Index1D li, ArrayView<int> ML, ArrayView<int> NE, ArrayView<float> NF, ArrayView<int> WS, ArrayView<double> WD, ArrayView<byte> WB,
            ArrayView<int> RT, ArrayView<int> Trace, ArrayView<RunSt> RS, ArrayView<NavSt> NSv, ArrayView<int> Out)
        {
            int ob = li * 8;
            if (Out[ob] != 0) return;
            NavSt ns = NSv[li];
            if (ns.done != 0) return;
            RunSt rs = RS[li];
            int b = li * MLI.Stride, e = li * Nav.E_Stride, ws = li * Nav.WSN, wd = li * Nav.WDN, wb = li * Nav.WBN;
            int tb = li * TStride;
            int nRef = Trace[tb]; if (nRef < 0) nRef = -nRef;
            int step = ns.step;
            if (step >= nRef || step >= TraceRows) { Out[ob] = 2; Out[ob + 1] = step; Out[ob + 2] = nRef; return; }
            int kind = NavBot.Step(ML, NE, NF, WS, WD, WB, RT, b, e, ws, wd, wb, ref rs, ref ns, out int hop, out int macro, out int sv0, out int sv1, out int sv2, out int lk, out int bm, out int x0, out int c0, out int rh, out int p0, out int p1, out int p2, out int p3);
            ns.step = step + 1;
            bool atGoal = ns.done != 0 && ns.doneReason == 1, fin = kind == 4;
            int o = tb + 1 + step * NavBot.TR;
            int bad = -1, gv = 0;
            int g0 = kind, g1 = fin ? 0 : (kind == 1 ? hop : -1);
            int mh0 = KnownHash(rs.map.knownMask, rs.map.scoutedMask);
            if (Trace[o + 11] != mh0) { bad = 11; gv = mh0; }
            else if (Trace[o + 15] != lk) { bad = 15; gv = lk; }
            else if (Trace[o + 19] != rh) { bad = 19; gv = rh; }
            else if (Trace[o + 20] != p0) { bad = 20; gv = p0; }
            else if (Trace[o + 21] != p1) { bad = 21; gv = p1; }
            else if (Trace[o + 22] != p2) { bad = 22; gv = p2; }
            else if (Trace[o + 23] != p3) { bad = 23; gv = p3; }
            else if (Trace[o + 12] != sv0) { bad = 12; gv = sv0; }
            else if (Trace[o + 13] != sv1) { bad = 13; gv = sv1; }
            else if (Trace[o + 14] != sv2) { bad = 14; gv = sv2; }
            else if (Trace[o + 0] != g0) { bad = 0; gv = g0; }
            else if (Trace[o + 1] != g1) { bad = 1; gv = g1; }
            else if (macro != -2 && Trace[o + 2] != macro) { bad = 2; gv = macro; }
            else if (macro >= 0 && sv0 != -2 && Trace[o + 17] != x0) { bad = 17; gv = x0; }
            else if (macro >= 0 && Trace[o + 18] != c0) { bad = 18; gv = c0; }
            else if (macro >= 0 && sv0 != -2 && Trace[o + 16] != bm) { bad = 16; gv = bm; }
            else if (Trace[o + 3] != rs.map.me) { bad = 3; gv = rs.map.me; }
            else if (Trace[o + 4] != rs.map.turn) { bad = 4; gv = rs.map.turn; }
            else if (Trace[o + 5] != (atGoal ? 0 : rs.php)) { bad = 5; gv = atGoal ? 0 : rs.php; }
            else if (Trace[o + 6] != (atGoal ? 0 : rs.provision)) { bad = 6; gv = atGoal ? 0 : rs.provision; }
            else if (Trace[o + 7] != rs.map.instability) { bad = 7; gv = rs.map.instability; }
            else if (Trace[o + 8] != (atGoal ? 0 : rs.coins)) { bad = 8; gv = atGoal ? 0 : rs.coins; }
            else
            {
                int fm = rs.map.foeNode | (rs.map.foeMode << 8) | (rs.map.foeAlive << 12) | (rs.map.contact << 13) | (rs.map.dead << 15);
                if (Trace[o + 9] != fm) { bad = 9; gv = fm; }
                else if (Trace[o + 10] != (atGoal ? 0 : ns.lures)) { bad = 10; gv = atGoal ? 0 : ns.lures; }
                else
                {
                    int mh = KnownHash(rs.map.knownMask, rs.map.scoutedMask);
                    if (Trace[o + 11] != mh) { bad = 11; gv = mh; }
                }
            }
            if (bad == 15) { int nn = ML[b + MLI.NodeCount]; for (int q = 0; q < nn; q++) { var lq = Nav.LookOf(ML, NE, b, e, ref rs, q); WD[wd + 100 + q * 3] = lq.mean; WD[wd + 101 + q * 3] = lq.lose; WD[wd + 102 + q * 3] = lq.sd; } }
            if (bad >= 0) { Out[ob] = 1; Out[ob + 1] = step; Out[ob + 2] = bad; Out[ob + 3] = gv; Out[ob + 4] = Trace[o + bad]; Out[ob + 5] = macro; Out[ob + 6] = hop; Out[ob + 7] = rs.runOver; }
            else if (rs.runOver != 0) { Out[ob] = 3; Out[ob + 1] = step; Out[ob + 2] = rs.runOver; }
            else if (ns.done == 0 && kind == 4) ns.done = 1;
            if (ns.done != 0 && bad < 0 && Out[ob] == 0 && ns.step != nRef) { Out[ob] = 2; Out[ob + 1] = ns.step; Out[ob + 2] = nRef; }
            RS[li] = rs; NSv[li] = ns;
        }

        static int KnownHash(ulong a, ulong b) { ulong x = a * 0x9E3779B97F4A7C15UL ^ (b + 0x7F4A7C15UL) * 0xC2B2AE3D27D4EB4FUL; return (int)(uint)(x >> 32 ^ x); }

        public static int RunGpu(Layers L, float[] nf, double cpuSec, string outFile) => Environment.GetEnvironmentVariable("NAV_LEGACY") == "1" ? RunGpuLegacy(L, nf, cpuSec, outFile) : NavWarp.RunGpuWarp(L, nf, cpuSec, outFile);   // NAV_LEGACY=1: 1 層 1 本の前の版 (食い違いの切り分け)

        public static int RunGpuLegacy(Layers L, float[] nf, double cpuSec, string outFile)
        {
            int n = L.n;
            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dML = dev.Allocate1D(L.ml); using var dNE = dev.Allocate1D(L.ne); using var dNF = dev.Allocate1D(nf); using var dNI = dev.Allocate1D(L.ni);
            using var dRT = dev.Allocate1D(RunTables.RT); using var dTr = dev.Allocate1D(L.trace);
            using var dWS = dev.Allocate1D<int>((long)n * Nav.WSN); using var dWD = dev.Allocate1D<double>((long)n * Nav.WDN); using var dWB = dev.Allocate1D<byte>((long)n * Nav.WBN);
            using var dOut = dev.Allocate1D<int>(n * 8);
            using var dRS = dev.Allocate1D<RunSt>(n); using var dNS = dev.Allocate1D<NavSt>(n);
            var kInit = dev.LoadAutoGroupedStreamKernel<Index1D, int, ArrayView<int>, ArrayView<int>, ArrayView<byte>, ArrayView<RunSt>, ArrayView<NavSt>, ArrayView<int>>(KernelInit);
            var kStep = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, ArrayView<int>, ArrayView<float>, ArrayView<int>, ArrayView<double>, ArrayView<byte>, ArrayView<int>, ArrayView<int>, ArrayView<RunSt>, ArrayView<NavSt>, ArrayView<int>>(KernelStep);
            var sw = Stopwatch.StartNew();
            int ichunk = 512;
            for (int s0 = 0; s0 < n; s0 += ichunk) { kInit(Math.Min(ichunk, n - s0), s0, dML.View, dNI.View, dWB.View, dRS.View, dNS.View, dOut.View); dev.Synchronize(); }
            int maxRows = 0; for (int i = 0; i < n; i++) maxRows = Math.Max(maxRows, Math.Abs(L.trace[i * TStride]));
            double worst = 0;
            for (int st = 0; st <= maxRows; st++)
            {
                var sl = Stopwatch.StartNew();
                kStep(n, dML.View, dNE.View, dNF.View, dWS.View, dWD.View, dWB.View, dRT.View, dTr.View, dRS.View, dNS.View, dOut.View);
                dev.Synchronize();
                worst = Math.Max(worst, sl.Elapsed.TotalSeconds);
            }
            Console.WriteLine($"[Flow E] 1 回の起動 最長 {worst:F2} 秒・{maxRows + 1} 回");
            double gsec = sw.Elapsed.TotalSeconds;
            var o = dOut.GetAsArray1D(); var wdh = dWD.GetAsArray1D();
            int ok = 0, bad = 0, steps = 0; var sb = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++)
            {
                int nr = L.trace[i * TStride]; if (nr < 0) nr = -nr; steps += nr;
                if (o[i * 8] == 0) ok++;
                else { bad++; if (bad <= 8 && o[i*8+2] == 15) { var sbl = new System.Text.StringBuilder(); for (int q = 0; q < 50; q++) sbl.Append($"{q}:{wdh[(long)i*Nav.WDN+100+q*3]:F4}/{wdh[(long)i*Nav.WDN+101+q*3]:F4}/{wdh[(long)i*Nav.WDN+102+q*3]:F4} "); Console.WriteLine("[gpu look] layer " + i + " " + sbl); }
                    if (bad <= 8) sb.AppendLine($"層 {i} (深さ {Depths[i % 6]}): 種類 {o[i*8]} 歩 {o[i*8+1]} 欄 {o[i*8+2]} GPU {o[i*8+3]} 本物 {o[i*8+4]} macro {o[i*8+5]} hop {o[i*8+6]} over {o[i*8+7]} | NI [{string.Join(",", L.ni.AsSpan(i * NI, NI).ToArray())}] fT {BitConverter.Int64BitsToDouble((long)(((ulong)(uint)L.ni[i*NI+15] << 32) | (uint)L.ni[i*NI+14]))}/{BitConverter.Int64BitsToDouble((long)(((ulong)(uint)L.ni[i*NI+17] << 32) | (uint)L.ni[i*NI+16]))} | ref行 [{string.Join(",", L.trace.AsSpan(i * TStride + 1 + o[i*8+1] * NavBot.TR, NavBot.TR).ToArray())}] 前行 [{(o[i*8+1] > 0 ? string.Join(",", L.trace.AsSpan(i * TStride + 1 + (o[i*8+1]-1) * NavBot.TR, NavBot.TR).ToArray()) : "")}]"); }
            }
            var kc = new int[5]; int macroN = 0, stormRows = 0, goalEnd = 0, deadEnd = 0, capEnd = 0;
            for (int i = 0; i < n; i++) { int nr = Math.Abs(L.trace[i * TStride]); for (int r = 0; r < nr; r++) { int o2 = i * TStride + 1 + r * NavBot.TR; kc[L.trace[o2]]++; if (L.trace[o2 + 2] >= 0) macroN++; if (L.trace[o2 + 12] != -2) stormRows++; } int lo = i * TStride + 1 + (nr - 1) * NavBot.TR; if (L.trace[lo] == 4) capEnd++; else if (((L.trace[lo + 9] >> 15) & 1) != 0) deadEnd++; else goalEnd++; }
            Console.WriteLine($"[Flow E] 歩の内訳: 移動 {kc[1]}・囮罠 {kc[2]}・測量 {kc[3]}・終わり (動けない・上限) {kc[4]}・MacroTarget を評価した歩 {macroN}・嵐の見方がある歩 {stormRows}・層の終わり: 終点 {goalEnd} / 死 {deadEnd} / 行動の上限 {capEnd}");
            string line = $"[Flow E] {n} 層・{steps} 歩: 一致 {ok} / 不一致 {bad}・GPU {gsec:F2} 秒 ({n / gsec:F1} 層/秒)・本物 {cpuSec:F1} 秒 ({n / Math.Max(cpuSec, 1e-9):F1} 層/秒)";
            Console.WriteLine(line); Console.Write(sb.ToString());
            File.WriteAllText(outFile, line + Environment.NewLine + sb);
            return bad == 0 ? 0 : 1;
        }


        static void KernelExp(Index1D i, ArrayView<double> xs, ArrayView<double> ys) { ys[i] = Nav.ExpD(xs[i]); }
        public static int ExpTest(int n)
        {
            var r = new Random(5); var xs = new double[n];
            for (int i = 0; i < n; i++) { double z = r.NextDouble() * 8; xs[i] = -z * z; }
            using var ctx = Gpu.NewContext(); using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dx = dev.Allocate1D(xs); using var dy = dev.Allocate1D<double>(n);
            var k = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<double>, ArrayView<double>>(KernelExp);
            k(n, dx.View, dy.View); dev.Synchronize();
            var ys = dy.GetAsArray1D(); int bad = 0; long maxUlp = 0;
            for (int i = 0; i < n; i++) { long d = Math.Abs(BitConverter.DoubleToInt64Bits(Math.Exp(xs[i])) - BitConverter.DoubleToInt64Bits(ys[i])); if (d != 0) bad++; if (d > maxUlp) maxUlp = d; }
            Console.WriteLine($"[exp] {n} 点: 食い違い {bad}・最大 {maxUlp} ulp");
            return bad == 0 ? 0 : 1;
        }


        // ── MacroGain の単体の突き合わせ (本物の MacroGain と GPU の MacroGain を乱数の状態で) ──
        static void KernelGain(Index1D i, ArrayView<float> NF, ArrayView<float> fin, ArrayView<int> iin, ArrayView<double> din, ArrayView<float> fout, ArrayView<int> iout)
        {
            MacroSim s = default; int fb = i * 10, ib = i * 8, db = i * 3;
            s.hp = fin[fb]; s.coins = fin[fb + 1]; s.supply = fin[fb + 2]; s.cap = fin[fb + 3]; s.pts = fin[fb + 4]; s.stormMul = fin[fb + 5]; s.stormAdd = fin[fb + 6]; s.var_ = fin[fb + 7];
            s.toil = iin[ib]; s.hpTail = iin[ib + 1]; s.trackVar = iin[ib + 2];
            int type = iin[ib + 3]; bool rev = iin[ib + 4] != 0; int layer = iin[ib + 5];
            NavSt ns = default; ns.vane = iin[ib + 6]; ns.weaponMats = iin[ib + 7]; ns.toilDown = 0;
            RunSt rs = default;
            Nav.Look fl = default; fl.mean = din[db]; fl.lose = din[db + 1]; fl.sd = din[db + 2];
            float g = Nav.MacroGain(NF, ref ns, ref rs, type, rev, layer, ref s, ref fl);
            int ob = i * 10;
            fout[ob] = g; fout[ob + 1] = s.hp; fout[ob + 2] = s.coins; fout[ob + 3] = s.supply; fout[ob + 4] = s.pts; fout[ob + 5] = s.var_; iout[i * 8] = s.toil;
        }

        public static int GainTest(int n)
        {
            RunTables.Build(); RefSuper.Init();
            var ar = RefSuper.Runner; var nf = BuildNF(ar);
            var t = typeof(AutoRunner);
            var ms = t.GetNestedType("MacroSim", BindingFlags.NonPublic | BindingFlags.Public);
            var fls = t.GetNestedType("FightLook", BindingFlags.NonPublic | BindingFlags.Public);
            var gain = null as MethodInfo;
            foreach (var m in t.GetMethods(P)) if (m.Name == "MacroGain" && m.GetParameters().Length == 5) gain = m;
            var run = GameManager.Instance.Run;
            int[] types = { (int)TileType.Battle, (int)TileType.EliteBattle, (int)TileType.Rest, (int)TileType.Shop, (int)TileType.Treasure, (int)TileType.Exchange, (int)TileType.Event, (int)TileType.SupplyDepot, (int)TileType.Trap, (int)TileType.Outpost };
            var rnd = new Random(11);
            var fin = new float[n * 10]; var iin = new int[n * 8]; var din = new double[n * 3];
            var rf = new float[n * 10]; var ri = new int[n * 8];
            for (int i = 0; i < n; i++)
            {
                fin[i * 10] = (float)rnd.NextDouble(); fin[i * 10 + 1] = (float)(rnd.Next(0, 200)); fin[i * 10 + 2] = rnd.Next(0, 12); fin[i * 10 + 3] = rnd.Next(5, 11); fin[i * 10 + 4] = rnd.Next(0, 40);
                fin[i * 10 + 5] = rnd.Next(3) == 0 ? 1.7f : 0f; fin[i * 10 + 6] = rnd.Next(3) == 0 ? (float)(rnd.NextDouble() * 0.1) : 0f; fin[i * 10 + 7] = (float)(rnd.NextDouble() * 0.05);
                iin[i * 8] = rnd.Next(0, 3); iin[i * 8 + 1] = rnd.Next(2); iin[i * 8 + 2] = rnd.Next(2); iin[i * 8 + 3] = types[rnd.Next(types.Length)]; iin[i * 8 + 4] = rnd.Next(4) != 0 ? 1 : 0; iin[i * 8 + 5] = rnd.Next(6); iin[i * 8 + 6] = rnd.Next(2); iin[i * 8 + 7] = rnd.Next(3);
                din[i * 3] = rnd.NextDouble() * 0.4; din[i * 3 + 1] = rnd.NextDouble() * 0.3; din[i * 3 + 2] = rnd.NextDouble() * 0.2;
                // 本物
                object s = Activator.CreateInstance(ms);
                void Set(string f, object v) => ms.GetField(f).SetValue(s, v);
                Set("hp", fin[i * 10]); Set("coins", fin[i * 10 + 1]); Set("supply", fin[i * 10 + 2]); Set("cap", fin[i * 10 + 3]); Set("pts", fin[i * 10 + 4]); Set("stormMul", fin[i * 10 + 5]); Set("stormAdd", fin[i * 10 + 6]); Set("var", fin[i * 10 + 7]);
                Set("toil", iin[i * 8]); Set("hpTail", iin[i * 8 + 1] != 0); Set("trackVar", iin[i * 8 + 2] != 0);
                var fl = Activator.CreateInstance(fls); fls.GetField("mean").SetValue(fl, din[i * 3]); fls.GetField("lose").SetValue(fl, din[i * 3 + 1]); fls.GetField("sd").SetValue(fl, din[i * 3 + 2]);
                var node = new MapNode("x", 0, 0, (TileType)iin[i * 8 + 3]) { revealed = iin[i * 8 + 4] != 0 };
                run.ownedPassiveItems.Clear(); if (iin[i * 8 + 6] != 0) run.ownedPassiveItems.Add(ItemIds.MacroVane);
                run.weaponMaterials = iin[i * 8 + 7];
                var args = new object[] { node, iin[i * 8 + 5], run, s, fl };
                // 引数 4 つ目は ref・5 つ目は in
                var ps = gain.GetParameters();
                float g = (float)gain.Invoke(ar, args);
                s = args[3];
                rf[i * 10] = g; rf[i * 10 + 1] = (float)ms.GetField("hp").GetValue(s); rf[i * 10 + 2] = (float)ms.GetField("coins").GetValue(s); rf[i * 10 + 3] = (float)ms.GetField("supply").GetValue(s);
                rf[i * 10 + 4] = (float)ms.GetField("pts").GetValue(s); rf[i * 10 + 5] = (float)ms.GetField("var").GetValue(s); ri[i * 8] = (int)ms.GetField("toil").GetValue(s);
            }
            run.ownedPassiveItems.Clear();
            using var ctx = Gpu.NewContext(); using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dnf = dev.Allocate1D(nf); using var dfi = dev.Allocate1D(fin); using var dii = dev.Allocate1D(iin); using var ddi = dev.Allocate1D(din);
            using var dfo = dev.Allocate1D<float>(n * 10); using var dio = dev.Allocate1D<int>(n * 8);
            var k = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<float>, ArrayView<float>, ArrayView<int>, ArrayView<double>, ArrayView<float>, ArrayView<int>>(KernelGain);
            k(n, dnf.View, dfi.View, dii.View, ddi.View, dfo.View, dio.View); dev.Synchronize();
            var gf = dfo.GetAsArray1D(); var gi = dio.GetAsArray1D(); int bad = 0;
            for (int i = 0; i < n; i++)
            {
                bool b2 = false;
                for (int q = 0; q < 6; q++) if (BitConverter.SingleToInt32Bits(gf[i * 10 + q]) != BitConverter.SingleToInt32Bits(rf[i * 10 + q])) b2 = true;
                if (gi[i * 8] != ri[i * 8]) b2 = true;
                if (b2) { bad++; if (bad <= 6) Console.WriteLine($"[gain] #{i} type {iin[i*8+3]} rev {iin[i*8+4]} layer {iin[i*8+5]} 状態 {string.Join(",", fin.AsSpan(i*10,8).ToArray())} toil {iin[i*8]} tail {iin[i*8+1]} var {iin[i*8+2]} GPU {string.Join(",", gf.AsSpan(i*10,6).ToArray())} 本物 {string.Join(",", rf.AsSpan(i*10,6).ToArray())}"); }
            }
            Console.WriteLine($"[gain] {n} 例: 食い違い {bad}");
            return bad == 0 ? 0 : 1;
        }


        static void KernelArr(Index1D i, ArrayView<double> o)
        {
            int ty = i % 14; int rev = (i / 14) % 2; double esc = (i / 28) * 0.25;
            o[i] = Nav.ExpectedArrivalPoints(ty, rev, esc, 1.0, 0.0, (double)0.7f);
        }
        public static int ArrTest()
        {
            int n = 14 * 2 * 4;
            using var ctx = Gpu.NewContext(); using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var d = dev.Allocate1D<double>(n);
            dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<double>>(KernelArr)(n, d.View); dev.Synchronize();
            var g = d.GetAsArray1D(); int bad = 0;
            for (int i = 0; i < n; i++)
            {
                int ty = i % 14; int rev = (i / 14) % 2; double esc = (i / 28) * 0.25;
                double r = StormNavView.ExpectedArrivalPoints((TileType)ty, rev != 0, esc, 1.0, 0.0, (double)0.7f);
                if (r != g[i]) { bad++; Console.WriteLine($"[arr] type {ty} rev {rev} esc {esc}: GPU {g[i]} 本物 {r}"); }
            }
            Console.WriteLine($"[arr] 食い違い {bad}"); return bad;
        }

        public static int VerifyE(int n, string[] args)
        {
            RunTables.Build();
            RefSuper.Init();
            var ar = RefSuper.Runner;
            var sw = Stopwatch.StartNew();
            var L = RefLayers(0, n, ar, Program.Work);
            double cpu = sw.Elapsed.TotalSeconds;
            return RunGpu(L, BuildNF(ar), cpu, Path.Combine(Program.Work, "out_flow_e.txt"));
        }

        // ── 書き出し・読み込み ──
        public static void Save(string f, Layers L)
        {
            using var w = new BinaryWriter(File.Create(f));
            w.Write(L.n);
            foreach (var a in new[] { L.ml, L.ne, L.ni, L.trace }) { w.Write(a.Length); var by = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, by, 0, by.Length); w.Write(by); }
        }

        public static Layers Load(string f)
        {
            using var r = new BinaryReader(File.OpenRead(f));
            var L = new Layers(r.ReadInt32());
            foreach (var a in new[] { L.ml, L.ne, L.ni, L.trace }) { int len = r.ReadInt32(); var by = r.ReadBytes(len * 4); Buffer.BlockCopy(by, 0, a, 0, by.Length); }
            return L;
        }

        public static int VerifyFiles(string[] files)
        {
            RunTables.Build(); RefSuper.Init();
            var parts = new List<Layers>(); foreach (var f in files) parts.Add(Load(f));
            int n = 0; foreach (var p in parts) n += p.n;
            var L = new Layers(n); int o = 0;
            foreach (var p in parts)
            {
                Array.Copy(p.ml, 0, L.ml, o * MLI.Stride, p.ml.Length); Array.Copy(p.ne, 0, L.ne, o * Nav.E_Stride, p.ne.Length);
                Array.Copy(p.ni, 0, L.ni, o * NI, p.ni.Length); Array.Copy(p.trace, 0, L.trace, (long)o * TStride, p.trace.Length); o += p.n;
            }
            return RunGpu(L, BuildNF(RefSuper.Runner), 0, Path.Combine(Program.Work, "out_flow_e.txt"));
        }

        public static int RefOnly(int from, int count, string file)
        {
            RunTables.Build(); RefSuper.Init();
            var sw = Stopwatch.StartNew();
            var L = RefLayers(from, count, RefSuper.Runner, Program.Work);
            Save(file, L);
            Console.WriteLine($"[nav-ref] {from}..{from + count - 1}: {sw.Elapsed.TotalSeconds:F1} 秒");
            return 0;
        }
    }
}
