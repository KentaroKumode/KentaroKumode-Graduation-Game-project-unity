using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>賽 20 種の外周 2px 材質フレーム専用ディテール種別 (中央の出目盤には描かない)。</summary>
    public enum DiceDecorKind
    {
        Chip,
        Pores,
        Rust,
        Dent,
        Metal,
        Ember,
        Wave,
        Moon,
        Brass,
        Diag,
        Patina,
        Ring,
        Porcelain,
        Dew,
        Crack,
        Swirl,
        Clock,
        Lacquer,
        SilverLine,
        Curse,
    }

    /// <summary>出目の面の絵と、 振る動き・A-3 着地スプライト共通描画器 (A-9 リワーク 2026-12-14)。
    ///
    /// <para><b>着地・挿込 (案 A-3)</b>: 外周 2px の材質フレーム＋一段凹んだ清潔な出目盤＋下厚み 3〜4px＋1px 暗縁取り。
    /// 正面を整数格子 (`22×22` 戦闘帯 / `18×18` 床・カード挿込 / `27×27` イベント) に統一し、
    /// 1 の目はやや太め (6×6 / 7×7)、2〜9 の目は完全左右上下対称の角丸ピップで歪み・誤読をゼロにする。</para>
    /// <para><b>回転演出</b>: 転がり・大役リーチ中の 3D 立方体は同じ 20 種パレット (中央ノイズなし) を使い、
    /// 着地フレームで A-3 スプライトへ滑らかに接続する。</para></summary>
    public static class Game2DDiceRoll
    {
        public const int Face = 18;
        /// <summary>回っている立方体が届く範囲 (中心から・dot)。 2 倍の立方体 (辺 36) の対角の半分 31.2 より大きく。</summary>
        public const int Reach = 32;
        public const int TexSize = Reach * 2;

        public const int Quarters = 7;
        public const float Dur = 0.8f;
        public const float Stagger = 0.125f;
        public const float Ease = 2.2f;
        public const int Fps = 24;
        public const float Turns = 2f;
        public const float BigScale = 2f, ShrinkFrom = 0.6f;
        public const float BlurUntil = 0f, PipsFrom = 0f;
        public static float DurOf(int i) => Dur + Stagger * Mathf.Clamp(i, 0, 3);

        // ── 面の絵 ──
        internal static readonly int[][] Pips =
        {
            new int[0], new[] { 4 }, new[] { 0, 8 }, new[] { 0, 4, 8 }, new[] { 0, 2, 6, 8 }, new[] { 0, 2, 4, 6, 8 },
            new[] { 0, 2, 3, 5, 6, 8 }, new[] { 0, 2, 3, 4, 5, 6, 8 }, new[] { 0, 1, 2, 3, 5, 6, 7, 8 }, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 },
        };
        /// <summary>18×18 面の点 (4×4) の左上。 2・7・12 で左右対称。</summary>
        internal static readonly int[] PipAt = { 2, 7, 12 };
        /// <summary>22×22 面の点 (4×4) の左上。 3・9・15 で左右対称・全ピップ間 2px 余白。</summary>
        internal static readonly int[] PipAt22 = { 3, 9, 15 };
        /// <summary>27×27 面の点 (5×5) の左上。 4・11・18 で左右対称・全ピップ間 2px 余白。</summary>
        internal static readonly int[] PipAt27 = { 4, 11, 18 };

        internal static readonly Color32 OutlineCol = new Color32(14, 12, 16, 255);

        private static DiceSkin Skin() => Game2DDiceSkins.Of(GameLoop.EquippedDie.IdOf(GameLoop.GameManager.Instance?.Run));

        /// <summary>カード挿込用: 出目 v (1〜9) の 18×18 A-3 正面絵 (上の行から)。</summary>
        public static Color32[] FaceImg(int v) => Skin().Img(v);

        /// <summary>振る間に見せる目の列を作る (長さ <see cref="Quarters"/> + 1)。</summary>
        public static int[] MakeSeq(int[] faces, int final)
        {
            var seq = new int[Quarters + 1]; seq[Quarters] = final; int next = final;
            for (int k = Quarters - 1; k >= 0; k--)
            {
                int v = next;
                for (int tries = 0; tries < 8; tries++)
                {
                    v = faces != null && faces.Length > 0 ? faces[Random.Range(0, faces.Length)] : Random.Range(1, 7);
                    if (v != next || (faces != null && faces.Length == 1)) break;
                }
                seq[k] = v; next = v;
            }
            return seq;
        }

        private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        private static readonly Vector3 Axis = new Vector3(1f, 0.8f, 0.25f).normalized;
        private static readonly Vector3 Light = new Vector3(-0.25f, -0.6f, -0.76f).normalized;
        private static readonly Quaternion[] _rot = new Quaternion[4];

        private static float AngleLeft(float tt, float dur) => Turns * 360f * Mathf.Pow(1f - Mathf.Clamp01(tt / dur), Ease);

        /// <summary>互換 3D 回転描画 (未使用経路の安全維持)。</summary>
        public static void Render(Color32[] dst, int[] seq, float t, float dur, bool ccw)
        {
            int n = TexSize, r = Reach; float k = Mathf.Clamp01(t / dur);
            float edge = Face * (k < ShrinkFrom ? BigScale : BigScale - (BigScale - 1f) * (k - ShrinkFrom) / (1f - ShrinkFrom)), h = edge * 0.5f;
            bool blur = k > 0f && k < BlurUntil, pips = k >= PipsFrom;
            for (int i = 0; i < 4; i++) _rot[i] = Quaternion.AngleAxis((ccw ? 1f : -1f) * AngleLeft(blur ? t - i / (3f * Fps) : t, dur), Axis);
            var skin = Skin(); var plate = skin.Cls(0); int last = seq.Length - 1;
            for (int py = -r; py < r; py++)
                for (int px = -r; px < r; px++)
                {
                    int o = (n - 1 - (py + r)) * n + (px + r); dst[o] = new Color32(0, 0, 0, 0);
                    var q = _rot[blur ? Bayer[(((py + r) >> 1) & 3) * 4 + (((px + r) >> 1) & 3)] / 4 : 0]; var qi = Quaternion.Inverse(q);
                    Vector3 org = qi * new Vector3(px + 0.5f, py + 0.5f, -200f), dir = qi * Vector3.forward;
                    float tn = float.NegativeInfinity, tf = float.PositiveInfinity; int ax = -1, sg = 0; bool miss = false;
                    for (int a = 0; a < 3; a++)
                    {
                        float oa = org[a], da = dir[a];
                        if (Mathf.Abs(da) < 1e-6f) { if (Mathf.Abs(oa) > h) miss = true; continue; }
                        float t1 = (-h - oa) / da, t2 = (h - oa) / da; int sign = -1;
                        if (t1 > t2) { float sw = t1; t1 = t2; t2 = sw; sign = 1; }
                        if (t1 > tn) { tn = t1; ax = a; sg = sign; }
                        if (t2 < tf) tf = t2;
                    }
                    if (miss || ax < 0 || tn > tf) continue;
                    Vector3 p = org + dir * tn;
                    int face = ax == 2 ? (sg < 0 ? last : 0) : ax == 0 ? (sg < 0 ? 1 : 2) : (sg < 0 ? 3 : 4);
                    float pu = ax == 0 ? p.z : p.x, pv = ax == 1 ? p.z : p.y;
                    int u = Mathf.Clamp((int)((pu + h) / edge * Face), 0, Face - 1), w = Mathf.Clamp((int)((pv + h) / edge * Face), 0, Face - 1);
                    int cls = skin.Cls(seq[Mathf.Min(face, last)])[w * Face + u];
                    if (!pips && (cls == DiceSkin.Pip || cls == DiceSkin.PipHi)) cls = plate[w * Face + u];
                    Vector3 nrm = Vector3.zero; nrm[ax] = sg; float lam = Vector3.Dot(q * nrm, Light);
                    dst[o] = skin.Color(cls, lam > 0.62f ? 0 : lam > 0.4f ? 1 : lam > 0.15f ? 2 : 3, ((((px + r) >> 1) + ((py + r) >> 1)) & 1) != 0);
                }
        }

        // ── A-3 共有ピクセル転送 (EventDieCheckOverlay 等 KitPix 宛・GC ゼロ) ──
        private const int MaxBlitSz = 40;
        private static readonly Color32[] _blitTmp = new Color32[MaxBlitSz * MaxBlitSz];
        private static readonly bool[] _alphaTmp = new bool[MaxBlitSz * MaxBlitSz];

        /// <summary>A-3 着地ダイスを <see cref="KitPix"/> (bottom-up 配列) へ直接転送する (GC ゼロ)。</summary>
        public static void BlitA3ToKitPix(
            KitPix dst, DiceSkin skin, int faceVal, int fw, int th, int centerX, int centerY,
            Color32? flashCol = null, float flashK = 0f, Color32? haloCol = null, float dimK = 0f)
        {
            if (dst == null || skin == null) return;
            var sp = skin.SettledA3(faceVal, fw, th);
            int pad = haloCol.HasValue ? 1 : 0;
            int bw = sp.w + pad * 2, bh = sp.h + pad * 2;
            int n = bw * bh;
            if (n > _blitTmp.Length) return;

            System.Array.Clear(_blitTmp, 0, n);
            for (int sy = 0; sy < sp.h; sy++)
            {
                int srcRow = sy * sp.w;
                int dstRow = (sy + pad) * bw + pad;
                for (int sx = 0; sx < sp.w; sx++)
                    _blitTmp[dstRow + sx] = sp.px[srcRow + sx];
            }

            if (dimK > 0.01f)
            {
                float dDes = 0.35f * dimK, dMul = 1f - 0.24f * dimK;
                for (int i = 0; i < n; i++)
                {
                    if (_blitTmp[i].a == 0) continue;
                    var c = _blitTmp[i];
                    float l = 0.30f * c.r + 0.59f * c.g + 0.11f * c.b;
                    _blitTmp[i] = new Color32(
                        (byte)Mathf.Clamp((c.r * (1f - dDes) + l * dDes) * dMul, 0f, 255f),
                        (byte)Mathf.Clamp((c.g * (1f - dDes) + l * dDes) * dMul, 0f, 255f),
                        (byte)Mathf.Clamp((c.b * (1f - dDes) + l * dDes) * dMul, 0f, 255f), 255);
                }
            }

            if (flashCol.HasValue && flashK > 0.01f)
            {
                var fc = flashCol.Value; float ik = 1f - flashK;
                for (int i = 0; i < n; i++)
                {
                    if (_blitTmp[i].a == 0) continue;
                    var c = _blitTmp[i];
                    _blitTmp[i] = new Color32(
                        (byte)Mathf.Clamp(c.r * ik + fc.r * flashK, 0f, 255f),
                        (byte)Mathf.Clamp(c.g * ik + fc.g * flashK, 0f, 255f),
                        (byte)Mathf.Clamp(c.b * ik + fc.b * flashK, 0f, 255f), 255);
                }
            }

            if (haloCol.HasValue)
            {
                var hc = haloCol.Value;
                for (int i = 0; i < n; i++) _alphaTmp[i] = _blitTmp[i].a > 0;
                for (int sy = 0; sy < bh; sy++)
                {
                    int row = sy * bw;
                    for (int sx = 0; sx < bw; sx++)
                    {
                        int idx = row + sx;
                        if (_alphaTmp[idx]) continue;
                        bool adj = false;
                        for (int dy = -1; dy <= 1 && !adj; dy++)
                        {
                            int ny = sy + dy; if (ny < 0 || ny >= bh) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = sx + dx; if (nx < 0 || nx >= bw) continue;
                                if (_alphaTmp[ny * bw + nx]) { adj = true; break; }
                            }
                        }
                        if (adj) _blitTmp[idx] = hc;
                    }
                }
            }

            int x0 = centerX - (bw >> 1);
            int y0 = centerY - (bh >> 1);
            for (int sy = 0; sy < bh; sy++)
            {
                int dy = y0 + sy; if (dy < 0 || dy >= dst.h) continue;
                int dstRow = (dst.h - 1 - dy) * dst.w;
                int srcRow = sy * bw;
                for (int sx = 0; sx < bw; sx++)
                {
                    var c = _blitTmp[srcRow + sx];
                    if (c.a == 0) continue;
                    int dx = x0 + sx; if (dx < 0 || dx >= dst.w) continue;
                    dst.px[dstRow + dx] = c;
                }
            }
        }
    }

    /// <summary>賽 1 種類の統一材質定義 (A-3 着地・18×18 挿込・3D 回転・16×16 アイコンの単一情報源)。
    /// <para>画素種別 (3D 回転用 Cls): 0 凹み盤 / 1 外枠明 / 2 外枠暗 / 3 欠け / 4 点 / 5 点の照り / 6 ハイライト / 7 発光アクセント。</para></summary>
    public sealed class DiceSkin
    {
        public const int Pip = 4, PipHi = 5;

        public readonly Color32 Top;
        public readonly Color32 Rim;
        public readonly Color32 RimDark;
        public readonly Color32 Well;
        public readonly Color32 Side;
        public readonly Color32 PipCol;
        public readonly Color32 PipHiCol;
        public readonly Color32 Accent;
        public readonly DiceDecorKind Decor;

        private readonly Color32 _sideDark;
        private readonly Color32 _rimMid;
        private readonly Color32 _wellShadow;
        private readonly byte[][] _cls = new byte[10][];
        private readonly Color32[][] _img18 = new Color32[10][];
        private readonly Dictionary<int, KitSrc> _a3Cache = new Dictionary<int, KitSrc>(30);

        public DiceSkin(
            Color32 top, Color32 rim, Color32 rimDark, Color32 well, Color32 side,
            Color32 pip, Color32 pipHi, Color32 accent, DiceDecorKind decor)
        {
            Top = top;
            Rim = rim;
            RimDark = rimDark;
            Well = well;
            Side = side;
            PipCol = pip;
            PipHiCol = pipHi;
            Accent = accent;
            Decor = decor;

            _sideDark = Mix(side, new Color32(0, 0, 0, 255), 0.34f);
            _rimMid = Mix(rim, side, 0.42f);
            _wellShadow = Mix(well, side, 0.55f);
        }

        internal static Color32 Mix(Color32 a, Color32 b, float t)
        {
            float it = 1f - t;
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.r * it + b.r * t), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.g * it + b.g * t), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.b * it + b.b * t), 0, 255), 255);
        }

        private static float Lum(Color32 c) => 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;

        /// <summary>3D 回転演出用の 18×18 画素種別 (外周 2px 枠のみ装飾・中央出目盤は完全無地)。</summary>
        public byte[] Cls(int v)
        {
            if (v < 1 || v >= _cls.Length) v = 0;
            if (_cls[v] != null) return _cls[v];
            const int n = Game2DDiceRoll.Face;
            var a = new byte[n * n];

            // 外周 2px の材質枠 (上・左 = 1 枠明、下・右 = 2 枠暗、中央 2..15 = 0 清潔な凹み盤)
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    bool border = x < 2 || y < 2 || x >= n - 2 || y >= n - 2;
                    if (!border) { a[y * n + x] = 0; continue; }
                    a[y * n + x] = (byte)(x < 2 || y < 2 ? 1 : 2);
                }
            }
            // 発光系・金属系のみ外縁コーナーに控えめなアクセント (中央には絶対入れない)
            if (Decor == DiceDecorKind.Ember || Decor == DiceDecorKind.Curse)
            {
                a[1 * n + 1] = 7; a[2 * n + 0] = 7; a[0 * n + 2] = 7;
                a[(n - 2) * n + (n - 2)] = 7; a[(n - 3) * n + (n - 1)] = 7;
            }
            else if (Decor == DiceDecorKind.Clock || Decor == DiceDecorKind.Brass || Decor == DiceDecorKind.Lacquer || Decor == DiceDecorKind.Metal)
            {
                a[0 * n + 2] = 6; a[0 * n + 3] = 6; a[2 * n + 0] = 6; a[3 * n + 0] = 6;
            }

            if (v >= 1 && v <= 9)
            {
                if (v == 1)
                {
                    for (int dy = 0; dy < 6; dy++)
                        for (int dx = 0; dx < 6; dx++)
                        {
                            if ((dx == 0 || dx == 5) && (dy == 0 || dy == 5)) continue;
                            a[(6 + dy) * n + (6 + dx)] = (byte)((dx == 4 && dy == 4) || (dx == 3 && dy == 4) ? PipHi : Pip);
                        }
                }
                else
                {
                    foreach (int k in Game2DDiceRoll.Pips[v])
                    {
                        int px0 = Game2DDiceRoll.PipAt[k % 3];
                        int py0 = Game2DDiceRoll.PipAt[k / 3];
                        for (int y = 0; y < 4; y++)
                            for (int x = 0; x < 4; x++)
                            {
                                if ((x == 0 || x == 3) && (y == 0 || y == 3)) continue;
                                a[(py0 + y) * n + (px0 + x)] = (byte)(x == 2 && y == 2 ? PipHi : Pip);
                            }
                    }
                }
            }
            return _cls[v] = a;
        }

        /// <summary>3D 回転演出用の 4 段面シェーディング色 (面ごとの明度差を明瞭に分離)。</summary>
        public Color32 Color(int cls, int tier, bool odd)
        {
            switch (cls)
            {
                case Pip: return PipCol;
                case PipHi: return PipHiCol;
                case 7: return Accent;
                case 6: return tier == 0 ? Mix(Rim, new Color32(255, 255, 255, 255), 0.25f) : _rimMid;
                case 1: // 外枠明
                    return tier == 0 ? Rim : tier == 1 ? _rimMid : tier == 2 ? RimDark : _sideDark;
                case 2: // 外枠暗
                    return tier == 0 ? RimDark : tier == 1 ? Side : _sideDark;
                default: // 0 中央出目盤
                    return tier == 0 ? Well : tier == 1 ? _wellShadow : tier == 2 ? Side : _sideDark;
            }
        }

        /// <summary>カード挿込用 18×18 A-3 正面絵 (上の行から・整数格子ピップ)。</summary>
        public Color32[] Img(int v)
        {
            if (v < 1 || v >= _img18.Length) v = 0;
            if (_img18[v] != null) return _img18[v];
            const int fw = Game2DDiceRoll.Face;
            var px = new Color32[fw * fw];
            RenderA3Front(px, fw, fw, 0, 0, v, roundTopOnly: false);
            return _img18[v] = px;
        }

        /// <summary>着地用 A-3 2.5D スプライト (完全凸型の角丸外形・くびれなし＋材質フレーム＋凹み出目盤＋下厚み th＋1px 暗縁取り・top-down キャッシュ)。</summary>
        public KitSrc SettledA3(int v, int fw, int th)
        {
            v = Mathf.Clamp(v, 0, 9);
            int key = (fw << 12) | (th << 6) | v;
            if (_a3Cache.TryGetValue(key, out var cached)) return cached;

            int inW = fw, inH = fw + th;
            var inner = new Color32[inW * inH];
            bool bigRound = fw >= 22;

            // 1) 正面 fw×fw (上辺のみ角丸、下辺は下厚みへ真っ直ぐ繋いで外形のくびれを防止)
            RenderA3Front(inner, inW, fw, 0, 0, v, roundTopOnly: true);

            // 2) 下厚み th 行 (完全凸型: 上側行は ins=0 で真っ直ぐ降ろし、最下 1〜2 行だけ丸める)
            var sideHi = Mix(Side, Rim, 0.24f);
            var sideLo = Mix(Side, new Color32(0, 0, 0, 255), 0.24f);
            // 正面最下行の左右端 1px を側面色で包み、外形は直線のまま角の丸みだけ内側で表現
            inner[(fw - 1) * inW + 0] = sideHi;
            inner[(fw - 1) * inW + (fw - 1)] = sideLo;

            for (int y = 0; y < th; y++)
            {
                int rem = th - 1 - y; // 最下行 = 0
                int ins = bigRound
                    ? (rem == 0 ? 2 : rem == 1 ? 1 : 0)
                    : (rem == 0 ? 1 : 0);
                int row = (fw + y) * inW;
                for (int x = ins; x < fw - ins; x++)
                {
                    Color32 col = Side;
                    if (x == ins) col = sideHi;
                    else if (x == fw - 1 - ins) col = sideLo;
                    inner[row + x] = col;
                }
            }

            // 3) 1px 暗縁取り (w = fw+2, h = fw+th+2)
            int outW = inW + 2, outH = inH + 2;
            var outPx = new Color32[outW * outH];
            for (int y = 0; y < inH; y++)
            {
                int sRow = y * inW;
                int dRow = (y + 1) * outW + 1;
                for (int x = 0; x < inW; x++)
                    outPx[dRow + x] = inner[sRow + x];
            }
            for (int y = 0; y < outH; y++)
            {
                int dRow = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    if (outPx[dRow + x].a > 0) continue;
                    bool adj = false;
                    if (x > 0 && IsInnerSolid(inner, inW, inH, x - 2, y - 1)) adj = true;
                    else if (x + 1 < outW && IsInnerSolid(inner, inW, inH, x, y - 1)) adj = true;
                    else if (y > 0 && IsInnerSolid(inner, inW, inH, x - 1, y - 2)) adj = true;
                    else if (y + 1 < outH && IsInnerSolid(inner, inW, inH, x - 1, y)) adj = true;
                    if (adj) outPx[dRow + x] = Game2DDiceRoll.OutlineCol;
                }
            }

            var kit = new KitSrc { w = outW, h = outH, px = outPx };
            _a3Cache[key] = kit;
            return kit;
        }

        private static bool IsInnerSolid(Color32[] inner, int w, int h, int x, int y)
            => x >= 0 && x < w && y >= 0 && y < h && inner[y * w + x].a > 0;

        private void RenderA3Front(Color32[] buf, int stride, int fw, int ox, int oy, int val, bool roundTopOnly)
        {
            var wellTopSh = Mix(Well, new Color32(0, 0, 0, 255), 0.22f);
            var wellLeftSh = Mix(Well, new Color32(0, 0, 0, 255), 0.14f);
            var wellBotLip = Mix(Well, Rim, 0.26f);
            int rimW = fw >= 22 ? 2 : 1;

            for (int y = 0; y < fw; y++)
            {
                int ins = 0;
                if (roundTopOnly)
                {
                    if (fw >= 22) ins = y == 0 ? 2 : y == 1 ? 1 : 0;
                    else ins = y == 0 ? 1 : 0;
                }
                int row = (oy + y) * stride + ox;
                for (int x = ins; x < fw - ins; x++)
                {
                    bool inWell = x >= rimW && x <= fw - 1 - rimW && y >= rimW && y <= fw - 1 - rimW;
                    Color32 col;
                    if (inWell)
                    {
                        col = Well;
                        if (y == rimW) col = wellTopSh;
                        else if (x == rimW) col = wellLeftSh;
                        else if (y == fw - 1 - rimW || x == fw - 1 - rimW) col = wellBotLip;
                    }
                    else
                    {
                        col = (y < rimW || x < rimW) ? Rim : RimDark;
                    }
                    buf[row + x] = col;
                }
            }

            // 外周 2px 材質フレーム装飾 (中央 2..fw-3 のピップ領域には一切触れない)
            ApplyOuterDecor(buf, stride, fw, ox, oy);

            if (val < 1 || val > 9) return;

            var pipEdge = Lum(PipCol) > 120f
                ? Mix(PipCol, new Color32(0, 0, 0, 255), 0.28f)
                : Mix(PipCol, Well, 0.25f);

            if (fw == 27)
            {
                if (val == 1) StampRoundPip(buf, stride, ox + 10, oy + 10, 7, pipEdge);
                else
                {
                    var p = Game2DDiceRoll.Pips[val];
                    for (int i = 0; i < p.Length; i++)
                        StampRoundPip(buf, stride, ox + Game2DDiceRoll.PipAt27[p[i] % 3], oy + Game2DDiceRoll.PipAt27[p[i] / 3], 5, pipEdge);
                }
            }
            else if (fw == 22)
            {
                if (val == 1) StampRoundPip(buf, stride, ox + 8, oy + 8, 6, pipEdge);
                else
                {
                    var p = Game2DDiceRoll.Pips[val];
                    for (int i = 0; i < p.Length; i++)
                        StampRoundPip(buf, stride, ox + Game2DDiceRoll.PipAt22[p[i] % 3], oy + Game2DDiceRoll.PipAt22[p[i] / 3], 4, pipEdge);
                }
            }
            else // fw == 18
            {
                if (val == 1) StampRoundPip(buf, stride, ox + 6, oy + 6, 6, pipEdge);
                else
                {
                    var p = Game2DDiceRoll.Pips[val];
                    for (int i = 0; i < p.Length; i++)
                        StampRoundPip(buf, stride, ox + Game2DDiceRoll.PipAt[p[i] % 3], oy + Game2DDiceRoll.PipAt[p[i] / 3], 4, pipEdge);
                }
            }
        }

        private void StampRoundPip(Color32[] buf, int stride, int x0, int y0, int sz, Color32 pipEdge)
        {
            for (int dy = 0; dy < sz; dy++)
            {
                int row = (y0 + dy) * stride + x0;
                for (int dx = 0; dx < sz; dx++)
                {
                    if ((dx == 0 || dx == sz - 1) && (dy == 0 || dy == sz - 1)) continue;
                    Color32 col;
                    if (sz >= 6 && ((dx == 0 && (dy == 1 || dy == sz - 2)) || (dx == sz - 1 && (dy == 1 || dy == sz - 2))))
                        col = pipEdge;
                    else if (dx == sz - 2 && dy == sz - 2)
                        col = PipHiCol;
                    else if (sz >= 6 && ((dx == sz - 3 && dy == sz - 2) || (dx == sz - 2 && dy == sz - 3)))
                        col = PipHiCol;
                    else if (dx == 0 || dy == 0)
                        col = pipEdge;
                    else
                        col = PipCol;
                    buf[row + dx] = col;
                }
            }
        }

        private void SetPx(Color32[] buf, int stride, int fw, int ox, int oy, int x, int y, Color32 c)
        {
            if (x < 0 || x >= fw || y < 0 || y >= fw) return;
            // 18×18 (外枠 1px) では中央凹み盤 (1..fw-2) に装飾がはみ出さないよう外周 1px のみに限定
            if (fw < 22 && x > 0 && x < fw - 1 && y > 0 && y < fw - 1) return;
            int idx = (oy + y) * stride + (ox + x);
            if (buf[idx].a > 0) buf[idx] = c;
        }

        private void ApplyOuterDecor(Color32[] buf, int stride, int fw, int ox, int oy)
        {
            switch (Decor)
            {
                case DiceDecorKind.Chip:
                    SetPx(buf, stride, fw, ox, oy, fw - 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, 1, fw - 2, Accent);
                    break;
                case DiceDecorKind.Pores:
                    SetPx(buf, stride, fw, ox, oy, 4, 0, RimDark);
                    SetPx(buf, stride, fw, ox, oy, fw / 2, 0, RimDark);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, 5, RimDark);
                    SetPx(buf, stride, fw, ox, oy, 0, fw / 2 + 1, RimDark);
                    SetPx(buf, stride, fw, ox, oy, 6, fw - 1, RimDark);
                    SetPx(buf, stride, fw, ox, oy, fw - 6, fw - 1, RimDark);
                    break;
                case DiceDecorKind.Rust:
                    SetPx(buf, stride, fw, ox, oy, 1, 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 4, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw - 6, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, fw - 5, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw - 4, Accent);
                    SetPx(buf, stride, fw, ox, oy, 3, fw - 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, fw - 1, Accent);
                    break;
                case DiceDecorKind.Dent:
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 5, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, fw - 1, RimDark);
                    break;
                case DiceDecorKind.Metal:
                case DiceDecorKind.Brass:
                    for (int k = 2; k <= 5; k++) SetPx(buf, stride, fw, ox, oy, k, 0, Accent);
                    for (int k = 2; k <= 4; k++) SetPx(buf, stride, fw, ox, oy, 0, k, Accent);
                    break;
                case DiceDecorKind.Ember:
                {
                    var core = new Color32(255, 190, 96, 255);
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    SetPx(buf, stride, fw, ox, oy, 1, 2, core);
                    SetPx(buf, stride, fw, ox, oy, 2, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw - 4, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, fw - 3, core);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, fw - 2, Accent);
                    break;
                }
                case DiceDecorKind.Wave:
                    for (int x = 3; x < fw - 4; x += 4)
                    {
                        SetPx(buf, stride, fw, ox, oy, x, 0, Accent);
                        SetPx(buf, stride, fw, ox, oy, x + 1, 0, Accent);
                    }
                    break;
                case DiceDecorKind.Moon:
                    SetPx(buf, stride, fw, ox, oy, 2, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, 0, Accent);
                    break;
                case DiceDecorKind.Diag:
                    SetPx(buf, stride, fw, ox, oy, 2, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, fw - 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw - 3, Accent);
                    break;
                case DiceDecorKind.Patina:
                    SetPx(buf, stride, fw, ox, oy, 1, 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    SetPx(buf, stride, fw, ox, oy, 2, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, fw - 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, fw - 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw / 2 + 1, Accent);
                    break;
                case DiceDecorKind.Ring:
                    SetPx(buf, stride, fw, ox, oy, fw - 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, 2, Accent);
                    break;
                case DiceDecorKind.Porcelain:
                    SetPx(buf, stride, fw, ox, oy, 4, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw / 2, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 5, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, fw - 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw / 2, fw - 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 5, fw - 2, Accent);
                    break;
                case DiceDecorKind.Dew:
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 4, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 4, 0, Accent);
                    break;
                case DiceDecorKind.Crack:
                    SetPx(buf, stride, fw, ox, oy, fw - 4, 0, RimDark);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, 1, RimDark);
                    SetPx(buf, stride, fw, ox, oy, 1, fw - 7, RimDark);
                    SetPx(buf, stride, fw, ox, oy, 0, fw - 6, RimDark);
                    SetPx(buf, stride, fw, ox, oy, 2, fw - 1, RimDark);
                    SetPx(buf, stride, fw, ox, oy, 3, fw - 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, fw - 1, Accent);
                    break;
                case DiceDecorKind.Swirl:
                    SetPx(buf, stride, fw, ox, oy, 2, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 4, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 1, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, fw - 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 4, fw - 1, Accent);
                    break;
                case DiceDecorKind.Clock:
                {
                    var sc = Mix(Accent, RimDark, 0.25f);
                    SetPx(buf, stride, fw, ox, oy, 2, 0, sc);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, 0, sc);
                    SetPx(buf, stride, fw, ox, oy, 2, fw - 1, sc);
                    SetPx(buf, stride, fw, ox, oy, fw - 3, fw - 1, sc);
                    SetPx(buf, stride, fw, ox, oy, 0, fw / 2, sc);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw / 2, sc);
                    break;
                }
                case DiceDecorKind.Lacquer:
                    for (int k = 2; k <= 5; k++) SetPx(buf, stride, fw, ox, oy, k, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, 1, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    break;
                case DiceDecorKind.SilverLine:
                    for (int x = 3; x < fw - 3; x += 2) SetPx(buf, stride, fw, ox, oy, x, 0, Accent);
                    for (int y = 3; y < fw - 3; y += 2) SetPx(buf, stride, fw, ox, oy, 0, y, Accent);
                    break;
                case DiceDecorKind.Curse:
                    SetPx(buf, stride, fw, ox, oy, 0, 3, Accent);
                    SetPx(buf, stride, fw, ox, oy, 1, 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, 3, 0, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 2, fw - 2, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 4, fw - 1, Accent);
                    SetPx(buf, stride, fw, ox, oy, fw - 1, fw - 4, Accent);
                    break;
            }
        }
    }
}
