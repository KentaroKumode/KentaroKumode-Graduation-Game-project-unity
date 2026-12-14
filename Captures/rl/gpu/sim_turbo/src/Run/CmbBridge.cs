// [F-cmb] ランの状態 (RunSt) ↔ 戦闘 (St) のつなぎ。 1 戦闘のカーネル (SimKernel.Turn) をそのまま回す。
//   入口: KernelRunBasic / KernelRunTerm (ワープ 1 本で 1 戦闘・KernelSuper と同じ形)。 RunSt は「戦闘を始める前」(StartCombatInternal の前) の値を渡す。
//   戦闘の終わり (CombatManager.Finish の OnCombatEnd まで) に RunSt へ書き戻し、 結果を outp (CombatOut の並び・Out*) に書く。
//   ほかの担当が移す物 (戦術の消耗品・時限の効果・整備盤・逃走・門の欠け) は Bridge の 1 か所 (Init の「担当の口」) で St の欄へ入れる形にしておく。
//   移していない物を持つ戦闘は回さずに止める (outp[OutStop] = 理由のビット・CPU の CmbVerify が数える)。
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public partial struct St
    {
        public ulong fx8, fx9, fx10, fx11, fx12, fx13, fx14, fx15;   // [F-cmb] 持ち物 33〜64 枠 (Fx.Slot・Loadout.SetSlot)
        public uint f0h, f1h, f2h;                                    // [F-cmb] 出来事の積み上げの聞く枠のビットの上 32 (64 枠)
        public int runPmax, heartSh;                                  // [F-cmb] run.playerMaxHP (RunCombatWithItems の判断が読む)・run.pulselessHeartShield
        public int cmbStop;                                           // [F-cmb] つなぎの見張り (CombatBridge.S_*)
        public int killGoldTw, killPendGold, runGold, runPmaxAdd, cmbGold;
        public int fmDefeat, fmSelf, fmEnemyHeal;
        public int fcN, fcAvgBits, fcMin; public ulong fcPack;                          // [F-cmb2] この戦闘の賽の面 (0 = 表 T の面・EquippedDie.FacesOf)
        public int tenkouUp;                                          // [F-cmb2] run.heavenlyCraftUpgrades (〈天工開物〉の OnBattleStart)
        public int rBlk, rBlkN, escMaxSt;   // [F-run] 敵が攻撃したターンのブロックの和と数 (run.blockSeenSum / Count)・エスカレーションの最大段
        public int killChoicesTw, killPendChoices, runChoices;   // [F-run] 〈剥ぎ取り〉の撃破のボーナス (run.terminalExtraChoices へ)
        public int sKeyOff;                                           // [F-cmb] 2 体目の出目の鍵のずれ (同じ敵の 2 体戦 = 敵の数: K の後ろの "enemy.atkRoll.<id>#2")                    // [F-cmb] 層の修飾 (敗北時の被ダメ軽減・毎ターン自傷・敵の毎ターン回復)     // [F-cmb] 端子の撃破のボーナスのうちランへ書く物 (〈賞金狩り〉の金・〈魂狩り〉の最大 HP)
        public int phaseStart;                                        // Escalation.PhaseStartTurn (戦闘開始 = 1・ヴェスカ段切替 = turn + 1)
        // [diag-deep] Pure diagnostic accumulators (written on lane 0 only, flushed in Finish)
        public int dgMain, dgBleedDot, dgBleedPress, dgBleedSakura, dgBleedCleaver, dgBleedOther;
        public int dgHeatNorm, dgHeatSuper, dgPoisonDot, dgPoisonDet, dgSupport, dgOther;
        public int dgPendBleedPress, dgPendBleedOther, dgPendPoisonDet, dgPendOther;
        public int dgSakuraPct, dgHitSakuraSum;
        public int dgBldT1, dgBldT2, dgBldT3, dgBldT5, dgBldPeak;
        public int dgHeatT1, dgHeatT2, dgHeatT3, dgHeatT5, dgHeatPeak;
        public int dgHeatBursts, dgHeatSuperBursts, dgHeatFirstTurn;
        public int dgTurnMask, dgTaken;
        public ulong dgAxCounts;
        // [diag-charge-audit] Zero-side-effect Charge & Reroll telemetry (lane 0 only)
        public int dgChgBasicHand, dgChgBasicPlug, dgChgKindHand, dgChgKindPlug;
        public int dgRrPaid, dgRrFree, dgRrCost;
        public int dgChgGain, dgChgSpendGen, dgChgSpendCore;
    }

    public static class CombatBridge
    {
        // ── 止める理由 (ビット) ──
        public const int S_Item = 1, S_Weapon = 2, S_WeaponPlus = 4, S_Cons = 8, S_Deck = 16, S_Pouch = 32, S_Blade = 64, S_Die = 128, S_Enemy = 256,
            S_PairSame = 512, S_Pending = 1024, S_Rinkai = 2048, S_Timed = 4096, S_Gate = 8192, S_FxOver = 16384, S_Kernel = 32768, S_Turns = 65536, S_Named = 131072, S_Pursuer = 262144, S_Hero = 524288, S_FloorMod = 1048576;
        public static readonly string[] StopNames = { "移していない秘宝", "武器が表に無い", "武器の段 (表に無い段・段の技が移していない)", "移していない消耗品 (戦術ほか)", "山札 (札が表に無い・40 枚超)",
            "端子の流れの〈帯革の薬嚢〉", "〈無銘の剣舞譜〉(剣先がランの外)", "賽 (既定の賽でない)", "敵が表に無い", "2 体戦の同じ敵", "持ち越しの消耗品 (次戦闘のバフ)",
            "臨界の持ち越し", "時限の効果", "門の欠け", "持ち物の入れ物 (64)", "カーネルの見張り (fxOver ほか)", "刻限 (320 ターン)", "名前付き固有パッシブ (燐晶ほか)", "追跡者の戦闘 (逃走)", "〈英雄の意志〉× エリート", "層の修飾 (ActiveModifier)" };

        // ── 書き出し (1 戦闘 OutW 語) ──
        public const int OutStop = 0, OutWon = 1, OutTurns = 2, OutPhp = 3, OutEhp = 4, OutEmax = 5, OutPmax = 6, OutHeal = 7, OutKStop = 8, OutPdef = 9, OutPen = 10, OutCrit = 11, OutPhp0 = 12, OutEhp0 = 13, OutDice = 14, OutFled = 15 /* [F-cmb2] 逃げて終わった (CombatResult.playerFled) */, OutDbg = 16 /* [F-cmb2] [診断] 爆発の回数 */, OutEscRises = 17 /* [F-run] 戦闘の中のエスカレーションの上昇段数 */, OutTimeUs = 18, OutBotUs = 19 /* [計測] GPUSIM_CMB_TIME */, OutPending = 20 /* [区切り] 1 = まだ終わらない (Gather はランを戦闘のまま残す) */, OutW = 22;   // OutPdef〜OutDice = 戦闘の頭の値 (付け札の pdef・pen・crit・sphp・sehp・dc と比べる)

        // ── 表 B (CPU の BridgeTables が作る): [0] 品の数 N・[1] 品の表の先頭 (N+1・code / −1 移していない / −2 武器)・[2] 武器の表 (N+1・AxWeapon の番号 / −1)・
        //   [3] 札の表 (札の数・番号は 0 から・TerminalCards.All の添字 / −1)・[4] 消耗品の表 (種類の数・RestB の種類 / −1 戦闘で使わない / −2 移していない)・[5] 札の数・[6] 消耗品の数・
        //   [7] RestB の種類 → 消耗品の番号 (16)
        public const int B_N = 0, B_Item = 1, B_Wpn = 2, B_Term = 3, B_Cons = 4, B_NTerm = 5, B_NCons = 6, B_ConsBack = 7, B_WCrit = B_ConsBack + 16 /* 武器の会心率 % (float のビット・RunTables の品の番号ごと・0 番 = 武器なし 5%) の表の先頭 */,
            B_Timed = B_WCrit + 1 /* [F-cmb2] 時限の効果の表の先頭 (32: バフ 16 + デバフ 16・RunTables の番号ごと): CxFx.B* の旗 | 戦闘で 1 減る (TDec)・−1 = 移していない (止める) */,
            B_Die = B_Timed + 1 /* [F-cmb2] 賽の表の先頭 (RunTables の賽の番号ごとに 3 語: 面の数 (0 = 表 T の面のまま・−1 = 移していない)・面の 8 bit × 4 が 2 語) */, B_StartDie = B_Die + 1 /* [まとめ 9] 最初の賽の RunTables の番号 (〈墓標の賽〉が砕けた後) */, B_ItemAx = B_StartDie + 1 /* [diag-deep] RunTables の品の番号 0..N → AxisIdOf (1..8=Ranked) */, B_Size = B_ItemAx + 1;
        public const int TDec = 1 << 24, TSprout = 1 << 25;   // [F-cmb2] 戦闘で 1 減る・〈芽吹きの祈り〉(CombatEnd: 物資 +1)

        /// <summary>戦闘を始める (SimKernel.Init の写し・戦闘の番号の式の代わりに RunSt から)。 RunSt にも StartCombatInternal が書く物を書く (lane 0 だけが書く所は Finish)。</summary>
        public static void Init(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B)
        {
            s = default;
            s.warp = 1;
            InitBody(ref s, ref rs, T, K, B);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static void InitLane0(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B)
        {
            s = default;
            s.warp = 0;
            InitBody(ref s, ref rs, T, K, B);
            s.warp = 1;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void LoadSavedSt(ref St s, ArrayView<St> cs, int r) => s = cs[r];

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void SaveSt(ArrayView<St> cs, int r, ref St s) => cs[r] = s;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void InitBody(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B)
        {
            s.salt = rs.rng.salt;
            s.chal = Chal.FromRun(ref rs.chal, rs.nfx + rs.junk.n);
            s.phaseStart = 1;
            s.combatSeq = rs.cmb.combatSeq + 1;   // _combatSeq++ (CombatManager.cs:526・ターンの前)
            s.cShuffle = rs.cmb.cShuffle; s.cCrit = rs.cmb.cCrit; s.cDecree = rs.cmb.cDecree; s.cStop = rs.cmb.cStop;   // 連番なしのキーはランを通して続く
            int enemy = rs.cmb.enemy1 - 1;
            if (enemy < 0 || enemy >= T[TI.EnemyCount]) { s.cmbStop |= S_Enemy; return; }
            // ── 担当の口 (RunSt → St の欄) ──
            if (rs.carriedShield != 0 || rs.pendingConsShield != 0 || rs.pendingConsDmgMultPct != 0 || rs.pendingStarterFlags != 0) s.cmbStop |= S_Pending;   // 次戦闘のバフ (ctx.consShield の期限など)
            if (rs.pendingRinkaiCarryover != 0) s.cmbStop |= S_Rinkai;                                     // 臨界の持ち越し (AxHeat の見張りと同じ)
            s.fmDefeat = rs.cmb.fmDefeat; s.fmSelf = 0 /* [F-cmb2] 毎ターン自傷は cx の CxFx.TurnEnd (CombatManager の HP から引く = OnTurnEnd の ctx だけの削り (〈巌の意志〉ほか) が消える・Turn.cs:146) */; s.fmEnemyHeal = rs.cmb.fmEnemyHeal;   // 層の修飾 (GameManager.ActiveModifier)・出目の最大の加算は装備の面がある限り効かない
            int dieKind = 0;
            {   // [F-cmb2] 賽: 戦闘で何もしない賽 (表 T の種類と同じ K_None で DieIds に無い = 〈軽石の賽〉) は面だけ差し替える。 ほかは止める
                int db = B[B_Die] + 3 * rs.equippedDiceId, n = rs.equippedDiceId >= 0 ? B[db] : -1;
                if (n >= 0) { dieKind = (n >> 8) & 0xFF; n &= 0xFF; }   // [F-run] 賽の種類 (AxDie.K_*・AxDie.BeginBattle の後で差し替える)
                if (n < 0) s.cmbStop |= S_Die;
                else if (n > 0)
                {
                    s.fcN = n; s.fcPack = (ulong)(uint)B[db + 1] | (ulong)(uint)B[db + 2] << 32;
                    float sf = 0f; int mn = 255; for (int i = 0; i < n; i++) { int f = Face(ref s, T, i); sf = FX.Add(sf, (float)f); if (f < mn) mn = f; }
                    s.fcAvgBits = (int)Interop.FloatAsInt(FX.Div(sf, (float)n)); s.fcMin = mn;   // SimTables の AvgFaceBits・DownPerTurnBits (面の平均)・VMinFace と同じ式
                }
            }
            FillCx(ref s, ref rs, T, B);                                                                   // [F-cmb2] 時限の効果・門の欠け・整備盤・ラストスタンド・逃げる (担当 cx の CxBridgeGpu.Fill → CxFx.Begin)
            int eb = TI.EnemyBase + enemy * TI.EnemyStride;
            s.eIdx = enemy;
            s.pmax = rs.pmax; s.php = rs.php < rs.pmax ? rs.php : rs.pmax;   // playerHP = Min(持ち込み HP, ランの最大 HP) (CombatManager.cs:537)
            s.runPmax = rs.pmax; s.heartSh = rs.pulselessHeartShield;
            s.parrySucc = rs.lethalParrySuccessCount; s.termWhet = rs.terminalWhetBonus; s.tenkouUp = rs.heavenlyCraftUpgrades;   // [F-cmb2]
            s.hpStart = s.php;
            s.emax = T[eb + TI.E_MaxHp];
            s.enemyDef = T[eb + TI.E_Def];
            s.eBoss = T[eb + TI.E_Flags2] & 1;
            s.gHunterTarget = (s.eBoss != 0 || rs.cmb.nodeType == (int)MapSystem.TileType.EliteBattle || rs.cmb.nodeType == (int)MapSystem.TileType.Boss || rs.cmb.pursuer != 0 || (T[eb + TI.E_Flags2] & 2) != 0) ? 1 : 0;
            if (Chal.Active(ref s.chal))
            {
                // M6: StartCombatInternal は 2 段階 RoundToInt (ThickSkinMul → BossHpMul)
                float thick = Chal.ThickSkinMul(s.chal.debT);
                if (thick > 1.001f) { int h1 = FX.RoundEven(FX.Mul((float)s.emax, thick)); s.emax = h1 > 1 ? h1 : 1; }
                float bmul = s.eBoss != 0 ? Chal.BossHpMul(s.chal.debT) : 1f;
                if (bmul > 1.001f) { int h2 = FX.RoundEven(FX.Mul((float)s.emax, bmul)); s.emax = h2 > 1 ? h2 : 1; }
            }
            s.ehp = s.emax;
            // 2 体目 (StartCombatInternal:611-630・PairFx の番号 = 表の敵の番号 + 1)
            int e2 = rs.cmb.enemy2 - 1;
            if (e2 >= 0)
            {
                if (e2 >= T[TI.EnemyCount]) s.cmbStop |= S_Enemy;
                if (K[TI.K_EnemyAtk + e2] == K[TI.K_EnemyAtk + enemy]) s.sKeyOff = T[TI.EnemyCount];   // [F-cmb2] 同じ敵の id (〈猟犬使い〉の猟犬も・表の番号は違う)   // PrepareSecondary: 同じ id は "#2" の鍵 (CombatManager.cs:405)
                s.sIdx = e2 + 1;
                int mx = s.emax > 1 ? s.emax : 1, h = T[TI.EnemyBase + e2 * TI.EnemyStride + TI.E_MaxHp];
                if (Chal.Active(ref s.chal))
                {
                    float thick = Chal.ThickSkinMul(s.chal.debT);
                    if (thick > 1.001f) { h = FX.RoundEven(FX.Mul((float)h, thick)); if (h < 1) h = 1; }
                }
                s.shp = h < 1 ? 1 : h > mx ? mx : h;
            }
            BossFx.BeginBattle(ref s, T, eb);
            if (Fx.Owns(ref s, AxShield.Hero) && s.eBoss == 0 && rs.cmb.nodeType == (int)MapSystem.TileType.EliteBattle) s.cmbStop |= S_Hero;   // 〈英雄の意志〉の強敵 (エリートのマス・GPU の bStrong はボスだけ)
            s.draw = Deck(ref s, ref rs, T, K, B);
            s.rqTrig = -1; s.rq2Trig = -1; s.rq3Trig = -1;
            // 持ち物 (RunPassiveSync.RefreshFromRun の所持の順)
            s.steps = rs.stepsSinceBattle;
            int nItem = B[B_N];
            int ib = T[TI.ItemBase];
            int tbTerm = T[TI.TermBase], abTerm = tbTerm + AxTerm.TM_Card + AxTerm.CS * T[tbTerm + AxTerm.TM_NCard];
            ulong extraAx = 0;
            int bAxOff = B[B_ItemAx];
            ulong dgAxC = 0;
            for (int k = 0; k < rs.nfx; k++)
            {
                int id = RunStOps.GetFx(ref rs, k);
                if (id > 0 && id <= nItem)
                {
                    int rax = B[bAxOff + id];
                    if (rax >= 1 && rax <= 8)
                    {
                        int sh = (rax - 1) * 8;
                        if (((dgAxC >> sh) & 0xFFUL) < 255UL) dgAxC += 1UL << sh;
                    }
                }
                int code = id > 0 && id <= nItem ? B[B[B_Item] + id] : -1;
                if (code == 0) continue;                                   // 武器・効果の無い品 (RunPassiveSync が入れない)
                if (code < 0) { s.cmbStop |= code == -3 ? S_Named : S_Item; continue; }   // −3 = 名前付き固有パッシブ (PassiveItemManager の戦闘の始めと終わり・移していない)
                if ((T[ib + TI.I_TrigLo + code] | T[ib + TI.I_TrigHi + code]) == 0)
                {
                    Loadout.SetOwn(ref s, code);
                    int ax = T[abTerm + code];
                    if (ax > 0 && ((extraAx >> (6 * (ax - 1))) & 63) < 63) extraAx += 1UL << (6 * (ax - 1));
                }
                else Loadout.Push(ref s, code);
            }
            s.dgAxCounts = dgAxC;
            Loadout.Sign(ref s);
            if (s.cx.ls != 0 && s.eBoss == 0) { int tc = T[CxFx.XB(T) + CxFx.X_TorchCode]; if (tc > 0 && Fx.Owns(ref s, tc)) s.cx.ls = 0; }   // [F-cmb2] ラストスタンドは〈ちいさな灯火〉に譲る (LastStand.cs:119・ボス戦でない時)
            int w = rs.equippedWeaponId > 0 && rs.equippedWeaponId <= nItem ? B[B[B_Wpn] + rs.equippedWeaponId] : 0;
            if (w < 0) { s.cmbStop |= S_Weapon; w = 0; }
            if (w > 0)   // 武器の段 (AxWeapon の表は段 0〜WPlus−1・段 p の武器 = w + p × (WMax + 1)・段の技を移していなければ W_NSk = −1)
            {
                if (rs.weaponPlus < 0 || rs.weaponPlus >= AxWeapon.WPlus) { s.cmbStop |= S_WeaponPlus; w = 0; }
                else { w += rs.weaponPlus * (AxWeapon.WMax + 1); if (T[T[TI.ItemBase] + TI.I_Wpn + AxWeapon.WBase + w * AxWeapon.WS + AxWeapon.W_NSk] < 0) s.cmbStop |= S_WeaponPlus; }
            }
            AxWeapon.EquipW(w, ref s, T);
            if (rs.cmb.fmCritBits != 0)   // GatherPlayerCombatStats: Max(0, 武器の会心率 % + 層の加算) / 100 (GameManager.Combat.cs:449)
            {
                int wid = rs.equippedWeaponId > 0 && rs.equippedWeaponId <= nItem ? rs.equippedWeaponId : 0;
                int pslot = 0; if (rs.weaponPlus > 0) pslot = 1;
                float pct = FX.Add(Interop.IntAsFloat((uint)B[B[B_WCrit] + wid * 2 + pslot]), Interop.IntAsFloat((uint)rs.cmb.fmCritBits));
                s.critBase = FX.Div(pct > 0f ? pct : 0f, 100f);
            }
            if (s.fxOver != 0) s.cmbStop |= S_FxOver;
            s.pen = s.penBase;
            Fx.Listen(ref s, T);
            s.rrUs = T[TI.RerollOn] >> 1;
            AxTerm.AfterLoadout(ref s, T, extraAx);
            AxBleed.BeginBattle(ref s, T);
            AxCrit.BeginBattle(ref s, T);
            AxPoison.BeginBattle(ref s, T);
            AxCharge.BeginBattle(ref s, T);
            AxShield.BeginBattle(ref s, T);
            if (GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindShield)
            {
                int grt = GameLoop.GateBoons.RelicTier(s.cx.boon);
                s.shGainPct += GameLoop.GateBoons.ShieldGainPct(grt);
                s.shKeepBonus += GameLoop.GateBoons.ShieldKeepPct(grt);
            }
            AxHeat.BeginBattle(ref s, T);
            {
                int gPct = GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindRole
                         ? GameLoop.GateBoons.SupportDmgPct(GameLoop.GateBoons.RelicTier(s.cx.boon)) : 0;
                int supBlk = Chal.Active(ref s.chal) ? Chal.SupportFireBlock(s.chal.bufT) : 0;
                AxRole.BeginBattle(ref s, T, AxDie.SparkSupFlat(T), gPct, supBlk);
            }
            AxGold.BeginBattle(ref s, 0, T);
            if (s.gShopSpent != 0) { s.cmbGold = 1; s.gCoins = rs.coins; s.gShopSpent = rs.coinsSpent; s.gReceipt = rs.receiptRemovals; s.gAbacus = rs.abacusStacks; }   // お金の品を持つ戦闘だけ (〈溶金の領主剣〉は累計消費 coinsSpent を読む)
            else if (dieKind == AxDie.K_OldCoin || dieKind == AxDie.K_Scavenger) { s.cmbGold = 1; s.gCoins = rs.coins; }   // 古銭・拾い物の賽のターン終了ゴールド
            AxGeneric.BeginBattle(ref s, 0, T);
            if (s.gBlade != 0) s.cmbStop |= S_Blade;
            RestA.Begin(ref s, T);
            s.aSin = rs.totalBattles / 8 < 2 ? rs.totalBattles / 8 : 2;   // 〈審判の炎〉の罪 (RestA.Begin の式)
            s.gStorm = rs.cmb.stormPhase;
            s.aStormIn = s.eBoss == 0 && rs.cmb.inStorm != 0 ? 1 : 0;      // 敵の〈嵐〉(StartCombatInternal:493)
            AxDeck.BeginBattle(ref s, T);
            AxDie.BeginBattle(ref s, T);
            AxReroll.InitBattle(ref s, T);
            if (Chal.Active(ref s.chal)) { int od = Chal.OpeningDraw(s.chal.bufT); if (od > 0) s.ts.extraNext += od; }   // 挑戦カード〈手捌き〉(CombatManager.Terminals.cs:83)
            s.dieK = dieKind;   // [F-run] ランの賽 (表 T の D_Kind は起動時の賽 = 最初の賽)
            if (dieKind == AxDie.K_Clock) s.perm = AxTerm.PPush(s.perm, AxDie.ClockLocal);   // 時計の賽の常設〈時計〉(〈常設の作業台〉の後)
            Tac.BattleStart(ref s, 0, T, K);   // [F-cmb2] 戦術の欄を空に (表の持たせ方の分は下で上書き)
            Tac.FromRun(ref s, ref rs, T);     // [F-cmb2] RunSt の消耗品 → s.cons (RestB 16 種)・s.tcn (戦術ほか 10 種)・gConsCnt (〈行商人の見本箱〉の OnBattleStart が読む)
            Tac.SetRunInputs(ref s, T, rs.cmb.tacShopAhead != 0, rs.cmb.tacLayerBoss != 0, rs.cmb.nodeType == (int)MapSystem.TileType.EliteBattle, rs.cmb.runIndex);   // [F-cmb2] TacticKeepValue・精鋭・_deckLaRunSeed
            ulong cons0 = s.cons;
            s.outPool = 1f;
            // [C4] 正規 HP 一本化済みのため旧 cmEhp0 退避は廃止
            Fx.Fire(ref s, Fx.TBattleStart, 0, false, T);
            EnemyFx.BattleStart(ref s, PairFx.Flags(ref s, T, T[eb + TI.E_Flags]), T); RestA.EnemyStart(ref s);
            if (Chal.Active(ref s.chal)) { int co = Chal.ChargeOpening(s.chal.bufT); if (co > 0) AxCharge.AddCharge(ref s, co, T); }   // 挑戦カード〈予備電源〉(CombatManager.cs:770)
            RestB.BattleStart(ref s, 0, enemy, T);
            s.cons = cons0;   // [F-cmb2] RestB.BattleStart は表の持たせ方で上書きする (tac の NOTES §3)
            if (s.gSampleId > 0)   // [F-run] 〈行商人の見本箱〉の "link.sampleBox" はランを通した数え (つなぎが戦闘の頭の行の前に引いて 1 進めた = 引いた番号は 1 つ前)
            {
                int sc = RunRng.GetCnt(ref rs.rng, RK.LinkSampleBox) - 1; if (sc < 0) sc = 0;
                s.gSampleId = 1 + SimKernel.Range(0, AxGold.SampleBoxPoolCount, SimKernel.Draw(s.salt, AxGold.FnvSampleBox, sc));
            }
            Tac.AfterBattleStart(ref s, T);   // [F-cmb2] 〈行商人の見本箱〉が貸した戦術の消耗品
            VescaFx.BattleStart(ref s, T, eb);
            bool supStrong = s.eBoss != 0 || rs.cmb.nodeType == (int)MapSystem.TileType.EliteBattle || rs.cmb.nodeType == (int)MapSystem.TileType.Boss;
            AxRole.ApplyBattleStart(ref s, T, supStrong, AxDie.SparkSupAmmo(T), Chal.Active(ref s.chal) ? Chal.SupportStartAmmo(s.chal.bufT) : 0);
            CxFx.CombatStart(ref s, T);   // [F-cmb2] TimedEffectManager.OnCombatStart (CombatManager.cs:785)
            if (Chal.Active(ref s.chal) && rs.cmb.nodeType == (int)MapSystem.TileType.Boss && s.php > 1)
            {
                // コルヴェンの憤怒 (Option B: CombatManager.cs:806-807)
                float wp = Chal.SinWrathHpCutPct(s.chal.sinMeta);
                if (wp > 0f)
                {
                    int cut = FX.RoundEven(FX.Div(FX.Mul((float)s.php, wp), 100f));
                    s.php = s.php - cut > 1 ? s.php - cut : 1;
                    RestB.CheckOath(ref s);
                    AxShield.CheckBeat(ref s, T);
                }
            }
            AxRole.CheckBattleStartKill(ref s, T);
            if (s.done == 0) RestB.CombatStart(ref s, enemy, T);
        }

        /// <summary>BeginTerminalDeck (ランの山札を写して切る・AxTerm.BeginBattle の写し)。 局所の番号 0..3 = 札の番号 0..3・ほかは出た順に 4 から。</summary>
        static Pk Deck(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B)
        {
            s.copyNext = s.recallNext = -1; s.termMul = 1f;
            s.cardG.a = 0x03020100UL; int nLocal = 4;
            Pk d = default;
            int ctr = 0, nonBasic = 0, nT = B[B_NTerm];
            if (rs.deckCount > Pk.Cap) { s.cmbStop |= S_Deck; return d; }
            for (int i = 0; i < rs.deckCount; i++)
            {
                int tid = RunStOps.GetDeck(ref rs, i);
                int g = tid >= 0 && tid < nT ? B[B[B_Term] + tid] : -1;   // RunTables の札の番号は 0 から
                if (g < 0) { s.cmbStop |= S_Deck; continue; }
                int loc = g < 4 ? g : -1;
                for (int q = 4; q < nLocal && loc < 0; q++) if (AxTerm.Glob(ref s, q) == g) loc = q;
                if (loc < 0)
                {
                    if (nLocal >= Pk.Kinds) { s.cmbStop |= S_Deck; continue; }
                    loc = nLocal++;
                    Pk.SetByte(ref s.cardG, loc, g);
                }
                if ((AxTerm.CF(T, g, AxTerm.CF_Flags) & AxTerm.FL_Basic) == 0) nonBasic++;
                d = AxTerm.PPush(d, loc);
                if (AxTerm.CF(T, g, AxTerm.CF_Eff) == AxTerm.E_Counter) ctr |= (AxTerm.CF(T, g, AxTerm.CF_Flags) & AxTerm.FL_Up) != 0 ? 2 : 1;
            }
            s.termOn = 1;
            s.deckN = AxTerm.PN(d); s.deckCounter = ctr; s.deck0 = d;
            float share = FX.Div((float)CombatSystem.TerminalCards.HandSize, (float)AxTerm.PN(d)); if (share > 1f) share = 1f;
            float v = 0f;
            if ((ctr & 1) != 0) v = FX.Add(v, FX.Mul(CombatSystem.TerminalCards.CounterPct / CombatSystem.TerminalCards.CounterEvery, share));
            if ((ctr & 2) != 0) v = FX.Add(v, FX.Mul(CombatSystem.TerminalCards.CounterPct / CombatSystem.TerminalCards.CounterEveryUp, share));
            s.cpf = v;
            return SimKernel.ShufflePile(d, ref s, K);
        }

        /// <summary>[F-cmb2] この戦闘の賽の面の数と面 (つなぎが賽を差し替えた時は St の面・1 戦闘の突き合わせは表 T)。</summary>
        public static int FaceN(ref St s, ArrayView<int> T) => s.fcN != 0 ? s.fcN : T[TI.FaceCount];
        public static float AvgFace(ref St s, ArrayView<int> T) => Interop.IntAsFloat((uint)(s.fcN != 0 ? s.fcAvgBits : T[TI.AvgFaceBits]));
        public static float DownPerTurn(ref St s, ArrayView<int> T) => Interop.IntAsFloat((uint)(s.fcN != 0 ? s.fcAvgBits : T[TI.DownPerTurnBits]));
        public static int MinFace(ref St s, ArrayView<int> T) => s.fcN != 0 ? s.fcMin : T[TI.VMinFace];
        public static int Face(ref St s, ArrayView<int> T, int i) => s.fcN != 0 ? (int)((s.fcPack >> (8 * i)) & 255UL) : T[TI.Faces + i];

        /// <summary>[F-cmb2] 担当 cx の口 (NOTES の欄の表): RunSt → CxBridgeGpu.Fill → CxFx.Begin (表は CxTables.Bridge = true で作る)。 層のデバフは cmb の fm* が受け持つ (cx の fRed/fSelf/fHeal は 0)。</summary>
        static void FillCx(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<int> B)
        {
            int tb = 0, bt = B[B_Timed];
            for (int i = 0; i < 16; i++)
            {
                if (RunStOps.GetTimedBuff(ref rs, i) > 0) { int e = B[bt + i]; if (e < 0) s.cmbStop |= S_Timed; else tb |= e & 0xFFFF; }
                if (RunStOps.GetTimedDebuff(ref rs, i) > 0) { int e = B[bt + 16 + i]; if (e < 0) s.cmbStop |= S_Timed; else tb |= e & 0xFFFF; }
            }
            if ((tb & (CxFx.BStar | CxFx.BGaze)) == (CxFx.BStar | CxFx.BGaze) && rs.cmb.gazeFirst != 0) tb |= CxFx.BGazeFirst;
            int xb = CxFx.XB(T);
            int dm = T[xb + CxFx.X_Dm];
            if (s.fcN > 0) { dm = 0; for (int i = 0; i < s.fcN; i++) if (Face(ref s, T, i) > dm) dm = Face(ref s, T, i); }   // [F-cmb2] 賽の最大の面
            dm += rs.cmb.fmDiceMax; if (dm < 1) dm = 1;   // GatherPlayerCombatStats: Max(1, 賽の最大の面 + 層の加算)
            int flee = rs.cmb.pursuer != 0 && rs.pmax > 0 && FX.Div((float)rs.php, (float)rs.pmax) < Interop.IntAsFloat((uint)T[xb + CxFx.X_FleeBits]) ? 1 : 0;   // ShouldFleePursuer (run の HP)
            CxBridgeGpu.Fill(ref s, tb, dm, rs.gateFlaws, 1, rs.lastStandActive == 0 ? T[xb + CxFx.X_LsOn] : 0, rs.pmax, 0, rs.cmb.fmSelf, 0, flee, rs.gateBoon);
            CxFx.Begin(ref s, 0, T);
        }

        /// <summary>戦闘の終わり (CombatManager.FinishCombat → OnCombatEnd まで) の RunSt への書き戻し。 HP は HandleCombatEnd が書く (ここでは書かない・結果の欄)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Finish(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<int> B, ArrayView<int> outp, long o, int stopKernel)
            => FinishDiag(ref s, ref rs, T, B, outp, o, stopKernel, default);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void FinishDiag(ref St s, ref RunSt rs, ArrayView<int> T, ArrayView<int> B, ArrayView<int> outp, long o, int stopKernel, ArrayView<ulong> diag)
        {
            outp[o + OutStop] = s.cmbStop; outp[o + OutKStop] = stopKernel;
            outp[o + OutWon] = s.php > 0 && s.ehp <= 0 ? 1 : 0; outp[o + OutTurns] = s.turnsRun; outp[o + OutPhp] = s.php; outp[o + OutEhp] = s.ehp;
            outp[o + OutEmax] = s.emax; outp[o + OutPmax] = s.pmax; outp[o + OutHeal] = s.healTot; outp[o + OutFled] = s.cx.fled; outp[o + OutDbg] = s.hTotal | (Fx.Owns(ref s, AxHeat.Hope) ? 1 << 16 : 0) | (s.php > 0 && s.ehp <= 0 ? 1 << 17 : 0); outp[o + OutEscRises] = s.escMaxSt;
            if (s.cmbStop != 0 || stopKernel != 0) return;
            // StartCombatInternal が RunState に書く物
            rs.cmb.combatSeq = s.combatSeq;
            rs.roleGoldBonusPct = s.rlGold;   // [まとめ 9] 戦闘の頭で 0 (CombatManager.cs:437)・役〈富〉が足す
            if (s.eBoss == 0 && rs.cmb.nodeType != (int)MapSystem.TileType.EliteBattle) rs.layerNormalFights++;   // shortcut: エリートの判定は点の種類 (本物は enemy.elite)・整備盤の開幕の軽減が 0 の間は数えるだけ
            // 戦闘の中で書く物
            rs.cmb.cShuffle = s.cShuffle; rs.cmb.cCrit = s.cCrit; rs.cmb.cDecree = s.cDecree; rs.cmb.cStop = s.cStop;
            rs.lethalParrySuccessCount = s.parrySucc;
            rs.terminalWhetBonus = s.termWhet;
            rs.pmax = s.cx.lsRunMax;   // [F-cmb2] run.playerMaxHP (戦闘の中で書く順に s.cx.lsRunMax が追う: 〈天与の剣〉の削り・端子の撃破の〈魂狩り〉(Terminals.cs:420)・ラストスタンドの半分 (LastStand.cs:128))
            if (s.cx.lsRunHp >= 0) rs.php = s.cx.lsRunHp;   // [F-run] 戦闘の中で run.playerHP を書いた物 (〈天与の剣〉・ラストスタンド) を順に追った値
            if (s.cx.lsUsed != 0) rs.lastStandActive = 1;
            if (rs.equippedDiceId >= 0 && ((B[B[B_Die] + 3 * rs.equippedDiceId] >> 8) & 0xFF) == AxDie.K_Grave && s.dieK != AxDie.K_Grave) rs.equippedDiceId = B[B_StartDie];   // [まとめ 9] 〈墓標の賽〉が砕けた: EquippedDie.Equip(run, Starting) (CombatManager.Mechanics.cs:405)
            rs.terminalExtraChoices += s.runChoices;   // [F-run] 〈剥ぎ取り〉 (CombatManager.Terminals.cs:431)
            rs.coins += s.runGold;   // GrantTerminalKillBonus (CombatManager.Terminals.cs:415・420)
            if (s.cmbGold != 0) rs.coins = s.gCoins + s.runGold;   // Rw.Gold (お金の品が足した金・gCoins はランの金から始めた)
            for (int cid = 0; cid < RunStOps.MaxCons; cid++)   // [F-cmb2] Tac.FromRun の逆 (T_RunMap)・〈行商人の見本箱〉の借り物と〈二度点きの燐寸〉の残し物は BattleEnd で消し済み
            {
                int k = T[T[TI.ItemBase] + TI.I_Tac + Tac.T_RunMap + cid]; if (k < 0) continue;
                int now = k < RestB.NK ? RestB.Count(ref s, k) : Tac.Cnt(ref s, k - RestB.NK);
                if (now != RunStOps.GetCons(ref rs, cid)) RunStOps.SetCons(ref rs, cid, now);
            }
            {   // [F-cmb2] TimedEffectManager: CombatStart (戦闘の頭)・CombatEnd/OnRoll/OnTurnEnd (OnCombatEnd) の効果は 1 戦闘で 1 減る (0 で消える)
                int bt = B[B_Timed];
                for (int i = 0; i < 16; i++)
                {
                    int n = RunStOps.GetTimedBuff(ref rs, i);
                    if (n > 0 && (B[bt + i] & TSprout) != 0 && rs.crownProvisionLocked == 0) rs.provision = rs.provision + 1 < rs.provisionCap ? rs.provision + 1 : rs.provisionCap;   // ProvisionSystem.Recover(run, 1)
                    if (n > 0 && (B[bt + i] & TDec) != 0) RunStOps.SetTimedBuff(ref rs, i, n - 1);
                    n = RunStOps.GetTimedDebuff(ref rs, i); if (n > 0 && (B[bt + 16 + i] & TDec) != 0) RunStOps.SetTimedDebuff(ref rs, i, n - 1);
                }
            }
            // FinishCombat (Finish.cs:122-128)
            rs.stepsSinceBattle = 0;
            bool won = s.php > 0 && s.ehp <= 0;
            if (s.ehp <= 0 && Fx.Owns(ref s, AxHeat.Hope) && s.hTotal >= ItemSystem.PassiveSkills.Effects.HopeShard.NeedBursts) { rs.pmax += ItemSystem.PassiveSkills.Effects.HopeShard.MaxHp; rs.php = rs.php + ItemSystem.PassiveSkills.Effects.HopeShard.MaxHp < rs.pmax ? rs.php + ItemSystem.PassiveSkills.Effects.HopeShard.MaxHp : rs.pmax; }   // [F-run] run.playerHP も +2 (HeatEffects.cs:187・CombatEnd の行の HP)   // [F-cmb2] 〈燐晶〉の OnBattleEnd (HeatEffects.cs:185・Rw.Won = 敵の HP ≤ 0 だけ = 相討ちでも・run の HP は HandleCombatEnd が書く)
            if (won && Fx.Owns(ref s, AxShield.Pulseless)) rs.pulselessHeartShield += ItemSystem.PassiveSkills.Effects.PulselessHeart.PerWin;
            if (rs.chal.diff != 0 && s.cx.fled == 0)
            {
                int vSt = T[TI.EnemyBase + s.eIdx * TI.EnemyStride + TI.E_VStage];
                Chal.RecordCombatProg(ref rs, vSt > 0 ? 1 : 0, vSt, s.ehp, s.emax, s.eBoss, won ? 1 : 0);
            }
            if (diag.Length > 1) DiagGpu.FlushCombat(ref s, ref rs, diag);
        }

        /// <summary>入口 (基本の札だけの山札)。 runs[first + 糸 ÷ 32] を回す。</summary>
        public static void KernelRunBasic(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int mode, int traceOn, ArrayView<St> cs, ArrayView<int> ca, int slice)
            => Run(T, K, B, runs, idx, outp, trace, count, mode, traceOn, false, cs, ca, slice);
        /// <summary>入口 (基本でない札を持つ山札・端子の流れ)。</summary>
        public static void KernelRunTerm(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int mode, int traceOn, ArrayView<St> cs, ArrayView<int> ca, int slice)
            => Run(T, K, B, runs, idx, outp, trace, count, mode, traceOn, true, cs, ca, slice);

        /// <summary>[速さ] 常駐ワープが仕事キュー qHead[0] から戦闘を順に引き抜いて終わりまで回す (Windows の TDR 避けで maxNs を超えたら 4 ターン境目で cs/ca に退避して帰る)。</summary>
        public static void KernelRunBasicQ(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int traceOn, ArrayView<St> cs, ArrayView<int> ca, ArrayView<int> qHead, ulong maxNs, ArrayView<ulong> diag)
            => RunQBasic(T, K, B, runs, idx, outp, trace, count, traceOn, true, cs, ca, qHead, maxNs, diag);
        public static void KernelRunTermQ(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int traceOn, ArrayView<St> cs, ArrayView<int> ca, ArrayView<int> qHead, ulong maxNs, WireCtx wc)
            => RunQTerm(T, K, B, runs, idx, outp, trace, count, traceOn, true, cs, ca, qHead, maxNs, wc, wc.Diag);
        /// <summary>[速さ・Linux/Blackwell] TDR 退避 (cs/ca 読み書き・ターン境目の時計) を完全に外した常駐ワープ版。</summary>
        public static void KernelRunBasicQL(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int traceOn, ArrayView<St> cs, ArrayView<int> ca, ArrayView<int> qHead, ulong maxNs, ArrayView<ulong> diag)
            => RunQBasic(T, K, B, runs, idx, outp, trace, count, traceOn, false, cs, ca, qHead, 0UL, diag);
        public static void KernelRunTermQL(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int traceOn, ArrayView<St> cs, ArrayView<int> ca, ArrayView<int> qHead, ulong maxNs, WireCtx wc)
            => RunQTerm(T, K, B, runs, idx, outp, trace, count, traceOn, false, cs, ca, qHead, 0UL, wc, wc.Diag);

        // [区切り] 1 回の起動で 1 戦闘を slice ターンまで進め、 終わらなければ St とランの数えを global (cs・ca・ランの番号ごと) に置いて帰る。 次の巡の起動が続きから回す。
        //   ターンの境目の状態は St (共有メモリーに置く唯一の物) と下の数えだけ。 Init (RunSt にも書く) は 1 回目だけ・Finish は最後だけ。 slice = 0 なら区切らない (今まで通り)。
        public const int CA_On = 0, CA_G = 1, CA_Dmg = 2, CA_Nt = 3, CA_Nd = 4, CA_Nk = 5, CA_H0 = 6 /* 戦闘の頭の値 6 つ (OutPdef〜OutDice) */, CaW = 12;
        /// <summary>毎ターンの記録の幅 (CmbRef.NoteTurn と同じ並び: ターン・自HP・敵HP・シールド・充電・会心の数え・切りの数え)。</summary>
        public const int TrW = 13;

        static void Run(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int mode, int traceOn, bool term, ArrayView<St> cs, ArrayView<int> ca, int slice)
        {
            int ii = Grid.GlobalIndex.X >> 5;
            int lane = Warp.LaneIdx;
            if (ii >= count) return;
            int r = idx[ii];
            ref St s = ref SharedMemory.Allocate<St>(1)[0];
            ref RunSt rs = ref runs[r];
            long cb = (long)r * CaW;
            bool resume = slice > 0 && ca[cb + CA_On] != 0;
            int g, aBlk = 0, aBlkN = 0, aDmg, aNt, aNd, aNk;   // [F-run] ランの航行の見積りの数え (Turn.cs:1406 blockSeen・1807 AccumulateRunCombatTotals)
            int h0, h1, h2, h3, h4, h5;   // 戦闘の頭の値 (OutPdef〜OutDice・Init の直後の値・書くのは戦闘の終わり)
            if (!resume)
            {
                Init(ref s, ref rs, T, K, B);
                s.tBot = 0;
                h0 = T[TI.PlayerDefBase] + s.defW; h1 = s.penBase; h2 = (int)Interop.FloatAsInt(s.critBase); h3 = s.php; h4 = s.ehp; h5 = s.nd;
                g = 0; aDmg = 0; aNt = 0; aNd = 0; aNk = 0;
            }
            else
            {
                s = cs[r];   // 32 本が同じ値を共有メモリーへ写す (Init の s = default と同じ形)
                g = ca[cb + CA_G]; aDmg = ca[cb + CA_Dmg]; aNt = ca[cb + CA_Nt]; aNd = ca[cb + CA_Nd]; aNk = ca[cb + CA_Nk];
                h0 = ca[cb + CA_H0]; h1 = ca[cb + CA_H0 + 1]; h2 = ca[cb + CA_H0 + 2]; h3 = ca[cb + CA_H0 + 3]; h4 = ca[cb + CA_H0 + 4]; h5 = ca[cb + CA_H0 + 5];
            }
            // [計測] traceOn == −1 (GPUSIM_CMB_TIME): 1 戦闘 (区切った時は 1 区切り) の長さと配線の判断の時間を outp の空き (OutTimeUs・OutBotUs) へ。 結果には使わない
            s.tmOn = traceOn == -1 ? 1 : 0;
            ulong tc0 = s.tmOn != 0 ? GTimer.Now() : 0;
            bool farm = rs.depth == MapSystem.FreeMove.FloorPlan.FarmFloor;   // [F-run]
            int lim = slice > 0 ? g + slice : SimKernel.MaxTrace;
            if (s.cmbStop == 0)
                for (; g < SimKernel.MaxTrace && g < lim && s.done == 0; g++)
                {
                    SimKernel.Turn(ref s, s.eIdx, T, K, mode, 1, lane, trace, traceOn >= 2 && g == traceOn - 2 ? (long)count * SimKernel.MaxTrace * TrW + (long)ii * T[TI.DbgStride] : -1, term);   // [F-run] 調べ: traceOn = ターン + 1 ならそのターンの候補ごとの効用を記録の後ろへ
                    if (s.earlyWin == 0 && !farm) { aDmg += s.kHpLoss + s.kRefl; if (s.eBoss == 0) { aNt++; aNd += s.lastPD > 0 ? s.lastPD : 0; aNk += s.kHpLoss + s.kRefl > 0 ? s.kHpLoss + s.kRefl : 0; } }   /* [parity 2026-12-12] 〈シールド反射〉も playerDamageThisTurn (Turn.cs:1565) */   // [F-run] shortcut: 被ダメ = 敵から受けた HP (ダウンの削りは数えない)
                    if (traceOn > 0 && lane == 0)
                    {
                        long tb = ((long)ii * SimKernel.MaxTrace + g) * TrW;
                        trace[tb] = s.turn; trace[tb + 1] = s.php; trace[tb + 2] = s.ehp; trace[tb + 3] = s.shield; trace[tb + 4] = s.charge; trace[tb + 5] = s.cCrit; trace[tb + 6] = s.cShuffle;
                        trace[tb + 7] = s.eTotal; trace[tb + 8] = s.blockTurn; trace[tb + 9] = s.kEnemyAtk; trace[tb + 10] = s.kPreDef; trace[tb + 11] = s.kHpLoss; trace[tb + 12] = s.healTot;
                    }
                }
            long oo = (long)ii * OutW;
            if (slice > 0 && s.cmbStop == 0 && s.done == 0 && g < SimKernel.MaxTrace)
            {   // [区切り] まだ終わらない: 状態を置いて帰る (Finish しない・RunSt に触らない)
                if (lane != 0) return;
                cs[r] = s;
                ca[cb + CA_On] = 1; ca[cb + CA_G] = g; ca[cb + CA_Dmg] = aDmg; ca[cb + CA_Nt] = aNt; ca[cb + CA_Nd] = aNd; ca[cb + CA_Nk] = aNk;
                ca[cb + CA_H0] = h0; ca[cb + CA_H0 + 1] = h1; ca[cb + CA_H0 + 2] = h2; ca[cb + CA_H0 + 3] = h3; ca[cb + CA_H0 + 4] = h4; ca[cb + CA_H0 + 5] = h5;
                outp[oo + OutPending] = 1;
                if (s.tmOn != 0) { outp[oo + OutTimeUs] = (int)((GTimer.Now() - tc0) / 1000UL); outp[oo + OutBotUs] = 0; }   // [計測] 区切りの長さ (配線の判断は終わりにまとめて)
                return;
            }
            int ks = s.fxOver != 0 ? s.fxOver : 0;
            if (s.cmbStop == 0 && s.done == 0) s.cmbStop |= S_Turns;
            if (lane != 0) return;
            if (slice > 0) ca[cb + CA_On] = 0;
            outp[oo + OutPending] = 0;
            outp[oo + OutPdef] = h0; outp[oo + OutPen] = h1; outp[oo + OutCrit] = h2; outp[oo + OutPhp0] = h3; outp[oo + OutEhp0] = h4; outp[oo + OutDice] = h5;
            if (s.tmOn != 0) { outp[oo + OutTimeUs] = (int)((GTimer.Now() - tc0) / 1000UL); outp[oo + OutBotUs] = (int)(s.tBot / 1000UL); }   // [計測]
            Finish(ref s, ref rs, T, B, outp, oo, ks);
            if (!farm) { aBlk = s.rBlk; aBlkN = s.rBlkN; }   // [F-run]
            if (s.cmbStop == 0 && ks == 0) { rs.blockSeenSum += aBlk; rs.blockSeenCount += aBlkN; rs.fightDamageSum += aDmg; rs.navTurns += aNt; rs.navDealt += aNd; rs.navTaken += aNk; }   // [F-run]
        }

        static void RunQBasic(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int traceOn, bool allowSave, ArrayView<St> cs, ArrayView<int> ca, ArrayView<int> qHead, ulong maxNs, ArrayView<ulong> diag)
        {
            int lane = Group.IdxX;
            ref St s = ref SharedMemory.Allocate<St>(1)[0];
            var sCtl = SharedMemory.Allocate<int>(2);
            if (count <= 0) return;
            bool canSave = allowSave && cs.Length > 1;
            ulong tKernel0 = allowSave && maxNs > 0 && lane == 0 ? GTimer.Now() : 0;
            for (int iter = 0; ; iter++)
            {
                if (lane == 0)
                {
                    bool stop = allowSave && iter > 0 && maxNs > 0 && (GTimer.Now() - tKernel0) >= maxNs;
                    sCtl[0] = !stop && qHead[0] < count ? Atomic.Add(ref qHead[0], 1) : -1;
                }
                Group.Barrier();
                int ii = sCtl[0];
                if (ii < 0 || ii >= count) break;

                int r = idx[ii];
                ref RunSt rs = ref runs[r];
                long cb = (long)r * CaW;
                bool resume = allowSave && canSave && ca[cb + CA_On] != 0;
                int g, aBlk = 0, aBlkN = 0, aDmg, aNt, aNd, aNk;
                int h0 = 0, h1 = 0, h2 = 0, h3 = 0, h4 = 0, h5 = 0;
                if (!resume)
                {
                    if (lane == 0)
                    {
                        InitLane0(ref s, ref rs, T, K, B);
                        s.tBot = 0;
                        h0 = T[TI.PlayerDefBase] + s.defW; h1 = s.penBase; h2 = (int)Interop.FloatAsInt(s.critBase); h3 = s.php; h4 = s.ehp; h5 = s.nd;
                    }
                    g = 0; aDmg = 0; aNt = 0; aNd = 0; aNk = 0;
                }
                else
                {
                    if (lane == 0)
                    {
                        LoadSavedSt(ref s, cs, r);
                        h0 = ca[cb + CA_H0]; h1 = ca[cb + CA_H0 + 1]; h2 = ca[cb + CA_H0 + 2]; h3 = ca[cb + CA_H0 + 3]; h4 = ca[cb + CA_H0 + 4]; h5 = ca[cb + CA_H0 + 5];
                    }
                    g = ca[cb + CA_G]; aDmg = ca[cb + CA_Dmg]; aNt = ca[cb + CA_Nt]; aNd = ca[cb + CA_Nd]; aNk = ca[cb + CA_Nk];
                }
                if (lane == 0) s.tmOn = traceOn == -1 ? 1 : 0;
                Group.Barrier();

                ulong tc0 = s.tmOn != 0 && lane == 0 ? GTimer.Now() : 0;
                bool farm = rs.depth == MapSystem.FreeMove.FloorPlan.FarmFloor;
                int paused = 0;
                if (s.cmbStop == 0)
                {
                    while (g < SimKernel.MaxTrace && s.done == 0)
                    {
                        SimKernel.Turn(ref s, s.eIdx, T, K, 0, 1, lane, trace, -1, false);
                        if (s.earlyWin == 0 && !farm) { aDmg += s.kHpLoss + s.kRefl; if (s.eBoss == 0) { aNt++; aNd += s.lastPD > 0 ? s.lastPD : 0; aNk += s.kHpLoss + s.kRefl > 0 ? s.kHpLoss + s.kRefl : 0; } }   /* [parity 2026-12-12] 〈シールド反射〉も playerDamageThisTurn (Turn.cs:1565) */
                        g++;
                        if (allowSave && (g & 3) == 0 && maxNs > 0 && canSave && s.done == 0 && g < SimKernel.MaxTrace)
                        {
                            if (lane == 0) sCtl[1] = (GTimer.Now() - tKernel0) >= maxNs ? 1 : 0;
                            Group.Barrier();
                            if (sCtl[1] != 0) { paused = 1; break; }
                        }
                    }
                }
                Group.Barrier();
                long oo = (long)ii * OutW;
                if (allowSave && paused != 0)
                {
                    if (lane == 0)
                    {
                        SaveSt(cs, r, ref s);
                        ca[cb + CA_On] = 1; ca[cb + CA_G] = g; ca[cb + CA_Dmg] = aDmg; ca[cb + CA_Nt] = aNt; ca[cb + CA_Nd] = aNd; ca[cb + CA_Nk] = aNk;
                        ca[cb + CA_H0] = h0; ca[cb + CA_H0 + 1] = h1; ca[cb + CA_H0 + 2] = h2; ca[cb + CA_H0 + 3] = h3; ca[cb + CA_H0 + 4] = h4; ca[cb + CA_H0 + 5] = h5;
                        outp[oo + OutPending] = 1;
                        if (s.tmOn != 0) { outp[oo + OutTimeUs] = (int)((GTimer.Now() - tc0) / 1000UL); outp[oo + OutBotUs] = 0; }
                        Atomic.Add(ref qHead[1], 1);
                    }
                    Group.Barrier();
                    continue;
                }
                int ks = s.done == 0 ? 0x100 : s.fxOver != 0 ? 0x200 : 0;
                if (lane == 0)
                {
                    if (allowSave && canSave) ca[cb + CA_On] = 0;
                    outp[oo + OutPdef] = h0; outp[oo + OutPen] = h1; outp[oo + OutCrit] = h2;
                    outp[oo + OutPhp0] = h3; outp[oo + OutEhp0] = h4; outp[oo + OutDice] = h5;
                    outp[oo + OutPending] = 0;
                    if (s.tmOn != 0) { outp[oo + OutTimeUs] = (int)((GTimer.Now() - tc0) / 1000UL); outp[oo + OutBotUs] = (int)(s.tBot / 1000UL); }
                    FinishDiag(ref s, ref rs, T, B, outp, oo, ks, diag);
                    if (!farm) { aBlk = s.rBlk; aBlkN = s.rBlkN; }
                    if (s.cmbStop == 0 && ks == 0) { rs.blockSeenSum += aBlk; rs.blockSeenCount += aBlkN; rs.fightDamageSum += aDmg; rs.navTurns += aNt; rs.navDealt += aNd; rs.navTaken += aNk; }
                }
                Group.Barrier();
            }
        }

        static void RunQTerm(ArrayView<int> T, ArrayView<ulong> K, ArrayView<int> B, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> trace, int count, int traceOn, bool allowSave, ArrayView<St> cs, ArrayView<int> ca, ArrayView<int> qHead, ulong maxNs, WireCtx wc, ArrayView<ulong> diag)
        {
            int lane = Group.IdxX;
            ref St s = ref SharedMemory.Allocate<St>(1)[0];
            var sCtl = SharedMemory.Allocate<int>(2);
            wc.SF = SharedMemory.Allocate<float>(UltraWireGpu.WF_Len);
            wc.SI = SharedMemory.Allocate<int>(UltraWireGpu.WI_Len);
            if (count <= 0) return;
            bool canSave = allowSave && cs.Length > 1;
            ulong tKernel0 = allowSave && maxNs > 0 && lane == 0 ? GTimer.Now() : 0;
            for (int iter = 0; ; iter++)
            {
                if (lane == 0)
                {
                    bool stop = allowSave && iter > 0 && maxNs > 0 && (GTimer.Now() - tKernel0) >= maxNs;
                    sCtl[0] = !stop && qHead[0] < count ? Atomic.Add(ref qHead[0], 1) : -1;
                }
                Group.Barrier();
                int ii = sCtl[0];
                if (ii < 0 || ii >= count) break;

                int r = idx[ii];
                ref RunSt rs = ref runs[r];
                long cb = (long)r * CaW;
                bool resume = allowSave && canSave && ca[cb + CA_On] != 0;
                int g, aBlk = 0, aBlkN = 0, aDmg, aNt, aNd, aNk;
                int h0 = 0, h1 = 0, h2 = 0, h3 = 0, h4 = 0, h5 = 0;
                if (!resume)
                {
                    if (lane == 0)
                    {
                        InitLane0(ref s, ref rs, T, K, B);
                        s.tBot = 0;
                        h0 = T[TI.PlayerDefBase] + s.defW; h1 = s.penBase; h2 = (int)Interop.FloatAsInt(s.critBase); h3 = s.php; h4 = s.ehp; h5 = s.nd;
                    }
                    g = 0; aDmg = 0; aNt = 0; aNd = 0; aNk = 0;
                }
                else
                {
                    if (lane == 0)
                    {
                        LoadSavedSt(ref s, cs, r);
                        h0 = ca[cb + CA_H0]; h1 = ca[cb + CA_H0 + 1]; h2 = ca[cb + CA_H0 + 2]; h3 = ca[cb + CA_H0 + 3]; h4 = ca[cb + CA_H0 + 4]; h5 = ca[cb + CA_H0 + 5];
                    }
                    g = ca[cb + CA_G]; aDmg = ca[cb + CA_Dmg]; aNt = ca[cb + CA_Nt]; aNd = ca[cb + CA_Nd]; aNk = ca[cb + CA_Nk];
                }
                if (wc.mode != 0 && lane == 0) UltraWireGpu.InitCombat(ref rs, wc);
                if (lane == 0) s.tmOn = traceOn == -1 ? 1 : 0;
                Group.Barrier();

                ulong tc0 = s.tmOn != 0 && lane == 0 ? GTimer.Now() : 0;
                bool farm = rs.depth == MapSystem.FreeMove.FloorPlan.FarmFloor;
                int paused = 0;
                if (s.cmbStop == 0)
                {
                    while (g < SimKernel.MaxTrace && s.done == 0)
                    {
                        SimKernel.TurnTermW(ref s, s.eIdx, T, K, 0, 1, lane, trace, -1, r, wc);
                        if (s.earlyWin == 0 && !farm) { aDmg += s.kHpLoss + s.kRefl; if (s.eBoss == 0) { aNt++; aNd += s.lastPD > 0 ? s.lastPD : 0; aNk += s.kHpLoss + s.kRefl > 0 ? s.kHpLoss + s.kRefl : 0; } }   /* [parity 2026-12-12] 〈シールド反射〉も playerDamageThisTurn (Turn.cs:1565) */
                        g++;
                        if (allowSave && (g & 3) == 0 && maxNs > 0 && canSave && s.done == 0 && g < SimKernel.MaxTrace)
                        {
                            if (lane == 0) sCtl[1] = (GTimer.Now() - tKernel0) >= maxNs ? 1 : 0;
                            Group.Barrier();
                            if (sCtl[1] != 0) { paused = 1; break; }
                        }
                    }
                }
                Group.Barrier();
                long oo = (long)ii * OutW;
                if (allowSave && paused != 0)
                {
                    if (lane == 0)
                    {
                        SaveSt(cs, r, ref s);
                        ca[cb + CA_On] = 1; ca[cb + CA_G] = g; ca[cb + CA_Dmg] = aDmg; ca[cb + CA_Nt] = aNt; ca[cb + CA_Nd] = aNd; ca[cb + CA_Nk] = aNk;
                        ca[cb + CA_H0] = h0; ca[cb + CA_H0 + 1] = h1; ca[cb + CA_H0 + 2] = h2; ca[cb + CA_H0 + 3] = h3; ca[cb + CA_H0 + 4] = h4; ca[cb + CA_H0 + 5] = h5;
                        outp[oo + OutPending] = 1;
                        if (s.tmOn != 0) { outp[oo + OutTimeUs] = (int)((GTimer.Now() - tc0) / 1000UL); outp[oo + OutBotUs] = 0; }
                        Atomic.Add(ref qHead[1], 1);
                    }
                    break;
                }
                if (lane == 0)
                {
                    int ks = s.fxOver != 0 ? s.fxOver : 0;
                    if (s.cmbStop == 0 && s.done == 0) s.cmbStop |= S_Turns;
                    if (allowSave && resume) ca[cb + CA_On] = 0;
                    outp[oo + OutPending] = 0;
                    outp[oo + OutPdef] = h0; outp[oo + OutPen] = h1; outp[oo + OutCrit] = h2; outp[oo + OutPhp0] = h3; outp[oo + OutEhp0] = h4; outp[oo + OutDice] = h5;
                    if (s.tmOn != 0) { outp[oo + OutTimeUs] = (int)((GTimer.Now() - tc0) / 1000UL); outp[oo + OutBotUs] = (int)(s.tBot / 1000UL); }
                    FinishDiag(ref s, ref rs, T, B, outp, oo, ks, diag);
                    if (!farm) { aBlk = s.rBlk; aBlkN = s.rBlkN; }
                    if (s.cmbStop == 0 && ks == 0) { rs.blockSeenSum += aBlk; rs.blockSeenCount += aBlkN; rs.fightDamageSum += aDmg; rs.navTurns += aNt; rs.navDealt += aNd; rs.navTaken += aNk; }
                }
                Group.Barrier();
            }
        }
    }
}
