// DICE BOUND 用 (2026-11-24 / 2026-12-04 Take 2 バーコード線・ほうき残り排除改修): melee/thrust の写し (盾の叩きつけ用に 90 度回して使う)。
// smear: false (既定) は melee/thrust と 1 バイトも変わらない。
// smear: true では、f1 の 1px バーコード線束 (flankLines) と f3 の 9 本ほうき残りを完全廃止し、
// 盾楔の芯に収まる 3 本の鋭いコア槍筋が f2 (Climax) で FEET (y=197) へ直撃して即座に床面アンビル閃光＆低角スパークへ転じる。
import { Particles, Lights, P, Rng, fit, sparkle, clamp, smooth, ease, rand, TAU, WHITE } from "../../core/index.js";

export const meta = {
  name: "Slam thrust (DICE BOUND)",
  desc: "A piercing stab: a bundle of streaks shoots out from the hand to a point, a long four-point star flares at the tip with a pierce ring, sparks and speed lines.",
  tags: ["dicebound", "melee", "thrust", "shield", "one-shot"],
  size: [196, 76],
  origin: [34, 62],
  duration: 0.75,
  loop: false,
  fps: 30,
  bg: "ground",
  actor: 2,
  options: {
    palette: ["#2a1608", "#6b3c10", "#b8701a", "#f0b42e", "#ffe27a", "#fff6cf", "#ffffff"],
    sparks: ["#fff3a6", "#ffe26b", "#ff8a2a", "#f2561d"],
    reach: 66,
    smear: false,
    crit: false,
    seed: 4,
  },
};

function longStar(p, x, y, L, k, C, sharp = false) {
  if (L < 1) return;
  if (sharp) {
    // rot = PI/2 配置時: dx が上下・dy が左右。接地アンビル方向 (dy) に鋭くテーパーする十字閃光を描き、丸ボケ p.glow は不使用
    const arms = [[1, 0, L * 0.36], [-1, 0, L * 0.68], [0, -1, L * 1.18], [0, 1, L * 1.12]];
    for (const [dx, dy, len] of arms) {
      const m1 = len * 0.36, m2 = len * 0.72;
      p.line(x, y, x + dx * m1, y + dy * m1, WHITE, k);
      p.line(x + dx * m1, y + dy * m1, x + dx * m2, y + dy * m2, C[4], k * 0.9);
      p.line(x + dx * m2, y + dy * m2, x + dx * len, y + dy * len, C[2], k * 0.65);
    }
    for (const [dx, dy, sc] of [[-0.58, 1, 0.48], [-0.52, -1, 0.42]]) {
      const dl = L * sc;
      p.line(x, y, x + dx * dl, y + dy * dl, C[4], k * 0.82);
    }
    p.px(x, y, WHITE);
    p.glowLine(x, y - L * 0.85, x, y + L * 0.80, 1.5, C[4], 0.24 * k);
    return;
  }
  const origArms = [[1, 0, L], [-1, 0, L * 0.7], [0, -1, L * 0.42], [0, 1, L * 0.42]];
  for (const [dx, dy, len] of origArms)
    for (let d = 1; d <= len; d += 0.5) {
      const u = d / len, c = u < 0.3 ? WHITE : u < 0.65 ? C[5] : C[4];
      p.dot(x + dx * d, y + dy * d, c, u < 0.7 ? 1 : 1 - (u - 0.7) / 0.35);
      if (u < 0.25 && len > 6) (p.dot(x + dx * d - dy, y + dy * d + dx, C[5]), p.dot(x + dx * d + dy, y + dy * d - dx, C[5]));
    }
  for (const [dx, dy] of [[1, 1], [1, -1], [-1, 1], [-1, -1]]) for (let d = 1; d <= Math.min(3, L * 0.14); d++) p.px(x + dx * d, y + dy * d, d < 2 ? C[5] : C[4]);
  p.px(x, y, WHITE);
  p.glow(x, y, 6 + L * 1.3, C[4], 0.35 * k);
  p.glow(x, y, 3 + L * 0.4, WHITE, 0.3 * k);
}

function sharpStreak(p, x0, y0, x1, y1, C, k = 1, hot = false) {
  const dx = x1 - x0, dy = y1 - y0, L = Math.hypot(dx, dy);
  if (L < 1 || k <= 0.02) return;
  const a1 = 0.38, a2 = 0.78;
  const mx1 = x0 + dx * a1, my1 = y0 + dy * a1, mx2 = x0 + dx * a2, my2 = y0 + dy * a2;
  p.line(x0, y0, mx1, my1, hot ? C[3] : C[2], k * 0.68);
  p.line(mx1, my1, mx2, my2, hot ? C[4] : C[3], k * 0.92);
  p.line(mx2, my2, x1, y1, WHITE, k);
}

export function create(o) {
  const C = fit(o.palette, 7), Rg = new Rng(o.seed), ps = new Particles({ rng: Rg, ground: () => 0, sparks: o.sparks }), lights = new Lights();
  const sm = !!o.smear, crit = !!o.crit;
  // speed=0.5 のとき:
  //   f1 (t=0.0208s): 盾楔内部のコア槍筋として急降下
  //   f2 (t=0.0417s >= OUT=0.038s): FEET (ITX=72.2) へ完全着弾・炸裂
  //   f3 (t=0.0625s >= OUT+HOLD+PULL=0.058s): 直線筋は完全に床へ吸い込まれ終了し、ほうき状の広がり残りをゼロにする!
  const OUT = sm ? 0.038 : 0.07, HOLD = sm ? 0.002 : 0.06, PULL = sm ? 0.018 : 0.2;
  const HX = 9, HY = -20, TX = HX + o.reach, TY = HY;
  const ITX = sm ? TX + 3.2 : TX;

  // smear: 盾楔 (w=20..44) の芯にぴったり収まる 3 本の非対称コア槍筋のみ (外側のバーコード直線群は廃止)
  const streaks = sm
    ? [-2.1, 0.2, 2.5].map((off, idx) => ({
        off,
        x0: 27 + idx * 2.2 + Rg.range(0, 2.5),
        t0: Math.abs(off) * 0.0008,
        w: Math.abs(off) < 1 ? 1.5 : 1,
        hot: Math.abs(off) < 1.2,
        len: 1 - Math.abs(off) * 0.012,
        id: idx + 1,
      }))
    : [-7, -4, -2, 0, 2, 4, 7].map((off) => ({ off, x0: HX + 1 + Rg.range(0, 5) + Math.abs(off) * 0.6, t0: Rg.range(0, 0.02) + Math.abs(off) * 0.003, w: off === 0 ? 2 : 1, hot: off === 0, len: Rg.range(0.75, 1) }));

  const sharpSparks = [];
  const lines = [];
  let t = 0, struck = false;
  return {
    update(dt) {
      t += dt;
      if (!sm) {
        if (t < OUT + 0.08 && Rg.chance(0.5)) {
          const s = Rg.sign();
          lines.push({ x: HX + Rg.range(0, o.reach * 0.6), y: HY + s * Rg.range(7, 17), l: Rg.range(18, 42), v: Rg.range(200, 340), t });
        }
        for (let i = lines.length - 1; i >= 0; i--) if (t - lines[i].t > 0.24) lines.splice(i, 1);
        for (const l of lines) l.x += l.v * dt;
      }
      if (!struck && t >= OUT) {
        struck = true;
        if (sm) {
          // 左右非対称に床際から斜め上へ弾ける鋭い鋼スパーク
          const nSp = crit ? 13 : 11;
          for (let i = 0; i < nSp; i++) {
            const side = i % 2 ? 1 : -1;
            const asym = side < 0 ? 1.15 : 0.88;
            const ang = Rg.range(0.10, 0.58) * (side < 0 ? 0.92 : 1.12);
            const sp = Rg.range(165, 310) * asym;
            const life = Rg.range(0.052, 0.102);
            sharpSparks.push({
              x: ITX - Rg.range(0, 1.6),
              y: TY + side * Rg.range(2.0, 7.5),
              vx: -Math.sin(ang) * sp * 0.68,
              vy: side * Math.cos(ang) * sp,
              life,
              max: life,
            });
          }
        } else {
          lights.add(TX, TY, 44, C[4], 0.45, 0.3);
          lights.add(TX, TY, 14, WHITE, 0.6, 0.06);
          for (let i = 0; i < 12; i++) {
            const a = Rg.range(-0.55, 0.45), sp = Rg.range(150, 330);
            ps.spawn(P.SPARK, TX, TY, Math.cos(a) * sp, Math.sin(a) * sp - 30, Rg.range(0.12, 0.35));
          }
          for (let i = 0; i < 10; i++) {
            const a = Rg.range(-0.9, 0.9) + (Rg.chance(0.3) ? Math.PI : 0), sp = Rg.range(40, 120);
            ps.spawn(P.MOTE, TX + Rg.range(-6, 2), TY + Rg.range(-2, 2), Math.cos(a) * sp, Math.sin(a) * sp, Rg.range(0.25, 0.5), Rg.chance(0.5) ? C[5] : C[4], 0.6);
          }
          for (let i = 0; i < 4; i++) ps.spawn(P.STAR, TX + Rg.range(-10, 8), TY + Rg.range(-9, 9), 0, -3, Rg.range(0.2, 0.4), Rg.chance(0.5) ? C[5] : WHITE, Rg.range(1, 2), Rg.range(0.06, 0.2));
        }
      }
      if (sm) {
        for (let i = sharpSparks.length - 1; i >= 0; i--) {
          const spk = sharpSparks[i];
          spk.life -= dt;
          if (spk.life <= 0) { sharpSparks.splice(i, 1); continue; }
          spk.vx += 240 * dt;
          spk.vx -= spk.vx * 3.2 * dt;
          spk.vy -= spk.vy * 3.2 * dt;
          spk.x = Math.min(ITX + 0.3, spk.x + spk.vx * dt);
          spk.y += spk.vy * dt;
        }
      } else {
        ps.update(dt);
        lights.update(dt);
      }
    },
    draw(p) {
      if (sm) {
        if (t <= 0.01) return;
        const pull = smooth(OUT + HOLD, OUT + HOLD + PULL, t);
        if (pull < 1) {
          for (const s of streaks) {
            const u = clamp((t - s.t0) / OUT), head = ease.outExpo(u);
            if (u <= 0) continue;
            const y0 = HY + s.off, end = s.x0 + (ITX - s.x0) * s.len;
            const x1 = s.x0 + (end - s.x0) * head;
            const xa = s.x0 + (end - s.x0) * pull;
            const yAt = (x) => y0 + (TY - y0) * clamp((x - s.x0) / (ITX - s.x0)) * 0.88;
            sharpStreak(p, xa, yAt(xa), x1, yAt(x1), C, 1 - pull * 0.6, s.hot);
          }
        }
        // f2 着弾の鋭いアンビル十字星 (f3 では控えめな余光に絞る)
        const q = t - OUT;
        if (q >= 0 && q < 0.065) {
          const g = ease.outBack(clamp(q / 0.015), 1.7) * (1 - smooth(0.015, 0.065, q));
          longStar(p, ITX - 0.5, TY, (crit ? 19 : 16) * g, 1 - q / 0.065, C, true);
        }
        // 床際を跳ねる非対称スパーク
        for (const spk of sharpSparks) {
          const k = spk.life / spk.max;
          const sp = Math.hypot(spk.vx, spk.vy) || 1, ux = spk.vx / sp, uy = spk.vy / sp;
          const len = Math.min(4.6, 1.0 + sp * 0.015) * (0.45 + 0.55 * k);
          p.line(spk.x - ux * len, spk.y - uy * len, spk.x, spk.y, k > 0.48 ? WHITE : C[4], Math.max(0.42, k));
        }
        return;
      }
      if (t < 0.05) sparkle(p, HX + 2, HY, 5 * (1 - t / 0.05) + 1, C[5], C[3], 0.4);
      for (const l of lines) {
        const k = (t - l.t) / 0.24;
        for (let d = 0; d < l.l * (1 - k * 0.6); d++) p.dot(l.x - d, l.y, d < 3 ? WHITE : d < l.l * 0.4 ? C[5] : C[3], (1 - d / l.l) * (1 - k));
      }
      const pull = smooth(OUT + HOLD, OUT + HOLD + PULL, t);
      for (const s of streaks) {
        const u = clamp((t - s.t0) / OUT), head = ease.outExpo(u);
        if (u <= 0 || pull >= 1) continue;
        const y0 = HY + s.off, end = s.x0 + (TX - s.x0) * s.len, x1 = s.x0 + (end - s.x0) * head, xa = s.x0 + (end - s.x0) * Math.max(pull, head * 0.35 * (1 - s.len) * 3);
        const yAt = (x) => y0 + (TY - y0) * clamp((x - s.x0) / (TX - s.x0)) * 0.85;
        for (let x = xa; x <= x1; x += 0.5) {
          const v = (x - xa) / Math.max(1, x1 - xa), c = v > 0.88 ? WHITE : s.hot ? (v > 0.35 ? C[6] : C[5]) : v > 0.55 ? C[5] : v > 0.25 ? C[4] : C[3];
          p.dot(x, yAt(x), c, v < 0.12 ? v / 0.12 : 1);
          if (s.w > 1 && v > 0.1) p.dot(x, yAt(x) + 1, v > 0.6 ? C[5] : C[3], v < 0.2 ? v / 0.2 : 1);
        }
      }
      if (t < OUT + HOLD + PULL) p.glowLine(HX + (TX - HX) * pull, HY, HX + (TX - HX) * ease.outExpo(clamp(t / OUT)), TY, 6, C[4], 0.22 * (1 - pull));
      const q = t - OUT;
      if (q >= 0 && q < 0.4) {
        const g = ease.outBack(clamp(q / 0.04), 2.4) * (1 - smooth(0.08, 0.4, q)) * (1 + 0.12 * Math.sin(q * 70));
        longStar(p, TX, TY, 24 * g, 1 - q / 0.4, C);
      }
      if (q >= 0 && q < 0.2) {
        const k = q / 0.2, rx = 2 + 7 * ease.outCubic(k), ry = 4 + 12 * ease.outCubic(k);
        for (let a = 0; a < TAU; a += 0.05) p.dot(TX + 4 + 10 * k + Math.cos(a) * rx, TY + Math.sin(a) * ry, k < 0.3 ? WHITE : C[5], 1.15 - k);
      }
      ps.draw(p);
      lights.draw(p);
    },
  };
}
