using System;
using System.Collections.Generic;

namespace CombatSystem
{
    /// <summary>援護の軸 (呼称「号令」) の全 26 秘宝のビットフラグ (bit 0..25)。
    /// 戦闘開始時に所持品から <see cref="SupportCore.ItemsOf"/> で組み立て、 本体・画面予告・BOT・GPU シミュレータが同じ式を共有する。</summary>
    [Flags]
    public enum SupportItems : uint
    {
        None             = 0u,
        // BRONZE (8)
        Beacon           = 1u << 0,   // 1. 先陣の狼煙
        HipQuiver        = 1u << 1,   // 2. 腰だめの矢筒
        WatchBow         = 1u << 2,   // 3. 見張りの短弓
        SignalTag        = 1u << 3,   // 4. 合図の木札
        Bandolier        = 1u << 4,   // 5. 追撃の弾帯
        HammerBuckle     = 1u << 5,   // 6. 撃鉄の尾錠
        PowderPouch      = 1u << 6,   // 7. 火薬の革袋
        RivetPauldron    = 1u << 7,   // 8. 鉄鋲の肩盾
        // SILVER (6)
        Pedometer        = 1u << 8,   // 9. 斥候の歩測器
        Bugle            = 1u << 9,   // 10. 進軍の角笛
        Monocle          = 1u << 10,  // 11. 観測手の単眼鏡
        ArrowSlit        = 1u << 11,  // 12. 防壁の矢狭間
        SpareSheaf       = 1u << 12,  // 13. 予備の矢束
        SmokeBomb        = 1u << 13,  // 14. 制圧の煙幕弾
        // GOLD (6)
        Metronome        = 1u << 14,  // 15. 斉射のメトロノーム
        TwinMirror       = 1u << 15,  // 16. 双射の合わせ鏡
        Fletching        = 1u << 16,  // 17. 風切りの矢羽根
        IronBall         = 1u << 17,  // 18. 轟きの鉄球
        AimGear          = 1u << 18,  // 19. 照準の歯車
        FlashPan         = 1u << 19,  // 20. 導火の火皿
        // LEGENDARY (6)
        Chalice          = 1u << 20,  // 21. 連射の銀杯
        BottomlessQuiver = 1u << 21,  // 22. 無尽の矢筒
        SiegeCannon      = 1u << 22,  // 23. 攻城の巨砲
        TwinMortar       = 1u << 23,  // 24. 二連の臼砲
        TuningFork       = 1u << 24,  // 25. 残響の音叉
        WarFan           = 1u << 25,  // 26. 総攻撃の軍配
    }

    /// <summary>【援護】発射の種別。 VFX 分岐・重砲換算・二次派生の連鎖抑止に用いる。</summary>
    public enum SupportShotKind
    {
        /// <summary>軽矢・援護弾・速射矢・追従矢・余剰矢・号令の一矢。</summary>
        Arrow = 0,
        /// <summary>重砲撃 (〈轟きの鉄球〉)。</summary>
        HeavyCannon = 1,
        /// <summary>追加派生弾 (〈導火の火皿〉焼夷散弾・〈二連の臼砲〉追撃徹甲弾・〈残響の音叉〉支援砲火)。</summary>
        Aftershock = 2,
    }

    /// <summary>演出・診断連携用の【援護】1 発ごとの発射記録。</summary>
    public struct SupportShotRecord
    {
        public SupportShotKind kind;
        public int turn;
        public int basePower;
        /// <summary>敵防御適用前の威力。</summary>
        public int damage;
        /// <summary>敵防御 (および実戦では最終口・シールド軽減) 適用後のダメージ。</summary>
        public int landed;
        /// <summary>実際に敵 HP を削った量。</summary>
        public int hpDealt;
        /// <summary>この発射で消費した【装填】(重砲撃など・通常は 0)。</summary>
        public int ammoConsumed;
        /// <summary>発射直後の残り【装填】。</summary>
        public int ammoAfter;
        /// <summary>双射の追従矢または二次派生弾か。</summary>
        public bool isSecondary;
        /// <summary>〈風切りの矢羽根〉による敵シールド・被ダメ軽減貫通が有効だったか。</summary>
        public bool piercedShield;
        /// <summary>〈無尽の矢筒〉(【弾幕完成】2 以上) の自動連続斉射ループ中の発射か。</summary>
        public bool isInfiniteLoop;
    }

    /// <summary>
    /// 援護の軸 (呼称「号令」) の戦闘コア計算式・状態遷移の正本。
    /// <para><see cref="HeatCore"/> と同じ設計思想で <b>UnityEngine に一切依存せず</b>、
    /// コア構造体 <see cref="State"/> / <see cref="Shot"/> / <see cref="StepEffects"/> および遷移関数は
    /// ヒープ確保ゼロ・非再帰 (フラットな反復ループ) で実装している。
    /// これにより本体・画面予告・AutoRunner・sim_turbo (ILGPU カーネル) が同一の定数と関数をそのまま共有できる。</para>
    /// </summary>
    public static class SupportCore
    {
        // ── 基本定数・ハードヒューズ ──
        public const int DefaultCap = 12;
        public const int GiantCap = 24;
        public const int HardShotFusePerTurn = 150;
        public const int OverflowArrowBase = 8, OverflowArrowPenPct = 50;
        public const int SparkOpeningAmmo = 3, SparkFlatBonus = 1;

        // ── BRONZE (1..8) ──
        public const int BeaconBase = 18, BeaconPenPct = 100, BeaconAmmo = 3;
        public const int HipQuiverBase = 7, HipQuiverPenPct = 50, HipQuiverExtraAmmoAt = 6, HipQuiverShotsLow = 1, HipQuiverShotsHigh = 2;
        public const int WatchBowBlock = 3, WatchBowBase = 9, WatchBowPenPct = 50;
        public const int SignalTagShots = 2, SignalTagBase = 8, SignalTagPenPct = 50, SignalTagAmmo = 1;
        public const int BandolierAttackCardsNeed = 2, BandolierBase = 10, BandolierPenPct = 50, BandolierAmmo = 2;
        public const int HammerBuckleCardsNeed = 3, HammerBuckleShots = 2, HammerBuckleBase = 7, HammerBucklePenPct = 50;
        public const int PouchFirstBonus = 1, PouchBase = 11, PouchPenPct = 50, PouchAmmo = 2;
        public const int PauldronStartBlock = 6, PauldronStartAmmo = 2, PauldronBase = 9, PauldronPenPct = 50;

        // ── SILVER (9..14) ──
        public const int PedometerMaxSteps = 6, PedometerBase = 8, PedometerPenPct = 50;
        public const int BugleStartAmmo = 4, BugleEvery = 3, BugleFlatAdd = 2, BugleFlatMax = 24, BugleHeavyMul = 3;
        public const int MonoclePenAddPct = 50, MonocleEvery = 4, MonoclePctAdd = 8, MonoclePctMax = 80;
        public const int ArrowSlitBlock = 2, ArrowSlitHeavyMul = 2, ArrowSlitMaxTurn = 14;
        public const int SpareSheafBase = 10, SpareSheafPenPct = 50, SpareSheafDamageNeed = 25, SpareSheafBossGauge = 2, SpareSheafDraw = 1;
        public const int SmokeLandingsNeed = 3, SmokeCutPct = 15, SmokeHeavyCutPct = 25;

        // ── GOLD (15..20) ──
        public const int MetronomeAmmoCost = 1, MetronomeShots = 2, MetronomeBase = 9, MetronomePenPct = 50, MetronomeMaxTurn = 5;
        public const int TwinMirrorBase = 6, TwinMirrorPenPct = 50;
        public const int FletchingLandingsNeed = 6, FletchingFlatAdd = 4, FletchingDraw = 1;
        public const int IronBallMinAmmo = 4, IronBallBase = 40, IronBallPerAmmo = 20, IronBallPenPct = 100, IronBallBlock = 8;
        public const int AimGearAmmo = 3, AimGearPctAdd = 70, AimGearPctMax = 140;
        public const int FlashPanDamageNeed = 35, FlashPanShots = 3, FlashPanBase = 12, FlashPanPenPct = 100, FlashPanBossGauge = 2, FlashPanMaxTurn = 2;

        // ── LEGENDARY (21..26) ──
        public const int ChalicePctPerLanding = 4, ChalicePctMax = 240, ChaliceEvery = 5, ChaliceBarrageEvery = 3, ChaliceAmmoGain = 1;
        public const int BottomlessLandingsNeed = 16, BottomlessBarrageNeed = 2;
        public const int SiegeHeavyAmmoNeed = 10, SiegeHeavyMulPct = 175, SiegeHeavyBossGauge = 4;
        public const int TwinMortarDamageNeed = 60, TwinMortarPct = 70, TwinMortarPenPct = 100;
        public const int TuningForkDamageNeed = 30, TuningForkPct = 25, TuningForkMaxDmg = 450, TuningForkPenPct = 100;
        public const int WarFanEvery = 10, WarFanPctAdd = 12, WarFanPctMax = 72;

        // ── 専用カード 2 枚 (装填台 / 号令の一矢) ──
        public const int ReloadStandMax = 4, ReloadStandUpBonus = 1, ReloadStandMaxUp = 6;
        public const int CommandArrowMaxSpend = 3, CommandArrowMaxSpendUp = 4, CommandArrowShotsPerAmmo = 2;
        public const int CommandArrowBase = 9, CommandArrowBaseUp = 11, CommandArrowPenPct = 50;

        /// <summary>援護の戦闘盤面 (純値型・ILGPU ブリッタブル互換)。</summary>
        public struct State
        {
            public SupportItems items;
            public int turn;
            public int ammo;
            public int enemyDefense;
            /// <summary>整備盤 SparkRole 有効時の基礎威力加算 (+1)。</summary>
            public int sparkFlat;
            /// <summary>5 層〈門〉KindRole 起動時の【援護】ダメージ +% (15/25/40/65)。</summary>
            public int gatePct;
            /// <summary>挑戦カード〈補給線〉v2: 援護を発射したターンのブロック (+3/+5・1 ターン 1 回)。</summary>
            public int supplyFireBlock;

            // ── 戦闘持続カウンタ ──
            public int battleShotsFired;
            public int landedBattle;
            /// <summary>重砲撃を 消費【装填】×2 発換算した累計着弾数 (〈進軍の角笛〉〈総攻撃の軍配〉が参照)。</summary>
            public int weightedLandedBattle;
            /// <summary>〈連射の銀杯〉還流カウンタ (5 発 / 弾幕完成中は 3 発ごと)。</summary>
            public int chaliceProgress;
            /// <summary>〈照準の歯車〉次発重砲撃の最終与ダメージ +% (最大 +140)。</summary>
            public int aimPct;
            /// <summary>〈無尽の矢筒〉【弾幕完成】スタック数 (2 以上で無限斉射解禁)。</summary>
            public int barrageComplete;
            /// <summary>前ターンに【援護】で与えた合計ダメージ (〈残響の音叉〉がターン開始時に参照)。</summary>
            public int prevTurnDamage;

            // ── ターン内カウンタ (BeginTurn で 0 / false にリセット) ──
            public int turnShotsFired;
            public int landedTurn;
            public int heavyLandedTurn;
            public int turnDamage;
            public int arrowSlitBlockTurn;
            public int metronomeUsedTurn;
            public int flashPanUsedTurn;
            public bool pouchFirstUsedTurn;
            public bool pouchActionUsedTurn;
            public bool signalTagUsedTurn;
            public bool bandolierUsedTurn;
            public bool hammerBuckleUsedTurn;
            public bool hipQuiverUsedTurn;
            public bool ironBallUsedTurn;
            public bool heavyFiredTurn;
            public bool spareSheafUsedTurn;
            public bool smokeUsedTurn;
            public bool fletchingActiveTurn;
            public bool supplyBlockUsedTurn;
            public bool watchBowArmedTurn;

            // ── 非再帰発射キュー (一時作業値・ヒープ確保ゼロ) ──
            public int pendingTwin;
            public int pendingFlashPan;
            public int pendingMortarCount;
            public int pendingMortar0;
            public int pendingMortar1;
            public int pendingPrimaryCount;
            public int pendingPrimaryBase;
            public int pendingPrimaryPen;
            public SupportShotKind pendingPrimaryKind;
            public int pendingPrimaryAmmo;
            public bool pendingPrimaryLoop;
            public int pendingOverflow;
            public bool metronomeBarrageActive;
        }

        /// <summary>1 発の【援護】射撃の計算結果。</summary>
        public struct Shot
        {
            public SupportShotKind kind;
            public int basePower;
            public int penPct;
            public int damage;
            public int landed;
            public int ammoConsumed;
            public int ammoAfter;
            public bool isSecondary;
            public bool piercedShield;
            public bool isInfiniteLoop;
            public bool isFixedDamage;
        }

        /// <summary>1 ステップまたは一連の発射で発生した副次効果 (ブロック・混乱・ドロー・煙幕・軍配差分)。</summary>
        public struct StepEffects
        {
            public int shotsFired;
            public int shotsLanded;
            public int totalDamagePreDef;
            public int totalLanded;
            public int blockAdd;
            public int bossGaugeAdd;
            public int extraDrawNext;
            public int marshalPctDelta;
            public bool smokeTriggered;

            public void Merge(in StepEffects other)
            {
                shotsFired += other.shotsFired;
                shotsLanded += other.shotsLanded;
                totalDamagePreDef += other.totalDamagePreDef;
                totalLanded += other.totalLanded;
                blockAdd += other.blockAdd;
                bossGaugeAdd += other.bossGaugeAdd;
                extraDrawNext += other.extraDrawNext;
                marshalPctDelta += other.marshalPctDelta;
                smokeTriggered |= other.smokeTriggered;
            }
        }

        public static bool Has(SupportItems f, SupportItems b) => (f & b) != 0u;

        /// <summary>所持品から援護の 26 秘宝フラグを組み立てる。</summary>
        public static SupportItems ItemsOf(GameLoop.RunState run)
        {
            var f = SupportItems.None;
            void Own(string id, SupportItems b) { if (ItemSystem.PassiveSkills.AxisRules.Owns(run, id)) f |= b; }
            Own(GameLoop.ItemIds.SupportBeacon, SupportItems.Beacon);
            Own(GameLoop.ItemIds.SupportHipQuiver, SupportItems.HipQuiver);
            Own(GameLoop.ItemIds.SupportWatchBow, SupportItems.WatchBow);
            Own(GameLoop.ItemIds.SupportSignalTag, SupportItems.SignalTag);
            Own(GameLoop.ItemIds.SupportBandolier, SupportItems.Bandolier);
            Own(GameLoop.ItemIds.SupportHammerBuckle, SupportItems.HammerBuckle);
            Own(GameLoop.ItemIds.SupportPowderPouch, SupportItems.PowderPouch);
            Own(GameLoop.ItemIds.SupportRivetPauldron, SupportItems.RivetPauldron);
            Own(GameLoop.ItemIds.SupportPedometer, SupportItems.Pedometer);
            Own(GameLoop.ItemIds.SupportBugle, SupportItems.Bugle);
            Own(GameLoop.ItemIds.SupportMonocle, SupportItems.Monocle);
            Own(GameLoop.ItemIds.SupportArrowSlit, SupportItems.ArrowSlit);
            Own(GameLoop.ItemIds.SupportSpareSheaf, SupportItems.SpareSheaf);
            Own(GameLoop.ItemIds.SupportSmokeBomb, SupportItems.SmokeBomb);
            Own(GameLoop.ItemIds.SupportMetronome, SupportItems.Metronome);
            Own(GameLoop.ItemIds.SupportTwinMirror, SupportItems.TwinMirror);
            Own(GameLoop.ItemIds.SupportFletching, SupportItems.Fletching);
            Own(GameLoop.ItemIds.SupportIronBall, SupportItems.IronBall);
            Own(GameLoop.ItemIds.SupportAimGear, SupportItems.AimGear);
            Own(GameLoop.ItemIds.SupportFlashPan, SupportItems.FlashPan);
            Own(GameLoop.ItemIds.SupportChalice, SupportItems.Chalice);
            Own(GameLoop.ItemIds.SupportBottomlessQuiver, SupportItems.BottomlessQuiver);
            Own(GameLoop.ItemIds.SupportSiegeCannon, SupportItems.SiegeCannon);
            Own(GameLoop.ItemIds.SupportTwinMortar, SupportItems.TwinMortar);
            Own(GameLoop.ItemIds.SupportTuningFork, SupportItems.TuningFork);
            Own(GameLoop.ItemIds.SupportWarFan, SupportItems.WarFan);
            return f;
        }

        // ============================================================
        //  純スカラ式 (上限・1.5 倍切り上げ・成長値・防御適用・1 発威力)
        // ============================================================

        /// <summary>【装填】の上限 (既定 12・〈攻城の巨砲〉所持時 24)。</summary>
        public static int AmmoCap(SupportItems items) => Has(items, SupportItems.SiegeCannon) ? GiantCap : DefaultCap;

        /// <summary>〈攻城の巨砲〉の【装填】獲得 1.5 倍 (切り上げ): <c>(n * 3 + 1) / 2</c>。</summary>
        public static int ScaleAmmoGain(int n) => n <= 0 ? 0 : (n * 3 + 1) / 2;

        /// <summary>〈無尽の矢筒〉の【弾幕完成】が 2 以上で有効か。</summary>
        public static bool BarrageActive(in State s)
            => Has(s.items, SupportItems.BottomlessQuiver) && s.barrageComplete >= BottomlessBarrageNeed;

        /// <summary>〈進軍の角笛〉の基礎威力ボーナス (+2 / 3 着弾換算、上限 +24)。</summary>
        public static int BugleFlat(in State s)
            => Has(s.items, SupportItems.Bugle) ? Math.Min(BugleFlatMax, (s.weightedLandedBattle / BugleEvery) * BugleFlatAdd) : 0;

        /// <summary>〈観測手の単眼鏡〉の戦闘中【援護】与ダメージ +% (+8% / 4 着弾、上限 +80%)。</summary>
        public static int CombatPct(in State s)
            => Has(s.items, SupportItems.Monocle) ? Math.Min(MonoclePctMax, (s.landedBattle / MonocleEvery) * MonoclePctAdd) : 0;

        /// <summary>〈連射の銀杯〉のこのターンの【援護】与ダメージ +% (+4% / 1 着弾、上限 +240%)。</summary>
        public static int TurnPct(in State s)
            => Has(s.items, SupportItems.Chalice) ? Math.Min(ChalicePctMax, s.landedTurn * ChalicePctPerLanding) : 0;

        /// <summary>〈総攻撃の軍配〉の最終与ダメージ +% (+12% / 10 着弾換算、上限 +72%)。 通常攻撃と【援護】の両方に乗る。</summary>
        public static int MarshalPct(in State s)
            => Has(s.items, SupportItems.WarFan) ? Math.Min(WarFanPctMax, (s.weightedLandedBattle / WarFanEvery) * WarFanPctAdd) : 0;

        /// <summary>〈制圧の煙幕弾〉の敵直接攻撃カット率 (%・通常 15 / 大技ターン 25)。</summary>
        public static int SmokeCutPctFor(bool heavyTurn) => heavyTurn ? SmokeHeavyCutPct : SmokeCutPct;

        /// <summary>〈風切りの矢羽根〉6 着弾到達済みで敵シールドと被ダメ軽減パッシブを貫通するか。</summary>
        public static bool PiercesShieldAndMitigation(in State s)
            => Has(s.items, SupportItems.Fletching) && s.fletchingActiveTurn;

        /// <summary>実効敵防御無視率 (%)。 〈観測手の単眼鏡〉所持で +50% (最大 100%)。</summary>
        public static int EffectivePenPct(SupportItems items, int penPct)
            => Math.Min(100, Math.Max(0, penPct) + (Has(items, SupportItems.Monocle) ? MonoclePenAddPct : 0));

        /// <summary>【援護】1 発の敵防御適用前ダメージ (固定値派生弾を除く通常式)。</summary>
        public static int CalcShotDamage(in State s, int basePower, SupportShotKind kind, int ammoConsumed, int aimPctForHeavy)
        {
            if (basePower <= 0) return 0;
            int bugle = BugleFlat(in s);
            int flat = (kind == SupportShotKind.HeavyCannon ? bugle * BugleHeavyMul : bugle)
                     + s.sparkFlat
                     + (PiercesShieldAndMitigation(in s) ? FletchingFlatAdd : 0);
            long d = basePower + flat;
            if (d <= 0) return 0;

            int dmgPct = CombatPct(in s) + TurnPct(in s);
            if (dmgPct > 0) d = d * (100 + dmgPct) / 100;
            if (s.gatePct > 0) d = d * (100 + s.gatePct) / 100;

            int marshal = MarshalPct(in s);
            if (marshal > 0) d = d * (100 + marshal) / 100;

            if (kind == SupportShotKind.HeavyCannon)
            {
                if (aimPctForHeavy > 0) d = d * (100 + aimPctForHeavy) / 100;
                if (Has(s.items, SupportItems.SiegeCannon) && ammoConsumed >= SiegeHeavyAmmoNeed)
                    d = d * SiegeHeavyMulPct / 100;
            }
            return (int)Math.Min(int.MaxValue, d);
        }

        /// <summary>【援護】のダメージを敵の防御に通す。</summary>
        public static int VsDefense(int rawDamage, int enemyDefense, SupportItems items, int penPct)
        {
            if (rawDamage <= 0) return 0;
            int effPen = EffectivePenPct(items, penPct);
            if (effPen >= 100 || enemyDefense <= 0) return rawDamage;
            int effDef = enemyDefense - enemyDefense * effPen / 100;
            return DefenseFormula.Apply(rawDamage, effDef);
        }

        // ============================================================
        //  ターン開始・終了と【装填】操作
        // ============================================================

        /// <summary>新しいターンの開始時にターン内カウンタをリセットし、前ターンの援護与ダメを確定させる。</summary>
        public static void BeginTurn(ref State s, int newTurn)
        {
            if (s.turn > 0) s.prevTurnDamage = s.turnDamage;
            s.turn = newTurn;
            s.turnShotsFired = 0;
            s.landedTurn = 0;
            s.heavyLandedTurn = 0;
            s.turnDamage = 0;
            s.arrowSlitBlockTurn = 0;
            s.metronomeUsedTurn = 0;
            s.flashPanUsedTurn = 0;
            s.pouchFirstUsedTurn = false;
            s.pouchActionUsedTurn = false;
            s.signalTagUsedTurn = false;
            s.bandolierUsedTurn = false;
            s.hammerBuckleUsedTurn = false;
            s.hipQuiverUsedTurn = false;
            s.ironBallUsedTurn = false;
            s.heavyFiredTurn = false;
            s.spareSheafUsedTurn = false;
            s.smokeUsedTurn = false;
            s.fletchingActiveTurn = false;
            s.supplyBlockUsedTurn = false;
            s.watchBowArmedTurn = false;
            ClearPending(ref s);
        }

        /// <summary>保留中の発射キューをクリアする (150 発ヒューズ・敵撃破・形態変化時の即時停止)。</summary>
        public static void ClearPending(ref State s)
        {
            s.pendingTwin = 0;
            s.pendingFlashPan = 0;
            s.pendingMortarCount = 0;
            s.pendingMortar0 = 0;
            s.pendingMortar1 = 0;
            s.pendingPrimaryCount = 0;
            s.pendingPrimaryBase = 0;
            s.pendingPrimaryPen = 0;
            s.pendingPrimaryKind = SupportShotKind.Arrow;
            s.pendingPrimaryAmmo = 0;
            s.pendingPrimaryLoop = false;
            s.pendingOverflow = 0;
            s.metronomeBarrageActive = false;
        }

        /// <summary>〈総攻撃の軍配〉: エリート・ボス戦の開始時に【装填】を上限まで満たす (獲得倍化や余剰射撃は起こさない)。</summary>
        public static void FillAmmoToCap(ref State s)
        {
            int cap = AmmoCap(s.items);
            if (s.ammo < cap) s.ammo = cap;
        }

        /// <summary>【装填】を <paramref name="rawAmount"/> 獲得し、上限を超えた余剰分を <see cref="State.pendingOverflow"/> に積む (非再帰)。
        /// 〈火薬の革袋〉の各ターン初回 +1 と、〈攻城の巨砲〉の 1.5 倍 (切り上げ) を統一適用する。
        /// 戻り値 = スケーリング後の総獲得量 (余剰分を含む)。</summary>
        public static int EnqueueGainAmmo(ref State s, int rawAmount)
        {
            if (rawAmount <= 0) return 0;
            int n = rawAmount;
            if (Has(s.items, SupportItems.PowderPouch) && s.turn > 0 && !s.pouchFirstUsedTurn)
            {
                n += PouchFirstBonus;
                s.pouchFirstUsedTurn = true;
            }
            if (Has(s.items, SupportItems.SiegeCannon))
                n = ScaleAmmoGain(n);

            int cap = AmmoCap(s.items);
            int total = s.ammo + n;
            if (total > cap)
            {
                int overflow = total - cap;
                s.ammo = cap;
                s.pendingOverflow += overflow;
            }
            else
            {
                s.ammo = total;
            }
            return n;
        }

        /// <summary>基本の矢/弾を <paramref name="count"/> 発キューに積む。</summary>
        public static void EnqueueArrows(ref State s, int count, int basePower, int penPct, bool isInfiniteLoop = false)
        {
            if (count <= 0 || basePower <= 0) return;
            if (s.pendingPrimaryCount > 0 && s.pendingPrimaryKind == SupportShotKind.Arrow
                && s.pendingPrimaryBase == basePower && s.pendingPrimaryPen == penPct && s.pendingPrimaryLoop == isInfiniteLoop)
            {
                s.pendingPrimaryCount += count;
                return;
            }
            s.pendingPrimaryCount = count;
            s.pendingPrimaryBase = basePower;
            s.pendingPrimaryPen = penPct;
            s.pendingPrimaryKind = SupportShotKind.Arrow;
            s.pendingPrimaryAmmo = 0;
            s.pendingPrimaryLoop = isInfiniteLoop;
        }

        /// <summary>重砲撃 (〈轟きの鉄球〉: 全【装填】4 以上を消費) を発射可能なら消費してキューに積む。 戻り値 = 消費した【装填】(不発なら 0)。</summary>
        public static int TryEnqueueHeavyCannon(ref State s, out int blockBonus)
        {
            blockBonus = 0;
            if (!Has(s.items, SupportItems.IronBall) || s.ironBallUsedTurn || s.ammo < IronBallMinAmmo) return 0;
            int consumed = s.ammo;
            s.ammo = 0;
            s.ironBallUsedTurn = true;
            s.heavyFiredTurn = true;
            blockBonus = IronBallBlock;
            s.pendingPrimaryCount = 1;
            s.pendingPrimaryBase = IronBallBase + consumed * IronBallPerAmmo;
            s.pendingPrimaryPen = IronBallPenPct;
            s.pendingPrimaryKind = SupportShotKind.HeavyCannon;
            s.pendingPrimaryAmmo = consumed;
            s.pendingPrimaryLoop = false;
            return consumed;
        }

        /// <summary>固定ダメージの二次派生弾 (〈残響の音叉〉支援砲火など・防御完全無視・連鎖誘発なし) をキューに積む。</summary>
        public static void EnqueueFixedAftershock(ref State s, int fixedDamage)
        {
            if (fixedDamage <= 0) return;
            PushMortar(ref s, fixedDamage);
        }

        private static void PushMortar(ref State s, int dmg)
        {
            if (dmg <= 0) return;
            if (s.pendingMortarCount == 0) { s.pendingMortar0 = dmg; s.pendingMortarCount = 1; }
            else if (s.pendingMortarCount == 1) { s.pendingMortar1 = dmg; s.pendingMortarCount = 2; }
            else s.pendingMortar1 += dmg;
        }

        private static int PopMortar(ref State s)
        {
            if (s.pendingMortarCount <= 0) return 0;
            int d = s.pendingMortar0;
            s.pendingMortar0 = s.pendingMortar1;
            s.pendingMortar1 = 0;
            s.pendingMortarCount--;
            return d;
        }

        // ============================================================
        //  非再帰 1 発ステップ実行 (TryPopNextShot → CompleteShotLanding)
        // ============================================================

        /// <summary>キューから次の 1 発を取り出し、発射時効果 (<see cref="StepEffects"/>) を進める。
        /// 1 ターン 150 発のハードヒューズに達していたらキューを破棄して false を返す。</summary>
        public static bool TryPopNextShot(ref State s, out Shot shot, ref StepEffects fx)
        {
            shot = default;
            if (s.turnShotsFired >= HardShotFusePerTurn)
            {
                ClearPending(ref s);
                return false;
            }

            // 優先度 1..5 の保留弾が無ければ、弾幕完成メトロノームの次弾補充を試みる
            if (s.pendingTwin <= 0 && s.pendingFlashPan <= 0 && s.pendingMortarCount <= 0
                && s.pendingPrimaryCount <= 0 && s.pendingOverflow <= 0)
            {
                if (s.metronomeBarrageActive && s.ammo >= MetronomeAmmoCost)
                {
                    s.ammo -= MetronomeAmmoCost;
                    s.metronomeUsedTurn++;
                    s.pendingPrimaryCount = MetronomeShots;
                    s.pendingPrimaryBase = MetronomeBase;
                    s.pendingPrimaryPen = MetronomePenPct;
                    s.pendingPrimaryKind = SupportShotKind.Arrow;
                    s.pendingPrimaryAmmo = 0;
                    s.pendingPrimaryLoop = true;
                }
                else
                {
                    s.metronomeBarrageActive = false;
                    return false;
                }
            }

            if (s.pendingTwin > 0)
            {
                s.pendingTwin--;
                shot.kind = SupportShotKind.Arrow;
                shot.basePower = TwinMirrorBase;
                shot.penPct = TwinMirrorPenPct;
                shot.isSecondary = true;
                shot.isInfiniteLoop = s.metronomeBarrageActive || s.pendingPrimaryLoop;
            }
            else if (s.pendingFlashPan > 0)
            {
                s.pendingFlashPan--;
                shot.kind = SupportShotKind.Aftershock;
                shot.basePower = FlashPanBase;
                shot.penPct = FlashPanPenPct;
                shot.isSecondary = true;
                shot.isInfiniteLoop = s.metronomeBarrageActive || s.pendingPrimaryLoop;
            }
            else if (s.pendingMortarCount > 0)
            {
                int fixedDmg = PopMortar(ref s);
                shot.kind = SupportShotKind.Aftershock;
                shot.basePower = fixedDmg;
                shot.penPct = 100;
                shot.damage = fixedDmg;
                shot.landed = fixedDmg;
                shot.isSecondary = true;
                shot.isFixedDamage = true;
                shot.isInfiniteLoop = s.metronomeBarrageActive || s.pendingPrimaryLoop;
            }
            else if (s.pendingPrimaryCount > 0)
            {
                s.pendingPrimaryCount--;
                shot.kind = s.pendingPrimaryKind;
                shot.basePower = s.pendingPrimaryBase;
                shot.penPct = s.pendingPrimaryPen;
                shot.ammoConsumed = shot.kind == SupportShotKind.HeavyCannon ? s.pendingPrimaryAmmo : 0;
                shot.isSecondary = false;
                shot.isInfiniteLoop = s.metronomeBarrageActive || s.pendingPrimaryLoop;
                if (s.pendingPrimaryCount == 0 && !s.metronomeBarrageActive) s.pendingPrimaryLoop = false;
            }
            else if (s.pendingOverflow > 0)
            {
                s.pendingOverflow--;
                shot.kind = SupportShotKind.Arrow;
                shot.basePower = OverflowArrowBase;
                shot.penPct = OverflowArrowPenPct;
                shot.isSecondary = false;
                shot.isInfiniteLoop = s.metronomeBarrageActive;
            }
            else
            {
                return false;
            }

            s.turnShotsFired++;
            s.battleShotsFired++;
            shot.piercedShield = PiercesShieldAndMitigation(in s);
            shot.ammoAfter = s.ammo;

            if (!shot.isFixedDamage)
            {
                int usedAim = 0;
                if (shot.kind == SupportShotKind.HeavyCannon)
                {
                    usedAim = s.aimPct;
                    s.aimPct = 0;
                    s.heavyFiredTurn = true;
                }
                shot.damage = CalcShotDamage(in s, shot.basePower, shot.kind, shot.ammoConsumed, usedAim);
                shot.landed = VsDefense(shot.damage, s.enemyDefense, s.items, shot.penPct);
            }

            fx.shotsFired++;
            fx.totalDamagePreDef += shot.damage;

            // 挑戦カード〈補給線〉v2: 援護を発射したターン ブロック +3/+5 (1 ターン 1 回)
            if (s.supplyFireBlock > 0 && s.turn > 0 && !s.supplyBlockUsedTurn)
            {
                s.supplyBlockUsedTurn = true;
                fx.blockAdd += s.supplyFireBlock;
            }
            // #12 防壁の矢狭間: 発射のたびブロック +2 (重砲は消費装填×2、1 ターン最大 +14)
            if (Has(s.items, SupportItems.ArrowSlit))
            {
                int rawBlk = shot.kind == SupportShotKind.HeavyCannon ? shot.ammoConsumed * ArrowSlitHeavyMul : ArrowSlitBlock;
                int addBlk = Math.Min(rawBlk, ArrowSlitMaxTurn - s.arrowSlitBlockTurn);
                if (addBlk > 0)
                {
                    s.arrowSlitBlockTurn += addBlk;
                    fx.blockAdd += addBlk;
                }
            }
            // #23 攻城の巨砲: 消費装填 10 以上の重砲撃でボスの混乱 +4
            if (shot.kind == SupportShotKind.HeavyCannon && Has(s.items, SupportItems.SiegeCannon) && shot.ammoConsumed >= SiegeHeavyAmmoNeed)
            {
                fx.bossGaugeAdd += SiegeHeavyBossGauge;
            }

            // #16 双射の合わせ鏡: 重砲撃と追加派生弾 (および追従矢自身) 以外の発射時に追従矢を同時発射予約
            if (shot.kind == SupportShotKind.Arrow && !shot.isSecondary && Has(s.items, SupportItems.TwinMirror))
            {
                s.pendingTwin++;
            }

            return true;
        }

        /// <summary>1 発の着弾を確定させ、着弾数・成長・還流・派生弾予約を進める。
        /// <paramref name="effectiveDamage"/> は敵防御および実戦の共通最終口を通った後の実効ダメージ (純シミュでは <c>shot.landed</c>)。</summary>
        public static void CompleteShotLanding(ref State s, in Shot shot, int effectiveDamage, ref StepEffects fx)
        {
            int dmg = Math.Max(0, effectiveDamage);
            fx.shotsLanded++;
            fx.totalLanded += dmg;

            int prevMarshal = MarshalPct(in s);
            s.landedTurn++;
            s.landedBattle++;
            int weight = shot.kind == SupportShotKind.HeavyCannon ? Math.Max(1, shot.ammoConsumed * 2) : 1;
            s.weightedLandedBattle += weight;
            fx.marshalPctDelta += MarshalPct(in s) - prevMarshal;

            if (shot.kind == SupportShotKind.HeavyCannon) s.heavyLandedTurn++;
            s.turnDamage += dmg;

            // #13 予備の矢束: 1 ターンに合計 25 ダメージ以上でボスの混乱 +2・次T手札 +1 (1 ターン 1 回)
            if (Has(s.items, SupportItems.SpareSheaf) && s.turn > 0 && !s.spareSheafUsedTurn && s.turnDamage >= SpareSheafDamageNeed)
            {
                s.spareSheafUsedTurn = true;
                fx.bossGaugeAdd += SpareSheafBossGauge;
                fx.extraDrawNext += SpareSheafDraw;
            }
            // #14 制圧の煙幕弾: 1 ターンに 3 着弾以上 (または重砲撃 1 着弾) で敵直接攻撃 −15% / 大技 −25% (1 ターン 1 回)
            if (Has(s.items, SupportItems.SmokeBomb) && s.turn > 0 && !s.smokeUsedTurn
                && (s.landedTurn >= SmokeLandingsNeed || s.heavyLandedTurn >= 1))
            {
                s.smokeUsedTurn = true;
                fx.smokeTriggered = true;
            }
            // #17 風切りの矢羽根: 1 ターンに 6 着弾以上で以降このターン基礎 +4・敵シールド＆軽減貫通・次T手札 +1 (1 ターン 1 回)
            if (Has(s.items, SupportItems.Fletching) && s.turn > 0 && !s.fletchingActiveTurn && s.landedTurn >= FletchingLandingsNeed)
            {
                s.fletchingActiveTurn = true;
                fx.extraDrawNext += FletchingDraw;
            }
            // #21 連射の銀杯: 5 発着弾ごと (弾幕完成 2 以上なら 3 発ごと) に【装填】+1
            if (Has(s.items, SupportItems.Chalice))
            {
                s.chaliceProgress++;
                int step = BarrageActive(in s) ? ChaliceBarrageEvery : ChaliceEvery;
                if (s.chaliceProgress >= step)
                {
                    s.chaliceProgress -= step;
                    EnqueueGainAmmo(ref s, ChaliceAmmoGain);
                }
            }

            // 二次派生弾 (Aftershock) からは再散弾・追撃徹甲弾を誘発しない
            if (shot.kind != SupportShotKind.Aftershock)
            {
                // #20 導火の火皿: 重砲撃、または 1 発 35 ダメージ以上の着弾で焼夷散弾 3 発 + 混乱 +2 (1 ターン最大 2 回)
                if (Has(s.items, SupportItems.FlashPan) && s.flashPanUsedTurn < FlashPanMaxTurn
                    && (shot.kind == SupportShotKind.HeavyCannon || dmg >= FlashPanDamageNeed))
                {
                    s.flashPanUsedTurn++;
                    fx.bossGaugeAdd += FlashPanBossGauge;
                    s.pendingFlashPan += FlashPanShots;
                }
                // #24 二連の臼砲: 重砲撃、または 1 発 60 ダメージ以上の着弾でその 70% の追撃徹甲弾 1 発
                if (Has(s.items, SupportItems.TwinMortar)
                    && (shot.kind == SupportShotKind.HeavyCannon || dmg >= TwinMortarDamageNeed))
                {
                    // 実戦で共通最終口 (ダウン倍率・徒労) が二重に掛からないよう pre-port の shot.landed 基準で 70% を算出
                    // (純シミュでは shot.landed == dmg のためどちらでも完全に一致する)
                    int baseFor70 = shot.landed > 0 ? shot.landed : dmg;
                    int follow = Math.Max(1, baseFor70 * TwinMortarPct / 100);
                    PushMortar(ref s, follow);
                }
            }
        }

        /// <summary>純粋計算 (テスト・画面予告・BOT・GPU シミュ用): 保留中の全射撃を最後まで解決する。</summary>
        public static StepEffects DrainPure(ref State s, ref int simEnemyHp)
        {
            var fx = default(StepEffects);
            while (simEnemyHp > 0 && TryPopNextShot(ref s, out var shot, ref fx))
            {
                CompleteShotLanding(ref s, in shot, shot.landed, ref fx);
                simEnemyHp = Math.Max(0, simEnemyHp - shot.landed);
                if (simEnemyHp <= 0)
                {
                    ClearPending(ref s);
                    break;
                }
            }
            if (simEnemyHp <= 0) ClearPending(ref s);
            return fx;
        }

        /// <summary>純粋計算 (敵 HP 上限なし版): 保留中の全射撃を解決する (150 発ハードヒューズは常に有効)。</summary>
        public static StepEffects DrainPureUnbounded(ref State s)
        {
            int hp = int.MaxValue;
            return DrainPure(ref s, ref hp);
        }

        // ============================================================
        //  カード発動・配線フェーズ・ターン終了の一括規則 (本体と Forecast で完全共有)
        // ============================================================

        /// <summary>カード 1 枚の発動に対する【装填】・専用カード効果・〈斉射のメトロノーム〉の予約を行う (その後呼び手がキューを Drain する)。
        /// <paramref name="baseId"/> = 端子の基底 ID、<paramref name="upgraded"/> = 強化済みか、<paramref name="sum"/> = 端子に入った出目合計、
        /// <paramref name="times"/> = 効果反復回数 (通常 1・〈残響〉倍化時は 2・【再起動】時は 1)。</summary>
        public static void QueueCardActivation(ref State s, string baseId, bool upgraded, int sum, int times, ref int simEnemyHp, ref StepEffects totalFx)
        {
            // 1. 援護の秘宝を 1 つ以上持つ間、カード 1 枚発動につき【装填】+1 (〈残響〉で効果が 2 回走っても発動自体は 1 枚)
            if (s.items != SupportItems.None)
            {
                EnqueueGainAmmo(ref s, 1);
                var fx0 = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx0);
                if (simEnemyHp <= 0) return;
            }

            // 2. 専用カード自身の装填・援護射撃効果 (〈残響〉倍化時は times 回)
            for (int t = 0; t < times; t++)
            {
                if (baseId == TerminalIds.ReloadStand)
                {
                    int halfUp = (sum + 1) / 2;
                    int gain = upgraded ? Math.Min(ReloadStandMaxUp, halfUp + ReloadStandUpBonus) : Math.Min(ReloadStandMax, halfUp);
                    EnqueueGainAmmo(ref s, gain);
                    var fx1 = DrainPure(ref s, ref simEnemyHp);
                    totalFx.Merge(in fx1);
                    if (simEnemyHp <= 0) return;
                }
                else if (baseId == TerminalIds.CommandArrow)
                {
                    int maxSpend = upgraded ? CommandArrowMaxSpendUp : CommandArrowMaxSpend;
                    int spend = Math.Min(maxSpend, s.ammo);
                    if (spend > 0)
                    {
                        s.ammo -= spend;
                        int shots = spend * CommandArrowShotsPerAmmo;
                        int bp = upgraded ? CommandArrowBaseUp : CommandArrowBase;
                        EnqueueArrows(ref s, shots, bp, CommandArrowPenPct);
                        var fx2 = DrainPure(ref s, ref simEnemyHp);
                        totalFx.Merge(in fx2);
                        if (simEnemyHp <= 0) return;
                    }
                }
            }

            // 3. #15 斉射のメトロノーム (および #22 無尽の矢筒【弾幕完成】2 以上の自動連続斉射)
            QueueMetronomeOnCard(ref s);
            var fx3 = DrainPure(ref s, ref simEnemyHp);
            totalFx.Merge(in fx3);
        }

        /// <summary>カード 1 枚発動時の〈斉射のメトロノーム〉予約 (実戦の CombatManager からも直接呼べる)。</summary>
        public static void QueueMetronomeOnCard(ref State s)
        {
            if (!Has(s.items, SupportItems.Metronome) || s.ammo < MetronomeAmmoCost) return;
            if (BarrageActive(in s))
            {
                s.metronomeBarrageActive = true;
            }
            else if (s.metronomeUsedTurn < MetronomeMaxTurn)
            {
                s.ammo -= MetronomeAmmoCost;
                s.metronomeUsedTurn++;
                EnqueueArrows(ref s, MetronomeShots, MetronomeBase, MetronomePenPct);
            }
        }

        /// <summary>戦闘開始時の純粋遷移 (#26 総攻撃の軍配・#1 先陣の狼煙・#8 鉄鋲の肩盾・#9 斥候の歩測器・#10 進軍の角笛・#13 予備の矢束・整備盤 SparkRole・挑戦カード 補給線)。</summary>
        public static StepEffects BattleStartPure(
            ref State s, bool isEliteOrBoss, int stepsSinceBattle, int sparkOpeningAmmo, int cardStartAmmo, ref int simEnemyHp)
        {
            var totalFx = default(StepEffects);
            if (isEliteOrBoss && Has(s.items, SupportItems.WarFan))
                FillAmmoToCap(ref s);

            if (Has(s.items, SupportItems.Beacon))
            {
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, BeaconBase, BeaconPenPct);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                EnqueueGainAmmo(ref s, BeaconAmmo);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (Has(s.items, SupportItems.RivetPauldron))
            {
                totalFx.blockAdd += PauldronStartBlock;
                EnqueueGainAmmo(ref s, PauldronStartAmmo);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (Has(s.items, SupportItems.Pedometer))
            {
                int st = Math.Min(PedometerMaxSteps, Math.Max(0, stepsSinceBattle));
                if (st > 0)
                {
                    if (simEnemyHp > 0)
                    {
                        EnqueueArrows(ref s, st, PedometerBase, PedometerPenPct);
                        var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                    }
                    EnqueueGainAmmo(ref s, st);
                    if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
                }
            }
            if (Has(s.items, SupportItems.Bugle))
            {
                EnqueueGainAmmo(ref s, BugleStartAmmo);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (Has(s.items, SupportItems.SpareSheaf) && simEnemyHp > 0)
            {
                EnqueueArrows(ref s, 1, SpareSheafBase, SpareSheafPenPct);
                var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
            }
            if (sparkOpeningAmmo > 0)
            {
                EnqueueGainAmmo(ref s, sparkOpeningAmmo);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (cardStartAmmo > 0)
            {
                EnqueueGainAmmo(ref s, cardStartAmmo);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            return totalFx;
        }

        /// <summary>ターン開始時の純粋遷移 (カウンタ更新・5 層〈門〉号令の毎T【装填】・#25 残響の音叉)。</summary>
        public static StepEffects TurnStartPure(ref State s, int newTurn, int gateTurnAmmo, ref int simEnemyHp)
        {
            BeginTurn(ref s, newTurn);
            var totalFx = default(StepEffects);
            if (gateTurnAmmo > 0)
            {
                EnqueueGainAmmo(ref s, gateTurnAmmo);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (simEnemyHp > 0 && Has(s.items, SupportItems.TuningFork) && s.prevTurnDamage >= TuningForkDamageNeed)
            {
                int dmg = Math.Min(TuningForkMaxDmg, Math.Max(1, s.prevTurnDamage * TuningForkPct / 100));
                EnqueueFixedAftershock(ref s, dmg);
                var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
            }
            return totalFx;
        }

        /// <summary>配線確定後の条件達成秘宝 (#3 見張りの短弓・#4 合図の木札・#5 追撃の弾帯・#6 撃鉄の尾錠・#7 火薬の革袋) を純粋解決する。</summary>
        public static void ResolvePostWiringConditionsPure(
            ref State s, int totalCardActivations, int attackCardActivations, int nonAttackCardActivations, int blockCardActivations,
            bool rerolledThisTurn, int unallocatedDice, ref int simEnemyHp, ref StepEffects totalFx)
        {
            // #3 見張りの短弓: 防御のカードを発動したターン、ブロック +3 し、ターン終了時に援護矢 1 発を予約 (1 ターン 1 回)
            if (Has(s.items, SupportItems.WatchBow) && !s.watchBowArmedTurn && blockCardActivations > 0)
            {
                s.watchBowArmedTurn = true;
                totalFx.blockAdd += WatchBowBlock;
            }
            // #4 合図の木札: 同じターンに攻撃と攻撃以外のカードを発動
            if (Has(s.items, SupportItems.SignalTag) && !s.signalTagUsedTurn && attackCardActivations > 0 && nonAttackCardActivations > 0)
            {
                s.signalTagUsedTurn = true;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, SignalTagShots, SignalTagBase, SignalTagPenPct);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
                EnqueueGainAmmo(ref s, SignalTagAmmo);
                var fxA = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fxA);
                if (simEnemyHp <= 0) return;
            }
            // #5 追撃の弾帯: 攻撃のカードを 2 枚以上発動
            if (Has(s.items, SupportItems.Bandolier) && !s.bandolierUsedTurn && attackCardActivations >= BandolierAttackCardsNeed)
            {
                s.bandolierUsedTurn = true;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, BandolierBase, BandolierPenPct);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
                EnqueueGainAmmo(ref s, BandolierAmmo);
                var fxA = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fxA);
                if (simEnemyHp <= 0) return;
            }
            // #6 撃鉄の尾錠: カードを 3 枚以上発動
            if (Has(s.items, SupportItems.HammerBuckle) && !s.hammerBuckleUsedTurn && totalCardActivations >= HammerBuckleCardsNeed)
            {
                s.hammerBuckleUsedTurn = true;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, HammerBuckleShots, HammerBuckleBase, HammerBucklePenPct);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
            }
            // #7 火薬の革袋: 振り直しを行うかダイスを余らせたターン
            if (Has(s.items, SupportItems.PowderPouch) && !s.pouchActionUsedTurn && (rerolledThisTurn || unallocatedDice > 0))
            {
                s.pouchActionUsedTurn = true;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, PouchBase, PouchPenPct);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
                EnqueueGainAmmo(ref s, PouchAmmo);
                var fxA = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fxA);
            }
        }

        /// <summary>このターン攻撃カードが当たる前提での〈腰だめの矢筒〉〈轟きの鉄球〉の見込み上乗せ (Forecast および純粋シミュ用)。</summary>
        public static void ForecastAttackHitTriggersPure(ref State s, int attackHitsCount, ref int simEnemyHp, ref StepEffects totalFx)
        {
            if (attackHitsCount <= 0 || simEnemyHp <= 0) return;
            if (Has(s.items, SupportItems.HipQuiver) && !s.hipQuiverUsedTurn)
            {
                s.hipQuiverUsedTurn = true;
                int shots = s.ammo >= HipQuiverExtraAmmoAt ? HipQuiverShotsHigh : HipQuiverShotsLow;
                EnqueueArrows(ref s, shots, HipQuiverBase, HipQuiverPenPct);
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
                if (simEnemyHp <= 0) return;
            }
            if (TryEnqueueHeavyCannon(ref s, out int heavyBlk) > 0)
            {
                totalFx.blockAdd += heavyBlk;
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
            }
        }

        /// <summary>ターン終了時の〈見張りの短弓〉〈鉄鋲の肩盾〉〈照準の歯車〉〈無尽の矢筒〉の状態遷移 (純粋関数)。</summary>
        public static StepEffects EndTurnPure(ref State s, bool tookEnemyAttackThisTurn, ref int simEnemyHp)
        {
            var totalFx = default(StepEffects);
            // #3 見張りの短弓: 防御カードを発動したターン終了時、援護矢 1 発 (基礎 9・防御 50% 無視)
            if (Has(s.items, SupportItems.WatchBow) && s.watchBowArmedTurn)
            {
                s.watchBowArmedTurn = false;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, WatchBowBase, WatchBowPenPct);
                    var fx = DrainPure(ref s, ref simEnemyHp);
                    totalFx.Merge(in fx);
                }
            }
            // #8 鉄鋲の肩盾: 敵から攻撃を受けたターン終了時 (ブロック完封を含む)、援護弾 1 発 (基礎 9・防御 50% 無視)
            if (simEnemyHp > 0 && Has(s.items, SupportItems.RivetPauldron) && tookEnemyAttackThisTurn)
            {
                EnqueueArrows(ref s, 1, PauldronBase, PauldronPenPct);
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
            }
            // #19 照準の歯車: 重砲撃を撃たずにターンを終了したとき、【装填】+3・次発重砲最終与ダメ +70% (最大 +140%)
            if (Has(s.items, SupportItems.AimGear) && !s.heavyFiredTurn)
            {
                EnqueueGainAmmo(ref s, AimGearAmmo);
                if (simEnemyHp > 0)
                {
                    var fx = DrainPure(ref s, ref simEnemyHp);
                    totalFx.Merge(in fx);
                }
                else
                {
                    ClearPending(ref s);
                }
                s.aimPct = Math.Min(AimGearPctMax, s.aimPct + AimGearPctAdd);
            }
            // #22 無尽の矢筒: 1 ターンに 16 発以上着弾させたターン終了時、【弾幕完成】+1
            if (Has(s.items, SupportItems.BottomlessQuiver) && s.landedTurn >= BottomlessLandingsNeed)
            {
                s.barrageComplete++;
                if (BarrageActive(in s) && s.chaliceProgress >= ChaliceBarrageEvery)
                    s.chaliceProgress = ChaliceBarrageEvery - 1;
            }
            return totalFx;
        }
    }
}
