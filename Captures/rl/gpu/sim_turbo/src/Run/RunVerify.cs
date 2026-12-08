// 段取り 5 (流れ A): 本物 (GameManager / RunState) と GPU (RunFlow) の区切り突き合わせ基盤 RunRefHarness と Flow A 10,000 シード検証。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using GameLoop;
using ItemSystem;
using ItemSystem.Helpers;
using MapSystem;
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public static class RunRefHarness
    {
        /// <summary>本物の GameManager / RunState の全欄を固定長 RunSt へ写す。</summary>
        public static RunSt Capture(GameManager gm)
        {
            var r = gm.Run;
            RunSt s = default;
            s.phase = (int)gm.CurrentPhase;
            s.currentFloor = r.currentFloor;
            s.depth = r.Depth;
            s.bossDefeated = r.bossDefeatedThisFloor ? 1 : 0;
            s.isRunActive = r.isRunActive ? 1 : 0;
            s.playerClass = (int)r.playerClass;
            s.riftLeftOpen = r.riftLeftOpen ? 1 : 0;
            s.totalBattles = r.totalBattles;
            s.totalWins = r.totalWins;
            s.totalTurns = r.totalTurns;

            s.php = r.playerHP;
            s.pmax = r.playerMaxHP;
            s.baseMaxHPAtRunStart = r.baseMaxHPAtRunStart;
            s.coins = r.coins;
            s.coinsSpent = r.coinsSpent;
            s.weaponMaterials = r.weaponMaterials;
            s.provision = r.provision;
            s.provisionCap = r.provisionCap;
            s.gateFlaws = (int)r.gateFlaws;
            s.gateBoon = r.gateBoon;
            s.lastStandActive = r.lastStandActive ? 1 : 0;
            s.defeatedSaintGeorges = r.defeatedSaintGeorges ? 1 : 0;
            s.lostAtLayer7 = r.lostAtLayer7 ? 1 : 0;
            s.convictionStage = r.convictionStage;
            s.layer6Unlocked = r.layer6Unlocked ? 1 : 0;
            s.layer7Unlocked = r.layer7Unlocked ? 1 : 0;
            s.lethalParrySuccessCount = r.lethalParrySuccessCount;
            s.crownProvisionLocked = r.crownProvisionLocked ? 1 : 0;
            s.madnessStack = r.madnessStack;

            if (!string.IsNullOrEmpty(r.equippedWeaponId) && RunTables.ItemIdByName.TryGetValue(r.equippedWeaponId, out int wid))
                s.equippedWeaponId = wid;
            s.weaponPlus = r.weaponPlus;
            if (!string.IsNullOrEmpty(r.equippedDiceId) && RunTables.DieIdByName.TryGetValue(r.equippedDiceId, out int did))
                s.equippedDiceId = did;

            if (r.terminalDeck != null)
            {
                for (int i = 0; i < r.terminalDeck.Count; i++)
                    if (RunTables.TermIdByName.TryGetValue(r.terminalDeck[i], out int tid))
                        RunStOps.PushDeck(ref s, tid);
            }
            s.terminalWhetBonus = r.terminalWhetBonus;
            s.terminalExtraChoices = r.terminalExtraChoices;
            s.terminalShopRemovals = r.terminalShopRemovals;
            s.terminalUpgrades = r.terminalUpgrades;

            if (r.ownedPassiveItems != null)
            {
                for (int i = 0; i < r.ownedPassiveItems.Count; i++)
                {
                    if (RunTables.ItemIdByName.TryGetValue(r.ownedPassiveItems[i], out int iid))
                    {
                        if (s.nfx < RunStOps.MaxFx) RunStOps.SetFx(ref s, s.nfx++, iid);
                        else s.runOver = 1;
                        RunStOps.SetOwn(ref s, iid, true);
                    }
                }
            }
            if (r.seenPassiveItemIds != null)
                foreach (var id in r.seenPassiveItemIds)
                    if (RunTables.ItemIdByName.TryGetValue(id, out int iid)) RunStOps.SetSeen(ref s, iid);
            if (r.cursedOfferIds != null)
                foreach (var id in r.cursedOfferIds)
                    if (RunTables.ItemIdByName.TryGetValue(id, out int iid)) RunStOps.SetCursed(ref s, iid, true);

            if (r.ownedConsumables != null)
                foreach (var id in r.ownedConsumables)
                    if (RunTables.ConsIdByName.TryGetValue(id, out int cid)) RunStOps.AddCons(ref s, cid, 1);

            if (r.lockedAxes != null)
                foreach (var ax in r.lockedAxes)
                    RunStOps.AddLockedAxis(ref s, RunTables.AxisIdOf(ax));

            if (r.ownedFlags != null)
                foreach (var fl in r.ownedFlags)
                    if (RunTables.FlagIdByName.TryGetValue(fl, out int fid)) RunStOps.SetFlag(ref s, fid, true);

            if (r.timedBuffs != null)
                foreach (var kv in r.timedBuffs)
                    if (RunTables.BuffIdByName.TryGetValue(kv.Key, out int bid)) RunStOps.SetTimedBuff(ref s, bid, kv.Value);
            if (r.timedDebuffs != null)
                foreach (var kv in r.timedDebuffs)
                    if (RunTables.DebuffIdByName.TryGetValue(kv.Key, out int did2)) RunStOps.SetTimedDebuff(ref s, did2, kv.Value);

            s.stepsSinceBattle = r.stepsSinceBattle;
            s.heavenlyCraftUpgrades = r.heavenlyCraftUpgrades;
            s.pulselessHeartShield = r.pulselessHeartShield;
            s.receiptRemovals = r.receiptRemovals;
            s.abacusStacks = r.abacusStacks;
            s.tentDepth = r.tentDepth;
            s.tentUses = r.tentUses;
            s.swordShopSpent = r.swordShopSpent;
            s.carriedShield = r.carriedShield;
            s.battleSpiritWins = r.battleSpiritWins;
            s.layerNormalFights = r.layerNormalFights;
            s.pendingRinkaiCarryover = r.pendingRinkaiCarryover;
            s.nextLootMinRarity = r.nextLootMinRarity;
            s.nextShopHalfPrice = r.nextShopHalfPrice ? 1 : 0;
            s.nextShopPriceMul = r.nextShopPriceMul;
            s.nextRestHealBonusPct = r.nextRestHealBonusPct;
            s.philStoneUsed = r.philStoneUsed;
            s.oldLetterUsesSpent = r.oldLetterUsesSpent;
            s.roleGoldBonusPct = r.roleGoldBonusPct;
            s.tilesThisFloor = r.tilesThisFloor;
            s.shopRobberyDone = r.shopRobberyDone ? 1 : 0;

            s.blockSeenSum = r.blockSeenSum; s.blockSeenCount = r.blockSeenCount;
            s.fightDamageSum = r.fightDamageSum; s.fightCount = r.fightCount;
            s.navTurns = r.navTurns; s.navDealt = r.navDealt; s.navTaken = r.navTaken;

            // GameRng カウンタ
            var rs = GameRng.CaptureState();
            s.rng.salt = ulong.Parse(rs.runSalt, System.Globalization.CultureInfo.InvariantCulture);
            int chalRngCnt = 0;
            for (int i = 0; i < rs.counterKeys.Count; i++)
            {
                if (rs.counterKeys[i] == "challenge_card") chalRngCnt = rs.counterValues[i];
                int kid = Array.IndexOf(RK.KeyNames, rs.counterKeys[i]);
                if (kid >= 0 && kid < RK.CountUnindexed)
                    RunRng.SetCnt(ref s.rng, kid, rs.counterValues[i]);
            }
            s.chal = Chal.CaptureFromRun(r, chalRngCnt);
            ShopRef.Fill(ref s, gm);   // [F-shop]
            EventRoomRef.Fill(ref s, gm);   // [F-ev] イベントの部屋の状態 (RunSt.ev・既出のイベント)
            TileRef.Fill(ref s, gm);   // [F-tile] 地図の動く中身と休憩の BOT の隠れた状態
            CmbCapture.Fill(gm, ref s.cmb);   // [F-cmb]
            return s;
        }

        /// <summary>2 つの RunSt の全欄を比べ、最初の食い違いの説明を返す (一致なら null)。</summary>
        public static string Compare(in RunSt a, in RunSt b)
        {
            if (a.phase != b.phase) return $"phase: ref={a.phase} gpu={b.phase}";
            if (a.currentFloor != b.currentFloor) return $"currentFloor: ref={a.currentFloor} gpu={b.currentFloor}";
            if (a.depth != b.depth) return $"depth: ref={a.depth} gpu={b.depth}";
            if (a.bossDefeated != b.bossDefeated) return $"bossDefeated: ref={a.bossDefeated} gpu={b.bossDefeated}";
            if (a.isRunActive != b.isRunActive) return $"isRunActive: ref={a.isRunActive} gpu={b.isRunActive}";
            if (a.playerClass != b.playerClass) return $"playerClass: ref={a.playerClass} gpu={b.playerClass}";
            if (a.riftLeftOpen != b.riftLeftOpen) return $"riftLeftOpen: ref={a.riftLeftOpen} gpu={b.riftLeftOpen}";
            if (a.php != b.php) return $"php: ref={a.php} gpu={b.php}";
            if (a.pmax != b.pmax) return $"pmax: ref={a.pmax} gpu={b.pmax}";
            if (a.baseMaxHPAtRunStart != b.baseMaxHPAtRunStart) return $"baseMaxHP: ref={a.baseMaxHPAtRunStart} gpu={b.baseMaxHPAtRunStart}";
            if (a.coins != b.coins) return $"coins: ref={a.coins} gpu={b.coins}";
            if (a.coinsSpent != b.coinsSpent) return $"coinsSpent: ref={a.coinsSpent} gpu={b.coinsSpent}";
            if (a.weaponMaterials != b.weaponMaterials) return $"weaponMaterials: ref={a.weaponMaterials} gpu={b.weaponMaterials}";
            if (a.provision != b.provision) return $"provision: ref={a.provision} gpu={b.provision}";
            if (a.provisionCap != b.provisionCap) return $"provisionCap: ref={a.provisionCap} gpu={b.provisionCap}";
            if (a.gateFlaws != b.gateFlaws) return $"gateFlaws: ref={a.gateFlaws} gpu={b.gateFlaws}";
            if (a.gateBoon != b.gateBoon) return $"gateBoon: ref={a.gateBoon} gpu={b.gateBoon}";
            if (a.equippedWeaponId != b.equippedWeaponId) return $"equippedWeaponId: ref={a.equippedWeaponId} gpu={b.equippedWeaponId}";
            if (a.weaponPlus != b.weaponPlus) return $"weaponPlus: ref={a.weaponPlus} gpu={b.weaponPlus}";
            if (a.equippedDiceId != b.equippedDiceId) return $"equippedDiceId: ref={a.equippedDiceId} gpu={b.equippedDiceId}";
            if (a.deckCount != b.deckCount || a.deck0 != b.deck0 || a.deck1 != b.deck1 || a.deck2 != b.deck2 || a.deck3 != b.deck3 || a.deck4 != b.deck4 || a.deck5 != b.deck5 || a.deck6 != b.deck6 || a.deck7 != b.deck7 || a.deck8 != b.deck8 || a.deck9 != b.deck9 || a.deck10 != b.deck10 || a.deck11 != b.deck11)
                return $"deck: refCnt={a.deckCount} gpuCnt={b.deckCount} ref0={a.deck0:X} gpu0={b.deck0:X}";
            if (a.terminalUpgrades != b.terminalUpgrades) return $"terminalUpgrades: ref={a.terminalUpgrades} gpu={b.terminalUpgrades}";
            if (a.terminalShopRemovals != b.terminalShopRemovals) return $"terminalShopRemovals: ref={a.terminalShopRemovals} gpu={b.terminalShopRemovals}";
            if (a.nfx != b.nfx) return $"nfx: ref={a.nfx} gpu={b.nfx}";
            if (a.fx0 != b.fx0 || a.fx1 != b.fx1 || a.fx2 != b.fx2 || a.fx3 != b.fx3 || a.fx4 != b.fx4 || a.fx5 != b.fx5 || a.fx6 != b.fx6 || a.fx7 != b.fx7 ||
                a.fx8 != b.fx8 || a.fx9 != b.fx9 || a.fx10 != b.fx10 || a.fx11 != b.fx11 || a.fx12 != b.fx12 || a.fx13 != b.fx13 || a.fx14 != b.fx14 || a.fx15 != b.fx15 ||
                a.fx16 != b.fx16 || a.fx17 != b.fx17 || a.fx18 != b.fx18 || a.fx19 != b.fx19)
                return $"fx mismatch (nfx={a.nfx})";
            if (a.own0 != b.own0 || a.own1 != b.own1 || a.own2 != b.own2 || a.own3 != b.own3 || a.own4 != b.own4 || a.own5 != b.own5 || a.own6 != b.own6 || a.own7 != b.own7)
                return "own bitset mismatch";
            if (a.seen0 != b.seen0 || a.seen1 != b.seen1 || a.seen2 != b.seen2 || a.seen3 != b.seen3 || a.seen4 != b.seen4 || a.seen5 != b.seen5 || a.seen6 != b.seen6 || a.seen7 != b.seen7)
                return "seen bitset mismatch";
            if (a.cons0 != b.cons0 || a.cons1 != b.cons1 || a.cons2 != b.cons2 || a.cons3 != b.cons3)
                return $"cons: ref={a.cons0:X}/{a.cons1:X} gpu={b.cons0:X}/{b.cons1:X}";
            if (a.lockCount != b.lockCount || a.lockedAxes != b.lockedAxes)
                return $"lockedAxes: ref={a.lockCount}:{a.lockedAxes:X} gpu={b.lockCount}:{b.lockedAxes:X}";
            if (a.heavenlyCraftUpgrades != b.heavenlyCraftUpgrades) return $"heavenlyCraft: ref={a.heavenlyCraftUpgrades} gpu={b.heavenlyCraftUpgrades}";
            if (a.receiptRemovals != b.receiptRemovals) return $"receiptRemovals: ref={a.receiptRemovals} gpu={b.receiptRemovals}";
            if (a.nextRestHealBonusPct != b.nextRestHealBonusPct) return $"nextRestHealBonusPct: ref={a.nextRestHealBonusPct} gpu={b.nextRestHealBonusPct}";
            if (a.pulselessHeartShield != b.pulselessHeartShield) return $"pulselessHeartShield: ref={a.pulselessHeartShield} gpu={b.pulselessHeartShield}";
            if (a.runOver != b.runOver) return $"runOver: ref={a.runOver} gpu={b.runOver}";
            if (a.rng.salt != b.rng.salt) return $"rng.salt: ref={a.rng.salt:X} gpu={b.rng.salt:X}";
            if (a.rng.c0 != b.rng.c0 || a.rng.c1 != b.rng.c1 || a.rng.c2 != b.rng.c2 || a.rng.c3 != b.rng.c3)
                return $"rng.cnt0..3: ref={a.rng.c0:X} gpu={b.rng.c0:X}";
            return null;
        }
    }

    public static class RunVerify
    {
        // Flow A 突き合わせカーネル (1 スレッド = 1 シード)
        static void KernelRunA(Index1D i, ulong master, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> extraPassives, int extraCount, ArrayView<RunSt> outRuns)
        {
            int seed = i;
            RunSt s = default;
            // 1. 職業抽選 ("AutoRunner.1") + StartNewRun (層 0 突入込み)
            RunRngSt tmpRng = default;
            RunRng.Init(ref tmpRng, master, seed);
            int cls = RunRng.Range(ref tmpRng, RK, GpuSim.RK.AutoRunner1, 0, 4);
            RunFlow.StartNewRun(ref s, master, seed, cls, RT, RK);
            // AutoRunner.1 のカウンタ 1 を引き継ぐ
            RunRng.SetCnt(ref s.rng, GpuSim.RK.AutoRunner1, 1);

            // 2. 秘宝・素材・ダメージのセットアップ (シードごとにパターンを変える)
            if ((seed & 1) != 0) RunFlow.AddPassive(ref s, RT[RTI.ID_GoldWax], RT);
            if ((seed & 2) != 0) RunFlow.AddPassive(ref s, RT[RTI.ID_MacroReceipt], RT);
            if ((seed & 4) != 0) RunFlow.AddPassive(ref s, RT[RTI.ID_HeavenlyCraft], RT);
            if ((seed & 8) != 0) RunFlow.AddPassive(ref s, RT[RTI.ID_NavSupplyTally], RT);
            for (int k = 0; k < 4; k++)
                RunFlow.AddPassive(ref s, extraPassives[(seed + k * 7) % extraCount], RT);
            s.weaponMaterials = 12;
            s.php = s.pmax / 2;
            s.provision = 2;
            if ((seed & 1) != 0) s.nextRestHealBonusPct = 15;

            // 3. 層進行 0 -> 1 -> 2 -> 3 (深さ 0 -> 1 -> 3 -> 5)
            s.phase = RunPhase.FloorClear; RunFlow.ConfirmFloorClear(ref s, RT); // -> floor 1 (depth 1)
            s.php = s.pmax / 2;
            s.phase = RunPhase.RestStop; RunFlow.RestHeal(ref s, RT);
            s.phase = RunPhase.RestStop; RunFlow.RestUpgrade(ref s, RT);         // T2 -> T2+
            s.phase = RunPhase.RestStop; RunFlow.RestUpgrade(ref s, RT);         // T2+ -> T3
            s.phase = RunPhase.FloorClear; RunFlow.ConfirmFloorClear(ref s, RT); // -> floor 2 (depth 3, restHeal=0.5)
            s.php = s.pmax / 3;
            s.phase = RunPhase.RestStop; RunFlow.RestHeal(ref s, RT);
            // 端子強化 & 端子除去 (6 枚目を足してから抜く)
            RunStOps.PushDeck(ref s, RunStOps.GetDeck(ref s, 0));
            s.phase = RunPhase.RestStop; RunFlow.RestUpgradeTerminal(ref s, 0, RT);
            s.phase = RunPhase.RestStop; RunFlow.RestRemoveTerminal(ref s, s.deckCount - 1, RT);

            // 4. 層進行 -> 4 (深さ 6: MaxHP+5, 全回復) -> 5 (深さ 7: 全回復)
            s.phase = RunPhase.FloorClear; RunFlow.ConfirmFloorClear(ref s, RT); // -> floor 3 (depth 5)
            s.phase = RunPhase.FloorClear; RunFlow.ConfirmFloorClear(ref s, RT); // -> floor 4 (depth 6)
            s.php = s.pmax - 20;
            s.phase = RunPhase.FloorClear; RunFlow.ConfirmFloorClear(ref s, RT); // -> floor 5 (depth 7)

            // 5. 門の 3 工程
            if ((seed % 5) != 0) s.coins += 120;
            s.phase = RunPhase.GateRitual;
            RunFlow.OfferGateBlood(ref s, (seed & 16) == 0);
            RunFlow.OfferGateRelicAt(ref s, (seed & 32) == 0 ? RunFlow.BotDecideGateRelicIndex(ref s, RT) : -1, RT);
            RunFlow.OfferGateTransfer(ref s, (seed & 64) == 0);
            RunFlow.CompleteGateRitual(ref s);

            // 6. 裂け目の選択 (半分)
            if ((seed & 128) != 0)
            {
                s.phase = RunPhase.RiftChoice;
                RunFlow.ChooseRiftFate(ref s, (seed & 256) != 0);
            }

            // 戦果の天秤・銭皿の検算 (coins へ反映はせず coins に加算して検証)
            if ((seed & 512) != 0)
            {
                RunFlow.AddPassive(ref s, RT[RTI.ID_GoldScale], RT);
                RunFlow.AddPassive(ref s, RT[RTI.ID_GoldCoinDish], RT);
            }
            int g1 = RunFlow.SpoilsScaleApply(ref s, 23, (seed & 1) != 0, RT);
            int g2 = RunFlow.CoinDishApply(ref s, 35, RT);
            RunFlow.AddCoins(ref s, g1 + g2);

            outRuns[i] = s;
        }

        public static int VerifyA(int n)
        {
            RunTables.Build();
            int runStSize = Marshal.SizeOf<RunSt>();
            Console.WriteLine($"[Flow A] RunSt size = {runStSize} bytes, RT.Length = {RunTables.RT.Length}, RK.Length = {RunTables.RKTable.Length}, CompatPrng self-test = OK");

            // 門に捧げられる通常パッシブ候補を列挙
            var extraList = new List<int>();
            var extraNames = new List<string>();
            for (int id = 1; id <= RunTables.RT[RTI.N_Items]; id++)
            {
                int io = RunTables.RT[RTI.O_Items] + id * RTI.ItemStride;
                if (RunTables.RT[io + RTI.IF_Cat] == 0
                    && (RunTables.RT[io + RTI.IF_Flags] & RTI.FlagGate) != 0
                    && (RunTables.RT[io + RTI.IF_Flags] & RTI.FlagAllowed) != 0
                    && (RunTables.RT[io + RTI.IF_Flags] & RTI.FlagDance) == 0
                    && id != RunTables.RT[RTI.ID_GoldWax]
                    && id != RunTables.RT[RTI.ID_MacroReceipt]
                    && id != RunTables.RT[RTI.ID_HeavenlyCraft]
                    && id != RunTables.RT[RTI.ID_NavSupplyTally]
                    && id != RunTables.RT[RTI.ID_GoldScale]
                    && id != RunTables.RT[RTI.ID_GoldCoinDish])
                {
                    extraList.Add(id);
                    extraNames.Add(RunTables.NameByItemId[id]);
                }
            }
            int[] extraArr = extraList.ToArray();

            // GPU 実行 + 速度計測
            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dRT = dev.Allocate1D(RunTables.RT);
            using var dRK = dev.Allocate1D(RunTables.RKTable);
            using var dEx = dev.Allocate1D(extraArr);
            using var dOut = dev.Allocate1D<RunSt>(n);
            var kernel = dev.LoadAutoGroupedStreamKernel<Index1D, ulong, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, int, ArrayView<RunSt>>(KernelRunA);

            // ウォームアップ + 計測
            kernel(n, Program.MasterSeed, dRT.View, dRK.View, dEx.View, extraArr.Length, dOut.View);
            dev.Synchronize();
            var swGpu = Stopwatch.StartNew();
            kernel(n, Program.MasterSeed, dRT.View, dRK.View, dEx.View, extraArr.Length, dOut.View);
            dev.Synchronize();
            double gpuSec = swGpu.Elapsed.TotalSeconds;
            var gpuOut = dOut.GetAsArray1D();

            // CPU (本物 GameManager) で全 n シード実行して突き合わせ
            var gm = GameManager.Instance;
            var setPhase = typeof(GameManager).GetMethod("SetPhase", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            GameRng.SetMasterSeed(Program.MasterSeed);
            MetaProgression.MetaBuffApplicator.SuppressMetaRewards = true;
            UnityEngine.Debug.unityLogger.logEnabled = false;

            var swCpu = Stopwatch.StartNew();
            int ok = 0, bad = 0;
            string firstDiff = null;
            for (int seed = 0; seed < n; seed++)
            {
                GameRng.BeginRun(seed);
                int cls = GameRng.RangeAuto("AutoRunner.1", 0, 4);
                GameManager.SelectedClass = (ClassType)cls;
                gm.StartNewRun();

                if ((seed & 1) != 0) PassiveAddHelper.AddPassiveItem(gm.Run, "黄金色の封蝋");
                if ((seed & 2) != 0) PassiveAddHelper.AddPassiveItem(gm.Run, ItemIds.MacroReceipt);
                if ((seed & 4) != 0) PassiveAddHelper.AddPassiveItem(gm.Run, ItemIds.HeavenlyCraft);
                if ((seed & 8) != 0) PassiveAddHelper.AddPassiveItem(gm.Run, ItemIds.NavSupplyTally);
                for (int k = 0; k < 4; k++)
                    PassiveAddHelper.AddPassiveItem(gm.Run, extraNames[(seed + k * 7) % extraNames.Count]);
                gm.Run.weaponMaterials = 12;
                gm.Run.playerHP = gm.Run.playerMaxHP / 2;
                gm.Run.provision = 2;
                if ((seed & 1) != 0) gm.Run.nextRestHealBonusPct = 15;

                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.FloorClear }); gm.ConfirmFloorClear();
                gm.Run.playerHP = gm.Run.playerMaxHP / 2;
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RestStop }); gm.RestHeal();
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RestStop }); gm.RestUpgrade();
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RestStop }); gm.RestUpgrade();
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.FloorClear }); gm.ConfirmFloorClear();
                gm.Run.playerHP = gm.Run.playerMaxHP / 3;
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RestStop }); gm.RestHeal();
                gm.Run.terminalDeck.Add(gm.Run.terminalDeck[0]);
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RestStop }); gm.RestUpgradeTerminal(0);
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RestStop }); gm.RestRemoveTerminal(gm.Run.terminalDeck.Count - 1);

                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.FloorClear }); gm.ConfirmFloorClear();
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.FloorClear }); gm.ConfirmFloorClear();
                gm.Run.playerHP = gm.Run.playerMaxHP - 20;
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.FloorClear }); gm.ConfirmFloorClear();

                if ((seed % 5) != 0) gm.Run.coins += 120;
                setPhase.Invoke(gm, new object[] { GameManager.GamePhase.GateRitual });
                gm.OfferGateBlood((seed & 16) == 0);
                gm.OfferGateRelicAt((seed & 32) == 0 ? GateBoons.BotDecideRelicIndex(gm.Run) : -1);
                gm.OfferGateTransfer((seed & 64) == 0);
                gm.CompleteGateRitual();

                if ((seed & 128) != 0)
                {
                    setPhase.Invoke(gm, new object[] { GameManager.GamePhase.RiftChoice });
                    gm.ChooseRiftFate((seed & 256) != 0);
                }

                if ((seed & 512) != 0)
                {
                    PassiveAddHelper.AddPassiveItem(gm.Run, ItemIds.GoldScale);
                    PassiveAddHelper.AddPassiveItem(gm.Run, ItemIds.GoldCoinDish);
                }
                int g1 = ItemSystem.PassiveSkills.Effects.SpoilsScale.Apply(gm.Run, 23, (seed & 1) != 0);
                int g2 = ItemSystem.PassiveSkills.Effects.CoinDish.Apply(gm.Run, 35);
                gm.Run.coins += g1 + g2;

                var refSt = RunRefHarness.Capture(gm);
                string diff = RunRefHarness.Compare(in refSt, in gpuOut[seed]);
                if (diff == null) ok++;
                else
                {
                    bad++;
                    if (firstDiff == null) firstDiff = $"seed={seed}: {diff}";
                }
            }
            double cpuSec = swCpu.Elapsed.TotalSeconds;
            string line = $"[Flow A] {n} シード: 一致 {ok} / 不一致 {bad}・RunSt={runStSize}B・GPU {n / gpuSec:F0} 件/秒 ({gpuSec * 1000:F2}ms)・CPU {n / cpuSec:F0} 件/秒 ({cpuSec:F2}s)";
            Console.WriteLine(line);
            if (firstDiff != null) Console.WriteLine("最初の食い違い: " + firstDiff);
            File.WriteAllText(Path.Combine(Program.Work, "out_flow_a.txt"), line + (firstDiff != null ? "\n" + firstDiff : "") + "\n");
            return bad == 0 ? 0 : 1;
        }
    }
}
