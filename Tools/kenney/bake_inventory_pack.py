# -*- coding: utf-8 -*-
"""Bake modular Kenney 'UI Pack - Pixel Adventure' (Thin outline) 9-slice & strap sprites
recolored to DICE BOUND's dark-leather / antique-brass / dark-vellum palette into:
  Assets/Resources/Game2D/Gui/screens/inv_k_*.png.bytes

Loaded natively by Game2DKit.Art("inv_k_*") for the K2-rev x R1 Backpack Inventory UI.
"""
import io
import os
import zipfile
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT_DIR = os.path.join(ROOT, "Assets", "Resources", "Game2D", "Gui", "screens")
KENNEY_ZIP = r"C:\Users\kumod\Downloads\Kenney Game Assets All-in-1 3.8.0.zip"


def hex_rgb(h):
    h = h.lstrip("#")
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16))


def make_pal(brown_ramp, metal_ramp="brass", cream_ramp="parchment"):
    m = {}
    b_out, b_mid, b_lit, b_hi = [hex_rgb(c) for c in brown_ramp]
    m[hex_rgb("#6d4b27")] = b_out
    m[hex_rgb("#a3703a")] = b_mid
    m[hex_rgb("#a4703a")] = b_mid
    m[hex_rgb("#c58747")] = b_lit
    m[hex_rgb("#c69865")] = b_hi

    if cream_ramp == "dark_folio":
        c0, c1, c2 = hex_rgb("#2b211b"), hex_rgb("#1c1614"), hex_rgb("#1f1917")
    elif cream_ramp == "brass_stud":
        c0, c1, c2 = hex_rgb("#8e6a2a"), hex_rgb("#c99d44"), hex_rgb("#ecc666")
    elif cream_ramp == "recess_dark":
        c0, c1, c2 = hex_rgb("#1c1310"), hex_rgb("#241915"), hex_rgb("#291c17")
    else:
        c0, c1, c2 = hex_rgb("#a6906d"), hex_rgb("#c4b18d"), hex_rgb("#d2c19f")
    m[hex_rgb("#e8d0ac")] = c0
    m[hex_rgb("#f0e3c6")] = c1
    m[hex_rgb("#fff1d2")] = c2

    if metal_ramp == "brass":
        s_out, s_dk, s_md, s_lt, s_hi = [hex_rgb(c) for c in ("#140e0d", "#5a3f1c", "#8c672b", "#ba903e", "#e6c367")]
    elif metal_ramp == "iron":
        s_out, s_dk, s_md, s_lt, s_hi = [hex_rgb(c) for c in ("#120e12", "#2a303f", "#434c60", "#646f88", "#8c98b3")]
    else:  # dark_brass
        s_out, s_dk, s_md, s_lt, s_hi = [hex_rgb(c) for c in ("#120d10", "#463116", "#735325", "#9e7835", "#c9a24c")]

    for k in ("#242b2c", "#45525b"):
        m[hex_rgb(k)] = s_out
    for k in ("#515f6b",):
        m[hex_rgb(k)] = s_dk
    for k in ("#637585", "#647685", "#778d9f"):
        m[hex_rgb(k)] = s_md
    for k in ("#7c92a5", "#8098ac", "#859eb2", "#879fb4", "#89a3b8"):
        m[hex_rgb(k)] = s_lt
    for k in ("#94afc6", "#a2c0d9", "#b0bcc8", "#dde2e7"):
        m[hex_rgb(k)] = s_hi

    return m


def recolor(tile, pal):
    out = tile.copy()
    px = out.load()
    w, h = out.size
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            nr, ng, nb = pal.get((r, g, b), (r, g, b))
            px[x, y] = (nr, ng, nb, a)
    return out


def save_bytes(im, name):
    os.makedirs(OUT_DIR, exist_ok=True)
    dst = os.path.join(OUT_DIR, f"{name}.png.bytes")
    im.save(dst, format="PNG", optimize=True)
    return dst


def main():
    with zipfile.ZipFile(KENNEY_ZIP) as z:
        lg = Image.open(io.BytesIO(z.read(
            "UI assets/UI Pack - Pixel Adventure/Tilesheets/Large tiles/Thin outline/tilemap_packed.png"
        ))).convert("RGBA")
        sm = Image.open(io.BytesIO(z.read(
            "UI assets/UI Pack - Pixel Adventure/Tilesheets/Small tiles/Thin outline/tilemap_packed.png"
        ))).convert("RGBA")

    def get_lg(c, r, pal):
        return recolor(lg.crop((c * 32, r * 32, (c + 1) * 32, (r + 1) * 32)), pal)

    def get_sm(c, r, pal):
        return recolor(sm.crop((c * 16, r * 16, (c + 1) * 16, (r + 1) * 16)), pal)

    pal_body     = make_pal(("#120d10", "#462d1e", "#6b472f", "#875c3e"), "brass", "parchment")
    pal_flap     = make_pal(("#120d10", "#593b27", "#82593b", "#a1724e"), "brass", "brass_stud")
    pal_strap    = make_pal(("#120d10", "#321e14", "#543523", "#734b32"), "brass", "brass_stud")
    pal_pouch    = make_pal(("#120d10", "#4f3422", "#754f34", "#946745"), "brass", "brass_stud")
    pal_recess   = make_pal(("#1a110e", "#2b1b14", "#3d281c", "#4d3324"), "dark_brass", "recess_dark")
    pal_slot_emp = make_pal(("#211510", "#322017", "#432c1e", "#523726"), "dark_brass", "recess_dark")
    pal_slot_occ = make_pal(("#140d0b", "#1f1512", "#473021", "#664630"), "brass", "recess_dark")
    pal_slot_die = make_pal(("#120d10", "#221d29", "#3c3448", "#574d68"), "iron", "recess_dark")
    pal_folio_dk = make_pal(("#120d10", "#462d1e", "#6b472f", "#875c3e"), "brass", "dark_folio")
    pal_btn      = make_pal(("#120d10", "#3c271b", "#61412b", "#82593c"), "dark_brass", "dark_folio")
    pal_btn_pri  = make_pal(("#120d10", "#593b27", "#855b3b", "#a6764e"), "brass", "dark_folio")
    pal_tag      = make_pal(("#120d10", "#332016", "#543624", "#6e4830"), "brass", "brass_stud")
    pal_buckle   = make_pal(("#120d10", "#a87e34", "#d9b35b", "#f0d686"), "brass", "brass_stud")

    exports = {
        # 32x32 9-slice panels (border=10)
        "inv_k_body":      get_lg(4, 2, pal_body),
        "inv_k_flap":      get_lg(4, 2, pal_flap),
        "inv_k_pouch":     get_lg(4, 2, pal_pouch),
        "inv_k_folio":     get_lg(5, 1, pal_folio_dk),
        # 16x16 9-slice sub-panels / slots / buttons (border=4 or 5)
        "inv_k_mini_flap": get_sm(11, 1, pal_flap),
        "inv_k_ear":       get_sm(11, 1, pal_pouch),
        "inv_k_recess":    get_sm(11, 0, pal_recess),
        "inv_k_slot_emp":  get_sm(11, 0, pal_slot_emp),
        "inv_k_slot_occ":  get_sm(11, 0, pal_slot_occ),
        "inv_k_slot_die":  get_sm(11, 0, pal_slot_die),
        "inv_k_tag":       get_sm(11, 0, pal_tag),
        "inv_k_btn":       get_sm(14, 1, pal_btn),
        "inv_k_btn_pri":   get_sm(14, 1, pal_btn_pri),
        "inv_k_emblem":    get_sm(14, 1, pal_tag),
        # Strap segments & brass buckle
        "inv_k_strap_top":     get_sm(0, 5, pal_pouch).crop((4, 3, 12, 11)),     # 8x8 top anchor loop (brighter bevel)
        "inv_k_strap_mid":     get_sm(0, 6, pal_strap).crop((4, 2, 12, 6)),      # 8x4 continuous dark saddle strap
        "inv_k_strap_bot":     get_sm(0, 5, pal_strap).crop((4, 3, 12, 11)).transpose(Image.FLIP_TOP_BOTTOM),  # 8x8 tip
        "inv_k_strap_top_dk":  get_sm(0, 5, pal_strap).crop((4, 3, 12, 11)),     # 8x8 dark top
        "inv_k_buckle":        get_sm(1, 5, pal_buckle).crop((3, 3, 13, 13)),    # 10x10 brass buckle frame
    }

    for name, im in exports.items():
        p = save_bytes(im, name)
        print(f"  baked {name}.png.bytes ({im.size[0]}x{im.size[1]}, {os.path.getsize(p)}B)")
    print(f"Total baked: {len(exports)} sprites -> {OUT_DIR}")


if __name__ == "__main__":
    main()
