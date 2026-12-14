// 毒の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (旗・定数) と見張り・突き合わせの持たせ方。
// 品の効き方は本物の関数・データから読む (旗 = PoisonCore.ItemsOf・毒の定義 = StatusRegistry・float の定数 = 本物と同じ float の式)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxPoison
    {
        /// <summary>CPU: 番号 → 品の id (旗の品は ItemIds・クラスの品は SkillId = 品の id)。 Tables が items.json の毒の軸と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            ItemReg.Add(Knife, GameLoop.ItemIds.PoisonGreenKnife); ItemReg.Add(Serpent, GameLoop.ItemIds.PoisonSerpent); ItemReg.Add(Taster, GameLoop.ItemIds.PoisonTaster);
            ItemReg.Add(Thorn, GameLoop.ItemIds.PoisonThorn); ItemReg.Add(Mantle, GameLoop.ItemIds.PoisonMantle); ItemReg.Add(Blowpipe, GameLoop.ItemIds.PoisonBlowpipe);
            ItemReg.Add(Ring, GameLoop.ItemIds.PoisonRing); ItemReg.Add(Magazine, GameLoop.ItemIds.PoisonMagazine); ItemReg.Add(SlowBlade, GameLoop.ItemIds.PoisonSlowBlade);
            ItemReg.Add(Oil, GameLoop.ItemIds.PoisonOil);
            ItemReg.Add(Bangle, new VenomBangle().SkillId); ItemReg.Add(Wedge, new PoisonWedge().SkillId); ItemReg.Add(Acid, new AcidVial().SkillId);
            ItemReg.Add(Needle, new NeedleRing().SkillId); ItemReg.Add(Leaf, new LeafMoldBag().SkillId); ItemReg.Add(Censer, new LongCenser().SkillId);
            ItemReg.Add(Spray, new RuinedGardenSprayer().SkillId); ItemReg.Add(Herb, new HerbStaff().SkillId); ItemReg.Add(Stitch, new StitchThread().SkillId);
            ItemReg.Add(Jar, new MiasmaJar().SkillId); ItemReg.Add(Paralysis, new ItemSystem.PassiveSkills.Effects.Paralysis().SkillId); ItemReg.Add(Rot, new RotBlade().SkillId);
            ItemReg.Add(Moss, new RotMossBall().SkillId); ItemReg.Add(Keeper, new PoolKeeper().SkillId); ItemReg.Add(Crown, new CorrosionCrown().SkillId);
            // クラスの品と旗の品が同じ id であること (旗の品 7 つはクラスも持つ)
            if (new ThornBuckler().SkillId != GameLoop.ItemIds.PoisonThorn || new MiasmaMantle().SkillId != GameLoop.ItemIds.PoisonMantle
                || new ItemSystem.PassiveSkills.Effects.Blowpipe().SkillId != GameLoop.ItemIds.PoisonBlowpipe || new HollowPoisonRing().SkillId != GameLoop.ItemIds.PoisonRing
                || new PoisonMagazine().SkillId != GameLoop.ItemIds.PoisonMagazine || new SlowPoisonBlade().SkillId != GameLoop.ItemIds.PoisonSlowBlade
                || new BoneMeltOil().SkillId != GameLoop.ItemIds.PoisonOil)
                throw new Exception("毒の旗の品とクラスの id が違う");
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Bangle: return new[] { PST.OnTurnStart };
                case Wedge: case Thorn: return new[] { PST.OnTurnEnd };
                case Mantle: return new[] { PST.OnBattleStart, PST.OnTurnEnd };
                case Acid: return new[] { PST.OnWired, PST.OnTurnEnd };
                case Needle: case SlowBlade: return new[] { PST.OnPostDealDamage };
                case Leaf: return new[] { PST.OnTurnStart, PST.OnPostRoll };
                case Censer: return new[] { PST.OnBattleStart, PST.OnPoisonTick, PST.OnPoisonDetonate, PST.OnPostRoll };
                case Spray: case Herb: case Moss: case Keeper: case Crown: return new[] { PST.OnBattleStart };
                case Stitch: return new[] { PST.OnPreRoll };
                case Jar: return new[] { PST.OnPoisonTick };
                case Ring: return new[] { PST.OnBattleStart, PST.OnPostDealDamage, PST.OnPreReceiveDamage };
                case Paralysis: return new[] { PST.OnPreRoll, PST.OnTurnEnd };
                case Rot: return new[] { PST.OnWired, PST.OnPostDealDamage };
                case Blowpipe: return new[] { PST.OnWired };
                case Magazine: return new[] { PST.OnPoisonGain, PST.OnPreReceiveDamage };
                case Oil: return new[] { PST.OnBattleStart, PST.OnBossDown };   // 第 3 波: OnBossDown を配る (BossFx.AddGauge)
                default: return new PST[0];   // 旗だけの品 (5d)
            }
        }

        /// <summary>表 (T の品の欄) と見張り。 SimTables.BuildItems が呼ぶ。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の軸と登録が 1 対 1 か・毒の品に stats が無いこと
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == AxisRules.Poison)
                {
                    axisIds.Add(e.GetProperty("id").GetString());
                    if (e.TryGetProperty("stats", out _)) throw new Exception("毒の品の stats は移していない: " + e.GetProperty("id").GetString());
                }
            for (int c = Band.Poison; c < Band.Heat; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("毒の軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("毒の軸の品で移していない物: " + string.Join(",", axisIds));
            // 旗 (PoisonCore.ItemsOf をその品だけ持たせて呼ぶ)
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Poison; c < Band.Heat; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)PoisonCore.ItemsOf(run);
                int wantF = c >= Knife && c <= Oil ? 1 << (c - Knife) : 0;
                if (f != wantF) throw new Exception($"毒の旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
                if (AxisRules.Count(run, AxisRules.Poison) != 1) throw new Exception("AxisRules.Count が毒の品を数えない: " + ItemReg.Id[c]);
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            // 毒の定義 (StatusRegistry): 最大 HP の万分率・スタックに比例・ターンの頭・ダメージの後に残る割合で減る・敵。 ほかの状態が無いこと (TickStatuses は全部を回す)
            if (StatusRegistry.Defs.Count != 1 || !StatusRegistry.Defs.TryGetValue("poison", out var def)) throw new Exception("毒のほかの状態がある (TickStatuses を移していない)");
            if (def.target != StatusTarget.Enemy || def.tickTiming != StatusTick.TurnStart || def.dotMaxHpPer10kPerStack <= 0 || def.dotUsesCurrentHp || !def.dotScalesWithStacks || !def.halveAfterTick)
                throw new Exception("毒の定義が移した形と違う");
            int b = TI.I_Psn;
            it[b + P_DotPer10k] = def.dotMaxHpPer10kPerStack;
            it[b + P_MaxStacks] = def.maxStacks;
            it[b + P_KeepBase] = new CombatContext(1, 1).poisonKeepPct;
            // float の定数 (本物と同じ float の式)
            float mantleMul = 1f; mantleMul *= (100 - PoisonCore.MantleCutPct) / 100f;   // PoisonCore.ApplyToTerminals の o.takenMul
            it[b + P_MantleMulBits] = Bits(mantleMul);
            it[b + P_MagTakenBits] = Bits((100 + PoisonMagazine.TakenBonusPct) / 100f);
            it[b + P_RingTakenBits] = Bits((100 + HollowPoisonRing.TakenBonusPct) / 100f);
            it[b + P_DeckPoisonDmgBits] = Bits((float)typeof(AutoTest.AutoRunner).GetField("DeckPoisonDmg", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue());
            int guardPct = (int)typeof(YachtRoleEffects).GetField("GuardPairPct", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();
            int cutRole = 100 - (100 - 0) * (100 - guardPct) / 100;      // SimTables の役〈守り・対〉と同じ
            int cut0 = UnityEngine.Mathf.RoundToInt(100f - (100f - 0) * mantleMul), cut1 = UnityEngine.Mathf.RoundToInt(100f - (100f - cutRole) * mantleMul);   // Turn.cs:814
            it[b + P_CutPct] = cut0; it[b + P_CutBits] = Bits(1f - cut0 / 100f);
            it[b + P_CutRolePct] = cut1; it[b + P_CutRoleBits] = Bits(1f - cut1 / 100f);
            // 毒の品が通る道で、 移していない本体の分岐が素通しであること (挑戦カード〈毒仕込み〉は GPU 側 s.chal で動的反映)
            if (MetaProgression.MetaBuffApplicator.GetPoisonApplyBonus() != 0) throw new Exception("整備盤の毒 +N は移していない");
            if (CombatContext.FlatAttackMul != 1f) throw new Exception("FlatAttackMul が 1 でない (〈腐葉土の袋〉の攻撃 +4)");
            if (CombatSystem.EnemyDamage.ProbePassiveMult != 1f) throw new Exception("毒の物差しが素通しでない");
            // 自己検査: 起爆のダメージの写しが本物と同じか
            int detT = CombatSystem.CardRules.DetonateMulTenths;
            int[] fl = { 0, (int)PoisonItems.Magazine, (int)PoisonItems.Ring, (int)PoisonItems.SlowBlade, (int)(PoisonItems.Ring | PoisonItems.SlowBlade | PoisonItems.Magazine) };
            foreach (int f in fl)
                for (int sp = 0; sp <= 70; sp += 3)
                    for (int before = 0; before <= 7; before++)
                        foreach (int hp in new[] { 0, 20, 64, 230, 4000 })
                            foreach (int turn in new[] { 0, 1, 5, 6, 99 })
                                for (int rel = 0; rel <= 7; rel += 2)
                                    foreach (int pw in new[] { 50, 100 })
                                    {
                                        int want = PoisonCore.Damage(sp, (PoisonItems)f, before, false, hp, pw, turn, rel), got = Damage(sp, f, before, false, hp, pw, turn, rel, 0, detT);
                                        if (PoisonCore.Damage(sp, (PoisonItems)f, before, true, hp, pw, turn, rel) != Damage(sp, f, before, true, hp, pw, turn, rel, 0, detT)) throw new Exception("PoisonCore.Damage の写しがダウン中に違う");
                                        if (want != got) throw new Exception($"起爆のダメージの写しが違う: {sp} {f} {before} {hp} {pw} {turn} {rel}: {want} / {got}");
                                    }
        }

        /// <summary>突き合わせの持たせ方。 "poison" = 25 品から 1〜3 個・"poison+" = 毒を溜める組 (〈緑染みの小刀〉撃ごとの毒・〈腐葉土の袋〉毎ターン・〈腐れ沼の苔玉〉減りにくい) を先に持たせて、
        /// 毒の多い所で働く品 (指輪・火薬庫・外套・吹き矢・毒溜まり・腕環・毒糸・麻痺瓶) を通す。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "poison" && mode != "poison+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "poison+") foreach (int kc in new[] { Knife, Leaf, Moss }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Poison; c < Band.Heat; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

        static int Bits(float f) => BitConverter.SingleToInt32Bits(f);
    }
}
