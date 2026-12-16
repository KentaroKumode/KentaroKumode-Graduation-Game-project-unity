using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace UI.Game2D
{
    public sealed class ModalItem
    {
        public string icon, name, desc, simpleDesc, value, tag; public Color32? tone, tagTone; public bool disabled;
        /// <summary>升目の窓 (店の棚) で、 売れた品。 絵の代わりに「SOLD OUT」の空き枠を出す。</summary>
        public bool soldOut;
        /// <summary>品のレアリティ (2026-11-08)。 付いていると、 アイコンの枠をレアリティの絵 (<see cref="Game2DKit.RarityFrame"/>) で描く。
        /// 字では出さない ── 枠の絵だけで見分ける。 伝説は光が枠を回る。 null は従来の灰色の枠。</summary>
        public ItemSystem.ItemRarity? rarity;
        /// <summary>count / max が付くと [+] [-] で増減できる (整備パネル・設定の音量など)。 max = 0 は数のない行。</summary>
        public int count, max;
        /// <summary>スライダーの行 (<see cref="ScreenDef.sliders"/>) で、 バーの右に出す今の効果。</summary>
        public string effect;
        /// <summary>スライダーの行で、 段数の欄に count/max の代わりに出す字 (挑戦の「2pt」など)。</summary>
        public string numText;
        /// <summary>分離式ボタンの行 (<see cref="ScreenDef.segments"/>) の列ごとの字。 null の列はボタンを置かない (空けて列をそろえる)。</summary>
        public string[] segs;
        /// <summary>押されている列 (-1 = どれも押されていない)。</summary>
        public int segOn = -1;
        /// <summary>挑戦カードの行 (2026-11-08・docs/GAME.md §23-25)。 1..4 だと、 左に Tier の紋章、 右に「− デバフ」(赤) と「+ バフ」(緑) の 2 段で描く。
        /// Tier はレアリティの色を使わない (灰 → 琥珀 → 熾火 → 深紅)。 IV は紋章が脈打つ。
        /// 七つの大罪 (IV・裏なし) は <see cref="buf"/> を null にして、 2 段目に <see cref="sub"/> (フレーバーの一節) を記号なし・沈んだ色で描く (2026-11-22)。</summary>
        public int challengeTier; public string deb, buf, sub;
        /// <summary>カードの窓 (<see cref="ScreenDef.cards"/>) で、 アイコンの代わりに出す 18×18 の絵 (上の行から・賽の面)。 2 倍で描く。</summary>
        public Color32[] art18;
        /// <summary>カードの窓で、 アイコンの代わりに出す端子の札の絵 (<see cref="Game2DBattleLcd.CardArt"/>・62×36・下の行から)。 戦闘の札と同じ絵をそのまま出し、 カードの縁は <see cref="tone"/> (種類の色) になる。</summary>
        public Color32[] artWide;
        /// <summary>カードの窓で、 名前の下に赤い字で出す呪いの 1 行 (「呪い 最大HP−5」)。 付いているとカードの内側に赤い線も引く。 null = 呪いなし。</summary>
        public string curse;
        /// <summary>品の軸名 (報酬カードの上部に軸バッジとして表示・無軸は null)。</summary>
        public string axis;
        /// <summary>棚の束の名前 (板の窓の升目・「秘宝」「消耗品」など)。 同じ段で名前が変わる所に小さく出し、 束ごとに棚板を引く。</summary>
        public string group;
        /// <summary>行のチェックボックス状態 (null = チェックボックスなし / false = 未チェック / true = チェック済み)。</summary>
        public bool? checkState;
        /// <summary>提示カード用タグ (色付き六角リボンで横並び表示。 端子カードの種類・条件・充電・使い捨て・常設など)。</summary>
        public (string label, Color32 col)[] cardTags;
        /// <summary>提示カードが端子の時の種別 (枠色: 攻撃=純クリムゾン / 防御=青鋼 / 補助=緑銅)。</summary>
        public CombatSystem.TerminalKind? cardKind;
        /// <summary>提示カードがレア端子の時 true (四隅の角金具のみアンティーク金)。</summary>
        public bool cardRare;
    }

    /// <summary>板の窓 (<see cref="ScreenDef.plate"/>) の上の帯の右に出す手持ち (「物資 10/10」「300G」)。 coin = 値の左に硬貨の印。 locked = 末尾に錠前アイコン＋Amber 色。 tip = ホバー時の 1 行説明。</summary>
    public sealed class HeadSeg
    {
        public string label, value, tip;
        public Color32? tone;
        public bool coin, locked;
        /// <summary>描いた場所 (値の左端と行の上・演出の行き先に使う)。</summary>
        public int px, py;
    }

    public sealed class ModalBtn
    {
        public string label, action; public bool primary;
        /// <summary>字の左に描く印 (2026-12-06・作者「振り直すをリロールマークにしてボタン化」)。 <see cref="Game2DModal.MarkReroll"/> など。 null = 印なし。</summary>
        public string mark;
        /// <summary>ボタンを指した時の吹き出し (印のボタンは字が短いので、 何のボタンかをここで言う)。 null = 出さない。</summary>
        public string tip;
        /// <summary>板の窓で、 左端に離して置く (「店を出る」「既定に戻す」)。</summary>
        public bool left;
        /// <summary>板の窓で、 字の右に金で出す値 (値段)。 selValue = 選んでいる行の値を出す (「買う 16G」)。</summary>
        public string value; public bool selValue;
        /// <summary>押せない状態 (暗板・Dim 文字で描画し、 押下しても反応しない)。 tip があればホバー説明は維持する。</summary>
        public bool disabled;
    }

    /// <summary>
    /// 窓の中身を自分で描く部品 (2026-11-13・持ち物の升目 <see cref="InventoryGridView"/>)。 <see cref="ScreenDef.canvas"/> に置くと、
    /// 窓は題・足元・ボタンだけを描き、 その間 (行の場所) をこの部品に任せる。 jp の窓だけ。
    /// </summary>
    public interface IModalCanvas
    {
        /// <summary>中身を描く。 area = 行の場所 (窓の座標)。 伝説の枠の光を描いたら true (窓が 8 コマ/秒で描き直す)。</summary>
        bool Draw(KitPix p, RectInt area, int glintTick);
        /// <summary>ボタン・足元の後に、 上に重ねて描く (吹き出し)。</summary>
        void DrawOverlay(KitPix p);
        /// <summary>ポインタ。 local = 窓の左上が原点の dot (inside = false はポインタが画面の外)。 click = ボタンの上でない左クリック。 戻り値 = 描き直しが要る。</summary>
        bool Pointer(Vector2 local, bool inside, bool click);
        /// <summary>キー (窓が出ていて、 手引きの板が上に無い間、 毎フレーム)。 戻り値 = 描き直しが要る。</summary>
        bool Keys();
    }

    /// <summary>仮置きの画面 1 枚ぶんの中身 (題・タブ・行・ボタン)。</summary>
    public sealed class ScreenDef
    {
        public string id, title, sub, icon, footer;
        public int w = 360, h = 0, cols = 1, budget;
        /// <summary>開いた時に選んでいる行 (既定 0)。 〈有効活用〉の窓が、 選ばずに確定した時に戻る 1 枚を最初から選んでおくのに使う。</summary>
        public int sel0;       // h = 0 は中身から自動で決める       // budget > 0 の時は、 行の count の合計 / budget を足元に出す (整備パネル)
        public string[] tabs; public int tab;
        public List<List<ModalItem>> tabItems = new List<List<ModalItem>>();
        public List<ModalBtn> buttons = new List<ModalBtn>();
        public string note;                                  // 帯の注意書き (強盗で店の値段が 2 倍 など)
        public List<ModalItem> Items { get { while (tabItems.Count <= tab) tabItems.Add(new List<ModalItem>()); return tabItems[tab]; } }

        /// <summary>日本語のドット字 (<see cref="Game2DJpFont"/>・1 行 16 ドット) で描く。 実データの画面 (<see cref="Game2DPhaseScreens"/>) はこちら。</summary>
        public bool jp;
        /// <summary>題の下に出す本文 (イベントの文・結果の記録など)。 jp のときだけ。</summary>
        public string body;
        /// <summary>本文の最大行数。 超えた行は描かない ── 長い文は呼ぶ側が頁に割る (<see cref="JpTextLayout.Pages"/>)。</summary>
        public int bodyLines = 5;
        /// <summary>題の行の右端に暗い字で出す頁の位置 (「2/4」など・jp のときだけ・2026-11-13)。 null は出さない。</summary>
        public string pageMark;
        /// <summary>ボタンが押された (action, 選んでいる行)。 null なら見本の動き (トーストを出すだけ)。 設定した画面は Esc で閉じない。</summary>
        public System.Action<string, int> onAction;
        /// <summary>行の高さ (jp のときだけ・0 = 既定)。</summary>
        public int rowH;
        /// <summary>行を「名前・段数・スライド式のバー・今の効果」で描く (jp・count/max の行)。 バーを押す・引くと onAction("slide", 行) が呼ばれ、
        /// 目標の段は <see cref="Game2DModal.SlideTarget"/> に入る。</summary>
        public bool sliders;
        /// <summary>スライダーの行の名前の欄の幅 (dot)。 分離式ボタンの行も同じ欄を使う。</summary>
        public int sliderNameW = 64;
        /// <summary>スライダーのバーに段の区切りを描かない (段の多い目盛り ── 設定の 1〜100 など・2026-11-11)。</summary>
        public bool sliderNoTicks;
        /// <summary>行を「名前・列にそろえた分離式ボタン・今の効果」で描く (jp・<see cref="ModalItem.segs"/> の行)。 ボタンを押すと onAction("seg", 行) が呼ばれ、
        /// 押した列は <see cref="Game2DModal.SegTarget"/> に入る (トグルは呼ぶ側が決める)。</summary>
        public bool segments;
        /// <summary>分離式ボタン 1 つの幅 (dot)。</summary>
        public int segW = 34;
        /// <summary>中身を自分で描く部品 (jp・2026-11-13)。 置くと行 (Items) の代わりにこれが描く。 h は呼ぶ側が決める (自動の高さは行を数えるので)。</summary>
        public IModalCanvas canvas;
        /// <summary>行を、 縦長のカードとして横に並べる (jp・提示の窓: 秘宝・賽・2026-12-06)。 カードの中に絵・名前・説明を全部出すので、 下の詳細の欄は出さない。
        /// 4 枚まで。 窓の高さは <see cref="Game2DModal.CardsH"/> で固定。</summary>
        public bool cards;
        /// <summary>行を「大きなアイコン + 名前 + 値」の升目で並べる (jp・店の棚・2026-12-06・作者「大きなアイコン + 名前で、 アイコンにホバーするとアイテムの説明が出る」)。
        /// 列の数は <see cref="cols"/>。 説明は下の詳細の欄に出さず、 アイコンを指した時の吹き出しで出す。</summary>
        public bool tiles;
        /// <summary>板の窓 (2026-12-07・店・休憩・設定・宝箱): 戦闘の HUD と同じ板 (<see cref="KitPix.PlateB"/>) で描く。 枠は盤・ボタンは板 (主役は金の帯で 1 つ)・
        /// 選んだ行は金の帯の板・升目は棚板と値札・スライダーは細い溝で増減は選んだ行に付く。</summary>
        public bool plate;
        /// <summary>枠なしの全画面 (480×270・宝箱と休憩)。 窓は下から入らず、 その場に出る。</summary>
        public bool bare;
        /// <summary>窓を開く際の `ui_open` ピッチ（既定 1.0・ヴェスカ確認や持ち物で微妙に音程を分ける・#156/#160）。</summary>
        public float openPitch = 1f;
        /// <summary>デバッグ: BOT の選ぶ候補の強調 (<see cref="GameLoop.GameHooks.AdviseChoice"/>)。 adviceLabel が空でなければ、 行 advice (0 以上) か、
        /// ボタン adviceBtn (action の名前・「見送る」など) を枠と札で示す。 選ぶ操作は変えない。</summary>
        public string adviceLabel, adviceBtn; public int advice = -1;
        /// <summary>板の窓の上の縁に掛かる行き先の札 (題の代わり)。 押すと onAction(topTabActs[i], 選んでいる行)。 topTab = 今いる札。</summary>
        public string[] topTabs, topTabActs; public int topTab;
        public List<HeadSeg> head = new List<HeadSeg>();
        /// <summary>カードの窓 (1 枚) を宝箱の演出で出す: 箱が落ちる → タメ → 開く → 札が箱から上がってめくれる。 chestGold = 箱の右に出す字 (「+12G」・null は出さない)。</summary>
        public bool chest; public string chestGold;
        /// <summary>板の窓のヘッダ下に添える小型ポートレート (Resources/Game2D/EnemyArt/&lt;name&gt;.png.bytes) とクロップ矩形・1 行台詞。</summary>
        public string portrait, portraitSpeaker, portraitLine;
        public RectInt portraitCrop;
        /// <summary>同一項目への左クリック 2 連打 (0.35 秒以内・!disabled &amp;&amp; !soldOut) で呼ぶ action 名。 商店の購入タブのみ設定し、 他画面では null。</summary>
        public string doubleClickAction;
        /// <summary>行クリック時に呼ぶ action 名 (〈門〉のチェック切替など)。 null = 選択のみ。</summary>
        public string rowClickAction;
        /// <summary>左上に共通の持ち物バッグアイコン (22×22) を表示し、押下または I キーで閲覧専用の持ち物を開く。</summary>
        public bool showBag;
        /// <summary>バッグアイコンの画面 Y 座標 (既定 9 = 戦闘・提示画面の上段左、ヘッダ直下に出す画面は 28〜32)。</summary>
        public int bagY = 9;
        /// <summary>バッグアイコン押下または I キー時のコールバック。</summary>
        public System.Action onBag;
        /// <summary>左上に共通のステータス冒険者アイコン (22×22) を表示し、押下または C キーで見開き本ステータスを開く。</summary>
        public bool showStatus;
        /// <summary>true ならステータスアイコンを鞄の右横 (〈門〉用)、false なら鞄の直下に配置する。</summary>
        public bool statusBesideBag;
        /// <summary>ステータスアイコン押下または C キー時のコールバック。</summary>
        public System.Action onStatus;
    }

    /// <summary>
    /// 仮置きの画面 (ショップ・イベント・報酬・休憩・秘宝・整備パネル・エンディング・設定・所持品・敵の詳細・脱出の確認 ほか) を、 画面の中央に出す窓 (2026-10-24)。
    /// 枠・ボタンは Game2DKit の絵 (PixelLab の仮の絵)、 文字は 3×5 のドット字 (英数字だけ)。 中身は <see cref="Game2DScreens"/> が持つ見本の値で、 ゲームの状態にはつないでいない。
    /// 窓はばねで下から入る (行き過ぎは 3 dot 以内)。 操作: 行・タブ・ボタンをクリック / Esc で閉じる。
    /// 試験用のキー (エディタ・開発ビルド): F1 ショップ / F2 イベント / F3 報酬 / F4 休憩 / F5 秘宝 / F6 整備パネル / F7 エンディング / F10 設定 / F11 所持品 /
    /// Shift+F1 補給拠点 / Shift+F2 〈門〉 / Shift+F3 脱出の確認 / Shift+F4 敵の詳細。
    /// </summary>
    public partial class Game2DModal : MonoBehaviour
    {
        public Game2DScreen screen;
        [SerializeField] private RectTransform _rt;
        private RawImage _img; private Texture2D _tex; private ScreenDef _def; private KitPix _lastPix, _ovBuf, _glintBuf;
        private static KitPix Reuse(ref KitPix buf, int w, int h) { if (buf == null || buf.w != w || buf.h != h) buf = new KitPix(w, h); else buf.Clear(); return buf; }
        private Game2DSpring _sp; private bool _open; private int _sel, _hoverRow = -1, _hoverTab = -1, _hoverBtn = -1; private string _toast = ""; private float _toastT;
        private readonly List<RectInt> _rowR = new List<RectInt>(), _tabR = new List<RectInt>(), _btnR = new List<RectInt>(), _barR = new List<RectInt>();
        private readonly List<TermText.Hit> _termR = new List<TermText.Hit>();   // 詳細の説明文の中の用語 (2026-11-27)
        private string _termHover; private RectInt _termHoverAt;
        private int _dragRow = -1;
        /// <summary>升目の窓 (<see cref="ScreenDef.tiles"/>) のアイコンの位置と、 指しているアイコン (-1 = なし)。 指したアイコンの品の説明を吹き出しで出す。</summary>
        private readonly List<RectInt> _iconR = new List<RectInt>();
        private int _hoverIcon = -1;
        private readonly List<RectInt> _topR = new List<RectInt>(); private int _hoverTop = -1;
        private readonly List<RectInt> _headR = new List<RectInt>(); private readonly List<string> _headTip = new List<string>(); private int _hoverHead = -1;
        private readonly RectInt[] _stepR = new RectInt[2];      // 選んだスライダーの行の [−] [+]
        private int _hoverStep = -1;
        private RectInt _bagR;
        private bool _hoverBag;
        private RectInt _statusR;
        private bool _hoverStatus;
        private RectInt _descToggleR;
        private bool _hoverDescToggle;

        internal static string ActiveModalDesc(ModalItem it)
            => it == null ? null : (ItemCardInfo.SimpleDescMode && !string.IsNullOrEmpty(it.simpleDesc) ? it.simpleDesc : it.desc);

        private static bool IsCanvasCeremonyBlocking(IModalCanvas cv)
        {
            if (cv is Game2DRestView rv) return rv.CeremonyActive;
            if (cv is TerminalDeckView dv) return dv.CeremonyActive;
            if (cv is Game2DShopView sv) return sv.RefillFx != null && sv.RefillFx.Active;
            return false;
        }

        private static bool HasAnySimpleDesc(ScreenDef d)
        {
            if (d == null) return false;
            var items = d.Items;
            for (int i = 0; i < items.Count; i++)
                if (items[i] != null && (!string.IsNullOrEmpty(items[i].simpleDesc) || KeywordGlossary.HasSimpleSkillIn(items[i].desc))) return true;
            return false;
        }

        internal static void DrawDescTogglePill(KitPix p, int x, int y, bool hovered, out RectInt rect)
        {
            const int Half = 25, H = 13;
            int w = Half * 2 + 1;
            rect = new RectInt(x, y, w, H);
            bool simple = ItemCardInfo.SimpleDescMode;
            p.Rect(x, y, w, H, new Color32(22, 16, 14, 255));
            var rim = hovered ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid;
            p.Rect(x, y, w, 1, rim); p.Rect(x, y + H - 1, w, 1, rim);
            p.Rect(x, y, 1, H, rim); p.Rect(x + w - 1, y, 1, H, rim);
            var onBg = new Color32(92, 60, 38, 255);
            if (simple) p.Rect(x + 1, y + 1, Half - 1, H - 2, onBg);
            else p.Rect(x + Half + 1, y + 1, Half - 1, H - 2, onBg);
            p.Rect(x + Half, y + 1, 1, H - 2, Game2DKit.K5bGoldMid);
            Game2DJpFont.Draw(p, "簡易", x + (Half - Game2DJpFont.Width("簡易")) / 2, y, simple ? Game2DKit.Ivory : Game2DKit.Dim);
            Game2DJpFont.Draw(p, "詳細", x + Half + 1 + (Half - Game2DJpFont.Width("詳細")) / 2, y, !simple ? Game2DKit.Ivory : Game2DKit.Dim);
        }

        // ── 商店ダブルクリック購入フック・軽量確認オーバーレイ ──
        private const float DoubleClickSec = 0.35f;
        private const float ConfirmGuardSec = 0.15f;
        private int _lastClickRow = -1;
        private float _lastClickTime = -10f;
        private sealed class ConfirmOverlay
        {
            public string title, body, checkLabel, confirmLabel, confirmValue, cancelLabel;
            public bool isChecked;
            public float openedAt;
            public System.Action<bool> onConfirm;
            public System.Action onCancel;
        }
        private ConfirmOverlay _confirm;
        private RectInt _confirmCheckR, _confirmOkR, _confirmCancelR;
        private int _confirmHover = -1;      // 0 = チェック, 1 = 確定, 2 = やめる

        /// <summary>ダブルクリックのタイマーと直前クリック対象をリセットする (購入直後・確認開閉・タブ切替・再構築での誤爆防止)。</summary>
        public void ResetDoubleClick() { _lastClickRow = -1; _lastClickTime = -10f; }

        /// <summary>開いている窓の上に軽量な確認オーバーレイ窓 (plate=true) を重ねる。</summary>
        public void OpenConfirm(string title, string body, string checkLabel, string confirmLabel, string confirmValue, string cancelLabel,
            System.Action<bool> onConfirm, System.Action onCancel = null)
        {
            ResetDoubleClick();
            _confirm = new ConfirmOverlay
            {
                title = title, body = body, checkLabel = checkLabel,
                confirmLabel = confirmLabel, confirmValue = confirmValue, cancelLabel = cancelLabel,
                openedAt = Time.unscaledTime,
                onConfirm = onConfirm, onCancel = onCancel,
            };
            _confirmHover = -1;
            _dirty = true;
            Game2DSfx.Play("ui_open");
        }

        private void CloseConfirm(bool playCloseSfx)
        {
            _confirm = null;
            _confirmHover = -1;
            _confirmCheckR = _confirmOkR = _confirmCancelR = default;
            ResetDoubleClick();
            _dirty = true;
            if (playCloseSfx) Game2DSfx.Play("ui_close");
        }

        /// <summary>スライダーを押した・引いた時の目標の段 (onAction("slide", 行) の中で読む)。</summary>
        public static int SlideTarget { get; private set; }

        /// <summary>分離式ボタンで押された列 (onAction("seg", 行) の中で読む)。</summary>
        public static int SegTarget { get; private set; }
        private readonly List<RectInt[]> _segR = new List<RectInt[]>();
        private int _hoverSegRow = -1, _hoverSeg = -1;
        private bool _dirty; private int _px, _py;
        /// <summary>伝説の枠を描いている間だけ 8 コマ/秒で描き直す (光を回すため)。 <see cref="_glintTick"/> が光の位置。</summary>
        private bool _glintOn; private int _glintTick;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private ScreenDef _warnedClip;
#endif

        /// <summary>窓が出ている (閉じる途中も含む) か、 手引きの板 (<see cref="Game2DTutorial"/>) が出ている間 true。 後ろの画面 (地図・戦闘・帯) はこれを見て手を止める。</summary>
        /// <remarks>イベントの画面 (<see cref="Game2DEventScreen"/>・2026-11-16〜 液晶の中身として描く) を出している間も true (窓で出していた時と同じく後ろを止める)。
        /// ギャラリーの画面 (<see cref="Game2DGalleryScreen"/>・2026-11-17) を出している間と閉じたフレームも true (Esc で入口 → タイトルへ戻った同じ Esc で設定の窓を開かない)。</remarks>
        public static bool Active { get => _active || Game2DTutorial.Blocking || Game2DEventScreen.Showing || Game2DGalleryScreen.Blocking || Game2DTicketSelectScreen.Blocking || Game2DResumeScreen.Blocking; private set => _active = value; }
        private static bool _active;
        private static Game2DModal _inst;
        /// <summary>現在表示中のモーダルインスタンス (無ければ null)。</summary>
        public static Game2DModal ActiveInstance => _inst != null && _inst._open ? _inst : null;
        /// <summary>現在モーダル内に表示中の IModalCanvas (無ければ null)。</summary>
        public static IModalCanvas ActiveCanvas => _inst != null && _inst._open && _inst._def != null ? _inst._def.canvas : null;
        /// <summary>現在モーダルの左上座標 (480×270 格子 dot)。</summary>
        public static Vector2Int ActiveWindowOrigin => _inst != null && _inst._open ? new Vector2Int(_inst._px, _inst._py) : Vector2Int.zero;
        private static readonly HashSet<object> _screenBlockOwners = new HashSet<object>();
        private int _closeFrame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _active = false;
            _inst = null;
            _screenBlockOwners.Clear();
            _haloCache.Clear();
            _portraitCache.Clear();
            GameLoop.GameManager.InputBlockedByScreen = false;
        }

        private static readonly Dictionary<string, KitSrc> _portraitCache = new Dictionary<string, KitSrc>();

        /// <summary>Resources/Game2D/EnemyArt/&lt;name&gt;.png.bytes を読みキャッシュする (無ければ null)。</summary>
        internal static KitSrc LoadEnemyPortrait(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_portraitCache.TryGetValue(name, out var cached)) return cached;
            KitSrc s = null;
            var ta = Resources.Load<TextAsset>("Game2D/EnemyArt/" + name + ".png");
            if (ta != null)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                if (t.LoadImage(ta.bytes) && t.width > 0 && t.height > 0) s = KitSrc.From(t);
                if (Application.isPlaying) Destroy(t); else DestroyImmediate(t);
                Resources.UnloadAsset(ta);
            }
            _portraitCache[name] = s;
            return s;
        }

        /// <summary>ヘッダ下の行商人ポートレート (24×24) と 1 行台詞帯を描く (高さ 24 dot)。</summary>
        private static void DrawPortraitStrip(KitPix p, ScreenDef d, int x0, int y, int iw)
        {
            const int BoxS = 24;
            p.SubPane(x0, y, BoxS, BoxS, Game2DKit.Dark, Game2DKit.K5bGoldMid);
            var src = LoadEnemyPortrait(d.portrait);
            if (src != null)
            {
                int cw = d.portraitCrop.width > 0 ? d.portraitCrop.width : src.w;
                int ch = d.portraitCrop.height > 0 ? d.portraitCrop.height : src.h;
                int cx0 = Mathf.Clamp(d.portraitCrop.x, 0, Mathf.Max(0, src.w - 1));
                int cy0 = Mathf.Clamp(d.portraitCrop.y, 0, Mathf.Max(0, src.h - 1));
                int inner = BoxS - 4;
                for (int j = 0; j < inner; j++)
                {
                    int sy = Mathf.Clamp(cy0 + j * ch / inner, 0, src.h - 1);
                    for (int i = 0; i < inner; i++)
                    {
                        int sx = Mathf.Clamp(cx0 + i * cw / inner, 0, src.w - 1);
                        var c = src.px[sy * src.w + sx];
                        if (c.a >= 128) p.Set(x0 + 2 + i, y + 2 + j, new Color32(c.r, c.g, c.b, 255));
                    }
                }
            }
            int bx = x0 + BoxS + 4, bw = iw - BoxS - 4, bh = 20, by = y + (BoxS - bh) / 2;
            p.SubPane(bx, by, bw, bh, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
            int tx = bx + 6, ty = by + TextDy(bh);
            if (!string.IsNullOrEmpty(d.portraitSpeaker))
            {
                tx += Game2DJpFont.Draw(p, d.portraitSpeaker, tx, ty, Game2DKit.Dim) + 6;
            }
            if (!string.IsNullOrEmpty(d.portraitLine))
            {
                int maxW = Mathf.Max(16, bx + bw - 6 - tx);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(d.portraitLine, maxW), tx, ty, Game2DKit.Ivory);
            }
        }

        /// <summary>GameManager のキー入力 (<see cref="GameLoop.GameManager.InputBlockedByScreen"/>) をオーナー集合でロックする（複数画面の開閉競合を防止）。</summary>
        internal static void LockScreenInput(object owner)
        {
            if (owner != null) _screenBlockOwners.Add(owner);
            GameLoop.GameManager.InputBlockedByScreen = _screenBlockOwners.Count > 0;
        }

        /// <summary>指定オーナーのキー入力ロックを解除する。 他オーナーが残っている間は遮断を維持する。</summary>
        internal static void UnlockScreenInput(object owner)
        {
            if (owner != null && _screenBlockOwners.Remove(owner))
                GameLoop.GameManager.InputBlockedByScreen = _screenBlockOwners.Count > 0;
        }

        /// <summary>窓だけが出ているか (手引きの板を数えない・手引きが「窓が出ていない時」を見分けるのに使う)。</summary>
        public static bool WindowActive => _active;
        private const int Inset = 16, RowH = 22, Gap = 2, FrameB = 12;

        /// <summary>窓の高さ (def.h が 0 の時): 題・注意書き・タブ・行 (一番多いタブに合わせる)・詳細・足元・ボタンが収まる高さ。</summary>
        public static int AutoHeight(ScreenDef d)
        {
            if (d.jp) return AutoHeightJp(d);
            int y = Inset + 28 + 4; if (!string.IsNullOrEmpty(d.note)) y += 15; if (d.tabs != null && d.tabs.Length > 0) y += 18;
            int rows = 1; foreach (var t in d.tabItems) rows = Mathf.Max(rows, (t.Count + Mathf.Max(1, d.cols) - 1) / Mathf.Max(1, d.cols));
            if (d.tabItems.Count == 0) rows = 0;
            return Mathf.Min(266, y + rows * (RowH + Gap) + 4 + 28 + 12 + 22 + Inset + 4);
        }
        public bool IsOpen => _open;
        /// <summary>いま出している中身 (どの画面が窓を使っているかを見分ける・2026-11-11)。</summary>
        public ScreenDef Current => _def;
        /// <summary>選んでいる行 (キーで値を動かす画面が読む・2026-11-11)。</summary>
        public int Selected => _sel;

        /// <summary>見た目を作る (builder から 1 度呼ぶ)。 親は 480×270 の格子の枠。</summary>
        public void Build()
        {
            var go = new GameObject("modal", typeof(RectTransform)); go.layer = 5;
            _rt = (RectTransform)go.transform; _rt.SetParent(transform, false);
            _rt.anchorMin = _rt.anchorMax = _rt.pivot = new Vector2(0, 1); _rt.sizeDelta = new Vector2(1, 1);
            var ri = go.AddComponent<RawImage>(); ri.raycastTarget = false; ri.enabled = false;
        }

        private void Awake() { _inst = this; }
        private void OnEnable() { _inst = this; }
        private void OnDisable() { _open = false; Active = false; _confirm = null; ResetDoubleClick(); UnlockScreenInput(this); }
        private void OnDestroy() { if (_inst == this) _inst = null; if (_tex != null) Destroy(_tex); _open = false; Active = false; _confirm = null; ResetDoubleClick(); UnlockScreenInput(this); }

        private void ClearHitRects(bool keepSliderDrag)
        {
            _rowR.Clear(); _tabR.Clear(); _btnR.Clear(); _barR.Clear(); _segR.Clear(); _iconR.Clear(); _topR.Clear(); _headR.Clear(); _headTip.Clear(); _termR.Clear();
            _stepR[0] = _stepR[1] = default;
            _hoverRow = _hoverTab = _hoverBtn = _hoverIcon = _hoverTop = _hoverHead = _hoverSegRow = _hoverSeg = _hoverStep = -1;
            _termHover = null;
            if (!keepSliderDrag || _def == null || !_def.sliders || _dragRow < 0 || _dragRow >= _def.Items.Count) _dragRow = -1;
        }

        /// <summary>宝箱を除く提示カード画面 (秘宝・カード報酬・賽交換) か。 全画面透過スクリム (480×270・bare) で描く。</summary>
        private static bool IsOfferCards(ScreenDef d) => d != null && d.jp && d.cards && !d.chest;

        private static void NormalizeCardScreen(ScreenDef def)
        {
            if (IsOfferCards(def))
            {
                def.w = Game2DLayout.Width;
                def.h = Game2DLayout.Height;
                def.bare = true;
            }
        }

        public void Open(ScreenDef def)
        {
            if (def == null || _rt == null) return;
            NormalizeCardScreen(def);
            if (def.h <= 0) def.h = AutoHeight(def);
            _def = def; _confirm = null; _confirmHover = -1; ResetDoubleClick(); ClearHitRects(false); _sel = Mathf.Clamp(def.sel0, 0, Mathf.Max(0, def.Items.Count - 1)); _toast = ""; _open = true; _closeFrame = -1; Active = true; _dirty = true;
            LockScreenInput(this);
            if (_img == null) _img = _rt.GetComponent<RawImage>();
            _tex = Resize(_tex, def.w * TexK(def), def.h * TexK(def)); _img.texture = _tex; _img.enabled = true; _rt.sizeDelta = new Vector2(def.w, def.h);
            CardAnimStart(def, true);
            _px = (Game2DLayout.Width - def.w) / 2; _py = (Game2DLayout.Height - def.h) / 2;
            if (def.bare)
            {
                _sp.Set(1f);
                _rt.anchoredPosition = new Vector2(_px, -_py);
                Redraw();
                _dirty = false;
            }
            else { _sp.Set(0); _sp.Go(1f, 0f); }
            Game2DSfx.Play("ui_open", 1f, def.openPitch > 0f ? def.openPitch : 1f);
        }

        /// <summary>滑らせずに、 その場で消す (全画面の板ごと下がって見えるのを避ける時)。</summary>
        public void CloseNow() { if (_open) _closeFrame = Time.frameCount; _open = false; _confirm = null; ResetDoubleClick(); _sp.Set(0f); }
        public void Close() { if (_open) { Game2DSfx.Play("ui_close"); _closeFrame = Time.frameCount; } _open = false; _confirm = null; ResetDoubleClick(); if (_def != null && _def.bare) _sp.Set(0f); else _sp.Go(0f, 0f); }      // 全画面の板は入りと同じく滑らせない (背景ごと下がって見える)

        public void Open(string id) => Open(Game2DScreens.Make(id));

        /// <summary>開いている窓の中身だけを差し替える (入りの動きをやり直さない・選んでいる行は範囲内なら残す)。 開いていなければ開く。</summary>
        public void Replace(ScreenDef def)
        {
            NormalizeCardScreen(def);
            if (!_open || _def == null || def == null || def.w != _def.w) { Open(def); return; }
            if (def.h <= 0) def.h = AutoHeight(def);
            int keepSel = _sel; string keepToast = _toast; float keepT = _toastT;
            _def = def; _confirm = null; _confirmHover = -1; ResetDoubleClick(); ClearHitRects(true); _tex = Resize(_tex, def.w * TexK(def), def.h * TexK(def)); _img.texture = _tex; _rt.sizeDelta = new Vector2(def.w, def.h);
            CardAnimStart(def, false);
            _px = (Game2DLayout.Width - def.w) / 2; _py = (Game2DLayout.Height - def.h) / 2;
            _sel = Mathf.Clamp(keepSel, 0, Mathf.Max(0, def.Items.Count - 1)); _toast = keepToast; _toastT = keepT; _dirty = true;
        }

        /// <summary>足元に一言出す (買えない・足りない など)。</summary>
        public void ShowToast(string s) => Toast(s);

        /// <summary>できない操作の一言 (買えない・足りない・使えない など・#324): 失敗の音 (<see cref="Game2DSfx.Error"/>) を鳴らして足元に出す。
        /// 失敗はこれで出す (音を呼び出し側でばらばらに鳴らさない)。 案内・成功の一言は <see cref="ShowToast"/>。</summary>
        public void ShowError(string s) { Game2DSfx.Error(); Toast(s); }

        private static Texture2D Resize(Texture2D t, int w, int h)
        {
            if (t != null && t.width == w && t.height == h) return t;
            if (t != null) Destroy(t);
            return new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DModal" };
        }

        private void Update()
        {
            if (_rt == null) return;
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime); _sp.Step(dt);
            if (_toastT > 0) { _toastT -= dt; if (_toastT <= 0) { _toast = ""; _dirty = true; } }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            DebugKeys();
#endif
            if (_def != null && _img != null)
            {
                bool visible = _open || !_sp.Settled || _sp.x > 0.002f;
                _img.enabled = visible;
                if (!visible)
                {
                    Active = false;
                    if (Time.frameCount > _closeFrame) UnlockScreenInput(this);
                }
                else
                {
                    BuyFxStep(); SellFxStep();
                    bool animPress = CardAnimStep();      // 提示の動きの間の押下は、 動きの早送りに使う (窓の操作へ回さない)
                    if (_dirty) { Redraw(); _dirty = false; }      // Open/Replace 後の最新ヒット矩形を確定してからポインタ判定する
                    if (_open && _sp.x > 0.5f && !Game2DTutorial.Blocking && !animPress)
                    {
                        bool hadConfirm = _confirm != null;
                        bool ceremonyLock = IsCanvasCeremonyBlocking(_def.canvas);
                        if (hadConfirm) HandleConfirmKeys();
                        else if (!ceremonyLock && _def.showBag && _def.onBag != null && Input.GetKeyDown(KeyCode.I))
                        {
                            Game2DSfx.Play("ui_click");
                            _def.onBag();
                            return;
                        }
                        else if (!ceremonyLock && _def.showStatus && _def.onStatus != null && Input.GetKeyDown(KeyCode.C))
                        {
                            Game2DSfx.Play("ui_click");
                            _def.onStatus();
                            return;
                        }
                        else if (_def.canvas == null && _def.tabs == null && _def.topTabs == null && HasAnySimpleDesc(_def) && Input.GetKeyDown(KeyCode.Tab))
                        {
                            ItemCardInfo.ToggleSimpleDescMode();
                            Game2DSfx.Play("ui_click");
                            _dirty = true;
                        }
                        if (!hadConfirm || _confirm != null) HandlePointer();
                    }      // 手引きの板が上にある間は押させない
                    var cv = _def?.canvas;
                    if (cv != null && _confirm == null && _open && _sp.x > 0.5f && !Game2DTutorial.Blocking && cv.Keys() && _def != null && _def.canvas == cv) _dirty = true;
                    if (_glintOn) { float fps = IsOfferCards(_def) ? 12f : 8f; int g = (int)(Time.unscaledTime * fps); if (g != _glintTick) { _glintTick = g; _dirty = true; } }
                    if (_dirty) { Redraw(); _dirty = false; }
                    _rt.anchoredPosition = new Vector2(_px, -(_py + Mathf.Round((1f - _sp.Value(60f)) * 60f)));
                }
            }
            else if (Time.frameCount > _closeFrame)
            {
                UnlockScreenInput(this);
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private void DebugKeys()
        {
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            string id = null;
            if (!shift)
            {
                if (Input.GetKeyDown(KeyCode.F1)) id = "shop"; else if (Input.GetKeyDown(KeyCode.F2)) id = "event"; else if (Input.GetKeyDown(KeyCode.F3)) id = "reward";
                else if (Input.GetKeyDown(KeyCode.F4)) id = "rest"; else if (Input.GetKeyDown(KeyCode.F5)) id = "treasure"; else if (Input.GetKeyDown(KeyCode.F6)) id = "meta";
                else if (Input.GetKeyDown(KeyCode.F7)) id = "ending"; else if (Input.GetKeyDown(KeyCode.F10)) id = "settings"; else if (Input.GetKeyDown(KeyCode.F11)) id = "inventory";
            }
            else
            {
                if (Input.GetKeyDown(KeyCode.F1)) id = "depot"; else if (Input.GetKeyDown(KeyCode.F2)) id = "gate"; else if (Input.GetKeyDown(KeyCode.F3)) id = "exit"; else if (Input.GetKeyDown(KeyCode.F4)) id = "enemy";
            }
            if (id != null && (_def == null || _def.onAction == null || !_open)) Open(id);
            if (_open && _def != null && _def.onAction == null && Input.GetKeyDown(KeyCode.Escape)) Close();
        }
#endif

        // ── 入力 ──

        private bool Hit(Vector2 d, RectInt r) => r.width > 0 && r.height > 0 && d.x >= _px + r.x && d.x < _px + r.x + r.width && d.y >= _py + r.y && d.y < _py + r.y + r.height;

        private void HandleConfirmKeys()
        {
            if (_confirm == null) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                var cb = _confirm.onCancel;
                CloseConfirm(true);
                cb?.Invoke();
                return;
            }
            if (Time.unscaledTime - _confirm.openedAt < ConfirmGuardSec) return;
            if (Input.GetKeyDown(KeyCode.Space) && !string.IsNullOrEmpty(_confirm.checkLabel))
            {
                GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                _confirm.isChecked = !_confirm.isChecked;
                Game2DSfx.Play("ui_click");
                _dirty = true;
                return;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                var cb = _confirm.onConfirm; bool chk = _confirm.isChecked;
                CloseConfirm(false);
                Game2DSfx.Play("ui_confirm");
                cb?.Invoke(chk);
            }
        }

        private void HandleConfirmPointer(Vector2 d, bool inside)
        {
            int hv = -1;
            if (inside)
            {
                if (Hit(d, _confirmOkR)) hv = 1;
                else if (Hit(d, _confirmCancelR)) hv = 2;
                else if (_confirmCheckR.width > 0 && Hit(d, _confirmCheckR)) hv = 0;
            }
            if (hv != _confirmHover)
            {
                if (hv >= 0) Game2DSfx.Play("ui_hover", 0.7f);
                _confirmHover = hv; _dirty = true;
            }
            if (!inside || !Input.GetMouseButtonDown(0)) return;
            // 開口直後 0.15s ガード: Slot 8 (Dice) 等と [決定] の座標重複による 3 連打貫通を防止
            if (_confirm != null && Time.unscaledTime - _confirm.openedAt < ConfirmGuardSec) return;
            if (hv == 0)
            {
                _confirm.isChecked = !_confirm.isChecked;
                Game2DSfx.Play("ui_click");
                _dirty = true;
            }
            else if (hv == 1)
            {
                var cb = _confirm.onConfirm; bool chk = _confirm.isChecked;
                CloseConfirm(false);
                Game2DSfx.Play("ui_confirm");
                cb?.Invoke(chk);
            }
            else if (hv == 2)
            {
                var cb = _confirm.onCancel;
                CloseConfirm(true);
                cb?.Invoke();
            }
        }

        private void HandlePointer()
        {
            if (_confirm != null)
            {
                Vector2 cd = default;
                bool ok = screen != null && Game2DPointer.TryDot(screen, out cd);
                HandleConfirmPointer(cd, ok);
                return;
            }
            if (screen == null || !Game2DPointer.TryDot(screen, out var d)) { SetHover(-1, -1, -1); if (_hoverBag) { _hoverBag = false; _dirty = true; } if (_hoverStatus) { _hoverStatus = false; _dirty = true; } if (_hoverDescToggle) { _hoverDescToggle = false; _dirty = true; } if (_hoverIcon >= 0) { _hoverIcon = -1; _dirty = true; } if (_hoverHead >= 0) { _hoverHead = -1; _dirty = true; } if (_hoverStep >= 0) { _hoverStep = -1; _dirty = true; } if (_termHover != null) { _termHover = null; _dirty = true; } if (_def.canvas != null && _def.canvas.Pointer(default, false, false)) _dirty = true; return; }
            if (IsCanvasCeremonyBlocking(_def.canvas))
            {
                if (_hoverBag || _hoverStatus) { _hoverBag = _hoverStatus = false; _dirty = true; }
                bool clickCer = Input.GetMouseButtonDown(0);
                if (_def.canvas.Pointer(new Vector2(d.x - _px, d.y - _py), true, clickCer)) _dirty = true;
                return;
            }
            bool hBag = _bagR.width > 0 && Hit(d, _bagR);
            if (hBag != _hoverBag)
            {
                if (hBag) Game2DSfx.Play("ui_hover", 0.7f);
                _hoverBag = hBag; _dirty = true;
            }
            if (hBag && Input.GetMouseButtonDown(0) && _def.onBag != null)
            {
                Game2DSfx.Play("ui_click");
                _def.onBag();
                return;
            }
            bool hSt = _statusR.width > 0 && Hit(d, _statusR);
            if (hSt != _hoverStatus)
            {
                if (hSt) Game2DSfx.Play("ui_hover", 0.7f);
                _hoverStatus = hSt; _dirty = true;
            }
            if (hSt && Input.GetMouseButtonDown(0) && _def.onStatus != null)
            {
                Game2DSfx.Play("ui_click");
                _def.onStatus();
                return;
            }
            bool hDt = _descToggleR.width > 0 && Hit(d, _descToggleR);
            if (hDt != _hoverDescToggle)
            {
                if (hDt) Game2DSfx.Play("ui_hover", 0.6f);
                _hoverDescToggle = hDt; _dirty = true;
            }
            if (hDt && Input.GetMouseButtonDown(0))
            {
                ItemCardInfo.ToggleSimpleDescMode();
                Game2DSfx.Play("ui_click");
                _dirty = true;
                return;
            }
            int hr = -1, ht = -1, hb = -1;
            if (!_cardAnim) for (int i = 0; i < _rowR.Count; i++) if (Hit(d, _rowR[i])) { hr = i; break; }
            for (int i = 0; i < _tabR.Count; i++) if (Hit(d, _tabR[i])) { ht = i; break; }
            for (int i = 0; i < _btnR.Count; i++) if (Hit(d, _btnR[i])) { hb = i; break; }
            SetHover(hr, ht, hb);
            int hi = -1; for (int i = 0; i < _iconR.Count; i++) if (Hit(d, _iconR[i])) { hi = i; break; }
            if (hi != _hoverIcon) { _hoverIcon = hi; _dirty = true; }
            int hh = -1; for (int i = 0; i < _headR.Count; i++) if (Hit(d, _headR[i])) { hh = i; break; }
            if (hh != _hoverHead) { _hoverHead = hh; _dirty = true; }
            string tm = TermText.At(_termR, Mathf.FloorToInt(d.x - _px), Mathf.FloorToInt(d.y - _py), out var ta);
            if (tm != _termHover) { _termHover = tm; _termHoverAt = ta; _dirty = true; }
            if (_termHover != null)
            {
                bool allowLeftTerm = _def != null && !_def.cards && hr < 0 && hb < 0 && ht < 0;
                if (TermText.TryOpenTopicOnInput(_termHover, allowLeftTerm))
                    return;
            }
            if (_def.canvas != null)
            {
                var cv = _def.canvas;
                bool click = Input.GetMouseButtonDown(0) && hb < 0;
                if (cv.Pointer(new Vector2(d.x - _px, d.y - _py), true, click)) _dirty = true;
                if (click || _def == null || _def.canvas != cv) return;      // 押したのは中身 (か、 中身が窓を替えた)
            }
            int htop = -1; for (int i = 0; i < _topR.Count; i++) if (Hit(d, _topR[i])) { htop = i; break; }
            if (htop != _hoverTop) { _hoverTop = htop; _dirty = true; }
            int hstep = -1; for (int k = 0; k < 2; k++) if (_stepR[k].width > 0 && Hit(d, _stepR[k])) { hstep = k; break; }
            if (hstep != _hoverStep) { if (hstep >= 0) Game2DSfx.Play("ui_hover", 0.7f); _hoverStep = hstep; _dirty = true; }
            if (Input.GetMouseButtonDown(0) && _def.onAction != null)
            {
                if (htop >= 0) { ResetDoubleClick(); if (htop != _def.topTab && _def.topTabActs != null && htop < _def.topTabActs.Length) { Game2DSfx.Play("ui_tab"); _def.onAction(_def.topTabActs[htop], _sel); } return; }
                for (int k = 0; k < 2; k++) if (_stepR[k].width > 0 && Hit(d, _stepR[k])) { ResetDoubleClick(); _def.onAction(k == 0 ? "dec" : "inc", _sel); return; }
            }
            if (Seg(d)) return;
            if (Slide(d)) return;
            if (!Input.GetMouseButtonDown(0)) return;
            if (hb >= 0) { ResetDoubleClick(); if (_def.buttons != null && hb < _def.buttons.Count) Press(_def.buttons[hb]); }
            else if (ht >= 0 && _def.tabs != null && ht < _def.tabs.Length && ht != _def.tab) { ResetDoubleClick(); _def.tab = ht; _sel = 0; _hoverStep = -1; _dirty = true; Game2DSfx.Play("ui_tab"); }
            else if (hr >= 0 && hr < _def.Items.Count)
            {
                var clickedItem = _def.Items[hr];
                float now = Time.unscaledTime;
                bool canDbl = !string.IsNullOrEmpty(_def.doubleClickAction)
                              && _def.onAction != null
                              && !clickedItem.disabled && !clickedItem.soldOut
                              && hr == _lastClickRow
                              && (now - _lastClickTime) <= DoubleClickSec;
                if (_sel != hr) { _sel = hr; _hoverStep = -1; _dirty = true; }
                if (canDbl)
                {
                    ResetDoubleClick();
                    _def.onAction(_def.doubleClickAction, hr);
                }
                else
                {
                    _lastClickRow = hr;
                    _lastClickTime = now;
                    Game2DSfx.Play("ui_click");
                    if (!string.IsNullOrEmpty(_def.rowClickAction) && _def.onAction != null)
                        _def.onAction(_def.rowClickAction, hr);
                }
            }
            else ResetDoubleClick();
        }

        /// <summary>分離式ボタン: ホバーを追い、 押したら onAction("seg", 行)。 押した時は true。</summary>
        private bool Seg(Vector2 d)
        {
            if (_def == null || !_def.segments) return false;
            int hr = -1, hs = -1;
            for (int i = 0; i < _segR.Count && hr < 0; i++)
            {
                var rs = _segR[i]; if (rs == null) continue;
                for (int k = 0; k < rs.Length; k++) if (rs[k].width > 0 && Hit(d, rs[k])) { hr = i; hs = k; break; }
            }
            if (hr != _hoverSegRow || hs != _hoverSeg) { _hoverSegRow = hr; _hoverSeg = hs; _dirty = true; }
            if (hr < 0 || hr >= _def.Items.Count || !Input.GetMouseButtonDown(0) || _def.onAction == null) return false;
            _sel = hr; _dirty = true; SegTarget = hs;
            _def.onAction("seg", hr);
            return true;
        }

        /// <summary>スライダー: バーの上で押したら、 離すまでその行の段を指の位置へ合わせる。 扱ったら true。</summary>
        private bool Slide(Vector2 d)
        {
            if (_def == null || !_def.sliders || _def.onAction == null || !Input.GetMouseButton(0)) { _dragRow = -1; return false; }
            if (Input.GetMouseButtonDown(0))
            {
                _dragRow = -1;
                for (int i = 0; i < _barR.Count; i++) { var b = _barR[i]; if (b.width > 0 && Hit(d, new RectInt(b.x - 6, b.y - 4, b.width + 12, b.height + 8))) { _dragRow = i; break; } }
                if (_dragRow < 0) return false;
                if (_sel != _dragRow) { _sel = _dragRow; _dirty = true; Game2DSfx.Play("ui_click"); }
            }
            if (_dragRow < 0) return false;
            if (_dragRow >= _barR.Count || _dragRow >= _def.Items.Count) return true;
            var it = _def.Items[_dragRow]; var r = _barR[_dragRow];
            if (it.max <= 0) return true;
            float fx = d.x - _px - r.x;
            int target = fx < 2 ? 0 : Mathf.Clamp(Mathf.FloorToInt(fx * it.max / r.width) + 1, 0, it.max);      // 左端より左 = 0 段
            if (target != it.count) { SlideTarget = target; _def.onAction("slide", _dragRow); }
            return true;
        }

        private void SetHover(int r, int t, int b) { if (r != _hoverRow || t != _hoverTab || b != _hoverBtn) { if (r >= 0 || t >= 0 || b >= 0) Game2DSfx.Play("ui_hover", 0.7f); _hoverRow = r; _hoverTab = t; _hoverBtn = b; _dirty = true; } }

        private void Toast(string s) { _toast = s; _toastT = 2.2f; _dirty = true; }

        private bool IsBtnDisabled(ModalBtn b)
        {
            if (b == null) return false;
            if (b.disabled) return true;
            if (!b.selValue || _def == null) return false;
            var items = _def.Items;
            if (items == null || items.Count == 0 || _sel < 0 || _sel >= items.Count) return true;
            return items[_sel].disabled || items[_sel].soldOut;
        }

        private void Press(ModalBtn b)
        {
            if (IsBtnDisabled(b)) return;
            if (b.action != "close") Game2DSfx.Play(b.primary ? "ui_confirm" : "ui_click");
            var items = _def.Items; var it = _sel >= 0 && _sel < items.Count ? items[_sel] : null;
            if (_def.onAction != null) { _def.onAction(b.action, _sel); return; }
            switch (b.action)
            {
                case "close": Close(); return;
                case "inc":
                    if (it != null && it.max > 0) { int total = 0; foreach (var x in items) total += x.count; if (it.count < it.max && (_def.budget <= 0 || total < _def.budget)) it.count++; else Toast(_def.budget > 0 && it.count < it.max ? "POINTS FULL" : "MAX"); _dirty = true; }
                    return;
                case "dec": if (it != null && it.max > 0 && it.count > 0) { it.count--; _dirty = true; } return;
                default: Toast("[" + b.label + "] " + (it != null ? it.name : "") + "  (PLACEHOLDER)"); return;
            }
        }

        // ── 絵 ──

        private void Redraw()
        {
            if (_def.jp) { RedrawJp(); return; }
            var d = _def; var p = Reuse(ref _lastPix, d.w, d.h);
            _rowR.Clear(); _tabR.Clear(); _btnR.Clear(); _barR.Clear(); _segR.Clear(); _iconR.Clear(); _topR.Clear(); _headR.Clear(); _headTip.Clear(); _termR.Clear(); _stepR[0] = _stepR[1] = default;
            p.NineSlice(Game2DKit.Frame, FrameB, Game2DKit.Well);
            int x0 = Inset, y = Inset, iw = d.w - 2 * Inset;
            // 題
            int tx0 = x0 + (d.icon != null ? 26 : 0);
            if (d.icon != null) p.AnyIcon(d.icon, x0, y - 3, 20, Game2DKit.Amber);
            p.Text(d.title, tx0, y, Game2DKit.Ink, 2);
            if (!string.IsNullOrEmpty(d.sub)) p.Text(d.sub, tx0, y + 13, Game2DKit.Dim);
            y += 28;
            p.Rect(x0, y, iw, 1, Game2DKit.Faint); y += 4;
            // 帯の注意書き
            if (!string.IsNullOrEmpty(d.note)) { if (Game2DKit.Banner != null) p.NineSlice(Game2DKit.Banner, 5, new Color32(0x3a, 0x22, 0x14, 255), x0, y, iw, 12); else p.Box(x0, y, iw, 12, new Color32(0x3a, 0x22, 0x14, 255), Game2DKit.Dark);
                p.Text(d.note, x0 + 4, y + 4, Game2DKit.Red); y += 15; }
            // タブ
            if (d.tabs != null && d.tabs.Length > 0)
            {
                int tx = x0;
                for (int i = 0; i < d.tabs.Length; i++)
                {
                    int tw = Game2DKit.TextWidth(d.tabs[i]) + 14; var r = new RectInt(tx, y, tw, 14); _tabR.Add(r);
                    bool on = i == d.tab, hv = i == _hoverTab;
                    if (Game2DKit.Tab != null) p.NineSlice(Game2DKit.Tab, 5, Game2DKit.Well, r.x, r.y, r.width, r.height); else p.Plate(r.x, r.y, r.width, r.height, on ? 1.5f : hv ? 1.25f : 0.8f);
                    if (on || hv) { var ol = on ? Game2DKit.Amber : Game2DKit.Ink; p.Rect(r.x, r.y + r.height - 1, r.width, 1, ol); }      // 選択・ホバーは下線 (絵は加工しない)
                    p.TextC(d.tabs[i], r, on ? Game2DKit.Ink : Game2DKit.Dim); tx += tw + 3;
                }
                y += 18;
            }
            // 下から順に: ボタン → 足元 → 詳細 の置き場を決める
            int btnY = d.h - Inset - 22, footY = btnY - 12, detailY = footY - 30, rowsBottom = detailY - 4;
            // 行
            var items = d.Items;
            int cols = Mathf.Max(1, d.cols), rw = (iw - (cols - 1) * 4) / cols, rows = Mathf.Max(1, (rowsBottom - y + Gap) / (RowH + Gap));
            for (int i = 0; i < items.Count && i < rows * cols; i++)
            {
                int cx = x0 + (i % cols) * (rw + 4), cy = y + (i / cols) * (RowH + Gap); var it = items[i]; var r = new RectInt(cx, cy, rw, RowH); _rowR.Add(r);
                bool sel = i == _sel, hv = i == _hoverRow;
                if (Game2DKit.Row != null) p.NineSlice(Game2DKit.Row, 6, Game2DKit.Well, r.x, r.y, r.width, r.height); else p.Plate(r.x, r.y, r.width, r.height, it.disabled ? 0.55f : sel ? 1.55f : hv ? 1.3f : 1f);
                if (hv && !sel) { p.Rect(r.x, r.y, r.width, 1, Game2DKit.Ink); }
                if (sel) { p.Rect(r.x, r.y, r.width, 1, Game2DKit.Amber); p.Rect(r.x, r.y + r.height - 1, r.width, 1, Game2DKit.Amber); p.Rect(r.x, r.y, 1, r.height, Game2DKit.Amber); p.Rect(r.x + r.width - 1, r.y, 1, r.height, Game2DKit.Amber); }
                int tx = r.x + 6;
                if (it.icon != null) { p.AnyIcon(it.icon, r.x + 4, r.y + 2, 18, it.disabled ? Game2DKit.Faint : (it.tone ?? Game2DKit.Ink)); tx = r.x + 26; }
                var nameCol = it.disabled ? Game2DKit.Faint : (it.tone ?? Game2DKit.Ink);
                p.Text(it.name ?? "", tx, r.y + 4, nameCol);
                if (!string.IsNullOrEmpty(it.desc)) p.Text(Clip(it.desc, (r.width - (tx - r.x) - 56) / 4), tx, r.y + 13, Game2DKit.Dim);
                string val = it.max > 0 ? it.count + "/" + it.max : it.value;
                if (!string.IsNullOrEmpty(val)) p.TextR(val, r.x + r.width - 6, r.y + 4, Game2DKit.Gold);
                if (!string.IsNullOrEmpty(it.tag)) p.TextR(it.tag, r.x + r.width - 6, r.y + 13, it.tagTone ?? Game2DKit.Dim);
            }
            // 詳細 (選んだ行の説明)
            p.Rect(x0, detailY - 3, iw, 1, Game2DKit.Faint);
            if (_sel >= 0 && _sel < items.Count && !string.IsNullOrEmpty(items[_sel].desc)) p.Wrap(items[_sel].desc, x0 + 2, detailY + 1, iw - 4, Game2DKit.Ink);
            // ボタン
            int bx = d.w - Inset;
            for (int i = d.buttons.Count - 1; i >= 0; i--)
            {
                var b = d.buttons[i]; int bw = Mathf.Max(52, Game2DKit.TextWidth(b.label, 1) + 20); bx -= bw; var r = new RectInt(bx, btnY, bw, 22); bx -= 5; _btnR.Insert(0, r);
            }
            for (int i = 0; i < d.buttons.Count; i++)
            {
                var b = d.buttons[i]; var r = _btnR[i]; bool hv = i == _hoverBtn;
                p.Sprite(b.primary ? Game2DKit.Go : Game2DKit.Btn, r.x, r.y, r.width, r.height);
                if (hv) { p.Rect(r.x, r.y + r.height - 1, r.width, 1, Game2DKit.Amber); }
                p.TextC(b.label, r, Game2DKit.Ink, 1);
            }
            // 足元 (見込み・ポイント・トースト)
            string foot = _toast.Length > 0 ? _toast : d.footer;
            if (d.budget > 0) { int total = 0; foreach (var x in items) total += x.count; foot = "POINTS " + total + "/" + d.budget + (_toast.Length > 0 ? "   " + _toast : ""); }
            if (!string.IsNullOrEmpty(foot)) p.Text(foot, x0 + 2, footY, _toast.Length > 0 ? Game2DKit.Amber : Game2DKit.Dim);
            p.Apply(_tex);
        }

        private static string Clip(string s, int chars) => chars <= 0 ? "" : s.Length <= chars ? s : s.Substring(0, chars);

        // ── 日本語の窓 (実データの画面) ──
        //   1 行 16 ドットの字なので、 英数字の窓より行が高い。 題 → 本文 → 行 → 詳細 (選んだ行の説明 2 行) → 足元 → ボタン。

        private const int JRowH = ModalJpMetrics.JRowH, JGap = ModalJpMetrics.JGap, JDetail = ModalJpMetrics.JDetail;
        /// <summary>高さ h の行・ボタンの中で字を上下の真ん中に置く下げ幅 (字の高さ = Game2DJpFont.Cell・漢字は上 11 ドット)。</summary>
        private static int TextDy(int h) => (h - Game2DJpFont.Cell + 1) / 2;
        private static int RowHOf(ScreenDef d) => ModalJpMetrics.RowHOf(d.rowH);
        private static int GapOf(ScreenDef d) => ModalJpMetrics.GapOf(d.rowH);

        private static bool HasDetail(ScreenDef d) { foreach (var it in d.Items) if (!string.IsNullOrEmpty(it.desc)) return true; return false; }

        /// <summary>本文の描く行数 (折り返した行数と bodyLines の小さい方)。</summary>
        private static int BodyLinesOf(ScreenDef d)
            => string.IsNullOrEmpty(d.body) ? 0 : Mathf.Min(d.bodyLines, Game2DJpFont.Lines(d.body, ModalJpMetrics.BodyW(d.w)).Count);

        /// <summary>式は <see cref="ModalJpMetrics"/> の 1 か所 (検算 Tools/inventory_check と同じ)。</summary>
        private static int AutoHeightJp(ScreenDef d)
        {
            if (IsOfferCards(d)) return Game2DLayout.Height;
            if (d.cards) return CardsH;
            if (d.tiles || d.topTabs != null) return ModalJpMetrics.MaxH;
            int cols = Mathf.Max(1, d.cols), rows = (d.Items.Count + cols - 1) / cols;
            int h = ModalJpMetrics.HeightUncapped(Game2DJpFont.LineH, !string.IsNullOrEmpty(d.body), BodyLinesOf(d), rows, d.rowH, HasDetail(d));
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (h > ModalJpMetrics.MaxH) Debug.LogWarning("[Game2DModal] 窓「" + d.title + "」の中身が高さ " + ModalJpMetrics.MaxH + " に収まらない (" + h + ")。 下の行が描かれない");
#endif
            return Mathf.Min(ModalJpMetrics.MaxH, h);
        }

        /// <summary>分離式ボタンの行: 名前 → 列にそろえたボタン (総幅 d.segW を it.segs.Length で等分割) → 今の効果。
        /// 選択肢 1 件のみの操作行 (segOn &lt; 0) はボタンと一目で分かる PlateB 様式で描く。</summary>
        private static RectInt[] SegRow(KitPix p, ScreenDef d, ModalItem it, RectInt r, int hover)
        {
            int ty = r.y + TextDy(r.height), x = r.x + 6;
            var ink = it.disabled ? Game2DKit.Dim : (it.tone ?? Game2DKit.Ink);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.name ?? "", d.sliderNameW - 4), x, ty, ink); x += d.sliderNameW;
            int n = it.segs.Length;
            int validSegs = 0;
            for (int k = 0; k < n; k++) if (it.segs[k] != null) validSegs++;
            bool singleAction = validSegs == 1 && it.segOn < 0;
            const int SegGap = 2;
            int totalW = Mathf.Max(24, d.segW);
            int baseW = n > 0 ? Mathf.Max(20, (totalW - (n - 1) * SegGap) / n) : totalW;
            var rs = new RectInt[n];
            int bx = x;
            for (int k = 0; k < n; k++)
            {
                int bw = k == n - 1 ? Mathf.Max(baseW, x + totalW - bx) : baseW;
                var b = new RectInt(bx, r.y + 1, bw, r.height - 2);
                bx += bw + SegGap;
                string lab = it.segs[k];
                if (lab == null) { rs[k] = default; continue; }
                rs[k] = b;
                bool on = k == it.segOn, hv = k == hover;
                if (singleAction)
                {
                    var body = it.disabled ? Game2DKit.OffBody : hv ? new Color32(0x3e, 0x33, 0x24, 255) : new Color32(0x33, 0x2a, 0x1f, 255);
                    var hi = it.disabled ? Game2DKit.OffHi : hv ? Game2DKit.Amber : new Color32(0xb2, 0xa0, 0x82, 255);
                    p.PlateB(b.x, b.y, b.width, b.height, body, hi, Game2DKit.PlateLo, b.height >= 14 ? 2 : 1);
                    var tc = it.disabled ? Game2DKit.Dim : hv ? Game2DKit.Ivory : Game2DKit.Ink;
                    string clip = Game2DJpFont.Clip(lab, b.width - 8);
                    Game2DJpFont.Draw(p, clip, b.x + (b.width - Game2DJpFont.Width(clip)) / 2, b.y + TextDy(b.height), tc);
                }
                else
                {
                    p.PlateB(b, on, hv, it.disabled);
                    var tc = it.disabled ? Game2DKit.Faint : on ? Game2DKit.K5bAmberHi : hv ? Game2DKit.Ivory : Game2DKit.Ink;
                    string clip = Game2DJpFont.Clip(lab, b.width - 8);
                    Game2DJpFont.Draw(p, clip, b.x + (b.width - Game2DJpFont.Width(clip)) / 2, b.y + TextDy(b.height), tc);
                }
            }
            int effX = Mathf.Max(x + totalW, bx - SegGap) + 8;
            if (!string.IsNullOrEmpty(it.effect))
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.effect, r.x + r.width - 6 - effX), effX, ty, it.segOn >= 0 ? Game2DKit.Ink : Game2DKit.Dim);
            return rs;
        }

        // ── 挑戦カードの行 (2026-11-08) ──
        //   Tier の色: 灰 → 琥珀 → 熾火 → 深紅 (重くなるほど熱く暗く。 レアリティの虹・金は使わない)。 [Tier] = { 線, 地, 明るい線 }
        private static readonly Color32[][] ChTier =
        {
            null,
            new[] { new Color32(0x9e, 0xa4, 0xa1, 255), new Color32(0x3a, 0x3e, 0x3c, 255), new Color32(0xc9, 0xcf, 0xcc, 255) },
            new[] { new Color32(0xc9, 0x9a, 0x3e, 255), new Color32(0x4a, 0x37, 0x18, 255), new Color32(0xec, 0xc9, 0x79, 255) },
            new[] { new Color32(0xd2, 0x62, 0x2f, 255), new Color32(0x4f, 0x22, 0x10, 255), new Color32(0xf0, 0x90, 0x62, 255) },
            new[] { new Color32(0xb3, 0x20, 0x3a, 255), new Color32(0x3e, 0x0a, 0x14, 255), new Color32(0xe2, 0x5a, 0x6b, 255) },
        };
        private static readonly Color32 ChDeb = new Color32(0xd8, 0x6a, 0x5c, 255), ChDebHi = new Color32(0xf2, 0xbd, 0xb4, 255);
        private static readonly Color32 ChBuf = new Color32(0x7c, 0xc2, 0x9a, 255), ChBufHi = new Color32(0xc3, 0xec, 0xd2, 255);
        private static readonly string[][] ChRoman =   // 3×5 の字 (I と V)
        {
            new[] { "1", "1", "1", "1", "1" },
            new[] { "101", "101", "101", "101", "010" },
        };

        /// <summary>挑戦カードの行の高さ (2 段の字 + 余白)。</summary>
        public static int ChallengeRowH => Game2DJpFont.LineH * 2 + 10;

        private void ChallengeRow(KitPix p, ModalItem it, RectInt r, bool sel)
        {
            int t = Mathf.Clamp(it.challengeTier, 1, 4); var c = ChTier[t];
            // 選んでいる行: K5b 外枠・角スタッドを潰さない内側安全領域 (左右 2px ティア色アクセント帯) で示す
            if (sel)
            {
                p.Rect(r.x + 3, r.y + 5, 2, r.height - 10, c[0]);
                p.Rect(r.x + r.width - 5, r.y + 5, 2, r.height - 10, c[0]);
            }
            // 紋章: 菱形 (中は Tier の地・縁は Tier の線) + 中にローマ数字 + 上に Tier の数だけ刻み
            int rad = Mathf.Min(13, (r.height - 10) / 2), cx = r.x + 8 + rad, cy = r.y + r.height / 2 + 2;
            for (int dy = -rad; dy <= rad; dy++) { int w = rad - Mathf.Abs(dy); p.Rect(cx - w, cy + dy, w * 2 + 1, 1, c[1]); }
            var edge = c[0];
            if (t == 4) { _glintOn = true; float k = 0.5f + 0.5f * Mathf.Sin(_glintTick * 0.5f); edge = Lerp(c[0], c[2], k); }
            for (int dy = -rad; dy <= rad; dy++) { int w = rad - Mathf.Abs(dy); p.Set(cx - w, cy + dy, edge); p.Set(cx + w, cy + dy, edge); }
            if (t == 4)   // 深紅の外側に、 加算の光 (脈に合わせて強さが変わる)
            {
                float a = 0.10f + 0.12f * (0.5f + 0.5f * Mathf.Sin(_glintTick * 0.5f));
                for (int g = 1; g <= 2; g++)
                    for (int dy = -(rad + g); dy <= rad + g; dy++) { int w = rad + g - Mathf.Abs(dy); AddLight(p, cx - w, cy + dy, a / g); AddLight(p, cx + w, cy + dy, a / g); }
            }
            string s = ChallengeRomanOf(t); int gw = -1; foreach (char ch in s) gw += (ch == 'V' ? 3 : 1) + 1;
            int gx = cx - gw / 2;
            foreach (char ch in s) { var gl = ChRoman[ch == 'V' ? 1 : 0]; for (int yy = 0; yy < 5; yy++) for (int xx = 0; xx < gl[yy].Length; xx++) if (gl[yy][xx] == '1') p.Set(gx + xx, cy - 2 + yy, sel ? c[2] : c[0]); gx += gl[0].Length + 1; }
            for (int i = 0; i < t; i++) p.Rect(cx - (t - 1) * 2 + i * 4 - 1, cy - rad - 5, 2, 2, c[0]);
            // 区切りの縦線と 2 段の字
            int tx = cx + rad + 8; p.Rect(tx - 4, r.y + 5, 1, r.height - 10, Game2DKit.Off);
            int LH = Game2DJpFont.LineH, ty = r.y + (r.height - LH * 2) / 2 + 1, tw = r.x + r.width - 8 - tx;
            // 記号の − と + はドットで描く (字の表に無くても出るように)。 字の行の真ん中の高さ
            const int mw = 9; int my = Game2DJpFont.Cell / 2;
            p.Rect(tx, ty + my, 5, 1, ChDeb);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.deb ?? "", tw - mw), tx + mw, ty, sel ? ChDebHi : ChDeb);
            if (it.buf == null)   // 大罪: 裏は無い。 2 段目はフレーバーの一節 (記号なし)
            {
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.sub ?? "", tw - mw), tx + mw, ty + LH, sel ? ChDeb : Game2DKit.Off);
                return;
            }
            p.Rect(tx, ty + LH + my, 5, 1, ChBuf); p.Rect(tx + 2, ty + LH + my - 2, 1, 5, ChBuf);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.buf, tw - mw), tx + mw, ty + LH, sel ? ChBufHi : ChBuf);
        }

        public static string ChallengeRomanOf(int t) => t == 1 ? "I" : t == 2 ? "II" : t == 3 ? "III" : "IV";
        public static Color32 ChallengeTierColor(int t) => ChTier[Mathf.Clamp(t, 1, 4)][0];

        private static Color32 Lerp(Color32 a, Color32 b, float k)
            => new Color32((byte)(a.r + (b.r - a.r) * k), (byte)(a.g + (b.g - a.g) * k), (byte)(a.b + (b.b - a.b) * k), 255);

        /// <summary>深紅の光を加算で足す (重ね塗りしない・明度だけ上げない)。</summary>
        private static void AddLight(KitPix p, int x, int y, float a)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int i = (p.h - 1 - y) * p.w + x; var c = p.px[i];
            p.px[i] = new Color32((byte)Mathf.Min(255, c.r + 214 * a), (byte)Mathf.Min(255, c.g + 48 * a), (byte)Mathf.Min(255, c.b + 72 * a), c.a);
        }

        // ── 提示のカード (2026-12-06・作者「横長の行ではなく、 縦長のカードを並べる」) ──
        /// <summary>カードの窓の高さ・カード 1 枚の幅の上限・カードの間・絵の大きさ (アイコン 16 の 2 倍 + 枠)。</summary>
        public const int CardsH = ModalJpMetrics.MaxH, CardMaxW = 136, CardGap = 6, CardArt = 36;

        // カードの絵と提示の動きは Game2DModalCards.cs (細かい字のため、 窓のテクスチャを 1 dot = 4 画素で作る)

        /// <summary>升目の大きな絵 (18 × scale 四方): 賽・端子の面 (art18) を scale 倍、 無ければアイコン (16) を scale 倍 + レアリティの枠 (18) を scale 倍。
        /// どれも整数倍なのでドットが潰れない。 描いたら true。</summary>
        private static bool DrawBigArt(KitPix p, ModalItem it, int ix, int iy, int scale)
        {
            int size = 18 * scale;
            if (it.art18 != null)
            {
                for (int k = 0; k < 18 * 18; k++) p.Rect(ix + (k % 18) * scale, iy + (k / 18) * scale, scale, scale, it.art18[k]);
                return true;
            }
            if (it.icon == null) return false;
            var fr = it.rarity.HasValue ? Game2DKit.RarityFrame(it.rarity.Value) : null;
            if (fr == null) p.SubPane(ix, iy, size, size, Game2DKit.Off, Game2DKit.K5bGoldDim); else p.Rect(ix + scale, iy + scale, size - 2 * scale, size - 2 * scale, Game2DKit.Off);
            var ic = Game2DKit.ItemIcon(it.icon); if (ic != null) p.Sprite(ic, ix + scale, iy + scale, 16 * scale, 16 * scale);
            if (fr != null) p.Sprite(fr, ix, iy, size, size);
            return true;
        }

        // ── 店の升目 (常設の下部詳細欄でフォーカス中の品名・価格・効果説明を常時表示する) ──
        /// <summary>升目の絵の最大倍率 (18 dot の絵を最大 3 倍 = 54 四方、 2 段時は 2 倍 = 36 四方)・升目の間。
        /// 仕上げ (<see cref="FinishTiles"/>) でアイコン幅 × <see cref="CardK"/> の整数倍で <see cref="ArtHi"/> を重ねる。</summary>
        public const int TileScale = 3, TileArt = 18 * TileScale, TileGap = 4;
        private const int TileDetailH = 58;
        private string _tileDetailHiDesc;
        private RectInt _tileDetailHiRect;
        private Color32 _tileDetailHiCol, _tileDetailHiDimCol;

        /// <summary>升目 1 つの高さ: 上の余白 3 + 絵 + 2 + 値 1 行 + 下の余白 2。</summary>
        public static int TileHOf(ScreenDef d) => 3 + TileArt + 2 + Game2DJpFont.LineH + 2;

        /// <summary>タイル領域の高さ availH に収まる最大の整数倍率 (1..TileScale)。 2 段棚は 2 倍 (36 dot = 144 画素)、 1 段棚は 3 倍 (54 dot = 216 画素)。</summary>
        private static int TileScaleFor(int rows, int availH, bool hasGroup)
        {
            int cell = Game2DJpFont.Cell;
            int labelH = hasGroup ? cell + 1 : 4;
            int priceH = cell + 4;
            int maxArt = (availH - Mathf.Max(0, rows - 1) * 2) / Mathf.Max(1, rows) - labelH - priceH;
            return Mathf.Clamp(maxArt / 18, 1, TileScale);
        }

        /// <summary>現在マウスホバー中のタイル番号 (-1 = タイル外)。</summary>
        private int TileHoverIndex(int count)
        {
            if (_hoverIcon >= 0 && _hoverIcon < count) return _hoverIcon;
            if (_hoverRow >= 0 && _hoverRow < count) return _hoverRow;
            return -1;
        }

        /// <summary>現在アクティブに閲覧中のタイル番号 (ホバー優先、 非ホバー時は選択中 _sel)。</summary>
        private int TileFocusIndex(int count)
        {
            if (count <= 0) return -1;
            int hv = TileHoverIndex(count);
            if (hv >= 0) return hv;
            return _sel >= 0 && _sel < count ? _sel : -1;
        }

        /// <summary>升目のアイコンを指した時の吹き出し: 名前 (品の色) → 呪い (赤字・あれば) → 線 → 説明 (説明が無い品は名前だけ)。 アイコンの下 (入らなければ上) に、 窓の中へ収めて出す。
        /// 幅は 220 dot (説明が長くて窓の高さに入らない時は窓の幅いっぱい)。 それでも入らない分は最後の行を「…」にする。</summary>
        internal static void ItemTip(KitPix p, ModalItem it, RectInt anchor)
        {
            const int Pad = 4, Margin = 6;
            int LH = Game2DJpFont.LineH, maxW = p.w - 2 * Margin, maxH = p.h - 2 * Margin;
            int w = Mathf.Min(220, maxW);
            bool hasCurse = !string.IsNullOrEmpty(it.curse);
            int headRows = hasCurse ? 2 : 1;
            string tipDesc = ActiveModalDesc(it);
            var lines = string.IsNullOrEmpty(tipDesc) ? new List<string>() : Game2DJpFont.Lines(tipDesc, w - 2 * Pad);
            if ((lines.Count + headRows) * LH + 2 * Pad + 3 > maxH) { w = maxW; lines = string.IsNullOrEmpty(tipDesc) ? lines : Game2DJpFont.Lines(tipDesc, w - 2 * Pad); }
            string head = Game2DJpFont.Clip(it.name ?? "", w - 2 * Pad);
            string curse = hasCurse ? Game2DJpFont.Clip(it.curse, w - 2 * Pad) : null;
            int cw = Game2DJpFont.Width(head);
            if (hasCurse) cw = Mathf.Max(cw, Game2DJpFont.Width(curse));
            foreach (var l in lines) cw = Mathf.Max(cw, Game2DJpFont.Width(l));
            w = Mathf.Min(w, cw + 2 * Pad);
            int maxLines = Mathf.Max(1, (maxH - 2 * Pad - 3) / LH - headRows), nl = Mathf.Min(lines.Count, maxLines);
            int h = nl > 0 ? (nl + headRows) * LH + 2 * Pad + 3 : headRows * LH + 2 * Pad;
            int x = Mathf.Clamp(anchor.x + anchor.width / 2 - w / 2, Margin, p.w - Margin - w);
            int y = anchor.y + anchor.height + 3;
            if (y + h > p.h - Margin) y = anchor.y - 3 - h;
            y = Mathf.Clamp(y, Margin, Mathf.Max(Margin, p.h - Margin - h));
            p.TipBox(x, y, w, h, Game2DKit.Dark, hasCurse ? CurseRed : (it.tone ?? Game2DKit.Amber));
            Game2DJpFont.Draw(p, head, x + Pad, y + Pad, it.tone ?? Game2DKit.Ink);
            if (hasCurse) Game2DJpFont.Draw(p, curse, x + Pad, y + Pad + LH, CurseRed);
            if (nl > 0) p.Rect(x + Pad, y + Pad + headRows * LH, w - 2 * Pad, 1, Game2DKit.K5bGoldDim);
            var warnCol = new Color32(242, 162, 108, 255);
            bool tipWarn = false;
            for (int i = 0; i < nl; i++)
            {
                string s = i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", w - 2 * Pad) : lines[i];
                if (s.StartsWith("※")) tipWarn = true;
                Game2DJpFont.Draw(p, s, x + Pad, y + Pad + headRows * LH + 3 + i * LH, tipWarn ? warnCol : Game2DKit.Ink);
            }
        }

        // ── ボタンの印 (2026-12-06・作者「振り直すをリロールマークにしてボタン化したい。 軸で振り直すも同じく」) ──
        /// <summary>振り直しの印 (時計回りの矢印・ui_reroll 13×13 優先・未配置時は 1-bit フォールバック)。</summary>
        public const string MarkReroll = "reroll";
        private const int MarkGap = 3;
        private static readonly string[] RerollGlyph =
        {
            "....###......",
            "..##...##....",
            ".#.......#...",
            ".#......#####",
            "#........###.",
            "#.........#..",
            "#............",
            "#.........#..",
            ".#........#..",
            ".#.......#...",
            "..##...##....",
            "....###......",
        };
        private static string[] MarkGlyph(string mark) => mark == MarkReroll ? RerollGlyph : null;
        internal static int MarkW(string mark)
        {
            if (mark == MarkReroll)
            {
                var ic = Game2DKit.UiIcon("reroll");
                return ic != null ? ic.w : RerollGlyph[0].Length;
            }
            var g = MarkGlyph(mark); return g != null ? g[0].Length : 0;
        }
        /// <summary>印をボタン領域 (btnY, btnH) の縦中央に描く。 ui_reroll があればそのままカラー描画 (disabled 時は透過を保ったまま RGB を落とす)。</summary>
        internal static void DrawMark(KitPix p, string mark, int x, int btnY, int btnH, Color32 c, bool disabled)
        {
            if (mark == MarkReroll)
            {
                var ic = Game2DKit.UiIcon("reroll");
                if (ic != null)
                {
                    int iy = btnY + (btnH - ic.h) / 2;
                    if (!disabled) { p.Sprite(ic, x, iy, ic.w, ic.h); return; }
                    for (int j = 0; j < ic.h; j++)
                    {
                        int py = iy + j; if (py < 0 || py >= p.h) continue;
                        int row = (p.h - 1 - py) * p.w;
                        int srow = j * ic.w;
                        for (int i = 0; i < ic.w; i++)
                        {
                            int px2 = x + i; if (px2 < 0 || px2 >= p.w) continue;
                            var sc = ic.px[srow + i];
                            if (sc.a < 8) continue;
                            byte sr = (byte)(sc.r * 55 / 100), sg = (byte)(sc.g * 55 / 100), sb = (byte)(sc.b * 55 / 100);
                            if (sc.a >= 250) p.px[row + px2] = new Color32(sr, sg, sb, 255);
                            else
                            {
                                var dst = p.px[row + px2];
                                int a = sc.a, ia = 255 - a;
                                p.px[row + px2] = new Color32(
                                    (byte)((dst.r * ia + sr * a) / 255),
                                    (byte)((dst.g * ia + sg * a) / 255),
                                    (byte)((dst.b * ia + sb * a) / 255),
                                    (byte)Mathf.Max(dst.a, a));
                            }
                        }
                    }
                    return;
                }
            }
            var g = MarkGlyph(mark); if (g == null) return;
            int gy = btnY + (btnH - g.Length) / 2;
            for (int j = 0; j < g.Length; j++) for (int i = 0; i < g[j].Length; i++) if (g[j][i] == '#') p.Set(x + i, gy + j, c);
        }
        /// <summary>ボタンの中身の幅 (印 + 間 + 字)。</summary>
        private static int BtnContentW(ModalBtn b)
        {
            int w = string.IsNullOrEmpty(b.label) ? 0 : Game2DJpFont.Width(b.label);
            if (b.mark != null) w += MarkW(b.mark) + (w > 0 ? MarkGap : 0);
            return w;
        }
        /// <summary>指しているボタンに吹き出し (tip) があれば、 その中身 (名前の欄に tip) と位置。</summary>
        private bool BtnTip(out ModalItem it, out RectInt at)
        {
            it = null; at = default;
            if (_confirm != null || _def == null || _hoverBtn < 0 || _hoverBtn >= _def.buttons.Count || _hoverBtn >= _btnR.Count) return false;
            var b = _def.buttons[_hoverBtn]; if (string.IsNullOrEmpty(b.tip)) return false;
            int k = b.tip.IndexOf(": ");      // 「題: 説明」は題を 1 行目・説明を本文に (1 行に詰めると切れる)
            it = k > 0 ? new ModalItem { name = b.tip.Substring(0, k), desc = b.tip.Substring(k + 2) } : new ModalItem { name = b.tip }; at = _btnR[_hoverBtn]; return true;
        }

        /// <summary>指している上帯項目 (<see cref="HeadSeg"/>) に tip があれば、 その中身と位置。</summary>
        private bool HeadTip(out ModalItem it, out RectInt at)
        {
            it = null; at = default;
            if (_confirm != null || _hoverHead < 0 || _hoverHead >= _headR.Count || _hoverHead >= _headTip.Count) return false;
            string tip = _headTip[_hoverHead]; if (string.IsNullOrEmpty(tip)) return false;
            int k = tip.IndexOf(": ");
            it = k > 0 ? new ModalItem { name = tip.Substring(0, k), desc = tip.Substring(k + 2) } : new ModalItem { name = tip };
            at = _headR[_hoverHead]; return true;
        }

        /// <summary>升目の窓の仕上げ: dot で描いた窓を <see cref="CardK"/> 倍にして、 絵をアイコン幅に応じた整数倍 (<see cref="ArtHi"/>) で描き直し、
        /// 長文詳細・ボタン/上帯の吹き出し・用語解説・足元通知・確認オーバーレイを上に重ねてテクスチャへ送る。</summary>
        private void FinishTiles(KitPix p, List<ModalItem> items)
        {
            int W = p.w * K, H = p.h * K;
            if (_hi == null || _hi.w != W || _hi.h != H) _hi = new KitPix(W, H);
            var dst = _hi.px; var src = p.px;
            for (int y = 0; y < p.h; y++)
            {
                int row = y * K * W, sr = y * p.w;
                for (int x = 0; x < p.w; x++) { var c = src[sr + x]; int o = row + x * K; for (int j = 0; j < K; j++) dst[o + j] = c; }
                for (int j = 1; j < K; j++) System.Array.Copy(dst, row, dst, row + j * W, W);
            }
            for (int i = 0; i < _iconR.Count && i < items.Count; i++)
                if (!items[i].soldOut && (items[i].art18 != null || items[i].icon != null))
                    ArtHi(_hi, items[i], _iconR[i].x * K, _iconR[i].y * K, _iconR[i].width * K);
            DrawTileDetailHi(_hi);
            DrawBuyFx(_hi);
            if (_confirm != null)
            {
                DimPixels(_hi, 0.45f);
                var ov = Reuse(ref _ovBuf, p.w, p.h);
                DrawConfirmOverlay(ov, p.w, p.h);
                for (int y = 0; y < p.h; y++) for (int x = 0; x < p.w; x++) { var c = ov.px[(p.h - 1 - y) * p.w + x]; if (c.a >= 128) _hi.Rect(x * K, y * K, K, K, c); }
            }
            else
            {
                // 常設詳細ペインがあるためタイル用の重複 ItemTip は出さず、 ボタン/上帯の tip・用語解説・足元通知 (トースト/強盗警告) のみ重ねる
                bool btip = BtnTip(out var bTip, out var bAt);
                bool htip = HeadTip(out var hTip, out var hAt);
                string foot = _toast.Length > 0 ? _toast : (_def != null ? _def.footer : null);
                bool hasFoot = !string.IsNullOrEmpty(foot);
                if (hasFoot || btip || htip || _termHover != null)
                {
                    var ov = Reuse(ref _ovBuf, p.w, p.h);
                    if (hasFoot) DrawTileFootBanner(ov, foot, _toast.Length > 0, _def);
                    if (btip) ItemTip(ov, bTip, bAt);
                    if (htip) ItemTip(ov, hTip, hAt);
                    if (_termHover != null) TermText.Tip(ov, _termHover, _termHoverAt, allowLeftClick: true);
                    for (int y = 0; y < p.h; y++) for (int x = 0; x < p.w; x++) { var c = ov.px[(p.h - 1 - y) * p.w + x]; if (c.a >= 128) _hi.Rect(x * K, y * K, K, K, c); }
                }
            }
            if (_tex == null || _tex.width != W || _tex.height != H) { _tex = Resize(_tex, W, H); if (_img != null) _img.texture = _tex; }
            _hi.Apply(_tex);
        }

        private static readonly string[] CapNoteKeys =
        {
            "最大", "上限", "下限", "1 ターン", "1ターン", "1 戦闘", "1戦闘",
            "回まで", "ターンに 1 回", "ターンに1回", "各層", "最小",
        };

        /// <summary>折り返し済み行一覧から、 安全弁キャップ注記 (最大/上限/下限/1 ターン/1 戦闘/回まで/ターンに 1 回/各層/最小 を含む全角・半角括弧内) の位置マスクを作る。
        /// 括弧が無い時は null (0 割り当て)。 入れ子括弧・折り返し跨ぎ・末尾「…」で閉じ括弧が切れた場合にも対応する。</summary>
        internal static bool[][] BuildCapDimMask(List<string> lines, int count)
        {
            if (lines == null || count <= 0) return null;
            bool anyParen = false;
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                string l = lines[i] ?? "";
                total += l.Length;
                if (!anyParen && (l.IndexOf('（') >= 0 || l.IndexOf('(') >= 0)) anyParen = true;
            }
            if (!anyParen || total == 0) return null;

            var sb = new System.Text.StringBuilder(total);
            var lineOf = new int[total];
            var colOf = new int[total];
            int pos = 0;
            for (int i = 0; i < count; i++)
            {
                string l = lines[i] ?? "";
                for (int j = 0; j < l.Length; j++) { sb.Append(l[j]); lineOf[pos] = i; colOf[pos] = j; pos++; }
            }
            string flat = sb.ToString();
            bool[][] mask = null;
            void Mark(int from, int to)
            {
                if (mask == null)
                {
                    mask = new bool[count][];
                    for (int r = 0; r < count; r++) mask[r] = new bool[(lines[r] ?? "").Length];
                }
                for (int k = from; k <= to && k < total; k++) mask[lineOf[k]][colOf[k]] = true;
            }
            bool IsCap(int from, int len)
            {
                for (int k = 0; k < CapNoteKeys.Length; k++)
                    if (flat.IndexOf(CapNoteKeys[k], from, len, System.StringComparison.Ordinal) >= 0) return true;
                return false;
            }

            int depth = 0, start = -1;
            for (int i = 0; i < flat.Length; i++)
            {
                char ch = flat[i];
                if (ch == '（' || ch == '(')
                {
                    if (depth == 0) start = i;
                    depth++;
                }
                else if (ch == '）' || ch == ')')
                {
                    if (depth > 0)
                    {
                        depth--;
                        if (depth == 0 && start >= 0)
                        {
                            if (IsCap(start, i - start + 1)) Mark(start, i);
                            start = -1;
                        }
                    }
                }
            }
            if (depth > 0 && start >= 0 && IsCap(start, flat.Length - start)) Mark(start, flat.Length - 1);
            return mask;
        }

        /// <summary>1 行を用語強調 + 括弧内キャップ淡色化つきで描く (dot 単位)。</summary>
        internal static void DrawTermLineDimmed(KitPix p, string s, int x, int y, Color32 baseCol, Color32 dimCol, bool[] dimRow, List<TermText.Hit> hits, bool underline = true)
        {
            int cx = x, offset = 0;
            foreach (var (text, term) in KeywordGlossary.Spans(s))
            {
                int spanStartX = cx;
                var normalCol = term != null ? TermText.Col : baseCol;
                if (dimRow == null)
                {
                    cx += Game2DJpFont.Draw(p, text, cx, y, normalCol);
                }
                else
                {
                    int k = 0;
                    while (k < text.Length)
                    {
                        bool d = offset + k < dimRow.Length && dimRow[offset + k];
                        int k0 = k;
                        while (k < text.Length && (offset + k < dimRow.Length && dimRow[offset + k]) == d) k++;
                        cx += Game2DJpFont.Draw(p, text.Substring(k0, k - k0), cx, y, d ? dimCol : normalCol);
                    }
                }
                if (term != null && hits != null)
                {
                    if (underline) TermText.DrawUnderline(p, spanStartX, y, cx - spanStartX);
                    hits.Add(new TermText.Hit { r = new RectInt(spanStartX, y, cx - spanStartX, Game2DJpFont.LineH), term = term });
                }
                offset += text.Length;
            }
        }

        /// <summary>1 行を用語強調 + 括弧内キャップ淡色化つきで高精細 (DK 画素/dot) に描く。</summary>
        private static void DrawTermLineDimmedHi(KitPix f, string s, int x, int y, int dk, Color32 baseCol, Color32 dimCol, bool[] dimRow, int ox, int oy, int pitchPx, List<TermText.Hit> hits)
        {
            int cx = x, offset = 0;
            foreach (var (text, term) in KeywordGlossary.Spans(s))
            {
                int spanStartX = cx;
                var normalCol = term != null ? TermText.Col : baseCol;
                if (dimRow == null)
                {
                    cx += TextK(f, text, cx, y, dk, normalCol);
                }
                else
                {
                    int k = 0;
                    while (k < text.Length)
                    {
                        bool d = offset + k < dimRow.Length && dimRow[offset + k];
                        int k0 = k;
                        while (k < text.Length && (offset + k < dimRow.Length && dimRow[offset + k]) == d) k++;
                        cx += TextK(f, text.Substring(k0, k - k0), cx, y, dk, d ? dimCol : normalCol);
                    }
                }
                if (term != null && hits != null)
                {
                    TermText.DrawUnderlineHi(f, spanStartX, y, cx - spanStartX, dk, pitchPx);
                    hits.Add(new TermText.Hit { r = new RectInt((ox + spanStartX) / K, (oy + y) / K, (cx - spanStartX + K - 1) / K, (pitchPx + K - 1) / K), term = term });
                }
                offset += text.Length;
            }
        }

        /// <summary>升目の常設詳細欄で 3 行に収まらない長文説明 (賽など) を高精細 0.75 倍 (DK = 3) で描く。</summary>
        private void DrawTileDetailHi(KitPix hp)
        {
            if (string.IsNullOrEmpty(_tileDetailHiDesc)) return;
            const int DK = 3;
            int x0 = _tileDetailHiRect.x * K, y0 = _tileDetailHiRect.y * K;
            int wPx = _tileDetailHiRect.width * K, hPx = _tileDetailHiRect.height * K;
            int tw = Mathf.Max(20, wPx / DK);
            int pitch = (Game2DJpFont.Cell + 1) * DK;
            int maxLines = Mathf.Max(1, (hPx - Game2DJpFont.Cell * DK) / pitch + 1);
            var lines = Game2DJpFont.Lines(_tileDetailHiDesc, tw);
            if (lines.Count > maxLines) { pitch = Game2DJpFont.Cell * DK + 2; maxLines = Mathf.Max(1, (hPx - Game2DJpFont.Cell * DK) / pitch + 1); }
            int nl = Mathf.Min(lines.Count, maxLines);
            var drawn = new List<string>(nl);
            for (int i = 0; i < nl; i++)
                drawn.Add(i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", tw) : lines[i]);
            var dimMask = BuildCapDimMask(drawn, nl);
            var dimCol = _tileDetailHiDimCol;
            for (int i = 0; i < nl; i++)
                DrawTermLineDimmedHi(hp, drawn[i], x0, y0 + i * pitch, DK, _tileDetailHiCol, dimCol, dimMask != null ? dimMask[i] : null, 0, 0, pitch, _termR);
        }

        /// <summary>升目の窓のトースト・注意書き (強盗確認など): ボタンの直上に重ねて表示し、 常設詳細と干渉しないようにする。</summary>
        private static void DrawTileFootBanner(KitPix ov, string foot, bool isToast, ScreenDef d)
        {
            if (d == null || string.IsNullOrEmpty(foot)) return;
            bool hasPortrait = d.topTabs != null && !string.IsNullOrEmpty(d.portrait);
            int btnY = hasPortrait ? d.h - 3 - 23 : d.h - 8 - 23;
            int x0 = Inset, iw = d.w - 2 * Inset, maxW = iw - 12, LH = Game2DJpFont.LineH;
            var lines = Game2DJpFont.Lines(foot, maxW);
            int nl = Mathf.Clamp(lines.Count, 1, 2);
            int bh = (nl - 1) * LH + Game2DJpFont.Cell + 6;
            var r = new RectInt(x0, Mathf.Max(Inset, btnY - bh - 2), iw, bh);
            ov.PlateB(r, false, true);
            var col = isToast ? Game2DKit.Amber : Game2DKit.Gold;
            for (int i = 0; i < nl; i++)
            {
                string s = i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", maxW) : lines[i];
                Game2DJpFont.Draw(ov, s, r.x + 6, r.y + 3 + i * LH, col);
            }
        }

        // ── 店で買った時の手応え: 品が白く光って粒が散り (粒は品の絵と同じマス目)、 所持金が赤い字で減っていく。 1 コマ = CardTick ──
        private int _buyRow = -1, _buyGold, _buySpent, _buyTickSeen; private float _buyT0;
        private const int BuyFxLen = 12, FlyFrom = 3, FlyLen = 9, FlyGlow = 10;
        /// <summary>買った物が上の帯の 1 つ目の手持ち (山札の枚数) へ飛ぶ時: 着くまで出しておく前の値と、 飛ばす絵 (18 × 18)。 null = 飛ばさない。</summary>
        private string _buySegBefore; private Color32[] _buyArt;
        private int BuyEnd => _buySegBefore != null ? FlyFrom + FlyLen + FlyGlow : BuyFxLen;
        private int BuyTick => Mathf.FloorToInt((Time.unscaledTime - _buyT0) / CardTick);
        /// <summary>買った升目 (row) で演出を始める。 goldBefore = 買う前の所持金・spent = 払った額。</summary>
        public void BuyFx(int row, int goldBefore, int spent, string segBefore = null)
        {
            _buyRow = row; _buyGold = goldBefore; _buySpent = spent; _buyT0 = Time.unscaledTime; _buyTickSeen = -1; _dirty = true;
            _buySegBefore = segBefore; _buyArt = segBefore != null && _def != null && row >= 0 && row < _def.Items.Count ? _def.Items[row].art18 : null;
        }
        private void BuyFxStep()
        {
            if (_buyRow < 0) return; int t = BuyTick;
            if (t >= BuyEnd || _def == null || !_def.tiles) _buyRow = -1;
            if (t != _buyTickSeen) { _buyTickSeen = t; _dirty = true; }
        }
        private void DrawBuyFx(KitPix hp)
        {
            if (_buyRow < 0 || _buyRow >= _iconR.Count) return; int t = BuyTick; var r = _iconR[_buyRow]; int sc = Mathf.Max(1, r.width / 18), U = sc * K;
            if (t < 3)      // 白い光 (3 コマで消える)
            {
                float a = 0.85f - 0.3f * t;
                for (int y = r.y * K; y < (r.y + r.height) * K; y++) for (int x = r.x * K; x < (r.x + r.width) * K; x++) { int i = (hp.h - 1 - y) * hp.w + x; hp.px[i] = Color32.Lerp(hp.px[i], FlashCol, a); }
            }
            var rng = new System.Random(_buyRow * 31 + 7);
            for (int k = 0; k < 10; k++)
            {
                float vx = ((float)rng.NextDouble() - 0.5f) * 10f, vy = -(float)rng.NextDouble() * 7f + 1f; int life = 5 + rng.Next(6);
                if (t >= life) continue;
                int cx = (int)(r.width / 2 + vx * (t + 1)) / sc, cy = (int)(r.height / 2 + vy * (t + 1) + 0.175f * (t + 1) * (t + 2)) / sc;      // 品の絵のマス目に合わせる
                hp.Rect(r.x * K + cx * U, r.y * K + cy * U, U, U, t % 2 == 1 ? HaloGold : FlashCol);
            }
            if (_buySegBefore == null || _def == null || _def.head.Count == 0) return;
            var sg = _def.head[0]; int n = t - FlyFrom;
            if (n >= 0 && n < FlyLen)      // 買った札が小さくなって、 山札の枚数へ弧を描いて飛ぶ (位置は品の絵と同じ刻み)
            {
                float u = n / (float)(FlyLen - 1); float fx = Mathf.Lerp(r.x + r.width / 2, sg.px + 6, u), fy = Mathf.Lerp(r.y + r.height / 2, sg.py + 4, u) - 26f * Mathf.Sin(u * Mathf.PI);
                int x = (int)fx / sc * sc - 4, y = (int)fy / sc * sc - 4;
                hp.Rect((x - 1) * K, (y - 1) * K, 11 * K, 11 * K, Game2DKit.Off);
                for (int j = 0; j < 9; j++) for (int i = 0; i < 9; i++) hp.Rect((x + i) * K, (y + j) * K, K, K, _buyArt != null ? _buyArt[j * 2 * 18 + i * 2] : Game2DKit.Ink);
            }
            int a2 = n - FlyLen;      // 着いた合図: 枚数を囲む枠が 3 コマ広がる
            if (a2 >= 0 && a2 < 3) { int vw = Game2DJpFont.Width(sg.value ?? ""), lw = Game2DJpFont.Width(sg.label ?? "") + 4; var c = a2 < 2 ? Game2DKit.Green : Game2DKit.Faint; int bx = sg.px - lw - 3 - a2, by = sg.py - 2 - a2, bw = lw + vw + 6 + 2 * a2, bh = Game2DJpFont.Cell + 4 + 2 * a2; hp.Rect(bx * K, by * K, bw * K, K, c); hp.Rect(bx * K, (by + bh - 1) * K, bw * K, K, c); hp.Rect(bx * K, by * K, K, bh * K, c); hp.Rect((bx + bw - 1) * K, by * K, K, bh * K, c); }
        }

        // ── 店で売った時の手応え: 売った行の場所が金色に光り、 硬貨が所持金へ飛んで、 着くたびに増える。 硬貨は上の帯の印と同じ 1 dot の細かさ ──
        private float _sellT0 = -1f; private RectInt _sellRect; private int _sellGold, _sellGain, _sellCoins, _sellTickSeen;
        private const int SellGap = 2, SellFly = 10, SellMaxCoins = 8;
        private int SellTick => Mathf.FloorToInt((Time.unscaledTime - _sellT0) / CardTick);
        /// <summary>売った行 (row・今の並びの番号) で演出を始める。 窓を作り直す前に呼ぶ。 goldBefore = 売る前の所持金・gain = 入った額。</summary>
        public void SellFx(int row, int goldBefore, int gain)
        {
            if (row < 0 || row >= _rowR.Count) return;
            _sellRect = _rowR[row]; _sellGold = goldBefore; _sellGain = gain; _sellCoins = Mathf.Min(gain, SellMaxCoins); _sellT0 = Time.unscaledTime; _sellTickSeen = -1; _dirty = true;
        }
        /// <summary>所持金へ着いた硬貨の数。 now = このコマに着いた。</summary>
        private int SellArrived(out bool now)
        {
            int t = SellTick, got = 0; now = false;
            for (int i = 0; i < _sellCoins; i++) { int n = t - 1 - i * SellGap - SellFly; if (n >= 0) got++; if (n == 0 || n == 1) now = true; }
            return got;
        }
        private void SellFxStep()
        {
            if (_sellT0 < 0f) return; int t = SellTick;
            if (t >= 1 + Mathf.Max(0, _sellCoins - 1) * SellGap + SellFly + 4 || _def == null || _def.topTabs == null) _sellT0 = -1f;
            if (t != _sellTickSeen) { _sellTickSeen = t; _dirty = true; }
        }
        private void DrawSellFx(KitPix p, ScreenDef d)
        {
            if (_sellT0 < 0f) return; int t = SellTick; var r = _sellRect;
            if (t < 3) for (int y = r.y; y < r.y + r.height; y++) for (int x = r.x; x < r.x + r.width; x++) { int i = (p.h - 1 - y) * p.w + x; p.px[i] = Color32.Lerp(p.px[i], t == 0 ? FlashCol : Game2DKit.Gold, 0.6f - 0.15f * t); }
            HeadSeg coin = null; foreach (var sg in d.head) if (sg.coin) coin = sg;
            if (coin == null) return;
            for (int k = 0; k < _sellCoins; k++)
            {
                int n = t - 1 - k * SellGap; if (n < 0 || n >= SellFly) continue;
                float u = n / (float)(SellFly - 1), lift = 14f + (k * 5) % 12;
                int cx = (int)Mathf.Lerp(r.x + r.width - 14, coin.px - 7, u), cy = (int)(Mathf.Lerp(r.y + r.height / 2, coin.py + 5, u) - lift * Mathf.Sin(u * Mathf.PI));
                float c = Mathf.Cos(n * 0.9f + k); float wd = Mathf.Max(0.18f, Mathf.Abs(c));      // 回る: 幅が縮み、 裏は暗い
                for (int j = 0; j < 7; j++) for (int i = 0; i < 7; i++)
                {
                    char ch = CoinGlyph[j][i]; bool body = ch == '#', inner = j > 0 && j < 6 && i > 0 && i < 6; if (!body && !inner) continue;
                    p.Set(cx + Mathf.RoundToInt((i - 3) * wd), cy + j - 3, body ? (c < 0 ? CoinLo : Game2DKit.Gold) : CoinLo);
                }
            }
        }

        // ── 板の窓 (2026-12-07・ScreenDef.plate) の部品 ──
        private static readonly string[] CoinGlyph = { "..###..", ".#####.", "##.#.##", "##.#.##", "##.#.##", ".#####.", "..###.." };
        private static readonly Color32 CoinLo = new Color32(0x6b, 0x5a, 0x1e, 255);

        /// <summary>枠なしの全画面の地: 暗い炭褐色の網点 (真ん中が少し明るい)。</summary>
        private static void BareBackdrop(KitPix p)
        {
            Color32 a = new Color32(0x18, 0x13, 0x0e, 255), b = new Color32(0x08, 0x06, 0x05, 255);
            for (int y = 0; y < p.h; y++)
                for (int x = 0; x < p.w; x++)
                {
                    float dx = (x - p.w * 0.5f) / (p.w * 0.5f), dy = (y - p.h * 0.5f) / (p.h * 0.5f);
                    int bay = ((x & 1) * 2 + (y & 1) * 3 + ((x >> 1) & 1) * 8 + ((y >> 1) & 1) * 12) & 15;      // 4×4 の網点の順 (0〜15)
                    p.Set(x, y, 0.9f - 0.78f * Mathf.Sqrt(dx * dx + dy * dy) > (bay + 0.5f) / 16f ? a : b);
                }
        }

        /// <summary>提示カード用の完全不透明黒曜スクリム: 背後の地図テキスト (出口 東・?・自機等) の透過混入を 100% 遮断しつつ、上下ビネットで中央カードを際立たせる。</summary>
        private static void CardOfferScrimBackdrop(KitPix p)
        {
            var body = new Color32(10, 8, 14, 255);
            var band = new Color32(7, 5, 11, 255);
            var px = p.px;
            for (int y = 0; y < p.h; y++)
            {
                var c = (y < 26 || y >= p.h - 30) ? band : body;
                int row = (p.h - 1 - y) * p.w;
                for (int x = 0; x < p.w; x++) px[row + x] = c;
            }
        }

        /// <summary>上の縁の行き先の札。 すべて完全な K5b 枠 (高さ 18 / 16) で ruleY のすぐ上に収め (影は ruleY-1 止まり)、 今いる札だけ金の帯 + ruleY の金アクセントで繋ぐ。 戻り値 = 右端 X。</summary>
        private int TopTabs(KitPix p, ScreenDef d, int x, int ruleY)
        {
            const int Pad = 7;
            for (int i = 0; i < d.topTabs.Length; i++)
            {
                int w = Game2DJpFont.Width(d.topTabs[i]) + Pad * 2; bool on = i == d.topTab, hv = i == _hoverTop;
                var r = on ? new RectInt(x, ruleY - 19, w, 18) : new RectInt(x, ruleY - 17, w, 16); _topR.Add(r);
                if (on)
                {
                    p.PlateB(r, true);
                    p.Rect(r.x + 1, ruleY, w - 2, 1, Game2DKit.K5bGoldHi);
                }
                else if (hv) p.PlateB(r, false, true, false);
                else p.PlateB(r.x, r.y, r.width, r.height, new Color32(0x30, 0x28, 0x1e, 255), new Color32(0xa6, 0x94, 0x76, 255), Game2DKit.PlateLo);
                Game2DJpFont.Draw(p, d.topTabs[i], x + Pad, r.y + TextDy(r.height), on || hv ? Game2DKit.Ivory : Game2DKit.Ink);
                x += w + 2;
            }
            return x;
        }

        /// <summary>上の帯の右の手持ち (右から並べる)。 locked = 末尾に 7×8 錠前アイコン＋Amber 色、 tip = ホバー時の吹き出し。</summary>
        private void HeadSegs(KitPix p, ScreenDef d, int right, int y)
        {
            for (int i = d.head.Count - 1; i >= 0; i--)
            {
                var sg = d.head[i];
                int segRight = right;
                if (sg.locked)
                {
                    right -= 7;
                    p.LockIcon(right, y + 1, Game2DKit.Amber);
                    right -= 2;
                }
                string val = sg.value ?? "";
                int vw = Game2DJpFont.Width(val);
                var valCol = sg.locked ? Game2DKit.Amber : (sg.tone ?? Game2DKit.Ink);
                Game2DJpFont.Draw(p, val, right - vw, y, valCol); right -= vw; sg.px = right; sg.py = y;
                if (sg.coin) { right -= 14; p.CoinIcon(right, y + 1); }
                if (!string.IsNullOrEmpty(sg.label)) { int lw = Game2DJpFont.Width(sg.label); right -= lw + 4; Game2DJpFont.Draw(p, sg.label, right, y, Game2DKit.Dim); }
                if (!string.IsNullOrEmpty(sg.tip))
                {
                    _headR.Add(new RectInt(right - 2, y - 2, (segRight - right) + 4, Game2DJpFont.Cell + 4));
                    _headTip.Add(sg.tip);
                }
                right -= 8;
            }
        }

        private string BtnValue(ModalBtn b)
        {
            if (!b.selValue) return b.value;
            var items = _def.Items; return _sel >= 0 && _sel < items.Count ? items[_sel].value : null;
        }

        /// <summary>板のボタン: left は左端から・右群は 2 パス配置 (primary を常に右端へ揃え、 非 primary をその左へ)。 主役は金の帯で少し高い。 値は右に金で出す。</summary>
        private void PlateButtons(KitPix p, ScreenDef d, int btnY)
        {
            int n = d.buttons.Count; var ws = new int[n]; var vals = new string[n]; int total = 0;
            bool offerCards = IsOfferCards(d);
            int btnGap = offerCards ? 8 : 4;
            for (int i = 0; i < n; i++)
            {
                var b = d.buttons[i]; vals[i] = BtnValue(b); int vw = string.IsNullOrEmpty(vals[i]) ? 0 : Game2DJpFont.Width(vals[i]) + 12;
                ws[i] = Mathf.Max(b.primary ? (b.selValue || vw > 0 ? 104 : (offerCards ? 96 : 84)) : (offerCards ? 76 : 44), BtnContentW(b) + vw + 18);
                total += ws[i] + btnGap;
                _btnR.Add(default);
            }
            if (offerCards)
            {
                // 提示カード画面: 非 primary (見送る・受け取らない・山札を見る等) を左、 primary (選ぶ・受け取る・山札に加える) を右に並べて全体中央揃え
                int lx = (d.w - Mathf.Max(0, total - btnGap)) / 2;
                for (int i = 0; i < n; i++) if (!d.buttons[i].primary) { _btnR[i] = new RectInt(lx, btnY + 2, ws[i], 19); lx += ws[i] + btnGap; }
                for (int i = 0; i < n; i++) if (d.buttons[i].primary) { _btnR[i] = new RectInt(lx, btnY, ws[i], 23); lx += ws[i] + btnGap; }
            }
            else
            {
                int lx = d.bare ? (d.w - (total - btnGap)) / 2 : Inset, rx = d.w - Inset;
                for (int i = 0; i < n; i++) if (d.bare || d.buttons[i].left) { _btnR[i] = new RectInt(lx, btnY + (d.buttons[i].primary ? 0 : 2), ws[i], d.buttons[i].primary ? 23 : 19); lx += ws[i] + btnGap; }
                for (int i = n - 1; i >= 0; i--) if (!d.bare && !d.buttons[i].left && d.buttons[i].primary) { rx -= ws[i]; _btnR[i] = new RectInt(rx, btnY, ws[i], 23); rx -= btnGap; }
                for (int i = n - 1; i >= 0; i--) if (!d.bare && !d.buttons[i].left && !d.buttons[i].primary) { rx -= ws[i]; _btnR[i] = new RectInt(rx, btnY + 2, ws[i], 19); rx -= btnGap; }
            }
            for (int i = 0; i < n; i++)
            {
                var b = d.buttons[i]; var r = _btnR[i]; bool off = IsBtnDisabled(b); bool hv = i == _hoverBtn && !off; bool hasV = !string.IsNullOrEmpty(vals[i]);
                if (off) p.PlateB(r, false, false, true);
                else if (b.left && !b.primary) p.PlateB(r.x, r.y, r.width, r.height, hv ? new Color32(0x40, 0x34, 0x26, 255) : new Color32(0x34, 0x2b, 0x20, 255), hv ? Game2DKit.Amber : new Color32(0xb4, 0xa2, 0x84, 255), Game2DKit.PlateLo);
                else p.PlateB(r, b.primary, hv);
                int ty = r.y + TextDy(r.height), cx = hasV ? r.x + 9 : r.x + (r.width - BtnContentW(b)) / 2;
                var ink = off ? Game2DKit.Dim : b.left && hv ? Game2DKit.Ivory : Game2DKit.Ink;
                if (b.mark != null) { DrawMark(p, b.mark, cx, r.y, r.height, ink, off); cx += MarkW(b.mark) + (string.IsNullOrEmpty(b.label) ? 0 : MarkGap); }
                if (!string.IsNullOrEmpty(b.label)) Game2DJpFont.Draw(p, b.label, cx, ty, ink);
                if (hasV) Game2DJpFont.Draw(p, vals[i], r.x + r.width - 8 - Game2DJpFont.Width(vals[i]), ty, off ? Game2DKit.Dim : Game2DKit.Gold);
            }
        }

        /// <summary>板の窓のスライダーの行: 束の名前 (ある時) → 名前 → 凹み真鍮トラック → 数と効果。 増減の [−] [+] は選んだ行の溝の両端にだけ付く。 0 で「切」の行は「切」だけ出す。</summary>
        private RectInt SliderRowB(KitPix p, ScreenDef d, ModalItem it, RectInt r, bool sel, bool hv, bool groupHead, bool anyGroup)
        {
            int nameX = anyGroup ? 76 : 6;
            int trackX = anyGroup ? 150 : Mathf.Max(64, d.sliderNameW + 22);
            int trackW = anyGroup ? 150 : Mathf.Min(120, Mathf.Max(80, r.width - trackX - 160));
            int ty = r.y + TextDy(r.height), tx = r.x + trackX, cy = r.y + r.height / 2;
            if (sel || hv) p.Rect(r.x + Mathf.Max(0, nameX - 6), r.y, r.width - Mathf.Max(0, nameX - 6), r.height, sel ? Game2DKit.Band : Game2DKit.OffBody);
            if (anyGroup && groupHead && !string.IsNullOrEmpty(it.group)) Game2DJpFont.Draw(p, it.group, r.x + 2, ty, Game2DKit.Dim);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.name ?? "", Mathf.Max(20, trackX - nameX - 22)), r.x + nameX, ty, sel ? Game2DKit.Ink : Game2DKit.Ivory);
            float ratio = it.max > 0 ? (float)it.count / it.max : 0f;
            p.SliderTrack(tx, cy, trackW, ratio, sel || hv, !it.disabled && it.count > 0);
            if (sel)
            {
                int bh = Mathf.Min(13, r.height), by = r.y + (r.height - bh) / 2;
                _stepR[0] = new RectInt(tx - 19, by, 13, bh); _stepR[1] = new RectInt(tx + trackW + 6, by, 13, bh);
                for (int k = 0; k < 2; k++)
                {
                    var b = _stepR[k];
                    bool stepOff = it.disabled || (k == 0 && it.count <= 0) || (k == 1 && it.count >= it.max);
                    bool stepHot = _hoverStep == k && !stepOff;
                    p.DrawK5bMiniCap(b, stepHot, stepOff);
                    var symCol = stepOff ? Game2DKit.Faint : stepHot ? Game2DKit.Ivory : Game2DKit.Ink;
                    p.Rect(b.x + 4, b.y + bh / 2, 5, 1, symCol);
                    if (k == 1) p.Rect(b.x + 6, b.y + bh / 2 - 2, 1, 5, symCol);
                }
            }
            int nx = tx + trackW + (anyGroup ? 48 : 54);
            if (it.effect == "切") Game2DJpFont.Draw(p, "切", nx - Game2DJpFont.Width("切"), ty, Game2DKit.Faint);
            else
            {
                string num = it.numText ?? (anyGroup ? it.count.ToString() : it.count + "/" + it.max);
                Game2DJpFont.Draw(p, num, nx - Game2DJpFont.Width(num), ty, it.count > 0 ? Game2DKit.Gold : Game2DKit.Dim);
                if (!string.IsNullOrEmpty(it.effect)) Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.effect, r.x + r.width - 4 - (nx + 6)), nx + 6, ty, it.count > 0 ? Game2DKit.Ink : Game2DKit.Dim);
            }
            return new RectInt(tx, cy - 3, trackW, 7);
        }

        /// <summary>板の窓の升目 (店の棚): 束の名前 → 絵 → 棚板 → 値段。 四隅の金括弧はアクティブ先 (ホバー優先・非ホバー時は選択中) の 1 箇所のみ。
        /// 選択中 (_sel) は値札の塗りつぶしで示し、 ホバー中の強調と視覚階層を分離する。</summary>
        private void DrawTilesB(KitPix p, ScreenDef d, int x0, int y, int iw, int h)
        {
            var items = d.Items; int n = items.Count; _termR.Clear(); if (n == 0) return;
            bool hasGroup = false; foreach (var it0 in items) if (!string.IsNullOrEmpty(it0.group)) { hasGroup = true; break; }
            int cols = Mathf.Max(1, d.cols), rows = (n + cols - 1) / cols, fontH = Game2DJpFont.Cell;
            int scale = TileScaleFor(rows, h, hasGroup), art = 18 * scale;
            int tw = (iw - (cols - 1) * TileGap) / cols, labelH = hasGroup ? fontH + 1 : 4, cell = labelH + art + 4 + fontH;
            int gap = rows > 1 ? Mathf.Clamp((h - rows * cell) / (rows - 1), 0, 6) : 0;
            int totalH = rows * cell + (rows - 1) * gap;
            int sy = y + Mathf.Max(0, (h - totalH) / 2);
            int sx = x0 + (iw - (cols * tw + (cols - 1) * TileGap)) / 2;
            int focusIdx = TileFocusIndex(n);
            int tickPad = scale >= 3 ? 3 : 2;
            for (int i = 0; i < n; i++)
            {
                var it = items[i]; int c = i % cols, ry = sy + (i / cols) * (cell + gap);
                var r = new RectInt(sx + c * (tw + TileGap), ry, tw, cell); _rowR.Add(r);
                int ix = r.x + (tw - art) / 2, ay = ry + labelH; _iconR.Add(new RectInt(ix, ay, art, art));
                bool runHead = c == 0 || items[i - 1].group != it.group;
                if (runHead)      // 束の頭: 名前と、 束の終わりまでの棚板
                {
                    if (!string.IsNullOrEmpty(it.group))
                    {
                        int gx = Mathf.Clamp(ix - 6, x0, x0 + iw - Game2DJpFont.Width(it.group));
                        Game2DJpFont.Draw(p, it.group, gx, ry, Game2DKit.Dim);
                    }
                    int last = i; while (last + 1 < n && (last + 1) % cols != 0 && items[last + 1].group == it.group) last++;
                    int px0 = Mathf.Max(x0, ix - 8), px1 = Mathf.Min(x0 + iw, ix + (last - i) * (tw + TileGap) + art + 8), py = ay + art;
                    p.ShelfBar(px0, py, px1 - px0);
                }
                bool sel = i == _sel, active = i == focusIdx;
                if (it.soldOut)      // 売れた品: 空き枠と「SOLD OUT」/「売切」。 値札は出さない
                {
                    int bpad = art >= 48 ? 3 : 2;
                    p.SubPane(ix + bpad, ay + bpad, art - 2 * bpad, art - 2 * bpad, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                    if (art >= 48 && Game2DJpFont.Width("SOLD") <= art - 8)
                    {
                        int sy0 = ay + (art - fontH * 2) / 2;
                        Game2DJpFont.Draw(p, "SOLD", ix + (art - Game2DJpFont.Width("SOLD")) / 2, sy0, Game2DKit.Faint);
                        Game2DJpFont.Draw(p, "OUT", ix + (art - Game2DJpFont.Width("OUT")) / 2, sy0 + fontH, Game2DKit.Faint);
                    }
                    else
                    {
                        Game2DJpFont.Draw(p, "売切", ix + (art - Game2DJpFont.Width("売切")) / 2, ay + (art - fontH) / 2, Game2DKit.Faint);
                    }
                    if (active) p.Ticks(ix - tickPad, ay - tickPad, art + 2 * tickPad, art + 2 * tickPad, Game2DKit.Dim);
                    else if (sel) p.Rect(ix, ay + art, art, 1, Game2DKit.Dim);      // ホバーが別枠にある間の選択中インジケータ
                    continue;
                }
                if (!DrawBigArt(p, it, ix, ay, scale)) p.SubPane(ix, ay, art, art, Game2DKit.Off, Game2DKit.K5bGoldDim);
                if (active) p.Ticks(ix - tickPad, ay - tickPad, art + 2 * tickPad, art + 2 * tickPad, it.disabled ? Game2DKit.Ink : Game2DKit.Gold);
                string val = it.max > 0 ? it.count + "/" + it.max : it.value; if (string.IsNullOrEmpty(val)) continue;
                val = Game2DJpFont.Clip(val, tw - 2); int vw = Game2DJpFont.Width(val), vy = ay + art + 4;
                if (sel && it.disabled)
                {
                    int pw = Mathf.Min(tw, vw + 10), px = Mathf.Clamp(ix + art / 2 - pw / 2, r.x, r.x + tw - pw);
                    p.SubPane(px, vy - 1, pw, fontH + 2, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                    Game2DJpFont.Draw(p, val, ix + art / 2 - vw / 2, vy, Game2DKit.Dim);
                }
                else if (sel)
                {
                    int pw = Mathf.Min(tw, vw + 10), px = Mathf.Clamp(ix + art / 2 - pw / 2, r.x, r.x + tw - pw);
                    int ph = fontH + 2;
                    p.Box(px, vy - 1, pw, ph, Game2DKit.Gold, Game2DKit.PlateEdge);
                    p.Rect(px + 1, vy, pw - 2, 1, Game2DKit.K5bAmberHi);
                    p.Rect(px + 1, vy - 1 + ph - 2, pw - 2, 1, Game2DKit.Khaki);
                    Game2DJpFont.Draw(p, val, ix + art / 2 - vw / 2, vy, Game2DKit.Dark);
                }
                else Game2DJpFont.Draw(p, val, ix + art / 2 - vw / 2, vy, it.disabled ? Game2DKit.Faint : Game2DKit.Gold);
            }
        }

        /// <summary>升目の窓 (棚・カードタブ) の常設詳細ペイン: フォーカス中 (ホバー優先・非ホバー時は選択中) の品名・種別・価格・効果説明を常時描画する。</summary>
        private void DrawTileDetail(KitPix p, ScreenDef d, List<ModalItem> items, int x0, int detailY, int iw, int h)
        {
            _termR.Clear();
            _tileDetailHiDesc = null;
            p.SubPane(x0, detailY, iw, h, Game2DKit.OffBody, Game2DKit.K5bGoldMid);
            int idx = TileFocusIndex(items.Count);
            if (idx < 0 || idx >= items.Count)
            {
                Game2DJpFont.Draw(p, "品が無い。", x0 + 6, detailY + 4, Game2DKit.Dim);
                return;
            }
            var it = items[idx];
            int padX = 6, textW = iw - padX * 2, hy = detailY + 2;
            string price = it.soldOut ? "売切" : it.max > 0 ? it.count + "/" + it.max : (it.value ?? "");
            if (!string.IsNullOrEmpty(it.name) && !string.IsNullOrEmpty(price))
            {
                if (price == it.name) price = "";
                else if (price.StartsWith(it.name + " ", System.StringComparison.Ordinal)) price = price.Substring(it.name.Length + 1);
            }
            int rightX = x0 + iw - padX;
            if (!string.IsNullOrEmpty(price))
            {
                var pCol = it.soldOut ? Game2DKit.Faint : it.disabled ? Game2DKit.Red : Game2DKit.Gold;
                int pw = Game2DJpFont.Width(price);
                rightX -= pw;
                Game2DJpFont.Draw(p, price, rightX, hy, pCol);
            }
            if (!string.IsNullOrEmpty(it.group))
            {
                int gw = Game2DJpFont.Width(it.group);
                rightX -= gw + 8;
                Game2DJpFont.Draw(p, it.group, rightX, hy, Game2DKit.Dim);
            }
            string name = string.IsNullOrEmpty(it.name) ? "(空)" : it.name;
            int maxNameW = Mathf.Max(20, rightX - (x0 + padX) - 8);
            var nameCol = it.soldOut ? Game2DKit.Dim : (it.tone ?? Game2DKit.Ivory);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(name, maxNameW), x0 + padX, hy, nameCol);
            p.Rect(x0 + padX, detailY + 15, textW, 1, Game2DKit.K5bGoldDim);
            string dText = ActiveModalDesc(it);
            string desc = !string.IsNullOrEmpty(dText) ? dText : it.soldOut ? "売り切れ。" : "";
            if (string.IsNullOrEmpty(desc)) return;
            int descY = detailY + 17, descH = h - 18;
            var descCol = it.soldOut ? Game2DKit.Dim : Game2DKit.Ink;
            var dimCol = it.soldOut ? Game2DKit.Faint : Game2DKit.Dim;
            var lines = Game2DJpFont.Lines(desc, textW);
            int fontH = Game2DJpFont.Cell, pitch = Game2DJpFont.LineH;
            int maxLines = Mathf.Max(1, (descH - fontH) / pitch + 1);
            if (lines.Count > maxLines && pitch > fontH + 1)
            {
                pitch = fontH + 1;
                maxLines = Mathf.Max(1, (descH - fontH) / pitch + 1);
            }
            if (lines.Count <= maxLines)
            {
                var dimMask = BuildCapDimMask(lines, lines.Count);
                for (int i = 0; i < lines.Count; i++)
                    DrawTermLineDimmed(p, lines[i], x0 + padX, descY + i * pitch, descCol, dimCol, dimMask != null ? dimMask[i] : null, _termR);
            }
            else
            {
                _tileDetailHiDesc = desc;
                _tileDetailHiRect = new RectInt(x0 + padX, descY, textW, descH);
                _tileDetailHiCol = descCol;
                _tileDetailHiDimCol = dimCol;
            }
        }

        private static readonly Color32 AdviceInk = new Color32(0x58, 0xe0, 0xf0, 255), AdviceBack = new Color32(0x06, 0x1c, 0x24, 255);

        /// <summary>デバッグ: BOT の選ぶ候補 (<see cref="ScreenDef.adviceLabel"/>) を、 行かボタンの外側の枠と、 左上の札で示す。</summary>
        private void DrawAdvice(KitPix p, ScreenDef d)
        {
            if (string.IsNullOrEmpty(d.adviceLabel)) return;
            RectInt r;
            if (d.advice >= 0 && d.advice < _rowR.Count) r = _rowR[d.advice];
            else { int b = d.buttons.FindIndex(x => x.action == d.adviceBtn); if (b < 0 || b >= _btnR.Count) return; r = _btnR[b]; }
            int x = r.x - 2, y = r.y - 2, w = r.width + 4, h = r.height + 4;
            p.Rect(x, y, w, 1, AdviceInk); p.Rect(x, y + h - 1, w, 1, AdviceInk); p.Rect(x, y, 1, h, AdviceInk); p.Rect(x + w - 1, y, 1, h, AdviceInk);
            int tw = Game2DJpFont.Width(d.adviceLabel) + 4, th = Game2DJpFont.Cell + 2, ty = y - th + 1;
            p.Rect(x, ty, tw, th, AdviceInk); p.Rect(x + 1, ty + 1, tw - 2, th - 2, AdviceBack); p.Text(d.adviceLabel, x + 2, ty + 1, AdviceInk);
        }

        /// <summary>確認オーバーレイ表示時に下層の窓を暗く落とす。</summary>
        private static void DimPixels(KitPix pix, float mul)
        {
            var arr = pix.px;
            for (int i = 0; i < arr.Length; i++)
            {
                var c = arr[i];
                if (c.a == 0) continue;
                arr[i] = new Color32((byte)(c.r * mul), (byte)(c.g * mul), (byte)(c.b * mul), c.a);
            }
        }

        /// <summary>商店ダブルクリック購入等の軽量確認オーバーレイ窓 (plate=true) を中央に描く。</summary>
        private void DrawConfirmOverlay(KitPix p, int w, int h)
        {
            var cf = _confirm;
            if (cf == null) return;
            int ow = Mathf.Min(w - 24, 304), oh = 114;
            int ox = (w - ow) / 2, oy = (h - oh) / 2;
            p.Board(ox, oy, ow, oh);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(cf.title ?? "", ow - 24), ox + 12, oy + 9, Game2DKit.Ink);
            p.Rect(ox + 10, oy + 24, ow - 20, 1, Game2DKit.K5bGoldDim);
            bool hasCheck = !string.IsNullOrEmpty(cf.checkLabel);
            if (!string.IsNullOrEmpty(cf.body))
                Game2DJpFont.Wrap(p, cf.body, ox + 12, oy + 29, ow - 24, Game2DKit.Ivory, hasCheck ? 2 : 3);

            // チェックボックス行 (不可逆上書き確認など checkLabel == null の場合は非表示)
            if (hasCheck)
            {
                int cx = ox + 12, cy = oy + 58, cw = ow - 24, ch = 18;
                _confirmCheckR = new RectInt(cx, cy, cw, ch);
                bool chkHover = _confirmHover == 0;
                p.SubPane(cx, cy, cw, ch, Game2DKit.OffBody, chkHover ? Game2DKit.Amber : Game2DKit.K5bGoldDim);
                p.CheckboxIcon(cx + 4, cy + 3, cf.isChecked, chkHover);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(cf.checkLabel, cw - 23), cx + 19, cy + TextDy(ch), cf.isChecked || chkHover ? Game2DKit.Ivory : Game2DKit.Ink);
            }
            else
            {
                _confirmCheckR = default;
            }

            // ボタン (2 パス同規則: primary を右端、やめるをその左)
            int by = oy + oh - 30;
            string okLab = cf.confirmLabel ?? "買う";
            string okVal = cf.confirmValue;
            bool hasVal = !string.IsNullOrEmpty(okVal);
            int okValW = hasVal ? Game2DJpFont.Width(okVal) + 12 : 0;
            int okW = Mathf.Max(92, Game2DJpFont.Width(okLab) + okValW + 18);
            string cancelLab = cf.cancelLabel ?? "やめる";
            int cancelW = Mathf.Max(60, Game2DJpFont.Width(cancelLab) + 18);
            _confirmOkR = new RectInt(ox + ow - 12 - okW, by, okW, 23);
            _confirmCancelR = new RectInt(_confirmOkR.x - 6 - cancelW, by + 2, cancelW, 19);

            p.PlateB(_confirmCancelR, false, _confirmHover == 2);
            Game2DJpFont.Draw(p, cancelLab, _confirmCancelR.x + (_confirmCancelR.width - Game2DJpFont.Width(cancelLab)) / 2, _confirmCancelR.y + TextDy(_confirmCancelR.height), Game2DKit.Ink);

            p.PlateB(_confirmOkR, true, _confirmHover == 1);
            int okTy = _confirmOkR.y + TextDy(_confirmOkR.height);
            int okTx = hasVal ? _confirmOkR.x + 9 : _confirmOkR.x + (_confirmOkR.width - Game2DJpFont.Width(okLab)) / 2;
            Game2DJpFont.Draw(p, okLab, okTx, okTy, Game2DKit.Ink);
            if (hasVal) Game2DJpFont.Draw(p, okVal, _confirmOkR.x + _confirmOkR.width - 8 - Game2DJpFont.Width(okVal), okTy, Game2DKit.Gold);
        }

        private void RedrawJp()
        {
            _glintOn = false;   // 描くたびに数え直す (伝説の枠を描いたら立つ)
            _tileDetailHiDesc = null;
            var d = _def; var p = Reuse(ref _lastPix, d.w, d.h);
            _rowR.Clear(); _tabR.Clear(); _btnR.Clear(); _barR.Clear(); _segR.Clear(); _iconR.Clear(); _topR.Clear(); _headR.Clear(); _headTip.Clear(); _stepR[0] = _stepR[1] = default;
            _bagR = d.showBag && d.onBag != null ? new RectInt(Mathf.Max(2, 16 - _px), Mathf.Max(2, d.bagY - _py), 22, 22) : default;
            _statusR = d.showStatus && d.onStatus != null
                ? (_bagR.width > 0
                    ? (d.statusBesideBag ? new RectInt(_bagR.x + 26, _bagR.y, 22, 22) : new RectInt(_bagR.x, _bagR.y + 26, 22, 22))
                    : new RectInt(Mathf.Max(2, 16 - _px), Mathf.Max(2, d.bagY - _py), 22, 22))
                : default;
            _descToggleR = default;
            bool offerCards = IsOfferCards(d);
            if (offerCards) CardOfferScrimBackdrop(p);
            else if (d.bare) BareBackdrop(p);
            else p.Board(0, 0, d.w, d.h);
            if (d.bare && d.canvas != null)      // 全画面を中身が描く (休憩・ショップ・報酬・門)
            {
                if (d.canvas.Draw(p, new RectInt(0, 0, d.w, d.h), _glintTick)) _glintOn = true;
                bool cerLock = IsCanvasCeremonyBlocking(d.canvas);
                if (_bagR.width > 0) Game2DNavExtras.DrawBagButton(p, _bagR.x, _bagR.y, !cerLock && _hoverBag);
                if (_statusR.width > 0) Game2DNavExtras.DrawStatusButton(p, _statusR.x, _statusR.y, !cerLock && _hoverStatus);
                if (_confirm == null)
                {
                    d.canvas.DrawOverlay(p);
                    if (_toast.Length > 0) { int tw0 = Game2DJpFont.Width(_toast) + 16; var tr = new RectInt((d.w - tw0) / 2, 34, tw0, 19); p.PlateB(tr, false, true); Game2DJpFont.Draw(p, _toast, tr.x + 8, tr.y + TextDy(19), Game2DKit.Amber); }
                }
                else
                {
                    DimPixels(p, 0.45f);
                    DrawConfirmOverlay(p, d.w, d.h);
                }
                p.Apply(_tex); return;
            }
            int x0 = Inset, y = Inset - 4, iw = d.w - 2 * Inset, LH = Game2DJpFont.LineH, RH = RowHOf(d), RG = GapOf(d);
            bool hasPortrait = d.topTabs != null && !string.IsNullOrEmpty(d.portrait);
            // カードの窓は、 題・副題・本文を出さない (2026-12-06・作者「アイテムの見た目と説明文のスペースを確保」)。 副題は下のボタンの左に小さく出す。 note がある時だけ上端に 1 行警告帯を出す
            if (d.cards)
            {
                y = Inset - 2;
                if (offerCards) { }      // 提示カード画面: ヘッダ (── ◆ 題 ◆ ──・右副題・注意帯) は FinishCards で CardK=4 高精細描画する
                else if (d.bare && !string.IsNullOrEmpty(d.title)) { var tr = new RectInt(16, 9, Game2DJpFont.Width(d.title) + 18, 19); p.PlateB(tr); Game2DJpFont.Draw(p, d.title, tr.x + 9, tr.y + TextDy(19), Game2DKit.Ink); }
                else if (!d.chest && !string.IsNullOrEmpty(d.note))
                {
                    var nr = new RectInt(x0, Inset - 6, iw, 15);
                    p.SubPane(nr.x, nr.y, nr.width, nr.height, new Color32(0x36, 0x22, 0x12, 255), Game2DKit.Amber);
                    string nclip = Game2DJpFont.Clip(d.note, nr.width - 12);
                    Game2DJpFont.Draw(p, nclip, nr.x + (nr.width - Game2DJpFont.Width(nclip)) / 2, nr.y + TextDy(nr.height), Game2DKit.Amber);
                }
            }
            else if (d.topTabs != null)
            {
                y = hasPortrait ? 23 : y + 20;
                p.Rect(x0, y, iw, 1, Game2DKit.Faint); TopTabs(p, d, x0, y);
                HeadSeg coinSeg = null; string coinVal = null; Color32? coinTone = null;      // 買った直後: 所持金は一度に変わらず、 赤い字で減っていく
                HeadSeg flySeg = null; string flyVal = null; Color32? flyTone = null;         // 山札へ飛ぶ間: 枚数は着くまで前の値・着いたら緑
                if (_buyRow >= 0 && _buySegBefore != null && d.head.Count > 0) { flySeg = d.head[0]; flyVal = flySeg.value; flyTone = flySeg.tone; if (BuyTick < FlyFrom + FlyLen) flySeg.value = _buySegBefore; else flySeg.tone = Game2DKit.Green; }
                if (_sellT0 >= 0f) foreach (var sg in d.head) if (sg.coin) { coinSeg = sg; coinVal = sg.value; coinTone = sg.tone; int got = SellArrived(out bool now); sg.value = (_sellGold + (_sellCoins > 0 ? _sellGain * got / _sellCoins : _sellGain)) + "G"; if (now) sg.tone = FlashCol; }
                if (_buyRow >= 0 && BuyTick < BuyFxLen) foreach (var sg in d.head) if (sg.coin) { coinSeg = sg; coinVal = sg.value; coinTone = sg.tone; sg.value = (_buyGold - Mathf.Min(_buySpent, (BuyTick + 1) * Mathf.Max(1, (_buySpent + 7) / 8))) + "G"; sg.tone = Game2DKit.Red; }
                HeadSegs(p, d, x0 + iw, y - 15);
                if (coinSeg != null) { coinSeg.value = coinVal; coinSeg.tone = coinTone; }
                if (flySeg != null) { flySeg.value = flyVal; flySeg.tone = flyTone; }
                if (hasPortrait) { DrawPortraitStrip(p, d, x0, y + 2, iw); y += d.tiles ? 27 : 26; }      // 24×24 行商人ポートレート + 1 行台詞帯 (升目時は 1 dot 空けて y=50 から開始)
                else y += d.tiles ? 3 : 4;
                if (!string.IsNullOrEmpty(d.body)) { int n = Game2DJpFont.Wrap(p, d.body, x0 + 2, y, ModalJpMetrics.BodyW(d.w), Game2DKit.Ink, d.bodyLines); y += n * LH + 4; }
            }
            else
            {
                // 題 (と、 その右に小さく副題)
                int tw = Game2DJpFont.Draw(p, d.title, x0, y, Game2DKit.Ink);
                // 頁の位置 (右寄せ・暗い字・手引きの板と同じ置き方)
                int pmW = string.IsNullOrEmpty(d.pageMark) ? 0 : Game2DJpFont.Width(d.pageMark);
                if (pmW > 0) Game2DJpFont.Draw(p, d.pageMark, x0 + iw - pmW, y, Game2DKit.Dim);
                if (!string.IsNullOrEmpty(d.sub)) Game2DJpFont.Draw(p, Game2DJpFont.Clip(d.sub, iw - tw - 12 - (pmW > 0 ? pmW + 8 : 0)), x0 + tw + 12, y, Game2DKit.Gold);
                y += 20; p.Rect(x0, y, iw, 1, Game2DKit.Faint); y += 4;
                // 本文
                if (!string.IsNullOrEmpty(d.body)) { int n = Game2DJpFont.Wrap(p, d.body, x0 + 2, y, ModalJpMetrics.BodyW(d.w), Game2DKit.Ink, d.bodyLines); y += n * LH + 4; }
            }
            // 下から順に: ボタン → 足元 → 詳細 (升目の窓はボタン直上に常設詳細を固定配置し、 トースト等はオーバーレイ帯へ)
            int btnY = offerCards ? d.h - 27 : (hasPortrait ? d.h - 3 - 23 : d.h - 8 - 23);
            int footY = btnY - 2 - LH;
            bool tileDetail = d.canvas == null && !d.cards && d.tiles;
            bool detail = d.canvas == null && !d.cards && !d.tiles && HasDetail(d);
            int tileDetailH = hasPortrait ? 56 : TileDetailH;
            int detailY = tileDetail ? btnY - (hasPortrait ? 1 : 3) - tileDetailH : footY - (detail ? JDetail * LH + 6 : 0);
            int rowsBottom = d.canvas != null && string.IsNullOrEmpty(d.footer)
                ? btnY - 4
                : detailY - (hasPortrait && tileDetail ? 1 : 2);
            // 中身を自分で描く部品 (持ち物の升目): 行の場所をまるごと渡す
            if (d.canvas != null && d.canvas.Draw(p, new RectInt(x0, y, iw, rowsBottom - y), _glintTick)) _glintOn = true;
            // 行
            var items = d.Items;
            int cols = Mathf.Max(1, d.cols), rw = (iw - (cols - 1) * 4) / cols, maxRows = Mathf.Max(1, (rowsBottom - y + RG) / (RH + RG));
            bool anySliderGroup = false;
            if (d.sliders) for (int k = 0; k < items.Count; k++) if (!string.IsNullOrEmpty(items[k].group)) { anySliderGroup = true; break; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!d.cards && !d.tiles && items.Count > maxRows * cols && _warnedClip != d) { _warnedClip = d; Debug.LogWarning("[Game2DModal] 窓「" + d.title + "」の行 " + items.Count + " のうち " + (maxRows * cols) + " しか描けない (窓の高さ " + d.h + ")"); }
#endif
            if (d.cards) { }      // カードは最後に細かい絵で描く (FinishCards)
            else if (d.tiles) DrawTilesB(p, d, x0, y, iw, rowsBottom - y);
            else for (int i = 0; i < items.Count && i < maxRows * cols; i++)
            {
                int cx = x0 + (i % cols) * (rw + 4), cy = y + (i / cols) * (RH + RG); var it = items[i]; var r = new RectInt(cx, cy, rw, RH); _rowR.Add(r);
                bool sel = i == _sel, hv = i == _hoverRow;
                if (d.sliders && it.max > 0) { _segR.Add(null); _barR.Add(SliderRowB(p, d, it, r, sel, hv, i == 0 || items[i - 1].group != it.group, anySliderGroup)); continue; }
                // 板の窓: 選んだ行だけ金の帯の板 (disabled 選択時は暗板＋明枠)・分離式ボタン行と非選択行はアンティーク真鍮凹み枠
                if (d.segments && it.segs != null)
                    p.SubPane(r.x, r.y, r.width, r.height, sel ? Game2DKit.Off : Game2DKit.OffBody, sel ? Game2DKit.K5bGoldMid : hv ? Game2DKit.K5bGoldDim : Game2DKit.PlateLo);
                else if (sel && it.disabled) p.PlateB(r.x, r.y, r.width, r.height, Game2DKit.OffBody, Game2DKit.Ink, Game2DKit.Dim);
                else if (sel) p.PlateB(r, true);
                else p.SubPane(r.x, r.y, r.width, r.height, it.disabled ? Game2DKit.OffBody : Game2DKit.Off, hv ? Game2DKit.K5bGoldHi : Game2DKit.PlateLo);
                if (it.challengeTier > 0) { _barR.Add(default); _segR.Add(null); ChallengeRow(p, it, r, sel); continue; }
                if (d.segments && it.segs != null) { _barR.Add(default); _segR.Add(SegRow(p, d, it, r, i == _hoverSegRow ? _hoverSeg : -1)); continue; }
                _segR.Add(null);
                _barR.Add(default);
                string val = it.max > 0 ? it.count + "/" + it.max : it.value;
                int vw = string.IsNullOrEmpty(val) ? 0 : Game2DJpFont.Width(val), ty = r.y + TextDy(RH), nx = r.x + 6;
                if (vw > 0) Game2DJpFont.Draw(p, val, r.x + r.width - 6 - vw, ty, it.disabled ? (sel ? Game2DKit.Dim : Game2DKit.Faint) : Game2DKit.Gold);
                if (it.checkState.HasValue)
                {
                    p.CheckboxIcon(r.x + 6, r.y + (RH - 11) / 2, it.checkState.Value, (sel || hv) && !it.disabled);
                    nx = r.x + 6 + 15;
                }
                if (it.icon != null)          // アイコンの枠 (icon = 品の id・"" は枠だけ)
                {
                    int ix = it.checkState.HasValue ? r.x + 20 : r.x + 3, iy = r.y + (RH - 18) / 2;
                    var fr = it.rarity.HasValue ? Game2DKit.RarityFrame(it.rarity.Value) : null;
                    if (fr != null)           // レアリティの枠 (2026-11-08): 地 → アイコン → 枠の絵 (角は透けて行の地が見える)
                    {
                        p.Rect(ix + 1, iy + 1, 16, 16, Game2DKit.Off);
                        var ic = Game2DKit.ItemIcon(it.icon); if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                        p.Sprite(fr, ix, iy, 18, 18);
                        if (it.rarity.Value == ItemSystem.ItemRarity.LEGENDARY && !it.disabled) { Game2DKit.FrameGlint(p, fr, ix, iy, _glintTick); _glintOn = true; }
                    }
                    else
                    {
                        p.SubPane(ix, iy, 18, 18, Game2DKit.Off, Game2DKit.K5bGoldDim);
                        var ic = Game2DKit.ItemIcon(it.icon); if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                    }
                    nx = ix + 18 + (it.checkState.HasValue ? 3 : 5);
                }
                var nameCol = it.disabled ? (sel ? Game2DKit.Dim : Game2DKit.Faint) : (it.tone ?? Game2DKit.Ink);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(it.name ?? "", r.x + r.width - nx - 6 - (vw > 0 ? vw + 8 : 0)), nx, ty, nameCol);
            }
            // 詳細 (選んだ行 / フォーカス中タイルの説明。 括弧内キャップ注記は自動で淡色化)
            if (tileDetail) DrawTileDetail(p, d, items, x0, detailY, iw, tileDetailH);
            else if (detail)
            {
                p.Rect(x0, detailY - 3, iw, 1, Game2DKit.Faint);
                _termR.Clear();
                string selDesc = (_sel >= 0 && _sel < items.Count) ? ActiveModalDesc(items[_sel]) : null;
                if (!string.IsNullOrEmpty(selDesc))
                {
                    var dlines = Game2DJpFont.Lines(selDesc, iw - 4);
                    int dcnt = Mathf.Min(dlines.Count, JDetail);
                    var dmask = BuildCapDimMask(dlines, dcnt);
                    var warnCol = new Color32(242, 162, 108, 255);
                    bool inW = false;
                    for (int i = 0; i < dcnt; i++)
                    {
                        if (dlines[i].StartsWith("※")) inW = true;
                        DrawTermLineDimmed(p, dlines[i], x0 + 2, detailY + i * LH, inW ? warnCol : Game2DKit.Ink, Game2DKit.Dim, inW ? null : (dmask != null ? dmask[i] : null), _termR);
                    }
                }
            }
            PlateButtons(p, d, btnY);
            // 足元 (トーストが優先。 升目の窓は FinishTiles でオーバーレイ帯として描く)
            bool hasToast = _toast.Length > 0;
            string foot = hasToast ? _toast : d.footer;
            var toastFill = new Color32(0x36, 0x22, 0x12, 255);
            if (d.cards && d.bare)
            {
                if (!string.IsNullOrEmpty(foot))
                {
                    if (hasToast)
                    {
                        int tbh = Game2DJpFont.Cell + 4;
                        string clip = Game2DJpFont.Clip(foot, d.w - 52);
                        int tbw = Game2DJpFont.Width(clip) + 14, tbx = (d.w - tbw) / 2, tby = btnY - tbh - 1;
                        p.SubPane(tbx, tby, tbw, tbh, toastFill, Game2DKit.Amber);
                        Game2DJpFont.Draw(p, clip, tbx + 7, tby + TextDy(tbh), Game2DKit.Amber);
                    }
                    else
                    {
                        foot = Game2DJpFont.Clip(foot, d.w - 40);
                        Game2DJpFont.Draw(p, foot, (d.w - Game2DJpFont.Width(foot)) / 2, btnY - LH - 1, Game2DKit.Dim);
                    }
                }
            }
            else if (d.cards)      // カードの窓: 足元の場所はカードが使うので、 ボタンの左に出す (副題「残り N」「今の賽」と足元を 1 行に)
            {
                if (!hasToast) foot = string.IsNullOrEmpty(d.sub) ? d.footer : string.IsNullOrEmpty(d.footer) ? d.sub : d.sub + "  " + d.footer;
                int minBtnX = d.w - Inset;
                for (int i = 0; i < _btnR.Count && i < d.buttons.Count; i++)
                    if (!d.buttons[i].left && _btnR[i].width > 0 && _btnR[i].x < minBtnX) minBtnX = _btnR[i].x;
                int fw = minBtnX - x0 - 8;
                if (!string.IsNullOrEmpty(foot) && fw > 20)
                {
                    if (hasToast)
                    {
                        int tbh = 19, tby = btnY + (23 - tbh) / 2;
                        string clip = Game2DJpFont.Clip(foot, fw - 12);
                        int tbw = Mathf.Min(fw, Game2DJpFont.Width(clip) + 12);
                        p.SubPane(x0, tby, tbw, tbh, toastFill, Game2DKit.Amber);
                        Game2DJpFont.Draw(p, clip, x0 + 6, tby + TextDy(tbh), Game2DKit.Amber);
                    }
                    else
                    {
                        Game2DJpFont.Draw(p, Game2DJpFont.Clip(foot, fw), x0 + 2, btnY + TextDy(23), Game2DKit.Ink);
                    }
                }
            }
            else if (!d.tiles && !string.IsNullOrEmpty(foot))
            {
                if (hasToast)
                {
                    int tby = footY - 2;
                    int tbh = Mathf.Clamp(btnY - 1 - tby, Game2DJpFont.Cell + 2, Game2DJpFont.Cell + 4);
                    p.SubPane(x0, tby, iw, tbh, toastFill, Game2DKit.Amber);
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(foot, iw - 12), x0 + 6, tby + TextDy(tbh), Game2DKit.Amber);
                }
                else
                {
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(foot, iw - 4), x0 + 2, footY, Game2DKit.Dim);
                }
            }
            d.canvas?.DrawOverlay(p);
            DrawSellFx(p, d);
            DrawAdvice(p, d);
            if (d.tiles) { FinishTiles(p, items); return; }
            if (_confirm == null)
            {
                if (BtnTip(out var bTip, out var bAt)) ItemTip(p, bTip, bAt);
                if (HeadTip(out var hTip, out var hAt)) ItemTip(p, hTip, hAt);
            }
            if (_bagR.width > 0) Game2DNavExtras.DrawBagButton(p, _bagR.x, _bagR.y, _hoverBag);
            if (_statusR.width > 0) Game2DNavExtras.DrawStatusButton(p, _statusR.x, _statusR.y, _hoverStatus);
            if (HasAnySimpleDesc(d))
            {
                int dx = offerCards ? (_bagR.width > 0 ? _bagR.x + _bagR.width + 6 : 16) : (d.w - Inset - 52);
                int dy = offerCards ? 11 : (Inset - 5);
                DrawDescTogglePill(p, dx, dy, _hoverDescToggle, out _descToggleR);
            }
            if (d.cards) { FinishCards(p, d); return; }
            if (_confirm != null) { DimPixels(p, 0.45f); DrawConfirmOverlay(p, d.w, d.h); }
            else if (_termHover != null) TermText.Tip(p, _termHover, _termHoverAt, allowLeftClick: _hoverRow < 0 && _hoverBtn < 0 && _hoverTab < 0);
            p.Apply(_tex);
        }
    }
}
