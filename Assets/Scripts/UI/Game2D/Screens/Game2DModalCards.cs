using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 提示のカード (<see cref="ScreenDef.cards"/>) の絵と、 提示の動き (2026-12-06・作者の指定)。 <see cref="Game2DModal"/> の続き (partial)。
    /// <para><b>細かい字</b>: カードの窓だけ、 窓のテクスチャを 1 dot = <see cref="CardK"/> 画素 (GUI の RT と同じ細かさ・<see cref="Game2DGuiRt"/>) で作る。
    /// 枠・ボタンは今までどおり dot で描いてから <see cref="CardK"/> 倍に引き伸ばし、 その上にカードを画素の単位で描く。
    /// 名前は字の 1 ドット = 6 画素 (1.5 倍・1 行に入らない名前は 4 画素 = 等倍)、 説明は 3 画素 (0.75 倍)。 線・飾り・光・粒は全部 4 画素 (= 1 dot) の升目。</para>
    /// <para><b>見た目</b>: 絵の後ろの地・縁・名前の色・角の飾りがレアリティごと (銅 = 飾りなし / 銀 = 小さい角 / 金・伝説 = 大きい角 + 2 本線 / 伝説 = 星と枠の光)。
    /// 呪いは名前の下の赤い 1 行と内側の赤い線。 選んでいるカードは外側に後光 (ベタの帯を 5 段・角は丸く)。</para>
    /// <para><b>提示の動き</b>: 全部同じ裏面で左から落ちてくる (めくる番が来るまでレアリティは見せない) → 銅・銀はすぐめくる / 金は少しタメる / 伝説は長くタメる (周りが暗くなり、 震え、 粒が立ちのぼる)。
    /// 1 コマ = <see cref="CardTick"/> 秒。 押す・キーで全部めくった所へ飛ぶ。</para>
    /// </summary>
    public partial class Game2DModal
    {
        /// <summary>カードの窓のテクスチャの細かさ (1 dot の画素数)。</summary>
        public const int CardK = 4;
        private const int K = CardK;
        private const int CardWDots = 138, CardGapDots = 6;
        private const float CardTick = 0.04f, CardDelay = 0.22f;
        private static readonly int[] CardDrop = { -18, -9, -3, 1, 2, 0 };     // 落ちてくる時の縦のずれ (dot)
        private static readonly int[] HopBig = { -4, -2, 0, 1, 0 }, HopSmall = { -2, -1, 0 };
        private static readonly int[] SparkVx = { -4, 0, 0, 4 };
        private static readonly float[] GlowLv = { 1f, 0.55f, 0.32f, 0.17f, 0.07f };
        private static readonly Color32 CardBody = new Color32(38, 42, 40, 255), CardBodySel = new Color32(46, 51, 48, 255), CurseRed = new Color32(216, 74, 74, 255),
            HaloCol = new Color32(255, 255, 206, 255), FlashCol = new Color32(255, 255, 235, 255), BackCol = new Color32(0x8b, 0x7a, 0x60, 255), DimCol = new Color32(6, 6, 10, 255);

        private KitPix _hi;
        private readonly List<KitPix> _faceBuf = new List<KitPix>();
        private bool _cardAnim; private float _cardT0; private int _cardTick, _cardEnd; private string _cardSig; private int[] _cardRv = new int[0];
        private struct Spark { public int t0, life, size; public float x, y, vx, vy, drag; public Color32 col; }
        private readonly List<Spark> _sparks = new List<Spark>();

        /// <summary>カード 1 枚の色と飾り。 tier = 提示のタメ (0 = すぐ / 1 = 金 / 2 = 伝説以上)。</summary>
        private struct CardLook { public Color32 edge, edge2, head, name; public int orn, tier; public bool dbl, stars; }

        private static CardLook LookOf(ModalItem it)
        {
            if (it.rarity.HasValue)
                switch (it.rarity.Value)
                {
                    case ItemSystem.ItemRarity.BRONZE: return new CardLook { edge = new Color32(168, 112, 68, 255), head = new Color32(64, 47, 36, 255), name = new Color32(216, 156, 104, 255) };
                    case ItemSystem.ItemRarity.SILVER: return new CardLook { edge = SilverEdge, head = new Color32(50, 59, 66, 255), name = new Color32(212, 224, 232, 255), orn = 3 };
                    case ItemSystem.ItemRarity.GOLD: return new CardLook { edge = GoldEdge, edge2 = new Color32(134, 105, 38, 255), head = new Color32(74, 59, 24, 255), name = new Color32(242, 200, 80, 255), orn = 6, dbl = true, tier = 1 };
                    default: return new CardLook { edge = new Color32(216, 122, 240, 255), edge2 = new Color32(129, 73, 144, 255), head = new Color32(60, 33, 74, 255), name = new Color32(232, 156, 255, 255), orn = 6, dbl = true, stars = true, tier = 2 };
                }
            return new CardLook { edge = it.artWide != null && it.tone.HasValue ? it.tone.Value : Game2DKit.Dim, head = Game2DKit.Off, name = it.tone ?? Game2DKit.Ink };
        }

        private static void CardLayout(ScreenDef d, out int n, out int cw, out int sx, out int top, out int h)
        {
            if (d.chest) { n = Mathf.Min(d.Items.Count, 1); cw = ChestIcon; sx = (d.w - cw) / 2; top = 96; h = ChestIcon; return; }      // 宝箱: 品の絵だけを箱の上に (静止後に品名を 1 行常設・詳細は吹き出し)
            n = Mathf.Min(d.Items.Count, 4); int iw = d.w - 2 * Inset;
            cw = Mathf.Min(CardWDots, (iw - (Mathf.Max(1, n) - 1) * CardGapDots) / Mathf.Max(1, n));
            sx = Inset + (iw - (n * cw + (n - 1) * CardGapDots)) / 2;
            top = Inset - 2 + (!string.IsNullOrEmpty(d.note) ? 16 : 0);
            h = d.h - Inset - 22 - 6 - top;
        }

        /// <summary>窓のテクスチャの細かさ (カードの窓だけ <see cref="CardK"/>)。</summary>
        private static int TexK(ScreenDef d) => d != null && d.jp && (d.cards || d.tiles) ? CardK : 1;      // 店の升目 (tiles) も絵を細かい画素で描く (ArtHi・2026-12-06)

        // ── 提示の動き ──

        /// <summary>提示の動きを始める。 fresh = 窓を開いた時 (窓が入ってくる間だけ待つ)。 中身が同じ差し替え (Replace) では始め直さない。</summary>
        private void CardAnimStart(ScreenDef d, bool fresh)
        {
            if (d == null || !d.jp || !d.cards) { _cardAnim = false; _cardSig = null; return; }
            var sb = new System.Text.StringBuilder();
            foreach (var it in d.Items) sb.Append(it.name).Append('|').Append(it.icon).Append('|');
            string sig = sb.ToString();
            if (!fresh && sig == _cardSig) return;
            _cardSig = sig; _sparks.Clear(); _coins.Clear();
            _chestSfxLand = _chestSfxUp = _chestSfxOpen = false;
            CardLayout(d, out int n, out int cw, out int sx, out int top, out int h);
            _cardRv = new int[n]; int end = 0; var rng = new System.Random(sig.GetHashCode());
            // 宝箱: 箱が落ちる (6) → タメ (レアリティで長さが変わる) → 少し開く (2) → 開いて札が上がる。 タメは箱が受け持つので、 札はすぐめくる
            _cardLead = 0;
            if (d.chest && n > 0)
            {
                int tier = LookOf(d.Items[0]).tier; var vr = new System.Random(); double dr = vr.NextDouble();      // 見せ方のくじは画面だけのもの (ゲームの乱数は使わない)
                // タメの見せ方: 伝説だけ: 50% は初めから紫の長いタメ (3)。 残りが偽装で、 25% が金から化ける (2)・12.5% が金のまま (1)・12.5% がタメなし (0)。 化けない偽装は、 開いた時に本当のレアリティが出る
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                int ht = _chestHold = QaChestHold >= 0 && tier == 2 ? QaChestHold : tier == 2 ? (dr < 0.5 ? 3 : dr < 0.75 ? 2 : dr < 0.875 ? 1 : 0) : tier;
#else
                int ht = _chestHold = tier == 2 ? (dr < 0.5 ? 3 : dr < 0.75 ? 2 : dr < 0.875 ? 1 : 0) : tier;
#endif
                int holdC = ht == 3 ? 34 : ht == 2 ? ChestFake + 2 + 26 : ht == 1 ? ChestFake : 8;
                // タメなしの箱の薄い光の色: 銅か銀。 偽装の時はどちらかをくじで選ぶ
                _chestGlow = ht < tier ? (vr.Next(2) == 0 ? HaloBronze : SilverEdge) : d.Items[0].rarity == ItemSystem.ItemRarity.BRONZE ? HaloBronze : LookOf(d.Items[0]).edge; _cardLead = CardDrop.Length + holdC + 2;
                var cr = ChestRect(d); var edge = LookOf(d.Items[0]).edge;
                if (ht > 0) for (int f = CardDrop.Length; f < CardDrop.Length + holdC; f++)
                {
                    bool fake = ht == 2 && f < ChestUp;      // 伝説: 金のふりをしている間は、 粒の数も色も金と同じ
                    float pp = ht == 2 ? (fake ? (f - CardDrop.Length) / (float)ChestFake : (f - ChestUp) / (float)(CardDrop.Length + holdC - ChestUp)) : (f - CardDrop.Length) / (float)holdC; int cnt = fake && f >= ChestUp - 2 ? 0 : ht == 2 && !fake ? 2 + (int)(pp * 4f) : ht == 3 ? 1 + (int)(pp * 4f) : pp > 0.3f ? 1 : 0;
                    for (int k = 0; k < cnt; k++) { Perim(rng, cr, out float x, out float y); _sparks.Add(new Spark { t0 = f, x = x, y = y, vx = SparkVx[rng.Next(4)], vy = -(8 + rng.Next(3) * 4), life = 7 + rng.Next(5), size = ChestPx, col = fake || ht == 1 ? GoldEdge : edge, drag = 1f }); }
                }
                if (ht == 2) for (int k = 0; k < 72; k++)      // 伝説へ化ける瞬間: 金の殻が割れて、 箱のふちから金と紫の粒が四方へ弾ける
                {
                    Perim(rng, cr, out float x, out float y); float dx = x - (cr.x + cr.width / 2f), dy = y - (cr.y + cr.height / 2f), len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy)), sp = 30f + (float)rng.NextDouble() * 80f;
                    _sparks.Add(new Spark { t0 = ChestUp, x = x, y = y, vx = dx / len * sp, vy = dy / len * sp, life = 8 + rng.Next(12), size = ChestPx, col = k % 4 == 0 ? FlashCol : k % 4 == 1 ? GoldEdge : edge, drag = 0.82f });
                }
                if (ht == 2) for (int f = ChestUp + UpHop.Length; f < CardDrop.Length + holdC - 6; f++) for (int k = 0; k < 3; k++)      // 化けたあとのタメ: まわりから箱へ粒が吸い込まれる
                {
                    float a = (float)rng.NextDouble() * 6.2832f, R = (50 + rng.Next(40)) * K, cx = cr.x + cr.width / 2f, cy = cr.y + cr.height / 2f;
                    _sparks.Add(new Spark { t0 = f, x = cx + Mathf.Cos(a) * R, y = cy + Mathf.Sin(a) * R, vx = -Mathf.Cos(a) * R / 9f, vy = -Mathf.Sin(a) * R / 9f, life = 8, size = ChestPx, col = k == 0 ? FlashCol : edge, drag = 1f });
                }
                if (ht < tier) for (int k = 0; k < 16; k++)      // 化けない偽装: 開きかけた一瞬に、 本当のレアリティの色の粒が箱のふちから弾ける
                {
                    Perim(rng, cr, out float x, out float y); float dx = x - (cr.x + cr.width / 2f), dy = y - (cr.y + cr.height / 2f), len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy)), sp = 24f + (float)rng.NextDouble() * 40f;
                    _sparks.Add(new Spark { t0 = CardDrop.Length + holdC, x = x, y = y, vx = dx / len * sp, vy = dy / len * sp, life = 6 + rng.Next(6), size = ChestPx, col = k % 4 == 0 ? FlashCol : edge, drag = 0.82f });
                }
                for (int k = 0; k < 6; k++)      // 着地の土ぼこり: 箱の両脇から床に沿って散る
                { bool l = k % 2 == 0; _sparks.Add(new Spark { t0 = 3, x = l ? cr.x : cr.xMax, y = cr.yMax - ChestPx, vx = (l ? -1 : 1) * (10 + rng.Next(5) * 4), vy = -rng.Next(3) * 4, life = 5 + rng.Next(4), size = ChestPx, col = Game2DKit.Dim, drag = 0.78f }); }
                int burstC = tier == 2 ? 80 : tier == 1 ? 24 : 10;
                for (int k = 0; k < burstC; k++)      // 開いた瞬間: 口から上へ扇に噴き出す
                {
                    float a = ((float)rng.NextDouble() - 0.5f) * (tier == 2 ? 3f : 2.2f), sp = 26f + (float)rng.NextDouble() * (tier == 2 ? 84f : tier == 1 ? 42f : 30f);
                    _sparks.Add(new Spark { t0 = _cardLead, x = cr.x + cr.width * (0.2f + 0.6f * (float)rng.NextDouble()), y = cr.y, vx = Mathf.Sin(a) * sp, vy = -Mathf.Cos(a) * sp, life = 7 + rng.Next(tier == 2 ? 18 : tier == 1 ? 10 : 7), size = ChestPx, col = k % 3 == 0 ? Game2DKit.Gold : tier > 0 ? edge : Game2DKit.Gold, drag = 0.84f });
                }
                if (tier > 0)      // 金以上: 品が止まったあとも、 まわりで粒がまたたく
                {
                    for (int f = _cardLead + 6; f < _cardLead + (tier == 2 ? 60 : 32); f += tier == 2 ? 1 : 2) for (int m = 0; m < (tier == 2 ? 2 : 1); m++)
                        _sparks.Add(new Spark { t0 = f, x = (sx - 14 + rng.Next(cw + 28)) * K, y = (top - 14 + rng.Next(h + 28)) * K, vx = 0, vy = -4, life = 5 + rng.Next(3), size = ChestPx, col = edge, drag = 1f });
                    end = _cardLead + (tier == 2 ? 60 : 32);
                }
                int coinN = Mathf.Min(ChestGoldOf(d), 12);      // 金が入っていた箱: 開いた瞬間に、 金額ぶん (12 枚まで) の硬貨がいっせいに飛び出す
                for (int k = 0; k < coinN; k++)
                    _coins.Add(new Coin { x = d.w / 2 - 3 + rng.Next(-9, 10), y = ChestBottom - 36, vx = (1.2f + (float)rng.NextDouble() * 4.3f) * (k % 2 == 1 ? 1 : -1), vy = -(6.5f + (float)rng.NextDouble() * 4f),
                        ph = (float)rng.NextDouble() * 6.2832f, spin = (0.8f + (float)rng.NextDouble() * 2.6f) * (rng.Next(2) == 0 ? -1 : 1), th = (float)rng.NextDouble() * 6.2832f, thv = ((float)rng.NextDouble() - 0.5f) * 5f, gl = (float)rng.NextDouble() * 6.2832f });
                if (coinN > 0) end = Mathf.Max(end, _cardLead + 34);
            }
            for (int i = 0; i < n; i++)
            {
                var lk = LookOf(d.Items[i]);
                int st = i * 3 + _cardLead + (d.chest ? 0 : CardDrop.Length), hold = d.chest ? 2 : lk.tier == 2 ? 34 : lk.tier == 1 ? 13 : 2, rv = st + hold;      // 宝箱: 品は開いた 4 コマ後に止まる (rv + 2)
                _cardRv[i] = rv;
                var r = new RectInt((sx + i * (cw + CardGapDots)) * K, top * K, cw * K, h * K);
                if (lk.tier > 0 || d.chest)
                {
                    for (int f = st; f < rv; f++)          // タメの間、 縁から立ちのぼる粒
                    {
                        float p = (f - st) / (float)hold; int cnt = lk.tier == 2 ? 1 + (int)(p * 5f) : p > 0.3f ? 1 : 0;
                        for (int k = 0; k < cnt; k++)
                        {
                            Perim(rng, r, out float x, out float y);
                            _sparks.Add(new Spark { t0 = f, x = x, y = y, vx = SparkVx[rng.Next(4)], vy = -(8 + rng.Next(3) * 4), life = 7 + rng.Next(5), size = d.chest ? ChestPx : K, col = lk.edge, drag = 1f });
                        }
                    }
                    int burst = d.chest ? (lk.tier == 2 ? 44 : lk.tier == 1 ? 12 : 6) : lk.tier == 2 ? 46 : 16; float cx = r.x + r.width / 2f, cy = r.y + r.height / 2f;
                    for (int k = 0; k < burst; k++)      // めくった瞬間に弾ける粒
                    {
                        Perim(rng, r, out float x, out float y);
                        float dx = x - cx, dy = y - cy, len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy)), sp = lk.tier == 2 ? 28f + (float)rng.NextDouble() * 36f : 16f + (float)rng.NextDouble() * 16f;
                        _sparks.Add(new Spark { t0 = rv + 2, x = x, y = y, vx = dx / len * sp, vy = dy / len * sp, life = lk.tier == 2 ? 10 + rng.Next(8) : 7 + rng.Next(4), size = d.chest ? ChestPx : lk.tier == 2 && rng.Next(5) < 2 ? 2 * K : K, col = lk.edge, drag = 0.82f });
                    }
                }
                end = Mathf.Max(end, rv + 5 + (lk.tier == 2 ? 20 : lk.tier == 1 ? 10 : 3));
            }
            _cardEnd = end + 6;      // 最後の 6 コマで、 選んでいるカードの後光が育つ
            _cardAnim = n > 0; _cardT0 = Time.unscaledTime + (fresh ? CardDelay : 0.05f); _cardTick = int.MinValue; _dirty = true;
        }

        private Color32 _chestGlow;
        private int _cardLead, _chestHold;      // _chestHold = タメの見せ方 (0 = なし / 1 = 金 / 2 = 金から伝説へ化ける / 3 = 初めから紫)。 本当のレアリティより低いことがある
        private bool _chestSfxLand, _chestSfxUp, _chestSfxOpen;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>目視の確認用: タメの見せ方を決め打ちする (-1 = くじ)。</summary>
        public static int QaChestHold = -1;
#endif
        private const int ChestCx = 240, ChestBottom = 225, ChestScale = 3, ChestIcon = 48, ChestPx = ChestScale * K;      // ChestPx = 箱・品の絵の 1 画素 (3 dot)。 粒・後光・柱もこの粒の大きさで描く
        /// <summary>閉じた箱の位置 (画素)。</summary>
        private static RectInt ChestRect(ScreenDef d)
        {
            var s = Game2DKit.Art("chest_closed"); int w = (s != null ? s.w : 26) * ChestScale, h = (s != null ? s.h : 15) * ChestScale;
            return new RectInt((d.w / 2 - w / 2) * K, (ChestBottom - h) * K, w * K, h * K);
        }

        private static readonly int[] ChestHop = { -5, -2, 0, 1, 0 }, ChestBeamW = { 16, 12, 8, 6, 4 }, RisePct = { 50, 80, 96, 104, 100 };
        /// <summary>宝箱 (品の後ろ): 落ちる (着地で土ぼこり) → タメ (終わりの 5 コマは震える・伝説は後半ずっと) → 少し開いて沈む → 跳ねて開く + 画面の上まで届く太い光の柱。
        /// 柱は細くなりながら消える。 開いたら箱の右に入っていた金。</summary>
        private void DrawChest(KitPix hp, ScreenDef d, int tick, int tier, int cardBottomDots)
        {
            bool done = tick == int.MaxValue; if (!done && tick < 0) return;
            int holdEnd = _cardLead - 2; string st = done || tick >= _cardLead ? "open" : tick >= holdEnd || (_chestHold == 2 && tick >= ChestUp - 2 && tick < ChestUp) ? "ajar" : "closed";      // 伝説: 金なら開く所で、 いったん開きかける
            var s = Game2DKit.Art("chest_" + st); if (s == null) return;
            int w = s.w * ChestScale, h = s.h * ChestScale, x = d.w / 2 - w / 2, y = ChestBottom - h;
            int k = done ? 99 : tick - _cardLead;
            if (!done && tick < CardDrop.Length) y += CardDrop[tick];
            if (!done) { x += ChestJit(tick, _chestHold, holdEnd); if (_chestHold == 2 && tick >= ChestUp && tick < ChestUp + UpHop.Length) y += UpHop[tick - ChestUp]; }      // 伝説へ化ける瞬間に箱が跳ね上がる
            if (!done && (tick >= holdEnd || (_chestHold == 2 && tick >= ChestUp - 2 && tick < ChestUp)) && k < 0) y += 1;                      // 開く前に 1 dot 沈む
            if (k >= 0 && k < ChestHop.Length) y += ChestHop[k];               // 開いた勢いで跳ねる
            float ba = 0.9f - (tier == 2 ? 0.035f : tier == 1 ? 0.07f : 0.1f) * k;
            if (k >= 0 && ba > 0.08f)      // 光の柱: 画面の上まで。 初めは太く、 細くなりながら消える (残さない)。 太さは絵の画素 (3 dot) の偶数倍
            {
                int bwPx = ((k < ChestBeamW.Length ? ChestBeamW[k] : 4) * (tier == 2 ? 5 : tier == 1 ? 3 : 2) / 2) & ~1, bx = d.w / 2 - bwPx / 2 * ChestScale;
                var bc = tier > 0 ? Mix(FlashCol, LookOf(d.Items[0]).edge, Mathf.Min(0.6f, 0.15f * k)) : FlashCol;      // 金以上: 柱が白からレアリティの色へ
                int yEnd = (y + 2 * ChestScale) * K;
                for (int i = 0; i < bwPx; i++)
                {
                    float e = i == 0 || i == bwPx - 1 ? 0.5f : 1f; int X0 = (bx + i * ChestScale) * K;      // 柱の縁は 1 画素ぶん薄い
                    for (int Y = 0; Y < yEnd; Y += K) for (int X = X0; X < X0 + ChestPx; X += K) hp.Rect(X, Y, K, K, Mix(hp.px[(hp.h - 1 - Y) * hp.w + X], bc, ba * e));
                }
            }
            hp.Sprite(s, x * K, y * K, w * K, h * K);
            int gold = ChestGoldOf(d);      // 金額は、 開いてから 1 コマに 1 ずつ上がっていく
            if (k >= 4 && gold > 0) TextK(hp, "+" + Mathf.Min(gold, k - 3) + "G", (d.w / 2 + w / 2 + 8) * K, (ChestBottom - 20) * K, 4, Game2DKit.Gold);
            else if (k >= 0 && gold == 0 && !string.IsNullOrEmpty(d.chestGold)) TextK(hp, d.chestGold, (d.w / 2 + w / 2 + 8) * K, (ChestBottom - 20) * K, 4, Game2DKit.Gold);
        }

        // ── 宝箱の金: 硬貨が回りながら飛び出して、 床で止まらずに画面の下へ落ちていく。 絵と回り方は昔の GOLD の入れ物 (docs/design/gui/coin_gui.png・gui-gold-pot.html の coinFrame) ──
        private struct Coin { public float x, y, vx, vy, ph, spin, th, thv, gl; }      // 位置と速さは dot・1 コマあたり
        private readonly List<Coin> _coins = new List<Coin>();
        private const int CoinN = 7; private const float CoinScale = 5f / 7f, CoinGrav = 0.9f;      // 7 マスの絵を 5 マス (15 dot) で描く
        private static readonly uint[] CoinArt =
        {
            0, 0, 0x42250a, 0x42250a, 0x42250a, 0, 0,
            0, 0x411b02, 0xfffde4, 0xfffde4, 0xfefbbc, 0x321a06, 0,
            0x411b02, 0xfffde4, 0xfefbbc, 0xf8d94e, 0xe9d385, 0xfefbbc, 0x7a461a,
            0x411b02, 0xfefbbc, 0xf8d94e, 0xf8d94e, 0xf8d94e, 0xe9d385, 0x7a461a,
            0x411b02, 0xfefbbc, 0xe9d385, 0xf8d94e, 0xf8d94e, 0xfefbbc, 0xc2692d,
            0, 0x7a461a, 0xe9d385, 0xe9d385, 0xfefbbc, 0xc2692d, 0,
            0, 0, 0x7a461a, 0x7a461a, 0xc2692d, 0, 0,
        };
        private static Vector3 _coinMean; private static bool _coinMeanSet;
        private static int ChestGoldOf(ScreenDef d) => d.chestGold != null && int.TryParse(d.chestGold.Trim('+', 'G'), out int g) ? g : 0;

        private static Color32 CoinAdj(Vector3 c, float k)      // コントラスト (平均の色から k 倍) のあとに彩度 1.35 倍
        {
            var a = _coinMean + (c - _coinMean) * k; a = new Vector3(Mathf.Clamp(a.x, 0, 255), Mathf.Clamp(a.y, 0, 255), Mathf.Clamp(a.z, 0, 255));
            float l = 0.299f * a.x + 0.587f * a.y + 0.114f * a.z; a = new Vector3(l, l, l) + (a - new Vector3(l, l, l)) * 1.35f;
            return new Color32((byte)Mathf.Clamp(a.x, 0, 255), (byte)Mathf.Clamp(a.y, 0, 255), (byte)Mathf.Clamp(a.z, 0, 255), 255);
        }

        /// <summary>回る硬貨を 1 枚描く (cx, cy = 硬貨の中心のマスの左上・画素)。 短軸を |cos| で縮め、 裏は暗く、 横を向くと縁の厚みが見え、 半周ごとに 1 回きらっと光る。</summary>
        private static void DrawCoin(KitPix hp, int cx, int cy, float ph, float theta, float gl)
        {
            if (!_coinMeanSet) { int m = 0; foreach (uint v in CoinArt) if (v != 0) { _coinMean += new Vector3(v >> 16 & 255, v >> 8 & 255, v & 255); m++; } _coinMean /= m; _coinMeanSet = true; }
            float c = Mathf.Cos(ph), wd = Mathf.Max(0.18f, Mathf.Abs(c)); bool back = c < 0; float lean = Mathf.Sin(ph) * (back ? -1 : 1), thick = 0.18f * CoinN * CoinScale;
            float kk = 0.85f + 0.75f * Mathf.Pow(0.5f + 0.5f * Mathf.Cos(2 * ph + gl), 4);
            float ct = Mathf.Cos(-theta), st = Mathf.Sin(-theta), ux = Mathf.Cos(theta), uy = Mathf.Sin(theta);
            float o = thick / 2 * lean, span = 2 * Mathf.Abs(o); int K2 = Mathf.CeilToInt(span), sgn = o >= 0 ? 1 : -1;
            for (int pass = K2; pass >= 0; pass--)      // 縁 (奥から手前へ) → 見えている面
            {
                float off = pass == 0 ? o : o - sgn * Mathf.Min(span, pass); var rim = CoinAdj(_coinMean * (pass == K2 ? 0.5f : 0.62f), kk);
                for (int dy = -5; dy <= 5; dy++) for (int dx = -5; dx <= 5; dx++)
                {
                    float u = dx * ct - dy * st, v = dx * st + dy * ct;
                    int sx = Mathf.RoundToInt(3 + (back ? -1 : 1) * u / (wd * CoinScale)), sy = Mathf.RoundToInt(3 + v / CoinScale);
                    if (sx < 0 || sy < 0 || sx >= CoinN || sy >= CoinN) continue; uint a = CoinArt[sy * CoinN + sx]; if (a == 0) continue;
                    int X = cx + Mathf.RoundToInt(dx + ux * off) * ChestPx, Y = cy + Mathf.RoundToInt(dy + uy * off) * ChestPx;
                    if (X < 0 || Y < 0 || X + ChestPx > hp.w || Y + ChestPx > hp.h) continue;
                    hp.Rect(X, Y, ChestPx, ChestPx, pass > 0 ? rim : CoinAdj(new Vector3(a >> 16 & 255, a >> 8 & 255, a & 255) * (back ? 0.85f : 1f), kk));
                }
            }
        }

        private void DrawCoins(KitPix hp, int tick)
        {
            if (tick == int.MaxValue) return; int life = tick - _cardLead; if (life < 0) return;
            foreach (var c in _coins)
            {
                float x = c.x + c.vx * life, y = c.y + c.vy * life + CoinGrav * 0.5f * life * (life + 1), t = life * CardTick;
                DrawCoin(hp, (int)x / ChestScale * ChestPx, (int)y / ChestScale * ChestPx, c.ph + t * c.spin * 6.2832f, c.th + c.thv * t, c.gl);
            }
        }

        /// <summary>箱から出た品: 白い影のまま口から飛び出し (4 コマ・行き過ぎて戻る)、 止まった所で色がつく。 レアリティは絵の形に沿った後光の色
        /// (止まった瞬間は白く光り、 次のコマから色)。</summary>
        private void DrawChestItem(KitPix hp, ScreenDef d, int tick, ModalItem it, int top)
        {
            bool done = tick == int.MaxValue; int k = done ? 99 : tick - _cardLead; if (k < 0) return;
            int from = ChestBottom - ChestIcon, y = from + (top - from) * RisePct[Mathf.Min(k, RisePct.Length - 1)] / 100, x = d.w / 2 - ChestIcon / 2;
            var ic = it.art18 == null && it.icon != null ? Game2DKit.ItemIcon(it.icon) : null; bool white = k < 3;
            if (!white)
            {
                int iw = ic != null ? ic.w : 16, ih = ic != null ? ic.h : 16;
                Halo(hp, HaloOf(it.icon ?? "", ic, iw, ih), x, y, iw, ih, ChestIcon / iw, k < 5 ? FlashCol : it.rarity == ItemSystem.ItemRarity.BRONZE ? HaloBronze : it.rarity == ItemSystem.ItemRarity.GOLD ? HaloGold : it.rarity == ItemSystem.ItemRarity.LEGENDARY ? HaloLegend : LookOf(it).edge, HaloLv.Length, it.rarity == ItemSystem.ItemRarity.GOLD ? 1.35f : it.rarity == ItemSystem.ItemRarity.LEGENDARY ? 1.6f : 1f, HaloItemLv);      // 品の後光は鋭く落とす (絵に接する 1 画素がいちばん濃く、 その外はすぐ薄い)
            }
            int x0 = x * K, y0 = y * K, S = ChestIcon * K;
            if (it.art18 != null) { int u = S / 18, o = (S - u * 18) / 2; for (int n = 0; n < 18 * 18; n++) hp.Rect(x0 + o + (n % 18) * u, y0 + o + (n / 18) * u, u, u, white ? FlashCol : it.art18[n]); }
            else if (ic != null && !white) hp.Sprite(ic, x0, y0, S, S);
            else if (ic != null) { int u = S / ic.w; for (int j = 0; j < ic.h; j++) for (int i = 0; i < ic.w; i++) if (ic.px[j * ic.w + i].a >= 128) hp.Rect(x0 + i * u, y0 + j * u, u, u, FlashCol); }
            // 品静止後: 品名 1 行をレアリティ色で常設表示 (呪いがある時はその直上に呪い警告を重ねずに配置)
            bool settled = done || k >= RisePct.Length - 1;
            int nameTopY = top - HaloR * ChestScale;
            if (settled && !string.IsNullOrEmpty(it.name))
            {
                var lk = LookOf(it);
                string ntxt = Game2DJpFont.Clip(it.name, d.w - 32);
                int nw = Game2DJpFont.Width(ntxt), bw = nw + 12, bh = Game2DJpFont.Cell + 6;
                int bx = (d.w - bw) / 2, by = Mathf.Max(32, top - HaloR * ChestScale - bh - 4);
                hp.Rect(bx * K, by * K, bw * K, bh * K, Game2DKit.Dark);
                Outline(hp, bx * K, by * K, bw * K, bh * K, lk.edge);
                TextK(hp, ntxt, (bx + 6) * K, (by + 3) * K, K, lk.name);
                nameTopY = by;
            }
            // 〈呪物の賽〉の呪い表示: 宝箱画面ではカード面を描かないため、品名の上部に赤字の呪い警告を常時描画する（ホバー時の ItemTip でも併記）
            if (!white && !string.IsNullOrEmpty(it.curse))
            {
                string ctxt = Game2DJpFont.Clip(it.curse, d.w - 32);
                int tw = Game2DJpFont.Width(ctxt), bw = tw + 12, bh = Game2DJpFont.Cell + 6;
                int bx = (d.w - bw) / 2, by = Mathf.Max(30, nameTopY - bh - 3);
                hp.Rect(bx * K, by * K, bw * K, bh * K, Game2DKit.Dark);
                Outline(hp, bx * K, by * K, bw * K, bh * K, CurseRed);
                TextK(hp, ctxt, (bx + 6) * K, (by + 3) * K, K, CurseRed);
            }
        }

        private const int HaloR = 4; private static readonly float[] HaloLv = { 0.92f, 0.64f, 0.36f, 0.16f }, HaloWhite = { 0.5f, 0.2f, 0f, 0f }, HaloItemLv = { 0.55f, 0.2f, 0.06f };
        private static readonly Color32 GoldEdge = new Color32(224, 176, 64, 255), SilverEdge = new Color32(180, 192, 200, 255);
        private const int ChestFake = 18;      // 金のタメの長さ。 伝説の箱は、 ここまで金のふりをする
        /// <summary>タメの間の箱の横ぶれ。 開く直前の 5 コマ。 伝説は、 金のふりの終わりの 5 コマと、 化けたあと開くまでずっと (終わりは大きく)。</summary>
        private static int ChestUp => CardDrop.Length + ChestFake + 2;      // 伝説が化けるコマ = 金なら開くコマ
        private static readonly int[] UpHop = { -9, -12, -8, -3, 0, 1 };
        private static int ChestJit(int tick, int tier, int holdEnd)
        {
            int up = ChestUp, sgn = tick % 2 == 1 ? 1 : -1;
            if (tick >= holdEnd) return 0;
            if (tier == 2 && tick < up) return tick >= up - 7 && tick < up - 2 ? sgn : 0;      // 金と同じ: 開きかける前の 5 コマ
            if (tier == 2) return tick < up + UpHop.Length ? 0 : sgn * (tick >= holdEnd - 8 ? 3 : 2);
            if (tier == 3) return tick >= holdEnd - 5 || tick - CardDrop.Length > (holdEnd - CardDrop.Length) / 2 ? sgn * (tick >= holdEnd - 8 ? 2 : 1) : 0;      // 初めから紫: タメの後半ずっと震える
            return tick >= holdEnd - 5 ? sgn : 0;
        }
        private static void Ring(KitPix hp, int cx, int cy, int r, Color32 col, float a)      // 衝撃の輪 (絵の画素の大きさの点で描く)
        {
            int n = Mathf.Max(8, (int)(6.3f * r / ChestPx)), lx = -1, ly = -1;
            for (int i = 0; i < n; i++)
            {
                float t = i * 6.2832f / n; int X = (cx + (int)(Mathf.Cos(t) * r)) / ChestPx * ChestPx, Y = (cy + (int)(Mathf.Sin(t) * r)) / ChestPx * ChestPx;
                if ((X == lx && Y == ly) || X < 0 || Y < 0 || X + ChestPx > hp.w || Y + ChestPx > hp.h) continue;
                lx = X; ly = Y;
                for (int yy = Y; yy < Y + ChestPx; yy += K) for (int xx = X; xx < X + ChestPx; xx += K) hp.Rect(xx, yy, K, K, Mix(hp.px[(hp.h - 1 - yy) * hp.w + xx], col, a));
            }
        }
        private static readonly Color32 HaloLegend = new Color32(236, 150, 255, 255);      // 伝説の後光: 札の縁の色より明るい紫
        private static readonly Color32 HaloGold = new Color32(255, 230, 120, 255);      // 金の後光: 札の縁の色より明るい金
        private static readonly Color32 HaloBronze = new Color32(222, 118, 44, 255);      // 銅の後光: 札の縁の色 (くすんだ茶) だと暗い地に沈むので、 彩度を上げた色      // 内側の段ほど濃く、 白に寄せる (暗い地に沈まないように)
        private static readonly Dictionary<string, byte[]> _haloCache = new Dictionary<string, byte[]>();
        /// <summary>後光の段の地図 (絵の画素の単位・絵 w×h の外側 <see cref="HaloR"/> 画素まで): 絵の不透明な所からの距離 1 画素ごとに 1 段。 255 = 塗らない (絵の中・遠い所)。 絵が無ければ四角を形とみなす。</summary>
        private static byte[] HaloOf(string key, KitSrc ic, int w, int h)
        {
            if (_haloCache.TryGetValue(key, out var m)) return m;
            int hw = w + 2 * HaloR, hh = h + 2 * HaloR; m = new byte[hw * hh]; var solid = new bool[w * h];
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) solid[j * w + i] = ic == null || ic.px[j * ic.w + i].a >= 128;
            for (int j = 0; j < hh; j++) for (int i = 0; i < hw; i++)
            {
                int px = i - HaloR, py = j - HaloR, best = int.MaxValue;
                if (px >= 0 && py >= 0 && px < w && py < h && solid[py * w + px]) { m[j * hw + i] = 255; continue; }
                for (int v = Mathf.Max(0, py - HaloR); v <= Mathf.Min(h - 1, py + HaloR); v++) for (int u = Mathf.Max(0, px - HaloR); u <= Mathf.Min(w - 1, px + HaloR); u++)
                    if (solid[v * w + u]) best = Mathf.Min(best, (u - px) * (u - px) + (v - py) * (v - py));
                int dist = best == int.MaxValue ? 99 : Mathf.RoundToInt(Mathf.Sqrt(best));
                m[j * hw + i] = dist > HaloR ? (byte)255 : (byte)(dist - 1);
            }
            _haloCache[key] = m; return m;
        }

        /// <summary>絵 (左上 x, y は dot・大きさ w×h は絵の画素・1 画素 = unit dot) の形に沿った後光を、 内側から bands 段だけ描く。 絵と同じ粒の大きさになる。 gain = 濃さの倍率。</summary>
        private static void Halo(KitPix hp, byte[] halo, int x, int y, int w, int h, int unit, Color32 col, int bands, float gain, float[] lv = null)
        {
            int hw = w + 2 * HaloR, hh = h + 2 * HaloR, U = unit * K; lv = lv ?? HaloLv; bands = Mathf.Min(bands, lv.Length);
            for (int j = 0; j < hh; j++) for (int i = 0; i < hw; i++)
            {
                int b = halo[j * hw + i]; if (b >= bands) continue;
                int X0 = (x + (i - HaloR) * unit) * K, Y0 = (y + (j - HaloR) * unit) * K; if (X0 < 0 || Y0 < 0 || X0 + U > hp.w || Y0 + U > hp.h) continue;
                float t = Mathf.Min(1f, lv[b] * gain); var bc = lv == HaloLv ? Mix(col, FlashCol, HaloWhite[b]) : col;      // 品の後光は白に寄せない (品の絵より明るくしない)
                for (int Y = Y0; Y < Y0 + U; Y += K) for (int X = X0; X < X0 + U; X += K) { var under = hp.px[(hp.h - 1 - Y) * hp.w + X]; if (under.a != 0) hp.Rect(X, Y, K, K, Mix(under, bc, t)); }
            }
        }

        private static void Perim(System.Random rng, RectInt r, out float x, out float y)
        {
            float s = (float)rng.NextDouble() * (2 * r.width + 2 * r.height);
            if (s < r.width) { x = r.x + s; y = r.y; return; }
            s -= r.width; if (s < r.height) { x = r.x + r.width; y = r.y + s; return; }
            s -= r.height; if (s < r.width) { x = r.x + s; y = r.y + r.height; return; }
            x = r.x; y = r.y + s - r.width;
        }

        /// <summary>提示の動きを 1 フレーム進める (Update から)。 戻り値 = このフレームの押下を動きの早送りに使った (窓の操作へは回さない)。</summary>
        private bool CardAnimStep()
        {
            if (!_cardAnim) return false;
            if (_def == null || !_def.cards) { _cardAnim = false; return false; }
            bool space = Input.GetKeyDown(KeyCode.Space);
            bool press = Input.GetMouseButtonDown(0) || Input.anyKeyDown;
            if (space) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;      // Space 早送りが背後のマップ行動へ貫通しないように
            int tk = Mathf.FloorToInt((Time.unscaledTime - _cardT0) / CardTick);
            if (_def.chest && _def.Items.Count > 0)
            {
                int tier = LookOf(_def.Items[0]).tier;
                if (press)
                {
                    if (!_chestSfxOpen) { _chestSfxOpen = true; Game2DSfx.Play("pot_open", 0.9f, 1f); }
                }
                else
                {
                    if (!_chestSfxLand && tk >= 3) { _chestSfxLand = true; Game2DSfx.Play("pot_close", 0.9f, 0.9f); }
                    if (!_chestSfxUp && ((_chestHold == 2 && tk >= ChestUp) || (_chestHold < tier && tk >= _cardLead - 2)))
                    {
                        _chestSfxUp = true;
                        Game2DSfx.Play("flare_burst", 0.95f, 1.05f);
                    }
                    if (!_chestSfxOpen && tk >= _cardLead)
                    {
                        _chestSfxOpen = true;
                        Game2DSfx.Play("pot_open", 1f, tier == 2 ? 1.12f : tier == 1 ? 1.05f : 1f);
                        if (tier == 2) Game2DSfx.PlayDelayed("floor_up", 0.08f, 0.8f, 1.1f);
                    }
                }
            }
            if (press || tk >= _cardEnd) { _cardAnim = false; _dirty = true; return press; }
            if (tk < 0) tk = -1;
            if (tk != _cardTick) { _cardTick = tk; _dirty = true; }
            return false;
        }

        // ── 絵 ──

        /// <summary>dot で描いた窓 (枠・ボタン・足元) を <see cref="CardK"/> 倍にして、 その上にカード・用語の吹き出しを描き、 テクスチャへ送る。</summary>
        private void FinishCards(KitPix p, ScreenDef d)
        {
            int W = p.w * K, H = p.h * K;
            if (_hi == null || _hi.w != W || _hi.h != H) _hi = new KitPix(W, H);
            var dst = _hi.px; var src = p.px;
            for (int y = 0; y < p.h; y++)
            {
                int row = y * K * W, sr = y * p.w;
                for (int x = 0; x < p.w; x++) { var c = src[sr + x]; int o = row + x * K; dst[o] = c; dst[o + 1] = c; dst[o + 2] = c; dst[o + 3] = c; }
                for (int j = 1; j < K; j++) System.Array.Copy(dst, row, dst, row + j * W, W);
            }
            _termR.Clear();
            DrawCardsHi(_hi, d, _cardAnim ? _cardTick : int.MaxValue);
            if (!_cardAnim && !string.IsNullOrEmpty(d.adviceLabel) && d.advice >= 0)      // デバッグ: BOT の選ぶ札の枠 (札は高精細の層なので、 その上に重ねる)
            {
                var av = Reuse(ref _ovBuf, p.w, p.h); DrawAdvice(av, d);
                for (int y = 0; y < p.h; y++) for (int x = 0; x < p.w; x++) { var c = av.px[(p.h - 1 - y) * p.w + x]; if (c.a >= 128) _hi.Rect(x * K, y * K, K, K, c); }
            }
            bool chestTip = d.chest && !_cardAnim && _hoverRow == 0 && _rowR.Count > 0 && d.Items.Count > 0;
            if (_termHover != null || chestTip)
            {
                var ov = Reuse(ref _ovBuf, p.w, p.h); if (chestTip) ItemTip(ov, d.Items[0], _rowR[0]); else TermText.Tip(ov, _termHover, _termHoverAt);
                for (int y = 0; y < p.h; y++) for (int x = 0; x < p.w; x++) { var c = ov.px[(p.h - 1 - y) * p.w + x]; if (c.a >= 128) _hi.Rect(x * K, y * K, K, K, c); }
            }
            if (_tex == null || _tex.width != W || _tex.height != H) { _tex = Resize(_tex, W, H); if (_img != null) _img.texture = _tex; }
            _hi.Apply(_tex);
        }

        private void DrawCardsHi(KitPix hp, ScreenDef d, int tick)
        {
            var items = d.Items; CardLayout(d, out int n, out int cw, out int sx, out int top, out int h); if (n == 0) return;
            int cwP = cw * K, chP = h * K, y0 = top * K; bool done = tick == int.MaxValue || _cardRv.Length < n;
            while (_faceBuf.Count < n) _faceBuf.Add(null);
            for (int i = 0; i < n; i++) _rowR.Add(new RectInt(sx + i * (cw + CardGapDots), top, cw, h));
            float dim = 0f, flash = 0f;
            if (d.chest)
            {
                int ct = LookOf(items[0]).tier, ht = _chestHold, ck = done ? 99 : tick - _cardLead;
                if (ht > 0 && !done && tick >= CardDrop.Length && ck < 0)      // 金以上のタメ: 画面が暗くなっていき、 箱のまわりにレアリティの色の光が育つ
                {
                    int pt = ChestUp, he = _cardLead - 2; bool fk = ht == 2 && tick < pt, up = ht == 2 && !fk;      // 伝説: 金のタメと同じ見た目で始まり (fk)、 金なら開く所で紫に化けて (up) もう一段タメる
                    float pp = Mathf.Min(1f, fk ? Mathf.Min(1f, (tick - CardDrop.Length) / (float)ChestFake) : up ? (tick - pt) / (float)Mathf.Max(1, he - pt) : (tick - CardDrop.Length) / (float)Mathf.Max(1, he - CardDrop.Length)); var cr = ChestRect(d);
                    Blend(hp, DimCol, up ? 0.45f + pp * 0.25f : pp * (ht == 3 ? 0.5f : 0.3f));
                    var cs = Game2DKit.Art("chest_closed"); int jx = ChestJit(tick, ht, he), jy = up && tick < pt + UpHop.Length ? UpHop[tick - pt] : 0;
                    if (up && tick < pt + 4) flash = 0.95f - 0.25f * (tick - pt);
                    if (cs != null) Halo(hp, HaloOf("chest_closed", cs, cs.w, cs.h), cr.x / K + jx, cr.y / K + jy, cs.w, cs.h, ChestScale, fk || ht == 1 ? GoldEdge : LookOf(items[0]).edge, up ? HaloLv.Length : Mathf.Min(HaloLv.Length, 1 + (int)(pp * 4f)), 1f);      // 箱の形に沿った光 (震えにも付いていく)
                    if (up) for (int q = 0; q < 2; q++) { int rt = tick - pt - q * 3; if (rt >= 0 && rt < 10) Ring(hp, cr.x + cr.width / 2, cr.y + cr.height / 2, (10 + rt * 14) * K, q == 0 && rt < 3 ? FlashCol : LookOf(items[0]).edge, 0.85f - 0.085f * rt); }      // 化けた瞬間に輪が 2 つ広がる
                }
                if (ht == 0 && !done && tick >= CardDrop.Length && ck < 0)      // 銅・銀のタメ (と、 そのふりをした箱): 箱の形に沿った薄い光だけ。 画面は暗くしない
                {
                    var cr0 = ChestRect(d); var cs0 = Game2DKit.Art("chest_closed");
                    if (cs0 != null) Halo(hp, HaloOf("chest_closed", cs0, cs0.w, cs0.h), cr0.x / K + ChestJit(tick, 0, _cardLead - 2), cr0.y / K, cs0.w, cs0.h, ChestScale, _chestGlow, 2, 0.6f);
                }
                if (!done && ht < ct)      // 化けない偽装: 開きかけた一瞬だけ、 箱が本当のレアリティの色に光って輪が 1 つ広がる
                {
                    int rt = tick - (_cardLead - 2); var cr = ChestRect(d); var te = LookOf(items[0]).edge; var cs = Game2DKit.Art("chest_closed");
                    if (rt >= 0 && rt < 2 && cs != null) Halo(hp, HaloOf("chest_closed", cs, cs.w, cs.h), cr.x / K, cr.y / K, cs.w, cs.h, ChestScale, rt == 0 ? FlashCol : te, HaloLv.Length, 1f);
                    if (rt >= 0 && rt < 8) Ring(hp, cr.x + cr.width / 2, cr.y + cr.height / 2, (10 + rt * 14) * K, rt < 2 ? FlashCol : te, 0.85f - 0.1f * rt);
                    if (rt == 0) flash = 0.3f;
                }
                DrawChest(hp, d, tick, ct, top + h); DrawChestItem(hp, d, tick, items[0], top); DrawCoins(hp, tick);
                if (ck == 0) flash = ct == 2 ? 0.9f : ct == 1 ? 0.55f : 0.4f; else if (ck == 1) flash = ct == 2 ? 0.55f : ct == 1 ? 0.25f : 0.18f; else if (ct == 2 && ck >= 2 && ck < 6) flash = ck == 3 ? 0.4f : ck == 4 ? 0.2f : ck == 2 ? 0.3f : 0.1f;      // 開いた瞬間に画面が白く飛ぶ
            }
            for (int pass = 0; pass < 2; pass++)
            {
                if (d.chest) break;
                if (pass == 1) { if (dim <= 0f) break; Blend(hp, DimCol, dim); }
                for (int i = 0; i < n; i++)
                {
                    var it = items[i]; var lk = LookOf(it); int x0 = (sx + i * (cw + CardGapDots)) * K;
                    int arr = i * 3 + _cardLead, st = arr + CardDrop.Length, rv = done ? 0 : _cardRv[i], f = done ? 9999 : tick - rv;
                    if (!done && tick < arr) continue;
                    float pr = done || tick >= rv ? 1f : Mathf.Max(0, tick - st) / (float)Mathf.Max(1, rv - st);
                    // 伝説のタメは、 暗くした窓の上に描く (2 周目)
                    bool late = !done && lk.tier == 2 && ((tick >= st && tick < rv && pr > 0.3f) || (f >= 0 && f < 2));
                    if (pass == 0 && late) { dim = Mathf.Max(dim, pr > 0.6f ? 0.42f : 0.22f); continue; }
                    if (pass == 1 && !late) continue;
                    if (_faceBuf[i] == null || _faceBuf[i].w != cwP || _faceBuf[i].h != chP) _faceBuf[i] = new KitPix(cwP, chP);
                    var buf = _faceBuf[i];
                    if (f < 0)          // 伏せている (落ちてくる → タメ)。 めくる番が来るまでは全部同じ裏面
                    {
                        int k = tick - arr, x = x0, y = y0 + (k < CardDrop.Length ? CardDrop[k] * K * (d.chest ? -1 : 1) : 0);      // 宝箱の札は下 (箱) から上がる
                        float step = lk.tier == 0 ? 0f : (int)(pr * 4f) / 4f;
                        if (lk.tier > 0 && tick >= st && tick % 4 < 2) step = Mathf.Min(1f, step + 0.12f);
                        if (lk.tier == 2 && pr > 0.55f) x += (tick % 2 == 1 ? K : -K) * (pr > 0.85f ? 2 : 1);
                        var tint = Mix(BackCol, lk.edge, step);      // 伏せている間は全部同じ色。 タメが進むほどレアリティの色へ寄る (2026-12-06・作者の決定。 初めから色を見せる案と見比べてこちら)
                        if (lk.tier == 2 && pr > 0f) Glow(hp, x, y, cwP, chP, 1 + (int)(pr * 4f), tint, Mathf.Max(0, 3 - (int)(pr * 4f)));
                        else if (lk.tier == 1 && pr > 0.4f) Glow(hp, x, y, cwP, chP, 2, tint, 2);
                        Back(buf, tint, step); Blit(hp, buf, x, y, cwP, 0f);
                        continue;
                    }
                    if (lk.tier > 0 && f >= 2 && f < (lk.tier == 2 ? 9 : 6)) Glow(hp, x0, y0, cwP, chP, lk.tier == 2 ? 5 : 3, f < 4 ? FlashCol : lk.edge, Mathf.Min(4, Mathf.Max(0, f - (lk.tier == 2 ? 4 : 3))));
                    if (lk.tier == 2 && f == 2) flash = 0.45f; else if (lk.tier == 2 && f == 3) flash = Mathf.Max(flash, 0.18f);
                    if (f < 2) { Back(buf, lk.tier > 0 ? lk.edge : BackCol, lk.tier > 0 ? 1f : 0f); Blit(hp, buf, x0, y0, (int)(cwP * (f == 0 ? 0.66f : 0.33f)) / 8 * 8, 0f); continue; }
                    if (f == 2) { hp.Rect(x0 + (cwP - 64) / 2, y0, 64, chP, FlashCol); continue; }
                    bool sel = i == _sel && (done || tick >= _cardEnd - 6);
                    Face(buf, it, lk, sel, x0, y0, done ? _termR : null);
                    if (f < 5) { Blit(hp, buf, x0, y0, (int)(cwP * (f == 3 ? 0.4f : 0.8f)) / 8 * 8, f == 3 ? 0.5f : 0.15f); continue; }
                    var hop = lk.tier == 2 ? HopBig : lk.tier == 1 ? HopSmall : null; int hk = f - 5;
                    Blit(hp, buf, x0, y0 + (hop != null && hk < hop.Length ? hop[hk] * K : 0), cwP, 0f);
                }
            }
            // 選んでいるカードの後光 (動きの最後に 1 段ずつ育つ)・指しているカードの細い光
            int rings = done ? 5 : Mathf.Clamp(tick - (_cardEnd - 6) + 1, 0, 5);
            if (!d.chest && rings > 0 && _sel >= 0 && _sel < n) Glow(hp, (sx + _sel * (cw + CardGapDots)) * K, y0, cwP, chP, rings, HaloCol, 0);
            if (!d.chest && done && _hoverRow >= 0 && _hoverRow < n && _hoverRow != _sel) Glow(hp, (sx + _hoverRow * (cw + CardGapDots)) * K, y0, cwP, chP, 2, HaloCol, 1);
            if (!done)
            {
                foreach (var s in _sparks)
                {
                    int k = tick - s.t0; if (k < 0 || k >= s.life) continue;
                    float px = s.x, py = s.y, vx = s.vx, vy = s.vy;
                    for (int j = 0; j < k; j++) { px += vx; py += vy; vx *= s.drag; vy *= s.drag; }
                    int g = s.size >= ChestPx ? ChestPx : K;      // 宝箱の粒は絵の画素の格子に乗せる
                    hp.Rect(Mathf.FloorToInt(px / g) * g, Mathf.FloorToInt(py / g) * g, s.size, s.size, k < 2 ? FlashCol : k < s.life - 3 ? s.col : Mix(CardBody, s.col, 0.45f));
                }
                if (flash > 0f) Blend(hp, FlashCol, flash);
            }
        }

        private static Color32 Mix(Color32 a, Color32 b, float t)
            => new Color32((byte)(a.r + (b.r - a.r) * t), (byte)(a.g + (b.g - a.g) * t), (byte)(a.b + (b.b - a.b) * t), 255);

        /// <summary>作図面の全体を色 c へ t だけ寄せる (伝説のタメの暗転・めくった瞬間の白)。 透明な画素はそのまま。</summary>
        private static void Blend(KitPix hp, Color32 c, float t)
        {
            var px = hp.px; int n = px.Length, ti = (int)(t * 256f);
            for (int i = 0; i < n; i++)
            {
                var o = px[i]; if (o.a == 0) continue;
                px[i] = new Color32((byte)(o.r + (((c.r - o.r) * ti) >> 8)), (byte)(o.g + (((c.g - o.g) * ti) >> 8)), (byte)(o.b + (((c.b - o.b) * ti) >> 8)), o.a);
            }
        }

        /// <summary>長方形 (x, y, w, h・画素) の外側に、 1 dot の帯を rings 段、 ベタの色で外へ暗くしながら描く (後光)。 角は丸く回す。
        /// first = 何段目の明るさから始めるか (0 = いちばん明るい)。 色は下の画素へ混ぜる。</summary>
        private static void Glow(KitPix hp, int x, int y, int w, int h, int rings, Color32 col, int first)
        {
            int l = Mathf.FloorToInt(x / (float)K), t = Mathf.FloorToInt(y / (float)K), r = l + w / K, b = t + h / K;
            for (int by = t - 5; by < b + 5; by++)
                for (int bx = l - 5; bx < r + 5; bx++)
                {
                    int dx = Mathf.Max(0, Mathf.Max(l - bx, bx - (r - 1))), dy = Mathf.Max(0, Mathf.Max(t - by, by - (b - 1)));
                    if (dx == 0 && dy == 0) { if (bx == l) bx = r - 1; continue; }
                    int dd = dx > 0 && dy > 0 ? (dx == 1 && dy == 1 ? 1 : Mathf.Max(2, (int)(Mathf.Sqrt(dx * dx + dy * dy) + 0.5f))) : Mathf.Max(dx, dy);
                    if (dd > rings || dd + first > 5) continue;
                    int X = bx * K, Y = by * K; if (X < 0 || Y < 0 || X >= hp.w || Y >= hp.h) continue;
                    var under = hp.px[(hp.h - 1 - Y) * hp.w + X]; if (under.a == 0) continue;
                    hp.Rect(X, Y, K, K, Mix(under, col, GlowLv[dd - 1 + first]));
                }
        }

        /// <summary>カードの絵 src を (x, y) へ、 横幅 drawW に縮めて (真ん中寄せ・めくる動き) 打つ。 white = 白へ寄せる割合。</summary>
        private static void Blit(KitPix hp, KitPix src, int x, int y, int drawW, float white)
        {
            drawW = Mathf.Clamp(drawW, 8, src.w); int ox = x + (src.w - drawW) / 2 / K * K, wi = (int)(white * 256f);
            for (int j = 0; j < src.h; j++)
            {
                int Y = y + j; if (Y < 0 || Y >= hp.h) continue;
                int dr = (hp.h - 1 - Y) * hp.w, sr = (src.h - 1 - j) * src.w;
                for (int i = 0; i < drawW; i++)
                {
                    int X = ox + i; if (X < 0 || X >= hp.w) continue;
                    var c = src.px[sr + (drawW == src.w ? i : i * src.w / drawW)];
                    if (wi > 0) c = new Color32((byte)(c.r + (((FlashCol.r - c.r) * wi) >> 8)), (byte)(c.g + (((FlashCol.g - c.g) * wi) >> 8)), (byte)(c.b + (((FlashCol.b - c.b) * wi) >> 8)), 255);
                    hp.px[dr + X] = c;
                }
            }
        }

        /// <summary>裏面: 二重の縁と真ん中のひし形の紋。 col = 色 (伏せている間は全部同じ・めくる番が来たらレアリティの色へ寄る)・bright = 明るさ (0〜1)。</summary>
        private static void Back(KitPix f, Color32 col, float bright)
        {
            int w = f.w, h = f.h; var bg = new Color32(28, 34, 30, 255);
            var fill = Mix(bg, col, 0.16f + bright * 0.30f); var mid = Mix(bg, col, Mathf.Min(1f, 0.45f + bright * 0.4f)); var hot = Mix(bg, col, Mathf.Min(1f, 0.7f + bright * 0.3f));
            f.Rect(0, 0, w, h, col); f.Rect(K, K, w - 2 * K, h - 2 * K, fill);
            Outline(f, 4 * K, 4 * K, w - 8 * K, h - 8 * K, mid);
            int cx = w / 2 / K * K, cy = h / 2 / K * K;
            Diamond(f, cx, cy, 24, mid); Diamond(f, cx, cy, 16, fill); Diamond(f, cx, cy, 8, hot);
            f.Rect(8 * K, 8 * K, 4 * K, 4 * K, mid); f.Rect(w - 12 * K, 8 * K, 4 * K, 4 * K, mid); f.Rect(8 * K, h - 12 * K, 4 * K, 4 * K, mid); f.Rect(w - 12 * K, h - 12 * K, 4 * K, 4 * K, mid);
        }

        /// <summary>階段状のひし形 (半径 r dot・2 dot 刻み)。</summary>
        private static void Diamond(KitPix f, int cx, int cy, int r, Color32 c)
        {
            for (int yy = -r; yy < r; yy += 2) { int half = r - (yy < 0 ? -yy - 2 : yy); f.Rect(cx - half * K, cy + yy * K, 2 * half * K, 2 * K, c); }
        }

        /// <summary>1 dot の太さの長方形の線。</summary>
        private static void Outline(KitPix f, int x, int y, int w, int h, Color32 c)
        { f.Rect(x, y, w, K, c); f.Rect(x, y + h - K, w, K, c); f.Rect(x, y, K, h, c); f.Rect(x + w - K, y, K, h, c); }

        /// <summary>字を、 字の 1 ドット = k 画素で打つ。 戻り値 = 描いた幅 (画素)。</summary>
        private static int TextK(KitPix f, string s, int x, int y, int k, Color32 c)
            => Game2DJpFont.Draw((px, py) => f.Rect(x + px * k, y + py * k, k, k, c), s, 0, 0) * k;

        /// <summary>軸バッジの色 (整備盤の種火配色と整合しつつ暗いカード面で読みやすい彩度に保つ)。</summary>
        private static Color32 AxisColorOf(string axis) => axis switch
        {
            ItemSystem.PassiveSkills.AxisRules.Charge => new Color32(0x6c, 0xac, 0xf0, 255),
            ItemSystem.PassiveSkills.AxisRules.Heat   => Game2DKit.Amber,
            ItemSystem.PassiveSkills.AxisRules.Poison => Game2DKit.Green,
            ItemSystem.PassiveSkills.AxisRules.Bleed  => Game2DKit.Red,
            ItemSystem.PassiveSkills.AxisRules.Shield => new Color32(0xc4, 0xd8, 0xe8, 255),
            ItemSystem.PassiveSkills.AxisRules.Crit   => Game2DKit.Gold,
            ItemSystem.PassiveSkills.AxisRules.Deck    => new Color32(0x78, 0xd0, 0xc4, 255),
            ItemSystem.PassiveSkills.AxisRules.Support => new Color32(0xd0, 0xa4, 0xe8, 255),
            ItemSystem.PassiveSkills.AxisRules.Gold    => Game2DKit.Gold,
            _ => Game2DKit.Dim,
        };

        /// <summary>表: 絵 → 名前 (レアリティの色) → 軸バッジ → 呪い・印 → 説明 (用語強調 + 括弧キャップ淡色化)。 (ox, oy) = 窓の中のカードの位置 (画素・用語の当たりを窓の dot へ直すのに使う)。</summary>
        private void Face(KitPix f, ModalItem it, CardLook lk, bool sel, int ox, int oy, List<TermText.Hit> hits)
        {
            int w = f.w, h = f.h; bool curse = !string.IsNullOrEmpty(it.curse);
            f.Rect(0, 0, w, h, lk.edge); f.Rect(K, K, w - 2 * K, h - 2 * K, sel ? CardBodySel : CardBody);
            f.Rect(K, K, w - 2 * K, 61 * K, lk.head); f.Rect(K, 62 * K, w - 2 * K, K, lk.edge);
            if (lk.dbl) f.Rect(K, 64 * K, w - 2 * K, K, lk.edge2);
            int ax = (w - 216) / 2 / K * K, ay = 4 * K;
            if (lk.stars)        // 伝説: 絵の後ろの地に星 (枠の光と同じ拍で瞬く)
            {
                var rng = new System.Random(7);
                for (int k = 0; k < 14; k++)
                {
                    int x = (2 + rng.Next(w / K - 4)) * K, y = (2 + rng.Next(58)) * K; bool big = rng.Next(4) == 0;
                    if (x > ax - 2 * K && x < ax + 216 + K) continue;
                    int ph = (k * 3 + _glintTick / 2) % 7; if (ph == 0) continue;
                    f.Rect(x, y, K, K, Mix(lk.head, new Color32(255, 255, 255, 255), ph == 1 ? 0.45f : big ? 1f : 0.85f));
                }
                _glintOn = true;
            }
            if (lk.orn > 0)      // 角の飾り (内側 3 dot・長さ orn dot)
            {
                int a = 3 * K, L = lk.orn * K;
                f.Rect(a, a, L, K, lk.edge); f.Rect(a, a, K, L, lk.edge); f.Rect(w - a - L, a, L, K, lk.edge); f.Rect(w - a - K, a, K, L, lk.edge);
                f.Rect(a, h - a - K, L, K, lk.edge); f.Rect(a, h - a - L, K, L, lk.edge); f.Rect(w - a - L, h - a - K, L, K, lk.edge); f.Rect(w - a - K, h - a - L, K, L, lk.edge);
            }
            if (curse) Outline(f, 2 * K, 2 * K, w - 4 * K, h - 4 * K, CurseRed);
            ArtHi(f, it, ax, ay);
            // 名前: 字の 1 ドット = 6 画素 (1.5 倍)。 1 行に入らなければ 4 画素 (等倍)
            string name = it.name ?? ""; int nk = Game2DJpFont.Width(name) * 6 <= w - 56 ? 6 : 4;
            if (nk == 4) name = Game2DJpFont.Clip(name, (w - 8 * K) / 4);
            TextK(f, name, (w - Game2DJpFont.Width(name) * nk) / 2, 68 * K + (nk == 6 ? 0 : 12), nk, it.disabled ? Game2DKit.Faint : lk.name);
            int dy = 93 * K;
            if (!string.IsNullOrEmpty(it.axis))      // 軸バッジ (無軸は非表示・1 dot 格子 K に揃えて内余白を確保)
            {
                const int AK = 3;
                string axLab = Game2DJpFont.Clip(it.axis, (w - 16 * K) / AK);
                int twAx = Game2DJpFont.Width(axLab) * AK;
                int bw = ((twAx + 8 * K + K - 1) / K) * K, bh = 12 * K;
                int bx = (w - bw) / 2 / K * K, by = 87 * K;
                var ac = it.disabled ? Game2DKit.Faint : AxisColorOf(it.axis);
                f.Rect(bx, by, bw, bh, Mix(sel ? CardBodySel : CardBody, ac, 0.22f));
                Outline(f, bx, by, bw, bh, ac);
                TextK(f, axLab, bx + (bw - twAx) / 2, by + (bh - Game2DJpFont.Cell * AK) / 2, AK, it.disabled ? Game2DKit.Dim : Mix(ac, FlashCol, 0.25f));
                dy = by + bh + 3 * K;
            }
            string val = curse ? it.curse : it.max > 0 ? it.count + "/" + it.max : it.value;
            if (!string.IsNullOrEmpty(val))
            {
                val = Game2DJpFont.Clip(val, (w - 8 * K) / 4);
                int vy = !string.IsNullOrEmpty(it.axis) ? dy - 2 * K : 89 * K;
                TextK(f, val, (w - Game2DJpFont.Width(val) * 4) / 2, vy, 4, curse ? CurseRed : Game2DKit.Gold);
                dy = vy + 17 * K;
            }
            bool hasFoot = !string.IsNullOrEmpty(it.sub);
            const int DK = 3; int mx = 7 * K, tw = (w - 2 * mx) / DK;
            int footY = h - 4 * K - Game2DJpFont.Cell * DK;
            int footRuleY = footY - 2 * K;
            int descEnd = hasFoot ? footRuleY - 2 * K : h - 3 * K;
            if (!string.IsNullOrEmpty(it.desc))
            {
                // 説明: 字の 1 ドット = 3 画素 (0.75 倍)・行の送り 14 ドット (括弧内の安全弁キャップ注記は自動で淡色化)
                int pitch = 14 * DK, maxLines = Mathf.Max(1, (descEnd - dy) / pitch);
                var lines = Game2DJpFont.Lines(it.desc, tw);
                if (lines.Count > maxLines) { pitch = 13 * DK; maxLines = Mathf.Max(1, (descEnd + K - dy) / pitch); }      // 入り切らない時だけ行の間を 1 ドット詰める
                int nl = Mathf.Min(lines.Count, maxLines);
                var drawn = new List<string>(nl);
                for (int i = 0; i < nl; i++)
                    drawn.Add(i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", tw) : lines[i]);
                var dimMask = BuildCapDimMask(drawn, nl);
                var ink = it.disabled ? Game2DKit.Faint : Game2DKit.Ink;
                var dimInk = it.disabled ? Game2DKit.Faint : Game2DKit.Dim;
                for (int i = 0; i < nl; i++)
                    DrawTermLineDimmedHi(f, drawn[i], mx, dy + i * pitch, DK, ink, dimInk, dimMask != null ? dimMask[i] : null, ox, oy, pitch, hits);
            }
            if (hasFoot)
            {
                f.Rect(mx, footRuleY, w - 2 * mx, K, Game2DKit.Off);
                string subTxt = Game2DJpFont.Clip(it.sub, tw);
                int subW = Game2DJpFont.Width(subTxt) * DK;
                var subCol = it.disabled ? Game2DKit.Faint : !string.IsNullOrEmpty(it.axis) ? Mix(AxisColorOf(it.axis), FlashCol, 0.25f) : Game2DKit.Dim;
                TextK(f, subTxt, (w - subW) / 2, footY, DK, subCol);
            }
        }

        /// <summary>カードの絵 (既定 216 画素四方 = 枠の絵 18 の 12 倍・升目の窓はアイコン幅に合わせた整数倍): 端子の札 (artWide)・賽の面 (art18) か、 アイコン (16 → 16*U) + レアリティの枠。 地は枠の内側だけ塗る (枠の角は後ろの地が見える)。</summary>
        private void ArtHi(KitPix f, ModalItem it, int ax, int ay, int sizePx = 216)
        {
            int S = sizePx, U = Mathf.Max(1, S / 18);
            if (it.artWide != null)      // 端子の札の絵 62×36 を高さ S に合わせた整数倍 (既定 6 倍・横は真ん中寄せ)
            {
                const int AW = BattleLcdLayout.ArtW, AH = BattleLcdLayout.ArtH;
                int wScale = Mathf.Max(1, S / AH), wx = ax + (S - AW * wScale) / 2 / K * K;
                for (int y = 0; y < AH; y++) for (int x = 0; x < AW; x++) f.Rect(wx + x * wScale, ay + y * wScale, wScale, wScale, it.artWide[(AH - 1 - y) * AW + x]);
                return;
            }
            if (it.art18 != null) { for (int k = 0; k < 18 * 18; k++) f.Rect(ax + (k % 18) * U, ay + (k / 18) * U, U, U, it.art18[k]); return; }
            if (it.icon == null) return;
            var fr = it.rarity.HasValue ? Game2DKit.RarityFrame(it.rarity.Value) : null;
            if (fr == null) f.Rect(ax, ay, S, S, it.disabled ? Game2DKit.Faint : Game2DKit.Dim);
            f.Rect(ax + U, ay + U, S - 2 * U, S - 2 * U, Game2DKit.Off);
            var ic = Game2DKit.ItemIcon(it.icon); if (ic != null) f.Sprite(ic, ax + U, ay + U, S - 2 * U, S - 2 * U);
            if (fr == null) return;
            f.Sprite(fr, ax, ay, S, S);
            if (it.rarity.Value == ItemSystem.ItemRarity.LEGENDARY && !it.disabled && fr.w > 0 && S % fr.w == 0)
            {
                var g = Reuse(ref _glintBuf, fr.w, fr.h); Game2DKit.FrameGlint(g, fr, 0, 0, _glintTick); int u = S / fr.w;
                for (int y = 0; y < fr.h; y++) for (int x = 0; x < fr.w; x++) { var c = g.px[(fr.h - 1 - y) * fr.w + x]; if (c.a >= 128) f.Rect(ax + x * u, ay + y * u, u, u, c); }
                _glintOn = true;
            }
        }
    }
}
