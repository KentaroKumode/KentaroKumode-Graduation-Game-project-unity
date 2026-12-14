using UnityEngine;
using System.Collections.Generic;
using System;

namespace ItemSystem
{
    /// <summary>
    /// アイテムカテゴリ
    /// </summary>
    public enum ItemCategory
    {
        Weapon,
        Armor,
        Accessory,
        Consumable,
        Material,
        Quest,
        Misc,
        Passive,
        PassiveItem,
        Dice
    }

    /// <summary>
    /// アイテム希少性
    /// </summary>
    /// <remarks>
    /// MYTHIC / DIVINE は **プレイヤーには入手不能**。 7 層ヴェスカの遺物プール専用の等級で、
    /// items.json には登録しない (item-dex とドロップ抽選への漏れ防止)。 正本: docs/GAME.md §13-4。
    /// </remarks>
    public enum ItemRarity
    {
        BRONZE,
        SILVER,
        GOLD,
        LEGENDARY,
        MYTHIC,
        DIVINE
    }

    /// <summary>
    /// 価格範囲
    /// </summary>
    [Serializable]
    public class PriceRange
    {
        public int min = 0;
        public int max = 0;
        
        public int GetRandomValue()
        {
            return GameLoop.GameRng.RangeAuto("ItemDataV2.1", min, max + 1);
        }
        
        public override string ToString()
        {
            return min == max ? $"{min}" : $"{min}～{max}";
        }
    }

    /// <summary>
    /// ダイス設定
    /// </summary>
    [Serializable]
    public class DiceConfig
    {
        public int count = 1;
        public int minValue = 1;
        public int maxValue = 6;
        
        public int RollDice()
        {
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                total += GameLoop.GameRng.RangeAuto("ItemDataV2.2", minValue, maxValue + 1);
            }
            return total;
        }
        
        public override string ToString()
        {
            return $"{count}d{minValue}-{maxValue}";
        }
    }

    /// <summary>
    /// パッシブ効果
    /// </summary>
    [Serializable]
    public class PassiveEffect
    {
        public string effectName = "";
        public string description = "";
        public float value = 0f;
    }

    /// <summary>
    /// パッシブスキル（内部名＋表示名＋説明文）
    /// </summary>
    [Serializable]
    public class PassiveSkill
    {
        public string internalName = "";
        public string skillName = "";
        public string description = "";
        public string simpleDescription = "";
        /// <summary>ステータス表現 (無ければ null)。 あれば効果は汎用の StatModifierEffect が担い、
        /// 画面では名前付きパッシブではなくステータスの加算として出す。</summary>
        public StatJson[] stats;
        public bool IsStatSkill => stats != null && stats.Length > 0;

        public string ResolveDescription(bool simple)
            => (!simple || string.IsNullOrEmpty(simpleDescription)) ? (description ?? "") : simpleDescription;

        public PassiveSkill() { }
        public PassiveSkill(string internalName, string name, string desc, string simpleDesc = "")
        {
            this.internalName = internalName;
            skillName = name;
            description = desc;
            simpleDescription = simpleDesc ?? "";
        }
        
        public override string ToString()
        {
            return $"[{internalName}] {skillName}: {description}";
        }
    }

    /// <summary>
    /// 経済データ
    /// </summary>
    [Serializable]
    public class EconomyData
    {
        public int baseValue = 0;
        public float sellMultiplier = 1.0f;
        public float buyMultiplier = 1.0f;
    }

    /// <summary>
    /// アイテムデータ基底クラス
    /// </summary>
    [Serializable]
    public class ItemDataV2
    {
        [Header("基本情報")]
        public string internalName = "";
        public string displayName = "";
        public ItemCategory category;
        public ItemRarity rarity;
        public GameObject fbxModel;
        
        [Header("説明")]
        [TextArea(2, 4)]
        public string description = "";
        public string simpleDescription = "";

        /// <summary>現在モード (簡易 / 詳細) に応じた表示用説明文を返す。簡易文が無い品は原文そのまま。</summary>
        public string ResolveDescription(bool simple)
            => (!simple || string.IsNullOrEmpty(simpleDescription)) ? (description ?? "") : simpleDescription;
        
        [Header("価格設定")]
        public PriceRange buyPrice;
        public PriceRange sellPrice;
        /// <summary>売値 0G の品 (items.json の noSellValue・2026-11-13)。 売値は <see cref="sellPrice"/> を直接読まず
        /// ShopManager.SellRange を通す (この欄を見落とさないため)。 sellPrice 自体は basePrice から作ったまま残す。</summary>
        public bool noSellValue;

        [Header("武器データ（武器のみ）")]
        public DiceConfig weaponDice;
        /// <summary>武器の会心率 (%)。 15 = 15%。 5% 刻み (2026-09-19)。</summary>
        public float critRatePct;
        public int attackPower;      // 武器の素火力（#2 案A'：勝利base = attackPower + floor(|差|/3)）
        /// <summary>武器の防御・貫通 (ADR-0013)。 <c>[無印, +]</c> の 2 要素。 items.json が正本。</summary>
        public int[] defense;
        public int[] armorPen;

        /// <summary>"+" 段階 (0/1) に応じた武器の防御。 未指定は 0。</summary>
        public int DefenseAt(int plus) => StepValue(defense, plus);
        /// <summary>"+" 段階 (0/1) に応じた武器の貫通。 未指定は 0。</summary>
        public int ArmorPenAt(int plus) => StepValue(armorPen, plus);
        private static int StepValue(int[] v, int plus)
        {
            if (v == null || v.Length == 0) return 0;
            int i = plus > 0 ? 1 : 0;
            return System.Math.Max(0, v[System.Math.Min(i, v.Length - 1)]);
        }

        /// <summary>UI 表示用の会心率。 判定と同じ ResolveCritRate を通す (表示と判定の乖離を防ぐ)。</summary>
        public string CriticalRateLabel()
        {
            float rate = PassiveSkills.CombatContext.ResolveCritRate(critRatePct / 100f);
            return $"{rate * 100f:0.#}%";
        }

        [Header("ダイスデータ（ダイスのみ）")]
        public int[] diceFaces;      // カスタムダイスの面配列 (例: {1,2,3,4,5,6})
        /// <summary>ADR-0010〈無銘の賽〉: このダイスでは端子役が成立しない。 詳細は ItemData 側。</summary>
        public bool suppressTerminalRoles;
        public string roleName = "";         // ロール名（タンク/ナイト/バーサーカー/アサシン）
        public string roleDescription = "";  // ロール説明

        // === 構造フィールド (2026-09-22。 詳細と経緯は ItemDataJson 側) ===
        //   **id からパースしない。** id は表示名なので調整で変わる。
        /// <summary>進行武器の家系 (sword/axe/dagger/shield)。 武器以外は空。</summary>
        public string family = "";
        /// <summary>段。 武器 2〜4 / 消費 1〜4 / 持たない品は 0。</summary>
        public int tier;
        /// <summary>消費アイテムの系統 (heal/def/dmg/provision)。 それ以外は空。</summary>
        public string consFamily = "";
        /// <summary>ユニーク品 (旧 uniq_ 接頭辞)。 昇華の対象外。</summary>
        public bool unique;
        /// <summary>パッシブの軸 (会心/出血/毒/臨界/充電/シールド/山札/役/金)。 軸を持たない品は空。 軸の深さ (CombatContext.AxisDepth) が数える。</summary>
        public string axis = "";
        /// <summary>軸の中の分岐 ("A" / "B"・共通の品は空・2026-11-23・items.json の branch)。 構造は id の綴りから読まない。</summary>
        public string branch = "";
        /// <summary>常に働いていて、 働く瞬間の無い品 (items.json の quietRelic・2026-11-25)。 戦闘の秘宝の列で光らせない。</summary>
        public bool quietRelic;
        public List<PassiveEffect> weaponPassives = new List<PassiveEffect>();
        
        [Header("パッシブアイテムデータ")]
        public List<PassiveEffect> passiveEffects = new List<PassiveEffect>();
        
        [Header("パッシブスキル")]
        public List<PassiveSkill> passiveSkills = new List<PassiveSkill>();
        
        [Header("クエストアイテムデータ（クエストのみ）")]
        [TextArea(1, 3)]
        public string flavorText = "";
        public string skillName = "";
        
        [NonSerialized] public Sprite icon;
        [NonSerialized] public GameObject equipMarkPrefab;
        
        // 経済データキャッシュ
        [NonSerialized] private EconomyData _economyCache;
        
        public ItemDataV2()
        {
            buyPrice = new PriceRange();
            sellPrice = new PriceRange();
            weaponDice = new DiceConfig();
        }
        
        // カテゴリ判定
        public bool IsWeapon => category == ItemCategory.Weapon;
        public bool IsPassive => category == ItemCategory.Passive || category == ItemCategory.PassiveItem;
        public bool IsQuest => category == ItemCategory.Quest;
        
        // 価格取得
        public int GetCurrentSellPrice() => sellPrice.GetRandomValue();
        
        // 武器ダイス情報
        public DiceConfig weaponStats => IsWeapon ? weaponDice : null;
        public bool hasWeaponStats => IsWeapon && weaponDice != null;
        
        /// <summary>
        /// 経済データ（キャッシュ済み）
        /// </summary>
        public EconomyData economy
        {
            get
            {
                if (_economyCache == null)
                {
                    _economyCache = new EconomyData();
                }
                _economyCache.baseValue = GetCurrentSellPrice();
                _economyCache.sellMultiplier = 1.0f;
                _economyCache.buyMultiplier = 1.0f;
                return _economyCache;
            }
        }
    }

    /// <summary>
    /// 統合型アイテムデータ（ItemDataV2 を拡張）
    /// 後方互換性プロパティと機能判定を提供
    /// </summary>
    public class CompleteItemData : ItemDataV2
    {
        /// <summary>アイテムID</summary>
        public string id => internalName;

        // === ステータスプロパティ ===
        
        /// <summary>攻撃力（ダイスロール結果）</summary>
        public int attack => IsWeapon ? weaponDice.RollDice() : 0;
        
        /// <summary>設定中央価格</summary>
        public int basePrice => (buyPrice.min + buyPrice.max + sellPrice.min + sellPrice.max) / 4;
        
        // === 機能判定 ===
        
        public bool IsEquippable => category == ItemCategory.Weapon || category == ItemCategory.Armor || category == ItemCategory.Dice;
        public bool IsDice => category == ItemCategory.Dice;
        public bool IsUsable => category == ItemCategory.Consumable;
        public bool IsConsumable => category == ItemCategory.Consumable;
        public bool HasStats => IsWeapon || category == ItemCategory.Armor;
        
        // === アセット参照エイリアス ===
        
        /// <summary>カードモデル（fbxModelのエイリアス）</summary>
        public GameObject cardModel => fbxModel;
        
        /// <summary>アイコン（CoinSystem互換）</summary>
        public Sprite iconSprite => icon;
        
        /// <summary>モデルプレハブ（CoinSystem互換）</summary>
        public GameObject modelPrefab
        {
            get => fbxModel;
            set => fbxModel = value;
        }
        
        /// <summary>アイテムアイコン（UI互換）</summary>
        public Sprite itemIcon => icon;
    }
}
