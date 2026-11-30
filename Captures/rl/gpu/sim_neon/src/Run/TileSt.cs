// 段取り 5 (流れ F・担当 tile): 戦闘・店・イベント以外の部屋 (宝箱・休憩・交換・罠・門・層の終わり・裂け目)・ランの始まり・層の入り・点に着いた時の起動の
// 局面をまたぐ状態 (RunSt.tile)・本物の定数の表 (TT・起動時にリフレクションで読む)・本物の側の写し (TileRef: 地図の動く中身と BOT の隠れた状態を RunSt へ)。
using System;
using System.Collections.Generic;
using System.Reflection;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    /// <summary>RunSt.tile: この担当が局面をまたいで持つ物。</summary>
    public struct TileSt
    {
        public int bossNear;        // AutoRunner._curBossNear (航行の BOT が DoNavigate で決める・休憩の判断が読む)
        public int combatAverse;    // AutoRunner._curCombatAverse (いつも false・見張り)
        public ulong actMask;       // 地図の点の MapNode.activated (使い切った点・逃げると戻る)
        public int ashSeen;         // AshBaseEvent.Seen (〈灰に埋もれた基地〉を見たか・イベントの表があれば seenEv も読む)
        public uint consSeen;       // seenPassiveItemIds のうち消耗品 (宝箱の消耗品が秘宝の並びに入った印・宝箱の重なりの除外が読む)
        public int enc;             // 戦闘へ渡す点 (点の添字・−1 = なし)
        public int stop;            // 見張りで止まった理由 (TileRoom.S*)
    }

    /// <summary>TT (この担当の本物の定数の表) の並び。</summary>
    public static class TTI
    {
        public const int RestMoreRatioBits = 0, RestMoreTurns = 1, StartCount = 2, StartOffers = 3 /* 4 個 */, StartBiasBits = 7, FarmChoices = 8,
            ChestGold = 9, TreasurePassBits = 10, ToilMode = 11, TerrKind = 12, TerrChoices = 13, ExchangeChoices = 14, InstTake = 15,
            Vision = 16, NightVision = 17, FamSee = 18, MirrorFamSee = 19, MetaVision = 20, BeaconRange = 21, GateBlood = 22, GateRelic = 23, GateTransfer = 24,
            SkipsAll = 25, TerrBlade = 26, GateProv = 27, FarmFloor = 28, LastFloor = 29, CursedMaxHp = 30, HealMulBits = 31, Prophecy = 32, Conviction = 33,
            ToilIdx = 34, SkipCash = 35, MaxFloor = 36, Tent = 37, TentActions = 38, AshDepth = 39, Resolve = 40, Truth = 41, AshFirstEv = 42, AshRevisitEv = 43, N = 48;
    }

    public static class TileTables
    {
        public static int[] TT;
        const BindingFlags P = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        const BindingFlags PS = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static int FB(float f) => BitConverter.SingleToInt32Bits(f);

        /// <summary>RunTables.Build・整備盤 (ApplyLoadout) の後に呼ぶ。 ar = 本番と同じ設定の AutoRunner (BOT の設定を読む)。 移していない設定は止める。</summary>
        public static void Build(AutoTest.AutoRunner ar)
        {
            var t = new int[TTI.N];
            var mb = typeof(MetaProgression.MetaBuffApplicator);
            t[TTI.RestMoreRatioBits] = FB(FreeMapParams.RestMoreRatio); t[TTI.RestMoreTurns] = FreeMapParams.RestMoreTurns;
            int sc = MetaProgression.MetaBuffApplicator.GetStartingPassiveCount();
            if (sc > 4) throw new Exception("TileTables: 開幕の秘宝が 4 本を超える");
            t[TTI.StartCount] = sc;
            for (int k = 0; k < 4; k++)
            {
                int o = MetaProgression.MetaBuffApplicator.GetStartingPassiveOffers(k);
                if (o > 4) throw new Exception("TileTables: 開幕の秘宝の提示が 4 を超える");
                t[TTI.StartOffers + k] = o;
            }
            t[TTI.StartBiasBits] = FB(MetaProgression.MetaBuffApplicator.GetStartingPassiveRarityBias());
            t[TTI.FarmChoices] = GameManager.FarmSupplyChoices + MetaProgression.MetaBuffApplicator.GetFarmOfferBonus();
            if (t[TTI.FarmChoices] > 4) throw new Exception("TileTables: 支給の秘宝の択が 4 を超える");
            t[TTI.ChestGold] = MetaProgression.MetaBuffApplicator.IsTreasureChestGoldUnlocked() ? 1 : 0;
            t[TTI.TreasurePassBits] = FB(CombatRewards.TreasurePassiveRate);
            t[TTI.ToilMode] = (int)GameHooks.ToilMode;
            t[TTI.TerrKind] = (int)GameHooks.TerritoryTreasure;
            t[TTI.TerrChoices] = GameManager.TerritoryRelicChoices;
            t[TTI.ExchangeChoices] = GameManager.ExchangeChoices;
            t[TTI.InstTake] = Instability.PointsOf(InstabilitySource.Treasure, 1);
            t[TTI.Vision] = FreeMapParams.Vision; t[TTI.NightVision] = NavItems.NightVision;
            t[TTI.FamSee] = FreeMapParams.FamiliarSee; t[TTI.MirrorFamSee] = NavItems.MirrorFamiliarSee;
            t[TTI.MetaVision] = MetaProgression.MetaBuffApplicator.GetVisionBonus();
            t[TTI.BeaconRange] = FreeMapPerks.BeaconRangeDefault;
            t[TTI.GateBlood] = ar.gateBotPaysBlood ? 1 : 0; t[TTI.GateRelic] = ar.gateBotPaysRelics ? 1 : 0; t[TTI.GateTransfer] = ar.gateBotPaysTransfer ? 1 : 0;
            t[TTI.SkipsAll] = (bool)typeof(AutoTest.AutoRunner).GetField("gateBotSkipsAll", P).GetValue(ar) ? 1 : 0;
            t[TTI.GateProv] = GameManager.GateProvisionDemand;
            t[TTI.FarmFloor] = FloorPlan.FarmFloor; t[TTI.LastFloor] = FloorPlan.LastFloor;
            t[TTI.CursedMaxHp] = CombatSystem.DiePassives.CursedMaxHp;
            t[TTI.HealMulBits] = FB(MetaProgression.MetaDebuffApplicator.GetHealMultiplier());
            t[TTI.ToilIdx] = RunTables.DebuffIdByName.TryGetValue(EventSystem.TimedEffects.BattleBoonRule.ToilName, out int ti) ? ti : -1;
            t[TTI.SkipCash] = MetaProgression.MetaBuffApplicator.GetSkipCashPct();
            t[TTI.MaxFloor] = new RunState().maxFloor;
            t[TTI.Tent] = RunTables.ItemIdByName[ItemIds.MacroTent]; t[TTI.TentActions] = GameManager.TentActions;
            t[TTI.AshDepth] = AshBase.Depth;
            t[TTI.Resolve] = RunTables.ItemIdByName[ConvictionSystem.IdResolve]; t[TTI.Truth] = RunTables.ItemIdByName[ConvictionSystem.IdTruth];
            int EvIdx(string name) { var d = EventSystem.EventDatabase.GetByName(name); return d != null && EventTables.EvIdxById.TryGetValue(d.id, out int ei) ? ei : -1; }   // イベントの表が無ければ −1 (s.tile.ashSeen だけを読む)
            t[TTI.AshFirstEv] = EvIdx(AshBaseEvent.FirstName); t[TTI.AshRevisitEv] = EvIdx(AshBaseEvent.RevisitName);
            TT = t;

            // ── 写した前提の見張り ──
            if (GameHooks.StormClock != StormClock.Instability) throw new Exception("TileTables: 嵐の時計が不安定化でない");
            if (GameHooks.TerritoryTreasure != TerritoryTreasureKind.AxisRelic) throw new Exception("TileTables: 縄張りの宝が軸の秘宝でない (移していない)");
            var ranked = ItemSystem.PassiveSkills.AxisRules.Ranked;
            if (ranked.Length != 8) throw new Exception("TileTables: 軸が 8 でない");
            for (int a = 0; a < 8; a++) if (RunTables.AxisIdOf(ranked[a]) != a + 1) throw new Exception("TileTables: AxisRules.Ranked の並びが軸の番号と違う");
            foreach (int sk in new[] { 15, 22, 35, 50 })
            {
                int want = sk; if (t[TTI.SkipCash] > 0) want = FX.Ceil(sk * (1f + t[TTI.SkipCash] / 100f));
                if (MetaProgression.MetaDebuffApplicator.ApplySkipGold(sk) != want) throw new Exception("TileTables: 見送りの額に挑戦カードが掛かっている");
            }
            if (t[TTI.StartBiasBits] != 0) throw new Exception("TileTables: 開幕の秘宝のレア度の寄せは移していない");
            if (FreeMapParams.StartLures != 2) throw new Exception("TileTables: 開始の囮罠が 2 個でない (RunFlow の写し)");
            if (t[TTI.HealMulBits] != FB(1f)) throw new Exception("TileTables: 回復の倍率 (挑戦デバフ) は移していない");
            if (MetaProgression.MetaDebuffApplicator.GetFloorTollRatio() > 0f) throw new Exception("TileTables: 通行料は移していない");
            if (GameManager.SuppressEvents || (bool)(typeof(GameManager).GetField("SuppressConvictionChain", PS)?.GetValue(null) ?? false)) throw new Exception("TileTables: SuppressEvents は移していない");
            if (GameManager.NavOnly) throw new Exception("TileTables: NavOnly");
            if (ItemSystem.Shop.ShopManager.RobberyBlocksShops) throw new Exception("TileTables: 強盗の出禁は移していない");
            if (GameHooks.VescaClockHeldAtStart) throw new Exception("TileTables: 博士の時計は移していない");
            if (EventSystem.TimedEffects.BattleBoonRule.ToilClearsOnLeavingLayer(GameHooks.ToilMode)) throw new Exception("TileTables: 〈徒労〉の層を出たら消える形は移していない");
            for (int d = 0; d <= 8; d++)
                if (EventSystem.TimedEffects.BattleBoonRule.ToilClearsOnEnteringDepth(GameHooks.ToilMode, d) != (d >= 7)) throw new Exception("TileTables: 〈徒労〉が深さ 7 以上で消える形でない");
            if (GameHooks.ToilMode == EventSystem.TimedEffects.ToilMode.LayerLong) throw new Exception("TileTables: 〈徒労〉の空の宝箱は移していない");
            if (!string.IsNullOrEmpty(ar.forceStartDie) || !string.IsNullOrEmpty(ar.forceStartWeapon)) throw new Exception("TileTables: 最初の賽・武器の指定は移していない");
            if (ar.useBuildPersonas) throw new Exception("TileTables: ペルソナは移していない");
            if ((bool)typeof(AutoTest.AutoRunner).GetField("terminalsLeaveDeck", P).GetValue(ar)) throw new Exception("TileTables: terminalsLeaveDeck は移していない");
            var reg = typeof(EventSystem.TimedEffects.TimedEffectRegistry);
            reg.GetMethod("EnsureInitialized", PS)?.Invoke(null, null);
            foreach (var n in RunTables.BuffIdByName.Keys) CheckMove(n);
            foreach (var n in RunTables.DebuffIdByName.Keys) CheckMove(n);
            foreach (var n in RunTables.ItemIdByName.Keys)
            {
                var e = ItemSystem.PassiveItems.PassiveItemRegistry.Get(n);
                if (e == null) continue;
                if (e.Trigger == EventSystem.TimedEffects.TimedEffectTrigger.OnMapMove) throw new Exception("TileTables: 移動で働く秘宝は移していない: " + n);
                if (e.Trigger == EventSystem.TimedEffects.TimedEffectTrigger.OnFloorEnter && n != "黄金色の封蝋") throw new Exception("TileTables: 層の入りで働く秘宝が〈黄金色の封蝋〉以外にある: " + n);
            }
        }

        static void CheckMove(string id)
        {
            var e = EventSystem.TimedEffects.TimedEffectRegistry.Get(id);
            if (e != null && (e.Trigger == EventSystem.TimedEffects.TimedEffectTrigger.OnMapMove || e.Trigger == EventSystem.TimedEffects.TimedEffectTrigger.OnFloorEnter))
                throw new Exception("TileTables: 移動・層の入りで働く時限効果は移していない: " + id);
        }
    }

    /// <summary>本物の側: RunRefHarness.Capture から呼ぶ。 地図の動く中身 (FreeMapSim.CaptureState) を s.map へ、 BOT の隠れた状態を s.tile へ。
    /// s.map.layoutIdx は −1 (突き合わせの道具が CPU で作った地図の番号を入れる)。</summary>
    public static class TileRef
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo _bossNear, _averse;

        public static void Fill(ref RunSt s, GameManager gm)
        {
            var ar = ShopRef.Runner;
            if (ar != null)
            {
                _bossNear ??= typeof(AutoTest.AutoRunner).GetField("_curBossNear", P);
                _averse ??= typeof(AutoTest.AutoRunner).GetField("_curCombatAverse", P);
                s.tile.bossNear = (bool)_bossNear.GetValue(ar) ? 1 : 0;
                s.tile.combatAverse = (bool)_averse.GetValue(ar) ? 1 : 0;
            }
            s.tile.enc = -1;
            s.tile.ashSeen = AshBaseEvent.Seen(gm.Run) ? 1 : 0;
            if (gm.Run.seenPassiveItemIds != null)
                foreach (var id in gm.Run.seenPassiveItemIds)
                    if (RunTables.ConsIdByName.TryGetValue(id, out int cid)) s.tile.consSeen |= 1U << cid;
            var mm = MapManager.Instance; var sim = mm?.Sim; var map = mm?.CurrentMap;
            s.map.layoutIdx = -1;
            if (sim == null || map == null || !mm.IsFreeMap) { s.map.floor = -1; return; }
            s.map = MapOf(sim, map);
            ulong act = 0;
            for (int v = 0; v < sim.Layout.Count && v < 64; v++) if (map.GetNodeByIndex(v).activated) act |= 1UL << v;
            s.tile.actMask = act;
        }

        public static MapSt MapOf(FreeMapSim sim, FloorMap map)
        {
            var c = sim.CaptureState();
            MapSt m = default;
            m.layoutIdx = -1; m.floor = sim.Floor; m.nodeCount = c.count;
            for (int v = 0; v < c.count && v < 64; v++)
            {
                ulong b = 1UL << v;
                if (c.known[v]) m.knownMask |= b;
                if (c.done[v]) m.doneMask |= b;
                if (c.scouted[v]) m.scoutedMask |= b;
                if (c.sunk[v]) throw new Exception("[F-tile] 沈んだ点がある (MapSt に無い)");
                if (map.GetNodeByIndex(v).revealed) m.rev0 |= b;
            }
            foreach (int r in c.relays) if (r < 64) m.relaysMask |= 1UL << r;
            m.me = c.me; m.prevNode = c.prevNode; m.lastArrived = c.lastArrived; m.turn = c.turn; m.dead = c.dead ? 1 : 0;
            m.hasFoe = c.hasFoe ? 1 : 0; m.foeAlive = c.foeAlive ? 1 : 0; m.foeNode = c.foeNode; m.foeMode = c.foeMode; m.lastSeen = c.lastSeen;
            m.lose = c.lose; m.chaseTurns = c.chaseTurns; m.chaseRest = c.chaseRest; m.patrol = c.patrol; m.sinceSummon = c.sinceSummon;
            m.foeFreezeTurns = c.foeFreezeTurns; m.alertLure = c.alertLure;
            m.famCount = c.famPos.Length;
            if (m.famCount > MapSt.MaxFam) throw new Exception("[F-tile] 使い魔が 8 を超える");
            for (int k = 0; k < m.famCount; k++)
            {
                m.famPos = FreeMapGpu.SetByte8(m.famPos, k, c.famPos[k]);
                m.famTgt = FreeMapGpu.SetByte8(m.famTgt, k, c.famTarget[k] == -1 ? 255 : c.famTarget[k] == -2 ? 254 : c.famTarget[k]);
                if (c.famHound[k]) m.famHoundMask |= 1 << k;
            }
            m.lureCount = c.lureNode.Length;
            if (m.lureCount > MapSt.MaxLure) throw new Exception("[F-tile] 囮罠が 8 を超える");
            for (int k = 0; k < m.lureCount; k++) { m.lureNode = FreeMapGpu.SetByte8(m.lureNode, k, c.lureNode[k]); m.lureTurn = FreeMapGpu.SetByte8(m.lureTurn, k, c.lureTurns[k]); }
            m.contact = c.contact; m.pendingArrival = c.pendingArrival; m.treasureTaken = c.treasureTaken ? 1 : 0; m.freeMovesLeft = c.freeMovesLeft;
            m.instability = c.instability; m.stormShift = c.stormShift;
            m.smokeLeft = c.smokeLeft; m.beaconLeft = c.beaconLeft; m.beacon = c.beacon; m.smokeGranted = c.smokeGranted ? 1 : 0; m.beaconGranted = c.beaconGranted ? 1 : 0;
            m.goalwardSteps = c.goalwardSteps;
            var pk = sim.Perks;
            m.perksMask = FreeMapGpu.PackPerks(pk.vision, pk.familiarSee, pk.beaconRange, pk.goalwardHalf, pk.ignoreSand, pk.hailHpCut > 0, pk.smokeCharges > 0, pk.beaconCharges > 0, pk.sketchRadius > 0);
            return m;
        }
    }
}
