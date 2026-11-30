// 段取り 5 (流れ D): イベント 71 件・10,000 回突き合わせ (--verify-run-d)。
// 先頭 71 回は全 71 イベントを強制網羅、残り 9,929 回は通常抽選 (EventDatabase.Pick) +
// BOT 選択肢評価 (EventChoiceScorer.PickBestIndex + CompatPrng) + 実行 (EventEncounter.ResolveChoice) を
// GPU と本物で全欄一致確認する。
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using AutoTest;
using EventSystem;
using GameLoop;

namespace GpuSim
{
    public struct EvSnap
    {
        public RunSt st;
    }

    public static class EventVerify
    {
        static void SetupEventScenario(ref RunSt s, int idx, ArrayView<int> RT)
        {
            int fl = 1 + (idx % 4);   // 1..4 -> depth 1,3,5,6
            s.currentFloor = fl;
            s.depth = RunFlow.DepthOf(fl);
            s.coins = 10 + (idx % 120);
            s.weaponMaterials = (idx % 25);
            s.provision = 2 + (idx % 16);
            s.php = 20 + (idx % (s.pmax - 20 > 1 ? s.pmax - 20 : 1));
            if (s.php > s.pmax) s.php = s.pmax;
            if ((idx & 1) != 0) RunFlow.AddPassive(ref s, RT[RTI.ID_GoldScale], RT);
            if ((idx & 2) != 0) RunFlow.AddPassive(ref s, RT[RTI.ID_MacroLetter], RT);
            if ((idx & 4) != 0) RunStOps.AddLockedAxis(ref s, 1 + (idx % 8));
        }

        public static void KernelRunD(Index1D idx, ulong masterSeed, ArrayView<int> RT, ArrayView<int> ET, ArrayView<ulong> RKTable, ArrayView<EvSnap> outs)
        {
            int i = idx;
            RunSt s = default;
            RunFlow.StartNewRun(ref s, masterSeed, i, i & 3, RT, RKTable);
            SetupEventScenario(ref s, i, RT);

            int nEv = ET[ETI.N_Events];
            int ei = i < nEv ? i : EventGpu.PickEvent(ref s, false, ET, RKTable);
            if (ei >= 0)
            {
                int prngSeed = (int)(SimKernel.Draw(s.rng.salt, RKTable[RK.AutoRunEventTiebreak], i) & 0x7FFFFFFFUL);
                int best = EventGpu.PickBestChoice(ref s, ei, false, prngSeed, 0.10f, RT, ET);
                s.ev.bestChoice = best;
                int mask = EventGpu.ComputeSelectableMask(ref s, ei, false, RT, ET);
                int pick = (mask & (1 << best)) != 0 ? best : 0;
                if ((mask & (1 << pick)) == 0)
                {
                    for (int c = 0; c < 8; c++) if ((mask & (1 << c)) != 0) { pick = c; break; }
                }
                EventGpu.ResolveChoice(ref s, ei, pick, false, RT, ET, RKTable);
            }
            else
            {
                s.ev.currentEvId = -1;
            }

            outs[i] = new EvSnap { st = s };
        }

        public static int VerifyD(int count, ulong masterSeed)
        {
            RunTables.Build();
            EventTables.Build();
            int nEv = EventTables.EvTbl[ETI.N_Events];

            // 1. GPU 実行
            using var ctx = Context.Create(b => b.Cuda().Optimize(OptimizationLevel.O1));
            var dev = ctx.GetPreferredDevice(false);
            using var acc = dev.CreateAccelerator(ctx);
            var kernel = acc.LoadAutoGroupedStreamKernel<Index1D, ulong, ArrayView<int>, ArrayView<int>, ArrayView<ulong>, ArrayView<EvSnap>>(KernelRunD);

            using var dRT = acc.Allocate1D(RunTables.RT);
            using var dET = acc.Allocate1D(EventTables.EvTbl);
            using var dRK = acc.Allocate1D(RunTables.RKTable);
            using var dOut = acc.Allocate1D<EvSnap>(count);

            kernel(1, masterSeed, dRT.View, dET.View, dRK.View, dOut.View);
            acc.Synchronize();

            var swGpu = Stopwatch.StartNew();
            kernel(count, masterSeed, dRT.View, dET.View, dRK.View, dOut.View);
            acc.Synchronize();
            swGpu.Stop();

            var gpuOut = dOut.GetAsArray1D();

            // 2. 本物実行と比較
            var gm = GameManager.Instance;
            var ee = EventEncounter.Instance;
            MetaProgression.MetaBuffApplicator.SuppressMetaRewards = true;
            UnityEngine.Debug.unityLogger.logEnabled = false;
            EventChoiceScorer.TerminalPoints = null;
            EventChoiceScorer.AimEnd2 = false;
            GameHooks.ChooseOfferedPassive = null;
            GameHooks.ChooseStartingPassive = null;
            GameHooks.ChooseOfferedDie = null;
            GameHooks.ChooseTerminalReward = null;
            GameHooks.ChooseTerminalRemoval = null;
            GameHooks.BotDriving = true;

            var simProp = typeof(MapSystem.MapManager).GetProperty("Sim");
            var seenCov = new bool[nEv];
            int match = 0, mismatch = 0;
            string firstDiff = null;
            var swCpu = Stopwatch.StartNew();

            for (int i = 0; i < count; i++)
            {
                GameRng.SetMasterSeed(masterSeed);
                GameRng.BeginRun(i);
                GameManager.SelectedClass = (ClassType)(i & 3);
                gm.StartNewRun();
                if (MapSystem.MapManager.Instance != null) simProp?.SetValue(MapSystem.MapManager.Instance, null);
                var run = gm.Run;

                int fl = 1 + (i % 4);
                run.currentFloor = fl;
                run.coins = 10 + (i % 120);
                run.weaponMaterials = (i % 25);
                run.provision = 2 + (i % 16);
                run.playerHP = 20 + (i % (run.playerMaxHP - 20 > 1 ? run.playerMaxHP - 20 : 1));
                if (run.playerHP > run.playerMaxHP) run.playerHP = run.playerMaxHP;
                if ((i & 1) != 0) ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(run, ItemIds.GoldScale);
                if ((i & 2) != 0) ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(run, ItemIds.MacroLetter);
                if ((i & 4) != 0)
                {
                    string ax = RunTables.NameByAxisId[1 + (i % 8)];
                    if (!run.lockedAxes.Contains(ax) && run.lockedAxes.Count < 4) run.lockedAxes.Add(ax);
                }

                ee.Clear();
                ee.TakePendingTurns();
                ee.TakePendingNav();

                EventDefinition ev = i < nEv ? EventDatabase.All[i] : EventDatabase.Pick(run, false);
                int refEvId = ev != null ? EventTables.EvIdxById[ev.id] : -1;
                int refBest = 0, refMask = 0, refPick = 0, refBr = -1;
                int refCbt = 0, refElite = 0, refRand = 0, refTurns = 0, refRel = 0, refOth = 0;

                if (ev != null)
                {
                    seenCov[refEvId] = true;
                    ee.BeginWith(run, ev);
                    for (int c = 0; c < ev.choices.Count; c++)
                        if (EventChoice.Selectable(ev.choices, c, run)) refMask |= 1 << c;

                    int prngSeed = (int)(SimKernel.Draw(gpuOut[i].st.rng.salt, RunTables.RKTable[RK.AutoRunEventTiebreak], i) & 0x7FFFFFFFUL);
                    refBest = EventChoiceScorer.PickBestIndex(ev, run, new Random(prngSeed), 0.10f);
                    refPick = (refMask & (1 << refBest)) != 0 ? refBest : 0;
                    if ((refMask & (1 << refPick)) == 0)
                        for (int c = 0; c < ev.choices.Count; c++) if ((refMask & (1 << c)) != 0) { refPick = c; break; }

                    var res = ee.ResolveChoice(refPick);
                    if (res != null)
                    {
                        refBr = res.pickedBranch;
                        refCbt = res.triggerCombat ? 1 : 0;
                        refElite = res.triggerEliteCombat ? 1 : 0;
                        refRand = res.triggerRandomEvent ? 1 : 0;
                        refTurns = res.turnsToPass;
                        refRel = res.relicsGained;
                        refOth = res.otherGains;
                    }
                }

                var refSt = RunRefHarness.Capture(gm);
                // seenOnceEvents を EventTables の idx 基準で Capture し直す
                refSt.seenEv0 = 0; refSt.seenEv1 = 0;
                if (run.seenOnceEvents != null)
                    foreach (var sid in run.seenOnceEvents)
                        if (EventTables.EvIdxById.TryGetValue(sid, out int sei)) RunStOps.SetSeenEv(ref refSt, sei);

                var g = gpuOut[i].st;
                string diff = null;
                if (g.ev.currentEvId != refEvId) diff = $"evId ref={refEvId} gpu={g.ev.currentEvId}";
                else if (ev != null && g.ev.availMask != refMask) diff = $"availMask ref={refMask:X} gpu={g.ev.availMask:X}";
                else if (ev != null && g.ev.bestChoice != refBest) diff = $"bestChoice ref={refBest} gpu={g.ev.bestChoice}";
                else if (ev != null && g.ev.pickedBranch != refBr) diff = $"pickedBranch ref={refBr} gpu={g.ev.pickedBranch}";
                else if (ev != null && (g.ev.triggerCombat != refCbt || g.ev.triggerElite != refElite || g.ev.triggerRandomEv != refRand))
                    diff = $"triggers ref=({refCbt},{refElite},{refRand}) gpu=({g.ev.triggerCombat},{g.ev.triggerElite},{g.ev.triggerRandomEv})";
                else if (ev != null && (g.ev.pendingTurns != refTurns || g.ev.relicsGained != refRel || g.ev.otherGains != refOth))
                    diff = $"gains ref=(t={refTurns},r={refRel},o={refOth}) gpu=(t={g.ev.pendingTurns},r={g.ev.relicsGained},o={g.ev.otherGains})";
                else diff = RunRefHarness.Compare(in refSt, in g);

                if (diff == null) match++;
                else
                {
                    mismatch++;
                    if (firstDiff == null) firstDiff = $"visit {i} (ev={refEvId}:{(refEvId >= 0 ? EventTables.EvNameByIdx[refEvId] : "none")}): {diff}";
                }
            }
            swCpu.Stop();

            int covered = 0;
            for (int e = 0; e < nEv; e++) if (seenCov[e]) covered++;
            double gpuRate = count / Math.Max(1e-6, swGpu.Elapsed.TotalSeconds);
            double cpuRate = count / Math.Max(1e-6, swCpu.Elapsed.TotalSeconds);
            int evSz = Marshal.SizeOf<EvSt>();
            int runSz = Marshal.SizeOf<RunSt>();
            Console.WriteLine($"[Flow D] {count} イベント訪問 (網羅 {covered}/{nEv} 件): 一致 {match} / 不一致 {mismatch}・EvTbl={EventTables.EvTbl.Length * 4}B EvSt={evSz}B RunSt={runSz}B・GPU {gpuRate:F0} 件/秒 ({swGpu.Elapsed.TotalMilliseconds:F2}ms)・CPU {cpuRate:F0} 件/秒 ({swCpu.Elapsed.TotalSeconds:F2}s)");
            if (firstDiff != null) Console.WriteLine("最初の不一致: " + firstDiff);
            return mismatch == 0 ? 0 : 1;
        }
    }
}
