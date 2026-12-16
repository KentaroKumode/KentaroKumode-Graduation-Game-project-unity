using System;
using System.Collections.Generic;
using UnityEngine;
using GameLoop;
using CombatSystem;

namespace AutoTest
{
    /// <summary>
    /// AutoRunner: 端子の山札 (ADR-0014) の BOT 方策 ── 挿し方と、 戦闘後の端子の報酬。
    ///
    /// <para><b>挿し方</b>: 場の端子 (常設 + 手札) への挿し方を <see cref="TerminalWiring.Enumerate"/> で全部出し、 それぞれ
    /// <see cref="TerminalCards.Resolve"/> (状態は写しに掛ける) で結果を出して、 <b>旧い配線と同じ Optimal の効用</b>
    /// (<see cref="OptimalUtilityCore"/>: 今ターンの被ダメ + 撃破までの被ダメの見込み / 旧の効用) に通して比べる。
    /// 端子の式は Resolve、 効用の式は OptimalUtilityCore の 1 か所ずつ ── ここは結果を「合計と個数」へ詰め直すのと、
    /// 先のターンに効く分の見積もり (下の定数) だけを持つ。</para>
    ///
    /// <para>旧い配線との違い: 2 ターン先読み (v3.lookahead2) とターンの記録 (turnAudit) は山札では通らない
    /// (旧い 3 種/4 種の端子の列挙が前提)。 山札の 2 ターン先読みは別の口 <see cref="deckLookahead"/> (#105・既定 OFF)。
    /// 配線のミス (wiringMistakeRate) は 2026-11-12 (#134) に「次点の挿し方を選ぶ」形で山札へつなぎ直した (Optimal だけ)。</para>
    /// </summary>
    public partial class AutoRunner
    {
        // =====================================================================
        //  見積もりの定数 (すべて仮・未測定)。 単位は 2 つ:
        //   「与ダメ相当」 … DeckDamageWorth を掛けて効用へ (帳簿なら 1 ダメージで減る先の被ダメ・旧の効用なら wAtk)
        //   「HP 相当」   … そのまま効用へ (帳簿の単位)。 先のターンの HP は DeckFutureHpWorth を掛ける (帳簿の ledgerFutureShare と同じ割引)
        // =====================================================================
        /// <summary>充電の価値の単位: 充電 3.5 (出目の平均) = 旧い配線の充電 1 本。 旧い効用の充電の項 (wChg × 2 × 本数) をそのまま使うため。</summary>
        private const float DeckChargePipsPerDie = 3.5f;
        /// <summary>次の攻撃に乗る攻撃 (〈力溜め〉〈後の先〉の溜め) を、 今の与ダメの 7 割と見る (次に攻撃するまでに戦闘が終わる・倒し過ぎる分)。</summary>
        private const float DeckFutureAttackShare = 0.7f;
        /// <summary>溜める端子の溜まり 1 あたりの価値 = 発動 1 回の価値 ÷ 必要量 × 0.5 (溜め切る前に戦闘が終わることが多い)。
        /// 発動した回の価値は別に数えるので、 発動で溜まりが減る分は負の溜まりとして相殺される (溜めるほど得・発動すれば満額)。</summary>
        private const float DeckGaugeShare = 0.5f;
        /// <summary>「残りターン」の見積もりの上限 (撃破までのターンを 1 ターンの与ダメの見込みで割った値を、 ここで頭打ち)。</summary>
        private const int DeckTurnsCap = 6;
        /// <summary>エスカレーションを 1 ターン遅らせる価値 = 敵の攻撃の 1 割 × 残りターン (1 段の伸びを 1 割と見る・先の HP なので割り引く)。
        /// 〈氷結瓶〉(段階を 1 つ戻す) はその 2 倍と見る。</summary>
        private const float DeckEscStepShare = 0.1f, DeckRetreatTurns = 2f;
        /// <summary>次のターンに効く補助 (与ダメ相当): 条件を無視 (〈無形の構え〉) 3 / 多く引く 1 枚につき 4 (〈先読み〉は SwitchboardDraw 枚) / 手札に残す (〈有効活用〉) 2。</summary>
        private const float DeckPreheatDmg = 3f, DeckDrawDmg = 4f, DeckRetainDmg = 2f;
        /// <summary>〈影写し〉: 基本以外を複製 6 / 基本を複製 1。 〈火葬の剣〉: 基本を抜く 6 (山札が締まる) / 基本以外を抜く −4 (与ダメ相当)。</summary>
        private const float DeckCopyGoodDmg = 6f, DeckCopyBasicDmg = 1f, DeckBurnBasicDmg = 6f, DeckBurnGoodDmg = -4f;
        /// <summary>別枠のダメージ (毒・出血) 1 あたり 0.5 与ダメ相当。 式は見ていない控えめな定数 (値付けの規則 4: 別枠は量を控えめに)。 臨界は HeatCore.Forecast で見る。</summary>
        private const float DeckPoisonDmg = 0.5f, DeckBleedDmg = 0.5f;
        /// <summary>使い捨ての端子を使う費用 (この戦闘ではもう使えない): 攻撃の種類は与ダメ相当 8 (出目 2 個ぶん)・それ以外は HP 相当 3。
        /// 弱い目で火薬樽を切らず、 良い目・危ないターンに回すための足切り。</summary>
        private const float DeckDisposableDmgCost = 8f, DeckDisposableHpCost = 3f;
        /// <summary>[測定の口 terminalFirstAidLeavesRunDeck の時だけ] 使うとランの山札から抜ける端子 (〈応急箱〉) を使う費用の上乗せ (HP 相当・今の HP の単位・2026-11-12・仮・未測定)。
        /// 既定 (2026-11-14〜) では〈応急箱〉もランの山札から抜けないので引かない (費用はほかの使い捨てと同じ <see cref="DeckDisposableHpCost"/> だけ)。
        /// 先の戦闘で使える 1 回の回復の見込み (出目の平均 3.5 × <see cref="TerminalCards.FirstAidMul"/>) の半分 ── 引けない・満タンで余る分を半分と見る。
        /// これを超える回復 (最大 HP で切った後の量) が出るターンにだけ使う。</summary>
        private const float DeckRunLeaveHpCost = 3.5f * TerminalCards.FirstAidMul * 0.5f;
        /// <summary>〈石化の瞳〉: 次のターンの敵の攻撃 × 0.5 を今の HP で見る (2026-11-12)。 次のターンはほぼ確実に来るので先の割引 (帳簿の 0.2) は掛けない。
        /// 半分にするのは、 止めなくてもブロックで一部は受けられるから。 旧: × 0.9 × 先の割引 で、 使い捨ての費用を超えず一度も使われなかった。</summary>
        private const float DeckStunShare = 0.5f;
        /// <summary>端子の「素の点」1 点 = 1 回使うたびの与ダメ相当 3.5 (出目 1 個の平均)。 影写し・火葬の剣・有効活用の値付けに使う (2026-11-12)。
        /// 素の点は 基本 1 / コモン 2 / レア 3 なので、 コモン 1 枚は基本より 1 回あたり 3.5 ほど得、 という見方。</summary>
        private const float DeckCardDmgPerPoint = 3.5f;
        /// <summary>撃破のボーナス (HP 相当・恒久なので割り引かない): 最大 HP +1 = 1.5 / 処刑の刃 +1 = 3 / ゴールド 1 = 0.15 / 報酬の選択肢 +1 = 1.5。</summary>
        private const float DeckKillMaxHpWorth = 1.5f, DeckKillWhetWorth = 3f, DeckKillGoldWorth = 0.15f, DeckKillExtraChoiceWorth = 1.5f;

        /// <summary>未来の与ダメ 1 の価値。 帳簿: 1 ダメージで撃破が早まり減る先の被ダメ (ledgerFutureShare × 敵の攻撃 ÷ 1 ターンの与ダメの見込み)。 旧の効用: wAtk。</summary>
        private float DeckDamageWorth(in OptimalTurnState s)
            => s.ledger ? v3.ledgerFutureShare * Math.Max(0, FutureEnemyAtk(in s)) / Math.Max(1f, s.dFull) : s.wAtk;   // ダウンのターンは明けた後の攻撃で見る

        /// <summary>先のターンの HP 1 の価値。 帳簿: ledgerFutureShare (帳簿が先の被ダメに掛ける割引と同じ)。 旧の効用: wDef。</summary>
        private float DeckFutureHpWorth(in OptimalTurnState s) => s.ledger ? v3.ledgerFutureShare : s.wDef;

        /// <summary>1 ターンの与ダメの見込み (帳簿の dFull・無ければ 素の攻撃力 + 個数 × 3.5)。</summary>
        private static float DeckPerTurnDamage(in OptimalTurnState s, int k)
            => s.dFull > 0f ? s.dFull : Math.Max(1f, s.atkBase + k * 3.5f);

        private static int DeckEstTurns(in OptimalTurnState s, int k)
            => Mathf.Clamp(Mathf.CeilToInt(s.enemyHp / DeckPerTurnDamage(in s, k)), 1, DeckTurnsCap);

        /// <summary>[2026-11-26] この挿し方で品が足す混乱の見込み (撃ごとの品 × 攻撃の撃の数・1 ターン 1 回の品)。 条件は本体の品と同じ物を読む。
        /// 【起爆】・臨界の爆発は 2026-11-27 に混乱を入れなくなった (GAME.md §23-38) ので、 これで本体の品の混乱を全部数える。</summary>
        private static int SupportGaugeEstimate(in SupportCore.State sup, int forecastDmg, int ammoAfter, int hits)
        {
            var si = sup.items;
            if (si == SupportItems.None) return 0;
            int g = 0;
            if ((si & SupportItems.SpareSheaf) != 0 && !sup.spareSheafUsedTurn && sup.sheafDmgProgress + forecastDmg >= SupportCore.SpareSheafDamageNeed)
                g += SupportCore.SpareSheafBossGauge;
            bool ironHeavy = (si & SupportItems.IronBall) != 0 && !sup.ironBallUsedTurn && hits > 0 && ammoAfter >= SupportCore.IronBallMinAmmo;
            bool mortarHeavy = !ironHeavy && (si & SupportItems.TwinMortar) != 0 && !sup.heavyFiredTurn && !sup.twinMortarSelfFiredTurn && hits > 0 && ammoAfter >= SupportCore.TwinMortarSelfMinAmmo;
            bool heavy = ironHeavy || mortarHeavy;
            if (heavy && (si & SupportItems.SiegeCannon) != 0 && ammoAfter >= SupportCore.SiegeHeavyAmmoNeed)
                g += SupportCore.SiegeHeavyBossGauge;
            if ((si & SupportItems.FlashPan) != 0 && !sup.flashPanUsedTurn && hits > 0 && (heavy || (!sup.heavyFiredTurn && ammoAfter >= SupportCore.FlashPanSelfAmmoCost)))
                g += SupportCore.FlashPanBossGauge;
            return g;
        }

        private static int ItemGaugeEstimate(in OptimalTurnState s, TerminalOutcome o, in WiredSums ws, ItemSystem.PassiveSkills.CombatContext ctx)
        {
            var ids = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.ActivePlayerSkillIds;
            if (ids == null || ctx == null || o == null) return 0;
            int hits = o.attackHits.Count, perHit = 0, once = 0;
            int supHits = (o.attackDice > 0 && o.attackAdd > 0) ? hits : 0;
            int supGauge = SupportGaugeEstimate(in ctx.supportState, o.supportForecastDmg, o.supportAmmoAfter, supHits);
            if (hits <= 0) return supGauge;
            for (int lv = 0; lv < ItemSystem.PassiveSkills.Effects.Fervor.Ids.Length; lv++)
                if (Has(ids, ItemSystem.PassiveSkills.Effects.Fervor.Ids[lv])) perHit += ItemSystem.PassiveSkills.Effects.Fervor.NotchPct[lv];
            if (o.blockDice == 0 && ctx.consShield > 0)
                foreach (var id in ItemSystem.PassiveSkills.Effects.ShieldBash.Ids) if (Has(ids, id)) { perHit += ItemSystem.PassiveSkills.Effects.ShieldBash.NotchPct; break; }
            if (ctx.IsOvercharged() && Has(ids, ItemSystem.PassiveSkills.Effects.CatfishSpine.Id)) perHit += ItemSystem.PassiveSkills.Effects.CatfishSpine.Gauge;
            if (ctx.enemyBleedStacks >= ItemSystem.PassiveSkills.Effects.ArmorStitchNeedle.Need && Has(ids, ItemSystem.PassiveSkills.Effects.ArmorStitchNeedle.Id)) perHit += ItemSystem.PassiveSkills.Effects.ArmorStitchNeedle.Gauge;
            if (o.firedNonBasic >= TerminalCards.SwitchboardNeed && Has(ids, GameLoop.ItemIds.DeckSwitchboard)) perHit += ItemSystem.PassiveSkills.Effects.PrimedSwitchboard.Gauge;
            if (hits == 1 && s.focusCount >= CritCore.FocusNeedCount && Has(ids, GameLoop.ItemIds.CritNick)) once += ItemSystem.PassiveSkills.Effects.NickAppraisal.Gauge;
            if (hits == 1 && s.focusCount >= CritCore.FocusNeedCount && Has(ids, GameLoop.ItemIds.CritHeaven)) once += ItemSystem.PassiveSkills.Effects.HeavenEyeGuard.Gauge;
            if (o.attackCardCount == 1 && Has(ids, ItemSystem.PassiveSkills.Effects.GaryoTensei.Id))
            {
                int gp = CombatRules.GaryoPct(ws.atkFaceMax, ws.rolledMax, s.dieMaxFace);
                if (gp >= ItemSystem.PassiveSkills.Effects.GaryoTensei.FinalPct) once += ItemSystem.PassiveSkills.Effects.GaryoTensei.NotchPct;
                else if (gp > 0) once += ItemSystem.PassiveSkills.Effects.GaryoTensei.RollMaxNotchPct;
            }
            if (ctx.enemyBleedStacks >= BleedCore.PressNeed && Has(ids, GameLoop.ItemIds.BleedPress)) once += BleedCore.PressGauge;
            if ((int)ctx.GetAccumulated(ItemSystem.PassiveSkills.CombatContext.ChargeSpentThisTurnKey) + o.chargeSpend >= ItemSystem.PassiveSkills.Effects.LightningStake.Need
                && Has(ids, ItemSystem.PassiveSkills.Effects.LightningStake.Id)) once += ItemSystem.PassiveSkills.Effects.LightningStake.Gauge;
            return perHit * hits + once + supGauge;
        }

        private static bool Has(IReadOnlyList<string> ids, string id) { for (int i = 0; i < ids.Count; i++) if (ids[i] == id) return true; return false; }

        /// <summary>端子の結果を、 効用の入力 (端子ごとの合計と個数 + 追加の効果 + 先の得) へ詰め直す。 盤面は読まない。</summary>
        private WiredSums DeckSums(in OptimalTurnState s, int[] rolls, List<string> board, TerminalOutcome o,
                                   TerminalBattleState before, TerminalBattleState after, in TerminalEnv env, float counterPerFire)
        {
            int k = rolls.Length;
            var ws = WiredSums.None();
            // ---- 今ターンの合計と個数 (本体 CombatManager.Turn の「5. 配線」と同じく、 端子の結果から) ----
            ws.aCount = o.attackDice; ws.bCount = o.blockDice; ws.aHits = o.attackHits.Count; ws.aCards = o.attackCardCount;
            ws.aSum = o.attackAdd; ws.blockRaw = o.blockAdd; ws.chargeRaw = o.chargeAdd;
            for (int i = 0; i < k && i < o.kindOfDie.Length; i++)
            {
                if (o.kindOfDie[i] == DiceTerminal.Block && rolls[i] > ws.maxBlockDie) ws.maxBlockDie = rolls[i];
                if (o.kindOfDie[i] == DiceTerminal.Attack && rolls[i] > ws.atkFaceMax) ws.atkFaceMax = rolls[i];   // 〈鷹匠の革手袋〉(本体は MutualKeys.AttackDiceMax)
                if (o.kindOfDie[i] != DiceTerminal.Attack && o.kindOfDie[i] != DiceTerminal.None) ws.otherDice += rolls[i];   // 竜閃〈無我無心〉
                if (rolls[i] > ws.rolledMax) ws.rolledMax = rolls[i];                                                          // 竜閃〈画竜点睛〉
            }
            // [2026-11-26] 混乱ゲージ: 攻撃に挿した面の数字 + 品の混乱 +N (説明文に出ている・配線の時点で条件が分かる分)
            if (s.downGaugeMax > 0)
            {
                var gctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
                ws.gaugePips = CombatManager.GaugePips(o, CombatManager.NativeDice(gctx, rolls)) + ItemGaugeEstimate(in s, o, in ws, gctx);
            }
            //   武器の配線の後のブロック (2026-11-22): 竜閃〈無我無心〉攻撃の端子 1 枚なら防御の出目 1 個 +3 / 短剣〈連刃〉追撃するターン +4。
            //   shortcut: 本体は品のブロック (遺物 % の後) に足すが、 ここは端子のブロックに足す (遺物・大罪の % がずれる)
            if (s.rung.muga && ws.aCards == 1) ws.blockRaw += CombatSystem.CombatRules.MugaBlock(ws.bCount);
            if (s.rung.chainRatePct > 0 && ws.aHits >= ItemSystem.PassiveSkills.Effects.ChainBlade.NeedTerminals) ws.blockRaw += ItemSystem.PassiveSkills.Effects.ChainBlade.Block;
            //   〈狙い目の刻み〉: 撃ごとの挿した目 (本体の撃の輪と同じ CritCore.HitFaceMax)
            if (s.aim && o.attackHits.Count > 0)
            {
                ws.hitFace = new int[o.attackHits.Count];
                for (int h = 0; h < ws.hitFace.Length; h++) ws.hitFace[h] = CritCore.HitFaceMax(o, rolls, h);
            }
            // 充電: 本体の順 (払う → 満たす → 足す・上限で止まる) で、 実際に増える量を出目の平均で割って「本数」に換える
            int cap = (env.chargeCap > 0 ? env.chargeCap : 9999) + o.chargeCapAdd;      // 〈大導電＋〉は満たす前に上限を足す
            int ch = Math.Max(0, env.charge - o.chargeSpend);
            if (o.chargeFill) ch = Math.Max(ch, cap);
            ch = Math.Min(cap, ch + o.chargeAdd);
            ws.chargeUnits = (ch - env.charge) / DeckChargePipsPerDie;
            // ---- 今ターンの追加の効果 (効用の Core が本体の位置で掛ける) ----
            bool anySmoke = o.supportSmokeTriggered || o.supportPostHitSmokeTriggered;
            float smokeMul = anySmoke ? (100 - SupportCore.SmokeCutPctFor(env.heavyTurn)) / 100f : 1f;
            ws.supportPostHitBlock = o.supportPostHitBlockAdd;
            ws.damageMul = o.damageMul; ws.outPctAdd = o.outgoingPctAdd; ws.critMultAdd = o.critMultAdd; ws.forceCrit = o.forceCrit;
            ws.ignoreDefense = o.ignoreDefense; ws.armorPen = o.armorPen; ws.takenMul = o.takenMul; ws.enemyAtkMul = o.enemyAttackMul * smokeMul;
            //   〈急所突きの針〉: 新しい式 (readOut) は最初の 1 撃だけで見る (ReadOutOneHit)。 旧の式は撃を分けないので、 攻撃するターン全体を会心・防御無視と見る (多段では過大)
            if (s.needleFirst && !s.readOut && o.attackDice > 0) { ws.forceCrit = true; ws.ignoreDefense = true; }
            ws.shield = o.shield - o.shieldSpend; ws.heal = o.heal; ws.selfDamage = o.selfDamage;
            //   〈応急箱＋〉: 最大 HP を超えた分はシールドになる (本体 ApplyTerminalOutcome と同じ・回復する前の空きを超えた分)
            int over = o.overhealToShield > 0 ? Math.Max(0, o.overhealToShield - Math.Max(0, env.maxHp - env.hp)) : 0;
            if (over > 0) ws.shield += over;
            // ---- 端子の解決の外で効く品 (段 3・2026-11-21・_sight)。 量は品の定数を読む (写しを持たない) ----
            var sg = _sight;
            if (sg.veteran && o.shieldSpend > 0)
            {
                int availSh = Math.Max(0, env.shield + over);
                int spentSh = Math.Min(o.shieldSpend, availSh);
                if (spentSh > 0)
                {
                    int vn = (sg.vetTally + spentSh) / ItemSystem.PassiveSkills.Effects.VeteranPatch.Every
                           - sg.vetTally / ItemSystem.PassiveSkills.Effects.VeteranPatch.Every;
                    if (vn > 0)
                    {
                        int vNew = Math.Min(ItemSystem.PassiveSkills.Effects.VeteranPatch.Max, sg.vetStk + vn);
                        int vDelta = vNew - sg.vetStk;
                        if (vDelta > 0) ws.outPctAdd += vDelta * ItemSystem.PassiveSkills.Effects.VeteranPatch.PctPer;
                    }
                }
            }
            float sightFlat = 0f, sightHp = 0f;      // 与ダメ相当 (下で dw を掛ける) / HP 相当
            if (o.disposedNow > 0)
            {
                // 使い捨てを使うたび (OnTerminalDispose・配線の解決の直後 = このターンの固定ダメの枠): 〈焼き入れの挟み〉の防御無視ダメージ (撃の +2 は Resolve の 6c)
                ws.extraDmg += o.disposedNow * sg.tongsDmg;
            }
            // 〈破城斧〉: 最初の 1 撃の時のシールド (持ち越し + このターンの端子の分) が 15 以上なら、 撃ごとにシールド 8 を使い その撃の最終与ダメージ +80%・防御無視。
            //   shortcut: 1 撃の与ダメは 1 ターンの見込み ÷ 撃の数・防御無視の分は見ない。 使ったシールドは、 半分 (毎ターン半減) を先の HP で引く。 このターンの被弾を吸えなくなる分は見ない
            if (sg.siegeAxe && o.attackHits.Count > 0)
            {
                int sh = s.myShield + ws.shield;
                if (sh >= ItemSystem.PassiveSkills.Effects.SiegeAxe.MinShield)
                {
                    int h = Math.Min(o.attackHits.Count, sh / ItemSystem.PassiveSkills.Effects.SiegeAxe.PerHitShield);
                    sightFlat += h * ItemSystem.PassiveSkills.Effects.SiegeAxe.FinalPct / 100f * DeckPerTurnDamage(in s, k) / o.attackHits.Count;
                    sightHp -= 0.5f * h * ItemSystem.PassiveSkills.Effects.SiegeAxe.PerHitShield * DeckFutureHpWorth(in s);
                }
            }
            // 〈無害灯〉: 敵の直接攻撃で失う HP を無効 (1 ターン 1 回・使う臨界と返すダメージは見ない)
            if (sg.lamp) ws.takenMul = 0f;
            // 〈蓋付きの毒指輪〉＆〈劇毒の火薬庫〉の【起爆】(毒の BOT の規則・2026-11-27):
            //   指輪 = 1〜5 ターン目に毒 26 以上で攻撃の撃があれば自動起爆。
            //   火薬庫 = 1 ターンに与えた毒 8 以上＆敵の毒 18 以上で即座に自動起爆。
            bool liveMantle = (sg.poisonItems & PoisonItems.Mantle) != 0;
            bool liveBlowpipe = (sg.poisonItems & PoisonItems.Blowpipe) != 0;
            if (sg.ring || sg.magazine || liveMantle || liveBlowpipe)
            {
                int pRel = ItemSystem.PassiveSkills.AxisRules.Count(GameManager.Instance?.Run, ItemSystem.PassiveSkills.AxisRules.Poison);
                int ringAdd = o.poison > 0 && (sg.poisonItems & PoisonItems.Ring) != 0 && sg.turn <= PoisonCore.RingAssassinTurns ? PoisonCore.RingBonusPoison : 0;
                int addedP = o.poison + ringAdd;
                int pz = env.enemyPoison + addedP;
                int detN = sg.detonates;
                bool downOrStagger = s.enemyDown || s.enemyStagger;
                if (sg.magazine && sg.magGiven + addedP >= PoisonCore.MagazineGiven && pz >= PoisonCore.MagazineMinPoison)
                {
                    int sp = PoisonCore.Spend(pz);
                    ws.extraDmg += PoisonCore.Damage(sp, sg.poisonItems, detN, downOrStagger, sg.enemyMaxHp, 100, sg.turn, pRel);
                    ws.takenMul *= (100 + ItemSystem.PassiveSkills.Effects.PoisonMagazine.TakenBonusPct) / 100f;
                    pz -= sp;
                    detN++;
                }
                if (liveBlowpipe && pz >= PoisonCore.BlowpipeIgnoreAt)
                    ws.ignoreDefense = true;
                if (sg.ring && o.attackHits.Count > 0 && pz >= PoisonCore.RingNeed)
                {
                    int sp = PoisonCore.Spend(pz);
                    ws.extraDmg += PoisonCore.Damage(sp, sg.poisonItems, detN, downOrStagger, sg.enemyMaxHp, 100, sg.turn, pRel);
                    ws.takenMul *= (100 + ItemSystem.PassiveSkills.Effects.HollowPoisonRing.TakenBonusPct) / 100f;
                    pz -= sp;
                }
                if (liveMantle && pz >= PoisonCore.MantleNeed)
                    ws.takenMul *= (100 - PoisonCore.MantleCutPct) / 100f;
            }
            // 〈灼線鞭〉〈焦げ導線〉〈溜め撃ちの誘導コイル〉(2026-11-26 再起動連動強化)
            if ((sg.chargeItems & ChargeItems.Whip) != 0 && o.attackHits.Count > 0 && o.rebooted.Count > 0)
            {
                int rebHits = 0;
                for (int h = 0; h < o.attackHitDice.Count; h++) if (o.attackHitDice[h] == 0) rebHits++;
                if (rebHits > 0) sightFlat += rebHits * (ChargeCore.WhipFinalPct(o.rebooted.Count) / 100f) * DeckPerTurnDamage(in s, k) / o.attackHits.Count;
            }
            if (sg.scorchedWire && o.rebooted.Count > 0)
                ws.extraDmg += o.rebooted.Count * ItemSystem.PassiveSkills.Effects.ScorchedWire.RebootZap;
            if (sg.fourthCoil && o.chargePays.Count > 0)
            {
                int trig = Math.Min(ItemSystem.PassiveSkills.Effects.FourthStrikeCore.MaxPerTurn,
                    (sg.fourthCount + o.chargePays.Count) / ItemSystem.PassiveSkills.Effects.FourthStrikeCore.Every
                    - sg.fourthCount / ItemSystem.PassiveSkills.Effects.FourthStrikeCore.Every);
                if (trig > 0)
                {
                    ws.extraDmg += trig * ItemSystem.PassiveSkills.Effects.FourthStrikeCore.DamageFor(sg.rebootsBattle + o.rebooted.Count);
                    if (o.attackHits.Count > 0)
                    {
                        int rebHits = 0;
                        for (int h = 0; h < o.attackHitDice.Count; h++) if (o.attackHitDice[h] == 0) rebHits++;
                        float perHit = DeckPerTurnDamage(in s, k) / o.attackHits.Count;
                        sightFlat += (rebHits * trig + Math.Min(trig, o.attackHits.Count - rebHits))
                            * (ItemSystem.PassiveSkills.Effects.FourthStrikeCore.NextPct / 100f) * perHit;
                    }
                }
            }
            // 出血の BOT の規則 (2026-11-21): 撃を順に追い、 撃の前の出血 (配線の時点 + それより前の撃の出血) で〈血の楔〉+40%・〈血桜〉(2 撃目から・出血 2 を使う) の撃の最終与ダメを、
            //   撃の後の出血で〈紅の搾り具〉(15 以上・1/3 を使う × 8・1 ターン 1 回) を足す。 〈涸れぬ血晶〉の倍は本体と同じ BleedCore.CrystalGain。
            //   shortcut: 1 撃の与ダメは 1 ターンの見込み ÷ 撃の数・撃が当たるかは見ない・使った出血が先のターンの出血のダメージから減る分は見ない
            int bleedGain = 0;
            if ((sg.bleedItems != BleedItems.None || CardRules.FirstStrikeBleed > 0) && o.attackHits.Count > 0)   // 挑戦カード〈初太刀〉の出血も数える
            {
                bool crystal = (sg.bleedItems & BleedItems.Crystal) != 0, pressed = sg.pressed;
                float perHit = DeckPerTurnDamage(in s, k) / o.attackHits.Count;
                int b = env.enemyBleed;
                for (int h = 0; h < o.attackHits.Count; h++)
                {
                    int pct = 0;
                    if ((sg.bleedItems & BleedItems.Wedge) != 0 && b >= BleedCore.WedgeNeed) pct += BleedCore.WedgePct;
                    if ((sg.bleedItems & BleedItems.Sakura) != 0 && h >= 1 && b >= BleedCore.SakuraNeed) { pct += BleedCore.SakuraPct(b); b -= BleedCore.SakuraSpend; }
                    sightFlat += pct / 100f * perHit;
                    int g = h < o.attackHitBleed.Count ? BleedCore.CrystalGain(o.attackHitBleed[h], b, crystal) : 0;
                    b += g; bleedGain += g;
                    if ((sg.bleedItems & BleedItems.Press) != 0 && !pressed && b >= BleedCore.PressNeed)
                    {
                        int u = BleedCore.PressSpend(b);
                        ws.extraDmg += BleedCore.PressDamage(b, u); b -= u; pressed = true;
                    }
                }
            }

            // ---- 先のターンに効く分の見積もり (上の定数) ----
            float dw = DeckDamageWorth(in s), fw = DeckFutureHpWorth(in s);
            int turns = DeckEstTurns(in s, k);
            float escDelayWorth = DeckEscStepShare * Math.Max(0, s.enemyAtk) * turns * fw;
            float flat = 0f;
            // 次の攻撃に乗る攻撃 (〈力溜め〉が発動した分・〈後の先〉)。 今ターン攻撃して使った分は attackAdd に入っているので、 減った分は負で相殺
            int stored0 = before.storedAttack + before.storedAttackNext, stored1 = after.storedAttack + after.storedAttackNext;
            flat += (stored1 - stored0) * DeckFutureAttackShare * dw;
            // 溜まり (発動前の分)
            foreach (var kv in after.gauge)
            {
                before.gauge.TryGetValue(kv.Key, out int g0);
                int d = kv.Value - g0;
                if (d == 0) continue;
                float perPip = 0f;
                int need = Math.Max(1, TerminalCards.GaugeNeed(kv.Key));      // 溜まりは名前ごと (強化した端子は必要量が違う)
                switch (TerminalCards.BaseOf(kv.Key))
                {
                    case TerminalIds.Capacitor: perPip = TerminalCards.CapacitorAttack / (float)need * DeckFutureAttackShare * dw; break;
                    case TerminalIds.Arrester:  perPip = 0.5f * Math.Max(0, s.enemyAtk) / need * fw; break;
                    case TerminalIds.Foundry:      // 1 ターンに FoundryMaxPerTurn 回しか出目に変わらない (本体と同じ規則・2026-11-21): 残りターンで変えきれない溜まりは数えない
                    {
                        int fCap = need * TerminalCards.FoundryMaxPerTurn * Math.Max(0, turns);
                        d = Math.Min(kv.Value, fCap) - Math.Min(g0, fCap);
                        perPip = k * turns / (float)need * DeckFutureAttackShare * dw; break;
                    }
                    case TerminalIds.Coolant:   perPip = DeckRetreatTurns * escDelayWorth / need; break;
                }
                flat += d * perPip * DeckGaugeShare;
            }
            // 〈打ち直し〉が発動した: この戦闘中の出目 +1 (個数 × 残りターン・攻撃に挿す割合を 7 割と見る)
            flat += (after.foundryBonus - before.foundryBonus) * k * turns * DeckFutureAttackShare * dw;
            // 〈激昂〉が発動した: この戦闘中の永続与ダメ +% (残りターンぶんの将来価値)
            if (after.battleOutgoingPct > before.battleOutgoingPct)
                flat += (after.battleOutgoingPct - before.battleOutgoingPct) * Math.Max(1, turns) * 18f * dw;
            // エスカレーションの段階を戻す (〈氷結瓶〉・溜まり切った〈鎮静香〉)
            flat += o.retreatStage * DeckRetreatTurns * escDelayWorth;
            // 次のターンの補助
            if (after.ignoreCondNext && !before.ignoreCondNext) flat += DeckPreheatDmg * dw;
            flat += Math.Max(0, after.extraDrawNext - before.extraDrawNext) * DeckDrawDmg * dw;
            // 〈千刃〉: 使うたび以後の攻撃 +N (残りターンの半分で使えると見る)
            flat += (after.mainsUses - before.mainsUses) * TerminalCards.MainsPerUse * turns * 0.5f * DeckFutureAttackShare * dw;
            if (o.enemyStunNext) flat += DeckStunShare * Math.Max(0, s.enemyAtk) * (s.ledger ? 1f : s.wDef);
            // 別枠のダメージ
            flat += o.poison * DeckPoisonDmg * dw;
            if (o.attackDice > 0) flat += (o.bleedOnHit + bleedGain) * DeckBleedDmg * dw;      // 〈鉤爪〉 + 出血の品の撃ごとの出血 (5f)
            // 〈柔軟な戦略〉: 基本以外の発動 1 回 = 与ダメ +(10% ÷ 10 回) を、 残りターンのうち〈柔軟な戦略〉を引いたターンだけ (本体 DrawTerminalHand・2026-11-20〜 引いた時だけ効く)
            if (counterPerFire > 0f)
                flat += o.firedNonBasic * counterPerFire * DeckPerTurnDamage(in s, k) * turns * dw;
            // 手札の操作 (対象は ChooseDeckTargets が選んだ端子・選ばなければ左端の候補)。 2026-11-12: この戦闘で山札を引く回数から値付けする。
            //   旧: 定数 (影写し 6 / 火葬の剣 6 × 未来の与ダメの価値) で、 使い捨ての費用 (HP 3) をほぼ超えず、 発動率が 0.1〜0.2% だった。
            //   引く回数 = 残りターン × 手札 ÷ 山札の残り (この戦闘で同じ 1 枚をあと何回引くか・残りターンで頭打ち)。
            var runNow = GameManager.Instance?.Run;
            var dkNow = CombatManager.Instance?.TerminalDeck;
            int deckN = dkNow != null ? Math.Max(1, dkNow.Remaining) : 10;
            float draws = Math.Min(turns, turns * (float)TerminalCards.HandSize / deckN);
            float PerUse(int slot) => slot >= 0 && slot < board.Count
                ? DeckCardDmgPerPoint * Math.Max(0f, TargetWorth(TerminalCards.Get(board[slot]), runNow) - 1f) : 0f;
            // 次のターンにもう 1 回使える。 手札の持ち越し (TerminalCards.HandCarry) では挿さなかった端子は全部残るので、 残す効果に値打ちは無い
            if (o.retainTarget >= 0 && !TerminalCards.HandCarry) flat += (DeckRetainDmg + PerUse(o.retainTarget)) * dw;
            // 〈有効活用〉(持ち越しの規則): 捨て札から戻す 1 枚 (方策と同じ選び方) を、 次のターンにもう 1 回使える分として見る
            if (o.recall)
            {
                var disc = dkNow?.discard;
                int rp = RecallBest(disc, runNow, _recallPrefer);
                if (rp >= 0) flat += (DeckRetainDmg + DeckCardDmgPerPoint * Math.Max(0f, TargetWorth(TerminalCards.Get(disc[rp]), runNow) - 1f)) * dw;
            }
            // 〈影写し〉(2026-11-14): 写しは次のターンの手札に入る ── 次のターンに必ず 1 回使える (戦闘が続けば・残りターン 1 なら 0)。
            //   その後は捨て札からこの戦闘の山札を回るので、 引く回数 (draws) の分も足す。 全体は残りターン − 1 (次のターン以降) で頭打ち。
            //   旧 (捨て札へ入れた時): draws × 1 回あたりの得 (山札を一巡しないと引けなかった)。
            if (o.copyTarget >= 0 && o.copyTarget < board.Count) flat += Math.Min(turns - 1, 1f + draws) * PerUse(o.copyTarget) * dw;
            if (o.burnTarget >= 0 && o.burnTarget < board.Count && runNow?.terminalDeck != null && runNow.terminalDeck.Count > 0)
            {
                // 抜いた分だけ、 山札の平均の端子を引く回数が増える (対象が平均より悪いほど得・良い端子を抜けば損)。
                //   2026-11-14 の作り直しの後も同じ物差し (外すのは必ず起きる・外す端子が無ければ Resolve が不発にする)。 出目 ×2 の攻撃は ws.aSum に入って効用の Core が見る。
                //   使い捨ての費用は攻撃の種類 (DeckDisposableDmgCost × dw・〈火薬樽〉〈貫通弾〉と同じ) になった (旧: 補助で DeckDisposableHpCost × fw)
                float avg = 0f; foreach (var id in runNow.terminalDeck) avg += TargetWorth(TerminalCards.Get(id), runNow);
                avg /= runNow.terminalDeck.Count;
                flat += draws * DeckCardDmgPerPoint * (avg - TargetWorth(TerminalCards.Get(board[o.burnTarget]), runNow)) * dw;
            }
            // 使い捨ての費用
            float hpUnit = s.ledger ? 1f : s.wDef;
            foreach (int slot in o.fired)
            {
                var d = TerminalCards.Get(board[slot]);
                if (d == null || !d.disposable) continue;
                // 使い捨てを失うのはこの戦闘の残りだけ (次の戦闘では山札に戻る)。 攻撃以外の費用は先の HP の価値で見る (2026-11-12・旧: 今の HP で見て高すぎた)
                flat -= d.kind == TerminalKind.Attack ? DeckDisposableDmgCost * dw : DeckDisposableHpCost * fw;
                // [測定の口の時だけ・既定では通らない (2026-11-14〜)] 使うとランの山札から抜ける端子 (〈応急箱〉・2026-11-12): 先の戦闘で使えた 1 回ぶんも失う。 今の HP の単位で引く
                //   (戦闘をまたいで HP は残るので、 先の戦闘の回復も今の HP と同じ重さ)。 小さな傷に切って捨てないための足切り。
                if (TerminalCards.LeavesRunDeck(d) && (runNow?.terminalDeck?.Count ?? 0) > TerminalCards.MinDeckSize)
                    flat -= DeckRunLeaveHpCost * hpUnit;
            }
            // 【ジャスト防御】を狙う配線 (シールドの BOT の規則・2026-11-21): 本体と同じ判定 (CombatManager.JustGuardForecast) で成立するなら、 成立で働く品の得を足す。
            //   shortcut: 先のターンの得は控えめな定数 (〈防人の軍標〉= 残りターンの半分に + シールドの秘宝の数 × 9%・〈受け太刀の籠手〉+8 と〈静止の振り子〉の上乗せは次の攻撃の 7 割・〈英雄の意志〉のダウンは 1 ターンの与ダメの半分)
            if (sg.jgCtx != null && CombatManager.Instance != null && CombatManager.Instance.JustGuardForecast(sg.jgCtx, o, in env, out int jgE, out _))
            {
                float per = DeckPerTurnDamage(in s, k);
                if (sg.jgMirror) ws.extraDmg += jgE * (ItemSystem.PassiveSkills.Effects.MirrorBuckler.JustPct - ItemSystem.PassiveSkills.Effects.MirrorBuckler.Pct) / 100;
                if (sg.jgBlade) ws.extraDmg += jgE * ItemSystem.PassiveSkills.Effects.KnightsTrump.ReturnPct / 100;
                if (sg.jgStandard) sightFlat += ItemSystem.PassiveSkills.Effects.BorderGuardStandard.PctPerGuard(sg.jgCtx) / 100f * per * Math.Max(0, turns - 1) * 0.5f + DeckDrawDmg;
                if (sg.jgCatch) sightFlat += ItemSystem.PassiveSkills.Effects.CatchBracer.Atk * DeckFutureAttackShare;
                if (sg.jgSilent && o.attackDice == 0)
                    sightFlat += (ItemSystem.PassiveSkills.Effects.SilentStance.JustPct - ItemSystem.PassiveSkills.Effects.SilentStance.Pct) / 100f * per * DeckFutureAttackShare;
                if (sg.jgHero && env.heavyTurn) sightFlat += 0.5f * per;
            }
            // 臨界の BOT の規則 (2026-11-21): 本体と同じ HeatCore.Forecast (端子の臨界 → 5g の品の臨界 → 攻撃に挿した出目の合計の半分 HeatCore.EndGain・全部 配線のとき = 攻撃の前・2026-11-25〜) で、
            //   この配線で起きる爆発のダメージ (敵の防御の後) を軽減不可の分に足す。 溜まりの増減は 臨界 1 = 爆発の基礎 ÷ 閾値 × DeckGaugeShare (爆発で 0 に戻る分は負で相殺)。
            //   配線の時に爆発する (= 攻撃の前に【過熱】) か既に【過熱】なら、 〈二度目の打金〉の撃ごとの攻撃 +6・〈烈刃〉の撃の最終与ダメ % を足す。
            //   shortcut: 1 撃の与ダメは 1 ターンの見込み ÷ 撃の数・ボスの目盛りのひびと〈余熱の炉壁〉のブロックは見ない
            if (sg.heat.threshold > 0 || o.heat > 0 || o.heatGains.Count > 0)
            {
                var hf = HeatCore.Forecast(sg.heat, o);
                ws.extraDmg += hf.landed;
                int th = Math.Max(1, sg.heat.threshold > 0 ? sg.heat.threshold : HeatCore.StartThreshold(sg.heat.items));
                flat += (hf.meterAfter - sg.heat.meter) * (HeatCore.BurstBase / (float)th) * DeckGaugeShare * dw;
                bool hot = sg.overheated || hf.burstsWired > 0;
                if (o.attackHits.Count > 0)
                {
                    int red = HeatCore.RedHeatAtk(hf.meterAfter, hot);
                    if (red > 0) sightFlat += red * o.attackHits.Count;
                    if (sg.secondStrike && (hot || sg.burstLastTurn)) sightFlat += ItemSystem.PassiveSkills.Effects.SecondStrike.Atk * o.attackHits.Count;
                    if (sg.fierceBlade && hot)
                        sightFlat += ItemSystem.PassiveSkills.Effects.FierceBlade.PctForBursts(sg.heat.burstsTotal + hf.burstsWired) / 100f
                                   * DeckPerTurnDamage(in s, k);
                }
            }
            // 援護の BOT の規則 (2026-12-09): 配線時発射 + 攻撃命中発射の見込みダメージは ws.supportDmg 経由で OptimalUtilityCore 側で〈徒労〉・ダウン・ヴェスカ防御を織り込む。
            //   ターン終了発射 (見張りの短弓)、 照準の歯車のT末装填(巨砲+2・無尽再点火を含む)&未発射チャージ、 装填の増減 (重砲系・純矢消費系・火皿単体・腰矢筒6) を武器3能力連動で sightFlat に評価する。
            if (env.support.items != SupportItems.None || o.supportForecastDmg > 0 || o.supportAmmoAfter != o.supportAmmoBefore)
            {
                var sup = env.support;
                if (sup.weaponAtk <= 0 && sup.turn <= 0) sup.weaponAtk = SupportCore.DefaultWeaponAtk;
                if (s.rung.muga && o.attackCardCount >= 2) sup.weaponAtk = 0;
                var si = sup.items;
                if ((si & SupportItems.WatchBow) != 0 && !sup.watchBowArmedTurn && o.blockTerminals > 0)
                {
                    int wbRaw = SupportCore.CalcShotDamage(in sup, SupportCore.ArrowBase(in sup, SupportCore.WatchBowOffset), SupportShotKind.Arrow, 0, 0);
                    int wbLand = SupportCore.VsDefense(wbRaw, sup.enemyDefense, si, SupportCore.WatchBowPenPct, sup.weaponPen);
                    sightFlat += (float)wbLand;
                }
                int aHits = (o.attackDice > 0 && o.attackAdd > 0) ? o.attackHits.Count : 0;
                bool ironFires = (si & SupportItems.IronBall) != 0 && !sup.ironBallUsedTurn && aHits > 0 && o.supportAmmoAfter >= SupportCore.IronBallMinAmmo;
                bool mortarSelfFires = !ironFires && (si & SupportItems.TwinMortar) != 0 && !sup.heavyFiredTurn && !sup.twinMortarSelfFiredTurn && aHits > 0 && o.supportAmmoAfter >= SupportCore.TwinMortarSelfMinAmmo;
                bool heavyFires = ironFires || mortarSelfFires;
                int hitSpend = 0;
                if (ironFires)
                    hitSpend = o.supportAmmoAfter;
                else if (mortarSelfFires)
                    hitSpend = ((si & SupportItems.SiegeCannon) != 0 && o.supportAmmoAfter >= SupportCore.SiegeHeavyAmmoNeed) ? SupportCore.SiegeHeavyAmmoNeed : SupportCore.TwinMortarSelfMinAmmo;
                else if ((si & SupportItems.FlashPan) != 0 && !sup.heavyFiredTurn && !sup.flashPanUsedTurn && aHits > 0 && o.supportAmmoAfter >= SupportCore.FlashPanSelfAmmoCost)
                    hitSpend = SupportCore.FlashPanSelfAmmoCost;
                int endAmmo = o.supportAmmoAfter - hitSpend > 0 ? o.supportAmmoAfter - hitSpend : 0;
                if ((si & SupportItems.AimGear) != 0 && !heavyFires && !sup.heavyFiredTurn)
                {
                    int capA = SupportCore.AmmoCap(si);
                    int rawGain = SupportCore.AimGearAmmo + ((si & SupportItems.SiegeCannon) != 0 ? SupportCore.SiegeAmmoBonusAdd : 0);
                    int gainA = endAmmo + rawGain > capA ? capA - endAmmo : rawGain;
                    if (gainA > 0) endAmmo += gainA;
                    if ((si & SupportItems.BottomlessQuiver) != 0 && endAmmo >= SupportCore.BottomlessAmmoCost)
                    {
                        endAmmo -= SupportCore.BottomlessAmmoCost;
                        int bqRaw = SupportCore.CalcShotDamage(in sup, SupportCore.ArrowBase(in sup, SupportCore.BottomlessOffset), SupportShotKind.Arrow, 0, 0);
                        int bqLand = SupportCore.VsDefense(bqRaw, sup.enemyDefense, si, SupportCore.BottomlessPenPct, sup.weaponPen);
                        sightFlat += (float)(bqLand * SupportCore.BottomlessShots);
                    }
                    if ((si & SupportItems.IronBall) != 0 && sup.aimPct < SupportCore.AimGearPctMax && !s.enemyDown && endAmmo >= SupportCore.IronBallMinAmmo)
                    {
                        float aimVal = 0.25f * (float)SupportCore.IronBallHeavyBase(in sup, endAmmo);
                        sightFlat += aimVal;
                    }
                    else if ((si & SupportItems.TwinMortar) != 0 && sup.aimPct < SupportCore.AimGearPctMax && !s.enemyDown && endAmmo >= SupportCore.TwinMortarSelfMinAmmo)
                    {
                        int mCons = ((si & SupportItems.SiegeCannon) != 0 && endAmmo >= SupportCore.SiegeHeavyAmmoNeed) ? SupportCore.SiegeHeavyAmmoNeed : SupportCore.TwinMortarSelfMinAmmo;
                        float aimVal = 0.25f * (float)SupportCore.TwinMortarHeavyBase(in sup, mCons);
                        sightFlat += aimVal;
                    }
                }
                int ammoDelta = endAmmo - o.supportAmmoBefore;
                if ((si & (SupportItems.IronBall | SupportItems.TwinMortar)) != 0)
                {
                    if (ammoDelta != 0)
                    {
                        float perAmmo = (si & SupportItems.SiegeCannon) != 0 ? 6.5f
                            : ((si & (SupportItems.IronBall | SupportItems.TwinMortar)) == (SupportItems.IronBall | SupportItems.TwinMortar) ? 5.5f
                            : ((si & SupportItems.FlashPan) != 0 ? 5.0f : 4.5f));
                        float dVal = (float)ammoDelta * perAmmo;
                        sightFlat += dVal;
                    }
                }
                else if ((si & (SupportItems.Metronome | SupportItems.BottomlessQuiver)) != 0)
                {
                    if (ammoDelta != 0)
                    {
                        float dVal = (float)ammoDelta * ((si & SupportItems.TwinMirror) != 0 ? 3.25f : 2.5f);
                        sightFlat += dVal;
                    }
                }
                else if ((si & SupportItems.FlashPan) != 0)
                {
                    if (ammoDelta != 0)
                    {
                        float dVal = (float)ammoDelta * 2.0f;
                        sightFlat += dVal;
                    }
                }
                else if ((si & SupportItems.HipQuiver) != 0)
                {
                    int b6 = o.supportAmmoBefore < SupportCore.HipQuiverExtraAmmoAt ? o.supportAmmoBefore : SupportCore.HipQuiverExtraAmmoAt;
                    int a6 = endAmmo < SupportCore.HipQuiverExtraAmmoAt ? endAmmo : SupportCore.HipQuiverExtraAmmoAt;
                    if (a6 != b6)
                    {
                        float d6 = (float)(a6 - b6) * 1.5f;
                        sightFlat += d6;
                    }
                    int over0 = o.supportAmmoBefore > SupportCore.HipQuiverExtraAmmoAt ? o.supportAmmoBefore - SupportCore.HipQuiverExtraAmmoAt : 0;
                    int over1 = endAmmo > SupportCore.HipQuiverExtraAmmoAt ? endAmmo - SupportCore.HipQuiverExtraAmmoAt : 0;
                    if (over1 != over0)
                    {
                        float dOv = (float)(over1 - over0) * 0.5f;
                        sightFlat += dOv;
                    }
                }
                else if (ammoDelta != 0)
                {
                    float dVal = (float)ammoDelta * 0.75f;
                    sightFlat += dVal;
                }
                if ((si & SupportItems.BottomlessQuiver) != 0)
                {
                    bool readyBefore = o.supportAmmoBefore >= SupportCore.BottomlessAmmoCost;
                    bool readyAfter = endAmmo >= SupportCore.BottomlessAmmoCost;
                    if (readyAfter && !readyBefore) sightFlat += 3f;
                }
                ws.supportDmg = o.supportForecastDmg;
                ws.supportHoldAim = (si & (SupportItems.IronBall | SupportItems.TwinMortar)) != 0
                    && (si & SupportItems.AimGear) != 0
                    && !sup.heavyFiredTurn && sup.aimPct == 0 && !s.enemyDown;
            }
            ws.specFlat = flat + sightFlat * dw + sightHp;

            // ---- 撃破のボーナス (今ターン撃破した時だけ Core が足す) ----
            float kill = 0f;
            //   量は端子の結果が持つ (〈残響〉の 2 回目も入る・本体の FinishTerminalTurn と同じ値)
            kill += o.killMaxHp * DeckKillMaxHpWorth + o.killWhet * DeckKillWhetWorth + o.killGold * DeckKillGoldWorth + o.killChoices * DeckKillExtraChoiceWorth
                  + o.killRefundHp;      // 〈諸刃の剣＋〉: 戻る HP (HP の単位)
            ws.killBonus = kill * hpUnit;
            return ws;
        }

        /// <summary>山札の挿し方を選ぶ (読むだけ・山札の状態は写しに掛ける)。 戻り値 = 出目ごとの挿し先 (場の添字・−1 = 挿さない)。
        /// <paramref name="bestU"/> = 選んだ挿し方の効用 (リロールの値付けが読む)。 山札で戦っていなければ null。
        /// <paramref name="lookahead"/> = 実際の配線の判断の時だけ true (#105 の先読みを掛けてよい)。 振り直しの値付けは false (重いので掛けない)。</summary>
        private int[] ChooseDeckWiring(int[] rolls, MutualTurnTelegraph tele, out float bestU, out int[] targets, bool lookahead = false, bool mayMistake = false)
        {
            bestU = float.NegativeInfinity; targets = null;
            var cm = CombatManager.Instance;
            var deck = cm?.TerminalDeck;
            int k = rolls?.Length ?? 0;
            if (deck == null || k == 0) return null;
            var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
            var board = deck.board;

            // 素朴版: 本体の既定 (素朴な点) と同じ。 旧い配線の素朴版 (出目降順の本数分割) に当たる「深く考えない」打ち方。
            if (CombatWiringSkill == WiringSkill.Naive)   // [アブレーション 2026-11-17] combatNaive も素朴版の配線
            {
                bestU = 0f;
                return TerminalWiring.Auto(board, rolls, cm.TerminalEnvNow(ctx, tele.enemyAttackValue), deck.state);
            }

            var ev = PrepareDeckEval(rolls, tele);
            // 止まった端子 (ヴェスカ〈停滞する時間〉) へ挿す手は列挙しない (Resolve が外すので結果は「挿さない」と同じ)
            var cands = TerminalWiring.Enumerate(board, k, deck.state);
            int n = cands.Count;
            var us = new float[n];
            var outs = new OptimalTurnOutcome[n];
            var tgts = new int[n][];
            var touts = new TerminalOutcome[n];
            var afters = new TerminalBattleState[n];
            // 速度 (2026-11-21・判断は変えない): 同じ目の出目どうしを入れ替えただけの挿し方は、 端子ごとに入る目が同じなので解決も効用も同じ
            //   (Resolve は端子ごとに挿した目を数える・出目の添字は見ない)。 先に出た方の結果を写す (配列は全部埋める = 後ろの選び方・計装はそのまま)。
            //   速度 (2026-11-22・判断は変えない): 必ず外れる組 (<see cref="SureMiss"/>) を「挿さない」に直した挿し方どうしも、 解決は同じ。 直してから同じ鍵で写す
            var miss = SignatureOk(rolls) ? SureMiss(board, rolls, deck.state) : null;
            var seen = SameDiceSignatures(rolls) || miss != null ? new Dictionary<long, int>() : null;
            var canon = miss != null ? new int[k] : null;
            var isCanon = lookahead && mayMistake && UltraWirePolicy.IsLoaded ? new bool[n] : null;
            for (int i = 0; i < n; i++)
            {
                if (seen != null)
                {
                    long sig = WiringSignature(rolls, miss != null ? Canonical(cands[i], miss, canon) : cands[i]);
                    if (seen.TryGetValue(sig, out int j))
                    { us[i] = us[j]; outs[i] = outs[j]; touts[i] = touts[j]; tgts[i] = tgts[j]; afters[i] = afters[j]; continue; }
                    seen[sig] = i;
                }
                if (isCanon != null) isCanon[i] = true;
                us[i] = EvalDeckWiring(ev, rolls, cands[i], out outs[i], out touts[i], out tgts[i], out afters[i]);
            }
            var st = ev.st;
            // [#141] ダウンの狙い (口 downAimPolicy・既定 None では通らない): 待つ手にダウンの価値と待つ得を足す
            bool aimAdded = false, aimPreBroke = false;
            if (downAimPolicy == DownAimPolicy.Aim) aimAdded = ApplyDownAim(in ev, tele, k, us, outs, out aimPreBroke);

            int best = -1; float bu = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
                if (best < 0 || us[i] > bu) { best = i; bu = us[i]; }
            if (best < 0) return null;

            // [#105] 山札の 2 ターン先読み (deckLookahead・既定 OFF): 今の効用の上位 K 本だけに、 次のターンの最良効用の期待値を足して選び直す
            var la = lookahead ? BuildDeckLookahead(in ev, rolls, tele) : null;
            if (la != null && n > 1)
            {
                var order = new int[n];
                for (int i = 0; i < n; i++) order[i] = i;
                System.Array.Sort(order, (a, b) => { int c = us[b].CompareTo(us[a]); return c != 0 ? c : a.CompareTo(b); });   // 同点は列挙の順 (貪欲と同じ)
                int kk = Math.Min(n, Math.Max(1, deckLookaheadTopK));
                int laBest = -1; float laV = float.NegativeInfinity;
                for (int r = 0; r < kk; r++)
                {
                    int i = order[r];
                    float v = us[i] + DeckNextValue(in ev, la, rolls, touts[i], afters[i], in outs[i]);
                    if (laBest < 0 || v > laV) { laBest = i; laV = v; }
                }
                DeckLookaheadDecisions++;
                if (laBest != best && us[laBest] < us[best]) DeckLookaheadChanged++;   // 同点の入れ替えは数えない (上書き率 ≠ 強さ)
                // [#105 診断] 「挿し方に読みの深さがあるか」を数える。 貪欲の手 (best) と先読みの手 (laBest) の、 今の損と先の得。
                {
                    bool boss = BossIds.IsBoss(cm.CurrentEnemy.id);
                    var dg = boss ? _laDiagBoss : _laDiagOther;
                    dg.decisions++;
                    dg.cands += n;
                    // 貪欲の 1 位と 2 位 (効用が違う最初の手) の差 = 今のターンだけで手がどれだけ決まっているか
                    float second = float.NaN;
                    for (int r = 1; r < n; r++) if (us[order[r]] < us[order[0]] - 1e-4f) { second = us[order[r]]; break; }
                    if (float.IsNaN(second)) dg.allTied++;
                    else { float gap = us[order[0]] - second; if (gap >= 500f) dg.forced++; else dg.gapSum += gap; }
                    int tiedTop = 0;
                    for (int r = 0; r < n; r++) if (us[order[r]] >= us[order[0]] - 1e-4f) tiedTop++;
                    dg.tiedTopSum += tiedTop;
                    if (laBest != best && us[laBest] < us[best] - 1e-4f)
                    {
                        float nowLoss = us[best] - us[laBest];
                        float futGain = DeckNextValue(in ev, la, rolls, touts[laBest], afters[laBest], in outs[laBest])
                                      - DeckNextValue(in ev, la, rolls, touts[best], afters[best], in outs[best]);   // memo に載っているので軽い
                        if (nowLoss >= 500f || futGain >= 500f) dg.changedBig++;
                        else { dg.changed++; dg.nowLossSum += nowLoss; dg.futGainSum += futGain; }
                    }
                }
                if (!deckLookaheadProbe) best = laBest;   // 診断だけの時は手を変えない (基準のランと全件一致のまま数える)
            }
            if (lookahead && mayMistake && n > 1 && UltraWirePolicy.IsLoaded && IsUltraMacroActive)
            {
                best = ChooseDeckWiringUltra(in ev, rolls, cm.CurrentEnemy?.id, cm.CurrentCombatTurn,
                    us, outs, touts, isCanon, n, best);
            }

            bestU = us[best];
            // [計装] 旧い配線と同じ値を残す (防ぎ切りの規則の数え・主攻撃の見積もりの照合)
            var fbo = outs[best];
            _lastBestU = bestU;
            _lastFreeBlock = fbo.freeBlock && !fbo.killsNow; _lastKillsNow = fbo.killsNow; _lastExpTaken = fbo.taken;
            _lastPredOld = fbo.dmgOld; _lastPredNew = fbo.dmgNew; _lastPredA = fbo.aCount; _lastPredUsed = fbo.dmgUsed;
            _lastPredRaw = fbo.rawNew; _lastPredCritP = st.critP; _lastPredCritMul = st.critMulEff; _lastPredOutMul = st.outMul;
            int bestPre = best;   // [計装 #106] ミスの前の手
            // [#134] Optimal の配線のミス (wiringMistakeRate): 次点の挿し方を選ぶ。 計装 (上の _last*) は旧と同じく意図した最良の手のまま。
            //   Super・素朴版・Exact はここを通らない (判定の乱数も引かない)。
            if (mayMistake && wiringMistakeRate > 0f && EffectiveWiringSkill == WiringSkill.Optimal && n > 1
                && RollWiringMistake(rolls, tele))
            {
                int alt = PickMistakeIndex(us, outs, best, cm.PlayerHP);
                if (alt >= 0) { WiringMistakes++; best = alt; }
            }
            // [計装 2026-11-13] 選んだ手が攻撃の端子に 1 つも挿さないか / 攻撃の端子に挿せる手が候補にあったか (判断は変えない)
            _lastChosenA = outs[best].aCount;
            _lastAttackCandExists = false;
            for (int i = 0; i < n && !_lastAttackCandExists; i++) if (outs[i].aCount > 0) _lastAttackCandExists = true;
            targets = tgts[best];
            if (mayMistake && aimAdded)   // [#141 計装] 実際の配線の判断だけ
            {
                DownAimDecisions++; _downAimGainSum += _downAimLastGain;
                bool chosenBreaks = DownForecast(in st, st.enemyHp, outs[best].mainDmg, Math.Min(outs[best].effDmg, st.enemyHp)).nextDown;
                if (aimPreBroke && !chosenBreaks) DownAimHeld++;
            }
            if (mayMistake) NoteDeckPolicyDiag(in ev, k, board, deck, cands, us, touts, best, bestPre);   // [計装 #106] 実際の配線の判断だけ
            if (mayMistake) NoteDownBreakDiag(in ev, tele, k, outs, best);                                // [診断 2026-11-14] 目盛りの割り時 (方策に関係なく数える)
            if (mayMistake) NoteInstantDownDiag(in ev, tele, k, outs, us, best);                          // [診断 2026-11-26] Instant の大ダウンの取り逃し
            return cands[best];
        }

        private readonly int[] _ultraWireTopCands = new int[UltraWirePolicy.MaxWireCands];

        private int ChooseDeckWiringUltra(in DeckEval ev, int[] rolls, string enemyId, int turn,
            float[] us, OptimalTurnOutcome[] outs, TerminalOutcome[] touts, bool[] isCanon, int n, int best)
        {
            if (!UltraWirePolicy.ShouldActivate(ev.run, enemyId)) return best;
            int kCap = UltraWirePolicy.ActiveMaxCands(UltraWirePolicy.Scope);
            int nc = UltraWirePolicy.SelectTopK(us, isCanon, n, best, _ultraWireTopCands, kCap, touts);
            if (nc < 2) return best;

            bool isBoss = BossIds.IsBoss(enemyId);
            bool isVesca = enemyId.StartsWith(BossIds.Layer7Prefix, StringComparison.Ordinal);
            ref readonly var st = ref ev.st;
            UltraWirePolicy.BuildState(in ev.env, ev.deck, ev.run.Depth, rolls,
                st.critP, st.eDefNow, st.myPen, isBoss, isVesca, turn,
                st.enemyDown, st.downGauge, st.downGaugeMax, st.downToHeavy, st.downHeavyAtk, st.dFull,
                UltraWirePolicy.StateBuffer);

            var owned = UltraWirePolicy.CombatOwnedIds(ev.run);
            float u0 = us[_ultraWireTopCands[0]];
            var candIds = new List<int>(nc);
            var cands = new List<float[]>(nc);
            for (int ci = 0; ci < nc; ci++)
            {
                int idx = _ultraWireTopCands[ci];
                var cf = UltraWirePolicy.CandBuffer(ci);
                UltraWirePolicy.BuildCand(in ev.env, ev.deck.board, touts[idx],
                    st.downGauge, st.downGaugeMax, outs[idx].gaugePips, us[idx], u0, ci, out int cid, cf);
                candIds.Add(cid);
                cands.Add(cf);
            }
            // 戦闘の致死回避ガード (SuperV2/OptimalV2): 生存可能な手が存在する時に即死手へ揺らがない
            uint blockedMask = 0u;
            if (UltraSkillSampler.IsActive && UltraSkillSampler.TempWire > 0f && ev.env.hp > 0)
            {
                bool anySurvives = false;
                for (int ci = 0; ci < nc; ci++)
                {
                    ref readonly var o = ref outs[_ultraWireTopCands[ci]];
                    if (o.killsNow || o.taken < ev.env.hp) { anySurvives = true; break; }
                }
                if (anySurvives)
                {
                    for (int ci = 0; ci < nc && ci < 32; ci++)
                    {
                        ref readonly var o = ref outs[_ultraWireTopCands[ci]];
                        if (!o.killsNow && o.taken >= ev.env.hp)
                            blockedMask |= (1u << ci);
                    }
                }
            }
            int pick = UltraWirePolicy.Choose(owned, candIds, cands, nc, blockedMask);
            return _ultraWireTopCands[pick];
        }

        /// <summary>出目に同じ目があって、 挿し方の鍵 (<see cref="WiringSignature"/>) で畳めるか (3 個まで・目と場の添字が鍵に収まる時だけ)。</summary>
        /// <summary><see cref="WiringSignature"/> で鍵を作れる出目か (2〜3 個・0〜1023)。</summary>
        private static bool SignatureOk(int[] rolls)
        {
            if (rolls == null || rolls.Length < 2 || rolls.Length > 3) return false;
            foreach (int r in rolls) if (r < 0 || r >= 1024) return false;
            return true;
        }

        /// <summary>速度 (2026-11-22・判断は変えない): 出目 i を場の s に挿すと<b>必ず外れる</b>か (<c>[i, s]</c>)。 外れる組が無いか、 下の前提が立たなければ null。
        /// 前提 = 場に〈号令の剣〉が無い (Resolve の 2. 条件の前に出目が変わらない)・他の出目を見る条件 (〈共鳴〉SameElsewhere・対 PairSame) が無い・条件無視でない。
        /// その時 Resolve の 2. 条件は出目ごとに <see cref="TerminalCards.CondOk"/> だけで外すので、 外れる組を「挿さない」に直した挿し方とは 2. の後の挿し方が同じ
        /// (0. の挿せる数は列挙が守る)。 3. より後は直した後の挿し方しか読まないので、 結果も同じ。</summary>
        private static bool[,] SureMiss(List<string> board, int[] rolls, TerminalBattleState state)
        {
            if (board == null || state == null || state.ignoreCond) return null;
            int m = board.Count, k = rolls.Length;
            for (int s = 0; s < m; s++)
            {
                var d = TerminalCards.Get(board[s]);
                if (d == null) continue;
                if (d.baseId == TerminalIds.Grinder || d.cond == TerminalCond.SameElsewhere || d.cond == TerminalCond.PairSame) return null;
            }
            bool[,] res = null;
            for (int s = 0; s < m; s++)
            {
                var d = TerminalCards.Get(board[s]);
                if (d == null || d.cond == TerminalCond.None) continue;
                for (int i = 0; i < k; i++)
                    if (!TerminalCards.CondOk(d.cond, rolls[i])) (res ??= new bool[k, m])[i, s] = true;
            }
            return res;
        }

        /// <summary><paramref name="slots"/> の必ず外れる組を −1 に直した写し (<paramref name="buf"/> に書いて返す)。</summary>
        private static int[] Canonical(int[] slots, bool[,] miss, int[] buf)
        {
            for (int i = 0; i < slots.Length; i++) buf[i] = slots[i] >= 0 && miss[i, slots[i]] ? -1 : slots[i];
            return buf;
        }

        private static bool SameDiceSignatures(int[] rolls)
        {
            int k = rolls.Length;
            if (k < 2 || k > 3) return false;
            foreach (int r in rolls) if (r < 0 || r >= 1024) return false;
            for (int i = 0; i < k; i++) for (int j = i + 1; j < k; j++) if (rolls[i] == rolls[j]) return true;
            return false;
        }

        /// <summary>挿し方の鍵: (出目, 挿す場) の組の多重集合 (並べ替えて詰める)。 同じ鍵の挿し方は端子ごとに入る目が同じ。 場の添字は 1022 まで。</summary>
        private static long WiringSignature(int[] rolls, int[] slots)
        {
            int k = rolls.Length;
            long a = rolls[0] * 1024L + (slots[0] + 1), b = rolls[1] * 1024L + (slots[1] + 1), c = k > 2 ? rolls[2] * 1024L + (slots[2] + 1) : 0;
            if (a > b) { var t = a; a = b; b = t; }
            if (b > c) { var t = b; b = c; c = t; }
            if (a > b) { var t = a; a = b; b = t; }
            return (a << 40) | (b << 20) | c;
        }

        /// <summary>[計装 #106] 場の端子ごとに、 選んだ手で発動したか・しなかった理由 (<see cref="TerminalPolicyDiag"/> の [10〜22])。
        /// 読むだけ ── 列挙と効用は <see cref="ChooseDeckWiring"/> が出した配列をそのまま読む (解き直さない・乱数を引かない)。</summary>
        private void NoteDeckPolicyDiag(in DeckEval ev, int k, List<string> board, TerminalDeckState deck, List<int[]> cands, float[] us,
                                        TerminalOutcome[] touts, int best, int bestPre)
        {
            float dw = DeckDamageWorth(in ev.st), fw = DeckFutureHpWorth(in ev.st);
            int turns = DeckEstTurns(in ev.st, k);
            float draws = Math.Min(turns, turns * (float)TerminalCards.HandSize / Math.Max(1, deck.Remaining));
            int n = us.Length;
            for (int s = 0; s < board.Count; s++)
            {
                if (deck.state.IsStopped(s)) continue;
                string id = board[s];
                var r = TerminalPolicyDiag.Row(id);
                r[TerminalPolicyDiag.HandTurns]++;
                r[TerminalPolicyDiag.DwSum] += dw; r[TerminalPolicyDiag.FwSum] += fw; r[TerminalPolicyDiag.DrawsSum] += draws;
                if (touts[best].fired.Contains(s))
                {
                    r[TerminalPolicyDiag.ChosenFire]++;
                    if (bestPre != best && !touts[bestPre].fired.Contains(s)) r[TerminalPolicyDiag.MistakeFire]++;
                    continue;
                }
                if (Array.IndexOf(cands[best], s) >= 0) { r[TerminalPolicyDiag.PlugNoFire]++; continue; }
                bool needTarget = TerminalCards.PicksTarget(id);
                float bestWith = float.NegativeInfinity; bool any = false, firesNoTarget = false;
                for (int i = 0; i < n; i++)
                {
                    var o = touts[i];
                    if (!o.fired.Contains(s)) continue;
                    if (needTarget)
                    {
                        string bid = TerminalCards.BaseOf(id);
                        int t = bid == TerminalIds.Copier ? o.copyTarget : bid == TerminalIds.BurnOut ? o.burnTarget : o.retainTarget;
                        if (t < 0) { firesNoTarget = true; continue; }
                    }
                    if (!any || us[i] > bestWith) { bestWith = us[i]; any = true; }
                }
                if (!any)
                {
                    r[TerminalPolicyDiag.NoFeasible]++;
                    if (firesNoTarget) r[TerminalPolicyDiag.FiresNoTarget]++;
                    continue;
                }
                r[TerminalPolicyDiag.NotChosen]++;
                float gap = us[best] - bestWith;
                if (gap <= 1e-4f) r[TerminalPolicyDiag.Tied]++;
                else if (gap >= 500f) r[TerminalPolicyDiag.Forced]++;
                else r[TerminalPolicyDiag.GapSum] += gap;
            }
        }

        /// <summary>山札の挿し方の効用の入力 (盤面を 1 回だけ読んだもの)。 <see cref="ChooseDeckWiring"/> が使う。</summary>
        private struct DeckEval
        {
            public OptimalTurnState st;
            public TerminalEnv env;
            public List<string> board;
            public TerminalDeckState deck;
            public RunState run;
            /// <summary>〈柔軟な戦略〉: 基本以外の発動 1 回が先のターンの与ダメ% に足す見込み (<see cref="CounterPerFire"/>)。 0 = 山札に無い。</summary>
            public float counterPerFire;
        }

        /// <summary>〈柔軟な戦略〉: 基本以外の発動 1 回あたり、 先の 1 ターンの与ダメ% に足す見込み = (% ÷ 回数) × 引く見込み。
        /// 〈柔軟な戦略〉は引いたターンだけ効く (本体 DrawTerminalHand・2026-11-20〜)。
        /// shortcut: 引く見込みは 手札 ÷ 山札の枚数 (1 枚あたり・上限 1) の粗い近似。 見積もりの精度が要るなら山・捨て札の残りから数える。</summary>
        private static float CounterPerFire(RunState run)
        {
            var deck = run?.terminalDeck;
            if (deck == null || deck.Count == 0) return 0f;
            float share = Math.Min(1f, TerminalCards.HandSize / (float)deck.Count), v = 0f;
            if (deck.Contains(TerminalIds.Counter)) v += TerminalCards.CounterPct / TerminalCards.CounterEvery * share;
            if (deck.Contains(TerminalIds.Upgraded(TerminalIds.Counter))) v += TerminalCards.CounterPct / TerminalCards.CounterEveryUp * share;
            return v;
        }

        /// <summary>端子の解決の外 (出来事・撃のパッシブ) で効き、 <see cref="TerminalCards.Resolve"/> の結果に出ない品 (段 3・2026-11-21)。
        /// <see cref="PrepareDeckEval"/> が盤面を読むたびに組み直し、 <see cref="DeckSums"/> が挿し方ごとに読む (所持の検索を挿し方ごとにしないため)。</summary>
        private struct ItemSight
        {
            /// <summary>〈焼き入れの挟み〉: 使い捨て 1 枚あたりの防御無視ダメージ (持っていなければ 0)。</summary>
            public int tongsDmg;
            /// <summary>〈破城斧〉: シールド 15 以上のターン、 撃ごとにシールド 8 を使い その撃の最終与ダメージ +80%・防御無視。</summary>
            public bool siegeAxe, veteran;
            public int vetStk, vetTally;
            /// <summary>〈無害灯〉: 臨界 15 以上なら、 敵の直接攻撃で失う HP を無効にする (1 ターン 1 回・HarmlessLamp.Ready)。</summary>
            public bool lamp;
            /// <summary>臨界の盤面の写し (Kw.HeatState・HeatCore.Forecast に渡す) / 【過熱】/ 前のターンに爆発した / 〈二度目の打金〉〈烈刃〉を持つ。</summary>
            public HeatCore.State heat;
            public bool overheated, burstLastTurn, secondStrike, fierceBlade;
            /// <summary>〈蓋付きの毒指輪〉〈劇毒の火薬庫〉: このターンまだ起爆していない (持っていなければ false)。 / 毒の品の旗・この戦闘で起爆した回数。</summary>
            public bool ring, magazine;
            public int magGiven;
            public PoisonItems poisonItems;
            public ChargeItems chargeItems;
            public bool scorchedWire, fourthCoil;
            public int rebootsBattle, fourthCount;
            public int detonates, enemyMaxHp, turn;
            /// <summary>出血の品の旗 (撃ごとの出血は Resolve の 5f が書く・〈血桜〉〈血の楔〉〈紅の搾り具〉〈涸れぬ血晶〉はここで見積もる) / 〈紅の搾り具〉をこのターンもう使った。</summary>
            public BleedItems bleedItems;
            public bool pressed;
            /// <summary>【ジャスト防御】で働く品 (〈鏡返しの小盾〉〈重装兵の隠し刃〉〈防人の軍標〉〈受け太刀の籠手〉〈静止の振り子〉〈英雄の意志〉は強敵の時だけ)。
            /// どれかを持っている時だけ <see cref="jgCtx"/> を入れる (挿し方ごとの見込みはこれが null なら飛ばす)。</summary>
            public bool jgMirror, jgBlade, jgStandard, jgCatch, jgSilent, jgHero;
            public ItemSystem.PassiveSkills.CombatContext jgCtx;
            public ItemSystem.PassiveSkills.CombatContext critCtx;
            public RunState critRun;

            public static ItemSight Of(RunState run, ItemSystem.PassiveSkills.CombatContext ctx)
            {
                var v = new ItemSight();
                if (run == null || ctx == null) return v;
                if (run.OwnsPassive(ItemIds.DeckTongs)) v.tongsDmg = ItemSystem.PassiveSkills.Effects.TemperTongs.Damage;
                v.siegeAxe = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.SiegeAxe.Id);
                v.veteran = run.OwnsPassive("敗残兵の部隊章");
                if (v.veteran)
                {
                    v.vetStk = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.VeteranPatch.StkKey);
                    v.vetTally = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.VeteranPatch.TallyKey);
                }
                v.lamp = ItemSystem.PassiveSkills.Effects.HarmlessLamp.Ready(ctx);
                v.heat = ItemSystem.PassiveSkills.Keywords.Kw.HeatState(ctx);
                v.overheated = ItemSystem.PassiveSkills.Keywords.Kw.Overheated(ctx);
                v.burstLastTurn = ctx.currentTurn > 1 && (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.BurstTurnKey) == ctx.currentTurn - 1;
                v.secondStrike = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.SecondStrike.Id); v.fierceBlade = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.FierceBlade.Id);
                v.poisonItems = PoisonCore.ItemsOf(run);
                v.chargeItems = ChargeCore.ItemsOf(run);
                v.scorchedWire = run.OwnsPassive("焦げ導線");
                v.fourthCoil = run.OwnsPassive("溜め撃ちの誘導コイル");
                v.rebootsBattle = (int)ctx.GetAccumulated(ChargeCore.RebootsBattleKey);
                v.fourthCount = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.FourthStrikeCore.CountKey);
                v.detonates = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.Psn.DetonateCountKey);
                v.enemyMaxHp = ctx.enemyMaxHP;      // 起爆の最大 HP の項 (本体と同じ ctx.enemyMaxHP)
                v.turn = ctx.currentTurn;
                v.bleedItems = BleedCore.ItemsOf(run);
                v.pressed = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.CrimsonPress.TurnKey) == ctx.currentTurn;
                v.ring = (v.poisonItems & PoisonItems.Ring) != 0 && ctx.currentTurn <= PoisonCore.RingAssassinTurns && (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.HollowPoisonRing.TurnKey) != ctx.currentTurn;
                v.magazine = (v.poisonItems & PoisonItems.Magazine) != 0 && (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.PoisonMagazine.TurnKey) != ctx.currentTurn;
                v.magGiven = ItemSystem.PassiveSkills.Effects.Psn.TurnN(ctx, ItemSystem.PassiveSkills.Effects.PoisonMagazine.GivenKey);
                v.jgMirror = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.MirrorBuckler.Id); v.jgBlade = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.KnightsTrump.Id);
                v.jgStandard = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.BorderGuardStandard.Id); v.jgCatch = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.CatchBracer.Id);
                v.jgSilent = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.SilentStance.Id); v.jgHero = run.OwnsPassive(ItemSystem.PassiveSkills.Effects.HeroWill.Id) && ItemSystem.PassiveSkills.Effects.Rw.StrongFoe();
                if (v.jgMirror || v.jgBlade || v.jgStandard || v.jgCatch || v.jgSilent || v.jgHero) v.jgCtx = ctx;
                if (CritCore.CritRelicCount(run) > 0) { v.critCtx = ctx; v.critRun = run; }
                return v;
            }
        }
        private ItemSight _sight;

        /// <summary>今の盤面から <see cref="DeckEval"/> を組む (読むだけ)。 山札で戦っていない時は呼ばないこと。</summary>
        private DeckEval PrepareDeckEval(int[] rolls, MutualTurnTelegraph tele)
        {
            var cm = CombatManager.Instance;
            var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
            var run = GameManager.Instance?.Run;
            var ev = new DeckEval
            {
                deck = cm.TerminalDeck, board = cm.TerminalDeck.board, run = run,
                env = cm.TerminalEnvNow(ctx, tele.enemyAttackValue),
                st = BuildOptimalTurnState(rolls, tele),
                counterPerFire = CounterPerFire(run),
            };
            _sight = ItemSight.Of(run, ctx);         // 端子の解決の外で効く品 (DeckSums が読む・2026-11-21)
            _recallPrefer = RecallPreferFor(tele);   // [#141] 〈有効活用〉の当て (方策 Planned の時だけ・それ以外は null = 今までの選び方)
            // 会心の効果 (〈致命の一撃〉〈一閃〉〈弱点看破〉) を旧の式でも見積もれるよう、 会心率と倍率は常に読む (readOut の切り替えは変えない)
            if (ctx != null && !ev.st.readOut && !ev.st.traceBoth) FillReadOut(ref ev.st, cm, ctx, run, tele.playerAttackPenalty);
            return ev;
        }

        /// <summary>挿し方 1 つの効用 (山札の状態は写しに掛ける・読むだけ)。 <paramref name="o"/> = 端子の結果・<paramref name="tgts"/> = 方策が選んだ対象 (null あり)。</summary>
        private float EvalDeckWiring(in DeckEval ev, int[] rolls, int[] cand, out OptimalTurnOutcome outc, out TerminalOutcome o, out int[] tgts)
            => EvalDeckWiring(in ev, rolls, cand, out outc, out o, out tgts, out _);

        /// <summary>同上。 <paramref name="after"/> = この挿し方で解いた後の端子の状態の写し (先読み #105 が次のターンを組むのに使う)。</summary>
        private float EvalDeckWiring(in DeckEval ev, int[] rolls, int[] cand, out OptimalTurnOutcome outc, out TerminalOutcome o, out int[] tgts,
                                     out TerminalBattleState after)
        {
            using (BotTiming.Enter(BotTiming.Cat.EvalResolve))
            {
                after = ev.deck.state.Clone();
                o = TerminalCards.Resolve(ev.board, cand, rolls, ev.env, after, reboot: BotReboot, overclock: true);
                // 〈影写し〉〈火葬の剣〉〈有効活用〉が発動する挿し方なら、 対象を方策で選び直して解き直す (対象は今ターンの攻防を変えない)
                tgts = ChooseDeckTargets(ev.board, o, ev.run, _recallPrefer);
                if (tgts != null)
                {
                    after = ev.deck.state.Clone();
                    o = TerminalCards.Resolve(ev.board, cand, rolls, ev.env, after, tgts, reboot: BotReboot, overclock: true);
                }
            }
            WiredSums ws; using (BotTiming.Enter(BotTiming.Cat.EvalSums)) ws = DeckSums(in ev.st, rolls, ev.board, o, ev.deck.state, after, in ev.env, ev.counterPerFire);
            using (BotTiming.Enter(BotTiming.Cat.EvalUtil)) return OptimalUtilityCore(in ev.st, rolls.Length, in ws, out outc);
        }

        /// <summary>対象を取る端子の対象の方策 (読むだけ)。 影写し = 山札に増やして一番得な端子 (素の点の最大) / 火葬の剣 = 一番要らない端子 (最小) /
        /// 有効活用 = 次のターンに一番使いたい端子 (最大)。 点は報酬の素の点 (<see cref="RewardBaseScore"/>)・基本の端子は 1。 対象を取る端子が発動しなければ null。</summary>
        private static int[] ChooseDeckTargets(List<string> board, TerminalOutcome o, RunState run, TerminalKind? recallPrefer = null)
        {
            int[] res = null;
            // 〈有効活用〉(手札の持ち越しの規則): 捨て札から次のターンに一番使いたい 1 枚 (素の点の最大・同点は後に捨てた方) を選ぶ (値は捨て札の添字)
            //   [#141] 方策 Planned の時は、 次のターンの当ての種類 (recallPrefer) の中で点の最大 (無ければ全体で)
            if (o.recall)
            {
                var disc = CombatManager.Instance?.TerminalDeck?.discard;
                int pick = RecallBest(disc, run, recallPrefer);
                if (pick >= 0)
                    for (int p = 0; p < board.Count; p++)
                        if (TerminalCards.BaseOf(board[p]) == TerminalIds.Retainer && o.fired.Contains(p))
                        {
                            if (res == null) { res = new int[board.Count]; for (int q = 0; q < res.Length; q++) res[q] = -1; }
                            res[p] = pick;
                        }
            }
            for (int p = 0; p < board.Count; p++)
            {
                if (!TerminalCards.PicksTarget(board[p]) || !o.fired.Contains(p)) continue;
                var cand = TerminalCards.TargetCandidates(board, o, p);
                if (cand.Count == 0) continue;
                bool wantLow = TerminalCards.BaseOf(board[p]) == TerminalIds.BurnOut;
                int pick = -1; float bestSc = 0f;
                foreach (int s in cand)
                {
                    float sc = TargetWorth(TerminalCards.Get(board[s]), run);
                    if (pick < 0 || (wantLow ? sc < bestSc : sc > bestSc)) { pick = s; bestSc = sc; }
                }
                if (res == null) { res = new int[board.Count]; for (int q = 0; q < res.Length; q++) res[q] = -1; }
                res[p] = pick;
            }
            return res;
        }

        /// <summary>[〈有効活用〉] 捨て札で素の点が最大の 1 枚の添字 (同点は後に捨てた方・空なら −1)。 先読みでも同じ選び方 (次のターンの効用での選び直しはしない・仮)。</summary>
        private static int RecallBest(List<string> disc, RunState run, TerminalKind? prefer = null)
        {
            if (disc == null) return -1;
            if (prefer.HasValue)
            {
                // [#141] 次のターンの当て (方策 Planned): 選び方は DownKeepRules.RecallIndex (当ての種類の中で点の最大・無ければ全体で)
                var kinds = new List<TerminalKind>(disc.Count); var worths = new List<float>(disc.Count);
                foreach (var id in disc) { var d = TerminalCards.Get(id); kinds.Add(d?.kind ?? TerminalKind.Support); worths.Add(TargetWorth(d, run)); }
                return DownKeepRules.RecallIndex(kinds, worths, prefer);
            }
            int pick = -1; float best = 0f;
            for (int i = 0; i < disc.Count; i++)
            {
                float sc = TargetWorth(TerminalCards.Get(disc[i]), run);
                if (pick < 0 || sc >= best) { pick = i; best = sc; }
            }
            return pick;
        }

        /// <summary>[#141] 〈有効活用〉の当ての種類 (この 1 回の判断のあいだ持つ)。 null = 今までの選び方 (方策 Planned 以外は必ず null)。</summary>
        private TerminalKind? _recallPrefer;

        /// <summary>[#141] 〈有効活用〉の当て (方策 Planned の時だけ): 次のターンがダウン (前に割った分が残っている・予告の downPending) なら攻撃、
        /// 次のターンが大技 (予告の turnsToHeavy = 1) なら防御、 どちらでもなければ null (点の最大)。
        /// このターンの挿し方で目盛りを割って次がダウンになる場合は見ない (挿し方ごとに当てが変わり、 対象の選び直しが挿し方の評価と絡むため・仮)。</summary>
        private TerminalKind? RecallPreferFor(MutualTurnTelegraph tele)
        {
            if (EffectiveHandKeepPolicy != HandKeepPolicy.Planned || !TerminalCards.HandCarry) return null;
            if (tele.downPending > 0 && tele.downNextKind != (int)DownKind.Resisted) return TerminalKind.Attack;   // 溜めで無効になるダウンは来ない (2026-11-26)
            if (!tele.enemyDown && tele.turnsToHeavy == 1) return TerminalKind.Block;
            return null;
        }

        // =====================================================================
        //  手札の規則 Pick (2026-11-13): 次のターンも手札に残す端子の方策
        // =====================================================================
        /// <summary>残す印の BOT の方策。 Auto = 既定 (どの技量でも None・2026-11-13 の 2 回目の測定から)。 Greedy / Lookahead / Planned は腕で明示した時だけ。
        /// Planned (#141・2026-11-14) = 次のターンに使う当てがある端子だけ残す (<see cref="DownKeepRules.PlanKeep"/>)。 〈有効活用〉の選び方も同じ当てで選ぶ。</summary>
        public enum HandKeepPolicy { Auto = -1, None = 0, Greedy = 1, Lookahead = 2, Planned = 3 }

        /// <summary>[測定 2026-11-13] 残す印の方策 (手札の規則 Pick の時だけ効く)。 None = 何も残さない (Off と同じ結果になるはず)。</summary>
        public HandKeepPolicy handKeepPolicy = HandKeepPolicy.Auto;

        /// <summary>実効の方策 (Auto を技量で解いた値)。</summary>
        /// <para><b>既定は None (2026-11-13)</b>: Super・難易度 0・各 3000 ラン・同じ種 (0e7e68c) で、 Pick・None 745 勝 (24.8%) に対し
        /// Greedy 479 勝 (16.0%・ダウンだけの腕に対して +179/−449・z −10.77)・Lookahead 581 勝 (19.4%・z −6.69)。 Optimal も Greedy で 222 → 151 (z −4.82)。
        /// 残した端子を次のターンに使ったのは Greedy 29.6%・Lookahead 33.0% (1 ターン平均 1.60 / 1.37 枚)。
        /// 人には「残さない」手が常にあるので規則は損にならない (None はダウンだけの腕と 95.3% 一致)。 BOT の残し方が出来るまで、 基準の BOT は残さない。</para>
        public HandKeepPolicy EffectiveHandKeepPolicy
            => handKeepPolicy != HandKeepPolicy.Auto ? handKeepPolicy : HandKeepPolicy.None;

        /// <summary>
        /// 次のターンも手札に残す印を決める (読むだけ・手札の規則 Pick の時だけ・それ以外は null)。 残せるのは挿さなかった手札の端子だけ
        /// (本体と同じ <see cref="TerminalDeckState.KeepFromMarks"/> で直る)。
        /// <list type="bullet">
        /// <item><b>Greedy</b> (先読みなし・公開情報だけ): (1) 素の点 (<see cref="TargetWorth"/>) が、 山と捨て札 (これから引ける端子) の平均より高い端子を残す。
        /// (2) 次のターンが大技 (予告の turnsToHeavy = 1) なら、 防御の種類の端子も残す。</item>
        /// <item><b>Lookahead</b>: 残す組の候補 = 残さない・1 枚ずつ・Greedy の組 を、 次のターンの最良効用の期待値 (<see cref="DeckNextValue"/>・共通乱数) で比べる。
        /// 先読みが掛からない戦闘 (ボス戦だけの設定でボス戦でない) は Greedy。</item>
        /// </list>
        /// </summary>
        private bool[] ChooseHandKeep(int[] rolls, MutualTurnTelegraph tele, int[] slots)
        {
            if (TerminalCards.CarryMode != HandCarryMode.Pick) return null;
            var pol = EffectiveHandKeepPolicy;
            if (pol == HandKeepPolicy.None) return null;
            var cm = CombatManager.Instance; var deck = cm?.TerminalDeck;
            if (deck == null || rolls == null || rolls.Length == 0) return null;
            var run = GameManager.Instance?.Run;
            var ev = PrepareDeckEval(rolls, tele);
            EvalDeckWiring(in ev, rolls, slots, out var outc, out var o, out _, out var after);
            var board = ev.board; int perm = deck.permanent.Count;
            // 残せる端子 (挿していない・止まっていない手札)
            var cand = new List<int>();
            for (int s = perm; s < board.Count; s++)
                if (!o.fired.Contains(s) && !deck.state.IsStopped(s)) cand.Add(s);
            if (pol == HandKeepPolicy.Planned) return ChooseHandKeepPlanned(rolls, tele, in ev, o, in outc, cand);
            if (cand.Count == 0) return null;
            // Greedy の組
            float avg = 0f; int n = 0;
            foreach (var id in deck.draw) { avg += TargetWorth(TerminalCards.Get(id), run); n++; }
            foreach (var id in deck.discard) { avg += TargetWorth(TerminalCards.Get(id), run); n++; }
            avg = n > 0 ? avg / n : 1f;
            bool heavyNext = tele.turnsToHeavy == 1;
            var greedy = new List<int>();
            foreach (int s in cand)
            {
                var d = TerminalCards.Get(board[s]);
                if (d == null) continue;
                if (TargetWorth(d, run) > avg || (heavyNext && d.kind == TerminalKind.Block)) greedy.Add(s);
            }
            List<int> pick = greedy;
            DeckLookahead la = pol == HandKeepPolicy.Lookahead ? BuildDeckLookahead(in ev, rolls, tele) : null;
            if (la != null && outc.effDmg < ev.st.enemyHp)
            {
                // 候補: 残さない / 1 枚ずつ / Greedy の組 (重なりは 1 回だけ)。 値 = 次のターンの最良効用の期待値
                var opts = new List<List<int>> { new List<int>() };
                foreach (int s in cand) opts.Add(new List<int> { s });
                if (greedy.Count > 1) opts.Add(greedy);
                float bestV = float.NegativeInfinity;
                foreach (var op in opts)
                {
                    var names = new List<string>(); foreach (int s in op) names.Add(board[s]);
                    float v = DeckNextValue(in ev, la, rolls, o, after, in outc, names);
                    if (v > bestV + 1e-4f) { bestV = v; pick = op; }
                }
            }
            if (pick.Count == 0) return null;
            var marks = new bool[board.Count];
            foreach (int s in pick) marks[s] = true;
            return marks;
        }

        // ---- [#141] 残す印 Planned: 次のターンに使う当てがある端子だけ残す ----
        /// <summary>[#141] 前のターンに Planned で残した端子 (名前・理由) と、 そのターン番号・敵 (次のターンの使われ方を数えるのと、 使わなかった端子を残し直さないため)。</summary>
        private readonly List<KeyValuePair<string, DownKeepRules.KeepReason>> _keepPrev = new List<KeyValuePair<string, DownKeepRules.KeepReason>>();
        private int _keepPrevTurn = -99;
        private EnemyData _keepPrevEnemy;
        /// <summary>[#141 計装] Planned で残した端子の数 / そのうち次のターンに挿した数 (添字 = <see cref="DownKeepRules.KeepReason"/>)。 ランをまたいで累計。</summary>
        public readonly long[] KeepPlanKept = new long[4], KeepPlanUsed = new long[4];

        /// <summary>[#141] 残す印 Planned (<see cref="DownKeepRules.PlanKeep"/>)。 <paramref name="o"/> / <paramref name="outc"/> = 選んだ挿し方の結果、
        /// <paramref name="cand"/> = 残せる端子 (挿していない・止まっていない手札)。 読むだけ・乱数を引かない。</summary>
        private bool[] ChooseHandKeepPlanned(int[] rolls, MutualTurnTelegraph tele, in DeckEval ev, TerminalOutcome o, in OptimalTurnOutcome outc, List<int> cand)
        {
            var board = ev.board; var deck = ev.deck; int perm = deck.permanent.Count; var run = ev.run; var st = ev.st;
            var cm = CombatManager.Instance; var enemy = cm?.CurrentEnemy;
            // 1. 前のターンに残した端子を、 このターンに挿したか (計装)。 挿さなかった物は残し直さない
            var unusedPrev = new List<string>();
            if (_keepPrev.Count > 0 && _keepPrevTurn == tele.turn - 1 && ReferenceEquals(_keepPrevEnemy, enemy))
            {
                var firedNames = new List<string>();
                foreach (int s in o.fired) if (s >= perm && s < board.Count) firedNames.Add(board[s]);
                foreach (var kv in _keepPrev)
                {
                    KeepPlanKept[(int)kv.Value]++;
                    if (firedNames.Remove(kv.Key)) KeepPlanUsed[(int)kv.Value]++; else unusedPrev.Add(kv.Key);
                }
            }
            _keepPrev.Clear(); _keepPrevTurn = tele.turn; _keepPrevEnemy = enemy;
            if (cand.Count == 0 || outc.effDmg >= st.enemyHp) return null;   // 倒すなら次のターンは無い

            int k = rolls.Length;
            // 2. 次のターンの当て (本体と同じ関数で、 選んだ挿し方の後に次のターンがダウンか)
            // 割った瞬間に効く規則 (2026-11-26): 次のターンが大ダウンなのは、 この挿し方で大技を止めて割る時か、 待っている大ダウンがある時だけ
            bool downNext = st.downGaugeMax > 0   // [2026-11-26] 混乱ゲージ: 大技のターンにこの挿し方で満たす時だけ
                ? !st.enemyDown && st.downInstant && st.downBreakKindNow == (int)DownKind.Big && st.downGauge + outc.gaugePips >= st.downGaugeMax
                : st.downNotches != null
                && (st.downInstant
                    ? (st.downPendingNow > 0 && !st.downPendingHeadWeak)
                      || (!st.enemyDown && st.downBreakKindNow == (int)DownKind.Big && DownForecast(in st, st.enemyHp, outc.mainDmg, Math.Max(0, outc.effDmg)).fullAdded > 0)
                    : DownForecast(in st, st.enemyHp, outc.mainDmg, Math.Max(0, outc.effDmg)).nextDown);
            bool heavyNext = !downNext && !tele.enemyDown && tele.turnsToHeavy == 1;
            int permAtk = 0, permBlk = 0;
            for (int s = 0; s < perm && s < board.Count; s++)
            {
                var d = TerminalCards.Get(board[s]); if (d == null) continue;
                if (d.kind == TerminalKind.Attack) permAtk += d.capacity; else if (d.kind == TerminalKind.Block) permBlk += d.capacity;
            }
            int blockNeed = 0;
            if (heavyNext && enemy != null)
            {
                var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
                if (ctx != null)
                {
                    var faces = ctx.equippedDiceFaces != null && ctx.equippedDiceFaces.Length > 0 ? ctx.equippedDiceFaces : new[] { 1, 2, 3, 4, 5, 6 };
                    float mean = 0f; foreach (int f in faces) mean += f; mean /= faces.Length;
                    blockNeed = DownKeepRules.BlockSlotsNeeded(ExpectedEnemyAttackAt(enemy, ctx, in tele, tele.turn + 1, 0), mean, k);
                }
            }
            // これから引ける端子の点の平均 (Greedy と同じ見方)
            float avg = 0f; int n = 0;
            foreach (var id in deck.draw) { avg += TargetWorth(TerminalCards.Get(id), run); n++; }
            foreach (var id in deck.discard) { avg += TargetWorth(TerminalCards.Get(id), run); n++; }
            avg = n > 0 ? avg / n : 1f;
            bool exhausted = o.slotOfDie != null && o.slotOfDie.Length == k;
            if (exhausted) foreach (int s in o.slotOfDie) if (s < 0) { exhausted = false; break; }

            var cards = new List<DownKeepRules.KeepCard>(cand.Count);
            foreach (int s in cand)
            {
                var d = TerminalCards.Get(board[s]);
                cards.Add(new DownKeepRules.KeepCard
                {
                    slot = s, kind = d?.kind ?? TerminalKind.Support, capacity = d?.capacity ?? 1, worth = TargetWorth(d, run),
                    condFree = d != null && d.cond == TerminalCond.None, keptBeforeUnused = unusedPrev.Remove(board[s]),
                });
            }
            var why = DownKeepRules.PlanKeep(cards, k, downNext, heavyNext, permAtk, permBlk, blockNeed, avg, exhausted);
            bool[] marks = null;
            for (int i = 0; i < why.Length; i++)
            {
                if (why[i] == DownKeepRules.KeepReason.None) continue;
                if (marks == null) marks = new bool[board.Count];
                marks[cards[i].slot] = true;
                _keepPrev.Add(new KeyValuePair<string, DownKeepRules.KeepReason>(board[cards[i].slot], why[i]));
            }
            return marks;
        }

        /// <summary>[#141 計装] サマリーに出す行 (Planned で 1 枚も残していなければ空)。</summary>
        public string HandKeepPlanLine()
        {
            long all = 0; foreach (var v in KeepPlanKept) all += v;
            if (all == 0) return "";
            var sb = new System.Text.StringBuilder("[残す印 Planned] 次のターンに挿した / 残した: ");
            string[] names = { "", "ダウンの攻撃", "大技の守り", "余った端子" };
            for (int r = 1; r < 4; r++)
                sb.Append(names[r]).Append(' ').Append(KeepPlanUsed[r]).Append('/').Append(KeepPlanKept[r])
                  .Append(KeepPlanKept[r] > 0 ? $" ({100.0 * KeepPlanUsed[r] / KeepPlanKept[r]:0.0}%)" : "").Append(r < 3 ? " ・ " : "");
            return sb.ToString();
        }

        // =====================================================================
        //  [#141] ボスのダウンの狙い方 (口 downAimPolicy・既定 None)
        // =====================================================================
        /// <summary>ダウンの狙い方。 None = 今まで (目盛りを割る手に次のターンの攻撃 × <see cref="DownNextTurnShare"/> を足すだけ)。
        /// Aim = 「1 ターン待って割る」手にも同じダウンの価値と待つ得を足して比べる。 掛かる条件と待つ得は本体の規則 (口 downCancelRule) に合わせる:
        /// 既定 ChargeOrHeavy = 待つとダウンがチャージか大技のターンに重なる時 (<see cref="DownKeepRules.HoldEligibleChargeOrHeavy"/> / <see cref="DownKeepRules.HoldGainChargeOrHeavy"/>)・
        /// Always (旧い規則) = 大技が 2 ターン後の時 (<see cref="DownKeepRules.HoldEligible"/> / <see cref="DownKeepRules.HoldGain"/>)。</summary>
        public enum DownAimPolicy { None = 0, Aim = 1 }

        /// <summary>[#141] ダウンの狙い方 (既定 None = 今までと同じ手・同じ乱数)。</summary>
        public DownAimPolicy downAimPolicy = DownAimPolicy.None;

        /// <summary>[診断 2026-11-14] Aim の待つ得に掛ける割引 (HP の帳簿の先の割引)。 負 (既定 −1) = 帳簿と同じ v3.ledgerFutureShare (0.2・今まで)。
        /// 1 = 割り引かない。 帳簿全体 (v3.ledgerFutureShare) を動かさずに、 待つ得の物差しだけを振る測定の口 (仮説 4 の切り分け)。</summary>
        public float downAimGainShare = -1f;
        private float AimGainShare => downAimGainShare >= 0f ? downAimGainShare : v3.ledgerFutureShare;

        /// <summary>[#141 計装] 待つ手を比べた判断の数 / そのうち、 足す前の最良は目盛りを割る手だったのに待つ手を選んだ数 / 待つ手に足した値の合計。 ランをまたいで累計。</summary>
        public int DownAimDecisions { get; private set; }
        public int DownAimHeld { get; private set; }
        private double _downAimGainSum;

        /// <summary>[#141] 待つ手の効用に、 ダウンの価値 (割る手が得るのと同じ) と待つ得を足す (<paramref name="us"/> を書き換える)。 Aim の時だけ呼ぶ。
        /// 戻り値 = 足したか。 <paramref name="preBroke"/> = 足す前の最良の手が目盛りを割る手だった (計装用)。 読むだけ・乱数を引かない。</summary>
        private bool ApplyDownAim(in DeckEval ev, MutualTurnTelegraph tele, int k, float[] us, OptimalTurnOutcome[] outs, out bool preBroke)
        {
            preBroke = false;
            var st = ev.st;
            // 規則は本体と同じ口 (GameHooks.DownCancel)。 旧い規則 (Always) は 2e76c46 の式のまま (条件も同じ)
            bool oldRule = GameLoop.GameHooks.DownCancel == DownCancelRule.Always;
            // 割る時を選ぶ規則 (Timed・2026-11-26): 待つ得は配線の効用そのもの (チャージの前に割ると負・チャージで割ると山場を消す) に入ったので、 ここでは足さない
            if (BossDown.IsTimedFamily(GameLoop.GameHooks.DownCancel)) return false;
            if (st.downNotches == null || st.enemyDown || (oldRule && tele.turnsToHeavy != 2)) return false;
            var cm = CombatManager.Instance; var enemy = cm?.CurrentEnemy;
            var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
            if (enemy == null || ctx == null || enemy.heavyPeriod <= 0) return false;
            int t1 = tele.turn + 1;
            int toHeavyNext = Escalation.TurnsToHeavy(enemy, t1);   // 新しい規則: T+1 から見た大技まで (今の起点で数える = 本体と同じ)
            if (!oldRule && toHeavyNext != 1 && toHeavyNext != 2) return false;
            int hp = st.enemyHp, n = us.Length;
            // 割れるか・何もしなくても次はダウンか (ひびの猶予切れ) は本体と同じ規則 (BossDown.ForecastTurn・口 downBreakRule / downCrackGrace / downCrackWeak・2026-11-14)
            bool downAnyway = DownForecast(in st, hp, 0, 0).nextDown;
            if (downAnyway) return false;
            int notch = BossDown.NextNotchHp(st.downNotches, st.downMaxHp, st.downBroken);
            var breaks = new bool[n]; bool any = false;
            for (int i = 0; i < n; i++)
            {
                breaks[i] = DownForecast(in st, hp, outs[i].mainDmg, Math.Min(outs[i].effDmg, hp)).nextDown;
                any |= breaks[i];
            }
            if (!any) return false;
            // 次のターンから 1 周期ぶんの敵の攻撃の見込み (本体の式 Escalation.EnemyAttackValue を通す・BOT は写しを持たない)
            int cycLen = oldRule ? enemy.heavyPeriod : Math.Max(1, Escalation.HeavyPeriodNow(enemy));   // 王の〈業火〉は HP で 4 / 3 (旧い規則の式は今までどおり)
            var cyc = new List<int>(cycLen);
            for (int j = 0; j < cycLen; j++) cyc.Add(ExpectedEnemyAttackAt(enemy, ctx, in tele, tele.turn + 1 + j, 0));
            int nextAtk = cyc[0];
            float hpUnit = st.ledger ? 1f : st.wDef;
            float downValue = DownNextTurnShare * Math.Max(0, nextAtk) * hpUnit;     // 割る手が OptimalUtilityCore で得るのと同じ (ダウンは失わず 1 ターン後へ)
            float gain;
            if (oldRule) gain = DownKeepRules.HoldGain(nextAtk, cyc, AimGainShare) * hpUnit;
            else
            {
                // 新しい規則: ダウンがチャージのターンに重なると、 次の大技が並びから抜けて後ろが 1 ターン遅れる (DownKeepRules の式)。 取り消すかは本体と同じ関数
                float ratio = st.enemyHp / (float)Math.Max(1, st.downMaxHp);
                int s2 = cyc.Count > 1 ? cyc[1] : ExpectedEnemyAttackAt(enemy, ctx, in tele, t1 + 1, 0);
                int s3 = cyc.Count > 2 ? cyc[2] : ExpectedEnemyAttackAt(enemy, ctx, in tele, t1 + 2, 0);
                bool shiftNow = Escalation.IsChargeTurn(enemy, t1) && CombatManager.DownCancelsCycleAt(enemy, t1, ratio);
                bool shiftHold = Escalation.IsChargeTurn(enemy, t1 + 1) && CombatManager.DownCancelsCycleAt(enemy, t1 + 1, ratio);
                gain = DownKeepRules.HoldGainChargeOrHeavy(nextAtk, s2, s3, cyc, shiftNow, shiftHold, AimGainShare) * hpUnit;
            }
            float perTurn = DeckPerTurnDamage(in st, k);
            int pre = 0;
            for (int i = 1; i < n; i++) if (us[i] > us[pre]) pre = i;
            bool added = false;
            for (int i = 0; i < n; i++)
            {
                // 待った後の HP (新しい判定では通常攻撃以外の削り downChip も引く ── 目盛りの下ならひびが入り、 次のターンに通常攻撃で割れる・猶予が切れればよろめき)
                int ha = hp - Math.Min(GameLoop.GameHooks.DownBreak == DownBreakRule.AnyDamage ? outs[i].effDmg : Math.Max(outs[i].effDmg, outs[i].mainDmg + st.downChip), hp);
                if (oldRule ? !DownKeepRules.HoldEligible(true, tele.turnsToHeavy, downAnyway, any, breaks[i], ha, notch, perTurn)
                            : !DownKeepRules.HoldEligibleChargeOrHeavy(true, toHeavyNext, downAnyway, any, breaks[i], ha, notch, perTurn)) continue;
                us[i] += downValue + gain;
                added = true;
            }
            if (!added) return false;
            _downAimLastGain = downValue + gain;
            preBroke = breaks[pre];
            return true;
        }
        private float _downAimLastGain;

        // =====================================================================
        //  [診断 2026-11-14] 目盛りの割り時 (「待ってダウンを重ねる」得が測定に出ない理由の切り分け・判断は変えない・乱数を引かない)
        // =====================================================================
        /// <summary>[0] 今のターンに目盛りを割れる手 (見込み) があった判断 / [1..4] そのうち次のターン (= 今割った時のダウンのターン) が 小技・チャージ・大技・大技なし /
        /// [5] 待つ手の条件 (DownKeepRules.HoldEligibleChargeOrHeavy) を満たす手があった / [6] 割らない手を選んだ / [7] 待つ手の条件を満たす手を選んだ /
        /// [8] 待つ手が無い理由: 次が大技 (今割るのが最善) か大技なし / [9] 待つ手が無い理由: 何もしなくても次はダウン / [10] 待つ手が無い理由: 目盛りの手前で止まり次のターンに割れる手が無い /
        /// [11] 割ると見込んだ手を選んだ → 次のターンの頭の予告で確かめた数 / [12] そのうち実際にダウン / [13] 割らないと見込んだ手を選んだ → 確かめた数 / [14] そのうち実際にダウン
        /// (毒・出血・ターン終了時の削り・会心のぶれで割れた)。 ランをまたいで累計。</summary>
        private readonly long[] _downBreakDiag = new long[15];
        /// <summary>前の判断の見込み (1 = 割る・2 = 割らない・0 = 確かめない) と、 そのターン・敵 (次の判断で予告と突き合わせる)。</summary>
        private int _dbdPredict, _dbdTurn = -99; private string _dbdEnemy;

        private void NoteDownBreakDiag(in DeckEval ev, MutualTurnTelegraph tele, int k, OptimalTurnOutcome[] outs, int best)
        {
            var st = ev.st;
            var enemy = CombatManager.Instance?.CurrentEnemy;
            // 前の判断の答え合わせ: 同じ敵の次のターンの予告がダウンか
            if (_dbdPredict != 0 && enemy != null && enemy.id == _dbdEnemy && tele.turn == _dbdTurn + 1)
            {
                if (_dbdPredict == 1) { _downBreakDiag[11]++; if (tele.enemyDown) _downBreakDiag[12]++; }
                else { _downBreakDiag[13]++; if (tele.enemyDown) _downBreakDiag[14]++; }
            }
            _dbdPredict = 0;
            if (st.downNotches == null || st.enemyDown || enemy == null) return;
            int hp = st.enemyHp, n = outs.Length;
            bool downAnyway = DownForecast(in st, hp, 0, 0).nextDown;
            var breaks = new bool[n]; bool any = false;
            for (int i = 0; i < n; i++)
            {
                breaks[i] = DownForecast(in st, hp, outs[i].mainDmg, Math.Min(outs[i].effDmg, hp)).nextDown;
                any |= breaks[i];
            }
            if (!any) return;
            _downBreakDiag[0]++;
            int t1 = tele.turn + 1;
            int toHeavyNext = enemy.heavyPeriod > 0 ? Escalation.TurnsToHeavy(enemy, t1) : -1;
            _downBreakDiag[toHeavyNext < 0 ? 4 : toHeavyNext == 0 ? 3 : toHeavyNext == 1 ? 2 : 1]++;
            int notch = BossDown.NextNotchHp(st.downNotches, st.downMaxHp, st.downBroken);
            float perTurn = DeckPerTurnDamage(in st, k);
            bool eligible = false, chosenEligible = false;
            for (int i = 0; i < n; i++)
            {
                int ha = hp - Math.Min(GameLoop.GameHooks.DownBreak == DownBreakRule.AnyDamage ? outs[i].effDmg : Math.Max(outs[i].effDmg, outs[i].mainDmg + st.downChip), hp);
                bool e = DownKeepRules.HoldEligibleChargeOrHeavy(enemy.heavyPeriod > 0, toHeavyNext, downAnyway, true, breaks[i], ha, notch, perTurn);
                eligible |= e; if (i == best) chosenEligible = e;
            }
            if (eligible) _downBreakDiag[5]++;
            else if (toHeavyNext <= 0) _downBreakDiag[8]++;
            else if (downAnyway) _downBreakDiag[9]++;
            else _downBreakDiag[10]++;
            if (!breaks[best]) _downBreakDiag[6]++;
            if (chosenEligible) _downBreakDiag[7]++;
            if (!downAnyway) { _dbdPredict = breaks[best] ? 1 : 2; _dbdTurn = tele.turn; _dbdEnemy = enemy.id; }
        }

        /// <summary>[診断 2026-11-14] サマリーに出す行 (判断が無ければ空)。</summary>
        public string DownBreakDiagLine()
        {
            var a = _downBreakDiag;
            if (a[0] == 0) return "";
            string P(long x, long of) => of > 0 ? $"{100.0 * x / of:0.0}%" : "-";
            return $"[ダウンの割り時] 割れる手があった判断 {a[0]} 回 (今割るとダウンが 小技 {a[1]}・チャージ {a[2]}・大技 {a[3]}・大技なし {a[4]})"
                 + $" / 待つ手の条件を満たす手があった {a[5]} ({P(a[5], a[0])})・割らない手を選んだ {a[6]}・条件を満たす待つ手を選んだ {a[7]}"
                 + $" / 待つ手が無い理由: 次が大技か大技なし {a[8]}・何もしなくても次はダウン {a[9]}・目盛りの手前で止まって次に割れる手が無い {a[10]}"
                 + $" / 見込みの答え合わせ: 割ると見込んだ手 → 次のターンにダウン {a[12]}/{a[11]} ({P(a[12], a[11])})"
                 + $"・割らないと見込んだ手 → それでもダウン {a[14]}/{a[13]} ({P(a[14], a[13])}・毒・出血・削り・会心のぶれ)";
        }

        // =====================================================================
        //  [診断 2026-11-26] Instant: 大技のターンに割れたか / 大技の手前で割って捨てたのを手加減で残せたか (判断は変えない・乱数を引かない)
        //  割るかの見込みは BOT の見積もり (会心のぶれ・毒などは入らない)。 大技の周期を持つボスで、 ダウン中でない判断だけ数える。
        // =====================================================================
        /// <summary>[0] 大技のターン (今割れば大ダウン) の判断 / [1] そのうち割る手があった / [2] 割る手を選んだ / [3] 撃破する手を選んだ / [4] 大技のターンに目盛りが残っていない (割り切り済み) /
        /// [5] 大技の 1〜2 ターン前の判断 (目盛りあり) / [6] そのうち割る手を選んだ (チャージで無効 or よろめき) / [7] そのうち割らない手もあった /
        /// [8] そのうち割らずに、 大技のターンまでに届く位置 (目盛りまで toH × 1 ターンの与ダメ以内) に残す手もあった /
        /// [9] 抑える量の合計 (選んだ主攻撃 − 目盛りまで + 1) / [10..13] 抑える量の分布 ≤5 / ≤15 / ≤30 / >30 / [14] 割らない最良の手との効用の差の合計 ×100 (HP 相当)。 ランをまたいで累計。</summary>
        private static readonly long[] _instDownDiag = new long[15];
        public static void ResetInstantDownDiag() => System.Array.Clear(_instDownDiag, 0, _instDownDiag.Length);
        /// <summary>生の数 (ワーカーの inst_down_diag.txt に出す・腕をまたいで足す用)。</summary>
        public static string InstantDownDiagRaw() => "inst_down_diag=" + string.Join(",", _instDownDiag);

        private void NoteInstantDownDiag(in DeckEval ev, MutualTurnTelegraph tele, int k, OptimalTurnOutcome[] outs, float[] us, int best)
        {
            if (GameLoop.GameHooks.DownCancel != DownCancelRule.Instant) return;
            var st = ev.st;
            var enemy = CombatManager.Instance?.CurrentEnemy;
            bool gm = st.downGaugeMax > 0;   // [2026-11-26] 混乱ゲージ (目盛りの代わり・「割る」= 満たす・抑える量 = 溢れた量)
            if ((st.downNotches == null && !gm) || st.enemyDown || enemy == null || enemy.heavyPeriod <= 0) return;
            int toH = tele.turnsToHeavy;
            if (toH < 0 || toH > 2) return;
            int hp = st.enemyHp, n = outs.Length;
            int notch = gm ? 0 : BossDown.NextNotchHp(st.downNotches, st.downMaxHp, st.downBroken);
            if (toH == 0)
            {
                if (tele.downBreakNowKind != (int)DownKind.Big && notch >= 0) return;   // 大技のターンでも今割って大ダウンにならない敵
                _instDownDiag[0]++;
                if (notch < 0) { _instDownDiag[4]++; return; }
                if (outs[best].killsNow) { _instDownDiag[3]++; return; }
            }
            else
            {
                if (notch < 0) return;
                _instDownDiag[5]++;
            }
            var breaks = new bool[n]; bool any = false;
            for (int i = 0; i < n; i++)
            {
                breaks[i] = !outs[i].killsNow && (gm ? st.downGauge + outs[i].gaugePips >= st.downGaugeMax
                                                     : DownForecast(in st, hp, outs[i].mainDmg, Math.Min(outs[i].effDmg, hp)).fullAdded > 0);
                any |= breaks[i];
            }
            if (toH == 0)
            {
                if (any) _instDownDiag[1]++;
                if (breaks[best]) _instDownDiag[2]++;
                return;
            }
            if (!breaks[best] || outs[best].killsNow) return;
            _instDownDiag[6]++;
            float perTurn = gm ? st.downGaugePerTurn : DeckPerTurnDamage(in st, k);
            bool hold = false, holdReach = false; float holdU = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                if (breaks[i] || outs[i].killsNow) continue;
                hold = true; holdU = Math.Max(holdU, us[i]);
                int gapAfter = gm ? st.downGaugeMax - (st.downGauge + outs[i].gaugePips) : hp - Math.Min(outs[i].effDmg, hp) - notch;
                if (gapAfter > 0 && gapAfter <= toH * perTurn) holdReach = true;
            }
            if (hold) { _instDownDiag[7]++; _instDownDiag[14] += (long)Math.Round(Math.Max(0f, Math.Min(us[best] - holdU, 1e4f)) * 100f); }
            if (holdReach) _instDownDiag[8]++;
            int over = Math.Max(1, gm ? st.downGauge + outs[best].gaugePips - st.downGaugeMax + 1 : outs[best].mainDmg - (hp - notch) + 1);
            _instDownDiag[9] += over;
            _instDownDiag[over <= 5 ? 10 : over <= 15 ? 11 : over <= 30 ? 12 : 13]++;
        }

        /// <summary>[診断 2026-11-26] サマリーに出す行 (判断が無ければ空)。</summary>
        public static string InstantDownDiagLine()
        {
            var a = _instDownDiag;
            if (a[0] == 0 && a[5] == 0) return "";
            string P(long x, long of) => of > 0 ? $"{100.0 * x / of:0.0}%" : "-";
            return $"[大ダウンの取り逃し] 大技のターン {a[0]} 回: 割る手があった {a[1]} ({P(a[1], a[0])})・割った {a[2]} ({P(a[2], a[0])})・撃破 {a[3]}・目盛りが残っていない {a[4]} ({P(a[4], a[0])})"
                 + $" / 大技の 1〜2 ターン前 {a[5]} 回: 割った {a[6]} ({P(a[6], a[5])})・うち割らない手もあった {a[7]} ({P(a[7], a[6])})・うち大技までに届く位置に残せた {a[8]} ({P(a[8], a[6])})"
                 + $" / 抑える量 平均 {(a[6] > 0 ? (double)a[9] / a[6] : 0):0.0} (≤5 {a[10]}・≤15 {a[11]}・≤30 {a[12]}・>30 {a[13]})"
                 + $" / 割らない最良の手との効用の差 平均 {(a[7] > 0 ? a[14] / 100.0 / a[7] : 0):0.00} (HP 相当)";
        }

        /// <summary>[#141 計装] サマリーに出す行 (判断が無ければ空)。</summary>
        public string DownAimLine()
            => DownAimDecisions == 0 ? ""
             : $"[ダウンの狙い Aim] 待つ手を比べた判断 {DownAimDecisions} 回 / 足す前の最良は割る手だったのに待った {DownAimHeld} 回 "
             + $"({100.0 * DownAimHeld / DownAimDecisions:0.0}%) / 待つ手に足した値の平均 {_downAimGainSum / DownAimDecisions:0.00} (HP 相当)";

        /// <summary>対象の点: 基本の端子 1 (報酬の足切りと同じ見方)・それ以外は報酬の素の点。</summary>
        /// <summary>繋ぎの賽 (ADR-0015): 挿した手札の端子のうち、 基本の端子以外でいちばん値打ちのある 1 枚に残す印を足す (基本しか無ければ基本の 1 枚)。
        /// 印は本体と同じ KeepFromMarks で読まれ、 挿した端子は左から最初の 1 枚だけ残る ── だから選んだ 1 枚にだけ付ける。</summary>
        private bool[] AddLinkDieKeep(bool[] keep, int[] rolls, MutualTurnTelegraph tele, int[] slots)
        {
            if (TerminalCards.CarryMode != HandCarryMode.Pick) return keep;
            var run = GameManager.Instance?.Run;
            if (EquippedDie.IdOf(run) != DieIds.Link) return keep;
            var deck = CombatManager.Instance?.TerminalDeck;
            if (deck == null || rolls == null || rolls.Length == 0) return keep;
            var ev = PrepareDeckEval(rolls, tele);
            EvalDeckWiring(in ev, rolls, slots, out _, out var o, out _, out _);
            var board = ev.board; int perm = deck.permanent.Count;
            int best = -1; float bestW = float.NegativeInfinity;
            foreach (int s in o.fired)
            {
                if (s < perm || s >= board.Count) continue;
                var d = TerminalCards.Get(board[s]);
                if (d == null || d.permanent) continue;
                float w = TargetWorth(d, run) + (d.basic ? 0f : 1000f);
                if (w > bestW) { bestW = w; best = s; }
            }
            if (best < 0) return keep;
            var k = keep != null && keep.Length >= board.Count ? (bool[])keep.Clone() : new bool[board.Count];
            if (keep != null) for (int s = 0; s < keep.Length && s < k.Length; s++) k[s] = keep[s];
            for (int s = 0; s < k.Length; s++) if (s != best && o.fired.Contains(s)) k[s] = false;   // 挿した端子の印は選んだ 1 枚だけ
            k[best] = true;
            return k;
        }

        /// <summary>時計の賽 (ADR-0015): 挿さずに余った目があれば、 いちばん小さい目を〈時計〉の端子へ挿す (配線の評価は時計の値を知らないので、 余った目だけを使う)。</summary>
        private static int[] AddClockDiePlug(int[] slots, int[] rolls)
        {
            if (EquippedDie.IdOf(GameManager.Instance?.Run) != DieIds.Clock || rolls == null) return slots;
            var deck = CombatManager.Instance?.TerminalDeck;
            if (deck == null) return slots;
            int clock = deck.board.IndexOf(TerminalIds.Clock);
            if (clock < 0 || deck.state.IsStopped(clock)) return slots;
            for (int i = 0; i < slots.Length; i++) if (slots[i] == clock) return slots;   // もう挿してある
            int pick = -1;
            for (int i = 0; i < slots.Length && i < rolls.Length; i++)
                if (slots[i] < 0 && (pick < 0 || rolls[i] < rolls[pick])) pick = i;
            if (pick < 0) return slots;
            var r = (int[])slots.Clone();
            r[pick] = clock;
            return r;
        }

        private static float TargetWorth(TerminalDef d, RunState run)
            => d == null ? 0f : d.basic ? 1f : RewardBaseScore(d, run);

        /// <summary>山札で戦う戦闘の配線方策 (<see cref="CombatManager.WiringPolicy"/> へ差す)。 前のターンの観測・計装の包みもここで持つ (旧い配線の包み MutualWiringPlanPolicy は 2026-11-12 に削除)。</summary>
        private WiringPlan DeckWiringPlanPolicy(int[] rolls, MutualTurnTelegraph tele)
        {
            using (BotTiming.Enter(BotTiming.Cat.Wiring)) return DeckWiringPlanPolicyCore(rolls, tele);
        }

        private WiringPlan DeckWiringPlanPolicyCore(int[] rolls, MutualTurnTelegraph tele)
        {
            RefreshMainCorr();   // [V3 mainCorr]
            using (BotTiming.Enter(BotTiming.Cat.WirePrep)) PrepareSuperTurn(rolls, tele);
            using (BotTiming.Enter(BotTiming.Cat.Tactics)) UseTacticsThisTurn(rolls, ref tele);   // 戦術消耗品 (2026-11-21・§12-6)。 盤面を変えるので配線の判断の前
            int hpNow = CombatManager.Instance != null ? CombatManager.Instance.PlayerHP : -1;
            if (_fbPrevHp >= 0 && hpNow >= 0 && _fbPrevHp - hpNow > _fbPrevExpTaken) _fbUnavoidSeen = true;
            _lastFreeBlock = _lastKillsNow = false;
            _lastChosenA = -1; _lastAttackCandExists = false;
            int[] slots, targets;
            using (BotTiming.Enter(BotTiming.Cat.WireChoose)) slots = ChooseDeckWiring(rolls, tele, out _, out targets, lookahead: true, mayMistake: true);
            // [計装 2026-11-13] 攻撃の端子に挿さない手を選んだ割合 (素朴版は効用で選ばないので数えない)
            if (_lastChosenA >= 0)
            {
                NoAttackDecisions++;
                if (_lastChosenA == 0) { NoAttackChosen++; if (!_lastAttackCandExists) NoAttackNoChoice++; }
            }
            // 手札の規則 Pick (2026-11-13): 次のターンも手札に残す印 (方策 handKeepPolicy・Off / All では null)
            if (slots != null) slots = AddClockDiePlug(slots, rolls);
            bool[] keep; using (BotTiming.Enter(BotTiming.Cat.WireKeep)) keep = slots != null ? ChooseHandKeep(rolls, tele, slots) : null;
            if (slots != null) keep = AddLinkDieKeep(keep, rolls, tele, slots);
            if (predTrace) BeginPredTrace(tele.turn);
            BeginMainCorrTurn(_lastPredA);
            _fbDecided++; if (_lastFreeBlock) _fbTurns++; if (_lastKillsNow) _fbKillTurns++;
            _fbPrevHp = hpNow; _fbPrevExpTaken = _lastExpTaken;
            if (slots == null) return default;      // null なら本体が既定 (TerminalWiring.Auto) で挿す
            var plan = WiringPlan.OfSlots(slots, targets, keep);
            plan.reboot = BotReboot; plan.overclock = true;      // 充電のコアアクション: 見積もり (下の Resolve) と同じ規則で本体も解く
            plan.plugRank = BotPlugRank(slots, targets, rolls, tele);
            return plan;
        }

        /// <summary>撃の順 (2026-11-25) の BOT の規則: 攻撃の端子のうち撃の大きい端子から先に挿す (最初の 1 撃に乗る物 ── オーバークロック・〈抜き打ちの作法〉など ── を大きい撃へ)。
        /// 撃の大きさは本体と同じ Resolve (場の順) で見る。 shortcut: 全部の順 (k!) を効用で比べない ── 効用 (DeckSums) は撃の順をほぼ見ないので差が出ない。 撃ごとの効用を持ったら順も列挙する。</summary>
        private static int[] BotPlugRank(int[] slots, int[] targets, int[] rolls, MutualTurnTelegraph tele)
        {
            var cm = CombatManager.Instance; var deck = cm?.TerminalDeck;
            if (deck == null || slots == null) return null;
            var env = cm.TerminalEnvNow(ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context, tele.enemyAttackValue);
            var o = TerminalCards.Resolve(deck.board, slots, rolls, env, deck.state.Clone(), targets, reboot: BotReboot, overclock: true);
            int c = o.attackHits.Count; if (c < 2) return null;
            var order = new List<int>(c);      // 撃の添字を、 大きい順 (同じなら場の順) に
            for (int h = 0; h < c; h++) if (o.attackHitSlot.IndexOf(o.attackHitSlot[h]) == h) order.Add(h);      // 【再起動】の撃 (同じ端子の 2 つ目) は数えない
            order.Sort((a, b) => o.attackHits[a] != o.attackHits[b] ? o.attackHits[b].CompareTo(o.attackHits[a]) : a.CompareTo(b));
            var rank = new int[rolls.Length];
            for (int i = 0; i < rank.Length; i++) rank[i] = -1;
            for (int r = 0; r < order.Count; r++)
                for (int i = 0; i < rank.Length; i++) if (o.slotOfDie[i] == o.attackHitSlot[order[r]]) rank[i] = r;
            return rank;
        }

        /// <summary>充電のコアアクション (2026-11-21) の BOT の規則: 再起動は払える時はいつも、 対象はおまかせ (<see cref="ChargeCore.AutoValue"/> の最大)・
        /// オーバークロックは使える時はいつも。 挿し方の見積もり (Resolve) にも同じ指定を渡すので、 再起動の撃・ブロックは効用に入る
        /// (オーバークロックの +60% と〈逆さ避雷針〉の被ダメ −6 は本体の撃の輪・被ダメの所で掛かるので効用には入らない)。</summary>
        private const int BotReboot = ChargeCore.RebootAuto;

        // =====================================================================
        //  #105 山札の 2 ターン先読み (2026-11-12・既定 OFF)
        // =====================================================================
        //  旧い配線の E8 (v3.lookahead2・AutoRunner.Combat の LookaheadValue) を山札へ移したもの。 E8 と同じ形:
        //    挿し方 w の値 = 今ターンの効用 U_now(w) + 次のターンの最良効用の期待値 E[max U_next]。 割引なし・新しい重みなし。
        //    今ターンで撃破・死亡する挿し方は先読みせず U_now のまま。 振り直しは次のターンの見積もりに入れない。
        //  次のターンの盤面は w で今ターンを解いた後 (E8 と同じ NextTurnStateFrom) に、 山札の状態を足したもの:
        //    端子の状態 (溜まり・〈無形の構え〉・〈先読み〉の多く引く・〈後の先〉〈力溜め〉の溜め・〈打ち直し〉…) = Resolve の写し (after) に BeginTurn を掛ける
        //    山札 = 本体の FinishTurn (使い捨て・影写し・火葬の剣・保持) と DrawTurn (止まっていた手札を残す・捨てる・引く・常設は場へ) を写しで回す
        //    盤面の数 (充電・シールド・HP・毒・出血・敵の攻撃) = 今ターンの結果から (敵の攻撃は E8 と同じ公開規則の期待値)
        //  **先の情報は知らない**: 山の並び (GameRng で切った順) は読まず、 山の中身 (枚数と種類 = 人も数えられる) から一様に引く。
        //    次の出目も面から引く。 どちらも専用の System.Random (ランの番号・ターン・HP・出目から作る種) で、 GameRng を消費しない。
        //    同じ判断の中では、 候補ごとに同じ種の標本を使う (共通乱数 ── 候補の差だけが値の差に出る)。
        //  計算量の見積もり (1 判断):
        //    今: 挿し方 W ≈ 136 本 (場 5 枚・出目 3 個) を 1 回ずつ解く。
        //    先読み: 上位 K 本 × 標本 S × 次のターンの挿し方 W' (同じ目の入れ替えを除くと ≈ 100〜136) を解く = 既定 K 3 × S 6 × ≈ 130 ≈ 2,300 回。
        //    同じ次の盤面 (山札に効かない候補どうし) は memo で 1 回。 既定はボス戦だけ (E8 の lookaheadBossOnly と同じ) なので、
        //    1 ランの増分は ボス戦のターン数 (≈ 50) × 2,300 ≈ 12 万回の解決。 E8 (4 × 56 面 × 27 本 ≈ 6,000 回 / 判断) より軽い。

        /// <summary>[#105] 山札の 2 ターン先読みを使う (既定 OFF)。 技量が素朴版のときは使わない。 A/B の腕では <c>deckLookahead=True</c> と <c>_skill=Super</c>。</summary>
        public bool deckLookahead = false;
        /// <summary>[#105] 先読みをボス戦 (<see cref="BossIds.IsBoss"/>) だけに掛ける (既定 true・E8 の lookaheadBossOnly と同じ)。 false なら全戦闘。</summary>
        public bool deckLookaheadBossOnly = true;
        /// <summary>[#105] 先読みにかける候補の数 = 今の効用の上位 K 本 (既定 3)。</summary>
        public int deckLookaheadTopK = 3;
        /// <summary>[#105] 次のターンの (手札, 出目) の標本の数 (既定 6)。</summary>
        public int deckLookaheadSamples = 6;
        /// <summary>[#105 診断] true = 先読みを計算して数えるだけで、 手は変えない (貪欲の手のまま = 基準のランと同じ結果)。</summary>
        public bool deckLookaheadProbe = false;

        /// <summary>[#105 診断] 先読みを掛けた判断の内訳 (ランをまたいで累計)。</summary>
        private sealed class LaDiag
        {
            public long decisions, cands, tiedTopSum, allTied, forced, changed, changedBig;
            public double gapSum, nowLossSum, futGainSum;
            public string Line(string tag)
            {
                if (decisions == 0) return tag + " 判断 0";
                long free = decisions - allTied - forced;
                return $"{tag} 判断 {decisions} / 候補の平均 {(double)cands / decisions:0.0} / 1 位と同点の手の平均 {(double)tiedTopSum / decisions:0.0} "
                     + $"/ 全部同点 {allTied} ({100.0 * allTied / decisions:0.0}%) / 2 位との差が 500 以上 (生死) {forced} ({100.0 * forced / decisions:0.0}%) "
                     + $"/ 残りの 1 位と 2 位の差の平均 {(free > 0 ? gapSum / free : 0):0.00} "
                     + $"/ 先読みが手を変えた {changed} ({100.0 * changed / decisions:0.00}%) 今の損の平均 {(changed > 0 ? nowLossSum / changed : 0):0.00} 先の得の平均 {(changed > 0 ? futGainSum / changed : 0):0.00} "
                     + $"/ 生死がらみで変えた {changedBig} ({100.0 * changedBig / decisions:0.00}%)";
            }
        }
        private readonly LaDiag _laDiagBoss = new LaDiag(), _laDiagOther = new LaDiag();
        /// <summary>[#105 診断] サマリーに出す行 (先読みを掛けていなければ空)。</summary>
        public string DeckLookaheadDiagLine()
            => _laDiagBoss.decisions + _laDiagOther.decisions == 0 ? ""
             : "[先読みの診断] " + (deckLookaheadProbe ? "数えるだけ (手は貪欲のまま)" : "先読みの手を使う")
               + System.Environment.NewLine + "  " + _laDiagBoss.Line("ボス戦:")
               + System.Environment.NewLine + "  " + _laDiagOther.Line("それ以外:");

        /// <summary>[#105 計装] 先読みを掛けた判断の数 / そのうち今の効用が最良でない挿し方に変えた数 (同点の入れ替えは数えない)。 ランをまたいで累計。</summary>
        public int DeckLookaheadDecisions { get; private set; }

        /// <summary>[計装 2026-11-13] 直近の配線の判断で選んだ手の攻撃の端子の個数 (−1 = 効用で選んでいない) / 攻撃の端子に挿せる手が候補にあったか。</summary>
        private int _lastChosenA = -1;
        private bool _lastAttackCandExists;
        /// <summary>[計装 2026-11-13] 効用で選んだ配線の判断の数 / そのうち攻撃の端子に 1 つも挿さない手 / そのうち攻撃に挿せる手が候補に無かった数。 ランをまたいで累計。</summary>
        public int NoAttackDecisions { get; private set; }
        public int NoAttackChosen { get; private set; }
        public int NoAttackNoChoice { get; private set; }
        /// <summary>[計装 2026-11-13] サマリーに出す行 (判断が無ければ空)。</summary>
        public string NoAttackChoiceLine()
            => NoAttackDecisions == 0 ? ""
             : $"[攻撃なしの手] 配線の判断 {NoAttackDecisions} 回のうち、 攻撃の端子に挿さない手 {NoAttackChosen} 回 "
             + $"({100.0 * NoAttackChosen / NoAttackDecisions:0.00}%) / うち攻撃に挿せる手が無かった {NoAttackNoChoice} 回 "
             + $"/ 選べたのに選んだ {NoAttackChosen - NoAttackNoChoice} 回 ({100.0 * (NoAttackChosen - NoAttackNoChoice) / NoAttackDecisions:0.00}%)";
        public int DeckLookaheadChanged { get; private set; }

        /// <summary>[#105] 先読みの乱数の種のもと (ラン番号・ラン開始時に入れる)。</summary>
        private int _deckLaRunSeed;

        /// <summary>1 回の判断のあいだ変わらない、 先読みの前提と memo。</summary>
        private sealed class DeckLookahead
        {
            public NextTurnPlan plan;          // 次のターンの盤面の雛形 (E8 と同じ BuildNextTurnPlan)
            public int seed;                   // 標本 j の種 = seed + j × 7919
            public float stopChance;           // ヴェスカ〈停滞する時間〉の止まる確率 (持たない敵は 0)
            public readonly Dictionary<string, float> memo = new Dictionary<string, float>(8);
        }

        /// <summary>先読みの前提を組む。 掛けない (OFF・ボス戦でない・盤面が読めない) なら null。</summary>
        private DeckLookahead BuildDeckLookahead(in DeckEval ev, int[] rolls, MutualTurnTelegraph tele)
        {
            if (!deckLookahead || EffectiveWiringSkill == WiringSkill.Naive || deckLookaheadSamples <= 0) return null;
            var cm = CombatManager.Instance;
            var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
            if (cm?.CurrentEnemy == null || ctx == null || ev.deck == null) return null;
            if (deckLookaheadBossOnly && !BossIds.IsBoss(cm.CurrentEnemy.id)) return null;
            var la = new DeckLookahead
            {
                plan = BuildNextTurnPlan(in ev.st, cm, ctx, ev.run, rolls.Length),
                stopChance = ItemSystem.PassiveSkills.Effects.StagnantTime.StopChance(cm.CurrentEnemy),
            };
            unchecked
            {
                int h = _deckLaRunSeed * 1103515245 + 12345;
                h = h * 31 + tele.turn; h = h * 31 + ev.st.enemyHp; h = h * 31 + ev.st.myHp;
                foreach (int r in rolls) h = h * 31 + r;
                la.seed = h & 0x7FFFFFFF;
            }
            return la;
        }

        /// <summary>挿し方 1 つの、 次のターンの最良効用の期待値 (今ターンで撃破・死亡するなら 0)。 読むだけ。</summary>
        private float DeckNextValue(in DeckEval ev, DeckLookahead la, int[] rolls, TerminalOutcome o, TerminalBattleState after, in OptimalTurnOutcome outc,
                                    List<string> keep = null)
        {
            var st = ev.st;
            int k = rolls.Length;
            // 敵の攻撃の前の HP とシールド (効用の Core と同じ: 払った HP は 1 未満にならない・回復は最大まで / 〈重装突撃〉で払う分を先に引く)
            int hpStart = Math.Min(st.myMaxHp, Math.Max(1, st.myHp - o.selfDamage) + o.heal);
            if (outc.effDmg >= st.enemyHp || outc.taken >= hpStart) return 0f;
            int pool = Math.Max(0, st.myShield - o.shieldSpend) + o.shield;
            var ns = NextTurnStateFrom(in st, la.plan, in outc, k, hpStart, pool, out int plusNext);
            TerminalWeights(in ns.play, la.plan.turn + 1, ns.enemyHp / la.plan.enemyMaxHp, out float wa, out float wd, out float wc);
            ns.wAtk = wa; ns.wDef = wd; ns.wChg = wc;

            // 次のターンの端子の盤面 (充電は DeckSums と同じ順: 払う → 満たす → 足す・上限で止まる)
            var env = ev.env;
            env.hp = ns.myHp; env.shield = ns.myShield; env.enemyAttack = ns.enemyAtk;
            env.pairAsTriple = false;      // 〈万象の賽盆〉の格上げは今のターンの出目で決めた物 (次のターンは引いた出目で決まる・見込みは格上げなし)
            int cap = (env.chargeCap > 0 ? env.chargeCap : 9999) + o.chargeCapAdd;      // 〈大導電＋〉は満たす前に上限を足す
            int ch = Math.Max(0, env.charge - o.chargeSpend);
            if (o.chargeFill) ch = Math.Max(ch, cap);
            env.charge = Math.Min(cap, ch + o.chargeAdd);
            if (env.chargeCap > 0) env.chargeCap += o.chargeCapAdd;      // 〈大導電＋〉の上限はこの戦闘の間ずっと
            env.enemyPoison += o.poison;                       // 毒の減衰は見ない (控えめな近似)
            if (o.attackDice > 0) env.enemyBleed += o.bleedOnHit;

            string key = DeckNextKey(in ns, plusNext, ev.board, o, after, in env);
            if (keep != null && keep.Count > 0) key += "|K:" + string.Join(",", keep);   // 手札の規則 Pick: 残す端子の組ごとに別の値
            if (la.memo.TryGetValue(key, out float memoV)) return memoV;

            int samples = deckLookaheadSamples;
            var faces = la.plan.faces;
            double acc = 0;
            for (int j = 0; j < samples; j++)
            {
                var rng = new System.Random(unchecked(la.seed + j * 7919));
                var nst = after.Clone();
                int extra = nst.BeginTurn();
                var nb = SampleNextBoard(ev.deck, ev.board, o, TerminalCards.HandSize + extra + nst.handBonus, la.stopChance, rng, out var stopped, keep, _recallPrefer, nst);
                nst.stopped = stopped;
                // 〈打ち直し〉の出目 +N は振った後に足される (本体 DrawTerminalHand → FoundryBonusKey)
                var dice = new int[k];
                for (int i = 0; i < k; i++) dice[i] = faces[rng.Next(faces.Length)] + nst.foundryBonus;
                System.Array.Sort(dice);
                acc += BestDeckUtilityOver(in ns, nb, dice, in env, nst, in ev);
            }
            float v = (float)(acc / samples);
            la.memo[key] = v;
            return v;
        }

        /// <summary>次のターンの盤面の memo の鍵 (同じ鍵なら次のターンの期待値は同じ)。 盤面の数・山札に効いた結果・端子の状態。</summary>
        private static string DeckNextKey(in OptimalTurnState ns, int plusNext, List<string> board, TerminalOutcome o, TerminalBattleState after, in TerminalEnv env)
        {
            var sb = new System.Text.StringBuilder(96);
            sb.Append(ns.enemyHp).Append(',').Append(ns.myHp).Append(',').Append(ns.myShield).Append(',').Append(ns.undyingStreak).Append(',')
              .Append(ns.steadfastReady ? 1 : 0).Append(',').Append(ns.eDefNow).Append(',').Append(ns.tele.blazeStacks * 2 + plusNext).Append(',')
              .Append(ns.enemyAtk).Append(',').Append(ns.enemyHitBonus).Append(',').Append(ns.enemyDown ? (ns.enemyDownWeak ? 2 : 1) : 0).Append(',').Append(ns.downBroken).Append('|')
              .Append(env.charge).Append(',').Append(env.enemyPoison).Append(',').Append(env.enemyBleed).Append('|');
            string At(int s) => s >= 0 && s < board.Count ? board[s] : "-";
            sb.Append(At(o.retainTarget)).Append(',').Append(At(o.copyTarget)).Append(',').Append(At(o.burnTarget)).Append(o.recall ? ",R" : "").Append('|');
            foreach (int s in o.fired) { var d = TerminalCards.Get(board[s]); if (d != null && d.disposable) sb.Append(board[s]).Append(','); }
            sb.Append('|').Append(after.oscLast).Append(',').Append(after.oscStreak).Append(',').Append(after.oscLastUp).Append(',').Append(after.oscStreakUp).Append(',').Append(after.firedTotal).Append(',')
              .Append(after.ignoreCondNext ? 1 : 0).Append(',').Append(after.storedAttack).Append(',').Append(after.storedAttackNext).Append(',')
              .Append(after.extraDrawNext).Append(',').Append(after.foundryBonus).Append(',').Append(after.mainsUses).Append(',')
              .Append(after.disposedTotal).Append(',').Append(after.keptStreak).Append(',').Append(after.storedAttack).Append('|');      // 采配の品 (2026-11-20)
            if (after.gauge.Count > 0)
            {
                var keys = new List<string>(after.gauge.Keys); keys.Sort(StringComparer.Ordinal);
                foreach (var g in keys) sb.Append(g).Append('=').Append(after.gauge[g]).Append(',');
            }
            return sb.ToString();
        }

        /// <summary>次のターンの場 (常設 + 手札) を 1 つ引く (写しで回す・本体の山札は書き換えない・専用の乱数)。
        /// 本体の <see cref="TerminalDeckState.FinishTurn"/> → <see cref="TerminalDeckState.DrawTurn"/> と同じ順。 違いは、 山の並びを読まずに中身から一様に引くことだけ。
        /// <paramref name="stopped"/> = ヴェスカ〈停滞する時間〉で止まった場の端子 (null = なし)。
        /// <paramref name="st"/> = 次のターンの端子の状態 (BeginTurn を掛けた写し・null 可)。 采配の品 (2026-11-20) の山札の規則
        /// (使い捨ての戻り・切り直しの数え・〈無銘の設計図〉・〈永久機関の主軸〉・残した端子の名前) を、 本体と同じ関数でこの写しに掛ける。</summary>
        private static List<string> SampleNextBoard(TerminalDeckState dk, List<string> board, TerminalOutcome o, int size, float stopChance,
                                                    System.Random rng, out bool[] stopped, List<string> keep = null, TerminalKind? recallPrefer = null,
                                                    TerminalBattleState st = null)
        {
            var draw = new List<string>(dk.draw);
            var discard = new List<string>(dk.discard);
            var hand = new List<string>(dk.hand);
            var perm = new List<string>(dk.permanent);
            var exiled = new List<string>(dk.exiled);
            var ret = new List<string>(dk.returnNext);
            if (st == null) st = dk.state.Clone();      // 旗だけ読む写し (書き換えは捨てる)
            // ---- FinishTurn: 残す 1 枚・影写し (次のターンの手札へ・引いた後に足す)・使い捨てと火葬の剣 (この戦闘から外す) ----
            string retain = o.retainTarget >= 0 && o.retainTarget < board.Count ? board[o.retainTarget] : null;
            string copy = o.copyTarget >= 0 && o.copyTarget < board.Count ? board[o.copyTarget] : null;
            TerminalDeckState.DisposeFired(board, o, hand, exiled, ret, st, draw, discard, perm);      // 本体の FinishTurn と同じ関数 (戻る使い捨ては ret へ)
            TerminalDeckState.Burn(o.burnTarget >= 0 && o.burnTarget < board.Count ? board[o.burnTarget] : null, hand, exiled, draw, discard, perm, ret);      // 本体と同じ関数
            // ---- DrawTurn: 本体と同じ関数 (TerminalDeckState.SplitHand) で、 残す端子と捨て札へ送る端子に分ける ----
            //   Pick (既定): 旧い規則 + 残す印 (keep) の付いた端子 / All: 今ターンに挿した端子だけを捨て札へ / Off: 止まっていた手札と旧い〈保持器〉の 1 枚だけ残す。
            var kept = new List<string>();
            TerminalDeckState.SplitHand(hand, board, perm.Count, dk.state.stopped, retain,
                                        TerminalDeckState.UsedFromHand(board, perm.Count, o), TerminalCards.CarryMode, kept, discard, keep);
            // 〈有効活用〉(持ち越しの規則): 本体と同じ選び方・同じ関数で、 捨て札から 1 枚を手札へ戻す
            if (o.recall && TerminalCards.HandCarry)
                TerminalDeckState.ApplyRecall(TerminalDeckState.RecallPick(dk.discard, RecallBest(dk.discard, GameManager.Instance?.Run, recallPrefer)), kept, discard, size);
            hand.Clear(); hand.AddRange(kept);
            {      // 残す印で残った端子の名前 (本体の DrawTurn の LastKept と同じ: Pick の印のうち残った物)
                var lk = new List<string>();
                if (TerminalCards.CarryMode == HandCarryMode.Pick && keep != null) foreach (var id in keep) if (kept.Contains(id)) lk.Add(id);
                st.kept = lk.Count > 0 ? lk : null;
            }
            // ---- 引く (山が尽きたら捨て札を混ぜて続ける・常設は場へ出して引き直す・引いた物だけが止まる対象) ----
            var stopPerm = new List<int>(); var stopHand = new List<int>();
            int guard = 0;
            while (hand.Count < size && guard++ < 64)
            {
                if (draw.Count == 0)
                {
                    if (discard.Count == 0) break;
                    size += TerminalDeckState.BeforeShuffle(discard, exiled, draw.Count + discard.Count + hand.Count + perm.Count, st, hand, perm, ret);      // 本体の DrawOne と同じ関数
                    draw.AddRange(discard); discard.Clear();
                    if (draw.Count == 0) continue;
                }
                int j = rng.Next(draw.Count);
                var id = draw[j]; draw[j] = draw[draw.Count - 1]; draw.RemoveAt(draw.Count - 1);
                bool stop = stopChance > 0f && rng.NextDouble() < stopChance;
                var d = TerminalCards.Get(id);
                if (d != null && d.permanent) { if (stop) stopPerm.Add(perm.Count); perm.Add(id); continue; }
                if (stop) stopHand.Add(hand.Count);
                hand.Add(id);
            }
            if (copy != null) hand.Add(copy);      // 〈影写し〉の写し: 本体の DrawTurn と同じく、 引く枚数とは別に手札の最後へ
            hand.AddRange(ret);                    // 戻る使い捨て (〈緊急再装填〉〈解体屋の袋〉): 本体の DrawTurn と同じく写しの後ろへ
            var nb = new List<string>(perm.Count + hand.Count);
            nb.AddRange(perm); nb.AddRange(hand);
            stopped = null;
            if (stopPerm.Count + stopHand.Count > 0)
            {
                stopped = new bool[nb.Count];
                foreach (int p in stopPerm) stopped[p] = true;
                foreach (int h in stopHand) stopped[perm.Count + h] = true;
            }
            return nb;
        }

        /// <summary>次のターンの場 <paramref name="board"/> と出目 <paramref name="dice"/> (昇順) での最良効用 (今ターンと同じ列挙・同じ効用)。
        /// 同じ目どうしを入れ替えただけの挿し方は 1 回だけ解く。 攻撃の端子を挿せる手が 1 つも無い場では「攻撃 0 本」の抑止を外して比べる
        /// (<see cref="OptimalTurnState.noAttackForced"/>)。</summary>
        private float BestDeckUtilityOver(in OptimalTurnState ns, List<string> board, int[] dice, in TerminalEnv env, TerminalBattleState state, in DeckEval ev)
        {
            int k = dice.Length;
            var cands = TerminalWiring.Enumerate(board, k, state);
            var sums = new List<WiredSums>(cands.Count);
            float best = float.NegativeInfinity;
            bool anyAttack = false;
            // 速度 (2026-11-22・結果は変えない): 必ず外れる組を含む挿し方は、 それを「挿さない」に直した挿し方 (列挙にある) と同じ結果なので解かない (最良と anyAttack は変わらない)
            var miss = SureMiss(board, dice, state);
            foreach (var w in cands)
            {
                bool dup = false;
                for (int i = 1; i < k && !dup; i++) if (dice[i] == dice[i - 1] && w[i] < w[i - 1]) dup = true;
                if (miss != null) for (int i = 0; i < k && !dup; i++) if (w[i] >= 0 && miss[i, w[i]]) dup = true;
                if (dup) continue;
                TerminalBattleState after; TerminalOutcome o;
                using (BotTiming.Enter(BotTiming.Cat.EvalResolve))
                {
                    after = state.Clone();
                    o = TerminalCards.Resolve(board, w, dice, env, after, reboot: BotReboot, overclock: true);
                    var tg = ChooseDeckTargets(board, o, ev.run, _recallPrefer);
                    if (tg != null) { after = state.Clone(); o = TerminalCards.Resolve(board, w, dice, env, after, tg, reboot: BotReboot, overclock: true); }
                }
                WiredSums ws; using (BotTiming.Enter(BotTiming.Cat.EvalSums)) ws = DeckSums(in ns, dice, board, o, state, after, in env, ev.counterPerFire);
                if (ws.aCount > 0) anyAttack = true;
                sums.Add(ws);
                float u; using (BotTiming.Enter(BotTiming.Cat.EvalUtil)) u = OptimalUtilityCore(in ns, k, in ws, out _);
                if (u > best) best = u;
            }
            if (sums.Count == 0) return 0f;
            if (!anyAttack)
            {
                var nf = ns; nf.noAttackForced = true;
                best = float.NegativeInfinity;
                foreach (var ws in sums)
                {
                    var w2 = ws;
                    float u = OptimalUtilityCore(in nf, k, in w2, out _);
                    if (u > best) best = u;
                }
            }
            return best;
        }

        // =====================================================================
        //  戦闘後の端子の報酬 (GameHooks.ChooseTerminalReward)
        // =====================================================================
        //  手書きの規則 (未測定):
        //   1. 端子ごとの素の点 (RewardBaseScore): レア 3・コモン 2・使い捨て 1.5、 弱い/状況次第の物は下げる。
        //      軸の端子は偏重 (軸の品の数) で決まる: 0 なら 0.3 (効果が 0 に近い)・1 以上は 1.5 + 0.75 × 偏重 (上限 5)。
        //   2. ビルドの型 (_currentPersona) に合う端子に +2 (PersonaTerminals)。
        //   3. 攻撃の種類の割合: 今 3 割未満なら攻撃の種類に +1.25。 攻撃以外を足して 3 割を割るなら −0.75。
        //      防御の種類の割合: 今 2 割未満なら防御の種類に +1.25。 防御以外を足して 2 割を割るなら −0.75。
        //      2026-11-11: 旧は「攻撃 4 割・+2.5 / −1.5」だけで、 防御の下限が無かった。 その方策で山札を組むとブロックに挿す出目が
        //      1 ターン 0.45 個 (main 0.82 個) まで減り、 6 層到達が 80% → 54% に落ちた (各 100 ラン・山札を変えない腕は 80%)。
        //      手札 5 枚では攻撃の種類を引けないターンは少ないので、 攻撃の下限を緩め、 防御にも下限を置く。
        //   4. 同じ端子をもう持っていれば 1 枚ごとに −1 (手札がそろって条件や連鎖が噛み合わなくなる)。
        //   5. 最良でも足切り (Super: 2.2 + 山札 6 枚を超えた 1 枚ごとに +0.15 / Ultra 特徴互換: 旧 1.2 + 10 枚超 +0.1) に届かなければ受け取らない ──
        //      弱い端子は引くたびに強い端子を引く機会を削る (山札圧縮)。 10,000 シード paired McNemar 検証済み (2026-12-05)。
        private const float RewardRejectBelow = 2.2f, RewardThresholdPerCard = 0.15f;
        private const int RewardThresholdFreeSize = 6;
        // Ultra (学習済み UMAC+UATT) の入力特徴・事前知識の 1-bit 互換を維持するための旧足切り定数
        private const float UltraTermRejectBelow = 1.2f, UltraTermThresholdPerCard = 0.1f;
        private const int UltraTermThresholdFreeSize = 10;
        private const float RewardPersonaBonus = 2f, RewardMinAttackShare = 0.3f, RewardMinBlockShare = 0.2f, RewardAttackNeedBonus = 1.25f, RewardDilutePenalty = 0.75f, RewardDupPenalty = 1f;

        /// <summary>診断: 山札を初めの形のまま変えない (報酬を受け取らない・店で買わない・抜かない)。
        /// 「端子を取ると得か」の対照の腕。 並列の A/B (v3_arm.txt) で <c>terminalsLeaveDeck=True</c>。</summary>
        public bool terminalsLeaveDeck = false;

        /// <summary>報酬の候補 (端子の名前の並び) から 1 つ選ぶ。 戻り値 = 添字・負 = 受け取らない。 (戦闘後の報酬の口 GameHooks.ChooseTerminalReward)</summary>
        private int ChooseTerminalReward(IReadOnlyList<string> offer) => ChooseTerminalReward(offer, false);

        /// <summary>同上。 <paramref name="shop"/> = 店の棚から選ぶ (計装 #106 の区分だけ・選び方は同じ)。</summary>
        private int ChooseTerminalReward(IReadOnlyList<string> offer, bool shop)
        {
            if (offer == null || offer.Count == 0 || terminalsLeaveDeck) return -1;
            var run = GameManager.Instance?.Run;
            var deck = run?.terminalDeck;
            int total = deck?.Count ?? 0, atk = 0, blk = 0;
            if (deck != null) foreach (var id in deck) { var k = TerminalCards.Get(id)?.kind; if (k == TerminalKind.Attack) atk++; else if (k == TerminalKind.Block) blk++; }
            float shareNow = total > 0 ? atk / (float)total : 0f, blkShareNow = total > 0 ? blk / (float)total : 0f;
            var want = PersonaTerminals(_currentPersona);
            // [2026-11-20] 軸に寄せる方策 (buyAxisFocus): 寄せた軸の端子も「型に合う端子」に足す
            if (!string.IsNullOrEmpty(buyAxisFocus))
            {
                var add = new List<string>(want);
                foreach (var a in buyAxisFocus.Split(',', '、')) add.AddRange(AxisTerminals(a.Trim()));
                want = add.ToArray();
            }
            float threshold = IsUltraMacroActive
                ? UltraTermRejectBelow + UltraTermThresholdPerCard * Math.Max(0, total - UltraTermThresholdFreeSize)
                : RewardRejectBelow + RewardThresholdPerCard * Math.Max(0, total - RewardThresholdFreeSize);

            int best = -1; float bestScore = float.NegativeInfinity;
            var diagSc = new float[offer.Count];   // [計装 #106] 候補ごとの点 (判断には使わない)
            for (int i = 0; i < offer.Count; i++)
            {
                diagSc[i] = float.NegativeInfinity;
                var d = TerminalCards.Get(offer[i]);
                if (d == null) continue;
                float sc = RewardBaseScore(d, run);
                if (Array.IndexOf(want, d.baseId) >= 0) sc += RewardPersonaBonus;
                bool isAtk = d.kind == TerminalKind.Attack;
                if (shareNow < RewardMinAttackShare && isAtk) sc += RewardAttackNeedBonus;
                if (!isAtk && (atk / (float)(total + 1)) < RewardMinAttackShare) sc -= RewardDilutePenalty;
                bool isBlk = d.kind == TerminalKind.Block;
                if (blkShareNow < RewardMinBlockShare && isBlk) sc += RewardAttackNeedBonus;
                if (!isBlk && (blk / (float)(total + 1)) < RewardMinBlockShare) sc -= RewardDilutePenalty;
                int copies = 0;
                if (deck != null) foreach (var id in deck) if (id == d.id) copies++;
                sc -= RewardDupPenalty * copies;
                diagSc[i] = sc;
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            int pick = bestScore >= threshold ? best : -1;
            if (IsUltraMacroActive)
                pick = UltraChooseTerminal(offer, run, diagSc, pick, shop, total, shareNow, blkShareNow);
            TerminalPolicyDiag.NoteReward(offer, diagSc, pick, best, shop);   // [計装 #106]
            return pick;
        }

        /// <summary>端子の素の点 (規則 1)。</summary>
        private static float RewardBaseScore(TerminalDef d, RunState run)
        {
            if (d.axis != null)
            {
                int depth = ItemSystem.PassiveSkills.AxisRules.Count(run, d.axis);
                return depth <= 0 ? 0.3f : Math.Min(5f, 1.5f + 0.75f * depth);
            }
            switch (d.baseId)      // 強化した端子は基の端子と同じ点 (2026-11-20・強化は休憩でだけ得るので、 報酬・店の候補には出ない)
            {
                // 〈剥ぎ取り〉: 2026-11-13 に攻撃の端子になったので、 ほかの撃破のボーナスの端子 (魂狩り・処刑の刃・賞金狩り) と同じくレアの 3 (下の既定)。
                //   撃破のボーナスの価値は挿す時の値付け (DeckSums の DeckKillExtraChoiceWorth) で見る。 旧: 補助で 1.5 (1.0 では一度も取られなかった)
                case TerminalIds.Retainer:    return 2.0f;      // 出目をブロックに入れたうえで 1 枚残す (2026-11-12 の作り替えの後・旧 1.0)
                case TerminalIds.Heal:        return 1.2f;      // 3 以下だけ・攻撃にならない
                case TerminalIds.DischargeTube:
                case TerminalIds.Breaker:     return 1.3f;      // 充電を払う (充電の型なら下の +2 で上がる)
                case TerminalIds.Switchboard: return 1.5f;
            }
            if (d.rare) return d.disposable ? 2.5f : 3f;
            // 使い捨てのコモンは 1.5。 〈火葬の剣〉(2026-11-14 に攻撃の端子へ作り直し) もここで、 使い捨ての攻撃の端子〈火薬樽〉(出目 ×4)・〈貫通弾〉と同じ点
            return d.disposable ? 1.5f : 2f;
        }

        // =====================================================================
        //  店と休憩で山札に足す・抜く (人と同じ GameManager の関数を呼ぶ・手書きの規則・未測定)
        // =====================================================================
        //   買う: 棚の候補を報酬と同じ点 (ChooseTerminalReward・足切り込み) で選び、 払った後に TerminalShopReserve G 残るなら買う。 1 店で棚の枚数まで。
        //   抜く: 基本の端子 (攻撃・防御・充電) が TerminalPruneBasicMin 枚以上で、 基本以外が TerminalPruneNonBasicMin 枚以上ある時だけ、 基本を 1 枚。
        //         どれを抜くか: 基本のうち枚数の多い物から。 ただし攻撃の基本は攻撃の種類が TerminalPruneAttackKeep 枚より多い時だけ、
        //         防御の基本は防御の種類が TerminalPruneBlockKeep 枚より多い時だけ (2026-11-11: 旧は防御・充電を先に抜いて守りが薄くなった)。
        //         店: 抜いた後に TerminalShopReserve G 残るなら 1 店 1 回。 休憩: HP が満ちていて回復が無駄になる時だけ (回復と択一)。
        private const int TerminalShopReserve = 40, TerminalPruneBasicMin = 3, TerminalPruneNonBasicMin = 2, TerminalPruneAttackKeep = 3, TerminalPruneBlockKeep = 2;

        /// <summary>店の端子の買い物と抜くサービス。 <paramref name="minReserve"/> で残金の下限 (深さ 7 の門転移 300G 等) を上乗せできる。</summary>
        private void DoShopTerminals(GameManager gm, int minReserve = TerminalShopReserve)
        {
            var run = gm?.Run; if (run == null || terminalsLeaveDeck) return;
            int reserve = Math.Max(TerminalShopReserve, minReserve);
            // 買う
            for (int guard = 0; guard < GameManager.TerminalShopSlots; guard++)
            {
                var idx = new List<int>(); var ids = new List<string>();
                for (int i = 0; i < gm.TerminalShop.Count; i++)
                {
                    var s = gm.TerminalShop[i];
                    if (!s.sold && run.coins - s.price >= reserve) { idx.Add(i); ids.Add(s.id); }
                }
                if (ids.Count == 0) break;
                int pick = ChooseTerminalReward(ids, true);
                if (pick < 0 || !gm.ShopBuyTerminal(idx[pick])) break;
            }
            // 抜く
            int at = PruneTarget(run);
            if (at >= 0 && gm.CanRemoveTerminal && run.coins - gm.TerminalRemovePrice >= reserve) gm.ShopRemoveTerminal(at);
        }

        /// <summary>休憩: 回復が無駄になる時に、 基本が多ければ 1 枚抜く (休憩の行動を使う)。 抜いたら true。</summary>
        private bool TryRestRemoveTerminal(GameManager gm)
        {
            var run = gm?.Run; if (run == null || !gm.CanRemoveTerminal || terminalsLeaveDeck) return false;
            int at = PruneTarget(run);
            return at >= 0 && gm.RestRemoveTerminal(at);
        }

        /// <summary>休憩: 素材が足りれば、 山札の強化できる端子のうち報酬の点 (<see cref="RewardBaseScore"/>) が最も高い 1 枚を強化する (休憩の行動を使う)。
        /// 同点は山札の前の方。 強化したら true。 呼ぶ側 (休憩の判断) が「武器を強化できない・HP が十分」を確かめる。</summary>
        private bool TryRestUpgradeTerminal(GameManager gm)
        {
            var run = gm?.Run; if (run?.terminalDeck == null || terminalsLeaveDeck) return false;
            if (run.weaponMaterials < GameManager.TerminalUpgradeCost(run)) return false;
            int at = -1; float best = float.NegativeInfinity;
            for (int i = 0; i < run.terminalDeck.Count; i++)
            {
                if (!TerminalCards.CanUpgrade(run.terminalDeck[i])) continue;
                float sc = RewardBaseScore(TerminalCards.Get(run.terminalDeck[i]), run);
                if (sc > best) { best = sc; at = i; }
            }
            return at >= 0 && gm.RestUpgradeTerminal(at);
        }

        /// <summary>抜く端子 (山札の添字・−1 = 抜かない)。 規則は上の注記。</summary>
        private static int PruneTarget(RunState run)
        {
            var deck = run?.terminalDeck;
            if (deck == null || deck.Count <= TerminalCards.MinDeckSize) return -1;
            int basic = 0, nonBasic = 0, atkKind = 0, blkKind = 0;
            var cnt = new Dictionary<string, int>();
            foreach (var id in deck)
            {
                var d = TerminalCards.Get(id); if (d == null) continue;
                if (d.kind == TerminalKind.Attack) atkKind++; else if (d.kind == TerminalKind.Block) blkKind++;
                if (d.basic) { basic++; cnt.TryGetValue(id, out int c); cnt[id] = c + 1; } else nonBasic++;
            }
            if (basic < TerminalPruneBasicMin || nonBasic < TerminalPruneNonBasicMin) return -1;
            string pick = null; int most = 0;
            foreach (var id in new[] { TerminalIds.Charge, TerminalIds.Attack, TerminalIds.Block })      // 同数なら充電 → 攻撃 → 防御 の順
            {
                if (id == TerminalIds.Attack && atkKind <= TerminalPruneAttackKeep) continue;
                if (id == TerminalIds.Block && blkKind <= TerminalPruneBlockKeep) continue;
                if (cnt.TryGetValue(id, out int c) && c > most) { most = c; pick = id; }
            }
            return pick != null ? deck.IndexOf(pick) : -1;
        }

        /// <summary>items.json の軸の名前 → 端子の好みを引くペルソナ (軸に寄せる方策で使う)。</summary>
        private static BuildPersona AxisPersona(string axis)
        {
            switch (axis)
            {
                case ItemSystem.PassiveSkills.AxisRules.Crit:   return BuildPersona.Crit;
                case ItemSystem.PassiveSkills.AxisRules.Bleed:  return BuildPersona.Bleed;
                case ItemSystem.PassiveSkills.AxisRules.Poison: return BuildPersona.Poison;
                case ItemSystem.PassiveSkills.AxisRules.Heat:   return BuildPersona.Rinkai;
                case ItemSystem.PassiveSkills.AxisRules.Charge: return BuildPersona.Charge;
                case ItemSystem.PassiveSkills.AxisRules.Shield: return BuildPersona.Shield;
                default: return BuildPersona.RawTier;
            }
        }

        /// <summary>軸に寄せる方策で「型に合う端子」に足す端子 (軸の名前 → 端子)。 6 軸はペルソナの表 (<see cref="PersonaTerminals"/>) を引く。
        /// 山札 (采配・2026-11-20) はペルソナを持たないので、 使い捨ての端子をここに並べる。 役 (賽目) の端子は段 1-f で足す (今は無し)。</summary>
        private static string[] AxisTerminals(string axis)
        {
            if (axis == ItemSystem.PassiveSkills.AxisRules.Deck)
                return new[] { TerminalIds.Detonator, TerminalIds.Piercer, TerminalIds.ReliefValve, TerminalIds.FirstAid, TerminalIds.FullCharge,
                               TerminalIds.CoolShot, TerminalIds.Copier, TerminalIds.BurnOut, TerminalIds.Switchboard, TerminalIds.Retainer,
                               TerminalIds.BurnSlash, TerminalIds.Reload, TerminalIds.Bell, TerminalIds.Gear };
            if (axis == ItemSystem.PassiveSkills.AxisRules.Support) return new[] { TerminalIds.ReloadStand, TerminalIds.CommandArrow };      // 援護の軸の専用端子 2 枚
            return PersonaTerminals(AxisPersona(axis));
        }

        /// <summary>ビルドの型に合う端子 (規則 2)。 軸の端子は偏重の点で別に上がるので、 ここは軸の外の相性。</summary>
        private static string[] PersonaTerminals(BuildPersona p)
        {
            switch (p)
            {
                case BuildPersona.Charge:   return new[] { TerminalIds.Leak, TerminalIds.BigDischarge };
                case BuildPersona.Shield:   return new[] { TerminalIds.Patch, TerminalIds.ShieldPush, TerminalIds.Insulator, TerminalIds.Parry, TerminalIds.Fork, TerminalIds.Preheater };
                case BuildPersona.Berserk:  return new[] { TerminalIds.Deathwish, TerminalIds.Detonator, TerminalIds.Relay, TerminalIds.Heal };
                case BuildPersona.Bludgeon: return new[] { TerminalIds.Transformer, TerminalIds.Amplifier, TerminalIds.TwinShot, TerminalIds.Twin, TerminalIds.Resonator };
                case BuildPersona.Standard: return new[] { TerminalIds.Twin, TerminalIds.Detector, TerminalIds.Igniter, TerminalIds.Mains, TerminalIds.Grinder };
                case BuildPersona.Crit:     return new[] { TerminalIds.Sight, TerminalIds.VitalRead, TerminalIds.VacuumTube };
                case BuildPersona.Bleed:    return new[] { TerminalIds.Barb, TerminalIds.BloodTap, TerminalIds.Relay };
                case BuildPersona.Poison:   return new[] { TerminalIds.Mister, TerminalIds.PoisonScale };
                case BuildPersona.Rinkai:   return new[] { TerminalIds.Stoker, TerminalIds.AfterHeat, TerminalIds.Foundry };
                default:                    return Array.Empty<string>();
            }
        }
    }
}
