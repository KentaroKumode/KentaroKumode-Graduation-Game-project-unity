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
        public int cbFree, nbFree;               // roleFreeReroll (currentBuffs / nextTurnBuffs・無料の振り直しの回数)
        public int cbDisc, nbDisc;               // roleRerollDiscount (〈賽振り台〉の値引き・currentBuffs / nextTurnBuffs)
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
        public static void BeginTurn(ref St s) { s.rrTurn = 0; s.rrMask = 0; s.rrCur = 0; s.rrEv = 0; s.cbFree = s.nbFree; s.nbFree = 0; s.cbDisc = s.nbDisc; s.nbDisc = 0; }

        /// <summary>FreeRerollsLeft (Mechanics.cs:220): 持ち越した無料 + 〈擦り切れた賽袋〉(この戦闘でまだ振り直していなければ 1)・種火 0 (見張り)。</summary>
        static int FreeLeft(ref St s, ArrayView<int> T) => (s.cbFree > 0 ? s.cbFree : 0) + (s.rrDone == 0 && Fx.Owns(ref s, AxRole.Bag) ? 1 : 0) + AxDie.SparkLeft(ref s, T);   // [rest-c] + 種火・役 (SparkRoleFreeLeft)

        /// <summary>RerollCostNow(ctx, n, nth) (Mechanics.cs:233): 無料なら 0・個数 × 回目 (上乗せ 0 = 見張り)・〈賽振り台〉はこのターンの最初だけ・ChargeCostNow は素通し (TunerCut 0)。</summary>
        static int Cost(ref St s, int n, int nth, ArrayView<int> T)
        {
            if (AxDie.Gamble(ref s)) return 0;   // [rest-c] 賭場の賽 (Mechanics.cs:211): 充電は払わない
            int sur = AxDie.Surcharge(T) + ((s.cx.on & CxFx.BHelpless) != 0 ? EventSystem.TimedEffects.TimedDebuffRule.HelplessRerollSurcharge : 0);   // [rest-c] 〈無力感〉+〈重い賽〉(無料には足さない・TimedDebuffRule.RerollCost)
            int cost = FreeLeft(ref s, T) > 0 ? 0 : (n > 0 ? n : 0) * (nth > 1 ? nth : 1) + (sur > 0 ? sur : 0);
            if (cost > 0 && s.rrTurn == 0 && s.cbDisc > 0) { cost -= s.cbDisc; if (cost < 0) cost = 0; }
            return cost;
        }

        /// <summary>RerollPhase (Mechanics.cs:267)。 s.rd0..2 = 今の出目 (書き換える)。 ワープの 32 本がそろって呼ぶ (Fx.Fire・BOT の候補の輪)。
        /// インラインのまま (term が定数で畳まれ、 基本のカーネルに端子の BOT が入らない・重い候補の輪は Choose の呼び出し)。</summary>
        public static void Phase(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int lane, ArrayView<int> dbg, bool term, int nd,
                                 int edie, bool berserkMul, int playerDef)
        {
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            // 予告の仮組み (:276-293): 敵の素の出目の和で段階の式 → ApplyPlayerDefense (防御の無視は見ない) → ダウンなら 0
            int escTurn = s.turn - s.escDelay; if (escTurn < 1) escTurn = 1;
            int atk = EnemyFx.AttackValue(T, eb, escTurn, edie, s.turn, mode, BossFx.HeavyBits(ref s, T, eb, s.turn), s.rwOff);   // [rest-c] 段階の戻し
            if (atk > 0)
            {
                int pen = T[eb + TI.E_Pen] + s.sgPen - s.penNegate;   // [rest-b]
                int eff = playerDef + s.defAdd - (pen > 0 ? pen : 0); if (eff < 0) eff = 0;
                atk = SimKernel.DefApply(atk, eff);
            }
            if (s.bDown != 0) atk = 0;
            int fc = CombatBridge.FaceN(ref s, T) /* [F-cmb2] */;
            int bg0 = s.bGauge, bgm0 = s.bGaugeMax;   // FillDownTelegraph(ref tele) は while ループの前で 1 回だけ (Mechanics.cs:298・振り直し中の OnChargeSpend で満ちても tele は変わらない)
            for (int attempt = 1; attempt <= 3; attempt++)   // 方策は 1 ターン 2 回まで (大きい攻撃・大事なターン) なので 3 回目は必ず振らない
            {
                int bgNow = s.bGauge, bgmNow = s.bGaugeMax;
                s.bGauge = bg0; s.bGaugeMax = bgm0;
                bool want = Wants(ref s, enemy, T, mode, lane, dbg, term, nd, atk, edie, berserkMul);
                s.bGauge = bgNow; s.bGaugeMax = bgmNow;
                if (!want) break;
                int nth = s.rrCombat + 1;
                bool usedFree = FreeLeft(ref s, T) > 0;
                int keepI = AxDie.AppraiserKeep(ref s, nd);   // [rest-c] 目利きの賽: いちばん大きい目を残す (RerollPickForDie → Mechanics.cs:328)
                int cost = Cost(ref s, keepI >= 0 ? nd - 1 : nd, nth, T);
                if (AxDie.Gamble(ref s) && s.php <= DiePassives.GambleHpCost) break;   // [rest-c] 賭場の賽: HP が払えない (Mechanics.cs:340)
                if (s.charge < cost) break;                         // ConsumeCharge が払えない
                AxCharge.Consume(ref s, cost, T);                    // OnChargeSpend (0 なら何もしない)
                bool bag = s.rrDone == 0 && Fx.Owns(ref s, AxRole.Bag);
                if (usedFree && !bag && s.cbFree >= 1) s.cbFree--;   // NoteRerollPaid: 〈擦り切れた賽袋〉の分が先
                else if (usedFree && !bag && AxDie.SparkLeft(ref s, T) > 0) { s.sparkUsed++; s.rrSparkN++; }   // [rest-c] → 種火・役 (この戦闘の残り)
                if (usedFree && bag) Fx.Mark(ref s, AxRole.Bag);
                if (!usedFree && !AxDie.Gamble(ref s) && AxDie.Surcharge(T) > 0) s.rrSurN++;   // [rest-c] [診断] 上乗せを払った振り直し
                if (AxDie.Gamble(ref s)) { s.php -= DiePassives.GambleHpCost; if (s.ctxHpOn != 0) s.ctxHp = s.php; s.dieN++; }   // [rest-c] 賭場の賽: 振り直すたびに HP −1 (Mechanics.cs:343-346)
                if (keepI >= 0) s.dieN++;   // [rest-c]
                s.rrDone = 1;
                int fnd = term ? s.ts.foundry : 0;   // 〈打ち直し〉の +N (ReapplyDicePenaltiesAfterReroll・ref_root_v2)
                for (int i = 0; i < nd; i++)
                {
                    if (i == keepI) continue;   // [rest-c] 目利きの賽の残す目 (面・〈打ち直し〉・〈避雷針〉はそのまま)
                    int v = CombatBridge.Face(ref s, T, SimKernel.Range(0, fc, SimKernel.Draw(s.salt, K[TI.K_RerollFace], SimKernel.RngIdx(s.combatSeq, s.turn, 20 + i + attempt * 8)))) + fnd;   // [F-cmb2]   // "combat.rerollFace" + 〈打ち直し〉
                    if (i == 0) s.rd0 = v; else if (i == 1) s.rd1 = v; else s.rd2 = v;
                }
                s.rrMask = 0; if (s.vRodDie != keepI) s.vRodDie = -1;   // ref_root_v2: 振り直した出目にも〈打ち直し〉の +N が足し直され、 〈避雷針〉の上書きも消える ([rest-c] 目利きの残した目は残る)
                if (!usedFree) s.rrCombat++;
                s.rrTurn++;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void PhaseW(ref St s, int enemy, ArrayView<int> T, ArrayView<ulong> K, int mode, int lane, ArrayView<int> dbg, int nd,
                                  int edie, bool berserkMul, int playerDef, int runSlot, WireCtx wc)
        {
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            int escTurn = s.turn - s.escDelay; if (escTurn < 1) escTurn = 1;
            int atk = EnemyFx.AttackValue(T, eb, escTurn, edie, s.turn, mode, BossFx.HeavyBits(ref s, T, eb, s.turn), s.rwOff);
            if (atk > 0)
            {
                int pen = T[eb + TI.E_Pen] + s.sgPen - s.penNegate;
                int eff = playerDef + s.defAdd - (pen > 0 ? pen : 0); if (eff < 0) eff = 0;
                atk = SimKernel.DefApply(atk, eff);
            }
            if (s.bDown != 0) atk = 0;
            int fc = CombatBridge.FaceN(ref s, T);
            int bg0 = s.bGauge, bgm0 = s.bGaugeMax;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                int nth = s.rrCombat + 1;
                if (AxDie.Gamble(ref s) && s.php <= DiePassives.GambleHpCost) break;
                int keepI = AxDie.AppraiserKeep(ref s, nd);
                int cost = Cost(ref s, keepI >= 0 ? nd - 1 : nd, nth, T);
                if (s.charge < cost) break;

                int bgNow = s.bGauge, bgmNow = s.bGaugeMax;
                s.bGauge = bg0; s.bGaugeMax = bgm0;
                bool supWant = WantsCore(ref s, enemy, T, mode, lane, dbg, true, nd, atk, edie, berserkMul, out bool hasEv, out float cur, out float ev, out float critPCur, out float dFullCur);
                if (!hasEv)
                {
                    bool straight = s.dieK == AxDie.K_Straight;
                    BestAndExpected(ref s, enemy, T, lane, dbg, true, nd, s.rd0, nd > 1 ? s.rd1 : 0, nd > 2 ? s.rd2 : 0, atk, edie, berserkMul, straight, out cur, out ev, out critPCur, out dFullCur);
                }
                float gain = FX.Sub(ev, cur);
                float rChg = FX.Div((float)s.charge, (float)CombatManager.ChargeMax);
                rChg = rChg < 0f ? 0f : (rChg > 1f ? 1f : rChg);
                float scarcity = FX.Sub(1f, rChg);
                float costWorth = FX.Mul(FX.Mul(ChargeUtility, scarcity), (float)cost);
                float margin = FX.Sub(gain, costWorth);
                var env = AxTerm.Env(ref s, T, atk);
                int boardCount = AxTerm.PN(s.perm) + AxTerm.PN(s.hand);
                bool want = UltraWireGpu.DecideReroll(wc, enemy, s.turn, attempt, critPCur, dFullCur,
                    boardCount, nd, s.rd0, nd > 1 ? s.rd1 : 0, nd > 2 ? s.rd2 : 0, s.enemyDef, ref env,
                    cost, keepI, gain, costWorth, margin, supWant, lane, ref s, runSlot);
                s.bGauge = bgNow; s.bGaugeMax = bgmNow;
                if (!want) break;

                bool usedFree = FreeLeft(ref s, T) > 0;
                AxCharge.Consume(ref s, cost, T);
                bool bag = s.rrDone == 0 && Fx.Owns(ref s, AxRole.Bag);
                if (usedFree && !bag && s.cbFree >= 1) s.cbFree--;
                else if (usedFree && !bag && AxDie.SparkLeft(ref s, T) > 0) { s.sparkUsed++; s.rrSparkN++; }
                if (usedFree && bag) Fx.Mark(ref s, AxRole.Bag);
                if (!usedFree && !AxDie.Gamble(ref s) && AxDie.Surcharge(T) > 0) s.rrSurN++;
                if (AxDie.Gamble(ref s)) { s.php -= DiePassives.GambleHpCost; if (s.ctxHpOn != 0) s.ctxHp = s.php; s.dieN++; }
                if (keepI >= 0) s.dieN++;
                s.rrDone = 1;
                int fnd = s.ts.foundry;
                for (int i = 0; i < nd; i++)
                {
                    if (i == keepI) continue;
                    int v = CombatBridge.Face(ref s, T, SimKernel.Range(0, fc, SimKernel.Draw(s.salt, K[TI.K_RerollFace], SimKernel.RngIdx(s.combatSeq, s.turn, 20 + i + attempt * 8)))) + fnd;
                    if (i == 0) s.rd0 = v; else if (i == 1) s.rd1 = v; else s.rd2 = v;
                }
                s.rrMask = 0; if (s.vRodDie != keepI) s.vRodDie = -1;
                if (!usedFree) s.rrCombat++;
                s.rrTurn++;
            }
        }

        /// <summary>MutualRerollPolicyCore (AutoRunner.Combat.cs:2066)。 v3: superDefense・downTimingAware・downRerollPlan (Instant) は真・rerollEv は偽 (Tables の見張り)。</summary>
        static bool Wants(ref St s, int enemy, ArrayView<int> T, int mode, int lane, ArrayView<int> dbg, bool term, int nd, int atk, int edie, bool berserkMul)
            => WantsCore(ref s, enemy, T, mode, lane, dbg, term, nd, atk, edie, berserkMul, out _, out _, out _, out _, out _);

        static bool WantsCore(ref St s, int enemy, ArrayView<int> T, int mode, int lane, ArrayView<int> dbg, bool term, int nd, int atk, int edie, bool berserkMul,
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
            float meanFace = CombatBridge.AvgFace(ref s, T) /* [F-cmb2] */;                      // sum / (float)faces.Length (同じ式)
            bool straight = s.dieK == AxDie.K_Straight;
            if (!decNow && AxRole.RoleOf(nd, d0, d1, d2, straight, false) >= 0) return false;   // ① 役が立った手は振らない (13番目の宣告発動中は EV で判定)
            int nth = s.rrCombat + 1;
            if (keyTurn)
            {
                int costK = Cost(ref s, nd, nth, T);
                if (s.charge < costK) return false;
                BestAndExpected(ref s, enemy, T, lane, dbg, term, nd, d0, d1, d2, atk, edie, berserkMul, straight, out cur, out ev, out critPCur, out dFullCur);
                hasEv = true;
                s.rrCur = (int)Interop.FloatAsInt(cur); s.rrEv = (int)Interop.FloatAsInt(ev);
                float r = FX.Div((float)s.charge, (float)CombatManager.ChargeMax); r = r < 0f ? 0f : r > 1f ? 1f : r;
                float scarcity = FX.Sub(1f, r);
                return FX.Sub(ev, FX.Mul(FX.Mul(ChargeUtility, scarcity), (float)costK)) > cur;
            }
            if (heavyNow && sum < atk && (float)sum < FX.Mul(FX.Mul(meanFace, (float)nd), HeavyLine))
                return s.charge >= Cost(ref s, nd, nth, T);
            if ((float)sum >= FX.Add(FX.Mul(meanFace, (float)nd), RolePips(ref s, T, nd, straight))) return false;
            int cost = Cost(ref s, nd, nth, T);
            int reserve = Reserve + (saveTurn ? Cost(ref s, nd, nth + 1, T) : 0);
            return s.charge - reserve >= cost;
        }

        /// <summary>RoleRerollPips (AutoRunner.Combat.cs:2153): 全部振り直した後に立つ役が役の軸の品で生む得の期待値 (面の出方を全部)。 振り直しの判断の時の env は〈万象の賽盆〉なし・封じ 0。</summary>
        static float RolePips(ref St s, ArrayView<int> T, int nd, bool straight)
        {
            int f = s.rlf;
            if (f == 0 || nd <= 0) return 0f;
            int fc = CombatBridge.FaceN(ref s, T) /* [F-cmb2] */, count = s.ts.roleCount + 1, total = 1;
            for (int i = 0; i < nd; i++) total *= fc;
            double acc = 0;
            for (int code = 0; code < total; code++)
            {
                int t = code, b0 = 0, b1 = 0, b2 = 0;
                for (int j = 0; j < nd; j++) { int v = CombatBridge.Face(ref s, T, t % fc) /* [F-cmb2] */; t /= fc; if (j == 0) b0 = v; else if (j == 1) b1 = v; else b2 = v; }
                int sum = b0 + b1 + b2;
                int r = AxRole.RoleOf(nd, b0, b1, b2, straight, false);
                if (r < 0) continue;
                bool big = AxRole.IsBig(r);
                int face = r == AxRole.Straight ? 0 : r / 2 + 1;
                float v0 = 0f, mul = 1f;
                if ((f & (int)RoleItems.WoodTag) != 0 && FaceIn(TerminalCards.WoodTagFaces, face)) v0 = FX.Add(v0, (float)(TerminalCards.WoodTagAttack + TerminalCards.WoodTagBlock));
                if ((f & (int)RoleItems.Gear) != 0) v0 = FX.Add(v0, (float)(face == TerminalCards.GearFace || (big && r != AxRole.Straight) ? TerminalCards.GearAttackHigh : TerminalCards.GearAttack));
                if ((f & (int)RoleItems.NotchBoard) != 0 && FaceIn(TerminalCards.NotchBoardFaces, face))
                {
                    int a = TerminalCards.NotchBoardPer * count; if (a > TerminalCards.NotchBoardMax) a = TerminalCards.NotchBoardMax;
                    v0 = FX.Add(v0, (float)(a * (big ? 2 : 1)));
                }
                if ((f & (int)RoleItems.Chipped) != 0 && FaceIn(TerminalCards.ChippedFaces, face))
                {
                    int ed = s.enemyDef > 0 ? s.enemyDef : 0;
                    v0 = FX.Add(v0, (float)(TerminalCards.ChippedPen < ed ? TerminalCards.ChippedPen : ed));
                }
                if ((f & (int)RoleItems.Clapper) != 0 && face != 0 && face == s.ts.roleLast) mul = FX.Add(mul, TerminalCards.ClapperPct);
                if ((f & (int)RoleItems.Thunder) != 0 && big) { mul = FX.Mul(mul, FX.Add(1f, TerminalCards.ThunderFinalPct)); v0 = FX.Add(v0, (float)TerminalCards.ThunderBlock); }
                else if ((f & (int)RoleItems.Thunder) != 0) { mul = FX.Mul(mul, FX.Add(1f, TerminalCards.ThunderRerollPct)); v0 = FX.Add(v0, (float)TerminalCards.ThunderRerollBlock); }
                if ((f & (int)RoleItems.Bloodmark) != 0) mul = FX.Mul(mul, FX.Add(1f, FX.Mul(TerminalCards.BloodmarkPer, (float)count)));   // BloodmarkFires = どの役も
                acc += FX.Add(v0, FX.Mul(FX.Sub(mul, 1f), (float)sum));
            }
            return FX.Add((float)(acc / total), (f & (int)RoleItems.Pouch) != 0 ? (float)TerminalCards.PouchBlock : 0f);
        }

        static bool FaceIn(int faces, int face) => face > 0 && ((faces >> face) & 1) != 0;

        /// <summary>BestUtilityOf と ExpectedBestUtilityAfterReroll をまとめて評価 (盤面の PrepBase・場・env・容量マスクを 1 回だけ作り、 出目ごとに PrepDice と ChoosePrepped だけ回す)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void BestAndExpected(ref St s, int enemy, ArrayView<int> T, int lane, ArrayView<int> dbg, bool term, int nd, int d0, int d1, int d2, int atk, int edie, bool berserkMul, bool straight, out float curOut, out float evOut, out float critPCur, out float dFullCur)
        {
            int e0 = s.eTotal, e1 = s.eDiceSum, rl = s.rlNow, wr = s.wRolled, bz = s.bBlazeOn;
            int va = s.vAwl, ve = s.vExec, vs = s.vShield; float vd = s.vDodge, vr = s.vRefl;
            s.eTotal = edie; s.eDiceSum = edie;                                    // tele.enemyDiceTotal = 素の和 (ExpectedEnemyAttackAt の上乗せ 0)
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

            curOut = EvalHyp(ref s, T, ref b, ref board, ref env, m, capsT, hasTgt, gearPip, smBase, dbgStride, kinds, caps, lane, dbg, term, nd, d0, d1, d2, atk, straight, fnd);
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
                    u = EvalHyp(ref s, T, ref b, ref board, ref env, m, capsT, hasTgt, gearPip, smBase, dbgStride, kinds, caps, lane, dbg, term, nd, b0, b1, b2, atk, straight, fnd);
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
                             uint kinds, uint caps, int lane, ArrayView<int> dbg, bool term, int nd, int h0, int h1, int h2, int atk, bool straight, int fnd)
        {
            s.rlNow = AxRole.RoleOf(nd, h0, h1, h2, straight, false) + 1;         // 立つ役 (〈万象の賽盆〉はまだ決まっていない)
            s.wRolled = h0; if (nd > 1 && h1 > s.wRolled) s.wRolled = h1; if (nd > 2 && h2 > s.wRolled) s.wRolled = h2;   // ws.rolledMax = 仮の目の最大
            bool same = s.pdOn != 0 && h0 == s.pd0 && (nd < 2 || h1 == s.pd1) && (nd < 3 || h2 == s.pd2);
            s.wN0 = same ? s.rd0 - (s.vRodDie == 0 ? 0 : fnd) : h0;
            s.wN1 = same ? s.rd1 - (s.vRodDie == 1 ? 0 : fnd) : h1;
            s.wN2 = same ? s.rd2 - (s.vRodDie == 2 ? 0 : fnd) : h2;
            SuperWire.PrepDice(T, nd, h0, h1, h2, atk, s.enemyDef, 0, term, ref s, ref b);
            float bu;
            if (term)
                AxTerm.ChoosePrepped(T, ref b, ref board, m, capsT, hasTgt, gearPip, smBase, nd, h0, h1, h2, atk, s.enemyDef, false, 0, ref env, lane, dbg, -1, dbgStride, ref s, out bu);
            else
                SuperWire.ChoosePrepped(T, ref b, kinds, caps, m, nd, h0, h1, h2, atk, s.enemyDef, false, 0, s.php, s.ehp, s.charge, s.bf, s.bleed, s.emax, lane, dbg, -1, ref s, out _, out bu);
            return bu;
        }
    }
}
