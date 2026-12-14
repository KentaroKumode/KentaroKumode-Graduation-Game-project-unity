// [rest-a] 2 体戦 (本物の CombatManager.secondaryEnemy) の GPU の側。 行の対応 (ref_root_v2/Assets/Scripts/CombatSystem):
//   組み方 = CombatManager.cs:404-416 PrepareSecondary・:620-637 (2 体目の HP は 1 体目以下・パッシブは同名を 1 回だけ = 和集合)・:673 ctx.isPairEncounter
//   予告 = Turn.cs:650-664 (2 体目の出目 "enemy.atkRoll." + id・連番 RngIdx(0)・段階・プレイヤーの防御は〈狂暴化〉でも掛ける)・:680-685 ダウンで 0・:851 MutualKeys.EnemyAtk = max
//   端子 = CombatManager.Terminals.cs:264-269 (〈大結界〉の敵の攻撃 ×N を 2 体目にも)
//   解決 = Turn.cs:521 (1 体目の HP の基準点 = 敵の OnTurnStart の後 = s.ehpCtx)・:1580 (〈多頭攻撃〉は 2 体目が生きている間は鳴らない)・:1591-1669 (削りの写し → 2 つ目のパケット)・:1673 EnemyAtkPreDefense
//   ターンの終わり = Turn.cs:91-100 (〈黎明〉の削りを 2 体目にも)・:224-228 (1 体目が倒れたら 2 体目は 0)
// BOT は 2 体目を読まない (配線の効用は tele.enemyAttackValue だけ・AutoRunner.Combat.cs:1793・敵のパッシブは CurrentEnemy だけ :1943・:1955)。
//   読むのは〈一対一〉の solo (:1848 → WeaponRungModel.FinalPct) と PrepareSuperTurn の重い攻撃 (:210・効くのは takenCost の項だけで Super は帳簿 = 項を通らない :1387・:2010)。
//   振り直しの予告は 2 体目 0 (Mechanics.cs:281 が secondaryAttackValue を入れない)。
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。
using ILGPU;

namespace GpuSim
{
    public partial struct St
    {
        public int sIdx;        // 2 体目の敵の並びの番号 + 1 (0 = 単体戦・persistent)
        public int shp;         // secondaryHP
        public int sAtk, sPre;  // _secondaryAtkThisTurn (〈多頭攻撃〉が書き直す) / secondaryAtkBeforeDefense
        public int sDb;         // Daybreak.DealtKey (このターンに〈黎明〉が 1 体目へ入れた削り・読んだら 0)
    }

    public static class PairFx
    {
        /// <summary>T の固定の添字 126 = 2 体戦の組の数 (0 = 単体戦)。 戦闘 c の 2 体目 = 始めの敵の番号 + これ。</summary>
        public const int TPairs = 126;
        public const int SnapCount = 2;

        static int Eb(ref St s) => TI.EnemyBase + (s.sIdx - 1) * TI.EnemyStride;

        /// <summary>StartCombatInternal:620-637 (〈分厚い皮膚〉は整備盤なし = 1 倍・同じ id の "#2" は組に無い = PairTables)。</summary>
        public static void Begin(ref St s, ArrayView<int> T, int enemy, int eb)
        {
            int n = T[TPairs];
            if (n <= 0) return;
            s.sIdx = enemy + n + 1;
            int mx = T[eb + TI.E_MaxHp] > 1 ? T[eb + TI.E_MaxHp] : 1, h = T[Eb(ref s) + TI.E_MaxHp];
            s.shp = h < 1 ? 1 : h > mx ? mx : h;
        }

        public static bool Alive(ref St s) => s.sIdx != 0 && s.shp > 0;

        /// <summary>登録される敵のパッシブ (同名は 1 回・和集合)。 BOT の読む敵のパッシブは 1 体目だけ (SuperWire.Prep は T の E_Flags を直に読む)。</summary>
        public static int Flags(ref St s, ArrayView<int> T, int f) => s.sIdx != 0 ? f | T[Eb(ref s) + TI.E_Flags] : f;

        /// <summary>予告 (Turn.cs:653-664・:680-685)。 playerDef = playerDefenseBase (武器込み)。</summary>
        public static void Telegraph(ref St s, ArrayView<int> T, ArrayView<ulong> K, int escTurn, int mode, int playerDef)
        {
            s.sAtk = 0; s.sPre = 0;
            if (!Alive(ref s)) return;
            int sb = Eb(ref s), lo = T[sb + TI.E_RollLo], hi = T[sb + TI.E_RollHi];
            int tot = SimKernel.Range(lo, hi + 1, SimKernel.Draw(s.salt, K[TI.K_EnemyAtk + s.sIdx - 1 + s.sKeyOff /* [F-cmb] 同じ敵の 2 体目 = "#2" の鍵 */], SimKernel.EnemyRngIdx(s.combatSeq, s.turn, 0)));   // RollEnemyAttack(secondaryEnemy, 0) = 1 回
            int a = EnemyFx.AttackValue(ref s, T, sb, escTurn, tot, s.turn, mode, BossFx.HeavyBits(ref s, T, sb, s.turn), s.rwOff);   // [rest-c] 段階の戻し
            // [M11] ターン開始時〈制圧の煙幕弾〉等による enemyAtkCutPct (s.atkCut) を 2 体目の予告攻撃にも適用する
            if (s.atkCut > 0f)
            {
                a = FX.RoundEven(FX.Mul((float)a, FX.Sub(1f, s.atkCut < 1f ? s.atkCut : 1f)));
                if (a < 0) a = 0;
            }
            s.sPre = a;
            if (a > 0)   // ApplyPlayerDefense (Mechanics.cs:120・〈狂暴化〉でも掛ける)
            {
                int pen = T[sb + TI.E_Pen] - s.penNegate;
                int eff = playerDef + s.defAdd - (pen > 0 ? pen : 0); if (eff < 0) eff = 0;
                a = SimKernel.DefApply(a, eff);
            }
            s.sAtk = a;
            if (s.bDown != 0) { s.sAtk = 0; s.sPre = 0; }
        }

        /// <summary>〈大結界〉の敵の攻撃 ×N (Terminals.cs:268)。</summary>
        public static void AtkMul(ref St s, float mul)
        {
            int a = FX.RoundEven(FX.Mul((float)s.sAtk, mul));
            s.sAtk = a > 0 ? a : 0;
        }

        /// <summary>削りの写しと 2 つ目のパケット (Turn.cs:1591-1669)。 本体は〈多頭攻撃〉の 2 回目と同じ道 (SimKernel.Turn)。 戻り値 = 2 体目が攻撃した (secondaryAttacked)。</summary>
        public static bool Attack(ref St s, ArrayView<int> T, ArrayView<ulong> K, int blockSum, int guardPct, bool mantle, int mode, bool term,
                                  ref bool invincible, ref int taken, ref int parryBlocked)
        {
            if (!Alive(ref s)) return false;
            int mirrored = s.ehpMirror - s.ehp;   // primaryHpBeforeDamage − enemyHP (Turn.cs:1597)
            if (mirrored > 0) s.shp = s.shp - mirrored > 0 ? s.shp - mirrored : 0;
            if (s.shp <= 0 || s.php <= 0 || s.cbStun != 0 || invincible) return false;
            int a = s.sAtk;
            int sl = a - blockSum > 0 ? a - blockSum : 0;
            AxShield.ProcessReceive(ref s, ref sl, T);
            int savedShield = s.shield;
            // P1-13: 致死パリィを破壊的修飾前の副作用なしドライランで判定・成功時は RestoreShieldRaw
            int estSec = AxShield.EstimateLoss(ref s, sl, guardPct, mode, term, false, a, false, T, out _);
            if (estSec >= s.php && s.php > 0)
            {
                int idx = s.parrySucc < 3 ? s.parrySucc : 3;
                if ((int)(SimKernel.Draw(s.salt, K[TI.K_Parry], SimKernel.RngIdx(s.combatSeq, s.turn, 4)) >> 40) < T[TI.ParryThr + idx])
                {
                    s.parrySucc++; invincible = true; s.pendingDesperate = 1; sl = 0;
                    s.shield = savedShield;
                }
            }
            if (!invincible)
            {
                AxShield.ApplyLossMods(ref s, ref sl, T);
                if (term) { int bb = a < blockSum ? a : blockSum; parryBlocked += s.tw.parry < bb ? s.tw.parry : bb; }   // Turn.cs:1621
                sl = term ? AxTerm.Guard(ref s, sl, guardPct, T) : SimKernel.RoleGuard(ref s, sl, mantle, guardPct, mode, T);
                AxHeat.LampApply(ref s, ref sl, T);   // 〈無害灯〉(1 体目で使っていれば何もしない)
                if (sl > 0) { int mh = s.cPain != 0 ? 1 : 0; s.php = s.php - sl > mh ? s.php - sl : mh; taken += sl; AxHeat.AshenSave(ref s, T); }
                RestB.CheckOath(ref s);
                AxShield.CheckBeat(ref s, T);
            }
            return true;
        }

        /// <summary>FinishTurnCommon: 〈黎明〉の削りの写し (Turn.cs:91-100) と 1 体目が倒れた時の締め (:224-228)。</summary>
        public static void TurnEnd(ref St s)
        {
            if (s.sDb > 0 && Alive(ref s)) s.shp = s.shp - s.sDb > 0 ? s.shp - s.sDb : 0;
            s.sDb = 0;
            if (s.ehp <= 0 && s.shp > 0) s.shp = 0;
        }

        public static int SnapField(ref St s, int f) => f == 0 ? s.shp : s.sAtk;
    }
}
