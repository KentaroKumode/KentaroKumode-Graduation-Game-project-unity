// 臨界の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (旗・BOT の定数) と見張り・突き合わせの持たせ方。
// 品の効き方は本物の関数・データから読む (旗 = HeatCore.ItemsOf・BOT の定数 = AutoRunner の private const)。 写しを持たない (DESIGN §2-1)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxHeat
    {
        /// <summary>OnRinkaiBurst を聞く品 (RaiseBurst → BurstExec が受け持つ物)。</summary>
        static readonly int[] BurstListeners = { Arsenal, Whetstone, Spanner, Wall, Mold };

        /// <summary>CPU: 番号 → 品の id (旗の品は ItemIds・クラスの品は SkillId = 品の id)。 SimTables が items.json の臨界の軸と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            ItemReg.Add(Stone, GameLoop.ItemIds.HeatStone); ItemReg.Add(Breastplate, GameLoop.ItemIds.HeatBreastplate); ItemReg.Add(Poker, GameLoop.ItemIds.HeatPoker);
            ItemReg.Add(Spanner, GameLoop.ItemIds.HeatSpanner); ItemReg.Add(Whetstone, GameLoop.ItemIds.HeatWhetstone); ItemReg.Add(Oven, GameLoop.ItemIds.HeatOven);
            ItemReg.Add(Primer, GameLoop.ItemIds.HeatPrimer); ItemReg.Add(Coal, GameLoop.ItemIds.HeatCoal); ItemReg.Add(Mold, GameLoop.ItemIds.HeatMold);
            ItemReg.Add(Ledger, GameLoop.ItemIds.HeatLedger); ItemReg.Add(Kettle, GameLoop.ItemIds.HeatKettle); ItemReg.Add(Spark, GameLoop.ItemIds.HeatSpark);
            ItemReg.Add(Ashen, GameLoop.ItemIds.HeatAshen); ItemReg.Add(Flint, GameLoop.ItemIds.HeatFlint); ItemReg.Add(Kiln, GameLoop.ItemIds.HeatKiln);
            ItemReg.Add(Pillar, GameLoop.ItemIds.HeatPillar);
            ItemReg.Add(Arsenal, new ArsenalCrate().SkillId); ItemReg.Add(Tinder, new DryTinderbox().SkillId); ItemReg.Add(Hearth, new HearthCloak().SkillId);
            ItemReg.Add(Boots, new PatchedBoots().SkillId); ItemReg.Add(Wall, new HeatWall().SkillId); ItemReg.Add(Second, SecondStrike.Id);
            ItemReg.Add(Tenkou, GameLoop.ItemIds.HeavenlyCraft); ItemReg.Add(Hope, new HopeShard().SkillId); ItemReg.Add(Fierce, FierceBlade.Id);
            ItemReg.Add(Lamp, HarmlessLamp.Id);
            // 旗と効果クラスの重なり (同じ品): 点火スパナ・荒砥・溢れ取りの鋳型・早沸かし釜・八日目の灰燼 は SkillId が ItemIds と同じであること
            if (new IgnitionSpanner().SkillId != GameLoop.ItemIds.HeatSpanner || new RoughWhetstone().SkillId != GameLoop.ItemIds.HeatWhetstone
                || new OverflowMold().SkillId != GameLoop.ItemIds.HeatMold || new QuickKettle().SkillId != GameLoop.ItemIds.HeatKettle
                || new UnyieldingHeat().SkillId != GameLoop.ItemIds.HeatAshen || new TenkouKaibutsu().SkillId != GameLoop.ItemIds.HeavenlyCraft)
                throw new Exception("臨界の旗の品と効果クラスの id が想定と違う");
        }

        /// <summary>CPU: GPU の Exec / BurstExec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Arsenal: return new[] { PST.OnBattleStart, PST.OnRinkaiBurst, PST.OnTurnStart };
                case Tinder: case Boots: case Lamp: return new[] { PST.OnBattleStart };
                case Hearth: case Kettle: return new[] { PST.OnTurnEnd };
                case Whetstone: return new[] { PST.OnRinkaiBurst, PST.OnPostRoll };
                case Spanner: return new[] { PST.OnRinkaiBurst };
                case Wall: return new[] { PST.OnBattleStart, PST.OnRinkaiBurst };
                case Second: return new[] { PST.OnWired };
                case Mold: return new[] { PST.OnRinkaiBurst, PST.OnPreDealDamage };
                case Tenkou: return new[] { PST.OnBattleStart, PST.OnWired };
                case Hope: return new[] { PST.OnTurnEnd, PST.OnBattleEnd };   // OnBattleEnd (最大 HP +2) は戦闘の外なので GPU は配らない
                case Ashen: return new[] { PST.OnPreReceiveDamage };
                case Fierce: return new[] { PST.OnPreDealDamage };
                default: return new PST[0];   // 旗だけの品 (5g・爆発の式)
            }
        }

        /// <summary>表 (T の品の欄) と見張り。 SimTables.BuildItems が呼ぶ (Register の後・聞く出来事の表 I_Trig* を書いた後)。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の軸と登録が 1 対 1 か (品を足した・名前を変えたら止まる)
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == ItemSystem.PassiveSkills.AxisRules.Heat) axisIds.Add(e.GetProperty("id").GetString());
            for (int c = Band.Heat; c < Band.Charge; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("臨界の軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("臨界の軸の品で移していない物: " + string.Join(",", axisIds));
            // 旗 (HeatCore.ItemsOf をその品だけ持たせて呼ぶ)
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Heat; c < Band.Charge; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)HeatCore.ItemsOf(run);
                int wantF = c >= Stone && c <= Pillar ? 1 << (c - Stone) : 0;
                if (f != wantF) throw new Exception($"臨界の旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            // 爆発の出来事: OnRinkaiBurst を聞くのは BurstExec が受け持つ品だけ・OnSuperBurst を聞く品は無い (RaiseBurst は Fx の積み上げを使わない・ファイルの頭)
            int tb = (int)PST.OnRinkaiBurst, ts = (int)PST.OnSuperBurst;
            for (int c = 1; c < Band.End; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                ulong m = (uint)it[TI.I_TrigLo + c] | ((ulong)(uint)it[TI.I_TrigHi + c] << 32);
                if (((m >> tb) & 1) != 0 && Array.IndexOf(BurstListeners, c) < 0) throw new Exception("OnRinkaiBurst を聞く品で BurstExec が受け持たない物: " + ItemReg.Id[c]);
                if (((m >> ts) & 1) != 0) throw new Exception("OnSuperBurst を聞く品は移していない: " + ItemReg.Id[c]);
            }
            // 臨界の品が通る道で、 移していない本体の分岐が素通しであること
            CardRules.Load();
            if (CardRules.BurstBaseAdd != 0 || CardRules.BurstPenAddPct != 0) throw new Exception("挑戦カード〈予熱〉(爆発の基礎・防御の無視) は移していない");
            if (MetaProgression.MetaBuffApplicator.GetRinkaiCarryoverRatio() != 0f || run.pendingRinkaiCarryover != 0) throw new Exception("臨界の持ち越し (整備盤〈保温炉〉) は移していない");
            if (run.heavenlyCraftUpgrades != 0) throw new Exception("〈天工開物〉の武器の強化の回数は移していない (0 の時だけ)");
            if (EnemyHpLedger.ProbePassiveMult != 1f) throw new Exception("物差し (ProbePassive) が素通しでない");
            if (HeatCore.EndGainDiv <= 0) throw new Exception("HeatCore.EndGainDiv が想定外");
            // 〈柱折りの発破筒〉(超臨界でダウンを延ばす・ダウン中 ×3): 移した敵は目盛りもダウンも無い。 ボスは仕掛けの無い物 (EnemyTables.SimpleBoss) だけ通す (取りまとめ 2)
            foreach (var id in SimTables.EnemyIds) if (GameLoop.BossIds.IsBoss(id) && !EnemyTables.SimpleBoss(id) && !BossTables.IsPorted(id)) throw new Exception("移していないボス (ダウン・〈柱折りの発破筒〉): " + id);   // 第 3 波: 層 2〜6 のボスは BossFx
            // BOT の定数 (AutoRunner の private const)
            var art = typeof(AutoTest.AutoRunner); const BindingFlags P = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            it[TI.I_Heat + 0] = BitConverter.SingleToInt32Bits((float)art.GetField("DeckGaugeShare", P).GetRawConstantValue());
        }

        /// <summary>BOT の DeckGaugeShare (表の I_Heat)。</summary>
        public static float GaugeShare(ILGPU.ArrayView<int> T) => ILGPU.Interop.IntAsFloat((uint)T[T[TI.ItemBase] + TI.I_Heat]);

        /// <summary>突き合わせの持たせ方。 "heat" = 26 品から 1〜3 個・"heat+" = 臨界を溜める組 (〈過熱石〉〈点火スパナ〉〈荒砥〉撃ごと・〈乾き火口箱〉開幕 +14・
        /// 〈火打ち底の旅靴〉歩数) を先に持たせて、 爆発の多い所 (超臨界・〈帳簿外の爆薬〉の連鎖・〈暴れ窯の火床〉・〈八日目の灰燼〉の ×1.75・〈無害灯〉) を通す。
        /// "heatx" = 撃 3 つ (〈燧石の指輪〉の倍) を作る組: 充電の再起動 (〈二股の導線〉・充電を溜める〈充電の軸+〉の 2 品) + 〈燧石の指輪〉〈過熱石〉 + 臨界の 1〜3 個。 組 5 品 + 1〜3 個 = 8 枠まで。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "heat" && mode != "heat+" && mode != "heatx") return false;
            it[TI.I_Mode] = 1;
            if (mode == "heat+") foreach (int kc in new[] { Stone, Spanner, Whetstone, Tinder, Boots }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            if (mode == "heatx") foreach (int kc in new[] { AxCharge.Fork, AxCharge.Battery, AxCharge.TopJar, Flint, Stone }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Heat; c < Band.Charge; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }
    }
}
