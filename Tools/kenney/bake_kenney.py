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
  4. Assets/Resources/Game2D/Icons/*.png.bytes & reflect_*.png ── 戦闘アイコン・共通ハート・反射アイコン (1〜2色フラット＋1px縁)。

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

# 1 色の絵 (天候・UI 補助・ステータス能力アイコン)。 WeatherKind の絵の名前 (Game2DNavExtras.WeatherIcons) と同じ名前で置く。 霧・雹は合う絵が無いので置かない (字のまま)
MONO = {
    'still': (27, 11), 'sand': (26, 11), 'snow': (30, 12),
    'bag': (47, 4), 'status': (27, 0), 'sword': (34, 6),
    'stat_atk': (33, 8),   # ステータス画面: 攻撃 (樋入り幅広剣・chip_dmg の細剣と差別化)
    'stat_pen': (32, 3),   # ステータス画面: 貫通 (槍)
}
d = os.path.join(ROOT, 'Assets', 'Resources', 'Game2D', 'Icons', 'mono'); os.makedirs(d, exist_ok=True)
for name, (c, r) in MONO.items():
    ONE.crop((c * T, r * T, c * T + T, r * T + T)).save(os.path.join(d, name + '.png.bytes'), format='PNG')

# ステータス画面: 与ダメ (整備盤 chip_dmg (32,7) に太めの上矢印 ↑ を左上に合成した 16×16 1-bit)
img_dmg_up = ONE.crop((32 * T, 7 * T, 32 * T + T, 7 * T + T)).copy()
px_du = img_dmg_up.load()
for ay, row in enumerate(['..##..', '.####.', '######', '..##..', '..##..', '..##..']):
    for ax, ch in enumerate(row):
        if ch == '#':
            px_du[1 + ax, 1 + ay] = (255, 255, 255, 255)
img_dmg_up.save(os.path.join(d, 'stat_dmg_up.png.bytes'), format='PNG')

# ── Tier 1 戦闘アイコン・共通ハート・反射アイコン (案4: フチなし＋右下 1px 暗影・モチーフごと最大 2 色) ──
def shadow_icon(fg_map, w, h, sh_diag=(14, 12, 18, 196), sh_down=(14, 12, 18, 136)):
    """fg_map: dict[(x, y)] -> RGBA。 フチなし＋右下 (dx=+1,dy=+1) と直下 (dx=0,dy=+1) の 1px 半透明暗影を付けた (w+2)×(h+2) 画像を返す。"""
    img = Image.new('RGBA', (w + 2, h + 2), (0, 0, 0, 0))
    px = img.load()
    for (x, y) in fg_map:
        for dx, dy, scol in ((1, 1, sh_diag), (0, 1, sh_down)):
            nx, ny = x + dx, y + dy
            if (nx, ny) not in fg_map:
                cur = px[nx + 1, ny + 1]
                if scol[3] > cur[3]:
                    px[nx + 1, ny + 1] = scol
    for (x, y), col in fg_map.items():
        px[x + 1, y + 1] = col
    return img


def two_tone_mask(m, hi_col, lo_col):
    """左上側を hi_col・右下側 (右下端 1px または斜め下側) を lo_col の 2 色で塗り分ける (フラット2色・ぼかし無し)。"""
    h, w = len(m), len(m[0])
    fg = {}
    for y in range(h):
        for x in range(w):
            if not m[y][x]:
                continue
            # 右か下が輪郭外 (= 右下側の縁・影面) なら lo_col、 それ以外は hi_col
            edge_r = (x + 1 >= w) or (not m[y][x + 1])
            edge_b = (y + 1 >= h) or (not m[y + 1][x])
            fg[(x, y)] = lo_col if (edge_r or edge_b) else hi_col
    return fg


icons_dir = os.path.join(ROOT, 'Assets', 'Resources', 'Game2D', 'Icons')
os.makedirs(icons_dir, exist_ok=True)

# attack: Kenney (34, 7) bbox → 刃=白銀/鋼影 2色・柄/鍔=金/暗金 2色 + 右下 1px 暗影 (16×16)
m_atk = bbox(mask(ONE, 34, 7))
ha, wa = len(m_atk), len(m_atk[0])
thr_atk = int((wa + ha) * 0.36)
fg_atk = {}
for y in range(ha):
    for x in range(wa):
        if not m_atk[y][x]:
            continue
        edge_br = (x + 1 >= wa or not m_atk[y][x + 1]) or (y + 1 >= ha or not m_atk[y + 1][x])
        if x + (ha - 1 - y) < thr_atk:
            fg_atk[(x, y)] = (178, 126, 34, 255) if edge_br else (246, 206, 80, 255)
        else:
            fg_atk[(x, y)] = (164, 180, 202, 255) if edge_br else (238, 244, 252, 255)
img_atk = shadow_icon(fg_atk, wa, ha)
img_atk.save(os.path.join(icons_dir, 'attack.png.bytes'), format='PNG')

# heavy: Kenney (34, 7) 交差剣 → 刃=白銀/鋼影 2色・柄/鍔=鮮赤/深赤 2色 + 右下 1px 暗影 (16×16)
m_hvy = [[m_atk[y][x] or m_atk[y][wa - 1 - x] for x in range(wa)] for y in range(ha)]
thr_hvy = int(ha * 0.64)
fg_hvy = {}
for y in range(ha):
    for x in range(wa):
        if not m_hvy[y][x]:
            continue
        edge_br = (x + 1 >= wa or not m_hvy[y][x + 1]) or (y + 1 >= ha or not m_hvy[y + 1][x])
        if y >= thr_hvy:
            fg_hvy[(x, y)] = (156, 26, 32, 255) if edge_br else (236, 64, 56, 255)
        else:
            fg_hvy[(x, y)] = (164, 180, 202, 255) if edge_br else (238, 244, 252, 255)
img_hvy = shadow_icon(fg_hvy, wa, ha)
img_hvy.save(os.path.join(icons_dir, 'heavy.png.bytes'), format='PNG')

# guard: Kenney (37, 4) bbox → 淡シアン (154,234,255) + 濃シアン (66,172,226) 2色 + 右下 1px 暗影 (14×16)
m_grd = bbox(mask(ONE, 37, 4))
hg, wg = len(m_grd), len(m_grd[0])
fg_grd = two_tone_mask(m_grd, (154, 234, 255, 255), (66, 172, 226, 255))
img_grd = shadow_icon(fg_grd, wg, hg)
img_grd.save(os.path.join(icons_dir, 'guard.png.bytes'), format='PNG')

# poison: Kenney (35, 11) bbox → 細線リングのため左上側を鮮毒緑 (144,244,92)・右下側を深毒緑 (56,162,48) の 2 色 + 右下 1px 暗影 (16×16)
m_psn = bbox(mask(ONE, 35, 11))
hp, wp = len(m_psn), len(m_psn[0])
fg_psn = {}
for y in range(hp):
    for x in range(wp):
        if not m_psn[y][x]:
            continue
        top_left = (y == 0 or not m_psn[y - 1][x]) or (x == 0 or not m_psn[y][x - 1])
        fg_psn[(x, y)] = (144, 244, 92, 255) if (top_left and (x + y) % 2 == 0 or (y == 0 or not m_psn[y - 1][x])) else (56, 162, 48, 255)
img_psn = shadow_icon(fg_psn, wp, hp)
img_psn.save(os.path.join(icons_dir, 'poison.png.bytes'), format='PNG')

# bleed: 既存 8×12 雫シルエット → 鮮赤 (232,42,42) + 暗赤 (136,16,24) 2色 + 右下 1px 暗影 (10×14)
BLEED_SIL = [
    '...#....',
    '...##...',
    '..###...',
    '..####..',
    '.#####..',
    '.######.',
    '########',
    '########',
    '########',
    '########',
    '.######.',
    '..####..',
]
m_bld = [[ch == '#' for ch in row] for row in BLEED_SIL]
fg_bld = two_tone_mask(m_bld, (232, 42, 42, 255), (136, 16, 24, 255))
img_bld = shadow_icon(fg_bld, len(BLEED_SIL[0]), len(BLEED_SIL))
img_bld.save(os.path.join(icons_dir, 'bleed.png.bytes'), format='PNG')

# reflect_100.png / reflect_200.png (差し替え用 .png 仮置き): Kenney (37, 3) 2色 + 右下 1px 暗影 (14×16)
m_ref = bbox(mask(ONE, 37, 3))
hr, wr = len(m_ref), len(m_ref[0])
img_ref100 = shadow_icon(two_tone_mask(m_ref, (254, 222, 84, 255), (192, 136, 34, 255)), wr, hr)
img_ref200 = shadow_icon(two_tone_mask(m_ref, (236, 68, 58, 255), (152, 22, 30, 255)), wr, hr)
img_ref100.save(os.path.join(icons_dir, 'reflect_100.png'), format='PNG')
img_ref200.save(os.path.join(icons_dir, 'reflect_200.png'), format='PNG')

# heart_red.png.bytes / heart_gold.png.bytes (戦闘・航行・休憩・報酬共通ハート): Kenney (39, 10) 2色 + 右下 1px 暗影 (12×10)
m_hrt = bbox(mask(ONE, 39, 10))
hh, wh = len(m_hrt), len(m_hrt[0])
img_hred = shadow_icon(two_tone_mask(m_hrt, (236, 64, 58, 255), (160, 24, 34, 255)), wh, hh)
img_hgld = shadow_icon(two_tone_mask(m_hrt, (252, 218, 96, 255), (188, 132, 36, 255)), wh, hh)
img_hred.save(os.path.join(icons_dir, 'heart_red.png.bytes'), format='PNG')
img_hgld.save(os.path.join(icons_dir, 'heart_gold.png.bytes'), format='PNG')

# ── Tier 2 共通 UI アイコン群 (案4: フチなし＋右下 1px 半透明暗影・モチーフごと最大 2 色) ──
def pattern_icon(rows, palette_map):
    """文字マップから (w, h) fg_map を構築して shadow_icon を返す。"""
    h, w = len(rows), len(rows[0])
    fg = {}
    for y, row in enumerate(rows):
        for x, ch in enumerate(row):
            if ch in palette_map:
                fg[(x, y)] = palette_map[ch]
    return shadow_icon(fg, w, h)


def mono_file_mask(name):
    """Icons/mono/<name>.png.bytes から tight bbox マスクを取り出す (既存 fog/hail/crumble/sink 用)。"""
    im = Image.open(os.path.join(d, name + '.png.bytes')).convert('RGBA')
    mw, mh = im.size
    m = [[im.getpixel((x, y))[3] >= 128 for x in range(mw)] for y in range(mh)]
    return bbox(m)


def thin_two_tone(m, hi_col, lo_col):
    """細線シルエット用: 上・左の輪郭面を hi_col、それ以外を lo_col (潰れ防止)。"""
    h, w = len(m), len(m[0])
    fg = {}
    for y in range(h):
        for x in range(w):
            if not m[y][x]:
                continue
            top_left = (y == 0 or not m[y - 1][x]) or (x == 0 or not m[y][x - 1])
            fg[(x, y)] = hi_col if top_left else lo_col
    return fg


tier2_icons = {}

# 1) ui_coin (14×12: Kenney K2 (41, 4) 12×10 3段積み金貨・2色 + 暗影)
m_coin = bbox(mask(ONE, 41, 4))
hc, wc = len(m_coin), len(m_coin[0])
tier2_icons['ui_coin'] = shadow_icon(
    two_tone_mask(m_coin, (252, 214, 84, 255), (184, 122, 34, 255)), wc, hc
)

# 2) ui_lock (9×10: 7×8 フラット金錠前記号・1〜2色 + 暗影、リアル多材質塗り廃止)
tier2_icons['ui_lock'] = pattern_icon([
    '..HHH..',
    '.H...L.',
    '.H...L.',
    'HHHHHLL',
    'HHH.HLL',
    'HHH.HLL',
    'HHHHLLL',
    'HLLLLLL',
], {
    'H': (244, 198, 76, 255), 'L': (178, 126, 36, 255),
})

# 3) ui_hourglass (9×10: 7×8 フラット骨色/真鍮砂時計記号・2色 + 暗影)
tier2_icons['ui_hourglass'] = pattern_icon([
    'HHHHHHL',
    '.HH..L.',
    '..H.L..',
    '...H...',
    '..H.L..',
    '.H.H.L.',
    '.HHHHLL',
    'LLLLLLL',
], {
    'H': (236, 226, 200, 255), 'L': (158, 142, 112, 255),
})

# 4) ui_reroll (13×13: 11×11 双弧リロール矢印・2色 + 暗影、19px ボタン内へクリーンに収容)
tier2_icons['ui_reroll'] = pattern_icon([
    '...HHHHH...',
    '.HH....HLL.',
    '.H......HLL',
    'H......LLLL',
    'H........L.',
    '...........',
    '.H........L',
    'HHHH......L',
    'HHLL.....LL',
    '.LLL....LL.',
    '...LLLLL...',
], {'H': (250, 228, 152, 255), 'L': (184, 138, 54, 255)})

# 5) ui_bolt (8×12: 6×10 鋭角クラシック雷・白金 + 充電琥珀 2色 + 暗影)
tier2_icons['ui_bolt'] = pattern_icon([
    '...H..',
    '..HH..',
    '.HHH..',
    'HHHL..',
    'HHLLLL',
    '..LLLL',
    '..LLL.',
    '.LLL..',
    '.LL...',
    'L.....',
], {'H': (255, 248, 198, 255), 'L': (236, 172, 42, 255)})

# 6) ui_deck / ui_discard / ui_exile (Battle HUD v2 K3 確定: Kenney 1:1 ネイティブカード + ui_exile 現行維持)
def kenney_card_icon(col, row, fg_hi, fg_lo, bg_fill):
    """Kenney onebit_mono.png の 16×16 タイルから実寸 bbox (12×14) を無拡縮抽出し、2色＋中塗りで焼成する。"""
    m = bbox(mask(ONE, col, row))
    h, w = len(m), len(m[0])
    img = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    px = img.load()
    for y in range(1, h - 1):
        for x in range(1, w - 1):
            px[x, y] = bg_fill
    for y in range(h):
        for x in range(w):
            if not m[y][x]:
                continue
            edge_br = (x + 1 >= w or not m[y][x + 1]) or (y + 1 >= h or not m[y + 1][x])
            px[x, y] = fg_lo if edge_br else fg_hi
    return img


# ui_deck (12×14: Kenney (19,17) 格子裏カード・象牙/青)
tier2_icons['ui_deck'] = kenney_card_icon(
    19, 17,
    fg_hi=(238, 232, 212, 255), fg_lo=(178, 170, 146, 255), bg_fill=(46, 92, 168, 255),
)
# ui_discard (12×14: Kenney (20,16) A♥ 表カード・反転明灰フェイス＋暗灰記号)
tier2_icons['ui_discard'] = kenney_card_icon(
    20, 16,
    fg_hi=(110, 114, 124, 255), fg_lo=(84, 88, 96, 255), bg_fill=(206, 208, 214, 255),
)
# ui_exile (10×11: 8×9 鋭角矩形が斜めに真っ二つに裂けた除外札・現行維持)
tier2_icons['ui_exile'] = pattern_icon([
    'HHHHH...',
    'H...H..L',
    'H..H..LL',
    'H.H..L.L',
    'HH..L..L',
    'H..L...L',
    '..L....L',
    '.L.....L',
    '.LLLLLLL',
], {
    'H': (222, 122, 150, 255), 'L': (148, 66, 92, 255),
})


def flat_outlined_icon(rows, fg_col, edge_col=(10, 8, 14, 240)):
    """カード特性バッジ用: 単色フラット + 8近傍 1px 暗縁 (内影・2色シェードなし)。"""
    ys = [y for y, row in enumerate(rows) if any(ch != '.' for ch in row)]
    xs = [x for row in rows for x, ch in enumerate(row) if ch != '.']
    x0, x1 = min(xs), max(xs)
    y0, y1 = min(ys), max(ys)
    w, h = x1 - x0 + 1, y1 - y0 + 1
    fg = {(x, y) for y in range(h) for x in range(w) if rows[y0 + y][x0 + x] != '.'}
    img = Image.new('RGBA', (w + 2, h + 2), (0, 0, 0, 0))
    px = img.load()
    for (x, y) in fg:
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                if dx == 0 and dy == 0:
                    continue
                nx, ny = x + dx, y + dy
                if (nx, ny) not in fg:
                    px[nx + 1, ny + 1] = edge_col
    for (x, y) in fg:
        px[x + 1, y + 1] = fg_col
    return img


# 6b) ui_card_exile (10×11: 使い切り D4・ui_exile 同一形状・単色ローズ + 1px 暗縁)
tier2_icons['ui_card_exile'] = flat_outlined_icon([
    '#####...',
    '#...#..#',
    '#..#..##',
    '#.#..#.#',
    '##..#..#',
    '#..#...#',
    '..#....#',
    '.#.....#',
    '.#######',
], (232, 128, 152, 255))

# 6c) ui_card_pin (9×11: 常設 A・画鋲ピン・単色氷青 + 1px 暗縁)
tier2_icons['ui_card_pin'] = flat_outlined_icon([
    '..#####..',
    '..#####..',
    '...###...',
    '...###...',
    '.#######.',
    '.#######.',
    '....#....',
    '....#....',
    '....#....',
], (142, 218, 248, 255))

# 7) ui_check_off / ui_check_on (11×11: アンティーク真鍮チェックボックス + 金チェック)
def make_checkbox(checked):
    img = Image.new('RGBA', (11, 11), (0, 0, 0, 0))
    px = img.load()
    edge = (10, 8, 10, 255)
    rim_hi = (232, 196, 112, 255) if checked else (158, 134, 92, 255)
    rim_lo = (148, 112, 52, 255) if checked else (94, 82, 64, 255)
    well = (36, 28, 18, 255) if checked else (20, 17, 14, 255)
    for y in range(11):
        for x in range(11):
            if x == 0 or y == 0 or x == 10 or y == 10:
                px[x, y] = edge
            elif x == 1 or y == 1:
                px[x, y] = rim_hi
            elif x == 9 or y == 9:
                px[x, y] = rim_lo
            else:
                px[x, y] = well
    if checked:
        # 2-tone gold/ivory checkmark inside [2..8]x[2..8]
        chk = [
            (2, 5, 0), (3, 6, 0), (4, 7, 0), (5, 6, 0), (6, 5, 0), (7, 4, 0), (8, 3, 0),
            (2, 6, 1), (3, 7, 1), (4, 8, 1), (5, 7, 1), (6, 6, 1), (7, 5, 1), (8, 4, 1),
        ]
        for cx, cy, tone in chk:
            px[cx, cy] = (255, 242, 178, 255) if tone == 0 else (228, 168, 52, 255)
    return img


tier2_icons['ui_check_off'] = make_checkbox(False)
tier2_icons['ui_check_on'] = make_checkbox(True)

# 8) ui_bag (1.A フラット記号化: Kenney (47,4) 骨色フラット単色 + 右下 1px 暗影・リアル革塗り廃止)
m_bag = bbox(mask(ONE, 47, 4))
hb, wb = len(m_bag), len(m_bag[0])
tier2_icons['ui_bag'] = shadow_icon(
    two_tone_mask(m_bag, (238, 230, 208, 255), (176, 166, 146, 255)), wb, hb
)

# 8b) ui_status (I-3 冒険者: Kenney (27,0) を ui_bag と同色の骨色 2 色フラット + 暗影で焼成)
m_st = bbox(mask(ONE, 27, 0))
hst, wst = len(m_st), len(m_st[0])
tier2_icons['ui_status'] = shadow_icon(
    two_tone_mask(m_st, (238, 230, 208, 255), (176, 166, 146, 255)), wst, hst
)

# 9) ui_sword (Kenney (34,6) フラット白銀記号 + 暗影)
m_sw = bbox(mask(ONE, 34, 6))
hsw, wsw = len(m_sw), len(m_sw[0])
tier2_icons['ui_sword'] = shadow_icon(
    two_tone_mask(m_sw, (238, 244, 252, 255), (168, 182, 202, 255)), wsw, hsw
)

# 10) 天候アイコン 7 種 (1.A フラット記号化: 控えめ単色フラット + 右下 1px 暗影)
def flat_mask(m, col):
    h, w = len(m), len(m[0])
    return {(x, y): col for y in range(h) for x in range(w) if m[y][x]}


weather_specs = [
    ('still',   bbox(mask(ONE, 27, 11)), (236, 224, 184, 255)),
    ('sand',    bbox(mask(ONE, 26, 11)), (226, 188, 126, 255)),
    ('snow',    bbox(mask(ONE, 30, 12)), (228, 240, 250, 255)),
    ('fog',     mono_file_mask('fog'),     (204, 214, 224, 255)),
    ('hail',    mono_file_mask('hail'),    (174, 224, 246, 255)),
    ('crumble', mono_file_mask('crumble'), (206, 182, 152, 255)),
    ('sink',    mono_file_mask('sink'),    (148, 202, 222, 255)),
]
for wname, wm, wcol in weather_specs:
    tier2_icons['ui_' + wname] = shadow_icon(flat_mask(wm, wcol), len(wm[0]), len(wm))

# 10b) ui_provision (10×14: ユーザー手描き真鍮＆蜂蜜キャニスター・(0,0,0)背景は透過・(10,8,10)暗縁を厳密保持)
PROVISION_CANISTER_PAL = {
    'A': ( 10,   8,  10, 255),
    'B': (162, 122,  58, 255),
    'C': (106,  76,  36, 255),
    'D': (216, 174,  92, 255),
    'E': (118,  76,  46, 255),
    'F': ( 52,  32,  20, 255),
    'G': (252, 234, 168, 255),
    'H': ( 44,  30,  16, 255),
}
PROVISION_CANISTER_ROWS = [
    '..AAAAAA..',
    '.AGGDGDDA.',
    'ADAAAAAAAA',
    '.ADBBBBCA.',
    'AEAAAAAAFA',
    'AEAEEFFAFA',
    'ADBAAAACCA',
    'ADBBBBCBCA',
    'ADDBBBBCCA',
    'ADBDBBBCCA',
    'ADDBBBBCCA',
    'ADDDBCCCCA',
    '.ACCCCHHA.',
    '..AAAAAA..',
]
_img_prov = Image.new('RGBA', (10, 14), (0, 0, 0, 0))
_px_prov = _img_prov.load()
for _py, _row in enumerate(PROVISION_CANISTER_ROWS):
    assert len(_row) == 10
    for _px, _ch in enumerate(_row):
        if _ch != '.':
            _px_prov[_px, _py] = PROVISION_CANISTER_PAL[_ch]
tier2_icons['ui_provision'] = _img_prov

for tname, tim in tier2_icons.items():
    tim.save(os.path.join(icons_dir, tname + '.png.bytes'), format='PNG')

# 11) 整備盤 (MetaBoard) 41 パネルの 16×16 1-bit アイコン (Kenney onebit_mono.png 直切り出し・白単色)
META_BOARD_ICONS = {
    # 1×1 chips (9)
    'chip_hp':            (39, 10),  # #266 ハート
    'chip_def':           (47, 3),   # #099 コンデンサ缶
    'chip_sale':          (47, 17),  # #449 ％
    'chip_gold':          (41, 3),   # #093 硬貨
    'chip_dmg':           (32, 7),   # #184 剣
    'chip_chg':           (24, 15),  # #376 バッテリーセル
    'chip_blk':           (39, 2),   # #066 十字円盾
    'chip_crit':          (20, 14),  # #643 照準レティクル
    'chip_skip':          (45, 4),   # #122 貨幣袋
    # I2 units (8)
    'unit_atk_tune':      (34, 7),   # #186 装飾剣
    'unit_blk_tune':      (39, 4),   # #116 紋章大盾
    'unit_axis_ticket':   (47, 0),   # #024 リレーモジュール
    'unit_tactic_knife':  (44, 4),   # #121 戦術カートリッジ
    'unit_compression':   (48, 17),  # #450 間引きフィルタ枠
    'unit_supply':        (47, 4),   # #124 補給バックパック
    'unit_extra_draw':    (20, 16),  # #691 カード（A）
    'unit_farm_offer':    (20, 21),  # #811 並列分岐矢印
    # L3 / I3 modules (6)
    'mod_heavy_frame':    (34, 1),   # #036 重鎧
    'mod_caravan':        (15, 11),  # #566 積み硬貨
    'mod_opener_scan':    (39, 21),  # #541 先制ハックスイッチ（遮断）
    'mod_forge_manual':   (37, 7),   # #189 鍛冶ハンマー
    'mod_radar':          (32, 10),  # #259 探査レーダー球
    'mod_reroll_clk':     (47, 14),  # #374 六面ダイス
    # T cores (8)
    'core_last_stand':    (41, 10),  # #268 半分ハート（半減蘇生）
    'core_battle_spirit': (40, 16),  # #417 戦歴トロフィー
    'core_valor':         (36, 0),   # #013 騎士兜
    'core_vault_bank':    (10, 6),   # #969 金庫宝箱
    'core_robbery':       (34, 11),  # #286 鍵（バイパス）
    'core_sale99':        (35, 16),  # #412 ＄記号
    'core_start_pick':    (8, 6),    # #967 宝箱（開幕秘宝）
    'core_immovable':     (43, 21),  # #545 要塞ルーク
    # O sparks (8 axes — 外枠深紅統一・内窓 LCD は軸色; spark_charge は下のカスタム 16×16 雷で焼成)
    'spark_rinkai':       (28, 11),  # #280 臨界炎
    'spark_poison':       (35, 11),  # #287 毒泡飛沫
    'spark_bleed':        (26, 11),  # #278 三連斬傷跡 (///)
    'spark_shield':       (37, 4),   # #114 ヒーター盾
    'spark_crit':         (31, 12),  # #308 会心スパーク
    'spark_deck':         (19, 16),  # #690 山札カード裏
    'spark_role':         (39, 5),   # #141 弓矢（援護）
    # S / Z achievement cores (2 — 紫維持)
    'core_parallel':      (46, 16),  # #423 4方向並列展開
    'core_balance':       (45, 16),  # #422 リブートギアチップ
}
# カスタム 16×16 1-bit 整備盤アイコン (白単色・透過背景)
CUSTOM_META_BOARD_ICONS = {
    'spark_charge': [
        '................',
        '..........##....',
        '.........###....',
        '........###.....',
        '.......####.....',
        '......####......',
        '.....#####......',
        '....#########...',
        '...#########....',
        '......#####.....',
        '......####......',
        '.....####.......',
        '.....###........',
        '....###.........',
        '....##..........',
        '................',
    ],
}
mb_icons_dir = os.path.join(ROOT, 'Assets', 'Resources', 'Game2D', 'MetaBoard', 'icons')
os.makedirs(mb_icons_dir, exist_ok=True)
for mid, (mc, mr) in META_BOARD_ICONS.items():
    ONE.crop((mc * T, mr * T, mc * T + T, mr * T + T)).save(
        os.path.join(mb_icons_dir, mid + '.png.bytes'), format='PNG'
    )
for mid, rows in CUSTOM_META_BOARD_ICONS.items():
    assert len(rows) == T and all(len(r) == T for r in rows), mid
    cim = Image.new('RGBA', (T, T), (0, 0, 0, 0))
    cpx = cim.load()
    for cy, row in enumerate(rows):
        for cx, ch in enumerate(row):
            if ch == '#':
                cpx[cx, cy] = (255, 255, 255, 255)
    cim.save(os.path.join(mb_icons_dir, mid + '.png.bytes'), format='PNG')

print('字 %d・1 色の絵 %d・整備盤アイコン %d・戦闘アイコン %s・Tier2 UIアイコン %d種 (%s)' % (
    len(glyphs), len(MONO), len(META_BOARD_ICONS) + len(CUSTOM_META_BOARD_ICONS),
    ', '.join(f'{n}:{im.width}x{im.height}' for n, im in [
        ('attack', img_atk), ('heavy', img_hvy), ('guard', img_grd), ('poison', img_psn),
        ('bleed', img_bld), ('reflect_100', img_ref100), ('reflect_200', img_ref200),
        ('heart_red', img_hred), ('heart_gold', img_hgld),
    ]),
    len(tier2_icons),
    ', '.join(f'{n}:{im.width}x{im.height}' for n, im in tier2_icons.items())))

# 確かめ: 焼いた字を読み戻して、 キーの絵が 12 行・幅 16 以下になっているか
b = open(os.path.join(ROOT, 'Assets', 'Resources', 'Fonts', 'kenney_glyphs.bytes'), 'rb').read()
assert b[:4] == b'MJF2' and b[4] == CELL and struct.unpack('<i', b[5:9])[0] == len(glyphs)
assert len(b) == 9 + len(glyphs) * (5 + 2 * CELL)
