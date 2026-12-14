using System.Collections.Generic;
using UnityEngine;
using EventSystem.TimedEffects;
using GameLoop;
using ItemSystem;
using MapSystem;

namespace EventSystem
{
    /// <summary>
    /// 効果命令を RunState / ProvisionSystem に適用する。
    /// 戦闘トリガなど即時に解決できない効果は ExecutionResult に集約して返す。
    /// </summary>
    public static class EventEffectExecutor
    {
        public class ExecutionResult
        {
            public bool triggerCombat;
            public bool triggerEliteCombat;
            public bool triggerRandomEvent;
            /// <summary>HP 減少効果 (HpDelta / HpSetTo) により run.playerHP が 0 以下に達したか。</summary>
            public bool playerDied;
            /// <summary>この選択で使うターン (効果「ターン+N」の合計)。 実行はここではせず、
            /// イベントを閉じて地図へ戻った時に GameManager が進める (追跡者が動き、 捕まれば戦闘になる)。</summary>
            public int turnsToPass;
            /// <summary>航行の効果 (地図を明かす・追跡者を撒く・近道・前線 …・2026-11-12)。 ターンと同じく、 ここでは実行せず
            /// イベントを閉じて地図へ戻った時に GameManager が適用する (<c>GameManager.ApplyEventNav</c>)。 並びは書いた順。</summary>
            public List<EventEffect> navEffects = new List<EventEffect>();
            /// <summary>戦闘勝利後に再適用すべき効果（「勝利後...」プレフィックス付き）</summary>
            public List<EventEffect> postCombatEffects = new List<EventEffect>();
            /// <summary>UI 表示用ログ</summary>
            public List<string> log = new List<string>();
            /// <summary>引いた確率分岐の添字 (結果の欄の「N%で」の順・0 始まり)。 確率分岐が無ければ -1 (2026-11-12)。
            /// 画面 (選んだ後の文) と戦記 (記録の文) が分岐ごとの文を選ぶのに使う (<c>EventChoice.PostFlavorFor</c> / <c>DigestFor</c>)。
            /// 1 選択肢に確率分岐は 1 つ (解析がそう作る) なので、 最初に引いたものを残す。</summary>
            public int pickedBranch = -1;
            /// <summary>賽ロールの詳細結果 (UI の v8b 2 個振り演出へ渡す・2026-12-12)。</summary>
            public bool hasDieRoll;
            public string dieRollDieId;
            public EventDieRollKind dieRollKind;
            public int dieRollTarget;
            public int dieRollD1;
            public int dieRollD2;
            public bool dieRollSuccess;
            /// <summary>不安定化 (2026-11-13・GAME.md §5-12): この実行で得た秘宝の数 (秘宝を得る・N つから選ぶ・止まらない時計・品の指定で秘宝)。</summary>
            public int relicsGained;
            /// <summary>不安定化: この実行で起きた、 秘宝のほかの<b>持ち物が増える</b>得の効果の数 (<see cref="NoteGain"/> 経由・
            /// 数えるかは <see cref="MapSystem.FreeMove.Instability.CountsAsEventGain"/> の 1 か所・2026-11-13 三版)。
            /// 数えない得: HP の回復・最大 HP・時限バフ・航行の効果・店の値引き・休憩の上乗せ・観測所の写し。
            /// 得として渡さない: 嵐を遠ざける (それ自体が累計 −N)・秘宝を差し出して替える (交換)・武器を鍛える (自分の素材を払う・休憩の鍛えると同じ)。</summary>
            public int otherGains;

            /// <summary>得の効果が 1 つ起きた (種類 <paramref name="k"/>)。 持ち物が増える種類だけ <see cref="otherGains"/> に数える。</summary>
            public void NoteGain(MapSystem.FreeMove.EventGainKind k)
            {
                if (MapSystem.FreeMove.Instability.CountsAsEventGain(k)) otherGains++;
            }
        }

        /// <summary>
        /// 効果リストを実行する。
        /// </summary>
        public static ExecutionResult Execute(List<EventEffect> effects, RunState run)
        {
            var result = new ExecutionResult();
            if (effects == null || run == null) return result;

            foreach (var eff in effects)
            {
                if (eff == null) continue;

                if (eff.postCombat)
                {
                    // 戦闘後に再適用するよう保留（戦闘トリガがあれば後で発火する）
                    result.postCombatEffects.Add(eff);
                    continue;
                }

                ExecuteOne(eff, run, result);
                if (result.playerDied) break;
            }
            return result;
        }

        private static void ExecuteOne(EventEffect eff, RunState run, ExecutionResult result)
        {
            switch (eff.type)
            {
                case EventEffectType.None:
                    break;

                case EventEffectType.HpDelta:
                {
                    int hpBefore = run.playerHP;
                    run.playerHP = Mathf.Clamp(run.playerHP + eff.amount, 0, run.playerMaxHP);
                    GameLoop.HpOutsideDiag.Add("イベント:HP減", hpBefore - run.playerHP);   // [計装 2026-11-05]
                    if (eff.amount < 0 && run.playerHP <= 0)
                    {
                        if (CombatSystem.DiePassives.TryGravestoneSurvive(run))
                            result.log.Add("墓標の賽が砕け、HP 1 で踏みとどまった");
                        else
                            result.playerDied = true;
                    }
                }
                    result.log.Add($"HP{eff.amount:+0;-0} (現在 {run.playerHP}/{run.playerMaxHP})");
                    if (eff.amount > 0) result.NoteGain(MapSystem.FreeMove.EventGainKind.Heal);
                    break;

                case EventEffectType.HpFullHeal:
                    run.playerHP = run.playerMaxHP;
                    result.log.Add($"HP全回復 ({run.playerHP}/{run.playerMaxHP})");
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.Heal);
                    break;

                case EventEffectType.HpSetTo:
                    GameLoop.HpOutsideDiag.Add("イベント:HP設定", run.playerHP - Mathf.Clamp(eff.amount, 0, run.playerMaxHP));   // [計装 2026-11-05]
                    run.playerHP = Mathf.Clamp(eff.amount, 0, run.playerMaxHP);
                    if (run.playerHP <= 0)
                    {
                        if (CombatSystem.DiePassives.TryGravestoneSurvive(run))
                            result.log.Add("墓標の賽が砕け、HP 1 で踏みとどまった");
                        else
                            result.playerDied = true;
                    }
                    result.log.Add($"HP→{run.playerHP}");
                    break;

                // 現在HPの半分を支払う。 **端数は残す側へ切り上げ、 最低 1 を保証**するので
                // この効果単体では死なない。 HP を固定値 1 にする旧「災厄の予兆」は、
                // 高HPほど代償が軽くなる上に直後の雑魚戦でほぼ確実に死ぬため置き換えた
                // (2026-08-04: 全ランの 29.4% がこの経路で死亡していた)。
                case EventEffectType.HpHalve:
                {
                    int before = run.playerHP;
                    run.playerHP = Mathf.Max(1, (before + 1) / 2);
                    GameLoop.HpOutsideDiag.Add("イベント:HP半減", before - run.playerHP);   // [計装 2026-11-05]
                    result.log.Add($"現在HPの半分を支払った ({before} → {run.playerHP})");
                    break;
                }

                case EventEffectType.MaxHpDelta:
                    run.playerMaxHP = Mathf.Max(1, run.playerMaxHP + eff.amount);
                    run.playerHP = Mathf.Min(run.playerHP, run.playerMaxHP);
                    result.log.Add($"最大HP{eff.amount:+0;-0} → {run.playerMaxHP}");
                    if (eff.amount > 0) result.NoteGain(MapSystem.FreeMove.EventGainKind.MaxHp);
                    break;

                case EventEffectType.GoldDelta:
                {
                    // 2026-11-11 (issue #17): 文面の値は今の大きさ (戦闘 1 回 = 10G)。 収入を ×3/5 する読み替え
                    //   (2026-08-10 の経済リスケールの名残) は外した。 支払いは選べるかの判定 (EventChoice.IsAvailable) と同じ額。
                    int delta = eff.amount;
                    run.coins = Mathf.Max(0, run.coins + delta);
                    result.log.Add($"ゴールド{delta:+0;-0} (現在 {run.coins})");
                    if (delta > 0) result.NoteGain(MapSystem.FreeMove.EventGainKind.Gold);
                    break;
                }

                case EventEffectType.HungerDelta:
                {
                    // 飢餓→物資統合(ADR-0002): 旧「空腹度±N」を物資±N へ。
                    // (食通の懐刀 +1 フックは 2026-07-18 アイテム削除に伴い除去)
                    int amount = eff.amount;
                    if (amount > 0) GameLoop.ProvisionSystem.Recover(run, amount);
                    else if (amount < 0) GameLoop.ProvisionSystem.Reduce(run, -amount);
                    result.log.Add($"物資{amount:+0;-0} (現在 {run.provision}/{run.provisionCap})");
                    if (amount > 0) result.NoteGain(MapSystem.FreeMove.EventGainKind.Provision);
                    break;
                }

                case EventEffectType.ProvisionDelta:
                {
                    // 2026-11-11 (issue #17): 文面の値は今の単位 (1 歩 = 1) で書いてある。 旧単位からの読み替えは外した。
                    int amount = eff.amount;
                    if (amount > 0)
                    {
                        GameLoop.ProvisionSystem.Recover(run, amount);
                        result.log.Add($"物資{amount:+0} (現在 {run.provision}/{run.provisionCap})");
                        result.NoteGain(MapSystem.FreeMove.EventGainKind.Provision);
                    }
                    else if (amount < 0)
                    {
                        // 2026-11-13 (作者の決定): **HP では払わない**。 選択肢の支払いの物資-N は、 足りなければ選べない
                        //   (EventChoice.UnavailableReason)。 ここで足りないのは確率分岐の中の「結果として失う」物資と、
                        //   全部が選べない時の安全弁で選んだ時だけ ── どちらも、 ある分だけ失う (文が「糧食を失った」と言うのと食い違わない)。
                        //   旧: 足りない分を HP で払っていた (物資 1 = HP 5・この効果では死なない)。
                        int need = -amount;
                        int paid = System.Math.Min(need, run.provision);
                        GameLoop.ProvisionSystem.Reduce(run, paid);
                        result.log.Add(paid == 0    ? "物資は手持ちが無く、 失わなかった"
                                     : paid < need ? $"物資-{paid} (手持ちの分だけ・現在 {run.provision}/{run.provisionCap})"
                                                   : $"物資-{paid} (現在 {run.provision}/{run.provisionCap})");
                    }
                    break;
                }

                case EventEffectType.TurnsPass:
                    result.turnsToPass += Mathf.Max(0, eff.amount);
                    result.log.Add($"{eff.amount} ターンを使う");
                    break;

                case EventEffectType.MaterialDelta:
                    run.weaponMaterials = Mathf.Max(0, run.weaponMaterials + eff.amount);
                    result.log.Add($"武器強化素材{eff.amount:+0;-0} (現在 {run.weaponMaterials})");
                    if (eff.amount > 0) result.NoteGain(MapSystem.FreeMove.EventGainKind.Material);
                    break;

                case EventEffectType.ArmorDurabilityLoss:
                    // 防具耐久度システム未実装。ログのみ残す。
                    result.log.Add("防具の耐久値減少（システム未実装）");
                    break;

                case EventEffectType.TimedBuff:
                {
                    int charges = TimedEffectRegistry.GetDefaultCharges(eff.param);
                    AddOrIncrement(run.timedBuffs, eff.param, charges);
                    result.log.Add($"時限バフ獲得: {eff.param} ({charges}回)");
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.TimedBuff);
                    break;
                }

                case EventEffectType.TimedDebuff:
                {
                    int charges = TimedEffectRegistry.GetDefaultCharges(eff.param);
                    AddOrIncrement(run.timedDebuffs, eff.param, charges);
                    result.log.Add($"時限デバフ獲得: {eff.param} ({charges}回)");
                    break;
                }

                case EventEffectType.PermanentDebuff:
                    run.permanentDebuffs.Add(eff.param);
                    result.log.Add($"永続デバフ獲得: {eff.param}");
                    break;

                case EventEffectType.GainPassiveItem:
                {
                    string id = string.IsNullOrEmpty(eff.param)
                        ? PickRandomItemId(ItemCategory.Passive, run)
                        : eff.param;
                    if (!string.IsNullOrEmpty(id))
                    {
                        ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(run, id);
                        result.log.Add($"秘宝獲得: {ResolveLabel(id)}");      // 画面に出す言い方 (データの書式「パッシブアイテム獲得」は EventParser が読むので変えない)
                        if (GameLoop.ItemIds.CountsAsTakenRelic(id)) result.relicsGained++;   // 進行の資格の品 (確信の 3 品) は不安定化に数えない (2026-11-13)
                        ApplyPassiveAcquisitionBonus(run, id, result);
                    }
                    break;
                }

                case EventEffectType.GainConsumableItem:
                {
                    string id = string.IsNullOrEmpty(eff.param)
                        ? PickRandomItemId(ItemCategory.Consumable)
                        : eff.param;
                    if (!string.IsNullOrEmpty(id))
                    {
                        run.TryAddConsumable(id);
                        result.log.Add($"消費アイテム獲得: {ResolveLabel(id)}");
                        result.NoteGain(MapSystem.FreeMove.EventGainKind.Consumable);
                    }
                    break;
                }

                case EventEffectType.GainSpecificItem:
                    // カテゴリ未指定: パッシブ扱い（イベントで [固有名] 指定された場合）
                    if (!string.IsNullOrEmpty(eff.param))
                    {
                        GameLoop.Loadout.Gain(run, eff.param);   // 武器なら 1 本だけ (入れ替えるかを聞く・2026-11-11)
                        result.log.Add($"アイテム獲得: {ResolveLabel(eff.param)}");
                        if (ItemDatabase.Instance?.GetItem(eff.param)?.category == ItemCategory.Passive) { if (GameLoop.ItemIds.CountsAsTakenRelic(eff.param)) result.relicsGained++; }   // 進行の資格の品は数えない
                        else result.NoteGain(MapSystem.FreeMove.EventGainKind.Item);
                        ApplyPassiveAcquisitionBonus(run, eff.param, result);
                    }
                    break;

                case EventEffectType.GainFlag:
                    run.ownedFlags.Add(eff.param);
                    result.log.Add($"フラグアイテム獲得: {eff.param}");
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.Flag);
                    break;

                case EventEffectType.ObservatoryTakeCopy:
                    GameLoop.ObservatoryState.TakeCopy();
                    result.log.Add("観測所の写しを持ち帰った");
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.ObservatoryCopy);
                    break;

                case EventEffectType.VescaClockTake:
                    // 秘宝として持つ (2026-11-13)。 結果の行はほかの「秘宝を得た」行と同じ書式 (GainPassiveItem)
                    if (GameLoop.VescaClock.Take(run)) { result.log.Add($"秘宝獲得: {ResolveLabel(GameLoop.ItemIds.VescaClock)}"); result.relicsGained++; }
                    break;

                case EventEffectType.GainTruth:
                    // 〈灰に埋もれた基地・再訪〉の「手記の最後の頁を開く」(2026-11-13)。 〈決意〉が無いラン (起きないはず) では何もしない
                    if (GameLoop.ConvictionSystem.RevealTruthInLayer6(run))
                    {
                        // (実績〈最後の頁〉は 2026-11-17 に〈裂け目の縁〉(5 層へ降りる) へまとめた・docs/GAME.md §24)
                        result.log.Add($"〈{GameLoop.ConvictionSystem.IdResolve}〉が〈{GameLoop.ConvictionSystem.IdTruth}〉に変わった（七層へ進める）");
                    }
                    break;

                case EventEffectType.DiscardFlag:
                    run.ownedFlags.Remove(eff.param);
                    result.log.Add($"フラグアイテム廃棄: {eff.param}");
                    break;

                case EventEffectType.DiscardPassiveItem:
                    if (!string.IsNullOrEmpty(eff.param))
                    {
                        int idx = run.ownedPassiveItems.IndexOf(eff.param);
                        if (idx >= 0)
                            ItemSystem.Helpers.PassiveAddHelper.RemoveAt(run, idx);
                        result.log.Add($"秘宝廃棄: {eff.param}");
                    }
                    break;

                case EventEffectType.EnterCombat:
                    result.triggerCombat = true;
                    result.log.Add("→ 戦闘発生");
                    break;

                case EventEffectType.EnterEliteCombat:
                    result.triggerEliteCombat = true;
                    result.log.Add("→ エリート戦闘発生");
                    break;

                case EventEffectType.RandomEvent:
                    result.triggerRandomEvent = true;
                    result.log.Add("→ ランダムイベント");
                    break;

                case EventEffectType.Probability:
                    ExecuteProbability(eff, run, result);
                    break;

                case EventEffectType.CircusHandover:
                    ExecuteCircusHandover(run, result);
                    break;

                // ── 2026-11-12: 報酬を多様にする汎用の動詞 ──

                case EventEffectType.RevealMap:
                case EventEffectType.RevealEncounters:
                case EventEffectType.RevealSupplies:
                case EventEffectType.ShakeOffPursuer:
                case EventEffectType.PushPursuer:
                case EventEffectType.PullPursuer:
                case EventEffectType.Shortcut:
                case EventEffectType.ShiftFront:
                    // 航行の効果は地図へ戻った時に (ターン+N と同じ口)。 画面の文はここで出す (地図へ戻った直後に必ず適用されるので)
                    result.navEffects.Add(eff);
                    { string s = DescribeNav(eff, run); if (s != null) result.log.Add(s); }
                    // 不安定化: 起きる得の航行の効果 (明かす・撒く・遠ざける (追跡者)・近道) は物が増えない得 (2026-11-13 三版: 数えない・Instability.CountsAsEventGain)。
                    //   嵐を動かす効果はそもそも得として渡さない (それ自体が累計を動かす)
                    if (eff.type != EventEffectType.ShiftFront && EventEffectRoles.RoleOf(eff) == EventEffectRole.Benefit
                        && EventEffectRoles.NotHappeningReason(eff, EventChoice.Situation(run, false, false)) == null)
                        result.NoteGain(MapSystem.FreeMove.EventGainKind.Navigation);
                    break;

                case EventEffectType.OfferPassives:
                    ExecuteOfferPassives(eff.amount, run, result);
                    break;

                case EventEffectType.TradePassive:
                {
                    if (GameLoop.GameManager.TradeLowestPassive(run, out string given, out string got))
                        result.log.Add($"「{ResolveLabel(given)}」を渡し、「{ResolveLabel(got)}」を受け取った");
                    else
                        result.log.Add("取り替えは成り立たなかった");
                    break;
                }

                case EventEffectType.ForgeWeapon:
                {
                    int before = run.weaponMaterials;
                    if (GameLoop.GameManager.TryUpgradeWeapon(run))
                        result.log.Add($"武器を 1 段鍛えた: {ResolveLabel(run.equippedWeaponId)}{(run.weaponPlus > 0 ? "+" : "")} (素材-{before - run.weaponMaterials})");
                    else
                        result.log.Add("武器は鍛えられなかった");
                    break;
                }

                case EventEffectType.NextShopDiscount:
                {
                    // 重ねたら掛け合わせ (足し合わせて 100% を超える、 を上限で止めない形)。 小数は float へ確定させて持つ (Mono の精度)
                    float f = 1f - Mathf.Clamp(eff.amount, 0, 100) / 100f;
                    run.nextShopPriceMul *= f;
                    result.log.Add($"次の店の値段 -{eff.amount}%");
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.ShopDiscount);
                    break;
                }

                case EventEffectType.NextRestBonus:
                    run.nextRestHealBonusPct += Mathf.Max(0, eff.amount);
                    result.log.Add($"次の休憩の回復 +{eff.amount}%（最大 HP の）");
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.RestBonus);
                    break;

                // ── 2026-11-20: 装備・偏重とつながる汎用の動詞 ──

                case EventEffectType.DieRoll:
                    ExecuteDieRoll(eff, run, result);
                    break;

                case EventEffectType.Requirement:
                    // 条件は選べるかの判定 (EventChoice.UnavailableReason) だけが読む。 ここでは何もしない
                    break;

                case EventEffectType.OfferDieSwap:
                {
                    var pool = new List<string>();
                    foreach (var id in GameLoop.EquippedDie.AllIds())
                        if (GameLoop.EquippedDie.Offerable(ItemDatabase.Instance?.GetItem(id), run)) pool.Add(id);
                    var cands = new List<string>();
                    for (int k = 0; k < DieSwapChoices && pool.Count > 0; k++)
                    {
                        int at = GameLoop.GameRng.Range(0, pool.Count, "event.dieSwap");
                        cands.Add(pool[at]);
                        pool.RemoveAt(at);
                    }
                    if (cands.Count == 0) { result.log.Add("差し出せる賽は無かった"); break; }
                    foreach (var id in cands) result.log.Add($"賽の提示: 〈{GameLoop.EquippedDie.Label(id)}〉 面 {string.Join(" ", GameLoop.EquippedDie.FacesOf(id))}");
                    var gm = GameLoop.GameManager.Instance;
                    string got = gm != null ? gm.OfferDieSwap(cands) : "";
                    if (got != null)   // null = 人が地図へ戻ってから選ぶ
                        result.log.Add(got == "" ? "賽は替えなかった" : $"賽を〈{GameLoop.EquippedDie.Label(got)}〉に替えた");
                    break;
                }

                case EventEffectType.OfferAxisPassives:
                    ExecuteOfferPassives(eff.amount, run, result, TopAxis(run));
                    break;

                // ── 2026-11-21: 端子の山札とつながる汎用の動詞 ──

                case EventEffectType.OfferTerminals:
                {
                    bool rare = eff.param == EventEffectRoles.RareTerminal;
                    var offer = GameLoop.GameManager.RollEventTerminals(run, Mathf.Max(1, eff.amount), rare);
                    if (offer.Count == 0) { result.log.Add("差し出せるカードは無かった"); break; }
                    result.NoteGain(MapSystem.FreeMove.EventGainKind.Item);   // 不安定化: 持ち物が増える得 (端子は秘宝でないので +1 の側)
                    var gm = GameLoop.GameManager.Instance;
                    string got = gm != null ? gm.OfferEventTerminals(offer) : null;
                    if (gm == null) { run.terminalDeck.Add(offer[0]); got = offer[0]; }   // 本体の外 (単体の試験): 先頭を加える (秘宝の N 択と同じ)
                    result.log.Add(got == null ? $"{(rare ? "レアの" : "")}カードを {offer.Count} つから 1 つ選ぶ"
                                 : got == "" ? "カードは山札に加えなかった" : $"カードを山札に加えた: {got}");
                    break;
                }

                case EventEffectType.RemoveTerminal:
                {
                    string not = EventEffectRoles.NotHappeningReason(eff, EventChoice.Situation(run, false, false));
                    if (not != null) { result.log.Add(not); break; }
                    var gm = GameLoop.GameManager.Instance;
                    string removed = gm != null ? gm.OfferEventTerminalRemoval() : "";
                    result.log.Add(removed == null ? "山札から抜くカードを 1 枚選ぶ" : removed == "" ? "山札からカードは抜かなかった" : $"山札から抜いた: {removed}");
                    break;
                }
            }
        }

        /// <summary>航行の効果の画面の文 (選んだ直後の結果に並べる)。
        /// <para>2026-11-13: 起きない効果 (追跡者の居ない層の「追跡者を呼ぶ」など) は、 起きない理由を 1 行出す (「この層に追跡者は居ない」)。
        /// 選べるかの判定 (<c>EventChoice.UnavailableReason</c>) と同じ規則・同じ文 (<see cref="EventEffectRoles.NotHappeningReason"/>)。
        /// 代償だけが起きない選択肢・得の一部だけが起きない選択肢は選べるので、 ここで起きなかったことを見せる。
        /// 本体のランでない (航行を判定できない) 時は、 地図が無ければ何も書かない (これまでどおり)。</para></summary>
        private static string DescribeNav(EventEffect eff, RunState run)
        {
            string not = EventEffectRoles.NotHappeningReason(eff, EventChoice.Situation(run, false, false));
            if (not != null) return not;
            var sim = GameLoop.GameManager.Instance != null ? GameLoop.GameManager.Instance.FreeMap : null;
            if (sim == null) return null;
            // 縄張りを出ない番人 (既定) は、 縄張りの中の道だけで動く (FreeMapSim.PushFoe / PullFoe・縁で止まる)
            string leash = sim.Leashed ? "縄張りの中で " : "";
            switch (eff.type)
            {
                case EventEffectType.RevealMap:        return $"周りの {eff.amount} 歩先まで、点の種類が分かる";
                case EventEffectType.RevealEncounters: return $"周りの {eff.amount} 歩先まで、戦闘の相手が分かる";
                case EventEffectType.RevealSupplies:   return "この層の店と休憩の場所が分かる";
                case EventEffectType.ShakeOffPursuer:  return "追跡者の目から外れる";
                case EventEffectType.PushPursuer:      return sim.Leashed ? $"追跡者が{leash}{eff.amount} 歩まで遠のく" : $"追跡者が {eff.amount} 歩遠のく";
                case EventEffectType.PullPursuer:      return sim.Leashed ? $"追跡者が{leash}{eff.amount} 歩まで近づく" : $"追跡者が {eff.amount} 歩近づく";
                case EventEffectType.Shortcut:         return $"時限バフ獲得: 近道 ({eff.amount}回)";   // 時限バフと同じ言い方 (2026-11-13・作者の決定「近道というバフに統一」)
                case EventEffectType.ShiftFront:
                    if (sim.InstabilityMode)   // 嵐 (2026-11-13 二版): 不安定化の累計を N 動かす (遠ざける = 減る・0 未満にはならない)
                        return eff.amount < 0 ? $"嵐が遠のく（不安定 -{-eff.amount}）" : $"嵐が迫る（不安定 +{eff.amount}）";
                    if (sim.StormMode)   // 嵐 (2026-11-13): 嵐の時計を N 手番動かす (手番の時計)
                        return eff.amount < 0 ? $"嵐が {-eff.amount} 手番ぶん遠のく" : $"嵐が {eff.amount} 手番ぶん迫る";
                    return eff.amount < 0 ? $"天候の前線が {-eff.amount} 段退く" : $"天候の前線が {eff.amount} 段迫る";
            }
            return null;
        }

        /// <summary>[廃止] サーカス団引渡し。 旅団契約システムを 2026-08-11 に削除したため、
        /// 引き渡す契約自体が存在しない。 効果種別は enum 順序維持のため残置し、 実行は無効。
        /// 起点イベント〈別れのキャラバン〉もフラグ[サーカス団同行]が立たないので発生しない。</summary>
        private static void ExecuteCircusHandover(RunState run, ExecutionResult result)
        {
            result.log.Add("→ (廃止) サーカス団引渡し");
        }

        private static void ExecuteProbability(EventEffect eff, RunState run, ExecutionResult result)
        {
            if (eff.branches == null || eff.branchWeights == null) return;
            if (eff.branches.Count == 0) return;

            float total = 0f;
            for (int i = 0; i < eff.branchWeights.Count; i++) total += eff.branchWeights[i];
            if (total <= 0f) return;

            float r = GameLoop.GameRng.Value("EventEffectExecutor.1") * total;
            int picked = eff.branches.Count - 1;
            for (int i = 0; i < eff.branchWeights.Count; i++)
            {
                if ((r -= eff.branchWeights[i]) <= 0f) { picked = i; break; }
            }

            int pct = Mathf.RoundToInt(eff.branchWeights[picked] * 100f);
            result.log.Add($"確率分岐: {pct}% 抽選");
            ExecutePickedBranch(eff, picked, run, result);
        }

        private static void ExecuteOfferPassives(int count, RunState run, ExecutionResult result, string axis = null)
        {
            var cands = new List<string>();
            for (int k = 0; k < Mathf.Max(1, count); k++)
            {
                string id = PickRandomItemId(ItemCategory.Passive, run, cands, axis);
                if (!string.IsNullOrEmpty(id) && !cands.Contains(id)) cands.Add(id);
            }
            if (cands.Count == 0)
            {
                if (axis != null) result.log.Add($"{axis}の秘宝は見つからなかった");
                return;
            }
            result.relicsGained++;   // 不安定化: 人が後で選ぶ時も、 提示した時点で 1 つ得たと数える
            var gm = GameLoop.GameManager.Instance;
            if (gm != null)
            {
                // 人が遊んでいる時は地図へ戻ってからの選択画面へ預ける。 BOT は GameHooks で今選ぶ (乱数の消費は同じ)
                string got = gm.OfferPassiveChoice(cands);
                string what = axis != null ? $"{axis}の秘宝" : "秘宝";
                result.log.Add(got == null ? $"{what}を {cands.Count} つから 1 つ選ぶ" : got == "" ? "秘宝を見送った" : $"秘宝獲得: {ResolveLabel(got)}");
            }
            else
            {
                ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(run, cands[0]);
                result.log.Add($"秘宝獲得: {ResolveLabel(cands[0])}");
            }
        }

        private static void ExecutePickedBranch(EventEffect eff, int picked, RunState run, ExecutionResult result)
        {
            if (result.pickedBranch < 0) result.pickedBranch = picked;   // 引き方はそのまま、 どれを引いたかを渡すだけ
            if (picked < eff.branches.Count)
                foreach (var sub in eff.branches[picked])
                {
                    ExecuteOne(sub, run, result);
                    if (result.playerDied) break;
                }
        }

        /// <summary>「賽を提示して交換」で見せる賽の数。</summary>
        public const int DieSwapChoices = 2;

        /// <summary>今の偏重が一番高い軸 (同数なら AxisRules.Ranked の順・全部 0 なら先頭)。 「軸の秘宝をNつから選ぶ」が読む。</summary>
        public static string TopAxis(RunState run)
        {
            string best = ItemSystem.PassiveSkills.AxisRules.Ranked[0];
            int bestN = -1;
            foreach (var a in ItemSystem.PassiveSkills.AxisRules.Ranked)
            {
                int n = GameLoop.GameManager.AxisCountOf(run, a);
                if (n > bestN) { bestN = n; best = a; }
            }
            return best;
        }

        /// <summary>賽ロール (2026-11-20 / 2026-12-12 2 個振り 5 種拡張):
        /// SingleAtLeast は旧 1 回振り、それ以外は装備中の賽を独立一様に 2 回振り (<c>"event.dieRoll"</c> を 2 回消費)、
        /// 条件を満たせば branches[0] (成功)、満たさなければ branches[1] (失敗) を実行する。
        /// 結果の d1/d2/成否を ExecutionResult へ格納し、UI が v8b 演出を再生できるようにする。</summary>
        private static void ExecuteDieRoll(EventEffect eff, RunState run, ExecutionResult result)
        {
            if (eff.branches == null || eff.branches.Count == 0) return;
            string dieId = GameLoop.EquippedDie.IdOf(run);
            var faces = GameLoop.EquippedDie.FacesOf(dieId);
            string label = GameLoop.EquippedDie.Label(dieId);
            int picked;
            if (eff.dieRollKind == EventDieRollKind.SingleAtLeast)
            {
                int face = faces[GameLoop.GameRng.Range(0, faces.Length, "event.dieRoll")];
                bool ok = face >= eff.amount;
                picked = ok ? 0 : 1;
                result.hasDieRoll = true;
                result.dieRollDieId = dieId;
                result.dieRollKind = eff.dieRollKind;
                result.dieRollTarget = eff.amount;
                result.dieRollD1 = face;
                result.dieRollD2 = face;
                result.dieRollSuccess = ok;
                result.log.Add($"〈{label}〉を振った: {face}（{eff.amount} 以上で成功）→ {(ok ? "成功" : "失敗")}");
            }
            else
            {
                int d1 = faces[GameLoop.GameRng.Range(0, faces.Length, "event.dieRoll")];
                int d2 = faces[GameLoop.GameRng.Range(0, faces.Length, "event.dieRoll")];
                bool ok = EventEffectRoles.EvaluateDieRoll2(d1, d2, eff.dieRollKind, eff.amount);
                picked = ok ? 0 : 1;
                result.hasDieRoll = true;
                result.dieRollDieId = dieId;
                result.dieRollKind = eff.dieRollKind;
                result.dieRollTarget = eff.amount;
                result.dieRollD1 = d1;
                result.dieRollD2 = d2;
                result.dieRollSuccess = ok;
                string cond = EventEffectRoles.DieRollConditionShort(eff.dieRollKind, eff.amount);
                string rollDesc = (eff.dieRollKind == EventDieRollKind.SumAtLeast || eff.dieRollKind == EventDieRollKind.SumAtMost)
                    ? $"{d1}・{d2}（計 {d1 + d2} / {cond}）"
                    : $"{d1}・{d2}（{cond}）";
                result.log.Add($"〈{label}〉を振った: {rollDesc}→ {(ok ? "成功" : "失敗")}");
            }
            ExecutePickedBranch(eff, picked, run, result);
        }

        private static void AddOrIncrement(Dictionary<string, int> dict, string key, int delta)
        {
            if (string.IsNullOrEmpty(key)) return;
            dict.TryGetValue(key, out int v);
            dict[key] = v + delta;
        }

        /// <summary>ItemDatabase から指定カテゴリのアイテムをレア度重み付きで1個選出（イベント限定は除外）。</summary>
        /// <summary>〈さびれた観測所〉で写しを持ち帰っていた場合の**上乗せ報酬（固定）**。
        ///
        /// <para><b>選択肢にはしない。</b> 4 つ目の択にすると通常択と排他になり、
        /// パッシブ (最も厚い通貨・実測で 2 個 = 7層到達率 +10.5pt) が
        /// むしろ 1 個減る、という逆転が起きていた。 ラン跨ぎで持ち越した見返りなので
        /// **どの択を選んでも上乗せで入る**形にする。</para>
        ///
        /// <para>付与ロジックを GameManager 側に書き写さず、 ここに置いて
        /// <see cref="PickRandomItemId"/> と獲得時ボーナスを共用する ──
        /// 書き写すと抽選プールや取得時処理が静かに食い違う。</para></summary>
        public static void GrantObservatoryCopyBonus(GameLoop.RunState run)
        {
            if (run == null) return;
            var result = new ExecutionResult();

            string id = PickRandomItemId(ItemCategory.Passive, run);
            if (!string.IsNullOrEmpty(id))
            {
                ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(run, id);
                ApplyPassiveAcquisitionBonus(run, id, result);
            }
            run.weaponMaterials += 3;
            GameLoop.GoldIncome.Gain(run, 60, "観測所の写し");
            run.playerHP = run.playerMaxHP;

            if (UnityEngine.Debug.unityLogger.logEnabled) UnityEngine.Debug.Log($"[観測所] 写しの上乗せ: パッシブ{(string.IsNullOrEmpty(id) ? "なし" : ResolveLabel(id))}"
                                + " / 素材+3 / ゴールド+60 / 全回復");
        }

        /// <summary>イベントの品の抽選 (秘宝は持った・見た品を除く)。 0 層の支給の秘宝 (GameManager.OpenFarmSupply) も使う。</summary>
        internal static string PickRandomItemId(ItemCategory category, GameLoop.RunState run = null, List<string> alsoExclude = null, string axis = null)
        {
            var db = ItemDatabase.Instance;
            if (db == null) return null;
            var pool = db.GetItemsByCategory(category);
            if (pool == null || pool.Count == 0) return null;

            var filtered = pool.FindAll(ItemSystem.Shop.EventOnlyItemFilter.IsAllowed);
            // 軸の秘宝をNつから選ぶ (2026-11-20): その軸の品だけから引く
            if (axis != null) filtered = filtered.FindAll(it => it.axis == axis);
            if (filtered.Count == 0) return null;

            // パッシブはラン重複排除（消費は使い切る前提なので重複可）。枯渇時は元プール（重複許可）。
            if (category == ItemCategory.Passive && run?.ownedPassiveItems != null)
            {
                // 重複禁止（捨てた物・昇華済みも含む）: seen を主軸に owned/ascended も合流。
                var owned = new System.Collections.Generic.HashSet<string>(run.ownedPassiveItems);
                if (run.ascendedPassiveIds != null) owned.UnionWith(run.ascendedPassiveIds);
                if (run.seenPassiveItemIds != null) owned.UnionWith(run.seenPassiveItemIds);
                var dd = filtered.FindAll(it => !owned.Contains(it.internalName));
                if (dd.Count > 0) filtered = dd;
            }
            // 同じ提示に同じ品を並べない (パッシブアイテムをNつから選ぶ・2026-11-12)
            if (alsoExclude != null && alsoExclude.Count > 0)
            {
                var ex = filtered.FindAll(it => !alsoExclude.Contains(it.internalName));
                if (ex.Count > 0) filtered = ex;
            }

            // 秘宝: 出現の枠と 2 段階の軸均等の抽選 (軸か枠外に絞ってからレア度で引く・full-item-rework-spec §1-2)。 軸の指定がある時は、 その軸が枠に無ければ出さない
            var basePool = filtered;   // 呪物の賽の置き換えの LEGENDARY は軸で絞る前の並びから
            if (category == ItemCategory.Passive)
            {
                filtered = ItemSystem.AxisPool.Narrow(run ?? GameLoop.GameManager.Instance?.Run, filtered, "event.axis");
                if (filtered.Count == 0) return null;
            }

            var picked = ItemSystem.RarityWeightedPicker.Pick(filtered);
            if (picked == null || category != ItemCategory.Passive) return picked?.internalName;
            // 呪物の賽 (2026-11-25): GOLD 以下は LEGENDARY の出やすさの 2 倍で呪いの LEGENDARY に変わる
            return CombatSystem.DiePassives.MaybeCurse(run ?? GameLoop.GameManager.Instance?.Run, picked.internalName, basePool,
                ItemSystem.RarityWeightedPicker.LegendaryChance(basePool), "event", alsoExclude);
        }

        /// <summary>id から表示名を解決。DBに見つからなければ id をそのまま返す。</summary>
        private static string ResolveLabel(string id)
        {
            if (string.IsNullOrEmpty(id)) return "（不明）";
            var data = ItemDatabase.Instance?.GetItem(id);
            return data != null ? data.displayName : id;
        }

        /// <summary>名前付きパッシブアイテム獲得時の即時ボーナス。</summary>
        private static void ApplyPassiveAcquisitionBonus(GameLoop.RunState run, string itemId, ExecutionResult result)
        {
            if (run == null || string.IsNullOrEmpty(itemId)) return;
            switch (itemId)
            {
                case GameLoop.ConvictionSystem.IdResolve:
                {
                    int gain = GameLoop.GoldIncome.Gain(run, 1, "イベント(決意)");
                    result.log.Add($"決意の獲得ボーナス: +{gain}ゴールド");
                    break;
                }
                case GameLoop.ConvictionSystem.IdConviction:
                {
                    GameLoop.ConvictionSystem.OnFirstAcquired(run);
                    MetaProgression.Achievements.AchievementService.NoteConvictionChainDone();   // 実績〈根拠は要らない〉 (災厄の予兆で〈根拠のない確信〉を得た = 連鎖の 3 つ目)
                    result.log.Add("根拠のない確信が芽吹いた (確信段階1)。エリート撃破毎に成長する。");
                    break;
                }
            }
        }
    }
}
