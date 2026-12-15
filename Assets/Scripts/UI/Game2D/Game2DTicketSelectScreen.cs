using System;
using GameLoop;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 初期装備選択画面 ── 3 色ヴィンテージ降下証チケット (480×270 液晶ネイティブ描画)。
    /// 4 組の「武器＋支給品」パスを束ねて提示し、切替時は物理カード束シャッフル、決定時は半券切離→高所から投げ入れた
    /// 3D ワイヤーフレームダイスが半券上を奥へ転がり抜け、半券が下方向へ舞って 4×4 Bayer で消滅した後、
    /// ダイスそのままの角度・角速度で <see cref="Game2DLoadingScreen"/> (第 1 層) へ無中断で引き継ぐ。
    ///
    /// <para>描画と入力の仕組みは <see cref="Game2DGalleryScreen"/> と同一: タイトルの中身カメラ
    /// (<see cref="UI.Lcd.LcdScreen.contentCamera"/>) の手前に板を置き、液晶の樽型湾曲・走査線をそのまま受ける。
    /// ポインタ判定は <see cref="Game2DPointer.TryLcdDot"/> で湾曲を戻した 480×270 dot 座標で行う。</para>
    /// </summary>
    public sealed class Game2DTicketSelectScreen : MonoBehaviour
    {
        public const int W = Game2DLayout.Width, H = Game2DLayout.Height;
        private const float QuadDepth = 5f;
        private const float EnterFadeSec = 0.22f;
        private const float SwapDurSec = 0.26f;

        // ── チケット寸法 (372×152 圧縮版・2×2px ドット密度統一) ──
        private const int TW = 372, TH = 152, PerfX = 284, StubW = TW - PerfX; // 88px 黒半券
        private const int DeckX0 = 26, DeckY0 = 26, DeckDx = 18, DeckDy = 12;
        private const int HeroX = DeckX0 + 3 * DeckDx; // 80
        private const int HeroY = DeckY0 + 3 * DeckDy; // 62
        private const int BgW = 358, BgH = 146;

        // ── 3D 半券滑走路 & ダイス演出定数 ──
        private const float FovStub = 290f;
        private const float HyStub = TH * 0.5f; // 76f
        private const float RunwayCy = 176f;
        private const float RunwayZ = 205f;
        private const float RunwayRx = -0.94f;
        private const float DieWorldR = 16.5f;
        private const float StubStartCx = HeroX + PerfX + StubW * 0.5f; // 408f
        private const float StubStartCy = HeroY + TH * 0.5f;            // 138f

        // 遷移タイムライン (秒・検証済み GIF と完全一致)
        private const float TPunchEnd  = 0.11f;
        private const float TBeat1End  = 0.52f; // 0.41s: 切離＆半券滑走路着地
        private const float TImpact    = 0.69f; // 0.17s: 高所投げ入れ落下 → 着地
        private const float TStubFade  = 0.81f; // 着地直後〜転がり中盤で Bayer 開始
        private const float TStubDrop  = 0.90f; // 転がり中盤で半券が下方向へ舞い開始
        private const float TStubGone  = 1.28f; // 半券完全消滅
        private const float TBeat2End  = 1.18f; // ダイス奥縁通過→単独降下へ
        private const float THandoff   = 2.52f; // 1.34s の単独降下を経て第 1 層ロードへ無中断引き継ぎ

        // 厳密 3 色チケットパレット
        private static readonly Color32
            Ink       = new Color32( 16,  14,  12, 255),
            DarkCream = new Color32(120, 107,  84, 255),
            Cream     = new Color32(232, 222, 198, 255),
            // ロード引き継ぎ直前 0.30s のダイス色馴染ませ目標 (Game2DLoadingScreen 厳密一致)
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

        private readonly struct KitDef
        {
            public readonly ClassType cls;
            public readonly string no, serial, weaponNameFallback, statsFallback, trait, supplyFallback, supplyDesc;
            public KitDef(ClassType cls, string no, string serial, string weaponNameFallback, string statsFallback, string trait, string supplyFallback, string supplyDesc)
            {
                this.cls = cls; this.no = no; this.serial = serial;
                this.weaponNameFallback = weaponNameFallback; this.statsFallback = statsFallback;
                this.trait = trait; this.supplyFallback = supplyFallback; this.supplyDesc = supplyDesc;
            }
        }

        private static readonly KitDef[] Kits =
        {
            new KitDef(ClassType.Swordsman, "01", "HLW-01", "鍛鉄の剣",   "ATK:4 DEF:2-3 PEN:2 CRT:15%", "〈間合〉攻撃出目 +25%",     "瞬間研磨剤", "次撃 与ダメ+150%"),
            new KitDef(ClassType.Knight,    "02", "HLW-02", "鉄盾",       "ATK:3 DEF:3-4 PEN:0 CRT:5%",  "〈城壁〉余剰防御60%→盾",    "不抜の聖紋", "HP80%以上 被ダメ-40%"),
            new KitDef(ClassType.Berserker, "03", "HLW-03", "猛斧",       "ATK:5 DEF:1-2 PEN:4 CRT:10%", "〈猛り〉毎T攻+1 / 混乱+1",  "痛覚遮断剤", "HP1耐え→次T攻+10/+50%"),
            new KitDef(ClassType.Assassin,  "04", "HLW-04", "盗賊の短刀", "ATK:4 DEF:0 PEN:6-8 CRT:15%", "〈疾手〉5T攻+4 / 初手+1",   "仕込み刃",   "次T被ダメ0＆5倍反撃"),
        };

        // ── 公開状態 (Game2DGalleryScreen と同一規約) ──
        private static Game2DTicketSelectScreen _inst;
        private static bool _shown;
        private static int _endFrame = -1;

        /// <summary>初期装備選択チケット (または降下演出) を表示中か。</summary>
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
            if (FindObjectOfType<Game2DTicketSelectScreen>() != null) return;
            var mv = FindObjectOfType<Game2DMapView>(); if (mv == null) return;
            mv.gameObject.AddComponent<Game2DTicketSelectScreen>();
        }

        // ── 焼成済みチケットバッファ ──
        private sealed class BakedTicket
        {
            public byte[] px;       // TW * TH (IdxInk / IdxDark / IdxCream)
            public bool[] mask;     // TW * TH
            public bool[] halo;     // TW * TH (5px 膨張した黒縁マスク)
        }

        // ── 内部状態 ──
        private enum Mode { Off, Browse, Plunge }
        private Mode _mode = Mode.Off;
        private MeshRenderer _quad;
        private Texture2D _tex;
        private Color32[] _out;
        private MaterialPropertyBlock _mpb;
        private Game2DMapView _mv;

        private Action<ClassType> _onDecided;
        private Action _onCancelled;

        private BakedTicket[] _baked;
        private int _bakedCharGap = int.MinValue;
        private int _sel;
        private int _swapFrom = -1;
        private float _swapT;
        private float _fadeT;
        private float _idleT;
        private int _hoverZone = -1; // -1=none, 0..3=pill/stack, 10=stub, 20=esc

        // 降下演出用ワーク (ゼロアロケーション)
        private byte[] _bodyPx, _stubFront, _stubBack;
        private bool[] _bodyMask, _stubMask;
        private float _plungeT;
        private bool _sfxImpactPlayed, _sfxRollPlayed;
        private float _diveZAcc;
        private Game2DLoadingScreen.DieMat3 _dieRot;
        private float _wx, _wy, _wz;
        private float _wxLoad, _wyLoad, _wzLoad;
        private float _yLipFar, _szLipFar, _dieYLipFar;

        private const int GridNu = 12, GridNv = 18;
        private readonly float[] _gScrX = new float[(GridNu + 1) * (GridNv + 1)];
        private readonly float[] _gScrY = new float[(GridNu + 1) * (GridNv + 1)];
        private readonly float[] _gZ    = new float[(GridNu + 1) * (GridNv + 1)];
        private readonly float[] _zbuf  = new float[W * H];

        private readonly Vector2[] _projVerts = new Vector2[8];
        private readonly bool[] _faceVis = new bool[6];
        private readonly float[] _faceNz = new float[6];

        // 放射流線 & 深淵塵粒子 (固定シード決定論的生成・ラン乱数を消費しない)
        private const int NRad = 34;
        private float[] _radAng, _radZ0, _radR0;
        private bool[] _radBright;

        private void Awake()
        {
            _inst = this;
            InitRadialParticles();
            PrecomputeFarLip();
        }

        private void OnDisable()
        {
            if (_inst == this && _shown) CloseInternal(false);
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
        }

        private void OnDestroy()
        {
            if (_inst == this) { if (_shown) CloseInternal(false); _inst = null; _shown = false; }
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
            if (_tex != null) Destroy(_tex);
            if (_quad != null)
            {
                if (_quad.sharedMaterial != null && _quad.sharedMaterial.name == "Game2DTicketBlend")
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

        /// <summary>初期装備チケット選択画面を開く。 開けなければ false。</summary>
        public static bool Open(Action<ClassType> onDecided, Action onCancelled)
        {
            if (_inst == null) { Attach(); if (_inst == null) _inst = FindObjectOfType<Game2DTicketSelectScreen>(); }
            var s = _inst;
            if (s == null || _shown || Game2DModal.Active || Game2DBoot.Busy || !CanOpen() || !s.EnsureQuad()) return false;

            s.EnsureBuffers();
            s.EnsureBakedTickets();
            s._onDecided = onDecided;
            s._onCancelled = onCancelled;
            s._sel = Mathf.Clamp((int)GameManager.SelectedClass, 0, Kits.Length - 1);
            s._swapFrom = -1;
            s._swapT = 0f;
            s._fadeT = 0f;
            s._idleT = 0f;
            s._hoverZone = -1;
            s._mode = Mode.Browse;
            _shown = true;

            SpriteButton.LockInput(s);
            Game2DModal.LockScreenInput(s);
            s.SetBlend();
            s.RenderBrowseFrame();
            s.UploadTexture();
            s.ApplyFade(0f);
            s._quad.enabled = true;
            return true;
        }

        public static void CloseImmediate()
        {
            if (_inst != null && _shown) _inst.CloseInternal(false);
        }

        private void CloseInternal(bool invokeCancelled)
        {
            if (!_shown) return;
            _shown = false;
            _mode = Mode.Off;
            _endFrame = Time.frameCount;
            if (_quad != null) _quad.enabled = false;
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
            var cancel = _onCancelled;
            _onDecided = null;
            _onCancelled = null;
            if (invokeCancelled) cancel?.Invoke();
        }

        private void EnsureBuffers()
        {
            if (_tex == null)
            {
                _tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    name = "Game2DTicketSelect"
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

            var go = new GameObject("TicketSelectPlotQuad") { layer = Mathf.Max(0, layer) };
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
            _quad.sharedMaterial = sh != null ? new Material(sh) { name = "Game2DTicketBlend" } : src.sharedMaterial;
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
        //  メインループ (入力・シャッフル・降下遷移)
        // ======================================================================

        private void Update()
        {
            if (!_shown) return;
            if (_mode == Mode.Browse && !CanOpen()) { CloseInternal(false); return; }

            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            if (_mode == Mode.Browse)
            {
                if (_bakedCharGap != Game2DJpFont.CharGap) EnsureBakedTickets();

                if (_fadeT < EnterFadeSec)
                {
                    _fadeT += dt;
                    ApplyFade(_fadeT / EnterFadeSec);
                }

                _idleT += dt;
                if (_swapFrom >= 0)
                {
                    _swapT += dt;
                    if (_swapT >= SwapDurSec) { _swapFrom = -1; _swapT = 0f; }
                }

                if (!Game2DModal.WindowActive && !Game2DTutorial.Blocking)
                    HandleBrowseInput();

                if (_mode == Mode.Browse)
                {
                    RenderBrowseFrame();
                    UploadTexture();
                }
            }
            else if (_mode == Mode.Plunge)
            {
                UpdatePlunge(dt);
            }
        }

        private void HandleBrowseInput()
        {
            // Esc で戻る
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Game2DSfx.Play("ui_close");
                CloseInternal(true);
                return;
            }

            // キーボード切替 (左右 / 上下 / 1〜4)
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
                SelectKit((_sel + 1) % Kits.Length);
            else if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
                SelectKit((_sel + Kits.Length - 1) % Kits.Length);
            else if (Input.GetKeyDown(KeyCode.Alpha1)) SelectKit(0);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) SelectKit(1);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) SelectKit(2);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) SelectKit(3);
            else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                BeginPlunge();
                return;
            }

            // マウスホイール切替
            bool ready = _fadeT >= EnterFadeSec * 0.6f;
            if (ready)
            {
                float wheel = Input.mouseScrollDelta.y;
                if (wheel > 0.1f) SelectKit((_sel + Kits.Length - 1) % Kits.Length);
                else if (wheel < -0.1f) SelectKit((_sel + 1) % Kits.Length);
            }

            // ポインタ判定 (湾曲補正済み 480×270 dot)
            int hit = -1;
            if (_mv != null && Game2DPointer.TryLcdDot(_mv.screen, out Vector2 pt))
            {
                float px = pt.x, py = pt.y;
                // 1) 右上 ESC 戻る
                if (px >= 412f && px <= 476f && py >= 4f && py <= 24f) hit = 20;
                // 2) 右側黒半券 (潜航 / ENTER)
                else if (px >= HeroX + PerfX && px <= HeroX + TW && py >= HeroY && py <= HeroY + TH) hit = 10;
                // 3) 下部 #01..#04 ピル
                else if (py >= 234f && py <= 258f)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        float cx = 152f + i * 60f;
                        if (px >= cx - 24f && px <= cx + 24f) { hit = i; break; }
                    }
                }
                // 4) 背後に重なるチケット束の左縁 (手前から優先判定)
                if (hit < 0)
                {
                    for (int slot = 2; slot >= 0; slot--)
                    {
                        int kitIdx = (_sel + (3 - slot)) % 4;
                        float bx = DeckX0 + slot * DeckDx;
                        float by = DeckY0 + slot * DeckDy;
                        bool inRect = px >= bx && px <= bx + BgW && py >= by && py <= by + BgH;
                        bool inFront = px >= HeroX && px <= HeroX + TW && py >= HeroY && py <= HeroY + TH;
                        if (inRect && !inFront) { hit = kitIdx; break; }
                    }
                }

                if (hit != _hoverZone)
                {
                    _hoverZone = hit;
                    if (hit >= 0) Game2DSfx.Play("ui_hover", 0.55f);
                }

                if (ready && Input.GetMouseButtonDown(0))
                {
                    if (hit == 20)
                    {
                        Game2DSfx.Play("ui_close");
                        CloseInternal(true);
                    }
                    else if (hit == 10)
                    {
                        BeginPlunge();
                    }
                    else if (hit >= 0 && hit < 4)
                    {
                        SelectKit(hit);
                    }
                }
            }
            else
            {
                _hoverZone = -1;
            }
        }

        private void SelectKit(int nextIdx)
        {
            if (nextIdx == _sel || nextIdx < 0 || nextIdx >= Kits.Length) return;
            _swapFrom = _sel;
            _sel = nextIdx;
            _swapT = 0f;
            Game2DSfx.Play("ui_tab");
        }

        // ======================================================================
        //  半券切離 → 高所投げ入れダイス → 第 1 層ロード無中断引き継ぎ
        // ======================================================================

        private void BeginPlunge()
        {
            _mode = Mode.Plunge;
            _plungeT = 0f;
            _diveZAcc = 0f;
            _sfxImpactPlayed = false;
            _sfxRollPlayed = false;
            ApplyFade(1f);

            // 選択中チケットに検札パンチ穴を空け、クリーム本券と黒半券へ分離
            BuildSplitBuffers(_sel);

            // 3×3 ワールド回転行列 & 角速度初期化 (符号反転ゼロでそのまま第 1 層ロード回転へ減衰接続)
            float wLoad = Mathf.PI * 2f / Game2DLoadingScreen.DieRevPeriod;
            _wxLoad = -wLoad;
            _wyLoad = +wLoad;
            _wzLoad = +0.18f * wLoad;
            _dieRot = Game2DLoadingScreen.DieMat3.RotXYZ(0.45f, 0.38f, 0.10f);
            _wx = -14.8f;
            _wy = 1.4f;
            _wz = 0.25f;

            Game2DSfx.PlayOrFallback("ticket_tear", "decide");
            RenderPlungeFrame(0f);
            UploadTexture();
        }

        private void UpdatePlunge(float dt)
        {
            _plungeT += dt;

            if (_plungeT >= THandoff)
            {
                // ラン開始直前にダイスの現在角度・角速度を Game2DLoadingScreen へ渡す
                var chosen = Kits[_sel].cls;
                GameManager.SelectedClass = chosen;
                Game2DLoadingScreen.PrepareDieHandoff(_dieRot, _wxLoad, _wyLoad, _wzLoad, 0.65f);

                var decide = _onDecided;
                _onDecided = null;
                _onCancelled = null;

                // ここで StartNewRun() → Game2DLoadingScreen.Play() が同期発火して LoadingPlotQuad が点灯する
                decide?.Invoke(chosen);
                Game2DLoadingScreen.ClearDieHandoff();

                // ロード画面へ主導権を渡して即終了 (次フレームから LoadingPlotQuad が全く同じダイスを描画)
                CloseInternal(false);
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
            ClearOut(Ink);
            float t = _plungeT;

            // 0) 検札パンチ瞬間 (0.00..0.11s): 穴の空いたチケットを一瞬見せてから切離
            if (t < TPunchEnd)
            {
                DrawBrowseBackground(_sel);
                BlitPunchedFrontTicket(_sel);
                DrawSelectorBar(_sel);
                return;
            }

            bool stubShow = false;
            float stCx = 240f, stCy = RunwayCy, stZ = RunwayZ;
            float stRx = RunwayRx, stRy = 0f, stRz = 0f;
            float stCurl = 0f, stCph = 0f, stAlpha = 1f;

            bool dieVisible = false;
            float dieX = 240f, dieY = 98f, dieSz = Game2DLoadingScreen.DieBaseSize;
            float streakInt = 0f, diveSpeed = 0f;

            if (t < TBeat1End)
            {
                // BEAT 1: クリーム本券が左へ退場し、黒半券が中央で奥行き滑走路状に寝る
                float p1 = Mathf.Clamp01((t - TPunchEnd) / (TBeat1End - TPunchEnd));
                float ease1 = p1 * p1 * (3f - 2f * p1);
                int bx = Mathf.RoundToInt(HeroX - Mathf.Pow(p1, 1.35f) * 390f);
                int by = Mathf.RoundToInt(HeroY - p1 * 18f);
                BlitSplitBody(bx, by);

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
                // BEAT 2: 高所投げ入れ落下 → 着地バウンド＆奥へ高速転がり ＋ 中盤から半券が下へ舞い＆Bayer 消滅
                dieVisible = true;
                if (t < TImpact)
                {
                    float uDrop = Mathf.Clamp01((t - TBeat1End) / (TImpact - TBeat1End));
                    float vPos = Mathf.Lerp(1.12f, 0.58f, uDrop);
                    stubShow = true;
                    stCx = 240f; stCy = RunwayCy; stZ = RunwayZ; stRx = RunwayRx;
                    stCurl = 0f; stCph = 2f; stAlpha = 1f;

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
                // BEAT 4: ゆったり単独降下 (半券は残っていれば最終フェード完了 → ダイスのみ (240, 98, 15.0) へ着地)
                float p4 = Mathf.Clamp01((t - TBeat2End) / (THandoff - TBeat2End));
                if (t < TStubGone)
                    ComputeStubPostImpact(t, 1f, out stubShow, out stCx, out stCy, out stZ, out stRx, out stRy, out stRz, out stCurl, out stCph, out stAlpha);

                float ease4 = 1f - Mathf.Pow(1f - p4, 2.2f);
                dieVisible = true;
                dieSz = Mathf.Lerp(_szLipFar, Game2DLoadingScreen.DieBaseSize, ease4);
                float driftEnv = Mathf.Pow(1f - p4, 1.7f);
                dieX = 240f + Mathf.Sin(p4 * Mathf.PI) * 4f * driftEnv;
                dieY = Mathf.Lerp(_dieYLipFar, Game2DLoadingScreen.DieCenterY, ease4);

                float drag = Mathf.Exp(-2.9f * dt);
                _wx = _wxLoad + (_wx - _wxLoad) * drag;
                _wy = _wyLoad + (_wy - _wyLoad) * drag;
                _wz = _wzLoad + (_wz - _wzLoad) * drag;
                if (dt > 0f)
                    _dieRot = Game2DLoadingScreen.DieMat3.Mul(Game2DLoadingScreen.DieMat3.RotXYZ(_wx * dt, _wy * dt, _wz * dt), _dieRot).Orthonormalize();

                // 終盤 0.25s で外周流線を静かに収束させ、第 1 層ロード画面の純黒へ滑らかに繋ぐ
                float tailOut = p4 > 0.78f ? 1f - (p4 - 0.78f) / 0.22f : 1f;
                diveSpeed = (0.42f + Mathf.Sin(p4 * Mathf.PI) * 0.48f) * tailOut;
                streakInt = (0.40f + Mathf.Sin(p4 * Mathf.PI) * 0.34f) * tailOut;
            }

            _diveZAcc += diveSpeed * dt;

            // 1) 外周の控えめな放射流線＆塵粒子 (半径 68px の静かな余白リングを厳守)
            if (streakInt > 0.03f) DrawDepthStreaks(streakInt);

            // 2) 3D 湾曲たわみ半券 (下方向カール退場 ＋ 4×4 Bayer ディザ消滅)
            if (stubShow && stAlpha > 0.02f)
                RenderFlutteringStub3D(stCx, stCy, stZ, stRx, stRy, stRz, stCurl, stCph, stAlpha);

            // 3) ライブ 3D ワイヤーフレームダイス (終盤 0.30s で Ticket Cream→Load Bone へ微細に馴染ませ)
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

        /// <summary>12×18 メッシュの 3D 湾曲紙レンダラ (表=黒半券・裏=クリーム紙面・Z バッファ自己遮蔽・4×4 Bayer ディザ対応)。</summary>
        private void RenderFlutteringStub3D(
            float cxScr, float cyScr, float zDist,
            float rx, float ry, float rz,
            float curlAmp, float curlPhase, float fadeAlpha)
        {
            const float hx = StubW * 0.5f;
            const float hy = TH * 0.5f;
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
                float v0 = (float)iv / GridNv;
                float v1 = (float)(iv + 1) / GridNv;
                int row0 = iv * stride, row1 = (iv + 1) * stride;
                for (int iu = 0; iu < GridNu; iu++)
                {
                    float u0 = (float)iu / GridNu;
                    float u1 = (float)(iu + 1) / GridNu;
                    int i00 = row0 + iu, i10 = row0 + iu + 1, i11 = row1 + iu + 1, i01 = row1 + iu;

                    RasterStubTri(_gScrX[i00], _gScrY[i00], _gZ[i00], u0, v0,
                                  _gScrX[i10], _gScrY[i10], _gZ[i10], u1, v0,
                                  _gScrX[i11], _gScrY[i11], _gZ[i11], u1, v1, doFade, fadeAlpha);
                    RasterStubTri(_gScrX[i00], _gScrY[i00], _gZ[i00], u0, v0,
                                  _gScrX[i11], _gScrY[i11], _gZ[i11], u1, v1,
                                  _gScrX[i01], _gScrY[i01], _gZ[i01], u0, v1, doFade, fadeAlpha);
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
            byte[] tex = isFront ? _stubFront : _stubBack;
            int swMax = StubW - 1, shMax = TH - 1;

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

        // ======================================================================
        //  閲覧画面＆物理カード束シャッフル描画
        // ======================================================================

        private void RenderBrowseFrame()
        {
            ClearOut(Ink);
            DrawTextOut("ESC 戻る", 470, 9, _hoverZone == 20 ? Cream : DarkCream, alignRight: true);

            bool pulse = ((int)(_idleT * 2.4f) & 1) == 0 || _hoverZone == 10;

            if (_swapFrom < 0)
            {
                DrawBrowseBackground(_sel);
                BlitBakedTicket(_sel, HeroX, HeroY, pulse);
                DrawSelectorBar(_sel);
                return;
            }

            // 物理カード束クロスシャッフル (前カードが右へ抜けて次カードが露出し、Z 順入替で背面スロットへ滑り込む)
            float u = Mathf.Clamp01(_swapT / SwapDurSec);
            float ease = u * u * (3f - 2f * u);
            int prevKi = _swapFrom, nextKi = _sel;
            int stay0 = (prevKi + 3) % 4;
            int stay1 = (prevKi + 2) % 4;
            if (stay0 == nextKi) stay0 = (prevKi + 1) % 4;
            if (stay1 == nextKi) stay1 = (prevKi + 1) % 4;
            float nextStartX = DeckX0 + 2 * DeckDx;
            float nextStartY = DeckY0 + 2 * DeckDy;

            if (u < 0.46f)
            {
                float pa = u / 0.46f;
                float ea = 1f - Mathf.Pow(1f - pa, 2.2f);
                DrawBgOutlineTicket(stay0, DeckX0 + DeckDx * (ease * 0.6f), DeckY0 + DeckDy * (ease * 0.6f));
                DrawBgOutlineTicket(stay1, DeckX0 + DeckDx + DeckDx * (ease * 0.6f), DeckY0 + DeckDy + DeckDy * (ease * 0.6f));
                BlitBakedTicket(nextKi, nextStartX + 6f * ea, nextStartY + 4f * ea, false);
                BlitBakedTicket(prevKi, HeroX + 148f * ea, HeroY + 14f * ea, false);
            }
            else
            {
                float pb = (u - 0.46f) / 0.54f;
                float eb = 1f - Mathf.Pow(1f - pb, 2.4f);
                float ox = Mathf.Lerp(HeroX + 148f, DeckX0, eb);
                float oy = Mathf.Lerp(HeroY + 14f, DeckY0, eb);
                if (pb < 0.72f) BlitBakedTicket(prevKi, ox, oy, false);
                else DrawBgOutlineTicket(prevKi, ox, oy);

                DrawBgOutlineTicket(stay0, DeckX0 + DeckDx * (0.6f + 0.4f * eb), DeckY0 + DeckDy * (0.6f + 0.4f * eb));
                DrawBgOutlineTicket(stay1, DeckX0 + DeckDx + DeckDx * (0.6f + 0.4f * eb), DeckY0 + DeckDy + DeckDy * (0.6f + 0.4f * eb));
                BlitBakedTicket(nextKi, Mathf.Lerp(nextStartX + 6f, HeroX, eb), Mathf.Lerp(nextStartY + 4f, HeroY, eb), pulse);
            }

            DrawSelectorBar(u >= 0.35f ? nextKi : prevKi);
        }

        private void DrawBrowseBackground(int frontKi)
        {
            for (int slot = 0; slot < 3; slot++)
            {
                int kitIdx = (frontKi + (3 - slot)) % 4;
                DrawBgOutlineTicket(kitIdx, DeckX0 + slot * DeckDx, DeckY0 + slot * DeckDy);
            }
        }

        private void DrawBgOutlineTicket(int ki, float fx, float fy)
        {
            int bx = Mathf.RoundToInt(fx), by = Mathf.RoundToInt(fy);
            FillRectOut(bx - 2, by - 2, BgW + 4, BgH + 4, Ink);
            Color32 col = (_hoverZone == ki) ? Cream : DarkCream;
            HLineOut(bx + 8, bx + BgW - 9, by, col);
            HLineOut(bx + 8, bx + BgW - 9, by + BgH - 1, col);
            VLineOut(bx, by + 8, by + BgH - 9, col);
            VLineOut(bx + BgW - 1, by + 8, by + BgH - 9, col);
            DrawTextOut(Kits[ki].no, bx + 4, by + 10, col);
        }

        private void DrawSelectorBar(int activeKi)
        {
            for (int i = 0; i < 4; i++)
            {
                int px = 152 + i * 60;
                string label = "#" + Kits[i].no;
                if (i == activeKi)
                {
                    FillRectOut(px - 22, 238, 44, 16, Cream);
                    DrawTextOut(label, px, 240, Ink, alignCenter: true);
                }
                else
                {
                    DrawTextOut(label, px, 240, _hoverZone == i ? Cream : DarkCream, alignCenter: true);
                }
            }
        }

        private void BlitBakedTicket(int ki, float fx, float fy, bool pulseArrow)
        {
            var bt = _baked[ki];
            int ox = Mathf.RoundToInt(fx), oy = Mathf.RoundToInt(fy);
            int x0 = Mathf.Max(0, ox), y0 = Mathf.Max(0, oy);
            int x1 = Mathf.Min(W, ox + TW), y1 = Mathf.Min(H, oy + TH);
            for (int y = y0; y < y1; y++)
            {
                int outRow = (H - 1 - y) * W;
                int srcRow = (y - oy) * TW;
                for (int x = x0; x < x1; x++)
                {
                    int si = srcRow + (x - ox);
                    if (bt.halo[si]) _out[outRow + x] = Ink;
                    if (bt.mask[si]) _out[outRow + x] = PalColor(bt.px[si]);
                }
            }
            // 「潜航 >」矢印のみライブ脈動 (+2px シフト)
            int arrowCx = ox + PerfX + 44 + 29 + (pulseArrow ? 2 : 0);
            int arrowCy = oy + 68;
            DrawArrow2xOut(arrowCx, arrowCy, Cream);
        }

        private void BlitPunchedFrontTicket(int ki)
        {
            BlitBakedTicket(ki, HeroX, HeroY, true);
            // 検札パンチ穴 (右端中央 r=11px) を純黒で打ち抜く
            int cx = HeroX + TW - 1, cy = HeroY + TH / 2;
            for (int dy = -11; dy <= 11; dy++)
                for (int dx = -11; dx <= 0; dx++)
                    if (dx * dx + dy * dy <= 121) SetOut(cx + dx, cy + dy, Ink);
        }

        private void BlitSplitBody(int ox, int oy)
        {
            int bw = PerfX + 1;
            int x0 = Mathf.Max(0, ox), y0 = Mathf.Max(0, oy);
            int x1 = Mathf.Min(W, ox + bw), y1 = Mathf.Min(H, oy + TH);
            for (int y = y0; y < y1; y++)
            {
                int outRow = (H - 1 - y) * W;
                int srcRow = (y - oy) * bw;
                for (int x = x0; x < x1; x++)
                {
                    int si = srcRow + (x - ox);
                    if (_bodyMask[si]) _out[outRow + x] = PalColor(_bodyPx[si]);
                }
            }
        }

        // ======================================================================
        //  4 枚チケットの事前焼成 (厳密 3 色・1px 外縁＋2×2px 内部密度統一)
        // ======================================================================

        private void EnsureBakedTickets()
        {
            _bakedCharGap = Game2DJpFont.CharGap;
            if (_baked == null) _baked = new BakedTicket[Kits.Length];
            for (int i = 0; i < Kits.Length; i++)
                _baked[i] = BakeTicket(i);
        }

        private static BakedTicket BakeTicket(int ki)
        {
            var buf = new byte[TW * TH];
            var mask = new bool[TW * TH];
            for (int i = 0; i < buf.Length; i++) { buf[i] = IdxCream; mask[i] = true; }

            // 右半券 = 黒地 + クリーム外縁 (1px ネイティブ)
            FillRectBuf(buf, TW, TH, PerfX, 0, StubW, TH, IdxInk);
            FillRectBuf(buf, TW, TH, PerfX, 0, StubW, 2, IdxCream);
            FillRectBuf(buf, TW, TH, PerfX, TH - 2, StubW, 2, IdxCream);
            FillRectBuf(buf, TW, TH, TW - 2, 0, 2, TH, IdxCream);

            // 四隅欠き (r=9) & ミシン目ノッチ (r=6)
            for (int y = 0; y < TH; y++)
            {
                int row = y * TW;
                for (int x = 0; x < TW; x++)
                {
                    bool cut =
                        x * x + y * y <= 81 ||
                        (x - (TW - 1)) * (x - (TW - 1)) + y * y <= 81 ||
                        x * x + (y - (TH - 1)) * (y - (TH - 1)) <= 81 ||
                        (x - (TW - 1)) * (x - (TW - 1)) + (y - (TH - 1)) * (y - (TH - 1)) <= 81 ||
                        (x - PerfX) * (x - PerfX) + y * y <= 36 ||
                        (x - PerfX) * (x - PerfX) + (y - (TH - 1)) * (y - (TH - 1)) <= 36;
                    if (cut) { mask[row + x] = false; buf[row + x] = IdxInk; continue; }

                    // 右半券四隅に沿うクリーム外弧 (r=9..11)
                    int dxR = x - (TW - 1);
                    int dTopR = dxR * dxR + y * y;
                    int dBotR = dxR * dxR + (y - (TH - 1)) * (y - (TH - 1));
                    if ((dTopR >= 81 && dTopR <= 121) || (dBotR >= 81 && dBotR <= 121))
                        buf[row + x] = IdxCream;
                }
            }

            // クリーム本券 1px 外縁ライン (暗クリーム)
            const int bx0 = 5, by0 = 5, bx1 = PerfX - 6, by1 = TH - 6;
            for (int x = bx0 + 8; x <= bx1 - 5; x++) { buf[by0 * TW + x] = IdxDark; buf[by1 * TW + x] = IdxDark; }
            for (int y = by0 + 8; y <= by1 - 8; y++) buf[y * TW + bx0] = IdxDark;
            for (int y = by0 + 5; y <= by1 - 5; y++) buf[y * TW + bx1] = IdxDark;
            // 左四隅＆ミシン目ノッチ内弧
            for (int y = by0; y <= by1; y++)
            {
                int row = y * TW;
                for (int x = bx0; x <= bx1; x++)
                {
                    float dL1 = x * x + y * y;
                    float dL2 = x * x + (y - (TH - 1)) * (y - (TH - 1));
                    if ((dL1 >= 182.25f && dL1 <= 219.04f) || (dL2 >= 182.25f && dL2 <= 219.04f))
                        buf[row + x] = IdxDark;
                    int dxP = x - PerfX;
                    float dP1 = dxP * dxP + y * y;
                    float dP2 = dxP * dxP + (y - (TH - 1)) * (y - (TH - 1));
                    if ((dP1 >= 90.25f && dP1 <= 116.64f) || (dP2 >= 90.25f && dP2 <= 116.64f))
                        buf[row + x] = IdxDark;
                }
            }

            // ミシン目 (2×3 ドット・6px 間隔)
            for (int py = 10; py < TH - 9; py += 6)
                FillRectBuf(buf, TW, TH, PerfX - 1, py, 2, 3, IdxCream);

            // 実データ解決 (ItemDatabase があれば武器名・数値・支給品名を最新 items.json から同期)
            var kit = Kits[ki];
            ResolveKitStrings(kit, out string weaponId, out string weaponName, out string statStr, out string supplyName);

            // ヘッダ & 唯一の黒アクセント [ NO.01 .. NO.04 ]
            DrawTextBuf(buf, TW, TH, "大穴降下証 // HOLLOW PASS", 16, 13, IdxDark, 1);
            FillRectBuf(buf, TW, TH, 214, 11, 56, 15, IdxInk);
            DrawTextBuf(buf, TW, TH, "NO." + kit.no, 242, 12, IdxCream, 1, alignCenter: true);
            FillRectBuf(buf, TW, TH, 14, 30, 256, 2, IdxDark);

            // 左: 案 1 締め込み角欠き印影枠 (76×80・厳密 2×2 ドット) ＋ 64×64 武器ベタ塗りシルエット
            const int wcx = 54, wcy = 80;
            const int px0 = 16, py0 = 40, px1 = 92, py1 = 120;
            FillRectBuf(buf, TW, TH, px0 + 6, py0, (px1 - 4) - (px0 + 6), 2, IdxDark);
            FillRectBuf(buf, TW, TH, px0 + 6, py1, (px1 - 4) - (px0 + 6), 2, IdxDark);
            FillRectBuf(buf, TW, TH, px0, py0 + 6, 2, (py1 - 4) - (py0 + 6), IdxDark);
            FillRectBuf(buf, TW, TH, px1, py0 + 6, 2, (py1 - 4) - (py0 + 6), IdxDark);
            int[] cxC = { px0, px1, px0, px1 }, cyC = { py0, py0, py1, py1 }, sxC = { 1, -1, 1, -1 }, syC = { 1, 1, -1, -1 };
            for (int c = 0; c < 4; c++)
            {
                FillRectBuf(buf, TW, TH, cxC[c] + 4 * sxC[c], cyC[c] + 2 * syC[c], 2, 2, IdxDark);
                FillRectBuf(buf, TW, TH, cxC[c] + 4 * sxC[c], cyC[c] + 4 * syC[c], 2, 2, IdxDark);
                FillRectBuf(buf, TW, TH, cxC[c] + 2 * sxC[c], cyC[c] + 4 * syC[c], 2, 2, IdxDark);
            }
            for (int tx = px0 + 10; tx < px1 - 8; tx += 6)
            {
                FillRectBuf(buf, TW, TH, tx, py0 + 5, 2, 2, IdxDark);
                FillRectBuf(buf, TW, TH, tx, py1 - 5, 2, 2, IdxDark);
            }
            DrawDiamond2xBuf(buf, TW, TH, wcx, py0 + 1, 2, IdxDark, fill: true);
            DrawDiamond2xBuf(buf, TW, TH, wcx, py1 + 1, 2, IdxDark, fill: true);

            // 武器シルエット (32×32 → 2×2 ドット密度で 64×64 ベタ塗り 1 色)
            var icon = Game2DKit.ItemIcon(weaponId) ?? Game2DKit.ItemIcon(weaponName);
            if (icon != null && icon.px != null)
            {
                int ox = wcx - icon.w;
                int oy = wcy - icon.h;
                for (int iy = 0; iy < icon.h; iy++)
                    for (int ix = 0; ix < icon.w; ix++)
                        if (icon.px[iy * icon.w + ix].a > 64)
                            FillRectBuf(buf, TW, TH, ox + ix * 2, oy + iy * 2, 2, 2, IdxDark);
            }

            DrawTextBuf(buf, TW, TH, "支給装備", wcx, 126, IdxDark, 1, alignCenter: true);

            // 右テキスト欄 (すべて統一暗クリーム・最大幅でクリップ保護)
            const int txR = 104, maxTextW = 166;
            DrawTextBuf(buf, TW, TH, weaponName, txR, 39, IdxDark, 2);
            FillRectBuf(buf, TW, TH, txR, 67, maxTextW, 2, IdxDark);
            DrawTextBuf(buf, TW, TH, Game2DJpFont.Clip(statStr, maxTextW), txR, 76, IdxDark, 1);
            DrawTextBuf(buf, TW, TH, Game2DJpFont.Clip(kit.trait, maxTextW), txR, 94, IdxDark, 1);
            DrawTextBuf(buf, TW, TH, Game2DJpFont.Clip("SUPPLY: " + supplyName, maxTextW), txR, 113, IdxDark, 1);
            DrawTextBuf(buf, TW, TH, Game2DJpFont.Clip(kit.supplyDesc, maxTextW), txR, 127, IdxDark, 1);

            // 右側黒半券 (x=284..372, 幅 88px・厳密左右対称紋章)
            const int scx = PerfX + 44; // 328
            const int c0 = scx - 1;     // 327 (左右余白 19px ずつの厳密幾何中心)
            FillRectBuf(buf, TW, TH, c0 - 24, 16, 10, 2, IdxDark);
            FillRectBuf(buf, TW, TH, c0 + 16, 16, 10, 2, IdxDark);
            DrawDiamond2xBuf(buf, TW, TH, c0 - 10, 16, 1, IdxDark, fill: false);
            DrawDiamond2xBuf(buf, TW, TH, c0,      16, 2, IdxCream, fill: true);
            DrawDiamond2xBuf(buf, TW, TH, c0 + 10, 16, 1, IdxDark, fill: false);

            DrawTextBuf(buf, TW, TH, kit.serial, scx, 28, IdxDark, 1, alignCenter: true);
            FillRectBuf(buf, TW, TH, PerfX + 12, 44, StubW - 24, 2, IdxDark);

            // 「潜航」 2× 文字 (右の '>' 矢印はライブ脈動させるため Blit 時に重ね描き)
            DrawTextBuf(buf, TW, TH, "潜航", scx - 6, 56, IdxCream, 2, alignCenter: true);

            // 反転クリーム ENTER バッジ
            FillRectBuf(buf, TW, TH, PerfX + 14, 89, StubW - 28, 15, IdxCream);
            DrawTextBuf(buf, TW, TH, "ENTER", scx, 90, IdxInk, 1, alignCenter: true);
            DrawTextBuf(buf, TW, TH, "半券切離", scx, 113, IdxDark, 1, alignCenter: true);
            DrawTextBuf(buf, TW, TH, "#" + kit.no + " / 04", scx, 127, IdxCream, 1, alignCenter: true);

            // 5px 黒縁ハローマスクを生成 (カード重なり時の紙厚表現)
            var halo = (bool[])mask.Clone();
            var tmp = new bool[TW * TH];
            for (int iter = 0; iter < 5; iter++)
            {
                Array.Copy(halo, tmp, halo.Length);
                for (int y = 0; y < TH; y++)
                {
                    int row = y * TW;
                    for (int x = 0; x < TW; x++)
                    {
                        if (!halo[row + x]) continue;
                        if (x > 0) tmp[row + x - 1] = true;
                        if (x + 1 < TW) tmp[row + x + 1] = true;
                        if (y > 0) tmp[row - TW + x] = true;
                        if (y + 1 < TH) tmp[row + TW + x] = true;
                    }
                }
                Array.Copy(tmp, halo, halo.Length);
            }

            return new BakedTicket { px = buf, mask = mask, halo = halo };
        }

        private static void ResolveKitStrings(in KitDef kit, out string weaponId, out string weaponName, out string statStr, out string supplyName)
        {
            weaponId = ClassStarter.GetWeaponId(kit.cls);
            weaponName = kit.weaponNameFallback;
            statStr = kit.statsFallback;
            supplyName = kit.supplyFallback;

            var db = ItemDatabase.Instance;
            if (db == null) return;

            var w = db.GetItem(weaponId);
            if (w != null)
            {
                if (!string.IsNullOrEmpty(w.displayName)) weaponName = w.displayName;
                string defS = FormatStep(w.defense);
                string penS = FormatStep(w.armorPen);
                statStr = "ATK:" + w.attackPower + " DEF:" + defS + " PEN:" + penS + " CRT:" + Mathf.RoundToInt(w.critRatePct) + "%";
            }

            var s = db.GetItem(ClassStarter.GetConsumableId(kit.cls));
            if (s != null && !string.IsNullOrEmpty(s.displayName)) supplyName = s.displayName;
        }

        private static string FormatStep(int[] arr)
        {
            if (arr == null || arr.Length == 0) return "0";
            if (arr.Length == 1 || arr[0] == arr[1]) return arr[0].ToString();
            return arr[0] + "-" + arr[1];
        }

        private void BuildSplitBuffers(int ki)
        {
            var bt = _baked[ki];
            int bw = PerfX + 1;
            if (_bodyPx == null || _bodyPx.Length != bw * TH)
            {
                _bodyPx = new byte[bw * TH];
                _bodyMask = new bool[bw * TH];
                _stubFront = new byte[StubW * TH];
                _stubBack = new byte[StubW * TH];
                _stubMask = new bool[StubW * TH];
            }

            for (int y = 0; y < TH; y++)
            {
                int srcRow = y * TW;
                int bRow = y * bw;
                int sRow = y * StubW;
                for (int x = 0; x < bw; x++)
                {
                    _bodyPx[bRow + x] = bt.px[srcRow + x];
                    _bodyMask[bRow + x] = bt.mask[srcRow + x];
                }
                if (((y / 3) & 1) == 1)
                {
                    _bodyMask[bRow + PerfX - 1] = false;
                    _bodyMask[bRow + PerfX] = false;
                }

                for (int x = 0; x < StubW; x++)
                {
                    int gx = PerfX + x;
                    bool punched = (gx - (TW - 1)) * (gx - (TW - 1)) + (y - TH / 2) * (y - TH / 2) <= 121;
                    _stubFront[sRow + x] = punched ? IdxInk : bt.px[srcRow + gx];
                    _stubMask[sRow + x] = !punched && bt.mask[srcRow + gx];
                }
                if (((y / 3) & 1) == 0) { _stubMask[sRow] = false; _stubMask[sRow + 1] = false; }
                if (y >= 8 && y < TH - 8) { _stubFront[sRow] = IdxCream; _stubFront[sRow + 1] = IdxCream; }
            }

            // 切離時の半券上へ静的な '>' 矢印も焼き込んでおく
            DrawArrow2xBuf(_stubFront, StubW, TH, 44 + 29 + 2, 68, IdxCream);

            // 半券裏面 (温クリーム紙面＋中央ダイヤ紋章)
            for (int i = 0; i < _stubBack.Length; i++) _stubBack[i] = IdxCream;
            for (int x = 8; x < StubW - 8; x++)
            {
                _stubBack[5 * StubW + x] = IdxDark;
                _stubBack[(TH - 6) * StubW + x] = IdxDark;
            }
            DrawDiamond2xBuf(_stubBack, StubW, TH, StubW / 2 - 1, TH / 2, 4, IdxDark, fill: false);
        }

        // ======================================================================
        //  低レベルピクセル描画プリミティブ
        // ======================================================================

        private static Color32 PalColor(byte idx) => idx == IdxCream ? Cream : (idx == IdxDark ? DarkCream : Ink);

        private void ClearOut(Color32 c)
        {
            for (int i = 0; i < _out.Length; i++) _out[i] = c;
        }

        private void SetOut(int x, int y, Color32 c)
        {
            if (x >= 0 && x < W && y >= 0 && y < H) _out[(H - 1 - y) * W + x] = c;
        }

        private void FillRectOut(int x, int y, int w, int h, Color32 c)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(W, x + w), y1 = Mathf.Min(H, y + h);
            for (int yy = y0; yy < y1; yy++)
            {
                int row = (H - 1 - yy) * W;
                for (int xx = x0; xx < x1; xx++) _out[row + xx] = c;
            }
        }

        private void HLineOut(int x0, int x1, int y, Color32 c)
        {
            if (y < 0 || y >= H) return;
            int a = Mathf.Max(0, Mathf.Min(x0, x1)), b = Mathf.Min(W - 1, Mathf.Max(x0, x1));
            int row = (H - 1 - y) * W;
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

        private static void FillRectBuf(byte[] buf, int bw, int bh, int x, int y, int w, int h, byte col)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(bw, x + w), y1 = Mathf.Min(bh, y + h);
            for (int yy = y0; yy < y1; yy++)
            {
                int row = yy * bw;
                for (int xx = x0; xx < x1; xx++) buf[row + xx] = col;
            }
        }

        private static void DrawDiamond2xBuf(byte[] buf, int bw, int bh, int cx, int cy, int rDots, byte col, bool fill)
        {
            for (int dy = -rDots; dy <= rDots; dy++)
            {
                int rem = rDots - Mathf.Abs(dy);
                if (fill)
                {
                    for (int dx = -rem; dx <= rem; dx++)
                        FillRectBuf(buf, bw, bh, cx + dx * 2, cy + dy * 2, 2, 2, col);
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
                Game2DJpFont.Draw((px, py) =>
                {
                    if (px >= 0 && px < bw && py >= 0 && py < bh) buf[py * bw + px] = col;
                }, s, x, y);
            }
            else
            {
                int ox = x;
                Game2DJpFont.Draw((px, py) =>
                {
                    FillRectBuf(buf, bw, bh, ox + (px - ox) * scale, y + (py - y) * scale, scale, scale, col);
                }, s, ox, y);
            }
        }
    }
}
