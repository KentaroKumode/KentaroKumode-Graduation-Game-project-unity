using System;
using System.Collections.Generic;

namespace ItemSystem.PassiveSkills
{
    /// <summary>
    /// 秘宝の発動を画面に出すための見張り (#320・2026-11-15)。 <b>作り直しの後は「出来事に反応するだけの品」(<see cref="RelicMode.Pulse"/>) だけ</b>を見張る ──
    /// 数を貯める品・状態の間だけ効く品などは、 効果のクラスが見え方を返す (<see cref="IRelicDisplay"/>)。 秘宝の効果 (<see cref="IPassiveSkillEffect.Execute"/>) を動かす前後で、
    /// 戦闘の状態 (<see cref="CombatContext"/> の主要戦闘出力・辞書・リスト長・<see cref="CombatContext.relicNotifySeq"/>・ランの HP / 最大 HP / ゴールド / 物資) を
    /// <b>反射・ボクシング一切なしの直接値比較</b>でハッシュ比較し、 <b>変わった時だけ</b>「その秘宝が発動した」と知らせる (<see cref="OnRelicFired"/>・引数 = 品の id)。
    ///
    /// <para><b>何を発動と数えるか</b>: 効果を動かした (トリガーが来た) だけでは数えない ── 条件を満たさず何もしなかった時・
    /// 毎ターン同じ値を書き直すだけの時は光らせない。 値が変わった (攻撃・出目・シールド・充電・毒・HP・ゴールド・溜まり・次のターンの印…) 時だけ。
    /// ターンごとに値を足し直す効果 (毎ターン攻撃 +N など) は、 足した値が前のターンと同じでも、 その場で 0 → N に書くので毎ターン光る。</para>
    ///
    /// <para><b>軽量化</b>: <see cref="Active"/> (画面が購読していて BOT でない) の時だけ取り、 反射・ボクシング GC はゼロ。
    /// BOT の周回・バッチモードでは取らない (戦闘の結果・乱数には何も効かない)。</para>
    /// </summary>
    public static class RelicFireProbe
    {
        /// <summary>秘宝が発動した (引数 = 品の id・<see cref="PassiveSkillManager.OwnerItemOf"/>)。 画面 (UI.Game2D.Game2DBattleLcd) が購読する。</summary>
        public static event Action<string> OnRelicFired;

        /// <summary>見張るか: 購読があり、 BOT がランを動かしていない。</summary>
        public static bool Active => OnRelicFired != null && !GameLoop.GameHooks.BotDriving;

        private static ulong Mix(ulong h, ulong v) { unchecked { h ^= v + 0x9e3779b97f4a7c15UL + (h << 6) + (h >> 2); return h; } }
        private static ulong MixI(ulong h, int v) => Mix(h, (ulong)(uint)v);
        private static ulong MixF(ulong h, float v) => Mix(h, (ulong)(uint)BitConverter.SingleToInt32Bits(v));
        private static ulong MixB(ulong h, bool v) => Mix(h, v ? 1UL : 0UL);

        private static ulong MixDict(ulong h, Dictionary<string, float> d)
        {
            if (d == null) return Mix(h, 7UL);
            ulong s = (ulong)d.Count;
            foreach (var kv in d)
                unchecked { s += (ulong)(kv.Key != null ? kv.Key.GetHashCode() : 0) * 31UL ^ (ulong)(uint)BitConverter.SingleToInt32Bits(kv.Value); }
            return Mix(h, s);
        }

        private static ulong MixDict(ulong h, Dictionary<string, int> d)
        {
            if (d == null) return Mix(h, 7UL);
            ulong s = (ulong)d.Count;
            foreach (var kv in d)
                unchecked { s += (ulong)(kv.Key != null ? kv.Key.GetHashCode() : 0) * 31UL ^ (ulong)(uint)kv.Value; }
            return Mix(h, s);
        }

        private static ulong MixDict(ulong h, Dictionary<int, int> d)
        {
            if (d == null) return Mix(h, 7UL);
            ulong s = (ulong)d.Count;
            foreach (var kv in d)
                unchecked { s += (ulong)(uint)kv.Key * 31UL ^ (ulong)(uint)kv.Value; }
            return Mix(h, s);
        }

        /// <summary>今の状態の軽量指紋（反射・ボクシング・ヒープ確保ゼロ）。</summary>
        public static ulong Take(CombatContext ctx)
        {
            if (ctx == null) return 0;
            ulong h = 1469598103934665603UL;

            // 明示通知シーケンス
            h = MixI(h, ctx.relicNotifySeq);

            // HP・ダイス・基本ダメージ
            h = MixI(h, ctx.playerCurrentHP);
            h = MixI(h, ctx.playerMaxHP);
            h = MixI(h, ctx.enemyCurrentHP);
            h = MixI(h, ctx.enemyMaxHP);
            h = MixI(h, ctx.playerDiceTotal);
            h = MixI(h, ctx.enemyDiceTotal);
            h = MixI(h, ctx.playerDiceMax);
            h = MixI(h, ctx.enemyDiceMax);
            h = MixI(h, ctx.baseDamage);
            h = MixI(h, ctx.finalDamage);
            h = MixI(h, ctx.pursuitDamage);
            h = MixI(h, ctx.blockSumThisTurn);

            // 会心・撃ごとの修正
            h = MixF(h, ctx.critRatePctAdd);
            h = MixB(h, ctx.isCritical);
            h = MixB(h, ctx.forceCritical);
            h = MixB(h, ctx.critSuppressed);
            h = MixB(h, ctx.forceCritThisHit);
            h = MixI(h, ctx.hitOutgoingPct);
            h = MixI(h, ctx.hitFinalDamagePct);
            h = MixB(h, ctx.hitIgnoreDefense);
            h = MixI(h, ctx.hitArmorPen);
            h = MixF(h, ctx.hitCritRateMulAdd);
            h = MixF(h, ctx.criticalMultiplier);
            h = MixF(h, ctx.nonCritOutgoingMultiplier);

            // 与ダメ・被ダメ・固定ダメ・状態
            h = MixF(h, ctx.outgoingDamageMultiplier);
            h = MixF(h, ctx.attackDicePct);
            h = MixI(h, ctx.mutualAttackBonus);
            h = MixI(h, ctx.mutualEnemyAttackReduction);
            h = MixI(h, ctx.fixedDamageToEnemy);
            h = MixI(h, ctx.fixedDamageToPlayer);
            h = MixI(h, ctx.scratchDamage);
            h = MixB(h, ctx.nullifyPursuitDamage);
            h = MixI(h, ctx.enemyBleedStacks);
            h = MixB(h, ctx.bleedDecayDisabled);
            h = MixF(h, ctx.enemyVulnerabilityMultiplier);
            h = MixB(h, ctx.enemyVulnerabilityArmed);

            // 防御・貫通・回復・シールド・臨界・規則フラグ
            h = MixI(h, ctx.playerDefense);
            h = MixI(h, ctx.playerArmorPen);
            h = MixI(h, ctx.enemyDefense);
            h = MixI(h, ctx.enemyArmorPen);
            h = MixI(h, ctx.enemyArmorPenNegate);
            h = MixI(h, ctx.winMinDamage);
            h = MixF(h, ctx.enemyHealReductionPct);
            h = MixF(h, ctx.fixedDamageMultiplier);
            h = MixF(h, ctx.lifestealPct);
            h = MixF(h, ctx.shieldOnWinPct);
            h = MixI(h, ctx.playerFlatDamageReduction);
            h = MixI(h, ctx.playerDamageNegateCharges);
            h = MixB(h, ctx.halveFirstEnemyAttack);
            h = MixB(h, ctx.healHalved);
            h = MixB(h, ctx.healBlocked);
            h = MixF(h, ctx.receivedDamageBonus);
            h = MixF(h, ctx.enemyDamageTakenMultiplier);
            h = MixB(h, ctx.enemyAttackIgnoresGuard);
            h = MixI(h, ctx.enemyPassivesDisabledTurns);
            h = MixI(h, ctx.enemyDiceTotalBonus);
            h = MixI(h, ctx.enemyDiceTotalTurnBonus);
            h = MixI(h, ctx.enemyDiceTotalPenalty);
            h = MixI(h, ctx.rinkaiMeter);
            h = MixI(h, ctx.rinkaiThreshold);
            h = MixI(h, ctx.finalDamagePct);
            h = MixI(h, ctx.poisonKeepPct);
            h = MixI(h, ctx.bleedDecayDivisorBonus);
            h = MixI(h, ctx.burstStackBonus);
            h = MixI(h, ctx.burstFlatBonus);
            h = MixI(h, ctx.shieldKeepBonusPct);
            h = MixI(h, ctx.oiledShieldKeepBonusPct);
            h = MixI(h, ctx.shieldGainPct);
            h = MixI(h, ctx.shieldNoDecayAt);
            h = MixB(h, ctx.shieldKeepOnBossDown);
            h = MixI(h, ctx.critArmorPen);
            h = MixI(h, ctx.chargeCapBonus);
            h = MixF(h, ctx.enemyAtkCutPct);
            h = MixI(h, ctx.itemBlockBonus);
            h = MixI(h, ctx.firstHitAttackBonus);
            h = MixI(h, ctx.consShield);
            h = MixI(h, ctx.consShieldExpireTurn);
            h = MixI(h, ctx.consDmgMultPct);
            h = MixI(h, ctx.consDmgMultTurnsLeft);
            h = MixI(h, ctx.consDiceRoll);
            h = MixI(h, ctx.vescaShield);
            h = MixI(h, ctx.healAppliedTotal);
            h = MixI(h, ctx.shieldGainedTotal);
            h = MixI(h, ctx.supportState.ammo);
            h = MixI(h, ctx.supportState.battleShotsFired);
            h = MixI(h, ctx.supportState.aimPct);
            h = MixI(h, ctx.supportState.landedBattle);

            // 蓄積・バフ・状態異常辞書（型付き struct enumerator でゼロ GC）
            h = MixDict(h, ctx.accumulatedValues);
            h = MixDict(h, ctx.nextTurnBuffs);
            h = MixDict(h, ctx.currentBuffs);
            h = MixDict(h, ctx.playerStatusStacks);
            h = MixDict(h, ctx.enemyStatusStacks);
            h = MixDict(h, ctx.enemyDiceOverrides);
            h = MixI(h, ctx.pendingDiceOverrides != null ? ctx.pendingDiceOverrides.Count : -1);
            h = MixI(h, ctx.activeModifiers != null ? ctx.activeModifiers.Count : -1);

            var run = GameLoop.GameManager.Instance?.Run;
            if (run != null)
            {
                h = MixI(h, run.playerHP);
                h = MixI(h, run.playerMaxHP);
                h = MixI(h, run.coins);
                h = MixI(h, run.provision);
            }
            return h;
        }

        /// <summary>見張る効果か: 見え方 (<see cref="IRelicDisplay"/>) を持つ効果は、 状態を読んで光るので見張らない (出来事に反応するだけの品だけ・#320 の作り直し)。</summary>
        public static bool Wants(IPassiveSkillEffect e) => RelicLookup.DisplayOf(e) == null;

        /// <summary>明示通知: スキル ID から持ち主の秘宝を解決して UI パルスを発火する。</summary>
        public static void NotifyFired(string skillId)
        {
            if (!Active || string.IsNullOrEmpty(skillId)) return;
            var owner = PassiveSkillManager.Instance?.OwnerItemOf(skillId);
            if (!string.IsNullOrEmpty(owner)) OnRelicFired?.Invoke(owner);
        }

        /// <summary>明示通知: 秘宝のアイテム ID を直接指定して UI パルスを発火する (SupportCore 等のコア駆動秘宝用)。</summary>
        public static void NotifyItem(string itemId)
        {
            if (Active && !string.IsNullOrEmpty(itemId)) OnRelicFired?.Invoke(itemId);
        }

        /// <summary>効果を動かした後: 指紋が変わっていれば、 その効果の持ち主の品を知らせる (持ち主が分からない効果は知らせない)。</summary>
        public static void After(string skillId, ulong before, CombatContext ctx)
        {
            if (Take(ctx) == before) return;
            var owner = PassiveSkillManager.Instance?.OwnerItemOf(skillId);
            if (!string.IsNullOrEmpty(owner)) OnRelicFired?.Invoke(owner);
        }
    }
}
