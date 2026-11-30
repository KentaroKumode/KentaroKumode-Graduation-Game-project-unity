# -*- coding: utf-8 -*-
"""PyTorch の MacroPolicy チェックポイント (.pt) を、Unity / Headless で読める純バイナリ (.bytes) へ書き出す。

使い方:
  python Tools/export_ultra_weights.py <ckpt.pt> [max|high_max|low]
"""
import os, struct, sys
import numpy as np
import torch

NAMES = {
    "max": "rl_macro_ultra_max.bytes",
    "high_max": "rl_macro_ultra_high_max.bytes",
    "low": "rl_macro_ultra_low.bytes",
}

def export(pt_path, profile="max", out_dir=None):
    if out_dir is None:
        repo = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
        out_dir = os.path.join(repo, "Assets", "Resources")
    os.makedirs(out_dir, exist_ok=True)
    sd = torch.load(pt_path, map_location="cpu", weights_only=True)
    emb_w = sd["item_emb.weight"].float().numpy()
    enc0_w = sd["enc.0.weight"].float().numpy()
    enc0_b = sd["enc.0.bias"].float().numpy()
    enc2_w = sd["enc.2.weight"].float().numpy()
    enc2_b = sd["enc.2.bias"].float().numpy()
    sc0_w = sd["score.0.weight"].float().numpy()
    sc0_b = sd["score.0.bias"].float().numpy()
    sc2_w = sd["score.2.weight"].float().numpy()
    sc2_b = sd["score.2.bias"].float().numpy()

    vocab, emb = emb_w.shape
    h = enc0_w.shape[0]
    msd = enc0_w.shape[1] - 2 * emb
    mcd = sc0_w.shape[1] - h - emb

    out_path = os.path.join(out_dir, NAMES[profile])
    with open(out_path, "wb") as f:
        f.write(b"UMAC")
        f.write(struct.pack("<5i", vocab, emb, msd, mcd, h))
        for arr in (emb_w, enc0_w, enc0_b, enc2_w, enc2_b, sc0_w, sc0_b, sc2_w, sc2_b):
            f.write(np.ascontiguousarray(arr, dtype="<f4").tobytes())
    print(f"Exported Ultra[{profile.upper()}]: {out_path} ({os.path.getsize(out_path):,} bytes | vocab={vocab} emb={emb} msd={msd} mcd={mcd} h={h})")

if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python Tools/export_ultra_weights.py <ckpt.pt> [max|high_max|low]")
        sys.exit(1)
    export(sys.argv[1], sys.argv[2].lower() if len(sys.argv) > 2 else "max")
