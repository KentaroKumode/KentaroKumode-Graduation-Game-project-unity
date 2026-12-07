using System;
using System.Collections.Generic;
using UnityEngine;
using GameLoop;
using EventSystem;

namespace AutoTest
{
    public partial class AutoRunner
    {
        /// <summary>
        /// 人が遊ぶ時の助言 (<see cref="UltraAdvisor"/>) 用: 買いの序列と Ultra の重みを、 <see cref="Begin"/> と RunOne (AutoRunner.Step) が
        /// ラン開始までに入れるのと同じ値にする。 <b>Begin / Step の該当の行を変えたら、 ここも合わせる。</b>
        /// 入れるのは BOT の判断の入力 (AutoTest の static) だけ ── ゲームの数値・メタ進行・乱数には触らない (Begin のその部分は写していない)。
        /// 学習のファイルは書かない (<see cref="LearnedPriorityProvider.NoWrite"/>)。 Ultra でない・重みが無い時は false。
        /// </summary>
        /// <summary>Begin() と ApplyAdviceConfig() の共通 Super/Ultra フラグ設定（航行計画・測量・学習危険度・防ぎ切り規則）。</summary>
        private void ApplySuperSkillFlags(bool isSuperSkill)
        {
            if (isSuperSkill)
            {
                v3.superDefense = true;
                v3.superConsumables = true;
                v3.superNav = true;
                v3.macroPlan = true;
                v3.phase3Ranked = true;
                UseLearnedDanger = true;
                AvoidLoseRate = v3.avoidLoseRate;
            }
            wiringMistakeRate = isSuperSkill ? 0f : optimalMistakeRate;
            FreeBlockRule = isSuperSkill;
        }

        internal bool ApplyAdviceConfig(int difficulty)
        {
            MetaProfileHelper.SetCurrent(metaProfile);
            LearnedPriorityProvider.SampleBonusEnabled = (learnTier || learningWorker) && !measureNoExplore;
            LearnedPriorityProvider.UseIttBeta = useIttBeta;
            LearnedPriorityProvider.IttStrict = ittStrict;
            if (wiringSkill != WiringSkill.Ultra || !UltraMacroPolicy.EnsureLoadedForDifficulty(ultraProfile, difficulty)) return false;

            LearnedPriorityProvider.IttMode = ittRawPt ? LearnedPriorityProvider.IttScoreMode.RawPt : LearnedPriorityProvider.IttScoreMode.RankMap;
            if (useIttBeta && ittRawPt)
            {
                LearnedPriorityProvider.PowerCuts = (float[])LearnedPriorityProvider.PowerCutsClear.Clone();
                LearnedPriorityProvider.StepPerTier = LearnedPriorityProvider.StepPerTierClear;
            }
            bool isSuperSkill = EffectiveWiringSkill == WiringSkill.Super;
            ApplySuperSkillFlags(isSuperSkill);
            LearnedPriorityProvider.IttPriceK = ittPriceK >= 0f ? ittPriceK : (isSuperSkill ? superIttPriceK : 0f);
            GrantItt.Variant = isSuperSkill && superOwnItt ? "super" : "";
            GrantItt.FocusAxes.Clear();
            if (!string.IsNullOrEmpty(buyAxisFocus))
                foreach (var a in buyAxisFocus.Split(',', '、')) if (a.Trim().Length > 0) GrantItt.FocusAxes.Add("秘宝・" + a.Trim());
            LearnedPriorityProvider.IttTimingMul = ittTimingMul;
            BotHooks.AxisFocus = buyAxisFocus ?? "";
            BotHooks.AxisFocusBonus = buyAxisFocusBonus;
            BotHooks.BranchFocus = buyBranchFocus ?? "";
            BotHooks.BanIds.Clear();
            foreach (var t in (botBanItemIds ?? "").Split(',', '、')) if (t.Trim().Length > 0) BotHooks.BanIds.Add(t.Trim());
            LearnedPriorityProvider.IttMaskPct = Mathf.Clamp(ittMaskPct, 0, 100);
            LearnedPriorityProvider.BuyTierCount = isSuperSkill ? superBuyTiers : optimalBuyTiers;
            LearnedPriorityProvider.GateRaw = v3.tierGateRaw;
            if (!string.IsNullOrEmpty(superTierRankCuts))
            {
                var cuts = Array.ConvertAll(superTierRankCuts.Split('/'), int.Parse);
                LearnedPriorityProvider.TierRankCuts = cuts;
                LearnedPriorityProvider.BuyTierCount = cuts.Length + 1;
            }
            EventChoiceScorer.AimEnd2 = aimEnd2;
            EventChoiceScorer.TerminalPoints = (d, r) => RewardBaseScore(d, r);      // RunOne がラン開始時に入れる物
            try { PolicyParameters.ReloadFromDisk(MetaProfileHelper.LearningRoot()); } catch { }      // Begin と同じ (読むだけ)
            try { EventChoiceLearningStats.Reload(MetaProfileHelper.LearningRoot()); } catch { }
            LearnedPriorityProvider.NoWrite = true;
            try
            {
                LearnedPriorityProvider.Reload(TierLearningRoot, writeMarkdown: false);          // Begin の最後の読み込み
                LearnedPriorityProvider.SwitchToChallengeScore(BotLearningBandScore);            // ラン開始時の帯の切り替え
                try { EncounterDangerStats.Reload(TierLearningRoot); } catch { }                 // Begin と同じく戦闘名の危険度も読み込む
            }
            finally { LearnedPriorityProvider.NoWrite = false; }
            return true;
        }

        // ── 以下、 助言の答え。 どれも BOT がランの中で通る関数をそのまま呼ぶ (実行はしない) ──

        /// <summary>端子の報酬 (戦闘後・イベント)。 -1 = 受け取らない。 計装 (TerminalPolicyDiag) には 1 件足される。</summary>
        internal int AdviseTerminal(IReadOnlyList<string> offer) => ChooseTerminalReward(offer, false);

        /// <summary>イベントの選択肢 (DoEvent と同じ順)。 値付けは BOT の乱数 (探索・同点) を引くので、 同じイベントでも毎回同じとは限らない。</summary>
        internal int AdviseEvent(EventDefinition cur, RunState run)
        {
            if (cur == null || cur.choices == null || cur.choices.Count == 0) return GameHooks.NoAdvice;
            int idx = PickSafeChoice(cur);
            if (IsUltraMacroActive && !ablateEvent && !AshBaseEvent.IsBase(cur)) idx = UltraChooseEvent(cur, run, idx);
            if (!EventEncounter.IsChoiceSelectable(cur, idx, run)) idx = PickSafeChoice(cur);
            return idx;
        }

        /// <summary>休憩の手 (GameHooks.AdviceRest の番号)。 Ultra の休憩の判断が有効な重みの時だけ。</summary>
        internal int AdviseRest(GameManager gm)
        {
            if (!IsUltraMacroActive || !UltraMacroPolicy.UnshackledRest) return GameHooks.NoAdvice;
            int r = GameHooks.NoAdvice;
            ExecuteUltraRest(gm, UltraMacroPolicy.Choose, a => r = a);
            return r;
        }

        /// <summary>門の工程 step (1 血・2 秘宝・3 転送) の答え。 BOT は工程を順に実行しながら決めるが、 ここは今の状態のまま各工程を決める。</summary>
        internal int AdviseGate(GameManager gm, int step)
        {
            var run = gm?.Run;
            if (run == null || gateBotSkipsAll) return GameHooks.NoAdvice;
            if (IsUltraMacroActive && UltraMacroPolicy.UnshackledGate)
            {
                int r = GameHooks.NoAdvice;
                ExecuteUltraGate(gm, UltraMacroPolicy.Choose, step, a => r = a);
                return r;
            }
            switch (step)      // RunOne の門の行と同じ
            {
                case 1: return gateBotPaysBlood && GateBoons.BotDecideBlood(run) ? 1 : 0;
                case 2: return gateBotPaysRelics ? GateBoons.BotDecideRelicIndex(run) : -1;
                default: return gateBotPaysTransfer && GateBoons.BotDecideTransfer(run) ? 1 : 0;
            }
        }

        /// <summary>航行の次の手 (GameHooks.AdviceNav の番号)。 DoNavigateFree を実行なしで 1 回通す。
        /// BOT が層の中で持つ記憶 (行動の数・通った点・追跡者の見え方) はこの呼び出しのたびに進むので、 呼ぶ側は同じ盤面で 2 度呼ばない。</summary>
        internal int AdviseNav(GameManager gm)
        {
            var mm = MapSystem.MapManager.Instance;
            if (gm?.Run == null || mm == null || !mm.IsFreeMap || mm.Sim == null || mm.CurrentMap == null) return GameHooks.NoAdvice;
            int at = mm.Sim.Me; bool had = _freeMapSurveyAt.Contains(at);
            _navDryOn = true; _navDryAct = GameHooks.NoAdvice;
            try { DoNavigateFree(gm, mm); }
            finally { _navDryOn = false; if (!had) _freeMapSurveyAt.Remove(at); }      // 測量は人がするまで「した」ことにしない
            return _navDryAct;
        }

        /// <summary>店の次の手 (GameHooks.AdviceShop の番号)。 DoShop の Ultra の道 (店の頭の買い物 → ExecuteUltraShop) を 1 手ずつ写す。
        /// shortcut: BOT は店の頭の買い物を入店の時に 1 回だけ通す。 ここは盤面から毎回決め直す (抜くのだけは値段で「済んだ」を見分ける)。 振り直しの監査 (AuditedReroll) は写していない。</summary>
        internal int AdviseShop(GameManager gm)
        {
            var sm = ItemSystem.Shop.ShopManager.Instance; var inv = sm != null ? sm.Current : null; var run = gm?.Run;
            if (run == null || inv?.slots == null || ablateShop || !IsUltraMacroActive) return GameHooks.NoAdvice;
            if (!ReferenceEquals(inv, _advShopInv)) { _advShopInv = inv; _advShopRemovePrice = gm.TerminalRemovePrice; }
            if (!UltraMacroPolicy.UnshackledShopFull)      // 物資の包・囮罠
            {
                if (run.provision < run.provisionCap && sm.ProvisionPacksLeft > 0 && run.coins >= ItemSystem.Shop.ShopManager.ProvisionPackPrice) return -3;
                if (MapSystem.FreeMove.FloorPlan.HasWanderer(run.Depth) && CountConsumable(run, ItemIds.Lure) < 2
                    && ItemSystem.Shop.ShopManager.CanAddConsumable(run) && !BotHooks.IsBanned(ItemIds.Lure)
                    && run.coins >= Math.Max(20, MapSystem.FreeMove.FreeMapParams.ShopLurePrice)) return -4;
            }
            if (!UltraMacroPolicy.UnshackledShopTermExch && !terminalsLeaveDeck)      // DoShopTerminals: 買う → 抜く
            {
                var idx = new List<int>(); var ids = new List<string>();
                for (int i = 0; i < gm.TerminalShop.Count; i++)
                {
                    var t = gm.TerminalShop[i];
                    if (!t.sold && run.coins - t.price >= TerminalShopReserve) { idx.Add(i); ids.Add(t.id); }
                }
                int pick = ids.Count > 0 ? ChooseTerminalReward(ids, true) : -1;
                if (pick >= 0) return 200 + idx[pick];
                int cut = PruneTarget(run);
                if (cut >= 0 && gm.TerminalRemovePrice == _advShopRemovePrice && gm.CanRemoveTerminal && run.coins - gm.TerminalRemovePrice >= TerminalShopReserve) return 300 + cut;
            }
            if (!UltraMacroPolicy.UnshackledShopFull && inv.rerollCount == 0)      // 店の頭の振り直し (紹介状のただの 1 回・算盤)
            {
                int rp = inv.CurrentRerollPrice;
                if (!inv.freeRerollUsed && run.OwnsPassive(ItemIds.MacroLetter)) return -1;
                if (run.OwnsPassive(ItemIds.MacroAbacus) && run.abacusStacks < ItemSystem.PassiveSkills.Effects.MacroAbacus.MaxStacks && rp > 0 && run.coins >= rp + AbacusRerollReserve) return -1;
            }
            int r = GameHooks.NoAdvice;
            bool Buy(int i)      // DoShop の Buy と同じ足切り (買わずに覚えるだけ)
            {
                var s = inv.slots[i];
                if (r != GameHooks.NoAdvice || s == null || s.sold || s.price > ProvisionPayment.PolicyAffordable(run) - _shopReserve) return false;
                if (s.kind == ItemSystem.Shop.ShopSlotKind.Consumable && !ItemSystem.Shop.ShopManager.CanAddConsumable(run)) return false;
                if (s.kind == ItemSystem.Shop.ShopSlotKind.Passive && (run.OwnsPassive(s.itemId) || BotHooks.BlocksFocusSlot(run, s.itemId))) return false;
                if (BotHooks.IsBanned(s.itemId)) return false;
                r = i; return false;
            }
            ExecuteUltraShop(gm, sm, inv, Buy, UltraMacroPolicy.Choose, () => r != GameHooks.NoAdvice, a => { if (r == GameHooks.NoAdvice) r = a; });
            return r == GameHooks.NoAdvice ? -2 : r;      // 何も選ばずに抜けた = 店を出る
        }
        private ItemSystem.Shop.ShopInventory _advShopInv; private int _advShopRemovePrice;
    }
}
