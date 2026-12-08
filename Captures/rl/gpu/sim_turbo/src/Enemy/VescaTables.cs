// 第 4 波・ヴェスカ (CPU の側): パッシブの名前 → E_VFlags のビット・敵の表のヴェスカの欄・遺物の表 (本物の apply を呼んで形を確かめる)・乱数の鍵・見張り・突き合わせの記録。
// 移した敵 = ヴェスカの 4 段 (〈boss_layer7〉〜〈_p4〉)。 突き合わせの組は --enemies vesca (4 段のどれかから始める・始めた段から最後まで通しで回す)。
// 移していない物 (見張りで止める): 端子の流れ (基本でない札) とヴェスカの組・武器とヴェスカの組・博士の時計 (BossTables.RefCheck)・天与の指輪の出目の再抽選と天与の盾の半減 (本体に書き手が無い・RefTurn)。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static class VescaTables
    {
        /// <summary>E_VFlags のビットの順のパッシブの id (VescaFx の RS〜DT と同じ並び)。</summary>
        public static readonly string[] Names =
        {
            RelicScholar.Id, StagnantTime.Id, new AnalyticComputation().SkillId, new RiftHeldOpen().SkillId,
            new ContinuousExperiment().SkillId, new RecurrentTruth().SkillId, new DivineTalent().SkillId,
        };
        /// <summary>--enemies vesca の組 (4 段・BossIds の定数)。</summary>
        public static readonly string[] Ids = { BossIds.VescaP1, BossIds.VescaP2, BossIds.VescaP3, BossIds.VescaFinal };

        public static bool IsVesca(string id) => BossIds.VescaStageOf(id) > 0;
        public static bool IsVescaPassive(string name) => Array.IndexOf(Names, name) >= 0;

        /// <summary>乱数の鍵 (表 K の 5〜10・TI.K_VRelic〜K_Stop の順)。</summary>
        public static IEnumerable<ulong> Keys()
        {
            ulong fnvDodge = SimTables.Fnv("combat.dodge");
            if (fnvDodge != VescaFx.FnvDodge) throw new Exception("VescaFx.FnvDodge が GameRng.Fnv1a64(\"combat.dodge\") と違う");
            yield return SimTables.Fnv("vesca.relic"); yield return SimTables.Fnv("vesca.relicNew"); yield return fnvDodge;
            yield return SimTables.Fnv("vesca.tenyo"); yield return SimTables.Fnv("combat.lightning"); yield return SimTables.Fnv(TerminalDeckState.StopRngKey);
        }

        static readonly PST[][] WantTriggers =
        {
            new[] { PST.OnTurnStart, PST.OnTurnEnd }, new PST[0], new[] { PST.OnRollLose }, new[] { PST.OnTurnStart },
            new[] { PST.OnTurnEnd }, new[] { PST.OnBattleStart, PST.OnTurnStart }, new[] { PST.OnTurnEnd },
        };
        static readonly IPassiveSkillEffect[] Effects =
        {
            new RelicScholar(), new StagnantTime(), new AnalyticComputation(), new RiftHeldOpen(), new ContinuousExperiment(), new RecurrentTruth(), new DivineTalent(),
        };

        /// <summary>敵の表のヴェスカの欄 (e = BossParams.Apply の後)。 ids = 突き合わせの敵の並び (次の段の番号を引く)。 ヴェスカでない敵は欄を 0 のまま (次の段は −1)。</summary>
        public static void Fill(int[] t, int b, EnemyData e, string[] ids)
        {
            t[b + TI.E_VNext] = -1;
            int f = 0;
            var order = new List<int>();
            foreach (var p in e.passiveSkills ?? new List<EnemyPassiveEntry>())
            {
                int i = Array.IndexOf(Names, p.internalName);
                if (i < 0) continue;
                if ((f & (1 << i)) != 0) throw new Exception("同じヴェスカのパッシブを 2 度持つ: " + e.id);
                f |= 1 << i; order.Add(i);
            }
            int stage = BossIds.VescaStageOf(e.id);
            if (stage == 0) { if (f != 0 || TenyoHeavy.Is(e)) throw new Exception("ヴェスカでない敵がヴェスカのパッシブか天与を持つ: " + e.id); return; }
            t[b + TI.E_VStage] = stage; t[b + TI.E_VFlags] = f;
            // 次の段: 〈連続実験〉の NextStageId (段 − 1 の添字) と TryAdvanceVescaChain の BossIds.VescaNextStage が同じ・突き合わせの組に入っていること
            string next = BossIds.VescaNextStage(e.id);
            var ns = (string[])typeof(ContinuousExperiment).GetField("NextStageId", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            if (ns[Math.Min(stage, ns.Length) - 1] != next) throw new Exception("〈連続実験〉の次の段が BossIds.VescaNextStage と違う: " + e.id);
            if (((f & VescaFx.CE) != 0) != (next != null)) throw new Exception("〈連続実験〉を持つ段と次の段のある段が違う (段の入れ替えの作りの前提): " + e.id);
            if (next != null) { int ni = Array.IndexOf(ids, next); if (ni < 0) throw new Exception("ヴェスカの次の段が突き合わせの敵の組に無い (--enemies vesca で 4 段をそろえる): " + next); t[b + TI.E_VNext] = ni; }
            // 同じ出来事を聞くパッシブの順 (VescaFx.TurnStart: 〈回帰性真理〉→〈遺物学者〉→〈裂け目〉)
            int Pos(int bit) => order.IndexOf(bit);
            int prt = Pos(5), prs = Pos(0), prf = Pos(3);
            if ((prt >= 0 && prs >= 0 && prt > prs) || (prs >= 0 && prf >= 0 && prs > prf) || (prt >= 0 && prf >= 0 && prt > prf))
                throw new Exception("ヴェスカの OnTurnStart のパッシブの並びが VescaFx の順 (回帰性真理 → 遺物学者 → 裂け目) と違う: " + e.id);
            // 停滞する時間: 引いた端子 1 枚あたりの止まる確率 → GameRng.Value < p の閾値 (上位 24 bit < ceil(p × 2^24))
            float p0 = StagnantTime.StopChance(e);
            if ((p0 > 0f) != ((f & VescaFx.ST) != 0)) throw new Exception("〈停滞する時間〉の確率と持つかが合わない: " + e.id);
            t[b + TI.E_VStopThr] = p0 > 0f ? (int)Math.Ceiling(p0 * 16777216.0) : 0;
            t[b + TI.E_VRift] = UnityEngine.Mathf.CeilToInt(e.maxHP * RiftHeldOpen.LossRate);
            float tShPct = BossParams.Param(e.id, BossParam.TenyoShieldPct);
            t[b + TI.E_VTShieldPctBits] = BitConverter.SingleToInt32Bits(tShPct);
            t[b + TI.E_VTShield] = (int)Math.Round(e.maxHP * tShPct / 100f);   // TenyoHeavy.OnTurnStart の盾 (ctx.enemyMaxHP = 段の最大 HP)
            t[b + TI.E_VTBite] = BossParams.ParamInt(e.id, BossParam.TenyoSwordBite);
            if (DivineTalent.Thresholds.Length != VescaFx.Thresholds) throw new Exception("〈天与の才〉の閾値の数が 2 でない");
            for (int i = 0; i < VescaFx.Thresholds; i++) t[b + TI.E_VThr0 + i] = DivineTalent.ThresholdHP(e.maxHP, i);
            // 作りの前提 (違えば止める)
            if (t[b + TI.E_Flags] != 0 || t[b + TI.E_BossFlags] != 0) throw new Exception("ヴェスカの段がヴェスカ以外のパッシブを持つ (段の入れ替えで敵のパッシブの欄を戻していない): " + e.id);
            if (e.heavyPeriod > 0 && (!TenyoHeavy.Is(e) || !string.IsNullOrEmpty(e.heavyCycle))) throw new Exception("ヴェスカの段の大技が天与の周期でない: " + e.id);
            if (e.guardPeriod > 0 || e.openingTurns > 0) throw new Exception("構え・先手を持つヴェスカの段は移していない: " + e.id);
            var (gMax, _) = BossParams.DownGauge(e.id);
            if (gMax <= 0) throw new Exception("混乱ゲージの無いヴェスカの段は移していない: " + e.id);
            // 挑戦カード〈受身〉は GPU 側 BossFx / VescaFx で s.chal から動的に反映
            // 博士の〈止まらない時計〉: ResetBossDown の ResetGauge(gMax, 増え方, (int)(gMax × VescaClockGaugeStart)) → Min(gMax − 1, Max(0, 始まり))
            t[b + TI.E_VClockG] = Math.Min(gMax - 1, Math.Max(0, (int)(gMax * BossParams.VescaClockGaugeStart)));
        }

        /// <summary>起動時の見張り (パッシブの出来事・ダウン中に止まる物・移していない組)。</summary>
        public static void Check()
        {
            for (int i = 0; i < Names.Length; i++)
            {
                var got = Effects[i].Triggers.OrderBy(x => x).ToArray(); var want = WantTriggers[i].OrderBy(x => x).ToArray();
                if (!got.SequenceEqual(want)) throw new Exception("ヴェスカのパッシブの出来事が VescaFx の作りと違う: " + Names[i]);
                bool skip = BossDownPassives.SkipsDuringDown(Names[i]);
                if (skip != (i == 0 || i == 5)) throw new Exception("「ダウン中は発動しない」の一覧が VescaFx の作り (遺物学者・回帰性真理) と違う: " + Names[i]);
            }
            if (!BossDownPassives.SkipsDuringDown(MiasmaCorrosion.Id)) throw new Exception("ダウンの後始末の前提が違う");
            bool any = SimTables.EnemyIds.Any(IsVesca);
            if (!any) return;
            if (TerminalCards.CarryMode != HandCarryMode.Pick) throw new Exception("手札の持ち越しの規則が Pick でない (止まった札の残し方・SimKernel の基本の道)");
            if (!GameHooks.HeavyChargeNoAttack) throw new Exception("チャージの口が既定でない");
            if (VescaRelicPool.MassiveBleedDamagePerStack <= 0 || AnalyticComputation.Cap > 1f) throw new Exception("ヴェスカの定数が想定外");
        }

        // ── 遺物の表 ──

        static readonly string[] Allowed = { "_vescaShield", "vescaBleedOnHit", "vescaShieldReflectRate", "playerHealHalvedTurns", "lightningRodArmed", "playerBlockIgnored",
                                             "playerAttackPowerPenalty", "vescaExecuteArmed", "vescaMaxHpBiteOnHit" };

        static Dictionary<string, string> Fields(CombatContext ctx)
        {
            var d = new Dictionary<string, string>();
            foreach (var fi in typeof(CombatContext).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var ft = fi.FieldType;
                if (!(ft.IsPrimitive || ft.IsEnum)) continue;
                d[fi.Name] = Convert.ToString(fi.GetValue(ctx), System.Globalization.CultureInfo.InvariantCulture);
            }
            foreach (var kv in ctx.accumulatedValues) d["acc:" + kv.Key] = kv.Value.ToString("R");
            return d;
        }

        struct Probe { public int dice, shield, bleed, fist, heal, rod, awl, pen, exec, bite, charge; public float refl; }

        static Probe Run(VescaRelic r, int charge, bool preset, int times)
        {
            var ctx = new CombatContext(100);
            if (charge > 0) ctx.accumulatedValues["mutualCharge"] = charge;
            if (preset) { ctx.vescaShieldReflectRate = 5f; ctx.playerHealHalvedTurns = 9; }
            if (ctx.GetCharge() != charge) throw new Exception("充電の欄の前提が違う");
            var before = Fields(ctx);
            for (int k = 0; k < times; k++) r.apply(ctx);
            var after = Fields(ctx);
            foreach (var kv in after)
            {
                before.TryGetValue(kv.Key, out var bv);
                if (bv == kv.Value) continue;
                bool ok = Array.IndexOf(Allowed, kv.Key) >= 0 || kv.Key == "acc:" + VescaRelicPool.KeyDiceBonusThisTurn || kv.Key == "acc:" + VescaRelicPool.KeyChargedFistPending || kv.Key == "acc:mutualCharge";
                if (!ok) throw new Exception("遺物が移していない欄を書いた: " + r.name + " / " + kv.Key);
            }
            return new Probe
            {
                dice = (int)ctx.GetAccumulated(VescaRelicPool.KeyDiceBonusThisTurn), shield = ctx.vescaShield, bleed = ctx.vescaBleedOnHit,
                fist = ctx.GetAccumulated(VescaRelicPool.KeyChargedFistPending) > 0f ? 1 : 0, heal = ctx.playerHealHalvedTurns, rod = ctx.lightningRodArmed ? 1 : 0,
                awl = ctx.playerBlockIgnored ? 1 : 0, pen = ctx.playerAttackPowerPenalty, exec = ctx.vescaExecuteArmed ? 1 : 0, bite = ctx.vescaMaxHpBiteOnHit,
                charge = ctx.GetCharge(), refl = ctx.vescaShieldReflectRate,
            };
        }

        /// <summary>遺物の表 (VescaFx.R_* × 15 品・段ごとの山)。 本物の apply を素の文脈に呼んで、 VescaFx.Apply の形 (足す・最大・旗・充電の半分を出目へ) に入るかを確かめる。</summary>
        public static int[] RelicTable()
        {
            var all = VescaRelicPool.All;
            if (all.Count != VescaFx.RelicN) throw new Exception("遺物の数が " + VescaFx.RelicN + " でない: " + all.Count);
            var tab = new int[VescaFx.RelicN * VescaFx.RS_ + 4 * 3];
            for (int i = 0; i < all.Count; i++)
            {
                var r = all[i];
                if (i > 0 && r.rarity < all[i - 1].rarity) throw new Exception("遺物の並びが等級の昇順でない (段の山 = 先頭から): " + r.name);
                var a = Run(r, 0, false, 1); var c = Run(r, 10, false, 1); var x = Run(r, 0, true, 1); var d = Run(r, 0, false, 2);
                int steal = 0;
                if (c.dice != a.dice || c.charge != 10)
                {
                    if (c.dice - a.dice != 5 || c.charge != 5) throw new Exception("遺物の充電の扱いが「半分を没収して出目へ」でない: " + r.name);
                    steal = 1;
                }
                if (c.shield != a.shield || c.bleed != a.bleed || c.pen != a.pen || c.bite != a.bite || c.fist != a.fist || c.heal != a.heal || c.refl != a.refl)
                    throw new Exception("遺物が充電で変わる: " + r.name);
                // 足す欄は 2 回で倍・旗は同じ・反射率と腐敗のターンは最大 (前の値 5 / 9 を下げない)
                if (steal == 0 && (d.dice != 2 * a.dice || d.shield != 2 * a.shield || d.bleed != 2 * a.bleed || d.pen != 2 * a.pen || d.bite != 2 * a.bite
                                   || d.fist != a.fist || d.rod != a.rod || d.awl != a.awl || d.exec != a.exec || d.heal != a.heal || d.refl != a.refl))
                    throw new Exception("遺物の効果が「足す / 旗 / 最大」の形でない: " + r.name);
                if (x.refl != Math.Max(5f, a.refl) || x.heal != Math.Max(9, a.heal)) throw new Exception("反射率か腐敗のターンが最大の形でない: " + r.name);
                int o = i * VescaFx.RS_;
                tab[o + VescaFx.R_Rar] = (int)r.rarity; tab[o + VescaFx.R_Dice] = a.dice; tab[o + VescaFx.R_Shield] = a.shield; tab[o + VescaFx.R_Bleed] = a.bleed;
                tab[o + VescaFx.R_Fist] = a.fist; tab[o + VescaFx.R_Refl] = BitConverter.SingleToInt32Bits(a.refl); tab[o + VescaFx.R_Heal] = a.heal;
                tab[o + VescaFx.R_Rod] = a.rod; tab[o + VescaFx.R_Awl] = a.awl; tab[o + VescaFx.R_Pen] = a.pen; tab[o + VescaFx.R_Exec] = a.exec; tab[o + VescaFx.R_Bite] = a.bite;
                tab[o + VescaFx.R_Steal] = steal;
            }
            for (int st = 1; st <= 4; st++)
            {
                var pool = VescaRelicPool.ForStage(st); var fresh = VescaRelicPool.NewTierForStage(st);
                for (int k = 0; k < pool.Count; k++) if (pool[k] != all[k]) throw new Exception("段の山が All の先頭からでない: 段 " + st);
                int fs = fresh.Count > 0 ? all.IndexOf(fresh[0]) : 0;
                for (int k = 0; k < fresh.Count; k++) if (all.IndexOf(fresh[k]) != fs + k) throw new Exception("新しい等級が続いていない: 段 " + st);
                int o = VescaFx.RelicN * VescaFx.RS_ + (st - 1) * 3;
                tab[o] = pool.Count; tab[o + 1] = fs; tab[o + 2] = fresh.Count;
            }
            return tab;   // shortcut: 〈遺物学者〉の再抽選の回数 32 (Execute の局所の const) はリフレクションで読めない。 変わったら VescaFx.MaxAttempts を直す
        }

        // ── 本物の側 ──

        static string _lastStageKey;

        /// <summary>[Snap] 本物の側のヴェスカの欄 (101 番から・SimKernel.SnapField と同じ並び)。</summary>
        public static int[] Capture(CombatManager cm, CombatContext ctx, TerminalDeckState deck)
        {
            if (_lastStageKey == null) _lastStageKey = (string)typeof(RelicScholar).GetField("KeyLastStage", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue();
            int cStop = 0;
            var counters = GameRng.CaptureState();
            for (int i = 0; i < counters.counterKeys.Count; i++) if (counters.counterKeys[i] == TerminalDeckState.StopRngKey) cStop = counters.counterValues[i];
            int stop = 0;
            var sa = deck.state.stopped;
            if (sa != null) { if (sa.Length > 30) throw new Exception("場が 30 枚を超えた"); for (int i = 0; i < sa.Length; i++) if (sa[i]) stop |= 1 << i; }
            int drawn = 0;
            if (ctx.vescaDrawnRelics != null)
                foreach (var n in ctx.vescaDrawnRelics) { int k = VescaRelicPool.All.FindIndex(r => r.name == n); if (k < 0) throw new Exception("知らない遺物: " + n); drawn |= 1 << k; }
            int Bits(float f) => BitConverter.SingleToInt32Bits(f);
            return new[]
            {
                PairTables.IndexOf(cm.CurrentEnemy?.id) /* [rest-a] 2 体戦は 1 体目の id が並びに 2 度出る */, ctx.vescaShield, ctx.vescaShieldAbsorbedThisTurn, Bits(ctx.vescaShieldReflectRate), ctx.massiveBleedStacks,
                Bits(ctx.enemyDodgeChance), ctx.enemyDodgeCooldown, ctx.vescaDoubleDrawNextTurn ? 1 : 0, ctx.vescaThresholdsPassed, ctx.healHalved ? 1 : 0, ctx.playerHealHalvedTurns,
                (int)ctx.GetAccumulated(VescaRelicPool.KeyChargedFistPending), (int)ctx.GetAccumulated(VescaRelicPool.KeyChargedFistStacks), (int)ctx.GetAccumulated(_lastStageKey),
                (int)TenyoHeavy.Pending, (int)TenyoHeavy.Last, TenyoHeavy.RingStopTurn, cStop, stop, ctx.enemyRecurrentTruth ? 1 : 0, drawn,
                GameManager.Instance.Run.terminalWhetBonus,
            };
        }

        /// <summary>毎ターンの見張り: 本体に書き手の無い欄 (天与の盾の半減・天与の指輪の出目の再抽選) が立っていない・予約の名前が段の id。</summary>
        public static void RefTurn(CombatContext ctx)
        {
            if (ctx.vescaHalvesDamageThisTurn || ctx.playerHighDiceCrushed) throw new Exception("天与の盾の半減・天与の指輪の出目の再抽選 (旧い DIVINE) は移していない");
            if (ctx.enemyDamageTakenMultiplier > 0f && ctx.enemyDamageTakenMultiplier < 1f) throw new Exception("敵の被ダメの倍率 < 1 は移していない (BOT の旧い経路)");
        }

        /// <summary>網羅の一覧 (vFired のビットの並び: パッシブ 7 → 遺物 15 → 仕掛け)。</summary>
        public static string[] FiredNames()
        {
            var l = new List<string> { "〈遺物学者〉の抽選", "〈停滞する時間〉で止めた", "〈解析演算〉の回避率", "〈裂け目〉", "〈連続実験〉の予約", "〈回帰性真理〉の半減と臨界", "〈天与の才〉" };
            foreach (var r in VescaRelicPool.All) l.Add("遺物〈" + r.name + "〉");
            l.AddRange(new[] { "天与の剣", "天与の盾", "天与の指輪", "回避した", "シールドが吸った", "シールドの反射", "大出血", "最大 HP の削り", "処刑人の烙印", "段の入れ替え" });
            l.AddRange(new[] { "博士の時計", "〈落雷の避雷針〉で出目を変えた", "〈貫きの錐〉でブロックを削った", "", "腐敗で回復を半分にした", "〈刻〉で充電を奪った", "天与の指輪で札を止めた", "最後の守りの段の入れ替え" });
            return l.ToArray();
        }

        public static string Coverage(int[] fired, int fights, out int zero)
        {
            var names = FiredNames();
            var sb = new System.Text.StringBuilder($"ヴェスカの網羅 (起きた戦闘 / ヴェスカの戦闘 {fights}):");
            var zl = new List<string>(); zero = 0;
            for (int k = 0; k < names.Length; k++)
            {
                if (names[k].Length == 0) continue;   // 空き (F2Pen は遺物の網羅で数える)
                sb.Append($"\n  {names[k]}: {fired[k]}");
                if (fired[k] == 0) { zero++; zl.Add(names[k]); }
            }
            sb.Append($"\nヴェスカの網羅で 0: {zero}" + (zero > 0 ? " (" + string.Join("・", zl) + ")" : ""));
            return sb.ToString();
        }
    }
}
