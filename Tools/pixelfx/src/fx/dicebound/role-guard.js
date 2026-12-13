// DICE BOUND 戦闘ダイス役 5: 〈守り・対〉(大型水色ドーンブリンガー盾＋八角ルーン枠＋16本収束リボン＋スピンドル閃光＆2連相似パルス)
//                            〈守り・揃〉(極大水色ドーンブリンガー盾＋外側へガン×5連の多層要塞展開＋縦光柱＋床衝撃波＋全画面グリント)
// Faithful port of drawShieldBastion, octagonal rune frame, converging ribbons, anchor pillar & spindle star from
// dicebound/legend-dawnbringer.js (MIT License, Hugo Duprez), mapped cleanly to 6-step 'guardaqua' ramp. ZERO sine wobble!
import { Particles, Bits, Lights, P, B, Rng, hex, sparkle, clamp, ease, TAU, WHITE } from "../../core/index.js";
import { floorRing } from "../arcane/_lib.js";
import { glint } from "../pickups/_lib.js";

export const meta = {
  name: "Role 5 Grand Aqua Dawnbringer Guard (DICE BOUND)",
  desc: "Pair: grand aqua-blue Dawnbringer heater shield with rotating octagonal rune frame, 16 converging ribbons, floor sanctuary ring, crystal spindle flare, and double similarity shield pulses. Triple: monumental 5-beat outward fortress slam ('gan! gan! gan! gan! BOOM!') bolting 5 nested luminous aqua shield walls with vertical light anchor, dual floor shockwaves, and sparkling crystal bursts.",
  tags: ["dicebound", "role", "guard", "shield", "dawnbringer", "aqua", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 1.50,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#0c1e34", "#1b4e7a", "#3898cc", "#7ed4f4", "#d6f6ff", "#ffffff"],
    triple: false,
    seed: 55,
  },
};

// Exact luminance-centered steps for 6-step 'guardaqua' ramp in lab/lcd_frames.mjs
const G0 = hex("#081424"); // step 0 #0c1e34 深蒼
const G1 = hex("#163d66"); // step 1 #1b4e7a 青鋼
const G2 = hex("#2f82b8"); // step 2 #3898cc 水色 (主色)
const G3 = hex("#62b8e0"); // step 3 #7ed4f4 明水色
const G4 = hex("#b6ebff"); // step 4 #d6f6ff 氷白
const G5 = WHITE;          // step 5 #ffffff 白芯

const CY = -42; // Screen y=162
const SHIELD_VERTS = [
  [0, -1.04],
  [0.84, -0.76],
  [0.76, 0.14],
  [0.0, 1.06],
  [-0.76, 0.14],
  [-0.84, -0.76],
];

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

// Sharp Dawnbringer spindle star flare (ported from legend-dawnbringer.js:55-67 — zero muddy radial glow!)
function drawSpindleStar(p, cx, cy, rx, ry, k) {
  if (rx < 2 || k <= 0.02) return;
  p.shade(cx - rx - 2, cy - ry - 2, cx + rx + 2, cy + ry + 2, (x, y, out) => {
    const nx = Math.abs(x - cx) / rx, ny = Math.abs(y - cy) / ry;
    const q = Math.pow(nx, 0.68) + Math.pow(ny, 0.72);
    if (q > 1) return;
    out.c = q < 0.34 ? G5 : q < 0.62 ? G4 : q < 0.84 ? G3 : G2;
    out.a = k * (q < 0.75 ? 1 : (1 - q) / 0.25);
  });
  p.line(cx - rx * 1.45, cy, cx + rx * 1.45, cy, G5, 0.96 * k);
  p.line(cx - rx * 1.15, cy - 1, cx + rx * 1.15, cy - 1, G4, 0.75 * k);
  p.line(cx - rx * 1.15, cy + 1, cx + rx * 1.15, cy + 1, G3, 0.75 * k);
  p.line(cx, cy - ry * 1.35, cx, cy + ry * 1.05, G4, 0.90 * k);
  p.glowLine(cx - rx * 0.95, cy, cx + rx * 0.95, cy, 4.0, G3, 0.24 * k);
}

// Verbatim legend-dawnbringer.js drawShieldBastion mapped to aqua-blue!
function drawDawnbringerCore(p, cy, S, u, flash, alpha, isBig) {
  if (S < 4 || alpha <= 0.04) return;
  const pts = SHIELD_VERTS.map(([vx, vy]) => [vx * S, cy + vy * S]);
  const dawnLineY = (cy + S * 1.06) - (S * 2.12) * Math.pow(clamp(u), 1.05);

  p.shade(-S * 0.92, cy - S * 1.10, S * 0.92, cy + S * 1.12, (x, y, out) => {
    const dEdge = polyEdgeDist(pts, x, y);
    if (dEdge < 0) return;

    if (flash) {
      out.c = dEdge < 2.6 ? G5 : G4;
      out.a = (dEdge < 5.5 ? 0.96 : 0.72) * alpha;
      return;
    }

    const crossV = Math.abs(x) < (isBig ? 2.4 : 1.9);
    const crossH = Math.abs(y - (cy - S * 0.16)) < (isBig ? 2.0 : 1.7) && Math.abs(x) < S * 0.74;
    const saltire = Math.abs(Math.abs(x) * 0.92 - Math.abs(y - (cy - S * 0.12)) * 0.78) < 1.35 && dEdge > 4;
    const sunRisen = y >= dawnLineY;
    const upperLeftSpec = (x * -0.7 + (y - cy) * -0.7) > S * 0.26;

    if (dEdge < 2.5) {
      out.c = (u > 0.72 || upperLeftSpec) ? G5 : sunRisen ? G4 : G2;
      out.a = 0.98 * alpha;
    } else if (dEdge < 5.2) {
      out.c = sunRisen ? (u > 0.58 ? G3 : G2) : (upperLeftSpec ? G3 : G1);
      out.a = 0.86 * alpha;
    } else if (crossV || crossH) {
      out.c = u > 0.65 ? G5 : sunRisen ? G4 : G3;
      out.a = 0.96 * alpha;
    } else if (saltire) {
      out.c = sunRisen ? G3 : G2;
      out.a = 0.74 * alpha;
    } else {
      const qCheck = (x < 0 && y < cy - S * 0.16) || (x >= 0 && y >= cy - S * 0.16);
      if (sunRisen && u > 0.30) {
        out.c = (y > cy + S * 0.35 && u > 0.65) ? G3 : qCheck ? G2 : G1;
        out.a = (0.36 + 0.16 * u) * alpha;
      } else {
        out.c = qCheck ? G2 : G1;
        out.a = (0.32 + 0.14 * u) * alpha;
      }
    }
  });

  // Sharp luminous outer contour (NO dark black rim)
  for (let i = 0; i < pts.length; i++) {
    const [ax, ay] = pts[i], [bx, by] = pts[(i + 1) % pts.length];
    const specSide = i === 5 || i === 0;
    p.line(ax, ay, bx, by, flash ? G5 : (specSide ? G5 : G4), 0.98 * alpha);
    p.glowLine(ax, ay, bx, by, 4.5, G2, 0.26 * alpha);
  }

  // Large central diamond boss (br = 6..7)
  const br = isBig ? 7 : 6;
  const byC = cy - S * 0.16;
  for (let dy = -br; dy <= br; dy++) {
    const sp = br - Math.abs(dy);
    for (let dx = -sp; dx <= sp; dx++) {
      const manh = Math.abs(dx) + Math.abs(dy);
      p.dot(dx, byC + dy, (flash || manh <= 1) ? G5 : manh >= br - 1 ? G4 : G3, 0.98 * alpha);
    }
  }
}

// Luminous NO-black-rim outer Dawnbringer energy shield shell with bright crystal bevel & glowing vertex studs!
function drawLuminousOuterShell(p, cy, S, flash, alpha, layerIdx) {
  if (S < 6 || alpha <= 0.04) return;
  const pts = SHIELD_VERTS.map(([vx, vy]) => [vx * S, cy + vy * S]);
  const bandW = 5.0 + layerIdx * 0.4;

  p.shade(-S * 0.92, cy - S * 1.10, S * 0.92, cy + S * 1.12, (x, y, out) => {
    const dEdge = polyEdgeDist(pts, x, y);
    if (dEdge < 0 || dEdge > bandW) return;
    const upperLeft = (-x * 0.7 - (y - cy) * 0.7) > S * 0.16;
    if (flash) {
      out.c = dEdge < 2.6 ? G5 : G4;
      out.a = 0.96 * alpha;
      return;
    }
    if (dEdge < 2.0) {
      out.c = upperLeft ? G5 : (layerIdx >= 2 ? G4 : G3);
      out.a = 0.96 * alpha;
    } else if (dEdge < 3.6) {
      out.c = upperLeft ? G4 : G3;
      out.a = 0.72 * alpha;
    } else {
      out.c = G2;
      out.a = 0.44 * alpha;
    }
  });

  for (let i = 0; i < pts.length; i++) {
    const [ax, ay] = pts[i], [bx, by] = pts[(i + 1) % pts.length];
    const spec = i === 5 || i === 0;
    p.line(ax, ay, bx, by, flash ? G5 : (spec ? G5 : G4), 0.98 * alpha);
    p.glowLine(ax, ay, bx, by, 4.0, G2, 0.22 * alpha);
    // Bright diamond corner rivet stud
    p.px(ax, ay, G5);
    for (const [dx, dy] of [[-1, 0], [1, 0], [0, -1], [0, 1]]) p.dot(ax + dx, ay + dy, G4, 0.95 * alpha);
    if (layerIdx >= 1) {
      for (const [dx, dy] of [[-2, 0], [2, 0], [0, -2], [0, 2]]) p.dot(ax + dx, ay + dy, G3, 0.80 * alpha);
    }
  }
}

// Rotating Octagonal Dawnbringer Rune Frame (legend-dawnbringer.js:103-125!)
function drawOctagonalRuneFrame(p, cy, rad, rot, alpha, hot) {
  if (rad < 10 || alpha <= 0.04) return;
  const octPts = Array.from({ length: 8 }, (_, i) => {
    const a = -Math.PI / 2 + (i * TAU) / 8 + rot;
    return [Math.cos(a) * rad * 1.12, cy + Math.sin(a) * rad * 0.92];
  });
  const segCol = hot ? G4 : G3;
  const tipCol = hot ? G5 : G4;
  for (let i = 0; i < 8; i++) {
    const [ax, ay] = octPts[i], [bx, by] = octPts[(i + 1) % 8];
    const mx0 = ax + (bx - ax) * 0.34, my0 = ay + (by - ay) * 0.34;
    const mx1 = ax + (bx - ax) * 0.66, my1 = ay + (by - ay) * 0.66;
    p.line(ax, ay, mx0, my0, segCol, 0.90 * alpha);
    p.line(mx1, my1, bx, by, segCol, 0.90 * alpha);
    p.px(ax, ay, tipCol);
    for (const [dx, dy] of [[-1, 0], [1, 0], [0, -1], [0, 1]]) p.dot(ax + dx, ay + dy, G3, 0.88 * alpha);
  }
}

export function create(o) {
  const R = new Rng(o.seed), TR = !!o.triple, floor = () => 18;
  const ps = new Particles({ rng: R, ground: floor, sparks: [G5, G4, G3, G2] });
  const bits = new Bits({ ground: floor }), lights = new Lights();

  // Pair: Grand Dawnbringer shield (S=54) + 16 converging ribbons + octagonal rune lock + spindle flare + double pulses!
  // Triple: Monumental 5-beat outward fortress cascade ("GAN! GAN! GAN! GAN! BOOM!", S = 42 -> 54 -> 66 -> 78 -> 90)!
  const beats = TR
    ? [
        { t0: 0.04, S: 42, core: true },
        { t0: 0.20, S: 54, core: false },
        { t0: 0.36, S: 66, core: false },
        { t0: 0.52, S: 78, core: false },
        { t0: 0.68, S: 90, core: false },
      ]
    : [
        { t0: 0.04, S: 54, core: true },
      ];
  const fired = new Array(beats.length).fill(false);

  // Sparkling crystal diamond glints scattered around the fortress
  const glints = Array.from({ length: TR ? 24 : 12 }, (_, i) => {
    const a = (i / (TR ? 24 : 12)) * TAU + R.range(-0.18, 0.18);
    const rr = R.range(TR ? 58 : 48, TR ? 158 : 108);
    return {
      x: Math.cos(a) * rr * 1.15,
      y: CY + Math.sin(a) * rr * 0.78,
      t0: (TR ? 0.16 : 0.20) + (i / (TR ? 24 : 12)) * (TR ? 0.74 : 0.52),
      life: R.range(0.28, 0.48),
      sz: TR ? (i % 3 === 0 ? 6 : 4) : (i % 3 === 0 ? 5 : 3),
    };
  });

  let t = 0, climaxDone = false;
  const tClimax = TR ? 0.72 : 0.32;

  return {
    update(dt) {
      t += dt;
      beats.forEach((bt, idx) => {
        if (!fired[idx] && t >= bt.t0 + 0.04) {
          fired[idx] = true;
          const R_rim = bt.S * 0.80;
          lights.add(0, CY, 26 + idx * 7, G3, 0.32, 0.14);
          // Heavy radial crystal-spark burst off the entire perimeter on EVERY slam!
          const nSp = TR ? (20 + idx * 6) : 34;
          for (let i = 0; i < nSp; i++) {
            const a = (i / nSp) * TAU + R.range(-0.12, 0.12);
            const sp = R.range(95, 205 + idx * 26);
            ps.spawn(P.SPARK, Math.cos(a) * R_rim, CY + Math.sin(a) * R_rim, Math.cos(a) * sp, Math.sin(a) * sp - 12, R.range(0.22, 0.54));
          }
          for (let i = 0; i < (TR ? 8 : 12); i++) {
            const a = R.range(0, TAU), sp = R.range(52, 145);
            ps.spawn(P.STAR, Math.cos(a) * R_rim * 0.8, CY + Math.sin(a) * R_rim * 0.8, Math.cos(a) * sp, Math.sin(a) * sp - 18, R.range(0.35, 0.72), R.pick([G5, G4, G3]), R.range(1.2, 2.4));
          }
        }
      });
      if (!climaxDone && t >= tClimax) {
        climaxDone = true;
        lights.add(0, CY, TR ? 48 : 34, G5, TR ? 0.42 : 0.34, 0.18);
        // Crystal diamond shards bursting outward on final fortress lock!
        for (let i = 0; i < (TR ? 22 : 10); i++) {
          const a = R.range(0, TAU), sp = R.range(68, TR ? 195 : 135);
          bits.add({
            kind: B.SHARD, x: Math.cos(a) * 24, y: CY + Math.sin(a) * 24,
            vx: Math.cos(a) * sp, vy: Math.sin(a) * sp - 34,
            g: 0.65, drag: 0.42, bounce: 0.40,
            life: R.range(0.45, 0.82), a: R.range(0, TAU), va: R.range(-15, 15),
            s: R.range(1.5, 2.8), c: R.pick([G5, G4, G3]),
          });
        }
      }
      ps.update(dt); bits.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= meta.duration) return;
      const outK = t < 1.15 ? 1 : clamp(1 - (t - 1.15) / 0.35);

      // 1) Perspective Ground Sanctuary Rings expanding from beneath the shield!
      const floorWaves = TR ? [0.06, 0.38, 0.70] : [0.06, 0.30];
      for (const fw of floorWaves) {
        const u = (t - fw) / 0.56;
        if (u <= 0 || u >= 1) continue;
        const rr = 22 + (TR ? 195 : 132) * ease.outCubic(u);
        floorRing(p, 0, 14, rr, 0.26, u < 0.28 ? G5 : G3, (1 - u) * 0.92 * outK);
        floorRing(p, 0, 14, rr * 0.82, 0.26, G2, (1 - u) * 0.68 * outK);
      }

      // 2) Vertical Dawnbringer Light Anchor Beam piercing shield axis (Triple: grand sky-to-floor pillar; Pair: crisp anchor!)
      if (t >= 0.08 && t < 1.18) {
        const bk = clamp((t - 0.08) / 0.14) * clamp((1.18 - t) / 0.28);
        const halfW = TR ? 10 * bk : 5 * bk;
        p.shade(-halfW - 1, TR ? -204 : CY - 92, halfW + 1, 24, (x, y, out) => {
          const q = Math.abs(x) / Math.max(1, halfW);
          if (q > 1) return;
          const a = (1 - q * q) * (TR ? 0.42 : 0.28) * bk;
          if (a < 0.06) return;
          out.c = q < 0.28 ? G5 : q < 0.62 ? G4 : G3;
          out.a = a;
        });
        p.line(0, TR ? -204 : CY - 82, 0, 20, G5, 0.85 * bk);
      }

      // 3) Rotating Octagonal Dawnbringer Rune Frame contracting & locking around the shield!
      if (t < 1.18) {
        const ru = clamp(t / (TR ? 0.68 : 0.34));
        const octR = TR ? (132 - 34 * ease.outCubic(ru)) : (104 - 38 * ease.inQuad(ru));
        drawOctagonalRuneFrame(p, CY, octR, ru * (TR ? 0.55 : 0.32), clamp(t / 0.10) * outK * 0.92, t >= tClimax - 0.04);
      }

      // 4) Converging Tapered Aqua-Light Ribbons pouring in from all directions!
      const tRibEnd = TR ? 0.64 : 0.38;
      if (t < tRibEnd) {
        const fu = clamp(t / tRibEnd);
        const S_ref = beats[0].S;
        const nRib = TR ? 20 : 16;
        for (let i = 0; i < nRib; i++) {
          const a = (i / nRib) * TAU + Math.PI / nRib + (i % 2 ? 0.06 : -0.06);
          const d1 = S_ref * (2.25 - 1.58 * ease.inQuad(fu));
          const d0 = d1 + (i % 2 ? 22 : 34) + 14 * (1 - fu);
          const x0 = Math.cos(a) * d0, y0 = CY + Math.sin(a) * d0 * 0.88;
          const x1 = Math.cos(a) * d1, y1 = CY + Math.sin(a) * d1 * 0.88;
          const xm = (x0 + x1) * 0.5, ym = (y0 + y1) * 0.5;
          p.line(x0, y0, xm, ym, fu > 0.45 ? G3 : G2, (0.78 + 0.22 * fu) * outK);
          p.line(xm, ym, x1, y1, fu > 0.50 ? G5 : G4, (0.92 + 0.08 * fu) * outK);
          p.dot(x1, y1, G5, outK);
        }
      }

      // 5) Core Dawnbringer Shield + Hard Outward "GAN! GAN! GAN!" Luminous Shield Shells (ZERO sine wobble!)
      for (let i = 0; i < beats.length; i++) {
        const bt = beats[i];
        const age = t - bt.t0;
        if (age < 0) continue;

        let scK;
        if (age < 0.055) {
          scK = 0.72 + 0.36 * ease.outCubic(age / 0.055);
        } else if (age < 0.11) {
          scK = 1.08 - 0.08 * ease.outQuad((age - 0.055) / 0.055);
        } else {
          scK = 1.0;
        }
        const flash = age >= 0.02 && age < 0.075;
        const S = bt.S * scK;

        if (bt.core) {
          const chargeU = clamp(age / (TR ? 0.62 : 0.34));
          drawDawnbringerCore(p, CY, S, chargeU, flash, outK, TR);
        } else {
          drawLuminousOuterShell(p, CY, S, flash, outK * 0.96, i - 1);
        }

        if (age >= 0.03 && age < 0.16) {
          const ku = (age - 0.03) / 0.13;
          sparkle(p, 0, CY - S * 0.16, (16 + i * 3) * (1 - ku), G5, G3, 0.32);
        }
      }

      // 6) Pair: Double similarity heater-shield shock pulses expanding wide!
      if (!TR) {
        for (const tp of [0.28, 0.44]) {
          const wu = (t - tp) / 0.44;
          if (wu <= 0 || wu >= 1) continue;
          const pS = beats[0].S * (0.98 + 0.85 * ease.outCubic(wu));
          const pPts = SHIELD_VERTS.map(([vx, vy]) => [vx * pS, CY + vy * pS]);
          for (let i = 0; i < pPts.length; i++) {
            const [ax, ay] = pPts[i], [bx, by] = pPts[(i + 1) % pPts.length];
            p.line(ax, ay, bx, by, wu < 0.32 ? G5 : G3, (1 - wu) * 0.92 * outK);
          }
        }
      }

      // 7) Blazing Crystal Spindle Star Flare at climax lock-in!
      if (t >= tClimax && t < tClimax + 0.38) {
        const su = (t - tClimax) / 0.38;
        const k = 1 - su;
        drawSpindleStar(p, 0, CY - beats[0].S * 0.16, (TR ? 84 : 52) * k, (TR ? 32 : 20) * k, k);
      }

      // 8) Scattered sparkling aqua-diamond glints across the arena
      for (const g of glints) {
        const age = t - g.t0;
        if (age <= 0 || age >= g.life) continue;
        const u = age / g.life;
        glint(p, g.x, g.y, Math.max(1, Math.round(g.sz * Math.sin(u * Math.PI))), u < 0.45 ? G5 : G4, 0.34 * Math.sin(u * Math.PI));
      }

      bits.draw(p); ps.draw(p); lights.draw(p);
    },
  };
}
