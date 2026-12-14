using MetaProgression;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 挑戦の難易度を選ぶ窓 (docs/GAME.md §23-25)。 整備盤 (<see cref="Game2DMetaPanel"/>) の「挑戦」タブから開く。
    /// <para>中身は <see cref="ChallengeBoardView"/> (<c>480×270</c>・<see cref="ScreenDef.bare"/>) が 100% 決定論ピクセル UI で描画する。
    /// 整備盤と同一サイズ (<c>480×270</c>) のため <see cref="Game2DModal.Replace"/> がリサイズ・再バネ演出なしで即座にパネル切替を行う。</para>
    /// </summary>
    public static class Game2DChallengePanel
    {
        private static Game2DModal _modal;
        private static ChallengeBoardView _view;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _modal = null; _view = null; }

        /// <summary>[確かめ用] 現在の挑戦難易度画面の中身。</summary>
        internal static ChallengeBoardView View => _view;

        /// <summary>整備盤から挑戦の頁へ切り替える (同じ 480×270 窓の中身を差し替える)。</summary>
        public static void Show(Game2DModal modal)
        {
            _modal = modal;
            if (_modal == null) return;
            _view = new ChallengeBoardView
            {
                onBack = Game2DMetaPanel.Show,
                onClose = Game2DMetaPanel.Close,
                onError = msg => _modal?.ShowError(msg),
            };
            _modal.Replace(Build());
        }

        private static ScreenDef Build()
            => new ScreenDef
            {
                id = "challenge_panel",
                jp = true,
                bare = true,
                w = ChallengeBoardView.W,
                h = ChallengeBoardView.H,
                title = "挑戦",
                canvas = _view,
                onAction = (a, s) => { },
            };
    }
}
