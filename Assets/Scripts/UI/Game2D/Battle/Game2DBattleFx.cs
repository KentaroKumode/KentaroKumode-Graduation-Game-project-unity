using System;
using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘演出 (2026-10-23)。 正本は docs/design/battle-prototype.src.html の <c>update / updatePlayerAttack / updateEnemyAttack / drawEffects / frame</c>。
    /// 480×270 の dot へ 1 dot ずつ打ち、 液晶の Quad (<see cref="plotQuad"/>) へ流す。 <b>演出 (エフェクトとアニメーション) だけ</b>を移した:
    /// 武器 4 家系 + 竜閃の攻撃モーション・斬撃痕・光の軌跡・会心・叩きつけの瓦礫・敵の飛び込み・ヒットストップ・画面のゆれ。
    /// ダイス・端子・HP バーなどの UI は移していない。 画面全体に掛かる質感 (ブルーム・格子・暗がり) は、 HTML のものではなく
    /// Unity の液晶 (Game2D/LcdScreen と Game2DLcdGhost) に任せる。
    ///
    /// <para>呼び出し: <see cref="PlayerAttack"/> / <see cref="EnemyAttack"/>。 試験用のキー (エディタ・開発ビルド): F8 = 表示の入り切り / Space = 攻撃 / ←→ = 武器 /
    /// C = 会心 (確率・常に・なし) / T = 攻撃の速さ (1・0.5・0.25・0.1) / R = 敵を戻す /
    /// K = 試験のボスを替える・J = そのボスのチャージ → 待機の間にもう一度で大技 / H = 武器の絵の入り切り (2026-11-14)。</para>
    /// <para>2026-11-14〜: ボスの大技 (<see cref="BossFx"/>)・ボスの通常の技・剣/斧/短剣/盾の攻撃は、 作者が合格を出した pixelfx の絵を流す
    /// (Resources/Game2D/Fx・Tools/pixelfx/dicebound/export_fx.py)。 武器の絵は最初にダメージが入る着弾から流し、 その攻撃の手描きの痕・輪・瓦礫・火花・閃光は出さない
    /// (武器の動き・数字・揺れ・止め・音は残す)。 素手・竜閃・4 家系以外は手描きのまま。</para>
    /// </summary>
    public class Game2DBattleFx : MonoBehaviour
    {
        public MeshRenderer plotQuad;
        /// <summary>仮の背景 (旧・docs/design/battle-assets/backdrop.png)。 2026-11-16〜 戦闘ごとの背景 (<see cref="SetBackdrop"/>・<see cref="BattleBackdrops"/>) が読めない時と、
        /// 戦闘の流れを通さない試験 (F8・QaBattle の Demo*) の最初だけ使う。</summary>
        public Texture2D backdrop;
        [Tooltip("武器の絵 (Weapons の並びと同じ 13 枚。 Game2DBuilder が sword_t2..shield_t4, dragon の順に入れる)")] public Texture2D[] weaponTex;

        /// <summary>演出を出している間 true (航行の地図は隠れる)。</summary>
        public static bool Showing { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Showing = false;
            Game2DHud.ShakeDots = Vector2.zero;
            _icons.Clear();
            QaMoveLog.Clear();
            QaHeavyMaxFrameMs = QaHeavyMaxFxMs = QaBattleMaxFrameMs = QaBattleMaxAt = 0f;
            QaBattleMaxSheet = null;
        }

        private const int W = BattleCanvas.W, H = BattleCanvas.H, Drop = BattleLcdLayout.EnemyDrop, FLOOR = BattleMotion.FloorY + Drop, EX = BattleMotion.EX, EY = BattleMotion.EY + Drop, WSC = BattleMotion.WSC;      // 敵は演出の元の床から Drop だけ下に立つ。 武器の動き (PoseAtD)・武器の絵も同じだけ下げる
        private static readonly Col White = new Col(255, 255, 255);

        // ── 武器 (HTML の WEAPONS) ──
        /// <summary>演出の武器の 1 行 = 絵 1 枚 (<see cref="weaponTex"/> と同じ並び)。 <b>品名を持たない</b> (2026-11-12・#130):
        /// 装備中の品から行を選ぶときは items.json の family / tier を引く (<see cref="IndexOf"/>)。 竜閃は family を持たないので
        /// <see cref="dragon"/> の行に当てる (判定は <c>ItemIds.Ryusen</c>)。 fam は絵の持ち方・モーション・音の家系で、 竜閃の行は剣の持ち方を借りる。
        /// atk は試験用のキー (Space) の見かけの与ダメにだけ使う。</summary>
        public struct Weapon { public string fam; public int tier, atk; public bool dragon; }
        public static readonly Weapon[] Weapons =
        {
            new Weapon { fam = ItemIds.FamilySword, tier = 2, atk = 3 }, new Weapon { fam = ItemIds.FamilySword, tier = 3, atk = 4 }, new Weapon { fam = ItemIds.FamilySword, tier = 4, atk = 5 },
            new Weapon { fam = ItemIds.FamilyDagger, tier = 2, atk = 2 }, new Weapon { fam = ItemIds.FamilyDagger, tier = 3, atk = 3 }, new Weapon { fam = ItemIds.FamilyDagger, tier = 4, atk = 4 },
            new Weapon { fam = ItemIds.FamilyAxe, tier = 2, atk = 4 }, new Weapon { fam = ItemIds.FamilyAxe, tier = 3, atk = 6 }, new Weapon { fam = ItemIds.FamilyAxe, tier = 4, atk = 8 },
            new Weapon { fam = ItemIds.FamilyShield, tier = 2, atk = 2 }, new Weapon { fam = ItemIds.FamilyShield, tier = 3, atk = 3 }, new Weapon { fam = ItemIds.FamilyShield, tier = 4, atk = 4 },
            new Weapon { fam = ItemIds.FamilySword, atk = 3, dragon = true },
        };
        private static bool IsDragon(int wi) => Weapons[wi].dragon;

        /// <summary>家系と段 (items.json の family / tier) → 演出の行。 dragon = true なら竜閃の行。 当たる行が無ければ -1。</summary>
        public static int IndexOf(string family, int tier, bool dragon)
        {
            for (int i = 0; i < Weapons.Length; i++)
            {
                var w = Weapons[i];
                if (dragon ? w.dragon : (!w.dragon && w.fam == family && w.tier == tier)) return i;
            }
            return -1;
        }
        private static readonly Dictionary<string, Vector2> Pivot = new Dictionary<string, Vector2>
        {
            { ItemIds.FamilySword, new Vector2(3, 29) },
            { ItemIds.FamilyDagger, new Vector2(3, 29) },
            { ItemIds.FamilyAxe, new Vector2(29, 29) },
            { ItemIds.FamilyShield, new Vector2(16, 16) },
        };

        // ── 演出の部品 ──
        private sealed class Streak { public float a, t, life, w, sc, cx = float.NaN, cy = float.NaN, bow = float.NaN; public bool thin, hold, red, low; }
        private sealed class Ring { public float x, y, t, life, r0, r1; }
        private sealed class Spark { public float x, y, vx, vy, t, life; public Col c; }
        private sealed class Debris { public float x, y, vx, vy, t, life, spin; public int sz; }
        private sealed class Gather { public float x, y, tx, ty, t, life; public bool big; }
        /// <summary>cnt = 数え上げの長さ (秒・0 = 無し。 倍率の前の値から v まで)。 slam = 会心の「決め」(数え上げの終わり) を済ませたか。 subHitKick = 連撃 subHits[1..] 着弾時に軽量フラッシュ＋1dot 反動を発火するか。</summary>
        private sealed class Dmg { public float x, y, t, cnt, life = 1.2f; public int v, pct; public Col c; public bool crit, slam, holo, multi, subHitKick; }

        private enum Phase { Idle, PAttack, EAttack, Dying, Won, Intro, Dot, Support }

        // ── 状態 (HTML の S) ──
        private Phase _phase = Phase.Idle; private float _t, _freeze, _shake, _flashE, _flashCyan, _flashR, _flashW, _dissolve;
        private int _wi, _ehp = 80, _eMax = 80, _dealt, _dealtSoFar, _hpDrop, _hpDroppedSoFar, _hitIdx, _taken, _holoStep;
        private bool _crit, _hitDone, _isHologram;
        private (int dmg, bool crit)[] _subHits;
        // ── コンボ演出同期状態 (BattleComboDock 連携) ──
        private bool _comboSynced, _comboPreImpact, _comboImpactFired, _comboHoldDeath, _comboUiActive;
        private float _comboImpactSec, _comboLeadScale = 1f;
        /// <summary>会心インパクトフレーム (案B: 0..0.04s 白地×黒閃 → 0.04..0.08s 漆黒×白芯+固有色/ホロシアン → 残り暗転維持 → 解放後 0.22s 回復)。 本体・再起動とも会心が含まれる回に発動。</summary>
        private bool _impactActive, _impactHologram, _critHolo;
        private float _impactElapsed, _impactReleaseT = -1f;
        /// <summary>敵ローカル硬質反動 (ヒットストップ明けから整数 dot の横ズレで減衰復帰)。 -1 = 停止。</summary>
        private float _recoilT = -1f;
        private bool _recoilHeavy;
        private const float RecoilHeavyDur = 0.11f, RecoilLightDur = 0.08f;
        private void TriggerRecoil(bool heavy) { _recoilT = 0f; _recoilHeavy = heavy; }
        private const float CritImpactFreeze = 0.12f, ImpactPhase1End = 0.04f, ImpactPhase2End = 0.08f, ImpactRecoverDur = 0.22f;
        private static bool[] _borderRays;
        private static readonly int[,] ImpactShakeSeq = { { 0, 0 }, { -5, 3 }, { 4, -3 }, { -4, 2 }, { 3, -2 }, { -3, 1 }, { 2, -1 }, { -2, 1 }, { 1, -1 }, { -1, 0 }, { 1, 0 } };
        /// <summary>CRITICAL! の字の時計 (秒)。 会心の着弾で −(数え上げの長さ) から始め、 0 で字が出る。 −999 = 出さない。
        /// 旧: 攻撃の始まりから出していた = 当たる前に会心が分かってしまい、 当たった瞬間の手応えが無かった (2026-11-11)。</summary>
        private float _critT = -999f;
        /// <summary>CRITICAL! の字を出す位置 (会心の数字のすぐ上・中央の x と上端の y)。</summary>
        private int _critX, _critY;
        private Plan _anim;
        private float? _hitAgo;
        private readonly List<Streak> _streaks = new List<Streak>(), _marks = new List<Streak>();
        private readonly List<Ring> _rings = new List<Ring>();
        private readonly List<Spark> _sparks = new List<Spark>();
        private readonly List<Debris> _debris = new List<Debris>();
        private readonly List<Gather> _cp = new List<Gather>();
        private readonly List<Dmg> _dmgs = new List<Dmg>();
        private readonly List<Pose> _ghosts = new List<Pose>();
        private float _cpAt = -1;
        private int _critMode;          // 0 = 確率 20% / 1 = 常に / 2 = なし
        private float _timeScale = 1f;
        private static readonly float[] Speeds = { 1f, 0.5f, 0.25f, 0.1f };
        private float _guiShake;      // 会心の衝撃で GUI を揺らす強さ (1 → 0)
        // スプライトシートのエフェクト (FxSheet): 武器の絵・毒・出血・ボスの技を再生する (旧 crit-hit 重ねは撤去)
        private sealed class FxPlay
        {
            public FxSheet s; public float t; public int x, y; public bool add = true; public float life = -1f;      // life ≥ 0 = その秒数で外す (ループの絵の試験再生)
            public bool freezeSync, holo, weaponMain; public int holoHitFrame = -1;
        }
        private readonly List<FxPlay> _fx = new List<FxPlay>();
        private FxPlay _weaponPlay;
        // 毒・出血が効いた瞬間 (2026-11-02): poison-tick / bleed-tick を敵の足もとに上から塗り、 粒がはじける拍子でダメージを数字に出して HP を減らす
        private FxSheet _poisonFx, _bleedFx;
        private int _dotDmg; private float _dotHitAt, _dotEnd; private bool _dotPending; private Col _dotCol;

        // ── 援護の軸 (矢の雨・段階加速弾幕 ＆ 重砲撃・追撃徹甲弾・焼夷散弾・支援砲火) ──
        private struct SupProj
        {
            public CombatSystem.SupportShotKind kind;
            public int dmg, hpDealt, ammoConsumed, arrowOrd;
            public float launchAt, impactAt;
            public float x0, y0, tx, ty, arcH;
            public bool isSecondary, piercedShield, isInfiniteLoop, isIncendiary, isHighArtillery, bigSiege;
            public bool launchedDone, landedDone;
        }
        private readonly List<SupProj> _supShots = new List<SupProj>(160);
        private float _supEndAt, _supBannerKeepUntil;
        private float _supLastLaunchSfxU = -10f, _supLastHitSfxU = -10f, _supLastPopU = -10f;
        private int _supLandedCount, _supLandedDmg, _supTotalCount;
        private bool _supShowBanner, _supBannerHeavy;
        private static readonly Col[] CannonSpk = { Col.Hex("#fff6dc"), Col.Hex("#ffb84d"), Col.Hex("#ff5c24") };
        private static readonly Col[] PierceSpk = { Col.Hex("#eafff4"), Col.Hex("#8cffc8"), Col.Hex("#42d896") };

        // ── ボスと武器の絵 (2026-11-14・#350〜#355) ──
        //   大技 (チャージ → 待機 → 大技) は BossFx が重ね方を持つ。 通常の技・武器の攻撃は 1 回きりの絵を _fx に足して、 画面の左上に合わせて上から塗る
        //   (書き出したコマは画面と同じ 480×270 ── 見本の paste(f, (0, 0), f) と同じ)。
        private readonly BossFx _boss = new BossFx();
        /// <summary>この攻撃で流す武器の絵 (null = 今の手描きの演出のまま: 素手・竜閃・4 家系以外)。 当たった時は手描きの斬撃痕・輪・瓦礫・火花・会心の絵・白い閃光を出さない。</summary>
        private FxSheet _weaponSheet; private bool _weaponSheetDone;
        /// <summary>この敵の攻撃で流す技の絵 (王・シュヴァリエの通常攻撃)。 当たった時は手描きの赤い斬撃と火花を出さない。</summary>
        private FxSheet _enemyMoveSheet;
        /// <summary>戦闘の流れを止める絵 (審判の炎) が終わる時刻 (<see cref="_clockU"/>)。</summary>
        private float _blockUntil, _clockU;
        private int _bossTaken;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[演出テストの窓] 演出の時計の速さ (1 = 普段・0 = 一時停止) と、 次のフレームに 1 回だけ足す秒 (1 コマ送り = 0.125)。</summary>
        public static float QaSpeed = 1f, QaStepSeconds;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void QaResetSpeed() { QaSpeed = 1f; QaStepSeconds = 0f; QaStow = -1; }

        /// <summary>[演出テストの窓・QaBattle.ForceStow] GUI の格納を手で決める: −1 = 自動 (大技の発動の間だけ) / 0 = 出したまま / 1 = 格納したまま。
        /// 戦闘を始め直す (<see cref="QaClear"/>) と自動に戻る。</summary>
        public static int QaStow = -1;

        /// <summary>[演出テストの窓] 任意の絵を 1 回流す。 画面全体の絵は左上に合わせ、 それより小さい絵は基準点を (ax, ay) に置く。 ループの絵は loopSeconds 秒で外す。</summary>
        public void QaPlaySheet(string name, int ax, int ay, float loopSeconds = 4f)
        {
            Init(); Showing = true;
            var s = FxSheet.Load(name); if (s == null) return;
            bool full = s.W == W && s.H == H;
            _fx.Add(new FxPlay { s = s, x = full ? s.PivotX : ax, y = full ? s.PivotY : ay, add = false, life = s.Loop ? loopSeconds : -1f });
            QaNote(name + " (試験)");
        }
#endif

        // ── 絵の読み込み (2026-11-15〜 層の頭で全部読む・FxLayerPreload。 ここでは読まない) ──

        /// <summary>戦闘の画面を離れた時: 持っている絵の参照を放す (キャッシュからは FxSheet.UnloadAfterBattle が、 層の一覧に無い物だけ外す)。</summary>
        public void ReleaseSheets() { _boss.Clear(); _boss.OnHit = null; _fx.Clear(); _weaponSheet = null; _weaponPlay = null; _enemyMoveSheet = null; _impactActive = false; _impactReleaseT = -1f; _recoilT = -1f; _recoilHeavy = false; ClearComboState(); }

        // ── 大技の間の 1 フレームの最大時間 (確認用) ──
        /// <summary>直近の大技 (BossHeavy から大技が終わるまで) の間の、 1 フレームの最大時間 (ミリ秒・Time.unscaledDeltaTime) と、 この部品の処理 (LateUpdate) の最大時間。</summary>
        public static float QaHeavyMaxFrameMs, QaHeavyMaxFxMs;
        private readonly System.Diagnostics.Stopwatch _frameSw = new System.Diagnostics.Stopwatch();
        private bool _heavyMeasuring;
        private void NoteHeavyFrame()
        {
            bool on = _boss.Busy || _boss.InHeavy;
            if (on && !_heavyMeasuring) { QaHeavyMaxFrameMs = 0f; QaHeavyMaxFxMs = 0f; }
            _heavyMeasuring = on;
            if (!on) return;
            QaHeavyMaxFrameMs = Mathf.Max(QaHeavyMaxFrameMs, Time.unscaledDeltaTime * 1000f);
            QaHeavyMaxFxMs = Mathf.Max(QaHeavyMaxFxMs, (float)_frameSw.Elapsed.TotalMilliseconds);
        }
        // ── 戦闘の入りが終わってからの 1 フレームの最大時間 (確認用・2026-11-15) ──
        /// <summary>戦闘の入り (切り替わりと敵の出現) が終わってから今までの、 1 フレームの最大時間 (ミリ秒・Time.unscaledDeltaTime) と、
        /// そのフレームか 1 つ前のフレームで使う瞬間に読んだ絵 (無ければ null = 絵の読み込みではない) と、 その時刻 (入りの終わりからの秒)。 次の戦闘の入りの終わりで 0 に戻る。</summary>
        public static float QaBattleMaxFrameMs, QaBattleMaxAt; public static string QaBattleMaxSheet;
        private bool _battleMeasuring; private float _battleClock;
        private void NoteBattleFrame()
        {
            bool on = Showing && SimDriven && !IsIntro;
            if (on && !_battleMeasuring) { QaBattleMaxFrameMs = 0f; QaBattleMaxSheet = null; QaBattleMaxAt = 0f; _battleClock = 0f; _battleMeasuring = true; return; }      // 入りが終わった最初のフレームは入りの分を含むので数えない
            if (!on) { _battleMeasuring = false; return; }
            float ms = Time.unscaledDeltaTime * 1000f; _battleClock += Time.unscaledDeltaTime;
            if (ms > QaBattleMaxFrameMs)
            {
                QaBattleMaxFrameMs = ms; QaBattleMaxAt = _battleClock;
                QaBattleMaxSheet = FxSheet.QaLastLoadFrame >= Time.frameCount - 1 ? FxSheet.QaLastLoadName : null;
            }
        }
        private bool _guiFxWas;

        /// <summary>ボスの大技の揺れ・暗転・赤・白飛びを、 外枠の GUI にも掛ける (2026-11-14・作者の指定・<see cref="Game2DGuiRt.SetBossFx"/>)。
        /// 値は液晶に掛けた物そのまま (GUI 側で、 液晶からの距離の重みで弱める)。 白飛びは、 大技の区間の間だけ、 液晶の絵のうち白く飛んだ画素
        /// (赤 230・緑 220・青 200 以上) の割合と平均の色で測る。 大技の区間でない時は何も掛けない (GUI は今までと 1 ビットも変わらない)。</summary>
        private void PushGuiFx()
        {
            if (!_boss.Active)
            {
                if (_guiFxWas) { _guiFxWas = false; Game2DGuiRt.SetBossFx(false, 1f, 0f, 0f, Color.white, Vector2.zero); }
                return;
            }
            if (!_guiFxWas) Game2DGuiRt.RequestWeightMap();      // 区間の頭で 1 回: GUI の形から、 液晶からの距離の重みを作る
            _guiFxWas = true;
            // GUI を格納している間 (大技の発動・形態移行) は、 GUI が見えないので掛けない (白飛びの測る走査もしない)。 待機の間の暗転は GUI が出ているので今までどおり掛ける
            if (GuiStowed) { if (Game2DGuiRt.FxOn) Game2DGuiRt.SetBossFx(false, 1f, 0f, 0f, Color.white, Vector2.zero); return; }
            float white = 0f, dark = _boss.GuiDark; Color wc = Color.white;
            if (_boss.InHeavy)
            {
                var fb = _c.FB; long n = 0, sr = 0, sg = 0, sb = 0, nb = 0;
                for (int i = 0; i < fb.Length; i++)
                {
                    uint v = fb[i]; uint r = v & 255, g = (v >> 8) & 255, b = (v >> 16) & 255;
                    if (r >= 230 && g >= 220 && b >= 200) { n++; sr += r; sg += g; sb += b; }
                    else if (r <= 12 && g <= 12 && b <= 12) nb++;
                }
                if (n > 0) { white = n / (float)fb.Length; wc = new Color(sr / (255f * n), sg / (255f * n), sb / (255f * n)); }
                // 絵そのものが画面を黒く塗る暗転 (ヴェスカ 4 段目の消灯 vesca-off): 暗幕の値は 1 のままなので、 液晶の絵のうち真っ黒な画素
                //   (赤緑青とも 12 以下) の割合を暗さとして渡す。 暗幕が掛かっている間は測らない (暗幕で落ちた画素を二重に数えない)
                if (dark >= 0.999f) dark = 1f - nb / (float)fb.Length;
            }
            Game2DGuiRt.SetBossFx(true, dark, _boss.GuiRed, white, wc, _boss.GuiShake);
        } private string _enemyMoveName;

        /// <summary>[実機の確認用] 流れで流した技・武器・大技の絵の履歴 (ターンの番号つき・新しい物が後ろ・最大 40 件)。 開発ビルドとエディタだけ記録する。</summary>
        public static readonly List<string> QaMoveLog = new List<string>();
        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private static void QaNote(string name)
        {
            QaMoveLog.Add($"T{CombatSystem.CombatManager.Instance?.CurrentCombatTurn ?? 0} {name}");
            if (QaMoveLog.Count > 40) QaMoveLog.RemoveAt(0);
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[実機の確認用] 大技の待機・暗幕と、 流れている 1 回きりの絵を全部消す (QaBattle.Restart が敵を替える時)。</summary>
        public void QaClear() { Init(); ResetEnemy(); QaStow = -1; }
#endif
        private BossFx.Kind _demoKind = BossFx.Kind.King; private bool _sheetsInTest = true;      // 試験用のキー (K・J・H)

        /// <summary>装備している武器の絵の家系 (<see cref="FxLayerPreload.WeaponFamilyOf"/>: items.json の family・段 4 は「家系-legend」)。 剣・斧・短剣・盾の時だけ絵を流す (それ以外・素手・竜閃は null)。 戦闘の流れ (Game2DBattleSim) が入れる。</summary>
        public string WeaponSheetFamily;
        /// <summary>敵の攻撃が当たった (ダメージの数字が出た) か。 戦闘の流れが HP の表示を減らす拍子に使う (大技は当たるまでが長い)。</summary>
        public bool EnemyHitLanded { get; private set; }
        /// <summary>チャージの後の待機を出しているか。</summary>
        public bool BossIdling => _boss.Idling;
        /// <summary>戦闘の外側の GUI を画面の外へ格納するか (2026-11-15・<see cref="BossFx.StowGui"/>: ボスの大技の発動とヴェスカの形態移行の間)。
        /// Game2DBattleLcd (液晶の中の戦闘の画面) が読んで、 部品を近い辺へ滑らせる。 戦闘の演出を出していない時は false
        /// (戦闘が途中で終わる・ダウンで取り消す・始め直すと、 区間が消えて自然に false = GUI が戻る)。</summary>
        public bool GuiStowed
        {
            get
            {
                if (!Showing) return false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (QaStow >= 0) return QaStow == 1;
#endif
                return _boss.StowGui;
            }
        }

        private BattleCanvas _c;
        private BSprite _bg; private BSprite[] _wspr;
        private uint[] _base;
        /// <summary>仮の背景 (<see cref="backdrop"/> に暖色の暗がり・光だまり・四隅の暗がりを掛けた物)。 戦闘ごとの背景が無い時に戻す。</summary>
        private uint[] _baseDefault;
        /// <summary>今の背景の名前 (<see cref="BattleBackdrops"/>・null = 仮の背景)。</summary>
        private string _bgName;
        /// <summary>ヴェスカ 4 段への形態移行で、 信号が切れた所 (画面が黒い間) で替える背景 (null = 無し)。</summary>
        private string _bgAfterOff;
        /// <summary>今の戦闘ごとの背景の画素 (絵のまま・<see cref="BattleBackdrops.Load"/> のキャッシュ・null = 仮の背景)。 下地 <see cref="_base"/> はここから作る。</summary>
        private uint[] _bgSrc;
        /// <summary>読みやすさの B (<see cref="BattleReadability.DimBackdrop"/>) で暗くした下地の置き場 (1 度だけ取る)。</summary>
        private uint[] _bgDimBuf;
        private uint[] _shakeBuf;
        /// <summary>今の下地に掛けてある倍率 (1 = 絵のまま)。 <see cref="BattleReadability.BackdropMul"/> と違えば作り直す。</summary>
        private float _bgMulApplied = 1f;
        private Texture2D _tex; private Color32[] _out;
        private float[] _trb;
        private bool[] _enemySolidMask;
        private readonly Dictionary<int, List<Vector2Int>> _pix = new Dictionary<int, List<Vector2Int>>();

        // ── 公開 API ──

        /// <summary>敵の周りに出す印 (<see cref="Game2DBattleSim"/> が毎フレーム書く)。 intent: 0 = 無し / 1 = 攻撃 / 2 = 大技。</summary>
        public struct Marks
        {
            public int intent, atk, poison, bleed; public bool guard;
            /// <summary>ボスのダウンの目盛り (HP の割合・null = 無し)・割った数・ひびの印 (目盛りごと・−1 = ひび無し)。 敵の HP の棒に刻む (2026-11-15 に上の帯から移した)。</summary>
            public float[] notches; public int notchBroken; public int[] cracks;
        }
        public Marks marks;
        /// <summary>次の自分の攻撃の倍率 (%)。 最初の着弾の数字の横に出す (0 なら出さない・2026-11-11)。</summary>
        public int HitMultPct;

        /// <summary>戦闘の流れ (Game2DBattleSim) が操作を握っている間 true。 試験用のキー (Space・←→) は効かなくなる。</summary>
        public bool SimDriven;
        public int WeaponIndex { get => _wi; set => _wi = Mathf.Clamp(value, 0, Weapons.Length - 1); }
        /// <summary>次へ進んでよいか。 ボスのチャージ・大技 (待機へ入るのを待つ間を含む)・審判の炎の間は false。</summary>
        public bool IsIdle => _phase == Phase.Idle && !_boss.Busy && _clockU >= _blockUntil;
        /// <summary>戦闘への切り替わり・敵の出現の演出中。</summary>
        public bool IsIntro => _phase == Phase.Intro;
        public bool IsWon => _phase == Phase.Won;
        public int EnemyHp => _ehp;
        public int EnemyMax => _eMax;
        /// <summary>液晶の中の GUI (敵の HP の棒・新しい戦闘の画面) を暗くする割合 (1 = そのまま・大技の暗幕 GuiDark に合わせる)。</summary>
        public float LcdDark => _boss.Active ? Mathf.Clamp01(_boss.GuiDark) : 1f;
        /// <summary>今の背景の名前 (Resources/Game2D/Backdrops の bg_*・null = 仮の背景)。 形態移行で替える予定の背景は <see cref="PendingBackdropName"/>。</summary>
        public string BackdropName => _bgName;
        public string PendingBackdropName => _bgAfterOff;

        /// <summary>戦闘の背景を替える (戦闘の入り・<see cref="BattleBackdrops.NameFor"/>)。 絵は 1 画素ずつそのまま写す (加工しない)。
        /// name = null か、 読めない時は仮の背景。 形態移行で替える予定があれば取り消す。</summary>
        public void SetBackdrop(string name)
        {
            Init(); _bgAfterOff = null;
            var px = BattleBackdrops.Load(name);
            if (px == null) { _bgName = null; _bgSrc = null; _base = _baseDefault; return; }
            _bgName = name; _bgSrc = px; ApplyBackdropDim();
        }

        /// <summary>下地 <see cref="_base"/> を、 今の背景の絵 × 読みやすさの B の倍率 (<see cref="BattleReadability.BackdropMul"/>) で作る (2026-11-16・見比べ用)。
        /// 絵のファイル・キャッシュ (<see cref="BattleBackdrops"/>) は変えず、 別の置き場に写す。 画素ごとに同じ倍率なので、 4 色の絵は暗い 4 色になる (混色・ディザは足さない)。
        /// <para>演出との整合: 下地を読む所は全部 <see cref="_base"/> を通るので、 暗くした下地がそのまま効く ── 撃破で溶ける所 (網点で <see cref="_base"/> へ抜く)・
        /// 大技の暗幕 (<see cref="BossFx.PreDark"/>・作図面に掛ける倍率なので、 暗くした下地の上にさらに掛かる)・ヴェスカの凍った画面と帯のずれ (作図面を写す)。
        /// GUI へ渡す白飛び・暗転の測り (<see cref="PushGuiFx"/>) は作図面の画素の明るさで数えるので、 暗くした画素が「真っ黒」(赤緑青とも 12 以下) に落ちないよう、
        /// 元が真っ黒でない画素は一番明るい成分を 13 に留める (既定 0.7 では 10 枚とも当たらない・明るさを下げた時の守り)。
        /// 白飛びの測り (赤 230・緑 220・青 200 以上) には暗くした背景は入らない (B が切なら bg_vesca_p4 の白 (244,238,240) が大技の間に数えられる)。
        /// 仮の背景 (<see cref="_baseDefault"/>) は作った時から暗くしてあるので掛けない。</para></summary>
        private void ApplyBackdropDim()
        {
            float k = BattleReadability.BackdropMul; _bgMulApplied = k;
            if (_bgSrc == null) { _base = _baseDefault; return; }
            if (k >= 0.999f) { _base = _bgSrc; return; }
            if (_bgDimBuf == null) _bgDimBuf = new uint[W * H];
            for (int i = 0; i < _bgDimBuf.Length && i < _bgSrc.Length; i++)
            {
                uint v = _bgSrc[i]; int r = (int)(v & 255), g = (int)((v >> 8) & 255), b = (int)((v >> 16) & 255);
                int r2 = Mathf.RoundToInt(r * k), g2 = Mathf.RoundToInt(g * k), b2 = Mathf.RoundToInt(b * k);
                if ((r > 12 || g > 12 || b > 12) && r2 <= 12 && g2 <= 12 && b2 <= 12)
                {
                    if (r >= g && r >= b) r2 = 13; else if (g >= b) g2 = 13; else b2 = 13;      // 真っ黒と数えられない (暗転の測り)
                }
                _bgDimBuf[i] = BattleCanvas.Pack(r2, g2, b2);
            }
            _base = _bgDimBuf;
        }

        /// <summary>敵の HP を本物の値に合わせる (実戦闘につないだ時)。 攻撃の演出はここから dealt ぶん減らす。</summary>
        public void SetEnemyHp(int cur, int max) { _eMax = Mathf.Max(1, max); _ehp = Mathf.Clamp(cur, 0, _eMax); }

        /// <summary>自分の攻撃の演出を始める。 dealt = 与ダメージ (数字に出す)。 竜閃は会心の時だけ専用の動き。</summary>
        public void PlayerAttack(int weaponIndex, bool crit, int dealt) => PlayerAttack(weaponIndex, crit, dealt, false, null);

        /// <summary>自分の攻撃の演出を始める。 isHologram = 【再起動】のホログラム再発動 (ホロ案C)。 subHits = 連撃集約時の各撃の (ダメージ, 会心) 配列。</summary>
        public void PlayerAttack(int weaponIndex, bool crit, int dealt, bool isHologram, (int dmg, bool crit)[] subHits)
        {
            Init(); FlushDot(); FlushSupportVolley();
            _wi = Mathf.Clamp(weaponIndex, 0, Weapons.Length - 1);
            _crit = crit; _dealt = dealt; _dealtSoFar = 0; _hpDrop = 0; _hpDroppedSoFar = 0; _hitIdx = 0; _hitAgo = null; _critT = -999f;
            _comboSynced = false; _comboPreImpact = false; _comboImpactFired = false; _comboImpactSec = 0f; _comboLeadScale = 1f;
            _isHologram = isHologram; _subHits = subHits; _weaponPlay = null; _impactActive = false; _impactHologram = false; _impactElapsed = 0f; _recoilT = -1f; _recoilHeavy = false;
            var w = Weapons[_wi];
            _weaponSheet = WeaponSheetFamily != null && !IsDragon(_wi) ? FxSheet.Load("weapon-" + WeaponSheetFamily + (crit ? "-crit" : "-normal")) : null;
            _weaponSheetDone = false;
            var sheetPlan = _weaponSheet != null ? BattleMotion.SheetPlan(WeaponSheetFamily, crit, _weaponSheet.ActiveSeconds(BattleMotion.SheetTailFrac)) : null;
            if (sheetPlan != null)
            {
                _anim = sheetPlan; _weaponSheetDone = true;
                int hitFrame = Mathf.RoundToInt(BattleMotion.SheetClimaxSeconds(WeaponSheetFamily, crit) * 24f);
                _weaponPlay = new FxPlay
                {
                    s = _weaponSheet, x = _weaponSheet.PivotX, y = _weaponSheet.PivotY + Drop, add = false,
                    freezeSync = true, holo = isHologram, weaponMain = true, holoHitFrame = hitFrame
                };
                _fx.Add(_weaponPlay);
                QaNote("weapon-" + WeaponSheetFamily + (crit ? "-crit" : "-normal") + (isHologram ? " [holo]" : ""));
            }
            else
            {
                _anim = BattleMotion.MakePlan(IsDragon(_wi) && crit ? "dragon" : w.fam, crit, w.fam == ItemIds.FamilySword && UnityEngine.Random.value < 0.5f);
            }
            _phase = Phase.PAttack; _t = 0; _hitDone = false; _ghosts.Clear(); _cp.Clear(); Showing = true;
            float swingMul = isHologram ? 1.18f : 1f, swingVol = isHologram ? 0.85f : 1f;
            if (w.fam == ItemIds.FamilyShield) Game2DSfx.PlayDelayed(crit ? "charge_shield_crit" : "charge_shield", sheetPlan != null ? 0f : 0.18f, swingVol, swingMul);
            else Game2DSfx.Play("slash_swing", swingVol, (w.fam == ItemIds.FamilyAxe ? 0.75f : crit ? 0.9f : 1f) * swingMul);
        }

        // ── 完全版コンボ演出同期 API (BattleComboDock 連携) ──

        /// <summary>コンボドック表示中か（敵頭上の予告マークを隠す）。</summary>
        public bool ComboUiActive { get => _comboUiActive; set => _comboUiActive = value; }

        /// <summary>コンボ着弾余韻中、敵の撃破ディゾルブ開始を待機させるか。</summary>
        public bool ComboHoldDeath { get => _comboHoldDeath; set => _comboHoldDeath = value; }

        /// <summary>コンボ同期状態をすべて初期化する。</summary>
        public void ClearComboState()
        {
            _comboSynced = false; _comboPreImpact = false; _comboImpactFired = false;
            _comboHoldDeath = false; _comboUiActive = false;
            _comboImpactSec = 0f; _comboLeadScale = 1f;
            _hpDrop = 0; _hpDroppedSoFar = 0;
        }

        /// <summary>武器 FX の決めコマ時刻（秒）。コンボの t_impact から逆算して先出し起動するために使う。</summary>
        public float ComboWeaponClimaxSeconds(int weaponIndex, bool crit)
        {
            int wi = Mathf.Clamp(weaponIndex, 0, Weapons.Length - 1);
            if (WeaponSheetFamily != null && !IsDragon(wi))
            {
                float c = BattleMotion.SheetClimaxSeconds(WeaponSheetFamily, crit);
                if (c > 0f) return c;
            }
            var w = Weapons[wi];
            var plan = BattleMotion.MakePlan(IsDragon(wi) && crit ? "dragon" : w.fam, crit, false);
            return FirstDamageHitSeconds(plan);
        }

        private static float FirstDamageHitSeconds(Plan plan)
        {
            if (plan == null || plan.hits == null || plan.hits.Count == 0) return 0f;
            for (int i = 0; i < plan.hits.Count; i++)
                if (plan.hits[i].frac > 0f) return plan.hits[i].t;
            return plan.hits[plan.hits.Count - 1].t;
        }

        /// <summary>コンボ演出同期で武器 FX を先出し起動する。決めコマは <see cref="TriggerComboImpact"/> が呼ばれるまで厳密保持する。</summary>
        public void BeginComboWeaponFx(int weaponIndex, bool crit, int dealt, int hpDrop, bool isHologram, float leadWindowSec, int hitMultPct)
        {
            HitMultPct = hitMultPct;
            PlayerAttack(weaponIndex, crit, dealt, isHologram, null);
            _hpDrop = Mathf.Max(0, hpDrop);
            _hpDroppedSoFar = 0;
            _comboSynced = true;
            _comboImpactFired = false;
            _comboImpactSec = FirstDamageHitSeconds(_anim);
            if (_comboImpactSec > 0.005f)
            {
                _comboPreImpact = true;
                _comboLeadScale = leadWindowSec > 0.005f ? Mathf.Clamp(_comboImpactSec / leadWindowSec, 0.4f, 6f) : 1f;
            }
            else
            {
                _comboPreImpact = false;
                _comboLeadScale = 1f;
            }
        }

        /// <summary>コンボの t_impact 到達（または即着弾スキップ）時に武器 FX の決めコマ・白フラッシュ・敵反動・HP 減算・ダメージポップを厳密同期発火する。</summary>
        public void TriggerComboImpact()
        {
            if (!_comboSynced || _comboImpactFired) return;
            _comboImpactFired = true;
            _comboPreImpact = false;
            _comboLeadScale = 1f;
            if (_phase != Phase.PAttack || _anim == null) return;
            // スキップ時などに未消化の予備斬り (cut / frac==0) が同一フレームで一斉発火しないよう飛ばす
            while (_hitIdx < _anim.hits.Count && _anim.hits[_hitIdx].kind == "cut" && _anim.hits[_hitIdx].t < _comboImpactSec)
                _hitIdx++;
            _t = _comboImpactSec;
            if (_weaponPlay != null) _weaponPlay.t = _comboImpactSec + 1e-4f;
            UpdatePlayerAttack(0f);
        }

        /// <summary>コンボ余韻＆回収スキップ時、未適用のヒットストップ・武器余韻を即時完了して Idle または Dying へ安全遷移する。</summary>
        public void SkipComboAftermath()
        {
            if (_comboSynced && !_comboImpactFired) TriggerComboImpact();
            _comboPreImpact = false;
            _comboHoldDeath = false;
            _freeze = 0f;
            _impactActive = false;
            _impactReleaseT = -1f;
            _fx.RemoveAll(f => f.weaponMain);
            _weaponPlay = null;
            if (_phase == Phase.PAttack)
            {
                int targetDrop = _comboSynced ? _hpDrop : _dealt;
                if (_hpDroppedSoFar < targetDrop)
                {
                    _ehp = Mathf.Max(0, _ehp - (targetDrop - _hpDroppedSoFar));
                    _hpDroppedSoFar = targetDrop;
                }
                _dealtSoFar = _dealt;
                _ghosts.Clear(); _cp.Clear();
                _phase = _ehp <= 0 ? Phase.Dying : Phase.Idle;
                _t = 0f;
            }
        }

        /// <summary>本体攻撃の終了 (IsIdle) から【再起動】ホログラム攻撃を始めるまでの追加待機秒数 (自動 間A / 間B)。
        /// 余韻が長い武器 (visEnd − hitSec ≥ 0.45s: 大斧会心・デュランダルなど) は 間A (見た目終了直後)、
        /// 余韻が短い武器 (visEnd − hitSec &lt; 0.45s: 剣通常・短剣など) は 間B (max(全コマ終了 + 0.16s, 着弾 + 0.52s)) になるよう補う。</summary>
        public float ComputeRebootGapSeconds(int weaponIndex, bool mainCrit)
        {
            int wi = Mathf.Clamp(weaponIndex, 0, Weapons.Length - 1);
            var s = WeaponSheetFamily != null && !IsDragon(wi) ? FxSheet.Load("weapon-" + WeaponSheetFamily + (mainCrit ? "-crit" : "-normal")) : null;
            if (s == null) return 0.22f;
            float fullSec = s.Duration;
            float visEndSec = s.ActiveSeconds(0.08f);
            float hitSec = BattleMotion.SheetClimaxSeconds(WeaponSheetFamily, mainCrit);
            float planTotal = Mathf.Max(s.ActiveSeconds(BattleMotion.SheetTailFrac), hitSec + 0.05f);
            float holoStart = (visEndSec - hitSec) < 0.45f
                ? Mathf.Max(fullSec + 0.16f, hitSec + 0.52f)
                : visEndSec;
            return Mathf.Max(0.06f, holoStart - planTotal);
        }

        /// <summary>敵の攻撃の演出 (敵が手前へ飛び込み、 赤い斬撃と画面の縁の赤)。 taken = 受けたダメージ。</summary>
        public void EnemyAttack(int taken) => EnemyAttack(taken, null);

        /// <summary>敵の攻撃の演出。 moveSheet = 当たった瞬間に流す技の絵 (Resources/Game2D/Fx の名前・王とシュヴァリエの通常攻撃)。 無ければ手描きの赤い斬撃。</summary>
        public void EnemyAttack(int taken, string moveSheet)
        {
            Init(); FlushDot(); FlushSupportVolley(); _taken = taken; _phase = Phase.EAttack; _t = 0; _hitDone = false; Showing = true; EnemyHitLanded = false;
            _enemyMoveSheet = moveSheet != null ? FxSheet.Load(moveSheet) : null; _enemyMoveName = moveSheet;
            if (_enemyMoveSheet != null)      // 絵の当たるコマが、 当たった瞬間 (ダメージ・HP の減り) に重なるよう先に流し始める
                _fx.Add(new FxPlay { s = _enemyMoveSheet, t = -(EWind + ELunge - MoveHitFrame(moveSheet) * _enemyMoveSheet.FrameSeconds), x = _enemyMoveSheet.PivotX, y = _enemyMoveSheet.PivotY, add = false });
            Game2DSfx.PlayDelayed("slash_swing", EWind * 0.7f, 0.8f, 0.7f);
        }

        /// <summary>ボスの通常攻撃の絵の、 当たるコマ (王 = 斬撃が床に着いて白く飛ぶ・シュヴァリエ = 突きが着いて弾ける)。</summary>
        private static int MoveHitFrame(string name) => name == "move-king-attack" ? 3 : name == "move-chev-thrust" ? 6 : 0;

        // ── ボスの技 (2026-11-14) ──

        /// <summary>ボスの技の絵を 1 回流す (画面全体の絵・左上に合わせて上から塗る)。 delay 秒後に始める。 block = 終わるまで戦闘の流れを止める (審判の炎)。</summary>
        public void PlayMove(string name, float delay = 0f, bool block = false)
        {
            Init(); Showing = true;
            var s = FxSheet.Load(name); if (s == null) return;
            _fx.Add(new FxPlay { s = s, t = -delay, x = s.PivotX, y = s.PivotY, add = false });
            QaNote(name + (delay > 0 ? $" (+{delay:0.00}s)" : ""));
            if (block) _blockUntil = Mathf.Max(_blockUntil, _clockU + delay + s.Duration);
        }

        /// <summary>〈審判の炎〉の絵の当たる時刻 (秒・光の柱が床に着いて広がる 2 コマ目)。</summary>
        public const float FlameHitSec = 2f / 24f;

        /// <summary>審判官〈審判の炎〉: 絵を流し (終わるまで流れを止める)、 当たる拍子に dmg の数字を出す (0 なら出さない)。</summary>
        public void JudgeFlame(int dmg)
        {
            PlayMove("move-judge-flame", 0f, true);
            if (dmg > 0) { _dmgs.Add(new Dmg { x = EX, y = 178, t = -FlameHitSec, v = dmg, c = Col.Hex("#ff6a5a") }); Game2DSfx.PlayDelayed("hit_enemy", FlameHitSec); }
        }

        /// <summary>絵の長さ (秒・無ければ 0)。 続けて流す時の間に使う。</summary>
        public static float MoveDuration(string name) { var s = FxSheet.Load(name); return s != null ? s.Duration : 0f; }

        /// <summary>大技のチャージのターン (敵はこのターン攻撃しない): チャージを流し、 終わったら待機のループ。 ash = 烈炎の数 (王だけ)。
        /// taken = このターンに受けたダメージ (審判の炎など・0 なら数字を出さない)。 絵の無いボスは、 ふつうの敵の攻撃の演出。</summary>
        public void BossCharge(BossFx.Kind kind, int ash, int taken, int tenyo = 0)
        {
            Init(); FlushDot(); FlushSupportVolley(); Showing = true;
            _boss.Charge(kind, ash, tenyo); QaNote("charge:" + kind + (tenyo > 0 ? ":" + CombatSystem.TenyoHeavy.NameOf((CombatSystem.TenyoHeavy.Gift)tenyo) : ""));
            if (_boss.Current == BossFx.Kind.None) { EnemyAttack(taken); return; }
            _phase = Phase.Idle; _t = 0; EnemyHitLanded = true;
            if (taken > 0) { _dmgs.Add(new Dmg { x = EX, y = 178, v = taken, c = Col.Hex("#ff6a5a") }); Game2DSfx.Play("hit_enemy"); }
        }

        /// <summary>大技のターンの敵の行動: 待機を入ってよいコマまで回してから大技を流し、 当たる拍子にダメージの数字を出す。 ash = 撃つ前の烈炎の数 (王だけ)。</summary>
        public void BossHeavy(BossFx.Kind kind, int ash, int taken, int tenyo = 0)
        {
            Init(); FlushDot(); FlushSupportVolley(); Showing = true;
            _bossTaken = taken; EnemyHitLanded = false;
            _boss.OnHit = () =>
            {
                EnemyHitLanded = true;
                _dmgs.Add(new Dmg { x = EX, y = 178, v = _bossTaken, c = Col.Hex("#ff6a5a"), life = 1.6f });
                Game2DSfx.Play(_bossTaken > 0 ? "hit_enemy" : "block");
            };
            _boss.Heavy(kind, ash, tenyo); QaNote("heavy:" + kind + (tenyo > 0 ? ":" + CombatSystem.TenyoHeavy.NameOf((CombatSystem.TenyoHeavy.Gift)tenyo) : ""));
            if (!_boss.Busy) { _boss.OnHit = null; EnemyAttack(taken); return; }      // 絵が無い
            _phase = Phase.Idle; _t = 0;
        }

        /// <summary>大技が取り消された (ダウン): 待機のループを止め、 暗幕を戻す。</summary>
        public void BossCancel() => _boss.Cancel();

        /// <summary>ヴェスカの形態移行の演出 (2026-11-15・ダメージ無し): final = false なら 1→2・2→3 (止まって砕ける) / true なら 3→4 (乱れて信号が切れる)。
        /// 終わるまで戦闘の流れを止める。 前の段の大技の待機が出ていたら消して、 敵を出し直す (倒した演出の途中でも)。
        /// <para>backdropAfter = 移行の後の背景 (<see cref="BattleBackdrops"/> の名前・null = 替えない)。 3→4 は信号が切れて画面が黒い間に替え
        /// (<see cref="BossFx.SignalOff"/>)、 1→2・2→3 (と演出が流れなかった時) は演出が終わった所で替える。</para></summary>
        public void VescaTransition(bool final, string backdropAfter = null, string enemyAfter = null)
        {
            Init(); FlushDot(); FlushSupportVolley(); Showing = true;
            _phase = Phase.Idle; _t = 0; _dissolve = 0; _boss.OnHit = null;
            _boss.Clear(); _boss.Transition(final);
            _bgAfterOff = backdropAfter != null && backdropAfter != _bgName ? backdropAfter : null;
            if (_bgAfterOff != null) BattleBackdrops.Load(_bgAfterOff);      // 替える瞬間に PNG を戻さないよう、 先に戻しておく
            _artAfterOff = enemyAfter;
            QaNote("transition:" + (final ? "3→4" : "→2/3"));
        }

        /// <summary>毒 (bleed = false) / 出血が効いた演出 (1 回きり)。 dmg = そのダメージ (粒がはじける拍子に数字に出し、 HP を減らす)。
        /// 終わると Idle へ戻る (HP が尽きていれば撃破の演出へ)。 絵の残りは次の演出と重なって流れきる。</summary>
        public void DotTick(bool bleed, int dmg)
        {
            Init(); FlushDot(); FlushSupportVolley();
            FxSheet s;
            if (bleed) s = _bleedFx ?? (_bleedFx = FxSheet.Load("bleed-tick"));
            else s = _poisonFx ?? (_poisonFx = FxSheet.Load("poison-tick"));
            if (s != null) _fx.Add(new FxPlay { s = s, x = EX, y = FLOOR, add = false });
            _dotDmg = dmg; _dotPending = true; _dotCol = bleed ? Hx("#ff6a50") : Hx("#b4f064");
            _dotHitAt = bleed ? 0.1f : 0.38f;      // 出血 = 噴き出す瞬間 / 毒 = 水ぶくれがはじける瞬間 (書き出し元の拍子)
            _dotEnd = 1.0f;
            _phase = Phase.Dot; _t = 0; Showing = true;
            Game2DSfx.Play(bleed ? "hit_enemy" : "ui_tab", 1f, bleed ? 1.2f : 0.6f);
        }

        /// <summary>まだ出していない毒・出血のダメージを今すぐ HP へ入れる (演出の途中で次へ進んだ時に、 HP の表示がずれないように)。</summary>
        public void FlushDot()
        {
            if (!_dotPending) return;
            _dotPending = false;
            if (_dotDmg <= 0) return;
            _ehp = Mathf.Max(0, _ehp - _dotDmg);
            _dmgs.Add(new Dmg { x = EX + Mathf.Round(R(-12, 12)), y = EY - 40, v = _dotDmg, c = _dotCol });
        }

        private void UpdateDot()
        {
            if (_dotPending && _t >= _dotHitAt) FlushDot();
            if (_t >= _dotEnd) { _phase = _ehp <= 0 ? Phase.Dying : Phase.Idle; _t = 0; }
        }

        /// <summary>援護射撃 (矢の雨・段階加速弾幕 ＆ 重砲撃・追撃徹甲弾・焼夷散弾・支援砲火) の一連の発射を再生する。
        /// 1〜8 発目は 45〜55ms の個別着弾、9〜24 発目は約 22ms、25〜150 発目は約 12ms サルボの束ね高速弾幕へ滑らかに加速し、150 発でも約 1.5 秒で撃ち切る。</summary>
        public void PlaySupportVolley(IReadOnlyList<CombatSystem.SupportShotRecord> shots, int startIndex, int count)
        {
            if (shots == null || count <= 0 || startIndex < 0 || startIndex >= shots.Count) return;
            Init(); FlushDot(); FlushSupportVolley();
            int end = Mathf.Min(shots.Count, startIndex + count);
            int n = end - startIndex;
            if (n <= 0) return;

            _supShots.Clear();
            bool hasHeavy = false;
            for (int i = startIndex; i < end; i++)
                if (shots[i].kind != CombatSystem.SupportShotKind.Arrow) hasHeavy = true;

            float cursor = 0f, maxImpact = 0f;
            int arrowOrd = 0, incIdx = 0;
            for (int k = 0; k < n; k++)
            {
                var rec = shots[startIndex + k];
                var p = new SupProj
                {
                    kind = rec.kind,
                    dmg = Mathf.Max(0, rec.landed),
                    hpDealt = Mathf.Max(0, rec.hpDealt),
                    ammoConsumed = rec.ammoConsumed,
                    isSecondary = rec.isSecondary,
                    piercedShield = rec.piercedShield,
                    isInfiniteLoop = rec.isInfiniteLoop,
                };

                if (rec.kind == CombatSystem.SupportShotKind.HeavyCannon)
                {
                    arrowOrd = 0; incIdx = 0;
                    p.bigSiege = rec.ammoConsumed >= CombatSystem.SupportCore.SiegeHeavyAmmoNeed;
                    float dur = p.bigSiege ? 0.21f : 0.175f;
                    p.launchAt = cursor;
                    p.impactAt = cursor + dur;
                    p.x0 = -8f; p.y0 = 146f;
                    p.tx = EX; p.ty = EY - 6f;
                    p.arcH = 22f;
                    cursor += dur + 0.14f;
                }
                else if (rec.kind == CombatSystem.SupportShotKind.Aftershock)
                {
                    p.isIncendiary = rec.basePower == CombatSystem.SupportCore.FlashPanBase && k > 0;
                    p.isHighArtillery = !p.isIncendiary && k == 0 && !hasHeavy;
                    if (p.isIncendiary)
                    {
                        int fan = incIdx % 3; incIdx++;
                        float dur = 0.11f;
                        p.launchAt = cursor;
                        p.impactAt = cursor + dur;
                        p.x0 = 16f; p.y0 = 116f + fan * 12f;
                        p.tx = EX + (fan - 1) * 22f; p.ty = EY - 24f + fan * 14f;
                        p.arcH = 16f;
                        cursor += 0.062f;
                    }
                    else
                    {
                        float dur = p.isHighArtillery ? 0.18f : 0.145f;
                        p.launchAt = cursor;
                        p.impactAt = cursor + dur;
                        p.x0 = p.isHighArtillery ? 44f : -6f;
                        p.y0 = p.isHighArtillery ? -10f : 92f;
                        p.tx = EX + (p.isHighArtillery ? 0f : 5f);
                        p.ty = EY - 10f;
                        p.arcH = p.isHighArtillery ? 12f : 26f;
                        cursor += dur + 0.12f;
                    }
                }
                else
                {
                    arrowOrd++;
                    p.arrowOrd = arrowOrd;
                    int lane = (arrowOrd * 7 + k * 3) % 11;
                    p.x0 = -10f + (lane % 4) * 8f;
                    p.y0 = 24f + lane * 8.2f + (rec.isSecondary ? 7f : 0f);
                    p.tx = EX - 25f + ((arrowOrd * 19) % 51) + (rec.isSecondary ? 4f : 0f);
                    p.ty = EY - 46f + ((arrowOrd * 29) % 66) + (rec.isSecondary ? 5f : 0f);
                    p.arcH = 9f + (lane % 4) * 3f;

                    if (arrowOrd <= 8)
                    {
                        float dur = 0.095f;
                        p.launchAt = cursor;
                        p.impactAt = cursor + dur;
                        float step = rec.isSecondary ? 0.026f : Mathf.Lerp(0.054f, 0.045f, (arrowOrd - 1) / 7f);
                        cursor += step;
                    }
                    else if (arrowOrd <= 24)
                    {
                        float dur = 0.080f;
                        p.launchAt = cursor;
                        p.impactAt = cursor + dur;
                        float step = Mathf.Lerp(0.025f, 0.019f, (arrowOrd - 9) / 15f);
                        cursor += step;
                    }
                    else
                    {
                        // 25〜150 発目: 2 矢同時飛翔の束ね高速弾幕 (サルボ間隔 12.5ms・150 発を約 1.55 秒で完走)
                        float dur = 0.070f;
                        int sub = (arrowOrd - 25) % 2;
                        p.launchAt = cursor + sub * 0.003f;
                        p.impactAt = p.launchAt + dur;
                        if (sub == 1 || k == n - 1) cursor += 0.0125f;
                    }
                }

                if (p.impactAt > maxImpact) maxImpact = p.impactAt;
                _supShots.Add(p);
            }

            _supTotalCount = n;
            _supLandedCount = 0;
            _supLandedDmg = 0;
            _supShowBanner = n >= 5 || hasHeavy;
            _supBannerHeavy = hasHeavy && n <= 6;
            _supEndAt = maxImpact + (hasHeavy ? 0.30f : 0.18f);
            _supBannerKeepUntil = _clockU + _supEndAt + 0.45f;
            _phase = Phase.Support;
            _t = 0f;
            Showing = true;
            UpdateSupport();
        }

        /// <summary>中断・遷移時に未着弾の援護射撃があれば残り HP 減算を即座に確定させてリストを空にする。</summary>
        public void FlushSupportVolley()
        {
            if (_supShots.Count == 0) return;
            for (int i = 0; i < _supShots.Count; i++)
            {
                var p = _supShots[i];
                if (!p.landedDone)
                {
                    p.landedDone = true;
                    _ehp = Mathf.Max(0, _ehp - p.hpDealt);
                    _supLandedCount++;
                    _supLandedDmg += p.dmg;
                }
            }
            _supShots.Clear();
            _supShowBanner = false;
        }

        private void UpdateSupport()
        {
            const float SfxThrottleSec = 0.042f; // 38ms 以上厳守
            for (int i = 0; i < _supShots.Count; i++)
            {
                var p = _supShots[i];
                if (!p.launchedDone && _t >= p.launchAt)
                {
                    p.launchedDone = true;
                    if (p.kind == CombatSystem.SupportShotKind.HeavyCannon)
                    {
                        Game2DSfx.Play("flare_launch", 0.88f, p.bigSiege ? 0.72f : 0.80f);
                        _supLastLaunchSfxU = _clockU;
                        Burst(12f, p.y0, 12, CannonSpk);
                    }
                    else if (p.kind == CombatSystem.SupportShotKind.Aftershock && !p.isIncendiary)
                    {
                        if (_clockU - _supLastLaunchSfxU >= SfxThrottleSec)
                        {
                            Game2DSfx.Play("flare_launch", 0.70f, 0.95f);
                            _supLastLaunchSfxU = _clockU;
                        }
                    }
                    else if (p.kind == CombatSystem.SupportShotKind.Arrow)
                    {
                        if (p.arrowOrd == 1 || _clockU - _supLastLaunchSfxU >= 0.115f)
                        {
                            Game2DSfx.Play("slash_swing", 0.36f, Mathf.Clamp(1.42f + p.arrowOrd * 0.002f, 1.42f, 1.68f));
                            _supLastLaunchSfxU = _clockU;
                        }
                    }
                }
                if (!p.landedDone && _t >= p.impactAt)
                {
                    p.landedDone = true;
                    _ehp = Mathf.Max(0, _ehp - p.hpDealt);
                    _supLandedCount++;
                    _supLandedDmg += p.dmg;
                    _supBannerKeepUntil = _clockU + 0.55f;

                    if (p.kind == CombatSystem.SupportShotKind.HeavyCannon)
                    {
                        Game2DSfx.Play("flare_burst", 0.95f, p.bigSiege ? 0.76f : 0.84f);
                        Game2DSfx.Play("crit_axe", 0.86f, p.bigSiege ? 0.78f : 0.85f);
                        _supLastHitSfxU = _clockU;

                        _flashW = Mathf.Max(_flashW, p.bigSiege ? 1.0f : 0.88f);
                        _flashE = 1f;
                        _shake = Mathf.Max(_shake, p.bigSiege ? 2.9f : 2.3f);
                        _guiShake = Mathf.Max(_guiShake, p.bigSiege ? 0.85f : 0.65f);
                        _freeze = Mathf.Max(_freeze, p.bigSiege ? 0.075f : 0.055f);
                        TriggerRecoil(true);

                        _rings.Add(new Ring { x = p.tx, y = p.ty, life = 0.46f, r0 = 6f, r1 = p.bigSiege ? 156f : 124f });
                        _rings.Add(new Ring { x = p.tx, y = p.ty, life = 0.30f, r0 = 4f, r1 = 76f });
                        _rings.Add(new Ring { x = EX, y = FLOOR - 3, life = 0.38f, r0 = 8f, r1 = p.bigSiege ? 132f : 96f });
                        _streaks.Add(new Streak { a = -18f, life = 0.32f, w = 6f, sc = p.bigSiege ? 2.8f : 2.2f, cx = p.tx, cy = p.ty });
                        _streaks.Add(new Streak { a = 24f, life = 0.28f, w = 5f, sc = 1.9f, cx = p.tx, cy = p.ty });
                        Burst(p.tx, p.ty, p.bigSiege ? 32 : 24, CannonSpk);
                        for (int d = 0; d < (p.bigSiege ? 26 : 16); d++)
                        {
                            float dx = R(-1f, 1f) * (p.bigSiege ? 110f : 82f);
                            _debris.Add(new Debris
                            {
                                x = EX + dx * 0.4f, y = FLOOR - 2f, vx = dx * 1.9f, vy = -(220f + R(0f, 260f)),
                                life = 0.55f + R(0f, 0.45f), sz = (d & 3) == 0 ? 5 : 3, spin = R(0f, 1f)
                            });
                        }
                        if (p.dmg > 0)
                        {
                            _dmgs.Add(new Dmg
                            {
                                x = p.tx, y = p.ty - 24f, v = p.dmg, c = Col.Hex("#ff9436"),
                                crit = true, cnt = 0f, life = 1.35f
                            });
                        }
                    }
                    else if (p.kind == CombatSystem.SupportShotKind.Aftershock)
                    {
                        if (_clockU - _supLastHitSfxU >= SfxThrottleSec)
                        {
                            Game2DSfx.Play("flare_burst", p.isIncendiary ? 0.65f : 0.82f, p.isIncendiary ? 1.18f : 0.96f);
                            if (!p.isIncendiary) Game2DSfx.Play("hit_axe", 0.78f, 0.94f);
                            _supLastHitSfxU = _clockU;
                        }
                        _flashE = Mathf.Max(_flashE, p.isIncendiary ? 0.62f : 0.92f);
                        _flashW = Mathf.Max(_flashW, p.isIncendiary ? 0.22f : 0.62f);
                        _shake = Mathf.Max(_shake, p.isIncendiary ? 1.15f : 1.95f);
                        if (!p.isIncendiary) _guiShake = Mathf.Max(_guiShake, 0.48f);
                        TriggerRecoil(!p.isIncendiary);

                        _rings.Add(new Ring { x = p.tx, y = p.ty, life = p.isIncendiary ? 0.24f : 0.36f, r0 = 4f, r1 = p.isIncendiary ? 48f : 102f });
                        _streaks.Add(new Streak { a = p.isIncendiary ? -32f : 8f, life = 0.22f, w = p.isIncendiary ? 3f : 5f, sc = p.isIncendiary ? 1.0f : 1.8f, cx = p.tx, cy = p.ty });
                        Burst(p.tx, p.ty, p.isIncendiary ? 9 : 18, CannonSpk);
                        if (p.dmg > 0)
                        {
                            _dmgs.Add(new Dmg
                            {
                                x = p.tx, y = p.ty - 18f, v = p.dmg,
                                c = Col.Hex(p.isIncendiary ? "#ffb85c" : "#ff7830"),
                                crit = !p.isIncendiary, multi = p.isIncendiary, cnt = 0f,
                                life = p.isIncendiary ? 0.90f : 1.25f
                            });
                        }
                    }
                    else
                    {
                        if (_clockU - _supLastHitSfxU >= SfxThrottleSec)
                        {
                            float pitch = Mathf.Clamp(1.22f + p.arrowOrd * 0.0022f, 1.22f, 1.52f);
                            float vol = p.arrowOrd > 24 ? 0.46f : 0.60f;
                            Game2DSfx.Play("hit_slash", vol, pitch);
                            _supLastHitSfxU = _clockU;
                        }
                        if (p.isSecondary || p.piercedShield) _flashCyan = Mathf.Max(_flashCyan, 0.42f);
                        else _flashE = Mathf.Max(_flashE, 0.38f);
                        _shake = Mathf.Max(_shake, p.arrowOrd > 24 ? 0.55f : 0.38f);
                        if (_recoilT < 0f) TriggerRecoil(false);

                        if (_sparks.Count < 140)
                        {
                            int spkN = p.arrowOrd > 24 ? 3 : 6;
                            var cols = p.piercedShield ? PierceSpk : p.isSecondary ? HoloSpk : Yel;
                            for (int s = 0; s < spkN; s++)
                            {
                                float ang = R(-2.7f, -0.4f), spd = 55f + R(0f, 135f);
                                _sparks.Add(new Spark
                                {
                                    x = p.tx, y = p.ty,
                                    vx = Mathf.Cos(ang) * spd - 25f, vy = Mathf.Sin(ang) * spd - 35f,
                                    life = 0.18f + R(0f, 0.18f),
                                    c = cols[s % cols.Length]
                                });
                            }
                        }
                        if (_streaks.Count < 28)
                        {
                            _streaks.Add(new Streak
                            {
                                a = 22f + (p.arrowOrd % 5) * 6f, life = 0.13f, w = 2f,
                                thin = true, sc = 0.52f, cx = p.tx, cy = p.ty
                            });
                        }
                        if (p.dmg > 0 && (p.arrowOrd <= 10 || _clockU - _supLastPopU >= 0.046f))
                        {
                            _supLastPopU = _clockU;
                            var popCol = p.piercedShield ? Col.Hex("#9effcc")
                                       : p.isSecondary ? Col.Hex("#96f8ff")
                                       : p.isInfiniteLoop ? Col.Hex("#ffd464")
                                       : Col.Hex("#ffe694");
                            _dmgs.Add(new Dmg
                            {
                                x = p.tx, y = p.ty - 14f, v = p.dmg, c = popCol,
                                multi = true, holo = p.isSecondary, cnt = 0f,
                                life = p.arrowOrd > 16 ? 0.44f : 0.82f
                            });
                        }
                    }
                }
                _supShots[i] = p;
            }

            if (_t >= _supEndAt)
            {
                _supShots.Clear();
                _phase = _ehp <= 0 ? Phase.Dying : Phase.Idle;
                _t = 0f;
            }
        }

        /// <summary>戦闘の表示を入り切りする。 入る時は「戦闘への切り替わり」と「敵の出現」の演出から始まる。</summary>
        public void Show(bool on)
        {
            if (on && !Showing) { Init(); ResetEnemy(); StartIntro(true); }
            if (!on) { _guiShake = 0f; Game2DHud.ShakeDots = Vector2.zero; ClearComboState(); }
            Showing = on;
        }

        /// <summary>次の敵の出現 (切り替わりのブラインドは無し)。</summary>
        public void NextEnemy() { Init(); ResetEnemy(); StartIntro(false); }

        private bool _introBlinds, _landed;
        private const float RevealDur = 0.45f;      // 真っ黒な影のまま → 網点で徐々に姿が見える
        private float _revealT0 = 0.38f, _introEnd = 0.9f;      // 切り替え (ブラインド) が開ききってから姿が見え始める。 ブラインドなしの時 (次の敵) はすぐ
        private void StartIntro(bool blinds) { if (blinds) Game2DSfx.Play("battle_start"); Game2DSfx.PlayDelayed("enemy_appear", blinds ? 0.3f : 0f, 0.9f); _phase = Phase.Intro; _t = 0; _introBlinds = blinds; _landed = false; _revealT0 = blinds ? 0.38f : 0.08f; _introEnd = _revealT0 + RevealDur + 0.07f; if (blinds) _flashW = 1f; }

        public void ResetEnemy() { _ehp = _eMax; _phase = Phase.Idle; _t = 0; _dissolve = 0; _flashCyan = 0; _weaponPlay = null; _impactActive = false; _impactElapsed = 0f; _impactReleaseT = -1f; _recoilT = -1f; _recoilHeavy = false; _streaks.Clear(); _marks.Clear(); _rings.Clear(); _sparks.Clear(); _debris.Clear(); _dmgs.Clear(); _fx.Clear(); _supShots.Clear(); _supShowBanner = false; _dotPending = false; _anim = null; _hitAgo = null; _boss.Clear(); _boss.OnHit = null; _blockUntil = 0; EnemyHitLanded = false; _bgAfterOff = null; _artAfterOff = null; ClearComboState(); }

        private void Init()
        {
            if (_c != null) return;
            _c = new BattleCanvas();
            _bg = backdrop != null ? new BSprite(backdrop) : null;
            _wspr = new BSprite[Weapons.Length];
            if (weaponTex != null) for (int i = 0; i < Weapons.Length && i < weaponTex.Length; i++) if (weaponTex[i] != null) { _wspr[i] = new BSprite(weaponTex[i]); if (Weapons[i].fam == ItemIds.FamilyAxe) _wspr[i] = _wspr[i].Mirrored(); }
            _tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DBattleFx" };
            _out = new Color32[W * H]; _trb = new float[W * H]; _enemySolidMask = new bool[W * H];
            if (plotQuad != null)
            {
                var mpb = new MaterialPropertyBlock(); plotQuad.GetPropertyBlock(mpb); mpb.SetTexture("_MainTex", _tex); plotQuad.SetPropertyBlock(mpb);
            }
            BuildBase(); _baseDefault = _base;
        }

        private void OnDestroy() { if (_tex != null) Destroy(_tex); Showing = false; Game2DHud.ShakeDots = Vector2.zero; }
        private void OnDisable() { Showing = false; Game2DHud.ShakeDots = Vector2.zero; if (plotQuad != null) plotQuad.enabled = false; ClearComboState(); }

        private void LateUpdate()
        {
            _frameSw.Restart();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DebugKeys();
#endif
            NoteBattleFrame();
            if (!Showing) { if (plotQuad != null) plotQuad.enabled = false; if (_guiFxWas) { _guiFxWas = false; Game2DGuiRt.SetBossFx(false, 1f, 0f, 0f, Color.white, Vector2.zero); } return; }
            Init();
            float rawDt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // 演出テストの窓 (Tools/DICE BOUND/演出テスト) の速さ・一時停止・1 コマ送り。 既定 (速さ 1・送り 0) は何も変えない
            if (QaSpeed != 1f || QaStepSeconds > 0f) { rawDt = rawDt * QaSpeed + QaStepSeconds; QaStepSeconds = 0f; }
#endif
            float dt = rawDt * ((_phase == Phase.PAttack || _phase == Phase.Support) ? _timeScale : 1f);
            _clockU += rawDt; _boss.Tick(rawDt);      // ボスの絵はヒットストップ・攻撃の速さ (T) に左右されない
            if (_bgAfterOff != null && (_boss.SignalOff || !_boss.Active)) { var next = _bgAfterOff; SetBackdrop(next); }
            if (_artAfterOff != null && (_boss.SignalOff || !_boss.Active)) SetEnemyArt(_artAfterOff);      // 敵の絵も同じ間に替える (4 段の絵)      // ヴェスカ 4 段の背景: 信号が切れて黒い間に替える
            if (_bgSrc != null && !Mathf.Approximately(_bgMulApplied, BattleReadability.BackdropMul)) ApplyBackdropDim();      // 読みやすさの B を切り替えた (見比べ用の口)
            Tick(dt);
            Frame();
            PushGuiFx();
            Upload();
            NoteHeavyFrame();
            if (plotQuad != null) plotQuad.enabled = true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void DebugKeys()
        {
            if (Input.GetKeyDown(KeyCode.F8)) Show(!Showing);
            if (!Showing) return;
            if (Input.GetKeyDown(KeyCode.Space) && !SimDriven)
            {
                if (_phase == Phase.Idle) { bool crit = _critMode == 1 || (_critMode == 0 && UnityEngine.Random.value < 0.2f); WeaponSheetFamily = _sheetsInTest && !IsDragon(_wi) ? Weapons[_wi].fam + (Weapons[_wi].tier == FxLayerPreload.LegendTier ? FxLayerPreload.LegendSuffix : "") : null; PlayerAttack(_wi, crit, Mathf.RoundToInt(Weapons[_wi].atk + UnityEngine.Random.Range(3, 19)) * (crit ? 3 : 2) / 2); }
                else if (_phase == Phase.Won) ResetEnemy();
            }
            if (Input.GetKeyDown(KeyCode.R)) ResetEnemy();
            if (!SimDriven)
            {
                // ボスと武器の絵の試験 (2026-11-14): K = ボスを替える / J = チャージ → (待機) → もう一度で大技 / H = 武器の絵の入り切り (Space の攻撃)
                if (Input.GetKeyDown(KeyCode.K)) { _demoKind = _demoKind >= BossFx.Kind.VescaFinal ? BossFx.Kind.King : _demoKind + 1; _boss.Clear(); Debug.Log("[Game2DBattleFx] 試験のボス: " + _demoKind); }
                if (Input.GetKeyDown(KeyCode.J) && !_boss.Busy) { if (_boss.Idling) BossHeavy(_demoKind, 3, 12); else BossCharge(_demoKind, 3, 0); }
                if (Input.GetKeyDown(KeyCode.H)) { _sheetsInTest = !_sheetsInTest; Debug.Log("[Game2DBattleFx] 武器の絵: " + (_sheetsInTest ? "あり" : "なし (手描き)")); }
            }
            if (Input.GetKeyDown(KeyCode.C)) _critMode = (_critMode + 1) % 3;
            if (Input.GetKeyDown(KeyCode.T)) { int i = Array.IndexOf(Speeds, _timeScale); _timeScale = Speeds[(i + 1) % Speeds.Length]; }
            if (_phase == Phase.Idle && !SimDriven)
            {
                if (Input.GetKeyDown(KeyCode.RightArrow)) _wi = (_wi + 1) % Weapons.Length;
                if (Input.GetKeyDown(KeyCode.LeftArrow)) _wi = (_wi + Weapons.Length - 1) % Weapons.Length;
            }
        }
#endif

        // =====================================================================
        //  更新 (HTML の update)
        // =====================================================================

        private float FadeA() => _hitAgo == null ? 1f : Mathf.Clamp01(1f - _hitAgo.Value / 0.2f);
        private Pose PoseNow(Plan A, float t) { var p = PoseAtD(A, t); if (p != null) p.a *= FadeA(); return p; }
        /// <summary>武器の姿勢 (BattleMotion の座標は元の床が前提) を、 敵の立ち位置に合わせて下げる。</summary>
        private static Pose PoseAtD(Plan A, float t) { var p = BattleMotion.PoseAt(A, t); if (p != null) p.y += Drop; return p; }
        private static float R(float a, float b) => UnityEngine.Random.Range(a, b);

        private void Tick(float dt)
        {
            _holoStep = (int)(_clockU * 50f);
            foreach (var d in _debris)
            {
                d.t += dt;
                if (d.t > 0) { d.x += d.vx * dt; d.y += d.vy * dt; d.vy += 760 * dt; if (d.y > FLOOR + 2) { d.y = FLOOR + 2; d.vy *= -0.28f; d.vx *= 0.6f; } }
            }
            _debris.RemoveAll(d => d.t >= d.life);
            if (_hitAgo != null) _hitAgo += dt;
            _guiShake = Mathf.Max(0, _guiShake - dt * 3.2f);
            Game2DHud.ShakeDots = _guiShake > 0.01f ? new Vector2(R(-1, 1), R(-1, 1)) * (_guiShake * _guiShake * 7f) : Vector2.zero;
            if (_critT > -900f) _critT += dt;
            for (int i = 0; i < _dmgs.Count; i++)
            {
                var d = _dmgs[i]; d.t += dt;
                if (d.subHitKick && d.t >= 0f)
                {
                    d.subHitKick = false;
                    if (_phase != Phase.Dying && _phase != Phase.Won)
                    {
                        if (d.holo) _flashCyan = Mathf.Max(_flashCyan, 0.55f);
                        else _flashE = Mathf.Max(_flashE, 0.55f);
                        TriggerRecoil(false);
                    }
                }
                if (d.crit && !d.holo && d.cnt > 0 && !d.slam && d.t >= d.cnt)      // 会心の決め: 数え上げが終わった瞬間 (= 止めが解ける瞬間) にもう一度揺らして、 数字から火花
                { d.slam = true; _shake = Mathf.Max(_shake, 1.6f); _guiShake = Mathf.Max(_guiShake, 0.6f); Burst(d.x, d.y + 8, 14, Yel); }
            }
            _dmgs.RemoveAll(d => d.t >= d.life);
            foreach (var p in _sparks) { p.t += dt; p.x += p.vx * dt; p.y += p.vy * dt; p.vy += 300 * dt; } _sparks.RemoveAll(p => p.t >= p.life);
            foreach (var r in _rings) r.t += dt; _rings.RemoveAll(r => r.t >= r.life);
            foreach (var s in _streaks) s.t += dt; _streaks.RemoveAll(s => s.t >= s.life);
            bool freezing = _freeze > 0f;
            bool preImpactClamp = _phase == Phase.PAttack && _comboSynced && _comboPreImpact && !_comboImpactFired;
            float fxStep = preImpactClamp ? dt * _comboLeadScale : dt;
            float preLimit = Mathf.Max(0f, _comboImpactSec - 0.0005f);
            foreach (var f in _fx)
            {
                if (freezing && f.freezeSync) continue;      // ヒットストップ中は本体の武器スプライトシートを決めコマでピタッと止める
                if (preImpactClamp && ReferenceEquals(f, _weaponPlay))
                    f.t = Mathf.Min(preLimit, f.t + fxStep);
                else
                    f.t += dt;
            }
            if (freezing)
            {
                if (_impactActive) _impactElapsed += dt;
                _freeze -= dt;
                if (_freeze <= 0f)
                {
                    _freeze = 0f;
                    if (_impactActive) { _impactActive = false; _impactReleaseT = 0f; }
                }
                return;
            }
            _flashW = Mathf.Max(0, _flashW - dt * 4); _shake = Mathf.Max(0, _shake - dt * 5); _flashE = Mathf.Max(0, _flashE - dt * 7); _flashCyan = Mathf.Max(0, _flashCyan - dt * 6f); _flashR = Mathf.Max(0, _flashR - dt * 3.2f);
            if (_recoilT >= 0f)
            {
                _recoilT += dt;
                if (_recoilT >= (_recoilHeavy ? RecoilHeavyDur : RecoilLightDur)) _recoilT = -1f;
            }
            if (_impactReleaseT >= 0f)
            {
                _impactReleaseT += dt;
                if (_impactReleaseT >= ImpactRecoverDur) _impactReleaseT = -1f;
            }
            if (preImpactClamp)
            {
                float nextT = Mathf.Min(preLimit, _t + fxStep);
                float usedDt = Mathf.Max(0f, nextT - _t);
                _t = nextT;
                UpdatePlayerAttack(usedDt);
                return;
            }
            _t += dt;
            if (_phase == Phase.PAttack) UpdatePlayerAttack(dt);
            else if (_phase == Phase.Support) UpdateSupport();
            else if (_phase == Phase.EAttack) UpdateEnemyAttack();
            else if (_phase == Phase.Intro) UpdateIntro();
            else if (_phase == Phase.Dot) UpdateDot();
            else if (_phase == Phase.Dying) { _boss.Clear(); _dissolve = Mathf.Clamp01(_t / 1f); if (_t >= 1f) { _phase = Phase.Won; _t = 0; } }
        }

        private void Burst(float x, float y, int n, Col[] cols)
        {
            for (int i = 0; i < n; i++)
            {
                float a = R(0, 6.28f), v = 60 + R(0, 170);
                _sparks.Add(new Spark { x = x, y = y, vx = Mathf.Cos(a) * v, vy = Mathf.Sin(a) * v - 70, life = 0.3f + R(0, 0.45f), c = cols[UnityEngine.Random.Range(0, cols.Length)] });
            }
        }
        private static readonly Col[] Yel = { Col.Hex("#fff8e4"), Col.Hex("#ffeab8"), Col.Hex("#ffd8a0") }, RedC = { Col.Hex("#ffd8cc"), Col.Hex("#e88a7c"), Col.Hex("#b45a4c") }, HoloSpk = { Col.Hex("#d8fcff"), Col.Hex("#87f6ff"), Col.Hex("#36c8f5") };

        /// <summary>床から跳ねる光の瓦礫: 叩きつけの衝撃で床が砕け、 光る破片が上へ飛び散って落ちる (会心は数も勢いも大きい)。</summary>
        private void SpawnDebris(bool crit)
        {
            int n = crit ? 130 : 40; float spread = crit ? 150 : 74, up = crit ? 1.5f : 1f;
            for (int i = 0; i < n; i++)
            {
                float dx = R(-1, 1) * spread; bool big = UnityEngine.Random.value < (crit ? 0.4f : 0.2f);
                _debris.Add(new Debris
                {
                    x = EX + dx, y = FLOOR - 2 + R(0, 3), vx = dx * (1.6f + R(0, 1.8f)), vy = -(280 + R(0, 360)) * up * (0.5f + 0.5f * (1 - Mathf.Abs(dx) / spread)),
                    t = -(crit && i > n * 0.6f ? 0.12f : 0), life = 0.7f + R(0, 0.6f), sz = big ? (crit ? 7 : 5) : (UnityEngine.Random.value < 0.5f ? 4 : 3), spin = UnityEngine.Random.value
                });
            }
            if (crit) _rings.Add(new Ring { x = EX, y = FLOOR - 2, life = 0.5f, r0 = 6, r1 = 160 });
        }

        private void UpdatePlayerAttack(float dt)
        {
            var A = _anim; var p = PoseAtD(A, _t);
            if (p != null && p.seg != null && p.seg.trail && _t - _ghostAt >= 0.0125f) { var g = p.Copy(); _ghosts.Add(g); _ghostAt = _t; }
            if (p != null && p.charge && _t - _cpAt >= 0.0125f)
            {
                _cpAt = _t; var cc = BattleMotion.WeaponCenter(p, A.fam, A.flip);
                for (int i = 0; i < (p.big ? 3 : 1); i++) { float a = R(0, 6.28f), d = 50 + R(0, 50); _cp.Add(new Gather { x = cc.x + Mathf.Cos(a) * d, y = cc.y + Mathf.Sin(a) * d * 0.7f, tx = cc.x, ty = cc.y, life = 0.28f + R(0, 0.12f), big = p.big }); }
                if (UnityEngine.Random.value < (p.big ? 0.22f : 0.1f)) _rings.Add(new Ring { x = cc.x, y = cc.y, life = 0.34f, r0 = p.big ? 70 : 50, r1 = 6 });
            }
            foreach (var q in _cp) q.t += dt; _cp.RemoveAll(q => q.t >= q.life);
            while (_hitIdx < A.hits.Count && _t >= A.hits[_hitIdx].t)
            {
                var h = A.hits[_hitIdx++];
                bool isSword = A.fam == ItemIds.FamilySword;
                float hitPitch = A.fam == ItemIds.FamilyDagger ? 1.1f : 1f;
                if (h.kind == "cut")
                {
                    if (h.fs && _hitAgo == null) _hitAgo = 0;
                    if (_isHologram) _flashCyan = Mathf.Max(_flashCyan, 0.55f); else _flashE = Mathf.Max(_flashE, 0.55f);
                    TriggerRecoil(false);
                    var o = h.off ?? new float[] { 0, 0, 15 };
                    var m = new Streak { a = h.angFixed ? h.ang : isSword ? BattleMotion.TipAngle(A, h.t) : h.ang, t = 0, life = 9, w = 3, thin = true, hold = true, sc = isSword ? 2 : 1, cx = EX + o[0], cy = EY + o[1], bow = o[2] };
                    if (_weaponSheet == null) { _streaks.Add(m); _marks.Add(m); }      // 武器の絵を流す時は、 手描きの痕を出さない
                    Game2DSfx.Hit(A.fam, "slash", false, _isHologram ? hitPitch * 1.12f : hitPitch); continue;      // 斬撃痕が出た瞬間に、 通常の命中音 (最後の会心の演出で hit_crit)。 薄い痕だけ
                }
                if (_hitAgo == null) _hitAgo = 0;
                bool useMultiHits = _subHits != null && _subHits.Length > 1 && h.frac >= 0.99f;
                float multiStep = _subHits != null && _subHits.Length >= 6 ? 0.046f : 0.058f;
                if (_subHits != null && _subHits.Length > 0 && h.frac >= 0.99f)
                {
                    float baseP = _isHologram ? hitPitch * 1.08f : hitPitch;
                    Game2DSfx.Hit(A.fam, h.kind, _subHits[0].crit || _crit, baseP);
                    float vol = _isHologram ? 0.88f : 0.95f;
                    float postImpact = _crit ? ImpactPhase2End : 0f;
                    for (int si = 1; si < _subHits.Length; si++)
                    {
                        float sfxDelay = postImpact > 0f ? postImpact + multiStep * si : multiStep * si;
                        Game2DSfx.HitDelayed(A.fam, h.kind, _subHits[si].crit, sfxDelay, Mathf.Min(1.30f, baseP * (1f + 0.025f * si)), vol);
                    }
                }
                else
                {
                    Game2DSfx.Hit(A.fam, h.kind, _crit, _isHologram ? hitPitch * 1.08f : hitPitch);
                }
                int part = _hitIdx == A.hits.Count ? _dealt - _dealtSoFar : Mathf.Max(1, Mathf.RoundToInt(_dealt * h.frac));
                bool first = _dealtSoFar == 0;      // この攻撃で最初にダメージが入る着弾 (薄い斬撃痕 cut は数えない)
                _dealtSoFar += part;
                int hpPart;
                if (_comboSynced)
                {
                    hpPart = _hitIdx == A.hits.Count
                        ? Mathf.Max(0, _hpDrop - _hpDroppedSoFar)
                        : (_hpDrop > 0 ? Mathf.Max(1, Mathf.RoundToInt(_hpDrop * h.frac)) : 0);
                    if (_hpDroppedSoFar + hpPart > _hpDrop) hpPart = Mathf.Max(0, _hpDrop - _hpDroppedSoFar);
                }
                else
                {
                    hpPart = part;
                }
                _hpDroppedSoFar += hpPart;
                _ehp = Mathf.Max(0, _ehp - hpPart);
                bool big = h.kind == "chop" || h.kind == "slam" || h.kind == "finish" || h.kind == "dragon"; float c = _crit ? 1.5f : 1f;
                if (_crit) _guiShake = (big ? 1f : 0.45f) * (_isHologram ? 0.8f : 1f);
                if (_weaponSheet != null && !_weaponSheetDone)
                {
                    _weaponSheetDone = true;
                    int hitFrame = Mathf.RoundToInt(BattleMotion.SheetClimaxSeconds(WeaponSheetFamily, _crit) * 24f);
                    _weaponPlay = new FxPlay
                    {
                        s = _weaponSheet, x = _weaponSheet.PivotX, y = _weaponSheet.PivotY + Drop, add = false,
                        freezeSync = true, holo = _isHologram, weaponMain = true, holoHitFrame = hitFrame
                    };
                    _fx.Add(_weaponPlay);
                    QaNote("weapon-" + WeaponSheetFamily + (_crit ? "-crit" : "-normal") + (_isHologram ? " [holo]" : ""));
                }
                float dmgX = _comboSynced ? EX : EX + Mathf.Round(R(-15, 15));
                float dmgY = _comboSynced ? 106f : EY - 54 - (h.kind == "slash" ? Mathf.Round(R(0, 12)) : 0);
                int pct = (_comboSynced && first) ? (HitMultPct > 100 ? HitMultPct : 0) : ((!_isHologram && first) ? HitMultPct : 0);
                float cnt = _comboSynced ? 0f : ((!useMultiHits && !_isHologram && pct > 100 && part > 1) ? (_crit ? (big ? 0.16f : CritImpactFreeze) : 0.14f) : 0f);
                if (_isHologram)
                {
                    _flashCyan = 1f; _shake = (big ? 1.3f : 0.65f) * c; _freeze = big ? 0.04f : 0.025f;
                }
                else
                {
                    _flashE = 1f; _shake = (big ? 1.8f : 0.7f) * c; _freeze = big ? 0.05f : 0.03f;
                }
                TriggerRecoil(big || _crit);
                if (_crit && first)
                {
                    // 本体・【再起動】のどちらであっても会心が含まれていれば決めコマで 0.12s ヒットストップ + 案B 白黒反転インパクト
                    if (_weaponPlay != null) _weaponPlay.t = h.t + 1e-4f;
                    _impactActive = true; _impactHologram = _isHologram; _impactElapsed = 0f; _impactReleaseT = -1f;
                    _freeze = Mathf.Max(CritImpactFreeze, cnt);
                    _critT = _comboSynced ? -ImpactPhase2End : -_freeze; _critHolo = _isHologram;
                    _critX = useMultiHits ? EX - 36 : Mathf.RoundToInt(dmgX);
                    _critY = _comboSynced ? 75 : (useMultiHits ? 40 : Mathf.RoundToInt(dmgY) - 4 - 27);
                }
                if (useMultiHits)
                {
                    int n = _subHits.Length;
                    float span = Mathf.Min(104f, (n - 1) * 34f);
                    for (int si = 0; si < n; si++)
                    {
                        int hv = _subHits[si].dmg;
                        bool hc = _subHits[si].crit;
                        float hx = EX - span * 0.5f + span * si / (n - 1f) + Mathf.Round(R(-3f, 3f));
                        float hy = EY - 52f - (si % 2) * 14f - (si / 2) * 6f;
                        float delay = !_crit ? multiStep * si : (si == 0 ? ImpactPhase2End : ImpactPhase2End + multiStep * si);
                        var col = _isHologram
                            ? (hc ? Col.Hex("#5ce6ff") : Col.Hex("#96f8ff"))
                            : (hc ? Col.Hex("#ffb347") : Col.Hex("#ffe27a"));
                        _dmgs.Add(new Dmg
                        {
                            x = hx, y = hy, t = -delay, v = hv, c = col,
                            pct = si == 0 ? pct : 0, crit = hc, holo = _isHologram, multi = true, subHitKick = si >= 1, cnt = 0f,
                            life = hc ? 1.45f : 1.2f
                        });
                    }
                }
                else
                {
                    bool singleCrit = (_subHits != null && _subHits.Length == 1) ? _subHits[0].crit : _crit;
                    var col = _isHologram
                        ? (singleCrit ? Col.Hex("#5ce6ff") : Col.Hex("#96f8ff"))
                        : (singleCrit ? Col.Hex("#ffb347") : Col.Hex("#ffe27a"));
                    _dmgs.Add(new Dmg
                    {
                        x = dmgX, y = dmgY, v = part, c = col,
                        pct = pct, crit = singleCrit, holo = _isHologram, cnt = cnt,
                        life = singleCrit ? (_isHologram ? 1.35f : 1.5f) : (_isHologram ? 1.15f : 1.2f)
                    });
                }
                if (_weaponSheet != null) { _streaks.RemoveAll(x => x.hold); _marks.Clear(); continue; }      // 武器の絵が形を受け持つ: 手描きの火花・斬撃痕・輪・瓦礫・白い閃光は出さない
                Burst(EX, EY, Mathf.RoundToInt((big ? 28 : 14) * c), _isHologram ? HoloSpk : Yel);
                if (h.kind == "dragon")
                {
                    _streaks.Add(new Streak { a = 0, life = 0.4f, w = 6, sc = 4, cx = EX, cy = EY }); _streaks.Add(new Streak { a = -22, t = 0.02f, life = 0.35f, w = 5, sc = 2, cx = EX, cy = EY }); _streaks.Add(new Streak { a = 24, t = 0.04f, life = 0.35f, w = 5, sc = 2, cx = EX, cy = EY });
                    _rings.Add(new Ring { x = EX, y = EY, life = 0.55f, r0 = 6, r1 = 170 }); _rings.Add(new Ring { x = EX, y = EY, life = 0.35f, r0 = 4, r1 = 100 }); _flashW = 1; _shake = 2.6f;
                }
                else if (h.kind == "finish")
                {
                    _streaks.RemoveAll(x => x.hold); foreach (var m in _marks) _streaks.Add(new Streak { a = m.a, life = 0.3f, w = 5, cx = m.cx, cy = m.cy, bow = m.bow }); _marks.Clear();
                    _rings.Add(new Ring { x = EX, y = EY, life = 0.45f, r0 = 6, r1 = 120 }); _rings.Add(new Ring { x = EX, y = EY, life = 0.3f, r0 = 4, r1 = 70 }); _flashW = 0.9f;
                }
                else if (h.kind == "slam")
                {
                    _rings.Add(new Ring { x = EX, y = EY + 14, life = 0.42f, r0 = 8, r1 = 100 }); _rings.Add(new Ring { x = EX, y = EY + 14, life = 0.3f, r0 = 8, r1 = 64 });
                    if (_crit) _rings.Add(new Ring { x = EX, y = EY + 14, life = 0.55f, r0 = 8, r1 = 150 });
                    _flashW = _crit ? 0.9f : 0.5f;
                }
                else if (h.kind == "chop")
                {
                    if (A.fam == ItemIds.FamilyAxe) SpawnDebris(_crit);
                    _streaks.RemoveAll(x => x.hold); _marks.Clear();
                    _streaks.Add(new Streak { a = h.angFixed ? h.ang : isSword ? BattleMotion.TipAngle(A, h.t) : 90, sc = isSword ? 2 : 1, life = 0.3f, w = _crit ? 7 : 5 });
                    _rings.Add(new Ring { x = EX, y = FLOOR - 4, life = 0.4f, r0 = 6, r1 = _crit ? 130 : 90 }); _flashW = _crit ? 0.9f : 0.45f;
                }
                else
                {
                    var o = h.off ?? new float[] { 0, 0, 15 };
                    _streaks.Add(new Streak { a = h.ang, life = 0.22f, w = 3, cx = EX + o[0], cy = EY + o[1], bow = o[2] });
                }
            }
            if (_t >= A.total)
            {
                _ghosts.Clear(); _cp.Clear();
                if (_ehp <= 0)
                {
                    if (!_comboHoldDeath) { _phase = Phase.Dying; _t = 0; }
                }
                else { _phase = Phase.Idle; _t = 0; }
            }
        }
        private float _ghostAt = -1;

        /// <summary>敵の出現: 真っ黒な影が立っている → 網点で徐々に姿が見えてくる → 見えきった瞬間に、 ほんの少し光る。 落ちてはこない。</summary>
        private void UpdateIntro()
        {
            if (!_landed && _t >= _revealT0 + RevealDur) { _landed = true; _flashE = 0.45f; }
            if (_t >= _introEnd) { _phase = Phase.Idle; _t = 0; }
        }

        /// <summary>敵を真っ黒な影にする (k: 1 = 真っ黒 → 0 = 見える)。 豆腐の 3 つの面を、 濃さに応じた網点で黒く塗りつぶす。</summary>
        private void Silhouette(float k, int feet)
        {
            if (k <= 0.001f) return;
            int x = EX - 50, y = feet - 120, d = 10, w = 100, h = 120;
            var black = new Col(2, 2, 4);
            System.Action<int, int, int, int> fill = (rx, ry, rw, rh) =>
            {
                for (int j = ry; j < ry + rh; j++) for (int i = rx; i < rx + rw; i++)
                    if (k * 16f > BattleCanvas.Bayer[(j & 3) * 4 + (i & 3)] || k >= 0.999f) _c.Put(i, j, black, 1f);
            };
            fill(x, y + d, w, h - d); fill(x + 4, y, w + 3, d); fill(x + w, y + d, 7, h - d);
        }

        /// <summary>戦闘への切り替わり: 横縞のブラインドが、 帯ごとに時間差で網点を抜きながら開く (閉じた状態 = 真っ黒 → 開いた状態 = 戦闘の画面)。</summary>
        private void Blinds(float t)
        {
            const int band = 6; int bands = (H + band - 1) / band;
            for (int b = 0; b < bands; b++)
            {
                float delay = ((b * 7) % bands) / (float)bands * 0.14f, u = Cl((t - 0.02f - delay) / 0.14f, 0, 1), cover = 1f - u * u * (3 - 2 * u);
                if (cover <= 0.001f) continue;
                for (int y = b * band; y < Mathf.Min(H, (b + 1) * band); y++)
                    for (int x = 0; x < W; x++)
                        if (cover * 16f > BattleCanvas.Bayer[(y & 3) * 4 + (x & 3)]) _c.Put(x, y, new Col(2, 2, 4), 1f);
            }
        }

        // ── 敵の攻撃 (画面の手前へ飛び込んでくる) ──
        private const float EWind = 0.42f, ELunge = 0.12f, ERecover = 0.45f;
        private struct EPose { public int y, dx; public float glow; }
        private EPose EnemyPose()
        {
            if (_phase == Phase.EAttack)
            {
                float t = _t;
                if (t < EWind) { float u = t / EWind; return new EPose { y = Mathf.RoundToInt(Mathf.Lerp(0, -6, u * u * (3 - 2 * u))), glow = u, dx = Mathf.RoundToInt(Mathf.Lerp(0, -4, u * u * (3 - 2 * u))) }; }
                if (t < EWind + ELunge) { float u = (t - EWind) / ELunge; return new EPose { y = Mathf.RoundToInt(Mathf.Lerp(-6, 30, u * u)), glow = 1 }; }
                float v = Mathf.Clamp01((t - EWind - ELunge) / ERecover); return new EPose { y = Mathf.RoundToInt(Mathf.Lerp(30, 0, 1 - (1 - v) * (1 - v))), glow = 1 - v };
            }
            if (_recoilT >= 0f && _freeze <= 0f && (_phase == Phase.PAttack || _phase == Phase.Support || _phase == Phase.Idle))
            {
                int rdx = _recoilHeavy
                    ? (_recoilT < 0.045f ? 2 : _recoilT < 0.085f ? -1 : 0)
                    : (_recoilT < 0.05f ? 1 : 0);
                return new EPose { dx = rdx };
            }
            return new EPose();
        }

        private void UpdateEnemyAttack()
        {
            if (!_hitDone && _t >= EWind + ELunge)
            {
                _hitDone = true; _flashR = 1; _shake = 1.3f; _freeze = 0.06f; EnemyHitLanded = true;
                if (_taken > 0) { Game2DSfx.Play("hit_enemy"); } else Game2DSfx.Play("block");
                _dmgs.Add(new Dmg { x = EX, y = 178, v = _taken, c = Col.Hex("#ff6a5a") });
                if (_enemyMoveSheet != null)
                {
                    // ボスの通常攻撃の絵 (#354・流し始めは EnemyAttack): 手描きの赤い斬撃と火花は出さない
                    QaNote(_enemyMoveName);
                    _enemyMoveSheet = null;
                }
                else
                {
                    _streaks.Add(new Streak { a = 28, life = 0.3f, w = 3, red = true, low = true }); _streaks.Add(new Streak { a = 34, t = -0.04f, life = 0.3f, w = 3, red = true, low = true }); _streaks.Add(new Streak { a = 22, t = -0.08f, life = 0.3f, w = 3, red = true, low = true });
                    Burst(EX, 205, 14, RedC);
                }
            }
            if (_t >= EWind + ELunge + ERecover) { _phase = Phase.Idle; _t = 0; }
        }

        // =====================================================================
        //  描画 (すべて dot)
        // =====================================================================

        private static Col Hx(string s) => Col.Hex(s);
        private static float Cl(float v, float a, float b) => Mathf.Max(a, Mathf.Min(b, v));
        private static float EaseOutF(float t) => 1 - (1 - t) * (1 - t);

        /// <summary>仮の背景の下地 (背景 + 暖色の暗がり + 白熱灯の光だまり + 四隅の暗がり) は 1 度だけ作る。 戦闘ごとの背景 (<see cref="SetBackdrop"/>) はこれを通さず、 絵のまま。</summary>
        private void BuildBase()
        {
            _base = new uint[W * H];
            if (_bg != null)
                for (int i = 0; i < W * H; i++)
                {
                    float r = _bg.d[i * 4], g = _bg.d[i * 4 + 1], b = _bg.d[i * 4 + 2];
                    _base[i] = BattleCanvas.Pack((int)(r * 0.66f + 17), (int)(g * 0.58f + 7), (int)(b * 0.5f + 2));
                }
            else for (int i = 0; i < W * H; i++) _base[i] = BattleCanvas.Pack(17, 7, 2);
            var keep = _c.FB; Array.Copy(_base, keep, W * H);
            _c.glowA = 0.16f;
            _c.Dglow(EX, 96, 250, 200, Hx("#ffd09c"), 0.55f, true); _c.Dglow(EX, 120, 120, 100, Hx("#ffc48c"), 0.5f, true);
            _c.Dglow(EX, FLOOR + 4, 190, 34, Hx("#ffc88c"), 0.8f, true); _c.glowA = -1f;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float dx = (x - W / 2f) / 340f, dy = (y - 120) / 250f, d = Mathf.Sqrt(dx * dx + dy * dy); if (d < 0.42f) continue;
                    float lv = Cl((d - 0.42f) / 0.6f, 0, 1) * 16 * 0.9f; if (lv > BattleCanvas.Bayer[(y & 3) * 4 + (x & 3)]) _c.Put(x, y, new Col(8, 3, 0), 0.4f);
                }
            Array.Copy(keep, _base, W * H);
        }

        private static void EnsureBorderRays()
        {
            if (_borderRays != null) return;
            var rays = new bool[W * H];
            for (int idx = 0; idx < 44; idx++)
            {
                float a = idx * (Mathf.PI * 2f / 44f) + ((idx * 7) % 5) * 0.018f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                float rIn = 148f + (idx & 3) * 18f, rOut = 300f;
                int x0 = Mathf.RoundToInt(EX + ca * rIn), y0 = Mathf.RoundToInt(EY + sa * rIn * 0.72f);
                int x1 = Mathf.RoundToInt(EX + ca * rOut), y1 = Mathf.RoundToInt(EY + sa * rOut * 0.72f);
                int lw = (idx % 3 == 0) ? 2 : 1;
                int dx = Mathf.Abs(x1 - x0), dy = -Mathf.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx + dy, hw = lw >> 1;
                for (int n = 0; n < 1000; n++)
                {
                    for (int j = 0; j < lw; j++)
                        for (int i = 0; i < lw; i++)
                        {
                            int px = x0 + i - hw, py = y0 + j - hw;
                            if (px >= 0 && py >= 0 && px < W && py < H) rays[py * W + px] = true;
                        }
                    if (x0 == x1 && y0 == y1) break;
                    int e2 = 2 * err;
                    if (e2 >= dy) { err += dy; x0 += sx; }
                    if (e2 <= dx) { err += dx; y0 += sy; }
                }
            }
            _borderRays = rays;
        }

        // ── 敵の絵 (2026-12-06): Resources/Game2D/EnemyArt/<敵の id>.png.bytes (元は Captures/enemy_art/adopted/)。 絵の 1 画素 = 2 dot (最近傍)。
        //   ファイル名 = 敵の id (精鋭・ヴェスカ 2〜3 段は元の絵の写しを同じ名前の決まりで置く ── id は解釈しない)。 絵の無い敵は豆腐のまま ──
        public const string EnemyArtDir = "Game2D/EnemyArt/";
        private readonly Dictionary<string, BSprite> _arts = new Dictionary<string, BSprite>();
        private BSprite _art; private int _artX0, _artY0, _artW, _artH;      // 不透明な範囲 (絵の画素)。 足もと = その下の端
        private string _artAfterOff;                                          // ヴェスカ 4 段: 信号が切れた所で替える絵 (背景の _bgAfterOff と同じ間)
        /// <summary>体の幅と高さ (dot)。 豆腐は 100×120。</summary>
        private int BodyW => _art != null ? _artW * 2 : 100;
        private int BodyH => _art != null ? _artH * 2 : 120;
        /// <summary>頭上の印の基準の足もと: 頭の高さに付いていく (豆腐の高さ 120 からの差)。 大きなボスは、 上の秘宝の列にかからない所で止める (体の上の端に重なる)。</summary>
        private int HeadFeet(int feet) => Mathf.Max(feet - (BodyH - 120), BattleMotion.FloorY - 13);
        /// <summary>揺れを含めない頭上の基準 (HP の棒・頭上に触る範囲)。</summary>
        public int HeadFeetNow => HeadFeet(FLOOR);

        /// <summary>戦闘の入りで敵の絵を替える。 id = null・絵が無い時は豆腐。</summary>
        public void SetEnemyArt(string id)
        {
            _artAfterOff = null; _art = null;
            if (string.IsNullOrEmpty(id)) return;
            if (!_arts.TryGetValue(id, out var s))
            {
                var a = Resources.Load<TextAsset>(EnemyArtDir + id + ".png");
                if (a != null) { var t = new Texture2D(2, 2, TextureFormat.RGBA32, false); if (t.LoadImage(a.bytes)) s = new BSprite(t); Destroy(t); Resources.UnloadAsset(a); }
                if (s == null) Debug.LogWarning("[Game2DBattleFx] Resources/" + EnemyArtDir + id + ".png.bytes が無い (豆腐で出す)");
                _arts[id] = s;
            }
            if (s == null) return;
            int x0 = s.w, y0 = s.h, x1 = -1, y1 = -1;
            for (int j = 0; j < s.h; j++) for (int i = 0; i < s.w; i++)
                    if (s.d[(j * s.w + i) * 4 + 3] >= 128) { if (i < x0) x0 = i; if (i > x1) x1 = i; if (j < y0) y0 = j; if (j > y1) y1 = j; }
            if (x1 < 0) return;
            _art = s; _artX0 = x0; _artY0 = y0; _artW = x1 - x0 + 1; _artH = y1 - y0 + 1;
        }

        /// <summary>敵の絵を打つ (絵の 1 画素 = 2×2 dot)。 flash / glow / cyan / darkMul は豆腐と同じ意味。 sil = 黒い影の濃さ (出現)。
        /// solid を渡すと形だけを単色で塗る (インパクトのコマ)・rim = その上の端の色。 mask を渡すと不透明 dot 位置を記録する。</summary>
        private void Art(int cx, int feet, float flash, float glow, float cyan, float darkMul, float sil = 0f, Col? solid = null, Col? rim = null, bool[] mask = null)
        {
            var s = _art; int bx = cx - _artW, by = feet - _artH * 2;
            bool pureWhite = flash > 0.75f;
            float ga = 0.32f * glow, fa = flash > 0.05f ? 0.7f * flash : 0f, ca = cyan > 0.02f ? Mathf.Min(1f, 0.55f * cyan) : 0f;
            for (int j = 0; j < _artH; j++)
                for (int i = 0; i < _artW; i++)
                {
                    int o = ((_artY0 + j) * s.w + _artX0 + i) * 4; if (s.d[o + 3] < 128) continue;
                    float r, g, b;
                    if (solid != null)
                    {
                        var c = rim != null && (_artY0 + j == 0 || s.d[o - s.w * 4 + 3] < 128) ? rim.Value : solid.Value; r = c.r; g = c.g; b = c.b;
                    }
                    else if (pureWhite)
                    {
                        r = 255f; g = 255f; b = 255f;
                    }
                    else
                    {
                        r = s.d[o] * darkMul; g = s.d[o + 1] * darkMul; b = s.d[o + 2] * darkMul;
                        if (ga > 0) { r += (255 - r) * ga; g += (60 - g) * ga; b += (40 - b) * ga; }
                        if (fa > 0) { r += (255 - r) * fa; g += (248 - g) * fa; b += (226 - b) * fa; }
                        if (ca > 0) { r += (140 - r) * ca; g += (242 - g) * ca; b += (255 - b) * ca; }
                    }
                    for (int q = 0; q < 4; q++)
                    {
                        int px = bx + i * 2 + (q & 1), py = by + j * 2 + (q >> 1);
                        if (mask != null && px >= 0 && px < W && py >= 0 && py < H)
                        {
                            int idx = py * W + px;
                            if (idx < mask.Length) mask[idx] = true;
                        }
                        if (sil > 0.001f && (sil >= 0.999f || sil * 16f > BattleCanvas.Bayer[(py & 3) * 4 + (px & 3)])) _c.PutRgb(px, py, 2, 2, 4, 1f, false);
                        else _c.PutRgb(px, py, r, g, b, 1f, false);
                    }
                }
        }

        /// <summary>敵の体: 絵があれば絵 (足もとに網点の影)、 無ければ豆腐。 sil = 出現の黒い影の濃さ。</summary>
        private void Body(int cx, int feet, Col tone, float flash, float glow, float cyan, float darkMul, float sil = 0f)
        {
            if (_art == null) { Tofu(cx, feet, 100, 120, tone, flash, glow, cyan, darkMul); Silhouette(sil, feet); return; }
            int hw = Mathf.RoundToInt(BodyW * 0.6f);
            for (int i = -hw; i < hw; i++) for (int j = -2; j <= 2; j++) if (((i + j) & 1) != 0) _c.Put(cx + i, feet + 1 + j, new Col(0, 0, 0), 0.5f);   // 床の影 (網点・豆腐と同じ)
            Art(cx, feet, flash, glow, cyan, darkMul, sil);
        }
        private void BodySolid(int cx, int feet, Col solid, bool whiteRim, bool holoRim = false, bool[] mask = null)
        {
            if (_art == null) { TofuSolid(cx, feet, 100, 120, solid, whiteRim, holoRim); return; }
            Art(cx, feet, 0, 0, 0, 1f, 0f, solid, whiteRim ? (holoRim ? new Col(135, 246, 255) : new Col(255, 248, 228)) : (Col?)null, mask);
        }

        private void TofuSolid(float cx, float feet, int w, int h, Col solid, bool whiteRim, bool holoRim = false)
        {
            int x = Mathf.RoundToInt(cx - w / 2f), y = Mathf.RoundToInt(feet - h), d = 10;
            _c.Rect(x, y + d, w, h - d, solid);
            _c.Rect(x + 4, y, w + 3, d, solid);
            _c.Rect(x + w, y + d, 7, h - d, solid);
            if (whiteRim)
            {
                var rim = holoRim ? new Col(135, 246, 255) : new Col(255, 248, 228);
                _c.Rect(x + 4, y, w + 3, 2, rim);
                _c.Rect(x, y + d, 2, h - d, rim);
                _c.Rect(x + w + 5, y + d, 2, h - d, rim);
            }
        }

        /// <summary>豆腐 (敵・仮)。 白熱灯に上から照らされる: 上が白く灯り、 下と側面は暗く落ちる (網点で遷移)。 拡縮はしない。</summary>
        private void Tofu(float cx, float feet, int w, int h, Col tone, float flash, float glow, float flashCyan = 0f, float darkMul = 1f)
        {
            int x = Mathf.RoundToInt(cx - w / 2f), y = Mathf.RoundToInt(feet - h), d = 10;
            Func<float, Col> sh = k => new Col(Cl((tone.r + k) * darkMul, 0, 255), Cl((tone.g + k) * darkMul, 0, 255), Cl((tone.b + k) * darkMul, 0, 255));
            int cxi = Mathf.RoundToInt(cx), fe = Mathf.RoundToInt(feet);
            for (int i = -Mathf.RoundToInt(w * 0.6f); i < Mathf.RoundToInt(w * 0.6f); i++) for (int j = -2; j <= 2; j++) if (((i + j) & 1) != 0) _c.Put(cxi + i, fe + 1 + j, new Col(0, 0, 0), 0.5f);   // 床の影 (網点)
            _c.Rect(x + w, y + d, 7, h - d, sh(-128));
            _c.Rect(x + 4, y, w + 3, d, sh(-20));
            _c.DitherRect(x, y + d, w, h - d, sh(-34), sh(-124));
            var warm = flashCyan > 0.1f ? new Col(165, 248, 255) : new Col(255 * darkMul, 226 * darkMul, 170 * darkMul);
            _c.Rect(x, y + d, w, 1, warm, 0.55f); _c.Rect(x, y + d, 1, h - d, warm, 0.35f);
            for (int i = 0; i < 26; i++) _c.Put(x + 6 + ((i * 37) % (w - 12)), y + d + 8 + ((i * 53) % (h - d - 16)), new Col(0, 0, 0), 0.18f);
            var amber = new Col(255 * darkMul, 160 * darkMul, 70 * darkMul); _c.Rect(x, y + d, w, h - d, amber, 0.1f); _c.Rect(x + 4, y, w + 3, d, amber, 0.1f);
            if (glow > 0) { var red = new Col(255, 60, 40); _c.Rect(x, y + d, w, h - d, red, 0.32f * glow); _c.Rect(x + 4, y, w + 3, d, red, 0.32f * glow); }
            if (flash > 0.75f) { _c.Rect(x, y + d, w, h - d, White, 1f); _c.Rect(x + 4, y, w + 3, d, White, 1f); _c.Rect(x + w, y + d, 7, h - d, White, 1f); }
            else if (flash > 0.05f) { var wh = new Col(255, 248, 226); float fa = 0.7f * flash; _c.Rect(x, y + d, w, h - d, wh, fa); _c.Rect(x + 4, y, w + 3, d, wh, fa); _c.Rect(x + w, y + d, 7, h - d, wh, fa); }
            if (flashCyan > 0.02f) { var cy = new Col(140, 242, 255); float fa = Mathf.Min(1f, 0.55f * flashCyan); _c.Rect(x, y + d, w, h - d, cy, fa); _c.Rect(x + 4, y, w + 3, d, cy, fa); _c.Rect(x + w, y + d, 7, h - d, cy, fa); }
        }

        private void Frame()
        {
            int sx = _shake > 0 ? Mathf.RoundToInt(R(-1, 1) * _shake * 2) : 0, sy = _shake > 0 ? Mathf.RoundToInt(R(-1, 1) * _shake) : 0;
            var ep = EnemyPose();
            var tone = Hx("#a8c498");
            bool inImpactFreeze = _impactActive && _freeze > 0f;
            int impactStage = !inImpactFreeze ? (_impactReleaseT >= 0f ? 3 : 0)
                            : _impactElapsed < ImpactPhase1End ? 1
                            : _impactElapsed < ImpactPhase2End ? 2 : 3;

            int ecx = EX + ep.dx, efeet = FLOOR + ep.y;
            int bw = BodyW, bh = BodyH;
            int ex0 = ecx - bw / 2, ex1 = ecx + bw / 2 + (_art != null ? 0 : 7), eyTop = efeet - bh, eyBody = _art != null ? eyTop : eyTop + 10, eyBot = efeet;

            if (impactStage == 1)
            {
                // 案B Phase 1 (0..40ms): 白地 × 黒閃 ネガインパクトフレーム + 敵黒シルエット内の白抜きカウンターチェンジ
                EnsureBorderRays();
                uint paper = BattleCanvas.Pack(248, 240, 222), ink = BattleCanvas.Pack(16, 12, 18);
                var fb = _c.FB;
                for (int i = 0; i < W * H; i++) fb[i] = _borderRays[i] ? ink : paper;
                bool[] enemyMask = null;
                if (_art != null || _phase == Phase.Won)
                {
                    if (_enemySolidMask == null) _enemySolidMask = new bool[W * H];
                    Array.Clear(_enemySolidMask, 0, _enemySolidMask.Length);
                    enemyMask = _enemySolidMask;
                }
                if (_phase != Phase.Won) BodySolid(ecx, efeet, new Col(16, 12, 18), false, false, enemyMask);
                DrawEffects(1, ex0, ex1, eyTop, eyBody, eyBot, enemyMask);
                for (int py = EY - 1; py <= EY + 1; py++)
                {
                    if (py < 0 || py >= H) continue;
                    int row = py * W;
                    for (int px = 0; px < W; px++)
                    {
                        bool onEnemy = enemyMask != null
                            ? enemyMask[row + px]
                            : ((px >= ex0 && px < ex1 && py >= eyBody && py < eyBot) || (px >= ex0 + 4 && px < ex1 && py >= eyTop && py < eyBody));
                        fb[row + px] = onEnemy ? paper : ink;
                    }
                }
                sx = _impactElapsed < 0.02f ? -2 : 2; sy = _impactElapsed < 0.02f ? 1 : -1;
            }
            else if (impactStage == 2)
            {
                // 案B Phase 2 (40..80ms): 漆黒 × 純白芯 + 武器固有色 (再起動ホログラム時はシアン) ポジインパクトフレーム
                EnsureBorderRays();
                uint pitch = _impactHologram ? BattleCanvas.Pack(8, 12, 18) : BattleCanvas.Pack(10, 8, 12);
                uint rayCol = _impactHologram ? BattleCanvas.Pack(28, 76, 98) : BattleCanvas.Pack(68, 54, 48);
                uint blaze = _impactHologram ? BattleCanvas.Pack(228, 254, 255) : BattleCanvas.Pack(255, 250, 234);
                bool firstHalf = _impactElapsed < 0.06f;
                var fb = _c.FB;
                for (int i = 0; i < W * H; i++) fb[i] = firstHalf && _borderRays[i] ? rayCol : pitch;
                if (_phase != Phase.Won) BodySolid(ecx, efeet, _impactHologram ? new Col(12, 22, 30) : new Col(20, 16, 22), true, _impactHologram);
                DrawEffects(2, ex0, ex1, eyTop, eyBody, eyBot);
                if (firstHalf)
                {
                    for (int py = EY - 1; py <= EY; py++)
                        if (py >= 0 && py < H) { int row = py * W; for (int px = 0; px < W; px++) fb[row + px] = blaze; }
                }
                sx = firstHalf ? -1 : 1; sy = firstHalf ? 1 : -1;
            }
            else
            {
                float bgMul = 1f;
                if (impactStage == 3)
                {
                    if (inImpactFreeze) bgMul = 0.18f;
                    else
                    {
                        float uRec = Mathf.Clamp01(_impactReleaseT / ImpactRecoverDur);
                        bgMul = 0.18f + 0.82f * (1f - (1f - uRec) * (1f - uRec));
                        int si = Mathf.Min(ImpactShakeSeq.GetLength(0) - 1, (int)(_impactReleaseT / 0.02f) + 1);
                        sx = Mathf.RoundToInt(ImpactShakeSeq[si, 0] * 1.15f);
                        sy = Mathf.RoundToInt(ImpactShakeSeq[si, 1] * 1.15f);
                    }
                }
                if (bgMul >= 0.999f) Array.Copy(_base, _c.FB, W * H);
                else
                {
                    var fb = _c.FB;
                    for (int i = 0; i < W * H; i++)
                    {
                        uint v = _base[i];
                        fb[i] = BattleCanvas.Pack(Mathf.RoundToInt((v & 255) * bgMul), Mathf.RoundToInt(((v >> 8) & 255) * bgMul), Mathf.RoundToInt(((v >> 16) & 255) * bgMul));
                    }
                }
                float tofuDark = impactStage == 3 ? Mathf.Max(0.40f, bgMul) : 1f;
                if (_phase != Phase.Won)
                {
                    if (_phase == Phase.Dying)
                    {
                        Body(EX, FLOOR, tone, 0, 0, 0, tofuDark); float d = _dissolve;
                        for (int r = 0; r < bh + 4; r += 2)
                        {
                            float gate = r / (bh + 4f) * 0.55f, a = Cl(1 - (d - gate) / 0.45f, 0, 1); int yy = FLOOR - bh - 2 + r; if (a >= 1) continue;
                            for (int j = 0; j < 2; j++) for (int x = EX - bw / 2 - 2; x < EX + bw / 2 + 12; x++)
                                if (x >= 0 && x < W && BattleCanvas.Bayer[((yy + j) & 3) * 4 + (x & 3)] / 16f >= a) { int i = (yy + j) * W + x; if (i >= 0 && i < W * H) _c.FB[i] = _base[i]; }      // 帯ごとに時間差で、 網点で背景へ抜く
                        }
                    }
                    else if (_phase == Phase.Intro)
                    {
                        float u = Cl((_t - _revealT0) / RevealDur, 0, 1);
                        Body(EX, FLOOR, tone, _flashE, 0, 0, 1f, 1f - u * u * (3f - 2f * u));
                    }
                    else Body(ecx, efeet, tone, _flashE, ep.glow, _flashCyan, tofuDark);
                }
                _boss.PreDark(_c);      // 大技の暗幕 (見本で、 効果を貼る前の舞台に掛けている物)
                DrawEffects(0, ex0, ex1, eyTop, eyBody, eyBot);
                _boss.DrawLayers(_c);   // 大技のコマ・王の赤いフィルター・ヴェスカの凍った画面と破片
            }
            if (_flashR > 0)
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
                    {
                        float dx = (x - W / 2f) / 240f, dy = (y - H / 2f) / 135f, d = Mathf.Sqrt(dx * dx + dy * dy), lv = Cl((d - 0.55f) / 0.7f, 0, 1) * _flashR * 14;
                        if (lv > BattleCanvas.Bayer[(y & 3) * 4 + (x & 3)]) _c.Put(x, y, new Col(170, 24, 12), 0.7f);      // 被弾の赤い縁 (網点)
                    }
            // 白黒反転の瞬間 (0.08秒間: Phase 1〜2) だけ UI (HPバー・手札・文字) を一時非表示にし、HTMLプレビュー通りの全画面シルエットを見せる
            bool hideForImpact = impactStage == 1 || impactStage == 2;
            if (!hideForImpact)
            {
                var lcd = Game2DBattleLcd.Drawing ? Game2DBattleLcd.Instance : null;
                if (SimDriven && (_phase == Phase.Idle || _phase == Phase.Dot) && !_boss.Busy && !_comboUiActive) { DrawMarks(ecx, efeet); if (lcd != null) lcd.DrawHead(_c, ecx, HeadFeet(efeet)); }
                if (SimDriven && _phase != Phase.Intro && _phase != Phase.Won) { if (lcd != null) lcd.DrawBar(_c, _phase == Phase.Dying ? Cl(1 - _dissolve / 0.45f, 0, 1) : 1f); }      // 撃破: 体のいちばん上の帯 (gate 0) と同じ割合で頭上の棒も抜く      // 演出の絵 (大技のコマ) より手前・ダメージの数字より奥
                if (SimDriven && lcd != null) lcd.DrawUi(_c);      // 手札・出目・左下・右下 (ダメージの数字より奥)
                foreach (var d in _dmgs)
                {
                    if (d.t < 0f || d.t >= d.life || (d.life - d.t < 0.16f && ((int)(d.t * 30) & 1) == 0)) continue;      // 遅延待機中は非表示・消え際は明滅
                    float ts = d.t - d.cnt; bool counting = ts < 0;      // ts = 決めからの時間
                    int v = d.v, step = 0;
                    if (counting)      // 倍率の前の値から加速して数え上げる (6 段・最後の 1 段で大きく跳ねる)
                    {
                        step = Mathf.Min(5, (int)(d.t / d.cnt * 6f)); float k = step / 6f;
                        int b = Mathf.Max(1, d.v * 100 / d.pct); v = b + Mathf.RoundToInt((d.v - b) * k * k * k);
                    }
                    // 位置: 数え上げ中は 1 ドット刻む。 会心の決めは下へ叩きつけて 1 度跳ね返り、 単発本体会心はその場で脈打ち、 連撃・ホログラムは緩やかに浮く
                    int dy = counting ? -(step & 1)
                           : d.crit && ts < 0.04f ? 3 : d.crit && ts < 0.08f ? -2
                           : d.crit && !d.holo && !d.multi ? 0 : -Mathf.RoundToInt(Mathf.Min(1, ts / 0.65f) * (d.multi ? 12 : 18));
                    string num = "-" + v; int xi = Mathf.RoundToInt(d.x), y0 = Mathf.RoundToInt(d.y) - 4, yi = y0 + dy;
                    int right = xi + Game2DJpFont.Width("-" + d.v), nx = right - Game2DJpFont.Width(num) * 2;      // 右端をそろえる (桁が増えても倍率の字が動かない)
                    var col = d.c;
                    if (d.crit && !counting)
                    {
                        if (d.holo)
                        {
                            col = ts < 0.06f ? Hx("#e8feff") : ((int)(ts * 8) & 1) == 0 ? d.c : Hx("#a8f8ff");
                            for (int g = 0; g < 4; g++) Text35(num, nx + (g == 0 ? -2 : g == 1 ? 2 : 0), yi + (g == 2 ? -2 : g == 3 ? 2 : 0), 2, Hx("#24c6f5"), 0, true, 0.2f, true, false);
                        }
                        else
                        {
                            col = ts < 0.05f ? new Col(255, 255, 255) : ts < 0.1f ? Hx("#fff0c8") : ((int)(ts * 8) & 1) == 0 ? d.c : Hx("#ffc866");      // 白 → 橙の濃淡で脈打つ (8 コマ/秒)
                            if (d.cnt > 0 && ts < 0.09f) { int hh = ts < 0.03f ? 3 : ts < 0.06f ? 2 : 1; _c.Rect(0, yi + Game2DJpFont.Cell - hh / 2, W, hh, Hx("#fff0c8"), 0.8f - ts * 6f, true); }      // 横一閃
                            if (ts < 0.14f) for (int j = 1; j <= 3; j++) Text35(num, nx - j * Mathf.RoundToInt(5 - ts * 28), yi, 2, Hx("#ff7a1e"), 0, true, 0.45f / j * (1 - ts / 0.14f), true, false);      // 左へ流れる残像 (加算)
                            for (int g = 0; g < 4; g++) Text35(num, nx + (g == 0 ? -2 : g == 1 ? 2 : 0), yi + (g == 2 ? -2 : g == 3 ? 2 : 0), 2, Hx("#ff8a2a"), 0, true, 0.2f, true, false);      // 発光 (加算)
                        }
                    }
                    Text35(num, nx, yi, 2, col, 0, d.crit);      // 会心は斜体
                    if (d.pct > 0 && ts < 0.75f)      // 倍率 (会心込み) を数字の右下に。 数え上げの間は明滅、 決めの後は暗くなって先に消える
                    {
                        var mc = d.t < 0.04f || (counting && (step & 1) == 0) ? Hx("#fff6e0") : ts < 0.25f ? d.c : ts < 0.5f ? Hx("#c98c3a") : Hx("#7d5a2c");
                        Text35(d.pct + "%", right + 3, y0 + 12 - (d.t < 0.04f ? 2 : 0), 1, mc, 0, d.crit);
                    }
                }
                if (_phase == Phase.PAttack && _anim != null && _anim.fam == "dragon") DragonLine(_t);
                DrawSupportBanner();
                if (_flashW > 0 && impactStage == 0) for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (_flashW * 16 > BattleCanvas.Bayer[(y & 3) * 4 + (x & 3)]) _c.Put(x, y, _isHologram ? new Col(150, 248, 255) : new Col(255, 248, 232), 0.4f, true);
                if (_critT >= 0 && _critT < 1.1f && !(_critT > 0.95f && ((int)(_critT * 30) & 1) == 0))      // 会心の決めの瞬間に左から滑り込み、 明滅してから落ち着く
                {
                    int slide = _critT < 0.04f ? -20 : _critT < 0.08f ? 3 : 0;
                    var cc = _critT < 0.32f && ((int)(_critT / 0.04f) & 1) == 0 ? new Col(255, 255, 255) : (_critHolo ? Hx("#5ce6ff") : Hx("#ffb347"));
                    Text35("CRITICAL!", _critX + slide, _critY, 2, cc, 1, true);
                }
            }
            if (_phase == Phase.Intro && _introBlinds) Blinds(_t);
            if (sx != 0 || sy != 0)
            {
                if (_shakeBuf == null) _shakeBuf = new uint[W * H];
                Array.Copy(_c.FB, _shakeBuf, W * H);
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) _c.FB[y * W + x] = _shakeBuf[(int)Cl(y - sy, 0, H - 1) * W + (int)Cl(x - sx, 0, W - 1)];      // 描き終えた配列ごと 1 dot 単位でずらす
            }
            _boss.Post(_c);         // 大技の揺れ (見本の表どおり)・ヴェスカ 4 段目の帯のずれ (出来上がった画面全体に最後に掛ける)
        }

        /// <summary>竜閃: 横一線のライン。 端から端へ一瞬で走り、 着弾まで細く残り、 着弾の瞬間に太く閃いて消える。</summary>
        private void DragonLine(float t)
        {
            bool fl = _anim.flip; float lk = EaseOutF(Cl(t / 0.06f, 0, 1)); if (t >= 0.9f) return;
            float hold = t < 0.7f ? 0.8f + 0.2f * Mathf.Sin(t * 50) : Cl(1 - (t - 0.7f) / 0.2f, 0, 1), flare = t >= 0.7f ? Cl(1 - (t - 0.7f) / 0.12f, 0, 1) : 0;
            int len = Mathf.RoundToInt(W * lk), x0 = fl ? W - len : 0, Y = EY;
            var outerC = _isHologram ? new Col(78, 232, 255) : new Col(255, 236, 200);
            var coreC = _isHologram ? new Col(175, 250, 255) : White;
            _c.Rect(x0, Y - 1, len, 3, outerC, 0.3f * hold, true); _c.Rect(x0, Y, len, 1, coreC, hold, true);
            if (flare > 0) { _c.Rect(0, Y - 3, W, 7, outerC, 0.55f * flare, true); _c.Rect(0, Y - 1, W, 3, coreC, flare, true); }
            if (lk < 1) _c.Rect(fl ? x0 : x0 + len - 10, Y - 1, 10, 3, coreC, 0.9f, true);
        }

        private List<Vector2Int> PixList(int wi)
        {
            if (_pix.TryGetValue(wi, out var l)) return l;
            l = new List<Vector2Int>(); var sp = _wspr[wi];
            if (sp != null) for (int y = 0; y < sp.h; y++) for (int x = 0; x < sp.w; x++) if (sp.d[(y * sp.w + x) * 4 + 3] >= 128) l.Add(new Vector2Int(x, y));
            return _pix[wi] = l;
        }

        private void RasterMax(float x0, float y0, float x1, float y1, float a)
        {
            int n = Mathf.Max(Mathf.Max(Mathf.Abs((int)(x1 - x0)), Mathf.Abs((int)(y1 - y0))), 1);
            for (int i = 0; i <= n; i++)
            {
                int x = Mathf.RoundToInt(x0 + (x1 - x0) * i / n), y = Mathf.RoundToInt(y0 + (y1 - y0) * i / n);
                for (int j = 0; j < 2; j++) for (int k = 0; k < 2; k++) { int xx = x + k, yy = y + j; if (xx >= 0 && yy >= 0 && xx < W && yy < H) { int idx = yy * W + xx; if (_trb[idx] < a) _trb[idx] = a; } }
            }
        }

        private void DrawEffects(int impactMode = 0, int ex0 = 0, int ex1 = 0, int eyTop = 0, int eyBody = 0, int eyBot = 0, bool[] enemyMask = null)
        {
            if (_phase == Phase.PAttack && _anim != null && impactMode == 0)
            {
                var w = Weapons[_wi]; var pv = Pivot[w.fam]; var A = _anim; var pose = PoseNow(A, _t);
                float fl = A.flip ? -1 : 1;
                // 光の軌跡: 刃の光そのものを、 動いてきた向きへ引き伸ばす。 速いほど長く伸び、 根元側ほど短い
                var pp = PoseAtD(A, Mathf.Max(0, _t - 0.012f));
                if (pose != null && pp != null && pose.vis != 0 && pose.a > 0.02f && w.fam != ItemIds.FamilyDagger)
                {
                    Func<Pose, float, Vector2> pt = (q, f) => { float vx = 26 * WSC * f, vy = -26 * WSC * f, th = q.rot * Mathf.PI / 180f, c = Mathf.Cos(th), sn = Mathf.Sin(th); return new Vector2(q.x + fl * (vx * c - vy * sn), q.y + (vx * sn + vy * c) * (q.sy <= 0 ? 1 : q.sy)); };
                    float sp = (pt(pose, 1) - pt(pp, 1)).magnitude / 0.012f, TW = Cl((sp - 500) * 0.00007f, 0, 0.2f);
                    if (TW > 0.004f)
                    {
                        var all = PixList(_wi); const int N = 60; Array.Clear(_trb, 0, _trb.Length);
                        Func<Pose, Vector2Int, Vector2> pos = (q, p) =>
                        {
                            float u = p.x + 0.5f - pv.x, v = p.y + 0.5f - pv.y, su = u, sv = v;
                            if (q.bend != 0) { float al = (u - v) * 0.7071f, pe = (u + v) * 0.7071f, t = Mathf.Max(0, al) / 26f, pe2 = pe + q.bend * t * (0.45f + 0.55f * t); su = (al + pe2) * 0.7071f; sv = (pe2 - al) * 0.7071f; }
                            float vx = su * WSC, vy = sv * WSC, th = q.rot * Mathf.PI / 180f, c = Mathf.Cos(th), sn = Mathf.Sin(th);
                            return new Vector2(q.x + fl * (vx * c - vy * sn), q.y + (vx * sn + vy * c) * (q.sy <= 0 ? 1 : q.sy));
                        };
                        var qs = new List<Pose>(); for (int i = 0; i <= N; i++) { var q = PoseAtD(A, Mathf.Max(0, _t - TW * i / N)); if (q == null) break; qs.Add(q); }
                        float rmax = 1; for (int i = 0; i < all.Count; i += 2) rmax = Mathf.Max(rmax, Mathf.Sqrt((all[i].x + 0.5f - pv.x) * (all[i].x + 0.5f - pv.x) + (all[i].y + 0.5f - pv.y) * (all[i].y + 0.5f - pv.y)));
                        for (int pi = 0; pi < all.Count; pi += 2)
                        {
                            var p = all[pi]; float r = Mathf.Sqrt((p.x + 0.5f - pv.x) * (p.x + 0.5f - pv.x) + (p.y + 0.5f - pv.y) * (p.y + 0.5f - pv.y)) / rmax;
                            int steps = Mathf.Min(qs.Count - 1, Mathf.RoundToInt(N * Mathf.Pow(r, 4.5f)));      // 持ち手に近い dot は短く、 外周ほど長く
                            if (steps < 2) continue;
                            var prev = pos(qs[0], p);
                            for (int i = 1; i <= steps; i++) { var cur = pos(qs[i], p); RasterMax(prev.x, prev.y, cur.x, cur.y, 1 - i / (steps + 1f)); prev = cur; }      // 透明度は 剣側 = 最大 → 尾の先 = 0
                        }
                        float trR = _isHologram ? 88f : 255f, trG = _isHologram ? 238f : 240f, trB = _isHologram ? 255f : 210f;
                        for (int i = 0; i < W * H; i++) { float a = _trb[i]; if (a > 0.02f) _c.PutRgb(i % W, i / W, trR, trG, trB, a * pose.a, true); }
                    }
                }
                foreach (var q in _cp)
                {
                    float u = q.t / q.life, e = u * u; int x = Mathf.RoundToInt(Mathf.Lerp(q.x, q.tx, e)), y = Mathf.RoundToInt(Mathf.Lerp(q.y, q.ty, e));
                    _c.Rect(x, y, q.big ? 2 : 1, q.big ? 2 : 1, _isHologram ? new Col(135, 246, 255) : q.big ? new Col(255, 242, 214) : new Col(255, 230, 186), 0.9f * (1 - u * 0.4f), true);
                }
                if (pose != null && pose.vis != 0 && pose.a > 0.02f)
                {
                    var o = BattleCanvas.BlitOpt.Default; o.bend = pose.bend; o.sy = pose.sy; o.flip = A.flip; o.pvx = pv.x; o.pvy = pv.y; o.hasPv = true; o.sc = WSC; o.yel = _isHologram ? -1f : pose.yel; o.a = _isHologram ? pose.a * 0.65f : pose.a; o.hot = !_isHologram && pose.glow > 0.85f; o.add = _isHologram;
                    var cc = BattleMotion.WeaponCenter(pose, w.fam, A.flip);
                    if (pose.glow * pose.a > 0.05f) _c.Dglow(cc.x, cc.y, 70, 70, _isHologram ? new Col(56, 224, 255) : new Col(255, 214, 160), Cl(pose.glow, 0, 1) * pose.a * 0.9f, true);
                    _c.Blit(_wspr[_wi], pose.x, pose.y, pose.rot, o);
                }
            }
            if (impactMode == 0)
            {
                foreach (var s in _streaks)
                {
                    if (s.t < 0) continue;
                    float u = s.t / s.life; bool hold = s.hold; float g = hold ? EaseOutF(Mathf.Min(1, s.t / 0.08f)) : EaseOutF(Mathf.Min(1, u * 2.2f)), sc = s.sc <= 0 ? 1 : s.sc, L = 120 * sc * g, a = hold ? 1 : Cl(1 - u, 0, 1);
                    float r = s.a * Mathf.PI / 180f, cx = float.IsNaN(s.cx) ? EX : s.cx, cy = float.IsNaN(s.cy) ? (s.low ? 196 : EY) : s.cy, nx = -Mathf.Sin(r), ny = Mathf.Cos(r);
                    float wmax = sc * (s.thin ? 4 : Mathf.Max(3, (s.w <= 0 ? 3 : s.w) * 1.7f * (1 - u * 0.45f))), ak = s.thin ? 0.5f : 1, half = L / 2;
                    var col = s.red ? new Col(255, 222, 214) : _isHologram ? new Col(150, 248, 255) : new Col(255, 252, 238);
                    var glow = s.red ? new Col(214, 120, 108) : _isHologram ? new Col(36, 198, 245) : new Col(255, 232, 176);
                    for (float q = -half; q <= half; q += 1)
                    {
                        float t = half > 0 ? q / half : 0, px = cx + Mathf.Cos(r) * q, py = cy + Mathf.Sin(r) * q;
                        float hw = Mathf.Max(0.6f, (wmax / 2) * Mathf.Pow(1 - Mathf.Abs(t), 0.75f));
                        for (int k = -Mathf.CeilToInt(hw + 1.5f); k <= Mathf.CeilToInt(hw + 1.5f); k++)
                        {
                            float d = Mathf.Abs(k); int x = Mathf.RoundToInt(px + nx * k), y = Mathf.RoundToInt(py + ny * k);
                            if (d <= hw) _c.PutRgb(x, y, col.r, col.g, col.b, a * ak, true);
                            else if (!s.thin && d <= hw + 1.5f) _c.PutRgb(x, y, glow.r, glow.g, glow.b, a * 0.5f, true);
                        }
                    }
                }
                foreach (var r in _rings)
                {
                    float u = r.t / r.life; int rad = Mathf.RoundToInt(Mathf.Lerp(r.r0, r.r1, r.r0 > r.r1 ? u : EaseOutF(u))); float a = Cl(1 - u, 0, 1);
                    var rc1 = _isHologram ? new Col(150, 248, 255) : new Col(255, 240, 208);
                    var rc2 = _isHologram ? new Col(56, 214, 255) : new Col(255, 220, 170);
                    _c.Ellipse(r.x, r.y, rad, Mathf.RoundToInt(rad * 0.6f), rc1, a, true); if (rad > 2) _c.Ellipse(r.x, r.y, rad - 1, Mathf.RoundToInt(rad * 0.6f) - 1, rc2, a * 0.6f, true);
                }
                foreach (var d in _debris)
                {
                    if (d.t < 0) continue; float u = d.t / d.life, a = Cl(1.4f - u * 1.4f, 0, 1) * (0.7f + 0.3f * Mathf.Sin(d.t * 60 + d.spin * 6));
                    _c.Rect(Mathf.RoundToInt(d.x), Mathf.RoundToInt(d.y), d.sz, d.sz, u < 0.5f ? new Col(255, 240, 205) : new Col(255, 214, 150), a, true);
                    if (d.sz >= 5) _c.Rect(Mathf.RoundToInt(d.x) + 1, Mathf.RoundToInt(d.y) + 1, d.sz - 2, d.sz - 2, new Col(255, 255, 245), a, true);
                }
                foreach (var p in _sparks) { float a = Cl(1 - p.t / p.life, 0, 1); _c.Rect(Mathf.RoundToInt(p.x), Mathf.RoundToInt(p.y), 2, 2, p.c, a, true); }
                DrawSupportProjectiles();
            }
            _fx.RemoveAll(f =>
            {
                if (f.life >= 0f && f.t >= f.life) return true;
                if (impactMode != 0)
                {
                    if (!ReferenceEquals(f, _weaponPlay)) return false;
                    return !f.s.DrawImpact(_c, f.t, f.x, f.y, impactMode == 1, ex0, ex1, eyTop, eyBody, eyBot, f.holo, enemyMask);
                }
                if (f.holo) return !f.s.DrawHologram(_c, f.t, f.x, f.y, _holoStep, f.holoHitFrame);
                return !f.s.Draw(_c, f.t, f.x, f.y, f.add);
            });
        }

        private static Vector2 EvalSupportArc(in SupProj p, float u)
        {
            float x = Mathf.Lerp(p.x0, p.tx, u);
            float y = Mathf.Lerp(p.y0, p.ty, u) - p.arcH * 4f * u * (1f - u);
            return new Vector2(x, y);
        }

        /// <summary>飛翔中の援護弾道 (ピクセル矢／曳光弾筋・黒鉄重砲弾・赤熱徹甲弾・焼夷散弾) を作図面へ描く。</summary>
        private void DrawSupportProjectiles()
        {
            if (_phase != Phase.Support || _supShots.Count == 0) return;
            for (int i = 0; i < _supShots.Count; i++)
            {
                var p = _supShots[i];
                if (_t < p.launchAt || p.landedDone) continue;
                float dur = Mathf.Max(0.01f, p.impactAt - p.launchAt);
                float u = Cl((_t - p.launchAt) / dur, 0f, 1f);
                var head = EvalSupportArc(in p, u);
                int ix = Mathf.RoundToInt(head.x), iy = Mathf.RoundToInt(head.y);

                if (p.kind == CombatSystem.SupportShotKind.HeavyCannon)
                {
                    float elapsed = _t - p.launchAt;
                    if (elapsed < 0.085f)
                        _c.Dglow(12f, p.y0, 26f, 20f, Col.Hex("#ffb347"), (1f - elapsed / 0.085f) * 0.95f, true);
                    var tail = EvalSupportArc(in p, Mathf.Max(0f, u - 0.36f));
                    var mid = EvalSupportArc(in p, Mathf.Max(0f, u - 0.16f));
                    _c.Line(tail.x, tail.y, head.x, head.y, Col.Hex("#a83214"), p.bigSiege ? 4 : 3, 0.68f, true);
                    _c.Line(mid.x, mid.y, head.x, head.y, Col.Hex("#ff9c38"), 2, 0.92f, true);

                    int rad = p.bigSiege ? 4 : 3;
                    _c.FillCircle(ix, iy, rad + 1, new Col(10, 8, 12), 0.85f, false);
                    _c.FillCircle(ix, iy, rad, Col.Hex("#261e22"), 1f, false);
                    _c.Rect(ix - rad + 1, iy - rad + 1, 2, 2, Col.Hex("#9c9096"), 1f, false);
                    _c.FillCircle(ix + 1, iy, rad - 1, Col.Hex("#ff581c"), 0.85f, true);
                    _c.Rect(ix + rad - 1, iy - 1, 2, 2, Col.Hex("#fff6d4"), 1f, false);
                }
                else if (p.kind == CombatSystem.SupportShotKind.Aftershock)
                {
                    var tail = EvalSupportArc(in p, Mathf.Max(0f, u - 0.32f));
                    var mid = EvalSupportArc(in p, Mathf.Max(0f, u - 0.14f));
                    if (p.isIncendiary)
                    {
                        _c.Line(tail.x, tail.y, head.x, head.y, Col.Hex("#ff6420"), 2, 0.82f, true);
                        _c.FillCircle(ix, iy, 2, Col.Hex("#ff5418"), 1f, false);
                        _c.Rect(ix, iy - 1, 2, 2, Col.Hex("#fff4c8"), 1f, false);
                    }
                    else
                    {
                        _c.Line(tail.x, tail.y, head.x, head.y, Col.Hex("#ff3814"), 3, 0.78f, true);
                        _c.Line(mid.x, mid.y, head.x, head.y, Col.Hex("#ffe48c"), 1, 1f, true);
                        _c.FillCircle(ix, iy, 3, Col.Hex("#2c1414"), 1f, false);
                        _c.FillCircle(ix + 1, iy, 2, Col.Hex("#ff6220"), 1f, false);
                        _c.Rect(ix + 1, iy - 1, 2, 2, White, 1f, false);
                    }
                }
                else
                {
                    float tailSpan = p.arrowOrd > 24 ? 0.42f : 0.32f;
                    var tail = EvalSupportArc(in p, Mathf.Max(0f, u - tailSpan));
                    var mid = EvalSupportArc(in p, Mathf.Max(0f, u - 0.15f));
                    Col glowCol = p.piercedShield ? Col.Hex("#3cd892")
                                : p.isSecondary ? Col.Hex("#36c8f5")
                                : p.isInfiniteLoop ? Col.Hex("#f5a624")
                                : Col.Hex("#e0a84c");
                    Col coreCol = p.piercedShield ? Col.Hex("#d4ffe8")
                                : p.isSecondary ? Col.Hex("#d8fcff")
                                : Col.Hex("#fff9e2");

                    _c.Line(tail.x, tail.y, head.x, head.y, glowCol, 1, 0.62f, true);
                    _c.Line(mid.x, mid.y, head.x, head.y, coreCol, 1, 0.96f, true);
                    // 矢羽根 (fletching) と鋭い 2×2 矢じり先端
                    int fx0 = Mathf.RoundToInt(mid.x), fy0 = Mathf.RoundToInt(mid.y);
                    _c.Put(fx0 - 1, fy0 - 1, glowCol, 0.85f, true);
                    _c.Put(fx0 - 1, fy0 + 1, glowCol, 0.85f, true);
                    _c.Rect(ix - 1, iy - 1, 2, 2, coreCol, 1f, false);
                    _c.Put(ix + 1, iy, White, 1f, false);
                }
            }
        }

        /// <summary>多段連射・弾幕完成ループ・重砲連撃中に左上空域 (敵 HP バーおよび BattleComboDock と非重複) へ累計発射数と合計ダメージを出す。</summary>
        private void DrawSupportBanner()
        {
            if (!_supShowBanner || _supLandedCount <= 0 || _comboUiActive) return;
            if (_phase != Phase.Support && _clockU >= _supBannerKeepUntil) { _supShowBanner = false; return; }
            float rem = _phase == Phase.Support ? 1f : Cl((_supBannerKeepUntil - _clockU) / 0.25f, 0f, 1f);
            if (rem <= 0.05f) return;
            int bx = 84, by = 92;
            string head = _supBannerHeavy ? "重砲撃" : ("援護 " + _supLandedCount + "発");
            Text35(head, bx, by, 1, Col.Hex("#ffd884"), 0, false, rem);
            if (_supLandedDmg > 0)
            {
                int pulse = (_phase == Phase.Support && (_supLandedCount & 1) == 1) ? -1 : 0;
                Text35("-" + _supLandedDmg, bx, by + 13 + pulse, 2, Col.Hex("#fff2b8"), 0, true, rem);
            }
        }

        // ── 敵の周りの印 (2026-11-11) ──
        // 絵は 12×12 の手打ち (IconWork/intent_icons12/make12.py)。 Resources/Game2D/Icons/*.png.bytes を読む (取り込みの設定に左右されない)。
        private static readonly Dictionary<string, BSprite> _icons = new Dictionary<string, BSprite>();
        private static BSprite Icon(string name)
        {
            if (_icons.TryGetValue(name, out var s)) return s;
            var a = Resources.Load<TextAsset>("Game2D/Icons/" + name + ".png");
            if (a != null) { var t = new Texture2D(2, 2, TextureFormat.RGBA32, false); t.LoadImage(a.bytes); s = new BSprite(t); Destroy(t); }
            else Debug.LogWarning("[Game2DBattleFx] Resources/Game2D/Icons/" + name + " が無い");
            return _icons[name] = s;
        }

        /// <summary>頭上の印の絵を 1 つ打つ (液晶の中の戦闘の画面 Game2DBattleLcd.DrawHead が、 前触れの行に使う)。 tint 指定時は明度を保って着色する。</summary>
        public void StampIcon(string name, int x, int y, Color32? tint = null)
        {
            var s = Icon(name);
            if (BattleReadability.Outline) StampRim(s, x, y);
            if (tint.HasValue) StampTint(s, x, y, new Col(tint.Value.r, tint.Value.g, tint.Value.b));
            else Stamp(s, x, y);
        }

        /// <summary>1 dot ずつ写す (拡縮・回転なし)。</summary>
        private void Stamp(BSprite s, int x, int y)
        {
            if (s == null) return;
            for (int j = 0; j < s.h; j++) for (int i = 0; i < s.w; i++)
                {
                    int k = (j * s.w + i) * 4; if (s.d[k + 3] < 128) continue;
                    _c.Put(x + i, y + j, new Col(s.d[k], s.d[k + 1], s.d[k + 2]));
                }
        }

        /// <summary>元絵の明度階調を保ちつつ指定色へ着色して打つ (大技アイコンを通常攻撃の鋼色から明確に色分けする)。</summary>
        private void StampTint(BSprite s, int x, int y, Col tint)
        {
            if (s == null) return;
            for (int j = 0; j < s.h; j++) for (int i = 0; i < s.w; i++)
                {
                    int k = (j * s.w + i) * 4; if (s.d[k + 3] < 128) continue;
                    float lum = (s.d[k] * 0.299f + s.d[k + 1] * 0.587f + s.d[k + 2] * 0.114f) / 255f;
                    float m = Mathf.Clamp01(lum * 1.15f);
                    _c.Put(x + i, y + j, new Col(tint.r * m, tint.g * m, tint.b * m));
                }
        }

        private static readonly Col MarkAtk = Col.Hex("#fff6e0"), MarkHeavy = Col.Hex("#ffb347"), MarkPoison = Col.Hex("#a6f06a"), MarkBleed = Col.Hex("#e04a50"), MarkBuff = Col.Hex("#8fc4ff");
        private const int MarkGap = 4;

        /// <summary>頭上 = 攻撃の予告 / 右下 = デバフ / 左下 = バフ。 cx・feet は敵の足もとの中心 (豆腐は幅 100・高さ 120)。</summary>
        private void DrawMarks(float cx, float feet)
        {
            var m = marks; int x0 = Mathf.RoundToInt(cx), fe = Mathf.RoundToInt(feet);
            if (m.intent > 0)
            {
                string v = m.atk.ToString(); int tw = Game2DJpFont.Width(v), w = 12 + 3 + tw, x = x0 - w / 2, y = HeadFeet(fe) + BattleLcdLayout.HeadIntentDy;
                var ic = Icon(m.intent == 2 ? "heavy" : "attack");
                if (BattleReadability.Outline) { StampRim(ic, x, y); TextRim(v, x + 15, y); }
                if (m.intent == 2) StampTint(ic, x, y, MarkHeavy); else Stamp(ic, x, y);
                Text35(v, x + 15, y, 1, m.intent == 2 ? MarkHeavy : MarkAtk, 0);
            }
            // 足もとの下と体の下の端は筐体の計器 (HP・物資・丸い窓) に隠れるので、 体の脇の計器より上に、 下から上へ積む (2026-11-11)
            int dy = fe - 50, dx = x0 + BodyW / 2 + 10;      // デバフ: 体の右下
            if (m.poison > 0) { MarkItem("poison", m.poison, dx, dy, MarkPoison); dy -= 14; }
            if (m.bleed > 0) { MarkItem("bleed", m.bleed, dx, dy, MarkBleed); dy -= 14; }
            if (m.guard)      // バフ: 体の左下。 「構え」の真上に盾の絵 (Kenney・guard)。 左に並べると戦闘のダイスの絵に隠れる
            {
                const string g = "構え"; int gw = Game2DJpFont.Width(g), gx = x0 - BodyW / 2 - 4 - gw, gy = fe - 50;
                var gi = Icon("guard"); int ix = gi != null ? gx + (gw - gi.w) / 2 : gx, iy = gi != null ? gy - gi.h - 1 : gy;
                if (BattleReadability.Outline) { StampRim(gi, ix, iy); TextRim(g, gx, gy); }
                Stamp(gi, ix, iy);
                Text35(g, gx, gy, 1, MarkBuff, 0);
            }
        }

        // ── 読みやすさの A (2026-11-16・見比べ用・BattleReadability.Outline): 頭上の印の後ろに、 形に沿った 2 ドットの暗い縁 ──
        //   液晶の中の戦闘の画面 (Game2DBattleLcd.Txt) の字の縁取りと同じ形と色 (半径 2・四隅を落とす・#0a080a)。 混色・半透明は使わない
        private static readonly Col RimCol = new Col(10, 8, 10);
        private void RimAt(int px, int py) { for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) if (BattleReadability.InRim2(dx, dy)) _c.Put(px + dx, py + dy, RimCol); }
        private void StampRim(BSprite s, int x, int y)
        {
            if (s == null) return;
            for (int j = 0; j < s.h; j++) for (int i = 0; i < s.w; i++) if (s.d[(j * s.w + i) * 4 + 3] >= 128) RimAt(x + i, y + j);
        }
        /// <summary><see cref="Text35"/> (scale 1・左寄せ・斜体なし) の字の縁。 影 (右下 1 ドット) も縁の内側に入る。</summary>
        private void TextRim(string s, int x, int y) => Game2DJpFont.Draw((px, py) => RimAt(px, py), s, x, y);

        // ── 敵の HP の棒は、 液晶の中の戦闘の画面 (Game2DBattleLcd.DrawBar) が描く (2026-11-16〜・旧 DrawEnemyHp は旧い戦闘の HUD と一緒に削除) ──

        private int MarkItem(string icon, int n, int x, int y, Col col)
        {
            string s = n.ToString();
            if (BattleReadability.Outline) { StampRim(Icon(icon), x, y); TextRim(s, x + 14, y); }
            Stamp(Icon(icon), x, y);
            Text35(s, x + 14, y, 1, col, 0);
            return x + 14 + Game2DJpFont.Width(s) + MarkGap;
        }

        // ── ダメージの数字と CRITICAL! ──

        /// <summary>字を scale 倍のドットで打つ (既定のフォント・GameFont・2026-11-11 に旧 3×5 の字から変更)。 align: 0 = 左 / 1 = 中央。 影つき。
        /// scale は整数倍 (1 dot を scale×scale の四角で打つ・補間しない)。</summary>
        /// <param name="italic">斜体 (会心のダメージの数字・2026-11-11)。 字の上ほど右へずらす (元の 3 行ごとに 1 ドット = 約 18°)。 ドットは拡大しないので崩れない。</param>
        /// <param name="a">濃さ。</param><param name="add">加算で重ねる (発光・残像)。</param><param name="shadow">影を打つか。</param>
        private void Text35(string s, int x, int y, int scale, Col col, int align, bool italic = false, float a = 1f, bool add = false, bool shadow = true)
        {
            scale = Mathf.Max(1, scale);
            int cell = Game2DJpFont.Cell;
            int w = Game2DJpFont.Width(s) * scale + (italic ? (cell / 3) * scale : 0); if (align == 1) x -= w / 2;
            if (a <= 0f) return;
            for (int pass = shadow ? 0 : 1; pass < 2; pass++)
            {
                int o = pass == 0 ? Mathf.Max(1, scale / 2) : 0; var cc = pass == 0 ? new Col(0, 0, 0) : col;
                Game2DJpFont.Draw((px, py) =>
                {
                    int sh = italic ? ((cell - 1 - (py - y)) / 3) * scale : 0;
                    _c.Rect(x + (px - x) * scale + o + sh, y + (py - y) * scale + o, scale, scale, cc, a, add);
                }, s, x, y);
            }
        }

        private void Upload()
        {
            var fb = _c.FB;
            for (int y = 0; y < H; y++)
            {
                int row = (H - 1 - y) * W;
                for (int x = 0; x < W; x++) { uint v = fb[y * W + x]; _out[row + x] = new Color32((byte)(v & 255), (byte)((v >> 8) & 255), (byte)((v >> 16) & 255), 255); }
            }
            _tex.SetPixels32(_out); _tex.Apply(false);
        }
    }
}
