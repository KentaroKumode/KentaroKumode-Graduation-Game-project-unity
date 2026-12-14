// 基本でない札を持つ戦闘の 1 ターンの端子の段 (第 3 波・sim_termx)。 ターンそのものは SimKernel.Turn (term = true) の 1 つにまとめた。
// 本物の順 (CombatManager.ExecuteTurnMutualSteps・Turn.cs:743-856): 配線 (Resolve) → ApplyTerminalOutcome (Terminals.cs:210-269) → RaiseTerminalEvents (聞く品なし = 見張り) →
//   FinalBlockSum → 充電 → 役 (AxRole・+ 端子の被ダメ −%・Turn.cs:813) → 配線の欄 → OnWired。 撃の輪・敵の攻撃・収支は SimKernel.Turn の共通の所 (〈激昂〉〈共鳴〉の別枠・〈鉤爪〉・
//   行動不能・〈後の先〉の防いだ量だけ term で足す) → SettleParry → FinishTerminalTurn (撃破のボーナス・山札) → OnTurnEnd → ターン終わりの撃破 (SettleTerminalKillBonus)。
using System.Runtime.CompilerServices;
using ILGPU;
using CombatSystem;

namespace GpuSim
{
    public partial struct St
    {
        public int killPendMax, killPendRefund, killPendWhet;   // 撃破のボーナスの控え (_termKillPending・ターンの終わりの撃破で配る)
        public int termWhet;                   // 第 4 波: run.terminalWhetBonus (〈処刑の刃〉の撃破の攻撃 +N・ヴェスカは段を倒しても戦闘が続くので戦闘の中で効く)
        public uint tc0, tc1, tc2, tc3, tc4, tc5, tc6, tc7;   // [診断] 発動した札 (TerminalCards.All の添字のビット 256・秘宝の番号の網羅 fired とは別)
        public TW tw;                          // このターンの端子の結果のうち、 撃の輪・敵の攻撃・FinishTerminalTurn が読む分 (AxTerm.Wire が書く・基本の道は使わない)
    }

    /// <summary>端子の結果 (TO) のうち配線の後に読む分の写し (SimKernel.Turn に大きな TO を置かない = 基本のカーネルのスタックと 0 埋めを増やさない)。</summary>
    public partial struct TW   // [rest-d] 5・6 撃目は Axes/AxRestD.cs
    {
        public int atkDice, blkDice, chgDice, nHit, nRbA, nReb, oc, atkAdd, hv0, hv1, hv2, hv3, hm0, hm1, hm2, hm3, hb0, hb1, hb2, hb3;
        public int parry, parryStore, parryMulPct, claw, mantle, copy, burn, killMax, killRefund, killAny, killWhet;
        public int fnb, dnow;   // このターンの結果の firedNonBasic (〈仕込みの切替器〉の Active) と disposedNow (〈解体屋の袋〉)
        public int crush, crushUp;   // attackHitIds の並びで〈崩し斬り〉の撃のビット・その強化 (Turn.cs:1201・まとめ 3)
        public uint fired, reload;
    }

    public static partial class AxTerm
    {
        public const int CardWords = 8;
        /// <summary>[診断] 札 g が発動した (網羅を数えるだけ)。</summary>
        public static void MarkCard(ref St s, int g)
        {
            uint b = 1u << (g & 31);
            switch (g >> 5) { case 0: s.tc0 |= b; break; case 1: s.tc1 |= b; break; case 2: s.tc2 |= b; break; case 3: s.tc3 |= b; break; case 4: s.tc4 |= b; break; case 5: s.tc5 |= b; break; case 6: s.tc6 |= b; break; default: s.tc7 |= b; break; }
        }
        public static uint CardWord(ref St s, int w) => w == 0 ? s.tc0 : w == 1 ? s.tc1 : w == 2 ? s.tc2 : w == 3 ? s.tc3 : w == 4 ? s.tc4 : w == 5 ? s.tc5 : w == 6 ? s.tc6 : s.tc7;

        /// <summary>配線から OnWired まで (SimKernel.Turn の 5. の段・term)。 atk = 予告の敵の攻撃 (〈大結界〉・〈制圧の煙幕弾〉で書き換える)。 o = 端子の結果 (撃の輪と敵の攻撃が読む)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] public static void Wire(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int lane, ArrayView<int> dbg, long dbgBase,
                                                                            int nd, int d0, int d1, int d2, ref int atk, ref int atkPreDef, bool ignoresGuard, int atkPenalty, bool berserkMul,
                                                                            out int blockSum, out int itemBlockAtWiring, out int guardPct)
        {
            int tb = T[TI.TermBase], fnd0 = s.ts.foundry;
            Pk board = Board(ref s); int m = PN(board);
            var env = Env(ref s, T, atk);
            AxCrit.DiagBot(ref s, T);
            int blkCap0 = 0;
            for (int sl = 0; sl < m; sl++)
            {
                if (((s.vStop >> sl) & 1) != 0) continue;
                int gg = Glob(ref s, PG(ref board, sl));
                int gk = CF(T, gg, CF_Kind);
                if (gk == (int)TerminalKind.Block || gk == (int)TerminalKind.Support || CF(T, gg, CF_Eff) == E_Fork) { int gc = CF(T, gg, CF_Cap); blkCap0 += gc > 0 ? gc : 1; }
            }
            RestB.Prepare(ref s, atk + s.sAtk, nd, d0, d1, d2, blkCap0, ignoresGuard, T);
            ulong tb0 = s.tmOn != 0 ? GTimer.Now() : 0;
            if (Tac.Turn(ref s, enemy, T, K, lane, dbg, true, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul) || PN(Board(ref s)) != m) { board = Board(ref s); m = PN(board); }
            var envB = env; if (RestB.ConsOn(T)) envB = Env(ref s, T, atk);
            int pick = Choose(T, enemy, s.turn, ref board, m, nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard, atkPenalty, berserkMul, ref envB, lane, dbg, dbgBase, T[TI.DbgStride], ref s, out _);
            if (s.tmOn != 0 && lane == 0) s.tBot += GTimer.Now() - tb0;
            WireApplyPick(ref s, T, lane, nd, d0, d1, d2, ref atk, ref atkPreDef, ignoresGuard, atkPenalty, berserkMul, ref board, m, tb, ref env, ref envB, pick, out blockSum, out itemBlockAtWiring, out guardPct);
        }

        [MethodImpl(MethodImplOptions.NoInlining)] public static void WireW(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int lane, ArrayView<int> dbg, long dbgBase,
                                                                            int nd, int d0, int d1, int d2, ref int atk, ref int atkPreDef, bool ignoresGuard, int atkPenalty, bool berserkMul,
                                                                            int runSlot, WireCtx wc,
                                                                            out int blockSum, out int itemBlockAtWiring, out int guardPct)
        {
            int tb = T[TI.TermBase], fnd0 = s.ts.foundry;
            Pk board = Board(ref s); int m = PN(board);
            var env = Env(ref s, T, atk);
            AxCrit.DiagBot(ref s, T);
            int blkCap0 = 0;
            for (int sl = 0; sl < m; sl++)
            {
                if (((s.vStop >> sl) & 1) != 0) continue;
                int gg = Glob(ref s, PG(ref board, sl));
                int gk = CF(T, gg, CF_Kind);
                if (gk == (int)TerminalKind.Block || gk == (int)TerminalKind.Support || CF(T, gg, CF_Eff) == E_Fork) { int gc = CF(T, gg, CF_Cap); blkCap0 += gc > 0 ? gc : 1; }
            }
            RestB.Prepare(ref s, atk + s.sAtk, nd, d0, d1, d2, blkCap0, ignoresGuard, T);
            ulong tb0 = s.tmOn != 0 ? GTimer.Now() : 0;
            bool useWire = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0);
            bool tacChanged = (useWire && (wc.scope & 8) != 0)
                ? Tac.TurnW(ref s, enemy, T, K, lane, dbg, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul, runSlot, wc)
                : Tac.Turn(ref s, enemy, T, K, lane, dbg, true, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul);
            if (tacChanged || PN(Board(ref s)) != m) { board = Board(ref s); m = PN(board); }
            var envB = env; if (RestB.ConsOn(T)) envB = Env(ref s, T, atk);
            int kCap = UltraWireGpu.ActiveMaxCands(wc.scope);
            bool divOn = (wc.scope & 4) != 0;
            var bPrep = SuperWire.Prep(T, enemy, s.turn, nd, d0, d1, d2, atk, s.enemyDef, atkPenalty, berserkMul, ref s, true);
            PrepBoard(T, ref s, ref board, m, nd, out ulong caps, out bool hasTgt, out int gearPip, out bool smBase);
            int pick = useWire
                ? ChoosePreppedW(T, ref bPrep, ref board, m, caps, hasTgt, gearPip, smBase, nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard, atkPenalty, ref envB, lane, dbg, dbgBase, T[TI.DbgStride], ref s, kCap, divOn, wc.SF, wc.SI, out _)
                : ChoosePrepped(T, ref bPrep, ref board, m, caps, hasTgt, gearPip, smBase, nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard, atkPenalty, ref envB, lane, dbg, dbgBase, T[TI.DbgStride], ref s, out _);
            if (useWire)
                pick = UltraWireGpu.DecideTop6(T, enemy, s.turn, ref bPrep, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard, atkPenalty, ref envB, lane, ref s, runSlot, wc, pick);
            if (s.tmOn != 0 && lane == 0) s.tBot += GTimer.Now() - tb0;
            WireApplyPick(ref s, T, lane, nd, d0, d1, d2, ref atk, ref atkPreDef, ignoresGuard, atkPenalty, berserkMul, ref board, m, tb, ref env, ref envB, pick, out blockSum, out itemBlockAtWiring, out guardPct);
        }

        [MethodImpl(MethodImplOptions.NoInlining)] static void WireApplyPick(ref St s, ArrayView<int> T, int lane, int nd, int d0, int d1, int d2, ref int atk, ref int atkPreDef, bool ignoresGuard, int atkPenalty, bool berserkMul,
                                                                             ref Pk board, int m, int tb, ref TEnv env, ref TEnv envB, int pick,
                                                                             out int blockSum, out int itemBlockAtWiring, out int guardPct)
        {
            TO o;
            s.lastCand = pick;
            SlotsOf(T, ref s, board, m, nd, pick, out int w0, out int w1, out int w2);
            ClockPlug(T, ref s, board, m, nd, d0, d1, d2, ref w0, ref w1, ref w2);   // [rest-c] 時計の賽: 余った一番小さい目を〈時計〉へ (AddClockDiePlug・選んだ候補の後)
            // BOT の写しの解決 (場の順・対象つき) → 撃の順 (BotPlugRank・Terminals.cs:1353) → 本体の Resolve (5a で撃の順に並べてから 5c〜5g・TerminalCards.cs:1072)
            ResolveBot(T, ref s, ref board, m, nd, d0, d1, d2, w0, w1, w2, ref envB, -1, out TS af, out o, out ulong tgt);   // [rest-b] 対象と撃の順は BOT の env (方策の中)
            int nAtk = o.nHit - o.nRbA;   // 攻撃の端子の撃 (再起動の撃は後ろ・BotPlugRank は数えない)
            bool reEnv = RestB.ConsOn(T), sorted = false;   // [rest-b] 消耗品の組は本体の Resolve を本体の env (方策の前) で解き直す
            int k0 = o.hv0;
            int k1 = (nAtk > 1 && o.hs1 == o.hs0) ? k0 : o.hv1;
            int k2 = (nAtk > 2 && o.hs2 == o.hs1) ? k1 : (nAtk > 2 && o.hs2 == o.hs0) ? k0 : o.hv2;
            if (o.nHit >= 2)
            {
                int u0 = 0, u1 = -1, u2 = -1, nu = 1;
                if (nAtk > 1 && o.hs1 != o.hs0) { u1 = 1; nu++; }
                if (nAtk > 2 && o.hs2 != o.hs0 && o.hs2 != o.hs1) { if (nu == 1) u1 = 2; else u2 = 2; nu++; }
                int q0 = u0, q1 = u1, q2 = u2;
                if (nu > 1 && HV(ref o, q1) > HV(ref o, q0)) { int tmp = q0; q0 = q1; q1 = tmp; }
                if (nu > 2)
                {
                    int kA = HV(ref o, q0), kB = HV(ref o, q1), kC = HV(ref o, q2);
                    if (kC > kA) { int tmp = q2; q2 = q1; q1 = q0; q0 = tmp; }
                    else if (kC > kB) { int tmp = q2; q2 = q1; q1 = tmp; }
                }
                int rank = 0;
                for (int i = 0; i < nd; i++)
                {
                    int sl = SD(ref o, i), r = 15;
                    for (int q = 0; q < nu; q++) { int hq = q == 0 ? q0 : q == 1 ? q1 : q2; if (sl >= 0 && sl == HS(ref o, hq)) r = q; }
                    rank |= r << (4 * i);
                }
                s.lastRank = rank;
                sorted = nu >= 2;
            }
            if (sorted || reEnv) { af = s.ts; Resolve(T, ref s, ref af, ref board, m, nd, d0, d1, d2, w0, w1, w2, ref env, tgt, sorted, k0, k1, k2, -1, out o); }   // [rest-b]
            s.ts = af;
            if (o.dieHit != 0) s.dieN++;   // [rest-c] [診断] 6b が効いたターン
            AxDie.Rewind(ref s, T, o.attackDice);   // [rest-c] ApplyRewind (Turn.cs:768・本体の Resolve の直後)
            AxDie.LinkMark(ref s, T, board, m, PN(s.perm), o.fired, true);   // [rest-c] 繋ぎの賽: 発動した手札の 1 枚を次のターンへ残す (AddLinkDieKeep → KeepFromMarks)
            if (o.nHit > 9 || PN(s.draw) > Pk.Cap || PN(s.discard) > Pk.Cap || PN(s.hand) > Pk.Cap || PN(s.perm) > Pk.Cap || PN(s.exiled) > Pk.Cap) s.fxOver = 1;   // [rest-d] 束は Pk.Cap 枚まで・撃は 9 つまで (二刀流/二連射 2 撃 × 最大 3 再起動 + 他攻撃 1 = 最大 9 撃)
            if (T[T[TI.ItemBase] + TI.I_Diag] != 0)
            {
                for (int sl = 0; sl < m; sl++)
                {
                    int gc = Glob(ref s, PG(ref board, sl));
                    if (Fired(ref o, sl) || (o.gearUsed != 0 && CF(T, gc, CF_Eff) == E_Gear)) MarkCard(ref s, gc);   // 〈歯車の軸〉は挿せない札なので「効いた」で数える
                }   // [診断] 発動した札 (TerminalCards.All の添字)
                DiagItems(ref s, T, ref o, board, nd, d0, d1, d2, env.eAtk);
                if (s.dkf != 0) { TS tsd = s.ts; TO od = o; AxDeck.Items6c(T, ref s, ref tsd, board, m, nd, ref od, true); AxDeck.MarkFired(T, ref s, board, m, ref o); }   // [診断] 山札の品の網羅 (6c の条件を s.ts の最後の値で見る)
            }
            // 〈有効活用〉: 次のターンに捨て札から戻す 1 枚 (RecallPick(RecallBest))
            s.recallNext = o.recall != 0 && PN(s.discard) > 0 ? PG(s.discard, RecallBest(T, ref s, s.discard)) : -1;
            // [diag-charge-audit] Track basic '充電' card hand/plug rate & Charge spend breakdown (zero side effect)
            if (DiagGpu.Lane0(ref s))
            {
                bool hasB = false, plugB = false, hasK = false, plugK = false;
                for (int sl = 0; sl < m; sl++)
                {
                    int gc = Glob(ref s, PG(ref board, sl));
                    int ef = CF(T, gc, CF_Eff);
                    int kd = CF(T, gc, CF_Kind);
                    bool fi = Fired(ref o, sl);
                    if (ef == E_Charge) { hasB = true; if (fi) plugB = true; }
                    if (ef == E_Leak || ef == E_BigDischarge) { hasK = true; if (fi) plugK = true; }
                }
                if (hasB) s.dgChgBasicHand++;
                if (plugB) s.dgChgBasicPlug++;
                if (hasK) s.dgChgKindHand++;
                if (plugK) s.dgChgKindPlug++;
            }
            // ── ApplyTerminalOutcome (CombatManager.Terminals.cs:210-269) ──
            s.termMul = o.damageMul;
            AxCharge.Apply(ref s, T, o.nReb, 0, 0, 0, 0, 0);                       // 再起動の数え・〈焦げ導線〉(:214-221)
            int dgActualSpend = 0;
            for (int k = 0; k < o.nPays && k < 8; k++) { int p = PayAt(ref o, k); int payNow = p < s.charge ? p : s.charge; dgActualSpend += payNow; AxCharge.Consume(ref s, payNow, T); }   // 支払い 1 回ずつ (:223)
            if (DiagGpu.Lane0(ref s) && dgActualSpend > 0)
            {
                int genNow = o.dgGenSpend < dgActualSpend ? o.dgGenSpend : dgActualSpend;
                s.dgChgSpendGen += genNow;
                s.dgChgSpendCore += dgActualSpend - genNow;
            }
            if (o.takenFlatCut > 0) s.flatCut += o.takenFlatCut;                    // 〈逆さ避雷針〉(:224)
            if (o.capAdd > 0) s.chgCapBonus += o.capAdd;
            if (o.chargeFill != 0) AxCharge.AddCharge(ref s, AxCharge.Cap(ref s), T);
            int overheal = 0;
            if (o.overheal > 0) { int room = s.pmax - s.php; if (room < 0) room = 0; overheal = o.overheal - room; if (overheal < 0) overheal = 0; }
            if (o.heal > 0) Fx.Heal(ref s, o.heal);                                 // 端子の回復 + 5d〈毒見役の小匙〉
            if (overheal > 0) AxShield.GainTop(ref s, overheal, T);
            if (o.selfDamage > 0) { s.php = s.php - o.selfDamage > 1 ? s.php - o.selfDamage : 1; RestB.CheckOath(ref s); AxShield.CheckBeat(ref s, T); }
            if (o.shieldSpend > 0 && s.shield > 0)                                    // Kw.SpendShield (OnShieldSpend)
            {
                int used = o.shieldSpend < s.shield ? o.shieldSpend : s.shield;
                s.shield -= used;
                Fx.Fire(ref s, Fx.TShieldSpend, used, true, T);
            }
            if (o.shield > 0) AxShield.GainTop(ref s, o.shield, T);                   // 端子のシールド + 5e (1 回で足す・OnShieldGain)
            if (o.poison > 0) AxPoison.Wired(ref s, T, o.poison, 0, false);           // 端子の毒 + 5d (OnPoisonGain)
            AxHeat.Wired(ref s, T, nd, o.attackDice, o.blockTerminals, o.blockDice + o.chargeDice + o.supportDice, o.nHit, o.attackPips, o.heat);   // Kw.AddWiredHeat (:251)
            bool wiredSmoke = ApplyWiredSupportTerm(T, ref s, ref board, nd, ref o);   // ApplyWiredSupport (CombatManager.Terminals.cs:270)
            for (int r = 0; r < o.retreat; r++) s.escDelay += RetreatOneStage(ref s, T);   // AddEscalationDelay(TurnsToRetreatOneStage)
            if (o.escClock > 0) s.escDelay += o.escClock;                             // [rest-c] 時計の賽 (Terminals.cs:253・AddEscalationDelay)
            if (o.stunNext != 0) s.nbStun = 1;
            if (o.ignoreDef != 0) s.pen += DefenseFormula.IgnoreAll;
            if (o.armorPen > 0) s.pen += o.armorPen;
            if (o.forceCrit != 0) s.forceCrit = 1;
            if (o.critAdd > 0f) s.crMul = FX.Add(s.crMul, o.critAdd);                   // ctx.criticalMultiplier += o.critMultAdd (このターンだけ・BeginTurn で戻る)
            if (o.outPct > 0f) AddOutgoing(ref s, o.outPct);
            if (o.bossGaugeAdd > 0) BossFx.AddGauge(ref s, T, s.bEb, o.bossGaugeAdd, false);   // 〈牽制斬り〉: ボスの混乱 +2 (強化 +3・ApplyTerminalOutcome 内、FireCore 外なので inEffect=false)
            if (o.enemyAtkMul < 1f) { atk = FX.RoundEven(FX.Mul((float)atk, o.enemyAtkMul)); if (atk < 0) atk = 0; PairFx.AtkMul(ref s, o.enemyAtkMul); }   // [rest-a] 2 体目にも (Terminals.cs:280)
            if (wiredSmoke) AxRole.ScaleEnemyAtkBySmoke(ref s, BossFx.IsHeavy(ref s, T, TI.EnemyBase + s.eIdx * TI.EnemyStride, s.turn), ref atk, ref atkPreDef);
            { int gp = GaugePips(T, ref s, ref o, ref board, nd); if (gp > 0) BossFx.AddGauge(ref s, T, s.bEb, gp, false); }   // NoteBossGaugeWired (Turn.cs:788・ApplyTerminalOutcome の直後・まとめ 3)
            // RaiseTerminalEvents (Terminals.cs:286-300・NoteBossGaugeWired の後・FinalBlockSum の前): 使い捨て 1 枚ごとに OnTerminalDispose 量 1 (〈焼き入れの挟み〉・ここはまだ解決中 = 預ける)。
            //   OnSupportTerminalUse・OnKeptTerminalUse・OnDeckShuffle を聞く品は移していない = AxTerm.Tables の見張り
            for (int q = 0; q < o.disposedNow; q++) Fx.Fire(ref s, Fx.TTerminalDispose, 1, true, T);
            {
                int shufEv = s.ts.shuffles - s.cx.lastShuf;
                s.cx.lastShuf = s.ts.shuffles;
                if (GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindDeck && shufEv + o.disposedNow > 0)
                    Fx.DamageEnemy(ref s, (shufEv + o.disposedNow) * GameLoop.GateBoons.DeckCycleDmg(GameLoop.GateBoons.RelicTier(s.cx.boon)), T);
            }
            s.wiredBlkAdd = o.blockAdd;
            blockSum = SimKernel.CalcFinalBlockSum(ref s, T, o.blockAdd, atk, ignoresGuard);
            itemBlockAtWiring = s.itemBlock;
            s.supLateBlk = 0;
            AxCharge.AddCharge(ref s, o.chargeAdd, T);                 // ctx.AddCharge(chargeSum) (Turn.cs:801)
            s.blockTurn = blockSum;
            // ── 5b. 役 (ResolveRoles → AxRole・基本の札の道と同じ口。 立つ役は s.rlNow = AxRole.Decide) ──
            AxRole.Resolve(ref s, T);
            guardPct = s.rlGuard;   // damageTakenCutPct (〈守り〉)
            if (o.takenMul < 1f) guardPct = FX.RoundEven(FX.Sub(100f, FX.Mul(FX.Sub(100f, (float)guardPct), o.takenMul)));   // Turn.cs:813
            if (s.rlHeal > 0) Fx.Heal(ref s, s.rlHeal);   // 〈癒し〉(Turn.cs:817)
            if (s.rlShield > 0) AxShield.GainTop(ref s, s.rlShield, T);   // 旧〈外殻〉(互換)
            if (s.rlIgnoreDef != 0) s.pen += DefenseFormula.IgnoreAll;
            else if (s.rlArmorPen > 0) s.pen += s.rlArmorPen;
            if (s.rlBossGauge > 0) BossFx.AddGauge(ref s, T, s.bEb, s.rlBossGauge, false);   // 〈破砕〉(目 7・2026-12-12 B-2)
            // 配線の欄 (Turn.cs:831-855) → OnWired
            int atkMax = 0;
            for (int i = 0; i < nd; i++) { int sl = SD(ref o, i); if (sl >= 0 && CFL(T, ref s, PG(ref board, sl), CF_Kind) == KAttack) { int v = V(i, d0, d1, d2); if (v > atkMax) atkMax = v; } }
            s.kEnemyAtk = atk > s.sAtk ? atk : s.sAtk; s.kPreDef = 0; s.kHpLoss = 0; s.prevHpLoss = 0;   // [rest-a] max(1 体目, 2 体目) (Turn.cs:851)
            s.kAtkDice = o.attackDice; s.kBlockDice = o.blockDice; s.kChargeDice = o.chargeDice; s.kSupDice = o.supportDice; s.kHits = o.nHit; s.kAtkCards = o.atkCards;
            s.kAtkMax = atkMax; s.crBlkTerms = o.blockTerminals;
            s.wOther = OtherDice(T, ref s, ref o, ref board, nd, d0, d1, d2);   // [rest-d] 竜閃〈無我無心〉(武器 × 端子の流れ)

            // 撃の輪・敵の攻撃・FinishTerminalTurn へ渡す分 (St.tw)
            s.tw.atkDice = o.attackDice; s.tw.blkDice = o.blockDice; s.tw.chgDice = o.chargeDice; s.tw.nHit = o.nHit; s.tw.nRbA = o.nRbA; s.tw.nReb = o.nReb; s.tw.oc = o.overclock; s.tw.atkAdd = o.attackAdd;
            s.tw.hv0 = o.hv0; s.tw.hv1 = o.hv1; s.tw.hv2 = o.hv2; s.tw.hv3 = o.hv3; s.tw.hm0 = o.hm0; s.tw.hm1 = o.hm1; s.tw.hm2 = o.hm2; s.tw.hm3 = o.hm3;
            s.tw.hb0 = o.hb0; s.tw.hb1 = o.hb1; s.tw.hb2 = o.hb2; s.tw.hb3 = o.hb3;
            s.tw.hv4 = o.hv4; s.tw.hv5 = o.hv5; s.tw.hv6 = o.hv6; s.tw.hv7 = o.hv7; s.tw.hv8 = o.hv8; s.tw.hm4 = o.hm4; s.tw.hm5 = o.hm5; s.tw.hm6 = o.hm6; s.tw.hm7 = o.hm7; s.tw.hm8 = o.hm8; s.tw.hb4 = o.hb4; s.tw.hb5 = o.hb5; s.tw.hb6 = o.hb6; s.tw.hb7 = o.hb7; s.tw.hb8 = o.hb8;   // [rest-d]
            if (s.cx.perDie != 0) { int pd = s.cx.perDie; s.tw.atkAdd += o.attackDice * pd; s.tw.hv0 += o.hn0 * pd; s.tw.hv1 += o.hn1 * pd; s.tw.hv2 += o.hn2 * pd; s.tw.hv3 += o.hn3 * pd; s.tw.hv4 += o.hn4 * pd; s.tw.hv5 += o.hn5 * pd; s.tw.hv6 += o.hn6 * pd; s.tw.hv7 += o.hn7 * pd; s.tw.hv8 += o.hn8 * pd; }   // 攻撃端子調律 (Turn.cs:793・886)   // [F-cx]
            s.tw.parry = o.parryBlock; s.tw.parryStore = o.parryStore; s.tw.parryMulPct = o.parryMulPct; s.tw.claw = o.bleedOnHit; s.tw.mantle = o.mantle; s.tw.copy = o.copyTarget; s.tw.burn = o.burnTarget;
            s.tw.killMax = o.killMaxHp; s.tw.killRefund = o.killRefund; s.tw.killWhet = o.killWhet; s.tw.killAny = o.killMaxHp > 0 || o.killRefund > 0 || o.killWhet > 0 || o.killGold > 0 || o.killChoices > 0 ? 1 : 0;
            s.killGoldTw = o.killGold;   // [F-cmb] 〈賞金狩り〉の金 (ランへ書き戻す)
            s.killChoicesTw = o.killChoices;   // [F-run] 〈剥ぎ取り〉の戦闘後の端子の選択肢 (run.terminalExtraChoices)
            s.tw.fired = o.fired; s.tw.reload = o.reload; s.tw.fnb = o.firedNonBasic; s.tw.dnow = o.disposedNow;
            s.tw.crush = 0; s.tw.crushUp = 0;
            for (int q = 0; q < o.nHit && q < 9; q++)   // [rest-d]
            {
                int sl = HS(ref o, q); if (sl < 0) continue;
                int g = Glob(ref s, PG(ref board, sl));
                if (CF(T, g, CF_Eff) == E_Crush) { s.tw.crush |= 1 << q; if ((CF(T, g, CF_Flags) & FL_Up) != 0) s.tw.crushUp |= 1 << q; }
            }
            Fx.Fire(ref s, Fx.TWired, 0, false, T);
        }

        /// <summary>CombatManager.GaugePips (Down.cs:151): 発動した攻撃の端子に挿した出目の、 止まった面の数字の和 (NativeDice = 出目 − 〈打ち直し〉の +N)。 本体と BOT の見積もりが同じ式。
        /// 第 4 波: 止まった面は s.wN0..2 (NativeDice・振り直した出目は〈打ち直し〉の +N が無い・BOT の振り直しの判断は前のターンの出目と比べる = AxReroll.BestU)。</summary>
        public static int GaugePips(ArrayView<int> T, ref St s, ref TO o, ref Pk board, int nd)
        {
            int g = 0;
            for (int i = 0; i < nd; i++)
            {
                int sl = SD(ref o, i);
                if (sl >= 0 && Fired(ref o, sl) && CFL(T, ref s, PG(ref board, sl), CF_Kind) == KAttack) g += i == 0 ? s.wN0 : i == 1 ? s.wN1 : s.wN2;
            }
            return g;
        }

        /// <summary>役〈守り〉＋端子の被ダメ −% ＋〈瘴気の外套〉(ライブ毒 8 以上で −25%)。</summary>
        public static int Guard(ref St s, int loss, int guardPct, ArrayView<int> T)
        {
            int effGuard = AxPoison.LiveGuardPct(ref s, guardPct, T, out bool mantleNow);
            if (mantleNow && loss > 0) Fx.Mark(ref s, AxPoison.Mantle);
            if (effGuard > 0 && loss > 0) { loss = SoftF.MulRound(Interop.FloatAsInt(FX.Sub(1f, FX.Div((float)effGuard, 100f))), loss); if (loss < 0) loss = 0; }
            return loss;
        }

        [MethodImpl(MethodImplOptions.NoInlining)] static bool ApplyWiredSupportTerm(ArrayView<int> T, ref St s, ref Pk board, int nd, ref TO o)
        {
            bool hasSupCard = false;
            for (int i = 0; i < o.nF && !hasSupCard; i++)
            {
                int e = CFL(T, ref s, PG(ref board, FS(ref o, i)), CF_Eff);
                if (e == E_ReloadStand || e == E_CommandArrow) hasSupCard = true;
            }
            if (s.sup.items == 0 && s.sup.supplyBlk == 0 && !hasSupCard) return false;

            if (Fx.Owns(ref s, AxWeapon.Muga) && o.atkCards >= 2) s.mugaZero = 1;
            AxRole.LoadSup(ref s, out var sup);
            var liveFx = default(SupportCore.StepEffects);
            int totalAct = 0, atkAct = 0, nonAtkAct = 0, blkAct = 0;
            for (int i = 0; i < o.nF; i++)
            {
                int sl = FS(ref o, i), g = Glob(ref s, PG(ref board, sl));
                int eff = CF(T, g, CF_Eff), kind = CF(T, g, CF_Kind);
                bool up = (CF(T, g, CF_Flags) & FL_Up) != 0;
                totalAct++;
                if (kind == KAttack) atkAct++; else nonAtkAct++;
                if (kind == KBlock) blkAct++;
                int sum = i == 0 ? o.fsum0 : i == 1 ? o.fsum1 : o.fsum2;
                int ck = eff == E_ReloadStand ? 1 : eff == E_CommandArrow ? 2 : 0;
                AxRole.RunCardLive(ref s, ref sup, T, ck, up, sum, ref liveFx);
            }
            int unalloc = 0;
            for (int i = 0; i < nd; i++) if (SD(ref o, i) < 0) unalloc++;
            AxRole.FinishWiredLive(ref s, ref sup, T, totalAct, atkAct, nonAtkAct, blkAct, unalloc,
                o.supBlk, o.supDraw, ref liveFx, ref o.blockAdd);
            AxRole.SaveSup(ref s, ref sup);
            return liveFx.smokeTriggered;
        }

        /// <summary>[診断] 5c〜5g の旗の品の網羅 (本体の配線だけ・突き合わせの時だけ)。 基本の札の道 (SimKernel.Turn) と同じ数え方。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] static void DiagItems(ref St s, ArrayView<int> T, ref TO o, Pk board, int nd, int d0, int d1, int d2, int eAtk)
        {
            s.fired4 |= o.cFired;   // 帯 128〜159 の 5c の旗の品 (番号 & 31 のビット)
            int pf = s.pf;
            if (pf != 0)
            {
                if ((pf & (int)PoisonItems.GreenKnife) != 0 && o.nHit > 0) Fx.Mark(ref s, AxPoison.Knife);
                if ((pf & (int)PoisonItems.Serpent) != 0)
                    for (int f = 0; f < o.nF; f++)
                    {
                        int sl = FS(ref o, f);
                        if (CFL(T, ref s, PG(board, sl), CF_Kind) != KAttack) continue;
                        FaceOf(ref o, nd, d0, d1, d2, sl, out _, out int mx);
                        if (mx >= PoisonCore.SerpentFace) Fx.Mark(ref s, AxPoison.Serpent);
                    }
                if ((pf & (int)PoisonItems.Taster) != 0 && o.attackDice > 0 && o.blockDice > 0) Fx.Mark(ref s, AxPoison.Taster);
                if ((pf & (int)PoisonItems.Thorn) != 0 && o.blockDice > 0) Fx.Mark(ref s, AxPoison.Thorn);
            }
            if (s.shf != 0)
            {
                int add = AxShield.Hits5e(s.shf, o.blockDice, nd, eAtk);
                for (int c = AxShield.Pauldron; c <= AxShield.Worn; c++)
                {
                    int bit = 1 << (c - AxShield.Pauldron);
                    if ((s.shf & bit) != 0 && AxShield.Hits5e(s.shf & ~bit, o.blockDice, nd, eAtk) != add) Fx.Mark(ref s, c);
                }
            }
            if (s.bf != 0 && o.nHit > 0)
            {
                int aFired = 0;
                for (int f = 0; f < o.nF; f++) if (CFL(T, ref s, PG(board, FS(ref o, f)), CF_Kind) == KAttack) aFired++;
                int nh = o.nHit < 9 ? o.nHit : 9;   // [rest-d]
                AxBleed.Hits5f(s.bf, s.bleed, s.ehp, s.emax, nh, aFired, o.hl0, o.hm0, o.hl1, o.hm1, o.hl2, o.hm2, o.hl3, o.hm3, o.hl4, o.hm4, o.hl5, o.hm5, o.hl6, o.hm6, o.hl7, o.hm7, o.hl8, o.hm8, out int a0, out int a1, out int a2, out int a3, out int a4, out int a5, out int a6, out int a7, out int a8, out int g0, out int g1, out int g2, out int g3, out int g4, out int g5, out int g6, out int g7, out int g8);   // [rest-d]
                for (int c = AxBleed.LeadAxe; c < AxBleed.Cleaver; c++)
                {
                    int bit = 1 << (c - AxBleed.LeadAxe);
                    if ((s.bf & bit) == 0) continue;
                    AxBleed.Hits5f(s.bf & ~bit, s.bleed, s.ehp, s.emax, nh, aFired, o.hl0, o.hm0, o.hl1, o.hm1, o.hl2, o.hm2, o.hl3, o.hm3, o.hl4, o.hm4, o.hl5, o.hm5, o.hl6, o.hm6, o.hl7, o.hm7, o.hl8, o.hm8, out int b0, out int b1, out int b2, out int b3, out int b4, out int b5, out int b6, out int b7, out int b8, out int e0, out int e1, out int e2, out int e3, out int e4, out int e5, out int e6, out int e7, out int e8);   // [rest-d]
                    if (b0 != a0 || b1 != a1 || b2 != a2 || b3 != a3 || b4 != a4 || b5 != a5 || b6 != a6 || b7 != a7 || b8 != a8 || e0 != g0 || e1 != g1 || e2 != g2 || e3 != g3 || e4 != g4 || e5 != g5 || e6 != g6 || e7 != g7 || e8 != g8) s.fired |= 1u << c;   // [rest-d]

                }
            }
        }

        /// <summary>TurnsToRetreatOneStage (YachtRoleEffects.cs:191-199)。</summary>
        internal static int RetreatOneStage(ref St s, ArrayView<int> T)   // 役〈時間・揃〉(AxRole) も呼ぶ
        {
            int next = s.turn + 1 - s.escDelay; if (next < 1) next = 1;
            int stage = SimKernel.StageOf(ref s, next, T);
            if (stage <= 0) return 0;
            int t = next;
            while (t > 1 && SimKernel.StageOf(ref s, t, T) >= stage) t--;
            return next - t;
        }

        /// <summary>KeepsLastAttack: 札 c が攻撃の種類で、 山・捨て札・手札・常設・戻る使い捨てに攻撃の種類が 1 枚も無い。</summary>
        internal static bool KeepsLastAttack(ArrayView<int> T, ref St s, int c)
        {
            if (CFL(T, ref s, c, CF_Kind) != KAttack) return false;
            return !HasAttack(T, ref s, s.draw) && !HasAttack(T, ref s, s.discard) && !HasAttack(T, ref s, s.hand) && !HasAttack(T, ref s, s.perm) && !HasAttack(T, ref s, s.retNext);
        }
        static bool HasAttack(ArrayView<int> T, ref St s, Pk p)
        {
            for (int i = 0; i < PN(p); i++) if (CFL(T, ref s, PG(p, i), CF_Kind) == KAttack) return true;
            return false;
        }

        /// <summary>SettleParry (〈後の先〉の見込みを実際に防いだ量へ) → FinishTerminalTurn (撃破のボーナス: 〈魂狩り〉の最大 HP と〈諸刃の剣＋〉の戻る HP・倒れていなければ控える) →
        /// TerminalDeckState.FinishTurn (〈影写し〉・使い捨て・〈火葬の剣〉)。 場は配線の時の物 (Board)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] public static void Finish(ref St s, ArrayView<int> T, int parryBlocked)
        {
            TW o = s.tw;
            if (o.parry > 0 || o.parryStore > 0)
            {
                int mul = o.parryMulPct > 0 ? o.parryMulPct : 100;
                int actual = parryBlocked * mul / 100;
                int v = s.ts.storedNext + actual - o.parryStore;
                s.ts.storedNext = v > 0 ? v : 0;
            }
            Pk board = Board(ref s);
            s.killPendMax = 0; s.killPendRefund = 0; s.killPendWhet = 0; s.killPendGold = 0; s.killPendChoices = 0;   // [F-cmb]   // [F-run]
            if (o.killAny != 0)
            {
                if (s.ehp <= 0) { Grant(ref s, o.killMax, o.killRefund, o.killWhet); s.runGold += s.killGoldTw; s.runChoices += s.killChoicesTw; }   // [F-cmb] run.coins += kb.gold   // [F-run] 選択肢
                else { s.killPendMax = o.killMax; s.killPendRefund = o.killRefund; s.killPendWhet = o.killWhet; s.killPendGold = s.killGoldTw; s.killPendChoices = s.killChoicesTw; }   // [F-cmb]   // [F-run]
            }
            int m = PN(board);
            s.copyNext = o.copy >= 0 && o.copy < m ? PG(board, o.copy) : -1;
            int burn = o.burn >= 0 && o.burn < m ? PG(board, o.burn) : -1;
            // DisposeFired (場の順・名前で手札の最初の 1 枚)
            for (int sl = 0; sl < m; sl++)
            {
                if (((o.fired >> sl) & 1) == 0) continue;
                int c = PG(board, sl);
                if ((CFL(T, ref s, c, CF_Flags) & FL_Disp) == 0) continue;
                int at = PIndexOf(s.hand, c);
                if (at < 0) continue;
                s.hand = PRemoveAt(s.hand, at);
                if (((o.reload >> sl) & 1) != 0) { s.retNext = PPush(s.retNext, c); continue; }
                if (KeepsLastAttack(T, ref s, c)) { s.hand = PInsertAt(s.hand, at, c); continue; }
                s.exiled = PPush(s.exiled, c);
            }
            AxDeck.BagReturn(T, ref s, o.dnow);   // DisposeFired の〈解体屋の袋〉(使い捨てを戻す・〈火葬の剣〉より先)
            if (burn >= 0)
            {
                int at = PIndexOf(s.hand, burn);
                if (at >= 0)
                {
                    s.hand = PRemoveAt(s.hand, at);
                    if (KeepsLastAttack(T, ref s, burn)) s.hand = PInsertAt(s.hand, at, burn);
                    else s.exiled = PPush(s.exiled, burn);
                }
            }
        }

        static void Grant(ref St s, int maxHp, int refund, int whet)
        {
            s.termWhet += whet;   // 第 4 波: run.terminalWhetBonus += kb.whet (CombatManager.Terminals.cs:419)
            if (maxHp > 0) { s.pmax += maxHp; s.runPmaxAdd += maxHp; s.cx.lsRunMax += maxHp; s.runPmax += maxHp; }   // [cmbfix] s.runPmax = BOT が読む run.playerMaxHP (Terminals.cs:413)   // [F-cmb2] run.playerMaxHP も (ラストスタンドが半分にする値)   // [F-cmb] run.playerMaxHP += kb.maxHp
            if (refund > 0) s.php = s.php + refund < s.pmax ? s.php + refund : s.pmax;   // 回復ではない (回復封じを通さない)
        }

        /// <summary>SettleTerminalKillBonus (FinishTurnCommon・OnTurnEnd と敵の OnTurnEnd の後): ターンの終わりの削りで倒れたら控えたボーナスを配る。</summary>
        public static void SettleKill(ref St s)
        {
            if (s.ehp <= 0 && (s.killPendMax > 0 || s.killPendRefund > 0 || s.killPendWhet > 0 || s.killPendGold > 0 || s.killPendChoices > 0))   // [F-cmb] 金も   // [F-run] 選択肢も
            {
                s.runGold += s.killPendGold;   // [F-cmb]
                s.runChoices += s.killPendChoices;   // [F-run]
                if (s.killPendRefund > 0) s.php = s.vCmPhp;   // 第 4 波: GrantTerminalKillBonus は CombatManager の playerHP (ターンの終わりの削り = 大出血ほかの前) に足して ctx を上書きする (CombatManager.Terminals.cs:424)
                Grant(ref s, s.killPendMax, s.killPendRefund, s.killPendWhet);
                if (s.killPendRefund > 0) s.vCmPhp = s.php;
            }
            s.killPendMax = 0; s.killPendRefund = 0; s.killPendWhet = 0; s.killPendGold = 0; s.killPendChoices = 0;   // [F-cmb]   // [F-run]
        }
    }
}
