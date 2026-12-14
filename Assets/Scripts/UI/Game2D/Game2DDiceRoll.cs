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
        /// <summary>24×24 面の点 (4×4) の左上。 4・10・16 で左右対称・全ピップ間 2px 余白。</summary>
        internal static readonly int[] PipAt24 = { 4, 10, 16 };
        /// <summary>30×30 面の点 (6×6) の左上。 4・12・20 で左右対称・全ピップ間 2px 余白。</summary>
        internal static readonly int[] PipAt30 = { 4, 12, 20 };

        internal static readonly Color32 OutlineCol = new Color32(14, 12, 16, 255);

        // ── 13 スラブ解析ベベル立方体 共通法線 (6 面 + 12 辺 45° 面取り + 8 頂点面取り・GC ゼロ) ──
        internal const float BevelFrac = 0.165f; // B-1 細ベベル (着地 2px 枠と一致)
        internal const float CornerK = 1.82f;
        internal const float InvSqrt2 = 0.70710678f;
        internal const float InvSqrt3 = 0.57735027f;

        internal static readonly Vector3[] BevelSlabs =
        {
            // 0..2: 主 6 面 (軸方向)
            new Vector3(1f, 0f, 0f),
            new Vector3(0f, 1f, 0f),
            new Vector3(0f, 0f, 1f),
            // 3..8: 12 辺 45° 面取り
            new Vector3(InvSqrt2,  InvSqrt2, 0f),
            new Vector3(InvSqrt2, -InvSqrt2, 0f),
            new Vector3(InvSqrt2, 0f,  InvSqrt2),
            new Vector3(InvSqrt2, 0f, -InvSqrt2),
            new Vector3(0f, InvSqrt2,  InvSqrt2),
            new Vector3(0f, InvSqrt2, -InvSqrt2),
            // 9..12: 8 頂点面取り
            new Vector3(InvSqrt3,  InvSqrt3,  InvSqrt3),
            new Vector3(InvSqrt3,  InvSqrt3, -InvSqrt3),
            new Vector3(InvSqrt3, -InvSqrt3,  InvSqrt3),
            new Vector3(InvSqrt3, -InvSqrt3, -InvSqrt3),
        };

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
        private readonly Color32 _rimHi;
        private readonly Color32 _rimMid;
        private readonly Color32 _rimDeep;
        private readonly Color32 _wellShadow;
        private readonly Color32 _wellTopSh;
        private readonly Color32 _wellLeftSh;
        private readonly Color32 _wellBotLip;
        private readonly Color32 _sideHi;
        private readonly Color32 _sideLo;
        private readonly Color32 _sideBot;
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

            var black = new Color32(0, 0, 0, 255);
            var white = new Color32(255, 255, 255, 255);
            _sideDark = Mix(side, black, 0.34f);
            _rimHi = Mix(rim, white, 0.24f);
            _rimMid = Mix(rim, rimDark, 0.48f);
            _rimDeep = Mix(rimDark, black, 0.22f);
            _wellShadow = Mix(well, side, 0.52f);
            _wellTopSh = Mix(well, black, 0.18f);
            _wellLeftSh = Mix(well, black, 0.11f);
            _wellBotLip = Mix(well, rim, 0.22f);
            _sideHi = Mix(side, rim, 0.24f);
            _sideLo = Mix(side, black, 0.24f);
            _sideBot = Mix(side, black, 0.14f);
        }

        internal static Color32 Mix(Color32 a, Color32 b, float t)
        {
            float it = 1f - t;
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.r * it + b.r * t), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.g * it + b.g * t), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.b * it + b.b * t), 0, 255), 255);
        }

        /// <summary>13 スラブ 3D 回転用: 主 6 面 (清潔な無地 Well) の 4 段シェーディング。</summary>
        public Color32 FaceColor(float lam)
            => lam > 0.65f ? Well : lam > 0.36f ? _wellShadow : lam > 0.10f ? Side : _sideDark;

        /// <summary>13 スラブ 3D 回転用: 辺・頂点ベベルの 5 段シェーディング (正面右下角 -0.086 は RimDark で縁取り同化を防止)。</summary>
        public Color32 BevelColor(float lam)
            => lam > 0.86f ? _rimHi : lam > 0.56f ? Rim : lam > 0.34f ? _rimMid : lam > -0.22f ? RimDark : _rimDeep;

        /// <summary>互換 18×18 画素種別 (ヒビ割れ・外周ノイズなし)。</summary>
        public byte[] Cls(int v)
        {
            if (v < 1 || v >= _cls.Length) v = 0;
            if (_cls[v] != null) return _cls[v];
            const int n = Game2DDiceRoll.Face;
            var a = new byte[n * n];

            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    bool border = x < 2 || y < 2 || x >= n - 2 || y >= n - 2;
                    if (!border) { a[y * n + x] = 0; continue; }
                    a[y * n + x] = (byte)(x < 2 || y < 2 ? 1 : 2);
                }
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

        /// <summary>互換 4 段面シェーディング色。</summary>
        public Color32 Color(int cls, int tier, bool odd)
        {
            switch (cls)
            {
                case Pip: return PipCol;
                case PipHi: return PipHiCol;
                case 7: return Accent;
                case 3: return tier == 0 ? RimDark : _sideDark;
                case 6: return tier == 0 ? _rimHi : _rimMid;
                case 1:
                    return tier == 0 ? Rim : tier == 1 ? _rimMid : tier == 2 ? RimDark : _rimDeep;
                case 2:
                    return tier == 0 ? RimDark : tier == 1 ? Side : _rimDeep;
                default:
                    return tier == 0 ? Well : tier == 1 ? _wellShadow : tier == 2 ? Side : _sideDark;
            }
        }

        /// <summary>カード挿込用 18×18 正面絵 (B-1 クリーンベベル・ヒビ割れなし・鮮やかな整数格子ピップ)。</summary>
        public Color32[] Img(int v)
        {
            if (v < 1 || v >= _img18.Length) v = 0;
            if (_img18[v] != null) return _img18[v];
            const int fw = Game2DDiceRoll.Face;
            var px = new Color32[fw * fw];
            RenderCleanBevelFront(px, fw, fw, 0, 0, v, roundTopOnly: false, roundAll: false);
            return _img18[v] = px;
        }

        /// <summary>着地用 B-1 + S-B スプライト (完全凸型の面取りベベル＋清潔な出目盤＋底厚み th＋1px 暗縁取り・ヒビ割れなし・右下角 RimDark 統一)。</summary>
        public KitSrc SettledA3(int v, int fw, int th = 0)
        {
            v = Mathf.Clamp(v, 0, 9);
            int key = (fw << 12) | (th << 6) | v;
            if (_a3Cache.TryGetValue(key, out var cached)) return cached;

            int inW = fw, inH = fw + th;
            var inner = new Color32[inW * inH];
            int rimW = fw >= 22 ? 2 : 1;

            // 1) 正面 fw×fw: B-1 クリーンベベル (th > 0 は上角のみ面取りし下辺を底厚みへ真っ直ぐ繋いでくびれゼロ)
            RenderCleanBevelFront(inner, inW, fw, 0, 0, v, roundTopOnly: th > 0, roundAll: th == 0);

            // 2) 底厚み th 行 (完全凸型: S-B 3px 戦闘帯 / 2px 床 / 4px イベント)
            if (th > 0)
            {
                inner[(fw - 1) * inW + 0] = _sideHi;
                inner[(fw - 1) * inW + (fw - 1)] = _sideLo;
                for (int y = 0; y < th; y++)
                {
                    int rem = th - 1 - y;
                    int ins = th >= 3
                        ? Mathf.Max(0, Mathf.Min(rimW, rimW - rem))
                        : (rem == 0 ? 1 : 0);
                    int row = (fw + y) * inW;
                    for (int x = ins; x < fw - ins; x++)
                    {
                        Color32 col = Side;
                        if (x == ins) col = _sideHi;
                        else if (x == fw - 1 - ins) col = _sideLo;
                        else if (rem == 0) col = _sideBot;
                        inner[row + x] = col;
                    }
                }
            }

            // 3) 1px 暗縁取り (4 近傍・OutlineCol 統一)
            int outW = inW + 2, outH = inH + 2;
            var outPx = new Color32[outW * outH];
            for (int y = 0; y < inH; y++)
            {
                int sRow = y * inW;
                int dRow = (y + 1) * outW + 1;
                for (int x = 0; x < inW; x++)
                    outPx[dRow + x] = inner[sRow + x];
            }
            var edge = Game2DDiceRoll.OutlineCol;
            for (int y = 0; y < outH; y++)
            {
                int dRow = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    if (outPx[dRow + x].a > 0) continue;
                    bool adj = IsInnerSolid(inner, inW, inH, x - 2, y - 1)
                            || IsInnerSolid(inner, inW, inH, x,     y - 1)
                            || IsInnerSolid(inner, inW, inH, x - 1, y - 2)
                            || IsInnerSolid(inner, inW, inH, x - 1, y);
                    if (adj) outPx[dRow + x] = edge;
                }
            }

            var kit = new KitSrc { w = outW, h = outH, px = outPx };
            _a3Cache[key] = kit;
            return kit;
        }

        private static bool IsInnerSolid(Color32[] inner, int w, int h, int x, int y)
            => x >= 0 && x < w && y >= 0 && y < h && inner[y * w + x].a > 0;

        private void RenderCleanBevelFront(Color32[] buf, int stride, int fw, int ox, int oy, int val, bool roundTopOnly, bool roundAll)
        {
            int rimW = fw >= 22 ? 2 : 1;
            int chamfer = rimW;

            for (int y = 0; y < fw; y++)
            {
                int ins = 0;
                if (roundAll)
                    ins = Mathf.Max(0, Mathf.Max(chamfer - y, chamfer - (fw - 1 - y)));
                else if (roundTopOnly)
                    ins = Mathf.Max(0, chamfer - y);

                int row = (oy + y) * stride + ox;
                for (int x = ins; x < fw - ins; x++)
                {
                    bool inWell = x >= rimW && x <= fw - 1 - rimW && y >= rimW && y <= fw - 1 - rimW;
                    Color32 col;
                    if (inWell)
                    {
                        col = Well;
                        if (y == rimW) col = _wellTopSh;
                        else if (x == rimW) col = _wellLeftSh;
                        else if (y == fw - 1 - rimW || x == fw - 1 - rimW) col = _wellBotLip;
                    }
                    else
                    {
                        int dTop = y;
                        int dLeft = x;
                        int dBot = fw - 1 - y;
                        int dRight = fw - 1 - x;
                        // 4 角対称のベベル明暗 (右下角は side_dark へ落とさず RimDark で統一)
                        if (dTop + dLeft <= chamfer + 1)
                            col = _rimHi;
                        else if (dTop < rimW && dRight < rimW)
                            col = dTop >= dRight ? _rimMid : Rim;
                        else if (dBot < rimW && dLeft < rimW)
                            col = dLeft >= dBot ? _rimMid : RimDark;
                        else if (dTop < rimW || dLeft < rimW)
                            col = Rim;
                        else
                            col = RimDark;
                    }
                    buf[row + x] = col;
                }
            }

            if (val < 1 || val > 9) return;

            // 回転中と同一の鮮やかな PipCol / PipHiCol (暗い縁リングなし・完全左右上下対称)
            if (fw >= 30)
            {
                if (val == 1) StampBrightPip(buf, stride, ox + 11, oy + 11, 8);
                else
                {
                    var p = Game2DDiceRoll.Pips[val];
                    for (int i = 0; i < p.Length; i++)
                        StampBrightPip(buf, stride, ox + Game2DDiceRoll.PipAt30[p[i] % 3], oy + Game2DDiceRoll.PipAt30[p[i] / 3], 6);
                }
            }
            else if (fw >= 24)
            {
                if (val == 1) StampBrightPip(buf, stride, ox + 9, oy + 9, 6);
                else
                {
                    var p = Game2DDiceRoll.Pips[val];
                    for (int i = 0; i < p.Length; i++)
                        StampBrightPip(buf, stride, ox + Game2DDiceRoll.PipAt24[p[i] % 3], oy + Game2DDiceRoll.PipAt24[p[i] / 3], 4);
                }
            }
            else // fw == 18
            {
                if (val == 1) StampBrightPip(buf, stride, ox + 6, oy + 6, 6);
                else
                {
                    var p = Game2DDiceRoll.Pips[val];
                    for (int i = 0; i < p.Length; i++)
                        StampBrightPip(buf, stride, ox + Game2DDiceRoll.PipAt[p[i] % 3], oy + Game2DDiceRoll.PipAt[p[i] / 3], 4);
                }
            }
        }

        private void StampBrightPip(Color32[] buf, int stride, int x0, int y0, int sz)
        {
            for (int dy = 0; dy < sz; dy++)
            {
                int row = (y0 + dy) * stride + x0;
                for (int dx = 0; dx < sz; dx++)
                {
                    if ((dx == 0 || dx == sz - 1) && (dy == 0 || dy == sz - 1)) continue;
                    bool hi = (dx == sz - 2 && dy == sz - 2)
                              || (sz >= 6 && ((dx == sz - 3 && dy == sz - 2) || (dx == sz - 2 && dy == sz - 3)));
                    buf[row + dx] = hi ? PipHiCol : PipCol;
                }
            }
        }
    }
}
