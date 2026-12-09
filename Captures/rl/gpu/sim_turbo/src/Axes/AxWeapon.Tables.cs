// 武器の CPU の側: 登録 (技の番号 → 技の id)・GPU の効果が受け持つ出来事・武器の表 (能力値・技の並び・BOT の段) と見張り・回す武器の組 (--weapons)。
// 武器の家系・段は items.json の family / tier を本物の WeaponProgression.Compute が読む (id の綴りから構造を読まない)。 能力値は本物の
// GatherPlayerCombatStats (出目の数・会心率) と ItemData (attackPower・DefenseAt・ArmorPenAt)、 BOT の段は本物の WeaponRungModel.From を呼んで表にする。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxWeapon
    {
        /// <summary>回す武器の組 (null = 武器なし・"all" = 13 品・id,id,…)。 Program が Build の前に決める。</summary>
        public static string WeaponSet;
        /// <summary>武器の番号 (1..13 = items.json の Weapon の順) → 品の id。</summary>
        public static readonly List<string> Ids = new List<string> { null };
        static readonly List<int>[] _skills = new List<int>[(WMax + 1) * WPlus];
        static readonly bool[] _first = new bool[(WMax + 1) * WPlus];
        public static string BaseIdOf(int w) => w <= 0 ? null : (w > WMax ? Ids[w - (WMax + 1)] : Ids[w]);
        public static int PlusOf(int w) => w > WMax ? 1 : 0;
        public static string LabelOf(int w) => w <= 0 ? null : BaseIdOf(w) + (PlusOf(w) > 0 ? "+" : "");
        public static bool On => _on;
        /// <summary>本物の側: いま回している戦闘の武器の番号 (RefHarness が戦闘の頭に入れる)。</summary>
        public static int Cur;
        static bool _on;

        /// <summary>CPU: 技の番号 → 技の id (効果クラスの Ids・SkillId)。 SimTables が武器の技と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            for (int i = 0; i < 3; i++) { ItemReg.Add(Fervor + i, ItemSystem.PassiveSkills.Effects.Fervor.Ids[i]); ItemReg.Add(Reach + i, SwordReach.Ids[i]); ItemReg.Add(Swift + i, SwiftHand.Ids[i]); ItemReg.Add(Bulwark + i, ItemSystem.PassiveSkills.Effects.Bulwark.Ids[i]); }
            for (int i = 0; i < 2; i++) { ItemReg.Add(Break + i, ArmorBreak.Ids[i]); ItemReg.Add(Duel + i, Duelist.Ids[i]); ItemReg.Add(Chain + i, ChainBlade.Ids[i]); ItemReg.Add(Bash + i, ShieldBash.Ids[i]); }
            ItemReg.Add(Reckless, new Recklessness().SkillId); ItemReg.Add(Blood, new BloodEdict().SkillId); ItemReg.Add(GuardCut, new ItemSystem.PassiveSkills.Effects.GuardCut().SkillId);
            ItemReg.Add(Undying, new UndyingBlade().SkillId); ItemReg.Add(Vital, new VitalStrike().SkillId); ItemReg.Add(Execute, new Execution().SkillId);
            ItemReg.Add(Steadfast, new SteadfastStance().SkillId); ItemReg.Add(Daybreak, new ItemSystem.PassiveSkills.Effects.Daybreak().SkillId);
            ItemReg.Add(Garyo, GaryoTensei.Id); ItemReg.Add(Muga, new MugaMushin().SkillId);
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Fervor: case Fervor + 1: case Fervor + 2: return new[] { PST.OnPostRoll, PST.OnPostDealDamage };
                case Break: case Break + 1: return new[] { PST.OnBattleStart, PST.OnPreDealDamage };
                case Reckless: return new[] { PST.OnPreDealDamage };
                case Blood: return new[] { PST.OnBattleStart, PST.OnPostRoll, PST.OnWired, PST.OnPreDealDamage, PST.OnPostDealDamage, PST.OnTurnEnd, PST.OnBossDown };
                case Reach: case Reach + 1: return new[] { PST.OnPostRoll };
                case Reach + 2: return new[] { PST.OnPostRoll, PST.OnWired };
                case Duel: case Duel + 1: return new[] { PST.OnPostRoll, PST.OnPreDealDamage };
                case GuardCut: case Undying: return new[] { PST.OnWired, PST.OnPreDealDamage };
                case Swift: case Swift + 1: case Swift + 2: return new[] { PST.OnBattleStart, PST.OnPostRoll };
                case Chain: case Chain + 1: case Steadfast: case Muga: return new[] { PST.OnWired };
                case Vital: case Execute: return new[] { PST.OnBattleStart, PST.OnPreDealDamage };
                case Bulwark: case Bulwark + 1: case Bulwark + 2: case Daybreak: return new[] { PST.OnTurnEnd };
                case Bash: case Bash + 1: return new[] { PST.OnWired, PST.OnPostDealDamage };
                case Garyo: return new[] { PST.OnPreDealDamage, PST.OnPostDealDamage };
                default: return new PST[0];
            }
        }

        static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

        /// <summary>武器の表 (品の表の I_Wpn) と見張り。 SimTables.BuildItems が呼ぶ (Register の後)。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            int b = TI.I_Wpn;
            var db = ItemSystem.ItemDatabase.Instance;
            // 技ごとの定数 (効果クラスの段の表)
            void Pr(int code, int k, int v) => it[b + WP + (code - Band.Weapon) * 2 + k] = v;
            for (int i = 0; i < 3; i++)
            {
                Pr(Fervor + i, 0, ItemSystem.PassiveSkills.Effects.Fervor.Caps[i]); Pr(Fervor + i, 1, ItemSystem.PassiveSkills.Effects.Fervor.NotchPct[i]);   // 混乱 +N (撃ごと・まとめ 3)
                Pr(Reach + i, 0, Bits(SwordReach.DicePct[i])); Pr(Reach + i, 1, SwordReach.PenNegate[i]);
                Pr(Swift + i, 0, SwiftHand.Atk[i]);
                Pr(Bulwark + i, 0, ItemSystem.PassiveSkills.Effects.Bulwark.RatePct[i]); Pr(Bulwark + i, 1, ItemSystem.PassiveSkills.Effects.Bulwark.JustShield[i]);
            }
            for (int i = 0; i < 2; i++)
            {
                Pr(Break + i, 0, ArmorBreak.Amounts[i]); Pr(Break + i, 1, ArmorBreak.ShatterPct[i]);
                Pr(Duel + i, 0, Duelist.FinalPct[i]); Pr(Duel + i, 1, Duelist.Def[i]);
                Pr(Chain + i, 0, ChainBlade.RatePct[i]);
                Pr(Bash + i, 0, ShieldBash.RatePct[i]); Pr(Bash + i, 1, ShieldBash.SpendAll[i] ? 1 : 0);
            }
            // 武器 (items.json の Weapon の順)・技の並び (家系 = WeaponProgression.Compute を持ち物の後ろへ・それ以外 = 品の技を持ち物の前へ = RunPassiveSync)
            var gather = typeof(GameLoop.GameManager).GetMethod("GatherPlayerCombatStats", BindingFlags.Instance | BindingFlags.NonPublic);
            string savedW = run.equippedWeaponId; int savedPlus = run.weaponPlus;
            var used = new HashSet<int>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
            {
                if (e.GetProperty("category").GetString() != "Weapon") continue;
                string id = e.GetProperty("id").GetString();
                var d = db.GetItem(id) ?? throw new Exception("武器が ItemDatabase に無い: " + id);
                if (!d.hasWeaponStats) throw new Exception("武器の能力値が無い: " + id);
                int w = Ids.Count; if (w > WMax) throw new Exception("武器が " + WMax + " 品を超えた (AxWeapon.WMax を広げる)");
                if (_skills[w] == null) Ids.Add(id); else if (Ids[w] != id) throw new Exception("武器の並びが変わった");
                bool prog = WeaponProgression.IsProgressionWeapon(id);
                for (int plus = 0; plus < WPlus; plus++)   // [F-cmb] 段 1 も (ランの中の戦闘のつなぎ・段 0 の欄は今まで通り)
                {
                var names = new List<string>();
                if (prog) names.AddRange(WeaponProgression.Compute(id, plus));   // [F-cmb] plus
                else if (d.passiveSkills != null) foreach (var ps in d.passiveSkills) if (PassiveSkillRegistry.Get(ps.internalName) != null) names.Add(ps.internalName);
                if (names.Count > 4) throw new Exception("武器の技が 4 つを超えた: " + id);
                var codes = new List<int>();
                bool unported = false;   // [F-cmb] 段 1 の移していない技は止める印 (W_NSk = −1)
                foreach (var nm in names) { if (!ItemReg.Code.TryGetValue(nm, out int code) || code < Band.Weapon) { if (plus == 0) throw new Exception("移していない武器の技: " + nm + " (" + id + ")"); unported = true; continue; } codes.Add(code); if (plus == 0) used.Add(code); }   // [F-cmb]
                int slot = w + plus * (WMax + 1);
                _skills[slot] = codes; _first[slot] = !prog;   // [F-cmb]
                int x = b + WBase + slot * WS;   // [F-cmb]
                run.equippedWeaponId = id; run.weaponPlus = plus;   // [F-cmb]
                var (dc, _, cr, _, _, _) = ((int, int, float, int[], GameLoop.DiceFaceParts.Tier[], bool))gather.Invoke(GameLoop.GameManager.Instance, null);
                it[x + W_Atk] = d.attackPower > 0 ? d.attackPower : 2;   // CombatManager.cs:569
                it[x + W_Def] = d.DefenseAt(plus); it[x + W_Pen] = d.ArmorPenAt(plus); it[x + W_Crit] = Bits(cr); it[x + W_Dice] = dc;   // [F-cmb] plus
                if (dc < 1 || dc > 3) throw new Exception("出目の数が想定外: " + id + " " + dc);
                it[x + W_First] = prog ? 0 : 1; it[x + W_NSk] = unported ? -1 : codes.Count;   // [F-cmb]
                for (int k = 0; k < codes.Count; k++) it[x + W_Sk + k] = codes[k];
                var rm = AutoTest.WeaponRungModel.From(names);
                it[x + W_Flags] = (rm.guardCut ? RGuardCut : 0) | (rm.undying ? RUndying : 0) | (rm.steadfast ? RSteadfast : 0) | (rm.daybreak ? RDaybreak : 0) | (rm.reckless ? RReckless : 0)
                                | (rm.execute ? RExecute : 0) | (rm.vital2nd ? RVital2nd : 0) | (rm.muga ? RMuga : 0) | (rm.garyo ? RGaryo : 0);
                it[x + W_Bash] = rm.bashRatePct; it[x + W_BashAll] = rm.bashAll ? 1 : 0; it[x + W_Bul] = rm.bulwarkRatePct; it[x + W_BulJust] = rm.bulwarkJust;
                it[x + W_Duel] = rm.duelPct; it[x + W_Shat] = rm.shatterPct; it[x + W_Chain] = rm.chainRatePct;
                }   // [F-cmb] plus
            }
            run.equippedWeaponId = savedW; run.weaponPlus = savedPlus;
            if (Ids.Count != WMax + 1) throw new Exception("武器が " + WMax + " 品でない: " + (Ids.Count - 1));
            for (int c = Band.Weapon; c <= Last; c++) if (ItemReg.Id[c] != null && !used.Contains(c)) throw new Exception("どの武器も持たない技を登録した: " + ItemReg.Id[c]);
            // BOT の wDef (TerminalWeights の守りの重み・〈城壁〉〈シールドバッシュ〉の効用が読む): 予兆のターン (BossPlaybook.IsOmenTurn・〈業火の予兆〉) とそれ以外の 2 つの値で、
            //   敵・ターン・敵の HP の割合で変わらないこと (まとめ 3: 予兆の判定は GPU の BossFx.IsOmenAt)
            {
                RefSuper.Init();
                var ar = RefSuper.Runner; var art = typeof(AutoTest.AutoRunner); const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                var weights = art.GetMethod("TerminalWeights", P);
                var playFrom = art.Assembly.GetType("AutoTest.BossPlaybook").GetMethod("From", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                int wd = 0, wo = 0; bool firstW = true, firstO = true;
                foreach (var eid in SimTables.EnemyIds)
                {
                    var play = playFrom.Invoke(null, new object[] { RefHarness.Enemy(eid) });
                    foreach (float ratio in new[] { 1f, 0.5f, 0.1f })
                        for (int turn = 0; turn <= 60; turn++)
                        {
                            var wa = new object[] { play, turn, ratio, 0f, 0f, 0f };
                            weights.Invoke(ar, wa);
                            int v = Bits((float)wa[4]);
                            bool omen = (bool)play.GetType().GetMethod("IsOmenTurn").Invoke(play, new object[] { turn, ratio });
                            if (omen) { if (firstO) { wo = v; firstO = false; } else if (v != wo) throw new Exception("BOT の予兆のターンの守りの重みが敵・ターンで変わる (移していない): " + eid + " T" + turn); }
                            else if (firstW) { wd = v; firstW = false; } else if (v != wd) throw new Exception("BOT の守りの重みが敵・ターンで変わる (移していない): " + eid + " T" + turn);
                        }
                }
                it[b + WDefBits] = wd; it[b + WDefOmenBits] = firstO ? wd : wo;
            }
            // 回す武器の組
            int n = 0;
            if (WeaponSet != null)
            {
                if (WeaponSet == "all+")
                {
                    for (int w = 1; w <= WMax; w++)
                    {
                        int slot = w + (WMax + 1);
                        if (it[b + WBase + slot * WS + W_NSk] >= 0) it[b + WList + n++] = slot;
                    }
                }
                else
                {
                    var pick = WeaponSet == "all" ? Ids.GetRange(1, WMax) : new List<string>(WeaponSet.Split(','));
                    foreach (var id in pick) { int w = Ids.IndexOf(id); if (w <= 0) throw new Exception("武器が無い: " + id); it[b + WList + n++] = w; }
                }
            }
            it[b] = n; _on = n > 0;
            // 武器の道で、 移していない本体の分岐が素通しであること
            if (CombatContext.FlatAttackMul != 1f) throw new Exception("攻撃 +N の較正の倍率は移していない");
            if (MetaProgression.MetaBuffApplicator.GetAttackTerminalPerDice() != 0 && !CxTables.Meta && !CxTables.Bridge) throw new Exception("整備盤の攻撃の端子の 1 本あたり +N は移していない");   // [F-cx]   // [F-cmb2] つなぎも盤ありで作る
            if (GameLoop.GameHooks.WeaponTierCap != 0 && WeaponSet != null) throw new Exception("武器の段の上限 (測定の口) は移していない");
        }

        /// <summary>CPU: 戦闘 c の武器の番号 (GPU の Pick と同じ式)。</summary>
        public static int Of(int c, int[] T)
        {
            int wb = T[TI.ItemBase] + TI.I_Wpn, n = T[wb];
            return n <= 0 ? 0 : T[wb + WList + (int)(SimKernel.Mix(WSalt, (ulong)(long)c) % (ulong)n)];
        }

        /// <summary>CPU: 持ち物の番号の並び (所持の順) に、 戦闘 c の武器の技を入れた並び (GPU の Equip と同じ)。</summary>
        public static List<int> WithSkills(int c, int[] T, List<int> items)
        {
            int w = Of(c, T);
            if (w <= 0) return items;
            var l = new List<int>();
            if (_first[w]) { l.AddRange(_skills[w]); l.AddRange(items); } else { l.AddRange(items); l.AddRange(_skills[w]); }
            return l;
        }

        public static IReadOnlyList<int> SkillsOf(int w) => _skills[w];

        /// <summary>本物の側の見張り (戦闘の頭・RefHarness が呼ぶ): 技の並び (本物の ActivePlayerSkillIds の中の武器の技) と能力値が表と同じ・2 体戦でない・〈天与の才〉なし。</summary>
        public static void RefCheck(CombatManager cm, CombatContext ctx, int w, List<int> codes)
        {
            // [rest-a] 2 体戦は移した (〈一対一〉は PairFx の sIdx を読む)
            // (第 4 波: 〈天与の才〉と〈黎明〉の削りの踏みとどまりは VescaFx.ClampHp へ移した)
            var act = PassiveSkillManager.Instance.ActivePlayerSkillIds;
            // 本物の一覧には旗だけの品 (効果クラスの無い品) が載らないので、 武器の技が一続きで、 前 (〈竜閃〉) か後ろ (家系) の端にあるかを見る
            var wantW = new List<string>(); var gotW = new List<string>(); int firstGot = -1, lastGot = -1;
            for (int i = 0; i < codes.Count; i++) if (codes[i] >= Band.Weapon) wantW.Add(ItemReg.Id[codes[i]]);
            for (int i = 0; i < act.Count; i++) if (ItemReg.Code.TryGetValue(act[i], out int cd) && cd >= Band.Weapon) { gotW.Add(act[i]); if (firstGot < 0) firstGot = i; lastGot = i; }
            bool atEdge = gotW.Count == 0 || (lastGot - firstGot + 1 == gotW.Count && (_first[w] ? firstGot == 0 : lastGot == act.Count - 1));
            if (string.Join(",", wantW) != string.Join(",", gotW) || !atEdge)
                throw new Exception("武器の技の並びが本物と違う: 本物 " + string.Join(",", act) + " / GPU " + string.Join(",", codes.ConvertAll(x => ItemReg.Id[x])));
            var t = SimTables.T; int x = t[TI.ItemBase] + TI.I_Wpn + WBase + w * WS;
            if (w > 0 && (cm.PlayerAttackPower != t[x + W_Atk] || ctx.playerDefenseBase != t[TI.PlayerDefBase] + t[x + W_Def] || ctx.playerArmorPenBase != t[x + W_Pen]
                          || Bits(cm.PlayerCritBaseRate) != t[x + W_Crit]))
                throw new Exception("武器の能力値が表と違う: " + BaseIdOf(w) + (PlusOf(w) > 0 ? "+" : ""));
            if (w == 0 && (cm.PlayerAttackPower != t[TI.AttackPower] || ctx.playerDefenseBase != t[TI.PlayerDefBase] || ctx.playerArmorPenBase != 0))
                throw new Exception("武器なしの能力値が表と違う");
        }

        /// <summary>本物の側の基礎の会心率 (表の値・AxCrit.RefCheck が照合する)。</summary>
        public static int CritBits(int w)
        {
            var t = SimTables.T;
            return w > 0 ? t[t[TI.ItemBase] + TI.I_Wpn + WBase + w * WS + W_Crit] : t[t[TI.ItemBase] + TI.I_Crit + AxCrit.C_Base];
        }
    }
}
