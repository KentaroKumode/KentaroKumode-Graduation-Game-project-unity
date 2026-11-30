// 充電の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (旗) と見張り・突き合わせの持たせ方。
// 品の効き方は本物の関数・データから読む (旗 = ChargeCore.ItemsOf)。 写しを持たない (DESIGN §2-1)。
using System;
using System.Collections.Generic;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxCharge
    {
        /// <summary>CPU: 番号 → 品の id (旗だけの品は ItemIds・クラスの品は SkillId = 品の id)。</summary>
        public static void Register()
        {
            ItemReg.Add(Fork, GameLoop.ItemIds.ChargeFork); ItemReg.Add(Rod, GameLoop.ItemIds.ChargeRod); ItemReg.Add(Whip, GameLoop.ItemIds.ChargeWhip);
            ItemReg.Add(Drum, GameLoop.ItemIds.ChargeDrum);
            ItemReg.Add(Motor, new InfiniteMotor().SkillId); ItemReg.Add(Powder, new ThunderPowder().SkillId); ItemReg.Add(Tuner, new OverloadTuner().SkillId);
            ItemReg.Add(Jar, new ThunderJar().SkillId); ItemReg.Add(Scorch, new ScorchedWire().SkillId); ItemReg.Add(Helm, new LightningHelm().SkillId);
            ItemReg.Add(Catfish, CatfishSpine.Id); ItemReg.Add(Spear, new ThunderSpear().SkillId); ItemReg.Add(Lent, new LentTime().SkillId);
            ItemReg.Add(Cuirass, new ChargedCuirass().SkillId); ItemReg.Add(Gauge, new OldGauge().SkillId); ItemReg.Add(TopJar, new ToppedJar().SkillId);
            ItemReg.Add(Leak, new LeakyCopperWire().SkillId); ItemReg.Add(Battery, new SpareBattery().SkillId); ItemReg.Add(Blanket, new StaticBlanket().SkillId);
            ItemReg.Add(Flint, new FlintNeedle().SkillId); ItemReg.Add(Gauntlet, new StorageGauntlet().SkillId); ItemReg.Add(Hammer, new RerollHammer().SkillId);
            ItemReg.Add(Cloak, new InsulatedCloak().SkillId); ItemReg.Add(Stake, LightningStake.Id); ItemReg.Add(Coil, new FourthStrikeCore().SkillId);
            ItemReg.Add(Leyden, new ThunderReliquary().SkillId);
            if (new ThunderDrum().SkillId != GameLoop.ItemIds.ChargeDrum) throw new Exception("〈雷鳴の太鼓〉の旗の id とクラスの id が違う");
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            const PST BS = PST.OnBattleStart, TS = PST.OnTurnStart, TE = PST.OnTurnEnd, PRE = PST.OnPreDealDamage, POST = PST.OnPostDealDamage, W = PST.OnWired,
                PR = PST.OnPostRoll, SP = PST.OnChargeSpend, GA = PST.OnChargeGain, OV = PST.OnOvercharge;
            switch (code)
            {
                case Motor: case Helm: case Leyden: return new[] { TE };
                case Powder: case Hammer: return new[] { PR };
                case Tuner: case Scorch: return new[] { BS, SP };
                case Jar: return new[] { BS, TE };
                case Catfish: return new[] { W, POST };
                case Spear: return new[] { PRE };
                case Lent: case Cuirass: case Gauntlet: case Stake: return new[] { SP };
                case Gauge: return new[] { GA, OV, W };
                case TopJar: case Blanket: case Flint: return new[] { W };
                case Leak: return new[] { TE, TS };
                case Battery: case Drum: return new[] { BS };
                case Cloak: return new[] { TS };
                case Coil: return new[] { SP, PRE };
                default: return new PST[0];   // 旗だけの品 (5c)
            }
        }

        /// <summary>表 (T の品の欄) と見張り。 SimTables.BuildItems が呼ぶ。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の軸と登録が 1 対 1 か
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
            {
                string id = e.GetProperty("id").GetString();
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == ItemSystem.PassiveSkills.AxisRules.Charge)
                {
                    axisIds.Add(id);
                    if (e.TryGetProperty("stats", out var st) && st.GetArrayLength() > 0) throw new Exception("充電の品の stats は移していない: " + id);
                }
            }
            for (int c = Band.Charge; c < Band.Shield; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("充電の軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("充電の軸の品で移していない物: " + string.Join(",", axisIds));
            // 旗 (ChargeCore.ItemsOf をその品だけ持たせて呼ぶ)
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Charge; c < Band.Shield; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)ChargeCore.ItemsOf(run);
                int wantF = c == Fork ? FFork : c == Rod ? FRod : c == Whip ? FWhip : c == Drum ? FDrum : 0;
                if (f != wantF) throw new Exception($"充電の旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
                if (ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Charge) != 1) throw new Exception("充電の秘宝の数え方が想定と違う: " + ItemReg.Id[c]);
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            // 出来事を聞く品の見張り: OnChargeGain / OnOvercharge は〈十五年目の計測器〉だけ (AddChargeIn の決まり)
            for (int c = 1; c < Band.End; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                ulong mask = (ulong)(uint)it[TI.I_TrigLo + c] | ((ulong)(uint)it[TI.I_TrigHi + c] << 32);
                bool g = ((mask >> Fx.TChargeGain) & 1) != 0, o = ((mask >> Fx.TOvercharge) & 1) != 0;
                if ((g || o) && c != Gauge) throw new Exception("OnChargeGain / OnOvercharge を聞く品は〈十五年目の計測器〉だけの前提 (AxCharge.AddChargeIn): " + ItemReg.Id[c]);
            }
            // 充電の品が通る道で、 移していない本体の分岐が素通しであること
            if (MetaProgression.MetaBuffApplicator.GetChargeCapBonus() != 0 || MetaProgression.MetaBuffApplicator.GetChargeOpening() != 0) throw new Exception("整備盤の充電 (上限・開始時) は移していない");
            if (CardRules.RebootCost(ChargeCore.OverclockCost) != ChargeCore.OverclockCost || CardRules.RebootCost(ChargeCore.RebootCostBase) != ChargeCore.RebootCostBase) throw new Exception("挑戦カード〈予備電源〉は移していない");
            if (ChargeCore.TunerCut != 0) throw new Exception("〈過負荷チューナー〉の払う量の減算は移していない (CostNow)");
            if (ItemSystem.PassiveSkills.CombatContext.FlatAttackMul < 0.999f) throw new Exception("攻撃 +N の倍率 (FlatAttackMul) は移していない");
            if (LentTime.MaxPerBattle + 1 > TI.AGDelays) throw new Exception("段階の遅れの表 (atkGrowth) の数が〈貸与された時間〉の最大と合わない");
            int atkCards = 0;
            foreach (var id in TerminalCards.StartingDeck()) if (TerminalCards.Get(id).kind == TerminalKind.Attack) atkCards++;
            if (atkCards > 2) throw new Exception("初めの山札の攻撃の札が 2 枚を超えた: GPU の撃は 4 つまで (通常 2 + 再起動 2)");
        }

        /// <summary>突き合わせの持たせ方。 "charge" = 26 品から 1〜3 個・"charge+" = 充電を払う 2 品 (逆さ避雷針 5・雷鳴の太鼓 12 = 1 ターン 17) と溜める 3 品
        /// (予備の蓄電池・静電気の毛布・継ぎ足しの蓄電瓶) を先に持たせて、 払うたびに働く品 (胸甲・小手・杭・槍・焦げ導線・コイル・瓶・貸与・漏電・チューナー・鞭) を通す。
        /// 〈二股の導線〉は毎ターン充電を吸って 1 ターン 15 の支払い (〈黒錫のライデン瓶〉) に届かないので組に入れない (候補からは 1〜3 個で持つ)。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "charge" && mode != "charge+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "charge+") foreach (int kc in new[] { Rod, Drum, Battery, Blanket, TopJar }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Charge; c < Band.Shield; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

    }
}
