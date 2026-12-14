// 段取り 5 (流れ C): 秘宝・端子の抽選プール (AxisPool / RarityWeightedPicker / RollTerminals / 見送り換金)。
// ILGPU 1.5.3 互換 (fixed 配列・stackalloc・NoInlining 禁止・ビット集合 512/128 bit で構築)。
using System;
using System.Runtime.CompilerServices;
using ILGPU;

namespace GpuSim
{
    public struct BitSet512
    {
        public ulong w0, w1, w2, w3, w4, w5, w6, w7;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Get(ref BitSet512 b, int id)
        {
            if (id <= 0 || id >= 512) return false;
            ulong bit = 1UL << (id & 63);
            return (id >> 6) switch
            {
                0 => (b.w0 & bit) != 0, 1 => (b.w1 & bit) != 0, 2 => (b.w2 & bit) != 0, 3 => (b.w3 & bit) != 0,
                4 => (b.w4 & bit) != 0, 5 => (b.w5 & bit) != 0, 6 => (b.w6 & bit) != 0, _ => (b.w7 & bit) != 0
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Set(ref BitSet512 b, int id)
        {
            if (id <= 0 || id >= 512) return;
            ulong bit = 1UL << (id & 63);
            switch (id >> 6)
            {
                case 0: b.w0 |= bit; break; case 1: b.w1 |= bit; break;
                case 2: b.w2 |= bit; break; case 3: b.w3 |= bit; break;
                case 4: b.w4 |= bit; break; case 5: b.w5 |= bit; break;
                case 6: b.w6 |= bit; break; default: b.w7 |= bit; break;
            }
        }

        public static bool Any(ref BitSet512 b) => (b.w0 | b.w1 | b.w2 | b.w3 | b.w4 | b.w5 | b.w6 | b.w7) != 0UL;

        public static int Count(ref BitSet512 b, int maxId)
        {
            int c = 0;
            for (int id = 1; id <= maxId; id++) if (Get(ref b, id)) c++;
            return c;
        }

        public static int Nth(ref BitSet512 b, int k, int maxId)
        {
            int c = 0;
            for (int id = 1; id <= maxId; id++)
            {
                if (!Get(ref b, id)) continue;
                if (c == k) return id;
                c++;
            }
            return 0;
        }
    }

    public struct BitSet128
    {
        public ulong w0, w1;

        public static bool Get(ref BitSet128 b, int id)
        {
            if (id < 0 || id >= 128) return false;
            return ((id < 64 ? b.w0 : b.w1) & (1UL << (id & 63))) != 0UL;
        }

        public static void Set(ref BitSet128 b, int id)
        {
            if (id < 0 || id >= 128) return;
            if (id < 64) b.w0 |= 1UL << id; else b.w1 |= 1UL << (id - 64);
        }

        public static void Clear(ref BitSet128 b, int id)
        {
            if (id < 0 || id >= 128) return;
            if (id < 64) b.w0 &= ~(1UL << id); else b.w1 &= ~(1UL << (id - 64));
        }
    }

    public static class LootPool
    {
        public const float AxisShare = 0.8f;
        public const float FocusWeight = 4f;

        public static bool IsRankedAxis(int axId) => axId >= 1 && axId <= 8;

        public static bool AxisOpen(ref RunSt s, int axId)
            => !IsRankedAxis(axId) || s.lockCount < 4 || RunStOps.HasLockedAxis(ref s, axId);

        public static bool AxisRerollAllowed(ref RunSt s, int axId)
            => axId == RTI.AxisGold || RunStOps.HasLockedAxis(ref s, axId);

        public static int CountAxisOwned(ref RunSt s, int axId, ArrayView<int> RT)
        {
            if (axId <= 0) return 0;
            int itemBase = RT[RTI.O_Items];
            int c = 0;
            for (int i = 0; i < s.nfx; i++)
            {
                int id = RunStOps.GetFx(ref s, i);
                if (id > 0 && RT[itemBase + id * RTI.ItemStride + RTI.IF_Axis] == axId) c++;
            }
            return c;
        }

        public static int SwordDanceOwnedCount(ref RunSt s, ArrayView<int> RT)
        {
            if (RunStOps.Owns(ref s, RT[RTI.ID_SwordDanceFinale])) return 4;
            int c = 0;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance0])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance1])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance2])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance3])) c++;
            return c;
        }

        public static int SkipGold(int rarity)
            => rarity == 0 ? 8 : rarity == 1 ? 12 : rarity == 2 ? 18 : rarity >= 3 ? 25 : 8;

        /// <summary>AxisPool.Narrow (2 段階の軸均等の抽選の第 1 段)。 乱数 cat / ax を必ず 1 回ずつ引く。</summary>
        public static BitSet512 AxisNarrow(ref RunSt s, BitSet512 pool, int catKey, int axKey, int focusAxis, bool forceFocus,
            ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nItems = RT[RTI.N_Items];
            int itemBase = RT[RTI.O_Items];
            int outsideCount = 0;
            int outFocusCount = 0;
            int axisMask = 0;

            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                int ax = RT[itemBase + id * RTI.ItemStride + RTI.IF_Axis];
                if (!IsRankedAxis(ax))
                {
                    outsideCount++;
                    if (focusAxis > 0 && !IsRankedAxis(focusAxis) && ax == focusAxis) outFocusCount++;
                }
                else if (AxisOpen(ref s, ax))
                {
                    axisMask |= 1 << (ax - 1);
                }
            }

            float cat = RunRng.Value(ref s.rng, RKTable, catKey);
            float axR = RunRng.Value(ref s.rng, RKTable, axKey);

            int pickMode = 0;   // 0 = outside, 1 = outFocus, 2 = ranked axis
            int pickAx = 0;

            if (forceFocus && focusAxis > 0)
            {
                if (IsRankedAxis(focusAxis) && (axisMask & (1 << (focusAxis - 1))) != 0)
                {
                    pickMode = 2; pickAx = focusAxis;
                }
                else if (!IsRankedAxis(focusAxis) && outFocusCount > 0)
                {
                    pickMode = 1; pickAx = focusAxis;
                }
                else
                {
                    // 通常抽選へフォールバック
                    bool wantAxis = axisMask != 0 && (cat < AxisShare || outsideCount == 0);
                    if (!wantAxis)
                    {
                        if (outFocusCount > 0 && axR * (outsideCount + (FocusWeight - 1f) * outFocusCount) < FocusWeight * outFocusCount)
                        { pickMode = 1; pickAx = focusAxis; }
                        else pickMode = 0;
                    }
                    else
                    {
                        pickMode = 2;
                        pickAx = PickRankedAxis(axisMask, focusAxis, axR);
                    }
                }
            }
            else
            {
                bool wantAxis = axisMask != 0 && (cat < AxisShare || outsideCount == 0);
                if (!wantAxis)
                {
                    if (outFocusCount > 0 && axR * (outsideCount + (FocusWeight - 1f) * outFocusCount) < FocusWeight * outFocusCount)
                    { pickMode = 1; pickAx = focusAxis; }
                    else pickMode = 0;
                }
                else
                {
                    pickMode = 2;
                    pickAx = PickRankedAxis(axisMask, focusAxis, axR);
                }
            }

            BitSet512 res = default;
            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                int ax = RT[itemBase + id * RTI.ItemStride + RTI.IF_Axis];
                if (pickMode == 0)
                {
                    if (!IsRankedAxis(ax)) BitSet512.Set(ref res, id);
                }
                else if (pickMode == 1)
                {
                    if (!IsRankedAxis(ax) && ax == pickAx) BitSet512.Set(ref res, id);
                }
                else
                {
                    if (ax == pickAx) BitSet512.Set(ref res, id);
                }
            }
            return res;
        }

        private static int PickRankedAxis(int axisMask, int focusAxis, float axR)
        {
            float total = 0f;
            for (int a = 1; a <= 8; a++)
                if ((axisMask & (1 << (a - 1))) != 0)
                    total += (a == focusAxis ? FocusWeight : 1f);
            float r = axR * total;
            int pick = 0;
            for (int a = 1; a <= 8; a++)
            {
                if ((axisMask & (1 << (a - 1))) == 0) continue;
                pick = a;
                r -= (a == focusAxis ? FocusWeight : 1f);
                if (r < 0f) break;
            }
            return pick;
        }

        /// <summary>RarityWeightedPicker.Pick (minRarity = -1 で制限なし, rarityBias = 0 で素の重み)。</summary>
        public static int RarityPick(ref RunSt s, BitSet512 pool, int minRarity, float rarityBias,
            ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nItems = RT[RTI.N_Items];
            int itemBase = RT[RTI.O_Items];
            BitSet512 filt = default;
            int filtCnt = 0;
            int availMask = 0;

            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                int rar = RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity];
                if (minRarity >= 0 && rar < minRarity) continue;
                BitSet512.Set(ref filt, id);
                filtCnt++;
                if (rar >= 0 && rar < 8) availMask |= 1 << rar;
            }
            if (filtCnt == 0) return 0;

            float w0 = Biased(0.54f, rarityBias);
            float w1 = Biased(0.35f, rarityBias);
            float w2 = Biased(0.10f, rarityBias);
            float w3 = Biased(0.01f, rarityBias);

            float total = 0f;
            if ((availMask & 1) != 0) total += w0;
            if ((availMask & 2) != 0) total += w1;
            if ((availMask & 4) != 0) total += w2;
            if ((availMask & 8) != 0) total += w3;

            if (total <= 0f)
                return BitSet512.Nth(ref filt, RunRng.Range(ref s.rng, RKTable, RK.Rwp2, 0, filtCnt), nItems);

            float r = RunRng.Value(ref s.rng, RKTable, RK.Rwp1) * total;
            int chosen = 0;
            for (int rar = 0; rar < 4; rar++)
            {
                if ((availMask & (1 << rar)) == 0) continue;
                float w = rar == 0 ? w0 : rar == 1 ? w1 : rar == 2 ? w2 : w3;
                r -= w;
                if (r <= 0f) { chosen = rar; break; }
            }

            BitSet512 byTier = default;
            int tierCnt = 0;
            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref filt, id)) continue;
                if (RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity] == chosen)
                { BitSet512.Set(ref byTier, id); tierCnt++; }
            }
            if (tierCnt == 0)
                return BitSet512.Nth(ref filt, RunRng.Range(ref s.rng, RKTable, RK.Rwp3, 0, filtCnt), nItems);
            return BitSet512.Nth(ref byTier, RunRng.Range(ref s.rng, RKTable, RK.Rwp4, 0, tierCnt), nItems);
        }

        internal static float Biased(float w, float bias)
        {
            if (bias <= 0f) return w;
            float b = bias > 1f ? 1f : bias;
            return MathF.Pow(w, 1f - b);
        }

        /// <summary>GameManager.RollTerminals (重複なしで最大 4 枚引く)。 filterMode: 0=all, 1=non-rare, 2=rare-only。</summary>
        public static int RollTerminals(ref RunSt s, int n, int filterMode, BitSet128 exclude, float rareWeight,
            int rngKey, int focusAxis, ArrayView<int> RT, ArrayView<ulong> RKTable,
            out int r0, out int r1, out int r2, out int r3)
        {
            r0 = r1 = r2 = r3 = -1;
            int nTerms = RT[RTI.N_Terms];
            int termBase = RT[RTI.O_Terms];

            BitSet128 avail = default;
            int availCnt = 0;
            for (int tid = 0; tid < nTerms; tid++)
            {
                if (BitSet128.Get(ref exclude, tid)) continue;
                int fl = RT[termBase + tid * RTI.TermStride + RTI.TF_Flags];
                if ((fl & (RTI.TFlagBasic | RTI.TFlagUpgraded | RTI.TFlagRetired)) != 0) continue;
                bool isRare = (fl & RTI.TFlagRare) != 0;
                if (filterMode == 1 && isRare) continue;
                if (filterMode == 2 && !isRare) continue;
                int ax = RT[termBase + tid * RTI.TermStride + RTI.TF_Axis];
                if (!AxisOpen(ref s, ax)) continue;
                BitSet128.Set(ref avail, tid);
                availCnt++;
            }

            int resCnt = 0;
            while (resCnt < n && availCnt > 0)
            {
                float total = 0f;
                int lastTid = -1;
                for (int tid = 0; tid < nTerms; tid++)
                {
                    if (!BitSet128.Get(ref avail, tid)) continue;
                    total += TermWeight(ref s, tid, rareWeight, focusAxis, RT);
                    lastTid = tid;
                }
                float r = RunRng.Value(ref s.rng, RKTable, rngKey) * total;
                int pick = lastTid;
                int seen = 0;
                for (int tid = 0; tid < nTerms; tid++)
                {
                    if (!BitSet128.Get(ref avail, tid)) continue;
                    seen++;
                    if (seen >= availCnt) { pick = tid; break; }
                    r -= TermWeight(ref s, tid, rareWeight, focusAxis, RT);
                    if (r < 0f) { pick = tid; break; }
                }
                if (resCnt == 0) r0 = pick;
                else if (resCnt == 1) r1 = pick;
                else if (resCnt == 2) r2 = pick;
                else r3 = pick;
                resCnt++;
                BitSet128.Clear(ref avail, pick);
                availCnt--;
            }
            return resCnt;
        }

        private static float TermWeight(ref RunSt s, int tid, float rareWeight, int focusAxis, ArrayView<int> RT)
        {
            int o = RT[RTI.O_Terms] + tid * RTI.TermStride;
            int fl = RT[o + RTI.TF_Flags];
            int ax = RT[o + RTI.TF_Axis];
            float wt = 1f;
            if (ax > 0)
            {
                int depth = CountAxisOwned(ref s, ax, RT);
                wt = depth <= 0 ? 0.3f : 1f + 0.5f * depth;
            }
            if ((fl & RTI.TFlagRare) != 0) wt *= rareWeight;
            if (focusAxis > 0 && ax == focusAxis) wt *= FocusWeight;
            return wt;
        }
    }
}
