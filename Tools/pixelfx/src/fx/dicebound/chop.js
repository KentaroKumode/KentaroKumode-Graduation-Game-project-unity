// DICE BOUND 用 (2026-11-14): 斧の、 縦の振り下ろし (刃の軌跡だけ)。 着いた所の絵は、 impacts/heavy-landing (通常) / impacts/ground-slam (会心) を重ねる (weapons.js)。
// (作者: 斧は横から殴ってはいけない ── 縦に振り下ろす。 最初に使った melee/heavy-cleave は、 横から見た剣士が前へ振り下ろす絵で、 正面から見ると右から殴って見えた)
// 原点 = 刃が着く所 (敵の足もと)。 真上から、 ほぼまっすぐ (わずかに反って) 落ちる。 太いのは頭 (下) のすぐ後ろ。 _scaled.js で大きくして使う。
// 作り: melee/_lib の swing と smear (sword-slash と同じ斬撃の部品)。 塗りは slash() の式に、 流れの筋を少し足した物 (dicebound/blade-slash と同じ)。
// The crescent recipe (the edge whips out, holds, the tail follows, thinning and cooling down the ramp; shavings and sparks) is adapted from Sprite Fusion's
// open-source slash (https://www.spritefusion.com/pixel-art-vfx/slash), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, P, Rng, fit, hex, clamp, smooth, ease, noise2 } from "../../core/index.js";
import { through, smear, trace, glowAlong, slashEnd, shavings, onSwing } from "../melee/_lib.js";

const STEEL_SHADOW = hex("#080a12"); // lum ~0.035 -> steel step 0 (#020308)
const STEEL_DARK   = hex("#303c58"); // lum ~0.23  -> steel step 1 (#3c4a6a)
const STEEL_MID    = hex("#5c82b8"); // lum ~0.48  -> steel step 2 (#5a8ac0)
const STEEL_ICE    = hex("#bfd4f0"); // lum ~0.81  -> steel step 3 (#b8d0ec)
const STEEL_WHITE  = hex("#ffffff"); // lum 1.0    -> steel step 4 (#ffffff)

export const meta = {
  name: "Axe chop (DICE BOUND)",
  desc: "An axe comes straight down from overhead: a thick crescent drops to the mark, white at its edge, cooling as it trails off, throwing sparks where it lands.",
  tags: ["dicebound", "player", "melee", "axe", "one-shot"],
  size: [120, 150],
  origin: [60, 130],
  duration: 0.8,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#1d1620", "#3a3440", "#5c5664", "#8a8494", "#b8b2c0", "#e4e0ea", "#ffffff"],
    sparks: ["#ffffff", "#e4e0ea", "#b8b2c0", "#8a8494"],
    heavy: false,   // 会心: 太く・長く残る・残像が 1 本付く
    bloom: null,    // 斬った跡と刃のまわりのブルームの強さ (既定: 通常 1.1・会心 1.9)
    flow: 2.4,      // 何倍に広げて使うか (筋の細かさを、 広げた後の画面のドットに合わせる)
    smear: false,
    keepParticles: false, // 刃の軌跡だけ高速化し、火花・削り屑・着弾光は元のまま据え置く (axe-normal 用)
    seed: 4,
  },
};

function chopSlash(p, s, t, FLOW, BLOOM = 1) {
  const u = t - s.t0;
  if (u < 0) return;
  const R = s.ramp, n = R.length, life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(u / s.sweep)), tail = smooth(s.sweep + s.hold, life, u), age = clamp(u / life);
  const U = s.span * head, T = s.span * tail, W = s.W * (1 - tail * 0.55);
  if (tail < 1 && U - T > 0.01) {
    smear(p, s, T, U, W, (uu, r, out) => {
      const v = (uu - T) / (U - T), w = W * Math.pow(Math.sin(Math.PI * Math.pow(v, 2.2)), 0.6);   // 頭のすぐ後ろが一番太い
      if (w < 0.35) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > 1) return;
      const strand = noise2(uu * s.R * 0.04 * FLOW - age * 10, r * 0.5 * FLOW, 31);   // 流れに沿った筋を少し
      const ci = q < 0.22 && age < 0.5 ? 0 : Math.round(q * (n - 1) * 0.75 + age * 2.4 - v * 0.8 + 0.4 + (strand > 0.45 ? -1 : strand < -0.55 ? 0.9 : 0));
      out.c = R[n - 1 - clamp(ci, 0, n - 1)];
      out.a = Math.min(1, v / 0.4);
      // 縁の発光 (2026-11-14 作者: 剣のように発光を足す): 外の縁の細い帯に、 光を乗せる
      // 縁は強く光らせる: 外の縁 1.8 (元の座標) の帯は、 色も白に寄せ、 光を強く乗せる。 その内側 2 つぶんにも、 弱い光
      const dr = s.R - r;
      if (dr < 1.8 && age < 0.8) { if (dr < 0.9) out.c = R[n - 1]; out.l = R[n - 1]; out.k = 1.3 * (1 - age * 0.8); }
      else if (dr < 4 && age < 0.6) { out.l = R[n - 2]; out.k = 0.5 * (1 - age); }
    });
    glowAlong(p, s, s.R - W * 0.4, T, U, 7 + W, R[n - 3], (uu) => 0.42 * (1 - age) * ((uu - T) / (U - T)), 0, 0.3);
    glowAlong(p, s, s.R - 0.5, T, U, 6, R[n - 1], (uu) => 0.6 * (1 - age) * Math.min(1, ((uu - T) / (U - T)) * 2), 0, 0.2);   // 縁に沿った、 白い光
    glowAlong(p, s, s.R - W * 0.3, T, U, 10 + 8 * BLOOM, R[n - 3], (uu) => 0.3 * BLOOM * (1 - age * 0.6), 0, 0.35);   // 刃のまわりのブルーム
  }
  const th = 0.85 * (1 - clamp((u - s.sweep - s.hold) / (s.trail + 0.45)));
  // 縁の残像 (通った跡の線): 点線ではなく明るい線で残し、 光らせる
  if (tail > 0.02 && th > 0) { trace(p, s, s.R - 0.5, 0, T, R[n - 2], (uu) => Math.min(1, th * 1.4) * (0.5 + 0.5 * uu / s.span), 0, 0.3); trace(p, s, s.R - 1.4, 0, T, R[n - 4], (uu) => th * (0.4 + 0.6 * uu / s.span), 0, 0.3); glowAlong(p, s, s.R - 0.5, 0, T, 5 + 4 * BLOOM, R[n - 2], (uu) => Math.min(1, 0.6 * BLOOM) * th * (0.5 + 0.5 * uu / s.span), 0, 0.2); glowAlong(p, s, s.R - 0.5, 0, T, 9 + 9 * BLOOM, R[n - 3], (uu) => 0.3 * BLOOM * th * (0.5 + 0.5 * uu / s.span), 0, 0.35); }   // 斬った跡のブルーム: 細く明るい芯と、 広く淡いにじみ
}

// 振り下ろし専用シェーダ (smear: true): 高所右上 (y=0) から進入し、下端斧頭 (FEET) に向かって太く鋭く加速する非対称軌跡
function drawOverheadChop(p, t, flow, big) {
  // speed=0.65 @ 24fps → 1 コマ = 0.02708s:
  //   f0..f1 (t<0.045): 頭上振りかぶり予備閃光 & 鋼弧進入準備
  //   f2 (0.045..0.072): 急降下進入
  //   f3 (0.072..0.100): [CLIMAX] 画面最上端から FEET まで一気に断ち切る最大重量の振り下ろし
  //   f4..f9 (0.100..0.240): 落下・収縮余韻 (LANDING が f3..f17 を担い 18f 収束)
  const yTop = -86;
  const yBot = 1.6;
  const ySpan = yBot - yTop;

  // s(0..1) における外縁 (右/下進行側) の X 座標:
  // 高所右上 (lx=+6.5, sx≈275) から豆腐の胴の中央〜右を通り、まっすぐ力強く FEET (lx=-7.2, sx≈242) へ叩き込む
  const leadX = (s) => -7.2 + 13.7 * (1 - s) + 6.2 * Math.sin(Math.PI * s) * (1 - 0.35 * s);

  if (t < 0.045) {
    // f0..f1: 高所右上 (lx=+6.5, y=-72) に振りかぶった重斧の鋼閃光＋落下予兆ライン
    const wu = clamp(t / 0.045);
    const gx = 6.0, gy = -72.0;
    const rx = 4.5 + 8.5 * wu, ry = 5.5 + 10.5 * wu;
    p.shade(gx - rx - 1, gy - ry - 1, gx + rx + 1, gy + ry + 1, (x, y, out) => {
      const dx = Math.abs(x - gx), dy = Math.abs(y - gy);
      const ch = dy / ((1.0 + 0.7 * wu) * Math.pow(clamp(1 - dx / rx), 1.7) + 0.01);
      const cv = dx / ((1.1 + 0.7 * wu) * Math.pow(clamp(1 - dy / ry), 1.7) + 0.01);
      const d = Math.min(ch, cv);
      if (d >= 1.0) return;
      out.c = d < 0.48 ? STEEL_WHITE : d < 0.80 ? STEEL_ICE : STEEL_MID;
      out.a = d < 0.80 ? 0.96 : 0.72;
    });
    if (wu > 0.35) {
      const dropY = gy + 30 * ((wu - 0.35) / 0.65);
      p.line(gx, gy - 10, gx - 2, dropY, STEEL_WHITE, 0.92);
      p.line(gx + 1, gy - 10, gx - 1, dropY * 0.9, STEEL_ICE, 0.72);
    }
    return;
  }

  let sTail = 0, sHead = 1, wMax = big ? 26 : 20.5, wakeW = big ? 7.5 : 5.8;
  let ageFade = 0, isEntry = false, isClimax = false, isTail = false;

  if (t < 0.072) {
    // f2: 上空進入 (y=0 〜 豆腐上部へ急降下中)
    isEntry = true;
    sTail = 0.0;
    sHead = 0.58;
    wMax = big ? 15.0 : 12.5;
    wakeW = big ? 4.8 : 4.0;
  } else if (t < 0.100) {
    // f3 [CLIMAX]: 画面最上端から FEET まで一気に断ち切る最大重量の振り下ろし
    isClimax = true;
    sTail = 0.0;
    sHead = 1.0;
    wMax = big ? 27.0 : 21.5;
    wakeW = big ? 8.8 : 6.8;
  } else if (t < 0.240) {
    // f4..f8: 上端から床へ向かって真っ直ぐ落下・収縮していく余韻
    isTail = true;
    const u = clamp((t - 0.100) / 0.140);
    sTail = 0.34 + 0.58 * Math.pow(u, 0.85);
    sHead = 1.0;
    wMax = (big ? 11.0 : 8.5) * (1 - 0.64 * u);
    wakeW = (big ? 5.2 : 4.2) * (1 - 0.68 * u);
    ageFade = u;
  } else {
    return;
  }

  const xMin = -36, xMax = 24;
  const yDraw0 = yTop + sTail * ySpan - 1;
  const yDraw1 = Math.min(yBot, yTop + sHead * ySpan + 1);
  if (yDraw1 <= yDraw0) return;

  p.shade(xMin, yDraw0, xMax, yDraw1, (x, y, out) => {
    const s = (y - yTop) / ySpan;
    if (s < sTail || s > sHead) return;
    const v = (s - sTail) / Math.max(0.001, sHead - sTail);

    const lx = leadX(s);
    const dx = lx - x; // 外縁から左 (内側/後ろ側) への距離

    // 非対称の楔形プロファイル: 上端は細く、下端斧頭に向かって単調に太く重い
    // (下端で左へ尖りすぎないよう、v > 0.88 で内縁を丸く下へ回し込みつつ床にドンと叩き込む)
    let w;
    if (isEntry) {
      const headCurve = v > 0.86 ? Math.sqrt(clamp(1 - Math.pow((v - 0.86) / 0.14, 2))) : 1;
      w = wMax * (0.11 + 0.89 * Math.pow(v, 1.25)) * headCurve;
    } else if (isClimax) {
      const flare = v > 0.70 ? 1 + 0.18 * Math.sin(clamp((v - 0.70) / 0.30) * Math.PI * 0.72) : 1;
      const footRound = v > 0.92 ? 1 - 0.14 * Math.pow((v - 0.92) / 0.08, 1.5) : 1;
      w = wMax * (0.06 + 0.94 * Math.pow(v, 1.24)) * flare * footRound;
    } else {
      const tailPinch = v < 0.22 ? v / 0.22 : 1;
      w = wMax * (0.16 + 0.84 * Math.pow(v, 0.90)) * tailPinch;
    }

    if (w < 0.4) return;
    if (dx < 0) return;

    const totalW = w + wakeW * (0.25 + 0.75 * v);
    if (dx > totalW) return;

    // 曲線に沿った縦のスピードライン (流れの筋): s 低周波・q 高周波で長い縦筋
    const q = dx / w;
    const strandA = noise2(s * 9.0 * (flow / 2.4) - ageFade * 3.5, q * 12.0, 31);
    const strandB = noise2(s * 16.0 * (flow / 2.4), q * 20.0 + 4.1, 73);

    if (q <= 1.0) {
      const headBoost = isClimax ? Math.pow(v, 2.0) : isEntry ? Math.pow(v, 2.4) * 0.85 : Math.pow(v, 1.5) * 0.5;
      const edgePx = dx;
      const bevelW = (isClimax ? 2.1 + 3.8 * Math.pow(v, 1.75) : isEntry ? 1.25 + 1.9 * Math.pow(v, 1.8) : 1.0 + 1.0 * v);
      const hotCoreW = (isClimax ? 0.95 + 2.1 * Math.pow(v, 2.0) : isEntry ? 0.60 + 1.15 * Math.pow(v, 2.2) : 0.52 * (1 - ageFade * 0.6));

      // 下端の地面叩きつけ刃先ゾーン (isClimax で v > 0.85 の刃面を白く強調)
      const bitFloorZone = isClimax && v > 0.85 && q < 0.78 - (1 - v) * 2.0;
      const bitEntryTip = isEntry && v > 0.82 && q < 0.72;

      if (edgePx < hotCoreW || bitFloorZone || bitEntryTip) {
        out.c = STEEL_WHITE;
        out.a = isTail ? clamp(1 - ageFade * 0.45) : 1;
      } else if (edgePx < bevelW || (v > 0.66 && q < 0.54 && strandA > -0.18)) {
        out.c = isTail && ageFade > 0.55 ? STEEL_MID : STEEL_ICE;
        out.a = isTail ? clamp(0.95 - ageFade * 0.50) : 1;
      } else if (q < 0.70) {
        if (strandA > 0.34 && v > 0.30) out.c = STEEL_ICE;
        else if (strandB < -0.32) out.c = STEEL_DARK;
        else out.c = STEEL_MID;
        out.a = isTail ? clamp((0.88 - ageFade * 0.55) * (1 - q * 0.35)) : (q > 0.54 ? 0.94 : 1);
      } else {
        const streak = strandA > 0.14 || strandB > 0.28;
        out.c = streak ? STEEL_MID : (q > 0.87 ? STEEL_SHADOW : STEEL_DARK);
        const edgeAlpha = clamp(1 - (q - 0.70) / 0.32);
        out.a = clamp((0.30 + 0.66 * edgeAlpha + headBoost * 0.24) * (isTail ? 1 - ageFade * 0.65 : 1), 0.08, 0.96);
      }

      if (isTail && v < 0.45) {
        out.a *= clamp(v / 0.45 + 0.15);
      }
    } else {
      // 4x4 Bayer 風切り余韻ウェイク (内側・上側への縦シアー筋)
      const wq = (dx - w) / Math.max(0.5, wakeW * (0.25 + 0.75 * v));
      if (wq >= 1) return;
      if (strandA < -0.10 && strandB < 0.15) return;
      out.c = wq < 0.42 && strandA > 0.25 ? STEEL_MID : STEEL_DARK;
      const wa = (1 - wq) * (0.60 - 0.34 * (1 - v)) * (isTail ? 1 - ageFade * 0.72 : 1);
      if (wa <= 0.06) return;
      out.a = wa;
    }
  });

  // 着弾 1 コマ (f1): 丸い p.glow を一切使わず、床面 (y=0) を横に裂く鋭い鋼の刃先着弾閃光のみを置く
  if (isClimax) {
    p.shade(-26, -1.6, 8, 1.4, (x, y, out) => {
      const cx = -9.0;
      const nx = Math.abs(x - cx) / 16.5;
      if (nx >= 1) return;
      const wy = 1.35 * Math.pow(1 - nx, 1.35);
      const ny = Math.abs(y) / Math.max(0.25, wy);
      if (ny >= 1) return;
      out.c = ny < 0.55 && nx < 0.70 ? STEEL_WHITE : STEEL_ICE;
      out.a = ny < 0.70 ? 1 : 0.75;
    });
  }
}

export function create(o) {
  const C = fit(o.palette, 7), Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, sparks: o.sparks }), big = !!o.heavy, sm = !!o.smear;
  // 真上から足もとへ: (0, −46) を真下向きに通る、 半径 150 の弧 (ほぼまっすぐ・わずかに右へ反る)。 長さ 0.66 rad ≈ 100
  const A = through(0, -46, Math.PI / 2, 1, 150, 0.66, 0.5, { W: big ? 17 : 13, t0: 0, sweep: 0.07, hold: big ? 0.12 : 0.08, trail: big ? 0.34 : 0.26, ramp: C });
  const E = { ...A, R: A.R - A.W * 0.75, W: A.W * (big ? 0.38 : 0.28), t0: 0.02, hold: 0.06, trail: 0.24, ramp: C.slice(0, 6) };   // 内側の残像 (通常にも付ける・細く)
  const end = slashEnd(A);
  let t = 0, landed = false;
  const kp = !!o.keepParticles;
  return {
    update(dt) {
      t += dt;
      if (!landed && t >= (sm ? 0.078 : A.sweep)) {
        landed = true;
        if (sm && !kp) {
          // 丸ボケなし・床に沿って左右へ鋭く走る鋼の火花のみ
          for (let i = 0; i < (big ? 12 : 9); i++) {
            const side = i % 2 ? 1 : -1;
            const a = (side > 0 ? 0 : Math.PI) + (side > 0 ? -1 : 1) * Rg.range(0.04, 0.42);
            const sp = Rg.range(135, 310);
            ps.spawn(P.SPARK, -8 + side * Rg.range(1, 4), -0.5, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.11, 0.22));
          }
        } else {
          // 着いた所から左右へ走る火花・軌跡の外へ飛ぶ削り屑
          for (let i = 0; i < (big ? 26 : 14); i++) { const a = (Rg.chance(0.5) ? 0 : Math.PI) + Rg.range(-0.5, 0.5), sp = Rg.range(120, 340); ps.spawn(P.SPARK, end.x, end.y, Math.cos(a) * sp, Math.sin(a) * sp - Rg.range(20, 90), Rg.range(0.14, 0.38)); }
          shavings(ps, Rg, A, big ? 26 : 14, [C[4], C[5]], 0.2);
        }
      }
      ps.update(dt);
    },
    draw(p) {
      const bl = o.bloom ?? (big ? 1.9 : 1.1);
      if (sm) {
        drawOverheadChop(p, t, o.flow, big);
        ps.draw(p);
        return;
      }
      if (E) chopSlash(p, E, t, o.flow, bl * 0.6);
      chopSlash(p, A, t, o.flow, bl);
      const g = t - A.sweep * 0.6;
      if (g > 0 && g < 0.22) sparkle(p, end.x, end.y, (big ? 12 : 9) * ease.outBack(Math.min(1, g / 0.05)) * (1 - g / 0.22), C[5], C[3], 0.6);
      if (t < 0.3) { const [x, y] = onSwing(A, A.R - 4, A.span * ease.outExpo(clamp(t / A.sweep))); p.glow(x, y, 46, C[3], 0.6 * (1 - t / 0.3)); p.glow(x, y, 16, C[5], 0.5 * (1 - t / 0.3)); }
      ps.draw(p);
    },
  };
}
