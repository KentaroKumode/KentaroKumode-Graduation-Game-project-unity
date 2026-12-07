using System;
using System.Collections.Generic;

namespace GameLoop
{
    /// <summary>縄張りの宝の中身 (2026-11-12・GAME.md §5-9)。 並びは測定の口が番号でも受けるので変えない。</summary>
    public enum TerritoryTreasureKind
    {
        /// <summary>宝を置かない (旧い作り)。</summary>
        None = 0,
        /// <summary>武器を 1 段鍛える (休憩の「鍛える」と同じ強化・素材は取らない)。 鍛えられない武器なら宝箱の中身。</summary>
        Forge = 1,
        /// <summary>通常の宝箱と同じ中身。</summary>
        Chest = 2,
        /// <summary>偏重が一番高い軸の秘宝 3 択 (2026-11-20・作者承認 S4・system-overhaul-spec §4-2・既定)。 軸の秘宝を 1 つも持たなければ普通の秘宝 3 択。</summary>
        AxisRelic = 3,
    }

    /// <summary>
    /// 本体が外 (BOT・計測) へ判断や記録を委ねる口。 <b>本体は AutoTest の型を参照しない</b> (2026-10-29)。
    ///
    /// <para>どの口も既定は null で、 本体はそのとき自分の既定の振る舞いだけで動く。
    /// BOT は AutoRunner の生成時に差し込み、 破棄時に外す (<c>AutoTest.BotHooks</c>)。
    /// したがって通常のプレイでは BOT の学習データも集計も一切効かない。</para>
    /// </summary>
    public static class GameHooks
    {
        /// <summary>BOT がランを動かしている間 true。 人の操作を受ける画面 (2D の戦闘など) はこの間は手を出さない ──
        /// BOT の <c>ExecuteTurn</c> と画面の「人が操作するターン」がぶつからないように。</summary>
        public static bool BotDriving;

        /// <summary>[2026-11-26] 致死パリィ有効フラグ（既定 true・測定の口で OFF 比較可）。</summary>
        public static bool LethalParryEnabled = true;

        /// <summary>[2026-11-26] 手動パリィ設定（true = 手動リング入力 / false = オートパリィ P(N)=N^3/(N^3+8^3)）。GameSettings から同期。</summary>
        public static bool ManualParrySetting = true;

        /// <summary>[測定] メタ進行 (<c>MetaProgressManager</c>) を PlayerPrefs へ保存しない・PlayerPrefs から読まない (2026-11-12・#119)。
        /// 並列ワーカー (-batchmode の Player) が起動時に立てる。 PlayerPrefs は全ワーカーで共有されるので、
        /// 前の測定が書いた挑戦の難易度などが次の測定のワーカーへ持ち込まれ、 バッチ開始時に読む学習の帯がワーカーごとに割れていた。
        /// 立てるとエディタ実行と同じく毎回まっさらな状態から始まる。 <see cref="Clear"/> では外さない (プロセス単位の設定)。</summary>
        public static bool MetaPersistenceDisabled;

        // ===== 判断 (プレイヤーの選択を代行する口) =====

        /// <summary>開幕パッシブの提示 (〈宝物庫〉r10 の 2〜3 択) から 1 つ選ぶ。 戻り値は添字。
        /// null なら先頭 (選択画面が付くまでの仮)。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseStartingPassive;
        /// <summary>イベント「パッシブアイテムをNつから選ぶ」の提示から 1 つ選ぶ (2026-11-12)。 戻り値は添字。
        /// null なら <see cref="ChooseStartingPassive"/> を使い、 それも null なら人が遊んでいる時は画面で選び、 BOT は先頭。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseOfferedPassive;
        /// <summary>交換マスで差し出す秘宝 (いちばん低いレア度の候補の id) から 1 つ選ぶ (2026-11-20)。 戻り値は添字。 null なら先頭 (人は画面で選ぶ)。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseTradeAway;
        /// <summary>イベント「賽を提示して交換」の 2 種の賽からどれに替えるか (2026-11-20)。 戻り値は添字、 負 = やめる (今の賽のまま)。
        /// null なら人が遊んでいる時は画面で選び、 BOT は替えない。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseOfferedDie;
        /// <summary>挑戦カードの 2 枚 ("デバフの id|バフの id") からどれを受けるか。 null なら人が遊んでいる時は画面で選び、 BOT は先頭。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseChallengeCard;
        /// <summary>端子の山札 (ADR-0014): 戦闘後の報酬の端子 (2〜3 択の名前) からどれを山札に加えるか。 戻り値は添字、 負 = 受け取らない。
        /// null なら人が遊んでいる時は画面で選び、 BOT は先頭。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseTerminalReward;
        /// <summary>イベント「山札から端子を抜く」(2026-11-21): 山札 (ランの山札の名前の並び) から抜く端子の添字。 負 = 抜かない。
        /// null なら人が遊んでいる時は地図へ戻った時の画面で選び、 BOT は抜かない。</summary>
        public static Func<IReadOnlyList<string>, int> ChooseTerminalRemoval;
        /// <summary>[測定] 見せる層 (1..5) の入口で、 難易度の引き方の代わりに受けるカード (id の並び)。 null を返す層は何も受けない。
        /// カードを 1 枚ずつ測るための口 (AutoRunner.challengeForce)。</summary>
        public static Func<int, IReadOnlyList<string>> ForcedChallengeCards;

        /// <summary>自動装備の武器評価に足す点 (武器 id → 加点)。 null なら 0。</summary>
        public static Func<string, float> WeaponEvBonus;

        /// <summary>[測定] 武器の段の上限 (0 = 上限なし・2026-11-11)。 強化 (休憩) と自動装備がこの段を超えない。
        /// 段 4 の本当の価値 (段 3 のままヴェスカに着いたら) を測る口 (AutoRunner.weaponTierCap)。</summary>
        public static int WeaponTierCap;

        /// <summary>[測定] ヴェスカ連戦 (boss_layer7*) の間、 プレイヤーの出目を全部この値にする (0 = 触らない・2026-11-11)。
        /// 「出目が 1 しか出なかったら」の重さを測る口 (AutoRunner.vescaDiceForce)。 振り直した出目にも掛ける。</summary>
        public static int VescaDiceForce;

        /// <summary>[測定] 物資の素の上限を差し替える (0 = 差し替えない = <see cref="ProvisionRules.Max"/>)。 BOT が上限を振って測る口 (2026-11-09)。</summary>
        public static int ProvisionMaxOverride;

        /// <summary>[測定 2026-11-12・#35] 追跡者に勝った時のアイテムと物資を出さない (「捕まると得」かを確かめる腕)。</summary>
        public static bool PursuerNoReward;
        /// <summary>[測定 2026-11-12・#35] 追跡者の戦闘の攻撃倍率を差し替える (0 以下 = 差し替えない)。</summary>
        public static float PursuerAtkMulOverride;
        /// <summary>[測定 2026-11-12・#35] 追跡者の型ごとの HP 倍率に足す値 (0 = 触らない)。</summary>
        public static float PursuerHpAdd;
        /// <summary>[測定 2026-11-12・#35] 追跡者に勝った時の物資を差し替える (負 = 差し替えない)。</summary>
        public static int PursuerSupplyOverride = -1;

        /// <summary>[測定 2026-11-12] true = 旧い作り (追跡者は追跡の状態なら縄張りの外まで層のどこまでも追う)。
        /// 既定 false = 縄張りの外へ出ない (縄張りを守る番人・GAME.md §5-9)。 層を作る時に読む (MapManager)。
        /// AutoRunner.pursuerLeavesTerritory が毎ランの始めに入れ、 ラン終了で false へ戻す。</summary>
        public static bool PursuerLeavesTerritory;
        /// <summary>縄張りの宝の中身 (2026-11-12)。 既定 <see cref="TerritoryTreasureKind.AxisRelic"/> (2026-11-20・旧既定 Forge)。 None = 宝を置かない (旧い作り)。
        /// 層を作る時 (置くか) と取った時 (中身) に読む。 AutoRunner.territoryTreasure が毎ランの始めに入れ、 ラン終了で既定へ戻す。</summary>
        public static TerritoryTreasureKind TerritoryTreasure = TerritoryTreasureKind.AxisRelic;
        /// <summary>[測定 2026-11-13] true (既定) = どの層でも縄張りを踏まずに終点へ行ける道があるように、 縄張りの側を削る
        /// (<see cref="MapSystem.FreeMove.TerritoryBypass"/>・GAME.md §5-9)。 false = 削らない (2026-11-13 より前の作り)。
        /// 縄張りを出ない追跡者の時だけ効く (旧い作り <see cref="PursuerLeavesTerritory"/> では削らない)。 層を作る時に読む (MapManager)。
        /// AutoRunner.territoryKeepBypass が毎ランの始めに入れ、 ラン終了で true へ戻す。</summary>
        public static bool TerritoryKeepBypass = true;
        /// <summary>[測定 2026-11-13] 灰燼の王 (深さ 6 = 画面の第 4 層のボス) を倒したことがある記録として扱うか (<see cref="AshBaseEvent.AshKingBeatenEver"/>・GAME.md §4-2)。
        /// null (既定・本番) = ランの外の記録 (<c>MetaProgressState.ashKingBeaten</c>) を読む。 true = 倒したことがある (〈灰に埋もれた基地・再訪〉で手記を開ける = 深さ 7 へ進める)
        /// / false = はじめて (基地は〈徒労〉の 1 択・第 4 層のクリアで終わる)。 BOT は毎回空の記録で走るので、 AutoRunner.ashKingBeatenEver (既定 True) が毎ランの始めに入れ、
        /// ラン終了で null へ戻す。</summary>
        public static bool? AshKingBeatenEver;
        /// <summary>〈徒労〉の形 (<see cref="EventSystem.TimedEffects.ToilMode"/>・GAME.md §17)。 既定 UntilKing (2026-11-14・作者の決定) = 勝っても減らず、 灰燼の王を倒すまで
        /// 通常の戦闘は何も得られない。 測定で比べる口: Stacks = 旧い形 (3 つ持ち・勝つたび 1 つ減る) / LayerLong = 深さ 6 にいる間ずっと・通常の戦闘は品を落とさない
        /// (ゴールド・強化素材・物資は出る)・宝箱は <see cref="ToilChestEmptyPct"/> % で空・層を出たら消える。
        /// AutoRunner.toilMode が毎ランの始めに入れ、 ラン終了で UntilKing へ戻す。</summary>
        public static EventSystem.TimedEffects.ToilMode ToilMode = EventSystem.TimedEffects.ToilMode.UntilKing;
        /// <summary>[測定 2026-11-14] 〈徒労〉の別の形 (LayerLong) で宝箱が空になる確率 (%)。 既定 50。 Stacks・UntilKing では読まない。
        /// AutoRunner.toilChestEmptyPct が毎ランの始めに入れ、 ラン終了で既定へ戻す。</summary>
        public static int ToilChestEmptyPct = EventSystem.TimedEffects.BattleBoonRule.DefaultChestEmptyPct;
        /// <summary>[測定 2026-11-14] 〈徒労〉の戦闘のデバフ (%): 〈徒労〉を持っている間、 すべての戦闘でプレイヤーが敵に与えるダメージ −N% (主攻撃・毒・出血・爆発・固定ダメなど・
        /// 枠は大罪:怠惰と同じ <see cref="MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut"/>・重なったら厳しい方)。 既定 50 (2026-11-14・作者の決定・<see cref="EventSystem.TimedEffects.BattleBoonRule.DefaultToilDamageDownPct"/>)。 0 = デバフなし (測定の口で 0 を入れた時)。
        /// 形 (<see cref="ToilMode"/>) を問わず、 〈徒労〉を持っている間だけ効く。 AutoRunner.toilDamageDownPct が毎ランの始めに入れ、 ラン終了で既定へ戻す。</summary>
        public static int ToilDamageDownPct = EventSystem.TimedEffects.BattleBoonRule.DefaultToilDamageDownPct;
        /// <summary>[測定 2026-11-13] true (既定) = 天候は「嵐」(<see cref="MapSystem.FreeMove.Storm"/>・GAME.md §5-12): 静かな時間のあとに輪が縮み、
        /// 輪の外 (嵐の中) の点へ動くと HP を払う・嵐の中で始まった戦闘の敵は〈嵐〉・始点は最外周から選び直し・ボスの点は種別を隠す。
        /// false = 旧い作り (左から右へ進む前線・崩れる地平と沈み続ける湖面あり・始点は左端・ボスは最初から見える)。 main と 1 ランも変わらない。
        /// 層を作る時に読む (MapGenerator)。 AutoRunner.stormEnabled が毎ランの始めに入れ、 ラン終了で true へ戻す。</summary>
        public static bool StormEnabled = true;
        /// <summary>[測定 2026-11-13 二版] 嵐の時計の種類 (<see cref="MapSystem.FreeMove.StormClock"/>)。 既定 = Instability (不安定化ポイントの累計で進む・
        /// 取るほど不安定になる・GAME.md §5-12)。 Turns = 手番で進む嵐 (ブランチ storm-boss の作り・1 ランも変わらない)。 <see cref="StormEnabled"/> = False の時は読まない。
        /// 層を作る時と中断セーブから戻す時に読む (MapManager)。 AutoRunner.stormClock が毎ランの始めに入れ、 ラン終了で Instability へ戻す。</summary>
        public static MapSystem.FreeMove.StormClock StormClock = MapSystem.FreeMove.StormClock.Instability;

        /// <summary>[測定 2026-11-12・#20/#41] 敵がプレイヤーの防御を削る固定値 (EnemyData.armorPen) を差し替える。
        /// 引数 (敵の id, データの値) → 使う値。 null = 差し替えない (本番)。 AutoRunner.enemyArmorPenSpec が毎ランの始めに入れる。</summary>
        public static Func<string, int, int> EnemyArmorPenOverride;

        /// <summary>[測定 2026-11-12・#102] 端子の調整を腕から元の値へ戻す口 (0 = 差し替えない = 今の値)。
        /// 〈包帯〉の倍率 (<see cref="CombatSystem.TerminalCards.HealMul"/>) / 〈防御陣〉の溜める量 (<see cref="CombatSystem.TerminalCards.ArresterNeed"/>)。
        /// AutoRunner.terminalHealMul / terminalArresterNeed が毎ランの始めに入れ、 ラン終了で 0 へ戻す。 画面の説明文は今の値のまま (測定の口なので)。</summary>
        public static int TerminalHealMulOverride, TerminalArresterNeedOverride;
        /// <summary>[測定 2026-11-14] true = 〈応急箱〉を使うとランの山札から抜ける (2026-11-12〜11-14 の旧い決まり)。 既定 false = 今の決まり
        /// (使い捨ての端子と同じく、 その戦闘中だけ戻らない)。 既定を入れ替えた時、 旧い口 TerminalFirstAidBattleOnly (true = 戦闘中だけ) は既定と同じ意味になったので、
        /// この口へ置き換えた。 AutoRunner.terminalFirstAidLeavesRunDeck が毎ランの始めに入れ、 ラン終了で false へ戻す。</summary>
        public static bool TerminalFirstAidLeavesRunDeck;
        /// <summary>[測定 2026-11-13・#117] true = 端子の撃破のボーナス (〈魂狩り〉〈処刑の刃〉〈賞金狩り〉〈剥ぎ取り〉) を旧い条件で配る
        /// (攻撃の端子に出目を挿したターンの、 主攻撃までの撃破だけ・ターン終了時の撃破には配らない)。 既定 false = 説明文どおり、 撃破の経路を問わない。
        /// AutoRunner.terminalKillNeedsAttack が毎ランの始めに入れ、 ラン終了で false へ戻す。</summary>
        public static bool TerminalKillBonusNeedsAttack;
        /// <summary>[測定 2026-11-13] 手札の規則 (<see cref="CombatSystem.HandCarryMode"/>・GAME.md §6-4)。 既定 Pick = 残す印を付けた端子だけ残る。
        /// Off = 旧い規則 (全部捨てる・印の仕組みも無い・〈有効活用〉は旧い〈保持器〉の動き) / All = 挿さなかった端子は全部残る (測定用)。
        /// AutoRunner.handCarry が毎ランの始めに入れ、 ラン終了で Pick へ戻す。</summary>
        public static CombatSystem.HandCarryMode HandCarry = CombatSystem.HandCarryMode.Pick;
        /// <summary>[測定 2026-11-13] true = ボスのダウン (HP の目盛り・<see cref="CombatSystem.BossDown"/>) を入れない旧い作り。 既定 false = ダウンあり。
        /// AutoRunner.bossDown が毎ランの始めに入れ、 ラン終了で false へ戻す。</summary>
        public static bool BossDownDisabled;
        /// <summary>[測定 2026-11-14] ダウンが敵の周期 (大技・構え・予兆) を取り消す条件 (<see cref="CombatSystem.BossDown.CancelsCycle"/>)。
        /// 既定 Instant (2026-11-26・作者の決定・§23-36) = 通常攻撃で割った瞬間に効く (山場のターンに割れば山場をキャンセルして次は大ダウン・小技のターンはよろめき・チャージは無効)。
        /// Timed = ダウンの種類を来たターンで決める (チャージで割れば大ダウン・チャージ前は無効・他はよろめき・<see cref="CombatSystem.BossDown.Classify"/>)。
        /// ChargeOrHeavy = チャージのターンか山場のターンに重なった時だけ取り消す (2026-11-14〜11-26)。 Always = どのダウンでも周期を頭に戻す (旧い規則)。
        /// AutoRunner.downCancelRule が毎ランの始めに入れ、 ラン終了で既定へ戻す。</summary>
        public static CombatSystem.DownCancelRule DownCancel = CombatSystem.DownCancelRule.Instant;
        /// <summary>[測定 2026-11-14] 目盛りの割れ方 (<see cref="CombatSystem.DownBreakRule"/>)。 既定 MainAttackOnly = 通常攻撃 (主攻撃) が当たった時だけ割れる (作者の決定)・
        /// 通常攻撃以外で下回った目盛りはひびが入り、 猶予 (<see cref="DownCrackGrace"/>) の後にひとりでに割れる。 AnyDamage = 旧い判定 (ターンの終わりの HP で割る)。
        /// AutoRunner.downBreakRule が毎ランの始めに入れ、 ラン終了で既定へ戻す。</summary>
        public static CombatSystem.DownBreakRule DownBreak = CombatSystem.DownBreakRule.MainAttackOnly;
        /// <summary>[測定 2026-11-14] ひびの猶予 (ターン数・既定 <see cref="CombatSystem.BossDown.CrackGraceTurns"/> = 1)。 0 = ひびが入ったターンの終わりにすぐ割れる・負 = ひびでは割れない。
        /// AutoRunner.downCrackGrace が毎ランの始めに入れ、 ラン終了で既定へ戻す。</summary>
        public static int DownCrackGrace = CombatSystem.BossDown.CrackGraceTurns;
        /// <summary>[測定 2026-11-14] true (既定) = ひびで割れた目盛りのダウンは弱い (受けるダメージ ×1.5 なし)。 false = よろめきも ×1.5。
        /// AutoRunner.downCrackWeak が毎ランの始めに入れ、 ラン終了で true へ戻す。</summary>
        public static bool DownCrackWeak = true;
        /// <summary>[測定 2026-11-14] true (既定) = 大技のチャージのターン (大技の 1 ターン前) は敵が攻撃しない (<see cref="CombatSystem.Escalation.IsChargeNoAttack"/>・作者の決定)。
        /// false = 旧い作り (チャージのターンも小技の倍率で攻撃する)。 AutoRunner.heavyChargeNoAttack が毎ランの始めに入れ、 ラン終了で true へ戻す。</summary>
        public static bool HeavyChargeNoAttack = true;
        /// <summary>[測定 2026-11-14] true = 灰燼の王を旧い形に戻す: 大技〈業火〉を持たせない (チャージなし)・〈業火の予兆〉の予兆ターンに攻撃 +JudgmentDice・烈炎は業火で返らない。
        /// 既定 false = 新しい形 (〈業火〉= 攻撃 ×heavyMul + 烈炎 × BlazeBurstPerStack の軽減無視・撃ったら烈炎 0)。 烈炎の毎ターンの削りは <see cref="BlazeTickEachTurn"/>。
        /// AutoRunner.ashKingHeavy が毎ランの始めに入れ (!ashKingHeavy)、 ラン終了で false へ戻す。</summary>
        public static bool AshKingHeavyDisabled;
        /// <summary>[測定 2026-11-14] true = 〈烈炎〉のターン開始時の削り (烈炎の数だけ軽減無視) を残す (旧い形)。 既定 false = 削らない (積もった烈炎は〈業火〉でまとめて返る)。
        /// AutoRunner.blazeTickEachTurn が毎ランの始めに入れ、 ラン終了で false へ戻す。</summary>
        public static bool BlazeTickEachTurn;
        /// <summary>[測定 2026-11-14] 灰燼の王の〈烈炎〉が積もる条件 (<see cref="CombatSystem.HeavyCycle.BlazeGain"/>)。 既定 Shield = そのターンに敵の主攻撃を
        /// シールドで肩代わりした量 N (<see cref="CombatSystem.BossParam.BlazePerShield"/>) ごとに +1 (作者の決定)。 Guard2 = 旧い条件 (出目 2 個以上を防御の端子に挿したターン +1)。
        /// AutoRunner.blazeStackRule が毎ランの始めに入れ、 ラン終了で Shield へ戻す。 BOT の値付けも同じ口を読む。</summary>
        public static CombatSystem.BlazeStackRule BlazeStack = CombatSystem.BlazeStackRule.Shield;
        /// <summary>[測定 2026-11-13] true = 深さ 3 のボス 3 体に大技の周期を足さない旧い作り。 既定 false = 足す
        /// (<see cref="CombatSystem.BossParams.Depth3Heavy"/>)。 AutoRunner.depth3Heavy が毎ランの始めに入れ、 ラン終了で false へ戻す。</summary>
        public static bool Depth3HeavyDisabled;
        /// <summary>[測定 2026-11-13] true = ランの最初から博士の「止まらない時計」を秘宝として持たせる (<see cref="VescaClock.Take"/>・開幕の秘宝の後・七層のヴェスカの各段に
        /// ダウンの目盛りが 1 つ増える)。 既定 false = 預からない (〈さびれた観測所・再訪・写し〉で選んだ時だけ)。 乱数は引かない。
        /// AutoRunner.vescaClockHeld が毎ランの始めに入れ、 ラン終了で false へ戻す。 GameManager.StartNewRun が読む。</summary>
        public static bool VescaClockHeldAtStart;

        /// <summary>敵の固定削り (データの値・<see cref="EnemyArmorPenOverride"/> があればその値・下限 0)。</summary>
        public static int EnemyArmorPen(string enemyId, int dataValue)
        {
            int b = Math.Max(0, dataValue);
            return EnemyArmorPenOverride != null ? Math.Max(0, EnemyArmorPenOverride(enemyId, b)) : b;
        }

        /// <summary>物資の素の上限 (差し替えがあればそれ)。</summary>
        public static int ProvisionBaseMax => ProvisionMaxOverride > 0 ? ProvisionMaxOverride : ProvisionRules.Max;

        // ===== 計測 (結果を変えない) =====

        /// <summary>ボス戦に入る時点の戦力値 (層別集計 <see cref="RunStats.BossEntryPower"/> に足す)。 null なら 0。</summary>
        public static Func<RunState, int> MeasureRunPower;

        /// <summary>会心率を決めた直後 (逓減前の加算合計, 実効率)。</summary>
        public static Action<float, float> OnCritRateResolved;

        // ===== 助言 (デバッグ表示・人が遊ぶ時) =====

        /// <summary><see cref="AdviseChoice"/> の戻り値: 助言なし。</summary>
        public const int NoAdvice = int.MinValue;
        /// <summary><see cref="AdviseChoice"/> の場面: 秘宝の提示 (戻り値 -1 = 見送る)・挑戦カード・交換マスで差し出す秘宝。</summary>
        public const string AdviceOffer = "offer", AdviceChallenge = "challenge", AdviceTrade = "trade";
        /// <summary>端子の報酬 (候補 = 端子の id・-1 = 受け取らない)・イベントの選択肢 (候補 = 選択肢の文・今のイベントを読む)。</summary>
        public const string AdviceTerminal = "terminal", AdviceEvent = "event";
        /// <summary>候補を渡さない場面 (今の状態を読む)。 休憩: 0 休む・1 多めに休む・2 武器を鍛える・100+k 山札の k 枚目を強化・200+k 山札の k 枚目を抜く。
        /// 門: 血と転送は 1 = 捧げる / 0 = 拒む・秘宝は所持の添字 / -1 = 拒む。</summary>
        /// <summary>航行: 0 以上 = 次に踏む点の添字・-1 測量・-2 囮罠・-3 回復薬を使う・1000+n 中継点 n へ跳ぶ。
        /// 店: -2 出る・-1 振り直す・-3 物資の包・-4 囮罠・300+k 山札の k 枚目を抜く・200+k カードの棚 k・100+k 所持の k を売る・ほかは棚 k を買う。</summary>
        public const string AdviceNav = "nav", AdviceShop = "shop";
        public const string AdviceRest = "rest", AdviceGateBlood = "gate1", AdviceGateRelic = "gate2", AdviceGateTransfer = "gate3";
        /// <summary>人が選ぶ画面に「BOT ならどれを選ぶか」を出す口 (場面, 候補) → 添字。 画面は強調するだけで、 選ぶのは人。
        /// BOT の側 (<c>AutoTest.UltraAdvisor</c>) が起動時に差し込む。 BOT がランを動かす口ではないので <see cref="Clear"/> では外さない。</summary>
        public static Func<string, IReadOnlyList<string>, int> AdviseChoice;
        /// <summary>助言の表示の入・切 (デバッグ・既定は切)。</summary>
        public static bool AdviceOn;

        /// <summary>全部の口を外す (BOT の口だけ)。</summary>
        public static void Clear()
        {
            BotDriving = false;
            ChooseStartingPassive = null;
            ChooseOfferedPassive = null;
            ChooseTradeAway = null;
            ChooseOfferedDie = null;
            ChooseChallengeCard = null;
            ChooseTerminalReward = null;
            ChooseTerminalRemoval = null;
            ForcedChallengeCards = null;
            WeaponEvBonus = null;
            WeaponTierCap = 0;
            VescaDiceForce = 0;
            ProvisionMaxOverride = 0;
            PursuerNoReward = false;
            PursuerAtkMulOverride = 0f;
            PursuerHpAdd = 0f;
            PursuerSupplyOverride = -1;
            PursuerLeavesTerritory = false;
            TerritoryTreasure = TerritoryTreasureKind.AxisRelic;
            TerritoryKeepBypass = true;
            ToilMode = EventSystem.TimedEffects.ToilMode.UntilKing;
            ToilChestEmptyPct = EventSystem.TimedEffects.BattleBoonRule.DefaultChestEmptyPct;
            ToilDamageDownPct = EventSystem.TimedEffects.BattleBoonRule.DefaultToilDamageDownPct;
            StormEnabled = true;
            StormClock = MapSystem.FreeMove.StormClock.Instability;
            MeasureRunPower = null;
            OnCritRateResolved = null;
            EnemyArmorPenOverride = null;
            TerminalHealMulOverride = 0;
            TerminalArresterNeedOverride = 0;
            TerminalFirstAidLeavesRunDeck = false;
            TerminalKillBonusNeedsAttack = false;
            HandCarry = CombatSystem.HandCarryMode.Pick;
            BossDownDisabled = false;
            DownCancel = CombatSystem.DownCancelRule.Instant;
            DownBreak = CombatSystem.DownBreakRule.MainAttackOnly;
            DownCrackGrace = CombatSystem.BossDown.CrackGraceTurns;
            DownCrackWeak = true;
            HeavyChargeNoAttack = true;
            AshKingHeavyDisabled = false;
            BlazeTickEachTurn = false;
            BlazeStack = CombatSystem.BlazeStackRule.Shield;
            Depth3HeavyDisabled = false;
            VescaClockHeldAtStart = false;
            AshKingBeatenEver = null;
            LethalParryEnabled = true;
        }
    }
}
