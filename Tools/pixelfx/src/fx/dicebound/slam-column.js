// DICE BOUND 用 (2026-11-14 / 2026-12-04 Take 2 重装大盾・非対称シア・接地改修):
// 盾を上から叩きつける時の、落ちて来る重い塊の軌跡 (太い鋼の光柱＋重装タワーシールド楔)。
// smear: false は元と 1 バイトも同一。
// smear: true (24fps 同期):
//   f1 (0.042s): 幅広で鈍重な鋼の大盾楔 (wTop=20 -> wTip=44) が FEET 直前まで急降下し、肩から非対称テーパー風切りリボンを引く (1px バーコード線ゼロ)
//   f2 (0.083s = Climax): 5 段陰影＋縦溝＋白熱 V 字衝撃面を持つ極太鋼柱 (w1=o.width*1.42) が FEET (y=197) へ直撃・非対称アンビル衝撃翼が炸裂
//   f3〜f7 (0.125s〜): 即座に 1/5 細芯へ絞り、低い破断クレセント衝撃輪と点間引きでキレよく消滅 (直線ほうき残りゼロ)
import { fit, clamp, smooth, ease, noise2, rand, rgb, TAU, WHITE } from "../../core/index.js";
import { beam } from "./_kit.js";

export const meta = {
  name: "Slam column (DICE BOUND)",
  desc: "The heavy wedge of motion behind a shield slammed straight down: a column of light, narrow above and broad below, that drops onto the mark and thins away.",
  tags: ["dicebound", "player", "shield", "one-shot"],
  size: [160, 260],
  origin: [80, 250],
  duration: 0.7,
  loop: false,
  fps: 30,
  bg: "dark",
  options: { palette: ["#212f6b", "#2c58aa", "#3a8bd8", "#62c8f4", "#b8c9e8", "#e8f1ff", "#ffffff", "#ffffff"], height: 230, width: 46, drop: 0.14, smear: false, crit: false, shaded: false, seed: 1 },
};

function steelTones(C, crit) {
  if (crit) {
    return [
      rgb(12, 10, 8),
      rgb(72, 54, 34),
      rgb(138, 98, 42),
      rgb(206, 170, 86),
      WHITE,
    ];
  }
  return [
    rgb(6, 10, 22),       // RAMP[0] #020308 黒鉄の深溝
    rgb(44, 68, 114),     // RAMP[1] #3c4a6a 重鋼の暗面
    rgb(86, 136, 198),    // RAMP[2] #5a8ac0 蒼鋼の主面
    rgb(176, 206, 238),   // RAMP[3] #b8d0ec 氷鋼の明縁
    WHITE,                // RAMP[4] #ffffff 白熱刃
  ];
}

// 1px 定規線の代わりに使う、太さ変化＋Bayer 網点尾を持つ非対称テーパー風切りリボン
function drawShearRibbon(p, x0, y0, x1, y1, wHead, colCore, colMid, colTail, alpha = 1) {
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy);
  if (L < 3 || alpha <= 0.02) return;
  const ux = dx / L, uy = dy / L, pad = wHead + 2;
  p.shade(Math.min(x0, x1) - pad, Math.min(y0, y1) - pad, Math.max(x0, x1) + pad, Math.max(y0, y1) + pad, (x, y, out) => {
    const al = (x - x0) * ux + (y - y0) * uy;
    if (al < 0 || al > L) return;
    const u = al / L; // 0 = 上尾, 1 = 下先端
    const hw = Math.max(0.45, wHead * 0.5 * Math.pow(Math.sin(Math.PI * Math.pow(u, 0.72)), 0.75));
    const ac = Math.abs(-(x - x0) * uy + (y - y0) * ux);
    if (ac > hw) return;
    const q = ac / hw;
    out.c = u > 0.68 && q < 0.48 ? colCore : u > 0.36 && q < 0.75 ? colMid : colTail;
    out.a = alpha * smooth(0, 0.34, u) * (q < 0.65 ? 1 : 1 - (q - 0.65) / 0.38);
  });
}

// f1: 重装タワーシールドが空気を押し潰しながら FEET 寸前まで急降下する予備楔 (1px バーコード線ゼロ)
function drawDescendingAegisWedge(p, T, yTop, yTip, wTop, wTip) {
  const chevH = 15;
  const maxHw = Math.max(wTop, wTip) * 0.62 + 5;
  p.shade(-maxHw, yTop, maxHw, yTip + chevH + 2, (x, y, out) => {
    const hwAtY = (yy) => {
      const u = clamp((yy - yTop) / Math.max(1, yTip - yTop));
      return (wTop + (wTip - wTop) * Math.pow(u, 0.78)) * 0.5;
    };
    const hwTip = wTip * 0.5;
    const chevDrop = chevH * Math.max(0, 1 - Math.pow(Math.abs(x) / (hwTip * 1.04), 0.88));
    const yEnd = yTip + chevDrop;
    // 上端も水平断ち切れにならず非対称の引き筋スパイクで空へ溶ける
    const spireTop = -9 * Math.pow(Math.max(0, Math.cos(x * 0.28 + 0.35)), 2) + 6 * Math.sin(x * 0.19);
    const yStart = yTop + spireTop;
    if (y < yStart || y > yEnd) return;

    const al = clamp((y - yStart) / Math.max(1, yEnd - yStart));
    const hw = Math.max(1.5, hwAtY(y));
    const ad = Math.abs(x);
    if (ad > hw) return;

    const rimPx = hw - ad;
    const nearTip = yEnd - y;
    const crossBar = Math.abs(y - (yTip - 18)) < 2.2 && ad < hw * 0.78;
    const spineV = ad < 1.8 && al > 0.28;

    let ti;
    if (nearTip < 3.0 || (rimPx < 2.0 && al > 0.32) || (spineV && al > 0.62)) ti = 4;
    else if (nearTip < 6.8 || rimPx < 4.4 || crossBar || spineV) ti = 3;
    else if (Math.abs(ad - hw * 0.38) < hw * 0.15) ti = al > 0.55 ? 1 : 0;
    else ti = x < 0 ? 2 : 1;

    const topFade = smooth(0, 0.30, al);
    out.c = T[ti];
    out.a = (0.36 + 0.64 * Math.pow(al, 0.75)) * topFade;
    if (nearTip < 2.6) { out.l = WHITE; out.k = 0.45 * topFade; }
  });

  // 左右非対称のテーパー風切りリボン 3 本 (等間隔 1px バーコード線を廃止)
  drawShearRibbon(p, -24, yTop + 14, -23, yTip + 2, 4.2, WHITE, T[3], T[1], 0.92);
  drawShearRibbon(p,  23, yTop + 26,  24, yTip + 4, 3.8, WHITE, T[3], T[1], 0.88);
  drawShearRibbon(p, -31, yTop + 54, -29, yTip - 4, 2.8, T[3], T[2], T[1], 0.72);
}

// f2 (Climax): 5 階調フルーティング＋白熱 V 字衝撃面を持つ極太鋼柱
function shadedPillar(p, T, y0, y1, w0, w1, t, k = 1, crit = false, edgeGlow = true) {
  const L = y1 - y0;
  if (L < 4 || k <= 0.02) return;
  const maxHw = Math.max(w0, w1) * 0.62 + 5;
  p.shade(-maxHw, y0 - 14, maxHw, y1, (x, y, out) => {
    const alBase = (y - y0) / L;
    if (alBase < -0.09 || alBase > 1) return;
    const footFlare = alBase > 0.76 ? 1 + 0.18 * Math.pow((alBase - 0.76) / 0.24, 1.4) : 1;
    const hw = Math.max(0.9, ((w0 + (w1 - w0) * clamp(alBase)) * 0.5) * footFlare);
    const ad = Math.abs(x), d = ad / hw;
    if (d > 1.03) return;

    const rimPx = hw - ad;
    // 左右非対称の冠部引き筋スパイク (1px 定規線を足さずシェーダ一体で鋭く引きちぎる)
    const spire = (rimPx < 3.4 ? (x < 0 ? -12 : -8) : 0)
      - 11 * Math.pow(Math.max(0, Math.cos(x * 0.31 + 0.45)), 2)
      + 9 * Math.pow(Math.sin(x * 0.21 - 0.3), 2);
    const yStart = y0 + spire;
    if (y < yStart) return;
    const al = clamp((y - yStart) / Math.max(1, y1 - yStart));

    const strand = noise2(x * 0.24, y * 0.040 - t * 26, 31);
    const vY = y1 - 5 - ad * 0.46;
    const onChevron = Math.abs(y - vY) < 3.0 && al > 0.70;
    const onChevron2 = Math.abs(y - (vY - 12)) < 2.1 && al > 0.62;

    let ti;
    if (rimPx < 2.6 || onChevron || (y1 - y < 2.8)) ti = 4;
    else if (rimPx < 6.0 || onChevron2 || (ad < 1.8 && al > 0.32)) ti = 3;
    else {
      const groove = Math.abs(ad - hw * 0.35) < hw * 0.14;
      if (groove && strand < 0.24) ti = strand < -0.20 ? 0 : 1;
      else if (x < -hw * 0.08) ti = strand > 0.24 ? 3 : 2;
      else if (x > hw * 0.16) ti = strand < -0.18 ? 1 : 2;
      else ti = strand > 0.30 ? 2 : 1;
    }

    const topAlpha = al < 0.20 ? smooth(0, 0.20, al) : 1;
    out.c = T[ti];
    out.a = k * topAlpha;
    if (edgeGlow && (rimPx < 2.4 || onChevron)) {
      out.l = WHITE;
      out.k = 0.56 * k * topAlpha;
    }
  });

  if (edgeGlow) {
    const gy0 = y0 + 18;
    p.glowLine(-w0 * 0.50, gy0, -w1 * 0.54, y1 - 1, crit ? 7.5 : 6.2, T[3], (crit ? 0.30 : 0.26) * k);
    p.glowLine(w0 * 0.50, gy0, w1 * 0.54, y1 - 1, crit ? 7.5 : 6.2, T[3], (crit ? 0.30 : 0.26) * k);
  }
}

// f2 着弾瞬間: 幅広の接地アンビル閃光＋左右非対称の偏向衝撃クレセント翼
function drawGroundAnvilImpact(p, T, yFoot, wFoot) {
  const hw = wFoot * 0.5;
  p.shade(-88, yFoot - 4, 84, yFoot + 2, (x, y, out) => {
    const span = x < 0 ? 88 : 82;
    const ux = Math.abs(x) / span;
    const uy = Math.abs(y - (yFoot - 0.6)) / 3.0 * (0.42 + 0.88 * ux);
    if (ux + uy > 1.05) return;
    out.c = ux < 0.44 && uy < 0.48 ? WHITE : ux < 0.74 ? T[3] : T[2];
    out.a = ux < 0.76 ? 1 : 1 - (ux - 0.76) / 0.29;
  });
  p.glowLine(-68, yFoot - 1, 64, yFoot - 1, 5.2, T[3], 0.36);

  for (const [dir, wH, reachX] of [[-1, 31, 28], [1, 26, 32]]) {
    const bx = dir * (hw + 3);
    p.shade(dir < 0 ? bx - reachX - 4 : bx - 2, yFoot - wH - 1, dir < 0 ? bx + 2 : bx + reachX + 4, yFoot + 1, (x, y, out) => {
      const h = (yFoot - y) / wH;
      if (h < 0 || h > 1) return;
      const curveX = bx + dir * (reachX * Math.pow(h, 0.70));
      const th = 5.8 * (1 - h * 0.78) + 0.6;
      const off = (x - curveX) * dir;
      if (off > 1.3 || off < -th) return;
      const q = -off / th;
      out.c = q < 0.34 ? WHITE : q < 0.68 ? T[3] : T[2];
      out.a = 1 - h * 0.24;
    });
    drawShearRibbon(p, dir * (hw + reachX + 10), yFoot - wH * 0.62, dir * (hw - 2), yFoot - 1, 3.0, WHITE, T[3], T[2], 0.92);
  }
}

export function draw(p, t, o) {
  const C = fit(o.palette, 8);
  if (o.smear) {
    if (t <= 0.01 || t > 0.73) return;
    const crit = !!o.crit;
    const T = steelTones(C, crit);
    const yFoot = o.shaded ? 11 : 7;
    const yCrown = -156;

    // f1..f4 (0.042..0.167s): 重装タワーシールド楔が加速しながら FEET 寸前まで急降下!
    if (t < 0.185) {
      const du = clamp((t - 0.040) / 0.145);
      const yTip = -92 + 82 * ease.inQuad(du);
      const yTop = Math.max(-162, yTip - 134);
      drawDescendingAegisWedge(p, T, yTop, yTip, 18 + 4 * du, 36 + 10 * du);
      return;
    }

    // f5 (0.208s = Climax): 幅広の重厚鋼柱 (w1=o.width*1.42 ≈ 62.5px)＋両脇の非対称シアフィン＋接地アンビル炸裂
    if (t < 0.228) {
      const w0 = o.width * 0.68, w1 = o.width * 1.42;
      if (o.shaded) {
        shadedPillar(p, T, yCrown, yFoot, w0, w1, t, 1, crit, true);
        // 柱の脇に添う非対称テーパー風切りフィン 2 枚 (1px 定規線は一切使わない)
        drawShearRibbon(p, -w0 * 0.56 - 7, -128, -w1 * 0.54 - 5, -18, 4.2, WHITE, T[3], T[1], 0.90);
        drawShearRibbon(p,  w0 * 0.56 + 6, -108,  w1 * 0.54 + 6, -12, 3.8, WHITE, T[3], T[1], 0.86);
        drawGroundAnvilImpact(p, T, yFoot, w1);
      } else {
        beam(p, C, 0, yCrown, 0, yFoot, w0, w1, 1);
        p.glowLine(0, yCrown + 20, 0, yFoot, crit ? 14 : 10, C[5], crit ? 0.34 : 0.26);
      }
      return;
    }

    // f6 (0.250s) 以降: 即座に 1/5 幅の細い芯へ絞り、低い破断クレセント衝撃輪と点間引きで収束
    const f = clamp((t - 0.228) / 0.22);
    if (f < 1) {
      const thin = Math.pow(1 - f, 1.45);
      const w0 = Math.max(0.9, 2.6 * thin), w1 = Math.max(1.4, o.width * 0.19 * thin + 0.8);
      const yTop = yCrown + (yFoot - yCrown) * (0.24 + 0.50 * f);
      if (o.shaded) shadedPillar(p, T, yTop, yFoot, w0, w1, t, 0.94 * (1 - f * 0.45), crit, false);
      else beam(p, C, 0, yTop, 0, yFoot, w0, w1, 0.94 * (1 - f * 0.45));
      if (f < 0.50) {
        p.glowLine(0, yTop + 10, 0, yFoot, (crit ? 5.5 : 4.2) * thin, T[3], 0.22 * (1 - f / 0.50));
      }
    }

    // f6..f12: 床際で外へ弾けて割れる非対称クレセント衝撃カラー
    const rb = clamp((t - 0.228) / 0.27);
    if (o.shaded && rb < 1) {
      const rx = 34 + 54 * ease.outCubic(rb);
      const ry = rx * 0.16;
      const cy = yFoot - 2 - 14 * ease.outCubic(rb);
      const dfR = clamp((rb - 0.32) / 0.68);
      const arcs = [
        [0.08, 0.72, 1.04], [1.02, 0.96, 0.96], [2.22, 0.76, 1.06],
        [3.38, 0.84, 0.94], [4.76, 0.92, 1.02],
      ];
      for (let ai = 0; ai < arcs.length; ai++) {
        const [a0, span0, rMul] = arcs[ai];
        const span = span0 * (1 - 0.48 * rb);
        const steps = Math.max(5, Math.ceil(rx * rMul * span * 1.1));
        for (let i = 0; i <= steps; i++) {
          if (dfR > 0 && rand(i * 17 + ai * 23, 11, 29) < Math.pow(dfR, 0.82)) continue;
          const u = i / steps, a = a0 + (u - 0.5) * span + span0 * 0.5;
          const px = Math.cos(a) * rx * rMul, py = cy + Math.sin(a) * ry * rMul;
          const taper = Math.sin(Math.PI * u);
          if (taper < 0.18) continue;
          const frontHalf = Math.sin(a) >= 0;
          p.dot(px, py, rb < 0.28 && taper > 0.55 ? WHITE : frontHalf ? T[3] : T[2], Math.max(0.34, (1 - dfR * 0.62) * taper));
          if (rb < 0.24 && frontHalf && taper > 0.45) p.dot(px, py + 1, T[2], 0.78);
        }
      }
    }

    // 点間引きの縦残光 (f7..f17)
    const df = clamp((t - 0.260) / 0.44);
    if (df > 0 && df < 1) {
      const spanH = yFoot - yCrown;
      const yStart = yFoot - spanH * (1 - df * 0.78);
      for (let idx = 0; ; idx++) {
        const y = yFoot - idx * 3.8;
        if (y < yStart) break;
        const pos = clamp(1 - (yFoot - y) / spanH);
        const keep = 0.24 + 0.76 * pos;
        if (rand(idx * 13 + 5, 19, 31) < Math.pow(df, 0.82) / keep) continue;
        p.dot((rand(idx, 3, 7) - 0.5) * 3, y, df < 0.45 ? T[3] : T[2], Math.max(0.34, (1 - df * 0.62) * (0.5 + 0.5 * pos)));
      }
    }
    return;
  }

  const reach = ease.inQuad(clamp(t / o.drop)), fade = 1 - clamp((t - o.drop) / 0.3);
  if (fade <= 0) return;
  const y1 = -o.height * (1 - reach);
  beam(p, C, 0, y1 - o.height, 0, y1, o.width * 0.35 * fade + 1, o.width * fade + 2, 1);
}
