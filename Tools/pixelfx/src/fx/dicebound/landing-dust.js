// DICE BOUND 用 (2026-11-24 / 2026-12-04 Take 2 網点雲シルエット改修): impacts/heavy-landing の写し。
// smear: false (既定) は元と 1 バイトも変わらない。
// smear: true では、単一真円 (P.DUST の disc) による「まん丸の網点玉」や丸ライトを一切使わず、
// 4×4 Bayer 網点の透け感を活かしたまま、外端先端まで途切れず床 (y=0) に接地する暗部スカート＋
// 左右非対称のめくれ上がる波頭クレスト＋上内腹カール中抜き＆塊状乱流浸食でリアルな土煙バンクを描く。
// The rocks, grit and dust are adapted from Sprite Fusion's open-source explosion
// (https://www.spritefusion.com/pixel-art-vfx/explosion), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, Bits, P, B, Rng, fit, band, clamp, smooth, ease, rand, TAU, WHITE, mix, rgb } from "../../core/index.js";
import { stone, makeCracks, drawCracks, dustRing, rock, rockShape, SOOT } from "../impacts/_lib.js";

export const meta = {
  name: "Heavy landing (DICE BOUND)",
  desc: "A character lands hard: the floor dents and cracks under their feet, translucent dithered irregular dust clouds and lumpy dust rings roll out along the floor.",
  tags: ["dicebound", "impact", "landing", "ground", "stomp", "dust", "one-shot"],
  size: [176, 80],
  origin: [88, 60],
  duration: 1.6,
  loop: false,
  fps: 30,
  bg: "ground",
  actor: 2,
  options: { palette: ["#1c1a24", "#2f2a3a", "#4a4258", "#6b6280", "#9088a4", "#bdb6cc", "#e6e1ee"], stone: "#4a3f69", smear: false, seed: 14 },
};

function dent(p, st, k, dotFade = false) {
  for (let x = -10; x <= 9; x++) {
    const q = Math.abs(x + 0.5) / 10, dep = Math.round(1.8 * (1 - q * q));
    if (dotFade) {
      const keep = 0.35 + 0.65 * (1 - q);
      if (rand(x + 31, 7, 13) > k * keep * 1.15) continue;
    }
    if (q < 0.82) {
      for (let y = 0; y < dep; y++) p.dot(x, y, SOOT, dotFade ? Math.max(0.35, k) : k);
      p.dot(x, dep, st.lip, dotFade ? Math.max(0.35, k) : k);
    } else p.dot(x, -1, q > 0.92 ? st.light : st.lip, dotFade ? Math.max(0.35, k) : k);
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
          const h = rand(Math.round(x * 3) + ci * 17, Math.round(y * 3) + i * 7, 19);
          const keep = 0.25 + 0.75 * clamp(1 - d / Math.max(4, c.len));
          if (h < Math.pow(f, 0.85) / keep) continue;
          const a = Math.max(0.32, 1 - f * 0.6);
          p.dot(x, y, dark, a);
          if (f < 0.65 && rand(Math.round(x), Math.round(y), 5) < 0.28) p.dot(x, y + 1, lip, a * 0.75);
        }
      }
    }
  }
}

function drawCracksCrisp(p, cracks, g, dark, lip) {
  for (const c of cracks) {
    const G = g(c);
    if (G <= 0) continue;
    for (const path of [c.pts, ...c.kids]) {
      for (let i = 1; i < path.length; i++) {
        const [x0, y0, d0] = path[i - 1], [x1, y1, d1] = path[i];
        if (d0 >= G) break;
        const f = d1 > G ? (G - d0) / (d1 - d0) : 1, ex = x0 + (x1 - x0) * f, ey = y0 + (y1 - y0) * f;
        p.line(x0, y0 + 1, ex, ey + 1, lip, (u) => (rand(Math.round(x0 + (ex - x0) * u), Math.round(y0 + (ey - y0) * u), 5) < 0.32 ? 0.82 : 0));
        p.line(x0, y0, ex, ey, dark, 1);
      }
    }
  }
}

function cloudTurb(x, y, ph) {
  const n1 = Math.sin(x * 0.34 + y * 0.52 + ph);
  const n2 = Math.sin(x * 0.79 - y * 0.65 + ph * 1.73);
  const n3 = Math.sin(x * 1.43 + y * 1.17 - ph * 0.89);
  return 0.5 + 0.28 * n1 + 0.16 * n2 + 0.06 * n3;
}

// 左右で明確に異なる非対称ローブ構造を持ち、外端先端 (tx=1.12..1.18) まで必ず床面スカートが接地し続ける土煙バンク:
//   cOy は負値 (上・内腹側) にのみ置くことで、床との接地面 (+y 側) が絶対に削れて宙に浮かない!
function makeDitherCloudBanks(R) {
  return [
    // 左主バンク (dir = -1): 床面を低く長く滑り出し、外縁で鋭く後ろへシアーする長裾＋二段波頭
    {
      dir: -1,
      xStart: -5.2,
      dxEnd: -46.5,
      shear: 0.46,
      life: 0.455,
      delay: 0.006,
      alphaPeak: 0.78,
      ph: R.range(0, TAU),
      lobes: [
        // 外端まで床面 (y=0) をしっかり這う連続接地ベーススカート (3連)
        { tx: 0.44, y0: -1.3, y1: -1.9, rx0: 3.8, rx1: 7.8, ry0: 1.9, ry1: 3.6, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.15, cOy: -0.45, cDelay: 0.22 },
        { tx: 0.78, y0: -1.5, y1: -2.3, rx0: 4.5, rx1: 9.6, ry0: 2.2, ry1: 4.3, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.10, cOy: -0.48, cDelay: 0.26 },
        { tx: 1.10, y0: -1.6, y1: -2.5, rx0: 4.0, rx1: 8.4, ry0: 2.1, ry1: 4.1, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx:  0.14, cOy: -0.42, cDelay: 0.30 },
        // 外端スカートの上からめくれ上がる非対称波頭クレスト
        { tx: 0.96, y0: -2.8, y1: -6.4, rx0: 3.8, rx1: 7.8, ry0: 2.3, ry1: 4.8, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.34, cOy: -0.22, cDelay: 0.26 },
        { tx: 1.14, y0: -3.4, y1: -8.2, rx0: 2.6, rx1: 5.4, ry0: 2.0, ry1: 4.2, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.40, cOy: -0.15, cDelay: 0.32 },
      ],
    },
    // 左内追いウィスプ (dir = -1)
    {
      dir: -1,
      xStart: -3.0,
      dxEnd: -24.5,
      shear: 0.34,
      life: 0.39,
      delay: 0.032,
      alphaPeak: 0.64,
      ph: R.range(0, TAU),
      lobes: [
        { tx: 0.58, y0: -1.3, y1: -2.1, rx0: 3.2, rx1: 6.4, ry0: 1.8, ry1: 3.4, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.18, cOy: -0.42, cDelay: 0.18 },
        { tx: 1.02, y0: -2.2, y1: -5.2, rx0: 3.0, rx1: 6.2, ry0: 2.0, ry1: 3.9, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.30, cOy: -0.25, cDelay: 0.24 },
      ],
    },
    // 右主バンク (dir = +1): 左より横距離を抑え (~19% 短め)、手前で分厚く高くめくれ上がる塊感の強い非対称バンク
    {
      dir: 1,
      xStart: 4.6,
      dxEnd: 38.2,
      shear: 0.31,
      life: 0.450,
      delay: 0.008,
      alphaPeak: 0.78,
      ph: R.range(0, TAU),
      lobes: [
        // 床面 (y=0) を外端まで隙間なく這う接地スカート
        { tx: 0.42, y0: -1.4, y1: -2.0, rx0: 3.9, rx1: 8.0, ry0: 2.0, ry1: 3.7, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.14, cOy: -0.46, cDelay: 0.20 },
        { tx: 0.76, y0: -1.6, y1: -2.4, rx0: 4.6, rx1: 9.4, ry0: 2.3, ry1: 4.4, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.12, cOy: -0.46, cDelay: 0.25 },
        { tx: 1.08, y0: -1.5, y1: -2.3, rx0: 3.8, rx1: 7.9, ry0: 2.0, ry1: 3.9, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx:  0.16, cOy: -0.40, cDelay: 0.28 },
        // 中腹〜外寄りで高く立ち昇る非対称メインクレスト
        { tx: 0.84, y0: -3.0, y1: -7.6, rx0: 4.0, rx1: 8.2, ry0: 2.5, ry1: 5.3, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.36, cOy: -0.20, cDelay: 0.25 },
        { tx: 1.06, y0: -2.8, y1: -6.2, rx0: 3.0, rx1: 6.2, ry0: 2.1, ry1: 4.4, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.32, cOy: -0.18, cDelay: 0.30 },
        { tx: 0.58, y0: -2.4, y1: -5.4, rx0: 2.8, rx1: 5.8, ry0: 1.9, ry1: 3.9, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.26, cOy: -0.24, cDelay: 0.22 },
      ],
    },
    // 右内追いウィスプ (dir = +1)
    {
      dir: 1,
      xStart: 2.8,
      dxEnd: 20.5,
      shear: 0.26,
      life: 0.385,
      delay: 0.036,
      alphaPeak: 0.62,
      ph: R.range(0, TAU),
      lobes: [
        { tx: 0.65, y0: -1.3, y1: -2.0, rx0: 3.0, rx1: 6.2, ry0: 1.8, ry1: 3.4, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.16, cOy: -0.42, cDelay: 0.18 },
        { tx: 1.08, y0: -2.4, y1: -5.8, rx0: 2.8, rx1: 5.8, ry0: 2.0, ry1: 4.0, ph1: R.range(0, TAU), ph2: R.range(0, TAU), cOx: -0.32, cOy: -0.22, cDelay: 0.24 },
      ],
    },
  ];
}

const CLOUD_L_COLS = [
  rgb(14, 14, 18),    // L≈0.056 -> RAMP[0]: 接地最暗影 (#020308 / #1a1821)
  rgb(56, 56, 64),    // L≈0.223 -> RAMP[1]: 下腹の影 (#3c4a6a / #690612)
  rgb(112, 112, 120), // L≈0.443 -> RAMP[2]: 土煙の中間ボディ (#5a8ac0 / #8d0e1c)
  rgb(154, 154, 164), // L≈0.608 -> 6段ketsuteiでRAMP[3](#af1d2d 紅)・5段で中間明部
  rgb(204, 204, 214), // L≈0.804 -> 上縁ハイライト (#b8d0ec / #f0d68a / #c4b7f0 淡紫銀!)
  rgb(250, 250, 255), // L≈0.982 -> 着弾直後の閃光リム (#ffffff / #e4def9)
];

function drawDitherCloudBanks(p, banks, t) {
  const [cDeep, cShade, cBody, cUpper, cLit, cHot] = CLOUD_L_COLS;
  for (const bk of banks) {
    const age = t - bk.delay;
    if (age <= 0 || age >= bk.life) continue;
    const u = age / bk.life;
    const tr = ease.outCubic(u);
    const sw = ease.outQuad(clamp(u / 0.44));
    const envA = bk.alphaPeak * clamp(u / 0.08) * Math.pow(1 - smooth(0.24, 1.0, u), 0.90);
    if (envA <= 0.05) continue;

    const cur = bk.lobes.map((L) => {
      const lx = bk.xStart + bk.dxEnd * tr * L.tx;
      const ly = L.y0 + (L.y1 - L.y0) * tr;
      const rx = L.rx0 + (L.rx1 - L.rx0) * sw;
      const ry = L.ry0 + (L.ry1 - L.ry0) * sw;
      const cu = clamp((u - L.cDelay) / (1 - L.cDelay));
      const crx = cu > 0 ? rx * 0.85 * ease.inQuad(cu) : 0;
      const cry = cu > 0 ? ry * 0.80 * ease.inQuad(cu) : 0;
      const cx = lx + bk.dir * L.cOx * rx;
      const cy = ly + L.cOy * ry;
      return { lx, ly, rx, ry, ph1: L.ph1, ph2: L.ph2, crx, cry, cx, cy };
    });

    let x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = 1.6;
    for (const c of cur) {
      x0 = Math.min(x0, c.lx - c.rx * 1.48 - 3);
      x1 = Math.max(x1, c.lx + c.rx * 1.48 + 3);
      y0 = Math.min(y0, c.ly - c.ry * 1.48 - 2);
    }

    const erode = smooth(0.28, 0.98, u);
    const phShift = bk.ph + tr * 2.0;

    p.shade(x0, y0, x1, y1, (x, y, out) => {
      if (y > 1.3) return;
      const groundClip = y > 0.2 ? clamp(1 - (y - 0.2) / 1.15) : 1;
      const xs = x + bk.dir * Math.max(0, -y) * bk.shear * (0.35 + 0.65 * tr);

      let field = -1;
      let litScore = 0;
      for (let i = 0; i < cur.length; i++) {
        const c = cur[i];
        const nx = (xs - c.lx) / c.rx;
        const ny = (y - c.ly) / c.ry;
        const d0 = Math.hypot(nx, ny);
        if (d0 > 1.46) continue;
        const ang = Math.atan2(ny, nx);
        const scallop = 1 + 0.23 * Math.sin(3 * ang + c.ph1) + 0.16 * Math.sin(5 * ang + c.ph2) + 0.10 * Math.sin(9 * ang - c.ph1 * 0.7);
        const v = 1 - d0 / scallop;
        if (v > field) {
          field = v;
          litScore = -ny * 0.72 + (nx * -bk.dir) * 0.34;
        }
      }
      if (field <= 0) return;

      // 上・内腹のみをカール中抜きし、床際 (y > -1.4) は保護して接地ラインを保つ
      let carved = 0;
      if (y < -1.2) {
        const floorProtect = clamp((-1.2 - y) / 1.8);
        for (let i = 0; i < cur.length; i++) {
          const c = cur[i];
          if (c.crx <= 0.15) continue;
          const cd = Math.hypot((xs - c.cx) / c.crx, (y - c.cy) / c.cry);
          if (cd < 1.0) carved = Math.max(carved, (1 - cd) * 1.18 * floorProtect);
        }
      }

      const tb = cloudTurb(x, y, phShift);
      const clump = cloudTurb(x * 1.55 + 11, y * 1.65 - 7, phShift * 1.35);
      // 消え際に均一な格子パッチにならないよう、大小2スケールの乱流塊でちぎれさせる
      const density = (field - carved * 0.78 - erode * (0.66 - tb * 0.52 - clump * 0.42)) * groundClip;
      if (density <= 0.03) return;

      const a = clamp(envA * smooth(0.0, 0.46, density) * (0.64 + 0.40 * tb), 0, 0.80);
      if (a <= 0.055) return;

      if (u < 0.18 && litScore > 0.38 && density > 0.24) out.c = cHot;
      else if (litScore > 0.22) out.c = cLit;
      else if (litScore > -0.04 && y < -1.8) out.c = cUpper;
      else if (y > -0.95 || litScore < -0.38) out.c = cDeep;
      else if (y > -2.0 || litScore < -0.16) out.c = cShade;
      else out.c = cBody;
      out.a = a;
    });
  }
}

export function create(o) {
  const C = fit(o.palette, 7), st = stone(o.stone), R = new Rng(o.seed), floor = () => 0, sm = !!o.smear, D = sm ? 0.47 : meta.duration;
  const back = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[6], C[5], C[4]] });
  const front = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[6], C[5], C[4]] });
  const bits = new Bits({ ground: floor }), cracks = makeCracks(R, sm ? 7 : 6, sm ? { len: [10, 24], dive: 0.62, maxY: 12, forks: 0.45, x0: [2, 6] } : { len: [8, 20], dive: 0.7, maxY: 12, forks: 0.4, x0: [2, 6] });
  const DUST = mix(st.dust, C[4], 0.42), LIT = mix(DUST, WHITE, 0.38), DUST_RING_SM = rgb(146, 146, 156);
  const PH = R.range(0, TAU);
  const cloudBanks = sm ? makeDitherCloudBanks(R) : null;

  if (sm) {
    for (let i = 0; i < 10; i++) {
      const s = i % 2 ? 1 : -1;
      const a = s > 0 ? -R.range(0.06, 0.46) : Math.PI + R.range(0.06, 0.46);
      const sp = R.range(135, 255);
      front.spawn(P.SPARK, s * R.range(1, 5), -0.5, Math.cos(a) * sp, Math.sin(a) * sp, R.range(0.09, 0.18), WHITE, 1, R.range(0, 0.018));
    }
  } else {
    const ring = (n, v0, v1, size, delay, life = [0.45, 0.8]) => {
      for (let i = 0; i < n; i++) {
        const g = (i / n) * TAU + R.range(-0.1, 0.1), v = R.range(v0, v1), far = Math.sin(g) < 0;
        (far ? back : front).spawn(P.DUST, Math.cos(g) * 4, Math.sin(g) * 0.7 - 1, Math.cos(g) * v, Math.sin(g) * v * 0.16 - R.range(2, 10), R.range(life[0], life[1]), R.chance(0.45) ? LIT : DUST, R.range(size[0], size[1]), delay + R.range(0, 0.03));
      }
    };
    ring(20, 140, 190, [2.2, 3.4], 0.01);
    ring(18, 70, 110, [3.4, 5.4], 0.12);
    for (let i = 0; i < 12; i++) {
      const s = R.sign(), up = i < 6;
      (i % 2 ? front : back).spawn(P.DUST, s * R.range(2, 10), -R.range(1, 4), s * R.range(10, 35) * (up ? 0.6 : 1), -(up ? R.range(25, 60) : R.range(4, 12)), R.range(0.55, 0.9), R.chance(0.5) ? LIT : DUST, R.range(3, 5), R.range(0.02, 0.1));
    }
    for (let i = 0; i < 12; i++) {
      const s = R.sign(), v = R.range(50, 130);
      bits.add({ kind: B.CHUNK, x: s * R.range(3, 8), y: -1, vx: s * v, vy: -R.range(140, 230), g: 1, drag: 0.5, bounce: 0.55, life: R.range(1, 1.45), a: R.range(0, TAU), va: s * R.range(8, 16), s: R.chance(0.3) ? 2 : 1, pts: rockShape(R) });
    }
    for (let i = 0; i < 24; i++) {
      const s = R.sign(), a = -Math.PI / 2 + s * R.range(0.3, 1.2), v = R.range(60, 170);
      front.spawn(P.GRIT, s * R.range(2, 7), -1, Math.cos(a) * v, Math.sin(a) * v, R.range(0.6, 1.1), R.pick([st.light, st.body, st.lip]), R.chance(0.3) ? 2 : 1);
    }
  }

  let t = 0;
  const ringSpec = sm
    ? [[0.008, 0.26, 54, 4.0, 0.70, 1], [0.050, 0.36, 38, 4.6, 0.60, 0]]
    : [[0.01, 0.45, 58, 4.5, 0.75, 1], [0.12, 0.85, 42, 6, 0.8, 0]];
  const rings = (p, far) => {
    for (const [t0, dur, r1, w, k0, edge] of ringSpec) {
      const g = (t - t0) / dur;
      if (g <= 0 || g >= 1) continue;
      const r = 6 + r1 * ease.outCubic(g);
      if (sm) {
        dustRing(p, 0, 0, r, w * (1 + 0.5 * g), k0 * (1 - g * g), DUST_RING_SM, { sy: 0.18, ph: PH + edge * 2.1, brk: Math.max(0, g * 1.25 - 0.22), half: far ? -1 : 1 });
        if (edge && g < 0.72) band(p, 0, 0.5, r + 2, 0.19, Math.max(1, 2.5 * (1 - g)), 1.05 - g / 0.72, [CLOUD_L_COLS[1], CLOUD_L_COLS[3], CLOUD_L_COLS[4], WHITE], (a) => (Math.sin(a) < 0) === far);
      } else {
        dustRing(p, 0, 0, r, w * (1 + 0.5 * g), k0 * (1 - g * g), DUST, { sy: 0.18, ph: PH + edge * 2.1, brk: Math.max(0, g * 1.2 - 0.25), half: far ? -1 : 1 });
        if (edge && g < 0.75) band(p, 0, 0.5, r + 2, 0.2, Math.max(1, 2.4 * (1 - g)), 1.05 - g / 0.75, [st.body, st.light, LIT, WHITE], (a) => (Math.sin(a) < 0) === far);
      }
    }
  };

  return {
    update(dt) {
      t += dt;
      if (!sm) {
        for (const b of bits.list) b.pvy = b.vy;
        bits.update(dt);
        for (const b of bits.list)
          if (b.pvy > 80 && b.vy <= 0) {
            front.spawn(P.DUST, b.x, -0.5, R.sign() * R.range(6, 20), -R.range(2, 10), R.range(0.25, 0.45), DUST, R.range(1, 1.8));
            b.pvy = 0;
          }
      }
      back.update(dt);
      front.update(dt);
    },
    drawBack(p) {
      if (sm) {
        if (t > D) return;
        const f = clamp((t - 0.22) / (D - 0.24));
        if (f < 0.88) dent(p, st, 1 - f / 0.88, f > 0);
        if (f > 0 && f < 0.92) drawCracksDotFade(p, cracks, (c) => c.len * ease.outCubic(clamp((t - c.t0) / 0.065)), SOOT, CLOUD_L_COLS[3], f / 0.92);
        else if (f <= 0) drawCracksCrisp(p, cracks, (c) => c.len * ease.outCubic(clamp((t - c.t0) / 0.065)), SOOT, CLOUD_L_COLS[4]);
        rings(p, true);
        back.draw(p);
        return;
      }
      const fade = 1 - smooth(D - 0.5, D - 0.1, t);
      dent(p, st, fade);
      drawCracks(p, cracks, (c) => c.len * ease.outCubic(clamp((t - c.t0) / 0.08)), () => 0, [WHITE, WHITE, WHITE, WHITE], SOOT, st.light, fade);
      rings(p, true);
      back.draw(p);
    },
    draw(p) {
      if (sm) {
        if (t > D) return;
        rings(p, false);
        drawDitherCloudBanks(p, cloudBanks, t);
        front.draw(p);
        if (t < 0.036) {
          p.shade(-22, -2.5, 22, 2.5, (x, y, out) => {
            const nx = Math.abs(x) / 22;
            if (nx >= 1) return;
            const wy = 2.1 * Math.pow(1 - nx, 1.35);
            const ny = Math.abs(y) / Math.max(0.25, wy);
            if (ny >= 1) return;
            out.c = ny < 0.45 && nx < 0.65 ? WHITE : CLOUD_L_COLS[4];
            out.a = ny < 0.6 ? 1 : 0.72;
          });
        } else if (t < 0.070) {
          const k = 1 - (t - 0.036) / 0.034;
          for (let x = -24; x <= 24; x++) {
            const q = 1 - Math.abs(x) / 25;
            if (q > 0) p.dot(x, 0, Math.abs(x) < 10 ? WHITE : CLOUD_L_COLS[4], q * k);
          }
        }
        return;
      }
      rings(p, false);
      front.draw(p);
      for (const b of bits.list) rock(p, b, st);
      if (t < 0.035) p.ellipse(0, 0, 15, 2.5, (d) => (d > 0.55 ? WHITE : C[6]));
      else if (t < 0.07) for (let x = -22; x <= 22; x++) p.dot(x, 0, Math.abs(x) < 10 ? WHITE : C[5], 1 - Math.abs(x) / 24);
      if (t < 0.12) p.glowLine(-20, 0, 20, 0, 8, C[6], 0.45 * (1 - t / 0.12));
    },
  };
}
