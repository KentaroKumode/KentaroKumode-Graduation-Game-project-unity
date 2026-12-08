"""Kenney の 1-bit 素材 (CC0) から、 液晶の GUI で使う絵を焼く (2026-12-05)。

元の絵: このフォルダの onebit_mono.png (1-Bit Pack の monochrome-transparent_packed.png) と
        keys_white.png (Input Prompts Pixel 1-Bit の tilemap_white_packed.png)。 どちらも 16×16 のマス。

出すもの:
  1. Assets/Resources/Fonts/kenney_glyphs.bytes ── ドット字 (Game2DJpFont) と同じ形式 (MJF2・高さ 12) の追加の字。
     キーの絵 (0〜9・A〜Z・Esc・Space・矢印) と小さい印 (砂時計・!) を私用領域 U+E000〜 に入れる。
     文の中に混ぜて打てる (幅の計算・折り返し・切り詰めも字と同じに効く)。
     キーの絵は元が 13 行なので、 中の空いた行を 1 行抜いて 12 行にする (縮めない・画素は変えない)。
  2. Assets/Scripts/UI/Game2D/KeyGlyph.cs ── 字の番号の定数 (このスクリプトが書く・手で直さない)。
  3. Assets/Resources/Game2D/Icons/mono/<名前>.png.bytes ── 1 色 (白) の 16×16 の絵。 描く時に色を乗せる (天候)。
  4. Assets/Resources/Game2D/Icons/guard.png.bytes ── 戦闘の「構え」の印 (色つき・ほかの印と同じ置き場)。

使い方: python Tools/kenney/bake_kenney.py
"""
import os, struct
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.join(HERE, '..', '..')
T = 16
CELL = 12
ONE = Image.open(os.path.join(HERE, 'onebit_mono.png')).convert('RGBA')
KEY = Image.open(os.path.join(HERE, 'keys_white.png')).convert('RGBA')


def mask(sheet, c, r):
    t = sheet.crop((c * T, r * T, c * T + T, r * T + T))
    return [[t.getpixel((x, y))[3] >= 128 for x in range(T)] for y in range(T)]


def bbox(m):
    ys = [y for y in range(T) if any(m[y])]; xs = [x for x in range(T) if any(m[y][x] for y in range(T))]
    return [row[xs[0]:xs[-1] + 1] for row in m[ys[0]:ys[-1] + 1]]


def fit_cap(m):
    """キーの絵 (13 行) を 12 行にする: 上下の縁 2 行ずつを除いた中で、 下にある空いた行 (縁の線だけの行) を 1 つ抜く。"""
    if len(m) <= CELL: return m
    edge = m[3]
    for y in range(len(m) - 3, 2, -1):
        if m[y] == edge and m[y - 1] == edge: return m[:y] + m[y + 1:]
    raise SystemExit('空いた行が見つからない')


# キー: (定数名, 列, 行)
KEYS = [('Esc', 17, 0), ('Space', 17, 4), ('Up', 30, 4), ('Right', 31, 4), ('Down', 32, 4), ('Left', 33, 4)]
KEYS += [('D%d' % ((i + 1) % 10), 17 + i, 1) for i in range(10)]
for row, letters, c0 in ((2, 'QWERTYUIOP', 17), (3, 'ASDFGHJKL', 18), (4, 'ZXCVBNM', 19)):
    KEYS += [(ch, c0 + i, row) for i, ch in enumerate(letters)]
# 小さい印 (12 行に収まる物だけ・上下の中央へ)
MARKS = [('Hourglass', 39, 12), ('Bang', 35, 13)]

glyphs = []      # (定数名, 行の並び)
for name, c, r in KEYS: glyphs.append((name, fit_cap(bbox(mask(KEY, c, r)))))
for name, c, r in MARKS:
    m = bbox(mask(ONE, c, r)); assert len(m) <= CELL, name
    pad = (CELL - len(m)) // 2; blank = [False] * len(m[0])
    glyphs.append((name, [blank] * pad + m + [blank] * (CELL - len(m) - pad)))

out = bytearray(b'MJF2') + bytes([CELL]) + struct.pack('<i', len(glyphs))
for i, (name, m) in enumerate(glyphs):
    assert len(m) == CELL and len(m[0]) <= 16, name
    out += struct.pack('<IB', 0xE000 + i, len(m[0]) + 1)
    for row in m: out += struct.pack('<H', sum(1 << (15 - x) for x, v in enumerate(row) if v))
open(os.path.join(ROOT, 'Assets', 'Resources', 'Fonts', 'kenney_glyphs.bytes'), 'wb').write(out)

cs = ['// このファイルは Tools/kenney/bake_kenney.py が書く (手で直さない)。',
      'namespace UI.Game2D',
      '{',
      '    /// <summary>液晶のドット字に混ぜて打てるキーの絵と小さい印 (Kenney の 1-bit 素材・CC0)。 字は Resources/Fonts/kenney_glyphs.bytes。',
      '    /// 例: <c>KeyGlyph.Esc + " で閉じる"</c>。 D0〜D9 は数字のキー。</summary>',
      '    public static class KeyGlyph',
      '    {']
for i, (name, _) in enumerate(glyphs): cs.append('        public const string %s = "\\u%04X";' % (name, 0xE000 + i))
cs += ['', '        /// <summary>数字のキー (0〜9)。</summary>',
       '        public static string Digit(int n) => ((char)(0xE000 + %d + (n + 9) %% 10)).ToString();' % next(i for i, (n, _) in enumerate(glyphs) if n == 'D1'),
       '    }', '}', '']
open(os.path.join(ROOT, 'Assets', 'Scripts', 'UI', 'Game2D', 'KeyGlyph.cs'), 'w', encoding='utf-8').write('\n'.join(cs))

# 1 色の絵 (天候)。 WeatherKind の絵の名前 (Game2DNavExtras.WeatherIcons) と同じ名前で置く。 霧・雹は合う絵が無いので置かない (字のまま)
MONO = {'still': (27, 11), 'sand': (26, 11), 'snow': (30, 12), 'bag': (47, 4), 'sword': (34, 6)}      # bag = 航行の持ち物のボタン, sword = コンボ基礎攻撃アイコン
d = os.path.join(ROOT, 'Assets', 'Resources', 'Game2D', 'Icons', 'mono'); os.makedirs(d, exist_ok=True)
for name, (c, r) in MONO.items():
    ONE.crop((c * T, r * T, c * T + T, r * T + T)).save(os.path.join(d, name + '.png.bytes'), format='PNG')

# 構え (戦闘の印・色つき): 盾。 色は Game2DBattleFx.MarkBuff (#8fc4ff)
m = bbox(mask(ONE, 37, 4)); img = Image.new('RGBA', (len(m[0]), len(m)), (0, 0, 0, 0))
for y, row in enumerate(m):
    for x, v in enumerate(row):
        if v: img.putpixel((x, y), (0x8f, 0xc4, 0xff, 255))
img.save(os.path.join(ROOT, 'Assets', 'Resources', 'Game2D', 'Icons', 'guard.png.bytes'), format='PNG')

print('字 %d・1 色の絵 %d・構え %dx%d' % (len(glyphs), len(MONO), img.width, img.height))

# 確かめ: 焼いた字を読み戻して、 キーの絵が 12 行・幅 16 以下になっているか
b = open(os.path.join(ROOT, 'Assets', 'Resources', 'Fonts', 'kenney_glyphs.bytes'), 'rb').read()
assert b[:4] == b'MJF2' and b[4] == CELL and struct.unpack('<i', b[5:9])[0] == len(glyphs)
assert len(b) == 9 + len(glyphs) * (5 + 2 * CELL)
