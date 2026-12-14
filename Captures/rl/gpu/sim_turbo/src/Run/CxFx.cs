// [F-cx] ランの中の戦闘で効くが 1 戦闘のカーネルに無かった物 (GPU の側)。 CPU の側 (持たせ方・表・見張り・RunState からの写し) は CxTables.cs。
//   1. 時限の効果 (EventSystem/TimedEffects): 〈使命感〉〈罪悪感〉= TerminalCards.cs:1026-1027 (TerminalEnv の cardDieBonus / blockDieCut・BOT も同じ Resolve)
//      OnRoll (Turn.cs:615・振り直しの後・配線の前) = 〈啓示〉〈星の加護〉〈時の凝視〉〈感傷〉/ CombatStart (CombatManager.cs:785) = 〈解放者〉〈共助〉〈呪いの渇き〉〈亡者の招待〉/
//      OnTurnEnd (Turn.cs:124) = 〈中毒〉/ CombatEnd (Finish.cs:99) = 〈泉の祝福〉/ 〈徒労〉= Damage.cs:172 (主攻撃)・HpLossDiag.cs:65 (ほかの口 = Fx.Final)・BOT は Combat.cs:751
//      被ダメ (ApplyLossDamageModifiers・Damage.cs:341 〈亡者の招待〉→ :357 〈共助〉)・回復 (CombatManager.cs:271 〈呪いの渇き〉= healHalved)
//   2. 整備盤 (標準の完成盤 = 本番のワーカー): 防御 +3 (SimTables の PlayerDefBase が読む)・与ダメ +10% (Damage.cs:67・BOT は Combat.cs:781)・
//      攻撃端子調律 (Turn.cs:793・886・BOT は Combat.cs:1071)・ラストスタンド (Mechanics.cs:419 → LastStand.cs:115)
//   4. 門の欠け (GateFlaws.cs): 〈不完全な修復〉= 回復 ×0.5 (CombatManager.cs:280)・毎ターン終わり 最大 HP × 2% (Turn.cs:136) / 〈不完全な起動〉= 撃ごと −12% (Turn.cs:966・BOT は Combat.cs:680) /
//      〈不完全な転移〉= ブロック −30% (Terminals.cs:194・FinalBlockSum・BOT は JustGuardForecast)
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。 表は T の最後の区間 (T[T.Length − 1] = 区間の先頭・CxTables.Append)。
using ILGPU;
using TDR = EventSystem.TimedEffects.TimedDebuffRule;

namespace GpuSim
{
    public partial struct St
    {
        public CxSt cx;   // [F-cx]
    }

    /// <summary>[F-cx] 戦闘の頭に入れる値 (CxBridge.Fill か突き合わせの式 CxFx.Begin) と戦闘の中の状態。</summary>
    public struct CxSt
    {
        public int on;        // 時限の効果の旗 (CxFx.B*)
        public int dm;        // ctx.playerDiceMax (〈啓示〉〈星の加護〉〈時の凝視〉の上限)
        public int flaws;     // run.gateFlaws (GameLoop.GateFlaw の bit)
        public int boon;      // run.gateBoon (GameLoop.GateBoons の 32-bit パック)
        public int meta;      // 整備盤が効く (1 = 標準の完成盤の効き・CxTables の見張りが他を止める)
        public int ls;        // ラストスタンドが使える (盤にある・まだ使っていない・灯火に譲らない)
        public int lsRunMax;  // run.playerMaxHP (ラストスタンドが半分にする値)
        public int flee;      // 追跡者の戦闘で逃げる (戦闘の頭の run の HP ÷ 最大 HP < PursuerFleeHpRatio・1 ターン目に逃げる)
        public int fled;      // [出力] 逃げて終わった (CombatResult.playerFled)
        public int fRed, fSelf, fHeal;   // 層のデバフ (GameManager.ActiveModifier・深さ 5/6): 敗北時の被ダメ −N・毎ターンの自傷・敵の毎ターンの回復
        // ── 以下は Begin が決める・戦闘の中で動く ──
        public int toil, card, blockCut, halve, metaBits, perDie, lsUsed, lsRunHp, stageStart, lastShuf;
    }

    public static class CxFx
    {
        // 時限の効果の旗 (CxTables.Ids と同じ並び)。 BGazeFirst = 時限バフの表で〈時の凝視〉が〈星の加護〉より前 (OnRoll は表の順に掛かる・この 2 つだけ順で結果が変わる)
        public const int BMission = 1, BAid = 2, BRevel = 4, BStar = 8, BGaze = 16, BLib = 32, BSpring = 64,
                         BPoison = 128, BDead = 256, BThirst = 512, BToil = 1024, BSent = 2048, BGuilt = 4096, BGazeFirst = 8192, BHelpless = 16384, NTimed = 13;
        public const int FRepair = 1, FIgnition = 2, FTransfer = 4;
        // 表 (CxTables.Append の並び)
        public const int Magic = 0x43580001;
        public const int X_Magic = 0, X_Mode = 1, X_Toil = 2, X_Dm = 3, X_MetaBits = 4, X_PerDie = 5, X_LsOn = 6, X_DrainBits = 7, X_IgBits = 8, X_PierceBits = 9,
                         X_RecvBits = 10, X_RevBits = 11, X_LibBits = 12, X_Poison = 13, X_FRed = 14, X_FSelf = 15, X_FHeal = 16, X_FleeBits = 17, X_TorchCode = 18, X_Size = 20;
        public const int MTimed = 1, MMeta = 2, MFlaws = 4, MFloor = 8, MPursuer = 16, MBridge = 32;

        public static int XB(ArrayView<int> T) => T[T.Length - 1];

        /// <summary>突き合わせの持たせ方 (CPU の CxTables.RefBegin と同じ式): 13 の時限の効果をそれぞれ 1/4 で。</summary>
        public static int TimedOf(int c)
        {
            ulong h = SimKernel.Mix(0x4358544DUL, (ulong)(long)c);
            int b = 0;
            for (int k = 0; k < NTimed; k++) if (((h >> (4 * k)) & 3UL) == 0UL) b |= 1 << k;
            if (((h >> 60) & 1UL) != 0UL && (b & (BStar | BGaze)) == (BStar | BGaze)) b |= BGazeFirst;
            return b;
        }
        /// <summary>突き合わせの門の欠け (3 つをそれぞれ 1/2 で)。</summary>
        public static int FlawsOf(int c) => (int)(SimKernel.Mix(0x43584657UL, (ulong)(long)c) & 7UL);

        /// <summary>SimKernel.Init の頭 (s = default の後)。 突き合わせ (表の Mode) は戦闘の番号の式で入れ、 ランの中 (Mode 0) は CxBridge.Fill が入れた値を使う。</summary>
        public static void Begin(ref St s, int c, ArrayView<int> T)
        {
            int xb = XB(T);
            if (T[xb + X_Magic] != Magic) { s.fxOver = 9; return; }   // 表の最後の区間が CxTables の物でない (後ろへ足した物がある)
            int mode = T[xb + X_Mode];
            if ((mode & MBridge) == 0) s.cx = default;   // St は群の共有メモリ (前の群の値が残る) = つなぎ (CxBridgeGpu.Fill) が入れる時だけ Init の前の値を使う
            if ((mode & MTimed) != 0) { s.cx.on = TimedOf(c); s.cx.dm = T[xb + X_Dm]; }
            if ((mode & MFlaws) != 0) s.cx.flaws = FlawsOf(c);
            if ((mode & MMeta) != 0) { s.cx.meta = 1; s.cx.ls = T[xb + X_LsOn]; s.cx.lsRunMax = T[TI.PlayerMaxHp]; }
            if ((mode & MFloor) != 0) { s.cx.fRed = T[xb + X_FRed]; s.cx.fSelf = T[xb + X_FSelf]; s.cx.fHeal = T[xb + X_FHeal]; }
            int on = s.cx.on;
            s.cx.toil = (on & BToil) != 0 ? T[xb + X_Toil] : 0;
            s.cx.card = (on & BMission) != 0 ? TDR.MissionCardDieBonus : 0;
            s.cx.blockCut = (on & BGuilt) != 0 ? TDR.GuiltBlockDieCut : 0;
            s.cx.halve = (on & BAid) != 0 ? 1 : 0;
            s.cx.metaBits = s.cx.meta != 0 ? T[xb + X_MetaBits] : 0;
            s.cx.perDie = s.cx.meta != 0 ? T[xb + X_PerDie] : 0;
            s.cx.lsUsed = 0; s.cx.lsRunHp = -1; s.cx.fled = 0;
            s.cx.stageStart = 1; s.cx.lastShuf = 0;
        }

        /// <summary>CombatContext.BeginNewTurn の〈門〉決戦調律バフ (毎ターン初期値に戻した後・OnTurnStart の前)。</summary>
        public static void GateBeginNewTurn(ref St s)
        {
            int boon = s.cx.boon;
            if (boon == 0) return;
            s.atkBonus += GameLoop.GateBoons.BloodAtk(boon);
            int rk = GameLoop.GateBoons.RelicKind(boon);
            int rt = GameLoop.GateBoons.RelicTier(boon);
            if (rk == GameLoop.GateBoons.KindCrit)
            {
                if (s.crRenki > 0)
                {
                    s.crAdd = FX.Add(s.crAdd, FX.Mul((float)s.crRenki, GameLoop.GateBoons.CritRatePerRenki(rt)));
                    s.crMul = FX.Add(s.crMul, FX.Mul((float)s.crRenki, GameLoop.GateBoons.CritMultPerRenkiOf(rt)));
                }
            }
            else if (rk == GameLoop.GateBoons.KindCharge)
            {
                int steps = s.charge / GameLoop.GateBoons.ChargeStepSize;
                if (steps > GameLoop.GateBoons.ChargeMaxSteps) steps = GameLoop.GateBoons.ChargeMaxSteps;
                if (steps > 0) s.outPool = FX.Add(s.outPool, FX.Mul((float)(steps * GameLoop.GateBoons.ChargeOutPct(rt)), 0.01f));
            }
            else if (rk == GameLoop.GateBoons.KindGold)
            {
                int gCnt = 0;
                for (int c = Band.Gold; c < Band.General && gCnt < GameLoop.GateBoons.GoldMaxRelics; c++)
                    if (Fx.Owns(ref s, c)) gCnt++;
                if (gCnt > 0)
                {
                    s.outPool = FX.Add(s.outPool, FX.Mul((float)(gCnt * GameLoop.GateBoons.GoldOutPct(rt)), 0.01f));
                    s.defAdd += gCnt * GameLoop.GateBoons.GoldDef(rt);
                }
            }
            else if (rk == GameLoop.GateBoons.KindNeutral)
            {
                s.atkBonus += GameLoop.GateBoons.NeutralAtkOf(rt);
                s.defAdd += GameLoop.GateBoons.NeutralDefOf(rt);
            }
        }

        /// <summary>CombatManager.ApplyGateTurnStart (psm.BeginTurn の直後 = 減衰・毒 Tick・OnTurnStart の後)。</summary>
        public static void GateTurnStart(ref St s, ArrayView<int> T)
        {
            int boon = s.cx.boon;
            if (boon == 0) { s.cx.stageStart = 0; return; }
            int rk = GameLoop.GateBoons.RelicKind(boon);
            int rt = GameLoop.GateBoons.RelicTier(boon);
            if (s.cx.stageStart != 0)
            {
                s.cx.stageStart = 0;
                int ss = GameLoop.GateBoons.StageShield(boon);
                if (ss > 0) AxShield.GainTop(ref s, ss, T);
                int sc = GameLoop.GateBoons.StageCharge(boon);
                if (sc > 0) AxCharge.AddCharge(ref s, sc, T);
            }
            if (rk == GameLoop.GateBoons.KindCharge)
            {
                int sh = s.charge * GameLoop.GateBoons.ChargeShieldPct(rt) / 100;
                if (sh > 0) AxShield.GainTop(ref s, sh, T);
            }
            else if (rk == GameLoop.GateBoons.KindShield)
            {
                int atk = (s.shield / GameLoop.GateBoons.ShieldStepSize) * GameLoop.GateBoons.ShieldAtkStep(rt);
                if (atk > 0) s.atkBonus += atk;
            }
        }

        public static int BleedDot(int boon, int bleed)
        {
            if (bleed <= 0 || GameLoop.GateBoons.RelicKind(boon) != GameLoop.GateBoons.KindBleed) return bleed;
            return (int)((long)bleed * (100 + GameLoop.GateBoons.BleedDotPct(GameLoop.GateBoons.RelicTier(boon))) / 100);
        }

        /// <summary>突き合わせの追跡者の戦闘 (--enemies pursuer): 戦闘の頭の HP (run の HP = CxPursuer.HpOf と同じ式) と逃げるか。 Init の --hp1 の後・hpStart の前。</summary>
        public static void StartHp(ref St s, int c, ArrayView<int> T)
        {
            int xb = XB(T);
            if ((T[xb + X_Mode] & MPursuer) == 0) return;
            s.php = 1 + (int)(SimKernel.Mix(0x43585048UL, (ulong)(long)c) % (ulong)s.pmax);
            s.cx.flee = FX.Div((float)s.php, (float)s.pmax) < Interop.IntAsFloat((uint)T[xb + X_FleeBits]) ? 1 : 0;
        }
        /// <summary>逃げるターン (1 ターン目): こちらの攻撃は無し (Turn.cs:930)・固定ダメの枠も捨てる (:1057)。</summary>
        public static bool Fleeing(ref St s) => s.cx.flee != 0 && s.turn == 1;

        /// <summary>TimedEffectManager.OnCombatStart (CombatManager.cs:785・敵の OnBattleStart と〈魔王の威圧〉の後)。 〈解放者〉: 最大 HP × 0.1 (切り上げ・1 以上) を最大と今の HP へ。 〈呪いの渇き〉: healHalved。</summary>
        public static void CombatStart(ref St s, ArrayView<int> T)
        {
            // 突き合わせのラストスタンド: 灯火に譲る (ボス戦でなく〈ちいさな灯火〉を持つ = LastStand.cs:119)。 つなぎは CxBridge.LastStandAvail が同じ規則で入れる
            if ((T[XB(T) + X_Mode] & MMeta) != 0 && s.cx.ls != 0 && s.eBoss == 0) { int tc = T[XB(T) + X_TorchCode]; if (tc > 0 && Fx.Owns(ref s, tc)) s.cx.ls = 0; }
            int on = s.cx.on;
            if ((on & BLib) != 0)
            {
                int b = SoftF.MulCeil((uint)T[XB(T) + X_LibBits], s.pmax); if (b < 1) b = 1;
                s.pmax += b; s.php = s.php + b < s.pmax ? s.php + b : s.pmax;
            }
            if ((on & BThirst) != 0) s.vHealHalved = 1;   // ctx.healHalved (ヴェスカ〈腐敗の塗り薬〉と同じ欄・戦闘の中は戻らない)
        }

        /// <summary>TimedEffectManager.OnRoll (Turn.cs:615): 時限バフの表の順 → 時限デバフの表の順。 出目は振り直しの後 (止まった面 s.wN* は変えない = NativeDice)。</summary>
        public static void OnRoll(ref St s, int nd, ref int d0, ref int d1, ref int d2)
        {
            int on = s.cx.on;
            if ((on & (BRevel | BStar | BGaze | BSent)) == 0) return;
            int dm = s.cx.dm;
            if ((on & BRevel) != 0) { d0 = d0 + 1 < dm ? d0 + 1 : dm; if (nd > 1) d1 = d1 + 1 < dm ? d1 + 1 : dm; if (nd > 2) d2 = d2 + 1 < dm ? d2 + 1 : dm; }
            if (s.turn == 1 && nd > 0)
            {
                if ((on & BGazeFirst) != 0) { if ((on & BGaze) != 0) Gaze(nd, dm, ref d0, ref d1, ref d2); if ((on & BStar) != 0) d0 = dm; }
                else { if ((on & BStar) != 0) d0 = dm; if ((on & BGaze) != 0) Gaze(nd, dm, ref d0, ref d1, ref d2); }
            }
            if ((on & BSent) != 0) { d0 = TDR.SentimentDie(d0); if (nd > 1) d1 = TDR.SentimentDie(d1); if (nd > 2) d2 = TDR.SentimentDie(d2); }
            // 〈落雷の避雷針〉で面から降ろした目 (faceIdx −1) は NativeDice が今の目を読む = 書き換えた後の目
            if (s.vRodDie == 0) s.wN0 = d0; else if (s.vRodDie == 1) s.wN1 = d1; else if (s.vRodDie == 2) s.wN2 = d2;
        }
        static void Gaze(int nd, int dm, ref int d0, ref int d1, ref int d2)   // TimeGazeEffect: 最初の最小の目を最大へ
        {
            int mi = 0, mv = d0;
            if (nd > 1 && d1 < mv) { mi = 1; mv = d1; }
            if (nd > 2 && d2 < mv) { mi = 2; mv = d2; }
            if (mv >= dm) return;
            if (mi == 0) d0 = dm; else if (mi == 1) d1 = dm; else d2 = dm;
        }

        /// <summary>端子に挿した出目 1 つが端子へ入れる量 (TerminalCards.cs:1027): 〈使命感〉+N → 防御の端子は〈罪悪感〉−N (下限 0)。 v = 振った目 (+〈打ち直し〉)。</summary>
        public static int Die(ref St s, int v, int kind)
        {
            int x = v + s.cx.card;
            return kind == (int)CombatSystem.TerminalKind.Block ? TDR.CutBlockDie(x, s.cx.blockCut) : x;
        }
        /// <summary>基本の道の端子 sIdx の挿した目の和を Die で作り直す (変えなければ raw のまま)。</summary>
        public static int SlotSum(ref St s, int kind, int sIdx, int nd, int sl0, int sl1, int sl2, int d0, int d1, int d2, int raw)
        {
            if (s.cx.card == 0 && (s.cx.blockCut == 0 || kind != (int)CombatSystem.TerminalKind.Block)) return raw;
            int sum = 0;
            if (sl0 == sIdx) sum += Die(ref s, d0, kind);
            if (nd > 1 && sl1 == sIdx) sum += Die(ref s, d1, kind);
            if (nd > 2 && sl2 == sIdx) sum += Die(ref s, d2, kind);
            return sum;
        }
        /// <summary>SuperWire.Choose の基本の札の和 (出目ごとの合計の後で差分を足す)。</summary>
        public static void BotSums(ref St s, int nd, int s0, int s1, int s2, uint kinds, int d0, int d1, int d2, ref int aSum, ref int blockRaw, ref int chargeAdd, ref ulong sums)
        {
            if (s.cx.card == 0 && s.cx.blockCut == 0) return;
            for (int i = 0; i < nd; i++)
            {
                int sl = i == 0 ? s0 : i == 1 ? s1 : s2;
                if (sl < 0) continue;
                int v = i == 0 ? d0 : i == 1 ? d1 : d2, kd = (int)((kinds >> (4 * sl)) & 15);
                int dv = Die(ref s, v, kd) - v;
                if (dv == 0) continue;
                if (kd == 0) aSum += dv; else if (kd == 1) blockRaw += dv;
                sums = (ulong)((long)sums + ((long)dv << (8 * sl)));
            }
        }
        /// <summary>基本の道の混乱ゲージの面 (GaugePips = 攻撃に挿した止まった面の和)。 時限の効果が出目を変えたら止まった面 s.wN* で数え直す。</summary>
        public static int Gauge(ref St s, int atkPips, uint kinds, int nd, int sl0, int sl1, int sl2)
        {
            if (s.cx.on == 0) return atkPips;
            int g = 0;
            if (sl0 >= 0 && ((kinds >> (4 * sl0)) & 15) == 0) g += s.wN0;
            if (nd > 1 && sl1 >= 0 && ((kinds >> (4 * sl1)) & 15) == 0) g += s.wN1;
            if (nd > 2 && sl2 >= 0 && ((kinds >> (4 * sl2)) & 15) == 0) g += s.wN2;
            return g;
        }

        /// <summary>〈徒労〉の与ダメの削り (BattleBoonRule.ApplyOutgoingCut・dmg > 0 だけ・切り捨て)。</summary>
        public static int Toil(ref St s, int dmg) => dmg > 0 && s.cx.toil > 0 ? dmg * (100 - (s.cx.toil < 100 ? s.cx.toil : 100)) / 100 : dmg;
        public static int ToilOf(ref St s) => s.cx.toil;
        public static int ToilCut(int dmg, int toil) => dmg > 0 && toil > 0 ? dmg * (100 - (toil < 100 ? toil : 100)) / 100 : dmg;

        /// <summary>ApplyLossDamageModifiers の〈亡者の招待〉(+30%・切り上げ) → 〈共助〉(1 ターン目の最初の 1 回 ÷2)。 〈不抜の聖紋〉の後・〈死相の面頬〉の前。</summary>
        public static void Taken(ref St s, ref int loss, ArrayView<int> T)
        {
            if (s.cx.fRed > 0 && loss > 0) loss -= loss < s.cx.fRed ? loss : s.cx.fRed;   // 層のデバフ〈地獄門〉(Damage.cs:333・〈亡者の招待〉の前)
            if ((s.cx.on & BDead) != 0 && loss > 0) loss += SoftF.MulCeil((uint)T[XB(T) + X_RecvBits], loss);
            if (s.cx.halve != 0 && s.turn == 1) { loss = loss / 2; s.cx.halve = 0; }
        }

        /// <summary>P1-13: EstimateLossDamage 用の副作用なし被ダメ修飾（s.cx.halve を消費しない）。</summary>
        public static void EstimateTaken(ref St s, ref int loss, ArrayView<int> T)
        {
            if (s.cx.fRed > 0 && loss > 0) loss -= loss < s.cx.fRed ? loss : s.cx.fRed;
            if ((s.cx.on & BDead) != 0 && loss > 0) loss += SoftF.MulCeil((uint)T[XB(T) + X_RecvBits], loss);
            if (s.cx.halve != 0 && s.turn == 1) loss = loss / 2;
        }

        /// <summary>FinishTurnCommon の時限の OnTurnEnd (〈中毒〉: DamagePlayerDirect) → 〈不完全な修復〉の削り (最大 HP × 率・1 以上・HP がある時だけ)。 敵の段の入れ替えの後。</summary>
        public static void TurnEnd(ref St s, ArrayView<int> T, bool swapped, bool invincible)
        {
            if (swapped) s.vCmPhp = s.php;   // 段の入れ替え (SwapEnemy の後の SyncHPFromContext) で CombatManager の HP = ctx
            int cmEhp = swapped ? s.ehp : s.vCmHp;
            // 3 つとも CombatManager の playerHP (= s.vCmPhp・OnTurnEnd の品の回復は足してある) から引いて ctx へ写す = OnTurnEnd の品の ctx だけの削りは消える (この後の SyncHPFromContext)
            int xb = XB(T);
            int minHp = s.cPain != 0 && s.vCmPhp > 0 ? 1 : 0;
            if ((s.cx.on & BPoison) != 0 && !invincible) { int d = T[xb + X_Poison]; s.vCmPhp = s.vCmPhp - d > minHp ? s.vCmPhp - d : minHp; s.php = s.vCmPhp; }
            minHp = s.cPain != 0 && s.vCmPhp > 0 ? 1 : 0;
            if ((s.cx.flaws & FRepair) != 0 && s.pmax > 0 && s.vCmPhp > 0 && cmEhp > 0 && !invincible)
            {
                uint db = (uint)T[xb + X_DrainBits];
                if ((db & 0x7FFFFFFF) != 0) { int d = SoftF.MulTrunc(db, s.pmax); if (d < 1) d = 1; s.vCmPhp = s.vCmPhp - d > minHp ? s.vCmPhp - d : minHp; s.php = s.vCmPhp; }
            }
            minHp = s.cPain != 0 && s.vCmPhp > 0 ? 1 : 0;
            if (s.cx.fSelf > 0 && s.vCmPhp > 0 && cmEhp > 0 && !invincible) { s.vCmPhp = s.vCmPhp - s.cx.fSelf > minHp ? s.vCmPhp - s.cx.fSelf : minHp; s.php = s.vCmPhp; }   // 層のデバフ〈深淵の洗礼〉の自傷 (Turn.cs:146)
        }

        /// <summary>層のデバフ〈深淵の洗礼〉の敵の毎ターンの回復 (Turn.cs:491・ApplyGuardCycle の後・〈血の楔〉が削る)。 ctx の敵の HP も写す。</summary>
        public static void FloorHeal(ref St s)
        {
            if (s.cx.fHeal <= 0 || s.ehp <= 0) return;
            int room = s.emax - s.ehp;
            EnemyFx.HealEnemy(ref s, room < s.cx.fHeal ? room : s.cx.fHeal);
            s.ehpCtx = s.ehp;
        }

        /// <summary>FinishCombat の時限の OnCombatEnd (〈泉の祝福〉: HealPlayerToFull・結果の前)。</summary>
        public static void End(ref St s) { if ((s.cx.on & BSpring) != 0) s.php = s.pmax; }

        /// <summary>TryLastStandRevive のラストスタンド (墓標の賽の後): run の最大 HP を半分 (1 以上) にし、 HP = その 15% (切り上げ・1 以上) で続ける。</summary>
        public static void LastStand(ref St s, ArrayView<int> T)
        {
            if (s.php > 0 || s.cx.ls == 0 || s.cx.lsUsed != 0) return;
            s.cx.lsUsed = 1;
            int mx = s.cx.lsRunMax / 2; if (mx < 1) mx = 1;
            int hp = SoftF.MulCeil((uint)T[XB(T) + X_RevBits], mx); if (hp < 1) hp = 1;
            s.pmax = mx; s.php = hp;
            s.cx.lsRunMax = mx; s.cx.lsRunHp = hp; s.runPmax = mx;   // [cmbfix] s.runPmax = BOT が読む run.playerMaxHP (LastStand.cs:131)   // [F-cmb2] run.playerMaxHP・HP も半分/15% (LastStand.cs:128・つなぎが run へ書き戻す)
            if (s.ctxHpOn != 0) s.ctxHp = hp;
        }

        /// <summary>ApplyWinDamageModifiers の整備盤の与ダメ % (Damage.cs:67-100): 池へ足す (撃ごとに呼ばれる = 撃の輪は撃の前の池へ戻す)。</summary>
        public static void MetaPool(ref St s)
        {
            if (s.cx.metaBits == 0) return;
            if (s.outPool <= 0f) s.outPool = 1f;
            s.outPool = FX.Add(s.outPool, Interop.IntAsFloat((uint)s.cx.metaBits));
        }
        /// <summary>BOT の OutgoingPoolNow (Combat.cs:788): outMul += metaPct × 0.01。</summary>
        public static float BotMeta(ref St s, float outMul) => s.cx.metaBits == 0 ? outMul : FX.Add(outMul, Interop.IntAsFloat((uint)s.cx.metaBits));
        public static int PerDie(ref St s) => s.cx.perDie;

        /// <summary>〈不完全な起動〉の率のビット (0 = 欠けなし・BOT の st.igCut)。</summary>
        public static int IgOf(ref St s, ArrayView<int> T) => (s.cx.flaws & FIgnition) != 0 ? T[XB(T) + X_IgBits] : 0;
        /// <summary>GateFlaws.ApplyIgnitionCut: x − floor(x × 率) (x > 0 だけ)。</summary>
        public static int Ig(int x, int igBits) => igBits == 0 || x <= 0 ? x : x - SoftF.MulTrunc((uint)igBits, x);
        public static void Ignition(ref St s, ArrayView<int> T, ref int h0, ref int h1, ref int h2, ref int h3, ref int h4, ref int h5, ref int h6, ref int h7, ref int h8, ref int h9)
        {
            int ig = IgOf(ref s, T);
            if (ig == 0) return;
            h0 = Ig(h0, ig); h1 = Ig(h1, ig); h2 = Ig(h2, ig); h3 = Ig(h3, ig); h4 = Ig(h4, ig); h5 = Ig(h5, ig); h6 = Ig(h6, ig); h7 = Ig(h7, ig); h8 = Ig(h8, ig); h9 = Ig(h9, ig);
        }
        /// <summary>GateFlaws.RepairDrainAmount: floor(pmax × 率) (1 以上)。</summary>
        public static int RepairDrain(ref St s, ArrayView<int> T)
        {
            if ((s.cx.flaws & FRepair) == 0 || s.pmax <= 0) return 0;
            uint db = (uint)T[XB(T) + X_DrainBits];
            if ((db & 0x7FFFFFFF) == 0) return 0;
            int d = SoftF.MulTrunc(db, s.pmax);
            return d < 1 ? 1 : d;
        }

        /// <summary>GateFlaws.ApplyTransferPierce (FinalBlockSum の最後・錐と狂暴化の後): b − floor(b × 率)。</summary>
        public static int Pierce(ref St s, int b, ArrayView<int> T)
        {
            if ((s.cx.flaws & FTransfer) == 0 || b <= 0) return b;
            int p = SoftF.MulTrunc((uint)T[XB(T) + X_PierceBits], b);
            return b - p > 0 ? b - p : 0;
        }
    }

    /// <summary>[F-cx] ランの中の戦闘のつなぎ (担当 cmb) が St へ入れる 1 か所。 SimKernel.Init の前に呼ぶ (Init は s.cx を残す)。
    /// 値の作り方は CxBridge.FromRun (CPU・本物の RunState から) と NOTES.md の表。</summary>
    public static class CxBridgeGpu
    {
        public static void Fill(ref St s, int timedBits, int diceMax, int gateFlaws, int metaOn, int lastStandAvail, int runMaxHp, int floorRed, int floorSelf, int floorHeal, int flee, int gateBoon = 0)
        {
            s.cx.flee = flee;
            s.cx.fRed = floorRed; s.cx.fSelf = floorSelf; s.cx.fHeal = floorHeal;
            s.cx.on = timedBits; s.cx.dm = diceMax; s.cx.flaws = gateFlaws; s.cx.boon = gateBoon; s.cx.meta = metaOn; s.cx.ls = lastStandAvail; s.cx.lsRunMax = runMaxHp;
        }
    }
}
