// DICE BOUND 用 (2026-11-24 / 2026-12-04 Take 2 網点雲シルエット改修): impacts/ground-slam の写し。
// smear: false (既定) は元と 1 バイトも変わらない。
// smear: true では、P.SMOKE / P.DUST の単一真円 (disc) と丸ライト (p.glow) を一切使わず、
// 4×4 Bayer 網点の透け感を活かしたまま、外端先端まで途切れず床面 (y=0) を這い続ける暗部スカート＋
// 左右明確に非対称な波頭クレスト＋上内腹カール＆2スケール塊状乱流浸食で重厚な大土煙バンクを描く。
// The rocks, grit, rolling floor dust and dust column are adapted from Sprite Fusion's open-source explosion
// (https://www.spritefusion.com/pixel-art-vfx/explosion), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, Bits, Lights, P, PF, B, Rng, fit, band, clamp, smooth, ease, rand, TAU, WHITE, mix, rgb } from "../../core/index.js";
import { stone, star, makeCracks, drawCracks, frontCrescent, dustRing, rock, rockShape, SOOT } from "../impacts/_lib.js";

export const meta = {
  name: "Ground slam (DICE BOUND)",
  desc: "Something lands hard: the floor flashes and cracks, crescent shock fronts race out along it, and translucent dithered irregular dust plumes erupt and tear apart.",
  tags: ["dicebound", "impact", "ground", "slam", "shockwave", "quake", "dust", "one-shot"],
  size: [288, 208],
  origin: [144, 164],
  duration: 3.2,
  loop: false,
  fps: 30,
  bg: "ground",
  options: { palette: ["#2a1712", "#5e2c1c", "#a4502a", "#e8893a", "#ffc764", "#fff0b4", "#ffffff"], stone: "#4a3f69", reach: 104, smear: false, shift: 0, seed: 5 },
};

function crater(p, st, hot, C, k, dotFade = false) {
  for (let x = -12; x <= 11; x++) {
    const q = Math.abs(x + 0.5) / 12, dep = Math.round(2.6 * (1 - q * q));
    if (dotFade) {
      const keep = 0.35 + 0.65 * (1 - q);
      if (rand(x + 41, 11, 23) > k * keep * 1.15) continue;
    }
    if (q < 0.84) {
      for (let y = 0; y < dep; y++) p.dot(x, y, SOOT, dotFade ? Math.max(0.35, k) : k);
      p.dot(x, dep, hot > 0.5 ? C[5] : hot > 0.2 ? C[4] : st.lip, dotFade ? Math.max(0.35, k) : k);
    } else {
      p.dot(x, -1, q > 0.93 ? st.light : st.lip, dotFade ? Math.max(0.35, k) : k);
      if (q < 0.9) p.dot(x, -2, st.light, dotFade ? Math.max(0.3, k * 0.85) : k);
    }
  }
}

function drawSlamCracksCrisp(p, cracks, g, heat, hot, dark, lip) {
  const col = (d) => {
    const h = heat(d);
    return h > 0.72 ? hot[0] : h > 0.48 ? hot[1] : h > 0.26 ? hot[2] : h > 0.10 ? hot[3] : dark;
  };
  for (const c of cracks) {
    const G = g(c);
    if (G <= 0) continue;
    for (const path of [c.pts, ...c.kids]) {
      for (let i = 1; i < path.length; i++) {
        const [x0, y0, d0] = path[i - 1], [x1, y1, d1] = path[i];
        if (d0 >= G) break;
        const f = d1 > G ? (G - d0) / (d1 - d0) : 1, ex = x0 + (x1 - x0) * f, ey = y0 + (y1 - y0) * f;
        const h = heat(d0);
        p.line(x0, y0 + 1, ex, ey + 1, h > 0.35 ? hot[2] : lip, (u) => (h > 0.25 || rand(Math.round(x0 + (ex - x0) * u), Math.round(y0 + (ey - y0) * u), 5) < 0.32 ? 0.82 : 0));
        p.line(x0, y0, ex, ey, (u) => col(d0 + (d1 - d0) * f * u), 1);
      }
    }
  }
}

function drawCracksDotFade(p, cracks, g, dark, lip, f) {
  if (f >= 1) return;
  for (let ci = 0; ci < cracks.length; ci++) {
    const c = cracks[ci], G = g(c);
    if (G <= 0) continue;
    for (const path of [c.pts, ...c.kids]) {
      for (let i = 1; i < path.length; i++) {
        const [x0, y0, d0] = path[i - 1], [x1, y1, d1] = path[i];
        if (d0 >= G) break;
        const frac = d1 > G ? (G - d0) / (d1 - d0) : 1, ex = x0 + (x1 - x0) * frac, ey = y0 + (y1 - y0) * frac;
        const steps = Math.max(1, Math.ceil(Math.hypot(ex - x0, ey - y0) * 1.2));
        for (let s = 0; s <= steps; s++) {
          const u = s / steps, x = x0 + (ex - x0) * u, y = y0 + (ey - y0) * u;
          const d = d0 + (d1 - d0) * frac * u;
          const h = rand(Math.round(x * 3) + ci * 19, Math.round(y * 3) + i * 11, 29);
          const keep = 0.22 + 0.78 * clamp(1 - d / Math.max(6, c.len));
          if (h < Math.pow(f, 0.85) / keep) continue;
          const a = Math.max(0.32, 1 - f * 0.6);
          p.dot(x, y, dark, a);
          if (f < 0.6 && rand(Math.round(x), Math.round(y), 5) < 0.25) p.dot(x, y + 1, lip, a * 0.75);
        }
      }
    }
  }
}

function slamTurb(x, y, ph) {
  const n1 = Math.sin(x * 0.29 + y * 0.44 + ph);
  const n2 = Math.sin(x * 0.67 - y * 0.58 + ph * 1.67);
  const n3 = Math.sin(x * 1.27 + y * 0.99 - ph * 0.91);
  return 0.5 + 0.28 * n1 + 0.16 * n2 + 0.06 * n3;
}

const SLAM_L_COLS = [
  rgb(14, 14, 18),    // L≈0.056 -> RAMP[0]: 床際最暗影 (#2a2622 / #1a1821)
  rgb(56, 56, 64),    // L≈0.223 -> RAMP[1]: 下腹の影 (#6a5c48 / #690612)
  rgb(112, 112, 120), // L≈0.443 -> RAMP[2]: 土煙ボディ (#b8923e / #8d0e1c)
  rgb(154, 154, 164), // L≈0.608 -> 6段ketsuteiでRAMP[3](#af1d2d 紅)・5段で明部ボディ
  rgb(204, 204, 214), // L≈0.804 -> 波頭上縁ハイライト (#f0d68a / #c4b7f0 淡紫銀!)
  rgb(250, 250, 255), // L≈0.982 -> 着弾閃光リム (#fffbe8 / #e4def9)
];

// 会心叩きつけ専用:
//   外端 (ox = +22..+26) まで必ず床面スカート (y1 = -2.2..-3.4) が接地して走り、カニ爪のように外翼が宙に浮かない!
//   さらに左 (dir=-1: 低く広く遠方へうねる長大波頭) と右 (dir=+1: 手前で二段に高く立ち昇る急峻な噴煙壁) で明確な非対称構造を持つ。
function makeSlamDitherClouds(R, REACH) {
  return [
    // ① 左主ローリング大土煙 (dir = -1): 遠くまで床を這い、先端で大きく後ろへシアーする長波バンク
    {
      dir: -1,
      x0: -11.5,
      travelX: -REACH * 0.62,
      spanScale0: 0.56,
      spanScale1: 1.14,
      shear: 0.45,
      life: 0.78,
      delay: 0.016,
      alphaPeak: 0.80,
      ph: R.range(0, TAU),
      lobes: [
        // 内裾〜外先端 (ox=+23) まで床面 y=0 を隙間なく這う 4 連接地スカート
        { ox: -15.0, y0: -1.6, y1:  -2.4, rx0: 4.8, rx1:  9.8, ry0: 2.5, ry1: 4.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.14, cOy: -0.45, cDelay: 0.18 },
        { ox:  -3.5, y0: -2.0, y1:  -3.0, rx0: 6.0, rx1: 12.4, ry0: 3.1, ry1: 5.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.10, cOy: -0.48, cDelay: 0.22 },
        { ox:   9.5, y0: -2.2, y1:  -3.3, rx0: 6.5, rx1: 13.4, ry0: 3.3, ry1: 6.3, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx:  0.08, cOy: -0.46, cDelay: 0.26 },
        { ox:  21.5, y0: -2.0, y1:  -3.1, rx0: 5.4, rx1: 11.2, ry0: 2.9, ry1: 5.5, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx:  0.18, cOy: -0.42, cDelay: 0.30 },
        // 外端スカートの上から高くめくれ上がる波頭クレスト
        { ox:  15.5, y0: -4.2, y1:  -9.6, rx0: 5.6, rx1: 11.6, ry0: 3.6, ry1: 7.2, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.34, cOy: -0.22, cDelay: 0.28 },
        { ox:  23.5, y0: -5.0, y1: -12.4, rx0: 4.0, rx1:  8.4, ry0: 3.2, ry1: 6.4, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.40, cOy: -0.16, cDelay: 0.34 },
      ],
    },
    // ② 左内側斜め噴煙バンク (dir = -1)
    {
      dir: -1,
      x0: -7.0,
      travelX: -27.5,
      spanScale0: 0.58,
      spanScale1: 1.10,
      shear: 0.34,
      life: 0.68,
      delay: 0.012,
      alphaPeak: 0.72,
      ph: R.range(0, TAU),
      lobes: [
        { ox:  -5.5, y0: -1.6, y1:  -2.4, rx0: 4.4, rx1:  9.0, ry0: 2.5, ry1: 4.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.16, cOy: -0.44, cDelay: 0.18 },
        { ox:   6.0, y0: -2.0, y1:  -3.2, rx0: 5.2, rx1: 10.6, ry0: 3.0, ry1: 5.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.12, cOy: -0.44, cDelay: 0.22 },
        { ox:  11.5, y0: -4.0, y1: -10.8, rx0: 4.8, rx1:  9.8, ry0: 3.4, ry1: 6.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.32, cOy: -0.22, cDelay: 0.26 },
      ],
    },
    // ③ 右主ローリング大土煙 (dir = +1): 左より横移動を ~20% 抑え、中腹で二段に高く盛り上がる重厚な非対称バンク
    {
      dir: 1,
      x0: 10.2,
      travelX: REACH * 0.50,
      spanScale0: 0.56,
      spanScale1: 1.12,
      shear: 0.30,
      life: 0.77,
      delay: 0.018,
      alphaPeak: 0.80,
      ph: R.range(0, TAU),
      lobes: [
        // 床面を隙間なく這う接地スカート
        { ox: -13.5, y0: -1.6, y1:  -2.5, rx0: 4.8, rx1:  9.8, ry0: 2.6, ry1: 4.9, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.14, cOy: -0.44, cDelay: 0.18 },
        { ox:  -2.0, y0: -2.1, y1:  -3.2, rx0: 6.2, rx1: 12.8, ry0: 3.2, ry1: 6.0, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.10, cOy: -0.46, cDelay: 0.22 },
        { ox:  10.5, y0: -2.2, y1:  -3.3, rx0: 6.4, rx1: 13.0, ry0: 3.3, ry1: 6.2, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx:  0.10, cOy: -0.45, cDelay: 0.26 },
        { ox:  20.5, y0: -1.9, y1:  -2.9, rx0: 5.0, rx1: 10.4, ry0: 2.8, ry1: 5.2, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx:  0.18, cOy: -0.40, cDelay: 0.28 },
        // 中腹〜外寄りで急峻に立ち昇る二段の波頭クレスト
        { ox:   8.5, y0: -4.4, y1: -11.6, rx0: 5.6, rx1: 11.4, ry0: 3.8, ry1: 7.6, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.34, cOy: -0.20, cDelay: 0.26 },
        { ox:  18.5, y0: -4.2, y1:  -9.8, rx0: 4.6, rx1:  9.4, ry0: 3.4, ry1: 6.6, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.36, cOy: -0.18, cDelay: 0.30 },
        { ox:  -1.5, y0: -3.6, y1:  -8.2, rx0: 4.2, rx1:  8.6, ry0: 2.9, ry1: 5.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.26, cOy: -0.22, cDelay: 0.22 },
      ],
    },
    // ④ 右内側斜め噴煙バンク (dir = +1)
    {
      dir: 1,
      x0: 6.2,
      travelX: 22.0,
      spanScale0: 0.58,
      spanScale1: 1.08,
      shear: 0.26,
      life: 0.66,
      delay: 0.014,
      alphaPeak: 0.70,
      ph: R.range(0, TAU),
      lobes: [
        { ox:  -4.5, y0: -1.6, y1:  -2.4, rx0: 4.4, rx1:  9.0, ry0: 2.5, ry1: 4.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.15, cOy: -0.44, cDelay: 0.18 },
        { ox:   7.5, y0: -2.1, y1:  -3.2, rx0: 5.0, rx1: 10.2, ry0: 3.0, ry1: 5.6, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.12, cOy: -0.44, cDelay: 0.22 },
        { ox:  12.0, y0: -4.4, y1: -12.0, rx0: 4.6, rx1:  9.4, ry0: 3.6, ry1: 7.2, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.34, cOy: -0.20, cDelay: 0.26 },
      ],
    },
  ];
}

function drawSlamDitherClouds(p, plumes, t) {
  const [cDeep, cShade, cBody, cUpper, cLit, cHot] = SLAM_L_COLS;
  for (const pl of plumes) {
    const age = t - pl.delay;
    if (age <= 0 || age >= pl.life) continue;
    const u = age / pl.life;
    const tr = ease.outCubic(u);
    const sw = ease.outQuad(clamp(u / 0.42));
    const envA = pl.alphaPeak * clamp(u / 0.075) * Math.pow(1 - smooth(0.24, 1.0, u), 0.90);
    if (envA <= 0.05) continue;

    const bx = pl.x0 + pl.travelX * tr;
    const sp = pl.spanScale0 + (pl.spanScale1 - pl.spanScale0) * tr;

    const cur = pl.lobes.map((L) => {
      const lx = bx + pl.dir * L.ox * sp;
      const ly = L.y0 + (L.y1 - L.y0) * tr;
      const rx = L.rx0 + (L.rx1 - L.rx0) * sw;
      const ry = L.ry0 + (L.ry1 - L.ry0) * sw;
      const cu = clamp((u - L.cDelay) / (1 - L.cDelay));
      const crx = cu > 0 ? rx * 0.82 * ease.inQuad(cu) : 0;
      const cry = cu > 0 ? ry * 0.78 * ease.inQuad(cu) : 0;
      const cx = lx + pl.dir * L.cOx * rx;
      const cy = ly + L.cOy * ry;
      return { lx, ly, rx, ry, ph1: L.ph1, ph2: L.ph2, crx, cry, cx, cy };
    });

    let x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = 2.0;
    for (const c of cur) {
      x0 = Math.min(x0, c.lx - c.rx * 1.48 - 3);
      x1 = Math.max(x1, c.lx + c.rx * 1.48 + 3);
      y0 = Math.min(y0, c.ly - c.ry * 1.48 - 2);
    }

    const erode = smooth(0.28, 0.98, u);
    const phShift = pl.ph + tr * 2.0;

    p.shade(x0, y0, x1, y1, (x, y, out) => {
      if (y > 1.6) return;
      const groundClip = y > 0.2 ? clamp(1 - (y - 0.2) / 1.45) : 1;
      const xs = x + pl.dir * Math.max(0, -y) * pl.shear * (0.35 + 0.65 * tr);

      let field = -1;
      let litScore = 0;
      for (let i = 0; i < cur.length; i++) {
        const c = cur[i];
        const nx = (xs - c.lx) / c.rx;
        const ny = (y - c.ly) / c.ry;
        const d0 = Math.hypot(nx, ny);
        if (d0 > 1.46) continue;
        const ang = Math.atan2(ny, nx);
        const scallop = 1 + 0.23 * Math.sin(3 * ang + c.ph1) + 0.16 * Math.sin(5 * ang + c.ph2) + 0.10 * Math.sin(9 * ang - c.ph1 * 0.65);
        const v = 1 - d0 / scallop;
        if (v > field) {
          field = v;
          litScore = -ny * 0.72 + (nx * -pl.dir) * 0.34;
        }
      }
      if (field <= 0) return;

      // 床際 (y > -1.8) はカール浸食から保護し、終盤まで地面から浮き上がらない接地シルエットを維持する
      let carved = 0;
      if (y < -1.6) {
        const floorProtect = clamp((-1.6 - y) / 2.4);
        for (let i = 0; i < cur.length; i++) {
          const c = cur[i];
          if (c.crx <= 0.15) continue;
          const cd = Math.hypot((xs - c.cx) / c.crx, (y - c.cy) / c.cry);
          if (cd < 1.0) carved = Math.max(carved, (1 - cd) * 1.15 * floorProtect);
        }
      }

      const tb = slamTurb(x, y, phShift);
      const clump = slamTurb(x * 1.52 + 13, y * 1.62 - 9, phShift * 1.38);
      // 均一な網点矩形パッチを作らず、大小2スケールの乱流塊で不規則なちぎれ雲として消散させる
      const density = (field - carved * 0.74 - erode * (0.64 - tb * 0.50 - clump * 0.44)) * groundClip;
      if (density <= 0.03) return;

      const a = clamp(envA * smooth(0.0, 0.45, density) * (0.64 + 0.40 * tb), 0, 0.82);
      if (a <= 0.055) return;

      if (u < 0.20 && litScore > 0.36 && density > 0.24) out.c = cHot;
      else if (litScore > 0.20) out.c = cLit;
      else if (litScore > -0.04 && y < -2.4) out.c = cUpper;
      else if (y > -1.15 || litScore < -0.38) out.c = cDeep;
      else if (y > -2.6 || litScore < -0.16) out.c = cShade;
      else out.c = cBody;
      out.a = a;
    });
  }
}

export function create(o) {
  const C = fit(o.palette, 7), st = stone(o.stone), sm = !!o.smear;
  const REACH = sm ? Math.min(o.reach, 90) : o.reach, R = new Rng(o.seed), floor = () => 0;
  // speed=2.0 で端数ゴミ 1〜13px コマが残らないよう D = 0.82s に引き締める
  const D = sm ? 0.82 : meta.duration, WAVE = sm ? 0.35 : 0.6, shift = sm ? (o.shift ?? 0) : 0;
  const ps = new Particles({ rng: R, ground: floor, sparks: sm ? [WHITE, SLAM_L_COLS[5], SLAM_L_COLS[4], SLAM_L_COLS[3]] : [WHITE, C[6], C[5], C[4]] });
  const bits = new Bits({ ground: floor }), lights = new Lights();
  const HOT = sm ? [WHITE, SLAM_L_COLS[4], SLAM_L_COLS[3], SLAM_L_COLS[2]] : [WHITE, C[5], C[4], C[3]];
  const dustBody = mix(st.dust, C[4], 0.38), dustLit = mix(dustBody, WHITE, 0.36), dustRingSm = SLAM_L_COLS[3];
  const PH = R.range(0, TAU);
  const cracks = makeCracks(R, 10, sm ? { len: [22, 54], dive: 0.54, maxY: 20, forks: 0.7, x0: [2, 9] } : { len: [22, 58], dive: 0.55, maxY: 22, forks: 0.7, x0: [2, 9] });
  const front = (t) => 7 + (REACH - 7) * ease.outCubic(clamp((t - 0.015) / WAVE));
  const heat = (t) => Math.pow(clamp(1 - t / (sm ? 0.36 : 0.8)), 1.4);
  const crest = (u) => [6 + 26 * Math.pow(1 - u, 0.75), 1.5 + 4.8 * Math.pow(1 - u, 0.9)];
  const burst = [
    { a: -0.07, len: R.range(34, 40), w: 1.9 }, { a: Math.PI + 0.07, len: R.range(34, 40), w: 1.9 },
    { a: -0.42 + R.range(-0.08, 0.08), len: R.range(15, 20), w: 1.5 }, { a: -Math.PI + 0.42 + R.range(-0.08, 0.08), len: R.range(15, 20), w: 1.5 },
    { a: -Math.PI / 2 + R.range(-0.15, 0.15), len: R.range(18, 24), w: 1.7 },
    { a: -1.05 + R.range(-0.1, 0.1), len: R.range(10, 14), w: 1.2 }, { a: -Math.PI + 1.05 + R.range(-0.1, 0.1), len: R.range(10, 14), len2: 1, w: 1.2 },
  ];
  const embers = [];
  for (const c of cracks)
    for (const [x, y, d] of c.pts) if (d > 3 && d < 32 && R.chance(sm ? 0.18 : 0.25)) embers.push({ x, y, d, life: sm ? R.range(0.36, 0.62) : R.range(0.8, 2.2), ph: R.range(0, TAU) });

  const ditherClouds = sm ? makeSlamDitherClouds(R, REACH) : null;

  let burstSpawned = false;
  const spawnInitial = () => {
    if (sm) {
      for (let i = 0; i < 22; i++) {
        const low = i < 10, s = R.sign(), a = low ? (s > 0 ? -R.range(0.05, 0.48) : Math.PI + R.range(0.05, 0.48)) : -Math.PI / 2 + R.range(-0.98, 0.98);
        const sp = low ? R.range(150, 305) : R.range(175, 335);
        ps.spawn(P.SPARK, R.range(-4, 4), -1, Math.cos(a) * sp, Math.sin(a) * sp, low ? R.range(0.12, 0.22) : R.range(0.14, 0.25), WHITE, 1, low ? 0 : R.range(0, 0.03));
      }
      for (let i = 0; i < 10; i++)
        ps.spawn(P.FLAKE, R.range(-20, 20), -R.range(8, 36), R.range(-12, 12), R.range(-10, 4), R.range(0.28, 0.50), R.chance(0.5) ? SLAM_L_COLS[4] : SLAM_L_COLS[3], R.range(0.5, 1.0), R.range(0.05, 0.16));
    } else {
      lights.add(0, -12, 96, C[4], 0.6, 0.6);
      lights.add(0, -4, 50, WHITE, 0.9, 0.14);
      for (let i = 0; i < 56; i++) {
        const low = i < 14, s = R.sign(), a = low ? (s > 0 ? -R.range(0.04, 0.6) : Math.PI + R.range(0.04, 0.6)) : -Math.PI / 2 + R.range(-1.15, 1.15);
        const sp = low ? R.range(150, 380) : R.range(200, 500);
        ps.spawn(P.SPARK, R.range(-4, 4), -1, Math.cos(a) * sp, Math.sin(a) * sp, low ? R.range(0.2, 0.5) : R.range(0.25, 0.65), WHITE, 1, low ? 0 : R.range(0, 0.05));
      }
      for (let i = 0; i < 20; i++) {
        const s = i < 3 ? 4 : R.int(1, 3), a = -Math.PI / 2 + R.range(-0.5, 0.5), sp = s > 3 ? R.range(110, 190) : R.range(170, 380) * (s > 2 ? 0.8 : 1);
        bits.add({ kind: B.CHUNK, x: R.range(-7, 7), y: -2, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, g: 1, drag: 0.4, bounce: 0.38, life: R.range(1.9, 2.7), a: R.range(0, TAU), va: R.range(-14, 14), s, pts: rockShape(R), pvy: 0 });
      }
      for (let i = 0; i < 110; i++) {
        const u = R.range(-1, 1), a = -Math.PI / 2 + u * 0.65, sp = R.range(110, 380) * (1 - 0.35 * Math.abs(u));
        ps.spawn(P.GRIT, u * 6, -1, Math.cos(a) * sp, Math.sin(a) * sp, R.range(1, 2.2), R.pick([st.light, st.body, st.body, st.shade, st.shade, st.lip]), R.chance(0.35) ? 2 : 1);
      }
      for (let i = 0; i < 28; i++) {
        const core = i < 14, s = R.sign();
        ps.spawn(P.SMOKE, core ? R.range(-5, 5) : s * R.range(4, 12), -R.range(2, 10), core ? R.range(-12, 12) : s * R.range(14, 38), -R.range(50, 130) * (core ? 1 : R.range(0.3, 0.6)), R.range(1.9, 2.7), R.chance(0.35) ? dustLit : st.dust, core ? R.range(4.5, 9) : R.range(4, 7.5), R.range(0.02, 0.22), PF.BIG);
      }
      for (let i = 0; i < 10; i++) {
        const s = R.sign();
        ps.spawn(P.SMOKE, s * R.range(2, 14), -R.range(2, 6), s * R.range(20, 70), -R.range(4, 20), R.range(1.4, 2.3), st.dust, R.range(6, 9), R.range(0, 0.08), PF.BIG);
      }
      for (let i = 0; i < 26; i++)
        ps.spawn(P.FLAKE, R.range(-22, 22), -R.range(14, 80), R.range(-12, 12), R.range(-10, 4), R.range(1.2, 2), R.chance(0.5) ? st.lip : dustLit, R.range(0.5, 1.2), R.range(0.25, 1));
    }
  };
  if (shift <= 0) { burstSpawned = true; spawnInitial(); }

  let rawT = 0;
  const acc = [R.next(), R.next()];
  const ring = (p, t, back) => {
    const u = clamp((t - 0.015) / (WAVE + (sm ? 0.07 : 0.1)));
    if (t < 0.015 || u >= 0.9) return;
    const cols = sm
      ? (u < 0.38 ? [SLAM_L_COLS[2], SLAM_L_COLS[3], SLAM_L_COLS[4], WHITE] : [SLAM_L_COLS[1], SLAM_L_COLS[2], SLAM_L_COLS[3], SLAM_L_COLS[4]])
      : (u < 0.35 ? [C[3], C[4], C[5], C[6]] : [st.body, st.light, C[4], C[5]]);
    band(p, 0, 0.5, front(t) + 1, 0.16, Math.max(1, 4 * Math.pow(1 - u, 0.8)), u < 0.55 ? 1.1 : (0.9 - u) / 0.35,
      cols, (g) => (Math.sin(g) < 0) === back, !sm && t < 0.09);
    if (sm && u < 0.85) {
      dustRing(p, 0, 0, front(t) * 0.92, 4.8 * (1 + 0.35 * u), 0.58 * (1 - u * u), dustRingSm, { sy: 0.16, ph: PH, brk: Math.max(0, u * 1.18 - 0.20), half: back ? -1 : 1 });
    }
  };
  const fronts = (p, t) => {
    const u = clamp((t - 0.03) / (WAVE + (sm ? 0.09 : 0.16)));
    if (t < 0.03 || u >= 1) return;
    const fr = front(t), [h, w] = crest(u), k = u < 0.7 ? 1 : (1 - u) / 0.3;
    const cols = sm
      ? (u < 0.16 ? [WHITE, SLAM_L_COLS[5], SLAM_L_COLS[4]] : u < 0.38 ? [SLAM_L_COLS[5], SLAM_L_COLS[4], SLAM_L_COLS[3]] : u < 0.62 ? [SLAM_L_COLS[4], SLAM_L_COLS[3], SLAM_L_COLS[2]] : [SLAM_L_COLS[3], SLAM_L_COLS[2], SLAM_L_COLS[1]])
      : (u < 0.14 ? [WHITE, C[6], C[5]] : u < 0.34 ? [C[6], C[5], C[4]] : u < 0.55 ? [C[5], C[4], st.lip] : [st.lip, st.light, dustBody]);
    for (const s of [-1, 1]) {
      frontCrescent(p, s * fr, s, h, w, cols, k);
      if (!sm) p.glow(s * fr, -h * 0.3, 8 + h * 0.7, C[4], 0.5 * (1 - u) * k);
    }
  };

  return {
    update(dt) {
      const prevT = rawT - shift;
      rawT += dt;
      const t = rawT - shift;
      if (t < 0) return;
      const stepDt = prevT < 0 ? t : dt;
      if (!burstSpawned) { burstSpawned = true; spawnInitial(); }
      const u = clamp((t - 0.015) / WAVE);
      if (u > 0 && u < 1) {
        const fr = front(t), [h] = crest(u);
        for (let k = 0; k < 2; k++) {
          const s = k ? 1 : -1;
          for (acc[k] += stepDt * (sm ? 24 : 120) * (1 - u * 0.7); acc[k] > 1; acc[k]--) {
            if (sm) {
              if (u < 0.38 && fr < REACH - 24 && R.chance(0.45)) ps.spawn(P.SPARK, s * fr, -1, s * R.range(40, 110), -R.range(28, 115), R.range(0.08, 0.16));
            } else {
              ps.spawn(P.SMOKE, s * (fr - R.range(1, 7)), -R.range(0.5, 3), s * R.range(15, 70) * (1 - u), -R.range(2, 12), R.range(1, 2.1), R.chance(0.3) ? dustLit : st.dust, R.range(2.5, 6.5) * (1 - 0.4 * u), 0, PF.BIG);
              if (R.chance(0.5)) ps.spawn(P.DUST, s * (fr - R.range(0, 3)), -R.range(0.3, 0.9) * h, s * R.range(-15, 25), -R.range(8, 35), R.range(0.3, 0.6), R.chance(0.5) ? dustLit : st.dust, R.range(1.2, 2.4));
              if (R.chance(0.4)) ps.spawn(P.GRIT, s * fr, -1, s * R.range(10, 60), -R.range(40, 140) * (1 - u), R.range(0.5, 1), R.pick([st.light, st.body, st.lip]), 1);
              if (u < 0.45 && R.chance(0.2)) ps.spawn(P.SPARK, s * fr, -1, s * R.range(60, 200), -R.range(30, 160), R.range(0.12, 0.3));
            }
          }
        }
      }
      if (!sm) {
        for (const b of bits.list) b.pvy = b.vy;
        bits.update(stepDt);
        for (const b of bits.list)
          if (b.pvy > 70 && b.vy <= 0) {
            const n = b.pvy > 200 ? 3 : 2;
            for (let i = 0; i < n; i++) ps.spawn(P.DUST, b.x + R.range(-1.5, 1.5), -0.5, R.sign() * R.range(8, 35), -R.range(2, 16), R.range(0.3, 0.65), st.dust, R.range(1.3, 2.4) * (0.7 + b.s * 0.25));
            b.pvy = 0;
          }
      }
      ps.update(stepDt);
      if (sm) {
        for (const m of ps.list) if (m.k === P.SPARK) { m.vx -= m.vx * 3.0 * stepDt; m.vy -= m.vy * 1.8 * stepDt; }
      }
      lights.update(stepDt);
    },
    drawBack(p) {
      const t = rawT - shift;
      if (t < 0) return;
      if (sm) {
        if (t > D) return;
        const H = heat(t), f = clamp((t - 0.36) / (D - 0.39));
        if (t > 0.02 && f < 0.82) crater(p, st, H, SLAM_L_COLS, 1 - f / 0.82, f > 0);
        if (f > 0 && f < 0.84) drawCracksDotFade(p, cracks, (c) => c.len * ease.outCubic(clamp((t - c.t0) / 0.075)), SOOT, SLAM_L_COLS[3], f / 0.84);
        else if (f <= 0) drawSlamCracksCrisp(p, cracks, (c) => c.len * ease.outCubic(clamp((t - c.t0) / 0.075)), (d) => H * clamp(1.2 - d / 40), HOT, SOOT, SLAM_L_COLS[3]);
        for (const e of embers) {
          const k = 1 - (t - 0.08) / e.life;
          if (t < 0.08 || k <= 0 || f >= 0.86) continue;
          const fl = 0.6 + 0.4 * Math.sin(t * 23 + e.ph);
          p.px(e.x, e.y, k * fl > 0.55 ? SLAM_L_COLS[4] : k * fl > 0.25 ? SLAM_L_COLS[3] : SLAM_L_COLS[2]);
        }
        ring(p, t, true);
        ps.draw(p, "back");
        return;
      }
      const fade = 1 - smooth(D - 0.9, D - 0.15, t), H = heat(t);
      if (t > 0.02) crater(p, st, H, C, fade);
      drawCracks(p, cracks, (c) => c.len * ease.outCubic(clamp((t - c.t0) / 0.1)), (d) => H * clamp(1.2 - d / 40), HOT, SOOT, st.light, fade);
      for (const e of embers) {
        const k = 1 - (t - 0.1) / e.life;
        if (t < 0.1 || k <= 0) continue;
        const f = 0.6 + 0.4 * Math.sin(t * 23 + e.ph);
        p.px(e.x, e.y, k * f > 0.55 ? C[5] : k * f > 0.25 ? C[4] : C[3]);
        p.glow(e.x, e.y, 4, C[4], 0.35 * k * f);
      }
      ring(p, t, true);
      ps.draw(p, "back");
    },
    draw(p) {
      const t = rawT - shift;
      if (t < 0 || (sm && t > D)) return;
      ring(p, t, false);
      if (sm) drawSlamDitherClouds(p, ditherClouds, t);
      fronts(p, t);
      if (!sm) for (const b of bits.list) rock(p, b, st);
      ps.draw(p, "front");
      if (t < 0.035) {
        const scCols = sm ? [SLAM_L_COLS[3], SLAM_L_COLS[4], WHITE, WHITE] : [C[4], C[6], WHITE, WHITE];
        if (sm) {
          p.shade(-56, -3.6, 56, 3.6, (x, y, out) => {
            const nx = Math.abs(x) / 56;
            if (nx >= 1) return;
            const wy = 3.4 * Math.pow(1 - nx, 1.3);
            const ny = Math.abs(y) / Math.max(0.25, wy);
            if (ny >= 1) return;
            out.c = ny < 0.5 && nx < 0.65 ? WHITE : SLAM_L_COLS[4];
            out.a = ny < 0.65 ? 1 : 0.75;
          });
        } else {
          p.ellipse(0, 0, 30, 4.5, (d) => (d > 0.8 ? C[4] : d > 0.5 ? C[6] : WHITE));
        }
        star(p, 0, -1, burst, sm ? 0.88 : 1, 1, scCols);
      } else if (t < 0.072) {
        const scCols = sm ? [SLAM_L_COLS[2], SLAM_L_COLS[4], SLAM_L_COLS[5], WHITE] : [C[3], C[5], C[6], WHITE];
        star(p, 0, -1, burst, sm ? 1.06 : 1.25, 0.5, scCols);
      }
      if (!sm) {
        if (t < 0.14) p.glowLine(-80, 0, 80, 0, 10, C[5], 0.55 * (1 - t / 0.14));
        const H = heat(t);
        if (H > 0) p.glow(0, 1, 46, C[4], 0.35 * H);
      }
      lights.draw(p);
    },
  };
}
