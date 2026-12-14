// 端子の山札の BOT (Super) の配線: ChooseDeckWiring (AutoRunner.Terminals.cs:391-519) を、 全部の札の Resolve (5c〜5g の秘宝を含む) で回す。
// 候補ごと: Resolve (状態は写し) → ChooseDeckTargets (:770) → 対象つきで解き直す → DeckSums (:111-386) → OptimalUtilityCore (Combat.cs:1046-1403)。
// 第 3 波: DeckSums の端子の解決の外の品と OptimalUtilityCore は、 基本の札の BOT と同じ SuperWire.Prep / Eval を通す (1 つの式)。 端子の分は PrepDeck (ターンごと)・
//   Sums の flatPre (先の得 :260-294)・FlatPost (手札の操作と使い捨て :299-344) で、 本物の行の順に flat へ足す。
// 同じ鍵の候補 (同じ目の入れ替え・必ず外れる組) は本物が先の候補の値を写す。 解決は同じなので、 ここでは全部を解いて同点は番号の小さい方を選ぶ (同じ結果)。
// float の四則は全部 FX。 足す順は本物の行の順。
using System.Runtime.CompilerServices;
using ILGPU;
using CombatSystem;

namespace GpuSim
{
    public static partial class AxTerm
    {
        static void Decode(int code, int radix, int nd, out int a, out int b, out int c)
        {
            a = b = c = -1;
            if (nd == 1) { a = code - 1; return; }
            if (nd == 2) { a = code / radix - 1; b = code % radix - 1; return; }
            a = code / (radix * radix) - 1; b = code / radix % radix - 1; c = code % radix - 1;
        }

        /// <summary>Enumerate の挿せる数 (止まった札なし・クァディルの色欲 MaxWiredDice)。</summary>
        static bool CapOk(ArrayView<int> T, ref St s, Pk board, int m, int a, int b, int c)
        {
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            if (maxW > 0 && (a >= 0 ? 1 : 0) + (b >= 0 ? 1 : 0) + (c >= 0 ? 1 : 0) > maxW) return false;
            for (int sl = 0; sl < m; sl++)
            {
                int n = (a == sl ? 1 : 0) + (b == sl ? 1 : 0) + (c == sl ? 1 : 0);
                if (n > 0 && (n > CFL(T, ref s, PG(board, sl), CF_Cap) || ((s.vStop >> sl) & 1) != 0)) return false;   // 第 4 波: 止まった札は容量 0 (TerminalWiring.Enumerate)
            }
            return true;
        }

        /// <summary>候補の番号 → 挿し先 (Enumerate の並び)。</summary>
        public static void SlotsOf(ArrayView<int> T, ref St s, Pk board, int m, int nd, int index, out int s0, out int s1, out int s2)
        {
            s0 = s1 = s2 = -1;
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            ulong caps = 0;
            for (int sl = 0; sl < m; sl++)
                if (((s.vStop >> sl) & 1) == 0)
                {
                    int c = CFL(T, ref s, PG(ref board, sl), CF_Cap);
                    if (c > 0) caps |= (ulong)(uint)(c < 15 ? c : 15) << (4 * sl);
                }
            int inv = SuperWire.DecodeInv(radix), idx = 0;
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            for (int code = 0; code < total; code++)
            {
                SuperWire.DecodeFast(code, radix, inv, nd, out int a, out int b, out int c);
                bool ok = (a < 0 || 1 + (b == a ? 1 : 0) + (c == a ? 1 : 0) <= (int)((caps >> (4 * a)) & 15))
                       && (b < 0 || 1 + (a == b ? 1 : 0) + (c == b ? 1 : 0) <= (int)((caps >> (4 * b)) & 15))
                       && (c < 0 || 1 + (a == c ? 1 : 0) + (b == c ? 1 : 0) <= (int)((caps >> (4 * c)) & 15))
                       && (maxW <= 0 || ((a >= 0 ? 1 : 0) + (b >= 0 ? 1 : 0) + (c >= 0 ? 1 : 0) <= maxW));
                if (!ok) continue;
                if (idx == index) { s0 = a; s1 = b; s2 = c; return; }
                idx++;
            }
        }

        /// <summary>ChooseDeckTargets (:770-803) の〈影写し〉(素の点の最大)・〈火葬の剣〉(最小)。 戻り値 = 対象 (場の添字 + 1 を 4 bit ずつ)・any = 対象を 1 つでも選んだ。
        /// 〈有効活用〉(持ち越しの規則) の対象は捨て札の添字で、 解決を変えないので解き直さない (RecallBest)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] public static ulong Targets(ArrayView<int> T, ref St s, ref Pk board, int m, ref TO o, out bool any)
        {
            ulong tgt = 0; any = false;
            for (int f = 0; f < o.nF; f++)
            {
                int p = FS(ref o, f);
                int e = CFL(T, ref s, PG(ref board, p), CF_Eff);
                if (e != E_Copier && e != E_BurnOut) continue;
                bool wantLow = e == E_BurnOut;
                int pick = -1; float best = 0f;
                for (int x = 0; x < m; x++)
                {
                    if (!IsCand(T, ref s, ref board, m, ref o, p, x)) continue;
                    float sc = Worth(T, ref s, Glob(ref s, PG(ref board, x)));
                    if (pick < 0 || (wantLow ? sc < best : sc > best)) { pick = x; best = sc; }
                }
                if (pick < 0) continue;
                tgt |= (ulong)(uint)(pick + 1) << (4 * p); any = true;
            }
            return tgt;
        }

        /// <summary>RecallBest (:806-823・当ての種類なし): 捨て札で素の点が最大の 1 枚の添字 (同点は後に捨てた方・空なら −1)。</summary>
        public static int RecallBest(ArrayView<int> T, ref St s, Pk disc)
        {
            int pick = -1; float best = 0f;
            for (int i = 0; i < PN(disc); i++)
            {
                float sc = Worth(T, ref s, Glob(ref s, PG(disc, i)));
                if (pick < 0 || sc >= best) { pick = i; best = sc; }
            }
            return pick;
        }

        /// <summary>候補を解く (BOT の EvalDeckWiring の Resolve の所): 写しに解き、 対象を選んだら写しを取り直して対象つきで解き直す (撃は場の順)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] public static void ResolveBot(ArrayView<int> T, ref St s, ref Pk board, int m, int nd, int d0, int d1, int d2, int w0, int w1, int w2, ref TEnv env,
                                      int gearPipIn, out TS after, out TO o, out ulong tgt)
        {
            // Resolve の呼び出しを 1 か所にする (カーネルの大きさ・コンパイルの時間)
            tgt = 0; o = default; after = s.ts;
            for (int pass = 0; pass < 2; pass++)
            {
                after = s.ts;
                Resolve(T, ref s, ref after, ref board, m, nd, d0, d1, d2, w0, w1, w2, ref env, tgt, false, 0, 0, 0, gearPipIn, out o);
                if (pass == 1) break;
                tgt = Targets(T, ref s, ref board, m, ref o, out bool any);
                if (!any) break;
            }
        }

        /// <summary>TerminalEnvNow (CombatManager.Terminals.cs:131-167) の写し。 atk = 予告の敵の攻撃 (防御の後)。</summary>
        public static TEnv Env(ref St s, ArrayView<int> T, int atk)
        {
            int cap = AxCharge.Cap(ref s);
            return new TEnv
            {
                charge = s.charge, cap = cap, hp = s.php, maxHp = s.pmax, shield = s.shield, eAtk = atk, ePoison = s.poison, eBleed = s.bleed,
                crits = s.crTotal, jgLast = s.shJgT > 0 && s.shJgT == s.turn - 1 ? 1 : 0, hpLost = s.hpStart - s.php + s.healTot > 0 ? 1 : 0 /* [rest-b] 戦闘の始めの HP */, eHp = s.ehp, eMax = s.emax, whet = s.termWhet,
                tunerLeft = AxCharge.TunerLeft(ref s), capSim = cap > 0 ? cap : 30, forkCost = s.chgForkCost, spendsTurn = s.chgSpends,
                bursts = s.hTotal, heatHot = s.hBurstT > 0 && (s.hBurstT == s.turn || s.hBurstT == s.turn - 1) ? 1 : 0,
                heavy = BossFx.IsHeavy(ref s, T, s.bEb, s.turn) ? 1 : 0,
                prevHpLoss = s.prevHpLoss,
            };
        }

        /// <summary>場ごとの事前計算 (容量マスク・対象選択札の有無・〈歯車の軸〉の加算・SureMiss の場の条件)。 振り直しの多重集合ループの外に括り出せる。</summary>
        public static void PrepBoard(ArrayView<int> T, ref St s, ref Pk board, int m, int nd, out ulong caps, out bool hasTgt, out int gearPip, out bool smBase)
        {
            caps = 0; hasTgt = false; gearPip = 0;
            smBase = nd >= 2 && nd <= 3 && s.ts.ign == 0;
            for (int sl = 0; sl < m; sl++)
            {
                int loc = PG(ref board, sl);
                int g = Glob(ref s, loc);
                int eff = CF(T, g, CF_Eff), cond = CF(T, g, CF_Cond);
                if (eff == E_Copier || eff == E_BurnOut) hasTgt = true;
                if (eff == E_Grinder || cond == (int)TerminalCond.SameElsewhere || cond == (int)TerminalCond.PairSame) smBase = false;
                if (((s.vStop >> sl) & 1) == 0)
                {
                    if (eff == E_Gear) gearPip += (CF(T, g, CF_Flags) & FL_Up) != 0 ? TerminalCards.GearPipUp : TerminalCards.GearPip;
                    int c = CF(T, g, CF_Cap);
                    if (c > 0) caps |= (ulong)(uint)(c < 15 ? c : 15) << (4 * sl);
                }
            }
        }

        /// <summary>1 ターンの配線の判断 (ワープの 32 本が同じ引数で呼ぶ)。 戻り値 = 選んだ候補の番号。 dbg = 候補ごとの効用のビット (dbgStride まで)。</summary>
        public static int Choose(ArrayView<int> T, int enemy, int turn, ref Pk board, int m, int nd, int d0, int d1, int d2,
                                 int enemyAtk, int eDef, bool ignoresGuard, int pen, bool berserkOn, ref TEnv env,
                                 int lane, ArrayView<int> dbg, long dbgBase, int dbgStride, ref St s, out float bestUOut)
        {
            var b = SuperWire.Prep(T, enemy, turn, nd, d0, d1, d2, enemyAtk, eDef, pen, berserkOn, ref s, true);
            PrepBoard(T, ref s, ref board, m, nd, out ulong caps, out bool hasTgt, out int gearPip, out bool smBase);
            return ChoosePrepped(T, ref b, ref board, m, caps, hasTgt, gearPip, smBase, nd, d0, d1, d2, enemyAtk, eDef, ignoresGuard, pen, ref env, lane, dbg, dbgBase, dbgStride, ref s, out bestUOut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)] public static int ChoosePrepped(ArrayView<int> T, ref SuperWire.BT b, ref Pk board, int m,
                                 ulong caps, bool hasTgt, int gearPip, bool smBase, int nd, int d0, int d1, int d2,
                                 int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
                                 int lane, ArrayView<int> dbg, long dbgBase, int dbgStride, ref St s, out float bestUOut)
        {
            const int Lanes = 32;
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            float bestU = float.NegativeInfinity; int best = 0x7FFFFFFF;
            int bestGp = 0; float bestNp = float.NegativeInfinity; bool anyA = false;
            int mm0 = 0, mm1 = 0, mm2 = 0;
            if (smBase && d0 >= 0 && d0 < 1024 && d1 >= 0 && d1 < 1024 && (nd < 3 || (d2 >= 0 && d2 < 1024)))
            {
                for (int sl = 0; sl < m; sl++)
                {
                    int cd = CFL(T, ref s, PG(ref board, sl), CF_Cond);
                    if (cd == (int)TerminalCond.None) continue;
                    if (!TerminalCards.CondOk((TerminalCond)cd, d0)) mm0 |= 1 << sl;
                    if (!TerminalCards.CondOk((TerminalCond)cd, d1)) mm1 |= 1 << sl;
                    if (nd > 2 && !TerminalCards.CondOk((TerminalCond)cd, d2)) mm2 |= 1 << sl;
                }
            }
            int inv = SuperWire.DecodeInv(radix), wb = 0, cnt = 0, cntAll = 0;
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            bool more = true, skipDup = dbgBase < 0;
            for (int rb = 0; more; rb += Lanes)
            {
                int code = -1, me = -1;
                for (;;)
                {
                    if (wb >= total) { more = false; break; }
                    int cd = wb + lane;
                    SuperWire.DecodeFast(cd, radix, inv, nd, out int q0, out int q1, out int q2);
                    bool capOk = (cd < total)
                        & ((q0 < 0) | (1 + (q1 == q0 ? 1 : 0) + (q2 == q0 ? 1 : 0) <= (int)((caps >> (4 * (q0 < 0 ? 0 : q0))) & 15)))
                        & ((q1 < 0) | (1 + (q0 == q1 ? 1 : 0) + (q2 == q1 ? 1 : 0) <= (int)((caps >> (4 * (q1 < 0 ? 0 : q1))) & 15)))
                        & ((q2 < 0) | (1 + (q0 == q2 ? 1 : 0) + (q1 == q2 ? 1 : 0) <= (int)((caps >> (4 * (q2 < 0 ? 0 : q2))) & 15)))
                        & ((maxW <= 0) | ((q0 >= 0 ? 1 : 0) + (q1 >= 0 ? 1 : 0) + (q2 >= 0 ? 1 : 0) <= maxW));
                    bool missQ = ((q0 >= 0) & (((mm0 >> (q0 < 0 ? 0 : q0)) & 1) != 0))
                               | ((nd >= 2) & (q1 >= 0) & (((mm1 >> (q1 < 0 ? 0 : q1)) & 1) != 0))
                               | ((nd == 3) & (q2 >= 0) & (((mm2 >> (q2 < 0 ? 0 : q2)) & 1) != 0));
                    bool dupQ = skipDup & (missQ | ((nd >= 2) & (d0 == d1) & (q0 > q1)) | ((nd == 3) & (((d0 == d2) & (q0 > q2)) | ((d1 == d2) & (q1 > q2)))));
                    uint okAll = SuperWire.WarpOr(capOk ? 1u << lane : 0u);
                    uint ok = SuperWire.WarpOr((capOk & !dupQ) ? 1u << lane : 0u);
                    int k = rb + lane - cnt, pc = IntrinsicMath.BitOperations.PopCount(ok);
                    bool take = (k >= 0) & (k < pc);
                    int bPos = take ? SuperWire.KthBit(ok, k) : 0;
                    code = take ? wb + bPos : code;
                    me = take ? (skipDup ? cntAll + IntrinsicMath.BitOperations.PopCount(okAll & ((1u << bPos) - 1u)) : rb + lane) : me;
                    if (cnt + pc > rb + Lanes) break;
                    cnt += pc; cntAll += IntrinsicMath.BitOperations.PopCount(okAll); wb += Lanes;
                    if (cnt == rb + Lanes) break;
                }
                if (code < 0) continue;
                SuperWire.DecodeFast(code, radix, inv, nd, out int w0, out int w1, out int w2);
                if (w0 >= 0 && ((mm0 >> w0) & 1) != 0) w0 = -1;
                if (w1 >= 0 && ((mm1 >> w1) & 1) != 0) w1 = -1;
                if (nd > 2 && w2 >= 0 && ((mm2 >> w2) & 1) != 0) w2 = -1;
                {
                    if (nd >= 2 && d0 == d1 && w0 > w1) { int t = w0; w0 = w1; w1 = t; }
                    if (nd == 3)
                    {
                        if (d1 == d2 && w1 > w2) { int t = w1; w1 = w2; w2 = t; }
                        if (d0 == d1 && w0 > w1) { int t = w0; w0 = w1; w1 = t; }
                        if (d0 == d2 && d0 != d1 && w0 > w2) { int t = w0; w0 = w2; w2 = t; }
                    }
                }
                float u = EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2, enemyAtk, eDef, ignoresGuard, pen, ref env, out _, out int gpw, out float unp, out int aCnt, out _);
                if (aCnt > 0) anyA = true; if (unp > bestNp) bestNp = unp;
                if (dbgBase >= 0 && me < dbgStride) dbg[dbgBase + me] = (int)Interop.FloatAsInt(u);
                if (u > bestU || (u == bestU && me < best)) { bestU = u; best = me; bestGp = gpw; }
            }
            for (int off = Lanes / 2; off > 0; off >>= 1)
            {
                float ou = Warp.ShuffleXor(bestU, off);
                int oi = Warp.ShuffleXor(best, off);
                int og = Warp.ShuffleXor(bestGp, off); float on = Warp.ShuffleXor(bestNp, off); if (on > bestNp) bestNp = on;
                if (ou > bestU || (ou == bestU && oi < best)) { bestU = ou; best = oi; bestGp = og; }
            }
            s.tAnyA = SuperWire.WarpOr(anyA ? 1u : 0u) != 0 ? 1 : 0; s.tUnp = bestNp; s.tBestGp = bestGp;
            bestUOut = bestU;
            return best;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] internal static float EvalOne(ArrayView<int> T, ref SuperWire.BT b, ref St s, ref Pk board, int m,
                                 bool hasTgt, int gearPip, int nd, int d0, int d1, int d2, int w0, int w1, int w2,
                                 int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
                                 out TO o, out int gpw, out float unp, out int aCount, out int divFlags)
        {
            TS af;
            if (!hasTgt) { af = s.ts; Resolve(T, ref s, ref af, ref board, m, nd, d0, d1, d2, w0, w1, w2, ref env, 0, false, 0, 0, 0, gearPip, out o); }
            else ResolveBot(T, ref s, ref board, m, nd, d0, d1, d2, w0, w1, w2, ref env, gearPip, out af, out o, out _);
            var w = new SuperWire.WS();
            Sums(T, ref s, ref o, ref af, ref board, nd, d0, d1, d2, enemyAtk, ref env, ref b, ref w);
            aCount = w.aCount;
            divFlags = (o.chargeAdd > o.chargeSpend ? 1 : 0) | (o.attackDice == 0 ? 2 : 0);
            return Eval(T, ref b, ref s, ref w, ref o, ref board, m, nd, enemyAtk, eDef, ignoresGuard, pen, out gpw, out unp);
        }

        [MethodImpl(MethodImplOptions.NoInlining)] public static int ChoosePreppedW(ArrayView<int> T, ref SuperWire.BT b, ref Pk board, int m,
                                 ulong caps, bool hasTgt, int gearPip, bool smBase, int nd, int d0, int d1, int d2,
                                 int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
                                 int lane, ArrayView<int> dbg, long dbgBase, int dbgStride, ref St s,
                                 int kCap, bool divOn, ArrayView<float> sWF, ArrayView<int> sWI, out float bestUOut)
        {
            const int Lanes = 32;
            const int Sent = 0x7FFFFFFF;
            if (kCap > 0)
            {
                if (lane < UltraWireGpu.MaxWireCands)
                {
                    sWF[UltraWireGpu.WF_TopU + lane] = float.NegativeInfinity;
                    sWI[UltraWireGpu.WI_TopM + lane] = Sent;
                }
                if (lane == 0)
                {
                    sWI[UltraWireGpu.WI_DivChgP] = Sent;
                    sWI[UltraWireGpu.WI_DivSupP] = Sent;
                }
                UltraGpu.WSync();
            }
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            float bestU = float.NegativeInfinity; int best = Sent;
            int bestGp = 0; float bestNp = float.NegativeInfinity; bool anyA = false;   // [F-tac]
            float cU0 = float.NegativeInfinity, cU1 = float.NegativeInfinity;
            int cP0 = Sent, cP1 = Sent;
            float sU0 = float.NegativeInfinity, sU1 = float.NegativeInfinity;
            int sP0 = Sent, sP1 = Sent;
            int mm0 = 0, mm1 = 0, mm2 = 0;
            if (smBase && d0 >= 0 && d0 < 1024 && d1 >= 0 && d1 < 1024 && (nd < 3 || (d2 >= 0 && d2 < 1024)))
            {
                for (int sl = 0; sl < m; sl++)
                {
                    int cd = CFL(T, ref s, PG(ref board, sl), CF_Cond);
                    if (cd == (int)TerminalCond.None) continue;
                    if (!TerminalCards.CondOk((TerminalCond)cd, d0)) mm0 |= 1 << sl;
                    if (!TerminalCards.CondOk((TerminalCond)cd, d1)) mm1 |= 1 << sl;
                    if (nd > 2 && !TerminalCards.CondOk((TerminalCond)cd, d2)) mm2 |= 1 << sl;
                }
            }
            int inv = SuperWire.DecodeInv(radix), wb = 0, cnt = 0, cntAll = 0;
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            bool more = true, skipDup = dbgBase < 0;
            for (int rb = 0; more; rb += Lanes)
            {
                int code = -1, me = -1;
                for (;;)
                {
                    if (wb >= total) { more = false; break; }
                    int cd = wb + lane;
                    SuperWire.DecodeFast(cd, radix, inv, nd, out int q0, out int q1, out int q2);
                    bool capOk = (cd < total)
                        & ((q0 < 0) | (1 + (q1 == q0 ? 1 : 0) + (q2 == q0 ? 1 : 0) <= (int)((caps >> (4 * (q0 < 0 ? 0 : q0))) & 15)))
                        & ((q1 < 0) | (1 + (q0 == q1 ? 1 : 0) + (q2 == q1 ? 1 : 0) <= (int)((caps >> (4 * (q1 < 0 ? 0 : q1))) & 15)))
                        & ((q2 < 0) | (1 + (q0 == q2 ? 1 : 0) + (q1 == q2 ? 1 : 0) <= (int)((caps >> (4 * (q2 < 0 ? 0 : q2))) & 15)))
                        & ((maxW <= 0) | ((q0 >= 0 ? 1 : 0) + (q1 >= 0 ? 1 : 0) + (q2 >= 0 ? 1 : 0) <= maxW));
                    bool missQ = ((q0 >= 0) & (((mm0 >> (q0 < 0 ? 0 : q0)) & 1) != 0))
                               | ((nd >= 2) & (q1 >= 0) & (((mm1 >> (q1 < 0 ? 0 : q1)) & 1) != 0))
                               | ((nd == 3) & (q2 >= 0) & (((mm2 >> (q2 < 0 ? 0 : q2)) & 1) != 0));
                    bool dupQ = skipDup & (missQ | ((nd >= 2) & (d0 == d1) & (q0 > q1)) | ((nd == 3) & (((d0 == d2) & (q0 > q2)) | ((d1 == d2) & (q1 > q2)))));
                    uint okAll = SuperWire.WarpOr(capOk ? 1u << lane : 0u);
                    uint ok = SuperWire.WarpOr((capOk & !dupQ) ? 1u << lane : 0u);
                    int k = rb + lane - cnt, pc = IntrinsicMath.BitOperations.PopCount(ok);
                    bool take = (k >= 0) & (k < pc);
                    int bPos = take ? SuperWire.KthBit(ok, k) : 0;
                    code = take ? wb + bPos : code;
                    me = take ? (skipDup ? cntAll + IntrinsicMath.BitOperations.PopCount(okAll & ((1u << bPos) - 1u)) : rb + lane) : me;
                    if (cnt + pc > rb + Lanes) break;
                    cnt += pc; cntAll += IntrinsicMath.BitOperations.PopCount(okAll); wb += Lanes;
                    if (cnt == rb + Lanes) break;
                }
                float myU = float.NegativeInfinity;
                int myPack = Sent;
                if (code >= 0)
                {
                    SuperWire.DecodeFast(code, radix, inv, nd, out int w0, out int w1, out int w2);
                    if (w0 >= 0 && ((mm0 >> w0) & 1) != 0) w0 = -1;   // 必ず外れる組は挿さない (上の mm*)
                    if (w1 >= 0 && ((mm1 >> w1) & 1) != 0) w1 = -1;
                    if (nd > 2 && w2 >= 0 && ((mm2 >> w2) & 1) != 0) w2 = -1;
                    {
                        if (nd >= 2 && d0 == d1 && w0 > w1) { int t = w0; w0 = w1; w1 = t; }
                        if (nd == 3)
                        {
                            if (d1 == d2 && w1 > w2) { int t = w1; w1 = w2; w2 = t; }
                            if (d0 == d1 && w0 > w1) { int t = w0; w0 = w1; w1 = t; }
                            if (d0 == d2 && d0 != d1 && w0 > w2) { int t = w0; w0 = w2; w2 = t; }
                        }
                    }
                    float u = EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2, enemyAtk, eDef, ignoresGuard, pen, ref env, out _, out int gpw, out float unp, out int aCnt, out int divFl);   // [F-tac]
                    if (aCnt > 0) anyA = true; if (unp > bestNp) bestNp = unp;   // [F-tac]
                    if (dbgBase >= 0 && me < dbgStride) dbg[dbgBase + me] = (int)Interop.FloatAsInt(u);
                    if (u > bestU || (u == bestU && me < best)) { bestU = u; best = me; bestGp = gpw; }   // [F-tac] bestGp
                    myU = u; myPack = (me << 2) | divFl;
                    if (divOn)
                    {
                        if ((divFl & 1) != 0)
                        {
                            if (cP0 == Sent || u > cU0 || (u == cU0 && myPack < cP0)) { cU1 = cU0; cP1 = cP0; cU0 = u; cP0 = myPack; }
                            else if (cP1 == Sent || u > cU1 || (u == cU1 && myPack < cP1)) { cU1 = u; cP1 = myPack; }
                        }
                        if ((divFl & 2) != 0)
                        {
                            if (sP0 == Sent || u > sU0 || (u == sU0 && myPack < sP0)) { sU1 = sU0; sP1 = sP0; sU0 = u; sP0 = myPack; }
                            else if (sP1 == Sent || u > sU1 || (u == sU1 && myPack < sP1)) { sU1 = u; sP1 = myPack; }
                        }
                    }
                }
                if (kCap > 0)
                {
                    bool avail = myPack < Sent;
                    for (int round = 0; round < kCap; round++)
                    {
                        float curU = avail ? myU : float.NegativeInfinity;
                        int curM = avail ? myPack : Sent;
                        for (int off = Lanes / 2; off > 0; off >>= 1)
                        {
                            float ou = Warp.ShuffleXor(curU, off);
                            int om = Warp.ShuffleXor(curM, off);
                            if (ou > curU || (ou == curU && om < curM)) { curU = ou; curM = om; }
                        }
                        if (curM == Sent) break;
                        int stopRound = 0;
                        if (lane == 0)
                        {
                            float tailU = sWF[UltraWireGpu.WF_TopU + kCap - 1];
                            int tailM = sWI[UltraWireGpu.WI_TopM + kCap - 1];
                            if (tailM < Sent && (curU < tailU || (curU == tailU && curM >= tailM))) stopRound = 1;
                            else
                            {
                                int ins = kCap - 1;
                                while (ins > 0)
                                {
                                    float pu = sWF[UltraWireGpu.WF_TopU + ins - 1];
                                    int pm = sWI[UltraWireGpu.WI_TopM + ins - 1];
                                    if (pm == Sent || curU > pu || (curU == pu && curM < pm))
                                    {
                                        sWF[UltraWireGpu.WF_TopU + ins] = pu;
                                        sWI[UltraWireGpu.WI_TopM + ins] = pm;
                                        ins--;
                                    }
                                    else break;
                                }
                                sWF[UltraWireGpu.WF_TopU + ins] = curU;
                                sWI[UltraWireGpu.WI_TopM + ins] = curM;
                            }
                        }
                        if (Warp.Shuffle(stopRound, 0) != 0) break;
                        if (myPack == curM) avail = false;
                    }
                    UltraGpu.WSync();
                }
            }
            for (int off = Lanes / 2; off > 0; off >>= 1)
            {
                float ou = Warp.ShuffleXor(bestU, off);
                int oi = Warp.ShuffleXor(best, off);
                int og = Warp.ShuffleXor(bestGp, off); float on = Warp.ShuffleXor(bestNp, off); if (on > bestNp) bestNp = on;   // [F-tac]
                if (ou > bestU || (ou == bestU && oi < best)) { bestU = ou; best = oi; bestGp = og; }   // [F-tac] bestGp
            }
            if (kCap > 0 && divOn)
            {
                float bestChgU = (cP0 != Sent && (cP0 >> 2) == best) ? cU1 : cU0;
                int   bestChgP = (cP0 != Sent && (cP0 >> 2) == best) ? cP1 : cP0;
                float bestSupU = (sP0 != Sent && (sP0 >> 2) == best) ? sU1 : sU0;
                int   bestSupP = (sP0 != Sent && (sP0 >> 2) == best) ? sP1 : sP0;
                for (int off = Lanes / 2; off > 0; off >>= 1)
                {
                    float ocu = Warp.ShuffleXor(bestChgU, off);
                    int   ocp = Warp.ShuffleXor(bestChgP, off);
                    if (ocp != Sent && (bestChgP == Sent || ocu > bestChgU || (ocu == bestChgU && ocp < bestChgP))) { bestChgU = ocu; bestChgP = ocp; }
                    float osu = Warp.ShuffleXor(bestSupU, off);
                    int   osp = Warp.ShuffleXor(bestSupP, off);
                    if (osp != Sent && (bestSupP == Sent || osu > bestSupU || (osu == bestSupU && osp < bestSupP))) { bestSupU = osu; bestSupP = osp; }
                }
                if (lane == 0)
                {
                    sWI[UltraWireGpu.WI_DivChgP] = bestChgP;
                    sWI[UltraWireGpu.WI_DivSupP] = bestSupP;
                }
                UltraGpu.WSync();
            }
            s.tAnyA = SuperWire.WarpOr(anyA ? 1u : 0u) != 0 ? 1 : 0; s.tUnp = bestNp; s.tBestGp = bestGp;   // [F-tac] 候補の輪の外
            bestUOut = bestU;   // 第 4 波: 振り直しの BestUtilityOf
            return best;
        }

        /// <summary>候補の効用 (DeckSums の外の品 → 端子の手札の操作と使い捨ての flat → OptimalUtilityCore)。 インラインにしない (端子のカーネルのレジスタ・PORTING §8-1 の 4)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] internal static float Eval(ArrayView<int> T, ref SuperWire.BT b, ref St s, ref SuperWire.WS w, ref TO o, ref Pk board, int m, int nd, int enemyAtk, int eDef, bool ignoresGuard, int pen, out int gpOut, out float uNp)   // [F-tac] gpOut・uNp
        {
            float flat = SuperWire.EvalSights(T, ref b, ref s, ref w, out float sightFlat, out float sightHp, out int extraDmg, out float takenMul);
            FlatPost(T, ref s, ref o, ref board, m, ref b, ref flat);   // DeckSums :298-344 (毒・出血の flat の後・【ジャスト防御】の前)
            return SuperWire.EvalCore(T, ref b, ref s, ref w, nd, enemyAtk, eDef, ignoresGuard, pen, s.php, s.ehp, s.charge, s.emax, true, flat, sightFlat, sightHp, extraDmg, takenMul, out gpOut, out uNp);   // [F-tac]
        }

        /// <summary>DeckSums の端子の分のターンごとの盤面 (出目に依らない部分 + 出目の和 dFull に依る部分)。</summary>
        public static void PrepDeckBase(ArrayView<int> T, ref St s, ref SuperWire.BT b)
        {
            b.fw = b.share;                                                                              // DeckFutureHpWorth
            b.recallPick = RecallBest(T, ref s, s.discard);
            b.recallW = b.recallPick >= 0 ? Worth(T, ref s, Glob(ref s, PG(s.discard, b.recallPick))) : 0f;
        }

        public static void PrepDeckDice(ref St s, int enemyAtk, ref SuperWire.BT b)
        {
            int turns = FX.Ceil(FX.Div((float)s.ehp, b.dFull)); if (turns < 1) turns = 1; if (turns > 6) turns = 6;   // DeckEstTurns
            b.turns = turns;
            b.escDelayWorth = FX.Mul(FX.Mul(FX.Mul(0.1f, (float)(enemyAtk > 0 ? enemyAtk : 0)), (float)turns), b.fw);
            int deckRem = PN(s.draw) + PN(s.discard) + PN(s.hand) + PN(s.perm); if (deckRem < 1) deckRem = 1;
            float draws = FX.Div(FX.Mul((float)turns, (float)TerminalCards.HandSize), (float)deckRem); if ((float)turns < draws) draws = (float)turns;
            b.draws = draws;
        }

        public static void PrepDeck(ArrayView<int> T, ref St s, int enemyAtk, ref SuperWire.BT b)
        {
            PrepDeckBase(T, ref s, ref b);
            PrepDeckDice(ref s, enemyAtk, ref b);
        }

        /// <summary>DeckSums (:111-155・256-294): 端子の結果を効用の入力 (SuperWire.WS) へ。 flatPre = 次の攻撃に乗る攻撃 → 溜まり → 〈打ち直し〉→ 段階を戻す → 次のターンの補助 → 〈千刃〉→ 行動不能。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] internal static void Sums(ArrayView<int> T, ref St s, ref TO o, ref TS af, ref Pk board, int nd, int d0, int d1, int d2, int enemyAtk,
                                                                     ref TEnv env, ref SuperWire.BT b, ref SuperWire.WS w)
        {
            int k = nd;
            w.aCount = o.attackDice; w.bCount = o.blockDice; w.aHits = o.nHit; w.aCards = o.atkCards; w.aSum = o.attackAdd; w.blockRaw = o.blockAdd; w.chargeAdd = o.chargeAdd;
            for (int i = 0; i < nd; i++)
            {
                int sl = SD(ref o, i); if (sl < 0) continue;
                int r = V(i, d0, d1, d2), kd = CFL(T, ref s, PG(ref board, sl), CF_Kind);
                if (kd == KBlock && r > w.maxBlockDie) w.maxBlockDie = r;
                if (kd == KAttack && r > w.faceMax) w.faceMax = r;
            }
            w.f0 = o.hm0; w.f1 = o.hm1; w.f2 = o.hm2; w.f3 = o.hm3; w.f4 = o.hm4; w.f5 = o.hm5; w.f6 = o.hm6; w.f7 = o.hm7; w.f8 = o.hm8;   // [rest-d]
            w.aPips = o.attackPips; w.gPips = GaugePips(T, ref s, ref o, ref board, nd); w.nRbA = o.nRbA; w.nReb = o.nReb; w.nPays = o.nPays; w.cSpend = o.chargeSpend; w.blkFired = o.blockTerminals;
            w.nonAtk = o.blockDice + o.chargeDice + o.supportDice;
            w.other = OtherDice(T, ref s, ref o, ref board, nd, d0, d1, d2);   // [rest-d] ws.otherDice (武器 × 端子の流れ)

            w.disp = o.disposedNow; w.fnb = o.firedNonBasic;   // 山札の軸: 〈焼き入れの挟み〉の extraDmg (Terminals.cs:159)・〈仕込みの切替器〉の ItemGaugeEstimate (:92)
            w.pGain = o.poison; w.pHeal = o.heal; w.selfDamage = o.selfDamage; w.pIgn = o.ignoreDef;
            int over = 0;
            if (o.overheal > 0) { int room = env.maxHp - env.hp; if (room < 0) room = 0; over = o.overheal - room; if (over < 0) over = 0; }
            w.wsShield = o.shield - o.shieldSpend + over;                                        // ws.shield (+〈応急箱＋〉の溢れ)
            { int g = env.shield + over - o.shieldSpend; w.guardShield = (g > 0 ? g : 0) + o.shield; }   // ShieldCore.ShieldAfterWiring
            w.g0 = o.hb0; w.g1 = o.hb1; w.g2 = o.hb2; w.g3 = o.hb3; w.g4 = o.hb4; w.g5 = o.hb5; w.g6 = o.hb6; w.g7 = o.hb7; w.g8 = o.hb8; w.oheat   // [rest-d] (この行の g4〜g8)
 = o.heat;
            w.capAdd = o.capAdd; w.chargeFill = o.chargeFill; w.armorPen = o.armorPen; w.bleedOnHit = o.bleedOnHit; w.force = o.forceCrit;
            w.takenMul = o.takenMul; w.outPct = o.outPct; w.critAdd = o.critAdd; w.damageMul = o.damageMul; w.enemyAtkMul = o.enemyAtkMul;
            if (o.shieldSpend > 0 && Fx.Owns(ref s, AxShield.Veteran))
            {
                int availSh = env.shield + over > 0 ? env.shield + over : 0;
                int spentSh = o.shieldSpend < availSh ? o.shieldSpend : availSh;
                if (spentSh > 0)
                {
                    int vn = (s.shVetTally + spentSh) / ItemSystem.PassiveSkills.Effects.VeteranPatch.Every
                           - s.shVetTally / ItemSystem.PassiveSkills.Effects.VeteranPatch.Every;
                    if (vn > 0)
                    {
                        int vNew = s.shVetStk + vn;
                        if (vNew > ItemSystem.PassiveSkills.Effects.VeteranPatch.Max) vNew = ItemSystem.PassiveSkills.Effects.VeteranPatch.Max;
                        int vDelta = vNew - s.shVetStk;
                        if (vDelta > 0) w.outPct = FX.Add(w.outPct, FX.Mul((float)vDelta, ItemSystem.PassiveSkills.Effects.VeteranPatch.PctPer));
                    }
                }
            }
            w.supAmmo0 = o.supAmmo0; w.supAmmo1 = o.supAmmo1; w.supShots = o.supShots; w.supDmg = o.supDmg; w.supSmoke = o.supSmoke; w.supPostBlk = o.supPostBlk; w.supPostSmoke = o.supPostSmoke;
            w.kill = FX.Add(FX.Add(FX.Add(FX.Add(FX.Mul((float)o.killMaxHp, 1.5f), FX.Mul((float)o.killWhet, 3f)), FX.Mul((float)o.killGold, 0.15f)), FX.Mul((float)o.killChoices, 1.5f)), (float)o.killRefund);
            // ---- 先のターンに効く分 (Terminals.cs:256-294・本物の行の順) ----
            float dw = b.dw, fw = b.fw, escDelayWorth = b.escDelayWorth; int turns = b.turns;
            float flat = 0f;
            {
                int stored0 = s.ts.stored + s.ts.storedNext, stored1 = af.stored + af.storedNext;
                flat = FX.Add(flat, FX.Mul(FX.Mul((float)(stored1 - stored0), 0.7f), dw));
            }
            for (int q = 0; q < af.gN; q++)
            {
                int gk = (int)((af.gOrd >> (4 * q)) & 15) - 1;
                int gv = GetG(ref af, gk), g0 = ((s.ts.gHas >> gk) & 1) != 0 ? GetG(ref s.ts, gk) : 0;
                int d = gv - g0;
                if (d == 0) continue;
                int gEff = T[tb(T) + TM_GaugeEff + gk], need = T[tb(T) + TM_GaugeNeed + gk]; if (need < 1) need = 1;
                float perPip = 0f;
                if (gEff == E_Capacitor) perPip = FX.Mul(FX.Mul(FX.Div((float)TerminalCards.CapacitorAttack, (float)need), 0.7f), dw);
                else if (gEff == E_Arrester) perPip = FX.Mul(FX.Div(FX.Mul(0.5f, (float)(enemyAtk > 0 ? enemyAtk : 0)), (float)need), fw);
                else if (gEff == E_Foundry)
                {
                    int fCap = need * TerminalCards.FoundryMaxPerTurn * (turns > 0 ? turns : 0);
                    d = (gv < fCap ? gv : fCap) - (g0 < fCap ? g0 : fCap);
                    perPip = FX.Mul(FX.Mul(FX.Div((float)(k * turns), (float)need), 0.7f), dw);
                }
                else if (gEff == E_Coolant) perPip = FX.Div(FX.Mul(2f, escDelayWorth), (float)need);
                flat = FX.Add(flat, FX.Mul(FX.Mul((float)d, perPip), 0.5f));
            }
            flat = FX.Add(flat, FX.Mul(FX.Mul((float)((af.foundry - s.ts.foundry) * k * turns), 0.7f), dw));
            if (af.battleOutPct > s.ts.battleOutPct)
                flat = FX.Add(flat, FX.Mul(FX.Mul(FX.Mul(FX.Sub(af.battleOutPct, s.ts.battleOutPct), (float)(turns > 1 ? turns : 1)), 18f), dw));
            flat = FX.Add(flat, FX.Mul(FX.Mul((float)o.retreat, 2f), escDelayWorth));
            if (af.ignNext != 0 && s.ts.ignNext == 0) flat = FX.Add(flat, FX.Mul(3f, dw));
            { int xd = af.extraNext - s.ts.extraNext; flat = FX.Add(flat, FX.Mul(FX.Mul((float)(xd > 0 ? xd : 0), 4f), dw)); }
            flat = FX.Add(flat, FX.Mul(FX.Mul(FX.Mul((float)((af.mains - s.ts.mains) * TerminalCards.MainsPerUse * turns), 0.5f), 0.7f), dw));
            if (o.stunNext != 0) flat = FX.Add(flat, FX.Mul(FX.Mul(0.5f, (float)(enemyAtk > 0 ? enemyAtk : 0)), 1f));
            w.flatPre = flat;
        }

        /// <summary>DeckSums (:298-344): 〈柔軟な戦略〉→ 〈有効活用〉→ 〈影写し〉→ 〈火葬の剣〉→ 使い捨ての費用 (毒・出血の flat の後に、 本物の行の順で足す)。</summary>
        public static void FlatPost(ArrayView<int> T, ref St s, ref TO o, ref Pk board, int m, ref SuperWire.BT b, ref float flat)
        {
            float dw = b.dw, fw = b.fw, draws = b.draws; int turns = b.turns;
            if (s.cpf > 0f) flat = FX.Add(flat, FX.Mul(FX.Mul(FX.Mul(FX.Mul((float)o.firedNonBasic, s.cpf), b.dFull), (float)turns), dw));
            if (o.recall != 0 && b.recallPick >= 0)
            {
                float w1 = FX.Sub(b.recallW, 1f); if (w1 < 0f) w1 = 0f;
                flat = FX.Add(flat, FX.Mul(FX.Add(2f, FX.Mul(3.5f, w1)), dw));
            }
            if (o.copyTarget >= 0 && o.copyTarget < m)
            {
                float w1 = FX.Sub(Worth(T, ref s, Glob(ref s, PG(ref board, o.copyTarget))), 1f); if (w1 < 0f) w1 = 0f;
                float a = (float)(turns - 1), bb = FX.Add(1f, draws);
                flat = FX.Add(flat, FX.Mul(FX.Mul(a < bb ? a : bb, FX.Mul(3.5f, w1)), dw));
            }
            if (o.burnTarget >= 0 && o.burnTarget < m && s.deckN > 0)
                flat = FX.Add(flat, FX.Mul(FX.Mul(FX.Mul(draws, 3.5f), FX.Sub(s.deckAvgW, Worth(T, ref s, Glob(ref s, PG(ref board, o.burnTarget))))), dw));
            for (int f = 0; f < o.nF; f++)
            {
                int sl = FS(ref o, f);
                int g = Glob(ref s, PG(ref board, sl));
                if ((CF(T, g, CF_Flags) & FL_Disp) == 0) continue;
                flat = FX.Sub(flat, CF(T, g, CF_Kind) == KAttack ? FX.Mul(8f, dw) : FX.Mul(3f, fw));
            }
        }

        static int tb(ArrayView<int> T) => T[TI.TermBase];
    }
}
