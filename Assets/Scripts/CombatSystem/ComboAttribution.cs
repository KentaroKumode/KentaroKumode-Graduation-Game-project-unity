using System;
using System.Collections.Generic;
using System.Globalization;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using UnityEngine;

namespace CombatSystem
{
    /// <summary>完全版コンボ演出 Layer 1: 攻撃寄与ステップの演算種別。</summary>
    public enum ComboOp
    {
        /// <summary>基礎攻撃値への加算 (+N)。</summary>
        AddBase,
        /// <summary>倍率の独立乗算 (×M: 端子別枠倍率・決死・脆弱・狂暴化・非会心/徒労ペナルティ等)。</summary>
        MulMult,
        /// <summary>倍率プールへの割合加算 (+P%: 与ダメ%池・最終与ダメ%池・非会心%池)。</summary>
        AddMult,
        /// <summary>会心倍率 (基礎会心倍率およびアイテム・練気・超過会心による加算)。</summary>
        CritMult,
        /// <summary>ボスダウン倍率 (ダウン×2.0 / 大ダウン等)。</summary>
        DownMult,
    }

    /// <summary>1 攻撃ダメージへの個別寄与ステップ（Layer 2 UI 描画契約）。</summary>
    public struct ComboStep
    {
        /// <summary>アイコン取得キー（<c>Game2DKit.ItemIcon(itemId)</c> 対応。非アイテム要素は <c>""</c>）。</summary>
        public string itemId;
        /// <summary>UI コールアウト表示名（液晶ドット字に全文字収録済み）。</summary>
        public string displayName;
        /// <summary>UI 表示用デルタ文字列（例: <c>"+12"</c>, <c>"×1.5"</c>, <c>"+50%"</c>, <c>"会心×2.0"</c>, <c>"会心+0.4"</c>, <c>"ダウン×2.0"</c>）。</summary>
        public string deltaText;
        /// <summary>演算種別。</summary>
        public ComboOp op;
        /// <summary>寄与量（AddBase: 基礎加算量, AddMult: 割合加算 0.50=+50%, MulMult/DownMult: 乗算係数, CritMult: 会心基礎倍率または加算値）。</summary>
        public float delta;
        /// <summary>v4 青帯へ並べる実アイテム寄与か（秘宝・装備武器スキル・装備賽・消耗品）。非アイテム（会心基礎・ダウン・役・端子・整備盤等）は false。</summary>
        public bool isItem;
        /// <summary>このステップ適用後の基礎攻撃値。</summary>
        public int baseAfter;
        /// <summary>このステップ適用後の累計実効倍率。</summary>
        public float multAfter;
    }

    /// <summary>1 撃分の完全なダメージ寄与トレース（<c>CombatManager.LastHits</c> と 1 対 1 対応）。</summary>
    public sealed class AttackComboTrace
    {
        /// <summary>0 始まりの撃通番（<c>CombatManager.LastHits[hitIndex]</c> と一致）。</summary>
        public int hitIndex;
        /// <summary>寄与ステップ適用前の初期基礎攻撃値。</summary>
        public int initialBase;
        /// <summary>全基礎加算ステップ適用後の最終基礎攻撃値（会心・倍率適用直前の値）。</summary>
        public int finalBase;
        /// <summary>全倍率ステップ適用後の最終累計実効倍率（防御・敵軽減前）。</summary>
        public float finalMult;
        /// <summary>全プレイヤー倍率適用後・敵軽減パッシブおよび敵防御適用直前の実ダメージ。</summary>
        public int preDefenseDamage;
        /// <summary>敵防御・敵軽減・ヴェスカ守り等を通過し最終的に適用された実ダメージ（<c>CombatManager.LastHits[hitIndex].dmg</c> と一致）。</summary>
        public int finalDamage;
        /// <summary>この撃に実際に適用された実効敵防御値（防御無視・完全貫通時は 0）。</summary>
        public int enemyDefense;
        /// <summary>敵の元の防御値（<c>ctx.enemyDefense</c>）。</summary>
        public int rawEnemyDefense;
        /// <summary>敵防御で軽減されたダメージ量。</summary>
        public int defenseMitigated;
        /// <summary>敵の軽減パッシブ・ヴェスカ守り等で軽減されたダメージ量。</summary>
        public int enemyMitigated;
        /// <summary>会心したか（<c>CombatManager.LastHits[hitIndex].crit</c> と一致）。</summary>
        public bool isCrit;
        /// <summary>【再起動】ホログラム撃か（<c>CombatManager.LastHitReboots[hitIndex]</c> と一致）。</summary>
        public bool isHologram;
        /// <summary>この撃に実際に適用された実効会心倍率（非会心時は 1f）。</summary>
        public float critMultiplier;
        /// <summary>この撃に実際に適用されたボスダウン倍率（非ダウン時は 1f）。</summary>
        public float downMultiplier;
        /// <summary>この撃の発生元端子 ID（<c>短剣〈連刃〉</c> は <c>"連刃"</c>、不明は <c>""</c>）。</summary>
        public string terminalId;
        /// <summary>基礎加算系 → 倍率系（与ダメ%池 → 独立乗算 → 最終与ダメ%池 → 会心/非会心 → 徒労/ダウン/決死/脆弱/狂暴化）の寄与ステップ列。</summary>
        public List<ComboStep> steps = new List<ComboStep>();

        /// <summary>青帯対象（<c>isItem == true</c>）のステップ数。</summary>
        public int ItemStepCount
        {
            get
            {
                int n = 0;
                if (steps != null)
                    for (int i = 0; i < steps.Count; i++)
                        if (steps[i].isItem) n++;
                return n;
            }
        }
    }

    /// <summary>
    /// 完全版コンボ演出 Layer 1: 非破壊・記録専用の戦闘寄与トレーサー。
    ///
    /// <para><b>ゼロ影響・ゼロ GC 保証</b>:
    /// <list type="bullet">
    /// <item><c>#if HEADLESS</c> では <see cref="Recording"/> がコンパイル時定数 <c>false</c> となり、全フックがコンパイラにより除去される。</item>
    /// <item>通常ビルドでも BOT 駆動・バッチモード・診断実行中は <see cref="Recording"/> が <c>false</c> となり完全 0 アロケーションでスキップする。</item>
    /// <item>戦闘の計算式・乱数消費・HP・セーブデータには一切触れない。</item>
    /// </list></para>
    /// </summary>
    public static class ComboAttribution
    {
        /// <summary>テスト・検証から明示的に記録を強制有効化するフラグ（HEADLESS ビルドでは <see cref="Recording"/> は常に定数 false）。</summary>
        public static bool ForceRecord;

        /// <summary>コンボ寄与トレースを記録するか。HEADLESS ビルドではコンパイル時定数 false。</summary>
#if HEADLESS
        public const bool Recording = false;
#else
        public static bool Recording =>
            ForceRecord || (!GameHooks.BotDriving && !Application.isBatchMode && !CombatDiag.DiagnosticsEnabled);
#endif

        private static readonly AttackComboTrace[] EmptyTraces = Array.Empty<AttackComboTrace>();

        /// <summary>直近に解決したターンの各撃トレース一覧（<c>CombatManager.LastHits</c> と 1 対 1・読み取り専用）。</summary>
        public static IReadOnlyList<AttackComboTrace> LastTurnTraces => _state != null ? (IReadOnlyList<AttackComboTrace>)_state.lastTurnTraces : EmptyTraces;

        /// <summary><see cref="LastTurnTraces"/> が対応するターン番号（<c>CombatManager.LastHitsTurn</c> と一致・未記録は -1）。</summary>
        public static int LastTurnNumber => _state != null ? _state.lastTurnNumber : -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ForceRecord = false;
            _state?.ResetAll();
        }

        /// <summary>全記録バッファを初期化する（テスト・ドメインリロード用）。</summary>
        public static void Clear()
        {
            _state?.ResetAll();
        }

        // ============================================================
        //  内部状態（ThreadStatic・再入安全・Recording == false 時は未確保）
        // ============================================================

        private enum Phase { Idle, TurnSetup, HitPreCrit, HitPostCrit, PostAttack }

        private struct Entry
        {
            public string itemId;
            public string displayName;
            public bool isItem;
            public float value;
        }

        private struct TermBaseEntry
        {
            public int hitIndex; // -1 = 全通常撃, -2 = 最初の1撃のみ, >=0 = 特定撃
            public string itemId;
            public string displayName;
            public bool isItem;
            public int value;
        }

        private struct Snap
        {
            public int mutualAtk;
            public int firstHitAtk;
            public float atkDicePct;
            public float outgoing;
            public int hitOutPct;
            public int finalDmgPct;
            public int hitFinalDmgPct;
            public float critMul;
            public float nonCrit;
            public int finalDmg;
        }

        private struct ScopeFrame
        {
            public Snap before;
            public Snap child;
        }

        private sealed class RecorderState
        {
            public Phase phase = Phase.Idle;
            public int lastTurnNumber = -1;
            public readonly List<AttackComboTrace> lastTurnTraces = new List<AttackComboTrace>(8);
            public readonly List<AttackComboTrace> pendingTurnTraces = new List<AttackComboTrace>(8);

            // 戦闘持続（例: 防人の軍標による ctx.finalDamagePct）
            public readonly List<Entry> combatFinalPct = new List<Entry>(4);

            // ターン単位バッファ
            public float baseCritAtTurnStart = 2.0f;
            public readonly List<Entry> turnBaseAll = new List<Entry>(16);
            public readonly List<Entry> turnBaseHit0 = new List<Entry>(8);
            public readonly List<Entry> turnAtkDicePct = new List<Entry>(4);
            public readonly List<TermBaseEntry> turnTermBase = new List<TermBaseEntry>(16);
            public readonly List<Entry> turnOutgoing = new List<Entry>(16);
            public readonly List<Entry> turnTermMul = new List<Entry>(8);
            public readonly List<Entry> turnCritMul = new List<Entry>(16);
            public readonly List<Entry> turnNonCrit = new List<Entry>(4);
            public readonly List<int> attackDiceScaledByHit = new List<int>(8);

            // 撃単位作業バッファ
            public bool hitActive;
            public int hitSeqIndex;
            public int hitSourceIndex;
            public bool hitIsChain;
            public bool hitIsHologram;
            public string hitTerminalId = "";
            public int hitFinalBase;
            public bool hitIsCrit;
            public float hitEffCritMul = 1f;
            public float hitBaseCritMul = 2f;
            public float hitEnemyCritRed;
            public float hitExcessCritMul;
            public bool hitPinpointPenalty;
            public bool hitFocusMissPenalty;
            public float hitActualOutMul = 1f;
            public float hitActualTermMul = 1f;
            public int hitActualFinalPct;
            public int hitToilCutPct;
            public float hitDownMul = 1f;
            public bool hitDownIsBig;
            public float hitDesperateMul = 1f;
            public int hitPreDefenseDamage;
            public int hitEnemyMitigated;
            public int hitRawEnemyDefense;
            public int hitEffEnemyDefense;
            public int hitDefenseMitigated;
            public float hitVulMul = 1f;
            public float hitBerserkMul = 1f;

            public readonly List<Entry> hitBase = new List<Entry>(16);
            public readonly List<Entry> hitOutgoing = new List<Entry>(16);
            public readonly List<Entry> hitTermMul = new List<Entry>(8);
            public readonly List<Entry> hitFinalPct = new List<Entry>(16);
            public readonly List<Entry> hitCritMul = new List<Entry>(16);
            public readonly List<Entry> hitNonCrit = new List<Entry>(4);

            // 入れ子 RaiseKeyword 対応スコープスタック（固定長・0 GC）
            public ScopeFrame[] scopes = new ScopeFrame[16];
            public int scopeDepth;

            // マージ用一時バッファ（使い回し）
            public readonly List<Entry> mergeBuf = new List<Entry>(24);

            public void ResetAll()
            {
                phase = Phase.Idle;
                lastTurnNumber = -1;
                lastTurnTraces.Clear();
                pendingTurnTraces.Clear();
                combatFinalPct.Clear();
                ClearTurnBuffers();
                ClearHitBuffers();
                scopeDepth = 0;
            }

            public void ClearTurnBuffers()
            {
                baseCritAtTurnStart = 2.0f;
                turnBaseAll.Clear();
                turnBaseHit0.Clear();
                turnAtkDicePct.Clear();
                turnTermBase.Clear();
                turnOutgoing.Clear();
                turnTermMul.Clear();
                turnCritMul.Clear();
                turnNonCrit.Clear();
                attackDiceScaledByHit.Clear();
                pendingTurnTraces.Clear();
            }

            public void ClearHitBuffers()
            {
                hitActive = false;
                hitSeqIndex = 0;
                hitSourceIndex = 0;
                hitIsChain = false;
                hitIsHologram = false;
                hitTerminalId = "";
                hitFinalBase = 0;
                hitIsCrit = false;
                hitEffCritMul = 1f;
                hitBaseCritMul = 2f;
                hitEnemyCritRed = 0f;
                hitExcessCritMul = 0f;
                hitPinpointPenalty = false;
                hitFocusMissPenalty = false;
                hitActualOutMul = 1f;
                hitActualTermMul = 1f;
                hitActualFinalPct = 0;
                hitToilCutPct = 0;
                hitDownMul = 1f;
                hitDownIsBig = false;
                hitDesperateMul = 1f;
                hitPreDefenseDamage = 0;
                hitEnemyMitigated = 0;
                hitRawEnemyDefense = 0;
                hitEffEnemyDefense = 0;
                hitDefenseMitigated = 0;
                hitVulMul = 1f;
                hitBerserkMul = 1f;
                hitBase.Clear();
                hitOutgoing.Clear();
                hitTermMul.Clear();
                hitFinalPct.Clear();
                hitCritMul.Clear();
                hitNonCrit.Clear();
            }
        }

        [ThreadStatic] private static RecorderState _state;
        private static RecorderState S => _state ?? (_state = new RecorderState());

        // ============================================================
        //  ライフサイクルフック（Recording == true の時だけ呼び出す）
        // ============================================================

        internal static void BeginCombat()
        {
            var s = S;
            s.combatFinalPct.Clear();
            s.ClearTurnBuffers();
            s.ClearHitBuffers();
            s.lastTurnTraces.Clear();
            s.lastTurnNumber = -1;
            s.scopeDepth = 0;
            s.phase = Phase.Idle;
        }

        internal static void EndCombat()
        {
            var s = _state;
            if (s == null) return;
            // 撃破ターンの最終トレースを UI が読めるよう lastTurnTraces は保持し、進行状態だけ閉じる
            s.hitActive = false;
            s.scopeDepth = 0;
            s.phase = Phase.Idle;
        }

        internal static void BeginTurn()
        {
            var s = S;
            s.ClearTurnBuffers();
            s.ClearHitBuffers();
            s.scopeDepth = 0;
            s.phase = Phase.TurnSetup;
        }

        internal static void NoteBaseCritMultiplier(float baseCrit)
        {
            S.baseCritAtTurnStart = baseCrit;
        }

        internal static void EndPlayerAttackPhase()
        {
            var s = S;
            s.hitActive = false;
            s.phase = Phase.PostAttack;
        }

        internal static void CommitTurnTraces(int turnNumber, bool cleared = false)
        {
            var s = S;
            s.lastTurnTraces.Clear();
            if (!cleared)
            {
                for (int i = 0; i < s.pendingTurnTraces.Count; i++)
                    s.lastTurnTraces.Add(s.pendingTurnTraces[i]);
            }
            s.lastTurnNumber = turnNumber;
        }

        internal static void FinalizeHitDamage(int seqIndex, int actualHitDamage)
        {
            var s = S;
            if (seqIndex < 0 || seqIndex >= s.pendingTurnTraces.Count) return;
            var t = s.pendingTurnTraces[seqIndex];
            if (actualHitDamage < t.finalDamage)
                t.enemyMitigated += t.finalDamage - actualHitDamage;
            t.finalDamage = actualHitDamage;
        }

        // ============================================================
        //  ターン単位の直接記録フック
        // ============================================================

        internal static void NoteTurnBaseAll(string itemId, string displayName, bool isItem, int delta)
        {
            if (delta <= 0) return;
            S.turnBaseAll.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteTurnBaseHit0(string itemId, string displayName, bool isItem, int delta)
        {
            if (delta <= 0) return;
            S.turnBaseHit0.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteTurnOutgoing(string itemId, string displayName, bool isItem, float delta)
        {
            if (delta <= 0.0001f) return;
            S.turnOutgoing.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteTurnCritMul(string itemId, string displayName, bool isItem, float delta)
        {
            if (delta <= 0.0001f) return;
            S.turnCritMul.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteAttackDiceScaled(int hitSourceIdx, int added)
        {
            var list = S.attackDiceScaledByHit;
            while (list.Count <= hitSourceIdx) list.Add(0);
            list[hitSourceIdx] = added;
        }

        internal static void ImportTerminalAttrs(List<TerminalAttr> attrs)
        {
            if (attrs == null || attrs.Count == 0) return;
            var s = S;
            for (int i = 0; i < attrs.Count; i++)
            {
                var a = attrs[i];
                string itemId = a.itemId ?? "";
                string name = !string.IsNullOrEmpty(a.label)
                    ? a.label
                    : (!string.IsNullOrEmpty(itemId) ? ItemDatabase.DisplayNameOf(itemId) : "");
                switch (a.kind)
                {
                    case TerminalAttrKind.AddBase:
                        if (a.value > 0f)
                            s.turnTermBase.Add(new TermBaseEntry
                            {
                                hitIndex = a.hitIndex,
                                itemId = itemId,
                                displayName = name,
                                isItem = a.isItem,
                                value = (int)Math.Round(a.value),
                            });
                        break;
                    case TerminalAttrKind.AddOutPct:
                        if (a.value > 0.0001f)
                            s.turnOutgoing.Add(MakeEntry(itemId, name, a.isItem, a.value));
                        break;
                    case TerminalAttrKind.MulDamageMul:
                        if (a.value > 1.0001f)
                            s.turnTermMul.Add(MakeEntry(itemId, name, a.isItem, a.value));
                        break;
                    case TerminalAttrKind.AddCritMul:
                        if (a.value > 0.0001f)
                            s.turnCritMul.Add(MakeEntry(itemId, name, a.isItem, a.value));
                        break;
                }
            }
        }

        // ============================================================
        //  パッシブスキル実行スコープ（FireTrigger / RaiseKeyword 共通・入れ子対応）
        // ============================================================

        private static Snap TakeSnap(CombatContext ctx)
        {
            return new Snap
            {
                mutualAtk = ctx.mutualAttackBonus,
                firstHitAtk = ctx.firstHitAttackBonus,
                atkDicePct = ctx.attackDicePct,
                outgoing = ctx.outgoingDamageMultiplier <= 0f ? 1f : ctx.outgoingDamageMultiplier,
                hitOutPct = ctx.hitOutgoingPct,
                finalDmgPct = ctx.finalDamagePct,
                hitFinalDmgPct = ctx.hitFinalDamagePct,
                critMul = ctx.criticalMultiplier,
                nonCrit = ctx.nonCritOutgoingMultiplier,
                finalDmg = ctx.finalDamage,
            };
        }

        private static Snap Sub(in Snap a, in Snap b)
        {
            return new Snap
            {
                mutualAtk = a.mutualAtk - b.mutualAtk,
                firstHitAtk = a.firstHitAtk - b.firstHitAtk,
                atkDicePct = a.atkDicePct - b.atkDicePct,
                outgoing = a.outgoing - b.outgoing,
                hitOutPct = a.hitOutPct - b.hitOutPct,
                finalDmgPct = a.finalDmgPct - b.finalDmgPct,
                hitFinalDmgPct = a.hitFinalDmgPct - b.hitFinalDmgPct,
                critMul = a.critMul - b.critMul,
                nonCrit = a.nonCrit - b.nonCrit,
                finalDmg = a.finalDmg - b.finalDmg,
            };
        }

        private static Snap Add(in Snap a, in Snap b)
        {
            return new Snap
            {
                mutualAtk = a.mutualAtk + b.mutualAtk,
                firstHitAtk = a.firstHitAtk + b.firstHitAtk,
                atkDicePct = a.atkDicePct + b.atkDicePct,
                outgoing = a.outgoing + b.outgoing,
                hitOutPct = a.hitOutPct + b.hitOutPct,
                finalDmgPct = a.finalDmgPct + b.finalDmgPct,
                hitFinalDmgPct = a.hitFinalDmgPct + b.hitFinalDmgPct,
                critMul = a.critMul + b.critMul,
                nonCrit = a.nonCrit + b.nonCrit,
                finalDmg = a.finalDmg + b.finalDmg,
            };
        }

        internal static void BeginSkillScope(CombatContext ctx)
        {
            if (ctx == null) return;
            var s = S;
            if (s.scopeDepth >= s.scopes.Length)
                Array.Resize(ref s.scopes, s.scopes.Length * 2);
            s.scopes[s.scopeDepth] = new ScopeFrame
            {
                before = TakeSnap(ctx),
                child = default,
            };
            s.scopeDepth++;
        }

        internal static void EndSkillScope(string skillId, PassiveSkillTrigger trigger, CombatContext ctx, PassiveSkillManager psm)
        {
            var s = _state;
            if (s == null || s.scopeDepth <= 0 || ctx == null) return;
            s.scopeDepth--;
            var frame = s.scopes[s.scopeDepth];
            var after = TakeSnap(ctx);
            var total = Sub(in after, in frame.before);
            var own = Sub(in total, in frame.child);
            if (s.scopeDepth > 0)
                s.scopes[s.scopeDepth - 1].child = Add(in s.scopes[s.scopeDepth - 1].child, in total);

            // 変化が全く無いスキルは 0 アロケーションで即スキップ
            bool anyChange = own.mutualAtk > 0 || own.firstHitAtk > 0 || own.atkDicePct > 0.0001f
                          || own.outgoing > 0.0001f || own.hitOutPct > 0
                          || own.finalDmgPct > 0 || own.hitFinalDmgPct > 0
                          || own.critMul > 0.0001f || own.nonCrit > 0.0001f
                          || (trigger == PassiveSkillTrigger.OnPreDealDamage && ctx.playerWonRoll && own.finalDmg > 0);
            if (!anyChange) return;

            ResolveSkillOwner(skillId, psm, out string itemId, out string displayName, out bool isItem);

            // 戦闘持続の finalDamagePct（例: 防人の軍標・OnJustGuard）はどのフェーズでも記録する
            if (own.finalDmgPct > 0)
                s.combatFinalPct.Add(MakeEntry(itemId, displayName, isItem, own.finalDmgPct));

            if (s.phase == Phase.TurnSetup)
            {
                if (own.mutualAtk > 0) s.turnBaseAll.Add(MakeEntry(itemId, displayName, isItem, own.mutualAtk));
                if (own.firstHitAtk > 0) s.turnBaseHit0.Add(MakeEntry(itemId, displayName, isItem, own.firstHitAtk));
                if (own.atkDicePct > 0.0001f) s.turnAtkDicePct.Add(MakeEntry(itemId, displayName, isItem, own.atkDicePct));
                if (own.outgoing > 0.0001f) s.turnOutgoing.Add(MakeEntry(itemId, displayName, isItem, own.outgoing));
                if (own.critMul > 0.0001f) s.turnCritMul.Add(MakeEntry(itemId, displayName, isItem, own.critMul));
                if (own.nonCrit > 0.0001f) s.turnNonCrit.Add(MakeEntry(itemId, displayName, isItem, own.nonCrit));
            }
            else if (s.phase == Phase.HitPreCrit && s.hitActive)
            {
                if (trigger == PassiveSkillTrigger.OnPreDealDamage && ctx.playerWonRoll && own.finalDmg > 0)
                    s.hitBase.Add(MakeEntry(itemId, displayName, isItem, own.finalDmg));
                if (own.outgoing > 0.0001f) s.hitOutgoing.Add(MakeEntry(itemId, displayName, isItem, own.outgoing));
                if (own.hitOutPct > 0) s.hitOutgoing.Add(MakeEntry(itemId, displayName, isItem, own.hitOutPct * 0.01f));
                if (own.hitFinalDmgPct > 0) s.hitFinalPct.Add(MakeEntry(itemId, displayName, isItem, own.hitFinalDmgPct));
                if (own.critMul > 0.0001f) s.hitCritMul.Add(MakeEntry(itemId, displayName, isItem, own.critMul));
                if (own.nonCrit > 0.0001f) s.hitNonCrit.Add(MakeEntry(itemId, displayName, isItem, own.nonCrit));
            }
            else if (s.phase == Phase.HitPostCrit && s.hitActive)
            {
                if (own.outgoing > 0.0001f) s.hitOutgoing.Add(MakeEntry(itemId, displayName, isItem, own.outgoing));
                if (own.hitOutPct > 0) s.hitOutgoing.Add(MakeEntry(itemId, displayName, isItem, own.hitOutPct * 0.01f));
                if (own.hitFinalDmgPct > 0) s.hitFinalPct.Add(MakeEntry(itemId, displayName, isItem, own.hitFinalDmgPct));
            }
        }

        private static void ResolveSkillOwner(string skillId, PassiveSkillManager psm, out string itemId, out string displayName, out bool isItem)
        {
            string owner = psm != null ? psm.OwnerItemOf(skillId) : null;
            if (!string.IsNullOrEmpty(owner))
            {
                itemId = owner;
                displayName = ItemDatabase.DisplayNameOf(owner);
                isItem = true;
                return;
            }
            // 段階式進行武器（剣・斧・短剣・盾）の動的スキルは装備武器アイコンに紐づけ、スキル名を表示名とする
            string weaponId = GameManager.Instance?.Run?.equippedWeaponId;
            if (!string.IsNullOrEmpty(weaponId) && WeaponProgression.IsProgressionWeapon(weaponId))
            {
                itemId = weaponId;
                displayName = string.IsNullOrEmpty(skillId) ? ItemDatabase.DisplayNameOf(weaponId) : skillId;
                isItem = true;
                return;
            }
            // ItemDatabase に直接登録がある場合はアイテム扱い
            if (!string.IsNullOrEmpty(skillId) && ItemDatabase.Instance?.GetItem(skillId) != null)
            {
                itemId = skillId;
                displayName = ItemDatabase.DisplayNameOf(skillId);
                isItem = true;
                return;
            }
            itemId = "";
            displayName = string.IsNullOrEmpty(skillId) ? "補正" : skillId;
            isItem = false;
        }

        // ============================================================
        //  撃単位の記録フック（CombatManager.Turn / ProcessDamage / ApplyWinDamageModifiers）
        // ============================================================

        internal static void BeginHit(int seqIndex, int sourceIndex, bool isChainHit, bool isHologram, string terminalId)
        {
            var s = S;
            s.ClearHitBuffers();
            s.hitActive = true;
            s.phase = Phase.HitPreCrit;
            s.hitSeqIndex = seqIndex;
            s.hitSourceIndex = sourceIndex;
            s.hitIsChain = isChainHit;
            s.hitIsHologram = isHologram;
            s.hitTerminalId = terminalId ?? "";
            s.hitBaseCritMul = s.baseCritAtTurnStart;

            // 1. ターン共通のベース加算（短剣〈連刃〉の追撃は outside / 端子基礎ボーナスが乗らないため対象外）
            if (!isChainHit)
            {
                for (int i = 0; i < s.turnTermBase.Count; i++)
                {
                    var tb = s.turnTermBase[i];
                    bool applies = tb.hitIndex == -1
                                || (tb.hitIndex == -2 && sourceIndex == 0)
                                || tb.hitIndex == sourceIndex;
                    if (applies && tb.value > 0)
                        s.hitBase.Add(MakeEntry(tb.itemId, tb.displayName, tb.isItem, tb.value));
                }
                if (sourceIndex == 0)
                {
                    for (int i = 0; i < s.turnBaseHit0.Count; i++)
                        s.hitBase.Add(s.turnBaseHit0[i]);
                }
                // 攻撃出目 +%（attackDicePct）のこの撃への実加算分を比例配分
                int scaled = sourceIndex >= 0 && sourceIndex < s.attackDiceScaledByHit.Count ? s.attackDiceScaledByHit[sourceIndex] : 0;
                if (scaled > 0 && s.turnAtkDicePct.Count > 0)
                {
                    float sumPct = 0f;
                    for (int i = 0; i < s.turnAtkDicePct.Count; i++) sumPct += s.turnAtkDicePct[i].value;
                    int rem = scaled;
                    for (int i = 0; i < s.turnAtkDicePct.Count; i++)
                    {
                        var e = s.turnAtkDicePct[i];
                        int share = i == s.turnAtkDicePct.Count - 1
                            ? rem
                            : (sumPct > 0f ? (int)Math.Round(scaled * (e.value / sumPct)) : 0);
                        if (share > rem) share = rem;
                        if (share > 0)
                        {
                            s.hitBase.Add(MakeEntry(e.itemId, e.displayName, e.isItem, share));
                            rem -= share;
                        }
                    }
                }
                for (int i = 0; i < s.turnBaseAll.Count; i++)
                    s.hitBase.Add(s.turnBaseAll[i]);
            }

            // 2. ターン共通・戦闘持続の倍率をこの撃へ複写
            for (int i = 0; i < s.turnOutgoing.Count; i++) s.hitOutgoing.Add(s.turnOutgoing[i]);
            for (int i = 0; i < s.turnTermMul.Count; i++) s.hitTermMul.Add(s.turnTermMul[i]);
            for (int i = 0; i < s.combatFinalPct.Count; i++) s.hitFinalPct.Add(s.combatFinalPct[i]);
            for (int i = 0; i < s.turnCritMul.Count; i++) s.hitCritMul.Add(s.turnCritMul[i]);
            for (int i = 0; i < s.turnNonCrit.Count; i++) s.hitNonCrit.Add(s.turnNonCrit[i]);
        }

        internal static void NoteHitBase(string itemId, string displayName, bool isItem, int delta)
        {
            var s = _state;
            if (s == null || !s.hitActive || delta <= 0) return;
            s.hitBase.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteHitOutgoing(string itemId, string displayName, bool isItem, float delta)
        {
            var s = _state;
            if (s == null || !s.hitActive || delta <= 0.0001f) return;
            s.hitOutgoing.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteHitFinalPct(string itemId, string displayName, bool isItem, int pct)
        {
            var s = _state;
            if (s == null || !s.hitActive || pct <= 0) return;
            s.hitFinalPct.Add(MakeEntry(itemId, displayName, isItem, pct));
        }

        internal static void NoteHitCritMul(string itemId, string displayName, bool isItem, float delta)
        {
            var s = _state;
            if (s == null || !s.hitActive || delta <= 0.0001f) return;
            s.hitCritMul.Add(MakeEntry(itemId, displayName, isItem, delta));
        }

        internal static void NoteHitPreCritBase(int finalBase)
        {
            var s = _state;
            if (s == null || !s.hitActive) return;
            s.hitFinalBase = finalBase;
        }

        internal static void NoteHitCritResolved(bool isCrit, float effCritMul, float enemyCritRed, float excessMul)
        {
            var s = _state;
            if (s == null || !s.hitActive) return;
            s.hitIsCrit = isCrit;
            s.hitEffCritMul = isCrit ? effCritMul : 1f;
            s.hitEnemyCritRed = enemyCritRed;
            s.hitExcessCritMul = excessMul;
            s.phase = Phase.HitPostCrit;
        }

        internal static void NoteHitNonCritPenalties(bool pinpointCut, bool focusMissCut)
        {
            var s = _state;
            if (s == null || !s.hitActive) return;
            s.hitPinpointPenalty = pinpointCut;
            s.hitFocusMissPenalty = focusMissCut;
        }

        internal static void NoteHitWinModifiers(
            float actualOutMul, float actualTermMul, int actualFinalPct,
            int toilCutPct, float downMul, bool downIsBig, float desperateMul,
            int preDefenseDamage)
        {
            var s = _state;
            if (s == null || !s.hitActive) return;
            s.hitActualOutMul = actualOutMul;
            s.hitActualTermMul = actualTermMul;
            s.hitActualFinalPct = actualFinalPct;
            s.hitToilCutPct = toilCutPct;
            s.hitDownMul = downMul;
            s.hitDownIsBig = downIsBig;
            s.hitDesperateMul = desperateMul;
            s.hitPreDefenseDamage = preDefenseDamage;
        }

        internal static void NoteHitDefense(int enemyMitigated, int rawEnemyDefense, int effEnemyDefense, int defenseMitigated, float vulMul, float berserkMul)
        {
            var s = _state;
            if (s == null || !s.hitActive) return;
            s.hitEnemyMitigated = enemyMitigated;
            s.hitRawEnemyDefense = rawEnemyDefense;
            s.hitEffEnemyDefense = effEnemyDefense;
            s.hitDefenseMitigated = defenseMitigated;
            s.hitVulMul = vulMul;
            s.hitBerserkMul = berserkMul;
        }

        internal static string PowerOilIdFor(int pct)
        {
            if (pct >= Consumables.PowerOilPct(ItemIds.PowerOil4)) return ItemIds.PowerOil4;
            if (pct >= Consumables.PowerOilPct(ItemIds.PowerOil3)) return ItemIds.PowerOil3;
            if (pct >= Consumables.PowerOilPct(ItemIds.PowerOil2)) return ItemIds.PowerOil2;
            return ItemIds.PowerOil1;
        }

        internal static void EndHit(int finalDamageAfterWinMods)
        {
            var s = _state;
            if (s == null || !s.hitActive) return;
            s.hitActive = false;

            var trace = BuildTrace(s, finalDamageAfterWinMods);
            s.pendingTurnTraces.Add(trace);
        }

        // ============================================================
        //  AttackComboTrace 構築（表示値と実ダメージの整合を保証）
        // ============================================================

        private static AttackComboTrace BuildTrace(RecorderState s, int finalDamage)
        {
            var trace = new AttackComboTrace
            {
                hitIndex = s.hitSeqIndex,
                finalBase = s.hitFinalBase,
                preDefenseDamage = s.hitPreDefenseDamage,
                finalDamage = finalDamage,
                enemyDefense = s.hitEffEnemyDefense,
                rawEnemyDefense = s.hitRawEnemyDefense,
                defenseMitigated = s.hitDefenseMitigated,
                enemyMitigated = s.hitEnemyMitigated,
                isCrit = s.hitIsCrit,
                isHologram = s.hitIsHologram,
                critMultiplier = s.hitIsCrit ? s.hitEffCritMul : 1f,
                downMultiplier = s.hitDownMul > 1.0005f ? s.hitDownMul : 1f,
                terminalId = s.hitTerminalId,
            };

            if (s.hitFinalBase <= 0)
            {
                trace.initialBase = 0;
                trace.finalBase = 0;
                trace.finalMult = 1f;
                return trace;
            }

            var steps = trace.steps;

            // ── 1. 基礎攻撃加算ステップ（AddBase） ──
            MergeAdditive(s.hitBase, s.mergeBuf, 0.5f);
            int sumPosBase = 0;
            for (int i = 0; i < s.mergeBuf.Count; i++)
                sumPosBase += (int)Math.Round(s.mergeBuf[i].value);

            int initialBase = s.hitFinalBase - sumPosBase;
            if (initialBase < 0) initialBase = 0;
            trace.initialBase = initialBase;

            int runBase = initialBase;
            float runMult = 1f;
            for (int i = 0; i < s.mergeBuf.Count; i++)
            {
                var e = s.mergeBuf[i];
                int add = (int)Math.Round(e.value);
                if (add <= 0) continue;
                runBase = Math.Min(s.hitFinalBase, runBase + add);
                steps.Add(new ComboStep
                {
                    itemId = e.itemId,
                    displayName = e.displayName,
                    deltaText = "+" + add.ToString(CultureInfo.InvariantCulture),
                    op = ComboOp.AddBase,
                    delta = add,
                    isItem = e.isItem,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            // 万一ペナルティ等で runBase と hitFinalBase に差があっても最終基礎値を厳密一致させる
            runBase = s.hitFinalBase;
            if (steps.Count > 0)
            {
                var last = steps[steps.Count - 1];
                last.baseAfter = runBase;
                steps[steps.Count - 1] = last;
            }

            // ── 2. 与ダメ%加算プール（outgoingDamageMultiplier + hitOutgoingPct） ──
            MergeAdditive(s.hitOutgoing, s.mergeBuf, 0.0005f);
            float poolOut = 1f;
            for (int i = 0; i < s.mergeBuf.Count; i++)
            {
                var e = s.mergeBuf[i];
                poolOut += e.value;
                runMult = poolOut;
                steps.Add(new ComboStep
                {
                    itemId = e.itemId,
                    displayName = e.displayName,
                    deltaText = FormatPct(e.value),
                    op = ComboOp.AddMult,
                    delta = e.value,
                    isItem = e.isItem,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            // 実計算の outMul との残差があれば非アイテム補正で吸収しズレなしを保証
            if (s.hitActualOutMul - poolOut > 0.005f)
            {
                float rem = s.hitActualOutMul - poolOut;
                poolOut = s.hitActualOutMul;
                runMult = poolOut;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "与ダメ補正",
                    deltaText = FormatPct(rem),
                    op = ComboOp.AddMult,
                    delta = rem,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }

            // ── 3. 独立乗算枠（端子〈激昂〉〈共鳴〉・山札/役秘宝の damageMul） ──
            MergeMultiplicative(s.hitTermMul, s.mergeBuf);
            float prodTerm = 1f;
            for (int i = 0; i < s.mergeBuf.Count; i++)
            {
                var e = s.mergeBuf[i];
                prodTerm *= e.value;
                runMult *= e.value;
                steps.Add(new ComboStep
                {
                    itemId = e.itemId,
                    displayName = e.displayName,
                    deltaText = "×" + FormatMul(e.value),
                    op = ComboOp.MulMult,
                    delta = e.value,
                    isItem = e.isItem,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            if (s.hitActualTermMul > prodTerm * 1.005f)
            {
                float remMul = s.hitActualTermMul / prodTerm;
                runMult *= remMul;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "端子倍率",
                    deltaText = "×" + FormatMul(remMul),
                    op = ComboOp.MulMult,
                    delta = remMul,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }

            // ── 4. 最終与ダメージ%加算プール（finalDamagePct + hitFinalDamagePct） ──
            MergeAdditive(s.hitFinalPct, s.mergeBuf, 0.5f);
            float multBeforeFinal = runMult;
            float poolFinal = 1f;
            int sumFinalPct = 0;
            for (int i = 0; i < s.mergeBuf.Count; i++)
            {
                var e = s.mergeBuf[i];
                int pct = (int)Math.Round(e.value);
                if (pct <= 0) continue;
                sumFinalPct += pct;
                poolFinal = 1f + sumFinalPct * 0.01f;
                runMult = multBeforeFinal * poolFinal;
                steps.Add(new ComboStep
                {
                    itemId = e.itemId,
                    displayName = e.displayName,
                    deltaText = "+" + pct.ToString(CultureInfo.InvariantCulture) + "%",
                    op = ComboOp.AddMult,
                    delta = pct * 0.01f,
                    isItem = e.isItem,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            if (s.hitActualFinalPct > sumFinalPct)
            {
                int remPct = s.hitActualFinalPct - sumFinalPct;
                sumFinalPct = s.hitActualFinalPct;
                poolFinal = 1f + sumFinalPct * 0.01f;
                runMult = multBeforeFinal * poolFinal;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "最終与ダメ補正",
                    deltaText = "+" + remPct.ToString(CultureInfo.InvariantCulture) + "%",
                    op = ComboOp.AddMult,
                    delta = remPct * 0.01f,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }

            // ── 5. 会心倍率（CritMult）または非会心枠 ──
            if (s.hitIsCrit)
            {
                float multBeforeCrit = runMult;
                float effBaseCrit = Math.Max(1f, s.hitBaseCritMul - s.hitEnemyCritRed);
                float poolCrit = effBaseCrit;
                runMult = multBeforeCrit * poolCrit;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "会心",
                    deltaText = "会心×" + FormatMul(effBaseCrit),
                    op = ComboOp.CritMult,
                    delta = effBaseCrit,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });

                MergeAdditive(s.hitCritMul, s.mergeBuf, 0.0005f);
                for (int i = 0; i < s.mergeBuf.Count; i++)
                {
                    var e = s.mergeBuf[i];
                    poolCrit += e.value;
                    runMult = multBeforeCrit * poolCrit;
                    steps.Add(new ComboStep
                    {
                        itemId = e.itemId,
                        displayName = e.displayName,
                        deltaText = "会心+" + FormatMul(e.value),
                        op = ComboOp.CritMult,
                        delta = e.value,
                        isItem = e.isItem,
                        baseAfter = runBase,
                        multAfter = runMult,
                    });
                }

                if (s.hitExcessCritMul > 0.005f)
                {
                    poolCrit += s.hitExcessCritMul;
                    runMult = multBeforeCrit * poolCrit;
                    steps.Add(new ComboStep
                    {
                        itemId = "",
                        displayName = "超過会心",
                        deltaText = "会心+" + FormatMul(s.hitExcessCritMul),
                        op = ComboOp.CritMult,
                        delta = s.hitExcessCritMul,
                        isItem = false,
                        baseAfter = runBase,
                        multAfter = runMult,
                    });
                }

                // 敵会心耐性クランプ等の微小差を最終実効会心倍率へ厳密同期
                if (Math.Abs(s.hitEffCritMul - poolCrit) > 0.005f && steps.Count > 0)
                {
                    runMult = multBeforeCrit * s.hitEffCritMul;
                    var last = steps[steps.Count - 1];
                    last.multAfter = runMult;
                    steps[steps.Count - 1] = last;
                }
            }
            else
            {
                MergeAdditive(s.hitNonCrit, s.mergeBuf, 0.0005f);
                if (s.mergeBuf.Count > 0)
                {
                    float multBeforeNc = runMult;
                    float poolNc = 1f;
                    for (int i = 0; i < s.mergeBuf.Count; i++)
                    {
                        var e = s.mergeBuf[i];
                        poolNc += e.value;
                        runMult = multBeforeNc * poolNc;
                        steps.Add(new ComboStep
                        {
                            itemId = e.itemId,
                            displayName = e.displayName,
                            deltaText = FormatPct(e.value),
                            op = ComboOp.AddMult,
                            delta = e.value,
                            isItem = e.isItem,
                            baseAfter = runBase,
                            multAfter = runMult,
                        });
                    }
                }
                if (s.hitPinpointPenalty)
                {
                    float factor = ItemSystem.PassiveSkills.Effects.PinpointEye.NonCritKeepPct * 0.01f;
                    runMult *= factor;
                    steps.Add(new ComboStep
                    {
                        itemId = "",
                        displayName = "非会心反動",
                        deltaText = "×" + FormatMul(factor),
                        op = ComboOp.MulMult,
                        delta = factor,
                        isItem = false,
                        baseAfter = runBase,
                        multAfter = runMult,
                    });
                }
                if (s.hitFocusMissPenalty)
                {
                    float factor = CritCore.FocusMissKeepPct * 0.01f;
                    runMult *= factor;
                    steps.Add(new ComboStep
                    {
                        itemId = "",
                        displayName = "集中失敗",
                        deltaText = "×" + FormatMul(factor),
                        op = ComboOp.MulMult,
                        delta = factor,
                        isItem = false,
                        baseAfter = runBase,
                        multAfter = runMult,
                    });
                }
            }

            // ── 6. 徒労・ボスダウン・決死・脆弱・狂暴化 ──
            if (s.hitToilCutPct > 0)
            {
                float factor = Math.Max(0f, (100 - s.hitToilCutPct) * 0.01f);
                runMult *= factor;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "徒労",
                    deltaText = "×" + FormatMul(factor),
                    op = ComboOp.MulMult,
                    delta = factor,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            if (s.hitDownMul > 1.0005f)
            {
                runMult *= s.hitDownMul;
                string lbl = s.hitDownIsBig ? "大ダウン" : "ダウン";
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = lbl,
                    deltaText = "ダウン×" + FormatMul(s.hitDownMul),
                    op = ComboOp.DownMult,
                    delta = s.hitDownMul,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            if (s.hitDesperateMul > 1.0005f)
            {
                runMult *= s.hitDesperateMul;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "決死",
                    deltaText = "×" + FormatMul(s.hitDesperateMul),
                    op = ComboOp.MulMult,
                    delta = s.hitDesperateMul,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            if (s.hitVulMul > 1.0005f)
            {
                runMult *= s.hitVulMul;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "脆弱",
                    deltaText = "×" + FormatMul(s.hitVulMul),
                    op = ComboOp.MulMult,
                    delta = s.hitVulMul,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }
            if (s.hitBerserkMul > 1.0005f)
            {
                runMult *= s.hitBerserkMul;
                steps.Add(new ComboStep
                {
                    itemId = "",
                    displayName = "狂暴化",
                    deltaText = "×" + FormatMul(s.hitBerserkMul),
                    op = ComboOp.MulMult,
                    delta = s.hitBerserkMul,
                    isItem = false,
                    baseAfter = runBase,
                    multAfter = runMult,
                });
            }

            trace.finalMult = runMult;
            return trace;
        }

        // ============================================================
        //  ヘルパ（マージ・整形）
        // ============================================================

        private static Entry MakeEntry(string itemId, string displayName, bool isItem, float value)
        {
            return new Entry
            {
                itemId = itemId ?? "",
                displayName = displayName ?? "",
                isItem = isItem,
                value = value,
            };
        }

        private static void MergeAdditive(List<Entry> src, List<Entry> dst, float minThreshold)
        {
            dst.Clear();
            for (int i = 0; i < src.Count; i++)
            {
                var e = src[i];
                if (e.value <= minThreshold) continue;
                int found = -1;
                for (int j = 0; j < dst.Count; j++)
                {
                    if (dst[j].isItem == e.isItem && dst[j].itemId == e.itemId && dst[j].displayName == e.displayName)
                    { found = j; break; }
                }
                if (found >= 0)
                {
                    var m = dst[found];
                    m.value += e.value;
                    dst[found] = m;
                }
                else dst.Add(e);
            }
        }

        private static void MergeMultiplicative(List<Entry> src, List<Entry> dst)
        {
            dst.Clear();
            for (int i = 0; i < src.Count; i++)
            {
                var e = src[i];
                if (e.value <= 1.0005f) continue;
                int found = -1;
                for (int j = 0; j < dst.Count; j++)
                {
                    if (dst[j].isItem == e.isItem && dst[j].itemId == e.itemId && dst[j].displayName == e.displayName)
                    { found = j; break; }
                }
                if (found >= 0)
                {
                    var m = dst[found];
                    m.value *= e.value;
                    dst[found] = m;
                }
                else dst.Add(e);
            }
        }

        private static string FormatPct(float ratio)
        {
            int pct = (int)Math.Round(ratio * 100f);
            return "+" + pct.ToString(CultureInfo.InvariantCulture) + "%";
        }

        private static string FormatMul(float val)
        {
            double rounded1 = Math.Round(val * 10.0) / 10.0;
            if (Math.Abs(val - rounded1) < 0.005)
                return rounded1.ToString("0.0", CultureInfo.InvariantCulture);
            return val.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
