// 第 4 波: 振り直し (CombatManager.RerollPhase) と本物の BOT (Super) の振り直しの方策 (AutoRunner.MutualRerollPolicyCore)。 帯の外の流れ (品の番号を持たない)。
// 行の対応 (ref_root/Assets/Scripts):
//   本体 = CombatSystem/CombatManager.Mechanics.cs:267-377 RerollPhase (予告の仮組み・費用 RerollCostNow :204-239・無料 FreeRerollsLeft :220・支払い NoteRerollPaid :242)
//          / Turn.cs:608 (RollDice・〈打ち直し〉の後・OnPostRoll の前) / 振り直した目は面だけ (〈打ち直し〉の +N は足し直さない = 本物のまま)
//   方策 = AutoTest/AutoRunner.Combat.cs:2066-2145 (回数の上限・役の手は振らない・大事なターン = 期待値・大きい攻撃・平均の線 + RoleRerollPips・充電の予備)
//          / :2017 BestUtilityOf = ChooseDeckWiring の最良の効用 / :2023 ExpectedBestUtilityAfterReroll (面の出方を全部・同じ多重集合は 1 回)
//   品 = 〈呼雷粉〉〈引き直しの撃鉄〉(AxCharge)・〈擦り切れた賽袋〉〈追撃の弾帯〉〈轟きの鉄球〉(AxRole.Items6d の振り直しの枝)・無料の振り直し (〈特別・対〉〈曇りの合わせ鏡〉
//        〈揃いのメトロノーム〉〈負け越しの賽〉= AxRole)・〈賽振り台〉の値引き (端子の流れ)・〈灼線鞭〉の支払いの回数 (振り直しも数える・AxCharge.Resolve5c)
// 本物の BOT の癖 (そのまま写す): 振り直しの判断の予告は敵の素の出目で組む (〈暴走〉ほかの上乗せ・役〈封じ・対〉・品の割合減・〈狂暴化〉の防御の無視を入れない・
//   enemyDiceTotal = 素の和)・攻撃力の減算 0・〈烈炎〉の予告なし。 判断の時の ctx.playerDice は前のターンの出目 (〈画竜点睛〉の振った最大 = 仮の目の最大・
//   混乱の止まった面 NativeDice = 仮の目が前のターンの出目と同じ時だけ今の面)。 〈万象の賽盆〉はまだ決まっていない (格上げなし)。
using ILGPU;
using CombatSystem;

namespace GpuSim
{
    public partial struct St
    {
        public int rrTurn, rrCombat, rrDone;     // ctx.rerollsThisTurn [perTurn]・rerollsThisCombat [persistent]・role.rerolled (この戦闘で振り直した) [persistent]
        public int rrLeft, rrRole1, rrLosing, prevHpLoss, kSupDice;   // 残り振り直し回数・役1/負け越し付与済・前T被弾・補助挿し個数
        public int cbFree, nbFree;               // 互換用
        public int rrMask;                       // このターンに振り直した出目のビット [perTurn] (〈打ち直し〉の +N が消えた出目)
        public int pd0, pd1, pd2, pdOn;          // ctx.playerDice (前のターンの最後の出目・振り直しの判断の時の NativeDice が読む)
        public int rd0, rd1, rd2;                // 振り直しの段の今の出目 (Phase が書き換える・カーネルが読み戻す)
        public int wN0, wN1, wN2;                // BOT が読む止まった面 (NativeDice・混乱の gaugePips)。 候補の輪の前に書く
        public int rrCur, rrEv, rrUs;            // rrUs = --us の時 1 / [診断] このターンの最後の大事なターンの効用 (BestUtilityOf・期待値の float のビット・Snap 107・108)
    }

    public static partial class AxReroll
    {
        /// <summary>AutoRunner の private const (AxReroll.Tables が本物と同じか確かめる)。 RerollMaxPerTurn・RerollChargeReserve。</summary>
        public const int MaxPerTurn = 1, Reserve = 6;
        /// <summary>方策の中の局所の定数 (リフレクションで読めない・本物の式の値のまま): 充電 1 の効用 (E1・大事なターン)・大きい攻撃の線。</summary>
        const float ChargeUtility = 1.2f, HeavyLine = 1.15f;

        /// <summary>ターンの頭 (BeginNewTurn の Phase B・currentBuffs = nextTurnBuffs)。</summary>
        public static void BeginTurn(ref St s) { s.rrTurn = 0; s.rrMask = 0; s.rrCur = 0; s.rrEv = 0; s.cbFree = s.nbFree; s.nbFree = 0; }

        /// <summary>戦闘開始時の振り直し回数初期化 (CombatManager.CalcInitialRerolls と完全一致)。</summary>
        public static void InitBattle(ref St s, ArrayView<int> T)
        {
            int baseRr = CombatManager.BaseRerollsPerCombat
                - ((s.cx.on & CxFx.BHelpless) != 0 ? 1 : 0)
                - (AxDie.Surcharge(ref s, T) > 0 ? 1 : 0);
            if (baseRr < 0) baseRr = 0;
            int bonus = (Fx.Owns(ref s, AxRole.PowderPouch) ? 1 : 0)
                      + (AxDie.SparkLeft(ref s, T) > 0 ? 1 : 0);
            s.rrLeft = baseRr + bonus;
            s.rrRole1 = 0; s.rrLosing = 0; s.prevHpLoss = 0;
        }

        /// <summary>FreeRerollsLeft (Mechanics.cs): この戦闘で残っている無料振り直し回数。</summary>
        static int FreeLeft(ref St s, ArrayView<int> T) => s.rrLeft > 0 ? s.rrLeft : 0;

        /// <summary>RerollCostNow (Mechanics.cs): 充電コスト廃止のため常に 0。</summary>
        static int Cost(ref St s, int n, int nth, ArrayView<int> T) => 0;

        /// <summary>RerollPhase (Mechanics.cs:267)。 s.rd0..2 = 今の出目 (書き換える)。 ワープの 32 本がそろって呼ぶ (Fx.Fire・BOT の候補の輪)。
        /// インラインのまま (term が定数で畳まれ、 基本のカーネルに端子の BOT が入らない・重い候補の輪は Choose の呼び出し)。</summary>
        public static void Phase(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int lane, ArrayView<int> dbg, bool term, int nd,
                                 int edie, bool ignoresGuard, bool berserkMul, int playerDef)
        {
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            // 25777fdd: 配線の予告と同じ式 (EnemyAttackTelegraphValue)
            int escTurn = s.turn - s.escDelay; if (escTurn < 1) escTurn = 1;
            int atk = SimKernel.TelegraphAtk(ref s, T, eb, escTurn, s.eTotal, mode, ignoresGuard, playerDef, out _);
            if (s.bDown != 0) atk = 0;
            int fc = CombatBridge.FaceN(ref s, T) /* [F-cmb2] */;
            int bg0 = s.bGauge, bgm0 = s.bGaugeMax;   // FillDownTelegraph(ref tele) は while ループの前で 1 回だけ (Mechanics.cs:298・振り直し中の OnChargeSpend で満ちても tele は変わらない)
            for (int attempt = 1; attempt <= 3; attempt++)   // 方策は 1 ターン 2 回まで (大きい攻撃・大事なターン) なので 3 回目は必ず振らない
            {
                int bgNow = s.bGauge, bgmNow = s.bGaugeMax;
                s.bGauge = bg0; s.bGaugeMax = bgm0;
                bool want = Wants(ref s, enemy, T, mode, lane, dbg, term, nd, atk, edie, ignoresGuard, berserkMul);
                s.bGauge = bgNow; s.bGaugeMax = bgmNow;
                if (!want) break;
                bool usedFree = s.rrLeft > 0;
                bool gamblePay = !usedFree && AxDie.Gamble(ref s);
                if (!usedFree && (!gamblePay || s.php <= DiePassives.GambleHpCost)) break;
                if (usedFree) s.rrLeft--;
                if (DiagGpu.Lane0(ref s)) { if (usedFree) s.dgRrFree++; else s.dgRrPaid++; }
                if (gamblePay) { s.php -= DiePassives.GambleHpCost; if (s.ctxHpOn != 0) s.ctxHp = s.php; s.dieN++; RestB.CheckOath(ref s); AxShield.CheckBeat(ref s, T); }
                s.rrDone = 1;
                int fnd = term ? s.ts.foundry : 0;   // 〈打ち直し〉の +N (ReapplyDicePenaltiesAfterReroll・ref_root_v2)
                int slCut = Chal.Active(ref s.chal) ? Chal.SinSlothDieCut(s.chal.sinMeta) : 0;
                for (int i = 0; i < nd; i++)
                {
                    int v = CombatBridge.Face(ref s, T, SimKernel.Range(0, fc, SimKernel.Draw(s.salt, K[TI.K_RerollFace], SimKernel.RngIdx(s.combatSeq, s.turn, 20 + i + attempt * 8))));   // [F-cmb2]
                    if (slCut > 0) v = Chal.ApplySlothCut(ref s.chal.slothPack, i, v, slCut);
                    if (fnd > 0) { v += fnd; if (slCut > 0) Chal.AddSlothFoundry(ref s.chal.slothPack, i, fnd); }
                    if (i == 0) s.rd0 = v; else if (i == 1) s.rd1 = v; else s.rd2 = v;
                }
                s.rrMask = 0; s.vRodDie = -1;
                if (!usedFree) s.rrCombat++;
                s.rrTurn++;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void PhaseW(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int lane, ArrayView<int> dbg, int nd,
                                  int edie, bool ignoresGuard, bool berserkMul, int playerDef, int runSlot, WireCtx wc)
        {
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            int escTurn = s.turn - s.escDelay; if (escTurn < 1) escTurn = 1;
            int atk = SimKernel.TelegraphAtk(ref s, T, eb, escTurn, s.eTotal, mode, ignoresGuard, playerDef, out _);
            if (s.bDown != 0) atk = 0;
            int fc = CombatBridge.FaceN(ref s, T);
            int bg0 = s.bGauge, bgm0 = s.bGaugeMax;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                bool hasFreeW = s.rrLeft > 0;
                bool gambleW = !hasFreeW && AxDie.Gamble(ref s);
                if (!hasFreeW && (!gambleW || s.php <= DiePassives.GambleHpCost)) break;
                int keepI = -1;
                int cost = 0;

                int bgNow = s.bGauge, bgmNow = s.bGaugeMax;
                s.bGauge = bg0; s.bGaugeMax = bgm0;
                bool supWant = WantsCore(ref s, enemy, T, mode, lane, dbg, true, nd, atk, edie, ignoresGuard, berserkMul, out bool hasEv, out float cur, out float ev, out float critPCur, out float dFullCur);
                if (!hasEv)
                {
                    bool straight = s.dieK == AxDie.K_Straight;
                    BestAndExpected(ref s, enemy, T, lane, dbg, true, nd, s.rd0, nd > 1 ? s.rd1 : 0, nd > 2 ? s.rd2 : 0, atk, edie, ignoresGuard, berserkMul, straight, out cur, out ev, out critPCur, out dFullCur);
                }
                float gain = FX.Sub(ev, cur);
                float costWorth = 0f;
                float margin = gain;
                var env = AxTerm.Env(ref s, T, atk);
                int boardCount = AxTerm.PN(s.perm) + AxTerm.PN(s.hand);
                bool want = UltraWireGpu.DecideReroll(wc, enemy, s.turn, attempt, critPCur, dFullCur,
                    boardCount, nd, s.rd0, nd > 1 ? s.rd1 : 0, nd > 2 ? s.rd2 : 0, s.enemyDef, ref env,
                    cost, keepI, gain, costWorth, margin, supWant, lane, ref s, runSlot);
                s.bGauge = bgNow; s.bGaugeMax = bgmNow;
                if (!want) break;

                bool usedFree = s.rrLeft > 0;
                bool gamblePay = !usedFree && AxDie.Gamble(ref s);
                if (!usedFree && (!gamblePay || s.php <= DiePassives.GambleHpCost)) break;
                if (usedFree) s.rrLeft--;
                if (DiagGpu.Lane0(ref s)) { if (usedFree) s.dgRrFree++; else s.dgRrPaid++; }
                if (gamblePay) { s.php -= DiePassives.GambleHpCost; if (s.ctxHpOn != 0) s.ctxHp = s.php; s.dieN++; RestB.CheckOath(ref s); AxShield.CheckBeat(ref s, T); }
                s.rrDone = 1;
                int fnd = s.ts.foundry;
                int slCut = Chal.Active(ref s.chal) ? Chal.SinSlothDieCut(s.chal.sinMeta) : 0;
                for (int i = 0; i < nd; i++)
                {
                    int v = CombatBridge.Face(ref s, T, SimKernel.Range(0, fc, SimKernel.Draw(s.salt, K[TI.K_RerollFace], SimKernel.RngIdx(s.combatSeq, s.turn, 20 + i + attempt * 8))));
                    if (slCut > 0) v = Chal.ApplySlothCut(ref s.chal.slothPack, i, v, slCut);
                    if (fnd > 0) { v += fnd; if (slCut > 0) Chal.AddSlothFoundry(ref s.chal.slothPack, i, fnd); }
                    if (i == 0) s.rd0 = v; else if (i == 1) s.rd1 = v; else s.rd2 = v;
                }
                s.rrMask = 0; s.vRodDie = -1;
                if (!usedFree) s.rrCombat++;
                s.rrTurn++;
            }
        }

        /// <summary>MutualRerollPolicyCore (AutoRunner.Combat.cs:2066)。 v3: superDefense・downTimingAware・downRerollPlan (Instant) は真・rerollEv は偽 (Tables の見張り)。</summary>
        static bool Wants(ref St s, int enemy, ArrayView<int> T, int mode, int lane, ArrayView<int> dbg, bool term, int nd, int atk, int edie, bool ignoresGuard, bool berserkMul)
            => WantsCore(ref s, enemy, T, mode, lane, dbg, term, nd, atk, edie, ignoresGuard, berserkMul, out _, out _, out _, out _, out _);

        static bool WantsCore(ref St s, int enemy, ArrayView<int> T, int mode, int lane, ArrayView<int> dbg, bool term, int nd, int atk, int edie, bool ignoresGuard, bool berserkMul,
                              out bool hasEv, out float cur, out float ev, out float critPCur, out float dFullCur)
        {
            hasEv = false; cur = 0f; ev = 0f; critPCur = 0f; dFullCur = 1f;
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            int d0 = s.rd0, d1 = nd > 1 ? s.rd1 : 0, d2 = nd > 2 ? s.rd2 : 0, sum = d0 + d1 + d2;
            int mhp = s.pmax > 1 ? s.pmax : 1;
            bool heavyNow = atk > sum || atk * 5 >= mhp;                                         // IsHeavyAttack (予告の攻撃 + 2 体目 0)
            bool gauge = BossFx.Enabled(ref s);                                                  // planDown: 目盛りは無い (本物の側の見張り)・混乱ゲージ
            int toH = BossFx.ToHeavy(ref s, T, eb, s.turn);
            bool decNow = s.epDisabled <= 0 && s.decreeArmed != 0;
            bool keyTurn = (gauge && (s.bDown != 0 || toH == 0)) || decNow;                      // 大ダウン (混乱のダウンは弱くない) / 大技のターン (今割れば大ダウン) / 13番目の宣告発動中
            bool saveTurn = gauge && !keyTurn && (toH == 1 || toH == 2);
            if (s.rrTurn >= (heavyNow || keyTurn ? MaxPerTurn + 1 : MaxPerTurn)) return false;
            bool hasFree = s.rrLeft > 0;
            bool gamble = !hasFree && AxDie.Gamble(ref s);
            if (!hasFree && (!gamble || s.php <= DiePassives.GambleHpCost)) return false;
            float meanFace = CombatBridge.AvgFace(ref s, T) /* [F-cmb2] */;                      // sum / (float)faces.Length (同じ式)
            bool straight = s.dieK == AxDie.K_Straight;
            if (!decNow && AxRole.RoleOf(nd, Chal.RoleDie(s.chal.slothPack, 0, d0), Chal.RoleDie(s.chal.slothPack, 1, d1), Chal.RoleDie(s.chal.slothPack, 2, d2), straight, false) >= 0) return false;   // ① 役が立った手は振らない (13番目の宣告発動中は EV で判定・怠惰は引く前の目)
            float gamblePen = hasFree ? 0f : 2.0f;
            if (keyTurn)
            {
                BestAndExpected(ref s, enemy, T, lane, dbg, term, nd, d0, d1, d2, atk, edie, ignoresGuard, berserkMul, straight, out cur, out ev, out critPCur, out dFullCur);
                hasEv = true;
                s.rrCur = (int)Interop.FloatAsInt(cur); s.rrEv = (int)Interop.FloatAsInt(ev);
                return FX.Sub(ev, gamblePen) > cur;
            }
            if (heavyNow && sum < atk && (float)sum < FX.Mul(FX.Mul(meanFace, (float)nd), HeavyLine))
                return true;
            if ((float)sum >= FX.Add(FX.Mul(meanFace, (float)nd), RolePips(ref s, T, nd, straight))) return false;
            if (saveTurn && hasFree && s.rrLeft <= 1) return false;
            if (!hasFree && s.php * 2 <= mhp) return false;
            return true;
        }

        /// <summary>RoleRerollPips (AutoRunner.Combat.cs): 〈火薬の革袋〉が未発火かつこのターン初回リロールなら +2.5f。</summary>
        static float RolePips(ref St s, ArrayView<int> T, int nd, bool straight) => AxRole.RerollPips(ref s);

        /// <summary>BestUtilityOf と ExpectedBestUtilityAfterReroll をまとめて評価 (盤面の PrepBase・場・env・容量マスクを 1 回だけ作り、 出目ごとに PrepDice と ChoosePrepped だけ回す)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void BestAndExpected(ref St s, int enemy, ArrayView<int> T, int lane, ArrayView<int> dbg, bool term, int nd, int d0, int d1, int d2, int atk, int edie, bool ignoresGuard, bool berserkMul, bool straight, out float curOut, out float evOut, out float critPCur, out float dFullCur)
        {
            int e0 = s.eTotal, e1 = s.eDiceSum, rl = s.rlNow, wr = s.wRolled, bz = s.bBlazeOn;
            int va = s.vAwl, ve = s.vExec, vs = s.vShield; float vd = s.vDodge, vr = s.vRefl;
            s.eDiceSum = edie;                                                     // 25777fdd: tele.enemyDiceTotal = s.eTotal (EnemyDiceTotalFrom)・tele.enemyDice = 生の出目 (edie)
            s.bBlazeOn = 0;                                                        // tele.blazePenalizesBlock = false (振り直しの予告は〈烈炎〉を載せない)
            s.vAwl = 0; s.vExec = 0; s.vShield = 0; s.vDodge = 0f; s.vRefl = 0f;   // 振り直しの仮組み tele はヴェスカの遺物/シールド/回避/反射を載せない (Mechanics.cs:281-298)
            int fnd = term ? s.ts.foundry : 0;
            SuperWire.BT b = SuperWire.PrepBase(T, enemy, s.turn, atk, s.enemyDef, 0, berserkMul, ref s, term);
            Pk board = default; TEnv env = default;
            ulong capsT = 0; bool hasTgt = false, smBase = false; int gearPip = 0, dbgStride = 0, m = 0;
            uint kinds = 0, caps = 0;
            if (term)
            {
                board = AxTerm.Board(ref s); m = AxTerm.PN(board);
                env = AxTerm.Env(ref s, T, atk);
                AxTerm.PrepBoard(T, ref s, ref board, m, nd, out capsT, out hasTgt, out gearPip, out smBase);
                dbgStride = T[TI.DbgStride];
            }
            else
            {
                m = AxTerm.PN(s.hand);
                for (int i = 0; i < m; i++) { int c = AxTerm.PG(s.hand, i); kinds |= (uint)T[TI.CardKind + c] << (4 * i); if (((s.vStop >> i) & 1) == 0) caps |= (uint)T[TI.CardCap + c] << (4 * i); }
            }

            curOut = EvalHyp(ref s, T, ref b, ref board, ref env, m, capsT, hasTgt, gearPip, smBase, dbgStride, kinds, caps, lane, dbg, term, nd, d0, d1, d2, atk, ignoresGuard, straight, fnd);
            critPCur = b.cb.p;
            dFullCur = b.dFull;

            int fc = CombatBridge.FaceN(ref s, T) /* [F-cmb2] */, total = 1;
            for (int i = 0; i < nd; i++) total *= fc;
            int kA = 0, kB = 0, kC = 0, kD = 0, nU = 0; float uA = 0f, uB = 0f, uC = 0f, uD = 0f;
            double acc = 0;
            for (int code = 0; code < total; code++)
            {
                int t = code, b0 = 0, b1 = 0, b2 = 0;
                for (int j = 0; j < nd; j++) { int v = CombatBridge.Face(ref s, T, t % fc) /* [F-cmb2] */; t /= fc; if (j == 0) b0 = v; else if (j == 1) b1 = v; else b2 = v; }
                int x = b0, y = nd > 1 ? b1 : 0, z = nd > 2 ? b2 : 0, q;   // 鍵 = 並べた値 (10 bit ずつ・+1 で空きと分ける)
                if (x > y) { q = x; x = y; y = q; }
                if (y > z) { q = y; y = z; z = q; }
                if (x > y) { q = x; x = y; y = q; }
                int key = ((x << 20) | (y << 10) | z) + 1;
                float mine;
                if (kA == key) mine = uA; else if (kB == key) mine = uB; else if (kC == key) mine = uC; else mine = uD;
                uint hit = SuperWire.WarpOr(kA == key || kB == key || kC == key || kD == key ? 1u << lane : 0u);
                float u;
                if (hit != 0) u = Warp.Shuffle(mine, SuperWire.KthBit(hit, 0));
                else
                {
                    u = EvalHyp(ref s, T, ref b, ref board, ref env, m, capsT, hasTgt, gearPip, smBase, dbgStride, kinds, caps, lane, dbg, term, nd, b0, b1, b2, atk, ignoresGuard, straight, fnd);
                    int slot = nU++;
                    if ((slot & 31) == lane) { int r = slot >> 5; if (r == 0) { kA = key; uA = u; } else if (r == 1) { kB = key; uB = u; } else if (r == 2) { kC = key; uC = u; } else { kD = key; uD = u; } }
                    if (slot >= 128) s.fxOver = 1;   // 写しの表を超えた (面 9 以上・Gpu.Run が止める)
                }
                acc += u;
            }
            evOut = (float)(acc / total);

            s.eTotal = e0; s.eDiceSum = e1; s.rlNow = rl; s.wRolled = wr; s.bBlazeOn = bz;
            s.vAwl = va; s.vExec = ve; s.vShield = vs; s.vDodge = vd; s.vRefl = vr;
        }

        static float EvalHyp(ref St s, ArrayView<int> T, ref SuperWire.BT b, ref Pk board, ref TEnv env, int m, ulong capsT, bool hasTgt, int gearPip, bool smBase, int dbgStride,
                             uint kinds, uint caps, int lane, ArrayView<int> dbg, bool term, int nd, int h0, int h1, int h2, int atk, bool ignoresGuard, bool straight, int fnd)
        {
            s.rlNow = AxRole.RoleOf(nd, Chal.RoleDie(s.chal.slothPack, 0, h0), Chal.RoleDie(s.chal.slothPack, 1, h1), Chal.RoleDie(s.chal.slothPack, 2, h2), straight, false) + 1;         // 立つ役 (〈万象の賽盆〉はまだ決まっていない・怠惰復元)
            s.wRolled = h0; if (nd > 1 && h1 > s.wRolled) s.wRolled = h1; if (nd > 2 && h2 > s.wRolled) s.wRolled = h2;   // ws.rolledMax = 仮の目の最大
            bool same = s.pdOn != 0 && h0 == s.pd0 && (nd < 2 || h1 == s.pd1) && (nd < 3 || h2 == s.pd2);
            s.wN0 = same ? Chal.RoleDie(s.chal.slothPack, 0, s.rd0) - (s.vRodDie == 0 ? 0 : fnd) : h0;
            s.wN1 = same ? Chal.RoleDie(s.chal.slothPack, 1, s.rd1) - (s.vRodDie == 1 ? 0 : fnd) : h1;
            s.wN2 = same ? Chal.RoleDie(s.chal.slothPack, 2, s.rd2) - (s.vRodDie == 2 ? 0 : fnd) : h2;
            SuperWire.PrepDice(T, nd, h0, h1, h2, atk, s.enemyDef, 0, term, ref s, ref b);
            float bu;
            if (term)
                AxTerm.ChoosePrepped(T, ref b, ref board, m, capsT, hasTgt, gearPip, smBase, nd, h0, h1, h2, atk, s.enemyDef, ignoresGuard, 0, ref env, lane, dbg, -1, dbgStride, ref s, out bu);
            else
                SuperWire.ChoosePrepped(T, ref b, kinds, caps, m, nd, h0, h1, h2, atk, s.enemyDef, ignoresGuard, 0, s.php, s.ehp, s.charge, s.bf, s.bleed, s.emax, lane, dbg, -1, ref s, out _, out bu);
            return bu;
        }
    }
}
