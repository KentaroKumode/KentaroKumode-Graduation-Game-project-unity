// Unity なしで EventParser / EventChoice をコンパイルするための最小の代役 (Tools/event_branch_check だけで使う)。
//   本体の型の、 イベントの選べるかの判定が読む所だけを持つ。 中身は検算の Program が場面ごとに書き換える。
namespace UnityEngine
{
    public sealed class UnityLoggerStub { public bool logEnabled = true; }
    public static class Debug
    {
        public static readonly UnityLoggerStub unityLogger = new UnityLoggerStub();
        public static int Warnings;
        public static void LogWarning(object m) { Warnings++; System.Console.WriteLine("WARN " + m); }
        public static void Log(object m) { }
    }
    public static class Mathf
    {
        public static int Max(int a, int b) => a > b ? a : b;
    }
}

// ItemIds (Ids.cs) と ConvictionSystem.cs をコンパイルするための代役 (2026-11-13・手放せない品の検算)。
namespace ItemSystem
{
    public class CompleteItemData { public string id, consFamily; public int tier; }
    public class ItemDatabase
    {
        public static ItemDatabase Instance;
        public CompleteItemData GetItem(string id) => null;
        public CompleteItemData GetConsumable(string family, int tier) => null;
    }
}
namespace ItemSystem.PassiveItems
{
    public static class TorchRevival { public const string TorchId = "ちいさな灯火"; }
}
namespace ItemSystem.Helpers
{
    /// <summary>本体の PassiveAddHelper.AddPassiveItem の、 秘宝の重複の判定 (今持っている・このランで持ったことがある) だけを写した代役。</summary>
    public static class PassiveAddHelper
    {
        public static int Adds;
        public static bool AddPassiveItem(GameLoop.RunState run, string itemId)
        {
            if (run.ownedPassiveItems.Contains(itemId) || run.seenPassiveItemIds.Contains(itemId)) return false;
            run.ownedPassiveItems.Add(itemId); run.seenPassiveItemIds.Add(itemId); Adds++;
            return true;
        }
    }
}

namespace EventSystem
{
    /// <summary>出やすさの札の名前だけ (倍率は検算に要らない)。 札の正本は Assets/Scripts/EventSystem/EventWeights.cs。</summary>
    public static class EventWeights
    {
        public static bool IsKnownTag(string tag) => tag == "追跡" || tag == "地図" || tag == "素材";
    }

    /// <summary>AshBaseEvent.Seen が読む所だけ。 検算が場面ごとに引き先を入れる (null = 無い)。</summary>
    public static class EventDatabase
    {
        public static System.Func<string, EventDefinition> Lookup;
        public static EventDefinition GetByName(string name) => Lookup?.Invoke(name);
    }
}

namespace MetaProgression
{
    /// <summary>AshBaseEvent が読み書きするランの外の記録の代役 (灰燼の王を倒したか・保存の回数)。</summary>
    public class MetaProgressState { public bool ashKingBeaten; }
    public class MetaProgressManager
    {
        public static MetaProgressManager Instance = new MetaProgressManager();
        public MetaProgressState State = new MetaProgressState();
        public int Saves;
        public void Save() { Saves++; }
    }
}

namespace MapSystem.FreeMove
{
    public enum WeatherKind { None, Crumble, Sink, Hail, Sand, Snow }

    public class FreeMapSim
    {
        public bool FoeAlive;
        public WeatherKind Weather;
        public bool FrontArrived;
        public bool StormMode;
    }
}

namespace GameLoop
{
    public class RunState
    {
        public int coins, provision, weaponMaterials;
        // 確信の資格 (ConvictionSystem.cs が読む所)
        public System.Collections.Generic.List<string> ownedPassiveItems = new System.Collections.Generic.List<string>();
        public System.Collections.Generic.HashSet<string> seenPassiveItemIds = new System.Collections.Generic.HashSet<string>();
        public int convictionStage;
        public bool layer6Unlocked, layer7Unlocked;
        public System.Collections.Generic.HashSet<string> seenOnceEvents = new System.Collections.Generic.HashSet<string>();
    }

    /// <summary>AshBaseEvent が読む測定の口と、 選べるかの判定が読む口だけ。</summary>
    public static class GameHooks
    {
        public static bool? AshKingBeatenEver;
        /// <summary>検算が場面ごとに決める: 天候が「嵐」の作りか (本体の既定は true・ここでは旧い前線の規則を既定にする)。</summary>
        public static bool StormEnabled = false;
    }

    public class GameManager
    {
        public static GameManager Instance;
        public RunState Run;
        public MapSystem.FreeMove.FreeMapSim FreeMap;
        /// <summary>検算が場面ごとに決める: 差し出せる秘宝があるか・鍛える素材 (int.MaxValue = 終点)。</summary>
        public static bool TradeOk = true;
        public static int ForgeCost = 3;
        public static bool SuppressEvents;
        public static bool CanTradePassive(RunState run) => TradeOk;
        public static int WeaponUpgradeCost(RunState run) => ForgeCost;
        /// <summary>検算が場面ごとに決める: 装備中の武器の家系・軸の秘宝の数 (イベントの条件「武器[家系]」「偏重[軸,N]」・2026-11-20)。</summary>
        public static string WeaponFamily;
        public static System.Collections.Generic.Dictionary<string, int> AxisCounts = new System.Collections.Generic.Dictionary<string, int>();
        public static string WeaponFamilyOf(RunState run) => WeaponFamily;
        public static int AxisCountOf(RunState run, string axis) => axis != null && AxisCounts.TryGetValue(axis, out int n) ? n : 0;
        /// <summary>検算が場面ごとに決める: 山札から端子を抜けるか (イベントの「山札から端子を抜く」・2026-11-21)。</summary>
        public static bool RemoveOk = true;
        public static bool CanRemoveTerminalOf(RunState run) => RemoveOk;
    }

}
