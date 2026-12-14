// 援護軸 26 品 (Band.Role = 224..249) + 基礎ダイス役 (目 1〜9 × 2 個そろい / ゾロ目・連なり) の GPU 側実装。
// 正本: CombatSystem/SupportCore.cs (純値型・非再帰・HardShotFusePerTurn = 150) / CombatSystem/YachtRoleEffects.cs /
//       CombatSystem/CombatManager.cs (ApplySupportBattleStart) /
//       CombatSystem/CombatManager.Turn.cs (ApplySupportTurnStart / DrainSupportQueue / DrainSupportQueueRaw / 攻撃命中ループ / 煙幕遅延カット) /
//       CombatSystem/CombatManager.Terminals.cs (ApplyWiredSupport) / TerminalCards.cs (ApplySupportWiringAndForecast)。
// St には 100% ブリッタブルな int 構造体 SupSt として保持し、遷移時は局所の SupportCore.State へ展開して本体の SupportCore 関数を直に呼ぶ。
using System.Runtime.CompilerServices;
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    /// <summary>SupportCore.State のブリッタブル写し (Allocate1D&lt;St&gt; 用に bool をビットフラグ fl へ畳む)。</summary>
    public struct SupSt
    {
        public int items, turn, ammo, sparkFlat, gatePct, supplyBlk;
        public int battleShots, landedBattle, weightedLanded;
        public int windProg, sheafProg, chaliceProg, aimPct, prevTurnDmg;
        public int turnShots, landedTurn, heavyLanded, turnDmg, overflowTurn, slitBlk, metroUsed, reignitions, fl;
    }

    public partial struct St
    {
        public int rlf;                                     // SupportItems のビットマスク (26 品)
        public int rlNow;                                   // このターンに立つ役 (RoleKind + 1・0 = なし)
        public int rlFiredN, rlFiredK;                      // firedRolesThisTurn の数と最後の役 [perTurn]
        public int rlYacht, rlExtraTrue, rlGuard, rlHeal, rlShield, rlArmorPen, rlIgnoreDef, rlBossGauge;
        public float rlYachtPct, rlExtra;
        public int rlGold;                                  // 役〈富〉の勝利報酬 +% [persistent]
        public SupSt sup;                                   // 援護の戦闘状態 [persistent]
        public int supSmokePend, supLateBlk, wiredBlkAdd, earlyWin; // _supportSmokePendingThisTurn / _supportLateBlockThisTurn / term.blockAdd / T頭即勝利フラグ
        public int atkPen, mugaZero;                        // [M8] このターンの playerAttackPowerPenalty / 竜閃〈無我無心〉weaponAtk=0 フラグ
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
            FL_WatchArm        = 1 << 12,
            FL_Reignited       = 1 << 13,
            FL_FlashPan        = 1 << 14,
            FL_TwinMortarSelf  = 1 << 15,
            FL_MortarPanFollow = 1 << 16;

        static int RB(ArrayView<int> T) => T[TI.ItemBase] + TI.I_Role;
        static int I(ArrayView<int> T, int k) => T[RB(T) + k];
        static float F(ArrayView<int> T, int k) => Interop.IntAsFloat((uint)I(T, k));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int EffectiveWeaponAtk(ref St s)
        {
            if (s.mugaZero != 0) return 0;
            int b = s.atkPow > 0 ? s.atkPow : 2;
            int eff = b - s.atkPen;
            return eff > 0 ? eff : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LoadSup(ref St s, out SupportCore.State sup)
        {
            sup = default;
            int fl = s.sup.fl;
            sup.items = (SupportItems)(uint)s.sup.items;
            sup.turn = s.sup.turn;
            sup.ammo = s.sup.ammo;
            sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
            sup.weaponAtk = EffectiveWeaponAtk(ref s);
            sup.weaponDef = s.defW;
            sup.weaponPen = s.penBase;
            sup.sparkFlat = s.sup.sparkFlat;
            sup.gatePct = s.sup.gatePct;
            sup.supplyFireBlock = s.sup.supplyBlk;
            sup.battleShotsFired = s.sup.battleShots;
            sup.landedBattle = s.sup.landedBattle;
            sup.weightedLandedBattle = s.sup.weightedLanded;
            sup.windProgress = s.sup.windProg;
            sup.sheafDmgProgress = s.sup.sheafProg;
            sup.chaliceProgress = s.sup.chaliceProg;
            sup.aimPct = s.sup.aimPct;
            sup.prevTurnDamage = s.sup.prevTurnDmg;
            sup.turnShotsFired = s.sup.turnShots;
            sup.landedTurn = s.sup.landedTurn;
            sup.heavyLandedTurn = s.sup.heavyLanded;
            sup.turnDamage = s.sup.turnDmg;
            sup.overflowUsedTurn = s.sup.overflowTurn;
            sup.arrowSlitBlockTurn = s.sup.slitBlk;
            sup.metronomeUsedTurn = s.sup.metroUsed;
            sup.reignitionsTurn = s.sup.reignitions;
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
            sup.reignitedTurn = (fl & FL_Reignited) != 0;
            sup.flashPanUsedTurn = (fl & FL_FlashPan) != 0;
            sup.twinMortarSelfFiredTurn = (fl & FL_TwinMortarSelf) != 0;
            sup.mortarPanFollowUsedTurn = (fl & FL_MortarPanFollow) != 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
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
            s.sup.windProg = sup.windProgress;
            s.sup.sheafProg = sup.sheafDmgProgress;
            s.sup.chaliceProg = sup.chaliceProgress;
            s.sup.aimPct = sup.aimPct;
            s.sup.prevTurnDmg = sup.prevTurnDamage;
            s.sup.turnShots = sup.turnShotsFired;
            s.sup.landedTurn = sup.landedTurn;
            s.sup.heavyLanded = sup.heavyLandedTurn;
            s.sup.turnDmg = sup.turnDamage;
            s.sup.overflowTurn = sup.overflowUsedTurn;
            s.sup.slitBlk = sup.arrowSlitBlockTurn;
            s.sup.metroUsed = sup.metronomeUsedTurn;
            s.sup.reignitions = sup.reignitionsTurn;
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
            if (sup.reignitedTurn) fl |= FL_Reignited;
            if (sup.flashPanUsedTurn) fl |= FL_FlashPan;
            if (sup.twinMortarSelfFiredTurn) fl |= FL_TwinMortarSelf;
            if (sup.mortarPanFollowUsedTurn) fl |= FL_MortarPanFollow;
            s.sup.fl = fl;
        }

        public static int Snap113(ref St s)
        {
            int supFl = ((s.sup.fl & FL_FlashPan) != 0 ? 1 : 0)
                      | ((s.sup.fl & FL_TwinMortarSelf) != 0 ? 2 : 0)
                      | ((s.sup.fl & FL_MortarPanFollow) != 0 ? 4 : 0)
                      | ((s.sup.fl & FL_Heavy) != 0 ? 8 : 0);
            int wAtk = EffectiveWeaponAtk(ref s);
            return MarshalPct(ref s) | (supFl << 8) | ((wAtk & 0xFF) << 16) | ((s.defW & 0xFF) << 24);
        }

        /// <summary>〈総攻撃の軍配〉の最終与ダメージ +% (主攻撃と援護にのみ適用・他軸の DoT/固定/爆発には足さない)。</summary>
        public static int MarshalPct(ref St s)
        {
            if ((s.sup.items & (int)SupportItems.WarFan) == 0) return 0;
            int p = (s.sup.weightedLanded / SupportCore.WarFanEvery) * SupportCore.WarFanPctAdd;
            return p < SupportCore.WarFanPctMax ? p : SupportCore.WarFanPctMax;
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
            s.rlYacht = 0; s.rlYachtPct = 0f; s.rlExtra = 0f; s.rlExtraTrue = 0; s.rlGuard = 0; s.rlHeal = 0; s.rlShield = 0; s.rlArmorPen = 0; s.rlIgnoreDef = 0; s.rlBossGauge = 0;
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
                if (!tri && s.rrRole1 == 0) { s.rrRole1 = 1; s.rrLeft += I(T, R_FreePair); }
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
            else if (face == 7)
            {
                if (!tri) s.rlArmorPen += YachtRoleEffects.ShatterPenPair;
                else s.rlIgnoreDef = 1;
                s.rlBossGauge += tri ? YachtRoleEffects.ShatterGaugeTriple : YachtRoleEffects.ShatterGaugePair;
            }
            else if (face == 8) s.rlHeal += I(T, tri ? R_HealTri : R_HealPair) + (s.dieK == AxDie.K_OldCoin ? DiePassives.OldCoinHeal : 0);
            else if (face == 9) s.rlGold += tri ? 30 : 5;
        }

        public static int YachtChunk(ref St s) => FX.Ceil(FX.Mul((float)s.emax, FX.Div(s.rlYachtPct, 100f)));

        // ── 援護軸 (SupportCore) 実戦解決 ──

        /// <summary>戦闘開始時 (OnBattleStart 発火前) の SupportCore 初期化 (開幕効果と軍配の上限充填は敵 OnBattleStart 後の ApplyBattleStart で一括実行)。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T, int sparkFlat, int gatePct, int supplyBlk)
        {
            int ib = T[TI.ItemBase], f = 0;
            for (int c = Band.Role; c < Band.Gold; c++) if (Fx.Owns(ref s, c)) f |= T[ib + TI.I_Flag + c];
            s.rlf = f;
            s.sup = default;
            s.supSmokePend = 0;
            s.supLateBlk = 0;
            s.wiredBlkAdd = 0;
            s.earlyWin = 0;
            s.atkPen = 0;
            s.mugaZero = 0;
            s.sup.items = f;
            s.sup.sparkFlat = sparkFlat;
            s.sup.gatePct = gatePct;
            s.sup.supplyBlk = supplyBlk;
        }

        /// <summary>CombatManager.ApplySupportBattleStart (敵の OnBattleStart 発火直後: 狼煙 → 肩盾 → 歩測器 → 角笛 → 矢束 → 武器 defense 開幕装填 → 種火 → 補給線 → 最後に軍配の上限充填)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ApplyBattleStart(ref St s, ArrayView<int> T, bool isEliteOrBoss, int sparkOpenAmmo, int cardStartAmmo)
        {
            bool hasSupDeck = AxTerm.HasSupportCard(ref s, T);
            bool hasLoadout = s.sup.items != 0 || hasSupDeck || sparkOpenAmmo > 0 || cardStartAmmo > 0 || s.sup.gatePct > 0;
            if (!hasLoadout) return;
            LoadSup(ref s, out var sup);
            var items = sup.items;

            if (SupportCore.Has(items, SupportItems.Beacon))
            {
                if (s.ehp > 0)
                {
                    SupportCore.EnqueueArrows(ref sup, 1, SupportCore.ArrowBase(in sup, SupportCore.BeaconOffset), SupportCore.BeaconPenPct, SupportCore.SrcBeacon);
                    DrainLive(ref s, ref sup, T);
                }
                SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BeaconAmmo, fromOtherRelic: true);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
                Fx.Mark(ref s, Beacon);
            }
            if (SupportCore.Has(items, SupportItems.RivetPauldron))
            {
                s.nbBlock += SupportCore.PauldronStartBlock;
                SupportCore.EnqueueGainAmmo(ref sup, SupportCore.PauldronStartAmmo, fromOtherRelic: true);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
                Fx.Mark(ref s, RivetPauldron);
            }
            if (SupportCore.Has(items, SupportItems.Pedometer))
            {
                int st = s.steps < 0 ? 0 : (s.steps > SupportCore.PedometerMaxSteps ? SupportCore.PedometerMaxSteps : s.steps);
                if (st > 0)
                {
                    if (s.ehp > 0)
                    {
                        SupportCore.EnqueueArrows(ref sup, st, SupportCore.ArrowBase(in sup, SupportCore.PedometerOffset), SupportCore.PedometerPenPct, SupportCore.SrcPedometer);
                        DrainLive(ref s, ref sup, T);
                    }
                    SupportCore.EnqueueGainAmmo(ref sup, st, fromOtherRelic: true);
                    if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
                    Fx.Mark(ref s, Pedometer);
                }
            }
            if (SupportCore.Has(items, SupportItems.Bugle))
            {
                SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BugleStartAmmo, fromOtherRelic: true);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
                Fx.Mark(ref s, Bugle);
            }
            if (SupportCore.Has(items, SupportItems.SpareSheaf) && s.ehp > 0)
            {
                SupportCore.EnqueueArrows(ref sup, 1, SupportCore.ArrowBase(in sup, SupportCore.SpareSheafOffset), SupportCore.SpareSheafPenPct, SupportCore.SrcSpareSheaf);
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, SpareSheaf);
            }
            if (SupportCore.HasSupportLoadout(in sup, hasSupDeck, sparkOpenAmmo, cardStartAmmo) && sup.weaponDef > 0)
            {
                if (sup.weaponDef >= SupportCore.SiegeAmmoBonusMinRaw && SupportCore.Has(items, SupportItems.SiegeCannon))
                    Fx.Mark(ref s, SiegeCannon);
                SupportCore.EnqueueGainAmmo(ref sup, sup.weaponDef, fromOtherRelic: false);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
            }
            if (sparkOpenAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref sup, sparkOpenAmmo, fromOtherRelic: false);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
            }
            if (cardStartAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref sup, cardStartAmmo, fromOtherRelic: false);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
            }
            if (isEliteOrBoss && SupportCore.Has(items, SupportItems.WarFan))
            {
                SupportCore.FillAmmoToCap(ref sup);
                Fx.Mark(ref s, WarFan);
            }
            SaveSup(ref s, ref sup);
        }

        /// <summary>StartCombatInternal 末尾の T0 開幕撃破判定 (CombatManager.cs:866-871)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void CheckBattleStartKill(ref St s, ArrayView<int> T)
        {
            if (s.ehp <= 0 && s.php > 0)
            {
                VescaFx.TryAdvance(ref s, T);
                if (s.ehp <= 0 && s.shp > 0) s.shp = 0;
                if (s.ehp <= 0)
                {
                    s.cPainProc = 0;
                    s.ehp = 0;
                    s.done = 1;
                    CxFx.End(ref s);
                    Fx.Fire(ref s, Fx.TBattleEnd, 0, false, T);
                    s.desperateNow = 0;
                    s.pendingDesperate = 0;
                    BossFx.EndBattle(ref s);
                    Tac.BattleEnd(ref s);
                    RestB.BattleEnd(ref s);
                }
            }
        }

        /// <summary>BeginNewTurn (OnTurnStart の前): ターン内カウンタのリセット。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SupportBeginTurn(ref St s)
        {
            s.supSmokePend = 0;
            s.supLateBlk = 0;
            s.earlyWin = 0;
            LoadSup(ref s, out var sup);
            SupportCore.BeginTurn(ref sup, s.turn);
            SaveSup(ref s, ref sup);
        }

        static bool TryAdvanceVescaMidTurnStart(ref St s, ArrayView<int> T, int boon, ref int enemy, ref int eb, ref int flags)
        {
            if (s.ehp > 0 || s.php <= 0) return false;
            int prevEIdx = s.eIdx;
            VescaFx.TryAdvance(ref s, T);
            if (s.eIdx == prevEIdx) return false;
            s.phaseStart = s.turn;
            int ebNew = TI.EnemyBase + s.eIdx * TI.EnemyStride;
            if (T[ebNew + TI.E_HeavyPeriod] > 0) s.bOff = s.turn - 1 > 0 ? s.turn - 1 : 0;
            s.cx.stageStart = 0;
            if (boon != 0)
            {
                int ss = GameLoop.GateBoons.StageShield(boon);
                if (ss > 0) AxShield.GainTop(ref s, ss, T);
                int sc = GameLoop.GateBoons.StageCharge(boon);
                if (sc > 0) AxCharge.AddCharge(ref s, sc, T);
            }
            enemy = s.eIdx;
            eb = ebNew;
            flags = PairFx.Flags(ref s, T, T[ebNew + TI.E_Flags]);
            return true;
        }

        /// <summary>CombatManager.ApplySupportTurnStart (ApplyGuardCycle の直後・敵予告生成の直前: 無尽の矢筒 +1 → 残響の音叉 → 5 層門 KindRole → 煙幕反映 → 〈天与の才〉常時クランプ → T頭撃破判定)。 敵死亡で即勝利終結したら true。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool ApplyTurnStart(ref St s, ArrayView<int> T, ref int enemy, ref int eb, ref int flags)
        {
            int boon = s.cx.boon;
            int gateAmmo = boon != 0 && GameLoop.GateBoons.RelicKind(boon) == GameLoop.GateBoons.KindRole
                ? GameLoop.GateBoons.SupportTurnAmmo(GameLoop.GateBoons.RelicTier(boon)) : 0;
            if (s.sup.items == 0 && gateAmmo <= 0) return false;
            if (s.ehp <= 0) return false;

            int shotsBefore = s.sup.battleShots;
            LoadSup(ref s, out var sup);
            var items = sup.items;

            if (SupportCore.Has(items, SupportItems.BottomlessQuiver))
            {
                SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BottomlessTurnStartAmmo, fromOtherRelic: false);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
                Fx.Mark(ref s, BottomlessQuiver);
                if (s.ehp <= 0 && TryAdvanceVescaMidTurnStart(ref s, T, boon, ref enemy, ref eb, ref flags))
                {
                    SupportCore.ClearPending(ref sup);
                    sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
                }
            }
            if (s.ehp > 0 && SupportCore.Has(items, SupportItems.TuningFork) && sup.prevTurnDamage >= SupportCore.TuningForkDamageNeed)
            {
                if (SupportCore.EnqueueTuningForkEcho(ref sup) > 0)
                {
                    DrainLive(ref s, ref sup, T);
                    Fx.Mark(ref s, TuningFork);
                    if (s.ehp <= 0 && TryAdvanceVescaMidTurnStart(ref s, T, boon, ref enemy, ref eb, ref flags))
                    {
                        SupportCore.ClearPending(ref sup);
                        sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
                    }
                }
            }
            if (gateAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref sup, gateAmmo, fromOtherRelic: false);
                if (s.ehp > 0) DrainLive(ref s, ref sup, T); else SupportCore.ClearPending(ref sup);
                if (s.ehp <= 0 && TryAdvanceVescaMidTurnStart(ref s, T, boon, ref enemy, ref eb, ref flags))
                {
                    SupportCore.ClearPending(ref sup);
                    sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
                }
            }
            SaveSup(ref s, ref sup);

            if (s.supSmokePend != 0)
            {
                s.supSmokePend = 0;
                float cutRatio = FX.Div((float)SupportCore.SmokeCutPctFor(BossFx.IsHeavy(ref s, T, eb, s.turn)), 100f);
                s.atkCut = FX.Sub(1f, FX.Mul(FX.Sub(1f, s.atkCut), FX.Sub(1f, cutRatio)));
            }

            // [H3] ターン開始時の援護着弾後は常時〈天与の才〉をクランプする
            if (s.sup.battleShots > shotsBefore)
            {
                int cl = VescaFx.ClampHp(ref s, T, s.ehp);
                s.ehp = cl;
                s.ehpCtx = cl;
            }

            if (s.ehp <= 0 && s.php > 0)
            {
                TryAdvanceVescaMidTurnStart(ref s, T, boon, ref enemy, ref eb, ref flags);
                if (s.ehp <= 0)
                {
                    s.cPainProc = 0;
                    s.ehp = 0;
                    if (s.shp > 0) s.shp = 0;
                    s.resolving = 0;
                    s.done = 1;
                    s.earlyWin = 1;
                    CxFx.End(ref s);
                    Fx.Fire(ref s, Fx.TBattleEnd, 0, false, T);
                    s.desperateNow = 0;
                    s.pendingDesperate = 0;
                    BossFx.EndBattle(ref s);
                    Tac.BattleEnd(ref s);
                    RestB.BattleEnd(ref s);
                    return true;
                }
            }
            return false;
        }

        /// <summary>CombatManager.DrainSupportQueueRaw と 1 ダメージ・1 装填・1 ブロック・1 乱数一致の非再帰キュー消化 (PTX の再帰呼び出し輪を作らないよう AddBossGauge は呼び手側で配る)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static SupportCore.StepEffects DrainRaw(ref St s, ref SupportCore.State sup, ArrayView<int> T)
        {
            var fx = default(SupportCore.StepEffects);
            bool resolving = s.resolving != 0;
            // [C4] ResolvingKey == 0 窓 (OnTurnEnd 等) で先行秘宝が s.ehp を削った直後に正本を一本化する
            if (!resolving && s.vCmOn != 0) s.vCmHp = s.ehp;
            sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
            if (s.ehp <= 0)
            {
                SupportCore.ClearPending(ref sup);
                return fx;
            }
            int eb = TI.EnemyBase + s.eIdx * TI.EnemyStride, ef = PairFx.Flags(ref s, T, T[eb + TI.E_Flags]);

            while (s.ehp > 0 && s.vSwap == 0)
            {
                sup.enemyDefense = s.enemyDef > 0 ? s.enemyDef : 0;
                int slitBefore = sup.arrowSlitBlockTurn;

                if (!SupportCore.TryPopNextShot(ref sup, out var shot, ref fx))
                    break;

                if (sup.arrowSlitBlockTurn > slitBefore) Fx.Mark(ref s, ArrowSlit);
                if (shot.kind == SupportShotKind.HeavyCannon && SupportCore.Has(sup.items, SupportItems.SiegeCannon) && shot.ammoConsumed >= SupportCore.SiegeHeavyAmmoNeed)
                    Fx.Mark(ref s, SiegeCannon);
                if (shot.pktTag == SupportCore.PktMirror) Fx.Mark(ref s, TwinMirror);
                if (shot.isNewLapStart) Fx.Mark(ref s, BottomlessQuiver);
                if (shot.pktTag == SupportCore.PktWind) Fx.Mark(ref s, Fletching);
                if (shot.pktTag == SupportCore.PktSheaf) Fx.Mark(ref s, SpareSheaf);
                if (shot.pktTag == SupportCore.PktPan) Fx.Mark(ref s, FlashPan);
                if (shot.pktTag == SupportCore.PktMortar) Fx.Mark(ref s, TwinMortar);
                if (shot.pktTag == SupportCore.PktEcho) Fx.Mark(ref s, TuningFork);

                int d = shot.landed;
                if (shot.isFixedDamage)
                {
                    d = CxFx.Toil(ref s, d);
                }
                else
                {
                    if (d > 0 && s.finalPct != 0)
                        d = (int)((long)d * (100 + s.finalPct) / 100);
                    d = CxFx.Toil(ref s, d);
                    d = BossFx.Taken(ref s, d, T);
                }

                if (d > 0 && VescaFx.RollOrCheckDodge(ref s))
                {
                    if (sup.curRem <= 0) sup.curChaliceRefunds = 0;
                    continue;
                }

                if (d > 0)
                {
                    if (s.epDisabled <= 0)
                    {
                        int prevWon = s.isWon;
                        s.isWon = 1;
                        d = EnemyFx.PreReceiveRaw(ref s, ef, d);
                        d = RestB.PreReceiveRaw(ref s, d);
                        s.isWon = prevWon;
                    }
                    if (!shot.piercedShield && s.vShield > 0 && d > 0)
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
                // [C4][H3] 援護射撃は解決中/解決外を問わず 1 発ごとに〈天与の才〉閾値と Lv9〈鋼の皮膚〉を通す
                int cl = VescaFx.ClampHp(ref s, T, afterHp);
                afterHp = cl < beforeHp ? cl : beforeHp;
                if (afterHp == 0 && Chal.Active(ref s.chal) && !Chal.SteelUsed(ref s.chal) && Chal.HasSteel(s.chal.debT))
                {
                    afterHp = beforeHp < 1 ? beforeHp : 1;
                    Chal.SetSteelUsed(ref s.chal);
                }
                int hpDealt = beforeHp - afterHp;
                s.ehp = afterHp;
                if (DiagGpu.Lane0(ref s) && hpDealt > 0) s.dgSupport += hpDealt;
                if (!resolving)
                {
                    if (s.vCmOn != 0) s.vCmHp = afterHp;
                    s.ehpCtx = afterHp;
                }
                else
                {
                    s.ehpCtx = s.ehpCtx - hpDealt > 0 ? s.ehpCtx - hpDealt : 0;
                }
                if (s.inMirror == 0 && PairFx.Alive(ref s) && hpDealt > 0)
                    s.shp = s.shp - hpDealt > 0 ? s.shp - hpDealt : 0;

                bool spareBefore = sup.spareSheafUsedTurn;
                bool smokeBefore = sup.smokeUsedTurn;
                bool fletchBefore = sup.fletchingActiveTurn;
                bool flashBefore = sup.flashPanUsedTurn;
                bool aliveAfter = s.ehp > 0 && s.vSwap == 0;

                SupportCore.CompleteShotLanding(ref sup, in shot, d, ref fx, targetAlive: aliveAfter);
                if (fx.marshalPctDelta != 0)
                {
                    fx.marshalPctDelta = 0;
                    Fx.Mark(ref s, WarFan);
                }
                if (SupportCore.Has(sup.items, SupportItems.Bugle) && sup.weightedLandedBattle >= SupportCore.BugleEvery) Fx.Mark(ref s, Bugle);
                if (SupportCore.Has(sup.items, SupportItems.Monocle)) Fx.Mark(ref s, Monocle);
                if (SupportCore.Has(sup.items, SupportItems.Chalice)) Fx.Mark(ref s, Chalice);
                if (sup.spareSheafUsedTurn && !spareBefore) Fx.Mark(ref s, SpareSheaf);
                if (sup.smokeUsedTurn && !smokeBefore) Fx.Mark(ref s, SmokeBomb);
                if (sup.fletchingActiveTurn && !fletchBefore) Fx.Mark(ref s, Fletching);
                if (sup.flashPanUsedTurn && !flashBefore) Fx.Mark(ref s, FlashPan);

                if (!aliveAfter)
                {
                    SupportCore.ClearPending(ref sup);
                    break;
                }
            }

            return fx;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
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
                else { s.itemBlock += fx.blockAdd; s.supLateBlk += fx.blockAdd; }
            }
            if (fx.extraDrawNext > 0) s.ts.extraNext += fx.extraDrawNext;
            if (fx.smokeTriggered) s.supSmokePend = 1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static SupportCore.StepEffects DrainLive(ref St s, ref SupportCore.State sup, ArrayView<int> T)
        {
            var fx = DrainRawLive(ref s, ref sup, T);
            ApplyDrainPost(ref s, ref fx);
            return fx;
        }

        /// <summary>効果クラスの Execute (SupportEffects.cs: OnTurnEnd のみ ── 見張りの短弓・鉄鋲の肩盾・照準の歯車)。 所持順に Fx.Fire から呼ばれる。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            LoadSup(ref s, out var sup);
            switch (code)
            {
                case RivetPauldron:
                    if (s.kPreDef > 0)
                    {
                        if (s.ehp > 0)
                        {
                            SupportCore.EnqueueArrows(ref sup, 1, SupportCore.ArrowBase(in sup, SupportCore.PauldronOffset), SupportCore.PauldronPenPct, SupportCore.SrcRivetPauldron);
                            DrainInEffect(ref s, ref sup, T);
                            Fx.Mark(ref s, RivetPauldron);
                        }
                        else if (s.vCmOn != 0) s.vCmHp = s.ehp;
                    }
                    break;
                case WatchBow:
                    if (sup.watchBowArmedTurn)
                    {
                        sup.watchBowArmedTurn = false;
                        if (s.ehp > 0)
                        {
                            SupportCore.EnqueueArrows(ref sup, 1, SupportCore.ArrowBase(in sup, SupportCore.WatchBowOffset), SupportCore.WatchBowPenPct, SupportCore.SrcWatchBow);
                            DrainInEffect(ref s, ref sup, T);
                        }
                        else if (s.vCmOn != 0) s.vCmHp = s.ehp;
                        Fx.Mark(ref s, WatchBow);
                    }
                    break;
                case AimGear:
                    if (!sup.heavyFiredTurn)
                    {
                        SupportCore.EnqueueGainAmmo(ref sup, SupportCore.AimGearAmmo, fromOtherRelic: true);
                        if (s.ehp > 0) DrainInEffect(ref s, ref sup, T);
                        else { SupportCore.ClearPending(ref sup); if (s.vCmOn != 0) s.vCmHp = s.ehp; }
                        int ap = sup.aimPct + SupportCore.AimGearPctAdd;
                        sup.aimPct = ap < SupportCore.AimGearPctMax ? ap : SupportCore.AimGearPctMax;
                        Fx.Mark(ref s, AimGear);
                    }
                    break;
            }
            SaveSup(ref s, ref sup);
        }

        /// <summary>主攻撃の撃が当たった直後の ①〈腰だめの矢筒〉→ ②〈轟きの鉄球〉→ ③〈二連の臼砲〉自力重砲 → ④〈導火の火皿〉自力散弾 発火 (CombatManager.Turn.cs:1464-1494)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OnAttackHit(ref St s, ArrayView<int> T)
        {
            if (s.ehp <= 0 || (s.sup.items & (int)(SupportItems.HipQuiver | SupportItems.IronBall | SupportItems.TwinMortar | SupportItems.FlashPan)) == 0) return;
            LoadSup(ref s, out var sup);
            if (SupportCore.TryEnqueueHipQuiverOnAttackHit(ref sup) > 0)
            {
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, HipQuiver);
            }
            if (s.ehp > 0 && SupportCore.TryEnqueueHeavyCannon(ref sup, out int heavyBlk) > 0)
            {
                s.itemBlock += heavyBlk;
                s.supLateBlk += heavyBlk;
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, IronBall);
            }
            if (s.ehp > 0 && SupportCore.TryEnqueueTwinMortarSelfHeavy(ref sup) > 0)
            {
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, TwinMortar);
            }
            if (s.ehp > 0 && SupportCore.TryEnqueueFlashPanSelf(ref sup, out int panGauge) > 0)
            {
                if (panGauge > 0)
                {
                    if (BossFx.Enabled(ref s)) s.bFired |= BossFx.FItemGauge;
                    BossFx.AddGauge(ref s, T, s.bEb, panGauge, false);
                }
                DrainLive(ref s, ref sup, T);
                Fx.Mark(ref s, FlashPan);
            }
            SaveSup(ref s, ref sup);
        }

        /// <summary>〈制圧の煙幕弾〉による当該ターンの敵直接攻撃 (主・副・防御前) の即時スケーリング。</summary>
        public static void ScaleEnemyAtkBySmoke(ref St s, bool heavyTurn, ref int atk, ref int atkPreDef)
        {
            float smokeMul = FX.Div((float)(100 - SupportCore.SmokeCutPctFor(heavyTurn)), 100f);
            int a1 = FX.RoundEven(FX.Mul((float)atk, smokeMul));
            atk = a1 > 0 ? a1 : 0;
            int ap1 = FX.RoundEven(FX.Mul((float)atkPreDef, smokeMul));
            atkPreDef = ap1 > 0 ? ap1 : 0;
            int a2 = FX.RoundEven(FX.Mul((float)s.sAtk, smokeMul));
            s.sAtk = a2 > 0 ? a2 : 0;
            int ap2 = FX.RoundEven(FX.Mul((float)s.sPre, smokeMul));
            s.sPre = ap2 > 0 ? ap2 : 0;
        }

        /// <summary>配線の後に遅れて発火した〈制圧の煙幕弾〉の敵攻撃カット (CombatManager.Turn.cs:1614-1623)。</summary>
        public static bool ApplySmokePending(ref St s, ArrayView<int> T, int eb, ref int atk, ref int atkPreDef)
        {
            if (s.supSmokePend == 0) return false;
            s.supSmokePend = 0;
            ScaleEnemyAtkBySmoke(ref s, BossFx.IsHeavy(ref s, T, eb, s.turn), ref atk, ref atkPreDef);
            return true;
        }

        /// <summary>実戦の配線フェーズ通常発動 1 枚解決 (CombatManager.Terminals.cs:316 RunCard ── 再起動では呼ばず、専用カード効果も常に 1 回固定)。 cardKind: 1 = ReloadStand, 2 = CommandArrow, 0 = その他。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RunCardLive(ref St s, ref SupportCore.State sup, ArrayView<int> T, int cardKind, bool upgraded, int sum, ref SupportCore.StepEffects liveFx)
        {
            if (s.ehp <= 0 || sup.turnShotsFired >= SupportCore.HardShotFusePerTurn) return;
            if (sup.items != SupportItems.None)
            {
                if (SupportCore.Has(sup.items, SupportItems.PowderPouch) && sup.turn > 0 && !sup.pouchFirstUsedTurn) Fx.Mark(ref s, PowderPouch);
                SupportCore.EnqueueGainAmmo(ref sup, 1, fromOtherRelic: false);
                var fx0 = DrainRawLive(ref s, ref sup, T);
                liveFx.Merge(in fx0);
                if (s.ehp <= 0) return;
            }
            if (cardKind == 1) // ReloadStand
            {
                int halfUp = (sum + 1) / 2;
                int gain = upgraded
                    ? (halfUp + SupportCore.ReloadStandUpBonus < SupportCore.ReloadStandMaxUp ? halfUp + SupportCore.ReloadStandUpBonus : SupportCore.ReloadStandMaxUp)
                    : (halfUp < SupportCore.ReloadStandMax ? halfUp : SupportCore.ReloadStandMax);
                if (gain >= SupportCore.SiegeAmmoBonusMinRaw && SupportCore.Has(sup.items, SupportItems.SiegeCannon)) Fx.Mark(ref s, SiegeCannon);
                SupportCore.EnqueueGainAmmo(ref sup, gain, fromOtherRelic: false);
                var fx1 = DrainRawLive(ref s, ref sup, T);
                liveFx.Merge(in fx1);
                if (s.ehp <= 0) return;
            }
            else if (cardKind == 2 && s.ehp > 0) // CommandArrow
            {
                int maxSpend = upgraded ? SupportCore.CommandArrowMaxSpendUp : SupportCore.CommandArrowMaxSpend;
                int spend = sup.ammo < maxSpend ? sup.ammo : maxSpend;
                if (spend > 0)
                {
                    sup.ammo -= spend;
                    int shots = spend * SupportCore.CommandArrowShotsPerAmmo;
                    int bp = SupportCore.ArrowBase(in sup, upgraded ? SupportCore.CommandArrowUpOffset : SupportCore.CommandArrowOffset);
                    SupportCore.EnqueueSpendArrows(ref sup, shots, bp, SupportCore.CommandArrowPenPct, isNewLap: false, sourceId: SupportCore.SrcCommandArrow);
                    var fx2 = DrainRawLive(ref s, ref sup, T);
                    liveFx.Merge(in fx2);
                    if (s.ehp <= 0) return;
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

        /// <summary>実戦の配線条件秘宝 + Resolve 見込みとの差分補正 (CombatManager.Terminals.cs:380-425)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void FinishWiredLive(ref St s, ref SupportCore.State sup, ArrayView<int> T,
            int totalAct, int atkAct, int nonAtkAct, int blkAct, int unallocated,
            int wiredBlkAdded, int wiredDrawAdded, ref SupportCore.StepEffects liveFx, ref int blockAdd)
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
                SupportCore.EnqueueArrows(ref sup, SupportCore.SignalTagShots, SupportCore.ArrowBase(in sup, SupportCore.SignalTagOffset), SupportCore.SignalTagPenPct, SupportCore.SrcSignalTag);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                if (s.ehp > 0) { SupportCore.EnqueueGainAmmo(ref sup, SupportCore.SignalTagAmmo, fromOtherRelic: true); fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx); }
                Fx.Mark(ref s, SignalTag);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.Bandolier) && !sup.bandolierUsedTurn && atkAct >= SupportCore.BandolierAttackCardsNeed)
            {
                sup.bandolierUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, 1, SupportCore.ArrowBase(in sup, SupportCore.BandolierOffset), SupportCore.BandolierPenPct, SupportCore.SrcBandolier);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                if (s.ehp > 0)
                {
                    if (SupportCore.Has(sItems, SupportItems.SiegeCannon)) Fx.Mark(ref s, SiegeCannon);
                    SupportCore.EnqueueGainAmmo(ref sup, SupportCore.BandolierAmmo, fromOtherRelic: true);
                    fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                }
                Fx.Mark(ref s, Bandolier);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.HammerBuckle) && !sup.hammerBuckleUsedTurn && totalAct >= SupportCore.HammerBuckleCardsNeed)
            {
                sup.hammerBuckleUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, SupportCore.HammerBuckleShots, SupportCore.ArrowBase(in sup, SupportCore.HammerBuckleOffset), SupportCore.HammerBucklePenPct, SupportCore.SrcHammerBuckle);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                Fx.Mark(ref s, HammerBuckle);
            }
            if (s.ehp > 0 && SupportCore.Has(sItems, SupportItems.PowderPouch) && !sup.pouchActionUsedTurn && (s.rrTurn > 0 || unallocated > 0))
            {
                sup.pouchActionUsedTurn = true;
                SupportCore.EnqueueArrows(ref sup, 1, SupportCore.ArrowBase(in sup, SupportCore.PouchOffset), SupportCore.PouchPenPct, SupportCore.SrcPowderPouch);
                var fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                if (s.ehp > 0)
                {
                    if (SupportCore.Has(sItems, SupportItems.SiegeCannon)) Fx.Mark(ref s, SiegeCannon);
                    SupportCore.EnqueueGainAmmo(ref sup, SupportCore.PouchAmmo, fromOtherRelic: true);
                    fx = DrainRawLive(ref s, ref sup, T); liveFx.Merge(in fx);
                }
                Fx.Mark(ref s, PowderPouch);
            }

            // [H2] プレビュー用 blockAdd から見込み援護ブロックを引き戻し、実測 liveFx.blockAdd を s.itemBlock へ一本化する
            if (wiredBlkAdded > 0)
            {
                blockAdd -= wiredBlkAdded;
                if (blockAdd < 0) blockAdd = 0;
            }
            if (liveFx.blockAdd > 0)
                s.itemBlock += liveFx.blockAdd;
            int drawDelta = liveFx.extraDrawNext - wiredDrawAdded;
            if (drawDelta != 0)
            {
                int nd = s.ts.extraNext + drawDelta;
                s.ts.extraNext = nd > 0 ? nd : 0;
            }
        }

        // ── 純粋予測 (Resolve の 6d: TerminalCards.ApplySupportWiringAndForecast と完全一致) ──

        /// <summary>純粋計算のカード通常発動 1 枚解決 (SupportCore.QueueCardActivation の文字列なし版 ── 再起動非適用・専用カード常に 1 回固定)。 cardKind: 1 = ReloadStand, 2 = CommandArrow, 0 = その他。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void QueueCardPure(ref SupportCore.State sup, int cardKind, bool upgraded, int sum, ref int simHp, ref SupportCore.StepEffects totalFx)
        {
            if (simHp <= 0 || sup.turnShotsFired >= SupportCore.HardShotFusePerTurn) return;
            if (sup.items != SupportItems.None)
            {
                SupportCore.EnqueueGainAmmo(ref sup, 1, fromOtherRelic: false);
                var fx0 = SupportCore.DrainPure(ref sup, ref simHp);
                totalFx.Merge(in fx0);
                if (simHp <= 0) return;
            }
            if (cardKind == 1)
            {
                int halfUp = (sum + 1) / 2;
                int gain = upgraded
                    ? (halfUp + SupportCore.ReloadStandUpBonus < SupportCore.ReloadStandMaxUp ? halfUp + SupportCore.ReloadStandUpBonus : SupportCore.ReloadStandMaxUp)
                    : (halfUp < SupportCore.ReloadStandMax ? halfUp : SupportCore.ReloadStandMax);
                SupportCore.EnqueueGainAmmo(ref sup, gain, fromOtherRelic: false);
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
                    int bp = SupportCore.ArrowBase(in sup, upgraded ? SupportCore.CommandArrowUpOffset : SupportCore.CommandArrowOffset);
                    SupportCore.EnqueueSpendArrows(ref sup, shots, bp, SupportCore.CommandArrowPenPct, isNewLap: false, sourceId: SupportCore.SrcCommandArrow);
                    var fx2 = SupportCore.DrainPure(ref sup, ref simHp);
                    totalFx.Merge(in fx2);
                    if (simHp <= 0) return;
                }
            }
            SupportCore.QueueMetronomeOnCard(ref sup);
            var fx3 = SupportCore.DrainPure(ref sup, ref simHp);
            totalFx.Merge(in fx3);
        }

        /// <summary>6d の後半 (配線条件秘宝 → ブロック/ドロー/煙幕 → ForecastAttackHitTriggersPure)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void FinishSupport6d(ref SupportCore.State sup, int totalAct, int atkAct, int nonAtkAct, int blkAct,
            bool rerolled, int unallocated, bool heavyTurn, int attackHitsCount, ref int simHp, ref SupportCore.StepEffects wiredFx,
            out int supBlk, out int supDraw, out int supSmokePct, out int ammoAfter, out int forecastShots, out int forecastDmg,
            out int postHitBlk, out int postHitSmokePct)
        {
            SupportCore.ResolvePostWiringConditionsPure(ref sup, totalAct, atkAct, nonAtkAct, blkAct, rerolled, unallocated, ref simHp, ref wiredFx);
            int wiredBlk = wiredFx.blockAdd;
            bool wiredSmoke = wiredFx.smokeTriggered;
            supBlk = wiredBlk > 0 ? wiredBlk : 0;
            supDraw = wiredFx.extraDrawNext > 0 ? wiredFx.extraDrawNext : 0;
            supSmokePct = wiredSmoke ? SupportCore.SmokeCutPctFor(heavyTurn) : 0;
            ammoAfter = sup.ammo;
            SupportCore.ForecastAttackHitTriggersPure(ref sup, attackHitsCount, ref simHp, ref wiredFx);
            forecastShots = wiredFx.shotsFired;
            forecastDmg = wiredFx.totalLanded;
            int phb = wiredFx.blockAdd - wiredBlk;
            postHitBlk = phb > 0 ? phb : 0;
            postHitSmokePct = (!wiredSmoke && wiredFx.smokeTriggered) ? SupportCore.SmokeCutPctFor(heavyTurn) : 0;
        }

        /// <summary>基本山札 5 枚 (term = false) の 6d 純粋予測 (SuperWire.ChoosePrepped 用 ── 再起動は援護を発火しない)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Support6dBasic(ref St s, int aFired, int bFired, int cFired, int nRbA,
            int unallocated, int enemyHp, bool heavyTurn,
            out int ammo0, out int ammo1, out int supBlk, out int supDraw, out int supSmokePct, out int supShots, out int supDmg,
            out int supPostBlk, out int supPostSmokePct)
        {
            ammo0 = s.sup.ammo; ammo1 = ammo0; supBlk = 0; supDraw = 0; supSmokePct = 0; supShots = 0; supDmg = 0; supPostBlk = 0; supPostSmokePct = 0;
            if (s.sup.items == 0 && s.sup.supplyBlk == 0) return;
            LoadSup(ref s, out var sup);
            if (Fx.Owns(ref s, AxWeapon.Muga) && aFired >= 2) sup.weaponAtk = 0;
            if (sup.turn <= 0) sup.turn = s.turn > 0 ? s.turn : 1;
            int simHp = enemyHp > 0 ? enemyHp : int.MaxValue;
            var wiredFx = default(SupportCore.StepEffects);
            int firedCards = aFired + bFired + cFired;
            for (int i = 0; i < firedCards; i++)
                QueueCardPure(ref sup, 0, false, 0, ref simHp, ref wiredFx);
            int totalAct = firedCards;
            int atkAct = aFired;
            int blkAct = bFired;
            int nonAtkAct = totalAct - atkAct;
            int forecastHits = aFired > 0 ? aFired + nRbA : 0;
            FinishSupport6d(ref sup, totalAct, atkAct, nonAtkAct, blkAct, s.rrTurn > 0, unallocated, heavyTurn, forecastHits,
                ref simHp, ref wiredFx, out supBlk, out supDraw, out supSmokePct, out ammo1, out supShots, out supDmg,
                out supPostBlk, out supPostSmokePct);
        }

        /// <summary>基本山札 5 枚 (term = false) の実戦配線解決 (SimKernel.TurnBasicWire 用)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ApplyWiredBasic(ref St s, ArrayView<int> T, int aFired, int bFired, int cFired, int nRbA,
            int unallocated, bool heavyTurn, ref int blockAdd, ref int atk, ref int atkPreDef)
        {
            if (s.sup.items == 0 && s.sup.supplyBlk == 0) return;
            Support6dBasic(ref s, aFired, bFired, cFired, nRbA, unallocated, s.ehp, heavyTurn,
                out _, out _, out int supBlk, out int supDraw, out _, out _, out _, out _, out _);
            if (supBlk > 0) blockAdd += supBlk;
            if (supDraw > 0) s.ts.extraNext += supDraw;

            if (Fx.Owns(ref s, AxWeapon.Muga) && aFired >= 2) s.mugaZero = 1;
            LoadSup(ref s, out var sup);
            var liveFx = default(SupportCore.StepEffects);
            int firedCards = aFired + bFired + cFired;
            for (int i = 0; i < firedCards; i++)
                RunCardLive(ref s, ref sup, T, 0, false, 0, ref liveFx);
            int totalAct = firedCards;
            int atkAct = aFired;
            int blkAct = bFired;
            int nonAtkAct = totalAct - atkAct;
            FinishWiredLive(ref s, ref sup, T, totalAct, atkAct, nonAtkAct, blkAct, unallocated, supBlk, supDraw, ref liveFx, ref blockAdd);
            SaveSup(ref s, ref sup);

            if (liveFx.smokeTriggered)
                ScaleEnemyAtkBySmoke(ref s, heavyTurn, ref atk, ref atkPreDef);
        }

        // ── BOT 評価 (AutoRunner.Terminals.cs の SupportGaugeEstimate / SightSupport と 1-bit 一致) ──

        public static int GaugeEst(ref St s, int forecastDmg, int ammoAfter, int hits)
        {
            uint si = (uint)s.sup.items;
            if (si == 0u) return 0;
            int fl = s.sup.fl;
            int g = 0;
            if ((si & (uint)SupportItems.SpareSheaf) != 0u && (fl & FL_Spare) == 0 && s.sup.sheafProg + forecastDmg >= SupportCore.SpareSheafDamageNeed)
                g += SupportCore.SpareSheafBossGauge;
            bool ironHeavy = (si & (uint)SupportItems.IronBall) != 0u && (fl & FL_Iron) == 0 && hits > 0 && ammoAfter >= SupportCore.IronBallMinAmmo;
            bool mortarHeavy = !ironHeavy && (si & (uint)SupportItems.TwinMortar) != 0u && (fl & (FL_Heavy | FL_TwinMortarSelf)) == 0 && hits > 0 && ammoAfter >= SupportCore.TwinMortarSelfMinAmmo;
            bool heavy = ironHeavy || mortarHeavy;
            if (heavy && (si & (uint)SupportItems.SiegeCannon) != 0u && ammoAfter >= SupportCore.SiegeHeavyAmmoNeed)
                g += SupportCore.SiegeHeavyBossGauge;
            if ((si & (uint)SupportItems.FlashPan) != 0u && (fl & FL_FlashPan) == 0 && hits > 0 && (heavy || ((fl & FL_Heavy) == 0 && ammoAfter >= SupportCore.FlashPanSelfAmmoCost)))
                g += SupportCore.FlashPanBossGauge;
            return g;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SightSupport(ref St s, int aHits, int aCards, int blkFired, int ammoBefore, int ammoAfter, int forecastShots, int forecastDmg,
            ref float sightFlat, ref int extraDmg, out int supHold)
        {
            supHold = 0;
            if (s.sup.items == 0 && forecastDmg <= 0 && ammoAfter == ammoBefore) return;
            LoadSup(ref s, out var sup);
            if (Fx.Owns(ref s, AxWeapon.Muga) && aCards >= 2) sup.weaponAtk = 0;
            var si = sup.items;
            if ((si & SupportItems.WatchBow) != 0 && !sup.watchBowArmedTurn && blkFired > 0)
            {
                int wbRaw = SupportCore.CalcShotDamage(in sup, SupportCore.ArrowBase(in sup, SupportCore.WatchBowOffset), SupportShotKind.Arrow, 0, 0);
                int wbLand = SupportCore.VsDefense(wbRaw, sup.enemyDefense, si, SupportCore.WatchBowPenPct, sup.weaponPen);
                sightFlat = FX.Add(sightFlat, (float)wbLand);
            }
            bool eDown = (s.wFl & 1) != 0;
            bool ironFires = (si & SupportItems.IronBall) != 0 && !sup.ironBallUsedTurn && aHits > 0 && ammoAfter >= SupportCore.IronBallMinAmmo;
            bool mortarSelfFires = !ironFires && (si & SupportItems.TwinMortar) != 0 && !sup.heavyFiredTurn && !sup.twinMortarSelfFiredTurn && aHits > 0 && ammoAfter >= SupportCore.TwinMortarSelfMinAmmo;
            bool heavyFires = ironFires || mortarSelfFires;
            int hitSpend = 0;
            if (ironFires)
                hitSpend = ammoAfter;
            else if (mortarSelfFires)
                hitSpend = ((si & SupportItems.SiegeCannon) != 0 && ammoAfter >= SupportCore.SiegeHeavyAmmoNeed) ? SupportCore.SiegeHeavyAmmoNeed : SupportCore.TwinMortarSelfMinAmmo;
            else if ((si & SupportItems.FlashPan) != 0 && !sup.heavyFiredTurn && !sup.flashPanUsedTurn && aHits > 0 && ammoAfter >= SupportCore.FlashPanSelfAmmoCost)
                hitSpend = SupportCore.FlashPanSelfAmmoCost;
            int endAmmo = ammoAfter - hitSpend > 0 ? ammoAfter - hitSpend : 0;
            if ((si & SupportItems.AimGear) != 0 && !heavyFires && !sup.heavyFiredTurn)
            {
                int capA = SupportCore.AmmoCap(si);
                int rawGain = SupportCore.AimGearAmmo + ((si & SupportItems.SiegeCannon) != 0 ? SupportCore.SiegeAmmoBonusAdd : 0);
                int gainA = endAmmo + rawGain > capA ? capA - endAmmo : rawGain;
                if (gainA > 0) endAmmo += gainA;
                if ((si & SupportItems.BottomlessQuiver) != 0 && endAmmo >= SupportCore.BottomlessAmmoCost)
                {
                    endAmmo -= SupportCore.BottomlessAmmoCost;
                    int bqRaw = SupportCore.CalcShotDamage(in sup, SupportCore.ArrowBase(in sup, SupportCore.BottomlessOffset), SupportShotKind.Arrow, 0, 0);
                    int bqLand = SupportCore.VsDefense(bqRaw, sup.enemyDefense, si, SupportCore.BottomlessPenPct, sup.weaponPen);
                    sightFlat = FX.Add(sightFlat, (float)(bqLand * SupportCore.BottomlessShots));
                }
                if ((si & SupportItems.IronBall) != 0 && sup.aimPct < SupportCore.AimGearPctMax && !eDown && endAmmo >= SupportCore.IronBallMinAmmo)
                    sightFlat = FX.Add(sightFlat, FX.Mul(0.25f, (float)SupportCore.IronBallHeavyBase(in sup, endAmmo)));
                else if ((si & SupportItems.TwinMortar) != 0 && sup.aimPct < SupportCore.AimGearPctMax && !eDown && endAmmo >= SupportCore.TwinMortarSelfMinAmmo)
                {
                    int mCons = ((si & SupportItems.SiegeCannon) != 0 && endAmmo >= SupportCore.SiegeHeavyAmmoNeed) ? SupportCore.SiegeHeavyAmmoNeed : SupportCore.TwinMortarSelfMinAmmo;
                    sightFlat = FX.Add(sightFlat, FX.Mul(0.25f, (float)SupportCore.TwinMortarHeavyBase(in sup, mCons)));
                }
            }
            int ammoDelta = endAmmo - ammoBefore;
            if ((si & (SupportItems.IronBall | SupportItems.TwinMortar)) != 0)
            {
                if (ammoDelta != 0)
                {
                    float perAmmo = (si & SupportItems.SiegeCannon) != 0 ? 6.5f
                        : ((si & (SupportItems.IronBall | SupportItems.TwinMortar)) == (SupportItems.IronBall | SupportItems.TwinMortar) ? 5.5f
                        : ((si & SupportItems.FlashPan) != 0 ? 5.0f : 4.5f));
                    sightFlat = FX.Add(sightFlat, FX.Mul((float)ammoDelta, perAmmo));
                }
            }
            else if ((si & (SupportItems.Metronome | SupportItems.BottomlessQuiver)) != 0)
            {
                if (ammoDelta != 0)
                    sightFlat = FX.Add(sightFlat, FX.Mul((float)ammoDelta, (si & SupportItems.TwinMirror) != 0 ? 3.25f : 2.5f));
            }
            else if ((si & SupportItems.FlashPan) != 0)
            {
                if (ammoDelta != 0)
                    sightFlat = FX.Add(sightFlat, FX.Mul((float)ammoDelta, 2.0f));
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
            if ((si & SupportItems.BottomlessQuiver) != 0)
            {
                bool readyBefore = ammoBefore >= SupportCore.BottomlessAmmoCost;
                bool readyAfter = endAmmo >= SupportCore.BottomlessAmmoCost;
                if (readyAfter && !readyBefore) sightFlat = FX.Add(sightFlat, 3f);
            }
            if ((si & (SupportItems.IronBall | SupportItems.TwinMortar)) != 0
                && (si & SupportItems.AimGear) != 0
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
            h = h * 31 + s.sup.battleShots;
            h = h * 31 + s.sup.landedBattle;
            h = h * 31 + s.sup.turnDmg;
            h = h * 31 + s.sup.aimPct;
            return h;
        }
    }
}
