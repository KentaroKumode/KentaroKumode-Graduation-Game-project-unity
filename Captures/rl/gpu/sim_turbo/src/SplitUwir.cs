// Option ④: Split-Phase Parallel Reroll-EV + Batched TensorCore cuBLAS UWIR Engine.
// Default (GPUSIM_SPLIT_UWIR=0 / unset): completely bypassed -> 100% 1-bit parity with untouched sim_neon.
// GPUSIM_SPLIT_UWIR=fp32 (or 1): cuBLAS CUBLAS_COMPUTE_32F (exact FP32) + parallel 1-warp-per-multiset Reroll-EV.
// GPUSIM_SPLIT_UWIR=tf32: cuBLAS CUBLAS_COMPUTE_32F_FAST_TF32 (Ada/Blackwell TensorCore) + parallel Reroll-EV.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using AutoTest;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using CombatSystem;

namespace GpuSim
{
    public enum SplitUwirMode
    {
        Off = 0,
        Fp32 = 1,
        Tf32 = 2,
    }

    public static partial class AxReroll
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SplitFreeLeft(ref St s, ArrayView<int> T) => FreeLeft(ref s, T);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SplitCost(ref St s, int n, int nth, ArrayView<int> T) => Cost(ref s, n, nth, T);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float SplitRolePips(ref St s, ArrayView<int> T, int nd, bool straight) => RolePips(ref s, T, nd, straight);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float SplitChargeUtility() => ChargeUtility;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float SplitHeavyLine() => HeavyLine;

        /// <summary>Evaluates cheap prefix of WantsCore without running BestAndExpected.
        /// Returns: 0 = supWant false, 1 = supWant true, -1 = keyTurn (must compute supWant from (cur, ev) using costK).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int SplitWantsCheap(ref St s, int enemy, ArrayView<int> T, int nd, int atk, out int costKOut)
        {
            costKOut = 0;
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            int d0 = s.rd0, d1 = nd > 1 ? s.rd1 : 0, d2 = nd > 2 ? s.rd2 : 0, sum = d0 + d1 + d2;
            int mhp = s.pmax > 1 ? s.pmax : 1;
            bool heavyNow = atk > sum || atk * 5 >= mhp;
            bool gauge = BossFx.Enabled(ref s);
            int toH = BossFx.ToHeavy(ref s, T, eb, s.turn);
            bool decNow = s.epDisabled <= 0 && s.decreeArmed != 0;
            bool keyTurn = (gauge && (s.bDown != 0 || toH == 0)) || decNow;
            bool saveTurn = gauge && !keyTurn && (toH == 1 || toH == 2);
            if (s.rrTurn >= (heavyNow || keyTurn ? MaxPerTurn + 1 : MaxPerTurn)) return 0;
            float meanFace = CombatBridge.AvgFace(ref s, T);
            bool straight = s.dieK == AxDie.K_Straight;
            if (!decNow && AxRole.RoleOf(nd, Chal.RoleDie(s.chal.slothPack, 0, d0), Chal.RoleDie(s.chal.slothPack, 1, d1), Chal.RoleDie(s.chal.slothPack, 2, d2), straight, false) >= 0) return 0;
            int nth = s.rrCombat + 1;
            if (keyTurn)
            {
                int costK = Cost(ref s, nd, nth, T);
                if (s.charge < costK) return 0;
                costKOut = costK;
                return -1;
            }
            if (heavyNow && sum < atk && (float)sum < FX.Mul(FX.Mul(meanFace, (float)nd), HeavyLine))
                return s.charge >= Cost(ref s, nd, nth, T) ? 1 : 0;
            if ((float)sum >= FX.Add(FX.Mul(meanFace, (float)nd), RolePips(ref s, T, nd, straight))) return 0;
            int cost = Cost(ref s, nd, nth, T);
            int reserve = Reserve + (saveTurn ? Cost(ref s, nd, nth + 1, T) : 0);
            return s.charge - reserve >= cost ? 1 : 0;
        }
    }

    public static partial class AxCrit
    {
        internal const int SplitBAim = BAim;
    }

    public static partial class AxTerm
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SplitWireApplyPick(ref St s, ArrayView<int> T, int lane, int nd, int d0, int d1, int d2,
            ref int atk, ref int atkPreDef, bool ignoresGuard, int atkPenalty, bool berserkMul,
            ref Pk board, int m, int tb, ref TEnv env, ref TEnv envB, int pick,
            out int blockSum, out int itemBlockAtWiring, out int guardPct)
        {
            WireApplyPick(ref s, T, lane, nd, d0, d1, d2, ref atk, ref atkPreDef, ignoresGuard, atkPenalty, berserkMul,
                ref board, m, tb, ref env, ref envB, pick, out blockSum, out itemBlockAtWiring, out guardPct);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int SplitBlkCap0(ArrayView<int> T, ref St s, ref Pk board, int m)
        {
            int blkCap0 = 0;
            for (int sl = 0; sl < m; sl++)
            {
                if (((s.vStop >> sl) & 1) != 0) continue;
                int gg = Glob(ref s, PG(ref board, sl));
                int gk = CF(T, gg, CF_Kind);
                if (gk == (int)TerminalKind.Block || gk == (int)TerminalKind.Support || CF(T, gg, CF_Eff) == E_Fork)
                {
                    int gc = CF(T, gg, CF_Cap);
                    blkCap0 += gc > 0 ? gc : 1;
                }
            }
            return blkCap0;
        }

        const ulong NonPureEffMaskLo =
            (1UL << E_Deathwish) | (1UL << E_Oscillator) | (1UL << E_Ground) | (1UL << E_Parry) |
            (1UL << E_Breaker) | (1UL << E_Capacitor) | (1UL << E_Arrester) | (1UL << E_Amplifier) |
            (1UL << E_VacuumTube) | (1UL << E_Resonator) | (1UL << E_Foundry) | (1UL << E_Coolant) |
            (1UL << E_Mains) | (1UL << E_Sight) | (1UL << E_VitalRead) | (1UL << E_BloodTap) |
            (1UL << E_BigDischarge) | (1UL << E_ShieldPush) | (1UL << E_ReliefValve) |
            (1UL << E_Copier) | (1UL << E_BurnOut) | (1UL << E_Reload);
        const ulong NonPureEffMaskHi =
            (1UL << (E_Gear - 64)) | (1UL << (E_ReloadStand - 64)) | (1UL << (E_CommandArrow - 64));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool SplitIsPureEffect(int eff)
            => (uint)eff < 64u ? ((NonPureEffMaskLo >> eff) & 1UL) == 0UL
             : (uint)eff < 128u && ((NonPureEffMaskHi >> (eff - 64)) & 1UL) == 0UL;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int SplitGetBlkMask(ulong b0, ulong b1, ulong b2, ulong b3, int sl)
        {
            ulong w = (sl & 12) == 0 ? b0 : (sl & 12) == 4 ? b1 : (sl & 12) == 8 ? b2 : b3;
            return (int)((w >> ((sl & 3) << 4)) & 0xFFFFUL);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void SplitSetBlkMask(ref ulong b0, ref ulong b1, ref ulong b2, ref ulong b3, int sl, int mask)
        {
            ulong v = (ulong)(uint)(mask & 0xFFFF) << ((sl & 3) << 4);
            int g = sl >> 2;
            if (g == 0) b0 |= v;
            else if (g == 1) b1 |= v;
            else if (g == 2) b2 |= v;
            else b3 |= v;
        }

        /// <summary>Computes 100% bit-exact duplicate-slot symmetry masks for board slots 0..m-1 (m <= 16).
        /// For any slot sl with an earlier identical unstopped slot p = dupPrev[sl], pruning sl when p is unused
        /// (and no blocking slot in blkMask[sl] is plugged) or swapping p &lt;-&gt; sl when swapOk[sl] is set preserves
        /// the exact IEEE-754 EvalOne result and strictly reduces wiring code (preserving exact tie-breaking).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SplitPrepDupMasks(
            ArrayView<int> T, ref St s, ref Pk board, int m, int gearPip, int cbFlags,
            out ulong dupPrev, out int dupMask, out int swapOk,
            out ulong blk0, out ulong blk1, out ulong blk2, out ulong blk3)
        {
            dupPrev = 0UL;
            dupMask = 0;
            swapOk = 0;
            blk0 = 0UL; blk1 = 0UL; blk2 = 0UL; blk3 = 0UL;
            if (m <= 1 || m > 16) return;

            bool hitOrderMatters = s.bf != 0 || (cbFlags & AxCrit.SplitBAim) != 0;
            bool cfMatters = s.cf != 0;

            for (int sl = 1; sl < m; sl++)
            {
                if (((s.vStop >> sl) & 1) != 0) continue;
                int loc = PG(ref board, sl);
                int g = Glob(ref s, loc);
                if (CF(T, g, CF_Cap) <= 0) continue;

                int p = -1;
                for (int q = sl - 1; q >= 0; q--)
                {
                    if (((s.vStop >> q) & 1) != 0) continue;
                    if (PG(ref board, q) == loc) { p = q; break; }
                }
                if (p < 0) continue;

                dupMask |= 1 << sl;
                dupPrev |= (ulong)(uint)p << (4 * sl);

                int eff = CF(T, g, CF_Eff);
                int kind = CF(T, g, CF_Kind);
                int cost = CF(T, g, CF_Cost);
                int fl = CF(T, g, CF_Flags);
                bool pureSl = cost == 0
                    && (fl & FL_Disp) == 0
                    && (gearPip == 0 || (fl & FL_Basic) != 0)
                    && SplitIsPureEffect(eff);

                int bm = 0;
                for (int x = p + 1; x < sl; x++)
                {
                    if (((s.vStop >> x) & 1) != 0) continue;
                    int gx = Glob(ref s, PG(ref board, x));
                    if (CF(T, gx, CF_Cap) <= 0) continue;
                    if (!pureSl)
                    {
                        bm |= 1 << x;
                        continue;
                    }
                    int effX = CF(T, gx, CF_Eff);
                    int kindX = CF(T, gx, CF_Kind);
                    if (effX == E_Foundry || effX == E_Reload || effX == E_ReloadStand || effX == E_CommandArrow
                        || (hitOrderMatters && kind == KAttack && kindX == KAttack)
                        || (cfMatters && (kind == KAttack || kind == KBlock) && (kindX == KAttack || kindX == KBlock)))
                    {
                        bm |= 1 << x;
                    }
                }
                if (bm != 0) SplitSetBlkMask(ref blk0, ref blk1, ref blk2, ref blk3, sl, bm);

                if (pureSl
                    && !(hitOrderMatters && kind == KAttack)
                    && !(cfMatters && (kind == KAttack || kind == KBlock)))
                {
                    swapOk |= 1 << sl;
                }
            }
        }

        /// <summary>Lean max-utility-only wiring evaluator for KernelRerollEvalMultisets: skips okAll/cntAll/me/best/dbg/tAnyA/tUnp/tBestGp
        /// and applies 100% bit-exact duplicate-slot symmetry pruning.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float SplitChooseMaxOnly(
            ArrayView<int> T, ref SuperWire.BT b, ref Pk board, int m,
            ulong caps, bool hasTgt, int gearPip, bool smBase,
            ulong dupPrev, int dupMask, int swapOk, ulong blk0, ulong blk1, ulong blk2, ulong blk3,
            int nd, int d0, int d1, int d2,
            int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
            int lane, ref St s)
        {
            const int Lanes = 32;
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            float bestU = float.NegativeInfinity;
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
            int inv = SuperWire.DecodeInv(radix), wb = 0, cnt = 0;
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            bool more = true;
            for (int rb = 0; more; rb += Lanes)
            {
                int code = -1;
                for (;;)
                {
                    if (wb >= total) { more = false; break; }
                    int cd = wb + lane;
                    SuperWire.DecodeFast(cd, radix, inv, nd, out int q0, out int q1, out int q2);
                    bool okLane = (cd < total)
                        & ((q0 < 0) | (1 + (q1 == q0 ? 1 : 0) + (q2 == q0 ? 1 : 0) <= (int)((caps >> (4 * (q0 < 0 ? 0 : q0))) & 15)))
                        & ((q1 < 0) | (1 + (q0 == q1 ? 1 : 0) + (q2 == q1 ? 1 : 0) <= (int)((caps >> (4 * (q1 < 0 ? 0 : q1))) & 15)))
                        & ((q2 < 0) | (1 + (q0 == q2 ? 1 : 0) + (q1 == q2 ? 1 : 0) <= (int)((caps >> (4 * (q2 < 0 ? 0 : q2))) & 15)))
                        & ((maxW <= 0) | ((q0 >= 0 ? 1 : 0) + (q1 >= 0 ? 1 : 0) + (q2 >= 0 ? 1 : 0) <= maxW));
                    if (okLane)
                    {
                        bool missQ = ((q0 >= 0) & (((mm0 >> (q0 < 0 ? 0 : q0)) & 1) != 0))
                                   | ((nd >= 2) & (q1 >= 0) & (((mm1 >> (q1 < 0 ? 0 : q1)) & 1) != 0))
                                   | ((nd == 3) & (q2 >= 0) & (((mm2 >> (q2 < 0 ? 0 : q2)) & 1) != 0));
                        bool dupQ = missQ
                                  | ((nd >= 2) & (d0 == d1) & (q0 > q1))
                                  | ((nd == 3) & (((d0 == d2) & (q0 > q2)) | ((d1 == d2) & (q1 > q2))));
                        if (dupQ) okLane = false;
                        else if (dupMask != 0)
                        {
                            int used = (q0 >= 0 ? (1 << q0) : 0) | (q1 >= 0 ? (1 << q1) : 0) | (q2 >= 0 ? (1 << q2) : 0);
                            if (q0 >= 0 && ((dupMask >> q0) & 1) != 0)
                            {
                                int p = (int)((dupPrev >> (4 * q0)) & 15);
                                if ((used & SplitGetBlkMask(blk0, blk1, blk2, blk3, q0)) == 0)
                                {
                                    if (((used >> p) & 1) == 0 || ((swapOk >> q0) & 1) != 0) okLane = false;
                                }
                            }
                            if (okLane && q1 >= 0 && q1 != q0 && ((dupMask >> q1) & 1) != 0)
                            {
                                int p = (int)((dupPrev >> (4 * q1)) & 15);
                                if ((used & SplitGetBlkMask(blk0, blk1, blk2, blk3, q1)) == 0)
                                {
                                    if (((used >> p) & 1) == 0 || (((swapOk >> q1) & 1) != 0 && q0 != p)) okLane = false;
                                }
                            }
                            if (okLane && q2 >= 0 && q2 != q0 && q2 != q1 && ((dupMask >> q2) & 1) != 0)
                            {
                                int p = (int)((dupPrev >> (4 * q2)) & 15);
                                if ((used & SplitGetBlkMask(blk0, blk1, blk2, blk3, q2)) == 0 && ((used >> p) & 1) == 0)
                                    okLane = false;
                            }
                        }
                    }
                    uint ok = SuperWire.WarpOr(okLane ? 1u << lane : 0u);
                    int k = rb + lane - cnt, pc = IntrinsicMath.BitOperations.PopCount(ok);
                    bool take = (k >= 0) & (k < pc);
                    int bPos = take ? SuperWire.KthBit(ok, k) : 0;
                    code = take ? wb + bPos : code;
                    if (cnt + pc > rb + Lanes) break;
                    cnt += pc; wb += Lanes;
                    if (cnt == rb + Lanes) break;
                }
                if (code < 0) continue;
                SuperWire.DecodeFast(code, radix, inv, nd, out int w0, out int w1, out int w2);
                float u = EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2,
                    enemyAtk, eDef, ignoresGuard, pen, ref env, out _, out _, out _, out _, out _);
                if (u > bestU) bestU = u;
            }
            for (int off = Lanes / 2; off > 0; off >>= 1)
            {
                float ou = Warp.ShuffleXor(bestU, off);
                if (ou > bestU) bestU = ou;
            }
            return bestU;
        }

        /// <summary>Lean tactical-consumables wiring evaluator for KernelTacStepW: skips okAll/cntAll/me/dbg
        /// (breaks exact ties by monotonic code) and applies 100% bit-exact duplicate-slot symmetry pruning.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float SplitChooseTac(
            ArrayView<int> T, ref SuperWire.BT b, ref Pk board, int m,
            ulong caps, bool hasTgt, int gearPip, bool smBase,
            ulong dupPrev, int dupMask, int swapOk, ulong blk0, ulong blk1, ulong blk2, ulong blk3,
            int nd, int d0, int d1, int d2,
            int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
            int lane, ref St s)
        {
            const int Lanes = 32;
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            float bestU = float.NegativeInfinity; int bestCode = 0x7FFFFFFF;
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
            int inv = SuperWire.DecodeInv(radix), wb = 0, cnt = 0;
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            bool more = true;
            for (int rb = 0; more; rb += Lanes)
            {
                int code = -1;
                for (;;)
                {
                    if (wb >= total) { more = false; break; }
                    int cd = wb + lane;
                    SuperWire.DecodeFast(cd, radix, inv, nd, out int q0, out int q1, out int q2);
                    bool okLane = (cd < total)
                        & ((q0 < 0) | (1 + (q1 == q0 ? 1 : 0) + (q2 == q0 ? 1 : 0) <= (int)((caps >> (4 * (q0 < 0 ? 0 : q0))) & 15)))
                        & ((q1 < 0) | (1 + (q0 == q1 ? 1 : 0) + (q2 == q1 ? 1 : 0) <= (int)((caps >> (4 * (q1 < 0 ? 0 : q1))) & 15)))
                        & ((q2 < 0) | (1 + (q0 == q2 ? 1 : 0) + (q1 == q2 ? 1 : 0) <= (int)((caps >> (4 * (q2 < 0 ? 0 : q2))) & 15)))
                        & ((maxW <= 0) | ((q0 >= 0 ? 1 : 0) + (q1 >= 0 ? 1 : 0) + (q2 >= 0 ? 1 : 0) <= maxW));
                    if (okLane)
                    {
                        bool missQ = ((q0 >= 0) & (((mm0 >> (q0 < 0 ? 0 : q0)) & 1) != 0))
                                   | ((nd >= 2) & (q1 >= 0) & (((mm1 >> (q1 < 0 ? 0 : q1)) & 1) != 0))
                                   | ((nd == 3) & (q2 >= 0) & (((mm2 >> (q2 < 0 ? 0 : q2)) & 1) != 0));
                        bool dupQ = missQ
                                  | ((nd >= 2) & (d0 == d1) & (q0 > q1))
                                  | ((nd == 3) & (((d0 == d2) & (q0 > q2)) | ((d1 == d2) & (q1 > q2))));
                        if (dupQ) okLane = false;
                        else if (dupMask != 0)
                        {
                            int used = (q0 >= 0 ? (1 << q0) : 0) | (q1 >= 0 ? (1 << q1) : 0) | (q2 >= 0 ? (1 << q2) : 0);
                            if (q0 >= 0 && ((dupMask >> q0) & 1) != 0)
                            {
                                int p = (int)((dupPrev >> (4 * q0)) & 15);
                                if ((used & SplitGetBlkMask(blk0, blk1, blk2, blk3, q0)) == 0)
                                {
                                    if (((used >> p) & 1) == 0 || ((swapOk >> q0) & 1) != 0) okLane = false;
                                }
                            }
                            if (okLane && q1 >= 0 && q1 != q0 && ((dupMask >> q1) & 1) != 0)
                            {
                                int p = (int)((dupPrev >> (4 * q1)) & 15);
                                if ((used & SplitGetBlkMask(blk0, blk1, blk2, blk3, q1)) == 0)
                                {
                                    if (((used >> p) & 1) == 0 || (((swapOk >> q1) & 1) != 0 && q0 != p)) okLane = false;
                                }
                            }
                            if (okLane && q2 >= 0 && q2 != q0 && q2 != q1 && ((dupMask >> q2) & 1) != 0)
                            {
                                int p = (int)((dupPrev >> (4 * q2)) & 15);
                                if ((used & SplitGetBlkMask(blk0, blk1, blk2, blk3, q2)) == 0 && ((used >> p) & 1) == 0)
                                    okLane = false;
                            }
                        }
                    }
                    uint ok = SuperWire.WarpOr(okLane ? 1u << lane : 0u);
                    int k = rb + lane - cnt, pc = IntrinsicMath.BitOperations.PopCount(ok);
                    bool take = (k >= 0) & (k < pc);
                    int bPos = take ? SuperWire.KthBit(ok, k) : 0;
                    code = take ? wb + bPos : code;
                    if (cnt + pc > rb + Lanes) break;
                    cnt += pc; wb += Lanes;
                    if (cnt == rb + Lanes) break;
                }
                if (code < 0) continue;
                SuperWire.DecodeFast(code, radix, inv, nd, out int w0, out int w1, out int w2);
                float u = EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2,
                    enemyAtk, eDef, ignoresGuard, pen, ref env, out _, out int gpw, out float unp, out int aCnt, out _);
                if (aCnt > 0) anyA = true;
                if (unp > bestNp) bestNp = unp;
                if (u > bestU || (u == bestU && code < bestCode)) { bestU = u; bestCode = code; bestGp = gpw; }
            }
            for (int off = Lanes / 2; off > 0; off >>= 1)
            {
                float ou = Warp.ShuffleXor(bestU, off);
                int oc = Warp.ShuffleXor(bestCode, off);
                int og = Warp.ShuffleXor(bestGp, off);
                float on = Warp.ShuffleXor(bestNp, off);
                if (on > bestNp) bestNp = on;
                if (ou > bestU || (ou == bestU && oc < bestCode)) { bestU = ou; bestCode = oc; bestGp = og; }
            }
            s.tAnyA = SuperWire.WarpOr(anyA ? 1u : 0u) != 0 ? 1 : 0;
            s.tUnp = bestNp;
            s.tBestGp = bestGp;
            return bestU;
        }

        /// <summary>Multi-warp strided partition of ChoosePreppedW (used when nWireTotal &lt;= 32).
        /// Uses monotonic raw code instead of me (100% identical ordering &amp; tie-breaking), keeping Top-K and Top-2 diversity
        /// candidates per partition so KernelWireMergeAndSelectSmall produces 1-bit exact Top-K and diversity slots.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SplitChoosePartW(
            ArrayView<int> T, ref SuperWire.BT b, ref Pk board, int m,
            ulong caps, bool hasTgt, int gearPip, bool smBase, int nd, int d0, int d1, int d2,
            int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
            int lane, ref St s, int kCap, bool divOn,
            ArrayView<float> sTopU, ArrayView<int> sTopP,
            int partIdx, int partCount, ArrayView<SplitWirePart> parts, int partOutIdx)
        {
            const int Lanes = 32;
            const int Sent = 0x7FFFFFFF;
            if (kCap > 0)
            {
                if (lane < UltraWireGpu.MaxWireCands)
                {
                    sTopU[lane] = float.NegativeInfinity;
                    sTopP[lane] = Sent;
                }
                UltraGpu.WSync();
            }
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            float bestU = float.NegativeInfinity; int bestCode = Sent;
            int bestGp = 0; float bestNp = float.NegativeInfinity; bool anyA = false;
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
            int inv = SuperWire.DecodeInv(radix);
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            int wb = partIdx * Lanes, wbStep = partCount * Lanes, cnt = 0;
            bool more = wb < total;
            for (int rb = 0; more; rb += Lanes)
            {
                int code = -1;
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
                    bool dupQ = missQ | ((nd >= 2) & (d0 == d1) & (q0 > q1)) | ((nd == 3) & (((d0 == d2) & (q0 > q2)) | ((d1 == d2) & (q1 > q2))));
                    uint ok = SuperWire.WarpOr((capOk & !dupQ) ? 1u << lane : 0u);
                    int k = rb + lane - cnt, pc = IntrinsicMath.BitOperations.PopCount(ok);
                    bool take = (k >= 0) & (k < pc);
                    int bPos = take ? SuperWire.KthBit(ok, k) : 0;
                    code = take ? wb + bPos : code;
                    if (cnt + pc > rb + Lanes) break;
                    cnt += pc; wb += wbStep;
                    if (cnt == rb + Lanes) break;
                }
                float myU = float.NegativeInfinity;
                int myPack = Sent;
                if (code >= 0)
                {
                    SuperWire.DecodeFast(code, radix, inv, nd, out int w0, out int w1, out int w2);
                    float u = EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2,
                        enemyAtk, eDef, ignoresGuard, pen, ref env, out _, out int gpw, out float unp, out int aCnt, out int divFl);
                    if (aCnt > 0) anyA = true;
                    if (unp > bestNp) bestNp = unp;
                    if (u > bestU || (u == bestU && code < bestCode)) { bestU = u; bestCode = code; bestGp = gpw; }
                    myU = u; myPack = (code << 2) | divFl;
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
                            float tailU = sTopU[kCap - 1];
                            int tailM = sTopP[kCap - 1];
                            if (tailM < Sent && (curU < tailU || (curU == tailU && curM >= tailM))) stopRound = 1;
                            else
                            {
                                int ins = kCap - 1;
                                while (ins > 0)
                                {
                                    float pu = sTopU[ins - 1];
                                    int pm = sTopP[ins - 1];
                                    if (pm == Sent || curU > pu || (curU == pu && curM < pm))
                                    {
                                        sTopU[ins] = pu;
                                        sTopP[ins] = pm;
                                        ins--;
                                    }
                                    else break;
                                }
                                sTopU[ins] = curU;
                                sTopP[ins] = curM;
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
                int oc = Warp.ShuffleXor(bestCode, off);
                int og = Warp.ShuffleXor(bestGp, off);
                float on = Warp.ShuffleXor(bestNp, off);
                if (on > bestNp) bestNp = on;
                if (ou > bestU || (ou == bestU && oc < bestCode)) { bestU = ou; bestCode = oc; bestGp = og; }
            }
            int anyAInt = SuperWire.WarpOr(anyA ? 1u : 0u) != 0 ? 1 : 0;

            float gcU0 = float.NegativeInfinity, gcU1 = float.NegativeInfinity;
            int gcP0 = Sent, gcP1 = Sent;
            float gsU0 = float.NegativeInfinity, gsU1 = float.NegativeInfinity;
            int gsP0 = Sent, gsP1 = Sent;
            if (kCap > 0 && divOn)
            {
                // Round 1: global best Chg & Sup in this partition
                gcU0 = cU0; gcP0 = cP0; gsU0 = sU0; gsP0 = sP0;
                for (int off = Lanes / 2; off > 0; off >>= 1)
                {
                    float ocu = Warp.ShuffleXor(gcU0, off); int ocp = Warp.ShuffleXor(gcP0, off);
                    if (ocp != Sent && (gcP0 == Sent || ocu > gcU0 || (ocu == gcU0 && ocp < gcP0))) { gcU0 = ocu; gcP0 = ocp; }
                    float osu = Warp.ShuffleXor(gsU0, off); int osp = Warp.ShuffleXor(gsP0, off);
                    if (osp != Sent && (gsP0 == Sent || osu > gsU0 || (osu == gsU0 && osp < gsP0))) { gsU0 = osu; gsP0 = osp; }
                }
                // Round 2: global 2nd-best Chg & Sup in this partition (so Merge can skip global bestCode!)
                gcU1 = (cP0 != Sent && cP0 == gcP0) ? cU1 : cU0;
                gcP1 = (cP0 != Sent && cP0 == gcP0) ? cP1 : cP0;
                gsU1 = (sP0 != Sent && sP0 == gsP0) ? sU1 : sU0;
                gsP1 = (sP0 != Sent && sP0 == gsP0) ? sP1 : sP0;
                for (int off = Lanes / 2; off > 0; off >>= 1)
                {
                    float ocu = Warp.ShuffleXor(gcU1, off); int ocp = Warp.ShuffleXor(gcP1, off);
                    if (ocp != Sent && (gcP1 == Sent || ocu > gcU1 || (ocu == gcU1 && ocp < gcP1))) { gcU1 = ocu; gcP1 = ocp; }
                    float osu = Warp.ShuffleXor(gsU1, off); int osp = Warp.ShuffleXor(gsP1, off);
                    if (osp != Sent && (gsP1 == Sent || osu > gsU1 || (osu == gsU1 && osp < gsP1))) { gsU1 = osu; gsP1 = osp; }
                }
            }

            if (lane == 0)
            {
                var wp = new SplitWirePart
                {
                    bestU = bestU, bestNp = bestNp, bestCode = bestCode, bestGp = bestGp, anyA = anyAInt,
                    cU0 = gcU0, cU1 = gcU1, sU0 = gsU0, sU1 = gsU1,
                    cP0 = gcP0, cP1 = gcP1, sP0 = gsP0, sP1 = gsP1,
                    tU0 = kCap > 0 ? sTopU[0] : float.NegativeInfinity, tP0 = kCap > 0 ? sTopP[0] : Sent,
                    tU1 = kCap > 1 ? sTopU[1] : float.NegativeInfinity, tP1 = kCap > 1 ? sTopP[1] : Sent,
                    tU2 = kCap > 2 ? sTopU[2] : float.NegativeInfinity, tP2 = kCap > 2 ? sTopP[2] : Sent,
                    tU3 = kCap > 3 ? sTopU[3] : float.NegativeInfinity, tP3 = kCap > 3 ? sTopP[3] : Sent,
                    tU4 = kCap > 4 ? sTopU[4] : float.NegativeInfinity, tP4 = kCap > 4 ? sTopP[4] : Sent,
                    tU5 = kCap > 5 ? sTopU[5] : float.NegativeInfinity, tP5 = kCap > 5 ? sTopP[5] : Sent,
                    tU6 = kCap > 6 ? sTopU[6] : float.NegativeInfinity, tP6 = kCap > 6 ? sTopP[6] : Sent,
                    tU7 = kCap > 7 ? sTopU[7] : float.NegativeInfinity, tP7 = kCap > 7 ? sTopP[7] : Sent,
                    tU8 = kCap > 8 ? sTopU[8] : float.NegativeInfinity, tP8 = kCap > 8 ? sTopP[8] : Sent,
                    tU9 = kCap > 9 ? sTopU[9] : float.NegativeInfinity, tP9 = kCap > 9 ? sTopP[9] : Sent,
                };
                parts[partOutIdx] = wp;
            }
        }
    }

    public struct SplitMeta
    {
        // Combat identity & accumulators
        public int r, ii, g, aDmg, aNt, aNd, aNk;
        public int h0, h1, h2, h3, h4, h5;
        public int farm, depth, nOwned, ownOver;
        public int phase;

        // TurnPreHead outputs
        public int enemy, eb, flags, berserkMul, ignoresGuard, atkPenalty, playerDef;
        public int nd, d0, d1, d2, edie;

        // Reroll loop state
        public int rrAttempt, rrAtk, rrBg0, rrBgm0, rrBgNow, rrBgmNow;
        public int rrCost, rrKeepI, rrSupWant, rrCostK;

        // Post-PreTail / Wire state
        public int atk, atkPreDef, m, bestPick;
        public Pk board;
        public TEnv env, envB;

        // UWIR handoff state
        public int uwirNc, uwirSubStep, uwirPick;
        public int topM0, topM1, topM2, topM3, topM4, topM5, topM6, topM7, topM8, topM9;
    }

    /// <summary>100% blittable mirror of SuperWire.BT (all 11 bools packed into bFlags so ILGPU emits clean 32-bit loads).</summary>
    public struct SplitBT
    {
        public CritBot cb;
        public int atkFlat, fpct, atkPower, atkBase, agb, cap, cf, hitBonus, chipPlus, chipMinus, life, nextHit, endTurnUnmit;
        public float outMul, berserk, share, wChg, chargeMul, dFull, dw, bleedDmg, poisonDmg, gShare, nextAtk;
        public float fw, escDelayWorth, draws, recallW;
        public int turns, recallPick;
        public int wf, myShield;
        public float wDef;
        public int gFerv;
        public int bFlags;
    }

    public struct SplitRerollJob
    {
        public int slot;
        public SplitBT b;
        public Pk board;
        public TEnv env;
        public ulong capsT;
        public ulong dupPrev;
        public ulong blk0, blk1, blk2, blk3;
        public int dupMask, swapOk;
        public int m, hasTgt, gearPip, smBase, dbgStride;
        public int atk, edie, nd, d0, d1, d2, fc, fnd, straight, total, ignoresGuard;
        public float critPCur, dFullCur;
    }

    public struct SplitWirePart
    {
        public float bestU, bestNp;
        public int bestCode, bestGp, anyA;
        public float cU0, cU1, sU0, sU1;
        public int cP0, cP1, sP0, sP1;
        public float tU0, tU1, tU2, tU3, tU4, tU5, tU6, tU7, tU8, tU9;
        public int tP0, tP1, tP2, tP3, tP4, tP5, tP6, tP7, tP8, tP9;
    }

    public struct SplitBufs
    {
        public ArrayView<St> St;
        public ArrayView<SplitMeta> Meta;
        public ArrayView<ushort> OwnToks;
        public ArrayView<float> OwnPool;
        public ArrayView<int> Outp;

        public ArrayView<int> QPreA, QPreB, QTac, QWire, QPost;
        public ArrayView<int> Cnt;

        public ArrayView<SplitRerollJob> RrJob;
        public ArrayView<ulong> RrTask;
        public ArrayView<float> RrOut;

        public ArrayView<int> UwirSlot, UwirNc, UwirCOff, UwirCid;
        public ArrayView<float> UwirEncIn, UwirH1, UwirE, UwirUbase, UwirCandTail, UwirTtail;
        public ArrayView<float> WT;
        public ArrayView<SplitWirePart> WireParts;
    }

    public static class SplitUwir
    {
        // Phase tags
        const int PhDone = 0;
        const int PhTurnPre = 1;
        const int PhRerollResume = 2;
        const int PhNeedRerollEv = 3;
        const int PhWaitUwirReroll = 4;
        const int PhWaitUwirWire = 5;
        const int PhWireAfterUwir = 6;

        // Atomic counter indices in SplitBufs.Cnt (length 9)
        const int C_PreNext = 0;
        const int C_RrJob   = 1;
        const int C_RrTask  = 2;
        const int C_Tac     = 3;
        const int C_Wire    = 4;
        const int C_Post    = 5;
        const int C_UwirB   = 6;
        const int C_UwirC   = 7;
        const int C_PreCur  = 8;
        const int C_Count   = 9;

        const int RrOutStride = 128; // uIdx = 0 (current roll) + 1..120 (max C(8+3-1,3)=120 unique multisets)
        const int TailCols = UWI.Emb + UWI.Mcd; // 52
        const int WireParMaxB = 32;
        const int WireParMaxP = 8;

        // Transposed UWIR weight layout in SplitBufs.WT (204.8 KB total -> 100% coalesced 128B warp loads in KernelUwirSmallBatch)
        const int WT_Enc0 = 0;                                       // [EncIn=92, H=128] = 11,776
        const int WT_Enc2 = WT_Enc0 + UWI.EncIn * UWI.H;             // [H=128, H=128]    = 16,384
        const int WT_Sc0  = WT_Enc2 + UWI.H * UWI.H;                 // [ScIn=180, H=128] = 23,040
        const int WT_Len  = WT_Sc0 + UWI.ScIn * UWI.H;               // 51,200 floats

        // =====================================================================
        //  Environment & availability helpers
        // =====================================================================
        public static SplitUwirMode ParseMode()
        {
            string raw = Environment.GetEnvironmentVariable("GPUSIM_SPLIT_UWIR");
            if (string.IsNullOrWhiteSpace(raw)) return SplitUwirMode.Off;
            string s = raw.Trim().ToLowerInvariant();
            if (s == "0" || s == "off" || s == "false" || s == "none") return SplitUwirMode.Off;
            if (s == "1" || s == "fp32" || s == "f32" || s == "true") return SplitUwirMode.Fp32;
            if (s == "tf32" || s == "tensor" || s == "tensorcore" || s == "2") return SplitUwirMode.Tf32;
            return SplitUwirMode.Off;
        }

        public static bool ShouldHandle(Accelerator acc, WireCtx wctx)
        {
            if (ParseMode() == SplitUwirMode.Off) return false;
            if (wctx.mode == 0) return false;
            if (!(acc is CudaAccelerator)) return false;
            return CuBlasNative.IsAvailable;
        }

        public static string StatusSummary()
        {
            var m = ParseMode();
            if (m == SplitUwirMode.Off) return "off";
            if (!CuBlasNative.IsAvailable) return $"{m} (fallback: cuBLAS unavailable)";
            return m == SplitUwirMode.Tf32
                ? $"tf32 (cuBLAS TensorCore: {CuBlasNative.LoadedPath})"
                : $"fp32 (cuBLAS: {CuBlasNative.LoadedPath})";
        }

        // =====================================================================
        //  Device helpers (vectorized 64-bit shared-memory St copy, TopM, FinishAndGather)
        // =====================================================================
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void LoadStWarp(ArrayView<St> dSt, int slot, ArrayView<St> shSt, int lane)
        {
            int nU64 = Interop.SizeOf<St>() >> 3;
            var src = dSt.SubView(slot, 1).Cast<ulong>();
            var dst = shSt.Cast<ulong>();
            for (int k = lane; k < nU64; k += 32) dst[k] = src[k];
            Group.Barrier();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void SaveStWarp(ArrayView<St> dSt, int slot, ArrayView<St> shSt, int lane)
        {
            Group.Barrier();
            int nU64 = Interop.SizeOf<St>() >> 3;
            var src = shSt.Cast<ulong>();
            var dst = dSt.SubView(slot, 1).Cast<ulong>();
            for (int k = lane; k < nU64; k += 32) dst[k] = src[k];
        }

        // =====================================================================
        //  KERNEL 0A: Transpose UWIR weight matrices [H, K] -> [K, H] once per combat wave
        //  Launch: ((WT_Len + 255) / 256, 256)
        // =====================================================================
        public static void KernelTransposeUwirWeights(ArrayView<float> W, ArrayView<float> WT)
        {
            int idx = Grid.IdxX * Group.DimX + Group.IdxX;
            if (idx >= WT_Len) return;
            if (idx < WT_Enc2)
            {
                int c = idx >> 7;
                int r = idx & 127;
                WT[idx] = W[UWI.O_Enc0W + r * UWI.EncIn + c];
            }
            else if (idx < WT_Sc0)
            {
                int loc = idx - WT_Enc2;
                int c = loc >> 7;
                int r = loc & 127;
                WT[idx] = W[UWI.O_Enc2W + r * UWI.H + c];
            }
            else
            {
                int loc = idx - WT_Sc0;
                int c = loc >> 7;
                int r = loc & 127;
                WT[idx] = W[UWI.O_Sc0W + r * UWI.ScIn + c];
            }
        }

        // =====================================================================
        //  KERNEL 0B: On-device counter rollover (moves C_PreNext -> C_PreCur & zeroes turn counters)
        //  Eliminates CPU-GPU sync after Init & TurnPost and enables multi-turn zero-sync small-tail batches!
        //  Launch: (1, 32)
        // =====================================================================
        public static void KernelRollCounters(SplitBufs sb, int initPreCur)
        {
            if (Group.IdxX == 0)
            {
                int cur = initPreCur >= 0 ? initPreCur : sb.Cnt[C_PreNext];
                sb.Cnt[C_PreCur]  = cur;
                sb.Cnt[C_PreNext] = 0;
                sb.Cnt[C_RrJob]   = 0;
                sb.Cnt[C_RrTask]  = 0;
                sb.Cnt[C_Tac]     = 0;
                sb.Cnt[C_Wire]    = 0;
                sb.Cnt[C_Post]    = 0;
                sb.Cnt[C_UwirB]   = 0;
                sb.Cnt[C_UwirC]   = 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static SplitBT PackBT(ref SuperWire.BT src)
        {
            var dst = new SplitBT();
            dst.cb = src.cb;
            dst.atkFlat = src.atkFlat; dst.fpct = src.fpct; dst.atkPower = src.atkPower; dst.atkBase = src.atkBase;
            dst.agb = src.agb; dst.cap = src.cap; dst.cf = src.cf; dst.hitBonus = src.hitBonus;
            dst.chipPlus = src.chipPlus; dst.chipMinus = src.chipMinus; dst.life = src.life;
            dst.nextHit = src.nextHit; dst.endTurnUnmit = src.endTurnUnmit;
            dst.outMul = src.outMul; dst.berserk = src.berserk; dst.share = src.share; dst.wChg = src.wChg;
            dst.chargeMul = src.chargeMul; dst.dFull = src.dFull; dst.dw = src.dw;
            dst.bleedDmg = src.bleedDmg; dst.poisonDmg = src.poisonDmg; dst.gShare = src.gShare; dst.nextAtk = src.nextAtk;
            dst.fw = src.fw; dst.escDelayWorth = src.escDelayWorth; dst.draws = src.draws; dst.recallW = src.recallW;
            dst.turns = src.turns; dst.recallPick = src.recallPick;
            dst.wf = src.wf; dst.myShield = src.myShield; dst.wDef = src.wDef; dst.gFerv = src.gFerv;
            dst.bFlags = (src.lamp ? 1 : 0) | (src.dbl ? 2 : 0) | (src.balRead ? 4 : 0)
                       | (src.wMuga ? 8 : 0) | (src.wGaryo ? 16 : 0) | (src.wVital2 ? 32 : 0)
                       | (src.execBoost ? 64 : 0) | (src.shattered ? 128 : 0) | (src.steadfastReady ? 256 : 0)
                       | (src.gBash ? 512 : 0) | (src.gGaryoItem ? 1024 : 0);
            return dst;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static SuperWire.BT UnpackBT(ref SplitBT src)
        {
            var dst = new SuperWire.BT();
            dst.cb = src.cb;
            dst.atkFlat = src.atkFlat; dst.fpct = src.fpct; dst.atkPower = src.atkPower; dst.atkBase = src.atkBase;
            dst.agb = src.agb; dst.cap = src.cap; dst.cf = src.cf; dst.hitBonus = src.hitBonus;
            dst.chipPlus = src.chipPlus; dst.chipMinus = src.chipMinus; dst.life = src.life;
            dst.nextHit = src.nextHit; dst.endTurnUnmit = src.endTurnUnmit;
            dst.outMul = src.outMul; dst.berserk = src.berserk; dst.share = src.share; dst.wChg = src.wChg;
            dst.chargeMul = src.chargeMul; dst.dFull = src.dFull; dst.dw = src.dw;
            dst.bleedDmg = src.bleedDmg; dst.poisonDmg = src.poisonDmg; dst.gShare = src.gShare; dst.nextAtk = src.nextAtk;
            dst.fw = src.fw; dst.escDelayWorth = src.escDelayWorth; dst.draws = src.draws; dst.recallW = src.recallW;
            dst.turns = src.turns; dst.recallPick = src.recallPick;
            dst.wf = src.wf; dst.myShield = src.myShield; dst.wDef = src.wDef; dst.gFerv = src.gFerv;
            int f = src.bFlags;
            dst.lamp = (f & 1) != 0; dst.dbl = (f & 2) != 0; dst.balRead = (f & 4) != 0;
            dst.wMuga = (f & 8) != 0; dst.wGaryo = (f & 16) != 0; dst.wVital2 = (f & 32) != 0;
            dst.execBoost = (f & 64) != 0; dst.shattered = (f & 128) != 0; dst.steadfastReady = (f & 256) != 0;
            dst.gBash = (f & 512) != 0; dst.gGaryoItem = (f & 1024) != 0;
            return dst;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int GetTopM(ref SplitMeta m, int i)
            => i == 0 ? m.topM0 : i == 1 ? m.topM1 : i == 2 ? m.topM2 : i == 3 ? m.topM3 : i == 4 ? m.topM4
             : i == 5 ? m.topM5 : i == 6 ? m.topM6 : i == 7 ? m.topM7 : i == 8 ? m.topM8 : m.topM9;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void SetTopM(ref SplitMeta m, int i, int v)
        {
            if (i == 0) m.topM0 = v; else if (i == 1) m.topM1 = v; else if (i == 2) m.topM2 = v; else if (i == 3) m.topM3 = v; else if (i == 4) m.topM4 = v;
            else if (i == 5) m.topM5 = v; else if (i == 6) m.topM6 = v; else if (i == 7) m.topM7 = v; else if (i == 8) m.topM8 = v; else m.topM9 = v;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void FinishAndGatherLane0(ref St s, ref SplitMeta meta, ArrayView<RunSt> runs, ArrayView<int> T, ArrayView<int> B,
            ArrayView<int> outp, ArrayView<int> dStat)
        {
            int r = meta.r;
            ref RunSt rs = ref runs[r];
            long oo = (long)meta.ii * CombatBridge.OutW;
            int ks = s.fxOver != 0 ? s.fxOver : 0;
            if (s.cmbStop == 0 && s.done == 0) s.cmbStop |= CombatBridge.S_Turns;
            outp[oo + CombatBridge.OutPending] = 0;
            outp[oo + CombatBridge.OutPdef] = meta.h0;
            outp[oo + CombatBridge.OutPen] = meta.h1;
            outp[oo + CombatBridge.OutCrit] = meta.h2;
            outp[oo + CombatBridge.OutPhp0] = meta.h3;
            outp[oo + CombatBridge.OutEhp0] = meta.h4;
            outp[oo + CombatBridge.OutDice] = meta.h5;
            CombatBridge.Finish(ref s, ref rs, T, B, outp, oo, ks);
            int aBlk = 0, aBlkN = 0;
            if (meta.farm == 0) { aBlk = s.rBlk; aBlkN = s.rBlkN; }
            if (s.cmbStop == 0 && ks == 0)
            {
                rs.blockSeenSum += aBlk;
                rs.blockSeenCount += aBlkN;
                rs.fightDamageSum += meta.aDmg;
                rs.navTurns += meta.aNt;
                rs.navDealt += meta.aNd;
                rs.navTaken += meta.aNk;
            }
            // Exact Drv.KernelGather writeback into RunSt & Stat
            int stp = outp[oo + CombatBridge.OutStop];
            int kst = outp[oo + CombatBridge.OutKStop];
            rs.drv.coFled = outp[oo + CombatBridge.OutFled];
            rs.drv.coWon = outp[oo + CombatBridge.OutWon];
            rs.drv.coTurns = outp[oo + CombatBridge.OutTurns];
            rs.drv.coPhp = outp[oo + CombatBridge.OutPhp];
            rs.drv.coEscRises = outp[oo + CombatBridge.OutEscRises];
            rs.drv.cmb = 2;
            if (stp != 0 || kst != 0)
            {
                rs.drv.stop = Drv.SCombat;
                rs.drv.stopSub = stp != 0 ? stp : (1 << 30) | kst;
                rs.drv.stopPhase = rs.phase;
                dStat[r] = Drv.StStop;
            }
            else
            {
                dStat[r] = Drv.StGlue;
            }
            meta.phase = PhDone;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void FillStateDirect(ArrayView<float> dst, int dstOff, int depth, WireCtx wc, int enemy, int turn,
            float critP, float dFull, int boardCount, int nd, int d0, int d1, int d2, int eDef, ref TEnv env, ref St s)
        {
            float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
            float emh = (float)(env.eMax > 1 ? env.eMax : 1);
            int ehpC = env.eHp > 0 ? env.eHp : 0;
            float logEhp = ehpC < wc.UT[UTI.C_LogN]
                ? Interop.IntAsFloat((uint)wc.UT[wc.UT[UTI.O_LogTab] + ehpC])
                : (float)UltraMath.LogD(1 + ehpC);
            int dSum = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
            int chgCap = env.cap > 0 ? env.cap : 9999;
            bool isBoss = s.eBoss != 0;
            bool isVesca = enemy >= 0 && enemy < 256 && (wc.DT[DTI.EnemyFlags + enemy] & DTI.EF_Layer7) != 0;
            bool eDown = (s.wFl & 1) != 0;
            int dg = Tac.BG(ref s), dgm = Tac.BGM(ref s);

            dst[dstOff + 0]  = (float)env.hp / mhp;
            dst[dstOff + 1]  = mhp / 100f;
            dst[dstOff + 2]  = (float)env.eHp / emh;
            dst[dstOff + 3]  = logEhp / 10f;
            dst[dstOff + 4]  = (float)env.eAtk / mhp;
            dst[dstOff + 5]  = (float)(env.shield > 0 ? env.shield : 0) / mhp;
            dst[dstOff + 6]  = critP;
            dst[dstOff + 7]  = (float)eDef / 20f;
            dst[dstOff + 8]  = (float)s.pen / 20f;
            dst[dstOff + 9]  = (float)(turn < 20 ? turn : 20) / 20f;
            dst[dstOff + 10] = isBoss ? 1f : 0f;
            dst[dstOff + 11] = isVesca ? 1f : 0f;
            dst[dstOff + 12] = (float)env.charge / 30f;
            dst[dstOff + 13] = UltraWireGpu.MinF(2f, (float)env.charge / (float)(chgCap > 1 ? chgCap : 1));
            dst[dstOff + 14] = UltraWireGpu.MinF(2f, (float)env.ePoison / 50f);
            dst[dstOff + 15] = UltraWireGpu.MinF(2f, (float)env.eBleed / 50f);
            dst[dstOff + 16] = eDown ? -1f : (dgm > 0 ? (float)dg / (float)dgm : 0f);
            dst[dstOff + 17] = dgm > 0 && s.wDToHeavy >= 0 ? UltraWireGpu.MinF(1f, (float)s.wDToHeavy / 5f) : -0.25f;
            dst[dstOff + 18] = (float)s.wDHeavyAtk / mhp;
            dst[dstOff + 19] = (float)nd / 3f;
            dst[dstOff + 20] = (float)dSum / 18f;
            dst[dstOff + 21] = (float)boardCount / 10f;
            dst[dstOff + 22] = (float)AxTerm.PN(s.draw) / 20f;
            dst[dstOff + 23] = (float)AxTerm.PN(s.discard) / 20f;
            dst[dstOff + 24] = (float)s.ts.disposedTotal / 10f;
            dst[dstOff + 25] = (float)s.ts.firedTotal / 20f;
            dst[dstOff + 26] = (float)depth / 8f;
            dst[dstOff + 27] = UltraWireGpu.MinF(3f, dFull / 50f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool DiceStrictlySorted(ref St s, ArrayView<int> T, int fc)
        {
            if (fc <= 0 || fc > 8) return false;
            int prev = CombatBridge.Face(ref s, T, 0);
            if (prev < 0 || prev > 255) return false;
            for (int i = 1; i < fc; i++)
            {
                int cur = CombatBridge.Face(ref s, T, i);
                if (cur <= prev || cur > 255) return false;
                prev = cur;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong PackRrTask(int jobIdx, int uIdx, int h0, int h1, int h2)
            => (uint)(jobIdx & 0xFFFFFF)
             | ((ulong)(uint)(uIdx & 0xFF) << 24)
             | ((ulong)(uint)(h0 & 0xFF) << 32)
             | ((ulong)(uint)(h1 & 0xFF) << 40)
             | ((ulong)(uint)(h2 & 0xFF) << 48);

        // =====================================================================
        //  KERNEL 1: Initialize all combats in wave + precompute owned item pool
        //  Launch: (initCnt, 32)
        // =====================================================================
        public static void KernelInitCombats(
            ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B,
            ArrayView<RunSt> runs, ArrayView<int> qInit, int initCnt,
            ArrayView<int> dStat, WireCtx wc, SplitBufs sb)
        {
            int slot = Grid.IdxX;
            int lane = Group.IdxX;
            if (slot >= initCnt) return;

            var shSt = SharedMemory.Allocate<St>(1);
            var shMeta = SharedMemory.Allocate<int>(4); // [0]=nOwned, [1]=cmbStop
            ref St s = ref shSt[0];
            int r = qInit[slot];
            ref RunSt rs = ref runs[r];

            if (lane == 0)
            {
                CombatBridge.InitLane0(ref s, ref rs, T, K, B);
                s.tBot = 0;
                s.tmOn = 0;

                var meta = new SplitMeta();
                meta.r = r;
                meta.ii = slot;
                meta.g = 0;
                meta.h0 = T[TI.PlayerDefBase] + s.defW;
                meta.h1 = s.penBase;
                meta.h2 = (int)Interop.FloatAsInt(s.critBase);
                meta.h3 = s.php;
                meta.h4 = s.ehp;
                meta.h5 = s.nd;
                meta.farm = rs.depth == MapSystem.FreeMove.FloorPlan.FarmFloor ? 1 : 0;
                meta.depth = rs.depth;

                // Exact copy of UltraWireGpu.InitCombat into global dOwnToks[slot * 96]
                bool extWire = (wc.scope & 2) != 0;
                int cap = extWire ? UltraWireGpu.MaxWireOwned : 64;
                int oPassIdx = wc.UT[UTI.O_ItemPassIdx];
                int nOwn = 0, over = 0;
                int ownBase = slot * UltraWireGpu.MaxWireOwned;
                for (int k = 0; k < rs.nfx; k++)
                {
                    int id = RunStOps.GetFx(ref rs, k);
                    if (id <= 0) continue;
                    int pidx = wc.UT[oPassIdx + id];
                    if (pidx <= 0) continue;
                    if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = (ushort)pidx;
                    else over |= UltraGpu.FlagOwnedOver;
                }
                if (extWire)
                {
                    if (rs.equippedWeaponId > 0)
                    {
                        int wTok = wc.UT[wc.UT[UTI.O_WpnTokIdx] + rs.equippedWeaponId * 2 + (rs.weaponPlus > 0 ? 1 : 0)];
                        if (wTok > 0)
                        {
                            if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = (ushort)wTok;
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                    }
                    if (rs.equippedDiceId >= 0)
                    {
                        int dTok = wc.UT[wc.UT[UTI.O_DieTokIdx] + rs.equippedDiceId];
                        if (dTok > 0)
                        {
                            if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = (ushort)dTok;
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                    }
                    if (rs.chal.diff != 0 && (wc.scope & 16) != 0)
                    {
                        for (int si = 0; si < Chal.SinCount; si++)
                            if (Chal.HasSin(rs.chal.sinBits, si))
                            {
                                if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = (ushort)Chal.SinTokenOf(si);
                                else over |= UltraGpu.FlagOwnedOver;
                            }
                        if (Chal.HasAnyTier3Debuff(rs.chal.debT))
                        {
                            if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = (ushort)AWI.TokChalTier3;
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                    }
                    if (rs.gateBoon != 0)
                    {
                        if (GameLoop.GateBoons.BloodAtk(rs.gateBoon) > 0)
                        {
                            if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = AWI.TokGateBoonBlood;
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                        int rk = GameLoop.GateBoons.RelicKind(rs.gateBoon);
                        if (rk >= 1 && rk <= 10)
                        {
                            int rt = GameLoop.GateBoons.RelicTier(rs.gateBoon);
                            if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = (ushort)UltraMacroPolicy.GateRelicBoonToken(rk, rt);
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                        if (GameLoop.GateBoons.StageShield(rs.gateBoon) > 0 || GameLoop.GateBoons.StageCharge(rs.gateBoon) > 0)
                        {
                            if (nOwn < cap) sb.OwnToks[ownBase + nOwn++] = AWI.TokGateBoonTransfer;
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                    }
                }
                meta.nOwned = nOwn;
                meta.ownOver = over;

                if (s.cmbStop != 0 || s.done != 0)
                {
                    FinishAndGatherLane0(ref s, ref meta, runs, T, B, sb.Outp, dStat);
                    shMeta[1] = 1;
                }
                else
                {
                    meta.phase = PhTurnPre;
                    int pos = Atomic.Add(ref sb.Cnt[C_PreNext], 1);
                    sb.QPreA[pos] = slot;
                    shMeta[1] = 0;
                }
                shMeta[0] = nOwn;
                sb.Meta[slot] = meta;
            }
            Group.Barrier();

            if (shMeta[1] != 0) return;

            // All 32 lanes compute owned item mean/max embedding pool ONCE per combat (exact ForwardWire math)
            int nOwned = shMeta[0];
            int ownBase2 = slot * UltraWireGpu.MaxWireOwned;
            float sum = 0f, mx = 0f;
            int oCnt = 0;
            if (nOwned > 0)
            {
                mx = float.NegativeInfinity;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = sb.OwnToks[ownBase2 + k];
                    if (oid <= 0 || oid >= UWI.Vocab) continue;
                    float v = wc.W[UWI.O_ItemEmb + oid * UWI.Emb + lane];
                    sum += v;
                    if (v > mx) mx = v;
                    oCnt++;
                }
            }
            if (oCnt > 0) sum *= 1f / oCnt;
            else mx = 0f;
            int poolOff = slot * (2 * UWI.Emb);
            sb.OwnPool[poolOff + lane] = sum;
            sb.OwnPool[poolOff + UWI.Emb + lane] = mx;

            SaveStWarp(sb.St, slot, shSt, lane);
        }

        // =====================================================================
        //  KERNEL 2: Turn Pre-Head + Reroll Phase entry/resume + Turn Pre-Tail
        //  Launch: (nPre, 32)
        // =====================================================================
        public static void KernelTurnPre(
            ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B,
            ArrayView<RunSt> runs, ArrayView<int> dStat,
            ArrayView<int> qPreIn, int nPre, int preOutBank,
            WireCtx wc, SplitBufs sb)
        {
            int lim = nPre < 0 ? sb.Cnt[C_PreCur] : nPre;
            int idx = Grid.IdxX;
            int lane = Group.IdxX;
            if (idx >= lim) return;

            int slot = qPreIn[idx];
            var shSt = SharedMemory.Allocate<St>(1);
            var shCtl = SharedMemory.Allocate<int>(12); // [0]=mode(0:ret,1:needPhase,2:done), [1]=enemy,[2]=nd,[3]=edie,[4]=ignoresGuard,[5]=berserkMul,[6]=playerDef,[7]=saveSt
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            if (lane == 0)
            {
                shCtl[0] = 0;
                shCtl[7] = 0;
                SplitMeta meta = sb.Meta[slot];
                bool goAfterReroll = false;
                bool needStartAttempt = false;

                if (meta.phase == PhTurnPre)
                {
                    int enemy = s.eIdx;
                    if (!SimKernel.TurnPreHead(ref s, ref enemy, T, K, 0, 1, true,
                        out int eb, out int flags, out _, out bool berserkMul, out bool ignoresGuard,
                        out int atkPenalty, out int playerDef, out int nd, out int d0, out int d1, out int d2, out int edie))
                    {
                        if (s.earlyWin == 0 && meta.farm == 0)
                        {
                            meta.aDmg += s.kHpLoss;
                            if (s.eBoss == 0)
                            {
                                meta.aNt++;
                                meta.aNd += s.lastPD > 0 ? s.lastPD : 0;
                                meta.aNk += s.kHpLoss > 0 ? s.kHpLoss : 0;
                            }
                        }
                        meta.g++;
                        FinishAndGatherLane0(ref s, ref meta, runs, T, B, sb.Outp, dStat);
                        sb.Meta[slot] = meta;
                        shCtl[0] = 0;
                    }
                    else
                    {
                        meta.enemy = enemy; meta.eb = eb; meta.flags = flags;
                        meta.berserkMul = berserkMul ? 1 : 0; meta.ignoresGuard = ignoresGuard ? 1 : 0;
                        meta.atkPenalty = atkPenalty; meta.playerDef = playerDef;
                        meta.nd = nd; meta.d0 = d0; meta.d1 = d1; meta.d2 = d2; meta.edie = edie;

                        if ((T[TI.RerollOn] & 1) != 0)
                        {
                            s.rd0 = d0; s.rd1 = d1; s.rd2 = d2;
                            bool useWireRr = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0) && (wc.scope & 8) != 0;
                            if (useWireRr)
                            {
                                int escTurn = s.turn - s.escDelay; if (escTurn < 1) escTurn = 1;
                                int rrAtk = SimKernel.TelegraphAtk(ref s, T, eb, escTurn, s.eTotal, 0, ignoresGuard, playerDef, out _);
                                if (s.bDown != 0) rrAtk = 0;
                                meta.rrAtk = rrAtk;
                                meta.rrBg0 = s.bGauge;
                                meta.rrBgm0 = s.bGaugeMax;
                                meta.rrAttempt = 1;
                                needStartAttempt = true;
                            }
                            else
                            {
                                sb.Meta[slot] = meta;
                                shCtl[0] = 1; // run warp-parallel AxReroll.Phase then resume lane-0 post-reroll
                                shCtl[1] = enemy; shCtl[2] = nd; shCtl[3] = edie;
                                shCtl[4] = ignoresGuard ? 1 : 0; shCtl[5] = berserkMul ? 1 : 0; shCtl[6] = playerDef;
                            }
                        }
                        else
                        {
                            goAfterReroll = true;
                        }
                    }
                }
                else // PhRerollResume
                {
                    s.bGauge = meta.rrBgNow;
                    s.bGaugeMax = meta.rrBgmNow;
                    int pickedCid = meta.uwirPick == 0 ? meta.topM0 : meta.topM1;
                    bool want = pickedCid == UltraWireGpu.TokReroll;
                    if (!want)
                    {
                        goAfterReroll = true;
                    }
                    else
                    {
                        int nd = meta.nd;
                        int keepI = meta.rrKeepI;
                        int cost = meta.rrCost;
                        int attempt = meta.rrAttempt;
                        bool usedFree = AxReroll.SplitFreeLeft(ref s, T) > 0;
                        AxCharge.Consume(ref s, cost, T);
                        bool bag = s.rrDone == 0 && Fx.Owns(ref s, AxRole.PowderPouch);
                        if (usedFree && !bag && s.cbFree >= 1) s.cbFree--;
                        else if (usedFree && !bag && AxDie.SparkLeft(ref s, T) > 0) { s.sparkUsed++; s.rrSparkN++; }
                        if (usedFree && bag) Fx.Mark(ref s, AxRole.PowderPouch);
                        if (!usedFree && !AxDie.Gamble(ref s) && AxDie.Surcharge(ref s, T) > 0) s.rrSurN++;
                        if (AxDie.Gamble(ref s)) { s.php -= DiePassives.GambleHpCost; if (s.ctxHpOn != 0) s.ctxHp = s.php; s.dieN++; }
                        if (keepI >= 0) s.dieN++;
                        s.rrDone = 1;
                        int fc = CombatBridge.FaceN(ref s, T);
                        int fnd = s.ts.foundry;
                        int slCut = Chal.Active(ref s.chal) ? Chal.SinSlothDieCut(s.chal.sinMeta) : 0;
                        for (int i = 0; i < nd; i++)
                        {
                            if (i == keepI) continue;
                            int v = CombatBridge.Face(ref s, T, SimKernel.Range(0, fc, SimKernel.Draw(s.salt, K[TI.K_RerollFace], SimKernel.RngIdx(s.combatSeq, s.turn, 20 + i + attempt * 8))));
                            if (slCut > 0) v = Chal.ApplySlothCut(ref s.chal.slothPack, i, v, slCut);
                            if (fnd > 0) { v += fnd; if (slCut > 0) Chal.AddSlothFoundry(ref s.chal.slothPack, i, fnd); }
                            if (i == 0) s.rd0 = v; else if (i == 1) s.rd1 = v; else s.rd2 = v;
                        }
                        s.rrMask = 0;
                        if (s.vRodDie != keepI) s.vRodDie = -1;
                        if (!usedFree) s.rrCombat++;
                        s.rrTurn++;

                        if (attempt < 2)
                        {
                            meta.rrAttempt = attempt + 1;
                            needStartAttempt = true;
                        }
                        else
                        {
                            goAfterReroll = true;
                        }
                    }
                }

                if (needStartAttempt)
                {
                    int nd = meta.nd;
                    int nth = s.rrCombat + 1;
                    bool canTry = !(AxDie.Gamble(ref s) && s.php <= DiePassives.GambleHpCost);
                    int keepI = canTry ? AxDie.AppraiserKeep(ref s, nd) : -1;
                    int cost = canTry ? AxReroll.SplitCost(ref s, keepI >= 0 ? nd - 1 : nd, nth, T) : 0;
                    if (!canTry || s.charge < cost)
                    {
                        goAfterReroll = true;
                    }
                    else
                    {
                        int fc = CombatBridge.FaceN(ref s, T);
                        bool fastMulti = nd >= 1 && nd <= 3 && DiceStrictlySorted(ref s, T, fc);
                        if (!fastMulti)
                        {
                            goAfterReroll = true;
                        }
                        else
                        {
                            meta.rrKeepI = keepI;
                            meta.rrCost = cost;
                            meta.rrBgNow = s.bGauge;
                            meta.rrBgmNow = s.bGaugeMax;
                            s.bGauge = meta.rrBg0;
                            s.bGaugeMax = meta.rrBgm0;

                            int supCheap = AxReroll.SplitWantsCheap(ref s, meta.enemy, T, nd, meta.rrAtk, out int costK);
                            meta.rrSupWant = supCheap;
                            meta.rrCostK = costK;

                            int e0 = s.eTotal, e1 = s.eDiceSum, rl = s.rlNow, wr = s.wRolled, bz = s.bBlazeOn;
                            int va = s.vAwl, ve = s.vExec, vs = s.vShield; float vd = s.vDodge, vr = s.vRefl;
                            s.eDiceSum = meta.edie;
                            s.bBlazeOn = 0; s.vAwl = 0; s.vExec = 0; s.vShield = 0; s.vDodge = 0f; s.vRefl = 0f;

                            int fnd = s.ts.foundry;
                            var bPrep = SuperWire.PrepBase(T, meta.enemy, s.turn, meta.rrAtk, s.enemyDef, 0, meta.berserkMul != 0, ref s, true);
                            Pk board = AxTerm.Board(ref s);
                            int m = AxTerm.PN(board);
                            TEnv env = AxTerm.Env(ref s, T, meta.rrAtk);
                            AxTerm.PrepBoard(T, ref s, ref board, m, nd, out ulong capsT, out bool hasTgt, out int gearPip, out bool smBase);

                            s.eTotal = e0; s.eDiceSum = e1; s.rlNow = rl; s.wRolled = wr; s.bBlazeOn = bz;
                            s.vAwl = va; s.vExec = ve; s.vShield = vs; s.vDodge = vd; s.vRefl = vr;

                            int total = 1;
                            for (int i = 0; i < nd; i++) total *= fc;
                            int nUnique = nd == 1 ? fc : nd == 2 ? (fc * (fc + 1) >> 1) : (fc * (fc + 1) * (fc + 2) / 6);
                            int jobIdx = Atomic.Add(ref sb.Cnt[C_RrJob], 1);
                            int taskOff = Atomic.Add(ref sb.Cnt[C_RrTask], 1 + nUnique);

                            var job = new SplitRerollJob();
                            job.slot = slot;
                            job.b = PackBT(ref bPrep);
                            job.board = board;
                            job.env = env;
                            job.capsT = capsT;
                            if ((preOutBank & 2) != 0)
                            {
                                AxTerm.SplitPrepDupMasks(T, ref s, ref board, m, gearPip, bPrep.cb.flags,
                                    out job.dupPrev, out job.dupMask, out job.swapOk,
                                    out job.blk0, out job.blk1, out job.blk2, out job.blk3);
                            }
                            job.m = m;
                            job.hasTgt = hasTgt ? 1 : 0;
                            job.gearPip = gearPip;
                            job.smBase = smBase ? 1 : 0;
                            job.dbgStride = T[TI.DbgStride];
                            job.atk = meta.rrAtk;
                            job.edie = meta.edie;
                            job.nd = nd;
                            job.d0 = s.rd0;
                            job.d1 = nd > 1 ? s.rd1 : 0;
                            job.d2 = nd > 2 ? s.rd2 : 0;
                            job.fc = fc;
                            job.fnd = fnd;
                            job.straight = s.dieK == AxDie.K_Straight ? 1 : 0;
                            job.total = total;
                            job.ignoresGuard = meta.ignoresGuard;
                            sb.RrJob[jobIdx] = job;

                            sb.RrTask[taskOff] = PackRrTask(jobIdx, 0, 0, 0, 0);

                            int u = 1;
                            if (nd == 1)
                            {
                                for (int i0 = 0; i0 < fc; i0++)
                                {
                                    int curU = u++;
                                    sb.RrTask[taskOff + curU] = PackRrTask(jobIdx, curU, CombatBridge.Face(ref s, T, i0), 0, 0);
                                }
                            }
                            else if (nd == 2)
                            {
                                for (int i0 = 0; i0 < fc; i0++)
                                {
                                    int f0 = CombatBridge.Face(ref s, T, i0);
                                    for (int i1 = 0; i1 <= i0; i1++)
                                    {
                                        int curU = u++;
                                        sb.RrTask[taskOff + curU] = PackRrTask(jobIdx, curU, f0, CombatBridge.Face(ref s, T, i1), 0);
                                    }
                                }
                            }
                            else
                            {
                                for (int i0 = 0; i0 < fc; i0++)
                                {
                                    int f0 = CombatBridge.Face(ref s, T, i0);
                                    for (int i1 = 0; i1 <= i0; i1++)
                                    {
                                        int f1 = CombatBridge.Face(ref s, T, i1);
                                        for (int i2 = 0; i2 <= i1; i2++)
                                        {
                                            int curU = u++;
                                            sb.RrTask[taskOff + curU] = PackRrTask(jobIdx, curU, f0, f1, CombatBridge.Face(ref s, T, i2));
                                        }
                                    }
                                }
                            }

                            meta.phase = PhNeedRerollEv;
                            sb.Meta[slot] = meta;
                            shCtl[7] = 1;
                        }
                    }
                }

                if (goAfterReroll)
                {
                    sb.Meta[slot] = meta;
                    shCtl[0] = 2;
                }
            }
            Group.Barrier();

            if (shCtl[0] == 1)
            {
                AxReroll.Phase(ref s, shCtl[1], T, K, 0, lane, T, true, shCtl[2], shCtl[3], shCtl[4] != 0, shCtl[5] != 0, shCtl[6]);
                Group.Barrier();
                if (lane == 0) shCtl[0] = 2;
                Group.Barrier();
            }

            if (shCtl[0] == 2)
            {
                if (lane == 0)
                {
                    SplitMeta meta = sb.Meta[slot];
                    int nd = meta.nd;
                    int d0 = meta.d0, d1 = meta.d1, d2 = meta.d2;
                    if ((T[TI.RerollOn] & 1) != 0) { d0 = s.rd0; d1 = s.rd1; d2 = s.rd2; }
                    SimKernel.TurnPreTail(ref s, T, K, 0, true, meta.eb, meta.flags, meta.ignoresGuard != 0, meta.playerDef,
                        nd, ref d0, ref d1, ref d2, meta.edie, out int atk, out int atkPreDef);
                    s.gPairDie = (d0 == d1 || (nd >= 3 && (d0 == d2 || d1 == d2))) ? 1 : 0;

                    // Begin AxTerm.WireW prefix: capture env BEFORE RestB.Prepare + Tac
                    Pk board = AxTerm.Board(ref s);
                    int m = AxTerm.PN(board);
                    TEnv env = AxTerm.Env(ref s, T, atk);
                    AxCrit.DiagBot(ref s, T);
                    int blkCap0 = AxTerm.SplitBlkCap0(T, ref s, ref board, m);
                    RestB.Prepare(ref s, atk + s.sAtk, nd, d0, d1, d2, blkCap0, meta.ignoresGuard != 0, T);
                    Pk boardAfter = AxTerm.Board(ref s);
                    int mAfter = AxTerm.PN(boardAfter);
                    if (mAfter != m) { board = boardAfter; m = mAfter; }

                    meta.d0 = d0; meta.d1 = d1; meta.d2 = d2;
                    meta.atk = atk; meta.atkPreDef = atkPreDef;
                    meta.board = board; meta.m = m;
                    meta.env = env;
                    meta.envB = RestB.ConsOn(T) ? AxTerm.Env(ref s, T, atk) : env;

                    bool useTacW = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0) && (wc.scope & 8) != 0;
                    bool needTac;
                    if (useTacW)
                    {
                        needTac = (s.tcn & 0xFFFFFFF0UL) != 0 && s.ehp > 0 && (
                            (Tac.Cnt(ref s, Tac.KOil) > 0 && s.ts.ign == 0) ||
                            (Tac.Cnt(ref s, Tac.KAcid) > 0) ||
                            (Tac.Cnt(ref s, Tac.KNeedle) > 0 && s.tNeedle == 0) ||
                            (Tac.Cnt(ref s, Tac.KChisel) > 0) ||
                            (Tac.Cnt(ref s, Tac.KSand) > 0) ||
                            (Tac.Cnt(ref s, Tac.KOrb) > 0 && s.ts.dbl == 0) ||
                            (Tac.Cnt(ref s, Tac.KMerc) > 0 && AxTerm.PN(s.hand) > 0));
                    }
                    else
                    {
                        needTac = (s.tcn & 0xFFFFFFFFUL) != 0;
                    }
                    if (needTac)
                    {
                        int pos = Atomic.Add(ref sb.Cnt[C_Tac], 1);
                        sb.QTac[pos] = slot;
                    }
                    else
                    {
                        int pos = Atomic.Add(ref sb.Cnt[C_Wire], 1);
                        sb.QWire[pos] = slot;
                    }
                    sb.Meta[slot] = meta;
                    shCtl[7] = 1;
                }
                Group.Barrier();
            }

            if (shCtl[7] != 0)
                SaveStWarp(sb.St, slot, shSt, lane);
        }

        // =====================================================================
        //  KERNEL 3 (HOTTEST): Massively Parallel 1-Warp-Per-(Combat, Multiset)
        //  BestAndExpected Evaluator — zero-loop 1-task-per-warp for optimal SM dynamic load balancing,
        //  64-bit vectorized LoadStWarp, shared-memory BT/Pk/TEnv, supports dynamic count (fixedTasks < 0).
        //  Launch: (nRrTasks, 32)
        // =====================================================================
        public static void KernelRerollEvalMultisets(
            ArrayView<int> T, SplitBufs sb, int fixedTasks)
        {
            int nRrTasks = fixedTasks < 0 ? sb.Cnt[C_RrTask] : fixedTasks;
            int tid = Grid.IdxX;
            int lane = Group.IdxX;
            if (tid >= nRrTasks) return;

            ulong packed = sb.RrTask[tid];
            int jobIdx = (int)(packed & 0xFFFFFFUL);
            int uIdx = (int)((packed >> 24) & 0xFFUL);

            var shSt = SharedMemory.Allocate<St>(1);
            var shB = SharedMemory.Allocate<SuperWire.BT>(1);
            var shBoard = SharedMemory.Allocate<Pk>(1);
            var shEnv = SharedMemory.Allocate<TEnv>(1);
            var shU64 = SharedMemory.Allocate<ulong>(6); // [0]=capsT,[1]=dupPrev,[2..5]=blk0..3
            var shI = SharedMemory.Allocate<int>(13); // [0]=slot,[1]=m,[2]=hasTgt,[3]=gearPip,[4]=smBase,[5]=dupMask,[6]=atk,[7]=nd,[8]=h0,[9]=h1,[10]=h2,[11]=swapOk
            ref St s = ref shSt[0];

            int slot0 = sb.RrJob[jobIdx].slot;
            LoadStWarp(sb.St, slot0, shSt, lane);

            if (lane == 0)
            {
                ref SplitRerollJob job = ref sb.RrJob[jobIdx];
                s.eDiceSum = job.edie;
                s.bBlazeOn = 0;
                s.vAwl = 0;
                s.vExec = 0;
                s.vShield = 0;
                s.vDodge = 0f;
                s.vRefl = 0f;

                int nd = job.nd;
                int h0, h1, h2;
                if (uIdx == 0) { h0 = job.d0; h1 = job.d1; h2 = job.d2; }
                else
                {
                    h0 = (int)((packed >> 32) & 0xFFUL);
                    h1 = (int)((packed >> 40) & 0xFFUL);
                    h2 = (int)((packed >> 48) & 0xFFUL);
                }

                // Exact AxReroll.EvalHyp preamble (term == true)
                s.rlNow = AxRole.RoleOf(nd, Chal.RoleDie(s.chal.slothPack, 0, h0), Chal.RoleDie(s.chal.slothPack, 1, h1), Chal.RoleDie(s.chal.slothPack, 2, h2), job.straight != 0, false) + 1;
                s.wRolled = h0;
                if (nd > 1 && h1 > s.wRolled) s.wRolled = h1;
                if (nd > 2 && h2 > s.wRolled) s.wRolled = h2;
                bool same = s.pdOn != 0 && h0 == s.pd0 && (nd < 2 || h1 == s.pd1) && (nd < 3 || h2 == s.pd2);
                int fnd = job.fnd;
                s.wN0 = same ? Chal.RoleDie(s.chal.slothPack, 0, s.rd0) - (s.vRodDie == 0 ? 0 : fnd) : h0;
                s.wN1 = same ? Chal.RoleDie(s.chal.slothPack, 1, s.rd1) - (s.vRodDie == 1 ? 0 : fnd) : h1;
                s.wN2 = same ? Chal.RoleDie(s.chal.slothPack, 2, s.rd2) - (s.vRodDie == 2 ? 0 : fnd) : h2;

                shB[0] = UnpackBT(ref job.b);
                shBoard[0] = job.board;
                shEnv[0] = job.env;
                SuperWire.PrepDice(T, nd, h0, h1, h2, job.atk, s.enemyDef, 0, true, ref s, ref shB[0]);

                shU64[0] = job.capsT;
                shU64[1] = job.dupPrev;
                shU64[2] = job.blk0;
                shU64[3] = job.blk1;
                shU64[4] = job.blk2;
                shU64[5] = job.blk3;

                shI[0] = job.slot;
                shI[1] = job.m;
                shI[2] = job.hasTgt;
                shI[3] = job.gearPip;
                shI[4] = job.smBase;
                shI[5] = job.dupMask;
                shI[6] = job.atk;
                shI[7] = nd;
                shI[8] = h0;
                shI[9] = h1;
                shI[10] = h2;
                shI[11] = job.swapOk;
                shI[12] = job.ignoresGuard;
            }
            Group.Barrier();

            float u = AxTerm.SplitChooseMaxOnly(T, ref shB[0], ref shBoard[0], shI[1], shU64[0],
                shI[2] != 0, shI[3], shI[4] != 0,
                shU64[1], shI[5], shI[11], shU64[2], shU64[3], shU64[4], shU64[5],
                shI[7], shI[8], shI[9], shI[10],
                shI[6], s.enemyDef, shI[12] != 0, 0, ref shEnv[0], lane, ref s);

            if (lane == 0)
            {
                sb.RrOut[(long)jobIdx * RrOutStride + uIdx] = u;
                if (uIdx == 0)
                {
                    sb.RrJob[jobIdx].critPCur = shB[0].cb.p;
                    sb.RrJob[jobIdx].dFullCur = shB[0].dFull;
                }
            }
        }

        // =====================================================================
        //  KERNEL 4: Exact Order Reduction for BestAndExpected + Pack Reroll UWIR Batch
        //  Launch: (nRrJobs, 32) — 32 lanes preload RrOut into shared, zero div/mod reduction
        // =====================================================================
        public static void KernelRerollPackUwir(
            ArrayView<int> T, WireCtx wc, SplitBufs sb, int nRrJobs)
        {
            int lim = nRrJobs < 0 ? sb.Cnt[C_RrJob] : nRrJobs;
            int j = Grid.IdxX;
            int lane = Group.IdxX;
            if (j >= lim) return;

            var shOut = SharedMemory.Allocate<float>(RrOutStride);
            var shCid = SharedMemory.Allocate<int>(3); // [0]=cid0, [1]=cid1, [2]=slot

            long outBase = (long)j * RrOutStride;
            for (int k = lane; k < RrOutStride; k += 32)
                shOut[k] = sb.RrOut[outBase + k];
            Group.Barrier();

            int cOff = j * 2;

            if (lane == 0)
            {
                ref SplitRerollJob job = ref sb.RrJob[j];
                int slot = job.slot;
                shCid[2] = slot;
                int fc = job.fc, nd = job.nd, total = job.total;
                float cur = shOut[0];
                double acc = 0.0;
                // Exact code = 0..total-1 summation order (c0 varies fastest, then c1, then c2) with zero integer div/mod
                if (nd == 1)
                {
                    for (int a = 0; a < fc; a++) acc += shOut[1 + a];
                }
                else if (nd == 2)
                {
                    for (int c1 = 0; c1 < fc; c1++)
                    {
                        for (int c0 = 0; c0 < fc; c0++)
                        {
                            int a = c0 >= c1 ? c0 : c1;
                            int b = c0 >= c1 ? c1 : c0;
                            acc += shOut[1 + ((a * (a + 1)) >> 1) + b];
                        }
                    }
                }
                else
                {
                    for (int c2 = 0; c2 < fc; c2++)
                    {
                        for (int c1 = 0; c1 < fc; c1++)
                        {
                            for (int c0 = 0; c0 < fc; c0++)
                            {
                                int a = c0, b = c1, c = c2, tmp;
                                if (a < b) { tmp = a; a = b; b = tmp; }
                                if (b < c) { tmp = b; b = c; c = tmp; }
                                if (a < b) { tmp = a; a = b; b = tmp; }
                                int uIdx = 1 + (a * (a + 1) * (a + 2)) / 6 + ((b * (b + 1)) >> 1) + c;
                                acc += shOut[uIdx];
                            }
                        }
                    }
                }
                float ev = (float)(acc / total);

                ref St s = ref sb.St[slot];
                SplitMeta meta = sb.Meta[slot];

                bool supWant;
                if (meta.rrSupWant < 0)
                {
                    s.rrCur = (int)Interop.FloatAsInt(cur);
                    s.rrEv = (int)Interop.FloatAsInt(ev);
                    float rK = FX.Div((float)s.charge, (float)CombatManager.ChargeMax);
                    rK = rK < 0f ? 0f : (rK > 1f ? 1f : rK);
                    float scK = FX.Sub(1f, rK);
                    supWant = FX.Sub(ev, FX.Mul(FX.Mul(AxReroll.SplitChargeUtility(), scK), (float)meta.rrCostK)) > cur;
                }
                else
                {
                    supWant = meta.rrSupWant != 0;
                }

                float gain = FX.Sub(ev, cur);
                float rChg = FX.Div((float)s.charge, (float)CombatManager.ChargeMax);
                rChg = rChg < 0f ? 0f : (rChg > 1f ? 1f : rChg);
                float scarcity = FX.Sub(1f, rChg);
                float costWorth = FX.Mul(FX.Mul(AxReroll.SplitChargeUtility(), scarcity), (float)meta.rrCost);
                float margin = FX.Sub(gain, costWorth);

                TEnv env = job.env;
                int boardCount = AxTerm.PN(s.perm) + AxTerm.PN(s.hand);
                int d0 = job.d0, d1 = job.d1, d2 = job.d2;

                int encOff = j * UWI.EncIn;
                FillStateDirect(sb.UwirEncIn, encOff, meta.depth, wc, meta.enemy, s.turn,
                    job.critPCur, job.dFullCur, boardCount, nd, d0, d1, d2, s.enemyDef, ref env, ref s);

                float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                float pScale = UltraWireGpu.PriorScale(wc.scope);
                int cid0 = supWant ? UltraWireGpu.TokReroll : UltraWireGpu.TokKeepRoll;
                int cid1 = supWant ? UltraWireGpu.TokKeepRoll : UltraWireGpu.TokReroll;
                shCid[0] = cid0;
                shCid[1] = cid1;
                sb.UwirCid[cOff + 0] = cid0;
                sb.UwirCid[cOff + 1] = cid1;

                int dSum = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
                float f2  = FX.Div((float)meta.rrAttempt, 3f);
                float f3  = FX.Div((float)meta.rrCost, 10f);
                float f4  = FX.Div((float)env.charge, 20f);
                float f5  = FX.Div((float)(env.charge - meta.rrCost), 20f);
                float f6  = FX.Div((float)nd, 3f);
                float f7  = FX.Div((float)dSum, 18f);
                float f8  = meta.rrKeepI >= 0 ? 1f : 0f;
                float f9  = FX.Div(gain, mhp);
                float f10 = FX.Div(costWorth, mhp);
                float f11 = FX.Div(margin, mhp);
                float f12 = supWant ? 1f : 0f;

                float absM = margin < 0f ? -margin : margin;
                float denom = UltraWireGpu.MaxF(4f, FX.Mul(0.08f, mhp));
                float rawP = FX.Div(-absM, denom);
                float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
                float p1 = FX.Mul(clampedP, pScale);

                for (int ci = 0; ci < 2; ci++)
                {
                    int f = (cOff + ci) * TailCols + UWI.Emb;
                    sb.UwirCandTail[f + 0]  = -2f;
                    sb.UwirCandTail[f + 1]  = ci == 0 ? 1f : 0f;
                    sb.UwirCandTail[f + 2]  = f2;
                    sb.UwirCandTail[f + 3]  = f3;
                    sb.UwirCandTail[f + 4]  = f4;
                    sb.UwirCandTail[f + 5]  = f5;
                    sb.UwirCandTail[f + 6]  = f6;
                    sb.UwirCandTail[f + 7]  = f7;
                    sb.UwirCandTail[f + 8]  = f8;
                    sb.UwirCandTail[f + 9]  = f9;
                    sb.UwirCandTail[f + 10] = f10;
                    sb.UwirCandTail[f + 11] = f11;
                    sb.UwirCandTail[f + 12] = f12;
                    for (int k = 13; k <= 18; k++) sb.UwirCandTail[f + k] = 0f;
                    sb.UwirCandTail[f + 19] = ci == 0 ? 0f : p1;
                }

                sb.UwirSlot[j] = slot;
                sb.UwirNc[j] = 2;
                sb.UwirCOff[j] = cOff;

                meta.phase = PhWaitUwirReroll;
                meta.uwirNc = 2;
                meta.uwirSubStep = 1 + meta.rrAttempt;
                meta.topM0 = cid0;
                meta.topM1 = cid1;
                sb.Meta[slot] = meta;
            }
            Group.Barrier();

            // 32 lanes copy precomputed OwnPool -> EncIn[28..91] AND lookup candidate ItemEmb -> CandTail[0..31]
            int slot2 = shCid[2];
            int poolOff = slot2 * (2 * UWI.Emb);
            int encOff2 = j * UWI.EncIn;
            sb.UwirEncIn[encOff2 + UWI.Msd + lane] = sb.OwnPool[poolOff + lane];
            sb.UwirEncIn[encOff2 + UWI.Msd + UWI.Emb + lane] = sb.OwnPool[poolOff + UWI.Emb + lane];

            for (int ci = 0; ci < 2; ci++)
            {
                int cid = shCid[ci];
                sb.UwirCandTail[(cOff + ci) * TailCols + lane] =
                    (cid > 0 && cid < UWI.Vocab) ? wc.W[UWI.O_ItemEmb + cid * UWI.Emb + lane] : 0f;
            }
        }

        // =====================================================================
        //  SHARED COALESCED INLINE UWIR FORWARD + SAMPLE + GTRJ v2 HELPER
        //  Uses transposed weights sb.WT (128B contiguous warp loads, bit-exact FP32 order).
        // =====================================================================
        [MethodImpl(MethodImplOptions.NoInlining)]
        static int EvalUwirSharedCoalesced(
            WireCtx wc, SplitBufs sb, int slot, int runSlot, int nOwned, int ownOver, int turn,
            int nc, int subStep, int lane, ref St s,
            ArrayView<float> sEncIn, ArrayView<float> sCandFeat, ArrayView<int> sCandCid,
            ArrayView<float> sTmp, ArrayView<float> sLogits, ArrayView<int> sPrng, ArrayView<int> sPickOut)
        {
            // 1. Copy EncIn[92] -> sTmp[92]
            for (int k = lane; k < UWI.EncIn; k += 32) sTmp[k] = sEncIn[k];
            Group.Barrier();

            // 2. H1[128] = tanh(Enc0W @ EncIn + Enc0B)
            int r0 = lane, r1 = lane + 32, r2 = lane + 64, r3 = lane + 96;
            float a0 = wc.W[UWI.O_Enc0B + r0], a1 = wc.W[UWI.O_Enc0B + r1], a2 = wc.W[UWI.O_Enc0B + r2], a3 = wc.W[UWI.O_Enc0B + r3];
            int wBase = WT_Enc0;
            for (int c = 0; c < UWI.EncIn; c++, wBase += UWI.H)
            {
                float x = sTmp[c];
                a0 += sb.WT[wBase + r0] * x;
                a1 += sb.WT[wBase + r1] * x;
                a2 += sb.WT[wBase + r2] * x;
                a3 += sb.WT[wBase + r3] * x;
            }
            Group.Barrier();
            sTmp[r0] = UltraMath.TanhF(a0);
            sTmp[r1] = UltraMath.TanhF(a1);
            sTmp[r2] = UltraMath.TanhF(a2);
            sTmp[r3] = UltraMath.TanhF(a3);
            Group.Barrier();

            // 3. E[128] = tanh(Enc2W @ H1 + Enc2B)
            a0 = wc.W[UWI.O_Enc2B + r0]; a1 = wc.W[UWI.O_Enc2B + r1]; a2 = wc.W[UWI.O_Enc2B + r2]; a3 = wc.W[UWI.O_Enc2B + r3];
            wBase = WT_Enc2;
            for (int c = 0; c < UWI.H; c++, wBase += UWI.H)
            {
                float x = sTmp[c];
                a0 += sb.WT[wBase + r0] * x;
                a1 += sb.WT[wBase + r1] * x;
                a2 += sb.WT[wBase + r2] * x;
                a3 += sb.WT[wBase + r3] * x;
            }
            Group.Barrier();
            sTmp[r0] = UltraMath.TanhF(a0);
            sTmp[r1] = UltraMath.TanhF(a1);
            sTmp[r2] = UltraMath.TanhF(a2);
            sTmp[r3] = UltraMath.TanhF(a3);
            Group.Barrier();

            // 4. Ubase[128] = Sc0B + Sc0W[:, 0:128] @ E (in registers!)
            float u0 = wc.W[UWI.O_Sc0B + r0], u1 = wc.W[UWI.O_Sc0B + r1], u2 = wc.W[UWI.O_Sc0B + r2], u3 = wc.W[UWI.O_Sc0B + r3];
            wBase = WT_Sc0;
            for (int c = 0; c < UWI.H; c++, wBase += UWI.H)
            {
                float x = sTmp[c];
                u0 += sb.WT[wBase + r0] * x;
                u1 += sb.WT[wBase + r1] * x;
                u2 += sb.WT[wBase + r2] * x;
                u3 += sb.WT[wBase + r3] * x;
            }
            int wTailBase = WT_Sc0 + UWI.H * UWI.H;

            // 5. Score each candidate in-place in sTmp[0..51] (exact UltraWireGpu.ForwardWire FP32 order)
            for (int ci = 0; ci < nc; ci++)
            {
                Group.Barrier();
                int cid = sCandCid[ci];
                sTmp[lane] = (cid > 0 && cid < UWI.Vocab) ? wc.W[UWI.O_ItemEmb + cid * UWI.Emb + lane] : 0f;
                if (lane < UWI.Mcd) sTmp[UWI.Emb + lane] = sCandFeat[ci * UWI.Mcd + lane];
                Group.Barrier();

                float p0 = u0, p1 = u1, p2 = u2, p3 = u3;
                int wb = wTailBase;
                for (int c = 0; c < TailCols; c++, wb += UWI.H)
                {
                    float x = sTmp[c];
                    p0 += sb.WT[wb + r0] * x;
                    p1 += sb.WT[wb + r1] * x;
                    p2 += sb.WT[wb + r2] * x;
                    p3 += sb.WT[wb + r3] * x;
                }
                float prior = lane == 0 ? sTmp[UWI.Emb + 19] : 0f;
                Group.Barrier();
                sTmp[r0] = UltraMath.TanhF(p0);
                sTmp[r1] = UltraMath.TanhF(p1);
                sTmp[r2] = UltraMath.TanhF(p2);
                sTmp[r3] = UltraMath.TanhF(p3);
                Group.Barrier();
                if (lane == 0)
                {
                    float rawLogit = wc.W[UWI.O_Sc2B];
                    for (int r = 0; r < UWI.H; r++) rawLogit += wc.W[UWI.O_Sc2W + r] * sTmp[r];
                    sLogits[ci] = prior + rawLogit;
                }
            }
            Group.Barrier();

            if (lane == 0)
            {
                double mxL = double.NegativeInfinity;
                for (int i = 0; i < nc; i++) if (sLogits[i] > mxL) mxL = sLogits[i];
                double p0 = 0.0, p1 = 0.0, p2 = 0.0, p3 = 0.0, p4 = 0.0, p5 = 0.0, p6 = 0.0, p7 = 0.0, p8 = 0.0, p9 = 0.0, z = 0.0;
                for (int i = 0; i < nc; i++)
                {
                    double pr = UltraMath.ExpD((double)sLogits[i] - mxL);
                    if (i == 0) p0 = pr; else if (i == 1) p1 = pr; else if (i == 2) p2 = pr; else if (i == 3) p3 = pr; else if (i == 4) p4 = pr;
                    else if (i == 5) p5 = pr; else if (i == 6) p6 = pr; else if (i == 7) p7 = pr; else if (i == 8) p8 = pr; else p9 = pr;
                    z += pr;
                }

                int pick = 0;
                if (wc.mode == 1)
                {
                    for (int i = 1; i < nc; i++) if (sLogits[i] > sLogits[pick]) pick = i;
                }
                else
                {
                    int ps = wc.BR.Length > 1 ? wc.BR[runSlot * UltraGpu.BrW + UltraGpu.BR_PSalt] : 0;
                    int turnKey = subStep == 0 ? turn : (turn * 32 + subStep);
                    int seed = unchecked(wc.RunIdx[runSlot] * 7919 + s.combatSeq * 65537 + turnKey * 257 + wc.wver * 104729 + 54321 + ps * 15485863);
                    double uDraw = UltraWireGpu.SampleCompatFirstDouble(seed, sPrng) * z, cAcc = 0.0;
                    pick = nc - 1;
                    for (int i = 0; i < nc; i++)
                    {
                        double pi = UltraWireGpu.AtP(i, p0, p1, p2, p3, p4, p5, p6, p7, p8, p9);
                        cAcc += pi;
                        if (uDraw < cAcc) { pick = i; break; }
                    }
                }

                if (wc.plCap > 0)
                {
                    double pSel = UltraWireGpu.AtP(pick, p0, p1, p2, p3, p4, p5, p6, p7, p8, p9);
                    float lp = (float)UltraMath.LogD(pSel / z);
                    int so = runSlot * UltraGpu.SStride;
                    int decIdx = wc.S[so + UltraGpu.SS_Dec];
                    int fl = wc.S[so + UltraGpu.SS_Flags] | ownOver;
                    int words = UltraGpu.PL_Head + UWI.Msd + nc * UWI.Mcd + ((nOwned + nc + 1) >> 1);
                    ulong uoff = Atomic.Add(ref wc.PC[0], (ulong)words);
                    if (uoff + (ulong)words <= (ulong)wc.plCap)
                    {
                        long off = (long)uoff;
                        wc.PL[off + UltraGpu.PL_Run] = runSlot;
                        wc.PL[off + UltraGpu.PL_Dec] = decIdx;
                        wc.PL[off + UltraGpu.PL_Sizes] = nOwned | (nc << 8) | (UltraWireGpu.PortWire << 16);
                        wc.PL[off + UltraGpu.PL_Act] = pick;
                        wc.PL[off + UltraGpu.PL_Bot] = 0;
                        wc.PL[off + UltraGpu.PL_Lp] = (int)Interop.FloatAsInt(lp);
                        long w = off + UltraGpu.PL_Head;
                        for (int k = 0; k < UWI.Msd; k++) wc.PL[w++] = (int)Interop.FloatAsInt(sEncIn[k]);
                        for (int k = 0; k < nc * UWI.Mcd; k++) wc.PL[w++] = (int)Interop.FloatAsInt(sCandFeat[k]);
                        int nid = nOwned + nc;
                        int ownBase = slot * UltraWireGpu.MaxWireOwned;
                        for (int k = 0; k < nid; k += 2)
                        {
                            int a0i = k < nOwned ? (int)sb.OwnToks[ownBase + k] : sCandCid[k - nOwned];
                            int k1 = k + 1;
                            int a1i = k1 >= nid ? 0 : k1 < nOwned ? (int)sb.OwnToks[ownBase + k1] : sCandCid[k1 - nOwned];
                            wc.PL[w++] = (a0i & 0xFFFF) | (a1i << 16);
                        }
                    }
                    else
                    {
                        if (uoff < (ulong)wc.plCap) wc.PL[(long)uoff + UltraGpu.PL_Run] = -1;
                        fl |= UltraGpu.FlagDecOver;
                    }
                    wc.S[so + UltraGpu.SS_Flags] = fl;
                    wc.S[so + UltraGpu.SS_Dec] = decIdx + 1;
                    wc.S[so + UltraGpu.SS_Port + UltraWireGpu.PortWire] = wc.S[so + UltraGpu.SS_Port + UltraWireGpu.PortWire] + 1;
                }
                sPickOut[0] = pick;
            }
            Group.Barrier();
            return sPickOut[0];
        }

        // =====================================================================
        //  KERNEL 4B: Fused Reroll Exact-Order Reduction + Coalesced Inline UWIR + Queue Dispatch
        //  Used when nRrJob <= smallB (eliminates 1 kernel launch + all global UwirEncIn/CandTail traffic!)
        //  Launch: (nRrJobs, 32)
        // =====================================================================
        public static void KernelRerollPackAndSelectSmall(
            ArrayView<int> T, WireCtx wc, SplitBufs sb, int nRrJobs, ArrayView<int> qOut)
        {
            int lim = nRrJobs < 0 ? sb.Cnt[C_RrJob] : nRrJobs;
            int j = Grid.IdxX;
            int lane = Group.IdxX;
            if (j >= lim) return;

            var shOut = SharedMemory.Allocate<float>(RrOutStride);
            var sEncIn = SharedMemory.Allocate<float>(UWI.EncIn);
            var sCandFeat = SharedMemory.Allocate<float>(2 * UWI.Mcd);
            var sTmp = SharedMemory.Allocate<float>(UWI.H);
            var sLogits = SharedMemory.Allocate<float>(2);
            var sCandCid = SharedMemory.Allocate<int>(2);
            var sPrng = SharedMemory.Allocate<int>(56);
            var shMeta = SharedMemory.Allocate<int>(6); // [0]=slot,[1]=runSlot,[2]=nOwned,[3]=ownOver,[4]=turn,[5]=subStep
            var sPick = SharedMemory.Allocate<int>(1);

            long outBase = (long)j * RrOutStride;
            for (int k = lane; k < RrOutStride; k += 32)
                shOut[k] = sb.RrOut[outBase + k];
            Group.Barrier();

            if (lane == 0)
            {
                ref SplitRerollJob job = ref sb.RrJob[j];
                int slot = job.slot;
                int fc = job.fc, nd = job.nd, total = job.total;
                float cur = shOut[0];
                double acc = 0.0;
                if (nd == 1)
                {
                    for (int a = 0; a < fc; a++) acc += shOut[1 + a];
                }
                else if (nd == 2)
                {
                    for (int c1 = 0; c1 < fc; c1++)
                    {
                        for (int c0 = 0; c0 < fc; c0++)
                        {
                            int a = c0 >= c1 ? c0 : c1;
                            int b = c0 >= c1 ? c1 : c0;
                            acc += shOut[1 + ((a * (a + 1)) >> 1) + b];
                        }
                    }
                }
                else
                {
                    for (int c2 = 0; c2 < fc; c2++)
                    {
                        for (int c1 = 0; c1 < fc; c1++)
                        {
                            for (int c0 = 0; c0 < fc; c0++)
                            {
                                int a = c0, b = c1, c = c2, tmp;
                                if (a < b) { tmp = a; a = b; b = tmp; }
                                if (b < c) { tmp = b; b = c; c = tmp; }
                                if (a < b) { tmp = a; a = b; b = tmp; }
                                int uIdx = 1 + (a * (a + 1) * (a + 2)) / 6 + ((b * (b + 1)) >> 1) + c;
                                acc += shOut[uIdx];
                            }
                        }
                    }
                }
                float ev = (float)(acc / total);

                ref St s = ref sb.St[slot];
                SplitMeta meta = sb.Meta[slot];

                bool supWant;
                if (meta.rrSupWant < 0)
                {
                    s.rrCur = (int)Interop.FloatAsInt(cur);
                    s.rrEv = (int)Interop.FloatAsInt(ev);
                    float rK = FX.Div((float)s.charge, (float)CombatManager.ChargeMax);
                    rK = rK < 0f ? 0f : (rK > 1f ? 1f : rK);
                    float scK = FX.Sub(1f, rK);
                    supWant = FX.Sub(ev, FX.Mul(FX.Mul(AxReroll.SplitChargeUtility(), scK), (float)meta.rrCostK)) > cur;
                }
                else
                {
                    supWant = meta.rrSupWant != 0;
                }

                float gain = FX.Sub(ev, cur);
                float rChg = FX.Div((float)s.charge, (float)CombatManager.ChargeMax);
                rChg = rChg < 0f ? 0f : (rChg > 1f ? 1f : rChg);
                float scarcity = FX.Sub(1f, rChg);
                float costWorth = FX.Mul(FX.Mul(AxReroll.SplitChargeUtility(), scarcity), (float)meta.rrCost);
                float margin = FX.Sub(gain, costWorth);

                TEnv env = job.env;
                int boardCount = AxTerm.PN(s.perm) + AxTerm.PN(s.hand);
                int d0 = job.d0, d1 = job.d1, d2 = job.d2;
                FillStateDirect(sEncIn, 0, meta.depth, wc, meta.enemy, s.turn,
                    job.critPCur, job.dFullCur, boardCount, nd, d0, d1, d2, s.enemyDef, ref env, ref s);

                float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                float pScale = UltraWireGpu.PriorScale(wc.scope);
                int cid0 = supWant ? UltraWireGpu.TokReroll : UltraWireGpu.TokKeepRoll;
                int cid1 = supWant ? UltraWireGpu.TokKeepRoll : UltraWireGpu.TokReroll;
                sCandCid[0] = cid0;
                sCandCid[1] = cid1;

                int dSum = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
                float f2  = FX.Div((float)meta.rrAttempt, 3f);
                float f3  = FX.Div((float)meta.rrCost, 10f);
                float f4  = FX.Div((float)env.charge, 20f);
                float f5  = FX.Div((float)(env.charge - meta.rrCost), 20f);
                float f6  = FX.Div((float)nd, 3f);
                float f7  = FX.Div((float)dSum, 18f);
                float f8  = meta.rrKeepI >= 0 ? 1f : 0f;
                float f9  = FX.Div(gain, mhp);
                float f10 = FX.Div(costWorth, mhp);
                float f11 = FX.Div(margin, mhp);
                float f12 = supWant ? 1f : 0f;

                float absM = margin < 0f ? -margin : margin;
                float denom = UltraWireGpu.MaxF(4f, FX.Mul(0.08f, mhp));
                float rawP = FX.Div(-absM, denom);
                float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
                float p1 = FX.Mul(clampedP, pScale);

                for (int ci = 0; ci < 2; ci++)
                {
                    int f = ci * UWI.Mcd;
                    sCandFeat[f + 0]  = -2f;
                    sCandFeat[f + 1]  = ci == 0 ? 1f : 0f;
                    sCandFeat[f + 2]  = f2;
                    sCandFeat[f + 3]  = f3;
                    sCandFeat[f + 4]  = f4;
                    sCandFeat[f + 5]  = f5;
                    sCandFeat[f + 6]  = f6;
                    sCandFeat[f + 7]  = f7;
                    sCandFeat[f + 8]  = f8;
                    sCandFeat[f + 9]  = f9;
                    sCandFeat[f + 10] = f10;
                    sCandFeat[f + 11] = f11;
                    sCandFeat[f + 12] = f12;
                    for (int k = 13; k <= 18; k++) sCandFeat[f + k] = 0f;
                    sCandFeat[f + 19] = ci == 0 ? 0f : p1;
                }

                meta.topM0 = cid0;
                meta.topM1 = cid1;
                sb.Meta[slot] = meta;

                shMeta[0] = slot;
                shMeta[1] = meta.r;
                shMeta[2] = meta.nOwned;
                shMeta[3] = meta.ownOver;
                shMeta[4] = s.turn;
                shMeta[5] = 1 + meta.rrAttempt;
            }
            Group.Barrier();

            int slot2 = shMeta[0];
            int poolOff = slot2 * (2 * UWI.Emb);
            sEncIn[UWI.Msd + lane] = sb.OwnPool[poolOff + lane];
            sEncIn[UWI.Msd + UWI.Emb + lane] = sb.OwnPool[poolOff + UWI.Emb + lane];
            Group.Barrier();

            int pick = EvalUwirSharedCoalesced(wc, sb, slot2, shMeta[1], shMeta[2], shMeta[3], shMeta[4],
                2, shMeta[5], lane, ref sb.St[slot2], sEncIn, sCandFeat, sCandCid, sTmp, sLogits, sPrng, sPick);

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot2];
                meta.uwirPick = pick;
                meta.phase = PhRerollResume;
                int pos = Atomic.Add(ref sb.Cnt[C_PreNext], 1);
                qOut[pos] = slot2;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int SplitTacConsTok(ArrayView<int> T, ArrayView<int> UT, int j)
        {
            int tBase = T[TI.ItemBase] + TI.I_Tac;
            int wantSt = RestB.NK + j;
            int oConsTok = UT[UTI.O_ConsTokIdx];
            for (int cid = 0; cid < 32; cid++)
                if (T[tBase + Tac.T_RunMap + cid] == wantSt) return UT[oConsTok + cid];
            return 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float SplitTacGainAt(int j, float g1, float g2, float g3, float g4, float g5, float g6, float g7)
            => j == 1 ? g1 : j == 2 ? g2 : j == 3 ? g3 : j == 4 ? g4 : j == 5 ? g5 : j == 6 ? g6 : g7;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void SplitFillTacticCand(ArrayView<float> sCandFeat, ArrayView<int> sCandCid, WireCtx wc,
            int maxHp, int ci, int cid, bool isHold, float keepVal, float gainJ,
            float netAdv, float supAdv, int cntJ, bool isBoss, bool isElite, bool shopAhead)
        {
            sCandCid[ci] = cid;
            float mhp = (float)(maxHp > 1 ? maxHp : 1);
            float pScale = UltraWireGpu.PriorScale(wc.scope);
            int f = ci * UWI.Mcd;
            sCandFeat[f + 0] = -3f;
            sCandFeat[f + 1] = ci == 0 ? 1f : 0f;
            sCandFeat[f + 2] = FX.Div(keepVal, mhp);
            sCandFeat[f + 3] = isHold ? 0f : FX.Div(gainJ, mhp);
            sCandFeat[f + 4] = FX.Div(netAdv, mhp);
            sCandFeat[f + 5] = isHold ? 0f : FX.Div((float)cntJ, 4f);
            sCandFeat[f + 6] = isBoss ? 1f : 0f;
            sCandFeat[f + 7] = isElite ? 1f : 0f;
            sCandFeat[f + 8] = shopAhead ? 1f : 0f;
            for (int k = 9; k <= 18; k++) sCandFeat[f + k] = 0f;
            if (ci == 0)
            {
                sCandFeat[f + 19] = 0f;
            }
            else
            {
                float diff = FX.Sub(netAdv, supAdv);
                float absD = diff < 0f ? -diff : diff;
                float denom = UltraWireGpu.MaxF(4f, FX.Mul(0.08f, mhp));
                float rawP = FX.Div(-absD, denom);
                float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
                sCandFeat[f + 19] = FX.Mul(clampedP, pScale);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static float SplitTacBestShared(
            ArrayView<int> T, ref St s, ArrayView<SuperWire.BT> shB, ArrayView<Pk> shBoard, ArrayView<TEnv> shEnv,
            ArrayView<int> shBest, ArrayView<ulong> shU64, int enemy, int m, int nd, int e0, int e1, int e2,
            int atk, bool ignoresGuard, int atkPenalty, bool berserkMul, int useDup, int lane)
        {
            if (lane == 0)
            {
                shEnv[0] = AxTerm.Env(ref s, T, atk);
                shB[0] = SuperWire.Prep(T, enemy, s.turn, nd, e0, e1, e2, atk, s.enemyDef, atkPenalty, berserkMul, ref s, true);
                AxTerm.PrepBoard(T, ref s, ref shBoard[0], m, nd, out ulong caps, out bool hasTgt, out int gearPip, out bool smBase);
                shU64[0] = caps;
                if (useDup != 0)
                {
                    AxTerm.SplitPrepDupMasks(T, ref s, ref shBoard[0], m, gearPip, shB[0].cb.flags,
                        out ulong dupPrev, out int dupMask, out int swapOk,
                        out ulong blk0, out ulong blk1, out ulong blk2, out ulong blk3);
                    shU64[1] = dupPrev;
                    shU64[2] = blk0;
                    shU64[3] = blk1;
                    shU64[4] = blk2;
                    shU64[5] = blk3;
                    shBest[0] = dupMask;
                    shBest[1] = swapOk;
                }
                else
                {
                    shU64[1] = 0UL; shU64[2] = 0UL; shU64[3] = 0UL; shU64[4] = 0UL; shU64[5] = 0UL;
                    shBest[0] = 0;
                    shBest[1] = 0;
                }
                shBest[2] = hasTgt ? 1 : 0;
                shBest[3] = gearPip;
                shBest[4] = smBase ? 1 : 0;
            }
            Group.Barrier();
            float bu = AxTerm.SplitChooseTac(T, ref shB[0], ref shBoard[0], m, shU64[0],
                shBest[2] != 0, shBest[3], shBest[4] != 0,
                shU64[1], shBest[0], shBest[1], shU64[2], shU64[3], shU64[4], shU64[5],
                nd, e0, e1, e2,
                atk, s.enemyDef, ignoresGuard, atkPenalty, ref shEnv[0], lane, ref s);
            return s.tAnyA != 0 ? bu : s.tUnp;
        }

        // =====================================================================
        //  KERNEL 5A: Lean Shared-Memory + Coalesced-WT Tactical Consumables Step (Active UWIR)
        //  Replaces Tac.TurnW's uncoalesced global UWIR + per-lane stack spills with shared BT/Pk/TEnv
        //  and coalesced sb.WT forward passes (100% bit-exact parity with Tac.TurnW).
        //  Launch: (nTac, 32)
        // =====================================================================
        public static void KernelTacStepW(
            ArrayView<int> T, ArrayView<ulong> K, WireCtx wc, SplitBufs sb, int nTac, int useDup)
        {
            int lim = nTac < 0 ? sb.Cnt[C_Tac] : nTac;
            int idx = Grid.IdxX;
            int lane = Group.IdxX;
            if (idx >= lim) return;

            int slot = sb.QTac[idx];
            var shSt = SharedMemory.Allocate<St>(1);
            var shB = SharedMemory.Allocate<SuperWire.BT>(1);
            var shBoard = SharedMemory.Allocate<Pk>(1);
            var shEnv = SharedMemory.Allocate<TEnv>(1);
            var sEncIn = SharedMemory.Allocate<float>(UWI.EncIn);
            var sCandFeat = SharedMemory.Allocate<float>(8 * UWI.Mcd);
            var sTmp = SharedMemory.Allocate<float>(UWI.H);
            var sLogits = SharedMemory.Allocate<float>(8);
            var sCandCid = SharedMemory.Allocate<int>(8);
            var sTopM = SharedMemory.Allocate<int>(8);
            var sPrng = SharedMemory.Allocate<int>(56);
            var shBest = SharedMemory.Allocate<int>(6);
            var shU64 = SharedMemory.Allocate<ulong>(6);
            var shI = SharedMemory.Allocate<int>(20);
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot];
                shI[0] = meta.enemy;
                shI[1] = meta.nd;
                shI[2] = meta.d0;
                shI[3] = meta.d1;
                shI[4] = meta.d2;
                shI[5] = meta.atk;
                shI[6] = meta.ignoresGuard;
                shI[7] = meta.atkPenalty;
                shI[8] = meta.berserkMul;
                shI[9] = meta.r;
                shI[10] = meta.nOwned;
                shI[11] = meta.ownOver;
                shI[12] = meta.depth;
                shI[13] = 0; // changed
                shI[14] = 0; // acidUsed
                shI[15] = 0; // flags: bit0=sandUsed, bit1=mercUsed, bit2=chiselUsed, bit3=compUsed
            }
            // Preload OwnPool into sEncIn[28..91] ONCE for all tacIters!
            int poolOff = slot * (2 * UWI.Emb);
            sEncIn[UWI.Msd + lane] = sb.OwnPool[poolOff + lane];
            sEncIn[UWI.Msd + UWI.Emb + lane] = sb.OwnPool[poolOff + UWI.Emb + lane];
            Group.Barrier();

            int enemy = shI[0], nd = shI[1], d0 = shI[2], d1 = shI[3], d2 = shI[4];
            int atk = shI[5]; bool ignoresGuard = shI[6] != 0; int atkPenalty = shI[7]; bool berserkMul = shI[8] != 0;
            int runSlot = shI[9], nOwned = shI[10], ownOver = shI[11], depth = shI[12];
            int tBase = T[TI.ItemBase] + TI.I_Tac;

            if ((s.tcn & 0xFFFFFFF0UL) != 0)
            {
                bool boss = s.eBoss != 0, head = s.turn <= 1, isElite = s.tElite != 0, shopAhead = s.tShop != 0;
                float keepVal = boss ? 0f : (float)s.tKeep;
                int e0 = d0, e1 = nd > 1 ? d1 : 0, e2 = nd > 2 ? d2 : 0;
                if (nd > 1 && e0 > e1) { int x = e0; e0 = e1; e1 = x; }
                if (nd > 2) { if (e1 > e2) { int x = e1; e1 = e2; e2 = x; } if (e0 > e1) { int x = e0; e0 = e1; e1 = x; } }
                bool reorder = e0 != d0 || (nd > 1 && e1 != d1) || (nd > 2 && e2 != d2);

                for (int tacIter = 0; tacIter < 4; tacIter++)
                {
                    if (lane == 0)
                    {
                        int uMask = 0;
                        if (s.ehp > 0)
                        {
                            if (Tac.Cnt(ref s, Tac.KOil) > 0 && s.ts.ign == 0) uMask |= 1;
                            if (Tac.Cnt(ref s, Tac.KAcid) > 0) uMask |= 2;
                            if (Tac.Cnt(ref s, Tac.KNeedle) > 0 && s.tNeedle == 0) uMask |= 4;
                            if (Tac.Cnt(ref s, Tac.KChisel) > 0) uMask |= 8;
                            if (Tac.Cnt(ref s, Tac.KSand) > 0) uMask |= 16;
                            if (Tac.Cnt(ref s, Tac.KOrb) > 0 && s.ts.dbl == 0) uMask |= 32;
                            if (Tac.Cnt(ref s, Tac.KMerc) > 0 && AxTerm.PN(s.hand) > 0) uMask |= 64;
                        }
                        shI[16] = uMask;
                        if (uMask != 0)
                        {
                            Pk bd = AxTerm.Board(ref s);
                            int m0 = AxTerm.PN(bd);
                            shBoard[0] = bd;
                            shI[17] = m0;
                            shEnv[0] = AxTerm.Env(ref s, T, atk);
                            shB[0] = SuperWire.Prep(T, enemy, s.turn, nd, d0, d1, d2, atk, s.enemyDef, atkPenalty, berserkMul, ref s, true);
                            FillStateDirect(sEncIn, 0, depth, wc, enemy, s.turn, shB[0].cb.p, shB[0].dFull, m0, nd, d0, d1, d2, s.enemyDef, ref shEnv[0], ref s);

                            // Check if Chisel needs ChoosePrepped evaluation
                            int needChiselEval = 0;
                            if ((uMask & 8) != 0 && boss)
                            {
                                int eb = TI.EnemyBase + enemy * TI.EnemyStride;
                                if (T[eb + TI.E_HeavyPeriod] > 0 && BossFx.Enabled(ref s) && s.bDown == 0)
                                {
                                    int toH = BossFx.ToHeavy(ref s, T, eb, s.turn);
                                    bool dangerous = (atk + s.sAtk) * 2 >= s.php || s.vExec != 0;
                                    if (toH == 0 || (toH != 1 && dangerous)) needChiselEval = 1;
                                }
                            }
                            shI[18] = needChiselEval;
                        }
                    }
                    Group.Barrier();

                    int um = shI[16];
                    if (um == 0) break;
                    int m = shI[17];
                    bool u1 = (um & 1) != 0, u2 = (um & 2) != 0, u3 = (um & 4) != 0, u4 = (um & 8) != 0;
                    bool u5 = (um & 16) != 0, u6 = (um & 32) != 0, u7 = (um & 64) != 0;

                    float g1 = 0f, g3 = 0f, g6 = 0f;
                    int baseGp = 0;
                    bool haveBaseGp = false;
                    if (u1 || u3 || u6)
                    {
                        int w0 = s.wN0, w1 = s.wN1, w2 = s.wN2;
                        if (reorder && lane == 0) { s.wN0 = e0; s.wN1 = e1; s.wN2 = e2; }
                        Group.Barrier();
                        float baseU = SplitTacBestShared(T, ref s, shB, shBoard, shEnv, shBest, shU64, enemy, m, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul, useDup, lane);
                        if (!reorder) { baseGp = s.tBestGp; haveBaseGp = true; }
                        if (u1)
                        {
                            if (lane == 0) s.ts.ign = 1; Group.Barrier();
                            float u = SplitTacBestShared(T, ref s, shB, shBoard, shEnv, shBest, shU64, enemy, m, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul, useDup, lane);
                            if (lane == 0) s.ts.ign = 0; Group.Barrier();
                            g1 = FX.Sub(u, baseU);
                        }
                        if (u6)
                        {
                            if (lane == 0) s.ts.dbl = 1; Group.Barrier();
                            float u = SplitTacBestShared(T, ref s, shB, shBoard, shEnv, shBest, shU64, enemy, m, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul, useDup, lane);
                            if (lane == 0) s.ts.dbl = 0; Group.Barrier();
                            g6 = FX.Sub(u, baseU);
                        }
                        if (u3)
                        {
                            if (lane == 0) s.tNdlCmp = 1; Group.Barrier();
                            float u = SplitTacBestShared(T, ref s, shB, shBoard, shEnv, shBest, shU64, enemy, m, nd, e0, e1, e2, atk, ignoresGuard, atkPenalty, berserkMul, useDup, lane);
                            if (lane == 0) s.tNdlCmp = 0; Group.Barrier();
                            g3 = FX.Sub(u, baseU);
                        }
                        if (reorder && lane == 0) { s.wN0 = w0; s.wN1 = w1; s.wN2 = w2; }
                        Group.Barrier();
                    }

                    bool chiselBrk = false;
                    if (shI[18] != 0)
                    {
                        int bestGpChisel;
                        if (haveBaseGp) bestGpChisel = baseGp;
                        else
                        {
                            SplitTacBestShared(T, ref s, shB, shBoard, shEnv, shBest, shU64, enemy, m, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul, useDup, lane);
                            bestGpChisel = s.tBestGp;
                        }
                        int bgc = Tac.BG(ref s), bgmc = Tac.BGM(ref s);
                        chiselBrk = bgc + bestGpChisel < bgmc && bgc + CombatManager.ChiselGauge + bestGpChisel >= bgmc;
                    }

                    if (lane == 0)
                    {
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
                        shBest[5] = bestMercSlot;

                        float g2 = 0f, g4 = 0f, g5 = 0f, g7 = 0f;
                        bool acidRule = false, sandRule = false, mercRule = false;
                        if (u2)
                        {
                            int eDef = s.enemyDef;
                            int defCut = eDef > GameLoop.Consumables.AcidDefenseCut ? GameLoop.Consumables.AcidDefenseCut : (eDef > 0 ? eDef : 0);
                            acidRule = (boss || isElite) && eDef >= T[tBase + Tac.T_AcidMin];
                            g2 = defCut <= 0 ? 0f : (float)(defCut + (acidRule ? 6 : 0));
                        }
                        if (u5)
                        {
                            int escT = s.turn - s.escDelay; if (escT < 1) escT = 1;
                            int effSt = SimKernel.StageOf(ref s, escT, T) - s.rwOff; if (effSt < CombatSystem.Escalation.MinStage) effSt = CombatSystem.Escalation.MinStage;
                            sandRule = boss && effSt >= T[tBase + Tac.T_SandMin];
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
                            g4 = chiselBrk ? 16f : (s.ehp <= GameLoop.Consumables.ChiselDamage ? 12f : 4f);
                        }

                        bool urgent = boss || (s.epDisabled <= 0 && s.decreeArmed != 0) || s.php * 2 <= s.pmax || (atk + s.sAtk) >= s.php;
                        float effKeep = urgent ? 0f : keepVal;
                        int acidUsed = shI[14];
                        int uFlags = shI[15];
                        bool sandUsed = (uFlags & 1) != 0, mercUsed = (uFlags & 2) != 0, chiselUsed = (uFlags & 4) != 0, compUsed = (uFlags & 8) != 0;

                        int supAct = -1;
                        if (u2 && acidUsed < 2 && acidRule) supAct = Tac.KAcid;
                        else if (u5 && !sandUsed && sandRule) supAct = Tac.KSand;
                        else if (u7 && !mercUsed && mercRule) supAct = Tac.KMerc;
                        else if (u4 && !chiselUsed && chiselBrk) supAct = Tac.KChisel;
                        else if (!compUsed)
                        {
                            float bestG = effKeep; int cp = -1;
                            if (u1 && g1 > bestG) { bestG = g1; cp = Tac.KOil; }
                            if (u6 && g6 > bestG) { bestG = g6; cp = Tac.KOrb; }
                            if (u3 && g3 > bestG) { bestG = g3; cp = Tac.KNeedle; }
                            supAct = cp;
                        }

                        float supAdv = supAct < 0 ? 0f : FX.Sub(SplitTacGainAt(supAct, g1, g2, g3, g4, g5, g6, g7), effKeep);
                        int nc = 0;
                        if (supAct < 0)
                        {
                            sTopM[nc] = -1;
                            SplitFillTacticCand(sCandFeat, sCandCid, wc, s.pmax, nc, UltraWireGpu.TokHoldTactic, true, keepVal, 0f, 0f, supAdv, 0, boss, isElite, shopAhead);
                            nc++;
                        }
                        else
                        {
                            float sg = SplitTacGainAt(supAct, g1, g2, g3, g4, g5, g6, g7);
                            sTopM[nc] = supAct;
                            SplitFillTacticCand(sCandFeat, sCandCid, wc, s.pmax, nc, SplitTacConsTok(T, wc.UT, supAct), false, keepVal, sg, supAdv, supAdv, Tac.Cnt(ref s, supAct), boss, isElite, shopAhead);
                            nc++;

                            sTopM[nc] = -1;
                            SplitFillTacticCand(sCandFeat, sCandCid, wc, s.pmax, nc, UltraWireGpu.TokHoldTactic, true, keepVal, 0f, 0f, supAdv, 0, boss, isElite, shopAhead);
                            nc++;
                        }
                        for (int j = 1; j <= 7; j++)
                        {
                            if (j == supAct) continue;
                            bool uj = j == 1 ? u1 : j == 2 ? u2 : j == 3 ? u3 : j == 4 ? u4 : j == 5 ? u5 : j == 6 ? u6 : u7;
                            if (!uj) continue;
                            float gj = SplitTacGainAt(j, g1, g2, g3, g4, g5, g6, g7);
                            float na = FX.Sub(gj, effKeep);
                            sTopM[nc] = j;
                            SplitFillTacticCand(sCandFeat, sCandCid, wc, s.pmax, nc, SplitTacConsTok(T, wc.UT, j), false, keepVal, gj, na, supAdv, Tac.Cnt(ref s, j), boss, isElite, shopAhead);
                            nc++;
                        }
                        shI[19] = nc;
                    }
                    Group.Barrier();

                    int ncAll = shI[19];
                    int pick = EvalUwirSharedCoalesced(wc, sb, slot, runSlot, nOwned, ownOver, s.turn,
                        ncAll, 10 + tacIter, lane, ref s, sEncIn, sCandFeat, sCandCid, sTmp, sLogits, sPrng, shBest);
                    int pickedJ = sTopM[pick];
                    if (pickedJ < 0) break;

                    if (lane == 0)
                    {
                        bool okUse;
                        if (pickedJ == Tac.KAcid)
                        {
                            okUse = Tac.Use(ref s, Tac.KAcid, -1, true, T, K);
                            if (okUse) shI[14]++;
                        }
                        else if (pickedJ == Tac.KChisel)
                        {
                            int g0 = Tac.BG(ref s), gm0 = Tac.BGM(ref s), bz = Tac.BZ(ref s); float vd = Tac.VD(ref s);
                            okUse = Tac.Use(ref s, Tac.KChisel, -1, true, T, K);
                            if (okUse)
                            {
                                shI[15] |= 4;
                                if (s.tGT != s.turn && (s.ehp <= 0 || (gm0 > 0 && g0 + CombatManager.ChiselGauge >= gm0)))
                                { s.tGB = g0; s.tGBM = gm0; s.tBZ = bz; s.tVD = vd; s.tGT = s.turn; }
                            }
                        }
                        else if (pickedJ == Tac.KMerc)
                        {
                            okUse = Tac.Use(ref s, Tac.KMerc, shBest[5], true, T, K);
                            if (okUse) { shI[15] |= 2; shI[13] = 1; }
                        }
                        else
                        {
                            okUse = Tac.Use(ref s, pickedJ, -1, true, T, K);
                            if (okUse)
                            {
                                if (pickedJ == Tac.KSand) shI[15] |= 1;
                                else shI[15] |= 8;
                            }
                        }
                        shBest[0] = okUse ? 1 : 0;
                    }
                    Group.Barrier();
                    if (shBest[0] == 0) break;
                }
            }

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot];
                Pk board = AxTerm.Board(ref s);
                int m = AxTerm.PN(board);
                if (shI[13] != 0 || m != meta.m) { meta.board = board; meta.m = m; }
                if (RestB.ConsOn(T)) meta.envB = AxTerm.Env(ref s, T, meta.atk);
                int pos = Atomic.Add(ref sb.Cnt[C_Wire], 1);
                sb.QWire[pos] = slot;
            }
            SaveStWarp(sb.St, slot, shSt, lane);
        }

        // =====================================================================
        //  KERNEL 5B: General Tactical Consumables Step (fallback when scope lacks 8 or boss-only)
        //  Launch: (nTac, 32)
        // =====================================================================
        public static void KernelTacStep(
            ArrayView<int> T, ArrayView<ulong> K, WireCtx wc, SplitBufs sb, int nTac)
        {
            int lim = nTac < 0 ? sb.Cnt[C_Tac] : nTac;
            int idx = Grid.IdxX;
            int lane = Group.IdxX;
            if (idx >= lim) return;

            int slot = sb.QTac[idx];
            var shSt = SharedMemory.Allocate<St>(1);
            var sWF = SharedMemory.Allocate<float>(UltraWireGpu.WF_Len);
            var sWI = SharedMemory.Allocate<int>(UltraWireGpu.WI_Len);
            wc.SF = sWF;
            wc.SI = sWI;
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            SplitMeta meta = sb.Meta[slot];
            bool useWire = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0);
            bool useTacW = useWire && (wc.scope & 8) != 0;

            if (useTacW)
            {
                if (lane == 0)
                {
                    sWI[UltraWireGpu.WI_Depth] = meta.depth;
                    sWI[UltraWireGpu.WI_NOwn] = meta.nOwned;
                    sWI[UltraWireGpu.WI_Over] = meta.ownOver;
                    sWI[UltraWireGpu.WI_PoolReady] = 1;
                }
                int ownBase = slot * UltraWireGpu.MaxWireOwned;
                for (int k = lane; k < meta.nOwned; k += 32)
                    sWI[UltraWireGpu.WI_Own + k] = sb.OwnToks[ownBase + k];
                int poolOff = slot * (2 * UWI.Emb);
                sWF[UltraWireGpu.WF_Enc + UWI.Msd + lane] = sb.OwnPool[poolOff + lane];
                sWF[UltraWireGpu.WF_Enc + UWI.Msd + UWI.Emb + lane] = sb.OwnPool[poolOff + UWI.Emb + lane];
                Group.Barrier();
            }

            bool tacChanged = useTacW
                ? Tac.TurnW(ref s, meta.enemy, T, K, lane, T, meta.nd, meta.d0, meta.d1, meta.d2,
                    meta.atk, meta.ignoresGuard != 0, meta.atkPenalty, meta.berserkMul != 0, meta.r, wc)
                : Tac.Turn(ref s, meta.enemy, T, K, lane, T, true, meta.nd, meta.d0, meta.d1, meta.d2,
                    meta.atk, meta.ignoresGuard != 0, meta.atkPenalty, meta.berserkMul != 0);
            Group.Barrier();

            if (lane == 0)
            {
                Pk board = AxTerm.Board(ref s);
                int m = AxTerm.PN(board);
                if (tacChanged || m != meta.m) { meta.board = board; meta.m = m; }
                if (RestB.ConsOn(T)) meta.envB = AxTerm.Env(ref s, T, meta.atk);
                int pos = Atomic.Add(ref sb.Cnt[C_Wire], 1);
                sb.QWire[pos] = slot;
                sb.Meta[slot] = meta;
            }
            SaveStWarp(sb.St, slot, shSt, lane);
        }

        // =====================================================================
        //  KERNEL 6: Wiring Candidate Enumeration (ChoosePreppedW) + Top-K Feature Pack
        //  Launch: (nWire, 32) — shared-memory BT/Pk/TEnv (zero per-lane copies)
        // =====================================================================
        public static void KernelWireChoosePack(
            ArrayView<int> T, WireCtx wc, SplitBufs sb, int nWire)
        {
            const int Sent = 0x7FFFFFFF;
            int wireLim = nWire < 0 ? sb.Cnt[C_Wire] : nWire;
            int idx = Grid.IdxX;
            int lane = Group.IdxX;
            if (idx >= wireLim) return;

            int slot = sb.QWire[idx];
            var shSt = SharedMemory.Allocate<St>(1);
            var shB = SharedMemory.Allocate<SuperWire.BT>(1);
            var shBoard = SharedMemory.Allocate<Pk>(1);
            var shEnv = SharedMemory.Allocate<TEnv>(1);
            // Compact shared memory: WF_St..WF_TopU (248 floats = 992 B) + WI (124 ints = 496 B) + shI (20 ints)
            var sWF = SharedMemory.Allocate<float>(UltraWireGpu.WF_TopU + UltraWireGpu.MaxWireCands);
            var sWI = SharedMemory.Allocate<int>(UltraWireGpu.WI_Len);
            var shI = SharedMemory.Allocate<int>(20);
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot];
                bool useWire0 = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0);
                int m0 = meta.m;
                int nd0 = meta.nd, d00 = meta.d0, d10 = meta.d1, d20 = meta.d2;
                shBoard[0] = meta.board;
                shEnv[0] = meta.envB;
                shB[0] = SuperWire.Prep(T, meta.enemy, s.turn, nd0, d00, d10, d20, meta.atk, s.enemyDef,
                    meta.atkPenalty, meta.berserkMul != 0, ref s, true);
                AxTerm.PrepBoard(T, ref s, ref shBoard[0], m0, nd0, out ulong caps0, out bool hasTgt0, out int gearPip0, out bool smBase0);

                shI[0] = useWire0 ? 1 : 0;
                shI[1] = m0;
                shI[2] = nd0;
                shI[3] = d00;
                shI[4] = d10;
                shI[5] = d20;
                shI[6] = meta.atk;
                shI[7] = meta.ignoresGuard;
                shI[8] = meta.atkPenalty;
                shI[9] = hasTgt0 ? 1 : 0;
                shI[10] = gearPip0;
                shI[11] = smBase0 ? 1 : 0;
                shI[12] = (int)(uint)caps0;
                shI[13] = (int)(uint)(caps0 >> 32);
                shI[14] = T[TI.DbgStride];
            }
            Group.Barrier();

            bool useWire = shI[0] != 0;
            int m = shI[1], nd = shI[2], d0 = shI[3], d1 = shI[4], d2 = shI[5];
            int atk = shI[6], ignoresGuard = shI[7], atkPenalty = shI[8];
            bool hasTgt = shI[9] != 0;
            int gearPip = shI[10];
            bool smBase = shI[11] != 0;
            ulong caps = (uint)shI[12] | ((ulong)(uint)shI[13] << 32);
            int dbgStride = shI[14];
            int kCap = UltraWireGpu.ActiveMaxCands(wc.scope);
            bool divOn = (wc.scope & 4) != 0;

            int best = useWire
                ? AxTerm.ChoosePreppedW(T, ref shB[0], ref shBoard[0], m, caps, hasTgt, gearPip, smBase,
                    nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard != 0, atkPenalty,
                    ref shEnv[0], lane, T, -1, dbgStride, ref s, kCap, divOn, sWF, sWI, out _)
                : AxTerm.ChoosePrepped(T, ref shB[0], ref shBoard[0], m, caps, hasTgt, gearPip, smBase,
                    nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard != 0, atkPenalty,
                    ref shEnv[0], lane, T, -1, dbgStride, ref s, out _);

            if (!useWire)
            {
                if (lane == 0)
                {
                    ref SplitMeta meta = ref sb.Meta[slot];
                    meta.bestPick = best;
                    meta.phase = PhWireAfterUwir;
                    int pos = Atomic.Add(ref sb.Cnt[C_Post], 1);
                    sb.QPost[pos] = slot;
                }
                SaveStWarp(sb.St, slot, shSt, lane);
                return;
            }

            // Exact DecideTop6 top-K finalize & diversity slots (UltraWireGpu.cs lines 437-490)
            Group.Barrier();
            if (lane == 0)
            {
                int nc0 = 0;
                for (int p = 0; p < kCap; p++) if (sWI[UltraWireGpu.WI_TopM + p] < Sent) nc0++;
                if (nc0 > 0 && (sWI[UltraWireGpu.WI_TopM] >> 2) != best)
                {
                    int pos = -1;
                    for (int p = 1; p < nc0; p++) if ((sWI[UltraWireGpu.WI_TopM + p] >> 2) == best) { pos = p; break; }
                    if (pos > 0)
                    {
                        int bp = sWI[UltraWireGpu.WI_TopM + pos];
                        float bu = sWF[UltraWireGpu.WF_TopU + pos];
                        for (int p = pos; p > 0; p--) { sWI[UltraWireGpu.WI_TopM + p] = sWI[UltraWireGpu.WI_TopM + p - 1]; sWF[UltraWireGpu.WF_TopU + p] = sWF[UltraWireGpu.WF_TopU + p - 1]; }
                        sWI[UltraWireGpu.WI_TopM] = bp; sWF[UltraWireGpu.WF_TopU] = bu;
                    }
                    else
                    {
                        int lim = nc0 < kCap - 1 ? nc0 : kCap - 1;
                        for (int p = lim; p > 0; p--) { sWI[UltraWireGpu.WI_TopM + p] = sWI[UltraWireGpu.WI_TopM + p - 1]; sWF[UltraWireGpu.WF_TopU + p] = sWF[UltraWireGpu.WF_TopU + p - 1]; }
                        sWI[UltraWireGpu.WI_TopM] = best << 2;
                        if (nc0 < kCap) nc0++;
                    }
                }
                if (divOn && nc0 >= 9)
                {
                    int bestChgP = sWI[UltraWireGpu.WI_DivChgP];
                    int bestSupP = sWI[UltraWireGpu.WI_DivSupP];
                    bool hasChg = false;
                    for (int p = 0; p < 8; p++) if ((sWI[UltraWireGpu.WI_TopM + p] & 1) != 0) { hasChg = true; break; }
                    if (!hasChg && bestChgP < Sent)
                    {
                        if (nc0 == 10 && (sWI[UltraWireGpu.WI_TopM + 8] >> 2) != (bestChgP >> 2))
                            sWI[UltraWireGpu.WI_TopM + 9] = sWI[UltraWireGpu.WI_TopM + 8];
                        sWI[UltraWireGpu.WI_TopM + 8] = bestChgP;
                    }
                    if (nc0 == 10)
                    {
                        bool hasSup = false;
                        for (int p = 0; p < 9; p++) if ((sWI[UltraWireGpu.WI_TopM + p] & 2) != 0) { hasSup = true; break; }
                        if (!hasSup && bestSupP < Sent)
                            sWI[UltraWireGpu.WI_TopM + 9] = bestSupP;
                    }
                }
                for (int p = 0; p < nc0; p++) sWI[UltraWireGpu.WI_TopM + p] >>= 2;
                sWI[UltraWireGpu.WI_Nc] = nc0;
            }
            Group.Barrier();

            int nc = sWI[UltraWireGpu.WI_Nc];
            if (nc < 2)
            {
                if (lane == 0)
                {
                    ref SplitMeta meta = ref sb.Meta[slot];
                    meta.bestPick = best;
                    meta.phase = PhWireAfterUwir;
                    int pos = Atomic.Add(ref sb.Cnt[C_Post], 1);
                    sb.QPost[pos] = slot;
                }
                SaveStWarp(sb.St, slot, shSt, lane);
                return;
            }

            // 32-lane cooperative reverse-decode of top-nc (w0, w1, w2)
            int candIdx = lane < nc ? sWI[UltraWireGpu.WI_TopM + lane] : -1;
            int w0 = -1, w1 = -1, w2 = -1;
            {
                int radix = m + 1, total = 1;
                for (int i = 0; i < nd; i++) total *= radix;
                int inv = SuperWire.DecodeInv(radix), idxBase = 0;
                int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
                for (int codeBase = 0; codeBase < total; codeBase += 32)
                {
                    int code = codeBase + lane;
                    bool ok = false;
                    if (code < total)
                    {
                        SuperWire.DecodeFast(code, radix, inv, nd, out int a, out int b2, out int c2);
                        ok = (a < 0 || 1 + (b2 == a ? 1 : 0) + (c2 == a ? 1 : 0) <= (int)((caps >> (4 * a)) & 15))
                          && (b2 < 0 || 1 + (a == b2 ? 1 : 0) + (c2 == b2 ? 1 : 0) <= (int)((caps >> (4 * b2)) & 15))
                          && (c2 < 0 || 1 + (a == c2 ? 1 : 0) + (b2 == c2 ? 1 : 0) <= (int)((caps >> (4 * c2)) & 15))
                          && (maxW <= 0 || ((a >= 0 ? 1 : 0) + (b2 >= 0 ? 1 : 0) + (c2 >= 0 ? 1 : 0) <= maxW));
                    }
                    uint mask = SuperWire.WarpOr(ok ? (1u << lane) : 0u);
                    int cnt = IntrinsicMath.BitOperations.PopCount(mask);
                    if (candIdx >= idxBase && candIdx < idxBase + cnt)
                    {
                        int bitPos = SuperWire.KthBit(mask, candIdx - idxBase);
                        SuperWire.DecodeFast(codeBase + bitPos, radix, inv, nd, out w0, out w1, out w2);
                    }
                    idxBase += cnt;
                    if (SuperWire.WarpOr(candIdx >= idxBase ? 1u : 0u) == 0u) break;
                }
            }

            // Allocate UWIR batch slot on lane 0 (shared via sWI[WI_Pick] & sWI[WI_Over])
            if (lane == 0)
            {
                int bIdx = Atomic.Add(ref sb.Cnt[C_UwirB], 1);
                int cOff = Atomic.Add(ref sb.Cnt[C_UwirC], nc);
                sWI[UltraWireGpu.WI_Pick] = bIdx;
                sWI[UltraWireGpu.WI_Over] = cOff;

                sb.UwirSlot[bIdx] = slot;
                sb.UwirNc[bIdx] = nc;
                sb.UwirCOff[bIdx] = cOff;

                ref SplitMeta meta = ref sb.Meta[slot];
                FillStateDirect(sb.UwirEncIn, bIdx * UWI.EncIn, meta.depth, wc, meta.enemy, s.turn,
                    shB[0].cb.p, shB[0].dFull, m, nd, d0, d1, d2, s.enemyDef, ref shEnv[0], ref s);

                meta.phase = PhWaitUwirWire;
                meta.uwirNc = nc;
                meta.uwirSubStep = 0;
                for (int p = 0; p < nc; p++) SetTopM(ref meta, p, sWI[UltraWireGpu.WI_TopM + p]);
            }
            Group.Barrier();

            int myB = sWI[UltraWireGpu.WI_Pick];
            int myCOff = sWI[UltraWireGpu.WI_Over];

            // 32 lanes copy precomputed OwnPool -> EncIn[28..91]
            int poolOff = slot * (2 * UWI.Emb);
            int encOff2 = myB * UWI.EncIn;
            sb.UwirEncIn[encOff2 + UWI.Msd + lane] = sb.OwnPool[poolOff + lane];
            sb.UwirEncIn[encOff2 + UWI.Msd + UWI.Emb + lane] = sb.OwnPool[poolOff + UWI.Emb + lane];

            // Lanes 0..nc-1 evaluate EvalOne and fill CandTail[32..51] & Cid
            float uLane = 0f;
            if (lane < nc)
            {
                uLane = AxTerm.EvalOne(T, ref shB[0], ref s, ref shBoard[0], m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2,
                    atk, s.enemyDef, ignoresGuard != 0, atkPenalty, ref shEnv[0], out TO o, out int gpw, out _, out _, out _);

                int cid = 0;
                if (o.nF > 0)
                {
                    int sl0 = AxTerm.FS(ref o, 0);
                    if (sl0 >= 0 && sl0 < m)
                    {
                        int gc = AxTerm.Glob(ref s, AxTerm.PG(ref shBoard[0], sl0));
                        cid = wc.UT[wc.UT[(wc.scope & 2) != 0 ? UTI.O_AllTermFullIdx : UTI.O_AllTermIdx] + gc];
                    }
                }
                sWI[UltraWireGpu.WI_Cid + lane] = cid;
                sb.UwirCid[myCOff + lane] = cid;

                float mhp = (float)(shEnv[0].maxHp > 1 ? shEnv[0].maxHp : 1);
                float eh = (float)(shEnv[0].eHp > 1 ? shEnv[0].eHp : 1);
                int dg = Tac.BG(ref s), dgm = Tac.BGM(ref s);
                bool fills = dgm > 0 && dg + gpw >= dgm;
                float spec = 0f;
                if (o.stunNext != 0) spec += 1f;
                if (o.overclock != 0) spec += 0.5f;
                if (o.nReb > 0) spec += 0.5f;
                if (o.retreat > 0) spec += 0.5f;

                int f = (myCOff + lane) * TailCols + UWI.Emb;
                sb.UwirCandTail[f + 1]  = lane == 0 ? 1f : 0f;
                sb.UwirCandTail[f + 2]  = (float)o.attackDice / 3f;
                sb.UwirCandTail[f + 3]  = (float)o.blockDice / 3f;
                sb.UwirCandTail[f + 4]  = (float)o.nHit / 4f;
                sb.UwirCandTail[f + 5]  = UltraWireGpu.MinF(2f, (float)o.attackAdd / eh);
                sb.UwirCandTail[f + 6]  = (float)o.attackAdd / 100f;
                sb.UwirCandTail[f + 7]  = (float)o.blockAdd / mhp;
                sb.UwirCandTail[f + 8]  = (float)(o.chargeAdd - o.chargeSpend) / 15f;
                sb.UwirCandTail[f + 9]  = (float)(o.shield - o.shieldSpend) / mhp;
                sb.UwirCandTail[f + 10] = (float)(o.heal - o.selfDamage) / mhp;
                sb.UwirCandTail[f + 11] = (float)o.poison / 20f;
                sb.UwirCandTail[f + 12] = (float)(o.heat + (o.attackPips >> 1)) / 20f;
                sb.UwirCandTail[f + 13] = (float)o.bleedOnHit / 10f;
                sb.UwirCandTail[f + 14] = (float)o.disposedNow / 3f;
                sb.UwirCandTail[f + 15] = (float)o.firedNonBasic / 4f;
                sb.UwirCandTail[f + 16] = (float)gpw / 20f;
                sb.UwirCandTail[f + 17] = fills ? 1f : 0f;
                sb.UwirCandTail[f + 18] = spec;
            }
            float u0 = Warp.Shuffle(uLane, 0);
            if (lane < nc)
            {
                float mhp = (float)(shEnv[0].maxHp > 1 ? shEnv[0].maxHp : 1);
                float du = uLane - u0;
                float tPrior = UltraWireGpu.MaxF(4f, 0.08f * mhp);
                float pScale = UltraWireGpu.PriorScale(wc.scope);
                int f = (myCOff + lane) * TailCols + UWI.Emb;
                sb.UwirCandTail[f + 0]  = lane == 0 ? 0f : UltraWireGpu.MaxF(-5f, du / mhp);
                sb.UwirCandTail[f + 19] = lane == 0 ? 0f : FX.Mul(UltraWireGpu.MaxF(-10f, du / tPrior), pScale);
            }
            Group.Barrier();

            // All 32 lanes gather ItemEmb[cid] for each candidate into CandTail[0..31]
            for (int ci = 0; ci < nc; ci++)
            {
                int cid = sWI[UltraWireGpu.WI_Cid + ci];
                sb.UwirCandTail[(myCOff + ci) * TailCols + lane] =
                    (cid > 0 && cid < UWI.Vocab) ? wc.W[UWI.O_ItemEmb + cid * UWI.Emb + lane] : 0f;
            }

            SaveStWarp(sb.St, slot, shSt, lane);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float WirePartU(ref SplitWirePart p, int j)
            => j == 0 ? p.tU0 : j == 1 ? p.tU1 : j == 2 ? p.tU2 : j == 3 ? p.tU3 : j == 4 ? p.tU4
             : j == 5 ? p.tU5 : j == 6 ? p.tU6 : j == 7 ? p.tU7 : j == 8 ? p.tU8 : p.tU9;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int WirePartP(ref SplitWirePart p, int j)
            => j == 0 ? p.tP0 : j == 1 ? p.tP1 : j == 2 ? p.tP2 : j == 3 ? p.tP3 : j == 4 ? p.tP4
             : j == 5 ? p.tP5 : j == 6 ? p.tP6 : j == 7 ? p.tP7 : j == 8 ? p.tP8 : p.tP9;

        // =====================================================================
        //  KERNEL 6A: Multi-Warp Strided Wiring Candidate Scan (small nWireTotal <= 32)
        //  Splits ChoosePreppedW across P=2/4/8 blocks per combat so tail boss fights saturate all 76 SMs!
        //  Launch: (nWire * partCount, 32)
        // =====================================================================
        public static void KernelWireScanPart(
            ArrayView<int> T, WireCtx wc, SplitBufs sb, int nWire, int partCount)
        {
            const int Sent = 0x7FFFFFFF;
            int wireLim = nWire < 0 ? sb.Cnt[C_Wire] : nWire;
            int gIdx = Grid.IdxX;
            int idx = gIdx / partCount;
            int part = gIdx - idx * partCount;
            int lane = Group.IdxX;
            if (idx >= wireLim) return;

            int slot = sb.QWire[idx];
            int partOutIdx = idx * WireParMaxP + part;

            // Fast early-out before loading St if this partition starts past total wiring codes
            {
                ref SplitMeta metaQuick = ref sb.Meta[slot];
                int mQ = metaQuick.m, ndQ = metaQuick.nd;
                int radixQ = mQ + 1, totalQ = 1;
                for (int i = 0; i < ndQ; i++) totalQ *= radixQ;
                if (part * 32 >= totalQ)
                {
                    if (lane == 0)
                    {
                        sb.WireParts[partOutIdx] = new SplitWirePart
                        {
                            bestU = float.NegativeInfinity, bestNp = float.NegativeInfinity, bestCode = Sent,
                            cU0 = float.NegativeInfinity, cU1 = float.NegativeInfinity, sU0 = float.NegativeInfinity, sU1 = float.NegativeInfinity,
                            cP0 = Sent, cP1 = Sent, sP0 = Sent, sP1 = Sent,
                            tU0 = float.NegativeInfinity, tP0 = Sent, tU1 = float.NegativeInfinity, tP1 = Sent,
                            tU2 = float.NegativeInfinity, tP2 = Sent, tU3 = float.NegativeInfinity, tP3 = Sent,
                            tU4 = float.NegativeInfinity, tP4 = Sent, tU5 = float.NegativeInfinity, tP5 = Sent,
                            tU6 = float.NegativeInfinity, tP6 = Sent, tU7 = float.NegativeInfinity, tP7 = Sent,
                            tU8 = float.NegativeInfinity, tP8 = Sent, tU9 = float.NegativeInfinity, tP9 = Sent,
                        };
                    }
                    return;
                }
            }

            var shSt = SharedMemory.Allocate<St>(1);
            var shB = SharedMemory.Allocate<SuperWire.BT>(1);
            var shBoard = SharedMemory.Allocate<Pk>(1);
            var shEnv = SharedMemory.Allocate<TEnv>(1);
            var sTopU = SharedMemory.Allocate<float>(UltraWireGpu.MaxWireCands);
            var sTopP = SharedMemory.Allocate<int>(UltraWireGpu.MaxWireCands);
            var shI = SharedMemory.Allocate<int>(15);
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot];
                bool useWire0 = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0);
                int m0 = meta.m;
                int nd0 = meta.nd, d00 = meta.d0, d10 = meta.d1, d20 = meta.d2;
                shBoard[0] = meta.board;
                shEnv[0] = meta.envB;
                shB[0] = SuperWire.Prep(T, meta.enemy, s.turn, nd0, d00, d10, d20, meta.atk, s.enemyDef,
                    meta.atkPenalty, meta.berserkMul != 0, ref s, true);
                AxTerm.PrepBoard(T, ref s, ref shBoard[0], m0, nd0, out ulong caps0, out bool hasTgt0, out int gearPip0, out bool smBase0);

                shI[0] = useWire0 ? 1 : 0;
                shI[1] = m0;
                shI[2] = nd0;
                shI[3] = d00;
                shI[4] = d10;
                shI[5] = d20;
                shI[6] = meta.atk;
                shI[7] = meta.ignoresGuard;
                shI[8] = meta.atkPenalty;
                shI[9] = hasTgt0 ? 1 : 0;
                shI[10] = gearPip0;
                shI[11] = smBase0 ? 1 : 0;
                shI[12] = (int)(uint)caps0;
                shI[13] = (int)(uint)(caps0 >> 32);
            }
            Group.Barrier();

            bool useWire = shI[0] != 0;
            ulong caps = (uint)shI[12] | ((ulong)(uint)shI[13] << 32);
            int kCap = useWire ? UltraWireGpu.ActiveMaxCands(wc.scope) : 0;
            bool divOn = useWire && (wc.scope & 4) != 0;

            AxTerm.SplitChoosePartW(T, ref shB[0], ref shBoard[0], shI[1], caps,
                shI[9] != 0, shI[10], shI[11] != 0, shI[2], shI[3], shI[4], shI[5],
                shI[6], s.enemyDef, shI[7] != 0, shI[8], ref shEnv[0], lane, ref s,
                kCap, divOn, sTopU, sTopP, part, partCount, sb.WireParts, partOutIdx);
        }

        // =====================================================================
        //  KERNEL 6B: Merge Multi-Warp Wiring Partitions + Fused Coalesced Inline UWIR (nWireTotal <= 32)
        //  Merges P partial Top-K results, maps code->me, packs features into shared memory, runs
        //  EvalUwirSharedCoalesced directly (ZERO KernelUwirSmallBatch launch, ZERO global EncIn/CandTail traffic!).
        //  Launch: (nWire, 32)
        // =====================================================================
        public static void KernelWireMergeAndSelectSmall(
            ArrayView<int> T, WireCtx wc, SplitBufs sb, int nWire, int partCount)
        {
            const int Sent = 0x7FFFFFFF;
            int wireLim = nWire < 0 ? sb.Cnt[C_Wire] : nWire;
            int idx = Grid.IdxX;
            int lane = Group.IdxX;
            if (idx >= wireLim) return;

            int slot = sb.QWire[idx];
            var shSt = SharedMemory.Allocate<St>(1);
            var shB = SharedMemory.Allocate<SuperWire.BT>(1);
            var shBoard = SharedMemory.Allocate<Pk>(1);
            var shEnv = SharedMemory.Allocate<TEnv>(1);
            var sEncIn = SharedMemory.Allocate<float>(UWI.EncIn);
            var sCandFeat = SharedMemory.Allocate<float>(UltraWireGpu.MaxWireCands * UWI.Mcd);
            var sTmp = SharedMemory.Allocate<float>(UWI.H);
            var sLogits = SharedMemory.Allocate<float>(UltraWireGpu.MaxWireCands);
            var sCandCid = SharedMemory.Allocate<int>(UltraWireGpu.MaxWireCands);
            var sTopU = SharedMemory.Allocate<float>(UltraWireGpu.MaxWireCands);
            var sTopP = SharedMemory.Allocate<int>(UltraWireGpu.MaxWireCands);
            var sTopMe = SharedMemory.Allocate<int>(UltraWireGpu.MaxWireCands);
            var sPrng = SharedMemory.Allocate<int>(56);
            var sPickOut = SharedMemory.Allocate<int>(1);
            var shI = SharedMemory.Allocate<int>(21);
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            int kCap = UltraWireGpu.ActiveMaxCands(wc.scope);
            bool divOn = (wc.scope & 4) != 0;

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot];
                bool useWire0 = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0);
                int m0 = meta.m;
                int nd0 = meta.nd, d00 = meta.d0, d10 = meta.d1, d20 = meta.d2;
                shBoard[0] = meta.board;
                shEnv[0] = meta.envB;
                shB[0] = SuperWire.Prep(T, meta.enemy, s.turn, nd0, d00, d10, d20, meta.atk, s.enemyDef,
                    meta.atkPenalty, meta.berserkMul != 0, ref s, true);
                AxTerm.PrepBoard(T, ref s, ref shBoard[0], m0, nd0, out ulong caps0, out bool hasTgt0, out int gearPip0, out bool smBase0);

                // Merge P partial scan results from sb.WireParts[idx * WireParMaxP + 0..partCount-1]
                float bestU = float.NegativeInfinity, bestNp = float.NegativeInfinity;
                int bestCode = Sent, bestGp = 0, anyA = 0;
                for (int j = 0; j < UltraWireGpu.MaxWireCands; j++) { sTopU[j] = float.NegativeInfinity; sTopP[j] = Sent; }

                int pBase = idx * WireParMaxP;
                for (int p = 0; p < partCount; p++)
                {
                    SplitWirePart wp = sb.WireParts[pBase + p];
                    if (wp.anyA != 0) anyA = 1;
                    if (wp.bestNp > bestNp) bestNp = wp.bestNp;
                    if (wp.bestCode < Sent && (wp.bestU > bestU || (wp.bestU == bestU && wp.bestCode < bestCode)))
                    {
                        bestU = wp.bestU; bestCode = wp.bestCode; bestGp = wp.bestGp;
                    }
                    if (useWire0 && kCap > 0)
                    {
                        for (int j = 0; j < kCap; j++)
                        {
                            int curM = WirePartP(ref wp, j);
                            if (curM == Sent) break;
                            float curU = WirePartU(ref wp, j);
                            float tailU = sTopU[kCap - 1];
                            int tailM = sTopP[kCap - 1];
                            if (tailM < Sent && (curU < tailU || (curU == tailU && curM >= tailM))) break;
                            int ins = kCap - 1;
                            while (ins > 0)
                            {
                                float pu = sTopU[ins - 1];
                                int pm = sTopP[ins - 1];
                                if (pm == Sent || curU > pu || (curU == pu && curM < pm))
                                {
                                    sTopU[ins] = pu; sTopP[ins] = pm; ins--;
                                }
                                else break;
                            }
                            sTopU[ins] = curU; sTopP[ins] = curM;
                        }
                    }
                }
                s.tAnyA = anyA; s.tUnp = bestNp; s.tBestGp = bestGp;

                int nc0 = 0;
                if (useWire0 && kCap > 0)
                {
                    for (int q = 0; q < kCap; q++) if (sTopP[q] < Sent) nc0++;
                    if (nc0 > 0 && (sTopP[0] >> 2) != bestCode)
                    {
                        int pos = -1;
                        for (int q = 1; q < nc0; q++) if ((sTopP[q] >> 2) == bestCode) { pos = q; break; }
                        if (pos > 0)
                        {
                            int bp = sTopP[pos]; float bu = sTopU[pos];
                            for (int q = pos; q > 0; q--) { sTopP[q] = sTopP[q - 1]; sTopU[q] = sTopU[q - 1]; }
                            sTopP[0] = bp; sTopU[0] = bu;
                        }
                        else
                        {
                            int lim = nc0 < kCap - 1 ? nc0 : kCap - 1;
                            for (int q = lim; q > 0; q--) { sTopP[q] = sTopP[q - 1]; sTopU[q] = sTopU[q - 1]; }
                            sTopP[0] = bestCode << 2;
                            if (nc0 < kCap) nc0++;
                        }
                    }
                    if (divOn && nc0 >= 9)
                    {
                        float bestChgU = float.NegativeInfinity, bestSupU = float.NegativeInfinity;
                        int bestChgP = Sent, bestSupP = Sent;
                        for (int p = 0; p < partCount; p++)
                        {
                            SplitWirePart wp = sb.WireParts[pBase + p];
                            if (wp.cP0 < Sent && (wp.cP0 >> 2) != bestCode && (bestChgP == Sent || wp.cU0 > bestChgU || (wp.cU0 == bestChgU && wp.cP0 < bestChgP)))
                            { bestChgU = wp.cU0; bestChgP = wp.cP0; }
                            if (wp.cP1 < Sent && (wp.cP1 >> 2) != bestCode && (bestChgP == Sent || wp.cU1 > bestChgU || (wp.cU1 == bestChgU && wp.cP1 < bestChgP)))
                            { bestChgU = wp.cU1; bestChgP = wp.cP1; }
                            if (wp.sP0 < Sent && (wp.sP0 >> 2) != bestCode && (bestSupP == Sent || wp.sU0 > bestSupU || (wp.sU0 == bestSupU && wp.sP0 < bestSupP)))
                            { bestSupU = wp.sU0; bestSupP = wp.sP0; }
                            if (wp.sP1 < Sent && (wp.sP1 >> 2) != bestCode && (bestSupP == Sent || wp.sU1 > bestSupU || (wp.sU1 == bestSupU && wp.sP1 < bestSupP)))
                            { bestSupU = wp.sU1; bestSupP = wp.sP1; }
                        }
                        bool hasChg = false;
                        for (int q = 0; q < 8; q++) if ((sTopP[q] & 1) != 0) { hasChg = true; break; }
                        if (!hasChg && bestChgP < Sent)
                        {
                            if (nc0 == 10 && (sTopP[8] >> 2) != (bestChgP >> 2)) sTopP[9] = sTopP[8];
                            sTopP[8] = bestChgP;
                        }
                        if (nc0 == 10)
                        {
                            bool hasSup = false;
                            for (int q = 0; q < 9; q++) if ((sTopP[q] & 2) != 0) { hasSup = true; break; }
                            if (!hasSup && bestSupP < Sent) sTopP[9] = bestSupP;
                        }
                    }
                    for (int q = 0; q < nc0; q++) sTopP[q] >>= 2;
                }

                if (useWire0 && nc0 >= 2)
                {
                    FillStateDirect(sEncIn, 0, meta.depth, wc, meta.enemy, s.turn,
                        shB[0].cb.p, shB[0].dFull, m0, nd0, d00, d10, d20, s.enemyDef, ref shEnv[0], ref s);
                }

                shI[0] = useWire0 ? 1 : 0;
                shI[1] = m0;
                shI[2] = nd0;
                shI[3] = d00;
                shI[4] = d10;
                shI[5] = d20;
                shI[6] = meta.atk;
                shI[7] = meta.ignoresGuard;
                shI[8] = meta.atkPenalty;
                shI[9] = hasTgt0 ? 1 : 0;
                shI[10] = gearPip0;
                shI[11] = meta.r;
                shI[12] = (int)(uint)caps0;
                shI[13] = (int)(uint)(caps0 >> 32);
                shI[14] = meta.nOwned;
                shI[15] = nc0;
                shI[16] = bestCode;
                shI[17] = meta.ownOver;
            }
            Group.Barrier();

            bool useWire = shI[0] != 0;
            int m = shI[1], nd = shI[2], d0 = shI[3], d1 = shI[4], d2 = shI[5];
            int atk = shI[6], ignoresGuard = shI[7], atkPenalty = shI[8];
            bool hasTgt = shI[9] != 0;
            int gearPip = shI[10];
            ulong caps = (uint)shI[12] | ((ulong)(uint)shI[13] << 32);
            int nc = shI[15];
            int bestCodeW = shI[16];

            // Convert winning raw code(s) -> exact capOk candidate index me in one cooperative warp pass
            int myCode = (!useWire || nc < 2) ? (lane == 0 ? bestCodeW : -1) : (lane < nc ? sTopP[lane] : -1);
            int maxCode = myCode;
            for (int off = 16; off > 0; off >>= 1)
            {
                int o = Warp.ShuffleXor(maxCode, off);
                if (o > maxCode) maxCode = o;
            }
            int radix = m + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= radix;
            int inv = SuperWire.DecodeInv(radix);
            int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            int myMe = 0, idxBase = 0;
            for (int codeBase = 0; codeBase <= maxCode && codeBase < total; codeBase += 32)
            {
                int cd = codeBase + lane;
                bool ok = false;
                if (cd < total)
                {
                    SuperWire.DecodeFast(cd, radix, inv, nd, out int a, out int b2, out int c2);
                    ok = (a < 0 || 1 + (b2 == a ? 1 : 0) + (c2 == a ? 1 : 0) <= (int)((caps >> (4 * a)) & 15))
                      && (b2 < 0 || 1 + (a == b2 ? 1 : 0) + (c2 == b2 ? 1 : 0) <= (int)((caps >> (4 * b2)) & 15))
                      && (c2 < 0 || 1 + (a == c2 ? 1 : 0) + (b2 == c2 ? 1 : 0) <= (int)((caps >> (4 * c2)) & 15))
                      && (maxW <= 0 || ((a >= 0 ? 1 : 0) + (b2 >= 0 ? 1 : 0) + (c2 >= 0 ? 1 : 0) <= maxW));
                }
                uint mask = SuperWire.WarpOr(ok ? (1u << lane) : 0u);
                if (myCode >= codeBase && myCode < codeBase + 32)
                    myMe = idxBase + IntrinsicMath.BitOperations.PopCount(mask & ((1u << (myCode - codeBase)) - 1u));
                idxBase += IntrinsicMath.BitOperations.PopCount(mask);
            }

            if (!useWire || nc < 2)
            {
                if (lane == 0)
                {
                    ref SplitMeta meta = ref sb.Meta[slot];
                    meta.bestPick = myMe;
                    meta.phase = PhWireAfterUwir;
                    int pos = Atomic.Add(ref sb.Cnt[C_Post], 1);
                    sb.QPost[pos] = slot;
                }
                SaveStWarp(sb.St, slot, shSt, lane);
                return;
            }

            if (lane < nc) sTopMe[lane] = myMe;

            // 32 lanes copy precomputed OwnPool -> sEncIn[28..91]
            int poolOff = slot * (2 * UWI.Emb);
            sEncIn[UWI.Msd + lane] = sb.OwnPool[poolOff + lane];
            sEncIn[UWI.Msd + UWI.Emb + lane] = sb.OwnPool[poolOff + UWI.Emb + lane];

            // Lanes 0..nc-1 decode (w0,w1,w2) directly from myCode, run EvalOne, pack sCandFeat & sCandCid in SMEM
            float uLane = 0f;
            if (lane < nc)
            {
                SuperWire.DecodeFast(myCode, radix, inv, nd, out int w0, out int w1, out int w2);
                uLane = AxTerm.EvalOne(T, ref shB[0], ref s, ref shBoard[0], m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2,
                    atk, s.enemyDef, ignoresGuard != 0, atkPenalty, ref shEnv[0], out TO o, out int gpw, out _, out _, out _);

                int cid = 0;
                if (o.nF > 0)
                {
                    int sl0 = AxTerm.FS(ref o, 0);
                    if (sl0 >= 0 && sl0 < m)
                    {
                        int gc = AxTerm.Glob(ref s, AxTerm.PG(ref shBoard[0], sl0));
                        cid = wc.UT[wc.UT[(wc.scope & 2) != 0 ? UTI.O_AllTermFullIdx : UTI.O_AllTermIdx] + gc];
                    }
                }
                sCandCid[lane] = cid;

                float mhp = (float)(shEnv[0].maxHp > 1 ? shEnv[0].maxHp : 1);
                float eh = (float)(shEnv[0].eHp > 1 ? shEnv[0].eHp : 1);
                int dg = Tac.BG(ref s), dgm = Tac.BGM(ref s);
                bool fills = dgm > 0 && dg + gpw >= dgm;
                float spec = 0f;
                if (o.stunNext != 0) spec += 1f;
                if (o.overclock != 0) spec += 0.5f;
                if (o.nReb > 0) spec += 0.5f;
                if (o.retreat > 0) spec += 0.5f;

                int f = lane * UWI.Mcd;
                sCandFeat[f + 1]  = lane == 0 ? 1f : 0f;
                sCandFeat[f + 2]  = (float)o.attackDice / 3f;
                sCandFeat[f + 3]  = (float)o.blockDice / 3f;
                sCandFeat[f + 4]  = (float)o.nHit / 4f;
                sCandFeat[f + 5]  = UltraWireGpu.MinF(2f, (float)o.attackAdd / eh);
                sCandFeat[f + 6]  = (float)o.attackAdd / 100f;
                sCandFeat[f + 7]  = (float)o.blockAdd / mhp;
                sCandFeat[f + 8]  = (float)(o.chargeAdd - o.chargeSpend) / 15f;
                sCandFeat[f + 9]  = (float)(o.shield - o.shieldSpend) / mhp;
                sCandFeat[f + 10] = (float)(o.heal - o.selfDamage) / mhp;
                sCandFeat[f + 11] = (float)o.poison / 20f;
                sCandFeat[f + 12] = (float)(o.heat + (o.attackPips >> 1)) / 20f;
                sCandFeat[f + 13] = (float)o.bleedOnHit / 10f;
                sCandFeat[f + 14] = (float)o.disposedNow / 3f;
                sCandFeat[f + 15] = (float)o.firedNonBasic / 4f;
                sCandFeat[f + 16] = (float)gpw / 20f;
                sCandFeat[f + 17] = fills ? 1f : 0f;
                sCandFeat[f + 18] = spec;
            }
            float u0 = Warp.Shuffle(uLane, 0);
            if (lane < nc)
            {
                float mhp = (float)(shEnv[0].maxHp > 1 ? shEnv[0].maxHp : 1);
                float du = uLane - u0;
                float tPrior = UltraWireGpu.MaxF(4f, 0.08f * mhp);
                float pScale = UltraWireGpu.PriorScale(wc.scope);
                int f = lane * UWI.Mcd;
                sCandFeat[f + 0]  = lane == 0 ? 0f : UltraWireGpu.MaxF(-5f, du / mhp);
                sCandFeat[f + 19] = lane == 0 ? 0f : FX.Mul(UltraWireGpu.MaxF(-10f, du / tPrior), pScale);
            }
            Group.Barrier();

            int pick = EvalUwirSharedCoalesced(wc, sb, slot, shI[11], shI[14], shI[17], s.turn,
                nc, 0, lane, ref s, sEncIn, sCandFeat, sCandCid, sTmp, sLogits, sPrng, sPickOut);

            if (lane == 0)
            {
                ref SplitMeta meta = ref sb.Meta[slot];
                meta.uwirPick = pick;
                meta.bestPick = sTopMe[pick];
                meta.phase = PhWireAfterUwir;
                int pos = Atomic.Add(ref sb.Cnt[C_Post], 1);
                sb.QPost[pos] = slot;
            }
            SaveStWarp(sb.St, slot, shSt, lane);
        }

        // =====================================================================
        //  KERNEL 7: Batched Bias + Exact UltraMath.TanhF (in-place after cuBLAS GEMM)
        //  Launch: ((B * 128 + 255) / 256, 256)
        // =====================================================================
        public static void KernelBiasTanh(
            ArrayView<float> mat, ArrayView<float> W, int biasOff, int totalElems)
        {
            int idx = Grid.IdxX * Group.DimX + Group.IdxX;
            if (idx >= totalElems) return;
            int col = idx & 127; // UWI.H == 128
            mat[idx] = UltraMath.TanhF(mat[idx] + W[biasOff + col]);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void UwirSelectAndWriteLane0(
            WireCtx wc, SplitBufs sb, int b, int slot, int nc, int cOff,
            ArrayView<float> sLogits, ArrayView<int> sPrng, ArrayView<int> qOut, int outCntIdx)
        {
            ref SplitMeta meta = ref sb.Meta[slot];
            int runSlot = meta.r;
            ref St s = ref sb.St[slot];

            double mxL = double.NegativeInfinity;
            for (int i = 0; i < nc; i++) if (sLogits[i] > mxL) mxL = sLogits[i];
            double p0 = 0.0, p1 = 0.0, p2 = 0.0, p3 = 0.0, p4 = 0.0, p5 = 0.0, p6 = 0.0, p7 = 0.0, p8 = 0.0, p9 = 0.0, z = 0.0;
            for (int i = 0; i < nc; i++)
            {
                double pr = UltraMath.ExpD((double)sLogits[i] - mxL);
                if (i == 0) p0 = pr; else if (i == 1) p1 = pr; else if (i == 2) p2 = pr; else if (i == 3) p3 = pr; else if (i == 4) p4 = pr;
                else if (i == 5) p5 = pr; else if (i == 6) p6 = pr; else if (i == 7) p7 = pr; else if (i == 8) p8 = pr; else p9 = pr;
                z += pr;
            }

            int pick = 0;
            if (wc.mode == 1)
            {
                for (int i = 1; i < nc; i++) if (sLogits[i] > sLogits[pick]) pick = i;
            }
            else
            {
                int ps = wc.BR.Length > 1 ? wc.BR[runSlot * UltraGpu.BrW + UltraGpu.BR_PSalt] : 0;
                int subStep = meta.uwirSubStep;
                int turnKey = subStep == 0 ? s.turn : (s.turn * 32 + subStep);
                int seed = unchecked(wc.RunIdx[runSlot] * 7919 + s.combatSeq * 65537 + turnKey * 257 + wc.wver * 104729 + 54321 + ps * 15485863);
                double uDraw = UltraWireGpu.SampleCompatFirstDouble(seed, sPrng) * z, cAcc = 0.0;
                pick = nc - 1;
                for (int i = 0; i < nc; i++)
                {
                    double pi = UltraWireGpu.AtP(i, p0, p1, p2, p3, p4, p5, p6, p7, p8, p9);
                    cAcc += pi;
                    if (uDraw < cAcc) { pick = i; break; }
                }
            }

            if (wc.plCap > 0)
            {
                double pSel = UltraWireGpu.AtP(pick, p0, p1, p2, p3, p4, p5, p6, p7, p8, p9);
                float lp = (float)UltraMath.LogD(pSel / z);
                int so = runSlot * UltraGpu.SStride;
                int decIdx = wc.S[so + UltraGpu.SS_Dec];
                int fl = wc.S[so + UltraGpu.SS_Flags] | meta.ownOver;
                int nOwned = meta.nOwned;
                int words = UltraGpu.PL_Head + UWI.Msd + nc * UWI.Mcd + ((nOwned + nc + 1) >> 1);
                ulong uoff = Atomic.Add(ref wc.PC[0], (ulong)words);
                if (uoff + (ulong)words <= (ulong)wc.plCap)
                {
                    long off = (long)uoff;
                    wc.PL[off + UltraGpu.PL_Run] = runSlot;
                    wc.PL[off + UltraGpu.PL_Dec] = decIdx;
                    wc.PL[off + UltraGpu.PL_Sizes] = nOwned | (nc << 8) | (UltraWireGpu.PortWire << 16);
                    wc.PL[off + UltraGpu.PL_Act] = pick;
                    wc.PL[off + UltraGpu.PL_Bot] = 0;
                    wc.PL[off + UltraGpu.PL_Lp] = (int)Interop.FloatAsInt(lp);
                    long w = off + UltraGpu.PL_Head;
                    int stBase = b * UWI.EncIn;
                    for (int k = 0; k < UWI.Msd; k++) wc.PL[w++] = (int)Interop.FloatAsInt(sb.UwirEncIn[stBase + k]);
                    for (int ci = 0; ci < nc; ci++)
                    {
                        int cfBase = (cOff + ci) * TailCols + UWI.Emb;
                        for (int k = 0; k < UWI.Mcd; k++) wc.PL[w++] = (int)Interop.FloatAsInt(sb.UwirCandTail[cfBase + k]);
                    }
                    int nid = nOwned + nc;
                    int ownBase = slot * UltraWireGpu.MaxWireOwned;
                    for (int k = 0; k < nid; k += 2)
                    {
                        int a0 = k < nOwned ? (int)sb.OwnToks[ownBase + k] : sb.UwirCid[cOff + k - nOwned];
                        int k1 = k + 1;
                        int a1 = k1 >= nid ? 0 : k1 < nOwned ? (int)sb.OwnToks[ownBase + k1] : sb.UwirCid[cOff + k1 - nOwned];
                        wc.PL[w++] = (a0 & 0xFFFF) | (a1 << 16);
                    }
                }
                else
                {
                    if (uoff < (ulong)wc.plCap) wc.PL[(long)uoff + UltraGpu.PL_Run] = -1;
                    fl |= UltraGpu.FlagDecOver;
                }
                wc.S[so + UltraGpu.SS_Flags] = fl;
                wc.S[so + UltraGpu.SS_Dec] = decIdx + 1;
                wc.S[so + UltraGpu.SS_Port + UltraWireGpu.PortWire] = wc.S[so + UltraGpu.SS_Port + UltraWireGpu.PortWire] + 1;
            }

            if (meta.phase == PhWaitUwirReroll)
            {
                meta.uwirPick = pick;
                meta.phase = PhRerollResume;
            }
            else
            {
                meta.bestPick = GetTopM(ref meta, pick);
                meta.phase = PhWireAfterUwir;
            }
            int pos = Atomic.Add(ref sb.Cnt[outCntIdx], 1);
            qOut[pos] = slot;
        }

        // =====================================================================
        //  KERNEL 8: Fused Sc0B + Ubase + Ttail -> TanhF -> Sc2 Dot -> Softmax ->
        //            Exact CompatPrng Sampling -> GTRJ v2 Write -> Queue Dispatch
        //  Launch: (B, 32)
        // =====================================================================
        public static void KernelUwirFinalize(
            WireCtx wc, SplitBufs sb, int B, ArrayView<int> qOut, int outCntIdx)
        {
            int b = Grid.IdxX;
            int lane = Group.IdxX;
            if (b >= B) return;

            var sTanh = SharedMemory.Allocate<float>(UWI.H);
            var sLogits = SharedMemory.Allocate<float>(UltraWireGpu.MaxWireCands);
            var sPrng = SharedMemory.Allocate<int>(56);

            int slot = sb.UwirSlot[b];
            int nc = sb.UwirNc[b];
            int cOff = sb.UwirCOff[b];
            int uBaseOff = b * UWI.H;

            for (int ci = 0; ci < nc; ci++)
            {
                int tTailOff = (cOff + ci) * UWI.H;
                for (int rk = 0; rk < 4; rk++)
                {
                    int r = lane + (rk << 5);
                    float pre = wc.W[UWI.O_Sc0B + r] + sb.UwirUbase[uBaseOff + r] + sb.UwirTtail[tTailOff + r];
                    sTanh[r] = UltraMath.TanhF(pre);
                }
                Group.Barrier();
                if (lane == 0)
                {
                    float rawLogit = wc.W[UWI.O_Sc2B];
                    for (int r = 0; r < UWI.H; r++) rawLogit += wc.W[UWI.O_Sc2W + r] * sTanh[r];
                    float prior = sb.UwirCandTail[(cOff + ci) * TailCols + UWI.Emb + 19];
                    sLogits[ci] = prior + rawLogit;
                }
                Group.Barrier();
            }
            Group.Barrier();

            if (lane != 0) return;
            UwirSelectAndWriteLane0(wc, sb, b, slot, nc, cOff, sLogits, sPrng, qOut, outCntIdx);
        }

        // =====================================================================
        //  KERNEL 8B: Fused Single-Launch Small-Batch UWIR (Enc0->Enc2->Sc0->Sc2->Sample->GTRJ)
        //  Uses coalesced transposed weights sb.WT (128B contiguous warp loads, bit-exact FP32 order).
        //  bMode >= 0: fixed B; bMode == -1: B = sb.Cnt[C_UwirB]; bMode == -2: B = sb.Cnt[C_RrJob].
        //  Launch: (maxB, 32)
        // =====================================================================
        public static void KernelUwirSmallBatch(
            WireCtx wc, SplitBufs sb, int bMode, ArrayView<int> qOut, int outCntIdx)
        {
            int B = bMode >= 0 ? bMode : (bMode == -2 ? sb.Cnt[C_RrJob] : sb.Cnt[C_UwirB]);
            int b = Grid.IdxX;
            int lane = Group.IdxX;
            if (b >= B) return;

            var sTmp = SharedMemory.Allocate<float>(UWI.H);
            var sLogits = SharedMemory.Allocate<float>(UltraWireGpu.MaxWireCands);
            var sPrng = SharedMemory.Allocate<int>(56);

            int slot = sb.UwirSlot[b];
            int nc = sb.UwirNc[b];
            int cOff = sb.UwirCOff[b];
            int encBase = b * UWI.EncIn;

            // 1. Load EncIn[92] into sTmp
            for (int k = lane; k < UWI.EncIn; k += 32) sTmp[k] = sb.UwirEncIn[encBase + k];
            Group.Barrier();

            // 2. H1[128] = tanh(Enc0W @ EncIn + Enc0B) — 4 outputs per lane, coalesced WT loads!
            int r0 = lane, r1 = lane + 32, r2 = lane + 64, r3 = lane + 96;
            float a0 = wc.W[UWI.O_Enc0B + r0], a1 = wc.W[UWI.O_Enc0B + r1], a2 = wc.W[UWI.O_Enc0B + r2], a3 = wc.W[UWI.O_Enc0B + r3];
            int wBase = WT_Enc0;
            for (int c = 0; c < UWI.EncIn; c++, wBase += UWI.H)
            {
                float x = sTmp[c];
                a0 += sb.WT[wBase + r0] * x;
                a1 += sb.WT[wBase + r1] * x;
                a2 += sb.WT[wBase + r2] * x;
                a3 += sb.WT[wBase + r3] * x;
            }
            Group.Barrier();
            sTmp[r0] = UltraMath.TanhF(a0);
            sTmp[r1] = UltraMath.TanhF(a1);
            sTmp[r2] = UltraMath.TanhF(a2);
            sTmp[r3] = UltraMath.TanhF(a3);
            Group.Barrier();

            // 3. E[128] = tanh(Enc2W @ H1 + Enc2B)
            a0 = wc.W[UWI.O_Enc2B + r0]; a1 = wc.W[UWI.O_Enc2B + r1]; a2 = wc.W[UWI.O_Enc2B + r2]; a3 = wc.W[UWI.O_Enc2B + r3];
            wBase = WT_Enc2;
            for (int c = 0; c < UWI.H; c++, wBase += UWI.H)
            {
                float x = sTmp[c];
                a0 += sb.WT[wBase + r0] * x;
                a1 += sb.WT[wBase + r1] * x;
                a2 += sb.WT[wBase + r2] * x;
                a3 += sb.WT[wBase + r3] * x;
            }
            Group.Barrier();
            sTmp[r0] = UltraMath.TanhF(a0);
            sTmp[r1] = UltraMath.TanhF(a1);
            sTmp[r2] = UltraMath.TanhF(a2);
            sTmp[r3] = UltraMath.TanhF(a3);
            Group.Barrier();

            // 4. Ubase[128] = Sc0B + Sc0W[:, 0:128] @ E (kept in registers!)
            float u0 = wc.W[UWI.O_Sc0B + r0], u1 = wc.W[UWI.O_Sc0B + r1], u2 = wc.W[UWI.O_Sc0B + r2], u3 = wc.W[UWI.O_Sc0B + r3];
            wBase = WT_Sc0;
            for (int c = 0; c < UWI.H; c++, wBase += UWI.H)
            {
                float x = sTmp[c];
                u0 += sb.WT[wBase + r0] * x;
                u1 += sb.WT[wBase + r1] * x;
                u2 += sb.WT[wBase + r2] * x;
                u3 += sb.WT[wBase + r3] * x;
            }
            int wTailBase = WT_Sc0 + UWI.H * UWI.H;

            // 5. Candidate tail scoring (exact UltraWireGpu.ForwardWire FP32 order)
            for (int ci = 0; ci < nc; ci++)
            {
                Group.Barrier();
                int ctBase = (cOff + ci) * TailCols;
                for (int k = lane; k < TailCols; k += 32) sTmp[k] = sb.UwirCandTail[ctBase + k];
                Group.Barrier();

                float p0 = u0, p1 = u1, p2 = u2, p3 = u3;
                int wb = wTailBase;
                for (int c = 0; c < TailCols; c++, wb += UWI.H)
                {
                    float x = sTmp[c];
                    p0 += sb.WT[wb + r0] * x;
                    p1 += sb.WT[wb + r1] * x;
                    p2 += sb.WT[wb + r2] * x;
                    p3 += sb.WT[wb + r3] * x;
                }
                float prior = lane == 0 ? sTmp[UWI.Emb + 19] : 0f;
                Group.Barrier();
                sTmp[r0] = UltraMath.TanhF(p0);
                sTmp[r1] = UltraMath.TanhF(p1);
                sTmp[r2] = UltraMath.TanhF(p2);
                sTmp[r3] = UltraMath.TanhF(p3);
                Group.Barrier();
                if (lane == 0)
                {
                    float rawLogit = wc.W[UWI.O_Sc2B];
                    for (int r = 0; r < UWI.H; r++) rawLogit += wc.W[UWI.O_Sc2W + r] * sTmp[r];
                    sLogits[ci] = prior + rawLogit;
                }
            }
            Group.Barrier();

            if (lane != 0) return;
            UwirSelectAndWriteLane0(wc, sb, b, slot, nc, cOff, sLogits, sPrng, qOut, outCntIdx);
        }

        // =====================================================================
        //  KERNEL 9: Apply Pick + TurnPost + Loop or FinishAndGather
        //  nPost < 0 reads nPost = sb.Cnt[C_Post] directly on GPU!
        //  Launch: (nPostMax, 32)
        // =====================================================================
        public static void KernelTurnPost(
            ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B,
            ArrayView<RunSt> runs, ArrayView<int> dStat,
            ArrayView<int> qPreNext, SplitBufs sb, int nPost)
        {
            int lim = nPost < 0 ? sb.Cnt[C_Post] : nPost;
            int idx = Grid.IdxX;
            int lane = Group.IdxX;
            if (idx >= lim) return;

            int slot = sb.QPost[idx];
            var shSt = SharedMemory.Allocate<St>(1);
            var shDone = SharedMemory.Allocate<int>(1);
            ref St s = ref shSt[0];
            LoadStWarp(sb.St, slot, shSt, lane);

            if (lane == 0)
            {
                SplitMeta meta = sb.Meta[slot];
                int atk = meta.atk;
                Pk board = meta.board;
                TEnv env = meta.env;
                TEnv envB = meta.envB;
                int tb = T[TI.TermBase];

                AxTerm.SplitWireApplyPick(ref s, T, 0, meta.nd, meta.d0, meta.d1, meta.d2,
                    ref atk, ref meta.atkPreDef, meta.ignoresGuard != 0, meta.atkPenalty, meta.berserkMul != 0,
                    ref board, meta.m, tb, ref env, ref envB, meta.bestPick,
                    out int blockSum, out int itemBlockAtWiring, out int guardPct);

                int attackDice = s.tw.atkDice, blockDice = s.tw.blkDice, chargeDice = s.tw.chgDice;
                int nT = s.tw.nHit < 6 ? s.tw.nHit : 6, nh = s.tw.nHit - s.tw.nRbA, cReb = s.tw.nReb;
                bool overclock = s.tw.oc != 0;
                int h0 = s.tw.hv0, h1 = s.tw.hv1, h2 = s.tw.hv2, h3 = s.tw.hv3;
                int px0 = s.tw.hm0, px1 = s.tw.hm1, px2 = s.tw.hm2, px3 = s.tw.hm3;
                int g0 = s.tw.hb0, g1 = s.tw.hb1, g2 = s.tw.hb2, g3 = s.tw.hb3;
                int h4 = s.tw.hv4, h5 = s.tw.hv5, px4 = s.tw.hm4, px5 = s.tw.hm5, g4 = s.tw.hb4, g5 = s.tw.hb5;
                if (nT > 0) h0 += s.tw.atkAdd - (h0 + (nT > 1 ? h1 : 0) + (nT > 2 ? h2 : 0) + (nT > 3 ? h3 : 0) + (nT > 4 ? h4 : 0) + (nT > 5 ? h5 : 0));

                SimKernel.TurnPost(ref s, T, K, 0, true, meta.eb, meta.flags, false,
                    meta.berserkMul != 0, meta.ignoresGuard != 0, meta.atkPenalty, meta.playerDef,
                    atk, meta.atkPreDef, attackDice, blockDice, chargeDice, nh, nT,
                    h0, h1, h2, h3, h4, h5, px0, px1, px2, px3, px4, px5, g0, g1, g2, g3, g4, g5,
                    cReb, blockSum, itemBlockAtWiring, guardPct, overclock, false);

                int doneNow = (s.done != 0 || meta.g + 1 >= SimKernel.MaxTrace) ? 1 : 0;
                if (meta.farm == 0)
                {
                    meta.aDmg += s.kHpLoss;
                    if (s.eBoss == 0)
                    {
                        meta.aNt++;
                        meta.aNd += s.lastPD > 0 ? s.lastPD : 0;
                        meta.aNk += s.kHpLoss > 0 ? s.kHpLoss : 0;
                    }
                }
                meta.g++;
                if (doneNow != 0)
                {
                    FinishAndGatherLane0(ref s, ref meta, runs, T, B, sb.Outp, dStat);
                }
                else
                {
                    meta.phase = PhTurnPre;
                    int pos = Atomic.Add(ref sb.Cnt[C_PreNext], 1);
                    qPreNext[pos] = slot;
                }
                sb.Meta[slot] = meta;
                shDone[0] = doneNow;
            }
            Group.Barrier();

            if (shDone[0] == 0)
                SaveStWarp(sb.St, slot, shSt, lane);
        }

        // =====================================================================
        //  Host State, Persistent Buffers, Cubin Compilation & Stream-Safe Execution
        // =====================================================================
        const string CombatCublasTag = "combat";
        static readonly object sInitLock = new object();
        static Accelerator sAcc;
        static CuBlasNative.CuBlasHandle sCombatCublas;
        static bool sInitFailed;
        static bool sKernelsLoaded;
        static bool sLoggedStatus;

        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>> sKTransposeW;
        static Action<AcceleratorStream, KernelConfig, SplitBufs, int> sKRollCnt;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, int, ArrayView<int>, WireCtx, SplitBufs> sKInit;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, int, int, WireCtx, SplitBufs> sKTurnPre;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, SplitBufs, int> sKRerollEval;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int> sKRerollPack;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int, ArrayView<int>> sKRerollPackSmall;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, WireCtx, SplitBufs, int, int> sKTacW;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, WireCtx, SplitBufs, int> sKTac;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int> sKWirePack;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int, int> sKWireScanPart;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int, int> sKWireMergeSmall;
        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, int, int> sKBiasTanh;
        static Action<AcceleratorStream, KernelConfig, WireCtx, SplitBufs, int, ArrayView<int>, int> sKUwirFin;
        static Action<AcceleratorStream, KernelConfig, WireCtx, SplitBufs, int, ArrayView<int>, int> sKUwirSmall;
        static Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, SplitBufs, int> sKTurnPost;

        // Device work buffers (retained across calls in Serve mode, released via ReleaseTransient in non-Serve mode)
        static int sCapSlots;
        static long sCapRrTasks;
        static int sCapUwirC;
        static MemoryBuffer1D<St, Stride1D.Dense> dSt;
        static MemoryBuffer1D<SplitMeta, Stride1D.Dense> dMeta;
        static MemoryBuffer1D<ushort, Stride1D.Dense> dOwnToks;
        static MemoryBuffer1D<float, Stride1D.Dense> dOwnPool;
        static MemoryBuffer1D<int, Stride1D.Dense> dOutp;
        static MemoryBuffer1D<int, Stride1D.Dense> dQPreA, dQPreB, dQTac, dQWire, dQPost, dCnt;
        static MemoryBuffer1D<SplitRerollJob, Stride1D.Dense> dRrJob;
        static MemoryBuffer1D<ulong, Stride1D.Dense> dRrTask;
        static MemoryBuffer1D<float, Stride1D.Dense> dRrOut;
        static MemoryBuffer1D<int, Stride1D.Dense> dUwirSlot, dUwirNc, dUwirCOff, dUwirCid;
        static MemoryBuffer1D<float, Stride1D.Dense> dUwirEncIn, dUwirH1, dUwirE, dUwirUbase, dUwirCandTail, dUwirTtail;
        static MemoryBuffer1D<float, Stride1D.Dense> dWT;
        static MemoryBuffer1D<SplitWirePart, Stride1D.Dense> dWireParts;
        static PageLockedArray1D<int> sPinCnt;
        static IntPtr sPinCntPtr;

        // Tunable kernel register caps & batch thresholds (all env-overridable for RTX 4080 / PRO 6000 sweeps)
        static int SplitRrRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_RR_REG"), out int r) ? r : 168;
        static int SplitWireRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_WIRE_REG"), out int r) ? r : 168;
        static int SplitTacRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_TAC_REG"), out int r) ? r : 168;
        static int SplitPreRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_PRE_REG"), out int r) ? r : 0;
        static int SplitPostRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_POST_REG"), out int r) ? r : 0;
        static int SplitSmallB => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_SMALL_B"), out int b) ? b : 64;
        static int SplitTailThresh => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_TAIL"), out int t) ? t : 0;
        static int SplitTailBatch => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_TAIL_BATCH"), out int k) && k >= 1 ? k : 3;
        static bool SplitDupSym => Environment.GetEnvironmentVariable("GPUSIM_SPLIT_DUP") != "0";
        static bool SplitWirePar => Environment.GetEnvironmentVariable("GPUSIM_SPLIT_WIRE_PAR") != "0";
        static bool SplitProf => Environment.GetEnvironmentVariable("GPUSIM_SPLIT_PROF") == "1";

        // Optional profiling accumulators (active only when GPUSIM_SPLIT_PROF=1)
        static long pCalls, pIters, pSmallIters, pTinyIters, pTailBatches, pTailIters, pSumInit, pSumPre, pSumRrJob, pSumRrTask, pSumTac, pSumWire, pSumUwirB, pSumUwirC;
        static double pTInit, pTPre, pTRrEval, pTRrPack, pTRrGemm, pTTac, pTWirePack, pTWireGemm, pTPost, pTTail, pTSmallTotal;

        static void PrintAndResetProf()
        {
            if (pCalls == 0) return;
            double sum = pTInit + pTPre + pTRrEval + pTRrPack + pTRrGemm + pTTac + pTWirePack + pTWireGemm + pTPost + pTTail;
            Console.WriteLine($"[split-prof] calls={pCalls} iters={pIters} (nPre<=8:{pTinyIters}, nPre<=32:{pSmallIters}, smallT={pTSmallTotal:F2}s) tail=(batches:{pTailBatches}, iters:{pTailIters}, t={pTTail:F2}s) | sum={sum:F2}s: init={pTInit:F2} pre={pTPre:F2} rrEval={pTRrEval:F2} rrPack={pTRrPack:F2} rrGemm={pTRrGemm:F2} tac={pTTac:F2} wirePack={pTWirePack:F2} wireGemm={pTWireGemm:F2} post={pTPost:F2} tail={pTTail:F2}");
            Console.WriteLine($"[split-prof] work: init={pSumInit} pre={pSumPre} rrJob={pSumRrJob} rrTask={pSumRrTask} tac={pSumTac} wire={pSumWire} uwirB={pSumUwirB} uwirC={pSumUwirC}");
            pCalls = pIters = pSmallIters = pTinyIters = pTailBatches = pTailIters = pSumInit = pSumPre = pSumRrJob = pSumRrTask = pSumTac = pSumWire = pSumUwirB = pSumUwirC = 0;
            pTInit = pTPre = pTRrEval = pTRrPack = pTRrGemm = pTTac = pTWirePack = pTWireGemm = pTPost = pTTail = pTSmallTotal = 0;
        }

        // =====================================================================
        //  Persistent Background Worker for 2-Stream Concurrent Overlap (A-2)
        // =====================================================================
        public sealed class SplitCombatHandle
        {
            internal int _launches;
            internal int _combats;
            internal Exception _error;
            internal volatile bool _completed;
            internal readonly ManualResetEventSlim _doneEv = new ManualResetEventSlim(false);

            public int InitCount { get; internal set; }
            public bool IsCompleted => _completed;

            public void Complete(out int launchesOut, out int combatsOut)
            {
                _doneEv.Wait();
                var err = _error;
                launchesOut = _launches;
                combatsOut = _combats;
                if (err != null)
                    ExceptionDispatchInfo.Capture(err).Throw();
            }
        }

        sealed class SplitCombatWork
        {
            public CudaAccelerator CudaAcc;
            public AcceleratorStream Stream;
            public CuBlasNative.CuBlasHandle Cublas;
            public ArrayView<int> dT;
            public ArrayView<ulong> dK;
            public ArrayView<int> dB;
            public ArrayView<RunSt> dRuns;
            public ArrayView<int> qInit;
            public int InitCnt;
            public ArrayView<int> dStat;
            public WireCtx Wctx;
            public IntPtr WireWeightsPtr;
            public bool UseTf32;
            public Gpu.CudaEvent WaitBeforeStart;
            public Gpu.CudaEvent DoneEvent;
            public SplitCombatHandle Handle;
        }

        static readonly object sWorkerLock = new object();
        static Thread sWorkerThread;
        static readonly ManualResetEventSlim sWorkerWake = new ManualResetEventSlim(false);
        static SplitCombatWork sPendingWork;
        static volatile SplitCombatHandle sActiveHandle;

        static void EnsureWorkerThreadStarted()
        {
            if (sWorkerThread != null) return;
            lock (sWorkerLock)
            {
                if (sWorkerThread != null) return;
                sWorkerThread = new Thread(CombatWorkerLoop)
                {
                    Name = "SplitUwirWorker",
                    IsBackground = true,
                };
                sWorkerThread.Start();
            }
        }

        static void CombatWorkerLoop()
        {
            while (true)
            {
                sWorkerWake.Wait();
                var w = sPendingWork;
                sPendingWork = null;
                sWorkerWake.Reset();
                if (w == null) continue;

                try
                {
                    Gpu.SetCurrentContext(w.CudaAcc);
                    w.CudaAcc.Bind();
                    if (w.WaitBeforeStart != null && w.WaitBeforeStart.Valid)
                        w.WaitBeforeStart.WaitOnStream(w.Stream);

                    ExecuteCombatWaveCore(
                        w.CudaAcc, w.Stream, w.Cublas,
                        w.dT, w.dK, w.dB, w.dRuns, w.qInit, w.InitCnt, w.dStat,
                        w.Wctx, w.WireWeightsPtr, w.UseTf32, w.DoneEvent,
                        out int launches, out int combats);

                    w.Handle._launches = launches;
                    w.Handle._combats = combats;
                }
                catch (Exception ex)
                {
                    w.Handle._error = ex;
                }
                finally
                {
                    sActiveHandle = null;
                    w.Handle._completed = true;
                    w.Handle._doneEv.Set();
                }
            }
        }

        static void WaitActiveAsyncIfAny()
        {
            var h = sActiveHandle;
            if (h != null)
            {
                try { h.Complete(out _, out _); }
                catch { }
            }
        }

        static unsafe IntPtr GetPinnedPtr(PageLockedArray1D<int> arr)
        {
            fixed (int* p = arr.Span) return (IntPtr)p;
        }

        static void DisposeAllResources()
        {
            WaitActiveAsyncIfAny();
            if (SplitProf) PrintAndResetProf();
            CuBlasNative.ReleaseStreamHandle(CombatCublasTag);
            sCombatCublas = null;
            dSt?.Dispose(); dSt = null;
            dMeta?.Dispose(); dMeta = null;
            dOwnToks?.Dispose(); dOwnToks = null;
            dOwnPool?.Dispose(); dOwnPool = null;
            dOutp?.Dispose(); dOutp = null;
            dQPreA?.Dispose(); dQPreA = null;
            dQPreB?.Dispose(); dQPreB = null;
            dQTac?.Dispose(); dQTac = null;
            dQWire?.Dispose(); dQWire = null;
            dQPost?.Dispose(); dQPost = null;
            dCnt?.Dispose(); dCnt = null;
            dRrJob?.Dispose(); dRrJob = null;
            dRrTask?.Dispose(); dRrTask = null;
            dRrOut?.Dispose(); dRrOut = null;
            dUwirSlot?.Dispose(); dUwirSlot = null;
            dUwirNc?.Dispose(); dUwirNc = null;
            dUwirCOff?.Dispose(); dUwirCOff = null;
            dUwirCid?.Dispose(); dUwirCid = null;
            dUwirEncIn?.Dispose(); dUwirEncIn = null;
            dUwirH1?.Dispose(); dUwirH1 = null;
            dUwirE?.Dispose(); dUwirE = null;
            dUwirUbase?.Dispose(); dUwirUbase = null;
            dUwirCandTail?.Dispose(); dUwirCandTail = null;
            dUwirTtail?.Dispose(); dUwirTtail = null;
            dWT?.Dispose(); dWT = null;
            dWireParts?.Dispose(); dWireParts = null;
            sPinCnt?.Dispose(); sPinCnt = null;
            sPinCntPtr = IntPtr.Zero;
            sCapSlots = 0; sCapRrTasks = 0; sCapUwirC = 0;
            sKernelsLoaded = false;
            sKTransposeW = null; sKRollCnt = null;
            sKInit = null; sKTurnPre = null; sKRerollEval = null; sKRerollPack = null; sKRerollPackSmall = null;
            sKTacW = null; sKTac = null; sKWirePack = null; sKWireScanPart = null; sKWireMergeSmall = null; sKBiasTanh = null; sKUwirFin = null; sKUwirSmall = null; sKTurnPost = null;
            sAcc = null;
        }

        public static void ReleaseTransient()
        {
            lock (sInitLock)
            {
                DisposeAllResources();
            }
        }

        public static void EnsureInitialized(Accelerator acc, bool serve, ref int cubinHits, ref int cubinTotal)
        {
            if (ParseMode() == SplitUwirMode.Off) return;
            if (!(acc is CudaAccelerator cudaAcc)) return;
            if (!CuBlasNative.IsAvailable) return;

            lock (sInitLock)
            {
                if (sAcc != null && !ReferenceEquals(sAcc, acc))
                    DisposeAllResources();

                if (sInitFailed) return;
                if (sKernelsLoaded && sCombatCublas != null && sCombatCublas.Valid && ReferenceEquals(sAcc, acc))
                    return;

                sInitFailed = false;
                try
                {
                    if ((Interop.SizeOf<St>() & 7) != 0)
                        throw new Exception("St size not 8-byte aligned: " + Interop.SizeOf<St>());

                    Gpu.SetCurrentContext(cudaAcc);
                    cudaAcc.Bind();
                    sCombatCublas = CuBlasNative.GetOrCreateStreamHandle(cudaAcc, cudaAcc.DefaultStream, CombatCublasTag);
                    if (sCombatCublas == null || !sCombatCublas.Valid)
                    {
                        sInitFailed = true;
                        return;
                    }

                    int rrReg = SplitRrRegs;
                    int wireReg = SplitWireRegs;
                    int tacReg = SplitTacRegs;
                    int preReg = SplitPreRegs;
                    int postReg = SplitPostRegs;
                    var reqs = new List<(MethodInfo mi, int maxRegs)>
                    {
                        (((Action<ArrayView<float>, ArrayView<float>>)KernelTransposeUwirWeights).Method, 0),
                        (((Action<SplitBufs, int>)KernelRollCounters).Method, 0),
                        (((Action<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, int, ArrayView<int>, WireCtx, SplitBufs>)KernelInitCombats).Method, 0),
                        (((Action<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, int, int, WireCtx, SplitBufs>)KernelTurnPre).Method, preReg),
                        (((Action<ArrayView<int>, SplitBufs, int>)KernelRerollEvalMultisets).Method, rrReg),
                        (((Action<ArrayView<int>, WireCtx, SplitBufs, int>)KernelRerollPackUwir).Method, 0),
                        (((Action<ArrayView<int>, WireCtx, SplitBufs, int, ArrayView<int>>)KernelRerollPackAndSelectSmall).Method, 96),
                        (((Action<ArrayView<int>, ArrayView<ulong>, WireCtx, SplitBufs, int, int>)KernelTacStepW).Method, tacReg),
                        (((Action<ArrayView<int>, ArrayView<ulong>, WireCtx, SplitBufs, int>)KernelTacStep).Method, tacReg),
                        (((Action<ArrayView<int>, WireCtx, SplitBufs, int>)KernelWireChoosePack).Method, wireReg),
                        (((Action<ArrayView<float>, ArrayView<float>, int, int>)KernelBiasTanh).Method, 0),
                        (((Action<WireCtx, SplitBufs, int, ArrayView<int>, int>)KernelUwirFinalize).Method, 0),
                        (((Action<WireCtx, SplitBufs, int, ArrayView<int>, int>)KernelUwirSmallBatch).Method, 96),
                        (((Action<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, SplitBufs, int>)KernelTurnPost).Method, postReg),
                        (((Action<ArrayView<int>, WireCtx, SplitBufs, int, int>)KernelWireScanPart).Method, wireReg),
                        (((Action<ArrayView<int>, WireCtx, SplitBufs, int, int>)KernelWireMergeAndSelectSmall).Method, 128),
                    };

                    var specs = Gpu.PrepareExplicitKernelsParallel(cudaAcc, reqs);
                    for (int i = 0; i < specs.Length; i++)
                    {
                        cubinTotal++;
                        if (specs[i].CacheHit) cubinHits++;
                    }
                    Gpu.PrecompileCubinsParallel(cudaAcc, specs);

                    sKTransposeW      = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>>>(cudaAcc, specs[0]);
                    sKRollCnt         = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, SplitBufs, int>>(cudaAcc, specs[1]);
                    sKInit            = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, int, ArrayView<int>, WireCtx, SplitBufs>>(cudaAcc, specs[2]);
                    sKTurnPre         = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, int, int, WireCtx, SplitBufs>>(cudaAcc, specs[3]);
                    sKRerollEval      = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, SplitBufs, int>>(cudaAcc, specs[4]);
                    sKRerollPack      = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int>>(cudaAcc, specs[5]);
                    sKRerollPackSmall = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int, ArrayView<int>>>(cudaAcc, specs[6]);
                    sKTacW            = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, WireCtx, SplitBufs, int, int>>(cudaAcc, specs[7]);
                    sKTac             = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, WireCtx, SplitBufs, int>>(cudaAcc, specs[8]);
                    sKWirePack        = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int>>(cudaAcc, specs[9]);
                    sKBiasTanh        = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, int, int>>(cudaAcc, specs[10]);
                    sKUwirFin         = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, WireCtx, SplitBufs, int, ArrayView<int>, int>>(cudaAcc, specs[11]);
                    sKUwirSmall       = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, WireCtx, SplitBufs, int, ArrayView<int>, int>>(cudaAcc, specs[12]);
                    sKTurnPost        = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, SplitBufs, int>>(cudaAcc, specs[13]);
                    sKWireScanPart    = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int, int>>(cudaAcc, specs[14]);
                    sKWireMergeSmall  = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, WireCtx, SplitBufs, int, int>>(cudaAcc, specs[15]);

                    sAcc = acc;
                    sKernelsLoaded = true;

                    if (!sLoggedStatus || Environment.GetEnvironmentVariable("GPUSIM_SPLIT_LOG") == "1")
                    {
                        sLoggedStatus = true;
                        var kiRr = Gpu.KernelInfo(sKRerollEval, 32);
                        var kiWr = Gpu.KernelInfo(sKWirePack, 32);
                        var kiWsp = Gpu.KernelInfo(sKWireScanPart, 32);
                        var kiWmg = Gpu.KernelInfo(sKWireMergeSmall, 32);
                        var kiTac = Gpu.KernelInfo(sKTacW, 32);
                        var kiSm = Gpu.KernelInfo(sKUwirSmall, 32);
                        var kiPre = Gpu.KernelInfo(sKTurnPre, 32);
                        var kiPost = Gpu.KernelInfo(sKTurnPost, 32);
                        Console.WriteLine($"[split-uwir] active: {StatusSummary()} (smallB={SplitSmallB}, tail={SplitTailThresh}x{SplitTailBatch}, dup={(SplitDupSym ? 1 : 0)}, wpar={(SplitWirePar ? 1 : 0)}) | RrEval: reg={kiRr.regs} sh={kiRr.shared} loc={kiRr.local} occ={kiRr.blocksPerSm}/SM | WirePack: reg={kiWr.regs} sh={kiWr.shared} loc={kiWr.local} occ={kiWr.blocksPerSm}/SM | WScan: reg={kiWsp.regs} sh={kiWsp.shared} occ={kiWsp.blocksPerSm}/SM | WMerge: reg={kiWmg.regs} sh={kiWmg.shared} occ={kiWmg.blocksPerSm}/SM | TacW: reg={kiTac.regs} sh={kiTac.shared} loc={kiTac.local} occ={kiTac.blocksPerSm}/SM | UwirSm: reg={kiSm.regs} sh={kiSm.shared} occ={kiSm.blocksPerSm}/SM | Pre: reg={kiPre.regs} Post: reg={kiPost.regs}");
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[split-uwir] Init failed, falling back to monolithic kT: " + ex.Message);
                    DisposeAllResources();
                    sInitFailed = true;
                }
            }
        }

        static void EnsureCapacity(Accelerator acc, int slots)
        {
            if (slots < 1) slots = 1;
            if (sPinCnt == null)
            {
                sPinCnt = acc.AllocatePageLocked1D<int>(C_Count);
                sPinCntPtr = GetPinnedPtr(sPinCnt);
            }
            if (dCnt == null) dCnt = acc.Allocate1D<int>(C_Count);
            if (dWT == null) dWT = acc.Allocate1D<float>(WT_Len);
            if (dWireParts == null) dWireParts = acc.Allocate1D<SplitWirePart>(WireParMaxB * WireParMaxP);

            if (slots > sCapSlots)
            {
                int cap = Math.Max(slots, sCapSlots > 0 ? Math.Max(slots, sCapSlots + (sCapSlots >> 1)) : Math.Max(slots, 512));
                dSt?.Dispose(); dSt = acc.Allocate1D<St>(cap);
                dMeta?.Dispose(); dMeta = acc.Allocate1D<SplitMeta>(cap);
                dOwnToks?.Dispose(); dOwnToks = acc.Allocate1D<ushort>((long)cap * UltraWireGpu.MaxWireOwned);
                dOwnPool?.Dispose(); dOwnPool = acc.Allocate1D<float>((long)cap * 2 * UWI.Emb);
                dOutp?.Dispose(); dOutp = acc.Allocate1D<int>((long)cap * CombatBridge.OutW);
                dQPreA?.Dispose(); dQPreA = acc.Allocate1D<int>(cap);
                dQPreB?.Dispose(); dQPreB = acc.Allocate1D<int>(cap);
                dQTac?.Dispose(); dQTac = acc.Allocate1D<int>(cap);
                dQWire?.Dispose(); dQWire = acc.Allocate1D<int>(cap);
                dQPost?.Dispose(); dQPost = acc.Allocate1D<int>(cap);
                dRrJob?.Dispose(); dRrJob = acc.Allocate1D<SplitRerollJob>(cap);
                dRrOut?.Dispose(); dRrOut = acc.Allocate1D<float>((long)cap * RrOutStride);
                dUwirSlot?.Dispose(); dUwirSlot = acc.Allocate1D<int>(cap);
                dUwirNc?.Dispose(); dUwirNc = acc.Allocate1D<int>(cap);
                dUwirCOff?.Dispose(); dUwirCOff = acc.Allocate1D<int>(cap);
                dUwirEncIn?.Dispose(); dUwirEncIn = acc.Allocate1D<float>((long)cap * UWI.EncIn);
                dUwirH1?.Dispose(); dUwirH1 = acc.Allocate1D<float>((long)cap * UWI.H);
                dUwirE?.Dispose(); dUwirE = acc.Allocate1D<float>((long)cap * UWI.H);
                dUwirUbase?.Dispose(); dUwirUbase = acc.Allocate1D<float>((long)cap * UWI.H);
                sCapSlots = cap;
            }

            // Worst-case reroll tasks per wave: slots * 121 (for 8-face 3-die)
            long needRrTasks = (long)sCapSlots * 121L;
            if (needRrTasks > sCapRrTasks)
            {
                dRrTask?.Dispose();
                dRrTask = acc.Allocate1D<ulong>(needRrTasks);
                sCapRrTasks = needRrTasks;
            }

            int needC = sCapSlots * UltraWireGpu.MaxWireCands;
            if (needC > sCapUwirC)
            {
                dUwirCid?.Dispose(); dUwirCid = acc.Allocate1D<int>(needC);
                dUwirCandTail?.Dispose(); dUwirCandTail = acc.Allocate1D<float>((long)needC * TailCols);
                dUwirTtail?.Dispose(); dUwirTtail = acc.Allocate1D<float>((long)needC * UWI.H);
                sCapUwirC = needC;
            }
        }

        static SplitBufs MakeBufs() => new SplitBufs
        {
            St = dSt.View,
            Meta = dMeta.View,
            OwnToks = dOwnToks.View,
            OwnPool = dOwnPool.View,
            Outp = dOutp.View,
            QPreA = dQPreA.View,
            QPreB = dQPreB.View,
            QTac = dQTac.View,
            QWire = dQWire.View,
            QPost = dQPost.View,
            Cnt = dCnt.View,
            RrJob = dRrJob.View,
            RrTask = dRrTask.View,
            RrOut = dRrOut.View,
            UwirSlot = dUwirSlot.View,
            UwirNc = dUwirNc.View,
            UwirCOff = dUwirCOff.View,
            UwirCid = dUwirCid.View,
            UwirEncIn = dUwirEncIn.View,
            UwirH1 = dUwirH1.View,
            UwirE = dUwirE.View,
            UwirUbase = dUwirUbase.View,
            UwirCandTail = dUwirCandTail.View,
            UwirTtail = dUwirTtail.View,
            WT = dWT.View,
            WireParts = dWireParts.View,
        };

        static void ExecuteUwirGemmsAndFinalize(
            AcceleratorStream stream,
            CuBlasNative.CuBlasHandle cublas,
            WireCtx wctx,
            IntPtr wireWeightsPtr,
            SplitBufs sb,
            int B,
            int Ctot,
            bool useTf32,
            ArrayView<int> qOut,
            int outCntIdx)
        {
            if (B <= 0 || Ctot <= 0) return;

            // Bind dedicated combat cuBLAS handle to stream (no-op when stream unchanged)
            cublas.BindStream(stream);

            IntPtr pEnc0W = IntPtr.Add(wireWeightsPtr, UWI.O_Enc0W * sizeof(float));
            IntPtr pEnc2W = IntPtr.Add(wireWeightsPtr, UWI.O_Enc2W * sizeof(float));
            IntPtr pSc0WTrunk = IntPtr.Add(wireWeightsPtr, UWI.O_Sc0W * sizeof(float));
            IntPtr pSc0WTail = IntPtr.Add(wireWeightsPtr, (UWI.O_Sc0W + UWI.H) * sizeof(float));

            // 1. H1[B, 128] = EncIn[B, 92] @ Enc0W[128, 92]^T -> Bias + TanhF
            int st1 = cublas.GemmRowMajorABt(B, UWI.H, UWI.EncIn,
                dUwirEncIn.NativePtr, UWI.EncIn, pEnc0W, UWI.EncIn, dUwirH1.NativePtr, UWI.H, useTf32);
            if (st1 != 0) throw new Exception("cuBLAS Enc0 GEMM failed: " + st1);
            int totalH = B * UWI.H;
            sKBiasTanh(stream, new KernelConfig((totalH + 255) / 256, 256), dUwirH1.View, wctx.W, UWI.O_Enc0B, totalH);

            // 2. E[B, 128] = H1[B, 128] @ Enc2W[128, 128]^T -> Bias + TanhF
            int st2 = cublas.GemmRowMajorABt(B, UWI.H, UWI.H,
                dUwirH1.NativePtr, UWI.H, pEnc2W, UWI.H, dUwirE.NativePtr, UWI.H, useTf32);
            if (st2 != 0) throw new Exception("cuBLAS Enc2 GEMM failed: " + st2);
            sKBiasTanh(stream, new KernelConfig((totalH + 255) / 256, 256), dUwirE.View, wctx.W, UWI.O_Enc2B, totalH);

            // 3. Ubase[B, 128] = E[B, 128] @ Sc0W[:, 0:128]^T (strided ldb = ScIn = 180)
            int st3 = cublas.GemmRowMajorABt(B, UWI.H, UWI.H,
                dUwirE.NativePtr, UWI.H, pSc0WTrunk, UWI.ScIn, dUwirUbase.NativePtr, UWI.H, useTf32);
            if (st3 != 0) throw new Exception("cuBLAS Sc0Trunk GEMM failed: " + st3);

            // 4. Ttail[Ctot, 128] = CandTail[Ctot, 52] @ Sc0W[:, 128:180]^T (strided ldb = ScIn = 180)
            int st4 = cublas.GemmRowMajorABt(Ctot, UWI.H, TailCols,
                dUwirCandTail.NativePtr, TailCols, pSc0WTail, UWI.ScIn, dUwirTtail.NativePtr, UWI.H, useTf32);
            if (st4 != 0) throw new Exception("cuBLAS Sc0Tail GEMM failed: " + st4);

            // 5. Fused Sc0B + Ubase + Ttail -> TanhF -> Sc2 Dot -> Softmax -> CompatPrng -> GTRJ v2 -> Queue
            sKUwirFin(stream, new KernelConfig(B, 32), wctx, sb, B, qOut, outCntIdx);
        }

        static void ResetCountersAsync(CudaAccelerator cudaAcc, AcceleratorStream stream)
        {
            Gpu.MemsetD32Async(cudaAcc, dCnt.NativePtr, 0u, C_Count, stream);
        }

        static void ReadCounters(CudaAccelerator cudaAcc, AcceleratorStream stream)
        {
            Gpu.CopyDtoHAsync(cudaAcc, sPinCntPtr, dCnt.NativePtr, C_Count * sizeof(int), stream);
            Gpu.SynchronizeStream(cudaAcc, stream);
        }

        static void ExecuteCombatWaveCore(
            CudaAccelerator cudaAcc,
            AcceleratorStream stream,
            CuBlasNative.CuBlasHandle cublas,
            ArrayView<int> dT,
            ArrayView<ulong> dK,
            ArrayView<int> dB,
            ArrayView<RunSt> dRuns,
            ArrayView<int> qInit,
            int initCnt,
            ArrayView<int> dStat,
            WireCtx wctx,
            IntPtr wireWeightsPtr,
            bool useTf32,
            Gpu.CudaEvent doneEvent,
            out int launchesOut,
            out int combatsOut)
        {
            launchesOut = 0;
            combatsOut = initCnt;

            cublas.BindStream(stream);
            var sb = MakeBufs();
            int smallB = SplitSmallB;
            int tailThresh = SplitTailThresh;
            int tailBatch = SplitTailBatch;
            int dupFlag = SplitDupSym ? 1 : 0;
            int preDupBit = dupFlag << 1;
            bool wireParOn = SplitWirePar;
            bool useWireRrScope = (wctx.scope & 8) != 0;
            bool useLeanTac = (wctx.scope & 8) != 0 && (wctx.scope & 1) == 0;
            bool prof = SplitProf;
            Stopwatch sw = prof ? Stopwatch.StartNew() : null;
            double t0 = 0;
            if (prof) { pCalls++; pSumInit += initCnt; t0 = sw.Elapsed.TotalSeconds; }

            // Refresh coalesced transposed UWIR weights (~3 us, always current even if dWW updated in --serve)
            sKTransposeW(stream, new KernelConfig((WT_Len + 255) / 256, 256), wctx.W, dWT.View);

            // Phase 0: Initialize all initCnt combats + owned-item pool into QPreA (C_PreNext)
            ResetCountersAsync(cudaAcc, stream);
            sKInit(stream, new KernelConfig(initCnt, 32), dT, dK, dB, dRuns, qInit, initCnt, dStat, wctx, sb);
            launchesOut++;

            int preBank = 0; // 0 => active qPre is QPreA, next is QPreB; 1 => active is QPreB, next is QPreA
            int nextMaxPre = initCnt;

            // Helper local function: GPU-dynamic zero-sync multi-turn drain for small tails (nPre <= tailThresh)
            // Keeps Reroll-EV 100% parallel across warps while collapsing K host-syncs into 1 ReadCounters!
            void DrainSmallTail(ref int curMaxPre, ref int curBank, ref int curLaunches)
            {
                while (curMaxPre > 0)
                {
                    int batchK = tailBatch;
                    double tTail0 = prof ? sw.Elapsed.TotalSeconds : 0;
                    int gridN = curMaxPre;
                    int rrBlk = gridN * 121;

                    for (int k = 0; k < batchK; k++)
                    {
                        ArrayView<int> qCur = curBank == 0 ? dQPreA.View : dQPreB.View;
                        ArrayView<int> qNxt = curBank == 0 ? dQPreB.View : dQPreA.View;

                        sKRollCnt(stream, new KernelConfig(1, 32), sb, -1);
                        sKTurnPre(stream, new KernelConfig(gridN, 32), dT, dK, dB, dRuns, dStat, qCur, -1, (curBank ^ 1) | preDupBit, wctx, sb);
                        if (useWireRrScope)
                        {
                            sKRerollEval(stream, new KernelConfig(rrBlk, 32), dT, sb, -1);
                            sKRerollPackSmall(stream, new KernelConfig(gridN, 32), dT, wctx, sb, -1, qNxt);
                            curLaunches += 2;
                        }
                        if (useLeanTac) sKTacW(stream, new KernelConfig(gridN, 32), dT, dK, wctx, sb, -1, dupFlag);
                        else sKTac(stream, new KernelConfig(gridN, 32), dT, dK, wctx, sb, -1);
                        sKWirePack(stream, new KernelConfig(gridN, 32), dT, wctx, sb, -1);
                        sKUwirSmall(stream, new KernelConfig(gridN, 32), wctx, sb, -1, dQPost.View, C_Post);
                        sKTurnPost(stream, new KernelConfig(gridN, 32), dT, dK, dB, dRuns, dStat, qNxt, sb, -1);
                        curLaunches += 5;
                        curBank ^= 1;
                    }

                    ReadCounters(cudaAcc, stream);
                    curMaxPre = sPinCnt[C_PreNext];
                    if (prof)
                    {
                        pTailBatches++;
                        pTailIters += batchK;
                        pTTail += sw.Elapsed.TotalSeconds - tTail0;
                    }
                }
            }

            if (tailThresh > 0 && nextMaxPre <= tailThresh)
            {
                if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); pTInit += sw.Elapsed.TotalSeconds - t0; }
                DrainSmallTail(ref nextMaxPre, ref preBank, ref launchesOut);
            }
            else
            {
                // Fuse Init -> RollCounters -> first TurnPre with ZERO intermediate host-sync!
                if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTInit += t1 - t0; t0 = t1; }
                sKRollCnt(stream, new KernelConfig(1, 32), sb, -1);
                sKTurnPre(stream, new KernelConfig(nextMaxPre, 32), dT, dK, dB, dRuns, dStat, dQPreA.View, -1, 1 | preDupBit, wctx, sb);
                launchesOut++;
                ReadCounters(cudaAcc, stream);
                if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTPre += t1 - t0; t0 = t1; }

                while (true)
                {
                    int nPre = sPinCnt[C_PreCur];
                    int nRrJob = sPinCnt[C_RrJob];
                    int nRrTask = sPinCnt[C_RrTask];
                    int nTac = sPinCnt[C_Tac];
                    int nWire = sPinCnt[C_Wire];

                    if (nPre <= 0 || (nRrJob + nTac + nWire) <= 0)
                        break;

                    double iterT0 = prof ? sw.Elapsed.TotalSeconds : 0;
                    int iterNPre = nPre;
                    if (prof) { pIters++; pSumPre += nPre; if (nPre <= 32) pSmallIters++; if (nPre <= 8) pTinyIters++; }

                    ArrayView<int> qPreNext = preBank == 0 ? dQPreB.View : dQPreA.View;

                    // Phase 2A + 2B (Reroll): Parallel 1-warp-per-multiset EV + Fused Small UWIR (or cuBLAS) -> qPreNext
                    if (nRrJob > 0 && nRrTask > 0)
                    {
                        if (prof) { pSumRrJob += nRrJob; pSumRrTask += nRrTask; t0 = sw.Elapsed.TotalSeconds; }
                        sKRerollEval(stream, new KernelConfig(nRrTask, 32), dT, sb, nRrTask);
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTRrEval += t1 - t0; t0 = t1; }
                        if (nRrJob <= smallB)
                        {
                            sKRerollPackSmall(stream, new KernelConfig(nRrJob, 32), dT, wctx, sb, nRrJob, qPreNext);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTRrGemm += t1 - t0; t0 = t1; }
                            launchesOut += 2;
                        }
                        else
                        {
                            sKRerollPack(stream, new KernelConfig(nRrJob, 32), dT, wctx, sb, nRrJob);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTRrPack += t1 - t0; t0 = t1; }
                            ExecuteUwirGemmsAndFinalize(stream, cublas, wctx, wireWeightsPtr, sb, nRrJob, nRrJob * 2, useTf32, qPreNext, C_PreNext);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTRrGemm += t1 - t0; t0 = t1; }
                            launchesOut += 3;
                        }
                    }

                    // Phase 3 (Tactics): appends directly to qWire
                    if (nTac > 0)
                    {
                        if (prof) { pSumTac += nTac; t0 = sw.Elapsed.TotalSeconds; }
                        if (useLeanTac) sKTacW(stream, new KernelConfig(nTac, 32), dT, dK, wctx, sb, nTac, dupFlag);
                        else sKTac(stream, new KernelConfig(nTac, 32), dT, dK, wctx, sb, nTac);
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTTac += t1 - t0; t0 = t1; }
                        launchesOut++;
                    }

                    // Phase 4-6 (Wiring + UWIR + TurnPost) — ZERO host sync after TurnPost!
                    int nWireTotal = nWire + nTac;
                    if (nWireTotal > 0)
                    {
                        if (prof) { pSumWire += nWireTotal; t0 = sw.Elapsed.TotalSeconds; }
                        if (wireParOn && nWireTotal <= WireParMaxB)
                        {
                            int partP = nWireTotal <= 8 ? 8 : (nWireTotal <= 16 ? 4 : 2);
                            sKWireScanPart(stream, new KernelConfig(nWireTotal * partP, 32), dT, wctx, sb, nWireTotal, partP);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTWirePack += t1 - t0; t0 = t1; }
                            sKWireMergeSmall(stream, new KernelConfig(nWireTotal, 32), dT, wctx, sb, nWireTotal, partP);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTWireGemm += t1 - t0; t0 = t1; }
                            sKTurnPost(stream, new KernelConfig(nWireTotal, 32), dT, dK, dB, dRuns, dStat, qPreNext, sb, -1);
                            launchesOut += 3;
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); pTPost += sw.Elapsed.TotalSeconds - t0; }
                        }
                        else if (nWireTotal <= smallB)
                        {
                            sKWirePack(stream, new KernelConfig(nWireTotal, 32), dT, wctx, sb, nWireTotal);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTWirePack += t1 - t0; t0 = t1; }
                            sKUwirSmall(stream, new KernelConfig(nWireTotal, 32), wctx, sb, -1, dQPost.View, C_Post);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTWireGemm += t1 - t0; t0 = t1; }
                            sKTurnPost(stream, new KernelConfig(nWireTotal, 32), dT, dK, dB, dRuns, dStat, qPreNext, sb, -1);
                            launchesOut += 3;
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); pTPost += sw.Elapsed.TotalSeconds - t0; }
                        }
                        else
                        {
                            sKWirePack(stream, new KernelConfig(nWireTotal, 32), dT, wctx, sb, nWireTotal);
                            launchesOut++;
                            ReadCounters(cudaAcc, stream);
                            if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTWirePack += t1 - t0; t0 = t1; }

                            int nUwirB = sPinCnt[C_UwirB];
                            int nUwirC = sPinCnt[C_UwirC];
                            int nPost = sPinCnt[C_Post];

                            if (nUwirB > 0 && nUwirC > 0)
                            {
                                if (prof) { pSumUwirB += nUwirB; pSumUwirC += nUwirC; t0 = sw.Elapsed.TotalSeconds; }
                                ExecuteUwirGemmsAndFinalize(stream, cublas, wctx, wireWeightsPtr, sb, nUwirB, nUwirC, useTf32, dQPost.View, C_Post);
                                if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTWireGemm += t1 - t0; t0 = t1; }
                                launchesOut++;
                            }

                            int nPostTotal = nPost + nUwirB;
                            if (nPostTotal > 0)
                            {
                                if (prof) t0 = sw.Elapsed.TotalSeconds;
                                sKTurnPost(stream, new KernelConfig(nPostTotal, 32), dT, dK, dB, dRuns, dStat, qPreNext, sb, nPostTotal);
                                launchesOut++;
                                if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); pTPost += sw.Elapsed.TotalSeconds - t0; }
                            }
                        }
                    }

                    if (prof && iterNPre <= 32) pTSmallTotal += sw.Elapsed.TotalSeconds - iterT0;

                    nextMaxPre = nRrJob + nWireTotal;
                    preBank ^= 1;

                    if (tailThresh > 0 && nextMaxPre <= tailThresh)
                    {
                        DrainSmallTail(ref nextMaxPre, ref preBank, ref launchesOut);
                        break;
                    }

                    // Rollover counters and launch NEXT TurnPre immediately with NO TurnPost host-sync!
                    if (prof) t0 = sw.Elapsed.TotalSeconds;
                    ArrayView<int> qPreNextCur = preBank == 0 ? dQPreA.View : dQPreB.View;
                    sKRollCnt(stream, new KernelConfig(1, 32), sb, -1);
                    sKTurnPre(stream, new KernelConfig(nextMaxPre, 32), dT, dK, dB, dRuns, dStat, qPreNextCur, -1, (preBank ^ 1) | preDupBit, wctx, sb);
                    launchesOut++;
                    ReadCounters(cudaAcc, stream);
                    if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTPre += t1 - t0; t0 = t1; }
                }
            }

            if (doneEvent != null && doneEvent.Valid)
                doneEvent.Record(stream);
            else
                Gpu.SynchronizeStream(cudaAcc, stream);
        }

        /// <summary>
        /// Starts SplitUwir on <paramref name="stream"/> asynchronously on a dedicated persistent background CUDA thread
        /// so the caller can run World kernels (RunWorldOnce) concurrently on DefaultStream with true 2-stream overlap!
        /// Returns null on fallback (Off / non-CUDA / cuBLAS unavailable / wctx.mode==0).
        /// </summary>
        public static SplitCombatHandle BeginExecuteCombatGroupAsync(
            Accelerator acc,
            AcceleratorStream stream,
            ArrayView<int> dT,
            ArrayView<ulong> dK,
            ArrayView<int> dB,
            ArrayView<RunSt> dRuns,
            ArrayView<int> qInit,
            int initCnt,
            ArrayView<int> dCO,
            ArrayView<int> dStat,
            WireCtx wctx,
            IntPtr wireWeightsPtr,
            bool serve,
            bool cmbTime,
            Gpu.CudaEvent waitBeforeStart = null,
            Gpu.CudaEvent doneEvent = null)
        {
            var mode = ParseMode();
            if (mode == SplitUwirMode.Off || wctx.mode == 0 || wireWeightsPtr == IntPtr.Zero || initCnt <= 0)
                return null;
            if (!(acc is CudaAccelerator cudaAcc) || !CuBlasNative.IsAvailable)
                return null;

            WaitActiveAsyncIfAny();

            int dummyHits = 0, dummyTot = 0;
            EnsureInitialized(acc, serve, ref dummyHits, ref dummyTot);
            if (sInitFailed || !sKernelsLoaded)
                return null;

            Gpu.SetCurrentContext(cudaAcc);
            cudaAcc.Bind();
            var cublas = CuBlasNative.GetOrCreateStreamHandle(cudaAcc, stream, CombatCublasTag);
            if (cublas == null || !cublas.Valid)
                return null;
            sCombatCublas = cublas;

            EnsureCapacity(acc, initCnt);

            var handle = new SplitCombatHandle { InitCount = initCnt };
            sPendingWork = new SplitCombatWork
            {
                CudaAcc = cudaAcc,
                Stream = stream,
                Cublas = cublas,
                dT = dT,
                dK = dK,
                dB = dB,
                dRuns = dRuns,
                qInit = qInit,
                InitCnt = initCnt,
                dStat = dStat,
                Wctx = wctx,
                WireWeightsPtr = wireWeightsPtr,
                UseTf32 = mode == SplitUwirMode.Tf32,
                WaitBeforeStart = waitBeforeStart,
                DoneEvent = doneEvent,
                Handle = handle,
            };
            sActiveHandle = handle;
            EnsureWorkerThreadStarted();
            sWorkerWake.Set();
            return handle;
        }

        public static bool TryExecuteCombatGroup(
            Accelerator acc,
            AcceleratorStream stream,
            ArrayView<int> dT,
            ArrayView<ulong> dK,
            ArrayView<int> dB,
            ArrayView<RunSt> dRuns,
            ArrayView<int> qInit,
            int initCnt,
            ArrayView<int> dCO,
            ArrayView<int> dStat,
            WireCtx wctx,
            IntPtr wireWeightsPtr,
            bool serve,
            bool cmbTime,
            out int launchesOut,
            out int combatsOut)
        {
            launchesOut = 0;
            combatsOut = 0;

            var mode = ParseMode();
            if (mode == SplitUwirMode.Off || wctx.mode == 0 || wireWeightsPtr == IntPtr.Zero || initCnt <= 0)
                return false;
            if (!(acc is CudaAccelerator cudaAcc) || !CuBlasNative.IsAvailable)
                return false;

            WaitActiveAsyncIfAny();

            int dummyHits = 0, dummyTot = 0;
            EnsureInitialized(acc, serve, ref dummyHits, ref dummyTot);
            if (sInitFailed || !sKernelsLoaded)
                return false;

            Gpu.SetCurrentContext(cudaAcc);
            cudaAcc.Bind();
            var cublas = CuBlasNative.GetOrCreateStreamHandle(cudaAcc, stream, CombatCublasTag);
            if (cublas == null || !cublas.Valid)
                return false;
            sCombatCublas = cublas;

            EnsureCapacity(acc, initCnt);
            ExecuteCombatWaveCore(
                cudaAcc, stream, cublas,
                dT, dK, dB, dRuns, qInit, initCnt, dStat,
                wctx, wireWeightsPtr, mode == SplitUwirMode.Tf32, doneEvent: null,
                out launchesOut, out combatsOut);
            return true;
        }
    }
}
