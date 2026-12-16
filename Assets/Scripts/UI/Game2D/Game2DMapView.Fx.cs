using System.Collections.Generic;
using GameLoop;
using MapSystem.FreeMove;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 航行の画面演出 (2026-10-19)。 正本は docs/design/map-prototype.html の <c>RECONFX</c> (2026-11-24 から測量の掃引・照明弾 FLAREFX は照明ごと削除) /
    /// <c>WXFX</c> (天候 7 種)。 値は HTML の cfg をそのまま持ってくる。 液晶のバッファへ 1 dot ずつ、 地図の上に描く。
    /// 色は液晶のインク (共通) と層の地の色の混色だけで、 半透明は使わない (濃さはディザの密度と大きさで表す)。 乱数は種つき xorshift32。 実時間で動く。
    /// </summary>
    public partial class Game2DMapView
    {
        // ── 測量・天候の定数 ──
        private const float ReconWashArc = 0.55f, ReconFlashMs = 380, ReconMinR = 4, ReconSweepMs = 1400;
        private const int ReconTicks = 12;
        private const float FogInner = 70, FogOuter = 260, FogMax = 0.30f, FogDrift = 5,
                            HailRate = 7, ShakeMs = 380, RippleEveryMs = 1250, RippleLifeMs = 1900, RippleReach = 26;
        private const int SandN = 110, SnowN = 130, DustN = 70;

        // ── 乱数 (種つき xorshift32) ──
        private uint _q = 20261013;
        private float Rnd() { _q ^= _q << 13; _q ^= _q >> 17; _q ^= _q << 5; return _q / 4294967296f; }
        private float Rr(float a, float b) => a + Rnd() * (b - a);

        public Vector2 ShakeDots { get; private set; }

        // =====================================================================
        //  合図
        // =====================================================================

        private bool _reconActive;
        private float _reconT0, _reconDoneAt = -1e9f;
        private Vector2 _reconAnchor;

        private void OnNavFx(GameManager.NavFx fx)
        {
            var sim = GameManager.Instance != null ? GameManager.Instance.FreeMap : null;
            if (sim == null) return;
            var p = sim.Layout.pos[sim.Me]; var anchor = new Vector2((float)p.x, (float)p.y);
            if (fx == GameManager.NavFx.Survey) { _reconActive = true; _reconT0 = Time.unscaledTime; _reconAnchor = anchor; }      // 囮罠・待つ (2026-11-15 に足した合図) は絵を出さない
        }

        // =====================================================================
        //  測量 (アナログ古地図コンパス製図スキャン): 測量範囲を細い製図針と淡いインク弧で 1 周なぞる (二重外罫内にクリップ)
        // =====================================================================

        private void ReconFx()
        {
            float rr = FreeMapParams.SurveyRange * _hopUnit * _ls;
            var center = Sp(_reconAnchor.x, _reconAnchor.y);
            int R = Mathf.RoundToInt(rr), cx0 = Mathf.RoundToInt(center.x), cy0 = Mathf.RoundToInt(center.y);
            if (!_reconActive)
            {
                float u0 = (_now - _reconDoneAt) * 1000f / ReconFlashMs;
                if (u0 >= 0 && u0 < 1)
                {
                    float fade = 1f - u0;
                    var col = Mix(_lc.hi, ColLanternCore, fade);
                    int nDone = Mathf.Max(24, Mathf.CeilToInt(Mathf.PI * 2f * rr * 2f));
                    int dlx = int.MinValue, dly = int.MinValue;
                    for (int s = 0; s < nDone; s++)
                    {
                        float ang = s * 2f * Mathf.PI / nDone;
                        int px = Mathf.FloorToInt(center.x + Mathf.Cos(ang) * rr);
                        int py = Mathf.FloorToInt(center.y + Mathf.Sin(ang) * rr);
                        if (px == dlx && py == dly) continue;
                        dlx = px; dly = py;
                        PutChartA(px, py, col, fade * 0.85f);
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        float ang = k * Mathf.PI * 0.5f - Mathf.PI * 0.5f;
                        for (int d = 0; d < 5; d++)
                            PutChartA(Mathf.RoundToInt(cx0 + Mathf.Cos(ang) * (R - d)), Mathf.RoundToInt(cy0 + Mathf.Sin(ang) * (R - d)), ColLanternCore, fade * 0.80f);
                    }
                }
                return;
            }
            float progress = (_now - _reconT0) * 1000f / ReconSweepMs;
            if (progress >= 1f) { _reconActive = false; _reconDoneAt = _now; return; }
            float th = -Mathf.PI * 0.5f + progress * Mathf.PI * 2f;                         // 12 時から時計回りに 1 周

            // 外周リング: 通過済みは繊細なインク弧、未通過は控えめな点線ガイド
            int nRing = Mathf.Max(24, Mathf.CeilToInt(Mathf.PI * 2f * rr * 2f));
            int lx = int.MinValue, ly = int.MinValue, rIdx = 0;
            for (int k = 0; k < nRing; k++)
            {
                float u = (float)k / nRing;
                float a = -Mathf.PI * 0.5f + u * Mathf.PI * 2f;
                int px = Mathf.FloorToInt(center.x + Mathf.Cos(a) * rr);
                int py = Mathf.FloorToInt(center.y + Mathf.Sin(a) * rr);
                if (px == lx && py == ly) continue;
                lx = px; ly = py;
                if (u <= progress) PutChartA(px, py, InkHi, 0.72f);
                else if ((rIdx % 3) == 0) PutChartA(px, py, _lc.landE, 0.42f);
                rIdx++;
            }

            // 内側半半径の淡い補助点線円
            float rIn = rr * 0.5f;
            int nIn = Mathf.Max(16, Mathf.CeilToInt(Mathf.PI * 2f * rIn * 2f));
            lx = int.MinValue; ly = int.MinValue; rIdx = 0;
            for (int k = 0; k < nIn; k++)
            {
                float a = (float)k / nIn * Mathf.PI * 2f;
                int px = Mathf.FloorToInt(center.x + Mathf.Cos(a) * rIn);
                int py = Mathf.FloorToInt(center.y + Mathf.Sin(a) * rIn);
                if (px == lx && py == ly) continue;
                lx = px; ly = py;
                if ((rIdx++ % 4) == 0) PutChartA(px, py, _lc.landE, 0.30f);
            }

            // 12 方位の控えめな古地図目盛り
            for (int k = 0; k < ReconTicks; k++)
            {
                float ang = (float)k / ReconTicks * Mathf.PI * 2f - Mathf.PI * 0.5f;
                int tlen = k % 3 == 0 ? 4 : 2;
                var tc = k % 3 == 0 ? InkHi : _lc.landE;
                for (int d = 0; d < tlen; d++)
                    PutChartA(Mathf.RoundToInt(cx0 + Mathf.Cos(ang) * (R - d)), Mathf.RoundToInt(cy0 + Mathf.Sin(ang) * (R - d)), tc, 0.65f);
            }

            // 製図針の後方に残る極薄の透過ウォッシュ (旧電子レーダーの Bayer 網点扇形を廃止)
            int y0 = Mathf.Max(-R, ChartMinY - cy0), y1 = Mathf.Min(R, ChartMaxY - cy0);
            int x0 = Mathf.Max(-R, ChartMinX - cx0), x1 = Mathf.Min(R, ChartMaxX - cx0);
            float invR = 1f / Mathf.Max(1f, R), minR2 = ReconMinR * ReconMinR, maxR2 = R * R;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float r2 = x * x + y * y;
                    if (r2 > maxR2 || r2 < minR2) continue;
                    float behind = th - Mathf.Atan2(y, x);
                    behind = ((behind % (Mathf.PI * 2f)) + Mathf.PI * 2f) % (Mathf.PI * 2f);
                    if (behind >= ReconWashArc) continue;
                    float t = 1f - behind / ReconWashArc;
                    float radK = 0.25f + 0.75f * Mathf.Sqrt(r2) * invR;
                    PutChartA(cx0 + x, cy0 + y, InkHi, t * t * 0.14f * radK);
                }

            // 細い製図コンパス針 + 外周の暖金ペン先
            float cTh = Mathf.Cos(th), sTh = Mathf.Sin(th);
            for (int r = (int)ReconMinR + 1; r < R; r++)
                PutChartA(Mathf.RoundToInt(cx0 + cTh * r), Mathf.RoundToInt(cy0 + sTh * r), InkHi, r <= R - 10 ? 0.42f : 0.78f);
            int tipX = Mathf.RoundToInt(cx0 + cTh * R), tipY = Mathf.RoundToInt(cy0 + sTh * R);
            PutChartA(tipX, tipY, ColLanternCore, 0.95f);
            PutChartA(tipX - 1, tipY, ColLanternCore, 0.50f);
            PutChartA(tipX + 1, tipY, ColLanternCore, 0.50f);
            PutChartA(tipX, tipY - 1, ColLanternCore, 0.50f);
            PutChartA(tipX, tipY + 1, ColLanternCore, 0.50f);
        }

        // =====================================================================
        //  天候 (WXFX)
        // =====================================================================

        private struct Grain { public float x, y, v, len, ph, amp; public bool big; }
        private struct HailDrop { public float x, y, vx, vy, gy; public bool dead; }
        private struct Hit { public float x, y, t0; }
        private struct Ring { public float t0, x, y, reach; }      // x, y は地図に固定 (視点が動いても付いてくる) = 液晶の原点からの差

        private List<Grain> _sand, _snow, _dust;
        private readonly List<HailDrop> _hail = new List<HailDrop>();
        private readonly List<Hit> _hits = new List<Hit>();
        private readonly List<Ring> _ripples = new List<Ring>();
        private float _nextRipple, _nextShake, _shakeUntil;
        private bool _wxBuilt;
        private bool[] _prevSunk;
        private int _prevSunkFloor = -1;
        private float _lastLox, _lastLoy; private bool _hasLast;

        private void BuildWeather()
        {
            _sand = new List<Grain>(); for (int i = 0; i < SandN; i++) _sand.Add(new Grain { x = Rnd() * W, y = Rnd() * H, v = Rr(70, 190), len = 2 + Mathf.Floor(Rnd() * 5), ph = Rnd() * 6.28f });
            _snow = new List<Grain>(); for (int i = 0; i < SnowN; i++) _snow.Add(new Grain { x = Rnd() * W, y = Rnd() * H, v = Rr(14, 34), ph = Rnd() * 6.28f, amp = Rr(2, 7), big = Rnd() < 0.18f });
            _dust = new List<Grain>(); for (int i = 0; i < DustN; i++) _dust.Add(new Grain { x = Rnd() * W, y = Rnd() * H, v = Rr(8, 22), ph = Rnd() * 6.28f, big = Rnd() < 0.25f });
            _wxBuilt = true;
        }

        /// <summary>天候の演出を出すか: 前線が届いてから (嵐の層は嵐が来てから・2026-11-13)。 演出は画面全体 (嵐の中だけに絞らない・仮置き)。</summary>
        private static bool On(FreeMapSim sim, WeatherKind k) => sim.Weather == k && (sim.StormMode ? sim.StormPhase >= 1 : !double.IsNegativeInfinity(sim.Front));

        /// <summary>ピクセルの輪: 2×2 の四角をおきに並べた破線の輪。 半径は 3 dot 刻みで段階的に、 位置は 2 dot の格子に合わせる。</summary>
        private void BlockRing(float cx0, float cy0, float rx, float ry, Color32 col)
        {
            const int B = 2;
            float qx = Mathf.Max(B, Mathf.Round(rx / 3) * 3), qy = Mathf.Max(1, Mathf.Round(ry / 3) * 3);
            int n = Mathf.Max(8, Mathf.CeilToInt(Mathf.PI * (qx + qy) / (B * 2)));
            int lx = int.MinValue, ly = int.MinValue, k = 0;
            for (int i = 0; i < n; i++)
            {
                float a = (float)i / n * 6.2832f;
                int x = Mathf.RoundToInt((cx0 + Mathf.Cos(a) * qx) / B) * B, y = Mathf.RoundToInt((cy0 + Mathf.Sin(a) * qy) / B) * B;
                if (x == lx && y == ly) continue;
                lx = x; ly = y;
                if ((k++ & 1) == 0) RectChart(x, y, B, B, col);
            }
        }

        private void WeatherFx(FreeMapSim sim, float dt)
        {
            if (!_wxBuilt) BuildWeather();
            float tNow = _now * 1000f, t = _now;

            // 粒は地図に固定: 視点を動かしたぶん粒も動かし、 画面にくっついてこないようにする (視点が大きく飛んだ時は、 ずらさない)
            if (_hasLast)
            {
                float cdx = _lox - _lastLox, cdy = _loy - _lastLoy;
                if ((cdx != 0 || cdy != 0) && Mathf.Abs(cdx) < 120 && Mathf.Abs(cdy) < 120)
                {
                    ShiftGrains(_sand, cdx, cdy);
                    ShiftGrains(_snow, cdx, cdy);
                    ShiftGrains(_dust, cdx, cdy);
                    for (int i = 0; i < _hail.Count; i++) { var h = _hail[i]; h.x += cdx; h.y += cdy; h.gy += cdy; _hail[i] = h; }
                    for (int i = 0; i < _hits.Count; i++) { var h = _hits[i]; h.x += cdx; h.y += cdy; _hits[i] = h; }
                }
            }
            _lastLox = _lox; _lastLoy = _loy; _hasLast = true;

            // 沈んだ点の合図: 沈んだ瞬間に、 その場所へ三重の波紋
            if (_prevSunkFloor != sim.Floor || _prevSunk == null || _prevSunk.Length != sim.Layout.Count)
            {
                _prevSunk = new bool[sim.Layout.Count]; for (int i = 0; i < _prevSunk.Length; i++) _prevSunk[i] = sim.IsSunk(i); _prevSunkFloor = sim.Floor;
            }
            else
                for (int i = 0; i < _prevSunk.Length; i++)
                    if (sim.IsSunk(i) && !_prevSunk[i])
                    {
                        _prevSunk[i] = true;
                        var d = Sp(sim.Layout.pos[i]);
                        for (int k = 0; k < 3; k++) _ripples.Add(new Ring { t0 = tNow + k * 220, x = d.x - _lox, y = d.y - _loy, reach = 30 + k * 6 });
                    }

            if (On(sim, WeatherKind.Fog)) Fog(tNow);

            // 旧〈沈む静寂〉の波紋は 2026-11-09 に天候ごと削除

            if (On(sim, WeatherKind.Sand))
            {
                for (int i = 0; i < _sand.Count; i++)
                {
                    var p = _sand[i]; p.x += p.v * dt; if (p.x > W) { p.x = -p.len; p.y = Rnd() * H; }
                    _sand[i] = p;
                    int y = Mathf.FloorToInt(p.y + Mathf.Sin(t * 2 + p.ph) * 0.6f);
                    RectChart(Mathf.FloorToInt(p.x), y, (int)p.len, 1, p.len > 3 ? InkMid : InkDim);
                }
            }

            if (On(sim, WeatherKind.Snow))
            {
                var col = Mix(InkRed, InkHi, 0.42f);
                for (int i = 0; i < _snow.Count; i++)
                {
                    var p = _snow[i]; p.y += p.v * dt; if (p.y > H + 2) { p.y = -2; p.x = Rnd() * W; }
                    _snow[i] = p;
                    int x = Mathf.FloorToInt(p.x + Mathf.Sin(t * 0.7f + p.ph) * p.amp);
                    RectChart(x, Mathf.FloorToInt(p.y), p.big ? 2 : 1, p.big ? 2 : 1, col);
                }
            }

            if (On(sim, WeatherKind.Hail))
            {
                if (Rnd() < HailRate * dt) _hail.Add(new HailDrop { x = Rnd() * W, y = -4, vy = Rr(150, 215), vx = Rr(24, 46), gy = Rr(H * 0.2f, H * 0.97f) });
                for (int i = 0; i < _hail.Count; i++)
                {
                    var h = _hail[i]; h.x += h.vx * dt; h.y += h.vy * dt;
                    if (h.y >= h.gy) { h.dead = true; _hits.Add(new Hit { x = h.x, y = h.gy, t0 = tNow }); _hail[i] = h; continue; }
                    _hail[i] = h;
                    RectChart(Mathf.FloorToInt(h.x - h.vx * 0.03f), Mathf.FloorToInt(h.y - h.vy * 0.03f), 1, 2, InkDim);
                    RectChart(Mathf.FloorToInt(h.x), Mathf.FloorToInt(h.y), 2, 2, InkHot);
                }
                _hail.RemoveAll(h => h.dead);
                foreach (var h in _hits)
                {
                    float u = (tNow - h.t0) / 220f; if (u >= 1) continue;
                    int r = 1 + Mathf.FloorToInt(u * 3); var col = u < 0.5f ? InkHi : InkMid; int hx = Mathf.FloorToInt(h.x), hy = Mathf.FloorToInt(h.y);
                    PutChart(hx - r, hy, col); PutChart(hx + r, hy, col); PutChart(hx, hy - r, col); PutChart(hx, hy + r, col); PutChart(hx + r, hy - r, col); PutChart(hx - r, hy - r, col);
                }
                _hits.RemoveAll(h => tNow - h.t0 >= 220);
            }
            else { _hail.Clear(); _hits.Clear(); }

            if (On(sim, WeatherKind.Crumble))
            {
                var col = Mix(_lc.landE, InkHi, 0.55f);
                for (int i = 0; i < _dust.Count; i++)
                {
                    var p = _dust[i]; p.y += p.v * dt; if (p.y > H + 2) { p.y = -2; p.x = Rnd() * W; }
                    _dust[i] = p;
                    RectChart(Mathf.FloorToInt(p.x + Mathf.Sin(t * 0.9f + p.ph) * 3), Mathf.FloorToInt(p.y), p.big ? 2 : 1, 1, col);
                }
                if (_nextShake == 0) _nextShake = tNow + Rr(3800, 6200);
                if (tNow >= _nextShake) { _shakeUntil = tNow + ShakeMs; _nextShake = tNow + Rr(3800, 6200); }
            }
            else { _shakeUntil = 0; _nextShake = 0; }
            if (tNow >= _shakeUntil) ShakeDots = Vector2.zero;
            else { int k = Mathf.FloorToInt(tNow / 55f); ShakeDots = new Vector2(k % 2 == 1 ? 1 : -1, (k >> 1) % 2 == 1 ? 1 : 0); }

            if (On(sim, WeatherKind.Sink))
            {
                if (tNow >= _nextRipple) { _ripples.Add(new Ring { t0 = tNow, x = Rnd() * W - _lox, y = H * 0.18f + Rnd() * H * 0.8f - _loy, reach = RippleReach }); _nextRipple = tNow + RippleEveryMs; }
            }
            foreach (var r in _ripples)
            {
                float u = (tNow - r.t0) / RippleLifeMs; if (u < 0 || u >= 1) continue;
                float x = r.x + _lox, y = r.y + _loy, rr0 = 2 + Mathf.Floor(u * 8) / 8 * r.reach;
                BlockRing(x, y, rr0, rr0 * 0.5f, u < 0.5f ? InkMid : _lc.landE);
                if (u > 0.25f) BlockRing(x, y, rr0 * 0.55f, rr0 * 0.28f, u < 0.6f ? _lc.landE : _lc.grid);
                if (u < 0.12f) RectChart(Mathf.RoundToInt(x), Mathf.RoundToInt(y), 2, 2, InkHi);
            }
            _ripples.RemoveAll(r => tNow - r.t0 >= RippleLifeMs);
        }

        private static void ShiftGrains(List<Grain> arr, float cdx, float cdy)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                var p = arr[i];
                float nx = p.x + cdx; if (nx < 0f) nx += W; else if (nx >= W) nx -= W;
                float ny = p.y + cdy; if (ny < 0f) ny += H; else if (ny >= H) ny -= H;
                p.x = nx; p.y = ny;
                arr[i] = p;
            }
        }

        private static float[] _fogLvLut;
        private const int FogLutShift = 4;
        private const int FogLutMaxIdx = ((int)(FogOuter * FogOuter) >> FogLutShift) + 1;

        private static void EnsureFogLut()
        {
            if (_fogLvLut != null) return;
            _fogLvLut = new float[FogLutMaxIdx + 1];
            float invSpan = 1f / (FogOuter - FogInner);
            for (int i = 0; i <= FogLutMaxIdx; i++)
            {
                float r = Mathf.Sqrt((i << FogLutShift) + 8f);
                if (r <= FogInner) { _fogLvLut[i] = 0f; continue; }
                float t = Mathf.Min(1f, (r - FogInner) * invSpan);
                _fogLvLut[i] = t * t * (3f - 2f * t) * FogMax * 16f - 0.5f;
            }
        }

        /// <summary>霧: 自艦から離れるほど濃くなる、 ゆっくり流れる点のかすみ (ディザ・古地図内枠にクリップ・LUT で Sqrt 廃止)。</summary>
        private void Fog(float tNow)
        {
            EnsureFogLut();
            var col = Mix(_lc.fill2, _lc.landE, 0.85f);
            int sh = Mathf.FloorToInt(tNow / 1000f * FogDrift);
            int shY = sh >> 1;
            float cx0 = _me.x, cy0 = _me.y;
            int bx = -(int)_lox, by = -(int)_loy;           // 視点の動き (模様を地図に固定する)
            const float Inner2 = FogInner * FogInner;
            const float Outer2 = FogOuter * FogOuter;
            const float MaxLv = FogMax * 16f - 0.5f;
            var lut = _fogLvLut;
            var dst = _buf;
            var bayer = Bayer;

            for (int y = ChartMinY; y <= ChartMaxY; y++)
            {
                float dy = y - cy0, dy2 = dy * dy;
                int dstRow = (H - 1 - y) * W;
                int bRow = ((y - by + shY) & 3) * 4;
                int skipL = W, skipR = -1;
                if (dy2 < Inner2)
                {
                    float half = Mathf.Sqrt(Inner2 - dy2);
                    skipL = Mathf.Max(ChartMinX, Mathf.CeilToInt(cx0 - half));
                    skipR = Mathf.Min(ChartMaxX, Mathf.FloorToInt(cx0 + half));
                }

                int x = ChartMinX;
                while (x <= ChartMaxX)
                {
                    if (x == skipL && skipL <= skipR) { x = skipR + 1; continue; }
                    float dx = x - cx0, d2 = dx * dx + dy2;
                    if (d2 > Inner2)
                    {
                        float lv = d2 >= Outer2 ? MaxLv : lut[(int)d2 >> FogLutShift];
                        if (lv > bayer[bRow + ((x - bx + sh) & 3)]) dst[dstRow + x] = col;
                    }
                    x++;
                }
            }
        }
    }
}
