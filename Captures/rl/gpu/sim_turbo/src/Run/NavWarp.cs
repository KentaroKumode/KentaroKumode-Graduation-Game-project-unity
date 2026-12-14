// 段取り 5 (S1 高速化): 1 層 = 1 ワープ (32 本) の航行カーネル。
// - 全点対歩数表 (sWB 2,500 B)・嵐マスク (sSmask)・出口歩数 (sExh)・候補/学習値・ExitEst 事前計算表を共有メモリへ配置。
// - BuildSv の嵐マスク/出口歩数・ExitEst 表・MacroTarget の深さ 0〜1 (最大 90 組の (i0, i1) 部分木) を 32 本で並列評価。
// - 深さ 2〜4 の探索はレジスタ完結 (グローバル WS 不使用・used は 10 bit マスク・BoundOf は上位 1〜3 個をレジスタ計算)。
// - 未完了層のみを詰めて起動し、1 回の起動を --launch (既定 0.1 秒) 以内に刻む。
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using ILGPU;
using ILGPU.Runtime;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public static class NavWarp
    {
        internal const int Lanes = 32;
        internal const int MacroDepth = 5, MacroCandidates = 10, D6Layer = 4;
        internal const int Inf = int.MaxValue;
        internal const int Chase = 2;
        internal const int Len1 = FreeMapParams.InstabilityPhase2At - FreeMapParams.InstabilityPhase1At;
        internal const int Len2 = FreeMapParams.InstabilityPhase3At - FreeMapParams.InstabilityPhase2At;
        internal const int Len3 = FreeMapParams.InstabilityPhase4At - FreeMapParams.InstabilityPhase3At;
        internal const int P4 = Len1 + Len2 + Len3;   // 35
        internal const int PreSlots = 24;             // 全ターン +1: t = -24..-1 (Phase 0 -> Phase 1 またぎ)
        internal const int ExitSlots = PreSlots + P4 + 1;   // 60 (t = -24..35)

        static int FI(float f) => (int)Interop.FloatAsInt(f);
        static float IF(int i) => Interop.IntAsFloat((uint)i);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int F2Ord(float f) { int b = (int)Interop.FloatAsInt(f); return b ^ ((b >> 31) & 0x7FFFFFFF); }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float Ord2F(int o) { int b = o ^ ((o >> 31) & 0x7FFFFFFF); return Interop.IntAsFloat((uint)b); }
        internal static float Max(float a, float b) => a > b ? a : b;
        internal static float Min(float a, float b) => a < b ? a : b;
        internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        internal static int RoundToInt(float f) => FX.RoundEven(f);
        internal static double Wd(ArrayView<int> a, int idx) => FreeMapGpu.ReadF64(a, idx);
        internal static double PosX(ArrayView<int> ML, int b, int i) => (double)FreeMapGpu.ReadF32(ML, b + MLI.O_PosX + i);
        internal static double PosY(ArrayView<int> ML, int b, int i) => (double)FreeMapGpu.ReadF32(ML, b + MLI.O_PosY + i);
        internal static double FinalRadAt(ArrayView<int> NE, int e, int i) => FreeMapGpu.ReadF64(NE, e + Nav.E_FinalRad + i * 2);
        internal static int Ring(ArrayView<int> NE, int e, int i) => (NE[e + Nav.E_Ring + (i >> 2)] >> ((i & 3) << 3)) & 0xFF;
        internal static bool InTerr(ArrayView<int> ML, int b, int i) => FreeMapGpu.Bit(FreeMapGpu.TerrMask(ML, b), i);
        internal static bool Revealed(ref RunSt rs, int i) => FreeMapGpu.Bit(rs.map.rev0, i);   // [F] rev0 = 開示 (操作ごとに knownMask を足す・MapManager.SyncFreeKnowledge)

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SHd(ArrayView<byte> sWB, int from, int to) { int v = sWB[from * 50 + to]; return v == 255 ? Inf : v; }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SExh(ArrayView<byte> sExh, int k) { int v = sExh[k]; return v == 255 ? Inf : v; }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SetExh(ArrayView<byte> sExh, int k, int v) => sExh[k] = (byte)(v == Inf ? 255 : v);

        internal static void RingAtS(ArrayView<int> ML, int b, int s, double c2x, double c2y, double bx, double by, double r3, out double cx, out double cy, out double r)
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool SInStormAt(ref SvSt sv, ArrayView<ulong> sSmask, int i, int pts)
        {
            if (i == sv.boss) return false;
            int t = pts - sv.phase1At;
            if (t < 0) return false;
            if (t >= P4) return true;
            return (sSmask[t] & (1UL << i)) != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SNextStep(ArrayView<int> ML, ArrayView<byte> sWB, int b, int u, int t)
        {
            if (u == t) return u;
            int best = u, bd = SHd(sWB, t, u);
            int deg = FreeMapGpu.Deg(ML, b, u);
            for (int k = 0; k < deg; k++)
            {
                int v = FreeMapGpu.Adj(ML, b, u, k);
                int dv = SHd(sWB, t, v);
                if (dv < bd) { bd = dv; best = v; }
            }
            return best;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SupplyOnPathS(ArrayView<int> ML, ArrayView<byte> sWB, int b, ref SvSt sv, int from, int to, int hopsFallback)
        {
            if (hopsFallback == Inf) return Inf;
            if (sv.sandActive == 0 || sv.sandStormMask == 0UL || from < 0 || to < 0)
                return hopsFallback * FreeMapParams.MoveSupply;
            int cost = 0, cur = from;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = SNextStep(ML, sWB, b, cur, to);
                if (nx == cur) return Inf;
                cost += FreeMapParams.MoveSupply + (((sv.sandStormMask >> nx) & 1UL) != 0 ? FreeMapParams.StormSandSupply : 0);
                cur = nx;
            }
            return cur == to ? cost : Inf;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SupplyOnPathCand(ArrayView<byte> sNext, ref SvSt sv, int from, int ci, int to, int hopsFallback)
        {
            if (hopsFallback == Inf) return Inf;
            if (sv.sandActive == 0 || sv.sandStormMask == 0UL || from < 0 || to < 0)
                return hopsFallback * FreeMapParams.MoveSupply;
            int cost = 0, cur = from, nextBase = ci * 50;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = sNext[nextBase + cur];
                if (nx == cur) return Inf;
                cost += FreeMapParams.MoveSupply + (((sv.sandStormMask >> nx) & 1UL) != 0 ? FreeMapParams.StormSandSupply : 0);
                cur = nx;
            }
            return cur == to ? cost : Inf;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsStillValidTargetS(ArrayView<int> ML, ArrayView<byte> sWB, int b, ref NavSt ns, ref SvSt sv, int at, int goal, int t)
        {
            int n = ML[b + MLI.NodeCount];
            if (t < 0 || t == at || t >= n || SHd(sWB, at, t) == Inf) return false;
            if (t == goal || (sv.active != 0 && t == sv.boss)) return true;
            return !FreeMapGpu.Bit(ns.act, t);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SWalkCost(ArrayView<int> ML, ArrayView<ulong> sSmask, ArrayView<byte> sWB, int b, int boss, int phase1At, int stepHp, int snow, int from, int to, int pts, bool exemptLast, out int ptsEnd, out int hops)
        {
            int cur = from, p = pts, hp = 0; hops = 0;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = SNextStep(ML, sWB, b, cur, to);
                if (nx == cur) { hops = -1; break; }
                bool inS = nx != boss && p >= phase1At && ((p - phase1At) >= P4 || (sSmask[p - phase1At] & (1UL << nx)) != 0);
                if (!(exemptLast && nx == to) && inS) hp += stepHp;
                p += FreeMapParams.InstabilityWalk * (snow != 0 && inS ? FreeMapParams.StormSnowTurns : 1);
                cur = nx; hops++;
            }
            ptsEnd = p;
            return hp;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Nav.Est SExitEstDirect(ArrayView<int> ML, ArrayView<ulong> sSmask, ArrayView<byte> sSvc, ArrayView<byte> sWB, int b, int boss, int nCand, int phase1At, int stepHp, int snow, int from, int pts)
        {
            Nav.Est e = default;
            double hp = 0, hp2 = 0; int n = 0;
            for (int k = 0; k < nCand; k++)
            {
                int c = sSvc[k];
                int h = SWalkCost(ML, sSmask, sWB, b, boss, phase1At, stepHp, snow, from, c, pts, true, out _, out int kk);
                if (kk < 0) continue;
                hp += h; hp2 += (double)h * h; n++;
            }
            if (n > 0)
            {
                e.reachable = 1; e.hp = hp / n;
                double v = hp2 / n - e.hp * e.hp;
                e.hpVar = v > 0.0 ? v : 0.0;
            }
            return e;
        }

        static bool SStormWalk(ArrayView<int> ML, ArrayView<ulong> sSmask, ArrayView<byte> sWB, int b, ref SvSt sv, ref Nav.StormCtx ctx, int from, int c, bool crev, int cty, ref MacroSim ns2, out float loss)
        {
            int pp = RoundToInt(ns2.pts);
            int hpw = SWalkCost(ML, sSmask, sWB, b, sv.boss, sv.phase1At, sv.stepHp, sv.snow, from, c, pp, c == sv.boss, out int pEnd, out _);
            ns2.pts += pEnd - pp;
            bool inStorm = SInStormAt(ref sv, sSmask, c, RoundToInt(ns2.pts));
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
                loss += (float)Nav.DeathProb(ns2.hp, frac, ns2.var_) * Nav.Fc.DeathCost;
                ns2.hp -= frac;
                loss += ctx.wHp * frac;
                return ns2.hp > 0f;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool SStormWalkFast(ArrayView<byte> sNext, ArrayView<ulong> sSmask, ArrayView<byte> sWB, ref SvSt sv, ref Nav.StormCtx ctx, int from, int ci, int c, bool crev, int cty, ref MacroSim ns2, out float loss)
        {
            int pp = RoundToInt(ns2.pts);
            int cur = from, p = pp, hpw = 0;
            int boss = sv.boss, phase1At = sv.phase1At, stepHp = sv.stepHp, snow = sv.snow;
            bool exemptLast = c == boss;
            int nextBase = ci * 50;
            for (int guard = 0; guard < 200 && cur != c; guard++)
            {
                int nx = sNext[nextBase + cur];
                if (nx == cur) break;
                bool inS = nx != boss && p >= phase1At && ((p - phase1At) >= P4 || (sSmask[p - phase1At] & (1UL << nx)) != 0);
                if (!(exemptLast && nx == c) && inS) hpw += stepHp;
                p += FreeMapParams.InstabilityWalk * (snow != 0 && inS ? FreeMapParams.StormSnowTurns : 1);
                cur = nx;
            }
            ns2.pts += p - pp;
            bool inStorm = SInStormAt(ref sv, sSmask, c, RoundToInt(ns2.pts));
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
                loss += (float)Nav.DeathProb(ns2.hp, frac, ns2.var_) * Nav.Fc.DeathCost;
                ns2.hp -= frac;
                loss += ctx.wHp * frac;
                return ns2.hp > 0f;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int WalkStepsI(int pmax, int php, float reserve, float hpFrac)
        {
            if (pmax <= 0) return 0;
            float hp = hpFrac >= 0f ? hpFrac * pmax : php;
            int fl = (int)Math.Floor((double)((hp - reserve) / FreeMapParams.HpPerSupply));
            return fl > 0 ? fl : 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float Carry(float supply, int exitSteps, float carryW, int freeSupply, int provisionCap)
            => exitSteps == Inf ? 0f : carryW * Clamp(supply - freeSupply - exitSteps * FreeMapParams.MoveSupply, 0f, (float)provisionCap);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Nav.Est LookupExit(ArrayView<double> sExitHp, ArrayView<double> sExitVar, ArrayView<byte> sExh, int ci, int c, int phase1At, int pts)
        {
            Nav.Est e = default;
            int t = pts - phase1At;
            if (t < -PreSlots) { e.reachable = SExh(sExh, c) != Inf ? 1 : 0; return e; }
            if (t > P4) t = P4;
            int idx = ci * ExitSlots + (t + PreSlots);
            double hp = sExitHp[idx];
            if (hp < 0.0) return e;
            e.reachable = 1; e.hp = hp; e.hpVar = sExitVar[idx];
            return e;
        }

        // ── 1 候補 i の評価 (d = 0..4 共通・ML は砂嵐時の店経路のみ参照) ──
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool EvalMove(ArrayView<int> ML, int b, ArrayView<float> NF, ArrayView<byte> sWB, ArrayView<byte> sNext, ArrayView<ulong> sSmask, ArrayView<byte> sExh,
            ArrayView<byte> sCand, ArrayView<byte> sCandTy, ArrayView<double> sLook, ArrayView<byte> sShops, ArrayView<sbyte> sShopCi, ArrayView<double> sExitHp, ArrayView<double> sExitVar,
            int goal, int layer, int nShops, bool useSv, float reserve, float carryW, int freeSupply, int pmax, int php, int provCap, float exit0, float carry0,
            ulong rev0, int vane, int toilDown, int weaponMats, ref SvSt sv, ref Nav.StormCtx ctx,
            int from, int i, int usedMask, float acc, MacroSim s, out MacroSim ns2, out float total, out float score)
        {
            ns2 = s; total = 0f; score = 0f;
            int c = sCand[i];
            int steps = SHd(sWB, from, c);
            if (steps == Inf) return false;
            int moveCost = SupplyOnPathCand(sNext, ref sv, from, i, c, steps);
            if (moveCost == Inf) return false;
            ns2.supply -= moveCost;
            int toGoalC = useSv ? SExh(sExh, c) : SHd(sWB, goal, c);
            if (toGoalC == Inf) return false;
            if (ns2.supply < 0)
            {
                ns2.hp -= -ns2.supply * FreeMapParams.HpPerSupply / Max(1f, (float)pmax);
                ns2.supply = 0;
                if (WalkStepsI(pmax, php, reserve, ns2.hp) <= 0 && ns2.hp * pmax < reserve) return false;
            }
            float stormWalk = 0f;
            bool crev = FreeMapGpu.Bit(rev0, c);
            int cty = sCandTy[i];
            if (useSv)
            {
                if (!SStormWalkFast(sNext, sSmask, sWB, ref sv, ref ctx, from, i, c, crev, cty, ref ns2, out stormWalk)) return false;
            }
            Nav.Look fl = default;
            fl.mean = sLook[i * 3]; fl.lose = sLook[i * 3 + 1]; fl.sd = sLook[i * 3 + 2];
            float gain = Nav.MacroGain(NF, vane, toilDown, weaponMats, cty, crev, layer, ref ns2, ref fl) - steps * NF[Nav.F_StepCost] - stormWalk;
            if (useSv) Nav.StormArriveG(NF, ref ctx, cty, crev, ref ns2);
            Nav.Est ex = default;
            if (useSv) ex = LookupExit(sExitHp, sExitVar, sExh, i, c, sv.phase1At, RoundToInt(ns2.pts));
            float exitHpFrac = useSv && ex.reachable != 0 ? (float)ex.hp / ctx.maxHp : 0f;
            float exitHpLeft = useSv ? ns2.hp - exitHpFrac : ns2.hp;
            int baseStormHp = Nav.StormHpAt(sv.floor);
            int exitSandExtra = (sv.sandActive != 0 && useSv && exitHpFrac > 0f)
                ? FX.Ceil(FX.Div(FX.Mul(exitHpFrac, (float)pmax), (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                : 0;
            bool ok = exitHpLeft > 0f && ns2.supply + WalkStepsI(pmax, php, reserve, exitHpLeft) >= toGoalC * FreeMapParams.MoveSupply + exitSandExtra + 1;
            if (!ok && ns2.coins >= FreeMapParams.ProvisionPrice)
            {
                for (int k = 0; k < nShops; k++)
                {
                    int sh = sShops[k];
                    if (sh == c) continue;
                    int ci = sShopCi[k];
                    if (ci >= 0 && ((usedMask >> ci) & 1) != 0) continue;
                    int dsh = SHd(sWB, c, sh);
                    int shCost = dsh != Inf ? SupplyOnPathS(ML, sWB, b, ref sv, c, sh, dsh) : Inf;
                    if (shCost != Inf && ns2.supply >= shCost) { ok = true; break; }
                }
            }
            if (!ok) return false;
            total = acc + gain;
            score = (useSv ? total - (Nav.ExitCost(ref ctx, ex, ref ns2) - exit0) : total) + Carry(ns2.supply, toGoalC, carryW, freeSupply, provCap) - carry0;
            return true;
        }

        // ── レジスタ完結の BoundOf (r = 1..4) ──
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float BoundOfReg(ArrayView<float> sUb, ArrayView<byte> sIsShop, int nc, int usedMask, int r, float shopV)
        {
            float m0 = 0f, m1 = 0f, m2 = 0f, m3 = 0f;
            for (int j = 0; j < nc; j++)
            {
                if (((usedMask >> j) & 1) != 0) continue;
                float v = sIsShop[j] != 0 ? shopV : sUb[j];
                if (!(v > 0f)) continue;
                if (v > m0) { m3 = m2; m2 = m1; m1 = m0; m0 = v; }
                else if (r >= 2 && v > m1) { m3 = m2; m2 = m1; m1 = v; }
                else if (r >= 3 && v > m2) { m3 = m2; m2 = v; }
                else if (r >= 4 && v > m3) { m3 = v; }
            }
            if (r == 1) return m0;
            if (r == 2) return m0 + m1;
            if (r == 3) return m0 + m1 + m2;
            return (m0 + m1) + (m2 + m3);   // r == 4: 念のため本物順と揃える
        }

        // ── 厳密順の BoundOf (4 要素の加算順を本物の挿入ソート順と揃える) ──
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float BoundOf4(ArrayView<float> sUb, ArrayView<byte> sIsShop, int nc, int usedMask, int r, float shopV)
        {
            float m0 = 0f, m1 = 0f, m2 = 0f, m3 = 0f;
            for (int j = 0; j < nc; j++)
            {
                if (((usedMask >> j) & 1) != 0) continue;
                float v = sIsShop[j] != 0 ? shopV : sUb[j];
                if (!(v > 0f)) continue;
                if (v > m0) { m3 = m2; m2 = m1; m1 = m0; m0 = v; }
                else if (r >= 2 && v > m1) { m3 = m2; m2 = m1; m1 = v; }
                else if (r >= 3 && v > m2) { m3 = m2; m2 = v; }
                else if (r >= 4 && v > m3) { m3 = v; }
            }
            float sum = m0;
            if (r >= 2) sum += m1;
            if (r >= 3) sum += m2;
            if (r >= 4) sum += m3;
            return sum;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float BoundOf4Mask(ArrayView<float> sUb, int shopMask, int nc, int usedMask, int r, float shopV)
        {
            float m0 = 0f, m1 = 0f, m2 = 0f, m3 = 0f;
            for (int j = 0; j < nc; j++)
            {
                if (((usedMask >> j) & 1) != 0) continue;
                float v = ((shopMask >> j) & 1) != 0 ? shopV : sUb[j];
                if (!(v > 0f)) continue;
                if (v > m0) { m3 = m2; m2 = m1; m1 = m0; m0 = v; }
                else if (r >= 2 && v > m1) { m3 = m2; m2 = m1; m1 = v; }
                else if (r >= 3 && v > m2) { m3 = m2; m2 = v; }
                else if (r >= 4 && v > m3) { m3 = v; }
            }
            float sum = m0;
            if (r >= 2) sum += m1;
            if (r >= 3) sum += m2;
            if (r >= 4) sum += m3;
            return sum;
        }

        // ── 未完了層の圧縮カーネル ──
        static void KernelCompact(Index1D li, ArrayView<NavSt> NSv, ArrayView<int> Out, ArrayView<int> Act, ArrayView<int> ActN)
        {
            if (Out[li * 8] == 0 && NSv[li].done == 0)
            {
                int pos = Atomic.Add(ref ActN[0], 1);
                Act[pos] = li;
            }
        }

        // ── 1 層 = 1 ワープ (32 本) で 1 歩進める ──
        public static void KernelStepWarp(int off, ArrayView<int> Act, ArrayView<int> ML, ArrayView<int> NE, ArrayView<float> NF, ArrayView<int> WS, ArrayView<double> WD, ArrayView<byte> WB,
            ArrayView<int> RT, ArrayView<int> Trace, ArrayView<RunSt> RS, ArrayView<NavSt> NSv, ArrayView<int> Out)
        {
            int li = Act[Grid.IdxX + off];
            int lane = Group.IdxX;
            int ob = li * 8;
            int b = li * MLI.Stride, e = li * Nav.E_Stride, ws = li * Nav.WSN, wd = li * Nav.WDN, wb = li * Nav.WBN;

            // 共有メモリ (合計約 10.7 KB / ワープ)
            var sWB = SharedMemory.Allocate<byte>(2500);
            var sNext = SharedMemory.Allocate<byte>(500);
            var sSmask = SharedMemory.Allocate<ulong>(P4);
            var sExh = SharedMemory.Allocate<byte>(50);
            var sSvc = SharedMemory.Allocate<byte>(50);
            var sCand = SharedMemory.Allocate<byte>(10);
            var sCandTy = SharedMemory.Allocate<byte>(10);
            var sUb = SharedMemory.Allocate<float>(10);
            var sIsShop = SharedMemory.Allocate<byte>(10);
            var sShops = SharedMemory.Allocate<byte>(24);
            var sShopCi = SharedMemory.Allocate<sbyte>(24);
            var sLook = SharedMemory.Allocate<double>(30);
            var sExitHp = SharedMemory.Allocate<double>(600);
            var sExitVar = SharedMemory.Allocate<double>(600);
            var sSubBest = SharedMemory.Allocate<float>(100);
            var sD0Sim = SharedMemory.Allocate<MacroSim>(10);
            var sD0Acc = SharedMemory.Allocate<float>(10);
            var sD0Ok = SharedMemory.Allocate<byte>(10);
            var sSv = SharedMemory.Allocate<SvSt>(1);
            var sCtx = SharedMemory.Allocate<Nav.StormCtx>(1);
            var sRs = SharedMemory.Allocate<RunSt>(1);
            var sNs = SharedMemory.Allocate<NavSt>(1);
            var sSharedBest = SharedMemory.Allocate<int>(1);
            var sI = SharedMemory.Allocate<int>(16);     // 共有スカラー int
            var sF = SharedMemory.Allocate<float>(16);   // 共有スカラー float

            int n = ML[b + MLI.NodeCount];
            // 全 32 本で WB を共有メモリへ一括コピー
            int wbLen = n * 50;
            for (int idx = lane; idx < wbLen; idx += Lanes) sWB[idx] = WB[wb + idx];

            if (lane == 0)
            {
                sI[0] = 0;   // abort
                sI[1] = 0;   // doMacro
                if (Out[ob] != 0) sI[0] = 1;
                else
                {
                    NavSt ns0 = NSv[li];
                    if (ns0.done != 0) sI[0] = 1;
                    else
                    {
                        int tb = li * NavVerify.TStride;
                        int nRef = Trace[tb]; if (nRef < 0) nRef = -nRef;
                        if (ns0.step >= nRef || ns0.step >= NavVerify.TraceRows)
                        {
                            Out[ob] = 2; Out[ob + 1] = ns0.step; Out[ob + 2] = nRef;
                            sI[0] = 1;
                        }
                        else
                        {
                            sNs[0] = ns0;
                            sRs[0] = RS[li];
                        }
                    }
                }
            }
            Group.Barrier();
            if (sI[0] != 0) return;

            // ── 前半: 嵐の見方 (BuildSv を 32 本並列で構築) ──
            if (lane == 0)
            {
                RunSt rs = sRs[0]; NavSt ns = sNs[0];
                int start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
                int at = rs.map.me;
                sI[2] = at; sI[3] = start; sI[4] = goal;
                int lk = 17;
                for (int i = 0; i < n; i++) { var l0 = Nav.LookOf(ML, NE, b, e, ref rs, i); lk = lk * 31 + (int)BitConverter.DoubleToInt64Bits(l0.mean) * 7 + (int)BitConverter.DoubleToInt64Bits(l0.lose) * 3 + (int)BitConverter.DoubleToInt64Bits(l0.sd); }
                sI[5] = lk;
                if (!FreeMapGpu.Bit(ns.visited, at)) { ns.visited = FreeMapGpu.SetBit(ns.visited, at); ns.sinceProgress = 0; } else ns.sinceProgress++;
                // ObserveFoe
                if (rs.map.foeAlive != 0 && rs.map.foeFreezeTurns <= 0 && rs.map.turn != ns.foeSeenTurn)
                {
                    int f = rs.map.foeNode;
                    bool fvis = SHd(sWB, rs.map.me, f) <= FreeMapGpu.VisionOf(rs.map.perksMask)
                        || FreeMapGpu.Bit(rs.map.scoutedMask, f)
                        || (rs.map.beacon >= 0 && SHd(sWB, rs.map.beacon, f) <= FreeMapGpu.BeaconRangeOf(rs.map.perksMask));
                    if (fvis)
                    {
                        ns.foeSeenTurn = rs.map.turn;
                        if (ns.foeSeenAt == f)
                        {
                            if (rs.map.foeMode == Chase || InTerr(ML, b, rs.map.me)) ns.foeSeenStill++;
                        }
                        else { if (ns.foeSeenAt >= 0) ns.foeSeenMove = 1; ns.foeSeenAt = f; ns.foeSeenStill = 0; }
                    }
                }
                Nav.PushTrail(ref ns, at);
                if (++ns.actions > 2 * NavBot.MaxActions)
                {
                    ns.done = 1; ns.doneReason = 3;
                    sI[6] = 4;   // early kind = 4
                    sNs[0] = ns; sRs[0] = rs;
                }
                else
                {
                    sI[6] = 0;   // continue
                    SvSt sv = default;
                    if (ML[b + MLI.Storm] != 0)
                    {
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
                        int boss = -1;
                        for (int i = 0; i < n; i++)
                            if (FreeMapGpu.Bit(known, i) && FreeMapGpu.NodeType(ML, b, i) == (int)TileType.Boss) boss = i;
                        sv.boss = boss;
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
                                int h = SHd(sWB, start, i);
                                if (h != Inf && h >= FreeMapParams.StormBossMinHops) resM |= 1UL << i;
                            }
                        }
                        sv.candMask = resM != 0 ? resM : looseM != 0 ? looseM : anyM;
                        int nc0 = 0;
                        for (int i = 0; i < n; i++) if (FreeMapGpu.Bit(sv.candMask, i)) { sSvc[nc0] = (byte)i; nc0++; }
                        sv.nCand = nc0;
                        double bx, by, r3;
                        if (boss >= 0) { bx = PosX(ML, b, boss); by = PosY(ML, b, boss); r3 = FinalRadAt(NE, e, boss); }
                        else
                        {
                            double x = 0, y = 0, rr = 0;
                            for (int k = 0; k < nc0; k++) { int c = sSvc[k]; x += PosX(ML, b, c); y += PosY(ML, b, c); rr += FinalRadAt(NE, e, c); }
                            int cn = nc0 > 1 ? nc0 : 1;
                            bx = x / cn; by = y / cn; r3 = rr / cn;
                        }
                        double c2x = bx, c2y = by;
                        int t0 = sv.points - sv.phase1At;
                        int ph = t0 < 0 ? 0 : t0 < Len1 ? 1 : t0 < Len1 + Len2 ? 2 : t0 < P4 ? 3 : 4;
                        if (ph >= 1 && ph <= 3)
                        {
                            double gx = PosX(ML, b, goal), gy = PosY(ML, b, goal);
                            double tc2x = gx + Wd(ML, b + MLI.StormOffXLo), tc2y = gy + Wd(ML, b + MLI.StormOffYLo);
                            RingAtS(ML, b, t0, tc2x, tc2y, gx, gy, Wd(ML, b + MLI.FinalRadLo), out double cNx, out double cNy, out _);
                            double c0x = FreeMapParams.Width / 2.0, c0y = FreeMapParams.Height / 2.0;
                            if (ph == 2)
                            {
                                double u = (double)(t0 - Len1) / Len2;
                                if (u > 1e-9) { double kk = 1.0 / u; c2x = c0x + (cNx - c0x) * kk; c2y = c0y + (cNy - c0y) * kk; if (boss < 0) { bx = c2x; by = c2y; } }
                            }
                            else if (ph == 3 && boss >= 0)
                            {
                                double u = (double)(t0 - (Len1 + Len2)) / Len3;
                                if (u < 1 - 1e-9) { double kk = 1.0 / (1 - u); c2x = (cNx - bx * u) * kk; c2y = (cNy - by * u) * kk; }
                                else { c2x = bx; c2y = by; }
                            }
                        }
                        sv.c2x = c2x; sv.c2y = c2y; sv.bx = bx; sv.by = by; sv.r3 = r3;
                    }
                    sSv[0] = sv;
                    sNs[0] = ns; sRs[0] = rs;
                }
            }
            Group.Barrier();

            // 嵐マスク (35 輪) と出口歩数 (n 点) を 32 本並列で計算
            if (sI[6] == 0 && sSv[0].active != 0)
            {
                SvSt sv = sSv[0];
                for (int t = lane; t < P4; t += Lanes)
                {
                    RingAtS(ML, b, t, sv.c2x, sv.c2y, sv.bx, sv.by, sv.r3, out double cx, out double cy, out double r);
                    ulong m = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (i == sv.boss) continue;
                        double dx = PosX(ML, b, i) - cx, dy = PosY(ML, b, i) - cy;
                        if (Math.Sqrt(dx * dx + dy * dy) > r) m |= 1UL << i;
                    }
                    sSmask[t] = m;
                }
                for (int i = lane; i < n; i += Lanes)
                {
                    int v;
                    if (sv.boss >= 0) v = SHd(sWB, sv.boss, i);
                    else
                    {
                        double s = 0; int cnt = 0;
                        for (int k = 0; k < sv.nCand; k++) { int d = SHd(sWB, sSvc[k], i); if (d != Inf) { s += d; cnt++; } }
                        v = cnt == 0 ? Inf : (int)Math.Ceiling(s / cnt - 1e-9);
                    }
                    SetExh(sExh, i, v);
                }
            }
            Group.Barrier();

            // ── 中盤 (lane 0): 診断ハッシュ・囮罠・測量・MacroTarget に入るかの判定と準備 ──
            if (lane == 0 && sI[6] == 0)
            {
                RunSt rs = sRs[0]; NavSt ns = sNs[0]; SvSt sv = sSv[0];
                int at = sI[2], start = sI[3], goal = sI[4];
                int sv0 = -2, sv1 = 0, sv2 = 0, rh = 0, p0 = 0, p1 = 0, p2 = 0, p3 = 0;
                if (sv.active != 0)
                {
                    sv0 = sv.boss; sv1 = sv.nCand;
                    int hsh = 17; for (int i = 0; i < n; i++) hsh = hsh * 31 + SExh(sExh, i); sv2 = hsh;
                    int h2 = 17; for (int t = -1; t <= 36; t++) for (int i = 0; i < n; i++) h2 = h2 * 31 + (SInStormAt(ref sv, sSmask, i, t + sv.phase1At) ? 1 : 0); rh = h2;
                    Nav.MakeCtx(NE, NF, e, ref ns, ref rs, ns.ord < 0 ? 0 : ns.ord > 5 ? 5 : ns.ord, out Nav.StormCtx pc);
                    for (int k = 0; k < 4; k++)
                    {
                        int from = (at + k * 7) % n, c = (at * 3 + k * 11 + 1) % n;
                        MacroSim m = default; m.hp = 0.3f + 0.1f * k; m.coins = 50; m.supply = 5; m.cap = 8; m.pts = sv.points + k * 3; m.hpTail = 1; m.trackVar = 1; m.var_ = 0.01f * k;
                        bool crev = Revealed(ref rs, c); int cty = FreeMapGpu.NodeType(ML, b, c);
                        bool ok = SStormWalk(ML, sSmask, sWB, b, ref sv, ref pc, from, c, crev, cty, ref m, out float loss);
                        p0 = p0 * 31 + (ok ? 1 : 0); p0 = p0 * 31 + FI(loss); p0 = p0 * 31 + FI(m.hp); p0 = p0 * 31 + FI(m.pts); p0 = p0 * 31 + FI(m.stormMul); p0 = p0 * 31 + FI(m.stormAdd);
                        Nav.StormArriveG(NF, ref pc, cty, crev, ref m);
                        p1 = FI(m.pts);
                        var ex = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, c, FX.RoundEven(m.pts));
                        p2 = p2 * 31 + ex.reachable; p2 = p2 * 31 + (int)BitConverter.DoubleToInt64Bits(ex.hp); p2 = p2 * 31 + (int)BitConverter.DoubleToInt64Bits(ex.hpVar);
                        p3 = p3 * 31 + FI(Nav.ExitCost(ref pc, ex, ref m));
                    }
                }
                sI[7] = sv0; sI[8] = sv1; sI[9] = sv2; sI[10] = rh; sI[11] = p0; sI[12] = p1; sI[13] = p2; sI[14] = p3;

                // 囮罠
                int eta = EtaTurnsS(ML, b, ref rs);
                if (eta != Inf && eta <= 3 && !HasLureAt(ref rs, at) && ns.lures > 0)
                {
                    ns.lures--;
                    int pe = FreeMapGpu.PlaceLure(ML, b, ref rs);
                    rs.map.rev0 |= rs.map.knownMask;
                    NavBot.HandleEvent(ML, b, ref rs, ref ns, pe);
                    sI[6] = 2; sNs[0] = ns; sRs[0] = rs;
                }
                else
                {
                    bool hasFoeChase = rs.map.foeAlive != 0 && rs.map.foeMode == Chase;
                    bool surveyAffordable = !FreeMapGpu.Bit(ns.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rs);
                    int exitHopsAt = sv.active != 0 ? SExh(sExh, at) : SHd(sWB, at, goal);
                    bool full = rs.provision >= rs.provisionCap;
                    int exitStormHp = 0;
                    if (sv.active != 0)
                    {
                        var exAt = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, at, sv.points);
                        exitStormHp = exAt.reachable != 0 ? (int)Math.Ceiling(exAt.hp - 1e-9) : 0;
                    }
                    int navSup = rs.provision + rs.map.freeMovesLeft * FreeMapParams.MoveSupply;
                    int baseStormHp = Nav.StormHpAt(ML[b + MLI.Floor]);
                    int exitSandExtra = (sv.sandActive != 0 && exitHopsAt != Inf && exitStormHp > 0)
                        ? FX.Ceil(FX.Div((float)exitStormHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                        : 0;
                    bool exitOk = exitHopsAt != Inf
                        && (exitStormHp <= 0 || rs.php > exitStormHp)
                        && navSup + HpWalkStepsAfterStorm(ML, b, ref rs, exitStormHp) >= exitHopsAt * FreeMapParams.MoveSupply + exitSandExtra + 1;
                    int toGoalAt = sv.active != 0 ? SExh(sExh, at) : SHd(sWB, goal, at);
                    int refuel = full ? NearestRefuelS(ML, sExh, sWB, b, ref rs, ref ns, at, at, true, sv.active != 0, toGoalAt)
                                      : NearestRefuelS(ML, sExh, sWB, b, ref rs, ref ns, at, at, false, sv.active != 0, Inf);
                    int refuelNeed = refuel >= 0 ? SupplyOnPathS(ML, sWB, b, ref sv, at, refuel, SHd(sWB, at, refuel)) : Inf;
                    bool refuelOk = refuel >= 0 && refuelNeed != Inf && navSup >= refuelNeed;
                    if (refuel < 0 && surveyAffordable && !hasFoeChase && rs.coins >= FreeMapParams.ProvisionPrice && ns.actions <= NavBot.MaxActions)
                    {
                        int unknown = 0;
                        for (int i = 0; i < n; i++)
                        {
                            int h = SHd(sWB, at, i);
                            if (!Revealed(ref rs, i) && h != Inf && h <= FreeMapParams.SurveyRange) unknown++;
                        }
                        if (unknown >= 2 && rs.map.dead == 0 && rs.map.contact == 0)
                        {
                            int ev = FreeMapGpu.Survey(ML, b, ref rs, RT); rs.map.rev0 |= rs.map.knownMask;
                            ns.surveyAt = FreeMapGpu.SetBit(ns.surveyAt, at);
                            NavBot.HandleEvent(ML, b, ref rs, ref ns, ev);
                            sI[6] = 3; sNs[0] = ns; sRs[0] = rs;
                        }
                    }
                    if (sI[6] == 0)
                    {
                        bool toExit = ns.actions > NavBot.MaxActions || exitHopsAt == Inf || (!exitOk && !refuelOk);
                        if (!toExit && !exitOk && refuelOk) { sI[15] = refuel; sI[1] = 0; }
                        else if (toExit) { sI[15] = -2; sI[1] = 0; }   // -2 = toExit
                        else
                        {
                            // MacroTarget 準備
                            int layer = ns.ord < 0 ? 0 : ns.ord > 5 ? 5 : ns.ord;
                            bool useSv = sv.active != 0;
                            int nc = 0; int excl = useSv ? sv.boss : goal;
                            for (int k = 0; k < MacroCandidates; k++)
                            {
                                int bi = -1, bh = Inf;
                                for (int i = 0; i < n; i++)
                                {
                                    if (i == at || i == excl || i == start) continue;
                                    if (FreeMapGpu.Bit(ns.act, i)) continue;
                                    int h = SHd(sWB, at, i);
                                    if (h == Inf) continue;
                                    bool taken = false;
                                    for (int q = 0; q < nc; q++) if (sCand[q] == i) { taken = true; break; }
                                    if (taken) continue;
                                    if (h < bh) { bh = h; bi = i; }
                                }
                                if (bi < 0) break;
                                sCand[nc] = (byte)bi; nc++;
                            }
                            if (nc == MacroCandidates && ns.lastTarget >= 0 && ns.lastTarget < n
                                && ns.lastTarget != at && ns.lastTarget != excl && ns.lastTarget != start
                                && !FreeMapGpu.Bit(ns.act, ns.lastTarget) && SHd(sWB, at, ns.lastTarget) != Inf)
                            {
                                bool hasLast = false;
                                for (int q = 0; q < nc; q++) if (sCand[q] == ns.lastTarget) { hasLast = true; break; }
                                if (!hasLast) sCand[MacroCandidates - 1] = (byte)ns.lastTarget;
                            }
                            if (nc == 0) { sI[15] = -1; sI[1] = 0; }
                            else
                            {
                                var start0 = new MacroSim
                                {
                                    hp = rs.pmax > 0 ? (float)rs.php / rs.pmax : 1f,
                                    coins = rs.coins,
                                    supply = rs.provision + rs.map.freeMovesLeft * FreeMapParams.MoveSupply,
                                    cap = rs.provisionCap,
                                    toil = ns.toil0,
                                    pts = useSv ? (float)sv.points : 0f,
                                };
                                Nav.StormCtx ctx = default;
                                float exit0 = 0f;
                                if (useSv)
                                {
                                    Nav.MakeCtx(NE, NF, e, ref ns, ref rs, layer, out ctx);
                                    start0.hpTail = 1; start0.trackVar = 1;
                                    Nav.Est e0 = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, at, RoundToInt(start0.pts));
                                    exit0 = Nav.ExitCost(ref ctx, e0, ref start0);
                                }
                                sCtx[0] = ctx;
                                int nShops = 0;
                                for (int i = 0; i < n; i++)
                                {
                                    if (FreeMapGpu.Bit(ns.act, i) || !Revealed(ref rs, i)) continue;
                                    if (FreeMapGpu.NodeType(ML, b, i) != (int)TileType.Shop) continue;
                                    if (nShops < 24) { sShops[nShops] = (byte)i; nShops++; } else rs.runOver = 8;
                                }
                                float reserve = rs.pmax * (Nav.LayerHasBoss(ML, b, goal) ? 0.75f : 0.25f);
                                for (int i = 0; i < nc; i++)
                                {
                                    int c = sCand[i];
                                    sCandTy[i] = (byte)FreeMapGpu.NodeType(ML, b, c);
                                    Nav.Look lk2 = Nav.LookOf(ML, NE, b, e, ref rs, c);
                                    sLook[i * 3] = lk2.mean; sLook[i * 3 + 1] = lk2.lose; sLook[i * 3 + 2] = lk2.sd;
                                }
                                for (int k = 0; k < nShops; k++)
                                {
                                    int ci = -1;
                                    for (int i = 0; i < nc; i++) if (sCand[i] == sShops[k]) { ci = i; break; }
                                    sShopCi[k] = (sbyte)ci;
                                }
                                int nextLayer = layer + 1;
                                float carryW = nextLayer < 6 && rs.pmax > 0 ? NF[Nav.F_HpPer10 + nextLayer] * NF[Nav.F_Ten] * NF[Nav.F_Five] / (FreeMapParams.MoveSupply * (float)rs.pmax) : 0f;
                                int freeSupply = rs.map.freeMovesLeft * FreeMapParams.MoveSupply;
                                float carry0 = Carry(start0.supply, useSv ? SExh(sExh, at) : SHd(sWB, goal, at), carryW, freeSupply, rs.provisionCap);

                                float snowB = NF[Nav.F_Snow];
                                float wHpB = NF[Nav.F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[Nav.F_D6Mul] : 1f);
                                if (snowB > 0f && layer <= 2) wHpB *= Clamp(1f - 0.30f * snowB, 0.45f, 1f);
                                float wItemB = NF[Nav.F_Item + layer] * (snowB > 0f ? 1f + 0.18f * (4 - layer > 0 ? 4 - layer : 0) * snowB : 1f);
                                float wGoldB = wItemB / NF[Nav.F_Price + layer] * NF[Nav.F_GoldDisc];
                                float vaneB = ns.vane != 0 ? Max(0f, 8f) * wGoldB : 0f;
                                bool canPrune = wHpB >= 0f && wGoldB >= 0f && (!useSv || ctx.bounds != 0) && ns.noPrune == 0;
                                float shopCoef = Max(0f, wItemB / Max(1f, NF[Nav.F_Price + layer]) - wGoldB);
                                float deathMulB = Clamp(0.8f / Max(0.05f, Max(1f, start0.hp)), 0.5f, 4f);
                                for (int i = 0; i < nc && canPrune; i++)
                                {
                                    int c = sCand[i];
                                    bool rev = Revealed(ref rs, c);
                                    int ty = sCandTy[i];
                                    sIsShop[i] = 0; sUb[i] = 0f;
                                    bool fight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                                    if (fight)
                                    {
                                        double lmean = sLook[i * 3], llose = sLook[i * 3 + 1];
                                        if (!(lmean >= 0.0 && llose >= 0.0)) { canPrune = false; break; }
                                        bool elite = rev && ty == (int)TileType.EliteBattle;
                                        float w = rev ? 1f : NF[Nav.F_UnkW];
                                        float deathMin = llose <= 1.0 && (!useSv || lmean >= 1e-6) ? (float)llose * Nav.Fc.DeathCost * deathMulB : 0f;
                                        float snowAddB = snowB > 0f ? (elite ? 0.25f : 0.18f) * wItemB * snowB : 0f;
                                        sUb[i] = ((elite ? 20f : 10f) * wGoldB + (elite ? NF[Nav.F_EliteDrop] * wItemB : 0f) + snowAddB - wHpB * (float)lmean - deathMin) * w + vaneB * w - NF[Nav.F_StepCost];
                                        continue;
                                    }
                                    float u = 0f;
                                    switch (ty)
                                    {
                                        case (int)TileType.Rest: u = (NF[Nav.F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[Nav.F_D6Mul] : 1f)) * 0.3f + 0.02f + (snowB > 0f ? 0.25f * wItemB * snowB : 0f); break;
                                        case (int)TileType.Shop: sIsShop[i] = 1; break;
                                        case (int)TileType.Treasure: u = wItemB * (NF[Nav.F_TreasRate] + 0.5f * (1f - NF[Nav.F_TreasRate])); break;
                                        case (int)TileType.Exchange: u = 0.05f; break;
                                        case (int)TileType.Event: case (int)TileType.SupplyDepot: u = 0.02f; break;
                                    }
                                    sUb[i] = u;
                                }
                                float goldPerStepB = 20f + (vaneB > 0f ? Max(0f, 8f) : 0f);
                                float tailB = (useSv ? exit0 : 0f) + Max(0f, carryW * Max(0f, (float)rs.provisionCap)) - carry0 + 1e-3f;
                                // パラメータ共有
                                sI[1] = 1;   // doMacro = 1
                                sI[15] = (nc & 0xFF) | ((nShops & 0xFF) << 8) | ((layer & 0xFF) << 16) | ((canPrune ? 1 : 0) << 24);
                                sF[0] = exit0; sF[1] = carry0; sF[2] = reserve; sF[3] = carryW; sF[4] = shopCoef; sF[5] = goldPerStepB; sF[6] = tailB;
                                sF[7] = start0.hp; sF[8] = start0.coins; sF[9] = start0.supply; sF[10] = start0.cap; sF[11] = start0.pts;
                                sRs[0] = rs; sNs[0] = ns;
                            }
                        }
                    }
                }
            }
            Group.Barrier();

            // ── 並列 MacroTarget (全 32 本) ──
            if (sI[6] == 0 && sI[1] != 0)
            {
                int packed = sI[15];
                int nc = packed & 0xFF, nShops = (packed >> 8) & 0xFF, layer = (packed >> 16) & 0xFF;
                bool canPrune = ((packed >> 24) & 1) != 0;
                int at = sI[2], goal = sI[4];
                RunSt rs = sRs[0]; NavSt ns = sNs[0]; SvSt sv = sSv[0]; Nav.StormCtx ctx = sCtx[0];
                bool useSv = sv.active != 0;
                float exit0 = sF[0], carry0 = sF[1], reserve = sF[2], carryW = sF[3], shopCoef = sF[4], goldPerStepB = sF[5], tailB = sF[6];
                int freeSupply = rs.map.freeMovesLeft * FreeMapParams.MoveSupply;
                int pmax = rs.pmax, php = rs.php, provCap = rs.provisionCap;
                MacroSim start0 = default;
                start0.hp = sF[7]; start0.coins = sF[8]; start0.supply = sF[9]; start0.cap = sF[10]; start0.toil = ns.toil0; start0.pts = sF[11];
                if (useSv) { start0.hpTail = 1; start0.trackVar = 1; }

                // 0) ExitEst テーブルと次の一歩 sNext を 32 本並列で事前計算
                if (useSv)
                {
                    int nextTot = nc * n;
                    for (int idx = lane; idx < nextTot; idx += Lanes)
                    {
                        int ci = idx / n;
                        int u = idx - ci * n;
                        sNext[ci * 50 + u] = (byte)SNextStep(ML, sWB, b, u, sCand[ci]);
                    }
                    int tMin = sv.points - sv.phase1At - (ns.vane != 0 ? 15 : 0);
                    if (tMin < -PreSlots) tMin = -PreSlots;
                    if (tMin > P4) tMin = P4;
                    int tCnt = P4 - tMin + 1;
                    int tot = nc * tCnt;
                    for (int idx = lane; idx < tot; idx += Lanes)
                    {
                        int ci = idx / tCnt;
                        int t = tMin + (idx - ci * tCnt);
                        Nav.Est ex = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, sCand[ci], sv.phase1At + t);
                        int slot = ci * ExitSlots + (t + PreSlots);
                        sExitHp[slot] = ex.reachable != 0 ? ex.hp : -1.0;
                        sExitVar[slot] = ex.hpVar;
                    }
                    Group.Barrier();
                }

                // 1) 深さ 0 (i0 = 0..nc-1) を並列評価
                ulong rev0 = rs.map.rev0;
                int vane = ns.vane, toilDown = ns.toilDown, weaponMats = ns.weaponMats, lastTarget = ns.lastTarget;
                if (lane < nc)
                {
                    int i0 = lane;
                    bool ok0 = EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                        goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                        rev0, vane, toilDown, weaponMats, ref sv, ref ctx, at, i0, 0, 0f, start0, out MacroSim s0, out float tot0, out float sc0);
                    sSubBest[i0] = sc0;
                    sD0Sim[i0] = s0;
                    sD0Acc[i0] = tot0;
                    sD0Ok[i0] = (byte)((ok0 ? 1 : 0) | ((ok0 && s0.hp > 0f) ? 2 : 0));
                }
                Group.Barrier();

                // 深さ 0 の暫定 best を共有 (正の float は int として単調増加・ヒステリシス込み)
                if (lane == 0)
                {
                    float b0 = 0f;
                    for (int i0 = 0; i0 < nc; i0++)
                    {
                        if ((sD0Ok[i0] & 1) == 0) continue;
                        float sc0 = sSubBest[i0];
                        float cmp0 = sc0 + (sCand[i0] == lastTarget && sc0 > 0f ? 0.015f : 0f);
                        if (cmp0 > b0 + 1e-6f) b0 = cmp0;
                    }
                    sSharedBest[0] = FI(b0);
                }
                Group.Barrier();

                // 2) 深さ 1..4: (i0, i1) の全組 (最大 90 組) を 32 本で並列評価
                int nPairs = nc * (nc - 1);
                for (int p = lane; p < nPairs; p += Lanes)
                {
                    int i0 = p / (nc - 1);
                    int r1 = p - i0 * (nc - 1);
                    int i1 = r1 < i0 ? r1 : r1 + 1;
                    float localBest = 0f;
                    float hyst = sCand[i0] == lastTarget ? 0.015f : 0f;
                    if ((sD0Ok[i0] & 2) != 0)
                    {
                        MacroSim s0 = sD0Sim[i0];
                        float acc0 = sD0Acc[i0];
                        int mask0 = 1 << i0;
                        float sb = IF(sSharedBest[0]);
                        float pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                        bool desc0 = !canPrune || (acc0 + BoundOf4(sUb, sIsShop, nc, mask0, 4, shopCoef * (s0.coins + 4 * goldPerStepB)) + tailB > pruneThr);
                        if (desc0 && EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                            goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                            rev0, vane, toilDown, weaponMats, ref sv, ref ctx, sCand[i0], i1, mask0, acc0, s0, out MacroSim s1, out float acc1, out float sc1))
                        {
                            if (sc1 > localBest + 1e-6f) { localBest = sc1; Atomic.Max(ref sSharedBest[0], FI(sc1 + (sc1 > 0f ? hyst : 0f))); }
                            if (s1.hp > 0f)
                            {
                                int mask1 = mask0 | (1 << i1);
                                sb = IF(sSharedBest[0]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                if (!canPrune || acc1 + BoundOf4(sUb, sIsShop, nc, mask1, 3, shopCoef * (s1.coins + 3 * goldPerStepB)) + tailB > pruneThr)
                                {
                                    int c1 = sCand[i1];
                                    for (int i2 = 0; i2 < nc; i2++)
                                    {
                                        if (((mask1 >> i2) & 1) != 0) continue;
                                        if (!EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                            goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                            rev0, vane, toilDown, weaponMats, ref sv, ref ctx, c1, i2, mask1, acc1, s1, out MacroSim s2, out float acc2, out float sc2)) continue;
                                        if (sc2 > localBest + 1e-6f) { localBest = sc2; Atomic.Max(ref sSharedBest[0], FI(sc2 + (sc2 > 0f ? hyst : 0f))); }
                                        if (s2.hp <= 0f) continue;
                                        int mask2 = mask1 | (1 << i2);
                                        sb = IF(sSharedBest[0]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                        if (canPrune && acc2 + BoundOf4(sUb, sIsShop, nc, mask2, 2, shopCoef * (s2.coins + 2 * goldPerStepB)) + tailB <= pruneThr) continue;
                                        int c2 = sCand[i2];
                                        for (int i3 = 0; i3 < nc; i3++)
                                        {
                                            if (((mask2 >> i3) & 1) != 0) continue;
                                            if (!EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                                goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                                rev0, vane, toilDown, weaponMats, ref sv, ref ctx, c2, i3, mask2, acc2, s2, out MacroSim s3, out float acc3, out float sc3)) continue;
                                            if (sc3 > localBest + 1e-6f) { localBest = sc3; Atomic.Max(ref sSharedBest[0], FI(sc3 + (sc3 > 0f ? hyst : 0f))); }
                                            if (s3.hp <= 0f) continue;
                                            int mask3 = mask2 | (1 << i3);
                                            sb = IF(sSharedBest[0]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                            if (canPrune && acc3 + BoundOf4(sUb, sIsShop, nc, mask3, 1, shopCoef * (s3.coins + goldPerStepB)) + tailB <= pruneThr) continue;
                                            int c3 = sCand[i3];
                                            float s3ShopB = shopCoef * s3.coins;
                                            for (int i4 = 0; i4 < nc; i4++)
                                            {
                                                if (((mask3 >> i4) & 1) != 0) continue;
                                                if (canPrune && acc3 + (sIsShop[i4] != 0 ? s3ShopB : sUb[i4]) + tailB <= pruneThr) continue;
                                                if (!EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                                    goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                                    rev0, vane, toilDown, weaponMats, ref sv, ref ctx, c3, i4, mask3, acc3, s3, out _, out _, out float sc4)) continue;
                                                if (sc4 > localBest + 1e-6f)
                                                {
                                                    localBest = sc4;
                                                    Atomic.Max(ref sSharedBest[0], FI(sc4 + (sc4 > 0f ? hyst : 0f)));
                                                    sb = IF(sSharedBest[0]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    sSubBest[10 + p] = localBest;
                }
                Group.Barrier();

                // 3) 厳密な DFS 順で結果を合流 (lane 0)
                if (lane == 0)
                {
                    float best = 0f; int bestFirst = -1;
                    for (int i0 = 0; i0 < nc; i0++)
                    {
                        int c0 = sCand[i0];
                        float hyst0 = c0 == lastTarget ? 0.015f : 0f;
                        if ((sD0Ok[i0] & 1) != 0)
                        {
                            float sc0 = sSubBest[i0];
                            float cmp0 = sc0 + (sc0 > 0f ? hyst0 : 0f);
                            if (cmp0 > best + 1e-6f) { best = cmp0; bestFirst = c0; }
                        }
                        if ((sD0Ok[i0] & 2) != 0)
                        {
                            int baseP = 10 + i0 * (nc - 1);
                            for (int r1 = 0; r1 < nc - 1; r1++)
                            {
                                float sc = sSubBest[baseP + r1];
                                float cmp = sc + (sc > 0f ? hyst0 : 0f);
                                if (cmp > best + 1e-6f) { best = cmp; bestFirst = c0; }
                            }
                        }
                    }
                    sI[15] = bestFirst;
                    sF[12] = best;
                }
            }
            Group.Barrier();

            // ── 後半 (lane 0): S4 測量・次の一歩・移動・記録照合 ──
            if (lane != 0) return;
            {
                RunSt rs = sRs[0]; NavSt ns = sNs[0]; SvSt sv = sSv[0];
                int at = sI[2], goal = sI[4];
                int kind = sI[6], hop = -1, macro = -2, bm = 0, x0 = 0, c0 = 0;
                int sv0 = -2, sv1 = 0, sv2 = 0, rh = 0, p0 = 0, p1 = 0, p2 = 0, p3 = 0;
                int lk = sI[5];
                if (kind == 0)
                {
                    sv0 = sI[7]; sv1 = sI[8]; sv2 = sI[9]; rh = sI[10]; p0 = sI[11]; p1 = sI[12]; p2 = sI[13]; p3 = sI[14];
                    bool toExit = false;
                    int target = -1;
                    if (sI[1] != 0)
                    {
                        macro = sI[15]; x0 = FI(sF[0]); c0 = FI(sF[1]); bm = sv.active != 0 ? FI(sF[12]) : 0;
                        target = macro;
                        if (target < 0) toExit = true;
                    }
                    else if (sI[15] == -1) { macro = -1; target = -1; toExit = true; }
                    else if (sI[15] == -2) toExit = true;
                    else target = sI[15];

                    if (toExit)
                    {
                        if (sv.active == 0) target = goal;
                        else
                        {
                            target = sv.boss >= 0 ? sv.boss : SearchTargetS(ML, sWB, b, ref sv, at);
                            if (target < 0) target = goal;
                        }
                    }
                    bool surveyAffordable = !FreeMapGpu.Bit(ns.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rs);
                    bool hasFoeChase = rs.map.foeAlive != 0 && rs.map.foeMode == Chase;
                    if (!toExit && target >= 0 && ns.actions <= NavBot.MaxActions && SHd(sWB, at, target) <= FreeMapParams.SurveyRange && surveyAffordable && !hasFoeChase)
                    {
                        bool tEnc = FreeMapGpu.Bit(rs.map.scoutedMask, target);
                        int tt = FreeMapGpu.NodeType(ML, b, target);
                        bool unknownFight = !tEnc && (!Revealed(ref rs, target) || tt == (int)TileType.Battle || tt == (int)TileType.EliteBattle);
                        if (unknownFight && rs.map.dead == 0 && rs.map.contact == 0)
                        {
                            int ev = FreeMapGpu.Survey(ML, b, ref rs, RT); rs.map.rev0 |= rs.map.knownMask;
                            ns.surveyAt = FreeMapGpu.SetBit(ns.surveyAt, at);
                            NavBot.HandleEvent(ML, b, ref rs, ref ns, ev);
                            kind = 3;
                        }
                    }
                    if (kind == 0)
                    {
                        bool stalled = ns.sinceProgress >= 10 || Nav.IsOscillating(ref ns);
                        if (ns.detourTarget >= 0 && !IsStillValidTargetS(ML, sWB, b, ref ns, ref sv, at, goal, ns.detourTarget)) ns.detourTarget = -1;
                        if (ns.stallLockTarget >= 0 && !IsStillValidTargetS(ML, sWB, b, ref ns, ref sv, at, goal, ns.stallLockTarget)) ns.stallLockTarget = -1;
                        if (stalled && rs.map.foeAlive == 0 && ns.stallLockTarget < 0)
                        {
                            ns.stallLockTarget = (target >= 0 && target != at) ? target : goal;
                            ns.sinceProgress = 0;
                        }
                        if (rs.map.foeAlive == 0 && ns.stallLockTarget >= 0)
                            target = ns.stallLockTarget;

                        var sTmp = sExitVar.Cast<int>();
                        int h = sv.active != 0 ? StormStepS(ML, sExitHp, sTmp, sSmask, sWB, b, ref sv, at, target) : SNextStep(ML, sWB, b, at, target);
                        if (ns.actions <= NavBot.MaxActions && ns.stallLockTarget < 0)
                        {
                            h = TerritoryAwareStepS(ML, sTmp, sSmask, sSvc, sExh, sWB, b, ref rs, ref ns, ref sv, at, target, h);
                            if (ns.detourTarget < 0 && stalled && rs.map.foeAlive != 0)
                            {
                                ns.detourTarget = (target >= 0 && target != at) ? target : goal;
                                ns.sinceProgress = 0;
                            }
                            if (ns.detourTarget >= 0)
                            {
                                int dd = DetourStepS(ML, sTmp, sWB, b, ref rs, ref ns, at, ns.detourTarget);
                                if (dd >= 0) h = dd;
                                else h = sv.active != 0 ? StormStepS(ML, sExitHp, sTmp, sSmask, sWB, b, ref sv, at, ns.detourTarget) : SNextStep(ML, sWB, b, at, ns.detourTarget);
                            }
                            else h = AvoidFoeStepS(ML, sWB, b, ref rs, ref ns, at, target, h);
                        }
                        if (h < 0 || h == at || !FreeMapGpu.HasRoad(ML, b, at, h) || rs.map.dead != 0 || rs.map.contact != 0)
                        {
                            ns.done = 1; ns.doneReason = 4; hop = h; kind = 4;
                        }
                        else
                        {
                            ns.prevNode = at;
                            ns.lastTarget = toExit ? -1 : target;
                            hop = h; kind = 1;
                            int mev = FreeMapGpu.MoveTo(ML, b, ref rs, h, RT); rs.map.rev0 |= rs.map.knownMask;
                            NavBot.HandleEvent(ML, b, ref rs, ref ns, mev);
                        }
                    }
                }
                else if (kind == 2 || kind == 3)
                {
                    sv0 = sI[7]; sv1 = sI[8]; sv2 = sI[9]; rh = sI[10]; p0 = sI[11]; p1 = sI[12]; p2 = sI[13]; p3 = sI[14];
                }

                // 記録照合 (NavVerify.KernelStep と完全同一)
                int tb = li * NavVerify.TStride;
                int nRef = Trace[tb]; if (nRef < 0) nRef = -nRef;
                int step = ns.step;
                ns.step = step + 1;
                bool atGoal = ns.done != 0 && ns.doneReason == 1, fin = kind == 4;
                int o = tb + 1 + step * NavBot.TR;
                int bad = -1, gv = 0;
                int g0 = kind, g1 = fin ? 0 : (kind == 1 ? hop : -1);
                int mh0 = KnownHash(rs.map.knownMask, rs.map.scoutedMask);
                if (Trace[o + 11] != mh0) { bad = 11; gv = mh0; }
                else if (Trace[o + 15] != lk) { bad = 15; gv = lk; }
                else if (Trace[o + 19] != rh) { bad = 19; gv = rh; }
                else if (Trace[o + 20] != p0) { bad = 20; gv = p0; }
                else if (Trace[o + 21] != p1) { bad = 21; gv = p1; }
                else if (Trace[o + 22] != p2) { bad = 22; gv = p2; }
                else if (Trace[o + 23] != p3) { bad = 23; gv = p3; }
                else if (Trace[o + 12] != sv0) { bad = 12; gv = sv0; }
                else if (Trace[o + 13] != sv1) { bad = 13; gv = sv1; }
                else if (Trace[o + 14] != sv2) { bad = 14; gv = sv2; }
                else if (Trace[o + 0] != g0) { bad = 0; gv = g0; }
                else if (Trace[o + 1] != g1) { bad = 1; gv = g1; }
                else if (macro != -2 && Trace[o + 2] != macro) { bad = 2; gv = macro; }
                else if (macro >= 0 && sv0 != -2 && Trace[o + 17] != x0) { bad = 17; gv = x0; }
                else if (macro >= 0 && Trace[o + 18] != c0) { bad = 18; gv = c0; }
                else if (macro >= 0 && sv0 != -2 && Trace[o + 16] != bm) { bad = 16; gv = bm; }
                else if (Trace[o + 3] != rs.map.me) { bad = 3; gv = rs.map.me; }
                else if (Trace[o + 4] != rs.map.turn) { bad = 4; gv = rs.map.turn; }
                else if (Trace[o + 5] != (atGoal ? 0 : rs.php)) { bad = 5; gv = atGoal ? 0 : rs.php; }
                else if (Trace[o + 6] != (atGoal ? 0 : rs.provision)) { bad = 6; gv = atGoal ? 0 : rs.provision; }
                else if (Trace[o + 7] != rs.map.instability) { bad = 7; gv = rs.map.instability; }
                else if (Trace[o + 8] != (atGoal ? 0 : rs.coins)) { bad = 8; gv = atGoal ? 0 : rs.coins; }
                else
                {
                    int fm = rs.map.foeNode | (rs.map.foeMode << 8) | (rs.map.foeAlive << 12) | (rs.map.contact << 13) | (rs.map.dead << 15);
                    if (Trace[o + 9] != fm) { bad = 9; gv = fm; }
                    else if (Trace[o + 10] != (atGoal ? 0 : ns.lures)) { bad = 10; gv = atGoal ? 0 : ns.lures; }
                }
                if (bad >= 0) { Out[ob] = 1; Out[ob + 1] = step; Out[ob + 2] = bad; Out[ob + 3] = gv; Out[ob + 4] = Trace[o + bad]; Out[ob + 5] = macro; Out[ob + 6] = hop; Out[ob + 7] = rs.runOver; }
                else if (rs.runOver != 0) { Out[ob] = 3; Out[ob + 1] = step; Out[ob + 2] = rs.runOver; }
                else if (ns.done == 0 && kind == 4) ns.done = 1;
                if (ns.done != 0 && bad < 0 && Out[ob] == 0 && ns.step != nRef) { Out[ob] = 2; Out[ob + 1] = ns.step; Out[ob + 2] = nRef; }
                RS[li] = rs; NSv[li] = ns;
            }
        }

        static int KnownHash(ulong a, ulong b) { ulong x = a * 0x9E3779B97F4A7C15UL ^ (b + 0x7F4A7C15UL) * 0xC2B2AE3D27D4EB4FUL; return (int)(uint)(x >> 32 ^ x); }

        // ── 共有メモリ sWB 版の補助関数 (lane 0 のみから呼ぶ) ──
        internal static bool HasLureAt(ref RunSt rs, int node)
        {
            for (int i = 0; i < rs.map.lureCount; i++) if (FreeMapGpu.GetByte8(rs.map.lureNode, i) == node) return true;
            return false;
        }

        internal static int EtaTurnsS(ArrayView<int> ML, int b, ref RunSt rs)
        {
            int best = Inf;
            if (rs.map.foeAlive == 0 || rs.map.contact != 0) return best;
            if (!InTerr(ML, b, rs.map.me)) return best;
            Bytes56 d = default;
            FreeMapGpu.TerritoryHopsFrom(ML, b, rs.map.me, ref d);
            int prof = ML[b + MLI.FoeProfileId];
            int foeSteps = FreeMapGpu.FoeSteps(prof), famSteps = FreeMapGpu.FamSteps(prof);
            int dF = Bytes56.Get(ref d, rs.map.foeNode);
            if (rs.map.foeMode == Chase && foeSteps > 0 && dF != 255)
            {
                int t = (dF + foeSteps - 1) / foeSteps;
                if (rs.map.foeFreezeTurns > 0) t += rs.map.foeFreezeTurns;
                if (t < best) best = t;
            }
            for (int i = 0; i < rs.map.famCount; i++)
            {
                int pos = FreeMapGpu.GetByte8(rs.map.famPos, i), tgt = FreeMapGpu.GetByte8(rs.map.famTgt, i);
                int dp = Bytes56.Get(ref d, pos);
                if (famSteps <= 0 || dp == 255) continue;
                bool hound = (rs.map.famHoundMask & (1 << i)) != 0;
                bool chasing = hound ? rs.map.foeMode == Chase : tgt != 255 && tgt != 254;
                if (!chasing) continue;
                int t = (dp + famSteps - 1) / famSteps;
                if (t < best) best = t;
            }
            return best;
        }

        static int HpWalkSteps(ArrayView<int> ML, int b, ref RunSt rs, float hpFrac)
        {
            if (rs.pmax <= 0) return 0;
            float hp = hpFrac >= 0f ? hpFrac * rs.pmax : rs.php;
            float reserve = rs.pmax * (Nav.LayerHasBoss(ML, b, ML[b + MLI.Goal]) ? 0.75f : 0.25f);
            int fl = (int)Math.Floor((double)((hp - reserve) / FreeMapParams.HpPerSupply));
            return fl > 0 ? fl : 0;
        }

        internal static int HpWalkStepsAfterStorm(ArrayView<int> ML, int b, ref RunSt rs, int stormHp)
        {
            if (stormHp <= 0 || rs.pmax <= 0) return HpWalkSteps(ML, b, ref rs, -1f);
            int left = rs.php - stormHp > 0 ? rs.php - stormHp : 0;
            return HpWalkSteps(ML, b, ref rs, left / (float)rs.pmax);
        }

        internal static int NearestRefuelS(ArrayView<int> ML, ArrayView<byte> sExh, ArrayView<byte> sWB, int b, ref RunSt rs, ref NavSt ns, int from, int exclude, bool useGoal, bool svActive, int maxToGoal)
        {
            if (rs.coins < FreeMapParams.ProvisionPrice) return -1;
            int n = ML[b + MLI.NodeCount], goal = ML[b + MLI.Goal];
            int best = -1, bestH = Inf;
            for (int i = 0; i < n; i++)
            {
                if (FreeMapGpu.Bit(ns.act, i) || !Revealed(ref rs, i)) continue;
                if (FreeMapGpu.NodeType(ML, b, i) != (int)TileType.Shop) continue;
                if (i == exclude) continue;
                if (useGoal)
                {
                    int tg = svActive ? SExh(sExh, i) : SHd(sWB, goal, i);
                    if (tg == Inf || tg >= maxToGoal) continue;
                }
                int h = SHd(sWB, from, i);
                if (h < bestH) { bestH = h; best = i; }
            }
            return best;
        }

        internal static int SearchTargetS(ArrayView<int> ML, ArrayView<byte> sWB, int b, ref SvSt sv, int at)
        {
            if (sv.boss >= 0) return sv.boss;
            int n = ML[b + MLI.NodeCount];
            int best = -1; double bestV = 0;
            for (int v = 0; v < n; v++)
            {
                int hv = SHd(sWB, at, v);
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

        // sCost (50 double = sExitHp の先頭) と sTmp (200 int = sExitVar の再利用: [0..49] fst/tc/dist・[50..99] done/td/q・[100..149] hop・[150..199] pts)
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int StormStepS(ArrayView<int> ML, ArrayView<double> sCost, ArrayView<int> sTmp, ArrayView<ulong> sSmask, ArrayView<byte> sWB, int b, ref SvSt sv, int at, int target)
        {
            const int O_FST = 0, O_HOP = 100, O_PTS = 150;
            if (at == target) return at;
            int n = ML[b + MLI.NodeCount];
            for (int i = 0; i < n; i++) { sCost[i] = double.PositiveInfinity; sTmp[O_FST + i] = -1; }
            sCost[at] = 0; sTmp[O_HOP + at] = 0; sTmp[O_PTS + at] = sv.points;
            ulong openMask = 1UL << at, doneMask = 0UL;
            while (openMask != 0)
            {
                int u = -1;
                double cu = double.PositiveInfinity;
                int hu = Inf;
                ulong m = openMask;
                while (m != 0)
                {
                    int i = IntrinsicMath.BitOperations.TrailingZeroCount(m);
                    m &= m - 1;
                    double ci = sCost[i];
                    int hi = sTmp[O_HOP + i];
                    if (u < 0 || ci < cu - 1e-9 || (Math.Abs(ci - cu) <= 1e-9 && hi < hu))
                    {
                        u = i; cu = ci; hu = hi;
                    }
                }
                if (u < 0 || u == target) break;
                ulong uBit = 1UL << u;
                openMask &= ~uBit;
                doneMask |= uBit;
                if (u != at && u == sv.boss) continue;
                int deg = FreeMapGpu.Deg(ML, b, u);
                int p = sTmp[O_PTS + u];
                int hv = hu + 1;
                int fstU = sTmp[O_FST + u];
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (((doneMask >> v) & 1UL) != 0) continue;
                    if (v == sv.boss && v != target) continue;
                    bool inS = SInStormAt(ref sv, sSmask, v, p);
                    int sup = FreeMapParams.MoveSupply + (sv.sand != 0 && inS ? FreeMapParams.StormSandSupply : 0);
                    int shp = inS ? sv.stepHp : 0;
                    double c = cu + sup + (double)shp / FreeMapParams.HpPerSupply;
                    double cv = sCost[v];
                    if (c < cv - 1e-9 || (Math.Abs(c - cv) <= 1e-9 && hv < sTmp[O_HOP + v]))
                    {
                        sCost[v] = c; sTmp[O_HOP + v] = hv;
                        sTmp[O_PTS + v] = p + FreeMapParams.InstabilityWalk * (sv.snow != 0 && inS ? FreeMapParams.StormSnowTurns : 1);
                        sTmp[O_FST + v] = u == at ? v : fstU;
                        openMask |= 1UL << v;
                    }
                }
            }
            int f = sTmp[O_FST + target];
            return f >= 0 ? f : SNextStep(ML, sWB, b, at, target);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int StepAvoidingTerritoryS(ArrayView<int> ML, ArrayView<int> sTmp, int b, int from, int to, out int hops, out int terrSteps)
        {
            const int O_TC = 0;
            hops = Inf; terrSteps = Inf;
            if (from == to) { hops = 0; terrSteps = 0; return from; }
            int n = ML[b + MLI.NodeCount];
            for (int i = 0; i < n; i++) sTmp[O_TC + i] = Inf;
            ulong terrMask = FreeMapGpu.TerrMask(ML, b);
            sTmp[O_TC + to] = ((terrMask >> to) & 1UL) != 0 ? 1000 : 0;
            ulong openMask = 1UL << to, doneMask = 0UL;
            while (openMask != 0)
            {
                int u = -1, cu = Inf;
                ulong m = openMask;
                while (m != 0)
                {
                    int i = IntrinsicMath.BitOperations.TrailingZeroCount(m);
                    m &= m - 1;
                    int ci = sTmp[O_TC + i];
                    if (ci < cu) { cu = ci; u = i; }
                }
                if (u < 0 || u == from) break;
                ulong uBit = 1UL << u;
                openMask &= ~uBit;
                doneMask |= uBit;
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (((doneMask >> v) & 1UL) != 0) continue;
                    int c = cu + 1 + (v != from && ((terrMask >> v) & 1UL) != 0 ? 1000 : 0);
                    if (c < sTmp[O_TC + v]) { sTmp[O_TC + v] = c; openMask |= 1UL << v; }
                }
            }
            int best = from, bc = Inf;
            int dg = FreeMapGpu.Deg(ML, b, from);
            for (int k = 0; k < dg; k++)
            {
                int v = FreeMapGpu.Adj(ML, b, from, k);
                int cv = sTmp[O_TC + v];
                if (cv < bc) { bc = cv; best = v; }
            }
            if (best == from) return from;
            hops = bc % 1000 + 1; terrSteps = bc / 1000;
            return best;
        }

        internal static int TerritoryAwareStepS(ArrayView<int> ML, ArrayView<int> sTmp, ArrayView<ulong> sSmask, ArrayView<byte> sSvc, ArrayView<byte> sExh, ArrayView<byte> sWB, int b, ref RunSt rs, ref NavSt ns, ref SvSt sv, int at, int target, int direct)
        {
            if (rs.map.foeAlive == 0 || target < 0 || target == at) return direct;
            if (SHd(sWB, at, target) == Inf) return direct;
            int step = StepAvoidingTerritoryS(ML, sTmp, b, at, target, out int hops, out int terr);
            if (step == at || hops == Inf) return direct;
            int tShort = 0, cur = at;
            for (int guard = 0; guard < 200 && cur != target; guard++)
            {
                int nx = SNextStep(ML, sWB, b, cur, target);
                if (nx == cur) break;
                cur = nx; if (InTerr(ML, b, cur)) tShort++;
            }
            if (step == direct || terr >= tShort) return direct;
            int extra = hops - SHd(sWB, at, target);
            if (extra > 3) return direct;
            int sup = rs.provision - hops * FreeMapParams.MoveSupply;
            int goal = ML[b + MLI.Goal];
            bool sust;
            if (sv.active == 0)
            {
                int hg = SHd(sWB, target, goal);
                if (hg != Inf && (sup + HpWalkStepsAfterStorm(ML, b, ref rs, 0) >= hg * FreeMapParams.MoveSupply + 1 || sup >= hg * FreeMapParams.MoveSupply + 1)) sust = true;
                else { int sh0 = NearestRefuelS(ML, sExh, sWB, b, ref rs, ref ns, target, -1, false, false, Inf); sust = sh0 >= 0 && SHd(sWB, target, sh0) != Inf && sup >= SHd(sWB, target, sh0) * FreeMapParams.MoveSupply; }
            }
            else
            {
                int eh = SExh(sExh, target);
                var exT = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, target, sv.points);
                int shHp = exT.reachable != 0 ? (int)Math.Ceiling(exT.hp - 1e-9) : 0;
                bool stormSurvivable = shHp <= 0 || rs.php > shHp;
                int baseStormHp = Nav.StormHpAt(sv.floor);
                int sandExtra = (sv.sandActive != 0 && eh != Inf && shHp > 0)
                    ? FX.Ceil(FX.Div((float)shHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                    : 0;
                int exitNeed = eh == Inf ? Inf : eh * FreeMapParams.MoveSupply + sandExtra + 1;
                if (stormSurvivable && exitNeed != Inf && (sup + HpWalkStepsAfterStorm(ML, b, ref rs, shHp) >= exitNeed || sup >= exitNeed)) sust = true;
                else
                {
                    int sh = NearestRefuelS(ML, sExh, sWB, b, ref rs, ref ns, target, -1, false, true, Inf);
                    int shH = sh >= 0 ? SHd(sWB, target, sh) : Inf;
                    int shNeed = sh >= 0 && shH != Inf ? SupplyOnPathS(ML, sWB, b, ref sv, target, sh, shH) : Inf;
                    sust = sh >= 0 && shNeed != Inf && sup >= shNeed;
                }
            }
            return sust ? step : direct;
        }

        static bool FoeVisibleS(ArrayView<byte> sWB, ref RunSt rs)
        {
            if (rs.map.foeAlive == 0) return false;
            int f = rs.map.foeNode;
            if (SHd(sWB, rs.map.me, f) <= FreeMapGpu.VisionOf(rs.map.perksMask)) return true;
            if (FreeMapGpu.Bit(rs.map.scoutedMask, f)) return true;
            if (rs.map.beacon >= 0 && SHd(sWB, rs.map.beacon, f) <= FreeMapGpu.BeaconRangeOf(rs.map.perksMask)) return true;
            return false;
        }

        internal static void ObserveFoeS(ArrayView<int> ML, ArrayView<byte> sWB, int b, ref RunSt rs, ref NavSt ns)
        {
            if (rs.map.foeAlive == 0 || !FoeVisibleS(sWB, ref rs) || rs.map.foeFreezeTurns > 0) return;
            if (rs.map.turn == ns.foeSeenTurn) return;
            ns.foeSeenTurn = rs.map.turn;
            if (ns.foeSeenAt == rs.map.foeNode)
            {
                if (rs.map.foeMode == Chase || InTerr(ML, b, rs.map.me)) ns.foeSeenStill++;
            }
            else { if (ns.foeSeenAt >= 0) ns.foeSeenMove = 1; ns.foeSeenAt = rs.map.foeNode; ns.foeSeenStill = 0; }
        }

        static double DangerAtS(ArrayView<int> ML, ArrayView<byte> sWB, int b, ref RunSt rs, bool foeVis, bool staticFoe, int visFamMask, int node)
        {
            if (!InTerr(ML, b, node)) return 0.0;
            double d = 0.0;
            if (foeVis)
            {
                if (staticFoe)
                {
                    if (node == rs.map.foeNode) d += 12.0;
                }
                else
                {
                    int df = SHd(sWB, rs.map.foeNode, node);
                    int st = df == Inf ? 99 : df;
                    if (st <= 2) d += (3 - st) * 4.0;
                }
            }
            if (visFamMask != 0)
            {
                for (int k = 0; k < rs.map.famCount; k++)
                {
                    if ((visFamMask & (1 << k)) == 0) continue;
                    int fp = FreeMapGpu.GetByte8(rs.map.famPos, k);
                    int df = SHd(sWB, fp, node);
                    int fs = df == Inf ? 99 : df;
                    if (fs == 0) d += 12.0;
                    else if (fs == 1) d += 5.0;
                }
            }
            if (ML[b + MLI.Storm] != 0 && rs.php <= FreeMapGpu.StormHpFor(ML, b, ref rs.map, node))
                d += 100.0;
            return d;
        }

        internal static int AvoidFoeStepS(ArrayView<int> ML, ArrayView<byte> sWB, int b, ref RunSt rs, ref NavSt ns, int at, int target, int preferred)
        {
            if (rs.map.foeAlive == 0) return preferred;
            int visFamMask = 0;
            int visR = FreeMapGpu.VisionOf(rs.map.perksMask);
            int bcnR = FreeMapGpu.BeaconRangeOf(rs.map.perksMask);
            for (int k = 0; k < rs.map.famCount; k++)
            {
                int fp = FreeMapGpu.GetByte8(rs.map.famPos, k);
                bool sees = SHd(sWB, rs.map.me, fp) <= visR
                    || FreeMapGpu.Bit(rs.map.scoutedMask, fp)
                    || (rs.map.beacon >= 0 && SHd(sWB, rs.map.beacon, fp) <= bcnR);
                if (sees && InTerr(ML, b, fp)) visFamMask |= 1 << k;
            }
            bool foeVis = FoeVisibleS(sWB, ref rs);
            if (!foeVis && visFamMask == 0) return preferred;
            if (!InTerr(ML, b, preferred)) return preferred;
            bool staticFoe = foeVis && ns.foeSeenMove == 0 && ns.foeSeenStill >= 2;
            bool canMove = rs.map.dead == 0 && rs.map.contact == 0;
            if (preferred >= 0 && canMove && FreeMapGpu.HasRoad(ML, b, at, preferred)
                && DangerAtS(ML, sWB, b, ref rs, foeVis, staticFoe, visFamMask, preferred) <= 0.0)
                return preferred;
            if (staticFoe && visFamMask == 0)
            {
                if (preferred != rs.map.foeNode) return preferred;
                int best0 = -1, bd0 = Inf, dg0 = FreeMapGpu.Deg(ML, b, at);
                for (int k = 0; k < dg0; k++) { int c = FreeMapGpu.Adj(ML, b, at, k); int tc = SHd(sWB, target, c); if (c == rs.map.foeNode || tc == Inf) continue; if (tc < bd0 || (tc == bd0 && c < best0)) { bd0 = tc; best0 = c; } }
                return best0 >= 0 ? best0 : preferred;
            }
            int best = preferred; double bestScore = double.NegativeInfinity;
            double baseline = SHd(sWB, target, at);
            bool chased = rs.map.foeMode == Chase;
            if (!canMove) return best;
            int deg = FreeMapGpu.Deg(ML, b, at);
            for (int k = 0; k < deg; k++)
            {
                int c = FreeMapGpu.Adj(ML, b, at, k);
                int tc = SHd(sWB, target, c);
                if (chased && c != preferred && !(tc < baseline)) continue;
                double danger = DangerAtS(ML, sWB, b, ref rs, foeVis, staticFoe, visFamMask, c);
                double progress = tc == Inf ? -50 : baseline - tc;
                double backPen = (c == ns.prevNode && c != preferred) ? 1.5 : 0.0;
                double score = progress * 2.0 - danger - backPen + (c == preferred ? 0.01 : 0.0);
                if (score > bestScore + 1e-9) { bestScore = score; best = c; }
            }
            return best;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int DetourStepS(ArrayView<int> ML, ArrayView<int> sTmp, ArrayView<byte> sWB, int b, ref RunSt rs, ref NavSt ns, int at, int target)
        {
            const int O_DIST = 0, O_Q = 50;
            int foe = FoeVisibleS(sWB, ref rs) ? rs.map.foeNode : ns.foeSeenAt;
            if (foe < 0) return -1;
            int keep = (ns.foeSeenMove == 0 && ns.foeSeenStill >= 2) ? 0 : 2;
            int n = ML[b + MLI.NodeCount];
            for (int i = 0; i < n; i++) sTmp[O_DIST + i] = Inf;
            int head = 0, tail = 0;
            sTmp[O_DIST + target] = 0; sTmp[O_Q + tail++] = target;
            while (head < tail)
            {
                int u = sTmp[O_Q + head++];
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (sTmp[O_DIST + v] != Inf) continue;
                    int dv = SHd(sWB, foe, v);
                    if (v != at && v != target && dv != Inf && dv <= keep && InTerr(ML, b, v)) continue;
                    sTmp[O_DIST + v] = sTmp[O_DIST + u] + 1; sTmp[O_Q + tail++] = v;
                }
            }
            int best = -1, bd = Inf, dg = FreeMapGpu.Deg(ML, b, at);
            for (int k = 0; k < dg; k++)
            {
                int c = FreeMapGpu.Adj(ML, b, at, k);
                int dc = sTmp[O_DIST + c], dv = SHd(sWB, foe, c);
                if ((c != target && dv != Inf && dv <= keep && InTerr(ML, b, c)) || dc == Inf) continue;
                if (dc < bd || (dc == bd && c < best)) { bd = dc; best = c; }
            }
            return best;
        }

        // =====================================================================
        //  [まとめ 8] 1 ラン通しの航行の 1 手 (Drv.KernelNav → DoNav → NavStep) の 1 ラン = 1 ワープ版。
        //  前半 (DoNav の頭・NavInputs・回復) と後半 (囮罠・測量・1 歩の SetPerks と出来事) は Drv.NavStep の写し、
        //  嵐の見方と MacroTarget は上の KernelStepWarp と同じ並列 (診断のハッシュは取らない)。
        //  [速さ] RunSt/NavSt は lane 0 のみで持ち共有メモリ (~10.2 KB/ワープ) を抑えて占有率を上げ、 BuildHd は 32 本並列、 WS/WD は共有メモリ再利用で不要。
        // =====================================================================
        public static void KernelRunNav(ArrayView<RunSt> runs, DrvTabs t)
            => KernelRunNavCore(runs, t, default, 0, default, 0, false, false, default);

        /// <summary>[速さ] 航行のランだけを詰めた qIdx[0..qCount) から常駐ワープが順に引き抜いて回す (Windows の TDR 避けで maxNs を超えたら新しいランを取らずに帰る)。</summary>
        public static void KernelRunNavQ(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qIdx, int qCount, ArrayView<int> qHead, ulong maxNs, NavUltraCtx nu)
            => KernelRunNavCore(runs, t, qIdx, qCount, qHead, maxNs, true, true, nu);

        static void KernelRunNavCore(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qIdx, int qCount, ArrayView<int> qHead, ulong maxNs, bool useQueue, bool hasNu, NavUltraCtx nu)
        {
            int lane = Group.IdxX;
            var ML = t.ML; var NE = t.NE; var NF = t.NF; var WB = t.WB; var RT = t.RT; var DT = t.DT; var TT = t.TT;

            var sWB = SharedMemory.Allocate<byte>(2500);
            var sNext = SharedMemory.Allocate<byte>(500);
            var sSmask = SharedMemory.Allocate<ulong>(P4);
            var sExh = SharedMemory.Allocate<byte>(50);
            var sSvc = SharedMemory.Allocate<byte>(50);
            var sCand = SharedMemory.Allocate<byte>(10);
            var sCandTy = SharedMemory.Allocate<byte>(10);
            var sUb = SharedMemory.Allocate<float>(10);
            var sIsShop = SharedMemory.Allocate<byte>(10);
            var sShops = SharedMemory.Allocate<byte>(24);
            var sShopCi = SharedMemory.Allocate<sbyte>(24);
            var sLook = SharedMemory.Allocate<double>(30);
            var sExitHp = SharedMemory.Allocate<double>(600);
            var sExitVar = SharedMemory.Allocate<double>(600);
            var sSubBest = SharedMemory.Allocate<float>(100);
            var sD0Sim = SharedMemory.Allocate<MacroSim>(10);
            var sD0Acc = SharedMemory.Allocate<float>(10);
            var sD0Ok = SharedMemory.Allocate<byte>(10);
            var sSv = SharedMemory.Allocate<SvSt>(1);
            var sCtx = SharedMemory.Allocate<Nav.StormCtx>(1);
            var sNs = SharedMemory.Allocate<NavSt>(1);
            var sRev = SharedMemory.Allocate<ulong>(1);
            var sSharedBest = SharedMemory.Allocate<int>(MacroCandidates);
            var sI = SharedMemory.Allocate<int>(17);
            var sF = SharedMemory.Allocate<float>(16);

            if (useQueue && qCount <= 0) return;
            ulong tKernel0 = useQueue && maxNs > 0 && lane == 0 ? GTimer.Now() : 0;
            for (int iter = 0; ; iter++)
            {
                int i;
                if (!useQueue)
                {
                    if (iter > 0) break;
                    i = Grid.IdxX;
                }
                else
                {
                    if (lane == 0)
                    {
                        bool stop = iter > 0 && maxNs > 0 && (GTimer.Now() - tKernel0) >= maxNs;
                        sI[14] = !stop && qHead[0] < qCount ? Atomic.Add(ref qHead[0], 1) : -1;
                    }
                    Group.Barrier();
                    int ii = sI[14];
                    if (ii < 0 || ii >= qCount) break;
                    i = qIdx[ii];
                }
                int wb = i * Nav.WBN;
                ulong tn0 = t.NT.Length > 1 && lane == 0 ? GTimer.Now() : 0;   // [計測]

                // ── 頭 1 (lane 0): 検査と層番号の共有 (BuildHd を 32 本で回すため・RunSt はグローバル直参照で .local 退避ゼロ) ──
                if (lane == 0)
                {
                    sI[0] = 0;
                    if (t.Stat[i] != Drv.StNav) sI[0] = 1;
                    else
                    {
                        ref RunSt rsL = ref runs[i];
                        rsL.ev.stuck = 0;   // DoNavigate: _eventStuckCount = 0
                        if (rsL.map.layoutIdx < 0)
                        {
                            rsL.drv.act = Drv.AfterAct(ref rsL, Drv.Stop(ref rsL, Drv.SUnported, Drv.UNoMap));
                            t.Stat[i] = Drv.BackStat(ref rsL); sI[0] = 1;
                        }
                        else
                        {
                            sI[3] = rsL.map.layoutIdx * MLI.Stride;
                            sI[2] = rsL.drv.navLayout != rsL.map.layoutIdx ? 1 : 0;
                        }
                    }
                }
                Group.Barrier();
                if (sI[0] != 0) { if (!useQueue) return; continue; }

                int bL = sI[3];
                int eL = (bL / MLI.Stride) * Nav.E_Stride;
                int nL = ML[bL + MLI.NodeCount];
                if (sI[2] != 0)
                {
                    // 層が変わった時だけ全点対歩数表を 32 本並列で計算し、 sWB と WB の両方へ書く
                    Bytes56 hd = default;
                    for (int src = lane; src < nL; src += Lanes)
                    {
                        FreeMapGpu.HopsFrom(ML, bL, src, ref hd);
                        for (int v = 0; v < nL; v++)
                        {
                            byte hv = (byte)Bytes56.Get(ref hd, v);
                            sWB[src * 50 + v] = hv;
                            WB[wb + src * 50 + v] = hv;
                        }
                    }
                }
                else
                {
                    for (int idx = lane; idx < nL * 50; idx += Lanes) sWB[idx] = WB[wb + idx];
                }
                Group.Barrier();

                // ── 頭 2 + 嵐の見方 (lane 0): NavInputs・ObserveFoe・回復・BuildSv ──
                if (lane == 0)
                {
                    ref RunSt rsL = ref runs[i];
                    ref NavSt nsL = ref sNs[0];
                    nsL = rsL.drv.nav;
                    int b = bL, e = eL, n = nL;
                    if (sI[2] != 0)
                    {
                        NavBot.Begin(ref nsL);
                        rsL.drv.navLayout = rsL.map.layoutIdx;
                        rsL.drv.curNode = rsL.map.me;   // 層の頭の CurrentNode = 出発点 (前哨基地)
                    }
                    Drv.NavInputs(ref rsL, ref nsL, ref t, i);
                    int at = rsL.map.me;
                    if (!FreeMapGpu.Bit(nsL.visited, at)) { nsL.visited = FreeMapGpu.SetBit(nsL.visited, at); nsL.sinceProgress = 0; } else nsL.sinceProgress++;
                    // 係数 (perks) は前の操作の時のまま決める (本物は RunFreeMapOp の頭でだけ SetPerks・GameManager.FreeMap.cs:162)
                    ObserveFoeS(ML, sWB, b, ref rsL, ref nsL);
                    Nav.PushTrail(ref nsL, at);
                    if (++nsL.actions > 2 * NavBot.MaxActions)
                    {
                        rsL.drv.nav = nsL; rsL.drv.done = 1; rsL.drv.outcome = 3;   // Finish(Deadlock)
                        rsL.drv.act = Drv.AfterAct(ref rsL, Drv.ANone);
                        t.Stat[i] = Drv.BackStat(ref rsL); sI[0] = 1;
                    }
                    else
                    {
                        // 回復 (Consumables.TryUseBestHeal を危険度まで)
                        float danger = Drv.FightBudgetDanger(ref rsL, DT, nsL.floorHit);
                        for (int g = 0; g < 32; g++) if (!Drv.TryUseBestHeal(ref rsL, DT, danger)) break;
                        rsL.tile.bossNear = 0;

                        int start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
                        SvSt sv = default;
                        if (ML[b + MLI.Storm] != 0)
                        {
                            sv.active = 1; sv.floor = ML[b + MLI.Floor]; sv.points = rsL.map.instability;
                            sv.phase1At = FreeMapGpu.InstabilityPhase1At(sv.floor);
                            int wk = ML[b + MLI.Weather];
                            int hailCut = (rsL.map.perksMask & 4) != 0 ? 1 : 0;
                            int hpAt = sv.floor == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp;
                            sv.stepHp = wk == (int)WeatherKind.Hail ? (hpAt + FreeMapParams.StormHailHp - hailCut > 0 ? hpAt + FreeMapParams.StormHailHp - hailCut : 0) : hpAt;
                            sv.snow = wk == (int)WeatherKind.Snow ? 1 : 0;
                            sv.sand = wk == (int)WeatherKind.Sand ? 1 : 0;
                            sv.sandActive = (sv.sand != 0 && (rsL.map.perksMask & 2) == 0) ? 1 : 0;
                            ulong ssm = 0UL;
                            if (sv.sandActive != 0)
                                for (int k = 0; k < n; k++)
                                    if (FreeMapGpu.InStormNow(ML, b, ref rsL.map, k)) ssm |= 1UL << k;
                            sv.sandStormMask = ssm;
                            ulong known = rsL.map.rev0;
                            int boss = -1;
                            for (int k = 0; k < n; k++)
                                if (FreeMapGpu.Bit(known, k) && FreeMapGpu.NodeType(ML, b, k) == (int)TileType.Boss) boss = k;
                            sv.boss = boss;
                            ulong resM = 0, looseM = 0, anyM = 0;
                            if (boss >= 0) { resM = 1UL << boss; looseM = resM; anyM = resM; }
                            else
                            {
                                for (int k = 0; k < n; k++)
                                {
                                    if (FreeMapGpu.Bit(known, k) || k == start) continue;
                                    anyM |= 1UL << k;
                                    if (Ring(NE, e, k) != 0 || FreeMapGpu.Deg(ML, b, k) < 2 || InTerr(ML, b, k)) continue;
                                    looseM |= 1UL << k;
                                    int h = SHd(sWB, start, k);
                                    if (h != Inf && h >= FreeMapParams.StormBossMinHops) resM |= 1UL << k;
                                }
                            }
                            sv.candMask = resM != 0 ? resM : looseM != 0 ? looseM : anyM;
                            int nc0 = 0;
                            for (int k = 0; k < n; k++) if (FreeMapGpu.Bit(sv.candMask, k)) { sSvc[nc0] = (byte)k; nc0++; }
                            sv.nCand = nc0;
                            double bx, by, r3;
                            if (boss >= 0) { bx = PosX(ML, b, boss); by = PosY(ML, b, boss); r3 = FinalRadAt(NE, e, boss); }
                            else
                            {
                                double x = 0, y = 0, rr = 0;
                                for (int k = 0; k < nc0; k++) { int c = sSvc[k]; x += PosX(ML, b, c); y += PosY(ML, b, c); rr += FinalRadAt(NE, e, c); }
                                int cn = nc0 > 1 ? nc0 : 1;
                                bx = x / cn; by = y / cn; r3 = rr / cn;
                            }
                            double c2x = bx, c2y = by;
                            int t0 = sv.points - sv.phase1At;
                            int ph = t0 < 0 ? 0 : t0 < Len1 ? 1 : t0 < Len1 + Len2 ? 2 : t0 < P4 ? 3 : 4;
                            if (ph >= 1 && ph <= 3)
                            {
                                double gx = PosX(ML, b, goal), gy = PosY(ML, b, goal);
                                double tc2x = gx + Wd(ML, b + MLI.StormOffXLo), tc2y = gy + Wd(ML, b + MLI.StormOffYLo);
                                RingAtS(ML, b, t0, tc2x, tc2y, gx, gy, Wd(ML, b + MLI.FinalRadLo), out double cNx, out double cNy, out _);
                                double c0x = FreeMapParams.Width / 2.0, c0y = FreeMapParams.Height / 2.0;
                                if (ph == 2)
                                {
                                    double u = (double)(t0 - Len1) / Len2;
                                    if (u > 1e-9) { double kk = 1.0 / u; c2x = c0x + (cNx - c0x) * kk; c2y = c0y + (cNy - c0y) * kk; if (boss < 0) { bx = c2x; by = c2y; } }
                                }
                                else if (ph == 3 && boss >= 0)
                                {
                                    double u = (double)(t0 - (Len1 + Len2)) / Len3;
                                    if (u < 1 - 1e-9) { double kk = 1.0 / (1 - u); c2x = (cNx - bx * u) * kk; c2y = (cNy - by * u) * kk; }
                                    else { c2x = bx; c2y = by; }
                                }
                            }
                            sv.c2x = c2x; sv.c2y = c2y; sv.bx = bx; sv.by = by; sv.r3 = r3;
                        }
                        sSv[0] = sv;
                    }
                }
                Group.Barrier();
                if (sI[0] != 0) { if (!useQueue) return; continue; }

                if (sSv[0].active != 0)
                {
                    SvSt sv = sSv[0];
                    for (int tt = lane; tt < P4; tt += Lanes)
                    {
                        RingAtS(ML, bL, tt, sv.c2x, sv.c2y, sv.bx, sv.by, sv.r3, out double cx, out double cy, out double r);
                        ulong m = 0;
                        for (int k = 0; k < nL; k++)
                        {
                            if (k == sv.boss) continue;
                            double dx = PosX(ML, bL, k) - cx, dy = PosY(ML, bL, k) - cy;
                            if (Math.Sqrt(dx * dx + dy * dy) > r) m |= 1UL << k;
                        }
                        sSmask[tt] = m;
                    }
                    for (int k = lane; k < nL; k += Lanes)
                    {
                        int v;
                        if (sv.boss >= 0) v = SHd(sWB, sv.boss, k);
                        else
                        {
                            double sm = 0; int cnt = 0;
                            for (int q = 0; q < sv.nCand; q++) { int d = SHd(sWB, sSvc[q], k); if (d != Inf) { sm += d; cnt++; } }
                            v = cnt == 0 ? Inf : (int)Math.Ceiling(sm / cnt - 1e-9);
                        }
                        SetExh(sExh, k, v);
                    }
                }
                Group.Barrier();

                // ── 中盤 (lane 0): 囮罠・行き先 (補給・測量)・MacroTarget の準備 ──
                // sI[6]: 0 = 続ける・2 = 囮罠・3 = 測量 (どちらも済み)。 sI[15]: 補給の点・-2 = 出口へ・-1 = 候補なし・MacroTarget の引数 (sI[1] = 1)
                if (lane == 0)
                {
                    ref RunSt rsL = ref runs[i];
                    ref NavSt nsL = ref sNs[0];
                    SvSt sv = sSv[0];
                    int b = bL, e = eL, n = nL;
                    int at = rsL.map.me, start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
                    sI[1] = 0; sI[6] = 0; sI[2] = -1;
                    int exitHopsAt = sv.active != 0 ? SExh(sExh, at) : SHd(sWB, at, goal);
                    int eta = EtaTurnsS(ML, b, ref rsL);
                    if (eta != Inf && eta <= 3 && !HasLureAt(ref rsL, at) && nsL.lures > 0)
                    {
                        // Consumables.Use(囮罠) → TryPlaceLure (航行中で戦闘中でない) → 消費
                        RunStOps.AddCons(ref rsL, DT[DTI.LureCons], -1);
                        nsL.lures--;
                        TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                        rsL.drv.ev = FreeMapGpu.PlaceLure(ML, b, ref rsL);
                        rsL.map.rev0 |= rsL.map.knownMask;
                        sI[6] = 2;
                    }
                    else
                    {
                        bool hasFoeChase = rsL.map.foeAlive != 0 && rsL.map.foeMode == Chase;
                        bool surveyAffordable = !FreeMapGpu.Bit(nsL.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rsL);
                        bool full = rsL.provision >= rsL.provisionCap;
                        int exitStormHp = 0;
                        if (sv.active != 0)
                        {
                            var exAt = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, at, sv.points);
                            exitStormHp = exAt.reachable != 0 ? (int)Math.Ceiling(exAt.hp - 1e-9) : 0;
                        }
                        int navSup = rsL.provision + rsL.map.freeMovesLeft * FreeMapParams.MoveSupply;
                        int baseStormHp = Nav.StormHpAt(ML[b + MLI.Floor]);
                        int exitSandExtra = (sv.sandActive != 0 && exitHopsAt != Inf && exitStormHp > 0)
                            ? FX.Ceil(FX.Div((float)exitStormHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                            : 0;
                        bool exitOk = exitHopsAt != Inf
                            && (exitStormHp <= 0 || rsL.php > exitStormHp)
                            && navSup + HpWalkStepsAfterStorm(ML, b, ref rsL, exitStormHp) >= exitHopsAt * FreeMapParams.MoveSupply + exitSandExtra + 1;
                        int toGoalAt = sv.active != 0 ? SExh(sExh, at) : SHd(sWB, goal, at);
                        int refuel = full ? NearestRefuelS(ML, sExh, sWB, b, ref rsL, ref nsL, at, at, true, sv.active != 0, toGoalAt)
                                          : NearestRefuelS(ML, sExh, sWB, b, ref rsL, ref nsL, at, at, false, sv.active != 0, Inf);
                        int refuelNeed = refuel >= 0 ? SupplyOnPathS(ML, sWB, b, ref sv, at, refuel, SHd(sWB, at, refuel)) : Inf;
                        bool refuelOk = refuel >= 0 && refuelNeed != Inf && navSup >= refuelNeed;
                        if (refuel < 0 && surveyAffordable && !hasFoeChase && rsL.coins >= FreeMapParams.ProvisionPrice && nsL.actions <= NavBot.MaxActions)
                        {
                            int unknown = 0;
                            for (int k = 0; k < n; k++)
                            {
                                int h = SHd(sWB, at, k);
                                if (!Revealed(ref rsL, k) && h != Inf && h <= FreeMapParams.SurveyRange) unknown++;
                            }
                            if (unknown >= 2 && rsL.map.dead == 0 && rsL.map.contact == 0)
                            {
                                TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                                rsL.drv.ev = FreeMapGpu.Survey(ML, b, ref rsL, RT);
                                rsL.map.rev0 |= rsL.map.knownMask;
                                nsL.surveyAt = FreeMapGpu.SetBit(nsL.surveyAt, at);
                                sI[6] = 3;
                            }
                        }
                        if (sI[6] == 0)
                        {
                            bool toExit = nsL.actions > NavBot.MaxActions || exitHopsAt == Inf || (!exitOk && !refuelOk);
                            if (!toExit && !exitOk && refuelOk) sI[15] = refuel;
                            else if (toExit) sI[15] = -2;
                            else
                            {
                                // MacroTarget の準備 (KernelStepWarp と同じ)
                                int layer = nsL.ord < 0 ? 0 : nsL.ord > 5 ? 5 : nsL.ord;
                                bool useSv = sv.active != 0;
                                int nc = 0; int excl = useSv ? sv.boss : goal;
                                for (int k = 0; k < MacroCandidates; k++)
                                {
                                    int bi = -1, bh = Inf;
                                    for (int q = 0; q < n; q++)
                                    {
                                        if (q == at || q == excl || q == start) continue;
                                        if (FreeMapGpu.Bit(nsL.act, q)) continue;
                                        int h = SHd(sWB, at, q);
                                        if (h == Inf) continue;
                                        bool taken = false;
                                        for (int z = 0; z < nc; z++) if (sCand[z] == q) { taken = true; break; }
                                        if (taken) continue;
                                        if (h < bh) { bh = h; bi = q; }
                                    }
                                    if (bi < 0) break;
                                    sCand[nc] = (byte)bi; nc++;
                                }
                                if (nc == MacroCandidates && nsL.lastTarget >= 0 && nsL.lastTarget < n
                                    && nsL.lastTarget != at && nsL.lastTarget != excl && nsL.lastTarget != start
                                    && !FreeMapGpu.Bit(nsL.act, nsL.lastTarget) && SHd(sWB, at, nsL.lastTarget) != Inf)
                                {
                                    bool hasLast = false;
                                    for (int z = 0; z < nc; z++) if (sCand[z] == nsL.lastTarget) { hasLast = true; break; }
                                    if (!hasLast) sCand[MacroCandidates - 1] = (byte)nsL.lastTarget;
                                }
                                if (nc == 0) sI[15] = -1;
                                else
                                {
                                    var start0 = new MacroSim
                                    {
                                        hp = rsL.pmax > 0 ? (float)rsL.php / rsL.pmax : 1f,
                                        coins = rsL.coins,
                                        supply = rsL.provision + rsL.map.freeMovesLeft * FreeMapParams.MoveSupply,
                                        cap = rsL.provisionCap,
                                        toil = nsL.toil0,
                                        pts = useSv ? (float)sv.points : 0f,
                                    };
                                    Nav.StormCtx ctx = default;
                                    float exit0 = 0f;
                                    if (useSv)
                                    {
                                        Nav.MakeCtx(NE, NF, e, ref nsL, ref rsL, layer, out ctx);
                                        start0.hpTail = 1; start0.trackVar = 1;
                                        Nav.Est e0 = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, at, RoundToInt(start0.pts));
                                        exit0 = Nav.ExitCost(ref ctx, e0, ref start0);
                                    }
                                    sCtx[0] = ctx;
                                    int nShops = 0;
                                    for (int q = 0; q < n; q++)
                                    {
                                        if (FreeMapGpu.Bit(nsL.act, q) || !Revealed(ref rsL, q)) continue;
                                        if (FreeMapGpu.NodeType(ML, b, q) != (int)TileType.Shop) continue;
                                        if (nShops < 24) { sShops[nShops] = (byte)q; nShops++; } else rsL.runOver = 8;
                                    }
                                    float reserve = rsL.pmax * (Nav.LayerHasBoss(ML, b, goal) ? 0.75f : 0.25f);
                                    for (int q = 0; q < nc; q++)
                                    {
                                        int c = sCand[q];
                                        sCandTy[q] = (byte)FreeMapGpu.NodeType(ML, b, c);
                                        Nav.Look lk2 = Nav.LookOf(ML, NE, b, e, ref rsL, c);
                                        sLook[q * 3] = lk2.mean; sLook[q * 3 + 1] = lk2.lose; sLook[q * 3 + 2] = lk2.sd;
                                    }
                                    for (int k = 0; k < nShops; k++)
                                    {
                                        int ci = -1;
                                        for (int q = 0; q < nc; q++) if (sCand[q] == sShops[k]) { ci = q; break; }
                                        sShopCi[k] = (sbyte)ci;
                                    }
                                    int nextLayer = layer + 1;
                                    float carryW = nextLayer < 6 && rsL.pmax > 0 ? NF[Nav.F_HpPer10 + nextLayer] * NF[Nav.F_Ten] * NF[Nav.F_Five] / (FreeMapParams.MoveSupply * (float)rsL.pmax) : 0f;
                                    int freeSupply = rsL.map.freeMovesLeft * FreeMapParams.MoveSupply;
                                    float carry0 = Carry(start0.supply, useSv ? SExh(sExh, at) : SHd(sWB, goal, at), carryW, freeSupply, rsL.provisionCap);

                                    float snowB = NF[Nav.F_Snow];
                                    float wHpB = NF[Nav.F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[Nav.F_D6Mul] : 1f);
                                    if (snowB > 0f && layer <= 2) wHpB *= Clamp(1f - 0.30f * snowB, 0.45f, 1f);
                                    float wItemB = NF[Nav.F_Item + layer] * (snowB > 0f ? 1f + 0.18f * (4 - layer > 0 ? 4 - layer : 0) * snowB : 1f);
                                    float wGoldB = wItemB / NF[Nav.F_Price + layer] * NF[Nav.F_GoldDisc];
                                    float vaneB = nsL.vane != 0 ? Max(0f, 8f) * wGoldB : 0f;
                                    bool canPrune = wHpB >= 0f && wGoldB >= 0f && (!useSv || ctx.bounds != 0) && nsL.noPrune == 0;
                                    float shopCoef = Max(0f, wItemB / Max(1f, NF[Nav.F_Price + layer]) - wGoldB);
                                    float deathMulB = Clamp(0.8f / Max(0.05f, Max(1f, start0.hp)), 0.5f, 4f);
                                    int shopMask = 0;
                                    for (int q = 0; q < nc && canPrune; q++)
                                    {
                                        int c = sCand[q];
                                        bool rev = Revealed(ref rsL, c);
                                        int ty = sCandTy[q];
                                        sIsShop[q] = 0; sUb[q] = 0f;
                                        bool fight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                                        if (fight)
                                        {
                                            double lmean = sLook[q * 3], llose = sLook[q * 3 + 1];
                                            if (!(lmean >= 0.0 && llose >= 0.0)) { canPrune = false; break; }
                                            bool elite = rev && ty == (int)TileType.EliteBattle;
                                            float w = rev ? 1f : NF[Nav.F_UnkW];
                                            float deathMin = llose <= 1.0 && (!useSv || lmean >= 1e-6) ? (float)llose * Nav.Fc.DeathCost * deathMulB : 0f;
                                            float snowAddB = snowB > 0f ? (elite ? 0.25f : 0.18f) * wItemB * snowB : 0f;
                                            sUb[q] = ((elite ? 20f : 10f) * wGoldB + (elite ? NF[Nav.F_EliteDrop] * wItemB : 0f) + snowAddB - wHpB * (float)lmean - deathMin) * w + vaneB * w - NF[Nav.F_StepCost];
                                            continue;
                                        }
                                        float u = 0f;
                                        switch (ty)
                                        {
                                            case (int)TileType.Rest: u = (NF[Nav.F_HpPer10 + layer] * 10f * (layer == D6Layer ? NF[Nav.F_D6Mul] : 1f)) * 0.3f + 0.02f + (snowB > 0f ? 0.25f * wItemB * snowB : 0f); break;
                                            case (int)TileType.Shop: sIsShop[q] = 1; shopMask |= 1 << q; break;
                                            case (int)TileType.Treasure: u = wItemB * (NF[Nav.F_TreasRate] + 0.5f * (1f - NF[Nav.F_TreasRate])); break;
                                            case (int)TileType.Exchange: u = 0.05f; break;
                                            case (int)TileType.Event: case (int)TileType.SupplyDepot: u = 0.02f; break;
                                        }
                                        sUb[q] = u;
                                    }
                                    float goldPerStepB = 20f + (vaneB > 0f ? Max(0f, 8f) : 0f);
                                    float tailB = (useSv ? exit0 : 0f) + Max(0f, carryW * Max(0f, (float)rsL.provisionCap)) - carry0 + 1e-3f;
                                    sI[1] = 1;
                                    sI[4] = at; sI[5] = freeSupply; sI[7] = rsL.pmax; sI[8] = rsL.php; sI[9] = rsL.provisionCap;
                                    sI[10] = nsL.vane; sI[11] = nsL.toilDown; sI[12] = nsL.weaponMats; sI[13] = nsL.toil0;
                                    sI[15] = (nc & 0xFF) | ((nShops & 0xFF) << 8) | ((layer & 0xFF) << 16) | ((canPrune ? 1 : 0) << 24);
                                    sI[16] = shopMask;
                                    sRev[0] = rsL.map.rev0;
                                    sF[0] = exit0; sF[1] = carry0; sF[2] = reserve; sF[3] = carryW; sF[4] = shopCoef; sF[5] = goldPerStepB; sF[6] = tailB;
                                    sF[7] = start0.hp; sF[8] = start0.coins; sF[9] = start0.supply; sF[10] = start0.cap; sF[11] = start0.pts;
                                }
                            }
                        }
                    }
                }
                Group.Barrier();

                // ── 並列 MacroTarget (KernelStepWarp と同じ・RunSt/NavSt をスタックに写さない) ──
                if (sI[6] == 0 && sI[1] != 0)
                {
                    int packed = sI[15];
                    int nc = packed & 0xFF, nShops = (packed >> 8) & 0xFF, layer = (packed >> 16) & 0xFF;
                    bool canPrune = ((packed >> 24) & 1) != 0;
                    int shopMask = sI[16];
                    int b = bL;
                    SvSt sv = sSv[0]; Nav.StormCtx ctx = sCtx[0];
                    int at = sI[4], goal = ML[b + MLI.Goal];
                    bool useSv = sv.active != 0;
                    float exit0 = sF[0], carry0 = sF[1], reserve = sF[2], carryW = sF[3], shopCoef = sF[4], goldPerStepB = sF[5], tailB = sF[6];
                    int freeSupply = sI[5], pmax = sI[7], php = sI[8], provCap = sI[9];
                    int vane = sI[10], toilDown = sI[11], weaponMats = sI[12], toil0 = sI[13];
                    ulong rev0 = sRev[0];
                    MacroSim start0 = default;
                    start0.hp = sF[7]; start0.coins = sF[8]; start0.supply = sF[9]; start0.cap = sF[10]; start0.toil = toil0; start0.pts = sF[11];
                    if (useSv) { start0.hpTail = 1; start0.trackVar = 1; }

                    if (useSv)
                    {
                        int nextTot = nc * nL;
                        for (int idx = lane; idx < nextTot; idx += Lanes)
                        {
                            int ci = idx / nL;
                            int u = idx - ci * nL;
                            sNext[ci * 50 + u] = (byte)SNextStep(ML, sWB, b, u, sCand[ci]);
                        }
                        int tMin = sv.points - sv.phase1At - (vane != 0 ? 15 : 0);
                        if (tMin < -PreSlots) tMin = -PreSlots;
                        if (tMin > P4) tMin = P4;
                        int tCnt = P4 - tMin + 1;
                        int tot = nc * tCnt;
                        for (int idx = lane; idx < tot; idx += Lanes)
                        {
                            int ci = idx / tCnt;
                            int tt = tMin + (idx - ci * tCnt);
                            Nav.Est ex = SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, sCand[ci], sv.phase1At + tt);
                            int slot = ci * ExitSlots + (tt + PreSlots);
                            sExitHp[slot] = ex.reachable != 0 ? ex.hp : -1.0;
                            sExitVar[slot] = ex.hpVar;
                        }
                        Group.Barrier();
                    }

                    bool navOn = hasNu && nu.mode != 0 && nc > 0 && nc + 1 <= UltraNavGpu.ActiveMaxCands(nu.scope);
                    int lastTarget = sNs[0].lastTarget;
                    if (lane < nc)
                    {
                        int i0 = lane;
                        bool ok0 = EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                            goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                            rev0, vane, toilDown, weaponMats, ref sv, ref ctx, at, i0, 0, 0f, start0, out MacroSim s0, out float tot0, out float sc0);
                        sSubBest[i0] = sc0;
                        sD0Sim[i0] = s0;
                        sD0Acc[i0] = tot0;
                        sD0Ok[i0] = (byte)((ok0 ? 1 : 0) | ((ok0 && s0.hp > 0f) ? 2 : 0));
                        if (navOn) sSharedBest[i0] = F2Ord(ok0 ? sc0 : -1e30f);
                    }
                    Group.Barrier();

                    if (!navOn && lane == 0)
                    {
                        float b0 = 0f;
                        for (int i0 = 0; i0 < nc; i0++)
                        {
                            if ((sD0Ok[i0] & 1) == 0) continue;
                            float sc0 = sSubBest[i0];
                            float cmp0 = sc0 + (sCand[i0] == lastTarget && sc0 > 0f ? 0.015f : 0f);
                            if (cmp0 > b0 + 1e-6f) b0 = cmp0;
                        }
                        sSharedBest[0] = F2Ord(b0);
                    }
                    Group.Barrier();

                    int nPairs = nc * (nc - 1);
                    for (int p = lane; p < nPairs; p += Lanes)
                    {
                        int i0 = p / (nc - 1);
                        int r1 = p - i0 * (nc - 1);
                        int i1 = r1 < i0 ? r1 : r1 + 1;
                        float localBest = navOn ? -1e30f : 0f;
                        float hyst = (!navOn && sCand[i0] == lastTarget) ? 0.015f : 0f;
                        if ((sD0Ok[i0] & 2) != 0)
                        {
                            MacroSim s0 = sD0Sim[i0];
                            float acc0 = sD0Acc[i0];
                            int mask0 = 1 << i0;
                            int sbSlot = navOn ? i0 : 0;
                            float sb = Ord2F(sSharedBest[sbSlot]);
                            float pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                            bool desc0 = !canPrune || (acc0 + BoundOf4Mask(sUb, shopMask, nc, mask0, 4, shopCoef * (s0.coins + 4 * goldPerStepB)) + tailB > pruneThr);
                            if (desc0 && EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                rev0, vane, toilDown, weaponMats, ref sv, ref ctx, sCand[i0], i1, mask0, acc0, s0, out MacroSim s1, out float acc1, out float sc1))
                            {
                                if (sc1 > localBest + 1e-6f) { localBest = sc1; Atomic.Max(ref sSharedBest[sbSlot], F2Ord(sc1 + (sc1 > 0f ? hyst : 0f))); }
                                if (s1.hp > 0f)
                                {
                                    int mask1 = mask0 | (1 << i1);
                                    sb = Ord2F(sSharedBest[sbSlot]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                    if (!canPrune || acc1 + BoundOf4Mask(sUb, shopMask, nc, mask1, 3, shopCoef * (s1.coins + 3 * goldPerStepB)) + tailB > pruneThr)
                                    {
                                        int c1 = sCand[i1];
                                        for (int i2 = 0; i2 < nc; i2++)
                                        {
                                            if (((mask1 >> i2) & 1) != 0) continue;
                                            if (!EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                                goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                                rev0, vane, toilDown, weaponMats, ref sv, ref ctx, c1, i2, mask1, acc1, s1, out MacroSim s2, out float acc2, out float sc2)) continue;
                                            if (sc2 > localBest + 1e-6f) { localBest = sc2; Atomic.Max(ref sSharedBest[sbSlot], F2Ord(sc2 + (sc2 > 0f ? hyst : 0f))); }
                                            if (s2.hp <= 0f) continue;
                                            int mask2 = mask1 | (1 << i2);
                                            sb = Ord2F(sSharedBest[sbSlot]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                            if (canPrune && acc2 + BoundOf4Mask(sUb, shopMask, nc, mask2, 2, shopCoef * (s2.coins + 2 * goldPerStepB)) + tailB <= pruneThr) continue;
                                            int c2 = sCand[i2];
                                            for (int i3 = 0; i3 < nc; i3++)
                                            {
                                                if (((mask2 >> i3) & 1) != 0) continue;
                                                if (!EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                                    goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                                    rev0, vane, toilDown, weaponMats, ref sv, ref ctx, c2, i3, mask2, acc2, s2, out MacroSim s3, out float acc3, out float sc3)) continue;
                                                if (sc3 > localBest + 1e-6f) { localBest = sc3; Atomic.Max(ref sSharedBest[sbSlot], F2Ord(sc3 + (sc3 > 0f ? hyst : 0f))); }
                                                if (s3.hp <= 0f) continue;
                                                int mask3 = mask2 | (1 << i3);
                                                sb = Ord2F(sSharedBest[sbSlot]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                                if (canPrune && acc3 + BoundOf4Mask(sUb, shopMask, nc, mask3, 1, shopCoef * (s3.coins + goldPerStepB)) + tailB <= pruneThr) continue;
                                                int c3 = sCand[i3];
                                                float s3ShopB = shopCoef * s3.coins;
                                                for (int i4 = 0; i4 < nc; i4++)
                                                {
                                                    if (((mask3 >> i4) & 1) != 0) continue;
                                                    if (canPrune && acc3 + (((shopMask >> i4) & 1) != 0 ? s3ShopB : sUb[i4]) + tailB <= pruneThr) continue;
                                                    if (!EvalMove(ML, b, NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                                        goal, layer, nShops, useSv, reserve, carryW, freeSupply, pmax, php, provCap, exit0, carry0,
                                                        rev0, vane, toilDown, weaponMats, ref sv, ref ctx, c3, i4, mask3, acc3, s3, out _, out _, out float sc4)) continue;
                                                    if (sc4 > localBest + 1e-6f)
                                                    {
                                                        localBest = sc4;
                                                        Atomic.Max(ref sSharedBest[sbSlot], F2Ord(sc4 + (sc4 > 0f ? hyst : 0f)));
                                                        sb = Ord2F(sSharedBest[sbSlot]); pruneThr = Max(localBest + 1e-6f, sb - hyst - 2e-6f);
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        sSubBest[10 + p] = localBest;
                    }
                    Group.Barrier();

                    if (lane == 0)
                    {
                        float best = 0f; int bestFirst = -1;
                        for (int i0 = 0; i0 < nc; i0++)
                        {
                            int c0 = sCand[i0];
                            float hyst0 = c0 == lastTarget ? 0.015f : 0f;
                            float bi0 = -1e30f;
                            if ((sD0Ok[i0] & 1) != 0)
                            {
                                float sc0 = sSubBest[i0];
                                bi0 = sc0;
                                float cmp0 = sc0 + (sc0 > 0f ? hyst0 : 0f);
                                if (cmp0 > best + 1e-6f) { best = cmp0; bestFirst = c0; }
                            }
                            if ((sD0Ok[i0] & 2) != 0)
                            {
                                int baseP = 10 + i0 * (nc - 1);
                                for (int r1 = 0; r1 < nc - 1; r1++)
                                {
                                    float sc = sSubBest[baseP + r1];
                                    if (sc > bi0 + 1e-6f) bi0 = sc;
                                    float cmp = sc + (sc > 0f ? hyst0 : 0f);
                                    if (cmp > best + 1e-6f) { best = cmp; bestFirst = c0; }
                                }
                            }
                            sSubBest[i0] = bi0;
                        }
                        if (!navOn)
                        {
                            sI[2] = -1;
                            sI[15] = bestFirst;
                        }
                        else
                        {
                            int totalCands, supBestIdx;
                            if ((nu.scope & 1) != 0)
                            {
                                BuildNavV2Features(runs, ML, NE, sWB, sExh, sCand, sCandTy, sLook, sSubBest,
                                    sExitVar.Cast<int>(), sExitHp.Cast<float>(), sSv, nu, i, b, eL, nL, at, goal, nc,
                                    start0.supply, sNs[0].act, best, bestFirst, out totalCands, out supBestIdx);
                                UltraNavGpu.PrepNavState(runs, RT, nu, i, out int nOwned, out int navOver);
                                sI[11] = totalCands;
                                sI[12] = supBestIdx;
                                sI[13] = nOwned;
                                sI[14] = navOver;
                            }
                            else
                            {
                                var sTmpI = sExitVar.Cast<int>();
                                int vnc = 0;
                                for (int i0 = 0; i0 < nc; i0++)
                                    if (sSubBest[i0] > -1e9f) { sTmpI[240 + vnc] = i0; sTmpI[180 + vnc] = sCand[i0]; vnc++; }
                                if (vnc <= 0)
                                {
                                    sI[11] = 0;
                                    sI[2] = -1;
                                    sI[15] = -2;
                                }
                                else
                                {
                                    ulong rRev0 = runs[i].map.rev0;
                                    supBestIdx = vnc;
                                    float supBestVal = 0f;
                                    if (bestFirst >= 0 && best > 1e-6f)
                                    {
                                        for (int vi = 0; vi < vnc; vi++)
                                        {
                                            int orig = sTmpI[240 + vi];
                                            if (sCand[orig] == bestFirst) { supBestIdx = vi; supBestVal = sSubBest[orig]; break; }
                                        }
                                    }
                                    float stormProg = useSv ? (sv.points - sv.phase1At) / 35f : 0f;
                                    int cfBase = i * UltraGpu.FStride + UltraGpu.FS_Cf;
                                    int uoBase = i * UltraGpu.UStride + UltraGpu.US_Cid;
                                    ulong terrMask = FreeMapGpu.TerrMask(ML, b);
                                    for (int vi = 0; vi < vnc; vi++)
                                    {
                                        int ci = sTmpI[240 + vi];
                                        nu.U16[uoBase + vi] = 0;
                                        int cf = cfBase + vi * UWI.Mcd;
                                        for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                                        int c = sCand[ci];
                                        bool rev = FreeMapGpu.Bit(rRev0, c);
                                        int ty = sCandTy[ci];
                                        nu.F[cf + 1] = rev ? 1f : 0f;
                                        if (rev)
                                        {
                                            if (ty == (int)TileType.Battle)           nu.F[cf + 2] = 1f;
                                            else if (ty == (int)TileType.EliteBattle) nu.F[cf + 3] = 1f;
                                            else if (ty == (int)TileType.Shop)        nu.F[cf + 4] = 1f;
                                            else if (ty == (int)TileType.Rest)        nu.F[cf + 5] = 1f;
                                            else if (ty == (int)TileType.Treasure)    nu.F[cf + 6] = 1f;
                                            else if (ty == (int)TileType.Event)       nu.F[cf + 7] = 1f;
                                            else                                      nu.F[cf + 8] = 1f;
                                        }
                                        int hMe = SHd(sWB, at, c);
                                        int hGoal = useSv ? SExh(sExh, c) : SHd(sWB, goal, c);
                                        bool isFight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                                        float fMean = isFight ? (float)sLook[ci * 3] : 0f;
                                        float fLose = isFight ? (float)sLook[ci * 3 + 1] : 0f;
                                        int supNeed = hMe != Inf ? SupplyOnPathS(ML, sWB, b, ref sv, at, c, hMe) : Inf;
                                        bool supOk = hMe != Inf && supNeed != Inf && start0.supply >= supNeed;
                                        bool inTerr = FreeMapGpu.Bit(terrMask, c);
                                        float sub = sSubBest[ci];
                                        bool isBest = vi == supBestIdx;
                                        nu.F[cf + 9]  = (hMe > 20 ? 20 : (hMe < 0 ? 0 : hMe)) / 10f;
                                        nu.F[cf + 10] = hGoal == Inf ? 2.5f : (hGoal > 25 ? 25 : (hGoal < 0 ? 0 : hGoal)) / 10f;
                                        nu.F[cf + 11] = Clamp(fMean, 0f, 2f);
                                        nu.F[cf + 12] = Clamp(fLose, 0f, 1f);
                                        nu.F[cf + 13] = supOk ? 1f : 0f;
                                        nu.F[cf + 14] = inTerr ? 1f : 0f;
                                        nu.F[cf + 15] = useSv ? 1f : 0f;
                                        nu.F[cf + 16] = useSv ? Clamp(stormProg, -1f, 1.5f) : 0f;
                                        nu.F[cf + 17] = Clamp(sub, -5f, 5f);
                                        nu.F[cf + 18] = isBest ? 1f : 0f;
                                        nu.F[cf + 19] = isBest ? 0f : Clamp((sub - supBestVal) * 2f, -10f, -1e-4f);
                                    }
                                    {
                                        nu.U16[uoBase + vnc] = 0;
                                        int cf = cfBase + vnc * UWI.Mcd;
                                        for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                                        int hEx = useSv ? SExh(sExh, at) : SHd(sWB, goal, at);
                                        bool supEx = hEx != Inf && start0.supply >= hEx * FreeMapParams.MoveSupply;
                                        bool isBest = supBestIdx == vnc;
                                        nu.F[cf + 0]  = 1f;
                                        nu.F[cf + 9]  = hEx == Inf ? 2.5f : (hEx > 25 ? 25 : (hEx < 0 ? 0 : hEx)) / 10f;
                                        nu.F[cf + 13] = supEx ? 1f : 0f;
                                        nu.F[cf + 15] = useSv ? 1f : 0f;
                                        nu.F[cf + 16] = useSv ? Clamp(stormProg, -1f, 1.5f) : 0f;
                                        nu.F[cf + 18] = isBest ? 1f : 0f;
                                        nu.F[cf + 19] = isBest ? 0f : Clamp((0f - supBestVal) * 2f, -10f, -1e-4f);
                                    }
                                    totalCands = vnc + 1;
                                    UltraNavGpu.PrepNavState(runs, RT, nu, i, out int nOwned, out int navOver);
                                    sI[11] = totalCands;
                                    sI[12] = supBestIdx;
                                    sI[13] = nOwned;
                                    sI[14] = navOver;
                                    sI[16] = vnc;
                                }
                            }
                        }
                    }
                    if (navOn)
                    {
                        Group.Barrier();
                        if (sI[11] > 0)
                        {
                            UltraNavGpu.ForwardNavWarp(nu.NW, nu.F, i * UltraGpu.FStride, nu.U16, i * UltraGpu.UStride,
                                sI[13], sI[11], sExitHp.Cast<float>(), lane);
                            Group.Barrier();
                            if (lane == 0)
                            {
                                int totalCands = sI[11];
                                int navPick = UltraNavGpu.SelectNavPick(runs, nu, i, totalCands, sI[12], sI[13], sI[14], sExitHp.Cast<int>().SubView(0, 56));
                                var sTmpI = sExitVar.Cast<int>();
                                if ((nu.scope & 1) != 0)
                                {
                                    if (navPick >= 0 && navPick < totalCands)
                                    {
                                        sI[2] = sTmpI[210 + navPick];
                                        sI[15] = sTmpI[180 + navPick];
                                    }
                                    else
                                    {
                                        sI[2] = -1;
                                        sI[15] = -2;
                                    }
                                }
                                else
                                {
                                    int vnc = sI[16];
                                    sI[2] = -1;
                                    sI[15] = navPick >= 0 && navPick < vnc ? sTmpI[180 + navPick] : -2;
                                }
                            }
                        }
                    }
                }
                Group.Barrier();

                // ── 後半 (lane 0): 行き先の決め・S4 の測量・次の 1 歩・書き戻し (Drv.NavStep の後半と DoNav の終わり) ──
                if (lane == 0)
                {
                    ref RunSt rsL = ref runs[i];
                    ref NavSt nsL = ref sNs[0];
                    SvSt sv = sSv[0];
                    int b = bL;
                    int at = rsL.map.me, goal = ML[b + MLI.Goal];
                    int kind = sI[6];
                    if (kind == 0)
                    {
                        bool toExit = false;
                        int target;
                        if (sI[1] != 0) { target = sI[15]; if (target < 0) toExit = true; }
                        else if (sI[15] < 0) { target = -1; toExit = true; }   // -1 候補なし・-2 出口へ
                        else target = sI[15];
                        if (toExit)
                        {
                            if (sv.active == 0) { target = goal; rsL.tile.bossNear = 1; }
                            else
                            {
                                target = sv.boss >= 0 ? sv.boss : SearchTargetS(ML, sWB, b, ref sv, at);
                                if (target < 0) target = goal;
                                rsL.tile.bossNear = sv.boss >= 0 ? 1 : 0;
                            }
                        }
                        bool surveyAffordable = !FreeMapGpu.Bit(nsL.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rsL);
                        bool hasFoeChase = rsL.map.foeAlive != 0 && rsL.map.foeMode == Chase;
                        // S4: 次に向かう点の戦闘名が分からず、 近ければ測量してから決める
                        if (!toExit && target >= 0 && nsL.actions <= NavBot.MaxActions && SHd(sWB, at, target) <= FreeMapParams.SurveyRange && surveyAffordable && !hasFoeChase)
                        {
                            int tt = FreeMapGpu.NodeType(ML, b, target);
                            bool tEnc = FreeMapGpu.Bit(rsL.map.scoutedMask, target) || (target == goal && tt == (int)TileType.Boss);   // GameManager.Floor.cs:260 (boss.encounterRevealed = true)
                            bool unknownFight = !tEnc && (!Revealed(ref rsL, target) || tt == (int)TileType.Battle || tt == (int)TileType.EliteBattle);
                            if (unknownFight && rsL.map.dead == 0 && rsL.map.contact == 0)
                            {
                                TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                                rsL.drv.ev = FreeMapGpu.Survey(ML, b, ref rsL, RT);
                                rsL.map.rev0 |= rsL.map.knownMask;
                                nsL.surveyAt = FreeMapGpu.SetBit(nsL.surveyAt, at);
                                kind = 3;
                            }
                        }
                        if (kind == 0)
                        {
                            bool stalled = nsL.sinceProgress >= 10 || Nav.IsOscillating(ref nsL);
                            if (nsL.detourTarget >= 0 && !IsStillValidTargetS(ML, sWB, b, ref nsL, ref sv, at, goal, nsL.detourTarget)) nsL.detourTarget = -1;
                            if (nsL.stallLockTarget >= 0 && !IsStillValidTargetS(ML, sWB, b, ref nsL, ref sv, at, goal, nsL.stallLockTarget)) nsL.stallLockTarget = -1;
                            if (stalled && rsL.map.foeAlive == 0 && nsL.stallLockTarget < 0)
                            {
                                nsL.stallLockTarget = (target >= 0 && target != at) ? target : goal;
                                nsL.sinceProgress = 0;
                            }
                            if (rsL.map.foeAlive == 0 && nsL.stallLockTarget >= 0)
                                target = nsL.stallLockTarget;

                            int safeFirstStep = sI[2];
                            int h;
                            if (safeFirstStep >= 0 && safeFirstStep != at && FreeMapGpu.HasRoad(ML, b, at, safeFirstStep)
                                && nsL.stallLockTarget < 0 && nsL.detourTarget < 0)
                            {
                                h = safeFirstStep;
                                if (nsL.actions <= NavBot.MaxActions)
                                    h = AvoidFoeStepS(ML, sWB, b, ref rsL, ref nsL, at, target, h);
                            }
                            else
                            {
                                var sTmp = sExitVar.Cast<int>();
                                h = sv.active != 0 ? StormStepS(ML, sExitHp, sTmp, sSmask, sWB, b, ref sv, at, target) : SNextStep(ML, sWB, b, at, target);
                                if (nsL.actions <= NavBot.MaxActions && nsL.stallLockTarget < 0)
                                {
                                    h = TerritoryAwareStepS(ML, sTmp, sSmask, sSvc, sExh, sWB, b, ref rsL, ref nsL, ref sv, at, target, h);
                                    if (nsL.detourTarget < 0 && stalled && rsL.map.foeAlive != 0)
                                    {
                                        nsL.detourTarget = (target >= 0 && target != at) ? target : goal;
                                        nsL.sinceProgress = 0;
                                    }
                                    if (nsL.detourTarget >= 0)
                                    {
                                        int dd = DetourStepS(ML, sTmp, sWB, b, ref rsL, ref nsL, at, nsL.detourTarget);
                                        if (dd >= 0) h = dd;
                                        else h = sv.active != 0 ? StormStepS(ML, sExitHp, sTmp, sSmask, sWB, b, ref sv, at, nsL.detourTarget) : SNextStep(ML, sWB, b, at, nsL.detourTarget);
                                    }
                                    else h = AvoidFoeStepS(ML, sWB, b, ref rsL, ref nsL, at, target, h);
                                }
                            }
                            if (h < 0 || h == at || !FreeMapGpu.HasRoad(ML, b, at, h) || rsL.map.dead != 0 || rsL.map.contact != 0) kind = 4;
                            else
                            {
                                nsL.prevNode = at;
                                nsL.lastTarget = toExit ? -1 : target;
                                TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                                rsL.drv.ev = FreeMapGpu.MoveTo(ML, b, ref rsL, h, RT);
                                rsL.map.rev0 |= rsL.map.knownMask;   // MapManager.SyncFreeKnowledge
                                kind = 1;
                            }
                        }
                    }
                    rsL.drv.nav = nsL;
                    int next = Drv.AMapEv;
                    if (kind == 4) { rsL.drv.done = 1; rsL.drv.outcome = 3; next = Drv.ANone; }   // Finish(Deadlock)
                    rsL.drv.act = Drv.AfterAct(ref rsL, next);
                    t.Stat[i] = Drv.BackStat(ref rsL);
                    if (t.NT.Length > 1) t.NT[i] = (int)((GTimer.Now() - tn0) / 1000UL) + 1;   // [計測] GPUSIM_NAV_TIME: 航行の 1 歩の長さ (µs + 1・0 = 航行しなかった)
                }
                if (!useQueue) return;
                Group.Barrier();
            }
        }

        internal static int ClampInt(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void LookOfMasks(ArrayView<int> ML, ArrayView<int> NE, int b, int e, ulong rev0, ulong scoutedMask, int idx, out double mean, out double lose)
        {
            bool revealed = FreeMapGpu.Bit(rev0, idx);
            int type = FreeMapGpu.NodeType(ML, b, idx);
            int kb;
            bool keyed = false;
            if (!revealed) kb = Nav.E_KindN;
            else
            {
                if (type != (int)TileType.Battle && type != (int)TileType.EliteBattle) { mean = 0.0; lose = 0.0; return; }
                kb = type == (int)TileType.Battle ? Nav.E_KindN : Nav.E_KindE;
                if (FreeMapGpu.Bit(scoutedMask, idx)) { int nb = e + Nav.E_Node + idx * Nav.E_NodeStride; keyed = NE[nb] != 0; }
            }
            if (keyed)
            {
                int nb = e + Nav.E_Node + idx * Nav.E_NodeStride;
                mean = Wd(NE, nb + 1); lose = Wd(NE, nb + 3);
                return;
            }
            if (NE[e + kb] != 0) { mean = Wd(NE, e + kb + 1); lose = Wd(NE, e + kb + 3); }
            else { mean = 0.05; lose = 0.01; }
        }

        internal static void WalkDirectRouteS(ArrayView<int> ML, ArrayView<byte> sWB, ArrayView<float> sTmpF,
            int b, int at, int dest, out int hDirect0, out int hops0, out float pathMean0, out float pathLose0)
        {
            const int O_MEAN = 0, O_LOSE = 50;
            hDirect0 = at;
            hops0 = 0;
            pathMean0 = 0f;
            pathLose0 = 0f;
            if (at == dest) return;
            int cur = at;
            for (int guard = 0; guard < 60 && cur != dest; guard++)
            {
                int nx = SNextStep(ML, sWB, b, cur, dest);
                if (nx == cur) { hops0 = Inf; return; }
                if (cur == at) hDirect0 = nx;
                cur = nx;
                hops0++;
                if (cur != dest)
                {
                    pathMean0 = FX.Add(pathMean0, sTmpF[O_MEAN + cur]);
                    pathLose0 = FX.Sub(1f, FX.Mul(FX.Sub(1f, pathLose0), FX.Sub(1f, sTmpF[O_LOSE + cur])));
                }
            }
            if (cur != dest) hops0 = Inf;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void StepAvoidingFightsS(ArrayView<int> ML, ArrayView<int> sTmpI, ArrayView<float> sTmpF,
            int b, int nCount, int at, int dest, out int hSafe, out int hopsSafe, out float pathMeanSafe, out float pathLoseSafe)
        {
            const int O_TC = 0, O_PEN = 100;
            const int O_MEAN = 0, O_LOSE = 50;
            hSafe = at;
            hopsSafe = Inf;
            pathMeanSafe = 0f;
            pathLoseSafe = 0f;
            if (dest < 0 || dest >= nCount) return;
            if (at == dest) { hopsSafe = 0; return; }
            for (int q = 0; q < nCount; q++) sTmpI[O_TC + q] = Inf;
            sTmpI[O_TC + dest] = 0;
            ulong openMask = 1UL << dest, doneMask = 0UL;
            while (openMask != 0)
            {
                int u = -1, cu = Inf;
                ulong m = openMask;
                while (m != 0)
                {
                    int q = IntrinsicMath.BitOperations.TrailingZeroCount(m);
                    m &= m - 1;
                    int cq = sTmpI[O_TC + q];
                    if (cq < cu) { cu = cq; u = q; }
                }
                if (u < 0 || u == at) break;
                ulong uBit = 1UL << u;
                openMask &= ~uBit;
                doneMask |= uBit;
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (((doneMask >> v) & 1UL) != 0) continue;
                    int stepCost = 1 + (v != at && v != dest ? sTmpI[O_PEN + v] : 0);
                    int c = cu + stepCost;
                    if (c < sTmpI[O_TC + v]) { sTmpI[O_TC + v] = c; openMask |= 1UL << v; }
                }
            }
            int cur = at, steps = 0;
            for (int guard = 0; guard < 60 && cur != dest; guard++)
            {
                int best = cur, bc = Inf;
                int dg = FreeMapGpu.Deg(ML, b, cur);
                for (int k = 0; k < dg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, cur, k);
                    int cv = sTmpI[O_TC + v];
                    if (cv < bc) { bc = cv; best = v; }
                }
                if (best == cur) { hopsSafe = Inf; return; }
                if (cur == at) hSafe = best;
                cur = best;
                steps++;
                if (cur != dest)
                {
                    pathMeanSafe = FX.Add(pathMeanSafe, sTmpF[O_MEAN + cur]);
                    pathLoseSafe = FX.Sub(1f, FX.Mul(FX.Sub(1f, pathLoseSafe), FX.Sub(1f, sTmpF[O_LOSE + cur])));
                }
            }
            hopsSafe = cur == dest ? steps : Inf;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void BuildNavV2Features(ArrayView<RunSt> runs, ArrayView<int> ML, ArrayView<int> NE,
            ArrayView<byte> sWB, ArrayView<byte> sExh, ArrayView<byte> sCand, ArrayView<byte> sCandTy,
            ArrayView<double> sLook, ArrayView<float> sSubBest, ArrayView<int> sTmpI, ArrayView<float> sTmpF,
            ArrayView<SvSt> sSv, NavUltraCtx nu, int runSlot, int b, int e, int nCount, int at, int goal, int nc,
            float startSupply, ulong rAct, float best, int bestFirst, out int totalCands, out int supBestIdx)
        {
            const int O_PEN = 100, O_DIR_FIRST = 150, O_DIR_HOPS = 165, O_CAND_TGT = 180, O_CAND_SAFE = 210, O_VALID = 240;
            const int O_MEAN = 0, O_LOSE = 50, O_DIR_MEAN = 100, O_DEST_MEAN = 115, O_DEST_LOSE = 130, O_SUBS = 145;

            int maxCands = UltraNavGpu.ActiveMaxCands(nu.scope);
            SvSt sv = sSv[0];
            bool useSv = sv.active != 0;
            ulong rRev0 = runs[runSlot].map.rev0;
            ulong rScout = runs[runSlot].map.scoutedMask;

            int vnc = 0;
            for (int k = 0; k < nc; k++)
                if (sSubBest[k] > -1e9f) { sTmpI[O_VALID + vnc] = k; vnc++; }

            supBestIdx = vnc;
            float supBestVal = 0f;
            if (bestFirst >= 0 && best > 1e-6f)
            {
                for (int vi = 0; vi < vnc; vi++)
                {
                    int orig = sTmpI[O_VALID + vi];
                    if (sCand[orig] == bestFirst) { supBestIdx = vi; supBestVal = sSubBest[orig]; break; }
                }
            }

            float stormProg = useSv ? FX.Div((float)(sv.points - sv.phase1At), 35f) : 0f;
            int bossOrGoal = useSv ? sv.boss : goal;

            for (int v = 0; v < nCount; v++)
            {
                int pen = 0; float nMean = 0f, nLose = 0f;
                if (v != at && v != bossOrGoal && !FreeMapGpu.Bit(rAct, v))
                {
                    bool vRev = FreeMapGpu.Bit(rRev0, v);
                    if (!vRev)
                    {
                        LookOfMasks(ML, NE, b, e, rRev0, rScout, v, out double lkm, out double lkl);
                        pen = 1000;
                        nMean = (float)(lkm * 0.7);
                        nLose = (float)(lkl * 0.7);
                    }
                    else
                    {
                        int vTy = FreeMapGpu.NodeType(ML, b, v);
                        if (vTy == (int)TileType.Battle)
                        {
                            LookOfMasks(ML, NE, b, e, rRev0, rScout, v, out double lkm, out double lkl);
                            pen = 1000;
                            nMean = (float)lkm;
                            nLose = (float)lkl;
                        }
                        else if (vTy == (int)TileType.EliteBattle)
                        {
                            LookOfMasks(ML, NE, b, e, rRev0, rScout, v, out double lkm, out double lkl);
                            pen = 4000;
                            nMean = (float)lkm;
                            nLose = (float)lkl;
                        }
                    }
                }
                sTmpI[O_PEN + v] = pen;
                sTmpF[O_MEAN + v] = nMean;
                sTmpF[O_LOSE + v] = nLose;
            }

            int exitDest = useSv ? (sv.boss >= 0 ? sv.boss : SearchTargetS(ML, sWB, b, ref sv, at)) : goal;
            if (exitDest < 0) exitDest = goal;

            int cfBase = runSlot * UltraGpu.FStride + UltraGpu.FS_Cf;
            int uoBase = runSlot * UltraGpu.UStride + UltraGpu.US_Cid;
            ulong terrMask = FreeMapGpu.TerrMask(ML, b);

            for (int vi = 0; vi < vnc; vi++)
            {
                int ci = sTmpI[O_VALID + vi];
                nu.U16[uoBase + vi] = 0;
                int cf = cfBase + vi * UWI.Mcd;
                for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                int c = sCand[ci];
                bool rev = FreeMapGpu.Bit(rRev0, c);
                int ty = sCandTy[ci];
                nu.F[cf + 1] = rev ? 1f : 0f;
                if (rev)
                {
                    if (ty == (int)TileType.Battle)           nu.F[cf + 2] = 1f;
                    else if (ty == (int)TileType.EliteBattle) nu.F[cf + 3] = 1f;
                    else if (ty == (int)TileType.Shop)        nu.F[cf + 4] = 1f;
                    else if (ty == (int)TileType.Rest)        nu.F[cf + 5] = 1f;
                    else if (ty == (int)TileType.Treasure)    nu.F[cf + 6] = 1f;
                    else if (ty == (int)TileType.Event)       nu.F[cf + 7] = 1f;
                    else                                      nu.F[cf + 8] = 1f;
                }
                bool isFight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                float dMean = isFight ? (float)sLook[ci * 3] : 0f;
                float dLose = isFight ? (float)sLook[ci * 3 + 1] : 0f;
                sTmpF[O_DEST_MEAN + vi] = dMean;
                sTmpF[O_DEST_LOSE + vi] = dLose;

                WalkDirectRouteS(ML, sWB, sTmpF, b, at, c,
                    out int hDir0, out int hops0, out float pathMean0, out float pathLose0);
                sTmpI[O_DIR_FIRST + vi] = hDir0;
                sTmpI[O_DIR_HOPS + vi] = hops0;
                sTmpF[O_DIR_MEAN + vi] = pathMean0;

                int hMe = SHd(sWB, at, c);
                int hGoal = useSv ? SExh(sExh, c) : SHd(sWB, goal, c);
                int supNeed = hMe != Inf ? SupplyOnPathS(ML, sWB, b, ref sv, at, c, hMe) : Inf;
                bool supOk = hMe != Inf && supNeed != Inf && startSupply >= supNeed;
                bool inTerr = FreeMapGpu.Bit(terrMask, c);
                float sub = sSubBest[ci];
                sTmpF[O_SUBS + vi] = sub;
                bool isBest = vi == supBestIdx;

                nu.F[cf + 9]  = FX.Div((float)ClampInt(hMe, 0, 20), 10f);
                nu.F[cf + 10] = hGoal == Inf ? 2.5f : FX.Div((float)ClampInt(hGoal, 0, 25), 10f);
                nu.F[cf + 11] = Clamp(FX.Add(dMean, pathMean0), 0f, 2f);
                nu.F[cf + 12] = Clamp(FX.Sub(1f, FX.Mul(FX.Sub(1f, dLose), FX.Sub(1f, pathLose0))), 0f, 1f);
                nu.F[cf + 13] = supOk ? 1f : 0f;
                nu.F[cf + 14] = inTerr ? 1f : 0f;
                nu.F[cf + 15] = useSv ? 1f : 0f;
                nu.F[cf + 16] = useSv ? Clamp(stormProg, -1f, 1.5f) : 0f;
                nu.F[cf + 17] = Clamp(sub, -5f, 5f);
                nu.F[cf + 18] = isBest ? 1f : 0f;
                nu.F[cf + 19] = isBest ? 0f : Clamp(FX.Mul(FX.Sub(sub, supBestVal), 2f), -10f, -1e-4f);

                sTmpI[O_CAND_TGT + vi] = c;
                sTmpI[O_CAND_SAFE + vi] = -1;
            }
            {
                WalkDirectRouteS(ML, sWB, sTmpF, b, at, exitDest,
                    out int hDirEx, out int hopsEx0, out float pathMeanEx0, out float pathLoseEx0);
                sTmpI[O_DIR_FIRST + vnc] = hDirEx;
                sTmpI[O_DIR_HOPS + vnc] = hopsEx0;
                sTmpF[O_DIR_MEAN + vnc] = pathMeanEx0;
                sTmpF[O_DEST_MEAN + vnc] = 0f;
                sTmpF[O_DEST_LOSE + vnc] = 0f;
                sTmpF[O_SUBS + vnc] = 0f;

                nu.U16[uoBase + vnc] = 0;
                int cf = cfBase + vnc * UWI.Mcd;
                for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                int hEx = useSv ? SExh(sExh, at) : SHd(sWB, goal, at);
                bool supEx = hEx != Inf && startSupply >= hEx * FreeMapParams.MoveSupply;
                bool isBest = supBestIdx == vnc;
                nu.F[cf + 0]  = 1f;
                nu.F[cf + 9]  = hEx == Inf ? 2.5f : FX.Div((float)ClampInt(hEx, 0, 25), 10f);
                nu.F[cf + 11] = Clamp(FX.Add(0f, pathMeanEx0), 0f, 2f);
                nu.F[cf + 12] = Clamp(FX.Sub(1f, FX.Mul(FX.Sub(1f, 0f), FX.Sub(1f, pathLoseEx0))), 0f, 1f);
                nu.F[cf + 13] = supEx ? 1f : 0f;
                nu.F[cf + 15] = useSv ? 1f : 0f;
                nu.F[cf + 16] = useSv ? Clamp(stormProg, -1f, 1.5f) : 0f;
                nu.F[cf + 18] = isBest ? 1f : 0f;
                nu.F[cf + 19] = isBest ? 0f : Clamp(FX.Mul(FX.Sub(0f, supBestVal), 2f), -10f, -1e-4f);

                sTmpI[O_CAND_TGT + vnc] = -2;
                sTmpI[O_CAND_SAFE + vnc] = -1;
            }

            totalCands = vnc + 1;
            for (int ci = 0; ci <= vnc && totalCands < maxCands; ci++)
            {
                int hops0 = sTmpI[O_DIR_HOPS + ci];
                float pathMean0 = sTmpF[O_DIR_MEAN + ci];
                if (hops0 == Inf || !(pathMean0 > 1e-4f) || startSupply < hops0 * FreeMapParams.MoveSupply) continue;
                int dest = ci < vnc ? sCand[sTmpI[O_VALID + ci]] : exitDest;
                StepAvoidingFightsS(ML, sTmpI, sTmpF, b, nCount, at, dest,
                    out int hSafe, out int hopsSafe, out float pathMeanSafe, out float pathLoseSafe);
                if (hopsSafe != Inf
                    && hSafe != at
                    && hSafe != sTmpI[O_DIR_FIRST + ci]
                    && FX.Add(pathMeanSafe, 1e-4f) < pathMean0
                    && hopsSafe <= hops0 + 4
                    && startSupply >= hopsSafe * FreeMapParams.MoveSupply)
                {
                    int cfDir = cfBase + ci * UWI.Mcd;
                    int cfSafe = cfBase + totalCands * UWI.Mcd;
                    nu.U16[uoBase + totalCands] = 0;
                    for (int j = 0; j < UWI.Mcd; j++) nu.F[cfSafe + j] = 0f;
                    nu.F[cfSafe + 0] = ci == vnc ? 1.25f : 0.25f;
                    for (int j = 1; j <= 8; j++) nu.F[cfSafe + j] = nu.F[cfDir + j];
                    nu.F[cfSafe + 9] = FX.Div((float)(ci == vnc ? ClampInt(hopsSafe, 0, 25) : ClampInt(hopsSafe, 0, 20)), 10f);
                    nu.F[cfSafe + 10] = nu.F[cfDir + 10];
                    float dMean = sTmpF[O_DEST_MEAN + ci], dLose = sTmpF[O_DEST_LOSE + ci];
                    nu.F[cfSafe + 11] = Clamp(FX.Add(dMean, pathMeanSafe), 0f, 2f);
                    nu.F[cfSafe + 12] = Clamp(FX.Sub(1f, FX.Mul(FX.Sub(1f, dLose), FX.Sub(1f, pathLoseSafe))), 0f, 1f);
                    nu.F[cfSafe + 13] = 1f;
                    nu.F[cfSafe + 14] = nu.F[cfDir + 14];
                    nu.F[cfSafe + 15] = nu.F[cfDir + 15];
                    nu.F[cfSafe + 16] = nu.F[cfDir + 16];
                    float extraStepPen = FX.Mul((float)(hopsSafe - hops0), 0.004f);
                    if (ci < vnc)
                    {
                        float subSafe = FX.Sub(sTmpF[O_SUBS + ci], extraStepPen);
                        nu.F[cfSafe + 17] = Clamp(subSafe, -5f, 5f);
                        nu.F[cfSafe + 18] = 0f;
                        nu.F[cfSafe + 19] = Clamp(FX.Mul(FX.Sub(subSafe, supBestVal), 2f), -10f, -1e-4f);
                    }
                    else
                    {
                        float exSafe = -extraStepPen;
                        nu.F[cfSafe + 17] = 0f;
                        nu.F[cfSafe + 18] = 0f;
                        nu.F[cfSafe + 19] = Clamp(FX.Mul(FX.Sub(exSafe, supBestVal), 2f), -10f, -1e-4f);
                    }
                    sTmpI[O_CAND_TGT + totalCands] = ci < vnc ? sCand[sTmpI[O_VALID + ci]] : -2;
                    sTmpI[O_CAND_SAFE + totalCands] = hSafe;
                    totalCands++;
                }
            }
        }

        // ── 実行口 (未完了層圧縮 + --launch 0.1 秒刻み) ──
        public static int RunGpuWarp(NavVerify.Layers L, float[] nf, double cpuSec, string outFile)
        {
            int n = L.n;
            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dML = dev.Allocate1D(L.ml); using var dNE = dev.Allocate1D(L.ne); using var dNF = dev.Allocate1D(nf); using var dNI = dev.Allocate1D(L.ni);
            using var dRT = dev.Allocate1D(RunTables.RT); using var dTr = dev.Allocate1D(L.trace);
            using var dWS = dev.Allocate1D<int>((long)n * Nav.WSN); using var dWD = dev.Allocate1D<double>((long)n * Nav.WDN); using var dWB = dev.Allocate1D<byte>((long)n * Nav.WBN);
            using var dOut = dev.Allocate1D<int>(n * 8);
            using var dRS = dev.Allocate1D<RunSt>(n); using var dNS = dev.Allocate1D<NavSt>(n);
            using var dAct = dev.Allocate1D<int>(n); using var dActN = dev.Allocate1D<int>(1);
            var kInit = dev.LoadAutoGroupedStreamKernel<Index1D, int, ArrayView<int>, ArrayView<int>, ArrayView<byte>, ArrayView<RunSt>, ArrayView<NavSt>, ArrayView<int>>(NavVerify.KernelInit);
            var kComp = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<NavSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>>(KernelCompact);
            var kStep = dev.LoadStreamKernel<int, ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<float>, ArrayView<int>, ArrayView<double>, ArrayView<byte>, ArrayView<int>, ArrayView<int>, ArrayView<RunSt>, ArrayView<NavSt>, ArrayView<int>>(KernelStepWarp);
            int maxReg = Gpu.MaxRegs;
            if (Environment.GetEnvironmentVariable("GPUSIM_MAXREG") is string mr && mr.Length > 0) maxReg = int.Parse(mr);
            if (maxReg > 0) Gpu.LimitRegisters(kStep, maxReg);

            var sw = Stopwatch.StartNew();
            int ichunk = 512;
            for (int s0 = 0; s0 < n; s0 += ichunk) { kInit(Math.Min(ichunk, n - s0), s0, dML.View, dNI.View, dWB.View, dRS.View, dNS.View, dOut.View); dev.Synchronize(); }

            int maxRows = 0; for (int i = 0; i < n; i++) maxRows = Math.Max(maxRows, Math.Abs(L.trace[i * NavVerify.TStride]));
            double worst = 0;
            int launches = 0;
            int chunk = Bench.Chunk > 0 ? Bench.Chunk : n;
            var zero1 = new int[1];
            var cnt1 = new int[1];
            for (int st = 0; st <= maxRows; st++)
            {
                dActN.CopyFromCPU(zero1);
                kComp(n, dNS.View, dOut.View, dAct.View, dActN.View);
                dActN.CopyToCPU(cnt1);
                int active = cnt1[0];
                if (active == 0) break;
                for (int off = 0; off < active; )
                {
                    int take = Math.Min(chunk, active - off);
                    var sl = Stopwatch.StartNew();
                    kStep(new KernelConfig(take, Lanes), off, dAct.View, dML.View, dNE.View, dNF.View, dWS.View, dWD.View, dWB.View, dRT.View, dTr.View, dRS.View, dNS.View, dOut.View);
                    dev.Synchronize();
                    double sec = sl.Elapsed.TotalSeconds;
                    worst = Math.Max(worst, sec);
                    launches++;
                    off += take;
                    if (Bench.Chunk <= 0)
                    {
                        if (sec > Bench.Target && chunk > 64) chunk = Math.Max(64, chunk / 2);
                        else if (sec < Bench.Target * 0.25 && chunk < n) chunk = Math.Min(n, chunk * 2);
                    }
                }
            }
            Console.WriteLine($"[Flow E] 1 回の起動 最長 {worst:F3} 秒・{launches} 回");
            double gsec = sw.Elapsed.TotalSeconds;
            var o = dOut.GetAsArray1D();
            int ok = 0, bad = 0, steps = 0; var sb = new System.Text.StringBuilder();
            int[] Depths = { 0, 1, 3, 5, 6, 7 };
            for (int i = 0; i < n; i++)
            {
                int nr = L.trace[i * NavVerify.TStride]; if (nr < 0) nr = -nr; steps += nr;
                if (o[i * 8] == 0) ok++;
                else
                {
                    bad++;
                    if (bad <= 8) sb.AppendLine($"層 {i} (深さ {Depths[i % 6]}): 種類 {o[i*8]} 歩 {o[i*8+1]} 欄 {o[i*8+2]} GPU {o[i*8+3]} 本物 {o[i*8+4]} macro {o[i*8+5]} hop {o[i*8+6]} over {o[i*8+7]}");
                }
            }
            var kc = new int[5]; int macroN = 0, stormRows = 0, goalEnd = 0, deadEnd = 0, capEnd = 0;
            for (int i = 0; i < n; i++) { int nr = Math.Abs(L.trace[i * NavVerify.TStride]); for (int r = 0; r < nr; r++) { int o2 = i * NavVerify.TStride + 1 + r * NavBot.TR; kc[L.trace[o2]]++; if (L.trace[o2 + 2] >= 0) macroN++; if (L.trace[o2 + 12] != -2) stormRows++; } int lo = i * NavVerify.TStride + 1 + (nr - 1) * NavBot.TR; if (L.trace[lo] == 4) capEnd++; else if (((L.trace[lo + 9] >> 15) & 1) != 0) deadEnd++; else goalEnd++; }
            Console.WriteLine($"[Flow E] 歩の内訳: 移動 {kc[1]}・囮罠 {kc[2]}・測量 {kc[3]}・終わり (動けない・上限) {kc[4]}・MacroTarget を評価した歩 {macroN}・嵐の見方がある歩 {stormRows}・層の終わり: 終点 {goalEnd} / 死 {deadEnd} / 行動の上限 {capEnd}");
            string line = $"[Flow E] {n} 層・{steps} 歩: 一致 {ok} / 不一致 {bad}・GPU {gsec:F2} 秒 ({n / gsec:F1} 層/秒)・本物 {cpuSec:F1} 秒 ({n / Math.Max(cpuSec, 1e-9):F1} 層/秒)";
            Console.WriteLine(line); Console.Write(sb.ToString());
            File.WriteAllText(outFile, line + Environment.NewLine + sb, new System.Text.UTF8Encoding(false));
            return bad == 0 ? 0 : 1;
        }
    }
}
