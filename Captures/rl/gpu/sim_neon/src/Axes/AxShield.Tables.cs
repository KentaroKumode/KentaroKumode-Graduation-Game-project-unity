// シールドの軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (旗・定数) と見張り・突き合わせの持たせ方。
// 品の効き方は本物の関数・データから読む (旗 = ShieldCore.ItemsOf・BOT の定数 = AutoRunner の private const)。 写しを持たない (DESIGN §2-1)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxShield
    {
        /// <summary>CPU: 番号 → 品の id (旗の品は ItemIds・クラスの品は SkillId = 品の id)。 SimTables が items.json のシールドの軸と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            ItemReg.Add(Pauldron, GameLoop.ItemIds.ShieldPauldron); ItemReg.Add(Padded, GameLoop.ItemIds.ShieldPadded);
            ItemReg.Add(Rivet, GameLoop.ItemIds.ShieldRivet); ItemReg.Add(Worn, GameLoop.ItemIds.ShieldWorn);
            ItemReg.Add(Mirror, MirrorBuckler.Id); ItemReg.Add(Catch, CatchBracer.Id); ItemReg.Add(Layered, new LayeredTagShield().SkillId);
            ItemReg.Add(Road, new HolyRoadShoes().SkillId); ItemReg.Add(Hero, HeroWill.Id); ItemReg.Add(Oiled, new OiledShieldLeather().SkillId);
            ItemReg.Add(Grudge, new BrokenShieldGrudge().SkillId); ItemReg.Add(Strain, new StrainGauntlet().SkillId); ItemReg.Add(Veteran, new VeteranPatch().SkillId);
            ItemReg.Add(Trump, KnightsTrump.Id); ItemReg.Add(Companion, new CompanionSoul().SkillId); ItemReg.Add(Push, new ShieldPushArt().SkillId);
            ItemReg.Add(Silent, SilentStance.Id); ItemReg.Add(Siege, SiegeAxe.Id); ItemReg.Add(Beat, new SecondBeatHeart().SkillId);
            ItemReg.Add(Pulseless, PulselessHeart.Id); ItemReg.Add(Castle, FallenCastleCornerstone.Id); ItemReg.Add(Standard, BorderGuardStandard.Id);
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Mirror: case Oiled: return new[] { PST.OnTurnEnd };
                case Catch: return new[] { PST.OnJustGuard, PST.OnTurnStart };
                case Layered: return new[] { PST.OnPreReceiveDamage };
                case Road: case Pulseless: return new[] { PST.OnBattleStart };
                case Hero: return new[] { PST.OnTurnStart, PST.OnJustGuard };
                case Grudge: return new[] { PST.OnShieldAbsorb, PST.OnShieldBreak, PST.OnPostRoll };
                case Strain: return new[] { PST.OnShieldGain, PST.OnWired };
                case Veteran: return new[] { PST.OnShieldAbsorb, PST.OnShieldDecay, PST.OnShieldSpend, PST.OnPostRoll };
                case Trump: return new[] { PST.OnBattleStart, PST.OnJustGuard };
                case Companion: return new[] { PST.OnShieldBreak, PST.OnWired };
                case Push: return new[] { PST.OnWired };
                case Silent: return new[] { PST.OnTurnEnd, PST.OnPreDealDamage };
                case Siege: return new[] { PST.OnPreDealDamage };
                case Beat: return new[] { PST.OnPostReceiveDamage, PST.OnShieldAbsorb };
                case Castle: return new[] { PST.OnShieldAbsorb, PST.OnShieldDecay, PST.OnTurnEnd, PST.OnWired, PST.OnPreDealDamage };
                case Standard: return new[] { PST.OnJustGuard };
                default: return new PST[0];   // 旗だけの品 (5e・許容幅)
            }
        }

        /// <summary>表 (T の品の欄) と見張り。 SimTables.BuildItems が呼ぶ。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の軸と登録が 1 対 1 か (品を足した・名前を変えたら止まる)
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == ItemSystem.PassiveSkills.AxisRules.Shield) axisIds.Add(e.GetProperty("id").GetString());
            for (int c = Band.Shield; c < Band.Deck; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("シールドの軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("シールドの軸の品で移していない物: " + string.Join(",", axisIds));
            // 旗 (ShieldCore.ItemsOf をその品だけ持たせて呼ぶ)
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Shield; c < Band.Deck; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)ShieldCore.ItemsOf(run);
                int wantF = c >= Pauldron && c <= Worn ? 1 << (c - Pauldron) : 0;
                if (f != wantF) throw new Exception($"シールドの旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            // シールドの品が通る道で、 移していない本体の分岐が素通しであること
            CardRules.Load();
            if (CardRules.JustWidthAdd != 0 || CardRules.JustCounter != 0) throw new Exception("挑戦カード〈見切り〉は移していない");
            if (MetaProgression.MetaDebuffApplicator.GetSinShieldCutPct() != 0f) throw new Exception("カイロスの傲慢 (シールドの獲得 −%) は移していない");
            if (MetaProgression.MetaBuffApplicator.GetShieldKeepBonusPct() != 0) throw new Exception("整備盤のシールドの残る割合の上乗せは移していない");
            if (MetaProgression.MetaBuffApplicator.GetArmorFlatReduction() != 0) throw new Exception("整備パネル〈装甲〉の被ダメ −N は移していない");
            if (ItemSystem.PassiveSkills.CombatContext.FlatAttackMul != 1f) throw new Exception("攻撃 +N の較正の倍率は移していない");
            if (Rw.StrongFoe()) throw new Exception("〈英雄の意志〉の強敵 (エリート・ボスの地図のマス) は移していない");
            // BOT の定数 (AutoRunner の private const) と、 本物がコンパイルの時に畳む float の定数
            var art = typeof(AutoTest.AutoRunner); const BindingFlags P = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            object K(string n) => art.GetField(n, P).GetRawConstantValue();
            it[TI.I_Sh + 0] = BitConverter.SingleToInt32Bits((float)K("DeckDrawDmg"));
            it[TI.I_Sh + 1] = BitConverter.SingleToInt32Bits((float)K("DeckFutureAttackShare"));
            it[TI.I_Sh + 2] = (int)K("DeckTurnsCap");
            // I_Sh + 3 は空き (〈聖路の白靴〉は戦闘ごとの歩数 St.steps を読む・取りまとめ 1)
            it[TI.I_Sh + 4] = BitConverter.SingleToInt32Bits((SilentStance.JustPct - SilentStance.Pct) / 100f);   // Terminals.cs:355 と同じ畳み方
        }

        /// <summary>突き合わせの持たせ方。 "shield" = 22 品から 1〜3 個・"shield+" = シールドを溜める組 (〈肩当て〉〈擦り減った小盾〉〈当て布の籠手〉防御に挿すとシールド・
        /// 〈脈打たぬ鋼の心臓〉開幕のシールドと 50 以上の減衰なし・〈油染みの盾革〉減衰で 70% 残る) を先に持たせて、 シールドの多い所で働く品 (破城斧・重ね札・盾押し・吸収と割れの品) を通す。
        /// 組 5 品 + 1〜3 個 = 8 枠まで。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "shield" && mode != "shield+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "shield+") foreach (int kc in new[] { Pauldron, Worn, Padded, Pulseless, Oiled }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Shield; c < Band.Deck; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }
    }
}
