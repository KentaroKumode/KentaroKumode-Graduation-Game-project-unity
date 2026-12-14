// 第 4 波 (山札): 山札の軸 19 品 (items.json の axis = Deck・ref_root の TerminalCards.DeckItems の旗 17 + 〈組み置きの配線束〉〈整理された工具箱〉 = 戦闘の始めの 2 品)。
// 行の対応 (ref_root/Assets/Scripts):
//   旗 = CombatSystem/TerminalCards.cs:36-58 (DeckItems)・:1383-1397 (DeckItemsOf)・数値 = :479-495
//   解決 = TerminalCards.Resolve の :1057 (〈型合わせの古鍵〉・撃の中)・:1180 ApplyDeckItems (6c・:1220-1275)
//   山札の出し入れ = TerminalDeckState.BeforeShuffle (:1648-1668・〈無銘の設計図〉〈永久機関の主軸〉)・DrawTurn (:1686-1750・手札 +N)・DisposeFired (:1912-1932・〈解体屋の袋〉)・BeginBattle の後 MovePermanentsToBoard (:1619)
//   戦闘の始め = CombatManager.Terminals.cs:58-90 (BeginTerminalDeck: 〈組み置きの配線束〉の 1 ターン目の +2・〈整理された工具箱〉の手札 +1・〈常設の作業台〉の常設を場へ)
//   出来事 = CombatManager.Terminals.cs:286-300 RaiseTerminalEvents (使い捨て 1 枚ごとに OnTerminalDispose 量 1) → 〈焼き入れの挟み〉(DeckEffects.cs:21) の Kw.DamageEnemy 3
//            〈仕込みの切替器〉(DeckEffects.cs:42) は OnPostDealDamage で当たるたびボスの混乱 +1 (配線の時に基本以外が 3 枚以上発動したターンだけ)
//   BOT = AutoRunner.Terminals.cs:159-162 (〈焼き入れの挟み〉の extraDmg)・:92 (〈仕込みの切替器〉の ItemGaugeEstimate)・:291 (次のターンに多く引く枚数の flat は AxTerm.Bot.Sums が既に写している)
// 届かない品: 〈留め金の栞〉〈取っておきの銀弾〉は「残す印で残した端子を発動したターン」でだけ働く。 BOT (Super) の残す方策 (handKeepPolicy) は既定で None = 印を付けない
//   (AutoRunner.Terminals.cs:854) ので、 本物でも一度も働かない。 登録して持たせるが、 効果は書かない (keptUsed = 0)・本物の側の見張り (AxTerm.CheckTurn の kept != null) と
//   AxDeck.Tables の handKeepPolicy の確かめで、 印が付く設定になったら止まる。
// 出来事の並べ替え: Exec は〈焼き入れの挟み〉(DamageEnemy だけ)・〈仕込みの切替器〉(AddGaugeIn だけ) の 2 品で、 どちらも Raise を使わない。
// 配列を作らない・例外を投げない (ILGPU)。 float の四則は FX。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int dkf;                        // DeckItems の旗 (TerminalBattleState.deckItems・戦闘の始めに持ち物から)
        public int dkHand;                     // 毎ターンの手札 +N (TerminalBattleState.handBonus・〈整理された工具箱〉・戦闘の始めの山札で決める)
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxDeck.Tables.cs。</summary>
    public static partial class AxDeck
    {
        // 品の番号 (帯 Band.Deck = 192..223)。 192〜 = 効果クラスの 2 品 → 戦闘の始めの 2 品 → DeckItems の旗の順 (TerminalCards.cs:41-57)
        public const int Tongs = 192, Switchboard = 193, SparePlug = 194, Toolbox = 195,
            Clasp = 196, AuxGear = 197, IdleWeight = 198, Rewind = 199, Mold = 200, Crucible = 201, Blueprint = 202, Seamless = 203, Folded = 204, Bag = 205, Workbench = 206, Ash = 207,
            Engine = 208, Pride = 209, Broom = 210, Last = 210;

        static int Fl(ref St s, int code, DeckItems f) => Fx.Owns(ref s, code) ? (int)f : 0;

        /// <summary>持ち物 (St の own のビット) から DeckItems の旗 (TerminalCards.DeckItemsOf の写し)。 CPU の見張り (Tables) も同じ関数で本物と比べる。</summary>
        public static int Flags(ref St s)
            => Fl(ref s, Tongs, DeckItems.Tongs) | Fl(ref s, Switchboard, DeckItems.Switchboard) | Fl(ref s, Clasp, DeckItems.Clasp) | Fl(ref s, AuxGear, DeckItems.AuxGear)
             | Fl(ref s, IdleWeight, DeckItems.IdleWeight) | Fl(ref s, Rewind, DeckItems.Rewind) | Fl(ref s, Mold, DeckItems.Mold) | Fl(ref s, Crucible, DeckItems.Crucible)
             | Fl(ref s, Blueprint, DeckItems.Blueprint) | Fl(ref s, Seamless, DeckItems.Seamless) | Fl(ref s, Folded, DeckItems.Folded) | Fl(ref s, Bag, DeckItems.Bag)
             | Fl(ref s, Workbench, DeckItems.Workbench) | Fl(ref s, Ash, DeckItems.Ash) | Fl(ref s, Engine, DeckItems.Engine) | Fl(ref s, Pride, DeckItems.Pride)
             | Fl(ref s, Broom, DeckItems.Broom);

        static bool Diag(ArrayView<int> T) => T[T[TI.ItemBase] + TI.I_Diag] != 0;

        /// <summary>戦闘の始め (持ち物を入れた後・AxTerm.BeginBattle で山を切った後・OnBattleStart の前): 旗・〈組み置きの配線束〉の 1 ターン目の手札 +2・〈整理された工具箱〉の手札 +1
        /// (戦闘の始めの山札が 12 枚以下)・〈常設の作業台〉の山の常設を全部場へ (山の末尾から・MovePermanentsToBoard)。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            s.dkf = Flags(ref s);
            if (Fx.Owns(ref s, SparePlug)) s.ts.extraNext += TerminalCards.SparePlugDraw;
            if (Fx.Owns(ref s, Toolbox) && s.deckN <= TerminalCards.ToolboxMaxDeck) s.dkHand = TerminalCards.ToolboxHand;
            if ((s.dkf & (int)DeckItems.Workbench) != 0)
                for (int i = AxTerm.PN(s.draw) - 1; i >= 0; i--)
                {
                    int c = AxTerm.PG(s.draw, i);
                    if (AxTerm.Perm(T, ref s, c)) { s.perm = AxTerm.PPush(s.perm, c); s.draw = AxTerm.PRemoveAt(s.draw, i); }
                }
        }

        /// <summary>効果クラスの Execute (DeckEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Tongs: Fx.DamageEnemy(ref s, TemperTongs.Damage, T); return;                                                  // OnTerminalDispose: 使い捨て 1 枚ごとに防御無視 3 (解決中は預ける)
                case Switchboard:                                                                                                   // OnPostDealDamage
                    if (Fx.Hit(ref s) && s.tw.fnb >= TerminalCards.SwitchboardNeed) BossFx.AddGaugeIn(ref s, T, PrimedSwitchboard.Gauge);   // Active() = このターンの結果の firedNonBasic
                    return;
            }
        }

        /// <summary>TerminalDeckState.BeforeShuffle (:1648): 捨て札を山へ切り直す直前。 切り直しの数 → 〈巡りの鐘〉→〈無銘の設計図〉(捨て札の基本の札を 1 枚この戦闘から外す)→〈永久機関の主軸〉。
        /// 戻り値 = この切り直しで追加に引く枚数。 s は 32 本がそろった所 (AxTerm.Draw) からだけ書く。</summary>
        public static int BeforeShuffle(ArrayView<int> T, ref St s)
        {
            s.ts.shuffles++; s.ts.shufNow += AxTerm.PN(s.discard); s.ts.extraNext += s.ts.bells;
            int f = s.dkf;
            if ((f & (int)DeckItems.Blueprint) != 0)
            {
                int total = AxTerm.PN(s.draw) + AxTerm.PN(s.discard) + AxTerm.PN(s.hand) + AxTerm.PN(s.perm);   // Remaining (山 + 捨て札 + 手札 + 場に残る端子)
                if (total > TerminalCards.MinDeckSize)
                    for (int i = 0; i < AxTerm.PN(s.discard); i++)
                    {
                        int c = AxTerm.PG(s.discard, i);
                        if ((AxTerm.CFL(T, ref s, c, AxTerm.CF_Flags) & AxTerm.FL_Basic) == 0) continue;
                        s.discard = AxTerm.PRemoveAt(s.discard, i);
                        if (AxTerm.KeepsLastAttack(T, ref s, c)) { s.discard = AxTerm.PInsertAt(s.discard, i, c); continue; }   // 最後の攻撃の端子は外さない
                        s.exiled = AxTerm.PPush(s.exiled, c);
                        if (Diag(T)) Fx.Mark(ref s, Blueprint);
                        break;
                    }
            }
            if ((f & (int)DeckItems.Engine) != 0)
            {
                if (s.ts.shuffles % TerminalCards.EngineEvery == 0) { s.ts.dbl = 1; if (Diag(T)) Fx.Mark(ref s, Engine); }
                if (s.ts.engT < TerminalCards.EngineDrawMax) { s.ts.engT++; if (Diag(T)) Fx.Mark(ref s, Engine); return 1; }
            }
            return 0;
        }

        /// <summary>DisposeFired の〈解体屋の袋〉(:1923): この戦闘の使い捨ての回数が BagEvery の倍数をまたぐたび、 最後に外れた使い捨てを 1 枚次のターンの手札へ (1 戦闘 BagMax 回まで)。
        /// dnow = このターンに使った使い捨ての数 (o.disposedNow)・st.disposedTotal はこのターンの分を足した後。</summary>
        public static void BagReturn(ArrayView<int> T, ref St s, int dnow)
        {
            if ((s.dkf & (int)DeckItems.Bag) == 0 || dnow <= 0) return;
            int n = s.ts.disposedTotal / TerminalCards.BagEvery - (s.ts.disposedTotal - dnow) / TerminalCards.BagEvery;
            for (int k = 0; k < n && s.ts.bagN < TerminalCards.BagMax; k++)
            {
                int j = -1;
                for (int i = AxTerm.PN(s.exiled) - 1; i >= 0 && j < 0; i--)
                    if ((AxTerm.CFL(T, ref s, AxTerm.PG(s.exiled, i), AxTerm.CF_Flags) & AxTerm.FL_Disp) != 0) j = i;
                if (j < 0) break;
                s.retNext = AxTerm.PPush(s.retNext, AxTerm.PG(s.exiled, j)); s.exiled = AxTerm.PRemoveAt(s.exiled, j); s.ts.bagN++;
                if (Diag(T)) Fx.Mark(ref s, Bag);
            }
        }

        /// <summary>ApplyDeckItems (6c・:1220): 全部の発動が決まった後に効く物。 攻撃 +N は撃 1 つずつ (再起動の撃も)。 diag = 網羅の印だけ立てる (解決はしない・本体の配線の後に呼ぶ)。
        /// 候補の輪の中 (BOT の Resolve) からは diag = false で呼ぶ (s は読むだけ)。</summary>
        public static void Items6c(ArrayView<int> T, ref St s, ref TS st, Pk board, int m, int nd, ref TO o, bool diag)
        {
            int f = s.dkf;
            if (f == 0) return;
            // [rest-c] 残す印で残した札 (繋ぎの賽・state.kept) をこのターンに発動したか (名前で・常設は数えない)・続いた数 (TerminalCards.cs:1220-1227)
            int keptUsed = 0;
            if (st.keptC != 0)
                for (int sl = 0; sl < m && keptUsed == 0; sl++)
                    if (AxTerm.Fired(ref o, sl) && AxTerm.PG(board, sl) == st.keptC - 1 && (AxTerm.CFL(T, ref s, st.keptC - 1, AxTerm.CF_Flags) & AxTerm.FL_Perm) == 0) keptUsed = 1;
            st.keptStreak = keptUsed > 0 ? st.keptStreak + 1 : 0;
            int supports = 0;   // 発動した補助の端子 (基本の〈時計〉は数えない)
            for (int q = 0; q < o.nF; q++)
            {
                int c = AxTerm.PG(board, AxTerm.FS(ref o, q));
                if (AxTerm.CFL(T, ref s, c, AxTerm.CF_Kind) == (int)TerminalKind.Support && (AxTerm.CFL(T, ref s, c, AxTerm.CF_Flags) & AxTerm.FL_Basic) == 0) supports++;
            }
            int perms = 0;      // 〈常設の作業台〉: 場の常設の端子 (止まっていない・基本の〈時計〉を除く)
            if ((f & (int)DeckItems.Workbench) != 0)
                for (int sl = 0; sl < m; sl++)
                {
                    if (((s.vStop >> sl) & 1) != 0) continue;   // ヴェスカ〈停滞する時間〉で止まった札は数えない
                    int fl = AxTerm.CFL(T, ref s, AxTerm.PG(board, sl), AxTerm.CF_Flags);
                    if ((fl & AxTerm.FL_Perm) != 0 && (fl & AxTerm.FL_Basic) == 0) perms++;
                }
            int disp = o.disposedNow, each = 0;
            if ((f & (int)DeckItems.Tongs) != 0 && disp > 0) { each += TerminalCards.TongsAttack * disp; if (diag) Fx.Mark(ref s, Tongs); }
            if ((f & (int)DeckItems.Clasp) != 0 && keptUsed > 0) { each += TerminalCards.ClaspAttack; o.blockAdd += TerminalCards.ClaspBlock; if (diag) Fx.Mark(ref s, Clasp); }   // [rest-c] 〈留め金の栞〉
            if ((f & (int)DeckItems.AuxGear) != 0 && supports > 0) { o.blockAdd += TerminalCards.AuxGearBlock * (supports < TerminalCards.AuxGearMax ? supports : TerminalCards.AuxGearMax); if (diag) Fx.Mark(ref s, AuxGear); }
            if ((f & (int)DeckItems.Pride) != 0 && disp > 0)
            {
                int n = disp < TerminalCards.PrideMax ? disp : TerminalCards.PrideMax;
                each += TerminalCards.PrideAttack * n; o.blockAdd += TerminalCards.PrideBlock * n; if (diag) Fx.Mark(ref s, Pride);
            }
            if ((f & (int)DeckItems.Broom) != 0 && disp > 0)
            {
                o.blockAdd += TerminalCards.BroomBlock * disp; if (disp >= TerminalCards.BroomDrawNeed) st.extraNext += TerminalCards.BroomDrawMax; if (diag) Fx.Mark(ref s, Broom);
            }
            if ((f & (int)DeckItems.Rewind) != 0 && st.shufNow > 0)
            {
                each += st.shufNow < TerminalCards.RewindMax ? st.shufNow : TerminalCards.RewindMax; o.blockAdd += TerminalCards.RewindBlock; if (diag) Fx.Mark(ref s, Rewind);
            }
            if ((f & (int)DeckItems.Crucible) != 0 && disp > 0) { each += TerminalCards.CruciblePer * st.disposedTotal; if (diag) Fx.Mark(ref s, Crucible); }
            if ((f & (int)DeckItems.Seamless) != 0 && supports > 0)
            {
                each += TerminalCards.SeamlessAttack * supports; o.armorPen += TerminalCards.SeamlessPen * supports; o.blockAdd += TerminalCards.SeamlessBlock * supports;
                o.damageMul = FX.Mul(o.damageMul, FX.Add(1f, FX.Mul(TerminalCards.SeamlessFinalPct, (float)supports)));
                if (diag) Fx.Mark(ref s, Seamless);
            }
            if (perms > 0)      // 〈常設の作業台〉 (上限 WorkbenchMax 枚)
            {
                int n = perms < TerminalCards.WorkbenchMax ? perms : TerminalCards.WorkbenchMax;
                each += TerminalCards.WorkbenchPer * n; o.blockAdd += TerminalCards.WorkbenchBlock * n;
                o.damageMul = FX.Mul(o.damageMul, FX.Add(1f, FX.Mul(TerminalCards.WorkbenchFinalPct, (float)n)));
                if (diag) Fx.Mark(ref s, Workbench);
            }
            if ((f & (int)DeckItems.Ash) != 0 && st.disposedTotal >= TerminalCards.AshNeed)
            {
                o.damageMul = FX.Mul(o.damageMul, FX.Add(1f, FX.Mul(TerminalCards.AshPer, (float)st.disposedTotal))); if (diag) Fx.Mark(ref s, Ash);
            }
            if (each > 0 && o.nHit > 0)
            {
                o.hv0 += each; if (o.nHit > 1) o.hv1 += each; if (o.nHit > 2) o.hv2 += each; if (o.nHit > 3) o.hv3 += each; if (o.nHit > 4) o.hv4 += each; if (o.nHit > 5) o.hv5 += each; if (o.nHit > 6) o.hv6 += each; if (o.nHit > 7) o.hv7 += each; if (o.nHit > 8) o.hv8 += each;   // [rest-d]

                o.attackAdd += each * o.nHit;
            }
            if ((f & (int)DeckItems.Folded) != 0 && keptUsed > 0) { o.damageMul = FX.Mul(o.damageMul, FX.Add(1f, FX.Mul(TerminalCards.FoldedPerStreak, (float)st.keptStreak))); if (diag) Fx.Mark(ref s, Folded); }   // [rest-c] 〈取っておきの銀弾〉
            if ((f & (int)DeckItems.Switchboard) != 0 && o.firedNonBasic >= TerminalCards.SwitchboardNeed) { st.extraNext += TerminalCards.SwitchboardItemDraw; if (diag) Fx.Mark(ref s, Switchboard); }
            if ((f & (int)DeckItems.IdleWeight) != 0)      // 〈空回りの錘〉: どの端子にも挿さなかった出目 (条件に合わず外れた目も)
            {
                int idle = 0;
                for (int i = 0; i < nd; i++) if (AxTerm.SD(ref o, i) < 0) idle++;
                st.extraNext += idle < TerminalCards.IdleWeightDrawMax ? idle : TerminalCards.IdleWeightDrawMax;
                if (idle > 0 && diag) Fx.Mark(ref s, IdleWeight);
            }
        }

        /// <summary>[診断] 網羅の印: 〈型合わせの古鍵〉(条件のある端子が発動した)・戦闘の始めの 2 品 (手札が増えた)。 本体の配線の後 (Wire) と、 ターンの始め (Draw) から。</summary>
        public static void MarkFired(ArrayView<int> T, ref St s, Pk board, int m, ref TO o)
        {
            if ((s.dkf & (int)DeckItems.Mold) != 0)
                for (int q = 0; q < o.nF; q++)
                    if (AxTerm.CFL(T, ref s, AxTerm.PG(board, AxTerm.FS(ref o, q)), AxTerm.CF_Cond) != 0) { Fx.Mark(ref s, Mold); break; }
        }

        /// <summary>[診断] ターンの始めの手札が規定 (5 枚) を超えた時の〈組み置きの配線束〉(1 ターン目)・〈整理された工具箱〉の印。 hand = 常設を除く引いた手札の枚数 (影写しと戻る札の前)。</summary>
        public static void MarkDraw(ArrayView<int> T, ref St s, int hand, int extra)
        {
            if (!Diag(T) || hand <= TerminalCards.HandSize) return;
            if (s.dkHand > 0) Fx.Mark(ref s, Toolbox);
            if (s.ts.tturn == 1 && extra >= TerminalCards.SparePlugDraw && Fx.Owns(ref s, SparePlug)) Fx.Mark(ref s, SparePlug);
        }

        /// <summary>[Snap 101〜107] 山札の軸の欄 (端子の流れの戦闘だけ・本物は RefHarness.Capture が同じ並びで読む)。</summary>
        public static int SnapField(ref St s, int f)
        {
            if (s.termOn == 0) return 0;
            switch (f)
            {
                case 0: return Snap.PileOf(s.exiled); case 1: return Snap.PileOf(s.retNext); case 2: return s.ts.shuffles; case 3: return s.ts.bagN;
                case 4: return s.ts.engT; case 5: return s.ts.dbl; default: return s.ts.shufNow;
            }
        }
        public const int SnapCount = 7;
    }
}
