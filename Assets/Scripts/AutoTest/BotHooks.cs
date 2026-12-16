using System.Collections.Generic;
using GameLoop;

namespace AutoTest
{
    /// <summary>
    /// 本体の差し込み口 (<see cref="GameHooks"/>) へ BOT を繋ぐ。 ボスの数値の差し替え口 <see cref="CombatSystem.BossParams.Overrides"/> は
    /// ここでは触らない (差し込んでいた L3 ボス調整器は 2026-11-12 に削除・#126。 2026-11-14 から測定の口 AutoRunner.bossParamSpec が毎ラン入れ外しする)。
    /// AutoRunner の生成時に <see cref="Install"/>、 破棄時に <see cref="Uninstall"/>。
    /// </summary>
    public static class BotHooks
    {
        /// <summary>学習済み準パワーを攻撃力スケールへ換算する係数 (自動装備の武器評価 <c>Loadout.WeaponEV</c> に足す)。
        ///
        /// <para><b>大きく取る。</b> 素の attackPower(1〜8) / 会心率(5〜40%) は合計 13 点ぶんの
        /// 幅があるのに対し、 武器間の準パワー差は 1.3 程度しかない。 係数が小さいと
        /// <b>生のステータスが学習値を 5:1 で押し潰す</b> ── そして生の数値は
        /// <b>防御とパッシブの価値を一切表現できない</b> (盾は攻撃1〜4/会心1〜2 で必ず負ける)。
        /// 学習値は実測された寄与そのものなので、 代理指標に劣後させる理由がない。</para>
        ///
        /// <para>0 にすると旧来の「ステータスだけ」に戻る。 <b>暫定値・要測定</b>。</para></summary>
        private const float LearnedWeaponWeight = 6.0f;

        /// <summary>[2026-11-10] 軸に寄せる方策 (AutoRunner.buyAxisFocus)。 空 = 無効。 開幕の品の選択と挑戦カードで、 この軸を優先する。</summary>
        public static string AxisFocus = "";
        /// <summary>軸に寄せる加点 (序列の段の数・× StepPerTier)。</summary>
        public static int AxisFocusBonus = 1;

        /// <summary>[2026-11-23] 寄せる軸の中の分岐 (AutoRunner.buyBranchFocus・"A" / "B"・空 = 無効)。</summary>
        public static string BranchFocus = "";

        /// <summary>[2026-11-23] BOT が選ばない品 (AutoRunner.botBanItemIds・依存の測定)。 空 = 無効。 店・提示の択・戦闘報酬・開幕の品で選ばない (配られる品は止めない)。</summary>
        public static readonly HashSet<string> BanIds = new HashSet<string>();
        public static bool IsBanned(string id) => BanIds.Count > 0 && id != null && BanIds.Contains(id);

        /// <summary>寄せる軸の品の分岐の加減 (加点の倍数): 指定した分岐の品 +1 (= 加点 2 倍)・もう一方の分岐の品 −1 (= 加点 0・禁止はしない)・共通の品と分岐の指定なしは 0。
        /// 分岐は items.json の branch (id の綴りは読まない)。</summary>
        public static int BranchAdj(string id)
        {
            if (string.IsNullOrEmpty(BranchFocus) || string.IsNullOrEmpty(id)) return 0;
            var it = ItemSystem.ItemDatabase.Instance?.GetItem(id);
            if (it == null || string.IsNullOrEmpty(it.branch) || !InFocus(it.axis)) return 0;
            return it.branch == BranchFocus ? 1 : -1;
        }

        private static bool IsFocusItem(string id)
            => !string.IsNullOrEmpty(id) && InFocus(ItemSystem.ItemDatabase.Instance?.GetItem(id)?.axis);

        /// <summary>軸 <paramref name="axis"/> が寄せる軸か。 <see cref="AxisFocus"/> は「、」か「,」区切りで複数の軸を書ける (2026-11-20・軸の組み合わせの測定)。</summary>
        public static bool InFocus(string axis)
        {
            if (string.IsNullOrEmpty(AxisFocus) || string.IsNullOrEmpty(axis)) return false;
            foreach (var a in AxisFocus.Split(',', '、')) if (a.Trim() == axis) return true;
            return false;
        }

        /// <summary>[2026-12-16] Naive 技量時は ITT (BuyScore) を使わず「レア度＋自軸数」の素朴評価で秘宝・店・武器を選ぶ。</summary>
        public static bool NaiveItemScoring;

        /// <summary>初心者の直感評価: レア度 (1..4) ＋ 所持している自軸の個数 (最大 4 × 0.6) − 呪い補正。ITT 非依存。</summary>
        public static float NaivePassiveScore(RunState run, string id)
        {
            if (string.IsNullOrEmpty(id)) return 0f;
            var d = ItemSystem.ItemDatabase.Instance?.GetItem(id);
            if (d == null) return 0f;
            float sc = (int)d.rarity + 1f; // BRONZE=1, SILVER=2, GOLD=3, LEGENDARY=4
            if (run != null && ItemSystem.AxisPool.IsRanked(d.axis))
            {
                int cnt = ItemSystem.PassiveSkills.AxisRules.Count(run, d.axis);
                if (cnt > 4) cnt = 4;
                sc += cnt * 0.6f;
            }
            if (CombatSystem.DiePassives.IsCursedOffer(run, id)) sc -= 0.5f;
            return sc;
        }

        public static void Install()
        {
            GameHooks.BotDriving = true;
            GameHooks.ChooseStartingPassive = ChooseByBuyScore;
            GameHooks.ChooseOfferedPassive = ChooseOrSkip;       // イベントの「Nつから選ぶ」(2026-11-12)・宝箱・支給・縄張りの宝・交換マス。 欲しい軸の品から買いの点で選び、 無ければ見送り換金 (2026-11-21)
            GameHooks.ChooseTradeAway = ChooseLowestBuyScore;     // 交換マスで差し出す品 (2026-11-20)。 買いの点 (ITT の序列) が一番低い物
            GameHooks.ChooseOfferedDie = ChooseDieByPower;        // イベントの「賽を提示して交換」(2026-11-20)。 店で賽を買う時と同じ見積もり (InventoryPower.DiePowerDelta)
            GameHooks.WeaponEvBonus = LearnedWeaponBonus;
            GameHooks.MeasureRunPower = InventoryPower.Compute;
            GameHooks.OnCritRateResolved = CritRateCensus.Note;
        }

        /// <summary>挑戦カードの 2 枚から、 裏のバフが自分の軸 (品の数が一番多い軸) に合う方を取る (2026-11-09・裏の軸は Card.axis・2026-11-22)。
        /// 軸の札は「その軸の品の数」、 汎用の札は 1 で比べ、 同点は先頭。 表は見ない (方策は最小限・比べるための基準)。
        /// <para>七つの大罪 (裏なし・難易度 10 の 4→5): ムシュファの強欲だけ所持金と消耗品を見る ── 失う物が少ない
        /// (所持金 <see cref="GreedCheapCoins"/>G 以下・消耗品 1 個以下) なら強欲を取り、 多ければ避ける。 ほかの 6 柱は同点 (先頭)。</para></summary>
        public static int ChooseChallengeByAxis(System.Collections.Generic.IReadOnlyList<string> offer)
        {
            var run = GameManager.Instance?.Run;
            int best = 0; float bestScore = float.MinValue;
            for (int i = 0; i < offer.Count; i++)
            {
                MetaProgression.ChallengeCards.Split(offer[i], out var deb, out var buf);
                float score;
                if (buf == null && deb != null && MetaProgression.ChallengeCards.IsSin(deb.kind))
                {
                    score = ScoreChallengeSin(deb.kind, run);
                }
                else
                {
                    string axis = buf?.axis;
                    float bufScore = axis != null ? (float)ItemSystem.PassiveSkills.AxisRules.Count(run, axis) : 1f;
                    float pen = deb != null ? ScoreChallengeDebuff(deb.kind, deb.tier, run) : 0f;
                    score = bufScore * 0.6f + pen;
                    if (InFocus(axis)) score += 1000f;   // [2026-11-10] 軸に寄せる方策
                }
                if (score > bestScore) { bestScore = score; best = i; }
            }
            if (offer.Count >= 2 && run != null && run.challengeDifficulty > 0
                && UltraMacroPolicy.Active && UltraMacroPolicy.UnshackledChallenge)
                return AutoRunner.UltraChooseChallenge(run, offer, best);
            return best;
        }

        private static float ScoreChallengeDebuff(string kind, int tier, GameLoop.RunState run)
        {
            switch (kind)
            {
                case MetaProgression.ChallengeCards.EnemyAtk:
                    if (tier == 3) return -9.0f;
                    if (tier == 2) return -6.5f;
                    return -3.5f;
                case MetaProgression.ChallengeCards.Twin:
                    if (tier == 3) return -8.5f;
                    return -6.0f;
                case MetaProgression.ChallengeCards.Opener:
                    if (tier == 3) return -7.0f;
                    return -4.5f;
                case MetaProgression.ChallengeCards.Heal:
                    if (tier == 3) return -7.5f;
                    if (tier == 2) return -4.5f;
                    return -2.5f;
                case MetaProgression.ChallengeCards.Regen:
                {
                    float p = -3.5f;
                    if (tier == 3) p = -5.5f;
                    int slowCnt = ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Shield)
                                + ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Poison);
                    if (slowCnt >= 3) p -= 1.5f;
                    return p;
                }
                case MetaProgression.ChallengeCards.Deadline:
                    if (tier == 3) return -6.5f;
                    if (tier == 2) return -5.0f;
                    return -2.5f;
                case MetaProgression.ChallengeCards.Steel:
                    if (tier == 3) return -6.5f;
                    if (tier == 2) return -4.5f;
                    return -2.5f;
                case MetaProgression.ChallengeCards.EnemyHp:
                    if (tier == 3) return -4.5f;
                    if (tier == 2) return -3.0f;
                    return -1.5f;
                case MetaProgression.ChallengeCards.Heavy:
                    if (tier == 3) return -4.5f;
                    if (tier == 2) return -2.5f;
                    return -1.5f;
                case MetaProgression.ChallengeCards.Clog:
                    if (tier == 3) return -6.5f;
                    if (tier == 2) return -3.5f;
                    return -2.0f;
                case MetaProgression.ChallengeCards.Bag:
                    if (tier == 3) return -3.5f;
                    if (tier == 2) return -3.0f;
                    return -1.5f;
                case MetaProgression.ChallengeCards.Price:
                    if (tier == 3) return -5.0f;
                    if (tier == 2) return -3.5f;
                    return -2.0f;
                case MetaProgression.ChallengeCards.Ukemi:
                    if (tier == 3) return -3.5f;
                    return -2.5f;
                case MetaProgression.ChallengeCards.Money:
                {
                    float p = -1.5f;
                    if (tier == 3) p = -4.0f;
                    else if (tier == 2) p = -2.5f;
                    if ((run?.coins ?? 0) >= 120) p -= 1.5f;
                    return p;
                }
                case MetaProgression.ChallengeCards.Lowball:
                    if (tier == 2) return -2.5f;
                    return -1.5f;
                case MetaProgression.ChallengeCards.HeavyDice:
                {
                    float p = -1.0f;
                    if (tier == 3) p = -3.0f;
                    else if (tier == 2) p = -2.0f;
                    if (ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Support) >= 3) p -= 2.0f;
                    return p;
                }
                default: return 0f;
            }
        }

        private static float ScoreChallengeSin(string kind, GameLoop.RunState run)
        {
            switch (kind)
            {
                case MetaProgression.ChallengeCards.SinWrath:
                {
                    float p = -6.5f;
                    int php = run?.playerHP ?? 0, pmax = run?.playerMaxHP ?? 0;
                    if (pmax > 0 && php * 10 < pmax * 8) p -= 2.0f;
                    return p;
                }
                case MetaProgression.ChallengeCards.SinPride:
                {
                    float p = -5.5f;
                    if (ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Shield) >= 2) p -= 4.0f;
                    return p;
                }
                case MetaProgression.ChallengeCards.SinGluttony:
                {
                    float p = -6.5f;
                    if ((run?.playerMaxHP ?? 0) < 150) p -= 2.0f;
                    return p;
                }
                case MetaProgression.ChallengeCards.SinEnvy:
                {
                    float p = -5.5f;
                    int slowCnt = ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Shield)
                                + ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Poison);
                    if (slowCnt >= 4) p -= 1.5f;
                    return p;
                }
                case MetaProgression.ChallengeCards.SinSloth: return -5.5f;
                case MetaProgression.ChallengeCards.SinGreed:
                {
                    int coins = run?.coins ?? 0;
                    int cons = run?.ownedConsumables?.Count ?? 0;
                    int passives = run?.ownedPassiveItems?.Count ?? 0;
                    return -1.0f - (coins / 60f) - (cons * 0.8f) - (passives * 0.10f);
                }
                case MetaProgression.ChallengeCards.SinLust:
                {
                    float p = -3.5f;
                    if (ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Support) >= 3) p -= 2.5f;
                    return p;
                }
                default: return 0f;
            }
        }

        /// <summary>BOT がムシュファの強欲を「安い」と見る所持金 (G・仮)。</summary>
        public const int GreedCheapCoins = 60;

        public static void Uninstall()
        {
            GameHooks.Clear();
        }

        /// <summary>賽の提示から、 今の賽より強いと見積もる (店で賽を買う判断 WouldBuyDie と同じ DiePowerDelta &gt; 0) 中で一番の賽を選ぶ。 無ければ -1 (替えない)。</summary>
        private static int ChooseDieByPower(IReadOnlyList<string> offers)
        {
            var run = GameManager.Instance?.Run;
            int best = -1, bestDelta = 0;
            for (int i = 0; i < offers.Count; i++)
            {
                int d = InventoryPower.DiePowerDelta(run, offers[i]);
                if (d > bestDelta) { bestDelta = d; best = i; }
            }
            return best;
        }

        /// <summary>学習した購入スコアが最大の提示を選ぶ。 同点は先の方 (旧実装と同じ)。</summary>
        /// <summary>買いの点 (<see cref="LearnedPriorityProvider.BuyScore"/>) が一番低い品の添字 (同点は先頭)。 軸に寄せる方策の加点も同じく足して比べる。</summary>
        internal static int ChooseLowestBuyScore(IReadOnlyList<string> offers)
        {
            var gm = GameManager.Instance;
            var run = gm?.Run;
            bool isExchTile = gm != null && gm.CurrentPhase == GameManager.GamePhase.ExchangeTile;
            bool ultraUnshackled = UltraMacroPolicy.Active && UltraMacroPolicy.UnshackledShopTermExch;
            if (!isExchTile && !ultraUnshackled) return 0;

            int best = 0; float bestScore = float.PositiveInfinity;
            if (isExchTile)
            {
                for (int i = 0; i < offers.Count; i++)
                {
                    float sc = (NaiveItemScoring && !UltraMacroPolicy.Active)
                        ? NaivePassiveScore(run, offers[i])
                        : LearnedPriorityProvider.BuyScore(offers[i]);
                    if (IsFocusItem(offers[i])) sc += AxisFocusBonus * (1 + BranchAdj(offers[i])) * LearnedPriorityProvider.StepPerTier;
                    if (sc < bestScore) { bestScore = sc; best = i; }
                }
            }
            if (offers.Count >= 2 && ultraUnshackled)
                return AutoRunner.UltraChooseTradeAway(run, offers, best);
            return best;
        }

        /// <summary><b>見送り換金の判断 (2026-11-21・full-item-rework-spec §1-5)。</b> 取る品: 枠外 (金・軸なし)・寄せる軸 (<see cref="AxisFocus"/>)・
        /// 本命の軸 (偏重の上位 2 軸・2 番目と同数の軸も)。 軸の秘宝を持つ軸が 2 つに満たないうちは何でも取る (軸を探る段)。 それ以外の 8 軸の品は見送る (4 枠を汚さない)。
        /// 〈銭皿〉を持っていれば、 一番の軸でない BRONZE も見送る。
        /// 乱数は引かない。</summary>
        public static bool WantsPassive(RunState run, string id)
        {
            if (IsBanned(id)) return false;
            if (BlocksFocusSlot(run, id)) return false;
            var d = ItemSystem.ItemDatabase.Instance?.GetItem(id);
            if (d == null || !d.IsPassive || !ItemSystem.AxisPool.IsRanked(d.axis) || InFocus(d.axis)) return true;
            int first = 0, second = 0, held = 0;
            foreach (var a in ItemSystem.PassiveSkills.AxisRules.Ranked)
            {
                int n = ItemSystem.PassiveSkills.AxisRules.Count(run, a);
                if (n <= 0) continue;
                held++;
                if (n > first) { second = first; first = n; } else if (n > second) second = n;
            }
            if (held < 2) return true;
            int mine = ItemSystem.PassiveSkills.AxisRules.Count(run, d.axis);
            // 〈銭皿〉(見送り換金 +100%): 一番の軸でない BRONZE は見送る (23G の方が重い)
            if (d.rarity == ItemSystem.ItemRarity.BRONZE && mine < first && run.OwnsPassive(ItemIds.GoldCoinDish)) return false;
            return mine >= second;
        }

        /// <summary>寄せる軸 (<see cref="AxisFocus"/>) がまだ出現の枠に無く、 空きが残り 1 枠の時、 枠に無い別の軸の品か (取ると寄せる軸が枠に入れず、 以後その軸が出ない)。
        /// 2026-11-22: 毒の寄せで 19% のランが枠に入れず自軸 0 個だった (G5)。 full-item-rework-spec §1-3 の「4 枠の純度を守る」。</summary>
        public static bool BlocksFocusSlot(RunState run, string id)
        {
            if (string.IsNullOrEmpty(AxisFocus) || run?.lockedAxes == null) return false;
            if (run.lockedAxes.Count != ItemSystem.AxisPool.LockSlots - 1) return false;
            foreach (var a in run.lockedAxes) if (InFocus(a)) return false;
            var d = ItemSystem.ItemDatabase.Instance?.GetItem(id);
            return d != null && d.IsPassive && ItemSystem.AxisPool.IsRanked(d.axis) && !InFocus(d.axis) && !run.lockedAxes.Contains(d.axis);
        }

        /// <summary>呪物の賽の呪いの付いた提示 (手に入れると最大 HP −5・2026-11-25) の買いの点の差し引き。 Tier 1 段ぶん (仮の値・測定はまだ)。</summary>
        public const float CursePenaltyTiers = 1f;
        public static float CursePenalty(string id)
            => CombatSystem.DiePassives.IsCursedOffer(GameManager.Instance?.Run, id) ? CursePenaltyTiers * LearnedPriorityProvider.StepPerTier : 0f;

        /// <summary>提示から、 欲しい品 (<see cref="WantsPassive"/>) の中で買いの点が一番の品を選ぶ。 欲しい品が無ければ −1 (見送り換金)。
        /// Super (非 Ultra) は深さ 5 以降、 ヴェスカ戦で効果を持たない道中専用品 (<see cref="GameLoop.GateBoons.IsDeadInVesca"/>) を見送る。</summary>
        public static int ChooseOrSkip(IReadOnlyList<string> offers)
        {
            var run = GameManager.Instance?.Run;
            if (NaiveItemScoring && !UltraMacroPolicy.Active)
            {
                int nBest = -1; float nBestSc = float.NegativeInfinity;
                for (int i = 0; i < offers.Count; i++)
                {
                    if (IsBanned(offers[i])) continue;
                    float sc = NaivePassiveScore(run, offers[i]);
                    if (sc > nBestSc) { nBestSc = sc; nBest = i; }
                }
                return nBest;
            }
            bool skipDeadVesca = !UltraMacroPolicy.Active && run != null && run.Depth >= 5;
            int best = -1; float bestScore = float.NegativeInfinity;
            for (int i = 0; i < offers.Count; i++)
            {
                if (!WantsPassive(run, offers[i])) continue;
                if (skipDeadVesca && GameLoop.GateBoons.IsDeadInVesca(offers[i])) continue;
                float sc = LearnedPriorityProvider.BuyScore(offers[i]) - CursePenalty(offers[i]);
                if (IsFocusItem(offers[i])) sc += AxisFocusBonus * (1 + BranchAdj(offers[i])) * LearnedPriorityProvider.StepPerTier;
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            if (UltraMacroPolicy.Active) return AutoRunner.UltraChooseOffer(run, offers, best);
            return best;
        }

        private static int ChooseByBuyScore(IReadOnlyList<string> offers)
        {
            var run = GameManager.Instance?.Run;
            int best = 0; float bestScore = float.NegativeInfinity;
            for (int i = 0; i < offers.Count; i++)
            {
                if (IsBanned(offers[i])) continue;
                float sc = (NaiveItemScoring && !UltraMacroPolicy.Active)
                    ? NaivePassiveScore(run, offers[i])
                    : (LearnedPriorityProvider.BuyScore(offers[i]) - CursePenalty(offers[i]));
                if (IsFocusItem(offers[i])) sc += AxisFocusBonus * (1 + BranchAdj(offers[i])) * LearnedPriorityProvider.StepPerTier;   // [2026-11-10] 軸に寄せる方策
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            return best < offers.Count && IsBanned(offers[best]) ? -1 : best;   // 禁止の品しか無い = 見送り
        }

        private static float LearnedWeaponBonus(string id)
        {
            if (NaiveItemScoring) return 0f;
            if (string.IsNullOrEmpty(id)) return 0f;
            string fam = ItemSystem.ItemDatabase.Instance?.GetItem(id)?.family;
            string key = !string.IsNullOrEmpty(fam) ? fam + "_t4" : id;   // 家系の終端で代表
            if (!LearnedPriorityProvider.HasLearned(key)) return 0f;
            return LearnedPriorityProvider.PowerScore(key) * LearnedWeaponWeight;
        }
    }
}
