using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 説明文の中のゲーム内用語を強調して描き、 ポインタを乗せた用語の説明を吹き出しで出す (2026-11-27・作者の方針)。
    /// 用語と説明の正本は <see cref="KeywordGlossary"/>。 描く時に用語の位置 (<see cref="Hit"/>) を集め、 呼ぶ側がポインタの位置で <see cref="At"/> を引く。
    /// </summary>
    public static class TermText
    {
        public struct Hit { public RectInt r; public string term; }

        /// <summary>用語の字の色 (アンティーク青銅・くすみ緑青)。</summary>
        public static readonly Color32 Col = new Color32(0x96, 0xc8, 0xa4, 255);
        /// <summary>ホバー可能用語の点線下線色 (A-11: CRT・暗いカード上でも視認できる明度へ底上げ)。</summary>
        public static readonly Color32 UnderlineCol = new Color32(0x8c, 0xc2, 0x9c, 255);
        private const int TipW = 200, TipAvoidW = 152, Pad = 4;

        /// <summary>1× dot 用語の直下に 1px 点線下線を引く (行間 1px 空けて次行へ干渉しない位置)。</summary>
        public static void DrawUnderline(KitPix p, int x, int y, int w)
        {
            if (p == null || w < 4) return;
            int uy = y + Game2DJpFont.Cell;
            if (uy < 0 || uy >= p.h) return;
            for (int dx = 0; dx < w - 1; dx += 2) p.Set(x + dx, uy, UnderlineCol);
        }

        /// <summary>高精細バッファ (DK 画素/dot) 上に用語の点線下線を引く。</summary>
        public static void DrawUnderlineHi(KitPix f, int x, int y, int wPx, int dk, int pitchPx)
        {
            if (f == null || wPx < dk * 3 || dk <= 0) return;
            int lh = Mathf.Max(1, dk - 1);
            int maxUy = y + Mathf.Max(Game2DJpFont.Cell * dk - lh, pitchPx - lh - 1);
            int uy = Mathf.Min(y + (Game2DJpFont.Cell - 1) * dk + Mathf.Max(1, dk - 1), maxUy);
            if (uy < 0 || uy + lh > f.h) return;
            int step = dk * 2;
            int dash = Mathf.Max(1, dk);
            for (int dx = 0; dx + dash <= wPx - dk / 2; dx += step)
                f.Rect(x + dx, uy, dash, lh, UnderlineCol);
        }

        /// <summary>1 行を描く (改行しない)。 hits が null でなければ用語の位置を足し、ホバー可能を示す点線下線を引く。 戻り値 = 描いた幅。</summary>
        public static int Draw(KitPix p, string s, int x, int y, Color32 c, List<Hit> hits)
        {
            int cx = x;
            foreach (var (text, term) in KeywordGlossary.Spans(s))
            {
                int w = Game2DJpFont.Draw(p, text, cx, y, term != null ? Col : c);
                if (term != null && hits != null)
                {
                    DrawUnderline(p, cx, y, w);
                    hits.Add(new Hit { r = new RectInt(cx, y, w, Game2DJpFont.LineH), term = term });
                }
                cx += w;
            }
            return cx - x;
        }

        /// <summary>幅 maxW で折り返して描く。 戻り値 = 行数。</summary>
        public static int Wrap(KitPix p, string s, int x, int y, int maxW, Color32 c, List<Hit> hits, int maxLines = 99)
        {
            var lines = Game2DJpFont.Lines(s, maxW);
            int n = Mathf.Min(lines.Count, maxLines);
            for (int i = 0; i < n; i++) Draw(p, lines[i], x, y + i * Game2DJpFont.LineH, c, hits);
            return n;
        }

        /// <summary>点 (x, y) にある用語 (無ければ null)。</summary>
        public static string At(List<Hit> hits, int x, int y, out RectInt where)
        {
            where = default;
            if (hits != null) foreach (var h in hits) if (h.r.Contains(new Vector2Int(x, y))) { where = h.r; return h.term; }
            return null;
        }

        /// <summary>用語の説明の吹き出し。 anchor (用語の位置) の下に、 作図面の中へ収まるように置く。</summary>
        public static void Tip(KitPix p, string term, RectInt anchor) => Tip(p, term, anchor, default);

        /// <summary>用語の説明の吹き出し。<paramref name="avoid"/> が指定されている場合はそのカード本体を避けて横側または上下余白へ配置する (B-3)。</summary>
        public static void Tip(KitPix p, string term, RectInt anchor, RectInt avoid)
        {
            string desc = KeywordGlossary.Explain(term);
            if (string.IsNullOrEmpty(desc)) return;
            int LH = Game2DJpFont.LineH;
            bool hasAvoid = avoid.width > 0 && avoid.height > 0;
            int wrapW = hasAvoid ? TipAvoidW : TipW;
            var lines = Game2DJpFont.Lines(desc, wrapW);
            int w = 0; foreach (var l in lines) w = Mathf.Max(w, Game2DJpFont.Width(l));
            w += 2 * Pad; int h = lines.Count * LH + 2 * Pad;
            int x, y;
            if (hasAvoid)
            {
                int rightX = avoid.xMax + 4;
                int leftX = avoid.x - w - 4;
                if (rightX + w <= p.w - 2)
                {
                    x = rightX;
                    y = Mathf.Clamp(anchor.y - 2, 4, Mathf.Max(4, p.h - h - 4));
                }
                else if (leftX >= 2)
                {
                    x = leftX;
                    y = Mathf.Clamp(anchor.y - 2, 4, Mathf.Max(4, p.h - h - 4));
                }
                else
                {
                    x = Mathf.Clamp(avoid.x + (avoid.width - w) / 2, 2, Mathf.Max(2, p.w - w - 2));
                    y = avoid.y - h - 2 >= 2 ? avoid.y - h - 2 : Mathf.Min(p.h - h - 2, avoid.yMax + 2);
                }
            }
            else
            {
                x = Mathf.Clamp(anchor.x, 0, Mathf.Max(0, p.w - w - 1));
                y = anchor.yMax + 2;
                if (y + h + 1 > p.h) y = Mathf.Max(0, anchor.y - 2 - h);
            }
            p.TipBox(x, y, w, h, Game2DKit.Dark, Game2DKit.K5bGoldMid);
            for (int i = 0; i < lines.Count; i++) Game2DJpFont.Draw(p, lines[i], x + Pad, y + Pad + i * LH, Game2DKit.Ink);
        }
    }
}
