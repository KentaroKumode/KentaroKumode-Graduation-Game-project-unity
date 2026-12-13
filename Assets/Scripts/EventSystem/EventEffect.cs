using System.Collections.Generic;

namespace EventSystem
{
    /// <summary>賽ロールの判定種別 (2026-12-12: 2 個振り 5 種 + 旧 1 個振り互換)。</summary>
    public enum EventDieRollKind
    {
        SingleAtLeast = 0, // 旧書式 賽ロール[N]: 1 個振り >= N
        SumAtLeast    = 1, // 賽ロール[計>=N]: 2 個合計 >= N
        SumAtMost     = 2, // 賽ロール[計<=N]: 2 個合計 <= N
        FaceEquals    = 3, // 賽ロール[目=N]:  2 個のいずれかが N
        Doubles       = 4, // 賽ロール[対]:    2 個が同じ目
        AllEven       = 5, // 賽ロール[全偶]:  2 個とも偶数
        AllOdd        = 6, // 賽ロール[全奇]:  2 個とも奇数
    }

    /// <summary>
    /// 1個の効果命令。Probability / DieRoll の場合のみ branches が埋まる。
    /// </summary>
    public class EventEffect
    {
        public EventEffectType type;
        public string param;        // バフ名、アイテム名、フラグ名等
        public int amount;          // 数値量（HPの増減、賽ロールの目標値など）
        public EventDieRollKind dieRollKind;   // DieRoll 時の判定種別
        public bool postCombat;     // 「勝利後...」プレフィックスがあった場合 true（戦闘勝利後に適用）
        /// <summary>代償を見せるかの印 (2026-11-16): +1 = 〔見せる〕・−1 = 〔伏せる〕・0 = 印なし (種類で決まる既定)。
        /// 読むのは <see cref="EventEffectRoles.IsShownCost"/> だけ (画面の説明と、 足りない時に選べなくするか)。 BOT の値付けは読まない。</summary>
        public int costMark;
        /// <summary>条件 (<see cref="EventEffectType.Requirement"/>) の引数: 軸の名前 / 武器の家系 (2026-11-20)。 ほかの効果では null。</summary>
        public string arg;

        // Probability / DieRoll 用
        public List<float> branchWeights;   // 0.0~1.0 の重み（合計 1.0 想定）
        public List<List<EventEffect>> branches;

        public override string ToString()
        {
            if (type == EventEffectType.Probability)
                return $"確率分岐({branches?.Count ?? 0})";
            if (type == EventEffectType.DieRoll)
                return $"賽ロール({dieRollKind},{amount})";
            return $"{type}({param},{amount})";
        }
    }
}
