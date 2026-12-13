using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 全 20 種の <see cref="Game2DDiceSkins"/> から 2:1 アイソメ 3 面立体ダイス (<c>16×16</c> RGBA・1px 黒縁取り) を生成・キャッシュする。
    /// ショップ棚 (<c>32×32</c> 2× 表示)・賽交換・インベントリ・図鑑 (<see cref="Game2DKit.ItemIcon"/>) で共通利用する。
    /// </summary>
    public static class Game2DDiceIcons
    {
        private static readonly Dictionary<string, KitSrc> _cache = new Dictionary<string, KitSrc>();

        private static readonly (int x, int y)[][] TopPips =
        {
            new[] { (7, 4) },
            new[] { (5, 4), (9, 4) },
            new[] { (5, 3), (7, 4), (9, 5) },
            new[] { (7, 2), (4, 4), (10, 4), (7, 5) },
            new[] { (7, 2), (4, 4), (7, 4), (10, 4), (7, 5) },
            new[] { (5, 3), (7, 2), (10, 3), (5, 5), (7, 5), (10, 5) },
        };
        private static readonly (int x, int y)[][] LeftPips =
        {
            new[] { (4, 9) },
            new[] { (2, 7), (6, 11) },
            new[] { (2, 6), (4, 9), (6, 12) },
            new[] { (2, 6), (6, 8), (2, 10), (6, 12) },
            new[] { (2, 6), (6, 8), (4, 9), (2, 10), (6, 12) },
            new[] { (2, 6), (4, 7), (6, 8), (2, 10), (4, 11), (6, 12) },
        };
        private static readonly (int x, int y)[][] RightPips =
        {
            new[] { (11, 9) },
            new[] { (10, 11), (13, 7) },
            new[] { (9, 12), (11, 9), (13, 6) },
            new[] { (9, 8), (13, 6), (9, 12), (13, 10) },
            new[] { (9, 8), (13, 6), (11, 9), (9, 12), (13, 10) },
            new[] { (9, 8), (11, 7), (13, 6), (9, 12), (11, 11), (13, 10) },
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _cache.Clear();

        /// <summary>指定ダイス ID の 16×16 2:1 アイソメ立体アイコンを返す (初回のみ生成しキャッシュ)。</summary>
        public static KitSrc Icon16(string dieId)
        {
            string key = string.IsNullOrEmpty(dieId) ? "" : dieId;
            if (_cache.TryGetValue(key, out var cached)) return cached;
            var s = Build(dieId, Game2DDiceSkins.Of(dieId));
            _cache[key] = s;
            return s;
        }

        private static void PickFaces(string dieId, out int topF, out int leftF, out int rightF)
        {
            topF = 5; leftF = 3; rightF = 2;
            var faces = !string.IsNullOrEmpty(dieId) ? GameLoop.EquippedDie.FacesOf(dieId) : null;
            if (faces == null || faces.Length == 0) return;
            var uniq = new List<int>(6);
            for (int i = 0; i < faces.Length; i++)
            {
                int v = Mathf.Clamp(faces[i], 1, 6);
                if (!uniq.Contains(v)) uniq.Add(v);
            }
            uniq.Sort();
            if (uniq.Count == 1) { topF = leftF = rightF = uniq[0]; }
            else if (uniq.Count == 2) { rightF = uniq[0]; leftF = uniq[0]; topF = uniq[1]; }
            else
            {
                topF = uniq[uniq.Count - 1];
                leftF = uniq[uniq.Count / 2];
                rightF = uniq[0];
            }
        }

        private static KitSrc Build(string dieId, DiceSkin skin)
        {
            const int S = 16;
            var px = new Color32[S * S];
            if (skin == null) return new KitSrc { w = S, h = S, px = px };

            byte[] plate = skin.Cls(0);
            var fidx = new sbyte[S * S];
            var clsBuf = new byte[S * S];
            for (int i = 0; i < fidx.Length; i++) fidx[i] = -1;

            // 16×16 対称 2:1 アイソメ立方体 (内側 14×14 + 1px 黒縁取り)
            // Face IDs: 4 = Top (tier 0), 0 = Front-Left (tier 1), 3 = Front-Right (tier 2)
            for (int sx = 1; sx <= 14; sx++)
            {
                int d = (int)(Mathf.Abs(sx - 7.5f) * 0.5f);
                int yt = 1 + d;
                int ym = 7 - d;
                int yb = 14 - d;
                for (int sy = yt; sy <= yb; sy++)
                {
                    sbyte fi;
                    float uf, vf;
                    if (sy < ym)
                    {
                        fi = 4;
                        float dx = (sx - 7.5f) / 6.5f;
                        float dy = (sy - 4.0f) / 3.2f;
                        uf = (dx + dy) * 0.5f + 0.5f;
                        vf = (dy - dx) * 0.5f + 0.5f;
                    }
                    else if (sx <= 7)
                    {
                        fi = 0;
                        uf = (sx - 1.0f) / 6.5f;
                        vf = (sy - ym) / 7.2f;
                    }
                    else
                    {
                        fi = 3;
                        uf = (sx - 8.0f) / 6.5f;
                        vf = (sy - ym) / 7.2f;
                    }
                    int u = Mathf.Clamp((int)(uf * 18f), 0, 17);
                    int v = Mathf.Clamp((int)(vf * 18f), 0, 17);
                    byte cls = plate[v * 18 + u];
                    if (cls == 3) cls = 0; // 16×16 小アイコンでは欠け穴を省く
                    int idx = sy * S + sx;
                    fidx[idx] = fi;
                    clsBuf[idx] = cls;
                }
            }

            // 3 面に実際の代表出目 (最大 / 中央 / 最小) の 1px 分離ピップを打つ
            PickFaces(dieId, out int topF, out int leftF, out int rightF);
            StampPips(fidx, clsBuf, TopPips[Mathf.Clamp(topF, 1, 6) - 1]);
            StampPips(fidx, clsBuf, LeftPips[Mathf.Clamp(leftF, 1, 6) - 1]);
            StampPips(fidx, clsBuf, RightPips[Mathf.Clamp(rightF, 1, 6) - 1]);

            // DiceSkin.Color(cls, tier, odd) で 3 面シェーディング
            for (int sy = 0; sy < S; sy++)
            {
                for (int sx = 0; sx < S; sx++)
                {
                    int idx = sy * S + sx;
                    sbyte fi = fidx[idx];
                    if (fi < 0) continue;
                    int tier = fi == 4 ? 0 : fi == 0 ? 1 : 2;
                    bool odd = ((sx + sy) & 1) != 0;
                    var col = skin.Color(clsBuf[idx], tier, odd);
                    px[idx] = new Color32(col.r, col.g, col.b, 255);
                }
            }

            // 上面下稜線のベベルハイライト (+28) + 中央縦稜線ハイライト (+18)
            for (int sx = 2; sx <= 13; sx++)
            {
                int d = (int)(Mathf.Abs(sx - 7.5f) * 0.5f);
                int sy = (7 - d) - 1;
                int idx = sy * S + sx;
                if (fidx[idx] == 4 && clsBuf[idx] != DiceSkin.Pip)
                {
                    var c = px[idx];
                    px[idx] = new Color32((byte)Mathf.Min(255, c.r + 28), (byte)Mathf.Min(255, c.g + 28), (byte)Mathf.Min(255, c.b + 28), 255);
                }
            }
            for (int sy = 7; sy <= 13; sy++)
            {
                int idx = sy * S + 7;
                if (fidx[idx] == 0 && clsBuf[idx] != DiceSkin.Pip)
                {
                    var c = px[idx];
                    px[idx] = new Color32((byte)Mathf.Min(255, c.r + 18), (byte)Mathf.Min(255, c.g + 18), (byte)Mathf.Min(255, c.b + 18), 255);
                }
            }

            // 1px 暗縁取り (14, 12, 14)
            var solid = new bool[S * S];
            for (int i = 0; i < S * S; i++) solid[i] = px[i].a > 0;
            var edgeCol = new Color32(14, 12, 14, 255);
            for (int sy = 0; sy < S; sy++)
            {
                int row = sy * S;
                for (int sx = 0; sx < S; sx++)
                {
                    int idx = row + sx;
                    if (solid[idx]) continue;
                    if ((sx > 0 && solid[idx - 1]) || (sx + 1 < S && solid[idx + 1])
                        || (sy > 0 && solid[idx - S]) || (sy + 1 < S && solid[idx + S]))
                        px[idx] = edgeCol;
                }
            }

            return new KitSrc { w = S, h = S, px = px };
        }

        private static void StampPips(sbyte[] fidx, byte[] clsBuf, (int x, int y)[] pips)
        {
            for (int i = 0; i < pips.Length; i++)
            {
                int idx = pips[i].y * 16 + pips[i].x;
                if (fidx[idx] >= 0) clsBuf[idx] = DiceSkin.Pip;
            }
        }
    }
}
