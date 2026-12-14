// 段取り 4 第 2 波: 臨界の軸 26 品 (ref_root の HeatEffects.cs 15 クラス + HeatCore の旗 16 個・重なり 5 品〈点火スパナ〉〈荒砥〉〈溢れ取りの鋳型〉〈早沸かし釜〉〈八日目の灰燼〉)。
// 行の対応 (ref_root/Assets/Scripts):
//   式 = CombatSystem/HeatCore.cs (Gain・TryBurst・Damage・VsDefense・ApplyToTerminals = Resolve の 5g・GainWired・Forecast) /
//   足し込みと爆発 = ItemSystem/PassiveSkills/Keywords.cs:49-177 (EnableHeat・HeatState・StoreHeat・AddHeat・AddWiredHeat・BurstPendingHeat) /
//   爆発のダメージ = CombatManager.Turn.cs:252 (LandBurst → HpLossDiag.Lose = Fx.Final) / 有効にする = CombatManager.cs:742 (臨界の品を 1 つ以上持つ戦闘・OnBattleStart の前) /
//   配線の臨界 = CombatManager.Terminals.cs:251 (ApplyTerminalOutcome の毒の後・FinalBlockSum の前) / 〈無害灯〉= Turn.cs:1469 (役〈守り〉の後・〈狂暴化〉の上書きの前) /
//   〈八日目の灰燼〉の踏みとどまり = OnPreReceiveDamage (PassiveSkillManager.ProcessDamage) / 防御 = Turn.cs:648 (予告の時の ctx.playerDefense) /
//   BOT = AutoTest/AutoRunner.Terminals.cs:177 (〈無害灯〉の takenMul = 0)・:362-376 (HeatCore.Forecast・二度目の打金・烈刃)・:696-699 (ItemSight の臨界の写し)
// 出来事の再入 (PORTING §9 の「再入が深い軸」): 本物の爆発は足し込みの中 (効果の Execute の中を含む) で HP を減らし、 その場で OnRinkaiBurst を配る (1 回の足し込みで最大 5 回・〈帳簿外の爆薬〉)。
//   OnRinkaiBurst を聞くのはこの軸の 5 品だけで (起動時に見張る)、 どれも出来事を起こさず臨界の欄を読み書きしない (防御・与ダメ %・ブロック・手札・〈鋳型〉の % だけ)。
//   そこで爆発の出来事は Fx.Fire の積み上げを使わず、 ここの RaiseBurst が所持の順に直に配る (再帰しない・積み上げの 4 段を使わない)。 本物の連鎖の深さは
//   「外の FireTrigger (OnBattleStart / OnTurnEnd) か本体 → OnRinkaiBurst」の 1 段で、 RefHarness の ChainMaxDepth の見張り (3 段まで) にも掛かる。
//   OnSuperBurst は聞く品が無い (起動時に見張る) ので配らない。
// 効果の中の並べ替え: この軸の効果は Fx.Raise を使わない (爆発の出来事は上のとおりその場で配る = 本物と同じ位置)。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public partial struct St
    {
        public int hf;                                      // HeatItems の旗 (持ち物から・TerminalBattleState.heatItems)
        public int hMeter, hThr, hKiln, hTotal, hStack, hFlat;   // rinkaiMeter・rinkaiThreshold・KilnCutKey・BurstTotalKey・burstStackBonus・burstFlatBonus [persistent]
        public int hCoalN, hCoalT, hBTurnN, hBTurnT, hDoubleT;   // CoalKey / TurnBurstsKey (TurnN の数とターン)・DoubleTurnKey
        public int hBurstT, hExcess, hDmgNow;               // BurstTurnKey・BurstExcessKey・BurstDamageNowKey
        public int hArs, hWhet, hSpanT, hMold, hAshHeld, hAshUsed, hLampHeld, hLampT, hLampN;   // 品のキー (〈工廠の材料箱〉〈荒砥〉〈点火スパナ〉〈溢れ取りの鋳型〉〈八日目の灰燼〉〈無害灯〉)
    }

    /// <summary>HeatCore.State の写し (本体は St から Load・BOT は写しで Forecast)。 bool は int。</summary>
    public struct HS
    {
        public int items, meter, thr, kiln, coal, bTurn, bTotal, stack, flat, eDef, wAtk, doubled, down, boon, baseAdd, penAdd;   // down = 第 3 波 (BossDown.ActiveNow・〈柱折りの発破筒〉)
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxHeat.Tables.cs。</summary>
    public static partial class AxHeat
    {
        // 品の番号 (帯 Band.Heat = 96..127)。 96〜111 = HeatItems の旗の順 (HeatCore.cs)・112〜 = 効果クラスだけの品
        public const int Stone = 96, Breastplate = 97, Poker = 98, Spanner = 99, Whetstone = 100, Oven = 101, Primer = 102, Coal = 103,
            Mold = 104, Ledger = 105, Kettle = 106, Spark = 107, Ashen = 108, Flint = 109, Kiln = 110, Pillar = 111,
            Arsenal = 112, Tinder = 113, Hearth = 114, Boots = 115, Wall = 116, Second = 117, Tenkou = 118, Hope = 119, Fierce = 120, Lamp = 121;
        const int FStone = (int)HeatItems.Stone, FBreast = (int)HeatItems.Breastplate, FPoker = (int)HeatItems.Poker, FSpanner = (int)HeatItems.Spanner,
            FWhet = (int)HeatItems.Whetstone, FOven = (int)HeatItems.Oven, FPrimer = (int)HeatItems.Primer, FCoal = (int)HeatItems.Coal, FMold = (int)HeatItems.Mold,
            FLedger = (int)HeatItems.Ledger, FKettle = (int)HeatItems.Kettle, FSpark = (int)HeatItems.Spark, FAshen = (int)HeatItems.Ashen, FFlint = (int)HeatItems.Flint,
            FKiln = (int)HeatItems.Kiln;
        const int TBurst = (int)PST.OnRinkaiBurst;

        // ── HeatCore の式 (純粋な関数・本体と BOT が同じ物を呼ぶ) ──

        public static int StartThreshold(int f) { int t = HeatCore.Threshold - ((f & FKettle) != 0 ? HeatCore.KettleCut : 0); return t > HeatCore.ThresholdFloor ? t : HeatCore.ThresholdFloor; }

        /// <summary>HeatCore.BaseDamage: 武器攻撃力連動の基礎爆発ダメージ。</summary>
        public static int BaseDamage(ref HS h) => HeatCore.BurstBase + (h.wAtk > 0 ? h.wAtk : 0) * HeatCore.BurstWeaponAtkMul;

        /// <summary>HeatCore.Gain。 戻り値 = 足した量。</summary>
        public static int Gain(ref HS h, int n)
        {
            if (n <= 0 || h.thr <= 0) return 0;
            if ((h.items & FCoal) != 0 && h.coal < HeatCore.CoalMax) { n += HeatCore.CoalAdd; h.coal++; }
            if ((h.items & FLedger) != 0) n = (n * (100 + HeatCore.LedgerGainBonusPct) + 99) / 100;
            if (h.doubled != 0) n *= 2;
            h.meter += n;
            return n;
        }

        /// <summary>HeatCore.VsDefense (挑戦カード〈予熱〉の防御無視 +N% 対応)。</summary>
        public static int VsDefense(int dmg, int def, int f, int penAdd = 0)
        {
            if ((f & FSpark) != 0) return dmg;
            int pen = HeatCore.DefensePenPct + penAdd;
            if (pen > 100) pen = 100;
            return SimKernel.DefApply(dmg, def - def * pen / 100);
        }

        static long MulPct(long d, int pct) => d * pct / 100;

        /// <summary>HeatCore.Damage (TryBurst が回数を進めた後)。</summary>
        static int Damage(ref HS h, int excess, int meterAt, int super)
        {
            long d = BaseDamage(ref h) + h.baseAdd + h.stack + h.flat + ((h.items & FMold) != 0 ? HeatCore.MoldPerExcess * excess : 0);
            if (super != 0) d = MulPct(d, (h.items & FKiln) != 0 ? HeatCore.KilnSuperMulPct : HeatCore.SuperMulPct);
            if ((h.items & FSpark) != 0) { int p = HeatCore.SparkPctPerBurst * h.bTotal; d = MulPct(d, 100 + (p < HeatCore.SparkMaxPct ? p : HeatCore.SparkMaxPct)); }
            if ((h.items & FLedger) != 0 && h.bTurn > 1) d = MulPct(d, 100 + HeatCore.LedgerChainPct * (h.bTurn - 1));
            if ((h.items & FFlint) != 0) d = MulPct(d, 100 + HeatCore.FlintPctPerBurst * (h.bTurn - 1));
            if ((h.items & FAshen) != 0 && super != 0) d = MulPct(d, HeatCore.AshenMulPct);
            if ((h.items & (int)HeatItems.Pillar) != 0)
            {
                if (h.down != 0) d = MulPct(d, HeatCore.PillarDownMulPct);
                else if (super != 0) d = MulPct(d, HeatCore.PillarSuperMulPct);
            }
            return d < int.MaxValue ? (int)d : int.MaxValue;
        }

        /// <summary>HeatCore.TryBurst。 届いていない・〈帳簿外の爆薬〉の 1 ターン 5 回なら false。</summary>
        public static bool TryBurst(ref HS h, out int thrAt, out int meterAt, out int excess, out int landed, out int super)
        {
            thrAt = 0; meterAt = 0; excess = 0; landed = 0; super = 0;
            if (h.thr <= 0 || h.meter < h.thr) return false;
            bool chain = (h.items & FLedger) != 0;
            if (chain && h.bTurn >= HeatCore.LedgerMax) return false;
            thrAt = h.thr; meterAt = h.meter;
            super = (long)h.meter * 100 >= (long)h.thr * HeatCore.SuperAtPct ? 1 : 0;
            excess = chain ? 0 : h.meter - h.thr;
            h.meter = chain ? h.meter - h.thr : 0;
            if ((h.items & FOven) != 0 && h.meter < HeatCore.OvenRestart) h.meter = HeatCore.OvenRestart;
            bool gateHeat = GameLoop.GateBoons.RelicKind(h.boon) == GameLoop.GateBoons.KindHeat;
            int gateTier = gateHeat ? GameLoop.GateBoons.RelicTier(h.boon) : 0;
            h.bTurn++; h.bTotal++;
            int dmg = Damage(ref h, excess, meterAt, super);
            if (gateHeat) dmg = (int)((long)dmg * (100 + GameLoop.GateBoons.HeatBurstPct(gateTier)) / 100);
            landed = VsDefense(dmg, h.eDef, h.items, h.penAdd);
            if ((h.items & FPrimer) != 0) h.stack += HeatCore.PrimerAdd;
            if (super != 0 && (h.items & FKiln) != 0 && h.kiln < HeatCore.KilnMax)
            {
                int c = HeatCore.KilnMax - h.kiln < HeatCore.KilnStep ? HeatCore.KilnMax - h.kiln : HeatCore.KilnStep;
                h.kiln += c; h.thr = h.thr - c > HeatCore.ThresholdFloor ? h.thr - c : HeatCore.ThresholdFloor;
            }
            if (!chain && h.meter >= h.thr) h.meter = h.thr - 1;
            return true;
        }

        /// <summary>P1-15 (HeatCore.ApplyGateHeatRefund): 爆発連鎖ループ終了後に〈門〉②炉温リファンドを 1 回だけ加算（閾値以上なら threshold-1 にクランプ）。</summary>
        public static void ApplyGateHeatRefund(ref HS h)
        {
            if (h.thr <= 0) return;
            if (GameLoop.GateBoons.RelicKind(h.boon) != GameLoop.GateBoons.KindHeat) return;
            int refund = GameLoop.GateBoons.HeatRefund(GameLoop.GateBoons.RelicTier(h.boon));
            if (refund <= 0) return;
            int before = h.meter;
            h.meter += refund;
            if (h.meter >= h.thr) h.meter = before > h.thr - 1 ? before : h.thr - 1;
        }

        /// <summary>5g (HeatCore.ApplyToTerminals) の〈燻りの革胸当て〉のブロック (o.blockAdd)。 blk = 発動した防御の端子 + 再起動した防御の端子。</summary>
        public static int Block5g(int f, int blk) => (f & FBreast) != 0 ? HeatCore.BreastBlock * blk : 0;

        /// <summary>5g の〈燧石の指輪〉(撃 = 攻撃の端子の発動 + 再起動の撃)。</summary>
        public static bool Double5g(int f, int hits) => (f & FFlint) != 0 && hits >= HeatCore.FlintAttackHits;

        /// <summary>5g の臨界の数 (heatGains.Count)。</summary>
        static int GainCount(int f, int nd, int attackDice, int blk, int nonAtk, int hits)
        {
            int n = 0;
            if ((f & FStone) != 0 && (nd >= 3 && attackDice >= nd || attackDice >= 2)) n++;
            if ((f & FBreast) != 0) n += blk;
            if ((f & FPoker) != 0 && nonAtk > 0) n++;
            if ((f & FSpanner) != 0) n += hits;
            if ((f & FWhet) != 0) n += hits;
            return n;
        }

        /// <summary>HeatCore.GainWired: 端子の臨界 (基本の札は 0) → 5g の臨界を 1 つずつ (過熱石 → 胸当て × 防御の端子 → 火掻き棒 → 撃ごとにスパナ・荒砥) → 攻撃に挿した出目の合計の半分。
        /// doubled は呼び手が立てる (heatDouble)。 戻り値 = 足した量。</summary>
        static int GainWired(ref HS h, int nd, int attackDice, int blk, int nonAtk, int hits, int pips, int oheat)
        {
            if (h.thr <= 0) return 0;
            int f = h.items, added = Gain(ref h, oheat);   // 端子の臨界 (o.heat・〈火種〉・第 3 波)
            if ((f & FStone) != 0)
            {
                if (nd >= 3 && attackDice >= nd) added += Gain(ref h, HeatCore.StoneAll);
                else if (attackDice >= 2) added += Gain(ref h, HeatCore.StoneTwo);
            }
            if ((f & FBreast) != 0) for (int i = 0; i < blk; i++) added += Gain(ref h, HeatCore.BreastHeat);
            if ((f & FPoker) != 0 && nonAtk > 0) added += Gain(ref h, HeatCore.PokerPerDie * nonAtk);
            for (int q = 0; q < hits; q++)
            {
                if ((f & FSpanner) != 0) added += Gain(ref h, HeatCore.SpannerPerHit);
                if ((f & FWhet) != 0) added += Gain(ref h, HeatCore.WhetPerHit);
            }
            added += Gain(ref h, pips / HeatCore.EndGainDiv);
            return added;
        }

        // ── 本体 (St) の口 ──

        /// <summary>Kw.HeatState。</summary>
        static HS Load(ref St s)
        {
            var h = new HS();
            h.items = s.hf; h.meter = s.hMeter; h.thr = s.hThr; h.kiln = s.hKiln;
            h.coal = Fx.TurnN(s.turn, s.hCoalN, s.hCoalT); h.bTurn = Fx.TurnN(s.turn, s.hBTurnN, s.hBTurnT);
            h.bTotal = s.hTotal; h.stack = s.hStack; h.flat = s.hFlat; h.eDef = s.enemyDef;
            h.wAtk = s.atkPow;
            h.doubled = s.turn > 0 && s.hDoubleT == s.turn ? 1 : 0;
            h.down = s.bActive;
            h.boon = s.cx.boon;
            if (Chal.Active(ref s.chal)) { h.baseAdd = Chal.BurstBaseAdd(s.chal.bufT); h.penAdd = Chal.BurstPenAddPct(s.chal.bufT); }
            return h;
        }

        /// <summary>Kw.StoreHeat (TurnN の欄は今のターンで書き直す = AddTurnN)。</summary>
        static void Store(ref St s, ref HS h)
        {
            s.hMeter = h.meter; s.hThr = h.thr; s.hStack = h.stack; s.hKiln = h.kiln; s.hTotal = h.bTotal;
            s.hCoalN = h.coal; s.hCoalT = s.turn; s.hBTurnN = h.bTurn; s.hBTurnT = s.turn;
        }

        static bool Overheated(ref St s) => s.turn > 0 && s.hBurstT == s.turn;
        /// <summary>FierceBlade.PctForBursts (Math.Min をカーネルに持ち込まない)。</summary>
        static int FiercePct(int b) { int p = FierceBlade.PctPerBurst * b; return p < FierceBlade.MaxPct ? p : FierceBlade.MaxPct; }

        /// <summary>戦闘の始め: 旗 (BeginTerminalDeck) → 臨界の品を 1 つ以上持てば Kw.EnableHeat (CombatManager.cs:742・OnBattleStart の前)。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], f = 0, n = 0;
            for (int c = Band.Heat; c < Band.Charge; c++) if (Fx.Owns(ref s, c)) { f |= T[ib + TI.I_Flag + c]; n++; }
            s.hf = f;
            if (n > 0) Enable(ref s);
        }

        /// <summary>Kw.EnableHeat (閾値・〈恒温の竈〉は閾値の半分から)。</summary>
        static void Enable(ref St s)
        {
            if (s.hThr > 0) return;
            s.hThr = StartThreshold(s.hf);
            if ((s.hf & FOven) != 0 && s.hMeter < s.hThr / 2) { s.hMeter = s.hThr / 2; Fx.Mark(ref s, Oven); }
        }

        /// <summary>CombatManager.LandBurst (HpLossDiag.Lose = 最終与ダメージ倍率・徒労とダウンは素通し・物差しは 1)。 解決中も外も St の敵の HP は 1 つ。</summary>
        static void Land(ref St s, int landed, ArrayView<int> T)
        {
            if (landed <= 0 || s.ehp <= 0) return;
            int d = Fx.Final(ref s, landed, T);
            s.ehp = s.ehp - d > 0 ? s.ehp - d : 0;
        }

        /// <summary>Kw.BurstPendingHeat: 届いた分だけ爆発 → 欄 → LandBurst → OnRinkaiBurst (所持の順に直に配る・ファイルの頭)。</summary>
        static void Bursts(ref St s, ref HS h, ArrayView<int> T)
        {
            int bursts = 0;
            for (int g = 0; g < 16; g++)   // 〈帳簿外の爆薬〉で 1 ターン 5 回・それ以外は 1 回で閾値 (12 以上) の下へ戻る
            {
                int stack0 = h.stack, thr0 = h.thr, kiln0 = h.kiln;
                if (DiagGpu.Lane0(ref s) && h.meter > s.dgHeatPeak) s.dgHeatPeak = h.meter;
                if (!TryBurst(ref h, out int thrAt, out int meterAt, out int excess, out int landed, out int super)) break;
                bursts++;
                Store(ref s, ref h);
                s.hExcess = excess; s.hBurstT = s.turn; s.hDmgNow = landed;
                // [診断] 爆発の式で効いた旗の品
                if (h.stack != stack0) Fx.Mark(ref s, Primer);
                if ((h.items & FMold) != 0 && excess > 0) Fx.Mark(ref s, Mold);
                if ((h.items & FLedger) != 0 && meterAt > thrAt) Fx.Mark(ref s, Ledger);   // 溢れを 0 にせず持ち越した (超過は鋳型に入らない)
                if ((h.items & FKettle) != 0 && meterAt < HeatCore.Threshold) Fx.Mark(ref s, Kettle);
                if ((h.items & FSpark) != 0) Fx.Mark(ref s, Spark);
                if ((h.items & FAshen) != 0 && super != 0) Fx.Mark(ref s, Ashen);
                if ((h.items & FFlint) != 0 && h.bTurn > 1) Fx.Mark(ref s, Flint);
                if (h.kiln != kiln0 || super != 0 && (h.items & FKiln) != 0) Fx.Mark(ref s, Kiln);
                if ((h.items & FOven) != 0 && h.meter == HeatCore.OvenRestart) Fx.Mark(ref s, Oven);
                int dgBefH = s.ehp;
                Land(ref s, landed, T);
                if (DiagGpu.Lane0(ref s))
                {
                    int dgActH = dgBefH - s.ehp;
                    if (super != 0) { s.dgHeatSuper += dgActH; s.dgHeatSuperBursts++; }
                    else { s.dgHeatNorm += dgActH; }
                    s.dgHeatBursts++;
                    if (s.dgHeatFirstTurn == 0) s.dgHeatFirstTurn = s.turn;
                }
                if (super != 0 && (h.items & (int)HeatItems.Pillar) != 0) { if (BossFx.Enabled(ref s) && s.bExtNext == 0 && s.bExtUsed < CombatSystem.BossDown.ExtendMaxPerFight && s.ehp > 0) Fx.Mark(ref s, Pillar); BossFx.ExtendNext(ref s); }   // 第 3 波: 超臨界で次のダウンを 1 ターン延ばす
                RaiseBurst(ref s, thrAt, T);
                h = Load(ref s);   // 出来事の品が臨界を動かしても続きは今の値から (この軸の品は動かさない)
            }
            if (bursts > 0)
            {
                ApplyGateHeatRefund(ref h);
                Store(ref s, ref h);
            }
        }

        /// <summary>RaiseKeyword(OnRinkaiBurst, 閾値): 聞く品 (本物の Triggers の表) を所持の順に。</summary>
        static void RaiseBurst(ref St s, int amount, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], saved = s.kwAmount;
            s.kwAmount = amount;
            for (int k = 0; k < s.nfx; k++)
            {
                int code = Fx.Slot(ref s, k);
                int w = TBurst < 32 ? T[ib + TI.I_TrigLo + code] : T[ib + TI.I_TrigHi + code];
                if (((w >> (TBurst & 31)) & 1) != 0) BurstExec(code, ref s);
            }
            s.kwAmount = saved;
        }

        /// <summary>Kw.AddHeat (効果の中からも本体からも・Gain → 爆発)。</summary>
        public static void AddHeat(ref St s, int n, ArrayView<int> T)
        {
            if (n <= 0 || s.hThr <= 0) return;
            var h = Load(ref s);
            int c0 = h.coal;
            Gain(ref h, n);
            if (h.coal != c0) Fx.Mark(ref s, Coal);
            Store(ref s, ref h);
            Bursts(ref s, ref h, T);
        }

        /// <summary>Kw.AddWiredHeat (ApplyTerminalOutcome の毒の後・Terminals.cs:251)。 blk = 発動・再起動した防御の端子・nonAtk = 防御・充電・補助に挿した出目・hits = 撃 (再起動を含む)・pips = 攻撃に挿した出目の合計。</summary>
        public static void Wired(ref St s, ArrayView<int> T, int nd, int attackDice, int blk, int nonAtk, int hits, int pips, int oheat)
        {
            int f = s.hf;
            bool dbl = Double5g(f, hits);
            if (dbl) s.hDoubleT = s.turn;
            if (oheat > 0 || f != 0 && GainCount(f, nd, attackDice, blk, nonAtk, hits) > 0) Enable(ref s);   // o.heat > 0 || o.heatGains.Count > 0 (o.heat = 端子〈火種〉・基本の札では 0)
            if (s.hThr <= 0) return;
            if (f != 0)
            {
                // [診断] 5g の旗の品 (臨界を足した)
                if ((f & FStone) != 0 && attackDice >= 2) Fx.Mark(ref s, Stone);
                if ((f & FBreast) != 0 && blk > 0) Fx.Mark(ref s, Breastplate);
                if ((f & FPoker) != 0 && nonAtk > 0) Fx.Mark(ref s, Poker);
                if ((f & FSpanner) != 0 && hits > 0) Fx.Mark(ref s, Spanner);
                if ((f & FWhet) != 0 && hits > 0) Fx.Mark(ref s, Whetstone);
                if (dbl) Fx.Mark(ref s, Flint);
            }
            var h = Load(ref s);
            int c0 = h.coal;
            int added = GainWired(ref h, nd, attackDice, blk, nonAtk, hits, pips, oheat);
            if (h.coal != c0) Fx.Mark(ref s, Coal);
            Store(ref s, ref h);
            if (added > 0) Bursts(ref s, ref h, T);
            int red = HeatCore.RedHeatAtk(s.hMeter, Overheated(ref s));
            if (red > 0) s.atkBonus += red;
        }

        static bool LampReady(ref St s) => s.hLampHeld > 0 && s.hMeter >= HarmlessLamp.MinHeat && s.hLampT != s.turn && s.hLampN < HarmlessLamp.MaxPerBattle;

        /// <summary>HarmlessLamp.Apply (Turn.cs:1469・敵の直接攻撃で失う HP)。</summary>
        public static void LampApply(ref St s, ref int loss, ArrayView<int> T)
        {
            if (loss <= 0 || !LampReady(ref s)) return;
            s.hLampT = s.turn; s.hLampN++;
            s.hMeter -= HarmlessLamp.Pay;
            var lh = Load(ref s);
            Land(ref s, VsDefense((BaseDamage(ref lh) + s.hStack + s.hFlat) * HarmlessLamp.BackPct / 100, s.enemyDef, s.hf, Chal.Active(ref s.chal) ? Chal.BurstPenAddPct(s.chal.bufT) : 0), T);
            loss = 0;
            Fx.Mark(ref s, Lamp);
        }

        /// <summary>UnyieldingHeat.TryPreventLethal (実 HP 減算で致死 HP &lt;= 0 に至った瞬間): 臨界 18 以上かつ未使用なら HP 1 で踏みとどまり、 臨界 × 4 の防御無視爆発。</summary>
        public static bool AshenSave(ref St s, ArrayView<int> T)
        {
            if (s.php > 0 || s.hAshHeld <= 0 || s.hMeter < UnyieldingHeat.Need || s.hAshUsed != 0) return false;
            s.hAshUsed = 1;
            int used = s.hMeter;
            s.php = 1;
            s.ctxHpOn = 0;
            s.hMeter = 0;
            Land(ref s, used * UnyieldingHeat.Mul, T);
            Fx.Mark(ref s, Ashen);
            return true;
        }

        /// <summary>OnRinkaiBurst の効果 (RaiseBurst が配る)。</summary>
        static void BurstExec(int code, ref St s)
        {
            switch (code)
            {
                case Arsenal:                                                                              // 工廠の材料箱: 防御 +2 (最大 +10)
                {
                    int add = ArsenalCrate.Max - s.hArs < ArsenalCrate.Per ? ArsenalCrate.Max - s.hArs : ArsenalCrate.Per;
                    if (add <= 0) return;
                    s.hArs += add; s.defAdd += add; Fx.Mark(ref s, Arsenal);
                    return;
                }
                case Whetstone:                                                                            // 荒砥: 与ダメ +4% (最大 +40%)
                {
                    int add = RoughWhetstone.MaxPct - s.hWhet < RoughWhetstone.PctPerBurst ? RoughWhetstone.MaxPct - s.hWhet : RoughWhetstone.PctPerBurst;
                    if (add > 0) { s.hWhet += add; Fx.Mark(ref s, Whetstone); }
                    return;
                }
                case Spanner:                                                                              // 点火スパナ: 次のターンの手札 +1 (Rw.DrawNext = 山札の extraDrawNext・第 3 波)
                    if (Fx.OncePerTurn(s.turn, ref s.hSpanT)) s.ts.extraNext += 1;
                    return;
                case Wall:                                                                                 // 余熱の炉壁: 爆発のダメージの 12% (最大 20) のブロック
                {
                    int b = s.hDmgNow * HeatWall.Pct / 100; if (b > HeatWall.MaxBlock) b = HeatWall.MaxBlock;
                    s.itemBlock += b;
                    if (b > 0) Fx.Mark(ref s, Wall);
                    return;
                }
                case Mold:                                                                                 // 溢れ取りの鋳型: 溢れた臨界 × 4% を次の 1 撃へ
                    s.hMold += OverflowMold.PctPerExcess * s.hExcess;
                    if (s.hExcess > 0) Fx.Mark(ref s, Mold);
                    return;
            }
        }

        /// <summary>効果クラスの Execute (HeatEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す (OnRinkaiBurst は RaiseBurst・OnBattleEnd は配らない)。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Arsenal:                                                                              // OnBattleStart: 臨界 +10 / OnTurnStart: 防御は毎ターン組み直されるので積み直す
                    if (trig == Fx.TBattleStart) { if (s.hThr > 0) Fx.Mark(ref s, Arsenal); AddHeat(ref s, ArsenalCrate.StartHeat, T); return; }
                    s.defAdd += s.hArs;
                    return;
                case Wall:                                                                                 // 余熱の炉壁 (OnBattleStart: 臨界 +10)
                    if (s.hThr > 0) Fx.Mark(ref s, Wall);
                    AddHeat(ref s, HeatWall.StartHeat, T);
                    return;
                case Tinder:                                                                               // 乾き火口箱 (OnBattleStart: Fire は数えないのでここで数える)
                    if (s.hThr > 0) Fx.Mark(ref s, Tinder);
                    AddHeat(ref s, DryTinderbox.Heat, T);
                    return;
                case Hearth:                                                                               // 炉番の外套 (OnTurnEnd)
                {
                    int e = s.kPreDef;
                    if (e > 0) AddHeat(ref s, e / 2 < HearthCloak.Max ? e / 2 : HearthCloak.Max, T);
                    return;
                }
                case Boots:                                                                                // 火打ち底の旅靴 (OnBattleStart・歩数は Loadout.Steps)
                {
                    int n = PatchedBoots.BaseHeat + s.steps * PatchedBoots.PerStep; if (n > PatchedBoots.Max) n = PatchedBoots.Max;
                    if (n > 0 && s.hThr > 0) Fx.Mark(ref s, Boots);
                    AddHeat(ref s, n, T);
                    return;
                }
                case Whetstone:                                                                            // 荒砥 (OnPostRoll): AddOutgoingPct(cur / 100f)
                {
                    int cur = s.hWhet;
                    if (cur <= 0) return;
                    if (s.outPool <= 0f) s.outPool = 1f;
                    s.outPool = FX.Add(s.outPool, FX.Div((float)cur, 100f));
                    return;
                }
                case Second:                                                                               // 二度目の打金 (OnWired)
                {
                    int b = s.hBurstT;
                    if (b > 0 && (b == s.turn || b == s.turn - 1)) s.atkBonus += SecondStrike.Atk;
                    return;
                }
                case Mold:                                                                                 // 溢れ取りの鋳型 (OnPreDealDamage)
                {
                    int p = s.hMold;
                    if (!Fx.RealHit(ref s) || p <= 0) return;
                    s.hMold = 0;
                    s.hitFinal += p;
                    return;
                }
                case Kettle:                                                                               // 早沸かし釜 (OnTurnEnd)
                    if (s.kPreDef > 0) AddHeat(ref s, QuickKettle.Heat, T);
                    return;
                case Tenkou:                                                                               // 天工開物: OnBattleStart の基礎 + 8 × 強化の回数 (0・起動時に確かめた) / OnWired【過熱】なら貫通 +12
                    if (trig == Fx.TBattleStart) { s.hFlat += TenkouKaibutsu.PerUpgrade * s.tenkouUp; return; }   // [F-cmb2] run.heavenlyCraftUpgrades (1 戦闘の突き合わせは 0)
                    if (trig == Fx.TWired && Overheated(ref s)) s.pen += TenkouKaibutsu.Pen;
                    return;
                case Hope:                                                                                 // 燐晶 (OnTurnEnd)。 OnBattleEnd の最大 HP は戦闘の外 (RefHarness が戦闘ごとに戻す)
                    if (Overheated(ref s)) Fx.Heal(ref s, HopeShard.Heal);
                    return;
                case Ashen:                                                                                // 八日目の灰燼 (OnBattleStart): 持っている印 (実 HP 致死時に AshenSave で発動)
                    s.hAshHeld = 1;
                    return;
                case Fierce:                                                                               // 烈刃 (OnPreDealDamage)
                    if (Fx.RealHit(ref s) && Overheated(ref s)) s.hitFinal += FiercePct(s.hTotal);
                    return;
                case Flint:                                                                                // 燧石の指輪 (OnPreDealDamage・このターンの爆発 × +20%)
                {
                    if (!Fx.RealHit(ref s)) return;
                    int bt = Fx.TurnN(s.turn, s.hBTurnN, s.hBTurnT);
                    if (bt > 0) s.hitFinal += bt * HeatCore.FlintFinalPctPerBurst;
                    return;
                }
                case Lamp:                                                                                 // 無害灯 (OnBattleStart): 持っている印
                    s.hLampHeld = 1;
                    return;
            }
        }

        /// <summary>[診断] Fx.Sig へ足すこの軸の欄。</summary>
        public static int Sig(ref St s, int h)
        {
            h = h * 31 + s.hMeter; h = h * 31 + s.hThr; h = h * 31 + s.hTotal; h = h * 31 + s.hStack; h = h * 31 + s.hArs; h = h * 31 + s.hWhet;
            h = h * 31 + s.hMold; h = h * 31 + s.defAdd;
            return h;
        }

        // ── BOT の見積もり (DeckSums・Terminals.cs) ──

        /// <summary>〈無害灯〉(Terminals.cs:177・ItemSight の HarmlessLamp.Ready = 判断の時の臨界)。</summary>
        public static bool SightLamp(ref St s) => LampReady(ref s);

        /// <summary>臨界の BOT の規則 (Terminals.cs:362-376): HeatCore.Forecast の爆発のダメージを extraDmg へ・溜まりの増減を flat へ・〈二度目の打金〉〈烈刃〉を sightFlat へ。
        /// per = DeckPerTurnDamage (dFull)・dw = DeckDamageWorth・share = DeckGaugeShare。</summary>
        public static void Sight(ref St s, int nd, int attackDice, int blk, int nonAtk, int hits, int pips, int oheat, float per, float dw, float share,
                                 ref float flat, ref float sightFlat, ref int extraDmg)
        {
            int f = s.hf;
            int nGain = f != 0 ? GainCount(f, nd, attackDice, blk, nonAtk, hits) : 0;
            if (s.hThr <= 0 && nGain <= 0 && oheat <= 0) return;   // DeckSums: sg.heat.threshold > 0 || o.heat > 0 || o.heatGains.Count > 0
            var h = Load(ref s);
            int bursts = 0, landed = 0;
            if (h.thr <= 0 && (nGain > 0 || oheat > 0)) h.thr = StartThreshold(h.items);
            int meterAfter = 0;
            if (h.thr > 0)
            {
                if (Double5g(f, hits)) h.doubled = 1;
                if (GainWired(ref h, nd, attackDice, blk, nonAtk, hits, pips, oheat) > 0)
                {
                    for (int g = 0; g < 16; g++)
                    {
                        if (!TryBurst(ref h, out _, out _, out _, out int l, out _)) break;
                        bursts++; landed += l;
                    }
                    if (bursts > 0) ApplyGateHeatRefund(ref h);
                }
                meterAfter = h.meter;
            }
            extraDmg += landed;
            int th = s.hThr > 0 ? s.hThr : StartThreshold(f); if (th < 1) th = 1;
            flat = FX.Add(flat, FX.Mul(FX.Mul(FX.Mul((float)(meterAfter - s.hMeter), FX.Div((float)HeatCore.BurstBase, (float)th)), share), dw));
            bool hot = Overheated(ref s) || bursts > 0;
            bool last = s.turn > 1 && s.hBurstT == s.turn - 1;
            if (hits > 0)
            {
                int red = HeatCore.RedHeatAtk(meterAfter, hot);
                if (red > 0) sightFlat = FX.Add(sightFlat, (float)(red * hits));
                if (Fx.Owns(ref s, Second) && (hot || last)) sightFlat = FX.Add(sightFlat, (float)(SecondStrike.Atk * hits));
                if (Fx.Owns(ref s, Fierce) && hot) sightFlat = FX.Add(sightFlat, FX.Mul(FX.Div((float)FiercePct(s.hTotal + bursts), 100f), per));
            }
        }
    }
}
