// DICE BOUND Tier-4 LEGENDARY Greatsword "Durandal" (Take 9 - Final Polish Original Crit)
//   Normal (crit=false): 100% preserved from Take 7 (Triad windup f1..f3 -> Slash A f4 -> X-Cross CLIMAX f6 -> f7..f15).
//   Crit   (crit=true):  Brand-new original 3-act choreography "聖剣デュランダル・天涯両断":
//     Act 1 (f1..f5):   Holy Blade Manifestation — vertical crystalline greatsword silhouette behind/above Tofu,
//                       2 tilted contracting royal light-halos into guard [0,-40], upward sakura sparks, f5 diamond glint.
//     Act 2 (f6, f8):   Grand Arena-Wide Horizontal-Elliptical Sweeps (±210px):
//                       f6 Cut 1 rising low-to-high [-210,+52]->[+210,-56]; f8 Cut 2 reverse high-to-low [-210,-56]->[+210,+52] + crystal shards.
//     Act 3 (f9..f27):  f9..f10 Dramatic Draw-Stillness (far-left sword-star [-200,-4] + horizon targeting beam) ->
//                       f11 CLIMAX: Monumental 480px Full-Width Horizontal-Swept Holy Greatsword Wave + Vertical Holy Severance Flash + Crisp Diamond Heart ->
//                       f12..f13 2-frame Hollow Spatial Cleft recoil + expanding diamond shock-glint -> f14..f27 点間引き & 24-petal sakura cascade.
import { Particles, P, Rng, fit, hex, clamp, smooth, ease, noise2, rand, TAU, WHITE } from "../../core/index.js";

export const meta = {
  name: "Durandal (DICE BOUND Legendary Greatsword)",
  desc: "Tier-4 Legendary Greatsword: Triad windup -> colossal X-Cross '万軍を断つ光' on Normal; 4-point Royal Crown -> X-Cross -> Zenith Holy Compression -> Heaven-Splitting Vertical Holy Greatsword & Full-Width 6-Point Imperial Star-Cross on Crit.",
  tags: ["dicebound", "player", "legend", "sword", "greatsword", "smear", "one-shot"],
  size: [460, 260],
  origin: [230, 130],
  duration: 1.45,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#1a1d32", "#515689", "#a91816", "#d93343", "#eb5f76", "#ffb9ab", "#ffffff"],
    sparks: ["#ffffff", "#ffb9ab", "#eb5f76", "#d93343"],
    crit: false,
    seed: 11,
  },
};

// Calibrated colors mapping cleanly to the 6-step `durandal` ramp in lcd_frames.mjs:
// 0:#1a1d32 (indigo) | 1:#515689 (steel) | 2:#d93343 (crimson) | 3:#eb5f76 (rose) | 4:#ffb9ab (sakura) | 5:#ffffff (white)
const INK_DARK  = hex("#101018"); // -> step 0 (#1a1d32)
const INK_STEEL = hex("#363b48"); // -> step 1 (#515689)
const INK_CRIM  = hex("#904440"); // -> step 2 (#d93343)
const INK_ROSE  = hex("#eb5f76"); // -> step 3 (#eb5f76)
const INK_PEACH = hex("#ffb9ab"); // -> step 4 (#ffb9ab)

function onArc(s, r, a) {
  const lx = Math.cos(a) * r, ly = Math.sin(a) * r * s.sy;
  const c = Math.cos(s.rot), sn = Math.sin(s.rot);
  return [s.cx + lx * c - ly * sn, s.cy + lx * sn + ly * c];
}

function tipOf(s) {
  const [x, y] = onArc(s, s.R - s.W * 0.22, s.a1);
  const [x2, y2] = onArc(s, s.R - s.W * 0.22, s.a1 + Math.sign(s.a1 - s.a0) * 0.05);
  const l = Math.hypot(x2 - x, y2 - y) || 1;
  return { x, y, dx: (x2 - x) / l, dy: (y2 - y) / l };
}

// Fiery 8-point royal diamond star with starburst filaments, 6-tone jewel core, and radiant crimson-sakura-white aura
function drawRoyalStar(p, cx, cy, mainLen, diagLen, coreR, rot = 0, alpha = 1, glowK = 0.72, C = null) {
  if (mainLen < 1.5 || alpha <= 0.02) return;
  const B = Math.ceil(mainLen + 2);
  const c0 = Math.cos(rot), s0 = Math.sin(rot);
  const c1 = Math.cos(rot + Math.PI * 0.25), s1 = Math.sin(rot + Math.PI * 0.25);

  p.shade(cx - B, cy - B, cx + B, cy + B, (x, y, out) => {
    const dx = x - cx, dy = y - cy;
    const dist = Math.hypot(dx, dy);
    if (dist > mainLen) return;

    const u0 = Math.abs(dx * c0 + dy * s0);
    const v0 = Math.abs(-dx * s0 + dy * c0);
    const u1 = Math.abs(dx * c1 + dy * s1);
    const v1 = Math.abs(-dx * s1 + dy * c1);

    let hit = 0;
    let col = 0;
    let lcol = 0;
    let lk = 0;

    // Primary long tapered rays with crimson-rose outer sheath and white-sakura spine
    const hw0 = Math.max(0.65, coreR * 0.50 * Math.pow(Math.max(0, 1 - u0 / mainLen), 1.48));
    const hw0b = Math.max(0.65, coreR * 0.50 * Math.pow(Math.max(0, 1 - v0 / mainLen), 1.48));
    if (u0 <= mainLen && v0 <= hw0) {
      const f = u0 / mainLen;
      const e = v0 / hw0;
      hit = (1 - f * 0.45) * (1 - e * 0.35);
      col = f < 0.38 && e < 0.55 ? WHITE : f < 0.65 && e < 0.76 ? INK_PEACH : f < 0.86 ? INK_ROSE : INK_CRIM;
      if (f < 0.52 && e < 0.62) { lcol = C ? C[5] : WHITE; lk = 0.62 * (1 - f); }
    } else if (v0 <= mainLen && u0 <= hw0b) {
      const f = v0 / mainLen;
      const e = u0 / hw0b;
      hit = (1 - f * 0.45) * (1 - e * 0.35);
      col = f < 0.38 && e < 0.55 ? WHITE : f < 0.65 && e < 0.76 ? INK_PEACH : f < 0.86 ? INK_ROSE : INK_CRIM;
      if (f < 0.52 && e < 0.62) { lcol = C ? C[5] : WHITE; lk = 0.62 * (1 - f); }
    }

    // Secondary diagonal diamond rays
    if (diagLen > 2) {
      const hw1 = Math.max(0.55, coreR * 0.36 * Math.pow(Math.max(0, 1 - u1 / diagLen), 1.48));
      const hw1b = Math.max(0.55, coreR * 0.36 * Math.pow(Math.max(0, 1 - v1 / diagLen), 1.48));
      if (u1 <= diagLen && v1 <= hw1) {
        const f = u1 / diagLen;
        const e = v1 / hw1;
        const h2 = (1 - f * 0.52) * 0.94;
        if (h2 > hit) {
          hit = h2;
          col = f < 0.30 && e < 0.55 ? WHITE : f < 0.60 ? INK_PEACH : f < 0.84 ? INK_ROSE : INK_CRIM;
        }
      } else if (v1 <= diagLen && u1 <= hw1b) {
        const f = v1 / diagLen;
        const e = u1 / hw1b;
        const h2 = (1 - f * 0.52) * 0.94;
        if (h2 > hit) {
          hit = h2;
          col = f < 0.30 && e < 0.55 ? WHITE : f < 0.60 ? INK_PEACH : f < 0.84 ? INK_ROSE : INK_CRIM;
        }
      }
    }

    // Fine 16-ray crimson/rose starburst filaments for extra jewel shimmer
    if (dist > coreR * 0.60 && dist < mainLen * 0.66) {
      const ang = Math.atan2(dy, dx) - rot;
      const spoke = Math.abs(Math.sin(ang * 8));
      if (spoke < 0.16) {
        const sf = (dist - coreR * 0.60) / (mainLen * 0.66 - coreR * 0.60);
        const sh = (1 - sf) * (1 - spoke / 0.16) * 0.88;
        if (sh > hit) {
          hit = sh;
          col = sf < 0.32 ? INK_PEACH : sf < 0.70 ? INK_ROSE : INK_CRIM;
          lcol = WHITE;
          lk = 0.48 * (1 - sf);
        }
      }
    }

    // Sculpted faceted diamond heart
    if (coreR > 0.8) {
      const diam = (u0 + v0) / (coreR * 1.40);
      if (diam <= 1) {
        hit = 1;
        if (diam < 0.42) {
          col = WHITE;
          lcol = WHITE;
          lk = 0.88;
        } else if (diam < 0.68) {
          col = INK_PEACH;
          lcol = C ? C[5] : INK_PEACH;
          lk = 0.52;
        } else if (diam < 0.88) {
          col = INK_ROSE;
        } else {
          col = INK_CRIM;
        }
      }
    }

    if (hit <= 0) return;
    out.c = col;
    out.a = clamp(hit * alpha, 0, 1);
    if (lk > 0) { out.l = lcol; out.k = lk * alpha; }
  });

  if (glowK > 0.01 && mainLen >= 4) {
    const gr = Math.min(60, Math.max(10, mainLen * 1.15));
    p.glow(cx, cy, gr, WHITE, glowK * 0.92 * alpha);
    p.glow(cx, cy, Math.max(5, gr * 0.42), WHITE, glowK * 0.55 * alpha);
  }
}

// Tapered light lance from (x0,y0) to (x1,y1) with needle tips and crimson/sakura edges
function drawTaperedLance(p, x0, y0, x1, y1, maxHalfW, coreCol, edgeCol, alpha = 1, glowK = 0) {
  const dx = x1 - x0, dy = y1 - y0;
  const len = Math.hypot(dx, dy);
  if (len < 1 || maxHalfW < 0.3 || alpha <= 0.02) return;
  const ux = dx / len, uy = dy / len;
  const pad = Math.ceil(maxHalfW + 2);
  p.shade(
    Math.min(x0, x1) - pad, Math.min(y0, y1) - pad,
    Math.max(x0, x1) + pad, Math.max(y0, y1) + pad,
    (x, y, out) => {
      const px = x - x0, py = y - y0;
      const proj = px * ux + py * uy;
      if (proj < 0 || proj > len) return;
      const u = proj / len;
      const env = Math.sin(Math.PI * u);
      const hw = maxHalfW * Math.pow(env, 0.85);
      if (hw < 0.35) return;
      const perp = Math.abs(-px * uy + py * ux);
      if (perp > hw) return;
      const v = perp / hw;
      out.c = v < 0.42 ? coreCol : v < 0.76 ? edgeCol : INK_CRIM;
      out.a = alpha * (v < 0.65 ? 1 : 1 - (v - 0.65) / 0.35 * 0.65);
      if (v < 0.45 && glowK > 0) { out.l = coreCol; out.k = glowK * (1 - v); }
    }
  );
}

// Monumental 6-tone royal greatsword crescent smear with carved interior bevels,
// arc-parallel flow strands, and a smooth 4x4 Bayer-dithered crimson/sakura trailing wake.
function drawGreatswordCrescent(p, s, t, C, heavy, whiteFlash = false) {
  const u = t - s.t0;
  if (u < 0) return;
  const span = s.a1 - s.a0;
  const life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(u / s.sweep));
  const tail = smooth(s.sweep + s.hold, life, u);
  const age = clamp(u / life);
  const thick = u < s.sweep + s.hold;
  const snapF = clamp((u - s.sweep - s.hold) / s.snapDur, 0, 1);
  const endTaper = 1 - smooth(0.45, 1, tail) * 0.78;
  const wNow = thick ? s.W : s.W * (1 - snapF * s.snapCut) * endTaper;

  const ta = s.a0 + span * tail;
  const L = span * (head - tail);
  const dir = Math.sign(L), absL = Math.abs(L);

  if (tail < 1 && absL > 0.02 && wNow >= 0.35) {
    const c = Math.cos(s.rot), sn = Math.sin(s.rot);
    const wakeExt = thick ? s.W * 0.28 : 0;
    const B = s.R + 6;
    p.shade(s.cx - B, s.cy - B, s.cx + B, s.cy + B, (x, y, out) => {
      const dx = x - s.cx, dy = y - s.cy;
      const lx = dx * c + dy * sn, ly = (-dx * sn + dy * c) / s.sy;
      const r = Math.hypot(lx, ly);
      if (r > s.R + 0.5 || r < s.R - wNow - wakeExt - 2) return;
      let uu = (dir * (Math.atan2(ly, lx) - ta)) % TAU;
      if (uu < 0) uu += TAU;
      if (uu > absL) return;
      const v = uu / absL;
      const belly = Math.pow(Math.sin(Math.PI * Math.pow(v, 1.32)), 0.48);
      const w = wNow * belly;
      if (w < 0.35) return;
      const q = (s.R - r) / w;
      if (q < 0) return;

      const flow = noise2(uu * 2.5 - age * 10, q * 16.0, s.noiseSeed ?? 31);
      const fine = noise2(uu * 5.0 - age * 14, q * 28.0, (s.noiseSeed ?? 31) + 19);

      if (thick) {
        const wakeArch = Math.pow(Math.sin(Math.PI * v), 1.45);
        const wakeMaxQ = 1.0 + 0.28 * wakeArch;
        if (q > wakeMaxQ) return;

        const tailAlpha = Math.min(1, v / 0.14);

        if (q <= 1.0) {
          const coreCut = whiteFlash ? 0.23 : (heavy ? 0.20 : 0.17);
          const lightCut = whiteFlash ? 0.38 : (heavy ? 0.34 : 0.30);
          const crimCut = whiteFlash ? 0.56 : (heavy ? 0.54 : 0.51);
          const fullerPos = lightCut + 0.11;

          if (q < coreCut) {
            out.c = WHITE;
            out.l = WHITE;
            out.k = whiteFlash ? 1.05 : (heavy ? 0.90 : 0.78);
          } else if (q < lightCut) {
            if (flow > 0.46 && q < coreCut + 0.08) {
              out.c = WHITE;
              out.l = WHITE;
              out.k = 0.62;
            } else if (flow < -0.34) {
              out.c = INK_ROSE;
            } else {
              out.c = INK_PEACH;
              out.l = C[5];
              out.k = whiteFlash ? 0.50 : 0.36;
            }
          } else if (q < crimCut) {
            if (Math.abs(q - fullerPos) < 0.028 + flow * 0.014) {
              out.c = fine > 0.20 ? INK_PEACH : INK_ROSE;
              out.l = C[4];
              out.k = 0.24;
            } else if (flow > 0.34) {
              out.c = INK_ROSE;
            } else if (flow < -0.50 && q > fullerPos + 0.04) {
              out.c = INK_STEEL;
            } else {
              out.c = INK_CRIM;
            }
          } else {
            const sq = (q - crimCut) / (1 - crimCut);
            if (sq > 0.85 || (sq > 0.55 && flow < -0.24)) {
              out.c = INK_DARK;
            } else if (flow > 0.36 && sq < 0.68) {
              out.c = fine > 0.22 ? INK_ROSE : INK_CRIM;
            } else if (sq > 0.28 && sq < 0.40 && fine > 0.15) {
              out.c = INK_CRIM;
            } else {
              out.c = INK_STEEL;
            }
          }
          out.a = tailAlpha;
        } else {
          const wq = (q - 1.0) / Math.max(0.01, wakeMaxQ - 1.0);
          const wakeAlpha = (1 - wq) * (1 - wq * 0.35) * 0.84 * tailAlpha * smooth(0.08, 0.35, v);
          if (wakeAlpha <= 0.05) return;
          if (wq < 0.32) {
            out.c = flow > 0.2 ? INK_CRIM : (fine > 0 ? INK_STEEL : INK_DARK);
          } else if (wq < 0.68) {
            out.c = flow > 0.30 ? INK_ROSE : INK_CRIM;
          } else {
            out.c = flow > 0.15 ? INK_PEACH : INK_ROSE;
          }
          out.a = wakeAlpha;
        }
      } else {
        if (q > 1.18) return;
        if (q <= 1.0) {
          if (q < 0.42) {
            out.c = age < 0.40 ? WHITE : INK_PEACH;
            if (age < 0.52) { out.l = C[5]; out.k = 0.48 * (1 - age * 0.72); }
          } else if (q < 0.76) {
            out.c = age < 0.48 ? INK_ROSE : INK_CRIM;
          } else {
            out.c = age < 0.60 ? INK_CRIM : INK_STEEL;
          }
          out.a = Math.min(1, v / 0.20) * (1 - smooth(0.74, 1, age) * 0.58);
        } else {
          const wq = (q - 1.0) / 0.18;
          out.c = age < 0.45 ? INK_ROSE : INK_CRIM;
          out.a = (1 - wq) * 0.55 * (1 - age) * Math.min(1, v / 0.22);
        }
      }
    });

    const wr = clamp(wNow / s.W, 0.16, 1);
    const gs = s.glowScale ?? 1;
    const wg = (0.45 + 0.55 * wr) * gs, wk = (0.42 + 0.58 * wr) * gs;
    for (let uu = 0; uu <= absL; uu += 0.24) {
      const fU = uu / absL;
      const [rx, ry] = onArc(s, s.R - 1, ta + dir * uu);
      p.glow(rx, ry, (thick ? 8.0 : 4.5) * wg, C[4], (heavy ? 0.32 : 0.24) * wk * (1 - age * 0.84) * Math.min(1, fU * 1.6));
      p.glow(rx, ry, (thick ? 4.8 : 3.0) * wg, WHITE, (heavy ? 0.38 : 0.30) * wk * (1 - age * 0.84) * Math.min(1, fU * 1.8));
    }
  }

  // Crisp dot-thinning (点間引き) along both the outer cutting edge and a secondary crimson wake strand
  const f = clamp((u - s.sweep - s.hold) / (s.trail + s.traceFade));
  const th = 0.8 * (1 - f);
  if (tail > 0.02 && th > 0) {
    const baseStep = 1.5 / (Math.abs(span) * s.R);
    const kStart = tail * smooth(0.18, 0.95, f) * 0.72;
    for (let idx = 0; ; idx++) {
      const k = idx * baseStep;
      if (k > tail) break;
      if (k < kStart) continue;
      const h = (((idx * 2654435761) >>> 0) % 1000) / 1000;
      const keep = 0.25 + 0.75 * k;
      if (h < Math.pow(f, 0.84) / keep) continue;
      const [x, y] = onArc(s, s.R - 1, s.a0 + span * k);
      const col = f < 0.40 ? INK_PEACH : f < 0.72 ? INK_ROSE : INK_STEEL;
      p.dot(x, y, col, Math.max(0.28, (1 - f * 0.65) * (0.45 + 0.55 * k)));

      if (f < 0.68 && (idx & 1) === 0) {
        const offR = 3.5 + 5.5 * Math.sin(Math.PI * k);
        const [xi, yi] = onArc(s, s.R - offR, s.a0 + span * k);
        p.dot(xi, yi, f < 0.35 ? INK_CRIM : INK_STEEL, Math.max(0.22, (0.68 - f) * (0.4 + 0.6 * k)));
      }
    }
    if (tail < 1) {
      const gs = s.glowScale ?? 1, tb = (1 - tail) * gs;
      for (let k = kStart; k <= tail; k += 0.24 / Math.abs(span)) {
        const [x, y] = onArc(s, s.R - 1, s.a0 + span * k);
        p.glow(x, y, 4.5 * gs, C[4], 0.18 * tb * (0.4 + 0.6 * k));
      }
    }
  }
}

// Re-flash any crescent arc as a bold multi-band sweeping royal crescent
function drawArcWhiteFlash(p, s, C, maxW = 36) {
  const span = s.a1 - s.a0;
  const absL = Math.abs(span);
  const dir = Math.sign(span);
  const c = Math.cos(s.rot), sn = Math.sin(s.rot);
  const B = s.R + 4;
  p.shade(s.cx - B, s.cy - B, s.cx + B, s.cy + B, (x, y, out) => {
    const dx = x - s.cx, dy = y - s.cy;
    const lx = dx * c + dy * sn, ly = (-dx * sn + dy * c) / s.sy;
    const r = Math.hypot(lx, ly);
    if (r > s.R + 0.5 || r < s.R - maxW * 1.25 - 1) return;
    let uu = (dir * (Math.atan2(ly, lx) - s.a0)) % TAU;
    if (uu < 0) uu += TAU;
    if (uu > absL) return;
    const v = uu / absL;
    const belly = Math.pow(Math.sin(Math.PI * v), 0.56);
    const w = maxW * belly;
    if (w < 0.5) return;
    const q = (s.R - r) / w;
    if (q < 0 || q > 1.22) return;

    const flow = noise2(uu * 3.0, q * 14.0, (s.noiseSeed ?? 31) + 46);
    if (q < 0.26) {
      out.c = WHITE;
      out.l = WHITE;
      out.k = 1.0;
    } else if (q < 0.50) {
      out.c = flow > 0.25 ? WHITE : INK_PEACH;
      out.l = C[5];
      out.k = 0.50;
    } else if (q < 0.78) {
      out.c = flow > 0.1 ? INK_ROSE : INK_CRIM;
    } else if (q <= 1.0) {
      out.c = flow > 0.3 ? INK_CRIM : INK_STEEL;
    } else {
      const wq = (q - 1.0) / 0.22;
      out.c = INK_ROSE;
      out.a = (1 - wq) * 0.72 * Math.min(1, v / 0.15);
      return;
    }
    out.a = Math.min(1, v / 0.12);
  });

  for (let i = 0; i <= 48; i++) {
    const k = i / 48;
    const arch = Math.sin(Math.PI * k);
    if (arch < 0.15) continue;
    const [x, y] = onArc(s, s.R - 1, s.a0 + span * k);
    p.glow(x, y, 6.5, WHITE, 0.34 * arch);
  }
}

// Royal Windup:
//   Normal (f1..f3): 3-point Triad (Top-Left + Top-Right + Center) + diagonal V-threads + TL foresight lance on f3.
//   Crit   (f1..f5): 4-point Royal Crown (Top-Left + Top-Right + Top-Center Zenith [0,-108] + Center [0,0])
//                    with crown threads, vertical sword-axis aiming straight down through Tofu, and TL foresight lance on f4..f5.
function drawHeavyWindup(p, C, sx, sy, rx, ry, u, crit) {
  const va = (crit ? 0.34 : 0.32) * Math.sin(clamp(u) * Math.PI * 0.88);
  const vx = 215, vy = 124;
  for (let y = -vy; y <= vy; y += 3) {
    const ny = y / vy;
    for (let x = -vx + (y & 2 ? 1 : 0); x <= vx; x += 3) {
      const nx = x / vx, d = Math.hypot(nx, ny);
      if (d > 1) continue;
      const centerClear = smooth(0.24, 0.58, d);
      p.dot(x, y, INK_DARK, va * (1 - d * d) * (0.18 + 0.82 * centerClear));
    }
  }

  if (!crit) {
    // ---- Normal: 3-frame Triad Royal Windup (Top-Left + Top-Right + Center) ----
    for (const [gx, gy, nRays, reach, delay, dir] of [
      [sx, sy, 10, 78, 0.00, 1],
      [rx, ry, 10, 78, 0.02, -1],
      [0, 0, 8, 84, 0.08, 1],
    ]) {
      const cu = clamp((u - delay) / (1 - delay));
      if (cu <= 0) continue;
      for (let i = 0; i < nRays; i++) {
        const a = (i / nRays) * TAU + 0.32 + dir * cu * 0.54;
        const d1 = reach * (1 - ease.inQuad(cu)) + 2.5;
        const d0 = d1 + (26 - 9 * cu) * (i % 2 === 0 ? 1.0 : 0.68);
        const col = cu > 0.58 ? WHITE : cu > 0.25 ? INK_PEACH : INK_ROSE;
        p.line(gx + Math.cos(a) * d0, gy + Math.sin(a) * d0, gx + Math.cos(a) * d1, gy + Math.sin(a) * d1, col, 0.64 + 0.36 * cu);
        if (cu > 0.16) p.px(gx + Math.cos(a) * d1, gy + Math.sin(a) * d1, WHITE);
      }
    }

    if (u > 0.18) {
      const tk = clamp((u - 0.18) / 0.38);
      const reachFrac = ease.outCubic(tk);
      const lk = u > 0.56 ? (u - 0.56) / 0.44 : 0;

      const dxL = -sx, dyL = -sy, lenL = Math.hypot(dxL, dyL) || 1;
      const uxL = dxL / lenL, uyL = dyL / lenL;
      const reachL = u > 0.56 ? lenL + 108 * ease.outCubic(lk) : lenL * reachFrac;
      const hwL = u > 0.56 ? 1.45 + 1.1 * lk : 1.35 * (0.45 + 0.55 * tk);
      drawTaperedLance(
        p, sx, sy, sx + uxL * reachL, sy + uyL * reachL,
        hwL, (u > 0.56 ? lk > 0.25 : tk > 0.40) ? WHITE : INK_PEACH, INK_ROSE,
        0.72 + 0.26 * clamp(tk + lk * 0.5), 0.26 * tk + 0.16 * lk
      );

      const dxR = -rx, dyR = -ry, lenR = Math.hypot(dxR, dyR) || 1;
      const uxR = dxR / lenR, uyR = dyR / lenR;
      const reachR = u > 0.56 ? lenR + 26 * ease.outCubic(lk) : lenR * reachFrac;
      const hwR = u > 0.56 ? 1.30 + 0.50 * lk : 1.25 * (0.45 + 0.55 * tk);
      drawTaperedLance(
        p, rx, ry, rx + uxR * reachR, ry + uyR * reachR,
        hwR, (u > 0.56 ? lk > 0.35 : tk > 0.40) ? WHITE : INK_PEACH, INK_ROSE,
        0.66 + 0.26 * clamp(tk + lk * 0.5), 0.22 * tk + 0.12 * lk
      );

      for (const [bx, by, off] of [[sx, sy, 0.0], [rx, ry, 0.42]]) {
        const bf = ((u - 0.18) * 2.8 + off) % 1;
        const frac = bf * (u > 0.56 ? 1 : reachFrac);
        p.dot(bx * (1 - frac), by * (1 - frac), WHITE, 0.90);
      }
    }

    if (u > 0.01) {
      const pk = (u - 0.01) / 0.99;
      const ek = ease.outCubic(pk);
      const surge = 1 + 0.14 * smooth(0.56, 1.0, u);
      drawRoyalStar(p, sx, sy, 36 * ek * surge, 19 * ek * surge, 5.8 * ek * surge, 0.10 * pk, 0.98, clamp(0.90 * pk * surge, 0, 1), C);
    }
    if (u > 0.04) {
      const rk = (u - 0.04) / 0.96;
      const ek = ease.outCubic(rk);
      drawRoyalStar(p, rx, ry, 32 * ek, 17 * ek, 5.0 * ek, -0.10 * rk, 0.97, 0.84 * rk, C);
    }
    if (u > 0.10) {
      const ck = (u - 0.10) / 0.90;
      const ek = ease.outCubic(ck);
      drawRoyalStar(p, 0, 0, 34 * ek, 18 * ek, 5.4 * ek, 0.08 * ck, 0.97, 0.86 * ck, C);
    }
    return;
  }

  // ---- Crit: 4-Point Royal Crown Windup (Top-Left + Top-Right + Top-Center Zenith [0,-108] + Center [0,0]) ----
  const zy = -108;
  for (const [gx, gy, nRays, reach, delay, dir] of [
    [sx, sy, 8, 76, 0.00, 1],
    [rx, ry, 8, 76, 0.02, -1],
    [0, zy, 10, 82, 0.04, 1],
    [0, 0, 8, 86, 0.10, -1],
  ]) {
    const cu = clamp((u - delay) / (1 - delay));
    if (cu <= 0) continue;
    for (let i = 0; i < nRays; i++) {
      const a = (i / nRays) * TAU + 0.28 + dir * cu * 0.52;
      const d1 = reach * (1 - ease.inQuad(cu)) + 2.5;
      const d0 = d1 + (26 - 10 * cu) * (i % 2 === 0 ? 1.0 : 0.68);
      const col = cu > 0.62 ? WHITE : cu > 0.28 ? INK_PEACH : INK_ROSE;
      p.line(gx + Math.cos(a) * d0, gy + Math.sin(a) * d0, gx + Math.cos(a) * d1, gy + Math.sin(a) * d1, col, 0.62 + 0.38 * cu);
      if (cu > 0.22) p.px(gx + Math.cos(a) * d1, gy + Math.sin(a) * d1, WHITE);
    }
  }

  if (u > 0.18) {
    const tk = clamp((u - 0.18) / 0.36);
    const rf = ease.outCubic(tk);
    const lk = u > 0.60 ? (u - 0.60) / 0.40 : 0;

    // Crown upper wings: Top-Left -> Zenith and Top-Right -> Zenith
    drawTaperedLance(p, sx, sy, sx + (0 - sx) * rf, sy + (zy - sy) * rf, 1.15 * (0.4 + 0.6 * tk), tk > 0.55 ? WHITE : INK_PEACH, INK_ROSE, 0.72 * (0.5 + 0.5 * tk), 0.18 * tk);
    drawTaperedLance(p, rx, ry, rx + (0 - rx) * rf, ry + (zy - ry) * rf, 1.15 * (0.4 + 0.6 * tk), tk > 0.55 ? WHITE : INK_PEACH, INK_ROSE, 0.72 * (0.5 + 0.5 * tk), 0.18 * tk);

    // Lower V-threads converging into Center + TL foresight lance piercing through Center on f4..f5
    const dxL = -sx, dyL = -sy, lenL = Math.hypot(dxL, dyL) || 1;
    const uxL = dxL / lenL, uyL = dyL / lenL;
    const reachL = u > 0.60 ? lenL + 108 * ease.outCubic(lk) : lenL * rf;
    drawTaperedLance(
      p, sx, sy, sx + uxL * reachL, sy + uyL * reachL,
      u > 0.60 ? 1.4 + 1.1 * lk : 1.2 * (0.45 + 0.55 * tk),
      (u > 0.60 ? lk > 0.25 : tk > 0.45) ? WHITE : INK_PEACH, INK_ROSE,
      0.74 + 0.24 * clamp(tk + lk * 0.5), 0.24 * tk + 0.14 * lk
    );

    const dxR = -rx, dyR = -ry, lenR = Math.hypot(dxR, dyR) || 1;
    const uxR = dxR / lenR, uyR = dyR / lenR;
    const reachR = u > 0.60 ? lenR + 24 * ease.outCubic(lk) : lenR * rf;
    drawTaperedLance(
      p, rx, ry, rx + uxR * reachR, ry + uyR * reachR,
      u > 0.60 ? 1.25 + 0.45 * lk : 1.15 * (0.45 + 0.55 * tk),
      (u > 0.60 ? lk > 0.35 : tk > 0.45) ? WHITE : INK_PEACH, INK_ROSE,
      0.68 + 0.24 * clamp(tk + lk * 0.5), 0.20 * tk
    );

    // Vertical Sword-Axis Lance aiming straight down from Zenith [0, -108] through Center [0, 0]
    const vertReach = Math.abs(zy) * rf + 36 * ease.outCubic(lk);
    drawTaperedLance(
      p, 0, zy, 0, zy + vertReach,
      1.55 + 0.55 * lk, lk > 0.25 || tk > 0.55 ? WHITE : INK_PEACH, INK_ROSE,
      0.84 + 0.14 * lk, 0.28 * tk + 0.16 * lk
    );

    for (let m = 0; m < 2; m++) {
      const bf = ((u - 0.18) * 2.4 + m * 0.5) % 1;
      const my = zy * (1 - bf * rf);
      p.dot(0, my, WHITE, 0.92);
    }
  }

  if (u > 0.02) {
    const pk = (u - 0.02) / 0.98;
    const ek = ease.outCubic(pk);
    const surge = 1 + 0.14 * smooth(0.60, 1.0, u);
    drawRoyalStar(p, sx, sy, 35 * ek * surge, 18 * ek * surge, 5.6 * ek * surge, 0.10 * pk, 0.98, clamp(0.88 * pk * surge, 0, 1), C);
  }
  if (u > 0.05) {
    const rk = (u - 0.05) / 0.95;
    const ek = ease.outCubic(rk);
    drawRoyalStar(p, rx, ry, 33 * ek, 17 * ek, 5.2 * ek, -0.10 * rk, 0.97, 0.84 * rk, C);
  }
  if (u > 0.08) {
    const zk = (u - 0.08) / 0.92;
    const ek = ease.outCubic(zk);
    drawRoyalStar(p, 0, zy, 40 * ek, 21 * ek, 6.2 * ek, 0, 0.98, 0.92 * zk, C);
  }
  if (u > 0.18) {
    const ck = (u - 0.18) / 0.82;
    const ek = ease.outCubic(ck);
    drawRoyalStar(p, 0, 0, 34 * ek, 18 * ek, 5.5 * ek, 0.06 * ck, 0.97, 0.86 * ck, C);
  }
}

// Crit f9..f10: Zenith Holy Compression (2-Frame Dramatic Hold!)
// Top-Center Zenith [0, -108] swells blindingly bright while a vertical descending holy lance
// pierces from the top sky through [0, 0] down to FEET (+61..+68).
function drawZenithCompression(p, C, hu) {
  const zy = -108;
  const surge = ease.outCubic(clamp(hu * 1.15));
  const pulse = 0.88 + 0.36 * surge;

  const nRays = 12;
  for (let i = 0; i < nRays; i++) {
    const a = (i / nRays) * TAU + hu * 0.45;
    const d1 = 72 * (1 - ease.inQuad(hu)) + 4;
    const d0 = d1 + 26 * (i % 2 === 0 ? 1.0 : 0.65);
    p.line(Math.cos(a) * d0, zy + Math.sin(a) * d0, Math.cos(a) * d1, zy + Math.sin(a) * d1, hu > 0.35 ? WHITE : INK_PEACH, 0.75 + 0.25 * hu);
  }

  // Descending vertical holy target lance piercing from sky (y=-136) through [0, 0] down to FEET (y=+68)
  const yTop = -136;
  const yTip = 22 + 48 * ease.outCubic(hu);
  const hw = 1.9 + 2.0 * surge;
  drawTaperedLance(p, 0, yTop, 0, yTip, hw, WHITE, INK_PEACH, 0.98, 0.54 * pulse);
  p.glowLine(0, zy, 0, yTip, 7.5, WHITE, 0.46 * pulse);

  // Horizontal lock glint on f10 foreshadowing the full-width horizon flash
  if (hu > 0.35) {
    const hk = (hu - 0.35) / 0.65;
    const spanH = 68 + 82 * ease.outCubic(hk);
    drawTaperedLance(p, -spanH, 0, spanH, 0, 1.4 * hk + 0.6, WHITE, INK_PEACH, 0.88 * hk, 0.28);
  }

  // Blinding Zenith crown star at [0, -108]
  drawRoyalStar(p, 0, zy, 46 + 18 * surge, 25 + 10 * surge, 7.6 + 2.6 * surge, 0, 1.0, clamp(0.95 * pulse, 0, 1), C);

  // Center X-lock jewel pulsing at [0, 0]
  drawRoyalStar(p, 0, 0, 24 + 12 * surge, 13 + 7 * surge, 4.0 + 1.8 * surge, 0, 0.96, 0.75 * pulse, C);
}

// Monumental Vertical Heaven-Splitting Holy Greatsword Cleave (f11) + crisp 点間引き vertical pillar aftermath (f12..f22)
function drawVerticalHolyGreatsword(p, C, t, t0) {
  const u = t - t0;
  if (u < 0 || u > 0.46) return;
  const thick = u < 0.039; // f11 climax frame
  const y0 = -136; // screen y = 0 (top sky)
  const y1 = 80;   // screen y = 216 (floor tip right below FEET)
  const totalH = y1 - y0;

  if (thick) {
    const maxW = 24;
    const wakeExt = 9;
    const B = Math.ceil(maxW + wakeExt + 4);
    p.shade(-B, y0, B, y1, (x, y, out) => {
      const yn = (y - y0) / totalH;
      if (yn < 0 || yn > 1) return;

      // Sculpted greatsword profile: sleek regal upper blade swelling gently to mid-blade, then sharp razor-keen sword point to y=+80
      let profile = 1.0;
      if (yn < 0.28) {
        profile = 0.78 + 0.22 * (yn / 0.28);
      } else if (yn < 0.64) {
        profile = 1.0 + 0.05 * Math.sin(((yn - 0.28) / 0.36) * Math.PI);
      } else {
        const tf = (yn - 0.64) / 0.36;
        profile = Math.pow(Math.max(0, 1 - tf), 0.78);
      }
      const w = maxW * profile;
      if (w < 0.45) return;

      const ax = Math.abs(x);
      const q = ax / w;
      const wakeArch = Math.sin(Math.PI * clamp(yn, 0, 1));
      const wakeMaxQ = 1.0 + 0.36 * wakeArch;
      if (q > wakeMaxQ) return;

      const flow = noise2(y * 0.08, q * 12.0, 91);
      const fine = noise2(y * 0.16, q * 22.0, 113);

      if (q <= 1.0) {
        if (q < 0.28) {
          out.c = WHITE;
          out.l = WHITE;
          out.k = 1.05;
        } else if (q < 0.46) {
          if (flow > 0.44 && q < 0.36) {
            out.c = WHITE;
            out.l = WHITE;
            out.k = 0.65;
          } else {
            out.c = flow < -0.36 ? INK_ROSE : INK_PEACH;
            out.l = C[5];
            out.k = 0.48;
          }
        } else if (q < 0.68) {
          if (Math.abs(q - 0.55) < 0.032 + flow * 0.015) {
            out.c = fine > 0.15 ? INK_PEACH : INK_ROSE;
            out.l = C[4];
            out.k = 0.28;
          } else if (flow > 0.35) {
            out.c = INK_ROSE;
          } else {
            out.c = INK_CRIM;
          }
        } else {
          const sq = (q - 0.68) / 0.32;
          if (sq > 0.84 || (sq > 0.52 && flow < -0.22)) {
            out.c = INK_DARK;
          } else if (flow > 0.34 && sq < 0.66) {
            out.c = fine > 0.2 ? INK_ROSE : INK_CRIM;
          } else {
            out.c = INK_STEEL;
          }
        }
        out.a = 1.0;
      } else {
        const wq = (q - 1.0) / Math.max(0.01, wakeMaxQ - 1.0);
        const wakeAlpha = (1 - wq) * (1 - wq * 0.30) * 0.82 * smooth(0.02, 0.16, yn) * smooth(1.0, 0.80, yn);
        if (wakeAlpha <= 0.05) return;
        out.c = wq < 0.32 ? (flow > 0.2 ? INK_CRIM : INK_STEEL) : wq < 0.68 ? (flow > 0.28 ? INK_ROSE : INK_CRIM) : (flow > 0.15 ? INK_PEACH : INK_ROSE);
        out.a = wakeAlpha;
      }
    });

    p.glowLine(0, y0 + 2, 0, y1 - 6, 12, WHITE, 0.44);
    p.glowLine(0, y0 + 2, 0, y1 - 6, 19, C[4], 0.32);

    // Sleek floor-cleave flash right at blade tip y = +79 (screen y = 215)
    drawTaperedLance(p, -78, 79, 78, 79, 2.2, WHITE, INK_PEACH, 0.92, 0.32);
    drawRoyalStar(p, 0, 79, 24, 12, 3.6, 0, 0.95, 0.65, C);
    return;
  }

  // Aftermath (f12..f22): Snaps cleanly into vertical after-beam then smooth 点間引き dissipation
  const au = (u - 0.039) / (0.46 - 0.039);
  if (au < 0.28) {
    const snap = 1 - au / 0.28;
    const hw = 1.2 + 3.8 * snap * snap;
    drawTaperedLance(p, 0, y0, 0, y1, hw, au < 0.12 ? WHITE : INK_PEACH, INK_ROSE, 0.88 * (0.45 + 0.55 * snap), 0.34 * snap);
  } else {
    const f = clamp((au - 0.28) / 0.72);
    const steps = 110;
    for (let i = 0; i <= steps; i++) {
      const k = i / steps;
      const centerBias = 1 - Math.abs(k - 0.60) * 0.65;
      if (rand(i * 31 + 7, 11, 29) < Math.pow(f, 0.84) / Math.max(0.22, centerBias)) continue;
      const py = y0 + totalH * k;
      const col = f < 0.34 ? INK_PEACH : f < 0.64 ? INK_ROSE : f < 0.85 ? INK_CRIM : INK_STEEL;
      p.dot(0, py, col, Math.max(0.28, (1 - f * 0.62) * centerBias));
      if (f < 0.58 && (i & 1) === 0) {
        const offX = (i & 2 ? 1 : -1) * (2.2 + 2.8 * Math.sin(Math.PI * k));
        p.dot(offX, py, f < 0.30 ? INK_ROSE : INK_CRIM, Math.max(0.22, (0.58 - f) * 0.85));
      }
    }
  }
}

// Tier-4 Imperial Light Beams + Shards + Fluttering Sakura Petals + Central Diamond Corona
//   hasHorizon=false (Normal f6): Diagonal X-Cross ("万軍を断つ光") + 8-pt corona.
//   hasHorizon=true  (Crit f11):  Diagonal X-Cross + Full-Width Horizontal Horizon Shock-Slash (uniting with Vertical Greatsword into 6-Point Star-Cross!)
function drawImperialLightBeams(p, C, t, t0, dur, shards, petals, hasHorizon = false) {
  const u = (t - t0) / dur;
  if (u < 0 || u >= 1) return;
  const thick = t < t0 + 0.039; // climax frame
  const df = clamp((u - 0.24) / 0.76);

  const angles = hasHorizon ? [0.68, Math.PI - 0.68, 0] : [0.68, Math.PI - 0.68];
  // Crucial: On the climax frame (thick), beams ALWAYS span full screen width (grow = 1.0)!
  const grow = thick ? 1.0 : ease.outCubic(clamp(u / 0.08));
  const halfLen = (thick ? 238 : 226) * grow;

  for (let ai = 0; ai < angles.length; ai++) {
    const a = angles[ai];
    const isHoriz = hasHorizon && ai === 2;
    const ca = Math.cos(a), sa = Math.sin(a);
    const nx = -sa, ny = ca;

    // Smoothly taper shaded beam down to 0.75px before switching to dot-thinning (avoids sudden pop!)
    if (df > 0.38) {
      const f = clamp((df - 0.38) / 0.62);
      const steps = 95;
      for (let i = -steps; i <= steps; i++) {
        const s = i / steps;
        const keep = 0.22 + 0.78 * (1 - Math.abs(s));
        if (rand(ai * 97 + (i + steps) * 17, 13, 31) < Math.pow(f, 0.82) / keep) continue;
        const dist = s * halfLen;
        p.dot(ca * dist, sa * dist, f < 0.30 ? INK_PEACH : f < 0.62 ? INK_ROSE : f < 0.84 ? INK_CRIM : INK_STEEL, Math.max(0.28, (1 - f * 0.62) * (1 - Math.abs(s) * 0.45)));
      }
    } else {
      const fade = 1 - df * 0.45;
      const dNorm = clamp(df / 0.38);
      const maxHW = thick ? (isHoriz ? 9.5 : 8.4) : (isHoriz ? 3.2 : 2.6) * (1 - dNorm * 0.72);
      const curLen = halfLen * (thick ? 1.0 : 0.96);
      const B = Math.ceil(curLen + 18);
      p.shade(-B, -B, B, B, (x, y, out) => {
        const proj = x * ca + y * sa;
        if (Math.abs(proj) > curLen) return;
        const s = Math.abs(proj) / curLen;
        const perp = Math.abs(x * nx + y * ny);

        const hw = Math.max(0.45, maxHW * Math.pow(1 - s, isHoriz ? 1.05 : 1.35));
        if (perp <= hw) {
          const v = perp / hw;
          if (v < (thick ? 0.38 : 0.48)) {
            out.c = thick || u < 0.16 ? WHITE : INK_PEACH;
            out.l = WHITE;
            out.k = thick ? 0.86 : 0.38;
          } else if (v < 0.70) {
            out.c = INK_PEACH;
            out.l = C[4];
            out.k = thick ? 0.48 : 0.18;
          } else if (v < 0.88) {
            out.c = INK_ROSE;
          } else {
            out.c = INK_CRIM;
          }
          out.a = fade * (v < 0.78 ? 1 : 1 - (v - 0.78) / 0.22 * 0.52);
          return;
        }

        if (thick) {
          const flOff1 = isHoriz ? 12.5 : 10.5;
          const flOff2 = isHoriz ? 20.0 : 18.5;
          for (const [off, lenFrac, col, al] of [[flOff1, 0.80, INK_PEACH, 0.86], [flOff2, 0.58, INK_ROSE, 0.68]]) {
            if (s > lenFrac) continue;
            const dOff = Math.abs(perp - off);
            const rHW = Math.max(0.35, 1.25 * (1 - s / lenFrac));
            if (dOff <= rHW) {
              out.c = col;
              out.a = al * (1 - s / lenFrac * 0.42);
              return;
            }
          }
        }
      });

      if (thick) {
        p.glowLine(-ca * curLen * 0.90, -sa * curLen * 0.90, ca * curLen * 0.90, sa * curLen * 0.90, isHoriz ? 9.0 : 8.0, WHITE, isHoriz ? 0.44 : 0.36);
        p.glowLine(-ca * curLen * 0.94, -sa * curLen * 0.94, ca * curLen * 0.94, sa * curLen * 0.94, isHoriz ? 13.0 : 12.0, C[4], 0.30);
      }
    }
  }

  // Sharp directional light shards bursting along trajectories
  if (u < 0.54 && shards) {
    const su = u / 0.54;
    const sDf = clamp((su - 0.42) / 0.58);
    for (let i = 0; i < shards.length; i++) {
      const sh = shards[i];
      const ca = Math.cos(sh.a), sa = Math.sin(sh.a);
      const d0 = sh.r0 + sh.v * (t - t0) * (1 - 0.32 * su);
      const len = sh.len * (1 - 0.52 * su);
      const x0 = ca * d0, y0 = sa * d0, x1 = ca * (d0 + len), y1 = sa * (d0 + len);
      if (sDf > 0) {
        const n = Math.max(2, Math.ceil(len * 0.45));
        for (let k = 0; k <= n; k++) {
          if (rand(i * 29 + k * 11, 7, 29) < Math.pow(sDf, 0.85)) continue;
          const f = k / n;
          p.dot(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, INK_ROSE, Math.max(0.28, 1 - sDf * 0.65));
        }
      } else {
        drawTaperedLance(p, x0, y0, x1, y1, su < 0.18 ? 1.8 : 1.1, su < 0.25 ? WHITE : INK_PEACH, INK_ROSE, 1 - su * 0.42, 0.2);
      }
    }
  }

  // Fluttering sakura & white diamond petals radiating and twinkling across the dark arena
  if (u < 0.96 && petals) {
    const pu = u / 0.96;
    for (let i = 0; i < petals.length; i++) {
      const pt = petals[i];
      const ageT = t - t0;
      const dist = pt.r0 + pt.v * ageT * (1 - 0.44 * pu);
      const px = Math.cos(pt.a) * dist + Math.sin(ageT * pt.freq + pt.ph) * 5.5;
      const py = Math.sin(pt.a) * dist + Math.cos(ageT * pt.freq * 0.8 + pt.ph) * 4.2 + (hasHorizon ? ageT * 16 : 0);
      const tw = 0.60 + 0.40 * Math.sin(ageT * 24 + pt.ph);
      const alpha = (1 - smooth(0.64, 1.0, pu)) * tw;
      if (alpha < 0.16) continue;
      const sz = pt.sz * (1 - 0.36 * pu);
      const col = pu < 0.24 ? WHITE : (i & 1 ? INK_PEACH : INK_ROSE);
      const coreCol = pu < 0.38 ? WHITE : pu < 0.72 ? INK_PEACH : INK_ROSE;
      const rx = Math.round(px), ry = Math.round(py);
      if (sz >= 2.2) {
        p.dot(rx, ry, coreCol, alpha);
        p.dot(rx - 1, ry, col, alpha * 0.92);
        p.dot(rx + 1, ry, col, alpha * 0.92);
        p.dot(rx, ry - 1, col, alpha);
        p.dot(rx, ry + 1, INK_CRIM, alpha * 0.88);
        if (sz >= 3.2) {
          p.dot(rx, ry - 2, coreCol, alpha * 0.78);
          p.dot(rx, ry + 2, INK_CRIM, alpha * 0.70);
          p.dot(rx - 2, ry, INK_ROSE, alpha * 0.55);
          p.dot(rx + 2, ry, INK_ROSE, alpha * 0.55);
        }
      } else {
        p.dot(rx, ry, col, alpha);
      }
    }
  }

  // Central Royal Diamond Corona at [0, 0]
  if (u < 0.32) {
    const fk = 1 - u / 0.32;
    const ek = Math.pow(fk, 1.10);
    const mLen = hasHorizon ? (thick ? 106 : 58) : (thick ? 92 : 52);
    const dLen = hasHorizon ? (thick ? 64 : 35) : (thick ? 56 : 30);
    const cRad = hasHorizon ? (thick ? 10.4 : 5.6) : (thick ? 8.8 : 5.2);
    drawRoyalStar(p, 0, 0, mLen * ek, dLen * ek, cRad * ek, 0, clamp(fk * 1.15, 0, 1), thick ? (hasHorizon ? 0.96 : 0.92) : 0.55, C);
  }
}

// ---- CRIT-ONLY ORIGINAL 3-ACT HELPERS ("聖剣デュランダル・天涯両断") ----

// Razor-clean 4-point Imperial Diamond Heart (zero 16-ray fuzzy speckles for crisp Impact Frame B)
function drawCritDiamondHeart(p, cx, cy, mainLen, coreR, C) {
  const B = Math.ceil(mainLen + 4);
  p.shade(cx - B, cy - B, cx + B, cy + B, (x, y, out) => {
    const dx = Math.abs(x - cx), dy = Math.abs(y - cy);
    if (dx > mainLen || dy > mainLen) return;

    let hit = 0, col = 0, lcol = 0, lk = 0;

    // Sharp horizontal & vertical imperial needle rays
    const hwH = Math.max(0.7, coreR * 0.52 * Math.pow(Math.max(0, 1 - dx / mainLen), 1.35));
    const hwV = Math.max(0.7, coreR * 0.52 * Math.pow(Math.max(0, 1 - dy / mainLen), 1.35));
    if (dy <= hwH) {
      const f = dx / mainLen, e = dy / hwH;
      hit = (1 - f * 0.42) * (1 - e * 0.30);
      col = f < 0.45 && e < 0.58 ? WHITE : f < 0.72 && e < 0.78 ? INK_PEACH : f < 0.90 ? INK_ROSE : INK_CRIM;
      if (f < 0.55 && e < 0.65) { lcol = WHITE; lk = 0.70 * (1 - f); }
    } else if (dx <= hwV) {
      const f = dy / mainLen, e = dx / hwV;
      hit = (1 - f * 0.42) * (1 - e * 0.30);
      col = f < 0.45 && e < 0.58 ? WHITE : f < 0.72 && e < 0.78 ? INK_PEACH : f < 0.90 ? INK_ROSE : INK_CRIM;
      if (f < 0.55 && e < 0.65) { lcol = WHITE; lk = 0.70 * (1 - f); }
    }

    // Faceted 4-edge diamond heart
    const diam = (dx + dy) / (coreR * 1.48);
    if (diam <= 1.0) {
      hit = 1.0;
      if (diam < 0.46) {
        col = WHITE; lcol = WHITE; lk = 0.95;
      } else if (diam < 0.72) {
        col = INK_PEACH; lcol = C[5]; lk = 0.55;
      } else if (diam < 0.90) {
        col = INK_ROSE;
      } else {
        col = INK_CRIM;
      }
    }

    if (hit <= 0) return;
    out.c = col;
    out.a = clamp(hit, 0, 1);
    if (lk > 0) { out.l = lcol; out.k = lk; }
  });

  p.glow(cx, cy, 42, WHITE, 0.85);
  p.glow(cx, cy, 18, WHITE, 0.55);
}

// Act 1 (f1..f5): Tall crystalline Holy Greatsword silhouette behind/above Tofu,
// 2 tilted contracting royal light-halos into guard [0,-40], upward sakura sparks, and f5 royal diamond glint.
function drawCritBladeManifest(p, C, u) {
  const va = 0.30 * Math.sin(clamp(u) * Math.PI * 0.90);
  const vx = 215, vy = 124;
  for (let y = -vy; y <= vy; y += 3) {
    const ny = y / vy;
    for (let x = -vx + (y & 2 ? 1 : 0); x <= vx; x += 3) {
      const nx = x / vx, d = Math.hypot(nx, ny);
      if (d > 1) continue;
      const centerClear = smooth(0.26, 0.60, d);
      p.dot(x, y, INK_DARK, va * (1 - d * d) * (0.16 + 0.84 * centerClear));
    }
  }

  const gy = -40; // crossguard anchor [0, -40]
  const tipY = -128;
  const pomY = -7;
  const build = ease.outCubic(clamp(u / 0.58));
  const shimmer = 0.88 + 0.12 * Math.sin(u * 18);

  // 1. Sculpted vertical crystalline Holy Greatsword silhouette
  const guardSpan = 44.0;
  p.shade(-50, tipY - 4, 50, pomY + 6, (x, y, out) => {
    const ax = Math.abs(x);
    let hit = 0, col = 0, lcol = 0, lk = 0;

    if (y <= gy && y >= tipY) {
      const bf = (gy - y) / (gy - tipY);
      if (bf <= build + 0.04) {
        const edgeFade = bf > build - 0.08 ? clamp((build + 0.04 - bf) / 0.12) : 1;
        let hw;
        if (bf < 0.12) {
          hw = 9.5 + 3.0 * (bf / 0.12);
        } else if (bf < 0.72) {
          hw = 12.5 - 3.6 * ((bf - 0.12) / 0.60);
        } else {
          const tf = (bf - 0.72) / 0.28;
          hw = 8.9 * Math.pow(Math.max(0, 1 - tf), 0.86);
        }
        if (ax <= hw && hw >= 0.4) {
          const q = ax / hw;
          if (q < 0.16) {
            col = u > 0.55 ? WHITE : INK_PEACH;
            lcol = WHITE; lk = 0.76 * u;
          } else if (q < 0.44) {
            col = (y & 3) === 0 ? INK_CRIM : INK_STEEL;
            if (q > 0.34) col = INK_DARK;
          } else if (q < 0.76) {
            col = bf > 0.52 || u > 0.62 ? INK_ROSE : INK_CRIM;
          } else {
            col = u > 0.38 ? WHITE : INK_PEACH;
            lcol = C[4]; lk = 0.48;
          }
          hit = edgeFade * (0.76 + 0.24 * clamp(u * 1.4));
        }
      }
    }

    // Winged Royal Crossguard centered at [0, -40]
    const wingReach = guardSpan * ease.outCubic(clamp(u / 0.46));
    if (ax <= wingReach) {
      const wf = ax / guardSpan;
      const gCenterY = gy - 10.0 * Math.pow(wf, 1.15);
      const gHalfH = Math.max(0.6, (ax < 11 ? 5.6 : 4.6 * (1 - wf * 0.70)));
      const dy = y - gCenterY;
      if (Math.abs(dy) <= gHalfH) {
        const v = Math.abs(dy) / gHalfH;
        if (dy < 0 && v > 0.36) {
          col = WHITE; lcol = WHITE; lk = 0.60;
        } else if (v < 0.44) {
          col = ax < 8 ? INK_PEACH : INK_CRIM;
        } else {
          col = INK_STEEL;
        }
        hit = Math.max(hit, 0.88 * clamp(u * 1.6));
      }
    }

    // Grip & Diamond Pommel
    if (y > gy && y <= pomY + 4 && u > 0.10) {
      const gu = clamp((u - 0.10) / 0.42);
      if (y <= gy + 28 * gu) {
        if (y < pomY - 3 && ax <= 2.8) {
          col = ax < 1.1 ? INK_CRIM : INK_DARK;
          hit = Math.max(hit, 0.85);
        } else {
          const pd = (ax + Math.abs(y - pomY)) / 5.6;
          if (pd <= 1.0) {
            col = pd < 0.42 ? INK_PEACH : pd < 0.78 ? INK_ROSE : INK_STEEL;
            hit = Math.max(hit, 0.90);
          }
        }
      }
    }

    if (hit <= 0.04) return;
    out.c = col;
    out.a = clamp(hit * shimmer, 0, 1);
    if (lk > 0) { out.l = lcol; out.k = lk; }
  });

  // 2. Two tilted royal light-halos contracting crisply into guard [0, -40]
  const haloConfigs = [
    { rot: 0.42, sy: 0.30, r0: 128, r1: 26, spin: 0.95, delay: 0.00 },
    { rot: -0.42, sy: 0.30, r0: 108, r1: 20, spin: -1.10, delay: 0.05 },
  ];
  for (let hi = 0; hi < haloConfigs.length; hi++) {
    const hc = haloConfigs[hi];
    const hu = clamp((u - hc.delay) / (1 - hc.delay));
    if (hu <= 0.02) continue;
    const R = hc.r0 - (hc.r0 - hc.r1) * ease.outCubic(hu);
    const c = Math.cos(hc.rot), sn = Math.sin(hc.rot);
    const B = Math.ceil(R + 10);
    const rotOff = hc.spin * hu;
    p.shade(-B, gy - B, B, gy + B, (x, y, out) => {
      const dx = x, dy = y - gy;
      const lx = dx * c + dy * sn;
      const ly = (-dx * sn + dy * c) / hc.sy;
      const r = Math.hypot(lx, ly);
      const halfT = 2.0 + 0.65 * hu;
      const dr = Math.abs(r - R);
      if (dr > halfT) return;
      const ang = Math.atan2(ly, lx) + rotOff;
      const seg = Math.abs(Math.sin(ang * 2));
      if (seg < 0.20) return;
      const q = dr / halfT;
      out.c = q < 0.42 ? WHITE : q < 0.76 ? INK_PEACH : INK_ROSE;
      out.a = clamp((1 - q * 0.58) * (0.72 + 0.28 * hu) * smooth(0.20, 0.34, seg), 0, 1);
      if (q < 0.45) { out.l = WHITE; out.k = 0.65 * hu; }
    });
    for (let k = 0; k < 4; k++) {
      const a = k * (Math.PI * 0.5) + 0.55 - rotOff;
      const lx = Math.cos(a) * R, ly = Math.sin(a) * R * hc.sy;
      const tx = lx * c - ly * sn, ty = gy + lx * sn + ly * c;
      p.dot(tx, ty, WHITE, 0.96);
      p.dot(tx + 1, ty, INK_PEACH, 0.78);
      p.dot(tx - 1, ty, INK_PEACH, 0.78);
      p.dot(tx, ty - 1, INK_PEACH, 0.78);
      p.dot(tx, ty + 1, INK_ROSE, 0.72);
    }
  }

  // 3. Upward-drifting sakura crystal sparks rising around the manifesting blade
  for (let i = 0; i < 22; i++) {
    const sx = ((i % 2 === 0 ? -1 : 1) * (14 + ((i * 23) % 56)));
    const startY = 58 - (i % 6) * 14;
    const rise = (u * 145 + i * 8) % 180;
    const py = startY - rise;
    if (py < tipY - 10 || py > 62) continue;
    const drift = Math.sin(u * 12 + i * 1.7) * 3.8;
    const px = sx + drift;
    const col = i % 3 === 0 ? WHITE : i % 3 === 1 ? INK_PEACH : INK_ROSE;
    const al = 0.65 + 0.35 * Math.sin(u * Math.PI);
    p.dot(px, py, col, al);
    if (i % 3 === 0) {
      p.dot(px, py - 1, WHITE, al * 0.90);
      p.dot(px, py + 1, INK_ROSE, al * 0.80);
      p.dot(px - 1, py, INK_PEACH, al * 0.75);
      p.dot(px + 1, py, INK_PEACH, al * 0.75);
    }
  }

  // 4. Sharp royal diamond glint + crossguard flash on f5
  if (u > 0.68) {
    const gk = ease.outCubic((u - 0.68) / 0.32);
    drawTaperedLance(p, -58 * gk, gy, 58 * gk, gy, 1.6 * gk, WHITE, INK_PEACH, 0.95 * gk, 0.35);
    drawRoyalStar(p, 0, gy, 52 * gk, 27 * gk, 7.2 * gk, 0, 1.0, 0.94 * gk, C);
    drawRoyalStar(p, 0, tipY + 2, 24 * gk, 12 * gk, 3.4 * gk, 0, 0.95, 0.70 * gk, C);
  }
}

// Act 2 (f6 Cut 1, f8 Cut 2): Grand arena-wide horizontal-elliptical greatsword sweep (±210px)
function drawWideSweepCrescent(p, cfg, t, C) {
  const u = t - cfg.t0;
  if (u < 0 || u > cfg.sweep + cfg.hold + cfg.trail) return;

  const dx = cfg.x1 - cfg.x0, dy = cfg.y1 - cfg.y0;
  const fullL = Math.hypot(dx, dy) || 1;
  const halfL = fullL * 0.5;
  const ux = dx / fullL, uy = dy / fullL;
  const nx = -uy, ny = ux;
  const mx = (cfg.x0 + cfg.x1) * 0.5, my = (cfg.y0 + cfg.y1) * 0.5;
  const side = Math.sign(cfg.bow) || 1;

  const head = ease.outExpo(clamp(u / cfg.sweep));
  const thick = u < cfg.sweep + cfg.hold;
  const afterU = clamp((u - cfg.sweep - cfg.hold) / cfg.trail);
  const sMin = thick ? -1 : -1 + 2 * smooth(0.05, 0.85, afterU) * 0.70;
  const sMax = -1 + 2 * head;

  if (thick && sMax > sMin + 0.02) {
    const padX = 24, padY = Math.abs(cfg.bow) + cfg.W + 24;
    p.shade(
      Math.min(cfg.x0, cfg.x1) - padX, Math.min(cfg.y0, cfg.y1) - padY,
      Math.max(cfg.x0, cfg.x1) + padX, Math.max(cfg.y0, cfg.y1) + padY,
      (x, y, out) => {
        const px = x - mx, py = y - my;
        const s = (px * ux + py * uy) / halfL;
        if (s < sMin || s > sMax) return;
        const v = (s - sMin) / Math.max(0.01, sMax - sMin);
        const belly = Math.pow(Math.sin(Math.PI * Math.pow(v, 0.96)), 0.45);
        const w = cfg.W * belly;
        if (w < 0.45) return;

        const n = px * nx + py * ny;
        const spineN = cfg.bow * (1 - s * s);
        const slope = (-2 * cfg.bow * s) / halfL;
        const invScale = 1 / Math.sqrt(1 + slope * slope);
        const edgeN = spineN + side * w * 0.36;
        const dIn = side * (edgeN - n) * invScale;
        if (dIn < 0) return;

        const q = dIn / w;
        const wakeArch = Math.pow(Math.sin(Math.PI * v), 1.28);
        const wakeMaxQ = 1.0 + 0.38 * wakeArch;
        if (q > wakeMaxQ) return;

        const tailAlpha = Math.min(1, v / 0.09);
        const flow = noise2(s * 6.5 - u * 18, q * 14.0, cfg.seed);
        const fine = noise2(s * 13.0 - u * 24, q * 24.0, cfg.seed + 23);

        if (q <= 1.0) {
          if (q < 0.22) {
            out.c = WHITE; out.l = WHITE; out.k = 0.96;
          } else if (q < 0.38) {
            if (flow > 0.42 && q < 0.29) {
              out.c = WHITE; out.l = WHITE; out.k = 0.58;
            } else {
              out.c = flow < -0.35 ? INK_ROSE : INK_PEACH;
              out.l = C[5]; out.k = 0.42;
            }
          } else if (q < 0.65) {
            if (Math.abs(q - 0.50) < 0.030 + flow * 0.012) {
              out.c = fine > 0.16 ? INK_PEACH : INK_ROSE;
              out.l = C[4]; out.k = 0.26;
            } else if (flow > 0.34) {
              out.c = INK_ROSE;
            } else if (flow < -0.48 && q > 0.55) {
              out.c = INK_STEEL;
            } else {
              out.c = INK_CRIM;
            }
          } else {
            const sq = (q - 0.65) / 0.35;
            if (sq > 0.84 || (sq > 0.52 && flow < -0.22)) {
              out.c = INK_DARK;
            } else if (flow > 0.34 && sq < 0.66) {
              out.c = fine > 0.2 ? INK_ROSE : INK_CRIM;
            } else {
              out.c = INK_STEEL;
            }
          }
          out.a = tailAlpha;
        } else {
          const wq = (q - 1.0) / Math.max(0.01, wakeMaxQ - 1.0);
          const wakeAlpha = (1 - wq) * (1 - wq * 0.30) * 0.86 * tailAlpha * smooth(0.05, 0.28, v);
          if (wakeAlpha <= 0.05) return;
          out.c = wq < 0.32 ? (flow > 0.2 ? INK_CRIM : INK_STEEL) : wq < 0.68 ? (flow > 0.28 ? INK_ROSE : INK_CRIM) : (flow > 0.15 ? INK_PEACH : INK_ROSE);
          out.a = wakeAlpha;
        }
      }
    );

    for (let i = 2; i <= 44; i++) {
      const f = i / 46;
      const s = sMin + (sMax - sMin) * f;
      const belly = Math.pow(Math.sin(Math.PI * Math.pow(f, 0.96)), 0.45);
      const nPos = cfg.bow * (1 - s * s) + side * (cfg.W * belly * 0.36 - 1.5);
      const gx = mx + ux * (s * halfL) + nx * nPos;
      const gy = my + uy * (s * halfL) + ny * nPos;
      p.glow(gx, gy, 5.5, WHITE, 0.32 * belly);
      p.glow(gx, gy, 9.5, C[4], 0.22 * belly);
    }

    // Gleaming sakura crystal shards scattered along the sweep trajectory
    if (cfg.shards) {
      for (let i = 0; i < cfg.shards.length; i++) {
        const sh = cfg.shards[i];
        const ca = Math.cos(sh.a), sa = Math.sin(sh.a);
        const x0 = sh.x, y0 = sh.y;
        const x1 = x0 + ca * sh.len, y1 = y0 + sa * sh.len;
        drawTaperedLance(p, x0, y0, x1, y1, 1.7, WHITE, INK_PEACH, 0.94, 0.28);
      }
    }
    return;
  }

  // Fast cooling filament -> crisp 点間引き dissipation (vanishes cleanly so f9..f10 horizon beam is pristine)
  const cool = afterU;
  if (cool < 0.32) {
    const snap = 1 - cool / 0.32;
    const padX = 12, padY = Math.abs(cfg.bow) + cfg.W * 0.4 + 12;
    const wThin = 2.4 * snap + 0.5;
    p.shade(
      Math.min(cfg.x0, cfg.x1) - padX, Math.min(cfg.y0, cfg.y1) - padY,
      Math.max(cfg.x0, cfg.x1) + padX, Math.max(cfg.y0, cfg.y1) + padY,
      (x, y, out) => {
        const px = x - mx, py = y - my;
        const s = (px * ux + py * uy) / halfL;
        if (s < sMin || s > 1) return;
        const v = (s - sMin) / Math.max(0.01, 1 - sMin);
        const belly = Math.pow(Math.sin(Math.PI * v), 0.52);
        const n = px * nx + py * ny;
        const spineN = cfg.bow * (1 - s * s);
        const slope = (-2 * cfg.bow * s) / halfL;
        const edgeN = spineN + side * (cfg.W * belly * 0.36);
        const d = Math.abs(n - edgeN) / Math.sqrt(1 + slope * slope);
        const hw = wThin * belly;
        if (d > hw || hw < 0.35) return;
        const q = d / hw;
        out.c = q < 0.45 ? (cool < 0.14 ? INK_PEACH : INK_ROSE) : INK_CRIM;
        out.a = (0.36 + 0.56 * snap) * (1 - q * 0.55) * Math.min(1, v / 0.15);
      }
    );
  }

  if (cool > 0.18) {
    const df = clamp((cool - 0.18) / 0.82);
    const steps = 140;
    for (let i = 0; i <= steps; i++) {
      const k = i / steps;
      const s = -1 + 2 * k;
      if (s < sMin) continue;
      const v = (s - sMin) / Math.max(0.01, 1 - sMin);
      const belly = Math.pow(Math.sin(Math.PI * v), 0.52);
      const keep = 0.22 + 0.78 * belly;
      if (rand(cfg.seed * 41 + i * 17, 11, 29) < Math.pow(df, 0.78) / keep) continue;
      const nPos = cfg.bow * (1 - s * s) + side * (cfg.W * belly * 0.36);
      const px = mx + ux * (s * halfL) + nx * nPos;
      const py = my + uy * (s * halfL) + ny * nPos;
      const col = df < 0.28 ? INK_PEACH : df < 0.60 ? INK_ROSE : df < 0.84 ? INK_CRIM : INK_STEEL;
      p.dot(px, py, col, Math.max(0.24, (1 - df * 0.72) * (0.42 + 0.58 * belly)));
    }
  }
}

// Act 3 Tension Hold (f9..f10): Far-left royal sword-star [-200, -4] ignites and fires
// a razor-thin horizon targeting beam straight across Tofu [0, 0] to [+205, -4].
function drawTensionHorizonHold(p, C, t, tStart, tEnd) {
  const hu = clamp((t - tStart) / (tEnd - tStart));
  const sx = -200, sy = -4;
  const ex = 216;
  const surge = ease.outCubic(clamp(hu * 1.15));

  for (let i = 0; i < 10; i++) {
    const a = (i / 10) * TAU + hu * 0.35;
    const d1 = 44 * (1 - ease.inQuad(hu)) + 4;
    const d0 = d1 + 18 * (i % 2 === 0 ? 1.0 : 0.65);
    p.line(sx + Math.cos(a) * d0, sy + Math.sin(a) * d0, sx + Math.cos(a) * d1, sy + Math.sin(a) * d1, hu > 0.45 ? WHITE : INK_PEACH, 0.72 + 0.28 * hu);
  }

  const beamFrac = ease.outCubic(clamp(hu * 1.85));
  const bx1 = sx + (ex - sx) * beamFrac;
  drawTaperedLance(p, sx, sy, bx1, sy, 1.45 + 0.80 * surge, WHITE, INK_PEACH, 0.98, 0.44);
  p.glowLine(sx, sy, bx1, sy, 4.5, WHITE, 0.36 + 0.16 * surge);

  drawRoyalStar(p, sx, sy, 44 + 18 * surge, 23 + 10 * surge, 6.4 + 1.8 * surge, 0, 1.0, 0.94, C);

  if (hu > 0.38) {
    const lk = (hu - 0.38) / 0.62;
    drawRoyalStar(p, 0, sy, 24 * lk + 6, 11 * lk + 3, 3.6 * lk + 1.2, 0, 0.96, 0.80 * lk, C);
  }
}

// Act 3 Climax & Aftermath (f11..f27):
//   f11: Monumental 480px Full-Width Horizontal-Swept Holy Greatsword Wave + Vertical Holy Severance Flash + Crisp Diamond Heart
//   f12..f13: 2-frame Dark-Indigo/Crimson Hollow Spatial Cleft recoil + expanding diamond shock-glint
//   f14..f27: 点間引き & 24 luminous sakura/white diamond petals drifting across the cleaved arena.
function drawHorizonMountainCleave(p, C, t, T3, shards, petals) {
  const u = t - T3;
  if (u < 0 || u >= 0.73) return;

  // Swept horizontal-crescent trajectory: rising gracefully from left (+8) through center (-2) to fierce high right (-15)
  const yMidOf = (x) => {
    const nx = x / 240;
    return -2 - 11.5 * Math.sin(nx * 1.05) + 3.5 * nx * nx;
  };
  // Asymmetric sweeping blade-wave thickness: needle-tailed on left, thick belly (+20), flaring into a fierce razor wing exiting the right edge!
  const envOf = (x) => {
    if (x < 20) {
      const lf = clamp((x + 240) / 260, 0, 1);
      return 0.10 + 0.90 * Math.pow(Math.sin(lf * Math.PI * 0.5), 0.72);
    }
    const rf = clamp((x - 20) / 220, 0, 1);
    return 1.0 - 0.74 * Math.pow(rf, 1.38); // keeps ~0.26 (~15px) fierce swept wing slicing right off screen edge!
  };

  // ---- f11 CLIMAX (u < 0.039s) ----
  if (u < 0.039) {
    const maxW = 58;
    p.shade(-240, -72, 239, 72, (x, y, out) => {
      const ym = yMidOf(x);
      const w = maxW * envOf(x);
      // Swept blade asymmetry: razor cutting crest on top, sculpted body & trailing steel bevel below
      const yTop = ym - w * 0.42;
      const q = (y - yTop) / w;
      const wakeArch = Math.pow(Math.max(0, 1 - Math.pow((x - 16) / 256, 2)), 0.75);
      const wakeMaxQ = 1.0 + 0.36 * wakeArch;
      const upperShear = -0.14 * wakeArch;
      if (q < upperShear || q > wakeMaxQ) return;

      const flow = noise2(x * 0.055, q * 13.0, 77);
      const fine = noise2(x * 0.12, q * 24.0, 109);

      if (q < 0) {
        const uq = q / upperShear;
        if (uq < 0.42 && fine > 0.12) {
          out.c = uq < 0.18 ? WHITE : INK_PEACH;
          out.a = 0.85 * (1 - uq);
        }
        return;
      }

      if (q <= 1.0) {
        if (q < 0.25) {
          out.c = WHITE; out.l = WHITE; out.k = 1.05;
        } else if (q < 0.42) {
          if (flow > 0.38 && q < 0.33) {
            out.c = WHITE; out.l = WHITE; out.k = 0.65;
          } else {
            out.c = flow < -0.34 ? INK_ROSE : INK_PEACH;
            out.l = C[5]; out.k = 0.48;
          }
        } else if (q < 0.70) {
          if (Math.abs(q - 0.51) < 0.032 + flow * 0.014) {
            out.c = fine > 0.10 ? INK_PEACH : INK_ROSE;
            out.l = C[4]; out.k = 0.28;
          } else if (flow > 0.32) {
            out.c = INK_ROSE;
          } else if (flow < -0.48 && q > 0.57) {
            out.c = INK_STEEL;
          } else {
            out.c = INK_CRIM;
          }
        } else {
          const sq = (q - 0.70) / 0.30;
          if (sq > 0.82 || (sq > 0.50 && flow < -0.20)) {
            out.c = INK_DARK;
          } else if (flow > 0.34 && sq < 0.64) {
            out.c = fine > 0.16 ? INK_ROSE : INK_CRIM;
          } else {
            out.c = INK_STEEL;
          }
        }
        out.a = 1.0;
      } else {
        // Lush 4x4 Bayer sakura wake trailing cleanly below the wave (avoiding center clutter for razor-crisp Impact B!)
        if (Math.abs(x) < 18) return;
        const wq = (q - 1.0) / Math.max(0.01, wakeMaxQ - 1.0);
        const wakeAlpha = (1 - wq) * (1 - wq * 0.28) * 0.84;
        if (wakeAlpha <= 0.05) return;
        out.c = wq < 0.32 ? (flow > 0.2 ? INK_CRIM : INK_STEEL) : wq < 0.68 ? (flow > 0.28 ? INK_ROSE : INK_CRIM) : (flow > 0.15 ? INK_PEACH : INK_ROSE);
        out.a = wakeAlpha;
      }
    });

    // Luminous cutting crest along the swept horizontal wave
    for (let x = -226; x <= 232; x += 14) {
      const yCrest = yMidOf(x) - maxW * envOf(x) * 0.30;
      p.glow(x, yCrest, 8.0, WHITE, 0.36);
      p.glow(x, yCrest, 13.5, C[4], 0.24);
    }

    // ONE Crisp, Towering Vertical Holy Severance Flash dead-center on Tofu [0, -2]
    const vTop = -135, vBot = 132, vMaxHW = 7.4;
    p.shade(-11, vTop, 11, vBot, (x, y, out) => {
      const yn = y < -2 ? (-2 - y) / (-2 - vTop) : (y + 2) / (vBot + 2);
      if (yn < 0 || yn > 1) return;
      const hw = Math.max(0.6, vMaxHW * Math.pow(1 - yn, 1.10));
      const ax = Math.abs(x);
      if (ax > hw) return;
      const v = ax / hw;
      out.c = v < 0.46 ? WHITE : v < 0.74 ? INK_PEACH : v < 0.90 ? INK_ROSE : INK_CRIM;
      out.a = 1.0;
      if (v < 0.52) { out.l = WHITE; out.k = 0.85 * (1 - yn * 0.38); }
    });
    p.glowLine(0, vTop + 4, 0, vBot - 4, 11, WHITE, 0.44);

    // Razor-clean 4-point Imperial Diamond Heart anchoring the Horizontal Cleave + Vertical Severance Cross
    drawCritDiamondHeart(p, 0, -2, 102, 12.2, C);

    // Wide sweeping sakura & white crystal shards blasting visibly outward across the arena
    if (shards) {
      for (let i = 0; i < shards.length; i++) {
        const sh = shards[i];
        const ca = Math.cos(sh.a), sa = Math.sin(sh.a);
        const x0 = ca * sh.r0, y0 = -2 + sa * sh.r0;
        const x1 = ca * (sh.r0 + sh.len), y1 = -2 + sa * (sh.r0 + sh.len);
        drawTaperedLance(p, x0, y0, x1, y1, 2.2, WHITE, INK_PEACH, 0.96, 0.32);
      }
    }
    return;
  }

  // ---- f12..f13 (2-Frame Recoil Punch: Hollow Spatial Cleft + Expanding Diamond Shock-Glint) ----
  if (u < 0.122) {
    const isF12 = u < 0.080;
    const cleftMaxHW = isF12 ? 14.5 : 7.0;
    p.shade(-239, -36, 239, 36, (x, y, out) => {
      const ym = yMidOf(x);
      const hw = Math.max(0.8, cleftMaxHW * envOf(x));
      const d = Math.abs(y - ym);
      if (d > hw) return;
      const q = d / hw;
      if (q < 0.62) {
        out.c = q < 0.44 ? INK_DARK : INK_CRIM;
        out.a = isF12 ? 0.98 : 0.90;
      } else if (q < 0.86) {
        out.c = isF12 ? WHITE : INK_PEACH;
        out.l = WHITE; out.k = isF12 ? 0.76 : 0.44;
        out.a = 1.0;
      } else {
        out.c = isF12 ? INK_PEACH : INK_ROSE;
        out.a = 0.94;
      }
    });

    const vHW = isF12 ? 2.8 : 1.4;
    drawTaperedLance(p, 0, -130, 0, 128, vHW, isF12 ? WHITE : INK_PEACH, INK_ROSE, isF12 ? 0.94 : 0.80, isF12 ? 0.38 : 0.20);

    const diamR = isF12 ? 44 : 64;
    const diamThick = isF12 ? 2.5 : 1.4;
    const DB = Math.ceil(diamR + 4);
    p.shade(-DB, -2 - DB, DB, -2 + DB, (x, y, out) => {
      const md = Math.abs(x) + Math.abs(y + 2);
      const dr = Math.abs(md - diamR);
      if (dr > diamThick) return;
      const v = dr / diamThick;
      out.c = v < 0.48 ? (isF12 ? WHITE : INK_PEACH) : INK_ROSE;
      out.a = (isF12 ? 0.96 : 0.78) * (1 - v * 0.55);
      if (v < 0.45 && isF12) { out.l = WHITE; out.k = 0.55; }
    });

    drawCritDiamondHeart(p, 0, -2, isF12 ? 56 : 36, isF12 ? 6.0 : 3.8, C);
  } else if (u < 0.58) {
    // ---- f16..f26: Crisp 点間引き dissolution of the horizontal cleft rim-threads & vertical spire ----
    const f = clamp((u - 0.122) / (0.58 - 0.122));
    const steps = 160;
    for (let i = 0; i <= steps; i++) {
      const k = i / steps;
      const x = -232 + 464 * k;
      const ym = yMidOf(x);
      const env = envOf(x);
      const keep = 0.22 + 0.78 * env;
      for (const sgn of [-1, 1]) {
        if (rand(i * 37 + (sgn > 0 ? 13 : 29), 17, 31) < Math.pow(f, 0.82) / keep) continue;
        const py = ym + sgn * 3.8 * env;
        const col = f < 0.28 ? INK_PEACH : f < 0.58 ? INK_ROSE : f < 0.82 ? INK_CRIM : INK_STEEL;
        p.dot(x, py, col, Math.max(0.26, (1 - f * 0.65) * (0.4 + 0.6 * env)));
      }
    }
    const vSteps = 90;
    for (let i = 0; i <= vSteps; i++) {
      const k = i / vSteps;
      const centerBias = 1 - Math.abs(k - 0.5) * 0.8;
      if (rand(i * 43 + 19, 13, 29) < Math.pow(f, 0.80) / Math.max(0.20, centerBias)) continue;
      const py = -126 + 252 * k;
      const col = f < 0.30 ? INK_PEACH : f < 0.62 ? INK_ROSE : INK_STEEL;
      p.dot(0, py, col, Math.max(0.25, (1 - f * 0.68) * centerBias));
    }
  }

  // Outward-blasting crystal shards cooling via 点間引き (f12..f16)
  if (u >= 0.039 && u < 0.28 && shards) {
    const su = (u - 0.039) / (0.28 - 0.039);
    const sDf = clamp((su - 0.22) / 0.78);
    for (let i = 0; i < shards.length; i++) {
      const sh = shards[i];
      const ca = Math.cos(sh.a), sa = Math.sin(sh.a);
      const d0 = sh.r0 + sh.v * u * (1 - 0.28 * su);
      const len = sh.len * (1 - 0.48 * su);
      const x0 = ca * d0, y0 = -2 + sa * d0;
      const x1 = ca * (d0 + len), y1 = -2 + sa * (d0 + len);
      if (sDf > 0) {
        const n = Math.max(2, Math.ceil(len * 0.42));
        for (let k = 0; k <= n; k++) {
          if (rand(i * 31 + k * 13, 7, 29) < Math.pow(sDf, 0.84)) continue;
          const f = k / n;
          p.dot(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, su < 0.5 ? INK_PEACH : INK_ROSE, Math.max(0.28, 1 - sDf * 0.65));
        }
      } else {
        drawTaperedLance(p, x0, y0, x1, y1, 1.4, INK_PEACH, INK_ROSE, 0.90, 0.18);
      }
    }
  }

  // Graceful 24-petal luminous sakura & white diamond cascade across the cleaved arena (f14..f29, 30f)
  if (u >= 0.039 && u < 0.755 && petals) {
    const pu = (u - 0.039) / (0.755 - 0.039);
    for (let i = 0; i < petals.length; i++) {
      const pt = petals[i];
      const ageT = u - 0.039;
      const driftX = pt.x0 + pt.vx * ageT * (1 - 0.34 * pu) + Math.sin(ageT * pt.freq + pt.ph) * 7.0;
      const driftY = pt.y0 + pt.vy * ageT + Math.cos(ageT * pt.freq * 0.8 + pt.ph) * 4.5;
      const tw = 0.68 + 0.32 * Math.sin(ageT * 20 + pt.ph);
      const alpha = (1 - smooth(0.68, 1.0, pu)) * tw;
      if (alpha < 0.14) continue;
      const sz = pt.sz * (1 - 0.30 * pu);
      const col = pu < 0.22 ? WHITE : (i & 1 ? INK_PEACH : INK_ROSE);
      const coreCol = pu < 0.38 ? WHITE : pu < 0.74 ? INK_PEACH : INK_ROSE;
      const rx = Math.round(driftX), ry = Math.round(driftY);
      if (sz >= 2.1) {
        p.dot(rx, ry, coreCol, alpha);
        p.dot(rx - 1, ry, col, alpha * 0.95);
        p.dot(rx + 1, ry, col, alpha * 0.95);
        p.dot(rx, ry - 1, col, alpha);
        p.dot(rx, ry + 1, INK_CRIM, alpha * 0.90);
        if (sz >= 3.0) {
          p.dot(rx, ry - 2, coreCol, alpha * 0.82);
          p.dot(rx, ry + 2, INK_CRIM, alpha * 0.74);
          p.dot(rx - 2, ry, INK_ROSE, alpha * 0.56);
          p.dot(rx + 2, ry, INK_ROSE, alpha * 0.56);
        }
      } else {
        p.dot(rx, ry, col, alpha);
      }
    }
  }
}

function createCrit(C, Rg, ps) {
  const T1 = 0.272; // Cut 1 (f7: 0.292s)
  const T2 = 0.355; // Cut 2 (f9: 0.375s)
  const T3 = 0.522; // CLIMAX (f13: 0.542s, 30f total)

  // Act 2 Cut 1: rising low-to-high wide horizontal-elliptical sweep [-210, +52] -> [+210, -56]
  const SWEEP1 = {
    x0: -210, y0: 52, x1: 210, y1: -56, bow: 38, W: 44,
    t0: T1, sweep: 0.018, hold: 0.020, trail: 0.14, seed: 131,
    shards: null,
  };
  // Act 2 Cut 2: reverse high-to-low grand sweep [-210, -56] -> [+210, +52] + crystal shards
  const SWEEP2 = {
    x0: -210, y0: -56, x1: 210, y1: 52, bow: -38, W: 50,
    t0: T2, sweep: 0.018, hold: 0.020, trail: 0.085, seed: 179,
    shards: Array.from({ length: 12 }, (_, i) => ({
      x: -140 + i * 28 + Rg.range(-8, 8),
      y: -48 + i * 9 + Rg.range(-12, 12),
      a: 0.24 + Rg.range(-0.22, 0.22),
      len: Rg.range(18, 36),
    })),
  };

  // Wide sweeping sakura & white crystal shards blasting visibly outward across the arena on f11
  const climaxShards = Array.from({ length: 14 }, (_, i) => ({
    a: (i < 10 ? (i % 2 === 0 ? 1 : -1) * Rg.range(0.14, 0.46) : Math.PI + (i % 2 === 0 ? 1 : -1) * Rg.range(0.14, 0.40)),
    r0: Rg.range(64, 168),
    v: Rg.range(230, 420),
    len: Rg.range(28, 56),
  }));

  // 24 luminous sakura & white diamond petals drifting across the cleaved arena through f27
  const sakuraPetals = Array.from({ length: 24 }, (_, i) => ({
    x0: Rg.range(-195, 165),
    y0: Rg.range(-62, 40),
    vx: Rg.range(52, 155),
    vy: Rg.range(-16, 44),
    sz: Rg.range(2.8, 4.5),
    freq: Rg.range(9, 17),
    ph: Rg.range(0, TAU),
  }));

  let t = 0, doneA = false, doneB = false, doneC = false;
  return {
    update(dt) {
      t += dt;
      if (!doneA && t >= T1 + SWEEP1.sweep) {
        doneA = true;
        for (let i = 0; i < 12; i++) {
          const a = -0.25 + Rg.range(-0.42, 0.42), sp = Rg.range(180, 380);
          ps.spawn(P.MOTE, 198, -52, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.08, 0.16), i % 2 === 0 ? WHITE : INK_PEACH, 0.72);
        }
      }
      if (!doneB && t >= T2 + SWEEP2.sweep) {
        doneB = true;
        for (let i = 0; i < 14; i++) {
          const a = 0.25 + Rg.range(-0.45, 0.45), sp = Rg.range(200, 420);
          ps.spawn(P.MOTE, 190, 48, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.08, 0.14), i % 2 === 0 ? WHITE : INK_PEACH, 0.76);
          if (i % 2 === 0) {
            const sx = Rg.range(-140, 140);
            ps.spawn(P.STAR, sx, sx * 0.25 - 12, Math.cos(a) * sp * 0.45, Math.sin(a) * sp * 0.45, Rg.range(0.12, 0.20), i % 4 === 0 ? WHITE : INK_PEACH, 1.8);
          }
        }
      }
      if (!doneC && t >= T3 + 0.020) {
        doneC = true;
        for (let i = 0; i < 18; i++) {
          const a = (i < 13 ? Rg.range(-0.34, 0.34) : Math.PI + Rg.range(-0.28, 0.28));
          const sp = Rg.range(240, 480);
          ps.spawn(P.MOTE, Rg.range(-20, 40), Rg.range(-12, 10), Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.18, 0.36), i % 3 === 0 ? WHITE : INK_PEACH, 0.85);
        }
        for (let i = 0; i < 8; i++) {
          const a = Rg.range(-0.40, 0.40);
          const sp = Rg.range(140, 290);
          ps.spawn(P.STAR, Rg.range(-30, 50), Rg.range(-18, 16), Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.28, 0.50), i & 1 ? WHITE : INK_PEACH, 1.9);
        }
      }
      ps.update(dt);
      for (const m of ps.list) if (m.k === P.MOTE) { m.vx -= m.vx * 6.0 * dt; m.vy -= m.vy * 6.0 * dt; }
    },
    draw(p) {
      if (t <= 0.01) return;

      // Act 1 (f1..f5): Holy Blade Manifestation
      if (t < T1) {
        const u = clamp((t - 0.015) / (T1 - 0.015));
        drawCritBladeManifest(p, C, u);
        return;
      }

      // Act 2: Wide Arena-Spanning Sweeps (f6 Cut 1, f8 Cut 2, cooling fast before f9..f10)
      drawWideSweepCrescent(p, SWEEP1, t, C);

      // Reversal glint at top-left [-204, -56] on f7
      if (t >= T1 + 0.044 && t < T2) {
        const hu = clamp((t - (T1 + 0.044)) / (T2 - (T1 + 0.044)));
        const sEnv = 0.45 + 0.55 * Math.sin(hu * Math.PI);
        drawRoyalStar(p, -204, -56, 46 * sEnv, 24 * sEnv, 6.4 * sEnv, -0.18 * hu, 0.98, 0.92 * sEnv, C);
        if (hu > 0.25) {
          const lk = (hu - 0.25) / 0.75;
          drawTaperedLance(p, -204, -56, -204 + 165 * lk, -56 + 42 * lk, 2.0 * lk, WHITE, INK_PEACH, 0.94 * lk, 0.34);
        }
      }

      if (t >= T2) {
        drawWideSweepCrescent(p, SWEEP2, t, C);

        // Act 3 f9..f10: Dramatic Draw-Stillness (far-left sword-star [-200,-4] + horizon targeting beam)
        if (t >= T2 + 0.042 && t < T3) {
          drawTensionHorizonHold(p, C, t, T2 + 0.042, T3);
        }

        // Act 3 f11..f27: Monumental 480px Full-Width Cleave + Hollow Spatial Cleft Recoil + Sakura Cascade
        if (t >= T3) {
          drawHorizonMountainCleave(p, C, t, T3, climaxShards, sakuraPetals);
        }
      }

      ps.draw(p);
    },
  };
}

export function create(o) {
  const C = fit(o.palette, 7), Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 61, sparks: o.sparks }), crit = !!o.crit;
  if (crit) return createCrit(C, Rg, ps);
  // 24fps sync:
  //   Normal: f1..f3 triad windup -> f4 Slash A (0.167s) -> f5 reversal -> f6 X-Cross CLIMAX (0.250s) -> f7..f16 aftermath
  const T1 = crit ? 0.230 : 0.146;
  const T2 = crit ? 0.313 : 0.230;
  const T3 = crit ? 0.438 : -1;

  const R1 = crit ? 136 : 134;
  const SY = 0.80;
  const ROT1 = 0.72;
  const offY1 = R1 * SY * 0.46;
  const cx1 = -Math.sin(ROT1) * offY1;
  const cy1 = Math.cos(ROT1) * offY1;
  const A = {
    cx: cx1, cy: cy1, R: R1, sy: SY, rot: ROT1,
    a0: -3.02, a1: -0.08,
    W: crit ? 78 : 76,
    t0: T1, sweep: 0.022, hold: 0.018, trail: crit ? 0.36 : 0.28,
    snapDur: 0.018, snapCut: 0.84, glowScale: crit ? 1.18 : 1.15, traceFade: crit ? 0.26 : 0.20,
    noiseSeed: 31,
  };

  const R2 = crit ? 152 : 150;
  const ROT2 = -ROT1;
  const offY2 = R2 * SY * 0.44;
  const cx2 = -Math.sin(ROT2) * offY2;
  const cy2 = Math.cos(ROT2) * offY2;
  const B = {
    cx: cx2, cy: cy2, R: R2, sy: SY, rot: ROT2,
    a0: -0.10, a1: -3.08,
    W: crit ? 92 : 90,
    t0: T2, sweep: 0.022, hold: 0.018, trail: crit ? 0.36 : 0.28,
    snapDur: 0.018, snapCut: 0.85, glowScale: crit ? 1.25 : 1.20, traceFade: crit ? 0.26 : 0.22,
    noiseSeed: 53,
  };

  const startA = onArc(A, A.R - 10, A.a0);
  const tipA = tipOf(A);
  const startB = onArc(B, B.R - 10, B.a0);
  const tipB = tipOf(B);

  const shardAngles = crit
    ? [0.68, -2.46, 2.46, -0.68, 0, Math.PI, Math.PI * 0.5, -Math.PI * 0.5, 0.48, 0.88, 2.26, 2.66, -0.48, -2.66]
    : [0.68, -2.46, 2.46, -0.68, 0.50, 0.86, 2.28, 2.64, -0.50, -2.64, 0.34, -2.80];

  const crossShards = shardAngles.map((a) => ({
    a: a + Rg.range(-0.05, 0.05),
    r0: Rg.range(16, 34),
    v: Rg.range(240, crit ? 460 : 420),
    len: Rg.range(20, crit ? 42 : 38),
  }));

  const nPetals = crit ? 26 : 16;
  const sakuraPetals = Array.from({ length: nPetals }, (_, i) => ({
    a: (i / nPetals) * TAU + Rg.range(-0.18, 0.18),
    r0: Rg.range(16, crit ? 66 : 52),
    v: Rg.range(100, crit ? 235 : 210),
    sz: Rg.range(2.4, crit ? 4.4 : 4.0),
    freq: Rg.range(10, 18),
    ph: Rg.range(0, TAU),
  }));

  let t = 0, doneA = false, doneB = false, doneC = false;
  return {
    update(dt) {
      t += dt;
      if (!doneA && t >= T1 + A.sweep) {
        doneA = true;
        for (let i = 0; i < 10; i++) {
          const a = Math.atan2(tipA.dy, tipA.dx) + Rg.range(-0.45, 0.45), sp = Rg.range(180, 380);
          ps.spawn(P.MOTE, tipA.x, tipA.y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.08, 0.16), i % 2 === 0 ? WHITE : INK_PEACH, 0.72);
        }
        const lives = [0.14, 0.19, 0.23, 0.27], fracs = [0.42, 0.62, 0.80, 0.95];
        for (let i = 0; i < lives.length; i++) {
          const a = A.a0 + (A.a1 - A.a0) * fracs[i];
          const [x, y] = onArc(A, A.R - 3, a), [x2, y2] = onArc(A, A.R - 3, a + 0.05);
          const l = Math.hypot(x2 - x, y2 - y) || 1, sp = Rg.range(70, 125);
          ps.spawn(P.MOTE, x, y, ((x2 - x) / l) * sp, ((y2 - y) / l) * sp, lives[i], i & 1 ? INK_PEACH : INK_ROSE, 0.68);
        }
      }
      if (!doneB && t >= T2 + B.sweep) {
        doneB = true;
        for (let i = 0; i < 14; i++) {
          const baseA = i % 2 === 0 ? 0.68 : Math.PI - 0.68;
          const a = baseA + (i % 4 < 2 ? 0 : Math.PI) + Rg.range(-0.26, 0.26);
          const sp = Rg.range(200, 420);
          ps.spawn(P.MOTE, Math.cos(a) * 14, Math.sin(a) * 14, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.10, 0.20), i % 3 === 0 ? WHITE : INK_PEACH, 0.78);
        }
        const lives = [0.24, 0.30, 0.36, 0.43], fracs = [0.40, 0.60, 0.78, 0.95];
        for (let i = 0; i < lives.length; i++) {
          const a = B.a0 + (B.a1 - B.a0) * fracs[i];
          const [x, y] = onArc(B, B.R - 3, a), [x2, y2] = onArc(B, B.R - 3, a - 0.05);
          const l = Math.hypot(x2 - x, y2 - y) || 1, sp = Rg.range(75, 140);
          ps.spawn(P.MOTE, x, y, ((x2 - x) / l) * sp, ((y2 - y) / l) * sp, lives[i], i & 1 ? WHITE : INK_PEACH, 0.75);
          ps.spawn(P.STAR, x, y, ((x2 - x) / l) * sp * 0.4, ((y2 - y) / l) * sp * 0.4, lives[i] * 1.05, i & 1 ? WHITE : INK_PEACH, 1.7);
        }
      }
      if (crit && !doneC && t >= T3 + 0.022) {
        doneC = true;
        for (let i = 0; i < 16; i++) {
          const dirs = [0, Math.PI, Math.PI * 0.5, -Math.PI * 0.5, 0.68, -2.46, 2.46, -0.68];
          const a = dirs[i % dirs.length] + Rg.range(-0.18, 0.18);
          const sp = Rg.range(210, 440);
          ps.spawn(P.MOTE, Math.cos(a) * 12, Math.sin(a) * 12, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.18, 0.34), i % 3 === 0 ? WHITE : INK_PEACH, 0.85);
        }
        for (let i = 0; i < 8; i++) {
          const vx = (i < 4 ? -1 : 1) * Rg.range(65, 175);
          const vy = -Rg.range(55, 155);
          ps.spawn(P.STAR, Rg.range(-16, 16), 76, vx, vy, Rg.range(0.32, 0.56), i & 1 ? WHITE : INK_PEACH, 1.9);
        }
      }
      ps.update(dt);
      for (const m of ps.list) if (m.k === P.MOTE) { m.vx -= m.vx * 6.0 * dt; m.vy -= m.vy * 6.0 * dt; }
    },
    draw(p) {
      if (t <= 0.01) return;

      // ---- Phase 1: Royal Windup ----
      if (t < T1) {
        const u = clamp((t - 0.015) / (T1 - 0.015));
        drawHeavyWindup(p, C, startA[0], startA[1], startB[0], startB[1], u, crit);
        return;
      }

      // ---- Cut 1: Colossal Frontal Greatsword Crescent ----
      drawGreatswordCrescent(p, A, t, C, true, false);
      const ua = t - T1;
      const ga = ua - A.sweep * 0.25;
      if (ga > 0 && ga < 0.095) {
        const sk = ease.outBack(Math.min(1, ga / 0.016)) * (1 - ga / 0.095);
        drawRoyalStar(p, tipA.x, tipA.y, 30 * sk, 15 * sk, 4.8 * sk, 0.25, 0.98, 0.88, C);
      }
      if (ua > 0 && ua < 0.085) {
        const [hx, hy] = onArc(A, A.R - 5, A.a0 + (A.a1 - A.a0) * ease.outExpo(clamp(ua / A.sweep)));
        p.glow(hx, hy, 11, C[4], 0.36 * (1 - ua / 0.085));
      }

      // ---- Reversal Star (Normal f5, Crit f7) ----
      if (t >= T1 + 0.048 && t < T2) {
        const hu = clamp((t - (T1 + 0.048)) / (T2 - (T1 + 0.048)));
        const sEnv = crit ? Math.sin(hu * Math.PI) : 0.72 + 0.28 * Math.sin(hu * Math.PI);
        drawRoyalStar(p, startB[0], startB[1], 34 * sEnv, 17 * sEnv, 5.4 * sEnv, -0.2 * hu, 0.98, 0.90 * sEnv, C);
        if (!crit || hu > 0.35) {
          const lk = crit ? (hu - 0.35) / 0.65 : 0.85;
          drawTaperedLance(p, startB[0], startB[1], startB[0] - 98 * lk, startB[1] + 66 * lk, 1.8 * lk, WHITE, INK_PEACH, 0.90 * lk, 0.30);
        }
      }

      // ---- Cut 2: Slash B X-Cross ----
      if (t >= T2) {
        const isNormalClimax = !crit && t < T2 + 0.039;
        if (isNormalClimax) drawArcWhiteFlash(p, A, C, 36);
        drawGreatswordCrescent(p, B, t, C, true, isNormalClimax);

        const ub = t - T2;
        const gb = ub - B.sweep * 0.25;
        if (gb > 0 && gb < 0.105) {
          const sk = ease.outBack(Math.min(1, gb / 0.016)) * (1 - gb / 0.105);
          drawRoyalStar(p, tipB.x, tipB.y, 34 * sk, 17 * sk, 5.4 * sk, -0.25, 0.98, 0.92, C);
        }

        if (!crit) {
          // Normal Climax (f6): X-Cross + "万軍を断つ光" (18f total)
          drawImperialLightBeams(p, C, t, T2, 0.51, crossShards, sakuraPetals, false);
        } else {
          // Crit Cut 2 center impact flash (f8) before Zenith Compression
          if (ub < 0.042) {
            drawRoyalStar(p, 0, 0, 52, 28, 6.4, 0, 0.96, 0.82, C);
          }
          // Crit f9..f10: Zenith Holy Compression (2-Frame Hold!)
          if (t >= T2 + 0.046 && t < T3) {
            const hu = clamp((t - (T2 + 0.046)) / (T3 - (T2 + 0.046)));
            drawZenithCompression(p, C, hu);
          }
          // Crit CLIMAX (f11+): Heaven-Splitting Vertical Holy Greatsword + Full-Width 6-Point Imperial Star-Cross
          if (t >= T3) {
            const isCritClimax = t < T3 + 0.039;
            if (isCritClimax) {
              drawArcWhiteFlash(p, A, C, 34);
              drawArcWhiteFlash(p, B, C, 36);
            }
            drawVerticalHolyGreatsword(p, C, t, T3);
            drawImperialLightBeams(p, C, t, T3, 0.72, crossShards, sakuraPetals, true);
          }
        }
      }

      ps.draw(p);
    },
  };
}
