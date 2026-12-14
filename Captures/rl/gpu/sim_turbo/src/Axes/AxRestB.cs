// [rest-b] 担当 B: 5 層裏のボス〈シュヴァリエ・サン=ジョリオラ〉(SaintGeorgesPhases・EnemyPassiveSkillEffects.cs:1350-1552) と〈シュヴァリエのレイピア〉(GameLoop/Consumables.cs:46-79)。 CPU の側は AxRestB.Tables.cs。
// 行の対応 (ref_root_v2/Assets/Scripts):
//   OnBattleStart = CombatManager.cs:770・OnTurnStart = Turn.cs:486・OnPostRoll = Turn.cs:624・OnPreReceiveDamage = Damage.cs:183 (〈血の楔〉の戻し :186)・OnTurnEnd = Turn.cs:89
//   enemyArmorPen (persistent・一本で +4) = Turn.cs:648 (予告の防御)・AutoRunner.Combat.cs:1530 (BOT の ExpectedEnemyAttackAt)
//   レイピアの切り替え = AutoRunner.Combat.cs:2236-2250 (毎ターンの頭・ExecuteTurn の前)・解いた次のターン = Turn.cs:410 (ApplyRapierRelease・会心確定)
//   コントラタック中 = 攻撃の端子に挿せない (TerminalCards.cs:913・BOT の Resolve も同じ env)・ブロックとシールドで防いだ分 ×2 を返す (Damage.cs:400・HpLossDiag.Lose)
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。
using ILGPU;
using SGP = ItemSystem.PassiveSkills.Effects.SaintGeorgesPhases;

namespace GpuSim
{
    public partial struct St
    {
        public int sgOn, sgPhase, sgP2Left, sgPT, sgBT, sgStartHp, sgDownT, sgPen;   // SaintGeorgesPhases の sg_* (persistent)・sgPen = 一本で足した enemyArmorPen
        public int rpOwn, contre, rpRel;   // レイピアを持つ / player_contre / rapier_release_turn
        public ulong cons, cUse;           // 持っている消耗品の数 (4 bit × 15 種・run.ownedConsumables) / [診断] 使った数
        public int cPct, cPolish, cOath, cOathBroken, cDagger;   // consDmgMultPct (戦闘中ずっと)・polishArmed・oathArmed・oathBroken・daggerArmed (persistent)
        public int hpStart;   // _hpAtCombatStart (〈応急箱〉の「HP を失った後」・--hp1 で最大 HP と違う)
        public int cPain, cPainProc, cAtk;   // painkillerArmedThisTurn・painkillerProcced・consDiceRoll (〈痛覚遮断剤〉)
        public int vialSt, vialKept, cPouchN;   // link.bottomless.state (0/1/2)・残した品の種類 / [診断] 〈帯革の薬嚢〉が働いた回数
    }

    public static class RestB
    {
        /// <summary>T[TI.RestB] = (5 層裏の敵の番号 + 1) | (レイピアの品の番号 &lt;&lt; 8)。</summary>
        public const int TIdx = 127;

        public static void BattleStart(ref St s, int c, int enemy, ArrayView<int> T)
        {
            s.cons = ConsOf(c, R(T, R_Mode));
            if (s.termOn != 0 && Fx.Owns(ref s, AxGeneric.Pouch)) s.cons = 0;   // 端子の流れの〈帯革の薬嚢〉(DrawIntoHand の RebuildBoard) は移していない = その戦闘は消耗品を持たせない
            int v = T[TIdx], rc = v >> 8;
            s.sgOn = (v & 255) - 1 == enemy ? 1 : 0;
            s.rpOwn = rc > 0 && Fx.Owns(ref s, rc) ? 1 : 0;
            if (s.sgOn != 0) { s.sgPhase = 1; s.sgDownT = -10; }   // OnBattleStart (敵パッシブ停止は戦闘の頭では 0)
        }

        /// <summary>AutoToggleRapierVsSaintGeorges (ExecuteTurn の前・s.turn は前のターン = ctx.currentTurn)。</summary>
        public static void Toggle(ref St s, ArrayView<int> T)
        {
            if (s.rpOwn == 0 || s.sgOn == 0) return;
            if (s.sgPhase == 1 && s.contre == 0) { s.contre = 1; Fx.Mark(ref s, T[TIdx] >> 8); }
            else if (s.sgPhase == 2 && s.contre != 0) { s.contre = 0; s.rpRel = s.turn + 1; s.ts.extraNext += GameLoop.Consumables.RapierReleaseDraw; Fx.Mark(ref s, T[TIdx] >> 8); }
        }

        /// <summary>ApplyRapierRelease (剣聖を倒したランの会心倍率 +1.0 は突き合わせでは 0・見張り)。</summary>
        public static void Release(ref St s) { if (s.rpRel == s.turn && s.turn > 0) s.forceCrit = 1; }

        public static void TurnStart(ref St s) { if (s.sgOn != 0) s.sgStartHp = s.ehp; }

        public static int PreRoll(ref St s)
        {
            if (s.sgOn == 0) return 0;
            return s.sgBT * SGP.BossToucheAtkPer + s.sgPT * SGP.PlayerToucheTensionAtk + (s.sgPhase == 2 ? SGP.P2AtkBonus : -SGP.P1AtkCut);
        }

        /// <summary>敵の OnPreReceiveDamage と〈血の楔〉の戻し (Damage.cs:183-191)。</summary>
        public static int PreReceive(ref St s, int t)
        {
            if (s.sgOn == 0 || t <= 0 || s.bActive != 0) return t;
            int before = t, fd = t;
            if (s.sgPhase == 1) { fd = (int)((long)fd * (100 - SGP.P1MitigatePct) / 100); if (fd < 1) fd = 1; }
            else if (s.sgPhase == 2) fd = (int)((long)fd * (100 + SGP.P2VulnPct + s.sgPT * SGP.P2VulnPerPlayerT) / 100);
            t = fd > 0 ? fd : 0;
            if (s.bWedge != 0 && before > t) { int cut = before - t; int back = cut - EnemyFx.Wedge(ref s, cut); if (back > 0) t += back; }
            return t;
        }

        /// <summary>援護射撃の OnPreReceiveDamage (CombatManager.Turn.cs:339: 〈血の楔〉の戻しなし)。</summary>
        public static int PreReceiveRaw(ref St s, int t)
        {
            if (s.sgOn == 0 || t <= 0 || s.bActive != 0) return t;
            int fd = t;
            if (s.sgPhase == 1) { fd = (int)((long)fd * (100 - SGP.P1MitigatePct) / 100); if (fd < 1) fd = 1; }
            else if (s.sgPhase == 2) fd = (int)((long)fd * (100 + SGP.P2VulnPct + s.sgPT * SGP.P2VulnPerPlayerT) / 100);
            return fd > 0 ? fd : 0;
        }

        /// <summary>コントラタックの反射 (ApplyLossDamageModifiers・シールドの吸収の後)。</summary>
        public static void Reflect(ref St s, int blocked, int absorbed, ArrayView<int> T)
        {
            if (s.contre == 0) return;
            int r = 2 * ((blocked > 0 ? blocked : 0) + absorbed);
            if (r <= 0) return;
            r = Fx.Final(ref s, r, T);
            int befR = s.ehp;
            s.ehp = s.ehp - r > 0 ? s.ehp - r : 0;
            if (DiagGpu.Lane0(ref s)) s.dgOther += befR - s.ehp;
        }

        /// <summary>コントラタック中は攻撃の端子に挿した出目を外す (TerminalCards.cs:913)。</summary>
        public static void NoAttack(uint kinds, ref int a, ref int b, ref int c)
        {
            if (a >= 0 && ((kinds >> (4 * a)) & 15) == 0) a = -1;
            if (b >= 0 && ((kinds >> (4 * b)) & 15) == 0) b = -1;
            if (c >= 0 && ((kinds >> (4 * c)) & 15) == 0) c = -1;
        }

        /// <summary>敵の OnTurnEnd (SaintGeorgesPhases.Execute の OnTurnEnd)。 s.ehp = ctx.enemyCurrentHP (OnTurnEnd の間)。</summary>
        public static void TurnEnd(ref St s, ArrayView<int> T, int eb, bool invincible, int phpCtx, bool lethal)
        {
            if (s.sgOn == 0) return;
            if (!lethal) { TurnEndCore(ref s, T, eb, invincible); return; }
            s.php = phpCtx; TurnEndCore(ref s, T, eb, invincible); s.php = 0;   // 致死のターン: 〈燐晶〉ほかで戻した ctx の HP で読む (Turn.cs:85-89・蘇生はさせない)
        }

        static void TurnEndCore(ref St s, ArrayView<int> T, int eb, bool invincible)
        {
            if (s.ehp <= 0 || s.php <= 0) return;
            int phase = s.sgPhase, pT = s.sgPT, bT = s.sgBT;
            bool down = s.bActive != 0;
            int atkDice = s.kAtkDice, hpLoss = s.kHpLoss;
            bool shutout = s.kPreDef > 0 && hpLoss <= 0;
            bool jg = s.turn > 0 && s.shJgT == s.turn;
            int counterLoss = 0;
            if (phase == 1 && !down && atkDice > 0) counterLoss = EnemyFx.Unmitigable(ref s, atkDice * (SGP.P1CounterPerDie + bT * SGP.P1CounterPerBossT), invincible, T);
            if (s.php <= 0) return;
            bool got = false;
            int dealt = s.sgStartHp - s.ehp; if (dealt < 0) dealt = 0;
            int need = s.emax * SGP.ToucheBurstPct / 100; if (need < 1) need = 1;
            if (phase == 2 && dealt >= need) got = true;
            else
            {
                bool heavy = !down && BossFx.IsHeavy(ref s, T, eb, s.turn);
                if (heavy && (jg || (shutout && s.contre != 0))) got = true;
                else if (down && s.turn - s.sgDownT >= 2) { got = true; s.sgDownT = s.turn; }
            }
            if (got)
            {
                pT++; s.sgPT = pT;
                if (pT >= SGP.ToucheWinNeed) { s.ehp = 0; return; }   // 三本先取 (HpLossDiag.Add = 倍率なし)
            }
            if (!down && bT < SGP.BossToucheMax)
            {
                int hitNeed = s.pmax * SGP.BossToucheHitPct / 100; if (hitNeed < 1) hitNeed = 1;
                if (hpLoss >= hitNeed || (phase == 1 && atkDice >= 2 && counterLoss > 0)) { s.sgBT = bT + 1; s.sgPen += SGP.BossTouchePenPer; }
            }
            if (phase == 1) { if (down || shutout || jg || atkDice == 0) { s.sgPhase = 2; s.sgP2Left = SGP.P2Duration; } }
            else { int left = s.sgP2Left - 1; if (left <= 0) { s.sgPhase = 1; s.sgP2Left = 0; } else s.sgP2Left = left; }
        }

        // ── 戦闘の中の消耗品 (BOT = AutoRunner.Combat.cs:23-149 RunCombatWithItems・:202-229 PrepareSuperTurn・:2266-2290 UseBestHeal / UseFirst・
        //    効果 = GameLoop/Consumables.cs:103-136 (Use・TryKeep・OnConsumableUse)・:214-296 (Apply)・本体の口 = Damage.cs:113-131 (研磨剤・油)・:310-329 (聖紋)・Turn.cs:1377・1448 (仕込み刃)) ──
        // 種類 (4 bit の数 × 15・St.cons): 0〜3 回復薬 1〜4・4〜7 護符 1〜4・8〜11 油・膏薬 1〜4・12 瞬間研磨剤・13 不抜の聖紋・14 仕込み刃。
        // 〈痛覚遮断剤〉・戦術の消耗品・古い手紙ほかは持たせない (RestBTables の注)。
        public const int KHeal = 0, KTal = 4, KOil = 8, KPolish = 12, KOath = 13, KDagger = 14, KPain = 15, NK = 16;
        /// <summary>品の表の区間 (TI.I_RestB): 持たせ方・回復の割合 (float のビット)・護符の量・Tier・緊急回復の割合・油の %・EstimateMaxHit の段階の倍率 (ターン 0..300)・敵ごとの 2 欄。</summary>
        public const int R_Mode = 0, R_Heal = 1, R_Tal = 5, R_Tier = 9, R_Em = 24, R_Oil = 25, R_Mul = 29, R_Enemy = R_Mul + AxDie.RwGroups * 301, R_EnemyMax = 256 /* [F-cmb2] 64 → 256 (つなぎの表 = 全部の敵 + 追跡者) */, R_Hp1 = R_Enemy + 2 * R_EnemyMax, RSize = R_Hp1 + 1;   // R_Hp1 = --hp1 (戦闘の 1/4 を HP 1 で始める・〈痛覚遮断剤〉の発動を通す)
        static int R(ArrayView<int> T, int i) => T[T[TI.ItemBase] + TI.I_RestB + i];
        static float RF(ArrayView<int> T, int i) => Interop.IntAsFloat((uint)R(T, i));
        public static bool ConsOn(ArrayView<int> T) => R(T, R_Mode) != 0;
        public static int Count(ref St s, int k) => (int)((s.cons >> (4 * k)) & 15);

        /// <summary>Consumables.Use (所持から 1 つ・効果・〈二度点きの燐寸〉の TryKeep・OnConsumableUse)。 k&gt;=500000 は BestHeal 1本、 k&gt;=1000 は BestHeal 最大2本、 k&lt;=-1000 は護符最大2枚。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool Use(ref St s, int k, ArrayView<int> T)
        {
            if (k >= 500000)
            {
                if (s.php >= s.pmax) return false;
                return BestHealCore(ref s, s.php, k - 500000, T);
            }
            if (k >= 1000)
            {
                int lethal = k - 1000;
                if (s.php >= s.pmax) return false;
                bool usedAny = false;
                for (int hg = 0; hg < 6 && s.php <= lethal && s.php < s.pmax; hg++)
                {
                    int prev = s.php;
                    if (!BestHealCore(ref s, s.php, lethal, T)) break;
                    usedAny = true;
                    if (s.php <= prev) break;
                }
                return usedAny;
            }
            if (k <= -1000)
            {
                int sf = -k - 1000;
                int sh0 = s.shield;
                int u1 = BestTalPick(ref s, sf, T);
                if (u1 < 0 || !UseCore(ref s, KTal + u1, T)) return false;
                sf -= (s.shield - sh0);
                if (sf >= 10)
                {
                    int u2 = BestTalPick(ref s, sf, T);
                    if (u2 >= 0) UseCore(ref s, KTal + u2, T);
                }
                return true;
            }
            return UseCore(ref s, k, T);
        }

        /// <summary>戦闘 c の消耗品 (4 bit × 15 種)。 mode 1 = 0〜4 個・2 = 2〜8 個 (同じ種類を重ねてよい)。 CPU と GPU が同じ式。</summary>
        public static ulong ConsOf(int c, int mode)
        {
            if (mode == 0) return 0;
            if (mode >= 5) mode -= 4;   // [F-tac] --cons tac (5) = mix・tac+ (6) = mix+ (戦術の消耗品は Tac.TacOf)
            ulong h = SimKernel.Mix(0x434F4E5355UL, (ulong)(long)c), r = 0;
            if (mode == 4) { r = 1UL << (4 * KPain); for (int j = 0; j < (int)(h % 4UL); j++) { int k = KTal + (int)(SimKernel.Mix(h, (ulong)(j + 1)) % (ulong)(KPain - KTal)); if (((r >> (4 * k)) & 15) < 15) r += 1UL << (4 * k); } return r; }   // mode 4 (--cons pain) = 〈痛覚遮断剤〉+ 回復薬でない物 0〜3 個
            int n = mode == 1 ? (int)(h % 5UL) : mode == 2 ? 2 + (int)(h % 7UL) : 4 + (int)(h % 5UL);
            ulong nk = mode == 3 ? (ulong)KOil : (ulong)NK;   // mode 3 (--cons heal) = 回復薬と護符だけ 4〜8 個 (同じ品が重なる = 〈二度点きの燐寸〉の残した品をもう 1 回使う場面)
            for (int j = 0; j < n; j++) { int k = (int)(SimKernel.Mix(h, (ulong)(j + 1)) % nk); if (((r >> (4 * k)) & 15) < 15) r += 1UL << (4 * k); }
            return r;
        }

        static bool UseCore(ref St s, int k, ArrayView<int> T)
        {
            if (k < 0 || Count(ref s, k) == 0) return false;
            int bcap = Chal.Active(ref s.chal) ? Chal.BagBattleCap(s.chal.debT) : 0;
            if (bcap > 0 && Chal.ConsUsed(ref s.chal) >= bcap) return false;
            if (k < KTal)
            {
                if (s.php >= s.pmax) return false;   // HealPct: 満ちていれば使わない
                float pct = RF(T, R_Heal + k);
                if (Chal.Active(ref s.chal)) pct = FX.Mul(pct, Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinMeta));
                Fx.Heal(ref s, FX.Ceil(FX.Mul((float)s.pmax, pct)));
            }
            else if (k < KOil) AxShield.GainTop(ref s, R(T, R_Tal + k - KTal), T);   // AddShield (consShield の setter が OnShieldGain)
            else if (k < KPolish) s.cPct += R(T, R_Oil + k - KOil);
            else if (k == KPolish) s.cPolish = 1;
            else if (k == KOath) { s.cOath = 1; if (s.pmax > 0 && Fx.CtxHp(ref s) * 5 < s.pmax * 4) s.cOathBroken = 1; }
            else if (k == KDagger) s.cDagger = 1;
            else s.cPain = 1;   // 〈痛覚遮断剤〉(Consumables.cs:283-286・戦闘中だけ)
            if (bcap > 0) Chal.IncConsUsed(ref s.chal);
            bool keep = false;
            if (Fx.Owns(ref s, AxGeneric.Vial))
            {
                if (s.vialSt == 0) { s.vialSt = 1; s.vialKept = k; keep = true; Fx.Mark(ref s, AxGeneric.Vial); }
                else if (s.vialSt == 1 && k == s.vialKept) { s.vialSt = 2; Fx.Mark(ref s, AxGeneric.Vial); }
            }
            if (!keep) s.cons -= 1UL << (4 * k);
            if (((s.cUse >> (4 * k)) & 15) < 15) s.cUse += 1UL << (4 * k);
            int tier = R(T, R_Tier + k);
            Fx.Fire(ref s, (int)ItemSystem.PassiveSkills.PassiveSkillTrigger.OnConsumableUse, tier > 1 ? tier : 1, true, T);
            return true;
        }

        static int PickFirst(ref St s, int a, int b, int c, int d)
            => Count(ref s, a) > 0 ? a : b >= 0 && Count(ref s, b) > 0 ? b : c >= 0 && Count(ref s, c) > 0 ? c : d >= 0 && Count(ref s, d) > 0 ? d : -1;

        static bool UseFirst(ref St s, int a, int b, int c, int d, ArrayView<int> T)
        {
            int k = PickFirst(ref s, a, b, c, d);
            return k >= 0 && Use(ref s, k, T);
        }

        /// <summary>AutoRunner.UseBestHeal (小さい順に「飲めば致死量を超えて生き残れる」最初の物・無ければ最大)。 Use の中から呼ぶ。</summary>
        static bool BestHealCore(ref St s, int hp, int lethal, ArrayView<int> T)
        {
            int runMax = s.runPmax /* [F-cmb] run.playerMaxHP */, pick = -1;
            for (int k = 0; k < 4 && pick < 0; k++)
            {
                if (Count(ref s, KHeal + k) == 0) continue;
                int a = hp + FX.RoundEven(FX.Mul((float)runMax, RF(T, R_Heal + k)));
                if ((a < runMax ? a : runMax) > lethal) pick = k;
            }
            if (pick < 0) for (int k = 0; k < 4; k++) if (Count(ref s, KHeal + k) > 0) pick = k;
            return pick >= 0 && UseCore(ref s, KHeal + pick, T);
        }

        static int BestTalPick(ref St s, int sf, ArrayView<int> T)
        {
            int pick = -1, largest = -1;
            for (int k = 0; k < 4; k++)
            {
                if (Count(ref s, KTal + k) == 0) continue;
                largest = k;
                if (pick < 0 && R(T, R_Tal + k) >= sf) pick = k;
            }
            return pick >= 0 ? pick : largest;
        }

        /// <summary>RunCombatWithItems の戦闘の頭 (大事な戦闘の強化・Combat.cs:31-75)。 Super のカーネルだけ (戦闘の頭・32 本がそろう所)。</summary>
        public static void CombatStart(ref St s, int enemy, ArrayView<int> T)
        {
            if (R(T, R_Mode) == 0) return;
            int ev = R(T, R_Enemy + 2 * enemy + 1);
            bool important = (ev & 1) != 0 || (ev >> 1) * 2 >= (s.php > 1 ? s.php : 1);
            if (!important) return;
            int runMax = s.runPmax /* [F-cmb] run.playerMaxHP */;
            bool desperate = s.eBoss != 0 || (runMax > 0 && s.php * 3 <= runMax);
            if (desperate) UseFirst(ref s, KOil + 3, KOil + 2, KOil + 1, KOil, T); else UseFirst(ref s, KOil + 1, KOil, -1, -1, T);   // 護符は superConsumables (PrepareSuperTurn) が使う
            if (runMax > 0 && s.php * 10 >= runMax * 9) UseFirst(ref s, KOath, -1, -1, -1, T);
            UseFirst(ref s, KDagger, -1, -1, -1, T);
            UseFirst(ref s, KPolish, -1, -1, -1, T);
            if (desperate) UseFirst(ref s, KPain, -1, -1, -1, T);
        }

        /// <summary>RunCombatWithItems の毎ターンの頭 (緊急回復・Combat.cs:100-136)。 s.turn = cm.CurrentCombatTurn (前のターン)。</summary>
        public static void BeforeTurn(ref St s, int enemy, ArrayView<int> T)
        {
            if (R(T, R_Mode) == 0) return;
            int t = s.turn > 1 ? s.turn : 1; if (t > 300) t = 300;
            int raw = R(T, R_Enemy + 2 * enemy) + (s.eBonus > 0 ? s.eBonus : 0);   // EstimateMaxHit (bossDiceBonus は 0・見張り)
            float mul;
            if (Chal.Active(ref s.chal))
            {
                int st = AxDie.CurveStage(SimKernel.StageOf(ref s, t, T), s.rwOff);
                float c0 = Interop.IntAsFloat((uint)T[TI.Curves + st]);   // CurveStd (profile 0)
                int ps = s.phaseStart > 0 ? s.phaseStart : 1;
                mul = Chal.CombatEscMul(ref s.chal, c0, s.eBoss != 0, t - ps + 1, Fx.CtxHp(ref s), s.pmax, s.ehp, s.emax);
            }
            else mul = RF(T, R_Mul + AxDie.RwGroup(ref s) * 301 + t);
            int maxHit = FX.RoundEven(FX.Mul((float)raw, mul));   // [rest-c] EstimateMaxHit (StageOffset = s.rwOff の組)
            bool isVesca = VescaFx.IsVesca(T, TI.EnemyBase + enemy * TI.EnemyStride);
            bool isBoss = s.eBoss != 0;
            int chip = s.vMBleed * ItemSystem.PassiveSkills.Effects.VescaRelicPool.MassiveBleedDamagePerStack
                     + (isVesca ? FX.Ceil(FX.Mul((float)s.pmax, ItemSystem.PassiveSkills.Effects.RiftHeldOpen.PlayerLossRate)) : 0)
                     + CxFx.RepairDrain(ref s, T);
            int lethal = maxHit + chip;
            if (lethal < 0) lethal = 0;
            int trig = FX.RoundEven(FX.Mul((float)maxHit, RF(T, R_Em)));
            int cmd = s.php <= lethal ? (1000 + lethal)
                    : (s.php <= trig || (isVesca && s.php * 2 <= s.pmax))
                      ? (isBoss ? PickFirst(ref s, KHeal + 1, KHeal, KHeal + 2, KHeal + 3)
                                : PickFirst(ref s, KHeal + 1, KHeal, -1, -1))
                    : -1;
            if (cmd != -1) Use(ref s, cmd, T);
        }

        /// <summary>PrepareSuperTurn (配線の判断の前・予告を読んだ護符と回復)。 atk = tele.enemyAttackValue + secondary。</summary>
        public static void Prepare(ref St s, int atk, int nd, int d0, int d1, int d2, int blkCap, bool ignoresGuard, ArrayView<int> T)
        {
            if (R(T, R_Mode) == 0 && s.cons == 0) return;
            int rawSum = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
            int x0 = nd > 0 ? d0 : 0, x1 = nd > 1 ? d1 : 0, x2 = nd > 2 ? d2 : 0;
            if (nd > 1 && x1 > x0) { int tmp = x0; x0 = x1; x1 = tmp; }
            if (nd > 2)
            {
                if (x2 > x1) { int tmp = x1; x1 = x2; x2 = tmp; }
                if (x1 > x0) { int tmp = x0; x0 = x1; x1 = tmp; }
            }
            int useN = blkCap < nd ? blkCap : nd;
            int blkPips = (useN >= 1 ? x0 : 0) + (useN >= 2 ? x1 : 0) + (useN >= 3 ? x2 : 0);
            int blkRaw = blkPips + (s.itemBlock > 0 ? s.itemBlock : 0);
            int sumPrePierce = ignoresGuard ? 0
                             : s.vAwl != 0 ? (blkRaw - atk * CombatSystem.CombatManager.PierceAwlPerAttack > 0 ? blkRaw - atk * CombatSystem.CombatManager.PierceAwlPerAttack : 0)
                             : blkRaw;
            int sum = ignoresGuard ? 0 : CxFx.Pierce(ref s, sumPrePierce, T);
            int hitAfterBlock = ignoresGuard ? atk : (atk - sum > 0 ? atk - sum : 0);
            int decreeDmg = s.epDisabled <= 0 && s.decreeArmed != 0 ? 2 * (s.eTotal + rawSum) : 0;
            int shieldable = (ignoresGuard ? 0 : hitAfterBlock) + decreeDmg;
            int sf = shieldable - s.shield;
            if (!ignoresGuard && sf >= 10 && Use(ref s, -1000 - sf, T))
                sf = shieldable - s.shield;
            int unblockedAtk = ignoresGuard ? atk : (sf > 0 ? sf : 0);
            int chip = (s.vMBleed + (unblockedAtk > 0 ? s.vBleedHit : 0)) * ItemSystem.PassiveSkills.Effects.VescaRelicPool.MassiveBleedDamagePerStack
                     + (s.fixedToPlayer > 0 ? s.fixedToPlayer : 0)
                     + CxFx.RepairDrain(ref s, T);
            int execFloor = s.vExec != 0 ? FX.Ceil(FX.Mul((float)s.pmax, CombatSystem.CombatRules.ExecuteHpRatio)) : 0;
            int trueLethal = unblockedAtk + chip + execFloor;
            int reflRisk = s.vShield > 0 && s.vRefl > 0f ? FX.Ceil(FX.Mul((float)s.vShield, s.vRefl)) : 0;
            int healCmd = s.php <= trueLethal && s.php < s.pmax ? (1000 + trueLethal)
                        : (reflRisk > 0 && s.php <= trueLethal + reflRisk && s.php * 4 <= s.pmax * 3) ? (500000 + trueLethal + reflRisk)
                        : -1;
            if (healCmd != -1) Use(ref s, healCmd, T);
        }

        /// <summary>ApplyWinDamageModifiers の消耗品 (〈瞬間研磨剤〉の池 +1.5・〈油・膏薬〉の最終与ダメージ +%・Damage.cs:113-128)。 撃ごと。</summary>
        public static void HitMods(ref St s)
        {
            if (s.cPolish != 0 && Fx.RealHit(ref s)) { if (s.outPool <= 0f) s.outPool = 1f; s.outPool = FX.Add(s.outPool, 1.5f); s.cPolish = 0; }
            if (s.cPct > 0) s.hitFinal += s.cPct;
            if (s.cPainProc != 0) s.hitFinal += GameLoop.Consumables.PainkillerFinalPct;   // Damage.cs:131
        }

        /// <summary>--hp1: 戦闘 c の 1/4 を HP 1 で始める (本物の側は RefHarness の run.playerHP)。</summary>
        public static bool Hp1(int c, ArrayView<int> T) => R(T, R_Hp1) != 0 && SimKernel.Mix(0x48503155UL, (ulong)(long)c) % 4UL == 0;

        /// <summary>BeginNewTurn の Phase A (CombatContext.cs:1007-1016): 前のターンに使った〈痛覚遮断剤〉は HP 1 なら発動 (攻撃 +10・このターンの最終与ダメージ +50%)。</summary>
        public static void PhaseA(ref St s)
        {
            if (s.cPain == 0) return;
            s.cPain = 0;
            if (Fx.CtxHp(ref s) == 1) { s.cPainProc = 1; s.cAtk += 10; }
        }

        /// <summary>発動した〈痛覚遮断剤〉は強化攻撃ターンの終わりに戦闘が未完了なら死ぬ (Turn.cs:226-237・Vesca TryAdvance の後)。</summary>
        public static void PainEnd(ref St s)
        {
            if (s.cPainProc != 0)
            {
                s.cPainProc = 0;
                if (s.php > 0 && s.ehp > 0) s.php = 0;
            }
        }

        /// <summary>BOT の OutgoingPoolNow (Combat.cs:789-790)。</summary>
        /// <summary>BOT の FillReadOut の atkFlat (+ consDiceRoll・Combat.cs:800) と finalPct (+ 〈痛覚遮断剤〉の 50・:856)。</summary>
        public static void BotFlat(ref St s, ref int atkFlat, ref int fpct) { atkFlat += s.cAtk; if (s.cPainProc != 0) fpct += GameLoop.Consumables.PainkillerFinalPct; }

        public static float BotOut(ref St s, float m)
        {
            if (s.cPolish != 0) m = FX.Add(m, 1.5f);
            if (s.cPct > 0) m = FX.Mul(m, FX.Add(1f, FX.Div((float)s.cPct, 100f)));
            return m;
        }

        /// <summary>〈不抜の聖紋〉(ApplyLossDamageModifiers・固定減算の後・Damage.cs:354)。 破棄判定は実 HP 減算後 (CheckOath) に行う。</summary>
        public static void Oath(ref St s, ref int loss)
        {
            if (s.cOath == 0 || s.cOathBroken != 0 || s.pmax <= 0) return;
            if (s.php * 5 < s.pmax * 4) { s.cOathBroken = 1; return; }
            if (loss <= 0) return;
            int red = FX.Ceil(FX.Mul((float)loss, 0.4f));
            loss = loss - red > 0 ? loss - red : 0;
        }

        /// <summary>実 HP 減算後の〈不抜の聖紋〉80% 割れ判定。</summary>
        public static void CheckOath(ref St s)
        {
            if (s.cOath != 0 && s.cOathBroken == 0 && s.pmax > 0 && s.php * 5 < s.pmax * 4) s.cOathBroken = 1;
        }

        /// <summary>〈仕込み刃〉(役〈守り〉の後・Turn.cs:1448): 被ダメを 0 にして 5 倍を軽減不可で返す。</summary>
        public static void Dagger(ref St s, ref int loss, ArrayView<int> T)
        {
            if (s.cDagger == 0) return;
            if (loss > 0) { int befD = s.ehp; int r = Fx.Final(ref s, loss * CombatSystem.CombatManager.DaggerReflectMultiplier, T); s.ehp = s.ehp - r > 0 ? s.ehp - r : 0; if (DiagGpu.Lane0(ref s)) s.dgOther += befD - s.ehp; loss = 0; }
            s.cDagger = 0;
        }

        /// <summary>〈帯革の薬嚢〉(OnConsumableUse): 端子 1 枚を手札へ・ブロック +6。 基本の札だけ (引く山が空で捨て札がある = 切り直しは来ない作り・来たら止める)。</summary>
        /// <summary>[F-cmb2] 端子の流れの〈帯革の薬嚢〉= TerminalDeckState.DrawIntoHand(1) (TerminalCards.cs:1968-2011): DrawOne (山が空なら BeforeShuffle → 切り直し・追加の枚数)・常設は場へ・
        /// RebuildBoard (止まった印は前の常設と前の手札の分だけ・新しい常設の分だけ手札の印をずらす)。 〈停滞する時間〉の止めの抽選は引かない (DrawTurn だけ)。 OnDeckShuffle を聞く品は移していない (AxTerm.Tables の見張り)。</summary>
        static void PouchTerm(ref St s, ArrayView<int> T)
        {
            int p0 = AxTerm.PN(s.perm), keep0 = AxTerm.PN(s.hand), want = keep0 + ItemSystem.PassiveSkills.Effects.BeltPouch.Draw;
            uint oldStop = s.vStop;
            for (int g = 0; g < 64 && AxTerm.PN(s.hand) < want; g++)
            {
                int more = 0;
                if (AxTerm.PN(s.draw) == 0)
                {
                    if (AxTerm.PN(s.discard) == 0) break;
                    more = AxDeck.BeforeShuffle(T, ref s);
                    s.draw = Tac.ShuffleKey(s.discard, ref s); s.discard = default;
                    if (AxTerm.PN(s.draw) == 0) break;
                }
                int n = AxTerm.PN(s.draw), c = AxTerm.PG(s.draw, n - 1);
                s.draw = AxTerm.PRemoveAt(s.draw, n - 1);
                want += more;
                if (AxTerm.Perm(T, ref s, c)) s.perm = AxTerm.PPush(s.perm, c); else s.hand = AxTerm.PPush(s.hand, c);
            }
            if (oldStop != 0)
            {
                int p1 = AxTerm.PN(s.perm);
                uint lo = p0 > 0 ? (oldStop & ((1u << p0) - 1u)) : 0u;
                uint hMask = keep0 < 32 ? ((oldStop >> p0) & ((1u << keep0) - 1u)) : (oldStop >> p0);
                s.vStop = lo | (hMask << p1);
                Pk sc = default;
                for (int h = 0; h < keep0 && h < 32; h++)
                    if (((hMask >> h) & 1u) != 0) sc = AxTerm.PPush(sc, AxTerm.PG(s.hand, h));
                s.vStopCodes = sc;
            }
            if (AxTerm.PN(s.hand) > Pk.Cap || AxTerm.PN(s.perm) > Pk.Cap) s.fxOver = 1;
        }

        public static void Pouch(ref St s, ArrayView<int> T)
        {
            s.itemBlock += ItemSystem.PassiveSkills.Effects.BeltPouch.Block;
            s.cPouchN++;
            if (s.termOn != 0 || s.dieK == AxDie.K_Clock || s.dkf != 0 || Fx.Owns(ref s, AxDeck.SparePlug) || Fx.Owns(ref s, AxDeck.Toolbox) || GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindDeck) { PouchTerm(ref s, T); return; }   // [F-cmb2]
            int n = AxTerm.PN(s.draw);
            if (n == 0) { if (AxTerm.PN(s.discard) == 0) return; s.draw = Tac.ShuffleKey(s.discard, ref s); s.discard = default; n = AxTerm.PN(s.draw); }   // [F-tac] DrawOne の切り直し (基本の道は山札の品を持たない = BeforeShuffle の数えは無い)
            int c = AxTerm.PG(s.draw, n - 1);
            s.draw = AxTerm.PRemoveAt(s.draw, n - 1);
            s.hand = AxTerm.PPush(s.hand, c);
        }

        /// <summary>〈二度点きの燐寸〉の OnBattleEnd: もう 1 回使わなかった品を消す (GeneralEffects.cs:156-164)。</summary>
        public static void BattleEnd(ref St s)
        {
            if (s.vialSt == 1 && s.vialKept < NK /* [F-tac] 戦術の分は Tac.BattleEnd */ && Fx.Owns(ref s, AxGeneric.Vial) && Count(ref s, s.vialKept) > 0) { s.cons -= 1UL << (4 * s.vialKept); }
        }

        public static void Write(ref St s, ArrayView<int> outp, long o)
        {
            outp[o] = (int)(uint)s.cUse; outp[o + 1] = (int)(uint)(s.cUse >> 32);
            outp[o + 2] = s.cPouchN | (s.vialSt << 16);
        }

        public const int SnapCount = 15;
        public static int SnapField(ref St s, int f)
        {
            switch (f)
            {
                case 0: return s.sgPhase; case 1: return s.sgP2Left; case 2: return s.sgPT; case 3: return s.sgBT; case 4: return s.sgStartHp;
                case 5: return s.sgDownT; case 6: return s.sgPen; case 7: return s.contre; case 8: return s.rpRel;
                case 9: return (int)(uint)s.cons; case 10: return (int)(uint)(s.cons >> 32); case 11: return s.cPct;
                case 12: return s.cPolish | (s.cOath << 1) | (s.cOathBroken << 2) | (s.cDagger << 3) | (s.cPain << 4) | (s.cPainProc << 5); case 13: return s.vialSt; default: return s.cAtk;
            }
        }
    }
}
