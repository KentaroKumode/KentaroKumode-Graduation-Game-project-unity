using System;
using CombatSystem;
using GameLoop;

namespace ItemSystem.PassiveSkills.Effects
{
    // ============================================================
    //  援護の軸 (呼称「号令」) 26 品 (SupportCore.cs と対)。
    //  計算式・状態遷移の正本はすべて CombatSystem.SupportCore にあり、
    //  ここは戦闘イベントフック (OnBattleStart / OnTurnStart / OnTurnEnd) の発火と
    //  秘宝欄のリアルタイム表示 (IRelicDisplay) を担う。
    // ============================================================

    internal static class SupFx
    {
        public static readonly PassiveSkillTrigger[] Empty = Array.Empty<PassiveSkillTrigger>();
        public static void Drain(CombatContext ctx) => CombatManager.Instance?.DrainSupportQueue(ctx);
    }

    /// <summary>#1 先陣の狼煙: 戦闘開始時、先制の援護弾 1 発 (基礎 18・防御完全無視) + 【装填】+3。</summary>
    public class SupportBeaconEffect : IPassiveSkillEffect
    {
        public string SkillId => ItemIds.SupportBeacon;
        public PassiveSkillTrigger[] Triggers => Rw.BattleStart;
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            SupportCore.EnqueueArrows(ref ctx.supportState, 1, SupportCore.BeaconBase, SupportCore.BeaconPenPct);
            SupFx.Drain(ctx);
            SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.BeaconAmmo);
            SupFx.Drain(ctx);
        }
    }

    /// <summary>#2 腰だめの矢筒: 各ターン最初の攻撃のカードが当たったとき援護矢 1 発 (【装填】6 以上なら 2 発)。 発火は CombatManager.Turn の撃命中ループ。</summary>
    public class SupportHipQuiverEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportHipQuiver;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.On(!ctx.supportState.hipQuiverUsedTurn);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#3 見張りの短弓: 防御のカードを発動したターン ブロック +3 (配線時)・ターン終了時に援護矢 1 発 (基礎 9・防御 50% 無視)。</summary>
    public class SupportWatchBowEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportWatchBow;
        public PassiveSkillTrigger[] Triggers => Rw.TurnEnd;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.On(ctx.supportState.watchBowArmedTurn);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            if (!ctx.supportState.watchBowArmedTurn) return;
            ctx.supportState.watchBowArmedTurn = false;
            SupportCore.EnqueueArrows(ref ctx.supportState, 1, SupportCore.WatchBowBase, SupportCore.WatchBowPenPct);
            SupFx.Drain(ctx);
        }
    }

    /// <summary>#8 鉄鋲の肩盾: 戦闘開始時 ブロック +6・【装填】+2。敵から攻撃を受けたターン終了時 (ブロック完封を含む) に援護弾 1 発 (基礎 9・防御 50% 無視)。</summary>
    public class SupportRivetPauldronEffect : IPassiveSkillEffect
    {
        private static readonly PassiveSkillTrigger[] _triggers = { PassiveSkillTrigger.OnBattleStart, PassiveSkillTrigger.OnTurnEnd };
        public string SkillId => ItemIds.SupportRivetPauldron;
        public PassiveSkillTrigger[] Triggers => _triggers;
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            if (t == PassiveSkillTrigger.OnBattleStart)
            {
                YachtRoleEffects.AddNextTurn(ctx, YachtRoleEffects.BlockNextKey, SupportCore.PauldronStartBlock);
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.PauldronStartAmmo);
                SupFx.Drain(ctx);
                return;
            }
            if (Rw.Count(ctx, MutualKeys.EnemyAtkPreDefense) > 0)
            {
                SupportCore.EnqueueArrows(ref ctx.supportState, 1, SupportCore.PauldronBase, SupportCore.PauldronPenPct);
                SupFx.Drain(ctx);
            }
        }
    }

    /// <summary>#9 斥候の歩測器: マップを 1 歩進むごとに蓄積 (最大 6・Rw.Steps)。戦闘開始時、蓄積数ぶん援護矢を連射 (基礎 8・防御 50% 無視) し同数の【装填】を得る。</summary>
    public class SupportPedometerEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportPedometer;
        public static int Stored => Math.Min(SupportCore.PedometerMaxSteps, Math.Max(0, Rw.Steps));
        public RelicView View(CombatContext ctx, RelicEnv env) => RelicView.Count(Stored);
        public PassiveSkillTrigger[] Triggers => Rw.BattleStart;
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            int st = Stored;
            if (st <= 0) return;
            SupportCore.EnqueueArrows(ref ctx.supportState, st, SupportCore.PedometerBase, SupportCore.PedometerPenPct);
            SupFx.Drain(ctx);
            SupportCore.EnqueueGainAmmo(ref ctx.supportState, st);
            SupFx.Drain(ctx);
        }
    }

    /// <summary>#10 進軍の角笛: 戦闘開始時【装填】+4。3 着弾換算ごとに基礎威力 +2 (最大 +24、重砲撃は 3 倍)。</summary>
    public class SupportBugleEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportBugle;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Count(SupportCore.BugleFlat(in ctx.supportState));
        public PassiveSkillTrigger[] Triggers => Rw.BattleStart;
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.BugleStartAmmo);
            SupFx.Drain(ctx);
        }
    }

    /// <summary>#11 観測手の単眼鏡: 防御無視率 +50%・4 着弾ごとに戦闘中【援護】与ダメ +8% (最大 +80%)。</summary>
    public class SupportMonocleEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportMonocle;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Pct(SupportCore.CombatPct(in ctx.supportState) / 100f);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#12 防壁の矢狭間: 発射ごとにブロック +2 (重砲は消費装填×2、1 ターン最大 +14)。</summary>
    public class SupportArrowSlitEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportArrowSlit;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Count(ctx.supportState.arrowSlitBlockTurn);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#13 予備の矢束: 戦闘開始時、援護矢 1 発 (基礎 10・防御 50% 無視)。1 ターン合計 25 ダメージ以上で混乱 +2・次T手札 +1。</summary>
    public class SupportSpareSheafEffect : IPassiveSkillEffect
    {
        public string SkillId => ItemIds.SupportSpareSheaf;
        public PassiveSkillTrigger[] Triggers => Rw.BattleStart;
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            SupportCore.EnqueueArrows(ref ctx.supportState, 1, SupportCore.SpareSheafBase, SupportCore.SpareSheafPenPct);
            SupFx.Drain(ctx);
        }
    }

    /// <summary>#14 制圧の煙幕弾: 1 ターン 3 着弾 (または重砲 1 着弾) で敵直接攻撃 −15% / 大技 −25%。</summary>
    public class SupportSmokeBombEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportSmokeBomb;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.On(ctx.supportState.smokeUsedTurn);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#15 斉射のメトロノーム: カード発動ごとに【装填】1 消費し速射矢 2 発 (1 ターン最大 5 回・弾幕完成 2 以上で上限解除)。</summary>
    public class SupportMetronomeEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportMetronome;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Count(ctx.supportState.metronomeUsedTurn);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#17 風切りの矢羽根: 1 ターン 6 着弾以上で以降このターン基礎 +4・敵シールド＆軽減貫通・次T手札 +1。</summary>
    public class SupportFletchingEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportFletching;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.On(ctx.supportState.fletchingActiveTurn);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#18 轟きの鉄球: 攻撃カード命中時に【装填】4 以上あれば全消費して重砲撃 1 発 + ブロック +8 (1 ターン 1 回)。</summary>
    public class SupportIronBallEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportIronBall;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.On(!ctx.supportState.ironBallUsedTurn && ctx.supportState.ammo >= SupportCore.IronBallMinAmmo);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#19 照準の歯車: 重砲撃を撃たずにターン終了したとき【装填】+3・次発重砲最終与ダメ +70% (最大 +140%)。</summary>
    public class SupportAimGearEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportAimGear;
        public PassiveSkillTrigger[] Triggers => Rw.TurnEnd;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Pct(ctx.supportState.aimPct / 100f);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            if (ctx.supportState.heavyFiredTurn) return;
            SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.AimGearAmmo);
            SupFx.Drain(ctx);
            ctx.supportState.aimPct = Math.Min(SupportCore.AimGearPctMax, ctx.supportState.aimPct + SupportCore.AimGearPctAdd);
        }
    }

    /// <summary>#21 連射の銀杯: 1 着弾ごとにこのターン【援護】与ダメ +4% (最大 +240%)・5 発ごと (弾幕完成中 3 発ごと) に【装填】+1。</summary>
    public class SupportChaliceEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportChalice;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Pct(SupportCore.TurnPct(in ctx.supportState) / 100f);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }

    /// <summary>#22 無尽の矢筒: 1 ターンに 16 発以上着弾させたターン終了時、【弾幕完成】+1 (他のターン終了射撃より後に判定)。</summary>
    public class SupportBottomlessQuiverEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportBottomlessQuiver;
        public PassiveSkillTrigger[] Triggers => Rw.TurnEnd;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Count(ctx.supportState.barrageComplete);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            if (ctx.supportState.landedTurn < SupportCore.BottomlessLandingsNeed) return;
            ctx.supportState.barrageComplete++;
            if (SupportCore.BarrageActive(in ctx.supportState) && ctx.supportState.chaliceProgress >= SupportCore.ChaliceBarrageEvery)
                ctx.supportState.chaliceProgress = SupportCore.ChaliceBarrageEvery - 1;
        }
    }

    /// <summary>#25 残響の音叉: 前のターンに【援護】で合計 30 ダメージ以上与えていたとき、ターン開始時に 25% (最大 450) の支援砲火を降らせる。</summary>
    public class SupportTuningForkEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportTuningFork;
        public PassiveSkillTrigger[] Triggers => Rw.TurnStart;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.On(ctx.supportState.turnDamage >= SupportCore.TuningForkDamageNeed);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx)
        {
            int prev = ctx.supportState.prevTurnDamage;
            if (prev < SupportCore.TuningForkDamageNeed) return;
            int dmg = Math.Min(SupportCore.TuningForkMaxDmg, Math.Max(1, prev * SupportCore.TuningForkPct / 100));
            SupportCore.EnqueueFixedAftershock(ref ctx.supportState, dmg);
            SupFx.Drain(ctx);
        }
    }

    /// <summary>#26 総攻撃の軍配: エリート・ボス戦の開始時に【装填】上限充填・着弾 10 発換算ごとに通常攻撃と【援護】の最終与ダメ +12% (最大 +72%)。</summary>
    public class SupportWarFanEffect : IPassiveSkillEffect, IRelicDisplay
    {
        public string SkillId => ItemIds.SupportWarFan;
        public PassiveSkillTrigger[] Triggers => SupFx.Empty;
        public RelicView View(CombatContext ctx, RelicEnv env)
            => RelicView.Pct(SupportCore.MarshalPct(in ctx.supportState) / 100f);
        public void Execute(PassiveSkillTrigger t, CombatContext ctx) { }
    }
}
