// 段取り 5 (流れ F・担当 ev): イベントの部屋 (Super の BOT つき) の GPU 版。 入口は EventRoom.Step (局面ごとに 1 回・本物の AutoRunner の Step と同じ粒・すべてインライン)。
//   EventEncounter: AutoRunner.DoEvent (PickSafeChoice → GameManager.ResolveEventChoice / ConfirmEventEncounter) を 1 Step。
//   BattleResult で PostCombat が SEventWin で止めた所: ConfirmBattleResult の「イベントの戦闘の勝利の後の効果」→ MapNavigation。
// 地図の事実 (捕捉の見込み・追跡者・前線・嵐・明かせる点の数) は EvMap で受け取る (区切りの突き合わせは本物から付け札で・ランの通しは地図の担当が MapSt から埋める)。
// 地図を動かす事 (航行の効果・ターンを進める・不安定化) は合図 (s.ev.pendTurns / nav0 / nav1 / inst*) だけ残す (取りまとめ役が FreeMapGpu で回す)。
using System;
using System.Collections.Generic;
using System.Reflection;
using ILGPU;
using GameLoop;
using EventSystem;
using AutoTest;

namespace GpuSim
{
    /// <summary>イベントの部屋の局面をまたぐ状態 ([F-ev]・EvSt の続き)。</summary>
    public partial struct EvSt
    {
        public int obsEv;         // [F-run] 〈さびれた観測所〉が当たった時に出す版のイベントの番号 + 1 (ランの外の記録 ObservatoryState から・ホストがランごとに入れる・0 = 分からない / 写しを持つ = 止める)
        public int resolved;      // GameManager.eventChoiceResolved
        public int lastRes;       // AutoRunner._lastResolvedEvent (イベントの番号・-1 = null)
        public int stuck;         // AutoRunner._eventStuckCount
        public int bossAsh;       // GameManager._bossAfterAshBase
        public int pendTurns;     // EventEncounter.PendingTurns (地図へ戻った時に進める)
        public int nav0, nav1;    // EventEncounter.PendingNav の選択肢 (全体の選択肢の番号・-1 = なし・-2 = 3 つ以上)
        public int postCh;        // PendingPostCombatEffects の選択肢 (-1 = なし)
        public int evCombat;      // GameManager.returnToMapAfterEventCombat
        public int tieSeed, tieDraws;   // AutoRunner._rng (System.Random(seed) を何回引いたか)
        public int gainCounted;   // GameManager._eventGainCounted
        public int instPts;       // 不安定化の点 (天幕の半分を引いた後・地図の担当が FreeMapGpu.AddInstability へ足して 0 に戻す)
        public int enemy;         // イベントの戦闘の敵 (EventRoomTables.EnemyNames の番号 + 1)
        public int stop;          // 見張りで止めた理由 (EventRoom.S*)
        public int ashRevisit;    // AshBaseEvent.AshKingBeatenEver (ランの外の記録・〈灰に埋もれた基地〉の版)
        public int stopTy;        // 止めた効果の種類 (EventEffectType・点を付ける所で知らない種類は 100 + 種類)
        public float sc0, sc1, sc2, sc3, sc4, sc5, sc6, sc7;   // 最後に点を付けた選択肢の素の点 (EventChoiceScorer.Score・突き合わせの手がかり)
    }

    /// <summary>地図の事実 (FreeMapSim から・地図の無い層は flags = 0)。</summary>
    public struct EvMap
    {
        public int flags;         // EventRoom.M*
        public int etaTurns, etaWho, hopsFoe, toGoal, supplies;
        public ulong reveal, scout;   // 距離 1..8 の新しく分かる点の数 (8 bit × 8・距離 r は byte r-1)
    }

    public static class EVI
    {
        // 頭 (int / float bits)
        public const int K_Explore = 0, K_AimEnd2 = 1, K_BlockCredit = 2, K_HpPerSupply = 3, K_FoeNear = 4, K_Detect = 5, K_MoveSupply = 6, K_FrontEvery = 7,
            K_LiftW = 8, K_TermPtPrice = 9, K_RemovePrice = 10, K_MinDeck = 11, K_ObsCopyHeld = 12, K_DieSwapN = 13, K_StormRules = 14,
            K_PursChased = 15, K_PursNear = 16, K_MapLowMul = 17, K_MatSomeAt = 18, K_MatSomeMul = 19, K_MatManyAt = 20, K_MatManyMul = 21,
            O_Ch = 22, O_Ev = 23, O_Eff = 24, O_Enemy = 25, O_Hit = 26, O_DieAll = 27, N_DieAll = 28, O_V = 29, K_SkipPct = 30, N_Terms = 31, O_Faces = 32, K_Tent = 33, K_TentActions = 34, K_InstTake = 35, K_InstWin = 36, K_Vane = 37, K_VaneGold = 38, K_VaneCalm = 39, K_AshFirst = 40, K_AshRevisit = 41, K_AshDepth = 42, K_ObsChance = 43, H_N = 44;
        // 選択肢ごと
        public const int ChStride = 4, CS_Flags = 0, CS_Turn = 1, CS_Lift = 2;
        public const int CF_Leave = 1, CF_Truth = 2, CF_Post = 4, CF_Nav = 8, CF_ObsCopy = 16;
        // イベントごと
        public const int EvStride = 2, ES_Flags = 0;
        public const int EF_Ash = 1, EF_Obs = 2;
        // 効果ごと (全体の効果の番号)
        public const int FF_HasParam = 1;
        // 値段の定数 (EventChoiceScorer・float bits)
        public const int V_PricePass = 0, V_PriceCons = 1, V_PriceHp = 2, V_PriceMat = 3, V_PriceProvMin = 4, V_HpLoss = 5, V_ProvLow = 6,
            V_TurnPatrol = 7, V_TurnNoFoe = 8, V_TurnChased = 9, V_CaughtBody = 10, V_CaughtFam = 11, V_Timed = 12, V_GainFlag = 13, V_DiscFlag = 14,
            V_Armor = 15, V_Combat = 16, V_Elite = 17, V_Lethal = 18, V_Unavail = 19, V_ObsCopy = 20, V_Reveal = 21, V_Scout = 22, V_Supply = 23,
            V_ShakeChased = 24, V_ShakeNear = 25, V_PushPatrol = 26, V_FrontStep = 27, V_OfferExtra = 28, V_Trade = 29, V_Forge = 30, V_ShopAhead = 31,
            V_RestUse = 32, V_FlagOwned = 33, V_Combat2 = 34, V_Elite16 = 35, V_ShakeBody = 36, V_PushChased = 37, V_PullBody = 38, V_N = 40;
    }

    public static class EventRoom
    {
        // 地図の事実のビット
        public const int MMap = 1, MFoe = 2, MEta = 4, MOutside = 8, MStorm = 16, MInStorm = 32, MWeather = 64, MFrontArrived = 128,
            MFrontNegInf = 256, MInFront = 512, MInstMode = 1024, MMapLow = 2048;
        // 止めた理由
        public const int SObs = 1, SCursedDie = 2, SEffect = 3, SOffer = 4, STerms = 5, SEnemy = 6, SPhase = 7, SNoEvent = 8, SRandom = 9, SDieN = 10, SBoss = 11, SNav = 12;
        public const int NStops = 13;
        public static readonly string[] StopNames = { "-", "観測所", "呪物の賽", "移していない効果", "提示が 8 を超える", "端子の提示が 4 を超える", "敵が決まらない", "局面",
            "イベントが無い", "振り直しの抽選", "賽の提示", "ボス戦へ (安全弁)", "航行の効果が 3 つ以上" };

        static float Fv(ArrayView<int> EV, int k) => Interop.IntAsFloat((uint)EV[EV[EVI.O_V] + k]);
        static float Fk(ArrayView<int> EV, int k) => Interop.IntAsFloat((uint)EV[k]);
        static int Stop(ref RunSt s, int why) { s.ev.stop = why; return why; }

        // ── 表の読み ──
        static int ChO(int ch, ArrayView<int> ET) => ET[ETI.O_Choices] + ch * ETI.ChStride;
        static int EfO(int ef, ArrayView<int> ET) => ET[ETI.O_Effects] + ef * ETI.EffStride;
        static int EvO(int ei, ArrayView<int> ET) => ET[ETI.O_Events] + ei * ETI.EvStride;
        static int ChFlags(int ch, ArrayView<int> EV) => EV[EV[EVI.O_Ch] + ch * EVI.ChStride + EVI.CS_Flags];

        static float Prog(ref RunSt s, ArrayView<int> RT)
        {
            int fl = s.currentFloor < 0 ? 0 : s.currentFloor > 5 ? 5 : s.currentFloor;
            return Interop.IntAsFloat((uint)RT[RT[RTI.O_ProgPriceMul] + fl]);
        }

        // ── 捕捉の見込み (EventEncounter.CatchEtaNow) ──
        static bool EtaValid(EvMap m) => (m.flags & MEta) != 0;
        static bool WouldBeCaught(EvMap m, int turns) => turns > 0 && EtaValid(m) && m.etaTurns <= turns;

        // ── AutoRunner.EstimateFloorMaxHit (M1: 挑戦カード〈猛攻〉/〈強欲〉の戦闘外倍率を適用) ──
        static int FloorMaxHit(ref RunSt s, ArrayView<int> EV)
        {
            int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
            int worst = EV[EV[EVI.O_Hit] + d];
            if (s.chal.diff != 0 && worst > 0)
                worst = FX.RoundEven(FX.Mul((float)worst, Chal.OutOfCombatAtkMul(ref s)));
            float ratio = Fk(EV, EVI.K_BlockCredit);
            if (ratio > 0f && worst > 0)
            {
                float avg = s.blockSeenCount > 0 ? FX.Div((float)s.blockSeenSum, (float)s.blockSeenCount) : 0f;
                int w = FX.RoundEven(FX.Sub((float)worst, FX.Mul(avg, ratio)));
                worst = w > 1 ? w : 1;
            }
            return worst;
        }

        /// <summary>EventEffectRoles.DieRollChance (2 個振り 5 種 + 旧 1 個振り互換)。</summary>
        static float DieChance(ref RunSt s, int kind, int target, ArrayView<int> EV)
        {
            int o = EV[EV[EVI.O_Faces] + s.equippedDiceId * 2], n = EV[EV[EVI.O_Faces] + s.equippedDiceId * 2 + 1];
            if (n <= 0) return 0f;
            int ok = 0;
            if (kind <= 0)
            {
                for (int i = 0; i < n; i++) if (EV[o + i] >= target) ok++;
                return FX.Div((float)ok, (float)n);
            }
            for (int i = 0; i < n; i++)
            {
                int d1 = EV[o + i];
                for (int j = 0; j < n; j++)
                    if (EventGpu.EvalDieRoll2(d1, EV[o + j], kind, target)) ok++;
            }
            return FX.Div((float)ok, (float)(n * n));
        }

        // ── 選べるか (EventChoice.UnavailableReason / Selectable) ──
        static bool EffectHappens(ref RunSt s, int eo, int chFl, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV)
        {
            int ty = ET[eo + ETI.EF_Type];
            bool map = (m.flags & MMap) != 0, foe = (m.flags & MFoe) != 0;
            if (ty == EventGpu.ET_TradePassive) return (chFl & ETI.ChF_Trade) != 0 && EventGpu.CanTradePassive(ref s, RT);
            if (ty == EventGpu.ET_ForgeWeapon) return (chFl & ETI.ChF_Forge) != 0 && RunFlow.WeaponUpgradeCost(ref s, RT) != int.MaxValue;
            if (ty == EventGpu.ET_RemoveTerminal) return s.deckCount > EV[EVI.K_MinDeck];
            if (ty == EventGpu.ET_RevealMap || ty == EventGpu.ET_RevealEnc || ty == EventGpu.ET_RevealSup || ty == EventGpu.ET_Shortcut) return map;
            if (ty == EventGpu.ET_ShakeOff || ty == EventGpu.ET_PushPursuer || ty == EventGpu.ET_PullPursuer) return map && foe;
            if (ty == EventGpu.ET_ShiftFront)
            {
                if (EV[EVI.K_StormRules] != 0) return map && (m.flags & MStorm) != 0;
                if (!map || (m.flags & MWeather) == 0) return false;
                if (ET[eo + ETI.EF_Amount] < 0 && (m.flags & MFrontArrived) == 0) return false;
                return true;
            }
            return true;
        }

        static bool IsAvailable(ref RunSt s, int ch, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV)
        {
            if (!EventGpu.RequirementMet(ref s, ch, RT, ET)) return false;
            int co = ChO(ch, ET);
            if (s.coins < ET[co + ETI.CH_GoldCost]) return false;
            if (s.provision < ET[co + ETI.CH_ProvCost]) return false;
            int mCost = ET[co + ETI.CH_MatCost];
            int cfl = ET[co + ETI.CH_Flags];
            if ((cfl & ETI.ChF_Forge) != 0) { int wc = RunFlow.WeaponUpgradeCost(ref s, RT); if (wc != int.MaxValue) mCost += wc; }
            if (s.weaponMaterials < mCost) return false;
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            int ben = 0, hap = 0;
            for (int k = 0; k < eCnt; k++)
            {
                int eo = EfO(eOff + k, ET);
                if ((ET[eo + ETI.EF_Flags] & ETI.EfF_Benefit) == 0) continue;
                ben++;
                if (EffectHappens(ref s, eo, cfl, m, RT, ET, EV)) hap++;
            }
            return ben == 0 || hap > 0;
        }

        static int SelectableMask(ref RunSt s, int ei, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV)
        {
            int o = EvO(ei, ET);
            int chOff = ET[o + ETI.EV_ChOff], chCnt = ET[o + ETI.EV_ChCnt];
            int avail = 0;
            for (int i = 0; i < chCnt; i++) if (IsAvailable(ref s, chOff + i, m, RT, ET, EV)) avail |= 1 << i;
            if (avail != 0) return avail;
            int fb = 0;
            for (int i = 0; i < chCnt; i++) if (EventGpu.RequirementMet(ref s, chOff + i, RT, ET)) fb |= 1 << i;
            return fb;
        }

        // ── EventChoiceScorer ──
        static float ProvPrice(float hpPrice, ArrayView<int> EV)
        {
            float p = FX.Mul(Fk(EV, EVI.K_HpPerSupply), hpPrice);
            float mn = Fv(EV, EVI.V_PriceProvMin);
            return mn > p ? mn : p;
        }

        static int StormWaitDmg(ref RunSt s, int turns, EvMap m)
        {
            if (turns <= 0 || (m.flags & MMap) == 0 || (m.flags & MInStorm) == 0) return 0;
            int perTurn = s.depth == 1 ? MapSystem.FreeMove.FreeMapParams.StormHpDepth1 : MapSystem.FreeMove.FreeMapParams.StormHp;
            return perTurn * turns;
        }

        static float TurnsScore(ref RunSt s, int turns, bool shaken, int pushed, EvMap m, float hpPrice, ArrayView<int> EV)
        {
            if (turns <= 0) return 0f;
            if ((m.flags & MMap) == 0) return 0f;
            bool valid = EtaValid(m); int et = m.etaTurns;
            if (shaken) valid = false;
            else if (valid && pushed > 0) et += pushed;
            float baseSc;
            if (valid)
            {
                if (et <= turns)
                {
                    float hpPct = FX.Div((float)s.php, (float)(s.pmax > 1 ? s.pmax : 1));
                    float caught = m.etaWho == 2 ? Fv(EV, EVI.V_CaughtFam) : Fv(EV, EVI.V_CaughtBody);
                    float mul = 1f; if (hpPct < 0.65f) mul = 1.8f;
                    baseSc = FX.Add(FX.Mul(caught, mul), FX.Mul(Fv(EV, EVI.V_TurnChased), (float)(et - 1)));
                }
                else baseSc = FX.Mul(Fv(EV, EVI.V_TurnChased), (float)turns);
            }
            else
            {
                float per = Fv(EV, EVI.V_TurnNoFoe);
                if ((m.flags & MFoe) != 0 && (m.flags & MOutside) == 0) per = Fv(EV, EVI.V_TurnPatrol);
                baseSc = FX.Mul(per, (float)turns);
            }
            int stormDmg = StormWaitDmg(ref s, turns, m);
            if (stormDmg > 0)
            {
                int hp = s.php, maxHP = s.pmax > 1 ? s.pmax : 1;
                float hpPct = FX.Div((float)hp, (float)maxHP);
                float w = FX.Mul(hpPrice, Fv(EV, EVI.V_HpLoss));
                if (hpPct < 0.35f) w = FX.Mul(w, 2.5f);
                if (hp - stormDmg <= 0) w = FX.Mul(w, 6.0f);
                else if ((float)(hp - stormDmg) <= FX.Mul((float)maxHP, 0.15f)) w = FX.Mul(w, 3.0f);
                baseSc = FX.Add(baseSc, FX.Mul((float)(-stormDmg), w));
            }
            return baseSc;
        }

        static int RevealCount(ulong packed, int range)
        {
            if (range <= 0) return 0;
            int r = range > 8 ? 8 : range;
            return (int)((packed >> ((r - 1) * 8)) & 0xFFUL);
        }

        static float OfferTermScore(ref RunSt s, bool rare, int amt, float prog, ArrayView<int> RT, ArrayView<int> EV)
        {
            int nT = RT[RTI.N_Terms], tb = RT[RTI.O_Terms];
            float sum = 0f; int n = 0;
            for (int tid = 0; tid < nT; tid++)
            {
                int fl = RT[tb + tid * RTI.TermStride + RTI.TF_Flags];
                if ((fl & (RTI.TFlagBasic | RTI.TFlagUpgraded | RTI.TFlagRetired)) != 0) continue;
                if (((fl & RTI.TFlagRare) != 0) != rare) continue;
                sum = FX.Add(sum, TermBot.BaseScore(ref s, tid, RT));
                n++;
            }
            if (n == 0) return 0f;
            int ex = amt - 1; if (ex < 0) ex = 0;
            return FX.Mul(FX.Mul(FX.Mul(FX.Div(sum, (float)n), Fk(EV, EVI.K_TermPtPrice)), prog), FX.Add(1f, FX.Mul(Fv(EV, EVI.V_OfferExtra), (float)ex)));
        }

        /// <summary>EventChoiceScorer.ScoreEffect の葉 (Probability / DieRoll 以外)。 shaken / pushed = Score の _turnShaken / _turnPushed。</summary>
        static float ScoreLeaf(ref RunSt s, int eo, bool shaken, int pushed, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ref int unk)
        {
            int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
            int paramId = ET[eo + ETI.EF_ParamId], extra = ET[eo + ETI.EF_Extra];
            float prog = Prog(ref s, RT);
            float hpPrice = FX.Mul(Fv(EV, EVI.V_PriceHp), prog);
            float provPrice = ProvPrice(hpPrice, EV);
            float passPrice = FX.Mul(Fv(EV, EVI.V_PricePass), prog);
            float consPrice = FX.Mul(Fv(EV, EVI.V_PriceCons), prog);
            int hp = s.php, maxHP = s.pmax > 1 ? s.pmax : 1;
            float hpPct = FX.Div((float)hp, (float)maxHP);
            int provV = s.provision, provCap = s.provisionCap > 1 ? s.provisionCap : 1;
            bool map = (m.flags & MMap) != 0, foe = (m.flags & MFoe) != 0, eta = EtaValid(m), outside = (m.flags & MOutside) != 0;
            switch (ty)
            {
                case EventGpu.ET_None: return 0f;
                case EventGpu.ET_GoldDelta:
                {
                    float w = 1f;
                    if (s.coins < 8) w = FX.Mul(w, 1.6f); else if (s.coins > 40) w = FX.Mul(w, 0.7f);
                    return FX.Mul((float)amt, w);
                }
                case EventGpu.ET_HpDelta:
                {
                    if (amt >= 0)
                    {
                        float w = hpPrice;
                        if (hpPct < 0.35f) w = FX.Mul(w, 2.2f); else if (hpPct > 0.85f) w = FX.Mul(w, 0.4f);
                        int room = maxHP - hp; if (room < 0) room = 0;
                        int eff = amt < room ? amt : room;
                        return FX.Mul((float)eff, w);
                    }
                    int dmg = -amt;
                    float wl = FX.Mul(hpPrice, Fv(EV, EVI.V_HpLoss));
                    if (hpPct < 0.35f) wl = FX.Mul(wl, 2.5f);
                    if (hp - dmg <= 0) wl = FX.Mul(wl, 6.0f);
                    else if ((float)(hp - dmg) <= FX.Mul((float)maxHP, 0.15f)) wl = FX.Mul(wl, 3.0f);
                    return FX.Mul((float)(-dmg), wl);
                }
                case EventGpu.ET_HpFullHeal:
                {
                    int gain = maxHP - hp; if (gain < 0) gain = 0;
                    float w = hpPrice;
                    if (hpPct < 0.35f) w = FX.Mul(w, 2.2f);
                    return FX.Mul((float)gain, w);
                }
                case EventGpu.ET_HpSetTo:
                {
                    int delta = amt - hp;
                    if (delta >= 0) return FX.Mul((float)delta, hpPrice);
                    int dmg = -delta;
                    float w = FX.Mul(hpPrice, Fv(EV, EVI.V_HpLoss));
                    float thr = FX.Mul((float)maxHP, 0.15f); if (thr < 1f) thr = 1f;
                    if (amt <= 0) w = FX.Mul(w, 8f);
                    else if ((float)amt <= thr) w = FX.Mul(w, 6f);
                    return FX.Mul((float)(-dmg), w);
                }
                case EventGpu.ET_HpHalve:
                {
                    int rem = (hp + 1) / 2; if (rem < 1) rem = 1;
                    int dmg = hp - rem;
                    float w = FX.Mul(hpPrice, Fv(EV, EVI.V_HpLoss));
                    if (hpPct < 0.35f) w = FX.Mul(w, 2.5f);
                    return FX.Mul((float)(-dmg), w);
                }
                case EventGpu.ET_MaxHpDelta: return FX.Mul(FX.Mul((float)amt, 3f), hpPrice);
                case EventGpu.ET_ProvisionDelta:
                case EventGpu.ET_HungerDelta:
                {
                    bool low = provV <= EV[EV[EVI.O_V] + EVI.V_ProvLow];
                    if (amt >= 0)
                    {
                        int room = provCap - provV; if (room < 0) room = 0;
                        int eff = amt < room ? amt : room;
                        float mul = 1f; if (low) mul = 2f;
                        return FX.Mul(FX.Mul((float)eff, provPrice), mul);
                    }
                    int need = -amt;
                    int p = provV > 0 ? provV : 0;
                    int paid = need < p ? need : p;
                    float mul2 = 1f; if (provV - need <= EV[EV[EVI.O_V] + EVI.V_ProvLow]) mul2 = 2f;
                    return FX.Mul(FX.Mul((float)(-paid), provPrice), mul2);
                }
                case EventGpu.ET_TurnsPass: return TurnsScore(ref s, amt, shaken, pushed, m, hpPrice, EV);
                case EventGpu.ET_MaterialDelta: return FX.Mul((float)amt, Fv(EV, EVI.V_PriceMat));
                case EventGpu.ET_ArmorDurabilityLoss: return Fv(EV, EVI.V_Armor);
                case EventGpu.ET_TimedBuff: return FX.Mul(Fv(EV, EVI.V_Timed), consPrice);
                case EventGpu.ET_TimedDebuff:
                {
                    float dw = 1f;
                    if (paramId >= 0 && paramId < 16) dw = Interop.IntAsFloat((uint)ET[ET[ETI.O_TimedDebuffW] + paramId]);
                    return FX.Mul(FX.Mul(-Fv(EV, EVI.V_Timed), consPrice), dw);
                }
                case EventGpu.ET_PermanentDebuff: return -passPrice;
                case EventGpu.ET_GainPassive:
                case EventGpu.ET_GainSpecific:
                {
                    int ef = (eo - ET[ETI.O_Effects]) / ETI.EffStride;
                    if ((EV[EV[EVI.O_Eff] + ef] & EVI.FF_HasParam) != 0)
                    {
                        if (paramId == ET[ETI.ID_ChevalierRapier]) return EV[EVI.K_AimEnd2] != 0 ? -Fv(EV, EVI.V_Unavail) : Fv(EV, EVI.V_Unavail);
                        if (extra == 2) return FX.Mul(1.7f, passPrice);
                        if (extra == 1) return FX.Mul(1.3f, passPrice);
                        return FX.Mul(1.1f, passPrice);
                    }
                    return passPrice;
                }
                case EventGpu.ET_GainCons:
                {
                    int ef = (eo - ET[ETI.O_Effects]) / ETI.EffStride;
                    if ((EV[EV[EVI.O_Eff] + ef] & EVI.FF_HasParam) != 0 && extra == 2) return FX.Mul(1.5f, consPrice);
                    return consPrice;
                }
                case EventGpu.ET_ObsCopy: return EV[EVI.K_ObsCopyHeld] != 0 ? 0f : Fv(EV, EVI.V_ObsCopy);
                case EventGpu.ET_GainTruth: return 0f;
                case EventGpu.ET_VescaClock: return RunStOps.Owns(ref s, ET[ETI.ID_VescaClock]) ? 0f : Fv(EV, EVI.V_PriceMat);
                case EventGpu.ET_GainFlag: return (paramId >= 0 && RunStOps.HasFlag(ref s, paramId)) ? Fv(EV, EVI.V_FlagOwned) : Fv(EV, EVI.V_GainFlag);
                case EventGpu.ET_DiscardFlag: return Fv(EV, EVI.V_DiscFlag);
                case EventGpu.ET_DiscardPassive: return -passPrice;
                case EventGpu.ET_EnterCombat: return hpPct < 0.45f ? Fv(EV, EVI.V_Combat2) : Fv(EV, EVI.V_Combat);
                case EventGpu.ET_EnterElite: return hpPct < 0.65f ? Fv(EV, EVI.V_Elite16) : Fv(EV, EVI.V_Elite);
                case EventGpu.ET_RandomEvent: return 0f;
                case EventGpu.ET_CircusHandover: return 0f;
                case EventGpu.ET_RevealMap:
                    if (!map || amt <= 0) return 0f;
                    return FX.Mul(FX.Mul((float)RevealCount(m.reveal, amt), Fv(EV, EVI.V_Reveal)), provPrice);
                case EventGpu.ET_RevealEnc:
                    if (!map || amt <= 0) return 0f;
                    return FX.Mul(FX.Mul((float)RevealCount(m.scout, amt), Fv(EV, EVI.V_Scout)), provPrice);
                case EventGpu.ET_RevealSup:
                    if (!map) return 0f;
                    return FX.Mul(FX.Mul((float)m.supplies, Fv(EV, EVI.V_Supply)), provPrice);
                case EventGpu.ET_ShakeOff:
                {
                    if (!map || !foe) return 0f;
                    if (eta) { float mul = 1f; if (hpPct < 0.65f) mul = 1.8f; return FX.Mul(Fv(EV, EVI.V_ShakeBody), mul); }
                    return m.hopsFoe <= EV[EVI.K_FoeNear] && !outside ? Fv(EV, EVI.V_ShakeNear) : 0f;
                }
                case EventGpu.ET_PushPursuer:
                    if (!map || !foe || amt <= 0) return 0f;
                    if (outside) return 0f;
                    return eta ? FX.Mul(Fv(EV, EVI.V_PushChased), (float)amt) : FX.Mul(Fv(EV, EVI.V_PushPatrol), (float)amt);
                case EventGpu.ET_PullPursuer:
                {
                    if (!map || !foe || amt <= 0) return 0f;
                    if (outside) return 0f;
                    if (eta) return FX.Mul(Fv(EV, EVI.V_TurnChased), (float)amt);
                    int d = m.hopsFoe;
                    int after = int.MaxValue;
                    if (d != int.MaxValue) { after = d - amt; if (after < 1) after = 1; }
                    if (after <= EV[EVI.K_Detect]) return Fv(EV, EVI.V_PullBody);
                    return FX.Mul(Fv(EV, EVI.V_TurnPatrol), (float)amt);
                }
                case EventGpu.ET_Shortcut:
                {
                    if (!map || amt <= 0) return 0f;
                    if (m.toGoal == int.MaxValue) return 0f;
                    int n = amt < m.toGoal ? amt : m.toGoal;
                    float turn = -Fv(EV, EVI.V_TurnNoFoe);
                    if (eta) turn = -Fv(EV, EVI.V_TurnChased);
                    else if (foe && !outside) turn = -Fv(EV, EVI.V_TurnPatrol);
                    return FX.Mul((float)n, FX.Add(FX.Mul((float)EV[EVI.K_MoveSupply], provPrice), turn));
                }
                case EventGpu.ET_ShiftFront:
                {
                    if (map && (m.flags & MStorm) != 0)
                    {
                        if (amt == 0) return 0f;
                        float mul = 1f; if ((m.flags & MInStorm) != 0) mul = 2f;
                        float perTurn = FX.Div(FX.Mul(FX.Mul(Fv(EV, EVI.V_FrontStep), provPrice), mul), Fk(EV, EVI.K_FrontEvery));
                        return FX.Mul((float)(-amt), perTurn);
                    }
                    if (!map || amt == 0 || (m.flags & MWeather) == 0) return 0f;
                    if (amt < 0 && (m.flags & MFrontNegInf) != 0) return 0f;
                    float mul2 = 1f; if ((m.flags & MInFront) != 0) mul2 = 2f;
                    float per = FX.Mul(FX.Mul(Fv(EV, EVI.V_FrontStep), provPrice), mul2);
                    return FX.Mul((float)(-amt), per);
                }
                case EventGpu.ET_OfferPassives:
                case EventGpu.ET_OfferAxisPassives:
                {
                    int ex = amt - 1; if (ex < 0) ex = 0;
                    return FX.Mul(passPrice, FX.Add(1f, FX.Mul(Fv(EV, EVI.V_OfferExtra), (float)ex)));
                }
                case EventGpu.ET_OfferTerminals: return OfferTermScore(ref s, paramId != 0, amt, prog, RT, EV);
                case EventGpu.ET_RemoveTerminal:
                    if (s.deckCount <= EV[EVI.K_MinDeck]) return 0f;
                    if (TermBot.PruneTarget(ref s, RT) < 0) return 0f;
                    return (float)EV[EVI.K_RemovePrice];
                case EventGpu.ET_TradePassive: return EventGpu.CanTradePassive(ref s, RT) ? FX.Mul(Fv(EV, EVI.V_Trade), passPrice) : 0f;
                case EventGpu.ET_ForgeWeapon:
                {
                    int cost = RunFlow.WeaponUpgradeCost(ref s, RT);
                    if (cost == int.MaxValue) return 0f;
                    return FX.Sub(FX.Mul(Fv(EV, EVI.V_Forge), passPrice), FX.Mul((float)cost, Fv(EV, EVI.V_PriceMat)));
                }
                case EventGpu.ET_NextShopDisc:
                {
                    int cl = amt < 0 ? 0 : amt > 100 ? 100 : amt;
                    return FX.Mul(FX.Div((float)cl, 100f), FX.Add((float)s.coins, Fv(EV, EVI.V_ShopAhead)));
                }
                case EventGpu.ET_NextRestBonus:
                    return FX.Mul(FX.Mul(FX.Mul(FX.Div((float)amt, 100f), (float)maxHP), hpPrice), Fv(EV, EVI.V_RestUse));
                case EventGpu.ET_Requirement: return 0f;
                case EventGpu.ET_OfferDieSwap: return 0f;
                default: unk = 100 + ty; return 0f;
            }
        }

        static float ScoreEff(ref RunSt s, int eo, bool shaken, int pushed, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ref int unk)
        {
            // 確率分岐・賽ロールも 1 つの輪で回す (ScoreLeaf の呼ぶ所を 1 か所にする・ILGPU の展開を小さく)
            int ty = ET[eo + ETI.EF_Type];
            int brBase = ET[ETI.O_Branches];
            bool prob = ty == EventGpu.ET_Probability, roll = ty == EventGpu.ET_DieRoll, br = prob || roll;
            int nb = 1;
            if (br) { nb = ET[eo + ETI.EF_BrCnt]; if (roll && nb > 2) nb = 2; }
            float exp = 0f, wsum = 0f, win = 0f, lose = 0f, single = 0f;
            for (int bi = 0; bi < nb; bi++)
            {
                int sOff = (eo - ET[ETI.O_Effects]) / ETI.EffStride, sCnt = 1; float w = 1f;
                if (br)
                {
                    int bo = brBase + (ET[eo + ETI.EF_BrOff] + bi) * ETI.BrStride;
                    sOff = ET[bo + ETI.BR_EffOff]; sCnt = ET[bo + ETI.BR_EffCnt]; w = Interop.IntAsFloat((uint)ET[bo + ETI.BR_WeightBits]);
                }
                float sub = 0f;
                for (int si = 0; si < sCnt; si++) sub = FX.Add(sub, ScoreLeaf(ref s, EfO(sOff + si, ET), shaken, pushed, m, RT, ET, EV, ref unk));
                if (!br) single = sub;
                else if (prob) { wsum = FX.Add(wsum, w); exp = FX.Add(exp, FX.Mul(sub, w)); }
                else if (bi == 0) win = sub; else lose = sub;
            }
            if (!br) return single;
            if (prob) return wsum > 0f ? FX.Div(exp, wsum) : 0f;
            if (nb == 0) return 0f;
            float p = DieChance(ref s, ET[eo + ETI.EF_ParamId], ET[eo + ETI.EF_Amount], EV);
            return FX.Add(FX.Mul(p, win), FX.Mul(FX.Sub(1f, p), lose));
        }

        static void WorstLeaf(int eo, ref int hp, ref int maxHp, ref int prov, ArrayView<int> ET)
        {
            int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
            if (ty == EventGpu.ET_ProvisionDelta || ty == EventGpu.ET_HungerDelta)
            {
                if (amt >= 0) prov += amt;
                else { int p = prov > 0 ? prov : 0; int pay = -amt < p ? -amt : p; prov -= pay; }
            }
            else if (ty == EventGpu.ET_HpDelta) { hp += amt; if (hp < 0) hp = 0; if (hp > maxHp) hp = maxHp; }
            else if (ty == EventGpu.ET_HpFullHeal) hp = maxHp;
            else if (ty == EventGpu.ET_HpSetTo) { hp = amt; if (hp < 0) hp = 0; if (hp > maxHp) hp = maxHp; }
            else if (ty == EventGpu.ET_HpHalve) { int n = (hp + 1) / 2; hp = n < 1 ? 1 : n; }
            else if (ty == EventGpu.ET_MaxHpDelta) { maxHp += amt; if (maxHp < 1) maxHp = 1; if (hp > maxHp) hp = maxHp; }
        }

        /// <summary>EventChoiceScorer.PredictWorstHp (嵐待機HP減算込み)。</summary>
        static int PredictWorstHp(ref RunSt s, int ch, EvMap m, ArrayView<int> ET, ArrayView<int> EV)
        {
            int hp = s.php, maxHp = s.pmax > 1 ? s.pmax : 1, prov = s.provision;
            int co = ChO(ch, ET);
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            int brBase = ET[ETI.O_Branches];
            for (int k = 0; k < eCnt; k++)
            {
                int eo = EfO(eOff + k, ET);
                int ty = ET[eo + ETI.EF_Type];
                if (ty == EventGpu.ET_Probability || ty == EventGpu.ET_DieRoll)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    if (bCnt == 0) continue;
                    float pS = -1f;
                    if (ty == EventGpu.ET_DieRoll) pS = DieChance(ref s, ET[eo + ETI.EF_ParamId], ET[eo + ETI.EF_Amount], EV);
                    int worst = int.MaxValue, wMax = maxHp, wProv = prov;
                    for (int bi = 0; bi < bCnt; bi++)
                    {
                        if (pS >= 0f && (bi == 0 ? pS <= 0f : pS >= 1f)) continue;
                        int bo = brBase + (bOff + bi) * ETI.BrStride;
                        int sOff = ET[bo + ETI.BR_EffOff], sCnt = ET[bo + ETI.BR_EffCnt];
                        int h = hp, mm = maxHp, p = prov;
                        for (int si = 0; si < sCnt; si++) WorstLeaf(EfO(sOff + si, ET), ref h, ref mm, ref p, ET);
                        if (h < worst) { worst = h; wMax = mm; wProv = p; }
                    }
                    if (worst != int.MaxValue) { hp = worst; maxHp = wMax; prov = wProv; }
                }
                else WorstLeaf(eo, ref hp, ref maxHp, ref prov, ET);
            }
            int stormDmg = StormWaitDmg(ref s, EV[EV[EVI.O_Ch] + ch * EVI.ChStride + EVI.CS_Turn], m);
            if (stormDmg > 0) hp -= stormDmg;
            if (hp < 0) hp = 0; if (hp > maxHp) hp = maxHp;
            return hp;
        }

        /// <summary>EventChoiceScorer.Score。</summary>
        static float Score(ref RunSt s, int ch, int hit, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ref int unk)
        {
            int co = ChO(ch, ET);
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            if (eCnt == 0) return 0f;
            if (!IsAvailable(ref s, ch, m, RT, ET, EV)) return Fv(EV, EVI.V_Unavail);
            bool shaken = (ET[co + ETI.CH_Flags] & ETI.ChF_Shake) != 0;
            int pushed = ET[co + ETI.CH_PushTot];
            float total = 0f;
            for (int k = 0; k < eCnt; k++) total = FX.Add(total, ScoreEff(ref s, EfO(eOff + k, ET), shaken, pushed, m, RT, ET, EV, ref unk));
            if (hit > 0)
            {
                int hpAfter = PredictWorstHp(ref s, ch, m, ET, EV);
                if (hpAfter <= hit) total = FX.Add(total, Fv(EV, EVI.V_Lethal));
                else if (hpAfter <= hit * 2) total = FX.Add(total, FX.Mul(-2f, FX.Mul(Fv(EV, EVI.V_PricePass), Prog(ref s, RT))));
            }
            return total;
        }

        // ── AutoRunner.PickSafeChoice ──
        static int ScoreFlagChoice(ref RunSt s, int ch, ArrayView<int> ET, ArrayView<int> EV)
        {
            int co = ChO(ch, ET);
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            if (eCnt == 0) return 0;
            int score = 0, disc = 0; bool gain = false;
            for (int k = 0; k < eCnt; k++)
            {
                int eo = EfO(eOff + k, ET);
                int ty = ET[eo + ETI.EF_Type];
                if (ty == EventGpu.ET_GainFlag)
                {
                    score += 100; gain = true;
                    int fid = ET[eo + ETI.EF_ParamId];
                    if (!(fid >= 0 && RunStOps.HasFlag(ref s, fid))) score += 50;
                }
                else if (ty == EventGpu.ET_GainPassive || ty == EventGpu.ET_GainSpecific)
                {
                    if ((EV[EV[EVI.O_Eff] + eOff + k] & EVI.FF_HasParam) == 0) continue;
                    score += 60; gain = true;
                }
                else if (ty == EventGpu.ET_DiscardFlag) disc++;
            }
            if (disc > 0 && !gain) score -= 80;
            return score;
        }

        static int TieDraw(ref RunSt s, out double roll)
        {
            CompatPrng p = default;
            CompatPrng.Init(ref p, s.ev.tieSeed);
            for (int k = 0; k < s.ev.tieDraws; k++) CompatPrng.InternalSample(ref p);
            roll = CompatPrng.NextDouble(ref p);
            s.ev.tieDraws++;
            return 0;
        }

        static float GetSc(ref RunSt s, int i) => i == 0 ? s.ev.sc0 : i == 1 ? s.ev.sc1 : i == 2 ? s.ev.sc2 : i == 3 ? s.ev.sc3 : i == 4 ? s.ev.sc4 : i == 5 ? s.ev.sc5 : i == 6 ? s.ev.sc6 : s.ev.sc7;
        static void SetSc(ref RunSt s, int i, float v)
        {
            if (i == 0) s.ev.sc0 = v; else if (i == 1) s.ev.sc1 = v; else if (i == 2) s.ev.sc2 = v; else if (i == 3) s.ev.sc3 = v;
            else if (i == 4) s.ev.sc4 = v; else if (i == 5) s.ev.sc5 = v; else if (i == 6) s.ev.sc6 = v; else s.ev.sc7 = v;
        }

        /// <summary>AutoRunner.PickSafeChoice。 mask = 選べる選択肢・hit = EstimateFloorMaxHit。 s.ev.sc* に選択肢の素の点 (EventChoiceScorer.Score) を残す。</summary>
        static int PickSafeChoice(ref RunSt s, int ei, int mask, int hit, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ref int unk)
        {
            int o = EvO(ei, ET);
            int chOff = ET[o + ETI.EV_ChOff], chCnt = ET[o + ETI.EV_ChCnt];
            if (chCnt <= 0) return 0;
            if ((EV[EV[EVI.O_Ev] + ei * EVI.EvStride + EVI.ES_Flags] & EVI.EF_Ash) != 0)
            {
                for (int i = 0; i < chCnt; i++) if ((ChFlags(chOff + i, EV) & EVI.CF_Truth) != 0) return i;
                return 0;
            }
            // ① PickFlagProgressChoice
            int bestIdx = -1, bestSc = 0;
            for (int i = 0; i < chCnt; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                int ch = chOff + i;
                if (ET[ChO(ch, ET) + ETI.CH_EffCnt] > 0 && hit > 0 && PredictWorstHp(ref s, ch, m, ET, EV) <= hit * 2) continue;
                if (WouldBeCaught(m, EV[EV[EVI.O_Ch] + ch * EVI.ChStride + EVI.CS_Turn])) continue;
                if (EV[EVI.K_AimEnd2] == 0 && (ET[ChO(ch, ET) + ETI.CH_Flags] & ETI.ChF_Rapier) != 0) continue;
                int sc = ScoreFlagChoice(ref s, ch, ET, EV);
                if (sc > bestSc) { bestSc = sc; bestIdx = i; }
            }
            if (bestIdx >= 0) return bestIdx;
            // ② EventChoiceScorer.PickBestIndex (学習のリフトつき・同点割りは AutoRunner._rng)
            for (int i = 0; i < chCnt; i++) SetSc(ref s, i, Score(ref s, chOff + i, hit, m, RT, ET, EV, ref unk));
            float liftW = Fk(EV, EVI.K_LiftW);
            int best = 0; float bestS = 0f;
            int second = -1; float secondS = float.MinValue;
            for (int i = 0; i < chCnt; i++)
            {
                int ch = chOff + i;
                float sc = FX.Add(GetSc(ref s, i), FX.Mul(liftW, Interop.IntAsFloat((uint)EV[EV[EVI.O_Ch] + ch * EVI.ChStride + EVI.CS_Lift])));
                if (i == 0) { bestS = sc; continue; }
                if (sc > bestS) { second = best; secondS = bestS; best = i; bestS = sc; }
                else if (sc > secondS) { second = i; secondS = sc; }
            }
            int byScore = best;
            if (second >= 0 && secondS > FX.Mul(Fv(EV, EVI.V_Unavail), 0.5f))
            {
                float margin = FX.Sub(bestS, secondS);
                bool close = margin < 4.0f;
                TieDraw(ref s, out double roll);
                if (close && roll < 0.5) byScore = second;
                else if (!close && roll < (double)Fk(EV, EVI.K_Explore)) byScore = second;
            }
            // ③ 立ち去り
            if ((ChFlags(chOff + byScore, EV) & EVI.CF_Leave) == 0 && GetSc(ref s, byScore) <= 0f)
                for (int i = 0; i < chCnt; i++)
                    if ((mask & (1 << i)) != 0 && (ChFlags(chOff + i, EV) & EVI.CF_Leave) != 0) return i;
            return byScore;
        }

        /// <summary>[まとめ 9] 口 2: AutoRunner.RlChooseEvent (AutoRunner.Rl.cs:384)。 特徴の点 = Score・命の危険 = EndangersLife (hit &gt; 0 かつ PredictWorstHp ≦ hit×2)・捕まる = WouldBeCaught。</summary>
        static int UltraEvent(ref RunSt s, int ei, int mask, int hit, int botBest, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, UltraCtx u, ref int unk)
        {
            int o = EvO(ei, ET);
            int chOff = ET[o + ETI.EV_ChOff], chCnt = ET[o + ETI.EV_ChCnt];
            if (chCnt < 2) return botBest;
            int i = u.i, over = 0;
            int evBase = u.UT[UTI.O_EvChoice];
            int pm = s.pmax > 1 ? s.pmax : 1;
            float mhp = (float)pm;
            int nc = 0, botCi = -1;
            int fo = i * UltraGpu.FStride;
            for (int k = 0; k < chCnt; k++)
            {
                if ((mask & (1 << k)) == 0) continue;
                int ch = chOff + k;
                if (EV[EVI.K_AimEnd2] == 0 && (ET[ChO(ch, ET) + ETI.CH_Flags] & ETI.ChF_Rapier) != 0) continue;
                if (nc >= UltraGpu.MaxCands) { over |= UltraGpu.FlagCandsOver; break; }
                int eco = evBase + (ei * UTI.MaxChoices + k) * UTI.EvChStride;
                int flags = u.UT[eco + UTI.EC_Flags];
                // 効果を本物の並びで足す (float の足し算の順を同じにする)
                float hpD = 0f, goldD = 0f, provD = 0f; int maxHpD = 0;
                int co = ChO(ch, ET);
                int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
                for (int q = 0; q < eCnt; q++)
                {
                    int eo = EfO(eOff + q, ET);
                    int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
                    if (ty == EventGpu.ET_HpDelta) hpD = FX.Add(hpD, FX.Div((float)amt, mhp));
                    else if (ty == EventGpu.ET_HpFullHeal) hpD = FX.Add(hpD, FX.Div(FX.Sub(mhp, (float)s.php), mhp));
                    else if (ty == EventGpu.ET_HpHalve) hpD = FX.Sub(hpD, FX.Div(FX.Mul((float)s.php, 0.5f), mhp));
                    else if (ty == EventGpu.ET_HpSetTo) hpD = FX.Add(hpD, FX.Div((float)(amt - s.php), mhp));
                    else if (ty == EventGpu.ET_MaxHpDelta) maxHpD += amt;
                    else if (ty == EventGpu.ET_GoldDelta) goldD = FX.Add(goldD, FX.Div((float)amt, 50f));
                    else if (ty == EventGpu.ET_HungerDelta || ty == EventGpu.ET_ProvisionDelta) provD = FX.Add(provD, FX.Div((float)amt, 5f));
                }
                int turnCost = u.UT[eco + UTI.EC_TurnCost];
                int stormDmg = StormWaitDmg(ref s, turnCost, m);
                if (stormDmg > 0) hpD = FX.Sub(hpD, FX.Div((float)stormDmg, mhp));
                float raw = Score(ref s, ch, hit, m, RT, ET, EV, ref unk);
                float sc = FX.Div(raw, 50f); if (sc > 2f) sc = 2f; if (sc < -2f) sc = -2f;
                bool lethal = hit > 0 && PredictWorstHp(ref s, ch, m, ET, EV) <= hit * 2;
                bool caught = WouldBeCaught(m, EV[EV[EVI.O_Ch] + ch * EVI.ChStride + EVI.CS_Turn]);
                float tc = turnCost / 3f; if (tc > 2f) tc = 2f;
                float hc = hpD; if (hc > 1f) hc = 1f; if (hc < -1f) hc = -1f;
                float gc = goldD; if (gc > 2f) gc = 2f; if (gc < -2f) gc = -2f;
                float pc = provD; if (pc > 1f) pc = 1f; if (pc < -1f) pc = -1f;
                float fight = 0f; if ((flags & UTI.ECF_HasElite) != 0) fight = 1f; else if ((flags & UTI.ECF_HasCombat) != 0) fight = 0.5f;
                float mh = 0f; if (maxHpD > 0) mh = 1f; else if (maxHpD < 0) mh = -1f;
                if (k == botBest) botCi = nc;
                u.I[i * UltraGpu.MaxCands + nc] = k;
                u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[eco + UTI.EC_SpecPass];
                int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                u.F[f + 0] = -0.5f; u.F[f + 1] = hc; u.F[f + 2] = gc; u.F[f + 3] = pc;
                u.F[f + 4] = (flags & UTI.ECF_HasPass) != 0 ? 1f : 0f; u.F[f + 5] = (flags & UTI.ECF_HasCons) != 0 ? 1f : 0f;
                u.F[f + 6] = fight; u.F[f + 7] = (flags & UTI.ECF_HasDebuff) != 0 ? 1f : 0f;
                u.F[f + 8] = sc; u.F[f + 9] = lethal ? 1f : 0f; u.F[f + 10] = k == botBest ? 1f : 0f; u.F[f + 11] = tc;
                u.F[f + 12] = (flags & UTI.ECF_FlagP) != 0 ? 1f : 0f; u.F[f + 13] = (flags & UTI.ECF_HasProb) != 0 ? 1f : 0f;
                u.F[f + 14] = 0f; u.F[f + 15] = 1f; u.F[f + 16] = 0f; u.F[f + 17] = (flags & UTI.ECF_HasBuff) != 0 ? 1f : 0f;
                u.F[f + 18] = mh; u.F[f + 19] = caught ? 1f : 0f;
                nc++;
            }
            if (nc < 2) return botBest;
            if (botCi < 0) botCi = 0;
            int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
            int pick = UltraGpu.Decide(u, i, nOwn, nc, botCi, UltraGpu.PortEvent, over);
            return pick >= 0 && pick < nc ? u.I[i * UltraGpu.MaxCands + pick] : botBest;
        }

        // ── EventEffectExecutor ──
        /// <summary>EventEffectExecutor.PickRandomItemId(Passive, run, alsoExclude, axis) (呪物の賽は呼ぶ側で止める)。</summary>
        static int PickPassive(ref RunSt s, BitSet512 excl, int axis, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            BitSet512 pool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = ib + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (axis > 0 && RT[o + RTI.IF_Axis] != axis) continue;
                BitSet512.Set(ref pool, id);
            }
            if (!BitSet512.Any(ref pool)) return 0;
            BitSet512 dd = default;
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && !RunStOps.Owns(ref s, id) && !RunStOps.HasSeen(ref s, id)) BitSet512.Set(ref dd, id);
            if (BitSet512.Any(ref dd)) pool = dd;
            if (BitSet512.Any(ref excl))
            {
                BitSet512 ex = default;
                for (int id = 1; id <= nItems; id++) if (BitSet512.Get(ref pool, id) && !BitSet512.Get(ref excl, id)) BitSet512.Set(ref ex, id);
                if (BitSet512.Any(ref ex)) pool = ex;
            }
            BitSet512 nar = LootPool.AxisNarrow(ref s, pool, GpuSim.RK.EventAxisCat, GpuSim.RK.EventAxisAx, 0, false, RT, RK);
            if (!BitSet512.Any(ref nar)) return 0;
            int got = LootPool.RarityPick(ref s, nar, -1, 0f, RT, RK);
            return CurseGpu.Maybe(ref s, got, ref pool, CurseGpu.LegChance(ref pool, -1, 0f, RT), ref excl, CurseGpu.KEvent, RT, RK);   // [F-run] 〈呪物の賽〉(EventEffectExecutor.cs:652)
        }

        /// <summary>EventEffectExecutor.PickRandomItemId(Consumable) = RarityWeightedPicker.Pick (EventOnlyItemFilter を通った消耗品・重複あり)。</summary>
        static int PickCons(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nCons = RT[RTI.N_Cons], cb = RT[RTI.O_Cons];
            int cnt = 0, avail = 0;
            for (int i = 0; i < nCons; i++)
            {
                int o = cb + i * RTI.ConsStride;
                if ((RT[o + RTI.CF_Flags] & RTI.CFlagAllowed) == 0) continue;
                cnt++;
                int rar = RT[o + RTI.CF_Rarity];
                if (rar >= 0 && rar < 8) avail |= 1 << rar;
            }
            if (cnt == 0) return -1;
            float total = 0f;
            if ((avail & 1) != 0) total = FX.Add(total, 0.54f);
            if ((avail & 2) != 0) total = FX.Add(total, 0.35f);
            if ((avail & 4) != 0) total = FX.Add(total, 0.10f);
            if ((avail & 8) != 0) total = FX.Add(total, 0.01f);
            int chosen = -1, key = GpuSim.RK.Rwp2, n = cnt, k = 0;
            if (total > 0f)
            {
                float r = FX.Mul(RunRng.Value(ref s.rng, RK, GpuSim.RK.Rwp1), total);
                chosen = 0;
                for (int rr = 0; rr < 4; rr++)
                {
                    if ((avail & (1 << rr)) == 0) continue;
                    float w = rr == 0 ? 0.54f : rr == 1 ? 0.35f : rr == 2 ? 0.10f : 0.01f;
                    r = FX.Sub(r, w);
                    if (r <= 0f) { chosen = rr; break; }
                    if (rr == 3) chosen = 0;
                }
                int tc = 0;
                for (int i = 0; i < nCons; i++) { int o = cb + i * RTI.ConsStride; if ((RT[o + RTI.CF_Flags] & RTI.CFlagAllowed) != 0 && RT[o + RTI.CF_Rarity] == chosen) tc++; }
                if (tc == 0) { key = GpuSim.RK.Rwp3; chosen = -1; }
                else { key = GpuSim.RK.Rwp4; n = tc; }
            }
            k = RunRng.Range(ref s.rng, RK, key, 0, n);
            int c = 0;
            for (int i = 0; i < nCons; i++)
            {
                int o = cb + i * RTI.ConsStride;
                if ((RT[o + RTI.CF_Flags] & RTI.CFlagAllowed) == 0) continue;
                if (chosen >= 0 && RT[o + RTI.CF_Rarity] != chosen) continue;
                if (c == k) return i;
                c++;
            }
            return -1;
        }

        static int OfferAt(ulong o0, ulong o1, int i) => (int)(((i < 4 ? o0 : o1) >> ((i & 3) * 16)) & 0xFFFFUL);

        /// <summary>GameManager.OfferPassiveChoice (BOT = BotHooks.ChooseOrSkip・負 = 見送り換金 AxisPool.TakeSkip)。</summary>
        static void OfferPassives(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> EV, UltraCtx u)
        {
            // 見送りの額 (AxisPool.SkipGoldFor) を先に出す (Ultra の特徴と同じ値・乱数は引かない)
            int best = 0;
            for (int i = 0; i < n; i++)
            {
                int id = OfferAt(o0, o1, i);
                if (id <= 0 || RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Cat] != 0) continue;
                int g = LootPool.SkipGold(RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Rarity]);
                if (g > best) best = g;
            }
            int gold = RunFlow.CoinDishApply(ref s, best, RT);
            gold = Chal.ApplySkipGold(ref s, gold, EV[EVI.K_SkipPct]);
            int pick = PassBot.ChooseOrSkip(ref s, o0, o1, n, RT, PT, gold, u);
            if (pick < 0)
            {
                DiagGpu.RecordPassiveOffer(ref s, o0, o1, n, -1, false, RT, u.Diag);
                RunFlow.AddCoins(ref s, gold);
                return;
            }
            int at = pick > n - 1 ? n - 1 : pick;
            DiagGpu.RecordPassiveOffer(ref s, o0, o1, n, at, false, RT, u.Diag);
            RunFlow.AddPassive(ref s, OfferAt(o0, o1, at), RT);
        }

        static void PassiveBonus(ref RunSt s, int id, ArrayView<int> ET)
        {
            if (id == ET[ETI.ID_Resolve]) RunFlow.AddCoins(ref s, 1);
            else if (id == ET[ETI.ID_Conviction] && s.convictionStage == 0) s.convictionStage = 1;
        }

        static bool CountsRelic(int id, ArrayView<int> ET) => id != ET[ETI.ID_Resolve] && id != ET[ETI.ID_Conviction] && id != ET[ETI.ID_Truth];

        /// <summary>ExecuteOne。 戻り値 > 0 = 止めた。 trig: 1 戦闘・2 エリート・4 振り直し。</summary>
        static int ExecLeaf(ref RunSt s, int eo, ref int trig, ref int turns, ref int relics, ref int gains,
            ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
            int paramId = ET[eo + ETI.EF_ParamId], argId = ET[eo + ETI.EF_ArgId], extra = ET[eo + ETI.EF_Extra];
            int ef = (eo - ET[ETI.O_Effects]) / ETI.EffStride;
            bool hasParam = (EV[EV[EVI.O_Eff] + ef] & EVI.FF_HasParam) != 0;
            switch (ty)
            {
                case EventGpu.ET_None: break;
                case EventGpu.ET_HpDelta:
                    s.php += amt; if (s.php < 0) s.php = 0; if (s.php > s.pmax) s.php = s.pmax;
                    if (amt < 0 && s.php <= 0 && !RunFlow.TryGravestoneSurvive(ref s, RT)) trig |= 8;   // P1-10: playerDied
                    if (amt > 0) gains += 0;   // 回復は数えない (Instability.CountsAsEventGain)
                    break;
                case EventGpu.ET_HpFullHeal: s.php = s.pmax; break;
                case EventGpu.ET_HpSetTo:
                    s.php = amt; if (s.php < 0) s.php = 0; if (s.php > s.pmax) s.php = s.pmax;
                    if (s.php <= 0 && !RunFlow.TryGravestoneSurvive(ref s, RT)) trig |= 8;   // P1-10: playerDied
                    break;
                case EventGpu.ET_HpHalve: { int n = (s.php + 1) / 2; s.php = n < 1 ? 1 : n; break; }
                case EventGpu.ET_MaxHpDelta: s.pmax += amt; if (s.pmax < 1) s.pmax = 1; if (s.php > s.pmax) s.php = s.pmax; break;
                case EventGpu.ET_GoldDelta: s.coins += amt; if (s.coins < 0) s.coins = 0; if (amt > 0) gains++; break;
                case EventGpu.ET_HungerDelta:
                    if (amt > 0) { RunFlow.SupplyProvision(ref s, amt); gains++; }
                    else if (amt < 0) RunFlow.ReduceProvision(ref s, -amt, RT);
                    break;
                case EventGpu.ET_ProvisionDelta:
                    if (amt > 0) { RunFlow.SupplyProvision(ref s, amt); gains++; }
                    else if (amt < 0) { int pay = -amt < s.provision ? -amt : s.provision; RunFlow.ReduceProvision(ref s, pay, RT); }
                    break;
                case EventGpu.ET_TurnsPass: if (amt > 0) turns += amt; break;
                case EventGpu.ET_MaterialDelta: s.weaponMaterials += amt; if (s.weaponMaterials < 0) s.weaponMaterials = 0; if (amt > 0) gains++; break;
                case EventGpu.ET_ArmorDurabilityLoss: break;
                case EventGpu.ET_TimedBuff: if (paramId >= 0) TbOrder.AddBuff(ref s, paramId, extra); break;   // [F-run] 列挙の枠も (gazeFirst)
                case EventGpu.ET_TimedDebuff: if (paramId >= 0) RunStOps.SetTimedDebuff(ref s, paramId, RunStOps.GetTimedDebuff(ref s, paramId) + extra); break;
                case EventGpu.ET_GainPassive:
                {
                    int id = paramId;
                    if (!hasParam)
                    {
                        BitSet512 none = default;
                        id = PickPassive(ref s, none, 0, RT, RK);
                    }
                    if (id > 0)
                    {
                        RunFlow.AddPassive(ref s, id, RT);
                        DiagGpu.RecordItemDirect(u.Diag, id);
                        if (CountsRelic(id, ET)) relics++;
                        PassiveBonus(ref s, id, ET);
                    }
                    else if (hasParam) return SEffect;   // 名前の品が表に無い
                    break;
                }
                case EventGpu.ET_GainCons:
                {
                    int cid = hasParam ? paramId : PickCons(ref s, RT, RK);
                    if (hasParam && paramId < 0) { s.ev.stopTy = ty; return SEffect; }
                    if (cid >= 0) { Chal.TryAddCons(ref s, cid, 1); gains++; }
                    break;
                }
                case EventGpu.ET_GainSpecific:
                {
                    if (!hasParam) break;
                    if (argId == 2) { s.ev.stopTy = 1002; return SEffect; }   // 名指しの消耗品は Loadout.Gain → 秘宝の並びへ入る (移していない)
                    if (paramId <= 0) return SEffect;
                    if (argId == 1) return SEffect;   // 武器の Loadout.Gain (入れ替え・TryAutoEquip) は移していない
                    RunFlow.GainItem(ref s, paramId, RT);
                    DiagGpu.RecordItemDirect(u.Diag, paramId);
                    if (CountsRelic(paramId, ET)) relics++;
                    PassiveBonus(ref s, paramId, ET);
                    break;
                }
                case EventGpu.ET_GainFlag: if (paramId >= 0) { RunStOps.SetFlag(ref s, paramId, true); gains++; } break;
                case EventGpu.ET_DiscardFlag: if (paramId >= 0) RunStOps.SetFlag(ref s, paramId, false); break;
                case EventGpu.ET_DiscardPassive:
                    if (hasParam && paramId > 0)
                        for (int k = 0; k < s.nfx; k++) if (RunStOps.GetFx(ref s, k) == paramId) { DiagGpu.RecordItemRemoved(u.Diag, paramId); RunFlow.RemovePassiveAt(ref s, k); break; }
                    break;
                case EventGpu.ET_EnterCombat: trig |= 1; break;
                case EventGpu.ET_EnterElite: trig |= 2; break;
                case EventGpu.ET_RandomEvent: trig |= 4; break;
                case EventGpu.ET_CircusHandover: break;
                case EventGpu.ET_VescaClock:
                    if (!RunStOps.Owns(ref s, ET[ETI.ID_VescaClock])) { RunFlow.AddPassive(ref s, ET[ETI.ID_VescaClock], RT); DiagGpu.RecordItemDirect(u.Diag, ET[ETI.ID_VescaClock]); relics++; }
                    break;
                case EventGpu.ET_GainTruth:
                    // ConvictionSystem.RevealTruthInLayer6: 〈決意〉を〈真理〉へ
                {
                    int rId = ET[ETI.ID_Resolve], tId = ET[ETI.ID_Truth], cId = ET[ETI.ID_Conviction];
                    if (!(s.layer6Unlocked != 0 || RunStOps.Owns(ref s, rId) || RunStOps.Owns(ref s, tId))) break;
                    s.layer7Unlocked = 1;
                    if (s.convictionStage < 4) s.convictionStage = 4;   // ConvictionSystem.StageTruth (表の作りで確かめる)
                    int idx = -1;
                    for (int k = 0; k < s.nfx && idx < 0; k++) { int id = RunStOps.GetFx(ref s, k); if (id == cId || id == rId || id == tId) idx = k; }
                    if (idx >= 0)
                    {
                        int old = RunStOps.GetFx(ref s, idx);
                        if (old != tId)
                        {
                            RunStOps.SetFx(ref s, idx, tId);
                            bool still = false;
                            for (int k = 0; k < s.nfx; k++) if (RunStOps.GetFx(ref s, k) == old) still = true;
                            if (!still) RunStOps.SetOwn(ref s, old, false);
                            RunStOps.SetOwn(ref s, tId, true);
                        }
                    }
                    else RunFlow.AddPassive(ref s, tId, RT);
                    break;
                }
                case EventGpu.ET_RevealMap: case EventGpu.ET_RevealEnc: case EventGpu.ET_RevealSup: case EventGpu.ET_ShakeOff:
                case EventGpu.ET_PushPursuer: case EventGpu.ET_PullPursuer: case EventGpu.ET_Shortcut: case EventGpu.ET_ShiftFront:
                    break;   // 航行の効果: 呼ぶ側が選択肢ごとに地図へ渡す
                case EventGpu.ET_OfferPassives:
                case EventGpu.ET_OfferAxisPassives:
                {
                    int axis = 0;
                    if (ty == EventGpu.ET_OfferAxisPassives)
                    {
                        int bestN = -1; axis = 1;
                        for (int a = 1; a <= 8; a++) { int c = LootPool.CountAxisOwned(ref s, a, RT); if (c > bestN) { bestN = c; axis = a; } }
                    }
                    int n = amt > 1 ? amt : 1;
                    if (n > 8) return SOffer;
                    BitSet512 excl = default; ulong o0 = 0, o1 = 0; int cnt = 0;
                    for (int k = 0; k < n; k++)
                    {
                        int id = PickPassive(ref s, excl, axis, RT, RK);
                        if (id > 0 && !BitSet512.Get(ref excl, id))
                        {
                            BitSet512.Set(ref excl, id);
                            if (cnt < 4) o0 |= (ulong)(uint)id << (cnt * 16); else o1 |= (ulong)(uint)id << ((cnt - 4) * 16);
                            cnt++;
                        }
                    }
                    if (cnt == 0) break;
                    relics++;
                    OfferPassives(ref s, o0, o1, cnt, RT, PT, EV, u);
                    break;
                }
                case EventGpu.ET_TradePassive:
                {
                    int idx = EventGpu.LowestTierPassiveIdx(ref s, RT);
                    if (idx < 0) break;
                    int oItems = RT[RTI.O_Items];
                    int firstId = RunStOps.GetFx(ref s, idx);
                    int lowRar = RT[oItems + firstId * RTI.ItemStride + RTI.IF_Rarity];
                    if (u.mode != 0 && u.attLoaded != 0 && (u.attFlags & AWI.FlagShopTermExch) != 0)
                    {
                        int ui = u.i, over = 0, nc = 0, iOff = ui * UltraGpu.MaxCands;
                        for (int k = 0; k < s.nfx; k++)
                        {
                            int id = RunStOps.GetFx(ref s, k);
                            if (id <= 0) continue;
                            int io = oItems + id * RTI.ItemStride;
                            if (RT[io + RTI.IF_Cat] != 0 || (RT[io + RTI.IF_Flags] & RTI.FlagTrade) == 0 || RT[io + RTI.IF_Rarity] != lowRar) continue;
                            if (nc >= UltraGpu.MaxCands) break;
                            u.I[iOff + nc] = k;
                            nc++;
                        }
                        if (nc >= 2)
                        {
                            int nOwn = UltraGpu.PutState(ref s, RT, u, ui, ref over);
                            int oPassIdx = u.UT[UTI.O_ItemPassIdx];
                            int uoCid = ui * UltraGpu.UStride + UltraGpu.US_Cid;
                            int foCf = ui * UltraGpu.FStride + UltraGpu.FS_Cf;
                            float bs0 = PassBot.BuyScore(ref s, firstId, RT, PT);
                            for (int ci = 0; ci < nc; ci++)
                            {
                                int fxIdx = u.I[iOff + ci];
                                int id = RunStOps.GetFx(ref s, fxIdx);
                                int io = oItems + id * RTI.ItemStride;
                                int ax = RT[io + RTI.IF_Axis];
                                bool ranked = ax >= 1 && ax <= 8;
                                bool inLock = ranked && UltraGpu.IsAxisLocked(ref s, ax);
                                float rar = (RT[io + RTI.IF_Rarity] + 1) / 4f;
                                float axisCnt = ranked ? LootPool.CountAxisOwned(ref s, ax, RT) / 10f : 0f;
                                float bs = PassBot.BuyScore(ref s, id, RT, PT);
                                float f1 = FX.Div(-bs, 100f);
                                if (f1 > 0.04f) f1 = 0.04f;
                                else if (f1 < -1f) f1 = -1f;
                                bool dead = (RT[io + RTI.IF_Flags] & RTI.FlagDeadVesca) != 0;
                                float prior = 0f;
                                if (ci > 0)
                                {
                                    float diff = FX.Sub(bs, bs0);
                                    prior = FX.Mul(-0.08f, diff);
                                    if (prior < -4f) prior = -4f;
                                    else if (prior > -0.05f) prior = -0.05f;
                                }
                                u.U16[uoCid + ci] = (ushort)u.UT[oPassIdx + id];
                                int f = foCf + ci * UWI.Mcd;
                                u.F[f + 0] = -1.5f; u.F[f + 1] = f1; u.F[f + 2] = rar; u.F[f + 3] = ranked ? 1f : 0f; u.F[f + 4] = axisCnt;
                                u.F[f + 5] = inLock ? 1f : 0f; u.F[f + 6] = !ranked ? 1f : 0f; u.F[f + 7] = dead ? 1f : 0f; u.F[f + 8] = FX.Div(-bs, 10f); u.F[f + 9] = 0f;
                                u.F[f + 10] = ci == 0 ? 1f : 0f; u.F[f + 11] = 0f; u.F[f + 12] = 0f; u.F[f + 13] = 0f; u.F[f + 14] = 0f;
                                u.F[f + 15] = 0f; u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f; u.F[f + 19] = prior;
                            }
                            int pick = UltraGpu.Decide(u, ui, nOwn, nc, 0, UltraGpu.PortOffer, over);
                            if (pick >= 0 && pick < nc) idx = u.I[iOff + pick];
                        }
                    }
                    int got = PickHigher(ref s, lowRar, RT, RK);
                    if (got > 0) { DiagGpu.RecordItemRemoved(u.Diag, RunStOps.GetFx(ref s, idx)); RunFlow.RemovePassiveAt(ref s, idx); RunFlow.GainItem(ref s, got, RT); DiagGpu.RecordItemDirect(u.Diag, got); }
                    break;
                }
                case EventGpu.ET_ForgeWeapon: RunFlow.TryUpgradeWeapon(ref s, false, RT); break;
                case EventGpu.ET_NextShopDisc:
                {
                    int cl = amt < 0 ? 0 : amt > 100 ? 100 : amt;
                    s.nextShopPriceMul = FX.Mul(s.nextShopPriceMul, FX.Sub(1f, FX.Div((float)cl, 100f)));
                    gains += 0;
                    break;
                }
                case EventGpu.ET_NextRestBonus: if (amt > 0) s.nextRestHealBonusPct += amt; break;
                case EventGpu.ET_Requirement: break;
                case EventGpu.ET_OfferDieSwap:
                {
                    int nAll = EV[EVI.N_DieAll];
                    uint pool = 0; int pc = 0;
                    if (nAll > 32) return SDieN;
                    for (int k = 0; k < nAll; k++)
                    {
                        int d = EV[EV[EVI.O_DieAll] + k];
                        if (d < 0 || d == s.equippedDiceId) continue;   // 最初の賽は表で -1
                        pool |= 1U << k; pc++;
                    }
                    int c0 = -1, c1 = -1, cn = 0;
                    for (int k = 0; k < EV[EVI.K_DieSwapN] && pc > 0; k++)
                    {
                        int at = RunRng.Range(ref s.rng, RK, GpuSim.RK.EventDieSwap, 0, pc);
                        int c = 0;
                        for (int j = 0; j < nAll; j++)
                            if ((pool & (1U << j)) != 0)
                            {
                                if (c == at) { pool &= ~(1U << j); pc--; if (cn == 0) c0 = EV[EV[EVI.O_DieAll] + j]; else c1 = EV[EV[EVI.O_DieAll] + j]; cn++; break; }
                                c++;
                            }
                    }
                    if (EV[EVI.K_DieSwapN] > 2) return SDieN;
                    if (cn == 0) break;
                    // BotHooks.ChooseDieByPower (InventoryPower.DiePowerDelta > 0 の最大・同点は先)
                    int nDice = RT[RTI.N_Dice];
                    int best = -1, bestD = 0;
                    for (int k = 0; k < cn; k++)
                    {
                        int d = k == 0 ? c0 : c1;
                        DiagGpu.RecordDieEv(u.Diag, d, false);
                        int dd = ST[ST[SBI.H_ODieDelta] + s.equippedDiceId * nDice + d];
                        if (dd > bestD) { bestD = dd; best = d; }
                    }
                    if (best >= 0) { s.equippedDiceId = best; DiagGpu.RecordDieEv(u.Diag, best, true); }
                    break;
                }
                case EventGpu.ET_OfferTerminals:
                {
                    int n = amt > 1 ? amt : 1;
                    if (n > 4) return STerms;
                    BitSet128 none = default;
                    int cnt = LootPool.RollTerminals(ref s, n, paramId != 0 ? 2 : 1, none, 1f, GpuSim.RK.EventTerminal, 0, RT, RK, out int r0, out int r1, out int r2, out int r3);
                    if (cnt == 0) break;
                    gains++;
                    ulong offers = (ulong)(uint)(r0 & 0xFF) | ((ulong)(uint)(r1 & 0xFF) << 8) | ((ulong)(uint)(r2 & 0xFF) << 16) | ((ulong)(uint)(r3 & 0xFF) << 24);
                    int pick = TermBot.ChooseReward(ref s, offers, cnt, RT, 0, u);
                    DiagGpu.RecordTermOffer(offers, cnt, (pick >= 0 && pick < cnt) ? pick : -1, true, u.Diag);
                    if (pick >= 0 && pick < cnt) RunStOps.PushDeck(ref s, (int)((offers >> (pick * 8)) & 0xFFUL));
                    break;
                }
                case EventGpu.ET_RemoveTerminal:
                {
                    if (s.deckCount <= EV[EVI.K_MinDeck]) break;
                    int at = TermBot.PruneTarget(ref s, RT);
                    if (at >= 0 && RunFlow.CanRemoveTerminalAt(ref s, at, RT)) { DiagGpu.RecordTermEvent(u.Diag, RunStOps.GetDeck(ref s, at), DiagIdx.TM_EvRemoved); RunStOps.RemoveDeckAt(ref s, at); }
                    break;
                }
                case EventGpu.ET_ObsCopy: break;   // [F-run] ObservatoryState.TakeCopy (ランの外の記録・次のランから効く・得に数えない)
                default: s.ev.stopTy = ty; return SEffect;   // 観測所の写し・永続デバフ など
            }
            return 0;
        }

        static int PickHigher(ref RunSt s, int givenRar, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            bool atCap = givenRar >= 3;
            BitSet512 basePool = default;
            for (int pass = 0; pass < 2 && !BitSet512.Any(ref basePool); pass++)
                for (int id = 1; id <= nItems; id++)
                {
                    int o = ib + id * RTI.ItemStride;
                    if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                    int r = RT[o + RTI.IF_Rarity];
                    if (atCap ? (r != 3) : (r <= givenRar || r > 3)) continue;
                    if (pass == 0 && (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id))) continue;
                    BitSet512.Set(ref basePool, id);
                }
            if (!BitSet512.Any(ref basePool)) return 0;
            BitSet512 pool = LootPool.AxisNarrow(ref s, basePool, GpuSim.RK.ExchangeAxisCat, GpuSim.RK.ExchangeAxisAx, 0, false, RT, RK);
            if (!BitSet512.Any(ref pool)) return 0;
            int got = LootPool.RarityPick(ref s, pool, -1, 0f, RT, RK);
            BitSet512 none = default;
            return CurseGpu.Maybe(ref s, got, ref basePool, CurseGpu.LegChance(ref basePool, -1, 0f, RT), ref none, CurseGpu.KExchange, RT, RK);   // [F-run] 〈呪物の賽〉(GameManager.Tiles.cs:262)
        }

        /// <summary>EventEffectExecutor.Execute (postCombat = true: 戦闘の勝利の後の効果だけ・false: それ以外)。 戻り値 > 0 = 止めた。</summary>
        static int Execute(ref RunSt s, int ch, bool postCombat, ref int trig, ref int turns, ref int relics, ref int gains,
            ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            // 確率分岐・賽ロールも 1 つの輪で回す (ExecLeaf の呼ぶ所を 1 か所にする)
            int co = ChO(ch, ET);
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            int brBase = ET[ETI.O_Branches];
            for (int k = 0; k < eCnt; k++)
            {
                int eo = EfO(eOff + k, ET);
                bool pc = (ET[eo + ETI.EF_Flags] & ETI.EfF_PostCombat) != 0;
                if (pc != postCombat) continue;
                int ty = ET[eo + ETI.EF_Type];
                int sOff = eOff + k, sCnt = 1;
                if (ty == EventGpu.ET_Probability || ty == EventGpu.ET_DieRoll)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    if (bCnt == 0) continue;
                    int picked;
                    if (ty == EventGpu.ET_Probability)
                    {
                        float total = 0f;
                        for (int bi = 0; bi < bCnt; bi++) total = FX.Add(total, Interop.IntAsFloat((uint)ET[brBase + (bOff + bi) * ETI.BrStride + ETI.BR_WeightBits]));
                        if (total <= 0f) continue;
                        float r = FX.Mul(RunRng.Value(ref s.rng, RK, GpuSim.RK.EventExec1), total);
                        picked = bCnt - 1;
                        for (int bi = 0; bi < bCnt; bi++)
                        {
                            r = FX.Sub(r, Interop.IntAsFloat((uint)ET[brBase + (bOff + bi) * ETI.BrStride + ETI.BR_WeightBits]));
                            if (r <= 0f) { picked = bi; break; }
                        }
                    }
                    else
                    {
                        int dOff = EV[EV[EVI.O_Faces] + s.equippedDiceId * 2], dN = EV[EV[EVI.O_Faces] + s.equippedDiceId * 2 + 1];
                        int kind = ET[eo + ETI.EF_ParamId], target = ET[eo + ETI.EF_Amount];
                        if (kind <= 0)
                        {
                            int face = EV[dOff + RunRng.Range(ref s.rng, RK, GpuSim.RK.EventDieRoll, 0, dN)];
                            picked = face >= target ? 0 : 1;
                        }
                        else
                        {
                            int d1 = EV[dOff + RunRng.Range(ref s.rng, RK, GpuSim.RK.EventDieRoll, 0, dN)];
                            int d2 = EV[dOff + RunRng.Range(ref s.rng, RK, GpuSim.RK.EventDieRoll, 0, dN)];
                            picked = EventGpu.EvalDieRoll2(d1, d2, kind, target) ? 0 : 1;
                        }
                        if (picked >= bCnt) continue;
                    }
                    int bo = brBase + (bOff + picked) * ETI.BrStride;
                    sOff = ET[bo + ETI.BR_EffOff]; sCnt = ET[bo + ETI.BR_EffCnt];
                }
                for (int si = 0; si < sCnt; si++)
                {
                    int st = ExecLeaf(ref s, EfO(sOff + si, ET), ref trig, ref turns, ref relics, ref gains, RT, ET, EV, RK, PT, ST, u);
                    if (st != 0) return st;
                    if ((trig & 8) != 0) break;   // P1-10: 死亡時は分岐内の後続効果を打ち切り
                }
                if ((trig & 8) != 0) break;   // P1-10: 死亡時は後続効果を打ち切り
            }
            return 0;
        }

        /// <summary>GameManager.AddInstability (「取る」の点・〈防嵐の天幕〉の半分)。 不安定化の時計の層だけ。 点は s.ev.instPts に溜める (地図へは地図の担当)。</summary>
        static void AddInstTake(ref RunSt s, int pts, bool instMode, ArrayView<int> EV)
        {
            if (!instMode || pts <= 0) return;
            int cut = 0;
            if (RunStOps.Owns(ref s, EV[EVI.K_Tent]))
            {
                if (s.tentDepth != s.depth) { s.tentDepth = s.depth; s.tentUses = 0; }
                if (s.tentUses < EV[EVI.K_TentActions]) { s.tentUses++; cut = pts - pts / 2; }
            }
            s.ev.instPts += pts - cut;
        }

        /// <summary>GameManager.SettleEventInstability。</summary>
        static void Settle(ref RunSt s, int relics, int gains, bool postCombat, bool instMode, ArrayView<int> EV)
        {
            if (!postCombat) s.ev.gainCounted = 0;
            if (relics > 0) AddInstTake(ref s, EV[EVI.K_InstTake] * relics, instMode, EV);
            else if (gains > 0 && s.ev.gainCounted == 0) AddInstTake(ref s, EV[EVI.K_InstWin], instMode, EV);
            if (relics > 0 || gains > 0) s.ev.gainCounted = 1;
        }

        // ── EventDatabase.Pick (地図の重みつき) ──
        static float EvWeight(ref RunSt s, int ei, EvMap m, ArrayView<int> ET, ArrayView<int> EV)
        {
            int fl = ET[EvO(ei, ET) + ETI.EV_Flags];
            float mul = 1f;
            if ((fl & ETI.EvF_WtPursuit) != 0)
            {
                float t = 1f;
                if ((m.flags & MMap) != 0 && (m.flags & MFoe) != 0)
                {
                    if (EtaValid(m)) t = Fk(EV, EVI.K_PursChased);
                    else if (m.hopsFoe <= EV[EVI.K_FoeNear] && (m.flags & MOutside) == 0) t = Fk(EV, EVI.K_PursNear);
                }
                mul = FX.Mul(mul, t);
            }
            if ((fl & ETI.EvF_WtMap) != 0) { float t = 1f; if ((m.flags & MMapLow) != 0) t = Fk(EV, EVI.K_MapLowMul); mul = FX.Mul(mul, t); }
            if ((fl & ETI.EvF_WtMat) != 0)
            {
                float t = 1f;
                if (s.weaponMaterials >= EV[EVI.K_MatManyAt]) t = Fk(EV, EVI.K_MatManyMul);
                else if (s.weaponMaterials >= EV[EVI.K_MatSomeAt]) t = Fk(EV, EVI.K_MatSomeMul);
                mul = FX.Mul(mul, t);
            }
            float b = 1f; if ((fl & ETI.EvF_Rare) != 0) b = 0.33f;
            return FX.Mul(b, mul);
        }

        public static int PickEvent(ref RunSt s, bool excludeRandom, EvMap m, ArrayView<int> ET, ArrayView<int> EV, ArrayView<ulong> RK)
        {
            int nEv = ET[ETI.N_Events];
            BitSet128 avail = default, prio = default;
            int availCnt = 0, prioCnt = 0;
            for (int ei = 0; ei < nEv; ei++)
            {
                if (!EventGpu.IsEventAvailable(ref s, ei, excludeRandom, ET)) continue;
                BitSet128.Set(ref avail, ei); availCnt++;
                if ((ET[EvO(ei, ET) + ETI.EV_Flags] & ETI.EvF_Prio) != 0) { BitSet128.Set(ref prio, ei); prioCnt++; }
            }
            if (availCnt == 0) return -1;
            if (prioCnt > 0)
            {
                int chain = RunStOps.HasFlag(ref s, ET[ETI.ID_FlagProphecy]) ? ET[ETI.ID_FlagProphecy]
                          : RunStOps.HasFlag(ref s, ET[ETI.ID_FlagConviction]) ? ET[ETI.ID_FlagConviction] : -1;
                if (chain >= 0)
                {
                    BitSet128 only = default; int c = 0;
                    for (int ei = 0; ei < nEv; ei++)
                    {
                        if (!BitSet128.Get(ref prio, ei)) continue;
                        ulong req = ((ulong)(uint)ET[EvO(ei, ET) + ETI.EV_ReqFlagLo]) | (((ulong)(uint)ET[EvO(ei, ET) + ETI.EV_ReqFlagHi]) << 32);
                        if ((req & (1UL << chain)) != 0) { BitSet128.Set(ref only, ei); c++; }
                    }
                    if (c > 0) { prio = only; prioCnt = c; }
                }
            }
            BitSet128 pool = avail; int poolCnt = availCnt;
            if (prioCnt > 0)
            {
                float maxC = 0f;
                for (int ei = 0; ei < nEv; ei++)
                {
                    if (!BitSet128.Get(ref prio, ei)) continue;
                    float c = Interop.IntAsFloat((uint)ET[EvO(ei, ET) + ETI.EV_PrioChanceBits]);
                    if (c > maxC) maxC = c;
                }
                if (RunRng.Value(ref s.rng, RK, GpuSim.RK.EventDb1) < maxC) { pool = prio; poolCnt = prioCnt; }
            }
            float total = 0f; int last = -1;
            for (int ei = 0; ei < nEv; ei++) { if (!BitSet128.Get(ref pool, ei)) continue; total = FX.Add(total, EvWeight(ref s, ei, m, ET, EV)); last = ei; }
            float r = FX.Mul(RunRng.Value(ref s.rng, RK, GpuSim.RK.EventDb2), total);
            for (int ei = 0; ei < nEv; ei++)
            {
                if (!BitSet128.Get(ref pool, ei)) continue;
                r = FX.Sub(r, EvWeight(ref s, ei, m, ET, EV));
                if (r <= 0f) return ei;
            }
            return last;
        }

        // ── FloorManager.PickEnemy ──
        static int PickEnemy(ref RunSt s, ArrayView<int> EV, ArrayView<ulong> RK)
        {
            int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
            int o = EV[EVI.O_Enemy] + d * 4;
            int cOff = EV[o], cN = EV[o + 1], nOff = EV[o + 2], nN = EV[o + 3];
            if (cN <= 0) return -1;
            if (nN > 0 && RunRng.Chance(ref s.rng, RK, GpuSim.RK.EnemyPreferNew, 0.5f))
                return EV[nOff + RunRng.Range(ref s.rng, RK, GpuSim.RK.EnemyPickNew, 0, nN)];
            return EV[cOff + RunRng.Range(ref s.rng, RK, GpuSim.RK.EnemyPick, 0, cN)];
        }

        static void AddNav(ref RunSt s, int ch, ArrayView<int> EV)
        {
            if ((ChFlags(ch, EV) & EVI.CF_Nav) == 0) return;
            if (s.ev.nav0 < 0) s.ev.nav0 = ch;
            else if (s.ev.nav1 < 0) s.ev.nav1 = ch;
            else s.ev.nav1 = -2;
        }

        /// <summary>GameManager.BeginEventEncounter (航行の Step の中・イベントの点に着いた時 / 終点の安全弁 valve)。 phase を EventEncounter (出せなければ MapNavigation) にする。
        /// 戻り値 0 = 進んだ・SObs = 〈さびれた観測所〉が当たった (移していない)・SBoss = ボス戦へ (StartBossTile・取りまとめ役)。</summary>
        public static int Begin(ref RunSt s, EvMap m, bool valve, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ArrayView<ulong> RK)
        {
            s.ev.resolved = 0; s.ev.evCombat = 0; s.ev.bossAsh = valve ? 1 : 0;
            s.ev.pendTurns = 0; s.ev.nav0 = -1; s.ev.nav1 = -1;   // TakePendingTurns / TakePendingNav (持ち越さない)
            int af = EV[EVI.K_AshFirst], ar = EV[EVI.K_AshRevisit];
            int rId = ET[ETI.ID_Resolve], tId = ET[ETI.ID_Truth];
            bool seen = (af >= 0 && RunStOps.HasSeenEv(ref s, af)) || (ar >= 0 && RunStOps.HasSeenEv(ref s, ar));
            bool resolve = s.layer6Unlocked != 0 || RunStOps.Owns(ref s, rId) || RunStOps.Owns(ref s, tId);
            bool truth = s.layer7Unlocked != 0 || RunStOps.Owns(ref s, tId);
            int forced = -1;
            if (s.depth == EV[EVI.K_AshDepth] && !seen && resolve && !truth) forced = s.ev.ashRevisit != 0 ? ar : af;
            if (valve && forced < 0) { s.ev.bossAsh = 0; return Stop(ref s, SBoss); }
            int ei = forced;
            if (ei < 0)
            {
                if (!RunStOps.HasFlag(ref s, ET[ETI.ID_FlagObs]) && RunRng.Chance(ref s.rng, RK, GpuSim.RK.EventObservatory, Fk(EV, EVI.K_ObsChance)))
                {
                    if (s.ev.obsEv <= 0) return Stop(ref s, SObs);
                    ei = (s.ev.obsEv & 0xFFFF) - 1; RunStOps.SetFlag(ref s, ET[ETI.ID_FlagObs], true);
                    if ((s.ev.obsEv & 0x10000) != 0)
                    {
                        EventGpu.GrantObsCopyBonus(ref s, RT, ET, RK);
                        s.ev.instPts += MapSystem.FreeMove.FreeMapParams.InstabilityTake;
                    }
                }
                else
                ei = PickEvent(ref s, false, m, ET, EV, RK);
            }
            s.ev.currentEvId = ei;
            if (ei < 0)
            {
                if (valve) { s.ev.bossAsh = 0; return Stop(ref s, SBoss); }
                s.phase = RunPhase.MapNavigation;
                return 0;
            }
            s.phase = RunPhase.EventEncounter;
            return 0;
        }

        // ── GameManager.ConfirmEventEncounter ──
        static int Confirm(ref RunSt s, ArrayView<int> RT)
        {
            bool curNull = s.ev.currentEvId < 0;
            if (s.ev.resolved == 0 && !curNull) return 0;
            s.ev.currentEvId = -1;
            if (s.php <= 0 && !RunFlow.TryGravestoneSurvive(ref s, RT))
            {
                s.ev.bossAsh = 0; s.ev.pendTurns = 0; s.ev.nav0 = -1; s.ev.nav1 = -1; s.ev.postCh = -1;
                s.isRunActive = 0; s.phase = RunPhase.GameOver;
                return 0;
            }
            if (s.ev.bossAsh != 0) { s.ev.bossAsh = 0; return Stop(ref s, SBoss); }   // StartBossTile (取りまとめ役)
            s.phase = RunPhase.MapNavigation;
            // PassEventTurns: 航行の効果 (s.ev.nav0/nav1) → ターン (s.ev.pendTurns) は地図の担当が回す。 合図は残したまま返す
            return 0;
        }

        /// <summary>局面ごとに 1 回呼ぶ。 phase == EventEncounter (AutoRunner.DoEvent) / BattleResult で PostCombat が SEventWin で止めた時 (イベントの戦闘の勝ち)。
        /// 戻り値 0 = 進んだ・> 0 = 止めた (S*・s.ev.stop にも残す)。 地図へ渡す合図: phase == MapNavigation で s.ev.nav0/nav1 (航行の効果の選択肢) と s.ev.pendTurns (進めるターン)。
        /// 地図の担当が回したら nav0 = nav1 = -1・pendTurns = 0 に戻す。 phase == Combat になったら s.ev.enemy (EventRoomTables.EnemyNames の番号 + 1) の戦闘を始める (担当 cmb)。
        /// 大きな関数 (点を付ける・効果を実行する) は呼ぶ所を 1 か所にしてある (ILGPU が全部を展開するので、 写しが増えると読み込みが重い)。</summary>
        public static int Step(ref RunSt s, EvMap m, ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            bool win = s.phase == RunPhase.BattleResult && s.post.stop == PostCombat.SEventWin;
            int ch = -1;
            if (win)
            {
                // ConfirmBattleResult の「イベントの戦闘の勝利の後の効果」: AddBattleWinInstability → ApplyPostCombatEffects → Clear → MapNavigation → PassEventTurns
                s.post.stop = 0; s.ev.evCombat = 0;
                bool im = (s.post.ctx & PostCombat.CInstMode) != 0;
                int q0 = s.ev.instPts;   // [F-run]
                AddInstTake(ref s, EV[EVI.K_InstWin], im, EV);
                s.drv.instB += s.ev.instPts - q0;   // [F-run] 勝ちの不安定化の通算 (通常の戦闘と同じ理由)
                // 〈嵐読みの風見鶏〉: 勝ちの点を足した後に今の点が嵐の中なら (区切りの突き合わせは PostRef が数えた CVaneStorm・ランの通しは地図の担当が FreeMapGpu.InStormNow で入れる)
                if (RunStOps.Owns(ref s, EV[EVI.K_Vane]) && (s.post.ctx & PostCombat.CVaneStorm) != 0)
                {
                    RunFlow.AddCoins(ref s, EV[EVI.K_VaneGold]);
                    if (im) s.ev.instPts -= EV[EVI.K_VaneCalm];
                }
                ch = s.ev.postCh;
            }
            else
            {
                if (s.phase != RunPhase.EventEncounter) return Stop(ref s, SPhase);
                int cur = s.ev.currentEvId;
                if (cur >= 0 && (EV[EV[EVI.O_Ev] + cur * EVI.EvStride + EVI.ES_Flags] & EVI.EF_Obs) != 0 && s.ev.obsEv <= 0) return Stop(ref s, SObs);   // [F-run] 版が分かれば部屋を回す
                s.ev.stuck++;
                if (s.ev.stuck > 40) { s.ev.currentEvId = -1; int r = Confirm(ref s, RT); s.ev.lastRes = cur; return r; }
                if (cur < 0 || cur == s.ev.lastRes) return Confirm(ref s, RT);
                int mask = SelectableMask(ref s, cur, m, RT, ET, EV);
                int hit = FloorMaxHit(ref s, EV);
                int unk = 0;
                int idx = PickSafeChoice(ref s, cur, mask, hit, m, RT, ET, EV, ref unk);
                // [まとめ 9] AutoRunner.Events.cs:46-55: RL の口 (灰に埋もれた基地を除く) → 選べなければ PickSafeChoice をもう 1 回 (同点くじを 1 つ引く)
                if (u.mode != 0 && (EV[EV[EVI.O_Ev] + cur * EVI.EvStride + EVI.ES_Flags] & EVI.EF_Ash) == 0) idx = UltraEvent(ref s, cur, mask, hit, idx, m, RT, ET, EV, u, ref unk);
                if ((mask & (1 << idx)) == 0) idx = PickSafeChoice(ref s, cur, mask, hit, m, RT, ET, EV, ref unk);
                if (unk != 0) { s.ev.stopTy = unk; return Stop(ref s, SEffect); }
                s.ev.lastRes = cur;
                // GameManager.ResolveEventChoice
                if (s.ev.resolved != 0 || (mask & (1 << idx)) == 0) return 0;
                ch = ET[EvO(cur, ET) + ETI.EV_ChOff] + idx;
            }
            int trig = 0, turns = 0, relics = 0, gains = 0;
            if (ch >= 0)
            {
                int st = Execute(ref s, ch, win, ref trig, ref turns, ref relics, ref gains, RT, ET, EV, RK, PT, ST, u);
                if (st != 0) return Stop(ref s, st);
            }
            if (win)
            {
                if (ch >= 0) Settle(ref s, relics, gains, true, (s.post.ctx & PostCombat.CInstMode) != 0, EV);
                s.ev.postCh = -1; s.ev.currentEvId = -1;
                if (s.php <= 0 && !RunFlow.TryGravestoneSurvive(ref s, RT))
                {
                    s.ev.pendTurns = 0; s.ev.nav0 = -1; s.ev.nav1 = -1;
                    s.isRunActive = 0; s.phase = RunPhase.GameOver;
                    return 0;
                }
                s.phase = RunPhase.MapNavigation;
                return 0;
            }
            // EventEncounter.ResolveChoice の残り
            int ei = s.ev.currentEvId;
            if ((ET[EvO(ei, ET) + ETI.EV_Flags] & ETI.EvF_Once) != 0) RunStOps.SetSeenEv(ref s, ei);
            s.ev.pendTurns += turns;
            AddNav(ref s, ch, EV);
            if (s.ev.nav1 == -2) return Stop(ref s, SNav);
            s.ev.postCh = (ChFlags(ch, EV) & EVI.CF_Post) != 0 ? ch : -1;
            Settle(ref s, relics, gains, false, (m.flags & MInstMode) != 0, EV);
            s.ev.resolved = 1;
            if ((trig & 8) != 0 || s.php <= 0)
            {
                if (s.php <= 0 && RunFlow.TryGravestoneSurvive(ref s, RT))
                {
                    trig &= ~8;
                }
                else
                {
                    // P1-10: 非戦闘イベント・戦闘突入前効果で HP <= 0 なら即座に敗北終了
                    s.ev.evCombat = 0; s.ev.bossAsh = 0;
                    s.ev.pendTurns = 0; s.ev.nav0 = -1; s.ev.nav1 = -1;
                    s.ev.postCh = -1; s.ev.currentEvId = -1;
                    s.isRunActive = 0; s.phase = RunPhase.GameOver;
                    return 0;
                }
            }
            if ((trig & 3) != 0)
            {
                // StartEventCombat (エリートでも敵は FloorManager.PickEnemy)
                s.ev.evCombat = 1;
                int en = PickEnemy(ref s, EV, RK);
                if (en < 0) return Stop(ref s, SEnemy);
                s.ev.enemy = en + 1;
                s.phase = RunPhase.Combat;
                return 0;
            }
            if ((trig & 4) != 0)
            {
                // RandomEvent を含まない抽選で 1 回だけ振り直す
                int ne = PickEvent(ref s, true, m, ET, EV, RK);
                if (ne >= 0)
                {
                    if ((EV[EV[EVI.O_Ev] + ne * EVI.EvStride + EVI.ES_Flags] & EVI.EF_Obs) != 0) return Stop(ref s, SObs);
                    s.ev.currentEvId = ne; s.ev.resolved = 0;
                }
                else { s.ev.currentEvId = -1; s.ev.resolved = 1; }
            }
            return 0;
        }
    }
}
