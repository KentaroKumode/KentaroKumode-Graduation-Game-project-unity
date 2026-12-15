using System.Collections.Generic;
using GameLoop;
using UI.Game2D.Battle;
using UnityEngine;
using UnityEngine.UI;

namespace UI.Game2D
{
    /// <summary>
    /// 手引きの節の見出し (= 見た印の鍵)。 <b>handbook.md の「## 見出し」と同じ字</b>。 見出しを変えたらここも変える
    /// (エディタでは、 生成した文に無い見出しを起動時に警告する)。
    /// </summary>
    public static class TutorialTopics
    {
        public const string RunAndReturn = "ランと帰還";
        public const string WalkLayer = "層の歩き方";
        public const string Storm = "嵐と不安定";
        public const string AxisLock = "出現の枠";
        public const string Patrol = "巡回するもの";
        public const string Outpost = "前哨基地";
        public const string CombatForm = "戦闘の形式";
        public const string RollDice = "ダイスを振る";
        public const string Telegraph = "敵の予告";
        public const string Plug = "カードに挿す";
        public const string Deck = "カードの山札";
        public const string Kinds = "カードの種類";
        public const string GrowDeck = "カードを増やす";
        public const string Order = "解決の順番";
        public const string BlockAndShield = "ブロックとシールド";
        public const string JustGuard = "ジャスト防御";
        public const string LethalParry = "致死パリィ";
        public const string Long = "戦闘の長期化";
        public const string Dice = "賽";
        public const string Role = "役";
        public const string EventDice = "イベントと賽";
        public const string Crit = "会心";
        public const string ForceCrit = "確定会心";
        public const string Keyword = "タグ";
        public const string Poison = "毒";
        public const string Bleed = "出血";
        public const string Charge = "充電";
        public const string Rinkai = "臨界";
        public const string Support = "援護と装填";
        public const string Provision = "物資";
        public const string Flee = "逃げる";
        public const string Inventory = "持ち物";
        public const string Equip = "装備と強化";
        public const string Shop = "ショップ";
        public const string Origin = "出自";
        public const string LayerBoss = "層とボス";
        /// <summary>混乱のゲージを持つボスとの初めての戦闘 (2026-11-13・ボスのダウン・2026-11-26 に目盛りから混乱へ)。</summary>
        public const string BossDown = "ボスのダウン";
        public const string MetaPanel = "整備盤";
        public const string Challenge = "挑戦";
    }

    /// <summary>手引きの文。 <b>文の正本は docs/handbook.md</b> ── 中身 (<see cref="All"/>) は Tools/sync_handbook.py が作る Game2DTutorialText.cs にある。
    /// handbook を直したら <c>python Tools/sync_handbook.py</c> を回す (<c>--check</c> で食い違いだけ見る)。 画面に出す字は
    /// <c>python Tools/sync_handbook.py --plain 出力先</c> → <c>python Tools/glyph_check.py 出力先</c> でドット字にあるかを確かめる。</summary>
    public static partial class Game2DTutorialText
    {
        public sealed class Entry
        {
            public readonly string title, trigger, body;
            public Entry(string title, string trigger, string body) { this.title = title; this.trigger = trigger; this.body = body; }
        }

        /// <summary>辞書ビュー (<see cref="GalleryView"/>・<see cref="Game2DSettingsPanel"/>) 用の折り返し済み 1 行。</summary>
        internal struct ReaderLine
        {
            public string text;
            public bool[] em;
            public bool dim;
        }

        public static Entry Find(string title)
        {
            foreach (var e in All) if (e.title == title) return e;
            return null;
        }

        /// <summary>行頭に来ると読みにくい字 (前の行の終わりにぶら下げる)。</summary>
        internal const string NoHead = "、。，．・：；？！）」』】〉》ー…ぁぃぅぇぉっゃゅょァィゥェォッャュョ";

        /// <summary>**…** を強調として読み、 幅 <paramref name="maxW"/> で折り返す (句読点ぶら下げ <paramref name="hang"/> ドットまで)。</summary>
        internal static List<ReaderLine> WrapEm(string s, int maxW, int hang = 10, bool dim = false)
        {
            var chars = new List<char>(); var em = new List<bool>(); bool on = false;
            if (!string.IsNullOrEmpty(s))
                for (int i = 0; i < s.Length; i++)
                {
                    if (!dim && s[i] == '*' && i + 1 < s.Length && s[i + 1] == '*') { on = !on; i++; continue; }
                    chars.Add(s[i]); em.Add(on);
                }
            var outL = new List<ReaderLine>();
            var sb = new System.Text.StringBuilder(); var eb = new List<bool>(); int w = 0;
            for (int i = 0; i < chars.Count; i++)
            {
                char ch = chars[i]; int a = Game2DJpFont.Advance(ch);
                if (w + a > maxW && sb.Length > 0 && !(NoHead.IndexOf(ch) >= 0 && w + a <= maxW + hang))
                {
                    outL.Add(new ReaderLine { text = sb.ToString(), em = eb.ToArray(), dim = dim }); sb.Clear(); eb.Clear(); w = 0;
                    if (ch == ' ' || ch == '　') continue;
                }
                sb.Append(ch); eb.Add(em[i]); w += a;
            }
            if (sb.Length > 0) outL.Add(new ReaderLine { text = sb.ToString(), em = eb.ToArray(), dim = dim });
            return outL;
        }

        /// <summary>1 節ぶんの全文を辞書ビュー用に折り返す (契機の行 + 空行 + 本文各段落・段落間は空行)。</summary>
        internal static List<ReaderLine> BuildReaderLines(Entry e, int maxW)
        {
            var lines = new List<ReaderLine>();
            if (e == null) return lines;
            int w = Mathf.Max(24, maxW - 8);
            if (!string.IsNullOrEmpty(e.trigger))
            {
                foreach (var l in WrapEm("契機: " + e.trigger, w, 6, true)) lines.Add(l);
                lines.Add(new ReaderLine { text = "" });
            }
            bool firstPara = true;
            foreach (var para in (e.body ?? "").Split('\n'))
            {
                var wrapped = WrapEm(para, w, 6, false);
                if (wrapped.Count == 0) continue;
                if (!firstPara) lines.Add(new ReaderLine { text = "" });
                firstPara = false;
                foreach (var l in wrapped) lines.Add(l);
            }
            return lines;
        }
    }

    /// <summary>
    /// 手引き (issue #86・<b>仮置き</b>・2026-11-12)。 handbook の各節を、 その節の「出す契機」の場面に初めて来た時に 1 度だけ、 小さな板で出す。
    /// 読んで閉じたら見た印 (<see cref="TutorialSeen"/>・PlayerPrefs) を付け、 ランをまたいで二度と出さない。 設定の画面の「手引きをもう一度」で全部消せる。
    ///
    /// <para><b>出し方</b>: 場面の側が <see cref="Request"/>(見出し) を呼ぶ (呼ぶ所の一覧は <see cref="Table"/> の注記)。 見た節・出さない節は何もしない。
    /// 頼まれた節は待ち行列に入り、 その節の場面 (<see cref="Scene"/>) が整ったら handbook の並び順で 1 つずつ出す。 戦闘の節は戦闘が終わったら捨てる
    /// (印は付かないので、 次の戦闘でまた頼まれる)。 長い節はページ送り (段落の切れ目で送る)。 太字 (**…**) は金の字で描く。</para>
    /// <para><b>出している間</b>は、 窓 (<see cref="Game2DModal.Active"/> が true を返す)・タイトルのボタン (<see cref="SpriteButton.InputLocked"/>)・
    /// GameManager のキー (<see cref="GameManager.InputBlockedByScreen"/>) を止める ── 戦闘も地図も進まない。 閉じたフレームまで止め続ける
    /// (同じ Space / Esc が後ろの画面へ流れないように)。 操作: Space / Enter / → / クリックで次へ・← で前へ・Esc でその節を閉じる。</para>
    /// <para><b>BOT がランを動かしている間</b> (<see cref="GameHooks.BotDriving"/>・バッチ実行) は頼まれても積まず、 出していれば印を付けずに下げる。
    /// 字は <see cref="Game2DJpFont"/> だけ。 大きさで状態を表さない (入りは網目と幕の濃さで出す)。</para>
    /// <para><b>強調</b> (issue #109): 出している間は画面全体を幕で暗くし、 節ごとに決めた部品 (<see cref="FocusOf"/>) の範囲だけ幕を抜いて枠で囲む。
    /// 範囲は部品の RectTransform から毎フレーム求める (座標はここに書かない)。 板は範囲に重ならない所 (上下 → 左右) に置き、 部品の無い節は中央。</para>
    /// </summary>
    public class Game2DTutorial : MonoBehaviour
    {
        /// <summary>節を出してよい場面。 Title = タイトル / Map = 地図 / MapOrShop = 地図またはショップ /
        /// Battle = 2D の戦闘 / Rest = 休憩画面 / MetaBoard = 整備盤画面 / Any = どこでも。</summary>
        public enum Scene { Title, Map, MapOrShop, Battle, Rest, MetaBoard, Any }

        private struct Topic
        {
            public string title; public Scene scene;
            /// <summary>null = 自動ポップアップを出す。 字が入っていれば自動表示は出さない (手引き辞書・[?]・用語から常時閲覧可)。</summary>
            public string held;
            /// <summary>自動表示時の 1 頁短縮文 (null なら全文をページ割り)。</summary>
            public string shortBody;
            public Topic(string t, Scene s, string held = null, string shortBody = null) { title = t; scene = s; this.held = held; this.shortBody = shortBody; }
        }

        private const string ManualOnly = "手引き辞書から閲覧";

        /// <summary>
        /// 契機の表 (並び = handbook の並び = 同時に頼まれた時に出す順)。
        /// L2 自動発火は知らないと大損・即死に直結する 14 節のみ 1 頁短縮版で出し (既読で二度と出ない)、
        /// うち 3 軸 (充電・臨界・援護と装填) は該当ビルドで遭遇した軸だけ発火する。
        /// それ以外の全節は [?]・文中用語・設定「手引き」辞書からいつでも閲覧できる。
        /// </summary>
        private static readonly Topic[] Table =
        {
            new Topic(TutorialTopics.RunAndReturn, Scene.Title, ManualOnly),
            new Topic(TutorialTopics.WalkLayer, Scene.Map, null,
                "点と道を **1 歩ずつ**進み、層の奥のボスを目指す。着いた点は強制起動し、1 歩ごとに**物資**を払う（0 でも **HP** 代払いで歩ける）。\n右の**測量**を使うと、1 ターンで少し先までの点と敵を地図に書き込める。"),
            new Topic(TutorialTopics.Storm, Scene.Map, null,
                "宝・秘宝の取得や戦闘の勝利で**不安定**が溜まり、一定に達すると**嵐**が始まる。\n安全な輪の外へ歩くたび **HP を失い**、輪は段階的に**ボスの点**へ向かって縮む（ボスの点だけは常に安全）。"),
            new Topic(TutorialTopics.AxisLock, Scene.MapOrShop, null,
                "画面上の 4 箱は**出現の枠**。タグ秘宝を取ると登録され、**4 枠埋まるとロック**が成立する。\n以後はその 4 タグと汎用だけが出る。一度登録されたタグは**秘宝を手放しても外れない**。"),
            new Topic(TutorialTopics.Patrol, Scene.Map, null,
                "地図の**赤い道**は巡回する強敵の縄張り。中で隣り合うと見つかって追ってくるが、**縄張りの外までは追ってこない**。\n縄張りの中には最初から見える**宝**が 1 つある。踏み込むかは自分で決める。"),
            new Topic(TutorialTopics.Outpost, Scene.Map, ManualOnly),
            new Topic(TutorialTopics.CombatForm, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.RollDice, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Telegraph, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Plug, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Deck, Scene.Battle, null,
                "出目を挿さなかったカードを押すと**残す印**が付き、次のターンも手札に残せる。\nただし、残した枚数だけ**次に新しく引く枚数が減る**。"),
            new Topic(TutorialTopics.Kinds, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.GrowDeck, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.Order, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.BlockAndShield, Scene.Battle, null,
                "**ブロック**はそのターン限りで敵の主攻撃のみ防ぐ。\n**シールド**は軽減不可ダメージも肩代わりし、次ターンへ持ち越すが **2 ターン目から毎ターン半分に減る**。"),
            new Topic(TutorialTopics.JustGuard, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.LethalParry, Scene.Battle, null,
                "致死攻撃の着弾で**致死パリィ**が発生。閃光が収束する瞬間に**クリック / Space** で完全無敵＋次ターン**決死**（与ダメ増）。\n失敗すると HP 0 となり救済か敗北になる。**閉じるとすぐ開始する**。"),
            new Topic(TutorialTopics.Long, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Dice, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.Role, Scene.Battle, null,
                "振った 3 つの目に同じ目が **2 つ** または **3 つ（ゾロ目）** そろうと**役**が成立する。\n役は**振り終えた出目だけで自動で効き**、カードの挿し方は関係しない。効果はそろった目ごとに異なる。"),
            new Topic(TutorialTopics.EventDice, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.Crit, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.ForceCrit, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Keyword, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.Poison, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Bleed, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Charge, Scene.Battle, null,
                "**充電**はこのゲージに蓄積し、充電を払って働くカードや秘宝に使う。\n**10 以上**を保っている間は**過充電**となり、その間だけ効く秘宝やカードもある。"),
            new Topic(TutorialTopics.Rinkai, Scene.Battle, null,
                "**臨界**メーターは臨界の秘宝を持つときだけ動き、攻撃カードに挿した**出目の合計（等倍）**で攻撃前に溜まる。\n上限に達するとその場で**爆発**して大ダメージを与え、メーターは戻る。"),
            new Topic(TutorialTopics.Support, Scene.Battle, null,
                "**援護**は武器の攻撃とは別枠の追加射撃。援護の秘宝を持つとカード通常発動ごとに**装填**が +1 される。\n上限を超えた分は自動で援護矢を発射し、消費して連射や重砲撃を放つ品もある。"),
            new Topic(TutorialTopics.Provision, Scene.Map, ManualOnly),
            new Topic(TutorialTopics.Flee, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.Inventory, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.Equip, Scene.Rest, null,
                "1 回の休憩で行動できるのは **1 つだけ**。回復のほかに**山札から抜く**こともできる。\n**強化素材**は**鍛える**（武器強化）と**カードを強化する**の両方に使う。"),
            new Topic(TutorialTopics.Shop, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.Origin, Scene.Any, ManualOnly),
            new Topic(TutorialTopics.LayerBoss, Scene.Battle, ManualOnly),
            new Topic(TutorialTopics.BossDown, Scene.Battle, null,
                "攻撃カードに挿した**ダイスの面の数字**がボスの**混乱**に溜まる（増減効果は乗らない）。\n**大技のターン**に満ちると大技を止めて次ターン**ダウン（被ダメ 2 倍）**。通常ターンは**よろめき**、チャージ中は無効になる。"),
            new Topic(TutorialTopics.MetaPanel, Scene.MetaBoard, null,
                "**トークン**で中央→辺→角の順にマスを開放し、パネルを **90 度回転**して重ならないよう配置する。\n4 マスの核パネルは中央必須。ラン前の付け替えは**いつでも無料**。"),
            new Topic(TutorialTopics.Challenge, Scene.Title, ManualOnly),
        };

        // ── 待ち行列 (部品が無くても頼める・場面をまたいで残る) ──
        private static readonly List<string> _queue = new List<string>();
        private static string _cur;
        private static int _closeFrame = -10;
        private static Game2DTutorial _inst;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (_inst != null) { SpriteButton.UnlockInput(_inst); Game2DModal.UnlockScreenInput(_inst); }
            _queue.Clear(); _cur = null; _closeFrame = -10; _inst = null;
        }

        /// <summary>出している (か、 閉じたフレーム) ── この間は後ろの画面の入力を止める。</summary>
        public static bool Blocking => _cur != null || Time.frameCount <= _closeFrame;

        /// <summary>節を頼む。 見た節・出さない節・BOT の間は何もしない。 何度呼んでもよい (毎フレームでも)。</summary>
        public static void Request(string title)
        {
            if (Application.isBatchMode || GameHooks.BotDriving || string.IsNullOrEmpty(title)) return;
            if (title == _cur || TutorialSeen.Has(title) || _queue.Contains(title)) return;
            int i = IndexOf(title); if (i < 0 || Table[i].held != null) return;
            if (Game2DTutorialText.Find(title) == null) return;
            _queue.Add(title);
        }

        /// <summary>見た印が付いているか (「端子に挿す」を読んだ後で「逃げる」を出す ── のように順を作る)。</summary>
        public static bool Seen(string title) => TutorialSeen.Has(title);

        /// <summary>全部の見た印を消す (設定の画面)。 待ち行列も空にする。</summary>
        public static void ResetAll() { TutorialSeen.Clear(); _queue.Clear(); }

        private static int IndexOf(string title) { for (int i = 0; i < Table.Length; i++) if (Table[i].title == title) return i; return -1; }

        /// <summary>シーンに無ければ付ける (シーンは git 管理外)。 窓 (Game2DModal) と同じ格子に、 窓より手前へ置く。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            if (FindObjectOfType<Game2DTutorial>() != null) return;
            var m = FindObjectOfType<Game2DModal>(); if (m == null || m.transform.parent == null) return;
            var go = new GameObject("Tutorial", typeof(RectTransform)); go.layer = 5;
            var rt = (RectTransform)go.transform; rt.SetParent(m.transform.parent, false);
            rt.SetAsLastSibling();                                         // 窓より後の兄弟 = 窓より手前に描く
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1); rt.sizeDelta = new Vector2(1, 1);
            go.AddComponent<Game2DTutorial>().modal = m;
        }

        public Game2DModal modal;
        // 2 枚重ね (issue #109): この部品の RawImage = 画面全体を暗くする幕 (強調の範囲だけ穴と枠)、 子の「Window」 = 文面の板
        private RawImage _dimImg; private RectTransform _dimRt; private Texture2D _dimTex;
        private RawImage _img; private RectTransform _rt; private Texture2D _tex;
        private RectInt? _focus, _focus2, _explicitFocus;
        private bool _withFocus = true;
        private int _stable; private string _probe; private RectInt? _probeRect; private float _probeT;
        private int _winW = W;
        private Game2DTutorialText.Entry _entry;
        private string _shortBody;
        private readonly List<Page> _pages = new List<Page>();
        private int _page, _w, _h, _px, _py, _hoverBtn = -1, _lastOwned = -1, _openFrame = -10;
        private float _t; private bool _dirty, _manual, _parryGate;
        private readonly List<RectInt> _btnR = new List<RectInt>();
        private readonly List<string> _btnA = new List<string>();
        private bool _locked;

        private const int W = 408, Pad = 12, TopY = 7, TitleH = 14, BtnH = 22, MaxLines = 10, Hang = 10;
        private const float InDur = 0.18f, DimIn = 0.3f;
        private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        private struct Line { public string s; public bool[] em; public int y; }
        private sealed class Page { public readonly List<Line> lines = new List<Line>(); public int h; }

        private void Awake()
        {
            _inst = this;
            // 幕: 格子いっぱい (左上が原点)
            _dimRt = (RectTransform)transform;
            _dimRt.anchorMin = _dimRt.anchorMax = _dimRt.pivot = new Vector2(0, 1);
            _dimRt.anchoredPosition = Vector2.zero; _dimRt.sizeDelta = new Vector2(Game2DLayout.Width, Game2DLayout.Height);
            _dimImg = gameObject.AddComponent<RawImage>(); _dimImg.raycastTarget = false; _dimImg.enabled = false;
            // 板: 幕の子 (幕より手前に描く)
            var win = new GameObject("Window", typeof(RectTransform)); win.layer = 5;
            _rt = (RectTransform)win.transform; _rt.SetParent(transform, false);
            _rt.anchorMin = _rt.anchorMax = _rt.pivot = new Vector2(0, 1); _rt.sizeDelta = new Vector2(1, 1);
            _img = win.AddComponent<RawImage>(); _img.raycastTarget = false; _img.enabled = false;
#if UNITY_EDITOR
            foreach (var tp in Table) if (Game2DTutorialText.Find(tp.title) == null)
                Debug.LogWarning("[Game2DTutorial] 手引きの文に「" + tp.title + "」が無い (handbook の見出しを変えた? python Tools/sync_handbook.py を回して TutorialTopics を合わせる)");
#endif
        }

        private void OnDisable()
        {
            ReleaseInput();
            if (_cur != null) Hide();
        }

        private void OnDestroy()
        {
            if (_inst == this) _inst = null;
            if (_tex != null) Destroy(_tex);
            if (_dimTex != null) Destroy(_dimTex);
            ReleaseInput();
            _cur = null;
        }

        private void Update()
        {
            var gm = GameManager.Instance;
            if (gm == null) { if (_cur != null) Hide(); SyncInput(); return; }
            // ラン指定で手引きの文を止める間 (チュートリアルのラン・RunSpec.hide): BOT の時と同じく出さず、 見た印も付けない (本編でまた出る)
            if (Application.isBatchMode || GameHooks.BotDriving || (!_manual && !_parryGate && RunSpec.Hides(RunSpec.HideHandbook)))
            {
                _queue.Clear();
                if (_cur != null) Hide();          // 印は付けない (人が遊ぶ時にまた出る)
                SyncInput(); return;
            }
            if (_cur != null && _parryGate)
            {
                if (!Game2DParryOverlay.Active) { Hide(); SyncInput(); return; }
                if (Time.frameCount > _openFrame) HandleInput();
                if (_cur != null) Draw();
                SyncInput();
                return;
            }
            Watch(gm);
            if (_cur != null && !_manual && !SceneOk(Table[IndexOf(_cur)].scene, gm, true)) Hide();      // 場面が消えた (ロード画面が始まった・戦闘が閉じた): 下げて頼み直しを待つ
            if (_cur == null) TryStart(gm);
            if (_cur != null && Time.frameCount > _openFrame) { HandleInput(); }
            if (_cur != null) { Track(); Draw(); }
            SyncInput();
        }

        // ── 状態を見て頼む節 ──

        private void Watch(GameManager gm)
        {
            var ph = gm.CurrentPhase;
            if (ph == GameManager.GamePhase.Title)
            {
                Request(TutorialTopics.RunAndReturn);
                if (ClearedThirdLayerEver()) Request(TutorialTopics.Challenge);      // 「挑戦」: 第三層をクリアした記録がある (前の起動のクリアも拾う)
            }
            else if (ph == GameManager.GamePhase.MapNavigation)
            {
                Request(TutorialTopics.WalkLayer);
                var fm = gm.FreeMap;
                if (fm != null && fm.StormMode) Request(TutorialTopics.Storm);      // 「嵐と不安定」: 嵐のある層に初めて入った時 (不安定・出現枠の 1 頁要約)
                if (fm != null && fm.FoeAlive && fm.Territory.Count > 0) Request(TutorialTopics.Patrol);
            }
            var run = gm.Run;
            int owned = run?.ownedPassiveItems != null ? run.ownedPassiveItems.Count : -1;
            if (owned != _lastOwned)
            {
                _lastOwned = owned;
                if (owned > 0 && !TutorialSeen.Has(TutorialTopics.Keyword))
                    foreach (var axis in ItemSystem.PassiveSkills.AxisRules.Ranked)
                        if (ItemSystem.PassiveSkills.AxisRules.Count(run, axis) > 0) { Request(TutorialTopics.Keyword); break; }
            }
            if (run != null) WatchRun(run, ph);
            if (Game2DBattleSim.Active)
            {
                var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
                if (ctx != null)
                {
                    if (ctx.consShield > 0) Request(TutorialTopics.BlockAndShield);
                    if (ctx.EnemyPoison > 0) Request(TutorialTopics.Poison);
                    if (ctx.enemyBleedStacks > 0) Request(TutorialTopics.Bleed);
                    if (ctx.GetCharge() > 0) Request(TutorialTopics.Charge);
                    if (ctx.rinkaiMeter > 0) Request(TutorialTopics.Rinkai);
                    if (ctx.supportState.ammo > 0 || ctx.supportState.battleShotsFired > 0) Request(TutorialTopics.Support);
                    if (ctx.firedRolesThisTurn.Count > 0) Request(TutorialTopics.Role);      // 「役」: 初めて役が成立した (CombatManager.ResolveRoles が積む・次のターンの頭で空になる)
                }
                // 「カードの山札」（残す）: 本編 2 戦目以降（または 2T 振り直し誘導完了後）、余剰の残せる手札がある初機会
                if (!TutorialSeen.Has(TutorialTopics.Deck) && RunSpec.Current == null && Game2DBattleLcd.Instance != null)
                {
                    var sim = Game2DBattleLcd.Instance.GetComponent<Game2DBattleSim>();
                    if (sim != null && sim.CanOperate && sim.rolled)
                    {
                        bool eligibleTurn = (run != null && run.totalBattles >= 1)
                            || sim.turn >= 3
                            || (sim.turn == 2 && (!sim.CanRerollNow || TutorialSeen.Has(TutorialTopics.RollDice)));
                        if (eligibleTurn && HasUnpluggedKeepable(sim))
                            Request(TutorialTopics.Deck);
                    }
                }
            }
        }

        private static bool HasUnpluggedKeepable(Game2DBattleSim sim)
        {
            if (sim == null || sim.board == null || sim.board.Count <= sim.DiceCount) return false;
            for (int i = 0; i < sim.board.Count; i++)
                if (sim.CanKeep(i)) return true;
            return false;
        }

        // ラン中の増減を見る節 (物資・持ち物) の前の値。 ランが替わったら (新しいラン・続きから) 取り直す。
        private GameLoop.RunState _watchRun; private int _lastProv, _lastItems;

        /// <summary>ランの状態を見て頼む節: 前哨基地 / 賽 / 物資 / 持ち物。</summary>
        private void WatchRun(GameLoop.RunState run, GameManager.GamePhase ph)
        {
            int items = (run.ownedPassiveItems != null ? run.ownedPassiveItems.Count : 0) + (run.ownedConsumables != null ? run.ownedConsumables.Count : 0);
            if (run != _watchRun) { _watchRun = run; _lastProv = run.provision; _lastItems = items; }
            // 「前哨基地」: 回復と補給のある層 (ファーム層の次から・GameManager.EnterFloor) の前哨基地に立っている
            if (ph == GameManager.GamePhase.MapNavigation && !MapSystem.FreeMove.FloorPlan.IsFarm(run.Depth)
                && MapSystem.MapManager.Instance != null && MapSystem.MapManager.Instance.CurrentNode != null
                && MapSystem.MapManager.Instance.CurrentNode.type == MapSystem.TileType.Outpost)
                Request(TutorialTopics.Outpost);
            // 「挑戦」: このランで第三層のボスを倒した (〈決意〉で先へ進むランは、 エンドの記録が付かないのでここで頼む)。 出すのはタイトルに戻ってから (Scene.Title)
            if (run.Depth > run.normalClearFloor || (run.Depth == run.normalClearFloor && run.bossDefeatedThisFloor))
                Request(TutorialTopics.Challenge);
            // 「物資」: 地図の上で物資が減った (歩いた)
            if (run.provision != _lastProv)
            {
                if (run.provision < _lastProv && ph == GameManager.GamePhase.MapNavigation) Request(TutorialTopics.Provision);
                _lastProv = run.provision;
            }
            // 「持ち物」: ランの途中で品 (パッシブ・消耗品) が増えた ── 開始時に配られた分は数えない
            if (items != _lastItems)
            {
                if (items > _lastItems) Request(TutorialTopics.Inventory);
                _lastItems = items;
            }
            // 「賽」: 最初の賽から替えた (ADR-0015)
            if (!TutorialSeen.Has(TutorialTopics.Dice) && GameLoop.EquippedDie.IdOf(run) != GameLoop.ItemIds.StartingDie)
                Request(TutorialTopics.Dice);
            // 「出現の枠」: 最初のタグ秘宝が登録された時 (マップ復帰またはショップで発火)
            if (!TutorialSeen.Has(TutorialTopics.AxisLock) && run.lockedAxes != null && run.lockedAxes.Count > 0)
                Request(TutorialTopics.AxisLock);
        }

        /// <summary>第三層をクリアした記録がメタ進行にあるか: エンドの記録 (<see cref="Codex.VignetteUnlockState.OnRunClear"/>) か、 挑戦の踏破の記録。</summary>
        private static bool ClearedThirdLayerEver()
        {
            var st = MetaProgression.MetaProgressManager.Instance?.State;
            return st != null && ((st.endingClearKeys != null && st.endingClearKeys.Count > 0) || st.challengeBest > 0);
        }

        private static bool SceneOk(Scene s, GameManager gm, bool showing)
        {
            if (Game2DLoadingScreen.Blocking || Game2DBoot.Busy || Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return false;
            switch (s)
            {
                case Scene.Title: return gm.CurrentPhase == GameManager.GamePhase.Title && (showing || !Game2DModal.WindowActive);
                case Scene.Map: return gm.CurrentPhase == GameManager.GamePhase.MapNavigation && (showing || (!Game2DModal.WindowActive && !Game2DLayerBanner.Busy));
                case Scene.MapOrShop:
                    return (gm.CurrentPhase == GameManager.GamePhase.MapNavigation && (showing || (!Game2DModal.WindowActive && !Game2DLayerBanner.Busy)))
                        || (gm.CurrentPhase == GameManager.GamePhase.ShopVisit && Game2DModal.ActiveCanvas is Game2DShopView);
                case Scene.Battle: return Game2DBattleSim.Active;
                case Scene.Rest: return gm.CurrentPhase == GameManager.GamePhase.RestStop && Game2DModal.ActiveCanvas is Game2DRestView;
                case Scene.MetaBoard: return Game2DModal.ActiveCanvas is MetaBoardView;
                default: return true;
            }
        }

        /// <summary>待ち行列から、 場面の整った節を handbook の順で 1 つ出す。 戦闘の外に残った戦闘の節は捨てる。</summary>
        private void TryStart(GameManager gm)
        {
            if (_queue.Count == 0) return;
            string pick = null; int best = int.MaxValue;
            for (int i = _queue.Count - 1; i >= 0; i--)
            {
                string q = _queue[i]; int k = IndexOf(q);
                if (k < 0 || TutorialSeen.Has(q) || (Table[k].scene == Scene.Battle && !Game2DBattleSim.Active)) { _queue.RemoveAt(i); continue; }
                if (k < best && SceneOk(Table[k].scene, gm, false)) { best = k; pick = q; }
            }
            if (pick == null) return;
            if (!FocusReady(pick)) return;                                 // 強調する部品がばねで入ってくる途中なら、 止まるまで待つ
            _queue.Remove(pick);
            Show(pick);
        }

        /// <summary>用語・ゲージの [?] ボタン等から該当 1 節の手引き全文をその場で開く (既読問わず開く・表示中の対象部品があればスポットライト枠抜き)。</summary>
        public static bool OpenTopic(string title, RectInt? explicitFocus = null, bool withFocus = true)
        {
            if (string.IsNullOrEmpty(title) || Application.isBatchMode || GameHooks.BotDriving) return false;
            if (_inst == null) Attach();
            if (_inst == null) return false;
            var entry = Game2DTutorialText.Find(title);
            if (entry == null) return false;
            _inst._manual = true;
            _inst._parryGate = false;
            _inst._explicitFocus = explicitFocus;
            _inst._withFocus = withFocus;
            _inst._entry = entry;
            _inst._shortBody = null;      // 手動オープンは要約ではなく手引き全文をしっかり見せる
            _cur = title; _inst._page = 0; _inst._t = 0f; _inst._hoverBtn = -1; _inst._dirty = true; _inst._openFrame = Time.frameCount;
            _inst._focus = _inst.ResolveFocus(title, explicitFocus, withFocus, out _inst._focus2);
            _inst.Layout();
            _inst._dimImg.enabled = true;
            _inst.transform.SetAsLastSibling();
            _inst.SyncInput();
            Game2DSfx.Play("ui_open", 0.8f);
            return true;
        }

        /// <summary>初回致死パリィ暗転着弾の瞬間ゲート: 収束閃光カウント開始前に 1 頁手引きを割り込み表示し、閉じ次フレームから t=0 で開始させる。</summary>
        public static bool TryOpenParryGate()
        {
            if (Application.isBatchMode || GameHooks.BotDriving || RunSpec.Hides(RunSpec.HideHandbook)) return false;
            if (_cur != null || TutorialSeen.Has(TutorialTopics.LethalParry)) return false;
            if (_inst == null) Attach();
            if (_inst == null) return false;
            var entry = Game2DTutorialText.Find(TutorialTopics.LethalParry);
            if (entry == null) return false;
            int idx = IndexOf(TutorialTopics.LethalParry);
            _inst._manual = false;
            _inst._parryGate = true;
            _inst._explicitFocus = null;
            _inst._withFocus = false;
            _inst._entry = entry;
            _inst._shortBody = idx >= 0 ? Table[idx].shortBody : null;
            _cur = TutorialTopics.LethalParry;
            _inst._page = 0; _inst._t = 0f; _inst._hoverBtn = -1; _inst._dirty = true; _inst._openFrame = Time.frameCount;
            _inst._focus = null; _inst._focus2 = null;
            _inst.Layout();
            _inst._dimImg.enabled = true;
            _inst.transform.SetAsLastSibling();
            _inst.SyncInput();
            Game2DSfx.Play("ui_open", 0.8f);
            return true;
        }

        private void Show(string title)
        {
            _entry = Game2DTutorialText.Find(title); if (_entry == null) return;
            _manual = false;
            _parryGate = false;
            _explicitFocus = null;
            _withFocus = true;
            int idx = IndexOf(title);
            _shortBody = idx >= 0 ? Table[idx].shortBody : null;
            _cur = title; _page = 0; _t = 0f; _hoverBtn = -1; _dirty = true; _openFrame = Time.frameCount;
            _focus = FocusRect(title, out _focus2);
            Layout();
            _dimImg.enabled = true;
            transform.SetAsLastSibling();
            Game2DSfx.Play("ui_open", 0.8f);
        }

        /// <summary>下げる (印は付けない)。</summary>
        private void Hide() { _manual = false; _parryGate = false; _explicitFocus = null; _withFocus = true; _focus = null; _focus2 = null; _cur = null; _entry = null; _shortBody = null; _img.enabled = false; _dimImg.enabled = false; _closeFrame = Time.frameCount; }

        // ── 強調 (issue #109 + 再編全画面スポットライト) ──
        //   節ごとに「見てほしい部品」を決め、 現在表示中の画面から 480×270 格子での範囲を求める。
        //   画面全体を幕で暗くし、 範囲の内側だけ幕を抜いて枠で囲む。 文面の板は範囲に重ならない所へ置く。 部品が無い・別画面なら中央モーダルへフォールバック。

        /// <summary>強調する部品の種類。</summary>
        internal enum Focus
        {
            None,
            NavWeather, NavAxis, NavWalk, NavBottom,
            Intent, Reroll, ChargeGauge, HeatGauge, SupportGauge, BossStagger, Ports, Stat, Ctl, Hand,
            RestActions, ShopTabs, InvToggle, DeckHeader, MetaGrid, ChallengeGauge, EventDice,
        }

        /// <summary>節 → 強調する部品。 ここに無い節は強調しない (中央モーダル)。</summary>
        internal static Focus FocusOf(string title)
        {
            switch (title)
            {
                case TutorialTopics.WalkLayer: return Focus.NavWalk;               // 右列 (測量/待つ) + 下帯 (物資)
                case TutorialTopics.Storm: return Focus.NavWeather;                // 上帯天気・嵐ピル
                case TutorialTopics.AxisLock: return Focus.NavAxis;                // 地図: 上帯出現ピル / ショップ: 出現ピル
                case TutorialTopics.Provision: return Focus.NavBottom;             // 下帯物資
                case TutorialTopics.RollDice: return Focus.Reroll;                 // 左下振り直し枠
                case TutorialTopics.Telegraph:
                case TutorialTopics.Long: return Focus.Intent;                     // 予告・激化 (敵頭上)
                case TutorialTopics.Plug:
                case TutorialTopics.Role: return Focus.Ports;                      // ダイス・ロール帯
                case TutorialTopics.Deck: return Focus.DeckHeader;                 // 山札画面: 一覧 / 戦闘: 手札帯
                case TutorialTopics.Kinds: return Focus.Hand;                      // 手札帯
                case TutorialTopics.BlockAndShield:
                case TutorialTopics.Crit:
                case TutorialTopics.ForceCrit: return Focus.Stat;                  // 左下 HP・シールド帯
                case TutorialTopics.Charge: return Focus.ChargeGauge;              // 左下充電ゲージ
                case TutorialTopics.Rinkai: return Focus.HeatGauge;                // 左列臨界ゲージ
                case TutorialTopics.Support: return Focus.SupportGauge;            // 左列装填ゲージ
                case TutorialTopics.BossDown: return Focus.BossStagger;            // 敵頭上・混乱ゲージ
                case TutorialTopics.Flee: return Focus.Ctl;                        // 右列操作
                case TutorialTopics.Equip: return Focus.RestActions;               // 休憩: 下部 5 行動ボタン
                case TutorialTopics.Shop: return Focus.ShopTabs;                   // ショップ: 棚タブ
                case TutorialTopics.Inventory: return Focus.InvToggle;             // 持ち物: [簡易|詳細]
                case TutorialTopics.MetaPanel: return Focus.MetaGrid;              // 整備盤: 3×3 盤面
                case TutorialTopics.Challenge: return Focus.ChallengeGauge;        // 挑戦: 難易度ゲージ
                case TutorialTopics.EventDice: return Focus.EventDice;             // イベント: 2D 賽ロール帯
                default: return Focus.None;
            }
        }

        private static bool HasFocus(string title) => FocusOf(title) != Focus.None;

#if UNITY_EDITOR
        // ── テスト用ヘルパ (EditMode 検証) ──
        public static int AutoPopupTopicCount()
        {
            int n = 0;
            for (int i = 0; i < Table.Length; i++) if (Table[i].held == null) n++;
            return n;
        }
        public static string[] AllTableTopics()
        {
            var r = new string[Table.Length];
            for (int i = 0; i < Table.Length; i++) r[i] = Table[i].title;
            return r;
        }
        public static string[] AutoPopupTopics()
        {
            var r = new List<string>();
            for (int i = 0; i < Table.Length; i++) if (Table[i].held == null) r.Add(Table[i].title);
            return r.ToArray();
        }
        public static bool HasFocusForTest(string title) => FocusOf(title) != Focus.None;
        public static RectInt? ResolveFocusForTest(string title, RectInt? explicitFocus = null, bool withFocus = true)
        {
            if (explicitFocus.HasValue) return PadScreenRect(explicitFocus.Value);
            if (!withFocus) return null;
            return FocusRectStatic(title, out _);
        }
#endif

        private const int FocusPad = 2;

        private static RectInt PadScreenRect(RectInt q)
        {
            int lx0 = Mathf.Max(0, q.x - FocusPad), ly0 = Mathf.Max(0, q.y - FocusPad);
            int lx1 = Mathf.Min(Game2DLayout.Width, q.xMax + FocusPad), ly1 = Mathf.Min(Game2DLayout.Height, q.yMax + FocusPad);
            return new RectInt(lx0, ly0, Mathf.Max(4, lx1 - lx0), Mathf.Max(4, ly1 - ly0));
        }

        private static RectInt PadLcdRect(RectInt r)
            => PadScreenRect(Game2DGuiRt.InLcd ? r : LcdRectOnScreen(r));

        private static RectInt OffsetModalRect(RectInt r)
        {
            var o = Game2DModal.ActiveWindowOrigin;
            return PadScreenRect(new RectInt(o.x + r.x, o.y + r.y, r.width, r.height));
        }

        /// <summary>液晶の絵の上の範囲 (戦闘の部品・液晶の dot) を、 画面に見えている範囲 (GUI の格子の dot) へ写す (2026-11-16)。</summary>
        private static RectInt LcdRectOnScreen(RectInt q)
        {
            var sc = FindObjectOfType<Game2DScreen>(); var lq = sc != null ? sc.lcdQuad : null;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i <= 2; i++)
                for (int j = 0; j <= 2; j++)
                {
                    if (i == 1 && j == 1) continue;
                    var s = Game2DPointer.ScreenDotOfLcd(lq, new Vector2(q.x + q.width * i * 0.5f, q.y + q.height * j * 0.5f));
                    x0 = Mathf.Min(x0, s.x); x1 = Mathf.Max(x1, s.x); y0 = Mathf.Min(y0, s.y); y1 = Mathf.Max(y1, s.y);
                }
            int ix0 = Mathf.FloorToInt(x0), iy0 = Mathf.FloorToInt(y0);
            return new RectInt(ix0, iy0, Mathf.CeilToInt(x1) - ix0, Mathf.CeilToInt(y1) - iy0);
        }

        private RectInt? ResolveFocus(string title, RectInt? explicitFocus, bool withFocus, out RectInt? second)
        {
            second = null;
            if (explicitFocus.HasValue) return PadScreenRect(explicitFocus.Value);
            if (!withFocus) return null;
            return FocusRect(title, out second);
        }

        /// <summary>部品の範囲 (格子の dot・左上が原点・余白 <see cref="FocusPad"/> 込み・画面の内側に切る)。 部品が無い・隠れているなら null。</summary>
        private RectInt? FocusRect(string title, out RectInt? second) => FocusRectStatic(title, out second);

        private static RectInt? FocusRectStatic(string title, out RectInt? second)
        {
            second = null;
            var f = FocusOf(title);
            if (f == Focus.None) return null;

            var canvas = Game2DModal.ActiveCanvas;
            // ── モーダルキャンバス上のライブ部品 ──
            if (f == Focus.NavAxis && canvas is Game2DShopView shopKw && shopKw.KwFocusRect.HasValue)
                return OffsetModalRect(shopKw.KwFocusRect.Value);
            if (f == Focus.ShopTabs && canvas is Game2DShopView shopTabs && shopTabs.TabsFocusRect.HasValue)
                return OffsetModalRect(shopTabs.TabsFocusRect.Value);
            if (f == Focus.RestActions && canvas is Game2DRestView)
                return OffsetModalRect(Game2DRestView.ActionsFocusRect);
            if (f == Focus.InvToggle && canvas is InventoryGridView inv && inv.ToggleFocusRect.HasValue)
                return OffsetModalRect(inv.ToggleFocusRect.Value);
            if (f == Focus.DeckHeader && canvas is TerminalDeckView deck && deck.GridFocusRect.HasValue)
                return OffsetModalRect(deck.GridFocusRect.Value);
            if (f == Focus.MetaGrid && canvas is MetaBoardView)
                return OffsetModalRect(MetaBoardView.GridFocusRect);
            if (f == Focus.ChallengeGauge && canvas is ChallengeBoardView)
                return OffsetModalRect(ChallengeBoardView.ChallengeFocusRect);
            // モーダル / 図鑑が最前面に出ている間は背後の戦闘・地図・イベント要素へスポットライトを貫通させない (中央フォールバック)
            if (Game2DModal.ActiveInstance != null || Game2DGalleryScreen.Blocking)
                return null;

            // ── イベント画面 (LCD) ──
            if (f == Focus.EventDice)
            {
                var ev = Game2DEventScreen.ActiveView;
                if (ev != null && ev.EventDiceFocusRect.HasValue)
                    return PadLcdRect(ev.EventDiceFocusRect.Value);
                return null;
            }

            // ── 戦闘画面 (LCD・Game2DBattleLcd) ──
            if (Game2DBattleLcd.Drawing && Game2DBattleLcd.Instance != null)
            {
                Game2DBattleLcd.Part? part = null;
                switch (f)
                {
                    case Focus.Intent: part = Game2DBattleLcd.Part.Intent; break;
                    case Focus.Reroll: part = Game2DBattleLcd.Part.Reroll; break;
                    case Focus.ChargeGauge: part = Game2DBattleLcd.Part.ChargeGauge; break;
                    case Focus.HeatGauge: part = Game2DBattleLcd.Part.HeatGauge; break;
                    case Focus.SupportGauge: part = Game2DBattleLcd.Part.SupportGauge; break;
                    case Focus.BossStagger: part = Game2DBattleLcd.Part.BossStagger; break;
                    case Focus.Ports: part = Game2DBattleLcd.Part.Ports; break;
                    case Focus.Stat: part = Game2DBattleLcd.Part.Stat; break;
                    case Focus.Ctl: part = Game2DBattleLcd.Part.Ctl; break;
                    case Focus.Hand:
                    case Focus.DeckHeader: part = Game2DBattleLcd.Part.Hand; break;
                }
                if (part.HasValue)
                {
                    var r = Game2DBattleLcd.Instance.FocusRect(part.Value, title == TutorialTopics.Long);
                    if (!r.HasValue) return null;
                    return PadLcdRect(r.Value);
                }
            }

            // ── 地図 HUD (Game2DNavExtras) ──
            if (f == Focus.NavWeather)
                return Game2DNavExtras.WeatherFocusRect.HasValue ? (RectInt?)PadScreenRect(Game2DNavExtras.WeatherFocusRect.Value) : null;
            if (f == Focus.NavAxis)
                return Game2DNavExtras.AxisFocusRect.HasValue ? (RectInt?)PadScreenRect(Game2DNavExtras.AxisFocusRect.Value) : null;
            if (f == Focus.NavBottom)
                return Game2DNavExtras.BottomFocusRect.HasValue ? (RectInt?)PadScreenRect(Game2DNavExtras.BottomFocusRect.Value) : null;
            if (f == Focus.NavWalk)
            {
                var rRight = Game2DNavExtras.RightFocusRect;
                var rBot = Game2DNavExtras.BottomFocusRect;
                if (rRight.HasValue && rBot.HasValue)
                {
                    second = PadScreenRect(rBot.Value);
                    return PadScreenRect(rRight.Value);
                }
                if (rRight.HasValue) return PadScreenRect(rRight.Value);
                if (rBot.HasValue) return PadScreenRect(rBot.Value);
            }
            return null;
        }

        /// <summary>強調する部品が 3 フレーム続けて同じ所にある (ばねが止まった) か。 1 秒待っても止まらなければ出す。 部品の無い節はすぐ true。</summary>
        private bool FocusReady(string title)
        {
            if (!HasFocus(title)) return true;
            var r = FocusRect(title, out _);
            if (_probe != title) { _probe = title; _probeRect = r; _stable = 0; _probeT = 0f; return false; }
            _probeT += Time.unscaledDeltaTime;
            if (r.HasValue && _probeRect.HasValue && r.Value.Equals(_probeRect.Value)) _stable++; else { _stable = 0; _probeRect = r; }
            if (_stable >= 3 || _probeT > 1f) { _probe = null; return true; }
            return false;
        }

        /// <summary>出している間、 部品の範囲を読み直す (ばね・画面の出入りで動く)。 変わったら板を置き直し、 幕を描き直す。</summary>
        private void Track()
        {
            var r = ResolveFocus(_cur, _explicitFocus, _withFocus, out var r2);
            bool same1 = r.HasValue == _focus.HasValue && (!r.HasValue || r.Value.Equals(_focus.Value));
            bool same2 = r2.HasValue == _focus2.HasValue && (!r2.HasValue || r2.Value.Equals(_focus2.Value));
            if (same1 && same2) return;
            _focus = r; _focus2 = r2; Layout(); _dirty = true;
        }

        private static bool OverlapsFocus(RectInt box, RectInt? f, int gap)
        {
            if (!f.HasValue) return false;
            var v = f.Value;
            return box.x < v.xMax + gap && box.xMax > v.x - gap && box.y < v.yMax + gap && box.yMax > v.y - gap;
        }

        /// <summary>板の大きさと位置を決める。 範囲の上か下に入ればそこ (空きの広い側から)・入らなければ左右の空き (幅を詰めて折り返し直す)・
        /// どこにも入らなければ空きの広い側に寄せる。 範囲が無ければ中央。</summary>
        private void Layout()
        {
            const int Gap = 6, MinSideW = 220, Edge = 2;
            int SW = Game2DLayout.Width, SH = Game2DLayout.Height;
            _winW = W; Paginate();
            _px = (SW - _w) / 2; _py = (SH - _h) / 2;
            if (_focus.HasValue)
            {
                var f = _focus.Value;
                int above = f.y - Gap - Edge, below = SH - f.yMax - Gap - Edge;
                bool placed = false;
                foreach (bool down in below >= above ? new[] { true, false } : new[] { false, true })
                {
                    int room = down ? below : above;
                    if (room < _h) continue;
                    int cy = down ? f.yMax + Gap + (room - _h) / 2 : Edge + (room - _h) / 2;
                    var cand = new RectInt(_px, cy, _w, _h);
                    if (OverlapsFocus(cand, _focus2, Gap)) continue;
                    _py = cy;
                    placed = true; break;
                }
                if (!placed)
                {
                    int left = f.x - Gap - Edge, right = SW - f.xMax - Gap - Edge;
                    int room = Mathf.Max(left, right);
                    if (room >= MinSideW)
                    {
                        _winW = Mathf.Min(W, room); Paginate();
                        int cx = right >= left ? f.xMax + Gap + (room - _w) / 2 : Edge + (room - _w) / 2;
                        int yMin = Edge, yMax = SH - Edge - _h;
                        if (_focus2.HasValue)
                        {
                            var f2 = _focus2.Value;
                            bool horizHit = cx < f2.xMax + Gap && cx + _w > f2.x - Gap;
                            if (horizHit)
                            {
                                int topAvail = f2.y - Gap - Edge;
                                int botAvail = SH - f2.yMax - Gap - Edge;
                                if (topAvail >= _h && topAvail >= botAvail) yMax = f2.y - Gap - _h;
                                else if (botAvail >= _h) yMin = f2.yMax + Gap;
                            }
                        }
                        _px = cx;
                        _py = Mathf.Clamp(f.y + (f.height - _h) / 2, yMin, Mathf.Max(yMin, yMax));
                    }
                    else _py = below >= above ? SH - Edge - _h : Edge;          // どこにも入らない: 空きの広い側の端へ (少し重なる)
                }
            }
            if (_tex == null || _tex.width != _w || _tex.height != _h)
            {
                if (_tex != null) Destroy(_tex);
                _tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DTutorial" };
            }
            _img.texture = _tex; _img.enabled = true;
            _rt.sizeDelta = new Vector2(_w, _h); _rt.anchoredPosition = new Vector2(_px, -_py);
            _page = Mathf.Clamp(_page, 0, _pages.Count - 1);
            DrawDim();
        }

        /// <summary>幕の色 (暗さ) と枠の色。 枠は控えめな象牙色 (原色にしない)、 外側に 1 dot の暗い縁を付けて地図の上でも読めるように。</summary>
        private static readonly Color32 DimCol = new Color32(0x05, 0x04, 0x03, 168), FrameCol = Game2DKit.Ivory, FrameShadow = new Color32(0x05, 0x03, 0x02, 230);

        private static void CutoutFocus(KitPix p, RectInt f)
        {
            p.Rect(f.x - 1, f.y - 1, f.width + 2, f.height + 2, FrameShadow);   // 外の暗い縁
            p.Rect(f.x, f.y, f.width, f.height, FrameCol);                      // 枠
            p.Rect(f.x + 1, f.y + 1, f.width - 2, f.height - 2, default);       // 内側は抜く (暗くしない)
        }

        private void DrawDim()
        {
            int SW = Game2DLayout.Width, SH = Game2DLayout.Height;
            if (_dimTex == null)
            {
                _dimTex = new Texture2D(SW, SH, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DTutorialDim" };
                _dimImg.texture = _dimTex;
            }
            var p = new KitPix(SW, SH);
            p.Rect(0, 0, SW, SH, DimCol);
            if (_focus.HasValue) CutoutFocus(p, _focus.Value);
            if (_focus2.HasValue) CutoutFocus(p, _focus2.Value);
            p.Apply(_dimTex);
        }

        /// <summary>読み終えた: 印を付けて閉じ、 続けて出せる節があれば出す。</summary>
        private void Finish()
        {
            bool wasParry = _parryGate;
            TutorialSeen.Mark(_cur);
            Game2DSfx.Play("ui_close");
            Hide();
            if (!wasParry) { var gm = GameManager.Instance; if (gm != null) TryStart(gm); }
        }

        // ── 入力 ──

        private void HandleInput()
        {
            bool space = Input.GetKeyDown(KeyCode.Space);
            if (space) GameManager.ScreenUsedSpaceFrame = Time.frameCount;
            bool next = space || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.RightArrow);
            bool prev = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.Backspace);
            if (Input.GetKeyDown(KeyCode.Escape)) { Finish(); return; }
            int hv = -1;
            if (modal != null && Game2DPointer.TryDot(modal.screen, out var d))
                for (int i = 0; i < _btnR.Count; i++) { var r = _btnR[i]; if (d.x >= _px + r.x && d.x < _px + r.x + r.width && d.y >= _py + r.y && d.y < _py + r.y + r.height) { hv = i; break; } }
            if (hv != _hoverBtn) { if (hv >= 0) Game2DSfx.Play("ui_hover", 0.7f); _hoverBtn = hv; _dirty = true; }
            if (hv >= 0 && Input.GetMouseButtonDown(0)) { if (_btnA[hv] == "prev") prev = true; else next = true; }
            if (prev && _page > 0) { _page--; _dirty = true; Game2DSfx.Play("ui_click"); }
            else if (next)
            {
                if (_page < _pages.Count - 1) { _page++; _dirty = true; Game2DSfx.Play("ui_click"); }
                else Finish();
            }
        }

        /// <summary>出している間 (と閉じたフレーム) は、 タイトルのボタンと GameManager のキーを止める。</summary>
        private void SyncInput()
        {
            bool block = Blocking;
            if (block && !_locked)
            {
                SpriteButton.LockInput(this);
                Game2DModal.LockScreenInput(this);
                _locked = true;
            }
            else if (!block && _locked) ReleaseInput();
        }

        private void ReleaseInput()
        {
            if (!_locked) return;
            SpriteButton.UnlockInput(this);
            Game2DModal.UnlockScreenInput(this);
            _locked = false;
        }

        // ── ページ割り ──
        //   段落 (\n 区切り・handbook の空行の区切り) 1 つが 1 ページ (issue #110: 1 ページで覚えることを 1 つに)。 折り返して MaxLines 行を超える段落だけ途中で次のページへ送る。
        //   板の高さは全ページで一番高いページに合わせる (ページ送りで板の大きさが変わらない)。

        private int BodyW => _winW - Pad * 2 - Hang;

        private void Paginate()
        {
            _pages.Clear();
            int LH = Game2DJpFont.LineH, cap = MaxLines * LH;
            var cur = new Page(); int y = 0;
            bool compact = !string.IsNullOrEmpty(_shortBody);
            string src = compact ? _shortBody : _entry.body;
            const int ParaGap = 4;
            foreach (var para in src.Split('\n'))
            {
                var lines = WrapEm(para, BodyW);
                if (lines.Count == 0) continue;
                if (cur.lines.Count > 0)
                {
                    if (compact)
                    {
                        if (y + ParaGap + LH <= cap) y += ParaGap;
                        else { _pages.Add(cur); cur = new Page(); y = 0; }
                    }
                    else { _pages.Add(cur); cur = new Page(); y = 0; }      // 全文モードは段落ごとに改ページ
                }
                foreach (var ln in lines)
                {
                    if (y + LH > cap && cur.lines.Count > 0) { _pages.Add(cur); cur = new Page(); y = 0; }
                    var l = ln; l.y = y; cur.lines.Add(l); y += LH; cur.h = y;
                }
            }
            if (cur.lines.Count > 0 || _pages.Count == 0) _pages.Add(cur);
            int maxH = LH; foreach (var p in _pages) maxH = Mathf.Max(maxH, p.h);
            _w = _winW; _h = Mathf.Min(Game2DLayout.Height - 4, BodyY + maxH + 8 + BtnH + Pad);
        }

        private const int BodyY = TopY + TitleH + 7;

        /// <summary>**…** を強調として読み、 幅 maxW で折り返す。 行頭の句読点は前の行へぶら下げる (Hang ドットまで)。</summary>
        private static List<Line> WrapEm(string s, int maxW)
        {
            var src = Game2DTutorialText.WrapEm(s, maxW, Hang, false);
            var outL = new List<Line>(src.Count);
            for (int i = 0; i < src.Count; i++) outL.Add(new Line { s = src[i].text, em = src[i].em });
            return outL;
        }

        // ── 絵 ──

        private void Draw()
        {
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            bool entering = _t < DimIn; _t += dt;
            _dimImg.color = new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_t / DimIn)));      // 幕はゆっくり降りる (板は網目で入る)
            if (!_dirty && !entering) return;
            _dirty = false;
            var p = new KitPix(_w, _h);
            p.NineSlice(Game2DKit.Frame, 12, Game2DKit.Well);
            int x0 = Pad, iw = _w - Pad * 2, LH = Game2DJpFont.LineH;
            // 題 (左) と ページ (右)
            Game2DJpFont.Draw(p, _entry.title, x0, TopY, Game2DKit.Ivory);
            string pg = "手引き" + (_pages.Count > 1 ? "  " + (_page + 1) + "/" + _pages.Count : "");
            Game2DJpFont.Draw(p, pg, x0 + iw - Game2DJpFont.Width(pg), TopY, Game2DKit.Dim);
            p.Rect(x0, TopY + TitleH + 2, iw, 1, Game2DKit.Faint);
            // 本文 (強調は金)
            var page = _pages[Mathf.Clamp(_page, 0, _pages.Count - 1)];
            foreach (var ln in page.lines)
            {
                int cx = x0 + 2, cy = BodyY + ln.y;
                for (int i = 0; i < ln.s.Length; i++)
                    cx += Game2DJpFont.Draw(p, ln.s[i].ToString(), cx, cy, ln.em[i] ? Game2DKit.Gold : Game2DKit.Ink);
            }
            // ボタン (右寄せ): [前へ] [次へ / 閉じる]
            _btnR.Clear(); _btnA.Clear();
            bool last = _page >= _pages.Count - 1;
            var labels = new List<string>(); var acts = new List<string>();
            if (_page > 0) { labels.Add("前へ"); acts.Add("prev"); }
            labels.Add(last ? "閉じる" : "次へ"); acts.Add("next");
            int by = _h - Pad - BtnH, bx = _w - Pad;
            var rects = new RectInt[labels.Count];
            for (int i = labels.Count - 1; i >= 0; i--) { int bw = Mathf.Max(52, Game2DJpFont.Width(labels[i]) + 20); bx -= bw; rects[i] = new RectInt(bx, by, bw, BtnH); bx -= 5; }
            for (int i = 0; i < labels.Count; i++)
            {
                var r = rects[i]; _btnR.Add(r); _btnA.Add(acts[i]);
                bool isPrimary = acts[i] == "next" || acts[i] == "close";
                bool hovered = i == _hoverBtn;
                p.PlateB(r, isPrimary, hovered);
                var textCol = isPrimary || hovered ? Game2DKit.Ivory : Game2DKit.Ink;
                Game2DJpFont.Draw(p, labels[i], r.x + (r.width - Game2DJpFont.Width(labels[i])) / 2, r.y + (BtnH - Game2DJpFont.Cell + 1) / 2, textCol);
            }
            // 足元の操作の案内 (ボタンの左)
            string hint = _pages.Count > 1
                ? KeyGlyph.Space + " で次へ・" + KeyGlyph.Esc + " で閉じる"
                : KeyGlyph.Space + " / " + KeyGlyph.Esc + " で閉じる・全節は設定「手引き」";
            if (Game2DJpFont.Width(hint) >= bx - x0) hint = KeyGlyph.Space + " で閉じる";
            if (Game2DJpFont.Width(hint) < bx - x0) Game2DJpFont.Draw(p, hint, x0 + 2, by + (BtnH - Game2DJpFont.Cell + 1) / 2, Game2DKit.Dim);
            // 入り: 網目 (4×4 Bayer) で出る
            if (_t < InDur)
            {
                float lv = Mathf.Clamp01(_t / InDur) * 16f;
                for (int y = 0; y < _h; y++)
                    for (int x = 0; x < _w; x++)
                        if (lv <= Bayer[(y & 3) * 4 + (x & 3)]) p.px[(_h - 1 - y) * _w + x] = default;
            }
            p.Apply(_tex);
        }
    }
}
