// 第 3 波・ボス (CPU の側): ボスのパッシブの名前 → E_BossFlags のビット・敵の表のボスの欄・混乱ゲージの満タンの表・見張り・突き合わせの記録。
// 移したボス = 層 2〜6 の 5 体 (〈boss_layer2〉〜〈boss_layer6〉)。 ヴェスカ (〈boss_layer7〉〜_p4・4 段連戦) と 5 層裏 (〈boss_layer5_hidden〉) は移していない (Portable が止める)。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static class BossTables
    {
        /// <summary>E_BossFlags のビットの順のパッシブの id (BossFx の定数と同じ並び)。</summary>
        public static readonly string[] Names =
        {
            new GoblinKingsCall().SkillId, MiasmaCorrosion.Id, new MirrorTwinsResponse().SkillId, new JudgmentFlames().SkillId,
            EmberOmen.Id, new AshRegrowth().SkillId, new EmberFury().SkillId, new ScorchedPact().SkillId, BlazeBrand.Id,
        };

        /// <summary>移したボス (仕掛けのあるボス)。 BossIds の定数を経由する。</summary>
        public static readonly string[] Ported = { BossIds.Layer3Goblin, BossIds.Layer3Marsh, BossIds.Layer3Mirror, BossIds.Layer5Judgment, BossIds.Layer6Ash };

        public static bool IsPorted(string id) => Array.IndexOf(Ported, id) >= 0 || VescaTables.IsVesca(id) || RestBTables.IsSg(id);   // [rest-b] 5 層裏 (RestB)   // 第 4 波: ヴェスカの 4 段 (混乱ゲージ・天与は BossFx と VescaFx)

        /// <summary>ボスのパッシブ → E_BossFlags (移していないボスのパッシブは EnemyTables.Flags が止める)。</summary>
        public static int Flags(EnemyData e)
        {
            int f = 0;
            foreach (var p in e.passiveSkills ?? new List<EnemyPassiveEntry>())
            {
                int b = Array.IndexOf(Names, p.internalName);
                if (b >= 0) f |= 1 << b;
            }
            return f;
        }

        public static bool IsBossPassive(string name) => Array.IndexOf(Names, name) >= 0;

        /// <summary>敵の表のボスの欄 (e = BossParams.Apply の後の敵)。 満タンの表は t の後ろへ足す (ag の前・オフセットは E_GaugeTab)。</summary>
        public static void Fill(int[] t, int b, EnemyData e, List<int> gaugeTab, int gaugeBase)
        {
            int Bits(float x) => BitConverter.SingleToInt32Bits(x);
            t[b + TI.E_HeavyPeriod] = Math.Max(0, e.heavyPeriod);
            t[b + TI.E_HeavyMulBits] = Bits(e.heavyMul > 0f ? e.heavyMul : 1f);
            t[b + TI.E_HeavyLightBits] = Bits(e.heavyLightMul > 0f ? e.heavyLightMul : 1f);
            t[b + TI.E_HeavyEmber] = e.heavyCycle == EnemyData.HeavyCycleEmber ? 1 : 0;
            t[b + TI.E_BossFlags] = Flags(e);
            var (gMax, gGrow) = BossParams.DownGauge(e.id);
            t[b + TI.E_GaugeMax] = Math.Max(0, gMax);
            t[b + TI.E_GaugeTab] = gaugeBase + gaugeTab.Count;
            int m = Math.Max(0, gMax);
            for (int i = 0; i < TI.GaugeTabLen; i++) { gaugeTab.Add(m); if (m > 0) m = BossDown.GrownMax(m, Math.Max(0f, gGrow)); }
            string id = e.id;
            t[b + TI.E_AshHeal] = Math.Max(1, UnityEngine.Mathf.FloorToInt(e.maxHP * BossParams.Param(id, BossParam.RegrowthRate)));
            t[b + TI.E_MirrorThr] = UnityEngine.Mathf.Max(12, e.maxHP * 4 / 100);
            t[b + TI.E_MirrorCap] = UnityEngine.Mathf.Max(0, BossParams.ParamInt(id, BossParam.MirrorReflectCap));
            t[b + TI.E_PoisonCap] = UnityEngine.Mathf.Max(1, BossParams.ParamInt(id, BossParam.PoisonStackCap));
            t[b + TI.E_GoblinAdd] = UnityEngine.Mathf.Max(0, BossParams.ParamInt(id, BossParam.GoblinCall));
            t[b + TI.E_JudgeCap] = BossParams.ParamInt(id, BossParam.ChipCap);
            t[b + TI.E_FuryAtk] = BossParams.ParamInt(id, BossParam.FuryAttack);
            t[b + TI.E_BlazePer] = BossParams.ParamInt(id, BossParam.BlazeBurstPerStack);
            t[b + TI.E_BlazeShield] = BossParams.ParamInt(id, BossParam.BlazePerShield);
            // 見張り: GPU の作りの前提 (違えば止める)
            if (e.guardPeriod > 0 && (gMax > 0 || e.heavyPeriod > 0)) throw new Exception("構えの周期を持つボスは移していない (周期の起点の取り消し・ClassifyInstant の構え): " + id);
            if (e.openingTurns > 0 && e.heavyPeriod > 0) throw new Exception("先手と大技を両方持つ敵は移していない: " + id);
            if (TenyoHeavy.Is(e) && !VescaTables.IsVesca(id)) throw new Exception("天与の大技 (ヴェスカでない敵) は移していない: " + id);   // 第 4 波: ヴェスカの天与は VescaFx (VescaTables.Fill が確かめる)
            if (e.heavyCycle == EnemyData.HeavyCycleEmber && Array.IndexOf(Names, EmberOmen.Id) >= 0 && (Flags(e) & BossFx.EmberOmen) == 0)
                throw new Exception("〈業火〉の周期で〈業火の予兆〉を持たない敵 (KindAt の予兆の数え方) は移していない: " + id);
            if ((Flags(e) & BossFx.EmberOmen) != 0 && e.heavyCycle != EnemyData.HeavyCycleEmber) throw new Exception("〈業火の予兆〉で大技〈業火〉でない敵は移していない: " + id);
            if (e.heavyPeriod > 0 && !(e.heavyMul > 0f)) throw new Exception("大技の倍率が 0: " + id);
        }

        /// <summary>起動時の見張り (本体の口が既定のまま・移した作りの前提)。</summary>
        public static void Check(int[] items)
        {
            if (GameHooks.DownCancel != DownCancelRule.Instant || GameHooks.DownBreak != DownBreakRule.MainAttackOnly) throw new Exception("ダウンの規則が既定 (Instant・MainAttackOnly) でない");
            if (GameHooks.BossDownDisabled || GameHooks.Depth3HeavyDisabled || GameHooks.AshKingHeavyDisabled || !GameHooks.HeavyChargeNoAttack) throw new Exception("ボスの測定の口が既定でない");
            if (GameHooks.BlazeStack != BlazeStackRule.Shield || GameHooks.BlazeTickEachTurn) throw new Exception("〈烈炎〉の規則が既定でない");
            if (BossDown.DownStaggerNoStun || BossDown.DownTakenMulOverride > 0f) throw new Exception("ダウンの測定の口が既定でない");
            if (MetaProgression.MetaDebuffApplicator.GetHeavyMulBonus() != 0f) throw new Exception("挑戦カードの大技の倍率 +N は移していない");
            if (MetaProgression.MetaDebuffApplicator.GetDownNotchSpacingPct() != 0f) throw new Exception("挑戦カード〈受身〉は移していない");
            if (BossParams.Overrides != null) throw new Exception("ボスの数値の差し替えは移していない");
            if (!ItemSystem.PassiveSkills.CombatContext.ShieldAbsorbsUnmitigable) throw new Exception("軽減無視をシールドが肩代わりしない作りは移していない");
            var ar = RefSuper.Runner;
            if (ar.downGaugeReadyShare != 0.5f || !ar.downGaugeNoAttackHold || !ar.downTimingAware || ar.downAimPolicy != AutoTest.AutoRunner.DownAimPolicy.None || ar.deckLookahead)
                throw new Exception("BOT のダウンの見積もりの口が既定でない (SuperWire の DownShare・ReadyShare・holdGauge の作り)");
            if ((float)typeof(AutoTest.AutoRunner).GetField("DownNextTurnShare", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue() != 0.5f) throw new Exception("DownNextTurnShare が 0.5 でない");
            // 出来事 OnHeavyCanceled はまとめ 3 で配る (BossFx.AddGauge の割った瞬間・SimKernel の〈封じ・揃〉の大技のターン。 聞く品は〈構え崩しの鉄杭〉)
        }

        /// <summary>戦闘ごとの本物の側の見張り (RefHarness)。</summary>
        public static void RefCheck(CombatManager cm, RunState run)
        {
            // [rest-a] 〈審判の炎〉の罪は戦闘ごとの s.aSin (RestATables.RefBegin が run.totalBattles を置く)
            // 博士の時計 (ヴェスカの段の混乱の始まり) は第 4 波で VescaFx.Clock へ移した
        }

        /// <summary>突き合わせの持たせ方 (第 3 波): "boss" = ボスの仕掛けに触れる品 (混乱 +N・次のダウン・ダウン中・大技) から 1〜3 個 /
        /// "boss+" = 臨界を溜める組 + 〈柱折りの発破筒〉〈骨溶かしの黒油〉〈英雄の意志〉を先に持ち、 同じ候補から 1〜3 個 (延長・ダウン中の毒・強めたダウンを通す)。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "boss" && mode != "boss+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "boss+") foreach (int kc in new[] { AxHeat.Stone, AxHeat.Spanner, AxHeat.Whetstone, AxHeat.Tinder, AxHeat.Boots, AxHeat.Pillar, AxPoison.Oil, AxShield.Hero }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            foreach (int c in new[] { AxBleed.Stitch, AxBleed.Press, AxBleed.ClotVial, AxCharge.Catfish, AxCharge.Stake, AxCharge.Leyden, AxCrit.Nick, AxCrit.Heaven, AxCrit.QuickDraw, AxCrit.Mask,
                                      AxPoison.Oil, AxPoison.Stitch, AxPoison.Magazine, AxHeat.Pillar, AxShield.Hero, AxShield.Trump, AxShield.Castle })
                if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

        static string _miasmaKey, _mirrorKey, _scorchKey;
        static string K(Type t, string n) => (string)t.GetField(n, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();

        /// <summary>[Snap] 本物の側のボスの欄 (70 番から・SimKernel.SnapField と同じ並び)。</summary>
        public static int[] Capture(CombatManager cm, ItemSystem.PassiveSkills.CombatContext ctx)
        {
            if (_miasmaKey == null) { _miasmaKey = K(typeof(MiasmaCorrosion), "Key"); _mirrorKey = K(typeof(MirrorTwinsResponse), "Key"); _scorchKey = K(typeof(ScorchedPact), "Key"); }
            var d = cm.Down;
            return new[]
            {
                d.gauge, d.gaugeMax, d.pending, Escalation.HeavyCycleOffset, d.bonusPct, d.extendsUsed,
                (int)ctx.GetAccumulated(_miasmaKey), (int)ctx.GetAccumulated(_mirrorKey), (int)ctx.GetAccumulated(BlazeBrand.StackKey),
                (int)ctx.GetAccumulated(_scorchKey), (int)ctx.GetAccumulated(AshRegrowth.SuppressedUntilTurnKey), BossDown.ActiveNow ? 1 : 0,
            };
        }

        /// <summary>網羅の一覧 (ボスの仕掛けとパッシブごとに: 持っていた戦闘 / GPU で動かした戦闘)。</summary>
        public static readonly string[] FiredNames =
        {
            "〈号令〉", "〈毒の侵蝕〉", "〈鏡映の応答〉", "〈審判の炎〉", "〈業火の予兆〉", "〈灰の再生〉", "〈憤怒の残滓〉", "〈焦土契約〉", "〈烈炎〉",
        };
        public static readonly string[] MechNames =
        {
            "混乱が満ちた", "大ダウンを積んだ", "よろめき", "溜めで無効", "ダウンのターン", "チャージのターン", "大技のターン", "預かった混乱", "強めたダウン", "延ばしたダウン",
            "周期を頭へ", "〈業火〉の烈炎", "品の混乱", "〈灰の再生〉の停止",
        };

        public static string Coverage(int[] heldP, int[] firedP, int fights, int[] mech, out int zero)
        {
            var sb = new System.Text.StringBuilder("ボスの網羅 (パッシブ: 持っていた戦闘 / GPU で状態を動かした戦闘・仕掛け: 起きた戦闘):");
            var zl = new List<string>(); zero = 0;
            for (int b = 0; b < FiredNames.Length; b++)
            {
                if (heldP[b] == 0) continue;
                sb.Append($"\n  {FiredNames[b]}: {heldP[b]} / {firedP[b]}");
                if (firedP[b] == 0) { zero++; zl.Add(FiredNames[b]); }
            }
            if (fights > 0)
                for (int k = 0; k < MechNames.Length; k++)
                {
                    sb.Append($"\n  {MechNames[k]}: {mech[k]} / {fights}");
                    if (mech[k] == 0) { zero++; zl.Add(MechNames[k]); }
                }
            sb.Append($"\nボスの網羅で 0: {zero}" + (zero > 0 ? " (" + string.Join("・", zl) + ")" : ""));
            return sb.ToString();
        }
    }
}
