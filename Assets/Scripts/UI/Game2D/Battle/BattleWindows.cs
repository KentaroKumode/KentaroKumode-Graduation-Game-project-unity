using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘の画面から開く窓 (道具・〈有効活用〉の捨て札・持ち物の画面) と、 端子の説明の「対象」の行。
    /// 2026-11-16 に旧い戦闘の HUD (Game2DBattleHud・液晶の外のパネル群) を消した時に、 新しい画面 (<see cref="Game2DBattleLcd"/>) が使う分だけを切り出した。
    /// 中身は旧 HUD のまま (窓は共通の板のモーダル <see cref="Game2DModal"/>・使うのは本体の関数 = BOT と同じ)。
    /// </summary>
    public sealed class BattleWindows
    {
        private readonly Game2DBattleSim sim;
        /// <summary>窓を閉じた・使った時に、 画面に描き直しを頼む (無ければ null)。</summary>
        private readonly System.Action _redraw;
        public BattleWindows(Game2DBattleSim sim, System.Action redraw) { this.sim = sim; _redraw = redraw; }

        /// <summary>持ち物の画面を開く。 消耗品はここの [使う] から使う (<see cref="UseFromBag"/>)。 戦闘の進行・乱数・判断待ちには触らない。</summary>
        public void OpenInventory()
        {
            if (GameHooks.BotDriving || Game2DModal.Active || Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return;
            if (Game2DNavExtras.OpenInventoryInBattle(GameManager.Instance)) Game2DSfx.Play("ui_click");
        }

        /// <summary>対象を取る端子の「対象: 〈◯◯〉」の行 (対象を取る端子でなければ null)。 解決の後は結果の対象を出す。</summary>
        public string TargetLine(int f)
        {
            string id = sim.board[f];
            // 〈有効活用〉(手札の持ち越しの規則): 捨て札から戻す 1 枚
            if (CombatSystem.TerminalCards.PicksDiscard(id))
            {
                if (sim.ShowingResult) return null;
                var disc = sim.Discard;
                if (disc == null || disc.Count == 0) return "捨て札が空 (戻すカードが無い)";
                if (!sim.IsRecaller(f)) return "出目に挿すと、 捨て札から戻す 1 枚を選べる";
                int r = sim.RecallOf(f);
                return r >= 0 ? "戻す: 〈" + CombatSystem.TerminalCards.DisplayNameOf(disc[r]) + "〉 (押して選び直す)" : null;
            }
            if (!CombatSystem.TerminalCards.PicksTarget(id)) return null;
            int t = -1;
            if (sim.ShowingResult)
            {
                var o = sim.lastOutcome;
                if (o == null || !o.fired.Contains(f)) return null;
                string bid = CombatSystem.TerminalCards.BaseOf(id);
                t = bid == CombatSystem.TerminalIds.Copier ? o.copyTarget : bid == CombatSystem.TerminalIds.BurnOut ? o.burnTarget : o.retainTarget;
            }
            else
            {
                if (!sim.IsPicker(f))
                    return CombatSystem.TerminalCards.BaseOf(id) == CombatSystem.TerminalIds.BurnOut      // 〈火葬〉(2026-11-14): 外す端子が無ければ挿しても不発
                        ? "出目に挿すと、 挿していない手札のカードを外す対象に選べる (外すカードが無いと発動しない)"
                        : "出目に挿すと、 挿していない手札のカードを対象に選べる";
                t = sim.TargetOf(f);
            }
            return t >= 0 && t < sim.board.Count ? "対象: 〈" + CombatSystem.TerminalCards.DisplayNameOf(sim.board[t]) + "〉" : "対象: なし (空けたカードが無い)";
        }

        private Game2DModal _modal;
        // ── 消耗品 (issue #11・gui-needed.md #31) ──
        //   持ち物の画面 (鞄) の [使う] から使う。 使えるのはターンの判断 (振り直し・配線) で止まっている間だけ (Game2DBattleSim.CanUseItems)。
        //   使うのは本体の Consumables.Use (BOT と同じ関数)。 使えない品 (HP が満ちている・戦闘の外でだけ使える・死翔で封じられた 等) は
        //   Consumables.BlockReason の理由を出す。 囮罠は航行の道具なので戦闘では使えない。
        //   〈シュヴァリエのレイピア〉(秘宝・消費しない) も同じ [使う] で切り替える (Consumables.TryUseRapier・BOT と同じ関数)。

        /// <summary>持ち物の画面の品 id を、 今この戦闘で使えない理由 (使えるなら null)。</summary>
        public string BagBlock(RunState run, string id)
        {
            if (run == null) return "使えない";
            if (!sim.CanUseItems) return "ターンの判断の間だけ使える";
            if (id == ItemIds.ChevalierRapier) return Consumables.CanUseRapier(run) ? null : "今は切り替えられない";
            if (ItemIds.ConsFamilyOf(id) == ItemIds.ConsLureFamily) return "航行中に使う";
            return Consumables.BlockReason(run, id);
        }

        /// <summary>持ち物の画面の [使う] (戦闘中)。 使えなければ理由を返す。 使えたら null で、 toast に足元の字。
        /// 〈複製の水銀〉は写す札を選ぶ窓へ替える (replaced = true・持ち物の画面は閉じる)。</summary>
        public string UseFromBag(string id, out string toast, out bool replaced)
        {
            toast = null; replaced = false;
            var run = GameManager.Instance?.Run;
            string why = BagBlock(run, id); if (why != null) return why;
            bool rapier = id == ItemIds.ChevalierRapier;
            if (!rapier && id == ItemIds.TacticMercury)
            {
                if (_modal == null) _modal = Object.FindObjectOfType<Game2DModal>();
                if (_modal == null) return "今は使えない";
                _modal.Replace(MercuryDef()); replaced = true; return null;
            }
            if (!(rapier ? sim.UseRapier() : sim.UseItem(id))) return "今は使えない";
            toast = rapier ? (Consumables.RapierContreOn() ? "構えた" : "構えを解いた") : "使った";
            _redraw?.Invoke();
            return null;
        }

        // ── 〈有効活用〉の窓 (捨て札から 1 枚・仮の見た目 = 道具の窓と同じ部品) ──
        //   開く: 〈有効活用〉を出目に挿した時 / 挿してある〈有効活用〉を押した (動かさずに放した) 時。 捨て札が空なら開かない。
        //   最初から「今戻る 1 枚」(選んでいなければ最後に捨てた 1 枚) を選んでおき、 その行に「戻す」の印を付ける。
        //   [これを戻す] = 選んだ行に決める / [閉じる] = 今の 1 枚のまま。 決めた値は sim.target[〈有効活用〉の場の位置] = 捨て札の添字。

        public void OpenRecall(int s)
        {
            if (!sim.CanOperate || !sim.IsRecaller(s)) return;
            if (_modal == null) _modal = Object.FindObjectOfType<Game2DModal>();
            if (_modal == null) return;
            _modal.Open(RecallDef(s));
        }

        private ScreenDef RecallDef(int s)
        {
            var disc = sim.Discard ?? new List<string>();
            int cur = sim.RecallOf(s);
            var d = new ScreenDef { id = "battle_recall", jp = true, title = "〈" + CombatSystem.TerminalCards.DisplayNameOf(sim.board[s]) + "〉: 戻す 1 枚", w = 460, cols = disc.Count > 10 ? 7 : 5, tiles = true, plate = true,      // shortcut: 升目は 14 枚まで (7 列 × 2 段)、 捨て札がそれを超える戦闘が出たら頁送りを足す
                sub = "捨て札 " + disc.Count + " 枚から選ぶ (次のターンの手札に入る)", sel0 = Mathf.Max(0, cur) };
            for (int i = 0; i < disc.Count; i++)
            {
                var td = CombatSystem.TerminalCards.Get(disc[i]);
                d.Items.Add(new ModalItem { name = CombatSystem.TerminalCards.DisplayNameOf(disc[i]), value = i == cur ? "戻す" : CombatSystem.TerminalCards.DisplayNameOf(disc[i]), desc = td?.description, tone = td != null ? Game2DTerminalLook.KindColor(td.kind) : (Color32?)null, art18 = Game2DPhaseScreens.TerminalArt(disc[i], Game2DKit.Dim, false) });
            }
            d.buttons.Add(new ModalBtn { label = "これを戻す", action = "pick", primary = true });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close", tip = "選ばずに閉じると、 最後に捨てた 1 枚が戻る" });
            d.onAction = (a, sel) =>
            {
                if (a == "close") { _modal.Close(); return; }
                if (a != "pick") return;
                if (!sim.SetRecall(s, sel)) { _modal.ShowError("今は選べない"); return; }
                _redraw?.Invoke();
                _modal.Close();
            };
            return d;
        }

        /// <summary>〈複製の水銀〉(2026-11-20): 写す手札の端子を選ぶ窓 (場の手札の端子・左から)。 選んで「写す」で使う。</summary>
        private ScreenDef MercuryDef()
        {
            var dk = CombatSystem.CombatManager.Instance?.TerminalDeck;
            var d = new ScreenDef { id = "battle_mercury", jp = true, title = "〈" + ItemIds.TacticMercury + "〉: 写すカード", w = 460, cols = 5, tiles = true, plate = true,
                sub = "手札のカードを 1 枚選ぶ (写しを " + Consumables.MercuryCopies + " 枚、 この戦闘の間だけ手札に加える)" };
            var slots = new List<int>();
            if (dk != null)
                for (int s = dk.permanent.Count; s < dk.board.Count; s++)
                {
                    slots.Add(s);
                    var td = CombatSystem.TerminalCards.Get(dk.board[s]);
                    d.Items.Add(new ModalItem { name = CombatSystem.TerminalCards.DisplayNameOf(dk.board[s]), value = CombatSystem.TerminalCards.DisplayNameOf(dk.board[s]), desc = td?.description, tone = td != null ? Game2DTerminalLook.KindColor(td.kind) : (Color32?)null, art18 = Game2DPhaseScreens.TerminalArt(dk.board[s], Game2DKit.Dim, false) });
                }
            if (slots.Count > 5) d.cols = 7;
            d.buttons.Add(new ModalBtn { label = "写す", action = "pick", primary = true });
            d.buttons.Add(new ModalBtn { label = "やめる", action = "back" });
            d.onAction = (a, sel) =>
            {
                if (a == "back") { _modal.Close(); return; }
                if (a != "pick" || sel < 0 || sel >= slots.Count) return;
                if (!sim.CanUseItems || !sim.UseItem(ItemIds.TacticMercury, slots[sel])) { _modal.ShowError("今は使えない"); return; }
                Game2DSfx.Play("ui_confirm"); _modal.ShowToast("使った");
                _redraw?.Invoke();
                _modal.Close();
            };
            return d;
        }
    }
}
