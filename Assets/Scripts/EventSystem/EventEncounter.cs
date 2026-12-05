using System;
using System.Collections.Generic;
using UnityEngine;
using GameLoop;
using MapSystem;

namespace EventSystem
{
    /// <summary>
    /// 1回のイベントエンカウンタを管理するシングルトン。
    /// GameManager がイベントマス到達時に Begin() を呼び、UI が ResolveChoice(i) を呼ぶ。
    /// </summary>
    public class EventEncounter : MonoBehaviour
    {
        private static EventEncounter _instance;
        private static bool _shuttingDown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { _shuttingDown = false; _instance = null; }

        public static EventEncounter Instance
        {
            get
            {
                if (_shuttingDown) return null;
                if (_instance == null)
                {
                    var go = new GameObject("EventEncounter");
                    _instance = go.AddComponent<EventEncounter>();
                    DontDestroyOnLoad(go);
                }
                return _instance;
            }
        }

        void OnApplicationQuit() { _shuttingDown = true; }

        public EventDefinition Current { get; private set; }
        public string LastPostFlavor { get; private set; }
        public EventEffectExecutor.ExecutionResult LastResult { get; private set; }

        public event Action<EventDefinition> OnEventStarted;
        public event Action<EventChoice, EventEffectExecutor.ExecutionResult> OnEventResolved;

        /// <summary>戦闘勝利後に再適用するべき効果。GameManager が戦闘終了時に呼び出す。</summary>
        public List<EventEffect> PendingPostCombatEffects { get; private set; } = new List<EventEffect>();

        void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _shuttingDown = false;
            _instance = this;
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        /// <summary>イベントを抽選して開始する。失敗時は false を返す。</summary>
        /// <param name="excludeRandomEvent">
        /// RandomEvent による振り直し時 true。RandomEvent を含むイベントを
        /// 抽選プールから除外し、連鎖を構造的に防ぐ。
        /// </param>
        public bool Begin(RunState run, bool excludeRandomEvent = false)
        {
            if (run == null) return false;
            return BeginWith(run, EventDatabase.Pick(run, excludeRandomEvent));
        }

        /// <summary>**抽選せず、指定したイベントを開始する**。 召喚専用イベント用。
        /// 開始後の流れ (選択肢解決 / フレーバー / マップ復帰) は抽選経路と完全に同じ。</summary>
        public bool BeginWith(RunState run, EventDefinition ev)
        {
            if (run == null) return false;
            if (ev == null)
            {
                Debug.LogWarning("[EventEncounter] 該当イベントなし");
                Current = null;
                return false;
            }

            Current = ev;
            LastPostFlavor = null;
            LastResult = null;
            OnEventStarted?.Invoke(ev);
            if (Debug.unityLogger.logEnabled) Debug.Log($"[EventEncounter] 開始: {ev.name} (id={ev.id})");
            return true;
        }

        /// <summary>選択肢を確定して効果を適用。戻り値は実行結果。</summary>
        public EventEffectExecutor.ExecutionResult ResolveChoice(int index)
        {
            if (Current == null) return null;
            if (index < 0 || index >= Current.choices.Count) return null;

            var choice = Current.choices[index];
            var run = GameManager.Instance?.Run;
            if (!IsChoiceSelectable(Current, index, run)) return null;   // 払えないゴールド

            // 行動台帳: 効果の**種別を解釈せず**、 実行前後の差分で「代償を払ったか」を決める。
            //   EventEffectType は増えるので、 型で分類すると新しい効果が追加されるたびに
            //   ここが取り残される。 GOLD と HP の減少という結果だけを見る。
            int chGold = run != null ? run.coins : 0;
            int chHp   = run != null ? run.playerHP : 0;
            int chProv = run != null ? run.provision : 0;
            int chMat  = run != null ? run.weaponMaterials : 0;

            var execResult = EventEffectExecutor.Execute(choice.effects, run);

            if (run != null)
            {
                // 物資と時間も代償に数える (2026-11-11・ターンを使う選択肢)。 素材も (2026-11-12・素材を払う選択肢)
                bool paid = run.coins < chGold || run.playerHP < chHp || run.provision < chProv || run.weaponMaterials < chMat
                         || execResult.turnsToPass > 0;
                bool empty = choice.effects == null || choice.effects.Count == 0;
                string code = empty  ? RunChronicle.EventRefuse
                            : paid   ? RunChronicle.EventPrice
                                     : RunChronicle.EventTake;
                // 記録の文を分岐ごとに分けた選択肢だけ、 引いた分岐も残す (分けていない選択肢の行は今までと 1 字も変えない
                //   ── 戦記はワーカー照合の digest に畳まれるので)
                RunChronicle.Event(run, code, Current.id, index, choice.DigestSplitByBranch ? execResult.pickedBranch : -1);
            }

            // 一度のみイベントの記録
            if (Current.condition.onceOnly && run != null)
                run.seenOnceEvents.Add(Current.id);

            LastPostFlavor = choice.PostFlavorFor(execResult.pickedBranch);   // 確率分岐は引いた分岐の文 (2026-11-12)
            LastResult = execResult;
            PendingTurns += execResult.turnsToPass;   // ランダムなイベントへ振り直した時は両方の分を積む
            PendingNav.AddRange(execResult.navEffects);   // 航行の効果も同じく地図へ戻った時に (2026-11-12)

            // 戦闘勝利後の効果を保存
            PendingPostCombatEffects = new List<EventEffect>(execResult.postCombatEffects);

            // 不安定化 (2026-11-13・GAME.md §5-12): 秘宝 +3 ずつ・ほかの得だけなら +1。 結果の行に「不安定 +N（累計 M）」を足してから画面へ流す
            GameManager.Instance?.SettleEventInstability(execResult, postCombat: false);
            OnEventResolved?.Invoke(choice, execResult);
            if (Debug.unityLogger.logEnabled) Debug.Log($"[EventEncounter] 選択: {choice.text} → 効果{choice.effects.Count}個適用");
            return execResult;
        }

        /// <summary>戦闘勝利後の効果を適用してクリアする（GameManager から呼ぶ）。</summary>
        public void ApplyPostCombatEffects()
        {
            if (PendingPostCombatEffects == null || PendingPostCombatEffects.Count == 0) return;

            var run = GameManager.Instance?.Run;

            // postCombat フラグを外して通常実行
            var clones = new List<EventEffect>();
            foreach (var e in PendingPostCombatEffects)
                clones.Add(new EventEffect { type = e.type, param = e.param, amount = e.amount, branches = e.branches, branchWeights = e.branchWeights });

            var post = EventEffectExecutor.Execute(clones, run);
            GameManager.Instance?.SettleEventInstability(post, postCombat: true);   // 不安定化: 勝利後の得 (同じイベントで +1 は重ねない)
            PendingPostCombatEffects.Clear();
            Debug.Log("[EventEncounter] 戦闘後効果適用");
        }

        public void Clear()
        {
            Current = null;
            LastPostFlavor = null;
            LastResult = null;
        }

        // =====================================================================
        //  ターンを使う選択肢 (2026-11-11・issue #17)
        // =====================================================================

        /// <summary>選んだ選択肢が使うターンのうち、 まだ進めていない分。 GameManager がイベントを閉じて
        /// 地図へ戻った時に <see cref="TakePendingTurns"/> で取り出して進める。</summary>
        public int PendingTurns { get; private set; }

        /// <summary>まだ進めていないターンを取り出して 0 に戻す。</summary>
        public int TakePendingTurns() { int n = PendingTurns; PendingTurns = 0; return n; }

        /// <summary>選んだ選択肢の航行の効果 (地図を明かす・追跡者を撒く・近道・前線 …) のうち、 まだ適用していない分 (2026-11-12)。
        /// ターンと同じく、 GameManager がイベントを閉じて地図へ戻った時に <see cref="TakePendingNav"/> で取り出して適用する。</summary>
        public List<EventEffect> PendingNav { get; } = new List<EventEffect>();

        /// <summary>まだ適用していない航行の効果を取り出して空にする。</summary>
        public List<EventEffect> TakePendingNav() { var l = new List<EventEffect>(PendingNav); PendingNav.Clear(); return l; }

        /// <summary>選択肢 index を選べるか。 **全部が選べない時は全部を選べる扱いにする** (詰み防止)。</summary>
        public static bool IsChoiceSelectable(EventDefinition ev, int index, RunState run) => EventChoice.Selectable(ev?.choices, index, run);

        /// <summary>いま追跡者・猟犬・使い魔に捕捉されているなら「最短で何ターンで捕まるか」(こちらが留まった場合)。
        /// 捕捉されていない・航行マップの外なら <see cref="MapSystem.FreeMove.CatchEta.None"/>。
        /// 表示 (#72) と BOT が同じ値を読む。</summary>
        public static MapSystem.FreeMove.CatchEta CatchEtaNow()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (QaCatchEta >= 0) return new MapSystem.FreeMove.CatchEta { turns = QaCatchEta, who = 0 };
#endif
            var sim = GameManager.Instance != null ? GameManager.Instance.FreeMap : null;
            return sim != null ? sim.Eta() : MapSystem.FreeMove.CatchEta.None;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[実機の確認用・2026-11-16] 0 以上だと、 捕捉されていて N ターンで捕まる見込みとみなす (イベントの画面の警告の色と説明の確認・
        /// <c>UI.Game2D.Battle.QaBattle.ShowEvent</c> が立てる)。 -1 = 本物の見込み。 BOT も同じ値を読むので、 確認の外では立てない。</summary>
        public static int QaCatchEta = -1;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void QaReset() => QaCatchEta = -1;
#endif

        /// <summary>N ターンをその場で使うと捕まるか (今の捕捉の見込みで判定。 巡回中の追跡者が偶然通りかかる分は含まない)。</summary>
        public static bool WouldBeCaught(int turns)
        {
            if (turns <= 0) return false;
            var eta = CatchEtaNow();
            return eta.Valid && eta.turns <= turns;
        }

        /// <summary>嵐の中で N ターンを過ごすことで受ける待機ダメージ (Batch B)。 嵐の外・航行マップなしなら 0。</summary>
        public static int StormWaitDamageNow(int turns)
        {
            if (turns <= 0) return 0;
            var sim = GameManager.Instance != null ? GameManager.Instance.FreeMap : null;
            if (sim == null || !sim.StormMode || !sim.InStorm(sim.Me)) return 0;
            return MapSystem.FreeMove.FreeMapParams.StormHpAt(sim.Floor) * turns;
        }

        /// <summary>選択肢が嵐の待機ダメージで致死圏 (最悪 HP ≦ 待機ダメージ) になるか。</summary>
        public static bool IsStormWaitLethal(EventChoice choice, RunState run)
        {
            if (choice == null || run == null) return false;
            int dmg = StormWaitDamageNow(choice.TurnCost);
            return dmg > 0 && choice.EstimateWorstHpAfter(run.playerHP, run.playerMaxHP) <= dmg;
        }

        /// <summary>選択肢の「代償」の短い説明 (イベントの画面の選択肢の下に出す)。 何も無ければ null。
        /// 得るものは書かない (見出しの文が語る)。 書くのは選べない理由 (必ず) と、 見せる代償 (2026-11-16・作者の決定「自分から差し出す物は見せる・
        /// ハプニングは見せない」・<see cref="EventEffectRoles.IsShownCost"/>)。 組み立ては <see cref="EventChoice.CostText"/>。</summary>
        /// <remarks>2026-11-16〜 イベントの画面はこの文を使わない (札 <see cref="EventChoice.CostChips"/> と箱の下の説明 <see cref="DescribeNote"/>)。
        /// 文の作り (<see cref="EventChoice.CostText"/>) は検算 Tools/event_branch_check が読む。</remarks>
        public static string DescribeCost(EventChoice choice, RunState run)
        {
            if (choice == null) return null;
            string why = choice.UnavailableReason(run);   // 払えないゴールド・素材・差し出せる品が無い・鍛えられない (2026-11-12)
            return choice.CostText(why, EtaTurnsForChoice(choice));
        }

        /// <summary>イベントの画面で、 選んでいる箱の下に出す説明 (2026-11-16)。 選べない理由 (暗くした箱だけ) と捕捉中の見込み・嵐の待機ダメージ警告 (ターンを使う選択肢だけ)。
        /// 何も無ければ null (画面は説明の板ごと出さない)。 文は <see cref="EventChoice.NoteText"/>。</summary>
        public static string DescribeNote(EventDefinition ev, int index, RunState run)
        {
            if (ev?.choices == null || index < 0 || index >= ev.choices.Count || ev.choices[index] == null) return null;
            var c = ev.choices[index];
            string why = IsChoiceSelectable(ev, index, run) ? null : c.UnavailableReason(run);
            int stormDmg = StormWaitDamageNow(c.TurnCost);
            bool stormLethal = stormDmg > 0 && run != null && c.EstimateWorstHpAfter(run.playerHP, run.playerMaxHP) <= stormDmg;
            return c.NoteText(why, EtaTurnsForChoice(c), stormDmg, stormLethal);
        }

        private static int EtaTurnsForChoice(EventChoice choice)
        {
            if (choice.TurnCost <= 0) return -1;
            var eta = CatchEtaNow();
            return eta.Valid ? eta.turns : -1;
        }
    }
}
