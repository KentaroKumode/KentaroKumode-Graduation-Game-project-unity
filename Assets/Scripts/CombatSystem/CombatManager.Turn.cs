using System;
using System.Collections.Generic;
using UnityEngine;
using ItemSystem;
using ItemSystem.PassiveSkills;

namespace CombatSystem
{
    /// <summary>CombatManager: 1 ターンの解決 (ADR-0009 相互攻撃パイプライン・ターン終端の共通処理・ヴェスカの防御)。</summary>
    public partial class CombatManager
    {
        /// <summary>ADR-0009 柱5: 充電ゲージ最大値。
        /// 過充電判定 = charge >= ChargeMax。
        ///
        /// **2026-08-09 に 10 → 30** (ADR-0010)。 充電がリロールの原資も兼ねるようになり、
        /// 供給 (充電端子 2 本で +7/ターン程度) に対して 10 では窮屈すぎるため。</summary>
        public const int ChargeMax = 30;

        /// <summary>配線ポリシー注入点 (完全情報: 自出目+テレグラフ → 配線)。
        /// null なら前ターン配線を維持 (初期値は全ダイス攻撃 = 未配置の自動合流)。
        /// AutoRunner / 配線 UI (ADR-0008 W5) がここへ差す。</summary>
        public Func<int[], MutualTurnTelegraph, WiringPlan> WiringPolicy;

        /// <summary>ADR-0010: リロール方策の注入点。
        /// 引数 = (現在の出目, テレグラフ, そのターンで何回目の振り直しか 1..)。
        /// 戻り値 = 振り直すダイスの index 配列。 null / 空なら振り直しを打ち切る。
        ///
        /// **コストは `個数 × 回数`** で逓増する。 払えなければそこで打ち切られるので、
        /// 「全部振り直しを 2 回」は上限 30 では不可能 ── 狙った少数を刻む方が効率的になる。</summary>
        public Func<int[], MutualTurnTelegraph, int, int[]> RerollPolicy;

        // (ADR-0011: 役は成立すれば自動で効く。 発動方策の注入点 RolePolicy は廃止した。)

        /// <summary>直前ターンの敵攻撃・ジャスト防御・シールド反撃ダメージ (2D 戦闘演出用・戦闘ロジック非干渉)。</summary>
        public bool LastTurnEnemyAttacked { get; private set; }
        public bool LastTurnJustGuard { get; private set; }
        public int LastTurnShieldCounterDamage { get; private set; }

        /// <summary>現在の配線 (ダイス index → 端子)。「配線は残る」= 戦闘中は自動適用。
        /// TODO(W7): ラン跨ぎの既定値保存は RunState へ (ADR-0008 残タスク #5)。</summary>
        private DiceTerminal[] mutualWiring;
        private readonly List<int> _hitBases = new List<int>(8), _hitDealt = new List<int>(8), _hitSpent = new List<int>(8), _hitRenki = new List<int>(8);
        private readonly List<bool> _hitCrit = new List<bool>(8), _hitFocus = new List<bool>(8), _hitReboot = new List<bool>(8);

        /// <summary>1 ターンを実行して結果を返す (ADR-0009 相互攻撃パイプライン)。</summary>
        public TurnResult ExecuteTurn()
        {
            if (!isCombatActive)
            {
                Debug.LogError("[CombatManager] No active combat!");
                return default;
            }
            if (_activeTurn != null)
            {
                Debug.LogError("[CombatManager] 人が操作するターンの判断待ち ── AnswerReroll / AnswerWiringSlots で進めること");
                return default;
            }

            return ExecuteTurnMutual();
        }

        /// <summary>
        /// ターン終端の共通処理（ExecuteTurnMutual の後段）。
        /// 死の宣告 → HP同期 → 致死確定/影武者蘇生 → OnTurnEnd 系 →
        /// 敵スワップ → 時限効果 → フロアデバフ → 継続回復/シールド失効 →
        /// サドンデス決着 → 致死回復無効化 → 戦闘終了チェック。順序厳守。
        /// </summary>
        private TurnResult FinishTurnCommon(TurnResult result, CombatContext ctx)
        {
            var psm = PassiveSkillManager.Instance;
            var floorMod = GameLoop.GameManager.Instance?.ActiveModifier;

            // 死の宣告チェック（敵スキル由来の即死ダメージ）
            int hpBeforeDeathSentence = playerHP;
            if (ctx.fixedDamageToPlayer >= 999 && enemyHP > 0 && !LethalParry.InvincibleThisTurn)
            {
                if (ctx.painkillerArmedThisTurn && playerHP > 0)
                {
                    playerHP = 1;
                    GameLoop.LastStand.RecordExternalRevival(GameLoop.LastStand.RevivalKind.Painkiller, playerMaxHP, 1, playerMaxHP);
                }
                else playerHP = 0;
            }

            // コンテキストにHP同期
            SyncHPToContext(ctx);
            ctx.enemyMaxHP = currentEnemy.maxHP;

            if (hpBeforeDeathSentence > 0 && playerHP <= 0 && ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP))
                enemyHP = ctx.enemyCurrentHP;

            // ラストスタンド: **combatLethalThisTurn の確定より前**。 ここを後ろへ動かすと
            //   「致死が確定した後で HP を戻す」形になり、 蘇生禁止の判定と噛み合わない。
            TryLastStandRevive(ctx);
            CheckPostPlayerHpLoss(ctx);

            // 戦闘ダメージ（メイン/固定/scratch/死の宣告）でこのターンに致死へ至ったか。
            // これ以降のターン終了回復(活力/継続回復/剣鎧等)で蘇生させないための確定フラグ。
            // 天命/深淵は被ダメを上限化してHPを1〜2残すため（HP=0にならず）ここでは false。
            bool combatLethalThisTurn = playerHP <= 0;

            // ターン終了トリガー
            psm.FireTrigger(PassiveSkillTrigger.OnTurnEnd);
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnTurnEnd);

            // 盾〈黎明〉の削りを 2 体目にも同じ量だけ入れる (主攻撃の写しと同じ扱い・2 体目の HP ≤ 1 体目の不変条件を保つ)
            if (ctx.accumulatedValues.TryGetValue(ItemSystem.PassiveSkills.Effects.Daybreak.DealtKey, out float dbDealt))
            {
                ctx.accumulatedValues.Remove(ItemSystem.PassiveSkills.Effects.Daybreak.DealtKey);
                if (secondaryEnemy != null && secondaryHP > 0 && dbDealt > 0f)
                {
                    secondaryHP = Math.Max(0, secondaryHP - (int)dbDealt);
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[黎明] 2体目 {secondaryEnemy.displayName} にも −{(int)dbDealt} (HP {secondaryHP})");
                }
            }

            // 端子の撃破のボーナス (#117): ターン終了の削り (〈絞り出し〉〈百断〉など・ctx の HP を直接減らす) で倒れたか。
            //   段の移行 (SwapEnemy) が敵の HP を次の形態へ戻す前に見る。
            SettleTerminalKillBonus(Math.Min(enemyHP, ctx.enemyCurrentHP), final: false);

            // ヴェスカ連戦: 敵パッシブが予約した SwapEnemy を perspective 復帰後に実行
            if (!string.IsNullOrEmpty(ctx.pendingEnemySwapId))
            {
                string swapId = ctx.pendingEnemySwapId;
                string swapLabel = ctx.pendingEnemySwapLabel;
                ctx.pendingEnemySwapId = null;
                ctx.pendingEnemySwapLabel = null;
                SwapEnemy(swapId, swapLabel);   // 計測は SwapEnemy 内で一元化
                // 敵HP は SwapEnemy で新形態の MaxHP に再設定済み。
                // 戦闘継続のため enemyHP <= 0 判定を回避する目的で SyncHP しなおす
                SyncHPFromContext(ctx);
            }

            // (〈不完全な修復〉の充電半減は 2026-09-14 に撤去。 Optimal 方策は充電を
            //   リロールにしか使っておらず、 半減しても毎ターン 1 回は回せるので効かなかった。
            //   罰は回復量へ移した ── GateFlaws.ApplyRepairPenalty / HealPlayer。)

            // ターン終了系時限効果（中毒等。適用のみ、消費は戦闘終了時）
            EventSystem.TimedEffects.TimedEffectManager.OnTurnEnd(
                ctx, GameLoop.GameManager.Instance?.Run, this);

            // 名前付き固有パッシブ（ターン終了時系。現状は該当なし、フック確保のため呼び出し）
            ItemSystem.PassiveItems.PassiveItemManager.OnTurnEnd(
                ctx, GameLoop.GameManager.Instance?.Run, this);

            // 〈不完全な修復〉(門・2026-09-14): 縁の直っていない身体は長く保たない。
            //   **軽減不可・毎ターン終了時**。 回復半減だけでは 1.3pt しか効かず
            //   (最終戦は回復薬で支える構造ではない)、 時間を軸にした罰へ差し替えた。
            {
                var drainRun = GameLoop.GameManager.Instance?.Run;
                int drain = GameLoop.GateFlaws.RepairDrainAmount(drainRun, playerMaxHP);
                if (drain > 0 && playerHP > 0 && enemyHP > 0 && !LethalParry.InvincibleThisTurn)
                {
                    int minHp = ctx.painkillerArmedThisTurn ? 1 : 0;
                    if (minHp == 1 && playerHP - drain <= 0)
                        GameLoop.LastStand.RecordExternalRevival(GameLoop.LastStand.RevivalKind.Painkiller, playerMaxHP, 1, playerMaxHP);
                    playerHP = Math.Max(minHp, playerHP - drain);
                    ctx.playerCurrentHP = playerHP;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[不完全な修復] 身体が保たない -{drain} (HP: {playerHP}/{playerMaxHP})");
                }
            }

            // フロアデバフ: 毎ターン自傷（6層 深淵の洗礼: -1）
            if (floorMod != null && floorMod.perTurnSelfDamage > 0 && playerHP > 0 && enemyHP > 0 && !LethalParry.InvincibleThisTurn)
            {
                int dmg = floorMod.perTurnSelfDamage;
                int minHp = ctx.painkillerArmedThisTurn ? 1 : 0;
                if (minHp == 1 && playerHP - dmg <= 0)
                    GameLoop.LastStand.RecordExternalRevival(GameLoop.LastStand.RevivalKind.Painkiller, playerMaxHP, 1, playerMaxHP);
                playerHP = Math.Max(minHp, playerHP - dmg);
                ctx.playerCurrentHP = playerHP;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] フロアデバフ: 自傷-{dmg} (HP: {playerHP}/{playerMaxHP})");
            }

            // ターン終了スキルによるHP変動をCombatManagerに反映（剣鎧等）
            SyncHPFromContext(ctx);
            if (!combatLethalThisTurn)
            {
                if (playerHP <= 0 && ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP))
                    enemyHP = ctx.enemyCurrentHP;
                if (playerHP <= 0)
                    TryLastStandRevive(ctx);
                CheckPostPlayerHpLoss(ctx);
            }
            // ボスのダウン (2026-11-13): このターンに割った目盛りを数える (ターン終了時の削りを拾った後・段の交代の後 = 新しい段は満タンなので数えない)
            NoteBossDownTurnEnd();

            // 消費: シールド残ターン減算（-1=無制限 / 0で失効）
            if (ctx.consShieldExpireTurn > 0)
            {
                ctx.consShieldExpireTurn--;
                if (ctx.consShieldExpireTurn == 0)
                {
                    ctx.consShield = 0;
                    Debug.Log("[CombatManager] シールド失効");
                }
            }
            // 2026-07-21 消費: 与ダメ倍率 (cons_dmg_*) の残ターン減算
            if (ctx.consDmgMultTurnsLeft > 0)
            {
                ctx.consDmgMultTurnsLeft--;
                if (ctx.consDmgMultTurnsLeft == 0)
                {
                    ctx.consDmgMultPct = 0;
                    Debug.Log("[CombatManager] 与ダメ倍率失効");
                }
            }

            result.playerHPAfter = playerHP;
            result.enemyHPAfter = enemyHP;
            turnLog.Add(result);

            OnTurnEnd?.Invoke(result);
            MetaProgression.Achievements.AchievementService.NoteTurnEnded(result, ctx);

            // ログ出力
            LogTurnResult(result);

            // 戦闘ダメージで致死に至っていたら、ターン終了回復で蘇生していても死亡を確定させる
            // （オーバーキル消失バグの修正：致死ダメージは回復で帳消しにできない）。
            if (combatLethalThisTurn && playerHP > 0)
            {
                if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] 戦闘致死確定: ターン終了回復による蘇生を無効化 (HP {playerHP}→0)");
                playerHP = 0;
                ctx.playerCurrentHP = 0;
                result.playerHPAfter = 0;
                if (turnLog.Count > 0) turnLog[turnLog.Count - 1] = result;
            }

            // 7層ヴェスカ連戦: 敵 HP が 0 なら **戦闘終了より先に**次形態へ移す。
            //   〈連続実験〉は OnTurnEnd でしか発火しないため、 削り切りが OnTurnEnd より前に
            //   起きたターンは段移行が予約されず、 p1〜p3 を倒した時点で「7層クリア」に
            //   なっていた (実測: 完全クリア 197 件のうち 93 件 = 47% が p1〜p3 撃破)。
            //   固定ダメージ・反射など、 敵パッシブを経由しない撃破経路が複数あるため、
            //   パッシブの発火順に頼らずここで確定させる。
            // 端子の撃破のボーナス (#117): このターン最後の確かめ (ターン終了時の効果の削りを SyncHPFromContext で拾った後・次の形態へ移す前)
            SettleTerminalKillBonus(enemyHP, final: true);
            // 賽のパッシブ (ADR-0015): 拾い物 (①が出た)・古銭 (⑧が出て敵を倒した) のゴールド。 次の形態へ移る前に撃破を見る
            DiePassives.OnTurnEnd(GameLoop.GameManager.Instance?.Run, ctx.playerDice, enemyHP <= 0 && playerHP > 0);
            if (enemyHP <= 0 && playerHP > 0) TryAdvanceVescaChain();

            // 2 体戦の締め。 SetSecondaryEnemy の不変条件 (2 体目の HP ≤ 1 体目) が成り立つ限り
            //   2 体目は必ず先に落ちているので、 ここは到達しない。 到達したら不変条件が破れている。
            if (enemyHP <= 0 && secondaryHP > 0)
            {
                Debug.LogWarning($"[2体戦] 不変条件違反: 1体目撃破時に2体目が残 {secondaryHP} ── 強制決着");
                secondaryHP = 0;
            }

            // 2026-06-28: 痛覚遮断剤 (狂戦士スターター): 強化攻撃終了時に戦闘が完了しなかった場合、死亡確定
            // （敵を倒し切って戦闘が完了した場合は生存勝利。ヴェスカ連戦で次形態へ移行し enemyHP > 0 になった場合は未完了として死亡）
            if (ctx.painkillerProcced)
            {
                ctx.painkillerProcced = false;
                if (playerHP > 0 && enemyHP > 0)
                {
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[痛覚遮断剤] 強化攻撃終了・戦闘未完了 → 死亡 (HP {playerHP}→0)");
                    playerHP = 0;
                    ctx.playerCurrentHP = 0;
                    result.playerHPAfter = 0;
                    if (turnLog.Count > 0) turnLog[turnLog.Count - 1] = result;
                }
            }

            // 戦闘終了チェック
            if (playerHP <= 0 || enemyHP <= 0)
            {
                FinishCombat();
            }

            return result;
        }

        /// <summary>解決フェーズ中に積まれた遅延ダメージ (Kw.DamageEnemy) と〈遅効の毒刃〉の処刑判定を敵 HP へ反映する。</summary>
        private void FlushPendingEnemyDamageAndSlowBlade(CombatContext ctx)
        {
            if (ctx == null) return;
            int pendingKw = ItemSystem.PassiveSkills.Keywords.Kw.TakePendingEnemyDamage(ctx);
            if (pendingKw > 0) EnemyDamage.Apply(ref enemyHP, pendingKw, DamageChannel.PostAttackDirect);
            if (enemyHP > 0 && (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.Psn.SlowBladeExecTurnKey) == ctx.currentTurn && ctx.CanExecuteEnemy())
            {
                int sbLine = PoisonCore.SlowBladeKillLine(ctx.EnemyPoison, currentEnemy != null && GameLoop.BossIds.IsBoss(currentEnemy.id));
                if (sbLine >= 0 && enemyHP <= sbLine)
                {
                    int left = ExecuteEnemy(DamageChannel.ExecuteSlowBlade);
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[遅効の毒刃] 劇症後 敵 HP {left} ≤ {sbLine} (毒 {ctx.EnemyPoison}) → 倒す");
                }
            }
        }

        /// <summary>
        /// <summary>7 層ヴェスカの防御層。 正本: docs/GAME.md §13-4。
        ///
        /// 順序は **回避 → シールド吸収**。
        ///   - 〈解析演算〉の回避は **通常・固定・軽減不可を問わず全ダメージを消す**
        ///     （既存のメタ俊敏回避 EnemyDodgesFirstHit と同じ挙動に揃えてある）。
        ///   - シールドは通常ダメージから先に吸い、 余れば固定ダメージも吸う。
        ///     吸収量は反射（返しの盾/不落の城盾）の原資として記録する。
        /// </summary>
        /// <summary>臨界の爆発 1 回のダメージをその場で入れる (ADR-0016・Kw.AddHeat の中から・〈八日目の灰燼〉〈無害灯〉も)。 <paramref name="landed"/> = 敵の防御を通した後の量
        /// (HeatCore.VsDefense・会心と与ダメの池は乗らない。 最終与ダメージ倍率・怠惰・ダウンの ×1.5 は HpLossDiag.Lose が掛ける)。
        /// 遺物 (§15-5) 臨界の「爆発時に敵の現在 HP の N%」も 1 回ごとに足す (現在 HP 比なので自己減衰し、 撃破には届かない)。
        /// ターンの解決中は手元の HP (enemyHP)、 それ以外は ctx の HP を減らす。 戻り値 = この爆発で敵が倒れた。</summary>
        public bool LandBurst(ItemSystem.PassiveSkills.CombatContext ctx, int landed)
        {
            if (CombatPreview.Active)
            {
                if (landed > 0) CombatPreview.OnPreviewBurst?.Invoke(landed);
                return false;
            }
            if (ctx == null || landed <= 0 || !isCombatActive) return false;
            bool resolving = ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.ResolvingKey) > 0;
            int hp = resolving ? enemyHP : ctx.enemyCurrentHP;
            if (hp <= 0) return false;
            // [測定用の物差し 2026-11-10] 入る量だけに掛ける
            int dmg = EnemyDamage.ProbePassive(landed);
            int dealt = EnemyDamage.Apply(ref hp, dmg, DamageChannel.HeatBurst);
            if (CombatDiag.DiagnosticsEnabled) CombatStats.DamageBreakdown[22] += dealt;   // [計装] 臨界の爆発
            if (resolving) enemyHP = hp; else ctx.enemyCurrentHP = hp;
            if (Debug.unityLogger.logEnabled) Debug.Log($"[臨界爆発] {landed} → 敵HP {hp}");
            return hp <= 0;
        }

        /// <summary>保留中の【援護】射撃キューをすべて解決し、ブロック・ドロー・煙幕の副次効果も即座に適用する (OnBattleStart / OnTurnStart / 攻撃命中 / OnTurnEnd 用)。</summary>
        public SupportCore.StepEffects DrainSupportQueue(ItemSystem.PassiveSkills.CombatContext ctx)
        {
            if (CombatPreview.Active) return default;
            var fx = DrainSupportQueueRaw(ctx);
            if (ctx == null) return fx;
            if (fx.blockAdd > 0)
            {
                if (ctx.currentTurn == 0)
                    YachtRoleEffects.AddNextTurn(ctx, YachtRoleEffects.BlockNextKey, fx.blockAdd);
                else
                {
                    ctx.itemBlockBonus += fx.blockAdd;
                    _supportLateBlockThisTurn += fx.blockAdd;
                }
            }
            if (fx.extraDrawNext > 0)
                ItemSystem.PassiveSkills.Effects.Rw.DrawNext(fx.extraDrawNext);
            if (fx.smokeTriggered)
                _supportSmokePendingThisTurn = true;
            return fx;
        }

        /// <summary>保留中の【援護】射撃キューを解決し、敵 HP 減算・混乱ゲージ・発射履歴を反映して副次効果 (<see cref="SupportCore.StepEffects"/>) を返す。
        /// 他軸の OnHit / OnPreDealDamage / OnPostDealDamage は一切発火させない。</summary>
        public SupportCore.StepEffects DrainSupportQueueRaw(ItemSystem.PassiveSkills.CombatContext ctx)
        {
            if (CombatPreview.Active) return default;
            var fx = default(SupportCore.StepEffects);
            if (ctx == null || !isCombatActive) return fx;
            bool resolving = ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.ResolvingKey) > 0;
            // [C4] ResolvingKey == 0 窓 (OnBattleStart / OnTurnEnd) で先行秘宝が ctx.enemyCurrentHP を削った直後に正本を一本化する
            if (!resolving)
            {
                EnemyHpLedger.CtxSync(enemyHP, ctx.enemyCurrentHP);
                enemyHP = ctx.enemyCurrentHP;
            }
            ctx.supportState.enemyDefense = ctx.enemyDefense;
            if (enemyHP <= 0)
            {
                SupportCore.ClearPending(ref ctx.supportState);
                return fx;
            }

            int startSwap = _swapSeq;
            var psm = PassiveSkillManager.Instance;

            while (enemyHP > 0 && _swapSeq == startSwap && string.IsNullOrEmpty(ctx.pendingEnemySwapId))
            {
                ctx.supportState.enemyDefense = ctx.enemyDefense;
                int slitBefore = ctx.supportState.arrowSlitBlockTurn;

                if (!SupportCore.TryPopNextShot(ref ctx.supportState, out var shot, ref fx))
                    break;

                if (ctx.supportState.arrowSlitBlockTurn > slitBefore)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportArrowSlit);
                if (shot.kind == SupportShotKind.HeavyCannon && SupportCore.Has(ctx.supportState.items, SupportItems.SiegeCannon) && shot.ammoConsumed >= SupportCore.SiegeHeavyAmmoNeed)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportSiegeCannon);
                if (shot.pktTag == SupportCore.PktMirror)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportTwinMirror);
                if (shot.isNewLapStart)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportBottomlessQuiver);
                if (shot.pktTag == SupportCore.PktWind)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportFletching);
                if (shot.pktTag == SupportCore.PktSheaf)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportSpareSheaf);
                if (shot.pktTag == SupportCore.PktPan)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportFlashPan);
                if (shot.pktTag == SupportCore.PktMortar)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportTwinMortar);

                // 共通最終口: 測定プローブ → (通常弾のみ外部 finalDamagePct・ボスダウン) → 徒労 (決死は非適用)
                int d = EnemyDamage.ProbePassive(shot.landed);
                if (shot.isFixedDamage)
                {
                    d = MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(d);
                }
                else
                {
                    if (d > 0 && ctx.finalDamagePct != 0)
                        d = (int)((long)d * (100 + ctx.finalDamagePct) / 100);
                    d = MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(d);
                    d = BossDown.ApplyTakenNow(d);
                }

                // ヴェスカ〈解析演算〉回避 (1 ターン最大 1 回の共有判定・回避成功時は着弾カウントを進めない)
                if (d > 0 && RollOrCheckVescaDodgeThisTurn(ctx))
                {
                    if (ctx.supportState.curRem <= 0) ctx.supportState.curChaliceRefunds = 0;
                    var dodgeRec = new SupportShotRecord
                    {
                        kind = shot.kind,
                        turn = ctx.currentTurn,
                        basePower = shot.basePower,
                        damage = shot.damage,
                        landed = 0,
                        hpDealt = 0,
                        ammoConsumed = shot.ammoConsumed,
                        ammoAfter = shot.ammoAfter,
                        isSecondary = shot.isSecondary,
                        piercedShield = shot.piercedShield,
                        isInfiniteLoop = shot.isInfiniteLoop,
                        sourceId = shot.sourceId,
                        packetId = shot.packetId,
                        dodged = true,
                    };
                    ctx.supportShots.Add(dodgeRec);
                    ctx.supportShotsThisTurn.Add(dodgeRec);
                    continue;
                }

                // 敵被ダメ軽減パッシブおよび敵シールド (〈風切りの矢羽根〉の風矢は敵シールドのみ貫通し、軽減パッシブ・天与の盾半減は通す)
                if (d > 0)
                {
                    if (psm != null)
                    {
                        int prevFinal = ctx.finalDamage;
                        bool prevWon = ctx.playerWonRoll, prevLost = ctx.playerLostRoll;
                        ctx.playerWonRoll = true;
                        ctx.playerLostRoll = false;
                        ctx.finalDamage = d;
                        psm.FireEnemyTrigger(PassiveSkillTrigger.OnPreReceiveDamage);
                        d = Math.Max(0, ctx.finalDamage);
                        ctx.finalDamage = prevFinal;
                        ctx.playerWonRoll = prevWon;
                        ctx.playerLostRoll = prevLost;
                    }
                    if (ctx.vescaHalvesDamageThisTurn && d > 0)
                        d = (d + 1) / 2;
                    if (!shot.piercedShield && ctx.vescaShield > 0 && d > 0)
                    {
                        int take = Math.Min(ctx.vescaShield, d);
                        d -= take;
                        ctx.vescaShield -= take;
                        ctx.vescaShieldAbsorbedThisTurn += take;
                    }
                }

                int beforeHp = enemyHP;
                int afterHp = Math.Max(0, beforeHp - d);
                // [C4][H3] 援護射撃は解決中/解決外を問わず 1 発ごとに〈天与の才〉閾値と Lv9〈鋼の皮膚〉を通す (役〈極〉の貫通仕様は Turn 側で独立維持)
                int maxHp = currentEnemy != null ? currentEnemy.maxHP : ctx.enemyMaxHP;
                afterHp = Math.Min(beforeHp, ItemSystem.PassiveSkills.Effects.DivineTalent.ClampToThreshold(ctx, afterHp, maxHp));
                if (afterHp == 0 && !metaLethalSurviveUsed && MetaProgression.MetaDebuffApplicator.EnemySurvivesFirstLethal())
                {
                    afterHp = Math.Min(beforeHp, 1);
                    metaLethalSurviveUsed = true;
                    if (Debug.unityLogger.logEnabled) Debug.Log("[CombatManager] メタデバフ Lv9 鋼の皮膚: 敵が初回致命傷で1HPに踏みとどまった");
                }
                int hpDealt = beforeHp - afterHp;
                enemyHP = afterHp;
                ctx.enemyCurrentHP = resolving ? Math.Max(0, ctx.enemyCurrentHP - hpDealt) : afterHp;
                if (!_inPrimaryMirrorWindow && secondaryEnemy != null && secondaryHP > 0 && hpDealt > 0)
                    secondaryHP = Math.Max(0, secondaryHP - hpDealt);

                HpLossDiag.RecordLoss(DamageChannel.SupportAttack, hpDealt);
                EnemyHpLedger.Land(DamageChannel.SupportAttack, d, hpDealt);

                var rec = new SupportShotRecord
                {
                    kind = shot.kind,
                    turn = ctx.currentTurn,
                    basePower = shot.basePower,
                    damage = shot.damage,
                    landed = d,
                    hpDealt = hpDealt,
                    ammoConsumed = shot.ammoConsumed,
                    ammoAfter = shot.ammoAfter,
                    isSecondary = shot.isSecondary,
                    piercedShield = shot.piercedShield,
                    isInfiniteLoop = shot.isInfiniteLoop,
                    sourceId = shot.sourceId,
                    packetId = shot.packetId,
                    dodged = false,
                };
                ctx.supportShots.Add(rec);
                ctx.supportShotsThisTurn.Add(rec);

                bool spareBefore = ctx.supportState.spareSheafUsedTurn;
                bool smokeBefore = ctx.supportState.smokeUsedTurn;
                bool fletchBefore = ctx.supportState.fletchingActiveTurn;
                bool flashBefore = ctx.supportState.flashPanUsedTurn;
                bool aliveAfter = enemyHP > 0 && _swapSeq == startSwap && string.IsNullOrEmpty(ctx.pendingEnemySwapId);

                SupportCore.CompleteShotLanding(ref ctx.supportState, in shot, d, ref fx, targetAlive: aliveAfter);
                fx.marshalPctDelta = 0;

                if (ctx.supportState.spareSheafUsedTurn && !spareBefore)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportSpareSheaf);
                if (ctx.supportState.smokeUsedTurn && !smokeBefore)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportSmokeBomb);
                if (ctx.supportState.fletchingActiveTurn && !fletchBefore)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportFletching);
                if (ctx.supportState.flashPanUsedTurn && !flashBefore)
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportFlashPan);

                if (!aliveAfter)
                {
                    SupportCore.ClearPending(ref ctx.supportState);
                    break;
                }
            }

            if (fx.bossGaugeAdd > 0)
            {
                AddBossGauge(fx.bossGaugeAdd);
                fx.bossGaugeAdd = 0;
            }
            return fx;
        }

        /// <summary>ヴェスカ〈解析演算〉の回避判定を 1 ターン最大 1 回だけ評価し、援護射撃と主攻撃で結果を共有する。
        /// 援護秘宝未所持 (援護発射ゼロ) のランでは主攻撃時にのみ 1 回呼ばれ、既存の乱数消費順と 100% 一致する。</summary>
        private bool RollOrCheckVescaDodgeThisTurn(ItemSystem.PassiveSkills.CombatContext ctx)
        {
            if (ctx == null) return false;
            if (ctx.vescaDodgedThisTurn) return true;
            if (ctx.vescaDodgeCheckedThisTurn) return false;
            bool preTurnStartTick = ctx.currentTurn > 0 && !_enemyTurnStartFiredThisTurn;
            int effCooldown = preTurnStartTick ? Math.Max(0, ctx.enemyDodgeCooldown - 1) : ctx.enemyDodgeCooldown;
            if (ctx.enemyDodgeChance <= 0f || effCooldown > 0) return false;
            ctx.vescaDodgeCheckedThisTurn = true;
            if (GameLoop.GameRng.Chance(ctx.enemyDodgeChance, "combat.dodge", RngIdx(3)))
            {
                ctx.vescaDodgedThisTurn = true;
                ctx.enemyDodgeCooldown = preTurnStartTick ? 3 : 2;
                return true;
            }
            return false;
        }

        /// <param name="unabsorbable">主攻撃のうちシールドに吸われない量 (〈死相の面頬〉の会心した撃)。</param>
        /// <returns>ヴェスカの〈解析演算〉で回避されたとき true。</returns>
        private bool ApplyVescaDefense(ItemSystem.PassiveSkills.CombatContext ctx,
                                       ref int dealtDmg, ref int dealtFixed, int unabsorbable = 0)
        {
            if (ctx == null) return false;

            // --- 解析演算: 回避 ---
            if ((dealtDmg > 0 || dealtFixed > 0) && RollOrCheckVescaDodgeThisTurn(ctx))
            {
                if (Debug.unityLogger.logEnabled) Debug.Log($"[解析演算] 回避 {ctx.enemyDodgeChance:P0} 成功 — 与ダメ {dealtDmg}+{dealtFixed} を無効化"
                        + " (次ターンは回避不能)");
                EnemyHpLedger.NoteVescaDefense(0, dealtDmg, dealtFixed);   // [計装] 回避で消えた量
                dealtDmg = 0; dealtFixed = 0;
                return true; // 回避したのでシールドは減らない
            }

            // --- 天与の盾: このターンの与ダメは半分 ---
            //   完全無効だと攻撃端子が死に札になり、 ターンごと消えるのと変わらなかった。
            //   半減なら「それでも押し切る」判断が残る。 端数は切り上げ (0 にはしない)。
            if (ctx.vescaHalvesDamageThisTurn && (dealtDmg > 0 || dealtFixed > 0))
            {
                int beforeDmg = dealtDmg, beforeFixed = dealtFixed;
                dealtDmg   = (dealtDmg   + 1) / 2;
                dealtFixed = (dealtFixed + 1) / 2;
                EnemyHpLedger.NoteVescaDefense(1, beforeDmg - dealtDmg, beforeFixed - dealtFixed);   // [計装] 半減で消えた量
                if (Debug.unityLogger.logEnabled) Debug.Log($"[天与の盾] 与ダメ {beforeDmg}+{beforeFixed} → {dealtDmg}+{dealtFixed} (半減)");
            }

            // --- シールド吸収 ---
            if (ctx.vescaShield <= 0) return false;
            int absorbed = 0;
            int take = Math.Min(ctx.vescaShield, Math.Max(0, dealtDmg - unabsorbable));
            dealtDmg -= take; ctx.vescaShield -= take; absorbed += take;
            if (ctx.vescaShield > 0 && dealtFixed > 0)
            {
                int takeF = Math.Min(ctx.vescaShield, dealtFixed);
                dealtFixed -= takeF; ctx.vescaShield -= takeF; absorbed += takeF;
            }
            EnemyHpLedger.NoteVescaDefense(2, take, absorbed - take);   // [計装] シールドに吸われた量 (主攻撃 / 固定ダメ枠)
            if (absorbed > 0)
            {
                ctx.vescaShieldAbsorbedThisTurn += absorbed;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[ヴェスカ] シールドが {absorbed} 吸収 (残 {ctx.vescaShield})");
            }
            return false;
        }

        /// <summary>7 層ヴェスカの攻撃時効果。 敵攻撃の解決直後に呼ぶ。 正本: docs/GAME.md §13-4。
        ///   - 〈裂傷の刃心/殺戮〉大出血の付与。 **解除不可・減衰しない・4 連戦を跨ぐ**ため、
        ///     実際の毎ターンダメージは RelicScholar の OnTurnStart 側で処理する。
        ///   - 〈天与の剣〉最大 HP の削り。
        ///   - 〈処刑人の烙印〉攻撃終了時に HP が最大の 20% 以下なら 9999 の軽減不可ダメージ。
        /// </summary>
        private void ApplyVescaOnHitEffects(ItemSystem.PassiveSkills.CombatContext ctx, int takenApplied)
        {
            if (ctx == null) return;

            // **付随する新規状態異常は「実際に通ったか」で判定する**。
            //   パリィ廃止 (ADR-0010) 前は PERFECT の受け流しを別枠で見ていたが、
            //   役の〈大階〉〈相殺〉は被ダメを 0 にするので takenApplied == 0 で自然に弾かれる。
            //   既に溜まったスタックの tick と〈裂け目〉の自壊は通常どおり進む。
            if (ctx.vescaBleedOnHit > 0 && takenApplied > 0)
            {
                ctx.massiveBleedStacks += ctx.vescaBleedOnHit;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[大出血] +{ctx.vescaBleedOnHit} (計 {ctx.massiveBleedStacks}・解除不可/減衰なし)");
            }

            if (ctx.vescaMaxHpBiteOnHit > 0 && takenApplied > 0)
            {
                int bite = ctx.vescaMaxHpBiteOnHit;
                playerMaxHP = Math.Max(1, playerMaxHP - bite);
                playerHP = Math.Min(playerHP, playerMaxHP);
                ctx.playerMaxHP = playerMaxHP;
                ctx.playerCurrentHP = playerHP;
                var run = GameLoop.GameManager.Instance?.Run;
                if (run != null) { run.playerMaxHP = playerMaxHP; run.playerHP = playerHP; }
                if (Debug.unityLogger.logEnabled) Debug.Log($"[天与の剣] 最大HP -{bite} → {playerMaxHP}");
            }

            // 処刑は「攻撃終了時」判定なので、 このターンに被弾していなくても閾値を割っていれば発動する。
            if (ctx.vescaExecuteArmed && playerHP > 0
                && CombatRules.ExecuteKills(playerHP, playerMaxHP))
            {
                if (Debug.unityLogger.logEnabled) Debug.Log($"[処刑人の烙印] HP {playerHP}/{playerMaxHP} が 20% 以下 — 9999 の軽減不可ダメージ");
                playerHP = ctx.painkillerArmedThisTurn ? 1 : 0;
                ctx.playerCurrentHP = playerHP;
                ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP);
                // 通常被ダメと区別する (§13-3 の死因診断は「総被ダメに占める支配率」で本命レバーを選ぶため、
                // 処刑を Normal に混ぜると敵攻撃値のレバーへ誤誘導される)
                if (playerHP <= 0) ctx.lastDamageCause = ItemSystem.PassiveSkills.DeathCause.Other;
            }
        }

        /// ADR-0009 相互攻撃パイプライン（8段ターン構造）。ExecuteTurn の本体。
        /// ロール勝負は存在せず (旧ロール勝負の経路は 2026-10-29 に削除)、毎ターン
        /// 自攻撃(武器+攻撃端子出目) → 敵攻撃(基礎×段階倍率+β×ロール − ブロック) を解決する。
        /// 勝敗トリガーは「収支」(与ダメ−被ダメ) に再定義され**解決後**に発火する。
        ///
        /// 充電は端子で溜めて振り直しで払う (accumulatedValues["mutualCharge"] は獲得の記録)。
        /// ADR-0009 柱5 の「ターン開始時の消費と停電」は 2026-11-04 に廃止 (GAME.md §24)。
        ///   - ボス固有機構: コントラタック (5 層裏ボスのレイピア) は移植済み。 サドンデス (灰燼の烙印) と妙覚は機構ごと廃止。
        ///   - ProcessPostRoll は勝敗を決めない (出目の比較と引き分けの振り直しは 2026-11-12 #112 で削除)。
        ///     playerWonRoll は攻撃の計算の直前 (自攻撃 = true) と収支の確定後に書く。
        /// </summary>
        private TurnResult ExecuteTurnMutual()
        {
            // 方策 (BOT) で決める経路: 判断の所で止まらずに最後まで回す (_interactiveTurn = false なら一度も yield しない)。
            var steps = ExecuteTurnMutualSteps();
            while (steps.MoveNext()) { }
            return _stepResult;
        }

        /// <summary>1 ターンの本体。 人が操作するとき (<see cref="BeginInteractiveTurn"/>) だけ、 リロールと配線の判断の所で止まる。
        /// 止まる位置は方策を呼んでいた位置と同じなので、 乱数を引く順番は方策の経路と変わらない。 結果は <see cref="_stepResult"/>。</summary>
        private IEnumerator<TurnPause> ExecuteTurnMutualSteps()
        {
            var psm = PassiveSkillManager.Instance;
            var ctx = psm.Context;

            // 偽の商人: 規定ターン数を終えても未決着なら逃走 (旧法と同一)
            if (fleeAfterTurns > 0 && ctx != null && ctx.currentTurn >= fleeAfterTurns
                && playerHP > 0 && enemyHP > 0)
            {
                if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] 偽の商人: {fleeAfterTurns}ターン経過 → 逃走（戦闘強制終了）");
                FinishCombat();
                _stepResult = new TurnResult
                {
                    turnNumber = ctx.currentTurn,
                    playerWon = false,
                    isDraw = false,
                    playerHPAfter = playerHP,
                    enemyHPAfter = enemyHP,
                };
                yield break;
            }

            // --- 0. ターン開始処理 ---
            // ここからターンの最後の HP 同期までは、 品が入れる敵へのダメージを預かる (Kw.DamageEnemy)。
            _inPrimaryMirrorWindow = false;
            _supportSmokePendingThisTurn = false;
            _enemyTurnStartFiredThisTurn = false;
            _supportLateBlockThisTurn = 0;
            _secondaryAtkThisTurn = 0;
            _twinStrikeThisTurn = false;
            TurnStartVescaPrevEnemy = null;
            TurnStartVescaPrevHp = 0;
            TurnStartVescaPrevMaxHp = 0;
            if (ctx != null) ctx.accumulatedValues[ItemSystem.PassiveSkills.Keywords.Kw.ResolvingKey] = 1;
            if (ComboAttribution.Recording) ComboAttribution.BeginTurn();
            psm.BeginTurn();
            if (ctx != null) ctx.supportState.weaponAtk = playerAttackPower;
            ApplyGateTurnStart(ctx, GameLoop.GameManager.Instance?.Run);
            LethalParry.BeginTurn(GameLoop.GameManager.Instance?.Run?.lethalParrySuccessCount ?? 0);
            GameLoop.Consumables.ApplyRapierRelease(ctx);   // 〈シュヴァリエのレイピア〉を解いた次のターン: 攻撃は会心確定 (BeginNewTurn が戻した後に立てる)
            BeginBossDownTurn(ctx);   // ボスのダウン (2026-11-13): 待っているダウンがあれば、 このターンは行動不能・受けるダメージ ×1.5 (ターン番号を進めた後・敵が振る前)
            DrawTerminalHand(ctx);   // 端子の山札 (ADR-0014): 5 枚引く (振り直しの判断より前 ── 手札を見て振り直すか決められる)
            if (ctx != null && _deck != null)
            {
                int gBoon = GameLoop.GameManager.Instance?.Run?.gateBoon ?? 0;
                if (GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindDeck && _deck.permanent.Count > 0)
                {
                    int add = _deck.permanent.Count * GameLoop.GateBoons.DeckPermAdd(GameLoop.GateBoons.RelicTier(gBoon));
                    ctx.mutualAttackBonus += add;
                    ctx.itemBlockBonus += add;
                    if (ComboAttribution.Recording && add > 0) ComboAttribution.NoteTurnBaseAll("", "門の調律", false, add);
                }
            }

            // 装備維持費 (2026-08-15): **所持パッシブ 10 個につき充電 1** を毎ターン消費する。
            //   §7-3 の仕様として決まっていたが実装されていなかった。
            //   狙い: 充電の収支が 1ターン 収入 4.04 / 支出 1.69 と**2.4 倍余っており**、
            //   余剰 2.35 は戦闘終了時に捨てられていた。 リロールが安いのではなく
            //   **使い道が無い**のが実態で、 結果として〈極〉を狙う刻みリロールが実質無料だった。
            //   ビルドが太るほど維持費が増えるので、 極を連発する厚いビルドほど原資が減る。
            //   **払えなければあるだけ払う**（罰は与えない）。 上限を割ることによる
            //   過充電型パッシブの失効が、 それ自体の重みになる。
            {
                // [凍結 2026-08-15] 10 個につき 1 は重すぎた ── 踏み倒し 35.8%、
                //   7層クリア 25.1% → 16.2% (−8.9pt) に対し 極は 12.7 → 8.06 回/ラン (−37%) のみ。
                //   極はリロール量に線形にしか反応しないので、 経済で殴っても届かない。
                //   PassiveUpkeepPer を 0 以外に戻せば復活する。
                const int PassiveUpkeepPer = 0;
                var upRun = GameLoop.GameManager.Instance?.Run;
                int owned = upRun?.ownedPassiveItems?.Count ?? 0;
                int upkeep = PassiveUpkeepPer > 0 ? owned / PassiveUpkeepPer : 0;
                if (upkeep > 0 && ctx != null)
                {
                    int pay = Math.Min(upkeep, ctx.GetCharge());
                    if (pay > 0) ctx.ConsumeCharge(pay);
                    CombatStats.PassiveUpkeepPaid += pay;
                    CombatStats.PassiveUpkeepDue  += upkeep;
                }
            }
            // ラン累計の戦闘ターンを数える (実績・記録。 旧〈最後の審判〉の刻限は 2026-11-22 に撤去)。
            CountRunCombatTurn();
            // 刻限の死にもラストスタンドは効く。 ここを飛ばすと「ターン開始で死んだ時だけ
            //   蘇生しない」という、 死因でしか区別できない不整合になる。
            TryLastStandRevive(ctx);
            if (playerHP <= 0)
            {
                // 刻限で力尽きた。 強制決着と同じ経路で閉じる (放置すると戦闘が続く)。
                if (ctx != null) ctx.playerCurrentHP = 0;
                FinishCombat();
                _stepResult = new TurnResult
                {
                    turnNumber = ctx != null ? ctx.currentTurn : 0,
                    playerWon = false,
                    isDraw = false,
                    playerHPAfter = 0,
                };
                yield break;
            }

            // 安全弁: 300T 超で強制決着 (旧法と同一)
            const int kHardTurnCap = 300;
            if (ctx != null && ctx.currentTurn > kHardTurnCap)
            {
                Debug.LogWarning($"[CombatManager] 戦闘ターン上限超過 ({ctx.currentTurn} > {kHardTurnCap}) — 強制決着（プレイヤー敗北）");
                playerHP = 0;
                ctx.playerCurrentHP = 0;
                FinishCombat();
                _stepResult = new TurnResult
                {
                    turnNumber = ctx.currentTurn,
                    playerWon = false,
                    isDraw = false,
                    playerHPAfter = 0,
                    enemyHPAfter = enemyHP,
                };
                yield break;
            }

            // 消費アイテム持続効果の毎ターン再適用 + 死因タグリセット (旧法と同一)
            if (ctx != null)
            {
                // 整備パネル〈装甲〉: 被ダメージ −1/段 (防御の後に引く・逓減を受けない・2026-11-10)
                ctx.playerFlatDamageReduction += MetaProgression.MetaBuffApplicator.GetArmorFlatReduction();
                ctx.lastDamageCause = ItemSystem.PassiveSkills.DeathCause.Normal;
            }

            int hpBeforeTurnStartEnemy = playerHP;
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnTurnStart);
            _enemyTurnStartFiredThisTurn = true;
            SyncHPFromContext(ctx);
            if (hpBeforeTurnStartEnemy > 0 && playerHP <= 0 && ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP))
                ctx.enemyCurrentHP = enemyHP;
            CheckPostPlayerHpLoss(ctx);
            ApplyGuardCycle(ctx);
            // [M8] 敵 OnTurnStart の playerAttackPowerPenalty を援護の武器素攻撃力へ同期 (通常 mutualAttackBonus は混ぜない)
            if (ctx != null) ctx.supportState.weaponAtk = Math.Max(0, playerAttackPower - ctx.playerAttackPowerPenalty);
            // [H1] 援護のターン開始処理はドロー・敵 OnTurnStart・構え周期確定後、かつ敵予告生成前に実行する
            if (ApplySupportTurnStart(ctx, GameLoop.GameManager.Instance?.Run))
                yield break;

            // フロアデバフ: 敵の毎ターンHP回復 (旧法と同一)
            var floorMod = GameLoop.GameManager.Instance?.ActiveModifier;
            if (floorMod != null && floorMod.enemyPerTurnHeal > 0 && enemyHP > 0)
            {
                int heal = ctx.WedgeEnemyGain(Mathf.Min(currentEnemy.maxHP - enemyHP, floorMod.enemyPerTurnHeal));   // 〈血の楔〉(2026-11-20)
                if (heal > 0)
                {
                    enemyHP += heal;
                    ctx.enemyCurrentHP = enemyHP;
                    EnemyHpLedger.NoteHeal(heal); EnemyHpLedger.CtxOverwritten();   // [計装]
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] フロアデバフ: 敵HP+{heal} ({enemyHP}/{currentEnemy.maxHP})");
                }
            }
            // 挑戦カード〈再生〉: 敵が毎ターン最大 HP の N% を回復する。
            if (ctx != null && enemyHP > 0)
            {
                int eMax = Math.Max(1, ctx.enemyMaxHP > 0 ? ctx.enemyMaxHP : currentEnemy.maxHP);
                float regen = MetaProgression.MetaDebuffApplicator.GetEnemyRegenPct();
                if (regen > 0f && enemyHP < eMax)
                {
                    int heal = ctx.WedgeEnemyGain(Math.Min(eMax - enemyHP, Math.Max(1, Mathf.RoundToInt(eMax * regen / 100f))));   // 〈血の楔〉(2026-11-20)・敵を強くする % は四捨五入 (2026-11-22)
                    enemyHP += heal;
                    ctx.enemyCurrentHP = enemyHP;
                    EnemyHpLedger.NoteHeal(heal); EnemyHpLedger.CtxOverwritten();   // [計装]
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[再生] 敵HP+{heal} ({enemyHP}/{eMax})");
                }
            }

            // 2 体戦: このターンに 1 体目が受けた削りを 2 体目へ丸ごと写すための基準点。
            //   **回復の後・ダメージの前**に取る。 差分で採るのは、 通常ダメージ・固定ダメ・出血・
            //   反射・反撃固定ダメと**削る経路が 5 本ある**ため ── 個別に足すと必ずどれかを取り落とす。
            int primaryHpBeforeDamage = enemyHP;
            _inPrimaryMirrorWindow = true;
            int secondaryHpAtTurnStart = secondaryEnemy != null ? secondaryHP : 0;   // [読むための欄・実績〈一網打尽〉]

            int enemyExtraDice = (int)ctx.GetAccumulated("extraDice");
            ctx.accumulatedValues["extraDice"] = 0;
            // [計装] BossCombatTrace 用。 TurnResult には与ダメ/被ダメが無いので自前で持つ。
            int traceAtk = 0, traceBlock = 0, traceThrough = 0;
            int traceEBase = 0, traceERoll = 0; float traceEsc = 1f;
            int traceRaw = 0, traceBonus = 0, traceBossBonus = 0;

            // --- 1. 敵ロール (スタンスなし = ADR-0005 は superseded) ---
            int actualPlayerDiceCount = playerDiceCount;
            int[] enemyDice = RollEnemyAttack(currentEnemy, enemyExtraDice);
            _enemyDiceNow = enemyDice;
            int actualEnemyDiceCount = enemyDice.Length;

            // --- 3. 自ロール ---
            //   出目パーツ (2026-08-17): 値だけでなく **どの面に止まったか** を持ち回る。
            //   以降のロール書き換え (見放された運 / 避雷針 / リロール / レイピア) でも
            //   playerFaceIdx を必ず同期すること ── 忘れると別の面の効果が発火する。
            int[] playerFaceIdx;
            int[] playerDice = RollDice(actualPlayerDiceCount, playerDiceMax, ctx.equippedDiceFaces, out playerFaceIdx);
            CombatStats.NoteFirstRoll(actualPlayerDiceCount, ctx, playerDice);

            // クェシナの怠惰 (挑戦カード IV): 全部の出目 −N (下限 1)。 値を減らすだけで面は変えない (〈打ち直し〉の加算と同じ扱い)
            {
                int sloth = MetaProgression.MetaDebuffApplicator.GetSlothDicePenalty();
                _slothCut = new int[playerDice.Length]; _slothAt = new int[playerDice.Length];      // 役の判定は引く前の目で行う (RoleDice・2026-11-23)
                for (int i = 0; i < playerDice.Length; i++) ApplySlothCut(playerDice, i, sloth);
            }

            // 端子〈打ち直し〉(ADR-0014): 前ターンまでに溜めた分の、 この戦闘中の出目 +N (DrawTerminalHand が置く)。 出目を減らすデバフ (大罪:怠惰) の後に置く。
            {
                int foundry = (int)ctx.GetAccumulated(FoundryBonusKey);
                if (foundry > 0)
                    for (int i = 0; i < playerDice.Length; i++) { playerDice[i] += foundry; _slothAt[i] += foundry; }   // 怠惰の足し戻しの目も一緒にずらす
            }
            ForceVescaDice(ctx, playerDice, null);   // [測定 2026-11-11] ヴェスカ連戦の出目の固定 (既定は触らない)
            ForceRunSpecDice(ctx, playerDice, playerFaceIdx);   // ラン指定の出目の固定 (チュートリアルの「悪い目 → 振り直し」・指定が無ければ触らない)

            // 7層ヴェスカ〈天与の指輪〉: 3 以上の出目をすべて 1〜2 へ再抽選する。
            //   全出目 1 は本数ぶんの手が完全に死に、 その前の「行動不可」と重さが変わらなかった。
            //   再抽選なら低いなりに幅が残り、 どこへ挿すかの判断が生きる。
            if (ctx.playerHighDiceCrushed)
            {
                int crushed = 0;
                for (int i = 0; i < playerDice.Length; i++)
                    if (playerDice[i] >= 3)
                    {
                        playerDice[i] = GameLoop.GameRng.Range(1, 3, "vesca.divineRing", RngIdx(i));
                        ClearSlothCut(i);
                        crushed++;
                    }
                if (Debug.unityLogger.logEnabled) Debug.Log($"[天与の指輪] 3 以上の出目 {crushed} 本を 1〜2 へ再抽選 ({playerDice.Length} 本中)");
            }
            // 7層ヴェスカ〈落雷の避雷針〉: ダイス 1 本 (ランダム) を **そのダイスの最小面**に固定。
            // どの目が潰れるか読めない圧にするためランダム選択 (§13-4)。
            // 2026-08-16: 固定値 1 → 最小面へ。 面パーツ等で面配列が 1 始まりでないダイスに
            //   1 を書き込むと、 **そのダイスが出せない目**を作ってしまう。
            else if (ctx.lightningRodArmed && playerDice.Length > 0)
            {
                int minFace = 1;
                var faces = ctx.equippedDiceFaces;
                if (faces != null && faces.Length > 0)
                {
                    minFace = faces[0];
                    for (int i = 1; i < faces.Length; i++) if (faces[i] < minFace) minFace = faces[i];
                }
                int idx = GameLoop.GameRng.Range(0, playerDice.Length, "combat.lightning", RngIdx(4));
                if (Debug.unityLogger.logEnabled) Debug.Log($"[落雷の避雷針] ダイス{idx + 1} を {playerDice[idx]} → {minFace} (最小面) に固定");
                playerDice[idx] = minFace;
                ClearSlothCut(idx);
                // 上書き系なので面から降ろす (見放された運と同じ扱い)。
                if (playerFaceIdx != null && idx < playerFaceIdx.Length) playerFaceIdx[idx] = -1;
            }

            // --- 4. リロール (ADR-0010: 充電消費・方策注入・何度でも払える限り) ---
            //   **予告を先に組んでから振り直す。** 敵の攻撃値が見えていないと
            //   「何を残すか」を決められず、 完全情報テレグラフ (柱3) の意味が消える。
            //   ここでは敵ダイスの素の合計で予告を作る ── 敵ダイスはこの後変化しないので、
            //   パッシブによる enemyDiceTotal 補正のぶんだけ近似になる。
            // **リロールより前に ctx へ載せる。** リロール方策は
            //   「T1 の面に止まったダイスは振れない」を見て予算を組むので、
            //   後で代入すると方策が前ターンの添字を読む。
            //   RerollPhase は配列を **その場で** 書き換えるので、 参照を先に渡せば同期は保たれる。
            ctx.playerDiceFaceIdx = playerFaceIdx;

            // 敵の攻撃の予告を動かす効果は、 予告を組む前にここで積む (プレイヤー → 敵の順 = 旧 OnPostRoll と同じ順)
            psm.FireTrigger(PassiveSkillTrigger.OnPreRoll);
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnPreRoll);

            var reroll = RerollPhase(ctx, playerDice, enemyDice, playerDiceMax, playerFaceIdx);
            while (reroll.MoveNext()) yield return reroll.Current;

            // ロール時系効果 (出目書き換え系はここまで = LED に見える値が配線に使える値)
            ctx.playerDice = playerDice;
            ctx.enemyDice = enemyDice;
            ctx.playerDiceMax = playerDiceMax;
            EventSystem.TimedEffects.TimedEffectManager.OnRoll(
                ctx, GameLoop.GameManager.Instance?.Run, this);
            ItemSystem.PassiveItems.PassiveItemManager.OnRoll(
                ctx, GameLoop.GameManager.Instance?.Run, this);

            // (旧 メタバフのダイス合計値補正は v6 で廃止。 GetDiceTotalBonus は常に 0 で、 ここで出目を上げるループも関数も 2026-11-12 に外した)

            // パターン系パッシブ (ゾロ目/階段/全相異) + 合計確定
            psm.ProcessPostRoll(playerDice, enemyDice);
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnPostRoll);
            DecideOmniPair(ctx, playerDice);   // 〈万象の賽盆〉(2026-11-21): 出目が決まった所で、 2 個そろいをゾロ目として扱うか (配線の前)

            // --- 2. 予告 (柱3: 完全情報テレグラフ) ---
            // 〈鎮静香〉(§6-5) の遅延を差し引いたターンで段階を引く。 予告にもそのまま出るので、
            // 「何ターン稼いだか」が盤面から読める (完全情報テレグラフ・柱3)。
            int escTurn = EscalationTurn(ctx);
            NoteEscalationForInstability(Escalation.StageOf(escTurn));
            int enemyAtkValue = EnemyAttackTelegraphValue(ctx, ctx.enemyDiceTotal, out int enemyAtkRaw, out int enemyAtkBeforeDefense);   // 式は 1 か所 (振り直しの判断の予告と同じ関数)

            // 2 体戦: 2 体目の攻撃も**配線前に**確定させて予告へ載せる (柱3 完全情報テレグラフ)。
            //   解決時に振ると「見えていない一撃」ができ、 ADR-0009 の思想に正面から反する。
            //   ここで振った値を解決でもそのまま使う (二度振らない)。
            _secondaryAtkThisTurn = 0;
            int secondaryAtkBeforeDefense = 0;
            if (secondaryEnemy != null && secondaryHP > 0)
            {
                var secDiceTele = RollEnemyAttack(secondaryEnemy, 0);
                int secTotalTele = 0;
                for (int i = 0; i < secDiceTele.Length; i++) secTotalTele += secDiceTele[i];
                secondaryAtkBeforeDefense =
                    Math.Max(0, Escalation.EnemyAttackValue(secondaryEnemy, escTurn, secTotalTele, ctx.currentTurn));
                // [M11] ターン開始時〈制圧の煙幕弾〉等による enemyAtkCutPct を 2 体目の予告攻撃にも適用する
                if (ctx.enemyAtkCutPct > 0f)
                    secondaryAtkBeforeDefense = Math.Max(0, Mathf.RoundToInt(secondaryAtkBeforeDefense * (1f - Mathf.Min(1f, ctx.enemyAtkCutPct))));
                _secondaryAtkThisTurn = ApplyPlayerDefense(ctx, secondaryAtkBeforeDefense,
                    GameLoop.GameHooks.EnemyArmorPen(secondaryEnemy.id, secondaryEnemy.armorPen));
            }
            // 挑戦カード〈連撃〉: 単体の敵の攻撃が 2 回になる。 2 回目は 1 回目の N% の威力で、 2 体戦の 2 体目と同じパケット
            //   (予告に載る・ブロックは各パケットから全額引く)。 1 回目は今まで通りなので、 どう配線しても被ダメは減らない。
            _twinStrikeThisTurn = false;
            if (_secondaryAtkThisTurn == 0 && (secondaryEnemy == null || secondaryHP <= 0))
            {
                float twin = MetaProgression.MetaDebuffApplicator.GetTwinStrikePct();
                if (twin > 0f && enemyAtkValue > 0)
                {
                    secondaryAtkBeforeDefense = Mathf.RoundToInt(enemyAtkBeforeDefense * twin / 100f);
                    _secondaryAtkThisTurn = Mathf.RoundToInt(enemyAtkValue * twin / 100f);
                    _twinStrikeThisTurn = _secondaryAtkThisTurn > 0;
                }
            }

            // ボスのダウン (2026-11-13): このターンは攻撃しない。 予告も 0 にする (見えている数字と盤上の結果を揃える・完全情報)。
            //   敵の出目は振ってある (乱数の消費を変えない)。 〈連撃〉の 2 回目も同じ攻撃なので出さない。
            if (_down.downNow)
            {
                enemyAtkValue = 0; enemyAtkBeforeDefense = 0;
                _secondaryAtkThisTurn = 0; secondaryAtkBeforeDefense = 0; _twinStrikeThisTurn = false;
            }

            var tele = new MutualTurnTelegraph
            {
                turn = ctx.currentTurn,
                enemyAttackValue = enemyAtkValue,
                secondaryAttackValue = _secondaryAtkThisTurn,
                escalationStage = Escalation.EffectiveStage(escTurn),
                nextThresholdTurn = Escalation.NextThresholdTurn(escTurn),
                turnsToHeavy = Escalation.TurnsToHeavy(currentEnemy, ctx.currentTurn),
                heavyMul = (currentEnemy?.heavyMul ?? 0f) > 0f ? currentEnemy.heavyMul + MetaProgression.MetaDebuffApplicator.GetHeavyMulBonus() : 0f,   // 挑戦カード: 大技の倍率 +N も予告に出す
                turnsToGuard = Escalation.TurnsToGuard(currentEnemy, ctx.currentTurn),
                enemyDefense = ctx.enemyDefense,
                enemyDice = enemyDice,
                enemyDiceTotal = ctx.enemyDiceTotal,

                // 7層ヴェスカ: 抽選結果を開示する (§6-2 完全情報 / §13-4)。
                // 遺物の攻撃強化は enemyAttackValue に既に含まれる (enemyDiceTotalBonus 経由・β圧縮後)。
                // ここで渡すのは攻撃値に乗らない性質だけ。
                drawnRelics = ctx.vescaDrawnRelics != null ? ctx.vescaDrawnRelics.ToArray() : null,
                enemyShield = ctx.vescaShield,
                enemyShieldReflectRate = ctx.vescaShieldReflectRate,
                enemyDodgeChance = ctx.enemyDodgeChance,
                enemyDamageTakenMul = ctx.enemyDamageTakenMultiplier,
                enemyHalvesDamageThisTurn = ctx.vescaHalvesDamageThisTurn,
                playerAttackPenalty = ctx.playerAttackPowerPenalty,
                playerHighDiceCrushed = ctx.playerHighDiceCrushed,
                playerBlockIgnored = ctx.playerBlockIgnored,
                enemyAttackIgnoresGuard = ctx.enemyAttackIgnoresGuard,
                blazeStacks = ctx.accumulatedValues.TryGetValue(
                        ItemSystem.PassiveSkills.Effects.BlazeBrand.StackKey, out var _bz)
                    ? (int)_bz : 0,
                blazePenalizesBlock = ctx.accumulatedValues.TryGetValue(
                        ItemSystem.PassiveSkills.Effects.BlazeBrand.ActiveKey, out var _bza)
                    && _bza > 0f,
                executeArmed = ctx.vescaExecuteArmed,
                sealedTerminal = -1,   // 旧〈綻び〉(端子の封印) は 2026-11-10 に撤去
            };
            FillDownTelegraph(ref tele);   // ボスのダウン (2026-11-13): 目盛り・次の目盛りの HP・このターンと後に続くダウン (振り直しの仮組みと同じ関数)
            if (ctx.bossId == GameLoop.BossIds.VescaFinal)
                BossDmgDiag.P4Turn(ctx.playerHighDiceCrushed, ctx.vescaExecuteArmed,
                                   ctx.vescaMaxHpBiteOnHit, ctx.vescaDrawnRelics);
            if (IsVescaBossId(ctx.bossId))
                BossDmgDiag.V7Turn(ctx.vescaDrawnRelics);
            if (Debug.unityLogger.logEnabled) Debug.Log($"[相互攻撃] T{tele.turn} 予告: 敵攻撃 {enemyAtkValue} (段階{tele.escalationStage}" +
                      $"{(tele.nextThresholdTurn > 0 ? $"・次段階T{tele.nextThresholdTurn}" : "・最終段階")})" +
                      $" 防御前{enemyAtkBeforeDefense}・自防御{ctx.playerDefense}−削り{ctx.enemyArmorPen}");
            if (tele.drawnRelics != null && tele.drawnRelics.Length > 0)
                if (Debug.unityLogger.logEnabled) Debug.Log($"[予告] 遺物学者: {string.Join(" / ", tele.drawnRelics)}"
                        + (tele.enemyShield > 0 ? $"  シールド{tele.enemyShield}" : "")
                        + (tele.enemyShieldReflectRate > 0f ? $"  反射×{tele.enemyShieldReflectRate:F1}" : "")
                        + (tele.enemyDodgeChance > 0f ? $"  回避{tele.enemyDodgeChance:P0}" : "")
                        + (tele.enemyHalvesDamageThisTurn ? "  【ダメージ半減】" : "")
                        + (tele.executeArmed ? "  【処刑】" : "")
                        + (tele.playerHighDiceCrushed ? "  【出目3以上を再抽選】" : "")
                        + (tele.playerBlockIgnored ? "  【ブロック無効】" : ""));
            if (tele.enemyAttackIgnoresGuard) Debug.Log($"[予告] 狂暴化: 敵の攻撃 {enemyAtkValue} は防御・ブロック・シールド・軽減を通さず HP に入る");

            // --- 5. 配線 ---
            //   端子の山札 (ADR-0014): 場の端子 (常設 + 手札) へ出目を挿す。 結果は TerminalCards.Resolve が 1 か所で計算する。
            //   方策 / 画面が返した挿し方は信用しない ── 規則に合わない挿し方は Resolve が直す (挿さなかった扱い)。
            //   (旧い配線 ── 前ターンの配線の自動適用・1 つ装着の第 4 端子の接続制限 ── は 2026-11-11 に削除。 GAME.md §24)
            if (_deck == null) BeginTerminalDeck();
            TerminalOutcome term;
            {
                var tenv = TerminalEnvNow(ctx, enemyAtkValue);
                int[] slots = null, targets = null, plugRank = null; bool[] keepMarks = null;      // plugRank = 撃の順 (挿した順・null = 場の順・2026-11-25)
                int reboot = ChargeCore.RebootNone; bool overclock = false;      // 充電のコアアクション (人 = 画面 / BOT = 方策・2026-11-21)
                if (_interactiveTurn)
                {
                    _pause.Set(TurnPauseKind.Wiring, playerDice, playerFaceIdx, tele);
                    _pause.board = _deck.board; _pause.terminalEnv = tenv; _pause.terminalState = _deck.state;
                    yield return _pause;
                    slots = _pause.slots; targets = _pause.targets; keepMarks = _pause.keep; reboot = _pause.reboot; overclock = _pause.overclock; plugRank = _pause.plugRank;
                }
                else if (WiringPolicy != null) { var plan = WiringPolicy(playerDice, tele); slots = plan.slots; targets = plan.targets; keepMarks = plan.keep; reboot = plan.reboot ?? ChargeCore.RebootNone; overclock = plan.overclock; plugRank = plan.plugRank; }
                if (slots == null) slots = TerminalWiring.Auto(_deck.board, playerDice, tenv, _deck.state);
                // 〈影写し〉〈火葬の剣〉〈有効活用〉の対象: 人 = 画面で選んだ端子 / BOT = 方策 / どちらも無ければ左端の候補
                term = TerminalCards.Resolve(_deck.board, slots, playerDice, tenv, _deck.state, targets, logAttack: true, reboot: reboot, overclock: overclock, plugRank: plugRank, recordAttr: ComboAttribution.Recording);
                if (ComboAttribution.Recording) ComboAttribution.ImportTerminalAttrs(term.attrEntries);
                _termWanted = (int[])slots.Clone();   // [計装 #106] 直す前の挿し方 (挿したが不発の数え)
                mutualWiring = term.kindOfDie;
                _termOutcome = term;
                // 逆巻きの賽 (ADR-0015): 攻撃に目を 3 つ挿したら段階を 1 つ下げ、 マイナスの段階ならこのターンの与ダメに得を足す
                DiePassives.ApplyRewind(ctx, term, EscalationTurn(ctx));
                // 〈有効活用〉(手札の持ち越しの規則): 捨て札から次のターンの手札に戻す 1 枚。 対象 (targets の値) は捨て札の添字・選ばなければ最後に捨てた 1 枚
                _deck.recallNext = term.recall ? TerminalDeckState.RecallPick(_deck.discard, TerminalWiring.RecallWant(_deck.board, term, targets)) : null;
                // 手札の規則 Pick: 残す印 (挿さなかった手札の端子だけ・人 = 画面 / BOT = 方策)。 Off・All では読まない
                _deck.keepNext.Clear();
                if (TerminalCards.CarryMode == HandCarryMode.Pick && keepMarks != null)
                    _deck.keepNext.AddRange(TerminalDeckState.KeepFromMarks(_deck.board, _deck.permanent.Count, term, keepMarks));
            }

            // 端子の山札: 合計も個数も端子の結果から (出目をそのまま足さない ── 端子ごとに入る量が違う)
            int attackSum = term.attackAdd, blockSum = term.blockAdd, chargeSum = term.chargeAdd;
            if (attackSum > AttackSumMax)      // [計装 2026-11-19] ランの中で最大の攻撃の端子の合計の内訳
            {
                AttackSumMax = attackSum;
                AttackSumMaxInfo = $"T{ctx.currentTurn} 合計 {attackSum} = " + string.Join(" + ", term.attackLog) + $" (目 {string.Join(",", playerDice)}・場 {string.Join("/", _deck.board)})";
            }
            int attackDiceCount = term.attackDice, blockDiceCount = term.blockDice, chargeDiceCount = term.chargeDice;
            // 既存の品が読む「特殊に挿した個数」(MutualKeys.SpecialDiceCount) = 補助の端子に挿した個数
            int specialCount = term.supportDice;
            ApplyTerminalOutcome(ctx, term, ref enemyAtkValue, ref enemyAtkBeforeDefense, ref secondaryAtkBeforeDefense);
            NoteBossGaugeWired(ctx, term, playerDice);   // 混乱ゲージ (2026-11-26): 攻撃に挿した止まった面の数字。 満ちたら撃と敵の攻撃より前に効く
            RaiseTerminalEvents(ctx, term);   // 端子の出来事 (使い捨て・切り直し・残した端子・補助・2026-11-20)。 OnWired の前 (〈灰払いの箒〉の「次の撃」がこのターンの撃になる)
            int _diagAtkRaw = attackSum;
            // 端子調律メタバフ: **接続したダイス 1 本あたり** +N (2026-07-28 に「合計 +N」から変更)。 ブロックの分は FinalBlockSum の中
            int _diagAtkGhost = 0;   // (ゴースト接続は ADR-0011 で廃止)
            attackSum += attackDiceCount * MetaProgression.MetaBuffApplicator.GetAttackTerminalPerDice();
            // ブロックの最終値 (遺物・大罪・端子調律・品のブロック +N・貫きの錐・狂暴化・不完全な転移)。 ジャスト防御の見込み (JustGuardForecast) と同じ関数
            blockSum = FinalBlockSum(ctx, term.blockAdd, blockDiceCount, enemyAtkValue, log: true);
            int itemBlockAtWiring = ctx.itemBlockBonus;   // これより後 (OnWired・攻撃の中の会心・爆発) に品が足したブロックは、 敵の攻撃の前に足す
            _supportLateBlockThisTurn = 0;
            // 充電: **接続ダイスの出目合計**を獲得 (2026-07-28 に「個数」から変更)。
            //   旧: 1 本 = 1 充電。 だが消費側は 雷撃 3 / 火花 1 / 過充電閾値 7 と桁が合わず、
            //       雷撃を毎ターン撃つだけで 5 本中 3 本を充電に固定する必要があった。
            //   山札 (ADR-0014) では、 充電に入る量は端子ごとに違う (〈雷溜め〉は 出目 +2 など)。 chargeSum は端子の結果の合計。
            if (chargeSum > 0) ctx.AddCharge(chargeSum);

            // 剣〈切り返し〉・盾〈城壁〉が読む「守った量」。 **貫通 (playerBlockIgnored) を差し引いた後の値**を渡す
            //   ── 実際に受け止めた分だけを数える。 ここは解決 (step6) より前なので
            //   OnWired / OnPreDealDamage から読める (OnPostRoll は配線より前なので読めない)。
            ctx.blockSumThisTurn = blockSum;

            // --- 5b. 役 (ADR-0010) ---
            //   手札役 / 端子役 / 配線役 を判定し、 方策が「切る」と決めた役だけを適用する。
            //   **1 戦闘 1 役 1 回・発動は任意**。 オーバーロード (タイミング判定) の後継。
            var roleOutcome = ResolveRoles(ctx, playerDice, playerFaceIdx);
            // 端子の「このターンの被ダメージ −N%」は、 役〈守り〉と同じ口で掛ける (掛け合わせる)
            if (term.takenMul < 1f)
                roleOutcome.damageTakenCutPct = Mathf.RoundToInt(100f - (100f - roleOutcome.damageTakenCutPct) * term.takenMul);
            // 次ターンへ持ち越す分 (無料リロール・敵の攻撃減・行動不能) は Apply が nextTurnBuffs へ積み済み。
            // 〈癒し〉: 回復する。 T4 は HP 上限を超えた分をシールドに変える。
            if (roleOutcome.healAmount > 0)
            {
                int missing = Math.Max(0, playerMaxHP - playerHP);
                HealPlayer(roleOutcome.healAmount);
                int over = Math.Max(0, roleOutcome.healAmount - missing);
                if (roleOutcome.healOverflowToShield && over > 0)
                    GainPlayerShield(ctx, over, "役〈癒し〉");
            }
            if (roleOutcome.shieldAmount > 0)
                GainPlayerShield(ctx, roleOutcome.shieldAmount, "役〈外殻〉");
            if (roleOutcome.ignoreEnemyDefense)
                ctx.playerArmorPen += DefenseFormula.IgnoreAll;
            else if (roleOutcome.armorPenBonus > 0)
                ctx.playerArmorPen += roleOutcome.armorPenBonus;
            if (roleOutcome.bossGaugeAdd > 0)
                AddBossGauge(roleOutcome.bossGaugeAdd);

            // 配線結果をパッシブから参照可能に (武器家系の効果などが攻撃端子の本数を読む)
            ctx.accumulatedValues["mutualAttackDiceCount"] = attackDiceCount;
            // 2026-07-29: ブロック本数も記録する。 〈停滞する時間〉が「攻撃0本」ではなく
            // 「守りに寄せたか (攻撃 ≦ ブロック)」で判定できるようにするため。
            // 攻撃に 1 本だけ挿して残りを全部ブロックへ回す ガン守りが、 旧条件では素通りしていた。
            // (〈停滞する時間〉は 2026-11-12 #103 で端子を止める効果に替わり、 もうこの値を読まない。 他のパッシブ・敵〈多頭攻撃〉などが読む)
            ctx.accumulatedValues["mutualBlockDiceCount"] = blockDiceCount;
            // 2026-10-28: 充電・補助の端子の個数と予告の敵攻撃も載せ、 配線を条件にするパッシブ
            //   (剣〈切り返し〉〈不滅の刃〉・盾〈シールドバッシュ〉〈堅守の構え〉〈城壁〉) を OnWired で焚く。
            //   **atkBase の確定より前** ── ここで足した攻撃はこのターンの攻撃に乗る。
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.ChargeDiceCount]  = chargeDiceCount;
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.SpecialDiceCount] = specialCount;
            {
                int atkMax = 0, atkMin = int.MaxValue;
                for (int i = 0; i < playerDice.Length; i++)
                    if (mutualWiring != null && i < mutualWiring.Length && mutualWiring[i] == DiceTerminal.Attack)
                    { if (playerDice[i] > atkMax) atkMax = playerDice[i]; if (playerDice[i] < atkMin) atkMin = playerDice[i]; }
                ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.AttackDiceMin] = atkMin == int.MaxValue ? 0 : atkMin;
                ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.AttackDiceSum] = attackSum;
                ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.AttackDiceMax] = atkMax;
            }
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.EnemyAtk] =
                Math.Max(enemyAtkValue, _secondaryAtkThisTurn);
            // 盾〈黎明〉が読む。 敵の攻撃の解決後に上書きする (行動しなかったら 0 のまま)。
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.EnemyAtkPreDefense] = 0f;
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.HpLossFromEnemy] = 0f;
            ctx.prevTurnEnemyHpLoss = 0;
            ctx.attackCardCount = term != null ? term.attackCardCount : 0;
            psm.FireTrigger(PassiveSkillTrigger.OnWired);

            var result = new TurnResult
            {
                turnNumber = ctx.currentTurn,
                playerDice = playerDice,
                enemyDice = enemyDice,
                playerDiceTotal = ctx.playerDiceTotal,
                enemyDiceTotal = ctx.enemyDiceTotal,
                // [読むための欄・実績] 戦闘の計算には使わない
                escalationStage = Escalation.EffectiveStage(escTurn),
                secondaryHPAtStart = secondaryHpAtTurnStart,
            };

            // --- 6. 解決: プレイヤー攻撃 → 敵攻撃 (自先制・撃破時は敵攻撃なし) ---
            //   atkBase = 武器素火力 + 配線攻撃合計 + パッシブボーナス (ダイス合計加算系の転生先)
            //   ProcessDamage 内の OnPreDealDamage/OnPreReceiveDamage 分岐は playerWonRoll に依存するため、
            //   自攻撃前に true、敵攻撃前に false へ toggle する (収支トリガーは §収支計算 で最終確定)
            ctx.playerWonRoll = true; ctx.playerLostRoll = false;
            // 2026-07-25: 消費 (cons_atk_*) の攻撃バフ。旧モデルでは consDiceRoll=勝敗判定のみだったが、
            // 相互攻撃モデルでは攻撃値に直接加算する。
            int consAtk = ctx.consDiceRoll;
            const int relicAtk = 0;   // (遺物 (§15-5) の攻撃 +N は 2026-11-23 に撤去・計装の欄 [5] / bd[17] の形を保つ)
            // ADR-0016: 攻撃は、 攻撃の端子 1 枚につき 1 回当たる。 1 撃の量 = その端子の出力 + 端子の外の攻撃 (武器の攻撃力・品の攻撃 +N・消耗品・遺物 = 毎回に乗せる)。
            //   端子の出力 = 端子の結果 (TerminalOutcome.attackHits) + 端子調律の 1 本あたり +N。
            //   端子に紐づかない攻撃の加算 (連係・変圧・溜めた攻撃・賽の加算・〈電流〉の②) は最初の 1 撃に入れる。
            int itemAtk = ctx.mutualAttackBonus;   // 品の攻撃 +N (下の出目 +% は足す前に控える ── 出目 +% は端子ごとの 1 撃に入れる)
            var hitBases = _hitBases; hitBases.Clear();
            attackSum += ctx.firstHitAttackBonus;      // 〈引き直しの撃鉄〉: 最初の 1 撃へ (端子に紐づかない加算と同じく下の rest に入る)
            {
                int metaPerDie = MetaProgression.MetaBuffApplicator.GetAttackTerminalPerDice();
                int rest = attackSum;
                for (int h = 0; h < term.attackHits.Count; h++)
                {
                    int v = term.attackHits[h] + term.attackHitDice[h] * metaPerDie;
                    hitBases.Add(v); rest -= v;
                }
                if (hitBases.Count > 0) hitBases[0] += rest;
            }
            // 攻撃に挿した出目への上乗せ率 (2026-11-06・ctx.attackDicePct): 1 撃ごとに、 その端子の出力 × 率 (切り上げ) を足す
            if (ctx.attackDicePct > 0f && attackSum > 0)
            {
                int diceScaled = 0;
                for (int h = 0; h < hitBases.Count; h++)
                {
                    int add = hitBases[h] > 0 ? CombatRules.AttackDiceScaled(hitBases[h], ctx.attackDicePct) : 0;
                    hitBases[h] += add; diceScaled += add;
                    if (ComboAttribution.Recording && add > 0) ComboAttribution.NoteAttackDiceScaled(h, add);
                }
                string prevSkill = ItemSystem.PassiveSkills.CombatContext.CurrentSkillId;
                ItemSystem.PassiveSkills.CombatContext.CurrentSkillId = "攻撃の端子を挿した出目 +%";
                ctx.AddPlayerAttackOrDiceBonus(diceScaled);   // [計装] 品ごとの攻撃 +N の記録 (1 撃の量には上で足した)
                ItemSystem.PassiveSkills.CombatContext.CurrentSkillId = prevSkill;
                ctx.diceDerivedAttack += diceScaled;
            }
            {
                if (ComboAttribution.Recording && consAtk > 0)
                    ComboAttribution.NoteTurnBaseAll(GameLoop.ClassStarter.PainkillerId, ItemDatabase.DisplayNameOf(GameLoop.ClassStarter.PainkillerId), true, consAtk);
                int outside = playerAttackPower + itemAtk + consAtk + relicAtk;
                for (int h = 0; h < hitBases.Count; h++) hitBases[h] += outside;
            }
            // 短剣〈連刃〉: 攻撃の端子 2 枚以上のターン、 最後に追撃を 1 撃 (攻撃 = 武器の攻撃力 × 率・敵の防御を無視・撃ごとの効果は通常の撃と同じ)
            int chainHit = -1;
            {
                int cb = attackDiceCount > 0 ? ItemSystem.PassiveSkills.Effects.ChainBlade.HitBase(ctx, playerAttackPower) : 0;
                if (cb > 0 && hitBases.Count >= ItemSystem.PassiveSkills.Effects.ChainBlade.NeedTerminals) { hitBases.Add(cb); chainHit = hitBases.Count - 1; WeaponChainFired++; }
            }
            // atkBase = 1 撃ずつの合計 (画面・計装が読む)。 1 撃ずつの量は hitBases
            int atkBase = SumInts(hitBases);

            // 攻撃端子への配線が 0 本なら、**このターンは攻撃を行わない** (2026-07-28)。
            //   意図: 端子への配線を「威力を足す作業」ではなく **攻撃するかどうかの宣言** にする。
            //   「このターンは殴らない」が明確な選択になり、 §6-2 のジレンマがターン単位で立つ。
            //
            //   止めるもの: 武器の素火力・パッシブの攻撃ボーナス・消費アイテムの加算・**追撃**。
            //   止めないもの: 固定ダメージ枠 (fixedDamageToEnemy)。
            //     反撃・出血・毒は「自分が攻撃したこと」と独立に成立する別チャネル。
            bool skipAttack = attackDiceCount <= 0 || _fleeRequested;
            if (_fleeRequested)
            {
                // 逃げるターン: こちらの攻撃は発生しない (素火力・パッシブ・追撃・固定ダメの枠も捨てる)。
                ctx.fixedDamageToEnemy = 0;
                Debug.Log("[逃げる] このターンは攻撃しない ── 敵の予告攻撃をブロックで受けて離脱する");
            }
            if (skipAttack)
            {
                if (atkBase > 0 || ctx.pursuitDamage > 0)
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[配線] 攻撃端子が空 → **攻撃を行わない** "
                            + $"(素火力{playerAttackPower} 込み {atkBase} / 追撃 {ctx.pursuitDamage} を破棄)");
                atkBase = 0;
                hitBases.Clear();
                ctx.attackCardCount = 0;
                ctx.pursuitDamage = 0;
            }
            // 7層ヴェスカ〈麻痺毒の小瓶〉・敵〈罠師〉〈呪縛〉: このターンのプレイヤー攻撃力を減算 (0 で床)。
            // 武器 attackPower は LEG でも 4〜8 なので実効は「武器素火力を消す」。 配線出目の分は残る。
            //   ADR-0016: 1 撃ごとに引く (攻撃 +N が 1 撃ごとに乗るのと同じ向き)。
            if (ctx.playerAttackPowerPenalty > 0)
            {
                int before = atkBase;
                for (int h = 0; h < hitBases.Count; h++) hitBases[h] = Math.Max(0, hitBases[h] - ctx.playerAttackPowerPenalty);
                atkBase = SumInts(hitBases);
                if (Debug.unityLogger.logEnabled) Debug.Log($"[攻撃力の減算] 攻撃力 {before} → {atkBase} (-{ctx.playerAttackPowerPenalty}, 0で床)");
            }
            // 〈不完全な起動〉(門を不完全に起動した罰・2026-09-14)。
            //   回路が繋がりきらず出力が出ない。 **atkBase への割合**で掛ける ──
            //   攻撃端子の合計だけに掛けると梃子が弱すぎた (atkBase 60 のうち端子は 17 で、
            //   端子 25% カットでも atkBase は 7% しか減らない)。
            //   NPC 帯同と同じ位置・同じ形 (フラット減算の後・臨界爆発の前)。
            //   ブロックには掛けない (掛けると〈不完全な転移〉と軸が重なる)。
            if (atkBase > 0)
            {
                var igRun = GameLoop.GameManager.Instance?.Run;
                int beforeIg = atkBase;
                for (int h = 0; h < hitBases.Count; h++) hitBases[h] = GameLoop.GateFlaws.ApplyIgnitionCut(igRun, hitBases[h]);
                atkBase = SumInts(hitBases);
                if (atkBase != beforeIg)
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[不完全な起動] 出力不足 atkBase {beforeIg} → {atkBase}");
            }

            // (臨界の爆発は閾値に届いたその場でダメージを出す ── ADR-0016・LandBurst。 旧: ここで次の攻撃の固定ダメの枠へ入れていた)
            // 品がここまでに預けた敵へのダメージは、 この攻撃の固定ダメ枠で通す (Kw.DamageEnemy)。
            ctx.fixedDamageToEnemy += ItemSystem.PassiveSkills.Keywords.Kw.TakePendingEnemyDamage(ctx);
            // [診断] この呼び出しだけが「プレイヤー勝利の主攻撃」。 段別計測はここでのみ積む。
            CombatStats.DiagWinAttack = CombatDiag.DiagnosticsEnabled;
            // ADR-0016: 攻撃の端子 1 枚につき 1 撃。 会心の判定・OnPreDealDamage / OnPostDealDamage (「攻撃が通るたび」)・敵の防御・
            //   ApplyWinDamageModifiers は 1 撃ごとに起きる。 攻撃しないターンも 1 回だけ通す (固定ダメの枠を取り出すため・主攻撃は下で 0)。
            //   2 撃目以降は 1 撃目の前の値から通す (2026-11-19 監査で見つけた漏れ: ProcessDamage の OnPreDealDamage と ApplyWinDamageModifiers は
            //   与ダメの池・会心倍率・会心率を ctx の上で足すので、 戻さずに次の撃を通すと同じ % が重ねて足され、 安全装置 ② (池は 1 回だけ) が抜ける)
            float hitPool = ctx.outgoingDamageMultiplier, hitCritMul = ctx.criticalMultiplier, hitCritAdd = ctx.critRatePctAdd;
            float afterPool = hitPool, afterCritMul = hitCritMul, afterCritAdd = hitCritAdd;
            int lbStage = GameLoop.GameManager.Instance?.Run?.limitBreakStage ?? 0;
            int dealtDmg = 0, dealtFixed = 0; bool isCrit = false;
            var hitDealt = _hitDealt; hitDealt.Clear(); var hitCrit = _hitCrit; hitCrit.Clear(); var hitReboot = _hitReboot; hitReboot.Clear();
            var hitFocus = _hitFocus; hitFocus.Clear(); var hitSpent = _hitSpent; hitSpent.Clear(); var hitRenki = _hitRenki; hitRenki.Clear();   // 撃ごとの集中会心・使った【練気】・会心で +1 した後の【練気】(〈死相の面頬〉〈白濁の義眼〉が読む・2026-11-23)
            int nHits = Math.Max(1, hitBases.Count);
            ctx.hitCount = hitBases.Count;   // 撃ごとの品が読む (攻撃しないターンは 0 ── 下の 1 回は固定ダメの枠を取り出すだけ)
            //   〈必殺の照準器〉(CritCore・2026-11-23): 攻撃の端子が 1 枚だけのターン、 その撃が集中会心なら同じ撃をもう 1 回発火する (1 ターン 1 回・会心は実際の会心率で振る・
            //   もう一度集中にならない・【練気】を使わない・会心倍率 +(0.50 ＋ 元の撃で使った【練気】× 0.25))
            bool sniper = hitBases.Count == 1 && GameLoop.GameManager.Instance?.Run?.OwnsPassive(GameLoop.ItemIds.CritSniper) == true;
            bool refire = false; int sniperSpent = 0;
            //   〈無銘の剣舞譜〉(2026-11-25 作者の決定): 毎ターン全部の撃が会心確定・敵の防御を無視・同じ撃がもう 1 回 (同じ撃をすぐもう 1 回・会心は振り直す)。
            //   (〈防人の軍標〉の「もう 1 回」は 2026-11-25 に撤去。 道はこの品だけが使う)
            //   shortcut: 〈必殺の照準器〉がもう 1 回発火した撃には重ねない (照準器は攻撃の端子 1 枚のターンだけ)
            bool bladeDance = hitBases.Count > 0 && ItemSystem.PassiveSkills.Effects.BladeDance.Held(GameLoop.GameManager.Instance?.Run), echoing = false;
            bool echoAll = bladeDance;
            for (int h = 0; h < nHits; h++)
            {
                bool isReb = h < hitBases.Count && h < term.attackHitDice.Count && term.attackHitDice[h] == 0 && !refire && !echoing;
                bool comboHit = !skipAttack && h < hitBases.Count && ComboAttribution.Recording;
                if (comboHit)
                {
                    bool isHolo = h < term.attackHitDice.Count && term.attackHitDice[h] == 0 && !refire;
                    string termId = h == chainHit ? "連刃" : (h < term.attackHitIds.Count ? term.attackHitIds[h] : "");
                    ComboAttribution.BeginHit(hitDealt.Count, h, h == chainHit, isHolo, termId);
                }
                ctx.hitIndex = h; ctx.forceCritThisHit = false; ctx.critSkipRoll = false; ctx.isRefireHit = refire; ctx.isRebootHit = isReb; ctx.hitCritRateMulAdd = 0f; ctx.hitIsFocused = false; ctx.hitFocusSpentRenki = 0; ctx.hitFinalDamagePct = 0; ctx.hitOutgoingPct = 0; ctx.hitIgnoreDefense = h == chainHit; ctx.hitArmorPen = 0;   // 撃ごとの値 (〈抜き打ちの作法〉〈加重の拳套〉・〈連刃〉の追撃は防御を無視)
                ctx.hitFaceMax = CritCore.HitFaceMax(term, playerDice, h);   // 〈狙い目の刻み〉が読む
                int rewindPct = (int)ctx.GetAccumulated(DiePassives.RewindFinalPctKey);
                ctx.hitFinalDamagePct += rewindPct;   // 逆巻きの賽: マイナスの段階の得 (このターン・最終与ダメージ)
                if (comboHit && rewindPct > 0)
                    ComboAttribution.NoteHitFinalPct(GameLoop.DieIds.Rewind, ItemDatabase.DisplayNameOf(GameLoop.DieIds.Rewind), true, rewindPct);
                if (bladeDance && h < hitBases.Count) { ctx.forceCritThisHit = true; ctx.hitIgnoreDefense = true; }
                if (h > 0 || refire || echoing)
                {
                    // 次の撃の前に固定ダメの枠を空にする ── 空にしないと 1 撃目の固定ダメ (毒・品が預けた分) が次の撃にも返って二重に入る。
                    ctx.fixedDamageToEnemy = 0;
                    ctx.outgoingDamageMultiplier = hitPool; ctx.criticalMultiplier = hitCritMul; ctx.critRatePctAdd = hitCritAdd;
                }
                // 戦術消耗品〈急所突きの針〉(2026-11-20): 攻撃のある最初の撃は必ず会心・敵の防御を無視 (この撃だけ・貫通は撃の後に戻す)
                bool needle = TakeTacticNeedle(ctx, h, h < hitBases.Count);
                int needlePen = ctx.playerArmorPen;
                if (needle) { ctx.forceCritThisHit = true; ctx.playerArmorPen += DefenseFormula.IgnoreAll; Debug.Log("[急所突きの針] この撃は必ず会心・敵の防御を無視"); }
                //   【オーバークロック】(〈雷鳴の太鼓〉・ChargeCore): 最初の 1 撃の最終与ダメージ +60%・敵の防御を全部無視 (この撃だけ・貫通は撃の後に戻す)
                bool oc = term.overclock && h == 0 && h < hitBases.Count && !refire && !echoing;
                if (refire)
                {
                    float sniperAdd = CritCore.SniperMulAdd(sniperSpent);
                    ctx.criticalMultiplier += sniperAdd;   // 〈必殺の照準器〉: もう 1 回の撃の会心倍率 +(0.50 ＋ 元の撃で使った【練気】× 0.25)
                    if (comboHit && sniperAdd > 0f)
                        ComboAttribution.NoteHitCritMul(GameLoop.ItemIds.CritSniper, ItemDatabase.DisplayNameOf(GameLoop.ItemIds.CritSniper), true, sniperAdd);
                }
                if (oc)
                {
                    ctx.hitFinalDamagePct += ChargeCore.OverclockFinalPct; if (!needle) ctx.playerArmorPen += DefenseFormula.IgnoreAll;
                    if (comboHit)
                        ComboAttribution.NoteHitFinalPct(GameLoop.ItemIds.ChargeDrum, ItemDatabase.DisplayNameOf(GameLoop.ItemIds.ChargeDrum), true, ChargeCore.OverclockFinalPct);
                }
                //   〈灼線鞭〉(2026-11-26): 【再起動】で発動した攻撃の撃の最終与ダメージ +(30 + このターンの再起動回数 × 25)%
                if (_deck != null && (_deck.state.chargeItems & ChargeItems.Whip) != 0 && isReb)
                {
                    int whipPct = ChargeCore.WhipFinalPct(term.rebooted.Count);
                    ctx.hitFinalDamagePct += whipPct;
                    if (comboHit && whipPct > 0)
                        ComboAttribution.NoteHitFinalPct(GameLoop.ItemIds.ChargeWhip, ItemDatabase.DisplayNameOf(GameLoop.ItemIds.ChargeWhip), true, whipPct);
                }
                int vetBeforeHit = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.VeteranPatch.StkKey);
                var (d, f, c) = psm.ProcessDamage(h < hitBases.Count ? hitBases[h] : 0, h == 0 ? ctx.pursuitDamage : 0, playerCritBaseRate);
                int vetDeltaHit = (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.VeteranPatch.StkKey) - vetBeforeHit;
                if (vetDeltaHit > 0)
                {
                    float vetPoolAdd = vetDeltaHit * ItemSystem.PassiveSkills.Effects.VeteranPatch.PctPer;
                    if (hitPool <= 0f) hitPool = 1f;
                    hitPool += vetPoolAdd;
                    if (h > 0 || refire || echoing) afterPool += vetPoolAdd;
                }
                d = ApplyWinDamageModifiers(d, ref f, ref c, lbStage, psm, ctx);
                //   出血の品 (5f・BleedCore・2026-11-21): その撃が当たった直後に、 撃ごとの出血を入れる (次の撃は増えた出血を見る)
                if (d > 0 && h < hitBases.Count && h < term.attackHitBleed.Count && term.attackHitBleed[h] > 0) ctx.AddEnemyBleed(term.attackHitBleed[h]);
                if (needle || oc) ctx.playerArmorPen = needlePen;
                if (d > 0 && h < hitBases.Count) ItemSystem.PassiveSkills.Effects.ArmorBreak.OnHit(ctx);   // 斧〈鎧砕き〉: 撃が当たったら敵の防御 −N (この撃の防御の計算の後)
                if (h == 0) { afterPool = ctx.outgoingDamageMultiplier; afterCritMul = ctx.criticalMultiplier; afterCritAdd = ctx.critRatePctAdd; }
                hitDealt.Add(d); hitCrit.Add(c); hitReboot.Add(h < hitBases.Count && h < term.attackHitDice.Count && term.attackHitDice[h] == 0 && !refire);
                hitFocus.Add(c && ctx.hitIsFocused); hitSpent.Add(ctx.hitFocusSpentRenki); hitRenki.Add(c ? ItemSystem.PassiveSkills.Effects.Crit.HitRenki(ctx) : 0);
                dealtDmg += d; dealtFixed += f; isCrit |= c;
                if (refire) { refire = false; CritRefireFired++; Debug.Log($"[必殺の照準器] 会心の撃をもう 1 回発火 → {d}"); }
                else if (echoing) { echoing = false; GuardEchoFired++; Debug.Log($"[無銘の剣舞譜] {h + 1} 撃目をもう 1 回発火 → {d}"); }
                else if (sniper && c && h == 0 && ctx.hitIsFocused && ctx.hitFocusSpentRenki >= CritCore.SniperMinSpent) { refire = true; sniperSpent = ctx.hitFocusSpentRenki; h--; }
                else if (echoAll && h < hitBases.Count) { echoing = true; h--; }
            }
            if (ComboAttribution.Recording) ComboAttribution.EndPlayerAttackPhase();
            ctx.forceCritThisHit = false; ctx.critSkipRoll = false; ctx.hitFinalDamagePct = 0; ctx.hitOutgoingPct = 0; ctx.hitIgnoreDefense = false; ctx.hitArmorPen = 0;
            ctx.isRefireHit = false; ctx.isRebootHit = false; ctx.hitCritRateMulAdd = 0f; ctx.hitIsFocused = false; ctx.hitFocusSpentRenki = 0;
            if (nHits > 1)
            {
                // この後の処理 (計装・画面の倍率) は 1 撃目の後の値を読む前提なので、 1 撃目の後の値へ戻す
                ctx.outgoingDamageMultiplier = afterPool; ctx.criticalMultiplier = afterCritMul; ctx.critRatePctAdd = afterCritAdd;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[攻撃] 端子ごとに {nHits} 撃: 攻撃 {string.Join("/", hitBases)} → 与ダメ {string.Join("/", hitDealt)}");
            }
            // 攻撃しないターン (攻撃端子 0 本・逃げる) は主攻撃を 0 にする (2026-11-04)。
            //   atkBase を 0 にしても、 ProcessDamage の中でバフ (damageBonus) と OnPreDealDamage のパッシブが
            //   主攻撃へ加算していたので、 攻撃しないはずのターンに 1 以上のダメージが入っていた。 会心も立てない。
            //   逃げるターンは固定ダメの枠も捨てる (atkBase の確定後に足された臨界爆発・品が預けた分を含む)。
            //   役の追撃も攻撃に付くものなので、 攻撃しないターンには乗せない。
            if (skipAttack) { dealtDmg = 0; isCrit = false; hitDealt.Clear(); hitCrit.Clear(); hitReboot.Clear(); hitFocus.Clear(); hitSpent.Clear(); hitRenki.Clear(); }
            // [読むための欄・実績〈鎧通し〉] 主攻撃が通り、 敵の防御を貫通で 0 にした (ProcessDamage の中の防御の計算と同じ式で読むだけ)
            result.defensePiercedToZero = !skipAttack && dealtDmg > 0 && ctx.enemyDefense > 0
                && DefenseFormula.Effective(ctx.enemyDefense, ctx.playerArmorPen + (isCrit ? ctx.critArmorPen : 0)) == 0;
            // 画面: 主攻撃の倍率 (会心・与ダメ%・敵の防御まで全部込みの 最終 ÷ 倍率の前の攻撃値) を着弾の数字の横に出す (2026-11-11)
            LastHitMultPct = !skipAttack && atkBase > 0 && dealtDmg > 0 ? Mathf.RoundToInt(dealtDmg * 100f / atkBase) : 0;
            EnemyHpLedger.CommitMainMitigation(!skipAttack);   // [計装] 主攻撃の防御・敵の軽減で削った量
            if (_fleeRequested) dealtFixed = 0;
            // 敵の〈飛翔〉〈不動〉「追撃ダメージを受けない」: 上の ProcessDamage の中で敵の OnPrePursuitDamage が立てる (2026-11-11 #104)。
            //   いまの「追撃」のダメージは役〈追撃〉の追加ダメージだけなので、 それを入れない。
            if (!skipAttack && ctx.nullifyPursuitDamage && roleOutcome.extraDamageRatio > 0f)
                Debug.Log("[追撃無効] この敵は追撃ダメージを受けない ── 役〈追撃〉の追加ダメージを入れない");
            else if (!skipAttack) ApplyRoleExtraDamage(ctx, ref dealtDmg, ref dealtFixed, roleOutcome);
            if (term.bleedOnHit > 0 && dealtDmg > 0) ctx.AddEnemyBleed(term.bleedOnHit);      // 端子〈鉤爪〉: 攻撃が通れば出血
            ctx.lastPlayerDamage = dealtDmg + dealtFixed;
            // 固定ダメの枠は、 ここで取り出した (dealtFixed) ので空に戻す (2026-11-05)。
            //   戻さないと、 この後の敵の攻撃側の ProcessDamage が同じ枠をそのまま返し、 反撃固定として
            //   もう一度敵に入っていた (毒・二度目の打金・急所・蒼白の槍騎士の倍率まで二重)。
            //   旧ロール勝負は勝ち / 負けのどちらかしか通らず 1 回で済んでいたが、 相互攻撃は毎ターン両方を通る。
            //   これ以降に足される分 (敵の攻撃を受けて発動する反撃・反射) だけが反撃固定になる。
            ctx.fixedDamageToEnemy = 0;
            CombatStats.DiagWinAttack = false;
            // [計装] 与ダメ出どころ別の発動率。 攻撃した回だけ数える。
            if (CombatDiag.DiagnosticsEnabled)
            {
                if (atkBase > 0)
                    DmgSourceDiag.Commit(ctx, isCrit, _diagKind == SkillDiag.Boss, playerCritBaseRate,
                                         psm.ActivePlayerSkillIds,
                                         GameLoop.GameManager.Instance?.Run?.ownedPassiveItems,
                                         DsWeaponAlsoOwnedFlag());

                // 与ダメージの内訳を記録する (診断用・§15-5 の単位較正を実機基準へ直すため)
                CombatStats.DamageBreakdown[0]++;
                CombatStats.DamageBreakdown[1] += playerAttackPower;
                CombatStats.DamageBreakdown[2] += attackSum;
                CombatStats.DamageBreakdown[3] += ctx.mutualAttackBonus;
                CombatStats.DamageBreakdown[4] += consAtk;
                CombatStats.DamageBreakdown[5] += relicAtk;
                CombatStats.DamageBreakdown[6] += atkBase;
                CombatStats.DamageBreakdown[7] += dealtDmg;
                if (isCrit) CombatStats.DamageBreakdown[8]++;
                CombatStats.DamageBreakdown[9] += dealtFixed;
                CombatStats.DamageBreakdown[10] += ctx.pursuitDamage;
                CombatStats.DamageBreakdown[19] += ctx.diceDerivedAttack;
                CombatStats.RecordFloorDamage(ctx, dealtDmg, dealtFixed, currentEnemy != null ? currentEnemy.maxHP : 0);
            }

            // (物資の段のデバフ〈疲労〉は 2026-11-09 に撤去)

            result.mainDamage = atkBase;
            result.totalDamage = dealtDmg;
            result.fixedDamage = dealtFixed;
            result.isCritical = isCrit;
            result.pursuitDamage = ctx.pursuitDamage;
            result.scratchDamage = 0; // scratch 廃止 (threat は基礎攻撃値へ転生)

            // 7層ヴェスカ: 〈解析演算〉の回避 → 〈真守/革の手甲/不落の城盾〉のシールド吸収 の順に通す。
            EnemyHpLedger.NoteFixedPreDefense(dealtFixed);   // [計装] 固定ダメ枠の要求 (毒・爆発・その他に按分する)
            bool vescaDodged = false;
            {
                //   〈死相の面頬〉(2026-11-23): 集中会心か【練気】5 以上の会心の撃は敵のシールド (ヴェスカの守り) に吸われない
                int critPierce = 0;
                for (int h = 0; h < hitDealt.Count; h++)
                    if (hitCrit[h] && ItemSystem.PassiveSkills.Effects.DeathMaskVisor.PiercesHit(ctx, hitFocus[h], hitRenki[h])) critPierce += hitDealt[h];
                vescaDodged = ApplyVescaDefense(ctx, ref dealtDmg, ref dealtFixed, Math.Min(critPierce, dealtDmg));
            }
            result.totalDamage = dealtDmg;
            result.fixedDamage = dealtFixed;
            // [計測] ボス戦のみ、 プレイヤーの主攻撃と固定ダメを分けて実測する
            if (ctx != null && !string.IsNullOrEmpty(ctx.bossId))
            {
                BossDmgDiag.Record(ctx.bossId, currentEnemy != null ? currentEnemy.displayName : ctx.bossId,
                                   dealtDmg, dealtFixed);
                // [計測] 上振れヒットの内訳を実データで残す (平均の 10 倍が出る理由の特定用)
                if (BossDmgDiag.WantSpike(dealtDmg))
                {
                    BossDmgDiag.AddSpike(
                        $"{(currentEnemy != null ? currentEnemy.displayName : ctx.bossId)} T{ctx.currentTurn} "
                      + $"主{dealtDmg} 固{dealtFixed} | crit={isCrit} critMul={ctx.criticalMultiplier:F2} "
                      + $"outMul={ctx.outgoingDamageMultiplier:F2} 臨界={ctx.rinkaiMeter}/{ctx.rinkaiThreshold} 脆弱={ctx.enemyVulnerabilityMultiplier:F2} "
                      + $"armorPen={ctx.playerArmorPen} 敵防御={ctx.enemyDefense} "
                      + $"atkDice={(int)ctx.GetAccumulated("mutualAttackDiceCount")} "
                      + $"pRoll={ctx.playerDiceTotal} 武器={GameLoop.GameManager.Instance?.Run?.equippedWeaponId}");
                }
            }

            // [計装] 7層 4 段の端子別ダイス配分。 p4 だけ実火力が 1/4.5 になる理由を
            //   「ブロックに本数を取られているのか」で切る。 与ダメも同じ行に載せて、
            //   本数比とダメージ比が一致するか (＝本数で説明しきれるか) を見る。
            if (ctx != null && IsVescaBossId(ctx.bossId))
            {
                // **段の判定は ctx.bossId から取る。** VescaRelicPool.ResolveStage() は
                //   CombatManager.Instance.CurrentEnemy を読む実装で、 取れないと既定 1 を返すため
                //   p1 が過大・p4 が過小に偏る (実測: p4 の記録ターンが実際の 1/5 しか無かった)。
                //   ctx.bossId は SwapEnemy が形態ごとに更新している。
                GameLoop.RunChronicle.NotePhaseWiring(
                    System.Math.Max(1, GameLoop.BossIds.VescaStageOf(ctx.bossId)),
                    (int)ctx.GetAccumulated("mutualAttackDiceCount"),
                    (int)ctx.GetAccumulated("mutualBlockDiceCount"),
                    attackSum, blockSum, dealtDmg + dealtFixed);
            }

            result.enemyHPBeforeAttack = enemyHP;   // [読むための欄・実績〈やりすぎ〉] 主攻撃を当てる直前の敵の HP
            // ADR-0016: 主攻撃は 1 撃ずつ HP へ入れ、 首落とし (白濁の義眼) とボスの目盛りを割る判定も 1 撃ごと。
            //   合計 (dealtDmg) は役〈追撃〉・ヴェスカの守りで変わっているので配り直す: 減った分は後ろの撃から削り、 増えた分は最後の撃に乗せる。
            int hitLeft = dealtDmg;
            LastHits.Clear(); LastHitReboots.Clear(); LastHitsTurn = ctx.currentTurn;
            bool comboCommit = ComboAttribution.Recording;
            for (int h = 0; h < hitDealt.Count; h++)
            {
                int hitDmg = h == hitDealt.Count - 1 ? hitLeft : Math.Min(hitDealt[h], hitLeft);
                hitLeft -= hitDmg;
                LastHits.Add((hitDmg, hitCrit[h]));
                LastHitReboots.Add(h < hitReboot.Count && hitReboot[h]);
                if (comboCommit) ComboAttribution.FinalizeHitDamage(h, hitDmg);
                EnemyDamage.Apply(ref enemyHP, hitDmg, DamageChannel.MainAttack);
                // 〈白濁の義眼〉(2026-11-23): 集中会心の一撃のあと、 敵の HP が「(会心倍率 × 5 ＋ 使った【練気】× 3)%」(ボスはその半分・上限なし) 以下なら倒す。 〈百人切りの鉈〉と同じく CanExecuteEnemy で止まる
                if (hitCrit[h] && hitFocus[h] && hitDmg > 0 && enemyHP > 0)
                {
                    int line = ItemSystem.PassiveSkills.Effects.HeavenEyeGuard.KillLine(ctx, hitSpent[h]);
                    if (line >= 0 && enemyHP <= line && ctx.CanExecuteEnemy())
                    {
                        CritExecuteFired++;
                        int left = ExecuteEnemy(DamageChannel.ExecuteHeavenEye);
                        if (Debug.unityLogger.logEnabled) Debug.Log($"[白濁の義眼] 集中会心のあと敵 HP {left} ≤ {line} → 倒す");
                    }
                }
                // 〈百人切りの鉈〉(2026-11-21・BleedCore): 撃が当たったあと、 敵の出血が 12 以上で HP が「出血 × 1.2%」(ボスは半分・最大 25%) 以下なら倒す。 CanExecuteEnemy で止まる
                if (hitDmg > 0 && enemyHP > 0 && _deck != null && (_deck.state.bleedItems & BleedItems.Cleaver) != 0 && currentEnemy != null)
                {
                    int line = BleedCore.CleaverKillLine(ctx.enemyBleedStacks, ctx.enemyMaxHP, GameLoop.BossIds.IsBoss(currentEnemy.id));
                    if (line >= 0 && enemyHP <= line && ctx.CanExecuteEnemy())
                    {
                        BleedExecuteFired++;
                        int left = ExecuteEnemy(DamageChannel.ExecuteCleaver);
                        if (Debug.unityLogger.logEnabled) Debug.Log($"[百人切りの鉈] 出血 {ctx.enemyBleedStacks} の敵 HP {left} ≤ {line} → 倒す");
                    }
                }
                // 短剣〈処刑〉: 撃が当たったあと、 敵の残り HP が 15% 以下 (ボス 10% 以下) なら倒す。 CanExecuteEnemy で止まる
                if (hitDmg > 0 && enemyHP > 0 && currentEnemy != null
                    && ItemSystem.PassiveSkills.Effects.Execution.Kills(ctx, enemyHP, ctx.enemyMaxHP, GameLoop.BossIds.IsBoss(currentEnemy.id)))
                {
                    WeaponExecuteFired++;
                    int left = ExecuteEnemy(DamageChannel.ExecuteDagger);
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[処刑] 敵 HP {left}/{ctx.enemyMaxHP} → 倒す");
                }
                NoteBossDownMainHit(hitDmg, ctx.currentTurn);   // 旧: 目盛り (2026-11-26 に混乱ゲージへ・目盛りが無いので何もしない)
                // 端子〈崩し斬り〉(2026-11-26〜): このターンにボスの混乱が満ちていたら、 この撃で最大 HP の 5% の軽減不可 (1 ターン 1 回・預かり・ターンの最後に通る)
                if (hitDmg > 0 && _gaugeFullTurn == ctx.currentTurn && _crushTurn != ctx.currentTurn
                    && h < term.attackHitIds.Count && TerminalCards.BaseOf(term.attackHitIds[h]) == TerminalIds.Crush && currentEnemy != null)
                {
                    _crushTurn = ctx.currentTurn;
                    int pct = TerminalCards.Get(term.attackHitIds[h])?.upgraded == true ? TerminalCards.CrushPctUp : TerminalCards.CrushPct;
                    int extra = currentEnemy.maxHP * pct / 100;
                    ItemSystem.PassiveSkills.Keywords.Kw.DamageEnemy(ctx, extra);
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[崩し斬り] 目盛りを割った → 軽減不可 {extra} (最大 HP の {pct}%)");
                }
                // 援護の軸: 攻撃のカードが当たったときの秘宝 (① #2 腰だめの矢筒 → ② #18 轟きの鉄球 → ③ #24 二連の臼砲 自力重砲 → ④ #20 導火の火皿 自力散弾)
                if (!skipAttack && !vescaDodged && !ctx.vescaDodgedThisTurn && term.attackHits.Count > 0 && !(chainHit >= 0 && h == hitDealt.Count - 1)
                    && (hitDealt[h] > 0 || hitDmg > 0) && enemyHP > 0)
                {
                    if (SupportCore.TryEnqueueHipQuiverOnAttackHit(ref ctx.supportState) > 0)
                    {
                        DrainSupportQueue(ctx);
                        RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportHipQuiver);
                    }
                    if (enemyHP > 0 && SupportCore.TryEnqueueHeavyCannon(ref ctx.supportState, out int heavyBlk) > 0)
                    {
                        ctx.itemBlockBonus += heavyBlk;
                        _supportLateBlockThisTurn += heavyBlk;
                        DrainSupportQueue(ctx);
                        RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportIronBall);
                    }
                    if (enemyHP > 0 && SupportCore.TryEnqueueTwinMortarSelfHeavy(ref ctx.supportState) > 0)
                    {
                        DrainSupportQueue(ctx);
                        RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportTwinMortar);
                    }
                    if (enemyHP > 0 && SupportCore.TryEnqueueFlashPanSelf(ref ctx.supportState, out int panGauge) > 0)
                    {
                        if (panGauge > 0) AddBossGauge(panGauge);
                        DrainSupportQueue(ctx);
                        RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportFlashPan);
                    }
                }
            }
            if (comboCommit) ComboAttribution.CommitTurnTraces(ctx.currentTurn, cleared: skipAttack);
            EnemyDamage.Apply(ref enemyHP, dealtFixed, DamageChannel.FixedPool);
            if (CombatDiag.DiagnosticsEnabled && _diagKind == SkillDiag.Boss && currentEnemy != null)
            {
                var bd = SkillDiag.BossDmgOf(currentEnemy.id);
                bd[2] += dealtDmg; bd[3] += dealtFixed;
                if (dealtDmg > bd[7]) bd[7] = dealtDmg;
                if (atkBase > 0)
                {
                    bd[9] += 1; bd[10] += atkBase; if (isCrit) bd[11] += 1;
                    int metaPer = attackDiceCount * MetaProgression.MetaBuffApplicator.GetAttackTerminalPerDice();
                    bd[12] += playerAttackPower; bd[13] += attackSum - metaPer; bd[14] += metaPer;
                    bd[15] += ctx.mutualAttackBonus; bd[16] += consAtk; bd[17] += relicAtk;
                    bd[18] += attackDiceCount; bd[19] += playerDice.Length;
                    bd[20] += _diagAtkRaw; bd[21] += _diagAtkGhost;
                    bd[22] += attackSum - metaPer - _diagAtkRaw - _diagAtkGhost;
                    int mx = 0; for (int q = 0; q < playerDice.Length; q++) if (playerDice[q] > mx) mx = playerDice[q];
                    bd[23] += mx;
                }
            }

            // **敵の「被弾した」トリガーはここで焚く (2026-09-09 修正)。**
            //   相互攻撃モデルでは、 これより下の分岐が
            //     `else if (enemyHP > 0) { 敵の攻撃 … OnPostDealDamage }`
            //     `else               {                OnPostReceiveDamage }`
            //   という形で、 **敵が死んだターンにしか OnPostReceiveDamage が鳴らなかった**。
            //   このトリガーを聴いている敵パッシブは〈鏡映の応答〉(4層ボス) だけで、
            //   反射は「次ターン開始時」に着弾する設計なので、 死亡ターンに予約しても
            //   永久に不発。 実測: 2,460 戦で被弾イベント 1,809 回 (＝ほぼ死亡ターンのみ)、
            //   反射 11,632 を積んだのに被ダメは 1 も動かなかった。
            //   ADR-0009 移行時の配線漏れで、 鈍器の attackerIsEnemy 漏れと同型。
            if (dealtDmg + dealtFixed > 0)
            {
                ctx.finalDamage = dealtDmg + dealtFixed;   // 敵視点で「受けた量」
                psm.FireEnemyTrigger(PassiveSkillTrigger.OnPostReceiveDamage);
            }

            // シールドが吸収した分の反射 (返しの盾 100% / 不落の城盾 200%)。
            // 吸収量が上限なので、 シールド値の 2 倍を超える反射は原理的に発生しない。
            if (ctx.vescaShieldAbsorbedThisTurn > 0 && ctx.vescaShieldReflectRate > 0f && playerHP > 0)
            {
                int reflect = Mathf.RoundToInt(ctx.vescaShieldAbsorbedThisTurn * ctx.vescaShieldReflectRate);
                if (reflect > 0)
                {
                    int minHp = ctx.painkillerArmedThisTurn ? 1 : 0;
                    playerHP = Math.Max(minHp, playerHP - reflect);
                    ctx.playerCurrentHP = playerHP;
                    ctx.playerDamageThisTurn += reflect;
                    ctx.AddPlayerDamageSource(DeathCause.Reflect, reflect);
                    ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP);
                    CheckPostPlayerHpLoss(ctx);
                    if (playerHP <= 0)
                    {
                        ctx.lastDamageCause = DeathCause.Reflect;
                        if (IsVescaBossId(ctx.bossId)) BossDmgDiag.V7Death(ctx.vescaDrawnRelics);
                    }
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[ヴェスカ] シールド反射 {ctx.vescaShieldAbsorbedThisTurn}×{ctx.vescaShieldReflectRate:F1} = {reflect} ダメージ");
                }
            }

            // メタデバフ Lv9 鋼の皮膚 (旧法と同一)
            if (enemyHP == 0 && !metaLethalSurviveUsed
                && MetaProgression.MetaDebuffApplicator.EnemySurvivesFirstLethal())
            {
                enemyHP = 1;
                EnemyHpLedger.Restore(1);   // [計装] 踏みとどまりで戻した
                metaLethalSurviveUsed = true;
                Debug.Log("[CombatManager] メタデバフ Lv9 鋼の皮膚: 敵が初回致命傷で1HPに踏みとどまった");
            }

            // --- 役 (ADR-0010) の撃破系。 **メタデバフ〈鋼の皮膚〉より後に置く** ---
            //   どちらも「即勝利」「確定キル」を謳う役なので、 1HP 踏みとどまりに吸われると
            //   役の文面が嘘になる。 1 戦闘 1 回・極は 1/1296 級の頻度なので上書きを許す。
            if (roleOutcome.yachtFired && enemyHP > 0)
            {
                // ADR-0011: 〈極〉(1・1・1) は敵の最大HP の (面数 × 30%) を軽減無視で削る。
                //   ボス・ヴェスカの各形態は面数 × 15%。 即勝利は持たない ── 面が多いほど出にくく、 出れば強い。
                int chunk = Mathf.CeilToInt(ctx.enemyMaxHP * (roleOutcome.yachtChunkPct / 100f));
                if (CombatDiag.DiagnosticsEnabled && _diagKind == SkillDiag.Boss && currentEnemy != null)
                    SkillDiag.BossDmgOf(currentEnemy.id)[4] += Math.Min(chunk, enemyHP);
                EnemyDamage.Apply(ref enemyHP, chunk, DamageChannel.YachtChunk);
                if (Debug.unityLogger.logEnabled) Debug.Log($"[役] 極: 最大HP {ctx.enemyMaxHP} の {roleOutcome.yachtChunkPct:F1}% "
                        + $"= {chunk} を軽減無視で削る → 残 {enemyHP}");
            }

            // 出血
            if (ctx.enemyBleedStacks > 0)
            {
                int bleedDmg = BattleModifierManager.ApplyBleedModifiers(ctx, ctx.enemyBleedStacks);
                int gBoon = GameLoop.GameManager.Instance?.Run?.gateBoon ?? 0;
                if (GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindBleed)
                    bleedDmg = (int)((long)bleedDmg * (100 + GameLoop.GateBoons.BleedDotPct(GameLoop.GateBoons.RelicTier(gBoon))) / 100);
                if (CombatDiag.DiagnosticsEnabled && _diagKind == SkillDiag.Boss && currentEnemy != null)
                    SkillDiag.BossDmgOf(currentEnemy.id)[5] += Math.Min(bleedDmg, enemyHP);
                RaiseDotDamage(DotKind.Bleed, Math.Min(bleedDmg, enemyHP));      // 入った分だけ (攻撃で倒れていれば 0 = 鳴らない)
                if (CombatDiag.DiagnosticsEnabled) CombatStats.DamageBreakdown[21] += Math.Max(0, Math.Min(bleedDmg, enemyHP));   // [計装] 出血
                EnemyDamage.Apply(ref enemyHP, EnemyDamage.ProbePassive(bleedDmg), DamageChannel.Bleed);   // [測定用の物差し] 入る量だけ
            }

            // 攻撃フェーズ中に積まれた遅延ダメージ (Kw.DamageEnemy) と〈遅効の毒刃〉の処刑判定を敵の攻撃より前に確定する。
            FlushPendingEnemyDamageAndSlowBlade(ctx);

            // --- 〈天与の才〉踏みとどまり (2026-08-16) ---
            //   まだ通過していない閾値 (最大HP の 66% / 33%) を跨ぐダメージは、
            //   その閾値ちょうどで止める。 通過の記録は同ターン末の DivineTalent.Execute が行う。
            //   **位置**: 通常ダメージ・固定ダメ・出血をすべて解決した後、 かつ役の確定キルより後。
            //   役〈極〉が決めた削りは踏みとどまりで巻き戻さない ──
            //   「軽減・シールドを無視して削る」という文面を守るため (鋼の皮膚と同じ扱い)。
            //   〈過不足なし〉の確定キルは 2026-08-22 に〈拮抗〉(与ダメ+50%) へリワークされ、
            //   通常のダメージ経路を通るようになったので、 ここでの特別扱いは無くなった。
            //   **致死打も止める。** `enemyHP > 0` で条件を切ってはいけない ──
            //   「閾値を割る一撃」を素通しすると、 火力が高いほど踏みとどまりが起きなくなり、
            //   この仕組みそのものが無意味になる。
            if (!roleOutcome.yachtFired)
                ClampDivineTalentThreshold(ctx);
            ctx.enemyCurrentHP = enemyHP;
            EnemyHpLedger.CtxOverwritten();

            // 吸血 / シールドバッシュ (旧法の勝利分岐と同一)
            if (ctx.lifestealPct > 0f && dealtDmg > 0 && playerHP > 0)
            {
                int ls = Mathf.CeilToInt(dealtDmg * ctx.lifestealPct);
                if (ls > 0) HealPlayer(ls);
            }
            if (ctx.shieldOnWinPct > 0f && dealtDmg > 0)
            {
                int sh = Mathf.CeilToInt(dealtDmg * ctx.shieldOnWinPct);
                GainPlayerShield(ctx, sh, "与ダメのシールド化");
            }

            //   配線の後に品が足したブロック (OnWired・会心のたび・爆発のたび) を、 このターンの敵の攻撃に間に合わせる (〈狂暴化〉ならブロックは何も受けない)
            //   shortcut: 遺物・大罪・〈貫きの錐〉・〈不完全な転移〉は配線の時の分 (FinalBlockSum) にだけ掛かる。 後から足す量が大きくなったら FinalBlockSum を通し直す
            {
                bool smokeAppliedLate = false;
                if (_supportSmokePendingThisTurn)
                {
                    _supportSmokePendingThisTurn = false;
                    smokeAppliedLate = true;
                    float smokeMul = (100 - SupportCore.SmokeCutPctFor(Escalation.IsHeavyTurn(currentEnemy, ctx.currentTurn))) / 100f;
                    enemyAtkValue = Math.Max(0, Mathf.RoundToInt(enemyAtkValue * smokeMul));
                    enemyAtkBeforeDefense = Math.Max(0, Mathf.RoundToInt(enemyAtkBeforeDefense * smokeMul));
                    _secondaryAtkThisTurn = Math.Max(0, Mathf.RoundToInt(_secondaryAtkThisTurn * smokeMul));
                    secondaryAtkBeforeDefense = Math.Max(0, Mathf.RoundToInt(secondaryAtkBeforeDefense * smokeMul));
                }
                int lateBlock = ctx.itemBlockBonus - itemBlockAtWiring;
                if ((_supportLateBlockThisTurn > 0 && lateBlock > 0) || (smokeAppliedLate && ctx.playerBlockIgnored))
                {
                    int beforeBlk = blockSum;
                    blockSum = FinalBlockSum(ctx, term.blockAdd, blockDiceCount, enemyAtkValue, log: true);
                    ctx.blockSumThisTurn = blockSum;
                    if (Debug.unityLogger.logEnabled && blockSum != beforeBlk)
                        Debug.Log($"[品のブロック] 配線の後に +{lateBlock} (再計算) → ブロック {beforeBlk} → {blockSum}");
                }
                else if (lateBlock > 0 && !ctx.enemyAttackIgnoresGuard)
                {
                    blockSum += lateBlock; ctx.blockSumThisTurn = blockSum;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[品のブロック] 配線の後に +{lateBlock} → ブロック {blockSum}");
                }
            }

            int takenApplied = 0;
            bool primaryAttacked = false, secondaryAttacked = false;   // 盾〈黎明〉の「敵が放った攻撃」
            int jgAttack = 0, jgGuard = 0;   // 【ジャスト防御】(ShieldCore): 1 体目の攻撃と、 それを受ける時の防御 (ブロック + シールド)
            int parryBlocked = 0;   // 〈後の先〉がブロックで防いだ量 (攻撃 1 回ごとに min(後の先のブロック, ブロックで止めた量))

            // 〈封じ・揃〉(前ターン成立) — このターン敵は攻撃しない。 予告は既に出ているので
            // 「見えている一撃を丸ごと踏み倒す」形になり、 予告の価値を壊さない。
            bool enemyStunnedThisTurn =
                ctx.currentBuffs.TryGetValue(YachtRoleEffects.EnemyStunKey, out float stunFlag) && stunFlag > 0f;
            // ボスのダウン (2026-11-13): 行動不能と同じ枝 (攻撃しない・仕込み刃と古い手紙はこのターン限りで失効)
            MarkBossGaugeLate();   // 混乱ゲージ (2026-11-26): ここから後に足される混乱は次のターンの頭へ
            bool downThisTurn = _down.downNow || _down.interruptNow;   // 割った瞬間にこのターンの行動をキャンセルした (2026-11-26・Instant) も同じ枝
            if (enemyHP > 0 && !enemyStunnedThisTurn && !downThisTurn && currentEnemy != null && Escalation.IsHeavyTurn(currentEnemy, ctx.currentTurn))
                BossDownDiag.NoteHeavyTaken();   // [計装] 大技を受けた
            // 〈封じ・揃〉(端子の行動不能も) で大技のターンに行動しなかった = 大技を取り消した (2026-11-21・OnHeavyCanceled・ダウンのターンはダウンの側で鳴らす)
            if (enemyHP > 0 && enemyStunnedThisTurn && !downThisTurn && currentEnemy != null && Escalation.IsHeavyTurn(currentEnemy, ctx.currentTurn))
                ItemSystem.PassiveSkills.Keywords.Kw.Raise(ctx, PassiveSkillTrigger.OnHeavyCanceled, 1);
            // [診断 2026-11-14] このターンの敵の行動 (大技 0 / チャージ 1 / 小技 2・ダウンと〈封じ・揃〉と大技なしは −1)。 ターンの被ダメ (takenApplied) と合わせて下で数える
            int diagHeavyKind = enemyHP <= 0 || enemyStunnedThisTurn || downThisTurn || currentEnemy == null || currentEnemy.heavyPeriod <= 0 ? -1
                              : Escalation.IsHeavyTurn(currentEnemy, ctx.currentTurn) ? 0
                              : Escalation.IsChargeNoAttack(currentEnemy, ctx.currentTurn) ? 1 : 2;
            int diagHpBeforeEnemy = playerHP, diagHitMain = 0, diagBurst = 0, diagBlazeStacks = 0;   // [計装 2026-11-14] 大技の被ダメ (HeavyHitDiag)

            // 大技のチャージ (2026-11-14・作者の決定): 攻撃しない。 攻撃値は既に 0 (Escalation.HeavyFactor) で、 ダウンと同じ「攻撃しない」の枝を通す
            //   (敵の「ダメージを与える時/与えた時」のパッシブ・〈廃庭の霧吹き〉の毒・〈多頭攻撃〉の 2 回目は鳴らない)。 口 GameHooks.HeavyChargeNoAttack=false なら旧い作り。
            bool chargeThisTurn = !downThisTurn && currentEnemy != null && (Escalation.IsChargeNoAttack(currentEnemy, ctx.currentTurn) || TenyoHeavy.NoAttackAt(currentEnemy, ctx.currentTurn));      // 天与の盾・指輪も攻撃しない (2026-11-15)
            if (enemyHP > 0 && (enemyStunnedThisTurn || downThisTurn || chargeThisTurn))
            {
                if (Debug.unityLogger.logEnabled) Debug.Log(downThisTurn ? (_down.interruptNow && !_down.downNow ? "[ダウン] 目盛りを割った: このターンの行動はキャンセル (攻撃しない)" : "[ダウン] 敵は行動不能 (攻撃しない)") : enemyStunnedThisTurn ? $"[役] 封じ・揃: 敵は行動不能 (予告されていた攻撃 {enemyAtkValue} は不発)"
                        : "[大技] チャージ: 敵は攻撃しない (次のターンが大技)");
                ctx.daggerArmed = false;   // 仕込み刃はこのターン限り ── 攻撃が来なくても失効
                ctx.accumulatedValues.Remove(GameLoop.Consumables.OldLetterGuardKey);   // 古い手紙も同じ
            }
            else if (enemyHP > 0 && playerHP <= 0)
            {
                // ヴェスカ〈シールド反射〉等で既に 0 HP 死亡済み: 敵攻撃・霧吹き・仕込み刃・痛覚遮断剤 post-clamp 蘇生をすべて実行しない
                ctx.daggerArmed = false;
                ctx.accumulatedValues.Remove(GameLoop.Consumables.OldLetterGuardKey);
            }
            else if (enemyHP > 0 && playerHP > 0)
            {
                primaryAttacked = true;
                // 〈廃庭の霧吹き〉【規則】: 敵が攻撃するときにも毒のダメージ (威力 50%・毒は減らない) が入る (1 体目の攻撃だけ = 1 ターン 1 回)
                if (ctx.poisonTickOnEnemyAttack)
                {
                    int pd = ctx.TickPoisonOnce(ItemSystem.PassiveSkills.Effects.RuinedGardenSprayer.PowerPct);
                    if (pd > 0)
                    {
                        EnemyDamage.Apply(ref enemyHP, EnemyDamage.ProbePassive(pd), DamageChannel.MistPoison);   // [測定用の物差し] 入る量だけ
                        if (Debug.unityLogger.logEnabled) Debug.Log($"[廃庭の霧吹き] 敵の攻撃に合わせて毒 {pd} → 敵HP {enemyHP}");
                    }
                }
                // --- 敵攻撃: 基礎×段階倍率 + β×ロール − ブロック (下限0) → 被ダメ修飾チェーン ---
                //   敵の OnPreDealDamage は下の ProcessDamage (fireEnemyDealTriggers: true) の中で鳴らす (2026-11-11 #104)。
                //   旧: ここ (playerWonRoll がプレイヤー攻撃用のまま) で鳴らしており、 〈剛力〉〈闇技〉の条件が立たず、
                //   立っても ProcessDamage の finalDamage = lossBase に上書きされていた。
                if (ctx != null && !string.IsNullOrEmpty(ctx.bossId))
                    BossDmgDiag.RecordTurn(ctx.bossId, currentEnemy != null ? currentEnemy.displayName : ctx.bossId);
                //   〈狂暴化〉(51T〜): 主攻撃はシールド・被ダメの軽減の鎖 (ProcessDamage 以降) を通さない ── 鎖には 0 を流し、 HP を減らす直前に攻撃値をそのまま入れる
                bool guardless = ctx != null && ctx.enemyAttackIgnoresGuard;
                if (!guardless) { jgAttack = enemyAtkValue; jgGuard = blockSum + ctx.consShield; }
                int lossBase = guardless ? 0 : Math.Max(0, enemyAtkValue - blockSum);
                GuardDiag.Note(enemyAtkValue, enemyAtkValue, blockSum, lossBase);
                // ラン内のブロック実績。 **GuardDiag (バッチ累計) とは別に持つ** ──
                //   航行の危険度見積りが読むので、 ラン跨ぎの値を混ぜると決定性が壊れる。
                {
                    var brun = GameLoop.GameManager.Instance?.Run;
                    if (brun != null && brun.Depth != MapSystem.FreeMove.FloorPlan.FarmFloor) { brun.blockSeenSum += blockSum; brun.blockSeenCount++; }
                }
                traceAtk = enemyAtkValue; traceBlock = blockSum; traceThrough = lossBase;
                traceEBase = currentEnemy != null ? currentEnemy.EffectiveBaseAttack : 0;
                traceERoll = ctx.enemyDiceTotal;
                traceEsc = currentEnemy != null
                    ? Escalation.GetMultiplier(currentEnemy.EffectiveEscalationProfile, escTurn) : 1f;
                traceRaw = ctx.rawEnemyDiceTotal;
                traceBonus = ctx.enemyDiceTotalBonus;
                traceBossBonus = ctx.bossDiceBonus;
                // [計装] 7層p4 だけ、 攻撃値の内訳をターン帯ごとに積む。
                //   p1〜p3 が 9T で 7 しか削らないのに p4 が 14T で 90 削る理由を、
                //   素火力 / ダイス合計 / 遺物 / ブロック貫通 に割って見る (と、 〈停滞する時間〉で止まった端子の枚数)。
                if (ctx.bossId == GameLoop.BossIds.VescaFinal)
                    GameLoop.RunChronicle.NoteP4Turn(
                        ctx.currentTurn,
                        currentEnemy != null ? currentEnemy.EffectiveBaseAttack : 0,
                        ctx.enemyDiceTotal,
                        _deck != null ? _deck.state.StoppedCount : 0,      // 〈停滞する時間〉で止まった端子の枚数 (2026-11-12〜・ダイス計の内訳ではない)
                        (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.VescaRelicPool.KeyDiceBonusThisTurn),
                        enemyAtkValue, blockSum, lossBase, ctx.massiveBleedStacks);
                ctx.playerWonRoll = false; ctx.playerLostRoll = true; // ProcessDamage 内で OnPreReceiveDamage を発火させる
                // attackerIsEnemy: true ＝ 会心判定を飛ばす。 これが無いと敵の攻撃が
                //   **プレイヤーの**会心率で会心し、 **プレイヤーの** criticalMultiplier で
                //   増幅される (§6-10 敵会心の全廃は enemies.json の分子 0 だけでは担保できない)。
                var (rawTaken, counterFixed, _) =
                    psm.ProcessDamage(lossBase, 0, 0f, attackerIsEnemy: true, fireEnemyDealTriggers: true);
                int savedShieldPrimary = ctx.consShield;

                // [2026-11-26] 致死パリィ: ApplyLossDamageModifiers の破壊的副作用（OnShieldBreak・烈炎・不抜の聖紋破棄等）
                // および痛覚遮断剤クランプより前にドライラン試算して致死判定を行う。
                {
                    int estTaken = EstimateLossDamage(rawTaken, floorMod, ctx, roleOutcome, guardless, enemyAtkValue, includePrimaryNegates: true, out int estShieldAfter);
                    int estBlazeRaw = BlazeBurstAt(currentEnemy, ctx.currentTurn, BlazeStacks(ctx));
                    int estBlazeNet = estBlazeRaw > 0 && CombatContext.ShieldAbsorbsUnmitigable && estShieldAfter > 0
                        ? Math.Max(0, estBlazeRaw - estShieldAfter) : estBlazeRaw;
                    int estTotalLethal = estTaken + Math.Max(0, ctx.fixedDamageToPlayer) + estBlazeNet;
                    if (ShouldAttemptLethalParry(estTotalLethal))
                    {
                        var parryRun = GameLoop.GameManager.Instance?.Run;
                        int parrySucc = parryRun != null ? parryRun.lethalParrySuccessCount : 0;
                        bool parryOk;
                        if (CanPauseForManualParry())
                        {
                            _pause.SetLethalParry(LethalParry.WindowFramesFor(parrySucc), LethalParry.WindowSecondsFor(parrySucc), parrySucc);
                            yield return _pause;
                            parryOk = _pause.parrySucceeded;
                        }
                        else parryOk = RollAutoLethalParry(parrySucc);
                        if (ResolveLethalParryOutcome(ctx, parryRun, parrySucc, parryOk, savedShieldPrimary, isSecondary: false))
                        {
                            ctx.daggerArmed = false;
                            ctx.accumulatedValues.Remove(GameLoop.Consumables.OldLetterGuardKey);
                            takenApplied = 0; diagHitMain = 0; diagBurst = 0;
                        }
                    }
                }

                if (!LethalParry.InvincibleThisTurn)
                {
                    int takenDmg = ApplyLossDamageModifiers(rawTaken, floorMod, ctx, Math.Min(enemyAtkValue, blockSum));
                    parryBlocked += Math.Min(term.parryBlock, Math.Min(enemyAtkValue, blockSum));

                    // 役 (ADR-0010) の被ダメ側。 敵の直接攻撃パケットに置く。
                    //   fixedDamageToPlayer (毒・出血・反射) は別チャネルなので触らない ──
                    //   ここを含めると「攻撃していない敵の継続ダメージまで役で消える」ことになる。
                    takenDmg = ApplyRoleGuard(ctx, takenDmg, roleOutcome);

                    // 仕込み刃 (暗殺者): **使ったターンの被ダメを 0 にし、 その 5 倍を軽減不可で返す** (2026-09-22)。
                    //   旧仕様は「被弾するまで持ち越し・同値で返す」だった。 **効くのはこのターンだけ** ──
                    //   被弾しなくても失効させる (持ち越すと「いつか必ず 1 回は無傷」という保険になり、
                    //   使いどころの判断が消える)。 敵が行動不能のターンは上の分岐で失効させている。
                    if (ctx.daggerArmed)
                    {
                        if (takenDmg > 0)
                        {
                            int reflect = takenDmg * DaggerReflectMultiplier;
                            if (Debug.unityLogger.logEnabled) Debug.Log($"[{GameLoop.ClassStarter.DaggerId}] 被ダメ {takenDmg} を無効化 + 軽減不可 {reflect} (×{DaggerReflectMultiplier}) で反撃");
                            takenDmg = 0;
                            ctx.shieldCounterDamageThisTurn += reflect;
                            EnemyDamage.Apply(ref enemyHP, reflect, DamageChannel.ReflectDagger);
                        }
                        ctx.daggerArmed = false;
                    }

                    // 古い手紙 (2026-10-31): 使ったターンの被ダメを 0 にする (反撃は無い)。 仕込み刃と同じく
                    //   このターン限りで、 被弾しなくても失効する。 仕込み刃が先に 0 にしていれば何もしない。
                    if (ctx.GetAccumulated(GameLoop.Consumables.OldLetterGuardKey) > 0f)
                    {
                        if (takenDmg > 0) Debug.Log($"[{GameLoop.ItemIds.OldLetter}] 被ダメ {takenDmg} を無効化");
                        takenDmg = 0;
                        ctx.accumulatedValues.Remove(GameLoop.Consumables.OldLetterGuardKey);
                    }

                    // 整備パネル〈装甲〉r10〈不動〉: 1 回の攻撃で受けるダメージは最大 HP の 35% まで (2026-11-10)
                    takenDmg = ApplyArmorCapAndLamp(ctx, takenDmg);
                    if (guardless) takenDmg = enemyAtkValue;   // 〈狂暴化〉: 防御・ブロック・シールド・軽減を通さず HP へ

                    playerHP = Math.Max(0, playerHP - takenDmg);
                    takenApplied = takenDmg;
                    diagHitMain = takenDmg;   // [計装] 大技の被ダメ: 主攻撃の分 (防御・シールドの後)
                    GuardDiag.NoteCut7F(enemyAtkRaw, enemyAtkBeforeDefense, enemyAtkValue, blockSum, lossBase, takenDmg);   // [計装 2026-11-11]
                    // 〈長引く負傷〉: ラン中の累計被ダメを積む。 **最大HP の減少はここからは行わない** ──
                    //   戦闘中に最大HP を削ると、 予告に無い形でその場の生死が変わる。 精算は戦闘終了時。
                    if (takenDmg > 0)
                    {
                        var lwAccRun = GameLoop.GameManager.Instance?.Run;
                        if (lwAccRun != null) lwAccRun.lingeringWoundDamageAccum += takenDmg;
                    }

                    ctx.playerDamageThisTurn += takenDmg;
                    ctx.AddPlayerDamageSource(ctx.lastDamageCause, takenDmg);
                    if (ctx.fixedDamageToPlayer > 0)
                    {
                        int fixedTaken = ctx.fixedDamageToPlayer;
                        playerHP = Math.Max(0, playerHP - fixedTaken);
                        takenApplied += fixedTaken;
                        ctx.playerDamageThisTurn += fixedTaken;
                        ctx.AddPlayerDamageSource(ctx.lastDamageCause, fixedTaken);
                    }

                    // 灰燼の王の大技〈業火〉(2026-11-14): 烈炎の数 × BlazeBurstPerStack を軽減無視で入れ、 烈炎を 0 に (業火のターンだけ・旧い形では大技が無いので何もしない)
                    diagBlazeStacks = BlazeStacks(ctx);   // [計装] 撃つ前の烈炎の数 (読むだけ)
                    diagBurst = ApplyBlazeBurst(ctx);
                    takenApplied += diagBurst;

                    // 痛覚遮断剤 (狂戦士) post-clamp (旧法と同一)
                    if (ctx.painkillerArmedThisTurn && playerHP <= 0)
                    {
                        Debug.Log("[痛覚遮断剤] post-clamp: HP=1 復帰");
                        playerHP = 1;
                        ctx.playerCurrentHP = 1;
                        GameLoop.LastStand.RecordExternalRevival(GameLoop.LastStand.RevivalKind.Painkiller, playerMaxHP, 1, playerMaxHP);
                    }
                    ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP);

                    // [計測] 7層でこのターンにプレイヤーが落ちたなら、 出ていた遺物を致死側へ計上する。
                    if (playerHP <= 0 && IsVescaBossId(ctx.bossId))
                        BossDmgDiag.V7Death(ctx.vescaDrawnRelics);

                    ctx.playerCurrentHP = playerHP;
                    ApplyVescaOnHitEffects(ctx, takenApplied);
                    CheckPostPlayerHpLoss(ctx);

                    // 反撃固定ダメ (Counter/Riposte 等)
                    if (counterFixed > 0)
                    {
                        ctx.shieldCounterDamageThisTurn += counterFixed;
                        EnemyDamage.Apply(ref enemyHP, counterFixed, DamageChannel.CounterFixed);
                    }

                    SyncHPToContext(ctx);
                    ctx.finalDamage = takenDmg;
                    psm.FireEnemyTrigger(PassiveSkillTrigger.OnPostDealDamage);
                    SyncHPFromContext(ctx);
                }
            }
            // **旧: else で OnPostReceiveDamage を焚いていた (2026-09-09 撤去)。**
            //   この else は「敵が死んでいて攻撃しなかった」枝で、 被弾の通知には使えない
            //   (死亡ターンにしか鳴らない)。 正しい発火点は上の enemyHP 減算直後へ移した。

            // ============================================================
            //  2 体戦 (2026-08-28)
            // ============================================================
            // 敵〈多頭攻撃〉(2026-11-11 #104): プレイヤーが攻撃よりブロックに多く挿したターン、 敵の攻撃が 2 回になる。
            //   2 回目は 1 回目と同じ攻撃値で、 〈連撃〉と同じパケットに載せる (ブロックは 2 回とも全額効く)。
            //   挿し方で決まるので、 配線の前の予告 (secondaryAttackValue) には載らない ── 条件は敵の説明文に書いてある。
            //   2 体戦・〈連撃〉で既に 2 回目がある時は増やさない (3 回にしない)。
            if (primaryAttacked && !_twinStrikeThisTurn && !(secondaryEnemy != null && secondaryHP > 0)
                && ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.MutualKeys.EnemyDoubleOnBlockHeavy) > 0f
                && ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.MutualKeys.BlockDiceCount)
                 > ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.MutualKeys.AttackDiceCount)
                && enemyAtkValue > 0)
            {
                _secondaryAtkThisTurn = enemyAtkValue;
                secondaryAtkBeforeDefense = enemyAtkBeforeDefense;
                _twinStrikeThisTurn = true;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[多頭攻撃] ブロックの個数が攻撃より多い ── {currentEnemy.displayName} が 2 回攻撃 ({enemyAtkValue} × 2)");
            }
            _inPrimaryMirrorWindow = false;
            if ((secondaryEnemy != null && secondaryHP > 0) || (_twinStrikeThisTurn && primaryAttacked))
            {
                bool twinOnly = !(secondaryEnemy != null && secondaryHP > 0);
                // --- (a) 与ダメージは 2 体目にも全額入る ---
                //   標的選択は無い。 撃破ターンは和ではなく max になるので**戦闘長は伸びず**、
                //   エスカレーションも 1 体戦と同じ速さでしか進まない。 増えるのは被ダメだけ。
                int mirrored = twinOnly ? 0 : Math.Max(0, primaryHpBeforeDamage - enemyHP);
                if (mirrored > 0)
                {
                    secondaryHP = Math.Max(0, secondaryHP - mirrored);
                    if (secondaryHP == 0)
                        if (Debug.unityLogger.logEnabled) Debug.Log($"[2体戦] {secondaryEnemy.displayName} 撃破 (相殺ダメージ {mirrored})");
                }

                // --- (b) 2 体目の攻撃 = 独立した 2 つ目のパケット ---
                //   **ブロックは各パケットから全額引く (倍率なし)。** 1 本のプールを分配すると
                //   防御配線が成立しなくなるため、 2 回引く形を採る (2026-08-28 決定)。
                if ((twinOnly || secondaryHP > 0) && playerHP > 0 && !enemyStunnedThisTurn && !LethalParry.InvincibleThisTurn)
                {
                    secondaryAttacked = true;
                    // 予告で開示済みの値をそのまま使う (ここで振り直さない)。
                    int secAtkValue = _secondaryAtkThisTurn;
                    int secLossBase = Math.Max(0, secAtkValue - blockSum);

                    ctx.playerWonRoll = false; ctx.playerLostRoll = true;
                    var (secRawTaken, _, _) =
                        psm.ProcessDamage(secLossBase, 0, 0, attackerIsEnemy: true);
                    int savedShieldSec = ctx.consShield;

                    int estSecTaken = EstimateLossDamage(secRawTaken, floorMod, ctx, roleOutcome, guardless: false, secAtkValue, includePrimaryNegates: false, out _);
                    if (ShouldAttemptLethalParry(estSecTaken))
                    {
                        var parryRun = GameLoop.GameManager.Instance?.Run;
                        int parrySucc = parryRun != null ? parryRun.lethalParrySuccessCount : 0;
                        bool parryOk;
                        if (CanPauseForManualParry())
                        {
                            _pause.SetLethalParry(LethalParry.WindowFramesFor(parrySucc), LethalParry.WindowSecondsFor(parrySucc), parrySucc);
                            yield return _pause;
                            parryOk = _pause.parrySucceeded;
                        }
                        else parryOk = RollAutoLethalParry(parrySucc);
                        ResolveLethalParryOutcome(ctx, parryRun, parrySucc, parryOk, savedShieldSec, isSecondary: true);
                    }

                    int secTaken = 0;
                    if (!LethalParry.InvincibleThisTurn)
                    {
                        secTaken = ApplyLossDamageModifiers(secRawTaken, floorMod, ctx, Math.Min(secAtkValue, blockSum));
                        parryBlocked += Math.Min(term.parryBlock, Math.Min(secAtkValue, blockSum));

                        // 役の被ダメ側は 1 体目と**同じ扱い**にする。 片方にしか効かないと
                        //   〈守り〉の価値が 2 体戦でだけ半減してしまう。
                        secTaken = ApplyRoleGuard(ctx, secTaken, roleOutcome);
                        secTaken = ApplyArmorCapAndLamp(ctx, secTaken);   // 〈装甲〉r10〈不動〉・〈無害灯〉 (1 体目で使っていれば何もしない)

                        if (secTaken > 0)
                        {
                            int minHp = ctx.painkillerArmedThisTurn ? 1 : 0;
                            playerHP = Math.Max(minHp, playerHP - secTaken);
                            takenApplied += secTaken;
                            ctx.playerCurrentHP = playerHP;
                            ctx.playerDamageThisTurn += secTaken;
                            ctx.AddPlayerDamageSource(ctx.lastDamageCause, secTaken);
                            ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP);
                        }
                        CheckPostPlayerHpLoss(ctx);
                    }
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[{(twinOnly ? "連撃" : "2体戦")}] {(twinOnly ? currentEnemy.displayName : secondaryEnemy.displayName)} 攻撃 {secAtkValue} − ブロック {blockSum} "
                            + $"→ 被ダメ {secTaken} (HP {playerHP})");
                }
            }

            // 盾〈黎明〉(OnTurnEnd) が読む: 敵が放った直接攻撃の防御前の合計と、 敵の攻撃で減った HP。
            //   パッシブ由来のダメージ (審判の炎等) は軽減前の側には数えないが、 HP が減っていれば不成立になる。
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.EnemyAtkPreDefense] =
                (primaryAttacked ? enemyAtkBeforeDefense : 0) + (secondaryAttacked ? secondaryAtkBeforeDefense : 0);
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Effects.MutualKeys.HpLossFromEnemy] = takenApplied;
            ctx.prevTurnEnemyHpLoss = takenApplied;
            LastTurnEnemyAttacked = primaryAttacked || secondaryAttacked;
            LastTurnJustGuard = false;
            // 【ジャスト防御】(2026-11-21・ShieldCore): 1 体目の攻撃 E > 0・敵の攻撃で HP を 1 も失っていない・E ≤ ブロック + シールド ≤ E + 許容幅
            if (!LethalParry.InvincibleThisTurn && takenApplied <= 0 && _deck != null && ShieldCore.IsJustGuard(jgAttack, jgGuard, ShieldCore.Width(_deck.state.shieldItems)))
            {
                LastTurnJustGuard = true;
                ItemSystem.PassiveSkills.Effects.Shd.NoteJustGuard(ctx, jgAttack, jgGuard);
                // 挑戦カード〈見切り〉: ジャスト防御の時、 敵へ防御無視の反撃 N (固定ダメージ・最終与ダメ倍率とダウンの倍率は HP を減らす口が掛ける)
                if (CardRules.JustCounter > 0 && enemyHP > 0)
                {
                    ctx.shieldCounterDamageThisTurn += CardRules.JustCounter;
                    EnemyDamage.Apply(ref enemyHP, CardRules.JustCounter, DamageChannel.JustCounter);
                    ctx.enemyCurrentHP = enemyHP;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[見切り] ジャスト防御 → 反撃 {CardRules.JustCounter} (敵 HP {enemyHP})");
                }
            }
            BossDownDiag.NoteEnemyTurn(diagHeavyKind, takenApplied);   // [診断 2026-11-14] 大技 / 小技のターンの被ダメ (防御・シールドの後)
            FightEndDiag.NoteEnemyTurn(diagHeavyKind, primaryAttacked, takenApplied);   // [計装 2026-11-18] 戦闘の終わりの診断 (読むだけ)
            if ((diagHeavyKind == 0 || diagHeavyKind == 2) && primaryAttacked)   // [計装 2026-11-14] 大技の被ダメ (実際に撃った大技 / 小技のターン)
                HeavyHitDiag.NoteHit(diagHeavyKind, enemyAtkBeforeDefense, takenApplied, playerMaxHP, diagHpBeforeEnemy, playerHP <= 0, blockDiceCount,
                                     diagHitMain, diagBurst, diagHeavyKind == 0 ? diagBlazeStacks : 0);
            _diagChargeTurn = diagHeavyKind == 1;

            // 踏みとどまり 2 回目 ── 反射 (返しの盾/コントラタック/鏡写し) と反撃固定ダメは
            //   敵の攻撃解決の**中**でヴェスカの HP を削るため、 1 回目の clamp より後に走る。
            //   1 回目を敵攻撃より前に置くのは、 致死打で `enemyHP > 0` が落ちて
            //   **ヴェスカがそのターンを丸ごと飛ばす**のを防ぐため (踏みとどまった以上は殴り返す)。
            //   よってこの 2 点セットで 1 ターン分を覆う。 ClampToThreshold は冪等。
            // (臨界の攻撃に挿した出目の半分は 2026-11-25 から配線のとき = 攻撃の前に溜める・CombatManager.Terminals の ApplyTerminalOutcome)
            // 攻撃の後に品が預けた敵へのダメージ (Kw.DamageEnemy) をここで通す。 踏みとどまりの clamp より前。
            FlushPendingEnemyDamageAndSlowBlade(ctx);
            if (!roleOutcome.yachtFired)
                ClampDivineTalentThreshold(ctx);
            ctx.enemyCurrentHP = enemyHP;
            EnemyHpLedger.CtxOverwritten();
            ctx.accumulatedValues[ItemSystem.PassiveSkills.Keywords.Kw.ResolvingKey] = 0;   // 以降は品が HP を直接減らす

            // [M10] ターン中の援護与ダメージ (開始・配線・攻撃命中分) を航行 DPR (navDealt) および収支 (balance) へ算入する
            int supTurnDmg = ctx.supportState.turnDamage;
            if (supTurnDmg > 0) ctx.lastPlayerDamage += supTurnDmg;

            AccumulateRunCombatTotals(ctx);
            CombatStats.RecordTurn(ctx, attackDiceCount, blockDiceCount, chargeDiceCount, blockSum, enemyAtkValue);
            EnemyHpLedger.NoteWiring(attackDiceCount, blockDiceCount, chargeDiceCount);   // [計装 2026-11-10] 戦闘ごとの配線の集計

            // --- 収支トリガー (柱2: OnRollWin/Lose の再定義 = 収支±のターン。解決後に発火) ---
            int balance = (dealtDmg + dealtFixed + supTurnDmg) - takenApplied;
            // [計装] 対象層のボス戦だけターン単位で残す (BossCombatTrace)。 既定は無効。
            //   **収支が確定した後**に置く ── 与ダメ/被ダメの最終値がここで揃う。
            BossCombatTrace.NoteTurn(ctx.currentTurn, traceAtk, traceBlock, traceThrough,
                takenApplied, dealtDmg + dealtFixed, playerHP, enemyHP,
                traceEBase, traceERoll, traceEsc, attackSum, actualPlayerDiceCount,
                traceRaw, traceBonus, traceBossBonus,
                currentEnemy != null ? currentEnemy.maxHP : 0);
            if (FightTrace.Enabled)   // [計装 2026-11-05] 先頭の数ランの層 1 をターン単位で
                FightTrace.Turn(GameLoop.GameManager.Instance?.Run?.Depth ?? 0, GameLoop.GameRng.RunIndex,
                    currentEnemy != null ? currentEnemy.id : "?", ctx.currentTurn,
                    playerDice, mutualWiring, attackSum, blockSum, traceAtk, traceThrough, takenApplied,
                    dealtDmg + dealtFixed, playerHP, playerMaxHP, enemyHP, ctx.GetCharge());
            ctx.playerWonRoll = balance > 0;
            ctx.playerLostRoll = balance < 0;
            result.playerWon = balance > 0;
            result.isDraw = balance == 0;
            if (Debug.unityLogger.logEnabled) Debug.Log($"[相互攻撃] T{ctx.currentTurn} 収支 {(balance >= 0 ? "+" : "")}{balance} " +
                      $"(与 {dealtDmg + dealtFixed} / 被 {takenApplied})");

            // 収支トリガーの中で敵のパッシブが動かす HP (〈尾撃〉〈地獄の業火〉〈重甲〉の固定ダメージ・シュヴァリエの反撃と「ボスへ 15」) を残す (2026-11-11 #104)。
            //   鳴らす前に ctx の HP を CombatManager の値へ揃え、 鳴らした後に拾う。 揃えるのは FinishTurnCommon の頭の書き戻しと同じ値
            //   なので、 それ以外の挙動は変わらない。 旧実装は ctx にだけ書かれ、 FinishTurnCommon の書き戻しで消えていた。
            int hpBeforeBalance = playerHP;
            SyncHPToContext(ctx);
            if (ctx.playerWonRoll)
                psm.FireEnemyTrigger(PassiveSkillTrigger.OnRollLose);
            else if (ctx.playerLostRoll)
                psm.FireEnemyTrigger(PassiveSkillTrigger.OnRollWin);
            else
                psm.FireEnemyTrigger(PassiveSkillTrigger.OnRollDraw);
            SyncHPFromContext(ctx);
            if (hpBeforeBalance > 0 && playerHP <= 0 && ItemSystem.PassiveSkills.Effects.UnyieldingHeat.TryPreventLethal(ctx, ref playerHP))
                enemyHP = ctx.enemyCurrentHP;
            CheckPostPlayerHpLoss(ctx);

            // 〈後の先〉: Resolve が入れた見込みを、 ブロックで実際に防いだ量へ直す (敵が攻撃しなかったターンは 0)
            SettleParry(term, parryBlocked);
            // 端子の山札: 撃破のボーナスと、 使い捨て・影写し・火葬の剣・保持の反映
            FinishTerminalTurn(term);

            // --- 7. ターン終了処理 (共通終端) ---
            var turnResult = FinishTurnCommon(result, ctx);
            LastTurnShieldCounterDamage = LastTurnEnemyAttacked ? Math.Max(0, ctx.shieldCounterDamageThisTurn) : 0;

            // 逃げる: 生き残っていればここで戦闘を抜ける (敵を倒してしまった・倒れた場合は通常の決着)。
            if (_fleeRequested)
            {
                _fleeRequested = false;
                if (isCombatActive && playerHP > 0 && enemyHP > 0)
                {
                    LastCombatFled = true;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[逃げる] 戦闘から離脱 (HP {playerHP})");
                    FinishCombat();
                }
            }
            _stepResult = turnResult;
        }

        // ===========================================================
        //  ダメージ修飾チェーン（ExecuteTurn から分離。順序が結果を左右するため厳守）
        // ===========================================================

        /// <summary>[11]パッシブ由来の outgoing [12]業物 [13]メタ [14]<b>欠番</b>(旧 副次・2026-09-15 全廃)
        /// [15]遺物 [16]最終 outgoing</summary>

        private readonly double[] _bdAtCombatStart = new double[CombatStats.DamageBreakdown.Length];
        private bool _bd7F;

        /// <summary>ターンの被弾をランの累計へ足す (ゲーム処理)。
        /// ラン内の実被弾は航行の危険度見積りが読む (RunState.AverageFightDamage)。
        /// **ターンごとに足す** ── 戦闘開始/終了の HP 差だと回復で相殺されて過小になる。</summary>
        private static void AccumulateRunCombatTotals(CombatContext ctx)
        {
            var drun = GameLoop.GameManager.Instance?.Run;
            if (ctx == null || drun == null) return;
            if (drun.Depth == MapSystem.FreeMove.FloorPlan.FarmFloor) return;   // ファーム層 (0 層) は航行の見積りに混ぜない
            drun.fightDamageSum += ctx.playerDamageThisTurn;
            if (ctx.currentEnemyKind != EnemyKind.Boss)
            {
                drun.navTurns++;
                drun.navDealt += Math.Max(0, ctx.lastPlayerDamage);
                drun.navTaken += Math.Max(0, ctx.playerDamageThisTurn);
            }
        }

        /// <summary>構え (EnemyData.guardPeriod): ターンの頭で、 構えのターンは防御 +guardDefense、 その次のターンは防御 0 にする。
        /// 足した・引いた分だけを覚えて次のターンに差し戻すので、 鎧砕き・割れる装甲などで動いた分は残る。</summary>
        private void ApplyGuardCycle(CombatContext ctx)
        {
            if (ctx == null || currentEnemy == null || currentEnemy.guardPeriod <= 0) return;
            const string Key = "enemy.guardDelta";
            if (ctx.accumulatedValues.TryGetValue(Key, out var prev) && prev != 0f) ctx.enemyDefense = Math.Max(0, ctx.enemyDefense - (int)prev);
            int delta = 0;
            if (Escalation.IsGuardTurn(currentEnemy, ctx.currentTurn)) delta = Math.Max(0, currentEnemy.guardDefense);
            else if (Escalation.IsAfterGuardTurn(currentEnemy, ctx.currentTurn)) delta = -ctx.enemyDefense;      // 構えを解いた隙
            ctx.enemyDefense = Math.Max(0, ctx.enemyDefense + delta);
            ctx.accumulatedValues[Key] = delta;
        }

        private static int SumInts(List<int> list)
        {
            int sum = 0;
            for (int i = 0; i < list.Count; i++) sum += list[i];
            return sum;
        }

        private int ExecuteEnemy(DamageChannel channel)
        {
            int left = enemyHP;
            enemyHP = 0;
            EnemyDamage.RecordExecution(channel, left);
            return left;
        }

        private void ClampDivineTalentThreshold(CombatContext ctx)
        {
            int hpBeforeClamp = enemyHP;
            enemyHP = ItemSystem.PassiveSkills.Effects.DivineTalent.ClampToThreshold(
                ctx, enemyHP, currentEnemy != null ? currentEnemy.maxHP : ctx.enemyMaxHP);
            EnemyHpLedger.Restore(enemyHP - hpBeforeClamp);   // [計装] 踏みとどまりで戻した
        }

        private int ApplyArmorCapAndLamp(CombatContext ctx, int takenDmg)
        {
            int cap = MetaProgression.MetaBuffApplicator.GetArmorHitCap(playerMaxHP);
            if (cap > 0 && takenDmg > cap) takenDmg = cap;
            return ItemSystem.PassiveSkills.Effects.HarmlessLamp.Apply(ctx, takenDmg);
        }

        private bool ShouldAttemptLethalParry(int incomingDamage)
            => GameLoop.GameHooks.LethalParryEnabled && !LethalParry.InvincibleThisTurn && incomingDamage >= playerHP && playerHP > 0;

        private bool CanPauseForManualParry()
            => _interactiveTurn && GameLoop.GameHooks.ManualParrySetting && !Application.isBatchMode;

        private bool RollAutoLethalParry(int parrySucc)
            => GameLoop.GameRng.Chance(LethalParry.AutoParryChance(parrySucc), "combat.parry", RngIdx(4));

        private static bool ResolveLethalParryOutcome(CombatContext ctx, GameLoop.RunState parryRun, int parrySucc, bool parryOk, int savedShield, bool isSecondary)
        {
            if (parryOk)
            {
                if (parryRun != null) parryRun.lethalParrySuccessCount = parrySucc + 1;
                LethalParry.OnParrySucceeded(parrySucc + 1);
                ctx?.RestoreShieldRaw(savedShield);
                if (Debug.unityLogger.logEnabled)
                {
                    string prefix = isSecondary ? $"2撃目・{parrySucc + 1}回目" : $"{parrySucc + 1}回目・猶予{LethalParry.WindowFramesFor(parrySucc)}f";
                    Debug.Log($"[致死パリィ] 成功{(isSecondary ? "(" : " (")}{prefix}) → このターン完全無敵・次ターン〈決死〉+{LethalParry.DesperateBonusPct(parrySucc + 1)}%");
                }
                return true;
            }
            LethalParry.OnParryFailed(parrySucc);
            return false;
        }

        /// <summary>開幕援護中にヴェスカ段階 HP が 0 へ達した場合、旧敵スナップショットを保存して次段階へ進める。</summary>
        private bool TryAdvanceVescaAtTurnStart(CombatContext ctx, int boon, ref int stageEntryHp)
        {
            if (enemyHP > 0 || playerHP <= 0) return false;
            var prevEnemy = currentEnemy;
            int prevMaxHp = EnemyMaxHP;
            int prevHp = stageEntryHp;
            if (!TryAdvanceVescaChain()) return false;
            if (TurnStartVescaPrevEnemy == null)
            {
                TurnStartVescaPrevEnemy = prevEnemy;
                TurnStartVescaPrevHp = prevHp;
                TurnStartVescaPrevMaxHp = prevMaxHp;
            }
            ctx.phaseStartTurn = ctx.currentTurn;
            Escalation.PhaseStartTurn = ctx.phaseStartTurn;
            TenyoHeavy.OnStageSwap(currentEnemy, Math.Max(0, ctx.currentTurn - 1));
            if (boon != 0)
            {
                int ss = GameLoop.GateBoons.StageShield(boon);
                if (ss > 0) ctx.consShield += ss;
                int sc = GameLoop.GateBoons.StageCharge(boon);
                if (sc > 0) ctx.AddCharge(sc);
            }
            ctx.supportState.enemyDefense = ctx.enemyDefense;
            stageEntryHp = enemyHP;
            return true;
        }

        /// <summary>援護の軸のターン開始処理 (<see cref="ApplyGuardCycle"/> の直後・敵予告生成の直前)。
        /// 1. 〈無尽の矢筒〉毎ターン【装填】+1 → 2. 〈残響の音叉〉支援砲火 → 3. 5 層〈門〉号令の毎ターン【装填】。
        /// 各段でヴェスカ段階移行を評価し、〈天与の才〉常時クランプ後に敵死亡なら即座にターンを勝利終了させて true を返す。</summary>
        private bool ApplySupportTurnStart(CombatContext ctx, GameLoop.RunState run)
        {
            if (ctx == null) return false;
            var items = ctx.supportState.items;
            int boon = run?.gateBoon ?? 0;
            int gateAmmo = boon != 0 && GameLoop.GateBoons.RelicKind(boon) == GameLoop.GateBoons.KindRole
                ? GameLoop.GateBoons.SupportTurnAmmo(GameLoop.GateBoons.RelicTier(boon)) : 0;
            if (items == SupportItems.None && gateAmmo <= 0) return false;
            if (enemyHP <= 0) return false;

            ctx.supportState.enemyDefense = ctx.enemyDefense;
            int stageEntryHp = enemyHP;
            int shotsBefore = ctx.supportState.battleShotsFired;

            if (SupportCore.Has(items, SupportItems.BottomlessQuiver))
            {
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.BottomlessTurnStartAmmo, fromOtherRelic: false);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
                RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportBottomlessQuiver);
                if (enemyHP <= 0) TryAdvanceVescaAtTurnStart(ctx, boon, ref stageEntryHp);
            }

            if (enemyHP > 0 && SupportCore.Has(items, SupportItems.TuningFork) && ctx.supportState.prevTurnDamage >= SupportCore.TuningForkDamageNeed)
            {
                if (SupportCore.EnqueueTuningForkEcho(ref ctx.supportState) > 0)
                {
                    DrainSupportQueue(ctx);
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportTuningFork);
                    // [H1] 音叉でヴェスカ段階を撃破した直後に次段階へ進め、後続の門恩恵 KindRole 装填・余剰射撃の消失を防ぐ
                    if (enemyHP <= 0) TryAdvanceVescaAtTurnStart(ctx, boon, ref stageEntryHp);
                }
            }

            if (gateAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, gateAmmo, fromOtherRelic: false);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
                if (enemyHP <= 0) TryAdvanceVescaAtTurnStart(ctx, boon, ref stageEntryHp);
            }

            // ターン開始時の発射で〈制圧の煙幕弾〉が立った場合は予告生成より前に enemyAtkCutPct へ織り込む
            if (_supportSmokePendingThisTurn)
            {
                _supportSmokePendingThisTurn = false;
                float cutRatio = SupportCore.SmokeCutPctFor(Escalation.IsHeavyTurn(currentEnemy, ctx.currentTurn)) / 100f;
                ctx.enemyAtkCutPct = 1f - (1f - ctx.enemyAtkCutPct) * (1f - cutRatio);
            }

            // [H3] ターン開始時の援護着弾後（HP > 0 のまま閾値未満に落ちた場合を含む）も常時〈天与の才〉をクランプする
            if (ctx.supportState.battleShotsFired > shotsBefore)
            {
                ClampDivineTalentThreshold(ctx);
                ctx.enemyCurrentHP = enemyHP;
                EnemyHpLedger.CtxOverwritten();
            }

            if (enemyHP <= 0 && playerHP > 0)
            {
                TryAdvanceVescaAtTurnStart(ctx, boon, ref stageEntryHp);
                if (enemyHP <= 0)
                {
                    ctx.painkillerProcced = false;
                    if (secondaryHP > 0) secondaryHP = 0;
                    ctx.accumulatedValues[ItemSystem.PassiveSkills.Keywords.Kw.ResolvingKey] = 0;
                    var winRes = new TurnResult
                    {
                        turnNumber = ctx.currentTurn,
                        playerWon = true,
                        isDraw = false,
                        playerHPAfter = playerHP,
                        enemyHPAfter = 0,
                    };
                    turnLog.Add(winRes);
                    OnTurnEnd?.Invoke(winRes);
                    MetaProgression.Achievements.AchievementService.NoteTurnEnded(winRes, ctx);
                    LogTurnResult(winRes);
                    FinishCombat();
                    _stepResult = winRes;
                    return true;
                }
            }
            return false;
        }
    }
}
