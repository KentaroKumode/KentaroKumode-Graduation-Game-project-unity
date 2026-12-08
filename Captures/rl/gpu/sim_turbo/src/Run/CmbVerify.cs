// [F-cmb] ランの中の戦闘の突き合わせ (本物の記録の戦闘の頭の行 → GPU の戦闘 → Combat > CombatEnd の行と比べる)。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace GpuSim
{
    public static class CmbVerify
    {
        public static Dictionary<string, string> Tag(string t)
        {
            var d = new Dictionary<string, string>();
            foreach (var kv in t.Split(';')) { int e = kv.IndexOf('='); if (e > 0) d[kv.Substring(0, e)] = kv.Substring(e + 1); }
            return d;
        }

        /// <summary>戦闘の頭の行と、 その次の CombatEnd の行の組 (ラン, 頭の行の番号, 終わりの行の番号)。</summary>
        public static List<(RunRef.Run run, int a, int b)> Pairs(List<RunRef.Run> runs)
        {
            var l = new List<(RunRef.Run, int, int)>();
            foreach (var r in runs)
                for (int k = 0; k + 1 < r.rows.Count / RunRef.Run.RowW; k++)
                    if (r.rows[k * RunRef.Run.RowW + 1] == (int)GameLoop.GameManager.GamePhase.Combat && r.rows[(k + 1) * RunRef.Run.RowW + 1] == RunRef.CombatEndPhase)
                        l.Add((r, k, k + 1));
            return l;
        }

        static void Inc(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int v) ? v + 1 : 1;

        /// <summary>--cmb-scan file: 戦闘の頭の状態の分布 (何を移せば何割が通るか)。</summary>
        public static int Scan(string file)
        {
            RunTables.Build();
            var runs = RunRef.Load(file, out _); RunRef.LoadFull(file + ".full", runs);
            var ps = Pairs(runs);
            var cats = new Dictionary<string, Dictionary<string, int>>();
            void C(string cat, string k) { if (!cats.TryGetValue(cat, out var d)) cats[cat] = d = new Dictionary<string, int>(); Inc(d, k); }
            foreach (var (r, a, b) in ps)
            {
                var s = r.snaps[a]; var tg = Tag(r.tags[a]);
                C("weapon", (s.equippedWeaponId > 0 ? RunTables.NameByItemId[s.equippedWeaponId] : "-") + "+" + s.weaponPlus);
                C("die", s.equippedDiceId > 0 ? RunTables.NameByDieId[s.equippedDiceId] : "-");
                C("dc/faces", tg["dc"] + "/" + tg["faces"]);
                C("nfx", (s.nfx / 5 * 5).ToString());
                int nb = 0; for (int i = 0; i < s.deckCount; i++) { var d = CombatSystem.TerminalCards.Get(RunTables.NameByTermId[RunStOps.GetDeck(ref s, i)]); if (!d.basic) nb++; }
                C("nonbasic", nb == 0 ? "0" : "1+"); C("deckCount", s.deckCount.ToString());
                for (int c = 0; c < RunStOps.MaxCons; c++) if (RunStOps.GetCons(ref s, c) > 0) C("cons", RunTables.NameByConsId[c]);
                C("enemy2", tg["enemy2"] == "" ? "-" : "pair"); C("storm", tg["storm"] + "/" + tg["in"]); C("flee", tg["flee"]);
                C("pending", $"sh={tg["sh"]} dm={tg["dm"]} arm={tg["arm"]} rk={tg["rk"]} eb={tg["eb"]}");
                C("timed", (s.tBuff0 | s.tBuff1) != 0 || (s.tDebuff0 | s.tDebuff1) != 0 ? "yes" : "no");
                C("gateFlaws", s.gateFlaws.ToString()); C("opener", tg["opener"]); C("seal", tg["seal"]);
                C("prevPhase", ((GameLoop.GameManager.GamePhase)r.rows[a * RunRef.Run.RowW]).ToString());
            }
            Console.WriteLine($"戦闘 {ps.Count}");
            foreach (var kv in cats) Console.WriteLine($"[{kv.Key}] " + string.Join("  ", kv.Value.OrderByDescending(x => x.Value).Take(40).Select(x => $"{x.Key}={x.Value}")));
            return 0;
        }
            // ─────────────── 突き合わせ (--verify-run-combat file [max]) ───────────────
        public static int[] B;

        /// <summary>つなぎの表 B (CombatBridge.B_*)。 RunTables の番号 → GPU の番号。</summary>
        public static int[] BuildB()
        {
            int nI = RunTables.NameByItemId.Length - 1, nT = RunTables.NameByTermId.Length, nC = RunTables.NameByConsId.Length;
            var b = new List<int>(new int[CombatBridge.B_Size]);
            b[CombatBridge.B_N] = nI; b[CombatBridge.B_NTerm] = nT; b[CombatBridge.B_NCons] = nC;
            b[CombatBridge.B_Item] = b.Count;
            b.Add(-1);
            for (int i = 1; i <= nI; i++)
            {
                // RunPassiveSync.RefreshFromRun: 武器 (装備の枠から)・効果の無い品・名前付き固有パッシブ (PassiveItemManager) は所持の並びに入れない
                var nm = RunTables.NameByItemId[i]; var data = nm != null ? ItemSystem.ItemDatabase.Instance.GetItem(nm) : null;
                int v = -1;
                if (data == null) v = -1;
                else if (data.category == ItemSystem.ItemCategory.Weapon) v = 0;
                else if (ItemSystem.PassiveItems.PassiveItemRegistry.Get(nm) != null && nm != ItemReg.Id[AxGold.Wax]) v = -3;
                else if (ItemReg.Code.TryGetValue(nm, out int c) && c < Band.Weapon) v = c;   // 旗の品 (〈毒見役の小匙〉ほか・効果クラスなし) も GPU は持ち物に入れる (聞く出来事が無いので並びは効かない)
                else if (data.passiveSkills == null || data.passiveSkills.Count == 0) v = 0;
                b.Add(v);
            }
            b[CombatBridge.B_Wpn] = b.Count;
            b.Add(0);
            for (int i = 1; i <= nI; i++) { int w = AxWeapon.Ids.IndexOf(RunTables.NameByItemId[i]); b.Add(w > 0 ? w : -1); }
            b[CombatBridge.B_Term] = b.Count;
            for (int i = 0; i < nT; i++) { int g = CombatSystem.TerminalCards.All.FindIndex(d => d.id == RunTables.NameByTermId[i]); b.Add(g); }
            b[CombatBridge.B_WCrit] = b.Count;
            for (int i = 0; i <= nI; i++)
            {
                var w = i == 0 ? null : ItemSystem.ItemDatabase.Instance.GetItem(RunTables.NameByItemId[i]);
                float basePct = w != null && w.hasWeaponStats ? w.critRatePct : 5f;
                float plusPct = basePct + (w != null && w.hasWeaponStats && w.family == GameLoop.ItemIds.FamilyDagger ? 5f : 0f);
                b.Add(BitConverter.SingleToInt32Bits(basePct));
                b.Add(BitConverter.SingleToInt32Bits(plusPct));
            }
            b[CombatBridge.B_Cons] = b.Count;
            var notInCombat = new[] { "囮罠", "古い手紙" };   // BOT が戦闘の中で使わない (RunRef の「戦闘の中で減った消耗品」に出ない)
            for (int c = 0; c < nC; c++) { var nm = RunTables.NameByConsId[c]; int k = Array.IndexOf(RestBTables.ConsIds, nm); b.Add(k >= 0 ? k : Array.IndexOf(notInCombat, nm) >= 0 ? -1 : -2); }
            b[CombatBridge.B_Die] = b.Count;   // [F-cmb2] 賽 (RunTables の賽の番号ごと 3 語)
            {
                var tf = string.Join(",", Enumerable.Range(0, SimTables.T[TI.FaceCount]).Select(i => SimTables.T[TI.Faces + i]));
                for (int d = 0; d < RunTables.NameByDieId.Length; d++)
                {
                    string id = RunTables.NameByDieId[d]; var f = GameLoop.EquippedDie.FacesOf(id);
                    // [F-run] 戦闘の中の効果が St.dieK だけで決まる賽はランの中でも移す (CombatBridge.Init が dieK を差し替える)。
                    //   止める (−1): 逆巻き (atkGrowth の表の組)・時計 (端子の流れの常設)・墓標 (砕けるとランの賽が替わる)・古銭と拾い物 (戦闘の中のゴールド)・連なり (AxRole の表)
                    bool known = typeof(GameLoop.DieIds).GetFields().Any(x => (string)x.GetRawConstantValue() == id);
                    int kind = AxDieTables.KindOf(id);
                    bool ok = !known || kind >= 0;   // 全 20 種の賽すべて有効化 (古銭・拾い物・連なり・逆巻き・時計・呪物・墓標を含む)
                    bool facesOk = f.Length > 0 && f.Length <= 8 && f.All(v => v >= 0 && v < 256);
                    int n = !ok ? -1 : string.Join(",", f) == tf ? 0 : facesOk ? f.Length : -1;
                    ulong pk = 0; if (n > 0) for (int i = 0; i < n; i++) pk |= (ulong)f[i] << (8 * i);
                    b.Add(n < 0 ? -1 : n | (kind << 8)); b.Add((int)(uint)pk); b.Add((int)(uint)(pk >> 32));
                    Console.WriteLine($"[cmb2] 賽 {d} {id} 面 {string.Join(",", f)} → {n}");
                }
            }
            b[CombatBridge.B_StartDie] = Array.IndexOf(RunTables.NameByDieId, GameLoop.DieIds.Starting);   // [まとめ 9]
            if (b[CombatBridge.B_StartDie] < 0) throw new Exception("最初の賽が賽の表に無い");
            if (string.Join(",", GameLoop.EquippedDie.FacesOf(GameLoop.DieIds.Gravestone)) != string.Join(",", GameLoop.EquippedDie.FacesOf(GameLoop.DieIds.Starting))) throw new Exception("墓標の賽と最初の賽の面が違う (砕けた後の面の入れ替えは移していない)");
            b[CombatBridge.B_Timed] = b.Count;   // [F-cmb2] 時限の効果 (バフ 16・デバフ 16)
            for (int q = 0; q < 32; q++)
            {
                var names = q < 16 ? RunTables.BuffIdByName : RunTables.DebuffIdByName; string nm = null;
                foreach (var kv in names) if (kv.Value == (q & 15)) nm = kv.Key;
                int v = 0;
                if (nm != null)
                {
                    var ef = EventSystem.TimedEffects.TimedEffectRegistry.Get(nm);
                    int k = Array.FindIndex(CxTables.Ids, e => e.id == nm);
                    if (k >= 0) { if (CxTables.Ids[k].buff != (q < 16)) throw new Exception("時限の効果の表が逆: " + nm); v = 1 << k; }
                    else if (nm == EventSystem.TimedEffects.TimedDebuffRule.HelplessName) { if (q < 16) throw new Exception("〈無力感〉がバフの表"); v = CxFx.BHelpless; }
                    else if (ef != null && nm != "芽吹きの祈り" && nm != EventSystem.TimedEffects.BattleBoonRule.InsightName) v = -1;   // 〈獣の絆〉ほか = 移していない
                    var tg = ef?.Trigger;
                    if (v >= 0 && ef != null && (tg == EventSystem.TimedEffects.TimedEffectTrigger.CombatStart || tg == EventSystem.TimedEffects.TimedEffectTrigger.CombatEnd
                        || tg == EventSystem.TimedEffects.TimedEffectTrigger.OnRoll || tg == EventSystem.TimedEffects.TimedEffectTrigger.OnTurnEnd)) v |= CombatBridge.TDec;
                    if (nm == "芽吹きの祈り") { if (q >= 16) throw new Exception("〈芽吹きの祈り〉がデバフの表"); v |= CombatBridge.TSprout; }
                }
                b.Add(v);
                if (nm != null) Console.WriteLine($"[cmb2] 時限 {(q < 16 ? "バフ" : "デバフ")} {q & 15} {nm} = {v} ({EventSystem.TimedEffects.TimedEffectRegistry.Get(nm)?.Trigger})");
            }
            for (int k = 0; k < 16; k++) b[CombatBridge.B_ConsBack + k] = k < RestBTables.ConsIds.Length && RunTables.ConsIdByName.TryGetValue(RestBTables.ConsIds[k], out int ci) ? ci : -1;
            return b.ToArray();
        }

        /// <summary>本物の側の表の作り (SimTables.Build の起動ごとの持たせ方を「ランの全部」にする)。</summary>
        public static void BuildTables()
        {
            var ids = EnemyTables.Select("all").Concat(VescaTables.Ids).Concat(new[] { GameLoop.BossIds.Layer5Hidden }).Distinct().ToArray();
            EnemyTables.AllowNoDice = true; ids = ids.Concat(new[] { GameLoop.BossIds.FarmBoss }).Distinct().ToArray();   // [F-cmb2] 層 0 のボス (出目なし・攻撃 = 基礎攻撃)
            ids = ids.Concat(PursuerIds()).ToArray();   // [F-cmb2] 追跡者 (BuildPursuerEnemy の写し = 担当 cx の CxPursuer.Build)
            SimTables.EnemySet = string.Join(",", ids);
            AxWeapon.WeaponSet = "all";
            AxTerm.Mode = 1;
            RestBTables.ConsMode = 1;
            SimTables.Diag = false;
            RefHarness.Super = Gpu.Super = true;
            if (Environment.GetEnvironmentVariable("GPUSIM_BOARD") != "empty")   // [F-cmb2] 本番のワーカーと同じ盤 (RunRef.MakeRunner の Balanced = 標準の完成盤) で表を作る (防御・与ダメ %・攻撃端子調律・ラストスタンドは起動時の getter)
            {
                GameLoop.GameHooks.MetaPersistenceDisabled = true;
                var mgr = MetaProgression.MetaProgressManager.Instance; mgr.ResetAll();
                AutoTest.MetaAllocationPresets.ApplyLoadout(AutoTest.MetaLoadout.FromLegacy(AutoTest.MetaAllocationPresets.Ranks(AutoTest.MetaAllocationPresets.Preset.Balanced)), "gpu_cmb2");
                GameLoop.RunSpec.Current.noMetaBuffs = false;
                CxTables.MetaCheck();
                Console.WriteLine("[cmb2] 整備盤: " + MetaProgression.MetaBuffApplicator.Describe());
            }
            CxTables.Bridge = true;   // [F-cmb2] St.cx はつなぎが入れる (CxFx.Begin が捨てない)
            AxDieTables.Args(new string[0], GameLoop.GameManager.Instance.Run);   // 既定の賽 (Program と同じ順)
            bool logWas = UnityEngine.Debug.unityLogger.logEnabled; UnityEngine.Debug.unityLogger.logEnabled = true;   // [F-cmb2] 〈風替わりの羽根〉の SwapHand はログの文字列の中 (T_SwapLive)。 ランの BOT (AutoRunner.suppressLogsDuringBatch) は logEnabled = true・filter = Error なので効く
            SimTables.Build();
            UnityEngine.Debug.unityLogger.logEnabled = logWas;
            SimTables.K = SimTables.K.Concat(SimTables.EnemyIds.Select(id => SimTables.Fnv("enemy.atkRoll." + RefHarness.Enemy(id).id + "#2"))).ToArray();   // [F-cmb2] 敵の id (追跡者の表の鍵でなく)   // 同じ敵の 2 体戦の 2 体目の鍵 (CmbBridge の sKeyOff)
            RunTables.Build();
            EventTables.Build();   // [F-cmb2] 時限の効果の番号 (記録と同じ順・RunRef.Record)
            B = BuildB();
        }

        /// <summary>[F-cmb2] 追跡者の敵 = 精鋭の写し × 性質 (BuildPursuerEnemy の作り変え・GameManager.FreeMap.cs:399-447 と同じ式)。 写しの元は戦闘の頭の付け札の enemy= (Clone は id を変えない) から読む
        /// (PickEnemyForNode の選びは地図の状態に依る = 表で決めない)。 キー "追跡者:<元の id>:<性質>"・〈猟犬使い〉の猟犬はキー + ":2"。 〈群れ呼び〉の手下は通常の敵の写し (付け札の enemy2 = 表の敵)。</summary>
        public static readonly string[] PursuerProfiles = { "summoner", "hound", "sprinter", "brute" };
        public static string PursuerKey(string template, int profile1) => $"追跡者:{template}:{PursuerProfiles[profile1 - 1]}";
        static List<string> PursuerIds()
        {
            const System.Reflection.BindingFlags NP = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var built = (Dictionary<string, CombatSystem.EnemyData>)typeof(CxPursuer).GetField("_built", NP).GetValue(null);
            var fightOf = typeof(GameLoop.GameManager).GetMethod("PursuerFightOf", NP);
            bool Has(CombatSystem.EnemyData e, string id) => e.passiveSkills != null && e.passiveSkills.Exists(p => p != null && p.internalName == id);
            var l = new List<string>();
            foreach (var tid in CombatSystem.EnemyDatabase.AllIds())
            {
                var template = CombatSystem.EnemyDatabase.Get(tid);
                if (template == null || !template.elite || GameLoop.BossIds.IsBoss(tid)) continue;
                for (int p = 1; p <= PursuerProfiles.Length; p++)
                {
                    object f = fightOf.Invoke(null, new object[] { PursuerProfiles[p - 1] });
                    T0 F<T0>(string n) => (T0)f.GetType().GetField(n).GetValue(f);
                    float hpMul = F<float>("hpMul"), atkMul = F<float>("atkMul");
                    if (GameLoop.GameHooks.PursuerAtkMulOverride > 0f) atkMul = GameLoop.GameHooks.PursuerAtkMulOverride;
                    hpMul += GameLoop.GameHooks.PursuerHpAdd;
                    var e = template.Clone();
                    e.maxHP = Math.Max(1, UnityEngine.Mathf.RoundToInt(e.maxHP * hpMul));
                    if (atkMul != 1f)
                    {
                        e.baseAttack = Math.Max(1, UnityEngine.Mathf.RoundToInt(e.EffectiveBaseAttack * atkMul));
                        if (e.attackRollMax > 0) e.attackRollMax = Math.Max(e.attackRollMin, UnityEngine.Mathf.RoundToInt(e.attackRollMax * atkMul));
                    }
                    if (F<int>("openingTurns") > 0) { e.openingTurns = F<int>("openingTurns"); e.openingAttackMul = F<float>("openingMul"); }
                    if (F<int>("minDefense") > 0) e.defense = Math.Max(e.defense, F<int>("minDefense"));
                    if (F<bool>("stackingArmor") && !Has(e, "StackingArmor"))
                    {
                        if (e.passiveSkills == null) e.passiveSkills = new List<CombatSystem.EnemyPassiveEntry>();
                        e.passiveSkills.Insert(0, new CombatSystem.EnemyPassiveEntry { internalName = "StackingArmor", skillName = "積み上がる装甲", description = "" });
                    }
                    if (!EnemyTables.Portable(e)) continue;
                    string k = PursuerKey(tid, p); built[k] = e; l.Add(k);
                    if (F<bool>("hound") && !F<bool>("floorCompanion"))
                    {
                        var h = template.Clone();
                        h.maxHP = Math.Max(1, UnityEngine.Mathf.RoundToInt(e.maxHP * F<float>("houndHp")));
                        h.baseAttack = Math.Max(1, UnityEngine.Mathf.RoundToInt(h.EffectiveBaseAttack * F<float>("houndAtk")));
                        if (h.attackRollMax > 0) h.attackRollMax = Math.Max(h.attackRollMin, UnityEngine.Mathf.RoundToInt(h.attackRollMax * F<float>("houndAtk")));
                        h.defense = 0; h.guardPeriod = 0; h.heavyPeriod = 0; h.passiveSkills = new List<CombatSystem.EnemyPassiveEntry>();
                        if (EnemyTables.Portable(h)) { built[k + ":2"] = h; l.Add(k + ":2"); }
                    }
                }
            }
            Console.WriteLine($"[cmb2] 追跡者の敵 {l.Count}");
            return l;
        }

        public static int Run(string file, int max)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            RefHarness.Init(Path.Combine(Program.Work, "cmbref.log"));
            BuildTables();
            Console.WriteLine($"[cmb] 表 {sw.Elapsed.TotalSeconds:F1} 秒・敵 {SimTables.EnemyIds.Length}・T {SimTables.T.Length}・B {B.Length}");
            var runs = new List<RunRef.Run>();
            foreach (var f1 in file.Split(','))   // [F-cmb2] 並べて取った記録を , でつなぐ
            { var rr = RunRef.Load(f1, out _); RunRef.LoadFull(f1 + ".full", rr); runs.AddRange(rr); }
            var ps = Pairs(runs); if (max > 0 && ps.Count > max) ps = ps.GetRange(0, max);
            int n = ps.Count;
            var input = new RunSt[n]; var preHpDiff = new Dictionary<string, int>();
            var stopCpu = new int[n];
            var enemyIdx = new Dictionary<string, int>(); for (int i = 0; i < SimTables.EnemyIds.Length; i++) enemyIdx[SimTables.EnemyIds[i]] = i;
            for (int i = 0; i < n; i++)
            {
                var (r, a, _) = ps[i];
                var s = r.snaps[a]; var tg = Tag(r.tags[a]);
                if (s.cmb.preValid == 0) throw new Exception("戦闘の頭の前の値が無い記録 (自分の写しで取り直す)");
                s.carriedShield = s.cmb.preCarriedShield; s.pendingConsShield = s.cmb.prePendingShield; s.pendingConsShieldTurns = s.cmb.prePendingShieldTurns;
                s.pendingConsDmgMultPct = s.cmb.prePendingDmgPct; s.pendingConsDmgMultTurns = s.cmb.prePendingDmgTurns; s.pendingStarterFlags = s.cmb.prePendingStarter;
                s.pendingRinkaiCarryover = s.cmb.preRinkai; s.layerNormalFights = s.cmb.preLayerNormalFights; s.cmb.combatSeq = s.cmb.preCombatSeq;
                if (s.php != s.cmb.prePhp || s.pmax != s.cmb.prePmax) Inc(preHpDiff, $"{s.php - s.cmb.prePhp}/{s.pmax - s.cmb.prePmax}");
                s.php = s.cmb.prePhp; s.pmax = s.cmb.prePmax;
                s.cmb.cShuffle = s.cmb.preShuffle; s.cmb.cCrit = s.cmb.preCrit; s.cmb.cDecree = s.cmb.preDecree; s.cmb.cStop = s.cmb.preStop;
                s.cmb.runIndex = r.index;   // [F-cmb2]
                s.tBuff0 = s.cmb.preTBuff0; s.tBuff1 = s.cmb.preTBuff1; s.tDebuff0 = s.cmb.preTDebuff0; s.tDebuff1 = s.cmb.preTDebuff1;   // [F-cmb2] OnCombatStart の消費の前
                s.cons0 = s.cmb.preCons0; s.cons1 = s.cmb.preCons1; s.cons2 = s.cmb.preCons2; s.cons3 = s.cmb.preCons3;   // [F-cmb2] 〈行商人の見本箱〉が借りる前
                s.cmb.enemy1 = enemyIdx.TryGetValue(tg["enemy"], out int e1) ? e1 + 1 : 0;
                var id2 = tg["enemy2"].EndsWith("#2") ? tg["enemy2"].Substring(0, tg["enemy2"].Length - 2) : tg["enemy2"];
                s.cmb.enemy2 = id2 == "" ? 0 : enemyIdx.TryGetValue(id2, out int e2) ? e2 + 1 : -1;
                if (s.cmb.pursuer != 0)   // [F-cmb2] 追跡者: 敵は精鋭の写しの作り変え (性質)・〈猟犬使い〉の猟犬は作り変えた 2 体目・〈群れ呼び〉の手下は通常の敵のまま
                {
                    string pk = s.cmb.pursuerProfile > 0 ? PursuerKey(tg["enemy"], s.cmb.pursuerProfile) : "";
                    s.cmb.enemy1 = enemyIdx.TryGetValue(pk, out int p1) ? p1 + 1 : 0;
                    if (id2 != "" && enemyIdx.TryGetValue(pk + ":2", out int p2)) s.cmb.enemy2 = p2 + 1;
                }
                if (s.cmb.enemy2 < 0) { s.cmb.enemy2 = 0; stopCpu[i] |= CombatBridge.S_Enemy; }
                input[i] = s;
            }
            {   // [診断] 表に無い秘宝と札の名前 (多い順)
                var ui = new Dictionary<string, int>(); var ut = new Dictionary<string, int>();
                foreach (var s0 in input)
                {
                    var s = s0;
                    for (int k = 0; k < s.nfx; k++) { int id = RunStOps.GetFx(ref s, k); if (B[B[CombatBridge.B_Item] + id] < 0) Inc(ui, RunTables.NameByItemId[id] ?? ("#" + id)); }
                    for (int k = 0; k < s.deckCount; k++) { int id = RunStOps.GetDeck(ref s, k); if (id < 0 || id >= B[CombatBridge.B_NTerm] || B[B[CombatBridge.B_Term] + id] < 0) Inc(ut, id > 0 && id < RunTables.NameByTermId.Length ? RunTables.NameByTermId[id] ?? ("#" + id) : "#" + id); }
                }
                var uc = new Dictionary<string, int>(); var ue = new Dictionary<string, int>();
                for (int i = 0; i < n; i++)
                {
                    var s = input[i];
                    for (int c = 0; c < RunTables.NameByConsId.Length && c < RunStOps.MaxCons; c++) if (RunStOps.GetCons(ref s, c) > 0 && B[B[CombatBridge.B_Cons] + c] == -2) Inc(uc, RunTables.NameByConsId[c]);
                    var tg = Tag(ps[i].run.tags[ps[i].a]);
                    if (s.cmb.enemy1 == 0) Inc(ue, tg["enemy"]); if (tg["enemy2"] != "" && !enemyIdx.ContainsKey(tg["enemy2"])) Inc(ue, tg["enemy2"] + "(2)");
                }
                Console.WriteLine("[cmb] 層の修飾のビット: " + string.Join(" ", input.GroupBy(x => x.cmb.floorMod).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}")));
                Console.WriteLine("[cmb] 移していない消耗品: " + string.Join(" ", uc.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
                Console.WriteLine("[cmb] 表に無い敵: " + string.Join(" ", ue.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
                Console.WriteLine("[cmb] 表に無い秘宝: " + string.Join(" ", ui.OrderByDescending(x => x.Value).Take(40).Select(x => $"{x.Key}={x.Value}")));
                {
                    var be = new List<string>();
                    for (int c = 1; c < Band.Gold; c++) if (ItemReg.Id[c] != null && ((SimTables.T[SimTables.T[TI.ItemBase] + TI.I_TrigHi + c] >> (Fx.TBattleEnd - 32)) & 1) != 0) be.Add(ItemReg.Id[c]);
                    for (int c = Band.General; c < Band.End; c++) if (ItemReg.Id[c] != null && ((SimTables.T[SimTables.T[TI.ItemBase] + (Fx.TBattleEnd < 32 ? TI.I_TrigLo : TI.I_TrigHi) + c] >> (Fx.TBattleEnd & 31)) & 1) != 0) be.Add(ItemReg.Id[c]);
                    Console.WriteLine($"[cmb] 戦闘の終わり (OnBattleEnd・{Fx.TBattleEnd}) を聞く金の軸でない品: " + string.Join(" ", be));
                }
                Console.WriteLine("[cmb] 表に無い札: " + string.Join(" ", ut.OrderByDescending(x => x.Value).Take(20).Select(x => $"{x.Key}={x.Value}")));
            }
            Console.WriteLine("[cmb] 戦闘の頭の行と前の Step の HP の差 (頭 − 前 / 最大): " + string.Join(" ", preHpDiff.OrderByDescending(x => x.Value).Take(10).Select(x => $"{x.Key}={x.Value}")));
            // GPU
            var swG = System.Diagnostics.Stopwatch.StartNew();
            using var ctx = Gpu.NewContext();
            ILGPU.Runtime.Device dev = null; foreach (var d in ctx) if (d.AcceleratorType == ILGPU.Runtime.AcceleratorType.Cuda) dev = d;
            using var acc = dev.CreateAccelerator(ctx);
            var kB = acc.LoadStreamKernel<ILGPU.ArrayView<int>, ILGPU.ArrayView<ulong>, ILGPU.ArrayView<int>, ILGPU.ArrayView<RunSt>, ILGPU.ArrayView<int>, ILGPU.ArrayView<int>, ILGPU.ArrayView<int>, int, int, int, ILGPU.ArrayView<St>, ILGPU.ArrayView<int>, int>(CombatBridge.KernelRunBasic);
            var kT = acc.LoadStreamKernel<ILGPU.ArrayView<int>, ILGPU.ArrayView<ulong>, ILGPU.ArrayView<int>, ILGPU.ArrayView<RunSt>, ILGPU.ArrayView<int>, ILGPU.ArrayView<int>, ILGPU.ArrayView<int>, int, int, int, ILGPU.ArrayView<St>, ILGPU.ArrayView<int>, int>(CombatBridge.KernelRunTerm);
            using var dCS0 = acc.Allocate1D<St>(1); using var dCA0 = acc.Allocate1D<int>(1);   // [区切り] 使わない (区切りなし = slice 0)
            Console.WriteLine($"[cmb] カーネルの読み込み {swG.Elapsed.TotalSeconds:F1} 秒");
            using var dT = acc.Allocate1D(SimTables.T); using var dK = acc.Allocate1D(SimTables.K); using var dB = acc.Allocate1D(B);
            using var dR = acc.Allocate1D(input);
            var outAll = new int[n * CombatBridge.OutW]; var traces = new int[n][];
            int usTurn = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_CMB_US"), out int usT) ? usT : 0; var usG = new int[n][];   // [F-run] 調べ: このターンの候補ごとの GPU の効用 (食い違った戦闘だけ work/cmb_us_*.txt)
            double gpuSec = 0; long gpuCombats = 0;
            foreach (bool term in new[] { false, true })
            {
                var idxL = new List<int>();
                int deckAx = RunTables.AxisIdOf(ItemSystem.PassiveSkills.AxisRules.Deck);
                int oItems = RunTables.RT[RTI.O_Items];
                for (int i = 0; i < n; i++)
                {
                    var s = input[i];
                    bool nb = (s.equippedDiceId >= 0 && s.equippedDiceId < RunTables.NameByDieId.Length && RunTables.NameByDieId[s.equippedDiceId] == GameLoop.DieIds.Clock)
                           || GameLoop.GateBoons.RelicKind(s.gateBoon) == GameLoop.GateBoons.KindDeck
                           || (s.chal.diff != 0 && Chal.OpeningDraw(s.chal.bufT) > 0);
                    for (int k = 0; !nb && k < s.nfx; k++) { int id = RunStOps.GetFx(ref s, k); if (id > 0 && RunTables.RT[oItems + id * RTI.ItemStride + RTI.IF_Axis] == deckAx) nb = true; }
                    for (int k = 0; !nb && k < s.deckCount; k++) { var nm = RunTables.NameByTermId[RunStOps.GetDeck(ref s, k)]; var dd = CombatSystem.TerminalCards.All.Find(x => x.id == nm); if (dd != null && !dd.basic) nb = true; }
                    if (nb == term) idxL.Add(i);
                }
                for (int f = 0; f < idxL.Count; f += Chunk)
                {
                    int cnt = Math.Min(Chunk, idxL.Count - f);
                    var sub = idxL.GetRange(f, cnt).ToArray();
                    long trN = (long)cnt * SimKernel.MaxTrace * CombatBridge.TrW, dbS = SimTables.T[TI.DbgStride];
                    using var dI = acc.Allocate1D(sub); using var dO = acc.Allocate1D<int>(cnt * CombatBridge.OutW); using var dTr = acc.Allocate1D<int>(trN + (usTurn > 0 ? cnt * dbS : 0));
                    var t0 = System.Diagnostics.Stopwatch.StartNew();
                    (term ? kT : kB)(new KernelConfig(cnt, SuperWire.Lanes), dT.View, dK.View, dB.View, dR.View, dI.View, dO.View, dTr.View, cnt, 0, usTurn > 0 ? usTurn + 1 : 1, dCS0.View, dCA0.View, 0);
                    acc.Synchronize(); gpuSec += t0.Elapsed.TotalSeconds;
                    var o = dO.GetAsArray1D(); var tr = dTr.GetAsArray1D();
                    if (usTurn > 0) for (int q = 0; q < cnt; q++) { var u = new int[dbS]; Array.Copy(tr, trN + q * dbS, u, 0, dbS); usG[sub[q]] = u; }   // [F-run] 調べ: そのターンの候補ごとの効用
                    for (int q = 0; q < cnt; q++) { var a = new int[SimKernel.MaxTrace * CombatBridge.TrW]; Array.Copy(tr, (long)q * a.Length, a, 0, a.Length); traces[sub[q]] = a; }
                    for (int q = 0; q < cnt; q++) for (int w = 0; w < CombatBridge.OutW; w++) outAll[sub[q] * CombatBridge.OutW + w] = o[q * CombatBridge.OutW + w];
                    gpuCombats += cnt;
                }
            }
            var after = dR.GetAsArray1D();
            // 比べる
            var feat = new Dictionary<string, int[]>();
            int ok = 0, bad = 0, stopped = 0; var reasons = new Dictionary<string, int>(); var diffs = new Dictionary<string, int>(); var firsts = new List<string>(); var allBad = new List<string>();
            for (int i = 0; i < n; i++)
            {
                int o = i * CombatBridge.OutW; int st = outAll[o + CombatBridge.OutStop] | stopCpu[i];
                if (st != 0 || outAll[o + CombatBridge.OutKStop] != 0)
                {
                    stopped++;
                    for (int bI = 0; bI < CombatBridge.StopNames.Length; bI++) if (((st >> bI) & 1) != 0) Inc(reasons, CombatBridge.StopNames[bI]);
                    if (outAll[o + CombatBridge.OutKStop] != 0) Inc(reasons, "カーネルの見張り " + outAll[o + CombatBridge.OutKStop]);
                    continue;
                }
                var (r, a, bRow) = ps[i];
                var te = Tag(r.tags[bRow]); var re = r.snaps[bRow]; var ge = after[i];
                var l = new List<string>();
                void Cm(string k, int refv, int gpuv) { if (refv != gpuv) l.Add($"{k} 本物 {refv} / GPU {gpuv}"); }
                var ts = Tag(r.tags[a]);
                Cm("頭.pdef", int.Parse(ts["pdef"]), outAll[o + CombatBridge.OutPdef]); Cm("頭.pen", int.Parse(ts["pen"]), outAll[o + CombatBridge.OutPen]); Cm("頭.crit", int.Parse(ts["crit"]), outAll[o + CombatBridge.OutCrit]);
                Cm("頭.php", int.Parse(ts["sphp"]), outAll[o + CombatBridge.OutPhp0]); /* 頭.ehp は比べない (本物の付け札は OnBattleStart の預けたダメージの前) */ Cm("頭.dc", int.Parse(ts["dc"]), outAll[o + CombatBridge.OutDice]);
                Cm("won", int.Parse(te["won"]), outAll[o + CombatBridge.OutWon]); Cm("turns", int.Parse(te["turns"]), outAll[o + CombatBridge.OutTurns]);
                Cm("php", int.Parse(te["php"]), outAll[o + CombatBridge.OutPhp]); Cm("ehp", int.Parse(te["ehp"]), outAll[o + CombatBridge.OutEhp]);
                Cm("emax", int.Parse(te["emax"]), outAll[o + CombatBridge.OutEmax]); Cm("heal", int.Parse(te["heal"]), outAll[o + CombatBridge.OutHeal]);
                Cm("rs.pmax", re.pmax, ge.pmax); Cm("rs.coins", re.coins, ge.coins); Cm("rs.parry", re.lethalParrySuccessCount, ge.lethalParrySuccessCount);
                Cm("rs.blkSum", re.blockSeenSum, ge.blockSeenSum); Cm("rs.blkN", re.blockSeenCount, ge.blockSeenCount); Cm("rs.fDmg", re.fightDamageSum, ge.fightDamageSum); Cm("rs.navT", re.navTurns, ge.navTurns); Cm("rs.navD", re.navDealt, ge.navDealt); Cm("rs.navK", re.navTaken, ge.navTaken); Cm("rs.tExtra", re.terminalExtraChoices, ge.terminalExtraChoices);   // [F-run] ランの航行の見積りの数え・〈剥ぎ取り〉
                Cm("rs.whet", re.terminalWhetBonus, ge.terminalWhetBonus); Cm("rs.steps", re.stepsSinceBattle, ge.stepsSinceBattle); Cm("rs.heart", re.pulselessHeartShield, ge.pulselessHeartShield);
                if (re.cons0 != ge.cons0 || re.cons1 != ge.cons1 || re.cons2 != ge.cons2 || re.cons3 != ge.cons3) l.Add($"rs.cons 本物 {re.cons0:X}/{re.cons1:X} / GPU {ge.cons0:X}/{ge.cons1:X}");
                if (outAll[o + CombatBridge.OutWon] == 0 && int.Parse(te["won"]) == 0) { }   // (負けの戦闘も同じに比べる)
                Cm("rng.shuffle", re.cmb.cShuffle, ge.cmb.cShuffle); Cm("rng.crit", re.cmb.cCrit, ge.cmb.cCrit); Cm("rng.decree", re.cmb.cDecree, ge.cmb.cDecree);
                Cm("rng.stop", re.cmb.cStop, ge.cmb.cStop); Cm("seq", re.cmb.combatSeq, ge.cmb.combatSeq);
                Cm("fled", te["fled"] != "0" ? 1 : 0, outAll[o + CombatBridge.OutFled]);   // [F-cmb2]
                Cm("rs.lastStand", re.lastStandActive, ge.lastStandActive); Cm("rs.provision", re.provision, ge.provision);
                if (re.tBuff0 != ge.tBuff0 || re.tBuff1 != ge.tBuff1 || re.tDebuff0 != ge.tDebuff0 || re.tDebuff1 != ge.tDebuff1) l.Add($"rs.timed 本物 {re.tBuff0:X}/{re.tDebuff0:X} / GPU {ge.tBuff0:X}/{ge.tDebuff0:X}");
                {   // [診断] 品・敵・付け札ごとの一致と食い違い
                    var keys = new List<string>(); var s2 = input[i];
                    for (int k = 0; k < s2.nfx; k++) keys.Add("品:" + RunTables.NameByItemId[RunStOps.GetFx(ref s2, k)]);
                    keys.Add("武器:" + RunTables.NameByItemId[s2.equippedWeaponId] + "+" + s2.weaponPlus); keys.Add("敵:" + Tag(r.tags[a])["enemy"]);
                    var ta = Tag(r.tags[a]); keys.Add("2体:" + (ta["enemy2"] != "" ? 1 : 0)); keys.Add("嵐:" + ta["in"]); keys.Add("逃:" + ta["flee"]); keys.Add("札:" + (input[i].deckCount > 5 ? "多" : "5")); keys.Add("深:" + s2.depth); keys.Add("嵐段:" + s2.cmb.stormPhase); keys.Add("点:" + s2.cmb.nodeType); keys.Add("戦:" + Math.Min(s2.totalBattles / 8, 2));
                    for (int c = 0; c < RunStOps.MaxCons; c++) if (RunStOps.GetCons(ref s2, c) > 0) keys.Add("消:" + RunTables.NameByConsId[c]);
                    foreach (var k in keys) { if (!feat.TryGetValue(k, out var v)) feat[k] = v = new int[2]; v[l.Count == 0 ? 0 : 1]++; }
                }
                if (l.Count == 0) { ok++; continue; }
                bad++;
                foreach (var x in l) Inc(diffs, x.Split(' ')[0]);
                string line_ = FirstTurn(te, traces[i]) + " " + $"{(GameLoop.GameManager.GamePhase)r.rows[a * RunRef.Run.RowW]} 深 {input[i].depth} run {r.index} 行 {a} 敵 {Tag(r.tags[a])["enemy"]} 武器 {RunTables.NameByItemId[input[i].equippedWeaponId]}+{input[i].weaponPlus} 秘宝 {input[i].nfx} 山札 {input[i].deckCount}: " + string.Join("・", l) + " | " + ItemsOf(input[i]) + " | 消 " + ConsOf(input[i]) + $" | 時限 {input[i].tBuff0:X}/{input[i].tDebuff0:X} pmax {input[i].pmax} php {input[i].php} ls {input[i].lastStandActive} 爆 {outAll[o + CombatBridge.OutDbg]} 点 {input[i].cmb.nodeType} 追 {input[i].cmb.pursuer}/{input[i].cmb.pursuerProfile}/{input[i].cmb.pursuerFight} 店 {input[i].cmb.tacShopAhead} 層ボス {input[i].cmb.tacLayerBoss} | " + r.tags[a].Substring(r.tags[a].IndexOf(";enemy2"));
                var flt = Environment.GetEnvironmentVariable("GPUSIM_CMB_SHOW");
                if (firsts.Count < 12 && (string.IsNullOrEmpty(flt) || line_.Contains(flt))) firsts.Add(line_);
                allBad.Add(line_);   // [F-cmb2] 食い違いの全部 (work/out_cmb_all.txt)
                if (usG[i] != null) File.WriteAllLines(Path.Combine(Program.Work, $"cmb_us_{r.index}_{a}_T{usTurn}.txt"), usG[i].Select((x, j) => $"  {j} = {BitConverter.Int32BitsToSingle(x):R}"), new System.Text.UTF8Encoding(false));
            }
            File.WriteAllLines(Path.Combine(Program.Work, "out_cmb_all.txt"), allBad, new System.Text.UTF8Encoding(false));   // [F-cmb2]
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[cmb] 戦闘 {n}・止めた {stopped}・回した {n - stopped}・一致 {ok}・食い違い {bad}・GPU {gpuSec:F2} 秒 ({gpuCombats / Math.Max(gpuSec, 1e-9):F0} 戦闘/秒・止めた戦闘も数える)");
            sb.AppendLine("  止めた理由: " + string.Join("  ", reasons.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            sb.AppendLine("  食い違いの欄: " + string.Join("  ", diffs.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            foreach (var f in firsts) sb.AppendLine("  " + f);
            sb.AppendLine("  食い違いの割合の高い特徴 (n≥15): " + string.Join("  ", feat.Where(x => x.Value.Sum() >= 15 && (Environment.GetEnvironmentVariable("GPUSIM_CMB_FEAT") is not string fp || x.Key.StartsWith(fp))).OrderByDescending(x => (double)x.Value[1] / x.Value.Sum()).Take(40).Select(x => $"{x.Key}={x.Value[1]}/{x.Value.Sum()}")));
            Console.Write(sb.ToString());
            File.WriteAllText(Path.Combine(Program.Work, "out_cmb.txt"), sb.ToString(), new System.Text.UTF8Encoding(false));
            return bad == 0 ? 0 : 1;
        }
        /// <summary>毎ターンの記録の最初の食い違い (本物の tr= と GPU の trace)。</summary>
        static string FirstTurn(Dictionary<string, string> te, int[] g)
        {
            if (!te.TryGetValue("tr", out var tr) || tr == "" || g == null) return "";
            var rows = tr.Split('/');
            if (Environment.GetEnvironmentVariable("GPUSIM_CMB_TRACEALL") == "1") return "[GPU " + string.Join(" / ", Enumerable.Range(0, rows.Length).Select(t => string.Join(",", Enumerable.Range(0, CombatBridge.TrW).Select(k => g[t * CombatBridge.TrW + k])))) + "] [本物 " + tr + "]";   // 毎ターンの記録を全部並べる (食い違いの調べ)
            string[] nm = { "ターン", "自HP", "敵HP", "盾", "充電", "会心#", "切り#", "敵の出目", "ブロック", "敵の攻撃", "防御前", "被ダメ", "回復計" };
            for (int t = 0; t < rows.Length; t++)
            {
                var v = rows[t].Split(',').Select(int.Parse).ToArray();
                for (int f = 0; f < CombatBridge.TrW && f < v.Length; f++) if (v[f] != g[t * CombatBridge.TrW + f]) return $"[T{t + 1} {nm[f]} 本物 {v[f]} GPU {g[t * CombatBridge.TrW + f]} (本物 {rows[t]} / GPU {string.Join(",", Enumerable.Range(0, CombatBridge.TrW).Select(k => g[t * CombatBridge.TrW + k]))})]";
            }
            return "[毎ターン一致]";
        }
        static string ConsOf(RunSt s) { var l = new List<string>(); for (int c = 0; c < RunTables.NameByConsId.Length && c < RunStOps.MaxCons; c++) { int n = RunStOps.GetCons(ref s, c); if (n > 0) l.Add(RunTables.NameByConsId[c] + (n > 1 ? "×" + n : "")); } return string.Join(",", l); }   // [F-cmb2]
        static string ItemsOf(RunSt s) { var l = new List<string>(); for (int k = 0; k < s.nfx; k++) { int id = RunStOps.GetFx(ref s, k); l.Add(RunTables.NameByItemId[id] + (B[B[CombatBridge.B_Item] + id] > 0 ? "" : "(" + B[B[CombatBridge.B_Item] + id] + ")")); } return string.Join(",", l); }
        /// <summary>1 回の起動の戦闘の数 (手元の 2 秒の制限・GPUSIM_CMB_CHUNK)。</summary>
        static int Chunk => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_CMB_CHUNK"), out int c) && c > 0 ? c : 256;
    }
}
