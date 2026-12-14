// 第 4 波・ヴェスカ (GPU): 4 段連戦 (〈boss_layer7〉〜〈_p4〉・戦闘の中の段の入れ替え)・パッシブ 7 (〈遺物学者〉〈停滞する時間〉〈解析演算〉〈裂け目〉〈連続実験〉〈回帰性真理〉〈天与の才〉)・
//   遺物 15 品・天与の剣 / 盾 / 指輪 (大技)・手札を止める乱数・回避の乱数。 CPU の側は VescaTables.cs。
// 行の対応 (ref_root/Assets/Scripts):
//   パッシブと遺物 = ItemSystem/PassiveSkills/Effects/VescaEffects.cs・天与 = CombatSystem/TenyoHeavy.cs・段の入れ替え = CombatManager.cs:829-941 (SwapEnemy)・Turn.cs:106-117・220 (TryAdvanceVescaChain)
//   守り = Turn.cs:269-315 (ApplyVescaDefense)・反射 = Turn.cs:1249-1258・攻撃の後 = Turn.cs:323-360 (ApplyVescaOnHitEffects)・踏みとどまり = Turn.cs:1307-1315・1716-1722
//   止める = TerminalCards.cs:1686-1744 (DrawTurn・SplitHand)・CombatManager.Terminals.cs:99-101・ダウンの後始末 = CombatManager.Down.cs:102 (ClearForDownTurn)・:387 (混乱で回避率 0)
// 同じ出来事を聞くヴェスカのパッシブの順は enemies.json の並び (VescaTables が起動時に確かめる): OnTurnStart = 〈回帰性真理〉→〈遺物学者〉→〈裂け目〉→〈狂暴化〉。
//   〈回帰性真理〉の出血の半減は〈遺物学者〉のシールド (〈血の楔〉が出血を読む) より前。 OnTurnEnd の〈連続実験〉・〈遺物学者〉の大出血・〈天与の才〉は互いの欄を読まない (順は結果を変えない)。
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。
using ILGPU;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int eIdx;                            // 今の敵の番号 (表の敵の並び・ヴェスカは段の入れ替えで変わる・SimKernel.Turn が読む)
        // ヴェスカ (CombatContext の 7 層の欄・4 段を通して持つ [persistent])
        public int vShield, vAbs, vMBleed, vDodgeCd, vDouble, vThr, vHealHalved, vHealT, vFistPend, vFistStk, vLastStage, vRT, vDiceKey;
        public float vRefl, vDodge;                 // vescaShieldReflectRate・enemyDodgeChance
        public int kRefl;                           // [parity 2026-12-12] このターンの〈シールド反射〉の被ダメ (ctx.playerDamageThisTurn += reflect・Turn.cs:1565) [perTurn]
        public int vBleedHit, vBite, vExec, vAwl, vRod;   // vescaBleedOnHit・vescaMaxHpBiteOnHit・vescaExecuteArmed・playerBlockIgnored・lightningRodArmed [perTurn]
        public int vDrawn;                          // vescaDrawnRelics (遺物の番号のビット・VescaRelicPool.All の添字)
        public int tPend, tLast, tRing;             // TenyoHeavy.Pending / Last / RingStopTurn (戦闘の始めと段の入れ替えで戻す)
        public int cStop;                           // GameRng "vesca.stagnant" の連番なしのカウンタ
        public uint vStop;                          // TerminalBattleState.stopped (場の添字のビット・基本の札の道は場 = 手札)
        public Pk vStopCodes;   // [rest-d] Pk                    // 端子の流れ: 止まった手札の札 (局所の番号の束・止めた順 = 次のターンの SplitHand が名前で残す)
        public int vSwap;                           // ctx.pendingEnemySwapId (次の段の敵の番号 + 1・0 = 予約なし)
        public int vFired, vFired2;                 // [診断] 状態を動かしたヴェスカの仕掛け (VescaFx の F* / F2* のビット)
        public int vRodDie;                         // このターン〈落雷の避雷針〉で最小面にした出目の番号 (−1 = なし・混乱ゲージの止まった面の数え)
        public int vCmHp, vCmOn;
        public int vCmPhp;                          // FinishTurnCommon の頭の CombatManager の playerHP (ターンの終わりの撃破のボーナスの〈諸刃の剣＋〉はこの値に足して ctx を上書きする)                    // CombatManager の enemyHP が ctx の HP と違う間 (〈裂け目〉の後・SyncHPFromContext まで)
        public int vTurnStartFired, vDodgeChk, vDodged; // _enemyTurnStartFiredThisTurn / vescaDodgeCheckedThisTurn / vescaDodgedThisTurn
    }

    public static class VescaFx
    {
        public const ulong FnvDodge = 0x998F462FEB04AAA8UL; // GameRng.Fnv1a64("combat.dodge") (VescaTables.Keys が起動時に検証)
        // E_VFlags のビット (VescaTables.Names と同じ並び)
        public const int RS = 1, ST = 2, AC = 4, Rift = 8, CE = 16, RT = 32, DT = 64;
        // [診断] vFired のビット: パッシブ (上と同じ 0〜6) / 遺物 7〜21 / 仕掛け
        public const int FRelic0 = 1 << 7, FSword = 1 << 22, FShieldG = 1 << 23, FRing = 1 << 24, FDodge = 1 << 25, FAbsorb = 1 << 26, FReflect = 1 << 27,
            FMBleed = 1 << 28, FBite = 1 << 29, FExec = 1 << 30, FSwap = 1 << 31;
        // [診断] vFired2 のビット: 博士の時計・〈落雷の避雷針〉で出目を変えた・〈貫きの錐〉でブロックを削った・〈麻痺毒の小瓶〉で攻撃を減らした・腐敗で回復を減らした・〈刻〉で充電を奪った・天与の指輪で止めた・最後の守りの入れ替え
        public const int F2Clock = 1, F2Rod = 2, F2Awl = 4, F2Pen = 8, F2Heal = 16, F2Steal = 32, F2RingStop = 64, F2Advance = 128;
        public const int GSword = 1, GShield = 2, GRing = 3;   // TenyoHeavy.Gift
        // 遺物の表 (T[T[TI.VRelic] + 遺物 × RS_ + R_*])・段ごとの山 (T[T[TI.VRelic] + RelicN × RS_ + (段 − 1) × 3 + 0..2] = 山の数・新しい等級の先頭・数)
        public const int RelicN = 15, R_Rar = 0, R_Dice = 1, R_Shield = 2, R_Bleed = 3, R_Fist = 4, R_Refl = 5, R_Heal = 6, R_Rod = 7, R_Awl = 8, R_Pen = 9, R_Exec = 10, R_Bite = 11, R_Steal = 12, RS_ = 13;
        public const int MaxAttempts = 32, FistCap = 5, Thresholds = 2;   // RelicScholar の MaxAttempts・溜め打ちの上限 5・〈天与の才〉の閾値の数 (VescaTables が確かめる)

        static int VF(ArrayView<int> T, int eb) => T[eb + TI.E_VFlags];
        public static bool IsVesca(ArrayView<int> T, int eb) => T[eb + TI.E_VStage] != 0;

        /// <summary>CombatManager の enemyHP (ふだんは St.ehp = ctx の HP。 〈裂け目〉・OnTurnEnd の間だけ CombatManager 側の値)。</summary>
        public static int CmHp(ref St s) => s.vCmOn != 0 ? s.vCmHp : s.ehp;

        /// <summary>CombatContext.CanExecuteEnemy: 〈回帰性真理〉の間は処刑が通らない (ダウン中は外れる)。</summary>
        public static bool CanExec(ref St s) => s.vRT == 0 || s.bActive != 0;
        /// <summary>CombatContext.EffectiveEnemyCritMultReduction (ダウン中は 0)。</summary>
        public static float CritRed(ref St s) => s.vRT != 0 && s.bActive == 0 ? RecurrentTruth.CritMultReduction : 0f;

        /// <summary>TenyoHeavy.NoAttackAt: このターンの大技が攻撃しない天与 (盾・指輪)。 Escalation.HeavyFactor が 0 を返す。</summary>
        public static bool TenyoNoAttack(ref St s, ArrayView<int> T, int eb, int turn)
            => IsVesca(T, eb) && T[eb + TI.E_HeavyPeriod] > 0 && (s.tPend == GShield || s.tPend == GRing) && BossFx.ToHeavy(ref s, T, eb, turn) == 0;

        /// <summary>戦闘の始め (StartCombat → ResetBossDown の TenyoHeavy.Reset → 敵の OnBattleStart の〈回帰性真理〉)。</summary>
        public static void BattleStart(ref St s, ArrayView<int> T, int eb)
        {
            s.tPend = 0; s.tLast = 0; s.tRing = -1;
            Clock(ref s, T, eb);
            if ((VF(T, eb) & RT) != 0) s.vRT = 1;
        }

        /// <summary>博士の〈止まらない時計〉(ResetBossDown: ヴェスカの段の混乱ゲージを満タンの半分から)。</summary>
        static void Clock(ref St s, ArrayView<int> T, int eb)
        {
            if (IsVesca(T, eb) && T[TI.VClock] != 0 && Fx.Owns(ref s, T[TI.VClock]))
            {
                int cg = s.bGaugeMax != T[eb + TI.E_GaugeMax] ? (int)FX.Mul((float)s.bGaugeMax, CombatSystem.BossParams.VescaClockGaugeStart) : T[eb + TI.E_VClockG];
                if (cg < 0) cg = 0;
                if (cg > s.bGaugeMax - 1) cg = s.bGaugeMax - 1;
                s.bGauge = cg; s.vFired2 |= F2Clock; Fx.Mark(ref s, T[TI.VClock]);
            }
        }

        /// <summary>手札を引く時の止める確率 (DrawTerminalHand: 〈停滞する時間〉・天与の指輪の次のターンは全部)。 閾値 = ceil(p × 2^24) (0 = 止めない・乱数も引かない)。</summary>
        public static int StopThr(ref St s, ArrayView<int> T, int eb) => s.tRing >= 0 && s.turn == s.tRing ? 1 << 24 : T[eb + TI.E_VStopThr];

        /// <summary>敵の OnTurnStart (止まっていない時だけ・〈狂暴化〉の前)。 atkPenalty = playerAttackPowerPenalty (〈麻痺毒の小瓶〉)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void TurnStart(ref St s, ArrayView<int> T, ArrayView<ulong> K, int eb, ref int atkPenalty)
        {
            int f = VF(T, eb);
            if (f == 0) return;
            bool down = s.bActive != 0;
            if ((f & RT) != 0 && !down)
            {
                // RecurrentTruth.Execute (OnTurnStart): 旗 → HalveEnemyDots (出血 1/2・毒 3/4・切り捨て) → 臨界 −10
                s.vRT = 1;
                if (s.bleed > 0 || s.poison > 0 || s.hMeter > 0) s.vFired |= RT;
                if (s.bleed > 0) s.bleed /= 2;
                if (s.poison > 0) s.poison = s.poison * ItemSystem.PassiveSkills.CombatContext.RecurrentTruthPoisonKeepPct / 100;
                if (s.hMeter > 0) s.hMeter = s.hMeter * RecurrentTruth.RinkaiKeepPct / 100;
            }
            if ((f & RS) != 0 && !down) Scholar(ref s, T, K, eb, ref atkPenalty);
            if ((f & Rift) != 0)
            {
                // RiftHeldOpen: ヴェスカ −ceil(最大 HP × 2%)・プレイヤー −ceil(最大 HP × 1%) を軽減無視 (シールドは肩代わり)
                //   ヴェスカの削りは ctx.enemyCurrentHP だけ (CombatManager の enemyHP は敵の OnTurnStart の後の SyncHPFromContext まで前の値・Turn.cs:487)。
                //   プレイヤーの削りがシールドの出来事を配り、 品が混乱を足す時 (AddBossGauge は enemyHP > 0 を見る) は前の値で見る (CmHp)
                int cmHp = CmHp(ref s);
                if (s.ehp > 0 && s.emax > 0)
                {
                    int rl = s.emax != T[eb + TI.E_MaxHp] ? FX.Ceil(FX.Mul((float)s.emax, RiftHeldOpen.LossRate)) : T[eb + TI.E_VRift];
                    int befV = s.ehp;
                    s.ehp = s.ehp - rl > 0 ? s.ehp - rl : 0; s.vFired |= Rift;
                    if (DiagGpu.Lane0(ref s)) s.dgOther += befV - s.ehp;
                }
                s.vCmHp = cmHp; s.vCmOn = 1; s.vCmPhp = s.php;
                if (s.php > 0 && s.pmax > 0) EnemyFx.Unmitigable(ref s, FX.Ceil(FX.Mul((float)s.pmax, RiftHeldOpen.PlayerLossRate)), false, T);
                s.vCmOn = 0;
            }
        }

        /// <summary>RelicScholar.Execute (OnTurnStart): シールドの半減 → このターンの欄を戻す → 腐敗の持続 → 溜め打ち → 天与 → 抽選 → 敵の攻撃 +N の一括代入。</summary>
        static void Scholar(ref St s, ArrayView<int> T, ArrayView<ulong> K, int eb, ref int atkPenalty)
        {
            if (s.vShield > 0) s.vShield /= 2;
            s.vAbs = 0; s.vRefl = 0f; s.vDrawn = 0;
            if (s.vDodgeCd > 0) s.vDodgeCd--;
            s.vDiceKey = 0;
            if (s.vHealT > 0) { s.vHealHalved = 1; s.vHealT--; }
            if (s.vFistPend > 0) { s.vFistPend = 0; s.vFistStk = s.vFistStk + 1 < FistCap ? s.vFistStk + 1 : FistCap; }
            if (Tenyo(ref s, T, K, eb)) { s.eBonus = s.vFistStk; return; }
            int stage = T[eb + TI.E_VStage];
            bool changed = s.vLastStage != stage;
            s.vLastStage = stage;
            int draws = 1;
            if (s.vDouble != 0) { draws = 2; s.vDouble = 0; }
            int rb = T[TI.VRelic], sb = rb + RelicN * RS_ + (stage - 1) * 3;
            int poolN = T[sb], fs = T[sb + 1], fc = T[sb + 2];
            int p0 = -1, p1 = -1, np = 0;
            if (changed && fc > 0) { p0 = fs + SimKernel.Range(0, fc, SimKernel.Draw(s.salt, K[TI.K_VRelicNew], s.turn)); np = 1; }
            for (int at = 0; np < draws && poolN > 0 && at < MaxAttempts; at++)
            {
                int slot = (s.turn * 10 + np) * MaxAttempts + at;
                int cand = SimKernel.Range(0, poolN, SimKernel.Draw(s.salt, K[TI.K_VRelic], slot));   // 山 = All の先頭から poolN 品 (等級の昇順・VescaTables が確かめる)
                if (cand == p0 || cand == p1) continue;
                if (np == 0) p0 = cand; else p1 = cand;
                np++;
            }
            Apply(ref s, T, p0, ref atkPenalty);
            Apply(ref s, T, p1, ref atkPenalty);
            if (np > 0) s.vFired |= RS;
            s.eBonus = s.vDiceKey + s.vFistStk;   // enemyDiceTotalBonus = 遺物 + 溜め打ちの永続分 (代入)
        }

        /// <summary>遺物 1 品の apply (VescaRelicPool.All のラムダ・形は VescaTables が起動時に本物を呼んで確かめた)。</summary>
        static void Apply(ref St s, ArrayView<int> T, int r, ref int atkPenalty)
        {
            if (r < 0) return;
            int b = T[TI.VRelic] + r * RS_;
            s.vDiceKey += T[b + R_Dice];
            if (T[b + R_Shield] > 0) s.vShield += EnemyFx.Wedge(ref s, T[b + R_Shield]);   // vescaShield の setter (増える分に〈血の楔〉)
            s.vBleedHit += T[b + R_Bleed];
            if (T[b + R_Fist] != 0) s.vFistPend = 1;
            float rf = Interop.IntAsFloat((uint)T[b + R_Refl]); if (rf > s.vRefl) s.vRefl = rf;   // Math.Max(今の反射率, r)
            if (T[b + R_Heal] > s.vHealT) s.vHealT = T[b + R_Heal];
            if (T[b + R_Rod] != 0) s.vRod = 1;
            if (T[b + R_Awl] != 0) s.vAwl = 1;
            atkPenalty += T[b + R_Pen];
            if (T[b + R_Exec] != 0) s.vExec = 1;
            s.vBite += T[b + R_Bite];
            if (T[b + R_Steal] != 0)
            {
                int cur = s.charge, take = cur / 2;   // ConsumeHalfCharge (出来事なし) → 出目 +奪った量
                if (take > 0) { s.charge = cur - take; s.vDiceKey += take; s.vFired2 |= F2Steal; }
            }
            s.vDrawn |= 1 << r;
            s.vFired |= FRelic0 << r;
        }

        /// <summary>TenyoHeavy.OnTurnStart: チャージのターン = 天与を抽選 / 大技のターン = 効果の頭の分。 戻り値 = このターンは遺物を使わない。</summary>
        static bool Tenyo(ref St s, ArrayView<int> T, ArrayView<ulong> K, int eb)
        {
            if (T[eb + TI.E_HeavyPeriod] <= 0 || s.bActive != 0) return false;   // Is(e) (ヴェスカの段で大技の周期を持つ)・BossDown.ActiveNow
            int turn = s.turn, toH = BossFx.ToHeavy(ref s, T, eb, turn);
            if (toH == 1 && BossFx.IsCharge(ref s, T, eb, turn)) { if (s.tPend == 0) s.tPend = TDraw(ref s, K, turn); return true; }
            if (toH == 0)
            {
                if (s.tPend == 0) s.tPend = TDraw(ref s, K, turn);
                if (s.tPend == GShield)
                {
                    int add = s.emax != T[eb + TI.E_MaxHp] ? FX.RoundEven(FX.Div(FX.Mul((float)s.emax, Interop.IntAsFloat((uint)T[eb + TI.E_VTShieldPctBits])), 100f)) : T[eb + TI.E_VTShield];
                    if (add > 0) s.vShield += EnemyFx.Wedge(ref s, add); s.vFired |= FShieldG;
                }
                else if (s.tPend == GSword) { s.vBite += T[eb + TI.E_VTBite]; s.vFired |= FSword; }
                else if (s.tPend == GRing) { s.tRing = turn + 1; s.vFired |= FRing; }
                s.tLast = s.tPend;
                return true;
            }
            if (s.tPend != 0 && toH > 1) s.tPend = 0;   // 周期が頭に戻った (ダウンで取り消し)
            return false;
        }

        /// <summary>TenyoHeavy.Draw ("vesca.tenyo"・連番 = ターン): 直前の物は続けない。</summary>
        static int TDraw(ref St s, ArrayView<ulong> K, int turn)
        {
            ulong h = SimKernel.Draw(s.salt, K[TI.K_Tenyo], turn);
            if (s.tLast == 0) return 1 + SimKernel.Range(0, 3, h);
            int r = SimKernel.Range(0, 2, h);
            return r == 0 ? (s.tLast == 1 ? 2 : 1) : (s.tLast == 3 ? 2 : 3);
        }

        /// <summary>〈落雷の避雷針〉(Turn.cs:580-595): 出目 1 本 ("combat.lightning"・RngIdx(4)) をそのダイスの最小面に。 戻り値 = 選んだ出目の番号 (−1 = なし)。</summary>
        public static int RodPick(ref St s, ArrayView<int> T, ArrayView<ulong> K, int nd, out int minFace)
        {
            minFace = CombatBridge.MinFace(ref s, T) /* [F-cmb2] */;
            if (s.vRod == 0 || nd <= 0) return -1;
            s.vFired2 |= F2Rod;
            return SimKernel.Range(0, nd, SimKernel.Draw(s.salt, K[TI.K_Light], SimKernel.RngIdx(s.combatSeq, s.turn, 4)));
        }

        /// <summary>RollOrCheckVescaDodgeThisTurn (Turn.cs:470-486): 1 ターン最大 1 回の共有〈解析演算〉回避判定。</summary>
        public static bool RollOrCheckDodge(ref St s)
        {
            if (s.vDodged != 0) return true;
            if (s.vDodgeChk != 0) return false;
            bool preTurnStart = s.turn > 0 && s.vTurnStartFired == 0;
            int effCd = preTurnStart ? (s.vDodgeCd - 1 > 0 ? s.vDodgeCd - 1 : 0) : s.vDodgeCd;
            if (!(s.vDodge > 0f) || effCd > 0) return false;
            s.vDodgeChk = 1;
            if (FX.Mul((float)(uint)(SimKernel.Draw(s.salt, FnvDodge, SimKernel.RngIdx(s.combatSeq, s.turn, 3)) >> 40), 5.9604645E-08f) < s.vDodge)
            {
                s.vDodged = 1;
                s.vDodgeCd = preTurnStart ? 3 : 2;
                s.vFired |= FDodge;
                return true;
            }
            return false;
        }

        /// <summary>ApplyVescaDefense (Turn.cs:490-535): 〈解析演算〉の共有回避 → シールドの吸収 (主攻撃 → 固定ダメ)。 unabsorbable = 〈死相の面頬〉の会心した撃。 戻り値 = 回避したか。</summary>
        public static bool Defense(ref St s, ArrayView<ulong> K, ref int dealt, ref int dealtFixed, int unabsorbable)
        {
            if ((dealt > 0 || dealtFixed > 0) && RollOrCheckDodge(ref s))
            {
                dealt = 0; dealtFixed = 0;
                return true;
            }
            if (s.vShield <= 0) return false;
            int ab = 0, room = dealt - unabsorbable > 0 ? dealt - unabsorbable : 0;
            int take = s.vShield < room ? s.vShield : room;
            dealt -= take; s.vShield -= take; ab += take;
            if (s.vShield > 0 && dealtFixed > 0) { int tf = s.vShield < dealtFixed ? s.vShield : dealtFixed; dealtFixed -= tf; s.vShield -= tf; ab += tf; }
            if (ab > 0) { s.vAbs += ab; s.vFired |= FAbsorb; }
            return false;
        }

        /// <summary>シールドが吸収した分の反射 (Turn.cs:1249: OnPostReceiveDamage の後・軽減もシールドも通さず HP へ)。</summary>
        public static void Reflect(ref St s)
        {
            if (s.vAbs <= 0 || !(s.vRefl > 0f) || s.php <= 0) return;
            int r = FX.RoundEven(FX.Mul((float)s.vAbs, s.vRefl));
            if (r > 0) { int mh = s.cPain != 0 ? 1 : 0; s.php = s.php - r > mh ? s.php - r : mh; s.ctxHpOn = 0; s.vFired |= FReflect; s.kRefl += r; }   // ctx.playerCurrentHP = playerHP (〈無銘の剣舞譜〉の ctx だけの回復は消える)
        }

        /// <summary>〈天与の才〉の踏みとどまり (DivineTalent.ClampToThreshold・Turn.cs:1310・1719): まだ通っていない閾値を跨ぐ HP をその閾値で止める (致死打も)。</summary>
        public static void Clamp(ref St s, ArrayView<int> T, int eb) => s.ehp = ClampHp(ref s, T, s.ehp);

        static int ThrHp(ArrayView<int> T, int eb, int emax, int idx)
            => emax != T[eb + TI.E_MaxHp] ? FX.Ceil(FX.Mul((float)emax, idx == 0 ? 0.66f : 0.33f)) : T[eb + TI.E_VThr0 + idx];

        /// <summary>DivineTalent.ClampToThreshold(ctx, hp, 最大 HP) の値 (今の敵で)。 解決の外の Kw.DamageEnemy (Fx.DamageEnemy) も通す。</summary>
        public static int ClampHp(ref St s, ArrayView<int> T, int hp)
        {
            int eb = TI.EnemyBase + s.eIdx * TI.EnemyStride;
            if ((VF(T, eb) & DT) == 0 || s.emax <= 0 || s.vThr >= Thresholds) return hp;
            int floor = ThrHp(T, eb, s.emax, s.vThr);
            if (hp >= floor) return hp;
            s.vFired |= DT;
            return floor;
        }

        /// <summary>ApplyVescaOnHitEffects (Turn.cs:323-360・敵の攻撃が入った後): 大出血 +N・最大 HP の削り (〈灼〉・天与の剣)・〈処刑人の烙印〉。 taken = takenApplied。</summary>
        public static void OnHit(ref St s, int taken, ArrayView<int> T)
        {
            if (s.vBleedHit > 0 && taken > 0) s.vMBleed += s.vBleedHit;
            if (s.vBite > 0 && taken > 0)
            {
                s.pmax = s.pmax - s.vBite > 1 ? s.pmax - s.vBite : 1;
                if (s.php > s.pmax) s.php = s.pmax;
                s.vFired |= FBite;
            }
            if (s.vExec != 0 && s.php > 0 && s.php <= FX.Ceil(FX.Mul((float)s.pmax, CombatSystem.CombatRules.ExecuteHpRatio)))
            {
                s.php = s.cPain != 0 ? 1 : 0;
                s.vFired |= FExec;
                AxHeat.AshenSave(ref s, T);
            }   // CombatRules.ExecuteKills
        }

        /// <summary>収支プラス (敵の OnRollLose): 〈解析演算〉の回避率 +2% (上限 100%)。 止まっていない時だけ (ダウン中も鳴る)。</summary>
        public static void Balance(ref St s, ArrayView<int> T, int eb, int balance)
        {
            if (balance <= 0 || (VF(T, eb) & AC) == 0 || s.vDodge >= AnalyticComputation.Cap) return;
            float v = FX.Add(s.vDodge, AnalyticComputation.PerWin);
            s.vDodge = v < AnalyticComputation.Cap ? v : AnalyticComputation.Cap;
            s.vFired |= AC;
        }

        /// <summary>敵の OnTurnEnd (止まっていない時だけ): 〈連続実験〉の予約・〈遺物学者〉の大出血 (ダウン中は鳴らない)・〈天与の才〉の閾値。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void TurnEnd(ref St s, ArrayView<int> T, int eb, bool invincible)
        {
            int f = VF(T, eb);
            if (f == 0) return;
            if ((f & CE) != 0 && s.ehp <= 0 && s.vSwap == 0 && T[eb + TI.E_VNext] >= 0) { s.vSwap = T[eb + TI.E_VNext] + 1; s.vFired |= CE; }
            if ((f & RS) != 0 && s.bActive == 0 && s.vMBleed > 0 && EnemyFx.Unmitigable(ref s, s.vMBleed * VescaRelicPool.MassiveBleedDamagePerStack, invincible, T) > 0) s.vFired |= FMBleed;
            if ((f & DT) != 0 && s.emax > 0)
            {
                int passed = s.vThr;
                while (passed < Thresholds && s.ehp <= ThrHp(T, eb, s.emax, passed)) passed++;
                if (passed > s.vThr) { s.vThr = passed; s.vDouble = 1; s.vFired |= DT; }
            }
        }

        /// <summary>段の入れ替え (FinishTurnCommon: 予約した入れ替え → Turn.cs:113 / 最後の守り TryAdvanceVescaChain → :220)。 lethal 後の HP で呼ぶ (呼び手が条件を見る)。</summary>
        public static void SettleReserved(ref St s, ArrayView<int> T)
        {
            if (s.vSwap == 0) return;
            int ni = s.vSwap - 1; s.vSwap = 0;
            Swap(ref s, T, ni);
        }

        /// <summary>TryAdvanceVescaChain: 敵の HP が 0 でプレイヤーが生きていて、 次の段があれば入れ替える (〈連続実験〉の予約を通らなかった撃破)。</summary>
        public static void TryAdvance(ref St s, ArrayView<int> T)
        {
            int eb = TI.EnemyBase + s.eIdx * TI.EnemyStride;
            if (CmHp(ref s) <= 0 && s.php > 0 && IsVesca(T, eb) && T[eb + TI.E_VNext] >= 0) { Swap(ref s, T, T[eb + TI.E_VNext]); s.vFired2 |= F2Advance; }
        }

        /// <summary>CombatManager.SwapEnemy: 敵の HP・毒 (〈腐蝕の王冠〉は半分)・攻撃 +N・防御・敵の鍵 (berserk_・extraDice)・混乱ゲージ (ResetBossDown(newCombat: false))・
        /// 天与 (OnStageSwap: 大技を持つ段は入れ替えたターンを起点に)・新しい段の OnBattleStart (〈回帰性真理〉の旗)。 出血・シールド・遺物の欄・溜め打ち・次のダウンを強める分は持ち越す。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Swap(ref St s, ArrayView<int> T, int ni)
        {
            int eb = TI.EnemyBase + ni * TI.EnemyStride;
            s.eIdx = ni;
            s.emax = T[eb + TI.E_MaxHp];
            if (Chal.Active(ref s.chal))
            {
                // M6: SwapEnemy は ThickSkin * BossHpMul を 1 回の RoundToInt で掛ける (CombatManager.cs:851-853)
                float hpMul = FX.Mul(Chal.ThickSkinMul(s.chal.debT), s.eBoss != 0 ? Chal.BossHpMul(s.chal.debT) : 1f);
                if (hpMul > 1.001f) { int h = FX.RoundEven(FX.Mul((float)s.emax, hpMul)); s.emax = h > 1 ? h : 1; }
            }
            s.ehp = s.emax;
            s.ehpCtx = s.emax;
            if (s.poison > 0)
            {
                int keep = s.pCrown != 0 ? 50 : 0;
                if (GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindPoison)
                {
                    int gk = GameLoop.GateBoons.PoisonKeepPct(GameLoop.GateBoons.RelicTier(s.cx.boon));
                    if (gk > keep) keep = gk;
                }
                s.poison = s.poison * keep / 100;
            }
            s.cx.stageStart = 1;
            s.eBonus = 0; s.enemyDef = T[eb + TI.E_Def]; s.berserkHad = 0; s.eExtra = 0;
            Tac.ReapplyAcid(ref s);   // [F-tac] ReapplyTacticAcid (CombatManager.cs:906)
            // ResetBossDown (newCombat: false): BossDownState.ResetGauge → Reset・ActiveNow ほか・_gaugeFullTurn / _crushTurn / 預かり
            int gMax = T[eb + TI.E_GaugeMax];
            s.bGaugeMax = Chal.Active(ref s.chal) ? Chal.ScaleGaugeMax(gMax, s.chal.debT) : gMax;
            s.bGauge = 0; s.bGaugeN = 0; s.bPend = 0; s.bDown = 0; s.bInterrupt = 0; s.bResetNext = 0;
            s.bLate = 0; s.bCarry = 0; s.bActive = 0; s.bStagger = 0; s.bTakenMul = 0; s.bBonusNow = 0; s.bExtra = 0; s.bFullT = 0; s.bCrushT = 0; s.bHcNow = 0; s.bEb = eb;
            Clock(ref s, T, eb);
            // TenyoHeavy.OnStageSwap
            s.tPend = 0; s.tRing = -1;
            if (T[eb + TI.E_HeavyPeriod] > 0) s.bOff = s.turn;
            s.phaseStart = s.turn + 1;   // Escalation.PhaseStartTurn = turn + 1 (CombatManager.cs:930)
            if (Chal.Active(ref s.chal) && s.eBoss != 0 && s.php > 1)
            {
                float wp = Chal.SinWrathHpCutPct(s.chal.sinMeta);
                if (wp > 0f)
                {
                    int cut = FX.RoundEven(FX.Div(FX.Mul((float)s.php, wp), 100f));
                    s.php = s.php - cut > 1 ? s.php - cut : 1;
                    s.ctxHpOn = 0;
                    RestB.CheckOath(ref s);
                    AxShield.CheckBeat(ref s, T);
                }
            }
            // P1-17: 形態移行時に旧形態の敵パッシブ停止をリセットし新形態の OnBattleStart (〈回帰性真理〉等) 欠落を防ぐ
            s.epDisabled = 0;
            // 新しい段の敵の OnBattleStart (止まっている間は鳴らない)
            if (s.epDisabled <= 0 && (VF(T, eb) & RT) != 0) s.vRT = 1;
            s.vFired |= FSwap;
        }
    }
}
