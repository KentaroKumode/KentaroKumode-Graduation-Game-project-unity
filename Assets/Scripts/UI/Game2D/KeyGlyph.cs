// このファイルは Tools/kenney/bake_kenney.py が書く (手で直さない)。
namespace UI.Game2D
{
    /// <summary>液晶のドット字に混ぜて打てるキーの絵と小さい印 (Kenney の 1-bit 素材・CC0)。 字は Resources/Fonts/kenney_glyphs.bytes。
    /// 例: <c>KeyGlyph.Esc + " で閉じる"</c>。 D0〜D9 は数字のキー。</summary>
    public static class KeyGlyph
    {
        public const string Esc = "\uE000";
        public const string Space = "\uE001";
        public const string Up = "\uE002";
        public const string Right = "\uE003";
        public const string Down = "\uE004";
        public const string Left = "\uE005";
        public const string D1 = "\uE006";
        public const string D2 = "\uE007";
        public const string D3 = "\uE008";
        public const string D4 = "\uE009";
        public const string D5 = "\uE00A";
        public const string D6 = "\uE00B";
        public const string D7 = "\uE00C";
        public const string D8 = "\uE00D";
        public const string D9 = "\uE00E";
        public const string D0 = "\uE00F";
        public const string Q = "\uE010";
        public const string W = "\uE011";
        public const string E = "\uE012";
        public const string R = "\uE013";
        public const string T = "\uE014";
        public const string Y = "\uE015";
        public const string U = "\uE016";
        public const string I = "\uE017";
        public const string O = "\uE018";
        public const string P = "\uE019";
        public const string A = "\uE01A";
        public const string S = "\uE01B";
        public const string D = "\uE01C";
        public const string F = "\uE01D";
        public const string G = "\uE01E";
        public const string H = "\uE01F";
        public const string J = "\uE020";
        public const string K = "\uE021";
        public const string L = "\uE022";
        public const string Z = "\uE023";
        public const string X = "\uE024";
        public const string C = "\uE025";
        public const string V = "\uE026";
        public const string B = "\uE027";
        public const string N = "\uE028";
        public const string M = "\uE029";
        public const string Hourglass = "\uE02A";
        public const string Bang = "\uE02B";

        /// <summary>数字のキー (0〜9)。</summary>
        public static string Digit(int n) => ((char)(0xE000 + 6 + (n + 9) % 10)).ToString();
    }
}
