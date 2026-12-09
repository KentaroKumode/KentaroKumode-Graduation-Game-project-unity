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

    /// <summary>【援護】発射の演出・大分類種別。 VFX 分岐・重砲換算に用いる。</summary>
    public enum SupportShotKind
    {
        /// <summary>援護矢・速射矢・乱れ矢・鏡矢・風矢・追撃矢・残響矢・余剰矢・号令の一矢。</summary>
        Arrow = 0,
        /// <summary>重砲撃 (〈轟きの鉄球〉・〈二連の臼砲〉自力重砲)。</summary>
        HeavyCannon = 1,
        /// <summary>砲火系追加派生弾 (〈導火の火皿〉焼夷散弾・〈二連の臼砲〉徹甲弾)。</summary>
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
        /// <summary>鏡矢または追加派生弾か。</summary>
        public bool isSecondary;
        /// <summary>〈風切りの矢羽根〉の風矢による敵シールド貫通弾か。</summary>
        public bool piercedShield;
        /// <summary>〈無尽の矢筒〉再点火以降 (または 1 ターン 25 発以上) の連続リレー弾幕演出フラグ。</summary>
        public bool isInfiniteLoop;
        /// <summary>この発射権を生んだ秘宝/カードの発生源 ID (<see cref="SupportCore.SrcNone"/>..<see cref="SupportCore.SrcCommandArrow"/>)。</summary>
        public byte sourceId;
        /// <summary>1 回の攻撃権パケットごとに一意の連番 (1, 2, 3...)。</summary>
        public ushort packetId;
    }

    /// <summary>
    /// 援護の軸 (呼称「号令」) の戦闘コア計算式・多段リレー状態遷移の正本。
    /// <para><see cref="HeatCore"/> と同じ設計思想で <b>UnityEngine に一切依存せず</b>、
    /// コア構造体 <see cref="State"/> / <see cref="Shot"/> / <see cref="StepEffects"/> および遷移関数は
    /// ヒープ確保ゼロ・非再帰・純値型 (32bit パック固定スロットリングバッファ) で実装している。
    /// これにより本体・画面予告・AutoRunner・sim_turbo (ILGPU PTX カーネル) が同一の定数と関数をそのまま共有できる。</para>
    /// </summary>
    public static class SupportCore
    {
        // ── パケット種別タグ (4bit: bits 0..3) ──
        public const byte PktNone   = 0;
        public const byte PktSpend  = 1;  // 装填消費援護矢発射 (メトロノーム / 無尽の矢筒 / 号令の一矢)
        public const byte PktHeavy  = 2;  // 装填消費重砲撃 (轟きの鉄球 / 二連の臼砲 自力重砲)
        public const byte PktMirror = 3;  // 消費援護矢エコー (双射の合わせ鏡)
        public const byte PktTrig   = 4;  // B/S 直接誘発射撃
        public const byte PktOvf    = 5;  // 上限超過の余剰射撃 (1T最大4発)
        public const byte PktWind   = 6;  // 追加派生矢: 風切りの矢羽根 (敵シールド貫通)
        public const byte PktSheaf  = 7;  // 追加派生矢: 予備の矢束
        public const byte PktPan    = 8;  // 追加派生砲弾: 導火の火皿 (焼夷散弾)
        public const byte PktMortar = 9;  // 追加派生砲弾: 二連の臼砲 (徹甲弾)
        public const byte PktEcho   = 10; // 追加派生矢: 残響の音叉 (残響矢・防御完全無視)
        public const byte PktTuning = PktEcho;

        // ── 発生源 ID (5bit: bits 26..30, 0..28) ──
        public const byte SrcNone             = 0;
        public const byte SrcBeacon           = 1;   // #1 先陣の狼煙
        public const byte SrcHipQuiver        = 2;   // #2 腰だめの矢筒
        public const byte SrcWatchBow         = 3;   // #3 見張りの短弓
        public const byte SrcSignalTag        = 4;   // #4 合図の木札
        public const byte SrcBandolier        = 5;   // #5 追撃の弾帯
        public const byte SrcHammerBuckle     = 6;   // #6 撃鉄の尾錠
        public const byte SrcPowderPouch      = 7;   // #7 火薬の革袋
        public const byte SrcRivetPauldron    = 8;   // #8 鉄鋲の肩盾
        public const byte SrcPedometer        = 9;   // #9 斥候の歩測器
        public const byte SrcBugle            = 10;  // #10 進軍の角笛
        public const byte SrcMonocle          = 11;  // #11 観測手の単眼鏡
        public const byte SrcArrowSlit        = 12;  // #12 防壁の矢狭間
        public const byte SrcSpareSheaf       = 13;  // #13 予備の矢束
        public const byte SrcSmokeBomb        = 14;  // #14 制圧の煙幕弾
        public const byte SrcMetronome        = 15;  // #15 斉射のメトロノーム
        public const byte SrcTwinMirror       = 16;  // #16 双射の合わせ鏡
        public const byte SrcFletching        = 17;  // #17 風切りの矢羽根
        public const byte SrcIronBall         = 18;  // #18 轟きの鉄球
        public const byte SrcAimGear          = 19;  // #19 照準の歯車
        public const byte SrcFlashPan         = 20;  // #20 導火の火皿
        public const byte SrcChalice          = 21;  // #21 連射の銀杯
        public const byte SrcBottomlessQuiver = 22;  // #22 無尽の矢筒
        public const byte SrcSiegeCannon      = 23;  // #23 攻城の巨砲
        public const byte SrcTwinMortar       = 24;  // #24 二連の臼砲
        public const byte SrcTuningFork       = 25;  // #25 残響の音叉
        public const byte SrcWarFan           = 26;  // #26 総攻撃の軍配
        public const byte SrcReloadStand      = 27;  // 専用カード: 装填台
        public const byte SrcCommandArrow     = 28;  // 専用カード: 号令の一矢

        private const int RingCap = 64;
        private const int RingMask = 63;
        private const int MaxPktCount = 31;

        // ── 基本定数・武器基準値・ハードヒューズ ──
        public const int DefaultCap = 12;
        public const int GiantCap = 24;
        public const int HardShotFusePerTurn = 150;
        /// <summary>T2 剣基準の武器攻撃力 (単体テスト既定値・説明文の参考基準)。</summary>
        public const int DefaultWeaponAtk = 4;
        public const int OverflowOffset = 2, OverflowArrowBase = DefaultWeaponAtk + OverflowOffset, OverflowArrowPenPct = 50, OverflowMaxPerTurn = 4;
        public const int SparkOpeningAmmo = 3, SparkFlatBonus = 1;

        // ── BRONZE (1..8) ──
        public const int BeaconOffset = 12, BeaconBase = DefaultWeaponAtk + BeaconOffset, BeaconPenPct = 100, BeaconAmmo = 2;
        public const int HipQuiverOffset = 3, HipQuiverBase = DefaultWeaponAtk + HipQuiverOffset, HipQuiverPenPct = 50, HipQuiverExtraAmmoAt = 6, HipQuiverShotsLow = 1, HipQuiverShotsHigh = 2;
        public const int WatchBowBlock = 3, WatchBowOffset = 4, WatchBowBase = DefaultWeaponAtk + WatchBowOffset, WatchBowPenPct = 50;
        public const int SignalTagShots = 2, SignalTagOffset = 3, SignalTagBase = DefaultWeaponAtk + SignalTagOffset, SignalTagPenPct = 50, SignalTagAmmo = 1;
        public const int BandolierAttackCardsNeed = 2, BandolierOffset = 5, BandolierBase = DefaultWeaponAtk + BandolierOffset, BandolierPenPct = 50, BandolierAmmo = 2;
        public const int HammerBuckleCardsNeed = 3, HammerBuckleShots = 2, HammerBuckleOffset = 3, HammerBuckleBase = DefaultWeaponAtk + HammerBuckleOffset, HammerBucklePenPct = 50;
        public const int PouchFirstBonus = 1, PouchOffset = 5, PouchBase = DefaultWeaponAtk + PouchOffset, PouchPenPct = 50, PouchAmmo = 2;
        public const int PauldronStartBlock = 6, PauldronStartAmmo = 2, PauldronOffset = 4, PauldronBase = DefaultWeaponAtk + PauldronOffset, PauldronPenPct = 50;

        // ── SILVER (9..14) ──
        public const int PedometerMaxSteps = 6, PedometerOffset = 3, PedometerBase = DefaultWeaponAtk + PedometerOffset, PedometerPenPct = 50;
        public const int BugleStartAmmo = 3, BugleEvery = 4, BugleFlatAdd = 1, BugleFlatMax = 8, BugleHeavyMul = 2;
        public const int MonoclePenAddPct = 25, MonocleEvery = 5, MonoclePctAdd = 4, MonoclePctMax = 32;
        public const int ArrowSlitBlock = 2, ArrowSlitHeavyMul = 2, ArrowSlitMaxTurn = 14;
        public const int SpareSheafOffset = 4, SpareSheafBase = DefaultWeaponAtk + SpareSheafOffset, SpareSheafPenPct = 50, SpareSheafDamageNeed = 75, SpareSheafShots = 1, SpareSheafBossGauge = 1, SpareSheafDraw = 1;
        public const int SmokeLandingsNeed = 3, SmokeCutPct = 15, SmokeHeavyCutPct = 25;

        // ── GOLD (15..20) ──
        public const int MetronomeAmmoCost = 1, MetronomeShots = 3, MetronomeOffset = 4, MetronomeBase = DefaultWeaponAtk + MetronomeOffset, MetronomePenPct = 50, MetronomeMaxTurn = 3;
        public const int TwinMirrorShots = 1, TwinMirrorOffset = 2, TwinMirrorBase = DefaultWeaponAtk + TwinMirrorOffset, TwinMirrorPenPct = 50;
        public const int FletchingLandingsNeed = 5, FletchingShots = 2, FletchingOffset = 3, FletchingBase = DefaultWeaponAtk + FletchingOffset, FletchingPenPct = 50, FletchingFlatAdd = 2, FletchingDraw = 1;
        public const int IronBallMinAmmo = 4, IronBallFlatBase = 32, IronBallAtkMul = 2, IronBallBase = IronBallFlatBase + DefaultWeaponAtk * IronBallAtkMul, IronBallPerAmmo = 20, IronBallPenPct = 100, IronBallBlock = 8;
        public const int AimGearAmmo = 3, AimGearPctAdd = 70, AimGearPctMax = 140;
        public const int FlashPanSelfAmmoCost = 4, FlashPanShots = 3, FlashPanFlat = 6, FlashPanBase = FlashPanFlat + DefaultWeaponAtk, FlashPanPenPct = 100, FlashPanBossGauge = 2;
        /// <summary>旧ダメージ中継閾値 (次段 AutoTest 同期までのビルド互換定数・矢ダメージ誘発は完全廃止済み)。</summary>
        public const int FlashPanDamageNeed = 999999;

        // ── LEGENDARY (21..26) ──
        public const int ChalicePctNum = 3, ChalicePctDen = 2, ChalicePctMax = 90, ChaliceEvery = 7, ChaliceAmmoGain = 1;
        public const int BottomlessTurnStartAmmo = 1, BottomlessAmmoCost = 3, BottomlessShots = 5, BottomlessOffset = 3, BottomlessBase = DefaultWeaponAtk + BottomlessOffset, BottomlessPenPct = 50;
        public const int SiegeAmmoBonusMinRaw = 2, SiegeAmmoBonusAdd = 2, SiegeHeavyAmmoNeed = 10, SiegeHeavyMulPct = 175, SiegeHeavyBossGauge = 4;
        public const int TwinMortarSelfMinAmmo = 6, TwinMortarSelfFlatBase = 24, TwinMortarSelfAtkMul = 2, TwinMortarSelfPerAmmo = 18;
        public const int TwinMortarHeavyFollowShots = 2, TwinMortarPanFollowShots = 1, TwinMortarShellFlat = 16, TwinMortarBase = TwinMortarShellFlat + DefaultWeaponAtk, TwinMortarPenPct = 100;
        public const int TuningForkDamageNeed = 40, TuningForkStep = 60, TuningForkMaxShots = 5, TuningForkOffset = 6, TuningForkBase = DefaultWeaponAtk + TuningForkOffset, TuningForkPenPct = 100;
        public const int WarFanEvery = 12, WarFanPctAdd = 8, WarFanPctMax = 40;

        // ── 専用カード 2 枚 (装填台 / 号令の一矢) ──
        public const int ReloadStandMax = 4, ReloadStandUpBonus = 1, ReloadStandMaxUp = 6;
        public const int CommandArrowMaxSpend = 3, CommandArrowMaxSpendUp = 4, CommandArrowShotsPerAmmo = 2;
        public const int CommandArrowOffset = 3, CommandArrowUpOffset = 5, CommandArrowBase = DefaultWeaponAtk + CommandArrowOffset, CommandArrowBaseUp = DefaultWeaponAtk + CommandArrowUpOffset, CommandArrowPenPct = 50;

        /// <summary>援護の戦闘盤面 (純値型・配列/参照なし・ILGPU PTX 完全ブリッタブル互換)。</summary>
        public struct State
        {
            public SupportItems items;
            public int turn;
            public int ammo;
            public int enemyDefense;
            /// <summary>装備武器の攻撃力 (<c>attackPower</c>: 素手 2、装備武器 3〜12)。</summary>
            public int weaponAtk;
            /// <summary>装備武器固有の防御値 (<c>_weaponDefense</c>: 0〜9。初期防御 5 やメタ装甲は含まない)。</summary>
            public int weaponDef;
            /// <summary>装備武器固有の貫通値 (<c>_weaponArmorPen</c>: 0〜99)。</summary>
            public int weaponPen;
            /// <summary>整備盤 SparkRole 有効時の基礎威力加算 (+1)。</summary>
            public int sparkFlat;
            /// <summary>5 層〈門〉KindRole 起動時の【援護】ダメージ +% (15/25/40/65)。</summary>
            public int gatePct;
            /// <summary>挑戦カード〈補給線〉v2: 援護を発射したターンのブロック (+3/+5・1 ターン 1 回)。</summary>
            public int supplyFireBlock;

            // ── 戦闘持続カウンタ・中継ゲージ (戦闘開始時 0・ターン跨ぎ保持) ──
            public int battleShotsFired;
            public int landedBattle;
            /// <summary>重砲撃を 消費【装填】×2 発換算した累計着弾数 (〈進軍の角笛〉〈総攻撃の軍配〉が参照)。</summary>
            public int weightedLandedBattle;
            /// <summary>〈風切りの矢羽根〉追加派生以外の援護矢の着弾周期ゲージ (5 着弾ごと)。</summary>
            public int windProgress;
            /// <summary>〈予備の矢束〉追加派生以外の援護矢の累積実効ダメージゲージ (75 ダメージごと)。</summary>
            public int sheafDmgProgress;
            /// <summary>〈連射の銀杯〉着弾還流ゲージ (7 着弾ごと)。</summary>
            public int chaliceProgress;
            /// <summary>〈照準の歯車〉次発重砲撃の与ダメージ +% (最大 +140)。</summary>
            public int aimPct;
            /// <summary>前ターンに【援護】で与えた合計ダメージ (〈残響の音叉〉がターン開始時に参照)。</summary>
            public int prevTurnDamage;

            /// <summary>旧ダメージ中継ゲージの互換読み取り口 (フィールド保持ゼロ・常に 0)。</summary>
            public int panDmgProgress => 0;

            // ── ターン内カウンタ (BeginTurn で 0 / false にリセット) ──
            public int turnShotsFired;
            public int landedTurn;
            public int heavyLandedTurn;
            public int turnDamage;
            public int overflowUsedTurn;
            public int arrowSlitBlockTurn;
            public int metronomeUsedTurn;
            public int reignitionsTurn;
            public bool reignitedTurn;
            public bool flashPanUsedTurn;
            public bool twinMortarSelfFiredTurn;
            public bool mortarPanFollowUsedTurn;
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

            // ── VFX パケット因果束ね用連番 & 非再帰 32bit パック固定スロットリングバッファ (ヒープ確保・配列・unsafe ゼロ) ──
            public ushort nextPktSeq;
            public ushort curPktId;
            public int qHead;
            public int qCount;
            public int qShots;
            public uint curPkt;
            public int curRem;
            public int curChaliceRefunds;

            public uint q0, q1, q2, q3, q4, q5, q6, q7, q8, q9, q10, q11, q12, q13, q14, q15;
            public uint q16, q17, q18, q19, q20, q21, q22, q23, q24, q25, q26, q27, q28, q29, q30, q31;
            public uint q32, q33, q34, q35, q36, q37, q38, q39, q40, q41, q42, q43, q44, q45, q46, q47;
            public uint q48, q49, q50, q51, q52, q53, q54, q55, q56, q57, q58, q59, q60, q61, q62, q63;
        }

        /// <summary>1 発の【援護】射撃の計算結果。</summary>
        public struct Shot
        {
            public SupportShotKind kind;
            public byte pktTag;
            public byte sourceId;
            public ushort packetId;
            public int basePower;
            public int penPct;
            public int damage;
            public int landed;
            public int ammoConsumed;
            public int ammoAfter;
            public bool isPrimaryOrEcho;
            public bool isSecondary;
            public bool piercedShield;
            public bool isInfiniteLoop;
            public bool isFixedDamage;
            public bool isNewLapStart;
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

        /// <summary>テスト・純粋シミュ用の規定初期化ヘルパ (既定は T2 剣基準 <c>weaponAtk = 4</c>)。</summary>
        public static State InitState(
            SupportItems items = SupportItems.None,
            int weaponAtk = DefaultWeaponAtk,
            int weaponDef = 0,
            int weaponPen = 0,
            int enemyDefense = 0,
            int turn = 0,
            int ammo = 0)
        {
            return new State
            {
                items = items,
                turn = turn,
                ammo = ammo,
                enemyDefense = enemyDefense,
                weaponAtk = weaponAtk,
                weaponDef = weaponDef,
                weaponPen = weaponPen,
            };
        }

        public static bool Has(SupportItems f, SupportItems b) => (f & b) != 0u;

        /// <summary>発生源 ID (1..26) を対応する <see cref="SupportItems"/> フラグへ変換する (カード・未指定は <see cref="SupportItems.None"/>)。</summary>
        public static SupportItems SourceItemOf(byte srcId)
            => srcId >= 1 && srcId <= 26 ? (SupportItems)(1u << (srcId - 1)) : SupportItems.None;

        /// <summary>発生源 ID (1..28) を秘宝/専用カードのアイテム ID 文字列へ変換する (未指定は空文字列)。</summary>
        public static string ItemIdOfSource(byte srcId)
        {
            switch (srcId)
            {
                case SrcBeacon: return GameLoop.ItemIds.SupportBeacon;
                case SrcHipQuiver: return GameLoop.ItemIds.SupportHipQuiver;
                case SrcWatchBow: return GameLoop.ItemIds.SupportWatchBow;
                case SrcSignalTag: return GameLoop.ItemIds.SupportSignalTag;
                case SrcBandolier: return GameLoop.ItemIds.SupportBandolier;
                case SrcHammerBuckle: return GameLoop.ItemIds.SupportHammerBuckle;
                case SrcPowderPouch: return GameLoop.ItemIds.SupportPowderPouch;
                case SrcRivetPauldron: return GameLoop.ItemIds.SupportRivetPauldron;
                case SrcPedometer: return GameLoop.ItemIds.SupportPedometer;
                case SrcBugle: return GameLoop.ItemIds.SupportBugle;
                case SrcMonocle: return GameLoop.ItemIds.SupportMonocle;
                case SrcArrowSlit: return GameLoop.ItemIds.SupportArrowSlit;
                case SrcSpareSheaf: return GameLoop.ItemIds.SupportSpareSheaf;
                case SrcSmokeBomb: return GameLoop.ItemIds.SupportSmokeBomb;
                case SrcMetronome: return GameLoop.ItemIds.SupportMetronome;
                case SrcTwinMirror: return GameLoop.ItemIds.SupportTwinMirror;
                case SrcFletching: return GameLoop.ItemIds.SupportFletching;
                case SrcIronBall: return GameLoop.ItemIds.SupportIronBall;
                case SrcAimGear: return GameLoop.ItemIds.SupportAimGear;
                case SrcFlashPan: return GameLoop.ItemIds.SupportFlashPan;
                case SrcChalice: return GameLoop.ItemIds.SupportChalice;
                case SrcBottomlessQuiver: return GameLoop.ItemIds.SupportBottomlessQuiver;
                case SrcSiegeCannon: return GameLoop.ItemIds.SupportSiegeCannon;
                case SrcTwinMortar: return GameLoop.ItemIds.SupportTwinMortar;
                case SrcTuningFork: return GameLoop.ItemIds.SupportTuningFork;
                case SrcWarFan: return GameLoop.ItemIds.SupportWarFan;
                case SrcReloadStand: return TerminalIds.ReloadStand;
                case SrcCommandArrow: return TerminalIds.CommandArrow;
                default: return "";
            }
        }

        /// <summary>山札一覧に援護専用カード (〈装填台〉〈装填台＋〉〈号令の一矢〉〈号令の一矢＋〉) が 1 枚以上含まれるか。</summary>
        public static bool HasSupportDeckCard(IReadOnlyList<string> terminalDeck)
        {
            if (terminalDeck == null) return false;
            for (int i = 0; i < terminalDeck.Count; i++)
            {
                string b = TerminalCards.BaseOf(terminalDeck[i]);
                if (b == TerminalIds.ReloadStand || b == TerminalIds.CommandArrow)
                    return true;
            }
            return false;
        }

        /// <summary>この戦闘で援護軸の装備・構築が有効か (武器 <c>defense</c> による開幕【装填】の付与条件)。</summary>
        public static bool HasSupportLoadout(in State s, bool hasDedicatedSupportCard, int sparkOpeningAmmo, int challengeStartAmmo)
            => s.items != SupportItems.None || hasDedicatedSupportCard || sparkOpeningAmmo > 0 || challengeStartAmmo > 0 || s.gatePct > 0;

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
        //  32bit パケットエンコード & 固定スロットリングバッファ操作
        //  [bits 0..3: tag(4)] [bits 4..8: count(5)] [bits 9..18: bp(10)]
        //  [bits 19..25: aux(7)] [bits 26..30: srcId(5)] [bit 31: isNewLap(1)] = 32bit
        // ============================================================

        private static uint MakePkt(byte tag, int count, int bp, int aux, byte srcId = SrcNone, bool isNewLap = false)
        {
            uint c = (uint)(count < 0 ? 0 : (count > MaxPktCount ? MaxPktCount : count));
            uint b = (uint)(bp < 0 ? 0 : (bp > 1023 ? 1023 : bp));
            uint a = (uint)(aux < 0 ? 0 : (aux > 127 ? 127 : aux));
            uint sr = (uint)(srcId & 0x1Fu);
            return ((uint)tag & 0xFu) | (c << 4) | (b << 9) | (a << 19) | (sr << 26) | (isNewLap ? 0x80000000u : 0u);
        }

        private static byte PktTag(uint pkt) => (byte)(pkt & 0xFu);
        private static int PktCount(uint pkt) => (int)((pkt >> 4) & 0x1Fu);
        private static int PktBp(uint pkt) => (int)((pkt >> 9) & 0x3FFu);
        private static int PktAux(uint pkt) => (int)((pkt >> 19) & 0x7Fu);
        private static byte PktSrc(uint pkt) => (byte)((pkt >> 26) & 0x1Fu);
        private static bool PktNewLap(uint pkt) => (pkt & 0x80000000u) != 0u;

        /// <summary>矢軸の中継ゲージ (〈風切りの矢羽根〉・〈予備の矢束〉) を進める追加派生以外の援護矢タグか (重砲撃や追加派生弾は完全分離)。</summary>
        private static bool IsPrimaryOrEchoTag(byte tag)
            => tag == PktSpend || tag == PktMirror || tag == PktTrig || tag == PktOvf;

        /// <summary>〈双射の合わせ鏡〉を誘発する【装填】消費援護矢タグか (重砲撃 <see cref="PktHeavy"/> は誘発対象外)。</summary>
        private static bool IsSpendTag(byte tag)
            => tag == PktSpend;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static uint GetSlot(in State s, int idx)
        {
            switch (idx & RingMask)
            {
                case 0: return s.q0; case 1: return s.q1; case 2: return s.q2; case 3: return s.q3;
                case 4: return s.q4; case 5: return s.q5; case 6: return s.q6; case 7: return s.q7;
                case 8: return s.q8; case 9: return s.q9; case 10: return s.q10; case 11: return s.q11;
                case 12: return s.q12; case 13: return s.q13; case 14: return s.q14; case 15: return s.q15;
                case 16: return s.q16; case 17: return s.q17; case 18: return s.q18; case 19: return s.q19;
                case 20: return s.q20; case 21: return s.q21; case 22: return s.q22; case 23: return s.q23;
                case 24: return s.q24; case 25: return s.q25; case 26: return s.q26; case 27: return s.q27;
                case 28: return s.q28; case 29: return s.q29; case 30: return s.q30; case 31: return s.q31;
                case 32: return s.q32; case 33: return s.q33; case 34: return s.q34; case 35: return s.q35;
                case 36: return s.q36; case 37: return s.q37; case 38: return s.q38; case 39: return s.q39;
                case 40: return s.q40; case 41: return s.q41; case 42: return s.q42; case 43: return s.q43;
                case 44: return s.q44; case 45: return s.q45; case 46: return s.q46; case 47: return s.q47;
                case 48: return s.q48; case 49: return s.q49; case 50: return s.q50; case 51: return s.q51;
                case 52: return s.q52; case 53: return s.q53; case 54: return s.q54; case 55: return s.q55;
                case 56: return s.q56; case 57: return s.q57; case 58: return s.q58; case 59: return s.q59;
                case 60: return s.q60; case 61: return s.q61; case 62: return s.q62; default: return s.q63;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void SetSlot(ref State s, int idx, uint val)
        {
            switch (idx & RingMask)
            {
                case 0: s.q0 = val; break; case 1: s.q1 = val; break; case 2: s.q2 = val; break; case 3: s.q3 = val; break;
                case 4: s.q4 = val; break; case 5: s.q5 = val; break; case 6: s.q6 = val; break; case 7: s.q7 = val; break;
                case 8: s.q8 = val; break; case 9: s.q9 = val; break; case 10: s.q10 = val; break; case 11: s.q11 = val; break;
                case 12: s.q12 = val; break; case 13: s.q13 = val; break; case 14: s.q14 = val; break; case 15: s.q15 = val; break;
                case 16: s.q16 = val; break; case 17: s.q17 = val; break; case 18: s.q18 = val; break; case 19: s.q19 = val; break;
                case 20: s.q20 = val; break; case 21: s.q21 = val; break; case 22: s.q22 = val; break; case 23: s.q23 = val; break;
                case 24: s.q24 = val; break; case 25: s.q25 = val; break; case 26: s.q26 = val; break; case 27: s.q27 = val; break;
                case 28: s.q28 = val; break; case 29: s.q29 = val; break; case 30: s.q30 = val; break; case 31: s.q31 = val; break;
                case 32: s.q32 = val; break; case 33: s.q33 = val; break; case 34: s.q34 = val; break; case 35: s.q35 = val; break;
                case 36: s.q36 = val; break; case 37: s.q37 = val; break; case 38: s.q38 = val; break; case 39: s.q39 = val; break;
                case 40: s.q40 = val; break; case 41: s.q41 = val; break; case 42: s.q42 = val; break; case 43: s.q43 = val; break;
                case 44: s.q44 = val; break; case 45: s.q45 = val; break; case 46: s.q46 = val; break; case 47: s.q47 = val; break;
                case 48: s.q48 = val; break; case 49: s.q49 = val; break; case 50: s.q50 = val; break; case 51: s.q51 = val; break;
                case 52: s.q52 = val; break; case 53: s.q53 = val; break; case 54: s.q54 = val; break; case 55: s.q55 = val; break;
                case 56: s.q56 = val; break; case 57: s.q57 = val; break; case 58: s.q58 = val; break; case 59: s.q59 = val; break;
                case 60: s.q60 = val; break; case 61: s.q61 = val; break; case 62: s.q62 = val; break; default: s.q63 = val; break;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void PushBack(ref State s, uint pkt)
        {
            int cnt = PktCount(pkt);
            if (cnt <= 0) return;
            // 150 発ヒューズ以降は発射不能なので末尾追加を枝刈り
            if (s.turnShotsFired + s.curRem + s.qShots >= HardShotFusePerTurn) return;

            if (s.qCount >= RingCap)
            {
                // 万一リング満杯時は同一属性・同一発生源の末尾パケットに合流
                int lastIdx = (s.qHead + s.qCount - 1) & RingMask;
                uint last = GetSlot(in s, lastIdx);
                byte ptag = PktTag(pkt);
                if (PktTag(last) == ptag && PktBp(last) == PktBp(pkt) && PktAux(last) == PktAux(pkt)
                    && PktSrc(last) == PktSrc(pkt) && ptag != PktSpend && ptag != PktHeavy)
                {
                    int merged = Math.Min(MaxPktCount, PktCount(last) + cnt);
                    int added = merged - PktCount(last);
                    if (added > 0)
                    {
                        SetSlot(ref s, lastIdx, MakePkt(PktTag(last), merged, PktBp(last), PktAux(last), PktSrc(last), PktNewLap(last)));
                        s.qShots += added;
                    }
                }
                return;
            }

            int tail = (s.qHead + s.qCount) & RingMask;
            SetSlot(ref s, tail, pkt);
            s.qCount++;
            s.qShots += cnt;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void PushFront(ref State s, uint pkt)
        {
            int cnt = PktCount(pkt);
            if (cnt <= 0) return;
            if (s.qCount >= RingCap)
            {
                // 満杯時は 150 発ヒューズ外の最末尾 1 スロットを落として先頭枠を空ける
                int dropIdx = (s.qHead + s.qCount - 1) & RingMask;
                uint dropped = GetSlot(in s, dropIdx);
                s.qShots = Math.Max(0, s.qShots - PktCount(dropped));
                s.qCount--;
            }
            s.qHead = (s.qHead - 1) & RingMask;
            SetSlot(ref s, s.qHead, pkt);
            s.qCount++;
            s.qShots += cnt;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static uint PopFront(ref State s)
        {
            if (s.qCount <= 0) return 0u;
            uint pkt = GetSlot(in s, s.qHead);
            SetSlot(ref s, s.qHead, 0u);
            s.qHead = (s.qHead + 1) & RingMask;
            s.qCount--;
            s.qShots = Math.Max(0, s.qShots - PktCount(pkt));
            return pkt;
        }

        // ============================================================
        //  純スカラ式 (武器連動基礎威力・上限・攻城の巨砲 +2・成長値・防御適用・1 発威力)
        // ============================================================

        /// <summary>矢の基礎威力 = <c>max(1, weaponAtk + offset)</c>。</summary>
        public static int ArrowBase(in State s, int offset) => Math.Max(1, s.weaponAtk + offset);

        /// <summary>#18 〈轟きの鉄球〉重砲撃の基礎威力 = <c>32 + weaponAtk × 2 + 消費【装填】× 20</c>。</summary>
        public static int IronBallHeavyBase(in State s, int consumed)
            => Math.Max(1, IronBallFlatBase + Math.Max(0, s.weaponAtk) * IronBallAtkMul + consumed * IronBallPerAmmo);

        /// <summary>#24 〈二連の臼砲〉自力重砲撃の基礎威力 = <c>24 + weaponAtk × 2 + 消費【装填】× 18</c>。</summary>
        public static int TwinMortarHeavyBase(in State s, int consumed)
            => Math.Max(1, TwinMortarSelfFlatBase + Math.Max(0, s.weaponAtk) * TwinMortarSelfAtkMul + consumed * TwinMortarSelfPerAmmo);

        /// <summary>#24 〈二連の臼砲〉徹甲弾の基礎威力 = <c>16 + weaponAtk</c>。</summary>
        public static int TwinMortarShellBase(in State s)
            => Math.Max(1, TwinMortarShellFlat + Math.Max(0, s.weaponAtk));

        /// <summary>#20 〈導火の火皿〉焼夷散弾の基礎威力 = <c>6 + weaponAtk</c>。</summary>
        public static int FlashPanShellBase(in State s)
            => Math.Max(1, FlashPanFlat + Math.Max(0, s.weaponAtk));

        /// <summary>#25 〈残響の音叉〉ターン開始時の残響矢発射数 (<c>prevTurnDamage &lt; 40</c> なら 0、それ以外は <c>min(5, prevTurnDamage / 60 + 1)</c>)。</summary>
        public static int TuningForkShotsFor(int prevTurnDamage)
            => prevTurnDamage < TuningForkDamageNeed ? 0 : Math.Min(TuningForkMaxShots, prevTurnDamage / TuningForkStep + 1);

        /// <summary>【装填】の上限 (既定 12・〈攻城の巨砲〉所持時 24)。</summary>
        public static int AmmoCap(SupportItems items) => Has(items, SupportItems.SiegeCannon) ? GiantCap : DefaultCap;

        /// <summary>〈攻城の巨砲〉(案C) の【装填】獲得加算: 一度に 2 以上の【装填】を得るとき、その獲得量 +2 (1 獲得は不変)。</summary>
        public static int ScaleAmmoGain(int rawAmount)
            => rawAmount <= 0 ? 0 : (rawAmount >= SiegeAmmoBonusMinRaw ? rawAmount + SiegeAmmoBonusAdd : rawAmount);

        /// <summary>〈進軍の角笛〉の基礎威力ボーナス (+1 / 4 着弾換算、上限 +8)。</summary>
        public static int BugleFlat(in State s)
            => Has(s.items, SupportItems.Bugle) ? Math.Min(BugleFlatMax, (s.weightedLandedBattle / BugleEvery) * BugleFlatAdd) : 0;

        /// <summary>〈観測手の単眼鏡〉の戦闘中【援護】与ダメージ +% (+4% / 5 着弾、上限 +32%)。</summary>
        public static int CombatPct(in State s)
            => Has(s.items, SupportItems.Monocle) ? Math.Min(MonoclePctMax, (s.landedBattle / MonocleEvery) * MonoclePctAdd) : 0;

        /// <summary>〈連射の銀杯〉のこのターンの【援護】与ダメージ +% (+1.5% / 1 着弾 = ⌊landedTurn × 3 / 2⌋、上限 +90%)。</summary>
        public static int TurnPct(in State s)
            => Has(s.items, SupportItems.Chalice) ? Math.Min(ChalicePctMax, (s.landedTurn * ChalicePctNum) / ChalicePctDen) : 0;

        /// <summary>〈総攻撃の軍配〉の与ダメージ +% (+8% / 12 着弾換算、上限 +40%)。 通常攻撃と【援護】の両方に乗る。</summary>
        public static int MarshalPct(in State s)
            => Has(s.items, SupportItems.WarFan) ? Math.Min(WarFanPctMax, (s.weightedLandedBattle / WarFanEvery) * WarFanPctAdd) : 0;

        /// <summary>〈制圧の煙幕弾〉の敵直接攻撃カット率 (%・通常 15 / 大技ターン 25)。</summary>
        public static int SmokeCutPctFor(bool heavyTurn) => heavyTurn ? SmokeHeavyCutPct : SmokeCutPct;

        /// <summary>〈風切りの矢羽根〉がこのターン作動済みか (このターンの基礎威力 +2 が有効)。</summary>
        public static bool FletchingBonusActive(in State s)
            => Has(s.items, SupportItems.Fletching) && s.fletchingActiveTurn;

        /// <summary>実効敵防御無視率 (%)。 〈観測手の単眼鏡〉所持で +25% (基本 50% → 75%、最大 100%)。</summary>
        public static int EffectivePenPct(SupportItems items, int penPct)
            => Math.Min(100, Math.Max(0, penPct) + (Has(items, SupportItems.Monocle) ? MonoclePenAddPct : 0));

        /// <summary>【援護】1 発の敵防御適用前ダメージ (単一 % 加算プール)。</summary>
        public static int CalcShotDamage(in State s, int basePower, SupportShotKind kind, int ammoConsumed, int aimPctForHeavy)
            => CalcShotDamageInternal(in s, basePower, kind, ammoConsumed, aimPctForHeavy, inFlightLanding: false, isPrimaryOrEcho: kind == SupportShotKind.Arrow);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int CalcShotDamageInternal(
            in State s, int basePower, SupportShotKind kind, int ammoConsumed, int aimPctForHeavy,
            bool inFlightLanding, bool isPrimaryOrEcho)
        {
            if (basePower <= 0) return 0;

            int lTurn = s.landedTurn + (inFlightLanding ? 1 : 0);
            int lBattle = s.landedBattle + (inFlightLanding ? 1 : 0);
            int lWeight = s.weightedLandedBattle + (inFlightLanding ? 1 : 0);

            int bugle = Has(s.items, SupportItems.Bugle) ? Math.Min(BugleFlatMax, (lWeight / BugleEvery) * BugleFlatAdd) : 0;
            bool fletch = Has(s.items, SupportItems.Fletching) && s.turn > 0
                       && (s.fletchingActiveTurn || (inFlightLanding && kind == SupportShotKind.Arrow && isPrimaryOrEcho && s.windProgress + 1 >= FletchingLandingsNeed));

            int flat = (kind == SupportShotKind.HeavyCannon ? bugle * BugleHeavyMul : bugle)
                     + s.sparkFlat
                     + (fletch ? FletchingFlatAdd : 0);
            long d = basePower + flat;
            if (d <= 0) return 0;

            int cpct = Has(s.items, SupportItems.Monocle) ? Math.Min(MonoclePctMax, (lBattle / MonocleEvery) * MonoclePctAdd) : 0;
            int tpct = Has(s.items, SupportItems.Chalice) ? Math.Min(ChalicePctMax, (lTurn * ChalicePctNum) / ChalicePctDen) : 0;
            int mpct = Has(s.items, SupportItems.WarFan) ? Math.Min(WarFanPctMax, (lWeight / WarFanEvery) * WarFanPctAdd) : 0;
            int dmgPct = cpct + tpct + mpct + s.gatePct + (kind == SupportShotKind.HeavyCannon ? aimPctForHeavy : 0);
            if (dmgPct > 0) d = d * (100 + dmgPct) / 100;

            if (kind == SupportShotKind.HeavyCannon && Has(s.items, SupportItems.SiegeCannon) && ammoConsumed >= SiegeHeavyAmmoNeed)
                d = d * SiegeHeavyMulPct / 100;

            return (int)Math.Min(int.MaxValue, d);
        }

        /// <summary>【援護】のダメージを敵の防御に通す (割合無視の残存防御から武器固有の貫通 <paramref name="weaponPen"/> をさらに減算する)。</summary>
        public static int VsDefense(int rawDamage, int enemyDefense, SupportItems items, int penPct, int weaponPen = 0)
        {
            if (rawDamage <= 0) return 0;
            int effPen = EffectivePenPct(items, penPct);
            if (effPen >= 100 || enemyDefense <= 0) return rawDamage;
            int effDef = enemyDefense - enemyDefense * effPen / 100 - Math.Max(0, weaponPen);
            return effDef <= 0 ? rawDamage : DefenseFormula.Apply(rawDamage, effDef);
        }

        // ============================================================
        //  ターン開始・終了と【装填】・発射パケット操作
        // ============================================================

        /// <summary>新しいターンの開始時にターン内カウンタをリセットし、前ターンの援護与ダメを確定させる (中継ゲージ・パケット連番は戦闘中持続)。</summary>
        public static void BeginTurn(ref State s, int newTurn)
        {
            if (s.turn > 0) s.prevTurnDamage = s.turnDamage;
            s.turn = newTurn;
            s.turnShotsFired = 0;
            s.landedTurn = 0;
            s.heavyLandedTurn = 0;
            s.turnDamage = 0;
            s.overflowUsedTurn = 0;
            s.arrowSlitBlockTurn = 0;
            s.metronomeUsedTurn = 0;
            s.reignitionsTurn = 0;
            s.reignitedTurn = false;
            s.flashPanUsedTurn = false;
            s.twinMortarSelfFiredTurn = false;
            s.mortarPanFollowUsedTurn = false;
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

        /// <summary>保留中の発射リングバッファをクリアする (150 発ヒューズ・敵撃破・形態変化時の即時停止)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void ClearPending(ref State s)
        {
            while (s.qCount > 0)
            {
                SetSlot(ref s, s.qHead, 0u);
                s.qHead = (s.qHead + 1) & RingMask;
                s.qCount--;
            }
            s.qHead = 0;
            s.qCount = 0;
            s.qShots = 0;
            s.curPkt = 0u;
            s.curPktId = 0;
            s.curRem = 0;
            s.curChaliceRefunds = 0;
        }

        /// <summary>〈総攻撃の軍配〉: エリート・ボス戦の開始時に【装填】を上限まで満たす (獲得加算や余剰射撃・無尽再点火は起こさない)。</summary>
        public static void FillAmmoToCap(ref State s)
        {
            int cap = AmmoCap(s.items);
            if (s.ammo < cap) s.ammo = cap;
        }

        /// <summary>【装填】を <paramref name="rawAmount"/> 獲得し、上限を超えた余剰分 (1 ターン最大 4 発) と〈無尽の矢筒〉再点火を非再帰キューへ積む。
        /// <list type="number">
        /// <item>〈攻城の巨砲〉(案C): 元の <paramref name="rawAmount"/> が 2 以上なら +2 (〈火薬の革袋〉より先に判定)。</item>
        /// <item>〈火薬の革袋〉: <paramref name="fromOtherRelic"/> が false の通常獲得に対し、各ターン最初の 1 回だけ +1。</item>
        /// <item>上限超過分: 1 ターン最大 4 発まで余剰射撃 (<see cref="PktOvf"/>) をキュー末尾へ追加し、超過分は上限でクランプ消滅。</item>
        /// <item>〈無尽の矢筒〉: ターン中 (<c>turn &gt; 0</c>) に他の秘宝の効果 (<paramref name="fromOtherRelic"/> == true) で【装填】を得たとき、【装填】3 以上なら 3 消費して乱れ矢 5 発 (<see cref="PktSpend"/>) をキュー末尾へ追加。</item>
        /// </list>
        /// 戻り値 = 加算補正後の総獲得量 (余剰分を含む)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int EnqueueGainAmmo(ref State s, int rawAmount, bool fromOtherRelic = false)
        {
            if (rawAmount <= 0) return 0;
            int n = rawAmount;
            if (Has(s.items, SupportItems.SiegeCannon) && rawAmount >= SiegeAmmoBonusMinRaw)
                n += SiegeAmmoBonusAdd;
            if (!fromOtherRelic && Has(s.items, SupportItems.PowderPouch) && s.turn > 0 && !s.pouchFirstUsedTurn)
            {
                n += PouchFirstBonus;
                s.pouchFirstUsedTurn = true;
            }

            int cap = AmmoCap(s.items);
            int total = s.ammo + n;
            if (total > cap)
            {
                s.ammo = cap;
                int ov = Math.Min(total - cap, Math.Max(0, OverflowMaxPerTurn - s.overflowUsedTurn));
                s.overflowUsedTurn += ov;
                if (ov > 0)
                    PushBack(ref s, MakePkt(PktOvf, ov, ArrowBase(in s, OverflowOffset), OverflowArrowPenPct, SrcNone));
            }
            else
            {
                s.ammo = total;
            }

            if (fromOtherRelic && s.turn > 0 && Has(s.items, SupportItems.BottomlessQuiver)
                && s.ammo >= BottomlessAmmoCost && s.turnShotsFired < HardShotFusePerTurn)
            {
                s.ammo -= BottomlessAmmoCost;
                PushBack(ref s, MakePkt(PktSpend, BottomlessShots, ArrowBase(in s, BottomlessOffset), BottomlessPenPct, SrcBottomlessQuiver, isNewLap: true));
            }
            return n;
        }

        /// <summary>B/S 直接誘発などの基本射撃 (<see cref="PktTrig"/>・装填非消費) をキュー末尾に積む。</summary>
        public static void EnqueueArrows(ref State s, int count, int basePower, int penPct, byte sourceId = SrcNone)
        {
            if (count <= 0 || basePower <= 0) return;
            while (count > 0)
            {
                int chunk = count > MaxPktCount ? MaxPktCount : count;
                PushBack(ref s, MakePkt(PktTrig, chunk, basePower, penPct, sourceId));
                count -= chunk;
            }
        }

        /// <summary>【装填】を消費して発射する援護矢 (<see cref="PktSpend"/>: 〈斉射のメトロノーム〉〈無尽の矢筒〉〈号令の一矢〉) をキュー末尾に積む。</summary>
        public static void EnqueueSpendArrows(ref State s, int count, int basePower, int penPct, bool isNewLap = false, byte sourceId = SrcNone)
        {
            if (count <= 0 || basePower <= 0) return;
            bool lap = isNewLap;
            while (count > 0)
            {
                int chunk = count > MaxPktCount ? MaxPktCount : count;
                PushBack(ref s, MakePkt(PktSpend, chunk, basePower, penPct, sourceId, lap));
                lap = false;
                count -= chunk;
            }
        }

        /// <summary>#2 〈腰だめの矢筒〉: 各ターン最初の攻撃カード命中時に援護矢 1 発 (消費前の【装填】6 以上なら 2 発) をキュー末尾に積む。 戻り値 = 発射予約数 (不発なら 0)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int TryEnqueueHipQuiverOnAttackHit(ref State s)
        {
            if (!Has(s.items, SupportItems.HipQuiver) || s.hipQuiverUsedTurn) return 0;
            s.hipQuiverUsedTurn = true;
            int shots = s.ammo >= HipQuiverExtraAmmoAt ? HipQuiverShotsHigh : HipQuiverShotsLow;
            EnqueueArrows(ref s, shots, ArrowBase(in s, HipQuiverOffset), HipQuiverPenPct, SrcHipQuiver);
            return shots;
        }

        /// <summary>#18 〈轟きの鉄球〉: 全【装填】4 以上を消費して重砲撃 1 発 (<see cref="PktHeavy"/>) をキュー末尾に積む。 戻り値 = 消費した【装填】(不発なら 0)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int TryEnqueueHeavyCannon(ref State s, out int blockBonus)
        {
            blockBonus = 0;
            if (!Has(s.items, SupportItems.IronBall) || s.ironBallUsedTurn || s.ammo < IronBallMinAmmo) return 0;
            int consumed = s.ammo;
            s.ammo = 0;
            s.ironBallUsedTurn = true;
            s.heavyFiredTurn = true;
            blockBonus = IronBallBlock;
            PushBack(ref s, MakePkt(PktHeavy, 1, IronBallHeavyBase(in s, consumed), consumed, SrcIronBall));
            return consumed;
        }

        /// <summary>#24 〈二連の臼砲〉自力重砲発射口: このターンまだ重砲撃を発射していない状態で攻撃カードが命中したとき、
        /// 【装填】6 以上 (〈攻城の巨砲〉所持かつ装填 10 以上なら 10) を消費して重砲撃 1 発 (<see cref="PktHeavy"/>) をキュー末尾に積む。 戻り値 = 消費した【装填】(不発なら 0)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int TryEnqueueTwinMortarSelfHeavy(ref State s)
        {
            if (!Has(s.items, SupportItems.TwinMortar) || s.heavyFiredTurn || s.twinMortarSelfFiredTurn || s.ammo < TwinMortarSelfMinAmmo)
                return 0;
            int consumed = (Has(s.items, SupportItems.SiegeCannon) && s.ammo >= SiegeHeavyAmmoNeed)
                ? SiegeHeavyAmmoNeed
                : TwinMortarSelfMinAmmo;
            s.ammo -= consumed;
            s.twinMortarSelfFiredTurn = true;
            s.heavyFiredTurn = true;
            PushBack(ref s, MakePkt(PktHeavy, 1, TwinMortarHeavyBase(in s, consumed), consumed, SrcTwinMortar));
            return consumed;
        }

        /// <summary>#20 〈導火の火皿〉自力発射口: このターン重砲撃を発射していない状態で攻撃カードが命中したとき、
        /// 【装填】4 以上あれば 4 消費して焼夷散弾 3 発 (<see cref="PktPan"/>) をキュー末尾に積む。 戻り値 = 消費した【装填】(不発なら 0)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int TryEnqueueFlashPanSelf(ref State s, out int bossGaugeBonus)
        {
            bossGaugeBonus = 0;
            if (!Has(s.items, SupportItems.FlashPan) || s.heavyFiredTurn || s.flashPanUsedTurn || s.ammo < FlashPanSelfAmmoCost)
                return 0;
            s.ammo -= FlashPanSelfAmmoCost;
            s.flashPanUsedTurn = true;
            bossGaugeBonus = FlashPanBossGauge;
            PushBack(ref s, MakePkt(PktPan, FlashPanShots, FlashPanShellBase(in s), FlashPanPenPct, SrcFlashPan));
            return FlashPanSelfAmmoCost;
        }

        /// <summary>#25 〈残響の音叉〉: 前ターンの【援護】合計与ダメージに応じて残響矢 1〜5 発 (<see cref="PktEcho"/>・防御完全無視) をキュー末尾に積む。 戻り値 = 発射予約数。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int EnqueueTuningForkEcho(ref State s)
        {
            int shots = TuningForkShotsFor(s.prevTurnDamage);
            if (shots <= 0) return 0;
            PushBack(ref s, MakePkt(PktEcho, shots, ArrowBase(in s, TuningForkOffset), TuningForkPenPct, SrcTuningFork));
            return shots;
        }

        // ============================================================
        //  非再帰 1 発ステップ実行 (TryPopNextShot → CompleteShotLanding)
        // ============================================================

        /// <summary>キューから次の 1 発を取り出し、発射時効果 (<see cref="StepEffects"/>) を進める。
        /// 1 ターン 150 発のハードヒューズに達していたらキューを破棄して false を返す。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool TryPopNextShot(ref State s, out Shot shot, ref StepEffects fx)
        {
            shot = default;
            if (s.turnShotsFired >= HardShotFusePerTurn)
            {
                ClearPending(ref s);
                return false;
            }

            bool isNewPacket = false;
            if (s.curRem <= 0)
            {
                s.curChaliceRefunds = 0;
                if (s.qCount <= 0)
                {
                    s.curPkt = 0u;
                    s.curPktId = 0;
                    return false;
                }
                s.curPkt = PopFront(ref s);
                int rem = PktCount(s.curPkt);
                if (rem <= 0)
                {
                    s.curPkt = 0u;
                    s.curPktId = 0;
                    return false;
                }
                s.nextPktSeq = (ushort)(s.nextPktSeq == ushort.MaxValue ? 1 : s.nextPktSeq + 1);
                s.curPktId = s.nextPktSeq;
                s.curRem = Math.Min(rem, HardShotFusePerTurn - s.turnShotsFired);
                isNewPacket = true;

                if (PktNewLap(s.curPkt))
                {
                    s.reignitedTurn = true;
                    s.reignitionsTurn++;
                }

                // #16 双射の合わせ鏡: 【装填】消費援護矢パケット (PktSpend のみ・重砲撃 PktHeavy は対象外) の発射開始ごとに鏡矢 1 発を直後に追撃予約
                if (IsSpendTag(PktTag(s.curPkt)) && Has(s.items, SupportItems.TwinMirror))
                {
                    PushFront(ref s, MakePkt(PktMirror, TwinMirrorShots, ArrowBase(in s, TwinMirrorOffset), TwinMirrorPenPct, SrcTwinMirror));
                }
            }

            s.curRem--;
            byte tag = PktTag(s.curPkt);
            int bp = PktBp(s.curPkt);
            int aux = PktAux(s.curPkt);
            byte src = PktSrc(s.curPkt);

            shot.pktTag = tag;
            shot.sourceId = src;
            shot.packetId = s.curPktId;
            shot.isPrimaryOrEcho = IsPrimaryOrEchoTag(tag);
            shot.isNewLapStart = isNewPacket && PktNewLap(s.curPkt);

            if (tag == PktHeavy)
            {
                shot.kind = SupportShotKind.HeavyCannon;
                shot.basePower = bp;
                shot.penPct = IronBallPenPct;
                shot.ammoConsumed = aux;
                shot.isSecondary = false;
            }
            else if (tag == PktPan || tag == PktMortar)
            {
                shot.kind = SupportShotKind.Aftershock;
                shot.basePower = bp;
                shot.penPct = aux;
                shot.isSecondary = true;
            }
            else
            {
                shot.kind = SupportShotKind.Arrow;
                shot.basePower = bp;
                shot.penPct = aux;
                shot.isSecondary = tag == PktMirror || tag == PktWind || tag == PktSheaf || tag == PktEcho;
                shot.piercedShield = tag == PktWind;
            }

            s.turnShotsFired++;
            s.battleShotsFired++;
            shot.isInfiniteLoop = s.reignitedTurn || s.turnShotsFired >= 25;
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
                shot.damage = CalcShotDamageInternal(
                    in s, shot.basePower, shot.kind, shot.ammoConsumed, usedAim,
                    inFlightLanding: true, isPrimaryOrEcho: shot.isPrimaryOrEcho);
                shot.landed = VsDefense(shot.damage, s.enemyDefense, s.items, shot.penPct, s.weaponPen);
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

            return true;
        }

        /// <summary>1 発の着弾を確定させ、着弾数・分岐A 矢中継ゲージ・分岐B 砲撃連鎖・銀杯還流予約を進める。
        /// <paramref name="effectiveDamage"/> は敵防御および実戦の共通最終口を通った後の実効ダメージ (純シミュでは <c>shot.landed</c>)。
        /// <paramref name="targetAlive"/> が true かつ現在パケットの最終発射 (<c>curRem == 0</c>) を終えた直後に〈連射の銀杯〉の還流を実行する。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void CompleteShotLanding(ref State s, in Shot shot, int effectiveDamage, ref StepEffects fx, bool targetAlive = true)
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

            // #14 制圧の煙幕弾: 1 ターンに 3 着弾以上 (または重砲撃 1 着弾) で敵直接攻撃 −15% / 大技 −25% (1 ターン 1 回)
            if (Has(s.items, SupportItems.SmokeBomb) && s.turn > 0 && !s.smokeUsedTurn
                && (s.landedTurn >= SmokeLandingsNeed || s.heavyLandedTurn >= 1))
            {
                s.smokeUsedTurn = true;
                fx.smokeTriggered = true;
            }

            // ── 分岐A (矢軸) 一方向中継パイプライン: 追加派生以外の援護矢 (Arrow && isPrimaryOrEcho) のみが進める ──
            if (shot.kind == SupportShotKind.Arrow && shot.isPrimaryOrEcho)
            {
                // #17 風切りの矢羽根: 追加派生以外の援護矢 5 着弾ごとに敵シールド貫通の風矢 2 発 (各ターン初回作動時に基礎+2・次T手札+1)
                if (Has(s.items, SupportItems.Fletching))
                {
                    s.windProgress++;
                    if (s.windProgress >= FletchingLandingsNeed)
                    {
                        s.windProgress -= FletchingLandingsNeed;
                        PushBack(ref s, MakePkt(PktWind, FletchingShots, ArrowBase(in s, FletchingOffset), FletchingPenPct, SrcFletching));
                        if (s.turn > 0 && !s.fletchingActiveTurn)
                        {
                            s.fletchingActiveTurn = true;
                            fx.extraDrawNext += FletchingDraw;
                        }
                    }
                }

                // #13 予備の矢束: 追加派生以外の援護矢の累計 75 ダメージごとに追撃矢 1 発 (各ターン初回作動時に混乱+1・次T手札+1)
                if (Has(s.items, SupportItems.SpareSheaf))
                {
                    s.sheafDmgProgress += dmg;
                    while (s.sheafDmgProgress >= SpareSheafDamageNeed)
                    {
                        s.sheafDmgProgress -= SpareSheafDamageNeed;
                        PushBack(ref s, MakePkt(PktSheaf, SpareSheafShots, ArrowBase(in s, SpareSheafOffset), SpareSheafPenPct, SrcSpareSheaf));
                        if (s.turn > 0 && !s.spareSheafUsedTurn)
                        {
                            s.spareSheafUsedTurn = true;
                            fx.bossGaugeAdd += SpareSheafBossGauge;
                            fx.extraDrawNext += SpareSheafDraw;
                        }
                    }
                }
            }

            // ── 分岐B (砲弾軸) 専用連鎖パイプライン: 重砲撃・焼夷散弾からのみ誘発 (矢のダメージからは一切誘発しない) ──
            if (shot.kind == SupportShotKind.HeavyCannon)
            {
                // #24 二連の臼砲 ① 重砲追撃: 重砲撃着弾時に徹甲弾 2 発
                if (Has(s.items, SupportItems.TwinMortar))
                {
                    PushBack(ref s, MakePkt(PktMortar, TwinMortarHeavyFollowShots, TwinMortarShellBase(in s), TwinMortarPenPct, SrcTwinMortar));
                }
                // #20 導火の火皿 ① 重砲連鎖: 重砲撃着弾時に焼夷散弾 3 発 + 混乱 +2 (1 ターン 1 回)
                if (Has(s.items, SupportItems.FlashPan) && !s.flashPanUsedTurn)
                {
                    s.flashPanUsedTurn = true;
                    fx.bossGaugeAdd += FlashPanBossGauge;
                    PushBack(ref s, MakePkt(PktPan, FlashPanShots, FlashPanShellBase(in s), FlashPanPenPct, SrcFlashPan));
                }
            }
            else if (shot.pktTag == PktPan && s.curRem <= 0)
            {
                // #24 二連の臼砲 ① 散弾追撃: 焼夷散弾パケットの最終弾が着弾したとき、徹甲弾 1 発 (1 ターン 1 回)
                if (Has(s.items, SupportItems.TwinMortar) && !s.mortarPanFollowUsedTurn)
                {
                    s.mortarPanFollowUsedTurn = true;
                    PushBack(ref s, MakePkt(PktMortar, TwinMortarPanFollowShots, TwinMortarShellBase(in s), TwinMortarPenPct, SrcTwinMortar));
                }
            }

            // #21 連射の銀杯: 7 着弾ごとに還流予約を積み、現在パケットの全発射完了直後 (curRem == 0) に一括還流
            if (Has(s.items, SupportItems.Chalice))
            {
                s.chaliceProgress++;
                if (s.chaliceProgress >= ChaliceEvery)
                {
                    s.chaliceProgress -= ChaliceEvery;
                    s.curChaliceRefunds++;
                }
            }

            if (s.curRem <= 0)
            {
                int refunds = s.curChaliceRefunds;
                s.curChaliceRefunds = 0;
                if (refunds > 0 && targetAlive && s.turnShotsFired < HardShotFusePerTurn)
                {
                    for (int k = 0; k < refunds; k++)
                    {
                        if (s.turnShotsFired >= HardShotFusePerTurn) break;
                        EnqueueGainAmmo(ref s, ChaliceAmmoGain, fromOtherRelic: true);
                    }
                }
            }
        }

        /// <summary>純粋計算 (テスト・画面予告・BOT・GPU シミュ用): 保留中の全射撃を最後まで解決する。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static StepEffects DrainPure(ref State s, ref int simEnemyHp)
        {
            var fx = default(StepEffects);
            while (simEnemyHp > 0 && TryPopNextShot(ref s, out var shot, ref fx))
            {
                simEnemyHp = Math.Max(0, simEnemyHp - shot.landed);
                CompleteShotLanding(ref s, in shot, shot.landed, ref fx, targetAlive: simEnemyHp > 0);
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
        //  カード発動・配線フェーズ・ターン開始/終了の一括規則 (本体と Forecast で完全共有)
        // ============================================================

        /// <summary>カード 1 枚の通常発動に対する【装填】・専用カード効果・〈斉射のメトロノーム〉の予約と解決を行う。
        /// ※【再起動】では呼ばず、〈残響〉等の倍化 (<paramref name="times"/>) も装填台・号令の一矢には適用しない (常に 1 回固定)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void QueueCardActivation(ref State s, string baseId, bool upgraded, int sum, int times, ref int simEnemyHp, ref StepEffects totalFx)
        {
            if (simEnemyHp <= 0 || s.turnShotsFired >= HardShotFusePerTurn) return;

            // 1. 援護の秘宝を 1 つ以上持つ間、カード 1 枚通常発動につき【装填】+1
            if (s.items != SupportItems.None)
            {
                EnqueueGainAmmo(ref s, 1, fromOtherRelic: false);
                var fx0 = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx0);
                if (simEnemyHp <= 0) return;
            }

            // 2. 専用カード自身の装填・援護射撃効果 (常に 1 回固定・supportDoubler 非適用)
            if (baseId == TerminalIds.ReloadStand)
            {
                int halfUp = (sum + 1) / 2;
                int gain = upgraded ? Math.Min(ReloadStandMaxUp, halfUp + ReloadStandUpBonus) : Math.Min(ReloadStandMax, halfUp);
                EnqueueGainAmmo(ref s, gain, fromOtherRelic: false);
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
                    int bp = ArrowBase(in s, upgraded ? CommandArrowUpOffset : CommandArrowOffset);
                    EnqueueSpendArrows(ref s, shots, bp, CommandArrowPenPct, isNewLap: false, sourceId: SrcCommandArrow);
                    var fx2 = DrainPure(ref s, ref simEnemyHp);
                    totalFx.Merge(in fx2);
                    if (simEnemyHp <= 0) return;
                }
            }

            // 3. #15 斉射のメトロノーム (1 ターン最大 3 回・1 消費で速射矢 3 発)
            QueueMetronomeOnCard(ref s);
            var fx3 = DrainPure(ref s, ref simEnemyHp);
            totalFx.Merge(in fx3);
        }

        /// <summary>カード 1 枚通常発動時の〈斉射のメトロノーム〉予約 (実戦の CombatManager からも直接呼べる)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void QueueMetronomeOnCard(ref State s)
        {
            if (!Has(s.items, SupportItems.Metronome) || s.ammo < MetronomeAmmoCost || s.metronomeUsedTurn >= MetronomeMaxTurn)
                return;
            s.ammo -= MetronomeAmmoCost;
            s.metronomeUsedTurn++;
            EnqueueSpendArrows(ref s, MetronomeShots, ArrowBase(in s, MetronomeOffset), MetronomePenPct, isNewLap: false, sourceId: SrcMetronome);
        }

        /// <summary>戦闘開始時の純粋遷移 (#1 先陣の狼煙 → #8 鉄鋲の肩盾 → #9 斥候の歩測器 → #10 進軍の角笛 → #13 予備の矢束 → 武器固有 defense 開幕装填 → 整備盤 SparkRole → 挑戦カード 補給線 → 最後に #26 総攻撃の軍配)。</summary>
        public static StepEffects BattleStartPure(
            ref State s, bool isEliteOrBoss, int stepsSinceBattle, int sparkOpeningAmmo, int cardStartAmmo, ref int simEnemyHp, bool hasSupportLoadout = false)
        {
            var totalFx = default(StepEffects);
            if (Has(s.items, SupportItems.Beacon))
            {
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, ArrowBase(in s, BeaconOffset), BeaconPenPct, SrcBeacon);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                EnqueueGainAmmo(ref s, BeaconAmmo, fromOtherRelic: true);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (Has(s.items, SupportItems.RivetPauldron))
            {
                totalFx.blockAdd += PauldronStartBlock;
                EnqueueGainAmmo(ref s, PauldronStartAmmo, fromOtherRelic: true);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (Has(s.items, SupportItems.Pedometer))
            {
                int st = Math.Min(PedometerMaxSteps, Math.Max(0, stepsSinceBattle));
                if (st > 0)
                {
                    if (simEnemyHp > 0)
                    {
                        EnqueueArrows(ref s, st, ArrowBase(in s, PedometerOffset), PedometerPenPct, SrcPedometer);
                        var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                    }
                    EnqueueGainAmmo(ref s, st, fromOtherRelic: true);
                    if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
                }
            }
            if (Has(s.items, SupportItems.Bugle))
            {
                EnqueueGainAmmo(ref s, BugleStartAmmo, fromOtherRelic: true);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (Has(s.items, SupportItems.SpareSheaf) && simEnemyHp > 0)
            {
                EnqueueArrows(ref s, 1, ArrowBase(in s, SpareSheafOffset), SpareSheafPenPct, SrcSpareSheaf);
                var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
            }

            bool effLoadout = HasSupportLoadout(in s, hasSupportLoadout, sparkOpeningAmmo, cardStartAmmo);
            if (effLoadout && s.weaponDef > 0)
            {
                EnqueueGainAmmo(ref s, s.weaponDef, fromOtherRelic: false);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (sparkOpeningAmmo > 0)
            {
                EnqueueGainAmmo(ref s, sparkOpeningAmmo, fromOtherRelic: false);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (cardStartAmmo > 0)
            {
                EnqueueGainAmmo(ref s, cardStartAmmo, fromOtherRelic: false);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (isEliteOrBoss && Has(s.items, SupportItems.WarFan))
                FillAmmoToCap(ref s);
            return totalFx;
        }

        /// <summary><see cref="BattleStartPure"/> の同義エイリアス。</summary>
        public static StepEffects ApplyBattleStartPure(
            ref State s, bool isEliteOrBoss, int stepsSinceBattle, int sparkOpeningAmmo, int cardStartAmmo, ref int simEnemyHp, bool hasSupportLoadout = false)
            => BattleStartPure(ref s, isEliteOrBoss, stepsSinceBattle, sparkOpeningAmmo, cardStartAmmo, ref simEnemyHp, hasSupportLoadout);

        /// <summary>ターン開始時の純粋遷移 (カウンタ更新 → #22 無尽の矢筒 +1 → #25 残響の音叉 残響矢 → 5 層〈門〉号令の毎T【装填】)。</summary>
        public static StepEffects TurnStartPure(ref State s, int newTurn, int gateTurnAmmo, ref int simEnemyHp)
        {
            BeginTurn(ref s, newTurn);
            var totalFx = default(StepEffects);
            if (Has(s.items, SupportItems.BottomlessQuiver))
            {
                EnqueueGainAmmo(ref s, BottomlessTurnStartAmmo, fromOtherRelic: false);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            if (simEnemyHp > 0 && Has(s.items, SupportItems.TuningFork) && s.prevTurnDamage >= TuningForkDamageNeed)
            {
                EnqueueTuningForkEcho(ref s);
                var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
            }
            if (gateTurnAmmo > 0)
            {
                EnqueueGainAmmo(ref s, gateTurnAmmo, fromOtherRelic: false);
                if (simEnemyHp > 0) { var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx); } else ClearPending(ref s);
            }
            return totalFx;
        }

        /// <summary>配線確定後の条件達成秘宝 (#3 見張りの短弓・#4 合図の木札・#5 追撃の弾帯・#6 撃鉄の尾錠・#7 火薬の革袋) を純粋解決する。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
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
                    EnqueueArrows(ref s, SignalTagShots, ArrowBase(in s, SignalTagOffset), SignalTagPenPct, SrcSignalTag);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
                EnqueueGainAmmo(ref s, SignalTagAmmo, fromOtherRelic: true);
                var fxA = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fxA);
                if (simEnemyHp <= 0) return;
            }
            // #5 追撃の弾帯: 攻撃のカードを 2 枚以上発動
            if (Has(s.items, SupportItems.Bandolier) && !s.bandolierUsedTurn && attackCardActivations >= BandolierAttackCardsNeed)
            {
                s.bandolierUsedTurn = true;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, ArrowBase(in s, BandolierOffset), BandolierPenPct, SrcBandolier);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
                EnqueueGainAmmo(ref s, BandolierAmmo, fromOtherRelic: true);
                var fxA = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fxA);
                if (simEnemyHp <= 0) return;
            }
            // #6 撃鉄の尾錠: カードを 3 枚以上発動
            if (Has(s.items, SupportItems.HammerBuckle) && !s.hammerBuckleUsedTurn && totalCardActivations >= HammerBuckleCardsNeed)
            {
                s.hammerBuckleUsedTurn = true;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, HammerBuckleShots, ArrowBase(in s, HammerBuckleOffset), HammerBucklePenPct, SrcHammerBuckle);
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
                    EnqueueArrows(ref s, 1, ArrowBase(in s, PouchOffset), PouchPenPct, SrcPowderPouch);
                    var fx = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fx);
                }
                if (simEnemyHp <= 0) return;
                EnqueueGainAmmo(ref s, PouchAmmo, fromOtherRelic: true);
                var fxA = DrainPure(ref s, ref simEnemyHp); totalFx.Merge(in fxA);
            }
        }

        /// <summary>このターン攻撃カードが当たる前提での〈腰だめの矢筒〉→〈轟きの鉄球〉→〈二連の臼砲〉自力重砲 →〈導火の火皿〉自力散弾の見込み上乗せ (実戦 CombatManager.Turn と 100% 同一順序)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void ForecastAttackHitTriggersPure(ref State s, int attackHitsCount, ref int simEnemyHp, ref StepEffects totalFx)
        {
            if (attackHitsCount <= 0 || simEnemyHp <= 0) return;

            // ① 腰だめの矢筒 (消費前の s.ammo >= 6 を参照して 1〜2 発)
            if (TryEnqueueHipQuiverOnAttackHit(ref s) > 0)
            {
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
                if (simEnemyHp <= 0) return;
            }

            // ② 轟きの鉄球 (装填 4 以上で全消費重砲撃 1 発 + ブロック +8)
            if (TryEnqueueHeavyCannon(ref s, out int heavyBlk) > 0)
            {
                totalFx.blockAdd += heavyBlk;
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
                if (simEnemyHp <= 0) return;
            }

            // ③ 二連の臼砲 自力重砲 (②が不発で !heavyFiredTurn && 装填 6 以上なら 6 または 10 消費で重砲撃 1 発)
            if (TryEnqueueTwinMortarSelfHeavy(ref s) > 0)
            {
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
                if (simEnemyHp <= 0) return;
            }

            // ④ 導火の火皿 自力散弾 (②③とも不発で !heavyFiredTurn && !flashPanUsedTurn && 装填 4 以上なら 4 消費で焼夷散弾 3 発 + 混乱 +2)
            if (TryEnqueueFlashPanSelf(ref s, out int panGauge) > 0)
            {
                totalFx.bossGaugeAdd += panGauge;
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
            }
        }

        /// <summary>ターン終了時の〈見張りの短弓〉〈鉄鋲の肩盾〉〈照準の歯車〉の状態遷移 (純粋関数)。</summary>
        public static StepEffects EndTurnPure(ref State s, bool tookEnemyAttackThisTurn, ref int simEnemyHp)
        {
            var totalFx = default(StepEffects);
            // #3 見張りの短弓: 防御カードを発動したターン終了時、援護矢 1 発 (基礎 武器攻撃力+4・防御 50% 無視)
            if (Has(s.items, SupportItems.WatchBow) && s.watchBowArmedTurn)
            {
                s.watchBowArmedTurn = false;
                if (simEnemyHp > 0)
                {
                    EnqueueArrows(ref s, 1, ArrowBase(in s, WatchBowOffset), WatchBowPenPct, SrcWatchBow);
                    var fx = DrainPure(ref s, ref simEnemyHp);
                    totalFx.Merge(in fx);
                }
            }
            // #8 鉄鋲の肩盾: 敵から攻撃を受けたターン終了時 (ブロック完封を含む)、援護矢 1 発 (基礎 武器攻撃力+4・防御 50% 無視)
            if (simEnemyHp > 0 && Has(s.items, SupportItems.RivetPauldron) && tookEnemyAttackThisTurn)
            {
                EnqueueArrows(ref s, 1, ArrowBase(in s, PauldronOffset), PauldronPenPct, SrcRivetPauldron);
                var fx = DrainPure(ref s, ref simEnemyHp);
                totalFx.Merge(in fx);
            }
            // #19 照準の歯車: 重砲撃を撃たずにターンを終了したとき、【装填】+3 (他の秘宝効果なので無尽再点火も対象)・次発重砲与ダメ +70% (最大 +140%)
            if (Has(s.items, SupportItems.AimGear) && !s.heavyFiredTurn)
            {
                EnqueueGainAmmo(ref s, AimGearAmmo, fromOtherRelic: true);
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
            return totalFx;
        }
    }
}
