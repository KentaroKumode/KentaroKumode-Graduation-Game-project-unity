namespace ItemSystem
{
    /// <summary>
    /// 複数の品が共有するパッシブ (items.json 最上位の <c>skills</c> 表・2026-09-19)。
    /// 武器のラダー (〈間合III〉を T4 武器 4 本が持つ 等) だけがここに入る。 武器は <c>skills</c> に id を並べて参照する。
    /// </summary>
    [System.Serializable]
    public class SkillDefJson
    {
        public string id;
        public string name;
        public string description;
        public string simpleDescription;
        /// <summary>ステータスとして表せる効果。 これを持つスキルは専用クラスを持たず、
        /// <see cref="PassiveSkills.Effects.StatModifierEffect"/> が 1 件ずつ適用する。</summary>
        public StatJson[] stats;
    }

    /// <summary>ステータス 1 件。 <c>stat</c> は <see cref="PassiveSkills.StatKeys"/> のいずれか。
    /// <c>value</c> は画面に出す単位のまま (攻撃 +5 → 5 / 与ダメ +10% → 10 / 被ダメ −3 → −3)。</summary>
    [System.Serializable]
    public class StatJson
    {
        public string stat;
        public float value;
        /// <summary>このステータスが乗る条件 (2026-09-19)。 書いた項目はすべて AND。
        /// 省略すると JsonUtility が既定値 (＝条件なし) で埋める。</summary>
        public StatWhen when;

        // ===== 段 3: 可変量 (2026-11-11) =====
        //   量が実行時の状態で変わるステータス。 per を書くと value は「1 単位あたりの量」になり、
        //   実際に乗る量は value × 単位数。 単位数が 0 のときは何もしない (旧クラスの「0 なら return」と同じ)。

        /// <summary>単位数の出どころ (省略 = 定量)。 <c>coins</c> (今の所持ゴールド) / <c>swordShopSpent</c> (〈溶金の領主剣〉を持って店で使ったゴールド) /
        /// <c>axis:軸名</c> (その軸の品の数・例 <c>axis:会心</c>) / <c>enemyBleed</c> /
        /// <c>turnsElapsed</c> (経過ターン = 現在ターン − 1)。
        /// 読み方は <see cref="PassiveSkills.Effects.StatModifierEffect"/>。</summary>
        public string per;
        /// <summary>何ごとに 1 単位か (整数の割り算・切り捨て)。 0 / 1 = 1 ごと。 例: 毒 5 につき → 5。</summary>
        public int perEvery;
        /// <summary>単位数の上限 (0 = 上限なし)。 表示の「MAX」は value × perMax。</summary>
        public int perMax;
        /// <summary>乗せるタイミングの上書き (<see cref="PassiveSkills.PassiveSkillTrigger"/> の名前・省略 = ステータスの既定)。
        /// 2026-10-31 以降の品は配線の確定 (OnWired) で会心率や貫通を足すものがあり、 既定のタイミングへ寄せると
        /// 読む状態 (出血・毒の数) の時点が変わるので、 旧クラスのタイミングをそのまま書く。</summary>
        public string on;
    }

    /// <summary>ステータスの発動条件。 <b>既定値 (0 / false) は「その条件を使わない」</b>。
    /// 判定の実装は <see cref="PassiveSkills.Effects.StatModifierEffect"/>。</summary>
    [System.Serializable]
    public class StatWhen
    {
        public bool solo;             // 単体戦 (2 体戦でない)
        public int  turnMax;          // 戦闘の N ターン目まで
        public bool firstRoll;        // 各戦闘の初回ロール
        public int  hpPctMax;         // 自HP が最大の N% 以下
        public int  hpPctAbove;       // 自HP が最大の N% 超 (段階を排他にする下限)
        public int  enemyHpPctMax;    // 敵HP が最大の N% 以下
        public bool behind;           // 自HP 割合が敵HP 割合より低い
        public bool hitLastTurn;      // 前のターンに被弾した
        public bool enemyPoisoned;    // 敵が毒状態
        public int  enemyBleedMin;    // 敵の出血が N 以上
        public bool overcharged;      // 過充電中
        public bool allEven;          // 出目が全て偶数
        public bool kaleido;          // 出目が 全同値・全て異なる・階段 のいずれか
        public int  weaponPlusMin;    // 武器強化が N 段以上
        public int  nonCritStreakMin; // N 回連続で非会心 (会心でリセット)
        public bool hit;              // この攻撃が当たる (与ダメが 0 より大きい)
        public bool strongFoe;        // エリート戦・ボス戦
        [UnityEngine.Serialization.FormerlySerializedAs("hopeTierMin")] public string provisionTierMin;    // 物資が この段階以下 (ProvisionTier 名: "Depleting" / "Scarce" …)
        [UnityEngine.Serialization.FormerlySerializedAs("hopeTierBelow")] public string provisionTierBelow;  // 物資が この段階より上 (段階を排他にする上限)

        public bool IsEmpty =>
            !solo && turnMax == 0 && !firstRoll && hpPctMax == 0 && hpPctAbove == 0 && enemyHpPctMax == 0
            && !behind && !hitLastTurn && !enemyPoisoned && enemyBleedMin == 0 && !overcharged
            && !allEven && !kaleido && weaponPlusMin == 0 && nonCritStreakMin == 0 && !hit
            && !strongFoe && string.IsNullOrEmpty(provisionTierMin) && string.IsNullOrEmpty(provisionTierBelow);
    }

    /// <summary>
    /// JSONからのデシリアライズ用データ構造
    /// JsonUtility.FromJson で使用
    /// </summary>
    [System.Serializable]
    public class ItemDataJson
    {
        public string id;
        public string name;          // JSONキー "name" に対応
        public string description;
        public string simpleDescription;
        public string flavorText;
        public string category;
        public string rarity;
        public string roleName;      // ロール名（タンク/ナイト/バーサーカー/アサシン）
        public string roleDescription; // ロール説明
        public int diceCount;        // ダイス数（Weaponのみ）
        public int diceMax;          // ダイス最大出目（Weaponのみ）
        public float critRatePct;    // 武器の会心率 (%)。 11 = 11%（Weaponのみ）
        public int attackPower;      // 武器の素火力（#2 案A'：勝利base = attackPower + floor(|差|/3)。Weaponのみ）
        /// <summary>武器の防御 (ADR-0013)。 <c>[無印, +]</c> の 2 要素。 Weaponのみ。</summary>
        public int[] defense;
        /// <summary>武器の貫通 (ADR-0013)。 <c>[無印, +]</c> の 2 要素。 Weaponのみ。</summary>
        public int[] armorPen;
        public int basePrice;        // 設定中央価格（購入/売却額はシステムが±25%で算出）
        /// <summary>売値 0G の品 (2026-11-13)。 true なら売っても 0G (売ること自体はできる)・BOT は売らない。
        /// 買値 (<see cref="basePrice"/>) には効かない。 規則は ItemSystem.Shop.SellPriceRule。</summary>
        public bool noSellValue;
        public int[] diceFaces;      // ダイスアイテムの面配列
        /// <summary>ADR-0010〈無銘の賽〉: このダイスでは**端子役が成立しない**。
        /// 手札役・配線役は通常どおり成立する。
        ///
        /// 「役を捨てて火力」という archetype は**面の分布では作れない**ため機構で作っている ──
        /// 対を半分に落とすには 16 面が要り、 相異なる正整数 N 個の平均は必ず (N+1)/2 以上なので、
        /// 役が薄いダイスは構造上かならず高火力＝純粋な上位互換になってしまう。</summary>
        public bool suppressTerminalRoles;

        /// <summary><b>パッシブ品のパッシブ名</b> (2026-09-19)。 品そのものが 1 つのパッシブで、
        /// パッシブ id は品の <c>id</c>、 説明文は品の <c>description</c> を使う。 空ならパッシブを持たない。</summary>
        public string skill;
        /// <summary><see cref="skill"/> のステータス。</summary>
        public StatJson[] stats;
        /// <summary><b>武器が持つ共有パッシブの id</b> (最上位 <c>skills</c> 表を参照)。 並び順 = 発火登録の順。</summary>
        public string[] skills;

        // ============================================================
        //  構造フィールド (2026-09-22)
        //
        //  **id からパースしていた構造を data 側へ出したもの。** 以前は
        //  `sword_t2` / `cons_heal_1` / `uniq_*` という綴りにロジックが依存しており、
        //  12 ファイル 20 箇所が id を切り刻んでいた。 id を表示名へ統一するにあたり、
        //  「id が何であっても壊れない」状態を先に作るための明示フィールド。
        //  **id からの再パースを復活させないこと** ── 復活させた瞬間に
        //  表示名の変更 (調整で普通に起きる) がロジックを黙って壊す。
        // ============================================================

        /// <summary>進行武器の家系。 sword / axe / dagger / shield。 武器以外は空。</summary>
        public string family;
        /// <summary>段。 武器は 2〜4、 消費アイテムは 1〜4。 持たない品は 0。</summary>
        public int tier;
        /// <summary>消費アイテムの系統。 heal / def / dmg / provision。 それ以外は空。</summary>
        public string consFamily;
        /// <summary>ユニーク品 (旧 <c>uniq_</c> 接頭辞)。 <b>昇華の対象外</b>
        /// (<see cref="GameLoop.SublimationSystem.CanSublimate"/>)。</summary>
        public bool unique;
        /// <summary>パッシブの軸 (会心 / 出血 / 毒 / 臨界 / 充電 / シールド / 出目 / 金)。 軸を持たない品は空。
        /// 品が<b>読む</b>資源 (発動の条件) の軸、 条件の無い品は作る資源の軸 (2026-11-06・GAME.md §8-7)。</summary>
        public string axis;
        /// <summary>軸の中の分岐 ("A" / "B"・共通の品は空・2026-11-23)。 出どころは full-item-rework-ledger の役割の欄 (会心は crit_redesign answer8 の振り分け)。 BOT の分岐の寄せ (AutoRunner.buyBranchFocus) が読む。</summary>
        public string branch;
        /// <summary>常に働いていて、 働く瞬間の無い品 (2026-11-25・旧 説明文の【規則】)。 戦闘の秘宝の列で光らせない (RelicDisplay の Quiet)。</summary>
        public bool quietRelic;
    }

    /// <summary>
    /// JSON配列のルートオブジェクト
    /// </summary>
    [System.Serializable]
    public class ItemDataListJson
    {
        public SkillDefJson[] skills;
        public ItemDataJson[] items;
    }
}
