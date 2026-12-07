// DICE BOUND 短剣・会心リワーク (dagger-crit-v2.js・holy 金 5 階調)
// 00_baseline の 5 連カーブえぐり弧 (f1,3,5,7,9) ＋ 深く下を掬い上げる極太フィニッシュ (f11) を 100% 保持した上で、
//   1. f10 の泥っぽい円形発光モヤを廃し、5 本の彫り傷が交差して閃く鋭利な黄金星／十字ネクサスへ置換
//   2. 5 本のえぐり弧と f11 掬い上げフィニッシュに holy 5 階調 (#2a2622 / #6a5c48 / #b8923e / #f0d68a / #fffbe8) の金ベベル＋暗銅 (#6a5c48) 食い込み影＋4x4 Bayer 裂けウェイクを彫刻
//   3. f11..f12 の浮いた水平定規バーコード線・円環ドットを廃し、掬い弧に寄り添う風切り筋＋飛散する黄金裂片へ置換
//   4. f12..f16 の点間引き減衰を滑らかに統一
import { Particles, P, Rng, hex, clamp, smooth, ease, noise2, rand, WHITE } from "../../core/index.js";
import { through, swing, slashEnd, travel, smear, onSwing } from "../melee/_lib.js";

const HOLY_5 = [hex("#120e0b"), hex("#584a36"), hex("#9e7a34"), hex("#e6ca7e"), WHITE];

export const meta = {
  name: "Dagger crit v2 (DICE BOUND)",
  desc: "Five deeply curved gouging arcs carve a gleaming golden scar web across the target, flaring at the nexus before a massive under-hooked scooping finisher.",
  tags: ["dicebound", "player", "melee", "dagger", "crit", "one-shot"],
  size: [180, 120],
  origin: [90, 60],
  duration: 1.25,
  loop: false,
  fps: 30,
  bg: "dark",
  options: {
    palette: ["#3b1d2a", "#7a3a2c", "#c4652e", "#f0a040", "#ffd25e", "#fff0a0", "#ffffff"],
    sparks: ["#ffffff", "#fff0a0", "#ffd25e", "#f0a040"],
    flow: 2.9,
    seed: 17,
  },
};

// f10・f11 で丸モヤゼロの鋭利な黄金星ネクサスを p.shade + p.line で彫刻
function drawNexusStar(p, x, y, mainL, diagL, rot, k, crossRatio = 0.72) {
  if (mainL < 0.8 || k <= 0.02) return;
  const hw0 = Math.max(0.55, mainL * 0.09);
  const dirs = [
    [rot, mainL],
    [rot + Math.PI * 0.5, mainL * crossRatio],
    [rot + Math.PI * 0.25, diagL],
    [rot - Math.PI * 0.25, diagL],
  ];
  const B = mainL + 2;
  p.shade(x - B, y - B, x + B, y + B, (lx, ly, out) => {
    const dx = lx - x, dy = ly - y;
    let bestQ = 99, bestS = 1;
    for (let i = 0; i < 2; i++) {
      const ca = Math.cos(dirs[i][0]), sa = Math.sin(dirs[i][0]), L = dirs[i][1];
      const along = Math.abs(dx * ca + dy * sa);
      if (along > L) continue;
      const perp = Math.abs(-dx * sa + dy * ca);
      const s = along / L;
      const hw = hw0 * Math.pow(1 - s, 1.85) + 0.14;
      const rq = perp / hw;
      if (rq < bestQ) { bestQ = rq; bestS = s; }
    }
    if (bestQ > 1.0) return;
    out.c = bestQ < 0.48 && bestS < 0.68 ? HOLY_5[4] : bestQ < 0.82 ? HOLY_5[3] : HOLY_5[2];
    if (bestQ < 0.36 && bestS < 0.45) { out.l = WHITE; out.k = 0.34 * k; }
    out.a = clamp((1 - bestS * 0.24) * k, 0, 1);
  });
  for (let i = 0; i < dirs.length; i++) {
    const [ang, L] = dirs[i];
    if (L < 0.8) continue;
    const ca = Math.cos(ang), sa = Math.sin(ang);
    p.line(x - ca * L, y - sa * L, x + ca * L, y + sa * L, i < 2 ? HOLY_5[3] : HOLY_5[2], 0.92 * k);
    p.line(x - ca * L * 0.48, y - sa * L * 0.48, x + ca * L * 0.48, y + sa * L * 0.48, HOLY_5[4], k);
    if (i < 2) p.glowLine(x - ca * L * 0.60, y - sa * L * 0.60, x + ca * L * 0.60, y + sa * L * 0.60, 1.1, HOLY_5[3], 0.20 * k);
  }
  p.px(x, y, HOLY_5[4]);
}

// 5 本のえぐり弧 (cuts) 専用シェーダー: 00_baseline のカーブ軌道を完全保持しつつ 5 階調金ベベル＋暗銅影＋Bayer 裂けウェイクを彫刻
function gougeCritCut(p, s, t, FLOW, tensionBoost) {
  const u = t - s.t0;
  if (u < 0) return;
  const life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(u / s.sweep));
  const tail = smooth(s.sweep + s.hold, life, u);
  const age = clamp(u / life);
  const U = s.span * head, T = s.span * tail;
  const snapDur = s.snapDur ?? 0.008;
  const snapF = clamp((u - s.sweep - s.hold) / snapDur, 0, 1);
  const thick = u < s.sweep + s.hold + snapDur * 0.35;
  const endTaper = 1 - smooth(0.45, 1, tail) * 0.72;
  const W = s.W * (1 - snapF * (s.snapCut ?? 0.84)) * endTaper;
  const wakeMul = thick ? 1.56 : 1.05;

  // f10 溜め一瞬: 5 本すべての彫り傷カーブが中心の星ネクサスへ向けて一斉に白金・黄金フラッシュ
  if (tensionBoost > 0.25 && !thick) {
    const fW = 1.65 * tensionBoost;
    smear(p, s, s.span * 0.08, s.span * 0.92, fW, (uu, r, out) => {
      const pos = clamp((uu / s.span - 0.08) / 0.84);
      const w = fW * Math.sin(Math.PI * pos);
      if (w < 0.24) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > 1) return;
      out.c = q < 0.55 ? HOLY_5[4] : HOLY_5[3];
      out.a = clamp(tensionBoost, 0.35, 1);
    });
  }

  if (tail < 1 && U - T > 0.01 && W >= 0.28) {
    smear(p, s, T, U, W * wakeMul, (uu, r, out) => {
      const v = (uu - T) / (U - T);
      const w = W * Math.pow(Math.sin(Math.PI * Math.pow(v, 1.32)), 0.70);
      if (w < 0.26) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > wakeMul) return;

      const strand = noise2(uu * s.R * 0.045 * FLOW - age * 10, (s.R - r) * 0.44 * FLOW, s.noiseSeed ?? 19);
      if (q <= 1.0) {
        if (thick || tensionBoost > 0.35) {
          if (q < 0.18 || (tensionBoost > 0.35 && q < 0.40)) {
            out.c = HOLY_5[4];
            out.l = WHITE;
            out.k = 0.24;
          } else if (q < 0.44) {
            out.c = strand > 0.46 ? HOLY_5[4] : strand < -0.44 ? HOLY_5[2] : HOLY_5[3];
          } else if (q < 0.74) {
            out.c = strand > 0.44 ? HOLY_5[3] : strand < -0.42 ? HOLY_5[1] : HOLY_5[2];
          } else {
            out.c = (q > 0.88 && strand < -0.10) ? HOLY_5[0] : strand > 0.46 ? HOLY_5[2] : HOLY_5[1];
          }
          out.a = Math.min(1, v / 0.12);
        } else {
          if (q < 0.40) out.c = age < 0.42 ? HOLY_5[4] : HOLY_5[3];
          else if (q < 0.75) out.c = age < 0.62 ? HOLY_5[2] : HOLY_5[1];
          else out.c = HOLY_5[1];
          out.a = (snapF > 0.45 && age < 0.55) ? 1 : Math.min(1, v / 0.16) * (1 - smooth(0.75, 1, age) * 0.55);
        }
      } else if (thick) {
        const wq = (q - 1.0) / (wakeMul - 1.0);
        const env = Math.sin(Math.PI * clamp(v, 0.08, 0.92));
        const wAlpha = (0.60 * Math.pow(1 - wq, 1.45) + strand * 0.20) * env;
        if (wAlpha < 0.07) return;
        out.c = wq < 0.38 ? HOLY_5[2] : wq < 0.78 ? HOLY_5[1] : HOLY_5[0];
        out.a = clamp(wAlpha, 0, 0.74);
      }
    });

    const wr = clamp(W / s.W, 0.16, 1);
    const segs = 12;
    let prev = null;
    for (let i = 1; i < segs; i++) {
      const fU = i / segs;
      const uu = T + (U - T) * fU;
      const [rx, ry] = onSwing(s, s.R - 0.35, uu);
      if (prev) {
        const env = Math.pow(Math.sin(Math.PI * fU), 1.35);
        const gk = (thick ? 0.18 : (0.09 + 0.14 * tensionBoost)) * (wr + 0.25 * tensionBoost) * (1 - age * 0.75) * env;
        if (gk > 0.014) p.glowLine(prev[0], prev[1], rx, ry, thick ? 1.2 : 0.9, HOLY_5[3], gk);
      }
      prev = [rx, ry];
    }
  }

  // 彫り傷の終盤点間引き (f11..f14 で滑らかに消滅)
  const f = clamp((u - s.sweep - s.hold) / (s.trail + (s.traceFade ?? 0.10)));
  if (tail > 0.02 && f < 0.88) {
    const baseStep = 1.1 / Math.max(4, s.R);
    const uStart = T * smooth(0.25, 0.95, f) * 0.65;
    for (let idx = 0; ; idx++) {
      const uu = idx * baseStep;
      if (uu > T) break;
      if (uu < uStart) continue;
      const h = (((idx * 2654435761) >>> 0) % 1000) / 1000;
      const pos = uu / s.span;
      const keep = 0.26 + 0.74 * pos;
      if (h < Math.pow(f / 0.88, 0.85) / keep) continue;
      const [x, y] = onSwing(s, s.R - 0.5, uu);
      const col = tensionBoost > 0.35 ? HOLY_5[4] : f < 0.42 ? HOLY_5[3] : f < 0.72 ? HOLY_5[2] : HOLY_5[1];
      p.dot(x, y, col, Math.max(0.28, (1 - f * 0.65) * (0.50 + 0.50 * pos)));
    }
  }
}

// f11 掬い上げ極太フィニッシュ (FIN) 専用シェーダー: 00_baseline の深い下掬い軌道を完全保持し、5 階調金ベベル＋暗銅食い込み影＋Bayer ウェイク＋滑らかな f12..f16 点間引き
function gougeFinisher(p, s, t, FLOW) {
  const u = t - s.t0;
  if (u < 0) return;
  const life = s.sweep + s.hold + s.trail;
  const head = ease.outExpo(clamp(u / s.sweep));
  const U = s.span * head;
  const snapDur = s.snapDur ?? 0.010;
  const snapF = clamp((u - s.sweep - s.hold) / snapDur, 0, 1);
  const thick = u < s.sweep + s.hold + snapDur * 0.35;
  const f = clamp((u - s.sweep - s.hold) / (s.trail + (s.traceFade ?? 0.15)));
  const fadeW = thick ? 1 : (1 - snapF * (s.snapCut ?? 0.82)) * Math.max(0, 1 - smooth(0.25, 0.78, f) * 0.75);
  const W = s.W * fadeW;
  const wakeMul = thick ? 1.56 : 1.38;

  if (f < 0.42 && U > 0.02 && W >= 0.32) {
    smear(p, s, 0, U, W * wakeMul, (uu, r, out) => {
      const pos = clamp(uu / s.span);
      const lead = clamp((U - uu) / (s.span * 0.30));
      const shape = Math.pow(Math.sin(Math.PI * pos), 0.92) * (thick ? (0.45 + 0.55 * Math.pow(lead, 0.55)) : 1.0);
      const w = W * shape;
      if (w < 0.28) return;
      const q = (s.R - r) / w;
      if (q < 0 || q > wakeMul) return;

      const strand = noise2(uu * s.R * 0.045 * FLOW - f * 8, (s.R - r) * 0.44 * FLOW, s.noiseSeed ?? 97);
      if (q <= 1.0) {
        if (thick) {
          if (q < 0.22) {
            out.c = HOLY_5[4];
            out.l = WHITE;
            out.k = 0.34;
          } else if (q < 0.52) {
            out.c = strand > 0.48 ? HOLY_5[4] : strand < -0.44 ? HOLY_5[2] : HOLY_5[3];
          } else if (q < 0.78) {
            out.c = strand > 0.44 ? HOLY_5[3] : strand < -0.42 ? HOLY_5[1] : HOLY_5[2];
          } else {
            out.c = (q > 0.90 && strand < -0.10) ? HOLY_5[0] : strand > 0.46 ? HOLY_5[2] : HOLY_5[1];
          }
          out.a = Math.min(1, pos / 0.12);
        } else {
          if (q < 0.56) out.c = f < 0.20 ? HOLY_5[4] : HOLY_5[3];
          else if (q < 0.86) out.c = f < 0.32 ? HOLY_5[2] : HOLY_5[1];
          else out.c = HOLY_5[1];
          // f12 スナップで 1px 芯を欠けさせず、f13 以降は点間引きへ移行
          out.a = f < 0.24 ? 1 : clamp(1 - (f - 0.24) / 0.18, 0.25, 1);
        }
      } else {
        const wq = (q - 1.0) / (wakeMul - 1.0);
        const env = Math.sin(Math.PI * clamp(pos, 0.06, 0.94));
        const fadeWake = thick ? 1.0 : Math.max(0, 1 - f / 0.24);
        const wAlpha = (0.58 * Math.pow(1 - wq, 1.45) + strand * 0.20) * env * fadeWake;
        if (wAlpha < 0.07) return;
        out.c = wq < 0.36 ? HOLY_5[2] : wq < 0.78 ? HOLY_5[1] : HOLY_5[0];
        out.a = clamp(wAlpha, 0, thick ? 0.74 : 0.44);
      }
    });

    const wr = clamp(W / s.W, 0.16, 1);
    const segs = 16;
    let prev = null;
    for (let i = 1; i < segs; i++) {
      const fU = i / segs;
      const uu = U * fU;
      const [rx, ry] = onSwing(s, s.R - 0.35, uu);
      if (prev) {
        const env = Math.pow(Math.sin(Math.PI * fU), 1.4);
        const gk = (thick ? 0.24 : 0.12 * (1 - f / 0.42)) * wr * env;
        if (gk > 0.014) p.glowLine(prev[0], prev[1], rx, ry, thick ? 1.5 : 1.0, HOLY_5[3], gk);
      }
      prev = [rx, ry];
    }
  }

  // f12..f16 の滑らかな点間引き減衰 (f12 は連続芯＋端から始まり、f13..f16 で均等に散って消滅)
  if (!thick && f >= 0.20 && f < 0.94) {
    const df = clamp((f - 0.20) / 0.74);
    const baseStep = 1.00 / Math.max(4, s.R);
    for (let idx = 0; ; idx++) {
      const uu = idx * baseStep;
      if (uu > U) break;
      const pos = uu / s.span;
      const edge = Math.sin(Math.PI * pos);
      const keep = 0.26 + 0.74 * edge;
      if (rand(idx * 17 + 3, 11, 29) < Math.pow(df, 0.92) / keep) continue;
      const [x, y] = onSwing(s, s.R - 0.5, uu);
      const col = df < 0.38 ? HOLY_5[3] : df < 0.74 ? HOLY_5[2] : HOLY_5[1];
      p.dot(x, y, col, Math.max(0.32, (1 - df * 0.58) * (0.55 + 0.45 * edge)));
    }
  }
}

export function create(o) {
  const Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks });
  const ANGLES = [
    [0.52, 1, -2, -2],
    [Math.PI - 0.52, -1, 2, -2],
    [-0.18, 1, 0, 2],
    [Math.PI + 0.82, -1, -2, 1],
    [-0.82, 1, 2, 1],
    [Math.PI - 0.20, -1, -1, -3],
    [0.24, 1, 1, 3],
  ];
  const cuts = ANGLES.map(([th, dir, ox, oy], i) => through(ox, oy, th, dir, 72, 0.76, 0.5, {
    W: 9.8, t0: 0.005 + i * 0.060, sweep: 0.014, hold: 0.017, trail: 0.36 - i * 0.025,
    snapDur: 0.008, snapCut: 0.84, traceFade: 0.14, noiseSeed: 19 + i * 17,
  }));

  const FIN_T0 = 0.468;
  const FIN = swing({
    cx: 0, cy: 2, R: 54, sy: 0.24, k: 0.14, rot: -0.06, a0: 0.14, dir: 1, span: 2.95,
    W: 21, t0: FIN_T0, sweep: 0.018, hold: 0.013, trail: 0.225,
    snapDur: 0.010, snapCut: 0.85, traceFade: 0.215, noiseSeed: 97,
  });

  // 水平バーコード線の代わりに掬い弧にぴたりと寄り添う風切り筋
  const windStrands = [
    { rOff: -4.2, u0: 0.16, len: 0.30, seed: 11 },
    { rOff: -2.0, u0: 0.48, len: 0.32, seed: 23 },
    { rOff:  1.8, u0: 0.12, len: 0.26, seed: 37 },
    { rOff:  3.6, u0: 0.60, len: 0.28, seed: 53 },
  ];

  const ends = cuts.map(slashEnd), done = cuts.map(() => false);
  const ripShards = [];
  let t = 0, finDone = false;

  return {
    update(dt) {
      t += dt;
      cuts.forEach((s, i) => {
        if (done[i] || t < s.t0 + s.sweep) return;
        done[i] = true;
        const e = ends[i];
        const baseA = Math.atan2(e.dy, e.dx);
        for (let k = 0; k < 2; k++) {
          const a = baseA + Rg.range(-0.22, 0.22), sp = Rg.range(120, 220);
          ps.spawn(P.SPARK, e.x, e.y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.04, 0.075));
        }
      });
      if (!finDone && t >= FIN_T0 + FIN.sweep) {
        finDone = true;
        // 掬い上げフィニッシュの左右接線＋中央斬撃沿いに飛ぶ黄金の裂け破片
        const wingFracs = [0.12, 0.25, 0.50, 0.74, 0.88];
        for (let i = 0; i < wingFracs.length; i++) {
          const tr = travel(FIN, FIN.span * wingFracs[i]);
          for (let j = 0; j < 2; j++) {
            const a = Math.atan2(tr.dy, tr.dx) + Rg.range(-0.28, 0.28), sp = Rg.range(95, 195);
            const life = Rg.range(0.12, 0.25);
            ripShards.push({ x: tr.x, y: tr.y, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, life, max: life, len: Rg.range(3.2, 6.4), hot: (i + j) % 2 === 0 });
          }
        }
        const eFin = slashEnd(FIN), eAng = Math.atan2(eFin.dy, eFin.dx);
        for (let k = 0; k < 10; k++) {
          const a = eAng + Rg.range(-0.28, 0.28), sp = Rg.range(150, 310);
          ps.spawn(P.SPARK, eFin.x, eFin.y, Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.10, 0.24));
        }
        const lives = [0.20, 0.26, 0.32, 0.39], fracs = [0.25, 0.45, 0.70, 0.90];
        for (let k = 0; k < lives.length; k++) {
          const tr = travel(FIN, FIN.span * fracs[k]), sp = Rg.range(45, 85);
          ps.spawn(P.MOTE, tr.x, tr.y, tr.dx * sp, tr.dy * sp, lives[k], k & 1 ? HOLY_5[4] : HOLY_5[3], 0.55);
        }
      }
      ps.update(dt);
      for (const m of ps.list) if (m.k === P.MOTE) { m.vx -= m.vx * 6.5 * dt; m.vy -= m.vy * 6.5 * dt; }
      for (let i = ripShards.length - 1; i >= 0; i--) {
        const sh = ripShards[i];
        sh.life -= dt;
        if (sh.life <= 0) { ripShards.splice(i, 1); continue; }
        sh.vx -= sh.vx * 5.4 * dt;
        sh.vy -= sh.vy * 5.4 * dt;
        sh.x += sh.vx * dt;
        sh.y += sh.vy * dt;
      }
    },
    draw(p) {
      // f14..f15 (t ~ 0.405..0.468s) で 7 本が交わる中心が鋭く閃く 2 コマ緊張ホールド
      const tensionBoost = (t >= 0.405 && t < FIN_T0 + 0.015) ? Math.max(0, 1 - Math.abs((t - 0.445) / 0.042)) : 0;

      // 段 1: 7 本の曲線えぐり斬り
      for (const s of cuts) gougeCritCut(p, s, t, o.flow, tensionBoost);

      // f14..f15: 丸ボヤを排した鋭利な黄金星ネクサス
      if (tensionBoost > 0.02) {
        drawNexusStar(p, 0, 0, 19 * tensionBoost, 9 * tensionBoost, -0.06, tensionBoost, 0.78);
      }

      // 段 2: 深く下を掬い上げる極太フィニッシュ (f16 クライマックス → f17..f29 点間引き)
      if (t >= FIN_T0) {
        gougeFinisher(p, FIN, t, o.flow);
      }

      // クライマックスの衝撃星 (f16 で鋭く閃き、f17..f22 は掬い弧に寄り添う風切り筋)
      const q = t - FIN_T0 - 0.012;
      if (q >= 0 && q < 0.036) {
        const starK = Math.sin(Math.PI * clamp(q / 0.036));
        drawNexusStar(p, 0, 12.5, 22 * starK, 7 * starK, -0.06, starK, 0.42);
      }
      if (q >= 0 && q < 0.19) {
        const k = q / 0.19;

        for (const ws of windStrands) {
          const uShift = 0.28 * k;
          const uA = clamp(ws.u0 + uShift, 0.04, 0.94);
          const uB = clamp(uA + ws.len * (1 - k * 0.45), uA + 0.02, 0.96);
          const segs = 10;
          if (k > 0.48) {
            const df = (k - 0.48) / 0.52;
            for (let i = 0; i <= segs; i++) {
              if (rand(i * 13 + ws.seed * 7, 5, 19) <= df) continue;
              const uu = FIN.span * (uA + ((uB - uA) * i) / segs);
              const [px, py] = onSwing(FIN, FIN.R + ws.rOff, uu);
              p.dot(px, py, df < 0.5 ? HOLY_5[2] : HOLY_5[1], 0.72 * (1 - df));
            }
          } else {
            let prev = null;
            for (let i = 0; i <= segs; i++) {
              const frac = i / segs;
              const uu = FIN.span * (uA + (uB - uA) * frac);
              const pt = onSwing(FIN, FIN.R + ws.rOff, uu);
              if (prev) {
                const col = k < 0.24 ? HOLY_5[4] : HOLY_5[3];
                p.line(prev[0], prev[1], pt[0], pt[1], col, (1 - k) * Math.sin(Math.PI * clamp(frac, 0.08, 0.92)));
              }
              prev = pt;
            }
          }
        }
      }

      // 飛び散る黄金裂片
      for (const sh of ripShards) {
        const k = sh.life / sh.max, sp = Math.hypot(sh.vx, sh.vy) || 1, ux = sh.vx / sp, uy = sh.vy / sp;
        const L = sh.len * (0.35 + 0.65 * k);
        const x0 = sh.x - ux * L, y0 = sh.y - uy * L;
        if (k < 0.34) {
          p.dot(sh.x, sh.y, k > 0.17 ? HOLY_5[2] : HOLY_5[1], clamp(k / 0.34, 0.3, 1));
        } else {
          p.line(x0, y0, sh.x - ux * L * 0.42, sh.y - uy * L * 0.42, HOLY_5[2], clamp(k * 1.15, 0.42, 1));
          p.line(sh.x - ux * L * 0.42, sh.y - uy * L * 0.42, sh.x, sh.y, sh.hot && k > 0.6 ? HOLY_5[4] : HOLY_5[3], 1);
        }
      }

      ps.draw(p);
    },
  };
}
