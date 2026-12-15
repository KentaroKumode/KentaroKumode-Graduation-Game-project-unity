using System;
using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>イベント 2 個振りダイスチェックの判定種別 (event_dieroll_design_plan §1)。</summary>
    public enum EventDieCheckKind
    {
        SumAtLeast, // 計>=N: d1 + d2 >= target
        SumAtMost,  // 計<=N: d1 + d2 <= target
        FaceEquals, // 目=N:  d1 == target || d2 == target
        Doubles,    // 対:    d1 == d2
        AllEven,    // 全偶:  d1 % 2 == 0 && d2 % 2 == 0
        AllOdd,     // 全奇:  d1 % 2 != 0 && d2 % 2 != 0
    }

    /// <summary>選択前内訳カードおよび演出へ渡すダイスチェック仕様。</summary>
    public struct EventDieCheckSpec
    {
        public EventDieCheckKind kind;
        public int target;
        public string dieId;
        public string dieLabel;
        public int[] faces;
        public float chance;
    }

    /// <summary>実行済み 2 個振りダイスロールの確定結果。</summary>
    public struct EventDieCheckResult
    {
        public EventDieCheckSpec spec;
        public int d1;
        public int d2;
        public bool success;
    }

    /// <summary>2 個振り 5 種の厳密確率・当落判定・1 個目確定判定・表示文の純粋ヘルパー。</summary>
    public static class EventDieCheckMath
    {
        public static bool Evaluate(int d1, int d2, EventDieCheckKind kind, int target)
        {
            switch (kind)
            {
                case EventDieCheckKind.SumAtLeast: return d1 + d2 >= target;
                case EventDieCheckKind.SumAtMost:  return d1 + d2 <= target;
                case EventDieCheckKind.FaceEquals: return d1 == target || d2 == target;
                case EventDieCheckKind.Doubles:    return d1 == d2;
                case EventDieCheckKind.AllEven:    return (d1 & 1) == 0 && (d2 & 1) == 0;
                case EventDieCheckKind.AllOdd:     return (d1 & 1) != 0 && (d2 & 1) != 0;
                default:                           return false;
            }
        }

        public static float Chance(int[] faces, EventDieCheckKind kind, int target)
        {
            if (faces == null || faces.Length == 0) return 0f;
            int n = faces.Length, ok = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    if (Evaluate(faces[i], faces[j], kind, target)) ok++;
            return (float)ok / (n * n);
        }

        /// <summary>1 個目の出目 d1 の時点で、2 個目がどの面でも成否が既に確定しているか。
        /// false のときだけ 2 個目のコマ回転タメ演出を発動する。</summary>
        public static bool DecidedAfterFirst(int d1, int[] faces, EventDieCheckKind kind, int target)
        {
            if (faces == null || faces.Length == 0) return true;
            bool first = Evaluate(d1, faces[0], kind, target);
            for (int i = 1; i < faces.Length; i++)
                if (Evaluate(d1, faces[i], kind, target) != first) return false;
            return true;
        }

        /// <summary>内訳カードの面ミニタイル用グレード (2=強有利/金点灯, 1=補助/通常, 0=不利/暗)。</summary>
        public static byte[] FaceGrades(int[] faces, EventDieCheckKind kind, int target)
        {
            if (faces == null || faces.Length == 0) return Array.Empty<byte>();
            int n = faces.Length;
            var grades = new byte[n];
            switch (kind)
            {
                case EventDieCheckKind.FaceEquals:
                    for (int i = 0; i < n; i++) grades[i] = faces[i] == target ? (byte)2 : (byte)0;
                    return grades;
                case EventDieCheckKind.AllEven:
                    for (int i = 0; i < n; i++) grades[i] = (faces[i] & 1) == 0 ? (byte)2 : (byte)0;
                    return grades;
                case EventDieCheckKind.AllOdd:
                    for (int i = 0; i < n; i++) grades[i] = (faces[i] & 1) != 0 ? (byte)2 : (byte)0;
                    return grades;
                case EventDieCheckKind.Doubles:
                    for (int i = 0; i < n; i++)
                    {
                        int dup = 0;
                        for (int j = 0; j < n; j++) if (faces[j] == faces[i]) dup++;
                        grades[i] = dup >= 2 ? (byte)2 : (byte)1;
                    }
                    return grades;
                default:
                    for (int i = 0; i < n; i++)
                    {
                        int ok = 0;
                        for (int j = 0; j < n; j++) if (Evaluate(faces[i], faces[j], kind, target)) ok++;
                        float p = (float)ok / n;
                        grades[i] = p >= 0.65f ? (byte)2 : p > 0f ? (byte)1 : (byte)0;
                    }
                    return grades;
            }
        }

        public static string ConditionTag(EventDieCheckKind kind, int target)
        {
            switch (kind)
            {
                case EventDieCheckKind.SumAtLeast: return $"[高出目] 合計 {target} 以上";
                case EventDieCheckKind.SumAtMost:  return $"[低出目] 合計 {target} 以下";
                case EventDieCheckKind.FaceEquals: return $"[特定目] 出目 {target} を出す";
                case EventDieCheckKind.Doubles:    return "[ゾロ目] 同じ目を揃える";
                case EventDieCheckKind.AllEven:    return "[偶奇揃い] 2個とも偶数";
                case EventDieCheckKind.AllOdd:     return "[偶奇揃い] 2個とも奇数";
                default:                           return "ダイス判定";
            }
        }

        public static string HeaderTarget(EventDieCheckKind kind, int target)
        {
            switch (kind)
            {
                case EventDieCheckKind.SumAtLeast: return $"目標：合計 {target} 以上";
                case EventDieCheckKind.SumAtMost:  return $"目標：合計 {target} 以下";
                case EventDieCheckKind.FaceEquals: return $"目標：出目 {target}";
                case EventDieCheckKind.Doubles:    return "目標：ゾロ目（対）";
                case EventDieCheckKind.AllEven:    return "目標：2個とも偶数";
                case EventDieCheckKind.AllOdd:     return "目標：2個とも奇数";
                default:                           return "";
            }
        }

        public static string HeaderShortTarget(EventDieCheckKind kind, int target)
        {
            switch (kind)
            {
                case EventDieCheckKind.SumAtLeast: return $"目標 {target}+";
                case EventDieCheckKind.SumAtMost:  return $"目標 {target}以下";
                case EventDieCheckKind.FaceEquals: return $"目標 目={target}";
                case EventDieCheckKind.Doubles:    return "目標 ゾロ目";
                case EventDieCheckKind.AllEven:    return "目標 全偶";
                case EventDieCheckKind.AllOdd:     return "目標 全奇";
                default:                           return "";
            }
        }

        public static string TameHintAfterFirst(int d1, EventDieCheckKind kind, int target)
        {
            switch (kind)
            {
                case EventDieCheckKind.SumAtLeast: return $"あと {Mathf.Max(1, target - d1)} 以上で成功";
                case EventDieCheckKind.SumAtMost:  return $"あと {Mathf.Max(0, target - d1)} 以下で成功";
                case EventDieCheckKind.FaceEquals: return $"次で {target} を出せば成功";
                case EventDieCheckKind.Doubles:    return $"次も {d1} で成功";
                case EventDieCheckKind.AllEven:    return "次も偶数で成功";
                case EventDieCheckKind.AllOdd:     return "次も奇数で成功";
                default:                           return "";
            }
        }

        public static string SettledHeaderLeft(EventDieCheckKind kind, int d1, int d2)
        {
            if (kind == EventDieCheckKind.SumAtLeast || kind == EventDieCheckKind.SumAtMost)
                return $"合計 {d1 + d2}（{d1}・{d2}）";
            return $"出目 {d1}・{d2}";
        }
    }

    /// <summary>
    /// イベント 2 個振りダイスロール v8b 演出 (承認済みモック gen_event_dieroll_mock_v8b.py の 1:1 移植):
    /// - 選択前内訳カード (高さ 62px・赤褐色アクセント・2x 確率・面ミニタイル・0% 明示)
    /// - 3D 鋭角立方体 2 個 (Game2DDiceSkins 20 種・1〜9 ピップ)
    /// - 左ダイス 2 バウンド 2.5 回転タンブル → 右ダイス角軸コマ回転＋歳差フラつきタメ (未確定時のみ) → 正転 +Y 倒れ込み → 着地同時 0 遅延判定
    /// - 成功: 加算スクリーン翡翠光リーク＋ソフトボケ＋上昇「成 功」
    /// - 失敗: 減算暗紅影侵食＋微脱彩 (ボケなし・ハイライトなし)＋沈降「失 敗」
    /// </summary>
    public sealed class EventDieCheckOverlay
    {
        public const int BreakdownCardH = 62;

        // ── パレット (gen_event_dieroll_mock_v7.py 厳密準拠) ──
        public static readonly Color32 ChkFill      = new Color32(46, 20, 16, 255);
        public static readonly Color32 ChkSelFill   = new Color32(92, 34, 24, 255);
        public static readonly Color32 ChkBorder    = new Color32(182, 96, 72, 255);
        public static readonly Color32 ChkBorderSel = new Color32(244, 176, 110, 255);
        public static readonly Color32 ChkBar       = new Color32(252, 184, 124, 255);
        public static readonly Color32 ChkCardFill  = new Color32(18, 12, 10, 255);
        private static readonly Color32 Ink         = new Color32(232, 220, 196, 255);
        private static readonly Color32 Rim         = new Color32(9, 6, 4, 255);
        private static readonly Color32 Dim         = new Color32(162, 146, 122, 255);
        private static readonly Color32 SelBar      = new Color32(255, 246, 214, 255);

        public static readonly Color32 SucCore = new Color32(226, 255, 242, 255);
        public static readonly Color32 SucHi   = new Color32(114, 232, 180, 255);
        public static readonly Color32 SucMid  = new Color32(42, 172, 126, 255);
        public static readonly Color32 SucDeep = new Color32(18, 88, 68, 255);
        public static readonly Color32 SucDark = new Color32(8, 22, 18, 255);

        public static readonly Color32 FaiTextTop = new Color32(218, 132, 118, 255);
        public static readonly Color32 FaiTextBot = new Color32(166, 62, 56, 255);
        public static readonly Color32 FaiLine    = new Color32(150, 52, 48, 255);
        public static readonly Color32 FaiStain   = new Color32(98, 22, 24, 255);
        public static readonly Color32 FaiShade   = new Color32(18, 7, 8, 255);
        public static readonly Color32 FaiLog     = new Color32(216, 102, 92, 255);

        private static readonly Color32 WarnPct   = new Color32(242, 178, 86, 255);
        private static readonly Color32 TileHiBg  = new Color32(76, 56, 22, 255);
        private static readonly Color32 TileMidBg = new Color32(44, 34, 20, 255);
        private static readonly Color32 TileLoBg  = new Color32(24, 18, 15, 255);
        private static readonly Color32 TileLoBd  = new Color32(70, 58, 46, 255);
        private static readonly Color32 TileLoFg  = new Color32(112, 100, 86, 255);
        private static readonly Color32 CardDiv   = new Color32(72, 54, 40, 255);

        // 4×4 ベイヤーディザ行列 (0..15/16・2×2 ブロック座標 bx, by で評価)
        private static readonly float[] Bayer4 =
        {
             0f / 16f,  8f / 16f,  2f / 16f, 10f / 16f,
            12f / 16f,  4f / 16f, 14f / 16f,  6f / 16f,
             3f / 16f, 11f / 16f,  1f / 16f,  9f / 16f,
            15f / 16f,  7f / 16f, 13f / 16f,  5f / 16f,
        };

        private static float BayerAt(int x, int y) => Bayer4[((y & 3) << 2) | (x & 3)];

        // ── 3×3 回転行列 (スクリーン右=+X, 下=+Y, 奥=+Z: gen_event_dieroll_mock_v8b.py と完全一致) ──
        private struct Mat3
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

        // ── 静的幾何＆厳密 2×2 (240×135) 周辺ポケットキャッシュ ──
        private const int W = EventLayout.ScreenW, H = EventLayout.ScreenH;
        private const int HalfW = W / 2, HalfH = H / 2;
        private const int Cx = 240, Tx1 = 208, Tx2 = 272, Ty = 84, FloorY = 104;
        private const float CollapseYaw = 52f;
        private const float Fps = 25f;
        private static readonly Vector3 LightDir = new Vector3(-0.34f, -0.56f, -0.75f).normalized;

        private static bool _geoInit;
        private static Mat3 _rRest, _rStand, _rTopStart, _rTopEnd;
        private static float _yawMatch, _totalSpinTop;
        private static float _xTopStart, _yTopStart, _xTopEnd, _yTopEnd;
        private static float[] _sucFieldHalf, _faiFieldHalf;

        private static void EnsureStaticTables()
        {
            if (_geoInit) return;
            _geoInit = true;
            // 3D ベベル回転の着地終端を -11° へ合わせ、B-1 + S-B 着地スプライト (底厚み 4px) へ滑らかに接続する
            _rRest = Mat3.AxisAngle(Vector3.right, -11f);
            _rStand = Mat3.AlignVec(new Vector3(1f, 1f, 1f), Vector3.up);
            float bestPhi = 0f, bestTr = -99f;
            for (int d10 = 0; d10 < 3600; d10++)
            {
                float phi = d10 * 0.1f;
                var rc = Mat3.Mul(Mat3.AxisAngle(Vector3.up, phi), _rStand);
                // trace(rc^T * _rRest)
                float tr = rc.m00 * _rRest.m00 + rc.m10 * _rRest.m10 + rc.m20 * _rRest.m20
                         + rc.m01 * _rRest.m01 + rc.m11 * _rRest.m11 + rc.m21 * _rRest.m21
                         + rc.m02 * _rRest.m02 + rc.m12 * _rRest.m12 + rc.m22 * _rRest.m22;
                if (tr > bestTr) { bestTr = tr; bestPhi = phi; }
            }
            _yawMatch = bestPhi;
            _totalSpinTop = 720f + _yawMatch - CollapseYaw;
            TopSpinPose(0f, 26.5f, out _rTopStart, out _xTopStart, out _yTopStart, out _);
            TopSpinPose(1f, 27.2f, out _rTopEnd, out _xTopEnd, out _yTopEnd, out _);

            _sucFieldHalf = BuildAtmosphereFieldHalf(
                240f, 108f, 206f, 128f, 0.68f, 0.40f, 0.22f, 0.78f,
                new (float lx, float ly, float rx, float ry, float rot, float st)[]
                {
                    (448f, 238f, 162f,  80f,  0.22f, 0.72f),
                    (464f, 110f,  94f, 102f, -0.18f, 0.42f),
                    ( 32f,  42f, 128f,  68f,  0.34f, 0.48f),
                    ( 54f, 256f,  96f,  44f, -0.15f, 0.28f),
                });
            _faiFieldHalf = BuildAtmosphereFieldHalf(
                240f, 104f, 196f, 120f, 0.60f, 0.44f, 0.28f, 0.72f,
                new (float lx, float ly, float rx, float ry, float rot, float st)[]
                {
                    ( 42f, 240f, 178f, 92f, -0.22f, 0.86f),
                    (190f, 268f, 155f, 44f,  0.08f, 0.56f),
                    (454f,  42f, 146f, 82f, -0.30f, 0.66f),
                    (442f, 258f, 108f, 48f,  0.18f, 0.38f),
                });
        }

        private static float[] BuildAtmosphereFieldHalf(
            float cx, float cy, float grx, float gry, float gMin, float gSpan, float baseW, float gateW,
            (float lx, float ly, float rx, float ry, float rot, float st)[] pockets)
        {
            var f = new float[HalfW * HalfH];
            var ca = new float[pockets.Length];
            var sa = new float[pockets.Length];
            for (int i = 0; i < pockets.Length; i++) { ca[i] = Mathf.Cos(pockets[i].rot); sa[i] = Mathf.Sin(pockets[i].rot); }
            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                float ny = (fy - cy) / gry;
                int row = by * HalfW;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float fx = bx * 2f + 1f;
                    float nx = (fx - cx) / grx;
                    float pg = Mathf.Clamp01((Mathf.Sqrt(nx * nx + ny * ny) - gMin) / gSpan);
                    pg = Mathf.Pow(pg, 1.25f);
                    float best = 0f;
                    for (int i = 0; i < pockets.Length; i++)
                    {
                        float dx = fx - pockets[i].lx, dy = fy - pockets[i].ly;
                        float ux = (dx * ca[i] - dy * sa[i]) / pockets[i].rx;
                        float uy = (dx * sa[i] + dy * ca[i]) / pockets[i].ry;
                        float r2 = ux * ux + uy * uy;
                        if (r2 > 1.6f) continue;
                        float th = Mathf.Atan2(uy, ux);
                        float rip = 1f + 0.11f * Mathf.Sin(2f * th + 0.7f) + 0.07f * Mathf.Cos(3f * th - 0.4f);
                        float d = Mathf.Sqrt(r2) / rip;
                        if (d < 1f)
                        {
                            float v = Mathf.Pow(1f - d, 1.38f) * pockets[i].st;
                            if (v > best) best = v;
                        }
                    }
                    f[row + bx] = best * (baseW + gateW * pg);
                }
            }
            return f;
        }

        private static void TopSpinPose(float u, float edgePx, out Mat3 r, out float cx, out float cy, out float wobDeg)
        {
            float spinDeg = _totalSpinTop * (1f - Mathf.Pow(1f - u, 1.55f));
            float precRad = 760f * Mathf.Pow(u, 1.06f) * Mathf.Deg2Rad;
            wobDeg = 6f + 20f * Mathf.Pow(u, 1.45f);
            var rSpin = Mat3.AxisAngle(Vector3.up, spinDeg);
            var rWob = Mat3.AxisAngle(new Vector3(Mathf.Cos(precRad), 0f, Mathf.Sin(precRad)), wobDeg);
            r = Mat3.Mul(rWob, Mat3.Mul(rSpin, _rStand));
            var vTip = r.Mul(new Vector3(1f, 1f, 1f) * (edgePx * 0.5f));
            cx = Tx2 - vTip.x;
            cy = FloorY - vTip.y;
        }

        private static void CollapsePose(float s, out Mat3 r, out float cx, out float cy)
        {
            float yawS = 1f - Mathf.Pow(1f - s, 1.35f);
            float gs = s * s;
            var rAligned = Mat3.Mul(Mat3.AxisAngle(Vector3.up, CollapseYaw), _rTopEnd);
            var rTipped = Mat3.Slerp(rAligned, _rRest, gs);
            r = Mat3.Mul(Mat3.AxisAngle(Vector3.up, -CollapseYaw * (1f - yawS)), rTipped);
            cx = _xTopEnd + (Tx2 - _xTopEnd) * gs;
            cy = _yTopEnd + (Ty - _yTopEnd) * gs;
        }

        // ── 再生状態 ──
        private bool _active;
        private bool _needsTame;
        private EventDieCheckResult _res;
        private readonly int[] _faces1 = new int[6], _faces2 = new int[6];
        private float _elapsed;
        private int _lastFrame = -1;
        private int _verdictFrame = 60;
        private bool _sfxDie1, _sfxTame, _sfxVerdict;

        // 3D ベベルキューブ描画用再利用バッファ (68×68・GC ゼロ)
        private const int MaxCubeSz = 68;
        private readonly Color32[] _cubeBuf = new Color32[MaxCubeSz * MaxCubeSz];
        private readonly bool[] _alphaTmp = new bool[MaxCubeSz * MaxCubeSz];
        private readonly float[] _dSlabTmp = new float[13];
        private readonly float[] _origDotTmp = new float[13];
        private readonly Color32[] _slabColTmp = new Color32[26];
        private readonly float[] _faceNzTmp = new float[6];
        private readonly float[] _faceLamTmp = new float[6];

        public bool IsActive => _active;
        public bool IsRolling => _active && CurrentFrame() < _verdictFrame;
        public bool HasReachedVerdict => _active && CurrentFrame() >= _verdictFrame;
        public EventDieCheckResult CurrentResult => _res;

        /// <summary>新規ダイスチェック演出を開始する (v8b タイムライン: 実ゲームでは確認直後の f=14 から開始)。</summary>
        public void Begin(EventDieCheckResult res)
        {
            EnsureStaticTables();
            _res = res;
            _active = true;
            _elapsed = 0f;
            _lastFrame = -1;
            _sfxDie1 = _sfxTame = _sfxVerdict = false;
            _needsTame = !EventDieCheckMath.DecidedAfterFirst(res.d1, res.spec.faces, res.spec.kind, res.spec.target);
            _verdictFrame = _needsTame ? 60 : 42;
            FillSideFaces(_faces1, res.d1, res.spec.faces, 17);
            FillSideFaces(_faces2, res.d2, res.spec.faces, 31);
            Game2DSfx.DiceRoll();
        }

        public void Clear()
        {
            _active = false;
            _lastFrame = -1;
        }

        /// <summary>ロール中にクリック／Enter で即座に着地・判定フレームへスキップする。</summary>
        public bool SkipToVerdict()
        {
            if (!IsRolling) return false;
            _elapsed = (_verdictFrame - 14) / Fps;
            _lastFrame = -1;
            PlayVerdictSfxOnce();
            return true;
        }

        /// <summary>毎フレーム呼ぶ。再描画が必要なとき true。</summary>
        public bool Tick(float dt)
        {
            if (!_active) return false;
            int prev = CurrentFrame();
            _elapsed += Mathf.Min(0.05f, dt);
            int cur = CurrentFrame();
            if (!_sfxDie1 && cur >= 36) { _sfxDie1 = true; Game2DSfx.Play("ui_click"); }
            if (_needsTame && !_sfxTame && cur >= 34) { _sfxTame = true; Game2DSfx.Play("ui_hover", 0.85f); }
            if (cur >= _verdictFrame) PlayVerdictSfxOnce();

            // 判定後 1.6 秒 (40 コマ) 以降は静止保持 (成功時の微漂いも完了)
            int endAnimFrame = _verdictFrame + 40;
            if (cur > endAnimFrame && _lastFrame >= endAnimFrame) return false;
            if (cur != _lastFrame || prev != cur)
            {
                _lastFrame = Mathf.Min(cur, endAnimFrame);
                return true;
            }
            return false;
        }

        private void PlayVerdictSfxOnce()
        {
            if (_sfxVerdict) return;
            _sfxVerdict = true;
            if (_res.success) Game2DSfx.PlayOrFallback("event_die_success", "ui_confirm");
            else if (Game2DSfx.HasClip("event_die_fail")) Game2DSfx.Play("event_die_fail");
            else Game2DSfx.Error();
        }

        private int CurrentFrame() => 14 + Mathf.FloorToInt(_elapsed * Fps);

        private static void FillSideFaces(int[] dst, int frontVal, int[] pool, int seedOffset)
        {
            dst[0] = Mathf.Clamp(frontVal, 1, 9);
            int n = pool != null && pool.Length > 0 ? pool.Length : 6;
            for (int k = 1; k < 6; k++)
            {
                int idx = (k * 7 + seedOffset + frontVal) % n;
                int v = pool != null && pool.Length > 0 ? pool[idx] : (idx + 1);
                if (v == frontVal && n > 1) v = pool != null && pool.Length > 0 ? pool[(idx + 1) % n] : ((idx + 1) % 6 + 1);
                dst[k] = Mathf.Clamp(v, 1, 9);
            }
        }

        /// <summary>現在の演出フレームを EventScreenView の KitPix へ重ね描きする。</summary>
        public void Draw(KitPix p)
        {
            if (!_active || p == null || p.w != W || p.h != H) return;
            EnsureStaticTables();
            int f = CurrentFrame();
            int vf = _verdictFrame;
            bool suc = _res.success;
            var skin = Game2DDiceSkins.Of(_res.spec.dieId);

            // 1. コマ回転タメ中の集中ビネット＋スポットライト (f=36..59, タメあり時のみ)
            if (_needsTame && f >= 36 && f < vf)
            {
                float tIn = Mathf.Clamp01((f - 35) / 4f);
                float tOut = f <= vf - 3 ? 1f : Mathf.Clamp01(1f - (f - (vf - 3)) / 2.5f);
                ApplyTensionFocusVignette(p, Tx2, Ty - 4, tIn * tOut);
            }

            // 2. 着地同時 (f >= vf, 0 遅延) 周辺雰囲気エフェクト
            if (f >= vf)
            {
                float vt = (f - vf) / 7f;
                float atmoI = vt < 1f
                    ? 0.30f + 0.80f * (1f - Mathf.Pow(1f - vt, 2.4f))
                    : 1.10f - 0.16f * Mathf.Clamp01((f - (vf + 7)) / 14f);
                float tPhase = Mathf.Clamp01((f - vf) / 36f);
                if (suc) ApplySuccessLightEntry(p, atmoI, tPhase);
                else ApplyFailureShadowDrain(p, atmoI);
            }

            int failSinkY = (!suc && f >= vf + 2) ? 1 : 0;

            // 3. ダイス 1 (左: f=21..35 2 バウンド 2.5 回転タンブル → f>=36 鋭角着地)
            if (f >= 21 && f <= 35)
            {
                float u = (f - 21) / 15f;
                float eu = 1f - Mathf.Pow(1f - u, 2.1f);
                int x1 = Mathf.RoundToInt(40f + (Tx1 - 40f) * eu);
                float lift1;
                if (u < 0.48f) { float bu = u / 0.48f; lift1 = 44f * (1f - bu * bu); }
                else if (u < 0.78f) { float bu = (u - 0.48f) / 0.30f; lift1 = 17f * (4f * bu * (1f - bu)); }
                else { float bu = (u - 0.78f) / 0.22f; lift1 = 4.5f * Mathf.Sin(bu * Mathf.PI); }
                int y1 = Mathf.RoundToInt(Ty - lift1);
                float ang1 = 900f * Mathf.Pow(1f - u, 1.65f);
                var r1 = Mat3.Mul(_rRest, Mat3.AxisAngle(new Vector3(0.65f, 1f, 0.45f), ang1));
                DrawEllipticalShadow(p, x1, FloorY, Mathf.Max(12f, 18f - lift1 * 0.14f), Mathf.Max(3.2f, 4.8f - lift1 * 0.03f), Mathf.Max(0.28f, 0.56f - lift1 * 0.006f));
                RenderAndBlitCube(p, skin, _faces1, r1, 24.8f + 3.0f * eu, 64, x1, y1, null, 0f, null, 0f);
            }
            else if (f >= 36)
            {
                int bt = f - 36;
                int bounceY = bt == 0 ? 1 : bt == 1 ? -1 : 0;
                Color32? fl = bt == 0 ? (Color32?)new Color32(255, 244, 198, 255) : null;
                float flK = bt == 0 ? 0.24f : 0f;
                Color32? halo = (f >= vf && suc) ? (Color32?)SucHi : null;
                float dimK = (f >= vf && !suc) ? Mathf.Clamp01((f - (vf - 1)) / 5f) : 0f;
                DrawEllipticalShadow(p, Tx1, FloorY + failSinkY, 18f, 4.8f, 0.58f);
                Game2DDiceRoll.BlitA3ToKitPix(p, skin, _res.d1, 30, 4, Tx1, Ty + failSinkY + bounceY + 2, fl, flK, halo, dimK);
            }

            // 4. ダイス 2 (右: タメあり=角軸コマ回転＋正転倒れ込み / タメなし=素直に 2 バウンド着地)
            if (_needsTame)
            {
                if (f >= 21 && f <= 33)
                {
                    float u = (f - 21) / 13f;
                    float eu = 1f - Mathf.Pow(1f - u, 2.0f);
                    int x2 = Mathf.RoundToInt(118f + (_xTopStart - 118f) * eu);
                    float lift2 = u < 0.72f ? 42f * (1f - u * u) : 11f * Mathf.Sin(((u - 0.72f) / 0.28f) * Mathf.PI);
                    int y2 = Mathf.RoundToInt(_yTopStart - lift2);
                    var r2 = Mat3.Mul(Mat3.AxisAngle(new Vector3(0.18f, 1f, 0.14f), -540f * (1f - u)), _rTopStart);
                    DrawEllipticalShadow(p, x2, FloorY, Mathf.Max(11f, 15f - lift2 * 0.1f), 4.0f, Mathf.Max(0.25f, 0.50f - lift2 * 0.005f));
                    RenderAndBlitCube(p, skin, _faces2, r2, 25.0f + 1.5f * eu, 68, x2, y2, null, 0f, null, 0f);
                }
                else if (f >= 34 && f <= 54)
                {
                    float u = (f - 34) / 20f;
                    float ed2 = 26.5f + 0.7f * u;
                    TopSpinPose(u, ed2, out var r2, out float cx2, out float cy2, out float wob);
                    DrawEllipticalShadow(p, Mathf.RoundToInt(Tx2 + (cx2 - Tx2) * 0.35f), FloorY, 13.5f + wob * 0.15f, 4.2f, 0.58f);
                    RenderAndBlitCube(p, skin, _faces2, r2, ed2, 68, Mathf.RoundToInt(cx2), Mathf.RoundToInt(cy2), null, 0f, null, 0f);
                    if (f >= 36)
                    {
                        float vu = (f - 36) / 22f;
                        DrawViewfinderCorners(p, Tx2, Ty - 4, Mathf.RoundToInt(30f - 6f * vu), Mathf.RoundToInt(32f - 6f * vu), Game2DKit.K5bAmberHi, 6);
                    }
                }
                else if (f >= 55 && f <= 59)
                {
                    float s = (f - 54) / 6f;
                    CollapsePose(s, out var r2, out float cx2, out float cy2);
                    float gs = s * s;
                    DrawEllipticalShadow(p, Mathf.RoundToInt(cx2), FloorY, 16.5f + 1.5f * gs, 4.6f, 0.58f);
                    RenderAndBlitCube(p, skin, _faces2, r2, 27.2f + 0.6f * gs, 68, Mathf.RoundToInt(cx2), Mathf.RoundToInt(cy2), null, 0f, null, 0f);
                }
                else if (f >= vf)
                {
                    DrawSettledDie2(p, skin, f - vf, suc, failSinkY);
                }
            }
            else
            {
                // 1 個目で当落確定済み: タメ無しでダイス 2 も軽快に着地 (f=24..41 → f>=42)
                if (f >= 24 && f < vf)
                {
                    float u = (f - 24) / (float)(vf - 24);
                    float eu = 1f - Mathf.Pow(1f - u, 2.1f);
                    int x2 = Mathf.RoundToInt(108f + (Tx2 - 108f) * eu);
                    float lift2 = u < 0.52f ? 42f * (1f - (u / 0.52f) * (u / 0.52f)) : 14f * Mathf.Sin(((u - 0.52f) / 0.48f) * Mathf.PI);
                    int y2 = Mathf.RoundToInt(Ty - lift2);
                    float ang2 = -840f * Mathf.Pow(1f - u, 1.65f);
                    var r2 = Mat3.Mul(_rRest, Mat3.AxisAngle(new Vector3(0.55f, 1f, -0.35f), ang2));
                    DrawEllipticalShadow(p, x2, FloorY, Mathf.Max(12f, 18f - lift2 * 0.14f), Mathf.Max(3.2f, 4.8f - lift2 * 0.03f), Mathf.Max(0.28f, 0.56f - lift2 * 0.006f));
                    RenderAndBlitCube(p, skin, _faces2, r2, 24.8f + 3.0f * eu, 64, x2, y2, null, 0f, null, 0f);
                }
                else if (f >= vf)
                {
                    DrawSettledDie2(p, skin, f - vf, suc, failSinkY);
                }
            }

            // 5. 上部条件ヘッダー (f >= 14)
            if (f >= 14)
            {
                float ra = Mathf.Clamp01((f - 13) / 3f);
                string dieName = string.IsNullOrEmpty(_res.spec.dieLabel) ? "装備中の賽" : $"〈{_res.spec.dieLabel}〉";
                if (f < 36)
                {
                    DrawConditionHeader(p, Cx, 27, dieName, EventDieCheckMath.HeaderTarget(_res.spec.kind, _res.spec.target), Game2DKit.K5bAmberHi, ra);
                }
                else if (f < vf)
                {
                    string hint = _needsTame
                        ? EventDieCheckMath.TameHintAfterFirst(_res.d1, _res.spec.kind, _res.spec.target)
                        : EventDieCheckMath.HeaderShortTarget(_res.spec.kind, _res.spec.target);
                    DrawConditionHeader(p, Cx, 27, $"1個目 [{_res.d1}]", hint, Game2DKit.K5bAmberHi, 1f);
                }
                else
                {
                    DrawConditionHeader(p, Cx, 27,
                        EventDieCheckMath.SettledHeaderLeft(_res.spec.kind, _res.d1, _res.d2),
                        EventDieCheckMath.HeaderShortTarget(_res.spec.kind, _res.spec.target),
                        suc ? SucHi : FaiLog, 1f);
                }
            }

            // 6. 判定タイポグラフィ (f >= vf, 0 遅延)
            if (f >= vf)
            {
                float prog = Mathf.Clamp01(0.50f + (f - vf) * 0.20f);
                if (suc) DrawVerdictSuccess(p, Cx, 140, prog);
                else DrawVerdictFailure(p, Cx, 140, prog);
            }
        }

        private void DrawSettledDie2(KitPix p, DiceSkin skin, int bt, bool suc, int failSinkY)
        {
            int bounceY = bt == 0 ? 1 : bt == 1 ? -1 : 0;
            Color32? fl = (suc && bt == 0) ? (Color32?)SucCore : null;
            float flK = (suc && bt == 0) ? 0.32f : 0f;
            Color32? halo = suc ? (Color32?)SucHi : null;
            float dimK = !suc ? Mathf.Clamp01((bt + 1) / 5f) : 0f;
            DrawEllipticalShadow(p, Tx2, FloorY + failSinkY, 18f, 4.8f, 0.58f);
            Game2DDiceRoll.BlitA3ToKitPix(p, skin, _res.d2, 30, 4, Tx2, Ty + failSinkY + bounceY + 2, fl, flK, halo, dimK);
        }

        // =====================================================================
        //  選択前 内訳カード (v8b 62px ボールドカード・EventScreenView から呼び出し)
        // =====================================================================

        /// <summary>選択中ダイスチェックの 62px 内訳カードを描く (x = ColX+2, w = ColW-4)。</summary>
        public static void DrawBreakdownCard(KitPix p, int x, int y, int w, in EventDieCheckSpec spec, string extraNote = null)
        {
            const int h = BreakdownCardH;
            int pct = Mathf.RoundToInt(Mathf.Clamp01(spec.chance) * 100f);
            bool zero = pct <= 0;
            Color32 rimCol = zero ? FaiLog : ChkBorderSel;
            Color32 pctCol = zero ? FaiLog : pct >= 60 ? SucHi : pct >= 35 ? WarnPct : FaiLog;

            ShadeSubPaneLocal(p, x, y, w, h, ChkCardFill, 232, rimCol);

            // 1 行目左: 種別＋目標、右: 2x 大文字 %
            string pctStr = pct + "%";
            int pw = Game2DJpFont.WidthLarge(pctStr, 2, 0);
            int pctX = x + w - 8 - pw;
            DrawTextRim(p, Game2DJpFont.Clip(EventDieCheckMath.ConditionTag(spec.kind, spec.target), Mathf.Max(40, pctX - (x + 7) - 4)), x + 7, y + 5, ChkBar);
            string subLine = zero
                ? "この賽では成功する出目がない"
                : !string.IsNullOrEmpty(extraNote)
                    ? extraNote
                    : (string.IsNullOrEmpty(spec.dieLabel) ? "装備賽 2個振り" : $"〈{spec.dieLabel}〉 2個振り");
            DrawTextRim(p, Game2DJpFont.Clip(subLine, Mathf.Max(40, pctX - (x + 7) - 4)), x + 7, y + 19, zero ? FaiLog : Dim);

            DrawLargeRim(p, pctStr, pctX, y + 5, 2, 0, pctCol);

            // 区切り線
            p.Rect(x + 6, y + 34, w - 12, 1, CardDiv);

            // 面ミニタイル (最大 8 面: 6 面以下は 17px 送り、7〜8 面は 14px 送り)
            DrawTextRim(p, "面", x + 7, y + 41, Dim);
            var faces = spec.faces;
            if (faces != null && faces.Length > 0)
            {
                var grades = EventDieCheckMath.FaceGrades(faces, spec.kind, spec.target);
                int cnt = Mathf.Min(8, faces.Length);
                int tileW = cnt <= 6 ? 14 : 12;
                int stride = cnt <= 6 ? 17 : 14;
                int tx0 = x + 26;
                for (int i = 0; i < cnt; i++)
                {
                    int tx = tx0 + i * stride;
                    if (tx + tileW > x + w - 18) break;
                    byte g = grades[i];
                    Color32 bg = g == 2 ? TileHiBg : g == 1 ? TileMidBg : TileLoBg;
                    Color32 bd = g == 2 ? Game2DKit.K5bAmberHi : g == 1 ? Game2DKit.K5bGoldMid : TileLoBd;
                    Color32 fg = g == 2 ? SelBar : g == 1 ? Ink : TileLoFg;
                    p.Rect(tx, y + 39, tileW, 15, bd);
                    p.Rect(tx + 1, y + 40, tileW - 2, 13, bg);
                    string fv = faces[i].ToString();
                    int fw = Game2DJpFont.Width(fv);
                    Game2DJpFont.Draw(p, fv, tx + (tileW - fw) / 2, y + 40, fg);
                }
            }
        }

        public static Color32 ChanceChipColor(float chance)
        {
            int pct = Mathf.RoundToInt(Mathf.Clamp01(chance) * 100f);
            return pct >= 60 ? SucHi : pct >= 35 ? WarnPct : FaiLog;
        }

        // =====================================================================
        //  13 スラブ・ベベル 3D キューブ ソフトウェアラスタライザ (B-1・ヒビ割れなし・GC ゼロ)
        // =====================================================================

        private void RenderAndBlitCube(
            KitPix dst, DiceSkin skin, int[] faceVals, in Mat3 rMat, float edgePx, int sz,
            int centerX, int centerY, Color32? flashCol, float flashK, Color32? haloCol, float dimK)
        {
            int n = sz * sz;
            Array.Clear(_cubeBuf, 0, n);

            int half = sz >> 1;
            float h = edgePx * 0.5f;
            float b = h * Game2DDiceRoll.BevelFrac;
            float hFace = h - b;
            const float perspDist = 185f;
            var origLocal = rMat.MulTranspose(new Vector3(0f, 0f, -perspDist));

            var slabs = Game2DDiceRoll.BevelSlabs;
            float dEdge = (2f * h - b) * Game2DDiceRoll.InvSqrt2;
            float dCorner = (3f * h - Game2DDiceRoll.CornerK * b) * Game2DDiceRoll.InvSqrt3;

            for (int si = 0; si < 13; si++)
            {
                var sn = slabs[si];
                _dSlabTmp[si] = si < 3 ? h : si < 9 ? dEdge : dCorner;
                _origDotTmp[si] = origLocal.x * sn.x + origLocal.y * sn.y + origLocal.z * sn.z;
                var nwPos = rMat.Mul(sn);
                float lamPos = nwPos.x * LightDir.x + nwPos.y * LightDir.y + nwPos.z * LightDir.z;
                float lamNeg = -lamPos;
                if (si < 3)
                {
                    int fiNeg = si == 2 ? 0 : si == 0 ? 2 : 4;
                    int fiPos = fiNeg + 1;
                    _faceNzTmp[fiNeg] = -nwPos.z;
                    _faceNzTmp[fiPos] = nwPos.z;
                    _faceLamTmp[fiNeg] = lamNeg;
                    _faceLamTmp[fiPos] = lamPos;
                    _slabColTmp[si * 2]     = skin.FaceColor(lamNeg);
                    _slabColTmp[si * 2 + 1] = skin.FaceColor(lamPos);
                }
                else
                {
                    _slabColTmp[si * 2]     = skin.BevelColor(lamNeg);
                    _slabColTmp[si * 2 + 1] = skin.BevelColor(lamPos);
                }
            }

            float radScale = Mathf.Max(h * 0.80f, hFace) / 9.2f;
            float hiOff = 0.45f * radScale;
            float hiRadSq = (0.52f * radScale) * (0.52f * radScale);
            float boundR = h * 1.74f * perspDist / (perspDist - h * 1.74f) + 2f;
            float boundRSq = boundR * boundR;

            for (int sy = 0; sy < sz; sy++)
            {
                float py = sy - half + 0.5f;
                float py2 = py * py;
                int rowOff = sy * sz;
                for (int sx = 0; sx < sz; sx++)
                {
                    float px = sx - half + 0.5f;
                    if (px * px + py2 > boundRSq) continue;

                    float invLen = 1f / Mathf.Sqrt(px * px + py2 + perspDist * perspDist);
                    var dirW = new Vector3(px * invLen, py * invLen, perspDist * invLen);
                    var dr = rMat.MulTranspose(dirW);

                    float tn = float.NegativeInfinity, tf = float.PositiveInfinity;
                    int hitSi = -1, hitSgn = 0;
                    bool miss = false;
                    for (int si = 0; si < 13; si++)
                    {
                        var sn = slabs[si];
                        float d = _dSlabTmp[si];
                        float on = _origDotTmp[si];
                        float dn = dr.x * sn.x + dr.y * sn.y + dr.z * sn.z;
                        if (Mathf.Abs(dn) < 1e-6f)
                        {
                            if (Mathf.Abs(on) > d) { miss = true; break; }
                            continue;
                        }
                        float invDn = 1f / dn;
                        float t1 = (-d - on) * invDn, t2 = (d - on) * invDn;
                        int sgn = -1;
                        if (t1 > t2) { float sw = t1; t1 = t2; t2 = sw; sgn = 1; }
                        if (t1 > tn) { tn = t1; hitSi = si; hitSgn = sgn; }
                        if (t2 < tf) tf = t2;
                        if (tn > tf) { miss = true; break; }
                    }
                    if (miss || hitSi < 0 || tn > tf) continue;

                    Color32 col = _slabColTmp[hitSi * 2 + (hitSgn < 0 ? 0 : 1)];

                    if (hitSi < 3)
                    {
                        int fi = hitSi == 2 ? (hitSgn < 0 ? 0 : 1) : hitSi == 0 ? (hitSgn < 0 ? 2 : 3) : (hitSgn < 0 ? 4 : 5);
                        if (_faceNzTmp[fi] < -0.36f)
                        {
                            int val = Mathf.Clamp(faceVals[fi], 1, 9);
                            var pips = Game2DDiceRoll.Pips[val];
                            float hitX = origLocal.x + dr.x * tn;
                            float hitY = origLocal.y + dr.y * tn;
                            float hitZ = origLocal.z + dr.z * tn;
                            float pu = hitSi == 0 ? hitZ : hitX;
                            float pv = hitSi == 1 ? hitZ : hitY;

                            float grid = (val <= 6 ? 0.59f : 0.62f) * hFace;
                            float rPip = (val == 1 ? 2.95f : val >= 7 ? 1.78f : 2.02f) * radScale;
                            float rPipSq = rPip * rPip;
                            float lamF = _faceLamTmp[fi];
                            float pipDim = (fi == 0 || lamF > 0.36f) ? 1f : lamF > 0.10f ? 0.84f : 0.72f;

                            for (int pi = 0; pi < pips.Length; pi++)
                            {
                                int pk = pips[pi];
                                float cxl = ((pk % 3) - 1) * grid;
                                float cyl = ((pk / 3) - 1) * grid;
                                float ddx = pu - cxl, ddy = pv - cyl;
                                if (ddx * ddx + ddy * ddy <= rPipSq)
                                {
                                    var pcol = skin.PipCol;
                                    if (val <= 6 && pipDim >= 0.99f)
                                    {
                                        float hx = pu - (cxl + hiOff), hy = pv - (cyl + hiOff);
                                        if (hx * hx + hy * hy <= hiRadSq) pcol = skin.PipHiCol;
                                    }
                                    col = pipDim >= 0.99f
                                        ? pcol
                                        : new Color32((byte)(pcol.r * pipDim), (byte)(pcol.g * pipDim), (byte)(pcol.b * pipDim), 255);
                                    break;
                                }
                            }
                        }
                    }

                    _cubeBuf[rowOff + sx] = col;
                }
            }

            // 1px 暗縁取り (OutlineCol 統一)
            for (int i = 0; i < n; i++) _alphaTmp[i] = _cubeBuf[i].a > 0;
            var outCol = Game2DDiceRoll.OutlineCol;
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

            // 失敗時の減光・脱彩 (dimK > 0)
            if (dimK > 0.01f)
            {
                float dDes = 0.35f * dimK, dMul = 1f - 0.24f * dimK;
                for (int i = 0; i < n; i++)
                {
                    if (_cubeBuf[i].a == 0) continue;
                    var c = _cubeBuf[i];
                    float lum = 0.30f * c.r + 0.59f * c.g + 0.11f * c.b;
                    _cubeBuf[i] = new Color32(
                        (byte)Mathf.Clamp((c.r * (1f - dDes) + lum * dDes) * dMul, 0f, 255f),
                        (byte)Mathf.Clamp((c.g * (1f - dDes) + lum * dDes) * dMul, 0f, 255f),
                        (byte)Mathf.Clamp((c.b * (1f - dDes) + lum * dDes) * dMul, 0f, 255f), 255);
                }
            }

            // 着地瞬間フラッシュ (flashK > 0)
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

            // 成功時エメラルド外周ハロー (8 近傍 1px)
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

            // KitPix へ転送
            int x0 = centerX - half, y0 = centerY - half;
            for (int sy = 0; sy < sz; sy++)
            {
                int dy = y0 + sy; if (dy < 0 || dy >= H) continue;
                int dstRow = (H - 1 - dy) * W;
                int srcRow = sy * sz;
                for (int sx = 0; sx < sz; sx++)
                {
                    var c = _cubeBuf[srcRow + sx];
                    if (c.a == 0) continue;
                    int dx = x0 + sx; if (dx < 0 || dx >= W) continue;
                    dst.px[dstRow + dx] = c;
                }
            }
        }

        // =====================================================================
        //  雰囲気・影・ファインダー・ヘッダー・成否タイポグラフィ
        // =====================================================================

        private static void DrawEllipticalShadow(KitPix p, int cx, int cy, float rx, float ry, float strength)
        {
            float irx = 1f / Mathf.Max(0.5f, rx), iry = 1f / Mathf.Max(0.5f, ry);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rx - 1f)), x1 = Mathf.Min(W - 1, Mathf.CeilToInt(cx + rx + 1f));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ry - 1f)), y1 = Mathf.Min(H - 1, Mathf.CeilToInt(cy + ry + 1f));
            float mCore = 1f - strength, mPen = 1f - strength * 0.65f;
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y - cy) * iry; dy *= dy;
                int row = (H - 1 - y) * W;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x - cx) * irx;
                    float d = dx * dx + dy;
                    if (d <= 0.65f)
                    {
                        var c = p.px[row + x];
                        p.px[row + x] = new Color32((byte)(c.r * mCore), (byte)(c.g * mCore), (byte)(c.b * mCore), 255);
                    }
                    else if (d <= 1.0f && ((x + y) & 1) == 0)
                    {
                        var c = p.px[row + x];
                        p.px[row + x] = new Color32((byte)(c.r * mPen), (byte)(c.g * mPen), (byte)(c.b * mPen), 255);
                    }
                }
            }
        }

        private static void DrawViewfinderCorners(KitPix p, int cx, int cy, int hw, int hh, Color32 col, int arm)
        {
            int x0 = cx - hw, x1 = cx + hw, y0 = cy - hh, y1 = cy + hh;
            DrawSeg(p, x0, y0, x0 + arm, y0, col); DrawSeg(p, x0, y0, x0, y0 + arm, col);
            DrawSeg(p, x1 - arm, y0, x1, y0, col); DrawSeg(p, x1, y0, x1, y0 + arm, col);
            DrawSeg(p, x0, y1, x0 + arm, y1, col); DrawSeg(p, x0, y1 - arm, x0, y1, col);
            DrawSeg(p, x1 - arm, y1, x1, y1, col); DrawSeg(p, x1, y1 - arm, x1, y1, col);
        }

        private static void DrawSeg(KitPix p, int x0, int y0, int x1, int y1, Color32 col)
        {
            var sh = new Color32(10, 8, 6, 255);
            for (int y = Mathf.Max(1, y0); y <= Mathf.Min(H - 2, y1); y++)
                for (int x = Mathf.Max(1, x0); x <= Mathf.Min(W - 2, x1); x++)
                {
                    p.Set(x + 1, y + 1, sh);
                    p.Set(x, y, col);
                }
        }

        private static void ApplyTensionFocusVignette(KitPix p, int fcx, int fcy, float strength)
        {
            if (strength <= 0.01f) return;
            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                float dy = (fy - fcy) / 110f;
                float yMul = fy > 177f ? 0.45f : 1f;
                bool inBeamY = fy >= 21f && fy <= fcy + 26f;
                int y0 = by * 2;
                int row0 = (H - 1 - y0) * W, row1 = (H - 2 - y0) * W;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float fx = bx * 2f + 1f;
                    float b = BayerAt(bx, by);
                    float dx = (fx - fcx) / 145f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float dimRaw = Mathf.Clamp01((dist - 0.36f) / 0.85f) * 0.42f * strength * yMul;
                    float dimStep = Mathf.Clamp(Mathf.Floor(dimRaw * 4f + b) * 0.25f, 0f, 0.50f);
                    bool beam = inBeamY && Mathf.Abs(fx - fcx) < 25f && (1f - Mathf.Abs(fx - fcx) / 25f) * 0.36f * strength > b;
                    if (dimStep <= 0.001f && !beam) continue;
                    float mul = 1f - dimStep;
                    int x0 = bx * 2;
                    for (int q = 0; q < 4; q++)
                    {
                        int idx = (q < 2 ? row0 : row1) + x0 + (q & 1);
                        var c = p.px[idx];
                        int r = (int)(c.r * mul), g = (int)(c.g * mul), bl = (int)(c.b * mul);
                        if (beam) { r = Mathf.Min(255, r + 28); g = Mathf.Min(255, g + 22); bl = Mathf.Min(255, bl + 14); }
                        p.px[idx] = new Color32((byte)r, (byte)g, (byte)bl, 255);
                    }
                }
            }
        }

        private static void ApplySuccessLightEntry(KitPix p, float intensity, float tPhase)
        {
            if (intensity <= 0.01f) return;
            float smR = SucMid.r / 255f, smG = SucMid.g / 255f, smB = SucMid.b / 255f;
            float sdR = SucDeep.r / 255f, sdG = SucDeep.g / 255f, sdB = SucDeep.b / 255f;

            // ボケ 3 球の移動中心
            float b0x = 430f + Mathf.Sin(tPhase * 2f + 226f * 0.05f) * 2f, b0y = 226f - tPhase * 3f;
            float b1x = 382f + Mathf.Sin(tPhase * 2f + 252f * 0.05f) * 2f, b1y = 252f - tPhase * 3f;
            float b2x =  42f + Mathf.Sin(tPhase * 2f +  58f * 0.05f) * 2f, b2y =  58f - tPhase * 3f;
            float shR = SucHi.r / 255f, shG = SucHi.g / 255f, shB = SucHi.b / 255f;

            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                int fRow = by * HalfW;
                int y0 = by * 2;
                int row0 = (H - 1 - y0) * W, row1 = (H - 2 - y0) * W;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float fx = bx * 2f + 1f;
                    float lm = _sucFieldHalf[fRow + bx] * intensity;
                    float b = BayerAt(bx, by);

                    float q1 = lm > 0.005f ? Mathf.Min(0.70f, Mathf.Floor(Mathf.Clamp01(lm * 0.64f) * 4f + b) * 0.25f) : 0f;
                    float q2 = lm > 0.26f ? Mathf.Min(0.70f, Mathf.Floor(Mathf.Clamp01((lm - 0.26f) / 0.56f) * 0.48f * 3f + b) / 3f) : 0f;
                    float qb0 = EvalBokehQ(fx, fy, b0x, b0y, 24f, 0.28f * intensity, b);
                    float qb1 = EvalBokehQ(fx, fy, b1x, b1y, 11f, 0.24f * intensity, b);
                    float qb2 = EvalBokehQ(fx, fy, b2x, b2y, 16f, 0.24f * intensity, b);
                    if (q1 <= 0f && q2 <= 0f && qb0 <= 0f && qb1 <= 0f && qb2 <= 0f) continue;

                    int x0 = bx * 2;
                    for (int q = 0; q < 4; q++)
                    {
                        int idx = (q < 2 ? row0 : row1) + x0 + (q & 1);
                        var c = p.px[idx];
                        float r = c.r, g = c.g, bl = c.b;
                        if (q1 > 0f)
                        {
                            r = 255f - (255f - r) * (1f - q1 * smR);
                            g = 255f - (255f - g) * (1f - q1 * smG);
                            bl = 255f - (255f - bl) * (1f - q1 * smB);
                        }
                        if (q2 > 0f)
                        {
                            r = 255f - (255f - r) * (1f - q2 * sdR);
                            g = 255f - (255f - g) * (1f - q2 * sdG);
                            bl = 255f - (255f - bl) * (1f - q2 * sdB);
                        }
                        if (qb0 > 0f)
                        {
                            r = 255f - (255f - r) * (1f - qb0 * shR);
                            g = 255f - (255f - g) * (1f - qb0 * shG);
                            bl = 255f - (255f - bl) * (1f - qb0 * shB);
                        }
                        if (qb1 > 0f)
                        {
                            r = 255f - (255f - r) * (1f - qb1 * shR);
                            g = 255f - (255f - g) * (1f - qb1 * shG);
                            bl = 255f - (255f - bl) * (1f - qb1 * shB);
                        }
                        if (qb2 > 0f)
                        {
                            r = 255f - (255f - r) * (1f - qb2 * smR);
                            g = 255f - (255f - g) * (1f - qb2 * smG);
                            bl = 255f - (255f - bl) * (1f - qb2 * smB);
                        }
                        p.px[idx] = new Color32((byte)Mathf.Clamp(r, 0f, 255f), (byte)Mathf.Clamp(g, 0f, 255f), (byte)Mathf.Clamp(bl, 0f, 255f), 255);
                    }
                }
            }
        }

        private static float EvalBokehQ(float fx, float fy, float bx, float by, float rad, float st, float bayer)
        {
            float dx = fx - bx, dy = fy - by;
            if (Mathf.Abs(dx) > rad || Mathf.Abs(dy) > rad) return 0f;
            float rd = Mathf.Sqrt(dx * dx + dy * dy) / rad;
            if (rd >= 1.02f) return 0f;
            float disc = Mathf.Clamp01(1f - Mathf.Clamp01((rd - 0.62f) / 0.38f)) * 0.68f;
            float rim = Mathf.Clamp01(1f - Mathf.Abs(rd - 0.88f) / 0.14f) * 0.34f;
            float val = Mathf.Clamp01(Mathf.Max(disc, rim) * st);
            return Mathf.Min(0.70f, Mathf.Floor(val * 3f + bayer) / 3f);
        }

        private static void ApplyFailureShadowDrain(KitPix p, float intensity)
        {
            if (intensity <= 0.01f) return;
            float desat = 0.28f * intensity, keep = 1f - desat;
            for (int by = 0; by < HalfH; by++)
            {
                int fRow = by * HalfW;
                int y0 = by * 2;
                int row0 = (H - 1 - y0) * W, row1 = (H - 2 - y0) * W;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float sf = _faiFieldHalf[fRow + bx] * intensity;
                    float q1 = 0f, q2 = 0f;
                    if (sf > 0.005f)
                    {
                        float b = BayerAt(bx, by);
                        q1 = Mathf.Min(0.78f, Mathf.Floor(Mathf.Clamp01(sf * 0.72f) * 4f + b) * 0.25f);
                        if (sf > 0.38f)
                            q2 = Mathf.Min(0.78f, Mathf.Floor(Mathf.Clamp01((sf - 0.38f) / 0.45f) * 0.45f * 3f + b) / 3f);
                    }
                    int x0 = bx * 2;
                    for (int q = 0; q < 4; q++)
                    {
                        int idx = (q < 2 ? row0 : row1) + x0 + (q & 1);
                        var c = p.px[idx];
                        float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
                        float r = c.r * keep + lum * desat;
                        float g = c.g * keep + lum * desat;
                        float bl = c.b * keep + lum * desat;
                        if (q1 > 0f)
                        {
                            float iq = 1f - q1;
                            r = r * iq + FaiShade.r * q1;
                            g = g * iq + FaiShade.g * q1;
                            bl = bl * iq + FaiShade.b * q1;
                        }
                        if (q2 > 0f)
                        {
                            float iq = 1f - q2;
                            r = r * iq + FaiStain.r * q2;
                            g = g * iq + FaiStain.g * q2;
                            bl = bl * iq + FaiStain.b * q2;
                        }
                        p.px[idx] = new Color32((byte)Mathf.Clamp(r, 0f, 255f), (byte)Mathf.Clamp(g, 0f, 255f), (byte)Mathf.Clamp(bl, 0f, 255f), 255);
                    }
                }
            }
        }

        private static void DrawConditionHeader(KitPix p, int cx, int y, string leftTxt, string rightTxt, Color32 rightCol, float alpha)
        {
            if (alpha <= 0.05f) return;
            const int bw = 212;
            var dark = new Color32(8, 6, 4, 255);
            int by0 = Mathf.Max(0, (y - 2) / 2), by1 = Mathf.Min(HalfH - 1, (y + 13) / 2);
            int bx0 = Mathf.Max(0, (cx - bw / 2) / 2), bx1 = Mathf.Min(HalfW - 1, (cx + bw / 2) / 2);
            for (int by = by0; by <= by1; by++)
            {
                float vy = Mathf.Abs((by * 2 + 1) - (y + 5.5f)) / 8f;
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    float vx = Mathf.Abs((bx * 2 + 1) - cx) / (bw * 0.5f);
                    float dVal = Mathf.Max(0f, (1f - vx * vx) * (1f - vy * vy)) * 0.60f * alpha;
                    if (dVal > BayerAt(bx, by) + 0.03f) BlendBlock2x(p, bx * 2, by * 2, dark, 175);
                }
            }
            // 真鍮水平ルール (y + 14・2×2 格子に揃えた端ディザ)
            int ly = y + 14;
            var sh = new Color32(6, 4, 3, 255);
            for (int dx = -96; dx <= 96; dx++)
            {
                int x = cx + dx; if (x < 0 || x >= W) continue;
                float u = Mathf.Abs(dx) / 96f;
                float dens = Mathf.Max(0f, 1f - Mathf.Max(0f, (u - 0.35f) / 0.65f)) * alpha;
                if (dens > BayerAt(x >> 1, ly >> 1) + 0.03f)
                {
                    if (ly + 1 < H) BlendPixel(p, x, ly + 1, sh, 190);
                    p.Set(x, ly, Game2DKit.K5bGoldMid);
                }
            }
            const int gap = 8;
            int lw = Game2DJpFont.Width(leftTxt), rw = Game2DJpFont.Width(rightTxt);
            int tx = cx - (lw + gap + rw) / 2;
            DrawTextRim(p, leftTxt, tx, y, Ink);
            DrawTextRim(p, rightTxt, tx + lw + gap, y, rightCol);
        }

        private static void DrawVerdictSuccess(KitPix p, int cx, int cy, float progress)
        {
            if (progress <= 0.01f) return;
            float ease = 1f - Mathf.Pow(1f - Mathf.Clamp01(progress), 3f);
            int curY = cy + Mathf.RoundToInt((1f - ease) * 3f);

            int darkRx = Mathf.Max(2, Mathf.RoundToInt(86f * ease)), darkRy = 16;
            int by0 = Mathf.Max(10, (curY - darkRy) / 2), by1 = Mathf.Min(87, (curY + darkRy) / 2);
            int bx0 = Mathf.Max(4, (cx - darkRx) / 2), bx1 = Mathf.Min(HalfW - 5, (cx + darkRx) / 2);
            for (int by = by0; by <= by1; by++)
            {
                float dy = Mathf.Abs((by * 2 + 1) - curY) / (float)darkRy;
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    float dx = Mathf.Abs((bx * 2 + 1) - cx) / (float)darkRx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d < 1f && (1f - d) * 0.80f * ease > BayerAt(bx, by) + 0.03f) BlendBlock2x(p, bx * 2, by * 2, SucDark, 195);
                }
            }

            int glCx = cx + 10, glCy = curY - 1;
            int brx = Mathf.Max(2, Mathf.RoundToInt(74f * ease)), bry = Mathf.Max(2, Mathf.RoundToInt(12f * ease));
            int gy0 = Mathf.Max(10, (glCy - bry) / 2), gy1 = Mathf.Min(87, (glCy + bry) / 2);
            int gx0 = Mathf.Max(4, (glCx - brx) / 2), gx1 = Mathf.Min(HalfW - 5, (glCx + brx) / 2);
            for (int by = gy0; by <= gy1; by++)
            {
                float dy = ((by * 2 + 1) - glCy) / (float)bry;
                for (int bx = gx0; bx <= gx1; bx++)
                {
                    float dx = ((bx * 2 + 1) - glCx) / (float)brx;
                    float d2 = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d2 < 1f && (1f - d2) * 0.44f * ease > BayerAt(bx, by) + 0.03f) SetBlock2x(p, bx * 2, by * 2, d2 < 0.45f ? SucHi : SucMid);
                }
            }

            int lSpan = Mathf.Max(2, Mathf.RoundToInt(78f * ease)), rSpan = Mathf.Max(2, Mathf.RoundToInt(128f * ease));
            int lineY2 = curY & ~1;
            int lx0 = Mathf.Max(4, (cx - lSpan) / 2), lx1 = Mathf.Min(HalfW - 5, (cx + rSpan) / 2);
            for (int bx = lx0; bx <= lx1; bx++)
            {
                int fx = bx * 2 + 1, dx = fx - cx;
                float u = Mathf.Abs(dx) / (float)(dx >= 0 ? rSpan : lSpan);
                if (u < 0.42f) { SetBlock2x(p, bx * 2, lineY2, SucCore); BlendBlock2x(p, bx * 2, lineY2 + 2, SucDark, 180); }
                else if (Mathf.Max(0f, 1f - (u - 0.42f) / 0.58f) > BayerAt(bx, lineY2 >> 1) + 0.03f) SetBlock2x(p, bx * 2, lineY2, u < 0.72f ? SucHi : SucMid);
            }
            int secY2 = (curY - 4) & ~1, sx0 = Mathf.Max(4, (cx + 40) / 2), sx1 = Mathf.Min(HalfW - 5, (cx + Mathf.RoundToInt(102f * ease)) / 2);
            float smid = (sx0 + sx1) * 0.5f, shw = Mathf.Max(1f, (sx1 - sx0) * 0.5f);
            for (int bx = sx0; bx <= sx1; bx++)
                if ((1f - Mathf.Abs(bx - smid) / shw) * 0.70f > BayerAt(bx, secY2 >> 1) + 0.03f) SetBlock2x(p, bx * 2, secY2, SucHi);

            // 2x 「成 功」 (track=12, 2px 暗縁取り + 2×2 格子同期バイヤー二段グラデ)
            int tw = Game2DJpFont.WidthLarge("成功", 2, 12), th = Game2DJpFont.Cell * 2;
            int x0 = (cx - tw / 2) & ~1, y0 = (curY - th / 2) & ~1;
            DrawLargeMask(p, "成功", x0, y0, 2, 12, (bx, by, gy) =>
            {
                for (int oy = -2; oy <= 2; oy++)
                    for (int ox = -2; ox <= 2; ox++)
                    {
                        if (Mathf.Abs(ox) == 2 && Mathf.Abs(oy) == 2) continue;
                        p.Set(bx + ox, by + oy, SucDark);
                    }
            });
            DrawLargeMask(p, "成功", x0, y0, 2, 12, (bx, by, gy) =>
            {
                Color32 col = gy < 9 ? SucCore : gy < 17 ? ((1f - (gy - 8) / 9f) > BayerAt(bx >> 1, by >> 1) ? SucCore : SucHi) : SucHi;
                p.Set(bx, by, col);
            });
        }

        private static void DrawVerdictFailure(KitPix p, int cx, int cy, float progress)
        {
            if (progress <= 0.01f) return;
            float ease = 1f - Mathf.Pow(1f - Mathf.Clamp01(progress), 2.2f);
            int curY = cy - 4 + Mathf.RoundToInt(ease * 5f);

            int darkRx = Mathf.Max(2, Mathf.RoundToInt(94f * ease)), darkRy = 15;
            int by0 = Mathf.Max(10, (curY - darkRy) / 2), by1 = Mathf.Min(87, (curY + darkRy) / 2);
            int bx0 = Mathf.Max(4, (cx - darkRx) / 2), bx1 = Mathf.Min(HalfW - 5, (cx + darkRx) / 2);
            for (int by = by0; by <= by1; by++)
            {
                float dy = Mathf.Abs((by * 2 + 1) - curY) / (float)darkRy;
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    float dx = Mathf.Abs((bx * 2 + 1) - cx) / (float)darkRx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d < 1f && (1f - d) * 0.86f * ease > BayerAt(bx, by) + 0.03f) BlendBlock2x(p, bx * 2, by * 2, FaiShade, 220);
                }
            }

            int lineY2 = (curY + 13) & ~1;
            int lSpan = Mathf.Max(2, Mathf.RoundToInt(96f * ease)), rSpan = Mathf.Max(2, Mathf.RoundToInt(62f * ease));
            if (lineY2 >= 20 && lineY2 < 176)
            {
                int lx0 = Mathf.Max(4, (cx - lSpan) / 2), lx1 = Mathf.Min(HalfW - 5, (cx + rSpan) / 2);
                for (int bx = lx0; bx <= lx1; bx++)
                {
                    int dx = (bx * 2 + 1) - cx;
                    if ((dx >= -34 && dx <= -28) || (dx >= 18 && dx <= 23) || (dx >= -68 && dx <= -64)) continue;
                    float u = Mathf.Abs(dx) / (float)(dx >= 0 ? rSpan : lSpan);
                    if (Mathf.Max(0f, 1f - u) * 0.82f > BayerAt(bx, lineY2 >> 1) + 0.03f) SetBlock2x(p, bx * 2, lineY2, FaiLine);
                }
            }

            // 2x 「失 敗」 (track=8, 沈む重み＋2×2 格子同期酸化暗紅グラデ)
            int tw = Game2DJpFont.WidthLarge("失敗", 2, 8), th = Game2DJpFont.Cell * 2;
            int x0 = (cx - tw / 2) & ~1, y0 = (curY - th / 2) & ~1;
            var failOutline = new Color32(12, 5, 6, 255);
            DrawLargeMask(p, "失敗", x0, y0, 2, 8, (bx, by, gy) =>
            {
                for (int oy = -1; oy <= 2; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                        p.Set(bx + ox, by + oy, failOutline);
            });
            DrawLargeMask(p, "失敗", x0, y0, 2, 8, (bx, by, gy) =>
            {
                Color32 col = gy < 6 ? FaiTextTop : gy < 16 ? ((1f - (gy - 6) / 10f) > BayerAt(bx >> 1, by >> 1) ? FaiTextTop : FaiTextBot) : FaiTextBot;
                p.Set(bx, by, col);
            });
        }

        // ── 補助描画 ──
        private static void SetBlock2x(KitPix p, int x, int y, Color32 col)
        {
            if (x < 0 || y < 0 || x + 1 >= p.w || y + 1 >= p.h) return;
            int r0 = (p.h - 1 - y) * p.w + x;
            int r1 = (p.h - 2 - y) * p.w + x;
            p.px[r0] = col; p.px[r0 + 1] = col;
            p.px[r1] = col; p.px[r1 + 1] = col;
        }

        private static void BlendBlock2x(KitPix p, int x, int y, Color32 src, int alpha)
        {
            if (x < 0 || y < 0 || x + 1 >= p.w || y + 1 >= p.h) return;
            int b = 255 - alpha;
            int r0 = (p.h - 1 - y) * p.w + x;
            int r1 = (p.h - 2 - y) * p.w + x;
            for (int q = 0; q < 4; q++)
            {
                int k = (q < 2 ? r0 : r1) + (q & 1);
                var c = p.px[k];
                p.px[k] = new Color32(
                    (byte)((c.r * b + src.r * alpha) / 255),
                    (byte)((c.g * b + src.g * alpha) / 255),
                    (byte)((c.b * b + src.b * alpha) / 255), 255);
            }
        }
        private static void BlendPixel(KitPix p, int x, int y, Color32 src, int alpha)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int k = (p.h - 1 - y) * p.w + x, b = 255 - alpha;
            var c = p.px[k];
            p.px[k] = new Color32(
                (byte)((c.r * b + src.r * alpha) / 255),
                (byte)((c.g * b + src.g * alpha) / 255),
                (byte)((c.b * b + src.b * alpha) / 255), 255);
        }

        private static void DrawTextRim(KitPix p, string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return;
            Game2DJpFont.Draw((px, py) => p.Rect(px - 1, py - 1, 3, 3, Rim), s, x, y);
            Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static void DrawLargeRim(KitPix p, string s, int x, int y, int k, int track, Color32 col)
        {
            DrawLargeMask(p, s, x, y, k, track, (bx, by, _) => p.Rect(bx - 1, by - 1, 3, 3, Rim));
            DrawLargeMask(p, s, x, y, k, track, (bx, by, _) => p.Set(bx, by, col));
        }

        private static void DrawLargeMask(KitPix p, string s, int x0, int y0, int k, int track, Action<int, int, int> put)
        {
            if (string.IsNullOrEmpty(s)) return;
            int cx = x0;
            for (int n = 0; n < s.Length; n++)
            {
                int ox = cx;
                string ch = s[n].ToString();
                Game2DJpFont.Draw((px, py) =>
                {
                    int gx0 = (px - ox) * k, gy0 = (py - y0) * k;
                    for (int ky = 0; ky < k; ky++)
                        for (int kx = 0; kx < k; kx++)
                            put(ox + gx0 + kx, y0 + gy0 + ky, gy0 + ky);
                }, ch, ox, y0);
                cx += Game2DJpFont.Advance(s[n]) * k + (n < s.Length - 1 ? track : 0);
            }
        }

        private static void ShadeSubPaneLocal(KitPix p, int x, int y, int w, int h, Color32 fill, int alpha, Color32 rim)
        {
            if (w <= 2 || h <= 2) return;
            int b = 255 - alpha;
            for (int j = 1; j < h - 1; j++)
            {
                int py = y + j; if (py < 0 || py >= p.h) continue;
                int row = (p.h - 1 - py) * p.w;
                for (int i = 1; i < w - 1; i++)
                {
                    int px = x + i; if (px < 0 || px >= p.w) continue;
                    var c = p.px[row + px];
                    p.px[row + px] = new Color32((byte)((c.r * b + fill.r * alpha) / 255), (byte)((c.g * b + fill.g * alpha) / 255), (byte)((c.b * b + fill.b * alpha) / 255), 255);
                }
            }
            var rimDark = new Color32((byte)(rim.r * 62 / 100), (byte)(rim.g * 62 / 100), (byte)(rim.b * 62 / 100), 255);
            var corner = new Color32((byte)Mathf.Min(255, rim.r * 128 / 100), (byte)Mathf.Min(255, rim.g * 128 / 100), (byte)Mathf.Min(255, rim.b * 120 / 100), 255);
            p.Rect(x, y, w, 1, Game2DKit.PlateEdge); p.Rect(x, y + h - 1, w, 1, Game2DKit.PlateEdge);
            p.Rect(x, y, 1, h, Game2DKit.PlateEdge); p.Rect(x + w - 1, y, 1, h, Game2DKit.PlateEdge);
            if (w < 6 || h < 6) return;
            p.Rect(x + 1, y + 1, w - 2, 1, rim); p.Rect(x + 1, y + 1, 1, h - 2, rim);
            p.Rect(x + 1, y + h - 2, w - 2, 1, rimDark); p.Rect(x + w - 2, y + 1, 1, h - 2, rimDark);
            p.Set(x + 1, y + 1, corner); p.Set(x + 2, y + 1, corner); p.Set(x + 1, y + 2, corner);
            p.Set(x + w - 2, y + 1, corner); p.Set(x + w - 3, y + 1, corner); p.Set(x + w - 2, y + 2, corner);
            p.Set(x + 1, y + h - 2, corner); p.Set(x + 2, y + h - 2, corner); p.Set(x + 1, y + h - 3, corner);
            p.Set(x + w - 2, y + h - 2, corner); p.Set(x + w - 3, y + h - 2, corner); p.Set(x + w - 2, y + h - 3, corner);
        }
    }
}
