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
        public static readonly HashSet<string> ItemSRank = new HashSet<string>
        {
            // 援護軸 コアエンジン・純矢リレー中核・純砲撃フィニッシャー (統計蓄積前の初期優先度)
            ItemIds.SupportBugle,            // 進軍の角笛: 開幕装填+3・重み累計4着弾ごと基礎+1(最大+8、重砲は×2)
            ItemIds.SupportWarFan,           // 総攻撃の軍配: 重み累計12着弾ごと主攻撃・援護最終+8%(最大+40%)・エリート/ボス開幕満タン
            ItemIds.SupportChalice,          // 連射の銀杯: ターン発射数に応じ最終+1.5%×発(最大+90%)・7着弾ごと装填+1還流
            ItemIds.SupportBottomlessQuiver, // 無尽の矢筒: 毎T頭装填+1・他秘宝の装填獲得で3消費し乱れ矢5発再点火
            ItemIds.SupportSiegeCannon,      // 攻城の巨砲(案C): 装填上限24・獲得2以上に+2・装填10以上重砲×1.75+混乱+4
            ItemIds.SupportTwinMortar,       // 二連の臼砲: 重砲着弾で徹甲2連+散弾末で徹甲1発・重砲未発射時の攻撃命中で6/10消費の自力重砲
        };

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
            // 援護軸 純矢リレー中継・純砲撃トリガー・共通攻防
            ItemIds.SupportMetronome,   // 斉射のメトロノーム: カード通常発動時装填1消費で速射矢3発(1T最大3回)
            ItemIds.SupportIronBall,    // 轟きの鉄球: 装填4以上攻撃命中で全装填消費の重砲+ブロック+8
            ItemIds.SupportMonocle,     // 観測手の単眼鏡: 防御無視+25%・5着弾ごと援護最終+4%(最大+32%)
            ItemIds.SupportArrowSlit,   // 防壁の矢狭間: 発射ごとブロック+2(重砲は消費装填×2・1T最大+14)
            ItemIds.SupportSmokeBomb,   // 制圧の煙幕弾: 1T3着弾または重砲着弾Tに敵攻撃-15%(大技-25%)
            ItemIds.SupportTwinMirror,  // 双射の合わせ鏡: 装填消費援護矢パケットごとに鏡矢1発追撃
            ItemIds.SupportFletching,   // 風切りの矢羽根: 主力/鏡矢5着弾ごと敵シールド貫通の風矢2発+初回基礎+2/次Tドロー+1
            ItemIds.SupportSpareSheaf,  // 予備の矢束: 開幕矢1発+主力/鏡矢累計75ダメごと追撃矢1発+初回混乱+1/次Tドロー+1
            ItemIds.SupportAimGear,     // 照準の歯車: 重砲未発射T終了で装填+3・次発重砲最終+70%(最大+140%)
            ItemIds.SupportFlashPan,    // 導火の火皿: 重砲着弾または重砲未発射時の攻撃命中4消費で焼夷散弾3発+混乱+2
            ItemIds.SupportTuningFork,  // 残響の音叉: 前T援護40ダメ以上でT頭に残響矢1〜5発(防御完全無視)
            ItemIds.SupportHipQuiver,   // 腰だめの矢筒: 毎T最初の攻撃命中で矢1発(装填6以上で2発)
            ItemIds.SupportSignalTag,   // 合図の木札: 攻撃+非攻撃カードの連携で矢2発+装填+1
            ItemIds.SupportPowderPouch, // 火薬の革袋: 通常装填初回+1・リロール/余り目で矢1発+装填+2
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
