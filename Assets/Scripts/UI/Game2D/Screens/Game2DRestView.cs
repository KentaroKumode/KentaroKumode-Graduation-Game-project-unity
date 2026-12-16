using System.Collections.Generic;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 休憩画面 (Plan A・承認版・全画面 <see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>)。
    /// <list type="bullet">
    /// <item>ピクセルパーフェクト焚き火 (8 コマ・<c>x=even, y=ODD</c>) + 2 光源 2×2 Ordered-Bayer 呼吸光</item>
    /// <item>金貨なし上部 HUD (ルビー/琥珀 HP バイアル + ユーザー 10×14 携行缶 + 鋳鉄素材板 + Q3 <c>?</c>)</item>
    /// <item>鍛造水平詳細レール (重複ミニ HP バーなし・鍛える時は公式レアリティ表記の武器強化プレビュー)</item>
    /// <item>真円 29×29 メダリオン＆18×18 統一アイコン付き 5 枚の赤銅・鋳鉄道具札 (<c>BtnY=194, BtnH=65</c>)</item>
    /// <item>儀式 1 (休む/多めに休む): 一体型 254×28 ルビー/琥珀サイトゲージ HP 回復演出</item>
    /// <item>儀式 2 (鍛える): 鞄 (16,32) ポップアウト → 96×96 武器 3 打厳密 2×2 放射衝撃波 → 鞄収納</item>
    /// </list>
    /// </summary>
    public sealed class Game2DRestView : IModalCanvas
    {
        public sealed class Opt
        {
            public string name, shortName, icon, note, desc, verb, warn;
            public Color32 noteTone = Game2DKit.Dim;
            public bool off;
            /// <summary>回復の見込み (0 = 回復しない)。</summary>
            public int hpGain;
            /// <summary>上部 HUD プレビュー用の物資増減 (例: -1)。</summary>
            public int provDelta;
            /// <summary>上部 HUD プレビュー用の素材増減 (例: -2)。</summary>
            public int matDelta;
            /// <summary>赤銅回復グループか (未設定時は hpGain や icon から自動判定)。</summary>
            public bool isRecovery;

            internal bool EffectiveIsRecovery => isRecovery || hpGain > 0 || icon == "rest_heal" || icon == "rest_more";
        }

        /// <summary>「鍛える」の非破壊シミュレーション見込み (公式レアリティ表記のみ・開発用 T2/T3/T4 不使用)。</summary>
        public struct ForgePreview
        {
            public bool hasWeapon;
            public string beforeItemId;
            public string afterItemId;
            public string beforeName;
            public string afterName;
            public ItemRarity beforeRarity;
            public ItemRarity afterRarity;
            public int beforePlus;
            public int afterPlus;
            public bool hasIntermediatePlus;
            public string midName;
            public int steps;
            public int totalCost;
            public int nextStepCost;
            public int defDelta;
            public int armorPenDelta;
            public string unlockedPassive;
            public bool canUpgrade;
            public bool isMaxed;
            public string failReason;
        }

        public List<Opt> opts = new List<Opt>();
        public int sel, hp, maxHp, provision, coins, materials;
        public int provisionCap = 10;
        public ForgePreview forgePreview;

        /// <summary>決めた (選んでいるボタンの番号)。 回復・鍛えるは儀式完了後に呼ばれる。</summary>
        public System.Action<int> onPick;

        // QA・テスト用オーバーライド (通常プレイ時は既定値)
        public float? animTimeOverride;
        public bool? lastStandOverride;
        public bool InstantPickForTests;

        public Game2DRestFx.HealCeremonyState HealCeremony => _healCeremony;
        public Game2DRestFx.ForgeCeremonyState ForgeCeremony => _forgeCeremony;
        public bool CeremonyActive => _healCeremony.Active || _forgeCeremony.Active;

        // ── Plan A v2 確定ジオメトリ ──
        public const int RailX = 13, RailY = 148, RailW = 454, RailH = 36;
        public const int BtnY = 194, BtnW = 84, BtnH = 65;
        public static readonly int[] BtnX = { 13, 103, 203, 293, 383 };
        private const int GroupSepX = 195;

        /// <summary>手引きスポットライト用: 下部 5 行動道具札群の矩形 (13, 194, 454, 65)。</summary>
        public static RectInt ActionsFocusRect => new RectInt(BtnX[0], BtnY, BtnX[BtnX.Length - 1] + BtnW - BtnX[0], BtnH);

        private int _hover = -1;
        private bool _hoverGo, _hoverHelp, _goPressed;
        private RectInt _helpR, _goR, _matPlateR;
        private int _animTickSeen = -1;
        private readonly Game2DRestFx.HealCeremonyState _healCeremony = new Game2DRestFx.HealCeremonyState();
        private readonly Game2DRestFx.ForgeCeremonyState _forgeCeremony = new Game2DRestFx.ForgeCeremonyState();

        /// <summary>休憩フェーズ進入時の初回表示で、初期選択と前回休憩のホバー・儀式状態を初期化する。</summary>
        public void ResetForVisit(int initialSel)
        {
            sel = initialSel;
            _hover = -1;
            _hoverGo = false;
            _hoverHelp = false;
            _goPressed = false;
            _animTickSeen = -1;
            _healCeremony.Reset();
            _forgeCeremony.Reset();
        }

        // ── QA / EditMode テスト用決定論ヘルパ ──

        public void DebugStartHealCeremony(int fromHp, int toHp, int selIdx = 0, int provCost = 0, bool? lastStand = null)
        {
            _forgeCeremony.Reset();
            bool ls = lastStand ?? (lastStandOverride ?? false);
            _healCeremony.Start(fromHp, toHp, Mathf.Max(1, maxHp), selIdx, provision, provCost, ls);
        }

        public void DebugStartForgeCeremony(ForgePreview preview, int matsBefore, int selIdx = 2)
        {
            _healCeremony.Reset();
            forgePreview = preview;
            _forgeCeremony.Start(preview, matsBefore, selIdx);
        }

        public void DebugSetCeremonyTime(float elapsedSec)
        {
            float clamped = Mathf.Max(0f, elapsedSec);
            if (_healCeremony.Active) _healCeremony.Elapsed = clamped;
            if (_forgeCeremony.Active) _forgeCeremony.Elapsed = clamped;
        }

        // =====================================================================
        //  描画 (IModalCanvas.Draw / DrawOverlay)
        // =====================================================================

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            float animT = animTimeOverride ?? Time.unscaledTime;
            bool lastStand = lastStandOverride ?? GameLoop.LastStand.IsActive(GameLoop.GameManager.Instance?.Run);
            bool ceremony = CeremonyActive;

            // 1. ピクセルパーフェクト焚き火 (8 コマ・x=even, y=ODD) & 2 光源 2×2 Bayer 呼吸光
            Game2DRestFx.DrawPixelPerfectRestBg(p, animT, yLimit: 164, drawEmbers: true);

            // 儀式中は上部 HUD のみリアルタイム増減し、下段レール＆道具札は消費前値で固定する
            int hudHp = _healCeremony.Active ? _healCeremony.DisplayHp : hp;
            int hudProv = _healCeremony.Active ? _healCeremony.DisplayProvision : provision;
            int hudMats = _forgeCeremony.Active ? _forgeCeremony.DisplayMaterials : materials;

            Opt curOpt = opts.Count > 0 ? opts[Mathf.Clamp(sel, 0, opts.Count - 1)] : null;
            int? hpPrev = (!ceremony && curOpt != null && curOpt.hpGain > 0 && !curOpt.off)
                ? (int?)Mathf.Min(maxHp, hp + curOpt.hpGain) : null;
            int provDelta = (!ceremony && curOpt != null) ? curOpt.provDelta : 0;
            int matDelta = (!ceremony && curOpt != null) ? curOpt.matDelta : 0;

            // 2. 上部 HUD (金貨なし: ルビー/琥珀 HP バイアル + ユーザー 10×14 携行缶 + 鋳鉄素材板 + Q3 `?`)
            Game2DRestFx.DrawPlanATopHud(
                p, hudHp, Mathf.Max(1, maxHp), hpPrev, lastStand,
                hudProv, Mathf.Max(1, provisionCap), hudMats,
                provDelta, matDelta, animT, !ceremony && _hoverHelp,
                out _helpR, out _matPlateR);

            if (opts.Count == 0) return true;
            sel = Mathf.Clamp(sel, 0, opts.Count - 1);
            var o = opts[sel];

            // 3. 中段: 鍛造水平詳細レール (x=13, y=148, w=454, h=36・重複ミニ HP バーなし!)
            int selCx = sel < BtnX.Length ? (BtnX[sel] + BtnW / 2) : (BtnX[0] + BtnW / 2);
            Game2DRestFx.DrawPlanADetailRailChrome(
                p, RailX, RailY, RailW, RailH, selCx,
                o.verb ?? "決める", o.off, !ceremony && _hoverGo, !ceremony && _goPressed, out _goR);

            DrawDetailRailContent(p, o, lastStand);

            // 4. 下段: 回復赤銅ペアと鍛錬鋳鉄トリオの鍛造菱形区切り + 5 枚の切欠き道具札
            if (opts.Count >= 3) Game2DRestFx.DrawPlanAGroupDivider(p, GroupSepX, BtnY);

            for (int i = 0; i < opts.Count && i < BtnX.Length; i++)
            {
                var b = opts[i];
                bool isSel = i == sel;
                bool isHov = !ceremony && i == _hover && !isSel;
                string plateTitle = !string.IsNullOrEmpty(b.shortName) ? b.shortName : b.name;
                Game2DRestFx.DrawPlanAToolPlate(
                    p, BtnX[i], BtnY, BtnW, BtnH,
                    plateTitle, b.note ?? "", b.noteTone,
                    b.icon, i, b.EffectiveIsRecovery, isSel, isHov, b.off);
            }

            // 焚き火・ランタン呼吸光を常時ライブ駆動
            return true;
        }

        private void DrawDetailRailContent(KitPix p, Opt o, bool lastStand)
        {
            int contentLeft = RailX + 9;   // 22
            int contentRight = _goR.x - 6; // 352

            // A) 回復行動 (休む / 多めに休む): 重複ミニ HP バーゼロ・数値矢印と嵐警告のみ
            if (o.hpGain > 0)
            {
                int baseHp = _healCeremony.Active ? _healCeremony.FromHp : hp;
                int afterHp = _healCeremony.Active ? _healCeremony.ToHp : Mathf.Min(maxHp, hp + o.hpGain);
                int gain = Mathf.Max(0, afterHp - baseHp);

                Game2DJpFont.Draw(p, o.name ?? "", contentLeft, RailY + 5, o.off ? Game2DRestFx.RedWarn : Game2DRestFx.Bone);
                int previewX = 202;
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(o.desc ?? "", previewX - contentLeft - 8), contentLeft, RailY + 20, o.off ? Game2DRestFx.RedWarn : Game2DRestFx.DimC);

                bool hasWarn = !string.IsNullOrEmpty(o.warn);
                int rowY = hasWarn ? (RailY + 5) : (RailY + 12);
                var heart = Game2DKit.HeartIcon(lastStand);
                int nx = previewX;
                if (heart != null)
                {
                    p.Sprite(heart, nx, rowY + 1, heart.w, heart.h);
                    nx += heart.w + 3;
                }
                nx += Game2DJpFont.Draw(p, baseHp.ToString(), nx, rowY, lastStand ? Game2DRestFx.Gold2 : Game2DRestFx.Bone) + 3;
                Game2DRestFx.DrawSmallArrowRight(p, nx, rowY + 5, Game2DRestFx.DimC);
                nx += 8;
                nx += Game2DJpFont.Draw(p, afterHp.ToString(), nx, rowY, Game2DRestFx.GreenHi);
                Game2DJpFont.Draw(p, "/" + maxHp, nx, rowY, Game2DRestFx.DimC);

                string gs = "+" + gain;
                Game2DJpFont.Draw(p, gs, contentRight - Game2DJpFont.Width(gs), rowY, Game2DRestFx.GreenHi);

                if (hasWarn)
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(o.warn, contentRight - previewX), previewX, RailY + 20, Game2DRestFx.RedWarn);
                return;
            }

            // B) 鍛える (装備中武器の公式レアリティ進化・強化プレビュー — T2/T3/T4 一切不使用!)
            bool isForgeOpt = o.icon == "rest_forge" || sel == 2;
            if (isForgeOpt && forgePreview.hasWeapon)
            {
                DrawForgeRailPreview(p, contentLeft, contentRight);
                return;
            }

            // C) その他 (山札から抜く / カードを強化する / テスト用フォールバック)
            int maxW = Mathf.Max(40, contentRight - contentLeft);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(o.name ?? "", maxW), contentLeft, RailY + 5, o.off ? Game2DRestFx.RedWarn : Game2DRestFx.Bone);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(o.desc ?? "", maxW), contentLeft, RailY + 20, o.off ? Game2DRestFx.RedWarn : Game2DRestFx.DimC);
        }

        private void DrawForgeRailPreview(KitPix p, int leftX, int rightX)
        {
            var fp = forgePreview;
            bool twoStep = fp.canUpgrade && fp.steps >= 2;
            bool rarityUp = fp.beforeRarity != fp.afterRarity;

            // 左欄: 見出し + コスト (x = 22..136)
            string title = twoStep ? "鍛える（2段連続）" : "鍛える";
            Color32 titleCol = !fp.canUpgrade ? Game2DRestFx.RedWarn : (twoStep ? Game2DRestFx.NameGold : Game2DRestFx.Bone);
            Game2DJpFont.Draw(p, title, leftX, RailY + 5, titleCol);

            string costLine = fp.isMaxed ? "最大強化済み"
                            : fp.canUpgrade ? ("素材 " + fp.totalCost + " を消費")
                            : ("素材 " + fp.nextStepCost + " が必要");
            Game2DJpFont.Draw(p, costLine, leftX, RailY + 20, fp.canUpgrade ? Game2DRestFx.DimC : Game2DRestFx.RedWarn);

            // 中央プレビュー欄: 16×16 武器アイコン + 公式レアリティ宝石＆武器名遷移 + 増分 (x = 142..352)
            int iconX = 142;
            var wpnSpr = Game2DKit.ItemIcon(fp.canUpgrade ? fp.afterItemId : fp.beforeItemId) ?? Game2DKit.ItemIcon(fp.beforeItemId);
            int textX = iconX;
            if (wpnSpr != null)
            {
                p.Rect(iconX - 1, RailY + 9, 18, 18, Game2DRestFx.Edge);
                p.Rect(iconX, RailY + 10, 16, 16, new Color32(20, 18, 22, 255));
                p.Sprite(wpnSpr, iconX, RailY + 10, 16, 16);
                textX = iconX + 20;
            }

            Color32 colPrev = Game2DRestFx.OfficialRarityColor(fp.beforeRarity);
            Color32 colNext = Game2DRestFx.OfficialRarityColor(fp.afterRarity);
            int availW = Mathf.Max(40, rightX - textX);

            if (fp.isMaxed)
            {
                Game2DRestFx.DrawRarityGem5x5(p, textX, RailY + 8, fp.beforeRarity);
                int nx = textX + 8;
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(fp.beforeName ?? "", availW - 8), nx, RailY + 5, colPrev);
                string maxSub = Game2DRestFx.OfficialRarityLabel(fp.beforeRarity, fp.beforePlus, false) + "  最大まで強化済み";
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(maxSub, availW), textX, RailY + 20, Game2DRestFx.DimC);
                return;
            }

            // 1 行目: [◆] 鍛鉄の剣 → [◆] 銀の長剣
            int x1 = textX;
            int maxNamePairW = availW - (8 + 3 + 8 + 8);
            int halfMaxW = Mathf.Max(24, maxNamePairW / 2);
            string prevNm = Game2DJpFont.Clip(fp.beforeName ?? "", halfMaxW);
            string nextNm = Game2DJpFont.Clip(fp.afterName ?? "", Mathf.Max(24, maxNamePairW - Game2DJpFont.Width(prevNm)));

            Game2DRestFx.DrawRarityGem5x5(p, x1, RailY + 8, fp.beforeRarity);
            x1 += 8;
            x1 += Game2DJpFont.Draw(p, prevNm, x1, RailY + 5, colPrev) + 3;
            Game2DRestFx.DrawSmallArrowRight(p, x1, RailY + 10, Game2DRestFx.Bone);
            x1 += 8;
            Game2DRestFx.DrawRarityGem5x5(p, x1, RailY + 8, fp.afterRarity);
            x1 += 8;
            Game2DJpFont.Draw(p, nextNm, x1, RailY + 5, colNext);

            // 2 行目: 公式レアリティ遷移 + ステータス増分 / 解禁パッシブ (T2/T3/T4 ゼロ!)
            string prevRar = Game2DRestFx.OfficialRarityLabel(fp.beforeRarity, fp.beforePlus, false);
            string nextRar = Game2DRestFx.OfficialRarityLabel(fp.afterRarity, fp.afterPlus, rarityUp);
            string statPart = Game2DRestFx.FormatForgeCompactStats(fp.defDelta, fp.armorPenDelta, fp.unlockedPassive);
            string line2 = prevRar + " → " + nextRar;
            if (!string.IsNullOrEmpty(statPart)) line2 += "  " + statPart;
            if (!fp.canUpgrade) line2 += " (不足)";
            Color32 line2Col = !fp.canUpgrade ? Game2DRestFx.DimC : (rarityUp ? colNext : Game2DRestFx.GreenHi);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(line2, availW), textX, RailY + 20, line2Col);
        }

        public void DrawOverlay(KitPix p)
        {
            float animT = animTimeOverride ?? Time.unscaledTime;
            if (_healCeremony.Active)
                Game2DRestFx.DrawHealCeremonyOverlay(p, _healCeremony, animT);
            else if (_forgeCeremony.Active)
                Game2DRestFx.DrawForgeCeremonyOverlay(p, _forgeCeremony, _matPlateR, animT);
        }

        // =====================================================================
        //  入力 (IModalCanvas.Pointer / Keys)
        // =====================================================================

        private static bool Hit(Vector2 pt, RectInt r)
            => r.width > 0 && r.height > 0 && pt.x >= r.x && pt.x < r.xMax && pt.y >= r.y && pt.y < r.yMax;

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            if (CeremonyActive)
            {
                if (inside && click && CanSkipCurrentCeremony())
                {
                    SkipAndCompleteCeremony();
                    return true;
                }
                return false;
            }

            int hv = -1;
            bool go = false, hlp = false;
            if (inside)
            {
                hlp = Hit(local, _helpR);
                for (int i = 0; i < opts.Count && i < BtnX.Length; i++)
                {
                    int lift = i == sel ? -4 : 0;
                    if (local.x >= BtnX[i] && local.x < BtnX[i] + BtnW && local.y >= BtnY + lift && local.y < BtnY + BtnH)
                    { hv = i; break; }
                }
                go = Hit(local, _goR);
            }

            bool dirty = hv != _hover || go != _hoverGo || hlp != _hoverHelp;
            if (dirty && (hv >= 0 || go || hlp)) Game2DSfx.Play("ui_hover", 0.7f);
            _hover = hv;
            _hoverGo = go;
            _hoverHelp = hlp;
            if (!go) _goPressed = false;

            if (click && hlp) { Game2DTutorial.OpenTopic(TutorialTopics.Equip, withFocus: true); return true; }
            if (click && hv >= 0) { if (hv != sel) { sel = hv; Game2DSfx.Play("ui_click"); } return true; }
            if (click && go) { _goPressed = true; Pick(); return true; }
            return dirty;
        }

        public bool Keys()
        {
            bool dirty = false;

            // 1. 儀式進行 & スキップ
            if (CeremonyActive)
            {
                bool skipKey = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)
                            || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Escape);
                if (Input.GetKeyDown(KeyCode.Space)) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (skipKey && CanSkipCurrentCeremony())
                {
                    SkipAndCompleteCeremony();
                    return true;
                }

                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);
                if (_healCeremony.Active)
                {
                    if (_healCeremony.Step(dt, playSfx: true))
                        CompleteHealCeremony();
                    return true;
                }
                if (_forgeCeremony.Active)
                {
                    if (_forgeCeremony.Step(dt, playSfx: true))
                        CompleteForgeCeremony();
                    return true;
                }
            }

            // 2. 25fps 焚き火＆ランタン呼吸光ティック
            int animTick = Mathf.FloorToInt(Time.unscaledTime * 25f);
            if (animTick != _animTickSeen) { _animTickSeen = animTick; dirty = true; }

            if (opts.Count == 0) return dirty;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            {
                sel = (sel + opts.Count - 1) % opts.Count;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                sel = (sel + 1) % opts.Count;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.Space)) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                Pick();
                return true;
            }
            return dirty;
        }

        private bool CanSkipCurrentCeremony()
            => (_healCeremony.Active && _healCeremony.CanSkip) || (_forgeCeremony.Active && _forgeCeremony.CanSkip);

        private void SkipAndCompleteCeremony()
        {
            if (_healCeremony.Active)
            {
                _healCeremony.Active = false;
                CompleteHealCeremony();
            }
            else if (_forgeCeremony.Active)
            {
                _forgeCeremony.Active = false;
                CompleteForgeCeremony();
            }
        }

        private void CompleteHealCeremony()
        {
            int picked = _healCeremony.SelIdx;
            hp = _healCeremony.ToHp;
            provision = Mathf.Max(0, _healCeremony.ProvBefore - _healCeremony.ProvCost);
            if (picked >= 0 && picked < opts.Count) opts[picked].hpGain = 0;
            _goPressed = false;
            onPick?.Invoke(picked);
        }

        private void CompleteForgeCeremony()
        {
            int picked = _forgeCeremony.SelIdx;
            materials = Mathf.Max(0, _forgeCeremony.MatsBefore - _forgeCeremony.Preview.totalCost);
            _goPressed = false;
            onPick?.Invoke(picked);
        }

        public void Pick()
        {
            if (opts.Count == 0 || sel < 0 || sel >= opts.Count) return;
            var o = opts[sel];
            if (o.off) { _goPressed = false; Game2DSfx.Error(); return; }

            if (InstantPickForTests)
            {
                _goPressed = false;
                Game2DSfx.Play("ui_confirm");
                onPick?.Invoke(sel);
                return;
            }

            // 儀式 1: 休む / 多めに休む
            int after = Mathf.Min(maxHp, hp + o.hpGain);
            if (o.hpGain > 0 && after > hp)
            {
                bool lastStand = lastStandOverride ?? GameLoop.LastStand.IsActive(GameLoop.GameManager.Instance?.Run);
                int provCost = Mathf.Max(0, -o.provDelta);
                Game2DSfx.Play("ui_confirm");
                _healCeremony.Start(hp, after, Mathf.Max(1, maxHp), sel, provision, provCost, lastStand);
                return;
            }

            // 儀式 2: 鍛える (鞄ポップアウト → 96×96 3打厳密2×2放射衝撃波 → 鞄帰還)
            bool isForge = o.icon == "rest_forge" || sel == 2;
            if (isForge && forgePreview.hasWeapon && forgePreview.canUpgrade)
            {
                Game2DSfx.Play("ui_open", 0.9f, 1.15f);
                _forgeCeremony.Start(forgePreview, materials, sel);
                return;
            }

            _goPressed = false;
            Game2DSfx.Play("ui_confirm");
            onPick?.Invoke(sel);
        }
    }
}
