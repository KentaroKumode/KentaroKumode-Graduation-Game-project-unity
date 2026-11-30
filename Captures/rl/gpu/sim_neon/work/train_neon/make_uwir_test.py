# -*- coding: utf-8 -*-
import os, sys, struct, copy
import numpy as np
import torch
import torch.nn as nn

sys.path.insert(0, r"C:\Users\kumod\wt\rl-combat\Tools\rl")
import train_macro as tm
import train_fast as tf

KEYS = (
    "item_emb.weight",
    "enc.0.weight", "enc.0.bias",
    "enc.2.weight", "enc.2.bias",
    "score.0.weight", "score.0.bias",
    "score.2.weight", "score.2.bias",
)

def pack_umac(net):
    sd = {k: v.detach().float().cpu().numpy() for k, v in net.state_dict().items()}
    vocab, emb = sd["item_emb.weight"].shape
    h = sd["enc.0.weight"].shape[0]
    msd = sd["enc.0.weight"].shape[1] - 2 * emb
    mcd = sd["score.0.weight"].shape[1] - h - emb
    chunks = [b"UMAC", struct.pack("<5i", vocab, emb, msd, mcd, h)]
    for k in KEYS:
        chunks.append(np.ascontiguousarray(sd[k], dtype="<f4").tobytes())
    return b"".join(chunks)

def pack_uwir(net, scope=1):
    sd = {k: v.detach().float().cpu().numpy() for k, v in net.state_dict().items()}
    vocab, emb = sd["item_emb.weight"].shape
    h = sd["enc.0.weight"].shape[0]
    msd = sd["enc.0.weight"].shape[1] - 2 * emb
    mcd = sd["score.0.weight"].shape[1] - h - emb
    chunks = [b"UWIR", struct.pack("<7i", 1, int(scope), vocab, emb, msd, mcd, h)]
    for k in KEYS:
        chunks.append(np.ascontiguousarray(sd[k], dtype="<f4").tobytes())
    return b"".join(chunks)

def write_combined(macro_net, wire_net, path, scope=1):
    raw = pack_umac(macro_net)
    if wire_net is not None:
        raw += pack_uwir(wire_net, scope=scope)
    tmp = path + ".tmp"
    with open(tmp, "wb") as f:
        f.write(raw)
    os.replace(tmp, path)

def main():
    ckpt = r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\train_neon\ckpt.pt"
    out_dir = r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\dbg"
    os.makedirs(out_dir, exist_ok=True)

    torch.manual_seed(12345)
    macro_net = tm.MacroPolicy()
    tm.load_ckpt_if_match(macro_net, ckpt, "")

    # 1. Pure w7 UMAC
    p_w7 = os.path.join(out_dir, "w7_pure.bytes")
    write_combined(macro_net, None, p_w7)

    # 2. Zero-residual UWIR (scope=1 BossOnly)
    wire0 = tm.MacroPolicy()
    with torch.no_grad():
        wire0.item_emb.weight.copy_(macro_net.item_emb.weight)
        wire0.score[2].weight.zero_()
        wire0.score[2].bias.zero_()
    p_w0 = os.path.join(out_dir, "w7_wire0.bytes")
    write_combined(macro_net, wire0, p_w0, scope=1)

    # 3. Non-zero UWIR (scope=1 BossOnly, overrides Super wiring in bosses)
    wire_rand = copy.deepcopy(wire0)
    with torch.no_grad():
        wire_rand.score[2].weight.normal_(0.0, 0.8)
        wire_rand.score[2].bias.fill_(0.05)
    p_wr = os.path.join(out_dir, "w7_wire_rand.bytes")
    write_combined(macro_net, wire_rand, p_wr, scope=1)

    # 4. Non-zero UWIR (scope=0 AllTerm, overrides Super wiring in ALL terminal combats)
    p_wa = os.path.join(out_dir, "w7_wire_all_rand.bytes")
    write_combined(macro_net, wire_rand, p_wa, scope=0)

    for p in (p_w7, p_w0, p_wr, p_wa):
        print(f"{os.path.basename(p)}: {os.path.getsize(p)} B")

if __name__ == "__main__":
    main()
