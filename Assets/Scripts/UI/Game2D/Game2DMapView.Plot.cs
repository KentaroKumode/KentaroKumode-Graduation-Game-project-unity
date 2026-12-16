using System.Collections.Generic;
using MapSystem;
using MapSystem.FreeMove;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 航行モードのダークファンタジー古地図作図。
    /// 地: 層ごとの紙面・石版・灰褐の 4 段等高線 + 涸れ川脈 + 方位線 (5層) + 二重罫線。
    /// 山: 1 dot の手描きインク山脈。 縄張り: 斜線ハッチングと赤黒い染みによる 1 つの危険領域。
    /// 道: 全層統一の 1 dot S字インク点線 (ホバー時のみ元の点線を光で直接上書き + 上昇パーティクル)。
    /// 点: 黒丸・フチ・影なしの完全フラット刻印 (通常・エリートは統一色、ボスのみ暗い乾血色)。
    /// 自分: 松明を掲げた旅人コマ (最前面)。 読み出し: 8 方位コンパスローズ + 計器文字。
    /// </summary>
    public partial class Game2DMapView
    {
        private Color32[] _bg;
        private int _bgFloor = -1;
        private float _bgLox = float.NaN, _bgLoy = float.NaN, _bgLs = float.NaN;
        private int _lastDrawnFloor = -1;
        private float _lastDrawnLox = float.NaN, _lastDrawnLoy = float.NaN, _lastDrawnLs = float.NaN;

        // ── 世界座標に固定された古地図テクスチャ (パン・ズーム時にノードや山と完全 1:1 で動く) ──
        private const int WorldW = 768, WorldH = 448;
        private Color32[] _worldBg;
        private int _worldFloor = -1;
        private float _wMinX, _wMinY, _wScaleX, _wScaleY;
        private static byte[] _vigLut;

        // ── 縄張り領域の事前ベイクキャッシュ (層・ズーム・縄張り集合が変わった時のみ再計算、パン中は O(1)/画素の転送のみ) ──
        private readonly List<Vector2> _terrPts = new List<Vector2>(64);
        private float[] _terrPtX, _terrPtY;
        private Color32[] _terrBuf;
        private int _terrMinX, _terrMinY, _terrW, _terrH;
        private int _terrCacheHash, _terrCacheFloor = -1;
        private float _terrCacheLs = float.NaN;
        private object _terrCacheLayout;
        private bool _terrCacheValid;

        private static void EnsureVigLut()
        {
            if (_vigLut != null) return;
            _vigLut = new byte[W * H];
            for (int y = 0; y < H; y++)
            {
                float ry = (y - H * 0.5f) / (H * 0.56f);
                float ry2 = ry * ry * 1.15f;
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    float rx = (x - W * 0.5f) / (W * 0.62f);
                    float vig = Mathf.Clamp01(Mathf.Pow(rx * rx * 0.7f + ry2, 0.85f));
                    // シェーダ側 _Vignette との二重減光を避けるため、地図バッファ側は極薄の陰影に留める (中央 = 255、四隅付近 = 230・約 10% 減光)
                    float k = 1f - vig * 0.10f;
                    _vigLut[row + x] = (byte)Mathf.Clamp(Mathf.RoundToInt(k * 255f), 220, 255);
                }
            }
        }

        private void EnsureWorldBg()
        {
            if (_worldBg != null && _worldFloor == _viewFloor) return;
            if (_worldBg == null) _worldBg = new Color32[WorldW * WorldH];
            _worldFloor = _viewFloor;

            float mapW = (float)FreeMapParams.Width, mapH = (float)FreeMapParams.Height;
            float padX = mapW * 0.55f, padY = mapH * 0.55f;
            _wMinX = -padX; _wMinY = -padY;
            _wScaleX = (WorldW - 1) / (mapW + padX * 2f);
            _wScaleY = (WorldH - 1) / (mapH + padY * 2f);

            BakeWorldGround(_worldBg, WorldW, WorldH, _lc);
            _bgFloor = -1; // 画面キャッシュも更新させる
        }

        private static void BakeWorldGround(Color32[] dst, int bw, int bh, Lc lc)
        {
            float sx = (float)W / bw, sy = (float)H / bh;
            for (int y = 0; y < bh; y++)
            {
                float ny = y * sy;
                float ry = (y - bh * 0.5f) / (bh * 0.56f);
                float ry2 = ry * ry * 0.9f;
                int row = y * bw;
                for (int x = 0; x < bw; x++)
                {
                    float nx = x * sx;
                    float n = FbmSmooth(nx * 1.35f, ny * 1.35f, lc.seed);
                    float rx = (x - bw * 0.5f) / (bw * 0.62f);
                    float edge = Mathf.Clamp01(Mathf.Pow(rx * rx * 0.55f + ry2, 0.80f));
                    float hv = n * 0.78f + (1f - edge) * 0.34f + (H2d(x, y, lc.seed + 3) - 0.5f) * 0.035f;
                    Color32 c = hv < 0.40f ? lc.bg : hv < 0.58f ? lc.fill2 : hv < 0.74f ? lc.band2 : lc.band3;
                    if ((y % 3 == 0) && H2d(x >> 3, y, lc.seed + 55) < 0.25f) c = Mix(c, lc.bg, 0.08f);
                    dst[row + x] = c;
                }
            }

            // 古紙・石面の微細な斑点 (世界座標に固定)
            for (int k = 0; k < 240; k++)
            {
                int fx = Mathf.FloorToInt(H2d(k, 1, lc.seed) * (bw - 24)) + 12;
                int fy = Mathf.FloorToInt(H2d(k, 2, lc.seed) * (bh - 24)) + 12;
                PutWorldBufA(dst, bw, bh, fx, fy, (k % 3 == 0) ? lc.landE : lc.inkDark, 0.44f);
            }

            // 第 5 層: 世界中心から伸びる古海図の放射方位線 (ラムライン)
            if (lc.rhumb)
            {
                float fx = bw * 0.48f, fy = bh * 0.50f;
                for (int k = 0; k < 16; k++)
                {
                    float a = k / 16f * Mathf.PI * 2f;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    for (int r = 36; r < 520; r += 4)
                    {
                        int px = Mathf.FloorToInt(fx + ca * r), py = Mathf.FloorToInt(fy + sa * r);
                        if (px > 4 && px < bw - 4 && py > 4 && py < bh - 4) PutWorldBufA(dst, bw, bh, px, py, lc.inkMid, 0.36f);
                    }
                }
            }

            // 涸れ川・地脈の淡い筋 (世界座標に固定)
            TraceWorldRiver(dst, bw, bh, lc, bw * 0.44f, bh * 0.06f, 0.22f, 1.00f, 380, lc.seed + 101);
            TraceWorldRiver(dst, bw, bh, lc, bw * 0.50f, bh * 0.46f, -0.35f, 0.85f, 190, lc.seed + 202);
            TraceWorldRiver(dst, bw, bh, lc, bw * 0.51f, bh * 0.30f, 0.45f, 0.72f, 175, lc.seed + 303);
            TraceWorldRiver(dst, bw, bh, lc, bw * 0.24f, bh * 0.14f, 0.30f, 0.90f, 260, lc.seed + 404);
            TraceWorldRiver(dst, bw, bh, lc, bw * 0.74f, bh * 0.18f, -0.28f, 0.92f, 250, lc.seed + 505);
        }

        private static void PutWorldBufA(Color32[] dst, int bw, int bh, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= bw || y >= bh || a <= 0f) return;
            int i = y * bw + x; var d = dst[i];
            dst[i] = new Color32((byte)(d.r + (c.r - d.r) * a), (byte)(d.g + (c.g - d.g) * a), (byte)(d.b + (c.b - d.b) * a), 255);
        }

        private static void TraceWorldRiver(Color32[] dst, int bw, int bh, Lc lc, float x, float y, float dxBias, float dyBias, int length, int seed)
        {
            float fx = x, fy = y;
            for (int k = 0; k < length; k++)
            {
                float ang = (VNoise(fx, fy, 32f, seed) - 0.5f) * 2.2f;
                fx += dxBias + Mathf.Sin(ang) * 0.9f;
                fy += dyBias + Mathf.Cos(ang) * 0.4f;
                int ix = Mathf.RoundToInt(fx), iy = Mathf.RoundToInt(fy);
                if (ix > 4 && ix < bw - 4 && iy > 4 && iy < bh - 4)
                {
                    PutWorldBufA(dst, bw, bh, ix, iy, lc.river, 0.48f);
                    if (k % 3 == 0) PutWorldBufA(dst, bw, bh, ix + 1, iy, lc.river, 0.25f);
                }
            }
        }

        // ── 地 (カメラ視点に応じて世界地図を切り出し・静止時はキャッシュ再利用・パン中は _buf へ直描き) ──
        private void Background()
        {
            EnsureVigLut();
            EnsureWorldBg();
            if (_bg != null && _bgFloor == _viewFloor && _bgLox == _lox && _bgLoy == _loy && _bgLs == _ls)
            {
                System.Array.Copy(_bg, _buf, _buf.Length);
                _lastDrawnFloor = _viewFloor; _lastDrawnLox = _lox; _lastDrawnLoy = _loy; _lastDrawnLs = _ls;
                return;
            }
            bool camMoving = _lastDrawnFloor == _viewFloor && (_lastDrawnLox != _lox || _lastDrawnLoy != _loy || _lastDrawnLs != _ls);
            _lastDrawnFloor = _viewFloor; _lastDrawnLox = _lox; _lastDrawnLoy = _loy; _lastDrawnLs = _ls;

            Color32[] dst;
            if (camMoving)
            {
                dst = _buf;
            }
            else
            {
                if (_bg == null) _bg = new Color32[W * H];
                _bgFloor = _viewFloor; _bgLox = _lox; _bgLoy = _loy; _bgLs = _ls;
                dst = _bg;
            }

            float invLs = 1f / Mathf.Max(0.01f, _ls);
            float dtx = invLs * _wScaleX;
            float dty = invLs * _wScaleY;
            float txStart = ((0.5f - _lox) * invLs - _wMinX) * _wScaleX;
            float ty = ((0.5f - _loy) * invLs - _wMinY) * _wScaleY;

            const int MaxX = WorldW - 1, MaxY = WorldH - 1;
            int dtxFix = Mathf.RoundToInt(dtx * 65536f);
            int tx0Fix = Mathf.RoundToInt(txStart * 65536f);
            // スキャンラインを [左端クランプ][中央ノーチェック][右端クランプ] の 3 区間に分割し内ループ分岐をゼロ化
            int xLeftEnd = txStart >= 0f ? 0 : Mathf.Min(W, Mathf.CeilToInt(-txStart / Mathf.Max(1e-6f, dtx)));
            int xRightStart = txStart >= MaxX ? 0 : Mathf.Clamp(Mathf.CeilToInt((MaxX - txStart) / Mathf.Max(1e-6f, dtx)), xLeftEnd, W);

            var worldBg = _worldBg;
            var vigLut = _vigLut;
            for (int y = 0; y < H; y++)
            {
                int iy = (int)ty;
                if (iy < 0) iy = 0; else if (iy > MaxY) iy = MaxY;
                int srcRow = iy * WorldW;
                int dstRow = (H - 1 - y) * W;
                int vigRow = y * W;
                if (xLeftEnd > 0)
                {
                    var c0 = worldBg[srcRow];
                    for (int x = 0; x < xLeftEnd; x++)
                    {
                        int s = vigLut[vigRow + x] + 1;
                        dst[dstRow + x] = new Color32((byte)((c0.r * s) >> 8), (byte)((c0.g * s) >> 8), (byte)((c0.b * s) >> 8), 255);
                    }
                }
                int txFix = tx0Fix + xLeftEnd * dtxFix;
                for (int x = xLeftEnd; x < xRightStart; x++)
                {
                    int ix = txFix >> 16;
                    if (ix < 0) ix = 0; else if (ix > MaxX) ix = MaxX;
                    var c = worldBg[srcRow + ix];
                    int s = vigLut[vigRow + x] + 1;
                    dst[dstRow + x] = new Color32((byte)((c.r * s) >> 8), (byte)((c.g * s) >> 8), (byte)((c.b * s) >> 8), 255);
                    txFix += dtxFix;
                }
                if (xRightStart < W)
                {
                    var c1 = worldBg[srcRow + MaxX];
                    for (int x = xRightStart; x < W; x++)
                    {
                        int s = vigLut[vigRow + x] + 1;
                        dst[dstRow + x] = new Color32((byte)((c1.r * s) >> 8), (byte)((c1.g * s) >> 8), (byte)((c1.b * s) >> 8), 255);
                    }
                }
                ty += dty;
            }

            // 古地図の二重外罫 (ビューポート枠として固定・四隅に 4×4 角飾り)
            BoxOutlineBuf(dst, 5, 5, W - 10, H - 10, _lc.border);
            BoxOutlineBuf(dst, 8, 8, W - 16, H - 16, _lc.grid);
            BoxOutlineBuf(dst, 5, 5, 4, 4, _lc.border);
            BoxOutlineBuf(dst, W - 9, 5, 4, 4, _lc.border);
            BoxOutlineBuf(dst, 5, H - 9, 4, 4, _lc.border);
            BoxOutlineBuf(dst, W - 9, H - 9, 4, 4, _lc.border);
            if (!camMoving) System.Array.Copy(_bg, _buf, _buf.Length);
        }

        /// <summary>層の古地図地 (等高線帯 + 紙目・石目 + 涸れ川 + 5層方位線 + 罫線) を W×H の画素へ描く。 ロード画面も同じ地を敷く。</summary>
        internal static void Ground(Color32[] dst, int floor) => Ground(dst, Pals[Mathf.Clamp(floor, 1, 7)]);

        private static void Ground(Color32[] dst, Lc lc)
        {
            for (int y = 0; y < H; y++)
            {
                float ry = (y - H * 0.5f) / (H * 0.56f);
                float ry2 = ry * ry * 1.15f;
                for (int x = 0; x < W; x++)
                {
                    float n = FbmSmooth(x, y, lc.seed);
                    float rx = (x - W * 0.5f) / (W * 0.62f);
                    float vig = Mathf.Clamp01(Mathf.Pow(rx * rx * 0.7f + ry2, 0.75f));
                    float hv = n * 0.72f + (1f - vig) * 0.42f + (H2d(x, y, lc.seed + 3) - 0.5f) * 0.035f;
                    Color32 c = hv < 0.40f ? lc.bg : hv < 0.58f ? lc.fill2 : hv < 0.74f ? lc.band2 : lc.band3;
                    if ((y % 3 == 0) && H2d(x >> 3, y, lc.seed + 55) < 0.25f) c = Mix(c, lc.bg, 0.08f);
                    dst[(H - 1 - y) * W + x] = c;
                }
            }

            // 古紙・石面の微細な斑点
            for (int k = 0; k < 95; k++)
            {
                int fx = Mathf.FloorToInt(H2d(k, 1, lc.seed) * (W - 24)) + 12;
                int fy = Mathf.FloorToInt(H2d(k, 2, lc.seed) * (H - 24)) + 12;
                PutBufA(dst, fx, fy, (k % 3 == 0) ? lc.landE : lc.inkDark, 0.42f);
            }

            // 第 5 層: 古海図の放射方位線 (ラムライン)
            if (lc.rhumb)
            {
                const float fx = 224f, fy = 136f;
                for (int k = 0; k < 16; k++)
                {
                    float a = k / 16f * Mathf.PI * 2f;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    for (int r = 28; r < 320; r += 4)
                    {
                        int px = Mathf.FloorToInt(fx + ca * r), py = Mathf.FloorToInt(fy + sa * r);
                        if (px > 10 && px < W - 10 && py > 10 && py < H - 10) PutBufA(dst, px, py, lc.inkMid, 0.34f);
                    }
                }
            }

            // 涸れ川・地脈の淡い筋
            TraceRiverBuf(dst, lc, 205f, 18f, 0.22f, 1.00f, 235, lc.seed + 101);
            TraceRiverBuf(dst, lc, 238f, 128f, -0.35f, 0.85f, 110, lc.seed + 202);
            TraceRiverBuf(dst, lc, 242f, 84f, 0.45f, 0.72f, 95, lc.seed + 303);

            // 古地図の二重外罫
            BoxOutlineBuf(dst, 5, 5, W - 10, H - 10, lc.border);
            BoxOutlineBuf(dst, 8, 8, W - 16, H - 16, lc.grid);
            BoxOutlineBuf(dst, 5, 5, 4, 4, lc.border);
            BoxOutlineBuf(dst, W - 9, 5, 4, 4, lc.border);
            BoxOutlineBuf(dst, 5, H - 9, 4, 4, lc.border);
            BoxOutlineBuf(dst, W - 9, H - 9, 4, 4, lc.border);
        }

        private static void TraceRiverBuf(Color32[] dst, Lc lc, float x, float y, float dxBias, float dyBias, int length, int seed)
        {
            float fx = x, fy = y;
            for (int k = 0; k < length; k++)
            {
                float ang = (VNoise(fx, fy, 26f, seed) - 0.5f) * 2.2f;
                fx += dxBias + Mathf.Sin(ang) * 0.9f;
                fy += dyBias + Mathf.Cos(ang) * 0.4f;
                int ix = Mathf.RoundToInt(fx), iy = Mathf.RoundToInt(fy);
                if (ix > 10 && ix < W - 10 && iy > 10 && iy < H - 10)
                {
                    PutBufA(dst, ix, iy, lc.river, 0.48f);
                    if (k % 3 == 0) PutBufA(dst, ix + 1, iy, lc.river, 0.25f);
                }
            }
        }

        // ── 手描き山脈・環境インク記号 ──

        private void DrawInkMountain(Vector2 q, float ra, float rb, int seed)
        {
            float scale = Mathf.Clamp(Mathf.Max(ra, rb) / 28f, 0.55f, 1.45f);
            DrawPeak(q.x - ra * 0.35f, q.y + 1f, Mathf.RoundToInt(9 * scale), Mathf.RoundToInt(10 * scale), Mathf.RoundToInt(9 * scale), seed);
            DrawPeak(q.x + 2f * scale, q.y - 6f * scale, Mathf.RoundToInt(12 * scale), Mathf.RoundToInt(14 * scale), Mathf.RoundToInt(14 * scale), seed + 1);
            DrawPeak(q.x + ra * 0.38f, q.y + 2f, Mathf.RoundToInt(8 * scale), Mathf.RoundToInt(10 * scale), Mathf.RoundToInt(8 * scale), seed + 2);
        }

        private void DrawPeak(float pxF, float pyF, int wl, int wr, int ph, int seed)
        {
            if (ph < 3) return;
            int px = Mathf.RoundToInt(pxF), py = Mathf.RoundToInt(pyF);
            if (px + wr < 8 || px - wl > W - 8 || py + ph < 8 || py > H - 8) return;
            float inv = 1f / Mathf.Max(1, ph - 1);
            for (int dy = 0; dy < ph; dy++)
            {
                float t = dy * inv;
                float fl = Mathf.Pow(t, 1.15f);
                int xl = px - Mathf.RoundToInt(wl * fl);
                int xr = px + Mathf.RoundToInt(wr * fl);
                int xs = px + Mathf.RoundToInt(Mathf.Sin(dy * 0.5f + seed) * 1.1f + t * 1.2f);
                int rowY = py + dy;
                if (rowY < 9 || rowY >= H - 9) continue;
                for (int x = xs + 1; x < xr; x++)
                    if (x > 8 && x < W - 8 && ((x - dy) % 3 == 0)) PutA(x, rowY, _lc.inkMid, 0.42f);
                if (xl > 8 && xl < W - 8) PutA(xl, rowY, _lc.inkDark, 0.88f);
                if (xr > 8 && xr < W - 8) PutA(xr, rowY, _lc.inkDark, 0.82f);
                if (xs > 8 && xs < W - 8) PutA(xs, rowY, _lc.inkDark, 0.65f);
            }
            int by = py + ph + 1;
            if (by > 8 && by < H - 8)
            {
                for (int dx = -wl - 3; dx <= wr + 3; dx += 3)
                    if (px + dx > 8 && px + dx < W - 8 && H2d(px + dx, py + ph, seed) > 0.35f)
                        PutA(px + dx, by, _lc.inkDark, 0.55f);
            }
        }

        /// <summary>世界座標に固定された小さな環境インク記号 (墓標・枯れ枝・小針葉樹)。 ノードを避けて控えめに置く。</summary>
        private void DrawMapDoodles(FreeMapSim sim)
        {
            var lay = sim.Layout;
            float mapW = (float)FreeMapParams.Width, mapH = (float)FreeMapParams.Height;
            for (int k = 0; k < 18; k++)
            {
                float wx = (0.06f + H2d(k, 11, _lc.seed + 401) * 0.88f) * mapW;
                float wy = (0.08f + H2d(k, 23, _lc.seed + 401) * 0.84f) * mapH;
                var q = Sp(wx, wy);
                if (q.x < 14 || q.x > W - 14 || q.y < 14 || q.y > H - 14) continue;
                bool near = false;
                for (int i = 0; i < lay.Count; i++)
                {
                    if (sim.IsSunk(i)) continue;
                    var np = Sp(lay.pos[i]);
                    float dx = q.x - np.x, dy = q.y - np.y;
                    if (dx * dx + dy * dy < 18f * 18f) { near = true; break; }
                }
                if (near) continue;
                string dgName = (k % 5 == 0) ? "doodle_pine" : (k % 3 == 0) ? "doodle_branch" : "doodle_cross";
                FlatGlyph(IconRows(dgName), q.x, q.y, _lc.inkDark, 0.78f);
            }
        }

        // ── 縄張り領域 (斜線ハッチング + 赤黒い染み + 有機的境界線・ズーム/縄張り変化時のみ焼成キャッシュ) ──

        private static void BlendOver(ref float pr, ref float pg, ref float pb, ref float invA, Color32 c, float a)
        {
            float k = 1f - a;
            pr = pr * k + c.r * a;
            pg = pg * k + c.g * a;
            pb = pb * k + c.b * a;
            invA *= k;
        }

        private void EnsureTerritoryCache(FreeMapSim sim)
        {
            int sig = 17;
            int nodeCount = 0;
            foreach (int i in sim.Territory)
            {
                if (sim.IsSunk(i)) continue;
                sig = sig * 31 + i;
                nodeCount++;
            }
            if (nodeCount == 0) { _terrCacheValid = true; _terrW = 0; _terrH = 0; _terrCacheHash = 0; _terrCacheFloor = _viewFloor; _terrCacheLs = _ls; _terrCacheLayout = sim.Layout; return; }
            if (_terrCacheValid && ReferenceEquals(_terrCacheLayout, sim.Layout) && _terrCacheFloor == _viewFloor && _terrCacheLs == _ls && _terrCacheHash == sig) return;

            var lay = sim.Layout;
            _terrPts.Clear();
            float minX = 1e9f, maxX = -1e9f, minY = 1e9f, maxY = -1e9f;
            foreach (int i in sim.Territory)
            {
                if (sim.IsSunk(i)) continue;
                var lp = lay.pos[i];
                var p = new Vector2(Mathf.Floor((float)lp.x * _ls + 0.5f) + 0.5f, Mathf.Floor((float)lp.y * _ls + 0.5f) + 0.5f);
                _terrPts.Add(p);
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
            }

            foreach (var (a, b) in sim.Roads())
            {
                if (sim.IsSunk(a) || sim.IsSunk(b) || !sim.InTerritory(a) || !sim.InTerritory(b)) continue;
                var la = lay.pos[a]; var lb = lay.pos[b];
                var pa = new Vector2(Mathf.Floor((float)la.x * _ls + 0.5f) + 0.5f, Mathf.Floor((float)la.y * _ls + 0.5f) + 0.5f);
                var pb = new Vector2(Mathf.Floor((float)lb.x * _ls + 0.5f) + 0.5f, Mathf.Floor((float)lb.y * _ls + 0.5f) + 0.5f);
                _terrPts.Add(Vector2.Lerp(pa, pb, 0.25f));
                _terrPts.Add(Vector2.Lerp(pa, pb, 0.50f));
                _terrPts.Add(Vector2.Lerp(pa, pb, 0.75f));
            }

            float rad = Mathf.Clamp(0.68f * _hopUnit * _ls, 26f, 42f);
            float rad2 = rad * rad, invRad = 1f / rad;
            int minMx = Mathf.FloorToInt(minX - rad - 4f);
            int maxMx = Mathf.CeilToInt(maxX + rad + 4f);
            int minMy = Mathf.FloorToInt(minY - rad - 4f);
            int maxMy = Mathf.CeilToInt(maxY + rad + 4f);
            int tw = maxMx - minMx + 1;
            int th = maxMy - minMy + 1;
            int need = tw * th;
            if (_terrBuf == null || _terrBuf.Length < need) _terrBuf = new Color32[need];

            int ptCount = _terrPts.Count;
            if (_terrPtX == null || _terrPtX.Length < ptCount) { _terrPtX = new float[ptCount]; _terrPtY = new float[ptCount]; }
            for (int k = 0; k < ptCount; k++) { _terrPtX[k] = _terrPts[k].x; _terrPtY[k] = _terrPts[k].y; }

            float invLs = 1f / Mathf.Max(0.01f, _ls);
            int seedWarp = _lc.seed + 61, seedHatch = _lc.seed + 91;
            var pxArr = _terrPtX;
            var pyArr = _terrPtY;
            var buf = _terrBuf;
            var empty = new Color32(0, 0, 0, 255);

            for (int ry = 0; ry < th; ry++)
            {
                int my = minMy + ry;
                float wy = my * invLs;
                int rowOff = ry * tw;
                for (int rx = 0; rx < tw; rx++)
                {
                    int mx = minMx + rx;
                    float field = 0f;
                    for (int k = 0; k < ptCount; k++)
                    {
                        float dx = mx - pxArr[k], dy = my - pyArr[k];
                        float d2 = dx * dx + dy * dy;
                        if (d2 < rad2)
                        {
                            float t = 1f - Mathf.Sqrt(d2) * invRad;
                            field += t * t;
                        }
                    }
                    if (field <= 0.12f) { buf[rowOff + rx] = empty; continue; }
                    float wx = mx * invLs;
                    float nw = (VNoise(wx * 22f, wy * 22f, 12f, seedWarp) - 0.5f) * 0.20f;
                    float f = field + nw;
                    if (f <= 0.24f) { buf[rowOff + rx] = empty; continue; }

                    float pr = 0f, pg = 0f, pb = 0f, invA = 1f;
                    float stainA = Mathf.Min(0.42f, 0.14f + (f - 0.24f) * 0.36f);
                    BlendOver(ref pr, ref pg, ref pb, ref invA, ColTerrWash, stainA);
                    int hmod = (mx + my) % 5; if (hmod < 0) hmod += 5;
                    if (hmod == 0 && f > 0.28f && H2d(mx >> 1, my >> 1, seedHatch) > 0.22f)
                        BlendOver(ref pr, ref pg, ref pb, ref invA, ColTerrHatch, Mathf.Min(0.46f, 0.18f + (f - 0.28f) * 0.45f));
                    int bmod = (mx + my * 2) % 3; if (bmod < 0) bmod += 3;
                    if (f < 0.295f && bmod != 0)
                        BlendOver(ref pr, ref pg, ref pb, ref invA, ColTerrEdge, 0.72f);

                    buf[rowOff + rx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(pr), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(pg), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(pb), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(invA * 255f), 0, 254));
                }
            }

            _terrMinX = minMx; _terrMinY = minMy; _terrW = tw; _terrH = th;
            _terrCacheHash = sig; _terrCacheFloor = _viewFloor; _terrCacheLs = _ls; _terrCacheLayout = lay; _terrCacheValid = true;
        }

        private void DrawTerritoryZone(FreeMapSim sim)
        {
            EnsureTerritoryCache(sim);
            if (_terrW <= 0 || _terrH <= 0) return;

            int ox = Mathf.RoundToInt(_lox), oy = Mathf.RoundToInt(_loy);
            int sx0 = Mathf.Max(9, ox + _terrMinX);
            int sx1 = Mathf.Min(W - 9, ox + _terrMinX + _terrW - 1);
            int sy0 = Mathf.Max(9, oy + _terrMinY);
            int sy1 = Mathf.Min(H - 9, oy + _terrMinY + _terrH - 1);
            if (sx0 > sx1 || sy0 > sy1) return;

            var tbuf = _terrBuf;
            var dst = _buf;
            int tw = _terrW, baseX = ox + _terrMinX, baseY = oy + _terrMinY;
            for (int y = sy0; y <= sy1; y++)
            {
                int srcRow = (y - baseY) * tw - baseX;
                int dstRow = (H - 1 - y) * W;
                for (int x = sx0; x <= sx1; x++)
                {
                    var tc = tbuf[srcRow + x];
                    int inv = tc.a;
                    if (inv == 255) continue;
                    int di = dstRow + x;
                    var d = dst[di];
                    int m = inv + 1;
                    int r = ((d.r * m) >> 8) + tc.r;
                    int g = ((d.g * m) >> 8) + tc.g;
                    int b = ((d.b * m) >> 8) + tc.b;
                    dst[di] = new Color32((byte)(r > 255 ? 255 : r), (byte)(g > 255 ? 255 : g), (byte)(b > 255 ? 255 : b), 255);
                }
            }
        }

        // ── 点の絵・色 ──

        private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

        private string IconNameFor(FreeMapSim sim, int i, out Color32 col)
        {
            var lay = sim.Layout; var t = lay.types[i];
            bool isStart = i == lay.start, isGoal = i == lay.goal;
            // 嵐の層の終点は、種別が分かるまでほかの未確認の点と同じ「?」で描く
            bool known = sim.Known[i] || isStart || (isGoal && !lay.storm);
            col = _lc.nodeInk;
            if (!known) return "unknown";

            // 通常ノード (エリート含む) は統一インク色。 ボス (出口) のみ暗い乾血色。
            string icon;
            if (isStart) icon = "start";
            else if (isGoal) { col = ColBoss; icon = "exit"; }
            else switch (t)
            {
                case TileType.Battle: icon = "battle"; break;
                case TileType.EliteBattle: icon = "elite"; break;
                case TileType.Event: icon = "event"; break;
                case TileType.Shop: icon = "shop"; break;
                case TileType.Rest: icon = "rest"; break;
                case TileType.Treasure: icon = "treasure"; break;
                case TileType.Boss: case TileType.Gate: col = ColBoss; icon = "exit"; break;
                case TileType.Outpost: icon = "start"; break;
                case TileType.SupplyDepot: icon = "depot"; break;
                default: icon = "done"; break;
            }
            if (sim.Done[i] && t != TileType.Shop && !isStart && !isGoal) col = _lc.nodeDone;
            return icon;
        }

        /// <summary>ボス (出口) の静かな暗紅脈動: グロー無しで刻印色のみ控えめに拍動する。</summary>
        private Color32 BossPulse()
        {
            const float Period = 1.6f;
            float ph = (_now % Period) / Period;
            float b1 = ph < 0.14f ? 1f - ph / 0.14f : 0f;
            float b2 = ph >= 0.24f && ph < 0.42f ? 0.65f * (1f - (ph - 0.24f) / 0.18f) : 0f;
            float beat = Mathf.Max(b1, b2);
            return Mix(ColBoss, ColBossHi, beat * 0.72f);
        }

        /// <summary>点の絵の半分の大きさ + 1 dot (道は、 絵の外側 1 dot より内側には引かない)。</summary>
        private int NodeMargin(FreeMapSim sim, int i)
        {
            var rows = IconRows(IconNameFor(sim, i, out _));
            if (rows == null || rows.Length == 0) return 9;
            return Mathf.CeilToInt(Mathf.Max(rows.Length, rows[0].Length) / 2f) + 1;
        }

        private static int RoadSeed(int a, int b) => (Mathf.Min(a, b) * 73 + Mathf.Max(a, b) * 31) & 1023;

        private void Plot(FreeMapSim sim)
        {
            var lay = sim.Layout;
            Background();

            // 1. 手描き山脈 & 環境インク記号 (世界座標)
            for (int mi = 0; mi < lay.mountains.Count; mi++)
            {
                var m = lay.mountains[mi];
                DrawInkMountain(Sp(m.x, m.y), (float)m.a * _ls, (float)m.b * _ls, mi * 17 + _lc.seed);
            }
            DrawMapDoodles(sim);

            // 2. 嵐の侵食 (暗いインクの霞 + 燻り火の粉の境界)
            StormRingFx(sim);

            // 3. 縄張り領域 (斜線ハッチング + 赤黒い染み + 有機的境界線)
            bool showTerr = sim.HasFoe && sim.FoeAlive;
            if (showTerr) DrawTerritoryZone(sim);

            // ホバー状態の事前判定
            bool hasHover = _hover >= 0 && _hover != sim.Me && _hover < lay.Count && !sim.IsSunk(_hover);
            bool hoverCanStep = hasHover && sim.CanMoveTo(_hover);
            bool hoverCanRelay = hasHover && !hoverCanStep && GameLoop.GameManager.SupplyLineUnlocked && sim.CanRelayTo(_hover);
            bool hoverReachable = hoverCanStep || hoverCanRelay;
            bool hasHoverEdge = false;
            Vector2 hoverA2 = default, hoverB2 = default;
            int hoverEdgeSeed = 0;

            // 4. 航路: 全層統一の 1 dot S字インク点線 (ホバー中の移動先エッジだけ後で光で直接上書き)
            foreach (var (a, b) in sim.Roads())
            {
                if (sim.IsSunk(a) || sim.IsSunk(b)) continue;
                var A = Sp(lay.pos[a]); var B = Sp(lay.pos[b]);
                float L = Vector2.Distance(A, B); int ma = NodeMargin(sim, a), mb = NodeMargin(sim, b);
                if (L <= ma + mb) continue;
                Vector2 u = (B - A) / L, A2 = A + u * ma, B2 = B - u * mb;
                int rseed = RoadSeed(a, b);
                bool isHoverEdge = hoverCanStep && ((a == sim.Me && b == _hover) || (b == sim.Me && a == _hover));
                if (isHoverEdge)
                {
                    hasHoverEdge = true;
                    hoverA2 = a == sim.Me ? A2 : B2;
                    hoverB2 = a == sim.Me ? B2 : A2;
                    hoverEdgeSeed = rseed;
                    continue;
                }
                bool isTerrRoad = showTerr && sim.InTerritory(a) && sim.InTerritory(b);
                bool isStepRoad = (a == sim.Me && sim.CanMoveTo(b)) || (b == sim.Me && sim.CanMoveTo(a));
                if (isStepRoad)
                {
                    // B-4: 現在地から 1 歩で行ける隣接道は非ホバー時も明るく強調し、進める先を一目で判別できるようにする
                    Color32 stepCol = Mix(isTerrRoad ? ColRoadTerr : _lc.road, ColLanternCore, 0.56f);
                    InkTrail(A2, B2, stepCol, rseed, 2.2f, 0.96f);
                }
                else
                {
                    InkTrail(A2, B2, isTerrRoad ? ColRoadTerr : _lc.road, rseed, 2.2f, isTerrRoad ? 0.92f : 0.80f);
                }
            }

            // 5. 点 (黒丸・黒フチ・影なしの完全フラット刻印)
            for (int i = 0; i < lay.Count; i++)
            {
                if (sim.IsSunk(i)) continue;
                var q = Sp(lay.pos[i]);

                // 到達可能なホバー先ノードは、後段で光の上書き発光を行う
                if (hoverReachable && i == _hover) continue;

                // 現在地ノード: 旅人コマの足元に控えめな野営点線輪を敷く
                if (i == sim.Me && Vector2.Distance(q, _me) < 5f)
                {
                    for (int k = 0; k < 20; k += 2)
                    {
                        float a = k / 20f * Mathf.PI * 2f;
                        PutA(Mathf.RoundToInt(q.x + Mathf.Cos(a) * 9f), Mathf.RoundToInt(q.y + Mathf.Sin(a) * 5.2f + 4f), _lc.inkDark, 0.45f);
                    }
                    // 店・補給拠点などに立っている時は薄く印を残す
                    string curName = IconNameFor(sim, i, out var curCol);
                    if (curName != "start") FlatGlyph(IconRows(curName), q.x, q.y, curCol, 0.28f);
                    continue;
                }

                string icName = IconNameFor(sim, i, out var col);
                var ic = IconRows(icName);
                bool canStep = sim.CanMoveTo(i);
                if (icName == "exit" && !sim.Done[i])
                {
                    col = BossPulse();
                    if (sim.InStorm(i)) col = Mix(col, _lc.bg, 0.42f);
                    if (canStep)
                    {
                        int qx0 = Mathf.RoundToInt(q.x), qy0 = Mathf.RoundToInt(q.y);
                        for (int k = 0; k < 16; k += 2)
                        {
                            float ang = k / 16f * Mathf.PI * 2f;
                            PutA(qx0 + Mathf.RoundToInt(Mathf.Cos(ang) * 10f), qy0 + Mathf.RoundToInt(Mathf.Sin(ang) * 10f), ColLanternCore, 0.70f);
                        }
                    }
                    FlatGlyph(ic, q.x, q.y, col, 0.94f);
                    continue;
                }

                // 足元の極小インク目印 (地形へ馴染ませる)
                int qx = Mathf.RoundToInt(q.x), qy = Mathf.RoundToInt(q.y);
                if (H2d(qx - 8, qy, i + 7) > 0.28f) PutA(qx - 8, qy + 8, _lc.inkDark, 0.55f);
                if (H2d(qx - 6, qy, i + 7) > 0.28f) PutA(qx - 6, qy + 8, _lc.inkDark, 0.55f);
                if (H2d(qx + 6, qy, i + 7) > 0.28f) PutA(qx + 6, qy + 8, _lc.inkDark, 0.55f);
                if (H2d(qx + 8, qy, i + 7) > 0.28f) PutA(qx + 8, qy + 8, _lc.inkDark, 0.55f);

                if (showTerr && sim.InTerritory(i))
                    col = Same(col, _lc.nodeDone) ? Mix(ColTerrInk, _lc.bg, 0.45f) : ColTerrInk;
                if (sim.InStorm(i))
                    col = Mix(col, _lc.bg, 0.42f);

                if (canStep)
                {
                    // B-4: 1 歩到達可能ノードに控えめな暖色点線リングを添え、ホバーせずとも進める先が分かるようにする
                    for (int k = 0; k < 16; k += 2)
                    {
                        float ang = k / 16f * Mathf.PI * 2f;
                        PutA(qx + Mathf.RoundToInt(Mathf.Cos(ang) * 9.5f), qy + Mathf.RoundToInt(Mathf.Sin(ang) * 9.5f), ColLanternCore, 0.62f);
                    }
                    col = Mix(col, ColLanternCore, 0.22f);
                }

                FlatGlyph(ic, q.x, q.y, col, canStep ? 0.98f : 0.92f);
            }

            // 6. ホバー先の光の演出 (元の点線＆ノード刻印を直接発光上書き + 上昇 1px パーティクル)
            float sparkTime = StormStatic ? 0.35f : _now;
            if (hasHoverEdge)
                DrawLuminousTrail(hoverA2, hoverB2, hoverEdgeSeed, 2.2f, sparkTime);

            if (hasHover)
            {
                var q = Sp(lay.pos[_hover]);
                if (hoverReachable)
                {
                    var hic = IconRows(IconNameFor(sim, _hover, out _));
                    LitGlyph(hic, q.x, q.y);
                    DrawRisingNodeSparks(q.x, q.y, _hover * 37 + _lc.seed, sparkTime);
                }
                else
                {
                    // 到達不可ノードを調べている時は控えめな 2 dot 角目印のみ
                    int qx = Mathf.RoundToInt(q.x), qy = Mathf.RoundToInt(q.y);
                    PutA(qx - 10, qy - 10, _lc.dim, 0.70f); PutA(qx - 9, qy - 10, _lc.dim, 0.70f); PutA(qx - 10, qy - 9, _lc.dim, 0.70f);
                    PutA(qx + 10, qy - 10, _lc.dim, 0.70f); PutA(qx + 9, qy - 10, _lc.dim, 0.70f); PutA(qx + 10, qy - 9, _lc.dim, 0.70f);
                    PutA(qx - 10, qy + 10, _lc.dim, 0.70f); PutA(qx - 9, qy + 10, _lc.dim, 0.70f); PutA(qx - 10, qy + 9, _lc.dim, 0.70f);
                    PutA(qx + 10, qy + 10, _lc.dim, 0.70f); PutA(qx + 9, qy + 10, _lc.dim, 0.70f); PutA(qx + 10, qy + 9, _lc.dim, 0.70f);
                }

                // 嵐の HP 減少 / 不安定化の見積もり
                int stormHp = hoverReachable ? sim.StormHpFor(_hover) : 0;
                float ly = q.y + 8 * Pxs;
                if (stormHp > 0) { Text("HP-" + stormHp, q.x, ly, ColStormEmber); ly += Game2DJpFont.LineH; }
                if (hoverReachable && sim.InstabilityMode)
                {
                    string est = InstabilityEstimate(sim, _hover, out string cross);
                    if (est != null) { Text(est, q.x, ly, ColWarn); ly += Game2DJpFont.LineH; }
                    if (cross != null) Text(cross, q.x, ly, StormHot);
                }
            }

            // 7. 縄張りの宝・囮罠・前哨の旗・追跡者・使い魔
            bool blink = Mathf.FloorToInt(_now / 0.4f) % 2 == 0;
            if (sim.TreasureAvailable && !sim.IsSunk(sim.TreasureNode))
            {
                var q = Sp(lay.pos[sim.TreasureNode]);
                var tr = IconRows("cache");      // 絵 (Icons/Map/cache.png) が無ければ字
                if (tr != null) Glyph(tr, q.x, q.y - 16, ColWarn); else Text("宝", q.x, q.y - 6 * Pxs, ColWarn);
            }

            foreach (var lure in sim.Lures)
            {
                var q = Sp(lay.pos[lure.node]);
                if (blink || lure.turnsLeft > 2) Glyph(IconRows("lure"), q.x, q.y, blink ? ColLanternCore : _lc.mid, Pxs);
            }

            if (sim.Beacon >= 0 && sim.Beacon < lay.Count)
            {
                var q = Sp(lay.pos[sim.Beacon]); float br = sim.Perks.beaconRange * _hopUnit * _ls;
                Ellipse(q, br, br, 0, _lc.mid, new[] { 1, 3 });
                var fl = IconRows("flag");      // 絵 (Icons/Map/flag.png) が無ければ字
                if (fl != null) Glyph(fl, q.x, q.y - 16, _lc.hi); else Text("旗", q.x, q.y - 6 * Pxs, _lc.hi);
            }

            if (sim.HasFoe && sim.FoeAlive && sim.FoeVisible)
            {
                var q = Sp(lay.pos[sim.FoeNode]);
                FlatGlyph(IconRows("foe"), q.x, q.y, ColBossHi, 0.96f);
                string st = sim.FoeFreezeTurns > 0 ? "停止" : sim.FoeMode == FoeMode.Chase ? "追跡" : "巡回";
                Text(st, q.x, q.y - 6 * Pxs, ColBossHi);
            }

            foreach (var f in sim.VisibleFamiliars())
            {
                var q = Sp(lay.pos[f.pos]);
                var fm = IconRows("familiar");      // 絵 (Icons/Map/familiar.png) が無ければ四角
                if (fm != null) Glyph(fm, q.x, q.y, ColBossHi); else Rect(Mathf.FloorToInt(q.x) - (Pxs - 1), Mathf.FloorToInt(q.y) - (Pxs - 1), 2 * Pxs - 1, 2 * Pxs - 1, ColBossHi);
            }

            // 8. Ultra の次の手 (デバッグ・Ctrl+Shift+U)。 踏む点に輪と札、 測量・囮罠は自分の点に札
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if ((Application.isEditor || Debug.isDebugBuild) && GameLoop.GameHooks.AdviceOn && GameLoop.GameHooks.AdviseChoice != null)
            {
                int adv = GameLoop.GameHooks.AdviseChoice(GameLoop.GameHooks.AdviceNav, null);
                if (adv != GameLoop.GameHooks.NoAdvice)
                {
                    int node = adv >= 1000 ? adv - 1000 : adv >= 0 ? adv : sim.Me;
                    string tag = adv >= 1000 ? "ULTRA: 跳ぶ" : adv >= 0 ? "ULTRA" : adv == -1 ? "ULTRA: 測量" : adv == -3 ? "ULTRA: 回復薬" : "ULTRA: 囮罠";
                    if (node >= 0 && node < lay.Count)
                    {
                        var q = Sp(lay.pos[node]); var ink = new Color32(0x58, 0xe0, 0xf0, 255);
                        BlockRing(q.x, q.y, 9f, 9f, ink);
                        int tw = Game2DJpFont.Width(tag), th = Game2DJpFont.Cell;
                        int bx = Mathf.Clamp(Mathf.RoundToInt(q.x - tw / 2f) - 2, 10, W - tw - 14), by = Mathf.RoundToInt(q.y) + 12;
                        Rect(bx, by, tw + 4, th + 3, new Color32(0x06, 0x1c, 0x24, 255)); JpText(tag, bx + 2, by + 1, ink);
                    }
                }
            }
#endif
        }

        /// <summary>天候・測量・旅人コマのさらに手前に描く古地図オーバーレイ (ホバー戦闘名ラベル・コンパスローズ・出口/縮尺・宝の知らせ)。</summary>
        private void DrawChartOverlay(FreeMapSim sim)
        {
            var lay = sim.Layout;
            // 戦闘名ツールチップ (ホバー時・1px 古地図縁 + 1px 落影)
            if (_hover >= 0 && _hover < lay.Count && !sim.IsSunk(_hover))
            {
                string title = EncounterTitleAt(sim, _hover);
                if (!string.IsNullOrEmpty(title))
                {
                    var q = Sp(lay.pos[_hover]);
                    int tw = Game2DJpFont.Width(title), th = Game2DJpFont.Cell;
                    int bw = tw + 8, bh = th + 5;
                    int bx = Mathf.Clamp(Mathf.RoundToInt(q.x - bw / 2f), 10, W - bw - 10);
                    int by = Mathf.RoundToInt(q.y) - 12 - bh;
                    if (by < 10) by = Mathf.RoundToInt(q.y) + 12;
                    Rect(bx + 1, by + bh, bw, 1, _lc.inkDark);
                    Rect(bx + bw, by + 1, 1, bh, _lc.inkDark);
                    Rect(bx, by, bw, bh, _lc.bg);
                    BoxOutline(bx, by, bw, bh, Mix(_lc.border, _lc.hi, 0.35f));
                    JpText(title, bx + 4, by + 2, _lc.hi);
                }
            }

            Readout(sim);
        }

        /// <summary>その点の戦闘名。 種別が見えていない・戦闘名が未開示・名前の無い戦闘なら null (敵の名前には落とさない)。</summary>
        private static string EncounterTitleAt(FreeMapSim sim, int i)
        {
            if (sim == null || i < 0 || i >= sim.Known.Length || !sim.Known[i]) return null;
            var node = MapSystem.MapManager.Instance?.CurrentMap?.GetNodeByIndex(i);
            if (node == null || !node.encounterRevealed) return null;
            var preset = GameLoop.EncounterPresets.Get(node.encounterId);
            if (preset != null && !string.IsNullOrEmpty(preset.title)) return preset.title;
            return GameLoop.EncounterPresets.SoloTitle(node.encounterEnemyA);
        }

        /// <summary>自キャラ: 旅人コマ (PNG アセット描画・グロー無し)。 天候・測量の演出よりも手前 (最前面) に描く。</summary>
        private void DrawSelf()
        {
            float cx = _me.x, cy = _me.y;
            Disc(cx, cy + 5f, 5.2f, _lc.inkDark, 0.55f);
            var pawn = MapSprite(_lc.redCloak ? "pawn_crimson" : "pawn");
            if (pawn != null) BlitSprite(pawn, Mathf.FloorToInt(cx) - (pawn.w >> 1), Mathf.FloorToInt(cy) - pawn.h + 6);
        }

        /// <summary>(i, frame) で決まる 0..1 の値 (嵐の輪のうごめき・Game2DMapView.Storm が使う)。</summary>
        private static float Rnd01(int i, int frame)
        {
            unchecked
            {
                int v = i * 374761393 + frame * 668265263;
                v = (v ^ (int)((uint)v >> 13)) * 1274126177;
                return ((uint)(v ^ (int)((uint)v >> 16))) / 4294967296f;
            }
        }

        // ── 読み出し (宝の知らせのみ・出口の方角コンパスは Game2DNavExtras 右下ポケットコンパスへ独立移設) ──
        private const int TreasureNoteX = 64, TreasureNoteTop = 50;

        private void Readout(FreeMapSim sim)
        {
            if (sim.TreasureTaken)
            {
                string note = GameLoop.GameManager.Instance?.TerritoryTreasureNote;
                if (!string.IsNullOrEmpty(note))
                {
                    int tw = Game2DJpFont.Width(note), th = Game2DJpFont.Cell;
                    int bx = TreasureNoteX - 3, by = TreasureNoteTop - 2, bw = tw + 8, bh = th + 5;
                    Rect(bx + 1, by + bh, bw, 1, _lc.inkDark);
                    Rect(bx + bw, by + 1, 1, bh, _lc.inkDark);
                    Rect(bx, by, bw, bh, _lc.bg);
                    BoxOutline(bx, by, bw, bh, Mix(_lc.border, ColWarn, 0.45f));
                    Text(note, bx + 4, by + 2 + th / 2f, ColWarn, Align.Left);
                }
            }
        }

        /// <summary>嵐の帯の文。</summary>
        internal static string StormLabel(FreeMapSim sim)
        {
            int ph = sim.StormPhase, n = sim.StormTurnsToNext;
            string kind = sim.Weather == WeatherKind.None ? "" : " " + Storm.KindName(sim.Weather);
            if (ph == 0 && sim.InstabilityMode) return "不安定 " + sim.Instability + "/" + FreeMapParams.InstabilityPhase1AtOf(sim.Floor) + kind;
            if (ph == 0) return "嵐まで " + n + kind;
            return ph >= 4 ? "嵐 フェーズ " + ph + kind : "嵐 フェーズ " + ph + "・次まで " + n + kind;
        }
    }
}
