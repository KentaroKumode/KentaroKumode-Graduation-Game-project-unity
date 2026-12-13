using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// コマを並べたエフェクトの絵 (スプライトシート) を戦闘演出の作図面へ貼る (試作・2026-11-01 / 2026-11-14 にボスと武器の絵を足した)。
    /// 絵は pixelfx (https://github.com/patch-gg/pixelfx・MIT) の効果を、 液晶の見た目へ寄せて書き出したもの
    /// (光のぼかし → 網点・色は 5 色の段・半透明なし)。 書き出しの道具:
    /// 会心・毒・出血は Tools/pixelfx/dicebound/export_game.py、 ボスの大技・通常の技・武器の攻撃は export_fx.py
    /// (見本と同じ Tools/pixelfx/lab/lcd_frames.mjs で焼き、 画素を変えずにコマごとの中身のある範囲だけ切り出して並べた物)。
    ///
    /// <para><b>置き場所</b> (2026-11-15 に替えた): 書き出した絵 (<c>名前.png.bytes</c> + <c>名前.json</c>) は Tools/pixelfx/dicebound/sheets/ に置き、
    /// ゲームが読むのは Resources/Game2D/Fx/<c>名前.fxb.bytes</c> = 読み込んだ後の形 (下の「持ち方」) まで書き出しの時に作って詰めた物
    /// (Tools/pixelfx/dicebound/bake_fxb.py・形の説明もそこ)。 ゲームの中で PNG を展開して画素を走査すると大きい絵 1 枚で 100〜250 ms 止まったため。
    /// 読む側は解凍して配列へ写すだけで、 Unity の API を使わないので主スレッドの外でできる (<see cref="FromFxb"/>)。 拡縮はしない (1 画素 = 1 dot)。</para>
    ///
    /// <para><b>持ち方</b> (2026-11-14 に軽くした): コマごとに「不透明な画素の位置と色」を持つ (書き出しは不透明か透明かの 2 つだけ)。
    /// ただし、 コマの中で一番多い色が横に続いている所 (<see cref="RunMin"/> 画素以上) は、 1 画素ずつではなく「横の帯 (始まりと長さ) + その色 1 つ」で持つ
    /// (白飛び・消灯・暗転のべた塗りが 1 行 1 本の帯になる)。 帯にした方が軽い時だけ選ぶ。 帯と残りの画素は重ならず、 どれも上から塗る (または足す) だけなので、
    /// 貼った結果は 1 画素ずつ持った時と同じ (順番に依らない)。 色は絵ごとの一覧の番号 1 バイト (256 色を超える絵は 4 バイト)。
    /// どれを帯にするか・色の番号の振り方の規則は bake_fxb.py が持つ (2026-11-15 まではここで PNG から作っていた・同じ規則)。</para>
    ///
    /// <para><b>読み込みと捨て方</b>は FxSheet.Loading.cs。</para>
    /// </summary>
    public sealed partial class FxSheet
    {
        /// <summary>帯にする最短の長さ (画素)。 これより短い同色の並びは 1 画素ずつ持つ (bake_fxb.py の RUN_MIN)。</summary>
        public const int RunMin = 4;

        /// <summary>コマ 1 枚: 不透明な画素の、 コマの中の位置 (x | y &lt;&lt; 16) と色 (<see cref="BattleCanvas.Pack"/> と同じ形・または色の一覧の番号)、
        /// と、 下地の色 <c>runCol</c> の横の帯 (始まり x | y &lt;&lt; 16 と長さ)。 帯が無いコマは runPos = null。</summary>
        private struct Frame { public int[] pos; public uint[] col; public byte[] ci; public int[] runPos; public ushort[] runLen; public uint runCol; }
        /// <summary>この絵の色の一覧 (色が 256 以下の時・コマの画素は番号 1 バイトで持つ)。 null = 色を 4 バイトで持つ。</summary>
        private readonly uint[] _palette;
        private readonly Frame[] _frames;
        private readonly int _scale;
        public int Scale => _scale;
        public readonly int W, H, PivotX, PivotY;
        public readonly bool Loop;
        public readonly string Name;

        /// <summary>1 コマの長さ (秒)。 書き出しの fps (2026-11-15〜 全部 1 秒 24 コマ)。</summary>
        public readonly float FrameSeconds;
        public int FrameCount => _frames.Length;
        /// <summary>1 秒のコマ数 (書き出しの fps・整数)。 経過秒からコマを出す時はこれを掛ける (1/24 の float で割ると、 ちょうどの時刻で 1 コマ前に落ちる)。</summary>
        public readonly int Fps;
        /// <summary>全部のコマの長さ (秒・倍精度)。</summary>
        public double Seconds => _frames.Length / (double)Fps;
        public float Duration => _frames.Length * FrameSeconds;

        /// <summary>読み込んだ後に持っている量の見積もり (バイト・配列の中身だけ) / 帯も色の番号も使わなかった時の量 (1 画素 8 バイト) /
        /// 読み込みに掛かった時間 (ミリ秒・頼んでから使えるようになるまで) / そのうち主スレッドで使った時間 (ミリ秒)。</summary>
        public long Bytes { get; private set; }
        public long BytesPlain { get; private set; }
        public float LoadMs { get; private set; }
        public float MainMs { get; private set; }

        private FxSheet(string name, int w, int h, int px, int py, int fps, bool loop, int scale, uint[] palette, Frame[] frames)
        {
            Name = name; W = w; H = h; PivotX = px; PivotY = py; Loop = loop;
            _scale = scale;
            Fps = System.Math.Max(1, fps); FrameSeconds = 1f / Fps;
            _palette = palette; _frames = frames;
            long areaMul = (long)scale * scale;
            foreach (var f in _frames)
            {
                long opaque = f.pos.Length; if (f.runLen != null) foreach (var l in f.runLen) opaque += l;
                BytesPlain += opaque * areaMul * 8L;
                Bytes += f.pos.Length * (4L + (f.ci != null ? 1 : 4)) + (f.runPos != null ? f.runPos.Length * 6L : 0);
            }
        }

        /// <summary>bake_fxb.py が作った <c>.fxb</c> (FXB1 = 1x1 / FXB2 = 2x2 背景1:1) の中身から絵を組み立てる。 Unity の API を使わない (主スレッドの外で呼んでよい)。 形が違えば例外。</summary>
        public static FxSheet FromFxb(string name, byte[] data)
        {
            if (data == null || data.Length < 8 || data[0] != 'F' || data[1] != 'X' || data[2] != 'B' || (data[3] != '1' && data[3] != '2'))
                throw new System.IO.InvalidDataException("[FxSheet] " + name + ": .fxb の形でない");
            bool isV2 = data[3] == '2';
            int rawLen = System.BitConverter.ToInt32(data, 4);
            var b = new byte[rawLen];
            using (var z = new System.IO.Compression.DeflateStream(new System.IO.MemoryStream(data, 8, data.Length - 8), System.IO.Compression.CompressionMode.Decompress))
            {
                int got = 0; while (got < rawLen) { int r = z.Read(b, got, rawLen - got); if (r <= 0) throw new System.IO.InvalidDataException("[FxSheet] " + name + ": .fxb が途中で切れている"); got += r; }
            }
            int o = 0;
            int I32() { int v = System.BitConverter.ToInt32(b, o); o += 4; return v; }
            int w = I32(), h = I32(), px = I32(), py = I32(), fps = I32(); bool loop = b[o++] != 0;
            int scale = isV2 ? b[o++] : 1;
            if (scale != 1 && scale != 2) throw new System.IO.InvalidDataException("[FxSheet] " + name + ": 非対応 scale=" + scale);
            if ((w % scale) != 0 || (h % scale) != 0) throw new System.IO.InvalidDataException("[FxSheet] " + name + ": サイズが scale で割り切れない");
            int gw = w / scale;
            int nf = I32(), np = I32();
            uint[] pal = null;
            if (np > 0) { pal = new uint[np]; System.Buffer.BlockCopy(b, o, pal, 0, np * 4); o += np * 4; }
            var frames = new Frame[nf];
            for (int k = 0; k < nf; k++)
            {
                int n = I32(), m = I32();
                var f = new Frame();
                if (m > 0) { if (pal != null) f.runCol = pal[b[o++]]; else { f.runCol = System.BitConverter.ToUInt32(b, o); o += 4; } }
                f.pos = Positions(b, ref o, n, gw);
                if (pal != null) { f.ci = new byte[n]; System.Buffer.BlockCopy(b, o, f.ci, 0, n); o += n; }
                else { f.col = new uint[n]; System.Buffer.BlockCopy(b, o, f.col, 0, n * 4); o += n * 4; }
                if (m > 0)
                {
                    f.runPos = Positions(b, ref o, m, gw);
                    f.runLen = new ushort[m]; System.Buffer.BlockCopy(b, o, f.runLen, 0, m * 2); o += m * 2;
                }
                frames[k] = f;
            }
            if (o != rawLen) throw new System.IO.InvalidDataException("[FxSheet] " + name + ": .fxb の長さが合わない");
            return new FxSheet(name, w, h, px, py, fps, loop, scale, pal, frames);
        }

        /// <summary>位置の差分 (幅 2 / 4 バイト・y * w + x の 1 つ前との差) → x | y &lt;&lt; 16。</summary>
        private static int[] Positions(byte[] b, ref int o, int n, int w)
        {
            int wide = b[o++]; var r = new int[n]; int lin = 0;
            for (int i = 0; i < n; i++)
            {
                if (wide == 2) { lin += b[o] | (b[o + 1] << 8); o += 2; }
                else { lin += System.BitConverter.ToInt32(b, o); o += 4; }
                int y = lin / w; r[i] = (lin - y * w) | (y << 16);
            }
            return r;
        }

        // ── 貼る ──

        /// <summary>経過 t 秒のコマを、 基準点が (x, y) に来るように貼る。 終わっていたら false。
        /// add = 光として足し込む (会心の光。 戦闘演出の発光と同じ加算) / false = 上から塗る (毒・出血の滴・ボスと武器の絵 ── 見本の paste と同じ)。</summary>
        public bool Draw(BattleCanvas c, float t, int x, int y, bool add = true)
        {
            int k = (int)System.Math.Floor(t * (double)Fps + 1e-6);      // 1/24 の float で割ると、 ちょうどの時刻で 1 コマ前に落ちる
            if (k < 0) return true;
            if (k >= _frames.Length) { if (!Loop) return false; k %= _frames.Length; }
            DrawFrame(c, k, x - PivotX, y - PivotY, add);
            return true;
        }

        /// <summary>コマ k (範囲外は何もしない) を、 コマの左上が (left, top) に来るように貼る。 帯 → 残りの画素の順 (重ならないので順は結果に効かない)。</summary>
        public void DrawFrame(BattleCanvas c, int k, int left, int top, bool add = false)
        {
            if (k < 0 || k >= _frames.Length) return;
            var f = _frames[k]; var fb = c.FB;
            if (_scale == 2)
            {
                if (f.runPos != null)
                {
                    uint v = f.runCol;
                    uint vr = v & 255, vg = (v >> 8) & 255, vb = (v >> 16) & 255;
                    for (int i = 0; i < f.runPos.Length; i++)
                    {
                        int y0 = top + ((f.runPos[i] >> 16) << 1);
                        int x0 = left + ((f.runPos[i] & 0xffff) << 1), x1 = x0 + (f.runLen[i] << 1);
                        if (x0 < 0) x0 = 0; if (x1 > BattleCanvas.W) x1 = BattleCanvas.W;
                        if (x0 >= x1) continue;
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int y = y0 + dy;
                            if (y < 0 || y >= BattleCanvas.H) continue;
                            if (!add && c.clipY0 >= 0 && (y < c.clipY0 || y >= c.clipY1)) continue;
                            int row = y * BattleCanvas.W;
                            if (add) for (int x = x0; x < x1; x++) c.PutRgb(x, y, vr, vg, vb, 1f, true);
                            else for (int x = x0; x < x1; x++) fb[row + x] = v;
                        }
                    }
                }
                for (int i = 0; i < f.pos.Length; i++)
                {
                    int x0 = left + ((f.pos[i] & 0xffff) << 1), y0 = top + ((f.pos[i] >> 16) << 1);
                    uint cv = f.ci != null ? _palette[f.ci[i]] : f.col[i];
                    if (add)
                    {
                        uint cr = cv & 255, cg = (cv >> 8) & 255, cb = (cv >> 16) & 255;
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int y = y0 + dy; if (y < 0 || y >= BattleCanvas.H) continue;
                            for (int dx = 0; dx < 2; dx++) { int x = x0 + dx; if (x >= 0 && x < BattleCanvas.W) c.PutRgb(x, y, cr, cg, cb, 1f, true); }
                        }
                    }
                    else
                    {
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int y = y0 + dy;
                            if (y < 0 || y >= BattleCanvas.H || (c.clipY0 >= 0 && (y < c.clipY0 || y >= c.clipY1))) continue;
                            int row = y * BattleCanvas.W;
                            if (x0 >= 0 && x0 < BattleCanvas.W) fb[row + x0] = cv;
                            if (x0 + 1 >= 0 && x0 + 1 < BattleCanvas.W) fb[row + x0 + 1] = cv;
                        }
                    }
                }
                return;
            }
            if (f.runPos != null)
            {
                uint v = f.runCol;
                for (int i = 0; i < f.runPos.Length; i++)
                {
                    int y = top + (f.runPos[i] >> 16);
                    if (y < 0 || y >= BattleCanvas.H) continue;
                    if (!add && c.clipY0 >= 0 && (y < c.clipY0 || y >= c.clipY1)) continue;
                    int x0 = left + (f.runPos[i] & 0xffff), x1 = x0 + f.runLen[i];
                    if (x0 < 0) x0 = 0; if (x1 > BattleCanvas.W) x1 = BattleCanvas.W;
                    int row = y * BattleCanvas.W;
                    if (add) for (int x = x0; x < x1; x++) c.PutRgb(x, y, v & 255, (v >> 8) & 255, (v >> 16) & 255, 1f, true);
                    else for (int x = x0; x < x1; x++) fb[row + x] = v;
                }
            }
            for (int i = 0; i < f.pos.Length; i++)
            {
                int x = left + (f.pos[i] & 0xffff), y = top + (f.pos[i] >> 16);
                if (x < 0 || y < 0 || x >= BattleCanvas.W || y >= BattleCanvas.H) continue;
                uint cv = f.ci != null ? _palette[f.ci[i]] : f.col[i];
                if (add) c.PutRgb(x, y, cv & 255, (cv >> 8) & 255, (cv >> 16) & 255, 1f, true);
                else if (c.clipY0 < 0 || (y >= c.clipY0 && y < c.clipY1)) fb[y * BattleCanvas.W + x] = cv;
            }
        }

        /// <summary>コマ k の不透明な画素の数 (画面ピクセル換算・帯の分を含む)。</summary>
        public int PixelCount(int k)
        {
            if (k < 0 || k >= _frames.Length) return 0;
            var f = _frames[k]; int n = f.pos.Length;
            if (f.runLen != null) foreach (var l in f.runLen) n += l;
            return n * _scale * _scale;
        }

        /// <summary>絵の実質の長さ (秒): 画素の数が一番多いコマの tailFrac を下回る末尾のコマを数えない。</summary>
        public float ActiveSeconds(float tailFrac)
        {
            int max = 0; for (int k = 0; k < _frames.Length; k++) max = Mathf.Max(max, PixelCount(k));
            int last = -1; for (int k = 0; k < _frames.Length; k++) if (PixelCount(k) >= max * tailFrac) last = k;
            return (last + 1) * FrameSeconds;
        }

        /// <summary>コマ k に画素が 1 つも無いか (範囲外も true)。</summary>
        public bool Empty(int k) => k < 0 || k >= _frames.Length || (_frames[k].pos.Length == 0 && _frames[k].runPos == null);

        // ── ホログラム描画 (【再起動】ホロ案C: デジタル網点メッシュ + 1px 輪郭ワイヤー + 水平グリッチ) ──
        private static readonly byte[] _holoGrid = new byte[BattleCanvas.W * BattleCanvas.H];
        private static readonly float[] HoloPalR = { 12f, 20f, 36f, 78f, 150f };
        private static readonly float[] HoloPalG = { 80f, 140f, 198f, 232f, 248f };
        private static readonly float[] HoloPalB = { 128f, 205f, 245f, 255f, 255f };
        private static readonly float[] HoloBayerThr16 = { 0.18f * 16f, 0.28f * 16f, 0.38f * 16f, 0.50f * 16f, 0.64f * 16f };
        private byte[] _holoPalTier;
        private byte[] _holoLumTier;

        private static int ClampByte(float v) => v <= 0f ? 0 : v >= 255f ? 255 : (int)(v + 0.5f);
        private static int LumOf(uint cv) => ClampByte(0.299f * (cv & 255) + 0.587f * ((cv >> 8) & 255) + 0.114f * ((cv >> 16) & 255));

        private void EnsureHolo()
        {
            if (_holoLumTier != null) return;
            bool[] seen = new bool[256];
            if (_palette != null)
            {
                for (int i = 0; i < _palette.Length; i++) seen[LumOf(_palette[i])] = true;
            }
            else
            {
                for (int k = 0; k < _frames.Length; k++)
                {
                    var f = _frames[k];
                    if (f.runPos != null && f.runPos.Length > 0) seen[LumOf(f.runCol)] = true;
                    if (f.col != null) for (int i = 0; i < f.col.Length; i++) seen[LumOf(f.col[i])] = true;
                }
            }
            int uCount = 0;
            for (int l = 0; l < 256; l++) if (seen[l]) uCount++;
            var u = new int[System.Math.Max(1, uCount)];
            int ui = 0;
            for (int l = 0; l < 256; l++) if (seen[l]) u[ui++] = l;

            float t0, t1, t2, t3;
            if (uCount <= 5)
            {
                float[] th = { -1f, -1f, -1f, -1f };
                int pad = 4 - System.Math.Max(0, uCount - 1);
                for (int i = 0; i < uCount - 1 && pad + i < 4; i++) th[pad + i] = (u[i] + u[i + 1]) * 0.5f;
                t0 = th[0]; t1 = th[1]; t2 = th[2]; t3 = th[3];
            }
            else
            {
                t0 = u[Mathf.Clamp(Mathf.RoundToInt((uCount - 1) * 0.20f), 0, uCount - 1)];
                t1 = u[Mathf.Clamp(Mathf.RoundToInt((uCount - 1) * 0.40f), 0, uCount - 1)];
                t2 = u[Mathf.Clamp(Mathf.RoundToInt((uCount - 1) * 0.65f), 0, uCount - 1)];
                t3 = u[Mathf.Clamp(Mathf.RoundToInt((uCount - 1) * 0.88f), 0, uCount - 1)];
            }

            var lumTier = new byte[256];
            for (int l = 0; l < 256; l++)
            {
                int tr = 0;
                if (l > t0) tr++;
                if (l > t1) tr++;
                if (l > t2) tr++;
                if (l > t3) tr++;
                lumTier[l] = (byte)tr;
            }
            if (_palette != null)
            {
                var palTier = new byte[_palette.Length];
                for (int i = 0; i < _palette.Length; i++) palTier[i] = lumTier[LumOf(_palette[i])];
                _holoPalTier = palTier;
            }
            _holoLumTier = lumTier;
        }

        private static int HoloRowShift(int y, int stepIdx, int gStr)
        {
            if (gStr <= 0 || y < 18 || y >= BattleCanvas.H - 18) return 0;
            int rel = y - 18, bandIdx = rel / 26;
            if (rel - bandIdx * 26 >= 3) return 0;
            int by = 18 + bandIdx * 26;
            int hHash = (by * 13 + stepIdx * 7) % 11;
            if (hHash < 0) hHash += 11;
            if (hHash > 3) return 0;
            return (hHash & 1) == 0 ? 2 : -2;
        }

        /// <summary>【再起動】ホロ案C (Bayer 網点シースルー + 1px 輪郭ワイヤー + 立ち上がり/着弾/消え際の水平グリッチ) で貼る。 終わっていたら false。</summary>
        public bool DrawHologram(BattleCanvas c, float t, int x, int y, int stepIdx, int hitFrame)
        {
            int k = (int)System.Math.Floor(t * (double)Fps + 1e-6);
            if (k < 0) return true;
            if (k >= _frames.Length) { if (!Loop) return false; k %= _frames.Length; }
            EnsureHolo();

            var f = _frames[k];
            int left = x - PivotX, top = y - PivotY;
            bool nearEdge = (k <= 1) || (k == hitFrame || k == hitFrame + 1) || (k >= _frames.Length - 3);
            int gStr = nearEdge ? 1 : 0;
            int yMin = BattleCanvas.H, yMax = -1;

            if (_scale == 2)
            {
                if (f.runPos != null)
                {
                    byte gVal = (byte)(_holoLumTier[LumOf(f.runCol)] + 1);
                    for (int i = 0; i < f.runPos.Length; i++)
                    {
                        int y0 = top + ((f.runPos[i] >> 16) << 1);
                        int bx0 = left + ((f.runPos[i] & 0xffff) << 1), blen = f.runLen[i] << 1;
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int py = y0 + dy;
                            if (py < 0 || py >= BattleCanvas.H) continue;
                            int sh = HoloRowShift(py, stepIdx, gStr);
                            int x0 = bx0 + sh, x1 = x0 + blen;
                            if (x0 < 0) x0 = 0; if (x1 > BattleCanvas.W) x1 = BattleCanvas.W;
                            if (x0 >= x1) continue;
                            if (py < yMin) yMin = py; if (py > yMax) yMax = py;
                            int row = py * BattleCanvas.W;
                            for (int px = x0; px < x1; px++) _holoGrid[row + px] = gVal;
                        }
                    }
                }
                for (int i = 0; i < f.pos.Length; i++)
                {
                    int y0 = top + ((f.pos[i] >> 16) << 1);
                    int bx0 = left + ((f.pos[i] & 0xffff) << 1);
                    byte tier = f.ci != null ? _holoPalTier[f.ci[i]] : _holoLumTier[LumOf(f.col[i])];
                    byte gVal = (byte)(tier + 1);
                    for (int dy = 0; dy < 2; dy++)
                    {
                        int py = y0 + dy;
                        if (py < 0 || py >= BattleCanvas.H) continue;
                        int px0 = bx0 + HoloRowShift(py, stepIdx, gStr);
                        int row = py * BattleCanvas.W;
                        bool any = false;
                        if (px0 >= 0 && px0 < BattleCanvas.W) { _holoGrid[row + px0] = gVal; any = true; }
                        if (px0 + 1 >= 0 && px0 + 1 < BattleCanvas.W) { _holoGrid[row + px0 + 1] = gVal; any = true; }
                        if (any) { if (py < yMin) yMin = py; if (py > yMax) yMax = py; }
                    }
                }
            }
            else
            {
                if (f.runPos != null)
                {
                    byte gVal = (byte)(_holoLumTier[LumOf(f.runCol)] + 1);
                    for (int i = 0; i < f.runPos.Length; i++)
                    {
                        int py = top + (f.runPos[i] >> 16);
                        if (py < 0 || py >= BattleCanvas.H) continue;
                        int sh = HoloRowShift(py, stepIdx, gStr);
                        int x0 = left + (f.runPos[i] & 0xffff) + sh, x1 = x0 + f.runLen[i];
                        if (x0 < 0) x0 = 0; if (x1 > BattleCanvas.W) x1 = BattleCanvas.W;
                        if (x0 >= x1) continue;
                        if (py < yMin) yMin = py; if (py > yMax) yMax = py;
                        int row = py * BattleCanvas.W;
                        for (int px = x0; px < x1; px++) _holoGrid[row + px] = gVal;
                    }
                }
                for (int i = 0; i < f.pos.Length; i++)
                {
                    int py = top + (f.pos[i] >> 16);
                    if (py < 0 || py >= BattleCanvas.H) continue;
                    int px = left + (f.pos[i] & 0xffff) + HoloRowShift(py, stepIdx, gStr);
                    if (px < 0 || px >= BattleCanvas.W) continue;
                    if (py < yMin) yMin = py; if (py > yMax) yMax = py;
                    byte tier = f.ci != null ? _holoPalTier[f.ci[i]] : _holoLumTier[LumOf(f.col[i])];
                    _holoGrid[py * BattleCanvas.W + px] = (byte)(tier + 1);
                }
            }
            if (yMax < yMin) return true;

            var fb = c.FB;
            float flicker = 0.94f + 0.08f * Mathf.Sin(stepIdx * 1.9f);
            float fk = 0.85f * flicker;
            int bxShift = stepIdx & 1, byShift = (stepIdx >> 1) & 1;

            for (int py = yMin; py <= yMax; py++)
            {
                if (c.clipY0 >= 0 && (py < c.clipY0 || py >= c.clipY1)) continue;
                int phase3 = (py + stepIdx) % 3; if (phase3 < 0) phase3 += 3;
                bool scanOpen = phase3 != 2;
                bool wireRowOpen = ((py + stepIdx) & 3) != 3;
                int by = ((py - byShift) & 3) * 4;
                int row = py * BattleCanvas.W;
                for (int px = 0; px < BattleCanvas.W; px++)
                {
                    int idx = row + px;
                    byte g = _holoGrid[idx];
                    if (g == 0) continue;
                    int tier = g - 1;
                    bool outerRim = px == 0 || px == BattleCanvas.W - 1 || py == 0 || py == BattleCanvas.H - 1
                        || _holoGrid[idx - 1] == 0 || _holoGrid[idx + 1] == 0 || _holoGrid[idx - BattleCanvas.W] == 0 || _holoGrid[idx + BattleCanvas.W] == 0;
                    bool coreRim = g == 5 && (px == 0 || px == BattleCanvas.W - 1 || py == 0 || py == BattleCanvas.H - 1
                        || _holoGrid[idx - 1] < 5 || _holoGrid[idx + 1] < 5 || _holoGrid[idx - BattleCanvas.W] < 5 || _holoGrid[idx + BattleCanvas.W] < 5);
                    bool rimMask = outerRim || coreRim;
                    bool keepDot = scanOpen && (BattleCanvas.Bayer[by + ((px - bxShift) & 3)] < HoloBayerThr16[tier]);
                    if (!(keepDot || rimMask)) continue;

                    uint dst = fb[idx];
                    float dr = dst & 255, dg = (dst >> 8) & 255, db = (dst >> 16) & 255;
                    int outR, outG, outB;
                    if (rimMask && wireRowOpen)
                    {
                        outR = ClampByte(dr * 0.30f + 135f * 0.88f);
                        outG = ClampByte(dg * 0.30f + 246f * 0.88f);
                        outB = ClampByte(db * 0.30f + 255f * 0.88f);
                    }
                    else
                    {
                        outR = ClampByte(dr * 0.48f + HoloPalR[tier] * fk);
                        outG = ClampByte(dg * 0.48f + HoloPalG[tier] * fk);
                        outB = ClampByte(db * 0.48f + HoloPalB[tier] * fk);
                    }
                    fb[idx] = BattleCanvas.Pack(outR, outG, outB);
                }
            }
            System.Array.Clear(_holoGrid, yMin * BattleCanvas.W, (yMax - yMin + 1) * BattleCanvas.W);
            return true;
        }

        // ── 会心インパクトフレーム (案B: 白黒反転カウンターチェンジ & 武器固有色/ホロシアンポジ閃光) ──
        private static readonly uint ImpactPaper = BattleCanvas.Pack(248, 240, 222);
        private static readonly uint ImpactInk = BattleCanvas.Pack(16, 12, 18);
        private static readonly uint ImpactMidInk = BattleCanvas.Pack(72, 58, 64);
        private static readonly uint ImpactWarmGray = BattleCanvas.Pack(180, 168, 156);
        private static readonly uint ImpactBlaze = BattleCanvas.Pack(255, 250, 234);
        private static readonly uint ImpactHoloBlaze = BattleCanvas.Pack(232, 254, 255);
        private static readonly uint ImpactHoloMid = BattleCanvas.Pack(86, 234, 255);
        private static readonly uint ImpactHoloDeep = BattleCanvas.Pack(28, 142, 218);

        private static uint ImpactPixel(uint cv, int px, int py, bool negativePhase, int ex0, int ex1, int eyTop, int eyBody, int eyBot, bool holo, bool[] enemyMask = null)
        {
            int r = (int)(cv & 255), g = (int)((cv >> 8) & 255), b = (int)((cv >> 16) & 255);
            float lum = 0.299f * r + 0.587f * g + 0.114f * b;
            if (negativePhase)
            {
                bool onEnemy;
                if (enemyMask != null)
                {
                    int idx = py * BattleCanvas.W + px;
                    onEnemy = px >= 0 && px < BattleCanvas.W && py >= 0 && py < BattleCanvas.H && idx < enemyMask.Length && enemyMask[idx];
                }
                else
                {
                    onEnemy = (py >= eyBody && py < eyBot && px >= ex0 && px < ex1)
                        || (py >= eyTop && py < eyBody && px >= ex0 + 4 && px < ex1);
                }
                if (!onEnemy) return lum >= 180f ? ImpactInk : ImpactMidInk;
                return lum >= 185f ? ImpactPaper : lum >= 120f ? ImpactWarmGray : ImpactInk;
            }
            if (holo)
            {
                return lum >= 150f ? ImpactHoloBlaze : lum >= 85f ? ImpactHoloMid : ImpactHoloDeep;
            }
            if (lum >= 145f) return ImpactBlaze;
            return BattleCanvas.Pack(ClampByte(r * 1.45f + 28f), ClampByte(g * 1.45f + 24f), ClampByte(b * 1.45f + 24f));
        }

        /// <summary>案B インパクトフレームの Phase 1 (白地×黒閃カウンターチェンジ) または Phase 2 (漆黒×純白芯+武器固有色/シアン発光) で貼る。</summary>
        public bool DrawImpact(BattleCanvas c, float t, int x, int y, bool negativePhase, int ex0, int ex1, int eyTop, int eyBody, int eyBot, bool holo = false, bool[] enemyMask = null)
        {
            int k = (int)System.Math.Floor(t * (double)Fps + 1e-6);
            if (k < 0) return true;
            if (k >= _frames.Length) { if (!Loop) return false; k %= _frames.Length; }
            var f = _frames[k];
            int left = x - PivotX, top = y - PivotY;
            var fb = c.FB;
            if (_scale == 2)
            {
                if (f.runPos != null)
                {
                    uint v = f.runCol;
                    for (int i = 0; i < f.runPos.Length; i++)
                    {
                        int y0 = top + ((f.runPos[i] >> 16) << 1);
                        int x0 = left + ((f.runPos[i] & 0xffff) << 1), x1 = x0 + (f.runLen[i] << 1);
                        if (x0 < 0) x0 = 0; if (x1 > BattleCanvas.W) x1 = BattleCanvas.W;
                        if (x0 >= x1) continue;
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int py = y0 + dy;
                            if (py < 0 || py >= BattleCanvas.H) continue;
                            if (c.clipY0 >= 0 && (py < c.clipY0 || py >= c.clipY1)) continue;
                            int row = py * BattleCanvas.W;
                            for (int px = x0; px < x1; px++) fb[row + px] = ImpactPixel(v, px, py, negativePhase, ex0, ex1, eyTop, eyBody, eyBot, holo, enemyMask);
                        }
                    }
                }
                for (int i = 0; i < f.pos.Length; i++)
                {
                    int x0 = left + ((f.pos[i] & 0xffff) << 1), y0 = top + ((f.pos[i] >> 16) << 1);
                    uint cv = f.ci != null ? _palette[f.ci[i]] : f.col[i];
                    for (int dy = 0; dy < 2; dy++)
                    {
                        int py = y0 + dy;
                        if (py < 0 || py >= BattleCanvas.H) continue;
                        if (c.clipY0 >= 0 && (py < c.clipY0 || py >= c.clipY1)) continue;
                        int row = py * BattleCanvas.W;
                        if (x0 >= 0 && x0 < BattleCanvas.W) fb[row + x0] = ImpactPixel(cv, x0, py, negativePhase, ex0, ex1, eyTop, eyBody, eyBot, holo, enemyMask);
                        if (x0 + 1 >= 0 && x0 + 1 < BattleCanvas.W) fb[row + x0 + 1] = ImpactPixel(cv, x0 + 1, py, negativePhase, ex0, ex1, eyTop, eyBody, eyBot, holo, enemyMask);
                    }
                }
                return true;
            }
            if (f.runPos != null)
            {
                uint v = f.runCol;
                for (int i = 0; i < f.runPos.Length; i++)
                {
                    int py = top + (f.runPos[i] >> 16);
                    if (py < 0 || py >= BattleCanvas.H) continue;
                    if (c.clipY0 >= 0 && (py < c.clipY0 || py >= c.clipY1)) continue;
                    int x0 = left + (f.runPos[i] & 0xffff), x1 = x0 + f.runLen[i];
                    if (x0 < 0) x0 = 0; if (x1 > BattleCanvas.W) x1 = BattleCanvas.W;
                    int row = py * BattleCanvas.W;
                    for (int px = x0; px < x1; px++) fb[row + px] = ImpactPixel(v, px, py, negativePhase, ex0, ex1, eyTop, eyBody, eyBot, holo, enemyMask);
                }
            }
            for (int i = 0; i < f.pos.Length; i++)
            {
                int px = left + (f.pos[i] & 0xffff), py = top + (f.pos[i] >> 16);
                if (px < 0 || py < 0 || px >= BattleCanvas.W || py >= BattleCanvas.H) continue;
                if (c.clipY0 >= 0 && (py < c.clipY0 || py >= c.clipY1)) continue;
                uint cv = f.ci != null ? _palette[f.ci[i]] : f.col[i];
                fb[py * BattleCanvas.W + px] = ImpactPixel(cv, px, py, negativePhase, ex0, ex1, eyTop, eyBody, eyBot, holo, enemyMask);
            }
            return true;
        }
    }
}
