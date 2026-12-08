// 段取り 5 (流れ E): Super の航行の計画 (AutoRunner.Macro.cs の MacroTarget・MacroGain・MacroFight・StormCostCtx) と嵐の見方 (StormNavView.cs) の GPU 版。
// 再帰 (Search) は深さ 5 の明示の枠に展開。 float / double の式は本物の並びのまま。 層の中で道は変わらない (崩れ・沈みは起きない) ので、 全点対の歩数の表 (HD) を層の頭に 1 回だけ作る。
using System;
using System.Runtime.CompilerServices;
using ILGPU;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    /// <summary>計画の中の状態 (AutoRunner.MacroSim)。 hpTail / trackVar は int (0/1)。</summary>
    public struct MacroSim
    {
        public float hp, coins, supply, cap; public int toil; public float pts, stormMul, stormAdd; public int hpTail, trackVar; public float var_;
    }

    /// <summary>嵐の見方 (StormNavView) の 1 判断ぶんの値。 候補・出口の歩数・輪ごとの嵐の中の点の印は WS に置く。</summary>
    public struct SvSt
    {
        public int active, boss, nCand, points, stepHp, snow, sand, floor, phase1At, sandActive;
        public ulong candMask, sandStormMask;
        public double c2x, c2y, bx, by, r3;
    }

    /// <summary>航行の BOT の 1 層ぶんの状態と入力。</summary>
    public struct NavSt
    {
        // ── 入力 (層の頭で決まる・層の間は変わらない) ──
        public int ord, vane, weaponMats, toil0, toilDown, floorHit;
        public double esc, fturnsN, fturnsE;
        // ── BOT の状態 (AutoRunner の _freeMap*・_foeSeen*) ──
        public int lures, actions, sinceProgress, detourTarget, foeSeenAt, foeSeenStill, foeSeenTurn, foeSeenMove;
        public int prevNode, lastTarget, stallLockTarget;
        public int trail0, trail1, trail2, trail3, trailCnt;
        public ulong visited, surveyAt, act;
        public int done, doneReason, noPrune, dbg, step;   // 層が終わった (1 = 終点・2 = 死・3 = 行動の上限・4 = 動けない)
    }

    public static class Nav
    {
        // ── NF (float の表・NavTables が本物から読む) ──
        public const int F_HpPer10 = 0, F_Item = 6, F_Price = 12, F_GoldDisc = 18, F_DeathCost = 19, F_StepCost = 20, F_UnkW = 21, F_EliteDrop = 22, F_NormalDrop = 23, F_TreasRate = 24, F_Snow = 25, F_D6Mul = 26, F_StormHpMul = 27, F_Ten = 28, F_Five = 29, F_Count = 30;
        // ── NE (層ごとの追加の入力・int) ──
        public const int E_Ord = 0, E_HasB = 2, E_BLose = 3, E_KindN = 5, E_KindE = 13, E_Node = 24, E_NodeStride = 7, E_Ring = 374, E_FinalRad = 388, E_Stride = 488;
        // ── WS (1 本ぶんの作業場・int) ──
        public const int W_CAND = 0, W_UB = 10, W_ISSHOP = 20, W_SHOPS = 32, W_SHOPCI = 56, W_USED = 80, W_TOP = 90, W_I = 100, W_FROM = 105, W_ACC = 110, W_FIRST = 115, W_ST = 120,
            W_SVC = 200, W_EXH = 250, W_SMASK = 300, W_MEMO = 400, W_HOP = 2000, W_PTS = 2050, W_FST = 2100, W_DONE = 2150, W_DIST = 2200, W_Q = 2250, W_TC = 2300, W_TD = 2350, W_TMP = 2400, WSN = 2500;
        public const int MEMO_SLOTS = 256, MEMO_W = 6;
        // ── WD (double) ──
        public const int D_COST = 0, D_LOOK = 64, WDN = 260;
        // ── WB (byte): 全点対の歩数 50 × 50 ──
        public const int WBN = 2500;

        const int MacroDepth = 5, MacroCandidates = 10, D6Layer = 4;
        const int Inf = int.MaxValue;
        static int FI(float f) => (int)Interop.FloatAsInt(f);
        static float IF(int i) => Interop.IntAsFloat((uint)i);

        public static int Hd(ArrayView<byte> WB, int wb, int from, int to) { int v = WB[wb + from * 50 + to]; return v == 255 ? Inf : v; }

        public static void PushTrail(ref NavSt ns, int node)
        {
            ns.trail0 = ns.trail1; ns.trail1 = ns.trail2; ns.trail2 = ns.trail3; ns.trail3 = node;
            if (ns.trailCnt < 4) ns.trailCnt++;
        }

        public static bool IsOscillating(ref NavSt ns)
            => ns.trailCnt >= 4 && ns.trail3 == ns.trail1 && ns.trail2 == ns.trail0 && ns.trail3 != ns.trail2;

        public static int StormHpAt(int floor) => floor == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp;

        public static bool CanSurveySafely(ArrayView<int> ML, int b, ref RunSt rs)
        {
            if (ML[b + MLI.Storm] == 0) return true;
            if (!FreeMapGpu.InStormNow(ML, b, ref rs.map, rs.map.me)) return true;
            int waitHp = StormHpAt(ML[b + MLI.Floor]);
            return waitHp <= 0 || rs.php > waitHp;
        }

        public static int SupplyOnPath(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref SvSt sv, int from, int to, int hopsFallback)
        {
            if (hopsFallback == Inf) return Inf;
            if (sv.sandActive == 0 || sv.sandStormMask == 0UL || from < 0 || to < 0)
                return hopsFallback * FreeMapParams.MoveSupply;
            int cost = 0, cur = from;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = NextStep(ML, WB, b, wb, cur, to);
                if (nx == cur) return Inf;
                cost += FreeMapParams.MoveSupply + (((sv.sandStormMask >> nx) & 1UL) != 0 ? FreeMapParams.StormSandSupply : 0);
                cur = nx;
            }
            return cur == to ? cost : Inf;
        }

        public static bool IsStillValidTarget(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref NavSt ns, ref SvSt sv, int at, int goal, int t)
        {
            int n = ML[b + MLI.NodeCount];
            if (t < 0 || t == at || t >= n || Hd(WB, wb, at, t) == Inf) return false;
            if (t == goal || (sv.active != 0 && t == sv.boss)) return true;
            return !FreeMapGpu.Bit(ns.act, t);
        }

        public static float Fl(ArrayView<float> NF, int i) => NF[i];

        // ── Mathf ──
        static float Max(float a, float b) => a > b ? a : b;
        static float Min(float a, float b) => a < b ? a : b;
        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        static int RoundToInt(float f) => FX.RoundEven(f);

        // ── 全点対の歩数 (層の頭に 1 回) ──
        public static void BuildHd(ArrayView<int> ML, int b, ArrayView<byte> WB, int wb)
        {
            int n = ML[b + MLI.NodeCount];
            Bytes56 d = default;
            for (int t = 0; t < n; t++)
            {
                FreeMapGpu.HopsFrom(ML, b, t, ref d);
                for (int v = 0; v < n; v++) WB[wb + t * 50 + v] = (byte)Bytes56.Get(ref d, v);
            }
        }

        // =====================================================================
        //  StormNavView
        // =====================================================================
        static double Wd(ArrayView<int> ML, int idx) => FreeMapGpu.ReadF64(ML, idx);
        static double PosX(ArrayView<int> ML, int b, int i) => (double)FreeMapGpu.ReadF32(ML, b + MLI.O_PosX + i);
        static double PosY(ArrayView<int> ML, int b, int i) => (double)FreeMapGpu.ReadF32(ML, b + MLI.O_PosY + i);
        static double FinalRadAt(ArrayView<int> ML, ArrayView<int> NE, int e, int i) => FreeMapGpu.ReadF64(NE, e + E_FinalRad + i * 2);
        static int Ring(ArrayView<int> NE, int e, int i) => (NE[e + E_Ring + (i >> 2)] >> ((i & 3) << 3)) & 0xFF;
        static bool InTerr(ArrayView<int> ML, int b, int i) => FreeMapGpu.Bit(FreeMapGpu.TerrMask(ML, b), i);

        const int Len1 = FreeMapParams.InstabilityPhase2At - FreeMapParams.InstabilityPhase1At;
        const int Len2 = FreeMapParams.InstabilityPhase3At - FreeMapParams.InstabilityPhase2At;
        const int Len3 = FreeMapParams.InstabilityPhase4At - FreeMapParams.InstabilityPhase3At;
        const int P4 = Len1 + Len2 + Len3;

        /// <summary>Storm.RingAt (輪の式そのもの)。</summary>
        static void RingAtS(ArrayView<int> ML, int b, int s, double c2x, double c2y, double bx, double by, double r3, out double cx, out double cy, out double r)
        {
            double r0 = Wd(ML, b + MLI.FullRadLo);
            double c0x = FreeMapParams.Width / 2.0, c0y = FreeMapParams.Height / 2.0;
            double r1 = r0 * FreeMapParams.StormPhase1EndRadius, r2 = r0 * FreeMapParams.StormPhase2EndRadius;
            if (s <= 0) { cx = c0x; cy = c0y; r = r0; return; }
            if (s < Len1) { double u = (double)s / Len1; cx = c0x; cy = c0y; r = r0 + (r1 - r0) * u; return; }
            if (s < Len1 + Len2)
            {
                double u = (double)(s - Len1) / Len2;
                cx = c0x + (c2x - c0x) * u; cy = c0y + (c2y - c0y) * u; r = r1 + (r2 - r1) * u; return;
            }
            if (s < P4)
            {
                double u = (double)(s - (Len1 + Len2)) / Len3;
                cx = c2x + (bx - c2x) * u; cy = c2y + (by - c2y) * u; r = r2 + (r3 - r2) * u; return;
            }
            cx = bx; cy = by; r = 0;
        }

        static int ExpectedPtsInt(int t) => t;

        /// <summary>StormNavFor + StormNavView の作り (revealed = 知っている点・boss = 見えているボスの点)。 嵐の層でなければ active = 0。</summary>
        public static void BuildSv(ArrayView<int> ML, ArrayView<int> NE, ArrayView<float> NF, ArrayView<int> WS, ArrayView<byte> WB,
            int b, int e, int ws, int wb, ref RunSt rs, ref SvSt sv)
        {
            sv = default;
            if (ML[b + MLI.Storm] == 0) return;   // navStormAware・回避あり・InstabilityMode
            int n = ML[b + MLI.NodeCount], start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
            sv.active = 1; sv.floor = ML[b + MLI.Floor]; sv.points = rs.map.instability;
            sv.phase1At = FreeMapGpu.InstabilityPhase1At(sv.floor);
            int wk = ML[b + MLI.Weather];
            int hailCut = (rs.map.perksMask & 4) != 0 ? 1 : 0;
            int hpAt = sv.floor == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp;
            sv.stepHp = wk == (int)WeatherKind.Hail ? (hpAt + FreeMapParams.StormHailHp - hailCut > 0 ? hpAt + FreeMapParams.StormHailHp - hailCut : 0) : hpAt;
            sv.snow = wk == (int)WeatherKind.Snow ? 1 : 0;
            sv.sand = wk == (int)WeatherKind.Sand ? 1 : 0;
            sv.sandActive = (sv.sand != 0 && (rs.map.perksMask & 2) == 0) ? 1 : 0;
            ulong ssm = 0UL;
            if (sv.sandActive != 0)
                for (int k = 0; k < n; k++)
                    if (FreeMapGpu.InStormNow(ML, b, ref rs.map, k)) ssm |= 1UL << k;
            sv.sandStormMask = ssm;
            ulong known = rs.map.rev0;
            // 見えているボスの点 (最後に見つけた添字)
            int boss = -1;
            for (int i = 0; i < n; i++)
                if (FreeMapGpu.Bit(known, i) && FreeMapGpu.NodeType(ML, b, i) == (int)TileType.Boss) boss = i;
            sv.boss = boss;
            // 候補
            ulong resM = 0, looseM = 0, anyM = 0;
            if (boss >= 0) { resM = 1UL << boss; looseM = resM; anyM = resM; }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    if (FreeMapGpu.Bit(known, i) || i == start) continue;
                    anyM |= 1UL << i;
                    if (Ring(NE, e, i) != 0 || FreeMapGpu.Deg(ML, b, i) < 2 || InTerr(ML, b, i)) continue;
                    looseM |= 1UL << i;
                    int h = Hd(WB, wb, start, i);
                    if (h != Inf && h >= FreeMapParams.StormBossMinHops) resM |= 1UL << i;
                }
            }
            sv.candMask = resM != 0 ? resM : looseM != 0 ? looseM : anyM;
            int nc = 0;
            for (int i = 0; i < n; i++) if (FreeMapGpu.Bit(sv.candMask, i)) { WS[ws + W_SVC + nc] = i; nc++; }
            sv.nCand = nc;
            // ボスの点の見込みの位置とフェーズ 3 の終わりの半径
            double bx, by, r3;
            if (boss >= 0) { bx = PosX(ML, b, boss); by = PosY(ML, b, boss); r3 = FinalRadAt(ML, NE, e, boss); }
            else
            {
                double x = 0, y = 0, rr = 0;
                for (int k = 0; k < nc; k++) { int c = WS[ws + W_SVC + k]; x += PosX(ML, b, c); y += PosY(ML, b, c); rr += FinalRadAt(ML, NE, e, c); }
                int cn = nc > 1 ? nc : 1;
                bx = x / cn; by = y / cn; r3 = rr / cn;
            }
            double c2x = bx, c2y = by;
            int t0 = sv.points - sv.phase1At;
            int ph = t0 < 0 ? 0 : t0 < Len1 ? 1 : t0 < Len1 + Len2 ? 2 : t0 < P4 ? 3 : 4;
            if (ph >= 1 && ph <= 3)   // sim.StormRing (画面の輪・本物の層の値)
            {
                double gx = PosX(ML, b, goal), gy = PosY(ML, b, goal);
                double tc2x = gx + Wd(ML, b + MLI.StormOffXLo), tc2y = gy + Wd(ML, b + MLI.StormOffYLo);
                RingAtS(ML, b, t0, tc2x, tc2y, gx, gy, Wd(ML, b + MLI.FinalRadLo), out double cNx, out double cNy, out _);
                double c0x = FreeMapParams.Width / 2.0, c0y = FreeMapParams.Height / 2.0;
                if (ph == 2)
                {
                    double u = (double)(t0 - Len1) / Len2;
                    if (u > 1e-9)
                    {
                        double kk = 1.0 / u;
                        c2x = c0x + (cNx - c0x) * kk; c2y = c0y + (cNy - c0y) * kk;
                        if (boss < 0) { bx = c2x; by = c2y; }
                    }
                }
                else if (ph == 3 && boss >= 0)
                {
                    double u = (double)(t0 - (Len1 + Len2)) / Len3;
                    if (u < 1 - 1e-9)
                    {
                        double kk = 1.0 / (1 - u);
                        c2x = (cNx - bx * u) * kk; c2y = (cNy - by * u) * kk;
                    }
                    else { c2x = bx; c2y = by; }
                }
            }
            sv.c2x = c2x; sv.c2y = c2y; sv.bx = bx; sv.by = by; sv.r3 = r3;
            // 輪ごとの嵐の中の点の印 (累計の時計 t = 0..P4-1)。 t < 0 は全部外・t >= P4 はボス以外全部中
            for (int t = 0; t < P4; t++)
            {
                RingAtS(ML, b, t, c2x, c2y, bx, by, r3, out double cx, out double cy, out double r);
                ulong m = 0;
                for (int i = 0; i < n; i++)
                {
                    if (i == boss) continue;
                    double dx = PosX(ML, b, i) - cx, dy = PosY(ML, b, i) - cy;
                    if (Math.Sqrt(dx * dx + dy * dy) > r) m |= 1UL << i;
                }
                WS[ws + W_SMASK + t * 2] = (int)(uint)(m & 0xFFFFFFFFUL);
                WS[ws + W_SMASK + t * 2 + 1] = (int)(uint)(m >> 32);
            }
            // 出口の歩数の見込み
            for (int i = 0; i < n; i++)
            {
                int v;
                if (boss >= 0) v = Hd(WB, wb, boss, i);
                else
                {
                    double s = 0; int cnt = 0;
                    for (int k = 0; k < nc; k++) { int d = Hd(WB, wb, WS[ws + W_SVC + k], i); if (d != Inf) { s += d; cnt++; } }
                    v = cnt == 0 ? Inf : (int)Math.Ceiling(s / cnt - 1e-9);
                }
                WS[ws + W_EXH + i] = v;
            }
            // Exit の記録 (判断の間だけ)
            for (int k = 0; k < MEMO_SLOTS; k++) WS[ws + W_MEMO + k * MEMO_W] = -1;
        }

        public static bool InStormAt(ref SvSt sv, ArrayView<int> WS, int ws, int i, int pts)
        {
            if (i == sv.boss) return false;
            int t = pts - sv.phase1At;
            if (t < 0) return false;
            if (t >= P4) return true;
            int w = (t * 2);
            ulong m = ((ulong)(uint)WS[ws + W_SMASK + w]) | (((ulong)(uint)WS[ws + W_SMASK + w + 1]) << 32);
            return (m & (1UL << i)) != 0;
        }

        static int StepHpS(ref SvSt sv, ArrayView<int> WS, int ws, int i, int pts) => InStormAt(ref sv, WS, ws, i, pts) ? sv.stepHp : 0;
        static int StepPointsS(ref SvSt sv, ArrayView<int> WS, int ws, int i, int pts)
            => FreeMapParams.InstabilityWalk * (sv.snow != 0 && InStormAt(ref sv, WS, ws, i, pts) ? FreeMapParams.StormSnowTurns : 1);
        static int StepSupplyS(ref SvSt sv, ArrayView<int> WS, int ws, int i, int pts)
            => FreeMapParams.MoveSupply + (sv.sand != 0 && InStormAt(ref sv, WS, ws, i, pts) ? FreeMapParams.StormSandSupply : 0);

        /// <summary>StormNavView.Next (u から t への最短の道の次の 1 歩)。</summary>
        public static int NextStep(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, int u, int t)
        {
            if (u == t) return u;
            int best = u, bd = Hd(WB, wb, t, u);
            int deg = FreeMapGpu.Deg(ML, b, u);
            for (int k = 0; k < deg; k++)
            {
                int v = FreeMapGpu.Adj(ML, b, u, k);
                int dv = Hd(WB, wb, t, v);
                if (dv < bd) { bd = dv; best = v; }
            }
            return best;
        }

        /// <summary>WalkCost (記憶なし)。 hops = -1 で着けない。</summary>
        public static int WalkCost(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref SvSt sv, int from, int to, int pts, bool exemptLast, out int ptsEnd, out int hops)
        {
            int cur = from, p = pts, hp = 0; hops = 0;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = NextStep(ML, WB, b, wb, cur, to);
                if (nx == cur) { hops = -1; break; }
                if (!(exemptLast && nx == to)) hp += StepHpS(ref sv, WS, ws, nx, p);
                p += StepPointsS(ref sv, WS, ws, nx, p);
                cur = nx; hops++;
            }
            ptsEnd = p;
            return hp;
        }

        public struct Est { public double hp, hpVar; public int reachable; }

        /// <summary>Exit (点 from に累計 pts で立って出口へ歩いた時の見込み)。 判断の間は同じ (from, pts) の答えが同じなので記録を使う。</summary>
        public static Est ExitEst(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref SvSt sv, int from, int pts)
        {
            int key = from * 1048576 + (pts & 0xFFFFF);
            int slot = (int)(((uint)key * 2654435761U) >> 24) & (MEMO_SLOTS - 1);
            int mb = ws + W_MEMO + slot * MEMO_W;
            Est e = default;
            if (WS[mb] == key + 1 && pts >= 0 && pts < 0x100000)
            {
                e.reachable = WS[mb + 1];
                e.hp = BitConverter.Int64BitsToDouble((long)(((ulong)(uint)WS[mb + 2]) | (((ulong)(uint)WS[mb + 3]) << 32)));
                e.hpVar = BitConverter.Int64BitsToDouble((long)(((ulong)(uint)WS[mb + 4]) | (((ulong)(uint)WS[mb + 5]) << 32)));
                return e;
            }
            double hp = 0, hp2 = 0, hops = 0; int n = 0;
            for (int k = 0; k < sv.nCand; k++)
            {
                int c = WS[ws + W_SVC + k];
                int h = WalkCost(ML, WS, WB, b, ws, wb, ref sv, from, c, pts, true, out _, out int kk);
                if (kk < 0) continue;
                hp += h; hp2 += (double)h * h; hops += kk; n++;
            }
            if (n == 0) e.reachable = 0;
            else
            {
                e.reachable = 1; e.hp = hp / n;
                double v = hp2 / n - (hp / n) * (hp / n);
                e.hpVar = v > 0.0 ? v : 0.0;
            }
            if (pts >= 0 && pts < 0x100000)
            {
                ulong hb = (ulong)BitConverter.DoubleToInt64Bits(e.hp), vb = (ulong)BitConverter.DoubleToInt64Bits(e.hpVar);
                WS[mb] = key + 1; WS[mb + 1] = e.reachable;
                WS[mb + 2] = (int)(uint)(hb & 0xFFFFFFFFUL); WS[mb + 3] = (int)(uint)(hb >> 32);
                WS[mb + 4] = (int)(uint)(vb & 0xFFFFFFFFUL); WS[mb + 5] = (int)(uint)(vb >> 32);
            }
            return e;
        }

        /// <summary>StormNavView.SearchTarget。</summary>
        public static int SearchTarget(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref SvSt sv, int at)
        {
            if (sv.boss >= 0) return sv.boss;
            int n = ML[b + MLI.NodeCount];
            int best = -1; double bestV = 0;
            for (int v = 0; v < n; v++)
            {
                int hv = Hd(WB, wb, at, v);
                if (v == at || hv == Inf) continue;
                int mass = FreeMapGpu.Bit(sv.candMask, v) ? 1 : 0;
                int deg = FreeMapGpu.Deg(ML, b, v);
                for (int k = 0; k < deg; k++) if (FreeMapGpu.Bit(sv.candMask, FreeMapGpu.Adj(ML, b, v, k))) mass++;
                if (mass == 0) continue;
                double val = mass / (1.0 + hv);
                if (val > bestV + 1e-12) { bestV = val; best = v; }
            }
            return best;
        }

        /// <summary>StormNavView.StormStep (嵐を見込んだ次の 1 歩)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int StormStep(ArrayView<int> ML, ArrayView<int> WS, ArrayView<double> WD, ArrayView<byte> WB, int b, int ws, int wd, int wb, ref SvSt sv, int at, int target)
        {
            if (at == target) return at;
            int n = ML[b + MLI.NodeCount];
            for (int i = 0; i < n; i++)
            {
                WD[wd + D_COST + i] = double.PositiveInfinity; WS[ws + W_FST + i] = -1; WS[ws + W_DONE + i] = 0;
            }
            WD[wd + D_COST + at] = 0; WS[ws + W_HOP + at] = 0; WS[ws + W_PTS + at] = sv.points;
            while (true)
            {
                int u = -1;
                for (int i = 0; i < n; i++)
                {
                    if (WS[ws + W_DONE + i] != 0 || double.IsPositiveInfinity(WD[wd + D_COST + i])) continue;
                    if (u < 0) { u = i; continue; }
                    double ci = WD[wd + D_COST + i], cu = WD[wd + D_COST + u];
                    if (ci < cu - 1e-9 || (Math.Abs(ci - cu) <= 1e-9 && (WS[ws + W_HOP + i] < WS[ws + W_HOP + u] || (WS[ws + W_HOP + i] == WS[ws + W_HOP + u] && i < u)))) u = i;
                }
                if (u < 0 || u == target) break;
                WS[ws + W_DONE + u] = 1;
                if (u != at && u == sv.boss) continue;
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (WS[ws + W_DONE + v] != 0) continue;
                    if (v == sv.boss && v != target) continue;
                    int p = WS[ws + W_PTS + u];
                    double c = WD[wd + D_COST + u] + StepSupplyS(ref sv, WS, ws, v, p) + (double)StepHpS(ref sv, WS, ws, v, p) / FreeMapParams.HpPerSupply;
                    int hv = WS[ws + W_HOP + u] + 1;
                    double cv = WD[wd + D_COST + v];
                    if (c < cv - 1e-9 || (Math.Abs(c - cv) <= 1e-9 && hv < WS[ws + W_HOP + v]))
                    {
                        WD[wd + D_COST + v] = c; WS[ws + W_HOP + v] = hv; WS[ws + W_PTS + v] = p + StepPointsS(ref sv, WS, ws, v, p);
                        WS[ws + W_FST + v] = u == at ? v : WS[ws + W_FST + u];
                    }
                }
            }
            int f = WS[ws + W_FST + target];
            return f >= 0 ? f : NextStep(ML, WB, b, wb, at, target);
        }

        // =====================================================================
        //  DeathProb / NormalCdf
        // =====================================================================

        // ── exp (倍々精度で計算して 1 回だけ丸める・ILGPU の Algorithms を使わず、 本物の Math.Exp = 最近接の丸めとほぼ同じ値にする) ──
        static void TwoSum(double a, double b, out double s, out double e) { s = a + b; double bb = s - a; e = (a - (s - bb)) + (b - bb); }
        static void Split(double a, out double hi, out double lo) { double t = 134217729.0 * a; hi = t - (t - a); lo = a - hi; }
        static void TwoProd(double a, double b, out double p, out double e)
        {
            p = a * b; Split(a, out double ah, out double al); Split(b, out double bh, out double bl);
            e = ((ah * bh - p) + ah * bl + al * bh) + al * bl;
        }
        static void DdMul(double ah, double al, double bh, double bl, out double h, out double l)
        {
            TwoProd(ah, bh, out double p, out double e); e += ah * bl + al * bh; TwoSum(p, e, out h, out l);
        }
        static void DdAdd(double ah, double al, double bh, double bl, out double h, out double l)
        {
            TwoSum(ah, bh, out double s, out double e); e += al + bl; TwoSum(s, e, out h, out l);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static double ExpD(double x)
        {
            if (x < -700.0) return 0.0;
            if (x == 0.0) return 1.0;
            const double InvLn2 = 1.44269504088896340736;
            const double Ln2H = 0.6931471805599453094, Ln2L = 2.319046813846299558e-17;
            double kf = Math.Floor(x * InvLn2 + 0.5); int k = (int)kf;
            double r = (x - kf * Ln2H) - kf * Ln2L;
            // |r| <= ln(2)/2 = 0.3466: 13 次 Horner (|r|^14 / 14! < 4e-18・2 乗なし・最大 1 ULP)
            double p = 1.0 + r * (1.0 + r * (0.5 + r * (0.16666666666666666 + r * (0.041666666666666664 + r * (0.008333333333333333 + r * (0.001388888888888889 + r * (0.0001984126984126984 + r * (2.48015873015873e-5 + r * (2.7557319223985893e-6 + r * (2.755731922398589e-7 + r * (2.505210838544172e-8 + r * (2.08767569878681e-9 + r * 1.6059043836821613e-10))))))))))));
            return p * Interop.IntAsFloat(((ulong)(k + 1023)) << 52);
        }

        public static double NormalCdf(double x)
        {
            double ax = Math.Abs(x);
            if (ax >= 8.63) return x >= 0 ? 1.0 : 0.0;   // z >= 6.102 → exp(-z^2) < 6.9e-17 → erf == 1.0 (FP64 厳密一致)
            double z = ax / 1.4142135623730951;
            double t = 1.0 / (1.0 + 0.3275911 * z);
            double erf = 1.0 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * ExpD(-z * z);
            return x >= 0 ? 0.5 * (1.0 + erf) : 0.5 * (1.0 - erf);
        }

        public static double DeathProb(double hp, double need, double var_)
        {
            if (need <= 0) return hp <= 0 ? 1.0 : 0.0;
            if (var_ <= 1e-12) return hp <= need ? 1.0 : 0.0;
            return NormalCdf((need - hp) / Math.Sqrt(var_));
        }

        // =====================================================================
        //  StormCostCtx (判断ごとの値)
        // =====================================================================
        public struct StormCtx
        {
            public float maxHp, wHp, stormMul, addN, addE; public double bossLose, esc; public int bounds;
        }

        public static void MakeCtx(ArrayView<int> NE, ArrayView<float> NF, int e, ref NavSt ns, ref RunSt rs, int layer, out StormCtx c)
        {
            c = default;
            c.maxHp = Max(1f, (float)rs.pmax);
            c.wHp = NF[F_HpPer10 + layer] * 10f * NF[F_StormHpMul] * (layer == D6Layer ? NF[F_D6Mul] : 1f);
            float hit = (float)(FreeMapParams.StormEnemyAttack > ns.floorHit ? FreeMapParams.StormEnemyAttack : ns.floorHit);
            c.stormMul = 1f + FreeMapParams.StormEnemyAttack / hit;
            c.bossLose = NE[e + E_HasB] != 0 ? Wd(NE, e + E_BLose) : 0.01;
            c.esc = ns.esc;
            c.addN = (float)(FreeMapParams.StormEnemyAttack * ns.fturnsN / c.maxHp);
            c.addE = (float)(FreeMapParams.StormEnemyAttack * ns.fturnsE / c.maxHp);
            c.bounds = (c.wHp >= 0f && c.bossLose >= 0.0 && c.stormMul >= 1f && c.addN >= 0f && c.addE >= 0f) ? 1 : 0;
        }

        static float DeathRisk(double lose, float hp)
        {
            float hp0 = Max(0.05f, hp);
            return (float)lose * Fc.DeathCost * Clamp(0.8f / hp0, 0.5f, 4f);
        }

        public static float ExitCost(ref StormCtx c, Est e, ref MacroSim s)
        {
            float frac = e.reachable != 0 ? (float)e.hp / c.maxHp : 0f;
            if (frac <= 0f) return 0f;
            float cost = c.wHp * frac + DeathRisk(c.bossLose, s.hp - frac) - DeathRisk(c.bossLose, s.hp);
            cost += (float)DeathProb(s.hp, frac, s.var_ + e.hpVar / ((double)c.maxHp * c.maxHp)) * Fc.DeathCost;
            return cost;
        }

        public static double ExpectedArrivalPoints(int type, int revealed, double esc, double eliteRelic, double normalRelic, double unkW)
        {
            double escP = esc * (double)FreeMapParams.InstabilityEscalation;
            double relic = (double)FreeMapParams.InstabilityTake;
            if (revealed == 0) return unkW * (FreeMapParams.InstabilityWin + escP + normalRelic * relic);
            int bp = 0;
            if (type == (int)TileType.Treasure) bp = FreeMapParams.InstabilityTake; else if (type == (int)TileType.EliteBattle) bp = FreeMapParams.InstabilityKill; else if (type == (int)TileType.Battle) bp = FreeMapParams.InstabilityWin;
            double basePts = (double)bp;
            if (type == (int)TileType.EliteBattle) return basePts + escP + eliteRelic * relic;
            if (type == (int)TileType.Battle) return basePts + escP + normalRelic * relic;
            return basePts;
        }

        /// <summary>定数 (コンパイル時)。</summary>
        public static class Fc { public const float DeathCost = 3f; }

        // =====================================================================
        //  戦闘の見込み (FightLook)
        // =====================================================================
        public struct Look { public double mean, lose, sd; }

        /// <summary>FightLookOf (点 i)。 revealed = 種別が見えている・encRev = 戦闘名が見えている。</summary>
        public static Look LookOf(ArrayView<int> ML, ArrayView<int> NE, int b, int e, ref RunSt rs, int i)
        {
            Look l = default;
            bool revealed = FreeMapGpu.Bit(rs.map.rev0, i);
            int type = FreeMapGpu.NodeType(ML, b, i);
            int kb;
            bool keyed = false;
            if (!revealed) kb = E_KindN;
            else
            {
                if (type != (int)TileType.Battle && type != (int)TileType.EliteBattle) return l;
                kb = type == (int)TileType.Battle ? E_KindN : E_KindE;
                if (FreeMapGpu.Bit(rs.map.scoutedMask, i)) { int nb = e + E_Node + i * E_NodeStride; keyed = NE[nb] != 0; }
            }
            if (keyed)
            {
                int nb = e + E_Node + i * E_NodeStride;
                l.mean = Wd(NE, nb + 1); l.lose = Wd(NE, nb + 3); l.sd = Wd(NE, nb + 5);
                return l;
            }
            if (NE[e + kb] != 0) { l.mean = Wd(NE, e + kb + 1); l.lose = Wd(NE, e + kb + 3); }
            else { l.mean = 0.05; l.lose = 0.01; }
            l.sd = NE[e + kb + 5] != 0 ? Wd(NE, e + kb + 6) : 0.0;
            return l;
        }

        // =====================================================================
        //  MacroGain / MacroFight
        // =====================================================================
        static float MacroFight(ref Look fl, float wHp, float wGold, float bonus, ref MacroSim s, bool noReward, bool elite)
        {
            double mean = fl.mean, lose = fl.lose;
            if (s.stormMul > 0f) { mean *= s.stormMul; double t = lose * s.stormMul; lose = 1.0 < t ? 1.0 : t; }
            if (s.stormAdd > 0f)
            {
                double m0 = mean; mean += s.stormAdd;
                double t = lose * mean / (m0 > 1e-6 ? m0 : 1e-6);
                lose = 1.0 < t ? 1.0 : t;
            }
            float gold = noReward ? 0f : elite ? 20f : 10f;
            float hp0 = Max(0.05f, s.hp);
            float death = (float)lose * Fc.DeathCost * Clamp(0.8f / hp0, 0.5f, 4f);
            if (s.hpTail != 0 || s.trackVar != 0)
            {
                double sd = fl.sd;
                if (s.hpTail != 0)
                {
                    double dp = DeathProb(s.hp, mean, sd * sd + s.var_);
                    death = Max(death, (float)(lose > dp ? lose : dp) * Fc.DeathCost);
                }
                if (s.trackVar != 0) s.var_ += (float)(sd * sd);
            }
            s.hp = Max(0f, s.hp - (float)mean);
            s.coins += gold;
            return gold * wGold + bonus - wHp * (float)mean - death;
        }

        static float VaneWin(int vane, float wGold, float w, ref MacroSim s)
        {
            if ((s.stormMul <= 0f && s.stormAdd <= 0f) || vane == 0) return 0f;
            float g = 8 * w;
            s.coins += g;
            s.pts = Max(0f, s.pts - 3 * w);
            return g * wGold;
        }

        public static float MacroGain(ArrayView<float> NF, ref NavSt ns, ref RunSt rs, int type, bool revealed, int layer, ref MacroSim s, ref Look fl)
            => MacroGain(NF, ns.vane, ns.toilDown, ns.weaponMats, type, revealed, layer, ref s, ref fl);

        public static float MacroGain(ArrayView<float> NF, int vane, int toilDown, int weaponMats, int type, bool revealed, int layer, ref MacroSim s, ref Look fl)
        {
            float wHp = NF[F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[F_D6Mul] : 1f);
            float wItem = NF[F_Item + layer];
            float snow = NF[F_Snow];
            if (snow > 0f)
            {
                int remFloors = 4 - layer > 0 ? 4 - layer : 0;
                float snowMul = 1f + 0.18f * remFloors * snow;
                wItem *= snowMul;
                if (layer <= 2 && s.hp >= 0.55f) wHp *= Clamp(1f - 0.30f * snow, 0.45f, 1f);
            }
            float wGold = wItem / NF[F_Price + layer] * NF[F_GoldDisc];
            if (!revealed)
            {
                float f = MacroFight(ref fl, wHp, wGold, snow > 0f ? 0.12f * wItem * snow : 0f, ref s, false, false) * NF[F_UnkW];
                return f + VaneWin(vane, wGold, NF[F_UnkW], ref s);
            }
            switch (type)
            {
                case (int)TileType.Battle:
                {
                    bool noReward = s.toil > 0;
                    if (noReward) s.toil = (s.toil > 0 && toilDown != 0) ? s.toil - 1 : s.toil;
                    float bSnow = (!noReward && snow > 0f) ? 0.18f * wItem * snow : 0f;
                    float f = MacroFight(ref fl, wHp, wGold, bSnow, ref s, noReward, false);
                    return f + VaneWin(vane, wGold, 1f, ref s);
                }
                case (int)TileType.EliteBattle:
                {
                    float eSnow = snow > 0f ? 0.25f * wItem * snow : 0f;
                    float f = MacroFight(ref fl, wHp, wGold, NF[F_EliteDrop] * wItem + eSnow, ref s, false, true);
                    return f + VaneWin(vane, wGold, 1f, ref s);
                }
                case (int)TileType.Rest:
                {
                    float healed = Min(0.3f, 1f - s.hp);
                    s.hp += healed;
                    float upgSnow = (snow > 0f && s.hp >= 0.80f && weaponMats >= 1) ? 0.25f * wItem * snow : 0f;
                    return wHp * healed + 0.02f + upgSnow;
                }
                case (int)TileType.Shop:
                {
                    float need = Max(0f, s.cap - s.supply);
                    float afford = Min(need, (float)Math.Floor((double)(s.coins / FreeMapParams.ProvisionPrice)));
                    s.supply += afford; s.coins -= afford * FreeMapParams.ProvisionPrice;
                    float price = Max(1f, NF[F_Price + layer]);
                    float items = s.coins / price;
                    float g = items * wItem - s.coins * wGold;
                    s.coins = 0f;
                    return g;
                }
                case (int)TileType.Treasure:
                    return wItem * (NF[F_TreasRate] + 0.5f * (1f - NF[F_TreasRate]));
                case (int)TileType.Trap: return -0.05f;
                case (int)TileType.Exchange: return 0.05f;
                case (int)TileType.Event: return 0.02f;
                case (int)TileType.SupplyDepot: return 0.02f;
                default: return 0f;
            }
        }

        // =====================================================================
        //  MacroSim の出し入れ (WS)
        // =====================================================================
        static void SaveSim(ArrayView<int> WS, int o, ref MacroSim s)
        {
            WS[o] = FI(s.hp); WS[o + 1] = FI(s.coins); WS[o + 2] = FI(s.supply); WS[o + 3] = FI(s.cap);
            WS[o + 4] = s.toil; WS[o + 5] = FI(s.pts); WS[o + 6] = FI(s.stormMul); WS[o + 7] = FI(s.stormAdd);
            WS[o + 8] = s.hpTail; WS[o + 9] = s.trackVar; WS[o + 10] = FI(s.var_);
        }

        static MacroSim LoadSim(ArrayView<int> WS, int o)
        {
            MacroSim s = default;
            s.hp = IF(WS[o]); s.coins = IF(WS[o + 1]); s.supply = IF(WS[o + 2]); s.cap = IF(WS[o + 3]);
            s.toil = WS[o + 4]; s.pts = IF(WS[o + 5]); s.stormMul = IF(WS[o + 6]); s.stormAdd = IF(WS[o + 7]);
            s.hpTail = WS[o + 8]; s.trackVar = WS[o + 9]; s.var_ = IF(WS[o + 10]);
            return s;
        }

        static float WalkSteps(ref RunSt rs, float reserve, float hpFrac)
        {
            // 呼ばれる側で int にする
            return 0f;
        }

        static int WalkStepsI(ref RunSt rs, float reserve, float hpFrac)
        {
            if (rs.pmax <= 0) return 0;
            float hp = hpFrac >= 0f ? hpFrac * rs.pmax : rs.php;
            int fl = (int)Math.Floor((double)((hp - reserve) / FreeMapParams.HpPerSupply));
            return fl > 0 ? fl : 0;
        }

        static float Carry(float supply, int exitSteps, float carryW, int freeSupply, int provisionCap)
            => exitSteps == Inf ? 0f : carryW * Clamp(supply - freeSupply - exitSteps * FreeMapParams.MoveSupply, 0f, (float)provisionCap);

        // =====================================================================
        //  MacroTarget
        // =====================================================================
        public static int MacroTarget(ArrayView<int> ML, ArrayView<int> NE, ArrayView<float> NF, ArrayView<int> WS, ArrayView<double> WD, ArrayView<byte> WB,
            int b, int e, int ws, int wd, int wb, ref RunSt rs, ref NavSt ns, ref SvSt sv, int at, out float bestOut)
        {
            int n = ML[b + MLI.NodeCount], start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
            int layer = ns.ord < 0 ? 0 : ns.ord > 5 ? 5 : ns.ord;
            bool useSv = sv.active != 0;
            bestOut = 0f;
            // 候補 (歩数の小さい順・同点は添字の小さい方・10 点)
            int nc = 0;
            int excl = useSv ? sv.boss : goal;
            for (int k = 0; k < MacroCandidates; k++)
            {
                int bi = -1, bh = Inf;
                for (int i = 0; i < n; i++)
                {
                    if (i == at || i == excl || i == start) continue;
                    if (FreeMapGpu.Bit(ns.act, i)) continue;
                    int h = Hd(WB, wb, at, i);
                    if (h == Inf) continue;
                    bool taken = false;
                    for (int q = 0; q < nc; q++) if (WS[ws + W_CAND + q] == i) { taken = true; break; }
                    if (taken) continue;
                    if (h < bh) { bh = h; bi = i; }
                }
                if (bi < 0) break;
                WS[ws + W_CAND + nc] = bi; nc++;
            }
            if (nc == 0) return -1;
            if (nc == MacroCandidates && ns.lastTarget >= 0 && ns.lastTarget < n
                && ns.lastTarget != at && ns.lastTarget != excl && ns.lastTarget != start
                && !FreeMapGpu.Bit(ns.act, ns.lastTarget) && Hd(WB, wb, at, ns.lastTarget) != Inf)
            {
                bool hasLast = false;
                for (int q = 0; q < nc; q++) if (WS[ws + W_CAND + q] == ns.lastTarget) { hasLast = true; break; }
                if (!hasLast) WS[ws + W_CAND + (MacroCandidates - 1)] = ns.lastTarget;
            }

            int hpD = rs.pmax > 0 ? 0 : 0;
            var start0 = new MacroSim
            {
                hp = rs.pmax > 0 ? (float)rs.php / rs.pmax : 1f,
                coins = rs.coins,
                supply = rs.provision + rs.map.freeMovesLeft * FreeMapParams.MoveSupply,
                cap = rs.provisionCap,
                toil = ns.toil0,
                pts = useSv ? (float)sv.points : 0f,
            };
            StormCtx ctx = default;
            float exit0 = 0f;
            if (useSv)
            {
                MakeCtx(NE, NF, e, ref ns, ref rs, layer, out ctx);
                start0.hpTail = 1; start0.trackVar = 1;
                Est e0 = ExitEst(ML, WS, WB, b, ws, wb, ref sv, at, RoundToInt(start0.pts));
                exit0 = ExitCost(ref ctx, e0, ref start0);
            }
            WS[ws + W_TMP] = FI(exit0);
            // 補給できる店
            int nShops = 0;
            for (int i = 0; i < n; i++)
            {
                if (FreeMapGpu.Bit(ns.act, i) || !FreeMapGpu.Bit(rs.map.rev0, i)) continue;
                if (FreeMapGpu.NodeType(ML, b, i) != (int)TileType.Shop) continue;
                if (nShops < 24) { WS[ws + W_SHOPS + nShops] = i; nShops++; } else rs.runOver = 8;
            }
            float reserve = rs.pmax * (LayerHasBoss(ML, b, goal) ? 0.75f : 0.25f);
            for (int i = 0; i < nc; i++)
            {
                int c = WS[ws + W_CAND + i];
                Look lk = LookOf(ML, NE, b, e, ref rs, c);
                WD[wd + D_LOOK + i * 3] = lk.mean; WD[wd + D_LOOK + i * 3 + 1] = lk.lose; WD[wd + D_LOOK + i * 3 + 2] = lk.sd;
                WS[ws + W_USED + i] = 0;
            }
            for (int k = 0; k < nShops; k++)
            {
                int ci = -1;
                for (int i = 0; i < nc; i++) if (WS[ws + W_CAND + i] == WS[ws + W_SHOPS + k]) { ci = i; break; }
                WS[ws + W_SHOPCI + k] = ci;
            }
            int nextLayer = layer + 1;
            float carryW = nextLayer < 6 && rs.pmax > 0
                ? NF[F_HpPer10 + nextLayer] * NF[F_Ten] * NF[F_Five] / (FreeMapParams.MoveSupply * (float)rs.pmax) : 0f;
            int freeSupply = rs.map.freeMovesLeft * FreeMapParams.MoveSupply;
            float carry0 = Carry(start0.supply, useSv ? WS[ws + W_EXH + at] : Hd(WB, wb, goal, at), carryW, freeSupply, rs.provisionCap);

            // 枝刈りの上限
            float snowB = NF[F_Snow];
            float wHpB = NF[F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[F_D6Mul] : 1f);
            if (snowB > 0f && layer <= 2) wHpB *= Clamp(1f - 0.30f * snowB, 0.45f, 1f);
            float wItemB = NF[F_Item + layer] * (snowB > 0f ? 1f + 0.18f * (4 - layer > 0 ? 4 - layer : 0) * snowB : 1f);
            float wGoldB = wItemB / NF[F_Price + layer] * NF[F_GoldDisc];
            float vaneB = ns.vane != 0 ? Max(0f, 8f) * wGoldB : 0f;
            bool canPrune = wHpB >= 0f && wGoldB >= 0f && (!useSv || ctx.bounds != 0) && ns.noPrune == 0;
            float shopCoef = Max(0f, wItemB / Max(1f, NF[F_Price + layer]) - wGoldB);
            float deathMulB = Clamp(0.8f / Max(0.05f, Max(1f, start0.hp)), 0.5f, 4f);
            for (int i = 0; i < nc && canPrune; i++)
            {
                int c = WS[ws + W_CAND + i];
                bool rev = FreeMapGpu.Bit(rs.map.rev0, c);
                int ty = FreeMapGpu.NodeType(ML, b, c);
                WS[ws + W_ISSHOP + i] = 0;
                WS[ws + W_UB + i] = 0;
                bool fight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                if (fight)
                {
                    double lmean = WD[wd + D_LOOK + i * 3], llose = WD[wd + D_LOOK + i * 3 + 1];
                    if (!(lmean >= 0.0 && llose >= 0.0)) { canPrune = false; break; }
                    bool elite = rev && ty == (int)TileType.EliteBattle;
                    float w = rev ? 1f : NF[F_UnkW];
                    double lose = llose;
                    float deathMin = lose <= 1.0 && (!useSv || lmean >= 1e-6) ? (float)lose * Fc.DeathCost * deathMulB : 0f;
                    float snowAddB = snowB > 0f ? (elite ? 0.25f : 0.18f) * wItemB * snowB : 0f;
                    float ub = ((elite ? 20f : 10f) * wGoldB + (elite ? NF[F_EliteDrop] * wItemB : 0f) + snowAddB - wHpB * (float)lmean - deathMin) * w + vaneB * w - NF[F_StepCost];
                    WS[ws + W_UB + i] = FI(ub);
                    continue;
                }
                float u = 0f;
                switch (ty)
                {
                    case (int)TileType.Rest: u = (NF[F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[F_D6Mul] : 1f)) * 0.3f + 0.02f + (snowB > 0f ? 0.25f * wItemB * snowB : 0f); break;
                    case (int)TileType.Shop: WS[ws + W_ISSHOP + i] = 1; break;
                    case (int)TileType.Treasure: u = wItemB * (NF[F_TreasRate] + 0.5f * (1f - NF[F_TreasRate])); break;
                    case (int)TileType.Exchange: u = 0.05f; break;
                    case (int)TileType.Event: case (int)TileType.SupplyDepot: u = 0.02f; break;
                }
                WS[ws + W_UB + i] = FI(u);
            }
            WS[ws + W_TMP + 1] = FI(carry0);
            float goldPerStepB = 20f + (vaneB > 0f ? Max(0f, 8f) : 0f);
            float tailB = (useSv ? exit0 : 0f) + Max(0f, carryW * Max(0f, (float)rs.provisionCap)) - carry0 + 1e-3f;

            // ── 探索 (Search の展開) ──
            float best = 0f; int bestFirst = -1;
            int d = 0;
            WS[ws + W_I + 0] = 0; WS[ws + W_FROM + 0] = at; WS[ws + W_ACC + 0] = FI(0f); WS[ws + W_FIRST + 0] = -1;
            SaveSim(WS, ws + W_ST, ref start0);
            int guardIter = 0;
            while (d >= 0)
            {
                if (++guardIter > 4000000) { rs.runOver = 9; break; }
                int i = WS[ws + W_I + d];
                if (i >= nc)
                {
                    d--;
                    if (d >= 0) WS[ws + W_USED + (WS[ws + W_I + d] - 1)] = 0;   // 親が i を使ったと印した分を戻す
                    continue;
                }
                WS[ws + W_I + d] = i + 1;
                if (WS[ws + W_USED + i] != 0) continue;
                MacroSim s = LoadSim(WS, ws + W_ST + d * 12);
                float acc = IF(WS[ws + W_ACC + d]);
                int from = WS[ws + W_FROM + d], first = WS[ws + W_FIRST + d];
                if (canPrune && d == MacroDepth - 1 && acc + (WS[ws + W_ISSHOP + i] != 0 ? shopCoef * s.coins : IF(WS[ws + W_UB + i])) + tailB <= best + 1e-6f) continue;
                int c = WS[ws + W_CAND + i];
                int steps = Hd(WB, wb, from, c);
                if (steps == Inf) continue;
                MacroSim ns2 = s;
                int moveCost = SupplyOnPath(ML, WB, b, wb, ref sv, from, c, steps);
                if (moveCost == Inf) continue;
                ns2.supply -= moveCost;
                int toGoalC = useSv ? WS[ws + W_EXH + c] : Hd(WB, wb, goal, c);
                if (toGoalC == Inf) continue;
                if (ns2.supply < 0)
                {
                    ns2.hp -= -ns2.supply * FreeMapParams.HpPerSupply / Max(1f, (float)rs.pmax);
                    ns2.supply = 0;
                    if (WalkStepsI(ref rs, reserve, ns2.hp) <= 0 && ns2.hp * rs.pmax < reserve) continue;
                }
                float stormWalk = 0f;
                bool crev = FreeMapGpu.Bit(rs.map.rev0, c);
                int cty = FreeMapGpu.NodeType(ML, b, c);
                if (useSv)
                {
                    if (!StormWalkG(ML, WS, WB, b, ws, wb, ref sv, ref ctx, from, c, crev, cty, ref ns2, out stormWalk)) continue;
                }
                Look fl = default;
                fl.mean = WD[wd + D_LOOK + i * 3]; fl.lose = WD[wd + D_LOOK + i * 3 + 1]; fl.sd = WD[wd + D_LOOK + i * 3 + 2];
                float gain = MacroGain(NF, ref ns, ref rs, cty, crev, layer, ref ns2, ref fl) - steps * NF[F_StepCost] - stormWalk;
                if (useSv)
                {
                    StormArriveG(NF, ref ctx, cty, crev, ref ns2);
                }
                Est ex = default;
                if (useSv) ex = ExitEst(ML, WS, WB, b, ws, wb, ref sv, c, RoundToInt(ns2.pts));
                float exitHpFrac = useSv && ex.reachable != 0 ? (float)ex.hp / ctx.maxHp : 0f;
                float exitHpLeft = useSv ? ns2.hp - exitHpFrac : ns2.hp;
                int baseStormHp = StormHpAt(sv.floor);
                int exitSandExtra = (sv.sandActive != 0 && useSv && exitHpFrac > 0f)
                    ? FX.Ceil(FX.Div(FX.Mul(exitHpFrac, (float)rs.pmax), (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                    : 0;
                bool ok = exitHpLeft > 0f && ns2.supply + WalkStepsI(ref rs, reserve, exitHpLeft) >= toGoalC * FreeMapParams.MoveSupply + exitSandExtra + 1;
                if (!ok && ns2.coins >= FreeMapParams.ProvisionPrice)
                {
                    for (int k = 0; k < nShops; k++)
                    {
                        int sh = WS[ws + W_SHOPS + k];
                        if (sh == c) continue;
                        int ci = WS[ws + W_SHOPCI + k];
                        if (ci >= 0 && WS[ws + W_USED + ci] != 0) continue;
                        int dsh = Hd(WB, wb, c, sh);
                        int shCost = dsh != Inf ? SupplyOnPath(ML, WB, b, wb, ref sv, c, sh, dsh) : Inf;
                        if (shCost != Inf && ns2.supply >= shCost) { ok = true; break; }
                    }
                }
                if (!ok) continue;
                float total = acc + gain;
                float score = (useSv ? total - (ExitCost(ref ctx, ex, ref ns2) - exit0) : total) + Carry(ns2.supply, toGoalC, carryW, freeSupply, rs.provisionCap) - carry0;
                int f = first < 0 ? c : first;
                float cmpScore = score + (f == ns.lastTarget && score > 0f ? 0.015f : 0f);
                if (cmpScore > best + 1e-6f) { best = cmpScore; bestFirst = f; }
                if (d + 1 < MacroDepth && ns2.hp > 0f)
                {
                    WS[ws + W_USED + i] = 1;
                    bool descend = true;
                    if (canPrune)
                    {
                        // BoundOf(MacroDepth - d - 1, ns2.coins)
                        int r = MacroDepth - d - 1;
                        int kk = 0;
                        float shopV = shopCoef * (ns2.coins + r * goldPerStepB);
                        for (int j = 0; j < nc; j++)
                        {
                            if (WS[ws + W_USED + j] != 0) continue;
                            float v = WS[ws + W_ISSHOP + j] != 0 ? shopV : IF(WS[ws + W_UB + j]);
                            if (!(v > 0f)) continue;
                            int p = kk < r ? kk++ : r;
                            if (p == r) { if (v <= IF(WS[ws + W_TOP + r - 1])) continue; p = r - 1; }
                            while (p > 0 && IF(WS[ws + W_TOP + p - 1]) < v) { WS[ws + W_TOP + p] = WS[ws + W_TOP + p - 1]; p--; }
                            WS[ws + W_TOP + p] = FI(v);
                        }
                        float sum = 0f;
                        for (int j = 0; j < kk; j++) sum += IF(WS[ws + W_TOP + j]);
                        descend = total + sum + tailB > best + 1e-6f;
                    }
                    if (descend)
                    {
                        d++;
                        WS[ws + W_I + d] = 0; WS[ws + W_FROM + d] = c; WS[ws + W_ACC + d] = FI(total); WS[ws + W_FIRST + d] = f;
                        SaveSim(WS, ws + W_ST + d * 12, ref ns2);
                    }
                    else WS[ws + W_USED + i] = 0;
                }
            }
            bestOut = best;
            return bestFirst;
        }


        /// <summary>StormCostCtx.Walk + MarkFight。 false = HP が尽きる。</summary>
        public static bool StormWalkG(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref SvSt sv, ref StormCtx ctx, int from, int c, bool crev, int cty, ref MacroSim ns2, out float loss)
        {
            int pp = RoundToInt(ns2.pts);
            int hpw = WalkCost(ML, WS, WB, b, ws, wb, ref sv, from, c, pp, c == sv.boss, out int pEnd, out _);
            int walkPts = pEnd - pp;
            ns2.pts += walkPts;
            bool inStorm = InStormAt(ref sv, WS, ws, c, RoundToInt(ns2.pts));
            ns2.stormMul = 0f; ns2.stormAdd = 0f;
            if (inStorm)
            {
                float add = !crev || cty == (int)TileType.Battle ? ctx.addN : cty == (int)TileType.EliteBattle ? ctx.addE : 0f;
                if (add > 0f) ns2.stormAdd = add; else ns2.stormMul = ctx.stormMul;
            }
            loss = 0f;
            if (hpw > 0)
            {
                float frac = hpw / ctx.maxHp;
                loss += (float)DeathProb(ns2.hp, frac, ns2.var_) * Fc.DeathCost;
                ns2.hp -= frac;
                loss += ctx.wHp * frac;
                return ns2.hp > 0f;
            }
            return true;
        }

        public static void StormArriveG(ArrayView<float> NF, ref StormCtx ctx, int cty, bool crev, ref MacroSim ns2)
        {
            ns2.stormMul = 0f; ns2.stormAdd = 0f;
            ns2.pts += (float)ExpectedArrivalPoints(cty, crev ? 1 : 0, ctx.esc, (double)NF[F_EliteDrop], (double)NF[F_NormalDrop], (double)NF[F_UnkW]);
        }

        public static bool LayerHasBoss(ArrayView<int> ML, int b, int goal)
        {
            int t = FreeMapGpu.NodeType(ML, b, goal);
            return t == (int)TileType.Boss || t == (int)TileType.Gate;
        }
    }
}
