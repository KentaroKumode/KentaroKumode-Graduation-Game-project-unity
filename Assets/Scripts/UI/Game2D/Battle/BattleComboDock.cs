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
    /// 完全版コンボ演出 Layer 2（v8 最終モック準拠）:
    /// 480×270 整数ドット・回転拡縮なしで、左上単一バッグからの展開 → 指数加速ホップ＆無遮蔽の直接粒子転送 →
    /// 最初から <c>= [R]</c> まで表示する完全固定 3 スロット計算式 (<c>[剣 N] × [M%] [-防K/-減K] = [R]</c>・0px 移動) →
    /// スロット直上のコンパクト増分ポップ → 確定溜め（金枠フラッシュ＋角グレア）→ 武器 FX 着弾同期＆余韻 → 一斉回収までを
    /// 単一状態機械で管理・描画する。
    ///
    /// <para>同ターン多段・【再起動】の 2 撃目以降は展開済み青帯を維持したまま短縮加速ホップ
    /// (<c>dt_0 = 0.09s, r = 0.70, dt_min = 0.020s</c>・粒子飛翔 <c>55..75ms</c>) へ切り替え、
    /// ターン最終撃完了後に一斉回収する。</para>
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

        // ── タイミング定数（v8 確定仕様） ──
        private const float Dt0First = 0.200f;
        private const float Dt0Cont = 0.090f;
        private const float DtMin = 0.020f;
        private const float ExpRFirst = 0.72f;
        private const float ExpRCont = 0.70f;
        private const float NonIconFlightDur = 0.040f;
        private const float MinArriveGap = 0.016f;
        private const float LockSettleAfterLastArrive = 0.030f;
        private const float SfxMinInterval = 0.038f;

        // ── パレット（gen_combo_mock_v8_final.py / v7 / v6 / v4 準拠） ──
        private static readonly Color32 CEdge      = new Color32(10, 8, 10, 255);
        private static readonly Color32 CBone      = new Color32(242, 236, 216, 255);
        private static readonly Color32 CBoneSoft  = new Color32(202, 194, 178, 255);
        private static readonly Color32 CGold      = new Color32(244, 200, 92, 255);
        private static readonly Color32 CGold2     = new Color32(255, 232, 160, 255);
        private static readonly Color32 CAmber     = new Color32(224, 160, 48, 255);
        private static readonly Color32 CHeavy     = new Color32(255, 179, 71, 255);
        private static readonly Color32 CWhite     = new Color32(255, 255, 255, 255);
        private static readonly Color32 CCream     = new Color32(255, 246, 216, 255);
        private static readonly Color32 CPlateBg   = new Color32(42, 34, 24, 255);
        private static readonly Color32 CPlateHi   = new Color32(139, 122, 96, 255);
        private static readonly Color32 CBagHot    = new Color32(66, 48, 26, 255);

        private static readonly Color32 CBandBg    = new Color32(16, 28, 48, 255);
        private static readonly Color32 CBandMid   = new Color32(24, 44, 74, 255);
        private static readonly Color32 CBandHi    = new Color32(98, 166, 238, 255);
        private static readonly Color32 CBandHolo  = new Color32(116, 232, 255, 255);
        private static readonly Color32 CBandLine  = new Color32(44, 78, 124, 255);
        private static readonly Color32 CSlotBg    = new Color32(10, 18, 32, 255);
        private static readonly Color32 CSlotRim   = new Color32(48, 86, 134, 255);
        private static readonly Color32 CTileInner = new Color32(18, 15, 16, 255);

        private static readonly Color32 CFormBg    = new Color32(18, 16, 24, 255);
        private static readonly Color32 CFormHi    = new Color32(112, 104, 118, 255);
        private static readonly Color32 CMitDim    = new Color32(156, 110, 108, 255);
        private static readonly Color32 CMitRed    = new Color32(236, 140, 124, 255);
        private static readonly Color32 CMitFlash  = new Color32(255, 198, 184, 255);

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

        // Kenney onebit_mono (34,6) 剣アイコンの 10×10 タイトビットマスク（Resources 未読込時のフォールバック用）
        private static readonly ushort[] SwordFallbackMask =
        {
            0x003, // ........##
            0x007, // .......###
            0x00E, // ......###.
            0x01C, // .....###..
            0x038, // ....###...
            0x170, // .#.###....
            0x0A0, // ..#.#.....
            0x0C0, // ..##......
            0x320, // ##..#.....
            0x300, // ##........
        };

        // ── 内部データ構造（StartStrike 時に確定・Draw 中の GC を最小化） ──
        private struct StepEntry
        {
            public ComboOp op;
            public int slotIndex; // 青帯スロット番号 (0..19) / 非アイテム要素は -1
            public int baseBefore;
            public int baseAfter;
            public int multPctBefore;
            public int multPctAfter;
            public int resBefore;
            public int resAfter;
            public string popText;
            public int popW;
            public float hopStart;
            public float hopDur;
            public float arriveTime;
            public float rollDur;
            public float p0x, p0y;
            public float p1x, p1y;
            public float p2x, p2y;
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

        // Kenney (34,6) mono 剣アイコンのタイト bbox キャッシュ
        private static KitSrc _swordSrc;
        private static bool _swordResolved;
        private static int _swordBx0, _swordBy0, _swordBw, _swordBh;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            SlotLookupScratch.Clear();
            _swordSrc = null;
            _swordResolved = false;
            _swordBx0 = _swordBy0 = _swordBw = _swordBh = 0;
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
        private float _tLock;
        private float _tImpact;
        private float _tReturnStart;
        private float _tEnd;
        private float _tWeaponLaunch;
        private float _weaponLeadWindow;

        // 撃データ
        private int _initialBase;
        private int _initialRes;
        private int _finalBase;
        private float _finalMult = 1f;
        private int _displayDmg;
        private int _totalMit;
        private string _mitStr;
        private int _wMit;
        private int _hpDrop;
        private int _enemyHpBefore;
        private int _enemyHpAfter;
        private int _weaponIndex;
        private int _hitMultPct = 100;
        private int _addTotal;
        private int _multTotal;
        private bool _isCrit;
        private bool _isHologram;
        private bool _keepOpenAfter;
        private bool _isContinuation;

        // 同期・SE 発火フラグ（二重発火防止・着弾時刻同期＆38ms間引き）
        private int _nextArriveSfx;
        private float _lastArriveSfxT = -999f;
        private int _lastArriveSfxCat = -1;
        private bool _weaponLaunched;
        private bool _lockFired;
        private bool _impactFired;
        private bool _returnSfxPlayed;
        private int _startFrame = -10;
        private int _lastSkipFrame = -10;

        // レイアウト座標（480×270 整数 dot・t=0..t_return_start で 0px 固定）
        private int _rows = 1;
        private int _cols;
        private int _bandW;
        private int _bandY0 = BattleLcdLayout.ComboBandY0Row1;
        private int _bandH = 28;
        private int _hopPeak = 5;
        private int _formulaY0 = BattleLcdLayout.ComboFormulaY0Row1;
        private int _formWLeft = BattleLcdLayout.ComboFormWLeft;
        private int _formWRight = BattleLcdLayout.ComboFormWRight;
        private int _formWMit;
        private int _formWRes = BattleLcdLayout.ComboFormWRes;
        private int _formPw;
        private int _formX0;
        private int _formLx;
        private int _formOx;
        private int _formRx;
        private int _formMitX;
        private int _formEqx;
        private int _formResx;

        // 多段継続時の青帯補間
        private int _prevBandW;
        private int _prevBandY0;
        private bool _bandCurrentlyOpen;

        // Draw 中の GC 最小化用: 直前描画整数キャッシュ＆固定デリゲート
        private int _cachedBaseInt = int.MinValue;
        private string _cachedBaseStr = "0";
        private int _cachedBaseW;
        private int _cachedMultPctInt = int.MinValue;
        private string _cachedMultPctStr = "100%";
        private int _cachedMultPctW;
        private int _cachedResInt = int.MinValue;
        private string _cachedResStr = "0";
        private int _cachedResW;

        private BattleCanvas _c;
        private float _dark = 1f;
        private Col _txtCol;
        private Col _txtEdgeCol;
        private readonly Action<int, int> _putTxtFill;
        private readonly Action<int, int> _putTxtOutline;

        public BattleComboDock()
        {
            _putTxtFill = PutTxtPixel;
            _putTxtOutline = PutTxtOutlinePixel;
        }

        private void PutTxtPixel(int px, int py) => _c.Put(px, py, _txtCol);

        private void PutTxtOutlinePixel(int px, int py)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) _c.Put(px + dx, py + dy, _txtEdgeCol);
        }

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
            _tDeployEnd = _tHopStart = _tHopEnd = _tLock = _tImpact = _tReturnStart = _tEnd = 0f;
            _tWeaponLaunch = _weaponLeadWindow = 0f;
            _nextArriveSfx = 0;
            _lastArriveSfxT = -999f;
            _lastArriveSfxCat = -1;
            _weaponLaunched = _lockFired = _impactFired = _returnSfxPlayed = false;
            _keepOpenAfter = _isContinuation = _bandCurrentlyOpen = false;
            _enemyHpBefore = _enemyHpAfter = 0;
            _prevBandW = _prevBandY0 = 0;
            _totalMit = 0;
            _mitStr = null;
            _wMit = 0;
            _addTotal = _multTotal = 0;
            _cachedBaseInt = _cachedMultPctInt = _cachedResInt = int.MinValue;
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

            // 敵防御・軽減表示（t=0 から事前幅確保）
            int defMit = Mathf.Max(0, trace.defenseMitigated);
            int enMit = Mathf.Max(0, trace.enemyMitigated);
            _totalMit = defMit + enMit;
            if (defMit > 0 && enMit == 0)
                _mitStr = "-防" + defMit.ToString(CultureInfo.InvariantCulture);
            else if (defMit == 0 && enMit > 0)
                _mitStr = "-減" + enMit.ToString(CultureInfo.InvariantCulture);
            else if (defMit > 0 && enMit > 0)
                _mitStr = "-減" + _totalMit.ToString(CultureInfo.InvariantCulture);
            else
                _mitStr = null;
            _wMit = _mitStr != null ? SafeTextWidth(_mitStr) : 0;

            _initialRes = Mathf.Max(0, _initialBase - _totalMit);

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

            // 3. タイミング設計（v8 準拠 + 多段 2 撃目以降短縮加速）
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

            // 4. ステップ文字列・幅・ホップ/着弾スケジュール事前計算（0px 固定 3 スロット幅確定）
            int maxBaseW = Mathf.Max(
                SafeTextWidth(_initialBase.ToString(CultureInfo.InvariantCulture)),
                SafeTextWidth(_finalBase.ToString(CultureInfo.InvariantCulture)));
            int maxPctW = Mathf.Max(
                SafeTextWidth("100%"),
                SafeTextWidth(_hitMultPct.ToString(CultureInfo.InvariantCulture) + "%"));
            int maxResW = Mathf.Max(
                SafeTextWidth(_initialRes.ToString(CultureInfo.InvariantCulture)),
                SafeTextWidth(_displayDmg.ToString(CultureInfo.InvariantCulture)));

            float curT = _tHopStart;
            float prevArrive = -999f;
            int prevBase = _initialBase;
            int prevMultPct = 100;
            int prevRes = _initialRes;
            int addCounter = 0;
            _addTotal = 0;
            _multTotal = 0;
            int addIconTotal = 0;
            int multIconTotal = 0;

            for (int i = 0; i < stepCount; i++)
            {
                var st = trace.steps[i];
                float hopDur = DtMin + (dt0 - DtMin) * Mathf.Pow(expR, i);
                int slotIdx = stepSlotMap[i];

                Color32 dCol, gCol;
                if (st.op == ComboOp.AddBase)
                {
                    OpColors(st.op, addCounter++, out dCol, out gCol);
                    _addTotal++;
                    if (slotIdx >= 0) addIconTotal++;
                }
                else
                {
                    OpColors(st.op, i, out dCol, out gCol);
                    _multTotal++;
                    if (slotIdx >= 0) multIconTotal++;
                }

                float flightDur;
                if (slotIdx >= 0)
                {
                    flightDur = _isContinuation
                        ? Mathf.Clamp(0.050f + hopDur * 0.12f, 0.055f, 0.075f)
                        : Mathf.Clamp(0.068f + hopDur * 0.16f, 0.075f, 0.100f);
                }
                else
                {
                    flightDur = NonIconFlightDur;
                }

                float arriveTime = curT + flightDur;
                if (i > 0 && arriveTime < prevArrive + MinArriveGap)
                {
                    arriveTime = prevArrive + MinArriveGap;
                }
                prevArrive = arriveTime;

                int nextBase = Mathf.Max(0, st.baseAfter);
                float nextMult = st.multAfter > 0f ? st.multAfter : 1f;
                int nextMultPct = Mathf.RoundToInt(nextMult * 100f);
                int nextRes = Mathf.Max(0, (int)Math.Floor(nextBase * (double)nextMult + 1e-6) - _totalMit);

                maxBaseW = Mathf.Max(maxBaseW, SafeTextWidth(nextBase.ToString(CultureInfo.InvariantCulture)));
                maxPctW = Mathf.Max(maxPctW, SafeTextWidth(nextMultPct.ToString(CultureInfo.InvariantCulture) + "%"));
                maxResW = Mathf.Max(maxResW, SafeTextWidth(nextRes.ToString(CultureInfo.InvariantCulture)));

                string popText = BuildDeltaPopText(in st, slotIdx);
                int popW = SafeTextWidth(popText);

                _steps.Add(new StepEntry
                {
                    op = st.op,
                    slotIndex = slotIdx,
                    baseBefore = prevBase,
                    baseAfter = nextBase,
                    multPctBefore = prevMultPct,
                    multPctAfter = nextMultPct,
                    resBefore = prevRes,
                    resAfter = nextRes,
                    popText = popText,
                    popW = popW,
                    hopStart = curT,
                    hopDur = hopDur,
                    arriveTime = arriveTime,
                    rollDur = 0.045f,
                    deltaCol = dCol,
                    glowCol = gCol,
                });

                prevBase = nextBase;
                prevMultPct = nextMultPct;
                prevRes = nextRes;
                curT += hopDur;
            }

            // ロール継続時間（各着弾間隔の 58%、25..60ms）
            for (int i = 0; i < stepCount; i++)
            {
                var e = _steps[i];
                float gap = (i + 1 < stepCount) ? (_steps[i + 1].arriveTime - e.arriveTime) : 0.080f;
                e.rollDur = Mathf.Clamp(gap * 0.58f, 0.025f, 0.060f);
                _steps[i] = e;
            }

            _tHopEnd = curT;
            float lastArrive = stepCount > 0 ? _steps[stepCount - 1].arriveTime : _tHopEnd;
            _tLock = Mathf.Max(_tHopEnd, lastArrive + LockSettleAfterLastArrive);
            _tImpact = _tLock + _lockHold;
            _tReturnStart = _tImpact + _impactHold;
            _tEnd = _tReturnStart + _retDur;

            // 5. 完全固定 3 スロット計算式ジオメトリ事前確定（t=0..t_return_start で 0px 移動）
            // 左スロット: 4px 余白 + 10px 剣(1px暗影込11px) + 3px 隙間 + 右詰め基礎整数 + 4px 余白
            _formWLeft = Mathf.Max(BattleLcdLayout.ComboFormWLeft, 4 + 10 + 4 + maxBaseW + 4);
            _formWRight = Mathf.Max(BattleLcdLayout.ComboFormWRight, maxPctW + 8);
            _formWMit = _wMit > 0 ? (_wMit + 5) : 0; // 3px 左余白 + _wMit + 2px 右余白
            _formWRes = Mathf.Max(BattleLcdLayout.ComboFormWRes, maxResW + 10);

            _formPw = BattleLcdLayout.ComboFormPadX * 2
                    + _formWLeft
                    + BattleLcdLayout.ComboFormWOp
                    + _formWRight
                    + _formWMit
                    + BattleLcdLayout.ComboFormWEq
                    + _formWRes;
            _formPw += _formPw & 1;

            _formX0 = Mathf.Clamp(
                BattleLcdLayout.ComboBandCx - _formPw / 2,
                BattleLcdLayout.SafeX0,
                Mathf.Max(BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - _formPw));

            _formLx = _formX0 + BattleLcdLayout.ComboFormPadX;
            _formOx = _formLx + _formWLeft;
            _formRx = _formOx + BattleLcdLayout.ComboFormWOp;
            _formMitX = _formRx + _formWRight + 3;
            _formEqx = _formRx + _formWRight + _formWMit;
            _formResx = _formEqx + BattleLcdLayout.ComboFormWEq;

            // 6. 直接粒子ベジェ軌道（アイコン上端 → [剣] / [M%] 底面の分散アンカー）
            float slotBotY = _formulaY0 + BattleLcdLayout.ComboFormulaH - 2f;
            int addRank = 0;
            int multRank = 0;
            for (int i = 0; i < stepCount; i++)
            {
                var e = _steps[i];
                if (e.slotIndex < 0 || e.slotIndex >= _slots.Count) continue;

                bool isAdd = e.op == ComboOp.AddBase;
                float dstX;
                if (isAdd)
                {
                    int n = Mathf.Max(1, addIconTotal);
                    float frac = n == 1 ? 0.5f : (0.16f + 0.68f * (addRank / (float)(n - 1)));
                    dstX = _formLx + _formWLeft * frac;
                    addRank++;
                }
                else
                {
                    int n = Mathf.Max(1, multIconTotal);
                    float frac = n == 1 ? 0.5f : (0.16f + 0.68f * (multRank / (float)(n - 1)));
                    dstX = _formRx + _formWRight * frac;
                    multRank++;
                }

                var sl = _slots[e.slotIndex];
                float srcX = sl.cx;
                float srcY = sl.y + 1f;
                float dx = dstX - srcX;
                float midX = srcX + dx * 0.35f + (isAdd ? -6f : 6f) * (0.4f + 0.6f * Mathf.Abs(dx) / 140f);
                float midY = (srcY + slotBotY) * 0.5f - 3f;

                e.p0x = srcX; e.p0y = srcY;
                e.p1x = midX; e.p1y = midY;
                e.p2x = dstX; e.p2y = slotBotY;
                _steps[i] = e;
            }

            // 数値キャッシュ初期化
            _cachedBaseInt = int.MinValue;
            _cachedMultPctInt = int.MinValue;
            _cachedResInt = int.MinValue;
            GetCachedBase(_initialBase, out _);
            GetCachedMultPct(100, out _);
            GetCachedRes(_initialRes, out _);

            // 7. 武器 FX 着弾同期スケジュール（t_impact に武器 FX 決めコマを厳密一致させる）
            float fxClimax = fx != null ? fx.ComboWeaponClimaxSeconds(_weaponIndex, _isCrit) : 0.2f;
            float hopTotal = Mathf.Max(0.05f, _tLock - _tHopStart);
            float maxLead = Mathf.Min(_tImpact, Mathf.Max(_lockHold + 0.24f, hopTotal * 0.55f + _lockHold));
            _weaponLeadWindow = fxClimax > 0.005f ? Mathf.Min(fxClimax, Mathf.Max(0.06f, maxLead)) : 0f;
            _tWeaponLaunch = Mathf.Max(0f, _tImpact - _weaponLeadWindow);

            _t = 0f;
            _nextArriveSfx = 0;
            _lastArriveSfxT = -999f;
            _lastArriveSfxCat = -1;
            _weaponLaunched = false;
            _lockFired = false;
            _impactFired = false;
            _returnSfxPlayed = false;

            if (_deployDur > 0f)
            {
                _state = DockState.Deploy;
                PlaySfxOrFallback("combo_open", "gui_in", 0.50f, 1.0f, -1f, 1.15f);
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

        /// <summary>フレーム進行。武器 FX の先出し起動・着弾同期 SE（種別分離＋38ms間引き）・確定溜め・着弾同期・回収遷移を行う。</summary>
        public void Tick(float dt, Game2DBattleFx fx)
        {
            if (_state == DockState.Idle || _state == DockState.HoldingOpen) return;

            _t += Mathf.Max(0f, dt);

            // 1. 武器 FX の先出し起動（決めコマが _tImpact に重なるよう逆算時刻で起動）
            if (!_weaponLaunched && _t >= _tWeaponLaunch)
            {
                EnsureWeaponLaunched(fx);
            }

            // 2. 着弾同期 SE（実在 WAV のみ・種別分離・38ms 間引き＋最初/最後/種別切替/会心は必ず鳴らす）
            while (_nextArriveSfx < _steps.Count && _t >= _steps[_nextArriveSfx].arriveTime - 1e-5f)
            {
                int idx = _nextArriveSfx;
                var st = _steps[idx];
                int cat = StepSfxCategory(st.op);
                bool isFirst = idx == 0;
                bool isLast = idx == _steps.Count - 1;
                bool catChanged = _lastArriveSfxCat >= 0 && cat != _lastArriveSfxCat;
                bool isCritStep = st.op == ComboOp.CritMult;
                bool mustPlay = isFirst || isLast || catChanged || isCritStep;

                if (mustPlay || (st.arriveTime - _lastArriveSfxT) >= SfxMinInterval)
                {
                    float prog = _steps.Count <= 1 ? 0f : Mathf.Min(1f, idx / (float)Mathf.Max(10, _steps.Count - 1));
                    PlayArrivalSfx(st.op, prog);
                    _lastArriveSfxT = st.arriveTime;
                    _lastArriveSfxCat = cat;
                }
                _nextArriveSfx++;
            }

            // 3. 確定溜め開始 SE（金枠フラッシュ＋角グレア）
            if (!_lockFired && _t >= _tLock - 1e-5f)
            {
                _lockFired = true;
                PlaySfxOrFallback("combo_lock", "decide", 0.56f, _isCrit ? 1.24f : 1.12f);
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
            else if (_t < _tLock)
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
                        PlaySfxOrFallback("combo_close", "gui_out", 0.48f, 1.0f, -1f, 1.10f);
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
                    PlaySfxOrFallback("combo_close", "gui_out", 0.48f, 1.0f, -1f, 1.10f);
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
                _nextArriveSfx = _steps.Count;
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

        private static int StepSfxCategory(ComboOp op)
        {
            if (op == ComboOp.AddBase) return 0;
            if (op == ComboOp.AddMult) return 1;
            return 2;
        }

        private static void PlayArrivalSfx(ComboOp op, float prog)
        {
            switch (op)
            {
                case ComboOp.AddBase:
                    PlaySfxOrFallback("combo_step_add", "count_tick", 0.48f, Mathf.Lerp(0.94f, 1.48f, prog));
                    break;
                case ComboOp.AddMult:
                    PlaySfxOrFallback("combo_step_mult", "coin_few_1", 0.50f, Mathf.Lerp(0.98f, 1.52f, prog));
                    break;
                case ComboOp.CritMult:
                    PlaySfxOrFallback("combo_step_crit", "ui_confirm", 0.62f, Mathf.Lerp(1.04f, 1.58f, prog) + 0.10f);
                    break;
                case ComboOp.DownMult:
                    PlaySfxOrFallback("combo_step_crit", "ui_confirm", 0.60f, Mathf.Lerp(1.04f, 1.58f, prog));
                    break;
                default: // MulMult
                    PlaySfxOrFallback("combo_step_crit", "ui_confirm", 0.56f, Mathf.Lerp(1.04f, 1.58f, prog));
                    break;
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
                _formulaY0 = BattleLcdLayout.ComboFormulaY0Row1; // 182
            }
            else
            {
                _bandY0 = BattleLcdLayout.ComboBandY0Row2;
                _bandH = BattleLcdLayout.ComboBandBottom - _bandY0; // 48
                _hopPeak = 4;
                _formulaY0 = BattleLcdLayout.ComboFormulaY0Row2; // 162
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

        /// <summary>スロット直上ポップ文字列を事前構築する。非アイテム要素で状態語が無ければ短い識別名を先頭結合する。</summary>
        private static string BuildDeltaPopText(in ComboStep st, int slotIdx)
        {
            string delta = string.IsNullOrEmpty(st.deltaText) ? "+0" : st.deltaText;
            if (slotIdx >= 0) return delta;

            // 大ダウン時は「ダウン×M」を「大ダウン×M」へ強調
            if (st.displayName == "大ダウン" && delta.StartsWith("ダウン", StringComparison.Ordinal))
                return "大" + delta;

            // 先頭が演算記号・数字でなければ既に状態語込み（例: 会心×2.0, 会心+0.4, ダウン×2.0）
            char head = delta[0];
            bool hasLeadingLabel = head != '+' && head != '-' && head != '×' && head != 'x' && head != 'X' && (head < '0' || head > '9');
            if (hasLeadingLabel) return delta;

            string raw = st.displayName;
            if (string.IsNullOrEmpty(raw)) return delta;

            string shortLbl;
            if (raw == "最終与ダメ補正") shortLbl = "最終補正";
            else if (raw == "与ダメ補正") shortLbl = "与ダメ";
            else if (raw == "非会心反動") shortLbl = "非会心";
            else if (raw == "端子倍率") shortLbl = "端子";
            else shortLbl = SafeClip(raw, 48);

            return shortLbl + delta;
        }

        private static KitSrc ResolveSwordIcon()
        {
            if (!_swordResolved)
            {
                _swordResolved = true;
                _swordSrc = Game2DKit.MonoIcon("sword");
                if (_swordSrc != null && _swordSrc.px != null && _swordSrc.w > 0 && _swordSrc.h > 0)
                {
                    int minX = _swordSrc.w, minY = _swordSrc.h, maxX = -1, maxY = -1;
                    for (int j = 0; j < _swordSrc.h; j++)
                    {
                        for (int i = 0; i < _swordSrc.w; i++)
                        {
                            if (_swordSrc.px[j * _swordSrc.w + i].a >= 128)
                            {
                                if (i < minX) minX = i;
                                if (i > maxX) maxX = i;
                                if (j < minY) minY = j;
                                if (j > maxY) maxY = j;
                            }
                        }
                    }
                    if (maxX >= minX && maxY >= minY)
                    {
                        _swordBx0 = minX;
                        _swordBy0 = minY;
                        _swordBw = maxX - minX + 1;
                        _swordBh = maxY - minY + 1;
                    }
                    else
                    {
                        _swordSrc = null;
                    }
                }
            }
            return _swordSrc;
        }

        // =====================================================================
        //  描画（BattleCanvas 480×270 へ 1 dot ずつ直接打つ・整数座標・最小 GC）
        // =====================================================================

        public void Draw(BattleCanvas c, float dark)
        {
            if (_state == DockState.Idle || c == null || dark <= 0.02f) return;
            _c = c;
            _dark = dark;

            bool hasItems = _slots.Count > 0;
            bool locked = _t >= _tLock - 1e-6f;
            float lockDt = _t - _tLock;
            float hitDt = _t - _tImpact;
            bool hitLanded = _impactFired || _t >= _tImpact - 1e-6f;

            // 1. 左上単一バッグ（解決フェーズ中のコンボ発動で実アイテムがある時のみパルス描画）
            if (hasItems)
            {
                DrawComboBag();
            }

            // 2. 青帯展開（多段継続時は幅を滑らかに切替）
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

            // 3. 着弾ベースのリアルタイム集計（対象スロット＋= [R] 同時ロール・段階蓄熱）
            int latestFired = -1;
            int addHits = 0, multHits = 0, totalHits = 0;
            float lastAddArr = -999f, lastMidArr = -999f, lastResArr = -999f;
            int lastAddIdx = 0, lastMidIdx = 0;

            float dispBase = _initialBase;
            float dispMultPct = 100f;
            float dispRes = _initialRes;

            bool inCalcWindow = _state == DockState.Hop || _state == DockState.LockHold || _state == DockState.ImpactHold;
            if (inCalcWindow)
            {
                for (int i = 0; i < _steps.Count; i++)
                {
                    var st = _steps[i];
                    if (_t >= st.hopStart - 1e-6f)
                        latestFired = i;

                    if (_t >= st.arriveTime - 1e-6f)
                    {
                        float ru = Clamp01((_t - st.arriveTime + 0.016f) / Mathf.Max(0.001f, st.rollDur + 0.016f));
                        float eu = EaseOutQuad(ru);
                        totalHits++;
                        lastResArr = st.arriveTime;
                        dispRes = ru >= 0.999f ? st.resAfter : (st.resBefore + (st.resAfter - st.resBefore) * eu);

                        if (st.op == ComboOp.AddBase)
                        {
                            addHits++;
                            lastAddArr = st.arriveTime;
                            lastAddIdx = i;
                            dispBase = ru >= 0.999f ? st.baseAfter : (st.baseBefore + (st.baseAfter - st.baseBefore) * eu);
                        }
                        else
                        {
                            multHits++;
                            lastMidArr = st.arriveTime;
                            lastMidIdx = i;
                            dispMultPct = ru >= 0.999f ? st.multPctAfter : (st.multPctBefore + (st.multPctAfter - st.multPctBefore) * eu);
                        }
                    }
                }
            }

            if (locked && inCalcWindow)
            {
                dispBase = _finalBase;
                dispMultPct = _hitMultPct;
                dispRes = _displayDmg;
                addHits = _addTotal;
                multHits = _multTotal;
                totalHits = _steps.Count;
            }

            // 4. 完全固定 3 スロット計算式（t=0〜t_return_start で 0px 移動）
            if (_state != DockState.Return && _state != DockState.HoldingOpen)
            {
                float dtLeft = lastAddArr > -100f ? (_t - lastAddArr) : 999f;
                float dtMid = lastMidArr > -100f ? (_t - lastMidArr) : 999f;
                float dtRes = lastResArr > -100f ? (_t - lastResArr) : 999f;
                DrawFormulaPlateV8(
                    Mathf.RoundToInt(dispBase),
                    Mathf.RoundToInt(dispMultPct),
                    Mathf.RoundToInt(dispRes),
                    dtLeft, dtMid, dtRes,
                    addHits, multHits, totalHits,
                    lastAddIdx, lastMidIdx,
                    lockDt, locked, hitDt, hitLanded);
            }

            // 5. アイコン群（展開弧・待機・指数波状ホップ・確定・回収弧）
            if (hasItems)
            {
                DrawSlots(latestFired, locked, lockDt, hitLanded);
            }

            // 6. 無遮蔽の直接粒子転送＆スロット直上のコンパクト増分ポップ（名前バー完全廃止）
            if ((_state == DockState.Hop || _state == DockState.LockHold) && _t >= _tHopStart - 1e-6f && _t < _tImpact)
            {
                DrawDirectParticles();
                DrawArrivalDeltaPops();
            }
        }

        private void DrawComboBag()
        {
            float pulse = 0f;
            int bounceY = 0;
            if (_state == DockState.Deploy && _deployDur > 0f)
            {
                float u = Clamp01(_t / _deployDur);
                pulse = 1f - 0.4f * u;
                // 左上端 (SafeY0=9) から上にはみ出さないよう下方向へ反動させる
                bounceY = u < 0.45f ? 2 : (u < 0.75f ? 1 : 0);
            }
            else if (_state == DockState.Return && _retDur > 0f)
            {
                float u = Clamp01((_t - _tReturnStart) / _retDur);
                pulse = 0.45f + 0.55f * u;
                bounceY = u > 0.78f ? 2 : (u > 0.60f ? 1 : 0);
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
            Plate(ix, iy, sz, sz, body, hi);

            Color32 icCol = pulse > 0.45f ? CGold2 : CBone;
            var uiBag = Game2DKit.UiIcon("bag");
            if (uiBag != null)
            {
                int ox = ix + (sz - uiBag.w) / 2;
                int oy = iy + (sz - uiBag.h) / 2;
                StampKitSrc(uiBag, ox, oy, uiBag.w, uiBag.h, pulse > 0.35f ? 1.15f : 1f, pulse > 0.45f ? 0.35f : 0f);
            }
            else
            {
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
            }

            if (pulse > 0.35f)
            {
                int phase = (int)(pulse * 10f);
                // 左上バッグの開けた内側 (右辺・下辺の射出/回収口) へ火花を配置
                DrawBagSpark(ix + sz + 3, iy + 4, (0 + phase) & 1);
                DrawBagSpark(ix + sz + 5, iy + 13, (1 + phase) & 1);
                DrawBagSpark(ix + 4, iy + sz + 3, (2 + phase) & 1);
                DrawBagSpark(ix + 15, iy + sz + 3, (3 + phase) & 1);
            }
        }

        private void DrawBagSpark(int x, int y, int parity)
        {
            x = Mathf.Clamp(x, 2, BattleCanvas.W - 4);
            y = Mathf.Clamp(y, 2, BattleCanvas.H - 4);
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
            PlateTint(x0, y0, w, h, CBandBg, bandHi);

            // Bayer 4×4 放射網点グラデーション (K5b 5×5 四隅スタッド＋影を回避)
            int innerX0 = x0 + 3, innerX1 = x0 + w - 3;
            int cornerL = x0 + 5, cornerR = x0 + w - 5;
            int cornerT = y0 + 5, cornerB = y0 + h - 5;
            float invHalf = 1f / Mathf.Max(1f, fullW * 0.5f);
            Col midCol = ToCol(CBandMid);
            for (int py = y0 + 3; py < y0 + h - 3; py++)
            {
                bool cornerRow = py < cornerT || py >= cornerB;
                int by = (py & 3) * 4;
                for (int px = innerX0; px < innerX1; px++)
                {
                    if (cornerRow && (px < cornerL || px >= cornerR)) continue;
                    float dist = Mathf.Abs(px - BattleLcdLayout.ComboBandCx) * invHalf;
                    float lvl = (1f - dist * 0.85f) * 9f;
                    if (lvl > BattleCanvas.Bayer[by + (px & 3)])
                        _c.Put(px, py, midCol);
                }
            }

            if (w > 12) Rect(x0 + 5, y0 + h - 4, w - 10, 1, CBandLine);

            // スロットくぼみ（展開幅内の K5b 5×5 角スタッド外に収まるスロットのみ描画）
            for (int i = 0; i < _slots.Count; i++)
            {
                var sl = _slots[i];
                int sx = sl.x - 1;
                int sy = sl.y - 1;
                if (sx >= x0 + 5 && sx + 22 <= x0 + w - 5 && sy >= y0 + 1 && sy + 22 <= y0 + h - 1)
                {
                    Rect(sx, sy, 22, 22, CSlotBg);
                    Frame1(sx, sy, 22, 22, CSlotRim);
                }
            }
        }

        private void DrawFormulaPlateV8(
            int baseInt,
            int multPctInt,
            int resInt,
            float dtLeft,
            float dtMid,
            float dtRes,
            int addHits,
            int multHits,
            int totalHits,
            int leftIdx,
            int midIdx,
            float lockDt,
            bool locked,
            float hitDt,
            bool hitLanded)
        {
            int x0 = _formX0;
            int y0 = _formulaY0;
            int pw = _formPw;
            const int ph = BattleLcdLayout.ComboFormulaH;
            const int sh = BattleLcdLayout.ComboFormSlotH;
            int slotY = y0 + 3;
            int tyRest = y0 + 6;

            bool leftAct = !locked && dtLeft >= 0f && dtLeft < 0.12f;
            bool midAct = !locked && dtMid >= 0f && dtMid < 0.12f;
            bool resAct = !locked && dtRes >= 0f && dtRes < 0.12f;

            float heatL = Clamp01(addHits / (float)Mathf.Max(2, _addTotal));
            float heatM = Clamp01(multHits / (float)Mathf.Max(2, _multTotal));
            float heatR = Clamp01(totalHits / (float)Mathf.Max(1, _steps.Count));

            // ── 外枠（t=0..t_return_start で 0px 移動・0px 拡縮） ──
            if (locked)
            {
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
                    PlateTint(x0, y0, pw, ph, plateBg, plateHi);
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
                    PlateTint(x0, y0, pw, ph, plateBg, plateHi);
                }
            }
            else
            {
                Color32 outerHi;
                if (midAct && dtMid < 0.055f)
                    outerHi = dtMid < 0.024f ? CGold2 : CGold;
                else if (leftAct && dtLeft < 0.055f)
                    outerHi = dtLeft < 0.024f ? new Color32(160, 240, 255, 255) : new Color32(112, 210, 244, 255);
                else
                    outerHi = LerpCol(CFormHi, new Color32(190, 168, 120, 255), heatR * 0.75f);
                PlateTint(x0, y0, pw, ph, CFormBg, outerHi);
            }

            // ── スロット 1: [剣 N]（Kenney (34,6) 10×10 タイト剣＋1px暗影＋右詰め基礎整数） ──
            int lx = _formLx, lw = _formWLeft;
            Color32 lBg, lRim, lNum, lSword;
            bool lBold = false;
            int dyL = 0;

            if (locked)
            {
                if (!hitLanded)
                {
                    lBg = lockDt < 0.045f ? new Color32(52, 40, 22, 255) : new Color32(40, 31, 18, 255);
                    lRim = lockDt < 0.055f ? CGold2 : CGold;
                    lNum = lockDt < 0.045f ? CWhite : CCream;
                    lSword = lockDt < 0.045f ? CWhite : CGold2;
                }
                else
                {
                    lBg = new Color32(38, 30, 20, 255);
                    lRim = (hitDt < 0.22f && ((int)(hitDt / 0.045f) & 1) == 0) ? CGold : CAmber;
                    lNum = CBone;
                    lSword = hitDt < 0.045f ? CWhite : CBone;
                }
            }
            else if (leftAct)
            {
                if (dtLeft < 0.024f)
                {
                    lBg = LerpCol(new Color32(58, 114, 144, 255), new Color32(82, 152, 184, 255), heatL);
                    lRim = CWhite; lNum = CWhite; lSword = CWhite;
                    lBold = true;
                    dyL = -1;
                }
                else if (dtLeft < 0.060f)
                {
                    lBg = LerpCol(new Color32(32, 70, 96, 255), new Color32(48, 100, 130, 255), heatL);
                    lRim = new Color32(146, 236, 255, 255);
                    lNum = new Color32(228, 252, 255, 255);
                    lSword = new Color32(224, 250, 255, 255);
                    dyL = dtLeft < 0.042f ? -1 : 0;
                }
                else
                {
                    lBg = LerpCol(new Color32(24, 42, 60, 255), new Color32(34, 66, 90, 255), heatL);
                    lRim = LerpCol(new Color32(104, 172, 206, 255), new Color32(136, 224, 248, 255), heatL);
                    lNum = CCream;
                    lSword = CCream;
                }
            }
            else
            {
                lBg = LerpCol(new Color32(22, 26, 36, 255), new Color32(26, 54, 76, 255), heatL);
                lRim = LerpCol(new Color32(76, 94, 120, 255), new Color32(116, 204, 236, 255), heatL);
                lNum = heatL < 0.5f ? CBone : new Color32(234, 248, 255, 255);
                lSword = LerpCol(new Color32(216, 228, 240, 255), new Color32(210, 246, 255, 255), heatL);
            }

            if (leftAct && dtLeft < 0.055f)
                Frame1(lx - 1, slotY - 1, lw + 2, sh + 2, CAddADelta, dtLeft < 0.026f ? 0.85f : 0.45f);
            Rect(lx, slotY, lw, sh, lBg);
            if (!locked && addHits > 0)
                Rect(lx + 1, slotY + sh - 2, Mathf.Max(2, Mathf.RoundToInt((lw - 2) * heatL)), 1, CAddADelta);
            Frame1(lx, slotY, lw, sh, lRim);

            DrawSwordIcon(lx + 4, slotY, sh, lSword);

            string bStr = GetCachedBase(baseInt, out int bW);
            int bx = lx + lw - 4 - bW;
            Txt(bStr, bx, tyRest + dyL, lNum, lBold);

            if (leftAct && dtLeft < 0.060f)
            {
                int dist = 1 + Mathf.RoundToInt((dtLeft / 0.060f) * 5f);
                Color32 scol = dtLeft < 0.024f ? CWhite : CAddADelta;
                int par = leftIdx & 1;
                bool big = dtLeft < 0.032f;
                DrawMicroSpark(lx + lw / 2 - 5 - dist, slotY - dist, scol, big);
                DrawMicroSpark(lx + lw / 2 + 5 + dist, slotY - dist + par, scol, big);
                DrawMicroSpark(lx - dist, slotY + 4, scol, big);
            }

            // ── 演算子 × ──
            Color32 opCol = (midAct && dtMid < 0.024f) ? CWhite
                          : ((locked || (midAct && dtMid < 0.06f)) ? CGold2 : CAmber);
            Txt("×", _formOx + 4, tyRest, opCol, false);

            // ── スロット 2: [M%]（整数パーセント表記・中央揃え） ──
            int rx = _formRx, rw = _formWRight;
            Color32 mBg, mRim, mNum;
            bool mBold = false;
            int dyM = 0;

            if (locked)
            {
                if (!hitLanded)
                {
                    mBg = lockDt < 0.045f ? new Color32(78, 52, 14, 255) : new Color32(54, 36, 14, 255);
                    mRim = lockDt < 0.065f ? CGold2 : CGold;
                    mNum = lockDt < 0.035f ? CCream : CGold2;
                }
                else
                {
                    mBg = new Color32(50, 34, 14, 255);
                    mRim = (hitDt < 0.22f && ((int)(hitDt / 0.045f) & 1) == 0) ? CGold2 : CGold;
                    mNum = CGold2;
                }
            }
            else if (midAct)
            {
                if (dtMid < 0.024f)
                {
                    mBg = LerpCol(new Color32(132, 86, 18, 255), new Color32(176, 102, 20, 255), heatM);
                    mRim = CWhite; mNum = CWhite;
                    mBold = true;
                    dyM = -1;
                }
                else if (dtMid < 0.060f)
                {
                    mBg = LerpCol(new Color32(84, 52, 14, 255), new Color32(122, 68, 16, 255), heatM);
                    mRim = CGold2; mNum = CGold2;
                    dyM = dtMid < 0.042f ? -1 : 0;
                }
                else
                {
                    mBg = LerpCol(new Color32(48, 34, 14, 255), new Color32(74, 46, 14, 255), heatM);
                    mRim = LerpCol(CAmber, CHeavy, heatM);
                    mNum = CGold2;
                }
            }
            else
            {
                if (multPctInt <= 100)
                {
                    mBg = new Color32(26, 22, 18, 255);
                    mRim = new Color32(102, 86, 56, 255);
                    mNum = new Color32(204, 188, 146, 255);
                }
                else
                {
                    mBg = LerpCol(new Color32(36, 28, 16, 255), new Color32(68, 42, 14, 255), heatM);
                    mRim = LerpCol(new Color32(156, 118, 52, 255), new Color32(255, 196, 78, 255), heatM);
                    mNum = LerpCol(CGold, CGold2, heatM);
                }
            }

            if (midAct && dtMid < 0.060f)
                Frame1(rx - 1, slotY - 1, rw + 2, sh + 2, CGold2, dtMid < 0.026f ? 0.92f : 0.48f);
            Rect(rx, slotY, rw, sh, mBg);
            if (!locked && multHits > 0)
                Rect(rx + 1, slotY + sh - 2, Mathf.Max(2, Mathf.RoundToInt((rw - 2) * heatM)), 1, heatM > 0.6f ? CHeavy : CGold2);
            Frame1(rx, slotY, rw, sh, mRim);

            string mStr = GetCachedMultPct(multPctInt, out int mW);
            int mx = rx + (rw - mW) / 2;
            Txt(mStr, mx, tyRest + dyM, mNum, mBold);

            if (midAct && dtMid < 0.060f)
            {
                int dist = 1 + Mathf.RoundToInt((dtMid / 0.060f) * 5f);
                Color32 scol = dtMid < 0.024f ? CWhite : CGold2;
                int par = midIdx & 1;
                bool big = dtMid < 0.032f;
                DrawMicroSpark(rx + rw / 2 - 4 - dist, slotY - dist + par, scol, big);
                DrawMicroSpark(rx + rw / 2 + 4 + dist, slotY - dist, scol, big);
            }

            // ── 任意の敵防御・軽減ブロック: [-防K] / [-減K]（t=0 から幅確保・ホップ中暗め→確定時 CMitRed 点灯） ──
            if (_mitStr != null)
            {
                Color32 mitCol = locked
                    ? ((!hitLanded && lockDt < 0.045f) ? CMitFlash : CMitRed)
                    : CMitDim;
                Txt(_mitStr, _formMitX, tyRest, mitCol, false);
            }

            // ── 演算子 = ──
            Color32 eqCol = (resAct && dtRes < 0.024f) ? CWhite
                          : ((locked || resAct) ? CGold2 : CBoneSoft);
            Txt("=", _formEqx + 3, tyRest, eqCol, false);

            // ── スロット 3: = [R]（右詰め整数・毎着弾同時ロール・段階蓄熱・確定時白金点灯） ──
            int tx = _formResx, tw = _formWRes;
            Color32 rBg, rRim, rNum;
            bool rBold = false;
            int dyR = 0;

            if (locked)
            {
                if (!hitLanded)
                {
                    rBg = lockDt < 0.045f ? new Color32(118, 76, 18, 255) : new Color32(76, 48, 14, 255);
                    rRim = lockDt < 0.040f ? CWhite : CGold2;
                    rNum = lockDt < 0.045f ? CWhite : CGold2;
                    rBold = true;
                    dyR = lockDt < 0.045f ? -1 : 0;
                }
                else
                {
                    rBg = hitDt < 0.05f ? new Color32(68, 42, 14, 255) : new Color32(48, 32, 14, 255);
                    rRim = hitDt < 0.045f ? CWhite : ((hitDt < 0.22f && ((int)(hitDt / 0.045f) & 1) == 0) ? CGold2 : CGold);
                    rNum = hitDt < 0.045f ? CWhite : new Color32(255, 224, 128, 255);
                    rBold = true;
                }
            }
            else if (resAct)
            {
                if (dtRes < 0.024f)
                {
                    rBg = LerpCol(new Color32(72, 66, 46, 255), new Color32(138, 86, 20, 255), heatR);
                    rRim = CWhite; rNum = CWhite;
                    rBold = true;
                    dyR = -1;
                }
                else if (dtRes < 0.060f)
                {
                    rBg = LerpCol(new Color32(48, 44, 34, 255), new Color32(92, 58, 16, 255), heatR);
                    rRim = LerpCol(CCream, CGold2, heatR);
                    rNum = LerpCol(CCream, CGold2, heatR);
                    dyR = dtRes < 0.042f ? -1 : 0;
                }
                else
                {
                    rBg = LerpCol(new Color32(30, 28, 32, 255), new Color32(62, 40, 16, 255), heatR);
                    rRim = LerpCol(new Color32(136, 126, 98, 255), CGold, heatR);
                    rNum = LerpCol(CBone, CGold2, heatR);
                }
            }
            else
            {
                if (totalHits == 0)
                {
                    rBg = new Color32(24, 22, 28, 255);
                    rRim = new Color32(88, 84, 96, 255);
                    rNum = CBoneSoft;
                }
                else
                {
                    rBg = LerpCol(new Color32(32, 28, 28, 255), new Color32(58, 38, 16, 255), heatR);
                    rRim = LerpCol(new Color32(128, 114, 82, 255), CGold, heatR);
                    rNum = LerpCol(CCream, CGold2, heatR);
                }
            }

            if ((resAct && dtRes < 0.055f) || (locked && !hitLanded))
                Frame1(tx - 1, slotY - 1, tw + 2, sh + 2, CGold2, (locked || dtRes < 0.026f) ? 0.92f : 0.50f);
            Rect(tx, slotY, tw, sh, rBg);
            if (!locked && totalHits > 0)
                Rect(tx + 1, slotY + sh - 2, Mathf.Max(2, Mathf.RoundToInt((tw - 2) * heatR)), 1, heatR > 0.4f ? CGold2 : CCream);
            Frame1(tx, slotY, tw, sh, rRim);

            string rStr = GetCachedRes(resInt, out int rW);
            int rxNum = tx + tw - 5 - rW;
            Txt(rStr, rxNum, tyRest + dyR, rNum, rBold);

            // 確定溜め中の角 4 方向グレア（枠サイズ変更なし・0..95ms）
            if (locked && !hitLanded && lockDt >= 0f && lockDt < 0.095f)
            {
                int armMain = lockDt < 0.045f ? 3 : (lockDt < 0.075f ? 2 : 1);
                int armSub = Mathf.Max(1, armMain - 1);
                Glint(x0 + pw - 2, y0 + 1, armMain, CWhite, CGold2);
                Glint(x0 + 1, y0 + ph - 2, armSub, CWhite, CGold2);
                Glint(tx + tw - 2, slotY + 1, armSub, CWhite, CGold2);
            }
        }

        private void DrawSwordIcon(int x, int slotY, int slotH, Color32 col)
        {
            var sword = ResolveSwordIcon();
            Col cEdge = ToCol(CEdge);
            Col cMain = ToCol(col);

            if (sword != null && _swordBw > 0 && _swordBh > 0)
            {
                int oy = slotY + (slotH - _swordBh) / 2;
                int w = sword.w;
                var px = sword.px;
                // 1px 暗影 (+1, +1)
                for (int j = 0; j < _swordBh; j++)
                {
                    int rowOff = (_swordBy0 + j) * w + _swordBx0;
                    for (int i = 0; i < _swordBw; i++)
                        if (px[rowOff + i].a >= 128) _c.Put(x + i + 1, oy + j + 1, cEdge);
                }
                // 本体
                for (int j = 0; j < _swordBh; j++)
                {
                    int rowOff = (_swordBy0 + j) * w + _swordBx0;
                    for (int i = 0; i < _swordBw; i++)
                        if (px[rowOff + i].a >= 128) _c.Put(x + i, oy + j, cMain);
                }
                return;
            }

            // Resources 未読込時フォールバック（同一 10×10 剣マスク＋1px暗影）
            int fy = slotY + (slotH - 10) / 2;
            for (int j = 0; j < 10; j++)
            {
                ushort bits = SwordFallbackMask[j];
                for (int i = 0; i < 10; i++)
                    if (((bits >> (9 - i)) & 1) != 0) _c.Put(x + i + 1, fy + j + 1, cEdge);
            }
            for (int j = 0; j < 10; j++)
            {
                ushort bits = SwordFallbackMask[j];
                for (int i = 0; i < 10; i++)
                    if (((bits >> (9 - i)) & 1) != 0) _c.Put(x + i, fy + j, cMain);
            }
        }

        private void DrawMicroSpark(int px, int py, Color32 col, bool big)
        {
            if (big) Rect(px, py, 2, 2, col);
            else Px(px, py, col);
        }

        private void DrawDirectParticles()
        {
            for (int i = 0; i < _steps.Count; i++)
            {
                var st = _steps[i];
                float t0 = st.hopStart;
                float t1 = st.arriveTime;

                if (st.slotIndex < 0)
                {
                    // 非アイテムステップ（会心・ダウン・脆弱・決死等）: 着弾瞬間の 2F グリント
                    float dtNon = _t - t1;
                    if (dtNon >= 0f && dtNon <= 0.042f)
                    {
                        bool isAdd = st.op == ComboOp.AddBase;
                        int gx = isAdd ? (_formLx + _formWLeft / 2) : (_formRx + _formWRight / 2);
                        int gy = _formulaY0 + 3;
                        int arm = dtNon < 0.020f ? 4 : 2;
                        Glint(gx, gy, arm, CWhite, st.deltaCol);
                    }
                    continue;
                }

                if (_t < t0 - 1e-6f || _t > t1 + 0.042f) continue;

                // 発射グリント（アイコン上端）
                if (_t - t0 < 0.028f)
                {
                    Glint(Mathf.RoundToInt(st.p0x), Mathf.RoundToInt(st.p0y - 2f), 3, CWhite, st.deltaCol);
                }

                if (_t <= t1 + 1e-6f)
                {
                    float u = Clamp01((_t - t0) / Mathf.Max(0.01f, t1 - t0));
                    float eu = EaseInQuad(u) * 0.35f + u * 0.65f;

                    // 10 点暗縁付き粒子尾引き
                    for (int s = 10; s >= 1; s--)
                    {
                        float tu = eu - s * 0.042f;
                        if (tu < 0f) continue;
                        QuadBezier(st.p0x, st.p0y, st.p1x, st.p1y, st.p2x, st.p2y, tu, out float tx, out float ty);
                        int ix = Mathf.RoundToInt(tx);
                        int iy = Mathf.RoundToInt(ty);
                        if (s <= 3)
                        {
                            Rect(ix - 2, iy - 2, 5, 5, CEdge, 0.80f);
                            Rect(ix - 1, iy - 1, 3, 3, st.deltaCol);
                            if (s == 1) Px(ix, iy, CWhite);
                        }
                        else if (s <= 7)
                        {
                            Rect(ix - 1, iy - 1, 4, 4, CEdge, 0.68f);
                            Rect(ix, iy, 2, 2, st.glowCol);
                        }
                        else
                        {
                            Rect(ix - 1, iy - 1, 3, 3, CEdge, 0.45f);
                            Px(ix, iy, st.glowCol);
                        }
                    }

                    // 5×5 白芯ダイヤ粒子ヘッド（暗縁取り）
                    QuadBezier(st.p0x, st.p0y, st.p1x, st.p1y, st.p2x, st.p2y, eu, out float ox, out float oy);
                    int hx = Mathf.RoundToInt(ox);
                    int hy = Mathf.RoundToInt(oy);
                    Rect(hx - 3, hy - 1, 7, 3, CEdge, 0.90f);
                    Rect(hx - 1, hy - 3, 3, 7, CEdge, 0.90f);
                    Rect(hx - 2, hy - 2, 5, 5, CEdge, 0.90f);
                    Rect(hx - 2, hy, 5, 1, st.deltaCol);
                    Rect(hx, hy - 2, 1, 5, st.deltaCol);
                    Rect(hx - 1, hy - 1, 3, 3, CWhite);
                }
                else
                {
                    // 着弾グリント（スロット底面アンカー）
                    float dtArr = _t - t1;
                    int arm = dtArr < 0.020f ? 4 : 2;
                    Glint(Mathf.RoundToInt(st.p2x), Mathf.RoundToInt(st.p2y), arm, CWhite, st.deltaCol);
                }
            }
        }

        private void DrawArrivalDeltaPops()
        {
            int latestAdd = -1;
            int latestMult = -1;
            for (int i = 0; i < _steps.Count; i++)
            {
                if (_t >= _steps[i].arriveTime - 0.010f)
                {
                    if (_steps[i].op == ComboOp.AddBase) latestAdd = i;
                    else latestMult = i;
                }
            }

            float baseLife = _steps.Count <= 5 ? 0.16f : 0.11f;

            bool showAdd = false;
            float dtAdd = 0f, lifeAdd = baseLife;
            int txAdd = 0, wAdd = 0;
            if (latestAdd >= 0)
            {
                var sa = _steps[latestAdd];
                lifeAdd = sa.slotIndex < 0 ? Mathf.Max(baseLife, 0.16f) : baseLife;
                dtAdd = _t - sa.arriveTime;
                if (dtAdd <= lifeAdd)
                {
                    showAdd = true;
                    wAdd = sa.popW;
                    int cx = _formLx + _formWLeft / 2;
                    txAdd = ClampPopX(cx - wAdd / 2, wAdd);
                }
            }

            bool showMult = false;
            float dtMult = 0f, lifeMult = baseLife;
            int txMult = 0, wMult = 0;
            if (latestMult >= 0)
            {
                var sm = _steps[latestMult];
                lifeMult = sm.slotIndex < 0 ? Mathf.Max(baseLife, 0.16f) : baseLife;
                dtMult = _t - sm.arriveTime;
                if (dtMult <= lifeMult)
                {
                    showMult = true;
                    wMult = sm.popW;
                    int cx = _formRx + _formWRight / 2;
                    txMult = ClampPopX(cx - wMult / 2, wMult);
                }
            }

            // 左右同時表示時の水平重複防止
            if (showAdd && showMult)
            {
                int overlap = (txAdd + wAdd + 4) - txMult;
                if (overlap > 0)
                {
                    int shiftL = overlap / 2;
                    int shiftR = overlap - shiftL;
                    txAdd = ClampPopX(txAdd - shiftL, wAdd);
                    txMult = ClampPopX(txMult + shiftR, wMult);
                    if (txAdd + wAdd + 2 > txMult)
                        txAdd = ClampPopX(txMult - wAdd - 2, wAdd);
                }
            }

            if (showAdd)
            {
                var sa = _steps[latestAdd];
                DrawSingleDeltaPop(in sa, txAdd, dtAdd, lifeAdd);
            }
            if (showMult)
            {
                var sm = _steps[latestMult];
                DrawSingleDeltaPop(in sm, txMult, dtMult, lifeMult);
            }
        }

        private void DrawSingleDeltaPop(in StepEntry st, int tx, float dt, float life)
        {
            int ty;
            Color32 col;
            if (dt < 0.024f)
            {
                ty = _formulaY0 - 13;
                col = CWhite;
            }
            else if (dt < 0.080f)
            {
                ty = _formulaY0 - 16;
                col = st.deltaCol;
            }
            else
            {
                ty = _formulaY0 - 17;
                col = LerpCol(st.deltaCol, CBoneSoft, (dt - 0.080f) / Mathf.Max(0.01f, life - 0.080f));
            }
            Txt(st.popText, tx, ty, col, true);
        }

        private static int ClampPopX(int x, int w)
        {
            int minX = 106;
            int maxX = 414 - w;
            if (maxX < minX)
            {
                minX = BattleLcdLayout.SafeX0;
                maxX = Mathf.Max(minX, BattleLcdLayout.SafeX1 - w);
            }
            return Mathf.Clamp(x, minX, maxX);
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
                    DrawSingleSlot(i, srcX, srcY, trailSteps, activeSlot, locked, lockDt, hitLanded);
                }
            }
        }

        private void DrawSingleSlot(
            int slotIdx,
            int srcX,
            int srcY,
            int trailSteps,
            int activeSlot,
            bool locked,
            float lockDt,
            bool hitLanded)
        {
            var sl = _slots[slotIdx];
            int destX = sl.x;
            int destY = sl.y;
            float distFrac = Clamp01((destX - srcX) / 340f);
            float rowDrop = (_rows == 2 && sl.row == 0) ? 6f : 0f;

            if (_state == DockState.Deploy && _deployDur > 0f)
            {
                float maxStag = Mathf.Min(0.055f, _deployDur * 0.42f);
                float rowStag = (_rows == 2 && sl.row == 1) ? 0.012f : 0f;
                float stagger = (1f - distFrac) * (maxStag - rowStag) + rowStag;
                float u = Clamp01((_t - stagger) / Mathf.Max(0.035f, _deployDur - stagger));
                float eu = EaseOutQuad(u);
                // 左上バッグ (17,10) → 左辺沿いに急降下して敵中央と HP 板を避け、青帯へ滑り込む 2 次ベジェ弧
                float ctrlX = Mathf.Lerp(srcX + 6f, destX - 40f, 0.20f);
                float ctrlY = Mathf.Max(destY + 8f + rowDrop, 185f);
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
                // 青帯 → 左辺沿いの滑らかな弧で敵中央・HP 板を回避して左上バッグ (17,10) へ回収
                float ctrlX = Mathf.Lerp(srcX + 4f, destX - 44f, 0.18f);
                float ctrlY = Mathf.Max(destY + 8f + rowDrop, 185f);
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
        //  直前描画整数キャッシュ（Draw 中 GC 最小化）
        // =====================================================================

        private string GetCachedBase(int val, out int width)
        {
            if (val != _cachedBaseInt)
            {
                _cachedBaseInt = val;
                _cachedBaseStr = val.ToString(CultureInfo.InvariantCulture);
                _cachedBaseW = SafeTextWidth(_cachedBaseStr);
            }
            width = _cachedBaseW;
            return _cachedBaseStr;
        }

        private string GetCachedMultPct(int pct, out int width)
        {
            if (pct != _cachedMultPctInt)
            {
                _cachedMultPctInt = pct;
                _cachedMultPctStr = pct.ToString(CultureInfo.InvariantCulture) + "%";
                _cachedMultPctW = SafeTextWidth(_cachedMultPctStr);
            }
            width = _cachedMultPctW;
            return _cachedMultPctStr;
        }

        private string GetCachedRes(int val, out int width)
        {
            if (val != _cachedResInt)
            {
                _cachedResInt = val;
                _cachedResStr = val.ToString(CultureInfo.InvariantCulture);
                _cachedResW = SafeTextWidth(_cachedResStr);
            }
            width = _cachedResW;
            return _cachedResStr;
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

        /// <summary>板: K5b 1×1 dot 枠 (Kenney #009) + 1px 黒影縁 + 面 (hi からアンティーク真鍮/金ティント変換)。</summary>
        private void Plate(int x, int y, int w, int h, Color32 body, Color32 hi)
            => PlateTint(x, y, w, h, body, Game2DKit.K5bTintFromHi(hi));

        /// <summary>板: K5b 1×1 dot 枠を任意の直接色 tint (青帯・シアン/金/白フラッシュ等) でゼロ確保描画する。</summary>
        private void PlateTint(int x, int y, int w, int h, Color32 body, Color32 tint)
        {
            if (w <= 2 || h <= 2) return;
            var mask = Game2DKit.K5bMask1x;
            Col cEdge = ToCol(CEdge), cBody = ToCol(body), cTint = ToCol(tint);
            if (mask == null || w < 16 || h < 16)
            {
                _c.Rect(x, y, w, h, cEdge);
                _c.Rect(x + 1, y + 1, w - 2, h - 2, cBody);
                if (w >= 4 && h >= 4)
                {
                    _c.Rect(x + 1, y + 1, w - 2, 1, cTint);
                    _c.Rect(x + 1, y + h - 2, w - 2, 1, cTint);
                    _c.Rect(x + 1, y + 1, 1, h - 2, cTint);
                    _c.Rect(x + w - 2, y + 1, 1, h - 2, cTint);
                }
                return;
            }
            _c.Rect(x + 1, y + 1, w - 2, h - 2, cBody);
            for (int j = 0; j < h; j++)
            {
                for (int i = 0; i < w; i++)
                {
                    if (!Game2DKit.SampleK5b(mask, 24, 5, w, h, i, j)) continue;
                    _c.Put(x + i + 1, y + j, cEdge);
                    _c.Put(x + i, y + j + 1, cEdge);
                    _c.Put(x + i + 1, y + j + 1, cEdge);
                    _c.Put(x + i - 1, y + j, cEdge);
                    _c.Put(x + i, y + j - 1, cEdge);
                }
            }
            for (int j = 0; j < h; j++)
            {
                for (int i = 0; i < w; i++)
                {
                    if (Game2DKit.SampleK5b(mask, 24, 5, w, h, i, j))
                        _c.Put(x + i, y + j, cTint);
                }
            }
        }

        private void Txt(string s, int x, int y, Color32 col, bool outline)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (outline)
            {
                _txtEdgeCol = ToCol(CEdge);
                Game2DJpFont.Draw(_putTxtOutline, s, x, y);
            }
            _txtCol = ToCol(col);
            Game2DJpFont.Draw(_putTxtFill, s, x, y);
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
                    if (p.a < 8) continue;
                    float a = p.a >= 250 ? 1f : p.a / 255f;
                    float r = p.r * k; if (r > 255f) r = 255f;
                    float g = p.g * k; if (g > 255f) g = 255f;
                    float b = p.b * k; if (b > 255f) b = 255f;
                    if (hasFlash && p.a >= 250)
                    {
                        r += (255f - r) * flashWhite;
                        g += (248f - g) * flashWhite;
                        b += (226f - b) * flashWhite;
                    }
                    _c.PutRgb(x + i, y + j, r * _dark, g * _dark, b * _dark, a, false);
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

        private static Color32 LerpCol(Color32 c0, Color32 c1, float u)
        {
            u = Clamp01(u);
            return new Color32(
                (byte)Mathf.RoundToInt(c0.r + (c1.r - c0.r) * u),
                (byte)Mathf.RoundToInt(c0.g + (c1.g - c0.g) * u),
                (byte)Mathf.RoundToInt(c0.b + (c1.b - c0.b) * u),
                255);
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

        private static void PlaySfxOrFallback(string primary, string fallback, float vol, float pitch = 1f, float fbVol = -1f, float fbPitch = -1f)
        {
            if (GameHooks.BotDriving || Application.isBatchMode) return;
            Game2DSfx.PlayOrFallback(primary, fallback, vol, pitch, fbVol, fbPitch);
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
