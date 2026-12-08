// 段取り 5 (流れ C): 店 10,000 回突き合わせ (--verify-run-c)。
// 各訪問で 層(0..5)・所持秘宝(金の軸 6 品: 通行手形/紹介状/合札/見本箱/算盤/領収書/溶金の領主剣・軸ロック) を決定論的に変え、
// OpenShop → TryBuy(複数枠・素材・端子・物資・囮罠) → TryReroll(通常) → TryReroll(軸指定) → ShopRemoveTerminal → Close を
// GPU と本物 (ShopManager + GameManager) で全欄一致を確認する。
using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;

namespace GpuSim
{
    public struct ShopSnap
    {
        public RunSt st;
        public ShopSt shBefore;
        public int buy0, buy1, buyMat, buyTerm, remTerm, reroll0, reroll1;
        public ulong slotHashBefore, slotHashAfter;
    }

    public static class ShopVerify
    {
        public static ulong HashShop(ref ShopSt sh)
        {
            ulong h = 0xCBF29CE484222325UL;
            h = (h ^ (ulong)(uint)sh.slotCount) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)sh.termCount) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)Interop.FloatAsInt(sh.priceMul)) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)Interop.FloatAsInt(sh.nonHealConsPriceMul)) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)sh.rerollCount) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)sh.purchaseCount) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)sh.matCount) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)sh.freeRerollUsed) * 0x100000001B3UL;
            h = (h ^ (ulong)(uint)sh.provLeft) * 0x100000001B3UL;
            for (int i = 0; i < sh.slotCount; i++)
                h = (h ^ ShopGpu.GetSlotRaw(ref sh, i)) * 0x100000001B3UL;
            for (int i = 0; i < sh.termCount; i++)
                h = (h ^ (ulong)(uint)ShopGpu.GetTermRaw(ref sh, i)) * 0x100000001B3UL;
            return h;
        }

        public static void SetupShopScenario(ref RunSt s, int idx, ArrayView<int> RT)
        {
            int fl = idx % 6;
            s.currentFloor = fl;
            s.depth = RunFlow.DepthOf(fl);
            s.coins = 300 + (idx % 300);
            s.coinsSpent = 20 + (idx % 80);
            s.provision = (idx % 11 == 0) ? 0 : 10;
            s.provisionCap = 20;
            s.nextShopHalfPrice = (idx % 17 == 0) ? 1 : 0;
            s.nextShopPriceMul = (idx % 19 == 0) ? 0.8f : 1f;
            s.shopRobberyDone = (idx % 23 == 0) ? 1 : 0;

            // 金の軸の戦闘外 6 品 + 溶金の領主剣・見本箱・算盤・領収書・佯狂者の鈴を決定論的に組み合わせる
            int bits = idx;
            if ((bits & 1) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_MacroPass], RT);
            if ((bits & 2) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_MacroLetter], RT);
            if ((bits & 4) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_TrialTossToken], RT);
            if ((bits & 8) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_LinkSampleBox], RT);
            if ((bits & 16) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_MacroAbacus], RT);
            if ((bits & 32) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_MacroReceipt], RT);
            if ((bits & 64) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_GoldenKingSword], RT);
            if ((bits & 128) != 0) RunFlow.GainItem(ref s, RT[RTI.ID_YokyoBell], RT);

            // 軸ロック (半分の回で 4 枠ロック成立させる)
            if ((idx & 256) != 0)
            {
                int a0 = 1 + (idx % 8);
                int a1 = 1 + ((idx + 2) % 8);
                int a2 = 1 + ((idx + 5) % 8);
                int a3 = 1 + ((idx + 7) % 8);
                RunStOps.AddLockedAxis(ref s, a0);
                RunStOps.AddLockedAxis(ref s, a1);
                RunStOps.AddLockedAxis(ref s, a2);
                RunStOps.AddLockedAxis(ref s, a3);
            }
            else if ((idx & 512) != 0)
            {
                RunStOps.AddLockedAxis(ref s, 1 + (idx % 8));
                RunStOps.AddLockedAxis(ref s, 1 + ((idx + 3) % 8));
            }
        }

        public static void KernelRunC(Index1D idx, ulong masterSeed, ArrayView<int> RT, ArrayView<ulong> RKTable, ArrayView<ShopSnap> outs)
        {
            int i = idx;
            RunSt s = default;
            RunFlow.StartNewRun(ref s, masterSeed, i, 0, RT, RKTable);
            SetupShopScenario(ref s, i, RT);

            ShopGpu.OpenShop(ref s, RT, RKTable);
            ShopSnap sn = default;
            sn.shBefore = s.shop;
            sn.slotHashBefore = HashShop(ref s.shop);

            // 1. 購入: 枠 0 (パッシブ), 枠 5 (消費), 末尾 (素材), 端子 0, 端子除去
            sn.buy0 = ShopGpu.TryBuy(ref s, 0, RT) ? 1 : 0;
            sn.buy1 = ShopGpu.TryBuy(ref s, 5, RT) ? 1 : 0;
            sn.buyMat = ShopGpu.TryBuy(ref s, s.shop.slotCount - 1, RT) ? 1 : 0;
            sn.buyTerm = ShopGpu.ShopBuyTerminal(ref s, 0) ? 1 : 0;
            sn.remTerm = ShopGpu.ShopRemoveTerminal(ref s, 0, RT) ? 1 : 0;
            ShopGpu.TryBuyProvisionPack(ref s, RT);
            ShopGpu.TryBuyLure(ref s, RT);

            // 2. 通常リロール
            sn.reroll0 = ShopGpu.TryReroll(ref s, 0, RT, RKTable) ? 1 : 0;

            // 3. 軸指定リロール (金 または ロックした軸 0)
            int focus = (i % 3 == 0) ? RTI.AxisGold : (s.lockCount > 0 ? RunStOps.GetLockedAxis(ref s, 0) : RTI.AxisGold);
            sn.reroll1 = ShopGpu.TryReroll(ref s, focus, RT, RKTable) ? 1 : 0;
            sn.slotHashAfter = HashShop(ref s.shop);

            // 4. 退店 (溶金の領主剣の swordShopSpent 反映)
            ShopGpu.Close(ref s, RT);
            sn.st = s;
            outs[i] = sn;
        }

        static ShopSt CaptureRealShop(ShopManager sm, GameManager gm)
        {
            var inv = sm.Current;
            ShopSt sh = default;
            sh.slotCount = inv.slots.Count;
            sh.termCount = gm.TerminalShop.Count;
            sh.priceMul = inv.priceMultiplier;
            sh.nonHealConsPriceMul = inv.nonHealConsPriceMultiplier;
            sh.rerollCount = inv.rerollCount;
            sh.purchaseCount = inv.purchaseCount;
            sh.matCount = inv.materialPurchaseCount;
            sh.freeRerollUsed = inv.freeRerollUsed ? 1 : 0;
            sh.provLeft = sm.ProvisionPacksLeft;

            for (int i = 0; i < inv.slots.Count; i++)
            {
                var sl = inv.slots[i];
                int kind = sl.kind switch
                {
                    ShopSlotKind.Passive => ShopGpu.KindPassive,
                    ShopSlotKind.Consumable => ShopGpu.KindCons,
                    ShopSlotKind.Weapon => ShopGpu.KindWeapon,
                    ShopSlotKind.Dice => ShopGpu.KindDice,
                    ShopSlotKind.WeaponMaterial => ShopGpu.KindMaterial,
                    _ => ShopGpu.KindEmpty
                };
                int id = -1;
                if (!string.IsNullOrEmpty(sl.itemId))
                {
                    if (kind == ShopGpu.KindCons) RunTables.ConsIdByName.TryGetValue(sl.itemId, out id);
                    else if (kind == ShopGpu.KindDice) RunTables.DieIdByName.TryGetValue(sl.itemId, out id);
                    else RunTables.ItemIdByName.TryGetValue(sl.itemId, out id);
                }
                ShopGpu.SetSlotRaw(ref sh, i, ShopGpu.PackSlot(kind, id + 1, sl.price, sl.originalPrice, sl.discountPct, sl.sold ? 1 : 0));
            }
            for (int i = 0; i < gm.TerminalShop.Count; i++)
            {
                var ts = gm.TerminalShop[i];
                int tid = RunTables.TermIdByName[ts.id];
                ShopGpu.SetTermRaw(ref sh, i, ShopGpu.PackTermSlot(tid, ts.price, ts.sold ? 1 : 0));
            }
            return sh;
        }

        static string DiffShop(ref ShopSt a, ref ShopSt b)
        {
            if (a.slotCount != b.slotCount) return $"slotCount ref={a.slotCount} gpu={b.slotCount}";
            if (a.termCount != b.termCount) return $"termCount ref={a.termCount} gpu={b.termCount}";
            if (a.priceMul != b.priceMul) return $"priceMul ref={a.priceMul} gpu={b.priceMul}";
            if (a.nonHealConsPriceMul != b.nonHealConsPriceMul) return $"nonHealConsPriceMul ref={a.nonHealConsPriceMul} gpu={b.nonHealConsPriceMul}";
            for (int i = 0; i < a.slotCount; i++)
            {
                ulong ra = ShopGpu.GetSlotRaw(ref a, i), rb = ShopGpu.GetSlotRaw(ref b, i);
                if (ra != rb) return $"slot[{i}] ref=(k={ShopGpu.SlotKind(ra)},id={ShopGpu.SlotId(ra)},p={ShopGpu.SlotPrice(ra)},d={ShopGpu.SlotDiscPct(ra)},s={ShopGpu.SlotSold(ra)}) gpu=(k={ShopGpu.SlotKind(rb)},id={ShopGpu.SlotId(rb)},p={ShopGpu.SlotPrice(rb)},d={ShopGpu.SlotDiscPct(rb)},s={ShopGpu.SlotSold(rb)})";
            }
            for (int i = 0; i < a.termCount; i++)
            {
                int ra = ShopGpu.GetTermRaw(ref a, i), rb = ShopGpu.GetTermRaw(ref b, i);
                if (ra != rb) return $"term[{i}] ref=(t={ShopGpu.TermTid(ra)},p={ShopGpu.TermPrice(ra)}) gpu=(t={ShopGpu.TermTid(rb)},p={ShopGpu.TermPrice(rb)})";
            }
            return null;
        }

        public static int VerifyC(int count, ulong masterSeed)
        {
            RunTables.Build();

            // 1. GPU 実行
            using var ctx = Context.Create(b => b.Cuda().Optimize(OptimizationLevel.O1));
            var dev = ctx.GetPreferredDevice(false);
            using var acc = dev.CreateAccelerator(ctx);
            var kernel = acc.LoadAutoGroupedStreamKernel<Index1D, ulong, ArrayView<int>, ArrayView<ulong>, ArrayView<ShopSnap>>(KernelRunC);

            using var dRT = acc.Allocate1D(RunTables.RT);
            using var dRK = acc.Allocate1D(RunTables.RKTable);
            using var dOut = acc.Allocate1D<ShopSnap>(count);

            kernel(1, masterSeed, dRT.View, dRK.View, dOut.View);
            acc.Synchronize();

            var swGpu = Stopwatch.StartNew();
            kernel(count, masterSeed, dRT.View, dRK.View, dOut.View);
            acc.Synchronize();
            swGpu.Stop();

            var gpuOut = dOut.GetAsArray1D();

            // 2. 本物実行と比較
            var gm = GameManager.Instance;
            var sm = ShopManager.Instance;
            var openShopMi = typeof(GameManager).GetMethod("EnterShop", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            MetaProgression.MetaBuffApplicator.SuppressMetaRewards = true;
            UnityEngine.Debug.unityLogger.logEnabled = false;

            int match = 0, mismatch = 0;
            string firstDiff = null;
            var swCpu = Stopwatch.StartNew();

            for (int i = 0; i < count; i++)
            {
                GameRng.SetMasterSeed(masterSeed);
                GameRng.BeginRun(i);
                GameManager.SelectedClass = (ClassType)0;
                gm.StartNewRun();
                var run = gm.Run;

                int fl = i % 6;
                run.currentFloor = fl;
                run.coins = 300 + (i % 300);
                run.coinsSpent = 20 + (i % 80);
                run.provision = (i % 11 == 0) ? 0 : 10;
                run.provisionCap = 20;
                run.nextShopHalfPrice = (i % 17 == 0);
                run.nextShopPriceMul = (i % 19 == 0) ? 0.8f : 1f;
                run.shopRobberyDone = (i % 23 == 0);

                if ((i & 1) != 0) GameLoop.Loadout.Gain(run, ItemIds.MacroPass);
                if ((i & 2) != 0) GameLoop.Loadout.Gain(run, ItemIds.MacroLetter);
                if ((i & 4) != 0) GameLoop.Loadout.Gain(run, ItemIds.TrialTossToken);
                if ((i & 8) != 0) GameLoop.Loadout.Gain(run, ItemIds.LinkSampleBox);
                if ((i & 16) != 0) GameLoop.Loadout.Gain(run, ItemIds.MacroAbacus);
                if ((i & 32) != 0) GameLoop.Loadout.Gain(run, ItemIds.MacroReceipt);
                if ((i & 64) != 0) GameLoop.Loadout.Gain(run, ItemIds.GoldenKingSword);
                if ((i & 128) != 0) GameLoop.Loadout.Gain(run, YokyoSet.Bell);

                if ((i & 256) != 0)
                {
                    int[] ax = { 1 + (i % 8), 1 + ((i + 2) % 8), 1 + ((i + 5) % 8), 1 + ((i + 7) % 8) };
                    foreach (int a in ax) if (!run.lockedAxes.Contains(RunTables.NameByAxisId[a]) && run.lockedAxes.Count < 4) run.lockedAxes.Add(RunTables.NameByAxisId[a]);
                }
                else if ((i & 512) != 0)
                {
                    int[] ax = { 1 + (i % 8), 1 + ((i + 3) % 8) };
                    foreach (int a in ax) if (!run.lockedAxes.Contains(RunTables.NameByAxisId[a]) && run.lockedAxes.Count < 4) run.lockedAxes.Add(RunTables.NameByAxisId[a]);
                }

                openShopMi.Invoke(gm, null);
                var realBefore = CaptureRealShop(sm, gm);
                ulong hBefore = HashShop(ref realBefore);

                int b0 = sm.TryBuy(0, run) ? 1 : 0;
                int b1 = sm.TryBuy(5, run) ? 1 : 0;
                int bMat = sm.TryBuy(sm.Current.slots.Count - 1, run) ? 1 : 0;
                int bTerm = gm.ShopBuyTerminal(0) ? 1 : 0;
                int rTerm = gm.ShopRemoveTerminal(0) ? 1 : 0;
                sm.TryBuyProvisionPack(run);
                sm.TryBuyLure(run);

                int rr0 = gm.ShopReroll(null) ? 1 : 0;
                int focusId = (i % 3 == 0) ? RTI.AxisGold : (run.lockedAxes.Count > 0 ? RunTables.AxisIdOf(run.lockedAxes[0]) : RTI.AxisGold);
                int rr1 = gm.ShopReroll(RunTables.NameByAxisId[focusId]) ? 1 : 0;
                var realAfter = CaptureRealShop(sm, gm);
                ulong hAfter = HashShop(ref realAfter);

                gm.ExitShop();

                var refSt = RunRefHarness.Capture(gm);
                var g = gpuOut[i];

                string diff = null;
                if (g.slotHashBefore != hBefore) diff = "before: " + DiffShop(ref realBefore, ref g.shBefore);
                else if (g.buy0 != b0 || g.buy1 != b1 || g.buyMat != bMat || g.buyTerm != bTerm || g.remTerm != rTerm)
                    diff = $"buy flags real=({b0},{b1},{bMat},{bTerm},{rTerm}) gpu=({g.buy0},{g.buy1},{g.buyMat},{g.buyTerm},{g.remTerm})";
                else if (g.reroll0 != rr0 || g.reroll1 != rr1)
                    diff = $"reroll flags real=({rr0},{rr1}) gpu=({g.reroll0},{g.reroll1})";
                else if (g.slotHashAfter != hAfter) diff = $"slotHashAfter real={hAfter:X} gpu={g.slotHashAfter:X}";
                else diff = RunRefHarness.Compare(in refSt, in g.st);

                if (diff == null) match++;
                else
                {
                    mismatch++;
                    if (firstDiff == null) firstDiff = $"visit {i} (fl={fl}): {diff}";
                }
            }
            swCpu.Stop();

            double gpuRate = count / Math.Max(1e-6, swGpu.Elapsed.TotalSeconds);
            double cpuRate = count / Math.Max(1e-6, swCpu.Elapsed.TotalSeconds);
            int shopSz = Marshal.SizeOf<ShopSt>();
            int runSz = Marshal.SizeOf<RunSt>();
            Console.WriteLine($"[Flow C] {count} 店訪問: 一致 {match} / 不一致 {mismatch}・ShopSt={shopSz}B RunSt={runSz}B・GPU {gpuRate:F0} 店/秒 ({swGpu.Elapsed.TotalMilliseconds:F2}ms)・CPU {cpuRate:F0} 店/秒 ({swCpu.Elapsed.TotalSeconds:F2}s)");
            if (firstDiff != null) Console.WriteLine("最初の不一致: " + firstDiff);
            return mismatch == 0 ? 0 : 1;
        }
    }
}
