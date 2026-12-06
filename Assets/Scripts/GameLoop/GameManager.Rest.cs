using System;
using System.Collections.Generic;
using UnityEngine;
using Codex;
using CombatSystem;
using EventSystem;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using MapSystem;

namespace GameLoop
{
    /// <summary>GameManager: 休憩・武器の段の強化・面の除去。
    /// (前哨基地の武器の自動強化と、 休憩・前哨基地のダイス強化への回り道は 2026-11-12 に削除・GAME.md §24)</summary>
    public partial class GameManager
    {
        /// <summary>休憩でHP回復を選択（回復と強化は択一）。</summary>
        public void RestHeal()
        {
            if (CurrentPhase != GamePhase.RestStop) return;
            float ratio = (ActiveModifier?.restHealMultiplier ?? 0.3f) + TakeRestHealBonus();
            // 〈遅い回復〉: **あらゆる回復に掛かる**ので休憩地点にも適用する。
            int heal = Mathf.CeilToInt(Run.playerMaxHP * ratio
                                       * MetaProgression.MetaDebuffApplicator.GetHealMultiplier()
                                       * (1f + MetaProgression.MetaBuffApplicator.GetRestHealPct() / 100f));   // 整備盤〈補給ユニット〉 (2026-11-23)
            int gained = ApplyRestHealAndChronicle(heal);
            Log($"休憩回復: +{gained}HP ({(int)(ratio*100)}%) (現在: {Run.playerHP}/{Run.playerMaxHP})");
            ReturnToMapOrClearFloor();
        }

        /// <summary>「休む」で回復する見込み (休憩の画面が先に見せる・<see cref="RestHeal"/> と同じ式。 上乗せは取り出さずに読むだけ)。</summary>
        public int RestHealPreview
        {
            get
            {
                if (Run == null) return 0;
                float ratio = (ActiveModifier?.restHealMultiplier ?? 0.3f) + (Run.nextRestHealBonusPct > 0 ? Run.nextRestHealBonusPct / 100f : 0f);
                return Mathf.CeilToInt(Run.playerMaxHP * ratio
                                       * MetaProgression.MetaDebuffApplicator.GetHealMultiplier()
                                       * (1f + MetaProgression.MetaBuffApplicator.GetRestHealPct() / 100f));
            }
        }

        private int ApplyRestHealAndChronicle(int healAmount)
        {
            int beforeHP = Run.playerHP;
            Run.playerHP = Mathf.Min(Run.playerMaxHP, Run.playerHP + healAmount);
            int gained = Run.playerHP - beforeHP;
            RunChronicle.Rest(Run, gained, beforeHP, Run.playerMaxHP);
            return gained;
        }

        /// <summary>イベント「次の休憩の回復+N%」(2026-11-12) で積んだ上乗せ (最大 HP に対する割合) を取り出して 0 に戻す。
        /// 回復する休憩 (休む・多めに休む) だけが使う ── 鍛える・面を外すを選んだ休憩では残る。</summary>
        private float TakeRestHealBonus()
        {
            if (Run == null || Run.nextRestHealBonusPct <= 0) return 0f;
            float b = Run.nextRestHealBonusPct / 100f;
            Log($"休憩の回復の上乗せ: 最大 HP の +{Run.nextRestHealBonusPct}%");
            Run.nextRestHealBonusPct = 0;
            return b;
        }

        // ===== 武器Tier強化＆限界突破システム =====
        public const int MaxLimitBreak = 10;

        /// <summary>その武器の家系と段 (items.json の family / tier)。 進行武器でなければ (null, 0)。
        ///
        /// <para><b>id を綴りで切らない</b> (2026-09-22)。 id は表示名なので、
        /// 正規表現で <c>_tN</c> を取り出す旧実装は品名を変えた瞬間に黙って外れる。</para></summary>
        private static (string family, int tier) FamilyTierOf(string weaponId)
        {
            var d = string.IsNullOrEmpty(weaponId) ? null : ItemDatabase.Instance?.GetItem(weaponId);
            return d == null ? (null, 0) : (d.family, d.tier);
        }

        /// <summary>同家系の次に存在するTier武器ID。無ければ null（=最上位Tier）。</summary>
        public static string NextTierWeaponId(string weaponId)
        {
            var (family, n) = FamilyTierOf(weaponId);
            if (string.IsNullOrEmpty(family) || n <= 0) return null;  // 竜閃等は強化対象外
            var db = ItemDatabase.Instance;
            if (db == null) return null;
            for (int k = n + 1; k <= n + 5; k++)
            {
                var next = db.GetWeapon(family, k);
                if (next != null) return next.id;
            }
            return null;
        }

        /// <summary>強化の行き先。 <b>純家系のラダーを 1 段上がるだけ</b>。
        ///
        /// <para>2026-09-21 に複合武器を廃止するまでは、 ここが「純 T4 と複合 T4 の分岐」で、
        /// 学習済み regβ による選択・同点の乱択・探索ホールドアウトを抱えていた。
        /// 分岐先が無くなったので、 判断そのものが消えている (GAME.md §24)。</para></summary>
        public static string ChooseUpgradeTarget(RunState run)
            => NextTierWeaponId(run?.equippedWeaponId);

        /// <summary>現在の総合強化段階。進行武器: (tier-1)*2 + plus + 業物。非進行Tier武器: tier番号-1。</summary>
        private static int OverallStage(RunState run)
        {
            var (fam, n) = FamilyTierOf(run.equippedWeaponId);
            if (string.IsNullOrEmpty(fam) || n <= 0) return 0;
            // **2026-09-05: T1 廃止で起点が T2 になった** ── WeaponProgression と同じ数え方に揃える。
            //   T2=0 / T2+=1 / T3=2 / T3+=3 / T4=4 / T4+=5
            if (ItemSystem.PassiveSkills.WeaponProgression.IsProgressionWeapon(run.equippedWeaponId))
                return System.Math.Max(0, (n - 2) * 2 + (run.weaponPlus > 0 ? 1 : 0) + run.limitBreakStage);
            return n - 1;
        }

        /// <summary>T4+ までの段階別コスト表 (stage 0..4 の 5 段)。
        ///
        /// <para><b>2026-09-05 再ベース。</b> T1 廃止で段が 8 → 6 になり、 必要な強化回数が
        /// 7 → 5 に減った。 旧表 <c>{1,1,2,2,3,3,4}</c> の合計 16 をそのまま維持すると
        /// 素材が余りすぎる (素材の使い道は武器強化ただ 1 つしかない) ので、
        /// <b>合計 16 を保ったまま 5 段へ配り直した</b> ── <c>{2,2,3,4,5}</c>。
        /// 後ろほど重くしてあるので、 T4 へ届かせるかどうかが判断になる。</para></summary>
        private static readonly int[] WeaponUpgradeCostTable = { 2, 2, 3, 4, 5 };

        /// <summary>次の1段階強化に必要な素材数。 強化不可なら int.MaxValue。
        /// コスト表は T4+ までの {1,1,2,2,3,3,4} だけ。
        ///
        /// **2026-08-10: 業物 (限界突破) を廃止した。** 進行武器の強化は **T4+ が終点**。
        /// 廃止理由は §24 ── 業物は「与ダメ +20%/lv」の素の倍率で、 素材の唯一の
        /// 後半シンクでもあったため、 ショップ価格 (搾取経済) の効きが素材価格の
        /// 2^N カーブを通って **log で潰れ**、 挑戦デバフに段差を作れなくなっていた。
        /// 代償は敵HPの後半層 −10% (<see cref="CombatSystem.CombatManager"/> 側)。</summary>
        public static int WeaponUpgradeCost(RunState run)
        {
            if (run == null) return int.MaxValue;
            bool prog = ItemSystem.PassiveSkills.WeaponProgression.IsProgressionWeapon(run.equippedWeaponId);
            int stage = OverallStage(run);
            if (stage >= WeaponUpgradeCostTable.Length) return int.MaxValue;
            int cost = WeaponUpgradeCostTable[stage];
            if (prog)
            {
                // T4+ (次 Tier 無し かつ + 済み) が終点。 これ以上は素材を受け付けない。
                bool atTopPlus = run.weaponPlus > 0 && NextTierWeaponId(run.equippedWeaponId) == null;
                if (atTopPlus) return int.MaxValue;
                return cost;
            }
            if (NextTierWeaponId(run.equippedWeaponId) != null) return cost;
            return int.MaxValue;
        }

        /// <summary>素材を消費できる先 (武器強化・端子の強化) が残っているか。
        ///
        /// **業物廃止 (2026-08-10) で必要になった判定。** T4+ 到達後の進行武器は素材を
        /// 受け付けなくなったので、 素材は完全な死に資源になる。
        /// ショップは在庫無限で売り続けるため、 **買う側**がここを見て止まること。
        /// (旧: 装備ダイスの強化 DiceEnhance も消費先に数えていたが、 ダイスの品が無いので常に false だった。 2026-11-12 削除)</summary>
        public static bool CanSpendMaterials(RunState run)
        {
            if (run == null) return false;
            return WeaponUpgradeCost(run) != int.MaxValue || HasUpgradableTerminal(run);   // 2026-11-20: 休憩の「端子を強化する」も素材の使い道
        }

        // ===== 休憩: 端子を強化する (2026-11-20・作者承認・数値は仮) =====
        //   素材を払って、 山札の端子 1 枚 (強化できる端子) を強化した端子 (名前の後ろに「＋」・TerminalIds.Upgraded) に差し替える。
        //   値段は 1 回目 4・以後 1 回ごとに +2 (このランの間・RunState.terminalUpgrades)。 休憩の行動を使う (回復・鍛える・抜く・強化から 1 つ)。

        /// <summary>端子の強化の 1 回目の値段 (素材) / 1 回ごとに上がる量。</summary>
        public const int TerminalUpgradeBaseCost = 4, TerminalUpgradeCostStep = 2;

        /// <summary>次に端子を強化する値段 (素材)。</summary>
        public static int TerminalUpgradeCost(RunState run)
            => TerminalUpgradeBaseCost + TerminalUpgradeCostStep * (run != null ? run.terminalUpgrades : 0);

        /// <summary>山札に強化できる端子があるか。</summary>
        public static bool HasUpgradableTerminal(RunState run)
        {
            if (run?.terminalDeck == null) return false;
            foreach (var id in run.terminalDeck) if (TerminalCards.CanUpgrade(id)) return true;
            return false;
        }

        /// <summary>休憩: 素材を払って、 山札の deckIndex 枚目を強化した端子に差し替える (休憩の行動を使う)。 強化できない・素材が足りなければ false (休憩は続く)。</summary>
        public bool RestUpgradeTerminal(int deckIndex)
        {
            if (CurrentPhase != GamePhase.RestStop || Run?.terminalDeck == null || deckIndex < 0 || deckIndex >= Run.terminalDeck.Count) return false;
            string id = Run.terminalDeck[deckIndex];
            int cost = TerminalUpgradeCost(Run);
            if (!TerminalCards.CanUpgrade(id) || Run.weaponMaterials < cost) return false;
            string up = TerminalIds.Upgraded(id);
            Run.terminalDeck[deckIndex] = up;
            Run.weaponMaterials -= cost;
            Run.terminalUpgrades++;
            Log($"端子を強化した (休憩): {id} → {up} (素材 -{cost}・残 {Run.weaponMaterials}・{Run.terminalUpgrades} 回目)");
            ReturnToMapOrClearFloor();
            return true;
        }

        /// <summary>武器強化で Tier が進んだ際に通知される (旧ID, 新ID)。
        /// L1 学習が中間 Tier を acquiredItemsEver に記録するためのフック。
        /// 同一 Tier 内の + 昇格は通知しない (Tier ID が変わらないため)。</summary>
        public static event System.Action<string, string> OnWeaponTierUpgraded;

        /// <summary>武器を1段階強化。進行武器: T_n→T_n+→次Tier→…→**T4+ で終点**。
        /// 非進行Tier武器: 従来のTier置換。free=true で素材消費なし（鍛冶の霊薬）。
        /// 2026-08-10: 業物 (T4+ 以降の限界突破) を廃止。 T4+ 到達後は
        /// <see cref="WeaponUpgradeCost"/> が int.MaxValue を返すのでここへ来ない。</summary>
        public static bool TryUpgradeWeapon(RunState run, bool free = false)
        {
            if (run == null) return false;
            int cost = WeaponUpgradeCost(run);
            if (cost == int.MaxValue) return false;
            if (!free && run.weaponMaterials < cost) return false;

            string prevWeaponId = run.equippedWeaponId;
            bool prog = ItemSystem.PassiveSkills.WeaponProgression.IsProgressionWeapon(run.equippedWeaponId);
            if (prog)
            {
                if (run.weaponPlus == 0)
                {
                    run.weaponPlus = 1;                 // T_n → T_n+
                }
                else
                {
                    // T_n+ → T_{n+1}。 T4+ は WeaponUpgradeCost が int.MaxValue を返すのでここへ来ない
                    //   (業物は 2026-08-10 に、 純／複合の分岐は 2026-09-21 に複合武器ごと廃止・GAME.md §24)。
                    string next = ChooseUpgradeTarget(run);
                    if (next == null) return false;
                    if (GameHooks.WeaponTierCap > 0 && FamilyTierOf(next).tier > GameHooks.WeaponTierCap) return false;   // [測定] 段の上限
                    run.equippedWeaponId = next; run.weaponPlus = 0;
                }
            }
            else
            {
                string next = NextTierWeaponId(run.equippedWeaponId);
                if (next == null) return false;
                if (GameHooks.WeaponTierCap > 0 && FamilyTierOf(next).tier > GameHooks.WeaponTierCap) return false;   // [測定] 段の上限
                run.equippedWeaponId = next;
            }
            if (!free) run.weaponMaterials -= cost;
            // 実績〈鍛え上げ〉〈四つの得物〉: 段階式の武器が T4+ (これ以上鍛えられない) になった
            if (prog && run.weaponPlus > 0 && NextTierWeaponId(run.equippedWeaponId) == null)
                MetaProgression.Achievements.AchievementService.NoteWeaponMaxed(FamilyTierOf(run.equippedWeaponId).family);
            if (prevWeaponId != run.equippedWeaponId)
            {
                Loadout.KeepOnlyEquippedWeapon(run);   // 武器は 1 本だけ: 前の段の武器を所持に残さない (2026-11-11)
                OnWeaponTierUpgraded?.Invoke(prevWeaponId, run.equippedWeaponId);
                // 行動台帳: Tier が上がったときだけ積む。 素材を注いだだけで
                //   段が上がらない回は「山」ではないので載せない。
                bool apex = NextTierWeaponId(run.equippedWeaponId) == null;
                RunChronicle.Forge(run,
                    apex ? RunChronicle.ForgeApex : RunChronicle.ForgeUpgrade,
                    run.equippedWeaponId, cost);
            }
            // 天工開物: 武器を強化するたび、 このランの爆発の基礎 +8 (累積・この品を持っている間の強化・HeatEffects.TenkouKaibutsu)
            if (run != null && run.OwnsPassive(ItemIds.HeavenlyCraft))
            {
                run.heavenlyCraftUpgrades++;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[天工開物] 武器強化 → 以後の爆発の基礎 +{ItemSystem.PassiveSkills.Effects.TenkouKaibutsu.PerUpgrade * run.heavenlyCraftUpgrades}");
            }
            return true;
        }

        public void RestUpgrade()
        {
            if (CurrentPhase != GamePhase.RestStop) return;

            // 1 回の休憩で 1 段だけ。 武器を強化できなければ回復に切り替える。
            //   (旧: 2026-07-18〜 武器が強化不可ならダイス強化 (DiceEnhance) へ回っていたが、 ダイス強化は 2026-08-15 に止めてあり
            //    TryUpgradeEquipped が常に false を返す死んだ回り道だった。 2026-11-12 に削除)
            int wcost = WeaponUpgradeCost(Run);
            bool weaponPossible = wcost != int.MaxValue && Run.weaponMaterials >= wcost;
            if (!weaponPossible)
            {
                Log($"武器強化 不可 (必要{wcost}/所持{Run.weaponMaterials}) → 回復に切替");
                RestHeal();
                return;
            }
            else
            {
                int before = Run.weaponMaterials;
                int steps = 0;
                for (int k = 0; k < 2; k++)
                {
                    int wc = WeaponUpgradeCost(Run);
                    if (wc == int.MaxValue || Run.weaponMaterials < wc || !TryUpgradeWeapon(Run)) break;
                    steps++;
                }
                if (steps > 0)
                {
                    int used = before - Run.weaponMaterials;
                    Log($"武器強化 ×{steps}: {Run.equippedWeaponId}{(Run.weaponPlus > 0 ? "+" : "")} 業物Lv{Run.limitBreakStage} (素材-{used}, 残{Run.weaponMaterials})");
                }
            }
            SetPhase(GamePhase.MapNavigation);
        }

        // [削除 2026-11-18] 休憩で面を外す (TryGetFaceRemovalCost / RestRemoveFace)。 ADR-0015: 賽を装備する形になり、 面は賽が持つ (作者 p11)。

    }
}
