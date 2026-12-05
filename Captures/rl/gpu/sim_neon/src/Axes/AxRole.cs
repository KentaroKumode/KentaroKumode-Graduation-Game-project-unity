// 第 3 波: 役の判定と効果の全部 (目 1〜9 × 2 個そろい / ゾロ目・連なり) と、 役の軸 13 品 (ref_root の RoleEffects.cs 4 クラス + TerminalCards の RoleItems の旗 8 個 +
//   CombatManager.ResolveRoles が読む 3 品〈曇りの合わせ鏡〉〈宿命の音叉〉〈万象の賽盆〉)。
// 行の対応 (ref_root/Assets/Scripts):
//   判定 = CombatSystem/YachtRoles.cs Evaluate・IsRun / TerminalCards.cs:1329 RoleOf・:1360 UpgradePair (〈凶運〉の封じは 0 = 起動時と戦闘ごとに確かめた)
//   効果 = CombatSystem/YachtRoleEffects.cs:90-157 ApplyCore・:165 FireYacht・:191 TurnsToRetreatOneStage
//   適用 = CombatManager.Mechanics.cs:444-513 ResolveRoles (〈宿命の音叉〉→ 立った役 → 〈曇りの合わせ鏡〉→ OnRoleFired → 役の回数)・:270 DecideOmniPair (振った後・予告の前)
//   読む所 = Turn.cs:637 〈封じ・対〉/ :813 端子の被ダメ −% と〈守り〉の掛け合わせ / :817 〈癒し〉/ :1064 ApplyRoleExtraDamage〈追撃〉/ :1273〈極〉/ :1352〈封じ・揃〉の行動不能 /
//            :1440・1622 ApplyRoleGuard〈守り〉/ PassiveSkillManager.cs:637 forceCritical〈攻め・揃〉/ CombatContext.cs:1094 roleBlockNext → 品のブロック
//   端子 = TerminalCards.cs:999 連なりの賽の倍化 / :1297 ApplyRoleItems (6d) / CombatManager.Terminals.cs:212・260・263 (別枠の倍率・貫通・与ダメ % の池)
//   BOT = AutoRunner.Terminals.cs:149-150 (ws.damageMul・outPctAdd・armorPen)・Combat.cs:684-693・740 (ReadOutOneHit の池・別枠・貫通)。 役そのものの効果は配線の後なので BOT は見ない
// 出来事の並べ替え: OnRoleFired は ResolveRoles の輪の中 (1 ターンに役は高々 1 つ) で、 鳴らした後に読むのは役の回数と〈宿命の音叉〉の最後のターンだけ。
//   OnRoleFired を聞く品 (〈揃いのメトロノーム〉〈小口の錠前〉) はそのどちらも書かないので、 本物と同じ位置で Fire する (並べ替えない)。
// 第 4 波 (振り直し・AxReroll): 無料の振り直し (〈特別・対〉+2・〈曇りの合わせ鏡〉〈揃いのメトロノーム〉〈負け越しの賽〉+1 = s.nbFree・〈擦り切れた賽袋〉は戦闘の最初の 1 回) と
//   6d の振り直したターンの枝 (〈擦り切れた賽袋〉のブロック・〈追撃の弾帯〉・〈轟きの鉄球〉の他の役) は s.rrTurn (rerollsThisTurn) を読む。
//   手札 +1 (〈揃いのメトロノーム〉〈小口の錠前〉) は s.ts.extraNext (山札の extraDrawNext・初めの山札だけなら引く物が無い・端子の流れで効く)。 役〈富〉はゴールド (戦闘の外)。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int rlf;                                     // RoleItems の旗 (6d・TerminalBattleState.roleItems)
        public int rlNow;                                   // このターンに立つ役 (RoleKind + 1・0 = なし・〈万象の賽盆〉の格上げ込み = TerminalCards.RoleOf)
        public int rlFate, rlFateLast, rlOmniT, cOmni;      // ctx.accumulatedValues の role.fate / role.fateLast / role.omniTurn [persistent]・"role.omni" の連番なしのキーのカウンタ
        public int rlFiredN, rlFiredK;                      // firedRolesThisTurn の数と最後の役 [perTurn]
        // RoleOutcome (ResolveRoles の戻り値・このターンだけ)
        public int rlYacht, rlExtraTrue, rlGuard, rlHeal;
        public float rlYachtPct, rlExtra;
        public int rlGold;                                  // [まとめ 9] 役〈富〉の勝利報酬 +% (run.roleGoldBonusPct・戦闘の頭で 0・CombatBridge.Finish がランへ) [persistent]
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxRole.Tables.cs。</summary>
    public static partial class AxRole
    {
        // 品の番号 (帯 Band.Role = 224..255)。 224〜231 = RoleItems の旗の順 (TerminalCards.cs:66)・232〜 = ResolveRoles が読む品と効果クラスの品
        public const int WoodTag = 224, NotchBoard = 225, Chipped = 226, Gear = 227, Clapper = 228, Thunder = 229, Bloodmark = 230, Bag = 231,
            Mirror = 232, Fate = 233, Omni = 234, Losing = 235, Conduit = 236;
        /// <summary>RoleKind.Straight (連なり)。 目の役は (目 − 1) × 2 + (ゾロ目なら 1)。</summary>
        public const int Straight = (int)RoleKind.Straight;
        /// <summary>I_Role の中の位置 (AxRole.Tables)。 float はビット。</summary>
        public const int R_Straight = 0, R_HealBonus = 1, R_OmniLo = 2, R_OmniHi = 3, R_OmniThr = 4, R_Cut = 5, R_AtkPair = 6, R_AtkTri = 7, R_PurPair = 8, R_PurTri = 9,
            R_GuardPair = 10, R_GuardTri = 11, R_ChargePair = 12, R_HealPair = 13, R_HealTri = 14, R_Delay = 15, R_Seal = 16, R_FreePair = 17, R_Size = 18;   // R_FreePair = 第 4 波

        static int RB(ArrayView<int> T) => T[TI.ItemBase] + TI.I_Role;
        static int I(ArrayView<int> T, int k) => T[RB(T) + k];
        static float F(ArrayView<int> T, int k) => Interop.IntAsFloat((uint)I(T, k));

        public static bool IsBig(int k) => k == Straight || (k & 1) == 1;
        static int FaceOf(int k) => k == Straight ? 0 : k / 2 + 1;              // TerminalCards.FaceOfRole (連なりは 0)
        static bool FaceIn(int faces, int face) => face > 0 && ((faces >> face) & 1) != 0;

        /// <summary>YachtRoles.IsRun (3 つの目が連番)。</summary>
        public static bool IsRun(int nd, int a, int b, int c)
        {
            if (nd != 3) return false;
            int lo = a < b ? (a < c ? a : c) : (b < c ? b : c), hi = a > b ? (a > c ? a : c) : (b > c ? b : c);
            return a != b && b != c && a != c && hi - lo == 2;
        }

        /// <summary>TerminalCards.RoleOf (封じ 0): 振った目で立つ役 (RoleKind・−1 = なし)。 連なりは連なりの賽の時だけ。 asTriple = 〈万象の賽盆〉の格上げ。</summary>
        public static int RoleOf(int nd, int d0, int d1, int d2, bool straight, bool asTriple)
        {
            if (nd < 2) return -1;
            if (straight && IsRun(nd, d0, d1, d2)) return Straight;
            int v = 0, cnt = 0;   // Evaluate: 目の並びで最初に 2 つ以上そろった目 (3 つの目では高々 1 つ)
            if (nd == 2) { if (d0 == d1) { v = d0; cnt = 2; } }
            else if (d0 == d1 || d0 == d2) { v = d0; cnt = 1 + (d0 == d1 ? 1 : 0) + (d0 == d2 ? 1 : 0); }
            else if (d1 == d2) { v = d1; cnt = 2; }
            if (cnt < 2 || v < GameLoop.DiceFaceParts.MinFace || v > GameLoop.DiceFaceParts.MaxFace) return -1;
            return (v - 1) * 2 + (cnt >= 3 || asTriple ? 1 : 0);
        }

        /// <summary>戦闘の始め (BeginTerminalDeck の旗)。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], f = 0;
            for (int c = Band.Role; c < Band.Gold; c++) if (Fx.Owns(ref s, c)) f |= T[ib + TI.I_Flag + c];
            s.rlf = f;
        }

        /// <summary>DecideOmniPair (Mechanics.cs:270・振った後・予告の前) とこのターンに立つ役 (s.rlNow)。 役の回数はこのターンの分を足す前。</summary>
        public static void Decide(ref St s, int nd, int d0, int d1, int d2, ArrayView<int> T)
        {
            bool straight = s.dieK == AxDie.K_Straight;
            if (Fx.Owns(ref s, Omni))
            {
                int k = RoleOf(nd, d0, d1, d2, straight, false);
                if (k >= 0 && !IsBig(k))
                {
                    int n = s.ts.roleCount;
                    bool full = n >= CombatManager.OmniNeedFull, mid = n >= CombatManager.OmniNeedMid;   // OmniPairChance: 1 / OmniPctMid / 0
                    bool hit = full;
                    if (!full && mid)
                    {
                        ulong fnv = (ulong)(uint)I(T, R_OmniLo) | ((ulong)(uint)I(T, R_OmniHi) << 32);
                        hit = (int)(SimKernel.Draw(s.salt, fnv, s.cOmni++) >> 40) < I(T, R_OmniThr);   // GameRng.Chance(p, "role.omni") (100% の時は引かない)
                    }
                    if (hit) { s.rlOmniT = s.turn; Fx.Mark(ref s, Omni); }
                }
            }
            s.rlNow = RoleOf(nd, d0, d1, d2, straight, s.turn > 0 && s.rlOmniT == s.turn) + 1;
        }

        /// <summary>連なりの賽の倍化 (TerminalCards.cs:999): このターン、 挿した端子がすべて 2 回働く。</summary>
        public static bool Doubler(ref St s, int nd, int d0, int d1, int d2) => s.dieK == AxDie.K_Straight && IsRun(nd, d0, d1, d2);

        /// <summary>ApplyRoleItems (6d・TerminalCards.cs:1297)。 rk = 立つ役 (−1 = なし)・dm0 = 掛ける前の o.damageMul・count = この戦闘の役の回数 (このターンの前)・lastFace = 前のターンの役の目。
        /// env.diceRerolled = s.rrTurn > 0 (第 4 波: 〈擦り切れた賽袋〉〈追撃の弾帯〉〈轟きの鉄球〉の振り直しの枝・BOT は判断の時の回数を読む)。 diag = 網羅の印を立てる (本体の道だけ)。</summary>
        public static void Items6d(int f, int rk, int count, int lastFace, float dm0, out int each, out int block, out int pen, out float outPct, out float dmgMul, bool diag, ref St s)
        {
            each = 0; block = 0; pen = 0; outPct = 0f; dmgMul = dm0;   // dm0 = それまでの o.damageMul (端子の札の倍率に順に掛ける)
            if (f == 0) return;
            bool rer = s.rrTurn > 0;
            if ((f & (int)RoleItems.Pouch) != 0 && rer) { block += TerminalCards.PouchBlock; if (diag) Fx.Mark(ref s, Bag); }   // 〈擦り切れた賽袋〉振り直したターン (役の有無を問わず)
            if (rk < 0) return;
            bool big = IsBig(rk);
            int n = count + 1, face = FaceOf(rk);
            if ((f & (int)RoleItems.WoodTag) != 0 && FaceIn(TerminalCards.WoodTagFaces, face)) { each += TerminalCards.WoodTagAttack; block += TerminalCards.WoodTagBlock; if (diag) Fx.Mark(ref s, WoodTag); }
            if ((f & (int)RoleItems.Gear) != 0 && rer) { each += face == TerminalCards.GearFace || (big && rk != Straight) ? TerminalCards.GearAttackHigh : TerminalCards.GearAttack; if (diag) Fx.Mark(ref s, Gear); }   // 〈追撃の弾帯〉
            if ((f & (int)RoleItems.NotchBoard) != 0 && FaceIn(TerminalCards.NotchBoardFaces, face))
            {
                int a = TerminalCards.NotchBoardPer * n; if (a > TerminalCards.NotchBoardMax) a = TerminalCards.NotchBoardMax;
                each += a * (big ? 2 : 1); if (diag) Fx.Mark(ref s, NotchBoard);
            }
            if ((f & (int)RoleItems.Chipped) != 0 && FaceIn(TerminalCards.ChippedFaces, face)) { pen += TerminalCards.ChippedPen; if (diag) Fx.Mark(ref s, Chipped); }
            if ((f & (int)RoleItems.Clapper) != 0 && face != 0 && face == lastFace) { outPct = FX.Add(outPct, TerminalCards.ClapperPct); if (diag) Fx.Mark(ref s, Clapper); }
            if ((f & (int)RoleItems.Thunder) != 0 && big) { dmgMul = FX.Mul(dmgMul, FX.Add(1f, TerminalCards.ThunderFinalPct)); block += TerminalCards.ThunderBlock; if (diag) Fx.Mark(ref s, Thunder); }
            else if ((f & (int)RoleItems.Thunder) != 0 && rer) { dmgMul = FX.Mul(dmgMul, FX.Add(1f, TerminalCards.ThunderRerollPct)); block += TerminalCards.ThunderRerollBlock; if (diag) Fx.Mark(ref s, Thunder); }   // 振り直したターンの他の役
            if ((f & (int)RoleItems.Bloodmark) != 0) { dmgMul = FX.Mul(dmgMul, FX.Add(1f, FX.Mul(TerminalCards.BloodmarkPer, (float)n))); if (diag) Fx.Mark(ref s, Bloodmark); }   // BloodmarkFires = どの役も
        }

        /// <summary>ResolveRoles (Mechanics.cs:444-513) の GPU の写し。 立つ役は s.rlNow (Decide)。 結果 (RoleOutcome) は s.rl* に書く。</summary>
        public static void Resolve(ref St s, ArrayView<int> T)
        {
            s.rlYacht = 0; s.rlYachtPct = 0f; s.rlExtra = 0f; s.rlExtraTrue = 0; s.rlGuard = 0; s.rlHeal = 0;
            bool fate = Fx.Owns(ref s, Fate), mirror = Fx.Owns(ref s, Mirror);
            if (fate)
            {
                int prev = s.rlFate - 1;
                s.rlFate = 0;
                if (prev >= 0) { Apply(ref s, prev, T); Fx.Mark(ref s, Fate); }
            }
            bool fateStreak = fate && s.rlFateLast == s.turn - 1 && s.turn > 1;
            int k = s.rlNow - 1;
            if (k >= 0)
            {
                Apply(ref s, k, T);
                if (mirror && !IsBig(k))
                {
                    int face = FaceOf(k);
                    if (face <= 1) { s.nbFree += 1; s.nbBlock += CombatManager.MirrorOneBlock; }   // 次のターンの無料の振り直し +1・ブロック +6
                    else Apply(ref s, (face - 2) * 2, T);                       // 1 つ小さい目の 2 個そろい
                    Fx.Mark(ref s, Mirror);
                }
                if (fate && (IsBig(k) || fateStreak)) s.rlFate = k + 1;
                s.rlFiredN = 1; s.rlFiredK = k;
                Fx.Fire(ref s, Fx.TRoleFired, k == Straight || (k & 1) == 1 ? 2 : 1, true, T);   // YachtRoles.Strength
            }
            int formed = s.rlFiredN, lf = formed > 0 ? FaceOf(s.rlFiredK) : 0;
            s.ts.roleCount += formed;
            s.ts.roleStreak = lf == 0 ? 0 : lf == s.ts.roleLast ? s.ts.roleStreak + 1 : 1;
            s.ts.roleLast = lf;
            if (fate && formed > 0) s.rlFateLast = s.turn;
            if (formed > 0 && GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindRole)
            {
                int rt = GameLoop.GateBoons.RelicTier(s.cx.boon);
                int rCnt = s.ts.roleCount < GameLoop.GateBoons.RoleMaxStacks ? s.ts.roleCount : GameLoop.GateBoons.RoleMaxStacks;
                if (rCnt < 1) rCnt = 1;
                float pct = FX.Mul((float)(rCnt * GameLoop.GateBoons.RoleOutPct(rt)), 0.01f);
                if (s.outPool <= 0f) s.outPool = 1f;
                s.outPool = FX.Add(s.outPool, pct);
                if (IsBig(s.rlFiredK) || s.ts.roleStreak >= 2) s.nbFree += GameLoop.GateBoons.RoleFreeReroll(rt);
            }
        }

        /// <summary>YachtRoleEffects.ApplyCore (役 k の効果 1 回)。</summary>
        static void Apply(ref St s, int k, ArrayView<int> T)
        {
            if (k == Straight) return;   // 連なり: 効果は端子の解決 (倍化)
            int face = k / 2 + 1; bool tri = (k & 1) == 1;
            if (face == 1)   // 特別: 無料の振り直し 2 回 (2 個そろい・次のターン) + 小さな〈極〉/ 〈極〉
            {
                if (!tri) s.nbFree += I(T, R_FreePair);
                float pn = tri ? YachtRoleEffects.YachtPctPerFaceNormal : YachtRoleEffects.YachtPairPctPerFaceNormal;
                float pb = tri ? YachtRoleEffects.YachtPctPerFaceBoss : FX.Mul(YachtRoleEffects.YachtPairPctPerFaceNormal, 0.5f);
                s.rlYacht = 1;
                s.rlYachtPct = FX.Add(s.rlYachtPct, FX.Mul((float)CombatBridge.FaceN(ref s, T) /* [F-cmb2] */, s.eBoss != 0 ? pb : pn));   // 面数 × % (ボスは別の %)
            }
            else if (face == 2)   // 封じ: 敵の次の攻撃 −40% / 次ターン行動しない・敵のパッシブを次のターンまで止める
            {
                if (!tri) s.nbAtkCut = I(T, R_Cut); else s.nbStun = 1;
                int seal = I(T, R_Seal); if (s.epDisabled < seal) s.epDisabled = seal;
            }
            else if (face == 3) { s.rlExtra = FX.Add(s.rlExtra, F(T, tri ? R_PurTri : R_PurPair)); if (tri) s.rlExtraTrue = 1; }   // 追撃
            else if (face == 4) { s.outPool = FX.Add(s.outPool, F(T, tri ? R_AtkTri : R_AtkPair)); if (tri) s.forceCrit = 1; }     // 攻め (+= で足す・AddOutgoingPct ではない)
            else if (face == 5) s.rlGuard = 100 - (100 - s.rlGuard) * (100 - I(T, tri ? R_GuardTri : R_GuardPair)) / 100;          // 守り (2 回働けば掛け合わせる)
            else if (face == 6) { int d = tri ? AxTerm.RetreatOneStage(ref s, T) : I(T, R_Delay); if (d > 0) s.escDelay += d; }     // 時間 (AddEscalationDelay)
            else if (face == 7) AxCharge.AddCharge(ref s, tri ? CombatManager.ChargeMax : I(T, R_ChargePair), T);                     // 充電 (上限は ChargeMax + 整備盤 0・起動時に確かめた)
            else if (face == 8) s.rlHeal += I(T, tri ? R_HealTri : R_HealPair) + (s.dieK == AxDie.K_OldCoin ? DiePassives.OldCoinHeal : 0);   // 癒し (古銭の賽 +1)
            else if (face == 9) s.rlGold += tri ? 30 : 5;   // [まとめ 9] 富: run.roleGoldBonusPct += 5 / 30 (YachtRoleEffects.cs:153・報酬は戦闘の外の ApplyRoleGold)
        }

        /// <summary>〈極〉の削り (Turn.cs:1273・敵の最大 HP × % を切り上げ・HpLossDiag.Lose なので最終与ダメージ倍率)。</summary>
        public static int YachtChunk(ref St s) => FX.Ceil(FX.Mul((float)s.emax, FX.Div(s.rlYachtPct, 100f)));

        /// <summary>効果クラスの Execute (RoleEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Chipped:           // OnPostDealDamage: 1・2 の役が立ったターン、 当たるたびボスの混乱 +1 (まとめ 3: ボスを移したので足す・ゲージの無い敵では AddGaugeIn が何もしない)
                    if (!Fx.Hit(ref s) || s.rlFiredN <= 0 || !FaceIn(TerminalCards.ChippedFaces, FaceOf(s.rlFiredK))) return;
                    BossFx.AddGaugeIn(ref s, T, ChippedEyeReading.Gauge);
                    return;
                case Clapper:           // OnRoleFired: 同じ目の役が続いた → 次のターンの手札 +1 (Rw.DrawNext・端子の流れで効く)・次のターンの無料の振り直し +1
                    if (s.rlFiredN <= 0) return;
                    { int f = FaceOf(s.rlFiredK); if (f != 0 && f == s.ts.roleLast) { s.ts.extraNext += 1; s.nbFree += 1; } }   // roleLastFace はこのターンの分を足す前 (Resolve の Fire の後で書く)
                    return;
                case Losing:            // OnTurnEnd: 役が立たなかったターン、 次のターンの無料の振り直し +1・ブロック +6・振り直していたなら手札 +1 (Rw.DrawNext・端子の流れで効く)
                    if (s.rlFiredN > 0) return;
                    if (s.rrTurn > 0) s.ts.extraNext += LosingStreakDie.Draw;
                    s.nbFree += 1;
                    s.nbBlock += LosingStreakDie.Block;
                    return;
                case Conduit:           // OnRoleFired: 1・2・3 の役なら次のターンの手札 +1・ブロック +4
                    if (s.rlFiredN <= 0 || !FaceIn(TerminalCards.ConduitFaces, FaceOf(s.rlFiredK))) return;
                    s.ts.extraNext += 1;   // Rw.DrawNext(1) (まとめ 3: 端子の流れで効く)
                    s.nbBlock += LowFaceConduit.Block;
                    return;
            }
        }

        /// <summary>[診断] 網羅の Sig に足す欄 (Fx.Sig)。</summary>
        public static int Sig(ref St s, int h) { h = h * 31 + s.nbBlock; h = h * 31 + s.rlFate; h = h * 31 + s.nbFree; return h; }
    }
}
