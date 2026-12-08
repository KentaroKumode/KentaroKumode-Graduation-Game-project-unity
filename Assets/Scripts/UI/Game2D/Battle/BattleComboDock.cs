using System;
using System.Collections.Generic;
using System.Globalization;
using CombatSystem;
using GameLoop;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 完全版コンボ演出 Layer 2（v4 モック準拠）:
    /// 480×270 整数ドット・回転拡縮なしで、右下バッグからの展開 → 指数加速ホップ → 固定幅 2 スロット計算式 →
    /// 確定溜め（金枠光）→ 武器 FX 着弾同期＆余韻 → 一斉回収までを単一状態機械で管理・描画する。
    ///
    /// <para>同ターン多段・【再起動】の 2 撃目以降は展開済み青帯を維持したまま短縮加速ホップ
    /// (<c>dt_0 = 0.09s, r = 0.70, dt_min = 0.020s</c>) へ切り替え、ターン最終撃完了後に一斉回収する。</para>
    /// </summary>
    public sealed class BattleComboDock
    {
        public enum DockState
        {
            Idle,
            Deploy,
            ReadyHold,
            Hop,
            LockHold,
            ImpactHold,
            HoldingOpen,
            Return,
        }

        // ── タイミング定数（v4 確定仕様） ──
        private const float Dt0First = 0.200f;
        private const float Dt0Cont = 0.090f;
        private const float DtMin = 0.020f;
        private const float ExpRFirst = 0.72f;
        private const float ExpRCont = 0.70f;

        // ── パレット（gen_combo_mock_v4.py 準拠） ──
        private static readonly Color32 CEdge      = new Color32(10, 8, 10, 255);
        private static readonly Color32 CBone      = new Color32(242, 236, 216, 255);
        private static readonly Color32 CBoneSoft  = new Color32(202, 194, 178, 255);
        private static readonly Color32 CGold      = new Color32(244, 200, 92, 255);
        private static readonly Color32 CGold2     = new Color32(255, 232, 160, 255);
        private static readonly Color32 CAmber     = new Color32(224, 160, 48, 255);
        private static readonly Color32 CAmberLo   = new Color32(138, 90, 20, 255);
        private static readonly Color32 CWhite     = new Color32(255, 255, 255, 255);
        private static readonly Color32 CCream     = new Color32(255, 246, 216, 255);
        private static readonly Color32 CPlateBg   = new Color32(42, 34, 24, 255);
        private static readonly Color32 CPlateHi   = new Color32(139, 122, 96, 255);
        private static readonly Color32 CPlateLo   = new Color32(26, 21, 15, 255);
        private static readonly Color32 CBagHot    = new Color32(66, 48, 26, 255);

        private static readonly Color32 CBandBg    = new Color32(16, 28, 48, 255);
        private static readonly Color32 CBandMid   = new Color32(24, 44, 74, 255);
        private static readonly Color32 CBandHi    = new Color32(98, 166, 238, 255);
        private static readonly Color32 CBandHolo  = new Color32(116, 232, 255, 255);
        private static readonly Color32 CBandLo    = new Color32(12, 20, 36, 255);
        private static readonly Color32 CBandLine  = new Color32(44, 78, 124, 255);
        private static readonly Color32 CSlotBg    = new Color32(10, 18, 32, 255);
        private static readonly Color32 CSlotRim   = new Color32(48, 86, 134, 255);
        private static readonly Color32 CTileInner = new Color32(18, 15, 16, 255);

        private static readonly Color32 CFormBg    = new Color32(18, 16, 24, 255);
        private static readonly Color32 CFormHi    = new Color32(112, 104, 118, 255);
        private static readonly Color32 CFormLo    = new Color32(12, 10, 14, 255);
        private static readonly Color32 CCallBg    = new Color32(14, 20, 34, 255);
        private static readonly Color32 CCallLo    = new Color32(10, 14, 24, 255);
        private static readonly Color32 CMitRed    = new Color32(236, 140, 124, 255);

        // 演算種別アクセント（deltaCol, glowCol）
        private static readonly Color32 CAddADelta = new Color32(136, 234, 255, 255);
        private static readonly Color32 CAddAGlow  = new Color32(104, 212, 248, 255);
        private static readonly Color32 CAddBDelta = new Color32(172, 244, 178, 255);
        private static readonly Color32 CAddBGlow  = new Color32(128, 224, 148, 255);
        private static readonly Color32 CPctDelta  = new Color32(246, 216, 116, 255);
        private static readonly Color32 CPctGlow   = new Color32(232, 184, 72, 255);
        private static readonly Color32 CMulDelta  = new Color32(255, 184, 82, 255);
        private static readonly Color32 CMulGlow   = new Color32(255, 152, 56, 255);
        private static readonly Color32 CCritDelta = new Color32(255, 246, 198, 255);
        private static readonly Color32 CCritGlow  = new Color32(255, 176, 82, 255);

        // ── 内部データ構造（StartStrike 時に確定・Draw 中は 0 GC） ──
        private struct StepEntry
        {
            public ComboOp op;
            public int slotIndex; // 青帯スロット番号 (0..19) / 非アイテム要素は -1
            public int baseAfter;
            public float multAfter;
            public string baseStr;
            public string multStr;
            public string countStr;
            public string clippedName;
            public string deltaText;
            public int calloutW;
            public int wCnt;
            public int wName;
            public float hopStart;
            public float hopDur;
            public Color32 deltaCol;
            public Color32 glowCol;
        }

        private struct SlotEntry
        {
            public int row;
            public int col;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public KitSrc icon;
            public KitSrc frame;
            public string fallbackChar;
            public bool isOverflow;
            public string overflowLabel;
            public Color32 defaultDeltaCol;
            public Color32 defaultGlowCol;
        }

        private static readonly Dictionary<string, int> SlotLookupScratch = new Dictionary<string, int>(24);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            SlotLookupScratch.Clear();
        }

        // ── インスタンス状態 ──
        private DockState _state = DockState.Idle;
        private readonly List<StepEntry> _steps = new List<StepEntry>(24);
        private readonly List<SlotEntry> _slots = new List<SlotEntry>(BattleLcdLayout.ComboMaxSlots);

        // タイムライン（秒・撃の開始基準）
        private float _t;
        private float _deployDur;
        private float _readyHold;
        private float _lockHold;
        private float _impactHold;
        private float _retDur;
        private float _tDeployEnd;
        private float _tHopStart;
        private float _tHopEnd;
        private float _tImpact;
        private float _tReturnStart;
        private float _tEnd;
        private float _tWeaponLaunch;
        private float _weaponLeadWindow;

        // 撃データ
        private int _initialBase;
        private string _initialBaseStr = "0";
        private int _finalBase;
        private string _finalBaseStr = "0";
        private float _finalMult = 1f;
        private string _finalMultStr = "1.0";
        private int _displayDmg;
        private string _dmgStr = "0!";
        private int _wDmg;
        private string _mitStr;
        private int _wMit;
        private int _hpDrop;
        private int _enemyHpBefore;
        private int _enemyHpAfter;
        private int _weaponIndex;
        private int _hitMultPct;
        private bool _isCrit;
        private bool _isHologram;
        private bool _keepOpenAfter;
        private bool _isContinuation;

        // 同期・SE 発火フラグ（二重発火防止）
        private int _nextHopSfx;
        private bool _weaponLaunched;
        private bool _lockFired;
        private bool _impactFired;
        private bool _returnSfxPlayed;
        private int _startFrame = -10;
        private int _lastSkipFrame = -10;

        // レイアウト座標（480×270 整数 dot）
        private int _rows = 1;
        private int _cols;
        private int _bandW;
        private int _bandY0 = BattleLcdLayout.ComboBandY0Row1;
        private int _bandH = 28;
        private int _hopPeak = 5;
        private int _calloutY0 = BattleLcdLayout.ComboCalloutY0Row1;
        private int _formulaY0 = BattleLcdLayout.ComboFormulaY0Row1;
        private int _formWLeft = BattleLcdLayout.ComboFormWLeft;
        private int _formWRight = BattleLcdLayout.ComboFormWRight;
        private int _formPw2 = BattleLcdLayout.ComboFormPadX * 2 + BattleLcdLayout.ComboFormWLeft + BattleLcdLayout.ComboFormWOp + BattleLcdLayout.ComboFormWRight;

        // 多段継続時の青帯補間
        private int _prevBandW;
        private int _prevBandY0;
        private bool _bandCurrentlyOpen;

        // ── 公開プロパティ ──

        /// <summary>コンボ演出起動条件（Layer 2 仕様）: 実アイテム 2 個以上、最終倍率 1.5 倍以上、または会心、かつステップ 1 件以上。</summary>
        public static bool ShouldPlay(AttackComboTrace trace)
        {
            if (trace == null || trace.steps == null || trace.steps.Count == 0) return false;
            return trace.ItemStepCount >= 2 || trace.finalMult >= 1.5f || trace.isCrit;
        }

        public DockState State => _state;
        public bool Active => _state != DockState.Idle;
        public bool IsHoldingOpen => _state == DockState.HoldingOpen;

        /// <summary>着弾余韻中まで敵の撃破ディゾルブ開始を待機させるか。</summary>
        public bool HoldsEnemyDeath =>
            _state == DockState.Deploy
            || _state == DockState.ReadyHold
            || _state == DockState.Hop
            || _state == DockState.LockHold
            || _state == DockState.ImpactHold;

        /// <summary>入力スキップを受け付けられる状態か。</summary>
        public bool CanSkip =>
            _state == DockState.Deploy
            || _state == DockState.ReadyHold
            || _state == DockState.Hop
            || _state == DockState.LockHold
            || _state == DockState.ImpactHold
            || _state == DockState.HoldingOpen
            || _state == DockState.Return;

        /// <summary>直近の撃が Stage 2 スキップで即完了したか。</summary>
        public bool SkippedToEnd { get; private set; }

        /// <summary>敵 HP バーの金色チップ減衰値（着弾余韻中のみ有効・それ以外は 0）。</summary>
        public int EnemyChipHp
        {
            get
            {
                if (_state != DockState.ImpactHold || _enemyHpBefore <= _enemyHpAfter) return 0;
                float hitDt = Mathf.Max(0f, _t - _tImpact);
                const float chipDelay = 0.08f;
                float chipDur = Mathf.Min(0.36f, _impactHold * 0.56f);
                float u = Clamp01((hitDt - chipDelay) / Mathf.Max(0.01f, chipDur));
                int chip = Mathf.RoundToInt(_enemyHpBefore - (_enemyHpBefore - _enemyHpAfter) * Smoothstep(u));
                return chip > _enemyHpAfter ? chip : 0;
            }
        }

        // ── ライフサイクル ──

        /// <summary>全状態を初期化して即座に Idle へ戻す（戦闘終了・リセット・画面離脱時）。</summary>
        public void Clear()
        {
            _state = DockState.Idle;
            _steps.Clear();
            _slots.Clear();
            _t = 0f;
            _deployDur = _readyHold = _lockHold = _impactHold = _retDur = 0f;
            _tDeployEnd = _tHopStart = _tHopEnd = _tImpact = _tReturnStart = _tEnd = 0f;
            _tWeaponLaunch = _weaponLeadWindow = 0f;
            _nextHopSfx = 0;
            _weaponLaunched = _lockFired = _impactFired = _returnSfxPlayed = false;
            _keepOpenAfter = _isContinuation = _bandCurrentlyOpen = false;
            _enemyHpBefore = _enemyHpAfter = 0;
            _prevBandW = _prevBandY0 = 0;
            SkippedToEnd = false;
        }

        /// <summary>1 撃分のコンボ演出を開始する。</summary>
        public void StartStrike(
            AttackComboTrace trace,
            int displayDmg,
            int hpDrop,
            int enemyHpBefore,
            int weaponIndex,
            bool isHologram,
            bool keepOpenAfter,
            bool isContinuation,
            int startFrame,
            Game2DBattleFx fx)
        {
            if (trace == null || trace.steps == null || trace.steps.Count == 0)
            {
                Clear();
                return;
            }

            bool prevOpen = _bandCurrentlyOpen && isContinuation;
            int prevW = _bandW;
            int prevY0 = _bandY0;

            _steps.Clear();
            _slots.Clear();
            SlotLookupScratch.Clear();

            _initialBase = Mathf.Max(0, trace.initialBase);
            _finalBase = Mathf.Max(0, trace.finalBase);
            _finalMult = trace.finalMult > 0f ? trace.finalMult : 1f;
            _displayDmg = Mathf.Max(0, displayDmg);
            _hpDrop = Mathf.Max(0, hpDrop);
            _enemyHpBefore = Mathf.Max(0, enemyHpBefore);
            _enemyHpAfter = Mathf.Max(0, _enemyHpBefore - _hpDrop);
            _weaponIndex = weaponIndex;
            _isCrit = trace.isCrit;
            _isHologram = isHologram;
            _hitMultPct = Mathf.RoundToInt(_finalMult * 100f);
            _keepOpenAfter = keepOpenAfter;
            _startFrame = startFrame;
            _lastSkipFrame = -10;
            SkippedToEnd = false;

            // 1. 青帯スロット構築（isItem == true の実アイテムのみ・同一 itemId は重複枠を増やさず再利用・21 個以上は 20 枠目へ +N 集約）
            int uniqueItems = 0;
            int overflowCount = 0;
            int stepCount = trace.steps.Count;
            var stepSlotMap = new int[stepCount];

            for (int i = 0; i < stepCount; i++)
            {
                var st = trace.steps[i];
                if (!st.isItem)
                {
                    stepSlotMap[i] = -1;
                    continue;
                }
                string key = !string.IsNullOrEmpty(st.itemId) ? st.itemId : ("__anon_" + i.ToString(CultureInfo.InvariantCulture));
                if (SlotLookupScratch.TryGetValue(key, out int existingSlot))
                {
                    stepSlotMap[i] = existingSlot;
                    continue;
                }
                uniqueItems++;
                if (uniqueItems <= BattleLcdLayout.ComboMaxSlots)
                {
                    int idx = _slots.Count;
                    SlotLookupScratch[key] = idx;
                    stepSlotMap[i] = idx;
                    OpColors(st.op, idx, out var dCol, out var gCol);
                    _slots.Add(BuildSlot(st.itemId, st.displayName, dCol, gCol));
                }
                else
                {
                    // 21 個以上: 先頭 19 個 (0..18) + 20 枠目 (index 19) に +N 集約バッジ
                    int ovSlot = BattleLcdLayout.ComboMaxSlots - 1;
                    SlotLookupScratch[key] = ovSlot;
                    stepSlotMap[i] = ovSlot;
                    overflowCount = uniqueItems - (BattleLcdLayout.ComboMaxSlots - 1);
                }
            }

            if (overflowCount > 0 && _slots.Count == BattleLcdLayout.ComboMaxSlots)
            {
                var ov = _slots[BattleLcdLayout.ComboMaxSlots - 1];
                ov.isOverflow = true;
                ov.icon = null;
                ov.frame = null;
                ov.overflowLabel = "+" + overflowCount.ToString(CultureInfo.InvariantCulture);
                ov.defaultDeltaCol = CGold2;
                ov.defaultGlowCol = CGold;
                _slots[BattleLcdLayout.ComboMaxSlots - 1] = ov;
            }

            int slotCount = _slots.Count;
            _isContinuation = prevOpen && slotCount > 0;
            _prevBandW = _isContinuation ? prevW : 0;
            _prevBandY0 = _isContinuation ? prevY0 : 0;
            _bandCurrentlyOpen = slotCount > 0;

            // 2. 青帯・スロット座標確定（480×270 整数 dot）
            ComputeBandGeometry(slotCount);

            // 3. タイミング設計（v4 準拠 + 多段 2 撃目以降短縮加速）
            if (slotCount == 0 || _isContinuation)
            {
                _deployDur = 0f;
            }
            else if (slotCount <= 3)
            {
                _deployDur = 0.10f;
            }
            else if (slotCount <= 10)
            {
                _deployDur = 0.12f;
            }
            else
            {
                _deployDur = 0.14f;
            }

            _readyHold = _isContinuation ? 0.04f : (slotCount > 0 ? 0.06f : 0.03f);

            float dt0 = _isContinuation ? Dt0Cont : Dt0First;
            float expR = _isContinuation ? ExpRCont : ExpRFirst;

            if (slotCount >= 11)
            {
                _lockHold = _isContinuation ? 0.12f : 0.15f;
                _impactHold = keepOpenAfter ? 0.56f : 0.72f;
                _retDur = slotCount > 0 ? 0.18f : 0f;
            }
            else if (_isCrit || slotCount >= 5 || _finalMult >= 3.0f)
            {
                _lockHold = _isContinuation ? 0.10f : 0.12f;
                _impactHold = keepOpenAfter ? 0.48f : 0.60f;
                _retDur = slotCount > 0 ? 0.16f : 0f;
            }
            else
            {
                _lockHold = 0.08f;
                _impactHold = keepOpenAfter ? 0.38f : 0.48f;
                _retDur = slotCount > 0 ? 0.14f : 0f;
            }

            _tDeployEnd = _deployDur;
            _tHopStart = _tDeployEnd + _readyHold;

            // 4. ステップ文字列・幅・ホップ時刻の事前計算（描画中 0 GC・計算式固定幅事前確定）
            _initialBaseStr = _initialBase.ToString(CultureInfo.InvariantCulture);
            _finalBaseStr = _finalBase.ToString(CultureInfo.InvariantCulture);
            _finalMultStr = FormatMult(_finalMult);

            int maxBaseW = Mathf.Max(SafeTextWidth(_initialBaseStr), SafeTextWidth(_finalBaseStr));
            int maxMultW = Mathf.Max(SafeTextWidth("1.0"), SafeTextWidth(_finalMultStr));

            float curT = _tHopStart;
            int addCounter = 0;
            for (int i = 0; i < stepCount; i++)
            {
                var st = trace.steps[i];
                float hopDur = DtMin + (dt0 - DtMin) * Mathf.Pow(expR, i);
                int slotIdx = stepSlotMap[i];
                Color32 dCol, gCol;
                if (st.op == ComboOp.AddBase)
                {
                    OpColors(st.op, addCounter++, out dCol, out gCol);
                }
                else
                {
                    OpColors(st.op, i, out dCol, out gCol);
                }

                string bStr = st.baseAfter.ToString(CultureInfo.InvariantCulture);
                string mStr = FormatMult(st.multAfter);
                maxBaseW = Mathf.Max(maxBaseW, SafeTextWidth(bStr));
                maxMultW = Mathf.Max(maxMultW, SafeTextWidth(mStr));

                string countStr = (i + 1).ToString(CultureInfo.InvariantCulture) + "/" + stepCount.ToString(CultureInfo.InvariantCulture) + " ";
                string deltaStr = string.IsNullOrEmpty(st.deltaText) ? "+0" : st.deltaText;
                string rawName = !string.IsNullOrEmpty(st.displayName)
                    ? st.displayName
                    : (!string.IsNullOrEmpty(st.itemId) ? (ItemDatabase.DisplayNameOf(st.itemId) ?? st.itemId) : "補正");

                int wCnt = SafeTextWidth(countStr);
                int wDel = SafeTextWidth(deltaStr);
                int spW = SafeTextWidth(" ");
                const int padX = 6;
                const int maxCalloutPw = 312; // x=104..416 内に必ず収める
                int maxNameW = Mathf.Max(24, maxCalloutPw - padX * 2 - wCnt - wDel - spW);
                string clipped = SafeClip(rawName, maxNameW);
                string nameWithSpace = clipped + " ";
                int wName = SafeTextWidth(nameWithSpace);
                int pw = padX * 2 + wCnt + wName + wDel;

                _steps.Add(new StepEntry
                {
                    op = st.op,
                    slotIndex = slotIdx,
                    baseAfter = st.baseAfter,
                    multAfter = st.multAfter,
                    baseStr = bStr,
                    multStr = mStr,
                    countStr = countStr,
                    clippedName = nameWithSpace,
                    deltaText = deltaStr,
                    calloutW = pw,
                    wCnt = wCnt,
                    wName = wName,
                    hopStart = curT,
                    hopDur = hopDur,
                    deltaCol = dCol,
                    glowCol = gCol,
                });
                curT += hopDur;
            }

            _tHopEnd = curT;
            _tImpact = _tHopEnd + _lockHold;
            _tReturnStart = _tImpact + _impactHold;
            _tEnd = _tReturnStart + _retDur;

            // 固定幅 2 スロット計算式の幅を事前確定（通常は厳密 110px、4 桁以上の極端値でもホップ中ずっと固定幅）
            int wBaseLbl = SafeTextWidth("基礎");
            _formWLeft = Mathf.Max(BattleLcdLayout.ComboFormWLeft, 4 + wBaseLbl + 3 + maxBaseW + 5);
            _formWRight = Mathf.Max(BattleLcdLayout.ComboFormWRight, maxMultW + 8);
            _formPw2 = BattleLcdLayout.ComboFormPadX * 2 + _formWLeft + BattleLcdLayout.ComboFormWOp + _formWRight;
            _formPw2 += _formPw2 & 1;

            // 敵防御・軽減表示（実ダメージと計算式の自然な整合）
            int defMit = Mathf.Max(0, trace.defenseMitigated);
            int enMit = Mathf.Max(0, trace.enemyMitigated);
            if (defMit > 0 && enMit == 0)
                _mitStr = "-防" + defMit.ToString(CultureInfo.InvariantCulture);
            else if (defMit == 0 && enMit > 0)
                _mitStr = "-減" + enMit.ToString(CultureInfo.InvariantCulture);
            else if (defMit > 0 && enMit > 0)
                _mitStr = "-減" + (defMit + enMit).ToString(CultureInfo.InvariantCulture);
            else
                _mitStr = null;
            _wMit = _mitStr != null ? SafeTextWidth(_mitStr) : 0;

            _dmgStr = _displayDmg.ToString(CultureInfo.InvariantCulture) + "!";
            _wDmg = SafeTextWidth(_dmgStr);

            // 5. 武器 FX 着弾同期スケジュール（t_impact に武器 FX 決めコマを厳密一致させる）
            float fxClimax = fx != null ? fx.ComboWeaponClimaxSeconds(_weaponIndex, _isCrit) : 0.2f;
            float hopTotal = Mathf.Max(0.05f, _tHopEnd - _tHopStart);
            float maxLead = Mathf.Min(_tImpact, Mathf.Max(_lockHold + 0.24f, hopTotal * 0.55f + _lockHold));
            _weaponLeadWindow = fxClimax > 0.005f ? Mathf.Min(fxClimax, Mathf.Max(0.06f, maxLead)) : 0f;
            _tWeaponLaunch = Mathf.Max(0f, _tImpact - _weaponLeadWindow);

            _t = 0f;
            _nextHopSfx = 0;
            _weaponLaunched = false;
            _lockFired = false;
            _impactFired = false;
            _returnSfxPlayed = false;

            if (_deployDur > 0f)
            {
                _state = DockState.Deploy;
                PlaySfx("gui_in", 0.50f, 1.15f);
            }
            else if (_readyHold > 0f)
            {
                _state = DockState.ReadyHold;
            }
            else
            {
                _state = DockState.Hop;
            }
        }

        /// <summary>フレーム進行。武器 FX の先出し起動・ホップ SE・確定溜め・着弾同期・回収遷移を行う。</summary>
        public void Tick(float dt, Game2DBattleFx fx)
        {
            if (_state == DockState.Idle || _state == DockState.HoldingOpen) return;

            _t += Mathf.Max(0f, dt);

            // 1. 武器 FX の先出し起動（決めコマが _tImpact に重なるよう逆算時刻で起動）
            if (!_weaponLaunched && _t >= _tWeaponLaunch)
            {
                EnsureWeaponLaunched(fx);
            }

            // 2. ホップ SE 発火（実在 SE キー "count_tick"・ピッチ微上昇）
            while (_nextHopSfx < _steps.Count && _t >= _steps[_nextHopSfx].hopStart - 1e-5f)
            {
                var st = _steps[_nextHopSfx];
                float pitch = Mathf.Min(1.65f, 0.96f + _nextHopSfx * 0.045f + (st.op != ComboOp.AddBase ? 0.06f : 0f));
                float vol = (st.op == ComboOp.CritMult || st.op == ComboOp.DownMult) ? 0.62f : 0.48f;
                PlaySfx("count_tick", vol, pitch);
                _nextHopSfx++;
            }

            // 3. 確定溜め開始 SE（金枠点灯）
            if (!_lockFired && _t >= _tHopEnd - 1e-5f)
            {
                _lockFired = true;
                PlaySfx("ui_confirm", 0.56f, _isCrit ? 1.24f : 1.10f);
            }

            // 4. 着弾同期（_tImpact 到達で武器 FX 決めコマ・白フラッシュ・敵反動・HP 減算・ダメージポップを同一フレーム発火）
            if (!_impactFired && _t >= _tImpact - 1e-5f)
            {
                EnsureWeaponLaunched(fx);
                TriggerImpactOnce(fx);
            }

            // 5. 状態遷移
            if (_t < _tDeployEnd)
            {
                _state = DockState.Deploy;
            }
            else if (_t < _tHopStart)
            {
                _state = DockState.ReadyHold;
            }
            else if (_t < _tHopEnd)
            {
                _state = DockState.Hop;
            }
            else if (_t < _tImpact)
            {
                _state = DockState.LockHold;
            }
            else if (_t < _tReturnStart)
            {
                _state = DockState.ImpactHold;
            }
            else
            {
                bool canKeepOpen = _keepOpenAfter && _slots.Count > 0 && (fx == null || fx.EnemyHp > 0);
                if (canKeepOpen)
                {
                    _state = DockState.HoldingOpen;
                }
                else if (_slots.Count > 0 && _retDur > 0f && _t < _tEnd)
                {
                    if (!_returnSfxPlayed)
                    {
                        _returnSfxPlayed = true;
                        PlaySfx("gui_out", 0.48f, 1.10f);
                    }
                    _state = DockState.Return;
                }
                else
                {
                    _bandCurrentlyOpen = false;
                    _state = DockState.Idle;
                }
            }
        }

        /// <summary>展開維持中（HoldingOpen）の青帯を強制回収へ進める（次撃が非コンボや敵撃破だった場合）。</summary>
        public void FinishReturn()
        {
            if (_state != DockState.HoldingOpen) return;
            _keepOpenAfter = false;
            if (_slots.Count > 0 && _retDur > 0f)
            {
                _t = _tReturnStart;
                if (!_returnSfxPlayed)
                {
                    _returnSfxPlayed = true;
                    PlaySfx("gui_out", 0.48f, 1.10f);
                }
                _state = DockState.Return;
            }
            else
            {
                _bandCurrentlyOpen = false;
                _state = DockState.Idle;
            }
        }

        /// <summary>
        /// 2 段階入力スキップ:
        /// Stage 1（着弾前: Deploy / ReadyHold / Hop / LockHold）→ 即着弾（ImpactHold へジャンプ・武器 FX 着弾同期）。
        /// Stage 2（着弾後: ImpactHold / Return）→ 余韻＆回収スキップ（次撃維持または即 Idle）。
        /// 同一フレーム二重発火をフレーム番号で防止する。
        /// </summary>
        public bool TrySkip(int currentFrame, Game2DBattleFx fx)
        {
            if (!CanSkip) return false;
            if (currentFrame <= _startFrame || currentFrame <= _lastSkipFrame) return false;
            _lastSkipFrame = currentFrame;

            if (_state == DockState.Deploy || _state == DockState.ReadyHold || _state == DockState.Hop || _state == DockState.LockHold)
            {
                // Stage 1: 即着弾
                _nextHopSfx = _steps.Count;
                _lockFired = true;
                _t = _tImpact;
                EnsureWeaponLaunched(fx);
                TriggerImpactOnce(fx);
                _state = DockState.ImpactHold;
                return true;
            }

            // Stage 2: 余韻＆回収スキップ
            EnsureWeaponLaunched(fx);
            TriggerImpactOnce(fx);
            if (fx != null) fx.SkipComboAftermath();
            SkippedToEnd = true;

            bool canKeepOpen = (_state == DockState.ImpactHold || _state == DockState.HoldingOpen) && _keepOpenAfter && _slots.Count > 0 && (fx == null || fx.EnemyHp > 0);
            if (canKeepOpen)
            {
                _t = _tReturnStart;
                _state = DockState.HoldingOpen;
            }
            else
            {
                _t = _tEnd;
                _bandCurrentlyOpen = false;
                _state = DockState.Idle;
            }
            return true;
        }

        private void EnsureWeaponLaunched(Game2DBattleFx fx)
        {
            if (_weaponLaunched) return;
            _weaponLaunched = true;
            if (fx != null)
            {
                fx.BeginComboWeaponFx(_weaponIndex, _isCrit, _displayDmg, _hpDrop, _isHologram, _weaponLeadWindow, _hitMultPct);
            }
        }

        private void TriggerImpactOnce(Game2DBattleFx fx)
        {
            if (_impactFired) return;
            _impactFired = true;
            if (fx != null)
            {
                fx.TriggerComboImpact();
            }
        }

        // ── レイアウト計算 ──

        private void ComputeBandGeometry(int slotCount)
        {
            if (slotCount <= 0)
            {
                _rows = 1;
                _cols = 0;
                _bandW = 0;
                _bandY0 = BattleLcdLayout.ComboBandY0Row1;
                _bandH = BattleLcdLayout.ComboBandBottom - _bandY0;
                _hopPeak = 5;
                _calloutY0 = BattleLcdLayout.ComboCalloutY0Row1;
                _formulaY0 = BattleLcdLayout.ComboFormulaY0Row1;
                return;
            }

            int pitchX;
            int innerPadX;
            if (slotCount <= 5)
            {
                _rows = 1;
                _cols = slotCount;
                pitchX = slotCount <= 2 ? 40 : (slotCount == 3 ? 38 : 36);
                innerPadX = slotCount == 1 ? 12 : 6;
            }
            else if (slotCount <= 10)
            {
                _rows = 1;
                _cols = slotCount;
                pitchX = 24;
                innerPadX = slotCount >= 10 ? 2 : (slotCount == 9 ? 4 : 6);
            }
            else
            {
                _rows = 2;
                _cols = BattleLcdLayout.ComboCols2Row;
                pitchX = 24;
                innerPadX = 2;
            }

            const int outerPadX = 4;
            int spanX = (_cols - 1) * pitchX + 20;
            _bandW = spanX + (innerPadX + outerPadX) * 2;
            _bandW += _bandW & 1;

            if (_rows == 1)
            {
                _bandY0 = BattleLcdLayout.ComboBandY0Row1;
                _bandH = BattleLcdLayout.ComboBandBottom - _bandY0; // 28
                _hopPeak = 5;
                _calloutY0 = BattleLcdLayout.ComboCalloutY0Row1;
                _formulaY0 = BattleLcdLayout.ComboFormulaY0Row1;
            }
            else
            {
                _bandY0 = BattleLcdLayout.ComboBandY0Row2;
                _bandH = BattleLcdLayout.ComboBandBottom - _bandY0; // 48
                _hopPeak = 4;
                _calloutY0 = BattleLcdLayout.ComboCalloutY0Row2;
                _formulaY0 = BattleLcdLayout.ComboFormulaY0Row2;
            }

            int firstIconX = BattleLcdLayout.ComboBandCx - spanX / 2;
            for (int i = 0; i < slotCount; i++)
            {
                int r = i / _cols;
                int c = i % _cols;
                int ix = firstIconX + c * pitchX;
                int iy = _rows == 1 ? BattleLcdLayout.ComboIconYRow1 : (BattleLcdLayout.ComboIconYRow2 + r * BattleLcdLayout.ComboPitchYRow2);
                var sl = _slots[i];
                sl.row = r;
                sl.col = c;
                sl.x = ix;
                sl.y = iy;
                sl.cx = ix + 10;
                sl.cy = iy + 10;
                _slots[i] = sl;
            }
        }

        private static SlotEntry BuildSlot(string itemId, string displayName, Color32 deltaCol, Color32 glowCol)
        {
            KitSrc icon = !string.IsNullOrEmpty(itemId) ? Game2DKit.ItemIcon(itemId) : null;
            KitSrc frame = null;
            if (!string.IsNullOrEmpty(itemId))
            {
                var data = ItemDatabase.Instance != null ? ItemDatabase.Instance.GetItem(itemId) : null;
                if (data != null) frame = Game2DKit.RarityFrame(data.rarity);
            }
            string nm = !string.IsNullOrEmpty(displayName) ? displayName : (!string.IsNullOrEmpty(itemId) ? (ItemDatabase.DisplayNameOf(itemId) ?? itemId) : "?");
            string fb = !string.IsNullOrEmpty(nm) ? nm.Substring(0, 1) : "?";
            return new SlotEntry
            {
                icon = icon,
                frame = frame,
                fallbackChar = fb,
                isOverflow = false,
                defaultDeltaCol = deltaCol,
                defaultGlowCol = glowCol,
            };
        }

        // =====================================================================
        //  描画（BattleCanvas 480×270 へ 1 dot ずつ直接打つ・0 GC）
        // =====================================================================

        private BattleCanvas _c;
        private float _dark = 1f;

        public void Draw(BattleCanvas c, float dark)
        {
            if (_state == DockState.Idle || c == null || dark <= 0.02f) return;
            _c = c;
            _dark = dark;

            bool hasItems = _slots.Count > 0;
            bool locked = _t >= _tHopEnd - 1e-6f;
            float lockDt = _t - _tHopEnd;
            float hitDt = _t - _tImpact;
            bool hitLanded = _impactFired || _t >= _tImpact - 1e-6f;

            // 1. 右下バッグ（解決フェーズ中のコンボ発動で実アイテムがある時のみ表示）
            if (hasItems)
            {
                DrawBottomRightBag();
            }

            // 2. 青帯展開（多段継続時は幅・高さを滑らかに切替）
            int activeBandW = _bandW;
            int activeBandY0 = _bandY0;
            int activeBandH = _bandH;
            if (hasItems)
            {
                float unfold = 1f;
                if (_state == DockState.Deploy && _deployDur > 0f)
                {
                    unfold = Mathf.Max(0.08f, EaseOutQuad(_t / _deployDur));
                }
                else if (_state == DockState.Return && _retDur > 0f)
                {
                    unfold = 1f - EaseInQuad((_t - _tReturnStart) / _retDur);
                }
                else if (_isContinuation && _prevBandW > 0 && _prevBandY0 == _bandY0 && _readyHold > 0f && _t < _tHopStart)
                {
                    float u = EaseOutQuad(_t / _readyHold);
                    activeBandW = Mathf.RoundToInt(Mathf.Lerp(_prevBandW, _bandW, u));
                    activeBandW -= activeBandW & 1;
                }

                float bandLockFlash = (locked && !hitLanded && lockDt >= 0f && lockDt < 0.07f) ? (1f - lockDt / 0.07f) : 0f;
                DrawBlueBand(activeBandW, activeBandY0, activeBandH, unfold, bandLockFlash);
            }

            // 3. 進行ステップ集計（計算式状態・左右スロットの最終更新時刻・最新アクティブステップ）
            int latestStep = -1;
            int curBase = _initialBase;
            string curBaseStr = _initialBaseStr;
            float curMult = 1f;
            string curMultStr = "1.0";
            float lastAddT = -999f;
            float lastMultT = -999f;

            bool inCalcWindow = _state == DockState.Hop || _state == DockState.LockHold || _state == DockState.ImpactHold;
            if (inCalcWindow)
            {
                for (int i = 0; i < _steps.Count; i++)
                {
                    var st = _steps[i];
                    if (_t >= st.hopStart - 1e-6f)
                    {
                        latestStep = i;
                        curBase = st.baseAfter;
                        curBaseStr = st.baseStr;
                        curMult = st.multAfter;
                        curMultStr = st.multStr;
                        if (st.op == ComboOp.AddBase) lastAddT = st.hopStart;
                        else lastMultT = st.hopStart;
                    }
                    else break;
                }
            }

            if (locked && inCalcWindow)
            {
                curBase = _finalBase;
                curBaseStr = _finalBaseStr;
                curMult = _finalMult;
                curMultStr = _finalMultStr;
            }

            // 4. 固定幅 2 スロット計算式（展開開始から着弾余韻終了まで常時表示）
            if (_state != DockState.Return && _state != DockState.HoldingOpen)
            {
                float dtLeft = lastAddT > -100f ? (_t - lastAddT) : 999f;
                float dtRight = lastMultT > -100f ? (_t - lastMultT) : 999f;
                DrawFormulaPlate(curBaseStr, curMult, curMultStr, dtLeft, dtRight, lockDt, locked, hitDt, hitLanded);
            }

            // 5. アイコン群（展開弧・待機・指数波状ホップ・確定・回収弧）
            if (hasItems)
            {
                DrawSlots(latestStep, locked, lockDt, hitLanded);
            }

            // 6. 単一アクティブコールアウト（ホップ〜着弾余韻中・最新 1 件のみ）
            if (inCalcWindow && latestStep >= 0)
            {
                var st = _steps[latestStep];
                float localT = Mathf.Max(0f, _t - st.hopStart);
                DrawActiveCallout(in st, localT);
            }
        }

        private void DrawBottomRightBag()
        {
            float pulse = 0f;
            int bounceY = 0;
            if (_state == DockState.Deploy && _deployDur > 0f)
            {
                float u = Clamp01(_t / _deployDur);
                pulse = 1f - 0.4f * u;
                bounceY = u < 0.45f ? -2 : (u < 0.75f ? -1 : 0);
            }
            else if (_state == DockState.Return && _retDur > 0f)
            {
                float u = Clamp01((_t - _tReturnStart) / _retDur);
                pulse = 0.45f + 0.55f * u;
                bounceY = u > 0.78f ? -2 : (u > 0.60f ? -1 : 0);
            }

            int ix = BattleLcdLayout.ComboBagX;
            int iy = BattleLcdLayout.ComboBagY + bounceY;
            const int sz = BattleLcdLayout.ComboBagSize;

            if (pulse > 0.05f)
            {
                Frame1(ix - 1, iy - 1, sz + 2, sz + 2, CGold2, Mathf.Min(1f, pulse * 0.9f));
                if (pulse > 0.45f)
                    Frame1(ix - 2, iy - 2, sz + 4, sz + 4, CAmber, 0.45f, true);
            }

            Color32 hi = pulse > 0.45f ? CGold2 : (pulse > 0.1f ? CAmber : CPlateHi);
            Color32 body = pulse > 0.35f ? CBagHot : CPlateBg;
            Plate(ix, iy, sz, sz, body, hi, CPlateLo, 2);

            Color32 icCol = pulse > 0.45f ? CGold2 : CBone;
            var bag = Game2DKit.MonoIcon("bag");
            if (bag != null)
            {
                int ox = ix + (sz - bag.w) / 2;
                int oy = iy + (sz - bag.h) / 2;
                StampMono(bag, ox, oy, icCol);
            }
            else
            {
                int tw = SafeTextWidth("袋");
                Txt("袋", ix + (sz - tw) / 2, iy + 5, icCol, false);
            }

            if (pulse > 0.35f)
            {
                int phase = (int)(pulse * 10f);
                DrawBagSpark(ix - 4, iy + 3, (0 + phase) & 1);
                DrawBagSpark(ix - 6, iy + 11, (1 + phase) & 1);
                DrawBagSpark(ix + 3, iy - 4, (2 + phase) & 1);
                DrawBagSpark(ix + 14, iy - 4, (3 + phase) & 1);
            }
        }

        private void DrawBagSpark(int x, int y, int parity)
        {
            if (parity == 0) Rect(x, y, 2, 2, CGold2);
            else Px(x, y, CWhite);
        }

        private void DrawBlueBand(int fullW, int y0, int h, float unfold, float lockFlash)
        {
            if (unfold <= 0.01f || fullW <= 0) return;
            int w = Mathf.Max(24, Mathf.RoundToInt(fullW * unfold));
            w -= w & 1;
            int x0 = BattleLcdLayout.ComboBandCx - w / 2;

            Color32 baseHi = _isHologram ? CBandHolo : CBandHi;
            Color32 bandHi = lockFlash > 0.55f ? CGold2 : (lockFlash > 0.15f ? CGold : baseHi);
            Plate(x0, y0, w, h, CBandBg, bandHi, CBandLo, 2);

            // Bayer 4×4 放射網点グラデーション（v4 準拠）
            int innerX0 = x0 + 3, innerX1 = x0 + w - 3;
            float invHalf = 1f / Mathf.Max(1f, fullW * 0.5f);
            Col midCol = ToCol(CBandMid);
            for (int py = y0 + 3; py < y0 + h - 3; py++)
            {
                int by = (py & 3) * 4;
                for (int px = innerX0; px < innerX1; px++)
                {
                    float dist = Mathf.Abs(px - BattleLcdLayout.ComboBandCx) * invHalf;
                    float lvl = (1f - dist * 0.85f) * 9f;
                    if (lvl > BattleCanvas.Bayer[by + (px & 3)])
                        _c.Put(px, py, midCol);
                }
            }

            if (w > 10) Rect(x0 + 3, y0 + h - 3, w - 6, 1, CBandLine);

            // スロットくぼみ（展開幅内に収まるスロットのみ描画）
            for (int i = 0; i < _slots.Count; i++)
            {
                var sl = _slots[i];
                int sx = sl.x - 1;
                int sy = sl.y - 1;
                if (sx >= x0 + 2 && sx + 22 <= x0 + w - 2 && sy >= y0 + 1 && sy + 22 <= y0 + h - 1)
                {
                    Rect(sx, sy, 22, 22, CSlotBg);
                    Frame1(sx, sy, 22, 22, CSlotRim);
                }
            }
        }

        private void DrawFormulaPlate(
            string baseStr,
            float multVal,
            string multStr,
            float dtLeft,
            float dtRight,
            float lockDt,
            bool locked,
            float hitDt,
            bool hitLanded)
        {
            const int ph = BattleLcdLayout.ComboFormulaH;
            int y0 = _formulaY0;
            bool leftActive = !locked && dtLeft >= 0f && dtLeft < 0.12f;
            bool rightActive = !locked && dtRight >= 0f && dtRight < 0.12f;

            int pw, x0;
            if (locked)
            {
                const int wEqArea = 12;
                int wMitBlock = _wMit > 0 ? (_wMit + 4) : 0;
                pw = BattleLcdLayout.ComboFormPadX + _formWLeft + BattleLcdLayout.ComboFormWOp + _formWRight + wMitBlock + wEqArea + _wDmg + 7;
                pw += pw & 1;
                x0 = Mathf.Clamp(BattleLcdLayout.ComboBandCx - pw / 2, BattleLcdLayout.SafeX0, Mathf.Max(BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - pw));

                if (!hitLanded)
                {
                    bool isGlint = lockDt < 0.045f;
                    float outerAlpha = isGlint ? 0.98f : 0.90f;
                    Color32 plateHi = isGlint ? CGold2 : CGold;
                    Color32 plateBg = lockDt < 0.035f
                        ? new Color32(64, 44, 14, 255)
                        : (lockDt < 0.075f ? new Color32(44, 30, 12, 255) : new Color32(34, 24, 12, 255));

                    if (lockDt < 0.075f)
                        Frame1(x0 - 2, y0 - 2, pw + 4, ph + 4, lockDt >= 0.04f ? CAmber : CGold, 0.60f, true);
                    Frame1(x0 - 1, y0 - 1, pw + 2, ph + 2, CGold2, outerAlpha);
                    Plate(x0, y0, pw, ph, plateBg, plateHi, CAmberLo, 2);
                }
                else
                {
                    Color32 outerHalo, plateHi, plateBg;
                    float outerAlpha;
                    if (hitDt < 0.05f)
                    {
                        outerHalo = CGold2; outerAlpha = 0.95f;
                        plateHi = CWhite; plateBg = new Color32(48, 32, 14, 255);
                    }
                    else if (hitDt < 0.22f)
                    {
                        bool blinkHi = ((int)(hitDt / 0.045f) & 1) == 0;
                        outerHalo = blinkHi ? CGold2 : CAmber;
                        outerAlpha = blinkHi ? 0.88f : 0.78f;
                        plateHi = blinkHi ? CGold2 : CGold;
                        plateBg = blinkHi ? new Color32(38, 26, 12, 255) : new Color32(28, 20, 12, 255);
                    }
                    else
                    {
                        outerHalo = CAmber; outerAlpha = 0.75f;
                        plateHi = CGold; plateBg = new Color32(28, 20, 12, 255);
                    }
                    Frame1(x0 - 1, y0 - 1, pw + 2, ph + 2, outerHalo, outerAlpha);
                    Plate(x0, y0, pw, ph, plateBg, plateHi, CAmberLo, 2);
                }
            }
            else
            {
                pw = _formPw2;
                x0 = Mathf.Clamp(BattleLcdLayout.ComboBandCx - pw / 2, BattleLcdLayout.SafeX0, Mathf.Max(BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - pw));
                Color32 outerHi = (rightActive && dtRight < 0.07f) ? CGold
                                : (leftActive && dtLeft < 0.07f) ? CBone
                                : CFormHi;
                Plate(x0, y0, pw, ph, CFormBg, outerHi, CFormLo, 2);
            }

            int slotY = y0 + 3;
            int tyRest = y0 + 6;

            // ── 左スロット: [基礎 XX] ──
            int lx = x0 + BattleLcdLayout.ComboFormPadX;
            Color32 lBg, lRim, lLblCol, lNumCol;
            int dyLeft;
            if (locked)
            {
                if (!hitLanded)
                {
                    lBg = lockDt < 0.045f ? new Color32(52, 40, 22, 255) : new Color32(40, 31, 18, 255);
                    lRim = lockDt < 0.055f ? CGold2 : CGold;
                    lLblCol = lockDt < 0.045f ? CCream : CBoneSoft;
                    lNumCol = lockDt < 0.045f ? CWhite : CCream;
                }
                else
                {
                    lBg = new Color32(38, 30, 20, 255);
                    lRim = (hitDt < 0.22f && ((int)(hitDt / 0.045f) & 1) == 0) ? CGold : CAmber;
                    lLblCol = CBoneSoft;
                    lNumCol = CBone;
                }
                dyLeft = 0;
            }
            else if (leftActive)
            {
                if (dtLeft < 0.04f)
                {
                    lBg = new Color32(86, 82, 70, 255); lRim = CWhite; lLblCol = CCream; lNumCol = CWhite;
                }
                else if (dtLeft < 0.09f)
                {
                    lBg = new Color32(52, 50, 46, 255); lRim = CCream; lLblCol = CBone; lNumCol = CCream;
                }
                else
                {
                    lBg = new Color32(32, 34, 42, 255); lRim = new Color32(188, 192, 196, 255); lLblCol = CBoneSoft; lNumCol = CBone;
                }
                dyLeft = dtLeft < 0.055f ? -2 : (dtLeft < 0.09f ? -1 : 0);
            }
            else
            {
                lBg = new Color32(22, 26, 36, 255);
                lRim = new Color32(76, 94, 120, 255);
                lLblCol = CBoneSoft;
                lNumCol = CBone;
                dyLeft = 0;
            }

            if (leftActive && dtLeft < 0.075f)
                Frame1(lx - 1, slotY - 1, _formWLeft + 2, BattleLcdLayout.ComboFormSlotH + 2, CCream, 0.78f);
            Rect(lx, slotY, _formWLeft, BattleLcdLayout.ComboFormSlotH, lBg);
            Frame1(lx, slotY, _formWLeft, BattleLcdLayout.ComboFormSlotH, lRim);

            Txt("基礎", lx + 4, tyRest, lLblCol, false);
            int wBase = SafeTextWidth(baseStr);
            int bxNum = lx + _formWLeft - 5 - wBase;
            if (leftActive && dtLeft < 0.085f)
                Txt(baseStr, bxNum + 1, tyRest + dyLeft + 1, new Color32(26, 24, 20, 255), false);
            Txt(baseStr, bxNum, tyRest + dyLeft, lNumCol, false);

            // ── 中央演算子: × ──
            int ox = lx + _formWLeft;
            Color32 opCol = (locked || (rightActive && dtRight < 0.06f)) ? CGold2 : CAmber;
            Txt("×", ox + 4, tyRest, opCol, false);

            // ── 右スロット: [1.0] .. [43.2] ──
            int rx = ox + BattleLcdLayout.ComboFormWOp;
            Color32 rBg, rRim, rNumCol;
            int dyRight;
            if (locked)
            {
                if (!hitLanded)
                {
                    rBg = lockDt < 0.045f ? new Color32(78, 52, 14, 255) : new Color32(54, 36, 14, 255);
                    rRim = lockDt < 0.065f ? CGold2 : CGold;
                    rNumCol = lockDt < 0.035f ? CCream : CGold2;
                }
                else
                {
                    rBg = new Color32(50, 34, 14, 255);
                    rRim = (hitDt < 0.22f && ((int)(hitDt / 0.045f) & 1) == 0) ? CGold2 : CGold;
                    rNumCol = CGold2;
                }
                dyRight = 0;
            }
            else if (rightActive)
            {
                if (dtRight < 0.035f)
                {
                    rBg = new Color32(118, 78, 18, 255); rRim = CWhite; rNumCol = CWhite;
                }
                else if (dtRight < 0.085f)
                {
                    rBg = new Color32(78, 50, 14, 255); rRim = CGold2; rNumCol = CGold2;
                }
                else
                {
                    rBg = new Color32(48, 34, 14, 255); rRim = CAmber; rNumCol = CGold;
                }
                dyRight = dtRight < 0.055f ? -2 : (dtRight < 0.09f ? -1 : 0);
            }
            else
            {
                if (multVal <= 1.0001f)
                {
                    rBg = new Color32(26, 22, 18, 255); rRim = new Color32(102, 86, 56, 255); rNumCol = new Color32(204, 188, 146, 255);
                }
                else
                {
                    rBg = new Color32(36, 28, 16, 255); rRim = new Color32(156, 118, 52, 255); rNumCol = CGold;
                }
                dyRight = 0;
            }

            if (rightActive && dtRight < 0.08f)
                Frame1(rx - 1, slotY - 1, _formWRight + 2, BattleLcdLayout.ComboFormSlotH + 2, CGold2, 0.88f);
            Rect(rx, slotY, _formWRight, BattleLcdLayout.ComboFormSlotH, rBg);
            Frame1(rx, slotY, _formWRight, BattleLcdLayout.ComboFormSlotH, rRim);

            int wM = SafeTextWidth(multStr);
            int mxNum = rx + (_formWRight - wM) / 2;
            if (rightActive && dtRight < 0.085f)
                Txt(multStr, mxNum + 1, tyRest + dyRight + 1, new Color32(42, 24, 6, 255), false);
            Txt(multStr, mxNum, tyRest + dyRight, rNumCol, false);

            // ── 確定溜め・着弾後の右拡張: [-防N] = <確定ダメージ>! + 角の 4 方向グレア ──
            if (locked)
            {
                int curX = rx + _formWRight + 3;
                if (_mitStr != null)
                {
                    Txt(_mitStr, curX, tyRest, CMitRed, false);
                    curX += _wMit + 4;
                }
                Color32 eqCol = (!hitLanded && lockDt < 0.045f) ? CGold2 : CGold;
                Txt("=", curX, tyRest, eqCol, false);
                int dmgX = curX + 9;
                int dyRes;
                Color32 resCol;
                if (!hitLanded)
                {
                    dyRes = lockDt < 0.045f ? -2 : (lockDt < 0.08f ? -1 : 0);
                    resCol = lockDt < 0.035f ? CCream : CGold2;
                }
                else
                {
                    dyRes = hitDt < 0.045f ? -1 : 0;
                    resCol = hitDt < 0.045f ? CWhite : new Color32(255, 212, 102, 255);
                }
                Txt(_dmgStr, dmgX, tyRest + dyRes, resCol, true);

                // 確定溜め中の金枠グレア（v4: 0..95ms）
                if (!hitLanded && lockDt >= 0f && lockDt < 0.095f)
                {
                    int armMain = lockDt < 0.045f ? 3 : (lockDt < 0.075f ? 2 : 1);
                    int armSub = Mathf.Max(1, armMain - 1);
                    Glint(x0 + pw - 2, y0 + 1, armMain, CWhite, CGold2);
                    Glint(x0 + 1, y0 + ph - 2, armSub, CWhite, CGold2);
                }
            }
        }

        private void DrawSlots(int latestStep, bool locked, float lockDt, bool hitLanded)
        {
            int slotCount = _slots.Count;
            if (slotCount <= 0) return;

            int srcX = BattleLcdLayout.ComboBagCx - 10;
            int srcY = BattleLcdLayout.ComboBagCy - 10;
            int trailSteps = slotCount <= 5 ? 7 : (slotCount <= 10 ? 5 : 3);
            int activeSlot = (latestStep >= 0 && latestStep < _steps.Count) ? _steps[latestStep].slotIndex : -1;

            // 現在ホップ中のスロットを手前に描くため最後に回す
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < slotCount; i++)
                {
                    bool isTopPass = i == activeSlot && (_state == DockState.Hop || _state == DockState.LockHold || _state == DockState.ImpactHold);
                    if ((pass == 0 && isTopPass) || (pass == 1 && !isTopPass)) continue;
                    DrawSingleSlot(i, srcX, srcY, trailSteps, latestStep, activeSlot, locked, lockDt, hitLanded);
                }
            }
        }

        private void DrawSingleSlot(
            int slotIdx,
            int srcX,
            int srcY,
            int trailSteps,
            int latestStep,
            int activeSlot,
            bool locked,
            float lockDt,
            bool hitLanded)
        {
            var sl = _slots[slotIdx];
            int destX = sl.x;
            int destY = sl.y;
            float distFrac = Clamp01((srcX - destX) / 310f);
            float rowLift = (_rows == 2 && sl.row == 0) ? 22f : 0f;

            if (_state == DockState.Deploy && _deployDur > 0f)
            {
                float maxStag = Mathf.Min(0.055f, _deployDur * 0.42f);
                float rowStag = (_rows == 2 && sl.row == 1) ? 0.012f : 0f;
                float stagger = (1f - distFrac) * (maxStag - rowStag) + rowStag;
                float u = Clamp01((_t - stagger) / Mathf.Max(0.035f, _deployDur - stagger));
                float eu = EaseOutQuad(u);
                float ctrlX = destX + (srcX - destX) * (0.48f + 0.10f * (1f - distFrac));
                float ctrlY = Mathf.Min(srcY, destY) - (18f + distFrac * 32f + rowLift);
                QuadBezier(srcX, srcY, ctrlX, ctrlY, destX, destY, eu, out float fx, out float fy);
                DrawArcTrail(srcX + 10, srcY + 10, ctrlX + 10, ctrlY + 10, destX + 10, destY + 10, eu, CGold2, trailSteps);
                if (u > 0.04f)
                {
                    int ixi = Mathf.RoundToInt(fx), iyi = Mathf.RoundToInt(fy);
                    Frame1(ixi - 1, iyi - 1, 22, 22, CGold2, 0.65f);
                    DrawTile(in sl, ixi, iyi, 1.02f, 0f);
                }
                return;
            }

            if (_state == DockState.Return && _retDur > 0f)
            {
                float maxStag = Mathf.Min(0.060f, _retDur * 0.36f);
                float rowStag = (_rows == 2 && sl.row == 0) ? 0.012f : 0f;
                float stagger = distFrac * (maxStag - rowStag) + rowStag;
                float u = Clamp01((_t - _tReturnStart - stagger) / Mathf.Max(0.040f, _retDur - stagger));
                float eu = Smoothstep(u);
                float ctrlX = destX + (srcX - destX) * (0.58f + 0.08f * distFrac);
                float ctrlY = Mathf.Min(srcY, destY) - (16f + distFrac * 28f + rowLift);
                QuadBezier(destX, destY - 1, ctrlX, ctrlY, srcX, srcY, eu, out float fx, out float fy);
                DrawArcTrail(destX + 10, destY + 9, ctrlX + 10, ctrlY + 10, srcX + 10, srcY + 10, eu, sl.defaultGlowCol, trailSteps);
                if (u < 0.96f)
                {
                    int ixi = Mathf.RoundToInt(fx), iyi = Mathf.RoundToInt(fy);
                    Frame1(ixi - 1, iyi - 1, 22, 22, sl.defaultGlowCol, 0.70f);
                    DrawTile(in sl, ixi, iyi, 1.04f, 0f);
                }
                return;
            }

            if (_state == DockState.ReadyHold || _state == DockState.HoldingOpen)
            {
                float k = _state == DockState.HoldingOpen ? 0.85f : 0.72f;
                DrawTile(in sl, destX, destY, k, 0f);
                return;
            }

            // このスロットに紐づくステップのうち、現在時刻までに到達した最新ステップを探す
            int latestForSlot = -1;
            for (int k = 0; k < _steps.Count; k++)
            {
                if (_t < _steps[k].hopStart - 1e-6f) break;
                if (_steps[k].slotIndex == slotIdx) latestForSlot = k;
            }

            if (latestForSlot < 0)
            {
                DrawTile(in sl, destX, destY, 0.72f, 0f);
                return;
            }

            var st = _steps[latestForSlot];
            float localT = Mathf.Max(0f, _t - st.hopStart);
            bool isLastStep = latestForSlot == _steps.Count - 1;
            float visHopDur = isLastStep
                ? Mathf.Max(0.10f, Mathf.Min(0.14f, st.hopDur + 0.05f))
                : Mathf.Min(0.13f, Mathf.Max(0.10f, st.hopDur * 0.75f));
            float hu = Clamp01(localT / visHopDur);
            int peak = (_rows == 2 && sl.row == 1) ? (_hopPeak - 1) : _hopPeak;
            int dy = hu < 1f
                ? Mathf.RoundToInt(-1f * hu - peak * Mathf.Pow(Mathf.Sin(hu * Mathf.PI), 0.70f))
                : (_rows == 1 ? -1 : 0);
            int iy = destY + dy;

            bool isCurrent = slotIdx == activeSlot && (localT < visHopDur * 1.05f || isLastStep);

            if (locked && !hitLanded && lockDt >= 0f && lockDt < 0.06f)
            {
                Frame1(destX - 1, iy - 1, 22, 22, CGold2, 0.92f);
                if (isCurrent) Frame1(destX - 2, iy - 2, 24, 24, CWhite, 0.55f, true);
            }
            else if (isCurrent)
            {
                Frame1(destX - 1, iy - 1, 22, 22, st.glowCol, 0.98f);
                if (localT < visHopDur * 0.75f || (isLastStep && !hitLanded))
                    Frame1(destX - 2, iy - 2, 24, 24, CGold2, 0.55f, true);
            }
            else
            {
                Frame1(destX - 1, iy - 1, 22, 22, st.glowCol, 0.62f);
            }

            float flashIc = Mathf.Max(0f, 1f - localT / 0.05f) * 0.55f;
            if (locked && !hitLanded && lockDt >= 0f && lockDt < 0.04f)
                flashIc = Mathf.Max(flashIc, (1f - lockDt / 0.04f) * 0.28f);
            DrawTile(in sl, destX, iy, isCurrent ? 1.14f : 1.02f, flashIc);

            // 発動済みドットバッジ (右上 4×4)
            Rect(destX + 16, iy, 4, 4, CEdge);
            if (!isCurrent)
            {
                Rect(destX + 17, iy + 1, 2, 2, st.deltaCol);
                Px(destX + 17, iy + 1, CWhite);
            }
            else
            {
                Rect(destX + 17, iy + 1, 2, 2, CWhite);
            }
        }

        private void DrawTile(in SlotEntry sl, int x, int y, float k, float flashWhite)
        {
            // 外枠 20×20 + 内地 16×16（v4 モック準拠）
            Rect(x, y, 20, 20, CEdge);

            if (sl.isOverflow)
            {
                Color32 bg = new Color32(28, 44, 72, 255);
                Rect(x + 1, y + 1, 18, 18, bg);
                Frame1(x + 1, y + 1, 18, 18, flashWhite > 0.1f ? CWhite : CGold);
                string lbl = sl.overflowLabel ?? "+2";
                int tw = SafeTextWidth(lbl);
                Txt(lbl, x + (20 - tw) / 2, y + 4, flashWhite > 0.1f ? CWhite : CGold2, false);
                return;
            }

            Rect(x + 2, y + 2, 16, 16, CTileInner);
            if (sl.icon != null)
            {
                StampKitSrc(sl.icon, x + 2, y + 2, 16, 16, k, flashWhite);
            }
            else
            {
                int tw = SafeTextWidth(sl.fallbackChar);
                Txt(sl.fallbackChar, x + 2 + (16 - tw) / 2, y + 4, flashWhite > 0.2f ? CWhite : CBone, false);
            }

            if (sl.frame != null)
            {
                StampKitSrc(sl.frame, x + 1, y + 1, 18, 18, k, flashWhite);
            }
            else
            {
                Frame1(x + 1, y + 1, 18, 18, ScaleFlash(CPlateHi, k, flashWhite));
            }
        }

        private void DrawActiveCallout(in StepEntry st, float localT)
        {
            int pw = st.calloutW;
            const int ph = BattleLcdLayout.ComboCalloutH;
            bool hasSlot = st.slotIndex >= 0 && st.slotIndex < _slots.Count;
            int anchorCx = hasSlot ? _slots[st.slotIndex].cx : BattleLcdLayout.ComboBandCx;

            int minX = 104;
            int bandX1 = BattleLcdLayout.ComboBandCx + _bandW / 2;
            int maxRight = Mathf.Min(420, Mathf.Max(bandX1 + 12, BattleLcdLayout.ComboBandCx + pw / 2 + 24));
            int maxX = Mathf.Max(minX, maxRight - pw);
            int x0 = Mathf.Clamp(anchorCx - pw / 2, minX, maxX);
            x0 = Mathf.Clamp(x0, BattleLcdLayout.SafeX0, Mathf.Max(BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - pw));

            float popU = Clamp01(localT / 0.06f);
            int popDy = -Mathf.RoundToInt(1.5f * Mathf.Sin(popU * Mathf.PI));
            int y0 = _calloutY0 + popDy;

            Color32 hiCol = localT < 0.025f ? CWhite : st.deltaCol;
            Plate(x0, y0, pw, ph, CCallBg, hiCol, CCallLo, 1);

            if (hasSlot)
            {
                int ptrX = Mathf.Clamp(anchorCx, x0 + 5, x0 + pw - 6);
                Rect(ptrX - 2, y0 + ph - 1, 5, 1, hiCol);
                Rect(ptrX - 1, y0 + ph, 3, 1, hiCol);
                Px(ptrX - 2, y0 + ph, CEdge);
                Px(ptrX + 2, y0 + ph, CEdge);
                Px(ptrX, y0 + ph + 1, CEdge);
            }

            int tx = x0 + 6;
            int ty = y0 + 2;
            Txt(st.countStr, tx, ty, CBoneSoft, false);
            tx += st.wCnt;
            Txt(st.clippedName, tx, ty, CBone, false);
            tx += st.wName;
            Txt(st.deltaText, tx, ty, hiCol, false);
        }

        private void DrawArcTrail(float p0x, float p0y, float p1x, float p1y, float p2x, float p2y, float u, Color32 col, int steps)
        {
            for (int s = 1; s <= steps; s++)
            {
                float tu = u - s * 0.055f;
                if (tu <= 0.02f || tu >= 0.98f) continue;
                QuadBezier(p0x, p0y, p1x, p1y, p2x, p2y, tu, out float tx, out float ty);
                int ix = Mathf.RoundToInt(tx);
                int iy = Mathf.RoundToInt(ty);
                int sz = s <= 3 ? 2 : 1;
                float a = Mathf.Max(0.40f, 1f - s * 0.11f);
                if (s <= 3) Rect(ix - 1, iy - 1, sz + 2, sz + 2, CEdge, 0.70f);
                Rect(ix, iy, sz, sz, s == 1 ? CWhite : col, a);
            }
        }

        // =====================================================================
        //  基本プリミティブ（BattleCanvas 直打ち・整数座標）
        // =====================================================================

        private Col ToCol(Color32 c) => _dark >= 0.999f ? new Col(c.r, c.g, c.b) : new Col(c.r * _dark, c.g * _dark, c.b * _dark);

        private void Px(int x, int y, Color32 c, float a = 1f, bool add = false) => _c.Put(x, y, ToCol(c), a, add);

        private void Rect(int x, int y, int w, int h, Color32 c, float a = 1f, bool add = false)
        {
            if (w <= 0 || h <= 0) return;
            _c.Rect(x, y, w, h, ToCol(c), a, add);
        }

        private void Frame1(int x, int y, int w, int h, Color32 c, float a = 1f, bool add = false)
        {
            Rect(x, y, w, 1, c, a, add);
            Rect(x, y + h - 1, w, 1, c, a, add);
            Rect(x, y, 1, h, c, a, add);
            Rect(x + w - 1, y, 1, h, c, a, add);
        }

        private void Glint(int cx, int cy, int arm, Color32 colCore, Color32 colTip)
        {
            if (arm <= 0) return;
            Px(cx, cy, colCore);
            for (int d = 1; d <= arm; d++)
            {
                Color32 c = (d == 1 && arm >= 2) ? colCore : colTip;
                Px(cx - d, cy, c);
                Px(cx + d, cy, c);
                Px(cx, cy - d, c);
                Px(cx, cy + d, c);
            }
        }

        private void Plate(int x, int y, int w, int h, Color32 body, Color32 hi, Color32 lo, int cut)
        {
            Col cEdge = ToCol(CEdge), cHi = ToCol(hi), cLo = ToCol(lo), cBody = ToCol(body);
            for (int j = 0; j < h; j++)
            {
                int py = y + j;
                if (py < 0 || py >= BattleCanvas.H) continue;
                for (int i = 0; i < w; i++)
                {
                    int px = x + i;
                    if (px < 0 || px >= BattleCanvas.W) continue;
                    int d = Mathf.Min(Mathf.Min(i + j, (w - 1 - i) + j), Mathf.Min(i + (h - 1 - j), (w - 1 - i) + (h - 1 - j)));
                    if (d < cut) continue;
                    bool isEdge = i == 0 || j == 0 || i == w - 1 || j == h - 1 || d == cut;
                    Col cc = isEdge ? cEdge
                           : (i == 1 || j == 1 || (d == cut + 1 && i + j == cut + 1)) ? cHi
                           : (i == w - 2 || j == h - 2) ? cLo
                           : cBody;
                    _c.Put(px, py, cc);
                }
            }
        }

        private void Txt(string s, int x, int y, Color32 col, bool outline)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (outline)
            {
                Col e = ToCol(CEdge);
                Game2DJpFont.Draw((px, py) =>
                {
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            if (dx != 0 || dy != 0) _c.Put(px + dx, py + dy, e);
                }, s, x, y);
            }
            Col cc = ToCol(col);
            Game2DJpFont.Draw((px, py) => _c.Put(px, py, cc), s, x, y);
        }

        private void StampMono(KitSrc s, int x, int y, Color32 col)
        {
            if (s == null || s.px == null) return;
            Col cc = ToCol(col);
            for (int j = 0; j < s.h; j++)
                for (int i = 0; i < s.w; i++)
                    if (s.px[j * s.w + i].a >= 128) _c.Put(x + i, y + j, cc);
        }

        private void StampKitSrc(KitSrc s, int x, int y, int tw, int th, float k, float flashWhite)
        {
            if (s == null || s.px == null) return;
            bool hasFlash = flashWhite > 0.01f;
            for (int j = 0; j < th; j++)
            {
                int sy = (j * s.h) / th;
                for (int i = 0; i < tw; i++)
                {
                    var p = s.px[sy * s.w + (i * s.w) / tw];
                    if (p.a < 128) continue;
                    float r = p.r * k; if (r > 255f) r = 255f;
                    float g = p.g * k; if (g > 255f) g = 255f;
                    float b = p.b * k; if (b > 255f) b = 255f;
                    if (hasFlash)
                    {
                        r += (255f - r) * flashWhite;
                        g += (248f - g) * flashWhite;
                        b += (226f - b) * flashWhite;
                    }
                    _c.PutRgb(x + i, y + j, r * _dark, g * _dark, b * _dark, 1f, false);
                }
            }
        }

        private static Color32 ScaleFlash(Color32 c, float k, float flashWhite)
        {
            float r = Mathf.Min(255f, c.r * k);
            float g = Mathf.Min(255f, c.g * k);
            float b = Mathf.Min(255f, c.b * k);
            if (flashWhite > 0.01f)
            {
                r += (255f - r) * flashWhite;
                g += (248f - g) * flashWhite;
                b += (226f - b) * flashWhite;
            }
            return new Color32((byte)r, (byte)g, (byte)b, 255);
        }

        // ── ヘルパ ──

        private static void OpColors(ComboOp op, int idx, out Color32 deltaCol, out Color32 glowCol)
        {
            switch (op)
            {
                case ComboOp.AddBase:
                    if ((idx & 1) == 0) { deltaCol = CAddADelta; glowCol = CAddAGlow; }
                    else { deltaCol = CAddBDelta; glowCol = CAddBGlow; }
                    return;
                case ComboOp.AddMult:
                    deltaCol = CPctDelta; glowCol = CPctGlow;
                    return;
                case ComboOp.CritMult:
                    deltaCol = CCritDelta; glowCol = CCritGlow;
                    return;
                default: // MulMult, DownMult
                    deltaCol = CMulDelta; glowCol = CMulGlow;
                    return;
            }
        }

        private static void PlaySfx(string key, float vol, float pitch)
        {
            if (GameHooks.BotDriving || Application.isBatchMode) return;
            Game2DSfx.Play(key, vol, pitch);
        }

        private static int SafeTextWidth(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return Game2DJpFont.Width(s);
        }

        private static string SafeClip(string s, int maxW)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Game2DJpFont.Clip(s, maxW);
        }

        public static string FormatMult(float m)
        {
            double r1 = Math.Round(m * 10.0) / 10.0;
            if (Math.Abs(m - r1) < 0.005)
                return r1.ToString("0.0", CultureInfo.InvariantCulture);
            return m.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float EaseOutQuad(float u) { u = Clamp01(u); return 1f - (1f - u) * (1f - u); }
        private static float EaseInQuad(float u) { u = Clamp01(u); return u * u; }
        private static float Smoothstep(float u) { u = Clamp01(u); return u * u * (3f - 2f * u); }

        private static void QuadBezier(float p0x, float p0y, float p1x, float p1y, float p2x, float p2y, float u, out float x, out float y)
        {
            float iu = 1f - u;
            x = iu * iu * p0x + 2f * iu * u * p1x + u * u * p2x;
            y = iu * iu * p0y + 2f * iu * u * p1y + u * u * p2y;
        }
    }
}
