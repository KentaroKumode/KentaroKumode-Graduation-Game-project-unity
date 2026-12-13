using System.Collections.Generic;
using System.Text.RegularExpressions;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 敵の詳細モーダル (3-1a v4・専用 <see cref="IModalCanvas"/>・460×226)。
    /// 戦闘中の敵の HP (液体ガラス管＋ヴェスカシアン被膜)・混乱 (ニキシー管)・基礎ステータス (攻撃幅/今T/防御/貫通/2体目)・
    /// パッシブ一覧・現在のバフ/デバフ一覧を 1 枚に統合表示し、選択・ホバー中の項目説明を下部詳細ペインに共有表示する。
    /// <para>開き方: Tab または液晶中央の敵範囲をクリック。 閉じる: Tab・Esc・右下の [ESC] 閉じるボタン。</para>
    /// </summary>
    public class Game2DEnemyPanel : MonoBehaviour
    {
        public Game2DModal modal;

        /// <summary>敵の絵の範囲 (GUI の dot)。 戦闘の演出の敵は中心 x 240・足元 y 204・100×120 (BattleMotion)。</summary>
        private static readonly RectInt EnemyArea = new RectInt(BattleHudLayout.Enemy.x, BattleHudLayout.Enemy.y, BattleHudLayout.Enemy.w, BattleHudLayout.Enemy.h);

        private const int PanelW = 460, PanelH = 226;

        private ScreenDef _def;
        private EnemyPanelCanvas _canvas;
        private Game2DBattleSim _sim;
        private Game2DScreen _screen;
        private int _hash;
        private float _nextPoll;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            var m = FindObjectOfType<Game2DModal>();
            if (m != null && m.GetComponent<Game2DEnemyPanel>() == null) m.gameObject.AddComponent<Game2DEnemyPanel>().modal = m;
        }

        /// <summary>現在このパネルが開いているか。</summary>
        public bool IsShown => modal != null && _def != null && modal.IsOpen && modal.Current == _def;

        private static bool InCombat()
        {
            var gm = GameManager.Instance;
            return gm != null && gm.CurrentPhase == GameManager.GamePhase.Combat && Game2DBattleSim.Active
                && CombatManager.Instance != null && CombatManager.Instance.CurrentEnemy != null;
        }

        private void Update()
        {
            if (modal == null) return;
            if (_def != null && !IsShown) _def = null;
            bool parry = Game2DParryOverlay.Active || CombatManager.Instance?.PendingDecision?.kind == TurnPauseKind.LethalParry;
            if (Application.isBatchMode || GameHooks.BotDriving || parry) { if (IsShown) Close(); return; }
            if (IsShown)
            {
                if (!InCombat() || Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
                if (Time.unscaledTime >= _nextPoll)
                {
                    _nextPoll = Time.unscaledTime + 0.2f;
                    int h = StateHash();
                    if (h != _hash)
                    {
                        _hash = h;
                        RefreshCanvas();
                        modal.Replace(_def);
                    }
                }
                return;
            }
            if (modal.IsOpen || Game2DModal.Active || !InCombat()) return;
            if (Game2DBattleLcd.PointerBusy) return;
            if (Input.GetKeyDown(KeyCode.Tab) || (Input.GetMouseButtonDown(0) && ClickedEnemy())) Open();
        }

        private bool ClickedEnemy()
        {
            if (_screen == null) _screen = FindObjectOfType<Game2DScreen>();
            if (_screen == null || !Game2DPointer.TryDot(_screen, out var d)) return false;
            return d.x >= EnemyArea.x && d.x < EnemyArea.xMax && d.y >= EnemyArea.y && d.y < EnemyArea.yMax;
        }

        /// <summary>PlayMode QA 等から敵詳細パネルを明示的に開く。</summary>
        public void QaOpen()
        {
            if (modal == null) modal = FindObjectOfType<Game2DModal>();
            if (modal != null && InCombat()) Open();
        }

        private void Open()
        {
            EnsureCanvas();
            _canvas.ResetTransient();
            _hash = StateHash();
            RefreshCanvas();
            _def = Build();
            modal.Open(_def);
        }

        private void Close()
        {
            if (IsShown) modal.Close();
            _def = null;
        }

        private void EnsureCanvas()
        {
            if (_canvas == null) _canvas = new EnemyPanelCanvas(Close);
        }

        private void RefreshCanvas()
        {
            EnsureCanvas();
            _canvas.UpdateSnapshot(CombatManager.Instance, Sim, Ctx);
        }

        private Game2DBattleSim Sim { get { if (_sim == null) _sim = FindObjectOfType<Game2DBattleSim>(); return _sim; } }

        private static CombatContext Ctx => PassiveSkillManager.Instance?.Context;

        private int StateHash()
        {
            var cm = CombatManager.Instance;
            var s = Sim;
            var ctx = Ctx;
            var e = s != null ? s.DisplayedEnemy : cm?.CurrentEnemy;
            int ehp = s != null ? s.DisplayedEnemyHp : (cm != null ? cm.EnemyHP : 0);
            int emax = s != null ? s.DisplayedEnemyMaxHp : (cm != null ? cm.EnemyMaxHP : 0);
            unchecked
            {
                int h = e != null && !string.IsNullOrEmpty(e.id) ? e.id.GetHashCode() : 0;
                h = h * 31 + ehp;
                h = h * 31 + emax;
                h = h * 31 + (cm != null ? cm.SecondaryEnemyHP : 0);
                h = h * 31 + (cm != null && cm.SecondaryEnemy != null && !string.IsNullOrEmpty(cm.SecondaryEnemy.id) ? cm.SecondaryEnemy.id.GetHashCode() : 0);
                h = h * 31 + (cm != null && cm.VescaClockActive ? 1 : 0);
                h = h * 31 + (BossDown.ActiveNow ? 1 : 0) + (BossDown.TakenMulNow ? 2 : 0) + Mathf.RoundToInt(BossDown.MulNow * 100f) * 7;
                if (ctx != null)
                {
                    h = h * 31 + ctx.enemyDefense;
                    h = h * 31 + ctx.enemyArmorPen;
                    h = h * 31 + ctx.EnemyPoison;
                    h = h * 31 + ctx.enemyBleedStacks;
                    h = h * 31 + ctx.vescaShield;
                    h = h * 31 + Mathf.RoundToInt(ctx.vescaShieldReflectRate * 100f);
                    h = h * 31 + (ctx.enemyVulnerabilityArmed ? 1 : 0);
                    h = h * 31 + Mathf.RoundToInt(ctx.enemyVulnerabilityMultiplier * 1000f);
                    h = h * 31 + Mathf.RoundToInt(ctx.enemyDamageTakenMultiplier * 100f);
                    h = h * 31 + (ctx.halveFirstEnemyAttack ? 1 : 0);
                    h = h * 31 + ctx.enemyPassivesDisabledTurns;
                    h = h * 31 + Mathf.RoundToInt(ctx.enemyDodgeChance * 1000f);
                    h = h * 31 + ctx.enemyDodgeCooldown;
                    h = h * 31 + (ctx.vescaHalvesDamageThisTurn ? 1 : 0);
                    h = h * 31 + (ctx.enemyAttackIgnoresGuard ? 1 : 0);
                    h = h * 31 + (ctx.enemyRecurrentTruth ? 1 : 0);
                }
                if (s != null)
                {
                    h = h * 31 + s.turn;
                    h = h * 31 + s.eatk;
                    h = h * 31 + s.Stage;
                    h = h * 31 + s.NextStageIn;
                    h = h * 31 + s.guardIn;
                    h = h * 31 + s.heavyIn;
                    h = h * 31 + (int)s.phase;
                    h = h * 31 + s.downGauge;
                    h = h * 31 + s.downGaugeMax;
                    h = h * 31 + s.enemyShieldMax;
                    h = h * 31 + s.downPending + (s.down ? 7 : 0) + (s.downWeak ? 29 : 0) + (s.charging ? 3 : 0) + s.burst * 17 + s.downBroken * 13;
                }
                return h;
            }
        }

        private static string AttackRange(EnemyData e)
        {
            if (e.UsesAttackRoll) return e.attackRollMin + "〜" + e.attackRollMax;
            return e.EffectiveRollCount + " 個 × 1〜" + e.EffectiveRollMax;
        }

        private static string NormalizePassiveDesc(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return Regex.Replace(s, "確定ダメ(?!ージ)", "確定ダメージ");
        }

        private ScreenDef Build()
        {
            EnsureCanvas();
            return new ScreenDef
            {
                id = "enemy_panel",
                jp = true,
                w = PanelW,
                h = PanelH,
                plate = true,
                bare = true,
                canvas = _canvas,
            };
        }

        // =====================================================================
        //  専用キャンバス (460×226 v4 レイアウト)
        // =====================================================================

        private sealed class EnemyPanelCanvas : IModalCanvas
        {
            private const int VisiblePassives = 4;
            private const int PassiveRowH = 15;
            private const int PassiveListX = 8, PassiveListY = 69, PassiveListW = 184, PassiveListH = 81;
            private const int StatusPaneX = 198, StatusPaneY = 69, StatusPaneW = 254, StatusPaneH = 81;
            private const int DetailX = 8, DetailY = 154, DetailW = 444, DetailH = 44;
            private static readonly RectInt CloseBtnRect = new RectInt(372, 202, 80, 19);
            private static readonly RectInt PassiveAreaRect = new RectInt(PassiveListX, PassiveListY, PassiveListW, PassiveListH);
            private static readonly RectInt DetailAreaRect = new RectInt(DetailX, DetailY, DetailW, DetailH);

            // 激化 5×5 ダイヤ灯火パレット (Game2DBattleLcd.DrawDiamondPip と厳密一致)
            private static readonly Color32 PipOffEdge = new Color32(42, 38, 44, 255),
                                            PipOffHi   = new Color32(88, 82, 90, 255),
                                            PipOffMid  = new Color32(66, 62, 68, 255);
            private static readonly Color32[] PipHi   = { new Color32(248, 232, 168, 255), new Color32(255, 230, 144, 255), new Color32(255, 222, 122, 255), new Color32(255, 212, 120, 255), new Color32(255, 252, 232, 255) };
            private static readonly Color32[] PipTop  = { new Color32(224, 196, 118, 255), new Color32(248, 182,  66, 255), new Color32(252, 152,  54, 255), new Color32(248,  94,  56, 255), new Color32(255, 138,  60, 255) };
            private static readonly Color32[] PipMid  = { new Color32(176, 146,  78, 255), new Color32(208, 128,  32, 255), new Color32(224,  94,  26, 255), new Color32(214,  38,  42, 255), new Color32(232,  38,  44, 255) };
            private static readonly Color32[] PipDark = { new Color32(108,  86,  44, 255), new Color32(136,  72,  18, 255), new Color32(152,  48,  16, 255), new Color32(140,  18,  28, 255), new Color32(150,  16,  30, 255) };

            // バッジ・状態チップ色
            private static readonly Color32 BossFill    = new Color32( 88,  18,  28, 255),
                                            BossRim     = new Color32(218,  66,  70, 255),
                                            BossTxt     = new Color32(255, 228, 222, 255),
                                            EliteFill   = new Color32( 64,  48,  22, 255),
                                            BuffLblCol  = new Color32(140, 212, 232, 255),
                                            DebuffLblCol = new Color32(228, 124, 114, 255),
                                            BuffChipBg  = new Color32( 20,  28,  34, 255),
                                            BuffChipRim = new Color32( 74, 132, 162, 255),
                                            DebChipBg   = new Color32( 34,  18,  20, 255),
                                            DebChipRim  = new Color32(156,  68,  68, 255),
                                            CyanBright  = new Color32(136, 234, 255, 255),
                                            CyanMid     = new Color32( 48, 146, 198, 255),
                                            CyanSpec    = new Color32(232, 252, 255, 255),
                                            VioletHi    = new Color32(224, 168, 252, 255),
                                            VioletMid   = new Color32(162,  88, 212, 255);

            // 4×5 鮮明 ESC ビットマップ
            private static readonly string[] EscE = { "1111", "1000", "1110", "1000", "1111" };
            private static readonly string[] EscS = { "0111", "1000", "0110", "0001", "1110" };
            private static readonly string[] EscC = { "0111", "1000", "1000", "1000", "0111" };

            private enum PixelIconKind
            {
                None,
                ShieldCyan,
                DefUpGold,
                Evade,
                HalfDmg,
                GuardPierce,
                Truth,
                VulnHeart,
                Dizzy,
                DmgTakenUp,
                AtkHalf,
                DefDown,
            }

            private sealed class PassiveEntry
            {
                public string key, name, title, desc;
            }

            private sealed class StatusChip
            {
                public string key, spriteName, label, title, desc;
                public PixelIconKind pxIcon;
                public bool isBuff;
                public Color32 labelCol;
            }

            private struct HitEntry
            {
                public RectInt rect;
                public int idx;
            }

            private readonly System.Action _onClose;
            private readonly List<PassiveEntry> _passives = new List<PassiveEntry>();
            private readonly List<StatusChip> _buffs = new List<StatusChip>();
            private readonly List<StatusChip> _debuffs = new List<StatusChip>();
            private readonly List<StatusChip> _allChips = new List<StatusChip>();
            private readonly List<HitEntry> _passiveHits = new List<HitEntry>(VisiblePassives);
            private readonly List<HitEntry> _chipHits = new List<HitEntry>(16);

            // スナップショット値
            private string _enemyName = "";
            private bool _isBoss, _isElite;
            private int _ehp, _emax = 1, _shield, _shieldMax;
            private bool _hasDown, _isDown;
            private int _downGauge, _downGaugeMax;
            private bool _hasSim, _hideEscalation;
            private int _turn, _stage, _nextStageIn;
            private string _atkRange = "";
            private bool _knownAtk;
            private int _eatk, _def, _baseDef, _pen;
            private string _secSummary;

            // 選択・スクロール・ホバー状態 (ライブ更新を跨いで安定保持)
            private string _selPassiveKey;
            private string _selChipKey;
            private bool _selectingChip;
            private int _selPassive;
            private int _selChip = -1;
            private int _passiveScroll;
            private int _detailScroll;
            private string _lastDetailKey;
            private int _lastDetailMaxScroll;

            private int _hoverPassive = -1;
            private int _hoverChip = -1;
            private bool _hoverClose;
            private bool _hoverPassivePane;
            private bool _hoverDetailPane;
            private Vector2 _lastPointer;
            private bool _hasLastPointer;

            public EnemyPanelCanvas(System.Action onClose)
            {
                _onClose = onClose;
            }

            public void ResetTransient()
            {
                _hoverPassive = -1;
                _hoverChip = -1;
                _hoverClose = false;
                _hoverPassivePane = false;
                _hoverDetailPane = false;
                _hasLastPointer = false;
                _detailScroll = 0;
            }

            public void UpdateSnapshot(CombatManager cm, Game2DBattleSim s, CombatContext ctx)
            {
                var e = (s != null ? s.DisplayedEnemy : null) ?? cm?.CurrentEnemy;
                if (e == null) return;

                _enemyName = string.IsNullOrEmpty(e.displayName) ? e.id : e.displayName;
                _isBoss = BossIds.IsBoss(e.id);
                _isElite = !_isBoss && e.elite;

                _ehp = s != null ? s.DisplayedEnemyHp : (cm != null ? cm.EnemyHP : 0);
                _emax = Mathf.Max(1, s != null ? s.DisplayedEnemyMaxHp : (cm != null ? cm.EnemyMaxHP : 1));
                _shield = ctx != null ? ctx.vescaShield : 0;
                _shieldMax = s != null ? Mathf.Max(s.enemyShieldMax, _shield) : _shield;

                _hasDown = s != null && s.downGaugeMax > 0;
                _downGauge = s != null ? s.downGauge : 0;
                _downGaugeMax = s != null ? s.downGaugeMax : 0;
                _isDown = s != null && s.down;

                _hasSim = s != null;
                _hideEscalation = RunSpec.Hides(RunSpec.HideEscalation);
                _turn = s != null ? s.turn : (ctx != null ? ctx.currentTurn : 1);
                _stage = s != null ? s.Stage : 0;
                _nextStageIn = s != null ? s.NextStageIn : -1;

                _atkRange = AttackRange(e);
                _knownAtk = s != null && s.phase != Game2DBattleSim.P.ERoll && s.phase != Game2DBattleSim.P.Won && s.phase != Game2DBattleSim.P.Lost;
                _eatk = s != null ? s.eatk : 0;
                _def = ctx != null ? ctx.enemyDefense : e.defense;
                _baseDef = e.defense;
                _pen = ctx != null ? ctx.enemyArmorPen : e.armorPen;

                var sec = cm?.SecondaryEnemy;
                if (sec != null && cm.SecondaryEnemyHP > 0)
                {
                    string secName = string.IsNullOrEmpty(sec.displayName) ? sec.id : sec.displayName;
                    _secSummary = "2体目 " + secName + " " + cm.SecondaryEnemyHP + "/" + sec.maxHP;
                }
                else _secSummary = null;

                // パッシブ一覧を再構築
                _passives.Clear();
                if (e.passiveSkills != null)
                {
                    for (int i = 0; i < e.passiveSkills.Count; i++)
                    {
                        var ps = e.passiveSkills[i];
                        if (ps == null || string.IsNullOrEmpty(ps.skillName)) continue;
                        _passives.Add(new PassiveEntry
                        {
                            key = "ps:" + ps.skillName + ":" + i,
                            name = ps.skillName,
                            title = "〈" + ps.skillName + "〉",
                            desc = NormalizePassiveDesc(BossParams.Describe(e.id, ps.description)) ?? "",
                        });
                    }
                }
                if (cm != null && cm.VescaClockActive)
                {
                    _passives.Add(new PassiveEntry
                    {
                        key = "vesca_clock",
                        name = VescaClock.Name,
                        title = "〈" + VescaClock.Name + "〉",
                        desc = NormalizePassiveDesc(VescaClock.Description) ?? "",
                    });
                }

                // 状態・バフ / デバフを動的収集
                _buffs.Clear();
                _debuffs.Clear();
                _allChips.Clear();

                int reflectPct = ctx != null ? Mathf.RoundToInt(ctx.vescaShieldReflectRate * 100f) : 0;

                // ── 強化 (Buffs) ──
                if (_shield > 0)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:shield",
                        pxIcon = PixelIconKind.ShieldCyan,
                        label = _shield.ToString(),
                        title = "シールド (" + _shield + ")",
                        desc = "HPの代わりにダメージを吸収するシールド。残量 " + _shield + "。",
                        isBuff = true,
                        labelCol = CyanBright,
                    });
                }
                if (_shield > 0 && reflectPct > 0)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:reflect",
                        spriteName = ctx.vescaShieldReflectRate > 1.5f ? "reflect_200" : "reflect_100",
                        label = reflectPct + "%",
                        title = "反射 (" + reflectPct + "%)",
                        desc = "シールドでダメージを吸収した時、吸収量の " + reflectPct + "% を反射する。",
                        isBuff = true,
                        labelCol = CyanBright,
                    });
                }
                if (_def > _baseDef)
                {
                    int delta = _def - _baseDef;
                    _buffs.Add(new StatusChip
                    {
                        key = "b:def_up",
                        pxIcon = PixelIconKind.DefUpGold,
                        label = "+" + delta,
                        title = "防御強化 (+" + delta + ")",
                        desc = "防御値が基礎値 (" + _baseDef + ") から +" + delta + " 上昇している。",
                        isBuff = true,
                        labelCol = Game2DKit.K5bAmberHi,
                    });
                }
                if (s != null && s.guardIn == 0)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:guard",
                        spriteName = "guard",
                        label = "構え",
                        title = "構え",
                        desc = "このターンは構えを取り、防御力が高まっている。",
                        isBuff = true,
                        labelCol = Game2DKit.Ivory,
                    });
                }
                if (s != null && s.charging)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:charge",
                        spriteName = "heavy",
                        label = "溜め",
                        title = "チャージ",
                        desc = "力を溜めている。このターンは攻撃せず、次のターンに大技を放つ。",
                        isBuff = true,
                        labelCol = Game2DKit.K5bAmberHi,
                    });
                }
                if (ctx != null && ctx.enemyDodgeChance > 0.001f && ctx.enemyDodgeCooldown <= 0)
                {
                    int pct = Mathf.RoundToInt(ctx.enemyDodgeChance * 100f);
                    _buffs.Add(new StatusChip
                    {
                        key = "b:dodge",
                        pxIcon = PixelIconKind.Evade,
                        label = pct + "%",
                        title = "回避 (" + pct + "%)",
                        desc = "一定確率で攻撃を回避する状態。",
                        isBuff = true,
                        labelCol = Game2DKit.Ivory,
                    });
                }
                if (ctx != null && ctx.vescaHalvesDamageThisTurn)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:half_dmg",
                        pxIcon = PixelIconKind.HalfDmg,
                        label = "半減",
                        title = "被ダメージ半減",
                        desc = "このターン、敵が受けるダメージが半減する。",
                        isBuff = true,
                        labelCol = CyanBright,
                    });
                }
                if (ctx != null && ctx.enemyAttackIgnoresGuard)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:pierce",
                        pxIcon = PixelIconKind.GuardPierce,
                        label = "貫通",
                        title = "ガード貫通",
                        desc = "このターンの敵の攻撃は防御による軽減を無視する。",
                        isBuff = true,
                        labelCol = Game2DKit.Red,
                    });
                }
                if (ctx != null && ctx.enemyRecurrentTruth && !BossDown.ActiveNow)
                {
                    _buffs.Add(new StatusChip
                    {
                        key = "b:truth",
                        pxIcon = PixelIconKind.Truth,
                        label = "真理",
                        title = "回帰性真理",
                        desc = "毒・出血の蓄積が毎ターン半減し、会心倍率-0.5・処刑と最大HP低下を無効化する。",
                        isBuff = true,
                        labelCol = Game2DKit.K5bAmberHi,
                    });
                }

                // ── 弱体 (Debuffs) ──
                int poison = ctx != null ? ctx.EnemyPoison : 0;
                int bleed = ctx != null ? ctx.enemyBleedStacks : 0;
                if (poison > 0)
                {
                    float pct = poison * (StatusRegistry.Defs.TryGetValue("poison", out var pdef) ? pdef.dotMaxHpPer10kPerStack : 100) / 100f;
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:poison",
                        spriteName = "poison",
                        label = poison.ToString(),
                        title = "毒 (" + poison + ")",
                        desc = "ターン開始時に最大HPの " + pct.ToString("0.##") + "% を軽減無視で与え、発動後に半減する。",
                        isBuff = false,
                        labelCol = Game2DKit.Green,
                    });
                }
                if (bleed > 0)
                {
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:bleed",
                        spriteName = "bleed",
                        label = bleed.ToString(),
                        title = "出血 (" + bleed + ")",
                        desc = "毎ターン終了時に出血ダメージを与え、スタックが減衰する。現在 " + bleed + " スタック。",
                        isBuff = false,
                        labelCol = Game2DKit.Red,
                    });
                }
                if (ctx != null && ctx.enemyVulnerabilityArmed && ctx.enemyVulnerabilityMultiplier > 0.001f)
                {
                    int pct = Mathf.RoundToInt(ctx.enemyVulnerabilityMultiplier * 100f);
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:vuln",
                        pxIcon = PixelIconKind.VulnHeart,
                        label = "+" + pct + "%",
                        title = "脆弱 (+" + pct + "%)",
                        desc = "次の会心ダメージが +" + pct + "% 増加する。",
                        isBuff = false,
                        labelCol = VioletHi,
                    });
                }
                if (s != null && s.down)
                {
                    string lbl = s.downWeak ? "よろめき" : "ダウン";
                    string mulStr = BossDown.TakenMulNow ? "受けるダメージ ×" + BossDown.MulNow.ToString("0.0#") + "。" : "";
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:down",
                        pxIcon = PixelIconKind.Dizzy,
                        label = lbl,
                        title = lbl,
                        desc = "このターンは行動できない。" + mulStr,
                        isBuff = false,
                        labelCol = Game2DKit.K5bAmberHi,
                    });
                }
                if (ctx != null && ctx.enemyDamageTakenMultiplier > 1.001f)
                {
                    string mStr = ctx.enemyDamageTakenMultiplier.ToString("0.0#");
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:dmg_taken",
                        pxIcon = PixelIconKind.DmgTakenUp,
                        label = "×" + mStr,
                        title = "被ダメージ増加 (×" + mStr + ")",
                        desc = "敵が受けるダメージが ×" + mStr + " 倍になっている。",
                        isBuff = false,
                        labelCol = Game2DKit.Red,
                    });
                }
                if (ctx != null && ctx.halveFirstEnemyAttack)
                {
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:atk_half",
                        pxIcon = PixelIconKind.AtkHalf,
                        label = "攻半減",
                        title = "攻撃半減",
                        desc = "敵の次の攻撃ダメージが半減する。",
                        isBuff = false,
                        labelCol = Game2DKit.Ivory,
                    });
                }
                if (_def < _baseDef)
                {
                    int delta = _baseDef - _def;
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:def_down",
                        pxIcon = PixelIconKind.DefDown,
                        label = "-" + delta,
                        title = "防御低下 (-" + delta + ")",
                        desc = "防御値が基礎値 (" + _baseDef + ") から -" + delta + " 低下している。",
                        isBuff = false,
                        labelCol = Game2DKit.Red,
                    });
                }
                if (ctx != null && ctx.enemyPassivesDisabledTurns > 0)
                {
                    int turns = ctx.enemyPassivesDisabledTurns;
                    _debuffs.Add(new StatusChip
                    {
                        key = "d:seal",
                        spriteName = "ui_lock",
                        label = turns + "T",
                        title = "パッシブ封印 (" + turns + "T)",
                        desc = "残り " + turns + " ターン、敵のパッシブ効果が封印されている。",
                        isBuff = false,
                        labelCol = Game2DKit.K5bAmberHi,
                    });
                }

                _allChips.AddRange(_buffs);
                _allChips.AddRange(_debuffs);

                // 選択状態の安定復元
                RestoreSelection();
            }

            private void RestoreSelection()
            {
                if (_passives.Count > 0)
                {
                    int found = -1;
                    if (!string.IsNullOrEmpty(_selPassiveKey))
                        for (int i = 0; i < _passives.Count; i++) if (_passives[i].key == _selPassiveKey) { found = i; break; }
                    _selPassive = found >= 0 ? found : Mathf.Clamp(_selPassive, 0, _passives.Count - 1);
                    _selPassiveKey = _passives[_selPassive].key;
                }
                else
                {
                    _selPassive = 0;
                    _selPassiveKey = null;
                }

                if (_allChips.Count > 0)
                {
                    int found = -1;
                    if (!string.IsNullOrEmpty(_selChipKey))
                        for (int i = 0; i < _allChips.Count; i++) if (_allChips[i].key == _selChipKey) { found = i; break; }
                    if (found >= 0) { _selChip = found; _selChipKey = _allChips[found].key; }
                    else if (_selectingChip)
                    {
                        if (_passives.Count > 0) { _selectingChip = false; _selChip = -1; _selChipKey = null; }
                        else { _selChip = 0; _selChipKey = _allChips[0].key; }
                    }
                    else
                    {
                        _selChip = -1;
                        _selChipKey = null;
                    }
                }
                else
                {
                    _selChip = -1;
                    _selChipKey = null;
                    _selectingChip = false;
                }

                if (_passives.Count == 0 && _allChips.Count > 0)
                {
                    _selectingChip = true;
                    if (_selChip < 0 || _selChip >= _allChips.Count) { _selChip = 0; _selChipKey = _allChips[0].key; }
                }

                _passiveScroll = Mathf.Clamp(_passiveScroll, 0, Mathf.Max(0, _passives.Count - VisiblePassives));
                if (_hoverPassive >= _passives.Count) _hoverPassive = -1;
                if (_hoverChip >= _allChips.Count) _hoverChip = -1;
            }

            public bool Draw(KitPix p, RectInt area, int glintTick)
            {
                _passiveHits.Clear();
                _chipHits.Clear();

                p.Clear();
                // 外枠 (460×226 K5b アンティーク真鍮)
                p.DrawK5bFrame(0, 0, PanelW, PanelH, Game2DKit.Well, Game2DKit.K5bGoldMid, shadow: true);

                // ── Header (y = 7..21) ──
                DrawHeader(p);

                // ── Rule (y = 23) ──
                p.Rect(8, 23, 444, 1, Game2DKit.K5bGoldDim);

                // ── Row 1 (y = 28..42): HP 液体ガラス管 & 混乱ニキシー管 ──
                DrawRow1Gauges(p);

                // ── Row 2 (y = 44..65): 純粋なコア基礎ステータス ──
                DrawRow2Stats(p);

                // ── Row 3 (y = 69..150): 左 パッシブ / 右 状態・バフ / デバフ ──
                DrawRow3Passives(p);
                DrawRow3Status(p);

                // ── Row 4 (y = 154..198): 共有詳細ボックス ──
                DrawRow4Detail(p);

                // ── Footer (y = 202..221) ──
                DrawFooter(p);

                // 液体 HP バー・ニキシー管の微細アニメーション維持のため 8fps 更新
                return true;
            }

            private void DrawHeader(KitPix p)
            {
                int rightLimit = 450;
                if (_hasSim)
                {
                    string turnTxt = _hideEscalation
                        ? "第" + _turn + "T"
                        : "第" + _turn + "T  激化" + _stage + (_nextStageIn >= 0 ? " (次あと" + _nextStageIn + "T)" : " (最大)");
                    int tw = Game2DJpFont.Width(turnTxt);
                    int tx = 450 - tw;
                    Game2DJpFont.Draw(p, turnTxt, tx, 8, Game2DKit.Dim);
                    rightLimit = tx - 8;

                    if (!_hideEscalation)
                    {
                        int pipCount = BattleLcdLayout.PipMax;
                        int pipSpan = (pipCount - 1) * BattleLcdLayout.PipStep + 5;
                        int pipX0 = rightLimit - pipSpan + 2;
                        for (int i = 0; i < pipCount; i++)
                        {
                            int pcx = pipX0 + i * BattleLcdLayout.PipStep;
                            DrawDiamondPip(p, pcx, 14, i, i < _stage, _stage >= pipCount && i == pipCount - 1);
                        }
                        rightLimit = pipX0 - 10;
                    }
                }

                // 左: 敵表示名 + ボス/エリートバッジ
                string badge = _isBoss ? "ボス" : _isElite ? "エリート" : null;
                int badgeW = badge != null ? Game2DJpFont.Width(badge) + 8 : 0;
                int nameMaxW = Mathf.Max(40, rightLimit - 10 - (badgeW > 0 ? badgeW + 6 : 0));
                string clippedName = Game2DJpFont.Clip(_enemyName, nameMaxW);
                int nw = Game2DJpFont.Draw(p, clippedName, 10, 8, Game2DKit.Ivory);

                if (badge != null)
                {
                    int bx = 10 + nw + 6;
                    Color32 fill = _isBoss ? BossFill : EliteFill;
                    Color32 rim = _isBoss ? BossRim : Game2DKit.K5bGoldHi;
                    Color32 txt = _isBoss ? BossTxt : Game2DKit.K5bAmberHi;
                    p.Box(bx, 7, badgeW, 13, fill, rim);
                    Game2DJpFont.Draw(p, badge, bx + 4, 8, txt);
                }
            }

            private void DrawRow1Gauges(KitPix p)
            {
                float tSec = Time.unscaledTime;
                const int TextY = 29;

                // 左: HP
                Game2DJpFont.Draw(p, "HP", 10, TextY, Game2DKit.Dim);
                int hpBarX = 32, hpBarY = 31, hpBarH = 8;
                int hpBarW = _hasDown ? 134 : 260;
                Game2DLiquidHpBar.DrawEnemyLiquidBar1x(p, hpBarX, hpBarY, hpBarW, hpBarH, _ehp, _emax, 0, 0, _shield, _shieldMax, 0, tSec);

                string hpTxt = _ehp + "/" + _emax;
                Game2DJpFont.Draw(p, hpTxt, hpBarX + hpBarW + 8, TextY, Game2DKit.Ivory);

                // 右: 混乱ニキシー管 (downGaugeMax > 0 の時のみ)
                if (_hasDown)
                {
                    string downTxt = _downGauge + "/" + _downGaugeMax;
                    int downW = Game2DJpFont.Width(downTxt);
                    const int NixW = 132;
                    int downReserve = Mathf.Max(36, downW);
                    int nixX = 450 - downReserve - 8 - NixW;
                    const int NixY = 33;

                    // ニキシー管の上端 1px 黒縁 (敵パネルでは独立配置のため上縁を補完)
                    p.Rect(nixX - 3, NixY - 1, NixW + 6, 1, Game2DKit.PlateEdge);
                    Game2DLiquidHpBar.DrawNixieGauge1x(p, nixX, NixY, NixW, _downGauge / (float)Mathf.Max(1, _downGaugeMax), _isDown, tSec);

                    int lblW = Game2DJpFont.Width("混乱");
                    Game2DJpFont.Draw(p, "混乱", nixX - 8 - lblW, TextY, Game2DKit.Dim);
                    Game2DJpFont.Draw(p, downTxt, 450 - downW, TextY, Game2DKit.Amber);
                }
            }

            private void DrawRow2Stats(KitPix p)
            {
                p.SubPane(8, 44, 444, 21, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                int ty = 49;
                int x = 14;

                var atkIc = Game2DBattleFx.GetIcon("attack");
                if (atkIc != null)
                {
                    StampBSprite(p, atkIc, x, 44 + (21 - atkIc.h) / 2);
                    x += atkIc.w + 4;
                }

                x += Game2DJpFont.Draw(p, "攻撃幅 ", x, ty, Game2DKit.Dim);
                x += Game2DJpFont.Draw(p, _atkRange, x, ty, Game2DKit.Ink);

                if (_knownAtk)
                {
                    x += 8;
                    x += Game2DJpFont.Draw(p, "今T " + _eatk, x, ty, Game2DKit.K5bAmberHi);
                }

                x += 8;
                p.Rect(x, 48, 1, 13, Game2DKit.K5bGoldDim);
                x += 9;

                x += Game2DJpFont.Draw(p, "防御 ", x, ty, Game2DKit.Dim);
                var defCol = _def > _baseDef ? Game2DKit.K5bAmberHi : _def < _baseDef ? Game2DKit.Red : Game2DKit.Ink;
                x += Game2DJpFont.Draw(p, _def.ToString(), x, ty, defCol);
                if (_def != _baseDef)
                    x += Game2DJpFont.Draw(p, "(元" + _baseDef + ")", x + 2, ty, Game2DKit.Dim) + 2;

                x += 10;
                x += Game2DJpFont.Draw(p, "貫通 ", x, ty, Game2DKit.Dim);
                x += Game2DJpFont.Draw(p, _pen.ToString(), x, ty, Game2DKit.Ink);

                if (!string.IsNullOrEmpty(_secSummary))
                {
                    int avail = 446 - (x + 12);
                    if (avail > 28)
                    {
                        string secClip = Game2DJpFont.Clip(_secSummary, avail);
                        int sw = Game2DJpFont.Width(secClip);
                        int sx = 446 - sw;
                        p.Rect(sx - 6, 48, 1, 13, Game2DKit.K5bGoldDim);
                        Game2DJpFont.Draw(p, secClip, sx, ty, Game2DKit.Ivory);
                    }
                }
            }

            private void DrawRow3Passives(KitPix p)
            {
                bool focused = !_selectingChip && _passives.Count > 0;
                p.SubPane(PassiveListX, PassiveListY, PassiveListW, PassiveListH, Game2DKit.Dark, focused ? Game2DKit.K5bGoldMid : Game2DKit.K5bGoldDim);
                Game2DJpFont.Draw(p, "パッシブ (" + _passives.Count + ")", PassiveListX + 6, PassiveListY + 3, focused ? Game2DKit.Gold : Game2DKit.Ivory);
                p.Rect(PassiveListX + 4, PassiveListY + 16, PassiveListW - 8, 1, Game2DKit.K5bGoldDim);

                if (_passives.Count == 0)
                {
                    Game2DJpFont.Draw(p, "パッシブなし", PassiveListX + 8, PassiveListY + 23, Game2DKit.Dim);
                    return;
                }

                bool hasScroll = _passives.Count > VisiblePassives;
                int rowX = PassiveListX + 3;
                int rowW = hasScroll ? PassiveListW - 13 : PassiveListW - 6;
                int listY = PassiveListY + 18;

                _passiveScroll = Mathf.Clamp(_passiveScroll, 0, Mathf.Max(0, _passives.Count - VisiblePassives));
                for (int i = 0; i < VisiblePassives && _passiveScroll + i < _passives.Count; i++)
                {
                    int idx = _passiveScroll + i;
                    int ry = listY + i * PassiveRowH;
                    var rr = new RectInt(rowX, ry, rowW, PassiveRowH);
                    _passiveHits.Add(new HitEntry { rect = rr, idx = idx });

                    bool sel = !_selectingChip && idx == _selPassive;
                    bool hv = idx == _hoverPassive;
                    if (sel)
                    {
                        p.Rect(rowX, ry, rowW, PassiveRowH, Game2DKit.GoBody);
                        p.Rect(rowX, ry, 2, PassiveRowH, Game2DKit.K5bAmberHi);
                    }
                    else if (hv)
                    {
                        p.Rect(rowX, ry, rowW, PassiveRowH, Game2DKit.Band);
                        p.Rect(rowX, ry, 2, PassiveRowH, Game2DKit.K5bGoldMid);
                    }

                    var tc = (sel || hv) ? Game2DKit.Ivory : Game2DKit.Ink;
                    string lbl = Game2DJpFont.Clip(_passives[idx].name, rowW - 10);
                    Game2DJpFont.Draw(p, lbl, rowX + 5, ry + 2, tc);
                }

                if (hasScroll)
                    p.ScrollBar(PassiveListX + PassiveListW - 8, listY, 4, VisiblePassives * PassiveRowH, _passiveScroll, VisiblePassives, _passives.Count, _hoverPassivePane);
            }

            private void DrawRow3Status(KitPix p)
            {
                int total = _buffs.Count + _debuffs.Count;
                bool focused = _selectingChip && total > 0;
                p.SubPane(StatusPaneX, StatusPaneY, StatusPaneW, StatusPaneH, Game2DKit.Dark, focused ? Game2DKit.K5bGoldMid : Game2DKit.K5bGoldDim);
                Game2DJpFont.Draw(p, "状態・バフ / デバフ (" + total + ")", StatusPaneX + 6, StatusPaneY + 3, focused ? Game2DKit.Gold : Game2DKit.Ivory);
                p.Rect(StatusPaneX + 4, StatusPaneY + 16, StatusPaneW - 8, 1, Game2DKit.K5bGoldDim);

                // Row A: 強化 (y = 90, h = 22)
                Game2DJpFont.Draw(p, "強化", StatusPaneX + 6, 95, BuffLblCol);
                DrawChipRow(p, _buffs, 0, StatusPaneX + 34, 90, StatusPaneX + StatusPaneW - 4, 22);

                // 区切り線
                p.Rect(StatusPaneX + 6, 114, StatusPaneW - 12, 1, Game2DKit.Off);

                // Row B: 弱体 (y = 118, h = 22)
                Game2DJpFont.Draw(p, "弱体", StatusPaneX + 6, 123, DebuffLblCol);
                DrawChipRow(p, _debuffs, _buffs.Count, StatusPaneX + 34, 118, StatusPaneX + StatusPaneW - 4, 22);
            }

            private void DrawChipRow(KitPix p, List<StatusChip> list, int baseIdx, int startX, int rowY, int maxX, int rowH)
            {
                if (list.Count == 0)
                {
                    Game2DJpFont.Draw(p, "なし", startX + 2, rowY + 5, Game2DKit.Dim);
                    return;
                }

                int availW = maxX - startX;
                int padX = 4, gap = 3, icGap = 2;
                int totalW = MeasureChipRow(list, padX, gap, icGap);
                if (totalW > availW)
                {
                    padX = 2; gap = 2; icGap = 1;
                }

                int x = startX;
                int chipH = rowH - 2; // 20px
                int cy = rowY + 1;

                for (int i = 0; i < list.Count; i++)
                {
                    var chip = list[i];
                    int gIdx = baseIdx + i;
                    int iw = ChipIconWidth(chip);
                    int lw = Game2DJpFont.Width(chip.label);
                    int cw = padX * 2 + (iw > 0 ? iw + icGap : 0) + lw;

                    if (x + cw > maxX)
                    {
                        int rem = list.Count - i;
                        string more = "+" + rem;
                        int mw = Game2DJpFont.Width(more);
                        if (x + mw <= maxX) Game2DJpFont.Draw(p, more, x + 1, cy + 4, Game2DKit.Dim);
                        break;
                    }

                    var r = new RectInt(x, cy, cw, chipH);
                    _chipHits.Add(new HitEntry { rect = r, idx = gIdx });

                    bool sel = _selectingChip && gIdx == _selChip;
                    bool hv = gIdx == _hoverChip;
                    Color32 bg = (sel || hv) ? Game2DKit.GoBody : (chip.isBuff ? BuffChipBg : DebChipBg);
                    Color32 rim = (sel || hv) ? Game2DKit.K5bAmberHi : (chip.isBuff ? BuffChipRim : DebChipRim);
                    p.Box(r.x, r.y, r.width, r.height, bg, rim);

                    int ix = r.x + padX;
                    if (iw > 0)
                    {
                        DrawChipIcon(p, chip, ix, r.y, r.height);
                        ix += iw + icGap;
                    }
                    Game2DJpFont.Draw(p, chip.label, ix, r.y + (r.height - Game2DJpFont.Cell + 1) / 2, (sel || hv) ? Game2DKit.Ivory : chip.labelCol);
                    x += cw + gap;
                }
            }

            private static int MeasureChipRow(List<StatusChip> list, int padX, int gap, int icGap)
            {
                int w = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    int iw = ChipIconWidth(list[i]);
                    int lw = Game2DJpFont.Width(list[i].label);
                    w += padX * 2 + (iw > 0 ? iw + icGap : 0) + lw;
                    if (i > 0) w += gap;
                }
                return w;
            }

            private static int ChipIconWidth(StatusChip chip)
            {
                if (!string.IsNullOrEmpty(chip.spriteName))
                {
                    var sp = Game2DBattleFx.GetIcon(chip.spriteName);
                    if (sp != null) return Mathf.Min(sp.w, 16);
                }
                return chip.pxIcon != PixelIconKind.None ? 9 : 0;
            }

            private static void DrawChipIcon(KitPix p, StatusChip chip, int x, int chipY, int chipH)
            {
                if (!string.IsNullOrEmpty(chip.spriteName))
                {
                    var sp = Game2DBattleFx.GetIcon(chip.spriteName);
                    if (sp != null)
                    {
                        int iy = chipY + (chipH - sp.h) / 2;
                        StampBSprite(p, sp, x, iy);
                        return;
                    }
                }
                if (chip.pxIcon != PixelIconKind.None)
                    DrawPixelIcon9x9(p, chip.pxIcon, x, chipY + (chipH - 9) / 2);
            }

            private void DrawRow4Detail(KitPix p)
            {
                p.SubPane(DetailX, DetailY, DetailW, DetailH, Game2DKit.OffBody, Game2DKit.K5bGoldMid);

                string key = null, title = null, desc = null;
                if (_hoverChip >= 0 && _hoverChip < _allChips.Count)
                {
                    var c = _allChips[_hoverChip];
                    key = c.key; title = c.title; desc = c.desc;
                }
                else if (_hoverPassive >= 0 && _hoverPassive < _passives.Count)
                {
                    var ps = _passives[_hoverPassive];
                    key = ps.key; title = ps.title; desc = ps.desc;
                }
                else if (_selectingChip && _selChip >= 0 && _selChip < _allChips.Count)
                {
                    var c = _allChips[_selChip];
                    key = c.key; title = c.title; desc = c.desc;
                }
                else if (_passives.Count > 0 && _selPassive >= 0 && _selPassive < _passives.Count)
                {
                    var ps = _passives[_selPassive];
                    key = ps.key; title = ps.title; desc = ps.desc;
                }
                else if (_allChips.Count > 0)
                {
                    var c = _allChips[0];
                    key = c.key; title = c.title; desc = c.desc;
                }

                if (key != _lastDetailKey)
                {
                    _lastDetailKey = key;
                    _detailScroll = 0;
                }
                _lastDetailMaxScroll = 0;

                if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(desc)) return;

                const int TextX = DetailX + 7;
                const int BaseMaxW = 430;
                const int StepY = 13;

                var lines = string.IsNullOrEmpty(desc) ? null : Game2DJpFont.Lines(desc, BaseMaxW);
                if (lines == null || lines.Count <= 2)
                {
                    // 標準 1〜2 行説明: タイトル上段 + 本文 1〜2 行
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(title ?? "", BaseMaxW), TextX, DetailY + 3, Game2DKit.Gold);
                    if (lines != null)
                    {
                        for (int i = 0; i < lines.Count; i++)
                            Game2DJpFont.Draw(p, lines[i], TextX, DetailY + 17 + i * StepY, Game2DKit.Ink);
                    }
                    return;
                }

                // 3 行以上の長文説明 (ボス固有パッシブ等): タイトル＋本文先頭を 1 行目に並べ、3 行表示 (超過時はスクロール可)
                string fullHead = (title ?? "") + "  ";
                int headW = Game2DJpFont.Width(fullHead);
                int scrollBarW = 0;
                int wrapW = BaseMaxW;

                // 1 行目残幅 + 後続全幅で行分解
                var rows = BuildInlineWrappedLines(desc, Mathf.Max(60, wrapW - headW), wrapW);
                if (rows.Count > 3)
                {
                    scrollBarW = 7;
                    wrapW = BaseMaxW - scrollBarW;
                    rows = BuildInlineWrappedLines(desc, Mathf.Max(60, wrapW - headW), wrapW);
                }

                _lastDetailMaxScroll = Mathf.Max(0, rows.Count - 3);
                _detailScroll = Mathf.Clamp(_detailScroll, 0, _lastDetailMaxScroll);

                for (int vis = 0; vis < 3 && _detailScroll + vis < rows.Count; vis++)
                {
                    int rowIdx = _detailScroll + vis;
                    int ry = DetailY + 3 + vis * StepY;
                    if (rowIdx == 0)
                    {
                        Game2DJpFont.Draw(p, title ?? "", TextX, ry, Game2DKit.Gold);
                        Game2DJpFont.Draw(p, rows[0], TextX + headW, ry, Game2DKit.Ink);
                    }
                    else
                    {
                        Game2DJpFont.Draw(p, rows[rowIdx], TextX, ry, Game2DKit.Ink);
                    }
                }

                if (_lastDetailMaxScroll > 0)
                    p.ScrollBar(DetailX + DetailW - 8, DetailY + 4, 4, DetailH - 8, _detailScroll, 3, rows.Count, _hoverDetailPane);
            }

            private static List<string> BuildInlineWrappedLines(string desc, int firstW, int fullW)
            {
                var result = new List<string>(4);
                if (string.IsNullOrEmpty(desc)) return result;
                var firstLines = Game2DJpFont.Lines(desc, firstW);
                if (firstLines.Count == 0) return result;
                result.Add(firstLines[0]);
                int consumed = firstLines[0].Length;
                while (consumed < desc.Length && (desc[consumed] == '\n' || desc[consumed] == '\r')) consumed++;
                if (consumed < desc.Length)
                {
                    var rest = Game2DJpFont.Lines(desc.Substring(consumed), fullW);
                    for (int i = 0; i < rest.Count; i++) result.Add(rest[i]);
                }
                return result;
            }

            private void DrawFooter(KitPix p)
            {
                Game2DJpFont.Draw(p, "Tab でも開閉", 10, 206, Game2DKit.Dim);

                // 右: [ESC] 閉じる K5b ボタン (372, 202, 80, 19)
                var r = CloseBtnRect;
                var rim = _hoverClose ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldHi;
                p.DrawK5bFrame(r.x, r.y, r.width, r.height, Game2DKit.GoBody, rim, shadow: true);

                // 22×11 [ESC] バッジ + "閉じる"
                int bx = r.x + 9, by = r.y + 4;
                p.Box(bx, by, 22, 11, Game2DKit.OffBody, _hoverClose ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid);
                var escCol = _hoverClose ? Game2DKit.K5bAmberHi : Game2DKit.Ivory;
                p.Glyph(EscE, bx + 4, by + 3, escCol);
                p.Glyph(EscS, bx + 9, by + 3, escCol);
                p.Glyph(EscC, bx + 14, by + 3, escCol);

                Game2DJpFont.Draw(p, "閉じる", bx + 26, r.y + (r.height - Game2DJpFont.Cell + 1) / 2, Game2DKit.Ivory);
            }

            public void DrawOverlay(KitPix p) { }

            public bool Pointer(Vector2 local, bool inside, bool click)
            {
                if (!inside)
                {
                    _hasLastPointer = false;
                    bool had = _hoverPassive >= 0 || _hoverChip >= 0 || _hoverClose || _hoverPassivePane || _hoverDetailPane;
                    _hoverPassive = -1;
                    _hoverChip = -1;
                    _hoverClose = false;
                    _hoverPassivePane = false;
                    _hoverDetailPane = false;
                    return had;
                }

                bool dirty = false;
                bool moved = !_hasLastPointer || (local - _lastPointer).sqrMagnitude > 0.25f;
                if (moved) { _lastPointer = local; _hasLastPointer = true; }

                // ホイールスクロール
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    int step = wheel > 0f ? -1 : 1;
                    if (In(DetailAreaRect, local) && _lastDetailMaxScroll > 0)
                    {
                        int next = Mathf.Clamp(_detailScroll + step, 0, _lastDetailMaxScroll);
                        if (next != _detailScroll) { _detailScroll = next; dirty = true; }
                    }
                    else if (_passives.Count > VisiblePassives)
                    {
                        int maxS = Mathf.Max(0, _passives.Count - VisiblePassives);
                        int next = Mathf.Clamp(_passiveScroll + step, 0, maxS);
                        if (next != _passiveScroll) { _passiveScroll = next; dirty = true; }
                    }
                }

                if (moved || click)
                {
                    int hp = -1, hc = -1;
                    bool hClose = In(CloseBtnRect, local);
                    bool hPPane = In(PassiveAreaRect, local);
                    bool hDPane = In(DetailAreaRect, local);

                    if (!hClose)
                    {
                        for (int i = 0; i < _passiveHits.Count; i++)
                            if (In(_passiveHits[i].rect, local)) { hp = _passiveHits[i].idx; break; }
                        if (hp < 0)
                            for (int i = 0; i < _chipHits.Count; i++)
                                if (In(_chipHits[i].rect, local)) { hc = _chipHits[i].idx; break; }
                    }

                    if (hp != _hoverPassive || hc != _hoverChip || hClose != _hoverClose || hPPane != _hoverPassivePane || hDPane != _hoverDetailPane)
                    {
                        if (!click && ((hp >= 0 && hp != _hoverPassive) || (hc >= 0 && hc != _hoverChip) || (hClose && !_hoverClose)))
                            Game2DSfx.Play("ui_hover", 0.5f);
                        _hoverPassive = hp;
                        _hoverChip = hc;
                        _hoverClose = hClose;
                        _hoverPassivePane = hPPane;
                        _hoverDetailPane = hDPane;
                        dirty = true;
                    }
                }

                if (!click) return dirty;

                if (In(CloseBtnRect, local))
                {
                    _onClose?.Invoke();
                    return true;
                }

                for (int i = 0; i < _passiveHits.Count; i++)
                {
                    if (In(_passiveHits[i].rect, local))
                    {
                        int idx = _passiveHits[i].idx;
                        if (idx >= 0 && idx < _passives.Count)
                        {
                            _selectingChip = false;
                            _selPassive = idx;
                            _selPassiveKey = _passives[idx].key;
                            _selChip = -1;
                            _selChipKey = null;
                            _detailScroll = 0;
                            Game2DSfx.Play("ui_click");
                            return true;
                        }
                    }
                }

                for (int i = 0; i < _chipHits.Count; i++)
                {
                    if (In(_chipHits[i].rect, local))
                    {
                        int idx = _chipHits[i].idx;
                        if (idx >= 0 && idx < _allChips.Count)
                        {
                            _selectingChip = true;
                            _selChip = idx;
                            _selChipKey = _allChips[idx].key;
                            _detailScroll = 0;
                            Game2DSfx.Play("ui_click");
                            return true;
                        }
                    }
                }

                return dirty;
            }

            public bool Keys()
            {
                bool up = Input.GetKeyDown(KeyCode.UpArrow);
                bool dn = Input.GetKeyDown(KeyCode.DownArrow);
                bool lf = Input.GetKeyDown(KeyCode.LeftArrow);
                bool rt = Input.GetKeyDown(KeyCode.RightArrow);

                if (up || dn)
                {
                    _hoverPassive = -1;
                    _hoverChip = -1;
                    if (_selectingChip && _allChips.Count > 0)
                    {
                        // チップ選択中に上下で強化行⇔弱体行を移動
                        if (_buffs.Count > 0 && _debuffs.Count > 0)
                        {
                            bool inBuff = _selChip < _buffs.Count;
                            int next = inBuff ? _buffs.Count : 0;
                            _selChip = next;
                            _selChipKey = _allChips[_selChip].key;
                            _detailScroll = 0;
                            Game2DSfx.Play("ui_hover", 0.7f);
                            return true;
                        }
                    }
                    if (_passives.Count > 0)
                    {
                        _selectingChip = false;
                        int delta = up ? -1 : 1;
                        _selPassive = (_selPassive + delta + _passives.Count) % _passives.Count;
                        _selPassiveKey = _passives[_selPassive].key;
                        if (_selPassive < _passiveScroll) _passiveScroll = _selPassive;
                        else if (_selPassive >= _passiveScroll + VisiblePassives) _passiveScroll = _selPassive - VisiblePassives + 1;
                        _detailScroll = 0;
                        Game2DSfx.Play("ui_hover", 0.7f);
                        return true;
                    }
                }

                if (lf || rt)
                {
                    _hoverPassive = -1;
                    _hoverChip = -1;
                    if (!_selectingChip && rt && _allChips.Count > 0)
                    {
                        _selectingChip = true;
                        _selChip = 0;
                        _selChipKey = _allChips[0].key;
                        _detailScroll = 0;
                        Game2DSfx.Play("ui_hover", 0.7f);
                        return true;
                    }
                    if (_selectingChip && _allChips.Count > 0)
                    {
                        if (lf && _selChip == 0 && _passives.Count > 0)
                        {
                            _selectingChip = false;
                            _selChip = -1;
                            _selChipKey = null;
                            _detailScroll = 0;
                            Game2DSfx.Play("ui_hover", 0.7f);
                            return true;
                        }
                        int delta = lf ? -1 : 1;
                        _selChip = (_selChip + delta + _allChips.Count) % _allChips.Count;
                        _selChipKey = _allChips[_selChip].key;
                        _detailScroll = 0;
                        Game2DSfx.Play("ui_hover", 0.7f);
                        return true;
                    }
                }

                return false;
            }

            private static bool In(RectInt r, Vector2 pt)
                => r.width > 0 && r.height > 0 && pt.x >= r.x && pt.x < r.x + r.width && pt.y >= r.y && pt.y < r.y + r.height;

            // ── ヘルパー描画 ──

            private static void BlendSet(KitPix p, int x, int y, Color32 col, float alpha)
            {
                if (x < 0 || y < 0 || x >= p.w || y >= p.h) return;
                int idx = (p.h - 1 - y) * p.w + x;
                var d = p.px[idx];
                float a = Mathf.Clamp01(alpha), ia = 1f - a;
                p.px[idx] = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(d.r * ia + col.r * a), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(d.g * ia + col.g * a), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(d.b * ia + col.b * a), 0, 255),
                    255);
            }

            private static void StampBSprite(KitPix p, BSprite s, int x, int y)
            {
                if (s == null || s.d == null) return;
                for (int j = 0; j < s.h; j++)
                {
                    int py = y + j;
                    if (py < 0 || py >= p.h) continue;
                    for (int i = 0; i < s.w; i++)
                    {
                        int px = x + i;
                        if (px < 0 || px >= p.w) continue;
                        int k = (j * s.w + i) * 4;
                        byte a = s.d[k + 3];
                        if (a < 8) continue;
                        var col = new Color32(s.d[k], s.d[k + 1], s.d[k + 2], 255);
                        if (a >= 250) p.Set(px, py, col);
                        else BlendSet(p, px, py, col, a / 255f);
                    }
                }
            }

            private static void DrawDiamondPip(KitPix p, int cx, int cy, int idx, bool lit, bool maxSpark)
            {
                var shadow = new Color32(14, 12, 18, 255);
                for (int dy = -3; dy <= 3; dy++)
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                        if (md == 3)
                        {
                            if (dx >= 0 && dy >= 0) BlendSet(p, cx + dx, cy + dy, shadow, 0.72f);
                        }
                        else if (md <= 2)
                        {
                            Color32 col;
                            if (!lit)
                            {
                                if (md == 2) col = PipOffEdge;
                                else if ((dx == 0 && dy == -1) || (dx == -1 && dy == 0)) col = PipOffHi;
                                else col = PipOffMid;
                            }
                            else
                            {
                                int k = Mathf.Clamp(idx, 0, PipHi.Length - 1);
                                if (dx == 0 && dy == 0) col = PipHi[k];
                                else if ((dx == 2 && dy == 0) || (dx == 1 && dy == 1) || (dx == 0 && dy == 2)) col = PipDark[k];
                                else if ((dx == 1 && dy == 0) || (dx == 0 && dy == 1)) col = PipMid[k];
                                else col = PipTop[k];
                            }
                            p.Set(cx + dx, cy + dy, col);
                        }
                    }
                if (maxSpark)
                {
                    p.Set(cx, cy - 3, new Color32(255, 242, 184, 255));
                    p.Set(cx - 2, cy - 2, new Color32(248, 126, 48, 255));
                    p.Set(cx + 2, cy - 2, new Color32(248, 126, 48, 255));
                }
            }

            // 9×9 専用ピクセルアイコン描画
            private static readonly string[] PxShield =
            {
                ".#######.",
                "#sssssss#",
                "#smmmmm##",
                "#smmmmmm#",
                "#smmmmmm#",
                ".#mmmmm#.",
                "..#mmm#..",
                "...#m#...",
                "....#....",
            };
            private static readonly string[] PxDefUp =
            {
                ".#######.",
                "#mmmsmmm#",
                "#mmsssmm#",
                "#msmsmsm#",
                "#mmmsmmm#",
                ".#mmsmm#.",
                "..#mmm#..",
                "...#m#...",
                "....#....",
            };
            private static readonly string[] PxEvade =
            {
                ".....##..",
                "....#ss#.",
                "..##..#s#",
                ".#mm...#s",
                "#m...#s#.",
                ".#m.#s#..",
                "..#s#....",
                ".#s#.....",
                "..#......",
            };
            private static readonly string[] PxHalfDmg =
            {
                ".#######.",
                "#sssmmmm#",
                "#sssmmmm#",
                "#sssmmmm#",
                "#sssmmmm#",
                ".#ssmmm#.",
                "..#smm#..",
                "...#m#...",
                "....#....",
            };
            private static readonly string[] PxPierce =
            {
                "......###",
                ".....#ss#",
                "....#s#s#",
                "...#s#.#.",
                "..#s#....",
                "#m#s#m#..",
                ".#s#.....",
                "#s#......",
                "#........",
            };
            private static readonly string[] PxTruth =
            {
                "....s....",
                "...#s#...",
                "..#msm#..",
                ".#ms#sm#.",
                "ss#sss#ss",
                ".#ms#sm#.",
                "..#msm#..",
                "...#s#...",
                "....s....",
            };
            private static readonly string[] PxVulnHeart =
            {
                ".##...##.",
                "#ss#.#ss#",
                "#sm#.#mm#",
                "#mm.#.mm#",
                ".#m#.mm#.",
                "..#.mm#..",
                "...#m#...",
                "....#....",
                ".........",
            };
            private static readonly string[] PxDizzy =
            {
                "..##.##..",
                ".s..s..s.",
                "#.......#",
                ".#..s..#.",
                "..#s#s#..",
                ".#..s..#.",
                "#.......#",
                ".s..s..s.",
                "..##.##..",
            };
            private static readonly string[] PxDmgTaken =
            {
                "....s....",
                "...sss...",
                "..ss#ss..",
                ".s..#..s.",
                "....#....",
                "..m.#.m..",
                ".m..#..m.",
                "....m....",
                ".........",
            };
            private static readonly string[] PxAtkHalf =
            {
                "....#....",
                "....#....",
                ".m..#..m.",
                "..m.#.m..",
                "....#....",
                ".s..#..s.",
                "..ss#ss..",
                "...sss...",
                "....s....",
            };
            private static readonly string[] PxDefDown =
            {
                ".###.###.",
                "#mm#.#mm#",
                "#mm.#.mm#",
                "#m#.s.#m#",
                "#m.#.#.m#",
                ".#m#.#m#.",
                "..#...#..",
                "...#.#...",
                ".........",
            };

            private static void DrawPixelIcon9x9(KitPix p, PixelIconKind kind, int x, int y)
            {
                string[] grid;
                Color32 edge, mid, hi;
                switch (kind)
                {
                    case PixelIconKind.ShieldCyan:
                        grid = PxShield; edge = CyanBright; mid = CyanMid; hi = CyanSpec; break;
                    case PixelIconKind.DefUpGold:
                        grid = PxDefUp; edge = Game2DKit.K5bGoldHi; mid = Game2DKit.Khaki; hi = Game2DKit.K5bAmberHi; break;
                    case PixelIconKind.Evade:
                        grid = PxEvade; edge = new Color32(130, 186, 218, 255); mid = new Color32(84, 128, 162, 255); hi = CyanSpec; break;
                    case PixelIconKind.HalfDmg:
                        grid = PxHalfDmg; edge = CyanBright; mid = Game2DKit.K5bGoldMid; hi = CyanMid; break;
                    case PixelIconKind.GuardPierce:
                        grid = PxPierce; edge = Game2DKit.Red; mid = Game2DKit.K5bGoldDim; hi = Game2DKit.K5bAmberHi; break;
                    case PixelIconKind.Truth:
                        grid = PxTruth; edge = Game2DKit.K5bGoldHi; mid = Game2DKit.Khaki; hi = Game2DKit.Ivory; break;
                    case PixelIconKind.VulnHeart:
                        grid = PxVulnHeart; edge = VioletMid; mid = new Color32(114, 52, 156, 255); hi = VioletHi; break;
                    case PixelIconKind.Dizzy:
                        grid = PxDizzy; edge = Game2DKit.Gold; mid = Game2DKit.K5bGoldMid; hi = Game2DKit.K5bAmberHi; break;
                    case PixelIconKind.DmgTakenUp:
                        grid = PxDmgTaken; edge = Game2DKit.Red; mid = new Color32(158, 44, 42, 255); hi = new Color32(255, 198, 176, 255); break;
                    case PixelIconKind.AtkHalf:
                        grid = PxAtkHalf; edge = Game2DKit.Dim; mid = Game2DKit.K5bGoldDim; hi = Game2DKit.Red; break;
                    case PixelIconKind.DefDown:
                        grid = PxDefDown; edge = Game2DKit.Red; mid = new Color32(118, 46, 46, 255); hi = Game2DKit.K5bAmberHi; break;
                    default:
                        return;
                }
                for (int j = 0; j < grid.Length; j++)
                {
                    string row = grid[j];
                    for (int i = 0; i < row.Length; i++)
                    {
                        char ch = row[i];
                        if (ch == '#') p.Set(x + i, y + j, edge);
                        else if (ch == 'm') p.Set(x + i, y + j, mid);
                        else if (ch == 's') p.Set(x + i, y + j, hi);
                    }
                }
            }
        }
    }
}
