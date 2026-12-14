// 第 3 波・ボス: 混乱ゲージとダウン・大技とチャージ・ボスのパッシブ (層 2〜6 の 5 体) を、 本物の発火点に写す (GPU)。 CPU の側は BossTables.cs。
// 行の対応 (ref_root/Assets/Scripts):
//   規則 = CombatSystem/BossDown.cs (BossDownState・Instant の規則)・CombatManager.Down.cs (BeginBossDownTurn・AddBossGauge・ApplyInstantBreak・ApplyConfusionBossHooks・BlazeBurstAt)
//   周期 = CombatSystem/Escalation.cs:160-243 (HeavyCycleOffset・HeavyHpRatio・TurnsToHeavy・HeavyFactor)・HeavyCycle.cs・EmberOmenTiming.cs
//   パッシブ = ItemSystem/PassiveSkills/Effects/EnemyPassiveSkillEffects.cs:687-1240・「ダウン中は発動しない」= CombatSystem/BossDownPassives.cs
// 規則 (GameHooks の既定): DownCancel = Instant・混乱ゲージ (目盛りは無い = ひびの枝は通らない)・HeavyChargeNoAttack = true。
//   混乱が満ちた時のダウンは必ず「大ダウン」(PushBig は延長の印つき → 来たターンの種類はいつも Big)。 よろめき・無効はその場で済む (待ちに積まない)。
//   なので待ちのダウンは数 (bPend) だけでよい (弱い・まとめて割った数の並びは要らない・ExtraNotchesNow は 0 のまま)。
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。
using ILGPU;

namespace GpuSim
{
    public partial struct St
    {
        // 混乱ゲージ (BossDownState・戦闘を通して持つ)
        public int bGauge, bGaugeMax, bGaugeN;      // 今の混乱 / 満タン / 満ちた回数 (満タンの表 E_GaugeTab の添字)
        public int bPend, bResetNext;               // まだ来ていない大ダウンの数 / 次の大ダウンのターンの頭で周期を頭に戻す (resetCycleNext)
        public int bDown, bInterrupt;               // このターンはダウン (downNow) / 割った瞬間にこのターンの行動をキャンセルした (interruptNow)
        public int bActive, bStagger, bTakenMul, bBonusNow, bExtra;      // BossDown.ActiveNow・StaggerNow・TakenMulNow・TakenBonusPctNow・ExtraNotchesNow (次のターンの頭で書き直す = それまでの口が読む)
        public int bLate, bCarry;                   // 敵が行動した後 (足された混乱は預かる) / 預かった混乱
        public int bBonusPct, bShieldOn, bChargeOn, bExtNext, bExtUsed, bBuffsTaken, bBonusKeep;   // bBonusKeep = BossDownState.bonusNowPct (ダウンが続く間)   // 次のダウンを強める分 (BuffNext / ExtendNext・TakeBuffs)
        public int bOff, bHalf;                     // Escalation.HeavyCycleOffset / HeavyHpRatio ≤ 0.5 (ターンの頭で決める)
        public int bEb;                             // この戦闘の敵の表の先頭 (品の効果から AddBossGauge を呼ぶため)
        public int bStrong;                         // Rw.StrongFoe (本物の側はボス戦で点の種類をボスにする・RefHarness)
        // ボスのパッシブの欄 (accumulatedValues のキー)
        public int bMiasma, bMirror, bBlaze, bScorch, bScorchAp, bFuryAp, bAshUntil;
        public int bBlazeOn;                        // blaze_active (〈烈炎〉の OnTurnStart が立てる・予告 blazePenalizesBlock)
        // BOT の配線の判断の盤面の値 (SuperWire.Choose が周の外で書き、 候補の輪の中で読む・判断の間だけ)
        public int wAgOn, wDNext, wDToHeavy, wDHeavyAtk, wDKind, wDHeavyNext, wDHold, wFuture, wBlazePer, wBurstPer, wPeriodNow, wTeleToHeavy, wFl;
        public float wAg1, wAg2, wAg3, wAg4, wAg5, wAg6, wAg7, wAg8, wAg9, wAg10, wAg11, wAg12;
        public int bFired;                          // [診断] 状態を動かしたボスの仕掛け (BossFx の F_* のビット)
        public int bHcNow;
        public int ehpTE;                           // 第 4 波: OnTurnEnd の間の CombatManager の敵の HP + 1 (0 = OnTurnEnd の外)
        public int bFullT, bCrushT;                 // _gaugeFullTurn (混乱が満ちたターン)・_crushTurn (端子〈崩し斬り〉が効いたターン) [まとめ 3]                          // InstantBreak で大技を止めた (AddGauge が OnHeavyCanceled を配って 0 に戻す・まとめ 3)
    }

    public static class BossFx
    {
        // E_BossFlags のビット (BossTables.Names と同じ並び)
        public const int GoblinCall = 1, Miasma = 2, Mirror = 4, Judgment = 8, EmberOmen = 16, AshRegrowth = 32, EmberFury = 64, Scorched = 128, Blaze = 256;
        // [診断] bFired のビット: パッシブ (上と同じ) + 仕掛け
        public const int FGaugeFull = 1 << 16, FBigDown = 1 << 17, FStagger = 1 << 18, FResisted = 1 << 19, FDownTurn = 1 << 20, FCharge = 1 << 21, FHeavy = 1 << 22,
            FCarry = 1 << 23, FBuff = 1 << 24, FExtend = 1 << 25, FReset = 1 << 26, FBurst = 1 << 27, FItemGauge = 1 << 28, FAshStop = 1 << 29;
        public const int KBig = 0, KStagger = 1, KResisted = 2;   // CombatSystem.DownKind の値

        static int E(ArrayView<int> T, int eb, int f) => T[eb + f];
        public static int Flags(ArrayView<int> T, int eb) => T[eb + TI.E_BossFlags];
        public static bool Enabled(ref St s) => s.bGaugeMax > 0;

        // ── 周期 (Escalation / HeavyCycle / EmberOmenTiming) ──

        /// <summary>Escalation.HeavyPeriodNow: 大技の周期 (灰燼の王の〈業火〉は HP で 4 / 3・大技なしは 0)。</summary>
        public static int PeriodNow(ref St s, ArrayView<int> T, int eb)
        {
            int p = E(T, eb, TI.E_HeavyPeriod);
            return p <= 0 ? 0 : E(T, eb, TI.E_HeavyEmber) != 0 ? (s.bHalf != 0 ? 3 : 4) : p;
        }

        /// <summary>EmberOmenTiming.TurnsToOmen (起点 = HeavyCycleOffset・周期は HeavyHpRatio)。</summary>
        public static int ToOmen(ref St s, int turn) => ToOmenP(turn, s.bHalf != 0 ? 3 : 4, s.bOff);
        /// <summary>BossPlaybook.IsOmenTurn (EmberOmenTiming.IsOmen(turn, 判断の時の敵の HP の割合)・〈業火の予兆〉を持つ敵だけ・BOT の守りの重み)。</summary>
        public static bool IsOmenAt(ref St s, ArrayView<int> T, int eb, int turn) => (Flags(T, eb) & EmberOmen) != 0 && turn >= 1 && ToOmenP(turn, 2 * s.ehp <= s.emax ? 3 : 4, s.bOff) == 0;

        static int ToOmenP(int turn, int p, int off)
        {
            if (turn - off < 1) return off + p - turn;          // NextOmen: ダウンで起点を置いたターン
            int rel = off <= 0 ? (turn - 1) % p : (turn - off) % p;
            if (turn >= 1 && rel == 0) return 0;
            return p - rel;
        }

        /// <summary>Escalation.TurnsToHeavy (0 = このターンが大技 / −1 = 大技なし・起点のターン)。</summary>
        public static int ToHeavy(ref St s, ArrayView<int> T, int eb, int turn)
        {
            int p = E(T, eb, TI.E_HeavyPeriod);
            if (p <= 0) return -1;
            if (E(T, eb, TI.E_HeavyEmber) != 0) return ToOmen(ref s, turn);
            int c = turn - s.bOff;
            if (c <= 0) return -1;
            int r = c % p;
            return r == 0 ? 0 : p - r;
        }

        public static bool IsHeavy(ref St s, ArrayView<int> T, int eb, int turn) => E(T, eb, TI.E_HeavyPeriod) > 0 && ToHeavy(ref s, T, eb, turn) == 0;
        /// <summary>Escalation.IsChargeTurn = IsChargeNoAttack (口 HeavyChargeNoAttack は既定 true・起動時に確かめた)。</summary>
        public static bool IsCharge(ref St s, ArrayView<int> T, int eb, int turn) => PeriodNow(ref s, T, eb) >= 2 && ToHeavy(ref s, T, eb, turn) == 1;

        /// <summary>Escalation.HeavyFactor のビット (大技 = heavyMul・チャージ = 0・小技 = heavyLightMul・大技なし = 1)。 挑戦カードの大技の倍率 +N は 0 (起動時に確かめた)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static uint HeavyBits(ref St s, ArrayView<int> T, int eb, int turn)
        {
            if (E(T, eb, TI.E_HeavyPeriod) <= 0) return (uint)T[TI.OneBits];
            if (VescaFx.TenyoNoAttack(ref s, T, eb, turn)) return 0u;   // 第 4 波: 天与の盾・指輪 (TenyoHeavy.NoAttackAt・Escalation.cs:238)
            int pn = PeriodNow(ref s, T, eb), toH = ToHeavy(ref s, T, eb, turn);
            if (pn <= 0) return (uint)T[TI.OneBits];
            if (toH == 0)
            {
                uint hb = (uint)E(T, eb, TI.E_HeavyMulBits);       // heavyMul > 0 でなければ 1 (表で入れた)
                if (Chal.Active(ref s.chal)) { float ha = Chal.HeavyAdd(s.chal.debT); if (ha > 0f) hb = Interop.FloatAsInt(FX.Add(Interop.IntAsFloat(hb), ha)); }
                return hb;
            }
            if (pn >= 2 && toH == 1) return 0u;
            return (uint)E(T, eb, TI.E_HeavyLightBits);
        }

        /// <summary>CombatManager.InstantBreakKindAt (BossDown.ClassifyInstant)。 構えの周期はボスに無い (起動時に確かめた)・予兆は〈業火の予兆〉を持つ時だけ (= 業火の周期と同じ数え方)。</summary>
        public static int KindAt(ref St s, ArrayView<int> T, int eb, int turn)
        {
            int h = ToHeavy(ref s, T, eb, turn);
            int o = (Flags(T, eb) & EmberOmen) != 0 ? ToOmen(ref s, turn) : -1;
            if (h < 0 && o < 0) return KBig;
            if (h == 0 || o == 0) return KBig;
            if (h == 1 || o == 1) return KResisted;
            return KStagger;
        }

        /// <summary>CombatManager.EnemyHeavyOrChargeNow (〈英雄の意志〉がターン開始時に読む・起点と HP の割合は前のターンの頭の値のまま)。</summary>
        public static bool HeavyOrChargeNow(ref St s, ArrayView<int> T, int eb, int turn)
        {
            if (VescaFx.CmHp(ref s) <= 0 || (Enabled(ref s) && s.bPend > 0)) return false;   // PendingDownLandsAt (待ちは全部大ダウン = 来る)
            return IsHeavy(ref s, T, eb, turn) || (PeriodNow(ref s, T, eb) >= 2 && ToHeavy(ref s, T, eb, turn) == 1);
        }

        /// <summary>CombatManager.PendingDownLandsAt (ターン頭の毒の〈骨溶かしの黒油〉× 2・BeginBossDownTurn より前に読む)。</summary>
        public static bool PendingLands(ref St s) => VescaFx.CmHp(ref s) > 0 && Enabled(ref s) && s.bPend > 0;

        // ── 受けるダメージ (BossDown.ApplyTakenNow) ──

        /// <summary>BossDown.MulNow (float の式は本物の順)。</summary>
        public static float MulNow(ref St s, ArrayView<int> T)
            => FX.Add(FX.Add(Chal.Active(ref s.chal) ? Chal.BossDownTakenMul(s.chal.debT) : Interop.IntAsFloat((uint)T[TI.DownMulBits]), FX.Mul(CombatSystem.BossDown.MultiNotchStep, (float)s.bExtra)), FX.Mul((float)s.bBonusNow, 0.01f));

        /// <summary>BossDown.ApplyTakenNow: このターンがダウン (または〈骨溶かしの黒油〉のよろめき) なら ×倍率 (切り捨て)。</summary>
        public static int Taken(ref St s, int dmg, ArrayView<int> T)
            => s.bTakenMul == 0 || dmg <= 0 ? dmg : TakenMul(ref s, dmg, T);

        // HP の口 (約 20 か所) から呼ぶので、 掛け算の本体はインラインにしない (PORTING §8-1 の 4・O1)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int TakenMul(ref St s, int dmg, ArrayView<int> T) => (int)FX.Mul((float)dmg, MulNow(ref s, T));

        // ── 混乱ゲージ ──

        /// <summary>戦闘の始め (ResetBossDown・newCombat): ゲージを入れ直す。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T, int eb)
        {
            int gMax = E(T, eb, TI.E_GaugeMax);
            s.bGaugeMax = Chal.Active(ref s.chal) ? Chal.ScaleGaugeMax(gMax, s.chal.debT) : gMax;
            s.bGauge = 0; s.bGaugeN = 0;
            s.bStrong = s.eBoss; s.bEb = eb;
        }

        /// <summary>CombatManager.BeginBossDownTurn (psm.BeginTurn・LethalParry の後・DrawTerminalHand の前)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void BeginTurn(ref St s, ArrayView<int> T, int eb)
        {
            bool was = s.bActive != 0;
            s.bLate = 0;
            // BeginBossDownTurnCore
            s.bHalf = 2 * VescaFx.CmHp(ref s) <= (s.emax > 1 ? s.emax : 1) ? 1 : 0;    // HeavyHpRatio = enemyHP / max(1, 最大 HP) ≤ 0.5 (HP < 2^24 なので float の割り算と同じ)
            s.bActive = 0; s.bStagger = 0; s.bTakenMul = 0; s.bBonusNow = 0; s.bExtra = 0;               // ActiveNow・StaggerNow・TakenMulNow・TakenBonusPctNow・ExtraNotchesNow を戻す
            s.bInterrupt = 0;
            if (!Enabled(ref s)) { s.bDown = 0; }
            else
            {
                s.bDown = s.bPend > 0 ? 1 : 0;                           // BossDownState.BeginTurn (待ちは延長の印つき = 種類はいつも Big)
                if (s.bDown != 0) s.bPend--;
                // TakeBuffs (よろめきでないダウンの最初のターン)
                if (s.bDown == 0) { s.bBonusKeep = 0; s.bBuffsTaken = 0; }
                else if (s.bBuffsTaken == 0)
                {
                    s.bBuffsTaken = 1;
                    int sh = s.bShieldOn, ch = s.bChargeOn;
                    s.bBonusKeep = s.bBonusPct; s.bBonusPct = 0; s.bShieldOn = 0; s.bChargeOn = 0;
                    bool ext = false;
                    if (s.bExtNext != 0) { s.bExtNext = 0; s.bExtUsed++; s.bPend++; ext = true; }
                    if (s.bBonusKeep > 0 || sh > 0 || ch > 0 || ext) s.bFired |= FBuff;
                    if (ext) s.bFired |= FExtend;
                    if (sh > 0) AxShield.GainTop(ref s, sh, T);           // Rw.Shield (consShield の setter が OnShieldGain を配る)
                    if (ch > 0) AxCharge.AddCharge(ref s, ch, T);         // ctx.AddCharge
                }
                if (s.bDown != 0)
                {
                    if (s.bResetNext != 0) { s.bResetNext = 0; s.bOff = s.turn; s.bFired |= FReset; }   // Instant: 山場を止めた大ダウンのターンの頭で周期を頭へ
                    s.bActive = 1; s.bTakenMul = 1; s.bBonusNow = s.bBonusKeep;            // TakenMulNow = ダウン (よろめきではない)・TakenBonusPctNow = bonusNowPct・ExtraNotchesNow = countNow − 1 = 0
                    s.bFired |= FDownTurn;
                }
            }
            // 預かった混乱 (前のターンに敵が動いた後で足された分) を最初に入れる。 大ダウンのターンは溜まらないので預かったまま
            if (s.bCarry > 0 && s.bDown == 0) { int c = s.bCarry; s.bCarry = 0; s.bFired |= FCarry; AddGauge(ref s, T, eb, c, false); }
            // 「ダウン中は発動しない」パッシブの後始末: 毒沼の主はダウンに入った時に毒 −2 (MiasmaCorrosion.OnDownStart)
            if (s.bActive != 0 && !was && (Flags(T, eb) & Miasma) != 0 && s.bMiasma > 0) { s.bMiasma = s.bMiasma - 2 > 0 ? s.bMiasma - 2 : 0; s.bFired |= Miasma; }
            // 第 4 波: ヴェスカは前のターンの遺物の「このターン」の分を消す (RelicScholar.ClearForDownTurn・Down.cs:102・ダウン中は〈遺物学者〉が鳴らない)
            if (s.bActive != 0) { s.vAbs = 0; s.vRefl = 0f; s.vDrawn = 0; }
        }

        /// <summary>CombatManager.AddBossGauge。 inEffect = 品の効果の中 (OnBossDown は効果の最後に Raise・Fx の 2 つ目の積み上げ)。</summary>
        public static void AddGauge(ref St s, ArrayView<int> T, int eb, int n, bool inEffect)
        {
            if (!Enabled(ref s) || n <= 0) return;
            if (!AddGaugeCore(ref s, T, eb, n)) return;
            // OnBossGaugeFull: ApplyInstantBreak (大技を止めたら RaiseBossEvent(OnHeavyCanceled)) → RaiseBossEvent(OnBossDown, 1, crack: false)。
            //   配る口は呼び手の側 (AddGaugeCore は FireCore を呼ばない = 効果の中から呼んでも関数の呼び出しが輪にならない)
            bool hc = s.bHcNow != 0; s.bHcNow = 0;
            if (inEffect) { if (hc) Fx.Raise2(ref s, Fx.THeavyCanceled, 1); Fx.Raise2(ref s, Fx.TBossDown, 1); }
            else { if (hc) Fx.Fire(ref s, Fx.THeavyCanceled, 1, true, T); Fx.Fire(ref s, Fx.TBossDown, 1, true, T); }
        }

        /// <summary>AddBossGauge の本体 (満ちたら InstantBreak まで)。 戻り値 = 満ちた (OnBossDown を配る)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool AddGaugeCore(ref St s, ArrayView<int> T, int eb, int n)
        {
            if (VescaFx.CmHp(ref s) <= 0) return false;   // CombatManager の enemyHP (第 4 波: 〈裂け目〉の後の敵の OnTurnStart の間は前の値)
            if (s.bLate != 0) { s.bCarry += n; return false; }          // 敵が行動した後の分は次のターンの頭へ
            if (s.bDown != 0) return false;                             // 大ダウンのターンは溜まらない
            s.bGauge += n;
            if (s.bGauge < s.bGaugeMax) return false;
            s.bGauge = 0;
            s.bGaugeN++;
            if (Chal.Active(ref s.chal) && Chal.UkemiGaugePct(s.chal.debT) > 0f)
            {
                double grow = (double)Interop.IntAsFloat((uint)E(T, eb, TI.E_GaugeGrowBits));
                int next = Chal.RoundEvenD((double)s.bGaugeMax * (1.0 + grow));
                s.bGaugeMax = next > s.bGaugeMax + 1 ? next : s.bGaugeMax + 1;
            }
            else
            {
                int tab = E(T, eb, TI.E_GaugeTab);
                int k = s.bGaugeN < TI.GaugeTabLen ? s.bGaugeN : TI.GaugeTabLen - 1;
                if (s.bGaugeN >= TI.GaugeTabLen) s.fxOver = 2;             // 満タンの表を超えた (Gpu.Run が止める・BossTables.GaugeTabLen を広げる)
                s.bGaugeMax = T[tab + k];                                   // BossDown.GrownMax (CPU で double の式を表にした)
            }
            s.bFired |= FGaugeFull;
            s.bFullT = s.turn;   // OnBossGaugeFull の _gaugeFullTurn
            return InstantBreak(ref s, T, eb, s.turn);
        }

        /// <summary>品の効果の中の AddBossGauge (OnBossDown は効果の最後・Fx.Raise2)。</summary>
        public static void AddGaugeIn(ref St s, ArrayView<int> T, int n) { if (n > 0 && Enabled(ref s)) s.bFired |= FItemGauge; AddGauge(ref s, T, s.bEb, n, true); }

        /// <summary>CombatManager.ApplyInstantBreak (d = 1・混乱が満ちた瞬間)。 戻り値 = Resisted でなければ true (OnBossDown を配る)。</summary>
        static bool InstantBreak(ref St s, ArrayView<int> T, int eb, int turn)
        {
            if (s.bDown != 0) { s.bExtra += 1; return true; }                // 大ダウンのターン (ゲージは溜まらないので来ない)
            int kind = KindAt(ref s, T, eb, turn);
            if (kind == KResisted) { s.bFired |= FResisted; return false; }   // 溜め中は怯まない (OnBossDown も配らない)
            s.bInterrupt = 1;
            int h = ToHeavy(ref s, T, eb, turn), o = (Flags(T, eb) & EmberOmen) != 0 ? ToOmen(ref s, turn) : -1;
            if (kind == KBig)
            {
                s.bPend++;                                              // PushBig (延長の印 = 来たターンは Big)
                if (h == 0 || o == 0) s.bResetNext = 1;                 // BossDown.IsClimax
                s.bFired |= FBigDown;
                Hooks(ref s, T, eb, turn, true);
                if (h == 0 && E(T, eb, TI.E_HeavyPeriod) > 0) s.bHcNow = 1;   // canceled = Big && hadHeavy && h == 0 → OnHeavyCanceled (AddGauge が配る・まとめ 3)
            }
            else
            {
                s.bStagger = 1;
                if (s.pDownDouble != 0)
                {
                    s.bTakenMul = 1;
                    Fx.Mark(ref s, AxPoison.Oil);
                    if (s.pTickDoubled == 0 && s.pTickTurnDmg > 0)
                    {
                        s.pTickDoubled = 1;
                        Fx.DamageEnemyTag(ref s, s.pTickTurnDmg, T, 3);
                    }
                }
                s.bFired |= FStagger;
                Hooks(ref s, T, eb, turn, false);
            }
            return true;
        }

        /// <summary>CombatManager.ApplyConfusionBossHooks: 大ダウンで〈烈炎〉を 0 (大技を持つ時)・混乱で〈灰の再生〉を 2 ターン止める (〈解析演算〉はヴェスカ = 移していない)。</summary>
        static void Hooks(ref St s, ArrayView<int> T, int eb, int turn, bool big)
        {
            int f = Flags(T, eb);
            if (s.vDodge > 0f) { s.vDodge = 0f; s.vFired |= VescaFx.AC; }   // 第 4 波: 〈解析演算〉の回避率を 0 (大ダウン・よろめきとも・Down.cs:387)
            if (big && (f & Blaze) != 0 && E(T, eb, TI.E_HeavyPeriod) > 0 && s.bBlaze > 0) { s.bBlaze = 0; s.bFired |= Blaze; }
            if ((f & AshRegrowth) != 0)
            {
                int until = turn + ItemSystem.PassiveSkills.Effects.AshRegrowth.StaggerSuppressTurns;
                if (until > s.bAshUntil) s.bAshUntil = until;
            }
        }

        /// <summary>戦闘の終わり (FinishCombat → EndBossDown): ダウンの倍率と周期の起点を戻す。</summary>
        public static void EndBattle(ref St s) { s.bActive = 0; s.bStagger = 0; s.bTakenMul = 0; s.bBonusNow = 0; s.bExtra = 0; s.bDown = 0; s.bOff = 0; s.rwOff = 0; /* [rest-c] EndBossDown の Escalation.StageOffset = 0 (CombatManager.Down.cs:466) */ }

        /// <summary>CombatManager.MarkBossGaugeLate (敵の行動の直前)。</summary>
        public static void MarkLate(ref St s) { s.bLate = 1; }

        /// <summary>CombatManager.BuffNextBossDown (〈英雄の意志〉〈黒錫のライデン瓶〉)。</summary>
        public static void BuffNext(ref St s, int pct, int shield, int charge)
        {
            if (!Enabled(ref s) || VescaFx.CmHp(ref s) <= 0) return;   // 第 4 波: OnTurnEnd の中は CombatManager の HP (同期した値・〈黒錫のライデン瓶〉が自分の削りで倒しても強める)
            int b = s.bBonusPct + (pct > 0 ? pct : 0);
            s.bBonusPct = b < CombatSystem.BossDown.TakenBonusMaxPct ? b : CombatSystem.BossDown.TakenBonusMaxPct;
            s.bShieldOn += shield > 0 ? shield : 0; s.bChargeOn += charge > 0 ? charge : 0;
        }

        /// <summary>CombatManager.ExtendNextBossDown (〈柱折りの発破筒〉・1 戦闘 2 回まで)。</summary>
        public static void ExtendNext(ref St s)
        {
            if (!Enabled(ref s) || VescaFx.CmHp(ref s) <= 0 || s.bExtNext != 0 || s.bExtUsed >= CombatSystem.BossDown.ExtendMaxPerFight) return;
            s.bExtNext = 1;
        }

        /// <summary>このターン敵は行動しない (ダウン・割った瞬間のキャンセル・大技のチャージ)。 Turn.cs:1356-1371。</summary>
        public static bool NoAction(ref St s, ArrayView<int> T, int eb)
        {
            if (s.bDown != 0 || s.bInterrupt != 0) return true;
            return IsCharge(ref s, T, eb, s.turn) || VescaFx.TenyoNoAttack(ref s, T, eb, s.turn);   // 第 4 波: 天与の盾・指輪も攻撃しない (Turn.cs:1370)
        }

        // ── ボスのパッシブ (FireEnemyTrigger: 止まっている間は鳴らない・「ダウン中は発動しない」の 5 つは s.bActive の間は鳴らない) ──

        /// <summary>敵の OnTurnStart (EnemyFx.TurnStart の後・〈狂暴化〉の前。 登録順 = enemies.json の順: 〈業火の予兆〉→〈灰の再生〉→〈憤怒の残滓〉→〈焦土契約〉→〈烈炎〉 / 〈鏡映の応答〉)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void TurnStart(ref St s, ArrayView<int> T, int eb)
        {
            int f = Flags(T, eb);
            if (f == 0) return;
            bool down = s.bActive != 0;
            if ((f & Mirror) != 0 && !down && s.bMirror > 0)
            {
                int d = s.bMirror;
                EnemyFx.Unmitigable(ref s, d, false, T);                // 致死パリィの無敵はターンの頭で戻っている
                s.bMirror = 0; s.bFired |= Mirror;
            }
            // 〈業火の予兆〉: 既定の形 (大技〈業火〉) は攻撃 +N を積まない (EmberBonus.SetApplied(…, 0) = 自分の寄与は 0 のまま・何も動かない)
            if ((f & AshRegrowth) != 0 && !down && s.emax > 0 && !(s.turn <= s.bAshUntil))
            {
                bool half = 2 * s.ehp <= s.emax;                         // (float)HP / 最大 HP ≤ 0.5f
                int to = ToOmenP(s.turn, 4, s.bOff);                     // 今の HP の割合 (> 0.5) で数える (EmberOmenTiming.IsOmen(turn, r))
                if (!half && to != 0 && to != 1)                         // 予兆 (業火) とその 1 ターン前 (チャージ) は回復なし
                {
                    int before = s.ehp;
                    int ah = s.emax != E(T, eb, TI.E_MaxHp) ? (int)FX.Mul((float)s.emax, Interop.IntAsFloat((uint)E(T, eb, TI.E_AshRateBits))) : E(T, eb, TI.E_AshHeal);
                    if (ah < 1) ah = 1;
                    EnemyFx.HealEnemy(ref s, ah);
                    if (s.ehp > before) s.bFired |= AshRegrowth;
                }
            }
            else if ((f & AshRegrowth) != 0 && !down && s.turn <= s.bAshUntil) s.bFired |= FAshStop;
            if ((f & EmberFury) != 0 && s.emax > 0)
            {
                bool p2 = 2 * s.ehp <= s.emax;
                int want = p2 ? E(T, eb, TI.E_FuryAtk) : 0;
                if (want != s.bFuryAp) { s.eBonus += want - s.bFuryAp; s.bFuryAp = want; s.bFired |= EmberFury; }
            }
            if ((f & Blaze) != 0) s.bBlazeOn = 1;
            if ((f & Scorched) != 0)
            {
                int now = s.bScorch * ItemSystem.PassiveSkills.Effects.ScorchedPact.AttackPerStack;
                if (now != s.bScorchAp) { s.eBonus += now - s.bScorchAp; s.bScorchAp = now; s.bFired |= Scorched; }
            }
        }

        /// <summary>敵の OnPreRoll (〈号令〉: enemyDiceTotalTurnBonus +N)。</summary>
        public static int PreRoll(ref St s, ArrayView<int> T, int eb)
        {
            if ((Flags(T, eb) & GoblinCall) != 0) { s.bFired |= GoblinCall; return E(T, eb, TI.E_GoblinAdd); }
            return 0;
        }

        /// <summary>敵の OnPostReceiveDamage (主攻撃と固定ダメを入れた後・与ダメ + 固定 > 0 の時・Turn.cs:1241)。 〈鏡映の応答〉だけ。</summary>
        public static void PostReceive(ref St s, ArrayView<int> T, int eb, int dmg)
        {
            if ((Flags(T, eb) & Mirror) == 0 || s.bActive != 0 || dmg <= 0) return;
            int thr = s.emax != E(T, eb, TI.E_MaxHp) ? (s.emax * 4 / 100 > 12 ? s.emax * 4 / 100 : 12) : E(T, eb, TI.E_MirrorThr), cap = E(T, eb, TI.E_MirrorCap);
            if (dmg < thr && cap > 0) { int r = thr - dmg; s.bMirror = r < cap ? r : cap; }
        }

        /// <summary>収支トリガーの敵の側 (OnRollWin = プレイヤーの収支マイナス): 〈焦土契約〉のスタック +1 (最大 5)。</summary>
        public static void Balance(ref St s, ArrayView<int> T, int eb, int balance)
        {
            if (balance < 0 && (Flags(T, eb) & Scorched) != 0)
            {
                int v = s.bScorch + 1;
                s.bScorch = v < ItemSystem.PassiveSkills.Effects.ScorchedPact.StackCap ? v : ItemSystem.PassiveSkills.Effects.ScorchedPact.StackCap;
            }
        }

        /// <summary>敵の OnTurnEnd (EnemyFx.TurnEnd の前・登録順: 〈毒の侵蝕〉/〈審判の炎〉/〈烈炎〉)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void TurnEnd(ref St s, ArrayView<int> T, int eb, bool invincible)
        {
            int f = Flags(T, eb);
            if (f == 0) return;
            bool down = s.bActive != 0;
            if ((f & Miasma) != 0 && !down)
            {
                int cap = E(T, eb, TI.E_PoisonCap);
                int v = s.bMiasma + 1; s.bMiasma = v < cap ? v : cap;
                if (EnemyFx.Unmitigable(ref s, s.bMiasma, invincible, T) > 0) s.bFired |= Miasma;
            }
            if ((f & Judgment) != 0 && !down)
            {
                int t = s.turn > 1 ? s.turn : 1;
                int d = 1 + (t + 2) / 3 + s.aSin;                        // CeilToInt(max(1, ターン) / 3f) + 罪   // [rest-a] 罪は戦闘ごと (--battles)
                int cap = E(T, eb, TI.E_JudgeCap); if (d > cap) d = cap;
                if (EnemyFx.Unmitigable(ref s, d, invincible, T) > 0) s.bFired |= Judgment;
            }
            if ((f & Blaze) != 0)
            {
                int per = E(T, eb, TI.E_BlazeShield);
                int gain = per > 0 && s.shAbsAtk > 0 ? s.shAbsAtk / per : 0;   // HeavyCycle.BlazeGain (Shield の規則)
                if (gain > 0) { s.bBlaze += gain; s.bFired |= Blaze; }
            }
        }

        /// <summary>CombatManager.BlazeBurstAt: このターンが〈業火〉なら 烈炎 × BlazeBurstPerStack (〈烈炎〉と大技を持つ時だけ)。</summary>
        public static int BurstAt(ref St s, ArrayView<int> T, int eb, int turn, int stacks)
        {
            if ((Flags(T, eb) & Blaze) == 0 || E(T, eb, TI.E_HeavyPeriod) <= 0 || !IsHeavy(ref s, T, eb, turn)) return 0;
            int per = E(T, eb, TI.E_BlazePer);
            return stacks > 0 && per > 0 ? stacks * per : 0;
        }

        /// <summary>CombatManager.ApplyBlazeBurst (〈業火〉を撃ったターン・主攻撃と付随の固定の後): 烈炎の分を軽減無視で (シールドは肩代わり)・烈炎を 0 へ。 戻り値 = HP に入った量。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int ApplyBurst(ref St s, ArrayView<int> T, int eb)
        {
            if (s.php <= 0) return 0;
            int raw = BurstAt(ref s, T, eb, s.turn, s.bBlaze);
            if (raw <= 0) return 0;
            s.bBlaze = 0; s.bFired |= FBurst;
            int absorbed = 0;
            if (s.shield > 0)
            {
                // Kw.AbsorbShield(ctx, raw, isAttack: false): 吸収と割れの出来事 (EnemyFx.Unmitigable と同じ口)
                int before = s.shield; absorbed = before < raw ? before : raw;
                s.shield = before - absorbed;
                Fx.Fire(ref s, Fx.TShieldAbsorb, absorbed, true, T);
                if (s.shield <= 0) Fx.Fire(ref s, Fx.TShieldBreak, before, true, T);
            }
            int dmg = raw - absorbed;
            if (dmg > 0) s.php = s.php - dmg > 0 ? s.php - dmg : 0;
            return dmg > 0 ? dmg : 0;
        }

        /// <summary>致死パリィの見込みに足す〈業火〉の烈炎の分 (Turn.cs:1433-1435: ドライラン後のシールド残量で肩代わり分を引く)。</summary>
        public static int BurstEstimate(ref St s, ArrayView<int> T, int eb) => BurstEstimateWithShield(ref s, T, eb, s.shield);

        public static int BurstEstimateWithShield(ref St s, ArrayView<int> T, int eb, int shieldAfter)
        {
            int raw = BurstAt(ref s, T, eb, s.turn, s.bBlaze);
            if (raw > 0 && shieldAfter > 0) { int n = raw - shieldAfter; return n > 0 ? n : 0; }
            return raw;
        }
    }
}
