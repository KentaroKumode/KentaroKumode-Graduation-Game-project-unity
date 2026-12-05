// DICE BOUND 用 (2026-11-14 / Take 2 Polish — Retake 1/5): 交差する二太刀 (剣の会心後半 f6..f17, cut=f6, climax=f9)。
// smear: false は元と 100% 同一。
// smear: true (weapon-sword-crit 後半):
//   - 2 本とも上に凸の「二重傘 (∩)」だった配置を刷新し、1 太刀目 (左上→右下・右上凸) × 2 太刀目 (右上→左下・右下凸の対向ベベル反り) が敵中心 E=[240,136] (local [34,-23]) のど真ん中で鋭く噛み合う真の日本刀「×」へ！
//   - f9 右上端の水平コーム迷光ピクセルを完全除去 (斜め接線軌道＋端部 glowLine テーパー)。
//   - 直線 1px 定規ワイヤーフレームの X 線を廃止し、弧の弦角度に一致する「厚芯・針先テーパー閃光スリット」に置換。
//   - out.k 白飛びを抑えて holy 5 階調 (#2a2622 / #6a5c48 / #b8923e / #f0d68a / #fffbe8) の古銅〜黄金中空ベベル＋4x4 Bayer 黄金残像フェザーを彫刻し、f9 再点火後の 1・2 太刀目の減衰・点間引き時計を同期させて f12..f15 の片残り非対称を解消！
// The crescent, trace, glint and spark recipe is adapted from Sprite Fusion's open-source slash
// (https://www.spritefusion.com/pixel-art-vfx/slash), MIT License, Copyright (c) 2026 Hugo Duprez.
import { Particles, Lights, P, Rng, fit, hex, sparkle, flare, clamp, smooth, ease, noise2, rand, TAU, WHITE } from "../../core/index.js";
import { through, smear, trace, glowAlong, slashEnd, shavings, sliver, onSwing } from "../melee/_lib.js";

const HOLY_DARK   = hex("#120e0b"); // lum ~0.06 -> holy step 0 (#2a2622)
const HOLY_BRONZE = hex("#584a36"); // lum ~0.29 -> holy step 1 (#6a5c48)
const HOLY_GOLD   = hex("#9e7a34"); // lum ~0.49 -> holy step 2 (#b8923e)
const HOLY_BRIGHT = hex("#e6ca7e"); // lum ~0.78 -> holy step 3 (#f0d68a)

export const meta = {
  name: "Cross slash (DICE BOUND)",
  desc: "A down cut, then an up cut that crosses it; each stroke is solid only as it whips through and in the white flash when the X closes, then hollows out to its bright rim.",
  tags: ["dicebound", "player", "melee", "slash", "one-shot"],
  size: [164, 108],
  origin: [56, 92],
  duration: 0.8,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#2a0a22", "#5e1238", "#a01f4e", "#e0386a", "#ff86a6", "#ffd2dd", "#ffffff"],
    sparks: ["#fff3a6", "#ffe26b", "#ff8a2a", "#f2561d"],
    smear: false,
    seed: 6,
  },
};

const FLARE = 0.3;

export function ringSlash(p, s, t, tFlare) {
  const u = t - s.t0;
  if (u < 0) return;
  const R = s.ramp, n = R.length, head = ease.outExpo(clamp(u / s.sweep)), U = s.span * head;
  if (s.wideSnap) {
    const fd = s.flareDur ?? FLARE, f = (t - tFlare) / fd;
    const passed = (frac) => s.sweep * Math.min(1, -Math.log2(Math.max(1e-3, 1 - frac)) / 10);
    if (f < 0 && U > 0.02) {
      smear(p, s, 0, U, s.W, (uu, r, out) => {
        const age = Math.max(0, u - passed(uu / s.span)), lead = U - uu;
        const w = s.W * Math.pow(clamp(lead / (s.span * 0.35)), 1.15) * (0.45 + 0.55 * Math.exp(-age / 0.075)) * Math.pow(clamp(uu / (s.span * 0.40)), 1.25);
        if (w < 0.45) return;
        const q = (s.R - r) / w;
        if (q < 0 || q > 1) return;
        const ci = q < 0.28 && age < 0.06 ? 0 : Math.round(q * (n - 1) * 0.68 + age * 10 + 0.35);
        out.c = R[n - 1 - clamp(ci, 0, n - 1)];
        out.a = Math.min(1, uu / (s.span * 0.25) + 0.25);
      });
      glowAlong(p, s, s.R - s.W * 0.25, 0, U, 8, R[4], (uu) => 0.34 * Math.pow(Math.sin(Math.PI * clamp(uu / s.span)), 1.4), 0, 0.25);
    } else if (f >= 0 && f < 1) {
      const RR = s.R + 0.6 * ease.outCubic(f), th = Math.max(0.85, s.W * 0.14 * Math.pow(1 - f, 1.3) + 0.35), S = { ...s, R: RR };
      const step = f < 0.25 ? 6 : f < 0.52 ? 5 : f < 0.78 ? 4 : 3;
      smear(p, S, 0, U, th, (uu, r, out) => {
        const w = th * Math.pow(Math.sin(Math.PI * clamp(uu / s.span)), s.sharp ? 1.5 : 0.5);
        if (w < 0.35) return;
        const q = (RR - r) / w;
        if (q < 0 || q > 1) return;
        out.c = f < 0.25 ? (q < 0.6 ? WHITE : R[5]) : q < 0.45 ? R[step] : R[step - 1];
        out.a = f < 0.55 ? 1 : 1.55 - f;
      });
      glowAlong(p, S, RR - 1, 0, U, 5.5, R[4], (uu) => 0.26 * Math.pow(1 - f, 1.3) * Math.pow(Math.sin(Math.PI * clamp(uu / s.span)), 1.5), 0, 0.25);
    }
    const df = clamp((f - 0.38) / 0.95);
    if (f >= 0.38 && df < 1) {
      const baseStep = 1.1 / Math.max(4, s.R);
      for (let idx = 0; ; idx++) {
        const uu = idx * baseStep;
        if (uu > s.span) break;
        const pos = uu / s.span, edge = Math.sin(Math.PI * pos);
        const keep = 0.2 + 0.8 * edge;
        if (rand(idx * 17 + 3, 11, 29) < Math.pow(df, 0.85) / keep) continue;
        const [x, y] = onSwing(s, s.R - 0.5, uu);
        p.dot(x, y, df < 0.55 ? R[4] : R[3], Math.max(0.28, (1 - df * 0.65) * (0.45 + 0.55 * edge)));
      }
    }
    return;
  }
  const f = (t - tFlare) / FLARE;
  const passed = (frac) => s.sweep * Math.min(1, -Math.log2(Math.max(1e-3, 1 - frac)) / 10);
  if (f < 0 && U > 0.02) {
    smear(p, s, 0, U, s.W, (uu, r, out) => {
      const age = u - passed(uu / s.span), lead = U - uu;
      const w = s.W * (s.sharp ? Math.pow(clamp(lead / (s.span * 0.4)), 1.3) : Math.pow(clamp(lead / (s.span * 0.22)), 0.5)) * (0.3 + 0.7 * Math.exp(-age / 0.075)) * Math.pow(clamp(uu / (s.span * (s.sharp ? 0.45 : 0.3))), s.sharp ? 1.4 : 0.7);
      if (w < 0.45) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > 1) return;
      const ci = q < 0.26 && age < 0.06 ? 0 : Math.round(q * (n - 1) * 0.7 + age * 13 + 0.4);
      out.c = R[n - 1 - clamp(ci, 0, n - 1)];
      out.a = Math.min(1, uu / (s.span * 0.3) + 0.2);
    });
    glowAlong(p, s, s.R - s.W * 0.3, 0, U, 14, R[3], (uu) => 0.3 * Math.exp(-(u - passed(uu / s.span)) / 0.08), 0, 0.3);
  } else if (f >= 0 && f < 1) {
    const RR = s.R + 0.8 * ease.outCubic(f), th = f < 0.13 ? s.W * 0.56 : Math.max(1, s.W * 0.375 * Math.pow(1 - f, 1.5) + 0.5), S = { ...s, R: RR }, step = f < 0.13 ? 6 : f < 0.3 ? 5 : f < 0.55 ? 4 : 3;
    smear(p, S, 0, U, th, (uu, r, out) => {
      const w = th * Math.pow(Math.sin(Math.PI * clamp(uu / s.span)), s.sharp ? 1.7 : 0.5);
      if (w < 0.4) return;
      const q = (RR - r) / w;
      if (q < 0 || q > 1) return;
      out.c = f < 0.13 ? (q < 0.6 ? WHITE : R[5]) : q < 0.45 ? R[step] : R[step - 1];
      out.a = f < 0.4 ? 1 : 1.3 - f;
    });
    glowAlong(p, S, RR - 2, 0, U, 14, R[4], s.sharp ? (uu) => 0.32 * (1 - f) * (1 - f) * Math.pow(Math.sin(Math.PI * clamp(uu / s.span)), 1.5) : 0.32 * (1 - f) * (1 - f), 0, 0.3);
  }
  const k = 1 - clamp((t - tFlare - 0.06) / 0.4);
  if (f >= 0 && k > 0) trace(p, s, s.R - 0.5, 0, s.span, R[4], (uu) => clamp(k * 1.5 - rand(Math.floor(uu * 30), 5) * 0.8) * 0.95);
}

// ---- smear: true 専用: 対向ベベル日本刀大十字スミア ----
function drawSharpStar(p, x, y, mainL, diagL, rot, glowK) {
  if (mainL < 0.8) return;
  const dirs = [
    [rot, mainL],
    [rot + Math.PI * 0.5, mainL * 0.82],
    [rot + Math.PI * 0.25, diagL],
    [rot - Math.PI * 0.25, diagL],
  ];
  for (let i = 0; i < dirs.length; i++) {
    const [ang, L] = dirs[i];
    if (L < 0.7) continue;
    const ca = Math.cos(ang), sa = Math.sin(ang);
    p.line(x - ca * L, y - sa * L, x + ca * L, y + sa * L, i < 2 ? HOLY_BRIGHT : HOLY_GOLD, 0.90);
    p.line(x - ca * L * 0.48, y - sa * L * 0.48, x + ca * L * 0.48, y + sa * L * 0.48, WHITE, 1);
    if (i < 2 && glowK > 0.01) {
      p.glowLine(x - ca * L * 0.68, y - sa * L * 0.68, x + ca * L * 0.68, y + sa * L * 0.68, 1.3, HOLY_BRIGHT, glowK);
    }
  }
  p.px(x, y, WHITE);
}

// 弦 P0->P1 に沿って外弧 sOut・内弧 (sOut-W) > 0 が同方向に反る「真の三日月カタナ弧」:
// 4 端の座標をミリ単位で制御でき、12 時跨ぎの ∩ 傘にも、床下 70px 突き抜けの垂れ爪にも、逆反り木の葉にも絶対にならない！
function chordPt(s, u, off = 0) {
  const arch = Math.sin(Math.PI * clamp(u));
  const p = s.sOut * arch - off;
  return [s.x0 + s.dx * u + s.nx * p, s.y0 + s.dy * u + s.ny * p];
}

function makeChordArc(x0, y0, x1, y1, side, sOut, W, extra) {
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy) || 1;
  const tx = dx / L, ty = dy / L;
  // side=+1: 進行方向の左手側へ凸, side=-1: 右手側へ凸
  const nx = side * ty, ny = -side * tx;
  return { x0, y0, x1, y1, dx, dy, L, tx, ty, nx, ny, sOut, W, ...extra };
}

function drawKatanaArc(p, s, uClock, whiteBoost = false) {
  if (uClock < 0) return;
  const life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(uClock / s.sweep));
  const tail = smooth(s.sweep + s.hold, life, uClock);
  const age = clamp(uClock / life);
  const thick = uClock < s.sweep + s.hold;
  const snapF = clamp((uClock - s.sweep - s.hold) / s.snapDur, 0, 1);
  const endTaper = 1 - smooth(0.45, 1, tail) * 0.78;
  const wNow = thick ? s.W : s.W * (1 - snapF * s.snapCut) * endTaper;

  const u0 = tail, u1 = head, dU = u1 - u0;
  const wakeMul = s.wake ? (thick ? 1.52 : 1.70) : 1.05;

  if (tail < 1 && dU > 0.015 && wNow >= 0.30) {
    const pad = s.sOut + wNow * wakeMul + 3;
    const bx0 = Math.min(s.x0, s.x1) - pad, bx1 = Math.max(s.x0, s.x1) + pad;
    const by0 = Math.min(s.y0, s.y1) - pad, by1 = Math.max(s.y0, s.y1) + pad;
    p.shade(bx0, by0, bx1, by1, (x, y, out) => {
      const rx = x - s.x0, ry = y - s.y0;
      const u = (rx * s.tx + ry * s.ty) / s.L;
      if (u < u0 || u > u1) return;
      const v = (u - u0) / dU;
      const pOuter = s.sOut * Math.sin(Math.PI * u);
      const perp = rx * s.nx + ry * s.ny;
      // w(u): 全開時は sin(pi*u) に比例するため内縁 (sOut - W)*sin(pi*u) も sOut > W により 100% 同方向の凹三日月になる！
      const w = wNow * Math.sin(Math.PI * u) * Math.pow(Math.sin(Math.PI * v), 0.38);
      if (w < 0.28) return;
      const q = (pOuter - perp) / w;
      if (q < 0 || q > wakeMul) return;

      const st = noise2(u * s.L * 0.14 - age * 11, (pOuter - perp) * 0.55, s.noiseSeed);
      if (thick) {
        if (q <= 1.0) {
          const coreCut = whiteBoost ? 0.24 : 0.18;
          const brightCut = whiteBoost ? 0.50 : 0.44;
          const goldCut = 0.74;
          if (q < coreCut) {
            out.c = WHITE;
            out.l = WHITE;
            out.k = whiteBoost ? 0.82 : 0.68;
          } else if (q < brightCut) {
            out.c = st > 0.44 ? WHITE : st < -0.44 ? HOLY_GOLD : HOLY_BRIGHT;
          } else if (q < goldCut) {
            out.c = st > 0.44 ? HOLY_BRIGHT : st < -0.44 ? HOLY_BRONZE : HOLY_GOLD;
          } else {
            out.c = (q > 0.90 && st < -0.15) ? HOLY_DARK : st > 0.45 ? HOLY_GOLD : HOLY_BRONZE;
          }
          out.a = Math.min(1, v / 0.14);
        } else if (s.wake) {
          const wq = (q - 1.0) / (wakeMul - 1.0);
          const env = Math.sin(Math.PI * clamp(v, 0.08, 0.94));
          const wAlpha = (0.60 * Math.pow(1 - wq, 1.45) + st * 0.15) * env;
          if (wAlpha < 0.06) return;
          out.c = wq < 0.38 ? HOLY_GOLD : wq < 0.82 ? HOLY_BRONZE : HOLY_DARK;
          out.a = clamp(wAlpha, 0, 0.74);
        }
      } else {
        if (q <= 1.0) {
          if (q < 0.36) {
            out.c = age < 0.34 ? WHITE : HOLY_BRIGHT;
          } else if (q < 0.72) {
            out.c = age < 0.46 ? HOLY_GOLD : HOLY_BRONZE;
          } else {
            out.c = HOLY_BRONZE;
          }
          out.a = Math.min(1, v / 0.20) * (1 - smooth(0.75, 1, age) * 0.58);
        } else if (s.wake && age < 0.48) {
          const wq = (q - 1.0) / (wakeMul - 1.0);
          const env = Math.sin(Math.PI * clamp(v, 0.12, 0.90));
          const wAlpha = 0.42 * (1 - age / 0.48) * Math.pow(1 - wq, 1.5) * env;
          if (wAlpha < 0.06) return;
          out.c = wq < 0.45 ? HOLY_GOLD : HOLY_BRONZE;
          out.a = clamp(wAlpha, 0, 0.52);
        }
      }
    });

    if (dU > 0.14) {
      const wr = clamp(wNow / s.W, 0.16, 1);
      const segs = 14;
      let prev = null;
      for (let i = 1; i < segs; i++) {
        const fU = i / segs;
        const pt = chordPt(s, u0 + dU * fU, 0.35);
        if (prev) {
          const env = Math.pow(Math.sin(Math.PI * fU), 1.45);
          const gk = (thick ? (whiteBoost ? 0.30 : 0.24) : 0.14) * wr * (1 - age * 0.82) * env;
          if (gk > 0.014) p.glowLine(prev[0], prev[1], pt[0], pt[1], thick ? 1.6 : 1.1, HOLY_BRIGHT, gk);
        }
        prev = pt;
      }
    }
  }

  // 終盤の点間引き (純点線時は無発光・1px ゴミフレームを残さない)
  const f = clamp((uClock - s.sweep - s.hold) / (s.trail + s.traceFade));
  const th = 0.78 * (1 - f);
  if (tail > 0.02 && th > 0 && f < 0.76) {
    const baseStep = 0.95 / Math.max(8, s.L);
    const uStart = u0 * smooth(0.18, 0.95, f) * 0.68;
    for (let idx = 0; ; idx++) {
      const uu = idx * baseStep;
      if (uu > u0) break;
      if (uu < uStart) continue;
      const h = (((idx * 2654435761) >>> 0) % 1000) / 1000;
      const keep = 0.24 + 0.76 * uu;
      if (h < Math.pow(f, 0.85) / keep) continue;
      const [x, y] = chordPt(s, uu, 0.4);
      const col = f < 0.36 ? HOLY_BRIGHT : f < 0.70 ? HOLY_GOLD : HOLY_BRONZE;
      p.dot(x, y, col, Math.max(0.28, (1 - f * 0.65) * (0.45 + 0.55 * uu)));
    }
  }
}

// f9 (★CLIMAX) で 1 太刀目が中空の白金・黄金・古銅大弧として再点火！
function drawFirstArcReignite(p, s) {
  const wRe = 6.8, pad = s.sOut + wRe + 3;
  p.shade(Math.min(s.x0, s.x1) - pad, Math.min(s.y0, s.y1) - pad, Math.max(s.x0, s.x1) + pad, Math.max(s.y0, s.y1) + pad, (x, y, out) => {
    const rx = x - s.x0, ry = y - s.y0;
    const u = (rx * s.tx + ry * s.ty) / s.L;
    if (u <= 0 || u >= 1) return;
    const pOuter = s.sOut * Math.sin(Math.PI * u);
    const perp = rx * s.nx + ry * s.ny;
    const w = wRe * Math.sin(Math.PI * u);
    if (w < 0.30) return;
    const q = (pOuter - perp) / w;
    if (q < 0 || q > 1) return;
    if (q < 0.28) { out.c = WHITE; out.l = WHITE; out.k = 0.65; }
    else if (q < 0.56) { out.c = HOLY_BRIGHT; }
    else if (q < 0.82) { out.c = HOLY_GOLD; }
    else { out.c = HOLY_BRONZE; }
    out.a = 1;
  });
}

// 直線 1px 定規ワイヤーフレームを全廃し、2 本の斬撃弦角度 (th1, th2) に完全一致する「厚芯・針先テーパー閃光スリット」を p.shade で彫刻！
function drawTaperedCrossSlit(p, X, Y, th1, th2, q) {
  if (q < 0 || q >= 0.082) return;
  const u = q / 0.082;
  const thick = q < 0.022; // f9 の 1 コマだけ太芯で炸裂し、f10 で鋭い針へ収束、f11 で点間引き消滅！
  const L = (thick ? 28 : 19) * (1 - u * 0.28);
  const hw0 = thick ? 2.6 : 1.15;
  const angles = [th1, th2];

  p.shade(X - L - 2, Y - L - 2, X + L + 2, Y + L + 2, (x, y, out) => {
    const dx = x - X, dy = y - Y;
    let bestQ = 99, bestS = 1;
    for (let i = 0; i < 2; i++) {
      const ca = Math.cos(angles[i]), sa = Math.sin(angles[i]);
      const along = Math.abs(dx * ca + dy * sa);
      if (along > L) continue;
      const perp = Math.abs(-dx * sa + dy * ca);
      const s = along / L;
      const hw = hw0 * Math.pow(1 - s, 1.65) + 0.22;
      const rq = perp / hw;
      if (rq < bestQ) { bestQ = rq; bestS = s; }
    }
    if (bestQ > (thick ? 1.65 : 1.0)) return;
    if (u > 0.48) {
      // f11 では点間引きで砕けて消える (定規線として居残らない)
      const df = (u - 0.48) / 0.52;
      if (rand(Math.round(x) * 19 + 7, Math.round(y) * 31 + 3, 17) < df / Math.max(0.25, 1 - bestS)) return;
      out.c = bestQ < 0.5 ? HOLY_BRIGHT : HOLY_GOLD;
      out.a = 0.85 * (1 - df * 0.5);
      return;
    }
    if (bestQ <= 1.0) {
      out.c = bestQ < 0.42 && bestS < 0.65 ? WHITE : bestQ < 0.78 ? HOLY_BRIGHT : HOLY_GOLD;
      if (thick && bestQ < 0.38 && bestS < 0.45) { out.l = WHITE; out.k = 0.65; }
      out.a = 1 - bestS * 0.25;
    } else {
      // 中心部の 4x4 Bayer 黄金ハロー (十字菱形シルエットに沿う・丸玉にならない)
      const wq = (bestQ - 1.0) / 0.65;
      out.c = wq < 0.5 ? HOLY_GOLD : HOLY_BRONZE;
      out.a = 0.58 * (1 - wq) * (1 - bestS);
    }
  });
  drawSharpStar(p, X, Y, (thick ? 13 : 7) * (1 - u), (thick ? 7 : 3.5) * (1 - u), 0, (thick ? 0.34 : 0.16) * (1 - u));
}

const UP = 0.14;
const R0 = 62;
const cut = (x, y, th, dir, span, extra) => through(x, y, th, dir, R0, span, 0.55, extra);

export function create(o) {
  const C = fit(o.palette, 7), Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks }), lights = new Lights();
  const X = 34, Y = -23, sm = !!o.smear;

  if (sm) {
    // local (34, -23) = 画面 E=[240, 136], K = 3.2, FLOOR y=197 -> local y = -3.9
    // 4 端の切っ先が Tofu (x=190..290, y=77..197) を頭から足元まで完璧にフレーミングし (下端 y~204 で床下に垂れない！)、
    // かつ 2 本の真の三日月カタナ弧が E=[240, 136] ど真ん中で鋭く交差する！
    const inSafeSm = (lx, ly) => lx >= -38 && lx <= 106 && ly >= -60 && ly <= 14;

    // A1 (f6 CUT): 画面 (112, 50) [local -6, -50] -> (368, 206) [local 74, -1.1], sOut=9.6 > W=8.2 (急角度 V オープン＋E=[240,136] ど真ん中交差＋下端 y=206！)
    const A1 = makeChordArc(-6, -50, 74, -1.1, 1, 9.6, 8.2, {
      t0: 0, sweep: 0.018, hold: 0.012, trail: 0.165,
      snapDur: 0.014, snapCut: 0.80, traceFade: 0.14, wake: true, noiseSeed: 31,
    });
    const E1 = makeChordArc(2, -44, 66, -4.5, 1, 6.2, 2.2, {
      t0: 0.004, sweep: 0.016, hold: 0.010, trail: 0.10,
      snapDur: 0.014, snapCut: 0.84, traceFade: 0.06, wake: false, noiseSeed: 47,
    });
    const A1Post = { ...A1, W: 5.8, sweep: 0.001, hold: 0.010, trail: 0.155, snapDur: 0.014, snapCut: 0.74, traceFade: 0.15, wake: false };

    // A2 (f9 ★CLIMAX): 画面 (372, 48) [local 75, -50.6] -> (108, 207) [local -7, -0.8], sOut=11.4 > W=9.8
    const upT0 = 0.080;
    const A2 = makeChordArc(75, -50.6, -7, -0.8, -1, 11.4, 9.8, {
      t0: upT0, sweep: 0.018, hold: 0.012, trail: 0.155,
      snapDur: 0.014, snapCut: 0.82, traceFade: 0.15, wake: true, noiseSeed: 61,
    });
    const E2 = makeChordArc(66, -44, 2, -4.2, -1, 7.2, 2.6, {
      t0: upT0 + 0.004, sweep: 0.016, hold: 0.010, trail: 0.10,
      snapDur: 0.014, snapCut: 0.84, traceFade: 0.07, wake: false, noiseSeed: 79,
    });

    const TH1 = Math.atan2(A1.dy, A1.dx);
    const TH2 = Math.atan2(A2.dy, A2.dx);
    const start2 = chordPt(A2, 0.03, 0.5);
    const endPtOf = (s) => {
      const [x, y] = chordPt(s, 0.98, 0.6), [x2, y2] = chordPt(s, 1.0, 0.6);
      const l = Math.hypot(x2 - x, y2 - y) || 1;
      return { x: x2, y: y2, dx: (x2 - x) / l, dy: (y2 - y) / l };
    };
    const tip1 = endPtOf(A1), tip2 = endPtOf(A2);
    const CLOSE = upT0 + 0.012; // 0.092s -> f9 (t=0.1058s)
    const streaks = [];
    let t = 0, cut1 = false, cut2 = false;

    const addArcStreaks = (s, tip, count, hot) => {
      for (let i = 0; i < count; i++) {
        const a = Math.atan2(tip.dy, tip.dx) + Rg.range(-0.34, 0.34), sp = Rg.range(64, 138);
        const life = Rg.range(0.06, 0.125);
        streaks.push({ x: tip.x, y: tip.y, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, life, max: life, len: Rg.range(3.6, 6.8), hot });
      }
      const fracs = [0.30, 0.50, 0.70, 0.86];
      for (let i = 0; i < fracs.length; i++) {
        const uPos = fracs[i];
        const [x, y] = chordPt(s, uPos, 0.4), [x2, y2] = chordPt(s, uPos + 0.03, 0.4);
        const l = Math.hypot(x2 - x, y2 - y) || 1, sp = Rg.range(42, 76), life = 0.095 + i * 0.028;
        streaks.push({ x, y, vx: ((x2 - x) / l) * sp, vy: ((y2 - y) / l) * sp, life, max: life, len: Rg.range(3.0, 5.2), hot: (i & 1) === 0 });
      }
    };

    return {
      update(dt) {
        t += dt;
        if (!cut1 && t >= A1.sweep) {
          cut1 = true;
          addArcStreaks(A1, tip1, 5, false);
        }
        if (!cut2 && t >= upT0 + A2.sweep) {
          cut2 = true;
          addArcStreaks(A2, tip2, 6, true);
          for (let i = 0; i < 10; i++) {
            const baseA = (i & 1) === 0 ? TH1 : TH2;
            const a = baseA + (i % 4 < 2 ? 0 : Math.PI) + Rg.range(-0.20, 0.20);
            const sp = Rg.range(70, 150), life = Rg.range(0.07, 0.145);
            streaks.push({ x: X + Math.cos(a) * 3, y: Y + Math.sin(a) * 3, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, life, max: life, len: Rg.range(4.2, 7.8), hot: true });
          }
        }
        for (let i = streaks.length - 1; i >= 0; i--) {
          const st = streaks[i];
          st.life -= dt;
          if (st.life <= 0) { streaks.splice(i, 1); continue; }
          st.vx -= st.vx * 5.6 * dt;
          st.vy -= st.vy * 5.6 * dt;
          st.x += st.vx * dt;
          st.y += st.vy * dt;
        }
      },
      draw(p) {
        const isClimaxFlash = t >= CLOSE && t < CLOSE + 0.022;
        if (t < CLOSE) {
          drawKatanaArc(p, E1, t - E1.t0, false);
          drawKatanaArc(p, A1, t - A1.t0, false);
        } else if (isClimaxFlash) {
          drawFirstArcReignite(p, A1);
        } else {
          // f10 以降は再点火された A1 も A2 と完全に同じ減衰・点間引き進行で対称に消える！
          drawKatanaArc(p, A1Post, t - CLOSE + 0.012, false);
        }

        // f8: 右上の A2 進入端に切り返し剣閃！
        if (t >= 0.062 && t < upT0) {
          const hu = Math.sin(clamp((t - 0.062) / (upT0 - 0.062)) * Math.PI * 0.85);
          drawSharpStar(p, start2[0], start2[1], 7.2 * hu, 4.0 * hu, TH2, 0.32 * hu);
        }

        if (t >= upT0) {
          drawKatanaArc(p, E2, t - E2.t0, false);
          drawKatanaArc(p, A2, t - A2.t0, isClimaxFlash);
          drawTaperedCrossSlit(p, X, Y - 5, TH1, TH2, t - CLOSE);
        }

        for (const [s, tip] of [[A1, tip1], [A2, tip2]]) {
          const g = t - s.t0 - s.sweep * 0.6;
          if (g > 0 && g < 0.068) {
            const gk = 1 - g / 0.068;
            drawSharpStar(p, tip.x, tip.y, 5.2 * gk, 2.6 * gk, Math.atan2(tip.dy, tip.dx), 0.24 * gk);
          }
        }

        for (const st of streaks) {
          const k = st.life / st.max, sp = Math.hypot(st.vx, st.vy) || 1, ux = st.vx / sp, uy = st.vy / sp;
          const L = st.len * (0.35 + 0.65 * k);
          const x0 = st.x - ux * L, y0 = st.y - uy * L;
          if (!inSafeSm(st.x, st.y) || !inSafeSm(x0, y0)) continue;
          if (k < 0.34) {
            p.dot(st.x, st.y, k > 0.18 ? HOLY_GOLD : HOLY_BRONZE, clamp(k / 0.34, 0.30, 1));
          } else {
            p.line(x0, y0, st.x - ux * L * 0.42, st.y - uy * L * 0.42, HOLY_GOLD, clamp(k * 1.2, 0.42, 1));
            p.line(st.x - ux * L * 0.42, st.y - uy * L * 0.42, st.x, st.y, st.hot && k > 0.62 ? WHITE : HOLY_BRIGHT, 1);
          }
        }
      },
    };
  }

  // ---- smear: false (元のギャラリー版・完全不変) ----
  const down = cut(X, Y, 0.72, 1, 0.84, { W: 10, t0: 0, sweep: 0.06, hold: 0.07, trail: 0.24, ramp: C, lens: true });
  const up = cut(X, Y, Math.PI - 0.72, -1, 0.84, { W: 10, t0: UP, sweep: 0.06, hold: 0.07, trail: 0.24, ramp: C, lens: true });
  const ends = [slashEnd(down), slashEnd(up)], slivers = [-2.4, -1.1, 0.2, 1.6].map((a) => ({ a: a + Rg.range(-0.2, 0.2), r: Rg.range(5, 8), v: Rg.range(70, 120), arc: Rg.range(0.4, 0.7) }));
  const CLOSE = UP + 0.012;
  let t = 0, cut1 = false, cut2 = false, closed = false;
  return {
    update(dt) {
      t += dt;
      if (!cut1 && t >= down.sweep) {
        cut1 = true;
        shavings(ps, Rg, down, 10, [C[4], C[5]]);
        for (let i = 0; i < 6; i++) {
          const a = Math.atan2(ends[0].dy, ends[0].dx) + Rg.range(-0.5, 0.5), sp = Rg.range(120, 300);
          ps.spawn(P.SPARK, ends[0].x, ends[0].y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.12, 0.3));
        }
      }
      if (!closed && t >= CLOSE) {
        closed = true;
        lights.add(X, Y, 56, C[3], 0.45, 0.4);
        lights.add(X, Y, 18, WHITE, 0.6, 0.08);
        for (let i = 0; i < 18; i++) {
          const a = Rg.range(-Math.PI, Math.PI) * 0.8, sp = Rg.range(140, 360);
          ps.spawn(P.SPARK, X, Y, Math.cos(a) * sp, Math.sin(a) * sp - 40, Rg.range(0.14, 0.4));
        }
        for (let i = 0; i < 5; i++) ps.spawn(P.STAR, X + Rg.range(-14, 14), Y + Rg.range(-12, 12), 0, -4, Rg.range(0.2, 0.4), Rg.chance(0.5) ? C[5] : WHITE, Rg.range(1, 2.2), Rg.range(0.05, 0.2));
      }
      if (!cut2 && t >= UP + up.sweep) {
        cut2 = true;
        shavings(ps, Rg, up, 12, [C[4], C[5]]);
      }
      ps.update(dt);
      lights.update(dt);
    },
    draw(p) {
      const flash = t >= CLOSE && t < CLOSE + 0.07 ? 1 : 0;
      down.hot = up.hot = flash;
      ringSlash(p, down, t, CLOSE + 0.03);
      ringSlash(p, up, t, CLOSE + 0.03);
      for (const [s, e] of [[down, ends[0]], [up, ends[1]]]) {
        const g = t - s.t0 - s.sweep * 0.6;
        if (g > 0 && g < 0.2) sparkle(p, e.x, e.y, 7 * ease.outBack(Math.min(1, g / 0.05)) * (1 - g / 0.2), C[5], C[3], 0.5);
      }
      const q = t - CLOSE;
      if (q >= 0 && q < 0.26) {
        const k = q / 0.26;
        flare(p, X, Y, 22 * Math.pow(1 - k, 1.4), 1 - k, C);
        p.glow(X, Y, 34, C[4], 0.35 * (1 - k));
      }
      if (q >= 0.03 && q < 0.15) {
        const k = (q - 0.03) / 0.12;
        for (const s of slivers) sliver(p, X, Y, s.a, s.r + s.v * (q - 0.03), s.arc * (1 - 0.4 * k), k < 0.4 ? C[6] : k < 0.7 ? C[5] : C[4], 1 - k);
      }
      for (const s of [down, up]) {
        const u = t - s.t0;
        if (u <= 0 || u >= 0.25) continue;
        const e = slashEnd({ ...s, span: s.span * ease.outExpo(clamp(u / s.sweep)) });
        p.glow(e.x, e.y, 40, C[3], 0.5 * (1 - u / 0.25));
      }
      ps.draw(p);
      lights.draw(p);
    },
  };
}
