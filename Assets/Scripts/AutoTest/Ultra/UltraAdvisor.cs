using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace AutoTest
{
    /// <summary>
    /// デバッグ表示: 人が遊んでいる時に「Ultra ならどれを選ぶか」を本体の助言の口 (<see cref="GameHooks.AdviseChoice"/>) へ返す。
    /// 対象は秘宝の提示 (見送りを含む)・挑戦カード・交換マスで差し出す秘宝。
    ///
    /// <para><b>BOT と同じ答えにする作り。</b> 動かない AutoRunner (非アクティブの GameObject に付ける = Awake が走らず、 BOT の口は立たない) を 1 つ持ち、
    /// 測定の腕と同じ書式の設定を流し込み (<see cref="ParallelSweep.RankMarginWorkerConfig.Apply"/>)、 買いの序列と重みを BOT のラン開始時と同じ値にする
    /// (<see cref="AutoRunner.ApplyAdviceConfig"/>)。 選ぶ関数は BOT が使う物をそのまま呼ぶ (<see cref="BotHooks"/>)。</para>
    ///
    /// <para>触るのは BOT の判断の入力 (AutoTest の static) だけ。 ゲームの数値・メタ進行・乱数 (GameRng) には触らず、 学習のファイルも書かない。
    /// BOT がランを動かしている間・バッチ実行では何も返さない。</para>
    /// </summary>
    public static class UltraAdvisor
    {
        /// <summary>設定の上書き (PlayerPrefs の文字列・「名前=値;名前=値」・名前は AutoRunner のフィールド = 測定の腕と同じ)。 空 = AutoRunner の既定値 + Ultra。</summary>
        public const string ConfigPrefKey = "Debug.UltraAdviceConfig";
        /// <summary>表示の入・切を覚えておく PlayerPrefs (0 / 1)。</summary>
        public const string OnPrefKey = "Debug.UltraAdvice";

        private static AutoRunner _runner;
        private static int _diff = -1;
        private static string _cfg;
        private static bool _ok;
        private static EventSystem.EventDefinition _evFor;
        private static int _evPick, _navPick;
        private static string _navKey;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _runner = null; _diff = -1; _cfg = null; _ok = false; _evFor = null; _navKey = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Application.isBatchMode || (!Application.isEditor && !Debug.isDebugBuild))
            {
                GameHooks.AdviseChoice = null;
                GameHooks.AdviceOn = false;
                return;
            }
            GameHooks.AdviseChoice = Advise;
            GameHooks.AdviceOn = PlayerPrefs.GetInt(OnPrefKey, 0) != 0;
#else
            GameHooks.AdviseChoice = null;
            GameHooks.AdviceOn = false;
#endif
        }

        /// <summary>今の設定が読めているか (重みが無い・Ultra でない設定なら false)。 画面の確認用。</summary>
        public static string Describe()
            => _runner == null ? "未準備" : (_ok ? "Ultra[" + UltraMacroPolicy.LoadedResourceName + "] 難易度 " + _diff + " / 学習 " + LearnedPriorityProvider.LastLoadedSummary : "使えない (重みが無い・Ultra でない)");

        private static bool Prepare()
        {
            var st = MetaProgression.MetaProgressManager.Instance?.State;
            // BOT のラン開始 (AutoRunner.Step) と同じ読み方
            int diff = st != null && !RunSpec.NoMeta ? Mathf.Clamp(st.challengeDifficulty, 0, MetaProgression.ChallengeCards.MaxDifficulty) : 0;
            string cfg = PlayerPrefs.GetString(ConfigPrefKey, "");
            if (_runner != null && diff == _diff && cfg == _cfg) return _ok;
            bool cfgChanged = cfg != _cfg;
            // 失敗・例外時に古い _ok=true が残らないよう先に確定させ、同一不正設定で GameObject を毎フレーム再生成するのも防ぐ
            _diff = diff; _cfg = cfg; _ok = false;
            if (_runner != null && cfgChanged) { Object.Destroy(_runner.gameObject); _runner = null; }
            if (_runner == null)
            {
                var go = new GameObject("[UltraAdvisor]");
                go.SetActive(false);      // 非アクティブ = Awake も Start も走らない (BotHooks.Install を呼ばせない)
                go.hideFlags = HideFlags.HideInHierarchy;
                _runner = go.AddComponent<AutoRunner>();
                _runner.autoStart = false;
                _runner.wiringSkill = AutoRunner.WiringSkill.Ultra;
                var keys = new List<string>(); var vals = new List<string>();
                foreach (var kv in cfg.Split(';'))
                {
                    int eq = kv.IndexOf('=');
                    if (eq > 0) { keys.Add(kv.Substring(0, eq).Trim()); vals.Add(kv.Substring(eq + 1).Trim()); }
                }
                ParallelSweep.RankMarginWorkerConfig.Apply(_runner, keys.ToArray(), vals.ToArray());
            }
            _ok = _runner.ApplyAdviceConfig(diff);
            Debug.Log("[UltraAdvisor] " + Describe());
            return _ok;
        }

        private static int Advise(string kind, IReadOnlyList<string> offers)
        {
#if !(UNITY_EDITOR || DEVELOPMENT_BUILD)
            return GameHooks.NoAdvice;
#else
            if (!Application.isEditor && !Debug.isDebugBuild) return GameHooks.NoAdvice;
            var gm = GameManager.Instance;
            if (GameHooks.BotDriving || gm?.Run == null) return GameHooks.NoAdvice;
            bool was = UltraMacroPolicy.Active;
            var samplerSnap = UltraSkillSampler.DisableTemporarily();
            try
            {
                if (!Prepare()) return GameHooks.NoAdvice;
                UltraMacroPolicy.Active = true;      // BOT のラン中と同じ (IsUltraMacroActive)。 呼んだ後に戻す
                switch (kind)
                {
                    case GameHooks.AdviceRest: return _runner.AdviseRest(gm);
                    case GameHooks.AdviceShop: return _runner.AdviseShop(gm);
                    case GameHooks.AdviceNav:
                    {
                        var sim = MapSystem.MapManager.Instance != null ? MapSystem.MapManager.Instance.Sim : null; var run = gm.Run;
                        if (sim == null) return GameHooks.NoAdvice;
                        string key = sim.Layout.GetHashCode() + ":" + sim.Version + ":" + sim.Me + ":" + sim.Turn + ":" + run.provision + ":" + run.playerHP + ":" + run.coins + ":" + (run.ownedConsumables != null ? run.ownedConsumables.Count : 0);
                        if (key != _navKey) { _navKey = key; _navPick = _runner.AdviseNav(gm); Debug.Log("[UltraAdvisor] nav " + key + " → " + _navPick); }      // 後で BOT と突き合わせるための記録      // 地図は毎コマ描く。 同じ盤面では 1 回だけ問う (BOT の層の記憶が進むので)
                        return _navPick;
                    }
                    case GameHooks.AdviceGateBlood: return _runner.AdviseGate(gm, 1);
                    case GameHooks.AdviceGateRelic: return _runner.AdviseGate(gm, 2);
                    case GameHooks.AdviceGateTransfer: return _runner.AdviseGate(gm, 3);
                    case GameHooks.AdviceEvent:
                    {
                        var ev = EventSystem.EventEncounter.Instance != null ? EventSystem.EventEncounter.Instance.Current : null;
                        if (!ReferenceEquals(ev, _evFor)) { _evFor = ev; _evPick = _runner.AdviseEvent(ev, gm.Run); }      // 乱数を引くので、 同じイベントの間は答えを変えない
                        return _evPick;
                    }
                }
                if (offers == null || offers.Count == 0) return GameHooks.NoAdvice;
                switch (kind)
                {
                    case GameHooks.AdviceTerminal: return _runner.AdviseTerminal(offers);
                    case GameHooks.AdviceOffer: return BotHooks.ChooseOrSkip(offers);
                    case GameHooks.AdviceChallenge: return _runner.challengeCardPickByAxis ? BotHooks.ChooseChallengeByAxis(offers) : 0;
                    case GameHooks.AdviceTrade: return BotHooks.ChooseLowestBuyScore(offers);
                    default: return GameHooks.NoAdvice;
                }
            }
            catch (System.Exception e) { Debug.LogWarning("[UltraAdvisor] " + kind + " の答えを出せなかった: " + e); return GameHooks.NoAdvice; }      // 画面の組み立てを止めない
            finally { UltraMacroPolicy.Active = was; UltraSkillSampler.Restore(in samplerSnap); }
#endif
        }
    }
}
