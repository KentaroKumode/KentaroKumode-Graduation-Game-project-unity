// 段取り 3: BOT (Super) の配線の数え上げ (AutoRunner.ChooseDeckWiring) を、 秘宝なしの戦闘で通る所だけ移した物。 1 戦闘 = 1 ワープ (32 本)。
// 候補 (TerminalWiring.Enumerate の並び) を 32 本で手分けして効用を出し、 ワープの中で最大 (同点は番号の小さい方 = 本物の「最初の物」) を選ぶ。
// 移した式 (行は ref_root の AutoTest):
//   候補ごと: TerminalCards.Resolve の基本の札 (TerminalCards.cs:1464-1476) → DeckSums (AutoRunner.Terminals.cs:111-386 のうち 117-147) →
//            OptimalUtilityCore (AutoRunner.Combat.cs:1046-1403 のうち帳簿 ledger・readOut の枝) → LedgerLoss (Combat.cs:868-899 の連続の枝)
//   ターンごと: BuildOptimalTurnState の dFull (Combat.cs:1994-2006)・atkGrowth (起動時に本物の BuildAtkGrowth を呼んだ表)
// 段取り 4a: 出血の品の分 (5f を場の順で解いた撃ごとの攻撃 +N・DeckSums の出血の規則 Terminals.cs:233-253・297 → specFlat / extraDmg) を足した。
// 取りまとめ 1 (第 1 波): 5c 充電 → 5d 毒 → 5e シールド → 5f 出血 (Resolve の順)・DeckSums の端子の外の品は本物の行の順
//   (〈破城斧〉:166 → 【起爆】:181 → 充電 :204 → 出血 :230 → flat の毒 :296 → 出血 :297 → 【ジャスト防御】:347 → specFlat :377)。 FillReadOut の atkFlat・outMul・finalPct。
// float の四則は全部 FX (PTX の .rn) を通す。
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public static class SuperWire
    {
        public const int Lanes = 32;
        const int Horizon = 12;   // AutoRunner.HorizonCapTurns
        const float DownShare = 0.5f, ReadyShare = 0.5f;   // AutoRunner.DownNextTurnShare・downGaugeReadyShare (RefSuper が既定を確かめる)

        static float F(ArrayView<int> T, int i) => Interop.IntAsFloat((uint)T[i]);
        static float Max1(float x) => x > 1f ? x : 1f;   // Math.Max(1f, x)

        /// <summary>DefenseFormula.Apply (整数・32bit 高速路、範囲外は 64bit で完全一致)。</summary>
        static int DefApply(int damage, int defense)
        {
            if (damage <= 0 || defense <= 0) return damage;
            long den = (long)CombatSystem.DefenseFormula.RmaxDen * (defense + CombatSystem.DefenseFormula.K);
            long num = den - (long)CombatSystem.DefenseFormula.RmaxNum * defense;
            long nn = damage * num + den - 1;
            if ((ulong)(nn | den) > 0xFFFFFFFFUL) return (int)(nn / den);
            return (int)((uint)nn / (uint)den);
        }

        /// <summary>ReadOutMainDamage (Combat.cs:653-669): 攻撃の合計を撃の数で等分 (端数は 1 撃目)。 1 撃は ReadOutOneHit (会心の枝ごと AxCrit.BotHit・第 2 波)。
        /// faceMax = ws.atkFaceMax・f0..f3 = ws.hitFace (撃ごとの挿した目の最大)。 atkPen = 攻撃力の減算・myPen = ctx.playerArmorPen (配線の時点)。</summary>
        /// 第 3 波 (武器・WeaponRungModel): muga = 〈無我無心〉(撃 1 つなら他の端子の目 other × 率を足す・撃 2 つ以上は武器の攻撃力 0)・garyo0 = 〈画竜点睛〉の 1 撃目の +%・
        /// vital2nd = 〈急所〉の 2 撃目からは防御無視・chainRate = 〈連刃〉の追撃 (撃 2 つ以上・武器の攻撃力 × 率・防御無視)。 fpct は武器の撃ごとの +% (FinalPct) 込み。
        static int ReadOutMain(ref CritBot cb, int aCount, int aSum, int aHits, int aCards, int faceMax, int f0, int f1, int f2, int f3, int f4, int f5, int f6, int f7, int f8,   // [rest-d] 撃 9 つ
                               int atkPower, int atkFlat, int atkPen, float outMul, int fpct, int eDef, int myPen, float berserk,
                               bool muga, int other, int garyo0, bool vital2nd, int chainRate)
        {
            if (aCount <= 0) return 0;
            int hits = aHits > 1 ? aHits : 1;
            int effCards = aCards > 0 ? aCards : hits;
            if (muga && effCards == 1) aSum += CombatSystem.CombatRules.MugaBonus(other);   // Combat.cs:660
            int ap = muga && aCards >= 2 ? 0 : atkPower;                                    // Combat.cs:678
            float total = 0f;
            for (int h = 0; h < hits; h++)
            {
                int raw = ap + atkFlat + (h == 0 ? aSum - (hits - 1) * (aSum / hits) : aSum / hits);   // atkFlat = ctx.mutualAttackBonus (FillReadOut・配線の前に積まれた分)
                raw = raw - atkPen > 0 ? raw - atkPen : 0; raw = CxFx.Ig(raw, cb.ig);   // [F-cx]
                total = FX.Add(total, AxCrit.BotHit(ref cb, raw, h, aHits, faceMax, h == 0 ? f0 : h == 1 ? f1 : h == 2 ? f2 : h == 3 ? f3 : h == 4 ? f4 : h == 5 ? f5 : h == 6 ? f6 : h == 7 ? f7 : f8, outMul, fpct + (h == 0 ? garyo0 : 0) + (h >= 1 ? cb.late : 0),   // [rest-d]
                                                    h >= 1 && vital2nd ? 0 : eDef, myPen, berserk));   // 〈画竜点睛〉の 1 撃目・〈加重の拳套〉の 2 撃目から (Combat.cs:688-691)
            }
            if (chainRate > 0 && aHits >= ItemSystem.PassiveSkills.Effects.ChainBlade.NeedTerminals)   // Combat.cs:665-666 (rawOverride = 武器の攻撃力 × 率・防御なし)
            {
                int raw = CombatSystem.CombatRules.ChainHitBase(atkPower, chainRate);
                raw = raw - atkPen > 0 ? raw - atkPen : 0; raw = CxFx.Ig(raw, cb.ig);   // [F-cx]
                total = FX.Add(total, AxCrit.BotHit(ref cb, raw, hits, aHits, faceMax, 0, outMul, fpct + cb.late, 0, myPen, berserk));   // hitNo = hits ≥ 1 なので〈加重の拳套〉も乗る
            }
            if ((cb.flags & AxCrit.BBlade) != 0) total = FX.Mul(total, 2f);   // guardEcho (〈無銘の剣舞譜〉のもう 1 回・Combat.cs:667)
            return FX.RoundEven(total);
        }

        static float G(ArrayView<int> T, int agb, int j, ref St s)
        {
            int k = j < Horizon ? j : Horizon;
            if (s.wAgOn != 0) return k == 0 ? 1f : k == 1 ? s.wAg1 : k == 2 ? s.wAg2 : k == 3 ? s.wAg3 : k == 4 ? s.wAg4 : k == 5 ? s.wAg5 : k == 6 ? s.wAg6 : k == 7 ? s.wAg7 : k == 8 ? s.wAg8 : k == 9 ? s.wAg9 : k == 10 ? s.wAg10 : k == 11 ? s.wAg11 : s.wAg12;
            return agb < 0 ? 1f : F(T, agb + k);
        }

        /// <summary>BuildAtkGrowth の GrowMul(t) = GetMultiplier(型, max(1, t − 遅れ)) × AttackFactor(t)。</summary>
        static float GrowMul(ref St s, ArrayView<int> T, int eb, int t)
        {
            int et = t - s.escDelay; if (et < 1) et = 1;
            int stage = AxDie.CurveStage(SimKernel.StageOf(ref s, et, T), s.rwOff);   // [rest-c] 逆巻きの賽 (GetMultiplier → CurveMultiplier の EffectiveStage)
            int prof = T[eb + TI.E_Profile];
            uint curve = (uint)T[TI.Curves + prof * 5 + stage];
            if (prof == 3 && et == CombatSystem.Escalation.SpikeTurn) { uint sp = (uint)T[TI.SpikeBits]; if (sp > curve) curve = sp; }
            float m = Interop.IntAsFloat(curve);
            if (Chal.Active(ref s.chal))
            {
                int ps = s.phaseStart > 0 ? s.phaseStart : 1;
                m = Chal.CombatEscMul(ref s.chal, m, s.eBoss != 0, et - ps + 1, Fx.CtxHp(ref s), s.pmax, s.ehp, s.emax);
            }
            float af = Interop.IntAsFloat(BossFx.HeavyBits(ref s, T, eb, t));
            int gp = T[eb + TI.E_GuardPeriod], ot = T[eb + TI.E_OpenTurns];
            if (gp > 0 && t > 0 && t % gp == 0) af = FX.Mul(af, Interop.IntAsFloat((uint)T[eb + TI.E_GuardMulBits]));
            if (ot > 0 && t <= ot) af = FX.Mul(af, Interop.IntAsFloat((uint)T[eb + TI.E_OpenMulBits]));
            return FX.Mul(m, af);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void BuildAG(ref St s, ArrayView<int> T, int eb, int t0)
        {
            float m0 = GrowMul(ref s, T, eb, t0); if (!(m0 > 1e-3f)) m0 = 1e-3f;
            float mx = 1f;
            for (int j = 1; j <= Horizon; j++)
            {
                float r = FX.Div(GrowMul(ref s, T, eb, t0 + j - 1), m0);
                if (r > mx) mx = r;
                if (j == 1) s.wAg1 = mx; else if (j == 2) s.wAg2 = mx; else if (j == 3) s.wAg3 = mx; else if (j == 4) s.wAg4 = mx; else if (j == 5) s.wAg5 = mx; else if (j == 6) s.wAg6 = mx;
                else if (j == 7) s.wAg7 = mx; else if (j == 8) s.wAg8 = mx; else if (j == 9) s.wAg9 = mx; else if (j == 10) s.wAg10 = mx; else if (j == 11) s.wAg11 = mx; else s.wAg12 = mx;
            }
            s.wAgOn = 1;
        }

        /// <summary>LedgerLoss (Combat.cs:868-925)。 連続の枝は〈吸血〉が無い時だけ・〈吸血〉は旧い枝 (先のターンも通った攻撃 ÷2 を戻す)。
        /// enemyHeal = このターンの終わりに戻る敵 HP・nextTurnExtra = 収支プラスの次のターンに乗る分 (〈反撃態勢〉〈暴走〉・#107)。</summary>
        static float Ledger(ArrayView<int> T, int agb, ref St s, int enemyHp, int effDmg, int taken, float dFull, int enemyAtk, float share,
                            int enemyHeal, float nextTurnExtra, int life, int enemyMaxHp, bool steelReady)
        {
            int rem = enemyHp - (effDmg < enemyHp ? effDmg : enemyHp);
            if (rem <= 0 && steelReady) rem = 1;
            if (rem <= 0) return (float)taken;
            int regenAmt = 0;
            float twinPct = 0f;
            if (Chal.Active(ref s.chal))
            {
                if (enemyMaxHp > 0)
                {
                    float reg = Chal.RegenPct(s.chal.debT);
                    if (reg > 0f)
                    {
                        regenAmt = FX.RoundEven(FX.Div(FX.Mul((float)enemyMaxHp, reg), 100f));
                        if (regenAmt < 1) regenAmt = 1;
                    }
                }
                if (!PairFx.Alive(ref s)) twinPct = Chal.TwinPct(s.chal.debT);
            }
            { int th = (enemyHeal > 0 ? enemyHeal : 0) + regenAmt; int a = rem > enemyMaxHp ? rem : enemyMaxHp, b = rem + th; rem = a < b ? a : b; }   // Min(Max(rem, 最大 HP), rem + 回復 + 再生)
            float dF = Max1(FX.Sub(dFull, (float)regenAmt));
            float baseAtk = (float)enemyAtk;
            if (twinPct > 0f) baseAtk = FX.Mul(baseAtk, FX.Add(1f, FX.Div(twinPct, 100f)));
            if (life > 0)
            {
                float r = (float)rem; int n = Horizon;
                for (int j = 1; j <= Horizon; j++)
                {
                    r = FX.Sub(r, dF);
                    if (r <= 0f) { n = j; break; }
                    int hit = FX.RoundEven(FX.Mul((float)enemyAtk, G(T, agb, j + 1, ref s)));
                    float hx = (float)enemyMaxHp; float ra = r > hx ? r : hx, rb = FX.Add(r, (float)LifeHeal(hit, life));
                    r = ra < rb ? ra : rb;
                }
                float fut = 0f;
                for (int j = 1; j <= n; j++) fut = FX.Add(fut, FX.Mul(baseAtk, G(T, agb, j + 1, ref s)));
                if (n >= 1) fut = FX.Add(fut, nextTurnExtra);
                return FX.Add((float)taken, FX.Mul(share, fut));
            }
            float remTurns = FX.Div((float)rem, dF);
            int full = (int)remTurns;
            float frac = FX.Sub(remTurns, (float)full);
            float futureC = 0f;
            int capFull = full < Horizon ? full : Horizon;
            for (int j = 1; j <= capFull; j++) futureC = FX.Add(futureC, FX.Mul(baseAtk, G(T, agb, j + 1, ref s)));
            if (full >= Horizon) futureC = FX.Add(futureC, FX.Mul(FX.Mul(FX.Add((float)(full - Horizon), frac), baseAtk), G(T, agb, Horizon, ref s)));
            else if (frac > 0f) futureC = FX.Add(futureC, FX.Mul(FX.Mul(frac, baseAtk), G(T, agb, full + 2, ref s)));
            futureC = FX.Add(futureC, nextTurnExtra);
            return FX.Add((float)taken, FX.Mul(share, futureC));
        }

        /// <summary>LifestealHeal (Combat.cs:928): 通った量 ÷2 × 〈吸血〉の数 (治癒阻害は本体に書き手が無い = 0)。</summary>
        static int LifeHeal(int hp, int life) => life <= 0 || hp <= 0 ? 0 : hp / 2 * life;

        static int Die(int i, int d0, int d1, int d2) => i == 0 ? d0 : i == 1 ? d1 : d2;

        /// <summary>選んだ候補の code (Choose が返す・Enumerate の並びの通し番号 = 出目 0 から順に「−1 → 場の左から」の辞書順) → 出目ごとの挿し先。</summary>
        public static void SlotsOfCode(int code, int m, int nd, out int s0, out int s1, out int s2) => Decode(code, m + 1, nd, out s0, out s1, out s2);

        static void Decode(int code, int radix, int nd, out int a, out int b, out int c)
        {
            a = b = c = -1;
            if (nd == 1) { a = code - 1; return; }
            if (nd == 2) { a = code / radix - 1; b = code % radix - 1; return; }
            a = code / (radix * radix) - 1; b = code / radix % radix - 1; c = code % radix - 1;
        }

        /// <summary>DecodeFast に渡す逆数 = ceil(2^20 / radix)。 x / radix = (x × inv) >> 20 は x × (radix − 1) &lt; 2^20 で厳密・x × inv &lt; 2^31
        /// (radix ≤ 16・番号は 16^3 + 31 以下 = 端子の流れの 4,096 通りまで)。</summary>
        internal static int DecodeInv(int radix) => ((1 << 20) + radix - 1) / radix;

        /// <summary>Decode と同じ値を割り算なしで (候補の数え上げ用・GPU の整数の割り算は重い)。</summary>
        internal static void DecodeFast(int code, int radix, int inv, int nd, out int a, out int b, out int c)
        {
            a = b = c = -1;
            if (nd == 1) { a = code - 1; return; }
            int t = (code * inv) >> 20;
            if (nd == 2) { a = t - 1; b = code - t * radix - 1; return; }
            int u = (t * inv) >> 20;
            a = u - 1; b = t - u * radix - 1; c = code - t * radix - 1;
        }

        /// <summary>ワープの 32 本の印 (本ごとに 1 ビット) を集める。 全部の本が同じ値を持つ。</summary>
        internal static uint WarpOr(uint bit)
        {
            for (int off = Lanes / 2; off > 0; off >>= 1) bit |= Warp.ShuffleXor(bit, off);
            return bit;
        }

        /// <summary>w の立っているビットのうち、 下から k 番目 (0 始まり・k &lt; ビットの数) の位置。 分かれ道なし (本ごとに k が違う)。</summary>
        internal static int KthBit(uint w, int k)
        {
            int pos = 0;
            for (int half = 16; half > 0; half >>= 1)
            {
                int c = IntrinsicMath.BitOperations.PopCount(w & ((1u << half) - 1u));
                bool up = k >= c;
                k -= up ? c : 0; pos += up ? half : 0; w = up ? w >> half : w;
            }
            return pos;
        }

        /// <summary>容量を超える手か。 出目の入った端子だけ見る (ほかの端子は 0 個 ≤ 容量・端子は 8 枚まで = kinds / caps の 4 bit × 8)。</summary>
        static bool CapOk(int a, int b, int c, uint caps)
        {
            if (a >= 0 && 1 + (b == a ? 1 : 0) + (c == a ? 1 : 0) > (int)((caps >> (4 * a)) & 15)) return false;
            if (b >= 0 && 1 + (a == b ? 1 : 0) + (c == b ? 1 : 0) > (int)((caps >> (4 * b)) & 15)) return false;
            if (c >= 0 && 1 + (a == c ? 1 : 0) + (b == c ? 1 : 0) > (int)((caps >> (4 * c)) & 15)) return false;
            return true;
        }

        /// <summary>BOT のターンごとの盤面 (BuildOptimalTurnState + FillReadOut の通る所)。 基本の札の Choose と端子の流れの AxTerm.Choose が同じ Prep で作る (第 3 波でまとめた)。
        /// 下の 6 欄 (fw〜recallW) は端子の流れ (term) の時だけ作る (DeckSums の端子の分)。</summary>
        public struct BT
        {
            public CritBot cb;
            public int atkFlat, fpct, atkPower, atkBase, agb, cap, cf, hitBonus, chipPlus, chipMinus, life, nextHit, endTurnUnmit;
            public float outMul, berserk, share, wChg, chargeMul, dFull, dw, bleedDmg, poisonDmg, gShare, nextAtk;
            public bool lamp, dbl, balRead;
            public float fw, escDelayWorth, draws, recallW; public int turns, recallPick;
            // 第 3 波 (武器・WeaponRungModel・BuildOptimalTurnState Combat.cs:1822-1856)
            public int wf, myShield; public bool wMuga, wGaryo, wVital2, execBoost, shattered, steadfastReady; public float wDef;
            public int gFerv; public bool gBash, gGaryoItem;   // ItemGaugeEstimate の武器の技 (〈猛り〉撃ごと・〈シールドバッシュ〉撃ごと・〈画竜点睛〉1 回)
        }

        /// <summary>候補 1 つの DeckSums の入力 (端子の結果 TerminalOutcome から詰めた物)。 基本の札は SuperWire.Choose、 端子の流れは AxTerm.Sums が詰める。</summary>
        public struct WS
        {
            public int aCount, aSum, aHits, aCards, bCount, nonAtk, blockRaw, chargeAdd, maxBlockDie, faceMax, f0, f1, f2, f3, aPips, nRbA, nReb, nPays, cSpend, blkFired;
            public int f4, f5, f6, f7, f8, g4, g5, g6, g7, g8;   // [rest-d] 5〜9 撃目
            public int pGain, pHeal, selfDamage, pIgn, wsShield, guardShield, g0, g1, g2, g3, oheat, capAdd, chargeFill, armorPen, bleedOnHit, force;
            public float takenMul, outPct, critAdd, damageMul, enemyAtkMul, flatPre, kill;
            public int gPips;   // ws.gaugePips の端子の分 (GaugePips: 発動した攻撃の端子に挿した止まった面の和・基本の札は aPips と同じ・まとめ 3)
            public int disp, fnb;   // o.disposedNow・o.firedNonBasic (端子の流れだけ・山札の軸の BOT の見積もり)
            public int other;   // ws.otherDice (攻撃でない端子に挿した目の和・〈無我無心〉・第 3 波)
            public int supAmmo0, supAmmo1, supShots, supDmg, supSmoke, supPostBlk, supPostSmoke, supHold;   // 援護軸の見込み (o.supportAmmoBefore/After・supportForecastShots/Dmg・配線/攻撃後煙幕%・攻撃後ブロック・照準の歯車の温存)
        }

        /// <summary>ターンごとの盤面のうち出目に依らない部分 (AxReroll の多重集合ループの外で 1 回だけ作る)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static BT PrepBase(ArrayView<int> T, int enemy, int turn, int enemyAtk, int eDef, int pen, bool berserkOn, ref St s, bool term)
        {
            var b = new BT();
            b.atkFlat = s.atkBonus; b.fpct = s.finalPct + AxRole.MarshalPct(ref s) + ItemSystem.PassiveSkills.Effects.BloodEdict.BurstPctFor(s.wBlood);
            RestB.BotFlat(ref s, ref b.atkFlat, ref b.fpct);   // [rest-b] consDiceRoll・〈痛覚遮断剤〉   // + 〈血令〉の発動ターン (BurstForecast・Combat.cs:856)
            b.outMul = FX.Add(s.outPool > 0f ? s.outPool : 1f, 0f);
            b.outMul = CxFx.BotMeta(ref s, b.outMul);   // OutgoingPoolNow の整備盤 (Combat.cs:788)   // [F-cx]
            b.outMul = RestB.BotOut(ref s, b.outMul);   // [rest-b] OutgoingPoolNow の消耗品 (Combat.cs:789-790)
            b.atkPower = s.atkPow;   // cm.PlayerAttackPower (武器の攻撃力・第 3 波)
            b.atkBase = b.atkPower - pen > 0 ? b.atkPower - pen : 0;
            b.cb = AxCrit.Bot(ref s, T);   // FillReadOut の会心 (会心率・倍率・練気・集中・Crit.ForecastTurn・第 2 波)
            if (s.wVital != 0) b.cb.flags |= AxCrit.BVital;   // st.vitalIgnore (短剣〈急所〉: 会心は防御を無視・Combat.cs:860)
            if (s.forceCrit != 0) { b.cb.flags |= AxCrit.BForceOn; b.cb.p = 1f; }   // [rest-b] critOn = forceCritical (レイピアを解いた次のターン・Combat.cs:819)
            if (s.tNeedle != 0) b.cb.flags |= AxCrit.BNeedle;   // [F-tac] 〈急所突きの針〉を仕込んである (st.needleFirst・critP1 = 1・dFull の前に読む・Combat.cs:847)
            AxGeneric.Bot(ref s, ref b.cb);      // 第 3 波 (汎用): critOn・vitalIgnore・guardEcho (〈無銘の剣舞譜〉)・lateHitFinalPct (〈加重の拳套〉)
            b.wf = s.wFlags;
            b.wMuga = (b.wf & AxWeapon.RMuga) != 0; b.wGaryo = (b.wf & AxWeapon.RGaryo) != 0; b.wVital2 = (b.wf & AxWeapon.RVital2nd) != 0;
            b.execBoost = CombatSystem.CombatRules.ExecutionBoostOn(s.ehp, s.emax); b.shattered = s.wBrkAmt > 0 && eDef <= 0;
            b.steadfastReady = (b.wf & AxWeapon.RSteadfast) != 0 && s.turn >= s.wReady;
            b.wDef = Interop.IntAsFloat((uint)T[T[TI.ItemBase] + TI.I_Wpn + (BossFx.IsOmenAt(ref s, T, TI.EnemyBase + enemy * TI.EnemyStride, turn) ? AxWeapon.WDefOmenBits : AxWeapon.WDefBits)]);   // TerminalWeights の wDef (予兆のターンは ×1.8)
            b.myShield = s.shield > 0 ? s.shield : 0;
            for (int lv = 0; lv < 3; lv++) if (Fx.Owns(ref s, AxWeapon.Fervor + lv)) b.gFerv += AxWeapon.Param(T, AxWeapon.Fervor + lv, 1);   // Fervor.NotchPct (表)
            b.gBash = s.shield > 0 && (Fx.Owns(ref s, AxWeapon.Bash) || Fx.Owns(ref s, AxWeapon.Bash + 1));   // ctx.consShield > 0 (ブロックの出目 0 は候補ごと)
            b.gGaryoItem = Fx.Owns(ref s, AxWeapon.Garyo);
            b.berserk = berserkOn ? F(T, TI.BerserkMulBits) : 1f;
            b.share = F(T, TI.LedgerShareBits); b.wChg = F(T, TI.WChgBits); b.chargeMul = F(T, TI.ChargeMulBits);
            int ee = turn - s.escDelay; if (ee < TI.AGLo) ee = TI.AGLo; if (ee > TI.AGHi) ee = TI.AGHi;
            int dly = ee - TI.AGLo;
            b.agb = enemyAtk > 0 ? T[TI.AGOffset] + (((AxDie.RwGroup(ref s) * TI.AGDelays + dly) * T[TI.EnemyCount] + enemy) * (TI.TurnCap + 1) + turn) * TI.AGLen : -1;
            int ebw = TI.EnemyBase + enemy * TI.EnemyStride;
            s.wAgOn = 0;
            if (enemyAtk > 0 && (T[ebw + TI.E_HeavyPeriod] > 0 || Chal.Active(ref s.chal))) BuildAG(ref s, T, ebw, turn);
            bool eDown = s.bDown != 0;
            bool charging = !eDown && BossFx.IsCharge(ref s, T, ebw, turn);
            int chargeNext = charging ? EnemyFx.ExpectedAttackAt(ref s, T, ebw, turn + 1, 0) : 0;
            bool gaugeOn = BossFx.Enabled(ref s);
            int dNextAtk = 0, dToHeavy = -1, dHeavyAtk = 0, dKind = 0, dHeavyNext = 0, dHold = 0;
            if (gaugeOn)
            {
                dToHeavy = BossFx.ToHeavy(ref s, T, ebw, turn);
                dHeavyAtk = dToHeavy > 0 ? EnemyFx.ExpectedAttackAt(ref s, T, ebw, turn + dToHeavy, 0) : 0;
                dNextAtk = EnemyFx.ExpectedAttackAt(ref s, T, ebw, turn + 1, 0);
                dKind = BossFx.KindAt(ref s, T, ebw, turn);
                if (dKind == BossFx.KResisted) dHeavyNext = EnemyFx.ExpectedAttackAt(ref s, T, ebw, turn + 1, 0);
                else if (dKind == BossFx.KStagger && dToHeavy >= 2 && dToHeavy <= 3) { int v = EnemyFx.ExpectedAttackAt(ref s, T, ebw, turn + dToHeavy, 0) - enemyAtk; dHold = v > 0 ? v : 0; }
            }
            int futureAtk = eDown ? dNextAtk : charging ? chargeNext : enemyAtk;
            bool blazeOn = s.bBlazeOn != 0, blazeBurst = blazeOn && T[ebw + TI.E_HeavyPeriod] > 0;
            int blazePer = T[ebw + TI.E_BlazeShield], burstPer = T[ebw + TI.E_BlazePer], periodNow = BossFx.PeriodNow(ref s, T, ebw), teleToHeavy = BossFx.ToHeavy(ref s, T, ebw, turn);
            bool gStitch = Fx.Owns(ref s, AxBleed.Stitch) && s.bleed >= ItemSystem.PassiveSkills.Effects.ArmorStitchNeedle.Need;
            bool gCat = Fx.Owns(ref s, AxCharge.Catfish) && s.charge >= CombatSystem.ChargeCore.OverchargeAt;
            bool gPress = Fx.Owns(ref s, AxBleed.Press) && s.bleed >= CombatSystem.BleedCore.PressNeed;
            bool gStake = Fx.Owns(ref s, AxCharge.Stake);
            bool gFocus = s.crFocN >= CombatSystem.CritCore.FocusNeedCount;
            bool gNick = gFocus && Fx.Owns(ref s, AxCrit.Nick), gHeaven = gFocus && Fx.Owns(ref s, AxCrit.Heaven);
            b.cap = AxCharge.Cap(ref s);
            b.cf = s.cf;
            s.wDNext = dNextAtk; s.wDToHeavy = dToHeavy; s.wDHeavyAtk = dHeavyAtk; s.wDKind = dKind; s.wDHeavyNext = dHeavyNext; s.wDHold = dHold;
            s.wFuture = futureAtk; s.wBlazePer = blazePer; s.wBurstPer = burstPer; s.wPeriodNow = periodNow; s.wTeleToHeavy = teleToHeavy;
            s.wFl = (eDown ? 1 : 0) | (gaugeOn ? 2 : 0) | (blazeOn ? 4 : 0) | (blazeBurst ? 8 : 0) | (gStitch ? 16 : 0) | (gCat ? 32 : 0) | (gPress ? 64 : 0) | (gStake ? 128 : 0) | (gNick ? 256 : 0) | (gHeaven ? 512 : 0) | (Fx.Owns(ref s, AxDeck.Switchboard) ? 1024 : 0);
            b.bleedDmg = F(T, TI.BotBleedDmgBits); b.poisonDmg = AxPoison.PoisonDmg(T);
            b.lamp = AxHeat.SightLamp(ref s); b.gShare = AxHeat.GaugeShare(T);
            int eb = TI.EnemyBase + enemy * TI.EnemyStride, ef = T[eb + TI.E_Flags];
            b.hitBonus = ((ef & EnemyFx.BruteForce) != 0 ? 2 : 0) + ((ef & EnemyFx.EliteDarkKnight) != 0 ? 2 : 0) + ((ef & EnemyFx.HoningDuel) != 0 ? (turn > 0 ? turn : 0) / 3 : 0);
            b.dbl = s.eDouble != 0;
            if (s.epDisabled <= 0)
            {
                if ((ef & EnemyFx.TailStrike) != 0) b.chipPlus += ItemSystem.PassiveSkills.Effects.TailStrike.Damage;
                if ((ef & EnemyFx.EliteLizard) != 0) b.chipPlus += ItemSystem.PassiveSkills.Effects.EliteLizard.Reflect;
                if ((ef & EnemyFx.Hellfire) != 0) b.chipMinus += ItemSystem.PassiveSkills.Effects.Hellfire.Damage;
                if ((ef & EnemyFx.Lifesteal) != 0) b.life++;
                if ((ef & EnemyFx.CounterStance) != 0) b.nextHit += ItemSystem.PassiveSkills.Effects.CounterStance.Bonus;
                b.hitBonus += s.cbCounter > 0 ? s.cbCounter : 0;   // counterPendingNow
                if ((ef & EnemyFx.Rampage) != 0)
                {
                    int r1 = EnemyFx.ExpectedAttackAt(ref s, T, eb, turn + 1, ItemSystem.PassiveSkills.Effects.Rampage.Bonus) - EnemyFx.ExpectedAttackAt(ref s, T, eb, turn + 1, 0);
                    b.nextAtk = (float)(r1 > 0 ? r1 : 0);
                }
            }
            b.balRead = b.chipPlus > 0 || b.chipMinus > 0 || b.life > 0 || b.nextHit > 0 || b.nextAtk > 0f;
            if (term) AxTerm.PrepDeckBase(T, ref s, ref b);
            if (s.tNdlCmp != 0) b.cb.flags |= AxCrit.BNeedle;   // [F-tac] 針を使った場合の見積もり (ns.needleFirst・critP1 = 1・dFull は使う前の値のまま・Tactics.cs:123)
            return b;
        }

        /// <summary>ターンごとの盤面のうち出目の和 (d0..d2) に依る部分 (dFull・dw・DeckEstTurns ほか)。</summary>
        public static void PrepDice(ArrayView<int> T, int nd, int d0, int d1, int d2, int enemyAtk, int eDef, int pen, bool term, ref St s, ref BT b)
        {
            float avgFace = CombatBridge.AvgFace(ref s, T) /* [F-cmb2] 賽の面 */;
            int sumR = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
            int mBleed = s.bActive == 0 ? s.vMBleed * ItemSystem.PassiveSkills.Effects.VescaRelicPool.MassiveBleedDamagePerStack : 0;
            b.endTurnUnmit = s.epDisabled <= 0 ? (s.decreeArmed != 0 ? 2 * (s.eTotal + sumR) : 0) + (s.fixedToPlayer > 0 ? s.fixedToPlayer : 0) + mBleed : 0;
            b.balRead = b.chipPlus > 0 || b.chipMinus > 0 || b.life > 0 || b.nextHit > 0 || b.nextAtk > 0f || b.endTurnUnmit > 0;
            int sumAll = sumR;   // OptimalUtilityCore の aSumNew (全部攻撃・防御 0): 出目 +% → 〈シールドバッシュ〉(Combat.cs:1061-1083)
            sumAll += nd * CxFx.PerDie(ref s);   // aSumNew の攻撃端子調律 (Combat.cs:1071)   // [F-cx]
            if (s.dicePct > 0f && sumAll > 0) sumAll += AxWeapon.DiceScaled(sumAll, s.dicePct);
            if (s.wBash > 0 && nd > 0 && b.myShield > 0) sumAll += CombatSystem.CombatRules.BashBonus(CombatSystem.CombatRules.BashSpend(b.myShield, s.wBashAll != 0), s.wBash);
            CritBot cbD = b.cb;
            if (s.tNeedle == 0) cbD.flags &= ~AxCrit.BNeedle;   // dFull は針を使う前の値のまま (Tactics.cs:123)
            int effAll = ReadOutMain(ref cbD, nd, sumAll, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, b.atkPower, b.atkFlat, pen, b.outMul, b.fpct + AxWeapon.BotFinal(ref s, 1, 0, b.execBoost, b.shattered), eDef, s.pen, b.berserk,   // [rest-d]
                                     b.wMuga, 0, 0, b.wVital2, s.wChainR);   // 旧い配線の ws (aHits 0・aCards 0・目の欄 0)
            if (nd > 0)   // 第 4 波: dFull は OptimalUtility の effDmg = ヴェスカの回避とシールドの後 (Combat.cs:1142-1151・1998)
            {
                if (Tac.VD(ref s) > 0f) effAll = (int)FX.Mul((float)effAll, FX.Sub(1f, Tac.VD(ref s)));   // [F-tac] 予告の値
                if (s.vShield > 0) effAll -= s.vShield < effAll ? s.vShield : effAll;
            }
            float expected = FX.Add((float)b.atkBase, FX.Mul((float)nd, avgFace));
            b.dFull = Max1(FX.Div(FX.Mul((float)effAll, expected), Max1((float)(b.atkBase + sumR))));
            b.dw = FX.Div(FX.Mul(b.share, (float)(s.wFuture > 0 ? s.wFuture : 0)), Max1(b.dFull));
            if (term) AxTerm.PrepDeckDice(ref s, enemyAtk, ref b);
        }

        /// <summary>ターンごとの盤面 (s はボスの見積もりの w* 欄だけ書く・候補の輪の外)。 term = 端子の流れ (DeckSums の端子の分の盤面も作る)。</summary>
        public static BT Prep(ArrayView<int> T, int enemy, int turn, int nd, int d0, int d1, int d2, int enemyAtk, int eDef, int pen, bool berserkOn, ref St s, bool term)
        {
            BT b = PrepBase(T, enemy, turn, enemyAtk, eDef, pen, berserkOn, ref s, term);
            PrepDice(T, nd, d0, d1, d2, enemyAtk, eDef, pen, term, ref s, ref b);
            return b;
        }

        /// <summary>候補 1 つの効用の前半: DeckSums の端子の解決の外の品 (本物の行の順) の〈破城斧〉〜出血の規則と、 flat の毒・出血まで。 戻り値 = flat。
        /// 端子の流れは、 この後に端子の手札の操作と使い捨ての flat (AxTerm.FlatPost) を足してから EvalCore を呼ぶ (足す順は本物の行の順・float の足し算なので順を崩さない)。</summary>
        public static float EvalSights(ArrayView<int> T, ref BT b, ref St s, ref WS w, out float sightFlat, out float sightHp, out int extraDmg, out float takenMul)
        {
            // DeckSums の端子の解決の外の品 (本物の行の順): 〈破城斧〉(:166) → 〈無害灯〉(:177) → 【起爆】(:181) → 〈灼線鞭〉〈焦げ導線〉〈溜め撃ちの誘導コイル〉(:204) → 出血の規則 (:230) →
            //   flat (端子の先の得 :260-294 → 毒 :296 → 出血 :297 → 端子の手札の操作と使い捨て :299-344) → 【ジャスト防御】(:347) → 臨界 (:362)
            sightFlat = 0f; sightHp = 0f; extraDmg = 0; takenMul = w.takenMul;
            bool fsbOn = Chal.Active(ref s.chal) && Chal.FirstStrikeBleed(s.chal.bufT) > 0;
            if (s.nfx == 0 && (s.own0 | s.own1 | s.own2 | s.own3 | s.own4 | s.own5 | s.own6 | s.own7) == 0 && w.flatPre == 0f && w.pGain == 0 && w.bleedOnHit == 0 && !fsbOn) return 0f;
            float flat; int gain = 0;
            if (w.disp > 0 && Fx.Owns(ref s, AxDeck.Tongs)) extraDmg += w.disp * ItemSystem.PassiveSkills.Effects.TemperTongs.Damage;   // 〈焼き入れの挟み〉: 使い捨てを使うたびの防御無視ダメージ (Terminals.cs:159-162・先頭の項)
            AxShield.SightSiege(ref s, w.aHits, w.wsShield, b.dFull, b.share, ref sightFlat, ref sightHp);   // DeckPerTurnDamage = dFull・DeckFutureHpWorth = 帳簿の割合
            if (b.lamp) takenMul = 0f;   // 〈無害灯〉(Terminals.cs:177・【起爆】の ×1.2 より前)
            AxPoison.Sight(ref s, T, w.pGain, w.aHits, ref extraDmg, ref takenMul, ref w.pIgn);
            if (b.cf != 0 || w.nPays > 0) AxCharge.Sight(ref s, w.aHits, w.nRbA, w.nReb, w.nPays, b.dFull, ref sightFlat, ref extraDmg);
            if ((s.bf != 0 || fsbOn) && w.aHits > 0) gain = AxBleed.Sight(s.bf, s.bleed, w.aHits, w.g0, w.g1, w.g2, w.g3, w.g4, w.g5, w.g6, w.g7, w.g8, FX.Div(b.dFull, (float)w.aHits), ref sightFlat, ref extraDmg);   // [rest-d]
            // flat: 端子の先の得 (flatPre・基本の札は 0) → o.poison × DeckPoisonDmg × dw (:296) → 攻撃したターン (〈鉤爪〉+ 撃ごとの出血) × DeckBleedDmg × dw (:297) → 端子の手札の操作と使い捨て
            flat = FX.Add(w.flatPre, FX.Mul(FX.Mul((float)w.pGain, b.poisonDmg), b.dw));
            if (w.aCount > 0) flat = FX.Add(flat, FX.Mul(FX.Mul((float)(w.bleedOnHit + gain), b.bleedDmg), b.dw));
            return flat;
        }

        /// <summary>候補 1 つの効用の後半: 【ジャスト防御】(:347) → 臨界 (:362) → specFlat → DeckSums の充電の本数 → OptimalUtilityCore (帳簿・readOut の枝)。 基本の札と端子の流れで共有 (第 3 波)。
        /// term = 端子の流れ (ws の端子の欄 = 必ず会心・会心倍率の上乗せ・別枠・与ダメ % の池・貫通を読む)。</summary>
        public static float EvalCore(ArrayView<int> T, ref BT b, ref St s, ref WS w, int nd, int enemyAtk, int eDef, bool ignoresGuard, int pen, int myHp, int enemyHp, int charge, int enemyMaxHp,
                                     bool term, float flat, float sightFlat, float sightHp, int extraDmg, float takenMul, out int gpOut, out float uNp)   // [F-tac] gpOut = gaugePips・uNp = 攻撃 0 本の抑止の前 (noAttackForced)
        {
            int jgEAtk = enemyAtk;
            if (w.enemyAtkMul < 1f) { jgEAtk = FX.RoundEven(FX.Mul((float)jgEAtk, w.enemyAtkMul)); if (jgEAtk < 0) jgEAtk = 0; }
            if (w.supSmoke > 0)
            {
                float sm = FX.Div((float)(100 - w.supSmoke), 100f);
                jgEAtk = FX.RoundEven(FX.Mul((float)jgEAtk, sm)); if (jgEAtk < 0) jgEAtk = 0;
            }
            int smokeAll = w.supSmoke > 0 ? w.supSmoke : w.supPostSmoke;
            float wsAtkMul = smokeAll > 0 ? FX.Mul(w.enemyAtkMul, FX.Div((float)(100 - smokeAll), 100f)) : w.enemyAtkMul;
            int eAtk = enemyAtk;   // 端子〈大結界〉×〈制圧の煙幕弾〉: OptimalUtilityCore は ws.enemyAtkMul で 1 回丸め、JustGuardForecast は 2 段階丸め
            int twinAtk = s.chal.twinAtk != 0 ? s.sAtk : 0;
            if (wsAtkMul < 1f)
            {
                eAtk = FX.RoundEven(FX.Mul((float)enemyAtk, wsAtkMul)); if (eAtk < 0) eAtk = 0;
                if (twinAtk > 0) { twinAtk = FX.RoundEven(FX.Mul((float)twinAtk, wsAtkMul)); if (twinAtk < 0) twinAtk = 0; }
            }
            AxShield.SightJg(ref s, T, w.aCount, w.blockRaw, w.guardShield, jgEAtk, ignoresGuard, enemyHp, b.dFull, ref sightFlat, ref extraDmg);
            AxHeat.Sight(ref s, nd, w.aCount, w.blkFired, w.nonAtk, w.aHits, w.aPips, w.oheat, b.dFull, b.dw, b.gShare, ref flat, ref sightFlat, ref extraDmg);   // 臨界の BOT の規則 (:362-376)
            int supHits = (w.aCount > 0 && w.aSum > 0) ? w.aHits : 0;
            AxRole.SightSupport(ref s, supHits, w.aCards, w.blkFired, w.supAmmo0, w.supAmmo1, w.supShots, w.supDmg, ref sightFlat, ref extraDmg, out w.supHold);   // 援護の BOT の規則 (:396-460)
            // 武器の配線の後のブロック (DeckSums Terminals.cs:134-135): 〈無我無心〉攻撃カード 1 枚なら防御の出目 1 個 +N・〈連刃〉追撃するターン +4。
            //   ws.blockRaw へ足すが、 【ジャスト防御】の見込み (JustGuardForecast・:347) は端子の結果 o のブロックを読むので、 その後ろで足す
            int blockRaw = w.blockRaw, aSum = w.aSum;
            if (b.wMuga && w.aCards == 1) blockRaw += CombatSystem.CombatRules.MugaBlock(w.bCount);
            if (s.wChainR > 0 && w.aHits >= ItemSystem.PassiveSkills.Effects.ChainBlade.NeedTerminals) blockRaw += ItemSystem.PassiveSkills.Effects.ChainBlade.Block;
            float specFlat = FX.Add(FX.Add(flat, FX.Mul(sightFlat, b.dw)), sightHp);   // specFlat = flat + sightFlat × dw + sightHp (:377)
            // DeckSums の充電の本数 (Terminals.cs:143-147): 払う → 満たす (〈大導電〉) → 足す (上限で止まる・上限は〈大導電＋〉の分を足してから)
            int cap = b.cap + w.capAdd;
            int ch = charge - w.cSpend > 0 ? charge - w.cSpend : 0;
            if (w.chargeFill != 0 && ch < cap) ch = cap;
            ch = ch + w.chargeAdd < cap ? ch + w.chargeAdd : cap;
            float c = FX.Div((float)(ch - charge), 3.5f);   // DeckChargePipsPerDie
            // OptimalUtilityCore (帳簿・readOut の枝)
            //   HP を払う (〈諸刃の剣〉) / 回復 (〈毒見役の小匙〉・端子〈包帯〉〈応急箱〉): myHpEff = min(最大 HP, max(1, HP − 払う) + 回復)・hpDelta (Combat.cs:1060-1063)。 防御無視 (〈麻痺の吹き矢〉の 5d・〈貫通弾〉): 敵の防御 0 (:1064)
            int effHeal = w.pHeal;
            if (effHeal > 0 && Chal.Active(ref s.chal))
            {
                float hm = Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinMeta);
                if (hm < 1f) { effHeal = FX.RoundEven(FX.Mul((float)effHeal, hm)); if (effHeal < 1) effHeal = 1; }
            }
            int myHpEff = myHp;
            if (w.selfDamage > 0 || effHeal > 0) { int h1 = myHp - w.selfDamage; if (h1 < 1) h1 = 1; myHpEff = h1 + effHeal; if (myHpEff > s.pmax) myHpEff = s.pmax; }
            int hpDelta = myHpEff - myHp;
            // 第 3 波 (武器): OptimalUtilityCore の aSumNew (Combat.cs:1061-1087): 出目 +% → 〈切り返し〉→〈シールドバッシュ〉・〈堅守の構え〉のシールド (このターンの被弾から)
            if (w.aCount > 0) aSum += w.aCount * CxFx.PerDie(ref s);   // aSumNew の攻撃端子調律 (Combat.cs:1071)   // [F-cx]
            if (s.dicePct > 0f && aSum > 0) aSum += AxWeapon.DiceScaled(aSum, s.dicePct);
            if ((b.wf & AxWeapon.RGuardCut) != 0 && w.aCount > 0 && w.bCount > 0) aSum += CombatSystem.CombatRules.GuardCutBonus(blockRaw);
            bool bashSpent = s.wBash > 0 && w.aCount > 0 && w.bCount == 0 && b.myShield > 0;
            int bashUsed = bashSpent ? CombatSystem.CombatRules.BashSpend(b.myShield, s.wBashAll != 0) : 0;
            if (bashSpent) aSum += CombatSystem.CombatRules.BashBonus(bashUsed, s.wBash);
            int shieldKept = b.myShield - bashUsed;
            if (b.steadfastReady && w.bCount >= ItemSystem.PassiveSkills.Effects.SteadfastStance.NeedBlockDice) blockRaw += ItemSystem.PassiveSkills.Effects.SteadfastStance.Shield;
            int garyo0 = b.wGaryo && w.aCards == 1 ? CombatSystem.CombatRules.GaryoPct(w.faceMax, s.wRolled, s.wMaxFace) : 0;   // ws.rolledMax (このターン振った目の最大)
            CritBot cbw = b.cb;   // ws.critMultAdd・ws.forceCrit・ws.damageMul (端子・ReadOutOneHit)
            float outMul = b.outMul; int myPen = s.pen;
            cbw.termMul = w.damageMul; outMul = FX.Add(outMul, w.outPct); myPen += w.armorPen;   // ws.damageMul・outPctAdd・armorPen (端子の札と役の軸の品の 6d・Combat.cs:684-693)
            if (term) { cbw.termCrit = w.critAdd; cbw.force = w.force; }
            int effDmg = ReadOutMain(ref cbw, w.aCount, aSum, w.aHits, w.aCards, w.faceMax, w.f0, w.f1, w.f2, w.f3, w.f4, w.f5, w.f6, w.f7, w.f8, b.atkPower, b.atkFlat, pen, outMul, b.fpct + AxWeapon.BotFinal(ref s, 1, w.bCount, b.execBoost, b.shattered),   // [rest-d]
                                     w.pIgn != 0 ? 0 : eDef, myPen, b.berserk, b.wMuga, w.other, garyo0, b.wVital2, s.wChainR);
            // [M11] 援護見込みダメージにも〈徒労〉・ボスダウン・ヴェスカ防御 (回避・シールド吸収＆反射) を織り込む
            int supEff = w.supDmg;
            if (supEff > 0)
            {
                supEff = CxFx.ToilCut(supEff, b.cb.toil);
                if (b.cb.downMul > 0f && supEff > 0) supEff = (int)FX.Mul((float)supEff, b.cb.downMul);
            }
            // 第 4 波: ヴェスカの予告 (Combat.cs:1131-1152): 回避の期待値で割る → シールドが先に吸う (吸われた分 × 反射率が自 HP へ)。 天与の盾の半減は本体に書き手が無い (VescaTables.RefTurn)
            float reflPen = 0f;
            int vescaShieldRem = s.vShield;
            if (w.aCount > 0)
            {
                if (Tac.VD(ref s) > 0f) effDmg = (int)FX.Mul((float)effDmg, FX.Sub(1f, Tac.VD(ref s)));   // [F-tac] 予告の値
                if (vescaShieldRem > 0) { int ab = vescaShieldRem < effDmg ? vescaShieldRem : effDmg; effDmg -= ab; vescaShieldRem -= ab; if (s.vRefl > 0f) reflPen = FX.Add(reflPen, FX.Mul((float)ab, s.vRefl)); }
            }
            if (supEff > 0)
            {
                if (Tac.VD(ref s) > 0f) supEff = (int)FX.Mul((float)supEff, FX.Sub(1f, Tac.VD(ref s)));
                if (vescaShieldRem > 0) { int ab = vescaShieldRem < supEff ? vescaShieldRem : supEff; supEff -= ab; vescaShieldRem -= ab; if (s.vRefl > 0f) reflPen = FX.Add(reflPen, FX.Mul((float)ab, s.vRefl)); }
            }
            // 第 3 波: 混乱ゲージ (DeckSums:127-131 の gaugePips = 攻撃に挿した面の和 + ItemGaugeEstimate)・割った瞬間に効く規則 (Combat.cs:1157-1160・〈大結界〉の後の攻撃を 0 に)
            bool steelReady = Chal.Active(ref s.chal) && Chal.HasSteel(s.chal.debT) && !Chal.SteelUsed(ref s.chal);
            int eA = eAtk;
            bool instBreak = false; int gaugePips = 0;
            if ((s.wFl & 2) != 0)
            {
                int perHit = b.gFerv + (b.gBash && w.bCount == 0 ? ItemSystem.PassiveSkills.Effects.ShieldBash.NotchPct : 0)
                           + ((s.wFl & 32) != 0 ? ItemSystem.PassiveSkills.Effects.CatfishSpine.Gauge : 0) + ((s.wFl & 16) != 0 ? ItemSystem.PassiveSkills.Effects.ArmorStitchNeedle.Gauge : 0)
                           + ((s.wFl & 1024) != 0 && w.fnb >= CombatSystem.TerminalCards.SwitchboardNeed ? ItemSystem.PassiveSkills.Effects.PrimedSwitchboard.Gauge : 0), once = 0;   // 〈仕込みの切替器〉(山札の軸・端子の流れだけ w.fnb > 0)   // ItemGaugeEstimate の順 (Terminals.cs:86-93)
                if (w.aHits > 0)
                {
                    if (w.aHits == 1 && (s.wFl & 256) != 0) once += ItemSystem.PassiveSkills.Effects.NickAppraisal.Gauge;
                    if (w.aHits == 1 && (s.wFl & 512) != 0) once += ItemSystem.PassiveSkills.Effects.HeavenEyeGuard.Gauge;
                    if (w.aCards == 1 && b.gGaryoItem)   // 〈画竜点睛〉(Terminals.cs:96-101)
                    {
                        int gp = CombatSystem.CombatRules.GaryoPct(w.faceMax, s.wRolled, s.wMaxFace);
                        if (gp >= ItemSystem.PassiveSkills.Effects.GaryoTensei.FinalPct) once += ItemSystem.PassiveSkills.Effects.GaryoTensei.NotchPct;
                        else if (gp > 0) once += ItemSystem.PassiveSkills.Effects.GaryoTensei.RollMaxNotchPct;
                    }
                    if ((s.wFl & 64) != 0) once += CombatSystem.BleedCore.PressGauge;
                    if ((s.wFl & 128) != 0 && s.chgSpent + w.cSpend >= ItemSystem.PassiveSkills.Effects.LightningStake.Need) once += ItemSystem.PassiveSkills.Effects.LightningStake.Gauge;
                }
                gaugePips = w.gPips + (w.aHits > 0 ? perHit * w.aHits + once : 0) + AxRole.GaugeEst(ref s, w.supDmg, w.supAmmo1, supHits);
                instBreak = (s.wFl & 1) == 0 && (effDmg < enemyHp || steelReady) && Tac.BG(ref s) + gaugePips >= Tac.BGM(ref s);   // [F-tac] 予告の値
                if (instBreak && s.wDKind != BossFx.KResisted) { eA = 0; twinAtk = 0; }
            }
            int extraAll = extraDmg + supEff;
            if (extraAll > 0) effDmg = (effDmg > 0 ? effDmg : 0) + extraAll;   // 品の軽減不可ダメージ＋援護見込み (Combat.cs:1234)
            bool killsBeforeHit = effDmg >= enemyHp && !steelReady;   // Combat.cs:1163 (敵の攻撃の前に倒す見込み・〈鋼の皮膚〉が残っている間は HP1 で反撃してくる)
            int block = blockRaw;
            if (Chal.Active(ref s.chal) && block > 0)
            {
                float pcut = Chal.SinPrideBlockCutPct(s.chal.sinMeta);
                if (pcut > 0f) block = FX.RoundEven(FX.Mul((float)block, FX.Sub(1f, FX.Div(pcut, 100f))));
            }
            block += w.supPostBlk;   // [M11] 攻撃命中時援護ブロック (大罪:傲慢のカット非対象)
            if (s.vAwl != 0) { block -= eA * CombatSystem.CombatManager.PierceAwlPerAttack; if (block < 0) block = 0; }   // 第 4 波: 〈貫きの錐〉(Combat.cs:1164・敵の攻撃 1 につきブロック −2)
            if (ignoresGuard) block = 0;
            else block = CxFx.Pierce(ref s, block, T);
            float prideShCut = Chal.Active(ref s.chal) ? Chal.SinPrideShieldCutPct(s.chal.sinMeta) : 0f;
            int effWsShield = w.wsShield;
            if (prideShCut > 0f && effWsShield > 0) effWsShield = FX.RoundEven(FX.Mul((float)effWsShield, FX.Sub(1f, FX.Div(prideShCut, 100f))));
            int shEff = ignoresGuard ? 0 : effWsShield;
            int taken = eA - block - shEff; if (taken < 0) taken = 0;   // このターンの端子のシールドだけ引く (Combat.cs:1169・持ち越しは引かない)
            if (b.hitBonus > 0 && eA - block > 0) taken += b.hitBonus;                                // 〈剛力〉〈闇技〉〈研ぎ澄まし〉〈反撃態勢〉(Combat.cs:1171)
            int hit1Raw = eA - block > 0 ? eA - block : 0, hit2Raw = 0;
            if (hit1Raw > 0) hit1Raw += b.hitBonus;
            if (twinAtk > 0 && eA > 0)
            {
                int over = eA - block > 0 ? eA - block : 0;
                int shieldLeft = shEff - over > 0 ? shEff - over : 0;
                int t2 = twinAtk - block - shieldLeft; if (t2 > 0) taken += t2;
                hit2Raw = twinAtk - block > 0 ? twinAtk - block : 0;
            }
            else if (b.dbl && w.bCount > w.aCount && eA > 0)                                               // 〈多頭攻撃〉(Combat.cs:1176)
            {
                int over = eA - block > 0 ? eA - block : 0;
                int shieldLeft = shEff - over > 0 ? shEff - over : 0;
                int t2 = eA - block - shieldLeft; taken += t2 > 0 ? t2 : 0;
                hit2Raw = over;
            }
            if (takenMul < 1f && !ignoresGuard) taken = FX.RoundEven(FX.Mul((float)taken, takenMul));   // Combat.cs:1182 (〈瘴気の外套〉・端子の被ダメ −%・起爆の代償 ×1.2 / ×1.25 は 1 未満の時だけ)
            taken = AxCrit.BotMask(ref b.cb, taken, w.aHits, ignoresGuard);   // 〈死相の面頬〉(Combat.cs:1184・集中が外れた時の上乗せ 0 は起動時に確かめた)
            taken += (int)reflPen;   // 第 4 波: ヴェスカのシールドの反射の見込み (Combat.cs:1194)
            // 【ジャスト防御】の見込み (Combat.cs:1196・盾〈黎明〉〈城壁〉・挑戦カード〈見切り〉が読む) と〈黎明〉の削り (:1200)。 敵の攻撃は〈大結界〉と割った瞬間の後 (eA)
            int jgW = CombatSystem.ShieldCore.JustWidth + (Chal.Active(ref s.chal) ? Chal.JustWidthAdd(s.chal.bufT) : 0);
            bool jgNow = taken == 0 && CombatSystem.ShieldCore.IsJustGuard(eA, block + effWsShield + shieldKept, jgW);
            if (jgNow && Chal.Active(ref s.chal)) { int jc = Chal.JustCounter(s.chal.bufT); if (jc > 0) effDmg += jc; }
            if ((b.wf & AxWeapon.RDaybreak) != 0 && taken == 0)
            {
                int units = eA / ItemSystem.PassiveSkills.Effects.Daybreak.PerUnit;
                if (units > 0) effDmg += CombatSystem.CombatRules.DaybreakCut(enemyMaxHp > 1 ? enemyMaxHp : 1, units, jgNow);
            }
            if (killsBeforeHit) taken = (int)reflPen;   // Combat.cs:1210 (倒す手は 1 体目の攻撃を受けない。 反射は自分の攻撃で起きるので残す)
            // 第 4 波: 〈処刑人の烙印〉(Combat.cs:1213): 攻撃の後の HP が最大の 20% 以下なら死ぬ見込み
            if (s.vExec != 0 && myHpEff - taken <= FX.Ceil(FX.Mul((float)s.pmax, CombatSystem.CombatRules.ExecuteHpRatio))) taken = myHpEff;
            // #107 収支で決まる敵のパッシブと〈吸血〉(Combat.cs:1216-1245)
            int enemyHeal = 0; bool balancePlus = false;
            if (b.balRead)
            {
                bool enemyAttacks = !killsBeforeHit;
                float tm = takenMul < 1f ? takenMul : 1f;
                int h1 = 0, hAll = 0;
                if (enemyAttacks) { h1 = FX.RoundEven(FX.Mul((float)hit1Raw, tm)); hAll = FX.RoundEven(FX.Mul((float)(hit1Raw + hit2Raw), tm)); }
                int pool = shieldKept + effWsShield;   // shieldKept (〈シールドバッシュ〉で使った分を引く) + このターンの端子のシールド
                int hp1 = h1 - pool > 0 ? h1 - pool : 0, hpAll = hAll - pool > 0 ? hAll - pool : 0, shieldAfter = pool - hAll > 0 ? pool - hAll : 0;
                int bal = effDmg - hpAll;
                balancePlus = bal > 0;
                int chip = bal > 0 ? b.chipPlus : bal < 0 ? b.chipMinus : 0;
                if (chip > 0) { int abs = chip < shieldAfter ? chip : shieldAfter; chip -= abs; shieldAfter -= abs; taken += chip; }   // ShieldAbsorbsUnmitigable
                if (enemyAttacks && b.endTurnUnmit > 0) { int uDmg = b.endTurnUnmit - shieldAfter; if (uDmg > 0) taken += uDmg; }
                if (enemyAttacks && b.life > 0)
                {
                    int hpLeft = effDmg >= enemyHp ? (steelReady ? 1 : 0) : enemyHp - effDmg;
                    int lh = LifeHeal(hp1, b.life), room = enemyMaxHp - hpLeft; if (room < 0) room = 0;
                    enemyHeal = lh < room ? lh : room;
                }
            }
            float nextTurnExtra = balancePlus ? FX.Add((float)b.nextHit, b.nextAtk) : 0f;
            float u = FX.Sub(specFlat, Ledger(T, b.agb, ref s, enemyHp, effDmg, taken, b.dFull, s.wFuture, b.share, enemyHeal, nextTurnExtra, b.life, enemyMaxHp, steelReady));   // specFlat − 帳簿 (先の攻撃 = FutureEnemyAtk)
            if (hpDelta != 0) u = FX.Add(u, (float)hpDelta);   // Combat.cs:1253
            if (w.kill != 0f && !steelReady && w.aCount > 0 && effDmg >= enemyHp) u = FX.Add(u, FX.Mul(w.kill, 1f));   // 端子の撃破のボーナス (Combat.cs:1259・hpUnit = 1・撃破のボーナスの札は全部攻撃の種類なので攻撃なしの枝は来ない)
            // 盾〈城壁〉(Combat.cs:1261): 余ったブロック × 率 (ジャスト防御なら固定) のシールドを半値で・〈シールドバッシュ〉で使ったシールドはこのターンの被弾を吸えない (:1264)
            if (s.wBul > 0)
            {
                int bul = CombatSystem.CombatRules.BulwarkGain(block, eA, s.wBul, jgNow, s.wBulJust);
                if (prideShCut > 0f && bul > 0) bul = FX.RoundEven(FX.Mul((float)bul, FX.Sub(1f, FX.Div(prideShCut, 100f))));
                u = FX.Add(u, FX.Mul(FX.Mul(0.5f, b.wDef), (float)bul));
            }
            if (bashSpent) { int over = eA - block > 0 ? eA - block : 0; u = FX.Sub(u, FX.Mul(b.wDef, (float)(bashUsed < over ? bashUsed : over))); }
            if (taken >= myHpEff) u = FX.Sub(u, 10000f);
            // 第 3 波: 混乱ゲージ (Combat.cs:1272-1293)
            if (instBreak)
            {
                if (s.wDKind == BossFx.KBig)
                {
                    u = FX.Add(u, FX.Mul(FX.Mul(DownShare, (float)(s.wDNext > 0 ? s.wDNext : 0)), 1f));
                    float dm = Chal.Active(ref s.chal) ? Chal.BossDownTakenMul(s.chal.debT) : Interop.IntAsFloat((uint)T[TI.DownMulBits]);
                    u = FX.Add(u, FX.Mul(FX.Mul(FX.Sub(dm, 1f), (float)s.wFuture), b.share));
                }
                else if (s.wDKind == BossFx.KResisted) u = FX.Sub(u, FX.Mul(FX.Mul(DownShare, (float)s.wDHeavyNext), 1f));
                else if (s.wDHold > 0) u = FX.Sub(u, FX.Mul(FX.Mul(DownShare, (float)s.wDHold), 1f));
            }
            else if ((s.wFl & 2) != 0 && (s.wFl & 1) == 0 && s.wDToHeavy >= 1 && s.wDHeavyAtk > 0 && !killsBeforeHit)
            {
                int rest = Tac.BGM(ref s) - (Tac.BG(ref s) + gaugePips);   // [F-tac]
                if (rest > 0 && (float)rest <= FX.Mul((float)s.wDToHeavy, FX.Mul(CombatBridge.DownPerTurn(ref s, T) /* [F-cmb2] */, (float)s.nd))) u = FX.Add(u, FX.Mul(FX.Mul(FX.Mul(DownShare, ReadyShare), (float)s.wDHeavyAtk), 1f));
            }
            // 〈烈炎〉(Combat.cs:1353-1380): 積もる見込み = シールドで受ける主攻撃 ÷ N・〈業火〉で返る分
            if ((s.wFl & 4) != 0)
            {
                int shieldAbs = 0;
                if (!killsBeforeHit)
                {
                    float tmB = takenMul < 1f ? takenMul : 1f;
                    int hitsB = FX.RoundEven(FX.Mul((float)(hit1Raw + hit2Raw), tmB));
                    int pool = shieldKept + effWsShield;   // 持ち越し (〈シールドバッシュ〉で使った分を除く) + このターンの端子 (Combat.cs:1361)
                    shieldAbs = pool < hitsB ? pool : hitsB;
                }
                int blazeGain = s.wBlazePer > 0 && shieldAbs > 0 ? shieldAbs / s.wBlazePer : 0;
                if ((s.wFl & 8) != 0 && s.wTeleToHeavy >= 0 && (s.wFl & 1) == 0)
                {
                    int ttk = effDmg > 0 ? FX.Ceil(FX.Div((float)enemyHp, (float)effDmg)) : Horizon;
                    if (ttk > Horizon) ttk = Horizon;
                    int bz0 = Tac.BZ(ref s) /* [F-tac] */, th = s.wTeleToHeavy;
                    if (th == 0 && !killsBeforeHit) u = FX.Sub(u, (float)(bz0 * s.wBurstPer));
                    int nextIn = th == 0 ? (s.wPeriodNow > 1 ? s.wPeriodNow : 1) : th;
                    int stacksThen = (th == 0 ? 0 : bz0) + blazeGain;
                    if (nextIn <= ttk) u = FX.Sub(u, (float)(stacksThen * s.wBurstPer));
                }
            }
            u = FX.Add(u, FX.Mul(FX.Mul(FX.Mul(b.wChg, b.chargeMul), c), 2f));
            u = FX.Add(u, FX.Mul(0.01f, (float)w.aCount));
            gpOut = gaugePips; uNp = u;   // [F-tac]
            if (w.aCount == 0)
            {
                int t1 = eA - (block - w.maxBlockDie); if (t1 < 0) t1 = 0;
                if (twinAtk > 0 && eA > 0)
                {
                    int blk1 = block - w.maxBlockDie; if (blk1 < 0) blk1 = 0;
                    int t1b = twinAtk - blk1; if (t1b > 0) t1 += t1b;
                }
                bool onlySurvives = (t1 >= myHpEff || b.endTurnUnmit >= myHpEff) && taken < myHpEff;
                bool holdGauge = (s.wFl & 2) != 0 && (s.wFl & 1) == 0 && (s.wDToHeavy == 1 || s.wDToHeavy == 2) && (float)(Tac.BGM(ref s) - Tac.BG(ref s)) /* [F-tac] */ <= FX.Mul(CombatBridge.DownPerTurn(ref s, T) /* [F-cmb2] */, (float)s.nd);   // downGaugePerTurn = 面の平均 × 出目の数   // downGaugeNoAttackHold (Combat.cs:1395)
                bool holdSup = w.supHold != 0 || (w.supDmg > 0 && effDmg >= enemyHp);
                if (!onlySurvives && !holdGauge && !holdSup) u = FX.Sub(u, 10000f);
            }
            return u;
        }

        /// <summary>1 ターンの配線の判断。 ワープの 32 本が同じ引数で呼ぶ (盤面の計算は 32 本とも同じ値)。 戻り値 = 選んだ候補の番号 (全部の本で同じ)。
        /// dbg (dbgBase ≥ 0 の時): 候補ごとの効用のビット (飛ばした重複は本物と同じく元の候補の値・候補の外は 0)。 bestUOut = 最良の効用 (第 4 波: 振り直しの BestUtilityOf)。
        /// 第 4 波: 配線と振り直しの判断 (AxReroll) の 3 か所から呼ぶのでインラインにしない (PORTING §8-1 の 4)。</summary>
        public static int Choose(ArrayView<int> T, int enemy, int turn, uint kinds, uint caps, int m, int nd, int d0, int d1, int d2,
                                 int enemyAtk, int eDef, bool ignoresGuard, int pen, bool berserkOn, int myHp, int enemyHp, int charge,
                                 int bleedFlags, int bleed, int enemyMaxHp,
                                 int lane, ArrayView<int> dbg, long dbgBase, ref St s, out int bestCode, out float bestUOut)
        {
            BT b = Prep(T, enemy, turn, nd, d0, d1, d2, enemyAtk, eDef, pen, berserkOn, ref s, false);
            return ChoosePrepped(T, ref b, kinds, caps, m, nd, d0, d1, d2, enemyAtk, eDef, ignoresGuard, pen, myHp, enemyHp, charge, bleedFlags, bleed, enemyMaxHp, lane, dbg, dbgBase, ref s, out bestCode, out bestUOut);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int ChoosePrepped(ArrayView<int> T, ref BT b, uint kinds, uint caps, int m, int nd, int d0, int d1, int d2,
                                 int enemyAtk, int eDef, bool ignoresGuard, int pen, int myHp, int enemyHp, int charge,
                                 int bleedFlags, int bleed, int enemyMaxHp,
                                 int lane, ArrayView<int> dbg, long dbgBase, ref St s, out int bestCode, out float bestUOut)
        {
            // 第 3 波 (役): 立つ役は出目で決まるので、 連なりの賽の倍化と 6d (役の軸の品) はターンに 1 回 (Resolve の 5 の頭・6d・TerminalCards.cs:999・1297)。
            //   ws.damageMul → 1 撃の見込みの別枠の掛け算・ws.outPctAdd → 池・ws.armorPen → 貫通 (EvalCore)。 端子の流れは AxTerm.Resolve の 6d が TO に入れる
            bool dblr = AxRole.Doubler(ref s, nd, d0, d1, d2) || s.ts.dbl != 0;   // [F-tac] 〈倍化の共鳴玉〉の doubleAll (TerminalCards.cs:1003・基本の道)
            int bestGp = 0; float bestNp = float.NegativeInfinity; bool anyA = false;   // [F-tac]
            int cap = b.cap, cf = s.cf, tunerLeft = AxCharge.TunerLeft(ref s), forkCost = s.chgForkCost;
            int dieK = AxDie.Has6b(s.dieK) ? s.dieK : 0;
            bool heavyNow = (dieK != 0 || s.dieK == AxDie.K_Heavy || s.sup.items != 0) && BossFx.IsHeavy(ref s, T, s.bEb, s.turn);
            bool dieHeavy = dieK != 0 && heavyNow;   // [rest-c] 6b の賽・env.heavyTurn (Terminals.cs:158)
            bool heavyDie = s.dieK == AxDie.K_Heavy && heavyNow;

            // ── 候補ごとの効用 (この本の受け持ち = 番号 % 32 == lane) ──
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            float bestU = float.NegativeInfinity; int best = 0x7FFFFFFF;
            bestCode = 0;
            // 候補 32 個ごとに 1 周。 周の頭で、 この本の受け持ち (rb + lane 番目の候補) を 32 本そろって探し、 そのあと 32 本が同時に自分の候補の効用を出す。
            //   候補の輪の中に「自分の番でなければ continue」と書くと、 1 本が効用を出す間ほかの 31 本が待ち、 ワープが候補の数だけ直列に回る (PORTING §8)
            // 受け持ちの探し方 (速さの直し 2): 番号 (Enumerate の並びの通し番号) を 32 個ずつ、 1 本が 1 個の容量を見て印をワープで集める (全部の本が同じ印を持つ)。
            //   挿せる手の通し番号 = 印の下からの数。 番号を 1 個ずつ 32 本そろって数える輪 (番号の数 × 40 命令) をやめた。 候補の番号・順は前と同じ
            //   番号の 32 個の組 (wb から) は周をまたいで続きから見る (cnt = wb より前の候補の数)。 1 組が 2 つの周にまたがる時は、 次の周でもう一度見る
            int inv = DecodeInv(radix), wb = 0, cnt = 0, cntAll = 0;
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            bool more = true, skipDup = dbgBase < 0;
            for (int rb = 0; more; rb += Lanes)
            {
                int code = -1, me = -1, s0, s1, s2;
                for (;;)
                {
                    if (wb >= total) { more = false; break; }
                    int cd = wb + lane;
                    DecodeFast(cd, radix, inv, nd, out int q0, out int q1, out int q2);
                    bool capOk = (cd < total) & CapOk(q0, q1, q2, caps) & ((maxW <= 0) | ((q0 >= 0 ? 1 : 0) + (q1 >= 0 ? 1 : 0) + (q2 >= 0 ? 1 : 0) <= maxW));
                    bool dupQ = skipDup & (((nd > 1) & (d0 == d1) & (q0 > q1)) | ((nd > 2) & (((d0 == d2) & (q0 > q2)) | ((d1 == d2) & (q1 > q2)))));
                    uint okAll = WarpOr(capOk ? 1u << lane : 0u);
                    uint ok = WarpOr((capOk & !dupQ) ? 1u << lane : 0u);
                    int k = rb + lane - cnt, pc = IntrinsicMath.BitOperations.PopCount(ok);
                    bool take = (k >= 0) & (k < pc);
                    int bPos = take ? KthBit(ok, k) : 0;
                    code = take ? wb + bPos : code;
                    me = take ? (skipDup ? cntAll + IntrinsicMath.BitOperations.PopCount(okAll & ((1u << bPos) - 1u)) : rb + lane) : me;
                    if (cnt + pc > rb + Lanes) break;
                    cnt += pc; cntAll += IntrinsicMath.BitOperations.PopCount(okAll); wb += Lanes;
                    if (cnt == rb + Lanes) break;
                }
                if (code < 0) continue;   // この周にこの本の候補は無い
                DecodeFast(code, radix, inv, nd, out s0, out s1, out s2);
                // 同じ目の出目どうしを入れ替えただけの手は、 本物は先の手の効用を写す (Terminals.cs:417-431)。 先の手 = 同じ目の中で挿し先が昇順の手なので、 それ以外は数えない (同点は番号の小さい方が勝つので選ばれない)
                bool dup = !skipDup && ((nd > 1 && d0 == d1 && s0 > s1) || (nd > 2 && ((d0 == d2 && s0 > s2) || (d1 == d2 && s1 > s2))));
                if (s.contre != 0) RestB.NoAttack(kinds, ref s0, ref s1, ref s2);   // [rest-b] コントラタック (Resolve が外す)
                if (s.prevHpLoss <= 0)
                {
                    if (s0 >= 0 && ((kinds >> (4 * s0)) & 15) == 2) s0 = -1;
                    if (nd > 1 && s1 >= 0 && ((kinds >> (4 * s1)) & 15) == 2) s1 = -1;
                    if (nd > 2 && s2 >= 0 && ((kinds >> (4 * s2)) & 15) == 2) s2 = -1;
                }
                // Resolve の基本の札: 端子ごとに挿した目の和を攻撃・ブロック・基本〈応急処置〉へ
                int aCount = 0, aSum = 0, aHits = 0, bCount = 0, blockRaw = 0, chargeAdd = 0, maxBlockDie = 0, faceMax = 0, cCount = 0, bSlots = 0, cSlots = 0, otherDice = 0, gPips = 0;   // gPips = 攻撃に挿した止まった面 (NativeDice・第 4 波)   // faceMax = ws.atkFaceMax (〈鷹匠の革手袋〉)・otherDice (〈無我無心〉)
                ulong sums = 0;   // 端子ごとの挿した目の和 (5c の再起動)
                int mn0 = 0, mx0 = 0, mn1 = 0, mx1 = 0, mn2 = 0, mx2 = 0, as0 = -1, as1 = -1, as2 = -1;   // 攻撃の撃 (場の順) ごとの挿した目の最小・最大と端子 (5d・5f)
                for (int i = 0; i < nd; i++)
                {
                    int sl = i == 0 ? s0 : i == 1 ? s1 : s2;
                    if (sl < 0) continue;
                    int v = Die(i, d0, d1, d2);
                    int kd = (int)((kinds >> (4 * sl)) & 15);
                    if (kd == 0) { aCount++; aSum += v; if (v > faceMax) faceMax = v; gPips += i == 0 ? s.wN0 : i == 1 ? s.wN1 : s.wN2; }
                    else if (kd == 1) { bCount++; blockRaw += v; if (v > maxBlockDie) maxBlockDie = v; bSlots |= 1 << sl; }
                    else if (kd == 2) { cCount++; cSlots |= 1 << sl; }
                    if (kd != 0) otherDice += v;   // DeckSums の ws.otherDice (Terminals.cs:123)
                    sums += (ulong)(uint)v << (8 * sl);
                }
                CxFx.BotSums(ref s, nd, s0, s1, s2, kinds, d0, d1, d2, ref aSum, ref blockRaw, ref chargeAdd, ref sums);   // 〈使命感〉〈罪悪感〉(BOT も同じ Resolve の env)   // [F-cx]
                int aPips = aSum;   // o.attackPips (攻撃の端子に挿した出目の合計・再起動と 5f の前・兆し読みの倍化の前)
                if (heavyDie)
                {
                    aSum *= 2; blockRaw *= 2;
                    for (int sl = 0; sl < m; sl++)
                    {
                        int kd = (int)((kinds >> (4 * sl)) & 15);
                        if (kd == 0 || kd == 1)
                        {
                            int sv = (int)((sums >> (8 * sl)) & 0xFF);
                            if (sv > 0) sums = (sums & ~(0xFFUL << (8 * sl))) | ((ulong)(uint)(sv * 2) << (8 * sl));
                        }
                    }
                }
                if (dblr) { aSum *= 2; blockRaw *= 2; chargeAdd *= 2; }   // 連なりの賽の倍化 (端子の効果が 2 回・挿した目の和 sums は 1 回分)
                int faHeal = 0;
                if (cSlots != 0 && s.prevHpLoss > 0)
                {
                    int times = dblr ? 2 : 1;
                    for (int sl = 0; sl < m; sl++)
                    {
                        if ((cSlots & (1 << sl)) == 0) continue;
                        int sum = (int)((sums >> (8 * sl)) & 0xFF);
                        if (sum <= 0) continue;
                        int pct = sum * CombatSystem.TerminalCards.FirstAidBasicPct;
                        if (pct > 100) pct = 100;
                        int h = (s.prevHpLoss * pct + 50) / 100;
                        if (h < 1) h = 1;
                        if (h > s.prevHpLoss) h = s.prevHpLoss;
                        for (int t = 0; t < times; t++)
                        {
                            int can = s.prevHpLoss - faHeal;
                            if (can < 0) can = 0;
                            int add = h < can ? h : can;
                            faHeal += add;
                        }
                    }
                }
                if (aCount > 0)
                for (int sl = 0; sl < m; sl++)
                {
                    if (((kinds >> (4 * sl)) & 15) != 0) continue;
                    int mn = 0x7FFFFFFF, mx = 0, num = 0;
                    for (int i = 0; i < nd; i++)
                    {
                        if ((i == 0 ? s0 : i == 1 ? s1 : s2) != sl) continue;
                        int v = Die(i, d0, d1, d2); num++;
                        if (v < mn) mn = v; if (v > mx) mx = v;
                    }
                    if (num == 0) continue;
                    if (aHits == 0) { mn0 = mn; mx0 = mx; as0 = sl; } else if (aHits == 1) { mn1 = mn; mx1 = mx; as1 = sl; } else { mn2 = mn; mx2 = mx; as2 = sl; }
                    aHits++;
                }
                // 5c (充電の品): 再起動の撃・ブロックは攻撃の合計・撃の数・ブロックに入る (Resolve に BotReboot = Auto・overclock = true を渡す・Terminals.cs:1346)
                int cPays = 0, cSpend = 0, cReb = 0, nRbA = 0, rbS0 = -1, rbS1 = -1, rbS2 = -1;   // [rest-d]
                if (cf != 0)
                {
                    AxCharge.Resolve5c(cf, true, charge, cap, tunerLeft, forkCost, s.chgSpends, enemyAtk, kinds, sums, m, blockRaw, aHits, dblr ? 2 : 1,
                                       out cPays, out _, out _, out _, out cSpend, out cReb, out nRbA, out int rbA0, out int rbA1, out int rbA2, out rbS0, out rbS1, out rbS2,   // [rest-d]
                                       out int cBlockX, out _, out _, out _, s.chal.bufT);   // [rest-d]
                    aSum += rbA0 + rbA1 + rbA2; blockRaw += cBlockX;   // [rest-d]
                }
                int aFired = aHits;   // 発動した攻撃の端子 (〈留め金〉〈蛇血瓶〉)
                // 再起動の撃 (後ろに付く・元の端子の挿した目で 5f を見る)
                int mn3 = 0, mx3 = 0, mn4 = 0, mx4 = 0, mn5 = 0, mx5 = 0;   // [rest-d]
                for (int q = 0; q < nRbA; q++)
                {
                    int rs = q == 0 ? rbS0 : q == 1 ? rbS1 : rbS2;   // [rest-d]
                    int rmn = rs == as0 ? mn0 : rs == as1 ? mn1 : mn2, rmx = rs == as0 ? mx0 : rs == as1 ? mx1 : mx2;
                    if (aHits == 1) { mn1 = rmn; mx1 = rmx; } else if (aHits == 2) { mn2 = rmn; mx2 = rmx; } else if (aHits == 3) { mn3 = rmn; mx3 = rmx; } else if (aHits == 4) { mn4 = rmn; mx4 = rmx; } else { mn5 = rmn; mx5 = rmx; }   // [rest-d]
                    aHits++;
                }
                // 5d (毒の品): 毒・回復・ブロック (o.blockAdd)・被ダメ −35%・防御無視 → DeckSums の ws.heal / blockRaw / takenMul / ignoreDefense
                int pGain = 0, pHeal = 0, pBlock = 0; bool pMantle = false, pIgn = false;
                if (s.pf != 0)
                {
                    AxPoison.Hits5d(s.pf, s.poison, aFired, aHits, aCount, bCount, mx0, mx1, mx2, out pGain, out pHeal, out pBlock, out pMantle, out pIgn);
                    blockRaw += pBlock;
                }
                pHeal += faHeal;
                // 5e (シールドの品): 端子のシールド (ws.shield = o.shield − o.shieldSpend・Terminals.cs:153)
                int wsShield = s.shf != 0 ? AxShield.Hits5e(s.shf, bCount, nd, enemyAtk) : 0;
                // 5f (出血の品・場の順・再起動の撃も): 撃ごとの攻撃 +N は攻撃の合計に入る (o.attackAdd)。 撃ごとの出血は DeckSums の出血の規則へ
                int g0 = 0, g1 = 0, g2 = 0, g3 = 0, g4 = 0, g5 = 0;   // [rest-d]
                if (bleedFlags != 0 && aHits > 0)
                {
                    AxBleed.Hits5f(bleedFlags, bleed, enemyHp, enemyMaxHp, aHits, aFired, mn0, mx0, mn1, mx1, mn2, mx2, mn3, mx3, mn4, mx4, mn5, mx5, 0, 0, 0, 0, 0, 0,   // [rest-d]
                                   out int a0, out int a1, out int a2, out int a3, out int a4, out int a5, out _, out _, out _, out g0, out g1, out g2, out g3, out g4, out g5, out _, out _, out _);   // [rest-d]
                    aSum += a0 + a1 + a2 + a3 + a4 + a5;   // [rest-d]
                }
                // 5g (臨界の品): 〈燻りの革胸当て〉のブロック (発動・再起動した防御の端子ごと) は o.blockAdd へ
                int bFired = IntrinsicMath.BitOperations.PopCount((uint)bSlots);
                int cFired = IntrinsicMath.BitOperations.PopCount((uint)cSlots);
                int blkFired = cReb - nRbA + bFired;
                if (s.hf != 0) blockRaw += AxHeat.Block5g(s.hf, blkFired);
                // 6e (挑戦カード ApplyCardBuffs): 〈刃研ぎ〉〈追い打ち〉〈初太刀〉
                if (Chal.Active(ref s.chal))
                {
                    int cEach = Chal.BladeAtk(s.chal.bufT) + (s.bActive != 0 ? Chal.PursuitAtk(s.chal.bufT) : 0);
                    if (cEach > 0 && aHits > 0) aSum += cEach * aHits;
                    int fsb = s.turn == 1 ? Chal.FirstStrikeBleed(s.chal.bufT) : 0;
                    if (fsb > 0 && aHits > 0) { g0 += fsb; if (aHits > 1) g1 += fsb; if (aHits > 2) g2 += fsb; if (aHits > 3) g3 += fsb; if (aHits > 4) g4 += fsb; if (aHits > 5) g5 += fsb; }
                }
                if (dieK != 0)   // [rest-c] 6b (DiePassives.ApplyToTerminals): 攻撃 → ws.aSum・ブロック・充電・夜番のシールド → ws.shield
                {
                    int dk0 = s0 >= 0 ? (int)((kinds >> (4 * s0)) & 15) : -1, dk1 = nd > 1 && s1 >= 0 ? (int)((kinds >> (4 * s1)) & 15) : -1, dk2 = nd > 2 && s2 >= 0 ? (int)((kinds >> (4 * s2)) & 15) : -1;
                    AxDie.Pure6b(dieK, nd, d0, d1, d2, dk0, dk1, dk2, s.rrTurn > 0, s.eMaxDie, dieHeavy, aCount, s.ts.emberC, out int dA, out int dB, out int dC, out int dS, out _);
                    aSum += dA; blockRaw += dB; chargeAdd += dC; wsShield += dS;
                }
                AxRole.Support6dBasic(ref s, aFired, bFired, cFired, nRbA, nd - (aCount + bCount + cCount), enemyHp, heavyNow,
                                      out int supAmmo0, out int supAmmo1, out int supBlk, out int supDraw, out int supSmoke, out int supShots, out int supDmg,
                                      out int supPostBlk, out int supPostSmoke);
                blockRaw += supBlk;
                var w = new WS();
                w.aCount = aCount; w.aSum = aSum; w.aHits = aHits; w.aCards = aFired; w.bCount = bCount; w.nonAtk = bCount + cCount; w.blockRaw = blockRaw; w.chargeAdd = chargeAdd; w.maxBlockDie = maxBlockDie;
                w.faceMax = faceMax; w.f0 = mx0; w.f1 = mx1; w.f2 = mx2; w.f3 = mx3; w.f4 = mx4; w.f5 = mx5; w.aPips = aPips; w.nRbA = nRbA; w.nReb = cReb; w.nPays = cPays; w.cSpend = cSpend; w.blkFired = blkFired;
                w.pGain = pGain; w.pHeal = pHeal; w.pIgn = pIgn ? 1 : 0; w.wsShield = wsShield; w.guardShield = (s.shield > 0 ? s.shield : 0) + wsShield; w.g0 = g0; w.g1 = g1; w.g2 = g2; w.g3 = g3; w.g4 = g4; w.g5 = g5;   // [rest-d] (上の行の f4・f5 も)
                w.takenMul = pMantle ? AxPoison.MantleMul(T) : 1f; w.damageMul = 1f; w.outPct = 0f; w.armorPen = 0; w.enemyAtkMul = 1f; w.other = otherDice; w.gPips = gPips;
                if (supDraw > 0) w.flatPre = FX.Mul(FX.Mul((float)supDraw, 4f), b.dw);
                w.supAmmo0 = supAmmo0; w.supAmmo1 = supAmmo1; w.supShots = supShots; w.supDmg = supDmg; w.supSmoke = supSmoke; w.supPostBlk = supPostBlk; w.supPostSmoke = supPostSmoke;
                float flat = EvalSights(T, ref b, ref s, ref w, out float sightFlat, out float sightHp, out int extraDmg, out float takenMul);
                float u = EvalCore(T, ref b, ref s, ref w, nd, enemyAtk, eDef, ignoresGuard, pen, myHp, enemyHp, charge, enemyMaxHp, false, flat, sightFlat, sightHp, extraDmg, takenMul, out int gpw, out float unp);   // [F-tac]
                if (dbgBase >= 0 && me < Lanes) dbg[dbgBase + me] = (int)Interop.FloatAsInt(u);
                if (dup) continue;
                if (w.aCount > 0) anyA = true; if (unp > bestNp) bestNp = unp;   // [F-tac]
                if (u > bestU || (u == bestU && me < best)) { bestU = u; best = me; bestCode = code; bestGp = gpw; }   // [F-tac] bestGp
            }
            // ── ワープの中で最大 (同点は番号の小さい方) ──
            for (int off = Lanes / 2; off > 0; off >>= 1)
            {
                float ou = Warp.ShuffleXor(bestU, off);
                int oi = Warp.ShuffleXor(best, off), oc = Warp.ShuffleXor(bestCode, off);
                int og = Warp.ShuffleXor(bestGp, off); float on = Warp.ShuffleXor(bestNp, off); if (on > bestNp) bestNp = on;   // [F-tac]
                if (ou > bestU || (ou == bestU && oi < best)) { bestU = ou; best = oi; bestCode = oc; bestGp = og; }   // [F-tac] bestGp
            }
            s.tAnyA = WarpOr(anyA ? 1u : 0u) != 0 ? 1 : 0; s.tUnp = bestNp; s.tBestGp = bestGp;   // [F-tac] BestDeckUtilityOver の攻撃なしの枝・ChiselBreaksIntoHeavy (候補の輪の外)
            bestUOut = bestU;
            return best;
        }
    }
}
