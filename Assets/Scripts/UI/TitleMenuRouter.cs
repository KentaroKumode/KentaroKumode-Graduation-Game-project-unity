using UnityEngine;
using GameLoop;

namespace UI
{
    /// <summary>
    /// タイトルメニューのボタン→ゲーム遷移を結ぶ薄い配線層。
    /// 本ルーターは PlayButton (Run 開始)・「SKILL TREE」(整備パネルの窓を開く)・
    /// 「GALLERY」(ギャラリーの画面を開く) と「GameOver/RunClear からタイトル復帰」をハンドルする。
    ///
    /// 2026-11-13 (#132): 「SKILL TREE」は旧 SkillTreeView (廃止した 58 段のトラックの画面) を経由していたが、
    /// その画面を削除したので、 ここから <see cref="Game2D.Game2DMetaPanel"/> を直接開く。
    /// 2026-12-11: 「GALLERY」も旧 CodexView を経由せず、 ここから <see cref="Game2D.Game2DGalleryScreen"/> を直接開く。
    ///
    /// 2026-07-07: classSelect が配線されている場合、 PLAY → 職業選択 (Papers, Please 風) →
    /// 受理スタンプ → StartNewRun の順に挟む。 未配線なら従来通り即ラン開始。
    /// </summary>
    [DisallowMultipleComponent]
    public class TitleMenuRouter : MonoBehaviour
    {
        [Header("ボタン配線")]
        [Tooltip("Run を開始するボタン")]
        public SpriteButton playButton;
        [Tooltip("整備パネルの窓を開くボタン (タイトルの「SKILL TREE」)。 未配線なら TitleMenuBootstrap が名前 SkillTreeButton で探して入れる。")]
        public SpriteButton metaPanelButton;
        [Tooltip("ギャラリーの画面を開くボタン (タイトルの「GALLERY」)。 未配線なら TitleMenuBootstrap が名前 GalleryButton で探して入れる。")]
        public SpriteButton galleryButton;

        [Header("職業選択 (任意)")]
        [Tooltip("配線すると PLAY → 職業選択 → ラン開始 になる。 null なら即ラン開始。")]
        public ClassSelect.ClassSelectView classSelect;

        [Header("挙動")]
        [Tooltip("PlayButton を押した時、 ゲーム中なら無視する。 二重ラン防止。")]
        public bool ignoreIfNotTitle = true;

        private bool _classSelectOpen;

        private void OnEnable() => Rewire();

        /// <summary>参照を代入し直した後に呼ぶと購読を張り直す (AddComponent → フィールド代入の順でも配線が生きる)。
        /// 解除→購読の順で行うため二重購読しない。 冪等。</summary>
        public void Rewire()
        {
            UnsubscribeAll();
            if (playButton != null) playButton.Clicked += OnPlayClicked;
            if (metaPanelButton != null) metaPanelButton.Clicked += OnMetaPanelClicked;
            if (galleryButton != null) galleryButton.Clicked += OnGalleryClicked;
            if (classSelect != null)
            {
                classSelect.Decided += OnClassDecided;
                classSelect.Cancelled += OnClassCancelled;
            }
        }

        private void OnDisable()
        {
            UnsubscribeAll();
            _classSelectOpen = false;
        }

        private void UnsubscribeAll()
        {
            if (playButton != null) playButton.Clicked -= OnPlayClicked;
            if (metaPanelButton != null) metaPanelButton.Clicked -= OnMetaPanelClicked;
            if (galleryButton != null) galleryButton.Clicked -= OnGalleryClicked;
            if (classSelect != null)
            {
                classSelect.Decided -= OnClassDecided;
                classSelect.Cancelled -= OnClassCancelled;
            }
        }

        /// <summary>「SKILL TREE」: 整備盤の窓を開く。 挑戦も同じ窓の頁。 ラン中・職業選択中は開かない。</summary>
        private void OnMetaPanelClicked()
        {
            var gm = GameManager.Instance;
            if (_classSelectOpen || Game2D.Game2DTicketSelectScreen.Blocking || Game2D.Game2DResumeScreen.Blocking || ClassSelect.ClassSelectView.BlocksSettings) return;
            if (ignoreIfNotTitle && gm != null && gm.CurrentPhase != GameManager.GamePhase.Title) return;
            if (!Game2D.Game2DMetaPanel.Open())
                Debug.LogWarning("[TitleMenuRouter] 整備パネルの窓を開けない (Game2DModal か MetaProgressManager が無い)");
        }

        /// <summary>「GALLERY」: ギャラリーの画面を開く。 ラン中・職業選択中・ほかの窓が出ている時は開かない。</summary>
        private void OnGalleryClicked()
        {
            var gm = GameManager.Instance;
            if (_classSelectOpen || Game2D.Game2DTicketSelectScreen.Blocking || Game2D.Game2DResumeScreen.Blocking || ClassSelect.ClassSelectView.BlocksSettings) return;
            if (ignoreIfNotTitle && gm != null && gm.CurrentPhase != GameManager.GamePhase.Title) return;
            if (Game2D.Game2DGalleryScreen.Showing || Game2D.Game2DModal.Active) return;
            if (!Game2D.Game2DGalleryScreen.Open())
                Debug.LogWarning("[TitleMenuRouter] ギャラリーの画面を開けない (Game2DGalleryScreen が無い・起動演出中など)");
        }

        private void OnPlayClicked()
        {
            var gm = GameManager.Instance;
            Debug.Log($"[TitleMenuRouter] PlayButton clicked. gm={(gm!=null)} phase={(gm!=null?gm.CurrentPhase.ToString():"<no gm>")}");
            if (gm == null) return;
            if (_classSelectOpen || Game2D.Game2DTicketSelectScreen.Blocking || Game2D.Game2DResumeScreen.Blocking || ClassSelect.ClassSelectView.BlocksSettings) return;
            if (ignoreIfNotTitle && gm.CurrentPhase != GameManager.GamePhase.Title)
            {
                Debug.LogWarning($"[TitleMenuRouter] ignored (phase={gm.CurrentPhase})");
                return;
            }

            // 中断したランがあれば、 先に「続きから / 新しく始める」を聞く (issue #84)。 新しく始めるなら、 記録を消してから下へ進む
            if (!_classSelectOpen && Game2D.Game2DResumePanel.TryOffer(BeginNewRunFlow)) return;
            BeginNewRunFlow();
        }

        /// <summary>新しいランを始める流れ (初期装備チケット選択 → ラン開始)。 チュートリアルを終えていなければ、 挟まずチュートリアルのラン (RunSpec) を始める (2026-11-24・docs/GAME.md §23-35)。</summary>
        private void BeginNewRunFlow()
        {
            var gm = GameManager.Instance;
            if (gm == null || gm.CurrentPhase != GameManager.GamePhase.Title) return;

            var tutorial = _classSelectOpen ? null : RunSpec.FirstRunTutorial();
            if (tutorial != null)
            {
                Game2D.Game2DSfx.Play("ui_confirm");
                Debug.Log("[TitleMenuRouter] 初回: チュートリアルのラン指定で開始");
                gm.StartNewRun(tutorial);
                return;
            }

            // 2026-12-12: 新・初期装備選択チケット (480×270 LCD ネイティブ＋半券切離→ダイス転がり→第 1 層ロード直結) を優先表示
            if (!_classSelectOpen && Game2D.Game2DTicketSelectScreen.Open(OnTicketDecided, OnClassCancelled))
            {
                _classSelectOpen = true;
                Game2D.Game2DSfx.Play("ui_confirm");
                Debug.Log("[TitleMenuRouter] 初期装備選択チケット画面を表示");
                return;
            }

            // フォールバック: 旧職業選択が配線されていれば提示
            if (classSelect != null)
            {
                if (_classSelectOpen) return; // 表示中の再クリックは無視
                _classSelectOpen = true;
                Game2D.Game2DSfx.Play("ui_confirm");
                Debug.Log($"[TitleMenuRouter] 職業選択を表示 (view={classSelect.name}, rigCam={(classSelect.rigCamera != null ? classSelect.rigCamera.name : "<null>")})");
                classSelect.Show();
                return;
            }

            Game2D.Game2DSfx.Play("ui_confirm");
            Debug.LogWarning("[TitleMenuRouter] 初期装備選択未配線 → スキップして直接ラン開始");
            gm.StartNewRun();
        }

        /// <summary>新チケット画面の降下演出完了 → 第 1 層ロードへ無中断引き継ぎしてラン開始。</summary>
        private void OnTicketDecided(ClassType cls)
        {
            if (!_classSelectOpen) return;
            _classSelectOpen = false;

            var gm = GameManager.Instance;
            if (gm == null) return;
            Debug.Log($"[TitleMenuRouter] 初期装備 {cls} で ラン開始 (チケット降下→第1層ロード直結)");
            gm.StartNewRun();
        }

        /// <summary>職業選択で Esc を押してタイトルへ戻った時: タイトル入力の受付状態を再開する。</summary>
        private void OnClassCancelled()
        {
            _classSelectOpen = false;
        }

        /// <summary>職業選択の受理スタンプ確定 → UI をその場で消してラン開始 (SelectedClass は View 側で設定済み)。
        /// 引っ込める動きは付けない ── 直後のロード画面が、 消える直前のこの画面を写し取って網目で引き継ぐ。</summary>
        private void OnClassDecided(ClassType cls)
        {
            if (!_classSelectOpen) return;
            _classSelectOpen = false;
            classSelect.HideImmediate();

            var gm = GameManager.Instance;
            if (gm == null) return;
            Debug.Log($"[TitleMenuRouter] 職業 {cls} で ラン開始");
            gm.StartNewRun();
        }
    }
}
