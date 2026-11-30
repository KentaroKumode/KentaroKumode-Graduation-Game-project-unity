// 出血の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (旗・定数) と見張り・突き合わせの持たせ方。
// 品の効き方は本物の関数・データから読む (旗 = BleedCore.ItemsOf・stats = items.json)。 写しを持たない (DESIGN §2-1)。
using System;
using System.Collections.Generic;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public static partial class AxBleed
    {
        /// <summary>CPU: 番号 → 品の id (旗の品は ItemIds・クラスの品は SkillId = 品の id)。 SimTables が items.json の出血の軸と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            ItemReg.Add(LeadAxe, GameLoop.ItemIds.BleedLeadAxe); ItemReg.Add(Pendant, GameLoop.ItemIds.BleedPendant); ItemReg.Add(Surgeon, GameLoop.ItemIds.BleedSurgeon);
            ItemReg.Add(Clasp, GameLoop.ItemIds.BleedClasp); ItemReg.Add(Chipped, GameLoop.ItemIds.BleedChipped); ItemReg.Add(Rift, GameLoop.ItemIds.BleedRift);
            ItemReg.Add(Saw, GameLoop.ItemIds.BleedSaw); ItemReg.Add(FirstBlood, GameLoop.ItemIds.BleedFirstBlood); ItemReg.Add(Needles, GameLoop.ItemIds.BleedNeedles);
            ItemReg.Add(OpenNeedle, GameLoop.ItemIds.BleedOpenNeedle); ItemReg.Add(Fury, GameLoop.ItemIds.BleedFury); ItemReg.Add(Cleaver, GameLoop.ItemIds.BleedCleaver);
            ItemReg.Add(Sakura, GameLoop.ItemIds.BleedSakura); ItemReg.Add(Press, GameLoop.ItemIds.BleedPress); ItemReg.Add(Crystal, GameLoop.ItemIds.BleedCrystal);
            ItemReg.Add(Wedge, GameLoop.ItemIds.BleedWedge);
            ItemReg.Add(Thorn, new ThornGlove().SkillId); ItemReg.Add(Dripping, new DrippingEdge().SkillId); ItemReg.Add(Soul, new SoulBloodstone().SkillId);
            ItemReg.Add(Stitch, ArmorStitchNeedle.Id); ItemReg.Add(NoClot, new NoClotSalve().SkillId); ItemReg.Add(Wringing, new Wringing().SkillId);
            ItemReg.Add(Wheel, new BloodWheel().SkillId); ItemReg.Add(ClotVial, new ClotVial().SkillId); ItemReg.Add(Bloodline, new BloodlineRing().SkillId);
            ItemReg.Add(Sickle, new ReturningBloodSickle().SkillId);
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static ItemSystem.PassiveSkills.PassiveSkillTrigger[] Triggers(int code)
        {
            const ItemSystem.PassiveSkills.PassiveSkillTrigger BS = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnBattleStart, TS = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnTurnStart,
                TE = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnTurnEnd, PRE = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnPreDealDamage, POST = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnPostDealDamage,
                W = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnWired, DEC = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnBleedDecay, CON = ItemSystem.PassiveSkills.PassiveSkillTrigger.OnBleedConsume;
            switch (code)
            {
                case FirstBlood: case OpenNeedle: case Crystal: case NoClot: return new[] { BS };
                case Sakura: return new[] { PRE };
                case Press: case Dripping: return new[] { POST };
                case Wedge: return new[] { BS, PRE };
                case Thorn: return new[] { TE, TS };
                case Soul: return new[] { DEC, CON, TS };
                case Stitch: return new[] { POST, W };
                case Wringing: return new[] { TE };
                case Wheel: return new[] { CON };
                case ClotVial: return new[] { TS };
                case Bloodline: return new[] { DEC, CON };
                case Sickle: return new[] { CON, TS };
                default: return new ItemSystem.PassiveSkills.PassiveSkillTrigger[0];   // 旗だけの品 (5f・撃の輪)
            }
        }

        /// <summary>表 (T の品の欄) と見張り。 SimTables.BuildItems が呼ぶ。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の軸と登録が 1 対 1 か (品を足した・名前を変えたら止まる)
            var axisIds = new HashSet<string>();
            System.Text.Json.JsonElement stitch = default; bool stitchSeen = false;
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
            {
                string id = e.GetProperty("id").GetString();
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == ItemSystem.PassiveSkills.AxisRules.Bleed) axisIds.Add(id);
                if (id == ArmorStitchNeedle.Id) { stitch = e; stitchSeen = true; }
            }
            for (int c = Band.Bleed; c < Band.Crit; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("出血の軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("出血の軸の品で移していない物: " + string.Join(",", axisIds));
            // 〈鎧縫いの針〉の stats: 貫通 1 × 出血・OnWired (この形だけ移した)
            if (!stitchSeen) throw new Exception("〈鎧縫いの針〉が items.json に無い");
            it[TI.I_StitchPen] = StitchPen(stitch);
            // 旗 (BleedCore.ItemsOf をその品だけ持たせて呼ぶ)・OnBleedZero を聞く品が無いこと
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Bleed; c < Band.Crit; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)BleedCore.ItemsOf(run);
                int wantF = c >= LeadAxe && c <= Wedge ? 1 << (c - LeadAxe) : 0;
                if (f != wantF) throw new Exception($"出血の旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            for (int c = 1; c < Band.End; c++)
            {
                ulong mask = (ulong)(uint)it[TI.I_TrigLo + c] | ((ulong)(uint)it[TI.I_TrigHi + c] << 32);
                if (((mask >> Fx.TBleedZero) & 1) != 0) throw new Exception("OnBleedZero を聞く品は移していない (Kw.ConsumeBleed の 2 つ目の出来事を配っていない): " + ItemReg.Id[c]);
            }
            // 出血の品が通る道で、 移していない本体の分岐が素通しであること
            if (CardRules.FirstStrikeBleed != 0) throw new Exception("挑戦カード〈初太刀〉の出血は移していない");
            if (MetaProgression.MetaBuffApplicator.GetBleedWeakenAttack(999) != 0) throw new Exception("整備盤の失血衰弱は移していない");
        }

        /// <summary>突き合わせの持たせ方。 "bleed" = 26 品から 1〜3 個・"bleed+" = 出血を溜める組 (〈医書の隠し針〉減衰なし・〈欠け刃のナイフ〉〈鋸刃の山刀〉撃ごとの出血) を先に持たせて、
        /// 出血の多い所で働く品 (血桜・搾り具・血車・凝血・頭骨) を通す。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "bleed" && mode != "bleed+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "bleed+") foreach (int kc in new[] { OpenNeedle, Chipped, Saw }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Bleed; c < Band.Crit; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

        static int StitchPen(System.Text.Json.JsonElement e)
        {
            var st = e.GetProperty("stats");
            if (st.GetArrayLength() != 1) throw new Exception("〈鎧縫いの針〉の stats が 1 つでない");
            var s = st[0];
            string Str(string k) => s.TryGetProperty(k, out var v) ? v.GetString() : null;
            int Int(string k) => s.TryGetProperty(k, out var v) ? v.GetInt32() : 0;
            if (Str("stat") != "pen" || Str("per") != "enemyBleed" || Str("on") != "OnWired" || s.TryGetProperty("when", out _) || Int("perEvery") > 1 || Int("perMax") != 0)
                throw new Exception("〈鎧縫いの針〉の stats の形が移した物と違う: " + s);
            return (int)s.GetProperty("value").GetSingle();
        }
    }
}
