// DICE BOUND 盾・会心 v2 (shield-crit-v2・holy 金 / 2026-12-04 Take 2 非対称シアフィン・低重心衝撃カラー改修):
//   BattleMotion.WeaponSheetHits["shield-crit"] = f6 (6/24s = 0.250s) ＆ slam-impact (f6 炸裂) に 1 コマ完全同期!
//   Take 2 改修点:
//     1. f1〜f2 から聖カイト盾の左上ベベル・聖十字核・収束リボン先端に鮮烈な #fffbe8 (H4) スペキュラハイライトを点灯。
//        cy も f1〜f2 で軽く引き上げた後、f3〜f5 で床へ向けて力強く踏み込み圧縮 (-66 -> -50)。
//     2. f5・f6 の等間隔 1px ピンストライプ直線を全廃し、太さ変化と 4×4 Bayer 尾を持つ非対称テーパー黄金シアフィン／ランスリボンへ刷新。
//     3. f8〜f12 で頭上に浮いていた天使の輪＋くし歯状垂直針を廃止し、Tofu 胴体下部〜中腹の重厚な破断クレセント衝撃カラー (f7〜f10) と
//        斜め外上へ放射飛散する非対称の黄金破片スパーク (f7〜f11) に刷新。
import { fit, clamp, smooth, ease, noise2, rand, rgb, TAU, WHITE } from "../../core/index.js";

export const meta = {
  name: "Shield crit v2 (DICE BOUND)",
  desc: "Two-stage critical shield slam: a golden sacred shield lattice with specular bevels gathers light inward over f1..f5, drops a sculpted 5-tone heavy pillar with tapered shear-fins right on climax f6, then bursts outward in a low broken shock-collar and angled golden shards.",
  tags: ["dicebound", "player", "shield", "crit", "one-shot"],
  size: [320, 260],
  origin: [160, 250],
  duration: 0.75,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#3b1d2a", "#7a3a2c", "#c4652e", "#f0a040", "#ffd25e", "#fff0a0", "#ffffff", "#ffffff"],
    height: 230,
    width: 68,
    seed: 37,
  },
};

const H0 = rgb(12, 10, 8);     // RAMP[0] #2a2622 重厚な暗青銅溝
const H1 = rgb(66, 54, 38);    // RAMP[1] #6a5c48 深い古金陰影
const H2 = rgb(134, 100, 44);  // RAMP[2] #b8923e 黄金主面
const H3 = rgb(202, 168, 86);  // RAMP[3] #f0d68a 輝く淡金ベベル
const H4 = WHITE;              // RAMP[4] #fffbe8 白熱聖光芯

function polySignedDist(pts, px, py) {
  let minDist = 1e9;
  let inside = true;
  for (let i = 0; i < pts.length; i++) {
    const [ax, ay] = pts[i], [bx, by] = pts[(i + 1) % pts.length];
    const ex = bx - ax, ey = by - ay, el = Math.hypot(ex, ey) || 1;
    const sd = (-(px - ax) * ey + (py - ay) * ex) / el;
    if (sd < 0) inside = false;
    if (sd < minDist) minDist = sd;
  }
  return inside ? minDist : -1;
}

// 1px 定規線の代わりに使う、針先テーパー＋4×4 Bayer 尾を持つ黄金ランスリボン／シアフィン
function drawGoldenLanceRibbon(p, x0, y0, x1, y1, wMax, bow = 0, alpha = 1) {
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy);
  if (L < 3 || alpha <= 0.02) return;
  const ux = dx / L, uy = dy / L, nx = -uy, ny = ux;
  const pad = wMax + Math.abs(bow) + 3;
  p.shade(Math.min(x0, x1) - pad, Math.min(y0, y1) - pad, Math.max(x0, x1) + pad, Math.max(y0, y1) + pad, (x, y, out) => {
    const al = (x - x0) * ux + (y - y0) * uy;
    if (al < 0 || al > L) return;
    const u = al / L; // 0 = 尾, 1 = 切っ先
    const curveOff = bow * Math.sin(Math.PI * u);
    const ac = Math.abs((x - x0) * nx + (y - y0) * ny - curveOff);
    const hw = Math.max(0.45, wMax * 0.5 * Math.pow(Math.sin(Math.PI * Math.pow(u, 0.68)), 0.72));
    if (ac > hw) return;
    const q = ac / hw;
    out.c = u > 0.62 && q < 0.46 ? H4 : u > 0.28 && q < 0.74 ? H3 : H2;
    out.a = alpha * smooth(0, 0.30, u) * (q < 0.66 ? 1 : 1 - (q - 0.66) / 0.36);
  });
}

// 段 1 (f1〜f5): 左上 #fffbe8 スペキュラベベル付きの聖盾紋章格子が収縮・踏み込み圧縮する
function drawSacredAegisCharge(p, cy, R, u, yFoot) {
  const shape = [
    [0, -1.04], [0.58, -0.88], [0.88, -0.42], [0.74, 0.24],
    [0, 1.08], [-0.74, 0.24], [-0.88, -0.42], [-0.58, -0.88],
  ].map(([x, y]) => [x * R, cy + y * R]);

  const bx = R * 0.94 + 2, byTop = Math.max(-176, cy - R * 1.08 - 2), byBot = cy + R * 1.12 + 2;
  p.shade(-bx, byTop, bx, byBot, (x, y, out) => {
    const dEdge = polySignedDist(shape, x, y);
    if (dEdge < 0) return;
    const normD = dEdge / Math.max(1, R * 0.85);
    const diag1 = Math.abs(Math.abs(x) * 0.85 + (y - cy) * 0.65 - R * 0.36);
    const diag2 = Math.abs(Math.abs(x) * 0.85 - (y - cy) * 0.65);
    const onLattice = diag1 < 1.35 || diag2 < 1.25;
    // 左上からの光源を受けるスペキュラリム判定 (f1 から鮮烈な #fffbe8 ハイライトを乗せる!)
    const upperLeftSpec = (x * -0.72 + (y - cy) * -0.69) > R * 0.22;

    if (dEdge < 2.2) {
      out.c = (u > 0.56 || upperLeftSpec) ? H4 : H3;
      out.a = 0.96;
    } else if (dEdge < 4.6) {
      out.c = upperLeftSpec ? H3 : (u > 0.62 ? H3 : H2);
      out.a = 0.74;
    } else if (onLattice) {
      out.c = (u > 0.45 || (upperLeftSpec && normD < 0.45)) ? H3 : H2;
      out.a = 0.56 + 0.24 * u;
    } else {
      const qLit = (x < 0 && y < cy) || (x >= 0 && y >= cy);
      out.c = u > 0.72 ? (qLit ? H2 : H1) : (qLit ? H1 : H0);
      out.a = (0.22 + 0.18 * u) * (0.62 + 0.38 * (1 - normD));
    }
  });

  // 外枠と内枠: 左上冠エッジ (5->6->7->0->1) は f1 から白熱 #fffbe8 でキラリと光らせる
  for (let i = 0; i < shape.length; i++) {
    const [ax, ay] = shape[i], [bx2, by2] = shape[(i + 1) % shape.length];
    const specEdge = i >= 5 || i === 0;
    p.line(ax, ay, bx2, by2, (specEdge || u > 0.58) ? H4 : H3, 0.98);
    p.line(ax * 0.74, cy + (ay - cy) * 0.74, bx2 * 0.74, cy + (by2 - cy) * 0.74, specEdge ? H3 : H2, 0.82);
    if (u > 0.42 || specEdge) {
      p.glowLine(ax, ay, bx2, by2, 4.2, H3, specEdge ? (0.16 + 0.14 * u) : 0.22 * ((u - 0.42) / 0.58));
    }
  }

  // 聖十字クレスト＋中心の白熱ダイヤ核 (f1 から #fffbe8 コアが輝く)
  const crossY = cy - R * 0.14;
  p.line(0, Math.max(-174, cy - R * 0.96), 0, cy + R * 0.98, H4, 0.92);
  p.line(-R * 0.76, crossY, R * 0.76, crossY, u > 0.35 ? H4 : H3, 0.90);
  const dr = 3 + Math.round(2 * u);
  for (let dy = -dr; dy <= dr; dy++) {
    const sp = dr - Math.abs(dy);
    for (let dx = -sp; dx <= sp; dx++) {
      p.dot(dx, crossY + dy, Math.abs(dx) + Math.abs(dy) <= 2 ? H4 : H3, 0.96);
    }
  }

  // 周囲から渦巻き気味に吸い込まれる 5 本の非対称テーパー黄金リボン (等間隔 1px 定規線を廃止)
  const convSpec = [
    [-2.42, 1.18, 3.6,  3.5], [-0.68, 1.06, 3.2, -3.0], [0.46, 0.94, 3.0,  2.5],
    [ 2.18, 1.12, 3.4, -2.8], [-1.54, 1.24, 3.8,  2.0],
  ];
  for (const [ang0, lenMul, wM, bow] of convSpec) {
    const a = ang0 + u * 0.28;
    const d1 = R * 0.88 + 26 * (1 - u);
    const d0 = d1 + (24 * lenMul) * (1 - u * 0.30);
    const x0 = Math.cos(a) * d0, y0 = Math.max(-174, cy + Math.sin(a) * d0 * 0.90);
    const x1 = Math.cos(a) * d1, y1 = Math.max(-174, cy + Math.sin(a) * d1 * 0.90);
    drawGoldenLanceRibbon(p, x0, y0, x1, y1, wM, bow * (1 - u * 0.5), 0.88);
  }

  // f4〜f5: 圧縮完了の十字ランスフレア＋地平予兆ライン
  if (u > 0.58) {
    const k = (u - 0.58) / 0.42;
    drawGoldenLanceRibbon(p, -34 * k, crossY, 0, crossY, 4.2 * k + 1, 0, 0.95);
    drawGoldenLanceRibbon(p,  34 * k, crossY, 0, crossY, 4.2 * k + 1, 0, 0.95);
    drawGoldenLanceRibbon(p, 0, crossY - 26 * k, 0, crossY + 26 * k, 3.8 * k + 1, 0, 0.95);
    const hwFloor = 94 * k;
    p.line(-hwFloor, yFoot, hwFloor, yFoot, k > 0.55 ? H4 : H3, 0.88 * k);
  }

  // f5 (Climax 直前 1 コマ): ピンストライプ線の代わりに、太さの異なる 3 本の非対称テーパー黄金スピアリボンが上から貫く!
  if (u > 0.82) {
    const pk = (u - 0.82) / 0.18;
    drawGoldenLanceRibbon(p,   0, -162,   0, yFoot - 2, 5.4,  0.0, 0.96 * pk);
    drawGoldenLanceRibbon(p, -22, -146, -11, -8,        4.0, -2.5, 0.90 * pk);
    drawGoldenLanceRibbon(p,  26, -124,  13, -12,       3.6,  2.2, 0.88 * pk);
  }
}

// 段 2 (f6 = Climax): 5 段 holy ランプをフルに使った建築的フルーティング極太黄金柱
function shadedHolyColumn(p, y0, y1, w0, w1, t, k = 1, edgeGlow = true) {
  const L = y1 - y0;
  if (L < 4 || k <= 0.02) return;
  const maxHw = Math.max(w0, w1) * 0.62 + 5;
  p.shade(-maxHw, y0 - 14, maxHw, y1, (x, y, out) => {
    const alBase = (y - y0) / L;
    if (alBase < -0.09 || alBase > 1) return;
    const footFlare = alBase > 0.78 ? 1 + 0.18 * Math.pow((alBase - 0.78) / 0.22, 1.45) : 1;
    const hw = Math.max(1.0, ((w0 + (w1 - w0) * clamp(alBase)) * 0.5) * footFlare);
    const ad = Math.abs(x);
    if (ad > hw * 1.03) return;

    const rimPx = hw - ad;
    const spire = (rimPx < 3.4 ? (x < 0 ? -13 : -9) : 0)
      - 12 * Math.pow(Math.max(0, Math.cos(x * 0.29 + 0.4)), 2)
      + 10 * Math.pow(Math.sin(x * 0.19 - 0.5), 2);
    const yStart = y0 + spire;
    if (y < yStart) return;
    const al = clamp((y - yStart) / Math.max(1, y1 - yStart));

    const strand = noise2(x * 0.24, y * 0.038 - t * 26, 37);
    const vY1 = y1 - 5 - ad * 0.46;
    const vY2 = y1 - 20 - ad * 0.42;
    const onV1 = Math.abs(y - vY1) < 3.2 && al > 0.68;
    const onV2 = Math.abs(y - vY2) < 2.3 && al > 0.60;

    let col;
    if (rimPx < 3.0 || onV1 || (y1 - y < 3.0)) col = H4;
    else if (rimPx < 6.8 || onV2 || (ad < 2.2 && al > 0.28)) col = H3;
    else {
      const flute1 = Math.abs(ad - hw * 0.33) < hw * 0.13;
      const flute2 = Math.abs(ad - hw * 0.65) < hw * 0.09;
      if (flute1 && strand < 0.28) col = strand < -0.18 ? H0 : H1;
      else if (flute2 && strand < 0.10) col = H1;
      else if (x < -hw * 0.06) col = strand > 0.22 ? H3 : H2;
      else if (x > hw * 0.16) col = strand < -0.22 ? H1 : H2;
      else col = strand > 0.30 ? H3 : H2;
    }

    const topAlpha = al < 0.19 ? smooth(0, 0.19, al) : 1;
    out.c = col;
    out.a = k * topAlpha;
    if (edgeGlow && (rimPx < 2.8 || onV1)) {
      out.l = H4;
      out.k = 0.58 * k * topAlpha;
    }
  });

  if (edgeGlow) {
    const gy0 = y0 + 18;
    p.glowLine(-w0 * 0.50, gy0, -w1 * 0.54, y1 - 1, 7.8, H3, 0.33 * k);
    p.glowLine(w0 * 0.50, gy0, w1 * 0.54, y1 - 1, 7.8, H3, 0.33 * k);
  }
}

// f6 着弾瞬間: 接地アンビル大閃光＋左右非対称の聖盾偏向大衝撃翼
function drawCritAegisShockWings(p, yFoot, wFoot) {
  const hw = wFoot * 0.5;
  p.shade(-126, yFoot - 4, 122, yFoot + 2, (x, y, out) => {
    const span = x < 0 ? 126 : 120;
    const ux = Math.abs(x) / span;
    const uy = Math.abs(y - (yFoot - 0.8)) / 3.6 * (0.40 + 0.90 * ux);
    if (ux + uy > 1.06) return;
    out.c = ux < 0.46 && uy < 0.48 ? H4 : ux < 0.76 ? H3 : H2;
    out.a = ux < 0.78 ? 1 : 1 - (ux - 0.78) / 0.28;
  });
  p.glowLine(-102, yFoot - 1, 98, yFoot - 1, 6.2, H3, 0.38);

  for (const [dir, wH, reachX] of [[-1, 44, 46], [1, 38, 50]]) {
    const bx = dir * (hw + 3);
    p.shade(dir < 0 ? bx - reachX - 5 : bx - 2, yFoot - wH - 1, dir < 0 ? bx + 2 : bx + reachX + 5, yFoot + 1, (x, y, out) => {
      const h = (yFoot - y) / wH;
      if (h < 0 || h > 1) return;
      const curveX = bx + dir * (reachX * Math.pow(h, 0.68));
      const th = 8.0 * (1 - h * 0.76) + 0.8;
      const off = (x - curveX) * dir;
      if (off > 1.5 || off < -th) return;
      const q = -off / th;
      out.c = q < 0.34 ? H4 : q < 0.68 ? H3 : H2;
      out.a = 1 - h * 0.22;
    });
    drawGoldenLanceRibbon(p, dir * (hw + reachX + 20), yFoot - wH * 0.62, dir * (hw - 2), yFoot - 1, 4.2, 0, 0.94);
  }
}

export function draw(p, t, o) {
  fit(o.palette, 8);
  if (t <= 0.01 || t > 0.50) return;

  const yFoot = 7;
  const yCrown = -160;

  // ---- 段 1 (f1〜f5: 0.042..0.208s): 聖盾紋章格子が引き上げ -> 踏み込み圧縮で光を溜める ----
  if (t < 0.230) {
    const u = clamp((t - 0.040) / 0.168);
    // f1〜f2 でわずかに浮き上がり (-61 -> -66)、f3〜f5 で床へ力強く踏み込む (-66 -> -50)
    const cy = u < 0.32 ? -61 - 5 * Math.sin((u / 0.32) * (Math.PI * 0.5)) : -66 + 16 * ease.inQuad((u - 0.32) / 0.68);
    const R = 64 * (1 - 0.64 * ease.inQuad(u)) + 8;
    drawSacredAegisCharge(p, cy, R, u, yFoot);
    return;
  }

  // ---- 段 2 (f6: 0.250s = Climax): 極太 5 階調黄金大光柱＋非対称テーパー黄金シアフィン 3 翼 (1px ピンストライプ線ゼロ) ----
  if (t < 0.270) {
    const w0 = o.width * 0.68, w1 = o.width * 1.38;
    shadedHolyColumn(p, yCrown, yFoot, w0, w1, t, 1, true);
    // 柱の両脇を切り裂く 3 枚の非対称テーパー黄金シアフィン (高低・太さ・反りを変えて手描き感を出す)
    drawGoldenLanceRibbon(p, -w0 * 0.58 - 9,  -142, -w1 * 0.55 - 6, -20, 6.2, -3.5, 0.95);
    drawGoldenLanceRibbon(p,  w0 * 0.58 + 10, -118,  w1 * 0.55 + 8, -12, 5.8,  3.2, 0.94);
    drawGoldenLanceRibbon(p, -w0 * 0.72 - 18,  -84, -w1 * 0.64 - 14, -8, 4.2, -2.0, 0.85);
    drawCritAegisShockWings(p, yFoot, w1);
    return;
  }

  // ---- f7 (0.292s) 以降: 柱を即座に 1/5 細芯へ絞り、低い破断クレセント衝撃カラー＆斜め飛散シャードへ ----
  const f = clamp((t - 0.270) / 0.135);
  if (f < 1) {
    const thin = Math.pow(1 - f, 1.42);
    const w0 = Math.max(1.2, 3.4 * thin), w1 = Math.max(1.8, o.width * 0.19 * thin + 0.9);
    const yTop = yCrown + (yFoot - yCrown) * (0.22 + 0.48 * f);
    shadedHolyColumn(p, yTop, yFoot, w0, w1, t, 0.95 * (1 - f * 0.45), false);
    if (f < 0.55) {
      p.glowLine(0, yTop + 12, 0, yFoot, 5.0 * (0.4 + 0.6 * thin), H3, 0.24 * (1 - f / 0.55));
    }
  }

  // 反発 (f7〜f10: 0.272..0.440s): 頭上の浮遊天使輪を廃止し、Tofu 下腹部〜中腹の高さで外へ割れて弾ける重厚な破断衝撃カラー!
  const rb = clamp((t - 0.272) / 0.168);
  if (t >= 0.272 && rb < 1) {
    const ry = yFoot - 8 - 44 * ease.outCubic(rb); // 最大でも y ≈ -45 (screen y ≈ 145 = Tofu 胴体中央下寄り!)
    const rx = 38 + 76 * ease.outCubic(rb);
    const sy = 0.20;
    const thickBand = rb < 0.22; // f7 で分厚い黄金カラー、f8〜f10 で非対称クレセント破片へ割れて点間引き消滅
    const df = clamp((rb - 0.36) / 0.64);
    const segs = [
      [0.05, 0.88, 1.04], [1.14, 0.82, 0.95], [2.20, 0.92, 1.06],
      [3.42, 0.78, 0.93], [4.62, 0.96, 1.02],
    ];
    for (let si = 0; si < segs.length; si++) {
      const [aStart, span0, rMul] = segs[si];
      const span = span0 * (1 - 0.52 * rb);
      const steps = Math.max(6, Math.ceil(rx * rMul * span * 1.15));
      for (let i = 0; i <= steps; i++) {
        if (df > 0 && rand(i * 19 + si * 29, 13, 31) < Math.pow(df, 0.82)) continue;
        const u = i / steps, g = aStart + (u - 0.5) * span + span0 * 0.5;
        const taper = Math.sin(Math.PI * u);
        if (taper < 0.15) continue;
        const x = Math.cos(g) * rx * rMul, y = ry + Math.sin(g) * rx * rMul * sy;
        const front = Math.sin(g) >= 0;
        const th = thickBand ? Math.max(1, Math.round((front ? 5 : 3) * taper)) : (rb < 0.48 && front && taper > 0.45 ? 2 : 1);
        for (let dy = 0; dy < th; dy++) {
          const c = dy === 0 && (thickBand || rb < 0.44) ? H4 : dy < 3 ? H3 : H2;
          p.dot(x, y + dy - (th >> 1), c, Math.max(0.35, (1 - df * 0.60) * (0.45 + 0.55 * taper)));
        }
      }
    }
  }

  // 斜め外上へ放射飛散する非対称黄金シャード＆スパーク 9 本 (f7〜f11・等間隔の垂直くし歯を完全廃止)
  const shU = clamp((t - 0.272) / 0.195);
  if (t >= 0.272 && shU < 1) {
    const shards = [
      [-18, -2.28, 118, 22, 3.2], [-10, -1.92, 134, 26, 2.8], [-28, -2.58, 96, 18, 2.6],
      [ -4, -1.70, 108, 20, 2.4], [  7, -1.36, 128, 25, 3.0], [ 16, -1.04, 114, 21, 2.8],
      [ 26, -0.74,  98, 17, 2.5], [-36, -2.76,  84, 14, 2.2], [ 34, -0.58,  88, 15, 2.2],
    ];
    const dfS = clamp((shU - 0.42) / 0.58);
    for (let idx = 0; idx < shards.length; idx++) {
      const [x0, ang, dist, baseLen, wS] = shards[idx];
      const prog = ease.outCubic(shU);
      const ca = Math.cos(ang), sa = Math.sin(ang);
      const hx = x0 + ca * dist * prog;
      const hy = Math.max(-168, (yFoot - 4) + sa * dist * prog + 24 * shU * shU);
      const curLen = baseLen * (1 - shU * 0.62);
      const tx = hx - ca * curLen, ty = hy - sa * curLen;
      if (dfS > 0.25) {
        const nf = clamp((dfS - 0.25) / 0.75);
        for (let s = 0; s <= 7; s++) {
          if (rand(s * 17 + idx * 13, 7, 23) < Math.pow(nf, 0.82)) continue;
          const u = s / 7;
          p.dot(tx + (hx - tx) * u, ty + (hy - ty) * u, u > 0.6 ? H3 : H2, Math.max(0.35, 1 - nf * 0.60));
        }
      } else {
        drawGoldenLanceRibbon(p, tx, ty, hx, hy, wS * (1 - shU * 0.45), 0, 0.94 * (1 - shU * 0.35));
      }
    }
  }

  // 縦芯の点間引き残光 (f8〜f11)
  const df = clamp((t - 0.290) / 0.185);
  if (df > 0 && df < 1) {
    const spanH = yFoot - yCrown;
    const yStart = yFoot - spanH * (1 - df * 0.78);
    for (let idx = 0; ; idx++) {
      const y = yFoot - idx * 3.8;
      if (y < yStart) break;
      const pos = clamp(1 - (yFoot - y) / spanH);
      if (rand(idx * 13 + 5, 19, 31) < Math.pow(df, 0.82) / (0.25 + 0.75 * pos)) continue;
      p.dot((rand(idx, 3, 7) - 0.5) * 3, y, df < 0.5 ? H3 : H2, Math.max(0.34, (1 - df * 0.62) * (0.5 + 0.5 * pos)));
    }
  }
}
