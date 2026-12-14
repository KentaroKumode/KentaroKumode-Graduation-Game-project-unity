// 汎用の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表と見張り・突き合わせの持たせ方・本物の側の戦闘ごとの準備と見張り。
// 汎用 = items.json の Passive で axis の無い品 (33)。 効果クラスの 13 品は番号を固定、 戦闘の外だけの 20 品は items.json の順に Outside から振る (id を直書きしない)。
using System;
using System.Collections.Generic;
using System.IO;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxGeneric
    {
        /// <summary>[剣の舞] の % と〈エスパーダ・パソドブレ〉の被ダメの倍は本物の Execute の中の数 (定数が無い)。 GPU も同じ数を使い、 Tables が本物の Execute と比べる。</summary>
        public const float SaberPct = 0.6f, EspadaPct = 1.0f, FleuretPct = 0.7f, EspadaTaken = 1.2f;

        static readonly List<int> _outside = new List<int>();

        static bool IsGeneric(System.Text.Json.JsonElement e)
            => e.GetProperty("category").GetString() == "Passive"
            && (!e.TryGetProperty("axis", out var ax) || ax.ValueKind == System.Text.Json.JsonValueKind.Null
                || (ax.ValueKind == System.Text.Json.JsonValueKind.String && string.IsNullOrEmpty(ax.GetString())));

        /// <summary>CPU: 番号 → 品の id。 効果クラスの品は SkillId (= 品の id)・戦闘の外の品は items.json の順。</summary>
        public static void Register()
        {
            ItemReg.Add(Gauntlet, WeightingGauntlet.Id); ItemReg.Add(Pouch, ItemIds.LinkPouch); ItemReg.Add(Vial, ItemIds.LinkBottomless);
            ItemReg.Add(GapSpear, ItemIds.TacGapSpear); ItemReg.Add(Break, ItemIds.TacBreak); ItemReg.Add(Wedge, ItemIds.TacWedge); ItemReg.Add(Hourglass, ItemIds.TacHourglass);
            ItemReg.Add(Barometer, ItemIds.MacroBarometer); ItemReg.Add(Saber, SwordDanceSet.SaberWaltz); ItemReg.Add(Espada, SwordDanceSet.EspadaPasodoble);
            ItemReg.Add(Fleuret, SwordDanceSet.FleuretBallet); ItemReg.Add(Falcon, SwordDanceSet.FalconTango); ItemReg.Add(Blade, SwordDanceSet.Finale);
            ItemReg.Add(Losing, ItemIds.RoleLosing);
            ItemReg.Add(Hunter, ItemIds.NavHunterBlade); ItemReg.Add(Vanguard, ItemIds.NavOutpostFlag);
            var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "items.json")));
            int code = Outside;
            _outside.Clear();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
            {
                if (!IsGeneric(e)) continue;
                string id = e.GetProperty("id").GetString();
                if (ItemReg.Code.ContainsKey(id)) continue;
                if (PassiveSkillRegistry.Get(id) != null) throw new Exception("汎用の品に効果クラスがあるのに移していない: " + id);
                if (code >= Band.Weapon) throw new Exception("汎用の帯に入らない");
                ItemReg.Add(code, id); _outside.Add(code); code++;
            }
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Gauntlet: return new[] { PST.OnPreDealDamage };
                case Pouch: return new[] { PST.OnConsumableUse };
                case Vial: return new[] { PST.OnBattleEnd };
                case GapSpear: return new[] { PST.OnWired };
                case Break: return new[] { PST.OnBossDown, PST.OnPostRoll };
                case Wedge: return new[] { PST.OnHeavyCanceled };
                case Hourglass: return new[] { PST.OnTurnStart, PST.OnWired };
                case Barometer: case Saber: return new[] { PST.OnBattleStart, PST.OnPostRoll };
                case Espada: return new[] { PST.OnPostRoll, PST.OnPreReceiveDamage };
                case Fleuret: case Falcon: return new[] { PST.OnPostRoll };
                case Blade: return new[] { PST.OnBattleStart, PST.OnPostRoll, PST.OnPostDealDamage, PST.OnPostReceiveDamage };
                case Losing: return new[] { PST.OnTurnEnd };
                case Hunter: return new[] { PST.OnPostRoll, PST.OnPreDealDamage };
                case Vanguard: return new[] { PST.OnBattleStart, PST.OnPreDealDamage, PST.OnPostDealDamage };
                default: return new PST[0];   // 戦闘の外だけの品
            }
        }

        /// <summary>表と見張り (SimTables.BuildItems が呼ぶ)。</summary>
        public static void Tables(int[] it, RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の汎用 (Passive・axis なし) と登録が 1 対 1 か
            var ids = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray()) if (IsGeneric(e)) ids.Add(e.GetProperty("id").GetString());
            for (int c = Band.General; c < Band.Weapon; c++)
                if (ItemReg.Id[c] != null && !ids.Remove(ItemReg.Id[c])) throw new Exception("汎用でない品を汎用の帯に登録した: " + ItemReg.Id[c]);
            if (ids.Count > 0) throw new Exception("汎用の品で移していない物: " + string.Join(",", ids));
            for (int c = Gauntlet; c < Outside; c++) if (PassiveSkillRegistry.Get(ItemReg.Id[c]) == null) throw new Exception("効果クラスの無い品: " + ItemReg.Id[c]);
            if (CombatContext.FlatAttackMul != 1f) throw new Exception("攻撃 +N の倍率 (FlatAttackMul) は移していない");
            if (MetaProgression.MetaBuffApplicator.IsLastStandUnlocked() && !CxTables.Meta && !CxTables.Bridge) throw new Exception("ラストスタンド (〈ちいさな灯火〉〈フルーレ・バレエ〉の生還の鎖) は移していない");   // [F-cx]   // [F-cmb2] つなぎ (Bridge) も盤ありで作る
            // [剣の舞] の % (本物の Execute の中の数) と SoloScale: 1〜4 枚を持たせて本物の OnPostRoll を呼び、 GPU と同じ float の式の結果とビットで比べる
            var saved = new List<string>(run.ownedPassiveItems);
            int[] dance = { Saber, Falcon, Espada, Fleuret };
            float[] pct = { SaberPct, FalconTango.OutgoingPct, EspadaPct, FleuretPct };
            for (int k = 0; k < 4; k++)
                for (int n = 1; n <= 4; n++)
                {
                    run.ownedPassiveItems.Clear();
                    run.ownedPassiveItems.Add(ItemReg.Id[dance[k]]);
                    for (int j = 0; run.ownedPassiveItems.Count < n; j++) if (j != k) run.ownedPassiveItems.Add(ItemReg.Id[dance[j]]);
                    var ctx = new CombatContext(100) { outgoingDamageMultiplier = 1f };
                    PassiveSkillRegistry.Get(ItemReg.Id[dance[k]]).Execute(PST.OnPostRoll, ctx);
                    float scale = n >= 3 ? 2f : n == 2 ? 1.5f : 1f, want = 1f + pct[k] * scale;
                    if (BitConverter.SingleToInt32Bits(ctx.outgoingDamageMultiplier) != BitConverter.SingleToInt32Bits(want))
                        throw new Exception($"[剣の舞] の与ダメの % が本物と違う: {ItemReg.Id[dance[k]]} {n} 枚 本物 {ctx.outgoingDamageMultiplier} / GPU {want}");
                }
            for (int v = 0; v <= 400; v++)
            {
                var ctx = new CombatContext(100) { finalDamage = v };
                PassiveSkillRegistry.Get(ItemReg.Id[Espada]).Execute(PST.OnPreReceiveDamage, ctx);
                int want = v > 0 ? FxCeil(v * EspadaTaken) : v;
                if (ctx.finalDamage != want) throw new Exception($"〈エスパーダ・パソドブレ〉の被ダメの倍が本物と違う: {v} → 本物 {ctx.finalDamage} / GPU {want}");
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
        }

        static int FxCeil(float f) { int t = (int)f; if ((float)t < f) t++; return t; }   // FX.Ceil の CPU の写し

        /// <summary>突き合わせの持たせ方。 "generic" = 33 品から 1〜3 個・"generic+" = [剣の舞] 3 枚 (与ダメ ×2 の倍率) + 1〜3 個・
        /// "genblade" = 〈無銘の剣舞譜〉+ 1〜3 個 (撃の輪のもう 1 回・確定会心・剣先を毎戦闘通す)。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "generic" && mode != "generic+" && mode != "genblade" && mode != "bladex" && mode != "baro") return false;   // [rest-a] baro = 〈気圧計のペンダント〉+ 汎用 1〜3 個 (--storm)
            it[TI.I_Mode] = 1;
            if (mode == "baro") it[TI.I_Kit + it[TI.I_KitCount]++] = Barometer;   // [rest-a]
            if (mode == "generic+") foreach (int kc in new[] { Saber, Falcon, Espada }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            if (mode == "genblade" || mode == "bladex") it[TI.I_Kit + it[TI.I_KitCount]++] = Blade;
            if (mode == "bladex")
            {
                // 〈無銘の剣舞譜〉+ 充電を溜める組 (【再起動】の撃で撃が 3〜4 つ = もう 1 回を入れて 6〜8 の撃の輪を通す)。 組は充電の Pool を空の表に呼んで写す
                var tmp = new int[TI.I_Size];
                AxCharge.Pool("charge+", tmp);
                ItemReg.Pool.Clear();
                for (int k = 0; k < tmp[TI.I_KitCount]; k++) it[TI.I_Kit + it[TI.I_KitCount]++] = tmp[TI.I_Kit + k];
            }
            for (int c = Band.General; c < Band.Weapon; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

        // ── 本物の側 (RefHarness) ──

        /// <summary>戦闘の前: 〈無銘の剣舞譜〉の剣先 (効果の実体が持つラン中の数) を戦闘 c の Seed に (前の戦闘から持ち越さない・1 戦闘 = 1 ラン)。</summary>
        public static void RefBegin(int c)
        {
            var bd = (BladeDance)PassiveSkillRegistry.Get(SwordDanceSet.Finale);
            bd.ResetRunState();
            bd.SeedOnAcquire(Seed(c) / BladeDance.SeedPerFloor);
            if (bd.Kensaki != Seed(c)) throw new Exception("剣先の始めが Seed と違う");
        }

        /// <summary>戦闘の始め (StartCombat の後): 汎用の品が通る道で、 移していない本体の分岐が素通しであること。</summary>
        public static void RefCheck(CombatManager cm, CombatContext ctx, RunState run, EnemyData e)
        {
            bool Own(int c) => run.ownedPassiveItems.Contains(ItemReg.Id[c]);
            // [rest-b] 消耗品 (〈帯革の薬嚢〉〈二度点きの燐寸〉) は RestB へ移した
            // [rest-a] 嵐の段は RestA (--storm・s.gStorm)
            // [rest-c] 逆巻きの賽の段階の戻し (〈背水の錨〉の段階) は AxGeneric の Exec (s.rwOff)
            //   チャージ・大技 (取り消し) が無い敵 (ダウンのゲージが無いことは AxCrit.RefCheck が戦闘ごとに見る)
            // (まとめ 3: 〈隙突きの短槍〉〈崩しの一手〉〈構え崩しの鉄杭〉はボスのチャージ・ダウン・大技の取り消しへ移した。 ヴェスカは BossTables が止める)
            // (第 4 波: ヴェスカと〈止まらない時計〉は VescaFx へ移した)
        }

        /// <summary>戦闘の後: 〈シュヴァリエのレイピア〉のコントラタックは突き合わせでは立たない (BOT の消耗品の段が切り替える・ハーネスは通らない)。</summary>
        public static void RefEnd(CombatContext ctx)
        {
            // [rest-b] コントラタックは RestB へ移した (5 層裏の戦闘の BOT の切り替え)
        }

        /// <summary>[診断] 〈無銘の剣舞譜〉を持ち、 撃が 3 つ以上 (もう 1 回を入れて 6〜8 = 撃の輪を広げた所) のターンの数 (突き合わせの網羅の後ろに出す)。</summary>
        public static long WideTurns;
        public static void RefTurn(CombatContext ctx, RunState run) { if (ctx.hitCount > 2 && run.ownedPassiveItems.Contains(SwordDanceSet.Finale)) WideTurns++; }

        /// <summary>Snap 70: 剣先 (〈無銘の剣舞譜〉を持つ戦闘だけ・GPU の St.gKen)。</summary>
        public static int RefKensaki(RunState run) => run.ownedPassiveItems.Contains(SwordDanceSet.Finale) ? ((BladeDance)PassiveSkillRegistry.Get(SwordDanceSet.Finale)).Kensaki : 0;
    }
}
