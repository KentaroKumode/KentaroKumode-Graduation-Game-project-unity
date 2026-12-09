// 振り直しの CPU の側: 方策の前提 (本物の BOT の設定・private const) と、 移していない本体の分岐が素通しかの見張り・本物の側の毎ターンの記録 (Snap 101〜106)。
using System;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills;

namespace GpuSim
{
    public static partial class AxReroll
    {
        static string _rerolledKey;

        /// <summary>表 T[TI.RerollOn] の値 (ビット 1 = 本物の Super の振り直しの方策を通す・--noreroll で 0・ビット 2 = --us)。 前提が崩れていれば止まる。</summary>
        public static int Tables(GameLoop.RunState run)
        {
            RefSuper.Init();
            var ar = RefSuper.Runner; var t = typeof(AutoTest.AutoRunner);
            const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
            if ((int)t.GetField("RerollMaxPerTurn", P).GetRawConstantValue() != MaxPerTurn || (int)t.GetField("RerollChargeReserve", P).GetRawConstantValue() != Reserve)
                throw new Exception("振り直しの方策の定数 (RerollMaxPerTurn・RerollChargeReserve) が GPU と違う");
            if (ar.v3.rerollEv || !ar.v3.superDefense || !ar.downRerollPlan || !ar.downTimingAware || GameLoop.GameHooks.DownCancel != DownCancelRule.Instant)
                throw new Exception("移した振り直しの方策の枝と違う設定 (rerollEv・superDefense・downRerollPlan・downTimingAware・DownCancel = Instant)");
            // [rest-c] 振り直しの費用の上乗せ (〈無力感〉・〈重い賽〉)・賭場の賽・目利きの賽は AxDie (表 I_Die・AxReroll.Cost / Phase)
            if (GameLoop.GameHooks.VescaDiceForce != 0) throw new Exception("ヴェスカの出目の固定 (測定の口) は移していない");
            if (ChargeCore.TunerCut != 0) throw new Exception("〈過負荷チューナー〉の費用の減算 (ChargeCostNow) は移していない");
            _rerolledKey = (string)typeof(CombatManager).GetField("RerolledKey", P).GetRawConstantValue();
            return RefSuper.NoReroll ? 0 : RefSuper.CollectUs ? 3 : 1;   // 1 = 振り直す・2 = --us (Snap 107・108)
        }

        /// <summary>本物の側の毎ターンの記録 (SimKernel.SnapField 101〜108 と同じ並び・107・108 は --us の時だけ本物の値 = Verify はそれ以外で比べない)。</summary>
        public static int[] Capture(CombatContext ctx)
        {
            int Nb(string key) => ctx.nextTurnBuffs.TryGetValue(key, out float v) ? (int)v : 0;
            int Cb(string key) => ctx.currentBuffs.TryGetValue(key, out float v) ? (int)v : 0;
            int supFl = (ctx.supportState.flashPanUsedTurn ? 1 : 0)
                      | (ctx.supportState.twinMortarSelfFiredTurn ? 2 : 0)
                      | (ctx.supportState.mortarPanFollowUsedTurn ? 4 : 0)
                      | (ctx.supportState.heavyFiredTurn ? 8 : 0);
            int snap113 = SupportCore.MarshalPct(in ctx.supportState)
                        | (supFl << 8)
                        | ((ctx.supportState.weaponAtk & 0xFF) << 16)
                        | ((ctx.supportState.weaponDef & 0xFF) << 24);
            return new[] { ctx.rerollsThisTurn, ctx.rerollsThisCombat, Cb(YachtRoleEffects.FreeRerollKey), Nb(YachtRoleEffects.FreeRerollKey),
                           (int)ctx.GetAccumulated(_rerolledKey), snap113,
                           RefSuper.KeyTurn == ctx.currentTurn ? RefSuper.KeyCur : 0, RefSuper.KeyTurn == ctx.currentTurn ? RefSuper.KeyEv : 0 };
        }
    }
}
