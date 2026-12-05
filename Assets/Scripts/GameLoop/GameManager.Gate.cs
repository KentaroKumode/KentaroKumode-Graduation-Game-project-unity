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
    /// <summary>GameManager: 〈門〉の 3 工程と、 撃破後の一択 (裂け目)。</summary>
    public partial class GameManager
    {
        /// <summary>門マス到達時に呼ばれ、GateRitual フェーズへ遷移する。</summary>
        private void BeginGateRitual()
        {
            gateBloodResolved = false;
            gateRelicResolved = false;
            gateTransferResolved = false;
            RunStats.GateReached++;
            RunStats.GateProvisionBefore += Run.provision;   // [計装] 取り置き方策の検算用 (支払い前)
            SetPhase(GamePhase.GateRitual);
            Log("地獄の果てに、大きな円盤が壁へ立てかけられている。横の文が、不思議と読める ── これは門だ。");
        }

        /// <summary>①外縁の再構成で支払う最大HPの割合。 <b>現在HPではなく最大HPを削る。</b>
        /// 門の先に休憩も前哨基地の回復も無いので、 現在HPを払う形にすると
        /// 「削られた状態で入る」だけになり、 回復手段の有無で価値が乱高下する。
        /// 最大HPを削れば<b>どう回復しても取り返せない</b>ので、 代償として一定になる。</summary>
        public const float GateBloodMaxHpPct = 0.35f;

        /// <summary>①「門の外縁を再構成するために、生物の血が必要らしい」
        /// — 捧げる = 最大HP −35% と引き換えに、 決戦中の基礎攻撃 +<see cref="GateBoons.CalcBloodAtkBonus"/>。 拒否/不能なら追い風なし (Batch B: 欠陥廃止)。</summary>
        public void OfferGateBlood(bool accept)
        {
            if (CurrentPhase != GamePhase.GateRitual) return;

            int demand = GateBoons.CalcBloodDemand(Run.playerMaxHP);
            // 最大HP を割り切ったら死ぬので、 払っても 1 以上残ることを条件にする。
            bool canPay = accept && !Run.lastStandActive && Run.playerMaxHP - demand >= 1;
            if (canPay)
            {
                int beforeMax = Run.playerMaxHP;
                int atkAdd = GateBoons.CalcBloodAtkBonus(demand);
                Run.playerMaxHP -= demand;
                int lost = Mathf.Max(0, Run.playerHP - Run.playerMaxHP);
                Run.playerHP = Mathf.Min(Run.playerHP, Run.playerMaxHP);
                if (lost > 0) MetaProgression.Achievements.AchievementService.NoteExternalHpDamage(lost);
                Run.gateBoon = GateBoons.WithBlood(Run.gateBoon, atkAdd);
                RunStats.GateBloodPaid++; RunStats.GateMaxHpPaid += demand;
                Log($"血を捧げた。外縁は再構成され、門の出力が高まった (最大HP {beforeMax}→{Run.playerMaxHP} / 基礎攻撃+{atkAdd})");
            }
            else
            {
                Log(Run.lastStandActive
                    ? "ラストスタンド中は血を流せない。追い風なしで門が動き始めた。"
                    : "今後を加味して血を流すことを拒んだ。追い風なしで門が動き始めた。");
            }
        }

        /// <summary>②で焚かれる秘宝 (ランの中の持ち物) の数 (2026-12-02: ランダム 2 個 → 選んだ 1 個)。</summary>
        public const int GateRelicDemand = 1;

        /// <summary>〈門〉の②起動で捧げられる所持秘宝の添字一覧を返す (進行品・装備中の武器を除く)。</summary>
        public List<int> GetGateRelicCandidates()
        {
            var candidates = new List<int>();
            var owned = Run?.ownedPassiveItems;
            if (owned == null) return candidates;
            for (int i = 0; i < owned.Count; i++)
            {
                string id = owned[i];
                if (string.IsNullOrEmpty(id) || id == Run.equippedWeaponId || !ItemIds.CanOfferAtGate(id)) continue;
                candidates.Add(i);
            }
            return candidates;
        }

        /// <summary>②「門を起動するために、核となる秘宝を 1 つ焚く必要があるらしい」
        /// — <paramref name="ownedIndex"/> (&gt;= 0) の秘宝 1 個を焚き、 その軸×レア度に応じた決戦バフを得る。
        /// 負値 / 拒否 / ラストスタンド / 対象外なら追い風なし (Batch B: 欠陥廃止)。</summary>
        public void OfferGateRelicAt(int ownedIndex)
        {
            if (CurrentPhase != GamePhase.GateRitual) return;

            var owned = Run?.ownedPassiveItems;
            if (ownedIndex < 0 || Run.lastStandActive || owned == null || ownedIndex >= owned.Count)
            {
                Log(Run.lastStandActive
                    ? "ラストスタンド中は秘宝を手放せない。追い風なしで起動した。"
                    : "秘宝を差し出さず、そのまま門を起動した。");
                return;
            }

            string id = owned[ownedIndex];
            if (string.IsNullOrEmpty(id) || id == Run.equippedWeaponId || !ItemIds.CanOfferAtGate(id))
            {
                Log("その秘宝は門の炉心には使えない。追い風なしで起動した。");
                return;
            }

            GateBoons.ResolveItem(id, out int kind, out int tier);
            string disp = ItemDatabase.Instance?.GetItem(id)?.displayName ?? id;
            ItemSystem.Helpers.PassiveAddHelper.RemoveAt(Run, ownedIndex);
            Run.gateBoon = GateBoons.WithRelic(Run.gateBoon, kind, tier);
            Run.gateRelicId = id;
            RunStats.GateRelicsPaid++; RunStats.GateRelicsBurned++;
            Log($"〈{disp}〉を門の炉心に焚いた。門が共鳴し始める ({GateBoons.DescribeRelicBoon(kind, tier)})");
        }

        /// <summary>旧 bool 呼び出し互換 (デバッグキー等): true なら先頭の捧げられる秘宝 1 個を焚き、 false なら拒む。</summary>
        public void OfferGateRelics(bool accept)
        {
            if (!accept) { OfferGateRelicAt(-1); return; }
            var cands = GetGateRelicCandidates();
            OfferGateRelicAt(cands.Count > 0 ? cands[0] : -1);
        }

        /// <summary>③の最低必要ゴールド (<see cref="GateBoons.TransferMinGold"/>)。 旧物資定数は計装互換のため残置。</summary>
        public const int GateProvisionDemand = 0;
        public const int GateTransferMinCoins = GateBoons.TransferMinGold;

        /// <summary>③「門が転移を開始した時、残りの金貨をすべて注ぎ込めば位相を安定させられるらしい」
        /// — 捧げる = 残り所持ゴールド全額 (最低 60G) を消費し、 各段階の開始時にシールド＋充電を得る。 拒否/不足なら追い風なし (Batch B: 欠陥廃止)。</summary>
        public void OfferGateTransfer(bool accept)
        {
            if (CurrentPhase != GamePhase.GateRitual) return;

            bool canPay = accept && !Run.lastStandActive && Run.coins >= GateBoons.TransferMinGold;
            if (canPay)
            {
                int paid = Run.coins;
                int sh = GateBoons.CalcTransferShield(paid);
                int ch = GateBoons.CalcTransferCharge(paid);
                Run.coins = 0;
                Run.coinsSpent += paid;
                Run.gateBoon = GateBoons.WithTransfer(Run.gateBoon, sh, ch);
                RunStats.GateTransferPaid++;
                Log($"所持金 {paid}G をすべて門へ注ぎ込んだ。転移の位相が固まる (各段開始 シールド+{sh}・充電+{ch})");
            }
            else
            {
                Log(Run.lastStandActive
                    ? "ラストスタンド中は転移の負荷に耐えられない。追い風なしで踏み込んだ。"
                    : accept && Run.coins < GateBoons.TransferMinGold
                        ? $"転移を安定させるには金貨が足りない ({Run.coins}/{GateBoons.TransferMinGold}G)。追い風なしで踏み込んだ。"
                        : "金貨を手元に残したまま門へ踏み込んだ。");
            }
        }

        // ================================================================
        //  ショップマス
        // ================================================================

        /// <summary>ショップ売却モード（true=売却、false=購入）</summary>
        public bool ShopSellMode { get; private set; }

        /// <summary>ショップ売却モードでの売却対象種別</summary>
        public ShopManager.SellSource ShopSellSource { get; private set; } = ShopManager.SellSource.Passive;

        /// <summary>ヴェスカ撃破後の一択を確定してランを閉じる。
        ///
        /// <para><paramref name="leaveOpen"/> = false → <b>裂け目を閉じる</b> (TRUE END〈終始〉)。
        /// 自分と遺物の山とヴェスカを対価に帳尻を合わせる。 遺物経済は破綻し、
        /// 主人公は帰らず、 大穴の広がりは数年かけて止まる。</para>
        ///
        /// <para><paramref name="leaveOpen"/> = true → <b>閉じない</b> (GOOD END〈帰路〉)。
        /// 主人公は秘宝を持って登り、 家族のもとへ帰る。 穴は残り、 誰も何も書かない。</para>
        ///
        /// <para>正本: <see cref="Endings"/> / docs/GAME.md §20。</para></summary>
        public void ChooseRiftFate(bool leaveOpen)
        {
            if (CurrentPhase != GamePhase.RiftChoice) return;
            Run.riftLeftOpen = leaveOpen;
            CompleteRunClear(leaveOpen ? "=== 完全クリア === 裂け目を閉じなかった"
                                       : "=== 完全クリア === 裂け目を閉じた");
        }

        /// <summary>門の 3 工程をすべて決めて MapNavigation へ戻る。
        /// <b>門マスは 7 層の終端</b>なので、 戻った先で
        /// <see cref="IsBosslessFloorCleared"/> が成立し、 そのまま 8 層へ転移する。</summary>
        public void CompleteGateRitual()
        {
            if (CurrentPhase != GamePhase.GateRitual) return;
            RunStats.GateProvisionAfter += Run.provision;    // [計装] 支払い後。 45 (悲観・上限恒久ロック) を割っていないか
            // 実績〈欠けのない起動〉: 欠陥廃止後も 3 工程すべて捧げた場合のみ解除する。
            bool allPaid = GateBoons.BloodAtk(Run.gateBoon) > 0
                        && GateBoons.RelicKind(Run.gateBoon) != GateBoons.KindNone
                        && (GateBoons.StageShield(Run.gateBoon) > 0 || GateBoons.StageCharge(Run.gateBoon) > 0);
            MetaProgression.Achievements.AchievementService.NoteGateCompleted(allPaid);
            Log(allPaid ? "門は完全に起動した。" : "門が起動した。");
            SetPhase(GamePhase.MapNavigation);
        }
    }
}
