// 第 2 波: 会心の軸 27 品 (ref_root の CritEffects.cs 26 クラス + 〈必殺の照準器〉の旗)。
// 行の対応 (ref_root/Assets/Scripts):
//   撃ごとの会心 = ItemSystem/PassiveSkills/PassiveSkillManager.cs:578-712 (OnCriticalCheck → 合算の会心率 → 【集中】→ 乱数 → 〈銑鉄棍〉→ 【練気】と Crit.Note →
//     OnCriticalDamage → CritCore.EffectiveMul → 〈一点読みの片眼〉の代価 → 集中が外れた反動 → OnPostDealDamage) /
//   撃の輪 = CombatSystem/CombatManager.Turn.cs:983-1046 (撃ごとに池・会心倍率・会心率を戻す・〈必殺の照準器〉のもう 1 回 :993・:1019・:1036) /
//   防御の無視 = CombatManager.Damage.cs:204-217 (〈白濁の義眼〉の集中会心・hitArmorPen) / 首落とし = Turn.cs:1161 (〈白濁の義眼〉) /
//   〈死相の面頬〉= Damage.cs:364 (ApplyLossDamageModifiers の固定減算の後・シールドの吸収の前) / 〈一点読みの片眼〉の代価の印 = PassiveSkillManager.cs:229 /
//   BOT の見積もり = AutoTest/AutoRunner.Combat.cs:675-774 (ReadOutOneHit の会心の枝)・:806-851 (FillReadOut・Crit.ForecastTurn)・:1184 (〈死相の面頬〉の被ダメ)
// 出来事の並べ替え: この軸の効果は Raise を呼ばない (Kw.* の再入なし)。 OnCriticalCheck / OnCriticalDamage は本体 (カーネル) が撃ごとに Fire する。
// 移していない口 (見張りつき): 〈刃こぼれの見立て〉〈白濁の義眼〉の混乱 (AddBossGauge は通常の敵では何もしない・RefCheck)・〈千里眼の水晶〉の手札 +1 (初めの山札 = 手札・SimTables)・
//   〈寸鉄〉の critExcessDouble (本体は誰も立てない・BOT は〈寸鉄〉の所持で立てる = 両方そのまま写した)。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;
using RM = ItemSystem.PassiveSkills.Effects.ReadMark;
using SUN = ItemSystem.PassiveSkills.Effects.Suntetsu;
using FA = ItemSystem.PassiveSkills.Effects.FirstArrow;

namespace GpuSim
{
    public partial struct St
    {
        public int crN;                                    // CritCore.CritRelicCount (会心の秘宝の数・戦闘の間は変わらない)
        public int crFoc, crFocN;                          // CritCore.FocusOf (集中の品のビット = 番号 − FirstArrow)・FocusCount
        public float crFocCost;                            // CritCore.FocusCost(集中の品, 会心の秘宝の数)
        public int crPinCut, crIron, crMask, crHeaven, crExcessDbl; // [persistent] 〈一点読みの片眼〉の代価 / critToDamage (〈銑鉄棍〉) / 〈死相の面頬〉〈白濁の義眼〉を持つ / 〈寸鉄〉critExcessDouble
        public float crAdd, crMul, crLastAdd;              // critRatePctAdd / criticalMultiplier / lastCritAddPct [perTurn・撃ごとに戻す]
        public float crRateMul;                            // hitCritRateMulAdd [撃ごと]
        public int crFocused, crSpent, crIsCrit, crFace, crHitPen, crRefire;   // hitIsFocused / hitFocusSpentRenki / isCritical / hitFaceMax / hitArmorPen / isRefireHit [撃ごと]
        public int crRenki, crHitRenki, crRenkiT, crRenkiTMax;                 // Crit.RenkiKey / HitRenkiKey / RenkiTurnKey / RenkiTurnMaxKey [persistent]
        public int crLast, crPrev, crLastN, crPrevN, crTurnN, crTurnNT, crTotal; // Crit.LastKey / PrevKey / LastNKey / PrevNKey / TurnNKey (+ .t) / TotalKey [persistent]
        public float crLastMul;                            // Kw.LastCritMulKey (直近の会心に掛かった倍率・〈白濁の義眼〉)
        public int crParryT, crParryPenT, crSteps, crLapis, crPulse, crScab, crLcStreak, crLcT, crCfBlkT, crWhetT, crClairT, crFsT, crFsAtk;   // 品の欄 (accumulatedValues の名前つき)
        public float crFsRate, crOneFlash;
        public int crBlkTerms;                             // LastTerminalOutcome.blockTerminals (配線で書き直す・〈受け流しの扇〉)
    }

    /// <summary>BOT の配線の見積もりのターンの盤面 (FillReadOut の会心の欄)。 SuperWire.Choose が 1 回作って候補・撃ごとに読む。</summary>
    public struct CritBot
    {
        public float add, mulBase, p, rateMul, bellRate, focCost, focBonus, future;
        public int renki, focN, crN, flags;
        public float termCrit, termMul;   // 第 3 波 (端子): ws.critMultAdd・ws.damageMul (〈激昂〉〈共鳴〉の別枠・Bot は 1)。 候補ごとに呼び手が写しへ入れる
        public int force;                 // ws.forceCrit (〈致命の一撃〉〈弱点看破〉)
        public float downMul;   // 第 3 波: ボスのダウン中の受けるダメージの倍率 (BossDown.MulNow・ダウンでなければ 0 = ApplyTaken(d, false))
        public int heavy;       // 第 3 波: 予告の turnsToHeavy == 0 (〈死相の面頬〉の大技の練気 ×2)
        public int late;   // lateHitFinalPct (〈加重の拳套〉・2 撃目からの最終与ダメ %・AxGeneric.Bot)
        public float red;  // 第 4 波: st.critRed (EffectiveEnemyCritMultReduction・〈回帰性真理〉)
        public int toil, ig;   // 〈徒労〉の % (D)・〈不完全な起動〉の率のビット (ReadOutOneHit の st.igCut)   // [F-cx]
        public int excessPct;  // 挑戦カード〈急所読み〉III: 超過会心率の変換 +%
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxCrit.Tables.cs。</summary>
    public static partial class AxCrit
    {
        // 品の番号 (帯 Band.Crit = 32..63)。 共通 9 → 分岐 A 9 → 分岐 B 9 (50〜58 = CritCore.FocusIds の並び)
        public const int Falconer = 32, Aim = 33, Parry = 34, Surveyor = 35, IronClub = 36, Pulse = 37, Lapis = 38, Pinpoint = 39, Mask = 40,
            Bell = 41, ReadMark = 42, Whet = 43, Scabbard = 44, LayeredCut = 45, Chained = 46, WhiteBlade = 47, Suntetsu = 48, Clairvoyant = 49,
            FirstArrow = 50, FirstStroke = 51, Narrow = 52, Nick = 53, Pommel = 54, QuickDraw = 55, OneFlash = 56, Heaven = 57, Sniper = 58;
        /// <summary>I_Crit の中の位置: 集中の品の賭け金 9・相殺 9 (FocusIds の並び)・基礎の会心率・整備盤の会心率・基礎の会心倍率・RenkiFutureDmg。</summary>
        public const int C_Cost = 0, C_Off = 9, C_Base = 18, C_Meta = 19, C_Mul = 20, C_Future = 21, C_MetaPct = 22, C_Size = 24;

        static float F(ArrayView<int> T, int i) => Interop.IntAsFloat((uint)T[i]);
        static int CB(ArrayView<int> T) => T[TI.ItemBase] + TI.I_Crit;
        static float Min(float a, float b) => a < b ? a : b;

        /// <summary>今の【練気】の上限 (Crit.CapNow)。</summary>
        public static int Cap(ref St s) => CritCore.RenkiCap + (Fx.Owns(ref s, Suntetsu) ? SUN.CapAdd : 0);

        /// <summary>戦闘の始め (PassiveSkillManager.BeginCombat の代価の印・会心の秘宝の数・集中の品と賭け金・criticalMultiplier の初めの値)。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int cb = CB(T), n = 0, f = 0, fn = 0;
            for (int c = Band.Crit; c < Band.Poison; c++) if (Fx.Owns(ref s, c)) n++;
            float cost = 0f, off = 0f;
            for (int i = 0; i < 9; i++)
                if (Fx.Owns(ref s, FirstArrow + i)) { f |= 1 << i; fn++; cost = FX.Add(cost, F(T, cb + C_Cost + i)); off = FX.Add(off, F(T, cb + C_Off + i)); }
            float pool = FX.Sub(FX.Add(CritCore.FocusBaseCost, cost), FX.Mul(off, (float)n));   // CritCore.FocusCost
            s.crN = n; s.crFoc = f; s.crFocN = fn; s.crFocCost = pool > CritCore.FocusMinWager ? pool : CritCore.FocusMinWager;
            s.crPinCut = Fx.Owns(ref s, Pinpoint) ? 1 : 0;
            s.crMul = F(T, cb + C_Mul);
        }

        /// <summary>BeginNewTurn の Phase B (会心率・会心倍率・撃ごとの欄・防御の上乗せ)。</summary>
        public static void BeginTurn(ref St s, ArrayView<int> T)
        {
            s.crAdd = 0f; s.crMul = F(T, CB(T) + C_Mul); s.crLastAdd = 0f;
            s.crRateMul = 0f; s.crFocused = 0; s.crSpent = 0; s.crFace = 0; s.crHitPen = 0; s.crRefire = 0;
        }

        /// <summary>撃の頭 (Turn.cs:1003-1004 の撃ごとの欄)。</summary>
        public static void HitBegin(ref St s, int face, bool refire)
        {
            s.crRateMul = 0f; s.crFocused = 0; s.crSpent = 0; s.crHitPen = 0; s.crFace = face; s.crRefire = refire ? 1 : 0;
        }
        /// <summary>撃の輪の後 (Turn.cs:1039-1040)。</summary>
        public static void HitEnd(ref St s) { s.crRateMul = 0f; s.crFocused = 0; s.crSpent = 0; s.crHitPen = 0; s.crRefire = 0; }

        static int ThisTurn(ref St s) => Fx.TurnN(s.turn, s.crTurnN, s.crTurnNT);
        static int LastTurnCount(ref St s)
        {
            int cur = s.turn;
            if (cur <= 1) return 0;
            if (s.crLast == cur - 1) return s.crLastN;
            if (s.crLast == cur && s.crPrev == cur - 1) return s.crPrevN;
            return 0;
        }
        static bool ShdLast(int t, int turn) => t > 0 && t == turn - 1;   // Shd.LastTurn
        static bool FocusCrit(ref St s) => Fx.RealHit(ref s) && s.crFocused != 0 && s.crIsCrit != 0;
        static void AddOutgoing(ref St s, float pct) { if (pct <= 0f) return; if (s.outPool <= 0f) s.outPool = 1f; s.outPool = FX.Add(s.outPool, pct); }

        /// <summary>CritCore.EffectiveMul (挑戦カード〈急所読み〉III 超過変換 +% 対応)。</summary>
        public static float EffMul(float m, float critAdd, bool focused, float red = 0f, int excessPct = 0)
        {
            if (red > 0f) { float r = FX.Sub(m, red); m = r > 1f ? r : 1f; }   // 第 4 波: 敵の会心耐性 (〈回帰性真理〉 Math.Max(1f, m − 減算)・CritCore.cs:37)
            float cap = focused ? CritCore.FocusMaxRate : 1f;
            if (critAdd <= cap) return FX.Add(m, 0f);
            float em = FX.Mul(FX.Mul(FX.Sub(critAdd, cap), CritCore.ExcessPerRate), CritCore.SuntetsuExcessMul);
            if (excessPct > 0) em = FX.Div(FX.Mul(em, (float)(100 + excessPct)), 100f);
            return FX.Add(m, em);
        }
        static float Resolve(float a) => a <= 0f ? 0f : a < 1f ? a : 1f;   // CombatContext.ResolveCritRate

        /// <summary>ProcessDamage の会心の判定 (PassiveSkillManager.cs:578-640): OnCriticalCheck → 合算 → 乗算 → 【集中】→ 乱数 → 〈銑鉄棍〉。 戻り値 = 会心。</summary>
        public static bool Roll(ref St s, ArrayView<int> T, ArrayView<ulong> K)
        {
            Fx.Fire(ref s, Fx.TCritCheck, 0, false, T);
            int cb = CB(T);
            s.crAdd = FX.Add(s.crAdd, 0f);   // + 会心率のバフ (0)
            float metaCrit = F(T, cb + C_Meta);
            if (Chal.Active(ref s.chal)) { float cc = Chal.CritRatePctBonus(s.chal.bufT); if (cc > 0f) metaCrit = FX.Div(FX.Add(cc, F(T, cb + C_MetaPct)), 100f); }
            float add = FX.Add(FX.Add(s.critBase, s.crAdd), metaCrit);   // 武器の会心率 (playerCritBaseRate・第 3 波で St へ)
            if (!(add > 0f)) add = 0f;
            add = FX.Mul(add, FX.Add(1f, s.crRateMul > 0f ? s.crRateMul : 0f));
            s.crFocused = 0;
            if (Fx.RealHit(ref s) && s.hitCount == 1 && s.crRefire == 0 && s.crFocN >= CritCore.FocusNeedCount)
            {
                float bonus = Fx.Owns(ref s, QuickDraw) && s.turn >= 1 && (s.turn == 1 || (s.ehp > 0 && s.bDown != 0)) ? QuickDrawArt.FocusBonus : 0f;   // 第 3 波: EnemyDownNow
                float fr = FX.Add(FX.Sub(add, s.crFocCost), bonus);
                if (fr >= CritCore.FocusMinRate && fr > 0f) { s.crFocused = 1; add = fr; }
            }
            float rate = Resolve(add);
            if (s.crFocused != 0 && rate > CritCore.FocusMaxRate) rate = CritCore.FocusMaxRate;
            bool crit = false;
            if (rate > 0f) crit = FX.Mul((float)(uint)(SimKernel.Draw(s.salt, K[TI.K_Crit], s.cCrit++) >> 40), 5.9604645E-08f) < rate;   // GameRng.Value = 上位 24 bit / 2^24
            if (s.forceCrit != 0) crit = true;   // ctx.forceCritical (役〈攻め・揃〉・端子〈致命の一撃〉〈弱点看破〉・乱数は引いた後に上書き・PassiveSkillManager.cs:637)
            if (s.hitForceCrit != 0) crit = true;   // forceCritThisHit (〈無銘の剣舞譜〉・乱数は引いた後・PassiveSkillManager.cs:648)
            s.crLastAdd = add;
            s.crIsCrit = crit ? 1 : 0;
            if (s.crIron != 0 && !crit && add > 0f) { AddOutgoing(ref s, Min(1f, add)); Fx.Mark(ref s, IronClub); }
            return crit;
        }

        /// <summary>会心した撃 (総ダメ &gt; 0) の【練気】・Crit.Note・OnCriticalDamage・倍率、 会心しなかった撃の代価・反動 (PassiveSkillManager.cs:642-706)。 戻り値 = 撃のダメージ。</summary>
        public static int Damage(ref St s, ArrayView<int> T, bool crit, int t)
        {
            if (crit && t > 0)
            {
                if (s.crN > 0)
                {
                    int cap = Cap(ref s), after = s.crRenki + 1 < cap ? s.crRenki + 1 : cap;   // Crit.GainOnCrit
                    s.crRenki = after; s.crHitRenki = after;
                    if (s.crRenkiT != s.turn) { s.crRenkiT = s.turn; s.crRenkiTMax = after; } else if (after > s.crRenkiTMax) s.crRenkiTMax = after;
                    if (s.crFocused != 0) { int sp = after <= 0 ? 0 : (after + 1) / 2; s.crRenki = after - sp; s.crSpent = sp; }
                    if (s.crRenki > CritCore.RenkiCap || after > CritCore.RenkiCap) Fx.Mark(ref s, Suntetsu);   // [診断] 上限 +6 が効いた
                }
                if (s.crHitRenki > 0 && s.crN > 0) s.crMul = FX.Add(s.crMul, FX.Mul(CritCore.RenkiMulPer, (float)s.crHitRenki));
                // Crit.Note
                if (s.crLast != s.turn) { s.crPrev = s.crLast; s.crLast = s.turn; s.crPrevN = s.crLastN; s.crLastN = 0; }
                Fx.AddTurnN(s.turn, ref s.crTurnN, ref s.crTurnNT, 1);
                s.crLastN++; s.crTotal++;
                Fx.Fire(ref s, Fx.TCritDamage, 0, false, T);
                float m = EffMul(s.crMul, s.crLastAdd, s.crFocused != 0, VescaFx.CritRed(ref s), Chal.Active(ref s.chal) ? Chal.CritExcessPct(s.chal.bufT) : 0);   // EffectiveEnemyCritMultReduction (PassiveSkillManager.cs:664)
                t = (int)FX.Mul((float)t, m);
                s.crLastMul = m;
            }
            if (!crit && t > 0 && s.crPinCut != 0) { t = t * PinpointEye.NonCritKeepPct / 100; Fx.Mark(ref s, Pinpoint); }
            if (!crit && s.crFocused != 0 && t > 0) t = t * CritCore.FocusMissKeepPct / 100;   // 集中が外れた (被ダメの上乗せ 0 は起動時に確かめた)
            return t;
        }

        /// <summary>〈白濁の義眼〉の首落としの線 (HeavenEyeGuard.KillLine・ボスは半分・練気消費 1 以上)。 −1 = 倒さない。</summary>
        public static int KillLine(ref St s, int spent)
        {
            if (s.crHeaven == 0 || s.emax <= 0 || spent < CritCore.HeavenMinSpent) return -1;
            float frac = FX.Add(FX.Mul(s.crLastMul, HeavenEyeGuard.PctPerMul), FX.Mul((float)spent, HeavenEyeGuard.PctPerRenki));
            if (s.eBoss != 0) frac = FX.Div(frac, 2f);   // Rw.IsBoss (CritEffects.cs:652・取りまとめ 2 で敵の流れのボスに合わせた)
            return frac > 0f ? (int)FX.Mul((float)s.emax, frac) : -1;
        }

        static float Cut(int renki, bool heavy)   // DeathMaskVisor.Cut (第 3 波: 大技のターンは練気 ×2・上限 55%)
        {
            if (renki <= 0) return 0f;
            float x = heavy ? FX.Mul((float)renki, DeathMaskVisor.HeavyRenkiMul) : (float)renki;
            float c = FX.Div(x, FX.Add(x, DeathMaskVisor.Div));
            float cap = heavy ? DeathMaskVisor.MaxCutHeavy : DeathMaskVisor.MaxCut;
            return c > cap ? cap : c;
        }

        /// <summary>〈死相の面頬〉(Damage.cs:364): 軽減率の算出（副作用なし）。</summary>
        public static float MaskCutVal(ref St s, ArrayView<int> T)
        {
            if (s.crMask == 0) return 0f;
            int r = s.turn > 0 && s.crRenkiT == s.turn ? s.crRenkiTMax : 0;   // Crit.CritRenkiThisTurn
            return Cut(r, BossFx.IsHeavy(ref s, T, s.bEb, s.turn) && s.bActive == 0);   // heavyNow (Damage.cs:366)
        }

        /// <summary>〈死相の面頬〉(Damage.cs:364): 会心したターンの敵の攻撃を減らす (固定減算の後・シールドの吸収の前・切り捨てで減らす)。</summary>
        public static void MaskCut(ref St s, ref int loss, ArrayView<int> T)
        {
            if (s.crMask == 0 || loss <= 0) return;
            float cut = MaskCutVal(ref s, T);
            if (!(cut > 0f)) return;
            int reduced = (int)FX.Mul((float)loss, cut);
            loss -= reduced;
            if (reduced > 0) Fx.Mark(ref s, Mask);
        }

        /// <summary>効果クラスの Execute (CritEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Falconer:                                                                             // 鷹匠の革手袋 (OnWired)
                    if (s.kAtkMax < FalconerGlove.MinFace) return;
                    s.crAdd = FX.Add(s.crAdd, FalconerGlove.Rate); s.crMul = FX.Add(s.crMul, FalconerGlove.Mul);
                    return;
                case Aim:                                                                                  // 狙い目の刻み (OnCriticalCheck)
                    if (!Fx.RealHit(ref s)) return;
                    s.crAdd = FX.Add(s.crAdd, CritCore.AimRate(s.crFace));
                    return;
                case Parry:                                                                                // 受け流しの扇
                    if (trig == Fx.TTurnEnd) { if (s.kPreDef > 0 && s.kHpLoss <= 0 && s.crBlkTerms >= ParryFan.NeedBlockTerminals) s.crParryT = s.turn; return; }
                    if (trig == Fx.TWired) { if (ShdLast(s.crParryT, s.turn)) { s.crAdd = FX.Add(s.crAdd, ParryFan.Rate); s.itemBlock += ParryFan.Block; } return; }
                    if (Fx.RealHit(ref s) && ShdLast(s.crParryT, s.turn) && Fx.OncePerTurn(s.turn, ref s.crParryPenT)) s.pen += ParryFan.DefCut;   // OnCriticalDamage
                    return;
                case Surveyor:                                                                             // 測量師の片眼鏡
                    if (trig == Fx.TBattleStart) { s.crSteps = s.steps > 0 ? s.steps : 0; return; }
                    if (!Fx.RealHit(ref s)) return;
                    s.crRateMul = FX.Add(s.crRateMul, FX.Mul(SurveyorMonocle.RateMulPerStep, (float)s.crSteps));
                    return;
                case IronClub: s.crIron = 1; return;                                                       // 銑鉄棍【規則】(OnBattleStart)
                case Pulse:                                                                                // 脈打ちの測り針
                    if (!Fx.RealHit(ref s)) return;
                    if (trig == Fx.TCritCheck) { if (s.crPulse > 0) { s.crAdd = FX.Add(s.crAdd, PulseNeedle.Rate); s.crMul = FX.Add(s.crMul, PulseNeedle.Mul); } return; }
                    s.crPulse = s.crIsCrit != 0 ? 1 : 0;
                    return;
                case Lapis:                                                                                // 瑠璃砥石
                {
                    int n = s.crLapis < LapisWhetstone.MaxStacks ? s.crLapis : LapisWhetstone.MaxStacks;
                    if (trig == Fx.TCritCheck)
                    {
                        s.crAdd = FX.Add(s.crAdd, FX.Add(LapisWhetstone.Rate, FX.Mul(LapisWhetstone.RatePer, (float)n)));
                        s.crMul = FX.Add(s.crMul, FX.Mul(LapisWhetstone.MulPer, (float)n));
                        return;
                    }
                    if (!Fx.RealHit(ref s) || (ThisTurn(ref s) < 2 && s.crFocused == 0)) return;
                    if (s.crLapis < LapisWhetstone.MaxStacks) s.crLapis++;
                    return;
                }
                case Pinpoint:                                                                             // 一点読みの片眼【規則】(OnWired)
                    s.crAdd = FX.Add(s.crAdd, PinpointEye.Rate);
                    s.crMul = FX.Add(s.crMul, Min(PinpointEye.MaxMul, FX.Add(PinpointEye.BaseMul, FX.Mul(PinpointEye.MulPerRenki, (float)s.crRenki))));
                    return;
                case Mask: s.crMask = 1; return;                                                           // 死相の面頬 (OnBattleStart)
                case Bell:                                                                                 // 余韻の鈴 (OnWired)
                {
                    int st = LastTurnCount(ref s) - (LingeringBell.MinLastCrits - 1); if (st < 0) st = 0;
                    if (st <= 0) return;
                    s.crAdd = FX.Add(s.crAdd, FX.Mul(LingeringBell.RatePer, (float)st));
                    s.itemBlock += LingeringBell.BlockPer * st;
                    return;
                }
                case ReadMark:                                                                             // 見切りの目印 (OnCriticalCheck)
                    if (!Fx.RealHit(ref s) || s.hitCount < RM.NeedHits || s.hitIdx < 1) return;
                    s.crAdd = FX.Add(s.crAdd, s.crRenki >= RM.HighRenki ? RM.RateHigh : RM.Rate);
                    return;
                case Whet:                                                                                 // 研ぎ師の見立て書 (OnCriticalDamage・表示の数は持たない)
                    if (!Fx.RealHit(ref s)) return;
                    s.itemBlock += WhetAppraisal.Block;
                    if (ThisTurn(ref s) >= 2 && Fx.OncePerTurn(s.turn, ref s.crWhetT)) s.itemBlock += WhetAppraisal.BonusBlock;
                    return;
                case Scabbard:                                                                             // 斬り重ねの鞘
                {
                    int n = s.crScab < LayeredScabbard.MaxStacks ? s.crScab : LayeredScabbard.MaxStacks;
                    if (trig == Fx.TTurnStart) { if (s.turn > 1 && s.crLast != s.turn - 1 && s.crRenki < LayeredScabbard.KeepRenki && n > 0) s.crScab = n - (n + 1) / 2; return; }
                    if (trig == Fx.TPostRoll) { if (n > 0) s.defAdd += LayeredScabbard.DefPer * n; return; }
                    if (trig == Fx.TTurnEnd) { if (ThisTurn(ref s) > 0 && n < LayeredScabbard.MaxStacks) s.crScab = n + 1; return; }
                    if (n > 0) s.crMul = FX.Add(s.crMul, FX.Mul(LayeredScabbard.MulPer, (float)n));       // OnCriticalCheck
                    return;
                }
                case LayeredCut:                                                                           // 重ね斬りの型
                {
                    if (!Fx.RealHit(ref s)) return;
                    int streak = s.crLcT == s.turn ? s.crLcStreak : 0;
                    if (trig == Fx.TCritCheck)
                    {
                        if (streak >= 2) { s.crAdd = FX.Add(s.crAdd, LayeredCutForm.BonusRate); s.crMul = FX.Add(s.crMul, FX.Mul(LayeredCutForm.MulPerRenki, (float)s.crRenki)); }
                        return;
                    }
                    bool c = s.crIsCrit != 0 && s.finalDmg > 0;
                    if (c && streak >= 2) s.itemBlock += LayeredCutForm.Block;
                    s.crLcStreak = c ? streak + 1 : 0;
                    s.crLcT = s.turn;
                    return;
                }
                case Chained:                                                                              // 連なる閃き (OnPreDealDamage / OnCriticalDamage)
                {
                    if (!Fx.RealHit(ref s) || LastTurnCount(ref s) < ChainedFlash.Need) return;
                    int n = ThisTurn(ref s);
                    if (trig == Fx.TCritDamage && n == 1 && Fx.OncePerTurn(s.turn, ref s.crCfBlkT)) s.itemBlock += ChainedFlash.Block;
                    if (trig == Fx.TPreDeal ? n > 0 : n == 1) { int p = s.crRenki * ChainedFlash.PctPerRenki; s.hitFinal += p < ChainedFlash.MaxPct ? p : ChainedFlash.MaxPct; }
                    return;
                }
                case WhiteBlade:                                                                           // 白刃の鏡砥 (OnCriticalDamage)
                    if (!Fx.RealHit(ref s)) return;
                    s.crMul = FX.Add(s.crMul, FX.Mul(WhiteBladeMirror.MulPerRenki, (float)s.crRenki));
                    if (ThisTurn(ref s) >= 2) s.itemBlock += WhiteBladeMirror.Block;
                    return;
                case Suntetsu: s.crExcessDbl = 1; return;                                                  // 寸鉄【規則】(P1-12: OnBattleStart で critExcessDouble を立て防御無視を有効化)
                case Clairvoyant:                                                                          // 千里眼の水晶
                    if (trig == Fx.TCritDamage) { if ((ThisTurn(ref s) >= 2 || s.crHitRenki >= ClairvoyantCrystal.NeedRenki) && Fx.OncePerTurn(s.turn, ref s.crClairT)) { s.ts.extraNext += ClairvoyantCrystal.Draw; Fx.Mark(ref s, Clairvoyant); } return; }   // 手札 +1 = Rw.DrawNext (第 3 波)
                    if (ShdLast(s.crClairT, s.turn)) { s.crAdd = FX.Add(s.crAdd, ClairvoyantCrystal.Rate); s.itemBlock += ClairvoyantCrystal.Block; }
                    return;
                case FirstArrow:                                                                           // 一の矢【集中】(OnCriticalDamage)
                    if (!FocusCrit(ref s)) return;
                    s.crMul = FX.Add(s.crMul, FX.Add(FX.Add(FA.Mul, FX.Mul(FA.MulPerRenki, (float)s.crSpent)),
                                                     s.crFace >= FA.MinFace ? FA.FaceMul : 0f));
                    s.itemBlock += FA.CritBlock;
                    return;
                case FirstStroke:                                                                          // 初太刀の黒鞘【集中】
                {
                    bool primed = s.turn > 0 && s.crFsT == s.turn;
                    if (trig == Fx.TPostRoll) { int a = primed ? s.crFsAtk : 0; if (a > 0) s.firstHitBonus += a; return; }
                    if (trig == Fx.TCritCheck) { if (Fx.RealHit(ref s) && s.hitIdx == 0 && primed) s.crAdd = FX.Add(s.crAdd, s.crFsRate); return; }
                    if (trig == Fx.TCritDamage)
                    {
                        if (!FocusCrit(ref s)) return;
                        s.itemBlock += FirstStrokePin.CritBlock;
                        s.crFsT = s.turn + 1; s.crFsAtk = FirstStrokePin.AtkBase + FirstStrokePin.AtkPerRenki * s.crSpent; s.crFsRate = FirstStrokePin.NextRate;
                        return;
                    }
                    if (Fx.RealHit(ref s) && s.crFocused != 0 && s.crIsCrit == 0) { s.crFsT = s.turn + 1; s.crFsAtk = 0; s.crFsRate = FirstStrokePin.MissNextRate; }   // OnPostDealDamage
                    return;
                }
                case Narrow:                                                                               // 細目の覗き筒【集中】(OnCriticalDamage)
                    if (!FocusCrit(ref s)) return;
                    s.crHitPen += NarrowSpyglass.Pen + NarrowSpyglass.PenPerRenki * s.crSpent;
                    s.crMul = FX.Add(s.crMul, NarrowSpyglass.Mul);
                    s.itemBlock += NarrowSpyglass.CritBlock;
                    return;
                case Nick:                                                                                 // 刃こぼれの見立て【集中】(第 3 波: OnPostDealDamage のボスの混乱 +3・CritEffects.cs:566)
                    if (trig == Fx.TCritDamage) { if (FocusCrit(ref s)) s.crHitPen += NickAppraisal.Pen; return; }
                    if (Fx.Hit(ref s) && FocusCrit(ref s)) BossFx.AddGaugeIn(ref s, T, NickAppraisal.Gauge);
                    return;
                case Pommel:                                                                               // 渾身の鉄兜【集中】
                    if (trig == Fx.TCritDamage)
                    {
                        if (!FocusCrit(ref s)) return;
                        s.hitFinal += HeftyPommel.FinalPct + HeftyPommel.FinalPctPerRenki * s.crSpent;
                        s.itemBlock += HeftyPommel.CritBlock;
                        return;
                    }
                    if (Fx.RealHit(ref s) && s.crFocused != 0 && s.crIsCrit == 0) s.itemBlock += HeftyPommel.MissBlock;
                    return;
                case QuickDraw:                                                                            // 抜き打ちの作法【集中】
                    if (trig == Fx.TBattleStart)
                    {
                        int cap = Cap(ref s), r = s.crRenki < cap ? s.crRenki : cap, v = r + QuickDrawArt.StartRenki;   // Crit.AddRenki
                        if (v < 0) v = 0; s.crRenki = v < cap ? v : cap;
                        return;
                    }
                    if (FocusCrit(ref s)) s.crMul = FX.Add(s.crMul, QuickDrawArt.Mul);
                    return;
                case OneFlash:                                                                             // 一閃の極意【集中】
                {
                    float now = Min(OneFlashMastery.MaxMul, s.crOneFlash);
                    if (trig == Fx.TCritCheck) { s.crMul = FX.Add(s.crMul, now); return; }
                    if (!FocusCrit(ref s)) return;
                    s.crOneFlash = Min(OneFlashMastery.MaxMul, FX.Add(now, FX.Mul(OneFlashMastery.MulPerRenki, (float)s.crSpent)));
                    return;
                }
                case Heaven:                                                                               // 白濁の義眼【集中】(練気消費 1 以上でボスの混乱 +2)
                    if (trig == Fx.TBattleStart) { s.crHeaven = 1; return; }
                    if (Fx.Hit(ref s) && FocusCrit(ref s) && s.crSpent >= CritCore.HeavenMinSpent) BossFx.AddGaugeIn(ref s, T, HeavenEyeGuard.Gauge);
                    return;
            }
        }

        // ILGPU 1.5.3 の PTX は、 定数に畳まれた float の FloatAsInt で落ちる (撃の頭で 0f を入れた欄)。 診断の印なので asm の掛け算で整数にする
        static int Q(float x) => (int)FX.Mul(x, 65536f);

        /// <summary>[診断] Fx.Sig へ足すこの軸の欄。</summary>
        public static int Sig(ref St s, int h)
        {
            h = h * 31 + Q(s.crAdd); h = h * 31 + Q(s.crMul); h = h * 31 + Q(s.crRateMul);
            h = h * 31 + s.crHitPen; h = h * 31 + s.crRenki; h = h * 31 + s.defAdd; h = h * 31 + s.crParryT; h = h * 31 + s.crSteps; h = h * 31 + s.crLapis;
            h = h * 31 + s.crPulse; h = h * 31 + s.crScab; h = h * 31 + s.crLcStreak; h = h * 31 + s.crLcT; h = h * 31 + s.crClairT; h = h * 31 + s.crFsT;
            h = h * 31 + s.crFsAtk; h = h * 31 + Q(s.crOneFlash); h = h * 31 + s.crIron + 2 * s.crMask + 4 * s.crHeaven;
            return h;
        }

        // ── BOT の見積もり (FillReadOut の会心・ReadOutOneHit の会心の枝) ──

        /// <summary>[診断] 〈寸鉄〉の BOT の見積もり (critDouble: 練気 + 1 が 4 以上の会心は防御を無視・上限 18) が効く盤面 (敵の防御 &gt; 0) なら網羅に数える。 判断には使わない。</summary>
        public static void DiagBot(ref St s, ArrayView<int> T)
        {
            if (T[T[TI.ItemBase] + TI.I_Diag] != 0 && Fx.Owns(ref s, Suntetsu) && s.enemyDef > 0 && s.crRenki + 1 >= SUN.IgnoreRenki) Fx.Mark(ref s, Suntetsu);
        }

        const int BFalc = 1, BAim = 2, BRead = 4, BPulse = 8, BPulseP = 16, BFsP = 32, BQuick = 64, BNarrow = 128, BNick = 256, BHeaven = 512,
            BWhite = 1024, BPommel = 2048, BArrow = 4096, BSniper = 8192, BDouble = 16384, BIron = 32768, BPin = 65536, BMask = 131072;
        /// <summary>〈無銘の剣舞譜〉(FillReadOut の critOn・vitalIgnore・AxGeneric.Bot が立てる)。</summary>
        public const int BBlade = 262144;
        /// <summary>第 3 波: 短剣〈急所〉(st.vitalIgnore・会心は防御を無視)。 SuperWire が Bot の後に立てる。</summary>
        public const int BVital = 524288;
        /// <summary>[rest-b] ctx.forceCritical が配線の前に立っている (レイピアを解いた次のターン・FillReadOut の critOn・防御は無視しない)。</summary>
        public const int BForceOn = 1048576;
        public const int BNeedle = 2097152;   // [F-tac] 〈急所突きの針〉: 最初の 1 撃は必ず会心・防御を無視 (st.needleFirst・critP1 = 1・Combat.cs:692・697)

        /// <summary>FillReadOut の会心の欄 (AutoRunner.Combat.cs:806-851・Crit.ForecastTurn)。 s は読むだけ。</summary>
        public static CritBot Bot(ref St s, ArrayView<int> T)
        {
            int cb = CB(T);
            var c = new CritBot();
            c.termMul = 1f;   // ws.damageMul の初めの値 (WiredSums.None)
            float metaCrit = F(T, cb + C_Meta);
            if (Chal.Active(ref s.chal)) { float cc = Chal.CritRatePctBonus(s.chal.bufT); if (cc > 0f) metaCrit = FX.Div(FX.Add(cc, F(T, cb + C_MetaPct)), 100f); }
            float add = FX.Add(FX.Add(FX.Add(s.critBase, s.crAdd), metaCrit), 0f);   // 武器 + このターンの加算 + 整備盤 + 挑戦カード + バフ (0)
            // Crit.ForecastTurn (足す順は本物の行の順)
            float rate = 0f, mul = 0f, rateMul = 0f;
            int n8 = s.crLapis < LapisWhetstone.MaxStacks ? s.crLapis : LapisWhetstone.MaxStacks;
            if (Fx.Owns(ref s, Parry) && ShdLast(s.crParryT, s.turn)) rate = FX.Add(rate, ParryFan.Rate);
            if (Fx.Owns(ref s, Lapis)) { rate = FX.Add(rate, FX.Add(LapisWhetstone.Rate, FX.Mul(LapisWhetstone.RatePer, (float)n8))); mul = FX.Add(mul, FX.Mul(LapisWhetstone.MulPer, (float)n8)); }
            if (Fx.Owns(ref s, Scabbard)) { int n6 = s.crScab < LayeredScabbard.MaxStacks ? s.crScab : LayeredScabbard.MaxStacks; mul = FX.Add(mul, FX.Mul(LayeredScabbard.MulPer, (float)n6)); }
            if (Fx.Owns(ref s, Pinpoint)) { rate = FX.Add(rate, PinpointEye.Rate); mul = FX.Add(mul, Min(PinpointEye.MaxMul, FX.Add(PinpointEye.BaseMul, FX.Mul(PinpointEye.MulPerRenki, (float)s.crRenki)))); }
            if (Fx.Owns(ref s, Clairvoyant) && ShdLast(s.crClairT, s.turn)) rate = FX.Add(rate, ClairvoyantCrystal.Rate);
            if (Fx.Owns(ref s, Surveyor)) { rateMul = FX.Add(rateMul, FX.Mul(SurveyorMonocle.RateMulPerStep, (float)s.crSteps)); mul = FX.Add(mul, 0f); }
            if (Fx.Owns(ref s, OneFlash)) mul = FX.Add(mul, Min(OneFlashMastery.MaxMul, s.crOneFlash));
            c.rateMul = rateMul;
            add = FX.Add(add, rate); if (!(add > 0f)) add = 0f;
            c.add = add; c.mulBase = FX.Add(s.crMul, mul);
            c.p = Resolve(add);
            c.renki = s.crRenki; c.focN = s.crFocN; c.crN = s.crN; c.focCost = s.crFocCost;
            c.focBonus = Fx.Owns(ref s, QuickDraw) && s.turn >= 1 && (s.turn == 1 || (s.ehp > 0 && s.bDown != 0)) ? QuickDrawArt.FocusBonus : 0f;   // FocusRateBonus (EnemyDownNow)
            c.downMul = (s.bDown != 0 || s.bTakenMul != 0) ? BossFx.MulNow(ref s, T) : 0f;                       // DownTakesMul(enemyDown, 弱い) || enemyStaggerMul
            c.heavy = BossFx.ToHeavy(ref s, T, s.bEb, s.turn) == 0 ? 1 : 0;
            c.future = F(T, cb + C_Future);
            if (Fx.Owns(ref s, Bell)) { int st = LastTurnCount(ref s) - (LingeringBell.MinLastCrits - 1); if (st < 0) st = 0; c.bellRate = FX.Mul(LingeringBell.RatePer, (float)st); }
            int f = 0;
            if (Fx.Owns(ref s, Falconer)) f |= BFalc; if (Fx.Owns(ref s, Aim)) f |= BAim; if (Fx.Owns(ref s, ReadMark)) f |= BRead;
            if (Fx.Owns(ref s, Pulse)) f |= BPulse; if (s.crPulse > 0) f |= BPulseP; if (Fx.Owns(ref s, FirstStroke) && s.turn > 0 && s.crFsT == s.turn) f |= BFsP;
            if (Fx.Owns(ref s, QuickDraw)) f |= BQuick; if (Fx.Owns(ref s, Narrow)) f |= BNarrow; if (Fx.Owns(ref s, Nick)) f |= BNick; if (Fx.Owns(ref s, Heaven)) f |= BHeaven;
            if (Fx.Owns(ref s, WhiteBlade)) f |= BWhite; if (Fx.Owns(ref s, Pommel)) f |= BPommel; if (Fx.Owns(ref s, FirstArrow)) f |= BArrow; if (Fx.Owns(ref s, Sniper)) f |= BSniper;
            if (Fx.Owns(ref s, Suntetsu)) f |= BDouble; if (s.crIron != 0 || Fx.Owns(ref s, IronClub)) f |= BIron; if (s.crPinCut != 0) f |= BPin; if (Fx.Owns(ref s, Mask)) f |= BMask;
            c.flags = f;
            c.termMul = 1f;
            c.toil = CxFx.ToilOf(ref s); c.ig = CxFx.IgOf(ref s, T);   // [F-cx]
            c.red = VescaFx.CritRed(ref s);   // 第 4 波: st.critRed (Combat.cs:814)
            c.excessPct = Chal.Active(ref s.chal) ? Chal.CritExcessPct(s.chal.bufT) : 0;
            return c;
        }

        static int DefApply(int damage, int defense)
        {
            if (damage <= 0 || defense <= 0) return damage;
            long den = (long)DefenseFormula.RmaxDen * (defense + DefenseFormula.K);
            long num = den - (long)DefenseFormula.RmaxNum * defense;
            long nn = damage * num + den - 1;
            if ((ulong)(nn | den) <= 0xFFFFFFFFUL) return (int)((uint)nn / (uint)den);
            return (int)(nn / den);
        }

        /// <summary>ReadOutOneHit の D (Combat.cs:735-761): 会心 / 代価・反動 → 池 (〈銑鉄棍〉は会心しなかった撃だけ) → 最終与ダメ % → 防御 → 最低保証 → 狂暴化。</summary>
        static float D(int raw, bool crit, float cmul, bool fz, bool pin, bool focus, float outMul, float ironOut, float termMul, int fpct, int critFpct,
                       int eDef, int pen, int focusPen, bool noDefCrit, bool focusNoDef, float berserk, float downMul, int toil)   // [F-cx]
        {
            int d = raw;
            if (d <= 0) return 1f;   // Math.Max(0, minDmg) (minDmg = 1)
            if (crit) d = (int)FX.Mul((float)d, cmul);
            else
            {
                if (pin) d = d * PinpointEye.NonCritKeepPct / 100;
                if (focus && fz) d = d * CritCore.FocusMissKeepPct / 100;
            }
            float om = crit ? outMul : FX.Add(outMul, ironOut);
            { float dm = FX.Sub(om, 1f); if (om > 0f && (dm > 0.001f || dm < -0.001f)) d = FX.Ceil(FX.Mul((float)d, om)); }
            if (termMul != 1f && d > 0) { d = FX.RoundEven(FX.Mul((float)d, termMul)); if (d < 1) d = 1; }   // 別枠の掛け算 (〈激昂〉〈共鳴〉・役の品の 6d・Combat.cs:748・池の後・最終与ダメの前)
            { int fp = fpct + (crit && fz ? critFpct : 0); if (d > 0 && fp != 0) d = (int)((long)d * (100 + fp) / 100); }   // ApplyFinalPct
            d = CxFx.ToilCut(d, toil);   // 〈徒労〉(Combat.cs:751・最終与ダメ % の後・ダウンの前)   // [F-cx]
            if (downMul > 0f && d > 0) d = (int)FX.Mul((float)d, downMul);   // 第 3 波: BossDown.ApplyTaken(d, down) (徒労の直後・Combat.cs:752)
            if (eDef > 0 && d > 0 && !(crit && (noDefCrit || (fz && focusNoDef))))
            {
                int p = pen + (crit && fz ? focusPen : 0);
                int effDef = eDef - (p > 0 ? p : 0);
                if (effDef > 0) d = DefApply(d, effDef);
            }
            if (d < 1) d = 1;
            if (berserk > 1f && d > 0) d = FX.Ceil(FX.Mul((float)d, berserk));
            return (float)d;
        }

        /// <summary>ReadOutOneHit (Combat.cs:675-774) の 1 撃の期待値。 raw = 武器の攻撃力 + 攻撃 +N + 端子の出力 − 攻撃力の減算 (下限 0)。
        /// aHits = ws.aHits (0 = 旧い配線の dFull)・faceMax = ws.atkFaceMax・face = ws.hitFace[hitNo] (hasFace = 〈狙い目の刻み〉を持ち撃がある)。</summary>
        public static float BotHit(ref CritBot c, int raw, int hitNo, int aHits, int faceMax, int face, float outMul, int fpct, int eDef, int pen, float berserk)
        {
            int f = c.flags;
            float add = c.add, mulAdd = c.termCrit;   // ws.critMultAdd (基本の札は 0)
            bool force = c.force != 0 || hitNo == 0 && c.p >= 1f;   // ws.forceCrit || st.critP1 (〈急所突きの針〉なし)
            if (hitNo == 0 && (f & BNeedle) != 0) { force = true; eDef = 0; }   // [F-tac] critP1 = 1・noDef
            if ((f & BFalc) != 0 && faceMax >= FalconerGlove.MinFace) { add = FX.Add(add, FalconerGlove.Rate); mulAdd = FX.Add(mulAdd, FalconerGlove.Mul); }
            if ((f & BAim) != 0 && aHits > 0 && hitNo < aHits) add = FX.Add(add, CritCore.AimRate(face));
            add = FX.Add(add, c.bellRate);
            bool solo = aHits == 1;
            if ((f & BRead) != 0 && aHits >= 2 && hitNo >= 1) add = FX.Add(add, c.renki >= RM.HighRenki ? RM.RateHigh : RM.Rate);
            if ((f & BPulse) != 0)
            {
                float w = hitNo == 0 ? ((f & BPulseP) != 0 ? 1f : 0f) : c.p;
                add = FX.Add(add, FX.Mul(w, PulseNeedle.Rate)); mulAdd = FX.Add(mulAdd, FX.Mul(w, PulseNeedle.Mul));
            }
            if ((f & BFsP) != 0 && hitNo == 0) add = FX.Add(add, FirstStrokePin.NextRate);
            add = FX.Mul(add, FX.Add(1f, c.rateMul));
            float addPlain = add, mulPlain = mulAdd;
            bool focus = false; int spent = 0, focusPen = 0, critFpct = 0;
            if (solo && hitNo == 0 && c.focN >= CritCore.FocusNeedCount)
            {
                float fr = FX.Add(FX.Sub(add, c.focCost), c.focBonus);   // CritCore.FocusedRate
                if (fr >= CritCore.FocusMinRate && fr > 0f)
                {
                    focus = true; add = fr; spent = c.renki + 1 <= 0 ? 0 : (c.renki + 2) / 2;   // RenkiSpend(renki + 1)
                    if ((f & BArrow) != 0) mulAdd = FX.Add(mulAdd, FX.Add(FX.Add(FA.Mul, FX.Mul(FA.MulPerRenki, (float)spent)),
                                                                          faceMax >= FA.MinFace ? FA.FaceMul : 0f));
                    if ((f & BQuick) != 0) mulAdd = FX.Add(mulAdd, QuickDrawArt.Mul);
                    if ((f & BPommel) != 0) critFpct += HeftyPommel.FinalPct + HeftyPommel.FinalPctPerRenki * spent;
                    if ((f & BNarrow) != 0) { focusPen += NarrowSpyglass.Pen + NarrowSpyglass.PenPerRenki * spent; mulAdd = FX.Add(mulAdd, NarrowSpyglass.Mul); }
                    if ((f & BNick) != 0) focusPen += NickAppraisal.Pen;
                }
            }
            bool dbl = (f & BDouble) != 0;
            int capR = CritCore.RenkiCap + (dbl ? SUN.CapAdd : 0);
            int nextR = c.renki + 1 < capR ? c.renki + 1 : capR;
            if (c.crN > 0) { mulAdd = FX.Add(mulAdd, FX.Mul(CritCore.RenkiMulPer, (float)nextR)); mulPlain = FX.Add(mulPlain, FX.Mul(CritCore.RenkiMulPer, (float)nextR)); }
            if ((f & BWhite) != 0) { mulAdd = FX.Add(mulAdd, FX.Mul(WhiteBladeMirror.MulPerRenki, (float)(nextR - spent))); mulPlain = FX.Add(mulPlain, FX.Mul(WhiteBladeMirror.MulPerRenki, (float)nextR)); }
            bool focusNoDef = focus && (f & BHeaven) != 0 && spent >= CritCore.HeavenMinSpent;
            bool suntetsuNoDef = (dbl && nextR >= SUN.IgnoreRenki) || (f & BVital) != 0;   // 短剣〈急所〉(st.vitalIgnore) も会心の撃の防御を無視 (第 3 波)
            float critMulEff = EffMul(FX.Add(c.mulBase, mulAdd), add, focus, c.red, c.excessPct);
            float ironOut = (f & BIron) != 0 ? Min(1f, add) : 0f;
            bool pin = (f & BPin) != 0;
            bool on = (f & BBlade) != 0;   // critOn (〈無銘の剣舞譜〉: 会心確定・会心は防御を無視 = vitalIgnore)
            if (on) suntetsuNoDef = true;  // D の noDefCrit = vital || suntetsuNoDef (Combat.cs:753)
            bool fon = on || (f & BForceOn) != 0;   // [rest-b] critOn
            float p = force || fon ? 1f : Resolve(add);
            if (focus && !force && !fon && p > CritCore.FocusMaxRate) p = CritCore.FocusMaxRate;
            float v;
            if (p >= 1f) v = D(raw, true, critMulEff, true, pin, focus, outMul, ironOut, c.termMul, fpct, critFpct, eDef, pen, focusPen, suntetsuNoDef, focusNoDef, berserk, c.downMul, c.toil);   // [F-cx]
            else if (p <= 0f) v = D(raw, false, critMulEff, true, pin, focus, outMul, ironOut, c.termMul, fpct, critFpct, eDef, pen, focusPen, suntetsuNoDef, focusNoDef, berserk, c.downMul, c.toil);   // [F-cx]
            else v = FX.Add(FX.Mul(p, D(raw, true, critMulEff, true, pin, focus, outMul, ironOut, c.termMul, fpct, critFpct, eDef, pen, focusPen, suntetsuNoDef, focusNoDef, berserk, c.downMul, c.toil)),   // [F-cx]
                            FX.Mul(FX.Sub(1f, p), D(raw, false, critMulEff, true, pin, focus, outMul, ironOut, c.termMul, fpct, critFpct, eDef, pen, focusPen, suntetsuNoDef, focusNoDef, berserk, c.downMul, c.toil)));   // [F-cx]
            if (c.crN > 0) v = FX.Add(v, FX.Mul(p, c.future));   // 【練気】の将来の価値 (RenkiFutureDmg)
            if (focus && (f & BSniper) != 0 && spent >= CritCore.SniperMinSpent && p > 0f)
            {
                float sniperMul = EffMul(FX.Add(FX.Add(c.mulBase, mulPlain), FX.Add(CritCore.SniperMulBase, FX.Mul(CritCore.SniperMulPerRenki, (float)spent))), addPlain, false, c.red, c.excessPct);
                float pr = fon ? 1f : Resolve(addPlain);   // [rest-b]
                v = FX.Add(v, FX.Mul(p, FX.Add(FX.Mul(pr, D(raw, true, sniperMul, false, pin, focus, outMul, ironOut, c.termMul, fpct, critFpct, eDef, pen, focusPen, suntetsuNoDef, focusNoDef, berserk, c.downMul, c.toil)),   // [F-cx]
                                               FX.Mul(FX.Sub(1f, pr), D(raw, false, sniperMul, false, pin, focus, outMul, ironOut, c.termMul, fpct, critFpct, eDef, pen, focusPen, suntetsuNoDef, focusNoDef, berserk, c.downMul, c.toil)))));   // [F-cx]
            }
            return v;
        }

        /// <summary>〈死相の面頬〉の被ダメの見込み (Combat.cs:1184-1188): taken × (1 − このターン 1 回でも会心する確率 × Cut(練気 + 1))。 Math.Pow は撃 4 つまで double の掛け算 1 回の丸めで写す。</summary>
        public static int BotMask(ref CritBot c, int taken, int aHits, bool ignoresGuard)
        {
            if ((c.flags & BMask) == 0 || taken <= 0 || aHits <= 0 || ignoresGuard) return taken;
            double x = (double)FX.Sub(1f, c.p), x2 = x * x, x4 = x2 * x2;
            double pw = aHits == 1 ? x : aHits == 2 ? x2 : aHits == 3 ? x2 * x : aHits == 4 ? x4 : aHits == 5 ? x4 * x : aHits == 6 ? x2 * x2 * x2 : aHits == 7 ? x4 * x2 * x : aHits == 8 ? x4 * x4 : x4 * x4 * x;   // [rest-d] 撃は 9 つまで (1〜6 は旧式とビット一致)

            float pAny = FX.Sub(1f, (float)pw);
            return FX.RoundEven(FX.Mul((float)taken, FX.Sub(1f, FX.Mul(pAny, Cut(c.renki + 1, c.heavy != 0)))));
        }
    }
}
