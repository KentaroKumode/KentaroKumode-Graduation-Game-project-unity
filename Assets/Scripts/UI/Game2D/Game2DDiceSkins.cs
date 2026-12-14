using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>全 20 種の賽の統一材質テーブル (A-9 リワーク 2026-12-14)。
    /// <para>全種で中央の出目盤 (Well) と出目色 (PipCol) の輝度差 100 以上を保証し、
    /// 材質の装飾 (Decor) は外周 2px 枠のみへ集約する。着地 A-3 / 挿込 18×18 / 3D 回転 / 16×16 アイコンが全てこれを参照する。</para></summary>
    public static class Game2DDiceSkins
    {
        private static Color32 C(byte r, byte g, byte b) => new Color32(r, g, b, 255);

        private static readonly Dictionary<string, DiceSkin> By = new Dictionary<string, DiceSkin>
        {
            // (Top, Rim, RimDark, Well, Side, Pip, PipHi, Accent, Decor)
            { GameLoop.DieIds.Starting,   new DiceSkin(C(236, 226, 200), C(224, 212, 184), C(162, 150, 124), C(206, 194, 166), C(128, 120, 102), C(38,  34,  32),  C(118, 110, 98),  C(146, 132, 106), DiceDecorKind.Chip) },
            { GameLoop.DieIds.Pumice,     new DiceSkin(C(224, 224, 216), C(206, 206, 198), C(148, 150, 144), C(192, 192, 184), C(116, 118, 116), C(48,  50,  52),  C(108, 112, 114), C(140, 142, 136), DiceDecorKind.Pores) },
            { GameLoop.DieIds.RustyNail,  new DiceSkin(C(132, 118, 118), C(156, 92,  54),  C(92,  54,  42),  C(76,  72,  78),  C(44,  42,  48),  C(242, 158, 92),  C(255, 222, 174), C(178, 92,  46),  DiceDecorKind.Rust) },
            { GameLoop.DieIds.Scavenger,  new DiceSkin(C(206, 164, 114), C(190, 146, 96),  C(128, 94,  62),  C(172, 132, 88),  C(98,  70,  48),  C(40,  28,  22),  C(96,  72,  56),  C(228, 194, 138), DiceDecorKind.Dent) },
            { GameLoop.DieIds.Dull,       new DiceSkin(C(194, 202, 214), C(176, 184, 196), C(106, 114, 130), C(146, 152, 164), C(72,  78,  94),  C(24,  26,  36),  C(92,  98,  114), C(224, 232, 242), DiceDecorKind.Metal) },
            { GameLoop.DieIds.Ember,      new DiceSkin(C(78,  66,  68),  C(72,  60,  62),  C(38,  30,  34),  C(46,  40,  44),  C(28,  24,  28),  C(255, 148, 48),  C(255, 236, 164), C(232, 84,  30),  DiceDecorKind.Ember) },
            { GameLoop.DieIds.Ferry,      new DiceSkin(C(148, 192, 190), C(132, 176, 176), C(76,  116, 126), C(110, 154, 156), C(52,  86,  100), C(18,  32,  44),  C(76,  112, 126), C(206, 238, 234), DiceDecorKind.Wave) },
            { GameLoop.DieIds.NightWatch, new DiceSkin(C(76,  92,  140), C(66,  80,  126), C(34,  42,  74),  C(44,  54,  92),  C(22,  28,  52),  C(238, 226, 170), C(255, 250, 224), C(140, 164, 220), DiceDecorKind.Moon) },
            { GameLoop.DieIds.Scale,      new DiceSkin(C(240, 204, 114), C(226, 186, 94),  C(144, 108, 48),  C(204, 164, 78),  C(108, 78,  38),  C(42,  30,  20),  C(118, 90,  50),  C(255, 240, 186), DiceDecorKind.Brass) },
            { GameLoop.DieIds.Reverse,    new DiceSkin(C(76,  76,  86),  C(66,  66,  76),  C(30,  30,  38),  C(44,  44,  52),  C(20,  20,  26),  C(232, 226, 208), C(255, 252, 242), C(140, 140, 156), DiceDecorKind.Diag) },
            { GameLoop.DieIds.OldCoin,    new DiceSkin(C(194, 158, 96),  C(118, 166, 142), C(96,  118, 92),  C(164, 130, 76),  C(92,  72,  46),  C(34,  26,  22),  C(96,  78,  56),  C(112, 178, 148), DiceDecorKind.Patina) },
            { GameLoop.DieIds.Link,       new DiceSkin(C(238, 230, 208), C(222, 212, 188), C(156, 144, 122), C(210, 202, 178), C(126, 116, 98),  C(168, 46,  44),  C(232, 124, 110), C(194, 98,  66),  DiceDecorKind.Ring) },
            { GameLoop.DieIds.Appraiser,  new DiceSkin(C(244, 246, 246), C(224, 230, 238), C(146, 162, 188), C(226, 230, 232), C(114, 130, 162), C(34,  58,  138), C(116, 148, 218), C(104, 134, 202), DiceDecorKind.Porcelain) },
            { GameLoop.DieIds.HeavyRead,  new DiceSkin(C(172, 138, 218), C(156, 122, 204), C(92,  68,  142), C(132, 98,  180), C(66,  46,  110), C(252, 236, 162), C(255, 252, 224), C(214, 188, 248), DiceDecorKind.Dew) },
            { GameLoop.DieIds.Gravestone, new DiceSkin(C(172, 178, 170), C(152, 160, 152), C(96,  102, 100), C(136, 142, 136), C(72,  78,  78),  C(32,  36,  36),  C(82,  88,  86),  C(108, 126, 104), DiceDecorKind.Crack) },
            { GameLoop.DieIds.Rewind,     new DiceSkin(C(132, 182, 232), C(114, 166, 218), C(62,  102, 156), C(86,  136, 194), C(44,  76,  128), C(242, 248, 252), C(255, 255, 255), C(194, 226, 252), DiceDecorKind.Swirl) },
            { GameLoop.DieIds.Clock,      new DiceSkin(C(88,  84,  96),  C(216, 174, 82),  C(138, 104, 44),  C(52,  50,  58),  C(34,  32,  40),  C(240, 200, 96),  C(255, 244, 192), C(242, 206, 114), DiceDecorKind.Clock) },
            { GameLoop.DieIds.Gamble,     new DiceSkin(C(216, 62,  66),  C(206, 52,  58),  C(122, 22,  30),  C(168, 32,  40),  C(96,  18,  28),  C(246, 240, 228), C(255, 255, 252), C(244, 162, 158), DiceDecorKind.Lacquer) },
            { GameLoop.DieIds.Straight,   new DiceSkin(C(152, 208, 168), C(196, 218, 206), C(86,  134, 106), C(114, 172, 134), C(54,  98,  78),  C(22,  42,  34),  C(74,  118, 94),  C(228, 244, 236), DiceDecorKind.SilverLine) },
            { GameLoop.DieIds.Cursed,     new DiceSkin(C(74,  54,  98),  C(66,  48,  88),  C(30,  22,  44),  C(40,  28,  56),  C(20,  14,  32),  C(154, 238, 86),  C(224, 255, 172), C(114, 198, 66),  DiceDecorKind.Curse) },
        };

        /// <summary>賽 id の材質。 表に無い id は最初の賽の材質。</summary>
        public static DiceSkin Of(string id) => id != null && By.TryGetValue(id, out var s) ? s : By[GameLoop.DieIds.Starting];
    }
}
