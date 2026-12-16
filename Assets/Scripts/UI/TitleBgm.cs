using UnityEngine;

namespace UI
{
    /// <summary>
    /// タイトルの BGM 再生。 Day / Night の 2 モードを保持し、
    /// SetMode でクリップを切り替えてループ再生する。 切替は短いクロスフェード（2 AudioSource）。
    ///
    /// 連動:
    ///   ・<see cref="TitleDayNight"/> から SetMode(Day/Night) 呼び出し
    ///   ・旧スキルツリーの画面用の SkillTree モード (skill_tree.wav) は 2026-11-13 に画面ごと削除 (#132)
    ///
    /// 付け先: タイトル常駐の任意 GameObject。 既存の <c>clip</c> フィールドは Day BGM として継続利用。
    ///
    /// <para><b>タイトルの間だけ鳴る</b> (#314・2026-11-15 / 頭出し改定 2026-12-16): GameManager のフェーズがタイトル以外になったら <see cref="phaseFade"/> 秒で消えて停止し、
    /// タイトルへ戻ったら曲頭 (0 秒) からフェードインで再生し直す。 タイトル以外の場面の曲は <see cref="UI.Game2D.Game2DBgm"/>。</para>
    /// <para><b>音量は設定の BGM の音量だけ</b> (#315・2026-11-15): 独自の消音 (PlayerPrefs の TitleBgm.Muted・シーンの isMuted・ホットキー) は廃止した。
    /// 消したい時は設定の BGM の音量を下げる (<see cref="GameSettings.Bgm01"/>)。</para>
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    public class TitleBgm : MonoBehaviour
    {
        public enum BgmMode { Day, Night }

        [Header("クリップ")]
        [Tooltip("Day BGM（既存の title_bgm.wav）。 既存 Inspector 設定を温存するため名前は clip のまま。")]
        public AudioClip clip;
        [Tooltip("Night BGM（title_night.wav）")]
        public AudioClip nightClip;

        [Header("ボリューム / フェード")]
        [Range(0f, 1f)] public float volume = 0.36f;
        [Tooltip("最初の再生時のフェードイン秒数。 0 で即時。")]
        [Range(0f, 5f)] public float fadeIn = 0.5f;
        [Tooltip("モード切替時のクロスフェード秒数。 0 で即時切替。")]
        [Range(0f, 5f)] public float crossfade = 0.8f;
        [Tooltip("シーン切替で破棄せず継続再生する")]
        public bool dontDestroyOnLoad = false;

        [Header("立体音響")]
        [Tooltip("ON で 3D 音源（カメラ移動で左右の耳に振れる）／OFF で 2D。")]
        public bool spatial = false;
        [Tooltip("音源位置として使う Transform。 未指定なら このGameObject の位置を使う。 LCD 中央に置いた空 GO を割り当てるのが推奨。")]
        public Transform sourcePoint;
        [Tooltip("3D 音源の減衰開始距離。 これより近いと最大音量。")]
        public float minDistance = 1f;
        [Tooltip("3D 音源の減衰終了距離。 これより遠いと最小音量。 タイトル LCD では大きめ(50)推奨。")]
        public float maxDistance = 50f;

        [Header("起動時のモード")]
        public BgmMode startMode = BgmMode.Day;

        [Header("タイトル以外の場面")]
        [Tooltip("タイトル以外のフェーズになった時 (ランが始まった等) に消えていく秒数。 タイトルへ戻った時も同じ秒数で戻る。")]
        [Range(0.05f, 5f)] public float phaseFade = 1.0f;

        [Header("ギャラリー閲覧時の減衰 (#309)")]
        [Tooltip("ギャラリーの「本」（断章・後日談）閲覧中の音量倍率。")]
        [Range(0f, 1f)] public float galleryBooksDuck = 0.35f;
        [Tooltip("ギャラリー閲覧時の音量ダッキング・復帰のフェード秒数。")]
        [Range(0.05f, 3f)] public float duckFade = 0.6f;

        /// <summary>実際に鳴らす音量 = Inspector の <see cref="volume"/> × 設定の BGM の音量 (<see cref="GameSettings"/>・2026-11-11) × タイトルの間か (#314) × ギャラリー減衰 (#309)。
        /// メインの音量は AudioListener 側で掛かる。</summary>
        private float Vol => volume * GameSettings.Bgm01 * _phaseK * _duckK;

        /// <summary>タイトルの間 = 1 / それ以外 = 0 へ <see cref="phaseFade"/> 秒で動く。 0 になったら停止する。</summary>
        private float _phaseK = 1f;
        private bool _phaseStopped;
        private bool _wasInTitle = true;
        /// <summary>ギャラリーの「本」閲覧中 = <see cref="galleryBooksDuck"/> / それ以外 = 1 へ <see cref="duckFade"/> 秒で動く (#309)。</summary>
        private float _duckK = 1f;

        /// <summary>非タイトルフェーズからタイトルへ復帰した瞬間に曲頭から再再生すべきかを判定する（EditMode テスト共有の純粋関数）。</summary>
        public static bool ShouldRestartOnTitleReturn(bool wasInTitle, bool nowInTitle, bool phaseStopped)
            => nowInTitle && (!wasInTitle || phaseStopped);

        /// <summary>ギャラリー閲覧時の音量ダッキング係数を 1 ステップ進める (#309・EditMode テスト共有の純粋関数)。</summary>
        public static float StepDuck(float current, bool ducking, float duckMul, float fadeSec, float dt)
        {
            float target = ducking ? Mathf.Clamp01(duckMul) : 1f;
            float speed = fadeSec > 0.001f ? 1f / fadeSec : 1000f;
            return Mathf.MoveTowards(current, target, speed * Mathf.Max(0f, dt));
        }

        /// <summary>タイトルの曲を鳴らす場面か: GameManager が無い (タイトルのシーンだけの時) か、 フェーズがタイトル。</summary>
        private static bool TitlePhase
        {
            get { var gm = GameLoop.GameManager.Instance; return gm == null || gm.CurrentPhase == GameLoop.GameManager.GamePhase.Title; }
        }

        public BgmMode CurrentMode { get; private set; } = BgmMode.Day;
        public BgmMode PreviousMode { get; private set; } = BgmMode.Day;

        private AudioSource _srcA, _srcB; // クロスフェード用 2ch（A=現行 / B=新規）
        private float _fadeT;             // 初回フェードイン用
        private float _xfT;               // クロスフェード進捗（0..crossfade）
        private bool _xfActive;

        private void Awake()
        {
            _srcA = GetComponent<AudioSource>();
            _srcB = gameObject.AddComponent<AudioSource>();
            var grp = Game2D.Game2DAudioBus.BgmGroup;
            foreach (var s in new[] { _srcA, _srcB })
            {
                s.playOnAwake = false;
                s.loop = true;
                if (grp != null) s.outputAudioMixerGroup = grp;
            }
            ApplySpatialSettings();
            if (dontDestroyOnLoad) DontDestroyOnLoad(gameObject);

            // 全クリップを事前にロードしておく（モード切替時の初回 Play で固まらないように）
            foreach (var pc in new[] { clip, nightClip })
            {
                if (pc == null) continue;
                if (pc.loadState == AudioDataLoadState.Unloaded) pc.LoadAudioData();
            }

            // タイトルが夜モードならその BGM で始める（TitleDayNight が後で SetMode してもクロスフェードで切替不要になる）
            var dn = FindObjectOfType<TitleDayNight>();
            BgmMode initialMode = startMode;
            if (dn != null && dn.mode == TitleDayNight.Mode.Night) initialMode = BgmMode.Night;
            CurrentMode = initialMode;
            PreviousMode = initialMode;
            var c = ResolveClip(initialMode);
            if (c != null)
            {
                _srcA.clip = c;
                _srcA.volume = (fadeIn > 0f) ? 0f : Vol;
                _srcA.Play();
            }
        }

        private void ApplySpatialSettings()
        {
            foreach (var s in new[] { _srcA, _srcB })
            {
                if (s == null) continue;
                s.spatialBlend = spatial ? 1f : 0f;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.minDistance = minDistance;
                s.maxDistance = maxDistance;
                s.dopplerLevel = 0f;
            }
        }

        private AudioClip ResolveClip(BgmMode m)
        {
            switch (m)
            {
                case BgmMode.Day: return clip;
                case BgmMode.Night: return nightClip;
            }
            return null;
        }

        /// <summary>BGM のモードを切替（クロスフェード）。 同モードなら何もしない。</summary>
        public void SetMode(BgmMode m)
        {
            if (m == CurrentMode && _srcA != null && _srcA.isPlaying) return;
            PreviousMode = CurrentMode;
            CurrentMode = m;
            var next = ResolveClip(m);
            if (_srcA == null || _srcB == null) return;
            if (_phaseStopped || !TitlePhase) return; // タイトル外で停止中なら復帰時に CurrentMode の曲を頭から鳴らす

            // クロスフェード無し or 現行が無音なら即切替
            if (crossfade <= 0.001f || !_srcA.isPlaying)
            {
                _srcA.Stop();
                _srcA.clip = next;
                _srcA.volume = Vol;
                if (next != null) _srcA.Play();
                _xfActive = false;
                return;
            }

            // クロスフェード: B に新クリップを乗せて Play、 A→0 / B→volume へ補間
            _srcB.clip = next;
            _srcB.volume = 0f;
            if (next != null) _srcB.Play();
            _xfT = 0f;
            _xfActive = true;
        }

        private void OnDisable()
        {
            if (_srcA != null && _srcA.isPlaying) _srcA.Stop();
            if (_srcB != null && _srcB.isPlaying) _srcB.Stop();
        }

        // Inspector で値を変えた瞬間に Play 中へ反映。
        private void OnValidate()
        {
            if (_srcA == null) _srcA = GetComponent<AudioSource>();
            ApplySpatialSettings();
            if (_srcA != null && !(fadeIn > 0f && _fadeT < fadeIn) && !_xfActive) _srcA.volume = Application.isPlaying ? Vol : volume;      // 編集中は設定 (PlayerPrefs) を読まない
        }

        private void Update()
        {
            if (_srcA == null) return;

            // タイトル以外の場面ではフェードアウトして停止し、タイトルへ戻ったら曲頭 (0 秒) からフェードインし直す
            bool inTitle = TitlePhase;
            _duckK = StepDuck(_duckK, Game2D.Game2DGalleryScreen.IsReadingBooks, galleryBooksDuck, duckFade, Time.unscaledDeltaTime);

            if (ShouldRestartOnTitleReturn(_wasInTitle, inTitle, _phaseStopped))
            {
                _wasInTitle = true;
                _phaseStopped = false;
                _xfActive = false;
                _phaseK = 0f;
                _srcA.Stop();
                if (_srcB != null) _srcB.Stop();
                var c = ResolveClip(CurrentMode);
                _srcA.clip = c;
                _srcA.time = 0f;
                _srcA.volume = 0f;
                if (c != null) _srcA.Play();
            }
            else
            {
                _wasInTitle = inTitle;
            }

            _phaseK = Mathf.MoveTowards(_phaseK, inTitle ? 1f : 0f, Time.unscaledDeltaTime / Mathf.Max(0.05f, phaseFade));
            if (!inTitle && _phaseK <= 0f && !_phaseStopped)
            {
                _srcA.Stop();
                if (_srcB != null) _srcB.Stop();
                _xfActive = false;
                _phaseStopped = true;
            }
            if (_phaseStopped) return;

            // 音源位置を sourcePoint に追従
            if (sourcePoint != null && transform.position != sourcePoint.position)
                transform.position = sourcePoint.position;

            // クロスフェード進行
            if (_xfActive)
            {
                _xfT += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(_xfT / Mathf.Max(0.0001f, crossfade));
                _srcA.volume = Mathf.Lerp(Vol, 0f, t);
                _srcB.volume = Mathf.Lerp(0f, Vol, t);
                if (t >= 1f)
                {
                    _srcA.Stop();
                    // A と B を入れ替え（次回切替で A を現行扱いに）
                    var tmp = _srcA; _srcA = _srcB; _srcB = tmp;
                    _xfActive = false;
                }
                return;
            }

            // 初回フェードイン（Game2DBoot 待機等で AudioListener.pause 中はタイマーを進めない）
            if (AudioListener.pause)
            {
                if (fadeIn > 0f && _fadeT < fadeIn) _srcA.volume = 0f;
                return;
            }
            if (_srcA.isPlaying && fadeIn > 0f && _fadeT < fadeIn)
            {
                _fadeT += Time.unscaledDeltaTime;
                _srcA.volume = Mathf.Lerp(0f, Vol, Mathf.Clamp01(_fadeT / fadeIn));
            }
            else if (_srcA.isPlaying && Mathf.Abs(_srcA.volume - Vol) > 0.001f)
            {
                _srcA.volume = Vol;
            }
        }
    }
}
