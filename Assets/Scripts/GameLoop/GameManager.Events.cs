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
    /// <summary>GameManager: イベントマス・空虚の利・イベント戦闘。</summary>
    public partial class GameManager
    {
        /// <summary>〈さびれた観測所〉のイベント名。 EventDatabase の定義名と一致させる。
        /// 遭遇回数 (メタ・ラン跨ぎ) で初対面と再訪を切り替える。</summary>
        public const string ObservatoryEventName = "さびれた観測所";
        public const string ObservatoryRevisitEventName = "さびれた観測所・再訪";
        /// <summary>写しを持ち帰った次の再訪 **1 回だけ** 使われる版。</summary>
        public const string ObservatoryRevisitCopyEventName = "さびれた観測所・再訪・写し";
        /// <summary>一度出たランで再出現させないためのフラグ。</summary>
        public const string ObservatorySeenFlag = "観測所";
        /// <summary>イベントマス 1 回あたりの出現確率。 1 ラン 約13 マスで通算 1/38 になる値。
        /// **ここを触ると出現頻度が直に変わる。** 30〜50 ラン に 1 度が設計意図。</summary>
        public const float ObservatoryChance = 0.002f;

        /// <summary>安全弁で出した〈灰に埋もれた基地〉を閉じたら、 地図へ戻らずにボス戦へ入る (<see cref="ConfirmEventEncounter"/>)。</summary>
        private bool _bossAfterAshBase;

        /// <summary>[計測] 安全弁 (イベントマスを 1 つも踏まずに深さ 6 の終点に着き、 ボス戦の前に〈灰に埋もれた基地〉を出した) が働いた回数 (プロセス通算)。</summary>
        public static int AshBaseValveCount;

        /// <summary>終点 (ボス) の点を起動する。 深さ 6 (画面の第 4 層) で、 まだ〈灰に埋もれた基地〉が起きていなければ
        /// (イベントマスを 1 つも踏まずに着いた・安全弁)、 ボス戦の前にそれを出し、 閉じたらそのままボス戦へ入る。 イベントなしの測定では出さない。</summary>
        private void StartBossTileOrAshBase()
        {
            if (Run != null
                && MapSystem.FreeMove.AshBase.Forces(Run.Depth, SuppressEvents, AshBaseEvent.Seen(Run),
                                                     ConvictionSystem.HasResolveOrBetter(Run), ConvictionSystem.HasTruth(Run)))
            {
                AshBaseValveCount++;
                Log($"灰に埋もれた基地: イベントマスを踏まずに終点へ着いた ── ボス戦の前に出す (安全弁・通算 {AshBaseValveCount})");
                BeginEventEncounter(ashBaseValve: true);
                return;
            }
            StartBossTile();
        }

        private void BeginEventEncounter(bool ashBaseValve = false)
        {
            eventChoiceResolved = false;
            returnToMapAfterEventCombat = false;
            _bossAfterAshBase = ashBaseValve;

            var ee = EventEncounter.Instance;
            if (ee == null)
            {
                Debug.LogWarning("[GameManager] EventEncounter シングルトン未配置 — マップに戻る");
                if (ashBaseValve) { _bossAfterAshBase = false; StartBossTile(); return; }   // 終点ではボス戦へ (ソフトロックにしない)
                SetPhase(GamePhase.MapNavigation);
                return;
            }
            ee.TakePendingTurns();   // 前のイベントで進め損ねた分は持ち越さない
            ee.TakePendingNav();     // 航行の効果も同じ (戦闘になった選択肢など・2026-11-12)

            // 深さ 6 (画面の第 4 層) の〈灰に埋もれた基地〉(2026-11-13・GAME.md §4-2): この層で最初に踏んだイベントマスで、 通常の抽選の代わりに出す
            //   (点は決め打ちしない)。 2 つ目以降のイベントマスは下の抽選へ落ちる。 ashBaseValve = イベントマスを踏まずに終点へ着いた (安全弁・StartBossTileOrAshBase)。
            //   版 (はじめて / 灰燼の王を倒したことがある) はランの外の記録で選ぶ (AshBaseEvent.NameFor)。 BeginWith は EventDatabase.Pick を通らないため乱数列を消費しない。
            //   規則の正本は MapSystem.FreeMove.AshBase.Forces (検算 Tools/freemap_check と同じ式)。
            EventSystem.EventDefinition forced = null;
            if (Run != null
                && MapSystem.FreeMove.AshBase.Forces(Run.Depth, SuppressEvents, AshBaseEvent.Seen(Run),
                                                     ConvictionSystem.HasResolveOrBetter(Run), ConvictionSystem.HasTruth(Run)))
            {
                forced = EventSystem.EventDatabase.GetByName(AshBaseEvent.NameFor());
                if (forced == null) Debug.LogError($"[灰に埋もれた基地] 定義が無い: {AshBaseEvent.NameFor()} ── 通常のイベントへ落とす");
            }
            if (ashBaseValve && forced == null)
            {
                // 安全弁で呼んだのに出せない (定義欠け) ── ボス戦へそのまま進む (ソフトロックにしない)
                _bossAfterAshBase = false;
                StartBossTile();
                return;
            }

            // 〈さびれた観測所〉: 全イベント中これだけ超低確率。 30〜50 ラン に 1 度。
            //
            //   **プールの重みではなく専用の事前ロールで出す。** 重み方式だと
            //   出現率がプールの総数に依存し、イベントを足すたびに静かにずれる
            //   (Tier のパーセンタイル枠が「相対配分は品が増えると定義上押し出される」
            //    という理由で §24 で廃止されたのと同じ穴)。 絶対確率で持つ。
            //
            //   1 ラン のイベントマスは約 13 回。 1-(1-p)^13 = 1/38 となる p を置く。
            //   一度出たランでは二度と出ない (ownedFlags で自己抑止)。
            if (forced == null && Run != null
                && !Run.ownedFlags.Contains(ObservatorySeenFlag)
                && GameRng.Chance(ObservatoryChance, "event.observatory"))
            {
                bool revisit = ObservatoryState.IsRevisit;
                bool withCopy = revisit && ObservatoryState.CopyHeld;
                string want = !revisit ? ObservatoryEventName
                            : withCopy ? ObservatoryRevisitCopyEventName
                                       : ObservatoryRevisitEventName;
                forced = EventSystem.EventDatabase.GetByName(want);
                // 定義欠けはソフトロックの元なので順に落とす
                if (forced == null && withCopy)
                    forced = EventSystem.EventDatabase.GetByName(ObservatoryRevisitEventName);
                if (forced == null && revisit)
                    forced = EventSystem.EventDatabase.GetByName(ObservatoryEventName);
                if (forced != null)
                {
                    Run.ownedFlags.Add(ObservatorySeenFlag);
                    ObservatoryState.NoteMet();
                    MetaProgression.Achievements.AchievementService.NoteObservatoryMet();   // 実績〈星を数える人〉
                    if (withCopy)
                    {
                        // **選択肢ではなく上乗せ。** ラン跨ぎで持ち越した見返りなので、
                        //   どの択を選んでも入る (4つ目の択にすると通常択と排他になり、
                        //   パッシブが逆に 1 個減るという逆転が起きていた)。
                        EventSystem.EventEffectExecutor.GrantObservatoryCopyBonus(Run);
                        AddInstability(MapSystem.FreeMove.InstabilitySource.Relic, 1, "観測所の写しの上乗せ");   // 不安定化: 上乗せの秘宝 (2026-11-13)
                        ObservatoryState.ConsumeCopy();            // 次の再訪 1 回だけ
                    }
                }
            }

            bool ok = forced != null ? ee.BeginWith(Run, forced) : ee.Begin(Run);
            if (!ok || ee.Current == null)
            {
                // イベント0件/抽選失敗なら何もせずマップへ（ソフトロック防止）。 安全弁で呼んだ時はボス戦へ
                if (ashBaseValve) { _bossAfterAshBase = false; StartBossTile(); return; }
                SetPhase(GamePhase.MapNavigation);
                return;
            }
            // メタ: イベント発見トークン
            MetaProgression.MetaTokenEarner.OnEventEncountered();
            MetaProgression.Achievements.AchievementService.NoteEventSeen(ee.Current.name);   // 実績〈旅の目録〉
            SetPhase(GamePhase.EventEncounter);
        }

        /// <summary>イベントの選択肢 i を選ぶ（UI / デバッグから呼ぶ）。</summary>
        public void ResolveEventChoice(int index)
        {
            if (CurrentPhase != GamePhase.EventEncounter) return;
            var ee = EventEncounter.Instance;
            if (ee?.Current == null) return;
            if (eventChoiceResolved) return;
            // 払えないゴールドの選択肢は選べない (押されても何もしない・画面は暗く出す)
            if (!EventEncounter.IsChoiceSelectable(ee.Current, index, Run)) return;

            var result = ee.ResolveChoice(index);
            eventChoiceResolved = true;
            if (result == null) return;
            if (!result.triggerRandomEvent) MetaProgression.Achievements.AchievementService.NoteEventDone();   // 実績〈寄り道の常連〉 (別のイベントへの振り直しは数えない)

            // 非戦闘イベント・イベント戦闘突入前効果で HP <= 0 になったら即座に敗北終了（0 HP ゾンビ状態防止）
            if (Run != null && (result.playerDied || Run.playerHP <= 0))
            {
                if (Run.playerHP <= 0 && CombatSystem.DiePassives.TryGravestoneSurvive(Run))
                {
                    result.playerDied = false;
                }
                else
                {
                    string eventName = ee.Current?.name;
                    returnToMapAfterEventCombat = false;
                    _bossAfterAshBase = false;
                    ee.TakePendingTurns();
                    ee.TakePendingNav();
                    ee.PendingPostCombatEffects.Clear();
                    ee.Clear();
                    Log("イベントの代償により力尽きた");
                    EndRunAsGameOver(BuildEventDeathSummary(eventName));
                    return;
                }
            }

            // 〈灰に埋もれた基地・再訪〉の「手記の最後の頁を開く」で〈真理〉を立てるのは、 選択肢の効果「真理を得る」(EventEffectType.GainTruth・
            //   EventEffectExecutor) ── 選択肢の並びにも名前にも依存しない。

            // 戦闘トリガがあれば即時遷移（フレーバー表示は後回し）
            if (result.triggerEliteCombat)
            {
                returnToMapAfterEventCombat = true;
                StartEventCombat(elite: true);
                return;
            }
            if (result.triggerCombat)
            {
                returnToMapAfterEventCombat = true;
                StartEventCombat(elite: false);
                return;
            }

            // ランダムイベント発生: RandomEvent を含まないプールから1回だけ
            // 別イベントへ振り直す。振り直し先は RandomEvent を持たないため
            // 連鎖は構造的に発生しない。抽選失敗時は通常終了。
            if (result.triggerRandomEvent)
            {
                if (ee.Begin(Run, excludeRandomEvent: true) && ee.Current != null)
                {
                    eventChoiceResolved = false;  // 振り直し先を改めて解決させる
                    MetaProgression.Achievements.AchievementService.NoteEventSeen(ee.Current.name);   // 実績〈旅の目録〉
                }
                else
                    eventChoiceResolved = true;   // 該当なし → 通常終了
                return;
            }

            // 通常はフレーバー表示 → Space で完了
        }

        /// <summary>イベント完了（フレーバー読了） → マップへ戻る。</summary>
        public void ConfirmEventEncounter()
        {
            if (CurrentPhase != GamePhase.EventEncounter) return;
            // 通常は選択確定後のみ。ただし Current==null（抽選失敗/消失）の場合は
            // ソフトロック回避のため未確定でも強制的にマップへ戻す。
            bool curNull = EventEncounter.Instance == null || EventEncounter.Instance.Current == null;
            if (!eventChoiceResolved && !curNull) return;
            string eventName = EventEncounter.Instance?.Current?.name;
            EventEncounter.Instance?.Clear();
            if (Run != null && Run.playerHP <= 0 && !CombatSystem.DiePassives.TryGravestoneSurvive(Run))
            {
                _bossAfterAshBase = false;
                EventEncounter.Instance?.TakePendingTurns();
                EventEncounter.Instance?.TakePendingNav();
                EventEncounter.Instance?.PendingPostCombatEffects.Clear();
                EndRunAsGameOver(BuildEventDeathSummary(eventName));
                return;
            }
            if (_bossAfterAshBase)
            {
                // 安全弁で終点で出した〈灰に埋もれた基地〉: 地図へ戻らずにそのままボス戦 (この専用イベントはターンも航行の効果も持たない)
                _bossAfterAshBase = false;
                StartBossTile();
                return;
            }
            SetPhase(GamePhase.MapNavigation);
            PassEventTurns();
        }

        /// <summary>イベントの選択肢が使ったターン (効果「ターン+N」) を、 地図へ戻ってから進める (2026-11-11・issue #17)。
        ///
        /// <para>口は休憩の「多めに回復」と同じ <see cref="MapSystem.FreeMove.FreeMapSim.PassTurnsExternal"/>。 その間に追跡者・使い魔・
        /// 天候の前線が動き、 捕まれば追跡者の戦闘へ入る (<see cref="RunFreeMapOp"/> が処理する)。
        /// 航行マップの無い層・戦闘の途中では何もしない (使わなかった分は捨てる)。</para></summary>
        private void PassEventTurns()
        {
            var ee = EventEncounter.Instance;
            int n = ee != null ? ee.TakePendingTurns() : 0;
            var nav = ee != null ? ee.TakePendingNav() : null;
            // 航行の効果 → ターンの順 (2026-11-12)。 「ターン+1,追跡者を撒く」は撒いてから時間が過ぎる。
            //   航行の効果はどれも自分を動かさない (近道も「この後の移動をただにする」だけ) ので、 ここで点が起動することは無い。
            //   下の段の確認は地図の外へ出た時の守りだけ。
            if (nav != null)
                foreach (var e in nav)
                {
                    if (CurrentPhase != GamePhase.MapNavigation || FreeMap == null) break;
                    ApplyEventNav(e);
                }
            if (n <= 0 || CurrentPhase != GamePhase.MapNavigation || FreeMap == null) return;
            Log($"イベントで {n} ターンを使った");
            // 不安定化 (2026-11-13): イベントの「ターン+N」は +N (不安定化の時計の時だけ・休憩の「多めに回復」は 0)。 地図の知らせ・ログは RunFreeMapOp が出す
            RunFreeMapOp(s => s.InstabilityMode ? s.PassEventTurns(n) : s.PassTurnsExternal(n));
        }

        /// <summary>イベントの航行の効果を 1 つ適用する (2026-11-12・docs/GAME.md §17)。 中身は <see cref="MapSystem.FreeMove.FreeMapSim"/> の汎用の動詞で、
        /// 着いた点の起動・捕まった時の戦闘は他の操作と同じ <see cref="RunFreeMapOp"/> が処理する。 航行マップの無い層では呼ばれない。</summary>
        private void ApplyEventNav(EventSystem.EventEffect e)
        {
            switch (e.type)
            {
                case EventSystem.EventEffectType.RevealMap:
                    RunFreeMapOp(s => { int k = s.RevealAround(e.amount, false); Log($"イベント: 周り {e.amount} 歩の点が分かった（新しく {k} 点）"); return MapSystem.FreeMove.FreeMapEvent.None; });
                    break;
                case EventSystem.EventEffectType.RevealEncounters:
                    RunFreeMapOp(s => { s.RevealAround(e.amount, true); Log($"イベント: 周り {e.amount} 歩の戦闘の相手が分かった"); return MapSystem.FreeMove.FreeMapEvent.None; });
                    break;
                case EventSystem.EventEffectType.RevealSupplies:
                {
                    var pts = new List<int>();
                    var map = MapManager.Instance?.CurrentMap;
                    if (map != null)
                        foreach (var node in map.GetAllNodes())
                            if (node != null && node.index >= 0 && (node.type == TileType.Shop || node.type == TileType.Rest)) pts.Add(node.index);
                    RunFreeMapOp(s => { s.RevealPoints(pts); Log($"イベント: この層の店と休憩の場所が分かった（{pts.Count} か所）"); return MapSystem.FreeMove.FreeMapEvent.None; });
                    break;
                }
                case EventSystem.EventEffectType.ShakeOffPursuer:
                    RunFreeMapOp(s => s.ShakeOff());
                    break;
                case EventSystem.EventEffectType.PushPursuer:
                    RunFreeMapOp(s => s.PushFoe(e.amount));
                    break;
                case EventSystem.EventEffectType.PullPursuer:
                    RunFreeMapOp(s => s.PullFoe(e.amount));
                    break;
                case EventSystem.EventEffectType.Shortcut:
                    RunFreeMapOp(s =>
                    {
                        s.GrantFreeMoves(e.amount);
                        Log($"イベント: 時限バフ「近道」+{e.amount}（残り {s.FreeMovesLeft} 回・移動の物資とターンを使わない・待つには効かない・層を出ると消える）");
                        return MapSystem.FreeMove.FreeMapEvent.None;
                    });
                    break;
                case EventSystem.EventEffectType.ShiftFront:
                    RunFreeMapOp(s => s.ShiftFront(e.amount));
                    break;
            }
        }

        // =====================================================================
        //  選べる品 (イベント「パッシブアイテムをNつから選ぶ」・2026-11-12)
        // =====================================================================

        /// <summary>選ぶのを預かっているイベントの品の提示 (人が遊んでいる時だけ)。 地図へ戻ると選択画面が出る (Game2DPhaseScreens)。 先頭から順に選ぶ。</summary>
        public readonly List<List<string>> PendingEventPassiveOffers = new List<List<string>>();

        /// <summary>品の提示を受ける (イベント・支給の秘宝・縄張りの宝・交換マス・宝箱)。 BOT (GameHooks.ChooseOfferedPassive・無ければ開幕パッシブの口) はこの場で選び、 選んだ品の id を返す。
        /// 選んだ添字が負なら見送り換金 (<see cref="ItemSystem.AxisPool.TakeSkip"/>・full-item-rework-spec §1-3) で "" を返す。
        /// 人が遊んでいる時は選択画面へ預けて null を返す (1 択でも見送れるので預ける・提示の抽選は呼ぶ側で済んでいるので、 乱数の消費は BOT と同じ)。</summary>
        public string OfferPassiveChoice(List<string> cands)
        {
            if (Run == null || cands == null || cands.Count == 0) return null;
            var chooser = GameHooks.ChooseOfferedPassive ?? GameHooks.ChooseStartingPassive;
            if (chooser == null && !GameHooks.BotDriving && !Application.isBatchMode)
            {
                PendingEventPassiveOffers.Add(new List<string>(cands));
                return null;
            }
            int pick = chooser?.Invoke(cands) ?? 0;
            if (pick < 0) { ItemSystem.AxisPool.TakeSkip(Run, cands, ItemSystem.Helpers.PassiveSourceAudit.CurrentSource(Run)); return ""; }
            string id = cands[Math.Min(pick, cands.Count - 1)];
            ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(Run, id);
            Log($"イベント: 秘宝「{id}」を {cands.Count} つから選んで獲得");
            return id;
        }

        /// <summary>預かっているイベントの品の提示の先頭から 1 つ選んで所持する (選択画面から呼ぶ)。 pick が負 = 見送る (見送り換金)。</summary>
        public void ResolveEventPassiveOffer(int pick)
        {
            if (Run == null || PendingEventPassiveOffers.Count == 0) return;
            var cands = PendingEventPassiveOffers[0];
            PendingEventPassiveOffers.RemoveAt(0);
            if (cands == null || cands.Count == 0) return;
            if (pick < 0) { ItemSystem.AxisPool.TakeSkip(Run, cands, "提示"); return; }
            string id = cands[Math.Max(0, Math.Min(pick, cands.Count - 1))];
            ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(Run, id);
            Log($"イベント: 秘宝「{id}」を選んで獲得");
        }

        // =====================================================================
        //  条件・賽の交換 (イベント「条件[種別]:効果」「賽を提示して交換」・2026-11-20)
        // =====================================================================

        /// <summary>装備中の武器の家系 (items.json の family)。 武器が無い・家系の無い武器なら null。 イベントの条件「武器[家系]」が読む。</summary>
        public static string WeaponFamilyOf(RunState run)
        {
            if (run == null || string.IsNullOrEmpty(run.equippedWeaponId)) return null;
            var d = ItemDatabase.Instance?.GetItem(run.equippedWeaponId);
            return string.IsNullOrEmpty(d?.family) ? null : d.family;
        }

        /// <summary>軸の秘宝の数 (偏重)。 イベントの条件「偏重[軸,N]」と「軸の秘宝をNつから選ぶ」が読む。</summary>
        public static int AxisCountOf(RunState run, string axis) => ItemSystem.PassiveSkills.AxisRules.Count(run, axis);

        /// <summary>選ぶのを預かっている賽の提示 (人が遊んでいる時だけ)。 地図へ戻ると選択画面が出る (Game2DPhaseScreens)。 先頭から順に選ぶ。</summary>
        public readonly List<List<string>> PendingEventDiceOffers = new List<List<string>>();

        /// <summary>賽の提示を受ける。 BOT (GameHooks.ChooseOfferedDie・負 = 替えない・無ければ替えない) はこの場で決め、 替えた賽の id (替えなければ "") を返す。
        /// 人が遊んでいる時は選択画面へ預けて null を返す (提示の抽選は呼ぶ側で済んでいるので、 乱数の消費は BOT と同じ)。</summary>
        public string OfferDieSwap(List<string> cands)
        {
            if (Run == null || cands == null || cands.Count == 0) return "";
            var chooser = GameHooks.ChooseOfferedDie;
            if (chooser == null && !GameHooks.BotDriving && !Application.isBatchMode)
            {
                PendingEventDiceOffers.Add(new List<string>(cands));
                return null;
            }
            int pick = chooser?.Invoke(cands) ?? -1;
            if (pick < 0 || pick >= cands.Count) return "";
            EquippedDie.Equip(Run, cands[pick]);
            Log($"イベント: 賽を〈{EquippedDie.Label(cands[pick])}〉に替えた");
            return cands[pick];
        }

        /// <summary>預かっている賽の提示の先頭を閉じる (選択画面から呼ぶ)。 pick が負 = やめる (今の賽のまま)。</summary>
        public void ResolveEventDiceOffer(int pick)
        {
            if (Run == null || PendingEventDiceOffers.Count == 0) return;
            var cands = PendingEventDiceOffers[0];
            PendingEventDiceOffers.RemoveAt(0);
            if (cands == null || pick < 0 || pick >= cands.Count) { Log("イベント: 賽は替えなかった"); return; }
            Log($"イベント: 賽を〈{EquippedDie.Label(EquippedDie.IdOf(Run))}〉から〈{EquippedDie.Label(cands[pick])}〉に替えた");
            EquippedDie.Equip(Run, cands[pick]);
        }

        /// <summary>イベントから戦闘を開始する。</summary>
        private void StartEventCombat(bool elite)
        {
            CurrentEnemy = FloorManager.PickEnemy(Run.Depth);
            if (CurrentEnemy == null)
            {
                Debug.LogError("[GameManager] イベント戦闘の敵選出失敗");
                SetPhase(GamePhase.MapNavigation);
                return;
            }
            OnEnemyEncountered?.Invoke(CurrentEnemy);
            Log($"イベント戦闘: {CurrentEnemy.displayName} (elite={elite})");

            StartCombatWithPlayerStats(CurrentEnemy);
        }
    }
}
