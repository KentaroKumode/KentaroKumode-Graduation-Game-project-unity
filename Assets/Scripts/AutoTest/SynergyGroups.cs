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
                    GameLoop.ItemIds.SupportSpareSheaf,
                    GameLoop.ItemIds.SupportChalice,
                    GameLoop.ItemIds.SupportBottomlessQuiver,
                    GameLoop.ItemIds.SupportTuningFork,
                },
                "援護分岐A（純矢多段リレー・装填還流・残響矢）。メトロノーム・合わせ鏡で消費援護矢を伸ばし、矢羽根5着弾・矢束75ダメ中継・銀杯7着弾還流から無尽の矢筒の再点火とT頭残響の音叉へ繋ぐ。"),
            new Group("support_heavy", "[援護・重砲]", new[]
                {
                    GameLoop.ItemIds.SupportIronBall,
                    GameLoop.ItemIds.SupportAimGear,
                    GameLoop.ItemIds.SupportFlashPan,
                    GameLoop.ItemIds.SupportSiegeCannon,
                    GameLoop.ItemIds.SupportTwinMortar,
                    GameLoop.ItemIds.SupportWarFan,
                },
                "援護分岐B（装填圧縮・純砲撃チェーン）。攻城の巨砲・総攻撃の軍配・照準の歯車で装填と威力を蓄え、轟きの鉄球または二連の臼砲の自力重砲から徹甲2連→導火の火皿の焼夷散弾3連→散弾末徹甲1発へ連鎖する。"),
            new Group("support_engine", "[援護・基幹]", new[]
                {
                    GameLoop.ItemIds.SupportBugle,
                    GameLoop.ItemIds.SupportMonocle,
                    GameLoop.ItemIds.SupportArrowSlit,
                    GameLoop.ItemIds.SupportSmokeBomb,
                    GameLoop.ItemIds.SupportPowderPouch,
                    GameLoop.ItemIds.SupportBandolier,
                },
                "援護共通エンジン（基礎成長・貫通+25%・発射ブロック・煙幕減衰・装填供給）。純矢軸・純砲弾軸の双方を支える土台。"),
        };
    }
}
