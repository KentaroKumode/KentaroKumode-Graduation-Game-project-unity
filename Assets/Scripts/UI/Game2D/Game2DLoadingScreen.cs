using System.Collections.Generic;
using GameLoop;
using ItemSystem;
using MapSystem.FreeMove;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// ロード画面 (3-1d 案D: 厳密 2 色モノクロ章扉 / 蔵書票 + 60fps 回転 3D ワイヤーフレームダイス + 両端→中央接続ローディングバー)。
    /// ラン開始時 (職業選択の受理後) と、層を降りて次の航行に入る時に出す。<b>クリックか Space / Enter で進む</b> (時間では閉じない)。
    /// Tab キーで中央のヒントを次の項目へ切り替える。
    ///
    /// <para><b>入り・出のトランジション</b>: 液晶のドット単位の網目 (4×4 Bayer・Game2D/LoadingBlend) で置き換える。
    /// 層の演出の絵 (<see cref="Battle.FxLayerPreload.BeginLayer"/>) を裏で読み込み、完了するまでバーは接続直前で待機しクリックを受けない。</para>
    /// </summary>
    public class Game2DLoadingScreen : MonoBehaviour
    {
        public const int W = Game2DLayout.Width, H = Game2DLayout.Height;
        [Tooltip("入りのトランジション (直前の画面 → ロード画面) の長さ (秒)")] public float enterSeconds = 0.35f;
        [Tooltip("出のトランジション (ロード画面 → 地図) の長さ (秒)")] public float exitSeconds = 0.35f;
        [Tooltip("ローディングバーが中央へ接続するまでの長さ (秒)。 そのあとは完了表示のままクリックを待つ")] public float sweepSeconds = 3.5f;
        [Tooltip("コマの更新回数 (1 秒あたり)。 0 = 画面のフレームごと (既定 60fps 滑らか回転)")]
        public float fps = 0f;

        // 厳密 2 色モノクロ (温黒〜象牙白・有彩色ゼロ)
        private static readonly Color32
            Ink    = new Color32( 16,  14,  12, 255),
            Ghost  = new Color32( 32,  29,  25, 255),
            Faint  = new Color32( 56,  52,  46, 255),
            Sub    = new Color32( 92,  85,  74, 255),
            Mid    = new Color32(124, 115, 100, 255),
            Bone   = new Color32(206, 196, 174, 255),
            Bright = new Color32(244, 236, 214, 255);

        // 章扉・中央焦点アセンブリ座標
        private const int MidX = 240, DieY = 98, RingR = 28;
        private const int LeftBarX0 = 54, LeftBarX1 = MidX - RingR;       // 54 .. 212
        private const int RightBarX0 = MidX + RingR, RightBarX1 = 426;    // 268 .. 426
        private const int TitleY = 34, TipHeadY = 146, TipBodyY = 166, TipMaxW = 320, TipStepY = 15;
        private const int FootY = 228, FootLeftX = 30, FootRightX = 450;
        private const float DieSize = 15f, CamDist = 7.5f, RevPeriod = 7.0f;

        private readonly struct TipEntry
        {
            public readonly string head, body;
            public TipEntry(string head, string body) { this.head = head; this.body = body; }
        }

        /// <summary>遊び方のひとこと (見出しカテゴリ付き)。 実装で確かめた規則だけ・数字はコードの定数から。</summary>
        private static TipEntry[] BuildTips()
        {
            string poisonPct = (ItemSystem.PassiveSkills.StatusRegistry.Defs["poison"].dotMaxHpPer10kPerStack / 100f).ToString("0.##");
            return new[]
            {
                // ── 戦闘 ──
                new TipEntry("戦闘", "ターンの初めは、どのカードにも出目が挿さっていない。残す印を付けたカード以外は毎ターン入れ替わる。"),
                new TipEntry("戦闘", "防御のカードに出目を挿したぶんだけ、敵の攻撃を減らせる。予告の数字と見比べて置こう。"),
                new TipEntry("戦闘", "攻撃のカードに出目を1個も挿さないターンは、こちらから攻撃しない。"),
                new TipEntry("戦闘", "こちらの攻撃が先に当たる。相手を倒し切れるなら、防御を捨てて総攻撃を仕掛けよう。"),
                new TipEntry("戦闘", "敵の攻撃は、出目を挿す前に確定値で予告される。よく見て計画を立てよう。"),
                new TipEntry("戦闘", "敵の攻撃は、ターンが進むと段階的に強くなる。長引くほど苦しい。"),
                new TipEntry("戦闘", "充電のカードに挿した出目の合計だけ充電が溜まる。上限は" + CombatSystem.CombatManager.ChargeMax + "。"),
                new TipEntry("戦闘", "充電を払うと、出目を挿す前にダイスを全部振り直せる。費用は「ダイスの数×その戦闘で何回目か」。"),
                new TipEntry("戦闘", "防御は被ダメージを一定割合低下させる。積めば積むほど効率は徐々に低下する。"),
                new TipEntry("戦闘", "貫通ステータスは、敵の防御力を差し引く。高防御を持つ敵により有効だ。"),
                new TipEntry("戦闘", "振った3つの目に同じ目が2つ、または3つそろうと役が成立する。役は出目だけで自動で効く。"),
                // ── 状態異常 ──
                new TipEntry("状態異常", "毒はターンの始めに、1スタックあたり敵の最大HPの" + poisonPct + "%を削る。削るたびにスタックは半分に減る。"),
                new TipEntry("状態異常", "出血は毎ターン減り、多く重ねるほど減る量も増える。スタック数に制限はない。"),
                new TipEntry("状態異常", "臨界のメーターは攻撃のカードに挿した出目で溜まり、満ちるとその場で爆発して敵に大きなダメージが入る。"),
                // ── 航行 ──
                new TipEntry("航行", "移動は道でつながった隣の点へ1歩ずつ。1歩ごとに物資を使う。"),
                new TipEntry("航行", "着いた点は必ず起動する。道順を選ぶことは、どのマスを踏むかを選ぶこと。"),
                new TipEntry("航行", "一度使った点は、戻っても何も起きない。"),
                new TipEntry("航行", "測量は1ターンで、" + FreeMapParams.SurveyRange + "歩先までの点の種類と戦闘を地図に書き込む。物資は使わず、書き込んだ印はその層のあいだ消えない。"),
                new TipEntry("航行", "店と休憩は、どの層にも必ず1つずつある。よく探そう。"),
                new TipEntry("航行", "大穴から何かを取るたびに、層は不安定になる。崩れ始めると輪の外は嵐の中で、そこへ歩くたびにHPが減る。輪はボスの方へ縮んでいく。"),
                // ── 物資 ──
                new TipEntry("物資", "物資には上限がある。層に入った時や店で補給できる。"),
                new TipEntry("物資", "物資が0の間は、歩くたびにHPが減る。"),
                new TipEntry("物資", "物資は歩くほかに、戦闘から逃げる時や一部の選択肢でも減る。"),
                // ── 追跡者 ──
                new TipEntry("追跡者", "2層からは、縄張りを巡回する追跡者が現れる。"),
                new TipEntry("追跡者", "追跡者は縄張りの外へは出てこない。縄張りの点と道は、地図に赤く出ている。"),
                new TipEntry("追跡者", "縄張りの中には宝が1つある。宝の印は、層に入った時から見えている。"),
                new TipEntry("追跡者", "自分が1歩動くたびに、追跡者も動く。"),
                new TipEntry("追跡者", "縄張りの中で、追跡者と隣り合う点に来ると見つかる。"),
                new TipEntry("追跡者", "追跡者は、見えている範囲か測量で書き込んだ範囲にいる時だけ地図に出る。"),
                new TipEntry("追跡者", "追跡者は、しばらく追っても捕まえられなければ諦めて巡回に戻る。"),
                new TipEntry("追跡者", "縄張りの外へ出るか、" + FreeMapParams.QuietLose + "ターン隣に来られなければ、追跡者は見失って巡回に戻る。"),
                new TipEntry("追跡者", "囮罠はターンを使わずに置ける。近くの追跡者の気を引き、踏ませれば" + FreeMapParams.LureHoldTurns + "ターン止められる。"),
                new TipEntry("追跡者", "捕まると強敵との1戦になる。勝てばリターンは大きいが、常に危険な戦闘になる。"),
                new TipEntry("追跡者", "追跡者は種類毎に特性が違う。動き方をよく見よう。"),
                // ── 休憩と店 ──
                new TipEntry("休憩と店", "休憩では、HPの回復・武器の強化・カードの強化・山札からカードを抜く、のどれか1つを選べる。危なくなったら回復を優先しよう。"),
                new TipEntry("休憩と店", "強化素材は店でいつでも買える。一か所で大量に買い込むと徐々に値上がりする。"),
                new TipEntry("休憩と店", "秘宝を持てる数に上限は無い。大量の秘宝こそが勝利へのカギだ。"),
            };
        }

        // ── 3D ワイヤーフレームダイス定数 (毎フレームゼロアロケーション) ──

        /// <summary>右手系 3×3 回転行列 (チケット選択の高速転がり → 第 1 層ロード待機回転を符号反転・軸切替なしで連続引き継ぎ)。</summary>
        internal readonly struct DieMat3
        {
            public readonly float m00, m01, m02, m10, m11, m12, m20, m21, m22;
            public DieMat3(float m00, float m01, float m02, float m10, float m11, float m12, float m20, float m21, float m22)
            {
                this.m00 = m00; this.m01 = m01; this.m02 = m02;
                this.m10 = m10; this.m11 = m11; this.m12 = m12;
                this.m20 = m20; this.m21 = m21; this.m22 = m22;
            }

            public static DieMat3 RotXYZ(float rx, float ry, float rz)
            {
                float sx = Mathf.Sin(rx), cx = Mathf.Cos(rx);
                float sy = Mathf.Sin(ry), cy = Mathf.Cos(ry);
                float sz = Mathf.Sin(rz), cz = Mathf.Cos(rz);
                // Rz * Ry * Rx (既存 Rotate と完全一致の回転順)
                float a00 = cy * cz,              a01 = cz * sx * sy - cx * sz, a02 = cx * cz * sy + sx * sz;
                float a10 = cy * sz,              a11 = cx * cz + sx * sy * sz, a12 = cx * sy * sz - cz * sx;
                float a20 = -sy,                  a21 = cy * sx,                a22 = cx * cy;
                return new DieMat3(a00, a01, a02, a10, a11, a12, a20, a21, a22);
            }

            public static DieMat3 Mul(in DieMat3 a, in DieMat3 b) => new DieMat3(
                a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20, a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21, a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22,
                a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20, a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21, a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22,
                a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20, a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21, a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22);

            public Vector3 Transform(Vector3 v) => new Vector3(
                m00 * v.x + m01 * v.y + m02 * v.z,
                m10 * v.x + m11 * v.y + m12 * v.z,
                m20 * v.x + m21 * v.y + m22 * v.z);

            public DieMat3 Orthonormalize()
            {
                var c0 = new Vector3(m00, m10, m20).normalized;
                var c1 = new Vector3(m01, m11, m21);
                c1 = (c1 - Vector3.Dot(c0, c1) * c0).normalized;
                var c2 = Vector3.Cross(c0, c1);
                return new DieMat3(c0.x, c1.x, c2.x, c0.y, c1.y, c2.y, c0.z, c1.z, c2.z);
            }
        }

        internal const float DieCenterX = MidX, DieCenterY = DieY, DieBaseSize = DieSize, DieRevPeriod = RevPeriod;

        private static readonly float[] Bayer4 =
        {
             0f/16f,  8f/16f,  2f/16f, 10f/16f,
            12f/16f,  4f/16f, 14f/16f,  6f/16f,
             3f/16f, 11f/16f,  1f/16f,  9f/16f,
            15f/16f,  7f/16f, 13f/16f,  5f/16f,
        };

        private static bool _pendingHandedDie;
        private static DieMat3 _pendingRot;
        private static float _pendingWx, _pendingWy, _pendingWz, _pendingEnterSec;

        /// <summary>チケット選択の降下ダイスを次回のロード画面へ無中断で引き継ぐ (角度・角速度を完全継承し、背景クロームのみ 4×4 Bayer で立ち上げる)。</summary>
        internal static void PrepareDieHandoff(DieMat3 rot, float wx, float wy, float wz, float enterSec = 0.65f)
        {
            _pendingHandedDie = true;
            _pendingRot = rot;
            _pendingWx = wx; _pendingWy = wy; _pendingWz = wz;
            _pendingEnterSec = Mathf.Max(0.15f, enterSec);
        }

        internal static void ClearDieHandoff() => _pendingHandedDie = false;

        private static readonly Vector3[] CubeVerts =
        {
            new Vector3(-1f, -1f, -1f),
            new Vector3( 1f, -1f, -1f),
            new Vector3(-1f,  1f, -1f),
            new Vector3( 1f,  1f, -1f),
            new Vector3(-1f, -1f,  1f),
            new Vector3( 1f, -1f,  1f),
            new Vector3(-1f,  1f,  1f),
            new Vector3( 1f,  1f,  1f),
        };

        private readonly struct CubeEdge
        {
            public readonly int a, b, f0, f1;
            public CubeEdge(int a, int b, int f0, int f1) { this.a = a; this.b = b; this.f0 = f0; this.f1 = f1; }
        }

        // 面番号: 0=+Z(1), 1=-Z(6), 2=+X(2), 3=-X(5), 4=+Y(3), 5=-Y(4)
        private static readonly CubeEdge[] CubeEdges =
        {
            new CubeEdge(0, 1, 1, 5), new CubeEdge(2, 3, 1, 4),
            new CubeEdge(4, 5, 0, 5), new CubeEdge(6, 7, 0, 4),
            new CubeEdge(0, 2, 1, 3), new CubeEdge(1, 3, 1, 2),
            new CubeEdge(4, 6, 0, 3), new CubeEdge(5, 7, 0, 2),
            new CubeEdge(0, 4, 3, 5), new CubeEdge(1, 5, 2, 5),
            new CubeEdge(2, 6, 3, 4), new CubeEdge(3, 7, 2, 4),
        };

        private readonly struct CubeFace
        {
            public readonly Vector3 n, u, v;
            public readonly int val;
            public CubeFace(Vector3 n, Vector3 u, Vector3 v, int val) { this.n = n; this.u = u; this.v = v; this.val = val; }
        }

        private static readonly CubeFace[] CubeFaces =
        {
            new CubeFace(new Vector3( 0f,  0f,  1f), new Vector3( 1f, 0f,  0f), new Vector3(0f, 1f,  0f), 1),
            new CubeFace(new Vector3( 0f,  0f, -1f), new Vector3(-1f, 0f,  0f), new Vector3(0f, 1f,  0f), 6),
            new CubeFace(new Vector3( 1f,  0f,  0f), new Vector3( 0f, 0f, -1f), new Vector3(0f, 1f,  0f), 2),
            new CubeFace(new Vector3(-1f,  0f,  0f), new Vector3( 0f, 0f,  1f), new Vector3(0f, 1f,  0f), 5),
            new CubeFace(new Vector3( 0f,  1f,  0f), new Vector3( 1f, 0f,  0f), new Vector3(0f, 0f, -1f), 3),
            new CubeFace(new Vector3( 0f, -1f,  0f), new Vector3( 1f, 0f,  0f), new Vector3(0f, 0f,  1f), 4),
        };

        private const float PipOff = 0.46f;
        private static readonly Vector2[][] FacePips =
        {
            null,
            new[] { new Vector2(0f, 0f) },
            new[] { new Vector2(-PipOff, -PipOff), new Vector2(PipOff, PipOff) },
            new[] { new Vector2(-PipOff, -PipOff), new Vector2(0f, 0f), new Vector2(PipOff, PipOff) },
            new[] { new Vector2(-PipOff, -PipOff), new Vector2(PipOff, -PipOff), new Vector2(-PipOff, PipOff), new Vector2(PipOff, PipOff) },
            new[] { new Vector2(-PipOff, -PipOff), new Vector2(PipOff, -PipOff), new Vector2(0f, 0f), new Vector2(-PipOff, PipOff), new Vector2(PipOff, PipOff) },
            new[] { new Vector2(-PipOff, -PipOff), new Vector2(PipOff, -PipOff), new Vector2(-PipOff, 0f), new Vector2(PipOff, 0f), new Vector2(-PipOff, PipOff), new Vector2(PipOff, PipOff) },
        };

        /// <summary>出している間 (と、 飛ばしたフレーム) は true。 地図の操作がこれを見る。</summary>
        public static bool Blocking => _instanceActive || _endFrame == Time.frameCount;
        /// <summary>ロード画面が現在アクティブに表示中か（閉じたフレームは false。BGM 切替の 1 フレーム無音落ちを防ぐ）。</summary>
        public static bool Showing => _instanceActive;
        /// <summary>現在表示中のロード画面の層番号 (0 = 序層, 1 = 第1層, 2+ = 第2層以降)。非表示時は -1。</summary>
        public static int ActiveFloor { get; private set; } = -1;
        /// <summary>2 層以降への降下ロード画面か（1 層以下・序層・中断セーブ復帰時は false）。</summary>
        public static bool IsDescentLoad { get; private set; }
        /// <summary>2 層以降への降下ロードが開始された通算回数（単調増加）。新しい降下ロード突入の識別に使用する。</summary>
        public static int DescentSerial { get; private set; }

        /// <summary>指定の層番号・再開フラグが「2 層以降への降下ロード演出（bgm_floor_clear＋降下足音）」の対象か。</summary>
        public static bool IsDescentFloor(int currentFloor, bool isResume = false) => !isResume && currentFloor >= 2;

        /// <summary>2 層以降降下ロード中の落ち着いた足音のタイミング（正規化比率 0..1 × sweepSeconds・全 5 歩）。</summary>
        public static readonly float[] DescentStepFractions = { 0.16f, 0.33f, 0.50f, 0.67f, 0.84f };

        private static bool _instanceActive;
        private static int _endFrame = -1;

        private MeshRenderer _quad;
        private Texture2D _tex;
        private Color32[] _out;
        private RenderTexture _snap;
        private MaterialPropertyBlock _mpb;
        private enum Stage { Off, Enter, Show, Exit }
        private Stage _stage = Stage.Off;
        private float _stageT;
        private float _activeEnterSec;
        private bool _handedDie;
        private DieMat3 _dieRot;
        private float _dieWx, _dieWy, _dieWz;
        private bool _active;
        private float _t, _readyAt = -1f;
        private int _drawnStep = -1;
        private int _descentStepNext;
        private int _lastFloor = int.MinValue;
        private RunState _lastRun;
        private string _title;
        private TipEntry[] _tips;
        private int _tipIdx;
        private string _tipHead = "", _tip = "";

        // 3D ワイヤーフレームダイス作業バッファ (ゼロアロケーション)
        private readonly Vector2[] _projVerts = new Vector2[8];
        private readonly bool[] _faceVis = new bool[6];
        private readonly float[] _faceNz = new float[6];

        // テキスト・折り返しキャッシュ
        private readonly Dictionary<string, KitPix> _textCache = new Dictionary<string, KitPix>();
        private readonly Dictionary<string, List<string>> _lineCache = new Dictionary<string, List<string>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _instanceActive = false; _endFrame = -1; ActiveFloor = -1; IsDescentLoad = false; DescentSerial = 0; _pendingHandedDie = false; }

        /// <summary>シーンに無ければ付ける (地図の部品の隣)。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            if (FindObjectOfType<Game2DLoadingScreen>() != null) return;
            var mv = FindObjectOfType<Game2DMapView>(); if (mv == null) return;
            mv.gameObject.AddComponent<Game2DLoadingScreen>();
        }

        /// <summary>液晶に写す板: 地図の板を複製し、 同じ位置の少し手前 (カメラ寄り) に置く。 出していない間は消しておく。</summary>
        private bool EnsureQuad()
        {
            if (_quad != null) return true;
            var mv = FindObjectOfType<Game2DMapView>();
            if (mv == null || mv.plotQuad == null) return false;
            var src = mv.plotQuad;
            var go = new GameObject("LoadingPlotQuad") { layer = src.gameObject.layer };
            go.transform.SetParent(src.transform.parent, false);
            go.transform.localPosition = src.transform.localPosition + new Vector3(0, 0, -0.1f);
            go.transform.localRotation = src.transform.localRotation; go.transform.localScale = src.transform.localScale;
            go.AddComponent<MeshFilter>().sharedMesh = src.GetComponent<MeshFilter>().sharedMesh;
            _quad = go.AddComponent<MeshRenderer>(); _quad.enabled = false;
            var sh = Shader.Find("Game2D/LoadingBlend");
            _quad.sharedMaterial = sh != null ? new Material(sh) { name = "Game2DLoadingBlend" } : src.sharedMaterial;
            return true;
        }

        private void OnDestroy()
        {
            if (_tex != null) Destroy(_tex);
            if (_snap != null) { _snap.Release(); Destroy(_snap); }
            if (_quad != null) { if (_quad.sharedMaterial != null && _quad.sharedMaterial.name == "Game2DLoadingBlend") Destroy(_quad.sharedMaterial); Destroy(_quad.gameObject); }
            _active = false; _instanceActive = false; ActiveFloor = -1; IsDescentLoad = false; Game2DModal.UnlockScreenInput(this);
        }

        private GameManager _subscribed;

        private void OnDisable()
        {
            if (_subscribed != null) _subscribed.OnPhaseChanged -= OnPhaseChanged;
            _subscribed = null;
            if (_active) Stop(); else Game2DModal.UnlockScreenInput(this);
        }

        /// <summary>フェーズが変わった<b>その瞬間</b>に始める (次のフレームの Update では遅い)。</summary>
        private void OnPhaseChanged(GameManager.GamePhase _) => CheckStart();

        private void CheckStart()
        {
            var gm = GameManager.Instance;
            if (gm == null || GameHooks.BotDriving || Application.isBatchMode) return;
            var run = gm.Run;
            if (gm.CurrentPhase == GameManager.GamePhase.MapNavigation && run != null && (run != _lastRun || run.currentFloor != _lastFloor) && gm.FreeMap != null)
            {
                _lastRun = run; _lastFloor = run.currentFloor;
                Battle.FxLayerPreload.BeginLayer(run);
                Play(gm.FreeMap, LayerTitles.FloorLabel(run.currentFloor), run.currentFloor, gm.LastEntryWasResume);
            }
            if (gm.CurrentPhase == GameManager.GamePhase.Title) { _lastRun = null; _lastFloor = int.MinValue; }
        }

        private void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null) return;
            if (_subscribed != gm) { if (_subscribed != null) _subscribed.OnPhaseChanged -= OnPhaseChanged; gm.OnPhaseChanged += OnPhaseChanged; _subscribed = gm; }
            if (GameHooks.BotDriving || Application.isBatchMode) { if (_active) Stop(); return; }
            CheckStart();
            if (!_active) return;

            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            _t += dt; _stageT += dt;
            if (_handedDie)
                _dieRot = DieMat3.Mul(DieMat3.RotXYZ(_dieWx * dt, _dieWy * dt, _dieWz * dt), _dieRot).Orthonormalize();
            if (IsDescentLoad && _stage != Stage.Exit && _descentStepNext < DescentStepFractions.Length)
            {
                float stepAt = DescentStepFractions[_descentStepNext] * Mathf.Max(0.1f, sweepSeconds);
                if (_t >= stepAt)
                {
                    Game2DSfx.PlayDescentStep(_descentStepNext, DescentStepFractions.Length);
                    _descentStepNext++;
                }
            }
            bool press = Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return);
            switch (_stage)
            {
                case Stage.Enter:
                    if (_stageT >= _activeEnterSec) { _stage = Stage.Show; _stageT = 0f; }
                    break;
                case Stage.Show:
                    if (Input.GetKeyDown(KeyCode.Tab))
                    {
                        CycleTip();
                        Game2DSfx.Play("ui_click");
                    }
                    if (press && Ready)
                    {
                        GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                        _stage = Stage.Exit; _stageT = 0f;
                        Game2DSfx.Play("ui_confirm");
                    }
                    break;
                case Stage.Exit:
                    if (_stageT >= exitSeconds) { Stop(); return; }
                    break;
            }
            Draw();
            ApplyFade();
        }

        private void CycleTip()
        {
            if (_tips == null || _tips.Length == 0) _tips = BuildTips();
            _tipIdx = (_tipIdx + 1) % _tips.Length;
            _tipHead = _tips[_tipIdx].head;
            _tip = _tips[_tipIdx].body;
            _drawnStep = -1;
        }

        /// <summary>網目の割合を板へ入れる。 入り = 直前の画面からロード画面へ / 出 = ロード画面が抜けて後ろの地図へ。</summary>
        private void ApplyFade()
        {
            if (_quad == null) return;
            float fade = 1f; bool usePrev = false;
            if (_stage == Stage.Enter)
            {
                // ダイス引き継ぎ時はシェーダ側の静止スナップ補間を使わず、Draw() 内でクロームのみ Bayer 立ち上げ + ライブダイス前面描画する
                if (!_handedDie) { fade = Mathf.Clamp01(_stageT / Mathf.Max(0.01f, _activeEnterSec)); usePrev = _snap != null; }
            }
            else if (_stage == Stage.Exit) fade = 1f - Mathf.Clamp01(_stageT / Mathf.Max(0.01f, exitSeconds));
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _quad.GetPropertyBlock(_mpb);
            _mpb.SetFloat("_Fade", fade); _mpb.SetFloat("_UsePrev", usePrev ? 1f : 0f);
            _quad.SetPropertyBlock(_mpb);
        }

        private void EnsureBuffer()
        {
            if (_tex == null)
            {
                _tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DLoading" };
                _out = new Color32[W * H];
            }
        }

        private void Play(FreeMapSim sim, string title, int floor, bool isResume)
        {
            if (sim == null || !EnsureQuad()) return;
            _tips = BuildTips();
            _tipIdx = Random.Range(0, _tips.Length);       // 演出なので GameRng は使わない (ランの乱数を動かさない)
            _tipHead = _tips[_tipIdx].head;
            _tip = _tips[_tipIdx].body;
            _title = FormatTitle(title);
            _t = 0f; _readyAt = -1f; _drawnStep = -1; _active = true; _instanceActive = true;
            ActiveFloor = floor;
            IsDescentLoad = IsDescentFloor(floor, isResume);
            if (IsDescentLoad) DescentSerial++;
            _descentStepNext = 0;
            _stage = Stage.Enter; _stageT = 0f;
            if (_pendingHandedDie)
            {
                _handedDie = true;
                _dieRot = _pendingRot;
                _dieWx = _pendingWx; _dieWy = _pendingWy; _dieWz = _pendingWz;
                _activeEnterSec = _pendingEnterSec;
                _pendingHandedDie = false;
            }
            else
            {
                _handedDie = false;
                _activeEnterSec = Mathf.Max(0.01f, enterSeconds);
            }
            Game2DModal.LockScreenInput(this);
            EnsureBuffer();
            if (!_handedDie) SnapshotLcd();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _quad.GetPropertyBlock(_mpb);
            _mpb.SetTexture("_MainTex", _tex);
            if (!_handedDie && _snap != null) _mpb.SetTexture("_PrevTex", _snap);
            _mpb.SetVector("_Dots", new Vector4(W, H, 0, 0));
            _quad.SetPropertyBlock(_mpb);
            _quad.enabled = true;
            Draw();
            ApplyFade();
            if (!_handedDie) Game2DSfx.Play("gui_out");
        }

        private static string FormatTitle(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            if (raw == "序層") return "序 層";
            return raw;
        }

        /// <summary>直前の画面を写し取る: 液晶の RT を GPU の中だけで写す (CPU へ読み出さない = 止まらない)。</summary>
        private void SnapshotLcd()
        {
            var lcd = FindObjectOfType<UI.Lcd.LcdScreen>();
            var src = lcd != null ? lcd.Texture : null;
            if (src == null) return;
            if (_snap == null || _snap.width != src.width || _snap.height != src.height)
            {
                if (_snap != null) { _snap.Release(); Destroy(_snap); }
                _snap = new RenderTexture(src.width, src.height, 0, RenderTextureFormat.ARGB32) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DLoadingPrev" };
                _snap.Create();
            }
            Graphics.Blit(src, _snap);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[実機の確認用・2026-11-14] 出ているロード画面をすぐ閉じる (<c>UI.Game2D.Battle.QaBattle</c> が戦闘へ直接入る時)。</summary>
        public static void QaDismiss() { foreach (var s in FindObjectsOfType<Game2DLoadingScreen>()) if (s._active) s.Stop(); }

        /// <summary>[PlayMode QA 用] 現在の描画テクスチャを返す。</summary>
        public Texture2D QaTexture => _tex;

        /// <summary>[PlayMode QA 用] 任意の層・経過秒数でロード画面プレビューを表示・描画する。</summary>
        public static void QaShowPreview(int floor = 3, float t = 1.5f, bool ready = false)
        {
            var s = FindObjectOfType<Game2DLoadingScreen>();
            if (s == null) return;
            if (!s.EnsureQuad()) return;
            s._tips = BuildTips();
            s._tipIdx = 0;
            s._tipHead = s._tips[0].head;
            s._tip = s._tips[0].body;
            s._title = FormatTitle(LayerTitles.FloorLabel(floor));
            s._t = ready ? Mathf.Max(t, s.sweepSeconds + 0.15f) : t;
            s._readyAt = ready ? s.sweepSeconds : -1f;
            s._drawnStep = -1;
            s._active = true;
            _instanceActive = true;
            ActiveFloor = floor;
            IsDescentLoad = false;
            s._stage = Stage.Show;
            s._stageT = 0f;
            s.EnsureBuffer();
            if (s._mpb == null) s._mpb = new MaterialPropertyBlock();
            s._quad.GetPropertyBlock(s._mpb);
            s._mpb.SetTexture("_MainTex", s._tex);
            s._mpb.SetVector("_Dots", new Vector4(W, H, 0, 0));
            s._quad.SetPropertyBlock(s._mpb);
            s._quad.enabled = true;
            s.Draw();
            s.ApplyFade();
        }
#endif

        private void Stop()
        {
            _active = false; _instanceActive = false; _endFrame = Time.frameCount; _stage = Stage.Off;
            ActiveFloor = -1; IsDescentLoad = false; _descentStepNext = DescentStepFractions.Length;
            Game2DModal.UnlockScreenInput(this);
            if (_quad != null) _quad.enabled = false;
        }

        // ── 描画 (案D: 厳密 2 色モノクロ章扉 + 回転 3D ワイヤーフレームダイス + 両端→中央接続バー) ──

        private void Draw()
        {
            float tt = _t;
            if (fps > 0f)
            {
                int step = (int)(_t * fps);
                if (step == _drawnStep) return;
                _drawnStep = step; tt = step / fps;
            }

            // 1) 純黒温調 (Ink) で全画面クリア
            for (int i = 0; i < _out.Length; i++) _out[i] = Ink;

            // 2) 章扉 / 蔵書票フレーム (1px 外枠 + 4 隅ブラケット＆内点)
            DrawBookplateFrame();

            // 3) 上部中央: 2× 層タイトル (スポイラー無し・ストーム表示無し)
            if (!string.IsNullOrEmpty(_title))
                JpLargeCentered(_title, MidX, TitleY, 2, 1, Bone);

            // 4) 進捗・完了状態
            float raw = Mathf.Clamp01(tt / Mathf.Max(0.1f, sweepSeconds));
            float prog = 1f - Mathf.Pow(1f - raw, 1.35f);
            bool ready = tt >= sweepSeconds && !Battle.FxLayerPreload.Busy;
            if (raw >= 1f && Battle.FxLayerPreload.Busy) prog = Mathf.Min(prog, 0.96f);
            if (ready)
            {
                prog = 1f;
                if (_readyAt < 0f) _readyAt = tt;
            }

            // 5) 中央焦点アセンブリ: 両端→中央接続バー + 中央リング + 完了パーティクル輪
            DrawLoadingBarsAndRing(tt, prog, ready);

            // 6) 中央ヒントブロック (カテゴリ見出し + 中央揃え折り返し本文)
            DrawTipBlock();

            // 7) 下部年代記フットノート (左: ラン要約 / 右: 固定位置 LOADING... または クリックで進む + Tab 次のヒント)
            DrawBottomFootnote(tt, ready);

            // 7.5) ダイス引き継ぎ時の入り (Stage.Enter): 背景クロームのみ 4×4 Bayer で立ち上げ、ライブダイスはその上に 100% 不透明で無中断描画
            if (_handedDie && _stage == Stage.Enter)
            {
                float ef = Mathf.Clamp01(_stageT / Mathf.Max(0.01f, _activeEnterSec));
                for (int y = 0; y < H; y++)
                {
                    int rowBase = (H - 1 - y) * W;
                    int by = (y & 3) * 4;
                    for (int x = 0; x < W; x++)
                        if (Bayer4[by + (x & 3)] >= ef) _out[rowBase + x] = Ink;
                }
            }

            // 8) 60fps 回転 3D ワイヤーフレームダイス (引き継ぎ時は連続 3×3 行列で回転継続)
            if (_handedDie)
                DrawWireframeDieMat(_out, W, H, MidX, DieY, DieSize, _dieRot, Bone, Faint, Mid, false, Ink, _projVerts, _faceVis, _faceNz);
            else
                DrawWireframeDie(tt);

            _tex.SetPixels32(_out);
            _tex.Apply(false);
        }

        private void DrawBookplateFrame()
        {
            // 外枠 1px ヘアライン (14, 14, 452, 242)
            HLine(14, 465, 14, Faint);
            HLine(14, 465, 255, Faint);
            VLine(14, 14, 255, Faint);
            VLine(465, 14, 255, Faint);

            // 四隅内側ブラケット (7px 腕・Mid) + 内側 1px 点 (Bone)
            DrawCornerBracket(18, 18, +1, +1);
            DrawCornerBracket(461, 18, -1, +1);
            DrawCornerBracket(18, 251, +1, -1);
            DrawCornerBracket(461, 251, -1, -1);
        }

        private void DrawCornerBracket(int cx, int cy, int dx, int dy)
        {
            for (int k = 0; k < 7; k++)
            {
                Set(cx + k * dx, cy, Mid);
                Set(cx, cy + k * dy, Mid);
            }
            Set(cx + 2 * dx, cy + 2 * dy, Bone);
        }

        private void DrawLoadingBarsAndRing(float tt, float prog, bool ready)
        {
            // 空の軌道 (Ghost)
            HLine(LeftBarX0, LeftBarX1, DieY, Ghost);
            HLine(RightBarX0, RightBarX1, DieY, Ghost);

            if (!ready)
            {
                // 外端アンカーダイヤ (Mid)
                Diamond(LeftBarX0, DieY, 2, Mid);
                Diamond(RightBarX1, DieY, 2, Mid);

                int span = LeftBarX1 - LeftBarX0; // 158px
                int armLen = Mathf.RoundToInt(span * prog);
                int lxTip = LeftBarX0 + armLen;
                int rxTip = RightBarX1 - armLen;

                HLine(LeftBarX0, lxTip, DieY, Bone);
                HLine(rxTip, RightBarX1, DieY, Bone);
                Diamond(lxTip, DieY, 2, Bright);
                Diamond(rxTip, DieY, 2, Bright);

                // 中央円: 待機中は淡い破線 (Faint, dash=4)
                Circle(MidX, DieY, RingR, Faint, 4);
            }
            else
            {
                // 完了: 両バーがリングへ完全接続 (Bright)
                HLine(LeftBarX0, LeftBarX1, DieY, Bright);
                HLine(RightBarX0, RightBarX1, DieY, Bright);
                Diamond(LeftBarX0, DieY, 2, Bone);
                Diamond(RightBarX1, DieY, 2, Bone);

                // 中央円: 1px 実線 Bright へ静かに切替 (二重発光なし・ダイス明転なし)
                Circle(MidX, DieY, RingR, Bright, 0);

                // 完了直後 0.50s だけ薄い飛散ドットリングを 1 輪だけ拡張
                float dtReady = tt - _readyAt;
                if (dtReady >= 0f && dtReady < 0.50f)
                {
                    int pr = RingR + 2 + (int)(dtReady * 20f);
                    Color32 pc = dtReady < 0.25f ? Mid : Faint;
                    Circle(MidX, DieY, pr, pc, 3);
                }
            }
        }

        private void DrawWireframeDie(float tt)
        {
            float w = Mathf.PI * 2f / RevPeriod;
            float rx = 0.45f + tt * w;
            float ry = tt * w;
            float rz = 0.22f * Mathf.Sin(tt * w);

            float sx = Mathf.Sin(rx), cx = Mathf.Cos(rx);
            float sy = Mathf.Sin(ry), cy = Mathf.Cos(ry);
            float sz = Mathf.Sin(rz), cz = Mathf.Cos(rz);

            // 8 頂点を回転・投影
            for (int i = 0; i < 8; i++)
            {
                var r = Rotate(CubeVerts[i], sx, cx, sy, cy, sz, cz);
                float p = CamDist / (CamDist - r.z);
                _projVerts[i] = new Vector2(MidX + r.x * DieSize * p, DieY - r.y * DieSize * p);
            }

            // 6 面の表裏判定 (視点 (0,0,+CamDist) での厳密裏面カリング: nz > 1 / CamDist)
            const float VisThreshold = 1f / CamDist;
            for (int f = 0; f < 6; f++)
            {
                var rn = Rotate(CubeFaces[f].n, sx, cx, sy, cy, sz, cz);
                _faceNz[f] = rn.z;
                _faceVis[f] = rn.z > VisThreshold;
            }

            // 1) 背面隠線 (dash=4, Faint)
            for (int e = 0; e < CubeEdges.Length; e++)
            {
                var ed = CubeEdges[e];
                if (!_faceVis[ed.f0] && !_faceVis[ed.f1])
                    Seg(_projVerts[ed.a], _projVerts[ed.b], Faint, 4);
            }

            // 2) 前面可視辺 (1px 実線, Bone)
            for (int e = 0; e < CubeEdges.Length; e++)
            {
                var ed = CubeEdges[e];
                if (_faceVis[ed.f0] || _faceVis[ed.f1])
                    Seg(_projVerts[ed.a], _projVerts[ed.b], Bone, 0);
            }

            // 3) 可視面の目 (2×2 鮮明ドット: nz > 0.48 で Bone、斜め面は Mid)
            for (int f = 0; f < 6; f++)
            {
                if (!_faceVis[f]) continue;
                var face = CubeFaces[f];
                var pips = FacePips[face.val];
                Color32 pCol = _faceNz[f] > 0.48f ? Bone : Mid;
                for (int k = 0; k < pips.Length; k++)
                {
                    var uv = pips[k];
                    var pt3 = new Vector3(
                        face.n.x + face.u.x * uv.x + face.v.x * uv.y,
                        face.n.y + face.u.y * uv.x + face.v.y * uv.y,
                        face.n.z + face.u.z * uv.x + face.v.z * uv.y);
                    var r = Rotate(pt3, sx, cx, sy, cy, sz, cz);
                    float p = CamDist / (CamDist - r.z);
                    int px = Mathf.RoundToInt(MidX + r.x * DieSize * p - 0.5f);
                    int py = Mathf.RoundToInt(DieY - r.y * DieSize * p - 0.5f);
                    Box(px, py, 2, 2, pCol);
                }
            }
        }

        /// <summary>連続 3×3 回転行列で 3D ワイヤーフレームダイスを任意サイズ・任意座標へ描画 (チケット遷移とロード画面で完全共有)。</summary>
        internal static void DrawWireframeDieMat(
            Color32[] buf, int bw, int bh,
            float midX, float dieY, float dieSize, in DieMat3 rot,
            Color32 frontCol, Color32 backCol, Color32 sidePipCol,
            bool occludeBg, Color32 bgCol,
            Vector2[] projVerts, bool[] faceVis, float[] faceNz)
        {
            for (int i = 0; i < 8; i++)
            {
                var r = rot.Transform(CubeVerts[i]);
                float p = CamDist / Mathf.Max(0.5f, CamDist - r.z);
                projVerts[i] = new Vector2(midX + r.x * dieSize * p, dieY - r.y * dieSize * p);
            }

            const float VisThreshold = 1f / CamDist;
            for (int f = 0; f < 6; f++)
            {
                var rn = rot.Transform(CubeFaces[f].n);
                faceNz[f] = rn.z;
                faceVis[f] = rn.z > VisThreshold;
            }

            // 任意: 半券の上を転がる間、ダイス背面の半券印字が透けないよう可視面を背景色で隠面遮蔽
            if (occludeBg)
            {
                for (int f = 0; f < 6; f++)
                {
                    if (!faceVis[f]) continue;
                    int i0 = FaceQuads[f * 4], i1 = FaceQuads[f * 4 + 1], i2 = FaceQuads[f * 4 + 2], i3 = FaceQuads[f * 4 + 3];
                    FillTriStatic(buf, bw, bh, projVerts[i0], projVerts[i1], projVerts[i2], bgCol);
                    FillTriStatic(buf, bw, bh, projVerts[i0], projVerts[i2], projVerts[i3], bgCol);
                }
            }

            // 1) 背面隠線 (dash=4)
            for (int e = 0; e < CubeEdges.Length; e++)
            {
                var ed = CubeEdges[e];
                if (!faceVis[ed.f0] && !faceVis[ed.f1])
                    SegStatic(buf, bw, bh, projVerts[ed.a], projVerts[ed.b], backCol, 4);
            }

            // 2) 前面可視辺 (1px 実線)
            for (int e = 0; e < CubeEdges.Length; e++)
            {
                var ed = CubeEdges[e];
                if (faceVis[ed.f0] || faceVis[ed.f1])
                    SegStatic(buf, bw, bh, projVerts[ed.a], projVerts[ed.b], frontCol, 0);
            }

            // 3) 可視面の目 (DieSize=15 でちょうど 2×2 ドット、手前拡大時は遠近に応じて自動スケール)
            int pipSz = Mathf.Max(2, Mathf.RoundToInt(dieSize / 7.5f));
            for (int f = 0; f < 6; f++)
            {
                if (!faceVis[f]) continue;
                var face = CubeFaces[f];
                var pips = FacePips[face.val];
                Color32 pCol = faceNz[f] > 0.48f ? frontCol : sidePipCol;
                for (int k = 0; k < pips.Length; k++)
                {
                    var uv = pips[k];
                    var pt3 = new Vector3(
                        face.n.x + face.u.x * uv.x + face.v.x * uv.y,
                        face.n.y + face.u.y * uv.x + face.v.y * uv.y,
                        face.n.z + face.u.z * uv.x + face.v.z * uv.y);
                    var r = rot.Transform(pt3);
                    float p = CamDist / Mathf.Max(0.5f, CamDist - r.z);
                    int px = Mathf.RoundToInt(midX + r.x * dieSize * p - pipSz * 0.5f);
                    int py = Mathf.RoundToInt(dieY - r.y * dieSize * p - pipSz * 0.5f);
                    for (int dy = 0; dy < pipSz; dy++)
                    {
                        int yy = py + dy;
                        if (yy < 0 || yy >= bh) continue;
                        int row = (bh - 1 - yy) * bw;
                        for (int dx = 0; dx < pipSz; dx++)
                        {
                            int xx = px + dx;
                            if (xx >= 0 && xx < bw) buf[row + xx] = pCol;
                        }
                    }
                }
            }
        }

        private static readonly int[] FaceQuads =
        {
            4,5,7,6,  0,2,3,1,  1,3,7,5,  0,4,6,2,  2,6,7,3,  0,1,5,4
        };

        private static void SegStatic(Color32[] buf, int bw, int bh, Vector2 a, Vector2 b, Color32 c, int dash)
        {
            int n = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y)));
            for (int k = 0; k <= n; k++)
            {
                if (dash > 0 && (k % dash) >= dash / 2) continue;
                float t = n == 0 ? 0f : k / (float)n;
                int x = Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t));
                int y = Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t));
                if (x >= 0 && x < bw && y >= 0 && y < bh) buf[(bh - 1 - y) * bw + x] = c;
            }
        }

        private static void FillTriStatic(Color32[] buf, int bw, int bh, Vector2 a, Vector2 b, Vector2 c, Color32 col)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 0.1f) return;
            float invA = 1f / area;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
            int maxX = Mathf.Min(bw - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
            int maxY = Mathf.Min(bh - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            for (int y = minY; y <= maxY; y++)
            {
                float gy = y + 0.5f;
                int row = (bh - 1 - y) * bw;
                for (int x = minX; x <= maxX; x++)
                {
                    float gx = x + 0.5f;
                    float w0 = ((b.x - gx) * (c.y - gy) - (b.y - gy) * (c.x - gx)) * invA;
                    float w1 = ((c.x - gx) * (a.y - gy) - (c.y - gy) * (a.x - gx)) * invA;
                    float w2 = 1f - w0 - w1;
                    if (w0 >= -1e-4f && w1 >= -1e-4f && w2 >= -1e-4f) buf[row + x] = col;
                }
            }
        }

        private static Vector3 Rotate(Vector3 v, float sx, float cx, float sy, float cy, float sz, float cz)
        {
            float y1 = v.y * cx - v.z * sx;
            float z1 = v.y * sx + v.z * cx;
            float x2 = v.x * cy + z1 * sy;
            float z2 = -v.x * sy + z1 * cy;
            float x3 = x2 * cz - y1 * sz;
            float y3 = x2 * sz + y1 * cz;
            return new Vector3(x3, y3, z2);
        }

        private void DrawTipBlock()
        {
            if (!string.IsNullOrEmpty(_tipHead))
            {
                string head = "— " + _tipHead + " —";
                Jp(head, MidX - Game2DJpFont.Width(head) / 2, TipHeadY, Bone);
            }
            if (string.IsNullOrEmpty(_tip)) return;

            var lines = GetCachedLines(_tip, TipMaxW);
            int maxLines = Mathf.Min(lines.Count, 4);
            for (int i = 0; i < maxLines; i++)
            {
                string line = lines[i];
                int lw = Game2DJpFont.Width(line);
                Jp(line, MidX - lw / 2, TipBodyY + i * TipStepY, Mid);
            }
        }

        private void DrawBottomFootnote(float tt, bool ready)
        {
            // 右端固定: "Tab 次のヒント" (Sub)
            const string tabHint = "Tab 次のヒント";
            int tabW = Game2DJpFont.Width(tabHint);
            int tabX = FootRightX - tabW;
            Jp(tabHint, tabX, FootY, Sub);

            int statusRight = tabX - 14;
            int statusLeft;
            if (!ready)
            {
                int loadFullW = Game2DJpFont.Width("LOADING...");
                int loadBaseW = Game2DJpFont.Width("LOADING");
                int loadX = statusRight - loadFullW;
                statusLeft = loadX;
                Jp("LOADING", loadX, FootY, Bone);
                int dots = 1 + (int)(tt * 2f) % 3;
                string dotStr = dots == 1 ? "." : dots == 2 ? ".." : "...";
                Jp(dotStr, loadX + loadBaseW, FootY, Bone);
            }
            else
            {
                const string readyTxt = "クリックで進む";
                int rw = Game2DJpFont.Width(readyTxt);
                int rx = statusRight - rw;
                statusLeft = rx;
                bool hi = ((int)((tt - _readyAt) * 2.5f) % 2) == 0;
                Jp(readyTxt, rx, FootY, hi ? Bright : Bone);
            }

            // 左端: ネタバレなしラン要約 (HP / 物資 / 所持金 / 秘宝数)
            var run = GameManager.Instance?.Run;
            if (run != null)
            {
                int provCap = run.provisionCap > 0 ? run.provisionCap : GameHooks.ProvisionBaseMax;
                int relics = CountRelics(run);
                string summary = "HP " + run.playerHP + "/" + run.playerMaxHP
                    + "  /  物資 " + run.provision + "/" + provCap
                    + "  /  " + run.coins + "G  /  秘宝 " + relics;
                int maxLeftW = Mathf.Max(40, statusLeft - 12 - FootLeftX);
                Jp(Game2DJpFont.Clip(summary, maxLeftW), FootLeftX, FootY, Mid);
            }
        }

        private static int CountRelics(RunState run)
        {
            if (run?.ownedPassiveItems == null) return 0;
            var db = ItemDatabase.Instance;
            int n = 0;
            for (int i = 0; i < run.ownedPassiveItems.Count; i++)
            {
                string id = run.ownedPassiveItems[i];
                if (string.IsNullOrEmpty(id) || id == run.equippedWeaponId) continue;
                if (db?.GetItem(id)?.category == ItemCategory.Weapon) continue;
                n++;
            }
            return n;
        }

        /// <summary>進んでよいか: バーが接続完了し、この層の演出の絵を読み終えた。</summary>
        private bool Ready => _t >= sweepSeconds && !Battle.FxLayerPreload.Busy;

        // ── 基本図形プリミティブ ──

        private void Set(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < W && y < H) _out[(H - 1 - y) * W + x] = c; }
        private void Box(int x, int y, int w, int h, Color32 c) { for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) Set(x + i, y + j, c); }
        private void HLine(int x0, int x1, int y, Color32 c) { if (x0 > x1) { int t = x0; x0 = x1; x1 = t; } for (int x = x0; x <= x1; x++) Set(x, y, c); }
        private void VLine(int x, int y0, int y1, Color32 c) { if (y0 > y1) { int t = y0; y0 = y1; y1 = t; } for (int y = y0; y <= y1; y++) Set(x, y, c); }

        private void Diamond(int cx, int cy, int r, Color32 c)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                int span = r - Mathf.Abs(dy);
                for (int dx = -span; dx <= span; dx++) Set(cx + dx, cy + dy, c);
            }
        }

        /// <summary>線分 (dash = 0 で実線、n > 0 で破線: dash=4 は 2 点描き 2 点空け)。</summary>
        private void Seg(Vector2 a, Vector2 b, Color32 c, int dash)
        {
            int n = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y)));
            for (int k = 0; k <= n; k++)
            {
                if (dash > 0 && (k % dash) >= dash / 2) continue;
                float t = n == 0 ? 0f : k / (float)n;
                Set(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t)), c);
            }
        }

        /// <summary>1px 鮮明円 (dash=0 実線 / dash=4 均等破線 / dash=3 飛散ドット輪)。</summary>
        private void Circle(int cx, int cy, int r, Color32 col, int dash)
        {
            if (r <= 0) return;
            int steps = Mathf.Max(48, Mathf.RoundToInt(Mathf.PI * 2f * r * 1.8f));
            int lastX = int.MinValue, lastY = int.MinValue, pixIdx = 0;
            for (int k = 0; k < steps; k++)
            {
                float a = k * (Mathf.PI * 2f / steps);
                int px = cx + Mathf.RoundToInt(Mathf.Cos(a) * r);
                int py = cy + Mathf.RoundToInt(Mathf.Sin(a) * r);
                if (px == lastX && py == lastY) continue;
                lastX = px; lastY = py;
                bool draw = dash == 0 || (dash == 3 ? (pixIdx % 3 == 0) : (pixIdx % dash < dash / 2));
                if (draw) Set(px, py, col);
                pixIdx++;
            }
        }

        // ── 日本語ドット字キャッシュ ──

        private List<string> GetCachedLines(string s, int maxW)
        {
            string key = Game2DJpFont.CharGap + "|" + maxW + "|" + s;
            if (!_lineCache.TryGetValue(key, out var lines))
            {
                if (_lineCache.Count > 128) _lineCache.Clear();
                lines = Game2DJpFont.Lines(s, maxW);
                _lineCache[key] = lines;
            }
            return lines;
        }

        private void Jp(string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return;
            string key = Game2DJpFont.CharGap + "|" + s + "|" + c.r + "," + c.g + "," + c.b;
            if (!_textCache.TryGetValue(key, out var kp))
            {
                kp = new KitPix(Mathf.Max(1, Game2DJpFont.Width(s)), Game2DJpFont.Cell);
                Game2DJpFont.Draw(kp, s, 0, 0, c);
                if (_textCache.Count > 256) _textCache.Clear();
                _textCache[key] = kp;
            }
            Blit(kp, x, y);
        }

        private void JpLargeCentered(string s, int centerX, int y, int scale, int track, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return;
            string key = "L" + scale + "," + track + "," + Game2DJpFont.CharGap + "|" + s + "|" + c.r + "," + c.g + "," + c.b;
            if (!_textCache.TryGetValue(key, out var kp))
            {
                int w = Mathf.Max(1, Game2DJpFont.WidthLarge(s, scale, track));
                int h = Game2DJpFont.Cell * scale;
                kp = new KitPix(w, h);
                Game2DJpFont.DrawLarge(kp, s, 0, 0, scale, track, c);
                if (_textCache.Count > 256) _textCache.Clear();
                _textCache[key] = kp;
            }
            Blit(kp, centerX - kp.w / 2, y);
        }

        private void Blit(KitPix kp, int x, int y)
        {
            for (int j = 0; j < kp.h; j++)
                for (int i = 0; i < kp.w; i++)
                {
                    var c = kp.px[(kp.h - 1 - j) * kp.w + i];
                    if (c.a > 0) Set(x + i, y + j, c);
                }
        }
    }
}
