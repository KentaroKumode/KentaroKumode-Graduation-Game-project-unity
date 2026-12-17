using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// Game2D の効果音 (2026-10-24)。 音は earshot の音のバンクから作った WAV (Assets/Resources/Game2D/Sfx/) で、 名前で鳴らす。
    /// 音の対応: ui_hover / ui_click / ui_confirm / ui_open / ui_close / ui_tab / gui_in / gui_out /
    /// dice_1〜3 (ダイスの転がり) / wire / decide / swing / hit / crit / enemy_hit / block / enemy_appear / battle_start / victory / defeat。
    /// 鳴らす所は 2D の 1 つの AudioSource。 少し遅らせて鳴らす (<see cref="PlayDelayed"/>) 場合は <see cref="Game2DSfxHost"/> が時刻を見て鳴らす。
    /// </summary>
    public static class Game2DSfx
    {
        /// <summary>全体の音量 (0〜1・GameSettings.Se01 と同期)。</summary>
        public static float Volume = 0.7f;

        /// <summary>SE バスの基準ヘッドルーム倍率。BGM (BaseVolume=0.36 / -24.9 LUFS 帯) に対し Phase 1 T4/T5 を +5〜+8 dB へ収めつつ 2 音重複のハードクリップを防止する。</summary>
        public const float BaseVolume = 0.64f;

        /// <summary>
        /// クリップ単位の補正倍率。
        /// Phase 1 (37 音)・Phase 2A (52 音) は原則 1.0（二重減衰している ui_hover のみ軽微補正）、
        /// Phase 2B 置換待ちのレガシー音は旧マスタリング (-22〜-31 dB) との 8 dB 断絶を埋める暫定トリムを一元管理する。
        /// Phase 2 で専用 WAV へ差し替えた項目はここから削除する（2026-12-18: Phase 2A D3 sup_* 5 音を削除）。
        /// </summary>
        private static readonly Dictionary<string, float> ClipGains = new Dictionary<string, float>
        {
            // Phase 1 二重減衰補正 (60+ 箇所で 0.6〜0.7 倍呼び出しされる ui_hover を BGM 上で明瞭に保つ)
            { "ui_hover",           1.35f },
            // レガシー音 (Phase 2B 置換待ち・事前承認済音の音量整合トリム)
            { "enemy_appear",       1.80f },
            { "flare_launch",       1.75f },
            { "floor_up",           1.55f },
            { "recon",              1.55f },
            { "step",               1.70f },
            { "lost",               1.65f },
            { "caught",             1.75f },
            { "familiar",           1.85f },
            { "lure_hit",           1.70f },
            { "coin_few_1",         1.60f },
            { "coin_few_2",         1.60f },
            { "coin_pour_1",        1.60f },
            { "coin_pour_2",        1.60f },
            { "coin_pour_3",        1.60f },
            { "pot_open",           1.65f },
            { "pot_close",          1.65f },
            { "gui_in",             1.65f },
            { "gui_out",            1.65f },
            { "count_tick",         1.50f },
            { "ui_cancel",          2.20f },
            { "node_hover",         2.20f },
            { "wx_sand",            1.40f },
            { "wx_hail",            2.20f },
        };

        /// <summary>クリップ単位の補正倍率を返す（未登録は 1.0）。</summary>
        public static float ClipGainOf(string name)
            => !string.IsNullOrEmpty(name) && ClipGains.TryGetValue(name, out float g) ? g : 1f;

        private static void NoteBgmDuckForClip(string name)
        {
            if (name == "victory") Game2DBgm.Duck(0.22f, holdSec: 2.0f, attackSec: 0.06f, releaseSec: 0.9f);
            else if (name == "defeat") Game2DBgm.Duck(0.12f, holdSec: 2.1f, attackSec: 0.05f, releaseSec: 1.0f);
        }

        /// <summary>名前を組み立てて鳴らす音の頭 (dice_1〜3・wx_霧など・coin_few_1/2)。 <b>音の名前を文字列で書かない呼び方を足したら、 ここに頭を足す</b>。
        /// Tools/sfx_real_apply.py はコードに "名前" が無い wav を消すが、 この表の頭で始まる音は残す (表はこの 1 か所・道具がこの行を読む・#326)。</summary>
        public static readonly string[] ComposedPrefixes = { "dice_", "wx_", "coin_few_" };
        private static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        private static readonly HashSet<string> MissingClips = new HashSet<string>();
        private static readonly Dictionary<string, float> Last = new Dictionary<string, float>();
        private static Game2DSfxHost _host;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Clips.Clear();
            MissingClips.Clear();
            Last.Clear();
            _host = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot() { Ensure(); }

        private static AudioClip Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Clips.TryGetValue(name, out var c) && c != null) return c;
            if (MissingClips.Contains(name)) return null;
            c = Resources.Load<AudioClip>("Game2D/Sfx/" + name);
            if (c != null) Clips[name] = c;
            else MissingClips.Add(name);
            return c;
        }

        /// <summary>Resources/Game2D/Sfx/ に <paramref name="name"/> の WAV が配置されているか。</summary>
        public static bool HasClip(string name) => !string.IsNullOrEmpty(name) && Get(name) != null;

        private static bool Ensure()
        {
            if (_host != null) return true;
            if (!Application.isPlaying) return false;
            // 前の Play の係が残っていれば使い直す (HideAndDontSave はエディタで Play を抜けても消えないことがある・2026-11-15)
            foreach (var h in Resources.FindObjectsOfTypeAll<Game2DSfxHost>()) if (h != null && h.isActiveAndEnabled) { _host = h; return true; }
            var go = new GameObject("Game2DSfx") { hideFlags = HideFlags.HideInHierarchy };
            Object.DontDestroyOnLoad(go);
            _host = go.AddComponent<Game2DSfxHost>();
            return true;
        }

        /// <summary>すぐ鳴らす。 同じ音は 30ms 以内に重ねない (ホバーの連打など)。 pitch は再生速度 (1 = そのまま)。</summary>
        public static void Play(string name, float vol = 1f, float pitch = 1f)
        {
            if (!Ensure()) return;
            float now = Time.unscaledTime;
            if (Last.TryGetValue(name, out var l) && now - l < 0.03f) return;
            Last[name] = now;
            var c = Get(name); if (c == null) return;
            NoteBgmDuckForClip(name);
            _host.Shot(c, vol * BaseVolume * Volume * ClipGainOf(name), pitch);
        }

        /// <summary><paramref name="primary"/> の有無に応じて実際に鳴らすクリップ・音量・ピッチを解決する（純関数・EditMode テスト検証用）。</summary>
        public static bool ResolveFallback(
            string primary, string fallback, bool primaryAvailable,
            float vol, float pitch, float fallbackVol, float fallbackPitch,
            out string chosen, out float outVol, out float outPitch)
        {
            if (primaryAvailable && !string.IsNullOrEmpty(primary))
            {
                chosen = primary;
                outVol = vol;
                outPitch = pitch;
                return true;
            }
            if (!string.IsNullOrEmpty(fallback))
            {
                chosen = fallback;
                outVol = fallbackVol >= 0f ? fallbackVol : vol;
                outPitch = fallbackPitch > 0f ? fallbackPitch : pitch;
                return true;
            }
            chosen = null;
            outVol = 0f;
            outPitch = 1f;
            return false;
        }

        /// <summary>専用クリップ <paramref name="primary"/> が存在すればそれを、無ければ <paramref name="fallback"/> を鳴らす。
        /// 30ms 重複抑止は実際に再生されるクリップ名単位で適用する。</summary>
        public static void PlayOrFallback(string primary, string fallback, float vol = 1f, float pitch = 1f, float fallbackVol = -1f, float fallbackPitch = -1f)
        {
            if (!Ensure()) return;
            bool hasPrimary = !string.IsNullOrEmpty(primary) && Get(primary) != null;
            if (!ResolveFallback(primary, fallback, hasPrimary, vol, pitch, fallbackVol, fallbackPitch, out string clip, out float v, out float p))
                return;
            Play(clip, v, p);
        }

        /// <summary><paramref name="sec"/> 秒あとに <paramref name="primary"/>（無ければ <paramref name="fallback"/>）を鳴らす。</summary>
        public static void PlayDelayedOrFallback(string primary, string fallback, float sec, float vol = 1f, float pitch = 1f, float fallbackVol = -1f, float fallbackPitch = -1f)
        {
            if (!Ensure()) return;
            bool hasPrimary = !string.IsNullOrEmpty(primary) && Get(primary) != null;
            if (!ResolveFallback(primary, fallback, hasPrimary, vol, pitch, fallbackVol, fallbackPitch, out string clip, out float v, out float p))
                return;
            PlayDelayed(clip, sec, v, p);
        }

        /// <summary>できない操作の音 (#324・2026-11-15)。 押せない・足りない・使えない、 の時に 1 つの音で知らせる (選ぶ音 ui_click と分ける)。
        /// 音 (ui_error・筐体の部品なので Tools/sfx_analog.py の実物寄りの音) がまだ無ければ、 ui_click を低く鳴らす。</summary>
        public static void Error()
        {
            // 押した時に先に鳴った選ぶ音 (窓のボタンは成否を見る前に ui_confirm / ui_click を鳴らす) を止めて、 失敗の音だけにする (2026-11-15)
            if (_host != null) { _host.Cut(Get("ui_confirm")); _host.Cut(Get("ui_click")); }
            Last.Remove("ui_click");
            if (Get("ui_error") != null) Play("ui_error");
            else Play("ui_click", 0.9f, 0.7f);
        }

        // ── ループの音 (#316・2026-11-15): 嵐の中にいる間などの環境音。 名前ごとに 1 本。 まだ使う所は無い ──
        /// <summary>name をループで鳴らす (鳴っていれば音量だけ合わせる)。 fade 秒で立ち上がる。 音が無ければ何もしない。</summary>
        public static void Loop(string name, float vol = 1f, float fade = 0.5f)
        {
            if (!Ensure()) return;
            var c = Get(name); if (c == null) return;
            _host.LoopOn(name, c, vol, fade);
        }

        /// <summary>ループを fade 秒で止める (鳴っていなければ何もしない)。</summary>
        public static void StopLoop(string name, float fade = 0.5f) { if (_host != null) _host.LoopOff(name, fade); }

        /// <summary>全部のループを止める (場面が変わった時など)。</summary>
        public static void StopAllLoops(float fade = 0.5f) { if (_host != null) _host.LoopOffAll(fade); }

        /// <summary>sec 秒あとに鳴らす。</summary>
        public static void PlayDelayed(string name, float sec, float vol = 1f, float pitch = 1f)
        {
            if (!Ensure()) return;
            var c = Get(name); if (c == null) return;
            _host.Later(c, sec, vol * BaseVolume * Volume * ClipGainOf(name), pitch, name);
        }

        /// <summary>
        /// 武器の命中音 (fam = 武器の系統 / kind = 命中の種類)。 剣・短剣 = 斬る音 (通常 = hit_slash / 会心の最後 = hit_crit)、 斧 = 叩きつける音 (hit_axe / crit_axe)、 盾 = 金属板を叩く音 (hit_shield / crit_shield)。
        /// 剣・短剣の会心は、 斬撃痕 (cut) が出るたびに通常の命中音を鳴らし、 最後の会心の演出 (chop / finish) で hit_crit を鳴らす。
        /// </summary>
        public static void Hit(string fam, string kind, bool crit, float pitch = 1f)
        {
            string name;
            switch (fam)
            {
                case GameLoop.ItemIds.FamilyAxe: name = crit ? "crit_axe" : "hit_axe"; break;
                case GameLoop.ItemIds.FamilyShield: name = crit ? "crit_shield" : "hit_shield"; break;
                default: name = crit && (kind == "chop" || kind == "finish" || kind == "dragon") ? "hit_crit" : "hit_slash"; break;      // 剣・短剣・竜閃
            }
            Play(name, 1f, pitch * Random.Range(0.97f, 1.03f));
        }

        /// <summary>連撃を 1 回の武器アニメに集約した際、 決めコマの着弾から少し遅らせて 2 撃目以降の命中音を鳴らす (乱数を引かない)。</summary>
        public static void HitDelayed(string fam, string kind, bool crit, float delaySec, float pitch = 1f, float vol = 1f)
        {
            string name;
            switch (fam)
            {
                case GameLoop.ItemIds.FamilyAxe: name = crit ? "crit_axe" : "hit_axe"; break;
                case GameLoop.ItemIds.FamilyShield: name = crit ? "crit_shield" : "hit_shield"; break;
                default: name = crit && (kind == "chop" || kind == "finish" || kind == "dragon") ? "hit_crit" : "hit_slash"; break;
            }
            PlayDelayed(name, delaySec, vol, pitch);
        }

        /// <summary>
        /// GOLD が増えたときのコインの音の段階 (増加量): 1〜5 = 数枚 (coin_few_1・2 のどちらか) / 6〜20 = 降り注ぐ音 1 秒 (coin_pour_1) / 21〜30 = 2 秒 (coin_pour_2) / 31 以上 = 3 秒 (coin_pour_3)。
        /// コイン 1 枚だけの音は使わない (2026-10-25)。
        /// </summary>
        public const int Pour1From = 6, Pour2From = 21, Pour3From = 31;

        /// <summary>GOLD が増えたときのコインの音を、 増加量に応じて 1 回鳴らす。</summary>
        public static void Reward(int delta)
        {
            if (delta <= 0) return;
            if (delta >= Pour3From) Play("coin_pour_3");
            else if (delta >= Pour2From) Play("coin_pour_2");
            else if (delta >= Pour1From) Play("coin_pour_1");
            else Play("coin_few_" + Random.Range(1, 3), 1f, Random.Range(0.97f, 1.03f));
        }

        /// <summary>所持金が増えた音 (<see cref="Reward"/> と同じ段階・鳴らすのは航行の計器の所持金 <see cref="Game2DNavExtras.NoteGold"/> だけ)。</summary>
        public static void DiceCoin(int delta) { Reward(delta); }

        /// <summary>消耗品・〈シュヴァリエのレイピア〉使用時の専用クリップ＋フォールバックを品目系統から解決する（Phase 2 SFX 分離・純関数）。</summary>
        public static void ResolveConsumableSfx(string itemId, out string primary, out string fallback, out float vol, out float pitch, out float fallbackPitch)
        {
            if (itemId == GameLoop.ItemIds.ChevalierRapier)
            {
                primary = "hit_shield"; fallback = null; vol = 0.65f; pitch = 1.15f; fallbackPitch = 1.15f; return;
            }
            string fam = GameLoop.ItemIds.ConsFamilyOf(itemId);
            if (fam == GameLoop.ItemIds.ConsHealFamily)
            {
                primary = "consumable_heal"; fallback = "ui_confirm"; vol = 0.9f; pitch = 1.0f; fallbackPitch = 1.14f; return;
            }
            if (fam == GameLoop.ItemIds.ConsShieldFamily)
            {
                primary = "shield_gain"; fallback = "block"; vol = 0.75f; pitch = 1.0f; fallbackPitch = 1.08f; return;
            }
            primary = "consumable_use"; fallback = "ui_confirm"; vol = 0.85f; pitch = 1.0f; fallbackPitch = 0.94f;
        }

        /// <summary>消耗品・〈シュヴァリエのレイピア〉使用時の実効効果音を品目系統から解決する（#199・純関数）。専用 WAV 未配置時はフォールバックを返す。</summary>
        public static void ResolveConsumableSfx(string itemId, out string clip, out float vol, out float pitch)
        {
            ResolveConsumableSfx(itemId, out string primary, out string fallback, out float v, out float p, out float fbPitch);
            bool hasPrimary = !string.IsNullOrEmpty(primary) && Get(primary) != null;
            ResolveFallback(primary, fallback, hasPrimary, v, p, -1f, fbPitch, out clip, out vol, out pitch);
        }

        /// <summary>消耗品・レイピア使用音を鳴らす（#199・Phase 2 専用クリップ＋フォールバック対応）。</summary>
        public static void PlayConsumable(string itemId)
        {
            ResolveConsumableSfx(itemId, out string primary, out string fallback, out float vol, out float pitch, out float fbPitch);
            PlayOrFallback(primary, fallback, vol, pitch, -1f, fbPitch);
        }

        /// <summary>敵・ボスの通常攻撃振りかぶり／モーション SE を敵 ID と技シート名から解決する（Phase 2A E1 #183・純関数）。</summary>
        public static string ResolveEnemySwingSfx(string enemyId, string moveSheet)
        {
            if (moveSheet == "move-king-attack") return "boss_king_attack";
            if (moveSheet == "move-chev-thrust") return "boss_chev_thrust";
            if (string.IsNullOrEmpty(enemyId)) return "enemy_swing_blade";
            string baseId = enemyId.EndsWith("_elite") ? enemyId.Substring(0, enemyId.Length - "_elite".Length) : enemyId;
            if (baseId == GameLoop.BossIds.Layer6Ash) return "boss_king_attack";
            if (baseId == GameLoop.BossIds.Layer5Hidden) return "boss_chev_thrust";
            if (GameLoop.BossIds.IsVesca(baseId)) return "boss_vesca_strike";
            switch (baseId)
            {
                case GameLoop.BossIds.Layer1Goblin:
                case GameLoop.BossIds.Layer3Goblin:
                case GameLoop.BossIds.Layer3Marsh:
                case GameLoop.BossIds.Layer3Mirror:
                case GameLoop.BossIds.Layer5Judgment:
                case GameLoop.BossIds.TutorialBoss:
                case GameLoop.BossIds.FarmBoss:
                    return "boss_mid_attack";
                case "wraith":
                case "demon":
                case "elder_vampire":
                case "13th_death":
                case "harpy":
                    return "enemy_swing_arcane";
                case "wolf":
                case "tut_wolf_snow":
                case "minotaur":
                case "orc":
                case "golem":
                case "slime":
                case "chimera":
                case "carapace_crawler":
                case "stone_eater":
                case "greatshield_sentry":
                    return "enemy_swing_beast";
                default:
                    return "enemy_swing_blade";
            }
        }

        /// <summary>ボスの固有技シート（<c>PlayMove</c> 経路）に対応する SE を解決する（Phase 2A E1 #183・純関数）。対象外は null。</summary>
        public static string ResolveBossMoveSfx(string moveSheet)
        {
            switch (moveSheet)
            {
                case "move-judge-flame": return "boss_judge_flame";
                case "move-relic-strike": return "boss_vesca_strike";
                case "move-relic-hex": return "boss_vesca_hex";
                default: return null;
            }
        }

        /// <summary>ダイスが転がる音 (3 つの音をランダムに、 間をあけて数回)。</summary>
        public static void DiceRoll(int n = 5, float span = 0.55f, float vol = 1f)
        {
            for (int i = 0; i < n; i++)
                PlayDelayed("dice_" + Random.Range(1, 4), span * i / Mathf.Max(1, n) + Random.Range(0f, 0.03f), vol * Random.Range(0.6f, 1f), Random.Range(0.9f, 1.15f));
        }

        /// <summary>
        /// 2 層以降への降下ロード中の落ち着いた足音 SE の再生パラメータを算出する（純粋関数・EditMode テスト検証用）。
        /// BOT 駆動・バッチモード・SE 音量 0 以下・範囲外インデックス時は false（無音）。
        /// </summary>
        public static bool ComputeDescentStepParams(
            int stepIndex, int totalSteps, float se01, bool botDriving, bool isBatchMode,
            out float volume, out float pitch)
        {
            volume = 0f;
            pitch = 1f;
            if (botDriving || isBatchMode || se01 <= 0f || totalSteps <= 0 || stepIndex < 0 || stepIndex >= totalSteps)
                return false;
            float t = totalSteps > 1 ? (float)stepIndex / (totalSteps - 1) : 0f;
            // 深層へ降りていく落ち着いた歩幅: 控えめな音量 (0.48→0.36) × GameSettings.Se01、低めの左右交互ピッチ (0.82 / 0.78)
            volume = Mathf.Clamp01(Mathf.Lerp(0.48f, 0.36f, t) * Mathf.Clamp01(se01));
            pitch = (stepIndex % 2 == 0) ? 0.82f : 0.78f;
            return volume > 0f;
        }

        /// <summary>2 層以降への降下ロード中に鳴らす落ち着いた足音 1 歩（step.wav）。BOT・バッチ時は無音、GameSettings.Se01 を即時反映。</summary>
        public static void PlayDescentStep(int stepIndex, int totalSteps = 5)
        {
            if (!ComputeDescentStepParams(stepIndex, totalSteps, GameSettings.Se01, GameLoop.GameHooks.BotDriving, Application.isBatchMode, out float vol, out float pitch))
                return;
            if (!Ensure()) return;
            var c = Get("step");
            if (c == null) return;
            _host.Shot(c, vol * BaseVolume * ClipGainOf("step"), pitch);
        }
    }
}
