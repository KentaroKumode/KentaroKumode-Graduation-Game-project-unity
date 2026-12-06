"""絵と音の素材を Assets/Resources/Game2D/<種類>/ の下へ集める (2026-12-06)。 1 回だけ流す移行の道具 ── 何度流しても同じ結果になる。

  python Tools/reorg_assets.py [作業ツリーの根]      # 省略時はこのファイルの 1 つ上

png・wav・.meta は git 管理外なので、 git の取り込みでは動かない。 作業ツリーごとにこの道具で動かす。
.meta も一緒に動かすので GUID は変わらない (シーンやマテリアルからの参照は切れない)。
"""
import os, shutil, sys
ROOT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
R = "Assets/Resources/"; G = R + "Game2D/"
MOVES = [      # (元, 先)。 上から順に
    (R + "Game2DBackdrops", G + "Backdrops"), (R + "Game2DCardArt", G + "CardArt"), (R + "Game2DEndingArt", G + "EndingArt"), (R + "Game2DEnemyArt", G + "EnemyArt"),
    (R + "Game2DFx", G + "Fx"), (R + "Game2DMetaBoard", G + "MetaBoard"), (R + "Game2DSfx", G + "Sfx"), (R + "Game2DIcons", G + "Icons"),
    (R + "Icons/Items", G + "Icons/Items"), (R + "Icons/Frames", G + "Icons/Frames"), (R + "TitleMenu", G + "TitleMenu"),
    ("Assets/gui2d", G + "Gui"), ("Assets/Materials", G + "Materials"), ("Assets/sound", G + "Bgm"),
]
EMPTY = [R + "Icons", R + "Models", R + "Textures"]      # 中身が空になったら消す


def mv(a, b):
    a, b = os.path.join(ROOT, a), os.path.join(ROOT, b)
    if not os.path.exists(a): return 0
    if os.path.exists(b): sys.exit("先がもう在る (元も在る): %s → %s" % (a, b))
    os.makedirs(os.path.dirname(b), exist_ok=True); shutil.move(a, b)
    if os.path.exists(a + ".meta"): shutil.move(a + ".meta", b + ".meta")
    return 1


n = sum(mv(a, b) for a, b in MOVES)
for d in EMPTY:
    p = os.path.join(ROOT, d)
    if os.path.isdir(p) and not os.listdir(p):
        os.rmdir(p)
        if os.path.exists(p + ".meta"): os.remove(p + ".meta")
print("moved", n, "of", len(MOVES))
