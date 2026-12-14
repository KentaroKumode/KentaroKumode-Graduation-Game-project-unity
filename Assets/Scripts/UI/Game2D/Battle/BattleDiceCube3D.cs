using System;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘ダイス用の鋭角 3D 立方体ソフトウェアラスタライザ (イベント 2D ロール v8b / 戦闘ダイス v12 準拠・GC ゼロ)。
    /// <list type="bullet">
    /// <item>透視投影レイキャスト＋面法線 4 段シェーディング＋ベベル稜線ハイライト (+18)＋1px 暗縁取り</item>
    /// <item>前面 1〜9 ピップの幾何投影 (7〜9 ピップの潰れ防止)</item>
    /// <item>大役リーチ (ゾロ目・連番) 時の角軸コマ回転＋歳差フラつきタメ → 正転 +Y 倒れ込み</item>
    /// </list>
    /// </summary>
    public static class BattleDiceCube3D
    {
        public struct Mat3
        {
            public float m00, m01, m02;
            public float m10, m11, m12;
            public float m20, m21, m22;

            public static readonly Mat3 Identity = new Mat3 { m00 = 1f, m11 = 1f, m22 = 1f };

            public Vector3 Mul(Vector3 v) => new Vector3(
                m00 * v.x + m01 * v.y + m02 * v.z,
                m10 * v.x + m11 * v.y + m12 * v.z,
                m20 * v.x + m21 * v.y + m22 * v.z);

            public Vector3 MulTranspose(Vector3 v) => new Vector3(
                m00 * v.x + m10 * v.y + m20 * v.z,
                m01 * v.x + m11 * v.y + m21 * v.z,
                m02 * v.x + m12 * v.y + m22 * v.z);

            public static Mat3 Mul(in Mat3 a, in Mat3 b) => new Mat3
            {
                m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20,
                m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21,
                m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22,
                m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20,
                m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21,
                m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22,
                m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20,
                m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21,
                m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22,
            };

            public static Mat3 AxisAngle(Vector3 axis, float deg)
            {
                axis = axis.normalized;
                float rad = deg * Mathf.Deg2Rad;
                float c = Mathf.Cos(rad), s = Mathf.Sin(rad), omc = 1f - c;
                float x = axis.x, y = axis.y, z = axis.z;
                return new Mat3
                {
                    m00 = c + x * x * omc,     m01 = x * y * omc - z * s, m02 = x * z * omc + y * s,
                    m10 = y * x * omc + z * s, m11 = c + y * y * omc,     m12 = y * z * omc - x * s,
                    m20 = z * x * omc - y * s, m21 = z * y * omc + x * s, m22 = c + z * z * omc,
                };
            }

            public static Mat3 AlignVec(Vector3 vFrom, Vector3 vTo)
            {
                var a = vFrom.normalized; var b = vTo.normalized;
                var c = Vector3.Cross(a, b);
                float s = c.magnitude;
                float d = Vector3.Dot(a, b);
                if (s < 1e-6f) return Identity;
                float k = (1f - d) / (s * s);
                var K = new Mat3 { m01 = -c.z, m02 = c.y, m10 = c.z, m12 = -c.x, m20 = -c.y, m21 = c.x };
                var K2 = Mul(K, K);
                return new Mat3
                {
                    m00 = 1f + K.m00 + K2.m00 * k, m01 = K.m01 + K2.m01 * k,      m02 = K.m02 + K2.m02 * k,
                    m10 = K.m10 + K2.m10 * k,      m11 = 1f + K.m11 + K2.m11 * k, m12 = K.m12 + K2.m12 * k,
                    m20 = K.m20 + K2.m20 * k,      m21 = K.m21 + K2.m21 * k,      m22 = 1f + K.m22 + K2.m22 * k,
                };
            }

            public static Vector4 ToQuat(in Mat3 m)
            {
                float tr = m.m00 + m.m11 + m.m22;
                float w, x, y, z;
                if (tr > 0f)
                {
                    float s = Mathf.Sqrt(tr + 1f) * 2f;
                    w = 0.25f * s; x = (m.m21 - m.m12) / s; y = (m.m02 - m.m20) / s; z = (m.m10 - m.m01) / s;
                }
                else if (m.m00 > m.m11 && m.m00 > m.m22)
                {
                    float s = Mathf.Sqrt(1f + m.m00 - m.m11 - m.m22) * 2f;
                    w = (m.m21 - m.m12) / s; x = 0.25f * s; y = (m.m01 + m.m10) / s; z = (m.m02 + m.m20) / s;
                }
                else if (m.m11 > m.m22)
                {
                    float s = Mathf.Sqrt(1f + m.m11 - m.m00 - m.m22) * 2f;
                    w = (m.m02 - m.m20) / s; x = (m.m01 + m.m10) / s; y = 0.25f * s; z = (m.m12 + m.m21) / s;
                }
                else
                {
                    float s = Mathf.Sqrt(1f + m.m22 - m.m00 - m.m11) * 2f;
                    w = (m.m10 - m.m01) / s; x = (m.m02 + m.m20) / s; y = (m.m12 + m.m21) / s; z = 0.25f * s;
                }
                var q = new Vector4(w, x, y, z);
                return q / Mathf.Max(1e-7f, q.magnitude);
            }

            public static Mat3 FromQuat(Vector4 q)
            {
                float w = q.x, x = q.y, y = q.z, z = q.w;
                return new Mat3
                {
                    m00 = 1f - 2f * (y * y + z * z), m01 = 2f * (x * y - z * w),      m02 = 2f * (x * z + y * w),
                    m10 = 2f * (x * y + z * w),      m11 = 1f - 2f * (x * x + z * z), m12 = 2f * (y * z - x * w),
                    m20 = 2f * (x * z - y * w),      m21 = 2f * (y * z + x * w),      m22 = 1f - 2f * (x * x + y * y),
                };
            }

            public static Mat3 Slerp(in Mat3 a, in Mat3 b, float t)
            {
                var qa = ToQuat(a); var qb = ToQuat(b);
                float dot = Vector4.Dot(qa, qb);
                if (dot < 0f) { qb = -qb; dot = -dot; }
                if (dot > 0.9995f)
                {
                    var q = qa * (1f - t) + qb * t;
                    return FromQuat(q / Mathf.Max(1e-7f, q.magnitude));
                }
                float th0 = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f));
                float s0 = Mathf.Sin(th0);
                float th = th0 * t;
                var qr = (Mathf.Sin(th0 - th) / s0) * qa + (Mathf.Sin(th) / s0) * qb;
                return FromQuat(qr / Mathf.Max(1e-7f, qr.magnitude));
            }
        }

        private const int MaxSz = 60;
        private const float CollapseYaw = 52f;
        private static readonly Vector3 LightDir = new Vector3(-0.34f, -0.56f, -0.75f).normalized;

        private static bool _geoInit;
        public static Mat3 RRest { get { EnsureGeo(); return _rRest; } }
        private static Mat3 _rRest, _rStand;
        private static float _yawMatch, _totalSpinTop;

        private static readonly Color32[] _cubeBuf = new Color32[MaxSz * MaxSz];
        private static readonly sbyte[] _faceIdxBuf = new sbyte[MaxSz * MaxSz];
        private static readonly byte[] _tierBuf = new byte[MaxSz * MaxSz];
        private static readonly byte[] _clsBuf = new byte[MaxSz * MaxSz];
        private static readonly bool[] _alphaTmp = new bool[MaxSz * MaxSz];
        private static readonly byte[][] _faceClsTmp = new byte[6][];
        private static readonly byte[] _faceTierTmp = new byte[6];

        private static void EnsureGeo()
        {
            if (_geoInit) return;
            _geoInit = true;
            // 3D 回転の着地終端を正面 (-Z) へ合わせ、A-3 整数格子着地スプライトへ滑らかに接続する
            _rRest = Mat3.Identity;
            _rStand = Mat3.AlignVec(new Vector3(1f, 1f, 1f), Vector3.up);
            float bestPhi = 0f, bestTr = -99f;
            for (int d10 = 0; d10 < 3600; d10++)
            {
                float phi = d10 * 0.1f;
                var rc = Mat3.Mul(Mat3.AxisAngle(Vector3.up, phi), _rStand);
                float tr = rc.m00 * _rRest.m00 + rc.m10 * _rRest.m10 + rc.m20 * _rRest.m20
                         + rc.m01 * _rRest.m01 + rc.m11 * _rRest.m11 + rc.m21 * _rRest.m21
                         + rc.m02 * _rRest.m02 + rc.m12 * _rRest.m12 + rc.m22 * _rRest.m22;
                if (tr > bestTr) { bestTr = tr; bestPhi = phi; }
            }
            _yawMatch = bestPhi;
            _totalSpinTop = 720f + _yawMatch - CollapseYaw;
        }

        public static void TopSpinPose(float u, float edgePx, float anchorX, float floorY, out Mat3 r, out float cx, out float cy, out float wobDeg)
        {
            EnsureGeo();
            float spinDeg = _totalSpinTop * (1f - Mathf.Pow(1f - u, 1.55f));
            float precRad = 760f * Mathf.Pow(u, 1.06f) * Mathf.Deg2Rad;
            wobDeg = 6f + 20f * Mathf.Pow(u, 1.45f);
            var rSpin = Mat3.AxisAngle(Vector3.up, spinDeg);
            var rWob = Mat3.AxisAngle(new Vector3(Mathf.Cos(precRad), 0f, Mathf.Sin(precRad)), wobDeg);
            r = Mat3.Mul(rWob, Mat3.Mul(rSpin, _rStand));
            var vTip = r.Mul(new Vector3(1f, 1f, 1f) * (edgePx * 0.5f));
            cx = anchorX - vTip.x;
            cy = floorY - vTip.y;
        }

        public static void CollapsePose(float s, in Mat3 rTopEnd, float xTopEnd, float yTopEnd, float targetX, float targetY, out Mat3 r, out float cx, out float cy)
        {
            EnsureGeo();
            float yawS = 1f - Mathf.Pow(1f - s, 1.35f);
            float gs = s * s;
            var rAligned = Mat3.Mul(Mat3.AxisAngle(Vector3.up, CollapseYaw), rTopEnd);
            var rTipped = Mat3.Slerp(rAligned, _rRest, gs);
            r = Mat3.Mul(Mat3.AxisAngle(Vector3.up, -CollapseYaw * (1f - yawS)), rTipped);
            cx = xTopEnd + (targetX - xTopEnd) * gs;
            cy = yTopEnd + (targetY - yTopEnd) * gs;
        }

        /// <summary>静止状態の A-3 2.5D 整数格子ダイス (帯・ドラッグ 22×22＋下厚み 3px / 床 18×18＋下厚み 2px) を描く (GC ゼロ)。</summary>
        public static void DrawSettled(BattleCanvas dst, DiceSkin skin, int faceVal, float edgePx, int centerX, int centerY,
            Color32? flashCol = null, float flashK = 0f, Color32? haloCol = null, float darkMul = 1f)
        {
            if (dst == null || skin == null) return;
            int v = Mathf.Clamp(faceVal, 1, 9);
            int fw = edgePx >= 21.5f ? 22 : 18;
            int th = fw >= 22 ? 3 : 2;
            var sp = skin.SettledA3(v, fw, th);
            int pad = haloCol.HasValue ? 1 : 0;
            int bw = sp.w + pad * 2, bh = sp.h + pad * 2;
            int n = bw * bh;
            if (n > _cubeBuf.Length) return;

            Array.Clear(_cubeBuf, 0, n);
            for (int sy = 0; sy < sp.h; sy++)
            {
                int srcRow = sy * sp.w;
                int dstRow = (sy + pad) * bw + pad;
                for (int sx = 0; sx < sp.w; sx++)
                    _cubeBuf[dstRow + sx] = sp.px[srcRow + sx];
            }

            if (flashCol.HasValue && flashK > 0.01f)
            {
                var fc = flashCol.Value; float ik = 1f - flashK;
                for (int i = 0; i < n; i++)
                {
                    if (_cubeBuf[i].a == 0) continue;
                    var c = _cubeBuf[i];
                    _cubeBuf[i] = new Color32(
                        (byte)Mathf.Clamp(c.r * ik + fc.r * flashK, 0f, 255f),
                        (byte)Mathf.Clamp(c.g * ik + fc.g * flashK, 0f, 255f),
                        (byte)Mathf.Clamp(c.b * ik + fc.b * flashK, 0f, 255f), 255);
                }
            }

            if (haloCol.HasValue)
            {
                var hc = haloCol.Value;
                for (int i = 0; i < n; i++) _alphaTmp[i] = _cubeBuf[i].a > 0;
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
                        if (adj) _cubeBuf[idx] = hc;
                    }
                }
            }

            var fb = dst.FB;
            int x0 = centerX - (bw >> 1), y0 = centerY - (bh >> 1);
            bool dim = darkMul < 0.999f;
            for (int sy = 0; sy < bh; sy++)
            {
                int dy = y0 + sy; if (dy < 0 || dy >= BattleCanvas.H) continue;
                int dstRow = dy * BattleCanvas.W;
                int srcRow = sy * bw;
                for (int sx = 0; sx < bw; sx++)
                {
                    var c = _cubeBuf[srcRow + sx];
                    if (c.a == 0) continue;
                    int dx = x0 + sx; if (dx < 0 || dx >= BattleCanvas.W) continue;
                    fb[dstRow + dx] = dim
                        ? BattleCanvas.Pack((int)(c.r * darkMul), (int)(c.g * darkMul), (int)(c.b * darkMul))
                        : BattleCanvas.Pack(c.r, c.g, c.b);
                }
            }
        }

        /// <summary>任意の回転姿勢 rMat の鋭角 3D 立方体を BattleCanvas へ直接描画する (GC ゼロ)。</summary>
        public static void RenderToCanvas(
            BattleCanvas dst, DiceSkin skin, int[] faceVals, in Mat3 rMat, float edgePx, int sz,
            int centerX, int centerY, Color32? flashCol = null, float flashK = 0f, Color32? haloCol = null, float darkMul = 1f)
        {
            if (dst == null || skin == null || faceVals == null || faceVals.Length < 6) return;
            EnsureGeo();
            if (sz > MaxSz) sz = MaxSz;
            int n = sz * sz;
            Array.Clear(_cubeBuf, 0, n);
            for (int i = 0; i < n; i++) _faceIdxBuf[i] = -1;

            int half = sz >> 1;
            float h = edgePx * 0.5f;
            const float perspDist = 175f;
            var origLocal = rMat.MulTranspose(new Vector3(0f, 0f, -perspDist));

            byte[] plate0 = skin.Cls(0);
            for (int fi = 0; fi < 6; fi++) _faceClsTmp[fi] = fi == 0 ? plate0 : skin.Cls(faceVals[fi]);

            int frontVal = Mathf.Clamp(faceVals[0], 1, 9);
            int[] frontPips = Game2DDiceRoll.Pips[frontVal];
            float pipGrid = frontVal >= 7 ? 0.56f : 0.54f;
            float pipRadSq = (frontVal == 1 ? 2.55f : frontVal >= 7 ? 1.45f : 1.75f) * (edgePx / 18f);
            pipRadSq *= pipRadSq;

            for (int fi = 0; fi < 6; fi++)
            {
                Vector3 nl = fi == 0 ? Vector3.back : fi == 1 ? Vector3.forward : fi == 2 ? Vector3.left : fi == 3 ? Vector3.right : fi == 4 ? Vector3.down : Vector3.up;
                float lam = Vector3.Dot(rMat.Mul(nl), LightDir);
                _faceTierTmp[fi] = lam > 0.65f ? (byte)0 : lam > 0.36f ? (byte)1 : lam > 0.10f ? (byte)2 : (byte)3;
            }

            for (int sy = 0; sy < sz; sy++)
            {
                float py = sy - half + 0.5f;
                int rowOff = sy * sz;
                for (int sx = 0; sx < sz; sx++)
                {
                    float px = sx - half + 0.5f;
                    var dirW = new Vector3(px, py, perspDist).normalized;
                    var dr = rMat.MulTranspose(dirW);

                    float tn = float.NegativeInfinity, tf = float.PositiveInfinity;
                    int ax = -1, sg = 0;
                    bool miss = false;
                    for (int a = 0; a < 3; a++)
                    {
                        float oa = a == 0 ? origLocal.x : a == 1 ? origLocal.y : origLocal.z;
                        float da = a == 0 ? dr.x : a == 1 ? dr.y : dr.z;
                        if (Mathf.Abs(da) < 1e-6f) { if (Mathf.Abs(oa) > h) { miss = true; break; } continue; }
                        float t1 = (-h - oa) / da, t2 = (h - oa) / da;
                        int sgn = -1;
                        if (t1 > t2) { float sw = t1; t1 = t2; t2 = sw; sgn = 1; }
                        if (t1 > tn) { tn = t1; ax = a; sg = sgn; }
                        if (t2 < tf) tf = t2;
                    }
                    if (miss || ax < 0 || tn > tf) continue;

                    Vector3 hitP = origLocal + dr * tn;
                    int fi = ax == 2 ? (sg < 0 ? 0 : 1) : ax == 0 ? (sg < 0 ? 2 : 3) : (sg < 0 ? 4 : 5);
                    float pu = ax == 0 ? hitP.z : hitP.x;
                    float pv = ax == 1 ? hitP.z : hitP.y;
                    int u = Mathf.Clamp((int)((pu + h) / edgePx * 18f), 0, 17);
                    int v = Mathf.Clamp((int)((pv + h) / edgePx * 18f), 0, 17);
                    byte cls = _faceClsTmp[fi][v * 18 + u];

                    if (fi == 0)
                    {
                        for (int pi = 0; pi < frontPips.Length; pi++)
                        {
                            int pk = frontPips[pi];
                            float cxl = ((pk % 3) - 1) * pipGrid * h;
                            float cyl = ((pk / 3) - 1) * pipGrid * h;
                            float ddx = hitP.x - cxl, ddy = hitP.y - cyl;
                            if (ddx * ddx + ddy * ddy <= pipRadSq)
                            {
                                cls = DiceSkin.Pip;
                                if (frontVal <= 6)
                                {
                                    float hx = hitP.x - (cxl + 0.50f), hy = hitP.y - (cyl + 0.50f);
                                    if (hx * hx + hy * hy <= 0.18f) cls = DiceSkin.PipHi;
                                }
                                break;
                            }
                        }
                    }

                    byte tier = _faceTierTmp[fi];
                    bool odd = (((sx >> 1) + (sy >> 1)) & 1) != 0;
                    int idx = rowOff + sx;
                    _faceIdxBuf[idx] = (sbyte)fi;
                    _tierBuf[idx] = tier;
                    _clsBuf[idx] = cls;
                    _cubeBuf[idx] = skin.Color(cls, tier, odd);
                }
            }

            // ベベル稜線ハイライト (+18)
            for (int sy = 0; sy < sz - 1; sy++)
            {
                int row = sy * sz;
                for (int sx = 0; sx < sz - 1; sx++)
                {
                    int idx = row + sx;
                    sbyte fi = _faceIdxBuf[idx];
                    if (fi < 0 || _tierBuf[idx] != 0) continue;
                    byte cls = _clsBuf[idx];
                    if (cls == DiceSkin.Pip || cls == DiceSkin.PipHi) continue;
                    bool ridge = (_faceIdxBuf[idx + 1] >= 0 && _faceIdxBuf[idx + 1] != fi)
                              || (_faceIdxBuf[idx + sz] >= 0 && _faceIdxBuf[idx + sz] != fi);
                    if (!ridge) continue;
                    var c = _cubeBuf[idx];
                    _cubeBuf[idx] = new Color32((byte)Mathf.Min(255, c.r + 18), (byte)Mathf.Min(255, c.g + 18), (byte)Mathf.Min(255, c.b + 18), 255);
                }
            }

            // 1px 暗縁取り (14, 12, 14)
            for (int i = 0; i < n; i++) _alphaTmp[i] = _cubeBuf[i].a > 0;
            var outCol = new Color32(14, 12, 14, 255);
            for (int sy = 0; sy < sz; sy++)
            {
                int row = sy * sz;
                for (int sx = 0; sx < sz; sx++)
                {
                    int idx = row + sx;
                    if (_alphaTmp[idx]) continue;
                    if ((sx > 0 && _alphaTmp[idx - 1]) || (sx + 1 < sz && _alphaTmp[idx + 1])
                        || (sy > 0 && _alphaTmp[idx - sz]) || (sy + 1 < sz && _alphaTmp[idx + sz]))
                        _cubeBuf[idx] = outCol;
                }
            }

            // 着地フラッシュ
            if (flashCol.HasValue && flashK > 0.01f)
            {
                var fc = flashCol.Value; float ik = 1f - flashK;
                for (int i = 0; i < n; i++)
                {
                    if (_cubeBuf[i].a == 0) continue;
                    var c = _cubeBuf[i];
                    _cubeBuf[i] = new Color32(
                        (byte)Mathf.Clamp(c.r * ik + fc.r * flashK, 0f, 255f),
                        (byte)Mathf.Clamp(c.g * ik + fc.g * flashK, 0f, 255f),
                        (byte)Mathf.Clamp(c.b * ik + fc.b * flashK, 0f, 255f), 255);
                }
            }

            // 成立役カラー外周ハロー (8 近傍 1px)
            if (haloCol.HasValue)
            {
                var hc = haloCol.Value;
                for (int i = 0; i < n; i++) _alphaTmp[i] = _cubeBuf[i].a > 0;
                for (int sy = 0; sy < sz; sy++)
                {
                    int row = sy * sz;
                    for (int sx = 0; sx < sz; sx++)
                    {
                        int idx = row + sx;
                        if (_alphaTmp[idx]) continue;
                        bool adj = false;
                        for (int dy = -1; dy <= 1 && !adj; dy++)
                        {
                            int ny = sy + dy; if (ny < 0 || ny >= sz) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = sx + dx; if (nx < 0 || nx >= sz) continue;
                                if (_alphaTmp[ny * sz + nx]) { adj = true; break; }
                            }
                        }
                        if (adj) _cubeBuf[idx] = hc;
                    }
                }
            }

            // BattleCanvas (y=0 が上端) へ転送
            var fb = dst.FB;
            int x0 = centerX - half, y0 = centerY - half;
            bool dim = darkMul < 0.999f;
            for (int sy = 0; sy < sz; sy++)
            {
                int dy = y0 + sy; if (dy < 0 || dy >= BattleCanvas.H) continue;
                int dstRow = dy * BattleCanvas.W;
                int srcRow = sy * sz;
                for (int sx = 0; sx < sz; sx++)
                {
                    var c = _cubeBuf[srcRow + sx];
                    if (c.a == 0) continue;
                    int dx = x0 + sx; if (dx < 0 || dx >= BattleCanvas.W) continue;
                    fb[dstRow + dx] = dim
                        ? BattleCanvas.Pack((int)(c.r * darkMul), (int)(c.g * darkMul), (int)(c.b * darkMul))
                        : BattleCanvas.Pack(c.r, c.g, c.b);
                }
            }
        }

        public static void DrawEllipticalShadow(BattleCanvas c, int cx, int cy, float rx, float ry, float strength)
        {
            if (c == null || strength <= 0.01f) return;
            var fb = c.FB;
            float irx = 1f / Mathf.Max(0.5f, rx), iry = 1f / Mathf.Max(0.5f, ry);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rx - 1f)), x1 = Mathf.Min(BattleCanvas.W - 1, Mathf.CeilToInt(cx + rx + 1f));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ry - 1f)), y1 = Mathf.Min(BattleCanvas.H - 1, Mathf.CeilToInt(cy + ry + 1f));
            float mCore = 1f - strength, mPen = 1f - strength * 0.65f;
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y - cy) * iry; dy *= dy;
                int row = y * BattleCanvas.W;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x - cx) * irx;
                    float d = dx * dx + dy;
                    if (d <= 0.65f)
                    {
                        uint p = fb[row + x];
                        fb[row + x] = BattleCanvas.Pack((int)((p & 255) * mCore), (int)(((p >> 8) & 255) * mCore), (int)(((p >> 16) & 255) * mCore));
                    }
                    else if (d <= 1.0f && ((x + y) & 1) == 0)
                    {
                        uint p = fb[row + x];
                        fb[row + x] = BattleCanvas.Pack((int)((p & 255) * mPen), (int)(((p >> 8) & 255) * mPen), (int)(((p >> 16) & 255) * mPen));
                    }
                }
            }
        }

        public static void DrawViewfinderCorners(BattleCanvas c, int cx, int cy, int hw, int hh, Color32 col, int arm = 6)
        {
            if (c == null) return;
            int x0 = cx - hw, x1 = cx + hw, y0 = cy - hh, y1 = cy + hh;
            DrawSeg(c, x0, y0, x0 + arm, y0, col); DrawSeg(c, x0, y0, x0, y0 + arm, col);
            DrawSeg(c, x1 - arm, y0, x1, y0, col); DrawSeg(c, x1, y0, x1, y0 + arm, col);
            DrawSeg(c, x0, y1, x0 + arm, y1, col); DrawSeg(c, x0, y1 - arm, x0, y1, col);
            DrawSeg(c, x1 - arm, y1, x1, y1, col); DrawSeg(c, x1, y1 - arm, x1, y1, col);
        }

        private static void DrawSeg(BattleCanvas c, int x0, int y0, int x1, int y1, Color32 col)
        {
            uint pc = BattleCanvas.Pack(col.r, col.g, col.b);
            uint sh = BattleCanvas.Pack(10, 8, 6);
            var fb = c.FB;
            for (int y = Mathf.Max(1, y0); y <= Mathf.Min(BattleCanvas.H - 2, y1); y++)
                for (int x = Mathf.Max(1, x0); x <= Mathf.Min(BattleCanvas.W - 2, x1); x++)
                {
                    fb[(y + 1) * BattleCanvas.W + x + 1] = sh;
                    fb[y * BattleCanvas.W + x] = pc;
                }
        }
    }
}
