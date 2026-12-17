using System;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// ボス登場タイトル (<see cref="Game2DBattleFx"/>) の各ボス固有テクスチャ・マスク削り・1×1 装飾モチーフの事前焼き込み。
    /// <para><see cref="StartBossTitleIntro"/> 内で戦闘あたり 1 回だけ実行し、毎フレームは事前計算済み色配列と疎ドット配列のみを走査する。</para>
    /// </summary>
    public partial class Game2DBattleFx
    {
        private struct BtDot
        {
            public short x, y;
            public byte r, g, b, a, add;
        }

        private uint[] _btCol;
        private uint _btRimPk;
        private bool _btDropShadow1;
        private BtDot[] _btBackDots;
        private int _btBackCount;
        private BtDot[] _btFrontDots;
        private int _btFrontCount;
        private int[] _btStamp;
        private int _btStampId;
        private int[] _btSpanStart;
        private int[] _btSpanEnd;
        private int _btSpanCount;

        private static readonly string[] BtFeatherArt =
        {
            "........##.",
            "......####.",
            ".....#####.",
            "...######..",
            "..######...",
            ".#####.....",
            "###........",
        };

        private void ClearBossTitleStyle()
        {
            _btBackCount = 0;
            _btFrontCount = 0;
            _btDropShadow1 = false;
        }

        private void NextBtStamp()
        {
            if (_btStamp == null || _btStamp.Length < W * H) _btStamp = new int[W * H];
            _btStampId++;
            if (_btStampId == int.MaxValue)
            {
                Array.Clear(_btStamp, 0, _btStamp.Length);
                _btStampId = 1;
            }
        }

        private static void PushBtDot(ref BtDot[] arr, ref int count, int x, int y,
            byte r, byte g, byte b, float alpha, bool add)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
            if (alpha <= 0.002f) return;
            byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
            if (a == 0) return;
            if (arr == null) arr = new BtDot[512];
            else if (count >= arr.Length) Array.Resize(ref arr, arr.Length * 2);
            arr[count++] = new BtDot { x = (short)x, y = (short)y, r = r, g = g, b = b, a = a, add = add ? (byte)1 : (byte)0 };
        }

        private void AddBack(int x, int y, byte r, byte g, byte b, float a = 1f, bool add = false)
            => PushBtDot(ref _btBackDots, ref _btBackCount, x, y, r, g, b, a, add);

        private void AddBackDedup(int x, int y, byte r, byte g, byte b, float a = 1f, bool add = false)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
            int idx = y * W + x;
            if (_btStamp[idx] == _btStampId) return;
            _btStamp[idx] = _btStampId;
            PushBtDot(ref _btBackDots, ref _btBackCount, x, y, r, g, b, a, add);
        }

        private void AddFront(int x, int y, byte r, byte g, byte b, float a = 1f, bool add = false)
            => PushBtDot(ref _btFrontDots, ref _btFrontCount, x, y, r, g, b, a, add);

        private void DrawBtDots(BtDot[] arr, int count, int dy, float fade)
        {
            if (arr == null || count <= 0 || fade <= 0.005f) return;
            const float Inv255 = 1f / 255f;
            float scale = fade * Inv255;
            for (int i = 0; i < count; i++)
            {
                var d = arr[i];
                int py = d.y + dy;
                if ((uint)py < (uint)H)
                    _c.PutRgb(d.x, py, d.r, d.g, d.b, d.a * scale, d.add != 0);
            }
        }

        private void DrawBackLine(float x0, float y0, float x1, float y1,
            byte r, byte g, byte b, float a, bool add)
        {
            NextBtStamp();
            int steps = Mathf.Max(Mathf.CeilToInt(Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0))), 1);
            float inv = 1f / steps;
            for (int s = 0; s <= steps; s++)
            {
                float t = s * inv;
                AddBackDedup(Mathf.RoundToInt(x0 + (x1 - x0) * t), Mathf.RoundToInt(y0 + (y1 - y0) * t), r, g, b, a, add);
            }
        }

        private void DrawBackArc(float cx, float cy, float rad, float deg0, float deg1,
            byte r, byte g, byte b, float a, bool add, float dashDeg = 0f, int dashMod = 0)
        {
            NextBtStamp();
            int steps = Mathf.Max(24, (int)(Mathf.Abs(deg1 - deg0) / 360f * 2f * Mathf.PI * rad * 2.2f));
            float inv = 1f / steps;
            for (int i = 0; i <= steps; i++)
            {
                float deg = deg0 + (deg1 - deg0) * (i * inv);
                if (dashDeg > 0f && (((int)Mathf.Floor(deg / dashDeg)) % dashMod + dashMod) % dashMod != 0)
                    continue;
                float rr = deg * Mathf.Deg2Rad;
                AddBackDedup(Mathf.RoundToInt(cx + Mathf.Cos(rr) * rad), Mathf.RoundToInt(cy + Mathf.Sin(rr) * rad), r, g, b, a, add);
            }
        }

        private void DrawBackDiamond(float cx, float cy, int r, byte cr, byte cg, byte cb, float a, bool add, bool hollow)
        {
            int icx = Mathf.RoundToInt(cx), icy = Mathf.RoundToInt(cy);
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (hollow ? md == r : md <= r)
                        AddBack(icx + dx, icy + dy, cr, cg, cb, a, add);
                }
        }

        private void DrawFrontStar(int cx, int cy, int armX, int armY,
            byte r, byte g, byte b, float aMul = 1f, byte coreR = 255, byte coreG = 255, byte coreB = 255)
        {
            AddFront(cx, cy, coreR, coreG, coreB, Mathf.Min(1f, aMul), false);
            for (int d = 1; d <= armX; d++)
            {
                float a = Mathf.Pow(1f - d / (armX + 1.2f), 1.2f) * aMul;
                AddFront(cx - d, cy, r, g, b, a, true);
                AddFront(cx + d, cy, r, g, b, a, true);
            }
            for (int d = 1; d <= armY; d++)
            {
                float a = Mathf.Pow(1f - d / (armY + 1.2f), 1.2f) * aMul;
                AddFront(cx, cy - d, r, g, b, a, true);
                AddFront(cx, cy + d, r, g, b, a, true);
            }
        }

        private static float[] BakeSmoothNoise(int w, int h, int cellSz, int seed)
        {
            int gw = w / cellSz + 3;
            int gh = h / cellSz + 3;
            var grid = new float[gw * gh];
            for (int gy = 0; gy < gh; gy++)
                for (int gx = 0; gx < gw; gx++)
                    grid[gy * gw + gx] = BtHash01(gx, gy, seed);

            var outN = new float[w * h];
            float sx = (gw - 1) / (float)Mathf.Max(1, w - 1);
            float sy = (gh - 1) / (float)Mathf.Max(1, h - 1);
            for (int y = 0; y < h; y++)
            {
                float fy = y * sy;
                int y0 = Mathf.Min((int)fy, gh - 2);
                float ty = fy - y0;
                int gRow0 = y0 * gw, gRow1 = (y0 + 1) * gw, row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float fx = x * sx;
                    int x0 = Mathf.Min((int)fx, gw - 2);
                    float tx = fx - x0;
                    float a = grid[gRow0 + x0] + (grid[gRow0 + x0 + 1] - grid[gRow0 + x0]) * tx;
                    float b = grid[gRow1 + x0] + (grid[gRow1 + x0 + 1] - grid[gRow1 + x0]) * tx;
                    outN[row + x] = a + (b - a) * ty;
                }
            }
            return outN;
        }

        private void BakeCrackIntoCol(int w, int h, int sx, int sy, int len, int seed,
            uint dkPk, uint hiPk, float dxBias, float dyBias)
        {
            float fx = sx, fy = sy;
            for (int i = 0; i < len; i++)
            {
                int ix = Mathf.RoundToInt(fx), iy = Mathf.RoundToInt(fy);
                if ((uint)ix < (uint)w && (uint)iy < (uint)h)
                {
                    int idx = iy * w + ix;
                    if (_btMask[idx])
                    {
                        _btCol[idx] = dkPk;
                        if (ix + 1 < w && iy + 1 < h)
                        {
                            int hiIdx = (iy + 1) * w + ix + 1;
                            if (_btMask[hiIdx]) _btCol[hiIdx] = hiPk;
                        }
                    }
                }
                fx += dxBias + (BtHash01(i, 1, seed) - 0.5f) * 1.7f;
                fy += dyBias + (BtHash01(i, 2, seed) - 0.5f) * 0.9f;
            }
        }

        private bool MaskAt(int x, int y, int w, int h)
            => (uint)x < (uint)w && (uint)y < (uint)h && _btMask[y * w + x];

        private bool ColHasMask(int x, int w, int h, out int maxY)
        {
            maxY = -1;
            if ((uint)x >= (uint)w) return false;
            for (int y = h - 1; y >= 0; y--)
                if (_btMask[y * w + x]) { maxY = y; return true; }
            return false;
        }

        /// <summary>シルエットの欠け・腐食穴の削り (<see cref="PrepareBossTitleFields"/> の前に呼ぶ)。</summary>
        private void CarveBossTitleMask(BossTitleKind kind)
        {
            int w = _btW, h = _btH;
            if (kind == BossTitleKind.TreasureGoblin)
            {
                // 古金貨の摩耗した縁欠け (1〜2px × 18 箇所)
                for (int i = 0; i < 18; i++)
                {
                    int px = (int)(BtHash01(i, 11, 101) * Mathf.Max(1, w - 2));
                    bool top = (i & 1) == 0;
                    int py = -1;
                    if (top)
                    {
                        for (int y = 0; y < h; y++) if (_btMask[y * w + px]) { py = y; break; }
                    }
                    else
                    {
                        for (int y = h - 1; y >= 0; y--) if (_btMask[y * w + px]) { py = y; break; }
                    }
                    if (py < 0) continue;
                    for (int dy = -1; dy <= 0; dy++)
                        for (int dx = 0; dx <= 1; dx++)
                        {
                            int ny = py + dy, nx = px + dx;
                            if ((uint)nx < (uint)w && (uint)ny < (uint)h) _btMask[ny * w + nx] = false;
                        }
                }
            }
            else if (kind == BossTitleKind.GoblinKing)
            {
                // 斧による V 字刃こぼれ 6 箇所 (王冠なし)
                int[] nxs = { 14, 52, 108, 168, 218, 254 };
                int[] nys = { 0, h - 1, 0, h - 1, 0, h - 1 };
                int[] dirs = { 1, -1, 1, -1, 1, -1 };
                int[] depths = { 5, 4, 4, 5, 5, 4 };
                for (int i = 0; i < nxs.Length; i++)
                {
                    int nxc = nxs[i], nyc = nys[i], dir = dirs[i], dep = depths[i];
                    for (int d = 0; d < dep; d++)
                    {
                        int half = (dep - d) / 2;
                        int py = nyc + dir * d;
                        if ((uint)py >= (uint)h) continue;
                        int x0 = Mathf.Max(0, nxc - half), x1 = Mathf.Min(w, nxc + half + 1);
                        for (int x = x0; x < x1; x++) _btMask[py * w + x] = false;
                    }
                }
            }
            else if (kind == BossTitleKind.MarshLord)
            {
                // 酸腐食による丸穴 11 箇所＋不規則に溶けた下端
                int[] pxs = { 18, 44, 72, 104, 138, 166, 198, 222, 32, 124, 186 };
                int[] pys = { 14, 48, 22, 52, 18, 44, 28, 50, 36, 38, 56 };
                int[] prs = { 3, 4, 3, 4, 3, 3, 4, 3, 2, 2, 3 };
                for (int i = 0; i < pxs.Length; i++)
                {
                    int cx = pxs[i], cy = pys[i], r = prs[i], r2 = r * r;
                    for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(h - 1, cy + r); y++)
                        for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(w - 1, cx + r); x++)
                            if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r2)
                                _btMask[y * w + x] = false;
                }
                for (int x = 0; x < w; x++)
                {
                    int wob = Mathf.RoundToInt(Mathf.Sin(x * 0.14f) * 2.5f + Mathf.Sin(x * 0.31f) * 1.5f);
                    if (wob <= 0) continue;
                    int yStart = Mathf.Max(0, h - wob);
                    for (int y = yStart; y < h; y++) _btMask[y * w + x] = false;
                }
            }
        }

        /// <summary>確定デザイン 8 種それぞれの文字内色配列 (<see cref="_btCol"/>) と前後装飾を事前焼き込みする。</summary>
        private void BakeBossTitleStyle(BossTitleKind kind)
        {
            ClearBossTitleStyle();
            int w = _btW, h = _btH, n = w * h;
            if (_btCol == null || _btCol.Length < n) _btCol = new uint[n];

            switch (kind)
            {
                case BossTitleKind.TreasureGoblin: BakeStyleTreasure(w, h); break;
                case BossTitleKind.GoblinKing:     BakeStyleGoblinKing(w, h); break;
                case BossTitleKind.MarshLord:      BakeStyleMarsh(w, h); break;
                case BossTitleKind.MirrorTwins:    BakeStyleMirror(w, h); break;
                case BossTitleKind.Judge:          BakeStyleJudge(w, h); break;
                case BossTitleKind.Chevalier:      BakeStyleChevalier(w, h); break;
                case BossTitleKind.AshKing:        BakeStyleAsh(w, h); break;
                case BossTitleKind.Vesca:          BakeStyleVesca(w, h); break;
                default:
                    _btRimPk = BattleCanvas.Pack(8, 7, 11);
                    uint fg = BattleCanvas.Pack(_btFgR, _btFgG, _btFgB);
                    for (int i = 0; i < n; i++) _btCol[i] = fg;
                    break;
            }
        }

        private void BakeStyleTreasure(int w, int h)
        {
            _btRimPk = BattleCanvas.Pack(24, 16, 10);
            uint cBase = BattleCanvas.Pack(208, 166, 98);
            uint cPat1 = BattleCanvas.Pack(154, 114, 62);
            uint cPat2 = BattleCanvas.Pack(112, 78, 44);
            uint cHi = BattleCanvas.Pack(236, 202, 128);
            uint cBevLo = BattleCanvas.Pack(98, 66, 36);
            uint cBevHi = BattleCanvas.Pack(252, 232, 164);
            uint cMill = BattleCanvas.Pack(168, 126, 68);
            var ns = BakeSmoothNoise(w, h, 7, 12);
            float invH = 1f / Mathf.Max(1, h - 1);

            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float nv = ns[row + x];
                    uint col = cBase;
                    if (nv < 0.16f) col = cPat2;
                    else if (nv < 0.34f) col = cPat1;
                    else if (nv > 0.66f && ny < 0.65f) col = cHi;

                    bool t1 = !MaskAt(x, y - 1, w, h);
                    bool l1 = !MaskAt(x - 1, y, w, h);
                    bool b2 = !MaskAt(x, y + 2, w, h);
                    bool r2 = !MaskAt(x + 2, y, w, h);
                    if (r2 || b2) col = cBevLo;
                    if (t1 || l1) col = cBevHi;
                    if ((x & 3) == 0 && (y & 3) == 0 && MaskAt(x - 2, y, w, h) && MaskAt(x + 2, y, w, h)
                        && MaskAt(x, y - 2, w, h) && MaskAt(x, y + 2, w, h))
                        col = cMill;
                    _btCol[row + x] = col;
                }
            }

            // 文字下に散らばる平置き硬貨 (3×2)
            for (int i = 0; i < 26; i++)
            {
                int cx = -6 + (int)(BtHash01(i, 3, 19) * (w + 12));
                int cy = h + 2 + (int)(BtHash01(i, 4, 19) * 8);
                if (ColHasMask(cx, w, h, out _))
                {
                    int gx = _btX0 + cx, gy = _btY0 + cy;
                    AddFront(gx - 1, gy, 24, 16, 10);
                    AddFront(gx + 2, gy, 24, 16, 10);
                    AddFront(gx, gy + 1, 98, 66, 36);
                    AddFront(gx + 1, gy + 1, 98, 66, 36);
                    AddFront(gx, gy, 248, 224, 144);
                    AddFront(gx + 1, gy, 208, 166, 98);
                }
            }
            int[] sxs = { 28, 118, 206, 294, 362 };
            int[] sys = { 8, 4, 12, 6, 10 };
            int[] sarms = { 4, 3, 4, 3, 4 };
            for (int i = 0; i < sxs.Length; i++)
                DrawFrontStar(_btX0 + sxs[i], _btY0 + sys[i], sarms[i], sarms[i], 255, 240, 172);
        }

        private void BakeStyleGoblinKing(int w, int h)
        {
            _btRimPk = BattleCanvas.Pack(9, 8, 7);
            uint cBase = BattleCanvas.Pack(156, 140, 114);
            uint cDk1 = BattleCanvas.Pack(118, 102, 82);
            uint cDk2 = BattleCanvas.Pack(82, 68, 54);
            uint cHi = BattleCanvas.Pack(202, 184, 146);
            uint cBevLo = BattleCanvas.Pack(53, 42, 39);
            uint cBevHi = BattleCanvas.Pack(224, 204, 160);
            var ns = BakeSmoothNoise(w, h, 6, 23);
            float invH = 1f / Mathf.Max(1, h - 1);

            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int byRow = ((y + _btY0) & 3) * 4;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float nv = ns[row + x];
                    float by = BattleCanvas.Bayer[byRow + ((x + _btX0) & 3)] / 16f;
                    uint col = cBase;
                    if (nv < 0.38f) col = cDk1;
                    if (ny > 0.62f && by < (ny - 0.58f) * 1.8f) col = cDk2;
                    if (nv > 0.72f && ny < 0.55f) col = cHi;
                    if (!MaskAt(x, y + 3, w, h) || !MaskAt(x + 2, y, w, h)) col = cBevLo;
                    if (!MaskAt(x, y - 1, w, h) || !MaskAt(x - 1, y, w, h)) col = cBevHi;
                    _btCol[row + x] = col;
                }
            }

            uint crDk = BattleCanvas.Pack(28, 22, 20);
            uint crHi = BattleCanvas.Pack(198, 180, 144);
            BakeCrackIntoCol(w, h, 22, 6, 16, 154, crDk, crHi, 0.7f, 0.7f);
            BakeCrackIntoCol(w, h, 96, 12, 18, 672, crDk, crHi, -0.6f, 0.7f);
            BakeCrackIntoCol(w, h, 176, 10, 20, 1232, crDk, crHi, 0.5f, 0.7f);
            BakeCrackIntoCol(w, h, 232, 16, 18, 1624, crDk, crHi, -0.7f, 0.7f);

            // 2×2 打ち鋲 (各字の角・中央で周囲 4×4 が埋まっている箇所のみ)
            uint rvHi = BattleCanvas.Pack(232, 208, 142);
            uint rvMid = BattleCanvas.Pack(156, 128, 72);
            uint rvDk = BattleCanvas.Pack(32, 24, 20);
            int[] rys = { 5, h / 2 - 2, h - 8 };
            for (int si = 0; si < _btSpanCount; si++)
            {
                int cs = _btSpanStart[si], ce = _btSpanEnd[si];
                for (int rxi = 0; rxi < 2; rxi++)
                {
                    int rx = rxi == 0 ? cs + 5 : ce - 11;
                    if (rx < 2 || rx >= w - 3) continue;
                    for (int ryi = 0; ryi < rys.Length; ryi++)
                    {
                        int ry = rys[ryi];
                        if (ry < 2 || ry >= h - 3) continue;
                        bool all = true;
                        for (int dy = -1; dy <= 2 && all; dy++)
                            for (int dx = -1; dx <= 2; dx++)
                                if (!_btMask[(ry + dy) * w + rx + dx]) { all = false; break; }
                        if (!all) continue;
                        _btCol[ry * w + rx] = rvHi;
                        _btCol[ry * w + rx + 1] = rvMid;
                        _btCol[(ry + 1) * w + rx] = rvMid;
                        _btCol[(ry + 1) * w + rx + 1] = rvDk;
                    }
                }
            }
        }

        private void BakeStyleMarsh(int w, int h)
        {
            _btRimPk = BattleCanvas.Pack(24, 10, 36);
            uint cBone = BattleCanvas.Pack(212, 218, 172);
            uint cBoneHi = BattleCanvas.Pack(238, 244, 206);
            uint cRot = BattleCanvas.Pack(118, 152, 72);
            uint cDeep = BattleCanvas.Pack(66, 98, 48);
            uint cAcid = BattleCanvas.Pack(172, 240, 68);
            var ns = BakeSmoothNoise(w, h, 9, 34);
            float invH = 1f / Mathf.Max(1, h - 1);

            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float rv = ny * 0.65f + ns[row + x] * 0.65f;
                    bool isRot = rv > 0.72f;
                    bool isDeep = rv > 0.90f;
                    uint col = (!MaskAt(x, y - 1, w, h) || !MaskAt(x - 1, y, w, h)) ? cBoneHi : cBone;
                    if (isDeep) col = cDeep;
                    else if (isRot) col = cRot;
                    if ((!MaskAt(x, y + 2, w, h) || !MaskAt(x + 1, y, w, h)) && (isRot || ny > 0.35f))
                        col = cAcid;
                    _btCol[row + x] = col;
                }
            }

            // 腐食穴 1px 外周の蛍光ライム縁
            int[] pxs = { 18, 44, 72, 104, 138, 166, 198, 222, 32, 124, 186 };
            int[] pys = { 14, 48, 22, 52, 18, 44, 28, 50, 36, 38, 56 };
            int[] prs = { 3, 4, 3, 4, 3, 3, 4, 3, 2, 2, 3 };
            for (int i = 0; i < pxs.Length; i++)
            {
                int cx = pxs[i], cy = pys[i], r = prs[i] + 1, r2 = r * r;
                for (int y = Mathf.Max(0, cy - r); y <= Mathf.Min(h - 1, cy + r); y++)
                    for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(w - 1, cx + r); x++)
                        if (_btMask[y * w + x] && (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r2)
                            _btCol[y * w + x] = cAcid;
            }

            // 膨らんだ毒滴 9 本
            int[] dxs = { 12, 29, 58, 82, 114, 148, 174, 204, 228 };
            int[] dlens = { 11, 17, 9, 20, 12, 16, 8, 19, 11 };
            int[] dbulbs = { 2, 3, 2, 3, 2, 3, 2, 3, 2 };
            for (int i = 0; i < dxs.Length; i++)
            {
                if (!ColHasMask(dxs[i], w, h, out int yb)) continue;
                int dlen = dlens[i], bulb = dbulbs[i];
                for (int d = 1; d <= dlen; d++)
                {
                    int py = _btY0 + yb + d;
                    if (py >= H - 1) break;
                    int hw = (d >= dlen - 2 && bulb >= 3) ? 1 : 0;
                    for (int ox = -hw - 1; ox <= hw + 1; ox++)
                    {
                        int px = _btX0 + dxs[i] + ox;
                        if (Mathf.Abs(ox) == hw + 1) AddFront(px, py, 24, 10, 36);
                        else if (d == dlen - 1 && ox == -hw) AddFront(px, py, 214, 255, 128);
                        else if (d > 2) AddFront(px, py, 156, 232, 62);
                        else AddFront(px, py, 96, 146, 56);
                    }
                }
                AddFront(_btX0 + dxs[i], _btY0 + yb + dlen + 1, 24, 10, 36);
            }

            // 浮遊する中空の毒泡 6 個
            int[] bxs = { -14, 66, 154, 248, 102, 214 };
            int[] bys = { 18, -10, -12, 24, h + 12, h + 22 };
            int[] brs = { 3, 2, 3, 4, 2, 3 };
            for (int i = 0; i < bxs.Length; i++)
            {
                int bx = _btX0 + bxs[i], by = _btY0 + bys[i], br = brs[i];
                float rIn = (br - 0.8f) * (br - 0.8f);
                float rOut = (br + 0.4f) * (br + 0.4f);
                for (int dy = -br; dy <= br; dy++)
                    for (int dx = -br; dx <= br; dx++)
                    {
                        int d2 = dx * dx + dy * dy;
                        if (d2 >= rIn && d2 <= rOut) AddFront(bx + dx, by + dy, 158, 224, 72);
                        else if (d2 < rIn) AddFront(bx + dx, by + dy, 34, 16, 48, 0.7f);
                    }
                AddFront(bx - br / 2, by - br / 2, 232, 255, 178);
            }
        }

        private void BakeStyleMirror(int w, int h)
        {
            _btRimPk = BattleCanvas.Pack(10, 12, 24);
            uint cBase = BattleCanvas.Pack(204, 218, 240);
            uint cMid = BattleCanvas.Pack(156, 174, 206);
            uint cLow = BattleCanvas.Pack(132, 150, 186);
            uint cSh1 = BattleCanvas.Pack(242, 248, 255);
            uint cSh2 = BattleCanvas.Pack(232, 242, 255);
            uint cTop = BattleCanvas.Pack(255, 255, 255);
            uint cBot = BattleCanvas.Pack(92, 108, 144);
            float invH = 1f / Mathf.Max(1, h - 1);
            float halfW = w * 0.5f;

            // 静謐な垂直対称軸 (背面)
            int ay0 = Mathf.Max(14, _btY0 - 24);
            int ay1 = Mathf.Min(H - 10, _btY0 + h * 2 + 20);
            for (int y = ay0; y < ay1; y++)
            {
                float fade = Mathf.Min(1f, Mathf.Min(y - ay0, ay1 - 1 - y) / 34f);
                AddBack(W / 2, y, 206, 224, 255, fade * 0.45f, true);
            }

            // ひび無し・完全対称の薄い斜め光沢帯
            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int byRow = ((y + _btY0) & 3) * 4;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float by = BattleCanvas.Bayer[byRow + ((x + _btX0) & 3)] / 16f;
                    uint col = cBase;
                    if (ny > 0.54f && by < (ny - 0.50f) * 1.4f) col = cMid;
                    if (ny > 0.82f) col = cLow;
                    float sym = Mathf.Abs(x - halfW) * 0.55f - y;
                    if (Mathf.Abs(sym - 18f) < 3.2f) col = cSh1;
                    else if (Mathf.Abs(sym - 24f) < 1.2f) col = cSh2;
                    if (!MaskAt(x, y - 1, w, h)) col = cTop;
                    else if (!MaskAt(x, y + 1, w, h)) col = cBot;
                    _btCol[row + x] = col;
                }
            }

            int ly = _btY0 + h + 4;
            DrawFrontStar(W / 2, ly, 4, 4, 224, 240, 255);
            DrawFrontStar(W / 2 - 76, _btY0 + 18, 2, 2, 228, 242, 255);
            DrawFrontStar(W / 2 + 76, _btY0 + 18, 2, 2, 228, 242, 255);
        }

        private void BakeStyleJudge(int w, int h)
        {
            // 5A: 厳格なフラット象牙＋中央の法廷光＋細い 1px 金象嵌＋後光＆天秤
            _btRimPk = BattleCanvas.Pack(14, 18, 30);
            int cx = W / 2, cy = _btY0 + h / 2;

            for (int deg = 0; deg < 360; deg += 15)
            {
                float rad = deg * Mathf.Deg2Rad;
                float rIn = 34f, rOut = deg % 30 == 0 ? 58f : 46f;
                DrawBackLine(cx + Mathf.Cos(rad) * rIn, cy + Mathf.Sin(rad) * rIn,
                    cx + Mathf.Cos(rad) * rOut, cy + Mathf.Sin(rad) * rOut,
                    220, 214, 168, deg % 30 == 0 ? 0.45f : 0.25f, true);
            }

            int beamHalf = w / 2 + 34;
            for (int bi = 0; bi < 2; bi++)
            {
                int by = bi == 0 ? _btY0 - 8 : _btY0 + h + 7;
                DrawBackLine(cx - beamHalf, by, cx + beamHalf, by, 174, 163, 128, 0.80f, false);
                for (int ti = -1; ti <= 1; ti++)
                {
                    int tx = cx + ti * beamHalf;
                    AddBack(tx, by, 248, 246, 222);
                    AddBack(tx, by - 1, 220, 214, 168);
                    AddBack(tx, by + 1, 220, 214, 168);
                    AddBack(tx - 1, by, 220, 214, 168);
                    AddBack(tx + 1, by, 220, 214, 168);
                }
            }
            for (int side = -1; side <= 1; side += 2)
            {
                int px = cx + side * beamHalf;
                DrawBackLine(px, _btY0 - 7, px, _btY0 + 8, 174, 163, 128, 0.55f, false);
                AddBack(px - 2, _btY0 + 9, 220, 214, 168);
                AddBack(px - 1, _btY0 + 10, 220, 214, 168);
                AddBack(px, _btY0 + 10, 248, 246, 222);
                AddBack(px + 1, _btY0 + 10, 220, 214, 168);
                AddBack(px + 2, _btY0 + 9, 220, 214, 168);
            }

            uint cBase = BattleCanvas.Pack(216, 208, 174);
            uint cLit1 = BattleCanvas.Pack(242, 238, 210);
            uint cLit2 = BattleCanvas.Pack(248, 246, 224);
            uint cFlank = BattleCanvas.Pack(176, 165, 128);
            uint cIn1 = BattleCanvas.Pack(244, 240, 214);
            uint cIn2 = BattleCanvas.Pack(148, 136, 102);
            float invW = 1f / Mathf.Max(1, w - 1);

            for (int y = 0; y < h; y++)
            {
                int byRow = ((y + _btY0) & 3) * 4;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float cxD = Mathf.Abs(x * invW - 0.5f);
                    float by = BattleCanvas.Bayer[byRow + ((x + _btX0) & 3)] / 16f;
                    uint col = cBase;
                    if (cxD < 0.24f && by < 1f - cxD * 2.5f) col = cLit1;
                    if (cxD < 0.14f) col = cLit2;
                    if (cxD > 0.36f && by < (cxD - 0.36f) * 5.0f) col = cFlank;

                    bool inner1 = !MaskAt(x, y - 1, w, h) || !MaskAt(x, y + 1, w, h)
                               || !MaskAt(x - 1, y, w, h) || !MaskAt(x + 1, y, w, h);
                    if (inner1) col = cIn1;
                    else if (!MaskAt(x, y - 2, w, h) || !MaskAt(x, y + 2, w, h)
                          || !MaskAt(x - 2, y, w, h) || !MaskAt(x + 2, y, w, h))
                        col = cIn2;
                    _btCol[row + x] = col;
                }
            }
        }

        private void BakeStyleChevalier(int w, int h)
        {
            // 6B-1: 暗紫鉄コア＋白銀細縁＋背後レイピア＋白羽 3 枚 (上段サブタイトル「シュヴァリエ」)
            _btRimPk = BattleCanvas.Pack(14, 9, 15);
            int gx = Mathf.Max(26, _btX0 - 22);
            int gy = _btY0 + h / 2 + 8;
            int blen = Mathf.Min(W - 14 - gx, w + 62);
            BakeRapierBehind(gx, gy, blen);

            uint cBase = BattleCanvas.Pack(42, 32, 38);
            uint cMid = BattleCanvas.Pack(78, 64, 68);
            uint cHi = BattleCanvas.Pack(108, 92, 92);
            uint cIn1 = BattleCanvas.Pack(196, 178, 160);
            uint cTL = BattleCanvas.Pack(250, 242, 226);
            var ns = BakeSmoothNoise(w, h, 10, 62);
            float invH = 1f / Mathf.Max(1, h - 1);

            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int byRow = ((y + _btY0) & 3) * 4;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float by = BattleCanvas.Bayer[byRow + ((x + _btX0) & 3)] / 16f;
                    uint col = cBase;
                    if (ny < 0.50f && by < (0.55f - ny) * 1.4f) col = cMid;
                    if (ns[row + x] > 0.65f && ny < 0.35f) col = cHi;
                    bool t1 = !MaskAt(x, y - 1, w, h);
                    bool b1 = !MaskAt(x, y + 1, w, h);
                    bool l1 = !MaskAt(x - 1, y, w, h);
                    bool r1 = !MaskAt(x + 1, y, w, h);
                    if (t1 || b1 || l1 || r1) col = (t1 || l1) ? cTL : cIn1;
                    _btCol[row + x] = col;
                }
            }

            // サブタイトル左右の細罫線
            if (_btSubH > 0)
            {
                int ly = _btSubY0 + _btSubH / 2;
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 6; i < 46; i++)
                    {
                        int px = side < 0 ? _btSubX0 - i : _btSubX0 + _btSubW + i;
                        float fade = 1f - (i - 6) / 40f;
                        AddBack(px, ly, 206, 188, 168, fade * 0.72f);
                    }
            }

            int yTop = _btSubH > 0 ? _btSubY0 : _btY0;
            BakeFeather(Mathf.Max(18, _btX0 - 10), yTop + 6, false);
            BakeFeather(Mathf.Min(W - 18, _btX0 + w + 14), yTop + 2, true);
            BakeFeather(_btX0 + 68, _btY0 + h + 18, true);
            DrawFrontStar(Mathf.Min(W - 10, gx + blen - 2), gy, 4, 4, 248, 236, 210);
        }

        private void BakeRapierBehind(int gx, int gy, int bladeLen)
        {
            const byte hiR = 252, hiG = 246, hiB = 232;
            const byte midR = 196, midG = 178, midB = 158;
            const byte dkR = 18, dkG = 12, dkB = 18;
            int px = gx - 18;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (Mathf.Abs(dx) + Mathf.Abs(dy) <= 1)
                        AddBack(px + dx, gy + dy, dx == 0 && dy == 0 ? hiR : midR, dx == 0 && dy == 0 ? hiG : midG, dx == 0 && dy == 0 ? hiB : midB);
            for (int i = 1; i < 17; i++)
            {
                int x = px + i;
                AddBack(x, gy - 1, dkR, dkG, dkB, 0.70f);
                AddBack(x, gy + 1, dkR, dkG, dkB, 0.70f);
                if (i % 3 == 0) AddBack(x, gy, midR, midG, midB);
                else AddBack(x, gy, 92, 74, 78);
            }
            for (int dy = -10; dy <= 10; dy++)
            {
                bool center = Mathf.Abs(dy) <= 2;
                AddBack(gx - 1, gy + dy, dkR, dkG, dkB, 0.65f);
                AddBack(gx + 1, gy + dy, dkR, dkG, dkB, 0.65f);
                AddBack(gx, gy + dy, center ? hiR : midR, center ? hiG : midG, center ? hiB : midB);
            }
            for (int s = 0; s < 18; s++)
            {
                float t = s / 17f;
                int byOff = Mathf.RoundToInt(Mathf.Sin(t * Mathf.PI) * 7.5f);
                AddBack(gx - s, gy + byOff, midR, midG, midB, 0.90f);
            }
            for (int dy = -3; dy <= 3; dy++)
            {
                int dx = Mathf.Abs(dy) <= 1 ? 3 : (Mathf.Abs(dy) == 2 ? 2 : 1);
                AddBack(gx + dx, gy + dy, dy == 0 ? hiR : midR, dy == 0 ? hiG : midG, dy == 0 ? hiB : midB);
            }
            float invLen = 1f / Mathf.Max(1, bladeLen);
            for (int i = 4; i < bladeLen; i++)
            {
                float t = i * invLen;
                int x = gx + i;
                AddBack(x, gy + 1, dkR, dkG, dkB, 0.85f * (1f - t * 0.4f));
                float ba = Mathf.Clamp01(1f - Mathf.Max(0f, t - 0.8f) * 3.0f);
                AddBack(x, gy, t < 0.75f ? hiR : midR, t < 0.75f ? hiG : midG, t < 0.75f ? hiB : midB, ba);
                if (t < 0.35f) AddBack(x, gy - 1, 255, 252, 244, 0.75f * (1f - t / 0.35f));
            }
        }

        private void BakeFeather(int cx, int cy, bool flip)
        {
            int fh = BtFeatherArt.Length, fw = BtFeatherArt[0].Length;
            int x0 = cx - fw / 2, y0 = cy - fh / 2;
            for (int y = 0; y < fh; y++)
                for (int x = 0; x < fw; x++)
                {
                    int sx = flip ? fw - 1 - x : x;
                    if (BtFeatherArt[y][sx] != '#') continue;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (Mathf.Abs(dx) + Mathf.Abs(dy) != 1) continue;
                            int nx = x + dx, ny = y + dy;
                            int nsx = flip ? fw - 1 - nx : nx;
                            if ((uint)nx >= (uint)fw || (uint)ny >= (uint)fh || BtFeatherArt[ny][nsx] != '#')
                                AddFront(x0 + nx, y0 + ny, 27, 18, 27, 0.85f);
                        }
                }
            for (int y = 0; y < fh; y++)
                for (int x = 0; x < fw; x++)
                {
                    int sx = flip ? fw - 1 - x : x;
                    if (BtFeatherArt[y][sx] != '#') continue;
                    if (y < 3) AddFront(x0 + x, y0 + y, 246, 238, 220);
                    else AddFront(x0 + x, y0 + y, 168, 150, 136);
                }
        }

        private void BakeStyleAsh(int w, int h)
        {
            _btRimPk = BattleCanvas.Pack(13, 10, 20);
            uint cTop = BattleCanvas.Pack(244, 236, 230);
            uint cBase = BattleCanvas.Pack(224, 214, 212);
            uint cMid = BattleCanvas.Pack(122, 110, 124);
            uint cChar = BattleCanvas.Pack(88, 70, 82);
            uint cRed = BattleCanvas.Pack(228, 72, 22);
            uint cOrg = BattleCanvas.Pack(255, 168, 52);
            float invH = 1f / Mathf.Max(1, h - 1);

            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int byRow = ((y + _btY0) & 3) * 4;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float by = BattleCanvas.Bayer[byRow + ((x + _btX0) & 3)] / 16f;
                    uint col = cBase;
                    if (ny >= 0.42f && by < (ny - 0.40f) * 1.6f) col = cMid;
                    if (ny >= 0.72f) col = cChar;
                    if (!MaskAt(x, y + 2, w, h) && ny > 0.35f) col = cRed;
                    if (!MaskAt(x, y + 1, w, h) && ny > 0.55f && x % 3 != 0) col = cOrg;
                    _btCol[row + x] = col;
                }
            }

            BakeCrackIntoCol(w, h, 18, h - 4, 28, 198, cRed, cOrg, 0.15f, -0.85f);
            BakeCrackIntoCol(w, h, 74, h - 2, 34, 814, cRed, cOrg, 0.15f, -0.85f);
            BakeCrackIntoCol(w, h, 112, h - 4, 24, 1232, cRed, cOrg, 0.15f, -0.85f);
            BakeCrackIntoCol(w, h, 168, h - 2, 32, 1848, cRed, cOrg, 0.15f, -0.85f);
            BakeCrackIntoCol(w, h, 218, h - 4, 26, 2398, cRed, cOrg, 0.15f, -0.85f);

            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                    if (_btMask[row + x] && !MaskAt(x, y - 1, w, h))
                        _btCol[row + x] = cTop;
            }
        }

        private void DrawAshAmbientSparks(float lt, float fade)
        {
            if (fade <= 0.02f) return;
            for (int i = 0; i < 38; i++)
            {
                float r0 = BtHash01(i, 1, 79);
                float r1 = BtHash01(i, 2, 79);
                float r2 = BtHash01(i, 3, 79);
                float drift = (r1 * 28f + lt * (8f + r2 * 14f)) % 30f;
                int ex = _btX0 + (int)(r0 * _btW) + Mathf.RoundToInt(Mathf.Sin(lt * 3f + i) * 1.2f);
                int ey = _btY0 - 2 - (int)drift;
                float a = fade * Mathf.Sin(Mathf.Clamp01(drift / 30f) * Mathf.PI);
                if (r2 < 0.40f) _c.PutRgb(ex, ey, 255f, 168f, 52f, a, false);
                else _c.PutRgb(ex, ey, 228f, 72f, 22f, a, false);
            }
        }

        private void BakeStyleVesca(int w, int h)
        {
            // A 案: 止まった懐中時計 (観測儀) ＋ 銀鉄刻印「遺物学者」＋ 停止した水滴
            _btRimPk = BattleCanvas.Pack(6, 5, 12);
            _btDropShadow1 = true;
            int cx = W / 2, cy = 138;
            const float rOuter = 92f;

            // 控えめな冷色放射ディザ光暈
            int gy0 = Mathf.Max(0, cy - 98), gy1 = Mathf.Min(H, cy + 98);
            int gx0 = Mathf.Max(0, cx - 102), gx1 = Mathf.Min(W, cx + 102);
            for (int y = gy0; y < gy1; y++)
            {
                float dy = (y - cy) / 98f;
                int byRow = (y & 3) * 4;
                for (int x = gx0; x < gx1; x++)
                {
                    float dx = (x - cx) / 102f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d >= 1f) continue;
                    float g = Mathf.Pow(1f - d, 2.4f) * 0.16f;
                    if (g > (BattleCanvas.Bayer[byRow + (x & 3)] / 16f) * 0.22f)
                        AddBack(x, y, 148, 158, 204, g, true);
                }
            }

            const byte hiR = 240, hiG = 242, hiB = 250;
            const byte midR = 168, midG = 174, midB = 206;
            const byte loR = 104, loG = 110, loB = 146;
            const byte acR = 218, acG = 208, acB = 180;
            const float am = 0.95f;

            // 外枠ベゼル・チャプターリング・破線軌道リング
            DrawBackArc(cx, cy, rOuter, 0f, 360f, midR, midG, midB, 0.58f * am, true);
            DrawBackArc(cx, cy, rOuter - 3f, 0f, 360f, loR, loG, loB, 0.38f * am, true);
            DrawBackArc(cx, cy, rOuter - 16f, 0f, 360f, loR, loG, loB, 0.30f * am, true);
            DrawBackArc(cx, cy, rOuter + 8f, 0f, 360f, loR, loG, loB, 0.22f * am, true, 3f, 2);

            // 一対の時計を示す極薄い二重弧
            DrawBackArc(cx + 12f, cy, rOuter - 1f, -58f, 58f, loR, loG, loB, 0.14f * am, true);
            DrawBackArc(cx - 12f, cy, rOuter - 1f, 122f, 238f, loR, loG, loB, 0.14f * am, true);

            // 60 目盛り・12 時間目盛り・4 方位指標
            for (int m = 0; m < 60; m++)
            {
                float rad = (m * 6f - 90f) * Mathf.Deg2Rad;
                float cs = Mathf.Cos(rad), sn = Mathf.Sin(rad);
                bool isCard = m % 15 == 0;
                bool isHour = m % 5 == 0;
                float r1 = rOuter - 4f;
                float r0 = rOuter - (isCard ? 15f : (isHour ? 11f : 6.5f));
                float x0 = cx + cs * r0, y0 = cy + sn * r0;
                float x1 = cx + cs * r1, y1 = cy + sn * r1;
                if (isCard)
                {
                    DrawBackLine(x0, y0, x1, y1, hiR, hiG, hiB, 0.88f * am, true);
                    DrawBackDiamond(cx + cs * (rOuter + 3.5f), cy + sn * (rOuter + 3.5f), 2, acR, acG, acB, 0.85f * am, true, false);
                    float px = -sn * 2f, py = cs * 2f;
                    DrawBackLine(cx + cs * (r0 + 2f) + px, cy + sn * (r0 + 2f) + py, x1 + px, y1 + py, midR, midG, midB, 0.46f * am, true);
                    DrawBackLine(cx + cs * (r0 + 2f) - px, cy + sn * (r0 + 2f) - py, x1 - px, y1 - py, midR, midG, midB, 0.46f * am, true);
                }
                else if (isHour) DrawBackLine(x0, y0, x1, y1, acR, acG, acB, 0.62f * am, true);
                else DrawBackLine(x0, y0, x1, y1, loR, loG, loB, 0.28f * am, true);
            }

            // 9/3 時方向の水平軸・12/6 時方向の細軸
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = (int)rOuter + 10; i < (int)rOuter + 88; i++)
                {
                    float fade = Mathf.Pow(1f - (i - (rOuter + 10f)) / 78f, 1.3f);
                    AddBack(cx + side * i, cy, midR, midG, midB, fade * 0.42f * am, true);
                }
                for (int i = (int)rOuter + 6; i < (int)rOuter + 26; i++)
                {
                    float fade = 1f - (i - (rOuter + 6f)) / 20f;
                    AddBack(cx, cy + side * i, midR, midG, midB, fade * 0.36f * am, true);
                }
                for (int i = 96; i < 206; i++)
                {
                    float fade = Mathf.Pow(1f - (i - 96f) / 110f, 1.25f);
                    int px = cx + side * i;
                    AddBack(px, cy, 200, 202, 222, fade * 0.56f, true);
                    if (i == 140 || i == 168)
                    {
                        AddBack(px, cy - 2, 192, 194, 214, fade * 0.50f, true);
                        AddBack(px, cy + 2, 192, 194, 214, fade * 0.50f, true);
                    }
                }
            }

            // 12 時位置の竜頭・ボウリング
            float ccy = cy - rOuter;
            DrawBackLine(cx - 3f, ccy - 1f, cx - 3f, ccy - 7f, midR, midG, midB, 0.55f * am, true);
            DrawBackLine(cx + 3f, ccy - 1f, cx + 3f, ccy - 7f, midR, midG, midB, 0.55f * am, true);
            DrawBackLine(cx - 5f, ccy - 8f, cx + 5f, ccy - 8f, acR, acG, acB, 0.72f * am, true);
            DrawBackLine(cx - 5f, ccy - 10f, cx + 5f, ccy - 10f, hiR, hiG, hiB, 0.65f * am, true);
            DrawBackArc(cx, ccy - 14f, 9f, 155f, 385f, midR, midG, midB, 0.55f * am, true);

            // 6 時位置のスモールセコンド
            const float subR = 22f;
            float subY = cy + rOuter * 0.46f;
            DrawBackArc(cx, subY, subR, 0f, 360f, loR, loG, loB, 0.26f * am, true);
            for (int m = 0; m < 12; m++)
            {
                float rad = m * 30f * Mathf.Deg2Rad;
                float r0 = subR - (m % 3 == 0 ? 4f : 2f);
                DrawBackLine(cx + Mathf.Cos(rad) * r0, subY + Mathf.Sin(rad) * r0,
                    cx + Mathf.Cos(rad) * subR, subY + Mathf.Sin(rad) * subR, midR, midG, midB, 0.34f * am, true);
            }
            DrawBackLine(cx, subY, cx + 10f, subY - 12f, acR, acG, acB, 0.52f * am, true);
            AddBack(cx, Mathf.RoundToInt(subY), hiR, hiG, hiB, 0.75f * am, true);

            // 止まった 3 本の針 (ブレゲ風: 漢字帯の上下に針先が出る角度)
            BakeClockHand(cx, cy, -114f, 62f, 16f, midR, midG, midB, hiR, hiG, hiB, 0.68f * am, 0.72f);
            BakeClockHand(cx, cy, -52f, 82f, 20f, midR, midG, midB, hiR, hiG, hiB, 0.68f * am, 0.80f);
            BakeClockHand(cx, cy, 124f, 74f, 16f, midR, midG, midB, hiR, hiG, hiB, 0.68f * am, -1f);
            DrawBackArc(cx, cy, 34f, 0f, 360f, loR, loG, loB, 0.22f * am, true);

            // 文字: 銀鉄・冷スレート刻印＋細 1px 内象嵌
            uint cBase = BattleCanvas.Pack(228, 232, 244);
            uint cMid = BattleCanvas.Pack(168, 174, 202);
            uint cLow = BattleCanvas.Pack(118, 124, 156);
            uint cGleam = BattleCanvas.Pack(246, 248, 255);
            uint cNoise = BattleCanvas.Pack(186, 192, 218);
            uint cIn1 = BattleCanvas.Pack(220, 214, 198);
            uint cTL = BattleCanvas.Pack(252, 252, 255);
            uint cBot = BattleCanvas.Pack(88, 92, 122);
            uint cIn2 = BattleCanvas.Pack(82, 86, 118);
            var ns = BakeSmoothNoise(w, h, 9, 91);
            float invH = 1f / Mathf.Max(1, h - 1);
            float invW = 1f / Mathf.Max(1, w - 1);

            for (int y = 0; y < h; y++)
            {
                float ny = y * invH;
                int byRow = ((y + _btY0) & 3) * 4;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    float by = BattleCanvas.Bayer[byRow + ((x + _btX0) & 3)] / 16f;
                    float cxD = Mathf.Abs(x * invW - 0.5f);
                    uint col = cBase;
                    if (ny > 0.46f && by < (ny - 0.42f) * 1.55f) col = cMid;
                    if (ny > 0.74f && by < (ny - 0.68f) * 2.1f) col = cLow;
                    if (ny < 0.42f && cxD < 0.28f && by < (0.42f - ny) * 1.8f) col = cGleam;
                    if (ns[row + x] < 0.28f && ny > 0.28f && ny < 0.68f && by < 0.35f) col = cNoise;

                    bool t1 = !MaskAt(x, y - 1, w, h);
                    bool b1 = !MaskAt(x, y + 1, w, h);
                    bool l1 = !MaskAt(x - 1, y, w, h);
                    bool r1 = !MaskAt(x + 1, y, w, h);
                    if (t1 || b1 || l1 || r1)
                    {
                        col = (t1 || l1) ? cTL : (b1 ? cBot : cIn1);
                    }
                    else if (!MaskAt(x, y - 2, w, h) || !MaskAt(x, y + 2, w, h)
                          || !MaskAt(x - 2, y, w, h) || !MaskAt(x + 2, y, w, h))
                    {
                        col = cIn2;
                    }
                    _btCol[row + x] = col;
                }
            }

            // 星十字 3 点＋空中で止まった水滴・微粒子 28 個
            DrawFrontStar(cx + 140, cy, 5, 5, 206, 214, 244, 0.72f);
            DrawFrontStar(cx - 140, cy, 5, 5, 206, 214, 244, 0.72f);
            DrawFrontStar(cx, cy - 102, 4, 4, 228, 220, 196, 0.78f);
            for (int i = 0; i < 28; i++)
            {
                int dx = cx + Mathf.RoundToInt((BtHash01(i, 1, 101) * 2f - 1f) * 205f);
                int dy = cy + Mathf.RoundToInt((BtHash01(i, 2, 101) * 2f - 1f) * 105f);
                if (i % 9 == 0)
                {
                    AddFront(dx, dy, 244, 248, 255, 0.78f, true);
                    AddFront(dx, dy - 1, 210, 224, 250, 0.35f, true);
                    AddFront(dx, dy - 2, 138, 146, 184, 0.16f, true);
                }
                else if (i % 5 == 0)
                {
                    DrawFrontStar(dx, dy, 2, 2, 210, 224, 250, 0.58f);
                }
                else
                {
                    float da = 0.28f + BtHash01(i, 3, 101) * 0.40f;
                    if ((i & 1) == 1) AddFront(dx, dy, 138, 146, 184, da, true);
                    else AddFront(dx, dy, 210, 224, 250, da, true);
                }
            }
        }

        private void BakeClockHand(float cx, float cy, float deg, float length, float tail,
            byte r, byte g, byte b, byte hiR, byte hiG, byte hiB, float a, float spadeAt)
        {
            float rad = deg * Mathf.Deg2Rad;
            float dx = Mathf.Cos(rad), dy = Mathf.Sin(rad);
            float px = -dy, py = dx;
            float sx = cx - dx * tail, sy = cy - dy * tail;
            float ex = cx + dx * length, ey = cy + dy * length;
            DrawBackLine(sx, sy, ex, ey, r, g, b, a, true);
            DrawBackLine(sx + px * 0.7f, sy + py * 0.7f, cx + dx * (length * 0.36f) + px * 0.5f,
                cy + dy * (length * 0.36f) + py * 0.5f, r, g, b, a * 0.45f, true);
            if (spadeAt > 0f)
                DrawBackDiamond(cx + dx * (length * spadeAt), cy + dy * (length * spadeAt), 3, hiR, hiG, hiB, a * 0.85f, true, true);
            DrawBackDiamond(cx - dx * (tail + 2f), cy - dy * (tail + 2f), 2, r, g, b, a * 0.70f, true, false);
        }
    }
}
