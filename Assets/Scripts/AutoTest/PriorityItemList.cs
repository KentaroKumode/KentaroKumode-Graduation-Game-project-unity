using System.Collections.Generic;
using GameLoop;

namespace AutoTest
{
    /// <summary>
    /// BOT の「攻略上、特に欲しい」アイテム選定（データ駆動・2026-05-30 v2）。
    /// 11000ラン累積の lift6F / formΔ 統計を元に、武器とアイテムを分離して Tier 付け。
    /// PassiveItemEffects のID と items.json の internalName を尊重。
    /// </summary>
    public static class PriorityItemList
    {
        // ============================================================
        //  武器カテゴリ (Weapons)
        // ============================================================

        /// <summary>武器S級: lift6F 最強格。 sword_t3 / axe_t3 / shield_t3。
        /// (curse 系列 2026-07-17 削除)</summary>
        public static readonly HashSet<string> WeaponSRank = new HashSet<string>
        {
            ItemIds.WeaponSwordT3,      // 銀の長剣
            ItemIds.WeaponAxeT3,        // 血塗りの戦斧
            ItemIds.WeaponShieldT3,     // 聖騎士の盾
        };

        /// <summary>武器A級: 次点。 Tier 2 メインラインと dagger_t3。</summary>
        public static readonly HashSet<string> WeaponARank = new HashSet<string>
        {
            ItemIds.WeaponSwordT2,      // 鍛鉄の剣
            ItemIds.WeaponAxeT2,        // 猛斧
            ItemIds.WeaponDaggerT3,     // 千手の戦刃
            ItemIds.WeaponShieldT4,     // ドーンブリンガー (small N だが lift6F +0.78)
            ItemIds.WeaponSwordT4,      // デュランダル
            ItemIds.WeaponAxeT4,        // 血帝廻天
            ItemIds.Ryusen,        // 竜閃
        };

        // ============================================================
        //  アイテムカテゴリ (Passives + Dice + Consumables)
        // ============================================================

        /// <summary>アイテムS級: lift6F ≥ 0.07 かつ formΔ ≥ +0.4 の本物の貢献者。</summary>
        public static readonly HashSet<string> ItemSRank = new HashSet<string>();

        /// <summary>アイテムA級: lift6F ≥ 0.03 で正の formΔ。</summary>
        public static readonly HashSet<string> ItemARank = new HashSet<string>
        {
            "帯電の胸甲",
            ItemIds.GoldScale,        // 勝利の報酬 +30%・エリート/ボス +15G
            "燐晶",
            // 消費 (2026-08-04 再編: 3 系統 × Tier1〜4。 最上位 T4 のみ S 級)
            ItemIds.PowerOil4,       // 攻撃強化 T4: その戦闘中 与ダメ+75%
            ItemIds.Talisman4,       // シールド T4: 80
            ItemIds.HealPotion4,      // 回復 T4: 完全回復
        };

        // ============================================================
        //  後方互換 API
        // ============================================================

        /// <summary>武器・アイテム合算した S 級セット（旧 SRank 互換）。</summary>
        public static readonly HashSet<string> SRank = BuildUnion(WeaponSRank, ItemSRank);

        /// <summary>武器・アイテム合算した A 級セット（旧 ARank 互換）。</summary>
        public static readonly HashSet<string> ARank = BuildUnion(WeaponARank, ItemARank);

        private static HashSet<string> BuildUnion(HashSet<string> a, HashSet<string> b)
        {
            var r = new HashSet<string>(a);
            foreach (var x in b) r.Add(x);
            return r;
        }

        // ============================================================
        //  判定 API
        // ============================================================

        public static bool IsSRank(string id) => !string.IsNullOrEmpty(id) && SRank.Contains(id);
        public static bool IsARank(string id) => !string.IsNullOrEmpty(id) && ARank.Contains(id);
        public static bool IsPriority(string id) => IsSRank(id) || IsARank(id);

        /// <summary>S=2, A=1, それ以外=0 のスコア（同枠比較に使う）。</summary>
        public static int Score(string id)
        {
            if (IsSRank(id)) return 2;
            if (IsARank(id)) return 1;
            return 0;
        }
    }
}
