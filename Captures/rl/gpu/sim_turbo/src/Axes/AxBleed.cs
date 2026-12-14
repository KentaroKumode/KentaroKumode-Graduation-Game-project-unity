// 段取り 4a の見本の軸: 出血 26 品 (ref_root の BleedEffects.cs 16 クラス + BleedCore の旗 16 個・重なり 6 品)。
// 行の対応 (ref_root/Assets/Scripts):
//   旗の 5f = CombatSystem/BleedCore.cs ApplyToTerminals / 撃の輪の出血 = CombatManager.Turn.cs:1027 / 〈百人切りの鉈〉= Turn.cs:1175 /
//   出血のダメージ = Turn.cs:1286 / 自然減衰 = CombatContext.cs:1109 (BeginNewTurn) / 付与 = CombatContext.AddEnemyBleed / 消費 = Keywords.cs Kw.ConsumeBleed /
//   BOT の見積もり = AutoTest/AutoRunner.Terminals.cs:230-253・297 (DeckSums)
// 出来事の並べ替え (Items.cs の決まり): Kw.ConsumeBleed の Raise(OnBleedConsume) は効果の最後へ。 〈血桜〉の hitFinalDamagePct と〈紅の搾り具〉の
//   預けるダメージは、 消費を聞く 4 品 (血吸いの護石・血車・血脈の災環・戻り血の頭骨) が読み書きしない欄なので、 先に書いても結果は同じ。
//   OnBleedZero を聞く品は無い (起動時に見張りが確かめる) ので配らない。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int bleed;                                   // ctx.enemyBleedStacks
        public int bf;                                      // BleedItems の旗 (持ち物から)
        public int bDivBonus, bNoDecay, bDouble, bWedge;    // 〈止血禁じの軟膏〉〈医書の隠し針〉〈涸れぬ血晶〉〈血の楔〉(OnBattleStart で立つ)
        public int bThornT, bDripN, bDripT, bSoulN, bSoulT, bSoulPend, bWheelT, bPressT, bLineN, bLineT, bSickReady, bSickCur, bSickTurn;
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxBleed.Tables.cs。</summary>
    public static partial class AxBleed
    {
        // 品の番号 (帯 Band.Bleed = 1..31)。 1〜16 = BleedItems の旗の順 (BleedCore.cs)・17〜 = 旗を持たない効果クラスの品
        public const int LeadAxe = 1, Pendant = 2, Surgeon = 3, Clasp = 4, Chipped = 5, Rift = 6, Saw = 7, FirstBlood = 8, Needles = 9, OpenNeedle = 10,
            Fury = 11, Cleaver = 12, Sakura = 13, Press = 14, Crystal = 15, Wedge = 16,
            Thorn = 17, Dripping = 18, Soul = 19, Stitch = 20, NoClot = 21, Wringing = 22, Wheel = 23, ClotVial = 24, Bloodline = 25, Sickle = 26;

        /// <summary>戦闘の始め (BeginTerminalDeck の旗)。 OnBattleStart の効果は Fx.Fire が配る。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], f = 0;
            for (int c = Band.Bleed; c < Band.Crit; c++) if (Fx.Owns(ref s, c)) f |= T[ib + TI.I_Flag + c];
            s.bf = f;
        }

        /// <summary>ctx.AddEnemyBleed (〈涸れぬ血晶〉の倍)。</summary>
        public static void Add(ref St s, int n)
        {
            if (n <= 0) return;
            if (s.bleed > 0 && GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindBleed)
                n += GameLoop.GateBoons.BleedAdd(GameLoop.GateBoons.RelicTier(s.cx.boon));
            if (s.bDouble != 0 && s.bleed >= BleedCore.CrystalNeed) { n *= 2; s.fired |= 1u << Crystal; }
            s.bleed += n;
            if (DiagGpu.Lane0(ref s) && s.bleed > s.dgBldPeak) s.dgBldPeak = s.bleed;
        }

        /// <summary>Kw.ConsumeBleed (出来事は効果の最後に配る)。</summary>
        static int Consume(ref St s, int n)
        {
            if (n <= 0 || s.bleed <= 0) return 0;
            int used = n < s.bleed ? n : s.bleed;
            s.bleed -= used;
            Fx.Raise(ref s, Fx.TBleedConsume, used);
            return used;
        }

        /// <summary>BeginNewTurn の Phase C: 比例減衰 (AxisRules.BleedDecay) と OnBleedDecay。</summary>
        public static void Decay(ref St s, ArrayView<int> T)
        {
            if (s.bleed > 0 && s.bNoDecay != 0) s.fired |= 1u << OpenNeedle;   // [診断]
            if (s.bleed <= 0 || s.bNoDecay != 0) return;
            int div = ItemSystem.PassiveSkills.AxisRules.BleedDecayDivisor + (s.bDivBonus > 0 ? s.bDivBonus : 0);
            int dec = 1 + s.bleed / div; if (dec > s.bleed) dec = s.bleed;
            if (s.bDivBonus > 0 && dec != 1 + s.bleed / ItemSystem.PassiveSkills.AxisRules.BleedDecayDivisor) s.fired |= 1u << NoClot;   // [診断]
            s.bleed -= dec;
            Fx.Fire(ref s, Fx.TBleedDecay, dec, true, T);
        }

        /// <summary>BleedCore.ApplyToTerminals (5f): 撃 h の挿した目の最小・最大 (mn/mx)、 撃の数 nh、 配線の時点の出血・敵の HP。
        /// 撃の並びは呼び手が決める (本体 = 撃の順に並べ替えた後・BOT の見積もりと撃の順の決め方 = 場の順)。 【再起動】の撃 (取りまとめ 1) は後ろに付き、
        /// 元の端子の挿した目で見る (BleedCore の attackHitSlot)。 nFired = 発動した攻撃の端子の数 (〈留め金〉・再起動の撃は数えない)。 撃は 4 つまで。</summary>
        public static void Hits5f(int f, int b, int hp, int max, int nh, int nFired, int mn0, int mx0, int mn1, int mx1, int mn2, int mx2, int mn3, int mx3, int mn4, int mx4, int mn5, int mx5, int mn6, int mx6, int mn7, int mx7, int mn8, int mx8,   // [rest-d] 撃 9 つ
                                  out int a0, out int a1, out int a2, out int a3, out int a4, out int a5, out int a6, out int a7, out int a8, out int g0, out int g1, out int g2, out int g3, out int g4, out int g5, out int g6, out int g7, out int g8)   // [rest-d]
        {
            a0 = a1 = a2 = a3 = a4 = a5 = a6 = a7 = a8 = g0 = g1 = g2 = g3 = g4 = g5 = g6 = g7 = g8 = 0;   // [rest-d]
            if (f == 0 || nh == 0) return;
            bool surgeonHp = max > 0 && (hp >= max || hp * 2 <= max);
            int saw = max <= 0 ? BleedCore.SawHigh : hp * 4 < max ? BleedCore.SawLow : hp * 2 < max ? BleedCore.SawMid : BleedCore.SawHigh;
            int surgeonLeft = BleedCore.SurgeonMax;
            for (int h = 0; h < nh; h++)
            {
                int fMin = h == 0 ? mn0 : h == 1 ? mn1 : h == 2 ? mn2 : h == 3 ? mn3 : h == 4 ? mn4 : h == 5 ? mn5 : h == 6 ? mn6 : h == 7 ? mn7 : mn8;
                int fMax = h == 0 ? mx0 : h == 1 ? mx1 : h == 2 ? mx2 : h == 3 ? mx3 : h == 4 ? mx4 : h == 5 ? mx5 : h == 6 ? mx6 : h == 7 ? mx7 : mx8;   // [rest-d]
                int g = 0, atk = 0;
                if ((f & (int)BleedItems.Chipped) != 0) g += BleedCore.ChippedBleed;
                if ((f & (int)BleedItems.Cleaver) != 0) g += BleedCore.CleaverBleed;
                if ((f & (int)BleedItems.LeadAxe) != 0 && fMax >= BleedCore.LeadAxeFace) g += BleedCore.LeadAxeBleed;
                if ((f & (int)BleedItems.Rift) != 0 && fMin >= 1 && fMin <= BleedCore.RiftFaceMax) g += BleedCore.RiftBleed;
                if ((f & (int)BleedItems.Clasp) != 0 && nFired >= BleedCore.ClaspNeed) g += BleedCore.ClaspBleed;   // 発動した攻撃の端子の数 (再起動の撃は数えない)
                if ((f & (int)BleedItems.Saw) != 0) g += saw;
                if ((f & (int)BleedItems.Surgeon) != 0 && surgeonHp && surgeonLeft > 0) { g += BleedCore.SurgeonBleed; surgeonLeft--; }
                if ((f & (int)BleedItems.FirstBlood) != 0 && h == 0) g += BleedCore.FirstBloodBleed;
                if ((f & (int)BleedItems.Pendant) != 0 && h == 0 && b >= BleedCore.PendantNeed) { g += BleedCore.PendantBleed; atk += BleedCore.PendantAtk; }
                if ((f & (int)BleedItems.Needles) != 0 && h >= 1) g += BleedCore.NeedlesBleed;
                if ((f & (int)BleedItems.OpenNeedle) != 0) atk += BleedCore.OpenNeedleAtk * (b / BleedCore.OpenNeedleEvery);
                if ((f & (int)BleedItems.Fury) != 0 && h >= BleedCore.FuryFromHit) atk += BleedCore.FuryMax < b / 2 ? BleedCore.FuryMax : b / 2;
                if (h == 0) { a0 = atk; g0 = g; } else if (h == 1) { a1 = atk; g1 = g; } else if (h == 2) { a2 = atk; g2 = g; } else if (h == 3) { a3 = atk; g3 = g; } else if (h == 4) { a4 = atk; g4 = g; } else if (h == 5) { a5 = atk; g5 = g; } else if (h == 6) { a6 = atk; g6 = g; } else if (h == 7) { a7 = atk; g7 = g; } else { a8 = atk; g8 = g; }   // [rest-d]
            }
        }

        /// <summary>〈百人切りの鉈〉の処刑の線 (BleedCore.CleaverKillLine・ボスは移していない)。 −1 = 届かない。</summary>
        public static int CleaverLine(int bleed, int maxHp, bool boss)
        {
            if (bleed < BleedCore.CleaverNeed || maxHp <= 0) return -1;
            long pm = (long)bleed * BleedCore.CleaverPermillePerBleed;
            if (boss) pm /= 2;   // BleedCore.CleaverKillLine: ボスは半分 (第 2 波・敵の流れ)
            if (pm > BleedCore.CleaverMaxPermille) pm = BleedCore.CleaverMaxPermille;
            return (int)(maxHp * pm / 1000);
        }

        /// <summary>BOT の見積もり (DeckSums の出血の規則・Terminals.cs:233-253): 撃を場の順に追い、 〈血の楔〉〈血桜〉の % (sightFlat へ)・
        /// 〈涸れぬ血晶〉の倍・〈紅の搾り具〉の軽減不可 (extraDmg へ)。 戻り値 = 撃ごとの出血の合計 (bleedGain)。 float は FX (GPU)。</summary>
        public static int Sight(int f, int b, int nh, int g0, int g1, int g2, int g3, int g4, int g5, int g6, int g7, int g8, float perHit,   // [rest-d]
                                 ref float sightFlat, ref int extraDmg)
        {
            int gain = 0;
            if (nh <= 0 || (f == 0 && (g0 | g1 | g2 | g3 | g4 | g5 | g6 | g7 | g8) == 0)) return 0;
            bool crystal = (f & (int)BleedItems.Crystal) != 0, pressed = false;
            for (int h = 0; h < nh; h++)
            {
                int pct = 0;
                if ((f & (int)BleedItems.Wedge) != 0 && b >= BleedCore.WedgeNeed) pct += BleedCore.WedgePct;
                if ((f & (int)BleedItems.Sakura) != 0 && h >= 1 && b >= BleedCore.SakuraNeed) { pct += BleedCore.SakuraPct(b); b -= BleedCore.SakuraSpend; }
                sightFlat = FX.Add(sightFlat, FX.Mul(FX.Div((float)pct, 100f), perHit));
                int g0h = h == 0 ? g0 : h == 1 ? g1 : h == 2 ? g2 : h == 3 ? g3 : h == 4 ? g4 : h == 5 ? g5 : h == 6 ? g6 : h == 7 ? g7 : g8;   // [rest-d]
                int g = crystal && b >= BleedCore.CrystalNeed ? g0h * 2 : g0h;
                b += g; gain += g;
                if ((f & (int)BleedItems.Press) != 0 && !pressed && b >= BleedCore.PressNeed)
                {
                    int u = BleedCore.PressSpend(b);
                    extraDmg += BleedCore.PressDamage(b, u); b -= u; pressed = true;
                }
            }
            return gain;
        }

        /// <summary>効果クラスの Execute (BleedEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case FirstBlood: Add(ref s, BloodFate.Opening); return;                                   // 血呼びの腕輪 (OnBattleStart)
                case OpenNeedle: s.bNoDecay = 1; return;                                                   // 医書の隠し針【規則】
                case Crystal: s.bDouble = 1; return;                                                       // 涸れぬ血晶【規則】
                case NoClot: s.bDivBonus += NoClotSalve.DivisorBonus; return;                              // 止血禁じの軟膏
                case Wedge:                                                                                // 血の楔
                    if (trig == Fx.TBattleStart) { s.bWedge = 1; return; }
                    if (Fx.RealHit(ref s) && s.bleed >= BleedCore.WedgeNeed) s.hitFinal += BleedCore.WedgePct;
                    return;
                case Sakura:                                                                               // 血桜 (OnPreDealDamage)
                {
                    int b = s.bleed;
                    if (!Fx.RealHit(ref s) || s.hitIdx < 1 || b < BleedCore.SakuraNeed) return;
                    int pct = BleedCore.SakuraPct(b);
                    Consume(ref s, BleedCore.SakuraSpend);
                    s.hitFinal += pct;
                    if (DiagGpu.Lane0(ref s)) s.dgSakuraPct = pct;
                    return;
                }
                case Press:                                                                                // 紅の搾り具 (OnPostDealDamage)
                {
                    int b = s.bleed;
                    if (!Fx.Hit(ref s) || b < BleedCore.PressNeed || !Fx.OncePerTurn(s.turn, ref s.bPressT)) return;
                    int used = Consume(ref s, BleedCore.PressSpend(b));
                    if (used <= 0) return;
                    Fx.DamageEnemyTag(ref s, BleedCore.PressDamage(b, used), T, 1);
                    BossFx.AddGaugeIn(ref s, T, BleedCore.PressGauge);   // 第 3 波: ボスの混乱 +3 (BleedEffects.cs:242・出来事は消費の後)
                    return;
                }
                case Thorn:                                                                                // 棘付きの籠手
                    if (trig == Fx.TTurnStart) { if (s.bThornT > 0 && s.bThornT == s.turn - 1) s.firstHitBonus += ThornGlove.Atk; return; }
                    if (!(s.kPreDef > 0 && s.kHpLoss <= 0) || s.blockTurn < s.kEnemyAtk) return;          // Psn.Shutout・ブロック ≥ 敵の攻撃
                    Add(ref s, ThornGlove.Bleed);
                    s.bThornT = s.turn;
                    return;
                case Dripping:                                                                             // 血の滴る刃先 (OnPostDealDamage)
                {
                    if (!Fx.Hit(ref s) || s.bleed < DrippingEdge.Need) return;
                    int left = DrippingEdge.MaxPerTurn - Fx.TurnN(s.turn, s.bDripN, s.bDripT);
                    int n = DrippingEdge.Heal < left ? DrippingEdge.Heal : left;
                    if (n <= 0) return;
                    Fx.AddTurnN(s.turn, ref s.bDripN, ref s.bDripT, n);
                    Fx.Heal(ref s, n);
                    return;
                }
                case Soul:                                                                                 // 血吸いの護石
                    if (trig == Fx.TBleedConsume) { s.bSoulPend += s.kwAmount; return; }
                    if (trig == Fx.TTurnStart)
                    {
                        int p = s.bSoulPend;
                        if (p <= 0) return;
                        s.bSoulPend = 0;
                        SoulGive(ref s, p);
                        return;
                    }
                    SoulGive(ref s, s.kwAmount);                                                           // OnBleedDecay
                    return;
                case Stitch:                                                                               // 鎧縫いの針: stats (pen 1 × 出血・OnWired) と OnPostDealDamage の混乱 +1 (第 3 波・BleedEffects.cs:111)
                    if (trig == Fx.TWired) { if (s.bleed > 0) s.pen += T[T[TI.ItemBase] + TI.I_StitchPen] * s.bleed; return; }
                    if (trig == Fx.TPostDeal && Fx.Hit(ref s) && s.bleed >= ArmorStitchNeedle.Need) BossFx.AddGaugeIn(ref s, T, ArmorStitchNeedle.Gauge);
                    return;
                case Wringing:                                                                             // 逆締めの止血帯 (OnTurnEnd・解決の外なので HP を直に減らす)
                {
                    int b = s.bleed;
                    if (b <= 0 || s.ehp <= 0 || s.hitCount < ItemSystem.PassiveSkills.Effects.Wringing.MinHits) return;
                    int mul = s.hitCount >= ItemSystem.PassiveSkills.Effects.Wringing.MultiHits ? ItemSystem.PassiveSkills.Effects.Wringing.MulMulti : ItemSystem.PassiveSkills.Effects.Wringing.Mul;
                    Fx.DamageEnemyTag(ref s, b * mul, T, 2);
                    return;
                }
                case Wheel:                                                                                // 血車 (OnBleedConsume)
                {
                    int n = s.kwAmount;
                    if (n <= 0) return;
                    Fx.DamageEnemyTag(ref s, n * BloodWheel.Mul, T, 2);
                    if (Fx.OncePerTurn(s.turn, ref s.bWheelT)) s.ts.extraNext += BloodWheel.Draw;   // 次のターンの手札 +1 (Rw.DrawNext = 山札の extraDrawNext・第 3 波。 初めの山札だけなら引く物が無い)
                    return;
                }
                case ClotVial:                                                                             // 凝血の小瓶 (OnTurnStart・第 3 波: ボスの大技のターンの分も)
                {
                    int b = s.bleed;
                    if (b < ItemSystem.PassiveSkills.Effects.ClotVial.Need) return;
                    s.atkCut = FX.Add(s.atkCut, ItemSystem.PassiveSkills.Effects.ClotVial.Cut);
                    // ターン開始時: ActiveNow・周期の起点は前のターンの頭の値のまま (BeginBossDownTurn より前)
                    if (b < ItemSystem.PassiveSkills.Effects.ClotVial.HeavyNeed || s.bActive != 0 || s.eBoss == 0) return;
                    if (!BossFx.IsHeavy(ref s, T, s.bEb, s.turn)) return;
                    float mul = Interop.IntAsFloat((uint)T[s.bEb + TI.E_HeavyMulBits]);
                    if (mul <= 0f) return;
                    if (Chal.Active(ref s.chal)) { float ha = Chal.HeavyAdd(s.chal.debT); if (ha > 0f) mul = FX.Add(mul, ha); }
                    if (mul > ItemSystem.PassiveSkills.Effects.ClotVial.HeavyMulCut) { s.atkCut = FX.Add(s.atkCut, FX.Div(ItemSystem.PassiveSkills.Effects.ClotVial.HeavyMulCut, mul)); Fx.Mark(ref s, ClotVial); }
                    return;
                }
                case Bloodline:                                                                            // 血脈の災環 (OnBleedDecay / OnBleedConsume)
                {
                    int dmg = s.kwAmount * BloodlineRing.Mul;
                    if (dmg <= 0) return;
                    Fx.DamageEnemyTag(ref s, dmg, T, 2);
                    int cap = BloodlineRing.HealMax - Fx.TurnN(s.turn, s.bLineN, s.bLineT);
                    int heal = dmg * BloodlineRing.HealPct / 100; if (cap < heal) heal = cap;
                    if (heal <= 0) return;
                    Fx.AddTurnN(s.turn, ref s.bLineN, ref s.bLineT, heal);
                    Fx.Heal(ref s, heal);
                    return;
                }
                case Sickle:                                                                               // 戻り血の頭骨
                    if (trig == Fx.TBleedConsume)
                    {
                        int back = s.kwAmount * ReturningBloodSickle.ReturnPct / 100;
                        if (back <= 0) return;
                        if (s.bSickTurn != s.turn) SickleRoll(ref s);
                        s.bSickCur += back;
                        return;
                    }
                    if (s.bSickTurn < s.turn) SickleRoll(ref s);
                    {
                        int n = s.bSickReady;
                        if (n <= 0) return;
                        s.bSickReady = 0;
                        Add(ref s, n);
                    }
                    return;
            }
        }

        static void SoulGive(ref St s, int n)
        {
            if (n <= 0) return;
            n *= SoulBloodstone.Mul;
            int left = SoulBloodstone.MaxPerTurn - Fx.TurnN(s.turn, s.bSoulN, s.bSoulT);
            if (left < n) n = left;
            if (n <= 0) return;
            Fx.AddTurnN(s.turn, ref s.bSoulN, ref s.bSoulT, n);
            s.itemBlock += n;
        }

        static void SickleRoll(ref St s) { s.bSickReady += s.bSickCur; s.bSickCur = 0; s.bSickTurn = s.turn; }
    }
}
