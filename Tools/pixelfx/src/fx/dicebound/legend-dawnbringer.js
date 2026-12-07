// DICE BOUND 段 4 LEGENDARY 盾「ドーンブリンガー」v5 (2026-12-04 Take 2 完全接地非対称暁雲・太陽核・溜め重量改修):
//   BattleMotion.WeaponSheetHits 完全同期:
//     weapon-shield-legend-normal: Climax = f3 (3/24s = 0.125s)
//     weapon-shield-legend-crit  : Climax = f8 (8/24s = 0.333s)
//   Take 2 改修の核心:
//     1. 暁の砂塵雲バンク (makeDawnCloudBanks) の完全接地＆単一連続多層化＆左右非対称化:
//        下段スカートローブ群を y=0 (FEET=197) に終始完全接地 (liftY=0) させつつ先端まで連続配置し、
//        中空浮遊と 4 島分裂・ロールシャッハ左右対称を完全解消 (左バンク=低姿勢長リーチ 6 ローブ / 右バンク=高波頭二段カール 7 ローブ)。
//     2. 地平線中心 (240,197) の r0=10 分度器空き穴を完全解消:
//        dawnRay の開始半径を r0=2.5 へ引き込み、f3〜f6 (通常) / f8〜f12 (会心) にかけて地平線に根差すトゲ付き太陽核アーチ (drawSolarHeartArch) を維持冷却。
//     3. 会心 f1〜f7 溜めの存在感と重量演出強化:
//        外側八角ルーン枠に空青 (#486db5)＋朝光金 (#ffd072/#fff2bc) の頂点スペキュラ煌めきを灯し、
//        西門大盾が f1〜f3 で息を吸い込んだ後 f4〜f7 で地平線へ向けてグッと沈み込みロックオン (cy: -64 -> -49) してから f8 で大爆発!
import { Rng, fit, band, clamp, smooth, ease, noise2, rand, hex, TAU, WHITE } from "../../core/index.js";
import { makeCracks, SOOT } from "../impacts/_lib.js";

export const meta = {
  name: "Dawnbringer v5 (DICE BOUND Legendary Shield)",
  desc: "West-Gate midnight-blue shield bastion braces into the horizon and erupts into a 6-tone shaded sunrise dome-wall, living solar heart, radiant sunbeam fan, and floor-grounded asymmetric Bayer-dithered dawn-dust cloud banks.",
  tags: ["dicebound", "player", "legend", "shield", "dawn", "one-shot"],
  size: [420, 260],
  origin: [210, 230],
  duration: 1.45,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#060e3f", "#111d6b", "#486db5", "#e09836", "#ffd072", "#fff2bc", "#ffffff", "#ffffff"],
    sparks: ["#ffffff", "#fff2bc", "#ffd072", "#e09836"],
    crit: false,
    seed: 31,
  },
};

const D0 = hex("#060e3f"); // RAMP[0] #111d6b 深夜藍
const D1 = hex("#1b2f6e"); // RAMP[1] #486db5 空青
const D2 = hex("#9c5618"); // RAMP[2] #e09836 暁琥珀
const D3 = hex("#d88e28"); // RAMP[3] #ffd072 夜明け金
const D4 = hex("#ffd072"); // RAMP[4] #fff2bc 朝光
const D5 = WHITE;          // RAMP[5] #ffffff 白芯

function polyEdgeDist(pts, px, py) {
  let minD = 1e9;
  for (let i = 0; i < pts.length; i++) {
    const [ax, ay] = pts[i], [bx, by] = pts[(i + 1) % pts.length];
    const ex = bx - ax, ey = by - ay, el = Math.hypot(ex, ey) || 1;
    const sd = (-(px - ax) * ey + (py - ay) * ex) / el;
    if (sd < 0) return -1;
    if (sd < minD) minD = sd;
  }
  return minD;
}

// 溜め後半の地平線スピンドル煌めき (丸 p.glow ゼロ)
function drawHorizonSpindleStar(p, cx, cy, rx, ry, k) {
  if (rx < 2 || k <= 0.02) return;
  p.shade(cx - rx - 2, cy - ry - 2, cx + rx + 2, cy + ry + 2, (x, y, out) => {
    const nx = Math.abs(x - cx) / rx, ny = Math.abs(y - cy) / ry;
    const q = Math.pow(nx, 0.68) + Math.pow(ny, 0.72);
    if (q > 1) return;
    out.c = q < 0.34 ? D5 : q < 0.62 ? D4 : q < 0.84 ? D3 : D2;
    out.a = k * (q < 0.75 ? 1 : (1 - q) / 0.25);
  });
  p.line(cx - rx * 1.35, cy, cx + rx * 1.35, cy, D5, 0.95 * k);
  p.line(cx, cy - ry * 1.25, cx, cy + ry * 0.85, D4, 0.88 * k);
  p.glowLine(cx - rx * 0.9, cy, cx + rx * 0.9, cy, 4.5, D3, 0.28 * k);
}

// 解放後に地平線原点 (0,0) に宿り光条の根元を満たす「トゲ付き太陽核ハーフアーチ」 (r0=10 の分度器空き穴を完全解消・単一真円ではない太陽冠)
function drawSolarHeartArch(p, tRel, crit) {
  const dur = crit ? 0.54 : 0.34;
  const u = tRel / dur;
  if (u < 0 || u >= 1) return;
  const rx = (crit ? 28 : 20) * (1 - 0.52 * ease.outQuad(u)) + 4;
  const ry = (crit ? 17 : 12) * (1 - 0.55 * ease.outQuad(u)) + 2.5;
  const df = clamp((u - 0.52) / 0.48);
  p.shade(-rx * 1.35 - 2, -ry * 1.45 - 2, rx * 1.35 + 2, 2, (x, y, out) => {
    if (y > 1.2) return;
    const nx = x / rx, ny = Math.min(0, y) / ry;
    const d0 = Math.hypot(nx, ny);
    const ang = Math.atan2(ny, nx); // -PI..0
    // 7 本のコロナ棘で真円・半円に見せず燃える太陽冠シルエットにする
    const corona = 1 + 0.26 * Math.pow(Math.abs(Math.sin(7 * ang)), 1.6) - 0.10 * Math.cos(4 * ang);
    const q = d0 / corona;
    if (q > 1) return;
    if (df > 0 && rand(Math.round(x * 3) + 17, Math.round(y * 3) + 29, 37) < Math.pow(df, 0.85) * q) return;
    if (q < 0.34 && u < 0.55) out.c = D5;
    else if (q < 0.58 && u < 0.78) out.c = D4;
    else if (q < 0.78) out.c = D3;
    else if (q < 0.92) out.c = D2;
    else out.c = D1;
    out.a = (1 - df * 0.58) * (q < 0.76 ? 1 : (1 - q) / 0.24) * (y > 0 ? 1 - y / 1.3 : 1);
  });
}

// 西門の大盾紋章 (f1〜f4 外側八角ルーンに空青＋黄金スペキュラを灯し、f5〜f7 で地平線へ踏み込み圧縮)
function drawShieldBastion(p, cy, S, u, crit) {
  const pts = [
    [0, -1.04], [0.84, -0.76], [0.76, 0.14], [0, 1.06], [-0.76, 0.14], [-0.84, -0.76],
  ].map(([x, y]) => [x * S, cy + y * S]);

  // 会心のみ: 外側から回転収縮する八角形の薄明ルーン枠 (f1 から空青 D1 ＋ 頂点に朝光金 D4/D3 スペキュラ煌めき!)
  if (crit && u < 0.90) {
    const cu = clamp(u / 0.90);
    const octR = S * (1.68 - 0.64 * ease.inQuad(cu));
    const octPts = Array.from({ length: 8 }, (_, i) => {
      const a = -Math.PI / 2 + (i * TAU) / 8 + cu * 0.26;
      return [Math.cos(a) * octR * 1.06, Math.max(-184, cy + Math.sin(a) * octR * 0.92)];
    });
    const segCol = cu > 0.55 ? D3 : D1;
    const tipCol = cu > 0.45 ? D5 : D4;
    for (let i = 0; i < 8; i++) {
      const [ax, ay] = octPts[i], [bx, by] = octPts[(i + 1) % 8];
      const mx0 = ax + (bx - ax) * 0.34, my0 = ay + (by - ay) * 0.34;
      const mx1 = ax + (bx - ax) * 0.66, my1 = ay + (by - ay) * 0.66;
      p.line(ax, ay, mx0, my0, segCol, 0.82 + 0.18 * cu);
      p.line(mx1, my1, bx, by, segCol, 0.82 + 0.18 * cu);
      // 頂点コーナーに黄金/朝光の小さな菱形ルーン釘を打ち、暗背景でも f1 から鮮明に読ませる
      p.px(ax, ay, tipCol);
      p.dot(ax - 1, ay, D3, 0.85);
      p.dot(ax + 1, ay, D3, 0.85);
      p.dot(ax, ay - 1, D3, 0.85);
      p.dot(ax, ay + 1, D3, 0.85);
    }
  }

  // 会心のみ: 中盤〜臨界、周囲 8 方向から盾核へ流れ込むテーパー暁光リボン
  if (crit && u > 0.20) {
    const fu = clamp((u - 0.20) / 0.80);
    for (let i = 0; i < 8; i++) {
      const a = (i / 8) * TAU + Math.PI / 8 + (i % 2 ? 0.06 : -0.06);
      const d1 = S * (1.48 - 0.92 * ease.inQuad(fu));
      const d0 = d1 + (i % 2 ? 15 : 22) + 10 * fu;
      const x0 = Math.cos(a) * d0, y0 = Math.max(-184, cy + Math.sin(a) * d0 * 0.92);
      const x1 = Math.cos(a) * d1, y1 = Math.max(-184, cy + Math.sin(a) * d1 * 0.92);
      const xm = (x0 + x1) * 0.5, ym = (y0 + y1) * 0.5;
      p.line(x0, y0, xm, ym, fu > 0.5 ? D3 : D1, 0.72 + 0.25 * fu);
      p.line(xm, ym, x1, y1, fu > 0.55 ? D5 : D4, 0.85 + 0.15 * fu);
    }
  }

  // 盾内部の 4×4 Bayer 網点装甲シェーディング
  const dawnLineY = (cy + S * 1.06) - (S * 2.12) * Math.pow(u, 1.12);
  p.shade(-S * 0.9, Math.max(-186, cy - S * 1.1), S * 0.9, cy + S * 1.1, (x, y, out) => {
    const dEdge = polyEdgeDist(pts, x, y);
    if (dEdge < 0) return;
    const crossV = Math.abs(x) < (crit && u > 0.62 ? 2.3 : 1.6);
    const crossH = Math.abs(y - (cy - S * 0.16)) < 1.6 && Math.abs(x) < S * 0.72;
    const saltire = Math.abs(Math.abs(x) * 0.92 - Math.abs(y - (cy - S * 0.12)) * 0.78) < 1.2 && dEdge > 4;
    const sunRisen = y >= dawnLineY;
    const upperLeftSpec = (x * -0.7 + (y - cy) * -0.7) > S * 0.28;

    if (dEdge < 2.3) {
      out.c = (u > 0.68 || upperLeftSpec) ? D5 : sunRisen ? D4 : D1;
      out.a = 0.96;
    } else if (dEdge < 4.8) {
      out.c = sunRisen ? (u > 0.62 ? D3 : D2) : (upperLeftSpec ? D3 : D1);
      out.a = 0.80;
    } else if (crossV || crossH) {
      out.c = u > 0.64 ? D5 : sunRisen ? D4 : D3;
      out.a = 0.94;
    } else if (saltire) {
      out.c = sunRisen ? D2 : D1;
      out.a = 0.68;
    } else {
      const upperLeftOrLowerRight = (x < 0 && y < cy - S * 0.16) || (x >= 0 && y >= cy - S * 0.16);
      if (sunRisen && u > 0.42) {
        out.c = y > cy + S * 0.40 && u > 0.72 ? D3 : upperLeftOrLowerRight ? D2 : D1;
        out.a = 0.32 + 0.14 * u;
      } else {
        out.c = upperLeftOrLowerRight ? D1 : D0;
        out.a = 0.30 + 0.14 * u;
      }
    }
  });

  // 外枠のシャープな輪郭 (左上肩は f1 から朝光スペキュラ)
  for (let i = 0; i < pts.length; i++) {
    const [ax, ay] = pts[i], [bx, by] = pts[(i + 1) % pts.length];
    const specSide = i === 5 || i === 0;
    const rimCol = u > 0.66 ? D5 : specSide ? D4 : u > 0.32 ? D3 : D1;
    p.line(ax, ay, bx, by, rimCol, 0.98);
    if (crit && u > 0.46) {
      const hk = (u - 0.46) / 0.54;
      p.glowLine(ax, ay, bx, by, 5, u > 0.76 ? D4 : D3, 0.26 * hk);
    }
  }

  // 盾中心の太陽菱形ボス
  const br = crit ? 6 : 5;
  const byC = cy - S * 0.16;
  for (let dy = -br; dy <= br; dy++) {
    const span = br - Math.abs(dy);
    for (let dx = -span; dx <= span; dx++) {
      const manh = Math.abs(dx) + Math.abs(dy);
      p.dot(dx, byC + dy, manh <= 1 ? D5 : manh >= br - 1 ? (u > 0.45 ? D4 : D3) : (u > 0.6 ? D3 : D2), 0.96);
    }
  }

  // 盾下尖端から地平線核 (0,0) への黄金アンカー光柱 (踏み込みと同時に太く白熱)
  if (u > (crit ? 0.50 : 0.42)) {
    const lk = (u - (crit ? 0.50 : 0.42)) / (crit ? 0.50 : 0.58);
    p.line(0, cy + S * 1.04, 0, 0, lk > 0.45 ? D5 : D4, 0.96 * lk);
    if (crit && lk > 0.35) {
      p.line(-1, cy + S * 0.94, -1, 0, D4, 0.85 * lk);
      p.line(1, cy + S * 0.94, 1, 0, D4, 0.85 * lk);
      p.glowLine(0, cy + S * 0.60, 0, 0, 5.5, D3, 0.32 * lk);
    }
  }

  // ヒーターシールド相似形の六角紋章パルス
  const waves = crit ? [u * 2.4, u * 2.4 - 0.65, u * 2.4 - 1.3] : [u * 1.45];
  for (const w of waves) {
    if (w <= 0 || w >= 1) continue;
    const sc = 0.35 + 0.72 * ease.outCubic(w);
    const wCol = w < 0.38 ? D5 : w < 0.72 ? D3 : D1;
    for (let i = 0; i < pts.length; i++) {
      const [ax, ay] = pts[i], [bx, by] = pts[(i + 1) % pts.length];
      p.line(ax * sc, cy + (ay - cy) * sc, bx * sc, cy + (by - cy) * sc, wCol, Math.max(0.34, 1 - w * 0.84));
    }
  }
}

// 昇る朝日の 6 階調ドーム壁 (丸 p.glow ゼロ)
function drawSunriseDomeWall(p, R, th, sy, t, thick, k = 1, df = 0) {
  if (R < 4 || th < 0.5 || k <= 0.02) return;
  if (df > 0.42) {
    const f = clamp((df - 0.42) / 0.58);
    if (f >= 0.92) return;
    const steps = Math.ceil(R * Math.PI * 1.15);
    for (let i = 0; i <= steps; i++) {
      const g = Math.PI + (i / steps) * Math.PI;
      const edge = Math.sin(g - Math.PI);
      if (rand(i * 19 + 7, 13, 31) < Math.pow(f, 0.82) / (0.28 + 0.72 * edge)) continue;
      p.dot(Math.cos(g) * R, Math.sin(g) * R * sy, f < 0.48 ? D3 : D1, Math.max(0.36, (1 - f * 0.60) * k));
    }
    return;
  }

  const rx = Math.min(226, R + 2), ry = Math.min(190, R * sy + 2);
  p.shade(-rx, -ry, rx, 1, (x, y, out) => {
    if (y > 0) return;
    const d = Math.hypot(x, y / sy);
    if (d > R + 0.5 || d < R - th - 1) return;
    const ang = Math.atan2(y / sy, x);
    const arch = Math.max(0, Math.sin(-ang));
    const wNow = th * (0.38 + 0.62 * Math.pow(arch, 0.52));
    const q = (R - d) / Math.max(0.6, wNow);
    if (q < 0 || q > 1) return;

    const strand = noise2(ang * 16, d * 0.11 - t * 18, 31);
    let col;
    if (thick) {
      const qMod = clamp(q + strand * 0.11, 0, 1);
      if (q < 0.11) col = D5;
      else if (qMod < 0.28) col = D4;
      else if (qMod < 0.48) col = D3;
      else if (qMod < 0.68) col = D2;
      else if (qMod < 0.86) col = D1;
      else col = D0;
    } else {
      col = q < 0.36 ? D5 : q < 0.72 ? D4 : D3;
    }

    out.c = col;
    out.a = k * (0.45 + 0.55 * Math.min(1, arch * 2.8)) * (1 - df * 0.45);
    if (q < 0.14) {
      out.l = thick ? D4 : D3;
      out.k = (thick ? 0.52 : 0.26) * k * (1 - df);
    }
  });
}

// 太陽核 r0=2.5 から途切れなく放射する暁サンバースト光条
function dawnRay(p, a, L, w0, k, df, id) {
  if (L < 4 || k <= 0.02) return;
  const ca = Math.cos(a), sa = Math.sin(a), r0 = 2.5;
  const maxR = Math.min(
    sa < -0.05 ? 189 / -sa : 224,
    Math.abs(ca) > 0.05 ? 222 / Math.abs(ca) : 224
  );
  const effL = Math.min(L, Math.max(4, maxR - r0));
  const x0 = ca * r0, y0 = sa * r0, x1 = ca * (r0 + effL), y1 = sa * (r0 + effL);

  if (df > 0.40) {
    const f = clamp((df - 0.40) / 0.60);
    if (f >= 0.90) return;
    const n = Math.max(3, Math.ceil(effL * 0.40));
    for (let i = 0; i <= n; i++) {
      const u = i / n;
      if (u < f * 0.64) continue;
      if (rand(i * 17 + id * 13, id * 5 + 3, 29) < Math.pow(f, 0.82) / (0.28 + 0.72 * (1 - u))) continue;
      const r = r0 + effL * u;
      p.dot(ca * r, sa * r, u < 0.42 ? D3 : u < 0.75 ? D2 : D1, Math.max(0.36, (1 - f * 0.58) * k));
    }
    return;
  }

  const pad = w0 + 2;
  p.shade(Math.min(x0, x1) - pad, Math.min(y0, y1) - pad, Math.max(x0, x1) + pad, Math.max(y0, y1) + pad, (x, y, out) => {
    const along = x * ca + y * sa - r0, u = along / effL;
    if (u < 0 || u > 1 || y > 1) return;
    const across = Math.abs(-x * sa + y * ca), w = (w0 / 2) * (1 - u * 0.88) + 0.34;
    if (across > w) return;
    const spine = across < 0.85;
    out.c = spine
      ? (u < 0.38 ? D5 : u < 0.70 ? D4 : D3)
      : (u < 0.30 ? D4 : u < 0.60 ? D3 : u < 0.85 ? D2 : D1);
    out.a = (u < 0.74 ? k : k * (1 - (u - 0.74) / 0.26)) * (1 - df * 0.42);
  });
  if (df < 0.26) {
    p.glowLine(x0, y0, ca * (r0 + effL * 0.65), sa * (r0 + effL * 0.65), 4.5, D3, 0.15 * k * (1 - df / 0.26));
  }
}

function dawnTurb(x, y, ph) {
  const n1 = Math.sin(x * 0.28 + y * 0.46 + ph);
  const n2 = Math.sin(x * 0.65 - y * 0.52 + ph * 1.61);
  const n3 = Math.sin(x * 1.15 + y * 0.89 - ph * 0.85);
  return 0.5 + 0.27 * n1 + 0.16 * n2 + 0.07 * n3;
}

// Take 2 完全接地・単一連続多層・左右非対称の「4×4 Bayer 網点・暁の砂塵雲バンク」
//   ・各側とも内裾 (tx=0.22) から外先端 (tx=1.08) まで下段スカートローブ (oy=-1.8..-2.8, liftY=0) が連続して y=0 床面を這うため、
//     中空浮遊も 4 島分裂も一切起きず、1 つの分厚い地平線砂塵バンクとしてうねり広がる!
//   ・左 (dir=-1: 6 ローブ・横長 1.07x リーチ・強いシアー) と右 (dir=+1: 7 ローブ・コンパクト 0.86x リーチ・高い二段波頭カール) で
//     約 22% の明確な非対称シルエットを持たせ、鏡写し感を完全排除!
function makeDawnCloudBanks(Rg, crit) {
  const baseReach = crit ? 148 : 102;
  const sc = crit ? 1.0 : 0.80;
  const bankLife = crit ? 0.810 : 0.545; // 左右で寿命を揃え、通常18f / 会心30f で同時に美しく収束

  return [
    // 左側バンク (dir = -1): 地平線を低く遠くまで一気に駆け抜け、外縁と中腹で大きく後方へめくれ上がる 6 ローブ連続雲
    {
      dir: -1,
      xStart: -14,
      reach: -baseReach * 1.07,
      shear: 0.45,
      life: bankLife,
      delay: 0.004,
      alphaPeak: crit ? 0.84 : 0.78,
      ph: Rg.range(0, TAU),
      lobes: [
        // 下段接地スカート列 (liftY = 0! oy + ry > +4 なので常に y=0 地平線へべったり接地したまま進む)
        { tx: 0.24, oy: -1.8 * sc, liftY:   0.0,       rx0: 10.5 * sc, rx1: 22.0 * sc, ry0: 4.8 * sc, ry1:  9.5 * sc, ph1: 0.4, ph2: 1.9, cOx:  0.18, cOy: -0.35, cDelay: 0.24 },
        { tx: 0.52, oy: -2.2 * sc, liftY:   0.0,       rx0: 12.5 * sc, rx1: 27.5 * sc, ry0: 5.5 * sc, ry1: 11.2 * sc, ph1: 2.1, ph2: 4.3, cOx:  0.12, cOy: -0.38, cDelay: 0.26 },
        { tx: 0.80, oy: -2.5 * sc, liftY:   0.0,       rx0: 13.0 * sc, rx1: 28.5 * sc, ry0: 5.8 * sc, ry1: 12.0 * sc, ph1: 3.8, ph2: 0.7, cOx: -0.22, cOy: -0.36, cDelay: 0.30 },
        { tx: 1.04, oy: -2.0 * sc, liftY:  -1.2 * sc,  rx0: 10.0 * sc, rx1: 22.5 * sc, ry0: 5.0 * sc, ry1: 10.5 * sc, ph1: 5.1, ph2: 2.8, cOx: -0.30, cOy: -0.30, cDelay: 0.34 },
        // 上段カール波頭列 (下段スカートのすぐ背中に重なり、千切れず一体のうねる雲頭を作る)
        { tx: 0.64, oy: -6.8 * sc, liftY:  -8.5 * sc,  rx0: 10.2 * sc, rx1: 22.0 * sc, ry0: 6.2 * sc, ry1: 13.4 * sc, ph1: 1.2, ph2: 3.5, cOx: -0.26, cOy:  0.34, cDelay: 0.28 },
        { tx: 0.96, oy: -8.2 * sc, liftY: -12.5 * sc,  rx0:  9.2 * sc, rx1: 20.0 * sc, ry0: 6.5 * sc, ry1: 14.2 * sc, ph1: 4.5, ph2: 1.4, cOx: -0.34, cOy:  0.30, cDelay: 0.36 },
      ],
    },
    // 右側バンク (dir = +1): 横リーチはやや引き締まり (0.86x)、代わりに二段の盛り上がる暁プルームが高く巻き上がる 7 ローブ連続雲
    {
      dir: 1,
      xStart: 13,
      reach: baseReach * 0.86,
      shear: 0.31,
      life: bankLife,
      delay: 0.004,
      alphaPeak: crit ? 0.84 : 0.78,
      ph: Rg.range(0, TAU) + 2.3,
      lobes: [
        // 下段接地スカート列 (liftY = 0! 内側から外端まで隙間なく床 y=0 を這う)
        { tx: 0.22, oy: -2.0 * sc, liftY:   0.0,       rx0: 10.0 * sc, rx1: 21.0 * sc, ry0: 5.0 * sc, ry1: 10.0 * sc, ph1: 1.7, ph2: 5.0, cOx:  0.16, cOy: -0.36, cDelay: 0.22 },
        { tx: 0.48, oy: -2.4 * sc, liftY:   0.0,       rx0: 12.0 * sc, rx1: 26.0 * sc, ry0: 5.8 * sc, ry1: 11.8 * sc, ph1: 3.3, ph2: 1.1, cOx:  0.10, cOy: -0.38, cDelay: 0.26 },
        { tx: 0.76, oy: -2.6 * sc, liftY:   0.0,       rx0: 12.6 * sc, rx1: 27.0 * sc, ry0: 6.0 * sc, ry1: 12.4 * sc, ph1: 5.4, ph2: 2.6, cOx: -0.20, cOy: -0.36, cDelay: 0.30 },
        { tx: 1.02, oy: -2.2 * sc, liftY:  -1.0 * sc,  rx0:  9.8 * sc, rx1: 21.5 * sc, ry0: 5.2 * sc, ry1: 10.8 * sc, ph1: 0.8, ph2: 4.1, cOx: -0.28, cOy: -0.30, cDelay: 0.34 },
        // 上段二段カール波頭列 (左より約 22% 高く盛り上がる非対称の暁雲クレスト)
        { tx: 0.44, oy: -7.2 * sc, liftY: -10.0 * sc,  rx0:  9.5 * sc, rx1: 20.5 * sc, ry0: 6.5 * sc, ry1: 14.2 * sc, ph1: 2.6, ph2: 0.5, cOx: -0.22, cOy:  0.34, cDelay: 0.26 },
        { tx: 0.74, oy: -9.0 * sc, liftY: -14.5 * sc,  rx0: 10.4 * sc, rx1: 22.5 * sc, ry0: 7.2 * sc, ry1: 15.8 * sc, ph1: 4.2, ph2: 3.1, cOx: -0.30, cOy:  0.32, cDelay: 0.32 },
        { tx: 1.00, oy: -7.5 * sc, liftY: -11.5 * sc,  rx0:  8.5 * sc, rx1: 18.2 * sc, ry0: 6.0 * sc, ry1: 13.0 * sc, ph1: 5.9, ph2: 1.8, cOx: -0.36, cOy:  0.28, cDelay: 0.36 },
      ],
    },
  ];
}

function drawDawnCloudBanks(p, banks, tRel) {
  if (tRel <= 0) return;
  for (const bk of banks) {
    const age = tRel - bk.delay;
    if (age <= 0 || age >= bk.life) continue;
    const u = age / bk.life;
    const tr = ease.outCubic(u);
    const sw = ease.outQuad(clamp(u / 0.44));
    const envA = bk.alphaPeak * clamp(u / 0.08) * Math.pow(1 - smooth(0.28, 0.98, u), 0.96);
    if (envA <= 0.04) continue;

    const cur = bk.lobes.map((L) => {
      const lx = bk.xStart * (0.45 + 0.55 * L.tx) + bk.reach * tr * L.tx;
      const ly = L.oy + L.liftY * tr;
      const rx = L.rx0 + (L.rx1 - L.rx0) * sw;
      const ry = L.ry0 + (L.ry1 - L.ry0) * sw;
      const cu = clamp((u - L.cDelay) / (1 - L.cDelay));
      const crx = cu > 0 ? rx * 0.72 * ease.inQuad(cu) : 0;
      const cry = cu > 0 ? ry * 0.72 * ease.inQuad(cu) : 0;
      const cx = lx + bk.dir * L.cOx * rx;
      const cy = ly + L.cOy * ry;
      return { lx, ly, rx, ry, ph1: L.ph1, ph2: L.ph2, crx, cry, cx, cy, isSkirt: L.liftY > -2 };
    });

    let x0 = 1e9, x1 = -1e9, y0 = 1e9;
    for (const c of cur) {
      x0 = Math.min(x0, c.lx - c.rx * 1.45 - 3);
      x1 = Math.max(x1, c.lx + c.rx * 1.45 + 3);
      y0 = Math.min(y0, c.ly - c.ry * 1.45 - 2);
    }
    x0 = Math.max(-226, x0);
    x1 = Math.min(226, x1);
    y0 = Math.max(-188, y0);

    const erode = smooth(0.32, 0.96, u);
    const phShift = bk.ph + tr * 1.85;

    p.shade(x0, y0, x1, 2.5, (x, y, out) => {
      if (y > 2.2) return;
      // 床面 y=0..+2.2 でピタリと接地カットし、y <= 0 のスカート底面は濃密に保つ
      const groundClip = y > 0.3 ? clamp(1 - (y - 0.3) / 1.9) : 1;
      const xs = x + bk.dir * Math.max(0, -y) * bk.shear * (0.40 + 0.60 * tr);

      let field = -1;
      let litScore = 0;
      for (let i = 0; i < cur.length; i++) {
        const c = cur[i];
        const nx = (xs - c.lx) / c.rx;
        const ny = (y - c.ly) / c.ry;
        const d0 = Math.hypot(nx, ny);
        if (d0 > 1.45) continue;
        const ang = Math.atan2(ny, nx);
        const scallop = 1 + 0.22 * Math.sin(3 * ang + c.ph1) + 0.15 * Math.sin(5 * ang + c.ph2) + 0.10 * Math.sin(9 * ang - c.ph1 * 0.68);
        const v = 1 - d0 / scallop;
        if (v > field) {
          field = v;
          litScore = -ny * 0.62 + (nx * -bk.dir) * 0.40 + (c.isSkirt ? -0.14 : 0.12);
        }
      }
      if (field <= 0) return;

      // 床際 y > -3.5 の接地スカート底面はカール引き算で穴を空けず、常に地面と密着させる!
      let carved = 0;
      if (y < -3.2) {
        const carveMask = clamp((-3.2 - y) / 5.0);
        for (let i = 0; i < cur.length; i++) {
          const c = cur[i];
          if (c.crx <= 0.15) continue;
          const cd = Math.hypot((xs - c.cx) / c.crx, (y - c.cy) / c.cry);
          if (cd < 1.0) carved = Math.max(carved, (1 - cd) * 1.12 * carveMask);
        }
      }

      const tb = dawnTurb(x, y, phShift);
      const density = (field - carved * 0.70 - erode * (0.48 - tb * 0.58)) * groundClip;
      if (density <= 0.025) return;

      const a = clamp(envA * smooth(0.0, 0.46, density) * (0.70 + 0.34 * tb), 0, 0.84);
      if (a <= 0.05) return;

      // 上面・太陽側は朝光〜夜明け金 (D4/D3)、腹は暁琥珀 (D2)、接地スカート底面は空青〜深夜藍 (D1/D0)
      if (u < 0.22 && litScore > 0.38 && density > 0.26) out.c = D5;
      else if (litScore > 0.20) out.c = D4;
      else if (litScore > -0.04) out.c = D3;
      else if (y > -2.4 && litScore < -0.18) out.c = D0;
      else if (y > -4.5 || litScore < -0.20) out.c = D1;
      else out.c = D2;
      out.a = a;
    });
  }
}

function drawFloorCracks(p, cracks, t, t0, dur) {
  const u = (t - t0) / dur;
  if (u < 0 || u >= 0.92) return;
  const grow = ease.outCubic(clamp(u / 0.16));
  const heat = clamp(1 - u / 0.48);
  const df = clamp((u - 0.44) / 0.48);
  for (let ci = 0; ci < cracks.length; ci++) {
    const c = cracks[ci], G = c.len * grow;
    for (const path of [c.pts, ...c.kids]) {
      for (let i = 1; i < path.length; i++) {
        const [x0, y0, d0] = path[i - 1], [x1, y1, d1] = path[i];
        if (d0 >= G) break;
        const frac = d1 > G ? (G - d0) / (d1 - d0) : 1;
        const ex = x0 + (x1 - x0) * frac, ey = y0 + (y1 - y0) * frac;
        if (df > 0) {
          const steps = Math.max(1, Math.ceil(Math.hypot(ex - x0, ey - y0) * 1.1));
          for (let s = 0; s <= steps; s++) {
            const k = s / steps, x = x0 + (ex - x0) * k, y = y0 + (ey - y0) * k;
            const d = d0 + (d1 - d0) * frac * k;
            const keep = 0.28 + 0.72 * clamp(1 - d / Math.max(6, c.len));
            if (rand(Math.round(x * 3) + ci * 19, Math.round(y * 3) + i * 11, 29) < Math.pow(df, 0.80) / keep) continue;
            p.dot(x, y, df < 0.45 ? D2 : D1, Math.max(0.36, 1 - df * 0.62));
          }
        } else {
          const col = heat > 0.62 ? D5 : heat > 0.34 ? D3 : heat > 0.12 ? D2 : SOOT;
          p.line(x0, y0, ex, ey, col, 1);
          p.line(x0, y0 + 1, ex, ey + 1, D0, 0.75);
        }
      }
    }
  }
}

export function create(o) {
  fit(o.palette, 8);
  const Rg = new Rng(o.seed), crit = !!o.crit;
  const cracks = makeCracks(Rg, crit ? 9 : 7, { len: [36, crit ? 112 : 82], dive: 0.44, maxY: 26, forks: 0.55, x0: [4, 14] });
  const dawnClouds = makeDawnCloudBanks(Rg, crit);

  const REL1 = crit ? 0.480 : 0.230;
  const REL1_END = REL1 + 0.040;
  const REL2 = crit ? 0.646 : -1;
  // 通常 f17 (0.708s, 18f) / 会心 f29 (1.208s, 30f) で左右同時に美しく収束させ、端数ゴミフレームをゼロにする
  const MAX_T = crit ? 1.245 : 0.745;

  const sparks = [];
  let t = 0, burst1 = false, burst2 = false;

  const addSparks = (n, xSpan, sp0, sp1, a0, a1, life0, life1) => {
    for (let i = 0; i < n; i++) {
      const a = a0 + Rg.range(0, a1 - a0), sp = Rg.range(sp0, sp1);
      const life = Rg.range(life0, life1);
      sparks.push({
        x: Rg.range(-xSpan, xSpan),
        y: -3,
        vx: Math.cos(a) * sp,
        vy: Math.sin(a) * sp,
        life,
        max: life,
        mote: i % 3 === 0,
      });
    }
  };

  return {
    update(dt) {
      t += dt;
      if (!burst1 && t >= REL1) {
        burst1 = true;
        addSparks(crit ? 22 : 14, 14, 175, crit ? 420 : 320, -Math.PI + 0.12, -0.12, crit ? 0.22 : 0.16, crit ? 0.52 : 0.38);
      }
      if (crit && !burst2 && t >= REL2) {
        burst2 = true;
        for (let i = 0; i < 12; i++) {
          const s = i % 2 ? 1 : -1;
          const a = (s > 0 ? 0 : Math.PI) + Rg.range(-0.34, 0.02), sp = Rg.range(210, 390);
          const life = Rg.range(0.18, 0.42);
          sparks.push({ x: s * 22, y: -2, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, life, max: life, mote: false });
        }
      }
      for (let i = sparks.length - 1; i >= 0; i--) {
        const q = sparks[i];
        q.life -= dt;
        if (q.life <= 0) { sparks.splice(i, 1); continue; }
        if (q.mote) {
          q.vx -= q.vx * 4.8 * dt;
          q.vy -= q.vy * 4.8 * dt;
        } else {
          q.vy += 380 * dt;
          q.vx -= q.vx * 2.4 * dt;
          q.vy -= q.vy * 2.4 * dt;
        }
        q.x = clamp(q.x + q.vx * dt, -226, 226);
        q.y = clamp(q.y + q.vy * dt, -188, 22);
        if (q.y > 0 && q.vy > 0 && !q.mote) { q.y = 0; q.vy *= -0.35; q.vx *= 0.72; }
      }
    },
    draw(p) {
      if (t <= 0.01 || t > MAX_T) return;

      // ---- 段 1: 西門大盾紋章が息を吸い込み地平線へ踏み込み圧縮 (cy が動的に沈みロックオン!) ----
      if (t < REL1) {
        const u = clamp((t - 0.025) / (REL1 - 0.025));
        const cy = crit
          ? (u < 0.36 ? -59 - 5 * Math.sin((u / 0.36) * (Math.PI * 0.5)) : -64 + 15 * ease.inQuad((u - 0.36) / 0.64))
          : (-60 + 7 * ease.inQuad(u));
        const S = (crit ? 58 : 46) * (crit ? (1.08 - 0.28 * ease.inQuad(u)) : (1.05 - 0.20 * ease.inQuad(u)));
        drawShieldBastion(p, cy, S, u, crit);

        const hw = (crit ? 196 : 124) * (0.34 + 0.66 * ease.outCubic(u));
        p.line(-hw, 0, hw, 0, u > 0.60 ? D5 : u > 0.28 ? D3 : D2, 0.95);
        p.line(-hw * 0.76, -1, hw * 0.76, -1, u > 0.68 ? D4 : D1, 0.80);
        p.line(-hw * 0.82, 1, hw * 0.82, 1, u > 0.70 ? D3 : D0, 0.75);
        if (u > 0.32) {
          const gk = (u - 0.32) / 0.68;
          p.glowLine(-hw * 0.78, 0, hw * 0.78, 0, crit ? 6.5 : 5.0, u > 0.70 ? D4 : D3, (crit ? 0.32 : 0.24) * gk);
        }

        if (u > (crit ? 0.32 : 0.38)) {
          const k = (u - (crit ? 0.32 : 0.38)) / (crit ? 0.68 : 0.62);
          drawHorizonSpindleStar(p, 0, -2, (crit ? 28 : 17) * k, (crit ? 11 : 7) * k, 0.94 * k);
        }
        return;
      }

      const tRel = t - REL1;

      // ---- 地割れ＆地平線衝撃オーバル帯 (後半は白線ワイヤーで残らず黄金->空青へ冷めながら点間引きでほどける) ----
      drawFloorCracks(p, cracks, t, REL1, crit ? 0.77 : 0.51);
      const rk = tRel / (crit ? 0.58 : 0.42);
      if (rk < 1) {
        const r = 18 + (crit ? 178 : 132) * ease.outCubic(rk);
        const bCols = rk < 0.32 ? [D1, D2, D4, D5] : rk < 0.62 ? [D0, D1, D2, D3] : [D0, D0, D1, D2];
        const dfB = clamp((rk - 0.45) / 0.55);
        band(
          p, 0, 0, r, 0.17,
          Math.max(1, (crit ? 6.2 : 4.8) * (1 - rk)),
          rk < 0.55 ? 1 : (1 - rk) / 0.45,
          bCols,
          (a) => dfB <= 0 || rand(Math.round(a * 40) + 13, Math.round(rk * 24) + 7, 31) >= Math.pow(dfB, 0.82),
          rk < 0.16
        );
      }

      // ---- 解放 1: 昇る朝日の 6 階調ドーム壁 ----
      const u1 = clamp(tRel / (crit ? 0.68 : 0.46));
      if (u1 < 1) {
        const thick = t < REL1_END;
        const R = (crit ? 84 : 60) + (crit ? 92 : 74) * ease.outCubic(u1);
        const th = thick ? (crit ? 46 : 32) : Math.max(1.2, (crit ? 6.8 : 5.4) * Math.pow(1 - u1, 1.35) + 0.6);
        drawSunriseDomeWall(p, R, th, 0.84, t, thick, 1 - u1 * 0.32, u1);

        if (thick) {
          const bw = crit ? 210 : 146;
          p.shade(-bw, -5, bw, 3, (x, y, out) => {
            const ux = Math.abs(x) / bw;
            const uy = Math.abs(y + 1) / (crit ? 4.2 : 3.2) * (0.38 + 0.92 * ux);
            if (ux + uy > 1.05) return;
            out.c = ux < 0.48 && uy < 0.46 ? D5 : ux < 0.74 ? D4 : ux < 0.90 ? D3 : D2;
            out.a = ux < 0.80 ? 1 : 1 - (ux - 0.80) / 0.25;
          });
          p.glowLine(-bw * 0.85, -1, bw * 0.85, -1, crit ? 8.5 : 6.5, D4, crit ? 0.42 : 0.34);
        }
      }

      // ---- 太陽核ハーフアーチ (r0=2.5 の光条根元を生きた太陽コロナで満たし、分度器状の空き穴を完全解消!) ----
      drawSolarHeartArch(p, tRel, crit);

      // ---- 暁の放射光条サンバースト (通常 11 本 / 会心 15 本) ----
      const rf = clamp(tRel / (crit ? 0.66 : 0.45));
      if (rf < 1) {
        const N = crit ? 15 : 11;
        const grow = 0.84 + 0.16 * ease.outCubic(clamp(rf / 0.14));
        for (let i = 0; i < N; i++) {
          const a = -Math.PI + 0.11 + (i / (N - 1)) * (Math.PI - 0.22);
          const long = i % 2 === 0;
          const baseL = (crit ? (long ? 178 : 114) : (long ? 138 : 88)) * grow;
          const w0 = (crit ? (long ? 7.8 : 4.6) : (long ? 5.8 : 3.4)) * Math.pow(1 - rf, 0.84);
          dawnRay(p, a, baseL, w0, 1 - rf * 0.36, rf, i + 1);
        }
      }

      // ---- 会心のみ・解放 2 (f16): 内側から追いかける第二水平暁コロナ波 ----
      if (crit && t >= REL2) {
        const u2 = clamp((t - REL2) / 0.59);
        if (u2 < 1) {
          const thick2 = t < REL2 + 0.036;
          const R2 = 50 + 96 * ease.outCubic(u2);
          const th2 = thick2 ? 14 : Math.max(1.0, 3.6 * Math.pow(1 - u2, 1.35) + 0.5);
          drawSunriseDomeWall(p, R2, th2, 0.54, t, thick2, 0.92 * (1 - u2 * 0.38), u2);
          if (thick2) {
            p.line(-168, -1, 168, -1, D5, 0.95);
            p.line(-152, -2, 152, -2, D4, 0.88);
            p.glowLine(-140, -1, 140, -1, 5.5, D3, 0.30);
          }
        }
      }

      // ---- 地平線 y=0 に完全接地して左右非対称にうねり広がる 4×4 Bayer 網点・暁の砂塵雲バンク ----
      drawDawnCloudBanks(p, dawnClouds, tRel);

      // ---- Climax 直後の水平スピンドル閃光 ----
      if (tRel < 0.075) {
        const fk = 1 - tRel / 0.075;
        drawHorizonSpindleStar(p, 0, -3, (crit ? 34 : 22) * fk, (crit ? 13 : 9) * fk, 0.95 * fk);
      }

      // ---- 丸ボケなしシャープ線状スパーク＆暁グレイン ----
      for (const q of sparks) {
        const k = q.life / q.max;
        if (q.mote) {
          const col = k > 0.55 ? D5 : k > 0.28 ? D4 : D3;
          p.dot(q.x, q.y, col, Math.max(0.4, k));
          if (k > 0.45) {
            p.dot(q.x - 1, q.y, D3, k * 0.75);
            p.dot(q.x + 1, q.y, D3, k * 0.75);
          }
        } else {
          const sp = Math.hypot(q.vx, q.vy) || 1, ux = q.vx / sp, uy = q.vy / sp;
          const len = Math.min(8.5, 1.4 + sp * 0.020) * (0.4 + 0.6 * k);
          p.line(q.x - ux * len, q.y - uy * len, q.x - ux * len * 0.4, q.y - uy * len * 0.4, k > 0.5 ? D3 : D2, Math.max(0.4, k * 0.85));
          p.line(q.x - ux * len * 0.4, q.y - uy * len * 0.4, q.x, q.y, k > 0.55 ? D5 : D4, Math.max(0.45, k));
        }
      }
    },
  };
}
