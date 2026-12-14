// 段取り 4 第 1 波: 充電の軸 26 品 (ref_root の ChargeEffects.cs 23 クラス + ChargeCore の旗 4 個・重なり 1 品〈雷鳴の太鼓〉)。
// 行の対応 (ref_root/Assets/Scripts):
//   5c【再起動】【オーバークロック】= CombatSystem/TerminalCards.cs:1074-1141 (Pay = :1429) / 支払いと再起動の数え = CombatManager.Terminals.cs:214-224 (ApplyTerminalOutcome) /
//   充電の足し引き = CombatContext.cs:1257-1328 (AddCharge・ConsumeCharge・LoseCharge) / 撃の輪 = CombatManager.Turn.cs:1002-1023 (isReb・オーバークロック・〈灼線鞭〉) /
//   被ダメの固定減算 = CombatManager.Damage.cs:296 / BOT の見積もり = AutoTest/AutoRunner.Terminals.cs:143-147・204-229 (DeckSums)・:1346 (BotReboot = Auto・overclock = true)
// 出来事の並べ替え (Items.cs の決まり):
//   ・AddCharge は OnChargeGain と OnOvercharge の 2 つを配る。 効果の中から呼ぶ時 (AddChargeIn) は 1 つだけ Raise する (増えた分 > 0 なら Gain・でなければ Overcharge)。
//     この 2 つを聞くのは〈十五年目の計測器〉だけ (起動時に見張る) で、 その効果は「充電 ≥ 上限なら 1 ターン 1 回だけ旗を立てる」なので、 2 回目は必ず何もしない。
//   ・効果の後ろの処理: AddCharge を呼ぶ効果は、 呼んだ後に何も読み書きしない (Raise は効果の最後と同じ)。
//   ・第 4 波: 振り直し (AxReroll) の支払いも Consume (OnChargeSpend) を通る。 OnPostRoll を聞く〈呼雷粉〉〈引き直しの撃鉄〉は s.rrTurn (rerollsThisTurn) を読む。
//   ・〈灼線鞭〉の回数は配線より前の支払い (振り直し = s.chgSpends) も数える。 2 回目 (他の再起動の後で 4 回以上) も移した (攻撃の再起動の撃が 3 つ目になる時は over で止める)。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int cf;                                          // ChargeItems の旗 (持ち物から)
        public int chgCapBonus, chgCapOff, chgTuner, chgScorchHeld, chgForkCost;   // chargeCapBonus・chargeCapRemoved・overloadChargeCut・〈焦げ導線〉の HeldKey・〈二股の導線〉の払う量
        public int chgSpent, chgSpends, chgLastBefore;          // ChargeSpentThisTurnKey / ChargeSpendsThisTurnKey [perTurn]・LastChargeBeforeSpend
        public int chgRebB, chgRebT, chgRebTT;                  // RebootsBattleKey / RebootsTurnKey / RebootsTurnNumKey
        public int chgCuirN, chgCuirT, chgGauntN, chgGauntT, chgStakeT, chgTunerN, chgTunerT, chgScorchN, chgScorchT;
        public int chgCatT;   // 第 3 波: 〈雷鯰の棘〉が配線の時に過充電だったターン (Chg.SetTurnN(Key, 1))
        public int chgLentTally, chgLentDone, chgFour, chgFourPend, chgFourN, chgFourT, chgLeak, chgGauge, chgGaugeT;
        public int isReb;                                       // ctx.isRebootHit (撃ごと)
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxCharge.Tables.cs。</summary>
    public static partial class AxCharge
    {
        // 品の番号 (帯 Band.Charge = 128..159)。 網羅の診断は (番号 & 31) のビットなので 129 から (0 のビットを使わない)
        public const int Motor = 129, Powder = 130, Rod = 131, Tuner = 132, Jar = 133, Scorch = 134, Helm = 135, Catfish = 136, Spear = 137, Lent = 138,
            Cuirass = 139, Whip = 140, Gauge = 141, TopJar = 142, Leak = 143, Fork = 144, Battery = 145, Blanket = 146, Flint = 147, Gauntlet = 148,
            Hammer = 149, Cloak = 150, Stake = 151, Drum = 152, Coil = 153, Leyden = 154;
        const int FFork = (int)ChargeItems.Fork, FRod = (int)ChargeItems.Rod, FWhip = (int)ChargeItems.Whip, FDrum = (int)ChargeItems.Drum;

        public static uint Bit(int code) => 1u << (code & 31);

        /// <summary>戦闘の始め (BeginTerminalDeck の旗・〈二股の導線〉の払う量 = 12 − 充電の秘宝の数・最小 6)。 OnBattleStart の効果は Fx.Fire が配る。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], f = 0, n = 0;
            for (int c = Band.Charge; c < Band.Shield; c++) if (Fx.Owns(ref s, c)) { f |= T[ib + TI.I_Flag + c]; n++; }
            s.cf = f;
            int fc = ChargeCore.ForkRebootCost(n);
            s.chgForkCost = Chal.Active(ref s.chal) ? Chal.RebootCost(fc, s.chal.bufT) : fc;
        }

        /// <summary>BeginNewTurn の Phase B (CombatContext.cs:1091-1101 のうち充電の軸が使う物)。</summary>
        public static void BeginTurn(ref St s) { s.chgSpent = 0; s.chgSpends = 0; }

        /// <summary>ctx.ChargeCap (整備盤の拡張は 0・起動時に確かめた)。</summary>
        public static int Cap(ref St s) => CombatManager.ChargeMax + s.chgCapBonus;

        static void Gain(ref St s, int n, out int gain, out int waste)
        {
            int cur = s.charge;
            long cap = s.chgCapOff != 0 ? int.MaxValue : Cap(ref s);
            long nx = (long)cur + n;
            int next = (int)(nx < cap ? nx : cap);
            s.charge = next; gain = next - cur; waste = n - gain;
            if (DiagGpu.Lane0(ref s) && gain > 0) s.dgChgGain += gain;
        }

        /// <summary>ctx.AddCharge を本体 (出来事の外) から: OnChargeGain と OnOvercharge を順に配る。</summary>
        public static void AddCharge(ref St s, int n, ArrayView<int> T)
        {
            if (n <= 0) return;
            Gain(ref s, n, out int gain, out int waste);
            Fx.Fire(ref s, Fx.TChargeGain, gain, true, T);
            Fx.Fire(ref s, Fx.TOvercharge, waste, true, T);
        }

        /// <summary>ctx.AddCharge を効果の中から (出来事は 1 つだけ・ファイルの頭の決まり)。</summary>
        static void AddChargeIn(ref St s, int n)
        {
            if (n <= 0) return;
            Gain(ref s, n, out int gain, out int waste);
            if (gain > 0) Fx.Raise(ref s, Fx.TChargeGain, gain); else Fx.Raise(ref s, Fx.TOvercharge, waste);
        }

        /// <summary>ctx.ConsumeCharge (本体から・支払い 1 回ずつ)。</summary>
        public static void Consume(ref St s, int n, ArrayView<int> T)
        {
            if (n <= 0 || s.charge < n) return;
            s.chgLastBefore = s.charge;
            s.charge -= n; s.chgSpent += n; s.chgSpends++;
            Fx.Fire(ref s, Fx.TChargeSpend, n, true, T);
        }

        /// <summary>TerminalCards.Resolve の 5c (本体と BOT の見積もりが同じ物を呼ぶ)。 基本の札だけ: 攻撃 (種類 0)・防御 (1) の端子が再起動の対象。
        /// sums = 端子ごとの挿した目の和 (8 bit ずつ・0 = 発動していない)。 bot = 方策が reboot = Auto・overclock = true を渡す (SimPolicy は渡さない)。
        /// 出力: 支払い (最大 3 回)・再起動の数・攻撃の再起動の撃 (最大 2 つ・値と元の端子 rbS = 5f が挿した目を読む)・防御の再起動で増えるブロック・被ダメの固定減算・オーバークロック・
        /// [診断] 働いた旗の品 (番号 &amp; 31 のビット = 帯 128〜159 の網羅の語 St.fired4 にそのまま重ねる)。
        /// spendsTurn = このターン配線より前に払った回数 (env.chargeSpendsTurn・振り直し)。 over = 攻撃の再起動の撃が 3 つ目になった (撃が 5 つ・移していない)。</summary>
        public static void Resolve5c(int cf, bool bot, int charge, int capSim, int tunerLeft, int forkCost, int spendsTurn, int enemyAtk,
                                     uint kinds, ulong sums, int m, int blockAdd, int nh, int dbl,
                                     out int nPays, out int p0, out int p1, out int p2, out int spend, out int nReb,
                                     out int nRbA, out int rbA0, out int rbA1, out int rbA2, out int rbS0, out int rbS1, out int rbS2, out int blockX, out int flatCut, out bool oc, out uint fired, uint bufT = 0U)   // [rest-d] 攻撃の再起動の撃は 3 つまで (〈二股の導線〉1 + 〈灼線鞭〉2・TerminalCards.cs:1106-1141)
        {
            nPays = p0 = p1 = p2 = spend = nReb = nRbA = rbA0 = rbA1 = rbA2 = blockX = flatCut = 0; rbS0 = rbS1 = rbS2 = -1; oc = false; fired = 0;   // [rest-d]
            int fT = -1, rT = -1;
            // 〈二股の導線〉【再起動】(おまかせ = AutoValue の最大・同点は場の左)
            if ((cf & FFork) != 0 && bot)
            {
                int tgt = Best(0, kinds, sums, m, fT, rT, enemyAtk, blockAdd, dbl);
                if (tgt >= 0 && charge >= forkCost)
                {
                    Pay(ref charge, forkCost, capSim, ref tunerLeft, ref nPays, ref p0, ref p1, ref p2, ref spend);
                    fT = tgt; nReb++; fired |= Bit(Fork);
                    int v = Sum(sums, tgt);
                    if (Kind(kinds, tgt) == 0) { if (nRbA == 0) { rbA0 = v; rbS0 = tgt; } else { rbA1 = v; rbS1 = tgt; } nRbA++; } else { blockX += v; blockAdd += v; }
                }
            }
            // 〈逆さ避雷針〉: 敵の攻撃が来るターン、 充電 5 で被ダメ −6 と防御の端子 (ブロックの最も多い 1 枚) の自動再起動
            if ((cf & FRod) != 0 && enemyAtk > 0 && charge >= ChargeCore.RodCost)
            {
                Pay(ref charge, ChargeCore.RodCost, capSim, ref tunerLeft, ref nPays, ref p0, ref p1, ref p2, ref spend);
                flatCut += ChargeCore.RodCut; fired |= Bit(Rod);
                int tgt = Best(2, kinds, sums, m, fT, rT, enemyAtk, blockAdd, dbl);
                if (tgt >= 0) { rT = tgt; nReb++; int v = Sum(sums, tgt); blockX += v; blockAdd += v; }
            }
            // 〈雷鳴の太鼓〉【オーバークロック】: 攻撃の撃があり充電 15 以上なら 12 (挑戦カード〈予備電源〉III は 11) を払う
            if ((cf & FDrum) != 0 && bot && nh + nRbA > 0 && charge >= ChargeCore.OverclockNeed)
            {
                Pay(ref charge, bufT != 0U ? Chal.RebootCost(ChargeCore.OverclockCost, bufT) : ChargeCore.OverclockCost, capSim, ref tunerLeft, ref nPays, ref p0, ref p1, ref p2, ref spend);
                oc = true; fired |= Bit(Drum);
            }
            // 〈灼線鞭〉: このターン 2 回以上払ったら (振り直しも数える)、 攻撃の最も多い攻撃の端子を無料で再起動。 他の再起動の後で 4 回以上なら同じ端子をもう 1 回 (TerminalCards.cs:1132-1142)
            if ((cf & FWhip) != 0 && spendsTurn + nPays >= ChargeCore.WhipSpendsFirst)
            {
                bool had = nReb > 0;
                int tgt = Best(1, kinds, sums, m, fT, rT, enemyAtk, blockAdd, dbl);
                if (tgt >= 0)
                {
                    int v = Sum(sums, tgt);
                    for (int w = 0; w < 2; w++)
                    {
                        if (w == 1 && !(had && spendsTurn + nPays >= ChargeCore.WhipSpendsSecond)) break;
                        nReb++; fired |= Bit(Whip);
                        if (nRbA == 0) { rbA0 = v; rbS0 = tgt; } else if (nRbA == 1) { rbA1 = v; rbS1 = tgt; } else { rbA2 = v; rbS2 = tgt; }   // [rest-d]
   // 2 回目の対象は同じ端子 (Best は増えた攻撃で選び直すので最大のまま)
                        nRbA++;
                    }
                }
            }
        }

        static int Kind(uint kinds, int sl) => (int)((kinds >> (4 * sl)) & 15);
        static int Sum(ulong sums, int sl) => (int)((sums >> (8 * sl)) & 0xFF);

        /// <summary>Rebootable + Best (TerminalCards.cs:1087-1103)。 mode 0 = 攻撃か防御 (AutoValue)・1 = 攻撃だけ・2 = 防御だけ。 端子の今の量は挿した和 × (1 + 再起動した回数)。</summary>
        static int Best(int mode, uint kinds, ulong sums, int m, int fT, int rT, int enemyAtk, int blockSoFar, int dbl)
        {
            int best = -1, bv = 0;
            for (int sl = 0; sl < m; sl++)
            {
                int v = Sum(sums, sl), k = Kind(kinds, sl);
                if (v <= 0 || k > 1) continue;
                if (mode == 1 && k != 0) continue;
                if (mode == 2 && k != 1) continue;
                int d = v * (dbl + (fT == sl ? 1 : 0) + (rT == sl ? 1 : 0));   // dbl = 2: 連なりの賽の倍化 (端子の効果は 2 回・再起動は 1 回・TerminalCards.cs:1079・第 3 波)
                int atkD = k == 0 ? d : 0, blkD = k == 1 ? d : 0;
                int val = mode == 1 ? atkD : mode == 2 ? blkD : ChargeCore.AutoValue(atkD, blkD, enemyAtk, blockSoFar);
                if (val > bv) { bv = val; best = sl; }
            }
            return best;
        }

        static void Pay(ref int charge, int n, int capSim, ref int tunerLeft, ref int nPays, ref int p0, ref int p1, ref int p2, ref int spend)
        {
            if (n <= 0) return;
            bool refund = tunerLeft > 0 && charge >= ChargeCore.OverchargeAt && n >= ChargeCore.TunerMinSpend;
            charge -= n; spend += n;
            if (nPays == 0) p0 = n; else if (nPays == 1) p1 = n; else p2 = n;
            nPays++;
            if (refund) { tunerLeft--; int c = charge + ChargeCore.TunerRefund; charge = c < capSim ? c : capSim; }
        }

        /// <summary>このターンの〈過負荷チューナー〉の残り還流回数 (TerminalEnvNow の tunerLeft)。</summary>
        public static int TunerLeft(ref St s)
        {
            if (s.chgTuner == 0) return 0;
            int l = ChargeCore.TunerMaxPerTurn - Fx.TurnN(s.turn, s.chgTunerN, s.chgTunerT);
            return l > 0 ? l : 0;
        }

        /// <summary>ApplyTerminalOutcome の充電の分 (CombatManager.Terminals.cs:214-224): 再起動の数え・〈焦げ導線〉の再起動の分・支払い 1 回ずつ・〈逆さ避雷針〉の被ダメ −6。</summary>
        public static void Apply(ref St s, ArrayView<int> T, int nReb, int nPays, int p0, int p1, int p2, int flatCut)
        {
            if (nReb > 0)
            {
                s.chgRebB += nReb;
                int prev = s.chgRebTT == s.turn ? s.chgRebT : 0;
                s.chgRebTT = s.turn; s.chgRebT = prev + nReb;
                if (s.chgScorchHeld != 0 && s.ehp > 0) Fx.DamageEnemy(ref s, ScorchedWire.RebootZap * nReb, T);   // ScorchedWire.OnReboot
            }
            for (int i = 0; i < nPays; i++)
            {
                int p = i == 0 ? p0 : i == 1 ? p1 : p2;
                Consume(ref s, p < s.charge ? p : s.charge, T);
            }
            if (flatCut > 0) s.flatCut += flatCut;
        }

        /// <summary>BOT の見積もり (DeckSums の充電の品・Terminals.cs:204-229): 〈灼線鞭〉と〈溜め撃ちの誘導コイル〉の撃の % (sightFlat へ)・〈焦げ導線〉とコイルの防御無視 (extraDmg へ)。
        /// aHits = 再起動の撃を含む撃の数・nRbA = そのうち再起動の撃。 float は FX (GPU)。</summary>
        public static void Sight(ref St s, int aHits, int nRbA, int nReb, int nPays, float dFull, ref float sightFlat, ref int extraDmg)
        {
            if ((s.cf & FWhip) != 0 && aHits > 0 && nReb > 0 && nRbA > 0)
                sightFlat = FX.Add(sightFlat, FX.Div(FX.Mul(FX.Mul((float)nRbA, FX.Div((float)ChargeCore.WhipFinalPct(nReb), 100f)), dFull), (float)aHits));
            if (nReb > 0 && Fx.Owns(ref s, Scorch)) extraDmg += nReb * ScorchedWire.RebootZap;
            if (nPays > 0 && Fx.Owns(ref s, Coil))
            {
                int trig = (s.chgFour + nPays) / FourthStrikeCore.Every - s.chgFour / FourthStrikeCore.Every;
                if (trig > FourthStrikeCore.MaxPerTurn) trig = FourthStrikeCore.MaxPerTurn;
                if (trig > 0)
                {
                    extraDmg += trig * FourthStrikeCore.DamageFor(s.chgRebB + nReb);
                    if (aHits > 0)
                    {
                        float perHit = FX.Div(dFull, (float)aHits);
                        int nn = nRbA * trig + (trig < aHits - nRbA ? trig : aHits - nRbA);
                        sightFlat = FX.Add(sightFlat, FX.Mul(FX.Mul((float)nn, FX.Div((float)FourthStrikeCore.NextPct, 100f)), perHit));
                    }
                }
            }
        }

        /// <summary>[診断] 効果が書きうる欄 (Fx.Sig が足す)。</summary>
        public static int Sig(ref St s)
        {
            int h = s.charge;
            h = h * 31 + s.chgCapBonus; h = h * 31 + s.chgCapOff; h = h * 31 + s.chgTunerN; h = h * 31 + s.chgScorchN; h = h * 31 + s.chgLentTally;
            h = h * 31 + s.chgLentDone; h = h * 31 + s.escDelay; h = h * 31 + s.chgFour; h = h * 31 + s.chgFourPend; h = h * 31 + s.chgFourN;
            h = h * 31 + s.chgLeak; h = h * 31 + s.chgGauge; h = h * 31 + s.atkBonus; h = h * 31 + s.flatCut; h = h * 31 + s.chgCuirN;
            h = h * 31 + s.chgGauntN; h = h * 31 + s.chgStakeT;
            return h;
        }

        /// <summary>効果クラスの Execute (ChargeEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Motor:                                                                                 // 無限モーター (OnTurnEnd)
                {
                    if (s.kPreDef <= 0 || s.kHpLoss > 0) return;
                    int spare = s.blockTurn - s.kEnemyAtk;
                    if (spare > 0) AddChargeIn(ref s, spare < InfiniteMotor.Max ? spare : InfiniteMotor.Max);
                    return;
                }
                case Powder: { int n = s.rrTurn < ThunderPowder.MaxPerTurn ? s.rrTurn : ThunderPowder.MaxPerTurn; if (n > 0) AddChargeIn(ref s, ThunderPowder.Per * n); return; }   // 呼雷粉 (OnPostRoll・振り直し 1 回ごとに充電 +8・1 ターン 2 回まで)
                case Hammer: { int rebs = s.chgRebTT == s.turn ? s.chgRebT : 0; if (rebs > 0) s.atkBonus += RerollHammer.AtkPerReroll * rebs; return; }   // 引き直しの撃鉄 (OnWired・再起動ごと基礎攻撃 +7)
                case Tuner:                                                                                 // 過負荷チューナー
                {
                    if (trig == Fx.TBattleStart) { s.chgTuner = 1; return; }
                    int used = Fx.TurnN(s.turn, s.chgTunerN, s.chgTunerT);
                    if (used >= ChargeCore.TunerMaxPerTurn) return;
                    if (s.chgLastBefore < ChargeCore.OverchargeAt || s.kwAmount < ChargeCore.TunerMinSpend) return;
                    s.chgTunerT = s.turn; s.chgTunerN = used + 1;
                    AddChargeIn(ref s, ChargeCore.TunerRefund);
                    return;
                }
                case Jar:                                                                                   // 雷壷【規則】
                {
                    if (trig == Fx.TBattleStart) { s.chgCapOff = 1; return; }
                    int over = s.charge - CombatManager.ChargeMax;
                    if (over >= 4) { int take = over / 4; s.charge -= take < s.charge ? take : s.charge; }   // ctx.LoseCharge (出来事なし・本物の 4 は直書き)
                    return;
                }
                case Scorch:                                                                                // 焦げ導線 (OnChargeSpend)
                {
                    if (trig == Fx.TBattleStart) { s.chgScorchHeld = 1; return; }
                    int reb = s.chgRebTT == s.turn ? s.chgRebT : 0;
                    int cap = ScorchedWire.MaxPerTurn + ScorchedWire.RebootCapAdd * reb;
                    int done = Fx.TurnN(s.turn, s.chgScorchN, s.chgScorchT);
                    int want = s.kwAmount * ScorchedWire.Mul;
                    int dmg = cap - done < want ? cap - done : want;
                    if (dmg <= 0 || s.ehp <= 0) return;
                    s.chgScorchT = s.turn; s.chgScorchN = done + dmg;
                    Fx.DamageEnemy(ref s, dmg, T);
                    return;
                }
                case Helm:                                                                                  // 避雷の鉢金 (OnTurnEnd)
                {
                    if (s.kPreDef <= 0) return;
                    int n = s.kEnemyAtk / LightningHelm.Every * LightningHelm.Per;
                    if (n > LightningHelm.Max) n = LightningHelm.Max;
                    if (n > 0) AddChargeIn(ref s, n);
                    return;
                }
                case Catfish:                                                                               // 雷鯰の棘: OnWired の貫通・OnPostDealDamage のボスの混乱 +N (第 3 波・ChargeEffects.cs:190)
                    if (trig == Fx.TWired) { if (s.charge >= ChargeCore.OverchargeAt) { s.pen += CatfishSpine.Pen; s.chgCatT = s.turn; } else if (s.chgCatT == s.turn) s.chgCatT = 0; return; }
                    if (s.chgCatT == s.turn && s.turn > 0 && Fx.Hit(ref s)) BossFx.AddGaugeIn(ref s, T, CatfishSpine.Gauge);
                    return;
                case Spear:                                                                                 // 雷神槍 (OnPreDealDamage)
                    if (s.chgSpent >= ThunderSpear.Need && Fx.RealHit(ref s)) s.hitFinal += s.chgSpent * ThunderSpear.PctPer;
                    return;
                case Lent:                                                                                  // 貸与された時間【規則】
                {
                    int add = s.kwAmount;
                    if (add <= 0) return;
                    int before = s.chgLentTally;
                    s.chgLentTally = before + add;
                    int n = s.chgLentTally / LentTime.Every - before / LentTime.Every;
                    int left = LentTime.MaxPerBattle - s.chgLentDone;
                    if (left < n) n = left;
                    if (n <= 0) return;
                    s.chgLentDone += n;
                    s.escDelay += n;   // YachtRoleEffects.AddEscalationDelay
                    s.ts.extraNext += n;   // Rw.DrawNext (第 3 波)
                    return;
                }
                case Cuirass:                                                                               // 帯電の胸甲
                {
                    int n = NewSteps(s.chgSpent, s.turn, ref s.chgCuirN, ref s.chgCuirT, ChargedCuirass.Every, ChargedCuirass.MaxPerTurn);
                    if (n > 0) s.itemBlock += ChargedCuirass.Block * n;
                    return;
                }
                case Gauge:                                                                                 // 十五年目の計測器
                    if (trig != Fx.TWired)
                    {
                        if (s.charge >= Cap(ref s) && Fx.OncePerTurn(s.turn, ref s.chgGaugeT)) s.chgGauge = 1;
                        return;
                    }
                    if (s.chgGauge <= 0 || s.kAtkDice <= 0) return;
                    s.chgGauge = 0;
                    s.atkBonus += OldGauge.Atk;
                    return;
                case TopJar: { int n = s.kBlockDice + s.kSupDice; if (n > 0) { int add = ToppedJar.PerDie * n; if (add > ToppedJar.MaxPerTurn) add = ToppedJar.MaxPerTurn; AddChargeIn(ref s, add); } return; }      // 継ぎ足しの蓄電瓶 (OnWired: 防御/補助挿し +2・最大 +4)
                case Blanket: if (s.kBlockDice > 0) AddChargeIn(ref s, StaticBlanket.PerDie * s.kBlockDice); return;   // 静電気の毛布 (OnWired)
                case Flint:                                                                                 // 火打ちの針 (OnWired・撃の数 = 端子の結果の撃・再起動も)
                {
                    int n = s.kHits < FlintNeedle.MaxPerTurn ? s.kHits : FlintNeedle.MaxPerTurn;
                    if (n > 0) AddChargeIn(ref s, FlintNeedle.Per * n);
                    return;
                }
                case Leak:                                                                                  // 漏電する銅線
                {
                    if (trig == Fx.TTurnEnd) { s.chgLeak = s.chgSpent; return; }
                    int n = s.chgLeak * LeakyCopperWire.Pct / 100;
                    if (n > LeakyCopperWire.Max) n = LeakyCopperWire.Max;
                    s.chgLeak = 0;
                    if (n > 0) AddChargeIn(ref s, n);
                    return;
                }
                case Battery: AddChargeIn(ref s, 10); Fx.Mark(ref s, Battery); return;                       // 予備の蓄電池 (OnBattleStart・本物の 10 は直書き・網羅は OnBattleStart でも数える)
                case Gauntlet:                                                                              // 蓄電の小手
                {
                    int n = NewSteps(s.chgSpent, s.turn, ref s.chgGauntN, ref s.chgGauntT, StorageGauntlet.Every, int.MaxValue);
                    if (n > 0) s.atkBonus += StorageGauntlet.Atk * n;   // ctx.AddPlayerAttackOrDiceBonus (FlatAttackMul 1 は起動時に確かめた)
                    return;
                }
                case Cloak:                                                                                 // 絶縁の外套 (OnTurnStart)
                    if (s.charge < ChargeCore.OverchargeAt) return;
                    s.itemBlock += InsulatedCloak.Block;
                    s.flatCut += InsulatedCloak.Cut;
                    return;
                case Stake:                                                                                 // 避雷の杭 (ボスの混乱は通常の敵では何もしない)
                    if (s.chgSpent < LightningStake.Need || !Fx.OncePerTurn(s.turn, ref s.chgStakeT)) return;
                    BossFx.AddGaugeIn(ref s, T, LightningStake.Gauge);   // 第 3 波: ボスの混乱 +3 (ChargeEffects.cs:261・ブロックより先)
                    s.itemBlock += LightningStake.Block;
                    return;
                case Drum: s.chgCapBonus += ChargeCore.DrumCapAdd; return;                                  // 雷鳴の太鼓 (OnBattleStart・オーバークロックは Resolve5c)
                case Coil:                                                                                  // 溜め撃ちの誘導コイル
                {
                    if (trig == Fx.TPreDeal)
                    {
                        if (!Fx.RealHit(ref s)) return;
                        if (s.isReb != 0)
                        {
                            int ft = Fx.TurnN(s.turn, s.chgFourN, s.chgFourT);
                            if (ft > 0) s.hitFinal += FourthStrikeCore.NextPct * ft;
                            return;
                        }
                        if (s.chgFourPend <= 0) return;
                        s.chgFourPend--;
                        s.hitFinal += FourthStrikeCore.NextPct;
                        return;
                    }
                    int spentNow = s.kwAmount;
                    if (spentNow <= 0) return;
                    int prev = s.chgFour;
                    int next = prev + spentNow;
                    s.chgFour = next;
                    int triggers = next / FourthStrikeCore.Every - prev / FourthStrikeCore.Every;
                    if (triggers <= 0) return;
                    int done = Fx.TurnN(s.turn, s.chgFourN, s.chgFourT);
                    int dmg = FourthStrikeCore.DamageFor(s.chgRebB);
                    for (int k = 0; k < triggers && done < FourthStrikeCore.MaxPerTurn; k++)
                    {
                        done++;
                        s.chgFourT = s.turn; s.chgFourN = done;
                        if (dmg > 0 && s.ehp > 0) Fx.DamageEnemy(ref s, dmg, T);
                        s.chgFourPend += 1;
                    }
                    return;
                }
                case Leyden:                                                                                // 黒錫のライデン瓶 (OnTurnEnd・次のダウンの分は通常の敵では何もしない)
                {
                    int spent = s.chgSpent;
                    if (spent < ThunderReliquary.Need || s.ehp <= 0) return;
                    int pct = spent < ThunderReliquary.MaxPct ? spent : ThunderReliquary.MaxPct;
                    int dmg = (int)((long)pct * s.emax / 100);
                    if (dmg > 0) Fx.DamageEnemy(ref s, dmg, T);
                    BossFx.BuffNext(ref s, ThunderReliquary.DownBonusPct, 0, ThunderReliquary.DownCharge);   // 第 3 波: 次のダウン (ChargeEffects.cs:429)
                    return;
                }
            }
        }

        /// <summary>Chg.NewSteps: このターンの消費 every ごとに 1 段 (最大 max 段)。 新しく満ちた段の数。</summary>
        static int NewSteps(int spent, int turn, ref int n, ref int t, int every, int max)
        {
            int steps = spent / every; if (steps > max) steps = max;
            int had = Fx.TurnN(turn, n, t);
            if (steps <= had) return 0;
            t = turn; n = steps;
            return steps - had;
        }
    }
}
