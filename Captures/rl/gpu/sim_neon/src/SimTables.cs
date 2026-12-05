// GPU に渡す表。 数値は本物のゲームから起動時に取る (二重に持たない・DESIGN §2-1):
//   ・敵の数値は enemies.json を本物の EnemyDatabase で読んだ物 / 端子は TerminalCards.All / 賽の面は items.json (EquippedDie)
//   ・コードの中の定数は、 公開の const はカーネルがそのまま参照 (同じコンパイル)・private の配列と const はリフレクションで読む
//   ・float の定数は、 本物と同じ float の式をここ (CPU) で計算してビット列で渡す。 GPU は整数で float の掛け算と丸めを再現する (SoftF)
//   ・乱数のキーの FNV は本物の GameRng.Fnv1a64 をリフレクションで呼んで表にする
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;

namespace GpuSim
{
    /// <summary>表 T (int) の添字。 敵は EnemyBase + 敵の番号 × EnemyStride から。</summary>
    public static class TI
    {
        public const int PlayerMaxHp = 0, DiceCount = 1, FaceCount = 2, Faces = 3 /* 8 */, AttackPower = 11, PlayerDefBase = 12,
            CritThr = 13, CritMulBits = 14, ParryThr = 15 /* 4 */, DesperateBits = 19 /* 9 (0..8) */, Thresholds = 28 /* 4 */,
            Curves = 32 /* 4 種 × 5 */, SpikeBits = 52, RoleCutBits = 53, RoleGuardBits = 54, RoleOutMulBits = 55, PursuitBits = 56,
            BerserkMulBits = 57, CardKind = 58 /* 16 */, CardCap = 74 /* 16 */, StartDeckCount = 90, StartDeck = 91 /* 8 */,
            OneBits = 99, CurveIdx = 100, EnemyCount = 101, RoleGuardPct = 102, RoleCutPct = 103,
            // 段取り 3 (BOT の配線の効用): float はビットで持つ
            WChgBits = 104, LedgerShareBits = 105, ChargeMulBits = 106, AvgFaceBits = 107, BotChargeCap = 108, AGOffset = 109, BotCritPBits = 110,
            // 段取り 4a (秘宝): 品の表の先頭 (T[ItemBase] = 表の中の位置) / BOT の DeckBleedDmg
            ItemBase = 111, BotBleedDmgBits = 112,
            // 第 2 波 (取りまとめ 2 で並べた): 端子の流れ = 端子の表の先頭 (AxTerm.TM_*)・候補ごとの効用の書き出しの幅とターン数 (--us) /
            //   敵のパッシブ = 〈13番目の宣告〉の閾値 (ceil(1/13 × 2^24))・〈威圧+〉の攻撃 +N (BossParams.ParamInt("", IntimidateThreat))
            TermBase = 113, DbgStride = 114, DbgTurns = 115, DecreeThr = 116, IntimAdd = 117,
            // 第 3 波 (ボス): BOT の混乱ゲージの 1 ターンの見込み (止まった面の平均 × 個数・float のビット)・〈審判の炎〉の罪・ダウンの倍率 (BossDown.TakenMulCard)
            DownPerTurnBits = 118, BossSin = 119, DownMulBits = 120,
            // 第 4 波 (ヴェスカ・振り直し): 遺物の表の先頭 (VescaFx.R_*)・賽の最小の面・時計の番号・始めの敵・振り直し有効 (--noreroll で 0)
            VRelic = 121, VMinFace = 122, VClock = 123,   // VClock = 〈止まらない時計〉の品の番号 (0 = 登録なし)
            EnemyStarts = 124,   // 第 4 波: 戦闘 c の始めの敵 = c % これ (ふだんは敵の数・vesca1 は 1 = 段 1 だけ・後ろの敵は段の入れ替えの先)
            RerollOn = 125,
            EnemyBase = 128, EnemyStride = 48;   // 第 4 波: 敵ごとの欄 32 → 48 (ヴェスカの欄 E_V*)
        /// <summary>品の表 (T[T[ItemBase] + …]): 持たせ方 (0 = 持たない)・候補の数・候補の番号・番号ごとの聞く出来事 (下 32 / 上 32)・番号ごとの軸の旗・〈鎧縫いの針〉の貫通。</summary>
        //   取りまとめ 2: 番号ごとの区間は Band.End (512) の長さ。 軸の区間は I_Kit の後ろに軸ごと (次の軸は I_Size の前へ足して I_Size をずらす)
        public const int I_Mode = 0, I_PoolCount = 1, I_Pool = 2, I_TrigLo = I_Pool + Band.End, I_TrigHi = I_TrigLo + Band.End, I_Flag = I_TrigHi + Band.End,
            I_StitchPen = I_Flag + Band.End, I_Diag = I_StitchPen + 1, I_KitCount = I_Diag + 1, I_Kit = I_KitCount + 1, KitMax = 8,
            // 軸の定数の区間: 毒 16 (AxPoison.P_*)・シールド 8 (AxShield.Tables)・混ぜた組 (Loadout.MixSize = 8 軸)・会心 24 (AxCrit.C_*)・臨界 4 (AxHeat.Tables)・役 (AxRole.R_*)・武器 (AxWeapon.Size)
            I_Psn = I_Kit + KitMax, I_Sh = I_Psn + 16, I_Mix = I_Sh + 8, I_Crit = I_Mix + Loadout.MixSize, I_Heat = I_Crit + 24, I_Role = I_Heat + 4, I_Wpn = I_Role + AxRole.R_Size, I_Die = I_Wpn + AxWeapon.Size, I_RestB = I_Die + AxDie.Size /* [rest-b] */, I_RestA = I_RestB + RestB.RSize /* [rest-a] */, I_Tac = I_RestA + RestA.Size /* [F-tac] */, I_Size = I_Tac + Tac.Size;   // [rest-c] I_Die = 賽 (AxDie.D_*)
        /// <summary>atkGrowth の表: T[T[AGOffset] + (敵 × (TurnCap + 1) + 起点のターン) × 13 + j] (float のビット)。</summary>
        public const int TurnCap = 300, AGLen = 13;
        /// <summary>atkGrowth の表は (段階の遅れの組 × 敵の数 + 敵) × (TurnCap + 1) + 起点のターン。 第 3 波: 遅れ d そのものでなく e = 起点のターン − d を [AGLo, AGHi] に詰めて引く
        /// (BuildAtkGrowth が読むのは t ∈ [起点, 起点 + 11] の max(1, t − d) だけ: e ≤ AGLo なら全部 1・e ≥ AGHi なら全部 最後の段階 = どちらも同じ表。 遅れの上限が無くなる)。
        /// 組 k = e − AGLo (0..AGDelays−1)。 〈鎮静香〉〈氷結瓶〉・役〈時間〉・〈貸与された時間〉が遅らせる。</summary>
        public const int AGDelays = 32, AGLo = -(AGLen - 3), AGHi = AGLo + AGDelays - 1;
        // 敵のフィールド
        public const int E_MaxHp = 0, E_Base = 1, E_RollLo = 2, E_RollHi = 3, E_Def = 4, E_Pen = 5, E_GuardPeriod = 6, E_GuardDef = 7,
            E_GuardMulBits = 8, E_OpenTurns = 9, E_OpenMulBits = 10, E_Profile = 11, E_Flags = 12, E_GuardPct = 13, E_OpenPct = 14, E_Flags2 = 15,
            // 第 3 波 (ボス・BossTables.Fill): 大技の周期 / 倍率 (float のビット) / 〈業火〉の数え方 / ボスのパッシブ / 混乱ゲージ (満タン・満タンの表の先頭) / パッシブの定数
            E_HeavyPeriod = 16, E_HeavyMulBits = 17, E_HeavyLightBits = 18, E_HeavyEmber = 19, E_BossFlags = 20, E_GaugeMax = 21, E_GaugeTab = 22,
            E_AshHeal = 23, E_MirrorThr = 24, E_MirrorCap = 25, E_PoisonCap = 26, E_GoblinAdd = 27, E_JudgeCap = 28, E_FuryAtk = 29, E_BlazePer = 30, E_BlazeShield = 31,
            // 第 4 波 (ヴェスカ・VescaTables.Fill): 段 (1〜4・0 = ヴェスカでない)・次の段の敵の番号 (−1 = 無し)・止める閾値 (ceil(p × 2^24))・〈裂け目〉の自分の削り・パッシブ (VescaFx の旗)・
            //   天与の盾のシールド・天与の剣の削り・〈天与の才〉の閾値 2 つ (DivineTalent.ThresholdHP)
            E_VStage = 32, E_VNext = 33, E_VStopThr = 34, E_VRift = 35, E_VFlags = 36, E_VTShield = 37, E_VTBite = 38, E_VThr0 = 39 /* 2 */, E_VClockG = 41;   // E_VClockG = 博士の時計の混乱の始まり
        /// <summary>混乱ゲージの満タンの表の長さ (敵ごと・満ちた回数の添字・超えたら止まる)。</summary>
        public const int GaugeTabLen = 48;
        public const int F_Undying = 1, F_Sprint = 2, F_Trapper = 4;
        // 表 K (ulong) の添字
        public const int K_DieFace = 0, K_Shuffle = 1, K_Crit = 2, K_Parry = 3, K_Decree = 4,
            K_VRelic = 5, K_VRelicNew = 6, K_Dodge = 7, K_Tenyo = 8, K_Light = 9, K_Stop = 10,   // 第 4 波 (ヴェスカ): "vesca.relic"・"vesca.relicNew"・"combat.dodge"・"vesca.tenyo"・"combat.lightning"・"vesca.stagnant"
            K_RerollFace = 11,   // 第 4 波 (振り直し): "combat.rerollFace"
            K_EnemyAtk = 16;
    }

    public static class SimTables
    {
        /// <summary>突き合わせに使う敵 (戦闘 c の敵 = EnemyIds[c % 数])。 既定は段取り 2〜4 の 13 種 (EnemyTables.Base)。 --enemies で選ぶ (第 2 波・敵のパッシブ)。</summary>
        public static string[] EnemyIds = EnemyTables.Base;
        /// <summary>始める敵の数 (戦闘 c の敵 = EnemyIds[c % これ]・第 4 波)。 ふだんは EnemyIds の数。</summary>
        public static int EnemyStarts = EnemyTables.Base.Length;
        /// <summary>--enemies の組の名前 (EnemyTables.Select)。 Program が Build の前に決める。</summary>
        public static string EnemySet;
        public static int[] T;
        public static ulong[] K;
        static Dictionary<string, int> _code;
        /// <summary>この戦闘の局所の番号 (端子の流れ・RefHarness が戦闘ごとに入れる。 null = 基本の札だけ = 札の番号のまま)。</summary>
        public static Dictionary<string, int> Local;
        public static int LocalCode(string id) => Local != null && Local.TryGetValue(id, out int v) ? v : CardCode(id);
        /// <summary>素の会心率 (ResolveCritRate の値・AxTerm の表が超過の倍率を出す)。</summary>
        public static float CritRate;

        /// <summary>札の番号 (TerminalCards.All の添字・16 以上も)。</summary>
        public static int CardCode(string id, bool any) { CardCode(TerminalIds.Attack); return _code[id]; }

        public static int CardCode(string id)
        {
            if (_code == null) { _code = new Dictionary<string, int>(); for (int i = 0; i < TerminalCards.All.Count; i++) _code[TerminalCards.All[i].id] = i; }
            int c = _code[id];
            if (c >= 16) throw new Exception("札の番号が 4 bit に入らない: " + id);
            return c;
        }

        static uint Bits(float f) => (uint)BitConverter.SingleToInt32Bits(f);

        /// <summary>突き合わせで持たせる軸 (null = 秘宝なし・"bleed" = 出血の 26 品から 1〜3 個)。 Program が Build の前に決める。</summary>
        public static string ItemAxis;
        /// <summary>[診断] 品の網羅を数える (突き合わせの時だけ・速さの測定では切る)。</summary>
        public static bool Diag;
        /// <summary>--build-maps の子プロセス (SimTables.T の ag は使わないので rwGroups = 1 のまま高速起動)。</summary>
        public static bool MapWorker;

        /// <summary>品の表と見張り (軸に依らない所)。 軸ごとの表は Ax*.Tables (登録の表は PORTING.md)。</summary>
        static int[] BuildItems()
        {
            var it = new int[TI.I_Size];
            it[TI.I_Diag] = Diag ? 1 : 0;
            if (ItemReg.Code.Count == 0)
            {
                AxBleed.Register();
                AxCrit.Register();
                AxPoison.Register();
                AxHeat.Register();
                AxCharge.Register();
                AxShield.Register();
                AxRole.Register();   // 第 3 波
                AxGold.Register();   // 段取り 5 (金)
                AxGeneric.Register();
                AxDeck.Register();   // 第 4 波 (山札)
                AxWeapon.Register();   // 第 3 波 (武器の技・番号の id は技の id = 品ではない)
            }
            var run = GameManager.Instance.Run;
            var db = ItemSystem.ItemDatabase.Instance;
            var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "items.json")));
            for (int c = 1; c < Band.End; c++)
            {
                string id = ItemReg.Id[c];
                if (id == null) continue;
                // 聞く出来事 (本物の効果クラスの Triggers・stats の品は StatModifierEffect が束ねた物) と GPU の効果が受け持つ出来事が同じか
                ulong mask = 0;
                if (c >= Band.Weapon)
                {
                    // 第 3 波: 武器の技 (品ではない・PassiveSkillRegistry の効果クラスを直に読む)
                    var wfx = ItemSystem.PassiveSkills.PassiveSkillRegistry.Get(id) ?? throw new Exception("武器の技が PassiveSkillRegistry に無い: " + id);
                    foreach (var tr in wfx.Triggers) { int ti = (int)tr; if (ti >= Fx.MaxTrigs) throw new Exception("出来事の番号が上限以上: " + tr + " (" + ti + ")"); mask |= 1UL << ti; }
                }
                else
                {
                if (c != AxGold.Wax && ItemSystem.PassiveItems.PassiveItemRegistry.Get(id) != null) throw new Exception("名前付き固有パッシブの経路の品は移していない: " + id);
                var data = db.GetItem(id) ?? throw new Exception("品が ItemDatabase に無い: " + id);
                if (data.passiveSkills != null)
                    foreach (var ps in data.passiveSkills)
                    {
                        var fx = ItemSystem.PassiveSkills.PassiveSkillRegistry.Get(ps.internalName);
                        if (fx == null) continue;
                        foreach (var tr in fx.Triggers) { int ti = (int)tr; if (ti >= Fx.MaxTrigs) throw new Exception("出来事の番号が上限以上: " + tr + " (" + ti + ")"); mask |= 1UL << ti; }
                    }
                }
                ulong want = 0; foreach (var tr in Fx.ExpectTriggers(c)) want |= 1UL << (int)tr;
                if (mask != want) throw new Exception($"GPU の効果が聞く出来事が本物と違う: {id} 本物 {Names(mask)} / GPU {Names(want)}");
                it[TI.I_TrigLo + c] = (int)(uint)mask; it[TI.I_TrigHi + c] = (int)(uint)(mask >> 32);
            }
            AxBleed.Tables(it, run, json);
            AxCrit.Tables(it, run, json);
            AxPoison.Tables(it, run, json);
            AxHeat.Tables(it, run, json);
            AxCharge.Tables(it, run, json);
            AxShield.Tables(it, run, json);
            AxRole.Tables(it, run, json);   // 第 3 波 (役・賽の見張りも)
            AxGold.Tables(it, run, json);   // 段取り 5 (金)
            AxGeneric.Tables(it, run, json);
            AxDeck.Tables(it, run, json);   // 第 4 波 (山札・--items deck / deck+)
            AxWeapon.Tables(it, run, json);   // 第 3 波 (武器の表・--weapons)
            RestD.Check();   // [rest-d]

            RestBTables.Items(it);   // [rest-b] 消耗品の表
            TacTables.Items(it);   // [F-tac] 戦術の消耗品の表
            RestATables.Items(it);   // [rest-a] --battles・--storm
            if (ItemAxis != null && !AxBleed.Pool(ItemAxis, it) && !AxCrit.Pool(ItemAxis, it) && !AxPoison.Pool(ItemAxis, it) && !AxHeat.Pool(ItemAxis, it)
                && !AxCharge.Pool(ItemAxis, it) && !AxShield.Pool(ItemAxis, it) && !AxRole.Pool(ItemAxis, it) && !AxGold.Pool(ItemAxis, it) && !AxGeneric.Pool(ItemAxis, it) && !AxDeck.Pool(ItemAxis, it) && !PoolMix(ItemAxis, it) && !AxTerm.Pool(ItemAxis, it) && !BossTables.Pool(ItemAxis, it) && !RestD.Pool(ItemAxis, it) && !RestBTables.Pool(ItemAxis, it) /* [rest-b] */)   // [rest-d] hit5

                throw new Exception("移していない軸: " + ItemAxis);
            AxDieTables.Tables(it, run);   // [rest-c] 賽のパッシブ・振り直しの上乗せ・種火 (持たせ方の後 = 持ち物の候補を見る)
            // 見張り: 持ち物の入れ物は Fx.MaxItems (St.fx0..7)。 持たせ方ごとの最大の品数が入りきること (Loadout.Ids と GPU の書き出しも超えたら止める)
            int most = it[TI.I_Mode] == 1 ? it[TI.I_KitCount] + 3 : it[TI.I_Mode] == 2 ? it[TI.I_Mix + Loadout.MixAxN] * Loadout.MixMaxPer : it[TI.I_Mode] == 3 ? Loadout.MixKitMax + 2 + (it[TI.I_Mix + Loadout.MixAxN] - 1) : it[TI.I_Mode] == 4 ? it[TI.I_Mix + Loadout.MixAxN] * (Loadout.WideMin + Loadout.WidePerOf(it[TI.I_Mix + Loadout.MixAxN])) : 0;
            if (AxWeapon.On) most += 4;   // [rest-d] 武器 × 端子の流れも通す (AxRestD)   // 武器の技は 4 つまで (AxWeapon.Tables)
            if (it[TI.I_KitCount] > TI.KitMax || most > Fx.MaxItems) throw new Exception("持たせる組が持ち物の入れ物 (" + Fx.MaxItems + " 枠) に入らない: 最大 " + most + " 品");
            return it;
        }

        /// <summary>混ぜた組 (取りまとめ 2): "mix" = 出血・会心・毒・臨界・充電・シールド・汎用 (第 3 波) の 7 軸 (帯の順) から、 軸ごとに 0〜3 個を偏りなく (合わせて 21 品まで・並びも切り混ぜる)。
        /// 候補は軸ごとの区間 (I_Mix) に分けて並べる。 次の波の軸は区間を 1 つ足し、 Loadout.MixAxes を上げる (Fx.MaxItems を超えるなら St.fx を広げてから)。
        /// "mix+" = 6 軸のどれか 1 つの溜める組 (各軸の Pool の「軸+」の組・偏りなく) + その軸から 1〜2 個 + ほかの 5 軸から順に 0〜1 個ずつ。 量が多い所で働く品を、 軸を混ぜたまま通すため。</summary>
        static bool PoolMix(string mode, int[] it)
        {
            if (mode != "mix" && mode != "mix+" && mode != "mixw") return false;
            it[TI.I_Mode] = mode == "mix+" ? 3 : mode == "mixw" ? 4 : 2;   // mixw = 6 軸から 3〜5 個ずつ (18〜30 品・持ち物の入れ物の後ろの枠を通す)
            // 軸 (帯の順): 第 4 波で山札を足した = 端子の流れ (AxTerm.Mode ≠ 0) の時だけ。 基本の山札だけの組は山札の品を持たない (AxDeck.Tables の注・組の中身は第 3 波のまま)
            bool deck = AxTerm.Mode != 0;
            string[] kitOf = deck ? new[] { "bleed+", "crit+", "poison+", "heat+", "charge+", "shield+", "deck+kit", "role+", "generic+" } : new[] { "bleed+", "crit+", "poison+", "heat+", "charge+", "shield+", "role+", "generic+" };
            for (int a = 0; mode == "mix+" && a < kitOf.Length; a++)
            {
                // 各軸の溜める組は、 その軸の Pool を空の表に呼んで写す (組の中身を 2 か所で持たない)
                var tmp = new int[TI.I_Size];
                if (!AxBleed.Pool(kitOf[a], tmp) && !AxCrit.Pool(kitOf[a], tmp) && !AxPoison.Pool(kitOf[a], tmp) && !AxHeat.Pool(kitOf[a], tmp)
                    && !AxCharge.Pool(kitOf[a], tmp) && !AxShield.Pool(kitOf[a], tmp) && !AxDeck.Pool(kitOf[a], tmp) && !AxRole.Pool(kitOf[a], tmp) && !AxGeneric.Pool(kitOf[a], tmp)) throw new Exception("溜める組が無い: " + kitOf[a]);
                if (tmp[TI.I_KitCount] > Loadout.MixKitMax) throw new Exception("溜める組が混ぜた組の枠に入らない: " + kitOf[a]);
                it[TI.I_Mix + Loadout.MixKitN + a] = tmp[TI.I_KitCount];
                for (int k = 0; k < tmp[TI.I_KitCount]; k++) it[TI.I_Mix + Loadout.MixKit + a * Loadout.MixKitMax + k] = tmp[TI.I_Kit + k];
                ItemReg.Pool.Clear();   // 写すために呼んだ Pool の候補は数えない
            }
            int[] lo = deck ? new[] { Band.Bleed, Band.Crit, Band.Poison, Band.Heat, Band.Charge, Band.Shield, Band.Deck, Band.Role, Band.General } : new[] { Band.Bleed, Band.Crit, Band.Poison, Band.Heat, Band.Charge, Band.Shield, Band.Role, Band.General },
                hi = deck ? new[] { Band.Crit, Band.Poison, Band.Heat, Band.Charge, Band.Shield, Band.Deck, Band.Role, Band.Gold, Band.Weapon } : new[] { Band.Crit, Band.Poison, Band.Heat, Band.Charge, Band.Shield, Band.Deck, Band.Gold, Band.Weapon };
            if (lo.Length > Loadout.MixAxes || kitOf.Length != lo.Length) throw new Exception("混ぜた組の軸の数が Loadout.MixAxes を超えた");
            it[TI.I_Mix + Loadout.MixAxN] = lo.Length;
            for (int a = 0; a < lo.Length; a++)
            {
                it[TI.I_Mix + a] = it[TI.I_PoolCount];
                for (int c = lo[a]; c < hi[a]; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
                it[TI.I_Mix + Loadout.MixCnt + a] = it[TI.I_PoolCount] - it[TI.I_Mix + a];
            }
            return true;
        }

        static string Names(ulong m)
        {
            var l = new List<string>();
            for (int i = 0; i < 64; i++) if (((m >> i) & 1) != 0) l.Add(((ItemSystem.PassiveSkills.PassiveSkillTrigger)i).ToString());
            return "[" + string.Join(",", l) + "]";
        }


        static T0 Priv<T0>(Type t, string name) => (T0)t.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetValue(null);
        static object PrivConst(Type t, string name) => t.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();
        public static ulong Fnv(string s) => (ulong)typeof(GameRng).GetMethod("Fnv1a64", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { s });
        public static ulong RealMix(ulong a, ulong b) => (ulong)typeof(GameRng).GetMethod("Mix", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { a, b });

        public static void Build()
        {
            EnemyIds = EnemyTables.Select(EnemySet);
            EnemyStarts = EnemySet == "vesca1" ? 1 : EnemyIds.Length;   // 第 4 波: vesca1 = 4 段を必ず段 1 から通しで
            EnemyStarts = PairTables.Starts(EnemyStarts);   // [rest-a] 2 体戦 (--enemies pair) は組の数 (後ろ半分は 2 体目)
            var t = new int[TI.EnemyBase + TI.EnemyStride * EnemyIds.Length];
            var gm = GameManager.Instance; var run = gm.Run;
            var gather = typeof(GameManager).GetMethod("GatherPlayerCombatStats", BindingFlags.Instance | BindingFlags.NonPublic);
            var (dc, dm, cr, df, ft, str) = ((int, int, float, int[], DiceFaceParts.Tier[], bool))gather.Invoke(gm, null);
            if (RefHarness.DiceCount > 0) dc = RefHarness.DiceCount;   // 第 3 波 (役): 突き合わせだけの出目の数 (--dice・本物の側も同じ値)
            if (df == null || df.Length == 0 || df.Length > 8) throw new Exception("賽の面の数が想定外");
            t[TI.PlayerMaxHp] = run.playerMaxHP; t[TI.DiceCount] = dc; t[TI.FaceCount] = df.Length;
            if (dc > 3) throw new Exception("出目の数が想定外: " + dc);
            for (int i = 0; i < df.Length; i++)
            {
                t[TI.Faces + i] = df[i];
                // 端子の流れ (AxTerm.Turn) の役は 2 個そろいの 2〜8 の写しのまま (ゾロ目・〈極〉・連なりは本体の道の AxRole だけ・第 3 波)
                // [rest-c] 面 2〜5 の制限・[rest-d] 出目 2 つの制限を外した (賽 × 端子・武器 × 端子)
            }
            t[TI.AttackPower] = 2;   // 武器なし (CombatManager.StartCombatInternal の既定)
            if (!string.IsNullOrEmpty(run.equippedWeaponId)) throw new Exception("武器を持っている");
            t[TI.PlayerDefBase] = DefenseFormula.PlayerBaseDefense + MetaProgression.MetaBuffApplicator.GetArmorDefense();

            // 会心: PassiveSkillManager.ProcessDamage と同じ float の式 (品なし)
            float critAdd = cr + 0f + MetaProgression.MetaBuffApplicator.GetCritRatePctBonus();
            critAdd = Math.Max(0f, critAdd);
            critAdd *= 1f + Math.Max(0f, 0f);
            float rate = CombatContext.ResolveCritRate(critAdd);
            t[TI.CritThr] = (int)Math.Ceiling(rate * 16777216.0);
            CritRate = rate;
            t[TI.BotCritPBits] = (int)Bits(rate);   // BOT の critP (FillReadOut: 同じ足し算 → ResolveCritRate・本物の側の見張りが毎判断で照合する)
            if (EnemyHpLedger.ProbeMainMult != 1f || MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(1000) != 1000) throw new Exception("物差しか〈徒労〉が素通しでない");   // GameRng.Value = 上位 24 bit / 2^24 < rate ⇔ 上位 24 bit < ceil(rate × 2^24)
            float critMul = CritCore.EffectiveMul(MetaProgression.MetaBuffApplicator.GetCriticalMultiplier() + MetaProgression.MetaBuffApplicator.GetCritDamageBonus(), 0f, rate, false, false);
            t[TI.CritMulBits] = (int)Bits(critMul);
            for (int s = 0; s < 4; s++) t[TI.ParryThr + s] = (int)Math.Ceiling(LethalParry.AutoParryChance(s) * 16777216.0);
            for (int n = 0; n <= 8; n++) t[TI.DesperateBits + n] = (int)Bits(LethalParry.DesperateMul(n));
            var th = Escalation.Thresholds;
            for (int i = 0; i < 4; i++) t[TI.Thresholds + i] = th[i];
            if (MetaProgression.MetaDebuffApplicator.GetEscalationShift() != 0) throw new Exception("難易度 0 ではない (段階のずれ)");
            string[] cn = { "CurveStd", "CurveRush", "CurveGentle", "CurveStd" };
            for (int p = 0; p < 4; p++) { var c = Priv<float[]>(typeof(Escalation), cn[p]); for (int i = 0; i < 5; i++) t[TI.Curves + p * 5 + i] = (int)Bits(c[i]); }
            t[TI.SpikeBits] = (int)Bits(Escalation.SpikeMultiplier);
            // 役〈封じ・対〉: CombatManager.Turn の Mathf.RoundToInt(atk * (1f - roleAtkCut / 100f)) の係数 (roleAtkCut = nextTurnBuffs の値)
            int cutPct = (int)PrivConst(typeof(YachtRoleEffects), "CutPairPct");
            float roleAtkCut = cutPct;
            t[TI.RoleCutPct] = cutPct; t[TI.RoleCutBits] = (int)Bits(1f - roleAtkCut / 100f);
            // 役〈守り・対〉: ApplyRoleGuard の (1f - damageTakenCutPct / 100f)。 damageTakenCutPct = 100 - (100 - 0) * (100 - 40) / 100
            int guardPct = (int)PrivConst(typeof(YachtRoleEffects), "GuardPairPct");
            int cutTaken = 100 - (100 - 0) * (100 - guardPct) / 100;
            t[TI.RoleGuardPct] = cutTaken; t[TI.RoleGuardBits] = (int)Bits(1f - cutTaken / 100f);
            // 役〈攻め・対〉: ctx.outgoingDamageMultiplier += 0.40f の「足す量」(取りまとめ 1 から・カーネルは与ダメの池 St.outPool へ足す → ApplyWinDamageModifiers の outMul = 池 + hitOutgoingPct(0) / 100f)
            t[TI.RoleOutMulBits] = (int)Bits((float)PrivConst(typeof(YachtRoleEffects), "AttackMulPair"));
            t[TI.PursuitBits] = (int)Bits((float)PrivConst(typeof(YachtRoleEffects), "PursuitPair"));
            t[TI.BerserkMulBits] = (int)Bits(ItemSystem.PassiveSkills.Effects.Berserk.EnemyDamageTakenMult);
            t[TI.OneBits] = (int)Bits(1f);
            for (int c = 0; c < 16; c++)
            {
                if (c >= TerminalCards.All.Count) break;
                var d = TerminalCards.All[c];
                t[TI.CardKind + c] = (int)d.kind; t[TI.CardCap + c] = d.capacity;
            }
            var deck = TerminalCards.StartingDeck();
            t[TI.StartDeckCount] = deck.Count;
            for (int i = 0; i < deck.Count; i++)
            {
                var d = TerminalCards.Get(deck[i]);
                if (!d.basic || d.permanent || d.disposable || d.cond != TerminalCond.None || d.chargeCost != 0) throw new Exception("基本でない札: " + deck[i]);
                t[TI.StartDeck + i] = CardCode(deck[i]);
            }
            t[TI.EnemyCount] = EnemyIds.Length;
            t[TI.EnemyStarts] = EnemyStarts;
            PairTables.Fill(t);   // [rest-a] T[126] = 2 体戦の組の数
            t[TI.DecreeThr] = (int)Math.Ceiling((1f / 13f) * 16777216.0);   // GameRng.Value(…) < 1f/13f ⇔ 上位 24 bit < ceil
            t[TI.IntimAdd] = Math.Max(0, BossParams.ParamInt("", BossParam.IntimidateThreat));   // ボスでない敵の bossId は ""
            var k = new List<ulong> { Fnv("combat.dieFace"), Fnv("terminal.shuffle"), Fnv("PassiveSkillManager.2"), Fnv("combat.parry"), Fnv("enemy.decree13") };
            k.AddRange(VescaTables.Keys());   // 第 4 波 (ヴェスカ): 5〜10
            k.Add(Fnv("combat.rerollFace"));   // 第 4 波 (振り直し): 11
            while (k.Count < TI.K_EnemyAtk) k.Add(0);
            string[] profs = { Escalation.ProfileStd, Escalation.ProfileRush, Escalation.ProfileGentle, Escalation.ProfileSpike };
            var gaugeTab = new List<int>();
            for (int ei = 0; ei < EnemyIds.Length; ei++)
            {
                var e = BossParams.Apply(RefHarness.Enemy(EnemyIds[ei]));   // StartCombat と同じ前処理 (深さ 3 のボスの大技・署名ダイス)
                int b = TI.EnemyBase + ei * TI.EnemyStride;
                if (!EnemyTables.Portable(RefHarness.Enemy(EnemyIds[ei]))) throw new Exception("移していない敵の作り: " + e.id);
                t[b + TI.E_MaxHp] = e.maxHP; t[b + TI.E_Base] = e.EffectiveBaseAttack;
                t[b + TI.E_RollHi] = e.attackRollMax; t[b + TI.E_RollLo] = Math.Min(Math.Max(0, e.attackRollMin), e.attackRollMax);
                t[b + TI.E_Def] = Math.Max(0, e.defense); t[b + TI.E_Pen] = GameHooks.EnemyArmorPen(e.id, e.armorPen);
                t[b + TI.E_GuardPeriod] = e.guardPeriod; t[b + TI.E_GuardDef] = Math.Max(0, e.guardDefense);
                t[b + TI.E_GuardMulBits] = (int)Bits(e.guardAttackMul > 0f ? e.guardAttackMul : 1f);
                t[b + TI.E_OpenTurns] = e.openingTurns; t[b + TI.E_OpenMulBits] = (int)Bits(e.openingAttackMul > 0f ? e.openingAttackMul : 1f);
                // 整数の式の案 (mode 1) の % = patches の Escalation.Pct と同じ Mathf.RoundToInt(f * 100f)
                t[b + TI.E_GuardPct] = UnityEngine.Mathf.RoundToInt((e.guardAttackMul > 0f ? e.guardAttackMul : 1f) * 100f);
                t[b + TI.E_OpenPct] = UnityEngine.Mathf.RoundToInt((e.openingAttackMul > 0f ? e.openingAttackMul : 1f) * 100f);
                t[b + TI.E_Profile] = Array.IndexOf(profs, e.EffectiveEscalationProfile);
                if (t[b + TI.E_Profile] < 0) throw new Exception("段階の型が想定外: " + e.EffectiveEscalationProfile);
                t[b + TI.E_Flags] = EnemyTables.Flags(e);   // 第 2 波・敵のパッシブ (移していないパッシブで止まる)
                t[b + TI.E_Flags2] = BossIds.IsBoss(e.id) ? 1 : 0;   // ボス (EnemyFx の eBoss)
                BossTables.Fill(t, b, e, gaugeTab, 0);   // 第 3 波 (ボス): 満タンの表の位置は下で T の後ろへ足してからずらす
                VescaTables.Fill(t, b, e, EnemyIds);     // 第 4 波 (ヴェスカ): 段・次の段・パッシブの定数
                k.Add(Fnv("enemy.atkRoll." + e.id));
            }
            // 第 3 波 (ボス): 混乱ゲージの満タンの表を T の後ろへ (E_GaugeTab = 表の中の位置)
            {
                int gb = t.Length;
                for (int ei = 0; ei < EnemyIds.Length; ei++) t[TI.EnemyBase + ei * TI.EnemyStride + TI.E_GaugeTab] += gb;
                var tg = new int[t.Length + gaugeTab.Count];
                Array.Copy(t, tg, t.Length); gaugeTab.CopyTo(tg, t.Length); t = tg;
                float mf = 0f; foreach (int f0 in df) mf += f0; mf /= df.Length;   // BuildOptimalTurnState の downGaugePerTurn = mf × k
                t[TI.DownPerTurnBits] = (int)Bits(mf);   // 面の平均だけ (× 出目の数は GPU が戦闘の s.nd で掛ける: 武器で出目の数が変わる・まとめ 3)
                t[TI.BossSin] = Math.Min(2, run.totalBattles / 8);
                t[TI.DownMulBits] = (int)Bits(BossDown.TakenMulCard);
            }
            // 第 4 波 (ヴェスカ): 遺物の表 (本物の apply を起動時に呼んで形を確かめた値)・賽の最小の面 (〈落雷の避雷針〉)
            {
                var rt = VescaTables.RelicTable();
                t[TI.VRelic] = t.Length;
                var tv = new int[t.Length + rt.Length];
                Array.Copy(t, tv, t.Length); rt.CopyTo(tv, t.Length); t = tv;
                int mn = df[0]; foreach (int f0 in df) if (f0 < mn) mn = f0;
                t[TI.VMinFace] = mn;
            }
            // ── 段取り 3: BOT (Super) の配線の効用の定数。 本物の AutoRunner の関数・欄をリフレクションで読む ──
            RefSuper.Init();
            var ar = RefSuper.Runner; var art = typeof(AutoTest.AutoRunner); const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            t[TI.LedgerShareBits] = (int)Bits(ar.v3.ledgerFutureShare); t[TI.ChargeMulBits] = (int)Bits(ar.v3.chargeMul);
            if (!ar.v3.hpLedger || !ar.v3.ledgerContinuous || ar.v3.mainCorr || ar.v3.oldNoAttackBaseDmg || !ar.ReadOutgoingMultEffective) throw new Exception("移した効用の式と違う v3 の設定");
            { float sf = 0f; foreach (int f0 in df) sf += f0; t[TI.AvgFaceBits] = (int)Bits(sf / df.Length); }   // BuildOptimalTurnState の avgFace と同じ式
            t[TI.BotChargeCap] = CombatManager.ChargeMax;
            var weights = art.GetMethod("TerminalWeights", P); var build = art.GetMethod("BuildAtkGrowth", P);
            var playFrom = typeof(AutoTest.AutoRunner).Assembly.GetType("AutoTest.BossPlaybook").GetMethod("From", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var ag = new List<int>();
            // 見張り: 詰め方 (TI.AGLo / AGHi) の前提 = 段階は最後のしきい値の次のターンから変わらない・〈山場〉のターンはその前・atkGrowth の長さ
            if (Escalation.Thresholds[Escalation.Thresholds.Length - 1] + 1 > TI.AGHi || Escalation.SpikeTurn >= TI.AGHi || -TI.AGLo != TI.AGLen - 3)
                throw new Exception("atkGrowth の遅れの詰め方 (AGLo / AGHi) の前提が崩れた");
            var dctxOf = new Dictionary<int, CombatContext>();
            int rwGroups = (CxTables.Bridge && !MapWorker) || AxDieTables.KindOf(AxDieTables.Die) == AxDie.K_Rewind ? AxDie.RwGroups : 1;   // [rest-c] 逆巻きの賽: 段階の戻し 0〜4 の組を外側に (本物の BuildAtkGrowth を StageOffset = 組で呼ぶ)
            for (int ko = 0; ko < rwGroups; ko++)
            {
            Escalation.StageOffset = ko;   // [rest-c]
            for (int kd = 0; kd < TI.AGDelays; kd++)
            {
                for (int ei = 0; ei < EnemyIds.Length; ei++)
                {
                    var e = RefHarness.Enemy(EnemyIds[ei]);
                    var play = playFrom.Invoke(null, new object[] { e });
                    for (int turn = 0; turn <= TI.TurnCap; turn++)
                    {
                        // 組 k の盤面: 遅れ d = 起点のターン − (k + AGLo)。 本物の BOT は戦闘の ctx (CoolantDelayKey) を渡す。 遅れ 0 は null (EnemyArmorModel.From が ctx から読むのは貫通 0・防御 (捨てる値) だけ)。
                        //   d < 0 の組は引かれない (遅れは負にならない) ので遅れ 0 で埋める
                        int dl = turn - (kd + TI.AGLo); if (dl < 0) dl = 0;
                        CombatContext dctx = null;
                        if (dl > 0 && !dctxOf.TryGetValue(dl, out dctx)) { dctx = new CombatContext(100); dctx.accumulatedValues[CombatManager.CoolantDelayKey] = dl; dctxOf[dl] = dctx; }
                        if (kd == 0 && ko == 0)   // [rest-c] ko
                        {
                            var wa = new object[] { play, turn, 1f, 0f, 0f, 0f };
                            weights.Invoke(ar, wa);
                            if (ei == 0 && turn == 0) t[TI.WChgBits] = (int)Bits((float)wa[5]);
                            else if ((int)Bits((float)wa[5]) != t[TI.WChgBits]) throw new Exception("充電の重みがターン・敵で変わる: " + e.id + " T" + turn);
                        }
                        var g = turn == 0 ? new float[TI.AGLen] : (float[])build.Invoke(ar, new object[] { e, dctx, turn });
                        if (g.Length != TI.AGLen) throw new Exception("atkGrowth の長さが想定外");
                        foreach (float x in g) ag.Add((int)Bits(x));
                    }
                }
            }
            }   // [rest-c] ko
            Escalation.StageOffset = 0;   // [rest-c]
            t[TI.AGOffset] = t.Length;
            var tt = new int[t.Length + ag.Count];
            Array.Copy(t, tt, t.Length); ag.CopyTo(tt, t.Length); t = tt;
            // ── 段取り 4a: 品の表 ──
            t[TI.BotBleedDmgBits] = (int)Bits((float)PrivConst(art, "DeckBleedDmg"));
            var items = BuildItems();
            BossTables.Check(items);   // 第 3 波: ボスの規則の口が既定のまま・OnHeavyCanceled を聞く品なし
            VescaTables.Check();       // 第 4 波: ヴェスカのパッシブの出来事・移していない組 (端子の流れ・武器)
            t[TI.VClock] = ItemReg.Code.TryGetValue(ItemIds.VescaClock, out int vclock) ? vclock : 0;   // 第 4 波: 〈止まらない時計〉(旗だけの品・ResetBossDown が読む)
            // (第 3 波: 端子の流れも SimKernel.Turn を通すので、 敵 45 種と秘宝を同じ口で回せる。 移していない敵の作りは EnemyTables.Portable の見張り)
            t[TI.ItemBase] = t.Length;
            tt = new int[t.Length + items.Length];
            Array.Copy(t, tt, t.Length); items.CopyTo(tt, t.Length); t = tt;
            // ── 端子の流れ: 端子の表 ──
            var term = AxTerm.Table();
            t[TI.TermBase] = t.Length;
            tt = new int[t.Length + term.Length];
            Array.Copy(t, tt, t.Length); term.CopyTo(tt, t.Length); t = tt;
            t[TI.DbgStride] = AxTerm.Mode != 0 ? AxTerm.MaxCand : SuperWire.Lanes;   // 候補の数: 基本の札だけ = 31 まで・端子の流れ = (場 15 + 1)^出目
            t[TI.DbgTurns] = AxTerm.Mode != 0 ? 64 : SimKernel.MaxTrace;
            if (deck.Count > TerminalCards.HandSize) throw new Exception("初めの山札が手札より多い: 基本の道 (SimKernel.Turn の term = false) は手札の枚数だけ引く");   // 手札 +N (Rw.DrawNext) は第 3 波で端子の流れ (AxTerm.Draw) へ移した。 基本の道は山札 = 手札なので引く物が無い
            t[TI.RerollOn] = AxReroll.Tables(run);   // 第 4 波: 振り直しの方策の前提 (見張り)
            t[RestB.TIdx] = RestBTables.TableValue();   // [rest-b]
            t = CxTables.Append(t, dm);   // 表の一番後ろ (最後の要素 = 区間の先頭)   // [F-cx]
            T = t; K = k.ToArray();
            if (!CxTables.Bridge)
                File.WriteAllText(Path.Combine(Program.Work, "tables.txt"),
                    "T=" + string.Join(",", T) + "\nK=" + string.Join(",", K) + "\n");
        }
    }
}
