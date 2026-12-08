// [rest-a] 第 2 段: ランの状態を戦闘の入力にする 2 つ (GPU の側)。
//   〈審判の炎〉の罪 = min(2, run.totalBattles / 8) (EnemyPassiveSkillEffects.cs:846)。 --battles N で戦闘ごとに 0〜N (本物の側は RefHarness が run.totalBattles に同じ値)。
//   嵐の段 = FreeMap.StormPhase (〈気圧計のペンダント〉GeneralEffects.cs:247) と、 嵐の中の点で始まった戦闘の敵の〈嵐〉(CombatManager.cs:503-512 → StormEnemy・
//     OnBattleStart で敵の出目 +N・ボスには付かない)。 --storm N で戦闘ごとに段 0〜N と「居る点」(中心 / 端) を決め、 嵐の中かは本物の Storm.InStorm を起動時に表へ (RestATables)。
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。
using ILGPU;

namespace GpuSim
{
    public partial struct St
    {
        public int aSin;       // 〈審判の炎〉の罪 (persistent)
        public int aStormIn;   // この戦闘の敵が〈嵐〉を持つ (persistent)
    }

    public static class RestA
    {
        /// <summary>品の表の区間 (TI.I_RestA): 戦闘の数の最大・嵐の段の最大・嵐の中の表 (段 × 2 + 端 のビット)。</summary>
        public const int A_Battles = 0, A_Storm = 1, A_InStorm = 2, Size = 4;
        public const ulong SaltKey = 0x52455354415F4132UL;

        static int A(ArrayView<int> T, int i) => T[T[TI.ItemBase] + TI.I_RestA + i];

        /// <summary>戦闘ごとの値 (本物の側も同じ式・RestATables.Of)。</summary>
        public static void Of(ulong salt, int bMax, int sMax, out int battles, out int phase, out int far)
        {
            ulong h = SimKernel.Mix(salt, SaltKey);
            battles = bMax > 0 ? (int)(h % (ulong)(bMax + 1)) : 0;
            phase = sMax > 0 ? (int)((h >> 20) % (ulong)(sMax + 1)) : 0;
            far = sMax > 0 ? (int)((h >> 44) & 1) : 0;
        }

        /// <summary>戦闘の始め (AxGeneric.BeginBattle の後・OnBattleStart の前)。</summary>
        public static void Begin(ref St s, ArrayView<int> T)
        {
            Of(s.salt, A(T, A_Battles), A(T, A_Storm), out int b, out int ph, out int far);
            s.aSin = b / 8 < 2 ? b / 8 : 2;
            s.gStorm = ph;
            s.aStormIn = s.eBoss == 0 && ((A(T, A_InStorm) >> (ph * 2 + far)) & 1) != 0 ? 1 : 0;
        }

        /// <summary>敵の OnBattleStart の〈嵐〉(StormEnemy: enemyDiceTotalBonus += N・足し算なので登録の順は効かない)。</summary>
        public static void EnemyStart(ref St s)
        {
            if (s.aStormIn != 0) s.eBonus += MapSystem.FreeMove.FreeMapParams.StormEnemyAttack;
        }
    }
}
