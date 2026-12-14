// 端子の 68 通り (TerminalCards.Effect の基本でない端子)・山札の出し入れ (TerminalDeckState)・BOT の見積もり (DeckSums の端子の分) の GPU 版。
// 基本の札だけの山札は今までの道 (SimKernel.Turn の term = false・SuperWire.Choose) を通り、 基本でない札を持つ戦闘 (s.termOn・端子の流れのカーネル) は同じ SimKernel.Turn を term = true で通る (山札・配線は AxTerm.Draw / Wire)。
// 本物の行 (ref_root):
//   山札: TerminalCards.cs:1586-2011 (DrawTurn・SplitHand (規則 Pick・印なし)・ApplyRecall・DrawOne・BeforeShuffle・FinishTurn・DisposeFired・Burn・KeepsLastAttack)
//   解決: TerminalCards.Resolve (:894-1194) と Effect (:1458-1580)。 5c〜5g は秘宝の品 (第 3 波)・6b〜6e は賽・山札と役の品・挑戦カードが無いので素通し (CPU の見張り)
//   本体: CombatManager.Terminals.cs (DrawTerminalHand・ApplyTerminalOutcome・FinishTerminalTurn・SettleParry)・Turn.cs (撃の輪・〈鉤爪〉・行動不能・〈後の先〉)
//   BOT: AutoRunner.Terminals.cs の ChooseDeckWiring・ChooseDeckTargets・RecallBest・DeckSums (:111-386 の端子の分)・BotPlugRank、 Combat.cs の ReadOutOneHit・OptimalUtilityCore
// 第 3 波 (sim_termx): 秘宝と基本でない札を同時に持つ組を通す。 Resolve に 5c〜5g、 ターンは SimKernel.Turn (term = true) の 1 つにまとめた。
// 配列を作らない・例外を投げない (ILGPU)。 float の四則は FX。
using System.Runtime.CompilerServices;
using ILGPU;
using CombatSystem;

namespace GpuSim
{
    public partial struct St
    {
        public int termOn;                     // この戦闘の山札に基本でない札がある (AxTerm の道を通る)
        public G8 cardG;   // [rest-d] (語 8 つ・旧 cardG0/1)           // 戦闘の札の表: 局所の番号 (束の 4 bit) → TerminalCards.All の添字 (8 bit × 16)
        public Pk perm, exiled, retNext;   // [rest-d] Pk    // 常設 (場に残る)・この戦闘から外れた札・次のターンの手札へ戻る使い捨て (〈緊急再装填〉)
        public int copyNext, recallNext;       // 〈影写し〉の写し・〈有効活用〉の戻す札 (局所の番号・−1 = なし)
        public int deckN, deckCounter;         // ランの山札の枚数・〈柔軟な戦略〉(素 1 / 強化 2) を持つか (BOT の CounterPerFire)
        public float deckAvgW, cpf;            // ランの山札の札の素の点の平均 (〈火葬の剣〉)・CounterPerFire (戦闘の始めに 1 回)
        public TS ts;                          // TerminalBattleState
        public int nbStun, cbStun;             // nextTurnBuffs / currentBuffs の EnemyStunKey (〈石化の瞳〉)
        public int forceCrit;                  // ctx.forceCritical [perTurn]
        public float termMul;                  // CombatManager._termDamageMul (毎ターン 1)
        public int healTot;                    // ctx.healAppliedTotal (〈応急箱〉の「HP を失った後」)
        public Pk deck0; public ulong axCnt;   // [rest-d] Pk             // ランの山札 (局所の番号・ランの順 = 切る前)・軸ごとの秘宝の数 (AxisRules.Count・6 bit × 9 軸 = BOT の TargetWorth の軸の札・第 3 波)
    }

    /// <summary>TerminalBattleState の写し。 BOT は候補ごとに写しへ掛ける (Clone)。</summary>
    public struct TS
    {
        public int g0, g1, g2, g3, g4, g5, g6;  // 溜まり (gauge・札の名前ごと = 溜める札 7 通り: AxTerm.Tables の GaugeSlot)
        public ulong gOrd; public int gN, gHas; // 溜まりの辞書に入った順 (Dictionary の列挙の順・DeckSums が読む)
        public int oscLast, oscStreak, oscLastU, oscStreakU, firedTotal, ign, ignNext, stored, storedNext, extraNext, foundry, foundryTurn, mains;
        public int shuffles, shufNow, disposedTotal, bells, roleCount, roleStreak, roleLast, tturn;
        public int bagN, engT, dbl;   // 山札の軸 (AxDeck): 〈解体屋の袋〉が戻した回数・〈永久機関の主軸〉のこのターンの追加・このターンの倍化 (TerminalBattleState.bagReturns / engineDrawTurn / doubleAll)
        public int emberC, emberN;    // [rest-c] 残り火の賽 (TerminalBattleState.emberCarry / emberNext・AxDie)
        public int keptC, keptStreak; // [rest-c] 繋ぎの賽で残した札 (state.kept = 局所の番号 + 1・0 = なし)・続いたターン (keptStreak・6c)
        public float battleOutPct;    // 〈激昂〉(2026-12-11): この戦闘中の永続与ダメージ +%
    }

    /// <summary>TerminalEnv の写し (戦闘の今の値)。 第 3 波: 秘宝の口 (5c の還流・上限・〈二股の導線〉の払う量・配線より前の支払いの回数・臨界の爆発の数と【過熱】)。</summary>
    public struct TEnv
    {
        public int charge, cap, hp, maxHp, shield, eAtk, ePoison, eBleed, crits, jgLast, hpLost, eHp, eMax;
        public int tunerLeft, capSim, forkCost, spendsTurn, bursts, heatHot;
        public int whet;    // 第 4 波: env.whetBonus = run.terminalWhetBonus (St.termWhet)
        public int heavy;   // e.heavyTurn = Escalation.IsHeavyTurn (Terminals.cs:158・〈見切りの構え〉・まとめ 3: ボスの大技)
        public int prevHpLoss;   // 基本〈応急処置〉: 前ターンの敵攻撃による実被弾 HP
    }

    /// <summary>TerminalOutcome の写し。 撃は 4 つまで持つ (攻撃の端子 2 + 【再起動】2。 5 つ目 = 〈灼線鞭〉の 2 回目まで重なった時は数だけ進め、 GPU は書き出しの勝ちの欄 −1 で止め、 本物の側は RefHarness の見張りが止める)。
    /// 第 3 波: 5c〜5g (秘宝) の結果も持つ (本体の Resolve と同じ 1 つの結果)。</summary>
    public partial struct TO   // [rest-d] 5・6 撃目は Axes/AxRestD.cs
    {
        public int sd0, sd1, sd2;              // slotOfDie (直した後)
        public int attackAdd, blockAdd, chargeAdd, attackDice, blockDice, chargeDice, supportDice, attackPips, blockTerminals, atkCards;
        public float damageMul, outPct, critAdd, takenMul, enemyAtkMul;
        public int forceCrit, heal, selfDamage, shield, chargeSpend, nPays;
        public ulong payA, payB;               // chargePays (16 bit × 8・払った順)
        public int killMaxHp, killWhet, killGold, killChoices, killRefund, overheal, capAdd, shieldSpend, parryBlock, parryStore, parryMulPct, bossGaugeAdd, chargeFill;
        public int poison, heat, bleedOnHit, stunNext, ignoreDef, armorPen, roleNow, retreat;
        public int supDbl, supAmmo0, supAmmo1, supBlk, supDraw, supSmoke, supShots, supDmg, supPostBlk, supPostSmoke;
        public uint fired, reload;             // 発動した端子 (場の添字のビット)・〈緊急再装填〉が戻す端子
        public int firedNonBasic, disposedNow, copyTarget, burnTarget, recall, oscC, gearUsed;
        // 撃 (attackHits・attackHitDice・attackHitSlot・撃の端子に挿した振った目の最小と最大・5f の撃ごとの出血 attackHitBleed)
        public int nHit, hv0, hv1, hv2, hv3, hn0, hn1, hn2, hn3, hs0, hs1, hs2, hs3;
        public int hl0, hl1, hl2, hl3, hm0, hm1, hm2, hm3, hb0, hb1, hb2, hb3;
        // 発動した端子 (o.fired の並び = 場の順・3 枚まで): 場の添字・効果に入れた目 (sum・raw・num)・攻撃とブロックの増え (atkD・blkD = 5c の Best)
        public int nF, fs0, fs1, fs2, fsum0, fsum1, fsum2, fraw0, fraw1, fraw2, fnum0, fnum1, fnum2, fatk0, fatk1, fatk2, fblk0, fblk1, fblk2;
        // 5c (ChargeCore): 再起動の数 (o.rebooted)・再起動した発動番号の控え (2 bit × 4)・そのうち防御の端子・攻撃の撃・〈逆さ避雷針〉の被ダメ −N・オーバークロック・〈過負荷チューナー〉の残り
        public int nReb, rebPack, nRebBlk, nRbA, takenFlatCut, overclock, tunerLeft;
        public int mantle, blowpipe, heatDouble, dgGenSpend;   // 5d の被ダメ −%・防御無視 (網羅の印)・5g の〈燧石の指輪〉・[diag-charge] 汎用消費端子支払い
        public uint cFired;                    // [診断] 5c で働いた充電の旗の品 (番号 & 31 のビット・AxCharge.Resolve5c と同じ)
        public int dieHit, escClock, faBasicHeal;           // [rest-c] 6b の賽が何か足した ([診断])・〈時計〉・〈応急処置〉同ターン累計
    }

    public static partial class AxTerm
    {
        // ── 効果の番号 (基の端子・TerminalCards.BuildBase の並び。 CPU の表が baseId から引く) ──
        public const int E_Attack = 0, E_Block = 1, E_Charge = 2, E_Clock = 3, E_Igniter = 4, E_Detector = 5, E_DischargeTube = 6, E_Deathwish = 7, E_Relay = 8,
            E_Grinder = 9, E_Oscillator = 10, E_Twin = 11, E_Fuse = 12, E_Ground = 13, E_Insulator = 14, E_Parry = 15, E_Breaker = 16, E_Rectifier = 17,
            E_Battery = 18, E_Heal = 19, E_Capacitor = 20, E_Arrester = 21, E_Transformer = 22, E_Switchboard = 23, E_Amplifier = 24, E_VacuumTube = 25,
            E_Resonator = 26, E_Foundry = 27, E_Coolant = 28, E_Counter = 29, E_Preheater = 30, E_Mains = 31, E_TwinShot = 32, E_Harvester = 33, E_Whet = 34,
            E_LootBox = 35, E_Stripper = 36, E_Doubler = 37, E_Retainer = 38, E_StopSignal = 39, E_Fork = 40, E_Sight = 41, E_VitalRead = 42, E_Barb = 43,
            E_BloodTap = 44, E_Mister = 45, E_PoisonScale = 46, E_Stoker = 47, E_AfterHeat = 48, E_Leak = 49, E_BigDischarge = 50, E_Patch = 51, E_ShieldPush = 52,
            E_Detonator = 53, E_Piercer = 54, E_ReliefValve = 55, E_FirstAid = 56, E_FullCharge = 57, E_CoolShot = 58, E_Copier = 59, E_BurnOut = 60,
            E_BurnSlash = 61, E_Reload = 62, E_OneCut = 63, E_Gear = 64, E_Bell = 65, E_Mikiri = 66, E_Crush = 67, E_ReloadStand = 68, E_CommandArrow = 69, E_Count = 70;
        // 端子の表 (T[T[TI.TermBase] + …])
        public const int TM_Mode = 0, TM_PoolN = 1, TM_Pool = 2 /* 256 */, TM_NCard = 258, TM_CritBase = 259, TM_Excess = 260, TM_DelayPair = 261, TM_ChargePair = 262,
            TM_HealPair = 263, TM_GaugeEff = 264 /* 7: 溜まりの欄 → 効果の番号 */, TM_GaugeNeed = 272 /* 7 */, TM_Card = 288, CS = 16;
        public const int CF_Kind = 0, CF_Cap = 1, CF_Cond = 2, CF_Cost = 3, CF_Flags = 4, CF_Eff = 5, CF_Gauge = 6, CF_Need = 7, CF_Worth = 8, CF_Axis = 9;   // CF_Axis = 札の軸 (AxTerm.Axes の添字 + 1・0 = なし)
        /// <summary>候補ごとの効用の書き出しの幅 (場 15 枚・出目 2 個で (15 + 1)^2)。</summary>
        public const int MaxCand = 256;
        public const int FL_Basic = 1, FL_Disp = 2, FL_Perm = 4, FL_Up = 8, FL_Rare = 16;
        const int KAttack = (int)TerminalKind.Attack, KBlock = (int)TerminalKind.Block;

        // ── 札の束 ([rest-d] Pk = 6 bit × 40 枚・局所の札 64 種・AxRestD.cs) ──
        public static int PN(Pk p) => Pk.N(p);   // [rest-d]
        public static int PG(Pk p, int i) => Pk.Get(p, i);   // [rest-d]
        internal static int PG(ref Pk p, int i) => Pk.Get(p, i);
        public static Pk PPush(Pk p, int c) => Pk.Push(p, c);   // [rest-d]
        public static Pk PRemoveAt(Pk p, int at)
        {
            int n = Pk.N(p);
            if (at == n - 1 && n > 0) return Pk.SetN(p, n - 1);
            if (n <= 10 && at >= 0 && at < n)
            {
                int sh = 6 * at;
                ulong lo = sh == 0 ? 0UL : (p.w0 & ((1UL << sh) - 1UL));
                ulong hi = sh + 6 < 60 ? (((p.w0 & ((1UL << 60) - 1UL)) >> (sh + 6)) << sh) : 0UL;
                p.w0 = lo | hi; return Pk.SetN(p, n - 1);
            }
            Pk r = default; for (int i = 0; i < n; i++) if (i != at) r = PPush(r, PG(p, i)); return r;
        }   // [rest-d]
        internal static Pk PInsertAt(Pk p, int at, int c) { int n = PN(p); Pk r = default; for (int i = 0; i <= n; i++) { if (i == at) r = PPush(r, c); if (i < n) r = PPush(r, PG(p, i)); } return r; }   // [rest-d]
        internal static int PIndexOf(Pk p, int c) { int n = PN(p); for (int i = 0; i < n; i++) if (PG(p, i) == c) return i; return -1; }   // [rest-d]
        public static Pk PSwap(Pk p, int i, int j) { int a = PG(p, i), b = PG(p, j); return Pk.Set(Pk.Set(p, i, b), j, a); }   // [rest-d]

        // ── 札の定義 ──
        public static int Glob(ref St s, int local) => (int)((Pk.Word(ref s.cardG, local >> 3) >> (8 * (local & 7))) & 0xFF);   // [rest-d] 局所の札 64 種 (8 bit × 64)

        internal static int CF(ArrayView<int> T, int g, int f) => T[T[TI.TermBase] + TM_Card + g * CS + f];
        internal static int CFL(ArrayView<int> T, ref St s, int local, int f) => CF(T, Glob(ref s, local), f);
        /// <summary>TargetWorth (AutoRunner.Terminals.cs:1310・RewardBaseScore :1746): 軸の札は持っている軸の秘宝の数で決まる (0 = 0.3・それ以外 min(5, 1.5 + 0.75 × 数))・ほかは表の点。</summary>
        internal static float Worth(ArrayView<int> T, ref St s, int g)   // [rest-c] internal (AxDie.LinkMark の TargetWorth)
        {
            int a = CF(T, g, CF_Axis);
            if (a == 0) return Interop.IntAsFloat((uint)CF(T, g, CF_Worth));
            int depth = (int)((s.axCnt >> (6 * (a - 1))) & 63);
            if (depth <= 0) return 0.3f;
            float w = FX.Add(1.5f, FX.Mul(0.75f, (float)depth));
            return w < 5f ? w : 5f;
        }
        internal static bool Perm(ArrayView<int> T, ref St s, int local) => (CFL(T, ref s, local, CF_Flags) & FL_Perm) != 0;

        /// <summary>場 (常設 + 手札・この順)。</summary>
        public static Pk Board(ref St s)
        {
            Pk b = s.perm;
            for (int i = 0; i < PN(s.hand); i++) b = PPush(b, PG(s.hand, i));
            return b;
        }

        static bool HasSupCardInPile(ref St s, ArrayView<int> T, Pk p)
        {
            int n = PN(p);
            for (int i = 0; i < n; i++)
            {
                int eff = CFL(T, ref s, PG(p, i), CF_Eff);
                if (eff == E_ReloadStand || eff == E_CommandArrow) return true;
            }
            return false;
        }

        /// <summary>山札 (deck0 / draw / perm / hand) に援護専用カード (〈装填台〉・〈号令の一矢〉、強化版含む) が 1 枚以上あるか (CombatManager.ApplySupportBattleStart と完全一致)。</summary>
        public static bool HasSupportCard(ref St s, ArrayView<int> T)
            => s.termOn != 0 && (HasSupCardInPile(ref s, T, s.deck0) || HasSupCardInPile(ref s, T, s.draw) || HasSupCardInPile(ref s, T, s.perm) || HasSupCardInPile(ref s, T, s.hand));

        // =====================================================================
        //  戦闘の始め (TerminalDeckState.BeginBattle・CombatManager.BeginTerminalDeck)
        // =====================================================================
        /// <summary>山札を作って切る (Init から)。 戦闘 c の追加の札は Deck.Extra (CPU の DeckIds と同じ式)。 戻り値 = 山。</summary>
        public static Pk BeginBattle(ref St s, int c, ArrayView<int> T, ArrayView<ulong> K)   // [rest-d] Pk
        {
            s.copyNext = s.recallNext = -1; s.termMul = 1f;
            // 局所の番号: 0..3 は TerminalCards.All の 0..3 (攻撃・防御・充電・時計) のまま (秘宝なしの戦闘と同じ記録)・追加の札は 4 から出た順
            s.cardG = default; s.cardG.a = 0x03020100UL; int nLocal = 4;   // [rest-d]
            Pk d = default;   // [rest-d]
            for (int i = 0; i < T[TI.StartDeckCount]; i++) d = PPush(d, T[TI.StartDeck + i]);
            int tb = T[TI.TermBase];
            int n = ExtraCount(c, T);
            int ctr = 0;
            for (int j = 0; j < n; j++)
            {
                int g = Extra(c, j, T);
                int loc = -1;
                for (int q = 4; q < nLocal; q++) if (Glob(ref s, q) == g) loc = q;
                if (loc < 0)
                {
                    loc = nLocal++;
                    Pk.SetByte(ref s.cardG, loc, g);   // [rest-d]
                }
                d = PPush(d, loc);
                if (CF(T, g, CF_Eff) == E_Counter) ctr |= (CF(T, g, CF_Flags) & FL_Up) != 0 ? 2 : 1;
            }
            s.termOn = n > 0 ? 1 : 0;
            s.deckN = PN(d); s.deckCounter = ctr; s.deck0 = d;
            // BOT: 〈柔軟な戦略〉の CounterPerFire (Terminals.cs:648-656)。 〈火葬の剣〉の平均の点は持ち物で変わるので AfterLoadout
            float share = FX.Div((float)TerminalCards.HandSize, (float)PN(d)); if (share > 1f) share = 1f;
            float v = 0f;
            if ((ctr & 1) != 0) v = FX.Add(v, FX.Mul(TerminalCards.CounterPct / TerminalCards.CounterEvery, share));
            if ((ctr & 2) != 0) v = FX.Add(v, FX.Mul(TerminalCards.CounterPct / TerminalCards.CounterEveryUp, share));
            s.cpf = v;
            return SimKernel.ShufflePile(d, ref s, K);
        }

        /// <summary>持ち物を入れた後 (SimKernel.Init): 軸ごとの秘宝の数 (AxisRules.Count) と、 BOT の〈火葬の剣〉のランの山札の平均の点 (ランの山札の順に足す・TargetWorth)。</summary>
        public static void AfterLoadout(ref St s, ArrayView<int> T, ulong extraAxCnt = 0)
        {
            int tb = T[TI.TermBase], ab = tb + TM_Card + CS * T[tb + TM_NCard];   // 品の番号 → 軸 (Axes の添字 + 1)
            ulong cnt = extraAxCnt;
            for (int k = 0; k < s.nfx; k++) { int a = T[ab + Fx.Slot(ref s, k)]; if (a > 0 && ((cnt >> (6 * (a - 1))) & 63) < 63) cnt += 1UL << (6 * (a - 1)); }
            s.axCnt = cnt;
            Pk d = s.deck0;
            float sum = 0f;
            for (int i = 0; i < PN(d); i++) sum = FX.Add(sum, Worth(T, ref s, Glob(ref s, PG(d, i))));
            s.deckAvgW = FX.Div(sum, (float)PN(d));
        }

        /// <summary>戦闘 c に足す基本でない札の数 (term = 1〜3・term+ = 3〜6)。</summary>
        public static int ExtraCount(int c, ArrayView<int> T)
        {
            int tb = T[TI.TermBase], md = T[tb + TM_Mode], p = T[tb + TM_PoolN];
            if (md == 0 || p <= 0) return 0;
            ulong h = SimKernel.Mix(0x5445524D4445434BUL, (ulong)(long)c);
            return md == 4 ? 12 + (int)(h % 9UL) : md == 3 ? 0 : md == 2 ? 3 + (int)(h % 4UL) : 1 + (int)(h % 3UL);   // [rest-c] 3 = 基本の札だけ (時計の賽の端子の流れ) [rest-d] 4 = term++
        }
        /// <summary>戦闘 c の j 番目の追加の札 (TerminalCards.All の添字・候補から偏りなく・重なってよい)。</summary>
        public static int Extra(int c, int j, ArrayView<int> T)
        {
            int tb = T[TI.TermBase], p = T[tb + TM_PoolN];
            ulong h = SimKernel.Mix(0x5445524D4445434BUL, (ulong)(long)c);
            return T[tb + TM_Pool + (int)(SimKernel.Mix(h, (ulong)(long)j + 7UL) % (ulong)p)];
        }

        // =====================================================================
        //  ターンの始め: TerminalBattleState.BeginTurn → DrawTurn → DrawTerminalHand の残り
        // =====================================================================
        [MethodImpl(MethodImplOptions.NoInlining)] public static void Draw(ref St s, ArrayView<int> T, ArrayView<ulong> K)
        {
            s.ts.tturn++;
            s.ts.ign = s.ts.ignNext; s.ts.ignNext = 0;
            s.ts.shufNow = 0; s.ts.foundryTurn = 0; s.ts.engT = 0; s.ts.dbl = 0;   // BeginTurn: shuffledNow・engineDrawTurn・doubleAll
            s.ts.stored += s.ts.storedNext; s.ts.storedNext = 0;
            int extra = s.ts.extraNext; s.ts.extraNext = 0;
            int pursuitH = Chal.Active(ref s.chal) && s.bActive != 0 ? Chal.PursuitHand(s.chal.bufT) : 0;
            int size = TerminalCards.HandSize + extra + s.dkHand + pursuitH;     // + handBonus (〈整理された工具箱〉) + 〈追い打ち〉
            // SplitHand (規則 Pick・残す印なし・〈有効活用〉の旧い規則なし): 前のターンに止まっていた手札の札 (ヴェスカ〈停滞する時間〉・第 4 波) を名前で 1 枚ずつ残し、 残りは手札の順に捨て札へ
            Pk keep = default, rest = s.hand;
            for (int i = 0; i < PN(s.vStopCodes); i++) { int c = PG(s.vStopCodes, i), at = PIndexOf(rest, c); if (at >= 0) { rest = PRemoveAt(rest, at); keep = PPush(keep, c); } }
            AxDie.LinkTake(ref s, ref rest, ref keep);   // [rest-c] 繋ぎの賽の印 (SplitHand の marks・止まった札の後)
            for (int i = 0; i < PN(rest); i++) s.discard = PPush(s.discard, PG(rest, i));
            s.vStopCodes = default; s.vStop = 0;   // [rest-d]
            uint stopP = 0, stopH = 0;
            int stopThr = VescaFx.StopThr(ref s, T, TI.EnemyBase + s.eIdx * TI.EnemyStride);   // 引いた札 1 枚ごとに止める (常設も・"vesca.stagnant")
            // ApplyRecall: 捨て札から 1 枚 (名前の最初の 1 枚) を手札へ
            if (s.recallNext >= 0)
            {
                int at = PIndexOf(s.discard, s.recallNext);
                if (at >= 0) { s.discard = PRemoveAt(s.discard, at); keep = PPush(keep, s.recallNext); }
            }
            s.recallNext = -1;
            s.hand = keep;
            bool gateDeckStop = GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindDeck;
            int gateStopNegated = 0;
            int forceLeft = Chal.Active(ref s.chal) ? Chal.ClogStops(s.chal.debT, s.chal.sinMeta, s.turn) : 0;   // M6: 〈目詰まり〉/ 怠惰 v2 (Gate KindDeck で無効化しない)
            for (int g = 0; g < 64 && PN(s.hand) < size; g++)
            {
                if (PN(s.draw) == 0)
                {
                    if (PN(s.discard) == 0) break;
                    // BeforeShuffle (AxDeck: 切り直しの数・〈巡りの鐘〉・〈無銘の設計図〉・〈永久機関の主軸〉)・戻り値 = この切り直しで追加に引く枚数
                    int more = AxDeck.BeforeShuffle(T, ref s);
                    s.draw = SimKernel.ShufflePile(s.discard, ref s, K); s.discard = default;   // [rest-d]
                    size += more;
                    if (PN(s.draw) == 0) break;
                }
                int n = PN(s.draw);
                int c = PG(s.draw, n - 1);
                s.draw = PRemoveAt(s.draw, n - 1);
                bool stop = stopThr > 0 && (int)(SimKernel.Draw(s.salt, K[TI.K_Stop], s.cStop++) >> 40) < stopThr;
                if (stop && gateDeckStop && gateStopNegated < PN(s.perm)) { stop = false; gateStopNegated++; }
                if (stop) { if (s.tRing >= 0 && s.turn == s.tRing) s.vFired2 |= VescaFx.F2RingStop; else s.vFired |= VescaFx.ST; }
                if (Perm(T, ref s, c)) { if (stop) stopP |= 1u << PN(s.perm); s.perm = PPush(s.perm, c); continue; }   // 常設は場へ (手札の枠を使わない・止まった常設はこのターンだけ挿せない)
                if (!stop && forceLeft > 0) { forceLeft--; stop = true; }
                if (stop) { stopH |= 1u << PN(s.hand); s.vStopCodes = PPush(s.vStopCodes, c); }
                s.hand = PPush(s.hand, c);
            }
            AxDeck.MarkDraw(T, ref s, PN(s.hand), extra);   // [診断] 〈組み置きの配線束〉〈整理された工具箱〉
            if (s.copyNext >= 0) { s.hand = PPush(s.hand, s.copyNext); s.copyNext = -1; }   // 〈影写し〉の写し (引く枚数とは別)
            for (int i = 0; i < PN(s.retNext); i++) s.hand = PPush(s.hand, PG(s.retNext, i));   // 戻る使い捨て
            s.retNext = default;   // [rest-d]
            s.vStop = stopP | (stopH << PN(s.perm));   // 第 4 波: 止まった場所 (場 = 常設 + 手札の添字・TerminalBattleState.stopped)
            // DrawTerminalHand の残り: 〈激昂〉の永続与ダメ +% → 〈柔軟な戦略〉(場にある時だけ・素 → 強化の順・CombatManager.Terminals.cs:125-143)
            if (s.ts.battleOutPct > 0f) AddOutgoing(ref s, s.ts.battleOutPct);
            Pk b = Board(ref s); int m = PN(b);   // [rest-d]
            for (int pass = 0; pass < 2; pass++)
            {
                bool on = false;
                for (int sl = 0; sl < m; sl++)
                {
                    int g = Glob(ref s, PG(b, sl));
                    if (CF(T, g, CF_Eff) == E_Counter && ((CF(T, g, CF_Flags) & FL_Up) != 0) == (pass == 1)) on = true;
                }
                if (!on) continue;
                int stacks = s.ts.firedTotal / (pass == 1 ? TerminalCards.CounterEveryUp : TerminalCards.CounterEvery);
                if (stacks > 0) AddOutgoing(ref s, FX.Mul(TerminalCards.CounterPct, (float)stacks));
            }
        }

        static void AddOutgoing(ref St s, float pct) { if (pct <= 0f) return; if (s.outPool <= 0f) s.outPool = 1f; s.outPool = FX.Add(s.outPool, pct); }   // ctx.AddOutgoingPct

        // =====================================================================
        //  TerminalCards.Resolve
        // =====================================================================
        internal static int SD(ref TO o, int i) => i == 0 ? o.sd0 : i == 1 ? o.sd1 : o.sd2;
        static void SetSD(ref TO o, int i, int v) { if (i == 0) o.sd0 = v; else if (i == 1) o.sd1 = v; else o.sd2 = v; }
        static bool Plugged(ref TO o, int sl) => sl >= 0 && (o.sd0 == sl || o.sd1 == sl || o.sd2 == sl);
        static void Unplug(ref TO o, int sl) { if (o.sd0 == sl) o.sd0 = -1; if (o.sd1 == sl) o.sd1 = -1; if (o.sd2 == sl) o.sd2 = -1; }
        static int V(int i, int a, int b, int c) => i == 0 ? a : i == 1 ? b : c;
        internal static bool Fired(ref TO o, int sl) => ((o.fired >> sl) & 1) != 0;

        /// <summary>TerminalCards.Pay (:1429): 払う (〈過負荷チューナー〉の還流つき)・支払いは払った順に 8 回まで持つ (端子 3 + 5c 3 で 6 回まで)。</summary>
        static void Pay(ref TO o, ref int charge, int n, int capSim)
        {
            if (n <= 0) return;
            bool refund = o.tunerLeft > 0 && charge >= ChargeCore.OverchargeAt && n >= ChargeCore.TunerMinSpend;
            charge -= n; o.chargeSpend += n;
            int k = o.nPays < 7 ? o.nPays : 7;
            ulong v = (ulong)(uint)(n & 0xFFFF) << (16 * (k & 3));
            if (k < 4) o.payA |= v; else o.payB |= v;
            o.nPays++;
            if (refund) { o.tunerLeft--; int c = charge + ChargeCore.TunerRefund; charge = c < capSim ? c : capSim; }
        }
        public static int PayAt(ref TO o, int k) => (int)(((k < 4 ? o.payA : o.payB) >> (16 * (k & 3))) & 0xFFFF);

        static int HS(ref TO o, int h) => h == 0 ? o.hs0 : h == 1 ? o.hs1 : h == 2 ? o.hs2 : h == 3 ? o.hs3 : h == 4 ? o.hs4 : h == 5 ? o.hs5 : h == 6 ? o.hs6 : h == 7 ? o.hs7 : o.hs8;   // [rest-d]
        public static int HV(ref TO o, int h) => h == 0 ? o.hv0 : h == 1 ? o.hv1 : h == 2 ? o.hv2 : h == 3 ? o.hv3 : h == 4 ? o.hv4 : h == 5 ? o.hv5 : h == 6 ? o.hv6 : h == 7 ? o.hv7 : o.hv8;   // [rest-d]
        public static int HN(ref TO o, int h) => h == 0 ? o.hn0 : h == 1 ? o.hn1 : h == 2 ? o.hn2 : h == 3 ? o.hn3 : h == 4 ? o.hn4 : h == 5 ? o.hn5 : h == 6 ? o.hn6 : h == 7 ? o.hn7 : o.hn8;   // [rest-d]
        public static int HMx(ref TO o, int h) => h == 0 ? o.hm0 : h == 1 ? o.hm1 : h == 2 ? o.hm2 : h == 3 ? o.hm3 : h == 4 ? o.hm4 : h == 5 ? o.hm5 : h == 6 ? o.hm6 : h == 7 ? o.hm7 : o.hm8;   // [rest-d]
        public static int HMn(ref TO o, int h) => h == 0 ? o.hl0 : h == 1 ? o.hl1 : h == 2 ? o.hl2 : h == 3 ? o.hl3 : h == 4 ? o.hl4 : h == 5 ? o.hl5 : h == 6 ? o.hl6 : h == 7 ? o.hl7 : o.hl8;   // [rest-d]
        public static int HB(ref TO o, int h) => h == 0 ? o.hb0 : h == 1 ? o.hb1 : h == 2 ? o.hb2 : h == 3 ? o.hb3 : h == 4 ? o.hb4 : h == 5 ? o.hb5 : h == 6 ? o.hb6 : h == 7 ? o.hb7 : o.hb8;   // [rest-d]
        /// <summary>撃を 1 つ後ろへ足す (9 つまで持つ・10 つ目からは数だけ進める = 見張り)。 mn / mx = その端子に挿した振った目の最小・最大。</summary>
        static void PushHit(ref TO o, int hv, int hn, int sl, int mn, int mx)
        {
            int k = o.nHit;
            if (k == 0) { o.hv0 = hv; o.hn0 = hn; o.hs0 = sl; o.hl0 = mn; o.hm0 = mx; }
            else if (k == 1) { o.hv1 = hv; o.hn1 = hn; o.hs1 = sl; o.hl1 = mn; o.hm1 = mx; }
            else if (k == 2) { o.hv2 = hv; o.hn2 = hn; o.hs2 = sl; o.hl2 = mn; o.hm2 = mx; }
            else if (k == 3) { o.hv3 = hv; o.hn3 = hn; o.hs3 = sl; o.hl3 = mn; o.hm3 = mx; }
            else if (k == 4) { o.hv4 = hv; o.hn4 = hn; o.hs4 = sl; o.hl4 = mn; o.hm4 = mx; }   // [rest-d]
            else if (k == 5) { o.hv5 = hv; o.hn5 = hn; o.hs5 = sl; o.hl5 = mn; o.hm5 = mx; }   // [rest-d]
            else if (k == 6) { o.hv6 = hv; o.hn6 = hn; o.hs6 = sl; o.hl6 = mn; o.hm6 = mx; }   // [rest-d]
            else if (k == 7) { o.hv7 = hv; o.hn7 = hn; o.hs7 = sl; o.hl7 = mn; o.hm7 = mx; }   // [rest-d]
            else if (k == 8) { o.hv8 = hv; o.hn8 = hn; o.hs8 = sl; o.hl8 = mn; o.hm8 = mx; }   // [rest-d]
            o.nHit++;
        }
        /// <summary>端子 sl に挿した振った目の最小・最大 (BleedCore・CritCore.HitFaceMax は振った目 = 〈号令の剣〉の +1 の前で見る)。</summary>
        static void FaceOf(ref TO o, int nd, int d0, int d1, int d2, int sl, out int mn, out int mx)
        {
            mn = 0x7FFFFFFF; mx = 0;
            for (int i = 0; i < nd; i++) if (SD(ref o, i) == sl) { int d = V(i, d0, d1, d2); if (d < mn) mn = d; if (d > mx) mx = d; }
        }
        internal static int FS(ref TO o, int f) => f == 0 ? o.fs0 : f == 1 ? o.fs1 : o.fs2;

        /// <summary>IsCandidate (:1412): 自分でない・常設でない・止まっていない・出目が挿さっていない場の札。</summary>
        static bool IsCand(ArrayView<int> T, ref St s, ref Pk board, int m, ref TO o, int self, int x)
            => x >= 0 && x < m && x != self && ((s.vStop >> x) & 1) == 0 && !Perm(T, ref s, PG(ref board, x)) && !Plugged(ref o, x);   // 第 4 波: 止まった札は対象にならない (:1415)

        /// <summary>Resolve の Empty (:968-975): 選んだ対象が候補ならそれ、 でなければ左端の候補。</summary>
        static int Empty(ArrayView<int> T, ref St s, ref Pk board, int m, ref TO o, int self, ulong tgt)
        {
            int want = (int)((tgt >> (4 * self)) & 15) - 1;
            if (IsCand(T, ref s, ref board, m, ref o, self, want)) return want;
            for (int x = 0; x < m; x++) if (IsCand(T, ref s, ref board, m, ref o, self, x)) return x;
            return -1;
        }

        static int PS(int pi, int p0, int p1, int p2) { if (pi == 0) return p0; if (pi == 1) return p1; return p2; }

        static int GetG(ref TS st, int k) => k == 0 ? st.g0 : k == 1 ? st.g1 : k == 2 ? st.g2 : k == 3 ? st.g3 : k == 4 ? st.g4 : k == 5 ? st.g5 : st.g6;
        static void SetG(ref TS st, int k, int v) { if (k == 0) st.g0 = v; else if (k == 1) st.g1 = v; else if (k == 2) st.g2 = v; else if (k == 3) st.g3 = v; else if (k == 4) st.g4 = v; else if (k == 5) st.g5 = v; else st.g6 = v; }

        /// <summary>TerminalCards.Gauge (:1446): 溜まりを足し、 必要量ごとに発動 (max 回まで)。 辞書に無ければ末尾に入る。</summary>
        static int Gauge(ref TS st, int k, int add, int need, int max)
        {
            int gv = GetG(ref st, k) + add;
            if (((st.gHas >> k) & 1) == 0) { st.gHas |= 1 << k; st.gOrd |= (ulong)(uint)(k + 1) << (4 * st.gN); st.gN++; }
            int f = 0;
            if (need > 0 && gv >= need && max > 0) { f = gv / need; if (f > max) f = max; gv -= f * need; }
            SetG(ref st, k, gv);
            return f;
        }

        /// <summary>TerminalCards.Resolve (:894-1194・賽なし・挑戦カードなし・止まった札なし・条件の罰なし・山札の品 6c と役の品 6d は移していない = ItemReg の見張り)。
        /// wN = 出目ごとの挿し先・tgt = 対象 (場の添字 + 1 を 4 bit ずつ)。 方策は BOT (reboot = Auto・overclock = true)。
        /// sortHits = 5a の撃の順 (BotPlugRank = 場の順で解いた撃の大きさ k0..k2 の大きい順・同じなら場の順) に並べる (本体)。 BOT の候補の見積もりは場の順のまま。
        /// 第 3 波: 5c 充電 → 5d 毒 → 5e シールド → 5f 出血 → 5g 臨界 (秘宝の品・TerminalCards.cs:1074-1150) を本体と同じ所で通す。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] public static void Resolve(ArrayView<int> T, ref St s, ref TS st, ref Pk board, int m, int nd, int d0, int d1, int d2, int w0, int w1, int w2,
                                   ref TEnv env, ulong tgt, bool sortHits, int k0, int k1, int k2, int gearPipIn, out TO o)
        {
            o = default; o.damageMul = 1f; o.takenMul = 1f; o.enemyAtkMul = 1f; o.copyTarget = -1; o.burnTarget = -1; o.tunerLeft = env.tunerLeft;
            o.sd0 = nd > 0 && w0 >= 0 && w0 < m ? w0 : -1; o.sd1 = nd > 1 && w1 >= 0 && w1 < m ? w1 : -1; o.sd2 = nd > 2 && w2 >= 0 && w2 < m ? w2 : -1;
            int v0 = d0, v1 = d1, v2 = d2;
            // ── 0. 挿せる数を超えた分を外す (前の出目から・クァディルの色欲 MaxWiredDice) ──
            int wiredLeft = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
            if (wiredLeft <= 0) wiredLeft = nd;
            for (int i = 0; i < nd; i++)
            {
                int sl = SD(ref o, i); if (sl < 0) continue;
                int cnt = 0; for (int j = 0; j < i; j++) if (SD(ref o, j) == sl) cnt++;
                if (((s.vStop >> sl) & 1) != 0 || cnt >= CFL(T, ref s, PG(ref board, sl), CF_Cap) || (s.contre != 0 && CFL(T, ref s, PG(ref board, sl), CF_Kind) == KAttack) || wiredLeft <= 0) { SetSD(ref o, i, -1); continue; }   // [rest-b] コントラタック   // 第 4 波: 止まった札には挿せない (TerminalCards.cs:913)
                wiredLeft--;
            }
            // ── 1. 〈号令の剣〉: 他の出目すべて +1 (強化は挿した出目も) ──
            for (int i = 0; i < nd; i++)
            {
                int sl = SD(ref o, i); if (sl < 0) continue;
                int g = Glob(ref s, PG(ref board, sl));
                if (CF(T, g, CF_Eff) != E_Grinder) continue;
                bool self = (CF(T, g, CF_Flags) & FL_Up) != 0;
                if (0 != i || self) v0++;
                if (nd > 1 && (1 != i || self)) v1++;
                if (nd > 2 && (2 != i || self)) v2++;
            }
            // ── 2. 条件 (2 回: 〈共鳴〉は他の端子に同じ目) ──
            bool ign = st.ign != 0;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < nd; i++)
                {
                    int sl = SD(ref o, i); if (sl < 0) continue;
                    int cond = CFL(T, ref s, PG(ref board, sl), CF_Cond); bool ok = true;
                    int vi = V(i, v0, v1, v2);
                    if (!ign)
                    {
                        if (cond == (int)TerminalCond.SameElsewhere)
                        {
                            ok = false;
                            for (int j = 0; j < nd; j++) { int sj = SD(ref o, j); if (j != i && sj >= 0 && sj != sl && V(j, v0, v1, v2) == vi) ok = true; }
                        }
                        else if (cond == (int)TerminalCond.PairSame)
                        {
                            int same = 0, here = 0;
                            for (int j = 0; j < nd; j++) if (SD(ref o, j) == sl) { here++; if (V(j, v0, v1, v2) == vi) same++; }
                            ok = here == 2 && same == 2;
                        }
                        else ok = TerminalCards.CondOk((TerminalCond)cond, vi);
                    }
                    else if (cond == (int)TerminalCond.PairSame)
                    {
                        int here = 0; for (int j = 0; j < nd; j++) if (SD(ref o, j) == sl) here++;
                        ok = here == 2;
                    }
                    if (!ok) SetSD(ref o, i, -1);
                }
            // [速さ] 2 の後の挿し先 (最大 3 枠) を昇順・重複なしに並べる (3〜6 の m 回走査を最大 3 回へ短縮・場の順は完全維持)
            int p0 = -1, p1 = -1, p2 = -1, np = 0;
            {
                int a = o.sd0, b = o.sd1, c = o.sd2, t;
                if (a > b) { t = a; a = b; b = t; }
                if (b > c) { t = b; b = c; c = t; }
                if (a > b) { t = a; a = b; b = t; }
                if (a >= 0) { p0 = a; np = 1; }
                if (b >= 0 && b != p0) { if (np == 0) p0 = b; else p1 = b; np++; }
                if (c >= 0 && c != (np == 2 ? p1 : p0)) { if (np == 0) p0 = c; else if (np == 1) p1 = c; else p2 = c; np++; }
            }
            // ── 3. 充電の支払い (場の順・〈雷撃〉〈大結界〉は不足でも不発にせず素の効果で発動・CostNow は素通し) ──
            int charge = env.charge;
            uint fPaidMask = 0u;
            for (int pi = 0; pi < np; pi++)
            {
                int sl = PS(pi, p0, p1, p2);
                if (!Plugged(ref o, sl)) continue;
                int g = Glob(ref s, PG(ref board, sl));
                int cost = CF(T, g, CF_Cost);
                int eff3 = CF(T, g, CF_Eff);
                if (eff3 == E_BigDischarge) { if (charge <= 0) Unplug(ref o, sl); continue; }
                if (cost <= 0) continue;
                if (charge < cost)
                {
                    if (eff3 != E_DischargeTube && eff3 != E_Breaker) Unplug(ref o, sl);
                    continue;
                }
                Pay(ref o, ref charge, cost, env.capSim);
                if (eff3 == E_DischargeTube || eff3 == E_Breaker) o.dgGenSpend += cost;
                fPaidMask |= 1u << sl;
            }
            // ── 4. 〈火葬の剣〉〈影写し〉の対象なし・発動の条件・〈一刀両断〉 ──
            for (int pi = 0; pi < np; pi++)
            {
                int sl = PS(pi, p0, p1, p2);
                if (!Plugged(ref o, sl)) continue;
                int e = CFL(T, ref s, PG(ref board, sl), CF_Eff);
                if ((e == E_BurnOut || e == E_Copier) && Empty(T, ref s, ref board, m, ref o, sl, tgt) < 0) Unplug(ref o, sl);
            }
            for (int pi = 0; pi < np; pi++)
            {
                int sl = PS(pi, p0, p1, p2);
                if (!Plugged(ref o, sl)) continue;
                int e = CFL(T, ref s, PG(ref board, sl), CF_Eff);
                bool ok = e == E_Charge ? env.prevHpLoss > 0 : e == E_FirstAid ? env.hpLost != 0 : e == E_ReliefValve ? env.eAtk > 0 : e == E_BurnSlash ? st.disposedTotal >= 1 : true;   // SituationOk
                if (!ok) Unplug(ref o, sl);
            }
            if (np > 1)
            {
                int atkPlugged = 0;
                for (int pi = 0; pi < np; pi++) { int sl = PS(pi, p0, p1, p2); if (Plugged(ref o, sl) && CFL(T, ref s, PG(ref board, sl), CF_Kind) == KAttack) atkPlugged++; }
                if (atkPlugged > 1)
                    for (int pi = 0; pi < np; pi++) { int sl = PS(pi, p0, p1, p2); if (Plugged(ref o, sl) && CFL(T, ref s, PG(ref board, sl), CF_Eff) == E_OneCut) Unplug(ref o, sl); }
            }
            // ── 5. 効果 ──
            // 立つ役 (TerminalCards.RoleOf = AxRole.Decide の s.rlNow・〈万象の賽盆〉の格上げ込み・2 個そろい 1 / ゾロ目 2。 連なりは端子の流れでは止める = AxTerm.Tables)
            if (s.rlNow > 0) o.roleNow = AxRole.IsBig(s.rlNow - 1) ? 2 : 1;
            bool doubler = st.dbl != 0;   // 〈永久機関の主軸〉(BeforeShuffle) の doubleAll (TerminalCards.cs:1000)
            for (int pi = 0; pi < np; pi++) { int sl = PS(pi, p0, p1, p2); if (Plugged(ref o, sl) && CFL(T, ref s, PG(ref board, sl), CF_Eff) == E_Doubler) doubler = true; }
            if (AxRole.Doubler(ref s, nd, v0, v1, v2)) { doubler = true; o.dieHit = 1; }   // [rest-c] 連なりの賽 (TerminalCards.cs:999・〈号令の剣〉の後の目で連番)
            int pipMul = 1;
            for (int pi = 0; pi < np; pi++) { int sl = PS(pi, p0, p1, p2); if (Plugged(ref o, sl) && CFL(T, ref s, PG(ref board, sl), CF_Eff) == E_Transformer) pipMul *= doubler ? 4 : 2; }
            int foundryNow = 0;
            int gearPip = gearPipIn; bool gearUsed = false;
            if (gearPip < 0)
            {
                gearPip = 0;
                for (int sl = 0; sl < m; sl++)
                {
                    int g = Glob(ref s, PG(ref board, sl));
                    if (CF(T, g, CF_Eff) == E_Gear && ((s.vStop >> sl) & 1) == 0) gearPip += (CF(T, g, CF_Flags) & FL_Up) != 0 ? TerminalCards.GearPipUp : TerminalCards.GearPip;   // 第 4 波: 止まった〈歯車の軸〉は数えない (TerminalCards.cs:1012)
                }
            }
            for (int pi = 0; pi < np; pi++)
            {
                int sl = PS(pi, p0, p1, p2);
                if (!Plugged(ref o, sl)) continue;
                int g = Glob(ref s, PG(ref board, sl));
                int eff = CF(T, g, CF_Eff), kind = CF(T, g, CF_Kind), fl = CF(T, g, CF_Flags);
                bool up = (fl & FL_Up) != 0, basic = (fl & FL_Basic) != 0;
                int sum = 0, num = 0;
                for (int i = 0; i < nd; i++) if (SD(ref o, i) == sl) { sum += CxFx.Die(ref s, V(i, v0, v1, v2) + foundryNow, kind); num++; }   // 〈罪悪感〉の削り 0   // [F-cx]
                bool gearHere = gearPip > 0 && !gearUsed && !basic;
                if (gearHere) sum += gearPip * num;
                int raw = sum;
                if (kind == KAttack) sum *= pipMul;
                bool heavyDie = s.dieK == AxDie.K_Heavy && env.heavy != 0 && (kind == KAttack || kind == KBlock);
                if (heavyDie) sum *= 2;
                if (eff == E_Deathwish)
                {
                    int cost = up ? TerminalCards.DeathwishHpCostUp : TerminalCards.DeathwishHpCost;
                    if (cost > env.hp - 1 - o.selfDamage) { Unplug(ref o, sl); continue; }
                    o.selfDamage += cost;
                    o.killRefund += cost;
                }
                int paidAll = 0;
                if (eff == E_BigDischarge) { paidAll = charge; Pay(ref o, ref charge, charge, env.capSim); }
                o.fired |= 1u << sl;
                if (heavyDie) o.dieHit = 1;
                if (gearHere) { gearUsed = true; o.gearUsed = 1; }
                if (!basic) o.firedNonBasic++;
                if (kind == KAttack) { o.attackDice += num; o.attackPips += raw; o.atkCards++; }
                else if (kind == KBlock) { o.blockDice += num; o.blockTerminals++; }
                else o.supportDice += num;
                int times = doubler && eff != E_Doubler ? 2 : 1;
                int atkBefore = o.attackAdd, blkBefore = o.blockAdd, fBefore = st.foundry;
                int emp = eff == E_Copier || eff == E_BurnOut ? Empty(T, ref s, ref board, m, ref o, sl, tgt) : -1;
                bool chargePaid = ((fPaidMask >> sl) & 1u) != 0u;
                for (int t = 0; t < times; t++) Effect(T, ref st, ref o, ref env, eff, up, g, sum, raw, num, paidAll, chargePaid, ref charge, emp);
                if ((fl & FL_Disp) != 0) o.disposedNow++;
                if ((s.dkf & (int)DeckItems.Mold) != 0 && CF(T, g, CF_Cond) != 0)      // 〈型合わせの古鍵〉(TerminalCards.cs:1057): 条件のある端子の攻撃・ブロック +6・補助はブロック +8 (撃に入る = 下の PushHit の前)
                {
                    if (kind == KAttack) o.attackAdd += TerminalCards.MoldBonus; else if (kind == KBlock) o.blockAdd += TerminalCards.MoldBonus; else if (kind == (int)TerminalKind.Support) o.blockAdd += TerminalCards.MoldSupportBlock;
                }
                foundryNow += st.foundry - fBefore;
                if (kind == KAttack)
                {
                    FaceOf(ref o, nd, d0, d1, d2, sl, out int mn, out int mx);
                    int hitGain = o.attackAdd - atkBefore;
                    if (num >= 2 && (eff == E_Twin || eff == E_TwinShot))
                    {
                        int h1 = (hitGain + 1) / 2, h2 = hitGain - h1;
                        PushHit(ref o, h1, 1, sl, mn, mx);
                        PushHit(ref o, h2, 1, sl, mn, mx);
                    }
                    else PushHit(ref o, hitGain, num, sl, mn, mx);
                }
                // 発動の並び (o.fired・場の順) と 5c の控え (fSum・fRaw・fNum・atkD・blkD)。 発動は挿した端子だけなので出目の数 (3) まで
                int fa = o.attackAdd - atkBefore, fb = o.blockAdd - blkBefore;
                if (o.nF == 0) { o.fs0 = sl; o.fsum0 = sum; o.fraw0 = raw; o.fnum0 = num; o.fatk0 = fa; o.fblk0 = fb; }
                else if (o.nF == 1) { o.fs1 = sl; o.fsum1 = sum; o.fraw1 = raw; o.fnum1 = num; o.fatk1 = fa; o.fblk1 = fb; }
                else { o.fs2 = sl; o.fsum2 = sum; o.fraw2 = raw; o.fnum2 = num; o.fatk2 = fa; o.fblk2 = fb; }
                o.nF++;
            }
            // ── 5a. 撃の順 (本体: BOT の BotPlugRank → SortHitsByPlug。 ここまでの撃は全部 攻撃の端子の撃) ──
            if (sortHits && o.nHit > 1) SortHits(ref o, k0, k1, k2);
            // ── 5c. 充電のコアアクション (TerminalCards.cs:1074-1141・BOT の reboot = Auto・overclock = true) ──
            int cf = s.cf;
            if (cf != 0)
            {
                if ((cf & (int)ChargeItems.Fork) != 0)
                {
                    int f = Best(T, ref s, ref board, ref o, 0, env.eAtk);
                    if (f >= 0 && charge >= env.forkCost) { Pay(ref o, ref charge, env.forkCost, env.capSim); Refire(T, ref s, ref st, ref o, ref env, ref board, m, nd, d0, d1, d2, tgt, f, fPaidMask, ref charge); o.cFired |= AxCharge.Bit(AxCharge.Fork); }
                }
                if ((cf & (int)ChargeItems.Rod) != 0 && env.eAtk > 0 && charge >= ChargeCore.RodCost)
                {
                    Pay(ref o, ref charge, ChargeCore.RodCost, env.capSim); o.takenFlatCut += ChargeCore.RodCut; o.cFired |= AxCharge.Bit(AxCharge.Rod);
                    int f = Best(T, ref s, ref board, ref o, 2, env.eAtk);
                    if (f >= 0) Refire(T, ref s, ref st, ref o, ref env, ref board, m, nd, d0, d1, d2, tgt, f, fPaidMask, ref charge);
                }
                if ((cf & (int)ChargeItems.Drum) != 0 && o.nHit > 0 && charge >= ChargeCore.OverclockNeed)
                {
                    Pay(ref o, ref charge, Chal.Active(ref s.chal) ? Chal.RebootCost(ChargeCore.OverclockCost, s.chal.bufT) : ChargeCore.OverclockCost, env.capSim);
                    o.overclock = 1; o.cFired |= AxCharge.Bit(AxCharge.Drum);
                }
                if ((cf & (int)ChargeItems.Whip) != 0 && env.spendsTurn + o.nPays >= ChargeCore.WhipSpendsFirst)
                {
                    bool had = o.nReb > 0;
                    int f = Best(T, ref s, ref board, ref o, 1, env.eAtk);
                    if (f >= 0)
                    {
                        o.cFired |= AxCharge.Bit(AxCharge.Whip);
                        Refire(T, ref s, ref st, ref o, ref env, ref board, m, nd, d0, d1, d2, tgt, f, fPaidMask, ref charge);
                        if (had && env.spendsTurn + o.nPays >= ChargeCore.WhipSpendsSecond) Refire(T, ref s, ref st, ref o, ref env, ref board, m, nd, d0, d1, d2, tgt, f, fPaidMask, ref charge);
                    }
                }
            }
            // ── 5d. 毒の品 (PoisonCore.ApplyToTerminals: 撃の数は再起動の撃も・〈蛇血瓶〉は発動した攻撃の端子の振った目) ──
            int pf = s.pf;
            if (pf != 0)
            {
                int hits = o.nHit;
                if ((pf & (int)PoisonItems.GreenKnife) != 0 && hits > 0) o.poison += PoisonCore.KnifePoison * (hits < PoisonCore.KnifeMax ? hits : PoisonCore.KnifeMax);
                if ((pf & (int)PoisonItems.Serpent) != 0 && hits > 0)
                {
                    int n = 0;
                    for (int f = 0; f < o.nF; f++)
                    {
                        int sl = FS(ref o, f);
                        if (n >= PoisonCore.SerpentMax || CFL(T, ref s, PG(ref board, sl), CF_Kind) != KAttack) continue;
                        FaceOf(ref o, nd, d0, d1, d2, sl, out _, out int mx);
                        if (mx >= PoisonCore.SerpentFace) n++;
                    }
                    o.poison += PoisonCore.SerpentPoison * n;
                }
                if ((pf & (int)PoisonItems.Taster) != 0 && o.attackDice > 0 && o.blockDice > 0) { o.poison += PoisonCore.TasterPoison; o.heal += PoisonCore.TasterHeal; }
                if ((pf & (int)PoisonItems.Thorn) != 0 && o.blockDice > 0) o.blockAdd += PoisonCore.ThornBlock;
            }
            // ── 5e. シールドの品 (ShieldCore.ApplyToTerminals) ──
            if (s.shf != 0) o.shield += AxShield.Hits5e(s.shf, o.blockDice, nd, env.eAtk);
            // ── 5f. 出血の品 (BleedCore.ApplyToTerminals: 撃ごとの出血と攻撃 +N・〈留め金〉は発動した攻撃の端子の数) ──
            if (s.bf != 0 && o.nHit > 0)
            {
                int aFired = 0;
                for (int f = 0; f < o.nF; f++) if (CFL(T, ref s, PG(ref board, FS(ref o, f)), CF_Kind) == KAttack) aFired++;
                int nh = o.nHit < 9 ? o.nHit : 9;   // [rest-d]
                AxBleed.Hits5f(s.bf, env.eBleed, env.eHp, env.eMax, nh, aFired, o.hl0, o.hm0, o.hl1, o.hm1, o.hl2, o.hm2, o.hl3, o.hm3, o.hl4, o.hm4, o.hl5, o.hm5, o.hl6, o.hm6, o.hl7, o.hm7, o.hl8, o.hm8,   // [rest-d]
                               out int a0, out int a1, out int a2, out int a3, out int a4, out int a5, out int a6, out int a7, out int a8, out o.hb0, out o.hb1, out o.hb2, out o.hb3, out o.hb4, out o.hb5, out o.hb6, out o.hb7, out o.hb8);   // [rest-d]
                o.hv0 += a0; o.hv1 += a1; o.hv2 += a2; o.hv3 += a3; o.hv4 += a4; o.hv5 += a5; o.hv6 += a6; o.hv7 += a7; o.hv8 += a8; o.attackAdd += a0 + a1 + a2 + a3 + a4 + a5 + a6 + a7 + a8;   // [rest-d]
            }
            // ── 5g. 臨界の品 (HeatCore.ApplyToTerminals): 〈燻りの革胸当て〉のブロック (発動・再起動した防御の端子)・〈燧石の指輪〉 (臨界は ApplyTerminalOutcome の AddWiredHeat) ──
            if (s.hf != 0)
            {
                o.blockAdd += AxHeat.Block5g(s.hf, o.blockTerminals);   // o.blockTerminals = 発動した防御の端子 + 防御の再起動 (Refire が足す)
                o.heatDouble = AxHeat.Double5g(s.hf, o.nHit) ? 1 : 0;
            }
            // ── 5b. 〈緊急再装填〉: このターンに使った他の使い捨てを 1 枚 (場の右から) ──
            for (int f = 0; f < o.nF; f++)
            {
                int sl = FS(ref o, f);
                if (CFL(T, ref s, PG(ref board, sl), CF_Eff) != E_Reload) continue;
                for (int f2 = o.nF - 1; f2 >= 0; f2--)
                {
                    int t = FS(ref o, f2);
                    if (t != sl && (CFL(T, ref s, PG(ref board, t), CF_Flags) & FL_Disp) != 0 && ((o.reload >> t) & 1) == 0) { o.reload |= 1u << t; break; }
                }
            }
            // ── 6. 他の端子を見る効果 ──
            for (int pi = 0; pi < np; pi++)
            {
                int sl = PS(pi, p0, p1, p2);
                if (!Plugged(ref o, sl)) continue;
                int g = Glob(ref s, PG(ref board, sl));
                if (CF(T, g, CF_Eff) == E_Relay) o.attackAdd += ((CF(T, g, CF_Flags) & FL_Up) != 0 ? TerminalCards.RelayPerFiredUp : TerminalCards.RelayPerFired) * o.firedNonBasic * (doubler ? 2 : 1);
            }
            st.firedTotal += o.firedNonBasic;
            st.disposedTotal += o.disposedNow;
            if (o.attackDice > 0 && st.stored > 0) { o.attackAdd += st.stored; st.stored = 0; }
            // 6b 賽 (DiePassives.ApplyToTerminals・TerminalCards.cs:1179)・6e 挑戦カードはなし (CPU の見張り)
            if (s.dieK != 0) AxDie.Term6b(T, ref s, ref st, board, nd, v0, v1, v2, ref o, ref env);   // [rest-c]
            // 6c 山札の品 (ApplyDeckItems・AxDeck): 攻撃 +N は撃 1 つずつに足す。 〈留め金の栞〉〈取っておきの銀弾〉は残す印 (BOT は付けない = 見張り) が要るので届かない
            if (s.dkf != 0) AxDeck.Items6c(T, ref s, ref st, board, m, nd, ref o, false);
            // 6d 援護の軸 (ApplySupportWiringAndForecast・TerminalCards.cs:1427): カード発動装填・装填台・号令の一矢・メトロノーム・配線条件秘宝・攻撃命中見込み
            o.supDbl = doubler ? 1 : 0;
            o.supAmmo0 = s.sup.ammo; o.supAmmo1 = o.supAmmo0;
            {
                bool hasSupCard = false;
                for (int i = 0; i < o.nF && !hasSupCard; i++)
                {
                    int e = CFL(T, ref s, PG(ref board, FS(ref o, i)), CF_Eff);
                    if (e == E_ReloadStand || e == E_CommandArrow) hasSupCard = true;
                }
                if (s.sup.items != 0 || s.sup.supplyBlk != 0 || hasSupCard)
                    Support6d(T, ref s, ref st, ref board, nd, doubler, ref env, ref o);
            }
            // 6e 挑戦カード (ApplyCardBuffs・TerminalCards.cs:1415-1424)
            if (Chal.Active(ref s.chal))
            {
                int cEach = Chal.BladeAtk(s.chal.bufT) + (s.bActive != 0 ? Chal.PursuitAtk(s.chal.bufT) : 0);
                if (cEach > 0 && o.nHit > 0)
                {
                    o.hv0 += cEach; if (o.nHit > 1) o.hv1 += cEach; if (o.nHit > 2) o.hv2 += cEach; if (o.nHit > 3) o.hv3 += cEach; if (o.nHit > 4) o.hv4 += cEach; if (o.nHit > 5) o.hv5 += cEach; if (o.nHit > 6) o.hv6 += cEach; if (o.nHit > 7) o.hv7 += cEach; if (o.nHit > 8) o.hv8 += cEach;
                    o.attackAdd += cEach * o.nHit;
                }
                int db = Chal.DisposeBlock(s.chal.bufT);
                if (db > 0 && o.disposedNow > 0) o.blockAdd += db * o.disposedNow;
                int fsb = st.tturn == 1 ? Chal.FirstStrikeBleed(s.chal.bufT) : 0;
                if (fsb > 0 && o.nHit > 0)
                {
                    o.hb0 += fsb; if (o.nHit > 1) o.hb1 += fsb; if (o.nHit > 2) o.hb2 += fsb; if (o.nHit > 3) o.hb3 += fsb; if (o.nHit > 4) o.hb4 += fsb; if (o.nHit > 5) o.hb5 += fsb; if (o.nHit > 6) o.hb6 += fsb; if (o.nHit > 7) o.hb7 += fsb; if (o.nHit > 8) o.hb8 += fsb;
                }
            }
        }

        /// <summary>5c の Rebootable + Best (TerminalCards.cs:1087-1103)。 mode 0 = 攻撃か防御 (AutoValue)・1 = 攻撃だけ・2 = 防御だけ。 戻り値 = 発動の並びの添字 (−1 = なし)。</summary>
        static int Best(ArrayView<int> T, ref St s, ref Pk board, ref TO o, int mode, int eAtk)
        {
            int best = -1, bv = 0;
            for (int f = 0; f < o.nF; f++)
            {
                int c = PG(ref board, FS(ref o, f));
                int k = CFL(T, ref s, c, CF_Kind), e = CFL(T, ref s, c, CF_Eff);
                if (e == E_BigDischarge || e == E_Doubler) continue;
                if (mode == 1 ? k != KAttack : mode == 2 ? k != KBlock : k != KAttack && k != KBlock) continue;
                int ad = f == 0 ? o.fatk0 : f == 1 ? o.fatk1 : o.fatk2, bd = f == 0 ? o.fblk0 : f == 1 ? o.fblk1 : o.fblk2;
                int val = mode == 1 ? ad : mode == 2 ? bd : ChargeCore.AutoValue(ad, bd, eAtk, o.blockAdd);
                if (val > bv) { bv = val; best = f; }
            }
            return best;
        }

        /// <summary>5c の Refire: 発動した端子 (発動の並びの f 番目) の効果を、 控えた量でもう 1 回 (倍化は掛けない・攻撃の端子なら撃を後ろへ 1 つ)。</summary>
        static void Refire(ArrayView<int> T, ref St s, ref TS st, ref TO o, ref TEnv env, ref Pk board, int m, int nd, int d0, int d1, int d2, ulong tgt, int f, uint fPaidMask, ref int charge)
        {
            int sl = FS(ref o, f), g = Glob(ref s, PG(ref board, sl));
            int eff = CF(T, g, CF_Eff), kind = CF(T, g, CF_Kind);
            bool up = (CF(T, g, CF_Flags) & FL_Up) != 0;
            int a0 = o.attackAdd, b0 = o.blockAdd;
            int emp = eff == E_Copier || eff == E_BurnOut ? Empty(T, ref s, ref board, m, ref o, sl, tgt) : -1;
            int fnum = f == 0 ? o.fnum0 : f == 1 ? o.fnum1 : o.fnum2;
            bool chargePaid = ((fPaidMask >> sl) & 1u) != 0u;
            Effect(T, ref st, ref o, ref env, eff, up, g, f == 0 ? o.fsum0 : f == 1 ? o.fsum1 : o.fsum2, f == 0 ? o.fraw0 : f == 1 ? o.fraw1 : o.fraw2,
                   fnum, 0, chargePaid, ref charge, emp);
            if (kind == KAttack)
            {
                FaceOf(ref o, nd, d0, d1, d2, sl, out int mn, out int mx);
                int hitGain = o.attackAdd - a0;
                if (fnum >= 2 && (eff == E_Twin || eff == E_TwinShot))
                {
                    int h1 = (hitGain + 1) / 2, h2 = hitGain - h1;
                    PushHit(ref o, h1, 0, sl, mn, mx);
                    PushHit(ref o, h2, 0, sl, mn, mx);
                    o.nRbA += 2;
                }
                else { PushHit(ref o, hitGain, 0, sl, mn, mx); o.nRbA++; }
            }
            else if (kind == KBlock) { o.blockTerminals++; o.nRebBlk++; }
            int da = o.attackAdd - a0, db = o.blockAdd - b0;
            if (f == 0) { o.fatk0 += da; o.fblk0 += db; } else if (f == 1) { o.fatk1 += da; o.fblk1 += db; } else { o.fatk2 += da; o.fblk2 += db; }
            o.rebPack |= (f & 3) << (2 * o.nReb);
            o.nReb++;
        }

        /// <summary>5a: 攻撃の端子の撃 (3 つまで) を鍵 (k0..k2 = 場の順で解いた撃の大きさ) の大きい順に (安定・同じなら場の順)。</summary>
        static void SortHits(ref TO o, int k0, int k1, int k2)
        {
            if (o.nHit > 1 && k1 > k0) { SwapHit(ref o, 0, 1); int a = k0; k0 = k1; k1 = a; }
            if (o.nHit > 2 && k2 > k1)
            {
                SwapHit(ref o, 1, 2); int a = k1; k1 = k2; k2 = a;
                if (k1 > k0) SwapHit(ref o, 0, 1);
            }
        }
        static void SwapHit(ref TO o, int i, int j)
        {
            if (i == 0)
            {
                int a = o.hv0; o.hv0 = o.hv1; o.hv1 = a; a = o.hn0; o.hn0 = o.hn1; o.hn1 = a; a = o.hs0; o.hs0 = o.hs1; o.hs1 = a;
                a = o.hl0; o.hl0 = o.hl1; o.hl1 = a; a = o.hm0; o.hm0 = o.hm1; o.hm1 = a;
            }
            else
            {
                int a = o.hv1; o.hv1 = o.hv2; o.hv2 = a; a = o.hn1; o.hn1 = o.hn2; o.hn2 = a; a = o.hs1; o.hs1 = o.hs2; o.hs2 = a;
                a = o.hl1; o.hl1 = o.hl2; o.hl2 = a; a = o.hm1; o.hm1 = o.hm2; o.hm2 = a;
            }
        }

        /// <summary>TerminalCards.Effect (:1458)。 emp = 〈影写し〉〈火葬の剣〉の対象 (呼び手が Empty で決めた)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)] static void Effect(ArrayView<int> T, ref TS st, ref TO o, ref TEnv env, int id, bool up, int g, int sum, int raw, int num, int paidAll, bool chargePaid, ref int charge, int emp)
        {
            int p1 = up ? TerminalCards.UpPip : 0, p2 = up ? TerminalCards.UpPipBlock2 : 0;
            switch (id)
            {
                case E_Attack: o.attackAdd += sum + p1; break;
                case E_Relay: case E_Grinder: case E_Counter: o.attackAdd += sum; break;
                case E_Twin: o.attackAdd += sum + (num >= 2 ? (up ? TerminalCards.TwinPairBonusUp : TerminalCards.TwinPairBonus) : 0); break;
                case E_Harvester: o.attackAdd += sum; o.killMaxHp += up ? TerminalCards.HarvesterMaxHpUp : TerminalCards.HarvesterMaxHp; break;
                case E_LootBox: o.attackAdd += sum + (up ? TerminalCards.LootAttackUp : TerminalCards.LootAttack); o.killGold += up ? TerminalCards.LootGoldUp : TerminalCards.LootGold; break;
                case E_Stripper: o.attackAdd += sum; o.killChoices += up ? TerminalCards.StripperChoicesUp : TerminalCards.StripperChoices; break;
                case E_Block: o.blockAdd += sum + p1; break;
                case E_Charge:
                {
                    if (env.prevHpLoss > 0 && sum > 0)
                    {
                        int pct = sum * (up ? TerminalCards.FirstAidBasicPctUp : TerminalCards.FirstAidBasicPct);
                        if (pct > 100) pct = 100;
                        int h = (env.prevHpLoss * pct + 50) / 100;
                        if (h < 1) h = 1;
                        if (h > env.prevHpLoss) h = env.prevHpLoss;
                        int can = env.prevHpLoss - o.faBasicHeal;
                        if (can < 0) can = 0;
                        int add = h < can ? h : can;
                        o.faBasicHeal += add;
                        o.heal += add;
                    }
                    break;
                }
                case E_Igniter: o.attackAdd += up ? TerminalCards.IgniterAttackUp : TerminalCards.IgniterAttack; o.bossGaugeAdd += up ? TerminalCards.IgniterGaugeUp : TerminalCards.IgniterGauge; break;
                case E_Detector: o.attackAdd += sum * TerminalCards.DetectorMul + (up ? TerminalCards.DetectorBonusUp : 0); break;
                case E_DischargeTube: o.attackAdd += chargePaid ? sum * TerminalCards.DischargeMul : sum; break;
                case E_Deathwish: o.attackAdd += sum * (up ? TerminalCards.DeathwishMulUp : TerminalCards.DeathwishMul); break;
                case E_Oscillator:
                    // 連続は 1 ターンに 1 つだけ進める (oscCounted / oscCountedUp)
                    if (up)
                    {
                        if ((o.oscC & 2) == 0) { if (st.oscLastU == raw) st.oscStreakU++; else st.oscStreakU = 0; st.oscLastU = raw; o.oscC |= 2; }
                        o.attackAdd += sum + TerminalCards.OscPerStreakUp * st.oscStreakU;
                    }
                    else
                    {
                        if ((o.oscC & 1) == 0) { if (st.oscLast == raw) st.oscStreak++; else st.oscStreak = 0; st.oscLast = raw; o.oscC |= 1; }
                        o.attackAdd += sum + TerminalCards.OscPerStreak * st.oscStreak;
                    }
                    break;
                case E_Fuse: o.blockAdd += up ? TerminalCards.FuseBlockUp : TerminalCards.FuseBlock; break;
                case E_Ground: o.takenMul = FX.Mul(o.takenMul, 1f - TerminalCards.GroundCutPct / 100f); if (up) o.blockAdd += sum; break;
                case E_Insulator: o.shield += sum + (up ? TerminalCards.InsulatorBonusUp : TerminalCards.InsulatorBonus); break;
                case E_Parry:
                {
                    o.blockAdd += sum + p1; o.parryBlock += sum + p1;
                    int mp = up ? TerminalCards.ParryMulPctUp : TerminalCards.ParryMulPct;
                    if (mp > o.parryMulPct) o.parryMulPct = mp;
                    int ea = env.eAtk > 0 ? env.eAtk : 0;
                    int est = (o.parryBlock < ea ? o.parryBlock : ea) * o.parryMulPct / 100 - o.parryStore;
                    st.storedNext += est; o.parryStore += est; break;
                }
                case E_Breaker: o.blockAdd += sum; if (chargePaid) o.enemyAtkMul = FX.Mul(o.enemyAtkMul, 1f - TerminalCards.BreakerCutPct / 100f); break;
                case E_Rectifier: o.blockAdd += sum; o.chargeAdd += sum * TerminalCards.RectifierMul + (up ? TerminalCards.RectifierBonusUp : TerminalCards.RectifierBonus); break;
                case E_Battery: o.blockAdd += sum; o.chargeAdd += sum + (up ? TerminalCards.BatteryBonusUp : TerminalCards.BatteryBonus); st.extraNext += 1; break;
                case E_Heal: o.heal += sum * TerminalCards.HealMul; if (up) o.shield += TerminalCards.HealShieldUp; break;   // HealMulNow = HealMul (測定の口なし・CPU の見張り)
                case E_Capacitor: o.blockAdd += sum; st.stored += sum * (up ? TerminalCards.CapacitorMulUp : TerminalCards.CapacitorMul); break;
                case E_Arrester: o.blockAdd += sum + p1; if (GaugeOf(T, ref st, g, sum, 0x7FFFFFFF) > 0) o.takenMul = FX.Mul(o.takenMul, 0.5f); break;
                case E_Transformer: o.blockAdd += sum; o.attackAdd += sum * 4 + p2; break;
                case E_Switchboard: o.blockAdd += sum + p2; st.extraNext += up ? TerminalCards.SwitchboardDrawUp : TerminalCards.SwitchboardDraw; break;
                case E_Amplifier:
                {
                    o.attackAdd += sum;
                    float add = FX.Mul(TerminalCards.AmplifierPerPip, (float)sum);
                    st.battleOutPct = FX.Add(st.battleOutPct, add);
                    o.outPct = FX.Add(o.outPct, add);
                    break;
                }
                case E_VacuumTube: o.forceCrit = 1; o.critAdd = FX.Add(o.critAdd, up ? TerminalCards.VacuumCritMultUp : TerminalCards.VacuumCritMult); break;
                case E_Resonator: o.attackAdd += sum; o.damageMul = FX.Mul(o.damageMul, TerminalCards.ResonatorMul); break;
                case E_Foundry:
                {
                    o.blockAdd += sum;
                    st.foundry += TerminalCards.FoundryPipGain; break;
                }
                case E_Coolant: o.blockAdd += sum; o.retreat += GaugeOf(T, ref st, g, sum, 0x7FFFFFFF); break;
                case E_Clock: o.escClock += sum; break;   // [rest-c] 時計の賽の〈時計〉(TerminalCards.cs:1524)
                case E_Preheater: o.blockAdd += sum + p2; st.ignNext = 1; break;
                case E_Mains: o.attackAdd += sum + TerminalCards.MainsPerUse * st.mains; st.mains++; break;
                case E_TwinShot: o.attackAdd += sum * (up ? TerminalCards.TwinShotMulUp : TerminalCards.TwinShotMul); break;
                case E_Whet:
                    o.attackAdd += sum + env.whet; o.killWhet += up ? TerminalCards.WhetGainUp : TerminalCards.WhetGain;
                    if (env.eMax > 0 && env.eHp * 2 <= env.eMax) o.attackAdd += up ? TerminalCards.WhetLowHpAttackUp : TerminalCards.WhetLowHpAttack;
                    break;
                case E_Doubler: break;
                case E_Retainer: o.blockAdd += sum + p2; o.recall = 1; break;   // 手札の持ち越しの規則: 捨て札から 1 枚戻す
                case E_StopSignal: o.stunNext = 1; if (up) o.blockAdd += sum; break;
                case E_Fork: o.attackAdd += sum; o.blockAdd += sum + p1; break;
                case E_Sight: o.attackAdd += sum; o.critAdd = FX.Add(o.critAdd, FX.Mul(up ? TerminalCards.SightPerCritUp : TerminalCards.SightPerCrit, (float)env.crits)); break;
                case E_VitalRead: o.forceCrit = 1; o.critAdd = FX.Add(o.critAdd, FX.Mul(up ? TerminalCards.VitalPerCritUp : TerminalCards.VitalPerCrit, (float)env.crits)); break;
                case E_Barb: { int b = env.eBleed / TerminalCards.BarbDiv, mn = up ? TerminalCards.BarbMinUp : TerminalCards.BarbMin, mx = up ? TerminalCards.BarbMaxUp : TerminalCards.BarbMax; if (b < mn) b = mn; if (b > mx) b = mx; o.attackAdd += sum; o.bleedOnHit += b; break; }
                case E_BloodTap: { int stacks = env.eBleed / TerminalCards.BloodTapPer, hm = up ? TerminalCards.BloodTapHealMaxUp : TerminalCards.BloodTapHealMax, h = stacks * TerminalCards.BloodTapHealPer; o.outPct = FX.Add(o.outPct, FX.Mul(TerminalCards.BloodTapPct, (float)stacks)); o.heal += h < hm ? h : hm; break; }
                case E_Mister: o.blockAdd += sum; o.poison += sum + (env.ePoison > 0 ? TerminalCards.MisterPoisoned : TerminalCards.MisterBase) + (up ? TerminalCards.MisterBonusUp : 0); break;
                case E_PoisonScale: o.attackAdd += sum + (up ? TerminalCards.PoisonScaleAttackUp : TerminalCards.PoisonScaleAttack) * (env.ePoison / TerminalCards.PoisonScalePer); break;
                case E_Stoker: o.heat += sum + (env.heatHot != 0 ? TerminalCards.StokerHot : TerminalCards.StokerBase) + (up ? TerminalCards.StokerBonusUp : 0); break;   // 第 3 波: 臨界 (AddWiredHeat が足す)
                case E_AfterHeat: o.attackAdd += sum + (up ? TerminalCards.AfterHeatPerBurstUp : TerminalCards.AfterHeatPerBurst) * env.bursts; break;   // 第 3 波: 爆発の回数 (Kw.BurstTotalKey)
                case E_Leak: o.blockAdd += sum; o.chargeAdd += sum + (env.charge >= ChargeCore.OverchargeAt ? TerminalCards.LeakOver : TerminalCards.LeakBase) + (up ? TerminalCards.LeakBonusUp : 0); break;
                case E_BigDischarge:
                {
                    int k = env.spendsTurn + o.nPays - 1; if (k < 0) k = 0;   // env.chargeSpendsTurn (配線より前の支払い) + このターンの支払い − 1
                    o.attackAdd += (int)FX.Mul((float)paidAll, FX.Add(1f, FX.Mul(TerminalCards.BigDischargePerSpend, (float)k))) + (up ? sum : 0); break;   // Math.Floor (正)
                }
                case E_Patch: o.blockAdd += sum; o.shield += (env.jgLast != 0 ? TerminalCards.PatchJust : TerminalCards.PatchBase) + (up ? TerminalCards.PatchBonusUp : 0); break;
                case E_ShieldPush:
                {
                    int left = env.shield - o.shieldSpend; if (left < 0) left = 0;
                    int push = (int)FX.Mul((float)left, up ? TerminalCards.ShieldPushPctUp : TerminalCards.ShieldPushPct);
                    int cost = (int)FX.Mul((float)left, TerminalCards.ShieldPushCostPct); if (cost > left) cost = left;
                    o.attackAdd += sum + push; o.shieldSpend += cost; break;
                }
                case E_Detonator: o.attackAdd += sum * (up ? TerminalCards.DetonatorMulUp : TerminalCards.DetonatorMul); break;
                case E_Piercer: o.attackAdd += sum * (up ? TerminalCards.PiercerMulUp : TerminalCards.PiercerMul); o.ignoreDef = 1; break;
                case E_ReliefValve: o.takenMul = FX.Mul(o.takenMul, 1f - TerminalCards.ReliefCutPct / 100f); if (up) o.shield += TerminalCards.ReliefShieldUp; break;
                case E_FirstAid: { int h = sum * TerminalCards.FirstAidMul + (up ? TerminalCards.FirstAidBonusUp : 0); o.heal += h; if (up) o.overheal += h; break; }
                case E_FullCharge: o.chargeFill = 1; o.capAdd += up ? TerminalCards.FullChargeCapUp * 2 : TerminalCards.FullChargeCapUp; break;
                case E_CoolShot: o.retreat++; o.blockAdd += up ? sum * 2 : sum; break;
                case E_Copier: o.copyTarget = emp; o.blockAdd += sum + p2; break;
                case E_BurnOut: o.attackAdd += sum * (up ? TerminalCards.BurnOutMulUp : TerminalCards.BurnOutMul); o.burnTarget = emp; break;
                case E_BurnSlash: o.attackAdd += sum * (up ? TerminalCards.BurnSlashMulUp : TerminalCards.BurnSlashMul) + st.disposedTotal * (up ? TerminalCards.BurnSlashPerUp : TerminalCards.BurnSlashPer); break;
                case E_Reload: o.blockAdd += sum + p2; break;
                case E_OneCut: o.attackAdd += sum * (up ? TerminalCards.OneCutMulUp : TerminalCards.OneCutMul); o.ignoreDef = 1; break;
                case E_Bell: st.bells++; o.blockAdd += sum + p2; break;
                case E_Mikiri: o.blockAdd += (sum + TerminalCards.MikiriBonus) * (env.heavy != 0 ? 2 : 1); break;   // 大技のターンは ×2 (TerminalCards.cs:1572)
                case E_Crush: o.attackAdd += sum * TerminalCards.CrushMul + p2; break;   // 混乱の満ちたターンの追加は通常の敵に無い
                case E_ReloadStand: o.blockAdd += up ? sum : (sum + 1) / 2; break;
                case E_CommandArrow: o.attackAdd += sum; break;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)] static void Support6d(ArrayView<int> T, ref St s, ref TS st, ref Pk board, int nd, bool doubler, ref TEnv env, ref TO o)
        {
            AxRole.LoadSup(ref s, out var sup);
            if (Fx.Owns(ref s, AxWeapon.Muga) && o.atkCards >= 2) sup.weaponAtk = 0;
            if (sup.turn <= 0) sup.turn = st.tturn > 0 ? st.tturn : 1;
            int simHp = env.eHp > 0 ? env.eHp : int.MaxValue;
            var wiredFx = default(SupportCore.StepEffects);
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
                AxRole.QueueCardPure(ref sup, ck, up, sum, ref simHp, ref wiredFx);
            }
            int unalloc = 0;
            for (int i = 0; i < nd; i++) if (SD(ref o, i) < 0) unalloc++;
            int forecastHits = (o.attackDice > 0 && o.attackAdd > 0) ? o.nHit : 0;
            AxRole.FinishSupport6d(ref sup, totalAct, atkAct, nonAtkAct, blkAct, s.rrTurn > 0, unalloc, env.heavy != 0, forecastHits,
                ref simHp, ref wiredFx, out o.supBlk, out o.supDraw, out o.supSmoke, out o.supAmmo1, out o.supShots, out o.supDmg,
                out o.supPostBlk, out o.supPostSmoke);
            if (o.supBlk > 0) o.blockAdd += o.supBlk;
            if (o.supDraw > 0) st.extraNext += o.supDraw;
        }

        /// <summary>[Snap] 溜まりの辞書 (入った順に 欄 + 1 と値)。 本物の側は AxTerm.GaugeHashOf で同じ式。</summary>
        public static int GaugeHash(ref TS st)
        {
            int h = 0;
            for (int q = 0; q < st.gN; q++) { int k = (int)((st.gOrd >> (4 * q)) & 15) - 1; h = h * 131 + k + 1; h = h * 131 + GetG(ref st, k); }
            return h;
        }
        public static int OscHash(int last, int streak, int lastU, int streakU) => ((last * 31 + streak) * 31 + lastU) * 31 + streakU;
        public static int OscHash(ref TS st) => OscHash(st.oscLast, st.oscStreak, st.oscLastU, st.oscStreakU);

        static int GaugeOf(ArrayView<int> T, ref TS st, int g, int add, int max) => Gauge(ref st, CF(T, g, CF_Gauge), add, CF(T, g, CF_Need), max);
    }
}
