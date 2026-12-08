// [rest-c] 装備中の賽のパッシブ (DiePassives・ADR-0015) と振り直しの残り (〈無力感〉〈重い賽〉の上乗せ・種火) の GPU 版。 帯の外の流れ (品の番号を持たない)。
// 行の対応 (ref_root_v2/Assets/Scripts):
//   6b 挿した目ごと = CombatSystem/DiePassives.cs:93-140 ApplyToTerminals (TerminalCards.cs:1179 の 6b・本体・BOT の見積もり・振り直しの値付けが同じ Resolve を通る)
//      錆釘・鈍色・逆目・秤 (出目 3 つ)・渡し守 (env.diceRerolled)・夜番 (env.enemyMaxDie)・兆し読み (env.heavyTurn)・残り火 (state.emberCarry / emberNext・TerminalCards.cs:247 の BeginTurn)
//   賭場 = CombatManager.Mechanics.cs:211 (費用 0)・:339-348 (HP を払う・HP 1 以下なら振れない)
//   目利き = Mechanics.cs:308・:328-331 (方策が 1 つ除いた添字を返したら残す)・AutoRunner.Combat.cs:2197 RerollPickForDie (いちばん大きい目を残す・同じなら前)
//   墓標 = Mechanics.cs:396-416 TryLastStandRevive (HP 0 → 1 で踏みとどまり最初の賽へ・Turn.cs:80 の 1 か所だけが届く)
//   時計 = CombatManager.Terminals.cs:88 (常設の〈時計〉)・TerminalCards.cs:1524 (escalationDelay)・Terminals.cs:253 (AddEscalationDelay)・AutoRunner.Terminals.cs:1292 AddClockDiePlug
//   繋ぎ = TerminalCards.cs:1776 KeepFromMarks (発動した手札の端子を 1 枚)・AutoRunner.Terminals.cs:1265 AddLinkDieKeep・TerminalCards.cs:1848 SplitHand (印の札を 1 枚ずつ残す)
//   連なり = TerminalCards.cs:999 (端子の流れの倍化・本体の道は AxRole.Doubler)
//   上乗せ = Mechanics.cs:209-216 RerollCostNow (TimedDebuffRule.RerollCost: 無料でなければ 個数 × 回目 + 上乗せ)
//   種火 = Mechanics.cs:224 FreeRerollsLeft (+ SparkRoleFreeLeft)・:245 NoteRerollPaid (使う順: 賽袋 → 〈特別・対〉ほか → 種火)・Terminals.cs:82 (山札の種火 = 1 ターン目の手札 +N)
// 戦闘の外だけの賽: 拾い物・古銭のゴールド (DiePassives.OnTurnEnd = GoldIncome)・呪物 (MaybeCurse / OnPassiveAcquired = 提示と最大 HP)。 古銭の〈癒し〉+1 は AxRole (R_HealBonus)。
using ILGPU;
using CombatSystem;

namespace GpuSim
{
    public partial struct St
    {
        public int dieK;                 // 今の賽の種類 (AxDie.K_*・墓標が砕けると 0) [persistent]
        public int eMaxDie;              // このターンの敵の出目の最大 (_enemyDiceNow・夜番の env.enemyMaxDie)
        public int sparkUsed;            // ctx.accumulatedValues[SparkRoleFreeUsedKey] (種火・役の無料の振り直しを使った回数) [persistent]
        public int linkKeep;             // 繋ぎの賽: 次のターンの手札に残す札 (局所の番号 + 1・0 = なし・keepNext)
        public int dieN, rrSurN, rrSparkN;   // [診断] 賽のパッシブが効いたターン・上乗せを払った振り直し・種火で無料にした振り直し (書き出し OutDie)
        public int rwOff, rwPct, rwN;        // 逆巻きの賽: Escalation.StageOffset [persistent]・このターンの最終与ダメ % (RewindFinalPctKey・毎ターン書き直す)・[診断] 段階を戻したターン
    }

    public static class AxDie
    {
        public const int K_None = 0, K_Rusty = 1, K_Dull = 2, K_Reverse = 3, K_Scale = 4, K_Ferry = 5, K_Night = 6, K_Heavy = 7, K_Ember = 8,
                         K_Gamble = 9, K_Appraiser = 10, K_Rewind = 11, K_Grave = 12, K_Clock = 13, K_Link = 14,
                         K_OldCoin = 15, K_Straight = 16, K_Scavenger = 17;
        /// <summary>品の表の区間 (T[T[TI.ItemBase] + TI.I_Die + …])。 D_Sur = 振り直しの上乗せ (〈無力感〉+〈重い賽〉)・D_Spark = 整備盤の無料振り直し・D_SparkDeck = 種火・山札の 1 ターン目の手札 +N・D_SparkSup* = 種火・援護・D_CardSup* = 挑戦カード〈補給線〉・D_GateBoon = 突き合わせの門の恩恵。</summary>
        public const int D_Kind = 0, D_Sur = 1, D_Spark = 2, D_SparkDeck = 3, D_RwPct = 4 /* 4: 段階 −1〜−4 の最終与ダメ % */,
                         D_SparkSupAmmo = 8, D_SparkSupFlat = 9, D_CardSupAmmo = 10, D_CardSupBlk = 11, D_GateBoon = 12, Size = 13;
        /// <summary>atkGrowth の表の段階の戻しの組の数 (0〜4・4 以上は全部の段階が 0 で同じ表)。 逆巻きの賽でない起動は 1 組。</summary>
        public const int RwGroups = 5;
        /// <summary>CurveMultiplier の段階 = clamp(EffectiveStage, 0, 4) (Escalation.cs:119・EffectiveStage = max(−4, StageOf − StageOffset))。</summary>
        public static int CurveStage(int stageOf, int off) { int st = stageOf - off; return st < 0 ? 0 : st > 4 ? 4 : st; }
        /// <summary>atkGrowth の表の組 (段階の戻し・4 で頭打ち)。</summary>
        public static int RwGroup(ref St s) => s.rwOff < 4 ? s.rwOff : 4;

        /// <summary>ApplyRewind (DiePassives.cs:198-215・Turn.cs:768 = 本体の Resolve の直後・ApplyTerminalOutcome の前): 攻撃に目を 3 つ以上挿したら段階を 1 つ戻す (−4 まで)・
        /// マイナスの段階ならこのターンの撃ごとの最終与ダメ % (Turn.cs:1005)。 escTurn = EscalationTurn (呼んだ時の遅れ)。</summary>
        public static void Rewind(ref St s, ArrayView<int> T, int attackDice)
        {
            if (s.dieK != K_Rewind) return;
            int et = s.turn - s.escDelay; if (et < 1) et = 1;
            int so = SimKernel.StageOf(ref s, et, T);
            int eff = so - s.rwOff; if (eff < -4) eff = -4;
            if (attackDice >= DiePassives.RewindNeed && eff > Escalation.MinStage) { s.rwOff++; s.rwN++; s.dieN++; eff = so - s.rwOff; if (eff < -4) eff = -4; }
            s.rwPct = eff < 0 ? I(T, D_RwPct + (-eff) - 1) : 0;
        }
        const int KA = (int)TerminalKind.Attack, KB = (int)TerminalKind.Block, KC = (int)TerminalKind.Charge;
        /// <summary>局所の番号 3 = TerminalCards.All[3] = 〈時計〉(AxTerm.BeginBattle の cardG0・AxDie.Tables が確かめる)。</summary>
        public const int ClockLocal = 3;

        static int I(ArrayView<int> T, int k) => T[T[TI.ItemBase] + TI.I_Die + k];

        /// <summary>戦闘の始め (SimKernel.Init の最後・BeginTerminalDeck の後): 賽の種類・時計の常設 (Terminals.cs:88・〈常設の作業台〉の後)・種火・山札 (Terminals.cs:82)。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            s.dieK = I(T, D_Kind);
            if (s.dieK == K_Clock) s.perm = AxTerm.PPush(s.perm, ClockLocal);
            s.ts.extraNext += I(T, D_SparkDeck);
        }

        /// <summary>TerminalBattleState.BeginTurn の残り火 (TerminalCards.cs:247)。 基本の道・端子の流れのどちらも DrawTerminalHand の頭。</summary>
        public static void BeginTurn(ref St s) { s.ts.emberC = s.ts.emberN; s.ts.emberN = 0; }

        /// <summary>基本の道の DrawTurn の多く引く枚数 (extraDrawNext・基本の道の書き手は種火・山札だけ)。 読んだら 0。</summary>
        public static int TakeExtra(ref St s) { int e = s.ts.extraNext; s.ts.extraNext = 0; return e; }

        // =====================================================================
        //  6b (DiePassives.ApplyToTerminals)。 純粋な式 (本体・BOT の両方・s に書かない)
        // =====================================================================
        static int Vi(int i, int a, int b, int c) => i == 0 ? a : i == 1 ? b : c;

        /// <summary>kN = 出目 N の挿し先の札の種類 (TerminalKind・−1 = 挿していない)。 vN = 端子に入る目 (〈号令の剣〉の +1 の後)。 atkDice = o.attackDice・carry = state.emberCarry。
        /// 戻り値の next = 残り火の state.emberNext (残り火でなければ 0)。</summary>
        public static void Pure6b(int kind, int nd, int v0, int v1, int v2, int k0, int k1, int k2, bool rerolled, int eMax, bool heavy, int atkDice, int carry,
                                  out int atk, out int blk, out int chg, out int sh, out int next)
        {
            atk = 0; blk = 0; chg = 0; sh = 0; next = 0;
            if (kind == K_Ember)
            {
                if (atkDice > 0) atk += carry;
                for (int i = 0; i < nd; i++) { int v = Vi(i, v0, v1, v2); if (Vi(i, k0, k1, k2) < 0) next += DiePassives.EmberMul * (v > 0 ? v : 0); }
                return;
            }
            for (int i = 0; i < nd; i++)
            {
                int k = Vi(i, k0, k1, k2);
                if (k < 0) continue;
                int v = Vi(i, v0, v1, v2), add = 0;
                if (kind == K_Rusty) { if (k == KA && v >= DiePassives.RustyNailMin) atk += 1; }
                else if (kind == K_Dull) { if (v % 2 == 0 && k == KB) blk += DiePassives.DullBonus; else if (v % 2 != 0 && k == KA) atk += DiePassives.DullBonus; }
                else if (kind == K_Reverse) { if (k == KA) { int r = (7 - v) / 2; atk += r > 0 ? r : 0; } }
                else if (kind == K_Scale) { if (nd == 3 && Between(v0, v1, v2, i)) add = DiePassives.ScaleBonus; }
                else if (kind == K_Ferry) { if (rerolled && k == KA) atk += DiePassives.FerryAttack; }
                else if (kind == K_Night) { if (k == KB && v > eMax) sh += v * DiePassives.NightWatchShieldPerPip; }
                else if (kind == K_Heavy) { if (heavy) add = v / 2; }
                if (add > 0) { if (k == KA) atk += add; else if (k == KB) blk += add; else if (k == KC) chg += add; }   // AddByKind (補助の端子には足さない)
            }
        }

        /// <summary>DiePassives.Between (出目 3 つの時だけ呼ぶ): 目 i がほかの 2 つの目の間 (両端を含まない)。</summary>
        static bool Between(int v0, int v1, int v2, int i)
        {
            int a = i == 0 ? v1 : v0, b = i == 2 ? v1 : v2, vi = Vi(i, v0, v1, v2);
            int lo = a < b ? a : b, hi = a < b ? b : a;
            return lo < vi && vi < hi;
        }

        /// <summary>6b の効く賽か (残り火・挿した目の賽)。</summary>
        public static bool Has6b(int kind) => kind >= K_Rusty && kind <= K_Ember;

        /// <summary>基本の道の本体 (SimKernel.Turn・5g の後・6d の前): 6b を解いて残り火を書く。 slN = 出目 N の挿し先 (場の添字・−1 = なし)・kinds = 場の種類 (4 bit ずつ)。</summary>
        public static void Body6b(ref St s, ArrayView<int> T, int nd, int d0, int d1, int d2, int sl0, int sl1, int sl2, uint kinds, int attackDice,
                                  out int atk, out int blk, out int chg, out int sh)
        {
            atk = 0; blk = 0; chg = 0; sh = 0;
            if (!Has6b(s.dieK)) return;
            int k0 = sl0 >= 0 ? (int)((kinds >> (4 * sl0)) & 15) : -1, k1 = nd > 1 && sl1 >= 0 ? (int)((kinds >> (4 * sl1)) & 15) : -1, k2 = nd > 2 && sl2 >= 0 ? (int)((kinds >> (4 * sl2)) & 15) : -1;
            Pure6b(s.dieK, nd, d0, d1, d2, k0, k1, k2, s.rrTurn > 0, s.eMaxDie, BossFx.IsHeavy(ref s, T, s.bEb, s.turn), attackDice, s.ts.emberC, out atk, out blk, out chg, out sh, out int next);
            if (s.dieK == K_Ember) { s.ts.emberC = 0; s.ts.emberN = next; }
            if (atk != 0 || blk != 0 || chg != 0 || sh != 0 || next != 0) s.dieN++;   // 残り火は捨てた目を持ち越したターンも数える
        }

        /// <summary>端子の流れの Resolve の 6b (AxTerm.Resolve・本体と BOT の写しの両方・s に書かない・st は呼び手の写し)。 結果は o へ・o.dieHit = 何か足した。</summary>
        public static void Term6b(ArrayView<int> T, ref St s, ref TS st, Pk board, int nd, int v0, int v1, int v2, ref TO o, ref TEnv env)
        {
            int kind = s.dieK;
            if (!Has6b(kind)) return;
            int sl0 = AxTerm.SD(ref o, 0), sl1 = nd > 1 ? AxTerm.SD(ref o, 1) : -1, sl2 = nd > 2 ? AxTerm.SD(ref o, 2) : -1;
            int k0 = sl0 >= 0 ? AxTerm.CFL(T, ref s, AxTerm.PG(board, sl0), AxTerm.CF_Kind) : -1;
            int k1 = sl1 >= 0 ? AxTerm.CFL(T, ref s, AxTerm.PG(board, sl1), AxTerm.CF_Kind) : -1;
            int k2 = sl2 >= 0 ? AxTerm.CFL(T, ref s, AxTerm.PG(board, sl2), AxTerm.CF_Kind) : -1;
            Pure6b(kind, nd, v0, v1, v2, k0, k1, k2, s.rrTurn > 0, s.eMaxDie, env.heavy != 0, o.attackDice, st.emberC, out int atk, out int blk, out int chg, out int sh, out int next);
            if (kind == K_Ember) { st.emberC = 0; st.emberN = next; }
            o.attackAdd += atk; o.blockAdd += blk; o.chargeAdd += chg; o.shield += sh;
            if (atk != 0 || blk != 0 || chg != 0 || sh != 0 || next != 0) o.dieHit = 1;
        }

        // =====================================================================
        //  振り直し (AxReroll から呼ぶ)
        // =====================================================================
        /// <summary>整備盤の無料の振り直しのこの戦闘の残り (SparkRoleFreeLeft)。</summary>
        public static int SparkLeft(ref St s, ArrayView<int> T) { int l = I(T, D_Spark) - s.sparkUsed; return l > 0 ? l : 0; }
        public static int SparkSupAmmo(ArrayView<int> T) => I(T, D_SparkSupAmmo);
        public static int SparkSupFlat(ArrayView<int> T) => I(T, D_SparkSupFlat);
        public static int CardSupAmmo(ArrayView<int> T) => I(T, D_CardSupAmmo);
        public static int CardSupBlk(ArrayView<int> T) => I(T, D_CardSupBlk);
        public static int GateBoon(ArrayView<int> T) => I(T, D_GateBoon);
        /// <summary>振り直しの上乗せ (〈無力感〉+〈重い賽〉・無料の振り直しには足さない)。</summary>
        public static int Surcharge(ref St s, ArrayView<int> T) => I(T, D_Sur) + (Chal.Active(ref s.chal) ? Chal.HeavyDiceSurcharge(s.chal.debT) : 0);
        public static bool Gamble(ref St s) => s.dieK == K_Gamble;
        /// <summary>目利きの賽の残す目 (RerollPickForDie: いちばん大きい目・同じなら前・出目 2 つ以上)。 −1 = 全部振る。</summary>
        public static int AppraiserKeep(ref St s, int nd)
        {
            if (s.dieK != K_Appraiser || nd < 2) return -1;
            int best = 0, bv = s.rd0;
            if (s.rd1 > bv) { best = 1; bv = s.rd1; }
            if (nd > 2 && s.rd2 > bv) best = 2;
            return best;
        }

        // =====================================================================
        //  墓標 (TryLastStandRevive・Turn.cs:80 の FinishTurnCommon・〈死の宣告〉の 999 の後・致死の確定の前)
        // =====================================================================
        public static void LastStand(ref St s)
        {
            if (s.php > 0 || s.dieK != K_Grave) return;
            s.dieK = K_None;   // 最初の賽へ (面は同じ 2,3,4,5 = AxDie.Tables の見張り)
            s.php = 1; if (s.ctxHpOn != 0) s.ctxHp = 1;
            s.dieN++;
        }

        /// <summary>DiePassives.OnTurnEnd (CombatManager.Turn.cs:219): 拾い物の賽 (①があれば +2G)・古銭の賽 (⑧の個数 × +2G)。</summary>
        public static void TurnEnd(ref St s)
        {
            if (s.dieK == K_Scavenger)
            {
                if (s.pd0 == 1 || (s.nd > 1 && s.pd1 == 1) || (s.nd > 2 && s.pd2 == 1))
                {
                    s.gCoins += DiePassives.ScavengerGold;
                    s.dieN++;
                }
            }
            else if (s.dieK == K_OldCoin)
            {
                int eights = (s.pd0 == DiePassives.OldCoinFace ? 1 : 0)
                           + (s.nd > 1 && s.pd1 == DiePassives.OldCoinFace ? 1 : 0)
                           + (s.nd > 2 && s.pd2 == DiePassives.OldCoinFace ? 1 : 0);
                if (eights > 0)
                {
                    s.gCoins += DiePassives.OldCoinGold * eights;
                    s.dieN++;
                }
            }
        }

        // =====================================================================
        //  時計・繋ぎ (端子の流れ: AxTerm.Wire / Draw・繋ぎは基本の道も)
        // =====================================================================
        /// <summary>AddClockDiePlug (AutoRunner.Terminals.cs:1292): 〈時計〉が場にあり止まっておらず、 まだ挿していなければ、 挿さなかった目のうち一番小さい目 (同じなら前) を〈時計〉へ。</summary>
        public static void ClockPlug(ref St s, Pk board, int m, int nd, int d0, int d1, int d2, ref int w0, ref int w1, ref int w2)
        {
            if (s.dieK != K_Clock) return;
            int clock = -1;
            for (int sl = m - 1; sl >= 0; sl--) if (AxTerm.PG(board, sl) == ClockLocal) clock = sl;   // deck.board.IndexOf(時計) = 最初の 1 枚
            if (clock < 0 || ((s.vStop >> clock) & 1) != 0) return;
            if (w0 == clock || (nd > 1 && w1 == clock) || (nd > 2 && w2 == clock)) return;
            int pick = -1, pv = 0;
            for (int i = 0; i < nd; i++)
            {
                int w = i == 0 ? w0 : i == 1 ? w1 : w2, v = Vi(i, d0, d1, d2);
                if (w < 0 && (pick < 0 || v < pv)) { pick = i; pv = v; }
            }
            if (pick == 0) w0 = clock; else if (pick == 1) w1 = clock; else if (pick == 2) w2 = clock;
            if (pick >= 0) s.dieN++;
        }

        /// <summary>AddLinkDieKeep + KeepFromMarks (本体の解決の後): 発動した手札の端子 (常設でない) のうち TargetWorth + (基本でなければ 1000) が一番大きい 1 枚 (同じなら前)。
        /// 使い捨てなら残さない (KeepFromMarks は印を数えない)。 fired = 発動した場の添字のビット・perm = 常設の枚数。</summary>
        public static void LinkMark(ref St s, ArrayView<int> T, Pk board, int m, int perm, uint fired, bool term)
        {
            s.linkKeep = 0;
            if (s.dieK != K_Link) return;
            int best = -1; float bw = float.NegativeInfinity;
            for (int sl = perm; sl < m; sl++)
            {
                if (((fired >> sl) & 1) == 0) continue;
                float w;
                if (term)
                {
                    int g = AxTerm.Glob(ref s, AxTerm.PG(board, sl)), fl = AxTerm.CF(T, g, AxTerm.CF_Flags);
                    if ((fl & AxTerm.FL_Perm) != 0) continue;
                    w = (fl & AxTerm.FL_Basic) != 0 ? 1f : FX.Add(AxTerm.Worth(T, ref s, g), 1000f);
                }
                else w = 1f;   // 基本の札だけの場 (TargetWorth = 1)
                if (w > bw) { bw = w; best = sl; }
            }
            if (best < 0) return;
            int c = AxTerm.PG(board, best);
            if (term && (AxTerm.CFL(T, ref s, c, AxTerm.CF_Flags) & AxTerm.FL_Disp) != 0) return;   // 使い捨ては残せない (印を数えず繋ぎの 1 枚も使わない)
            s.linkKeep = c + 1;
            s.dieN++;
        }

        /// <summary>SplitHand の印 (止まっていた札の後・手札の順で最初の 1 枚)。 keep に足して rest から抜く。</summary>
        public static void LinkTake(ref St s, ref Pk rest, ref Pk keep)
        {
            s.ts.keptC = 0;   // state.kept (DrawTurn のたびに作り直す)
            if (s.linkKeep == 0) return;
            int c = s.linkKeep - 1; s.linkKeep = 0;
            int at = AxTerm.PIndexOf(rest, c);
            if (at >= 0) { rest = AxTerm.PRemoveAt(rest, at); keep = AxTerm.PPush(keep, c); }
            if (AxTerm.PIndexOf(keep, c) >= 0) s.ts.keptC = c + 1;   // LastKept: 印の札が残した手札にある (止まった同じ名前の札でも)
        }

        // =====================================================================
        //  記録 (Snap 138〜・書き出し OutDie)
        // =====================================================================
        public const int SnapCount = 6;
        public static int SnapField(ref St s, int f) => f == 0 ? s.dieK : f == 1 ? s.ts.emberC : f == 2 ? s.ts.emberN : f == 3 ? s.sparkUsed : f == 4 ? s.rwOff : s.rwPct;
        public const int OutWords = 4;
        public static void Write(ref St s, ArrayView<int> outp, long o) { outp[o] = s.dieN; outp[o + 1] = s.rrSurN; outp[o + 2] = s.rrSparkN; outp[o + 3] = s.rwN; }
    }
}
