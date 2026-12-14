// お金の軸の CPU の側: 登録・Triggers・表と見張り・突き合わせの持たせ方 (--items gold)・本物の側の準備。
using System;
using System.Collections.Generic;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxGold
    {
        public static bool On;

        public static void Register()
        {
            ItemReg.Add(Sword,   ItemIds.GoldenKingSword);
            ItemReg.Add(Blast,   ItemIds.GoldBlastPrize);
            ItemReg.Add(Lucky,   ItemIds.GoldLuckyCoin);
            ItemReg.Add(Sample,  ItemIds.LinkSampleBox);
            ItemReg.Add(Receipt, ItemIds.MacroReceipt);
            ItemReg.Add(Abacus,  ItemIds.MacroAbacus);
            ItemReg.Add(Scale,   ItemIds.GoldScale);
            ItemReg.Add(Wax,     "黄金色の封蝋");
            ItemReg.Add(Token,   ItemIds.TrialTossToken);
            ItemReg.Add(Dish,    ItemIds.GoldCoinDish);
            ItemReg.Add(Pass,    ItemIds.MacroPass);
            ItemReg.Add(Letter,  ItemIds.MacroLetter);
        }

        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Sword:   return new[] { PST.OnPreDealDamage };
                case Blast:   return new[] { PST.OnBattleEnd };
                case Lucky:   return new[] { PST.OnWired };
                case Sample:  return new[] { PST.OnBattleStart, PST.OnBattleEnd };
                case Receipt: return new[] { PST.OnPostRoll };
                case Abacus:  return new[] { PST.OnTurnStart };
                default:      return new PST[0];
            }
        }

        public static void Tables(int[] it, RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の axis=="金" と 1 対 1 照合
            var ids = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
            {
                if (e.GetProperty("category").GetString() == "Passive"
                    && e.TryGetProperty("axis", out var ax) && ax.ValueKind == System.Text.Json.JsonValueKind.String
                    && ax.GetString() == "金")
                    ids.Add(e.GetProperty("id").GetString());
            }
            for (int c = Band.Gold; c < Band.General; c++)
                if (ItemReg.Id[c] != null && !ids.Remove(ItemReg.Id[c]))
                    throw new Exception("金でない品を金の帯に登録した: " + ItemReg.Id[c]);
            if (ids.Count > 0) throw new Exception("金の品で移していない物: " + string.Join(",", ids));

            // 見張り: FnvSampleBox と SampleBoxPoolCount
            ulong fnv = SimTables.Fnv("link.sampleBox");
            if (fnv != FnvSampleBox) throw new Exception($"FnvSampleBox 不一致: {fnv:X} != {FnvSampleBox:X}");
            int poolCnt = Consumables.SampleBoxLendPool.Length;
            if (poolCnt != SampleBoxPoolCount) throw new Exception($"SampleBoxPoolCount 不一致: {poolCnt} != {SampleBoxPoolCount}");
        }

        public static bool Pool(string mode, int[] it)
        {
            if (mode != "gold" && mode != "gold+") return false;
            On = true;
            it[TI.I_Mode] = 1;
            // 戦闘内 6 品すべてを候補に入れる (網羅 0 なしを検証)
            for (int c = Sword; c <= Abacus; c++) ItemReg.AddPool(it, c);
            return true;
        }

        /// <summary>本物の側 (RefHarness): 戦闘前に金の軸が読む RunState 欄を GPU と同じ式で詰める。</summary>
        public static void RefBegin(int c, RunState run)
        {
            bool any = false;
            for (int code = Sword; code <= Abacus; code++)
                if (run.ownedPassiveItems.Contains(ItemReg.Id[code])) { any = true; break; }
            if (!any) { run.coins = 0; run.coinsSpent = 0; run.swordShopSpent = 0; run.receiptRemovals = 0; run.abacusStacks = 0; return; }
            run.coins           = SeedCoins(c);
            run.coinsSpent      = SeedSpent(c);
            run.swordShopSpent  = SeedSpent(c);
            run.receiptRemovals = SeedReceipt(c);
            run.abacusStacks    = SeedAbacus(c);
        }
    }
}
