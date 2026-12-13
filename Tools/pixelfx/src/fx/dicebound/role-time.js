// DICE BOUND 戦闘ダイス役 6: 〈時間・対〉(ヴェスカ時計造形・色違い真鍮×碧砂) / 〈時間・揃〉(長尺・ローマ数字 I〜XII が時計へ螺旋吸引)
// Clock dial & vortex orb directly import dicebound/vesca-charge.js (MIT License, Hugo Duprez / DICE BOUND).
import { Particles, Lights, P, Rng, FONTS, fit, sparkle, clamp, smooth, ease, TAU, WHITE } from "../../core/index.js";
import { clock, orb, NOON } from "./vesca-charge.js";

export const meta = {
  name: "Role 6 Time Rewind Clock (DICE BOUND)",
  desc: "Pair: Vesca-style antique clock dial & swirling time-vortex re-colored in brass and patina teal, hands rewinding smoothly. Triple: extended dramatic sequence where all 12 Roman numerals (I..XII) orbit and spiral inward into the clock heart with gold-teal stardust.",
  tags: ["dicebound", "role", "time", "clock", "screen", "one-shot"],
  size: [480, 270],
  origin: [240, 204],
  duration: 2.0,
  loop: false,
  fps: 24,
  bg: "dark",
  options: {
    palette: ["#0d2022", "#1a4240", "#265854", "#54a892", "#9ec98a", "#d8b45c", "#f6e8b2", "#ffffff"],
    triple: false,
    seed: 66,
  },
};

const CY = -44; // Foreground Vesca-style antique brass-teal clock centered cleanly over enemy!
const ROMANS = ["XII", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI"];

function drawMiniText(p, str, cx, cy, col, outlineCol = null, alpha = 1, sc = 2) {
  if (alpha <= 0.04) return;
  const F = FONTS.mini;
  let w = 0;
  for (const ch of str) { const g = F.glyphs[ch]; if (g) w += (g.w + 1) * sc; }
  w = Math.max(1, w - sc);
  // Snap glyph grid to even 2x2 LCD cell coordinates and draw via p.rect (NOT p.dot)
  // so Sharp SSAA 1:1 preserves crisp 1-dot gaps between I/II/III/VIII strokes!
  let x = Math.round((cx - w / 2) / sc) * sc;
  const y0 = Math.round((cy - (F.h * sc) / 2) / sc) * sc;
  for (const ch of str) {
    const g = F.glyphs[ch];
    if (!g) continue;
    if (outlineCol !== null) {
      for (let r = 0; r < F.h; r++)
        for (let c = 0; c < g.w; c++)
          if (g.rows[r][c]) {
            p.rect(x + c * sc - sc, y0 + r * sc - sc, sc * 3, sc * 3, outlineCol, alpha * 0.92);
          }
    }
    for (let r = 0; r < F.h; r++)
      for (let c = 0; c < g.w; c++)
        if (g.rows[r][c]) p.rect(x + c * sc, y0 + r * sc, sc, sc, col, alpha);
    x += (g.w + 1) * sc;
  }
}

export function create(o) {
  const C = fit(o.palette, 8), R = new Rng(o.seed), TR = !!o.triple, floor = () => 0;
  const ps = new Particles({ rng: R, ground: floor, sparks: [WHITE, C[6], C[5], C[3]] });
  const lights = new Lights();

  const dur = TR ? 1.95 : 1.20;
  // 12 Roman numerals starting on an outer grand ring & spiraling inward into the clock center (Triple!)
  const numerals = ROMANS.map((txt, idx) => ({
    txt,
    a0: NOON + (idx / 12) * TAU,
    r0: 96 + (idx % 2) * 14,
    tStart: 0.16 + idx * 0.055,
    tDur: 0.88,
    absorbed: false,
  }));

  // Continuous live suction streaks (Vesca grammar: NEVER freeze particles!)
  const motes = Array.from({ length: TR ? 48 : 22 }, (_, i) => ({
    a0: R.range(0, TAU),
    r0: R.range(48, TR ? 128 : 88),
    ph: R.range(0, 1),
    spd: R.range(0.85, 1.55),
    col: i % 2 === 0 ? C[6] : C[3],
  }));

  let t = 0, climax = false;

  return {
    update(dt) {
      t += dt;
      if (TR) {
        for (const nm of numerals) {
          if (!nm.absorbed && t >= nm.tStart + nm.tDur) {
            nm.absorbed = true;
            lights.add(0, CY, 34, C[6], 0.45, 0.16);
            for (let i = 0; i < 4; i++) {
              const a = R.range(0, TAU), sp = R.range(35, 95);
              ps.spawn(P.SPARK, 0, CY, Math.cos(a) * sp, Math.sin(a) * sp, R.range(0.18, 0.36));
            }
          }
        }
      }
      const tClimax = TR ? 1.38 : 0.62;
      if (!climax && t >= tClimax) {
        climax = true;
        lights.add(0, CY, TR ? 44 : 26, WHITE, TR ? 0.44 : 0.32, 0.20);
        for (let i = 0; i < (TR ? 34 : 14); i++) {
          const a = R.range(0, TAU), sp = R.range(45, TR ? 175 : 105);
          ps.spawn(P.SPARK, 0, CY, Math.cos(a) * sp, Math.sin(a) * sp - 12, R.range(0.24, 0.56));
        }
      }
      ps.update(dt); lights.update(dt);
    },
    draw(p) {
      if (t >= dur) return;
      const openIn = ease.outBack(clamp(t / 0.22), 1.15);
      const fadeOut = t < dur - 0.34 ? 1 : clamp(1 - (t - (dur - 0.34)) / 0.34);
      const scale = (TR ? 1.88 : 1.52) * openIn;

      // Crisp dark rim framing the translucent foreground clock (keeps Goblin clearly readable inside!)
      const dialR = 26 * scale;
      p.fade = fadeOut;
      p.ring(0, CY, dialR + 2, 1.5, C[0], 0.92);
      p.ring(0, CY, dialR, 2, C[3], 0.95);
      p.ring(0, CY, dialR - 3, 1, C[0], 0.85);
      p.fade = 1;

      // 1) Vesca vortex orb re-colored in antique brass-teal, centered at (0, CY)!
      p.ty += CY;
      orb(p, C, t * (TR ? 1.85 : 1.35), 0.72 * fadeOut);
      p.ty -= CY;

      // 2) Live swirling time particles spiraling into the clock heart!
      for (const m of motes) {
        const q = (m.ph + t * m.spd) % 1.0;
        const a = m.a0 - q * (TR ? 3.8 : 2.6);
        const rr = m.r0 * (1 - q * q) + 4;
        const x = Math.cos(a) * rr, y = CY + Math.sin(a) * rr * 0.85;
        const aPrev = m.a0 - Math.max(0, q - 0.04) * (TR ? 3.8 : 2.6);
        const rPrev = m.r0 * (1 - Math.max(0, q - 0.04) ** 2) + 4;
        const px = Math.cos(aPrev) * rPrev, py = CY + Math.sin(aPrev) * rPrev * 0.85;
        const ma = Math.sin(q * Math.PI) * fadeOut;
        p.line(px, py, x, y, q > 0.7 ? WHITE : m.col, ma * 0.9);
      }

      // 3) Vesca-style crisp 2-dot clock dial (smoothly counter-rotating hands!)
      const spinU = ease.outQuad(clamp(t / (dur - 0.25)));
      const aLong = NOON - spinU * TAU * (TR ? 3.2 : 1.75);
      const aShort = NOON - spinU * TAU * (TR ? 0.85 : 0.45);
      p.fade = fadeOut;
      clock(p, C, 0, CY, aLong, aShort, scale);
      if (TR) {
        // Grand outer filigree gear ring for Triple!
        const ROut = 27 * scale + 11;
        p.ring(0, CY, ROut, 1.5, C[5], 0.85);
        for (let i = 0; i < 24; i++) {
          const g = -t * 1.6 + (i / 24) * TAU;
          p.line(Math.cos(g) * (ROut - 3), CY + Math.sin(g) * (ROut - 3), Math.cos(g) * (ROut + 2), CY + Math.sin(g) * (ROut + 2), i % 2 === 0 ? C[6] : C[3], 0.8);
        }
      }
      p.fade = 1;

      // 4) TRIPLE SIGNATURE: All 12 Roman numerals (I..XII) spiraling inward & sucked into the clock center!
      if (TR) {
        for (const nm of numerals) {
          if (t < nm.tStart) {
            // Brief gleaming appearance on outer orbit before suction begins!
            const pre = clamp((t - (nm.tStart - 0.16)) / 0.16);
            if (pre > 0) {
              const nx = Math.cos(nm.a0) * nm.r0, ny = CY + Math.sin(nm.a0) * nm.r0 * 0.78;
              drawMiniText(p, nm.txt, nx, ny, C[6], null, pre * fadeOut);
            }
            continue;
          }
          const u = (t - nm.tStart) / nm.tDur;
          if (u >= 1.0) continue;
          const pull = Math.pow(u, 1.55);
          const ang = nm.a0 - pull * 4.4; // Counter-clockwise spiral rewind!
          const rr = nm.r0 * (1 - pull);
          const nx = Math.cos(ang) * rr, ny = CY + Math.sin(ang) * rr * 0.82;
          // Trailing golden stardust wake behind the sucked numeral!
          const aOld = nm.a0 - Math.max(0, pull - 0.08) * 4.4;
          const rOld = nm.r0 * (1 - Math.max(0, pull - 0.08));
          p.line(Math.cos(aOld) * rOld, CY + Math.sin(aOld) * rOld * 0.82, nx, ny, u > 0.65 ? WHITE : C[5], (1 - u * 0.4) * fadeOut * 0.75);
          drawMiniText(p, nm.txt, nx, ny, u > 0.70 ? WHITE : (u > 0.35 ? C[6] : C[5]), null, (1 - smooth(0.85, 1, u)) * fadeOut);
          if (u > 0.80) sparkle(p, 0, CY, 10 * (1 - (u - 0.80) / 0.20), WHITE, C[5]);
        }
      }

      // Climax Time-Rewind Pulse Ring
      const tClimax = TR ? 1.38 : 0.62;
      if (t >= tClimax && t < tClimax + 0.46) {
        const cu = (t - tClimax) / 0.46;
        p.ring(0, CY, 16 + (TR ? 102 : 62) * ease.outCubic(cu), Math.max(1, (TR ? 3 : 2) * (1 - cu)), cu < 0.3 ? WHITE : C[6], 1 - cu);
        if (cu < 0.35) sparkle(p, 0, CY, (TR ? 24 : 13) * (1 - cu / 0.35), WHITE, C[5]);
      }
      ps.draw(p); lights.draw(p);
    },
  };
}
