using System;
using System.Globalization;
using GameLoop;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 中断ラン再開確認画面 ── 3 色ヴィンテージ「再潜航届 ＋ ちぎれた黒半券」 (480×270 液晶ネイティブ描画)。
    /// <see cref="Game2DTicketSelectScreen"/> と同一のデザイン言語（厳密 3 色・1px 紙輪郭＋2×2px 内部密度統一）で
    /// クリーム台帳（再潜航届）に進行中ランのちぎれた黒半券を重ね置きする。
    ///
    /// <para>「検印して再開」時は 2 枚の繋ぎ目を跨ぐ 50/50 割印（再潜）を直接打刻（クリーム側=黒インク／黒半券側=反転クリーム）→
    /// 再潜航届が左へ退場し、割印の右半分を帯びた黒半券の上へ高所から 3D ダイスを投げ入れて奥へ転がし、
    /// 半券が下方向へ舞って 4×4 Bayer で消滅した後、そのままの角度・角速度で保存層の <see cref="Game2DLoadingScreen"/> へ無中断で引き継ぐ。</para>
    /// </summary>
    public sealed class Game2DResumeScreen : MonoBehaviour
    {
        public const int W = Game2DLayout.Width, H = Game2DLayout.Height;
        private const float QuadDepth = 5f;
        private const float EnterFadeSec = 0.22f;

        // ── 2 書類の寸法＆段差配置 (+22px 縦段差・重なり開始は台帳ローカル x=244) ──
        private const int LogW = 278, LogH = 160;
        private const int StubW = 88, StubH = 152;
        private const int LogX = 66, LogY = 40;
        private const int StubX = 310, StubY = 62;
        private const int SealSize = 56;
        private const int SealCx = 310, SealCy = 144;
        private const int SealX0 = SealCx - SealSize / 2; // 282 (左半分 282..310 = 台帳、右半分 310..338 = 黒半券)
        private const int SealY0 = SealCy - SealSize / 2; // 116

        // ── 3D 半券滑走路 & ダイス演出定数 (Game2DTicketSelectScreen と完全共有規格) ──
        private const float FovStub = 290f;
        private const float HyStub = StubH * 0.5f; // 76f
        private const float RunwayCy = 176f;
        private const float RunwayZ = 205f;
        private const float RunwayRx = -0.94f;
        private const float DieWorldR = 16.5f;
        private const float StubStartCx = StubX + StubW * 0.5f; // 354f
        private const float StubStartCy = StubY + StubH * 0.5f; // 138f

        // 遷移タイムライン (秒・ハンコ落下オブジェクト無し、直接割印打刻＋シェイク → 書類分離 → ダイス降下)
        private const float TShakeEnd = 0.09f;
        private const float TSealEnd  = 0.30f; // 0.30s: 割印インパクト＋余韻
        private const float TBeat1End = 0.71f; // 0.41s: 書類左退場＆検印済み半券滑走路着地
        private const float TImpact   = 0.88f; // 0.17s: 高所投げ入れ落下 → 着地
        private const float TStubFade = 1.00f; // 着地直後〜転がり中盤で Bayer 開始
        private const float TStubDrop = 1.09f; // 転がり中盤で半券が下方向へ舞い開始
        private const float TStubGone = 1.47f; // 半券完全消滅
        private const float TBeat2End = 1.37f; // ダイス奥縁通過→単独降下へ
        private const float THandoff  = 2.71f; // 1.34s の単独降下を経て保存層ロードへ無中断引き継ぎ

        // 厳密 3 色パレット (+ ロード引き継ぎ直前 0.30s のダイス色馴染ませ目標)
        private static readonly Color32
            Ink       = new Color32( 16,  14,  12, 255),
            DarkCream = new Color32(120, 107,  84, 255),
            Cream     = new Color32(232, 222, 198, 255),
            LoadFaint = new Color32( 56,  52,  46, 255),
            LoadMid   = new Color32(124, 115, 100, 255),
            LoadBone  = new Color32(206, 196, 174, 255);

        private const byte IdxInk = 0, IdxDark = 1, IdxCream = 2;

        private static readonly float[] Bayer4 =
        {
             0f/16f,  8f/16f,  2f/16f, 10f/16f,
            12f/16f,  4f/16f, 14f/16f,  6f/16f,
             3f/16f, 11f/16f,  1f/16f,  9f/16f,
            15f/16f,  7f/16f, 13f/16f,  5f/16f,
        };

        // ── 公開状態 (Game2DGalleryScreen / Game2DTicketSelectScreen と同一規約) ──
        private static Game2DResumeScreen _inst;
        private static bool _shown;
        private static int _endFrame = -1;

        /// <summary>再開確認画面 (または割印〜降下演出) を表示中か。</summary>
        public static bool Showing => _shown && _inst != null;
        /// <summary>表示中、または閉じた同一フレームは true (Esc 設定窓誤爆・タイトル誤クリック抑止)。</summary>
        public static bool Blocking => Showing || _endFrame == Time.frameCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (_inst != null) { SpriteButton.UnlockInput(_inst); Game2DModal.UnlockScreenInput(_inst); }
            _inst = null; _shown = false; _endFrame = -1;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            if (FindObjectOfType<Game2DResumeScreen>() != null) return;
            var mv = FindObjectOfType<Game2DMapView>(); if (mv == null) return;
            mv.gameObject.AddComponent<Game2DResumeScreen>();
        }

        // ── 内部状態 ──
        private enum Mode { Off, Confirm, ConfirmVoid, Plunge, Error }
        private Mode _mode = Mode.Off;
        private MeshRenderer _quad;
        private Texture2D _tex;
        private Color32[] _out;
        private MaterialPropertyBlock _mpb;
        private Game2DMapView _mv;

        private RunSave.Data _data;
        private Action _startNew;
        private string _errorMsg;
        private int _bakedCharGap = int.MinValue;
        private float _fadeT, _idleT;
        private int _focusBtn;  // 0=検印して再開, 1=破棄して新規発行 (ConfirmVoid 時は 0=破棄する, 1=戻る)
        private int _hoverZone = -1; // -1=none, 0=再開/stub, 1=破棄, 2=破棄確定, 3=戻る, 20=ESC

        // 焼成書類＆半券バッファ (ゼロアロケーション再利用)
        private byte[] _logBuf, _logStamped;
        private bool[] _logMask, _logHalo;
        private byte[] _stubBuf, _stubStamped, _stubBack;
        private bool[] _stubMask, _stubHalo;
        private bool[] _sealMask;

        // 降下演出ワーク
        private float _plungeT, _diveZAcc;
        private bool _sfxImpactPlayed, _sfxRollPlayed;
        private Game2DLoadingScreen.DieMat3 _dieRot;
        private float _wx, _wy, _wz, _wxLoad, _wyLoad, _wzLoad;
        private float _yLipFar, _szLipFar, _dieYLipFar;

        private const int GridNu = 12, GridNv = 18;
        private readonly float[] _gScrX = new float[(GridNu + 1) * (GridNv + 1)];
        private readonly float[] _gScrY = new float[(GridNu + 1) * (GridNv + 1)];
        private readonly float[] _gZ    = new float[(GridNu + 1) * (GridNv + 1)];
        private readonly float[] _zbuf  = new float[W * H];

        private readonly Vector2[] _projVerts = new Vector2[8];
        private readonly bool[] _faceVis = new bool[6];
        private readonly float[] _faceNz = new float[6];

        private const int NRad = 34;
        private float[] _radAng, _radZ0, _radR0;
        private bool[] _radBright;

        private void Awake()
        {
            _inst = this;
            InitRadialParticles();
            PrecomputeFarLip();
            BuildSealMask();
        }

        private void OnDisable()
        {
            if (_inst == this && _shown) CloseInternal();
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
        }

        private void OnDestroy()
        {
            if (_inst == this) { if (_shown) CloseInternal(); _inst = null; _shown = false; }
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
            if (_tex != null) Destroy(_tex);
            if (_quad != null)
            {
                if (_quad.sharedMaterial != null && _quad.sharedMaterial.name == "Game2DResumeBlend")
                    Destroy(_quad.sharedMaterial);
                Destroy(_quad.gameObject);
            }
        }

        private void InitRadialParticles()
        {
            _radAng = new float[NRad];
            _radZ0 = new float[NRad];
            _radR0 = new float[NRad];
            _radBright = new bool[NRad];
            var rng = new System.Random(909);
            for (int i = 0; i < NRad; i++)
            {
                _radAng[i] = (float)(rng.NextDouble() * Math.PI * 2.0);
                _radZ0[i]  = (float)(0.06 + rng.NextDouble() * 0.94);
                _radR0[i]  = (float)(0.45 + rng.NextDouble() * 0.85);
                _radBright[i] = rng.NextDouble() > 0.72;
            }
        }

        private void PrecomputeFarLip()
        {
            StubSurfacePt(-1.04f, RunwayCy, RunwayZ, RunwayRx, out _yLipFar, out float pLip);
            _szLipFar = DieWorldR * pLip;
            _dieYLipFar = _yLipFar - _szLipFar * 0.72f;
        }

        private static bool CanOpen()
        {
            if (Application.isBatchMode || GameHooks.BotDriving) return false;
            var gm = GameManager.Instance;
            return gm == null || gm.CurrentPhase == GameManager.GamePhase.Title;
        }

        /// <summary>中断セーブがあれば再潜航届＋黒半券の再開確認画面を開いて true を返す。無ければ false。</summary>
        public static bool TryOffer(Action startNew)
        {
            if (!RunSave.Exists) return false;
            if (_inst == null) { Attach(); if (_inst == null) _inst = FindObjectOfType<Game2DResumeScreen>(); }
            var s = _inst;
            if (s == null || _shown || Game2DModal.Active || Game2DBoot.Busy || !CanOpen() || !s.EnsureQuad()) return false;

            if (!RunSave.TryRead(out var data, out var why))
            {
                Debug.LogWarning($"[Game2DResumeScreen] 中断セーブを使えない: {why}");
                return false;
            }

            s.OpenWith(data, startNew);
            return true;
        }

        private void OpenWith(RunSave.Data data, Action startNew)
        {
            EnsureBuffers();
            _data = data;
            _startNew = startNew;
            _errorMsg = null;
            _focusBtn = 0;
            _hoverZone = -1;
            _fadeT = 0f;
            _idleT = 0f;
            _mode = Mode.Confirm;
            _shown = true;

            BakeDocuments(data);

            SpriteButton.LockInput(this);
            Game2DModal.LockScreenInput(this);
            SetBlend();
            RenderIdleFrame(stamped: false, confirmVoid: false, shakeX: 0, shakeY: 0);
            UploadTexture();
            ApplyFade(0f);
            _quad.enabled = true;
            Game2DSfx.Play("ui_confirm");
        }

        private void CloseInternal()
        {
            if (!_shown) return;
            _shown = false;
            _mode = Mode.Off;
            _endFrame = Time.frameCount;
            if (_quad != null) _quad.enabled = false;
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
            _data = null;
            _startNew = null;
            _errorMsg = null;
        }

        private void EnsureBuffers()
        {
            if (_tex == null)
            {
                _tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    name = "Game2DResume"
                };
                _out = new Color32[W * H];
            }
        }

        private bool EnsureQuad()
        {
            if (_quad != null) return true;
            if (_mv == null) _mv = FindObjectOfType<Game2DMapView>();
            if (_mv == null || _mv.plotQuad == null) return false;
            var lcd = FindObjectOfType<UI.Lcd.LcdScreen>();
            Camera cam = lcd != null ? lcd.contentCamera : null;
            if (cam == null) cam = GameObject.Find("ContentCamera")?.GetComponent<Camera>();
            if (cam == null) cam = Camera.main;
            if (cam == null) return false;

            var src = _mv.plotQuad;
            int layer = LayerMask.NameToLayer("LcdContent");
            if (layer < 0 || (cam.cullingMask & (1 << layer)) == 0)
                for (int i = 0; i < 32; i++) if ((cam.cullingMask & (1 << i)) != 0) { layer = i; break; }

            var go = new GameObject("ResumePlotQuad") { layer = Mathf.Max(0, layer) };
            go.transform.SetParent(cam.transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, QuadDepth);
            go.transform.localRotation = Quaternion.identity;
            var ls = src.transform.lossyScale;
            var ps = cam.transform.lossyScale;
            go.transform.localScale = new Vector3(ls.x / Mathf.Max(1e-4f, ps.x), ls.y / Mathf.Max(1e-4f, ps.y), 1f);
            go.AddComponent<MeshFilter>().sharedMesh = src.GetComponent<MeshFilter>().sharedMesh;
            _quad = go.AddComponent<MeshRenderer>();
            _quad.enabled = false;
            var sh = Shader.Find("Game2D/LoadingBlend");
            _quad.sharedMaterial = sh != null ? new Material(sh) { name = "Game2DResumeBlend" } : src.sharedMaterial;
            return true;
        }

        private void SetBlend()
        {
            if (_quad == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _quad.GetPropertyBlock(_mpb);
            _mpb.SetTexture("_MainTex", _tex);
            _mpb.SetVector("_Dots", new Vector4(W, H, 0f, 0f));
            _mpb.SetFloat("_UsePrev", 0f);
            _quad.SetPropertyBlock(_mpb);
        }

        private void ApplyFade(float fade01)
        {
            if (_quad == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _quad.GetPropertyBlock(_mpb);
            _mpb.SetFloat("_Fade", Mathf.Clamp01(fade01));
            _quad.SetPropertyBlock(_mpb);
        }

        private void UploadTexture()
        {
            _tex.SetPixels32(_out);
            _tex.Apply(false);
        }

        // ======================================================================
        //  メインループ (確認操作・破棄帯・割印打刻〜ダイス降下)
        // ======================================================================

        private void Update()
        {
            if (!_shown) return;
            if (_mode != Mode.Plunge && !CanOpen()) { CloseInternal(); return; }

            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            if (_mode == Mode.Confirm || _mode == Mode.ConfirmVoid || _mode == Mode.Error)
            {
                if (_data != null && _bakedCharGap != Game2DJpFont.CharGap) BakeDocuments(_data);
                if (_fadeT < EnterFadeSec) { _fadeT += dt; ApplyFade(_fadeT / EnterFadeSec); }
                _idleT += dt;

                if (!Game2DModal.WindowActive && !Game2DTutorial.Blocking)
                    HandleConfirmInput();

                if (_shown && _mode != Mode.Plunge)
                {
                    RenderIdleFrame(stamped: false, confirmVoid: _mode == Mode.ConfirmVoid, shakeX: 0, shakeY: 0);
                    UploadTexture();
                }
            }
            else if (_mode == Mode.Plunge)
            {
                UpdatePlunge(dt);
            }
        }

        private void HandleConfirmInput()
        {
            if (_mode == Mode.Error)
            {
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(0))
                {
                    Game2DSfx.Play("ui_close");
                    CloseInternal();
                }
                return;
            }

            bool ready = _fadeT >= EnterFadeSec * 0.6f;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Game2DSfx.Play("ui_close");
                if (_mode == Mode.ConfirmVoid) { _mode = Mode.Confirm; _focusBtn = 0; }
                else CloseInternal();
                return;
            }

            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.Tab))
            {
                _focusBtn = 1 - _focusBtn;
                Game2DSfx.Play("ui_hover", 0.55f);
            }
            else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (_mode == Mode.Confirm)
                {
                    if (_focusBtn == 0) BeginStampAndPlunge();
                    else { _mode = Mode.ConfirmVoid; _focusBtn = 1; Game2DSfx.Play("ui_click"); }
                }
                else if (_mode == Mode.ConfirmVoid)
                {
                    if (_focusBtn == 0) ExecuteVoidAndNewRun();
                    else { _mode = Mode.Confirm; _focusBtn = 0; Game2DSfx.Play("ui_close"); }
                }
                return;
            }

            int hit = -1;
            if (_mv != null && Game2DPointer.TryLcdDot(_mv.screen, out Vector2 pt))
            {
                float px = pt.x, py = pt.y;
                if (px >= 412f && px <= 476f && py >= 4f && py <= 24f) hit = 20;
                else if (_mode == Mode.Confirm)
                {
                    // 黒半券クリック、または下部 [ 検印して再開 ] クリックで即再開
                    if ((px >= StubX && px <= StubX + StubW && py >= StubY && py <= StubY + StubH)
                        || (px >= 122f && px <= 262f && py >= 230f && py <= 254f))
                        hit = 0;
                    else if (px >= 278f && px <= 396f && py >= 230f && py <= 254f)
                        hit = 1;
                }
                else if (_mode == Mode.ConfirmVoid)
                {
                    if (px >= 246f && px <= 336f && py >= 228f && py <= 254f) hit = 2;
                    else if (px >= 346f && px <= 406f && py >= 228f && py <= 254f) hit = 3;
                }

                if (hit != _hoverZone)
                {
                    _hoverZone = hit;
                    if (hit >= 0) Game2DSfx.Play("ui_hover", 0.55f);
                    if (_mode == Mode.Confirm && (hit == 0 || hit == 1)) _focusBtn = hit;
                    if (_mode == Mode.ConfirmVoid && (hit == 2 || hit == 3)) _focusBtn = hit - 2;
                }

                if (ready && Input.GetMouseButtonDown(0))
                {
                    if (hit == 20)
                    {
                        Game2DSfx.Play("ui_close");
                        if (_mode == Mode.ConfirmVoid) { _mode = Mode.Confirm; _focusBtn = 0; }
                        else CloseInternal();
                    }
                    else if (hit == 0) BeginStampAndPlunge();
                    else if (hit == 1) { _mode = Mode.ConfirmVoid; _focusBtn = 1; Game2DSfx.Play("ui_click"); }
                    else if (hit == 2) ExecuteVoidAndNewRun();
                    else if (hit == 3) { _mode = Mode.Confirm; _focusBtn = 0; Game2DSfx.Play("ui_close"); }
                }
            }
            else
            {
                _hoverZone = -1;
            }
        }

        private void ExecuteVoidAndNewRun()
        {
            var start = _startNew;
            Game2DSfx.Play("ui_confirm");
            CloseInternal();
            RunSave.Delete();
            start?.Invoke();
        }

        // ======================================================================
        //  直接割印打刻 → 検印済み半券滑走路 → 3D ダイス → 保存層ロード無中断引き継ぎ
        // ======================================================================

        private void BeginStampAndPlunge()
        {
            _mode = Mode.Plunge;
            _plungeT = 0f;
            _diveZAcc = 0f;
            _sfxImpactPlayed = false;
            _sfxRollPlayed = false;
            ApplyFade(1f);

            float wLoad = Mathf.PI * 2f / Game2DLoadingScreen.DieRevPeriod;
            _wxLoad = -wLoad;
            _wyLoad = +wLoad;
            _wzLoad = +0.18f * wLoad;
            _dieRot = Game2DLoadingScreen.DieMat3.RotXYZ(0.45f, 0.38f, 0.10f);
            _wx = -14.8f;
            _wy = 1.4f;
            _wz = 0.25f;

            // スタンプ落下オブジェクトを挟まず、決定と同時に割印が直接ドンッと押される手触り
            Game2DSfx.PlayOrFallback("stamp_seal", "decide");
            RenderPlungeFrame(0f);
            UploadTexture();
        }

        private void UpdatePlunge(float dt)
        {
            _plungeT += dt;

            if (_plungeT >= THandoff)
            {
                var gm = GameManager.Instance;
                Game2DLoadingScreen.PrepareDieHandoff(_dieRot, _wxLoad, _wyLoad, _wzLoad, 0.65f);
                string why = "ゲームの準備ができていない";
                bool ok = gm != null && gm.ResumeFromSave(out why);
                Game2DLoadingScreen.ClearDieHandoff();

                if (ok)
                {
                    CloseInternal();
                    return;
                }

                // 稀な破損セーブ時のみ画面内エラー帯で復帰 (ソフトロック防止)
                Debug.LogWarning($"[Game2DResumeScreen] 再開できない: {why}");
                _errorMsg = why + (RunSave.Exists ? "" : " (記録は消去された)");
                _mode = Mode.Error;
                RenderIdleFrame(stamped: false, confirmVoid: false, shakeX: 0, shakeY: 0);
                UploadTexture();
                return;
            }

            if (!_sfxImpactPlayed && _plungeT >= TImpact)
            {
                _sfxImpactPlayed = true;
                Game2DSfx.Play("dice_1", 0.9f, 0.95f);
            }
            if (!_sfxRollPlayed && _plungeT >= TStubDrop)
            {
                _sfxRollPlayed = true;
                Game2DSfx.Play("dice_2", 0.55f, 1.15f);
            }

            RenderPlungeFrame(dt);
            UploadTexture();
        }

        private void RenderPlungeFrame(float dt)
        {
            float t = _plungeT;

            // BEAT 0: 直接割印打刻 (0.00..0.30s): 最初の 0.09s だけ鋭い減衰シェイク、その後は鮮明な 50/50 割印を一瞬見せる
            if (t < TSealEnd)
            {
                int jx = 0, jy = 0;
                if (t < TShakeEnd)
                {
                    float u = t / TShakeEnd;
                    jx = u < 0.45f ? 2 : -1;
                    jy = u < 0.45f ? 3 : -1;
                }
                RenderIdleFrame(stamped: true, confirmVoid: false, shakeX: jx, shakeY: jy);
                return;
            }

            ClearOut(Ink);

            bool stubShow = false;
            float stCx = 240f, stCy = RunwayCy, stZ = RunwayZ;
            float stRx = RunwayRx, stRy = 0f, stRz = 0f;
            float stCurl = 0f, stCph = 0f, stAlpha = 1f;

            bool dieVisible = false;
            float dieX = 240f, dieY = 98f, dieSz = Game2DLoadingScreen.DieBaseSize;
            float streakInt = 0f, diveSpeed = 0f;

            if (t < TBeat1End)
            {
                // BEAT 1: 割印左半分を帯びた再潜航届が左へ退場し、割印右半分(反転クリーム)を帯びた黒半券が滑走路状に寝る
                float p1 = Mathf.Clamp01((t - TSealEnd) / (TBeat1End - TSealEnd));
                float ease1 = p1 * p1 * (3f - 2f * p1);
                int lx = Mathf.RoundToInt(LogX - Mathf.Pow(p1, 1.35f) * 380f);
                int ly = Mathf.RoundToInt(LogY - p1 * 14f);
                BlitMasked(_logStamped, _logMask, null, LogW, LogH, lx, ly);

                stubShow = true;
                stCx = Mathf.Lerp(StubStartCx, 240f, ease1);
                stCy = Mathf.Lerp(StubStartCy, RunwayCy, ease1);
                stZ  = Mathf.Lerp(290f, RunwayZ, ease1);
                stRx = RunwayRx * ease1;
                stCurl = 0.06f * Mathf.Sin(p1 * Mathf.PI);
                stCph = p1 * 2f;
            }
            else if (t < TBeat2End)
            {
                dieVisible = true;
                if (t < TImpact)
                {
                    float uDrop = Mathf.Clamp01((t - TBeat1End) / (TImpact - TBeat1End));
                    float vPos = Mathf.Lerp(1.12f, 0.58f, uDrop);
                    stubShow = true;
                    stCx = 240f; stCy = RunwayCy; stZ = RunwayZ; stRx = RunwayRx;
                    StubSurfacePt(vPos, stCy, stZ, stRx, out float ySurf, out float persp);
                    float dropH = 198f * Mathf.Pow(1f - uDrop, 1.55f) * (persp / 1.55f);
                    dieX = 240f - 18f * (1f - uDrop);
                    dieSz = DieWorldR * persp;
                    dieY = ySurf - dieSz * 0.72f - dropH;
                }
                else
                {
                    float uRoll = Mathf.Clamp01((t - TImpact) / (TBeat2End - TImpact));
                    ComputeStubPostImpact(t, uRoll, out stubShow, out stCx, out stCy, out stZ, out stRx, out stRy, out stRz, out stCurl, out stCph, out stAlpha);

                    float vPos = Mathf.Lerp(0.58f, -1.04f, uRoll);
                    StubSurfacePt(vPos, RunwayCy, RunwayZ, RunwayRx, out float ySurf, out float persp);
                    float hop = Mathf.Abs(Mathf.Sin(uRoll * 2f * Mathf.PI)) * (20f * Mathf.Exp(-1.9f * uRoll) + 3.5f) * persp;
                    dieX = 240f + Mathf.Sin(uRoll * Mathf.PI) * 3f;
                    dieSz = DieWorldR * persp;
                    dieY = ySurf - dieSz * 0.72f - hop;

                    if (uRoll > 0.55f)
                    {
                        float drag = Mathf.Exp(-2.4f * dt);
                        _wx = _wxLoad + (_wx - _wxLoad) * drag;
                        _wy = _wyLoad + (_wy - _wyLoad) * drag;
                        _wz = _wzLoad + (_wz - _wzLoad) * drag;
                        float k = (uRoll - 0.55f) / 0.45f;
                        diveSpeed = k * 0.42f;
                        streakInt = k * 0.40f;
                    }
                }

                if (dt > 0f)
                    _dieRot = Game2DLoadingScreen.DieMat3.Mul(Game2DLoadingScreen.DieMat3.RotXYZ(_wx * dt, _wy * dt, _wz * dt), _dieRot).Orthonormalize();
            }
            else
            {
                float p4 = Mathf.Clamp01((t - TBeat2End) / (THandoff - TBeat2End));
                if (t < TStubGone)
                    ComputeStubPostImpact(t, 1f, out stubShow, out stCx, out stCy, out stZ, out stRx, out stRy, out stRz, out stCurl, out stCph, out stAlpha);

                float ease4 = 1f - Mathf.Pow(1f - p4, 2.2f);
                dieVisible = true;
                dieSz = Mathf.Lerp(_szLipFar, Game2DLoadingScreen.DieBaseSize, ease4);
                dieX = 240f + Mathf.Sin(p4 * Mathf.PI) * 4f * Mathf.Pow(1f - p4, 1.7f);
                dieY = Mathf.Lerp(_dieYLipFar, Game2DLoadingScreen.DieCenterY, ease4);

                float drag = Mathf.Exp(-2.9f * dt);
                _wx = _wxLoad + (_wx - _wxLoad) * drag;
                _wy = _wyLoad + (_wy - _wyLoad) * drag;
                _wz = _wzLoad + (_wz - _wzLoad) * drag;
                if (dt > 0f)
                    _dieRot = Game2DLoadingScreen.DieMat3.Mul(Game2DLoadingScreen.DieMat3.RotXYZ(_wx * dt, _wy * dt, _wz * dt), _dieRot).Orthonormalize();

                float tailOut = p4 > 0.78f ? 1f - (p4 - 0.78f) / 0.22f : 1f;
                diveSpeed = (0.42f + Mathf.Sin(p4 * Mathf.PI) * 0.48f) * tailOut;
                streakInt = (0.40f + Mathf.Sin(p4 * Mathf.PI) * 0.34f) * tailOut;
            }

            _diveZAcc += diveSpeed * dt;
            if (streakInt > 0.03f) DrawDepthStreaks(streakInt);
            if (stubShow && stAlpha > 0.02f) RenderFlutteringStub3D(stCx, stCy, stZ, stRx, stRy, stRz, stCurl, stCph, stAlpha);

            if (dieVisible)
            {
                float tintU = Mathf.Clamp01((t - (THandoff - 0.30f)) / 0.30f);
                Color32 frontC = Color32.Lerp(Cream, LoadBone, tintU);
                Color32 backC  = Color32.Lerp(DarkCream, LoadFaint, tintU);
                Color32 sideC  = Color32.Lerp(DarkCream, LoadMid, tintU);
                Game2DLoadingScreen.DrawWireframeDieMat(
                    _out, W, H, dieX, dieY, dieSz, _dieRot,
                    frontC, backC, sideC,
                    occludeBg: t < TBeat2End + 0.04f, bgCol: Ink,
                    _projVerts, _faceVis, _faceNz);
            }
        }

        private static void ComputeStubPostImpact(
            float t, float uRoll,
            out bool show, out float cx, out float cy, out float z,
            out float rx, out float ry, out float rz,
            out float curl, out float cph, out float alpha)
        {
            alpha = t < TStubFade ? 1f : Mathf.Clamp01(1f - (t - TStubFade) / (TStubGone - TStubFade));
            if (t < TStubDrop)
            {
                float reb = Mathf.Exp(-5f * uRoll) * Mathf.Cos(uRoll * Mathf.PI * 2.5f);
                show = true;
                cx = 240f; cy = RunwayCy + 4.5f * reb; z = RunwayZ;
                rx = RunwayRx; ry = 0f; rz = 0f;
                curl = 0.16f * Mathf.Abs(reb) + 0.05f * uRoll;
                cph = 2.2f + uRoll * 3f;
            }
            else
            {
                float uSt = Mathf.Clamp01((t - TStubDrop) / (TStubGone - TStubDrop));
                show = uSt < 0.995f && alpha > 0.02f;
                cx = 240f + Mathf.Sin(uSt * Mathf.PI * 1.35f) * 26f * uSt;
                cy = RunwayCy + Mathf.Pow(uSt, 1.22f) * 225f;
                z  = RunwayZ - uSt * 34f;
                rx = RunwayRx + 0.36f * Mathf.Sin(uSt * Mathf.PI * 1.3f) * Mathf.Pow(uSt, 0.75f);
                ry = 0.48f * Mathf.Sin(uSt * Mathf.PI * 1.5f) * uSt;
                rz = 0.34f * Mathf.Sin(uSt * Mathf.PI * 1.2f) * uSt;
                curl = 0.14f + uSt * 1.25f;
                cph = 3.5f + uSt * 7.0f;
            }
        }

        private static void StubSurfacePt(float vNorm, float cyBase, float zBase, float rxBase, out float ySurf, out float persp)
        {
            float pyLoc = vNorm * HyStub;
            float zS = Mathf.Max(40f, zBase + pyLoc * Mathf.Sin(rxBase));
            persp = FovStub / zS;
            ySurf = cyBase + (pyLoc * Mathf.Cos(rxBase)) * persp;
        }

        // ======================================================================
        //  静止画面＆破棄確認帯描画
        // ======================================================================

        private void RenderIdleFrame(bool stamped, bool confirmVoid, int shakeX, int shakeY)
        {
            ClearOut(Ink);
            DrawTextOut("ESC 戻る", 470, 9, _hoverZone == 20 ? Cream : DarkCream, alignRight: true);

            BlitMasked(stamped ? _logStamped : _logBuf, _logMask, _logHalo, LogW, LogH, LogX + shakeX, LogY + shakeY);
            BlitMasked(stamped ? _stubStamped : _stubBuf, _stubMask, _stubHalo, StubW, StubH, StubX + shakeX, StubY + shakeY);

            if (!stamped)
            {
                bool pulse = ((int)(_idleT * 2.4f) & 1) == 0 || _hoverZone == 0;
                DrawArrow2xOut(StubX + shakeX + 44 + 29 + (pulse ? 2 : 0), StubY + shakeY + 68, Cream);
            }

            if (_mode == Mode.Error)
            {
                DrawBandFrame(68, 224, 344, 32);
                DrawTextOut(Game2DJpFont.Clip("再開不可: " + (_errorMsg ?? ""), 250), 80, 234, Cream);
                FillRectOut(340, 232, 60, 16, Cream);
                DrawTextOut("閉じる", 370, 234, Ink, alignCenter: true);
            }
            else if (!confirmVoid)
            {
                bool focusResume = _focusBtn == 0;
                if (focusResume)
                {
                    FillRectOut(126, 234, 132, 16, Cream);
                    DrawTextOut("検印して再開", 192, 236, Ink, alignCenter: true);
                    DrawTextOut("破棄して新規発行", 336, 236, _hoverZone == 1 ? Cream : DarkCream, alignCenter: true);
                }
                else
                {
                    DrawTextOut("検印して再開", 192, 236, _hoverZone == 0 ? Cream : DarkCream, alignCenter: true);
                    FillRectOut(274, 234, 124, 16, Cream);
                    DrawTextOut("破棄して新規発行", 336, 236, Ink, alignCenter: true);
                }
            }
            else
            {
                DrawBandFrame(68, 226, 344, 30);
                DrawTextOut("記録を破棄し新規発行？", 82, 235, Cream);
                if (_focusBtn == 0)
                {
                    FillRectOut(248, 233, 86, 16, Cream);
                    DrawTextOut("破棄する", 291, 235, Ink, alignCenter: true);
                    DrawTextOut("戻る", 374, 235, _hoverZone == 3 ? Cream : DarkCream, alignCenter: true);
                }
                else
                {
                    DrawTextOut("破棄する", 291, 235, _hoverZone == 2 ? Cream : DarkCream, alignCenter: true);
                    FillRectOut(348, 233, 52, 16, Cream);
                    DrawTextOut("戻る", 374, 235, Ink, alignCenter: true);
                }
            }
        }

        private void DrawBandFrame(int x, int y, int w, int h)
        {
            FillRectOut(x, y, w, h, Ink);
            HLineOut(x, x + w - 1, y, Cream);
            HLineOut(x, x + w - 1, y + h - 1, Cream);
            VLineOut(x, y, y + h - 1, Cream);
            VLineOut(x + w - 1, y, y + h - 1, Cream);
        }

        // ======================================================================
        //  書類・半券・50/50 割印の焼成 (RunSave.Data から動的生成)
        // ======================================================================

        private void BuildSealMask()
        {
            const int S = SealSize;
            _sealMask = new bool[S * S];
            FillMask(_sealMask, S, S, 8, 0, S - 16, 2);
            FillMask(_sealMask, S, S, 8, S - 2, S - 16, 2);
            FillMask(_sealMask, S, S, 0, 8, 2, S - 16);
            FillMask(_sealMask, S, S, S - 2, 8, 2, S - 16);
            for (int k = 0; k < 3; k++)
            {
                FillMask(_sealMask, S, S, 6 - k * 2, 2 + k * 2, 2, 2);
                FillMask(_sealMask, S, S, S - 8 + k * 2, 2 + k * 2, 2, 2);
                FillMask(_sealMask, S, S, 6 - k * 2, S - 4 - k * 2, 2, 2);
                FillMask(_sealMask, S, S, S - 8 + k * 2, S - 4 - k * 2, 2, 2);
            }
            FillMask(_sealMask, S, S, 10, 6, S - 20, 2);
            FillMask(_sealMask, S, S, 10, S - 8, S - 20, 2);
            FillMask(_sealMask, S, S, 6, 10, 2, S - 20);
            FillMask(_sealMask, S, S, S - 8, 10, 2, S - 20);

            // 厳密 0°・2×2 ドット「再潜」＋ 2px 仕切り ＋ 対称ダイヤ紋章 '─ ◆ ─'
            byte[] tmp = new byte[S * S];
            DrawTextBuf(tmp, S, S, "再潜", S / 2, 11, 1, 2, alignCenter: true);
            FillRectBuf(tmp, S, S, 12, 36, S - 24, 2, 1);
            FillRectBuf(tmp, S, S, 14, 42, 8, 2, 1);
            FillRectBuf(tmp, S, S, S - 22, 42, 8, 2, 1);
            DrawDiamond2xBuf(tmp, S, S, S / 2 - 1, 42, 1, 1, fill: true);
            for (int i = 0; i < tmp.Length; i++) if (tmp[i] != 0) _sealMask[i] = true;
        }

        private void BakeDocuments(RunSave.Data data)
        {
            _bakedCharGap = Game2DJpFont.CharGap;
            string floorLabel = LayerTitles.FloorLabel(data.sumFloor);
            string savedShort = FormatSavedShort(data.savedAtUtc);
            string equipName = ResolveSavedWeaponName(data);
            int clsIdx = Mathf.Clamp(data.sumClass, 0, 3);
            string serial = "HLW-0" + (clsIdx + 1);
            string docCode = "DOC-R" + Mathf.Max(0, data.sumFloor).ToString("00") + " // ONE-TIME PASS";

            // 1) クリーム台帳 (278×160)
            _logBuf = new byte[LogW * LogH];
            _logMask = new bool[LogW * LogH];
            for (int i = 0; i < _logBuf.Length; i++) { _logBuf[i] = IdxCream; _logMask[i] = true; }

            for (int y = 0; y < LogH; y++)
            {
                int row = y * LogW;
                for (int x = 0; x < LogW; x++)
                {
                    bool bevel = (x + y < 6) || ((LogW - 1 - x) + y < 6) || (x + (LogH - 1 - y) < 6) || ((LogW - 1 - x) + (LogH - 1 - y) < 6);
                    if (bevel) { _logMask[row + x] = false; _logBuf[row + x] = IdxInk; continue; }

                    int dxH = x - 13;
                    int d1 = dxH * dxH + (y - 46) * (y - 46);
                    int d2 = dxH * dxH + (y - 114) * (y - 114);
                    if (d1 <= 16 || d2 <= 16) { _logMask[row + x] = false; _logBuf[row + x] = IdxInk; }
                    else if (d1 <= 27 || d2 <= 27) _logBuf[row + x] = IdxDark;
                }
            }

            const int bx0 = 5, by0 = 5, bx1 = LogW - 6, by1 = LogH - 6;
            for (int x = bx0 + 4; x <= bx1 - 4; x++) { _logBuf[by0 * LogW + x] = IdxDark; _logBuf[by1 * LogW + x] = IdxDark; }
            for (int y = by0 + 4; y <= by1 - 4; y++) { _logBuf[y * LogW + bx0] = IdxDark; _logBuf[y * LogW + bx1] = IdxDark; }
            for (int k = 0; k < 5; k++)
            {
                _logBuf[(by0 + k) * LogW + (bx0 + 4 - k)] = IdxDark;
                _logBuf[(by0 + k) * LogW + (bx1 - 4 + k)] = IdxDark;
                _logBuf[(by1 - k) * LogW + (bx0 + 4 - k)] = IdxDark;
                _logBuf[(by1 - k) * LogW + (bx1 - 4 + k)] = IdxDark;
            }
            for (int y = 12; y < LogH - 12; y++) _logBuf[y * LogW + 24] = IdxDark;

            DrawTextBuf(_logBuf, LogW, LogH, "再潜航届 // RE-ENTRY", 33, 13, IdxDark, 1);
            FillRectBuf(_logBuf, LogW, LogH, 178, 11, 60, 15, IdxInk);
            DrawTextBuf(_logBuf, LogW, LogH, floorLabel, 208, 12, IdxCream, 1, alignCenter: true);
            FillRectBuf(_logBuf, LogW, LogH, 32, 30, 206, 2, IdxDark);

            DrawTextBuf(_logBuf, LogW, LogH, "潜航記録", 33, 39, IdxDark, 2);
            if (!string.IsNullOrEmpty(savedShort))
                DrawTextBuf(_logBuf, LogW, LogH, savedShort, 238 - Game2DJpFont.Width(savedShort), 51, IdxDark, 1);
            FillRectBuf(_logBuf, LogW, LogH, 32, 67, 206, 2, IdxDark);

            string statLine = "HP:" + data.sumHp + "/" + data.sumMaxHp + "  GOLD:" + data.sumCoins + "G"
                + (data.sumDifficulty > 0 ? "  D+" + data.sumDifficulty : "");
            DrawTextBuf(_logBuf, LogW, LogH, Game2DJpFont.Clip(statLine, 178), 33, 76, IdxDark, 1);
            DrawTextBuf(_logBuf, LogW, LogH, Game2DJpFont.Clip("EQUIP: " + equipName, 178), 33, 94, IdxDark, 1);
            DrawTextBuf(_logBuf, LogW, LogH, Game2DJpFont.Clip("※再開時に本記録は消滅する", 178), 33, 114, IdxDark, 1);

            FillRectBuf(_logBuf, LogW, LogH, 32, 134, 206, 2, IdxDark);
            DrawTextBuf(_logBuf, LogW, LogH, Game2DJpFont.Clip(docCode, 206), 33, 140, IdxDark, 1);

            // 右端の割印ガイド点線 (x=214..224, y=78..128)
            for (int py = 78; py < 128; py += 6) FillRectBuf(_logBuf, LogW, LogH, 214, py, 2, 2, IdxDark);
            FillRectBuf(_logBuf, LogW, LogH, 214, 78, 10, 2, IdxDark);
            FillRectBuf(_logBuf, LogW, LogH, 214, 126, 10, 2, IdxDark);

            _logHalo = DilateMask(_logMask, LogW, LogH, 5);

            // 2) ちぎれた黒半券 (88×152・左ギザギザ切離縁＋右検札パンチ穴済み＋完全対称紋章)
            _stubBuf = new byte[StubW * StubH];
            _stubMask = new bool[StubW * StubH];
            for (int i = 0; i < _stubBuf.Length; i++) { _stubBuf[i] = IdxInk; _stubMask[i] = true; }
            FillRectBuf(_stubBuf, StubW, StubH, 0, 0, StubW, 2, IdxCream);
            FillRectBuf(_stubBuf, StubW, StubH, 0, StubH - 2, StubW, 2, IdxCream);
            FillRectBuf(_stubBuf, StubW, StubH, StubW - 2, 0, 2, StubH, IdxCream);

            for (int y = 0; y < StubH; y++)
            {
                int row = y * StubW;
                for (int x = 0; x < StubW; x++)
                {
                    int dxR = x - (StubW - 1);
                    bool cut =
                        x * x + y * y <= 36 ||
                        x * x + (y - (StubH - 1)) * (y - (StubH - 1)) <= 36 ||
                        dxR * dxR + y * y <= 81 ||
                        dxR * dxR + (y - (StubH - 1)) * (y - (StubH - 1)) <= 81 ||
                        dxR * dxR + (y - StubH / 2) * (y - StubH / 2) <= 121;
                    if (cut) { _stubMask[row + x] = false; _stubBuf[row + x] = IdxInk; continue; }

                    int dTR = dxR * dxR + y * y;
                    int dBR = dxR * dxR + (y - (StubH - 1)) * (y - (StubH - 1));
                    if ((dTR >= 81 && dTR <= 121) || (dBR >= 81 && dBR <= 121))
                        _stubBuf[row + x] = IdxCream;
                }
                if (((y / 3) & 1) == 0) { _stubMask[row] = false; _stubMask[row + 1] = false; }
                if (y >= 8 && y < StubH - 8) { _stubBuf[row] = IdxCream; _stubBuf[row + 1] = IdxCream; }
            }

            // 完全左右対称の上部紋章 (c0 = 43 -> 左右余白 19px ずつ)
            const int scx = 44, c0 = 43;
            FillRectBuf(_stubBuf, StubW, StubH, c0 - 24, 16, 10, 2, IdxDark);
            FillRectBuf(_stubBuf, StubW, StubH, c0 + 16, 16, 10, 2, IdxDark);
            DrawDiamond2xBuf(_stubBuf, StubW, StubH, c0 - 10, 16, 1, IdxDark, fill: false);
            DrawDiamond2xBuf(_stubBuf, StubW, StubH, c0,      16, 2, IdxCream, fill: true);
            DrawDiamond2xBuf(_stubBuf, StubW, StubH, c0 + 10, 16, 1, IdxDark, fill: false);

            DrawTextBuf(_stubBuf, StubW, StubH, serial, scx, 28, IdxDark, 1, alignCenter: true);
            FillRectBuf(_stubBuf, StubW, StubH, 12, 44, StubW - 24, 2, IdxDark);
            DrawTextBuf(_stubBuf, StubW, StubH, "再開", scx - 6, 56, IdxCream, 2, alignCenter: true);

            FillRectBuf(_stubBuf, StubW, StubH, 14, 89, StubW - 28, 15, IdxCream);
            DrawTextBuf(_stubBuf, StubW, StubH, "ENTER", scx, 90, IdxInk, 1, alignCenter: true);
            DrawTextBuf(_stubBuf, StubW, StubH, "検印再開", scx, 113, IdxDark, 1, alignCenter: true);
            DrawTextBuf(_stubBuf, StubW, StubH, floorLabel, scx, 127, IdxCream, 1, alignCenter: true);

            // 検札パンチ穴を再マスク保護
            for (int y = 0; y < StubH; y++)
                for (int x = 0; x < StubW; x++)
                    if ((x - (StubW - 1)) * (x - (StubW - 1)) + (y - StubH / 2) * (y - StubH / 2) <= 121)
                    { _stubMask[y * StubW + x] = false; _stubBuf[y * StubW + x] = IdxInk; }

            _stubHalo = DilateMask(_stubMask, StubW, StubH, 4);

            // 半券裏面 (温クリーム紙面＋ダイヤ紋章)
            _stubBack = new byte[StubW * StubH];
            for (int i = 0; i < _stubBack.Length; i++) _stubBack[i] = IdxCream;
            for (int x = 8; x < StubW - 8; x++) { _stubBack[5 * StubW + x] = IdxDark; _stubBack[(StubH - 6) * StubW + x] = IdxDark; }
            DrawDiamond2xBuf(_stubBack, StubW, StubH, StubW / 2 - 1, StubH / 2, 4, IdxDark, fill: false);

            // 3) 割印押下後の 2 枚を事前生成 (台帳=黒インク、黒半券=反転クリームインク＋静的矢印)
            _logStamped = (byte[])_logBuf.Clone();
            ApplySeal(_logStamped, _logMask, LogW, LogH, SealX0 - LogX, SealY0 - LogY, darkOnCream: true);

            _stubStamped = (byte[])_stubBuf.Clone();
            DrawArrow2xBuf(_stubStamped, StubW, StubH, scx + 29 + 2, 68, IdxCream);
            ApplySeal(_stubStamped, _stubMask, StubW, StubH, SealX0 - StubX, SealY0 - StubY, darkOnCream: false);
        }

        private void ApplySeal(byte[] buf, bool[] mask, int sw, int sh, int sx0, int sy0, bool darkOnCream)
        {
            for (int my = 0; my < SealSize; my++)
            {
                int ty = sy0 + my;
                if (ty < 0 || ty >= sh) continue;
                int mRow = my * SealSize;
                int tRow = ty * sw;
                for (int mx = 0; mx < SealSize; mx++)
                {
                    if (!_sealMask[mRow + mx]) continue;
                    int tx = sx0 + mx;
                    if (tx < 0 || tx >= sw) continue;
                    int ti = tRow + tx;
                    if (!mask[ti]) continue;
                    if (darkOnCream)
                        buf[ti] = buf[ti] == IdxInk ? IdxCream : IdxInk;
                    else
                        buf[ti] = buf[ti] == IdxCream ? IdxInk : IdxCream;
                }
            }
        }

        private static string FormatSavedShort(string iso)
        {
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
                return dt.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture);
            return "";
        }

        private static string ResolveSavedWeaponName(RunSave.Data data)
        {
            string weaponId = null;
            if (data.run != null)
            {
                for (int i = 0; i < data.run.Count; i++)
                {
                    var f = data.run[i];
                    if (f != null && f.name == "equippedWeaponId" && !f.isNull && !string.IsNullOrEmpty(f.value))
                    { weaponId = f.value; break; }
                }
            }
            if (string.IsNullOrEmpty(weaponId))
                weaponId = ClassStarter.GetWeaponId((ClassType)Mathf.Clamp(data.sumClass, 0, 3));

            var db = ItemDatabase.Instance;
            var item = db != null ? db.GetItem(weaponId) : null;
            return (item != null && !string.IsNullOrEmpty(item.displayName)) ? item.displayName : weaponId;
        }

        // ======================================================================
        //  3D 湾曲半券レンダラ & 放射流線 & 低レベル描画
        // ======================================================================

        private void DrawDepthStreaks(float streakInt)
        {
            const float vpX = 240f, vpY = 98f;
            for (int si = 0; si < NRad; si++)
            {
                float rawZ = (_radZ0[si] - _diveZAcc * (0.65f + 0.45f * (si % 3))) % 0.94f;
                if (rawZ < 0f) rawZ += 0.94f;
                float zz = rawZ + 0.06f;
                float ca = Mathf.Cos(_radAng[si]), sa = Mathf.Sin(_radAng[si]);
                float rHead = (_radR0[si] * 58f) / zz;

                if ((si & 1) == 0)
                {
                    float zzTail = Mathf.Min(1f, zz + 0.095f * (0.45f + streakInt));
                    float rTail = (_radR0[si] * 58f) / zzTail;
                    if (rTail > 290f || rTail < 68f) continue;
                    Color32 col = (_radBright[si] && zz < 0.32f && streakInt > 0.46f) ? Cream : DarkCream;
                    DrawLineOut(vpX + ca * rTail, vpY + sa * rTail * 0.72f, vpX + ca * rHead, vpY + sa * rHead * 0.72f, col);
                }
                else if (rHead > 64f && rHead < 260f)
                {
                    int px = Mathf.RoundToInt(vpX + ca * rHead);
                    int py = Mathf.RoundToInt(vpY + sa * rHead * 0.72f);
                    int sz = zz < 0.32f ? 2 : 1;
                    Color32 col = (zz < 0.26f && _radBright[si]) ? Cream : DarkCream;
                    for (int dy = 0; dy < sz; dy++)
                        for (int dx = 0; dx < sz; dx++)
                            SetOut(px + dx, py + dy, col);
                }
            }
        }

        private void RenderFlutteringStub3D(
            float cxScr, float cyScr, float zDist,
            float rx, float ry, float rz,
            float curlAmp, float curlPhase, float fadeAlpha)
        {
            const float hx = StubW * 0.5f, hy = StubH * 0.5f;
            float sx = Mathf.Sin(rx), cx = Mathf.Cos(rx);
            float sy = Mathf.Sin(ry), cy = Mathf.Cos(ry);
            float sz = Mathf.Sin(rz), cz = Mathf.Cos(rz);
            float cosPh = Mathf.Cos(curlPhase * 0.7f);

            int stride = GridNu + 1;
            for (int iv = 0; iv <= GridNv; iv++)
            {
                float vv = -1f + 2f * iv / GridNv;
                float py = vv * hy;
                float pzV = curlAmp * (22f * (vv * vv - 0.35f) + 14f * Mathf.Sin(vv * 2.6f + curlPhase));
                for (int iu = 0; iu <= GridNu; iu++)
                {
                    float uu = -1f + 2f * iu / GridNu;
                    float px = uu * hx;
                    float pz = pzV + curlAmp * 10f * (uu * uu - 0.3f) * cosPh;

                    float y1 = py * cx - pz * sx;
                    float z1 = py * sx + pz * cx;
                    float x2 = px * cy + z1 * sy;
                    float z2 = -px * sy + z1 * cy;
                    float x3 = x2 * cz - y1 * sz;
                    float y3 = x2 * sz + y1 * cz;
                    float z3 = z2 + zDist;
                    float zSafe = Mathf.Max(40f, z3);

                    int gi = iv * stride + iu;
                    _gScrX[gi] = cxScr + (x3 * FovStub) / zSafe;
                    _gScrY[gi] = cyScr + (y3 * FovStub) / zSafe;
                    _gZ[gi] = z3;
                }
            }

            for (int i = 0; i < _zbuf.Length; i++) _zbuf[i] = 1e9f;
            bool doFade = fadeAlpha < 0.99f;

            for (int iv = 0; iv < GridNv; iv++)
            {
                float v0 = (float)iv / GridNv, v1 = (float)(iv + 1) / GridNv;
                int row0 = iv * stride, row1 = (iv + 1) * stride;
                for (int iu = 0; iu < GridNu; iu++)
                {
                    float u0 = (float)iu / GridNu, u1 = (float)(iu + 1) / GridNu;
                    int i00 = row0 + iu, i10 = row0 + iu + 1, i11 = row1 + iu + 1, i01 = row1 + iu;
                    RasterStubTri(_gScrX[i00], _gScrY[i00], _gZ[i00], u0, v0, _gScrX[i10], _gScrY[i10], _gZ[i10], u1, v0, _gScrX[i11], _gScrY[i11], _gZ[i11], u1, v1, doFade, fadeAlpha);
                    RasterStubTri(_gScrX[i00], _gScrY[i00], _gZ[i00], u0, v0, _gScrX[i11], _gScrY[i11], _gZ[i11], u1, v1, _gScrX[i01], _gScrY[i01], _gZ[i01], u0, v1, doFade, fadeAlpha);
                }
            }
        }

        private void RasterStubTri(
            float x0, float y0, float za, float ua, float va,
            float x1, float y1, float zb, float ub, float vb,
            float x2, float y2, float zc, float uc, float vc,
            bool doFade, float fadeAlpha)
        {
            float area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
            if (Mathf.Abs(area) < 0.15f) return;
            bool isFront = area > 0f;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, Mathf.Min(x1, x2))));
            int maxX = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(x0, Mathf.Max(x1, x2))));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, Mathf.Min(y1, y2))));
            int maxY = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(y0, Mathf.Max(y1, y2))));
            if (maxX < minX || maxY < minY) return;

            float invA = 1f / area;
            byte[] tex = isFront ? _stubStamped : _stubBack;
            int swMax = StubW - 1, shMax = StubH - 1;

            for (int y = minY; y <= maxY; y++)
            {
                float gy = y + 0.5f;
                int outRow = (H - 1 - y) * W;
                int zRow = y * W;
                int by = (y & 3) * 4;
                for (int x = minX; x <= maxX; x++)
                {
                    if (doFade && Bayer4[by + (x & 3)] >= fadeAlpha) continue;
                    float gx = x + 0.5f;
                    float w0 = ((x1 - gx) * (y2 - gy) - (y1 - gy) * (x2 - gx)) * invA;
                    if (w0 < -1e-4f) continue;
                    float w1 = ((x2 - gx) * (y0 - gy) - (y2 - gy) * (x0 - gx)) * invA;
                    if (w1 < -1e-4f) continue;
                    float w2 = 1f - w0 - w1;
                    if (w2 < -1e-4f) continue;

                    float zp = w0 * za + w1 * zb + w2 * zc;
                    int zi = zRow + x;
                    if (zp >= _zbuf[zi]) continue;

                    int up = Mathf.Clamp(Mathf.RoundToInt((w0 * ua + w1 * ub + w2 * uc) * swMax), 0, swMax);
                    int vp = Mathf.Clamp(Mathf.RoundToInt((w0 * va + w1 * vb + w2 * vc) * shMax), 0, shMax);
                    int ti = vp * StubW + up;
                    if (!_stubMask[ti]) continue;

                    _zbuf[zi] = zp;
                    _out[outRow + x] = PalColor(tex[ti]);
                }
            }
        }

        private void BlitMasked(byte[] buf, bool[] mask, bool[] halo, int bw, int bh, int ox, int oy)
        {
            int x0 = Mathf.Max(0, ox), y0 = Mathf.Max(0, oy);
            int x1 = Mathf.Min(W, ox + bw), y1 = Mathf.Min(H, oy + bh);
            for (int y = y0; y < y1; y++)
            {
                int outRow = (H - 1 - y) * W;
                int srcRow = (y - oy) * bw;
                for (int x = x0; x < x1; x++)
                {
                    int si = srcRow + (x - ox);
                    if (halo != null && halo[si]) _out[outRow + x] = Ink;
                    if (mask[si]) _out[outRow + x] = PalColor(buf[si]);
                }
            }
        }

        private static bool[] DilateMask(bool[] src, int bw, int bh, int radius)
        {
            var halo = (bool[])src.Clone();
            var tmp = new bool[bw * bh];
            for (int iter = 0; iter < radius; iter++)
            {
                Array.Copy(halo, tmp, halo.Length);
                for (int y = 0; y < bh; y++)
                {
                    int row = y * bw;
                    for (int x = 0; x < bw; x++)
                    {
                        if (!halo[row + x]) continue;
                        if (x > 0) tmp[row + x - 1] = true;
                        if (x + 1 < bw) tmp[row + x + 1] = true;
                        if (y > 0) tmp[row - bw + x] = true;
                        if (y + 1 < bh) tmp[row + bw + x] = true;
                    }
                }
                Array.Copy(tmp, halo, halo.Length);
            }
            return halo;
        }

        private static Color32 PalColor(byte idx) => idx == IdxCream ? Cream : (idx == IdxDark ? DarkCream : Ink);
        private void ClearOut(Color32 c) { for (int i = 0; i < _out.Length; i++) _out[i] = c; }
        private void SetOut(int x, int y, Color32 c) { if (x >= 0 && x < W && y >= 0 && y < H) _out[(H - 1 - y) * W + x] = c; }

        private void FillRectOut(int x, int y, int w, int h, Color32 c)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y), x1 = Mathf.Min(W, x + w), y1 = Mathf.Min(H, y + h);
            for (int yy = y0; yy < y1; yy++) { int row = (H - 1 - yy) * W; for (int xx = x0; xx < x1; xx++) _out[row + xx] = c; }
        }

        private void HLineOut(int x0, int x1, int y, Color32 c)
        {
            if (y < 0 || y >= H) return;
            int a = Mathf.Max(0, Mathf.Min(x0, x1)), b = Mathf.Min(W - 1, Mathf.Max(x0, x1)), row = (H - 1 - y) * W;
            for (int x = a; x <= b; x++) _out[row + x] = c;
        }

        private void VLineOut(int x, int y0, int y1, Color32 c)
        {
            if (x < 0 || x >= W) return;
            int a = Mathf.Max(0, Mathf.Min(y0, y1)), b = Mathf.Min(H - 1, Mathf.Max(y0, y1));
            for (int y = a; y <= b; y++) _out[(H - 1 - y) * W + x] = c;
        }

        private void DrawLineOut(float x0, float y0, float x1, float y1, Color32 c)
        {
            int steps = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)));
            if (steps <= 0) return;
            for (int k = 0; k <= steps; k++)
            {
                float t = (float)k / steps;
                SetOut(Mathf.RoundToInt(Mathf.Lerp(x0, x1, t)), Mathf.RoundToInt(Mathf.Lerp(y0, y1, t)), c);
            }
        }

        private void DrawTextOut(string s, int x, int y, Color32 c, bool alignCenter = false, bool alignRight = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            int w = Game2DJpFont.Width(s);
            if (alignCenter) x -= w / 2;
            else if (alignRight) x -= w;
            Game2DJpFont.Draw((px, py) => SetOut(px, py, c), s, x, y);
        }

        private void DrawArrow2xOut(int cx, int cy, Color32 c)
        {
            for (int r = -4; r <= 4; r++)
            {
                int span = 4 - Mathf.Abs(r);
                for (int k = Mathf.Max(0, span - 1); k <= span; k++)
                    FillRectOut(cx + (k - 2) * 2, cy + r * 2, 2, 2, c);
            }
        }

        private static void FillMask(bool[] m, int bw, int bh, int x, int y, int w, int h)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y), x1 = Mathf.Min(bw, x + w), y1 = Mathf.Min(bh, y + h);
            for (int yy = y0; yy < y1; yy++) { int row = yy * bw; for (int xx = x0; xx < x1; xx++) m[row + xx] = true; }
        }

        private static void FillRectBuf(byte[] buf, int bw, int bh, int x, int y, int w, int h, byte col)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y), x1 = Mathf.Min(bw, x + w), y1 = Mathf.Min(bh, y + h);
            for (int yy = y0; yy < y1; yy++) { int row = yy * bw; for (int xx = x0; xx < x1; xx++) buf[row + xx] = col; }
        }

        private static void DrawDiamond2xBuf(byte[] buf, int bw, int bh, int cx, int cy, int rDots, byte col, bool fill)
        {
            for (int dy = -rDots; dy <= rDots; dy++)
            {
                int rem = rDots - Mathf.Abs(dy);
                if (fill)
                {
                    for (int dx = -rem; dx <= rem; dx++) FillRectBuf(buf, bw, bh, cx + dx * 2, cy + dy * 2, 2, 2, col);
                }
                else
                {
                    FillRectBuf(buf, bw, bh, cx - rem * 2, cy + dy * 2, 2, 2, col);
                    if (rem > 0) FillRectBuf(buf, bw, bh, cx + rem * 2, cy + dy * 2, 2, 2, col);
                }
            }
        }

        private static void DrawArrow2xBuf(byte[] buf, int bw, int bh, int cx, int cy, byte col)
        {
            for (int r = -4; r <= 4; r++)
            {
                int span = 4 - Mathf.Abs(r);
                for (int k = Mathf.Max(0, span - 1); k <= span; k++)
                    FillRectBuf(buf, bw, bh, cx + (k - 2) * 2, cy + r * 2, 2, 2, col);
            }
        }

        private static void DrawTextBuf(byte[] buf, int bw, int bh, string s, int x, int y, byte col, int scale, bool alignCenter = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            int w = scale <= 1 ? Game2DJpFont.Width(s) : Game2DJpFont.WidthLarge(s, scale, 0);
            if (alignCenter) x -= w / 2;
            if (scale <= 1)
            {
                Game2DJpFont.Draw((px, py) => { if (px >= 0 && px < bw && py >= 0 && py < bh) buf[py * bw + px] = col; }, s, x, y);
            }
            else
            {
                int ox = x;
                Game2DJpFont.Draw((px, py) => FillRectBuf(buf, bw, bh, ox + (px - ox) * scale, y + (py - y) * scale, scale, scale, col), s, ox, y);
            }
        }
    }
}
