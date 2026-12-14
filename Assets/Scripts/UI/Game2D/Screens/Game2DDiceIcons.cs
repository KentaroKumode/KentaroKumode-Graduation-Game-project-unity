using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 全 20 種の <see cref="Game2DDiceSkins"/> から、作者調整済みの 16×16 3 面アイソメテンプレート
    /// （内寸 14×15・1/2/3 明瞭ピップ・1px 暗縁取り）でアイテム賽アイコンを生成・キャッシュする。
    /// ショップ棚 (<c>32×32</c> 2× 表示)・賽交換・インベントリ・報酬カード・図鑑 (<see cref="Game2DKit.ItemIcon"/>) で共通利用する。
    /// </summary>
    public static class Game2DDiceIcons
    {
        private static readonly Dictionary<string, KitSrc> _cache = new Dictionary<string, KitSrc>();

        // 作者調整済み 16×16 ベーステンプレート (T=上面 / L=左面 / D=右面 / R=出目 / .=透過)
        private static readonly string[] Mask16 =
        {
            "......TTTT......",
            "....TTTTTTTT....",
            "..TTTTTRRTTTTT..",
            ".TTTTTTRRTTTTTT.",
            ".LTTTTTTTTTTTTD.",
            ".LLLTTTTTTTTDDD.",
            ".LRLLLTTTTDDDRD.",
            ".LLLLLLLDDDDDDD.",
            ".LLLLLLLDDDDDDD.",
            ".LLLLLLLDDDRDDD.",
            ".LLLLLLLDDDDDDD.",
            ".LLLLLLLDDDDDDD.",
            "..LLLLRLDRDDDD..",
            "....LLLLDDDD....",
            "......LLDD......",
            "................",
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _cache.Clear();

        /// <summary>指定ダイス ID の 16×16 立体アイコンを返す (初回のみ生成しキャッシュ)。</summary>
        public static KitSrc Icon16(string dieId)
        {
            string key = string.IsNullOrEmpty(dieId) ? "" : dieId;
            if (_cache.TryGetValue(key, out var cached)) return cached;
            var s = Build(Game2DDiceSkins.Of(dieId));
            _cache[key] = s;
            return s;
        }

        private static KitSrc Build(DiceSkin skin)
        {
            const int S = 16;
            var px = new Color32[S * S];
            if (skin == null) return new KitSrc { w = S, h = S, px = px };

            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(0, 0, 0, 255);
            var topRidge = skin.Decor == DiceDecorKind.Clock
                ? skin.Rim
                : DiceSkin.Mix(skin.Top, white, 0.22f);
            var leftSpine = skin.Decor == DiceDecorKind.Clock
                ? skin.Rim
                : DiceSkin.Mix(skin.Well, white, 0.16f);
            var rightSpine = DiceSkin.Mix(skin.Side, black, 0.18f);

            // 1) 3 面ベース色＋出目配置 (作者テンプレート厳守)
            for (int y = 0; y < S; y++)
            {
                string row = Mask16[y];
                int rowOff = y * S;
                for (int x = 0; x < S; x++)
                {
                    char ch = row[x];
                    if (ch == '.') continue;
                    if (ch == 'R')
                    {
                        // 上面 2×2 ピップ右下 (8,3) のみ照りハイライト
                        px[rowOff + x] = (x == 8 && y == 3) ? skin.PipHiCol : skin.PipCol;
                    }
                    else if (ch == 'T')
                    {
                        bool ridge = y + 1 < S && (Mask16[y + 1][x] == 'L' || Mask16[y + 1][x] == 'D');
                        px[rowOff + x] = ridge ? topRidge : skin.Top;
                    }
                    else if (ch == 'L')
                    {
                        px[rowOff + x] = x == 7 ? leftSpine : skin.Well;
                    }
                    else // 'D'
                    {
                        px[rowOff + x] = x == 8 ? rightSpine : skin.Side;
                    }
                }
            }

            // 2) 外縁の控えめな材質アクセント (ピップ 'R' には絶対に上書きしない)
            ApplyIcon16Accent(px, skin);

            // 3) 1px 暗縁取り (4 近傍)
            var solid = new bool[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                    solid[y * S + x] = Mask16[y][x] != '.';

            var edgeCol = Game2DDiceRoll.OutlineCol;
            for (int y = 0; y < S; y++)
            {
                int rowOff = y * S;
                for (int x = 0; x < S; x++)
                {
                    if (solid[rowOff + x]) continue;
                    if ((x > 0 && solid[rowOff + x - 1])
                        || (x + 1 < S && solid[rowOff + x + 1])
                        || (y > 0 && solid[rowOff - S + x])
                        || (y + 1 < S && solid[rowOff + S + x]))
                    {
                        px[rowOff + x] = edgeCol;
                    }
                }
            }

            return new KitSrc { w = S, h = S, px = px };
        }

        private static void PaintSafe(Color32[] px, int x, int y, Color32 col)
        {
            if (x < 0 || x >= 16 || y < 0 || y >= 16) return;
            char ch = Mask16[y][x];
            if (ch == '.' || ch == 'R') return;
            px[y * 16 + x] = col;
        }

        private static void ApplyIcon16Accent(Color32[] px, DiceSkin skin)
        {
            switch (skin.Decor)
            {
                case DiceDecorKind.Clock:
                    // 黒硝子＋黄金の真鍮外縁 (上辺・下辺・左右端の 1px のみ)
                    for (int x = 6; x <= 9; x++) { PaintSafe(px, x, 0, skin.Rim); PaintSafe(px, x, 14, skin.RimDark); }
                    for (int y = 4; y <= 11; y++) { PaintSafe(px, 1, y, skin.Rim); PaintSafe(px, 14, y, skin.RimDark); }
                    PaintSafe(px, 4, 1, skin.Rim); PaintSafe(px, 5, 1, skin.Rim);
                    PaintSafe(px, 10, 1, skin.Rim); PaintSafe(px, 11, 1, skin.Rim);
                    PaintSafe(px, 4, 13, skin.RimDark); PaintSafe(px, 5, 13, skin.RimDark);
                    PaintSafe(px, 10, 13, skin.RimDark); PaintSafe(px, 11, 13, skin.RimDark);
                    break;
                case DiceDecorKind.Ember:
                case DiceDecorKind.Curse:
                    // ピップから完全に離れた下端・角の 3px のみ発光ライン
                    PaintSafe(px, 1, 10, skin.Accent);
                    PaintSafe(px, 2, 11, skin.Accent);
                    PaintSafe(px, 13, 11, skin.Accent);
                    break;
                case DiceDecorKind.Rust:
                case DiceDecorKind.Patina:
                    PaintSafe(px, 1, 5, skin.Accent);
                    PaintSafe(px, 1, 9, skin.Accent);
                    PaintSafe(px, 14, 10, skin.Accent);
                    break;
                case DiceDecorKind.Ring:
                    PaintSafe(px, 13, 3, skin.Accent);
                    PaintSafe(px, 14, 4, skin.Accent);
                    break;
                case DiceDecorKind.SilverLine:
                    PaintSafe(px, 6, 0, skin.Accent);
                    PaintSafe(px, 9, 0, skin.Accent);
                    PaintSafe(px, 1, 7, skin.Accent);
                    PaintSafe(px, 14, 7, skin.Accent);
                    break;
                case DiceDecorKind.Lacquer:
                case DiceDecorKind.Brass:
                case DiceDecorKind.Metal:
                    PaintSafe(px, 6, 0, skin.Accent);
                    PaintSafe(px, 7, 0, skin.Accent);
                    PaintSafe(px, 4, 1, skin.Accent);
                    break;
            }
        }
    }
}
