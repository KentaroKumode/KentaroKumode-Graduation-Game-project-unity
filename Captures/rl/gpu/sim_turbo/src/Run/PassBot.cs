// 段取り 5 (流れ F): 秘宝の選び方の BOT (BotHooks.cs の ChooseOrSkip・WantsPassive・ChooseByBuyScore・ChooseLowestBuyScore・CursePenalty と
// LearnedPriorityProvider.BuyScore = PowerScore − 重なりの罰 (ComputeRedundancyPenalty) × StepPerTier・剣の舞 3 枚で 100)。
// 寄せる軸 (AxisFocus)・禁止の品 (BanIds)・Ultra は移していない (PassBotTables.Check の見張り)。 乱数は引かない。 すべてインライン。
// 提示の並びは 16 bit × 4 を 2 語 (o0・o1 = 8 品まで)。
using System;
using System.Collections.Generic;
using ILGPU;
using GameLoop;
using AutoTest;

namespace GpuSim
{
    public static class PBI
    {
        public const int SkillsPer = 8;                 // 品ごとの技の数の上限 (超えたら起動時に止める)
        public const int ItemStride = 2 + SkillsPer;    // [PowerScore bits, 技の数, 技の番号 × 8]
        public const int H_StepBits = 0, H_DanceTop = 1, H_CurseTiersBits = 2, H_OItems = 3, H_ODice = 4, H_N = 8;
    }

    public static class PassBotTables
    {
        public static int[] PT;

        static int SkillId(Dictionary<string, int> map, string n) { if (!map.TryGetValue(n, out int v)) map[n] = v = map.Count + 1; return v; }

        static void PutSkills(List<int> buf, int o, ItemSystem.CompleteItemData d, Dictionary<string, int> map, string who)
        {
            int k = 0;
            if (d?.passiveSkills != null)
                foreach (var ps in d.passiveSkills)
                {
                    if (string.IsNullOrEmpty(ps.internalName)) continue;
                    if (k >= PBI.SkillsPer) throw new Exception("PassBot: 技が " + PBI.SkillsPer + " を超える品: " + who);
                    buf[o + 2 + k++] = SkillId(map, ps.internalName);
                }
            buf[o + 1] = k;
        }

        public static void Build()
        {
            var db = ItemSystem.ItemDatabase.Instance;
            var RT = RunTables.RT;
            int nItems = RT[RTI.N_Items], nDice = RT[RTI.N_Dice];
            var buf = new List<int>(new int[PBI.H_N]);
            var map = new Dictionary<string, int>();
            buf[PBI.H_StepBits] = BitConverter.SingleToInt32Bits(LearnedPriorityProvider.StepPerTier);
            buf[PBI.H_CurseTiersBits] = BitConverter.SingleToInt32Bits(BotHooks.CursePenaltyTiers);
            buf[PBI.H_DanceTop] = BitConverter.SingleToInt32Bits(100f);
            buf[PBI.H_OItems] = buf.Count;
            buf.AddRange(new int[(nItems + 1) * PBI.ItemStride]);
            for (int id = 1; id <= nItems; id++)
            {
                string name = RunTables.NameByItemId[id];
                int o = buf[PBI.H_OItems] + id * PBI.ItemStride;
                buf[o] = BitConverter.SingleToInt32Bits(LearnedPriorityProvider.PowerScore(name));
                PutSkills(buf, o, db.GetItem(name), map, name);
            }
            buf[PBI.H_ODice] = buf.Count;
            buf.AddRange(new int[nDice * PBI.ItemStride]);
            for (int d = 0; d < nDice; d++)
            {
                string name = RunTables.NameByDieId[d];
                PutSkills(buf, buf[PBI.H_ODice] + d * PBI.ItemStride, db.GetItem(name), map, name);
            }
            PT = buf.ToArray();
        }

        /// <summary>写した前提の見張り (ランの頭)。</summary>
        public static void Check()
        {
            if (!string.IsNullOrEmpty(BotHooks.AxisFocus)) throw new Exception("AxisFocus (軸に寄せる方策) は移していない");
            if (BotHooks.BanIds.Count > 0) throw new Exception("BanIds (禁止の品) は移していない");
            // [まとめ 9] Ultra の口は UltraCtx (mode) で選ぶ。 本物の UltraMacroPolicy.Active (wiringSkill = Ultra の道) は使わず、 RL の口 (RlBridge.Local) と同じにする
            if (LearnedPriorityProvider.SampleBonusEnabled) throw new Exception("探索の加点は移していない (PowerScore を表にした前提)");
        }
    }

    public static class PassBot
    {
        static float Pf(ArrayView<int> PT, int i) => Interop.IntAsFloat((uint)PT[i]);

        public static int OfferAt(ulong o0, ulong o1, int i) => (int)(((i < 4 ? o0 : o1) >> ((i & 3) * 16)) & 0xFFFFUL);

        /// <summary>技 k を、 持ち物 (武器・賽・所持の秘宝) から id を 1 つだけ除いた物のどれかが持つか (CollectFiringSkillIdsExcluding)。</summary>
        static bool Fires(ref RunSt s, int skill, int exclId, ArrayView<int> RT, ArrayView<int> PT)
        {
            int oi = PT[PBI.H_OItems];
            // 並び: 武器 → 賽 → 所持の秘宝 (最初に出会った exclId を 1 つだけ除く)。 除く位置を先に決める (輪の中で旗を書き換える形は GPU で食い違った)
            int w = s.equippedWeaponId;
            bool skipW = w > 0 && w == exclId;
            int skipFx = -1;
            if (!skipW) for (int i = 0; i < s.nfx; i++) if (RunStOps.GetFx(ref s, i) == exclId) { skipFx = i; break; }
            bool hit = false;
            if (w > 0 && !skipW) { int o = oi + w * PBI.ItemStride; for (int k = 0; k < PT[o + 1]; k++) if (PT[o + 2 + k] == skill) hit = true; }
            if (s.equippedDiceId >= 0)
            {
                int od = PT[PBI.H_ODice] + s.equippedDiceId * PBI.ItemStride;
                for (int k = 0; k < PT[od + 1]; k++) if (PT[od + 2 + k] == skill) hit = true;
            }
            for (int i = 0; i < s.nfx; i++)
            {
                if (i == skipFx) continue;
                int o = oi + RunStOps.GetFx(ref s, i) * PBI.ItemStride;
                for (int k = 0; k < PT[o + 1]; k++) if (PT[o + 2 + k] == skill) hit = true;
            }
            return hit;
        }

        /// <summary>SwordDanceSet.OwnedCount (4 枚の剣の舞のうち持っている数・〈無銘の剣舞譜〉は数えない)。</summary>
        static int DanceOwned(ref RunSt s, ArrayView<int> RT)
        {
            int c = 0;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance0])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance1])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance2])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance3])) c++;
            return c;
        }

        /// <summary>LearnedPriorityProvider.BuyScore (状態つき)。</summary>
        public static float BuyScore(ref RunSt s, int id, ArrayView<int> RT, ArrayView<int> PT)
        {
            if (id <= 0) return 0f;
            int io = RT[RTI.O_Items] + id * RTI.ItemStride;
            if ((RT[io + RTI.IF_Flags] & RTI.FlagDance) != 0 && DanceOwned(ref s, RT) >= 3) return Pf(PT, PBI.H_DanceTop);
            int o = PT[PBI.H_OItems] + id * PBI.ItemStride;
            float ps = Pf(PT, o);
            int total = PT[o + 1], red = 0;
            for (int k = 0; k < total; k++) if (Fires(ref s, PT[o + 2 + k], id, RT, PT)) red++;
            // 重なりの罰 0 / 1 / 2 (入れ子の三項は使わない)
            float pen = 0f;
            if (total > 0 && red >= total) pen = 2f;
            else if (total > 0 && red > 0) pen = 1f;
            return FX.Sub(ps, FX.Mul(pen, Pf(PT, PBI.H_StepBits)));
        }

        public static float CursePenalty(ref RunSt s, int id, ArrayView<int> PT)
            => RunStOps.IsCursed(ref s, id) ? FX.Mul(Pf(PT, PBI.H_CurseTiersBits), Pf(PT, PBI.H_StepBits)) : 0f;

        /// <summary>BotHooks.WantsPassive (寄せる軸なし)。</summary>
        public static bool WantsPassive(ref RunSt s, int id, ArrayView<int> RT)
        {
            int io = RT[RTI.O_Items] + id * RTI.ItemStride;
            int ax = RT[io + RTI.IF_Axis];
            if (RT[io + RTI.IF_Cat] != 0 || ax < 1 || ax > 8) return true;
            int first = 0, second = 0, held = 0, mine = 0;
            for (int a = 1; a <= 8; a++)
            {
                int n = LootPool.CountAxisOwned(ref s, a, RT);
                if (a == ax) mine = n;
                if (n <= 0) continue;
                held++;
                if (n > first) { second = first; first = n; } else if (n > second) second = n;
            }
            if (held < 2) return true;
            if (RT[io + RTI.IF_Rarity] == 0 && mine < first && RunStOps.Owns(ref s, RT[RTI.ID_GoldCoinDish])) return false;
            return mine >= second;
        }

        /// <summary>BotHooks.ChooseOrSkip。 −1 = 見送り換金。 Super (u.mode == 0) は深さ 5 以降で道中専用品 (FlagDeadVesca) を見送る。</summary>
        public static int ChooseOrSkip(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> PT, int sg, UltraCtx u)
        {
            bool skipDeadVesca = u.mode == 0 && s.depth >= 5;
            int ib = RT[RTI.O_Items];
            int best = -1; float bestScore = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int id = OfferAt(o0, o1, i);
                if (!WantsPassive(ref s, id, RT)) continue;
                if (skipDeadVesca && id > 0 && (RT[ib + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDeadVesca) != 0) continue;
                float sc = FX.Sub(BuyScore(ref s, id, RT, PT), CursePenalty(ref s, id, PT));
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            if (u.mode != 0 && n > 0) return UltraGpu.Offer(ref s, o0, o1, n, best, sg, RT, PT, u);   // [まとめ 9] BotHooks.cs:183 (RlChooseOffer)
            return best;
        }

        /// <summary>BotHooks.ChooseByBuyScore (開幕の品)。</summary>
        public static int ChooseByBuyScore(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> PT)
        {
            int best = 0; float bestScore = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int id = OfferAt(o0, o1, i);
                float sc = FX.Sub(BuyScore(ref s, id, RT, PT), CursePenalty(ref s, id, PT));
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            return best;
        }

        /// <summary>BotHooks.ChooseLowestBuyScore (交換で差し出す品)。</summary>
        public static int ChooseLowestBuyScore(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> PT)
        {
            if (s.phase != (int)GameManager.GamePhase.ExchangeTile) return 0;
            int best = 0; float bestScore = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                float sc = BuyScore(ref s, OfferAt(o0, o1, i), RT, PT);
                if (sc < bestScore) { bestScore = sc; best = i; }
            }
            return best;
        }
    }
}
