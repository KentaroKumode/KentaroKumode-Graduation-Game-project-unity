// [F-tac] 戦術の消耗品 (items.json の consFamily = tactic) と、 戦闘で使わない消耗品 (古い手紙・囮罠) を 1 戦闘のカーネルへ。 CPU の側は TacTables.cs。
// 行の対応 (ref_root_v2/Assets/Scripts):
//   効果 = GameLoop/Consumables.cs:329-393 (TacticBlockReason・ApplyTactic)・CombatSystem/CombatManager.Tactics.cs (瞬光ランタン・針・酸瓶の入れ直し)・
//          TerminalCards.cs:1957-2011 (SwapHand・AddToHand・DrawInto・RebuildBoard)・Turn.cs:1012-1026 (針の撃)・CombatManager.cs:906 (ヴェスカの段の入れ替えの酸瓶)
//   BOT = AutoTest/AutoRunner.Tactics.cs:75-203 (UseTacticsThisTurn・SwapExpectedUtility・ChiselBreaksIntoHeavy)・Terminals.cs:1627-1669 (BestDeckUtilityOver)・
//          Terminals.cs:1322 (呼ぶ所 = PrepareSuperTurn の後・ChooseDeckWiring の前)
// 種類 (St.tcn の 4 bit の数 × 10): 0 風替わりの羽根・1 無銘の潤滑油・2 鎧割りの酸瓶・3 急所突きの針・4 瞬光ランタン・5 反転の砂・6 倍化の共鳴玉・7 複製の水銀・8 古い手紙・9 囮罠。
//   〈二度点きの燐寸〉の残した品の番号 (St.vialKept) は RestB の 16 種の後ろ (16 + 種類)。
// 書き方 (PORTING §8-1): 候補の輪の中から s に書かない。 ここは候補の輪の外 (ワープの 32 本が同じ値で通る)。 見積もりのための一時の書き換えは呼んだ後に戻す。
using ILGPU;


namespace GpuSim
{
    public partial struct St
    {
        public ulong tcn, tUse, tHeld0;   // 持っている数 (4 bit × 10) / [診断] 使った数 / [診断] 戦闘の頭に持っていた数 (〈行商人の見本箱〉で借りた分を含む)
        public int tNeedle, tAcid;        // tactic.needle (1 = 次の攻撃の撃・persistent) / tactic.acid (この戦闘で使った数・persistent)
        public int tKeep, tElite, tShop, tSeed;  // ランの入力: 取っておく値 (TacticKeepValue(false)・HP 相当の整数) / 今の点が精鋭 / 店が見えているか / 先読みの種のもと (_deckLaRunSeed = ラン番号)
        public int tLent;                 // 〈行商人の見本箱〉で借りた種類 + 1 (0 = 借りていない)
        public ulong tKShuf;              // "terminal.shuffle" の鍵 (K を持たない口 = 〈帯革の薬嚢〉の切り直しが読む)
        public int tGB, tGBM, tGT, tBZ; public float tVD;   // + 〈烈炎〉の数・ヴェスカの回避率 (割った瞬間の Hooks が 0 にする・BOT は予告の値)
        public int tGTpad;        // 予告の時の混乱ゲージ・満タン・そのターン (瞬光ランタンで満ちた後も BOT は予告の値を読む = tele.downGauge)
        public int tNdlCmp, tAnyA, tBestGp; public float tUnp;   // BOT の見積もりの一時の欄 (Choose の候補の輪の外で書く): 針の見込み / 攻撃する候補があった / 選んだ候補の混乱 / 攻撃 0 本の抑止を外した最良
    }

    public static class Tac
    {
        public const int KSwap = 0, KOil = 1, KAcid = 2, KNeedle = 3, KChisel = 4, KSand = 5, KOrb = 6, KMerc = 7, KLetter = 8, KLure = 9, NK = 10, NTactic = 8;
        /// <summary>品の表の区間 (TI.I_Tac): 持たせ方・取っておく値・種・〈行商人の見本箱〉の候補の種類 (8)・RunSt の消耗品の番号 → St の種類 (32)・BOT の私的な定数。</summary>
        public const int T_Mode = 0, T_Keep = 1, T_Seed = 2, T_Silver = 3, T_RunMap = 11, T_AcidMin = 43, T_SandMin = 44, T_Samples = 45,
            T_KeepPerFight = 46, T_KeepBoss = 47, T_FightsNoShop = 48, T_SwapLive = 49, Size = 50;   // T_SwapLive = 本物の SwapHand が呼ばれる (下の注)
        static int R(ArrayView<int> T, int i) => T[T[TI.ItemBase] + TI.I_Tac + i];
        public static int Cnt(ref St s, int j) => (int)((s.tcn >> (4 * j)) & 15);
        static int CntOf(ulong v, int nk) { int n = 0; for (int k = 0; k < nk; k++) n += (int)((v >> (4 * k)) & 15); return n; }

        /// <summary>戦闘 c の戦術の消耗品 (CPU と GPU で同じ式)。 mode 5 (--cons tac) = 0〜3 個・6 (tac+) = 1〜4 個。 種類は 10 種から偏りなく (古い手紙・囮罠も = 持つだけ)。</summary>
        public static ulong TacOf(int c, int mode)
        {
            if (mode < 5) return 0;
            ulong h = SimKernel.Mix(0x5441435449435331UL, (ulong)(long)c), r = 0;
            int n = mode == 5 ? (int)(h % 4UL) : 1 + (int)(h % 4UL);
            for (int j = 0; j < n; j++) { int k = (int)(SimKernel.Mix(h, (ulong)(j + 1)) % (ulong)NK); r += 1UL << (4 * k); }
            return r;
        }

        /// <summary>戦闘の頭 (秘宝の OnBattleStart の前・RefSetCons と同じ所)。 突き合わせ (--cons tac) は TacOf で持たせる。 〈行商人の見本箱〉が読む持っている数 (gConsCnt) もここ。</summary>
        public static void BattleStart(ref St s, int c, ArrayView<int> T, ArrayView<ulong> K)
        {
            s.tKShuf = K[TI.K_Shuffle]; s.tGT = 0;
            s.tNeedle = 0; s.tAcid = 0; s.tUse = 0; s.tLent = 0; s.tNdlCmp = 0; s.tShop = 0;
            int mode = R(T, T_Mode);
            if (mode != 0)
            {
                s.tKeep = R(T, T_Keep); s.tElite = 0; s.tSeed = R(T, T_Seed);
                s.tcn = TacOf(c, mode);
                ulong rc = RestB.ConsOf(c, mode);
                if (s.termOn != 0 && Fx.Owns(ref s, AxGeneric.Pouch)) { rc = 0; s.tcn = 0; }   // RestB.BattleStart と同じ (端子の流れの〈帯革の薬嚢〉は移していない)
                s.gConsCnt = CntOf(rc, RestB.NK) + CntOf(s.tcn, NK);
            }
            s.tHeld0 = s.tcn;
        }

        /// <summary>秘宝の OnBattleStart の後: 〈行商人の見本箱〉が貸した消耗品を持たせる (GoldEffects.cs:128-133)。</summary>
        public static void AfterBattleStart(ref St s, ArrayView<int> T)
        {
            if (s.gSampleId <= 0) return;
            int k = R(T, T_Silver + s.gSampleId - 1);
            if (k < 0) { s.fxOver = 6; return; }
            if (k < RestB.NK)
            {
                if (RestB.Count(ref s, k) >= 15) { s.fxOver = 6; return; }
                s.cons += 1UL << (4 * k);
            }
            else
            {
                int j = k - RestB.NK;
                if (Cnt(ref s, j) >= 15) { s.fxOver = 6; return; }
                s.tcn += 1UL << (4 * j); s.tHeld0 = s.tcn;
            }
            s.tLent = k + 1;
        }

        /// <summary>戦闘の終わり: 〈行商人の見本箱〉の使わなかった品を返す (OnBattleEnd)・〈二度点きの燐寸〉が残した戦術の消耗品を消す (RestB.BattleEnd の戦術の分)。</summary>
        public static void BattleEnd(ref St s)
        {
            if (s.tLent > 0)
            {
                int k = s.tLent - 1;
                if (k < RestB.NK) { if (RestB.Count(ref s, k) > 0) s.cons -= 1UL << (4 * k); }
                else { int j = k - RestB.NK; if (Cnt(ref s, j) > 0) s.tcn -= 1UL << (4 * j); }
            }
            s.tLent = 0;
            if (s.vialSt == 1 && s.vialKept >= RestB.NK && Fx.Owns(ref s, AxGeneric.Vial) && Cnt(ref s, s.vialKept - RestB.NK) > 0) s.tcn -= 1UL << (4 * (s.vialKept - RestB.NK));
        }

        /// <summary>RunSt の消耗品の番号 → St の欄 (1 か所)。 run の 8 bit × 32 の数を、 RestB の 16 種 (St.cons) と戦術ほか 10 種 (St.tcn) へ。 移していない番号を持っていたら止める。
        /// 取っておく値の入力 (店が見えているか・層のボス・精鋭・ラン番号) は SetRunInputs。</summary>
        public static void FromRun(ref St s, ref RunSt r, ArrayView<int> T)
        {
            ulong cons = 0, tcn = 0; int all = 0;
            for (int cid = 0; cid < RunStOps.MaxCons; cid++)
            {
                int n = RunStOps.GetCons(ref r, cid);
                if (n == 0) continue;
                all += n;
                int k = R(T, T_RunMap + cid);
                if (k < 0 || n > 15) { s.fxOver = 6; continue; }
                if (k < RestB.NK) cons += (ulong)n << (4 * k); else tcn += (ulong)n << (4 * (k - RestB.NK));
            }
            s.cons = cons; s.tcn = tcn; s.gConsCnt = all; s.tHeld0 = tcn;
        }

        /// <summary>TacticKeepValue (AutoRunner.Tactics.cs:60-72) の入力。 ボス戦の中は 0 (Turn が読む時に見る)。</summary>
        public static void SetRunInputs(ref St s, ArrayView<int> T, bool shopAhead, bool layerHasBoss, bool elite, int runIndex)
        {
            float v = FX.Mul((float)(shopAhead ? 1 : R(T, T_FightsNoShop)), Interop.IntAsFloat((uint)R(T, T_KeepPerFight)));
            if (layerHasBoss) v = FX.Add(v, Interop.IntAsFloat((uint)R(T, T_KeepBoss)));
            s.tKeep = (int)v; s.tElite = elite ? 1 : 0; s.tShop = shopAhead ? 1 : 0; s.tSeed = runIndex;
        }

        // ── 効果 ──

        /// <summary>Consumables.Use (TacticBlockReason → ApplyTactic → 〈二度点きの燐寸〉→ 所持から 1 つ → OnConsumableUse 量 1)。 target = 〈複製の水銀〉の場の添字。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool Use(ref St s, int j, int target, bool term, ArrayView<int> T, ArrayView<ulong> K)
        {
            if (Cnt(ref s, j) == 0) return false;
            int bcap = Chal.Active(ref s.chal) ? Chal.BagBattleCap(s.chal.debT) : 0;
            if (bcap > 0 && Chal.ConsUsed(ref s.chal) >= bcap) return false;
            switch (j)
            {
                case KSwap:   // 本物の ApplyTactic は SwapHand を Debug.Log の文字列の中で呼ぶ (Consumables.cs:353・logEnabled の時だけ) = ログを切ったヘッドレス (BOT) では手札は変わらず品だけ減る
                    if (AxTerm.PN(s.hand) == 0) return false;
                    if (R(T, T_SwapLive) != 0) Swap(ref s, T, K, term);
                    break;
                case KOil: if (s.ts.ign != 0) return false; s.ts.ign = 1; break;
                case KOrb: if (s.ts.dbl != 0) return false; s.ts.dbl = 1; break;
                case KAcid:
                    s.enemyDef = s.enemyDef - GameLoop.Consumables.AcidDefenseCut > 0 ? s.enemyDef - GameLoop.Consumables.AcidDefenseCut : 0;
                    s.tAcid++; break;
                case KNeedle: if (s.tNeedle != 0) return false; s.tNeedle = 1; break;
                case KChisel:
                {
                    if (s.ehp <= 0) return false;
                    int d = Fx.Final(ref s, GameLoop.Consumables.ChiselDamage, T);   // HpLossDiag.Lose: 最終与ダメージ倍率 → (徒労 0) → ダウンの ×倍率
                    int befT = s.ehp;
                    s.ehp = s.ehp - d > 0 ? s.ehp - d : 0; s.ehpCtx = s.ehp;
                    if (DiagGpu.Lane0(ref s)) s.dgOther += befT - s.ehp;
                    if (s.ehp > 0) BossFx.AddGauge(ref s, T, s.bEb, CombatSystem.CombatManager.ChiselGauge, false);
                    break;
                }
                case KSand: { int t = AxTerm.RetreatOneStage(ref s, T); s.escDelay += t > 0 ? t : 1; break; }
                case KMerc:
                {
                    int p = AxTerm.PN(s.perm), m = p + AxTerm.PN(s.hand);
                    if (AxTerm.PN(s.hand) == 0) return false;
                    int sl = target >= p && target < m ? target : p;
                    int c = AxTerm.PG(s.hand, sl - p);
                    for (int q = 0; q < GameLoop.Consumables.MercuryCopies; q++) s.hand = AxTerm.PPush(s.hand, c);   // 止まった印は前からの札の分だけ (新しい写しは止まらない)
                    if (AxTerm.PN(s.hand) > Pk.Cap) s.fxOver = 1;
                    break;
                }
                default: return false;   // 古い手紙・囮罠は BOT が戦闘で使わない
            }
            if (bcap > 0) Chal.IncConsUsed(ref s.chal);
            bool keep = false;
            int kk = RestB.NK + j;
            if (Fx.Owns(ref s, AxGeneric.Vial))
            {
                if (s.vialSt == 0) { s.vialSt = 1; s.vialKept = kk; keep = true; Fx.Mark(ref s, AxGeneric.Vial); }
                else if (s.vialSt == 1 && kk == s.vialKept) { s.vialSt = 2; Fx.Mark(ref s, AxGeneric.Vial); }
            }
            if (!keep) s.tcn -= 1UL << (4 * j);
            if (((s.tUse >> (4 * j)) & 15) < 15) s.tUse += 1UL << (4 * j);
            Fx.Fire(ref s, (int)ItemSystem.PassiveSkills.PassiveSkillTrigger.OnConsumableUse, 1, true, T);   // 量 = max(1, Tier) = 1 (戦術の消耗品は Tier 1・CPU で確かめた)
            return true;
        }

        /// <summary>SwapHand (TerminalCards.cs:1957): 手札を捨て札へ送り、 同じ枚数を引き直す (DrawInto = DrawOne・常設は場へ・切り直しは BeforeShuffle)。 止まった印は前からの常設の分だけ残る。</summary>
        static bool Swap(ref St s, ArrayView<int> T, ArrayView<ulong> K, bool term)
        {
            int n = AxTerm.PN(s.hand), perm0 = AxTerm.PN(s.perm);
            if (n == 0) return false;
            for (int i = 0; i < n; i++) s.discard = AxTerm.PPush(s.discard, AxTerm.PG(s.hand, i));
            s.hand = default;
            int want = n;
            for (int g = 0; g < 64 && AxTerm.PN(s.hand) < want; g++)
            {
                if (AxTerm.PN(s.draw) == 0)
                {
                    if (AxTerm.PN(s.discard) == 0) break;
                    int more = term ? AxDeck.BeforeShuffle(T, ref s) : 0;   // 基本の道は山札の品を持たない (SimKernel.Turn の引く所と同じ)
                    s.draw = SimKernel.ShufflePile(s.discard, ref s, K); s.discard = default;
                    if (AxTerm.PN(s.draw) == 0) break;
                    want += more;
                }
                int dn = AxTerm.PN(s.draw), c = AxTerm.PG(s.draw, dn - 1);
                s.draw = AxTerm.PRemoveAt(s.draw, dn - 1);
                if (term && AxTerm.Perm(T, ref s, c)) { s.perm = AxTerm.PPush(s.perm, c); continue; }
                s.hand = AxTerm.PPush(s.hand, c);
            }
            s.vStop &= perm0 > 0 ? (1u << perm0) - 1u : 0u; s.vStopCodes = default;
            return true;
        }

        /// <summary>撃の輪の頭 (TakeTacticNeedle・Turn.cs:1012): 攻撃のある最初の撃なら印を消して true。</summary>
        public static bool TakeNeedle(ref St s, int h, bool attacks)
        {
            if (h != 0 || !attacks || s.tNeedle == 0) return false;
            s.tNeedle = 0;
            return true;
        }

        /// <summary>ReapplyTacticAcid (ヴェスカの段の入れ替えで防御を入れ直した後)。</summary>
        public static void ReapplyAcid(ref St s)
        {
            if (s.tAcid > 0) { int d = s.enemyDef - GameLoop.Consumables.AcidDefenseCut * s.tAcid; s.enemyDef = d > 0 ? d : 0; }
        }

        // ── BOT (UseTacticsThisTurn) ──

        /// <summary>配線の判断の頭 (PrepareSuperTurn の後・ChooseDeckWiring の前)。 戻り値 = 場 (手札) が変わった (呼び手が場を読み直す・〈帯革の薬嚢〉の OnConsumableUse で手札が増えた時は呼び手が枚数で見る)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool Turn(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int lane, ArrayView<int> dbg, bool term,
                                int nd, int d0, int d1, int d2, int atk, bool ignoresGuard, int atkPenalty, bool berserkMul)
        {
            if ((s.tcn & 0xFFFFFFFFUL) == 0) return false;   // HasTactic (種類 0〜7)
            int bcap = Chal.Active(ref s.chal) ? Chal.BagBattleCap(s.chal.debT) : 0;
            if (bcap > 0 && Chal.ConsUsed(ref s.chal) >= bcap) return false;
            bool boss = s.eBoss != 0, head = s.turn <= 1, changed = false;
            // ---- 規則 ----
            if (boss || s.tElite != 0)
            {
                for (int g = 0; g < 2 && Cnt(ref s, KAcid) > 0 && s.enemyDef >= R(T, T_AcidMin); g++)
                    if (!Use(ref s, KAcid, -1, term, T, K)) break;
            }
            if (boss && Cnt(ref s, KSand) > 0)
            {
                int t = s.turn - s.escDelay; if (t < 1) t = 1;
                int st = SimKernel.StageOf(ref s, t, T) - s.rwOff; if (st < CombatSystem.Escalation.MinStage) st = CombatSystem.Escalation.MinStage;   // EffectiveStage
                if (st >= R(T, T_SandMin)) Use(ref s, KSand, -1, term, T, K);
            }
            if (boss && head && Cnt(ref s, KMerc) > 0)
            {
                int p = AxTerm.PN(s.perm), m = p + AxTerm.PN(s.hand), best = -1; float bw = float.NegativeInfinity;
                for (int sl = p; sl < m; sl++)
                {
                    if (((s.vStop >> sl) & 1) != 0) continue;
                    float w = AxTerm.Worth(T, ref s, AxTerm.Glob(ref s, AxTerm.PG(s.hand, sl - p)));
                    if (w > bw) { bw = w; best = sl; }
                }
                if (best >= 0 && Use(ref s, KMerc, best, term, T, K)) changed = true;
            }
            if (bcap > 0 && Chal.ConsUsed(ref s.chal) >= bcap) return changed;
            if (boss && Cnt(ref s, KChisel) > 0 && s.ehp > 0 && Chisel(ref s, enemy, T, lane, dbg, term, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul))
            {
                int g0 = s.bGauge, gm0 = s.bGaugeMax, bz = s.bBlaze; float vd = s.vDodge;
                if (Use(ref s, KChisel, -1, term, T, K) && (s.ehp <= 0 || g0 + CombatSystem.CombatManager.ChiselGauge >= gm0))
                { s.tGB = g0; s.tGBM = gm0; s.tBZ = bz; s.tVD = vd; s.tGT = s.turn; }   // 満ちて入れ直した時だけ予告の値を保つ (未到達の加算は tele.downGauge も更新)
            }
            // ---- 比べて使う (1 ターン 1 つ) ----
            if (bcap > 0 && Chal.ConsUsed(ref s.chal) >= bcap) return changed;
            bool oil = Cnt(ref s, KOil) > 0 && s.ts.ign == 0, orb = Cnt(ref s, KOrb) > 0 && s.ts.dbl == 0;
            bool needle = Cnt(ref s, KNeedle) > 0 && s.tNeedle == 0, swap = Cnt(ref s, KSwap) > 0 && AxTerm.PN(s.hand) > 0;
            if (!oil && !orb && !needle && !swap) return changed;
            int e0 = d0, e1 = nd > 1 ? d1 : 0, e2 = nd > 2 ? d2 : 0;   // BestDeckUtilityOver は昇順の出目
            if (nd > 1 && e0 > e1) { int x = e0; e0 = e1; e1 = x; }
            if (nd > 2) { if (e1 > e2) { int x = e1; e1 = e2; e2 = x; } if (e0 > e1) { int x = e0; e0 = e1; e1 = x; } }
            bool reorder = e0 != d0 || (nd > 1 && e1 != d1) || (nd > 2 && e2 != d2);   // NativeDice: 出目が今の出目と違えば、 その目をそのまま (止まった面を読まない)
            int w0 = s.wN0, w1 = s.wN1, w2 = s.wN2;
            if (reorder) { s.wN0 = e0; s.wN1 = e1; s.wN2 = e2; }
            Pk board = AxTerm.Board(ref s);
            float baseU = Best(ref s, enemy, T, lane, dbg, term, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul);
            bool urgent = boss || (s.epDisabled <= 0 && s.decreeArmed != 0) || s.php * 2 <= s.pmax || (atk + s.sAtk) >= s.php;
            float keep = urgent ? 0f : (float)s.tKeep;   // × (ledger ? 1 : wDef) = × 1 (Super は hpLedger・CPU で確かめた)
            int pick = -1; float bestGain = keep;
            if (oil) { s.ts.ign = 1; float u = Best(ref s, enemy, T, lane, dbg, term, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); s.ts.ign = 0; if (FX.Sub(u, baseU) > bestGain) { bestGain = FX.Sub(u, baseU); pick = KOil; } }
            if (orb) { s.ts.dbl = 1; float u = Best(ref s, enemy, T, lane, dbg, term, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); s.ts.dbl = 0; if (FX.Sub(u, baseU) > bestGain) { bestGain = FX.Sub(u, baseU); pick = KOrb; } }
            if (needle) { s.tNdlCmp = 1; float u = Best(ref s, enemy, T, lane, dbg, term, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); s.tNdlCmp = 0; if (FX.Sub(u, baseU) > bestGain) { bestGain = FX.Sub(u, baseU); pick = KNeedle; } }
            if (swap) { float u = SwapExpected(ref s, enemy, T, lane, dbg, term, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); if (FX.Sub(u, baseU) > bestGain) { bestGain = FX.Sub(u, baseU); pick = KSwap; } }
            s.wN0 = w0; s.wN1 = w1; s.wN2 = w2;
            if (pick >= 0 && Use(ref s, pick, -1, term, T, K) && pick == KSwap && R(T, T_SwapLive) != 0) changed = true;
            return changed;
        }

        static int ConsTokOf(ArrayView<int> T, ArrayView<int> UT, int j)
        {
            int wantSt = RestB.NK + j;
            int oConsTok = UT[UTI.O_ConsTokIdx];
            for (int cid = 0; cid < 32; cid++)
                if (R(T, T_RunMap + cid) == wantSt) return UT[oConsTok + cid];
            return 0;
        }

        static float TacGainAt(int j, float g1, float g2, float g3, float g4, float g5, float g6, float g7)
            => j == 1 ? g1 : j == 2 ? g2 : j == 3 ? g3 : j == 4 ? g4 : j == 5 ? g5 : j == 6 ? g6 : g7;

        /// <summary>UWIR ((scope &amp; 8) != 0) による戦術消耗品の再順位付け (1 ターン最大 4 回)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool TurnW(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int lane, ArrayView<int> dbg,
                                 int nd, int d0, int d1, int d2, int atk, bool ignoresGuard, int atkPenalty, bool berserkMul,
                                 int runSlot, WireCtx wc)
        {
            if ((s.tcn & 0xFFFFFFF0UL) == 0) return false;
            bool boss = s.eBoss != 0, head = s.turn <= 1, isElite = s.tElite != 0, shopAhead = s.tShop != 0, changed = false;
            float keepVal = boss ? 0f : (float)s.tKeep;
            int acidUsed = 0;
            bool sandUsed = false, mercUsed = false, chiselUsed = false, compUsed = false;

            for (int tacIter = 0; tacIter < 4; tacIter++)
            {
                if (s.ehp <= 0) break;
                int cnt1 = Cnt(ref s, KOil), cnt2 = Cnt(ref s, KAcid), cnt3 = Cnt(ref s, KNeedle),
                    cnt4 = Cnt(ref s, KChisel), cnt5 = Cnt(ref s, KSand), cnt6 = Cnt(ref s, KOrb), cnt7 = Cnt(ref s, KMerc);
                bool u1 = cnt1 > 0 && s.ts.ign == 0;
                bool u2 = cnt2 > 0;
                bool u3 = cnt3 > 0 && s.tNeedle == 0;
                bool u4 = cnt4 > 0 && s.ehp > 0;
                bool u5 = cnt5 > 0;
                bool u6 = cnt6 > 0 && s.ts.dbl == 0;
                bool u7 = cnt7 > 0 && AxTerm.PN(s.hand) > 0;
                if (!u1 && !u2 && !u3 && !u4 && !u5 && !u6 && !u7) break;

                Pk board = AxTerm.Board(ref s);
                int m = AxTerm.PN(board);
                var env = AxTerm.Env(ref s, T, atk);
                var bSt = SuperWire.Prep(T, enemy, s.turn, nd, d0, d1, d2, atk, s.enemyDef, atkPenalty, berserkMul, ref s, true);
                if (lane == 0) UltraWireGpu.FillState(wc, enemy, s.turn, bSt.cb.p, bSt.dFull, m, nd, d0, d1, d2, s.enemyDef, ref env, ref s);

                int pPerm = AxTerm.PN(s.perm), bestMercSlot = -1;
                float bestMercWorth = float.NegativeInfinity;
                if (u7)
                {
                    for (int sl = pPerm; sl < m; sl++)
                    {
                        if (((s.vStop >> sl) & 1) != 0) continue;
                        float w = AxTerm.Worth(T, ref s, AxTerm.Glob(ref s, AxTerm.PG(s.hand, sl - pPerm)));
                        if (w > bestMercWorth) { bestMercWorth = w; bestMercSlot = sl; }
                    }
                }

                float g1 = 0f, g2 = 0f, g3 = 0f, g4 = 0f, g5 = 0f, g6 = 0f, g7 = 0f;
                if (u1 || u3 || u6)
                {
                    int e0 = d0, e1 = nd > 1 ? d1 : 0, e2 = nd > 2 ? d2 : 0;
                    if (nd > 1 && e0 > e1) { int x = e0; e0 = e1; e1 = x; }
                    if (nd > 2) { if (e1 > e2) { int x = e1; e1 = e2; e2 = x; } if (e0 > e1) { int x = e0; e0 = e1; e1 = x; } }
                    bool reorder = e0 != d0 || (nd > 1 && e1 != d1) || (nd > 2 && e2 != d2);
                    int w0 = s.wN0, w1 = s.wN1, w2 = s.wN2;
                    if (reorder) { s.wN0 = e0; s.wN1 = e1; s.wN2 = e2; }
                    float baseU = Best(ref s, enemy, T, lane, dbg, true, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul);
                    if (u1) { s.ts.ign = 1; float u = Best(ref s, enemy, T, lane, dbg, true, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); s.ts.ign = 0; g1 = FX.Sub(u, baseU); }
                    if (u6) { s.ts.dbl = 1; float u = Best(ref s, enemy, T, lane, dbg, true, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); s.ts.dbl = 0; g6 = FX.Sub(u, baseU); }
                    if (u3) { s.tNdlCmp = 1; float u = Best(ref s, enemy, T, lane, dbg, true, board, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul); s.tNdlCmp = 0; g3 = FX.Sub(u, baseU); }
                    s.wN0 = w0; s.wN1 = w1; s.wN2 = w2;
                }

                bool acidRule = false, sandRule = false, mercRule = false, chiselBrk = false;
                if (u2)
                {
                    int eDef = s.enemyDef;
                    int defCut = eDef > GameLoop.Consumables.AcidDefenseCut ? GameLoop.Consumables.AcidDefenseCut : (eDef > 0 ? eDef : 0);
                    acidRule = (boss || isElite) && eDef >= R(T, T_AcidMin);
                    g2 = defCut <= 0 ? 0f : (float)(defCut + (acidRule ? 6 : 0));
                }
                if (u5)
                {
                    int escT = s.turn - s.escDelay; if (escT < 1) escT = 1;
                    int effSt = SimKernel.StageOf(ref s, escT, T) - s.rwOff; if (effSt < CombatSystem.Escalation.MinStage) effSt = CombatSystem.Escalation.MinStage;
                    sandRule = boss && effSt >= R(T, T_SandMin);
                    g5 = (float)((effSt > 0 ? effSt : 0) * 3 + 2 + (sandRule ? 6 : 0));
                }
                if (u7)
                {
                    mercRule = boss && head && bestMercSlot >= 0;
                    float mw = bestMercSlot >= 0 && bestMercWorth > 0f ? bestMercWorth : 0f;
                    g7 = FX.Add(FX.Mul(2f, mw), mercRule ? 8f : 0f);
                }
                if (u4)
                {
                    chiselBrk = boss && Chisel(ref s, enemy, T, lane, dbg, true, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul);
                    g4 = chiselBrk ? 16f : (s.ehp <= GameLoop.Consumables.ChiselDamage ? 12f : 4f);
                }

                bool urgent = boss || (s.epDisabled <= 0 && s.decreeArmed != 0) || s.php * 2 <= s.pmax || (atk + s.sAtk) >= s.php;
                float effKeep = urgent ? 0f : keepVal;

                int supAct = -1;
                if (u2 && acidUsed < 2 && acidRule) supAct = KAcid;
                else if (u5 && !sandUsed && sandRule) supAct = KSand;
                else if (u7 && !mercUsed && mercRule) supAct = KMerc;
                else if (u4 && !chiselUsed && chiselBrk) supAct = KChisel;
                else if (!compUsed)
                {
                    float bestG = effKeep; int cp = -1;
                    if (u1 && g1 > bestG) { bestG = g1; cp = KOil; }
                    if (u6 && g6 > bestG) { bestG = g6; cp = KOrb; }
                    if (u3 && g3 > bestG) { bestG = g3; cp = KNeedle; }
                    supAct = cp;
                }

                float supAdv = supAct < 0 ? 0f : FX.Sub(TacGainAt(supAct, g1, g2, g3, g4, g5, g6, g7), effKeep);
                if (lane == 0)
                {
                    int nc = 0;
                    if (supAct < 0)
                    {
                        wc.SI[UltraWireGpu.WI_TopM + nc] = -1;
                        UltraWireGpu.FillTacticCand(wc, s.pmax, nc, UltraWireGpu.TokHoldTactic, true, keepVal, 0f, 0f, supAdv, 0, boss, isElite, shopAhead);
                        nc++;
                    }
                    else
                    {
                        float sg = TacGainAt(supAct, g1, g2, g3, g4, g5, g6, g7);
                        wc.SI[UltraWireGpu.WI_TopM + nc] = supAct;
                        UltraWireGpu.FillTacticCand(wc, s.pmax, nc, ConsTokOf(T, wc.UT, supAct), false, keepVal, sg, supAdv, supAdv, Cnt(ref s, supAct), boss, isElite, shopAhead);
                        nc++;

                        wc.SI[UltraWireGpu.WI_TopM + nc] = -1;
                        UltraWireGpu.FillTacticCand(wc, s.pmax, nc, UltraWireGpu.TokHoldTactic, true, keepVal, 0f, 0f, supAdv, 0, boss, isElite, shopAhead);
                        nc++;
                    }
                    for (int j = 1; j <= 7; j++)
                    {
                        if (j == supAct) continue;
                        bool uj = j == 1 ? u1 : j == 2 ? u2 : j == 3 ? u3 : j == 4 ? u4 : j == 5 ? u5 : j == 6 ? u6 : u7;
                        if (!uj) continue;
                        float gj = TacGainAt(j, g1, g2, g3, g4, g5, g6, g7);
                        float na = FX.Sub(gj, effKeep);
                        wc.SI[UltraWireGpu.WI_TopM + nc] = j;
                        UltraWireGpu.FillTacticCand(wc, s.pmax, nc, ConsTokOf(T, wc.UT, j), false, keepVal, gj, na, supAdv, Cnt(ref s, j), boss, isElite, shopAhead);
                        nc++;
                    }
                    wc.SI[UltraWireGpu.WI_Nc] = nc;
                }
                UltraGpu.WSync();

                int ncAll = wc.SI[UltraWireGpu.WI_Nc];
                int pick = UltraWireGpu.RunForwardAndSelect(wc, ncAll, s.turn, 10 + tacIter, lane, ref s, runSlot);
                int pickedJ = wc.SI[UltraWireGpu.WI_TopM + pick];
                if (pickedJ < 0) break;

                if (pickedJ == KAcid)
                {
                    if (!Use(ref s, KAcid, -1, true, T, K)) break;
                    acidUsed++;
                }
                else if (pickedJ == KChisel)
                {
                    int g0 = BG(ref s), gm0 = BGM(ref s), bz = BZ(ref s); float vd = VD(ref s);
                    if (!Use(ref s, KChisel, -1, true, T, K)) break;
                    chiselUsed = true;
                    if (s.tGT != s.turn && (s.ehp <= 0 || (gm0 > 0 && g0 + CombatSystem.CombatManager.ChiselGauge >= gm0)))
                    { s.tGB = g0; s.tGBM = gm0; s.tBZ = bz; s.tVD = vd; s.tGT = s.turn; }
                }
                else if (pickedJ == KMerc)
                {
                    if (!Use(ref s, KMerc, bestMercSlot, true, T, K)) break;
                    mercUsed = true;
                    changed = true;
                }
                else
                {
                    if (!Use(ref s, pickedJ, -1, true, T, K)) break;
                    if (pickedJ == KSand) sandUsed = true;
                    else compUsed = true;
                }
            }
            return changed;
        }

        /// <summary>BestDeckUtilityOver (Terminals.cs:1627-1669): 場 board・出目 (昇順) の最良の効用。 攻撃の候補が 1 つも無ければ「攻撃 0 本」の抑止を外した最良。
        /// Choose を 1 回通す (最良の効用・攻撃の候補があったか・抑止を外した最良は Choose が輪の外で St に書く)。</summary>
        static float Best(ref St s, int enemy, ArrayView<int> T, int lane, ArrayView<int> dbg, bool term, Pk board,
                          int nd, int e0, int e1, int e2, int atk, bool ignoresGuard, int atkPenalty, bool berserkMul)
        {
            float bu;
            int m = AxTerm.PN(board);
            if (term)
            {
                var env = AxTerm.Env(ref s, T, atk);   // PrepareDeckEval の env (方策の中・規則の消耗品の後)
                AxTerm.Choose(T, enemy, s.turn, ref board, m, nd, e0, e1, e2, atk, s.enemyDef, ignoresGuard, atkPenalty, berserkMul, ref env, lane, dbg, -1, 0, ref s, out bu);
            }
            else
            {
                uint kinds = 0, caps = 0;
                for (int i = 0; i < m; i++) { int c = AxTerm.PG(board, i); kinds |= (uint)T[TI.CardKind + c] << (4 * i); caps |= (((s.vStop >> i) & 1) != 0 ? 0u : (uint)T[TI.CardCap + c]) << (4 * i); }
                SuperWire.Choose(T, enemy, s.turn, kinds, caps, m, nd, e0, e1, e2, atk, s.enemyDef, ignoresGuard, atkPenalty, berserkMul,
                                 s.php, s.ehp, s.charge, s.bf, s.bleed, s.emax, lane, dbg, -1, ref s, out _, out bu);
            }
            return s.tAnyA != 0 ? bu : s.tUnp;
        }

        /// <summary>SwapExpectedUtility (AutoRunner.Tactics.cs:130-168): 手札を捨て札へ送って同じ枚数を引き直した場の最良の効用の期待値 (System.Random(盤面の種) で 8 回)。</summary>
        static float SwapExpected(ref St s, int enemy, ArrayView<int> T, int lane, ArrayView<int> dbg, bool term,
                                  int nd, int e0, int e1, int e2, int atk, bool ignoresGuard, int atkPenalty, bool berserkMul)
        {
            int seed;
            unchecked
            {
                int h = s.tSeed * 1103515245 + 0x5A9;
                h = h * 31 + s.turn; h = h * 31 + s.ehp; h = h * 31 + s.php;
                h = h * 31 + e0; if (nd > 1) h = h * 31 + e1; if (nd > 2) h = h * 31 + e2;
                seed = h & 0x7FFFFFFF;
            }
            CompatPrng rng = default; CompatPrng.Init(ref rng, seed);
            int nHand = AxTerm.PN(s.hand), perm0 = AxTerm.PN(s.perm), samples = R(T, T_Samples);
            uint vs = s.vStop;
            double acc = 0;
            for (int j = 0; j < samples; j++)
            {
                Pk draw = s.draw, discard = s.discard, perm = s.perm, hand = default;
                for (int i = 0; i < nHand; i++) discard = AxTerm.PPush(discard, AxTerm.PG(s.hand, i));
                for (int g = 0; g < 64 && AxTerm.PN(hand) < nHand; g++)
                {
                    if (AxTerm.PN(draw) == 0)
                    {
                        if (AxTerm.PN(discard) == 0) break;
                        for (int i = 0; i < AxTerm.PN(discard); i++) draw = AxTerm.PPush(draw, AxTerm.PG(discard, i));
                        discard = default;
                    }
                    int dn = AxTerm.PN(draw), k = CompatPrng.Next(ref rng, dn);
                    int c = AxTerm.PG(draw, k);
                    draw = Pk.Set(draw, k, AxTerm.PG(draw, dn - 1)); draw = AxTerm.PRemoveAt(draw, dn - 1);
                    if (term && AxTerm.Perm(T, ref s, c)) perm = AxTerm.PPush(perm, c); else hand = AxTerm.PPush(hand, c);
                }
                Pk nb = perm;
                for (int i = 0; i < AxTerm.PN(hand); i++) nb = AxTerm.PPush(nb, AxTerm.PG(hand, i));
                s.vStop = vs & (perm0 > 0 ? (1u << perm0) - 1u : 0u);   // 止まった印は前からある常設の分だけ
                acc += (double)Best(ref s, enemy, T, lane, dbg, term, nb, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul);
            }
            s.vStop = vs;
            return (float)(acc / (double)samples);
        }

        /// <summary>ChiselBreaksIntoHeavy (AutoRunner.Tactics.cs:172-203) の Instant・混乱ゲージの枝 (BOT の規則 = Instant・目盛りは無い: CPU で確かめた)。</summary>
        static bool Chisel(ref St s, int enemy, ArrayView<int> T, int lane, ArrayView<int> dbg, bool term,
                           int nd, int d0, int d1, int d2, int atk, bool ignoresGuard, int atkPenalty, bool berserkMul)
        {
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            if (T[eb + TI.E_HeavyPeriod] <= 0) return false;
            int toH = BossFx.ToHeavy(ref s, T, eb, s.turn);
            bool dangerous = (atk + s.sAtk) * 2 >= s.php || s.vExec != 0;
            if (toH != 0 && !(toH != 1 && dangerous)) return false;
            if (!BossFx.Enabled(ref s) || s.bDown != 0) return false;        // 目盛り (downNotches) は無い = 本物も false
            Pk board = AxTerm.Board(ref s);
            Best(ref s, enemy, T, lane, dbg, term, board, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul);   // ChooseDeckWiring (出目は今の並び) → 選んだ候補の gaugePips
            int bgc = BG(ref s), bgmc = BGM(ref s);
            return bgc + s.tBestGp < bgmc
                && bgc + CombatSystem.CombatManager.ChiselGauge + s.tBestGp >= bgmc;
        }

        /// <summary>BOT が読む混乱ゲージ (このターンに瞬光ランタンで動かしたら予告の値)。</summary>
        public static int BG(ref St s) => s.tGT == s.turn && s.turn > 0 ? s.tGB : s.bGauge;
        public static int BGM(ref St s) => s.tGT == s.turn && s.turn > 0 ? s.tGBM : s.bGaugeMax;
        public static int BZ(ref St s) => s.tGT == s.turn && s.turn > 0 ? s.tBZ : s.bBlaze;
        public static float VD(ref St s) => s.tGT == s.turn && s.turn > 0 ? s.tVD : s.vDodge;

        /// <summary>TerminalDeckState.Shuffle (SimKernel.ShufflePile と同じ式・鍵は St に写した値)。</summary>
        public static Pk ShuffleKey(Pk p, ref St s)
        {
            for (int i = AxTerm.PN(p) - 1; i > 0; i--)
            {
                int j = SimKernel.Range(0, i + 1, SimKernel.Draw(s.salt, s.tKShuf, s.cShuffle++));
                p = AxTerm.PSwap(p, i, j);
            }
            return p;
        }

        // ── 書き出し・Snap ──
        public static void Write(ref St s, ArrayView<int> outp, long o)
        {
            outp[o] = (int)(uint)s.tUse; outp[o + 1] = (int)(uint)(s.tUse >> 32);
            outp[o + 2] = (int)(uint)s.tHeld0; outp[o + 3] = (int)(uint)(s.tHeld0 >> 32);
        }
        public const int OutWords = 4, SnapCount = 3;
        public static int SnapField(ref St s, int f)
            => f == 0 ? (int)(uint)s.tcn : f == 1 ? (int)(uint)(s.tcn >> 32) : s.tNeedle | (s.tAcid << 1) | (s.ts.ign << 8) | (s.ts.dbl << 9);
    }
}
