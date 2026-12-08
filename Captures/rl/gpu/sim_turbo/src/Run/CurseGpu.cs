// [F-run] 〈呪物の賽〉の提示の置き換え (CombatSystem.DiePassives.MaybeCurse・DiePassives.cs:64-80) の GPU 版。
//   乱数のキー "<key>.curse" / "<key>.curse.pick" は連番なし。 event は RunRngSt の 61/62、 ほかの 7 つは数えを RunSt.drv.cc* に持つ (RK.CurseStart〜)。
using ILGPU;

namespace GpuSim
{
    public static class CurseGpu
    {
        // 鍵の番号 (RK.CurseStart + 2 × 番号 = ".curse"・+ 1 = ".curse.pick")
        public const int KStart = 0, KBonus = 1, KTreasure = 2, KReward = 3, KRewardElite = 4, KRewardBoss = 5, KExchange = 6, KEvent = 7;

        static int GetC(ref DrvSt d, int k)
        {
            ulong w = (k >> 2) == 0 ? d.cc0 : (k >> 2) == 1 ? d.cc1 : (k >> 2) == 2 ? d.cc2 : d.cc3;
            return (int)((w >> ((k & 3) * 16)) & 0xFFFFUL);
        }
        static void SetC(ref DrvSt d, int k, int v)
        {
            int sh = (k & 3) * 16; ulong m = ~(0xFFFFUL << sh), b = (ulong)(uint)(v & 0xFFFF) << sh;
            int q = k >> 2;
            if (q == 0) d.cc0 = (d.cc0 & m) | b; else if (q == 1) d.cc1 = (d.cc1 & m) | b; else if (q == 2) d.cc2 = (d.cc2 & m) | b; else d.cc3 = (d.cc3 & m) | b;
        }
        static ulong Draw(ref RunSt s, ArrayView<ulong> RK, int key, int pick)
        {
            if (key == KEvent) return RunRng.Draw(ref s.rng, RK, pick == 0 ? GpuSim.RK.EventCurse : GpuSim.RK.EventCursePick);
            int k = key * 2 + pick, idx = GetC(ref s.drv, k);
            SetC(ref s.drv, k, idx + 1);
            return SimKernel.Draw(s.rng.salt, RK[GpuSim.RK.CurseStart + k], idx);
        }

        /// <summary>RarityWeightedPicker.LegendaryChance(pool, minRarity, bias)。</summary>
        public static float LegChance(ref BitSet512 pool, int minR, float bias, ArrayView<int> RT)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items], avail = 0;
            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                int r = RT[ib + id * RTI.ItemStride + RTI.IF_Rarity];
                if (minR >= 0 && r < minR) continue;
                if (r >= 0 && r < 8) avail |= 1 << r;
            }
            float total = 0f, leg = 0f;
            if ((avail & 1) != 0) total += LootPool.Biased(0.54f, bias);
            if ((avail & 2) != 0) total += LootPool.Biased(0.35f, bias);
            if ((avail & 4) != 0) total += LootPool.Biased(0.10f, bias);
            if ((avail & 8) != 0) { leg = LootPool.Biased(0.01f, bias); total += leg; }
            return total > 0f ? leg / total : 0f;
        }

        /// <summary>DiePassives.MaybeCurse。 戻り値 = 提示する品 (置き換えたら呪いの印を付けた LEGENDARY)。 pool = 軸で絞る前のプール・ex = 同じ提示の品 (alsoExclude)。</summary>
        public static int Maybe(ref RunSt s, int itemId, ref BitSet512 pool, float legChance, ref BitSet512 ex, int key, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            if (itemId <= 0) return itemId;
            RunStOps.SetCursed(ref s, itemId, false);   // 前の提示で呪いが付いて見送られた品が、 今度はふつうに出た
            if (s.equippedDiceId != RT[RTI.ID_CursedDie]) return itemId;
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            int o = ib + itemId * RTI.ItemStride;
            if (RT[o + RTI.IF_Cat] != 0 || RT[o + RTI.IF_Rarity] > (int)ItemSystem.ItemRarity.GOLD) return itemId;
            float v = (Draw(ref s, RK, key, 0) >> 40) / 16777216f;
            if (v >= CombatSystem.DiePassives.CursedChanceMul * legChance) return itemId;
            int cnt = 0;
            for (int id = 1; id <= nItems; id++) if (Leg(ref pool, ref ex, id, itemId, RT)) cnt++;
            if (cnt == 0) return itemId;
            int k = SimKernel.Range(0, cnt, Draw(ref s, RK, key, 1)), got = 0;
            for (int id = 1; id <= nItems && got == 0; id++) if (Leg(ref pool, ref ex, id, itemId, RT)) { if (k == 0) got = id; k--; }
            RunStOps.SetCursed(ref s, got, true);
            return got;
        }

        static bool Leg(ref BitSet512 pool, ref BitSet512 ex, int id, int itemId, ArrayView<int> RT)
        {
            if (id == itemId || !BitSet512.Get(ref pool, id) || BitSet512.Get(ref ex, id)) return false;
            int o = RT[RTI.O_Items] + id * RTI.ItemStride;
            return RT[o + RTI.IF_Cat] == 0 && RT[o + RTI.IF_Rarity] == (int)ItemSystem.ItemRarity.LEGENDARY;
        }
    }
}
