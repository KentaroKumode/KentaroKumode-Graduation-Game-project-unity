namespace AutoTest
{
    /// <summary>
    /// シナジー探索（tier評価の別枠）の対象グループ定義。
    /// アイテム単体の lift では「セットで化ける品」を取りこぼすため、
    /// 既知のシナジーセットを登録し、 メンバー所持数 k 別の bandScore を別途集計する。
    ///
    /// member id は items.json の id（= RunRec.acquiredItemsEver に入る値）と一致させること。
    /// 新しいセットを追加したら All に1行足すだけ。
    /// </summary>
    public static class SynergyGroups
    {
        public class Group
        {
            public readonly string id;        // 集計キー（安定した英字ID）
            public readonly string name;      // 表示名
            public readonly string[] members; // メンバーの item id
            public readonly string note;      // 設計メモ（MDに併記）

            public Group(string id, string name, string[] members, string note = "")
            {
                this.id = id; this.name = name; this.members = members; this.note = note;
            }
        }

        public static readonly Group[] All =
        {
            new Group("sword_dance", "[剣の舞]", GameLoop.SwordDanceSet.All,
                "4枚集約で〈無銘の剣舞譜〉へ変化。サーベルは単独だと戦闘開始HP半減のリスクを負うため、soloΔが負・synΔが正なら設計通り（集める価値が立証される）。"),
            new Group("yokyo", "[佯狂者]", GameLoop.YokyoSet.All,
                "発狂(物資0)連動。フルセットで燃え尽き＋スケール。k増加でbandが伸びるほど、組み立てる価値が高い。"),
            new Group("support_barrage", "[援護・弾幕]", new[]
                {
                    GameLoop.ItemIds.SupportMetronome,
                    GameLoop.ItemIds.SupportTwinMirror,
                    GameLoop.ItemIds.SupportFletching,
                    GameLoop.ItemIds.SupportChalice,
                    GameLoop.ItemIds.SupportBottomlessQuiver,
                },
                "援護分岐A（手数・斉射・弾幕連鎖）。1ターン16着弾で無尽の矢筒が恒久解放される。"),
            new Group("support_heavy", "[援護・重砲]", new[]
                {
                    GameLoop.ItemIds.SupportIronBall,
                    GameLoop.ItemIds.SupportAimGear,
                    GameLoop.ItemIds.SupportFlashPan,
                    GameLoop.ItemIds.SupportSiegeCannon,
                    GameLoop.ItemIds.SupportTwinMortar,
                },
                "援護分岐B（装填蓄積・重砲一撃・体勢崩し）。轟きの鉄球を核に照準・巨砲・二連臼砲で増幅する。"),
            new Group("support_engine", "[援護・基幹]", new[]
                {
                    GameLoop.ItemIds.SupportBugle,
                    GameLoop.ItemIds.SupportMonocle,
                    GameLoop.ItemIds.SupportWarFan,
                    GameLoop.ItemIds.SupportArrowSlit,
                    GameLoop.ItemIds.SupportSmokeBomb,
                },
                "援護共通エンジン（基礎成長・貫通加算・全体最終増幅・発射連動攻防一体）。両分岐の土台。"),
        };
    }
}
