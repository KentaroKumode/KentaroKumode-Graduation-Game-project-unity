// 山札の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表と見張り・突き合わせの持たせ方・本物の側の戦闘ごとの見張りと Snap。
// 山札の軸 = items.json の Passive で axis = 山札 (19 品)。 山札の品は端子の流れ (基本でない札を持つ戦闘・AxTerm.Mode ≠ 0) でだけ通す:
//   基本の山札だけの戦闘 (5 枚 = 手札) は GPU の基本の道 (SimKernel.Turn の term = false) が山札の出し入れを持たないので、 〈早回しのゼンマイ〉〈無銘の設計図〉などの
//   毎ターンの切り直しが写せない。 --items deck / deck+ は端子の流れ (AxTerm.Mode = 2) を自動で立てる。 基本の道へ山札の品を持たせる経路は無い (Pool が作らない)。
using System;
using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxDeck
    {
        /// <summary>CPU: 番号 → 品の id。 効果クラスの品は SkillId・ほかは GameLoop.ItemIds の定数。</summary>
        public static void Register()
        {
            ItemReg.Add(Tongs, ItemIds.DeckTongs); ItemReg.Add(Switchboard, ItemIds.DeckSwitchboard); ItemReg.Add(SparePlug, ItemIds.DeckSparePlug); ItemReg.Add(Toolbox, ItemIds.DeckToolbox);
            ItemReg.Add(Clasp, ItemIds.DeckClasp); ItemReg.Add(AuxGear, ItemIds.DeckAuxGear); ItemReg.Add(IdleWeight, ItemIds.DeckIdleWeight); ItemReg.Add(Rewind, ItemIds.DeckRewind);
            ItemReg.Add(Mold, ItemIds.DeckMold); ItemReg.Add(Crucible, ItemIds.DeckCrucible); ItemReg.Add(Blueprint, ItemIds.DeckBlueprint); ItemReg.Add(Seamless, ItemIds.DeckSeamless);
            ItemReg.Add(Folded, ItemIds.DeckFolded); ItemReg.Add(Bag, ItemIds.DeckBag); ItemReg.Add(Workbench, ItemIds.DeckWorkbench); ItemReg.Add(Ash, ItemIds.DeckAsh);
            ItemReg.Add(Engine, ItemIds.DeckEngine); ItemReg.Add(Pride, ItemIds.DeckPride); ItemReg.Add(Broom, ItemIds.DeckBroom);
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。 効果クラスは 2 品だけ・残りは旗か戦闘の始め (出来事なし)。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Tongs: return new[] { PST.OnTerminalDispose };
                case Switchboard: return new[] { PST.OnPostDealDamage };
                default: return new PST[0];
            }
        }

        static int ExpectFlags(int code) { var st = new St(); Loadout.Push(ref st, code); return Flags(ref st); }

        /// <summary>表と見張り (SimTables.BuildItems が呼ぶ)。</summary>
        public static void Tables(int[] it, RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の山札の品 (Passive・axis = 山札) と登録が 1 対 1 か
            var ids = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.GetProperty("category").GetString() == "Passive" && e.TryGetProperty("axis", out var ax) && ax.ValueKind == System.Text.Json.JsonValueKind.String && ax.GetString() == AxisRules.Deck)
                    ids.Add(e.GetProperty("id").GetString());
            for (int c = Band.Deck; c < Band.Role; c++)
                if (ItemReg.Id[c] != null && !ids.Remove(ItemReg.Id[c])) throw new Exception("山札でない品を山札の帯に登録した: " + ItemReg.Id[c]);
            if (ids.Count > 0) throw new Exception("山札の品で移していない物: " + string.Join(",", ids));
            // 効果クラスを持つのは 2 品だけ (〈焼き入れの挟み〉〈仕込みの切替器〉)・ほかは TerminalCards の旗か BeginTerminalDeck
            for (int c = Band.Deck; c < Band.Role; c++)
            {
                string id = ItemReg.Id[c]; if (id == null) continue;
                bool has = PassiveSkillRegistry.Get(id) != null;
                if (has != (c == Tongs || c == Switchboard)) throw new Exception("山札の品の効果クラスの有無が想定と違う: " + id);
                // 旗: 品を 1 つだけ持たせた時の TerminalCards.DeckItemsOf が GPU の旗 (AxDeck.Flags) と同じか
                var r0 = new RunState(); r0.ownedPassiveItems.Add(id);
                if ((int)TerminalCards.DeckItemsOf(r0) != ExpectFlags(c)) throw new Exception("山札の品の旗が本物と違う: " + id + " 本物 " + TerminalCards.DeckItemsOf(r0) + " / GPU " + (DeckItems)ExpectFlags(c));
            }
            // 〈留め金の栞〉〈取っておきの銀弾〉は残す印で残した端子を発動したターンだけ働く。 BOT の残す方策が None (既定) の間は一度も働かない (効果を写していない)
            if (RefSuper.Runner.EffectiveHandKeepPolicy != AutoTest.AutoRunner.HandKeepPolicy.None) throw new Exception("BOT の残す方策が None でない: 〈留め金の栞〉〈取っておきの銀弾〉を移していない");
            if (TerminalCards.CarryMode != HandCarryMode.Pick) throw new Exception("手札の規則が Pick でない");
            // 戦闘の始めの上乗せの口 (種火・山札 / 挑戦カード〈手捌き〉〈追い打ち〉〈刃研ぎ〉〈手馴染み〉〈目詰まり〉) は 0
            CardRules.Load();
            if (/* [rest-c] 種火・山札 (GetSparkDeckOpeningDraw) は AxDie.BeginBattle */ CardRules.OpeningDraw != 0 || CardRules.PursuitHand != 0 || CardRules.BladeAtk != 0 || CardRules.PursuitAtk != 0 || CardRules.DisposeBlock != 0)
                throw new Exception("山札の戦闘の始めの上乗せの口 (種火・山札 / 挑戦カード) が 0 でない: 移していない");
            // 端子の出来事 (使い捨て 1 枚ごとの OnTerminalDispose) を聞く品は〈焼き入れの挟み〉だけ (AxTerm.Table の見張りが他の 3 つと合わせて確かめる)
        }

        static readonly int[] Kit = { Crucible, Ash, Bag, Pride, Tongs };   // 使い捨ての回数で量が溜まる組

        /// <summary>突き合わせの持たせ方。 "deck" = 山札の軸の 19 品から 1〜3 個 (基本でない札を 3〜6 枚足した山札・端子の流れ)・
        /// "deck+" = 使い捨ての回数・補助・常設で量が溜まる組 (〈再利用のるつぼ〉〈廃材組みの蒸気機関〉〈解体屋の袋〉〈切り捨ての半券〉〈焼き入れの挟み〉) + 1〜3 個・
        /// 追加の札は使い捨て・補助・常設・条件つきの札だけから (AxTerm.PoolBias)。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode == "deck+kit") { foreach (int kc in Kit) it[TI.I_Kit + it[TI.I_KitCount]++] = kc; return true; }   // 混ぜた組 (mix+) の山札の軸の溜める組 (端子の流れの時だけ・追加の札の絞りは立てない)
            if (mode != "deck" && mode != "deck+") return false;
            it[TI.I_Mode] = 1;
            if (AxTerm.Mode == 0) AxTerm.Mode = 2;   // 端子の流れ (基本でない札 3〜6 枚) を立てる。 --deck term が先に来ていれば 1〜3 枚のまま
            if (mode == "deck+")
            {
                foreach (int kc in Kit) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
                AxTerm.PoolBias = 1;
            }
            for (int c = Band.Deck; c < Band.Role; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

        // ── 本物の側 (RefHarness) ──

        /// <summary>戦闘の始め (StartCombat の後): 本物の旗と手札 +N が GPU と同じか。</summary>
        public static void RefCheck(TerminalDeckState deck, RunState run)
        {
            if (deck == null) return;
            var st = new St();
            foreach (var id in run.ownedPassiveItems) { if (ItemReg.Code.TryGetValue(id, out int c)) Loadout.Push(ref st, c); }
            int want = Flags(ref st);
            if ((int)deck.state.deckItems != want) throw new Exception("山札の旗が GPU と違う: 本物 " + deck.state.deckItems + " / GPU " + (DeckItems)want);
            int hb = AxisRules.Owns(run, ItemIds.DeckToolbox) && run.terminalDeck.Count <= TerminalCards.ToolboxMaxDeck ? TerminalCards.ToolboxHand : 0;
            if (deck.state.handBonus != hb) throw new Exception("手札 +N が GPU と違う");
        }

        /// <summary>[Snap 101〜107] 本物の山札の軸の欄 (端子の流れの戦闘だけ・AxDeck.SnapField と同じ並び)。</summary>
        public static int[] Capture(TerminalDeckState deck, RunState run)
        {
            bool term = run.terminalDeck.Exists(id => !TerminalCards.Get(id).basic);
            if (!term) return new int[SnapCount];
            var d = deck.state;
            return new[] { Snap.Pile(deck.exiled), Snap.Pile(deck.returnNext), d.shuffles, d.bagReturns, d.engineDrawTurn, d.doubleAll ? 1 : 0, d.shuffledNow };
        }
    }
}
