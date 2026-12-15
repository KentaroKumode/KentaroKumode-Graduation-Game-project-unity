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
        private const int CardWDots = 138, CardGapDots = 6, CardBufPad = 1;
        private const float CardTick = 0.04f, CardDelay = 0.22f;
        private static readonly int[] CardDrop = { -18, -9, -3, 1, 2, 0 };     // 落ちてくる時の縦のずれ (dot)
        private static readonly int[] HopBig = { -4, -2, 0, 1, 0 }, HopSmall = { -2, -1, 0 };
        private static readonly int[] SparkVx = { -4, 0, 0, 4 };
        private static readonly float[] AuraLv = { 0.78f, 0.52f, 0.32f, 0.18f, 0.09f };
        private static readonly byte[] Bayer4 =
        {
            0,  8,  2, 10,
            12, 4, 14,  6,
            3, 11,  1,  9,
            15, 7, 13,  5,
        };
        private static readonly Color32 CardBody = new Color32(34, 28, 22, 255), CurseRed = new Color32(216, 74, 74, 255),
            CurseTextCol = new Color32(238, 96, 88, 255),
            FlashCol = new Color32(255, 250, 255, 255), DimCol = new Color32(6, 5, 10, 255);

        private static readonly Color32 OfferEdge = new Color32(10, 8, 12, 255),
            OfferBone = new Color32(242, 236, 216, 255),
            OfferInk = new Color32(232, 224, 206, 255),
            OfferDimInk = new Color32(156, 146, 134, 255),
            OfferGoldGl = new Color32(255, 246, 204, 255),
            OfferGoldHi = new Color32(236, 198, 110, 255),
            OfferGoldMd = new Color32(182, 136, 52, 255),
            OfferGoldDk = new Color32(102, 70, 24, 255),
            CurseGl = new Color32(255, 134, 126, 255),
            CurseHi = new Color32(244, 86, 82, 255),
            CurseMd = new Color32(196, 44, 48, 255),
            CurseDk = new Color32(112, 22, 28, 255),
            CurseBg = new Color32(52, 14, 18, 255);

        private struct CardPalette
        {
            public Color32 deep, groove, body, mid, hi, gl, well, glow, wm, name;
            public int orn, tier;
            public bool prismatic;
        }

        // Option A (v8) 重厚彫り込み金属枠 (銅・銀・金・端子) + 最新プリズム発光枠 (伝説)
        private static readonly CardPalette PalBronze = new CardPalette
        {
            deep = new Color32(48, 30, 18, 255), groove = new Color32(26, 16, 10, 255),
            body = new Color32(122, 78, 46, 255), mid = new Color32(164, 112, 70, 255),
            hi = new Color32(212, 162, 116, 255), gl = new Color32(244, 212, 178, 255),
            well = new Color32(14, 12, 12, 255), glow = new Color32(176, 108, 56, 255),
            wm = new Color32(86, 56, 38, 255), name = new Color32(240, 192, 142, 255),
            orn = 0, tier = 0, prismatic = false,
        };
        private static readonly CardPalette PalSilver = new CardPalette
        {
            deep = new Color32(34, 42, 52, 255), groove = new Color32(18, 24, 32, 255),
            body = new Color32(88, 104, 120, 255), mid = new Color32(132, 152, 170, 255),
            hi = new Color32(192, 210, 224, 255), gl = new Color32(236, 244, 250, 255),
            well = new Color32(11, 14, 19, 255), glow = new Color32(128, 166, 204, 255),
            wm = new Color32(62, 80, 102, 255), name = new Color32(228, 240, 252, 255),
            orn = 1, tier = 0, prismatic = false,
        };
        private static readonly CardPalette PalGold = new CardPalette
        {
            deep = new Color32(66, 44, 14, 255), groove = new Color32(34, 22, 9, 255),
            body = new Color32(154, 110, 38, 255), mid = new Color32(206, 158, 60, 255),
            hi = new Color32(246, 210, 114, 255), gl = new Color32(255, 246, 198, 255),
            well = new Color32(14, 12, 10, 255), glow = new Color32(236, 184, 68, 255),
            wm = new Color32(98, 76, 32, 255), name = new Color32(255, 230, 134, 255),
            orn = 2, tier = 1, prismatic = false,
        };
        private static readonly CardPalette PalLegend = new CardPalette
        {
            deep = new Color32(140, 132, 162, 255), groove = new Color32(122, 114, 146, 255),
            body = new Color32(212, 206, 236, 255), mid = new Color32(232, 226, 248, 255),
            hi = new Color32(250, 244, 255, 255), gl = new Color32(255, 252, 255, 255),
            well = new Color32(5, 19, 22, 255), glow = new Color32(194, 178, 246, 255),
            wm = new Color32(88, 96, 128, 255), name = new Color32(252, 248, 255, 255),
            orn = 3, tier = 2, prismatic = true,
        };
        private static readonly CardPalette PalAttack = new CardPalette
        {
            deep = new Color32(48, 10, 16, 255), groove = new Color32(28, 6, 10, 255),
            body = new Color32(128, 28, 36, 255), mid = new Color32(176, 48, 56, 255),
            hi = new Color32(232, 108, 114, 255), gl = new Color32(255, 198, 200, 255),
            well = new Color32(14, 9, 11, 255), glow = new Color32(204, 52, 60, 255),
            wm = new Color32(72, 22, 26, 255), name = new Color32(255, 214, 210, 255),
            orn = 1, tier = 0, prismatic = false,
        };
        private static readonly CardPalette PalBlock = new CardPalette
        {
            deep = new Color32(16, 24, 42, 255), groove = new Color32(9, 15, 28, 255),
            body = new Color32(50, 78, 114, 255), mid = new Color32(84, 120, 158, 255),
            hi = new Color32(140, 182, 212, 255), gl = new Color32(210, 234, 248, 255),
            well = new Color32(10, 13, 19, 255), glow = new Color32(78, 124, 178, 255),
            wm = new Color32(36, 56, 82, 255), name = new Color32(200, 232, 252, 255),
            orn = 1, tier = 0, prismatic = false,
        };
        private static readonly CardPalette PalSupport = new CardPalette
        {
            deep = new Color32(15, 36, 19, 255), groove = new Color32(9, 22, 12, 255),
            body = new Color32(50, 102, 58, 255), mid = new Color32(84, 150, 94, 255),
            hi = new Color32(140, 206, 148, 255), gl = new Color32(210, 244, 216, 255),
            well = new Color32(10, 15, 12, 255), glow = new Color32(76, 156, 92, 255),
            wm = new Color32(32, 64, 40, 255), name = new Color32(206, 246, 212, 255),
            orn = 1, tier = 0, prismatic = false,
        };

        private static readonly Color32[] PrismStops =
        {
            new Color32(246, 220, 255, 255),
            new Color32(238, 224, 250, 255),
            new Color32(206, 234, 224, 255),
            new Color32(178, 192, 248, 255),
            new Color32(176, 134, 246, 255),
            new Color32(236, 186, 255, 255),
        };
        private static Color32[] _prismLut;

        private static Color32[] PrismLut()
        {
            if (_prismLut != null) return _prismLut;
            var lut = new Color32[256];
            int n = PrismStops.Length;
            for (int i = 0; i < 256; i++)
            {
                float p = (i / 256f) * n;
                int i0 = (int)p % n, i1 = (i0 + 1) % n;
                float f = p - (int)p;
                var c0 = PrismStops[i0]; var c1 = PrismStops[i1];
                lut[i] = new Color32(
                    (byte)Mathf.RoundToInt(c0.r + (c1.r - c0.r) * f),
                    (byte)Mathf.RoundToInt(c0.g + (c1.g - c0.g) * f),
                    (byte)Mathf.RoundToInt(c0.b + (c1.b - c0.b) * f), 255);
            }
            _prismLut = lut;
            return lut;
        }

        private static Color32 PrismColor(float phase, float sat, float val)
        {
            float ph = phase - Mathf.Floor(phase);
            var baseC = PrismLut()[(int)(ph * 256f) & 255];
            const float Lum = 240f;
            float r = (Lum + (baseC.r - Lum) * sat) * val;
            float g = (Lum + (baseC.g - Lum) * sat) * val;
            float b = (Lum + (baseC.b - Lum) * sat) * val;
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(r), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(g), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(b), 0, 255), 255);
        }

        private static CardPalette PaletteOf(ModalItem it)
        {
            if (it.rarity.HasValue)
                switch (it.rarity.Value)
                {
                    case ItemSystem.ItemRarity.BRONZE: return PalBronze;
                    case ItemSystem.ItemRarity.SILVER: return PalSilver;
                    case ItemSystem.ItemRarity.GOLD: return PalGold;
                    default: return PalLegend;
                }
            if (it.cardKind.HasValue)
                switch (it.cardKind.Value)
                {
                    case CombatSystem.TerminalKind.Attack: return PalAttack;
                    case CombatSystem.TerminalKind.Block: return PalBlock;
                    default: return PalSupport;
                }
            if (it.artWide != null && it.tone.HasValue)
            {
                var t = it.tone.Value;
                if (t.r > t.g + 24 && t.r > t.b + 24) return PalAttack;
                if (t.b > t.r + 16) return PalBlock;
                return PalSupport;
            }
            return PalSilver;
        }

        private KitPix _hi;
        private readonly List<KitPix> _faceBuf = new List<KitPix>();
        private bool _cardAnim, _cardSparksAlive; private float _cardT0; private int _cardTick, _cardEnd, _cardSparkEnd; private string _cardSig; private int[] _cardRv = new int[0];
        private struct Spark { public int t0, life, size; public float x, y, vx, vy, drag; public Color32 col; }
        private readonly List<Spark> _sparks = new List<Spark>();

        /// <summary>宝箱用の色とタメ。 提示カード画面の描画は <see cref="PaletteOf"/> を使う。</summary>
        private struct CardLook { public Color32 edge, name; public int tier; }

        private static CardLook LookOf(ModalItem it)
        {
            if (it.rarity.HasValue)
                switch (it.rarity.Value)
                {
                    case ItemSystem.ItemRarity.BRONZE: return new CardLook { edge = new Color32(168, 112, 68, 255), name = new Color32(216, 156, 104, 255) };
                    case ItemSystem.ItemRarity.SILVER: return new CardLook { edge = SilverEdge, name = new Color32(212, 224, 232, 255) };
                    case ItemSystem.ItemRarity.GOLD: return new CardLook { edge = GoldEdge, name = new Color32(242, 200, 80, 255), tier = 1 };
                    default: return new CardLook { edge = new Color32(216, 122, 240, 255), name = new Color32(232, 156, 255, 255), tier = 2 };
                }
            return new CardLook { edge = it.artWide != null && it.tone.HasValue ? it.tone.Value : Game2DKit.Dim, name = it.tone ?? Game2DKit.Ink };
        }

        private static void CardLayout(ScreenDef d, out int n, out int cw, out int gap, out int sx, out int top, out int h)
        {
            if (d.chest) { n = Mathf.Min(d.Items.Count, 1); cw = ChestIcon; gap = CardGapDots; sx = (d.w - cw) / 2; top = 96; h = ChestIcon; return; }      // 宝箱: 品の絵だけを箱の上に (静止後に品名を 1 行常設・詳細は吹き出し)
            n = Mathf.Min(d.Items.Count, 4);
            bool hasNote = !string.IsNullOrEmpty(d.note);
            cw = n <= 3 ? CardWDots : 110;
            gap = n == 2 ? 22 : n <= 3 ? 14 : 8;
            int totalW = n * cw + Mathf.Max(0, n - 1) * gap;
            sx = (d.w - totalW) / 2;
            top = hasNote ? 42 : 36;
            h = hasNote ? 192 : 197;
        }

        /// <summary>窓のテクスチャの細かさ (カードの窓だけ <see cref="CardK"/>)。</summary>
        private static int TexK(ScreenDef d) => d != null && d.jp && (d.cards || d.tiles) ? CardK : 1;      // 店の升目 (tiles) も絵を細かい画素で描く (ArtHi・2026-12-06)

        // ── 提示の動き ──

        /// <summary>提示の動きを始める。 fresh = 窓を開いた時 (窓が入ってくる間だけ待つ)。 中身が同じ差し替え (Replace) では始め直さない。</summary>
        private void CardAnimStart(ScreenDef d, bool fresh)
        {
            if (d == null || !d.jp || !d.cards) { _cardAnim = false; _cardSparksAlive = false; _cardSig = null; return; }
            var sb = new System.Text.StringBuilder();
            foreach (var it in d.Items) sb.Append(it.name).Append('|').Append(it.icon).Append('|');
            string sig = sb.ToString();
            if (!fresh && sig == _cardSig) return;
            _cardSig = sig; _sparks.Clear(); _coins.Clear();
            _chestSfxLand = _chestSfxUp = _chestSfxOpen = false;
            CardLayout(d, out int n, out int cw, out int gap, out int sx, out int top, out int h);
            _cardRv = new int[n]; int end = 0, flipEnd = 0; var rng = new System.Random(sig.GetHashCode());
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
                int st = i * 3 + _cardLead + (d.chest ? 0 : CardDrop.Length), hold = d.chest ? 2 : lk.tier == 2 ? 30 : lk.tier == 1 ? 13 : 2, rv = st + hold;      // 宝箱: 品は開いた 4 コマ後に止まる (rv + 2)
                _cardRv[i] = rv;
                var r = new RectInt((sx + i * (cw + gap)) * K, top * K, cw * K, h * K);
                if (lk.tier > 0 || d.chest)
                {
                    for (int f = st; f < rv; f++)          // タメの間、 縁から立ちのぼる粒
                    {
                        float p = (f - st) / (float)hold; int cnt = lk.tier == 2 ? 1 + (int)(p * 5f) : p > 0.3f ? 1 : 0;
                        for (int k = 0; k < cnt; k++)
                        {
                            Perim(rng, r, out float x, out float y);
                            Color32 scol = !d.chest && lk.tier == 2 ? PrismColor((float)rng.NextDouble(), 0.95f, 1f) : (!d.chest && lk.tier == 1 ? OfferGoldHi : lk.edge);
                            _sparks.Add(new Spark { t0 = f, x = x, y = y, vx = SparkVx[rng.Next(4)], vy = -(8 + rng.Next(3) * 4), life = 7 + rng.Next(5), size = d.chest ? ChestPx : K, col = scol, drag = 1f });
                        }
                    }
                    int burst = d.chest ? (lk.tier == 2 ? 44 : lk.tier == 1 ? 12 : 6) : lk.tier == 2 ? 48 : 18; float cx = r.x + r.width / 2f, cy = r.y + r.height / 2f;
                    for (int k = 0; k < burst; k++)      // めくった瞬間に弾ける粒
                    {
                        Perim(rng, r, out float x, out float y);
                        float dx = x - cx, dy = y - cy, len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy)), sp = lk.tier == 2 ? 28f + (float)rng.NextDouble() * 36f : 16f + (float)rng.NextDouble() * 16f;
                        Color32 scol = !d.chest && lk.tier == 2 ? PrismColor((float)rng.NextDouble(), 0.95f, 1f) : (!d.chest && lk.tier == 1 ? OfferGoldHi : lk.edge);
                        _sparks.Add(new Spark { t0 = rv + 2, x = x, y = y, vx = dx / len * sp, vy = dy / len * sp, life = lk.tier == 2 ? 10 + rng.Next(8) : 7 + rng.Next(4), size = d.chest ? ChestPx : lk.tier == 2 && rng.Next(5) < 2 ? 2 * K : K, col = scol, drag = 0.82f });
                    }
                }
                flipEnd = Mathf.Max(flipEnd, rv + 5);
                end = Mathf.Max(end, rv + 5 + (lk.tier == 2 ? 20 : lk.tier == 1 ? 10 : 3));
            }
            // A-11: 提示カードは最後の札がめくり終わった直後に操作・▼・用語下線を即解放し、余韻スパークのみ裏で継続する
            _cardSparkEnd = end + 6;
            _cardEnd = d.chest ? _cardSparkEnd : flipEnd + 1;
            _cardSparksAlive = !d.chest && n > 0 && _cardSparkEnd > _cardEnd;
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
            int gold = ChestGoldOf(d);      // 金額は、 開いてから 1 コマに 1 ずつ上がっていく (枠なし・金貨アイコン + 暗影文字)
            string gtxt = k >= 4 && gold > 0 ? "+" + Mathf.Min(gold, k - 3) + "G" : (k >= 0 && gold == 0 && !string.IsNullOrEmpty(d.chestGold) ? d.chestGold : null);
            if (!string.IsNullOrEmpty(gtxt))
            {
                int gx = d.w / 2 + w / 2 + 8, gy = ChestBottom - 20;
                var coinIc = Game2DKit.UiIcon("coin");
                if (coinIc != null) { hp.Sprite(coinIc, gx * K, (gy + 1) * K, coinIc.w * K, coinIc.h * K); gx += coinIc.w + 2; }
                TextKShadow(hp, gtxt, gx * K, gy * K, 4, Game2DKit.Gold, K);
            }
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
            // 品静止後: 枠なしで品名 1 行をレアリティ色 + 暗影で常設表示 (呪いがある時はその直上に枠なしで配置)
            bool settled = done || k >= RisePct.Length - 1;
            int nameTopY = top - HaloR * ChestScale;
            if (settled && !string.IsNullOrEmpty(it.name))
            {
                var lk = LookOf(it);
                string ntxt = Game2DJpFont.Clip(it.name, d.w - 32);
                int nw = Game2DJpFont.Width(ntxt);
                int nx = (d.w - nw) / 2, ny = Mathf.Max(32, top - HaloR * ChestScale - Game2DJpFont.Cell - 6);
                TextKShadow(hp, ntxt, nx * K, ny * K, K, lk.name, K);
                nameTopY = ny;
            }
            // 〈呪物の賽〉の呪い表示: 宝箱画面では枠なしの赤字 + 暗影で品名の直上へ描画する（ホバー時の ItemTip でも併記）
            if (!white && !string.IsNullOrEmpty(it.curse))
            {
                string ctxt = Game2DJpFont.Clip(it.curse, d.w - 32);
                int tw = Game2DJpFont.Width(ctxt);
                int cx = (d.w - tw) / 2, cy = Mathf.Max(18, nameTopY - Game2DJpFont.Cell - 3);
                TextKShadow(hp, ctxt, cx * K, cy * K, K, CurseTextCol, K);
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
            if (_def == null || !_def.cards) { _cardAnim = false; _cardSparksAlive = false; return false; }
            if (!_cardAnim)
            {
                if (_cardSparksAlive)
                {
                    int stk = Mathf.FloorToInt((Time.unscaledTime - _cardT0) / CardTick);
                    if (stk >= _cardSparkEnd) { _cardSparksAlive = false; _dirty = true; }
                    else if (stk != _cardTick) { _cardTick = stk; _dirty = true; }
                }
                return false;
            }
            bool space = Input.GetKeyDown(KeyCode.Space);
            bool press = Input.GetMouseButtonDown(0) || Input.anyKeyDown;
            if (space) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;      // Space 早送りが背後のマップ行動へ貫通しないように
            int tk = Mathf.FloorToInt((Time.unscaledTime - _cardT0) / CardTick);
            if (_def.chest && _def.Items.Count > 0)
            {
                int tier = LookOf(_def.Items[0]).tier;
                if (press)
                {
                    if (!_chestSfxOpen) { _chestSfxOpen = true; Game2DSfx.PlayOrFallback("chest_open", "pot_open", 0.9f, 1f); }
                }
                else
                {
                    if (!_chestSfxLand && tk >= 3) { _chestSfxLand = true; Game2DSfx.PlayOrFallback("chest_land", "pot_close", 0.9f, 1.0f, -1f, 0.9f); }
                    if (!_chestSfxUp && ((_chestHold == 2 && tk >= ChestUp) || (_chestHold < tier && tk >= _cardLead - 2)))
                    {
                        _chestSfxUp = true;
                        Game2DSfx.Play("flare_burst", 0.95f, 1.05f);
                    }
                    if (!_chestSfxOpen && tk >= _cardLead)
                    {
                        _chestSfxOpen = true;
                        Game2DSfx.PlayOrFallback("chest_open", "pot_open", 1f, tier == 2 ? 1.12f : tier == 1 ? 1.05f : 1f);
                        if (tier == 2) Game2DSfx.PlayDelayedOrFallback("chest_legendary", "floor_up", 0.08f, 0.8f, 1.0f, -1f, 1.1f);
                    }
                }
            }
            if (press) { _cardAnim = false; _cardSparksAlive = false; _dirty = true; return true; }
            if (tk >= _cardEnd) { _cardAnim = false; _cardTick = tk; if (tk >= _cardSparkEnd) _cardSparksAlive = false; _dirty = true; return false; }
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
            if (IsOfferCards(d)) DrawCardHeader(_hi, d);
            DrawCardsHi(_hi, d, _cardAnim ? _cardTick : int.MaxValue);
            if (!_cardAnim && !string.IsNullOrEmpty(d.adviceLabel) && d.advice >= 0)      // デバッグ: BOT の選ぶ札の枠 (札は高精細の層なので、 その上に重ねる)
            {
                var av = Reuse(ref _ovBuf, p.w, p.h); DrawAdvice(av, d);
                for (int y = 0; y < p.h; y++) for (int x = 0; x < p.w; x++) { var c = av.px[(p.h - 1 - y) * p.w + x]; if (c.a >= 128) _hi.Rect(x * K, y * K, K, K, c); }
            }
            bool chestTip = d.chest && !_cardAnim && _hoverRow == 0 && _rowR.Count > 0 && d.Items.Count > 0;
            if (_termHover != null || chestTip)
            {
                var ov = Reuse(ref _ovBuf, p.w, p.h);
                if (chestTip) ItemTip(ov, d.Items[0], _rowR[0]);
                else
                {
                    // B-3: ホバー中の提示カード本文を隠さないよう、該当カードの矩形を避けて横または余白帯へ配置
                    RectInt avoidCard = default;
                    if (!d.chest && _rowR.Count > 0)
                    {
                        var midPt = new Vector2Int(_termHoverAt.x + _termHoverAt.width / 2, _termHoverAt.y + _termHoverAt.height / 2);
                        for (int ri = 0; ri < _rowR.Count; ri++)
                            if (_rowR[ri].Contains(midPt)) { avoidCard = _rowR[ri]; break; }
                    }
                    TermText.Tip(ov, _termHover, _termHoverAt, avoidCard, allowLeftClick: false);
                }
                for (int y = 0; y < p.h; y++) for (int x = 0; x < p.w; x++) { var c = ov.px[(p.h - 1 - y) * p.w + x]; if (c.a >= 128) _hi.Rect(x * K, y * K, K, K, c); }
            }
            if (_tex == null || _tex.width != W || _tex.height != H) { _tex = Resize(_tex, W, H); if (_img != null) _img.texture = _tex; }
            _hi.Apply(_tex);
        }

        private void DrawCardsHi(KitPix hp, ScreenDef d, int tick)
        {
            var items = d.Items; CardLayout(d, out int n, out int cw, out int gap, out int sx, out int top, out int h); if (n == 0) return;
            bool done = tick == int.MaxValue || _cardRv.Length < n;
            while (_faceBuf.Count < n) _faceBuf.Add(null);
            for (int i = 0; i < n; i++) _rowR.Add(new RectInt(sx + i * (cw + gap), top, cw, h));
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
            int bufW = (cw + 2 * CardBufPad) * K, bufH = (h + 2 * CardBufPad) * K;
            int selRings = done ? 5 : Mathf.Clamp(tick - (_cardEnd - 6) + 1, 0, 5);
            for (int pass = 0; pass < 2; pass++)
            {
                if (d.chest) break;
                if (pass == 1) { if (dim <= 0f) break; Blend(hp, DimCol, dim); }
                for (int i = 0; i < n; i++)
                {
                    var it = items[i]; var pal = PaletteOf(it);
                    int xD = sx + i * (cw + gap);
                    int arr = i * 3 + _cardLead, st = arr + CardDrop.Length, rv = done ? 0 : _cardRv[i], f = done ? 9999 : tick - rv;
                    if (!done && tick < arr) continue;
                    float pr = done || tick >= rv ? 1f : Mathf.Max(0, tick - st) / (float)Mathf.Max(1, rv - st);
                    // 伝説のタメは、 暗くした窓の上に描く (2 周目)
                    bool late = !done && pal.tier == 2 && ((tick >= st && tick < rv && pr > 0.28f) || (f >= 0 && f < 2));
                    if (pass == 0 && late) { dim = Mathf.Max(dim, pr > 0.60f ? 0.46f : 0.24f); continue; }
                    if (pass == 1 && !late) continue;
                    if (_faceBuf[i] == null || _faceBuf[i].w != bufW || _faceBuf[i].h != bufH) _faceBuf[i] = new KitPix(bufW, bufH);
                    var buf = _faceBuf[i];
                    float prismU = done ? ((_glintTick % 24) / 24f) : ((Mathf.Max(0, tick - rv) / 2) % 24) / 24f;
                    if (pal.prismatic && !it.disabled) _glintOn = true;

                    if (f < 0)          // 伏せている (落ちてくる → タメ)。 めくる番が来るまでは全部同じ中立八角裏面
                    {
                        int k = tick - arr;
                        int yD = top + (k < CardDrop.Length ? CardDrop[k] : 0);
                        int jxD = xD;
                        if (pal.tier == 2 && pr > 0.55f) jxD += (tick % 2 == 1 ? 1 : -1) * (pr > 0.85f ? 2 : 1);
                        float step = pal.tier == 0 ? 0f : Mathf.Clamp01(pr * 1.15f);
                        DrawChamferShadow(hp, jxD, yD, cw, h, false);
                        if (pal.tier == 2 && pr > 0f)
                            DrawChamferAura(hp, jxD, yD, cw, h, 1 + (int)(pr * 4f), default, true, (pr * 0.9f) % 1f, 0.45f + 0.55f * pr);
                        else if (pal.tier == 1 && pr > 0.35f)
                            DrawChamferAura(hp, jxD, yD, cw, h, 2, OfferGoldHi, false, 0f, 0.45f + 0.45f * pr);
                        DrawCardBack(buf, cw, h, pal.tier, step, (pr * 0.85f) % 1f);
                        Blit(hp, buf, (jxD - CardBufPad) * K, (yD - CardBufPad) * K, bufW, 0f);
                        continue;
                    }

                    if (pal.tier == 2 && f == 2) flash = 0.42f;
                    else if (pal.tier == 2 && f == 3) flash = Mathf.Max(flash, 0.16f);

                    // 回転前半 (裏面縮小: f=0, 1)
                    if (f < 2)
                    {
                        DrawCardBack(buf, cw, h, pal.tier, pal.tier > 0 ? 1f : 0f, prismU);
                        int sw = Mathf.Max(8, (int)(bufW * (f == 0 ? 0.66f : 0.32f)) / 8 * 8);
                        Blit(hp, buf, (xD - CardBufPad) * K, (top - CardBufPad) * K, sw, 0f);
                        continue;
                    }
                    // 回転頂点 (縦フラッシュ＋背骨に寄り添う縦光条: f=2)
                    if (f == 2)
                    {
                        if (pal.tier >= 1) DrawEdgeFlare(hp, xD + cw / 2, top, h, pal.tier == 2);
                        Color32 ec = pal.tier == 2 ? new Color32(255, 252, 255, 255) : new Color32(255, 248, 220, 255);
                        hp.Rect((xD + cw / 2 - 4) * K, (top + 4) * K, 8 * K, (h - 8) * K, ec);
                        continue;
                    }

                    bool isSel = i == _sel && (done || tick >= _cardEnd - 6);
                    int selLift = 0;
                    if (i == _sel)
                    {
                        if (done) selLift = -4;
                        else if (tick >= _cardEnd - 6) selLift = Mathf.RoundToInt(-4f * Mathf.Clamp01((tick - (_cardEnd - 6)) / 6f));
                    }

                    // 回転後半 (表面展開: f=3, 4) — 展開幅に合わせた八角バースト後光
                    if (f < 5)
                    {
                        float scX = f == 3 ? 0.40f : 0.80f;
                        if (pal.tier >= 1)
                        {
                            int aw = Mathf.Max(16, Mathf.RoundToInt(cw * scX));
                            int ax = xD + (cw - aw) / 2;
                            if (pal.tier == 2)
                                DrawChamferAura(hp, ax, top, aw, h, f >= 4 ? 5 : 3, f == 3 ? FlashCol : default, f >= 4, prismU, Mathf.Max(0.25f, 1f - (f - 2) * 0.09f));
                            else
                                DrawChamferAura(hp, ax, top, aw, h, 3, f == 3 ? new Color32(255, 250, 224, 255) : OfferGoldHi, false, 0f, Mathf.Max(0.2f, 1f - (f - 2) * 0.16f));
                        }
                        RenderCardFace(buf, it, pal, cw, h, false, prismU, (xD - CardBufPad) * K, (top - CardBufPad) * K, null, false);
                        int sw = Mathf.Max(8, (int)(bufW * scX) / 8 * 8);
                        Blit(hp, buf, (xD - CardBufPad) * K, (top - CardBufPad) * K, sw, f == 3 ? 0.48f : 0.14f);
                        continue;
                    }

                    // 着地ホップ & 静止状態 (f >= 5)
                    var hop = pal.tier == 2 ? HopBig : pal.tier == 1 ? HopSmall : null;
                    int hk = f - 5;
                    int fyD = top + (hop != null && hk < hop.Length ? hop[hk] : 0) + selLift;

                    DrawChamferShadow(hp, xD, fyD, cw, h, isSel);

                    // バースト後光 & 常設プリズム後光 & 選択/ホバー後光
                    if (pal.prismatic)
                    {
                        float breath = 0.72f + 0.28f * (0.5f + 0.5f * Mathf.Sin(prismU * 6.283185f));
                        int pRings = f < 10 ? 5 : (isSel ? Mathf.Max(3, selRings) : (done && i == _hoverRow ? 4 : 3));
                        float pScale = f < 10 ? Mathf.Max(breath, 1f - (f - 2) * 0.08f) : (isSel ? breath : breath * 0.80f);
                        DrawChamferAura(hp, xD, fyD, cw, h, pRings, default, true, prismU, pScale);
                    }
                    else
                    {
                        if (pal.tier == 1 && f < 7)
                            DrawChamferAura(hp, xD, fyD, cw, h, 3, OfferGoldHi, false, 0f, Mathf.Max(0.2f, 1f - (f - 2) * 0.16f));
                        if (isSel && selRings > 0)
                            DrawChamferAura(hp, xD, fyD, cw, h, selRings, Mix(pal.hi, OfferBone, 0.42f), false, 0f, 1f);
                        else if (done && i == _hoverRow && i != _sel)
                            DrawChamferAura(hp, xD, fyD, cw, h, 2, Mix(pal.hi, OfferBone, 0.35f), false, 0f, 0.78f);
                    }

                    int oxPx = (xD - CardBufPad) * K, oyPx = (fyD - CardBufPad) * K;
                    RenderCardFace(buf, it, pal, cw, h, isSel, prismU, oxPx, oyPx, done ? _termR : null, done || f >= 7);
                    bool settledSel = n > 1 && (done || tick >= _cardEnd - 6);
                    float dimAmt = settledSel && !isSel ? (done && i == _hoverRow ? 0.06f : 0.18f) : 0f;
                    Blit(hp, buf, oxPx, oyPx, bufW, 0f, dimAmt);
                    if (settledSel && isSel) DrawSelectionChevron(hp, xD + cw / 2, fyD - 1);
                }
            }
            int sparkTick = !done ? tick : (_cardSparksAlive ? _cardTick : int.MaxValue);
            if (sparkTick != int.MaxValue)
            {
                foreach (var s in _sparks)
                {
                    int k = sparkTick - s.t0; if (k < 0 || k >= s.life) continue;
                    float px = s.x, py = s.y, vx = s.vx, vy = s.vy;
                    for (int j = 0; j < k; j++) { px += vx; py += vy; vx *= s.drag; vy *= s.drag; }
                    int g = s.size >= ChestPx ? ChestPx : K;      // 宝箱の粒は絵の画素の格子に乗せる
                    hp.Rect(Mathf.FloorToInt(px / g) * g, Mathf.FloorToInt(py / g) * g, s.size, s.size, k < 2 ? FlashCol : k < s.life - 3 ? s.col : Mix(CardBody, s.col, 0.45f));
                }
                if (!done && flash > 0f) Blend(hp, FlashCol, flash);
            }
        }

        private static Color32 Mix(Color32 a, Color32 b, float t)
        {
            if (t <= 0f) return new Color32(a.r, a.g, a.b, 255);
            if (t >= 1f) return new Color32(b.r, b.g, b.b, 255);
            return new Color32((byte)(a.r + (b.r - a.r) * t), (byte)(a.g + (b.g - a.g) * t), (byte)(a.b + (b.b - a.b) * t), 255);
        }

        /// <summary>Porter-Duff SrcOver 合成 (半透過黒曜スクリム上の影・グロー・暗転も自然に馴染む)。</summary>
        private static Color32 BlendOver(Color32 dst, Color32 src, float alpha)
        {
            if (alpha <= 0f) return dst;
            if (alpha >= 1f) return new Color32(src.r, src.g, src.b, 255);
            if (dst.a == 255)
                return new Color32((byte)(dst.r + (src.r - dst.r) * alpha), (byte)(dst.g + (src.g - dst.g) * alpha), (byte)(dst.b + (src.b - dst.b) * alpha), 255);
            float sa = alpha, da = dst.a * (1f / 255f), oma = 1f - sa;
            float outA = sa + da * oma;
            if (outA <= 0.0001f) return new Color32(0, 0, 0, 0);
            float inv = 1f / outA;
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt((src.r * sa + dst.r * da * oma) * inv), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt((src.g * sa + dst.g * da * oma) * inv), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt((src.b * sa + dst.b * da * oma) * inv), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
        }

        /// <summary>作図面の全体を色 c へ t だけ寄せる (伝説のタメの暗転・めくった瞬間の白)。 透明な画素はそのまま、 半透過スクリムは自然に濃くなる。</summary>
        private static void Blend(KitPix hp, Color32 c, float t)
        {
            var px = hp.px; int n = px.Length, ti = Mathf.Clamp((int)(t * 256f), 0, 256);
            for (int i = 0; i < n; i++)
            {
                var o = px[i]; if (o.a == 0) continue;
                if (o.a == 255)
                    px[i] = new Color32((byte)(o.r + (((c.r - o.r) * ti) >> 8)), (byte)(o.g + (((c.g - o.g) * ti) >> 8)), (byte)(o.b + (((c.b - o.b) * ti) >> 8)), 255);
                else
                    px[i] = BlendOver(o, c, t);
            }
        }

        /// <summary>1 dot (4×4 画素) を直接書き込む高速ヘルパー。</summary>
        private static void DotPx(KitPix f, int dx, int dy, Color32 c)
        {
            int x0 = dx * K, y0 = dy * K;
            if (x0 < 0 || y0 < 0 || x0 + K > f.w || y0 + K > f.h) return;
            var px = f.px; int w = f.w;
            for (int j = 0; j < K; j++)
            {
                int row = (f.h - 1 - (y0 + j)) * w + x0;
                px[row] = c; px[row + 1] = c; px[row + 2] = c; px[row + 3] = c;
            }
        }

        private static void DotPxA(KitPix f, int dx, int dy, Color32 c, float alpha)
        {
            if (alpha <= 0.004f) return;
            int x0 = dx * K, y0 = dy * K;
            if (x0 < 0 || y0 < 0 || x0 + K > f.w || y0 + K > f.h) return;
            var under = f.px[(f.h - 1 - y0) * f.w + x0];
            DotPx(f, dx, dy, BlendOver(under, c, alpha));
        }

        private static void DotRect(KitPix f, int dx, int dy, int dw, int dh, Color32 c)
        {
            if (dw <= 0 || dh <= 0) return;
            f.Rect(dx * K, dy * K, dw * K, dh * K, c);
        }

        private static bool InChamfer(int lx, int ly, int w, int h, int ch)
        {
            if (lx < 0 || ly < 0 || lx >= w || ly >= h) return false;
            if (lx + ly < ch) return false;
            if ((w - 1 - lx) + ly < ch) return false;
            if (lx + (h - 1 - ly) < ch) return false;
            if ((w - 1 - lx) + (h - 1 - ly) < ch) return false;
            return true;
        }

        private static int ChamferDistEdge(int lx, int ly, int w, int h, int ch)
        {
            int d = lx;
            if (ly < d) d = ly;
            int r = w - 1 - lx; if (r < d) d = r;
            int b = h - 1 - ly; if (b < d) d = b;
            int c1 = lx + ly - ch; if (c1 < d) d = c1;
            int c2 = r + ly - ch; if (c2 < d) d = c2;
            int c3 = lx + b - ch; if (c3 < d) d = c3;
            int c4 = r + b - ch; if (c4 < d) d = c4;
            return d;
        }

        /// <summary>提示カード画面の儀式ヘッダ: 中央「── ◆ 題 ◆ ──」、 右副題 (HP・所持金・山札・今の賽)、 任意の中央注意帯。</summary>
        private static void DrawCardHeader(KitPix hp, ScreenDef d)
        {
            int wD = d.w, cx = wD / 2;
            string title = d.title ?? "";
            int twD = Game2DJpFont.Width(title);
            TextKShadow(hp, title, (cx * K) - (twD * K) / 2, 6 * K, K, OfferGoldGl, 2);

            int subLeftD = wD - 16;
            if (!string.IsNullOrEmpty(d.sub))
            {
                const int SK = 3;
                int maxSubPx = Mathf.Max(48 * K, (wD - 16 - (cx + twD / 2 + 12)) * K);
                string subTxt = Game2DJpFont.Clip(d.sub, maxSubPx / SK);
                int subW = Game2DJpFont.Width(subTxt) * SK;
                int subX = (wD - 16) * K - subW;
                subLeftD = subX / K;
                TextKShadow(hp, subTxt, subX, 8 * K, SK, new Color32(198, 190, 174, 255), 2);
            }

            int lineL1 = cx - twD / 2 - 10;
            int lineL0 = Mathf.Max(24, lineL1 - 46);
            int lineR0 = cx + twD / 2 + 10;
            int lineR1 = Mathf.Min(wD - 24, Mathf.Min(lineR0 + 46, subLeftD - 8));
            int spanL = Mathf.Max(1, lineL1 - lineL0);
            for (int x = lineL0; x < lineL1; x++)
                DotPxA(hp, x, 12, OfferGoldMd, 0.25f + 0.70f * ((x - lineL0) / (float)spanL));
            int spanR = Mathf.Max(1, lineR1 - lineR0);
            for (int x = lineR0; x < lineR1; x++)
                DotPxA(hp, x, 12, OfferGoldMd, 0.25f + 0.70f * (1f - (x - lineR0) / (float)spanR));
            for (int q = 0; q < 2; q++)
            {
                int dx = q == 0 ? lineL1 + 2 : lineR0 - 3;
                if (q == 1 && dx + 2 >= subLeftD) continue;
                DotPx(hp, dx, 11, OfferGoldHi);
                DotPx(hp, dx - 1, 12, OfferGoldHi); DotPx(hp, dx, 12, OfferGoldGl); DotPx(hp, dx + 1, 12, OfferGoldHi);
                DotPx(hp, dx, 13, OfferGoldMd);
            }

            if (!string.IsNullOrEmpty(d.note))
            {
                const int NK = 3;
                string noteClip = Game2DJpFont.Clip(d.note, (wD - 56) * K / NK);
                int nwD = Mathf.Min(wD - 40, (Game2DJpFont.Width(noteClip) * NK) / K + 20);
                int nx0 = cx - nwD / 2;
                DotRect(hp, nx0, 21, nwD, 11, new Color32(34, 24, 14, 255));
                DotRect(hp, nx0, 21, nwD, 1, OfferGoldMd);
                DotRect(hp, nx0, 31, nwD, 1, OfferGoldDk);
                int ntwPx = Game2DJpFont.Width(noteClip) * NK;
                TextKShadow(hp, noteClip, cx * K - ntwPx / 2, 23 * K, NK, OfferGoldHi, 1);
            }
        }

        /// <summary>八角面取りカードのドロップシャドウ (カード下端・右端の露出帯のみ高速走査)。</summary>
        private static void DrawChamferShadow(KitPix hp, int x0, int y0, int cw, int ch, bool selected)
        {
            const int OutCh = 4;
            int shX = selected ? 3 : 2, shY = selected ? 5 : 3;
            float alpha = selected ? 0.52f : 0.36f;
            var shCol = new Color32(4, 3, 6, 255);
            for (int ly = 0; ly < ch; ly++)
            {
                int cut = Mathf.Max(0, Mathf.Max(OutCh - ly, OutCh - (ch - 1 - ly)));
                int lx0 = cut, lx1 = cw - 1 - cut;
                int sy = ly + shY;
                if (sy >= ch)
                {
                    for (int lx = lx0; lx <= lx1; lx++) DotPxA(hp, x0 + lx + shX, y0 + sy, shCol, alpha);
                }
                else
                {
                    int cutC = Mathf.Max(0, Mathf.Max(OutCh - sy, OutCh - (ch - 1 - sy)));
                    int coverR = cw - 1 - cutC;
                    int startX = Mathf.Max(lx0, coverR - shX + 1);
                    for (int lx = startX; lx <= lx1; lx++) DotPxA(hp, x0 + lx + shX, y0 + sy, shCol, alpha);
                }
            }
        }

        /// <summary>八角面取り外周に沿う後光リング (外周 1 dot 帯のみ走査して 12fps でも極小コスト)。</summary>
        private static void DrawChamferAura(KitPix hp, int x0, int y0, int cw, int ch, int rings, Color32 col, bool prismatic, float prismU, float alphaScale)
        {
            const int OutCh = 4;
            int maxR = Mathf.Clamp(rings, 0, AuraLv.Length);
            if (maxR <= 0 || alphaScale <= 0.01f) return;
            for (int r = maxR; r >= 1; r--)
            {
                float a = AuraLv[r - 1] * alphaScale;
                if (a <= 0.01f) continue;
                int ew = cw + 2 * r, eh = ch + 2 * r, ech = OutCh + r;
                for (int ey = 0; ey < eh; ey++)
                {
                    int cut = Mathf.Max(0, Mathf.Max(ech - ey, ech - (eh - 1 - ey)));
                    int exL = cut, exR = ew - 1 - cut;
                    if (ey == 0 || ey == eh - 1)
                    {
                        for (int ex = exL; ex <= exR; ex++)
                        {
                            int lx = ex - r, ly = ey - r;
                            var c = prismatic ? PrismColor((lx / (float)cw) * 0.45f + (ly / (float)ch) * 0.78f + prismU, 1f, 1f) : col;
                            DotPxA(hp, x0 + lx, y0 + ly, c, a);
                        }
                    }
                    else
                    {
                        int ly = ey - r;
                        int lxL = exL - r, lxR = exR - r;
                        var cL = prismatic ? PrismColor((lxL / (float)cw) * 0.45f + (ly / (float)ch) * 0.78f + prismU, 1f, 1f) : col;
                        var cR = prismatic ? PrismColor((lxR / (float)cw) * 0.45f + (ly / (float)ch) * 0.78f + prismU, 1f, 1f) : col;
                        DotPxA(hp, x0 + lxL, y0 + ly, cL, a);
                        if (exR != exL) DotPxA(hp, x0 + lxR, y0 + ly, cR, a);
                    }
                }
            }
        }

        /// <summary>めくり頂点 (f=2) でカードの背骨に沿う縦光条フラッシュ。</summary>
        private static void DrawEdgeFlare(KitPix hp, int cxD, int topD, int hD, bool prismatic)
        {
            var fc = prismatic ? new Color32(248, 236, 255, 255) : new Color32(255, 236, 170, 255);
            int maxR = prismatic ? 9 : 6;
            for (int dx = -maxR; dx <= maxR; dx++)
            {
                int ad = Mathf.Abs(dx);
                float a = ad <= 3 ? (prismatic ? 0.65f : 0.50f) : ad <= 6 ? (prismatic ? 0.36f : 0.22f) : 0.18f;
                for (int dy = 2; dy < hD - 2; dy++) DotPxA(hp, cxD + dx, topD + dy, fc, a);
            }
        }

        /// <summary>選択中カードの真上に描く高コントラスト象牙▼カーソル (A-11: 明象牙 + 暗縁取りで金・プリズム発光上でも視認性確保)。</summary>
        private static void DrawSelectionChevron(KitPix hp, int cxD, int tipYD)
        {
            var ivoryBright = new Color32(255, 253, 240, 255);
            for (int r = 0; r < 5; r++)
            {
                int half = 4 - r;
                int y = tipYD - (4 - r);
                DotPx(hp, cxD - half - 1, y, OfferEdge);
                DotPx(hp, cxD + half + 1, y, OfferEdge);
                if (r == 0)
                    for (int dx = -half - 1; dx <= half + 1; dx++) DotPx(hp, cxD + dx, y - 1, OfferEdge);
                for (int dx = -half; dx <= half; dx++)
                {
                    Color32 col = r == 0 ? ivoryBright : r <= 2 ? OfferBone : OfferGoldGl;
                    DotPx(hp, cxD + dx, y, col);
                }
            }
            DotPx(hp, cxD, tipYD + 1, OfferEdge);
        }

        /// <summary>カードの絵 src を (x, y) へ、 横幅 drawW に縮めて (真ん中寄せ・めくる動き) 打つ。 四隅の透過 (a=0) は抜く。</summary>
        private static void Blit(KitPix hp, KitPix src, int x, int y, int drawW, float white, float dimAmt = 0f)
        {
            drawW = Mathf.Clamp(drawW, 8, src.w); int ox = x + (src.w - drawW) / 2 / K * K, wi = (int)(white * 256f), di = (int)(dimAmt * 256f);
            bool sameW = drawW == src.w;
            for (int j = 0; j < src.h; j++)
            {
                int Y = y + j; if (Y < 0 || Y >= hp.h) continue;
                int dr = (hp.h - 1 - Y) * hp.w, sr = (src.h - 1 - j) * src.w;
                for (int i = 0; i < drawW; i++)
                {
                    int X = ox + i; if (X < 0 || X >= hp.w) continue;
                    var c = src.px[sr + (sameW ? i : i * src.w / drawW)];
                    if (c.a == 0) continue;
                    if (wi > 0) c = new Color32((byte)(c.r + (((FlashCol.r - c.r) * wi) >> 8)), (byte)(c.g + (((FlashCol.g - c.g) * wi) >> 8)), (byte)(c.b + (((FlashCol.b - c.b) * wi) >> 8)), c.a);
                    else if (di > 0) c = new Color32((byte)(c.r + (((DimCol.r - c.r) * di) >> 8)), (byte)(c.g + (((DimCol.g - c.g) * di) >> 8)), (byte)(c.b + (((DimCol.b - c.b) * di) >> 8)), c.a);
                    hp.px[dr + X] = c.a == 255 ? c : BlendOver(hp.px[dr + X], c, c.a * (1f / 255f));
                }
            }
        }

        /// <summary>八角面取りカード裏面 (四隅透過)。 中立色から金／プリズムのタメ変色へ滑らかに移行する。</summary>
        private static void DrawCardBack(KitPix f, int cw, int ch, int tier, float step, float phase)
        {
            f.Clear();
            int x0 = CardBufPad, y0 = CardBufPad;
            int bezel = cw >= 120 ? 7 : 5, outCh = 4, inCh = cw >= 120 ? 9 : 6;
            Color32 nDeep = new Color32(42, 32, 24, 255), nGrv = new Color32(24, 18, 14, 255),
                nBody = new Color32(96, 80, 62, 255), nMid = new Color32(134, 114, 90, 255),
                nHi = new Color32(180, 158, 128, 255), nGl = new Color32(222, 206, 178, 255),
                nWell = new Color32(16, 14, 15, 255);
            Color32 outCol = tier == 2 ? Mix(OfferEdge, new Color32(148, 134, 188, 255), step) : OfferEdge;

            // 外周 1 dot 輪郭 (八角透過)
            int ew = cw + 2, eh = ch + 2, ech = outCh + 1;
            for (int ly = -1; ly <= ch; ly++)
                for (int lx = -1; lx <= cw; lx++)
                    if (InChamfer(lx + 1, ly + 1, ew, eh, ech) && !InChamfer(lx, ly, cw, ch, outCh))
                        DotPx(f, x0 + lx, y0 + ly, outCol);

            int ix0 = bezel, iy0 = bezel, iw = cw - 2 * bezel, ih = ch - 2 * bezel;
            Color32 wCol = tier == 2 ? Mix(nWell, PalLegend.well, step) : nWell;
            for (int ly = 0; ly < ch; ly++)
            {
                for (int lx = 0; lx < cw; lx++)
                {
                    if (!InChamfer(lx, ly, cw, ch, outCh)) continue;
                    bool inCav = InChamfer(lx - ix0, ly - iy0, iw, ih, inCh);
                    if (!inCav)
                    {
                        int dOut = ChamferDistEdge(lx, ly, cw, ch, outCh);
                        int cdIn = ChamferDistEdge(lx - ix0, ly - iy0, iw, ih, inCh);
                        int dl = lx, dr = cw - 1 - lx, dt = ly, db = ch - 1 - ly;
                        bool onLit = (dt <= dl && dt <= dr && dt <= db) || (dl < dt && dl <= db && dl < dr);
                        bool inCor = (lx < bezel + inCh || lx >= cw - bezel - inCh) && (ly < bezel + inCh || ly >= ch - bezel - inCh);
                        Color32 cN = cdIn == -1 ? (inCor && onLit ? nGl : inCor ? nHi : nMid)
                            : cdIn == -2 ? (inCor ? nMid : OfferEdge)
                            : dOut == 0 ? (onLit ? nHi : nDeep)
                            : dOut == 1 ? (onLit ? (inCor ? nHi : nMid) : nBody)
                            : dOut == 2 ? (onLit ? nMid : Mix(nDeep, nBody, 0.70f))
                            : dOut == 3 && bezel >= 6 ? nGrv
                            : (onLit ? nBody : Mix(nDeep, nBody, 0.62f));
                        Color32 c = cN;
                        if (tier == 1 && step > 0.01f)
                        {
                            Color32 cT = cdIn == -1 ? (inCor && onLit ? PalGold.gl : PalGold.hi)
                                : dOut <= 1 ? (onLit ? PalGold.hi : PalGold.mid)
                                : dOut == 3 && bezel >= 6 ? PalGold.groove
                                : (onLit ? PalGold.mid : PalGold.body);
                            c = Mix(cN, cT, step);
                        }
                        else if (tier == 2 && step > 0.01f)
                        {
                            float ph = (lx / (float)cw) * 0.42f + (ly / (float)ch) * 0.85f + phase;
                            c = Mix(cN, PrismColor(ph, 0.92f, dOut <= 2 ? 0.98f : 0.86f), step);
                        }
                        DotPx(f, x0 + lx, y0 + ly, c);
                    }
                    else
                    {
                        int cd = ChamferDistEdge(lx - ix0, ly - iy0, iw, ih, inCh);
                        Color32 c;
                        if (cd == 0) c = new Color32(6, 5, 8, 255);
                        else if (cd == 4)
                        {
                            Color32 ec = (tier == 2 && step > 0.2f) ? PrismColor((lx + ly) / 200f + phase, 0.85f, 0.90f)
                                : tier == 1 ? Mix(nMid, PalGold.hi, step) : nMid;
                            c = Mix(wCol, ec, 0.48f + 0.40f * step);
                        }
                        else c = wCol;
                        DotPx(f, x0 + lx, y0 + ly, c);
                    }
                }
            }

            // 中央対称の菱形紋章 + 四方刻み
            int cx = x0 + cw / 2, cy = y0 + ch / 2;
            Color32 cDm = tier == 2 && step > 0.01f ? Mix(nMid, PrismColor(phase + 0.25f, 0.95f, 0.95f), step)
                : tier == 1 && step > 0.01f ? Mix(nMid, PalGold.hi, step) : nMid;
            Color32 cDh = tier == 2 && step > 0.01f ? Mix(nHi, new Color32(255, 248, 255, 255), step)
                : tier == 1 && step > 0.01f ? Mix(nHi, PalGold.gl, step) : nHi;
            bool compact = cw < 120;
            int[] rads = compact ? new[] { 18, 14, 10, 7, 3 } : new[] { 22, 18, 13, 9, 4 };
            Color32[] cols = { cDm, wCol, cDh, wCol, cDh };
            for (int ri = 0; ri < rads.Length; ri++)
            {
                int r = rads[ri]; var rc = cols[ri];
                for (int dy = -r; dy <= r; dy++)
                {
                    int wr = r - Mathf.Abs(dy);
                    DotRect(f, cx - wr, cy + dy, wr * 2 + 1, 1, rc);
                }
            }
            int tickOff = compact ? 23 : 28;
            DotRect(f, cx - 1, cy - tickOff - 1, 2, 2, cDh);
            DotRect(f, cx - 1, cy + tickOff - 1, 2, 2, cDh);
            DotRect(f, cx - tickOff - 1, cy - 1, 2, 2, cDh);
            DotRect(f, cx + tickOff - 1, cy - 1, 2, 2, cDh);
        }

        /// <summary>Option A (v8) 彫り込み金属枠 / 最新プリズム枠 (王冠なし・45°マイター角照光・全8辺均一呪い内縁・端子アート切抜き対応)。</summary>
        private static void DrawArchitecturalFrame(KitPix f, int cw, int ch, CardPalette pal, bool selected, bool rareTerminalGold, bool cursed, bool skipCavityFill, float prismU)
        {
            int x0 = CardBufPad, y0 = CardBufPad;
            bool isPrism = pal.prismatic;
            int bezel = cw >= 120 ? 7 : 5, outCh = 4, inCh = cw >= 120 ? 9 : 6;
            Color32 deep = pal.deep, groove = pal.groove, body = pal.body, mid = pal.mid, hi = pal.hi, gl = pal.gl, well = pal.well;
            if (selected && !isPrism)
            {
                hi = Mix(hi, new Color32(255, 252, 245, 255), 0.25f);
                mid = Mix(mid, new Color32(255, 250, 240, 255), 0.14f);
                body = Mix(body, mid, 0.22f);
            }

            // 1) 外周 1 dot 八角輪郭 (プリズムのみ柔らかなラベンダー輪郭)
            int ew = cw + 2, eh = ch + 2, ech = outCh + 1;
            Color32 outCol = isPrism ? new Color32(128, 118, 168, 255) : OfferEdge;
            for (int ly = -1; ly <= ch; ly++)
                for (int lx = -1; lx <= cw; lx++)
                    if (InChamfer(lx + 1, ly + 1, ew, eh, ech) && !InChamfer(lx, ly, cw, ch, outCh))
                        DotPx(f, x0 + lx, y0 + ly, outCol);

            // 2) 厚手ベゼル + 八角内腔
            int ix0 = bezel, iy0 = bezel, iw = cw - 2 * bezel, ih = ch - 2 * bezel;
            Color32 corGl = rareTerminalGold ? OfferGoldGl : gl;
            Color32 corHi = rareTerminalGold ? OfferGoldHi : hi;
            Color32 corMd = rareTerminalGold ? OfferGoldMd : mid;
            Color32 corDk = rareTerminalGold ? OfferGoldDk : deep;

            bool sweepOn = isPrism && prismU < 0.62f;
            float sweepPos = sweepOn ? ((prismU / 0.62f) * 1.30f - 0.15f) * (cw + ch) : -9999f;

            for (int ly = 0; ly < ch; ly++)
            {
                for (int lx = 0; lx < cw; lx++)
                {
                    if (!InChamfer(lx, ly, cw, ch, outCh)) continue;
                    bool inCav = InChamfer(lx - ix0, ly - iy0, iw, ih, inCh);
                    if (!inCav)
                    {
                        int dOut = ChamferDistEdge(lx, ly, cw, ch, outCh);
                        int cdIn = ChamferDistEdge(lx - ix0, ly - iy0, iw, ih, inCh);
                        int dl = lx, dr = cw - 1 - lx, dt = ly, db = ch - 1 - ly;
                        bool onTop = dt <= dl && dt <= dr && dt <= db;
                        bool onLeft = dl < dt && dl <= db && dl < dr;
                        bool onLit = onTop || onLeft;
                        bool inCor = (lx < bezel + inCh || lx >= cw - bezel - inCh) && (ly < bezel + inCh || ly >= ch - bezel - inCh);

                        Color32 c;
                        if (isPrism)
                        {
                            float ph = (lx / (float)cw) * 0.42f + (ly / (float)ch) * 0.85f + 0.04f + prismU;
                            if (cdIn == -1) c = cursed ? (onLit ? CurseGl : CurseHi) : PrismColor(ph, inCor ? 0.45f : 0.92f, inCor ? 1f : 0.99f);
                            else if (cdIn == -2) c = cursed ? CurseMd : (inCor ? PrismColor(ph, 0.45f, 1f) : PrismColor(ph + 0.08f, 0.92f, 0.81f));
                            else if (dOut == 0) c = PrismColor(ph, onLit ? 0.45f : 0.92f, onLit ? 1f : 0.99f);
                            else if (dOut == 1) c = PrismColor(ph, inCor ? 0.45f : 0.92f, inCor ? 1f : 0.99f);
                            else if (dOut == 2) c = onLit ? PrismColor(ph, 0.92f, 0.99f) : PrismColor(ph, 1f, 0.94f);
                            else if (dOut == 3 && bezel >= 6) c = PrismColor(ph + 0.08f, 0.92f, 0.81f);
                            else c = inCor ? PrismColor(ph, 0.92f, 0.99f) : PrismColor(ph + 0.05f, 0.95f, 0.88f);

                            if (sweepOn)
                            {
                                float dist = Mathf.Abs((lx + ly * 0.85f) - sweepPos);
                                if (dist < 12f)
                                {
                                    float sa = Mathf.Pow(1f - dist / 12f, 1.65f) * 0.56f;
                                    c = Mix(c, new Color32(255, 252, 255, 255), sa);
                                }
                            }
                        }
                        else
                        {
                            // Option A (v8) 重厚彫り込み金属枠: 直線辺は 100% 純種別/レアリティ色、 レア端子の金は四隅 (inCor) のみ
                            if (cdIn == -1) c = cursed ? (onLit ? CurseGl : CurseHi) : (inCor && onLit ? corGl : inCor ? corHi : mid);
                            else if (cdIn == -2) c = cursed ? CurseMd : (inCor ? corMd : OfferEdge);
                            else if (dOut == 0) c = onLit ? ((selected && onTop) ? gl : hi) : deep;
                            else if (dOut == 1) c = onLit ? (inCor ? corHi : mid) : body;
                            else if (dOut == 2) c = onLit ? mid : Mix(deep, body, 0.72f);
                            else if (dOut == 3 && bezel >= 6) c = groove;
                            else c = onLit ? body : Mix(deep, body, 0.62f);
                        }
                        DotPx(f, x0 + lx, y0 + ly, c);
                    }
                    else
                    {
                        int cd = ChamferDistEdge(lx - ix0, ly - iy0, iw, ih, inCh);
                        if (skipCavityFill)
                        {
                            // フルブリード端子絵の上に落とす内縁の落ち影
                            if (cd == 0)
                            {
                                if (ly - iy0 <= inCh || lx - ix0 <= inCh) DotPxA(f, x0 + lx, y0 + ly, new Color32(5, 4, 8, 255), 0.72f);
                                else DotPxA(f, x0 + lx, y0 + ly, corMd, 0.35f);
                            }
                            else if (cd == 1 && (ly - iy0 <= inCh + 1 || lx - ix0 <= inCh + 1))
                                DotPxA(f, x0 + lx, y0 + ly, new Color32(5, 4, 8, 255), 0.36f);
                            continue;
                        }
                        Color32 c;
                        if (cursed)
                        {
                            // 全 8 辺均一のクリムゾン呪い内枠 (上辺・左辺も明るく明瞭)
                            c = cd == 0 ? CurseHi
                                : cd == 1 ? Mix(well, CurseMd, 0.68f)
                                : cd == 2 ? Mix(well, CurseDk, 0.42f)
                                : well;
                        }
                        else if (cd == 0)
                        {
                            c = (ly - iy0 <= inCh || lx - ix0 <= inCh)
                                ? new Color32(6, 5, 8, 255)
                                : Mix(well, isPrism ? PrismColor((lx + ly) / 200f + prismU, 0.7f, 0.7f) : mid, 0.42f);
                        }
                        else if (cd == 1 && (ly - iy0 <= inCh + 1 || lx - ix0 <= inCh + 1))
                            c = Mix(new Color32(6, 5, 8, 255), well, 0.50f);
                        else c = well;
                        DotPx(f, x0 + lx, y0 + ly, c);
                    }
                }
            }

            // 3) 四隅の角金具 & コーナー装飾 (レア端子のみアンティーク金)
            int ornLvl = pal.orn + (rareTerminalGold && pal.orn < 2 ? 1 : 0);
            int[] cxs = { bezel + 2, cw - bezel - 3, bezel + 2, cw - bezel - 3 };
            int[] cys = { bezel + 2, bezel + 2, ch - bezel - 3, ch - bezel - 3 };
            int[] sxs = { 1, -1, 1, -1 };
            int[] sys = { 1, 1, -1, -1 };
            for (int ci = 0; ci < 4; ci++)
            {
                int cxc = cxs[ci], cyc = cys[ci], sx = sxs[ci], sy = sys[ci];
                Color32 cg, chc, cmc, cdc;
                if (isPrism)
                {
                    float ph = ci * 0.25f + 0.1f + prismU;
                    cg = new Color32(255, 255, 255, 255);
                    chc = PrismColor(ph, 0.85f, 1.00f);
                    cmc = PrismColor(ph, 0.92f, 0.92f);
                    cdc = PrismColor(ph, 0.85f, 0.78f);
                }
                else { cg = corGl; chc = corHi; cmc = corMd; cdc = Mix(corMd, corDk, 0.35f); }
                DotPx(f, x0 + cxc, y0 + cyc, (sx == 1 && sy == 1) ? cg : chc);
                DotPx(f, x0 + cxc + sx, y0 + cyc, cmc);
                DotPx(f, x0 + cxc, y0 + cyc + sy, cmc);
                if (ornLvl >= 1)
                    for (int k = 1; k < 4; k++) DotPx(f, x0 + cxc + sx * k, y0 + cyc - sy * k, k < 3 ? chc : cdc);
                if (ornLvl >= 2)
                    for (int k = 3; k < 11; k++)
                    {
                        DotPx(f, x0 + (sx > 0 ? k : cw - 1 - k), y0 + (sy > 0 ? 1 : ch - 2), sy > 0 ? chc : cmc);
                        DotPx(f, x0 + (sx > 0 ? 1 : cw - 2), y0 + (sy > 0 ? k : ch - 1 - k), sx > 0 ? chc : cmc);
                    }
            }

            // 4) サイドレールのリベット (レア端子も直線辺は種別色維持)
            int midY = ch / 2;
            int[] rys = { midY - 26, midY, midY + 26 };
            for (int ri = 0; ri < rys.Length; ri++)
            {
                int ry = rys[ri];
                if (ry <= 18 || ry >= ch - 18) continue;
                Color32 r1 = isPrism ? PrismColor(ry / (float)ch + prismU, 0.85f, 1f) : hi;
                Color32 r2 = isPrism ? PrismColor(ry / (float)ch + prismU, 0.85f, 0.78f) : deep;
                Color32 r1R = isPrism ? r1 : mid;
                DotPx(f, x0 + 3, y0 + ry, r1); DotPx(f, x0 + 3, y0 + ry + 1, r2);
                DotPx(f, x0 + cw - 4, y0 + ry, r1R); DotPx(f, x0 + cw - 4, y0 + ry + 1, r2);
            }

            // 5) フラッシュ埋め込みダイヤ象嵌 (王冠・黒枠抜き一切なし)
            int cx = x0 + cw / 2;
            if (isPrism || pal.orn >= 2 || rareTerminalGold)
            {
                int ty = y0 + 3;
                Color32 tm = isPrism ? PrismColor(0.18f + prismU, 0.90f, 0.88f) : corMd;
                Color32 th = isPrism ? PrismColor(0.18f + prismU, 0.72f, 0.98f) : corHi;
                Color32 tg = isPrism ? new Color32(255, 255, 255, 255) : corGl;
                DotPx(f, cx, ty - 1, tg);
                DotPx(f, cx - 2, ty, tm); DotPx(f, cx - 1, ty, th); DotPx(f, cx, ty, tg); DotPx(f, cx + 1, ty, th); DotPx(f, cx + 2, ty, tm);
                DotPx(f, cx, ty + 1, tm);
            }
            int by = y0 + ch - 4;
            Color32 bm = isPrism ? PrismColor(0.62f + prismU, 0.90f, 0.86f) : corMd;
            Color32 bh = isPrism ? PrismColor(0.62f + prismU, 0.72f, 0.98f) : corHi;
            Color32 bg = isPrism ? new Color32(255, 255, 255, 255) : corGl;
            DotPx(f, cx, by - 1, bg);
            DotPx(f, cx - 2, by, bm); DotPx(f, cx - 1, by, bh); DotPx(f, cx, by, bg); DotPx(f, cx + 1, by, bh); DotPx(f, cx + 2, by, bm);
            DotPx(f, cx, by + 1, bm);
        }

        /// <summary>六角先細リボンタグ (&lt; 出血 &gt;, &lt; 呪い 最大HP-5 &gt;, &lt; 攻撃 &gt; 等)。 高さ 11 dot・左右 45° 尖り＋宝石点。</summary>
        private static int DrawPointedTag(KitPix f, int cxDot, int yDot, string text, Color32 accent, Color32? bgOpt = null, Color32? textOpt = null, int padX = 24, int scale = 3)
        {
            int twPx = Game2DJpFont.Width(text) * scale;
            int pwPx = ((twPx + padX * 2 + K - 1) / K) * K;
            int pwD = pwPx / K;
            const int PhD = 11, HalfH = PhD / 2;
            int x0 = cxDot - pwD / 2;
            Color32 bg = bgOpt ?? Mix(new Color32(12, 10, 15, 255), accent, 0.14f);
            Color32 rimHi = Mix(accent, OfferBone, 0.32f);
            Color32 rimMd = accent;
            Color32 rimDk = Mix(new Color32(14, 10, 14, 255), accent, 0.45f);
            Color32 topSheen = Mix(bg, rimHi, 0.18f);

            for (int ly = 0; ly < PhD; ly++)
            {
                int tip = Mathf.Abs(ly - HalfH);
                int lx0 = tip, lx1 = pwD - 1 - tip;
                if (lx0 > lx1) continue;
                for (int lx = lx0; lx <= lx1; lx++)
                {
                    bool edge = ly == 0 || ly == PhD - 1 || lx == lx0 || lx == lx1;
                    Color32 c = edge
                        ? (ly == 0 ? rimHi : ly == PhD - 1 ? rimDk : ly < HalfH ? rimMd : rimDk)
                        : (ly == 1 ? topSheen : bg);
                    DotPx(f, x0 + lx, yDot + ly, c);
                }
            }
            if (pwD >= 6)
            {
                DotPx(f, x0 + 2, yDot + HalfH, rimHi);
                DotPx(f, x0 + pwD - 3, yDot + HalfH, rimHi);
            }
            Color32 tc = textOpt ?? Mix(accent, OfferBone, 0.56f);
            int tyPx = yDot * K + (PhD * K - Game2DJpFont.Cell * scale) / 2 + 1;
            TextKShadow(f, text, cxDot * K - twPx / 2, tyPx, scale, tc, 2);
            return PhD;
        }

        private static void DrawDivider(KitPix f, int x0, int x1, int y, Color32 colMid, Color32 colHi, bool prismatic, float prismU)
        {
            int cx = (x0 + x1) / 2;
            float half = Mathf.Max(1f, (x1 - x0) * 0.5f);
            float span = Mathf.Max(1f, x1 - x0);
            for (int x = x0; x < x1; x++)
            {
                float dist = Mathf.Abs(x - cx) / half;
                Color32 cm = prismatic ? PrismColor(((x - x0) / span) * 0.9f + prismU, 0.65f, 0.82f) : colMid;
                if (dist < 0.72f) DotPx(f, x, y, cm);
                else if (dist < 0.94f) DotPxA(f, x, y, cm, 0.45f);
            }
            Color32 ch = prismatic ? new Color32(255, 255, 255, 255) : colHi;
            DotPx(f, cx, y - 1, ch);
            DotPx(f, cx - 1, y, ch); DotPx(f, cx, y, Mix(ch, OfferBone, 0.6f)); DotPx(f, cx + 1, y, ch);
            DotPx(f, cx, y + 1, colMid);
        }

        /// <summary>1A: 秘宝・賽本体の拡大単色透かし + 静的 Bayer スポットライト (プリズムでも完全静止)。</summary>
        private static void DrawEnlargedWatermark(KitPix f, ModalItem it, int cxDot, int cyDot, int cw, int ch, int bezel, int inCh, CardPalette pal, bool compact)
        {
            int x0 = CardBufPad, y0 = CardBufPad;
            int cavW = cw - 2 * bezel, cavH = ch - 2 * bezel;
            bool isPrism = pal.prismatic;

            // 1) 静的 radial Bayer 4×4 スポットライト
            int radR = compact ? 32 : 38;
            Color32 spotCol = isPrism ? new Color32(158, 174, 224, 255) : pal.glow;
            for (int dy = -radR; dy <= radR; dy++)
            {
                int ly = cyDot + dy - y0;
                for (int dx = -radR; dx <= radR; dx++)
                {
                    int lx = cxDot + dx - x0;
                    if (!InChamfer(lx - bezel, ly - bezel, cavW, cavH, inCh)) continue;
                    if (ChamferDistEdge(lx - bezel, ly - bezel, cavW, cavH, inCh) <= 2) continue;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > radR) continue;
                    float t = Mathf.Pow(1f - d / radR, 1.85f);
                    float bay = Bayer4[((cyDot + dy) & 3) * 4 + ((cxDot + dx) & 3)] * (1f / 16f);
                    int lvl = (int)(t * 3.4f + bay * 0.85f);
                    if (lvl >= 1) DotPxA(f, cxDot + dx, cyDot + dy, spotCol, Mathf.Min(0.22f, lvl * 0.055f));
                }
            }

            // 2) アイテム本体の拡大単色シルエット透かし (5× / compact 4×、 タイトル手前で下方フェード)
            KitSrc ic = it.art18 == null && it.icon != null ? Game2DKit.ItemIcon(it.icon) : null;
            int srcW = it.art18 != null ? 18 : (ic != null ? ic.w : 0);
            int srcH = it.art18 != null ? 18 : (ic != null ? ic.h : 0);
            if (srcW <= 0 || srcH <= 0) return;

            int wmSc = it.art18 != null ? (compact ? 3 : 4) : (compact ? 4 : 5);
            int wx0 = cxDot - (srcW * wmSc) / 2;
            int wy0 = cyDot - (srcH * wmSc) / 2 + 2;
            Color32 wmCol = isPrism ? new Color32(88, 96, 128, 255) : pal.wm;
            int fadeY = cyDot + (compact ? 16 : 20);

            for (int j = 0; j < srcH; j++)
            {
                for (int i = 0; i < srcW; i++)
                {
                    Color32 sc = it.art18 != null ? it.art18[j * 18 + i] : ic.px[j * ic.w + i];
                    if (sc.a < 128) continue;
                    float lum = (0.299f * sc.r + 0.587f * sc.g + 0.114f * sc.b) * (1f / 255f);
                    float shade = 0.55f + 0.45f * lum;
                    for (int sy = 0; sy < wmSc; sy++)
                    {
                        int dyDot = wy0 + j * wmSc + sy;
                        float fade = dyDot > fadeY ? Mathf.Max(0f, 1f - (dyDot - fadeY) / 16f) : 1f;
                        if (fade <= 0.04f) continue;
                        int ly = dyDot - y0;
                        float a = (0.22f + 0.14f * shade) * fade;
                        for (int sx = 0; sx < wmSc; sx++)
                        {
                            int dxDot = wx0 + i * wmSc + sx;
                            int lx = dxDot - x0;
                            if (!InChamfer(lx - bezel, ly - bezel, cavW, cavH, inCh)) continue;
                            if (ChamferDistEdge(lx - bezel, ly - bezel, cavW, cavH, inCh) <= 2) continue;
                            DotPxA(f, dxDot, dyDot, wmCol, a);
                        }
                    }
                }
            }
        }

        /// <summary>秘宝・賽の前景アイコンを完全静止＋暗い落とし影のみで打つ (発光リム・アニメ一切なし)。</summary>
        private static void StampItemIconClean(KitPix f, ModalItem it, int cxDot, int cyDot, int targetDots)
        {
            KitSrc ic = it.art18 == null && it.icon != null ? Game2DKit.ItemIcon(it.icon) : null;
            int srcW = it.art18 != null ? 18 : (ic != null ? ic.w : 0);
            int srcH = it.art18 != null ? 18 : (ic != null ? ic.h : 0);
            if (srcW <= 0 || srcH <= 0) return;

            int targetPx = targetDots * K;
            int sc = Mathf.Max(1, targetPx / Mathf.Max(srcW, srcH));
            int sw = srcW * sc, sh = srcH * sc;
            int x0Px = cxDot * K - sw / 2, y0Px = cyDot * K - sh / 2;
            Color32 shCol = new Color32(4, 4, 8, 255);

            // 1) 静的な暗影をキャビティへアルファ合成
            for (int j = 0; j < srcH; j++)
            {
                for (int i = 0; i < srcW; i++)
                {
                    Color32 c = it.art18 != null ? it.art18[j * 18 + i] : ic.px[j * ic.w + i];
                    if (c.a < 128) continue;
                    int px0 = x0Px + i * sc + K, py0 = y0Px + j * sc + K + 2;
                    for (int dy = 0; dy < sc; dy++)
                    {
                        int py = py0 + dy; if (py < 0 || py >= f.h) continue;
                        int row = (f.h - 1 - py) * f.w;
                        for (int dx = 0; dx < sc; dx++)
                        {
                            int px = px0 + dx; if (px < 0 || px >= f.w) continue;
                            f.px[row + px] = BlendOver(f.px[row + px], shCol, 0.78f);
                        }
                    }
                }
            }

            // 2) 前景スプライト本体 (整数倍ニアレスト)
            for (int j = 0; j < srcH; j++)
            {
                for (int i = 0; i < srcW; i++)
                {
                    Color32 c = it.art18 != null ? it.art18[j * 18 + i] : ic.px[j * ic.w + i];
                    if (c.a < 16) continue;
                    if (it.disabled) c = new Color32((byte)(c.r >> 1), (byte)(c.g >> 1), (byte)(c.b >> 1), c.a);
                    int px0 = x0Px + i * sc, py0 = y0Px + j * sc;
                    if (c.a >= 250) f.Rect(px0, py0, sc, sc, new Color32(c.r, c.g, c.b, 255));
                    else
                    {
                        float a = c.a * (1f / 255f);
                        for (int dy = 0; dy < sc; dy++)
                        {
                            int py = py0 + dy; if (py < 0 || py >= f.h) continue;
                            int row = (f.h - 1 - py) * f.w;
                            for (int dx = 0; dx < sc; dx++)
                            {
                                int px = px0 + dx; if (px < 0 || px >= f.w) continue;
                                f.px[row + px] = BlendOver(f.px[row + px], c, a);
                            }
                        }
                    }
                }
            }
        }

        private static readonly int[] PrismStarX = { 27, 109, 35, 103, 69 };
        private static readonly int[] PrismStarY = { 25, 28, 53, 50, 14 };
        private static readonly float[] PrismStarPh = { 0.00f, 0.25f, 0.50f, 0.75f, 0.14f };

        /// <summary>プリズム伝説専用: 上部キャビティ (アイテム本体から離れた空間) で瞬く極小十字星。</summary>
        private static void DrawPrismSparkles(KitPix f, int cw, float prismU, bool compact)
        {
            for (int i = 0; i < PrismStarX.Length; i++)
            {
                float tw = 0.5f + 0.5f * Mathf.Sin((prismU + PrismStarPh[i]) * 6.283185f);
                if (tw <= 0.62f) continue;
                int sx = CardBufPad + (compact ? PrismStarX[i] * cw / 138 : PrismStarX[i]);
                int sy = CardBufPad + (compact ? PrismStarY[i] * 5 / 6 : PrismStarY[i]);
                Color32 sc = PrismColor(prismU + PrismStarPh[i], 0.92f, 1.0f);
                DotPx(f, sx, sy, new Color32(255, 255, 255, 255));
                int arm = tw > 0.86f ? 2 : 1;
                for (int ka = 1; ka <= arm; ka++)
                {
                    float aa = 0.70f / ka;
                    DotPxA(f, sx - ka, sy, sc, aa);
                    DotPxA(f, sx + ka, sy, sc, aa);
                    DotPxA(f, sx, sy - ka, sc, aa);
                    DotPxA(f, sx, sy + ka, sc, aa);
                }
            }
        }

        /// <summary>カード表面ディスパッチ: 端子 (artWide) はフルブリード切抜き型、 秘宝・賽は 1A 拡大透かし型。</summary>
        private void RenderCardFace(KitPix f, ModalItem it, CardPalette pal, int cw, int ch, bool sel, float prismU, int oxPx, int oyPx, List<TermText.Hit> hits, bool allowSparkles)
        {
            f.Clear();
            if (it.artWide != null) DrawTerminalFace(f, it, pal, cw, ch, sel, oxPx, oyPx, hits);
            else DrawRelicFace(f, it, pal, cw, ch, sel, prismU, oxPx, oyPx, hits, allowSparkles);
        }

        /// <summary>秘宝・賽のカード表面 (Option A / Prismatic + 1A 拡大単色透かし + 六角タグ + 用語強調説明)。</summary>
        private void DrawRelicFace(KitPix f, ModalItem it, CardPalette pal, int cw, int ch, bool sel, float prismU, int oxPx, int oyPx, List<TermText.Hit> hits, bool allowSparkles)
        {
            bool cursed = !string.IsNullOrEmpty(it.curse);
            bool compact = cw < 120;
            int bezel = compact ? 5 : 7, inCh = compact ? 6 : 9;
            DrawArchitecturalFrame(f, cw, ch, pal, sel, false, cursed, false, prismU);

            int cx = CardBufPad + cw / 2;
            int emCy = CardBufPad + (compact ? 34 : 41);
            DrawEnlargedWatermark(f, it, cx, emCy, cw, ch, bezel, inCh, pal, compact);
            if (pal.prismatic && allowSparkles && !it.disabled) DrawPrismSparkles(f, cw, prismU, compact);
            StampItemIconClean(f, it, cx, emCy, compact ? 40 : 48);

            // 名前: 6px (1.5x) が収まれば 6px、 超えれば 4px (1.0x)
            string name = it.name ?? "";
            int maxNamePx = (cw - 20) * K;
            int nk = Game2DJpFont.Width(name) * 6 <= maxNamePx ? 6 : 4;
            if (nk == 4) name = Game2DJpFont.Clip(name, (cw - 14) * K / 4);
            int titleYD = CardBufPad + (compact ? 60 : 71);
            int tyPx = titleYD * K + (nk == 6 ? 0 : 10);
            int nwPx = Game2DJpFont.Width(name) * nk;
            TextKShadow(f, name, cx * K - nwPx / 2, tyPx, nk, it.disabled ? Game2DKit.Faint : pal.name, 2);

            int curY = CardBufPad + (compact ? 78 : 91);
            if (!string.IsNullOrEmpty(it.axis))
            {
                Color32 ac = it.disabled ? Game2DKit.Faint : AxisColorOf(it.axis);
                int ph = DrawPointedTag(f, cx, curY, it.axis, ac, null, null, compact ? 18 : 24, 3);
                curY += ph + (compact ? 2 : 3);
            }
            if (cursed)
            {
                string cTxt = Game2DJpFont.Clip(it.curse, (cw - 2 * bezel - 14) * K / 3);
                int ph = DrawPointedTag(f, cx, curY, cTxt, CurseHi, CurseBg, CurseGl, compact ? 14 : 20, 3);
                curY += ph + (compact ? 2 : 3);
            }
            else
            {
                string val = it.max > 0 ? it.count + "/" + it.max : it.value;
                if (!string.IsNullOrEmpty(val))
                {
                    string vTxt = Game2DJpFont.Clip(val, (cw - 2 * bezel - 14) * K / 3);
                    int ph = DrawPointedTag(f, cx, curY, vTxt, OfferGoldHi, null, OfferGoldGl, compact ? 14 : 20, 3);
                    curY += ph + (compact ? 2 : 3);
                }
            }

            DrawDivider(f, CardBufPad + bezel + 8, CardBufPad + cw - bezel - 8, curY + 1, pal.mid, pal.hi, pal.prismatic, prismU);
            curY += compact ? 4 : 5;

            DrawCardDescriptionAndFooter(f, it, pal, cw, ch, bezel, curY, compact, oxPx, oyPx, hits);
        }

        /// <summary>端子カード表面: 9× (4 枚時 7×) フルブリード CardArt を八角ベゼルで物理切抜き＋14 dot Bayer フェード＋六角タグ群。</summary>
        private void DrawTerminalFace(KitPix f, ModalItem it, CardPalette pal, int cw, int ch, bool sel, int oxPx, int oyPx, List<TermText.Hit> hits)
        {
            bool rare = it.cardRare;
            bool compact = cw < 120;
            int bezel = compact ? 5 : 7, inCh = compact ? 6 : 9;
            int cavW = cw - 2 * bezel, cavH = ch - 2 * bezel;

            // 1) 黒曜内腔ベース
            DrawArchitecturalFrame(f, cw, ch, pal, sel, rare, false, false, 0f);

            int cx = CardBufPad + cw / 2;
            int artBotD = CardBufPad + (compact ? 68 : 82);
            int artScale = compact ? 7 : 9;

            // 2) 62×36 端子絵を整数拡大して八角キャビティ内へフルブリード描画＋下部 14 dot Bayer フェード
            const int AW = BattleLcdLayout.ArtW, AH = BattleLcdLayout.ArtH;
            int awPx = AW * artScale, ahPx = AH * artScale;
            int ax0Px = cx * K - awPx / 2;
            int ay0Px = (CardBufPad + bezel) * K;
            int fadeSpan = compact ? 12 : 14;
            int fadeStartD = artBotD - fadeSpan;
            int yStartPx = (CardBufPad + bezel) * K, yEndPx = Mathf.Min(f.h, artBotD * K);
            int xStartPx = (CardBufPad + bezel) * K, xEndPx = Mathf.Min(f.w, (CardBufPad + cw - bezel) * K);

            for (int py = yStartPx; py < yEndPx; py++)
            {
                int ay = py - ay0Px;
                if (ay < 0 || ay >= ahPx) continue;
                int srcY = ay / artScale;
                int artRow = (AH - 1 - srcY) * AW;
                int dstRow = (f.h - 1 - py) * f.w;
                int lyD = py / K - CardBufPad;
                bool inFade = (lyD + CardBufPad) >= fadeStartD;
                float uFade = inFade ? ((lyD + CardBufPad) - fadeStartD) / (float)Mathf.Max(1, fadeSpan) : 0f;
                int bayRow = (lyD & 3) * 4;
                for (int px = xStartPx; px < xEndPx; px++)
                {
                    int lxD = px / K - CardBufPad;
                    if (!InChamfer(lxD - bezel, lyD - bezel, cavW, cavH, inCh)) continue;
                    int ax = px - ax0Px;
                    if (ax < 0 || ax >= awPx) continue;
                    if (inFade)
                    {
                        float bay = Bayer4[bayRow + (lxD & 3)] * (1f / 16f);
                        if (uFade * 1.15f > bay) continue;
                    }
                    f.px[dstRow + px] = it.artWide[artRow + ax / artScale];
                }
            }

            // 3) 八角金属ベゼル＋四隅金具＋内縁落ち影をイラストの上から物理的に重ねて切抜く
            DrawArchitecturalFrame(f, cw, ch, pal, sel, rare, false, true, 0f);

            // 4) 境界の彫り込みヘアライン
            Color32 rimHi = rare ? OfferGoldHi : pal.hi;
            Color32 rimMd = rare ? OfferGoldMd : pal.mid;
            int barY = artBotD - 1;
            DrawDivider(f, CardBufPad + bezel + 6, CardBufPad + cw - bezel - 6, barY, rimMd, rimHi, false, 0f);

            // 5) タイトル
            string name = it.name ?? "";
            int maxNamePx = (cw - 20) * K;
            int nk = Game2DJpFont.Width(name) * 6 <= maxNamePx ? 6 : 4;
            if (nk == 4) name = Game2DJpFont.Clip(name, (cw - 14) * K / 4);
            int tyPx = (barY + (compact ? 4 : 5)) * K + (nk == 6 ? 0 : 10);
            int nwPx = Game2DJpFont.Width(name) * nk;
            Color32 nameCol = it.disabled ? Game2DKit.Faint : (rare ? new Color32(252, 238, 198, 255) : pal.name);
            TextKShadow(f, name, cx * K - nwPx / 2, tyPx, nk, nameCol, 2);

            // 6) 六角先細リボンタグ群 (横幅が溢れる場合は自動で余白詰め→2 段中央折返し)
            int curY = barY + (compact ? 22 : 25);
            var tags = it.cardTags;
            if (tags != null && tags.Length > 0)
            {
                int availD = cw - 2 * bezel - 6;
                int padX = compact ? 16 : 22;
                int gapT = tags.Length >= 3 ? 2 : 4;
                int[] pws = new int[tags.Length];
                int totW = 0;
                for (int t = 0; t < tags.Length; t++) { pws[t] = (Game2DJpFont.Width(tags[t].label) * 3 + padX * 2 + K - 1) / K; totW += pws[t]; }
                totW += (tags.Length - 1) * gapT;
                if (totW > availD)
                {
                    padX = 14; gapT = 2; totW = 0;
                    for (int t = 0; t < tags.Length; t++) { pws[t] = (Game2DJpFont.Width(tags[t].label) * 3 + padX * 2 + K - 1) / K; totW += pws[t]; }
                    totW += (tags.Length - 1) * gapT;
                }
                if (totW <= availD)
                {
                    int pxCur = cx - totW / 2;
                    for (int t = 0; t < tags.Length; t++)
                    {
                        DrawPointedTag(f, pxCur + pws[t] / 2, curY, tags[t].label, tags[t].col, null, null, padX, 3);
                        pxCur += pws[t] + gapT;
                    }
                    curY += 14;
                }
                else
                {
                    // 2 段折返し (各段中央揃え)
                    int split = Mathf.Max(1, (tags.Length + 1) / 2);
                    for (int row = 0; row < 2; row++)
                    {
                        int s0 = row == 0 ? 0 : split, s1 = row == 0 ? split : tags.Length;
                        if (s0 >= s1) break;
                        int rw = 0;
                        for (int t = s0; t < s1; t++) rw += pws[t];
                        rw += (s1 - s0 - 1) * gapT;
                        int pxCur = cx - rw / 2;
                        for (int t = s0; t < s1; t++)
                        {
                            DrawPointedTag(f, pxCur + pws[t] / 2, curY, tags[t].label, tags[t].col, null, null, padX, 3);
                            pxCur += pws[t] + gapT;
                        }
                        curY += 13;
                    }
                    curY += 1;
                }
            }
            else if (!string.IsNullOrEmpty(it.value))
            {
                string vTxt = Game2DJpFont.Clip(it.value, (cw - 2 * bezel - 14) * K / 3);
                DrawPointedTag(f, cx, curY, vTxt, pal.hi, null, null, 18, 3);
                curY += 14;
            }

            DrawCardDescriptionAndFooter(f, it, pal, cw, ch, bezel, curY, compact, oxPx, oyPx, hits);
        }

        private void DrawCardDescriptionAndFooter(KitPix f, ModalItem it, CardPalette pal, int cw, int ch, int bezel, int curYDot, bool compact, int oxPx, int oyPx, List<TermText.Hit> hits)
        {
            const int DK = 3;
            bool hasFoot = !string.IsNullOrEmpty(it.sub);
            int mxD = CardBufPad + bezel + (compact ? 4 : 6);
            int textWPx = (cw - 2 * (bezel + (compact ? 4 : 6))) * K;
            int twFont = Mathf.Max(20, textWPx / DK);
            int footYD = CardBufPad + ch - bezel - 12;
            int footRuleY = footYD - 3;
            int descEndPx = (hasFoot ? footRuleY - 2 : (CardBufPad + ch - bezel - 4)) * K;
            int dyPx = curYDot * K;

            string cardDesc = ActiveModalDesc(it);
            if (!string.IsNullOrEmpty(cardDesc))
            {
                var lines = Game2DJpFont.Lines(cardDesc, twFont);
                int availPx = Mathf.Max(Game2DJpFont.Cell * DK, descEndPx - dyPx);
                int pitch = 14 * DK;
                if (lines.Count * pitch > availPx) pitch = 13 * DK;
                if (lines.Count * pitch > availPx) pitch = 12 * DK;
                int maxLines = Mathf.Max(1, availPx / pitch);
                int nl = Mathf.Min(lines.Count, maxLines);
                var drawn = new List<string>(nl);
                for (int i = 0; i < nl; i++)
                    drawn.Add(i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", twFont) : lines[i]);
                var dimMask = BuildCapDimMask(drawn, nl);
                var ink = it.disabled ? Game2DKit.Faint : OfferInk;
                var dimInk = it.disabled ? Game2DKit.Faint : OfferDimInk;
                var warnInk = it.disabled ? Game2DKit.Faint : new Color32(242, 162, 108, 255);
                bool inWarn = false;
                for (int i = 0; i < nl; i++)
                {
                    if (drawn[i].StartsWith("※")) inWarn = true;
                    DrawTermLineDimmedHi(f, drawn[i], mxD * K, dyPx + i * pitch, DK, inWarn ? warnInk : ink, dimInk, inWarn ? null : (dimMask != null ? dimMask[i] : null), oxPx, oyPx, pitch, hits);
                }
            }

            if (hasFoot)
            {
                int cx = CardBufPad + cw / 2;
                DrawDivider(f, CardBufPad + bezel + 14, CardBufPad + cw - bezel - 14, footRuleY, pal.deep, pal.mid, false, 0f);
                string subTxt = Game2DJpFont.Clip(it.sub, twFont);
                int subW = Game2DJpFont.Width(subTxt) * DK;
                Color32 subCol = it.disabled ? Game2DKit.Faint : (!string.IsNullOrEmpty(it.axis) ? Mix(AxisColorOf(it.axis), OfferBone, 0.35f) : OfferDimInk);
                TextKShadow(f, subTxt, cx * K - subW / 2, footYD * K, DK, subCol, 1);
            }
        }

        /// <summary>字を、 字の 1 ドット = k 画素で打つ。 戻り値 = 描いた幅 (画素)。</summary>
        private static int TextK(KitPix f, string s, int x, int y, int k, Color32 c)
            => Game2DJpFont.Draw((px, py) => f.Rect(x + px * k, y + py * k, k, k, c), s, 0, 0) * k;

        /// <summary>暗影付きで字を打つ (offPx = 右下オフセット画素数)。</summary>
        private static int TextKShadow(KitPix f, string s, int x, int y, int k, Color32 c, int offPx)
        {
            TextK(f, s, x + offPx, y + offPx, k, Game2DKit.Dark);
            return TextK(f, s, x, y, k, c);
        }

        /// <summary>タグバッジの色 (整備盤・提示カード・店の詳細ヘッダで共通利用)。</summary>
        internal static Color32 AxisColor(string axis) => AxisColorOf(axis);

        /// <summary>1× dot Alpha ブレンド補助 (ショップのカード棚など 480×270 キャンバス用)。</summary>
        private static void SetDotA(KitPix p, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h || a <= 0.004f) return;
            int idx = (p.h - 1 - y) * p.w + x;
            p.px[idx] = BlendOver(p.px[idx], c, a);
        }

        private static Color32 DimIf(Color32 c, bool dim) => dim ? Mix(c, Game2DKit.Dark, 0.38f) : c;

        /// <summary>
        /// ショップ「カード」タブ用の 1× dot 提示カード描画 (A-5 / A-6)。
        /// 報酬提示カード (<see cref="DrawTerminalFace"/>) と同一の八角彫り込み金属枠・レア四隅金金具・
        /// フルブリード切抜きアート・下部 Bayer フェード・カード名・種別/レアタグを描画する。
        /// </summary>
        internal static void DrawShopTerminalCard(KitPix p, int x0, int y0, int cw, int ch,
            CombatSystem.TerminalKind kind, bool rare, bool selected, bool hovered, bool disabled,
            string name, string kindLabel, string marksText, Color32[] art)
        {
            CardPalette pal = kind == CombatSystem.TerminalKind.Attack ? PalAttack
                            : kind == CombatSystem.TerminalKind.Block ? PalBlock
                            : PalSupport;
            const int Bezel = 5, OutCh = 4, InCh = 6;
            int ix0 = Bezel, iy0 = Bezel, iw = cw - 2 * Bezel, ih = ch - 2 * Bezel;

            Color32 deep = DimIf(pal.deep, disabled);
            Color32 body = DimIf(pal.body, disabled);
            Color32 mid = DimIf(pal.mid, disabled);
            Color32 hi = DimIf(pal.hi, disabled);
            Color32 gl = DimIf(pal.gl, disabled);
            Color32 well = pal.well;
            if (selected && !disabled)
            {
                hi = Mix(hi, new Color32(255, 252, 245, 255), 0.24f);
                mid = Mix(mid, new Color32(255, 250, 240, 255), 0.14f);
                body = Mix(body, mid, 0.20f);
            }
            Color32 corGl = DimIf(rare ? OfferGoldGl : gl, disabled);
            Color32 corHi = DimIf(rare ? OfferGoldHi : hi, disabled);
            Color32 corMd = DimIf(rare ? OfferGoldMd : mid, disabled);
            Color32 corDk = DimIf(rare ? OfferGoldDk : deep, disabled);

            // 1) 八角ドロップシャドウ
            int shX = selected ? 2 : 1, shY = selected ? 4 : 2;
            float shA = selected ? 0.52f : 0.36f;
            var shCol = new Color32(4, 3, 6, 255);
            for (int ly = 0; ly < ch; ly++)
            {
                int cut = Mathf.Max(0, Mathf.Max(OutCh - ly, OutCh - (ch - 1 - ly)));
                int lx0 = cut, lx1 = cw - 1 - cut;
                int sy = ly + shY;
                if (sy >= ch)
                {
                    for (int lx = lx0; lx <= lx1; lx++) SetDotA(p, x0 + lx + shX, y0 + sy, shCol, shA);
                }
                else
                {
                    int cutC = Mathf.Max(0, Mathf.Max(OutCh - sy, OutCh - (ch - 1 - sy)));
                    int startX = Mathf.Max(lx0, (cw - 1 - cutC) - shX + 1);
                    for (int lx = startX; lx <= lx1; lx++) SetDotA(p, x0 + lx + shX, y0 + sy, shCol, shA);
                }
            }

            // 2) 選択グロー (isSel のみ 2 段外枠) / ホバープレビュー (isFocus && !isSel は控えめな 1px 細線のみ・A-6)
            if (selected)
            {
                Color32 glowCol = disabled ? Game2DKit.Dim : Mix(rare ? OfferGoldHi : pal.hi, OfferBone, 0.42f);
                for (int r = 2; r >= 1; r--)
                {
                    int ew = cw + r * 2, eh = ch + r * 2, ech = OutCh + r;
                    float a = r == 1 ? 0.80f : 0.34f;
                    for (int ly = -r; ly < ch + r; ly++)
                        for (int lx = -r; lx < cw + r; lx++)
                            if (InChamfer(lx + r, ly + r, ew, eh, ech) && !InChamfer(lx + r - 1, ly + r - 1, ew - 2, eh - 2, ech - 1))
                                SetDotA(p, x0 + lx, y0 + ly, glowCol, a);
                }
            }
            else if (hovered)
            {
                int ew = cw + 2, eh = ch + 2, ech = OutCh + 1;
                for (int ly = -1; ly <= ch; ly++)
                    for (int lx = -1; lx <= cw; lx++)
                        if (InChamfer(lx + 1, ly + 1, ew, eh, ech) && !InChamfer(lx, ly, cw, ch, OutCh))
                            SetDotA(p, x0 + lx, y0 + ly, Game2DKit.K5bGoldMid, 0.82f);
            }

            // 3) 外周 1 dot 八角輪郭 + 黒曜キャビティ地
            {
                int ew = cw + 2, eh = ch + 2, ech = OutCh + 1;
                if (!hovered || selected)
                {
                    for (int ly = -1; ly <= ch; ly++)
                        for (int lx = -1; lx <= cw; lx++)
                            if (InChamfer(lx + 1, ly + 1, ew, eh, ech) && !InChamfer(lx, ly, cw, ch, OutCh))
                                p.Set(x0 + lx, y0 + ly, OfferEdge);
                }
                for (int ly = iy0; ly < iy0 + ih; ly++)
                    for (int lx = ix0; lx < ix0 + iw; lx++)
                        if (InChamfer(lx - ix0, ly - iy0, iw, ih, InCh))
                            p.Set(x0 + lx, y0 + ly, well);
            }

            // 4) フルブリード切抜き CardArt (62×36 を 94×54 スケールで上部 49 dot に描画 + 下端 10 dot Bayer フェード)
            const int ArtBot = 54, FadeSpan = 10;
            const int AW = BattleLcdLayout.ArtW, AH = BattleLcdLayout.ArtH;
            if (art != null && art.Length >= AW * AH)
            {
                int fadeStart = ArtBot - FadeSpan;
                for (int ly = iy0; ly < ArtBot; ly++)
                {
                    int srcY = Mathf.Clamp((ly - iy0) * AH / 54, 0, AH - 1);
                    int artRow = (AH - 1 - srcY) * AW;
                    bool inFade = ly >= fadeStart;
                    float uFade = inFade ? (ly - fadeStart) / (float)FadeSpan : 0f;
                    int bayRow = (ly & 3) * 4;
                    for (int lx = ix0; lx < ix0 + iw; lx++)
                    {
                        if (!InChamfer(lx - ix0, ly - iy0, iw, ih, InCh)) continue;
                        if (inFade)
                        {
                            float bay = Bayer4[bayRow + (lx & 3)] * (1f / 16f);
                            if (uFade * 1.15f > bay) continue;
                        }
                        int srcX = Mathf.Clamp((lx - ix0) * AW / iw, 0, AW - 1);
                        var c = art[artRow + srcX];
                        if (disabled) c = new Color32((byte)(c.r >> 1), (byte)(c.g >> 1), (byte)(c.b >> 1), 255);
                        p.Set(x0 + lx, y0 + ly, new Color32(c.r, c.g, c.b, 255));
                    }
                }
            }

            // 5) 八角金属ベゼル + 内縁落ち影 (アートの上から重ねて物理切抜き)
            for (int ly = 0; ly < ch; ly++)
            {
                for (int lx = 0; lx < cw; lx++)
                {
                    if (!InChamfer(lx, ly, cw, ch, OutCh)) continue;
                    bool inCav = InChamfer(lx - ix0, ly - iy0, iw, ih, InCh);
                    if (!inCav)
                    {
                        int dOut = ChamferDistEdge(lx, ly, cw, ch, OutCh);
                        int cdIn = ChamferDistEdge(lx - ix0, ly - iy0, iw, ih, InCh);
                        int dl = lx, dr = cw - 1 - lx, dt = ly, db = ch - 1 - ly;
                        bool onTop = dt <= dl && dt <= dr && dt <= db;
                        bool onLeft = dl < dt && dl <= db && dl < dr;
                        bool onLit = onTop || onLeft;
                        bool inCor = (lx < Bezel + InCh || lx >= cw - Bezel - InCh) && (ly < Bezel + InCh || ly >= ch - Bezel - InCh);

                        Color32 c;
                        if (cdIn == -1) c = inCor && onLit ? corGl : inCor ? corHi : mid;
                        else if (cdIn == -2) c = inCor ? corMd : OfferEdge;
                        else if (dOut == 0) c = onLit ? ((selected && onTop) ? gl : hi) : deep;
                        else if (dOut == 1) c = onLit ? (inCor ? corHi : mid) : body;
                        else if (dOut == 2) c = onLit ? mid : Mix(deep, body, 0.72f);
                        else c = onLit ? body : Mix(deep, body, 0.62f);
                        p.Set(x0 + lx, y0 + ly, c);
                    }
                    else
                    {
                        int cd = ChamferDistEdge(lx - ix0, ly - iy0, iw, ih, InCh);
                        if (cd == 0)
                        {
                            if (ly - iy0 <= InCh || lx - ix0 <= InCh) SetDotA(p, x0 + lx, y0 + ly, new Color32(5, 4, 8, 255), 0.72f);
                            else SetDotA(p, x0 + lx, y0 + ly, corMd, 0.35f);
                        }
                        else if (cd == 1 && (ly - iy0 <= InCh + 1 || lx - ix0 <= InCh + 1))
                            SetDotA(p, x0 + lx, y0 + ly, new Color32(5, 4, 8, 255), 0.36f);
                    }
                }
            }

            // 6) 四隅角金具 & コーナー装飾 (レアはアンティーク金)
            int ornLvl = pal.orn + (rare ? 1 : 0);
            int[] cxs = { Bezel + 2, cw - Bezel - 3, Bezel + 2, cw - Bezel - 3 };
            int[] cys = { Bezel + 2, Bezel + 2, ch - Bezel - 3, ch - Bezel - 3 };
            int[] sxs = { 1, -1, 1, -1 };
            int[] sys = { 1, 1, -1, -1 };
            for (int ci = 0; ci < 4; ci++)
            {
                int cxc = cxs[ci], cyc = cys[ci], sx = sxs[ci], sy = sys[ci];
                Color32 cdc = Mix(corMd, corDk, 0.35f);
                p.Set(x0 + cxc, y0 + cyc, (sx == 1 && sy == 1) ? corGl : corHi);
                p.Set(x0 + cxc + sx, y0 + cyc, corMd);
                p.Set(x0 + cxc, y0 + cyc + sy, corMd);
                if (ornLvl >= 1)
                    for (int k = 1; k < 4; k++) p.Set(x0 + cxc + sx * k, y0 + cyc - sy * k, k < 3 ? corHi : cdc);
                if (ornLvl >= 2)
                    for (int k = 3; k < 9; k++)
                    {
                        p.Set(x0 + (sx > 0 ? k : cw - 1 - k), y0 + (sy > 0 ? 1 : ch - 2), sy > 0 ? corHi : corMd);
                        p.Set(x0 + (sx > 0 ? 1 : cw - 2), y0 + (sy > 0 ? k : ch - 1 - k), sx > 0 ? corHi : corMd);
                    }
            }

            // サイドリベット + 上下ダイヤ象嵌
            int midY = ch / 2;
            p.Set(x0 + 2, y0 + midY, hi); p.Set(x0 + 2, y0 + midY + 1, deep);
            p.Set(x0 + cw - 3, y0 + midY, mid); p.Set(x0 + cw - 3, y0 + midY + 1, deep);
            int cx = x0 + cw / 2;
            if (rare)
            {
                int ty = y0 + 2;
                p.Set(cx, ty - 1, corGl);
                p.Set(cx - 2, ty, corMd); p.Set(cx - 1, ty, corHi); p.Set(cx, ty, corGl); p.Set(cx + 1, ty, corHi); p.Set(cx + 2, ty, corMd);
                p.Set(cx, ty + 1, corMd);
            }
            {
                int by = y0 + ch - 3;
                p.Set(cx, by - 1, corGl);
                p.Set(cx - 2, by, corMd); p.Set(cx - 1, by, corHi); p.Set(cx, by, corGl); p.Set(cx + 1, by, corHi); p.Set(cx + 2, by, corMd);
                p.Set(cx, by + 1, corMd);
            }

            // 7) 境界ヘアライン + ダイヤ
            int barY = y0 + ArtBot;
            int dx0 = x0 + Bezel + 5, dx1 = x0 + cw - Bezel - 5;
            float half = Mathf.Max(1f, (dx1 - dx0) * 0.5f);
            for (int x = dx0; x < dx1; x++)
            {
                float d = Mathf.Abs(x - cx) / half;
                if (d < 0.72f) p.Set(x, barY, corMd);
                else if (d < 0.94f) SetDotA(p, x, barY, corMd, 0.45f);
            }
            p.Set(cx, barY - 1, corHi);
            p.Set(cx - 1, barY, corHi); p.Set(cx, barY, Mix(corHi, OfferBone, 0.6f)); p.Set(cx + 1, barY, corHi);
            p.Set(cx, barY + 1, corMd);

            // 8) カード名 (中央揃え・暗影付き)
            string nm = Game2DJpFont.Clip(name ?? "", cw - 14);
            int nw = Game2DJpFont.Width(nm);
            Color32 nameCol = disabled ? Game2DKit.Dim : (rare ? new Color32(252, 238, 198, 255) : pal.name);
            Game2DJpFont.Draw(p, nm, cx - nw / 2 + 1, y0 + 60, Game2DKit.Dark);
            Game2DJpFont.Draw(p, nm, cx - nw / 2, y0 + 59, nameCol);

            // 9) 下段リボンタグ群 (種別 + レア/条件/タグ。効果説明は下段詳細ベイへ委任)
            var pillTexts = new List<string>(3);
            var pillCols = new List<Color32>(3);
            if (!string.IsNullOrEmpty(kindLabel))
            {
                pillTexts.Add(kindLabel);
                pillCols.Add(disabled ? Game2DKit.Faint : pal.hi);
            }
            if (!string.IsNullOrEmpty(marksText))
            {
                var parts = marksText.Split('・');
                for (int pi = 0; pi < parts.Length && pillTexts.Count < 3; pi++)
                {
                    string pt = parts[pi].Trim();
                    if (string.IsNullOrEmpty(pt) || pt == kindLabel) continue;
                    Color32 ac = disabled ? Game2DKit.Faint
                               : pt == "レア" ? OfferGoldHi
                               : AxisColorOf(pt).r != Game2DKit.Dim.r || AxisColorOf(pt).g != Game2DKit.Dim.g ? AxisColorOf(pt)
                               : Mix(pal.hi, OfferBone, 0.35f);
                    pillTexts.Add(pt);
                    pillCols.Add(ac);
                }
            }
            if (pillTexts.Count > 0)
            {
                int availW = cw - 2 * Bezel - 4;
                int pad = 5, gap = 3;
                int[] ws = new int[pillTexts.Count];
                int tot = 0;
                for (int i = 0; i < pillTexts.Count; i++) { ws[i] = Game2DJpFont.Width(pillTexts[i]) + pad * 2; tot += ws[i]; }
                tot += (pillTexts.Count - 1) * gap;
                if (tot > availW)
                {
                    pad = 3; gap = 2; tot = 0;
                    for (int i = 0; i < pillTexts.Count; i++) { ws[i] = Game2DJpFont.Width(pillTexts[i]) + pad * 2; tot += ws[i]; }
                    tot += (pillTexts.Count - 1) * gap;
                }
                int px = cx - Mathf.Min(tot, availW) / 2;
                int py = y0 + 75;
                const int Ph = 13;
                for (int i = 0; i < pillTexts.Count; i++)
                {
                    int w = ws[i];
                    if (px + w > x0 + cw - Bezel - 1) break;
                    Color32 ac = pillCols[i];
                    Color32 bg = Mix(new Color32(12, 10, 15, 255), ac, 0.18f);
                    Color32 rimHi = Mix(ac, OfferBone, 0.32f);
                    Color32 rimDk = Mix(new Color32(14, 10, 14, 255), ac, 0.45f);
                    p.Rect(px + 1, py, w - 2, 1, rimHi);
                    p.Rect(px + 1, py + Ph - 1, w - 2, 1, rimDk);
                    p.Rect(px, py + 1, 1, Ph - 2, ac);
                    p.Rect(px + w - 1, py + 1, 1, Ph - 2, rimDk);
                    p.Rect(px + 1, py + 1, w - 2, Ph - 2, bg);
                    Color32 tc = disabled ? Game2DKit.Dim : Mix(ac, OfferBone, 0.58f);
                    Game2DJpFont.Draw(p, pillTexts[i], px + pad, py + 2, tc);
                    px += w + gap;
                }
            }

            // 10) 選択中のみ上部 ▼ インジケータ (白縁取り + 暗縁取りで高コントラスト)
            if (selected)
                DrawShopChevron(p, cx, y0 - 2);
        }

        /// <summary>1× dot の高コントラスト選択 ▼ (黒縁 + 明象牙)。</summary>
        internal static void DrawShopChevron(KitPix p, int cx, int tipY)
        {
            for (int row = 0; row < 4; row++)
            {
                int hw = row;
                int y = tipY - row;
                p.Set(cx - hw - 1, y, OfferEdge);
                p.Set(cx + hw + 1, y, OfferEdge);
                if (row == 0) p.Set(cx, y + 1, OfferEdge);
                for (int dx = -hw; dx <= hw; dx++)
                    p.Set(cx + dx, y, row == 3 ? OfferGoldGl : OfferBone);
            }
            for (int dx = -4; dx <= 4; dx++) p.Set(cx + dx, tipY - 4, OfferEdge);
        }

        /// <summary>軸バッジの色 (整備盤の種火配色と整合しつつ暗いカード面で読みやすい彩度に保つ)。</summary>
        private static Color32 AxisColorOf(string axis) => axis switch
        {
            ItemSystem.PassiveSkills.AxisRules.Charge => new Color32(0x6c, 0xac, 0xf0, 255),
            ItemSystem.PassiveSkills.AxisRules.Heat   => new Color32(240, 162, 64, 255),
            ItemSystem.PassiveSkills.AxisRules.Poison => new Color32(108, 196, 118, 255),
            ItemSystem.PassiveSkills.AxisRules.Bleed  => new Color32(228, 88, 76, 255),
            ItemSystem.PassiveSkills.AxisRules.Shield => new Color32(162, 208, 232, 255),
            ItemSystem.PassiveSkills.AxisRules.Crit   => new Color32(242, 204, 92, 255),
            ItemSystem.PassiveSkills.AxisRules.Deck    => new Color32(0x78, 0xd0, 0xc4, 255),
            ItemSystem.PassiveSkills.AxisRules.Support => new Color32(0xd0, 0xa4, 0xe8, 255),
            ItemSystem.PassiveSkills.AxisRules.Gold    => new Color32(242, 204, 92, 255),
            "賽" => new Color32(222, 184, 118, 255),
            _ => Game2DKit.Dim,
        };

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
