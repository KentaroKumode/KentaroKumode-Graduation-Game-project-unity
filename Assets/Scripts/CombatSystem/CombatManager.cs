using System;
using System.Collections.Generic;
using UnityEngine;
using ItemSystem;
using ItemSystem.PassiveSkills;

namespace CombatSystem
{
    /// <summary>
    /// 戦闘システム管理クラス
    /// 
    /// 戦闘ルール:
    /// (1) 双方のダイスをすべて振り、合計値でマッチ
    /// (2) 合計値の大きい方が勝利
    /// (3) 勝利者は [勝者合計 - 敗者合計] のメインダメージを与える
    /// (4) 追撃/反撃はパッシブスキル（PursuitI-III / CounterI-III）由来の固定値
    /// (6) すべてのダメージを合算後、クリティカル判定（1回、会心率% を加算して 0〜1 へクランプ）
    ///     クリティカル時は合算ダメージに倍率適用
    /// 
    /// 使い方:
    /// <code>
    /// CombatManager.Instance.OnCombatEnd += result => { ... };
    /// CombatManager.Instance.StartCombat("goblin", playerMaxHP, playerWeaponDice);
    /// </code>
    /// </summary>
    public partial class CombatManager : MonoBehaviour
    {
        /// <summary>直近の主攻撃の倍率 (%) = 最終の主攻撃 ÷ 倍率の前の攻撃値 (会心・与ダメ%・敵の防御を全部含む)。 攻撃しなかったら 0。 画面の表示用 (2026-11-11)。</summary>
        public int LastHitMultPct { get; private set; }

        /// <summary>[画面だけが読む] 直近の主攻撃の 1 撃ずつ (HP に入れた量・会心か)。 <see cref="LastHitsTurn"/> のターンの物 (2026-11-27・1 撃ずつの着弾の演出)。 計算には使わない。</summary>
        public readonly List<(int dmg, bool crit)> LastHits = new List<(int, bool)>();
        /// <summary>[画面だけが読む] <see cref="LastHits"/> の各撃が【再起動】による撃か (同じ添字・同じ長さ)。 計算・乱数には一切使わない。</summary>
        public readonly List<bool> LastHitReboots = new List<bool>();
        public int LastHitsTurn { get; private set; } = -1;

        // ===== シングルトン (CLAUDE.md の規約: _shuttingDown + RuntimeInitializeOnLoadMethod・GameManager と同じ形) =====
        private static CombatManager instance;
        private static bool _shuttingDown;

        /// <summary>ドメインリロード無効設定でも static を必ず初期状態へ戻す。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            _shuttingDown = false;
        }

        /// <summary>戦闘の単一窓口。 アプリ終了中は null を返す。 無ければシーンから探し、 それも無ければ作る。</summary>
        public static CombatManager Instance
        {
            get
            {
                if (_shuttingDown)
                    return null;

                if (instance == null)
                {
                    // シーン内の既存オブジェクトを検索
                    instance = FindObjectOfType<CombatManager>();
                    
                    // 見つからない場合のみ新規作成
                    if (instance == null)
                    {
                        var go = new GameObject("[CombatManager]");
                        instance = go.AddComponent<CombatManager>();
                        DontDestroyOnLoad(go);
                    }
                }
                return instance;
            }
        }

        /// <summary>現在存在する CombatManager インスタンス（未生成時に自動生成・FindObjectOfType を走らせない・参照専用）。</summary>
        public static CombatManager Existing => _shuttingDown ? null : instance;

        // ===== イベント =====
        /// <summary>戦闘開始イベント（enemyId）</summary>
        public event Action<string> OnCombatStart;
        /// <summary>ターン結果イベント</summary>
        public event Action<TurnResult> OnTurnEnd;
        /// <summary>戦闘終了イベント</summary>
        public event Action<CombatResult> OnCombatEnd;

        public enum DotKind { Poison, Bleed }
        /// <summary>敵に毒・出血のダメージが入った (種類, ダメージ)。 演出用の合図で、 戦闘の値には関わらない
        /// (戦闘画面が自分の呼んだ処理の間だけ数える。 BOT の先読みなど他所で鳴った分は拾われない)。</summary>
        public static event Action<DotKind, int> OnDotDamage;
        internal static void RaiseDotDamage(DotKind kind, int dmg) { if (dmg > 0) OnDotDamage?.Invoke(kind, dmg); }

        /// <summary>戦闘の出来事の合図の種類 (#319・2026-11-15)。 画面が値を毎フレーム読むだけだった出来事を、 起きた瞬間に知らせる (音・演出の係が拾う)。</summary>
        public enum CombatCue
        {
            /// <summary>予告の激化の段が上がった (arg = 新しい段)。 〈鎮静香〉で下がってまた上がった時も鳴る。</summary>
            EscalationUp,
            /// <summary>ボスのダウンが始まった / 解けた (arg = null)。</summary>
            BossDownStart, BossDownEnd,
            /// <summary>役が発動した (arg = 役の名前)。</summary>
            Role,
            /// <summary>端子が発動した (arg = 端子の id)。 使い捨てなら続けて <see cref="DisposableUsed"/>。</summary>
            TerminalFired,
            /// <summary>使い捨ての端子を使った (arg = 端子の id)。</summary>
            DisposableUsed,
            /// <summary>〈火葬の剣〉が端子を 1 枚この戦闘から外した (arg = 外した端子の id)。</summary>
            BurnOut,
            /// <summary>ヴェスカの段が移った (arg = 新しい段 2〜4)。</summary>
            VescaStage,
            /// <summary>臨界の通常爆発が起きた (読み取り専用通知・戦闘計算/乱数に一切影響しない)。</summary>
            RinkaiBurst,
            /// <summary>臨界の超臨界爆発 (閾値 1.5 倍以上) が起きた (読み取り専用通知・戦闘計算/乱数に一切影響しない)。</summary>
            RinkaiSuperBurst,
        }

        /// <summary>戦闘の出来事の合図 (#319)。 戦闘の結果・乱数には何も効かない (知らせるだけ)。 BOT の周回でも鳴るので、 受ける側が BotDriving を見る。</summary>
        public static event Action<CombatCue, string> OnCue;
        internal static void RaiseCue(CombatCue cue, string arg = null) => OnCue?.Invoke(cue, arg);

        // ===== 戦闘状態 =====
        private EnemyData currentEnemy;
        /// <summary>戦闘開始時の HP 率 (0-100)。 行動台帳の blowout 判定に要る
        /// ── 「HP&gt;80% から 1 戦で沈んだ」は終了時の HP では判別できない。</summary>
        private int _hpPctAtCombatStart = 100;
        /// <summary>戦闘開始時の HP 実数。 **この戦闘で受けた被ダメ**を出すのに要る。
        /// <c>CombatResult.damageTaken</c> は最大HP との差なので、 削れた HP を持ち越して
        /// 始まった戦闘では前の戦闘の分が混ざる ── 台帳の激しさ判定には使えない。</summary>
        private int _hpAtCombatStart;
        private int playerHP;
        private int playerMaxHP;
        private int enemyHP;
        private bool metaLethalSurviveUsed; // メタデバフ Lv9: 敵の初回致命傷を1HPで耐える
        private bool metaAgilityDodgeUsed;  // メタデバフ Lv2 俊敏: 敵が初回被弾を回避済みか
        /// <summary>挑戦デバフ〈天変地異〉: この戦闘でボスが放った「強化対象の撃」の回数。
        /// **最初の最大 3 撃で終了する** ── 深層で恒常倍率にしないため (§15-2 v3.0)。</summary>
        private int challengeBossStrikeCount;
        private int fleeAfterTurns;          // >0 のとき、このターン数を終えても未決着なら敵が逃走（偽の商人）

        // ── 逃げる (2026-09-28・docs/GAME.md §6-3) ──
        //   プレイヤーのターン (配線の前) に選べる。 そのターンはこちらの攻撃が発生せず、 敵の予告攻撃は
        //   ブロック有効で受ける (配線したブロック端子で軽減できる)。 生き残ったらそこで戦闘を抜ける。
        //   代償 (物資 −100・ゴールド半減・報酬なし・直前の点へ戻る) は GameManager 側。
        private bool _fleeRequested;
        /// <summary>この戦闘で逃げられるか。 GameManager が戦闘開始時に立てる
        /// (航行マップの層の戦闘・エリート・追跡者／使い魔の戦闘だけ。 層のボス・イベント戦では false)。</summary>
        public bool FleeAllowed { get; set; }
        /// <summary>このターンに逃げると宣言済みか。</summary>
        public bool FleeRequested => _fleeRequested;
        /// <summary>直前の戦闘が逃げて終わったか。 CombatResult.playerFled と同じ値。</summary>
        public bool LastCombatFled { get; private set; }

        /// <summary>逃げると宣言する。 次の <see cref="ExecuteTurn"/> がそのターンを逃げとして解決する。
        /// 層のボスからは逃げられない (<see cref="FleeAllowed"/> が false)。</summary>
        public bool RequestFlee()
        {
            if (!isCombatActive || !FleeAllowed) return false;
            if (currentEnemy != null && GameLoop.BossIds.IsBoss(currentEnemy.id)) return false;
            _fleeRequested = true;
            return true;
        }
        private int playerDiceCount;
        private int playerDiceMax;
        private int playerAttackPower = 2;            // #2 案A': 装備武器の素火力（勝利base = attackPower + floor(|差|/3)）
        /// <summary>装備武器の防御・貫通 (ADR-0013)。 戦闘開始時に解決し、 ctx の土台へ写す。</summary>
        private int _weaponDefense, _weaponArmorPen;
        private const int WeaponDiffPerBonus = 3;     // #2 案A': 差ボーナス＝floor(|差|/3)（差3ごとに+1）。会心には非干渉
        /// <summary>武器 + 層補正の会心率 (小数)。 パッシブ・メタ分は判定時に足す。</summary>
        private float playerCritBaseRate;
        private bool isCombatActive;

        // パリィ / オーバーロード (タイミング判定) は ADR-0010 で全廃した。
        //   反射神経を要求する技量帯を、 ダイス 5 個をどう分割して役を作るかという
        //   **判断の技量帯**へ移すのが ADR-0010 の主眼で、 両者を併存させると
        //   「上手さ」の定義が二重になる。 予見メタ軸もこれに連座して消えた (§24)。

        private List<TurnResult> turnLog = new List<TurnResult>();

        /// <summary>
        /// 時限バフ（解放者）等の効果で、戦闘中の最大HPと現在HPを一時的に増やす。
        /// 戦闘終了で playerMaxHP は次戦闘で再設定されるため特別なリセット不要。
        /// </summary>
        public void GrantTemporaryHpBonus(int amount)
        {
            if (amount <= 0) return;
            playerMaxHP += amount;
            playerHP = Math.Min(playerMaxHP, playerHP + amount);
            var ctx = PassiveSkillManager.Instance?.Context;
            if (ctx != null)
            {
                ctx.playerMaxHP = playerMaxHP;
                ctx.playerCurrentHP = playerHP;
            }
        }

        // [撤去 2026-09-13] TryTriggerOverload / OverloadFires ── 出力 r10 の旧極点。
        //   反動を HP でも 物資 でも成立させられず、 〈戦意〉(累積成長) へ差し替えた。
        //   経緯は MetaProgression.MetaPanel.BattleSpiritUnlocked。

        /// <summary>
        /// 戦闘終了時にプレイヤーHPを最大値まで回復（泉の祝福）。
        /// FinishCombat の冒頭で呼ばれた場合、CombatResult にも反映される。
        /// </summary>
        public void HealPlayerToFull()
        {
            playerHP = playerMaxHP;
            var ctx = PassiveSkillManager.Instance?.Context;
            if (ctx != null) ctx.playerCurrentHP = playerHP;
        }

        /// <summary>戦闘中にプレイヤーへ直接ダメージ（中毒等の時限デバフから呼ばれる）。</summary>
        public void DamagePlayerDirect(int amount)
        {
            if (amount <= 0 || !isCombatActive || LethalParry.InvincibleThisTurn) return;
            var ctx = PassiveSkillManager.Instance?.Context;
            int minHp = ctx != null && ctx.painkillerArmedThisTurn && playerHP > 0 ? 1 : 0;
            if (minHp == 1 && playerHP - amount <= 0)
                GameLoop.LastStand.RecordExternalRevival(GameLoop.LastStand.RevivalKind.Painkiller, playerMaxHP, 1, playerMaxHP);
            playerHP = Math.Max(minHp, playerHP - amount);
            if (ctx != null) ctx.playerCurrentHP = playerHP;
        }

        /// <summary>実 HP 確定後の〈不抜の聖紋〉80% 割れ判定 &amp; 〈二拍目の心臓〉50% 以下即時発動チェック。</summary>
        internal void CheckPostPlayerHpLoss(CombatContext ctx)
        {
            if (ctx == null) return;
            if (ctx.oathArmed && !ctx.oathBroken && playerMaxHP > 0 && playerHP * 5 < playerMaxHP * 4)
            {
                ctx.oathBroken = true;
                if (Debug.unityLogger.logEnabled) Debug.Log($"[不抜の聖紋] HP 80% 割れにより破棄 (HP {playerHP}/{playerMaxHP})");
            }
            ItemSystem.PassiveSkills.Effects.SecondBeatHeart.TryTrigger(ctx);
        }

        /// <summary>非タイル特殊戦（追跡者・使い魔・強盗）中は現在マスの種別（EliteBattle / Boss 等）を継承しない。</summary>
        private static bool IsNonTileCombat()
        {
            var gm = GameLoop.GameManager.Instance;
            if (gm == null) return false;
            return gm.InMapEncounterCombat || (gm.Run != null && gm.Run.shopRobberyInProgress);
        }

        private static EnemyKind ResolveCurrentEnemyKind()
        {
            if (IsNonTileCombat()) return EnemyKind.Normal;
            var node = MapSystem.MapManager.Instance?.CurrentNode;
            return node != null ? node.EffectiveType.ToEnemyKind() : EnemyKind.Normal;
        }

        /// <summary>前ターンの配線 (今ターンの起点)。 〈不器用〉の変更本数制限を
        /// 方策側が守るために要る。 配列は内部のものなので**書き換えないこと**。</summary>
        public DiceTerminal[] CurrentWiring => mutualWiring;

        public bool IsCombatActive => isCombatActive;

        /// <summary>診断: <c>StartCombatInternal</c> が敵の確定まで到達した最後の戦闘通番。
        /// <see cref="StartCombatCompleted"/> と食い違っていれば、 開始処理が途中で抜けている。</summary>
        public int StartCombatEntered { get; private set; } = -1;
        /// <summary>診断: <c>isCombatActive</c> を立てるところまで到達した最後の戦闘通番。</summary>
        public int StartCombatCompleted { get; private set; } = -1;
        public EnemyData CurrentEnemy => currentEnemy;
        public int PlayerHP => playerHP;
        /// <summary>装備武器の素火力 (ADR-0009 配線ポリシーの撃破判定用)。</summary>
        public int PlayerAttackPower => playerAttackPower;
        public int PlayerMaxHP => playerMaxHP;
        /// <summary>武器 + 層補正の会心率 (小数・0.15 = 15%)。
        /// BOT の方策が会心の期待値を組むのに要る (旧 SuperCombatAI は 2026-11-12 に削除)。</summary>
        public float PlayerCritBaseRate => playerCritBaseRate;
        public int EnemyHP => enemyHP;
        public int CurrentCombatTurn => PassiveSkillManager.Instance?.Context?.currentTurn ?? 0;
        public int EnemyMaxHP => currentEnemy != null ? currentEnemy.maxHP : 0;

        // ===========================================================
        //  外部アイテム効果用API
        // ===========================================================

        /// <summary>
        /// プレイヤーのHPを回復（戦闘外でも使用可能）
        /// </summary>
        /// <param name="amount">回復量</param>
        /// <returns>実際に回復した量</returns>
        /// <summary>全部の戦闘の敵に〈狂暴化〉(<see cref="Berserk"/>) を足す (既に持っていれば何もしない・2026-11-21〜 ボス以外にも ── あらゆる膠着の最後の受け皿)。
        /// 戦闘の開始 (StartCombat) と、 ヴェスカの段の差し替え (SwapEnemy) の 2 か所が呼ぶ。
        /// 説明文は Berserk の定数から組む (<see cref="Berserk.Description"/>) ── 51 ターン目から、 この敵の攻撃 +10 (以後 5 ターンごとに +10・enemyDiceTotalBonus) ・
        /// 攻撃は守りを通さない (enemyAttackIgnoresGuard) ・ プレイヤーの回復を封じる (healBlocked) ・ この敵が受ける主攻撃のダメージ ×3 (enemyDamageTakenMultiplier)。</summary>
        private static void AddBerserk(List<EnemyPassiveEntry> skills)
        {
            const string id = ItemSystem.PassiveSkills.Effects.Berserk.Id;
            if (skills.Exists(e => e != null && e.internalName == id)) return;
            skills.Add(new EnemyPassiveEntry
            {
                internalName = id,
                skillName = "狂暴化",
                description = ItemSystem.PassiveSkills.Effects.Berserk.Description,
            });
        }

        public int HealPlayer(int amount)
        {
            if (amount <= 0) return 0;

            // 呪いの渇き: HP回復効果を半減 / 狂暴化: 回復完全封印
            var psmCtxForHeal = PassiveSkillManager.Instance?.Context;
            if (psmCtxForHeal != null && psmCtxForHeal.healBlocked)
            {
                Debug.Log("[CombatManager] 狂暴化: 回復が封じられている (回復0)");
                return 0;
            }
            if (psmCtxForHeal != null && psmCtxForHeal.healHalved)
                amount = Math.Max(1, amount / 2);
            // 挑戦デバフ〈遅い回復〉: **あらゆる回復に掛かる**ので、 戦闘中の回復
            //   (吸血・消耗品・イベント) もここで削る。 回復スポットだけを触っていた
            //   旧〈浅い眠り〉が 3 度測って一度も効かなかったのは、 対象が狭すぎたため。
            {
                float hm = MetaProgression.MetaDebuffApplicator.GetHealMultiplier();
                if (hm < 1f) amount = Math.Max(1, Mathf.RoundToInt(amount * hm));
            }
            // 〈不完全な修復〉(門・2026-09-14): 血を回さなかったので傷が塞がらない。
            //   **ここが回復の唯一の絞り込み点**なので、 消耗品・吸血・パッシブ・イベントの
            //   どの経路から来た回復にも掛かる。 シールドは加算点が 13 箇所に散っていて
            //   絞り込み点が無いため対象外 (全部に足すと必ずどれかが漏れる)。
            amount = GameLoop.GateFlaws.ApplyRepairPenalty(GameLoop.GameManager.Instance?.Run, amount);
            if (amount <= 0) return 0;

            MetaProgression.Achievements.AchievementService.NoteHealRequested(amount);
            int oldHP = playerHP;
            int newHP = Math.Min(playerMaxHP, playerHP + amount);
            int actualHealed = newHP - oldHP;
            
            playerHP = newHP;
            
            // 戦闘中の場合、CombatContextも更新
            var psm = PassiveSkillManager.Instance;
            if (psm != null && psm.Context != null)
            {
                psm.Context.playerCurrentHP = playerHP;
                psm.Context.healAppliedTotal += actualHealed; // 検証計測
            }

            if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] Player healed: {actualHealed} HP ({oldHP} → {playerHP})");
            return actualHealed;
        }

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _shuttingDown = false;
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        // ===========================================================
        //  戦闘開始
        // ===========================================================

        /// <summary>
        /// モンスター名(ID)を指定して戦闘開始
        /// </summary>
        /// <param name="enemyId">enemies.json の id</param>
        /// <param name="playerMaxHP">プレイヤーの最大HP</param>
        /// <param name="playerDiceCount">プレイヤーのダイス数</param>
        /// <param name="playerDiceMax">プレイヤーのダイス最大出目</param>
        /// <param name="playerCritRate">武器と層補正による会心率 (小数・0.11 = 11%)</param>
        public void StartCombat(string enemyId, int playerMaxHP,
            int playerDiceCount, int playerDiceMax, float playerCritRate = 0f, int[] equippedDiceFaces = null,
            bool suppressTerminalRoles = false, GameLoop.DiceFaceParts.Tier[] equippedFaceTiers = null)
        {
            var enemy = EnemyDatabase.Get(enemyId);
            if (enemy == null)
            {
                Debug.LogError($"[CombatManager] Enemy not found: {enemyId}");
                return;
            }

            StartCombatInternal(enemy, playerMaxHP, playerDiceCount, playerDiceMax, playerCritRate, equippedDiceFaces, suppressTerminalRoles, equippedFaceTiers);
        }

        /// <summary>
        /// EnemyData を直接指定して戦闘開始
        /// </summary>
        public void StartCombat(EnemyData enemy, int playerMaxHP,
            int playerDiceCount, int playerDiceMax, float playerCritRate = 0f, int[] equippedDiceFaces = null,
            bool suppressTerminalRoles = false, GameLoop.DiceFaceParts.Tier[] equippedFaceTiers = null,
            EnemyData secondary = null)
        {
            if (enemy == null)
            {
                Debug.LogError("[CombatManager] Enemy data is null!");
                return;
            }

            StartCombatInternal(enemy, playerMaxHP, playerDiceCount, playerDiceMax, playerCritRate, equippedDiceFaces, suppressTerminalRoles, equippedFaceTiers, secondary);
        }

        // ============================================================
        //  2 体戦 (エンカウントプリセット・2026-08-28)
        // ============================================================

        /// <summary>2 体目の敵。 null = 単体戦。
        ///
        /// <para>与ダメージは 1 体目と同額がそのまま入り、 攻撃は独立した 2 つ目のパケットとして飛ぶ。
        /// <b>パッシブは 1 体目のものと合わせて登録するが、 同名は 1 回だけ</b>
        /// (<see cref="StartCombatInternal"/> の該当ブロック)。</para>
        ///
        /// <para><b>なぜ同名を弾くか。</b> 敵側の状態は単一の <see cref="CombatContext"/> に
        /// 平置きされている ── <c>enemyBleedStacks</c> / <c>enemyShield</c> / <c>enemyDiceTotalBonus</c> や、
        /// <see cref="SwapEnemy"/> が <c>sg_</c>・<c>ashen_</c>・<c>berserk_</c> といった<b>接頭辞で掃除している</b>
        /// <c>accumulatedValues</c> がそれ。 同名を 2 回登録すると同じキーへ二重に積み、
        /// <b>静かに 2 倍の効果になる</b>。 「2 体いるぶん濃くなる」のは意図ではないので、
        /// 登録は種類の和集合で採る。 <b>別名のパッシブは両方とも効く。</b></para>
        ///
        /// <para>シールド・出血・遺物・踏みとどまりといった<b>個体に紐づく状態は 1 体目のもの</b>で、
        /// 2 体目は独自に持たない。 個体別に持たせるなら、 先に敵側状態を敵ごとに分けること。</para></summary>
        private EnemyData secondaryEnemy;
        private int secondaryHP;
        /// <summary>[計装] SkillDiag 用: 戦闘開始時の HP / 最大 HP / 種類。</summary>
        private int _diagStartHp, _diagStartMaxHp, _diagKind;

        /// <summary>このターンの 2 体目の攻撃値。 予告 (柱3) で確定し、 解決でも同じ値を使う。</summary>
        private int _secondaryAtkThisTurn;
        /// <summary>このターンの 2 回目のパケットが、 挑戦カード〈連撃〉の 1 体目の追撃か (2 体目ではない)。</summary>
        private bool _twinStrikeThisTurn;
        /// <summary>SwapEnemy が走った通し番号 (援護の連続発射中の形態変化即時停止ヒューズ用)。</summary>
        private int _swapSeq;
        /// <summary>1 体目の削りをターンの終盤で 2 体目へ一括相殺する区間内か (区間外の援護射撃は 2 体目にも直接反映する)。</summary>
        private bool _inPrimaryMirrorWindow;
        /// <summary>配線解決より後 (またはターン開始時) に〈制圧の煙幕弾〉が発動し、このターンの敵直接攻撃にまだ減算を掛けていないか。</summary>
        private bool _supportSmokePendingThisTurn;
        /// <summary>このターン既に <c>FireEnemyTrigger(OnTurnStart)</c> が走ったか (ヴェスカ〈解析演算〉の再使用待ち減算との前後関係同期用)。</summary>
        private bool _enemyTurnStartFiredThisTurn;
        /// <summary>配線解決より後に援護軸が足したブロック量 (<c>lateBlock</c> での <see cref="FinalBlockSum"/> 再評価判定用)。</summary>
        private int _supportLateBlockThisTurn;

        /// <summary>直近ターンの【援護】発射イベント列 (Wave 2 UI/VFX 連携用・無ければ空)。</summary>
        public IReadOnlyList<SupportShotRecord> LastSupportShots
            => PassiveSkillManager.Instance?.Context != null
             ? (IReadOnlyList<SupportShotRecord>)PassiveSkillManager.Instance.Context.supportShotsThisTurn
             : Array.Empty<SupportShotRecord>();

        /// <summary>開幕援護 (ApplySupportTurnStart) でヴェスカが段階遷移した場合の遷移前スナップショット (UI/VFX 連携用)。</summary>
        public EnemyData TurnStartVescaPrevEnemy { get; private set; }
        public int TurnStartVescaPrevHp { get; private set; }
        public int TurnStartVescaPrevMaxHp { get; private set; }

        private static bool HasMugaMushin()
        {
            var ids = PassiveSkillManager.Instance?.ActivePlayerSkillIds;
            if (ids == null) return false;
            for (int i = 0; i < ids.Count; i++) if (ids[i] == "無我無心") return true;
            return false;
        }

        /// <summary>2 体目の残り HP。 0 = 撃破済み or 単体戦。</summary>
        public int SecondaryEnemyHP => secondaryHP;
        public EnemyData SecondaryEnemy => secondaryEnemy;
        public bool IsPairEncounter => secondaryEnemy != null;
        /// <summary>このターンの 2 回目の攻撃が挑戦カード〈連撃〉の追撃か (BOT の配線評価用)。</summary>
        public bool TwinStrikeThisTurn => _twinStrikeThisTurn;
        /// <summary>挑戦カード〈鋼の皮膚〉の初回の致命傷耐えがまだ残っているか (BOT の配線評価用)。</summary>
        public bool ChallengeSteelReady => MetaProgression.MetaDebuffApplicator.EnemySurvivesFirstLethal() && !metaLethalSurviveUsed;

        /// <summary>2 体目を私物化して整える。 1 体目と同じ前処理 (BossParams.Apply・厚い皮膚) を通す ──
        /// 通さないと挑戦デバフが 1 体目にしか掛からず、 高難度ほどペアが相対的に軽くなる。
        /// <b>状態は書かない</b>。 呼び出し側 (<see cref="StartCombatInternal"/>) が
        /// パッシブ登録より前に据える必要があるため。</summary>
        private EnemyData PrepareSecondary(EnemyData secondary, EnemyData primary)
        {
            if (secondary == null) return null;
            var e = CombatSystem.BossParams.Apply(secondary).Clone();

            float thick = MetaProgression.MetaDebuffApplicator.GetEnemyHpMultiplier();
            if (thick > 1.001f) e.maxHP = Mathf.Max(1, Mathf.RoundToInt(e.maxHP * thick));

            // 攻撃ロールの乱数キーは "enemy.atkRoll." + id。 1 体目と同 ID だと
            //   **毎ターン完全に同じ目を出す**ので、 衝突する場合だけキーを分ける。
            if (primary != null && e.id == primary.id) e.id = e.id + "#2";
            return e;
        }

        /// <summary>偽の商人戦用: 規定ターン数を終えても未決着なら敵が逃走する。
        /// StartCombat の後に呼ぶ（StartCombat 内で 0 にリセットされるため）。</summary>
        public void SetFleeAfterTurns(int turns) => fleeAfterTurns = Mathf.Max(0, turns);

        /// <summary>敵のダイス合計値へ毎ロール加算するボーナスを足す（偽の商人「貪欲」等）。
        /// StartCombat の後（ctx 生成後）に呼ぶ。</summary>
        public void AddEnemyDiceTotalBonus(int bonus)
        {
            var ctx = PassiveSkillManager.Instance?.Context;
            if (ctx != null && bonus > 0) ctx.enemyDiceTotalBonus += bonus;
        }

        private void StartCombatInternal(EnemyData enemy, int pMaxHP,
            int pDiceCount, int pDiceMax, float pCritRate, int[] equippedDiceFaces = null,
            bool suppressTerminalRoles = false, GameLoop.DiceFaceParts.Tier[] equippedFaceTiers = null,
            EnemyData secondary = null)
        {
            if (isCombatActive)
            {
                Debug.LogWarning("[CombatManager] Combat already active!");
                return;
            }

            // 2 体戦の持ち越し防止。 SetSecondaryEnemy は StartCombat の**後**に呼ばれるので、
            //   ここで必ず落としておかないと前の戦闘の 2 体目が居座る。
            secondaryEnemy = null;
            secondaryHP = 0;
            _inPrimaryMirrorWindow = false;
            _supportSmokePendingThisTurn = false;
            _enemyTurnStartFiredThisTurn = false;
            _supportLateBlockThisTurn = 0;
            // ADR-0011 〈富〉(目 9) の報酬加算は戦闘ごと。 持ち越さない。
            { var goldRun = GameLoop.GameManager.Instance?.Run; if (goldRun != null) goldRun.roleGoldBonusPct = 0; }

            // ボスの数値 (固有面ダイス・BossParams.Overrides の差し替え) を適用 (非ボスは素通り)
            enemy = CombatSystem.BossParams.Apply(enemy);

            // **ここから下は enemy を書き換えてよい**、 という不変条件をこの1行で作る。
            //   BossParams.Apply が複製を返すのは署名ダイスボスだけで、 非ボスや調整値の無い
            //   ボスでは **EnemyDatabase の共有インスタンスがそのまま返る**。 それを書き換えると
            //   遭遇ごとに効果が複利で積み上がり、 ラン間でも消えない (EnemyDatabase は再読込しない)。
            //   実測: 厚い皮膚 ×1.1 の直書きでスライムの maxHP が 72 → 2,068,124,672 → int 溢れ →
            //   Mathf.Max(1,…) で 1 に固着。 挑戦を 0pt に戻しても復旧せず、 固定難易度スイープが
            //   全フェーズ全滅した (2026-08-04)。 個別の書き換え箇所で複製を思い出す設計は破綻するので、
            //   入口で一度だけ確実に私物化する。
            if (enemy != null) enemy = enemy.Clone();

            // エスカレーションの「ボス戦」の旗 (挑戦カード「ボス戦ではエスカレーションが毎ターン進む」)
            Escalation.BossFight = enemy != null && GameLoop.BossIds.IsBoss(enemy.id);
            Escalation.PhaseStartTurn = 1;
            // 整備盤〈先制解析ユニット〉(2026-11-23): 各層の最初の通常戦 N 回、 敵の攻撃 −M% (予告の前・Escalation.GetMultiplier)
            Escalation.OpenerCutPct = 0;
            {
                var orun = GameLoop.GameManager.Instance?.Run;
                if (orun != null && enemy != null && !enemy.elite && !Escalation.BossFight)
                {
                    orun.layerNormalFights++;
                    if (orun.layerNormalFights <= MetaProgression.MetaBuffApplicator.GetOpenerFights())
                        Escalation.OpenerCutPct = MetaProgression.MetaBuffApplicator.GetOpenerAtkCutPct();
                }
            }
            // 不安定化 (2026-11-13・GAME.md §5-12): エスカレーションの段が上がるたびに +1 (ボス戦は除く)。 この戦闘で見た一番高い段を 0 から数える
            _instabilityEscStage = 0; _cueEscStage = int.MinValue;
            GameLoop.GameManager.Instance?.NoteCombatStartedForInstability();
            // ボスのダウン (2026-11-13・HP の目盛り): 目盛りを入れ、 大技の周期の起点を 0 に戻す (目盛りの無い敵は何もしない)
            ResetBossDown(enemy, newCombat: true);
            // 挑戦デバフ〈厚い皮膚〉: 敵の最大HP ×1.10 / ×1.20 / ×1.30。
            float thickSkin = MetaProgression.MetaDebuffApplicator.GetEnemyHpMultiplier();
            if (thickSkin > 1.001f && enemy != null)
            {
                int before = enemy.maxHP;
                enemy.maxHP = Mathf.Max(1, Mathf.RoundToInt(enemy.maxHP * thickSkin));
                if (Debug.unityLogger.logEnabled) Debug.Log($"[厚い皮膚] {enemy.displayName} 最大HP {before} → {enemy.maxHP} (×{thickSkin:F2})");
            }
            // T4-B〈鋼の皮膚〉: **ボスだけ**最大HP ×1.20。 厚い皮膚 (全敵) と対象を分ける。
            {
                float bossHp = MetaProgression.MetaDebuffApplicator.GetBossHpMultiplier();
                if (bossHp > 1.001f && enemy != null && GameLoop.BossIds.IsBoss(enemy.id))
                {
                    int before = enemy.maxHP;
                    enemy.maxHP = Mathf.Max(1, Mathf.RoundToInt(enemy.maxHP * bossHp));
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[鋼の皮膚] {enemy.displayName} 最大HP {before} → {enemy.maxHP} (×{bossHp:F2})");
                }
            }

            // 嵐 (2026-11-13・GAME.md §5-12): 航行の地図で嵐の中の点に居る時に始まった戦闘は、 敵に〈嵐〉(攻撃 +N・戦闘を通して) を付ける。
            //   隠し倍率にしない ── 敵のパッシブの欄に名前と説明が出る (効果は StormEnemy・足し先は enemyDiceTotalBonus)。 ボスの点は常に嵐の外なのでボスには付かない。
            //   2 体戦は 1 体目に付ける (敵側の状態は 1 体目のもの・同名のパッシブは 1 回だけ登録)。
            if (enemy != null && !GameLoop.BossIds.IsBoss(enemy.id))
            {
                var stormSim = GameLoop.GameManager.Instance?.FreeMap;
                if (stormSim != null && stormSim.StormMode && stormSim.InStorm(stormSim.Me))
                {
                    var list = enemy.passiveSkills != null ? new System.Collections.Generic.List<EnemyPassiveEntry>(enemy.passiveSkills) : new System.Collections.Generic.List<EnemyPassiveEntry>();
                    list.Add(new EnemyPassiveEntry { internalName = ItemSystem.PassiveSkills.Effects.StormEnemy.Id, skillName = "嵐",
                                                     description = $"嵐の中で戦っている。攻撃 +{MapSystem.FreeMove.FreeMapParams.StormEnemyAttack}" });
                    enemy.passiveSkills = list;
                }
            }

            // 業物廃止 (2026-08-10) の代償は **enemies.json の基礎 maxHP を直接下げる**形で入れた
            //   (4層以降の敵を ×0.90)。 ランタイム倍率にすると、 表示される敵HPと実HPが
            //   ずれて調整の基準が二重になる。 §13-3 の「隠し倍率禁止・実数値を直接調整」と同じ理由。

            currentEnemy = enemy;
            // **戦闘開始が途中で失敗したことを黙って落とさない。**
            //   ここから `isCombatActive = true` までの間で抜けると、 呼び出し側から見ると
            //   「フェーズは Combat なのに戦闘が動かない」＝ 無限ループになり、
            //   ストール検出が「phase=Combat」としか言わないので原因が残らない。
            //   実際 旧 Ultra の resume 実装 (2026-11-13 削除) でこれを踏み、 特定に丸一日かかった。
            StartCombatEntered = _combatSeq;

            // ラン中所持パッシブと装備品を PassiveSkillManager に同期（戦闘ごとに再構築）
            ItemSystem.PassiveSkills.RunPassiveSync.RefreshFromRun(GameLoop.GameManager.Instance?.Run);

            // [廃止 2026-09-14] SinDebuff の敵パッシブ動的注入。
            //   〈門〉リワークで欠陥 3 種はすべて**プレイヤー側の規則**になった
            //   (充電の半減 / 端子ごとの配線上限 / ブロックの貫通)。 敵を強化するのではなく
            //   こちらの手が狭くなる形なので、 敵パッシブへ差し込む経路そのものが要らない。
            //   実装は GateFlaws 各所を参照。

            _combatSeq++;
            // **戦闘中の最大HP はランの真の最大HP を使う (2026-08-04 修正)。**
            //   旧実装は呼び出し側が渡す pMaxHP (= Run.playerHP、 つまり持ち込み現在HP) を
            //   そのまま最大HP にしていた。 その結果:
            //     ・戦闘は常に「HP 100%」で始まる ＝ HP割合を条件にするパッシブが序盤で発動しない
            //     ・回復アイテムの「最大HPの X%」が「持ち込みHPの X%」になり、
            //       **削られているときほど回復量が減る**。 完全回復薬ですら持ち込みHPまでしか戻らない
            //   pMaxHP は「この戦闘を開始する現在HP」として扱い、 最大HP とは分ける。
            var runForHp = GameLoop.GameManager.Instance?.Run;
            this.playerMaxHP = runForHp != null && runForHp.playerMaxHP > 0
                             ? runForHp.playerMaxHP : pMaxHP;
            playerHP = Math.Min(pMaxHP, this.playerMaxHP);
            _hpAtCombatStart = playerHP;
            _hpPctAtCombatStart = this.playerMaxHP > 0
                                ? Mathf.RoundToInt(100f * playerHP / this.playerMaxHP) : 100;
            // [計装 2026-08-22] **7層だけの与ダメ倍率内訳を切り出す。**
            //   7層は 4 形態が 1 戦闘なので、 戦闘の開始と終了で差分を採れば連戦全体が採れる。
            //   書き込み地点 (19 箇所) には一切触らない ── 触ると本体の計測が壊れる危険がある。
            _bd7F = enemy != null && IsVescaBossId(enemy.id);
            if (_bd7F) System.Array.Copy(CombatStats.DamageBreakdown, _bdAtCombatStart, CombatStats.DamageBreakdown.Length);
            enemyHP = enemy.maxHP;
            EnemyHpLedger.BeginForm();   // [計装 2026-11-10] 予約を持ち越さない
            EnemyHpLedger.SourceScope = IsVescaBossId(enemy.id) ? enemy.id : "他";
            // [計測] 7層連戦の 1 段目突入。 2 段目以降との比較の基準になる。
            if (enemy != null && enemy.id == GameLoop.BossIds.VescaP1)
                BossDmgDiag.PhaseEntry(enemy.id, this.playerMaxHP > 0 ? (double)playerHP / this.playerMaxHP : 1.0);
            playerDiceCount = pDiceCount;
            playerDiceMax = pDiceMax;
            playerCritBaseRate = pCritRate;

            // #2 案A': 装備武器の attackPower を解決（RunState.equippedWeaponId・既定2）
            playerAttackPower = 2;
            _weaponDefense = 0; _weaponArmorPen = 0;
            {
                ItemSystem.CompleteItemData apW = null;
                string wid = GameLoop.GameManager.Instance?.Run?.equippedWeaponId;
                if (!string.IsNullOrEmpty(wid)) apW = ItemSystem.ItemDatabase.Instance?.GetItem(wid);
                if (apW != null && apW.attackPower > 0) playerAttackPower = apW.attackPower;
                // 武器の防御・貫通 (ADR-0013)。 "+" 段階で 2 要素目を使う。
                if (apW != null)
                {
                    int plus = GameLoop.GameManager.Instance?.Run?.weaponPlus ?? 0;
                    _weaponDefense = apW.DefenseAt(plus);
                    _weaponArmorPen = apW.ArmorPenAt(plus);
                }
            }
            isCombatActive = true;
            // [計装] 戦闘の種類別の結果 (SkillDiag)。 開始時点の HP と種類を覚えておく。
            _diagStartHp = playerHP;
            _diagStartMaxHp = this.playerMaxHP;
            _diagKind = GameLoop.BossIds.IsBoss(enemy?.id) ? SkillDiag.Boss
                      : ResolveCurrentEnemyKind() == EnemyKind.Elite
                        ? SkillDiag.Elite : SkillDiag.Normal;
            ShieldDiag.CurrentKind = _diagKind;
            HpLossDiag.Begin(_diagKind, GameLoop.GameManager.Instance?.Run?.Depth ?? 1, enemy != null ? enemy.maxHP : 0);   // [計装 2026-11-05]
            StartCombatCompleted = _combatSeq;
            metaLethalSurviveUsed = false;
            metaAgilityDodgeUsed = false;
            challengeBossStrikeCount = 0;
            _secondaryAtkThisTurn = 0;
            _twinStrikeThisTurn = false;
            fleeAfterTurns = 0;
            _fleeRequested = false;
            LastCombatFled = false;
            FleeAllowed = false;   // 戦闘ごとに GameManager が立て直す (既定は逃げられない)
            turnLog.Clear();
            mutualWiring = null; // ADR-0009: 配線は戦闘単位でリセット (ラン跨ぎ既定値は W7 後段)
            BeginTerminalDeck();   // 端子の山札 (ADR-0014): ランの山札を写して切る

            // パッシブスキルマネージャーに敵スキルを登録
            var psm = PassiveSkillManager.Instance;
            var enemySkills = enemy.passiveSkills != null
                ? new List<EnemyPassiveEntry>(enemy.passiveSkills)
                : new List<EnemyPassiveEntry>();

            // 全部の敵に「狂暴化」を付与（50T後のエンレイジ・2026-11-21〜 ボス以外にも）
            AddBerserk(enemySkills);
            // ── 2 体戦 (2026-08-28): 2 体目のパッシブも登録する ──
            //   **同名パッシブは 1 回しか登録しない。** RegisterEnemySkills 側の
            //   `enemySkillNames.Contains` 判定がそのまま重複を弾くので、 単純に連結してよい。
            //   これが必要なのは、 敵側の状態が単一 CombatContext に平置き
            //   (`enemyBleedStacks` / `enemyShield` / `sg_`・`ashen_`・`berserk_` の
            //   accumulatedValues) だからで、 同名を 2 回登録すると同じキーへ二重に積んで
            //   **静かに 2 倍の効果になる**。 「2 体いるぶん濃くなる」のは意図ではない。
            //   OnBattleStart より前に登録する ── 後から足すと 2 体目固有のパッシブだけ
            //   開幕フックを取り逃がす。
            if (secondary != null)
            {
                secondaryEnemy = PrepareSecondary(secondary, enemy);
                if (secondaryEnemy != null)
                {
                    // **不変条件: 2 体目の HP は 1 体目以下。** 与ダメは両方へ同額入るので、
                    //   これが成り立つ限り 2 体目が必ず先に落ちる ＝「1 体目の撃破 = 戦闘終了」で正しい。
                    //   呼び出し側 (GameManager) が HP 順に並べているので通常は素通りするが、
                    //   ここでも締める ── 破れると 2 体目が不死身になる形の壊れ方をする。
                    secondaryHP = Mathf.Clamp(secondaryEnemy.maxHP, 1, Mathf.Max(1, enemy.maxHP));

                    if (secondaryEnemy.passiveSkills != null)
                        foreach (var sp in secondaryEnemy.passiveSkills)
                            if (sp != null) enemySkills.Add(sp);

                    if (Debug.unityLogger.logEnabled) Debug.Log($"[2体戦] 2体目: {secondaryEnemy.displayName} HP{secondaryHP} "
                            + $"攻{secondaryEnemy.EffectiveBaseAttack} "
                            + $"パッシブ{(secondaryEnemy.passiveSkills?.Count ?? 0)}件 (同名は1回のみ登録)");
                }
            }
            // 剣家系〈一対一〉が読む。 **戦闘中は変わらない [persistent]**。
            //   ctx は下の BeginCombat で作られるので、 set はその後 (下記) で行う。

            psm.RegisterEnemySkills(enemySkills);
            if (ComboAttribution.Recording) ComboAttribution.BeginCombat();
            // **this.playerMaxHP (= ランの真の最大HP) を渡す。** pMaxHP は持ち込み現在HP なので、
            // ここに渡すと CombatContext 側の最大HP まで持ち込みHP になり、
            // ctx.playerMaxHP を基準にする判定 (HP割合パッシブ・回復量) が全部ずれる (2026-08-04 修正)。
            psm.BeginCombat(this.playerMaxHP, enemy.maxHP, pDiceMax, enemy.EffectiveRollMax, enemy.threat);
            // T4-C〈凶運〉: ラン単位の封印マスクを戦闘へ持ち込む。
            {
                var kyounCtx = psm.Context;
                var kyounRun = GameLoop.GameManager.Instance?.Run;
                if (kyounCtx != null) kyounCtx.sealedRoleMask = kyounRun?.sealedRoleMask ?? 0;
            }
            // CombatContext のコンストラクタは playerCurrentHP = playerMaxHP で初期化するので、
            // 持ち込みHP へ引き直す。
            if (psm.Context != null) psm.Context.playerCurrentHP = playerHP;
            psm.Context?.playerDamageBySource.Clear(); // 被ダメ ソース別内訳を戦闘開始でリセット

            // (物資の段のデバフ〈迷妄〉は 2026-11-09 に撤去)

            // 装備ダイスの面をコンテキストに設定
            var ctx = psm.Context;
            if (ctx != null && equippedDiceFaces != null)
            {
                ctx.equippedDiceFaces = equippedDiceFaces;
                // 面添字ごとの Tier。 面と対で渡ってくる (EquippedDie.Build)。
                ctx.equippedFaceTiers = equippedFaceTiers;
            }
            // ADR-0010〈無銘の賽〉: このダイスでは端子役が成立しない (手札役・配線役は通常どおり)。
            if (ctx != null) ctx.suppressTerminalRoles = suppressTerminalRoles;
            // 剣家系〈一対一〉の判定材料。 **戦闘開始時に 1 度だけ確定する [persistent]**
            //   ── secondaryEnemy は上で解決済みなので、 ここで写せば戦闘中ぶれない。
            if (ctx != null) ctx.isPairEncounter = secondaryEnemy != null;
            // 防御値と貫通 (ADR-0013)。 敵の防御は〈精鋭〉〈硬鱗〉〈重甲〉が OnBattleStart で足す。
            //   プレイヤーの土台 = 初期値 + 武器 + 整備パネル〈装甲〉。 アイテムの def / pen は毎ターン OnPostRoll で乗る。
            if (ctx != null)
            {
                ctx.enemyDefense = Math.Max(0, enemy.defense);
                ctx.enemyArmorPen = GameLoop.GameHooks.EnemyArmorPen(enemy.id, enemy.armorPen);   // [測定] 差し替えの口 (既定 null = データの値)
                ctx.playerDefenseBase = DefenseFormula.PlayerBaseDefense + _weaponDefense + MetaProgression.MetaBuffApplicator.GetArmorDefense();
                ctx.playerArmorPenBase = _weaponArmorPen;
                ctx.playerDefense = ctx.playerDefenseBase;
                ctx.playerArmorPen = ctx.playerArmorPenBase;
                // ボスのパッシブが BossParams.Param(bossId, …) を引くためにボスidを記録 (非ボスは空)
                ctx.bossId = CombatSystem.BossParams.IsBoss(enemy.id) ? enemy.id : "";
                ctx.lastDamageCause = ItemSystem.PassiveSkills.DeathCause.Normal;

                // (物資の段のデバフ〈苦悩〉は 2026-11-09 に撤去)
            }

            // 消費アイテム: マップで使用した「次戦闘バフ」を ctx へコピーし RunState 側をクリア
            if (ctx != null)
            {
                var rs = GameLoop.GameManager.Instance?.Run;
                if (rs != null)
                {
                    ctx.consShield          = rs.pendingConsShield;
                    ctx.shieldGainedTotal  += rs.pendingConsShield; // 検証計測
                    ctx.consShieldExpireTurn= rs.pendingConsShieldTurns;
                    ctx.consDmgMultPct      = rs.pendingConsDmgMultPct;
                    ctx.consDmgMultTurnsLeft = rs.pendingConsDmgMultTurns;
                    // 2026-06-28: 職業スターター消耗品の pending → ctx コピー
                    if (rs.pendingPolishArmed) ctx.polishArmed = true;
                    if (rs.pendingOathArmed)
                    {
                        ctx.oathArmed = true;
                        // 戦闘開始時 HP が既に 80% 未満なら即 broken (装着しても効果なし)
                        if (ctx.playerMaxHP > 0 && ctx.playerCurrentHP * 5 < ctx.playerMaxHP * 4)
                            ctx.oathBroken = true;
                    }
                    if (rs.pendingDaggerArmed) ctx.daggerArmed = true;
                    rs.ClearPendingCombatConsumables();
                }
            }

            // 2026-07-25 v6: 整備パネル 防御トラック - 開幕シールド (毎戦闘付与)
            if (ctx != null)
            {
                var relicRun = GameLoop.GameManager.Instance?.Run;
                // 整備パネル分は 2026-08-15 に割合軽減へ移したのでここには居ない
                // (GetGuardDamageReductionPct)。 アイテム副次ステータスは 2026-09-15 に全廃。
                // 遺物 (§15-5) は 2026-11-23 に撤去 (開幕シールドは 2026-11-10 に撤去済み)。
                int openingShield = 0;   // (整備パネル〈装甲〉の開幕シールドは刻み 0 のまま 2026-11-20 に〈装甲〉ごと撤去)
                // 〈剛胆〉: 前戦闘の残りシールドを持ち越す。 使い切ったら 0。
                if (relicRun != null && relicRun.carriedShield > 0)
                {
                    openingShield += relicRun.carriedShield;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[MetaBuff] シールド持ち越し +{relicRun.carriedShield} (〈剛胆〉)");
                    relicRun.carriedShield = 0;
                }
                if (openingShield > 0)
                {
                    int gained = openingShield;
                    GainPlayerShield(ctx, gained, "剛胆の持ち越し");
                    // 開幕シールドは戦闘中持続
                    if (ctx.consShieldExpireTurn == 0) ctx.consShieldExpireTurn = -1;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[MetaBuff] 開幕シールド +{gained} (持ち越し)");
                }
            }
            // 2026-07-25 v6: 種火 (充電/臨界/毒/出血) の r2 効果 - 戦闘開始時に適用
            if (ctx != null)
            {
                // 臨界の品を 1 つ以上持つ戦闘は臨界が動く (閾値 36・〈早沸かし釜〉〈恒温の竈〉は HeatCore の旗・品の OnBattleStart より前)
                if (ctx.AxisDepth(ItemSystem.PassiveSkills.AxisRules.Heat) > 0) ItemSystem.PassiveSkills.Keywords.Kw.EnableHeat(ctx);
                // 臨界 r2 保温炉: 前戦闘のメーターを持ち越し (RunState.pendingRinkaiCarryover 経由)
                var runR = GameLoop.GameManager.Instance?.Run;
                if (runR != null && runR.pendingRinkaiCarryover > 0)
                {
                    ctx.rinkaiMeter += runR.pendingRinkaiCarryover;
                    if (Debug.unityLogger.logEnabled) Debug.Log($"[MetaBuff] 臨界持ち越し: メーター +{runR.pendingRinkaiCarryover}");
                    runR.pendingRinkaiCarryover = 0;
                }
            }

            // 戦闘相手の種別を CombatContext に設定 (暗殺教団契約等で参照)
            // MapManager.CurrentNode の TileType から導出。 ノード未取得時は Normal フォールバック。
            var combatCtx = psm.Context;
            if (combatCtx != null)
            {
                combatCtx.currentEnemyKind = ResolveCurrentEnemyKind();
                // 〈門〉②起動 (堅牢): シールド獲得量 +%・自然減衰の維持率 +% (OnBattleStart より前に立てる)
                int gBoon = GameLoop.GameManager.Instance?.Run?.gateBoon ?? 0;
                if (GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindShield)
                {
                    int rt = GameLoop.GateBoons.RelicTier(gBoon);
                    combatCtx.shieldGainPct += GameLoop.GateBoons.ShieldGainPct(rt);
                    combatCtx.shieldKeepBonusPct += GameLoop.GateBoons.ShieldKeepPct(rt);
                }

                // 援護の軸 (SupportCore) の戦闘初期化 (開幕効果は敵 OnBattleStart の直後に ApplySupportBattleStart で一括発火する)
                combatCtx.supportShots.Clear();
                combatCtx.supportShotsThisTurn.Clear();
                combatCtx.supportWiredEndIdx = -1;
                TurnStartVescaPrevEnemy = null;
                TurnStartVescaPrevHp = 0;
                TurnStartVescaPrevMaxHp = 0;
                combatCtx.supportState = new SupportCore.State
                {
                    items = _deck != null ? _deck.state.supportItems : SupportCore.ItemsOf(GameLoop.GameManager.Instance?.Run),
                    turn = 0,
                    enemyDefense = combatCtx.enemyDefense,
                    weaponAtk = playerAttackPower,
                    weaponDef = _weaponDefense,
                    weaponPen = _weaponArmorPen,
                    sparkFlat = MetaProgression.MetaBuffApplicator.GetSparkSupportFlatBonus(),
                    gatePct = GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindRole
                            ? GameLoop.GateBoons.SupportDmgPct(GameLoop.GateBoons.RelicTier(gBoon)) : 0,
                    supplyFireBlock = CardRules.SupportFireBlock,
                };
            }
            if (combatCtx != null)
                combatCtx.rerollsRemaining = CalcInitialRerolls(GameLoop.GameManager.Instance?.Run);

            // 魔王の威圧 等の戦闘開始時スキル処理 (他 7 軸の発火順は完全維持)
            psm.FireTrigger(PassiveSkillTrigger.OnBattleStart);
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnBattleStart);
            // [C4] ResolvingKey == 0 窓で先行 OnBattleStart 秘宝の削りを enemyHP へ一本化してから開幕援護を実行する
            SyncHPFromContext(combatCtx);
            ApplySupportBattleStart(combatCtx);
            // 充電の種火 r2: 戦闘開始時の充電 (2026-11-07)
            if (combatCtx != null && MetaProgression.MetaBuffApplicator.GetChargeOpening() > 0)
                combatCtx.AddCharge(MetaProgression.MetaBuffApplicator.GetChargeOpening());
            // ラン指定の戦闘の始めの充電 (チュートリアルの狼戦: 2 ターン目に振り直せるように・指定が無ければ 0)
            int specCharge = GameLoop.RunSpec.OpeningCharge(currentEnemy?.id);
            if (combatCtx != null && specCharge > 0) combatCtx.AddCharge(specCharge);

            // パッシブ刻印: 戦闘開始時の効果を適用 (HP回復・シールド付与・ダイス補正等)
            // 敵の戦闘開始スキルによるHP減少適用
            ctx = psm.Context;
            if (ctx != null)
            {
                float hpReduction = ctx.GetAccumulated("enemyMaxHPReduction");
                if (hpReduction > 0)
                {
                    playerHP = Math.Max(1, playerHP - (int)hpReduction);
                    this.playerMaxHP = Math.Max(1, this.playerMaxHP - (int)hpReduction);
                    ctx.playerMaxHP = this.playerMaxHP;
                    ctx.playerCurrentHP = playerHP;
                    CheckPostPlayerHpLoss(ctx);
                }
            }

            // 時限バフ・デバフ（戦闘開始時系）の適用
            EventSystem.TimedEffects.TimedEffectManager.OnCombatStart(
                ctx, GameLoop.GameManager.Instance?.Run, this);

            // 名前付き固有パッシブアイテム（戦闘開始時系）
            ItemSystem.PassiveItems.PassiveItemManager.OnCombatStart(
                ctx, GameLoop.GameManager.Instance?.Run, this);

            OnCombatStart?.Invoke(enemy.id);
            MetaProgression.Achievements.AchievementService.NoteCombatStarted(enemy.id);

            
            // コルヴェンの憤怒 (挑戦カード IV・2026-11-22): ボス戦の戦闘開始時、 現在 HP −N% (1 は残る)。 そのターンの敵の攻撃 +N% は Escalation.GetMultiplier
            var runForWrath = GameLoop.GameManager.Instance?.Run;
            var nodeForWrath = MapSystem.MapManager.Instance?.CurrentNode;
            if (runForWrath != null && !IsNonTileCombat() && nodeForWrath != null && nodeForWrath.type == MapSystem.TileType.Boss)
                if (ApplyWrathHpCut("戦闘開始") && ctx != null) { ctx.playerCurrentHP = playerHP; CheckPostPlayerHpLoss(ctx); }

            if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] ===== COMBAT START: {enemy.displayName} =====");
            if (Debug.unityLogger.logEnabled) Debug.Log($"  Player HP: {playerHP}/{this.playerMaxHP}, Dice: {playerDiceCount}d{playerDiceMax}, Crit: {playerCritBaseRate * 100f:F1}%");
            if (Debug.unityLogger.logEnabled) Debug.Log($"  Enemy  HP: {enemyHP}/{enemy.maxHP}, Dice: {enemy.DiceNotation}, Threat: {enemy.threat}");

            // 開幕援護射撃等で T0 の時点で敵 HP が 0 になった場合は即勝利処理へ繋ぐ
            if (enemyHP <= 0 && playerHP > 0)
            {
                TryAdvanceVescaChain();
                if (enemyHP <= 0 && secondaryHP > 0) secondaryHP = 0;
                if (enemyHP <= 0) FinishCombat();
            }
        }

        /// <summary>援護の軸の戦闘開始効果 (敵 OnBattleStart の直後 = 開幕防御・構えが立った後に一括実行し、一番最後に〈総攻撃の軍配〉で上限充填する)。</summary>
        private void ApplySupportBattleStart(CombatContext ctx)
        {
            if (ctx == null) return;
            ctx.supportState.enemyDefense = ctx.enemyDefense;
            var items = ctx.supportState.items;

            if (SupportCore.Has(items, SupportItems.Beacon))
            {
                if (enemyHP > 0)
                {
                    SupportCore.EnqueueArrows(ref ctx.supportState, 1, SupportCore.ArrowBase(in ctx.supportState, SupportCore.BeaconOffset), SupportCore.BeaconPenPct, SupportCore.SrcBeacon);
                    DrainSupportQueue(ctx);
                }
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.BeaconAmmo, fromOtherRelic: true);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
                RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportBeacon);
            }
            if (SupportCore.Has(items, SupportItems.RivetPauldron))
            {
                YachtRoleEffects.AddNextTurn(ctx, YachtRoleEffects.BlockNextKey, SupportCore.PauldronStartBlock);
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.PauldronStartAmmo, fromOtherRelic: true);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
                RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportRivetPauldron);
            }
            if (SupportCore.Has(items, SupportItems.Pedometer))
            {
                int st = ItemSystem.PassiveSkills.Effects.SupportPedometerEffect.Stored;
                if (st > 0)
                {
                    if (enemyHP > 0)
                    {
                        SupportCore.EnqueueArrows(ref ctx.supportState, st, SupportCore.ArrowBase(in ctx.supportState, SupportCore.PedometerOffset), SupportCore.PedometerPenPct, SupportCore.SrcPedometer);
                        DrainSupportQueue(ctx);
                    }
                    SupportCore.EnqueueGainAmmo(ref ctx.supportState, st, fromOtherRelic: true);
                    if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
                    RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportPedometer);
                }
            }
            if (SupportCore.Has(items, SupportItems.Bugle))
            {
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, SupportCore.BugleStartAmmo, fromOtherRelic: true);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
                RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportBugle);
            }
            if (SupportCore.Has(items, SupportItems.SpareSheaf) && enemyHP > 0)
            {
                SupportCore.EnqueueArrows(ref ctx.supportState, 1, SupportCore.ArrowBase(in ctx.supportState, SupportCore.SpareSheafOffset), SupportCore.SpareSheafPenPct, SupportCore.SrcSpareSheaf);
                DrainSupportQueue(ctx);
                RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportSpareSheaf);
            }

            int sparkAmmo = MetaProgression.MetaBuffApplicator.GetSparkSupportOpeningAmmo();
            int cardAmmo = CardRules.SupportStartAmmo;
            bool hasSupportDeckCard = SupportCore.HasSupportDeckCard(GameLoop.GameManager.Instance?.Run?.terminalDeck)
                || (_deck != null && (SupportCore.HasSupportDeckCard(_deck.draw)
                                   || SupportCore.HasSupportDeckCard(_deck.permanent)
                                   || SupportCore.HasSupportDeckCard(_deck.hand)));
            if (SupportCore.HasSupportLoadout(in ctx.supportState, hasSupportDeckCard, sparkAmmo, cardAmmo)
                && ctx.supportState.weaponDef > 0)
            {
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, ctx.supportState.weaponDef, fromOtherRelic: false);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
            }
            if (sparkAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, sparkAmmo, fromOtherRelic: false);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
            }
            if (cardAmmo > 0)
            {
                SupportCore.EnqueueGainAmmo(ref ctx.supportState, cardAmmo, fromOtherRelic: false);
                if (enemyHP > 0) DrainSupportQueue(ctx); else SupportCore.ClearPending(ref ctx.supportState);
            }

            if (SupportCore.Has(items, SupportItems.WarFan)
                && (ctx.currentEnemyKind == EnemyKind.Elite || ctx.currentEnemyKind == EnemyKind.Boss || Escalation.BossFight))
            {
                SupportCore.FillAmmoToCap(ref ctx.supportState);
                RelicFireProbe.NotifyItem(GameLoop.ItemIds.SupportWarFan);
            }
        }

        /// <summary>コルヴェンの憤怒 (挑戦カード IV): 現在 HP −N% (四捨五入・1 は残る)。 札が無ければ何もしない。 削ったら true。</summary>
        private bool ApplyWrathHpCut(string when)
        {
            float pct = MetaProgression.MetaDebuffApplicator.GetWrathHpCutPct();
            if (pct <= 0f || playerHP <= 1) return false;
            int oldHp = playerHP;
            playerHP = Mathf.Max(1, playerHP - Mathf.RoundToInt(playerHP * pct / 100f));
            if (Debug.unityLogger.logEnabled) Debug.Log($"[{MetaProgression.PermanentDebuffIds.Wrath}] {when}: HP {oldHp}→{playerHP}");
            return true;
        }

        /// <summary>戦闘中にエネミーを差し替える（ヴェスカの 4 連戦で使用）。
        /// プレイヤー状態(HP/ダイス/buffs/currentTurn) は完全保持。
        /// 敵側パッシブと敵固有の accumulatedValues キーは新エネミーのものに置換。</summary>
        /// <param name="newEnemyId">enemies.json の id</param>
        /// <param name="logLabel">遷移ログに使うラベル(例:"ヴェスカ第二形態へ")</param>
        /// <returns>差し替え成功なら true</returns>
        public bool SwapEnemy(string newEnemyId, string logLabel = null)
        {
            // [計測] 7層連戦の段突入時 残HP。 **ここが唯一の合流点**。
            //   旧: TryAdvanceVescaChain 内でのみ記録していたが、 あれは OnTurnEnd より前に
            //   削り切った取りこぼし用の経路なので、 正常経路 (連続実験の予約 → SwapEnemy) を
            //   通る大多数が記録から漏れていた (実測 3380 件に対し 36 件しか拾えず)。
            if (IsVescaBossId(newEnemyId) && playerMaxHP > 0)
            {
                BossDmgDiag.PhaseEntry(newEnemyId, playerHP / (double)playerMaxHP);
                if (newEnemyId == GameLoop.BossIds.VescaFinal) BossDmgDiag.P4Entry(playerHP / (double)playerMaxHP);
            }

            if (!isCombatActive) { Debug.LogWarning("[CombatManager.SwapEnemy] 戦闘中でない"); return false; }
            var newEnemy = EnemyDatabase.Get(newEnemyId);
            if (newEnemy == null) { Debug.LogError($"[CombatManager.SwapEnemy] enemy not found: {newEnemyId}"); return false; }
            // ヴェスカ連戦の各形態にも BossParams.Apply を掛ける
            newEnemy = CombatSystem.BossParams.Apply(newEnemy);
            // StartCombatInternal と同じく入口で必ず複製し、currentEnemy が EnemyDatabase の共有インスタンスを直接参照しない不変条件を保つ。
            newEnemy = newEnemy.Clone();
            // 挑戦 (敵の最大 HP・〈鋼の皮膚〉のボス HP) を連戦の全段に掛ける (2026-11-09)。 旧は 1 段目にしか掛かっていなかった。
            {
                float hpMul = MetaProgression.MetaDebuffApplicator.GetEnemyHpMultiplier()
                            * (GameLoop.BossIds.IsBoss(newEnemy.id) ? MetaProgression.MetaDebuffApplicator.GetBossHpMultiplier() : 1f);
                if (hpMul > 1.001f)
                {
                    newEnemy.maxHP = Mathf.Max(1, Mathf.RoundToInt(newEnemy.maxHP * hpMul));
                }
            }

            string prevName = currentEnemy?.displayName ?? "?";
            // [計装 2026-11-10] 前の段の ctx を通した削り (ターン終了の品など) を、 HP を張り直す前に帳簿へ (enemyHP は変えない)
            {
                var ledgerCtx = PassiveSkillManager.Instance?.Context;
                if (ledgerCtx != null) EnemyHpLedger.CtxSync(enemyHP, Math.Max(0, ledgerCtx.enemyCurrentHP));
                EnemyHpLedger.BeginForm();
                EnemyHpLedger.SourceScope = IsVescaBossId(newEnemy.id) ? newEnemy.id : "他";
            }
            currentEnemy = newEnemy;
            enemyHP = newEnemy.maxHP;
            _swapSeq++;
            // ボスのダウン (2026-11-13): 段ごとに目盛りを入れ直す (割った数・待ちは前の段から持ち越さない。 大技の周期は戦闘を通して数えるので起点はそのまま)
            ResetBossDown(newEnemy, newCombat: false);
            TenyoHeavy.OnStageSwap(newEnemy, PassiveSkillManager.Instance?.Context?.currentTurn ?? 0);
            { int vst = GameLoop.BossIds.VescaStageOf(newEnemy.id); if (vst > 1) RaiseCue(CombatCue.VescaStage, vst.ToString()); }      // 合図 (#319)      // ヴェスカの天与 (2026-11-15): 大技を持つ段 (3・4) は、 入れ替わったターンから周期を数える

            var psm = PassiveSkillManager.Instance;
            if (psm == null) { Debug.LogError("[CombatManager.SwapEnemy] PSM null"); return false; }

            // 敵側パッシブを差し替え（プレイヤー側パッシブは保持）。
            // ボス連戦(ヴェスカ)でも狂暴化を維持する。
            var swapSkills = newEnemy.passiveSkills != null
                ? new List<EnemyPassiveEntry>(newEnemy.passiveSkills)
                : new List<EnemyPassiveEntry>();
            AddBerserk(swapSkills);
            psm.RegisterEnemySkills(swapSkills);

            // 敵側固有 accumulatedValues キーを掃除（プレイヤー側補正は保持）
            // 既知の "enemy-side" prefix を持つキーを除去
            var ctx = psm.Context;
            if (ctx != null)
            {
                var toRemove = new List<string>();
                foreach (var k in ctx.accumulatedValues.Keys)
                {
                    if (k.StartsWith("sg_") || k.StartsWith("ashen_")
                        || k.StartsWith("starfire_") || k.StartsWith("judg")
                        || k.StartsWith("ember_") || k.StartsWith("berserk_")
                        || k == "extraDice" || k == "enemyMaxHPReduction")
                        toRemove.Add(k);
                }
                foreach (var k in toRemove) ctx.accumulatedValues.Remove(k);

                // ctx 敵パラメータも更新（プレイヤー視点で書く: enemy = ボス、player = プレイヤー）
                ctx.enemyMaxHP = newEnemy.maxHP;
                ctx.enemyCurrentHP = newEnemy.maxHP;
                // 段の交代で敵の毒は消える。 〈腐蝕の王冠〉は 50%、 〈門〉②毒起動は 30/50/75/100% (大きい方・切り捨て) が次の段へ残る
                int poisonLeft = ctx.EnemyPoison;
                if (poisonLeft > 0)
                {
                    int gBoon = GameLoop.GameManager.Instance?.Run?.gateBoon ?? 0;
                    int keepPct = ctx.poisonCrown ? 50 : 0;
                    if (GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindPoison)
                        keepPct = Math.Max(keepPct, GameLoop.GateBoons.PoisonKeepPct(GameLoop.GateBoons.RelicTier(gBoon)));
                    ctx.enemyStatusStacks["poison"] = poisonLeft * keepPct / 100;
                }
                ctx.enemyThreat = newEnemy.threat;
                ctx.enemyDiceMax = newEnemy.EffectiveRollMax;
                ctx.enemyDiceTotalBonus = 0;
                ctx.bossDiceBonus = 0; // swapで一旦クリア。新形態の OnBattleStart パッシブ(刹那等)が再設定する
                ctx.enemyDefense = Math.Max(0, newEnemy.defense);   // 新形態の防御値を反映 (ADR-0013)
                ReapplyTacticAcid(ctx);   // 戦術消耗品〈鎧割りの酸瓶〉は「この戦闘中」なので後の段にも
                ctx.enemyArmorPen = GameLoop.GameHooks.EnemyArmorPen(newEnemy.id, newEnemy.armorPen);
                // [計装] 出ていく段の実長を締める。 currentTurn は連戦で通算なので、
                //   開始点 (phaseStartTurn) との差でしか段の長さは出せない。
                if (IsVescaBossId(ctx.bossId))
                {
                    GameLoop.RunChronicle.NotePhaseDuration(
                        Math.Max(1, GameLoop.BossIds.VescaStageOf(ctx.bossId)),
                        ctx.phaseStartTurn, ctx.currentTurn);
                }
                ctx.phaseStartTurn = ctx.currentTurn + 1;
                Escalation.PhaseStartTurn = ctx.phaseStartTurn;
                // コルヴェンの憤怒 (挑戦カード IV): ボスの**各形態**の最初のターンも、 現在 HP −N%
                if (CombatSystem.BossParams.IsBoss(newEnemy.id) && ApplyWrathHpCut("形態の交代")) { ctx.playerCurrentHP = playerHP; CheckPostPlayerHpLoss(ctx); }
                ctx.bossId = CombatSystem.BossParams.IsBoss(newEnemy.id) ? newEnemy.id : "";
                ctx.lastDamageCause = ItemSystem.PassiveSkills.DeathCause.Normal; // 形態swapで死因タグをリセット (前形態の残留防止)
                ctx.enemyPassivesDisabledTurns = 0; // 前形態の〈封じ〉が新形態の OnBattleStart（〈回帰性真理〉等）を潰さないようにリセット
                // (ADR-0011: 役は毎ターン自動で効き、 使用済みの管理を持たないので、 形態交代で戻すものは無い。)
            }

            // 新エネミーの OnBattleStart 発火
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnBattleStart);
            if (ctx != null)
            {
                SupportCore.ClearPending(ref ctx.supportState);
                ctx.supportState.enemyDefense = ctx.enemyDefense;
            }

            string label = string.IsNullOrEmpty(logLabel) ? newEnemy.displayName : logLabel;
            if (Debug.unityLogger.logEnabled) Debug.Log($"[CombatManager] ━━ エネミー差し替え: {prevName} → {label} (HP:{enemyHP}/{newEnemy.maxHP}, Dice:{newEnemy.DiceNotation}, Threat:{newEnemy.threat})");

            // 計測フック: 新フォームを「新エネミーとの遭遇」として通知
            // (AutoRunner 等がチェーン途中フォームのスタッツを取れるようにする)
            GameLoop.GameManager.Instance?.RaiseEnemyEncountered(newEnemy);
            return true;
        }

        /// <summary>〈門〉の決戦調律バフ (段階開始 ＆ 毎ターン開始・2026-12-02)。
        /// <c>psm.BeginTurn()</c> の直後 (= シールド・出血の減衰と毒の Tick が済んだ後) に 1 か所で適用する。
        /// 段階開始 (<c>currentTurn == phaseStartTurn</c>) なら第 1〜4 段それぞれの開幕分もここで入るため、
        /// 第 2〜4 段突入直後の減衰で開幕シールドや出血が削られる不整合が起きない。</summary>
        private void ApplyGateTurnStart(CombatContext ctx, GameLoop.RunState run)
        {
            int boon = run?.gateBoon ?? 0;
            if (boon == 0 || ctx == null) return;

            bool stageStart = ctx.currentTurn == ctx.phaseStartTurn;
            int rk = GameLoop.GateBoons.RelicKind(boon);
            int rt = GameLoop.GateBoons.RelicTier(boon);

            if (stageStart)
            {
                int ss = GameLoop.GateBoons.StageShield(boon);
                if (ss > 0) ctx.consShield += ss;
                int sc = GameLoop.GateBoons.StageCharge(boon);
                if (sc > 0) ctx.AddCharge(sc);
            }

            if (rk == GameLoop.GateBoons.KindCharge)
            {
                int sh = ctx.GetCharge() * GameLoop.GateBoons.ChargeShieldPct(rt) / 100;
                if (sh > 0) ctx.consShield += sh;
            }
            else if (rk == GameLoop.GateBoons.KindShield)
            {
                int atk = (ctx.consShield / GameLoop.GateBoons.ShieldStepSize) * GameLoop.GateBoons.ShieldAtkStep(rt);
                if (atk > 0)
                {
                    ctx.mutualAttackBonus += atk;
                    if (ComboAttribution.Recording) ComboAttribution.NoteTurnBaseAll("", "門の調律", false, atk);
                }
            }
        }

        private static bool IsVescaBossId(string id)
            => !string.IsNullOrEmpty(id) && id.StartsWith(GameLoop.BossIds.Layer7Prefix);

        private static void GainPlayerShield(CombatContext ctx, int amount, string diagSource)
        {
            if (ctx == null || amount <= 0) return;
            ctx.consShield += amount;
            ctx.shieldGainedTotal += amount;
            ShieldDiag.Note(diagSource, amount);
        }

        void OnDestroy()
        {
            if (instance == this) 
            {
                instance = null;
                // イベント購読者のクリーンアップ
                OnCombatStart = null;
                OnTurnEnd = null;
                OnCombatEnd = null;
            }
        }
        
        void OnApplicationQuit()
        {
            _shuttingDown = true;
            if (instance == this) instance = null;
        }

    }
}
