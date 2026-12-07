// DICE BOUND 斧・会心リワーク (axe-crit-v2・holy 金):
//   2 段構えの重斧処刑:
//     段 1 (f1): 左下→頭上右へ重斧を一気に振り上げる斜め切り上げ (f2 で上端頂点へ収縮し、視線を頭上へ誘導)
//     溜め (f3〜f6): 頭上中央付近 (y≈26) に凝縮する黄金の閃光＋f6 で真下へ狙いを定める予兆光条
//     段 2 (f7 [CLIMAX]): 画面最上端 (y=0) から豆腐を真っ二つに断ち割り FEET=(240,197) へ叩き込む極大ギロチン縦断ち割り
//       (slam-impact.js の黄金亀裂・網点土煙と f7 で完全同期。f8〜f10 で上から床へ落下収縮)
import { Particles, P, Rng, hex, clamp, noise2 } from "../../core/index.js";

const GOLD_SHADOW = hex("#181410"); // lum ~0.078 -> holy step 0 (#2a2622)
const GOLD_DARK   = hex("#5c442c"); // lum ~0.27  -> holy step 1 (#6a5c48)
const GOLD_MID    = hex("#a87a2c"); // lum ~0.48  -> holy step 2 (#b8923e)
const GOLD_BRIGHT = hex("#efc458"); // lum ~0.77  -> holy step 3 (#f0d68a)
const GOLD_WHITE  = hex("#ffffff"); // lum 1.0    -> holy step 4 (#fffbe8)

export const meta = {
  name: "Axe crit v2 (DICE BOUND)",
  desc: "Two-stage critical axe execution: a brisk diagonal upward heave lifts the axe overhead into gleaming golden charge tension, then a colossal overhead guillotine cleave slams from the top edge straight into the floor.",
  tags: ["dicebound", "player", "melee", "axe", "crit", "one-shot"],
  size: [176, 154],
  origin: [88, 132],
  duration: 1.1,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#3b1d2a", "#7a3a2c", "#c4652e", "#f0a040", "#ffd25e", "#fff0a0", "#ffffff"],
    sparks: ["#ffffff", "#fff0a0", "#ffd25e", "#f0a040"],
    flow: 2.6,
    seed: 29,
  },
};

// 段 1: 左下 → 頭上中央右への斜め振り上げ (f1 開始 → f2 頂点ピーク → f3..f4 収縮)
function drawUpwardHeave(p, t, flow) {
  if (t <= 0.015 || t >= 0.145) return;

  // 中心 (-48, -68), 半径 R=52 で左下 (a0=1.64 rad ≈ (-51, -16)) から反時計回り (dir=-1) に頭上 (+3.5, -64) へ振り上げる孤
  const cx = -48, cy = -68, R = 52, a0 = 1.64, span = 1.56;

  let uTail = 0.0, uHead = span, wMax = 14.5, wakeW = 5.0, ageFade = 0;
  if (t < 0.042) {
    // f1: 左下から一気に振り上げ進入
    uTail = 0.0;
    uHead = span * 0.62;
    wMax = 12.2;
    wakeW = 4.0;
    ageFade = 0;
  } else if (t < 0.072) {
    // f2 [CUT]: 重斧を頭上へ持ち上げる力強い弧
    uTail = 0.02;
    uHead = span;
    wMax = 15.2;
    wakeW = 5.4;
    ageFade = 0;
  } else {
    // f3..f5: 左下尾から頭上頂点に向かって吸い込まれるように収縮
    const u = clamp((t - 0.072) / 0.072);
    uTail = span * (0.48 + 0.44 * u);
    uHead = span;
    wMax = 5.6 * (1 - 0.62 * u);
    wakeW = 2.8 * (1 - 0.65 * u);
    ageFade = 0.35 + 0.65 * u;
  }

  p.shade(cx - 8, cy - 6, cx + R + 4, cy + R + 4, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const r = Math.hypot(dx, dy);
    if (r > R + 0.4 || r < R - wMax - wakeW - 1) return;

    // 角度を a0 から反時計回り (-1) に測る
    let a = Math.atan2(dy, dx);
    if (a < -0.5) a += Math.PI * 2;
    const u = a0 - a;
    if (u < uTail || u > uHead) return;

    const v = (u - uTail) / Math.max(0.01, uHead - uTail);
    const tipCurve = v > 0.84 ? Math.sqrt(clamp(1 - Math.pow((v - 0.84) / 0.16, 2))) : 1;
    const w = wMax * (0.08 + 0.92 * Math.pow(v, 1.25)) * tipCurve;
    if (w < 0.35) return;

    const dr = R - r; // 外弧 (進行前縁) から内側への距離
    const totalW = w + wakeW * (0.25 + 0.75 * v);
    if (dr < 0 || dr > totalW) return;

    const q = dr / w;
    const s = u / span;
    const strand = noise2(s * 9.0 * (flow / 2.6) - ageFade * 3.5, q * 11.0, 17);

    if (q <= 1.0) {
      const hotCore = ageFade < 0.2 ? 0.60 + 1.15 * Math.pow(v, 2.0) : 0.38;
      const bevelW = 1.25 + 1.85 * Math.pow(v, 1.6);
      if (dr < hotCore || (v > 0.80 && q < 0.68 && ageFade < 0.3)) {
        out.c = GOLD_WHITE;
        out.a = clamp(1 - ageFade * 0.45);
      } else if (dr < bevelW || (v > 0.65 && q < 0.45 && strand > -0.15)) {
        out.c = ageFade > 0.5 ? GOLD_MID : GOLD_BRIGHT;
        out.a = clamp(0.96 - ageFade * 0.5);
      } else if (q < 0.70) {
        out.c = strand > 0.35 ? GOLD_BRIGHT : strand < -0.35 ? GOLD_DARK : GOLD_MID;
        out.a = clamp((0.88 - ageFade * 0.55) * (1 - q * 0.3));
      } else {
        out.c = strand > 0.16 ? GOLD_MID : GOLD_DARK;
        out.a = clamp((0.28 + 0.64 * (1 - (q - 0.70) / 0.32)) * (1 - ageFade * 0.65), 0.08, 0.95);
      }
      if (v < 0.24) out.a *= clamp(v / 0.24 + 0.12);
    } else {
      const wq = (dr - w) / Math.max(0.4, wakeW * (0.25 + 0.75 * v));
      if (wq >= 1 || strand < -0.1) return;
      out.c = GOLD_DARK;
      out.a = clamp((1 - wq) * 0.50 * (1 - ageFade * 0.7), 0.06, 0.68);
    }
  });
}

// 溜め (f5〜f11): 頭上中央付近で小→中→極大へテンションが高まる黄金刃閃＋f10..f11 落下予兆条
function drawOverheadCharge(p, t, T2) {
  if (t < 0.115 || t >= T2) return;
  const u = clamp((t - 0.115) / (T2 - 0.115));
  const gx = 3.2, gy = -63.5;

  // 2 本の鋭い内向き黄金風弧が頂点へ収束 (f4..f6 で徐々に締まる)
  if (u > 0.10 && u < 0.98) {
    const r = 15.5 * (1.20 - 0.78 * u);
    for (let s = 0; s <= 24; s++) {
      const f = s / 24;
      for (const baseA of [-Math.PI * 0.78, Math.PI * 0.22]) {
        const a = baseA + (f - 0.5) * 1.25 + u * 1.05;
        const rr = r * (0.85 + 0.3 * f);
        const px = gx + Math.cos(a) * rr;
        const py = gy + Math.sin(a) * rr * 0.62;
        const env = Math.sin(f * Math.PI) * (0.42 + 0.58 * u);
        p.dot(px, py, f > 0.60 ? GOLD_WHITE : GOLD_BRIGHT, env);
        if (u > 0.40) p.dot(px + Math.cos(a) * 0.8, py + Math.sin(a) * 0.8, GOLD_MID, env * 0.72);
      }
    }
  }

  // 純ドット・シェーダ製の鋭利な 4 芒・8 芒黄金刃閃 (f3 小 → f6 極大へダイナミックに成長)
  const g = Math.pow(u, 1.35);
  const rx = 4.2 + 14.5 * g;
  const ry = 5.5 + 18.5 * g;
  p.shade(gx - rx - 1, gy - ry - 1, gx + rx + 1, gy + ry + 1, (x, y, out) => {
    const dx = Math.abs(x - gx);
    const dy = Math.abs(y - gy);
    const crossH = dy / ((1.1 + 1.1 * g) * Math.pow(clamp(1 - dx / rx), 1.75) + 0.01);
    const crossV = dx / ((1.2 + 1.2 * g) * Math.pow(clamp(1 - dy / ry), 1.75) + 0.01);
    const adx = Math.abs((x - gx) * 0.707 + (y - gy) * 0.707);
    const ady = Math.abs(-(x - gx) * 0.707 + (y - gy) * 0.707);
    const diagR = rx * (0.45 + 0.22 * g);
    const diag1 = ady / ((0.7 + 0.6 * g) * Math.pow(clamp(1 - adx / diagR), 1.9) + 0.01);
    const diag2 = adx / ((0.7 + 0.6 * g) * Math.pow(clamp(1 - ady / diagR), 1.9) + 0.01);

    const d = Math.min(crossH, crossV, diag1 * 1.25, diag2 * 1.25);
    if (d >= 1.0) return;

    const rCenter = Math.hypot(dx, dy);
    if (d < 0.45 || rCenter < 1.5 + 2.2 * g) {
      out.c = GOLD_WHITE;
      out.a = 1;
    } else if (d < 0.80) {
      out.c = GOLD_BRIGHT;
      out.a = 0.94;
    } else {
      out.c = GOLD_MID;
      out.a = 0.72;
    }
  });

  // f6 (u > 0.72): 落下直前のギロチン予兆ラインが最上端から豆腐の頭上へ走る
  if (u > 0.72) {
    const pk = (u - 0.72) / 0.28;
    const dropBot = gy + 26 * pk;
    p.line(gx + 3.5, -78, gx - 1.5, dropBot, GOLD_WHITE, 1.0);
    p.line(gx + 4.5, -78, gx - 0.5, dropBot, GOLD_BRIGHT, 0.85);
    p.line(gx + 2.5, -78, gx - 2.5, dropBot * 0.88, GOLD_MID, 0.65);
  }
}

// 段 2: 極大ギロチン縦断ち割り (f7 [CLIMAX] で最上端から FEET まで圧殺断ち割り → f8〜f10 で上から床へ落下収縮)
function drawGuillotineCleave(p, t, T2, flow) {
  const uv = t - T2;
  if (uv < 0) return;

  // T2=0.165 → f7=0.1896 (uv=0.0246s), f8=0.2167 (uv=0.0517s), f9=0.2438 (uv=0.0788s), f10=0.2708 (uv=0.1058s), f11=0.2979 (uv=0.1329s)
  const yTop = -82;
  const yBot = 1.8;
  const ySpan = yBot - yTop;

  // 高所右上 (lx=+11, sx≈279) から美しく湾曲して真下 FEET (lx=-3.5, sx=241) へ叩き込む極大弧
  const leadX = (s) => -3.5 + 14.5 * (1 - s) + 8.0 * Math.sin(Math.PI * s) * (1 - 0.35 * s);

  let sTail = 0, sHead = 1, wMax = 32.0, wakeW = 10.5, ageFade = 0;
  let isClimax = false;

  if (uv < 0.036) {
    // f12 [CLIMAX]: 圧巻の極大ギロチン断ち割り (1コマ厚面!)
    isClimax = true;
    sTail = 0.0;
    sHead = 1.0;
    wMax = 32.5;
    wakeW = 10.5;
  } else if (uv < 0.195) {
    // f13..f18: 上端から床へ向かって落下収縮しながら Bayer 網点で散る
    const u = clamp((uv - 0.036) / 0.158);
    sTail = 0.34 + 0.58 * Math.pow(u, 0.88);
    sHead = 1.0;
    wMax = 11.8 * (1 - 0.66 * u);
    wakeW = 5.8 * (1 - 0.70 * u);
    ageFade = u;
  } else {
    return;
  }

  const xMin = -44, xMax = 30;
  const yDraw0 = yTop + sTail * ySpan - 1;
  const yDraw1 = Math.min(yBot, yTop + sHead * ySpan + 1);
  if (yDraw1 <= yDraw0) return;

  p.shade(xMin, yDraw0, xMax, yDraw1, (x, y, out) => {
    const s = (y - yTop) / ySpan;
    if (s < sTail || s > sHead) return;
    const v = (s - sTail) / Math.max(0.001, sHead - sTail);

    const lx = leadX(s);
    const dx = lx - x;
    if (dx < 0) return;

    let w;
    if (isClimax) {
      // 上端 (y=0) は鋭く細く、下端斧頭 (FEET) に向かって爆発的に太くなる重斧ウェッジ
      const flare = v > 0.68 ? 1 + 0.18 * Math.sin(clamp((v - 0.68) / 0.32) * Math.PI * 0.72) : 1;
      const footRound = v > 0.92 ? 1 - 0.12 * Math.pow((v - 0.92) / 0.08, 1.5) : 1;
      w = wMax * (0.045 + 0.955 * Math.pow(v, 1.32)) * flare * footRound;
    } else {
      const tailPinch = v < 0.22 ? v / 0.22 : 1;
      w = wMax * (0.16 + 0.84 * Math.pow(v, 0.92)) * tailPinch;
    }
    if (w < 0.4) return;

    const totalW = w + wakeW * (0.25 + 0.75 * v);
    if (dx > totalW) return;

    const q = dx / w;
    const strandA = noise2(s * 9.0 * (flow / 2.6) - ageFade * 3.5, q * 12.0, 41);
    const strandB = noise2(s * 16.5 * (flow / 2.6), q * 20.0 + 3.7, 89);

    if (q <= 1.0) {
      const edgePx = dx;
      const hotCoreW = isClimax ? 1.05 + 2.4 * Math.pow(v, 2.1) : 0.55 * (1 - ageFade * 0.65);
      const bevelW = isClimax ? 2.4 + 4.8 * Math.pow(v, 1.85) : 1.1 + 1.2 * v;
      const bitFloorZone = isClimax && v > 0.84 && q < 0.80 - (1 - v) * 2.0;

      if (edgePx < hotCoreW || bitFloorZone) {
        out.c = GOLD_WHITE;
        out.a = isClimax ? 1 : clamp(1 - ageFade * 0.45);
      } else if (edgePx < bevelW || (isClimax && v > 0.66 && q < 0.54 && strandA > -0.18)) {
        out.c = !isClimax && ageFade > 0.55 ? GOLD_MID : GOLD_BRIGHT;
        out.a = isClimax ? 1 : clamp(0.95 - ageFade * 0.50);
      } else if (q < 0.70) {
        if (strandA > 0.34 && v > 0.30) out.c = GOLD_BRIGHT;
        else if (strandB < -0.32) out.c = GOLD_DARK;
        else out.c = GOLD_MID;
        out.a = isClimax ? (q > 0.54 ? 0.94 : 1) : clamp((0.88 - ageFade * 0.55) * (1 - q * 0.32));
      } else {
        const streak = strandA > 0.14 || strandB > 0.28;
        out.c = streak ? GOLD_MID : (q > 0.87 ? GOLD_SHADOW : GOLD_DARK);
        const edgeAlpha = clamp(1 - (q - 0.70) / 0.32);
        out.a = clamp((0.30 + 0.66 * edgeAlpha + (isClimax ? Math.pow(v, 2.0) * 0.25 : 0)) * (isClimax ? 1 : 1 - ageFade * 0.68), 0.08, 0.96);
      }

      if (!isClimax && v < 0.42) {
        out.a *= clamp(v / 0.42 + 0.12);
      }
    } else {
      // 4x4 Bayer 黄金風切り余韻ウェイク
      const wq = (dx - w) / Math.max(0.5, wakeW * (0.25 + 0.75 * v));
      if (wq >= 1) return;
      if (strandA < -0.12 && strandB < 0.14) return;
      out.c = wq < 0.42 && strandA > 0.25 ? GOLD_MID : GOLD_DARK;
      const wa = (1 - wq) * (0.62 - 0.34 * (1 - v)) * (isClimax ? 1 : 1 - ageFade * 0.75);
      if (wa <= 0.06) return;
      out.a = wa;
    }
  });

  // 着弾 1 コマ (f7): 床面 (y=0) を横に裂く鋭い黄金の斧頭着弾閃光 (丸い p.glow なし)
  if (isClimax) {
    p.shade(-32, -2.0, 14, 1.8, (x, y, out) => {
      const cx = -6.5;
      const nx = Math.abs(x - cx) / 23.0;
      if (nx >= 1) return;
      const wy = 1.6 * Math.pow(1 - nx, 1.35);
      const ny = Math.abs(y) / Math.max(0.25, wy);
      if (ny >= 1) return;
      out.c = ny < 0.55 && nx < 0.70 ? GOLD_WHITE : GOLD_BRIGHT;
      out.a = ny < 0.70 ? 1 : 0.75;
    });
  }
}

export function create(o) {
  const Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks });
  // T2 = 0.300s: f11 (0.2979s) は溜め頂点＋予兆条、f12 (0.3250s = 0.500s wall) で極大縦断ち割り炸裂 (slam-impact.js と完全同期!)
  const T2 = 0.300;
  let t = 0, doneH = false, doneV = false;

  return {
    update(dt) {
      t += dt;
      if (!doneH && t >= 0.048) {
        doneH = true;
        // 振り上げ頂点 (+4, -64) 方向へ抜ける鋭い小火花のみ
        for (let i = 0; i < 6; i++) {
          const a = -0.82 + Rg.range(-0.35, 0.35), sp = Rg.range(120, 240);
          ps.spawn(P.SPARK, 4, -64, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.07, 0.14));
        }
      }
      if (!doneV && t >= T2 + 0.020) {
        doneV = true;
        // 床面 (FEET) に沿って左右へ鋭く弾ける黄金火花
        for (let i = 0; i < 14; i++) {
          const side = i % 2 ? 1 : -1;
          const a = (side > 0 ? 0 : Math.PI) + (side > 0 ? -1 : 1) * Rg.range(0.05, 0.45);
          const sp = Rg.range(160, 360);
          ps.spawn(P.SPARK, -4 + side * Rg.range(2, 6), -0.5, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.14, 0.32));
        }
      }
      ps.update(dt);
    },
    draw(p) {
      drawUpwardHeave(p, t, o.flow);
      drawOverheadCharge(p, t, T2);
      drawGuillotineCleave(p, t, T2, o.flow);
      ps.draw(p);
    },
  };
}
