// 戦闘 (難易度 0・武器なし・消耗品なし・初めの山札・配線は SimPolicy か Super・振り直しは Super だけ = 第 4 波) を 1 本 (糸) / 1 ワープで 1 戦闘回す。
// 本物の CombatManager.ExecuteTurnMutualSteps の順に移した (行の対応は各段のコメント)。 段取り 4a から秘宝の出来事の口 (Fx.Fire) を本物と同じ位置に置く。
// 取りまとめ 1: 第 1 波の 3 軸 (毒・シールド・充電) を出血の上にまとめた (Resolve 5c → 5d → 5e → 5f・ApplyTerminalOutcome の順・撃は 4 つまで)。
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。 float は SoftF か FX (FX は GPU だけ)。
using ILGPU;

namespace GpuSim
{
    public partial struct St
    {
        public ulong salt;
        public int combatSeq;                  // 戦闘の通番 (CombatManager._combatSeq)。 プレイヤーの出目は定数 CombatSeq、 敵の出目は EnemyRngIdx がこれを読む
        public int cShuffle, cCrit;            // 連番なしのキー (terminal.shuffle / PassiveSkillManager.2) のカウンタ
        public int turn, php, pmax, ehp, emax;
        public int charge, shield, eBonus, berserkHad;
        public int enemyDef, guardDelta, escDelay, epDisabled;
        public int nbAtkCut, cbAtkCut, nbTrap, cbTrap;   // nextTurnBuffs / currentBuffs
        public int parrySucc, pendingDesperate, desperateNow;
        public Pk draw, discard, hand;   // [rest-d] Pk      // 札の束 (局所の番号 4 bit × 15・枚数は上の 4 bit・AxTerm.PN)
        public int done, turnsRun;
        public int lastCand, lastRank;         // このターンに選んだ配線の候補の番号・撃の順 (段取り 2 の方策では −1)
        public int tmOn; public ulong tBot;    // [計測] GPUSIM_CMB_TIME: 1 なら配線の判断 (戦術の消耗品 + 候補探し) の時間 (ns) を足す。 結果には使わない
    }

    /// <summary>[計測] GPU の時計 (%globaltimer・ns)。 CPU で回す時は 0。</summary>
    public static class GTimer
    {
        public static ulong Now()
        {
            if (!ILGPU.Runtime.Cuda.CudaAsm.IsSupported) return 0;
            ILGPU.Runtime.Cuda.CudaAsm.Emit("mov.u64 %0, %%globaltimer;", out ulong t);
            return t;
        }
    }

    public static class SimKernel
    {
        public const int MaxTrace = 320;
        /// <summary>書き出し: [勝ち (持ち物の入れ物を超えたら −1), ターン, 自HP, 敵HP, ハッシュ下位, 上位, 働いた品 (診断・番号のビット 32 × Fx.FiredWords 語), 働いた敵のパッシブ (EnemyFx のビット)]。</summary>
        public const int OutFired = 6, OutEnemy = OutFired + Fx.FiredWords, OutBoss = OutEnemy + 1, OutCard = OutBoss + 1, OutVesca = OutCard + AxTerm.CardWords, OutDie = OutVesca + 2, OutRB = OutDie + AxDie.OutWords /* [rest-b] 消耗品の網羅 */, OutTac = OutRB + 3 /* [F-tac] */, OutStride = OutTac + Tac.OutWords;   // [rest-c] OutDie = 賽・振り直しの残りの起きた回数 (AxDie.Write)   // OutVesca = 第 4 波 (VescaFx の vFired)   // OutBoss = 第 3 波 (BossFx の bFired)・OutCard = 発動した札 (端子の流れ・第 3 波)
        public const int CombatSeq = 1;        // 1 戦闘 = 1 ランなので戦闘の通番はいつも 1 (CombatManager._combatSeq)
        const ulong C1 = 0x9E3779B97F4A7C15UL, C2 = 0xD6E8FEB86659FD93UL;

        // ── GameRng の写し (GameRng.cs: Mix・Draw・Range) ──
        public static ulong Mix(ulong a, ulong b)
        {
            ulong z = a ^ (b + C1 + (a << 6) + (a >> 2));
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        public static ulong Draw(ulong salt, ulong fnv, int idx) => Mix(Mix(salt, fnv), (ulong)(long)idx + C2);
        public static int Range(int lo, int hi, ulong h) => hi <= lo ? lo : lo + (int)(h % (ulong)(hi - lo));
        public static ulong Salt(ulong master, int runIndex) => Mix(master, (ulong)(long)runIndex + C1);
        internal static int RngIdx(int seq, int turn, int slot) => (seq * 1000 + turn) * 100 + slot;   // [F-cmb] æ¦éã®éçªã St ãã (1 æ¦éã®çªãåããã¯ s.combatSeq = CombatSeq = 1)
        /// <summary>敵の出目の連番 (EnemyData.RngSlot)。 本体 (ref_root_v2) は RngIdx と同じ式 (戦闘の通番あり)。</summary>
        public const bool EnemySlotHasSeq = true;
        internal static int EnemyRngIdx(int combatSeq, int turn, int slot)
        {
            int t = turn > 0 ? turn : 0;
            return EnemySlotHasSeq ? (combatSeq * 1000 + t) * 100 + slot : t * 100 + slot;
        }

        // ── 札の束 ──
        static int Cnt(Pk p) => AxTerm.PN(p);
        static int Get(Pk p, int i) => AxTerm.PG(p, i);
        static Pk Push(Pk p, int c) => AxTerm.PPush(p, c);
        /// <summary>TerminalDeckState.Shuffle ("terminal.shuffle" の連番なしのキー)。</summary>
        public static Pk ShufflePile(Pk p, ref St s, ArrayView<ulong> K)
        {
            for (int i = Cnt(p) - 1; i > 0; i--)
            {
                int j = Range(0, i + 1, Draw(s.salt, K[TI.K_Shuffle], s.cShuffle++));
                p = AxTerm.PSwap(p, i, j);
            }
            return p;
        }

        internal static int StageOf(ref St s, int turn, ArrayView<int> T)
        {
            int st = 0;
            if (!Chal.Active(ref s.chal))
            {
                for (int i = 0; i < 4; i++) if (turn > T[TI.Thresholds + i]) st++;
                return st;
            }
            if (s.eBoss != 0 && Chal.DeadlineBossEveryTurn(s.chal.debT))
            {
                for (int i = 0; i < 4; i++) if (turn > i + 1) st++;
                return st;
            }
            int sh = Chal.DeadlineShift(s.chal.debT);
            for (int i = 0; i < 4; i++)
            {
                int th = T[TI.Thresholds + i];
                if (sh > 0) { th -= sh; if (th < i + 1) th = i + 1; }
                if (turn > th) st++;
            }
            return st;
        }

        public static void Init(ref St s, ulong master, int combatIndex, int enemy, ArrayView<int> T, ArrayView<ulong> K, int warp)
        {
            var cx0 = s.cx;   // ランの中のつなぎ (CxBridgeGpu.Fill) が入れた値を残す   // [F-cx]
            s = default;
            s.cx = cx0; CxFx.Begin(ref s, combatIndex, T);   // [F-cx]
            if (s.cx.boon == 0) { int gb = AxDie.GateBoon(T); if (gb != 0) s.cx.boon = gb; }
            s.phaseStart = 1;
            s.warp = warp;   // 1 = 1 戦闘を 1 ワープで回すカーネル (Fx.ListenMask)
            s.salt = Salt(master, combatIndex);
            s.combatSeq = CombatSeq;
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            s.eIdx = enemy;   // 第 4 波: 今の敵 (ヴェスカは段の入れ替えで変わる)
            s.pmax = T[TI.PlayerMaxHp]; s.php = s.pmax;
            if (RestB.Hp1(combatIndex, T)) s.php = 1;   // [rest-b] --hp1
            s.runPmax = s.pmax; s.heartSh = ItemSystem.PassiveSkills.Effects.PulselessHeart.StartShield;   // [F-cmb] run.playerMaxHP・run.pulselessHeartShield (1 戦闘 = 1 ラン)
            CxFx.StartHp(ref s, combatIndex, T);   // 追跡者の戦闘の頭の HP と逃げるか   // [F-cx]
            s.hpStart = s.php;   // [rest-b] _hpAtCombatStart (CombatManager.cs:547・敵の OnBattleStart の前)
            s.emax = T[eb + TI.E_MaxHp]; s.ehp = s.emax;
            s.enemyDef = T[eb + TI.E_Def];
            s.eBoss = T[eb + TI.E_Flags2] & 1;
            s.gHunterTarget = (s.eBoss != 0 || (T[eb + TI.E_Flags2] & 2) != 0) ? 1 : 0;
            PairFx.Begin(ref s, T, enemy, eb);   // [rest-a] 2 体目 (StartCombatInternal:620-637)
            BossFx.BeginBattle(ref s, T, eb);   // 第 3 波: 混乱ゲージ (ResetBossDown・CombatManager.cs:475)
            // BeginTerminalDeck → TerminalDeckState.BeginBattle (基本でない札を足す組は AxTerm・局所の番号 0..3 は札の番号のまま)
            s.draw = AxTerm.BeginBattle(ref s, combatIndex, T, K);
            // 秘宝 (段取り 4a): RunPassiveSync.RefreshFromRun の所持の順 → BeginTerminalDeck の旗 → OnBattleStart (CombatManager.cs:523・597・765)
            s.rqTrig = -1; s.rq2Trig = -1; s.rq3Trig = -1;
            Loadout.Make(combatIndex, T, ref s);
            AxWeapon.Equip(combatIndex, ref s, T);   // 第 3 波: 武器の能力値と技 (家系 = 持ち物の後ろ・〈竜閃〉= 前・RunPassiveSync)
            s.pen = s.penBase;                       // ctx.playerArmorPen = playerArmorPenBase (CombatManager.cs:679)
            Fx.Listen(ref s, T);
            s.rrUs = T[TI.RerollOn] >> 1;   // 第 4 波: --us (大事なターンの効用を Snap 107・108 に出す)
            AxTerm.AfterLoadout(ref s, T);   // 第 3 波: 軸ごとの秘宝の数と BOT の山札の平均の点 (TargetWorth)
            AxBleed.BeginBattle(ref s, T);
            AxCrit.BeginBattle(ref s, T);
            AxPoison.BeginBattle(ref s, T);
            AxCharge.BeginBattle(ref s, T);
            AxShield.BeginBattle(ref s, T);
            if (GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindShield)
            {
                int grt = GameLoop.GateBoons.RelicTier(s.cx.boon);
                s.shGainPct += GameLoop.GateBoons.ShieldGainPct(grt);
                s.shKeepBonus += GameLoop.GateBoons.ShieldKeepPct(grt);
            }
            AxHeat.BeginBattle(ref s, T);   // 旗と Kw.EnableHeat (CombatManager.cs:742・OnBattleStart の前)
            {
                int gPct = GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindRole
                         ? GameLoop.GateBoons.SupportDmgPct(GameLoop.GateBoons.RelicTier(s.cx.boon)) : 0;
                int supBlk = Chal.Active(ref s.chal) ? Chal.SupportFireBlock(s.chal.bufT) : AxDie.CardSupBlk(T);
                AxRole.BeginBattle(ref s, T, AxDie.SparkSupFlat(T), gPct, supBlk);
            }
            AxGold.BeginBattle(ref s, combatIndex, T);   // 段取り 5 (金)
            AxGeneric.BeginBattle(ref s, combatIndex, T);   // 第 3 波 (汎用): 剣先・[剣の舞] の数
            RestA.Begin(ref s, T);   // [rest-a] 〈審判の炎〉の罪・嵐の段と〈嵐〉 (--battles・--storm)
            AxDeck.BeginBattle(ref s, T);   // 第 4 波 (山札): 旗・戦闘の始めの 2 品 (〈組み置きの配線束〉〈整理された工具箱〉〈常設の作業台〉)
            AxDie.BeginBattle(ref s, T);    // [rest-c] 賽の種類・時計の常設 (Terminals.cs:88)・種火・山札 (:82)
            AxReroll.InitBattle(ref s, T);
            Tac.BattleStart(ref s, combatIndex, T, K);   // [F-tac] 戦術の消耗品 (RefSetCons と同じ所・〈行商人の見本箱〉の OnBattleStart の前)
            s.outPool = 1f;
            Fx.Fire(ref s, Fx.TBattleStart, 0, false, T);
            EnemyFx.BattleStart(ref s, PairFx.Flags(ref s, T, T[eb + TI.E_Flags]), T); RestA.EnemyStart(ref s);   // [rest-a] 敵の〈嵐〉   // [rest-a] 2 体目のパッシブも (同名は 1 回)   // 敵の OnBattleStart (CombatManager.cs:766) → 〈魔王の威圧〉の最大 HP −3 (:779)
            RestB.BattleStart(ref s, combatIndex, enemy, T);   // [rest-b] 5 層裏の OnBattleStart・レイピア
            Tac.AfterBattleStart(ref s, T);   // [F-tac] 〈行商人の見本箱〉が貸した戦術の消耗品
            VescaFx.BattleStart(ref s, T, eb);                   // 第 4 波: TenyoHeavy.Reset (ResetBossDown の newCombat)・〈回帰性真理〉の旗 (敵の OnBattleStart)
            AxRole.ApplyBattleStart(ref s, T, s.eBoss != 0, AxDie.SparkSupAmmo(T), Chal.Active(ref s.chal) ? Chal.SupportStartAmmo(s.chal.bufT) : AxDie.CardSupAmmo(T));
            CxFx.CombatStart(ref s, T);   // TimedEffectManager.OnCombatStart (CombatManager.cs:785)   // [F-cx]
            AxRole.CheckBattleStartKill(ref s, T);
            if (warp != 0 && s.done == 0) RestB.CombatStart(ref s, enemy, T);   // [rest-b] RunCombatWithItems の戦闘の頭 (大事な戦闘の強化・Super だけ)
        }

        /// <summary>1 ターン (CombatManager.ExecuteTurnMutualSteps → FinishTurnCommon)。 mode 0 = 本物の float の丸め・1 = patches の整数の式。
        /// term = 端子の流れ (基本でない札を持つ戦闘・第 3 波でここへまとめた): 山札の出し入れ・配線から OnWired まで (AxTerm.Wire)・〈激昂〉〈共鳴〉の別枠・〈鉤爪〉・
        /// 行動不能・〈後の先〉・FinishTerminalTurn だけが分かれる。 カーネルに定数で渡すので、 基本のカーネル (term = false) からは端子の分が落ちる。</summary>
        public static void Turn(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int policy, int lane, ArrayView<int> dbg, long dbgBase, bool term)
        {
            if (!TurnPreHead(ref s, ref enemy, T, K, mode, policy, term, out int eb, out int flags, out bool invincible, out bool berserkMul, out bool ignoresGuard, out int atkPenalty, out int playerDef, out int nd, out int d0, out int d1, out int d2, out int edie))
                return;
            if (policy != 0 && (T[TI.RerollOn] & 1) != 0)
            {
                s.rd0 = d0; s.rd1 = d1; s.rd2 = d2;
                AxReroll.Phase(ref s, enemy, T, K, mode, lane, dbg, term, nd, edie, ignoresGuard, berserkMul, playerDef);
                d0 = s.rd0; d1 = s.rd1; d2 = s.rd2;
            }
            TurnPreTail(ref s, T, K, mode, term, eb, flags, ignoresGuard, playerDef, nd, ref d0, ref d1, ref d2, edie, out int atk, out int atkPreDef);
            int attackDice = 0, blockDice = 0, chargeDice = 0, nh = 0, nT = 0, h0 = 0, h1 = 0, h2 = 0, h3 = 0, px0 = 0, px1 = 0, px2 = 0, px3 = 0, g0 = 0, g1 = 0, g2 = 0, g3 = 0;
            int h4 = 0, h5 = 0, h6 = 0, h7 = 0, h8 = 0, px4 = 0, px5 = 0, px6 = 0, px7 = 0, px8 = 0, g4 = 0, g5 = 0, g6 = 0, g7 = 0, g8 = 0;
            int cReb = 0, blockSum = 0, itemBlockAtWiring = 0, guardPct = 0;
            bool overclock = false, mantle = false;
            if (term)
            {
                s.gPairDie = (d0 == d1 || (nd >= 3 && (d0 == d2 || d1 == d2))) ? 1 : 0;
                AxTerm.Wire(ref s, enemy, T, K, lane, dbg, dbgBase, nd, d0, d1, d2, ref atk, ref atkPreDef, ignoresGuard, atkPenalty, berserkMul, out blockSum, out itemBlockAtWiring, out guardPct);
                attackDice = s.tw.atkDice; blockDice = s.tw.blkDice; chargeDice = s.tw.chgDice; nT = s.tw.nHit < 9 ? s.tw.nHit : 9; nh = s.tw.nHit - s.tw.nRbA; cReb = s.tw.nReb; overclock = s.tw.oc != 0;
                h0 = s.tw.hv0; h1 = s.tw.hv1; h2 = s.tw.hv2; h3 = s.tw.hv3; px0 = s.tw.hm0; px1 = s.tw.hm1; px2 = s.tw.hm2; px3 = s.tw.hm3; g0 = s.tw.hb0; g1 = s.tw.hb1; g2 = s.tw.hb2; g3 = s.tw.hb3;
                h4 = s.tw.hv4; h5 = s.tw.hv5; h6 = s.tw.hv6; h7 = s.tw.hv7; h8 = s.tw.hv8; px4 = s.tw.hm4; px5 = s.tw.hm5; px6 = s.tw.hm6; px7 = s.tw.hm7; px8 = s.tw.hm8; g4 = s.tw.hb4; g5 = s.tw.hb5; g6 = s.tw.hb6; g7 = s.tw.hb7; g8 = s.tw.hb8;
                if (nT > 0) h0 += s.tw.atkAdd - (h0 + (nT > 1 ? h1 : 0) + (nT > 2 ? h2 : 0) + (nT > 3 ? h3 : 0) + (nT > 4 ? h4 : 0) + (nT > 5 ? h5 : 0) + (nT > 6 ? h6 : 0) + (nT > 7 ? h7 : 0) + (nT > 8 ? h8 : 0));
            }
            else
            {
                TurnBasicWire(ref s, enemy, eb, T, K, policy, lane, dbg, dbgBase, nd, d0, d1, d2, ref atk, ref atkPreDef, ignoresGuard, atkPenalty, berserkMul, ref attackDice, ref blockDice, ref chargeDice, ref nh, ref nT, ref h0, ref h1, ref h2, ref h3, ref h4, ref h5, ref px0, ref px1, ref px2, ref px3, ref px4, ref px5, ref g0, ref g1, ref g2, ref g3, ref g4, ref g5, ref cReb, ref blockSum, ref itemBlockAtWiring, ref guardPct, ref overclock, ref mantle);
            }
            TurnPost(ref s, T, K, mode, term, eb, flags, invincible, berserkMul, ignoresGuard, atkPenalty, playerDef, atk, atkPreDef, attackDice, blockDice, chargeDice, nh, nT, h0, h1, h2, h3, h4, h5, h6, h7, h8, px0, px1, px2, px3, px4, px5, px6, px7, px8, g0, g1, g2, g3, g4, g5, g6, g7, g8, cReb, blockSum, itemBlockAtWiring, guardPct, overclock, mantle);
        }

        public static void TurnTermW(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int policy, int lane, ArrayView<int> dbg, long dbgBase,
                                     int runSlot, WireCtx wc)
        {
            if (!TurnPreHead(ref s, ref enemy, T, K, mode, policy, true, out int eb, out int flags, out bool invincible, out bool berserkMul, out bool ignoresGuard, out int atkPenalty, out int playerDef, out int nd, out int d0, out int d1, out int d2, out int edie))
                return;
            if (policy != 0 && (T[TI.RerollOn] & 1) != 0)
            {
                s.rd0 = d0; s.rd1 = d1; s.rd2 = d2;
                bool useWireRr = wc.mode != 0 && s.termOn != 0 && ((wc.scope & 1) == 0 || s.eBoss != 0) && (wc.scope & 8) != 0;
                if (useWireRr)
                    AxReroll.PhaseW(ref s, enemy, T, K, mode, lane, dbg, nd, edie, ignoresGuard, berserkMul, playerDef, runSlot, wc);
                else
                    AxReroll.Phase(ref s, enemy, T, K, mode, lane, dbg, true, nd, edie, ignoresGuard, berserkMul, playerDef);
                d0 = s.rd0; d1 = s.rd1; d2 = s.rd2;
            }
            TurnPreTail(ref s, T, K, mode, true, eb, flags, ignoresGuard, playerDef, nd, ref d0, ref d1, ref d2, edie, out int atk, out int atkPreDef);
            s.gPairDie = (d0 == d1 || (nd >= 3 && (d0 == d2 || d1 == d2))) ? 1 : 0;
            AxTerm.WireW(ref s, enemy, T, K, lane, dbg, dbgBase, nd, d0, d1, d2, ref atk, ref atkPreDef, ignoresGuard, atkPenalty, berserkMul, runSlot, wc, out int blockSum, out int itemBlockAtWiring, out int guardPct);
            int attackDice = s.tw.atkDice, blockDice = s.tw.blkDice, chargeDice = s.tw.chgDice, nT = s.tw.nHit < 9 ? s.tw.nHit : 9, nh = s.tw.nHit - s.tw.nRbA, cReb = s.tw.nReb;
            bool overclock = s.tw.oc != 0;
            int h0 = s.tw.hv0, h1 = s.tw.hv1, h2 = s.tw.hv2, h3 = s.tw.hv3, px0 = s.tw.hm0, px1 = s.tw.hm1, px2 = s.tw.hm2, px3 = s.tw.hm3, g0 = s.tw.hb0, g1 = s.tw.hb1, g2 = s.tw.hb2, g3 = s.tw.hb3;
            int h4 = s.tw.hv4, h5 = s.tw.hv5, h6 = s.tw.hv6, h7 = s.tw.hv7, h8 = s.tw.hv8, px4 = s.tw.hm4, px5 = s.tw.hm5, px6 = s.tw.hm6, px7 = s.tw.hm7, px8 = s.tw.hm8, g4 = s.tw.hb4, g5 = s.tw.hb5, g6 = s.tw.hb6, g7 = s.tw.hb7, g8 = s.tw.hb8;
            if (nT > 0) h0 += s.tw.atkAdd - (h0 + (nT > 1 ? h1 : 0) + (nT > 2 ? h2 : 0) + (nT > 3 ? h3 : 0) + (nT > 4 ? h4 : 0) + (nT > 5 ? h5 : 0) + (nT > 6 ? h6 : 0) + (nT > 7 ? h7 : 0) + (nT > 8 ? h8 : 0));
            TurnPost(ref s, T, K, mode, true, eb, flags, invincible, berserkMul, ignoresGuard, atkPenalty, playerDef, atk, atkPreDef, attackDice, blockDice, chargeDice, nh, nT, h0, h1, h2, h3, h4, h5, h6, h7, h8, px0, px1, px2, px3, px4, px5, px6, px7, px8, g0, g1, g2, g3, g4, g5, g6, g7, g8, cReb, blockSum, itemBlockAtWiring, guardPct, overclock, false);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static bool TurnPreHead(ref St s, ref int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int policy, bool term,
                            out int eb, out int flags, out bool invincible, out bool berserkMul, out bool ignoresGuard, out int atkPenalty, out int playerDef,
                            out int nd, out int d0, out int d1, out int d2, out int edie)
        {
            nd = 0; d0 = 0; d1 = 0; d2 = 0; edie = 0;
            enemy = s.eIdx;   // 第 4 波: ヴェスカの段の入れ替え (前のターンの終わりに変わる)
            eb = TI.EnemyBase + enemy * TI.EnemyStride;
            flags = PairFx.Flags(ref s, T, T[eb + TI.E_Flags]);   // [rest-a] 登録された敵のパッシブ = 2 体の和集合
            s.turnsRun++;
            s.lastCand = -1; s.lastRank = -1;
            if (policy != 0) { RestB.Toggle(ref s, T); RestB.BeforeTurn(ref s, s.eIdx, T); }   // [rest-b] RunCombatWithItems の毎ターンの頭 (レイピア・緊急回復・ExecuteTurn の前)
            // ── 0. ターンの始め: kw.resolving = 1 (Turn.cs:407) → PassiveSkillManager.BeginTurn → CombatContext.BeginNewTurn ──
            s.resolving = 1;
            RestB.PhaseA(ref s);   // [rest-b] BeginNewTurn の Phase A (〈痛覚遮断剤〉)
            if (!term) { s.ts.ign = 0; s.ts.dbl = 0; }   // [F-tac] TerminalBattleState.BeginTurn の ignoreCond・doubleAll (基本の道・端子の流れは AxTerm.Draw)
            s.turn++;
            s.inMirror = 0;
            s.atkPen = 0;
            s.mugaZero = 0;
            s.sAtk = 0;
            s.sPre = 0;
            AxRole.SupportBeginTurn(ref s);
            s.cbAtkCut = s.nbAtkCut; s.nbAtkCut = 0; s.cbTrap = s.nbTrap; s.nbTrap = 0; s.cbStun = s.nbStun; s.nbStun = 0;   // 役〈封じ・揃〉の行動不能 (EnemyStunKey)
            s.cbCurse = s.nbCurse; s.nbCurse = 0; s.cbRamp = s.nbRamp; s.nbRamp = 0; s.cbCounter = s.nbCounter; s.nbCounter = 0; s.decreeArmed = 0;   // 敵の専用キー (nextTurnBuffs → currentBuffs)
            s.fixedToPlayer = 0;                                                                                                                           // fixedDamageToPlayer [perTurn]
            // Phase B: perTurn の欄 (CombatContext.cs:1033-1105 のうち秘宝が書く物)
            s.itemBlock = s.nbBlock; s.nbBlock = 0;   // itemBlockBonus = 前のターンに積んだ roleBlockNext (CombatContext.cs:1094・役の軸の品)
            s.firstHitBonus = 0; s.pen = s.penBase; s.atkCut = 0f; s.healBlocked = 0; s.blockTurn = 0;   // playerArmorPen = 武器の貫通 (CombatContext.cs:1075)
            s.forceCrit = 0; s.rlFiredN = 0;                                // forceCritical (CombatContext.cs:1058)・firedRolesThisTurn (:1098)
            s.hitIdx = 0; s.hitCount = 0; s.hitFinal = 0; s.hitIgnoreDef = 0;
            s.dicePct = 0f; s.penNegate = 0;                                // attackDicePct・enemyArmorPenNegate (CombatContext.cs:1076・1102)
            s.atkBonus = 0; s.eAtkRed = 0; s.outPool = 1f; s.flatCut = 0;   // mutualAttackBonus・mutualEnemyAttackReduction・outgoingDamageMultiplier・playerFlatDamageReduction
            s.pTickFixed = 0; s.pTickTurnDmg = 0; s.pTickDoubled = 0; s.kAtkCards = 0; s.shAbsAtk = 0; s.kRefl = 0; AxCharge.BeginTurn(ref s);    // fixedDamageToEnemy・shieldAbsorbedAttackThisTurn・充電の支払いの数え
            s.defAdd = 0; AxCrit.BeginTurn(ref s, T);                      // playerDefense = playerDefenseBase・会心率・会心倍率・撃ごとの会心の欄 (CombatContext.cs:1058-1073)
            CxFx.GateBeginNewTurn(ref s);
            AxReroll.BeginTurn(ref s);   // 第 4 波: rerollsThisTurn (CombatContext.cs:1042)・無料の振り直しと〈賽振り台〉の値引き (nextTurnBuffs → currentBuffs)
            s.termMul = 1f;   // _termDamageMul (端子の札と役の品の 6d・配線で書き直す)。 EnemyStunKey と forceCritical は上の行 (役と端子で 1 つの欄)
            s.vBleedHit = 0; s.vBite = 0; s.vExec = 0; s.vAwl = 0; s.vRod = 0;   // 第 4 波: ヴェスカの perTurn (CombatContext.cs:1049-1054)
            s.vTurnStartFired = 0; s.vDodgeChk = 0; s.vDodged = 0;
            atkPenalty = 0; berserkMul = false; ignoresGuard = false;
            playerDef = T[TI.PlayerDefBase] + s.defW;   // playerDefenseBase (武器の防御込み・CombatManager.cs:676)
            // Phase C: 出血の減衰 (OnBleedDecay) → 敵パッシブ停止 → シールドの減衰 (OnShieldDecay)
            AxBleed.Decay(ref s, T);
            if (s.epDisabled > 0) s.epDisabled--;
            AxShield.Decay(ref s, T);
            AxPoison.Tick(ref s, T);                      // PassiveSkillManager.BeginTurn の TickStatuses (BeginNewTurn の後・OnTurnStart の前)
            Fx.Fire(ref s, Fx.TTurnStart, 0, false, T);   // PassiveSkillManager.BeginTurn の FireTrigger(OnTurnStart)
            CxFx.GateTurnStart(ref s, T);
            // LethalParry.BeginTurn
            invincible = false;
            if (s.pendingDesperate != 0) { s.pendingDesperate = 0; s.desperateNow = s.parrySucc > 1 ? s.parrySucc : 1; } else s.desperateNow = 0;
            RestB.Release(ref s);   // [rest-b] ApplyRapierRelease (Turn.cs:410)
            BossFx.BeginTurn(ref s, T, eb);   // 第 3 波: BeginBossDownTurn (Turn.cs:411・周期の HP の割合・待ちのダウン・強めたダウン・預かった混乱)
            AxDie.BeginTurn(ref s);   // [rest-c] 残り火の持ち越し (TerminalBattleState.BeginTurn・TerminalCards.cs:247)
            // DrawTerminalHand → TerminalDeckState.DrawTurn (手札の規則 Pick・残す印なし = 手札は全部捨て札へ)。 端子の流れは常設・多く引く・〈有効活用〉・〈柔軟な戦略〉つき (AxTerm.Draw)
            if (term)
            {
                AxTerm.Draw(ref s, T, K);
                if (GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindDeck)
                {
                    int perms = AxTerm.PN(s.perm);
                    if (perms > 0) { int add = perms * GameLoop.GateBoons.DeckPermAdd(GameLoop.GateBoons.RelicTier(s.cx.boon)); s.atkBonus += add; s.itemBlock += add; }
                }
            }
            else
            {
                // 第 4 波: SplitHand (手札の規則 Pick・残す印なし): 前のターンに止まっていた札 (ヴェスカ〈停滞する時間〉) は手札に残す。 残す札は名前で手札から最初の 1 枚を抜く (捨てる順は本物と同じ)
                uint prevStop = s.vStop; s.vStop = 0;
                Pk keep = default, rest = s.hand;
                if (prevStop != 0)
                    for (int i = 0; i < Cnt(s.hand); i++)
                    {
                        if (((prevStop >> i) & 1) == 0) continue;
                        int c = Get(s.hand, i);
                        keep = Push(keep, c);
                        for (int q = 0; q < Cnt(rest); q++) if (Get(rest, q) == c) { rest = AxTerm.PRemoveAt(rest, q); break; }
                    }
                AxDie.LinkTake(ref s, ref rest, ref keep);   // [rest-c] 繋ぎの賽の印 (SplitHand の marks・止まった札の後)
                for (int i = 0; i < Cnt(rest); i++) s.discard = Push(s.discard, Get(rest, i));
                s.hand = keep;
                int stopThr = VescaFx.StopThr(ref s, T, eb);   // 引いた札 1 枚ごとに止める ("vesca.stagnant"・連番なし・天与の指輪の次のターンは全部)
                int pursuitH = Chal.Active(ref s.chal) && s.bActive != 0 ? Chal.PursuitHand(s.chal.bufT) : 0;
                int hsize = CombatSystem.TerminalCards.HandSize + AxDie.TakeExtra(ref s) + pursuitH;   // [rest-c] + 種火・山札の 1 ターン目 (extraDrawNext) + 挑戦カード〈追い打ち〉
                int forceLeft = Chal.Active(ref s.chal) ? Chal.ClogStops(s.chal.debT, s.chal.sinMeta, s.turn) : 0;
                for (int g = 0; g < 64 && Cnt(s.hand) < hsize; g++)
                {
                    if (Cnt(s.draw) == 0)
                    {
                        if (Cnt(s.discard) == 0) break;
                        s.draw = ShufflePile(s.discard, ref s, K); s.discard = default;   // [rest-d]
                    }
                    int n = Cnt(s.draw);
                    int c = Get(s.draw, n - 1);
                    s.draw = AxTerm.PRemoveAt(s.draw, n - 1);
                    bool stopped = stopThr > 0 && (int)(Draw(s.salt, K[TI.K_Stop], s.cStop++) >> 40) < stopThr;
                    if (stopped) { s.vStop |= 1u << Cnt(s.hand); if (s.tRing >= 0 && s.turn == s.tRing) s.vFired2 |= VescaFx.F2RingStop; else s.vFired |= VescaFx.ST; }
                    else if (forceLeft > 0) { forceLeft--; s.vStop |= 1u << Cnt(s.hand); }
                    s.hand = Push(s.hand, c);
                }
            }
            // 刻限 (Turn.cs: kHardTurnCap = 300)
            if (s.turn > 300) { s.php = 0; s.done = 1; s.desperateNow = 0; s.pendingDesperate = 0; BossFx.EndBattle(ref s); Tac.BattleEnd(ref s); /* [F-tac] */ RestB.BattleEnd(ref s); return false; }   // [rest-b]
            // ── 敵の OnTurnStart (FireEnemyTrigger: 敵パッシブ停止中は鳴らない・登録順 = enemies.json の順 → 〈狂暴化〉) ──
            int hpBeforeTsEnemy = s.php;
            if (s.epDisabled <= 0)
            {
                EnemyFx.TurnStart(ref s, flags, ref atkPenalty, T, K);   // 〈不死者〉〈再生〉〈罠師〉〈呪縛〉〈精鋭レイス〉〈夜の王〉〈死の宣告〉〈13番目の宣告〉
                BossFx.TurnStart(ref s, T, eb);                          // 第 3 波: ボスのパッシブ (〈鏡映の応答〉の反射・〈灰の再生〉〈憤怒の残滓〉〈焦土契約〉〈烈炎〉)
                RestB.TurnStart(ref s);   // [rest-b]
                VescaFx.TurnStart(ref s, T, K, eb, ref atkPenalty);      // 第 4 波: ヴェスカ (〈回帰性真理〉→〈遺物学者〉(天与)→〈裂け目〉・ヴェスカは上の 2 つを持たない)
                if (s.turn > ItemSystem.PassiveSkills.Effects.Berserk.EnrageTurn)
                {
                    s.healBlocked = 1; berserkMul = true; ignoresGuard = true;
                    int want = ItemSystem.PassiveSkills.Effects.Berserk.AttackBonusAt(s.turn);
                    if (want > s.berserkHad) { s.eBonus += want - s.berserkHad; s.berserkHad = want; }
                }
            }
            s.vTurnStartFired = 1;
            if (hpBeforeTsEnemy > 0 && s.php <= 0) AxHeat.AshenSave(ref s, T);
            RestB.CheckOath(ref s);
            AxShield.CheckBeat(ref s, T);
            s.ehpCtx = s.ehp;   // SyncHPFromContext (Turn.cs:727・敵の OnTurnStart の後)。 撃の輪の中の ctx.enemyCurrentHP はこの値のまま (第 3 波・〈処刑〉)
            // ApplyGuardCycle (Turn.cs 末尾)
            int gp = T[eb + TI.E_GuardPeriod];
            if (gp > 0)
            {
                if (s.guardDelta != 0) { s.enemyDef -= s.guardDelta; if (s.enemyDef < 0) s.enemyDef = 0; }
                int delta = 0;
                if (s.turn > 0 && s.turn % gp == 0) delta = T[eb + TI.E_GuardDef];
                else if (s.turn > 1 && (s.turn - 1) % gp == 0) delta = -s.enemyDef;
                s.enemyDef += delta; if (s.enemyDef < 0) s.enemyDef = 0;
                s.guardDelta = delta;
            }
            s.atkPen = atkPenalty;   // [M8] 敵 OnTurnStart の playerAttackPowerPenalty を援護の武器素攻撃力へ同期
            if (AxRole.ApplyTurnStart(ref s, T, ref enemy, ref eb, ref flags)) return false;   // [H1] ApplyGuardCycle 直後・敵予告生成前
            s.ehpCtx = s.ehp;
            if (s.fmEnemyHeal > 0 && s.ehp > 0) { int fh = EnemyFx.Wedge(ref s, s.emax - s.ehp < s.fmEnemyHeal ? s.emax - s.ehp : s.fmEnemyHeal); if (fh > 0) { s.ehp += fh; s.ehpCtx = s.ehp; } }   // [F-cmb] 層の修飾の敵の毎ターン回復 (Turn.cs:492・ApplyGuardCycle の後)
            // ── 1. 敵の出目 (EnemyData.RollAttack: キー "enemy.atkRoll." + id・連番 = ターン × 100) ──
            //   extraDice (〈夜の王〉〈精鋭レイス〉の OnTurnStart・読んだら 0・Turn.cs:524): 引く回数 = max(0, 1 + extra)・連番の slot = 引いた順
            CxFx.FloorHeal(ref s);   // 層のデバフの敵の回復 (Turn.cs:491・ApplyGuardCycle の後)   // [F-cx]
            if (Chal.Active(ref s.chal) && s.ehp > 0 && s.ehp < s.emax)
            {
                float regen = Chal.RegenPct(s.chal.debT);
                if (regen > 0f)
                {
                    int amt = FX.RoundEven(FX.Div(FX.Mul((float)s.emax, regen), 100f));
                    if (amt < 1) amt = 1;
                    int room = s.emax - s.ehp;
                    int h = EnemyFx.Wedge(ref s, amt < room ? amt : room);
                    if (h > 0) { s.ehp += h; s.ehpCtx = s.ehp; }
                }
            }
            int lo = T[eb + TI.E_RollLo], hi = T[eb + TI.E_RollHi];
            s.ehpMirror = s.ehp; s.inMirror = 1;   // primaryHpBeforeDamage = enemyHP; _inPrimaryMirrorWindow = true (Turn.cs:692-693)
            edie = 0; int nDraw = 1 + s.eExtra; s.eExtra = 0;
            s.eMaxDie = 0;   // [rest-c] _enemyDiceNow の最大 (夜番の env.enemyMaxDie)
            for (int i = 0; i < nDraw && i < 8; i++) { int ev = Range(lo, hi + 1, Draw(s.salt, K[TI.K_EnemyAtk + enemy], EnemyRngIdx(s.combatSeq, s.turn, i))); edie += ev; if (ev > s.eMaxDie) s.eMaxDie = ev; }   // [rest-c]
            // ── 3. 自分の出目 (RollDice: 面の添字を "combat.dieFace"・連番 RngIdx(30 + i)) ──
            nd = s.nd; int fc = CombatBridge.FaceN(ref s, T);   // [F-cmb2] 賽の面   // 出目の数 = 武器 (GatherPlayerCombatStats)
            d0 = 0; d1 = 0; d2 = 0;
            s.chal.slothPack = 0UL;
            int slCut = Chal.Active(ref s.chal) ? Chal.SinSlothDieCut(s.chal.sinMeta) : 0;
            for (int i = 0; i < nd; i++)
            {
                int v = CombatBridge.Face(ref s, T, Range(0, fc, Draw(s.salt, K[TI.K_DieFace], RngIdx(s.combatSeq, s.turn, 30 + i))));   // [F-cmb2]
                if (slCut > 0) v = Chal.ApplySlothCut(ref s.chal.slothPack, i, v, slCut);
                if (term && s.ts.foundry > 0) { v += s.ts.foundry; if (slCut > 0) Chal.AddSlothFoundry(ref s.chal.slothPack, i, s.ts.foundry); }   // 端子〈打ち直し〉: この戦闘中の出目 +N (FoundryBonusKey・Turn.cs:552-557)
                if (i == 0) d0 = v; else if (i == 1) d1 = v; else d2 = v;
            }
            { int ri = VescaFx.RodPick(ref s, T, K, nd, out int mf); s.vRodDie = ri; if (ri == 0) d0 = mf; else if (ri == 1) d1 = mf; else if (ri == 2) d2 = mf; if (ri >= 0 && slCut > 0) Chal.ClearSloth(ref s.chal.slothPack, ri); }   // 第 4 波: 〈落雷の避雷針〉(Turn.cs:580・振り直しの前)
            // 25777fdd: OnPreRoll (振り直しの判断の直前・プレイヤー → 敵の順・予告を動かす効果 9 つ)
            Fx.Fire(ref s, Fx.TPreRoll, 0, false, T);
            int eTurnBonus = 0;
            if (s.epDisabled <= 0) eTurnBonus = EnemyFx.PreRoll(ref s, flags) + BossFx.PreRoll(ref s, T, eb) + RestB.PreRoll(ref s);
            int eTotal = edie + s.eBonus;
            eTotal = eTurnBonus < 0 ? (eTotal + eTurnBonus > 0 ? eTotal + eTurnBonus : 0) : eTotal + eTurnBonus;
            s.eTotal = eTotal; s.eDiceSum = edie;
            return true;
        }

        /// <summary>CombatManager.EnemyAttackTelegraphValue (25777fdd): 振り直しの判断の予告と配線の予告の共通式。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public static int TelegraphAtk(ref St s, ArrayView<int> T, int eb, int escTurn, int eTotal, int mode, bool ignoresGuard, int playerDef, out int atkPreDef)
        {
            int atk = EnemyFx.AttackValue(ref s, T, eb, escTurn, eTotal, s.turn, mode, BossFx.HeavyBits(ref s, T, eb, s.turn), s.rwOff);
            // 敵の攻撃 −N (mutualEnemyAttackReduction・〈水揚げの麻痺瓶〉〈口縫いの毒糸〉)
            atk = atk - s.eAtkRed > 0 ? atk - s.eAtkRed : 0;
            // 役〈封じ・対〉(前のターン): Mathf.RoundToInt(atk × (1 − 40/100))
            if (s.cbAtkCut > 0)
            {
                atk = mode == 0 ? SoftF.MulRound((uint)T[TI.RoleCutBits], atk) : PctRound(atk, 100 - T[TI.RoleCutPct]);
                if (atk < 0) atk = 0;
            }
            // 軸の品の敵の攻撃の割合減 (〈凝血の小瓶〉〈口縫いの毒糸〉)
            if (s.atkCut > 0f)
            {
                atk = FX.RoundEven(FX.Mul((float)atk, FX.Sub(1f, s.atkCut < 1f ? s.atkCut : 1f)));
                if (atk < 0) atk = 0;
            }
            atkPreDef = atk;
            // プレイヤーの防御 (ApplyPlayerDefense → DefenseFormula.Apply)
            if (!ignoresGuard && atk > 0)
            {
                int pen = T[eb + TI.E_Pen] + s.sgPen - s.penNegate;
                int eff = playerDef + s.defAdd - (pen > 0 ? pen : 0); if (eff < 0) eff = 0;
                atk = DefApply(atk, eff);
            }
            return atk;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static void TurnPreTail(ref St s, ArrayView<int> T, ArrayView<ulong> K, int mode, bool term,
                                int eb, int flags, bool ignoresGuard, int playerDef,
                                int nd, ref int d0, ref int d1, ref int d2, int edie, out int atk, out int atkPreDef)
        {
            s.pd0 = d0; s.pd1 = d1; s.pd2 = d2; s.pdOn = 1;   // ctx.playerDice = playerDice (Turn.cs:612・次のターンの振り直しの判断が読む)
            { int fnd = term ? s.ts.foundry : 0; int r0 = Chal.RoleDie(s.chal.slothPack, 0, d0), r1 = Chal.RoleDie(s.chal.slothPack, 1, d1), r2 = Chal.RoleDie(s.chal.slothPack, 2, d2); s.wN0 = r0 - (s.vRodDie == 0 ? 0 : fnd); s.wN1 = r1 - (s.vRodDie == 1 ? 0 : fnd); s.wN2 = r2 - (s.vRodDie == 2 ? 0 : fnd); }   // 止まった面 (NativeDice・〈避雷針〉で変えた目は出目のまま・怠惰復元)
            CxFx.OnRoll(ref s, nd, ref d0, ref d1, ref d2); s.pd0 = d0; s.pd1 = d1; s.pd2 = d2;   // TimedEffectManager.OnRoll (Turn.cs:615・止まった面の後)   // [F-cx]
            s.wRolled = nd < 2 || d0 > d1 ? d0 : d1; if (nd > 2 && d2 > s.wRolled) s.wRolled = d2;   // 〈画竜点睛〉の RolledMax (このターン振った目の最大 = 振り直しの後の ctx.playerDice)
            // ProcessPostRoll → FireTrigger(OnPostRoll) (Turn.cs:623)
            Fx.Fire(ref s, Fx.TPostRoll, 0, false, T);
            AxRole.Decide(ref s, nd, d0, d1, d2);   // このターンに立つ役 (Resolve の 5 の頭・TerminalCards.RoleOf)
            s.pTotal = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
            // ── 2. 予告: EnemyAttackTelegraphValue ──
            int escTurn = s.turn - s.escDelay; if (escTurn < 1) escTurn = 1;
            int escSt = StageOf(ref s, escTurn, T); if (escSt > s.escMaxSt) s.escMaxSt = escSt;   // [F-run] NoteEscalationForInstability (Mechanics.cs:676・Escalation.StageOf は StageOffset を引かない)
            atk = TelegraphAtk(ref s, T, eb, escTurn, s.eTotal, mode, ignoresGuard, playerDef, out atkPreDef);
            PairFx.Telegraph(ref s, T, K, escTurn, mode, playerDef);   // [rest-a] 2 体目の予告 (Turn.cs:653-664・ダウンで 0)
            s.chal.twinAtk = 0; s.chal.twinRaw = 0;
            if (Chal.Active(ref s.chal) && s.sAtk == 0 && !PairFx.Alive(ref s) && atk > 0)
            {
                float twin = Chal.TwinPct(s.chal.debT);
                if (twin > 0f)
                {
                    int tp = FX.RoundEven(FX.Div(FX.Mul((float)atkPreDef, twin), 100f));
                    int ta = FX.RoundEven(FX.Div(FX.Mul((float)atk, twin), 100f));
                    if (ta > 0) { s.sPre = tp; s.sAtk = ta; s.chal.twinAtk = 1; }
                }
            }
            if (s.bDown != 0) { atk = 0; atkPreDef = 0; s.sAtk = 0; s.sPre = 0; s.chal.twinAtk = 0; }   // 第 3 波: ボスのダウンのターンは攻撃しない (予告も 0・Turn.cs:681)
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        static void TurnBasicWire(ref St s, int enemy, int eb, ArrayView<int> T, ArrayView<ulong> K, int policy, int lane, ArrayView<int> dbg, long dbgBase,
                                  int nd, int d0, int d1, int d2, ref int atk, ref int atkPreDef, bool ignoresGuard, int atkPenalty, bool berserkMul,
                                  ref int attackDice, ref int blockDice, ref int chargeDice, ref int nh, ref int nT,
                                  ref int h0, ref int h1, ref int h2, ref int h3, ref int h4, ref int h5,
                                  ref int px0, ref int px1, ref int px2, ref int px3, ref int px4, ref int px5,
                                  ref int g0, ref int g1, ref int g2, ref int g3, ref int g4, ref int g5,
                                  ref int cReb, ref int blockSum, ref int itemBlockAtWiring, ref int guardPct, ref bool overclock, ref bool mantle)
        {
            {
            int m = Cnt(s.hand);
            uint kinds = 0, caps = 0, used = 0;
            for (int i = 0; i < m; i++) { int c = Get(s.hand, i); kinds |= (uint)T[TI.CardKind + c] << (4 * i); caps |= (((s.vStop >> i) & 1) != 0 ? 0u : (uint)T[TI.CardCap + c]) << (4 * i); }   // 第 4 波: 止まった札は挿せない (容量 0・TerminalCards.cs:913・Enumerate)
            int sl0 = -1, sl1 = -1, sl2 = -1;
            int ehpEnv = s.ehp;   // [F-tac] 本体の Resolve の env.enemyHp は方策の前 (TerminalEnvNow・〈瞬光ランタン〉の後の HP は見ない・〈鋸刃の山刀〉)
            if (policy == 0)
            {
                int wiredLeft = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
                if (wiredLeft <= 0) wiredLeft = nd;
                for (int i = 0; i < nd; i++)
                {
                    int sl = wiredLeft > 0 ? SimPolicy.Pick(kinds, caps, m, ref used) : -1;
                    if (sl >= 0) wiredLeft--;
                    if (i == 0) sl0 = sl; else if (i == 1) sl1 = sl; else sl2 = sl;
                }
            }
            else
            {
                // 段取り 3: 本物の Super の配線 (AutoRunner.DeckWiringPlanPolicy → ChooseDeckWiring)。 ワープの 32 本で数え上げる
                AxCrit.DiagBot(ref s, T);   // [診断] 〈寸鉄〉の BOT の見積もりの網羅
                int blkCap0 = 0;
                for (int bi = 0; bi < m; bi++) { int bk = (int)((kinds >> (4 * bi)) & 15); if (bk == 1 || bk == 2) { int bc = (int)((caps >> (4 * bi)) & 15); if (((s.vStop >> bi) & 1) == 0) blkCap0 += bc > 0 ? bc : 1; } }
                RestB.Prepare(ref s, atk + s.sAtk /* [rest-a] + tele.secondaryAttackValue (Combat.cs:210) */, nd, d0, d1, d2, blkCap0, ignoresGuard, T);   // [rest-b] PrepareSuperTurn (配線の方策の頭・Terminals.cs:1321)
                ulong tb0 = s.tmOn != 0 ? GTimer.Now() : 0;   // [計測]
                if (Tac.Turn(ref s, enemy, T, K, lane, dbg, false, nd, d0, d1, d2, atk, ignoresGuard, atkPenalty, berserkMul) || Cnt(s.hand) != m)   // [F-tac] UseTacticsThisTurn (Terminals.cs:1322・場が変わったら読み直す)
                { m = Cnt(s.hand); kinds = 0; caps = 0; for (int i = 0; i < m; i++) { int c = Get(s.hand, i); kinds |= (uint)T[TI.CardKind + c] << (4 * i); caps |= (((s.vStop >> i) & 1) != 0 ? 0u : (uint)T[TI.CardCap + c]) << (4 * i); } }   // [F-tac]
                int pick = SuperWire.Choose(T, enemy, s.turn, kinds, caps, m, nd, d0, d1, d2, atk, s.enemyDef, ignoresGuard, atkPenalty, berserkMul,
                                            s.php, s.ehp, s.charge, s.bf, s.bleed, s.emax, lane, dbg, dbgBase, ref s, out int pickCode, out _);
                if (s.tmOn != 0 && lane == 0) s.tBot += GTimer.Now() - tb0;   // [計測]
                SuperWire.SlotsOfCode(pickCode, m, nd, out sl0, out sl1, out sl2);
                s.lastCand = pick;
            }
            if (s.contre != 0) RestB.NoAttack(kinds, ref sl0, ref sl1, ref sl2);   // [rest-b] コントラタック中は攻撃の端子に挿せない
            if (s.prevHpLoss <= 0)
            {
                if (sl0 >= 0 && ((kinds >> (4 * sl0)) & 15) == 2) sl0 = -1;
                if (nd > 1 && sl1 >= 0 && ((kinds >> (4 * sl1)) & 15) == 2) sl1 = -1;
                if (nd > 2 && sl2 >= 0 && ((kinds >> (4 * sl2)) & 15) == 2) sl2 = -1;
            }
            // 連なりの賽 (TerminalCards.cs:999): 連番のターンは挿した端子の効果が 2 回 (撃の量・ブロック・充電が 2 倍・挿した目の和 sums と目の数は 1 回分・再起動は 1 回分の量で 1 回)
            bool dblr = AxRole.Doubler(ref s, nd, d0, d1, d2);
            if (dblr) s.dieN++;   // [rest-c] [診断] 連なりの賽の倍化のターン
            if (s.ts.dbl != 0) dblr = true;   // [F-tac] 〈倍化の共鳴玉〉の doubleAll (TerminalCards.cs:1003)
            // 攻撃の端子を場の順に (撃 1 つ = 端子 1 枚): 挿した目の和・最小・最大
            int blockAdd = 0, chargeAdd = 0, supDice = 0, supTerms = 0, faHeal = 0, r0 = 0, r1 = 0, r2 = 0, hs0 = -1, hs1 = -1, hs2 = -1;
            int atkMax = 0, blockTerms = 0;   // MutualKeys.AttackDiceMax・TerminalOutcome.blockTerminals (再起動は 5c の後で足す)
            int mn0 = 0, mx0 = 0, mn1 = 0, mx1 = 0, mn2 = 0, mx2 = 0, otherDice = 0;
            ulong sums = 0;   // 端子ごとの挿した目の和 (8 bit ずつ・5c の再起動が読む)
            bool heavyDie = s.dieK == AxDie.K_Heavy && BossFx.IsHeavy(ref s, T, s.bEb, s.turn);
            bool heavyDieHit = false;
            int atkPips = 0;
            for (int sIdx = 0; sIdx < m; sIdx++)
            {
                int sum = 0, num = 0, mn = 0x7FFFFFFF, mx = 0;
                if (sl0 == sIdx) { sum += d0; num++; if (d0 < mn) mn = d0; if (d0 > mx) mx = d0; }
                if (nd > 1 && sl1 == sIdx) { sum += d1; num++; if (d1 < mn) mn = d1; if (d1 > mx) mx = d1; }
                if (nd > 2 && sl2 == sIdx) { sum += d2; num++; if (d2 < mn) mn = d2; if (d2 > mx) mx = d2; }
                if (num == 0) continue;
                int k = (int)((kinds >> (4 * sIdx)) & 15);
                int rawSum = sum; sum = CxFx.SlotSum(ref s, k, sIdx, nd, sl0, sl1, sl2, d0, d1, d2, sum);   // 〈使命感〉〈罪悪感〉(TerminalCards.cs:1027)   // [F-cx]
                int rawAfterCut = sum;
                if (heavyDie && (k == 0 || k == 1)) { sum *= 2; heavyDieHit = true; }
                sums |= (ulong)(uint)sum << (8 * sIdx);
                if (k == 0)
                {
                    attackDice += num; atkPips += rawAfterCut; if (mx > atkMax) atkMax = mx;
                    if (nh == 0) { r0 = sum; hs0 = sIdx; mn0 = mn; mx0 = mx; } else if (nh == 1) { r1 = sum; hs1 = sIdx; mn1 = mn; mx1 = mx; } else { r2 = sum; hs2 = sIdx; mn2 = mn; mx2 = mx; }
                    nh++;
                }
                else if (k == 1) { blockAdd += sum; blockDice += num; blockTerms++; }
                else if (k == 2)
                {
                    supDice += num; supTerms++;
                    if (s.prevHpLoss > 0 && sum > 0)
                    {
                        int pct = sum * CombatSystem.TerminalCards.FirstAidBasicPct;
                        if (pct > 100) pct = 100;
                        int h = (s.prevHpLoss * pct + 50) / 100;
                        if (h < 1) h = 1;
                        if (h > s.prevHpLoss) h = s.prevHpLoss;
                        int times = dblr ? 2 : 1;
                        for (int t = 0; t < times; t++)
                        {
                            int can = s.prevHpLoss - faHeal;
                            if (can < 0) can = 0;
                            int add = h < can ? h : can;
                            faHeal += add;
                        }
                    }
                }
                if (k != 0) otherDice += rawSum;   // 〈無我無心〉: 攻撃でない端子に挿した目の和 (kindOfDie ≠ 攻撃・なし)   // [F-cx]
            }
            if (heavyDieHit) s.dieN++;
            if (dblr) { r0 *= 2; r1 *= 2; r2 *= 2; blockAdd *= 2; chargeAdd *= 2; }
            s.wOther = otherDice;
            // 5c 充電のコアアクション (TerminalCards.cs:1074-1141): 本物は 5a の並べ替えの後だが、 対象 (Best) は場の添字で選ぶので先に解いても同じ。 再起動の撃は並べた撃の後ろに付く
            AxCharge.Resolve5c(s.cf, policy != 0, s.charge, AxCharge.Cap(ref s), AxCharge.TunerLeft(ref s), s.chgForkCost, s.chgSpends, atk, kinds, sums, m, blockAdd, nh, dblr ? 2 : 1,
                               out int cPays, out int cp0, out int cp1, out int cp2, out _, out cReb, out int nRbA, out int rbA0, out int rbA1, out int rbA2, out int rbS0, out int rbS1, out int rbS2,   // [rest-d]
                               out int cBlockX, out int cFlat, out overclock, out uint cFired, s.chal.bufT);   // [rest-d]
            blockAdd += cBlockX;
            s.fired4 |= cFired;   // [診断] 帯 128〜159 の旗の品 (番号 & 31 のビット)
            // 撃の順 (BotPlugRank・Terminals.cs:1353-1368 → 本体 Resolve の 5a SortHitsByPlug): 場の順で解いた撃 (5f の攻撃 +N 込み) の大きい順・同じなら場の順 (安定)。
            //   撃 (再起動の撃を含む) が 2 つ以上なら順を返す (再起動の撃は数えない・後ろに付く再起動の撃は前の撃の 5f の値を変えない)。 SimPolicy (policy 0) は撃の順を渡さないので場の順のまま
            int o0 = 0, o1 = 1, o2 = 2;
            if (policy != 0 && nh + nRbA >= 2)
            {
                if (nh >= 2)
                {
                    AxBleed.Hits5f(s.bf, s.bleed, s.ehp, s.emax, nh, nh, mn0, mx0, mn1, mx1, mn2, mx2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, out int ba0, out int ba1, out int ba2, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _);   // [rest-d]
                    int k0 = r0 + ba0, k1 = r1 + ba1, k2 = r2 + ba2;
                    if (k1 > k0) { o0 = 1; o1 = 0; }
                    if (nh > 2)
                    {
                        int kA = o0 == 0 ? k0 : k1, kB = o1 == 0 ? k0 : k1;
                        if (k2 > kA) { o2 = o1; o1 = o0; o0 = 2; }
                        else if (k2 > kB) { o2 = o1; o1 = 2; }
                    }
                }
                int rank = 0;
                for (int i = 0; i < nd; i++)
                {
                    int sl = i == 0 ? sl0 : i == 1 ? sl1 : sl2;
                    int r = 15;
                    for (int q = 0; q < nh; q++) { int oq = q == 0 ? o0 : q == 1 ? o1 : o2; int hq = oq == 0 ? hs0 : oq == 1 ? hs1 : hs2; if (sl >= 0 && sl == hq) r = q; }
                    rank |= r << (4 * i);
                }
                s.lastRank = rank;
            }
            // 撃の順に並べた撃の和と挿した目 (5a の後)。 再起動の撃 (攻撃の端子をもう 1 回・挿した目の和のまま・元の端子の挿した目で 5f を見る) を後ろへ。
            //   撃は 4 つまで (初めの山札の攻撃の札 2 枚 + 再起動 2・SimTables の見張り)
            h0 = o0 == 0 ? r0 : o0 == 1 ? r1 : r2; h1 = o1 == 0 ? r0 : o1 == 1 ? r1 : r2; h2 = o2 == 0 ? r0 : o2 == 1 ? r1 : r2; h3 = 0;
            int pm0 = o0 == 0 ? mn0 : o0 == 1 ? mn1 : mn2; px0 = o0 == 0 ? mx0 : o0 == 1 ? mx1 : mx2;
            int pm1 = o1 == 0 ? mn0 : o1 == 1 ? mn1 : mn2; px1 = o1 == 0 ? mx0 : o1 == 1 ? mx1 : mx2;
            int pm2 = o2 == 0 ? mn0 : o2 == 1 ? mn1 : mn2; px2 = o2 == 0 ? mx0 : o2 == 1 ? mx1 : mx2; int pm3 = 0; px3 = 0; int pm4 = 0, pm5 = 0; h4 = 0; h5 = 0; px4 = 0; px5 = 0;   // [rest-d]
            nT = nh;
            for (int q = 0; q < nRbA; q++)
            {
                int v = q == 0 ? rbA0 : q == 1 ? rbA1 : rbA2, rs = q == 0 ? rbS0 : q == 1 ? rbS1 : rbS2;   // [rest-d]
                int rmn = rs == hs0 ? mn0 : rs == hs1 ? mn1 : mn2, rmx = rs == hs0 ? mx0 : rs == hs1 ? mx1 : mx2;
                if (nT == 0) { h0 = v; pm0 = rmn; px0 = rmx; } else if (nT == 1) { h1 = v; pm1 = rmn; px1 = rmx; } else if (nT == 2) { h2 = v; pm2 = rmn; px2 = rmx; } else if (nT == 3) { h3 = v; pm3 = rmn; px3 = rmx; } else if (nT == 4) { h4 = v; pm4 = rmn; px4 = rmx; } else { h5 = v; pm5 = rmn; px5 = rmx; }   // [rest-d]
                nT++;
            }
            // 5d (毒の品・挿した目の最大は場の順のまま・〈緑染みの小刀〉は再起動の撃も数える)
            AxPoison.Hits5d(s.pf, s.poison, nh, nT, attackDice, blockDice, mx0, mx1, mx2, out int pg, out int ph, out int pb, out mantle, out bool pign);
            blockAdd += pb;
            if (s.pf != 0)
            {
                const int sf = CombatSystem.PoisonCore.SerpentFace;   // [診断] 旗の品の網羅
                if ((s.pf & 1) != 0 && nh > 0) Fx.Mark(ref s, AxPoison.Knife);
                if ((s.pf & 2) != 0 && (mx0 >= sf && nh > 0 || mx1 >= sf && nh > 1 || mx2 >= sf && nh > 2)) Fx.Mark(ref s, AxPoison.Serpent);
                if (ph > 0) Fx.Mark(ref s, AxPoison.Taster);
                if (pb > 0) Fx.Mark(ref s, AxPoison.Thorn);
            }
            // 5f (撃ごとの攻撃 +N と出血・再起動の撃も)
            {
                AxBleed.Hits5f(s.bf, s.bleed, ehpEnv /* [F-tac] */, s.emax, nT, nh, pm0, px0, pm1, px1, pm2, px2, pm3, px3, pm4, px4, pm5, px5, 0, 0, 0, 0, 0, 0, out int a0, out int a1, out int a2, out int a3, out int a4, out int a5, out _, out _, out _, out g0, out g1, out g2, out g3, out g4, out g5, out _, out _, out _);   // [rest-d]
                h0 += a0; h1 += a1; h2 += a2; h3 += a3; h4 += a4; h5 += a5;   // [rest-d]
                // [診断] 旗の品の網羅: その旗を外すと 5f の結果が変わるか (突き合わせの時だけ・判断には使わない)
                if (s.bf != 0 && nT > 0 && T[T[TI.ItemBase] + TI.I_Diag] != 0)
                    for (int c = AxBleed.LeadAxe; c < AxBleed.Cleaver; c++)   // 〈百人切りの鉈〉は処刑で数える (撃ごとの出血 +1 は〈欠け刃のナイフ〉と同じ式)
                    {
                        int bit = 1 << (c - AxBleed.LeadAxe);
                        if ((s.bf & bit) == 0) continue;
                        AxBleed.Hits5f(s.bf & ~bit, s.bleed, ehpEnv /* [F-tac] */, s.emax, nT, nh, pm0, px0, pm1, px1, pm2, px2, pm3, px3, pm4, px4, pm5, px5, 0, 0, 0, 0, 0, 0,   // [rest-d]
                                       out int b0, out int b1, out int b2, out int b3, out int b4, out int b5, out _, out _, out _, out int e0, out int e1, out int e2, out int e3, out int e4, out int e5, out _, out _, out _);   // [rest-d]
                        if (b0 != a0 || b1 != a1 || b2 != a2 || b3 != a3 || b4 != a4 || b5 != a5 || e0 != g0 || e1 != g1 || e2 != g2 || e3 != g3 || e4 != g4 || e5 != g5) s.fired |= 1u << c;   // [rest-d]
                    }
            }
            // 5g (臨界の品・TerminalCards.cs:1150): 〈燻りの革胸当て〉のブロック (発動・再起動した防御の端子ごと)。 臨界は下の AddWiredHeat で足す
            int blkFired = blockTerms + cReb - nRbA;   // 再起動は攻撃か防御の端子だけ (= LastTerminalOutcome.blockTerminals)
            blockAdd += AxHeat.Block5g(s.hf, blkFired);
            // [rest-c] 6b 賽のパッシブ (DiePassives.ApplyToTerminals・TerminalCards.cs:1179): 攻撃 +N は端子に紐づかない加算 = 最初の 1 撃 (Turn.cs:889-895)・繋ぎの賽の印 (KeepFromMarks)
            AxDie.Body6b(ref s, T, nd, d0, d1, d2, sl0, sl1, sl2, kinds, attackDice, out int dieA, out int dieB, out int dieC, out int dieS);
            blockAdd += dieB; chargeAdd += dieC;
            AxDie.Rewind(ref s, T, attackDice);   // [rest-c] ApplyRewind (Turn.cs:768・Resolve の直後)
            AxDie.LinkMark(ref s, T, s.hand, m, 0, (sl0 >= 0 ? 1u << sl0 : 0u) | (nd > 1 && sl1 >= 0 ? 1u << sl1 : 0u) | (nd > 2 && sl2 >= 0 ? 1u << sl2 : 0u), false);
            if (Chal.Active(ref s.chal))
            {
                // 6e ApplyCardBuffs (TerminalCards.cs:1298-1305)
                int cEach = Chal.BladeAtk(s.chal.bufT) + (s.bActive != 0 ? Chal.PursuitAtk(s.chal.bufT) : 0);
                if (cEach > 0 && nT > 0) { h0 += cEach; h1 += cEach; h2 += cEach; h3 += cEach; h4 += cEach; h5 += cEach; }
                int fsb = s.turn == 1 ? Chal.FirstStrikeBleed(s.chal.bufT) : 0;
                if (fsb > 0 && nT > 0) { g0 += fsb; g1 += fsb; g2 += fsb; g3 += fsb; g4 += fsb; g5 += fsb; }
            }
            if (dieA != 0 && nT > 0) h0 += dieA;   // [rest-c] 6b の攻撃 +N
            if (s.cx.perDie != 0) for (int q = 0; q < nh; q++) { int oq = q == 0 ? o0 : q == 1 ? o1 : o2, hq = oq == 0 ? hs0 : oq == 1 ? hs1 : hs2; int c = (sl0 == hq ? 1 : 0) + (nd > 1 && sl1 == hq ? 1 : 0) + (nd > 2 && sl2 == hq ? 1 : 0); if (q == 0) h0 += c * s.cx.perDie; else if (q == 1) h1 += c * s.cx.perDie; else h2 += c * s.cx.perDie; }   // 攻撃端子調律 (Turn.cs:886: 撃ごとに挿した目の数 × N)   // [F-cx]
            // ── ApplyTerminalOutcome (CombatManager.Terminals.cs:210-280 の順) ──
            s.termMul = 1f;
            AxCharge.Apply(ref s, T, cReb, cPays, cp0, cp1, cp2, cFlat);
            int totalHeal = faHeal + ph;
            if (totalHeal > 0) Fx.Heal(ref s, totalHeal);
            AxShield.Terminal(ref s, blockDice, nd, atk, T, dieS);   // [rest-c] + 夜番のシールド (同じ o.shield)
            AxPoison.Wired(ref s, T, pg, 0, pign);
            AxHeat.Wired(ref s, T, nd, attackDice, blkFired, blockDice + chargeDice + supDice, nT, atkPips, 0);   // Kw.AddWiredHeat (:259)
            AxRole.ApplyWiredBasic(ref s, T, nh, blockTerms, supTerms, nRbA, nd - (attackDice + blockDice + chargeDice + supDice), BossFx.IsHeavy(ref s, T, eb, s.turn), ref blockAdd, ref atk, ref atkPreDef);
            { int gpx = CxFx.Gauge(ref s, atkPips, kinds, nd, sl0, sl1, sl2); if (gpx > 0) BossFx.AddGauge(ref s, T, eb, gpx, false); }   // 第 3 波: NoteBossGaugeWired (Turn.cs:788・攻撃の端子に挿した止まった面の和 = GaugePips・倍化の前)   // [F-cx]
            s.wiredBlkAdd = blockAdd;
            blockSum = CalcFinalBlockSum(ref s, T, blockAdd, atk, ignoresGuard);
            itemBlockAtWiring = s.itemBlock;
            s.supLateBlk = 0;
            AxCharge.AddCharge(ref s, chargeAdd, T);                    // ctx.AddCharge(chargeSum) (Turn.cs:801・FinalBlockSum の後)
            s.blockTurn = blockSum;                                     // ctx.blockSumThisTurn
            // ── 5b. 役 (ResolveRoles → YachtRoleEffects.ApplyCore・Turn.cs:811-822): 効果・〈宿命の音叉〉〈曇りの合わせ鏡〉・OnRoleFired・役の回数 (AxRole) ──
            AxRole.Resolve(ref s, T);
            guardPct = s.rlGuard;   // damageTakenCutPct (〈守り〉)。〈瘴気の外套〉は敵攻撃解決時のライブ毒で合成
            if (s.rlHeal > 0) Fx.Heal(ref s, s.rlHeal);   // 〈癒し〉(:817)
            if (s.rlShield > 0) AxShield.GainTop(ref s, s.rlShield, T);
            if (s.rlIgnoreDef != 0) s.pen += CombatSystem.DefenseFormula.IgnoreAll;
            else if (s.rlArmorPen > 0) s.pen += s.rlArmorPen;
            if (s.rlBossGauge > 0) BossFx.AddGauge(ref s, T, eb, s.rlBossGauge, false);
            // 配線の欄 (Turn.cs:831-855) → OnWired
            s.kEnemyAtk = atk > s.sAtk ? atk : s.sAtk; s.kPreDef = 0; s.kHpLoss = 0; s.prevHpLoss = 0;   // [rest-a] max(1 体目, 2 体目) (Turn.cs:851)
            s.kAtkDice = attackDice; s.kBlockDice = blockDice; s.kChargeDice = chargeDice; s.kSupDice = supDice; s.kHits = nT; s.kAtkCards = nh;   // Turn.cs:831-850・attackCardCount
            s.kAtkMax = atkMax; s.crBlkTerms = blkFired;   // Turn.cs:849・LastTerminalOutcome.blockTerminals (防御の再起動 = 再起動 − 攻撃の再起動)
            s.gPairDie = (d0 == d1 || (nd >= 3 && (d0 == d2 || d1 == d2))) ? 1 : 0;   // 段取り 5 (金〈幸運の硬貨〉)
            Fx.Fire(ref s, Fx.TWired, 0, false, T);
            }
        }

        public static int CalcFinalBlockSum(ref St s, ArrayView<int> T, int blockAdd, int atk, bool ignoresGuard)
        {
            int rawB = blockAdd;
            if (Chal.Active(ref s.chal) && rawB > 0)
            {
                float pcut = Chal.SinPrideBlockCutPct(s.chal.sinMeta);
                if (pcut > 0f) rawB = FX.RoundEven(FX.Mul((float)rawB, FX.Sub(1f, FX.Div(pcut, 100f))));
            }
            int bsum = rawB + s.itemBlock;
            if (s.vAwl != 0 && bsum > 0) { int cut = (atk > 0 ? atk : 0) * CombatSystem.CombatManager.PierceAwlPerAttack; bsum = bsum - cut > 0 ? bsum - cut : 0; s.vFired2 |= VescaFx.F2Awl; }
            int blockSum = ignoresGuard ? 0 : bsum;
            return CxFx.Pierce(ref s, blockSum, T);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        internal static void TurnPost(ref St s, ArrayView<int> T, ArrayView<ulong> K, int mode, bool term,
                             int eb, int flags, bool invincible, bool berserkMul, bool ignoresGuard, int atkPenalty, int playerDef,
                             int atk, int atkPreDef,
                             int attackDice, int blockDice, int chargeDice, int nh, int nT,
                             int h0, int h1, int h2, int h3, int h4, int h5, int h6, int h7, int h8,
                             int px0, int px1, int px2, int px3, int px4, int px5, int px6, int px7, int px8,
                             int g0, int g1, int g2, int g3, int g4, int g5, int g6, int g7, int g8,
                             int cReb, int blockSum, int itemBlockAtWiring, int guardPct, bool overclock, bool mantle)
        {
            // ── 6. 攻撃: 攻撃の端子 1 枚につき 1 撃 (ADR-0016)・再起動の撃も 1 撃 ──
            bool skip = attackDice <= 0;
            if (CxFx.Fleeing(ref s)) skip = true;   // 逃げるターンは攻撃しない (Turn.cs:930)   // [F-cx]
            int ap = s.atkPow + s.atkBonus + s.cAtk;   /* [rest-b] consDiceRoll (Turn.cs:913) */                             // 端子の外の攻撃 = 武器の攻撃力 + 品の攻撃 +N (ctx.mutualAttackBonus・Turn.cs:884・913)
            if (nT > 0) h0 += s.firstHitBonus;   // 〈棘付きの籠手〉ほか: 端子に紐づかない加算は最初の 1 撃 (Turn.cs:886-895)
            // 攻撃に挿した出目 +% (ctx.attackDicePct・Turn.cs:897-909): 撃ごとに、 その撃の端子の出力 × 率 (切り上げ)。 端子の外の攻撃を足す前・足した分は攻撃 +N の記録へ
            if (s.dicePct > 0f && h0 + h1 + h2 + h3 + h4 + h5 + h6 + h7 + h8 > 0)   // [rest-d]
            {
                int a0 = h0 > 0 ? AxWeapon.DiceScaled(h0, s.dicePct) : 0, a1 = h1 > 0 ? AxWeapon.DiceScaled(h1, s.dicePct) : 0;
                int a2 = h2 > 0 ? AxWeapon.DiceScaled(h2, s.dicePct) : 0, a3 = h3 > 0 ? AxWeapon.DiceScaled(h3, s.dicePct) : 0;
                int a4 = h4 > 0 ? AxWeapon.DiceScaled(h4, s.dicePct) : 0, a5 = h5 > 0 ? AxWeapon.DiceScaled(h5, s.dicePct) : 0;   // [rest-d]
                int a6 = h6 > 0 ? AxWeapon.DiceScaled(h6, s.dicePct) : 0, a7 = h7 > 0 ? AxWeapon.DiceScaled(h7, s.dicePct) : 0, a8 = h8 > 0 ? AxWeapon.DiceScaled(h8, s.dicePct) : 0;   // [rest-d]
                h0 += a0; h1 += a1; h2 += a2; h3 += a3; h4 += a4; h5 += a5; h6 += a6; h7 += a7; h8 += a8; s.atkBonus += a0 + a1 + a2 + a3 + a4 + a5 + a6 + a7 + a8;   // [rest-d]
            }
            h0 += ap; h1 += ap; h2 += ap; h3 += ap; h4 += ap; h5 += ap; h6 += ap; h7 += ap; h8 += ap;   // [rest-d]
            // 短剣〈連刃〉(Turn.cs:917-921): 撃 (再起動の撃も) が 2 つ以上のターン、 最後に追撃 1 撃 (武器の攻撃力 × 率・敵の防御を無視)
            int chainH = -1, h9 = 0;   // [rest-d] 〈連刃〉の追撃は 10 撃目まで
            if (attackDice > 0 && s.wChain > 0 && nT >= ItemSystem.PassiveSkills.Effects.ChainBlade.NeedTerminals)
            {
                int cbh = CombatSystem.CombatRules.ChainHitBase(s.atkPow, s.wChain);
                if (cbh > 0) { chainH = nT; if (nT == 2) h2 = cbh; else if (nT == 3) h3 = cbh; else if (nT == 4) h4 = cbh; else if (nT == 5) h5 = cbh; else if (nT == 6) h6 = cbh; else if (nT == 7) h7 = cbh; else if (nT == 8) h8 = cbh; else h9 = cbh; nT++; }   // [rest-d]
            }
            if (skip) { nh = 0; nT = 0; chainH = -1; s.kAtkCards = 0; }
            if (atkPenalty > 0) { h0 = h0 > atkPenalty ? h0 - atkPenalty : 0; h1 = h1 > atkPenalty ? h1 - atkPenalty : 0; h2 = h2 > atkPenalty ? h2 - atkPenalty : 0; h3 = h3 > atkPenalty ? h3 - atkPenalty : 0; h4 = h4 > atkPenalty ? h4 - atkPenalty : 0; h5 = h5 > atkPenalty ? h5 - atkPenalty : 0; h6 = h6 > atkPenalty ? h6 - atkPenalty : 0; h7 = h7 > atkPenalty ? h7 - atkPenalty : 0; h8 = h8 > atkPenalty ? h8 - atkPenalty : 0; h9 = h9 > atkPenalty ? h9 - atkPenalty : 0; }   // [rest-d]
            CxFx.Ignition(ref s, T, ref h0, ref h1, ref h2, ref h3, ref h4, ref h5, ref h6, ref h7, ref h8, ref h9);   // 〈不完全な起動〉(Turn.cs:966・減算の後)   // [F-cx]
            int nHits = nT > 1 ? nT : 1;
            s.hitCount = nT;                                            // ctx.hitCount = hitBases.Count (攻撃しないターンは 0)
            int dfPsnDot = s.pTickFixed, dfBldPr = s.dgPendBleedPress, dfBldOt = s.dgPendBleedOther, dfPsnDet = s.dgPendPoisonDet, dfOth = s.dgPendOther;
            if (DiagGpu.Lane0(ref s)) { s.dgPendBleedPress = 0; s.dgPendBleedOther = 0; s.dgPendPoisonDet = 0; s.dgPendOther = 0; s.dgHitSakuraSum = 0; }
            int fixedPend = s.pTickFixed + s.pend; s.pend = 0;          // ターンの頭の毒 + 預けた敵へのダメージ → 固定ダメの枠 (Kw.TakePendingEnemyDamage・Turn.cs:976)
            int dealt = 0, dealtFixed = 0, t0 = 0, t1 = 0, t2 = 0, t3 = 0, t4 = 0, t5 = 0, t6 = 0, t7 = 0, t8 = 0, t9 = 0, t10 = 0, t11 = 0, t12 = 0, t13 = 0, t14 = 0, t15 = 0, t16 = 0, t17 = 0, t18 = 0, t19 = 0;   // [rest-d] 撃 10 (〈連刃〉込み) × 2 = 20
            bool whip = (s.cf & (int)CombatSystem.ChargeItems.Whip) != 0;
            // 撃の輪 (Turn.cs:983-1046): 2 撃目からと〈必殺の照準器〉のもう 1 回は、 撃の前の池・会心倍率・会心率へ戻す (1 撃目の後の値は、 撃が 2 つ以上なら輪の後に戻す)
            float hitPool = s.outPool, hitCritMul = s.crMul, hitCritAdd = s.crAdd, afterPool = hitPool, afterCritMul = hitCritMul, afterCritAdd = hitCritAdd;
            bool sniper = nT == 1 && Fx.Owns(ref s, AxCrit.Sniper), refire = false;   // 〈必殺の照準器〉(Turn.cs:993): 攻撃の端子 1 枚のターン
            int sniperSpent = 0, nPass = 0, focBits = 0, spent0 = 0, spent1 = 0;      // 撃ごと (hitDealt の並び) の集中会心・使った【練気】(集中は攻撃の端子 1 枚の撃と、 その〈無銘の剣舞譜〉のもう 1 回だけ)
            //   〈無銘の剣舞譜〉(Turn.cs:998): 全部の撃が会心確定・敵の防御を無視・同じ撃をすぐもう 1 回 (echo)。 撃は 10 までなので、 もう 1 回を入れて 20 まで
            bool blade = nT > 0 && s.gBlade != 0, echo = false;
            bool maskHeld = Fx.Owns(ref s, AxCrit.Mask); int pierce = 0;   // 第 4 波: 〈死相の面頬〉の会心した撃はヴェスカのシールドに吸われない (Turn.cs:1109-1111)
            for (int h = 0; h < nHits; h++)
            {
                int t = h < nT ? (h == 0 ? h0 : h == 1 ? h1 : h == 2 ? h2 : h == 3 ? h3 : h == 4 ? h4 : h == 5 ? h5 : h == 6 ? h6 : h == 7 ? h7 : h == 8 ? h8 : h9) : 0;   // [rest-d]
                bool isReb = h >= nh && h < nT && !refire && !echo && h != chainH;   // 再起動の撃 (attackHitDice == 0・Turn.cs:1002・〈連刃〉の追撃は端子の撃でない)
                bool oc = overclock && h == 0 && h < nT && !refire && !echo;   // 【オーバークロック】: 最初の 1 撃の最終与ダメージ +N%・敵の防御を全部無視 (Turn.cs:1018-1020)
                // PassiveSkillManager.ProcessDamage: finalDamage = 撃 → OnPreDealDamage → 会心 (AxCrit.Roll / Damage) → OnPostDealDamage
                if (DiagGpu.Lane0(ref s)) s.dgSakuraPct = 0;
                s.hitIdx = h; s.hitFinal = s.rwPct; /* [rest-c] 逆巻きの賽 (Turn.cs:1005・撃ごと) */ s.hitIgnoreDef = h == chainH && !refire ? 1 : 0; s.isWon = 1; s.finalDmg = t; s.isReb = isReb ? 1 : 0;   // 〈連刃〉の追撃は防御を無視 (Turn.cs:1003)
                s.hitForceCrit = blade && h < nT ? 1 : 0; if (s.hitForceCrit != 0) s.hitIgnoreDef = 1;   // 〈無銘の剣舞譜〉(Turn.cs:1006)
                AxCrit.HitBegin(ref s, h < nT && h != chainH ? (h == 0 ? px0 : h == 1 ? px1 : h == 2 ? px2 : h == 3 ? px3 : h == 4 ? px4 : h == 5 ? px5 : h == 6 ? px6 : h == 7 ? px7 : px8) : 0, refire);   // [rest-d]   // ctx.hitFaceMax = CritCore.HitFaceMax (Turn.cs:1004・追撃は端子の撃でない = 0)
                if (h > 0 || refire || echo) { s.outPool = hitPool; s.crMul = hitCritMul; s.crAdd = hitCritAdd; }
                if (refire) s.crMul = FX.Add(s.crMul, FX.Add(CombatSystem.CritCore.SniperMulBase, FX.Mul(CombatSystem.CritCore.SniperMulPerRenki, (float)sniperSpent)));   // Turn.cs:1019
                int ndPen = s.pen; bool needle = Tac.TakeNeedle(ref s, h, h < nT); if (needle) { s.hitForceCrit = 1; s.pen += CombatSystem.DefenseFormula.IgnoreAll; }   // [F-tac] 〈急所突きの針〉(Turn.cs:1012-1014)
                int ocPen = s.pen;   // 【オーバークロック】の撃は撃の後に貫通を撃の前の値へ戻す (Turn.cs:1016・1028: 撃の中で品が足した貫通〈受け流しの扇〉も消える)
                if (oc) s.hitFinal += CombatSystem.ChargeCore.OverclockFinalPct;
                if (whip && isReb) s.hitFinal += CombatSystem.ChargeCore.WhipFinalPct(cReb);   // 〈灼線鞭〉(Turn.cs:1022)
                int vetBeforeHit = s.shVetStk;
                Fx.Fire(ref s, Fx.TPreDeal, 0, false, T);
                bool crit = AxCrit.Roll(ref s, T, K);
                t = AxCrit.Damage(ref s, T, crit, t);
                s.finalDmg = t;
                Fx.Fire(ref s, Fx.TPostDeal, 0, false, T);
                if (s.shVetStk > vetBeforeHit)
                {
                    float vetAdd = FX.Mul((float)(s.shVetStk - vetBeforeHit), ItemSystem.PassiveSkills.Effects.VeteranPatch.PctPer);
                    if (hitPool <= 0f) hitPool = 1f;
                    hitPool = FX.Add(hitPool, vetAdd);
                    if (h > 0 || refire || echo) afterPool = FX.Add(afterPool, vetAdd);
                }
                if (h == 0 && !refire && !echo) dealtFixed += fixedPend;   // 固定ダメの枠は 1 撃目だけ (2 撃目からともう 1 回の撃は空にする・Turn.cs:1010)
                // ApplyWinDamageModifiers (Damage.cs:41-273): 池 → 最終与ダメ % (最終与ダメージ倍率 + この撃の上乗せ・切り捨て) → 決死 → 敵の防御 (貫通) → 最低保証 → 狂暴化
                {
                    CxFx.MetaPool(ref s);   // 整備盤の与ダメ % (Damage.cs:67-100・研磨剤の前)   // [F-cx]
                    RestB.HitMods(ref s);   // [rest-b] 〈瞬間研磨剤〉〈油・膏薬〉(Damage.cs:113-128)
                    float om = FX.Add(s.outPool > 0f ? s.outPool : 1f, 0f);   // 池 + hitOutgoingPct (0) / 100f
                    float dm = FX.Sub(om, 1f);
                    if (dm > 0.001f || dm < -0.001f) t = SoftF.MulCeil(Interop.FloatAsInt(om), t);
                }
                if (s.termMul != 1f && t > 0) { t = FX.RoundEven(FX.Mul((float)t, s.termMul)); if (t < 1) t = 1; }   // 別枠の掛け算 (Damage.cs:165・端子〈激昂〉〈共鳴〉と役の軸の品の 6d)
                int dgBeforeFp = t, dgSakExtra = 0, dgAfterFp = 0;
                { int fp = s.finalPct + s.hitFinal + AxRole.MarshalPct(ref s); if (fp != 0 && t > 0) t = (int)((long)t * (100 + fp) / 100); dgAfterFp = t; if (DiagGpu.Lane0(ref s) && s.dgSakuraPct > 0 && dgBeforeFp > 0) { int tNoSak = (int)((long)dgBeforeFp * (100 + fp - s.dgSakuraPct) / 100); if (t > tNoSak) dgSakExtra = t - tNoSak; } }   // Kw.ApplyFinalDamage (+ 総攻撃の軍配)
                t = CxFx.Toil(ref s, t);   // 〈徒労〉(Damage.cs:172・最終与ダメ % の後・ダウンの前)   // [F-cx]
                t = BossFx.Taken(ref s, t, T);   // 第 3 波: ボスのダウン ×倍率 (Damage.cs:175・徒労の直後・決死の前)
                if (s.desperateNow > 0 && t > 0) t = SoftF.MulCeil((uint)T[TI.DesperateBits + (s.desperateNow < 8 ? s.desperateNow : 8)], t);
                if (s.epDisabled <= 0) { t = EnemyFx.PreReceive(ref s, flags, t); t = RestB.PreReceive(ref s, t); /* [rest-b] */ }   // 敵の OnPreReceiveDamage (〈虚体〉〈精鋭レイス〉・Damage.cs:183) と〈血の楔〉の戻し
                bool heavenNoDef = crit && s.crFocused != 0 && s.crHeaven != 0 && s.crSpent >= CombatSystem.CritCore.HeavenMinSpent;   // 〈白濁の義眼〉の集中会心 (練気 1 以上消費) は防御を全部無視 (Damage.cs:204)
                if (heavenNoDef && s.enemyDef > 0 && t > 0) Fx.Mark(ref s, AxCrit.Heaven);
                bool vitalNoDef = crit && s.wVital != 0;                       // 短剣〈急所〉: 会心は敵の防御を無視 (Damage.cs:199)
                if (vitalNoDef && s.enemyDef > 0 && t > 0) Fx.Mark(ref s, AxWeapon.Vital);
                bool suntetsuNoDef = crit && s.crExcessDbl != 0 && s.crHitRenki >= ItemSystem.PassiveSkills.Effects.Suntetsu.IgnoreRenki;   // P1-12: 〈寸鉄〉練気 4 以上の会心は敵防御無視 (Damage.cs:205)
                if (suntetsuNoDef && s.enemyDef > 0 && t > 0) Fx.Mark(ref s, AxCrit.Suntetsu);
                if (!oc && !heavenNoDef && !vitalNoDef && !suntetsuNoDef && s.hitIgnoreDef == 0 && s.enemyDef > 0 && t > 0)
                {
                    int pn = s.pen + s.crHitPen;                          // playerArmorPen + hitArmorPen (+ critArmorPen 0・Damage.cs:217)
                    int effDef = s.enemyDef - (pn > 0 ? pn : 0); if (effDef > 0) t = DefApply(t, effDef);
                }
                if (t < 1) t = 1;   // winMinDamage
                if (berserkMul && t > 0) t = SoftF.MulCeil((uint)T[TI.BerserkMulBits], t);
                if (DiagGpu.Lane0(ref s) && dgSakExtra > 0 && dgAfterFp > 0 && t > 0) s.dgHitSakuraSum += (int)((long)t * dgSakExtra / dgAfterFp);
                // 5f の出血: その撃が当たった直後 (次の撃は増えた出血を見る・再起動の撃も・もう 1 回の撃は 1 撃目の分をもう 1 度・Turn.cs:1027)
                int gh = h == chainH ? 0 : h == 0 ? g0 : h == 1 ? g1 : h == 2 ? g2 : h == 3 ? g3 : h == 4 ? g4 : h == 5 ? g5 : h == 6 ? g6 : h == 7 ? g7 : g8;   // [rest-d]
                if (t > 0 && h < nT && gh > 0) AxBleed.Add(ref s, gh);
                if (oc) s.pen = ocPen;
                if (needle) s.pen = ndPen;   // [F-tac] (Turn.cs:1026)
                if (t > 0 && h < nT && s.wBrkAmt > 0) AxWeapon.BreakHit(ref s);   // 斧〈鎧砕き〉: 撃が当たったら敵の防御 −N (Turn.cs:1029・この撃の防御の計算の後)
                if (h == chainH && !refire) Fx.Mark(ref s, AxWeapon.Chain + (Fx.Owns(ref s, AxWeapon.Chain) ? 0 : 1));
                if (h == 0) { afterPool = s.outPool; afterCritMul = s.crMul; afterCritAdd = s.crAdd; }
                dealt += t;
                if (crit && maskHeld && (s.crFocused != 0 || s.crHitRenki >= ItemSystem.PassiveSkills.Effects.DeathMaskVisor.PierceRenki)) pierce += t;   // DeathMaskVisor.PiercesHit (集中会心か【練気】3 以上)
                if (nPass == 0) t0 = t; else if (nPass == 1) t1 = t; else if (nPass == 2) t2 = t; else if (nPass == 3) t3 = t; else if (nPass == 4) t4 = t; else if (nPass == 5) t5 = t; else if (nPass == 6) t6 = t; else if (nPass == 7) t7 = t; else if (nPass == 8) t8 = t; else if (nPass == 9) t9 = t; else if (nPass == 10) t10 = t; else if (nPass == 11) t11 = t; else if (nPass == 12) t12 = t; else if (nPass == 13) t13 = t; else if (nPass == 14) t14 = t; else if (nPass == 15) t15 = t; else if (nPass == 16) t16 = t; else if (nPass == 17) t17 = t; else if (nPass == 18) t18 = t; else t19 = t;   // [rest-d]
                if (crit && s.crFocused != 0) { focBits |= 1 << nPass; if (nPass == 0) spent0 = s.crSpent; else if (nPass == 1) spent1 = s.crSpent; }
                if (echo && t > 0) Fx.Mark(ref s, AxGeneric.Blade);
                nPass++;
                if (refire) refire = false;
                else if (echo) echo = false;
                else if (sniper && crit && h == 0 && s.crFocused != 0 && s.crSpent >= CombatSystem.CritCore.SniperMinSpent) { refire = true; sniperSpent = s.crSpent; h--; Fx.Mark(ref s, AxCrit.Sniper); }
                else if (blade && h < nT) { echo = true; h--; }   // 同じ撃をもう 1 回 (Turn.cs:1037・〈必殺の照準器〉が先)
            }
            s.isReb = 0; s.hitForceCrit = 0;
            s.pTickFixed = 0;   // ctx.fixedDamageToEnemy = 0 (主攻撃の固定ダメの枠を取り出した後・Turn.cs:1072。 この後は敵の攻撃で足される反撃固定だけ)
            AxCrit.HitEnd(ref s);
            if (nHits > 1) { s.outPool = afterPool; s.crMul = afterCritMul; s.crAdd = afterCritAdd; }
            if (skip) { dealt = 0; nPass = 0; focBits = 0; pierce = 0; }
            if (CxFx.Fleeing(ref s)) dealtFixed = 0;   // 逃げるターンは固定ダメの枠も捨てる (Turn.cs:931・1057)   // [F-cx]
            // 〈飛翔〉〈不動〉: 追撃ダメージを受けない (プレイヤーの撃の ProcessDamage の中の敵の OnPrePursuitDamage・役〈追撃〉を入れない・Turn.cs:1062)
            bool pursuit = s.rlExtra > 0f;   // 役〈追撃〉(extraDamageRatio)
            if (!skip && pursuit && s.epDisabled <= 0 && (flags & (EnemyFx.Flight | EnemyFx.Immovable)) != 0) { pursuit = false; EnemyFx.Mark(ref s, flags & (EnemyFx.Flight | EnemyFx.Immovable)); }
            if (!skip && pursuit && dealt + dealtFixed > 0)
            {
                int add = FX.RoundEven(FX.Mul((float)(dealt + dealtFixed), s.rlExtra)); if (add < 1) add = 1;   // ApplyRoleExtraDamage: (与ダメ + 固定ダメ) × 率 (2 回働けば足した率)
                if (s.rlExtraTrue != 0) { dealtFixed += add; dfOth += add; } else dealt += add;                                       // ゾロ目は確定ダメージ (固定ダメの枠)
            }
            if (term && s.tw.claw > 0 && dealt > 0) AxBleed.Add(ref s, s.tw.claw);   // 端子〈鉤爪〉(Turn.cs:1065)
            int lastPD = dealt + dealtFixed;   // ctx.lastPlayerDamage (ヴェスカの守りの前・Turn.cs:1066)
            bool vescaDodged = VescaFx.Defense(ref s, K, ref dealt, ref dealtFixed, pierce < dealt ? pierce : dealt);   // 第 4 波: ApplyVescaDefense (回避 → シールドの吸収・Turn.cs:1112)
            // 主攻撃を 1 撃ずつ HP へ (増えた分は最後の撃に乗る)・〈白濁の義眼〉の首落とし (Turn.cs:1161)・〈百人切りの鉈〉の処刑 (Turn.cs:1175) は撃ごと
            int left = dealt, dgMainAct = 0;
            bool cleaver = Fx.Owns(ref s, AxBleed.Cleaver);
            for (int h = 0; h < nPass; h++)
            {
                int td = h == 0 ? t0 : h == 1 ? t1 : h == 2 ? t2 : h == 3 ? t3 : h == 4 ? t4 : h == 5 ? t5 : h == 6 ? t6 : h == 7 ? t7 : h == 8 ? t8 : h == 9 ? t9 : h == 10 ? t10 : h == 11 ? t11 : h == 12 ? t12 : h == 13 ? t13 : h == 14 ? t14 : h == 15 ? t15 : h == 16 ? t16 : h == 17 ? t17 : h == 18 ? t18 : t19;   // [rest-d]
                int hd = h == nPass - 1 ? left : (td < left ? td : left);
                left -= hd;
                int dgBefM = s.ehp;
                s.ehp = s.ehp - hd > 0 ? s.ehp - hd : 0;
                dgMainAct += dgBefM - s.ehp;
                if (((focBits >> h) & 1) != 0 && hd > 0 && s.ehp > 0) { int line = AxCrit.KillLine(ref s, h == 0 ? spent0 : h == 1 ? spent1 : 0); if (line >= 0 && s.ehp <= line && VescaFx.CanExec(ref s)) { if (DiagGpu.Lane0(ref s)) s.dgOther += s.ehp; s.ehp = 0; Fx.Mark(ref s, AxCrit.Heaven); } }   // CanExecuteEnemy (第 4 波: 〈回帰性真理〉)
                if (cleaver && hd > 0 && s.ehp > 0) { int line = AxBleed.CleaverLine(s.bleed, s.emax, s.eBoss != 0); if (line >= 0 && s.ehp <= line && VescaFx.CanExec(ref s)) { if (DiagGpu.Lane0(ref s)) s.dgBleedCleaver += s.ehp; s.ehp = 0; s.fired |= 1u << AxBleed.Cleaver; } }
                if (hd > 0 && AxWeapon.Kills(ref s)) { if (DiagGpu.Lane0(ref s)) s.dgOther += s.ehp; s.ehp = 0; Fx.Mark(ref s, AxWeapon.Execute); }   // 短剣〈処刑〉の首落とし (Turn.cs:1190)
                // 端子〈崩し斬り〉(Turn.cs:1200-1209): このターンに混乱が満ちていたら、 この撃 (attackHitIds の並び = 撃の通し番号) で最大 HP の 5 / 6% の軽減不可 (1 ターン 1 回・預かり)
                if (term && hd > 0 && s.bFullT == s.turn && s.bCrushT != s.turn && h < 9 && ((s.tw.crush >> h) & 1) != 0)   // [rest-d]

                {
                    s.bCrushT = s.turn;
                    Fx.DamageEnemy(ref s, s.emax * (((s.tw.crushUp >> h) & 1) != 0 ? CombatSystem.TerminalCards.CrushPctUp : CombatSystem.TerminalCards.CrushPct) / 100, T);
                }
                if (!skip && !vescaDodged && s.vDodged == 0 && nT > 0 && !(chainH >= 0 && h == nPass - 1) && (td > 0 || hd > 0) && s.ehp > 0)
                    AxRole.OnAttackHit(ref s, T);
            }
            if (DiagGpu.Lane0(ref s))
            {
                int sakAct = s.dgHitSakuraSum < dgMainAct ? s.dgHitSakuraSum : dgMainAct;
                s.dgBleedSakura += sakAct;
                s.dgMain += dgMainAct - sakAct;
                s.dgHitSakuraSum = 0;
            }
            { int dgBefF = s.ehp; int fd = Fx.Final(ref s, dealtFixed, T); s.ehp = s.ehp - fd > 0 ? s.ehp - fd : 0; if (DiagGpu.Lane0(ref s) && dgBefF > s.ehp) DiagGpu.AttrFixed(ref s, dgBefF - s.ehp, dfPsnDot, dfBldPr, dfBldOt, dfPsnDet, dfOth); }   // 固定ダメ (HpLossDiag.Lose・最終与ダメージ倍率)
            if (dealt + dealtFixed > 0 && s.epDisabled <= 0) BossFx.PostReceive(ref s, T, eb, dealt + dealtFixed);   // 第 3 波: 敵の OnPostReceiveDamage (Turn.cs:1241・〈鏡映の応答〉)
            {
                int hpBefRefl = s.php;
                VescaFx.Reflect(ref s);   // 第 4 波: ヴェスカのシールドが吸った分の反射 (Turn.cs:1249)
                if (s.php < hpBefRefl)
                {
                    AxHeat.AshenSave(ref s, T);
                    RestB.CheckOath(ref s);
                    AxShield.CheckBeat(ref s, T);
                }
            }
            if (s.ehp == 0 && Chal.Active(ref s.chal) && !Chal.SteelUsed(ref s.chal) && Chal.HasSteel(s.chal.debT))
            {
                // M6: 〈鋼の意志〉(Turn.cs:1257-1264・敵は攻撃する・SwapEnemy では消えない)
                s.ehp = 1; Chal.SetSteelUsed(ref s.chal);
            }
            if (s.rlYacht != 0 && s.ehp > 0) { int dgBefY = s.ehp; int yc = Fx.Final(ref s, AxRole.YachtChunk(ref s), T); s.ehp = s.ehp - yc > 0 ? s.ehp - yc : 0; if (DiagGpu.Lane0(ref s)) s.dgOther += dgBefY - s.ehp; }   // 役〈極〉(Turn.cs:1273・出血の前)
            // 出血のダメージ (Turn.cs:1286・攻撃で倒れていても通す・HpLossDiag.Lose なので最終与ダメージ倍率が掛かる)
            if (s.bleed > 0) { int dgBefB = s.ehp; int bd = Fx.Final(ref s, CxFx.BleedDot(s.cx.boon, s.bleed), T); s.ehp = s.ehp - bd > 0 ? s.ehp - bd : 0; if (DiagGpu.Lane0(ref s)) s.dgBleedDot += dgBefB - s.ehp; }
            // 攻撃フェーズ中に積まれた遅延ダメージ (Kw.DamageEnemy) と〈遅効の毒刃〉の処刑判定を敵の反撃前に確定する (Turn.cs:1668)
            if (s.pend > 0) { int dgBefP = s.ehp; int pd = Fx.Final(ref s, s.pend, T); s.ehp = s.ehp - pd > 0 ? s.ehp - pd : 0; s.pend = 0; if (DiagGpu.Lane0(ref s) && dgBefP > s.ehp) DiagGpu.AttrFixed(ref s, dgBefP - s.ehp, 0, s.dgPendBleedPress, s.dgPendBleedOther, s.dgPendPoisonDet, s.dgPendOther); }
            if (DiagGpu.Lane0(ref s)) { s.dgPendBleedPress = 0; s.dgPendBleedOther = 0; s.dgPendPoisonDet = 0; s.dgPendOther = 0; }
            AxPoison.SlowBladeExec(ref s);
            if (s.rlYacht == 0) VescaFx.Clamp(ref s, T, eb);   // 第 4 波: 〈天与の才〉の踏みとどまり 1 回目 (Turn.cs:1307・役〈極〉のターンは通さない)
            // 遅れて発火した〈制圧の煙幕弾〉(Turn.cs:1614-1623) と配線の後に品が足したブロック (:1624-1636)
            {
                bool smokeLate = AxRole.ApplySmokePending(ref s, T, eb, ref atk, ref atkPreDef);
                int lateBlock = s.itemBlock - itemBlockAtWiring;
                if ((s.supLateBlk > 0 && lateBlock > 0) || (smokeLate && s.vAwl != 0))
                {
                    blockSum = CalcFinalBlockSum(ref s, T, s.wiredBlkAdd, atk, ignoresGuard);
                    s.blockTurn = blockSum;
                }
                else if (lateBlock > 0 && !ignoresGuard)
                {
                    blockSum += lateBlock;
                    s.blockTurn = blockSum;
                }
            }
            s.lastPD = lastPD;   // ctx.lastPlayerDamage (役の追撃の後・ヴェスカの守りの前・Turn.cs:1066)
            // ── 敵の攻撃 ──
            int taken = 0, parryBlocked = 0;   // parryBlocked = 〈後の先〉がブロックで防いだ量 (Turn.cs:1348)
            bool attacked = false;
            int jgA = 0, jgG = 0;   // 【ジャスト防御】: 1 体目の攻撃と、 それを受ける時の防御 (ブロック + シールド・Turn.cs:1399)
            BossFx.MarkLate(ref s);   // 第 3 波: MarkBossGaugeLate (Turn.cs:1355・ここから後の混乱は次のターンの頭へ)
            // 〈封じ・揃〉・端子の行動不能で大技のターンに行動しなかった = 大技を取り消した (Turn.cs:1359-1361・OnHeavyCanceled・ダウンのターンは除く)
            if (s.ehp > 0 && s.cbStun != 0 && s.bDown == 0 && s.bInterrupt == 0 && BossFx.IsHeavy(ref s, T, eb, s.turn)) Fx.Fire(ref s, Fx.THeavyCanceled, 1, true, T);
            bool noAct = BossFx.NoAction(ref s, T, eb);   // ダウン・割った瞬間のキャンセル・大技のチャージ (Turn.cs:1356-1371)
            if (s.ehp > 0 && (noAct || s.cbStun != 0 || s.php <= 0)) s.cDagger = 0;   // [rest-b] 仕込み刃は攻撃が来なくても失効・P1-16: 反射死後も失効 (Turn.cs:1363-1371)
            if (noAct && s.ehp > 0) s.bFired |= s.bDown != 0 || s.bInterrupt != 0 ? 0 : BossFx.FCharge;
            if (s.ehp > 0 && s.php > 0 && !noAct && s.cbStun == 0)   // P1-16: ヴェスカ反射等で 0 HP 死亡済みなら敵攻撃・霧吹き・吸血を遮断 (Turn.cs:1366-1372)
            {
                attacked = true;
                if (BossFx.IsHeavy(ref s, T, eb, s.turn)) s.bFired |= BossFx.FHeavy;
                // 〈廃庭の霧吹き〉(Turn.cs:1382): 敵が攻撃するとき毒のダメージ (威力 50%・毒は減らない・HpLossDiag.Lose なので最終与ダメージ倍率)。 敵の HP が 0 になっても攻撃は続く
                if (s.pSpray != 0)
                {
                    int pd = AxPoison.TickOnce(ref s, ItemSystem.PassiveSkills.Effects.RuinedGardenSprayer.PowerPct, T);
                    if (pd > 0) { int dgBefS = s.ehp; pd = Fx.Final(ref s, pd, T); s.ehp = s.ehp - pd > 0 ? s.ehp - pd : 0; if (DiagGpu.Lane0(ref s)) s.dgPoisonDot += dgBefS - s.ehp; Fx.Mark(ref s, AxPoison.Spray); }
                }
                if (!ignoresGuard) { jgA = atk; jgG = blockSum + s.shield; }
                int loss = ignoresGuard ? 0 : (atk - blockSum > 0 ? atk - blockSum : 0);
                s.rBlk += blockSum; s.rBlkN++;   // [F-run] ラン内のブロックの実績 (Turn.cs:1406・0 層を除くのはつなぎ)
                // 敵の OnPreDealDamage (PassiveSkillManager.cs:534・ブロックの後に 1 以上残る時・プレイヤーの軽減より前): 〈剛力〉〈闇技〉〈研ぎ澄まし〉〈反撃態勢〉
                if (loss > 0 && s.epDisabled <= 0) { int hb = EnemyFx.HitBonus(ref s, flags); if (hb > 0) { loss += hb; EnemyFx.Mark(ref s, flags & (EnemyFx.BruteForce | EnemyFx.EliteDarkKnight | EnemyFx.HoningDuel | (s.cbCounter > 0 ? EnemyFx.CounterStance : 0))); } }
                // P1-13: ProcessDamage (OnPreReceiveDamage → OnPostReceiveDamage) の後、破壊的修飾前の副作用なしドライランで致死パリィ判定
                AxShield.ProcessReceive(ref s, ref loss, T);
                int savedShield = s.shield;
                int counterFixed = s.pTickFixed;   // ProcessDamage が返す fixedDamageToEnemy (〈無銘の剣舞譜〉の反撃固定・Turn.cs:1425)
                {
                    int estLoss = AxShield.EstimateLoss(ref s, loss, guardPct, mode, term, ignoresGuard, atk, true, T, out int estShieldAfter);
                    int estTotal = estLoss + (s.fixedToPlayer > 0 ? s.fixedToPlayer : 0) + BossFx.BurstEstimateWithShield(ref s, T, eb, estShieldAfter);
                    if (estTotal >= s.php && s.php > 0)
                    {
                        // 致死パリィ (自動・"combat.parry"・連番 RngIdx(4))
                        int idx = s.parrySucc < 3 ? s.parrySucc : 3;
                        if ((int)(Draw(s.salt, K[TI.K_Parry], RngIdx(s.combatSeq, s.turn, 4)) >> 40) < T[TI.ParryThr + idx])
                        {
                            s.parrySucc++; invincible = true; s.pendingDesperate = 1; loss = 0;
                            s.shield = savedShield;   // P1-13: RestoreShieldRaw (OnShieldGain を再発火させない)
                            s.cDagger = 0;
                        }
                    }
                }
                if (!invincible)
                {
                    int sa0 = s.shAbsAtk;   // [rest-b]
                    AxShield.ApplyLossMods(ref s, ref loss, T);
                    RestB.Reflect(ref s, atk < blockSum ? atk : blockSum, s.shAbsAtk - sa0, T);   // [rest-b] コントラタック (Damage.cs:400)
                    if (term) { int bb = atk < blockSum ? atk : blockSum; parryBlocked += s.tw.parry < bb ? s.tw.parry : bb; }   // Turn.cs:1461
                    loss = term ? AxTerm.Guard(ref s, loss, guardPct, T) : RoleGuard(ref s, loss, mantle, guardPct, mode, T);
                    RestB.Dagger(ref s, ref loss, T);   // [rest-b] 〈仕込み刃〉(Turn.cs:1472)
                    AxHeat.LampApply(ref s, ref loss, T);   // 〈無害灯〉(Turn.cs:1494・役〈守り〉の後・〈狂暴化〉の上書きの前)
                    if (ignoresGuard) loss = atk;
                    s.php = s.php - loss > 0 ? s.php - loss : 0; taken = loss;
                    if (s.fixedToPlayer > 0) { s.php = s.php - s.fixedToPlayer > 0 ? s.php - s.fixedToPlayer : 0; taken += s.fixedToPlayer; }   // Turn.cs:1511
                    taken += BossFx.ApplyBurst(ref s, T, eb);   // 第 3 波: 〈業火〉の烈炎 (Turn.cs:1522・軽減無視・烈炎を 0 へ)
                    if (s.cPain != 0 && s.php <= 0) s.php = 1;
                    AxHeat.AshenSave(ref s, T);
                    s.ctxHpOn = 0;
                    VescaFx.OnHit(ref s, taken, T);             // 第 4 波: ApplyVescaOnHitEffects (大出血・最大 HP の削り・処刑人の烙印・Turn.cs:1538)
                    RestB.CheckOath(ref s);
                    AxShield.CheckBeat(ref s, T);
                    if (s.vBite > 0 && taken > 0) { s.cx.lsRunMax = s.pmax; s.cx.lsRunHp = s.php; s.runPmax = s.pmax; }   // [cmbfix] BOT の UseBestHeal が読む run.playerMaxHP も (Turn.cs:345)   // 〈天与の剣〉は run の最大 HP・HP も書く (Turn.cs:345)   // [F-cx]
                    if (counterFixed > 0) { int dgBefC = s.ehp; int cf = Fx.Final(ref s, counterFixed, T); s.ehp = s.ehp - cf > 0 ? s.ehp - cf : 0; if (DiagGpu.Lane0(ref s)) s.dgOther += dgBefC - s.ehp; Fx.Mark(ref s, AxGeneric.Blade); }   // 反撃固定 (HpLossDiag.Lose・Turn.cs:1541)
                    // 敵の OnPostDealDamage (Turn.cs:1546): 〈吸血〉 = 通った主攻撃 ÷2 を回復 (ReduceEnemyHeal)
                    if (s.epDisabled <= 0 && (flags & EnemyFx.Lifesteal) != 0 && loss > 0) { if (s.ehp < s.emax && loss / 2 > 0) EnemyFx.Mark(ref s, EnemyFx.Lifesteal); EnemyFx.HealEnemy(ref s, loss / 2); }
                }
            }
            s.ctxHpOn = 0;   // ctx.playerCurrentHP = playerHP (1 回目の攻撃の後 Turn.cs:1551・収支 :1755。 ctx だけの回復はここで消える)
            // 敵〈多頭攻撃〉(Turn.cs:1561-1640): ブロックの個数 > 攻撃の個数のターン、 1 回目と同じ攻撃値でもう 1 回 (ブロックは全額・敵の OnPreDealDamage は鳴らない・致死の見込みは主攻撃だけ)
            bool attacked2 = false;
            if (attacked && s.chal.twinAtk == 0 && s.eDouble != 0 && !PairFx.Alive(ref s) && blockDice > attackDice && atk > 0) s.sAtk = atk;   // [rest-a] _secondaryAtkThisTurn = enemyAtkValue (Turn.cs:1567・HP 0 や無敵でも書く)
            if (attacked && s.chal.twinAtk == 0 && s.eDouble != 0 && !PairFx.Alive(ref s) && blockDice > attackDice && atk > 0 && s.php > 0 && !invincible)   // [rest-a] 2 体目が生きている間は鳴らない (Turn.cs:1561)
            {
                attacked2 = true; EnemyFx.Mark(ref s, EnemyFx.MultiHead);
                int sl = atk - blockSum > 0 ? atk - blockSum : 0;
                AxShield.ProcessReceive(ref s, ref sl, T);
                int savedShield2 = s.shield;
                int estSec = AxShield.EstimateLoss(ref s, sl, guardPct, mode, term, false, atk, false, T, out _);
                if (estSec >= s.php && s.php > 0)
                {
                    int idx = s.parrySucc < 3 ? s.parrySucc : 3;
                    if ((int)(Draw(s.salt, K[TI.K_Parry], RngIdx(s.combatSeq, s.turn, 4)) >> 40) < T[TI.ParryThr + idx])
                    {
                        s.parrySucc++; invincible = true; s.pendingDesperate = 1; sl = 0;
                        s.shield = savedShield2;
                    }
                }
                if (!invincible)
                {
                    int sa1 = s.shAbsAtk;   // [rest-b]
                    AxShield.ApplyLossMods(ref s, ref sl, T);
                    RestB.Reflect(ref s, atk < blockSum ? atk : blockSum, s.shAbsAtk - sa1, T);   // [rest-b]
                    if (term) { int bb = atk < blockSum ? atk : blockSum; parryBlocked += s.tw.parry < bb ? s.tw.parry : bb; }   // Turn.cs:1621
                    sl = term ? AxTerm.Guard(ref s, sl, guardPct, T) : RoleGuard(ref s, sl, mantle, guardPct, mode, T);
                    AxHeat.LampApply(ref s, ref sl, T);   // 〈無害灯〉(Turn.cs:1626・役〈守り〉の後・1 回目で使っていれば何もしない)
                    if (sl > 0) { int mh = s.cPain != 0 ? 1 : 0; s.php = s.php - sl > mh ? s.php - sl : mh; taken += sl; AxHeat.AshenSave(ref s, T); }
                    RestB.CheckOath(ref s);
                    AxShield.CheckBeat(ref s, T);
                }
            }
            s.inMirror = 0;   // _inPrimaryMirrorWindow = false (Turn.cs:1797)
            bool sAttacked = PairFx.Attack(ref s, T, K, blockSum, guardPct, mantle, mode, term, ref invincible, ref taken, ref parryBlocked);   // [rest-a] 2 体戦: 削りの写し → 2 つ目のパケット (Turn.cs:1572-1640)
            if (!sAttacked && !PairFx.Alive(ref s) && s.chal.twinAtk != 0 && attacked && s.php > 0 && s.cbStun == 0 && !invincible)
            {
                // 挑戦カード〈連撃〉2 回目の攻撃パケット (Turn.cs:1589-1636)
                sAttacked = true;
                int a = s.sAtk;
                int sl = a - blockSum > 0 ? a - blockSum : 0;
                AxShield.ProcessReceive(ref s, ref sl, T);
                int savedShield2 = s.shield;
                int estSec = AxShield.EstimateLoss(ref s, sl, guardPct, mode, term, false, a, false, T, out _);
                if (estSec >= s.php && s.php > 0)
                {
                    int idx = s.parrySucc < 3 ? s.parrySucc : 3;
                    if ((int)(Draw(s.salt, K[TI.K_Parry], RngIdx(s.combatSeq, s.turn, 4)) >> 40) < T[TI.ParryThr + idx])
                    {
                        s.parrySucc++; invincible = true; s.pendingDesperate = 1; sl = 0;
                        s.shield = savedShield2;
                    }
                }
                if (!invincible)
                {
                    int sa1 = s.shAbsAtk;
                    AxShield.ApplyLossMods(ref s, ref sl, T);
                    RestB.Reflect(ref s, a < blockSum ? a : blockSum, s.shAbsAtk - sa1, T);
                    if (term) { int bb = a < blockSum ? a : blockSum; parryBlocked += s.tw.parry < bb ? s.tw.parry : bb; }
                    sl = term ? AxTerm.Guard(ref s, sl, guardPct, T) : RoleGuard(ref s, sl, mantle, guardPct, mode, T);
                    AxHeat.LampApply(ref s, ref sl, T);
                    if (sl > 0) { int mh = s.cPain != 0 ? 1 : 0; s.php = s.php - sl > mh ? s.php - sl : mh; taken += sl; AxHeat.AshenSave(ref s, T); }
                    RestB.CheckOath(ref s);
                    AxShield.CheckBeat(ref s, T);
                }
            }
            s.kPreDef = (attacked ? (attacked2 ? 2 * atkPreDef : atkPreDef) : 0) + (sAttacked ? s.sPre : 0); s.kHpLoss = taken; s.prevHpLoss = taken;   // [rest-a] 2 体目の防御の前の攻撃も (Turn.cs:1673)   // MutualKeys.EnemyAtkPreDefense / HpLossFromEnemy (Turn.cs:1671-1673)
            if (DiagGpu.Lane0(ref s) && taken > 0) s.dgTaken += taken;
            if (!invincible && taken <= 0 && jgA > 0) AxShield.JustGuard(ref s, jgA, jgG, T);   // 【ジャスト防御】(Turn.cs:1675)
            // 攻撃の後に品が預けた敵へのダメージ (Turn.cs:1701-1702・HpLossDiag.Lose なので最終与ダメージ倍率が掛かる)
            if (s.pend > 0) { int dgBefP = s.ehp; int pd = Fx.Final(ref s, s.pend, T); s.ehp = s.ehp - pd > 0 ? s.ehp - pd : 0; s.pend = 0; if (DiagGpu.Lane0(ref s) && dgBefP > s.ehp) DiagGpu.AttrFixed(ref s, dgBefP - s.ehp, 0, s.dgPendBleedPress, s.dgPendBleedOther, s.dgPendPoisonDet, s.dgPendOther); }
            if (DiagGpu.Lane0(ref s)) { s.dgPendBleedPress = 0; s.dgPendBleedOther = 0; s.dgPendPoisonDet = 0; s.dgPendOther = 0; }
            AxPoison.SlowBladeExec(ref s);   // 〈遅効の毒刃〉: 解決中に起爆したターンの劇症後の処刑 (Turn.cs:1703)
            if (s.rlYacht == 0) VescaFx.Clamp(ref s, T, eb);   // 第 4 波: 〈天与の才〉の踏みとどまり 2 回目 (Turn.cs:1716・反射と反撃固定の後)
            s.resolving = 0;
            // [M10] ターン中の援護与ダメージを navDealt (s.lastPD) および収支 (balance) へ算入する
            if (s.sup.turnDmg > 0) s.lastPD += s.sup.turnDmg;
            // 収支 → 敵の OnRollWin (プレイヤーの収支マイナス) / OnRollLose (プラス)・Turn.cs:2014
            int balance = dealt + dealtFixed + s.sup.turnDmg - taken;
            int hpBeforeBal = s.php;
            if (s.epDisabled <= 0 && balance != 0)
            {
                EnemyFx.Balance(ref s, flags, balance, invincible, T);
                BossFx.Balance(ref s, T, eb, balance);   // 第 3 波: 〈焦土契約〉(OnRollWin)
                VescaFx.Balance(ref s, T, eb, balance);  // 第 4 波: 〈解析演算〉(OnRollLose・回避率 +2%)
                if (balance > 0) EnemyFx.Mark(ref s, flags & (EnemyFx.Rampage | EnemyFx.CounterStance));
            }
            if (hpBeforeBal > 0 && s.php <= 0) AxHeat.AshenSave(ref s, T);
            RestB.CheckOath(ref s);
            AxShield.CheckBeat(ref s, T);
            if (term) AxTerm.Finish(ref s, T, parryBlocked);   // SettleParry → FinishTerminalTurn (Turn.cs:1768-1770)
            // ── 7. FinishTurnCommon: 〈死の宣告〉(fixedDamageToPlayer ≥ 999 → HP 0・Turn.cs:69) → OnTurnEnd (品は解決の外 = 敵の HP を直に減らす) → 敵の OnTurnEnd ──
            int hpBeforeDs = s.php;
            if (s.fixedToPlayer >= 999 && s.ehp > 0 && !invincible) s.php = s.cPain != 0 && s.php > 0 ? 1 : 0;
            if (hpBeforeDs > 0 && s.php <= 0) AxHeat.AshenSave(ref s, T);
            AxDie.LastStand(ref s, T);   // [rest-c] TryLastStandRevive (Turn.cs:80): 墓標の賽
            CxFx.LastStand(ref s, T);   // ラストスタンド (Mechanics.cs:419・墓標の後)   // [F-cx]
            RestB.CheckOath(ref s);
            AxShield.CheckBeat(ref s, T);
            bool lethal = s.php <= 0;   // combatLethalThisTurn (ターン終了の回復 = 〈燐晶〉で蘇生させない・Turn.cs:85・192)
            s.isWon = balance > 0 ? 1 : 0;
            s.vCmHp = s.ehp; s.vCmOn = 1; s.vCmPhp = s.php;   // 第 4 波: OnTurnEnd の間、 CombatManager の enemyHP は FinishTurnCommon の頭の値 (品の直接の削りは ctx だけ・SyncHPFromContext は Turn.cs:155)
            Fx.Fire(ref s, Fx.TTurnEnd, 0, false, T);
            s.ehpTE = 0;
            int phpTE = s.php;   // [rest-b] ctx.playerCurrentHP (OnTurnEnd の回復の後・致死の確定はこの後 = 敵の OnTurnEnd は回復した値を読む)
            if (lethal) s.php = 0;
            int dgPhpTE = s.php;
            if (s.epDisabled <= 0) { RestB.TurnEnd(ref s, T, eb, invincible, phpTE, lethal); /* [rest-b] */ BossFx.TurnEnd(ref s, T, eb, invincible); EnemyFx.TurnEnd(ref s, flags, invincible, T); VescaFx.TurnEnd(ref s, T, eb, invincible); }   // 〈割れる装甲〉〈積み上がる装甲〉〈巌の意志〉〈13番目の宣告〉・第 3 波のボス・第 4 波のヴェスカ (同じ敵が 2 つ以上を持たない)
            s.vCmOn = 0;
            if (term) AxTerm.SettleKill(ref s);   // SettleTerminalKillBonus (Turn.cs:104・ターンの終わりの削りで倒れた)
            int cxSwap = s.vSwap;   // [F-cx] 段の入れ替えは SyncHPFromContext を通す (Turn.cs:112)
            VescaFx.SettleReserved(ref s, T);     // 第 4 波: 〈連続実験〉が予約した段の入れ替え (Turn.cs:107・プレイヤーの HP に依らない)
            CxFx.TurnEnd(ref s, T, cxSwap != 0, invincible);   // 〈中毒〉(Turn.cs:124)・〈不完全な修復〉の削り (Turn.cs:135)・〈深淵の洗礼〉(Turn.cs:144)   // [F-cx]
            if (s.fmSelf > 0 && s.php > 0 && (cxSwap != 0 ? s.ehp : s.vCmHp) > 0 && !invincible) { int mh = s.cPain != 0 ? 1 : 0; s.php = s.php - s.fmSelf > mh ? s.php - s.fmSelf : mh; }   // [F-cmb] 層の修飾の毎ターン自傷 (Turn.cs:144)
            if (!lethal)
            {
                if (s.php <= 0) AxHeat.AshenSave(ref s, T);
                if (s.php <= 0) { AxDie.LastStand(ref s, T); CxFx.LastStand(ref s, T); }
                RestB.CheckOath(ref s);
                AxShield.CheckBeat(ref s, T);
            }
            if (DiagGpu.Lane0(ref s) && !lethal && dgPhpTE > s.php) s.dgTaken += dgPhpTE - s.php;
            if (lethal) s.php = 0;
            PairFx.TurnEnd(ref s);                // [rest-a] 〈黎明〉の写し (Turn.cs:91-100)・1 体目が倒れたら 2 体目は 0 (:224)
            AxDie.TurnEnd(ref s);                 // DiePassives.OnTurnEnd (Turn.cs:219): 拾い物・古銭のゴールド
            if (DiagGpu.Lane0(ref s))
            {
                if (s.bleed > s.dgBldPeak) s.dgBldPeak = s.bleed;
                if (s.hMeter > s.dgHeatPeak) s.dgHeatPeak = s.hMeter;
                if (s.turn == 1) { s.dgTurnMask |= 1; s.dgBldT1 = s.bleed; s.dgHeatT1 = s.hMeter; }
                else if (s.turn == 2) { s.dgTurnMask |= 2; s.dgBldT2 = s.bleed; s.dgHeatT2 = s.hMeter; }
                else if (s.turn == 3) { s.dgTurnMask |= 4; s.dgBldT3 = s.bleed; s.dgHeatT3 = s.hMeter; }
                else if (s.turn == 5) { s.dgTurnMask |= 8; s.dgBldT5 = s.bleed; s.dgHeatT5 = s.hMeter; }
            }
            VescaFx.TryAdvance(ref s, T);         // 第 4 波: TryAdvanceVescaChain (Turn.cs:220・敵の HP 0・プレイヤーが生きている)
            RestB.PainEnd(ref s);                 // [rest-b] 〈痛覚遮断剤〉の強化攻撃終了後・戦闘未完了の死 (Turn.cs:226-237)
            if (s.php <= 0 || s.ehp <= 0) s.done = 1;
            if (CxFx.Fleeing(ref s) && s.done == 0) { s.done = 1; s.cx.fled = 1; }   // 逃げる: 生き残っていれば離脱 (Turn.cs:1776)   // [F-cx]
            if (s.done != 0) { CxFx.End(ref s); AxGeneric.EndBattle(ref s); }   // 〈泉の祝福〉(Finish.cs:99)・〈狩人の誓約剣〉強敵撃破回復 (Finish.cs:133)   // [F-cx]
            if (s.done != 0) { Fx.Fire(ref s, Fx.TBattleEnd, 0, false, T); s.desperateNow = 0; s.pendingDesperate = 0; BossFx.EndBattle(ref s); Tac.BattleEnd(ref s); /* [F-tac] */ RestB.BattleEnd(ref s); }   // [rest-b] 〈二度点きの燐寸〉の OnBattleEnd   // FinishCombat → OnBattleEnd (金の軸) → EndBossDown → LethalParry.ResetCombat
        }

        /// <summary>ApplyRoleGuard: 役〈守り〉＋〈瘴気の外套〉(ライブ毒 8 以上で −25%)。 1 回目・〈多頭攻撃〉の 2 回目とも同じ。</summary>
        internal static int RoleGuard(ref St s,   // [rest-a] internal (PairFx.Attack)
             int loss, bool mantle, int guard, int mode, ArrayView<int> T)
        {
            int effGuard = AxPoison.LiveGuardPct(ref s, guard, T, out bool mantleNow);
            if (effGuard <= 0 || loss <= 0) return loss;
            if (mantleNow) Fx.Mark(ref s, AxPoison.Mantle);
            loss = mode == 0 ? SoftF.MulRound(Interop.FloatAsInt(FX.Sub(1f, FX.Div((float)effGuard, 100f))), loss) : PctRound(loss, 100 - effGuard);   // Mathf.RoundToInt(taken × (1 − % / 100))
            return loss < 0 ? 0 : loss;
        }

        // ── 整数の式 (patches/int_rounding.patch と同じ・mode 1): 倍率を % の整数で持ち、 丸めは最後の 1 回 (偶数へ) ──
        public static int IntAttack(uint curveBits, int raw, int guardPct, int openPct)
        {
            int pct = SoftF.ToInt(SoftF.MulToBits(curveBits, 100), 2);   // Mathf.RoundToInt(1.30f * 100f) = 130
            long num = (long)raw * pct * guardPct * openPct;
            return (int)RoundDivEven(num, 1000000);
        }
        public static long RoundDivEven(long num, long den)
        {
            long q = num / den, r = num % den;
            if (r * 2 > den || (r * 2 == den && (q & 1) == 1)) q++;
            return q;
        }
        internal static int PctRound(int x, int pct) => (int)RoundDivEven((long)x * pct, 100);

        public static int DefApply(int damage, int defense)
        {
            if (damage <= 0 || defense <= 0) return damage;
            long den = (long)CombatSystem.DefenseFormula.RmaxDen * (defense + CombatSystem.DefenseFormula.K);
            long num = den - (long)CombatSystem.DefenseFormula.RmaxNum * defense;
            long nn = damage * num + den - 1;
            if ((ulong)(nn | den) <= 0xFFFFFFFFUL) return (int)((uint)nn / (uint)den);
            return (int)(nn / den);
        }

        public static int SnapField(ref St s, int f)
        {
            if (f >= 138 && f < 138 + PairFx.SnapCount) return PairFx.SnapField(ref s, f - 138);   // [rest-a]
            if (f >= 138 + PairFx.SnapCount && f < 138 + PairFx.SnapCount + AxDie.SnapCount) return AxDie.SnapField(ref s, f - 138 - PairFx.SnapCount);   // [rest-c] 賽 138〜
            if (f >= 138 + PairFx.SnapCount + AxDie.SnapCount && f < 138 + PairFx.SnapCount + AxDie.SnapCount + RestB.SnapCount) return RestB.SnapField(ref s, f - 138 - PairFx.SnapCount - AxDie.SnapCount);   // [rest-b] 144〜
            if (f >= 138 + PairFx.SnapCount + AxDie.SnapCount + RestB.SnapCount && f < Snap.N) return Tac.SnapField(ref s, f - 138 - PairFx.SnapCount - AxDie.SnapCount - RestB.SnapCount);   // [F-tac]
            switch (f)
            {
                case 0: return s.turn; case 1: return s.php; case 2: return s.ehp; case 3: return s.charge; case 4: return s.shield;
                case 5: return s.eBonus; case 6: return s.cCrit; case 7: return s.cShuffle; case 8: return Snap.PileOf(s.draw); case 9: return Snap.PileOf(s.discard);
                case 10: return Snap.PileOf(s.hand); case 11: return s.escDelay; case 12: return s.epDisabled; case 13: return s.desperateNow; case 14: return s.parrySucc;
                case 15: return s.lastCand; case 16: return s.lastRank;
                // 段取り 4a: 秘宝の欄 (軸ごとに後ろへ足す・PORTING.md)
                case 17: return s.fxSig; case 18: return s.bleed; case 19: return s.bSoulPend; case 20: return s.bSickReady; case 21: return s.bSickCur;
                // 取りまとめ 1 (第 1 波): 毒 → 充電 → シールド (帯の順・波ごとに後ろへ足す)
                case 22: return s.poison; case 23: return s.pDet; case 24: return s.pCenser; case 25: return Fx.TurnN(s.turn, s.pMagN, s.pMagNT);
                case 26: return s.chgRebB; case 27: return s.chgFour; case 28: return s.chgFourPend; case 29: return s.chgLeak; case 30: return s.chgLentTally; case 31: return s.chgGauge;
                case 32: return s.finalPct; case 33: return s.shJgN; case 34: return s.shStrainStk; case 35: return s.shVetStk;
                // 第 2 波: 会心 (帯の順・36 番から)
                // 取りまとめ 2 (第 2 波): 会心 36〜40 → 臨界 41〜49 (帯の順) → 端子の流れ 50〜60 → 敵のパッシブ 61〜69 (帯の外・波の中で後ろへ)
                case 36: return s.crRenki; case 37: return s.crTotal; case 38: return s.crLapis; case 39: return s.crScab; case 40: return (int)Interop.FloatAsInt(s.crOneFlash);
                case 41: return s.hMeter; case 42: return s.hThr; case 43: return s.hTotal; case 44: return s.hBurstT; case 45: return s.hStack; case 46: return s.hKiln;
                case 47: return s.hArs; case 48: return s.hWhet; case 49: return s.hMold;
                //   端子の 50〜59 は基本でない札を持つ戦闘だけ (GPU の基本の道は山札の状態を持たない)・会心の回数 (crit.total) は 37 と同じ欄
                case 50: return s.termOn == 0 ? 0 : Snap.PileOf(s.perm); case 51: return s.termOn == 0 ? 0 : s.ts.stored; case 52: return s.termOn == 0 ? 0 : s.ts.storedNext;
                case 53: return s.termOn == 0 ? 0 : s.ts.extraNext; case 54: return s.termOn == 0 ? 0 : s.ts.foundry; case 55: return s.termOn == 0 ? 0 : s.ts.firedTotal;
                case 56: return s.termOn == 0 ? 0 : s.ts.disposedTotal; case 57: return s.termOn == 0 ? 0 : s.ts.mains; case 58: return s.termOn == 0 ? 0 : AxTerm.GaugeHash(ref s.ts);
                case 59: return s.termOn == 0 ? 0 : AxTerm.OscHash(ref s.ts); case 60: return s.ts.roleCount;
                case 61: return s.enemyDef; case 62: return s.pmax; case 63: return s.eTotal; case 64: return s.nbRamp; case 65: return s.nbCounter;
                case 66: return s.nbCurse; case 67: return s.nbTrap; case 68: return s.golemWill; case 69: return s.cDecree;
                // 第 3 波: 役・援護 70〜78
                case 70: return s.ts.roleStreak; case 71: return s.ts.roleLast; case 72: return s.sup.ammo; case 73: return s.sup.landedBattle; case 74: return s.sup.turnDmg;
                case 75: return s.nbBlock; case 76: return s.nbStun; case 77: return s.nbAtkCut; case 78: return s.sup.aimPct | (s.sup.windProg << 8) | (s.sup.chaliceProg << 16) | (s.sup.sheafProg << 24);
                // 第 3 波: 汎用 79
                case 79: return s.gBlade != 0 ? s.gKen : 0;
                // 第 3 波: 武器 80〜88
                case 80: return s.wBlood; case 81: return s.wPerm; case 82: return s.wStreak; case 83: return s.wReady; case 84: return Fx.TurnN(s.turn, s.wBrkN, s.wBrkT);
                case 85: return s.wChain; case 86: return (int)Interop.FloatAsInt(s.dicePct); case 87: return s.wpn; case 88: return s.penNegate;
                // 第 3 波: ボス 89〜100
                case 89: return s.bGauge; case 90: return s.bGaugeMax; case 91: return s.bPend; case 92: return s.bOff; case 93: return s.bBonusPct; case 94: return s.bExtUsed;
                case 95: return s.bMiasma; case 96: return s.bMirror; case 97: return s.bBlaze; case 98: return s.bScorch; case 99: return s.bAshUntil; case 100: return s.bActive;
                // 第 4 波: 山札 101〜107 (帯の順・AxDeck.SnapField)
                case 101: case 102: case 103: case 104: case 105: case 106: case 107: return AxDeck.SnapField(ref s, f - 101);
                // 第 4 波: 振り直し 108〜115 (帯の外の流れ・AxReroll.Capture と同じ並び)
                case 108: return s.rrTurn; case 109: return s.rrCombat; case 110: return s.cbFree; case 111: return s.nbFree; case 112: return s.rrDone; case 113: return AxRole.Snap113(ref s);
                case 114: return s.rrUs != 0 ? s.rrCur : 0; case 115: return s.rrUs != 0 ? s.rrEv : 0;   // [診断] 大事なターンの効用 (--us の時だけ・本物の側の出し直しが重い)
                // 第 4 波: ヴェスカ 116〜137 (帯の外の流れ・VescaTables.Capture と同じ並び)
                case 116: return s.eIdx; case 117: return s.vShield; case 118: return s.vAbs; case 119: return (int)Interop.FloatAsInt(s.vRefl); case 120: return s.vMBleed;
                case 121: return (int)Interop.FloatAsInt(s.vDodge); case 122: return s.vDodgeCd; case 123: return s.vDouble; case 124: return s.vThr; case 125: return s.vHealHalved;
                case 126: return s.vHealT; case 127: return s.vFistPend; case 128: return s.vFistStk; case 129: return s.vLastStage; case 130: return s.tPend; case 131: return s.tLast;
                case 132: return s.tRing; case 133: return s.cStop; case 134: return (int)s.vStop; case 135: return s.vRT; case 136: return s.vDrawn; default: return s.termWhet;
            }
        }

        /// <summary>カーネル: 糸 i が戦闘 first + i を最後まで回す。 out = [勝ち, ターン, 自HP, 敵HP, ハッシュ下位, 上位]。 trace は Snap を毎ターン (traceOn のとき)。
        /// ハッシュも traceOn の時だけ畳む (traceOn = 0 なら Snap.Seed のまま・読む所は Verify だけで、 いつも trace つき)。</summary>
        public static void Kernel(Index1D i, ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> outp, ArrayView<int> trace,
                                  ulong master, int first, int count, int traceOn, int mode)
        {
            int ii = i;
            if (ii >= count) return;
            int c = first + ii;
            int enemy = c % T[TI.EnemyStarts];   // 第 4 波: 始める敵 (ヴェスカの vesca1 は段 1 だけ・ほかは敵の数のまま)
            var s = new St();
            Init(ref s, master, c, enemy, T, K, 0);
            ulong h = Snap.Seed;
            for (int g = 0; g < MaxTrace && s.done == 0; g++)
            {
                Turn(ref s, enemy, T, K, mode, 0, 0, trace, -1, false);
                if (traceOn != 0)   // 毎ターンの記録とハッシュは突き合わせ (trace) の時だけ (欄の数 × 毎ターンの畳み込みが、 速さを測る時の 2 割を占めていた・PORTING §8)
                    for (int f = 0; f < Snap.N; f++)
                    {
                        int v = SnapField(ref s, f);
                        h = Snap.Fold(h, v);
                        trace[((long)ii * MaxTrace + g) * Snap.N + f] = v;
                    }
            }
            long o = (long)ii * OutStride;
            Write(ref s, outp, o, h);
        }

        /// <summary>書き出しの 1 戦闘分 (2 つのカーネルと端子のカーネルで同じ)。 持ち物の入れ物 (St.fx) を超えた戦闘は勝ちの欄を −1 にする (Gpu.Run が止める)。</summary>
        static void Write(ref St s, ArrayView<int> outp, long o, ulong h)
        {
            // 勝ちの欄の −1 入れ物・撃 5 つ / −2 混乱の満タンの表 / −3 効果の中の出来事が 4 つ (移していない道・Gpu.Run が止める)
            outp[o] = s.fxOver != 0 ? -s.fxOver : s.php > 0 && s.ehp <= 0 ? 1 : 0; outp[o + 1] = s.turnsRun; outp[o + 2] = s.php; outp[o + 3] = s.ehp;
            outp[o + 4] = (int)(uint)h; outp[o + 5] = (int)(uint)(h >> 32);
            for (int w = 0; w < Fx.FiredWords; w++) outp[o + OutFired + w] = (int)Fx.FiredWord(ref s, w);
            outp[o + OutEnemy] = s.eFired;
            outp[o + OutBoss] = s.bFired;
            for (int w = 0; w < AxTerm.CardWords; w++) outp[o + OutCard + w] = (int)AxTerm.CardWord(ref s, w);
            outp[o + OutVesca] = s.vFired; outp[o + OutVesca + 1] = s.vFired2;
            AxDie.Write(ref s, outp, o + OutDie);   // [rest-c]
            RestB.Write(ref s, outp, o + OutRB);   // [rest-b]
            Tac.Write(ref s, outp, o + OutTac);   // [F-tac]
        }

        /// <summary>端子の流れのカーネル (基本でない札を持つ戦闘・KernelSuper と同じ形)。 ターンは同じ SimKernel.Turn を term = true で (第 3 波でまとめた)。
        /// カーネルを分けるのは、 基本のカーネル (term = false の定数で端子の分が落ちる) を小さいまま (読み込み・速さ) にしておくため。 O1 (PORTING §8-1) なので呼び出しをまたぐ ref St は安全。</summary>
        public static void KernelSuperTerm(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> outp, ArrayView<int> trace, ArrayView<int> dbg,
                                           ulong master, int first, int count, int traceOn, int mode)
        {
            int ii = Grid.GlobalIndex.X >> 5;
            int lane = Warp.LaneIdx;
            if (ii >= count) return;
            int c = first + ii;
            int enemy = c % T[TI.EnemyStarts];   // 第 4 波: 始める敵 (ヴェスカの vesca1 は段 1 だけ・ほかは敵の数のまま)
            ref St s = ref SharedMemory.Allocate<St>(1)[0];   // St はワープで 1 つ (下の KernelSuper の注)
            Init(ref s, master, c, enemy, T, K, 1);
            ulong h = Snap.Seed;
            for (int g = 0; g < MaxTrace && s.done == 0; g++)
            {
                Turn(ref s, enemy, T, K, mode, 1, lane, dbg, traceOn != 0 && g < T[TI.DbgTurns] ? ((long)ii * T[TI.DbgTurns] + g) * T[TI.DbgStride] : -1, true);
                if (traceOn != 0)
                    for (int f = 0; f < Snap.N; f++)
                    {
                        int v = SnapField(ref s, f);
                        h = Snap.Fold(h, v);
                        if (lane == 0) trace[((long)ii * MaxTrace + g) * Snap.N + f] = v;
                    }
            }
            if (lane != 0) return;
            Write(ref s, outp, (long)ii * OutStride, h);
        }

        /// <summary>段取り 3 のカーネル: 1 ワープ (32 本) が戦闘 first + (糸の番号 ÷ 32) を最後まで回す。 盤面は 32 本とも同じ値を持ち (分岐がそろう)、
        /// 配線の候補だけを手分けする。 書き出しは 0 番の本だけ。 dbg = 候補ごとの効用 (traceOn の時・[戦闘][ターン][32])。
        /// **St はワープで 1 つ** (群の共有メモリ・群 = 1 ワープで起動する = Gpu.Run): 32 本が同じ番地を読み書きする (本ごとの写し 1,488 バイト × 32 を持たない・PORTING §8-1 の 7)。
        /// s に書くのは 32 本がそろって同じ命令を通る所だけ。 本ごとに値が違う所 (SuperWire.Choose・AxTerm.Bot.Choose の候補の輪の中) からは s に書かない (読むだけ・Fx.Mark も不可)。</summary>
        public static void KernelSuper(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> outp, ArrayView<int> trace, ArrayView<int> dbg,
                                       ulong master, int first, int count, int traceOn, int mode)
        {
            int ii = Grid.GlobalIndex.X >> 5;
            int lane = Warp.LaneIdx;
            if (ii >= count) return;   // ワープ単位でそろって抜ける
            int c = first + ii;
            int enemy = c % T[TI.EnemyStarts];   // 第 4 波: 始める敵 (ヴェスカの vesca1 は段 1 だけ・ほかは敵の数のまま)
            ref St s = ref SharedMemory.Allocate<St>(1)[0];
            Init(ref s, master, c, enemy, T, K, 1);
            ulong h = Snap.Seed;
            for (int g = 0; g < MaxTrace && s.done == 0; g++)
            {
                Turn(ref s, enemy, T, K, mode, 1, lane, dbg, traceOn != 0 && g < T[TI.DbgTurns] ? ((long)ii * T[TI.DbgTurns] + g) * T[TI.DbgStride] : -1, false);
                if (traceOn != 0)   // 毎ターンの記録とハッシュは突き合わせ (trace) の時だけ (上のカーネルと同じ)
                    for (int f = 0; f < Snap.N; f++)
                    {
                        int v = SnapField(ref s, f);
                        h = Snap.Fold(h, v);
                        if (lane == 0) trace[((long)ii * MaxTrace + g) * Snap.N + f] = v;
                    }
            }
            if (lane != 0) return;
            long o = (long)ii * OutStride;
            Write(ref s, outp, o, h);
        }
    }
}
