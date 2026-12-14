using System.Collections.Generic;

namespace ItemSystem.Shop
{
    /// <summary>
    /// イベント・フラグ専用アイテムのID集合。
    /// このリストに含まれる ID は ショップ/宝箱/ランダムドロップ から除外される。
    /// （特定のイベント選択でのみ獲得可能な「ストーリー的アイテム」）
    ///
    /// 登録済み:
    /// - 名前付きパッシブ: ちいさな灯火 / 決意 / 幸運の硬貨 / 相棒の魂 / 止まらない時計
    /// - フラグアイテム連鎖: 苦難の予言 / 苦難の確信
    ///
    /// 注意: items.json に登録される時点で確定する ID と一致させること。
    /// 現状はイベントテキストの []内表記＝ID 想定。
    /// </summary>
    public static class EventOnlyItemFilter
    {
        public static readonly HashSet<string> ExcludedIds = new HashSet<string>
        {
            // 名前付き固有パッシブ（イベント限定獲得）
            ItemSystem.PassiveItems.TorchRevival.TorchId,
            GameLoop.ConvictionSystem.IdResolve,
            GameLoop.ConvictionSystem.IdConviction,
            GameLoop.ConvictionSystem.IdTruth,
            GameLoop.ItemIds.GoldLuckyCoin,
            GameLoop.ItemIds.CompanionSoul,   // 忠犬ノクトの話の結末 (〈最後の咆哮〉) で預かる品なので残す
            // "記憶の砂時計" 2026-07-17 削除
            // [2026-11-22・neon 最終仕上げ §1-5] 8 軸の品 英雄の意志 / 毒草摘みの杖 / 激情の刃 / 燐晶 / 十五年目の計測器 は通常の動的 4 枠のプール (店・宝箱・報酬) へ合流 (イベントでも今までどおり得られる)
            // 博士の時計 (2026-11-13・〈さびれた観測所・再訪・写し〉の 5 つ目だけで預かる秘宝)
            GameLoop.ItemIds.VescaClock,
            // "怪しい水" / "古い歯車" は 2026-07-17 削除
            // 以前 EventOnly に含まれていた 23 個（黄昏の懐中時計など6個 + 後続17個）は
            // 固有イベントを持たないため、通常プールへ参加可能とする目的で除外リストから外した。
            // 必要なら個別に再追加可能。

            // フラグアイテム連鎖（システム的に内部状態で扱うべき）
            GameLoop.ItemIds.HardshipProphecy,
            GameLoop.ItemIds.HardshipConviction,

            // [剣の舞] 4枚集約の変化先。通常入手・ショップ・ランダム配布の対象外（変化でのみ獲得）。
            GameLoop.SwordDanceSet.Finale,

            // 職業スターター消耗品 (2026-06-28)。ラン開始時に選択職業へ 1 個配布する専用品。
            // basePrice=0 のためショップに漏れると 0G 陳列になる ── 必ず除外を維持すること。
            GameLoop.ClassStarter.PolishId,
            GameLoop.ClassStarter.OathId,
            GameLoop.ClassStarter.PainkillerId,
            GameLoop.ClassStarter.DaggerId,

            // シュヴァリエのレイピア (剣聖撃破の固有ドロップ。ランダム配布対象外)
            GameLoop.ItemIds.ChevalierRapier,
        };

        /// <summary>このIDがランダム配布から除外されるか判定。</summary>
        public static bool IsExcluded(string id)
        {
            return !string.IsNullOrEmpty(id) && ExcludedIds.Contains(id);
        }

        /// <summary>このアイテムがランダム配布対象か判定。</summary>
        public static bool IsAllowed(CompleteItemData item)
        {
            if (item == null) return false;
            // v4c: 戦術消耗品・囮罠は全排出プール (店・宝箱・戦闘報酬・イベント・ランダム付与) から除外 (定義はセーブ・RL 互換で残置)
            if (item.consFamily == GameLoop.ItemIds.ConsTacticFamily) return false;
            if (item.consFamily == GameLoop.ItemIds.ConsLureFamily) return false;
            // 航行アイテム (2026-11-11): 配布の山に混ぜるかを 1 か所で切り替える (GameLoop.NavItems.InRandomPools)
            if (!GameLoop.NavItems.InRandomPools && GameLoop.NavItems.IsNavItem(item.internalName)) return false;
            return !IsExcluded(item.internalName);
        }
    }
}
