namespace GameLoop
{
    /// <summary>
    /// [剣の舞] セット（サーベル・ワルツ／ファコン・タンゴ／エスパーダ・パソドブレ／フルーレ・バレエ）の
    /// 定義と所持数ヘルパ。フレーバー上は"武器"だが実体は Passive カテゴリのシナジーセット（佯狂者と同型）。
    /// 4枚がインベントリに揃うと全て消滅し〈無銘の剣舞譜〉(Finale) に変化する。
    ///
    /// 効果本体は IPassiveSkillEffect (GeneralEffects.cs の SaberWaltz 等) 側に実装。
    /// ここは「セット所持判定」と「4枚→変化」の純ロジックだけを持つ。
    /// </summary>
    /// <summary>[剣の舞] 4 枚セット。 <b>2026-09-14: 4 枚とも LEGENDARY へ統一。</b>
    ///
    /// <para>旧構成は BRONZE 7G ×2 / SILVER 8G ×1 / LEGENDARY 10G ×1 で、 さらに
    /// 〈サーベル・ワルツ〉がショップの<b>パッシブ抽選プール全体</b>を 60% で剣の舞へ絞っていた。
    /// 帯をまたぐ差し替えなので、 安い BRONZE が入口になって残り 3 枚を呼び込み、
    /// 実測で <b>4 枚集約が 27.9%</b> (3 層で既に 86/2000 成立)、
    /// 〈無銘の剣舞譜〉(1 発 +30.3) が atkBase のパッシブ加算の <b>24.6%</b> を占めていた。
    /// 「滅茶苦茶低出現率の切り札」という設計意図と 9 倍ずれていた。</para>
    ///
    /// <para>差し替えは <b>LEGENDARY 帯の中だけ</b>へ移設 (ShopManager.PickItemByKind)。
    /// 出現率の天井は LEGENDARY 重み 0.05 のままで、 BRONZE/SILVER/GOLD の枠は動かない。
    /// 発動条件は<b>セット共通</b>「剣の舞を 1 枚以上所持」。 重複は抽選前の
    /// <c>seenPassiveItemIds</c> 除外で既に出ない。</para>
    ///
    /// <para><b>孤剣ペナルティは 2026-09-14 に全廃した。</b> 4 枚とも LEGENDARY (10G) にした結果、
    /// 1 枚目が「高いデメリット札」になって BOT の購入率が 16.6% ──
    /// 棚に 0.61 枚/ラン 出ているのに取得は 0.10 枚/ラン で、 揃う前に見送られていた。
    /// 「揃えば強い、 単体でも損しない」でないと集めに行く動機が立たない。</para></summary>
    public static class SwordDanceSet
    {
        public const string SaberWaltz      = "サーベル・ワルツ";       // LEGENDARY: 攻撃+1 (孤剣ペナルティは 2026-09-14 に撤去)
        public const string FalconTango     = "ファコン・タンゴ";       // LEGENDARY: 攻撃+2 (孤剣ペナルティは 2026-09-14 に撤去)
        public const string EspadaPasodoble = "エスパーダ・パソドブレ"; // LEGENDARY: 自他 攻撃+5 / 与ダメ+20% / 被ダメ+20%
        public const string FleuretBallet   = "フルーレ・バレエ";       // LEGENDARY: 攻撃+3 / 敗北時 自壊+HP1で生還(最大HP維持)

        public static readonly string[] All = { SaberWaltz, FalconTango, EspadaPasodoble, FleuretBallet };

        /// <summary>4枚集約の変化先（特殊アイテム）。セットメンバーではない。</summary>
        public const string Finale = "無銘の剣舞譜";

        /// <summary>id が [剣の舞] セットメンバーか（Finale は含まない）。</summary>
        public static bool IsDance(string id) => id != null && System.Array.IndexOf(All, id) >= 0;

        /// <summary>[剣の舞] の品の単体効果に掛ける倍率 (2026-11-20): 持っている [剣の舞] が 2 枚で 1.5 倍・3 枚で 2 倍 (1 枚は 1 倍・4 枚揃うと〈無銘の剣舞譜〉へ変わる)。
        /// 枚数は <see cref="OwnedCount"/> (昇華も含む)。 伸びるのは与ダメージの分だけ (〈エスパーダ・パソドブレ〉の受けるダメージ・〈フルーレ・バレエ〉の生還は伸ばさない)。</summary>
        public static float SoloScale(RunState run)
        {
            int n = OwnedCount(run);
            return n >= 3 ? 2f : n == 2 ? 1.5f : 1f;
        }

        /// <summary>LEGENDARY の秘宝を選んだ枠を、 まれに [剣の舞] へ差し替える (〈サーベル・ワルツ〉の文・[剣の舞] を 1 枚以上持っている時だけ)。
        /// 店 (ShopManager.PickItemByKind・LEGENDARY の帯の中で絞る) と同じ確率 <see cref="ItemSystem.Shop.ShopManager.SaberWaltzShopBias"/> を、
        /// 交換マス・宝箱 (秘宝のマス) にも掛ける (2026-11-20)。 picked が LEGENDARY の秘宝でなければ、 または候補に [剣の舞] が無ければ、 乱数を引かずにそのまま返す
        /// (乱数は場所ごとの鍵 <paramref name="rngKey"/> なので、 他の抽選の列は動かない)。</summary>
        public static ItemSystem.CompleteItemData MaybeSwapToDance(RunState run, ItemSystem.CompleteItemData picked,
                                                                   System.Collections.Generic.List<ItemSystem.CompleteItemData> pool, string rngKey)
        {
            if (picked == null || pool == null || picked.rarity != ItemSystem.ItemRarity.LEGENDARY || picked.category != ItemSystem.ItemCategory.Passive) return picked;
            if (run == null || OwnedCount(run) <= 0) return picked;
            var dance = pool.FindAll(it => it != null && it.rarity == ItemSystem.ItemRarity.LEGENDARY && IsDance(it.internalName));
            if (dance.Count == 0 || !GameRng.Chance(ItemSystem.Shop.ShopManager.SaberWaltzShopBias, rngKey)) return picked;
            var d = dance[GameRng.RangeAuto(rngKey + ".pick", 0, dance.Count)];
            if (UnityEngine.Debug.unityLogger.logEnabled) UnityEngine.Debug.Log($"[剣の舞] LEGENDARY の枠を差し替え: {picked.internalName} → {d.internalName} ({rngKey})");
            return d;
        }

        /// <summary>所持している剣の舞の種類数（昇華済みも含む＝OwnsPassive）。</summary>
        public static int OwnedCount(RunState run)
        {
            if (run == null) return 0;
            int n = 0;
            foreach (var id in All) if (run.OwnsPassive(id)) n++;
            return n;
        }

        /// <summary>self を除いた「他の剣の舞」所持数（昇華含む）。
        /// サーベル・ワルツの「他の剣の舞がインベントリか昇華に存在しないとき」判定に使う。</summary>
        public static int OtherCount(RunState run, string self)
        {
            int n = OwnedCount(run);
            if (run != null && run.OwnsPassive(self)) n--;
            return n < 0 ? 0 : n;
        }

        /// <summary>インベントリ(ownedPassiveItems のみ・昇華は除外)にある剣の舞の枚数。
        /// 仕様「[剣の舞]が4つインベントリにある」= ここで4を満たす（昇華は数えない）。</summary>
        public static int CountInInventory(RunState run)
        {
            if (run?.ownedPassiveItems == null) return 0;
            int n = 0;
            foreach (var id in All) if (run.ownedPassiveItems.Contains(id)) n++;
            return n;
        }

        /// <summary>インベントリに剣の舞が4枚揃っていれば、4枚を削除して〈無銘の剣舞譜〉を付与する。
        /// 変化した場合 true。seenPassiveItemIds は維持され、剣の舞の再取得・再陳列は引き続き禁止される。</summary>
        /// <summary>[計装 2026-09-14] 4 枚集約が成立したラン数と、 成立した層。
        /// <b>発火回数ではなく「何ランで揃ったか」を数える。</b>
        /// 〈無銘の剣舞譜〉は 1 発 +30.3 で atkBase のパッシブ加算の 24.6% を占めるが、
        /// それが「稀にしか揃わない報酬」なのか「常道」なのかは発火回数では分からない
        /// (揃ったランは以後毎ターン鳴り続けるので、 回数はラン長の代理になる)。</summary>
        public static long Transforms;
        /// <summary>[計装] 剣の舞を 1 枚取得した回数。 <b>提示 (ShopManager.DanceOffered) と分けて数える</b>
        /// ── 「出ていないのか、 出ているのに買われていないのか」は合算では切り分かない。</summary>
        public static long Acquired;
        public static readonly long[] TransformsByFloor = new long[9];
        public static void ResetStats()
        { Transforms = 0; Acquired = 0; System.Array.Clear(TransformsByFloor, 0, TransformsByFloor.Length); }

        public static bool TryTransform(RunState run)
        {
            if (run?.ownedPassiveItems == null) return false;
            if (CountInInventory(run) < All.Length) return false;
            Transforms++;
            TransformsByFloor[UnityEngine.Mathf.Clamp(run.Depth, 0, 8)]++;

            // 後ろから消して index ズレを防ぐ（刻印リストも PassiveAddHelper.RemoveAt が同期）
            for (int i = run.ownedPassiveItems.Count - 1; i >= 0; i--)
                if (IsDance(run.ownedPassiveItems[i]))
                    ItemSystem.Helpers.PassiveAddHelper.RemoveAt(run, i);

            ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(run, Finale);

            // 取得時シード: 4枚集約完成への報酬として現在層 × 15 の剣先を初期付与 (BladeDance.SeedPerFloor) (後半取得偏重の救済)
            var bd = ItemSystem.PassiveSkills.PassiveSkillRegistry.Get(Finale)
                     as ItemSystem.PassiveSkills.Effects.BladeDance;
            bd?.SeedOnAcquire(run.currentFloor);   // 見せる層 (1〜5)。 run.Depth は旧い深さ (1/3/5/6/7/8) なので使わない (2026-11-25)

            UnityEngine.Debug.Log("[剣の舞] インベントリに4枚集約 → 全消滅し〈無銘の剣舞譜〉に変化");
            return true;
        }
    }
}
