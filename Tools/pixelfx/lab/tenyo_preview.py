# ヴェスカの大技 = 天与の剣 / 盾 / 指輪 (たたき台) の見本。 チャージ → 待機 → 発動を続けて。 480×270・1 秒 24 コマ・2 倍 (下のコマ送りは 3 コマおき)・金の色の組。 出力は Captures/fxlib/_tenyo/index.html (git 管理外)。
import io, json, os, subprocess
from pathlib import Path
from PIL import Image, ImageDraw
REPO_ROOT = Path(__file__).resolve().parents[3]
PFX = str(Path(__file__).resolve().parents[1])
OUT = str(REPO_ROOT / "Captures" / "fxlib" / "_tenyo"); os.makedirs(OUT, exist_ok=True)
W, H, EX, FLOOR, SC = 480, 270, 240, 196, 2
src = io.open(os.path.join(PFX, "lab", "moves_board.py"), encoding="utf-8").read()
exec(src[src.index("def stage():"):src.index("def frames(")])
base = stage(); html = []
for gid, name, note in (("sword", "天与の剣", "ヴェスカに Blessing・頭上に Eclipse・集まる粒 → 日食で暗転 → God rays → 暗転が解ける → Holy smite + Ground pound + インパクトフレーム → 白飛び"), ("shield", "天与の盾", "足もとから環が積み上がる → 待機は若干の暗転と中心の光 → 円の絞りが閉じて真っ暗 → God rays → 暗転が解ける → インパクトフレーム + 球が閉じる・衝撃の輪・金の球"), ("ring", "天与の指輪", "中心から輪が広がる → 宝石が 1 つずつ灯りながら回る → 待機は暗転 → 真っ黒 → God rays → 暗転が解ける → インパクトフレーム (中心は盤) → 白飛び → 輪が落ちて盤を締める + 着地の衝撃 + 金の魔法陣")):
    png = os.path.join(OUT, gid + "_sheet.png")
    subprocess.run(["node", "lab/lcd_frames.mjs", "dicebound/tenyo-heavy", png, "--ink", "holy", "--fps", "24", "--opts", json.dumps({"gift": gid})], cwd=PFX, check=True, stdout=subprocess.DEVNULL)
    m = json.load(io.open(png[:-4] + ".json", encoding="utf-8")); sh = Image.open(png).convert("RGBA")
    fr = [sh.crop((i * W, 0, (i + 1) * W, H)) for i in range(m["n"])]
    while len(fr) > 1 and fr[-1].getchannel("A").getbbox() is None: fr.pop()
    seq = []
    DARK = [(0, 0.5), (0.5, 1), (1.3, 1), (1.8, 0)] if gid == "sword" else []   # tenyo-heavy.js の SWORD.dark と同じ表 (待機の終わり = 4.4 秒からの秒)
    def dark(t):
        a = t - 4.4
        if DARK and a < 0: return 0.5 * min(1, max(0, (t - 1.05) / 0.35))   # チャージ完了 (1.05〜1.4 秒) で暗くなり、 待機の間は保つ (SWORD.idleDark)
        for (t0, v0), (t1, v1) in zip(DARK, DARK[1:]):
            if t0 <= a <= t1: return v0 + (v1 - v0) * (a - t0) / (t1 - t0)
        return 0
    for i, f in enumerate(fr):
        tt = i / 24.0; d = dark(tt)
        if gid == "shield":   # 盾: 待機は暗転 (SHIELD.idleDark) → 円が閉じたら真っ黒 → God rays が出そろったら解ける (SHIELD.dark)
            a = tt - 2.9
            d = 0.65 * min(1, max(0, (tt - 1.05) / 0.35)) if a < 0.98 else 1 if a < 1.8 else max(0, 1 - (a - 1.8) / 0.5)
        if gid == "ring":   # 指輪: 待機は暗転 (RING.idleDark) → God rays の間は保つ → インパクトフレームで解ける (RING.dark)
            a = tt - 4.5   # 指輪のチャージは 3.0 秒・待機 1.5 秒
            d = 0.5 * min(1, max(0, (tt - 2.65) / 0.35)) if a < 0 else 0.5 + 0.5 * min(1, a / 0.5) if a < 1.3 else max(0, 1 - (a - 1.3) / 0.5)
        b = base.copy() if d <= 0.01 else base.point(lambda v: int(v * (1 - d)))
        b.paste(f, (0, 0), f)
        if gid == "shield" and 0 <= tt - 2.9 < 0.98:   # 円の絞り: 半径 + 縁 より外を黒く (tenyo-heavy.js の irisR と同じ式)
            a = tt - 2.9; u = min(1, a / 0.98); e = 2 * u * u if u < 0.5 else 1 - 2 * (1 - u) * (1 - u); r = 290 * (1 - e) ** 1.3
            m = Image.new("L", (W, H), 0); ImageDraw.Draw(m).ellipse([240 - r - 4, 136 - r - 4, 240 + r + 4, 136 + r + 4], fill=255)
            b = Image.composite(b, Image.new("RGB", (W, H), (0, 0, 0)), m)
        seq.append(b)
    seq += [base.copy()] * 9
    big = [x.resize((W * SC, H * SC), Image.NEAREST) for x in seq]
    big[0].save(os.path.join(OUT, gid + ".gif"), save_all=True, append_images=big[1:], duration=40, loop=0)
    seq = seq[::3]; cols = 8; rows = (len(seq) + cols - 1) // cols; o = Image.new("RGB", (W * cols // 2, H * rows // 2))
    for i, s in enumerate(seq): o.paste(s.resize((W // 2, H // 2), Image.NEAREST), ((i % cols) * W // 2, (i // cols) * H // 2))
    o.save(os.path.join(OUT, gid + "_frames.png"))
    html.append('<h2>%s <small>%s</small></h2><img src="%s.gif"><div class="s"><img loading="lazy" src="%s_frames.png"></div>' % (name, note, gid, gid))
io.open(os.path.join(OUT, "index.html"), "w", encoding="utf-8").write('''<!doctype html><html lang="ja"><head><meta charset="utf-8"><title>天与の大技 たたき台</title>
<style>body{margin:0;background:#121116;color:#e6e2ee;font:14px/1.6 "Yu Gothic UI",sans-serif}main{max-width:2000px;margin:0 auto;padding:16px 16px 80px}
h1{font-size:20px;margin:0}h2{font-size:19px;margin:34px 0 8px;border-top:1px solid #36323e;padding-top:14px}small{color:#a39cb2;font-weight:400;margin-left:8px;font-size:14px}
p{color:#a39cb2}img{image-rendering:pixelated;display:block;max-width:100%}.s{overflow-x:auto;margin-top:6px}.s img{max-width:none}</style></head><body><main>
<h1>ヴェスカの大技 = 天与の剣 / 盾 / 指輪: たたき台</h1>
<p>チャージ (1.4 秒) → 待機 (1.5 秒のループを 1 周だけ) → 発動、 を続けて流した物。 暗転・揺れは入れていない。 1 秒 24 コマ・2 倍 (下のコマ送りは 3 コマおき)・背景と敵と下の盤は仮。 下はコマ送り (左上から右へ)。</p>
''' + "".join(html) + "</main></body></html>")
print("ok")
