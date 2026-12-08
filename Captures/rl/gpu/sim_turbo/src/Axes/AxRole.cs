// 援護軸 26 品 (Band.Role = 224..249) + 基礎ダイス役 (目 1〜9 × 2 個そろい / ゾロ目・連なり) の GPU 側実装。
// 正本: CombatSystem/SupportCore.cs (純値型・非再帰・HardShotFusePerTurn = 150) / CombatSystem/YachtRoleEffects.cs /
//       CombatSystem/CombatManager.Turn.cs (DrainSupportQueue / DrainSupportQueueRaw / 攻撃命中ループ / 煙幕遅延カット) /
//       CombatSystem/CombatManager.Terminals.cs (ApplyWiredSupport) / TerminalCards.cs (ApplySupportWiringAndForecast)。
// St には 100% ブリッタブルな int 構造体 SupSt として保持し、遷移時は局所の SupportCore.State へ展開して本体の SupportCore 関数を直に呼ぶ。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    /// <summary>SupportCore.State のブリッタブル写し (Allocate1D&lt;St&gt; 用に bool をビットフラグ fl へ畳む)。</summary>
    public struct SupSt
    {
        public int items, turn, ammo, sparkFlat, gatePct, supplyBlk;
        public int battleShots, landedBattle, weightedLanded, chaliceProg, aimPct, barrageComp, prevTurnDmg;
        public int turnShots, landedTurn, heavyLanded, turnDmg, slitBlk, metroUsed, flashUsed, fl;
    }

    public partial struct St
    {
        public int rlf;                                     // SupportItems のビットマスク (26 品)
        public int rlNow;                                   // このターンに立つ役 (RoleKind + 1・0 = なし)
        public int rlFiredN, rlFiredK;                      // firedRolesThisTurn の数と最後の役 [perTurn]
        public int rlYacht, rlExtraTrue, rlGuard, rlHeal;
        public float rlYachtPct, rlExtra;
        public int rlGold;                                  // 役〈富〉の勝利報酬 +% [persistent]
        public SupSt sup;                                   // 援護の戦闘状態 [persistent]
        public int supMarshalApplied, supSmokePend;         // ctx.supportMarshalAppliedPct / _supportSmokePendingThisTurn
        public int ehpMirror, inMirror;                     // primaryHpBeforeDamage / _inPrimaryMirrorWindow (2 体戦の削り写し境界)
    }

    public static partial class AxRole
    {
        // 品の番号 (帯 Band.Role = 224..255)。 SupportItems の bit 0..25 と 1 対 1 対応 (code = 224 + bit)。
        public const int
            Beacon           = 224, // 0: 先陣の狼煙
            HipQuiver        = 225, // 1: 腰だめの矢筒
            WatchBow         = 226, // 2: 見張りの短弓
            SignalTag        = 227, // 3: 合図の木札
            Bandolier        = 228, // 4: 追撃の弾帯
            HammerBuckle     = 229, // 5: 撃鉄の尾錠
            PowderPouch      = 230, // 6: 火薬の革袋
            RivetPauldron    = 231, // 7: 鉄鋲の肩盾
            Pedometer        = 232, // 8: 斥候の歩測器
            Bugle            = 233, // 9: 進軍の角笛
            Monocle          = 234, // 10: 観測手の単眼鏡
            ArrowSlit        = 235, // 11: 防壁の矢狭間
            SpareSheaf       = 236, // 12: 予備の矢束
            SmokeBomb        = 237, // 13: 制圧の煙幕弾
            Metronome        = 238, // 14: 斉射のメトロノーム
            TwinMirror       = 239, // 15: 双射の合わせ鏡
            Fletching        = 240, // 16: 風切りの矢羽根
            IronBall         = 241, // 17: 轟きの鉄球
            AimGear          = 242, // 18: 照準の歯車
            FlashPan         = 243, // 19: 導火の火皿
            Chalice          = 244, // 20: 連射の銀杯
            BottomlessQuiver = 245, // 21: 無尽の矢筒
            SiegeCannon      = 246, // 22: 攻城の巨砲
            TwinMortar       = 247, // 23: 二連の臼砲
            TuningFork       = 248, // 24: 残響の音叉
            WarFan           = 249; // 25: 総攻撃の軍配

        public const int Straight = (int)RoleKind.Straight;
        public const int R_Straight = 0, R_HealBonus = 1, R_Cut = 2, R_AtkPair = 3, R_AtkTri = 4, R_PurPair = 5, R_PurTri = 6,
            R_GuardPair = 7, R_GuardTri = 8, R_ChargePair = 9, R_HealPair = 10, R_HealTri = 11, R_Delay = 12, R_Seal = 13, R_FreePair = 14, R_Size = 15;

        const int
            FL_PouchFirst = 1 << 0,
            FL_PouchAct   = 1 << 1,
            FL_Signal     = 1 << 2,
            FL_Bandolier  = 1 << 3,
            FL_Hammer     = 1 << 4,
            FL_Hip        = 1 << 5,
            FL_Iron       = 1 << 6,
            FL_Heavy      = 1 << 7,
            FL_Spare      = 1 << 8,
            FL_Smoke      = 1 << 9,
            FL_Fletch     = 1 << 10,
            FL_SupplyBlk  = 1 << 11,
            FL_WatchArm   = 1 << 12;

        static int RB(ArrayView<int> T) => T[TI.ItemBase] + TI.I_Role;
        static int I(ArrayView<int> T, int k) => T[RB(T) + k];
        static float F(ArrayView<int> T, int k) => Interop.IntAsFloat((uint)I(T, k));

        public static void LoadSup(ref St s, out SupportCore.State sup)
        {
            sup = default;
            int fl = s.sup.fl;
            sup.items = (SupportItems)(uint)s.sup.items;
            sup.turn = s.sup.turn;
            sup.ammo = s.sup.ammo;
            sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
            sup.sparkFlat = s.sup.sparkFlat;
            sup.gatePct = s.sup.gatePct;
            sup.supplyFireBlock = s.sup.supplyBlk;
            sup.battleShotsFired = s.sup.battleShots;
            sup.landedBattle = s.sup.landedBattle;
            sup.weightedLandedBattle = s.sup.weightedLanded;
            sup.chaliceProgress = s.sup.chaliceProg;
            sup.aimPct = s.sup.aimPct;
            sup.barrageComplete = s.sup.barrageComp;
            sup.prevTurnDamage = s.sup.prevTurnDmg;
            sup.turnShotsFired = s.sup.turnShots;
            sup.landedTurn = s.sup.landedTurn;
            sup.heavyLandedTurn = s.sup.heavyLanded;
            sup.turnDamage = s.sup.turnDmg;
            sup.arrowSlitBlockTurn = s.sup.slitBlk;
            sup.metronomeUsedTurn = s.sup.metroUsed;
            sup.flashPanUsedTurn = s.sup.flashUsed;
            sup.pouchFirstUsedTurn = (fl & FL_PouchFirst) != 0;
            sup.pouchActionUsedTurn = (fl & FL_PouchAct) != 0;
            sup.signalTagUsedTurn = (fl & FL_Signal) != 0;
            sup.bandolierUsedTurn = (fl & FL_Bandolier) != 0;
            sup.hammerBuckleUsedTurn = (fl & FL_Hammer) != 0;
            sup.hipQuiverUsedTurn = (fl & FL_Hip) != 0;
            sup.ironBallUsedTurn = (fl & FL_Iron) != 0;
            sup.heavyFiredTurn = (fl & FL_Heavy) != 0;
            sup.spareSheafUsedTurn = (fl & FL_Spare) != 0;
            sup.smokeUsedTurn = (fl & FL_Smoke) != 0;
            sup.fletchingActiveTurn = (fl & FL_Fletch) != 0;
            sup.supplyBlockUsedTurn = (fl & FL_SupplyBlk) != 0;
            sup.watchBowArmedTurn = (fl & FL_WatchArm) != 0;
        }

        public static void SaveSup(ref St s, ref SupportCore.State sup)
        {
            s.sup.items = (int)(uint)sup.items;
            s.sup.turn = sup.turn;
            s.sup.ammo = sup.ammo;
            s.sup.sparkFlat = sup.sparkFlat;
            s.sup.gatePct = sup.gatePct;
            s.sup.supplyBlk = sup.supplyFireBlock;
            s.sup.battleShots = sup.battleShotsFired;
            s.sup.landedBattle = sup.landedBattle;
            s.sup.weightedLanded = sup.weightedLandedBattle;
            s.sup.chaliceProg = sup.chaliceProgress;
            s.sup.aimPct = sup.aimPct;
            s.sup.barrageComp = sup.barrageComplete;
            s.sup.prevTurnDmg = sup.prevTurnDamage;
            s.sup.turnShots = sup.turnShotsFired;
            s.sup.landedTurn = sup.landedTurn;
            s.sup.heavyLanded = sup.heavyLandedTurn;
            s.sup.turnDmg = sup.turnDamage;
            s.sup.slitBlk = sup.arrowSlitBlockTurn;
            s.sup.metroUsed = sup.metronomeUsedTurn;
            s.sup.flashUsed = sup.flashPanUsedTurn;
            int fl = 0;
            if (sup.pouchFirstUsedTurn) fl |= FL_PouchFirst;
            if (sup.pouchActionUsedTurn) fl |= FL_PouchAct;
            if (sup.signalTagUsedTurn) fl |= FL_Signal;
            if (sup.bandolierUsedTurn) fl |= FL_Bandolier;
            if (sup.hammerBuckleUsedTurn) fl |= FL_Hammer;
            if (sup.hipQuiverUsedTurn) fl |= FL_Hip;
            if (sup.ironBallUsedTurn) fl |= FL_Iron;
            if (sup.heavyFiredTurn) fl |= FL_Heavy;
            if (sup.spareSheafUsedTurn) fl |= FL_Spare;
            if (sup.smokeUsedTurn) fl |= FL_Smoke;
            if (sup.fletchingActiveTurn) fl |= FL_Fletch;
            if (sup.supplyBlockUsedTurn) fl |= FL_SupplyBlk;
            if (sup.watchBowArmedTurn) fl |= FL_WatchArm;
            s.sup.fl = fl;
        }

        // ── ダイス役 (YachtRoles / YachtRoleEffects) ──

        public static bool IsBig(int k) => k == Straight || (k & 1) == 1;
        static int FaceOf(int k) => k == Straight ? 0 : k / 2 + 1;

        public static bool IsRun(int nd, int a, int b, int c)
        {
            if (nd != 3) return false;
            int lo = a < b ? (a < c ? a : c) : (b < c ? b : c), hi = a > b ? (a > c ? a : c) : (b > c ? b : c);
            return a != b && b != c && a != c && hi - lo == 2;
        }

        public static int RoleOf(int nd, int d0, int d1, int d2, bool straight, bool asTriple = false)
        {
            if (nd < 2) return -1;
            if (straight && IsRun(nd, d0, d1, d2)) return Straight;
            int v = 0, cnt = 0;
            if (nd == 2) { if (d0 == d1) { v = d0; cnt = 2; } }
            else if (d0 == d1 || d0 == d2) { v = d0; cnt = 1 + (d0 == d1 ? 1 : 0) + (d0 == d2 ? 1 : 0); }
            else if (d1 == d2) { v = d1; cnt = 2; }
            if (cnt < 2 || v < GameLoop.DiceFaceParts.MinFace || v > GameLoop.DiceFaceParts.MaxFace) return -1;
            return (v - 1) * 2 + (cnt >= 3 || asTriple ? 1 : 0);
        }

        public static void Decide(ref St s, int nd, int d0, int d1, int d2)
        {
            int r0 = Chal.RoleDie(s.chal.slothPack, 0, d0), r1 = Chal.RoleDie(s.chal.slothPack, 1, d1), r2 = Chal.RoleDie(s.chal.slothPack, 2, d2);
            bool straight = s.dieK == AxDie.K_Straight;
            s.rlNow = RoleOf(nd, r0, r1, r2, straight, false) + 1;
        }

        public static bool Doubler(ref St s, int nd, int d0, int d1, int d2)
            => s.dieK == AxDie.K_Straight && IsRun(nd, Chal.RoleDie(s.chal.slothPack, 0, d0), Chal.RoleDie(s.chal.slothPack, 1, d1), Chal.RoleDie(s.chal.slothPack, 2, d2));

        public static void Resolve(ref St s, ArrayView<int> T)
        {
            s.rlYacht = 0; s.rlYachtPct = 0f; s.rlExtra = 0f; s.rlExtraTrue = 0; s.rlGuard = 0; s.rlHeal = 0;
            int k = s.rlNow - 1;
            if (k >= 0)
            {
                Apply(ref s, k, T);
                s.rlFiredN = 1; s.rlFiredK = k;
                Fx.Fire(ref s, Fx.TRoleFired, k == Straight || (k & 1) == 1 ? 2 : 1, true, T);
            }
            int formed = s.rlFiredN, lf = formed > 0 ? FaceOf(s.rlFiredK) : 0;
            s.ts.roleCount += formed;
            s.ts.roleStreak = lf == 0 ? 0 : lf == s.ts.roleLast ? s.ts.roleStreak + 1 : 1;
            s.ts.roleLast = lf;
        }

        static void Apply(ref St s, int k, ArrayView<int> T)
        {
            if (k == Straight) return;
            int face = k / 2 + 1; bool tri = (k & 1) == 1;
            if (face == 1)
            {
                if (!tri) s.nbFree += I(T, R_FreePair);
                float pn = tri ? YachtRoleEffects.YachtPctPerFaceNormal : YachtRoleEffects.YachtPairPctPerFaceNormal;
                float pb = tri ? YachtRoleEffects.YachtPctPerFaceBoss : FX.Mul(YachtRoleEffects.YachtPairPctPerFaceNormal, 0.5f);
                s.rlYacht = 1;
                s.rlYachtPct = FX.Add(s.rlYachtPct, FX.Mul((float)CombatBridge.FaceN(ref s, T), s.eBoss != 0 ? pb : pn));
            }
            else if (face == 2)
            {
                if (!tri) s.nbAtkCut = I(T, R_Cut); else s.nbStun = 1;
                int seal = I(T, R_Seal); if (s.epDisabled < seal) s.epDisabled = seal;
            }
            else if (face == 3) { s.rlExtra = FX.Add(s.rlExtra, F(T, tri ? R_PurTri : R_PurPair)); if (tri) s.rlExtraTrue = 1; }
            else if (face == 4) { s.outPool = FX.Add(s.outPool, F(T, tri ? R_AtkTri : R_AtkPair)); if (tri) s.forceCrit = 1; }
            else if (face == 5) s.rlGuard = 100 - (100 - s.rlGuard) * (100 - I(T, tri ? R_GuardTri : R_GuardPair)) / 100;
            else if (face == 6) { int d = tri ? AxTerm.RetreatOneStage(ref s, T) : I(T, R_Delay); if (d > 0) s.escDelay += d; }
            else if (face == 7) AxCharge.AddCharge(ref s, tri ? CombatManager.ChargeMax : I(T, R_ChargePair), T);
            else if (face == 8) s.rlHeal += I(T, tri ? R_HealTri : R_HealPair) + (s.dieK == AxDie.K_OldCoin ? DiePassives.OldCoinHeal : 0);
            else if (face == 9) s.rlGold += tri ? 30 : 5;
        }

        public static int YachtChunk(ref St s) => FX.Ceil(FX.Mul((float)s.emax, FX.Div(s.rlYachtPct, 100f)));

        // ── 援護軸 (SupportCore) 実戦解決 ──

        /// <summary>戦闘開始時 (OnBattleStart 発火前) の SupportCore 初期化。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T, bool isEliteOrBoss, int sparkFlat, int gatePct, int supplyBlk)
        {
            int ib = T[TI.ItemBase], f = 0;
            for (int c = Band.Role; c < Band.Gold; c++) if (Fx.Owns(ref s, c)) f |= T[ib + TI.I_Flag + c];
            s.rlf = f;
            s.sup = default;
            s.supMarshalApplied = 0;
            s.supSmokePend = 0;
            s.sup.items = f;
            s.sup.sparkFlat = sparkFlat;
            s.sup.gatePct = gatePct;
            s.sup.supplyBlk = supplyBlk;
            if (isEliteOrBoss && (f & (int)SupportItems.WarFan) != 0)
            {
                s.sup.ammo = SupportCore.AmmoCap((SupportItems)(uint)f);
                Fx.Mark(ref s, WarFan);
            }
        }

        /// <summary>敵の OnBattleStart 発火後の開幕装填 (整備盤 SparkRole +3 / 挑戦カード〈補給線〉+2/+3/+4)。</summary>
        public static void AfterBattleStart(ref St s, ArrayView<int> T, int sparkOpenAmmo, int cardStartAmmo)
        {
            if (sparkOpenAmmo <= 0 && cardStartAmmo <= 0) return;
            LoadSup(ref s, out var sup);
            if (sparkOpenAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref sup, sparkOpenAmmo);
                DrainLive(ref s, ref sup, T);
            }
            if (cardStartAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref sup, cardStartAmmo);
                DrainLive(ref s, ref sup, T);
            }
            SaveSup(ref s, ref sup);
        }

        /// <summary>BeginNewTurn (OnTurnStart の前): ターン内カウンタのリセット。</summary>
        public static void SupportBeginTurn(ref St s)
        {
            s.supSmokePend = 0;
            LoadSup(ref s, out var sup);
            SupportCore.BeginTurn(ref sup, s.turn);
            SaveSup(ref s, ref sup);
        }

        /// <summary>ApplyGateTurnStart (OnTurnStart の後): 5 層〈門〉KindRole (号令) の毎ターン開始時【装填】+1/1/2/3。</summary>
        public static void GateTurnStart(ref St s, ArrayView<int> T, int gateTurnAmmo)
        {
            if (gateTurnAmmo <= 0) return;
            LoadSup(ref s, out var sup);
            SupportCore.EnqueueGainAmmo(ref sup, gateTurnAmmo);
            DrainLive(ref s, ref sup, T);
            SaveSup(ref s, ref sup);
        }

        /// <summary>CombatManager.DrainSupportQueueRaw と 1 ダメージ・1 装填・1 ブロック一致の非再帰キュー消化 (PTX の再帰呼び出し輪を作らないよう AddBossGauge は呼び手側で配る)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static SupportCore.StepEffects DrainRaw(ref St s, ref SupportCore.State sup, ArrayView<int> T)
        {
            var fx = default(SupportCore.StepEffects);
            sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
            if (s.ehp <= 0)
            {
                SupportCore.ClearPending(ref sup);
                return fx;
            }
            bool resolving = s.resolving != 0;
            int eb = TI.EnemyBase + s.eIdx * TI.EnemyStride, ef = PairFx.Flags(ref s, T, T[eb + TI.E_Flags]);

            while (s.ehp > 0 && s.vSwap == 0)
            {
                sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
                int flashBefore = sup.flashPanUsedTurn;
                int mortarBefore = sup.pendingMortarCount;
                int twinBefore = sup.pendingTwin;
                int slitBefore = sup.arrowSlitBlockTurn;
                bool spareBefore = sup.spareSheafUsedTurn;
                bool smokeBefore = sup.smokeUsedTurn;
                bool fletchBefore = sup.fletchingActiveTurn;

                if (!SupportCore.TryPopNextShot(ref sup, out var shot, ref fx))
                    break;

                if (sup.arrowSlitBlockTurn > slitBefore) Fx.Mark(ref s, ArrowSlit);
                if (sup.pendingTwin > twinBefore) Fx.Mark(ref s, TwinMirror);
                if (shot.kind == SupportShotKind.HeavyCannon && SupportCore.Has(sup.items, SupportItems.SiegeCannon) && shot.ammoConsumed >= SupportCore.SiegeHeavyAmmoNeed)
                    Fx.Mark(ref s, SiegeCannon);

                int d = shot.landed;
                int extFinalPct = s.finalPct - s.supMarshalApplied;
                if (d > 0 && extFinalPct != 0)
                    d = (int)((long)d * (100 + extFinalPct) / 100);
                d = CxFx.Toil(ref s, d);
                d = BossFx.Taken(ref s, d, T);
                if (s.desperateNow > 0 && d > 0)
                    d = SoftF.MulCeil((uint)T[TI.DesperateBits + (s.desperateNow < 8 ? s.desperateNow : 8)], d);

                if (!shot.piercedShield && d > 0)
                {
                    if (s.epDisabled <= 0)
                    {
                        int prevWon = s.isWon;
                        s.isWon = 1;
                        d = EnemyFx.PreReceiveRaw(ref s, ef, d);
                        d = RestB.PreReceiveRaw(ref s, d);
                        s.isWon = prevWon;
                    }
                    if (s.vShield > 0 && d > 0)
                    {
                        int take = s.vShield < d ? s.vShield : d;
                        d -= take;
                        s.vShield -= take;
                        s.vAbs += take;
                        s.vFired |= VescaFx.FAbsorb;
                    }
                }

                int beforeHp = s.ehp;
                int afterHp = beforeHp - d > 0 ? beforeHp - d : 0;
                if (!resolving)
                {
                    int cl = VescaFx.ClampHp(ref s, T, afterHp);
                    afterHp = cl < beforeHp ? cl : beforeHp;
                }
                int hpDealt = beforeHp - afterHp;
                s.ehp = afterHp;
                s.ehpCtx = s.ehpCtx - hpDealt > 0 ? s.ehpCtx - hpDealt : 0;
                if (s.vCmOn != 0) s.vCmHp = s.ehp;
                if (s.inMirror == 0 && PairFx.Alive(ref s) && hpDealt > 0)
                    s.shp = s.shp - hpDealt > 0 ? s.shp - hpDealt : 0;

                SupportCore.CompleteShotLanding(ref sup, in shot, d, ref fx);

                if (fx.marshalPctDelta != 0)
                {
                    s.finalPct += fx.marshalPctDelta;
                    s.supMarshalApplied += fx.marshalPctDelta;
                    fx.marshalPctDelta = 0;
                    Fx.Mark(ref s, WarFan);
                }
                if (SupportCore.Has(sup.items, SupportItems.Bugle) && sup.weightedLandedBattle >= SupportCore.BugleEvery) Fx.Mark(ref s, Bugle);
                if (SupportCore.Has(sup.items, SupportItems.Monocle)) Fx.Mark(ref s, Monocle);
                if (SupportCore.Has(sup.items, SupportItems.Chalice)) Fx.Mark(ref s, Chalice);
                if (sup.spareSheafUsedTurn && !spareBefore) Fx.Mark(ref s, SpareSheaf);
                if (sup.smokeUsedTurn && !smokeBefore) Fx.Mark(ref s, SmokeBomb);
                if (sup.fletchingActiveTurn && !fletchBefore) Fx.Mark(ref s, Fletching);
                if (sup.flashPanUsedTurn > flashBefore) Fx.Mark(ref s, FlashPan);
                if (sup.pendingMortarCount > mortarBefore) Fx.Mark(ref s, TwinMortar);

                if (s.ehp <= 0 || s.vSwap != 0)
                {
                    SupportCore.ClearPending(ref sup);
                    break;
                }
            }

            return fx;
        }

        public static SupportCore.StepEffects DrainRawLive(ref St s, ref SupportCore.State sup, ArrayView<int> T)
        {
            var fx = DrainRaw(ref s, ref sup, T);
            if (fx.bossGaugeAdd > 0)
            {
                if (BossFx.Enabled(ref s)) s.bFired |= BossFx.FItemGauge;
                BossFx.AddGauge(ref s, T, s.bEb, fx.bossGaugeAdd, false);
                fx.bossGaugeAdd = 0;
            }
            return fx;
        }

        static void ApplyDrainPost(ref St s, ref SupportCore.StepEffects fx)
        {
            if (fx.blockAdd > 0)
            {
                if (s.turn == 0) s.nbBlock += fx.blockAdd;
                else s.itemBlock += fx.blockAdd;
            }
            if (fx.extraDrawNext > 0) s.ts.extraNext += fx.extraDrawNext;
            if (fx.smokeTriggered) s.supSmokePend = 1;
        }

        public static SupportCore.StepEffects DrainInEffect(ref St s, ref SupportCore.State sup, ArrayView<int> T)
        {
            var fx = DrainRaw(ref s, ref sup, T);
            if (fx.bossGaugeAdd > 0)
            {
                BossFx.AddGaugeIn(ref s, T, fx.bossGaugeAdd);
                fx.bossGaugeAdd = 0;
            }
            ApplyDrainPost(ref s, ref fx);
            return fx;
        }

        public static SupportCore.StepEffects DrainLive(ref St s, ref SupportCore.State sup, ArrayView<int> T)
        {
            var fx = DrainRawLive(ref s, ref sup, T);
            ApplyDrainPost(ref s, ref fx);
            return fx;
        }

        /// <summary>効果クラスの Execute (SupportEffects.cs: OnBattleStart / OnTurnStart / OnTurnEnd)。 所持順に Fx.Fire から呼ばれる。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            LoadSup(ref s, out var sup);
            switch (code)
            {
                case Beacon: // OnBattleStart
                    SupportCore.EnqueueArrows(ref sup, 1, SupportCore.BeaconBase, SupportCore.BeaconPenPct);
                    DrainInEffect(ref s, ref sup, T);
                    SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BeaconAmmo);
                    DrainInEffect(ref s, ref sup, T);
                    Fx.Mark(ref s, Beacon);
                    break;
                case RivetPauldron: // OnBattleStart / OnTurnEnd
                    if (trig == Fx.TBattleStart)
                    {
                        s.nbBlock += SupportCore.PauldronStartBlock;
                        SupportCore.EnqueueGainAmmo(ref sup, SupportCore.PauldronStartAmmo);
                        DrainInEffect(ref s, ref sup, T);
                        Fx.Mark(ref s, RivetPauldron);
                    }
                    else if (s.kPreDef > 0)
                    {
                        SupportCore.EnqueueArrows(ref sup, 1, SupportCore.PauldronBase, SupportCore.PauldronPenPct);
                        DrainInEffect(ref s, ref sup, T);
                        Fx.Mark(ref s, RivetPauldron);
                    }
                    break;
                case Pedometer: // OnBattleStart
                {
                    int st = s.steps < 0 ? 0 : (s.steps > SupportCore.PedometerMaxSteps ? SupportCore.PedometerMaxSteps : s.steps);
                    if (st > 0)
                    {
                        SupportCore.EnqueueArrows(ref sup, st, SupportCore.PedometerBase, SupportCore.PedometerPenPct);
                        DrainInEffect(ref s, ref sup, T);
                        SupportCore.EnqueueGainAmmo(ref sup, st);
                        DrainInEffect(ref s, ref sup, T);
                        Fx.Mark(ref s, Pedometer);
                    }
                    break;
                }
                case Bugle: // OnBattleStart
                    SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BugleStartAmmo);
                    DrainInEffect(ref s, ref sup, T);
                    Fx.Mark(ref s, Bugle);
                    break;
                case SpareSheaf: // OnBattleStart
                    SupportCore.EnqueueArrows(ref sup, 1, SupportCore.SpareSheafBase, SupportCore.SpareSheafPenPct);
                    DrainInEffect(ref s, ref sup, T);
                    Fx.Mark(ref s, SpareSheaf);
                    break;
                case TuningFork: // OnTurnStart
                    if (sup.prevTurnDamage >= SupportCore.TuningForkDamageNeed)
                    {
                        int dmg = sup.prevTurnDamage * SupportCore.TuningForkPct / 100;
                        if (dmg < 1) dmg = 1;
                        if (dmg > SupportCore.TuningForkMaxDmg) dmg = SupportCore.TuningForkMaxDmg;
                        SupportCore.EnqueueFixedAftershock(ref sup, dmg);
                        DrainInEffect(ref s, ref sup, T);
                        Fx.Mark(ref s, TuningFork);
                    }
                    break;
                case WatchBow: // OnTurnEnd
                    if (sup.watchBowArmedTurn)
                    {
                        sup.watchBowArmedTurn = false;
                        SupportCore.EnqueueArrows(ref sup, 1, SupportCore.WatchBowBase, SupportCore.WatchBowPenPct);
                        DrainInEffect(ref s, ref sup, T);
                        Fx.Mark(ref s, WatchBow);
                    }
                    break;
                case AimGear: // OnTurnEnd
                    if (!sup.heavyFiredTurn)
                    {
                        SupportCore.EnqueueGainAmmo(ref sup, SupportCore.AimGearAmmo);
                        DrainInEffect(ref s, ref sup, T);
                        int ap = sup.aimPct + SupportCore.AimGearPctAdd;
                        sup.aimPct = ap < SupportCore.AimGearPctMax ? ap : SupportCore.AimGearPctMax;
                        Fx.Mark(ref s, AimGear);
                    }
                    break;
                case BottomlessQuiver: // OnTurnEnd
                    if (sup.landedTurn >= SupportCore.BottomlessLandingsNeed)
                    {
                        sup.barrageComplete++;
                        if (SupportCore.BarrageActive(in sup) && sup.chaliceProgress >= SupportCore.ChaliceBarrageEvery)
                            sup.chaliceProgress = SupportCore.ChaliceBarrageEvery - 1;
                        Fx.Mark(ref s, BottomlessQuiver);
                    }
                    break;
            }
            SaveSup(ref s, ref sup);
        }

        /// <summary>主攻撃の撃が当たった直後の〈腰だめの矢筒〉・〈轟きの鉄球〉発火 (CombatManager.Turn.cs:1395-1412)。</summary>
        public static void OnAttackHit(ref St s, ArrayView<int> T)
        {
            if (s.ehp <= 0 || (s.sup.items & (int)(SupportItems.HipQuiver | SupportItems.IronBall)) == 0) return;
            LoadSup(ref s, out var sup);
            if (SupportCore.Has(sup.items, SupportItems.HipQuiver) && !sup.hipQuiverUsedTurn)
            {
                sup.hipQuiverUsedTurn = true;
                int shots = sup.ammo >= SupportCore.HipQuiverExtraAmmoAt ? SupportCore.HipQuiverShotsHigh : SupportCore.HipQuiverShotsLow;
                SupportCore.EnqueueArrows(ref sup, shots, SupportCore.HipQuiverBase, SupportCore.HipQuiverPenPct);
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, HipQuiver);
            }
            if (s.ehp > 0 && SupportCore.TryEnqueueHeavyCannon(ref sup, out int heavyBlk) > 0)
            {
                s.itemBlock += heavyBlk;
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, IronBall);
            }
            SaveSup(ref s, ref sup);
        }

        /// <summary>配線の後に遅れて発火した〈制圧の煙幕弾〉の敵攻撃カット (CombatManager.Turn.cs:1549-1555)。</summary>
        public static void ApplySmokePending(ref St s, ArrayView<int> T, int eb, ref int atk)
        {
            if (s.supSmokePend == 0) return;
            s.supSmokePend = 0;
            float smokeMul = FX.Div((float)(100 - SupportCore.SmokeCutPctFor(BossFx.IsHeavy(ref s, T, eb, s.turn))), 100f);
            int a1 = FX.RoundEven(FX.Mul((float)atk, smokeMul));
            atk = a1 > 0 ? a1 : 0;
            int a2 = FX.RoundEven(FX.Mul((float)s.sAtk, smokeMul));
            s.sAtk = a2 > 0 ? a2 : 0;
        }

        /// <summary>実戦の配線フェーズ 1 枚発動 (CombatManager.Terminals.cs:300 RunCard)。 cardKind: 1 = ReloadStand, 2 = CommandArrow, 0 = その他。</summary>
        public static void RunCardLive(ref St s, ref SupportCore.State sup, ArrayView<int> T, int cardKind, bool upgraded, int sum, int times, ref SupportCore.StepEffects liveFx)
        {
            if (sup.items != SupportItems.None)
            {
                if (SupportCore.Has(sup.items, SupportItems.PowderPouch) && sup.turn > 0 && !sup.pouchFirstUsedTurn) Fx.Mark(ref s, PowderPouch);
                if (SupportCore.Has(sup.items, SupportItems.SiegeCannon)) Fx.Mark(ref s, SiegeCannon);
                SupportCore.EnqueueGainAmmo(ref sup, 1);
                var fx0 = DrainRawLive(ref s, ref sup, T);
                liveFx.Merge(in fx0);
            }
            for (int t = 0; t < times; t++)
            {
                if (cardKind == 1) // ReloadStand
                {
                    int halfUp = (sum + 1) / 2;
                    int gain = upgraded
                        ? (halfUp + SupportCore.ReloadStandUpBonus < SupportCore.ReloadStandMaxUp ? halfUp + SupportCore.ReloadStandUpBonus : SupportCore.ReloadStandMaxUp)
                        : (halfUp < SupportCore.ReloadStandMax ? halfUp : SupportCore.ReloadStandMax);
                    SupportCore.EnqueueGainAmmo(ref sup, gain);
                    var fx1 = DrainRawLive(ref s, ref sup, T);
                    liveFx.Merge(in fx1);
                }
                else if (cardKind == 2 && s.ehp > 0) // CommandArrow
                {
                    int maxSpend = upgraded ? SupportCore.CommandArrowMaxSpendUp : SupportCore.CommandArrowMaxSpend;
                    int spend = sup.ammo < maxSpend ? sup.ammo : maxSpend;
                    if (spend > 0)
                    {
                        sup.ammo -= spend;
                        int shots = spend * SupportCore.CommandArrowShotsPerAmmo;
                        int bp = upgraded ? SupportCore.CommandArrowBaseUp : SupportCore.CommandArrowBase;
                        SupportCore.EnqueueArrows(ref sup, shots, bp, SupportCore.CommandArrowPenPct);
                        var fx2 = DrainRawLive(ref s, ref sup, T);
                        liveFx.Merge(in fx2);
                    }
                }
            }
            if (s.ehp > 0)
            {
                int mBefore = sup.metronomeUsedTurn;
                SupportCore.QueueMetronomeOnCard(ref sup);
                var fx3 = DrainRawLive(ref s, ref sup, T);
                liveFx.Merge(in fx3);
                if (sup.metronomeUsedTurn > mBefore) Fx.Mark(ref s, Metronome);
            }
        }

        /// <summary>実戦の配線条件秘宝 + Resolve 見込みとの差分補正 (CombatManager.Terminals.cs:380-427)。</summary>
        public static void FinishWiredLive(ref St s, ref SupportCore.State sup, ArrayView<int> T,
            int totalAct, int atkAct, int nonAtkAct, int blkAct, int unallocated,
            int wiredBlkAdded, int wiredDrawAdded, bool smokeApplied, ref SupportCore.StepEffects liveFx)
        {
            var sItems = sup.items;
            if (SupportCore.Has(sItems, SupportItems.WatchBow) && !sup.watchBowArmedTurn && blkAct > 0)
            {
                sup.watchBowArmedTurn = true;
                liveFx.blockAdd += SupportCore.WatchBowBlock;
                Fx.Mark(ref s, WatchBow);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.SignalTag) && !sup.signalTagUsedTurn && atkAct > 0 && nonAtkAct > 0)
            {
                sup.signalTagUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, SupportCore.SignalTagShots, SupportCore.SignalTagBase, SupportCore.SignalTagPenPct);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                if (s.ehp > 0) { SupportCore.EnqueueGainAmmo(ref sup, SupportCore.SignalTagAmmo); fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx); }
                Fx.Mark(ref s, SignalTag);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.Bandolier) && !sup.bandolierUsedTurn && atkAct >= SupportCore.BandolierAttackCardsNeed)
            {
                sup.bandolierUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, 1, SupportCore.BandolierBase, SupportCore.BandolierPenPct);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                if (s.ehp > 0) { SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BandolierAmmo); fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx); }
                Fx.Mark(ref s, Bandolier);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.HammerBuckle) && !sup.hammerBuckleUsedTurn && totalAct >= SupportCore.HammerBuckleCardsNeed)
            {
                sup.hammerBuckleUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, SupportCore.HammerBuckleShots, SupportCore.HammerBuckleBase, SupportCore.HammerBucklePenPct);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                Fx.Mark(ref s, HammerBuckle);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.PowderPouch) && !sup.pouchActionUsedTurn && (s.rrTurn > 0 || unallocated > 0))
            {
                sup.pouchActionUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, 1, SupportCore.PouchBase, SupportCore.PouchPenPct);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                if (s.ehp > 0) { SupportCore.EnqueueGainAmmo(ref sup, SupportCore.PouchAmmo); fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx); }
                Fx.Mark(ref s, PowderPouch);
            }

            int blkDelta = liveFx.blockAdd - wiredBlkAdded;
            if (blkDelta != 0)
            {
                int nb = s.itemBlock + blkDelta;
                s.itemBlock = nb > 0 ? nb : 0;
            }
            int drawDelta = liveFx.extraDrawNext - wiredDrawAdded;
            if (drawDelta != 0)
            {
                int nd = s.ts.extraNext + drawDelta;
                s.ts.extraNext = nd > 0 ? nd : 0;
            }
            if (liveFx.smokeTriggered && !smokeApplied)
                s.supSmokePend = 1;
        }

        // ── 純粋予測 (Resolve の 6d: TerminalCards.ApplySupportWiringAndForecast と完全一致) ──

        /// <summary>純粋計算のカード 1 枚発動 (SupportCore.QueueCardActivation の文字列なし版)。 cardKind: 1 = ReloadStand, 2 = CommandArrow, 0 = その他。</summary>
        public static void QueueCardPure(ref SupportCore.State sup, int cardKind, bool upgraded, int sum, int times, ref int simHp, ref SupportCore.StepEffects totalFx)
        {
            if (sup.items != SupportItems.None)
            {
                SupportCore.EnqueueGainAmmo(ref sup, 1);
                var fx0 = SupportCore.DrainPure(ref sup, ref simHp);
                totalFx.Merge(in fx0);
                if (simHp <= 0) return;
            }
            for (int t = 0; t < times; t++)
            {
                if (cardKind == 1)
                {
                    int halfUp = (sum + 1) / 2;
                    int gain = upgraded
                        ? (halfUp + SupportCore.ReloadStandUpBonus < SupportCore.ReloadStandMaxUp ? halfUp + SupportCore.ReloadStandUpBonus : SupportCore.ReloadStandMaxUp)
                        : (halfUp < SupportCore.ReloadStandMax ? halfUp : SupportCore.ReloadStandMax);
                    SupportCore.EnqueueGainAmmo(ref sup, gain);
                    var fx1 = SupportCore.DrainPure(ref sup, ref simHp);
                    totalFx.Merge(in fx1);
                    if (simHp <= 0) return;
                }
                else if (cardKind == 2)
                {
                    int maxSpend = upgraded ? SupportCore.CommandArrowMaxSpendUp : SupportCore.CommandArrowMaxSpend;
                    int spend = sup.ammo < maxSpend ? sup.ammo : maxSpend;
                    if (spend > 0)
                    {
                        sup.ammo -= spend;
                        int shots = spend * SupportCore.CommandArrowShotsPerAmmo;
                        int bp = upgraded ? SupportCore.CommandArrowBaseUp : SupportCore.CommandArrowBase;
                        SupportCore.EnqueueArrows(ref sup, shots, bp, SupportCore.CommandArrowPenPct);
                        var fx2 = SupportCore.DrainPure(ref sup, ref simHp);
                        totalFx.Merge(in fx2);
                        if (simHp <= 0) return;
                    }
                }
            }
            SupportCore.QueueMetronomeOnCard(ref sup);
            var fx3 = SupportCore.DrainPure(ref sup, ref simHp);
            totalFx.Merge(in fx3);
        }

        /// <summary>6d の後半 (配線条件秘宝 → ブロック/ドロー/煙幕 → ForecastAttackHitTriggersPure)。</summary>
        public static void FinishSupport6d(ref SupportCore.State sup, int totalAct, int atkAct, int nonAtkAct, int blkAct,
            bool rerolled, int unallocated, bool heavyTurn, int attackHitsCount, ref int simHp, ref SupportCore.StepEffects wiredFx,
            out int supBlk, out int supDraw, out int supSmokePct, out int ammoAfter, out int forecastShots, out int forecastDmg)
        {
            SupportCore.ResolvePostWiringConditionsPure(ref sup, totalAct, atkAct, nonAtkAct, blkAct, rerolled, unallocated, ref simHp, ref wiredFx);
            supBlk = wiredFx.blockAdd > 0 ? wiredFx.blockAdd : 0;
            supDraw = wiredFx.extraDrawNext > 0 ? wiredFx.extraDrawNext : 0;
            supSmokePct = wiredFx.smokeTriggered ? SupportCore.SmokeCutPctFor(heavyTurn) : 0;
            ammoAfter = sup.ammo;
            SupportCore.State forecastSup = sup;
            int forecastHp = simHp;
            var forecastFx = wiredFx;
            SupportCore.ForecastAttackHitTriggersPure(ref forecastSup, attackHitsCount, ref forecastHp, ref forecastFx);
            forecastShots = forecastFx.shotsFired;
            forecastDmg = forecastFx.totalLanded;
        }

        /// <summary>基本山札 5 枚 (term = false) の 6d 純粋予測 (SuperWire.ChoosePrepped 用)。</summary>
        public static void Support6dBasic(ref St s, bool doubler, int aFired, int bFired, int cFired, int cReb, int nRbA,
            int unallocated, int enemyHp, bool heavyTurn,
            out int ammo0, out int ammo1, out int supBlk, out int supDraw, out int supSmokePct, out int supShots, out int supDmg)
        {
            ammo0 = s.sup.ammo; ammo1 = ammo0; supBlk = 0; supDraw = 0; supSmokePct = 0; supShots = 0; supDmg = 0;
            if (s.sup.items == 0 && s.sup.supplyBlk == 0) return;
            LoadSup(ref s, out var sup);
            if (sup.turn <= 0) sup.turn = s.turn > 0 ? s.turn : 1;
            int simHp = enemyHp > 0 ? enemyHp : int.MaxValue;
            var wiredFx = default(SupportCore.StepEffects);
            int times = doubler ? 2 : 1;
            int firedCards = aFired + bFired + cFired;
            for (int i = 0; i < firedCards; i++)
                QueueCardPure(ref sup, 0, false, 0, times, ref simHp, ref wiredFx);
            for (int r = 0; r < cReb; r++)
                QueueCardPure(ref sup, 0, false, 0, 1, ref simHp, ref wiredFx);
            int totalAct = firedCards + cReb;
            int atkAct = aFired + nRbA;
            int blkAct = bFired + (cReb - nRbA);
            int nonAtkAct = totalAct - atkAct;
            FinishSupport6d(ref sup, totalAct, atkAct, nonAtkAct, blkAct, s.rrTurn > 0, unallocated, heavyTurn, atkAct,
                ref simHp, ref wiredFx, out supBlk, out supDraw, out supSmokePct, out ammo1, out supShots, out supDmg);
        }

        /// <summary>基本山札 5 枚 (term = false) の実戦配線解決 (SimKernel.TurnBasicWire 用)。</summary>
        public static void ApplyWiredBasic(ref St s, ArrayView<int> T, bool doubler, int aFired, int bFired, int cFired, int cReb, int nRbA,
            int unallocated, bool heavyTurn, ref int blockAdd, ref int atk)
        {
            if (s.sup.items == 0 && s.sup.supplyBlk == 0) return;
            Support6dBasic(ref s, doubler, aFired, bFired, cFired, cReb, nRbA, unallocated, s.ehp, heavyTurn,
                out _, out _, out int supBlk, out int supDraw, out int supSmokePct, out _, out _);
            if (supBlk > 0) blockAdd += supBlk;
            if (supDraw > 0) s.ts.extraNext += supDraw;

            LoadSup(ref s, out var sup);
            var liveFx = default(SupportCore.StepEffects);
            int times = doubler ? 2 : 1;
            int firedCards = aFired + bFired + cFired;
            for (int i = 0; i < firedCards; i++)
                RunCardLive(ref s, ref sup, T, 0, false, 0, times, ref liveFx);
            for (int r = 0; r < cReb; r++)
                RunCardLive(ref s, ref sup, T, 0, false, 0, 1, ref liveFx);
            int totalAct = firedCards + cReb;
            int atkAct = aFired + nRbA;
            int blkAct = bFired + (cReb - nRbA);
            int nonAtkAct = totalAct - atkAct;
            FinishWiredLive(ref s, ref sup, T, totalAct, atkAct, nonAtkAct, blkAct, unallocated, supBlk, supDraw, supSmokePct > 0, ref liveFx);
            SaveSup(ref s, ref sup);

            if (supSmokePct > 0)
            {
                float mul = FX.Div((float)(100 - supSmokePct), 100f);
                int a1 = FX.RoundEven(FX.Mul((float)atk, mul));
                atk = a1 > 0 ? a1 : 0;
                PairFx.AtkMul(ref s, mul);
            }
        }

        // ── BOT 評価 (AutoRunner.Terminals.cs の SupportGaugeEstimate / SightSupport と 1-bit 一致) ──

        public static int GaugeEst(ref St s, int forecastDmg, int ammoAfter, int hits)
        {
            uint si = (uint)s.sup.items;
            if (si == 0u) return 0;
            int g = 0;
            if ((si & (uint)SupportItems.SpareSheaf) != 0u && (s.sup.fl & FL_Spare) == 0 && s.sup.turnDmg + forecastDmg >= SupportCore.SpareSheafDamageNeed)
                g += SupportCore.SpareSheafBossGauge;
            bool heavy = (si & (uint)SupportItems.IronBall) != 0u && (s.sup.fl & FL_Iron) == 0 && hits > 0 && ammoAfter >= SupportCore.IronBallMinAmmo;
            if (heavy && (si & (uint)SupportItems.SiegeCannon) != 0u && ammoAfter >= SupportCore.SiegeHeavyAmmoNeed)
                g += SupportCore.SiegeHeavyBossGauge;
            if (heavy && (si & (uint)SupportItems.FlashPan) != 0u && s.sup.flashUsed < SupportCore.FlashPanMaxTurn)
                g += SupportCore.FlashPanBossGauge;
            return g;
        }

        public static void SightSupport(ref St s, int aHits, int blkFired, int ammoBefore, int ammoAfter, int forecastShots, int forecastDmg,
            ref float sightFlat, ref int extraDmg, out int supHold)
        {
            supHold = 0;
            if (s.sup.items == 0 && forecastDmg <= 0 && ammoAfter == ammoBefore) return;
            extraDmg += forecastDmg;
            LoadSup(ref s, out var sup);
            var si = sup.items;
            if ((si & SupportItems.WatchBow) != 0 && !sup.watchBowArmedTurn && blkFired > 0)
            {
                int wbRaw = SupportCore.CalcShotDamage(in sup, SupportCore.WatchBowBase, SupportShotKind.Arrow, 0, 0);
                int wbLand = SupportCore.VsDefense(wbRaw, sup.enemyDefense, si, SupportCore.WatchBowPenPct);
                sightFlat = FX.Add(sightFlat, (float)wbLand);
            }
            bool eDown = (s.wFl & 1) != 0;
            bool heavyFires = (si & SupportItems.IronBall) != 0 && !sup.ironBallUsedTurn && aHits > 0 && ammoAfter >= SupportCore.IronBallMinAmmo;
            int endAmmo = heavyFires ? 0 : ammoAfter;
            if ((si & SupportItems.AimGear) != 0 && !heavyFires && !sup.heavyFiredTurn)
            {
                int capA = SupportCore.AmmoCap(si);
                int gainA = endAmmo + SupportCore.AimGearAmmo > capA ? capA - endAmmo : SupportCore.AimGearAmmo;
                if (gainA > 0) endAmmo += gainA;
                if ((si & SupportItems.IronBall) != 0 && sup.aimPct < SupportCore.AimGearPctMax && !eDown && endAmmo >= SupportCore.IronBallMinAmmo)
                    sightFlat = FX.Add(sightFlat, FX.Mul(0.25f, (float)(SupportCore.IronBallBase + SupportCore.IronBallPerAmmo * endAmmo)));
            }
            int ammoDelta = endAmmo - ammoBefore;
            if ((si & SupportItems.IronBall) != 0)
            {
                if (ammoDelta != 0)
                    sightFlat = FX.Add(sightFlat, FX.Mul((float)ammoDelta, (si & SupportItems.TwinMortar) != 0 ? 6.0f : 4.5f));
            }
            else if ((si & SupportItems.Metronome) != 0)
            {
                if (ammoDelta != 0)
                    sightFlat = FX.Add(sightFlat, FX.Mul((float)ammoDelta, 2.5f));
            }
            else if ((si & SupportItems.HipQuiver) != 0)
            {
                int b6 = ammoBefore < SupportCore.HipQuiverExtraAmmoAt ? ammoBefore : SupportCore.HipQuiverExtraAmmoAt;
                int a6 = endAmmo < SupportCore.HipQuiverExtraAmmoAt ? endAmmo : SupportCore.HipQuiverExtraAmmoAt;
                if (a6 != b6) sightFlat = FX.Add(sightFlat, FX.Mul((float)(a6 - b6), 1.5f));
                int over0 = ammoBefore > SupportCore.HipQuiverExtraAmmoAt ? ammoBefore - SupportCore.HipQuiverExtraAmmoAt : 0;
                int over1 = endAmmo > SupportCore.HipQuiverExtraAmmoAt ? endAmmo - SupportCore.HipQuiverExtraAmmoAt : 0;
                if (over1 != over0) sightFlat = FX.Add(sightFlat, FX.Mul((float)(over1 - over0), 0.5f));
            }
            else if (ammoDelta != 0)
            {
                sightFlat = FX.Add(sightFlat, FX.Mul((float)ammoDelta, 0.75f));
            }
            if ((si & SupportItems.BottomlessQuiver) != 0 && sup.barrageComplete < SupportCore.BottomlessBarrageNeed
                && sup.landedTurn < SupportCore.BottomlessLandingsNeed
                && sup.landedTurn + forecastShots >= SupportCore.BottomlessLandingsNeed)
                sightFlat = FX.Add(sightFlat, 18f);
            if ((si & (SupportItems.IronBall | SupportItems.AimGear)) == (SupportItems.IronBall | SupportItems.AimGear)
                && !sup.heavyFiredTurn && sup.aimPct == 0 && !eDown)
                supHold = 1;
        }

        public static float RerollPips(ref St s)
            => (s.sup.items & (int)SupportItems.PowderPouch) != 0 && (s.sup.fl & FL_PouchAct) == 0 && s.rrTurn == 0 ? 2.5f : 0f;

        public static int Sig(ref St s, int h)
        {
            h = h * 31 + s.nbBlock;
            h = h * 31 + s.nbFree;
            h = h * 31 + s.sup.ammo;
            h = h * 31 + s.sup.landedBattle;
            h = h * 31 + s.sup.turnDmg;
            h = h * 31 + s.sup.aimPct + 17 * s.sup.barrageComp;
            return h;
        }
    }
}
