using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AutoTest
{
    /// <summary>Ultra の用途別プロファイル (Max は難易度帯 d0 / d1_3 / d4_6 / d7_9 / d10 を自動選択し未配置時は max へフォールバック)。</summary>
    public enum UltraProfile
    {
        /// <summary>対ヴェスカ最強勝率 (難易度帯に応じて d0 / d1_3 / d4_6 / d7_9 / d10 を自動選択・既定)。</summary>
        Max = 0,
        /// <summary>最高難易度 (難易度 10・七つの大罪) 対ヴェスカ用 (d10 → high_max → max へフォールバック)。</summary>
        HighMax = 1,
        /// <summary>3 層ボス用 (未配置時は Max へフォールバック)。</summary>
        Low = 2,
        /// <summary>帯 0 (難易度 0) 固定 (d0 → max)。</summary>
        Band0 = 3,
        /// <summary>帯 1 (難易度 1〜3) 固定 (d1_3 → max)。</summary>
        Band1_3 = 4,
        /// <summary>帯 2 (難易度 4〜6) 固定 (d4_6 → max)。</summary>
        Band4_6 = 5,
        /// <summary>帯 3 (難易度 7〜9) 固定 (d7_9 → max)。</summary>
        Band7_9 = 6,
        /// <summary>帯 4 (難易度 10) 固定 (d10 → high_max → max)。</summary>
        Band10 = 7,
        /// <summary>難易度に関わらず rl_macro_ultra_max.bytes を強制使用 (A/B ベースライン比較用)。</summary>
        ForceMax = 8,
    }

    /// <summary>
    /// 強化学習済み MacroPolicy (UMAC DeepSets 基幹 + UATT Multi-Head Cross-Attention 残差統合網) の純 C# 決定論推論器。
    /// Python / GPU 一切不要で、Unity Editor と DiceBoundHeadless の両方から 0.1ms 未満で動く。
    /// </summary>
    public static class UltraMacroPolicy
    {
        public const int ExpectedUattHeaderBytes = 32;
        public const int AttD = 64, AttHeads = 8, AttHD = 8, AttHEnc = 192, AttHCtx = 128, AttHSc1 = 64;
        public const int AttEncIn = 28 + AttD + AttHeads;                        // 100
        public const int AttCqIn  = AttD + 20;                                   // 84
        public const int AttScIn  = AttHCtx + AttD + 20 + AttD + AttHeads * 2;   // 292
        public const int AttTotalFloats =
            512 * AttD + 512 * AttD +
            AttD * 28 + AttD +
            AttHEnc * AttEncIn + AttHEnc +
            AttHCtx * AttHEnc + AttHCtx +
            AttD * AttCqIn + AttD * AttHCtx + AttD +
            AttHEnc * AttScIn + AttHEnc +
            AttHSc1 * AttHEnc + AttHSc1 +
            AttHSc1 + 1;                                                         // 193,793
        public const int ExpectedUattBytes = ExpectedUattHeaderBytes + AttTotalFloats * 4; // 775,204 B
        public const float AttScale = 0.35355338f;                               // 1 / sqrt(8)

        // Unshackled port flags in UATT header
        public const int AttFlagShop = 1;
        public const int AttFlagRest = 2;
        public const int AttFlagGate = 4;
        public const int AttFlagShopFull = 8;
        public const int AttFlagShopTermExch = 16;
        public const int AttFlagChallenge = 32;
        public const int FlagShop = AttFlagShop;
        public const int FlagRest = AttFlagRest;
        public const int FlagGate = AttFlagGate;
        public const int FlagShopFull = AttFlagShopFull;
        public const int FlagShopTermExch = AttFlagShopTermExch;
        public const int FlagChallenge = AttFlagChallenge;

        // Shared 512-token vocabulary action, challenge & boon IDs (non-colliding with Passives 1..229 & 490..509, Weapons 230..255, Dice 256..275, Cards 300..439, Cons 440..465, Gate 470..489 & 510..511)
        public const int PassiveOverflowStart  = 490;
        public const int PassiveOverflowEnd    = 510; // 490..509 (1..229 と合わせて最大 249 パッシブ)

        public static bool IsPassiveToken(int tok)
            => (tok > 0 && tok < 230) || (tok >= PassiveOverflowStart && tok < PassiveOverflowEnd);

        public static bool IsUmacCandToken(int cid)
            => IsPassiveToken(cid) || (cid >= 300 && cid < 370);

        public const int TokSinPride           = 276;
        public const int TokSinEnvy            = 277;
        public const int TokSinGreed           = 278;
        public const int TokSinWrath           = 279;
        public const int TokOfferSkip          = 280;
        public const int TokShopReroll         = 281;
        public const int TokShopAxisReroll     = 282;
        public const int TokShopExit           = 283;
        public const int TokShopMaterial       = 284;
        public const int TokShopProvPack       = 285;
        public const int TokShopLure           = 286;
        public const int TokTermSkip           = 287;
        public const int TokRestHeal           = 288;
        public const int TokRestHealMore       = 289;
        public const int TokChalOpt0           = 290;
        public const int TokChalOpt1           = 291;
        public const int TokGatePayBlood       = 292;
        public const int TokGateRefuseBlood    = 293;
        public const int TokGateRefuseRelic    = 294;
        public const int TokGatePayTransfer    = 295;
        public const int TokGateRefuseTransfer = 296;
        public const int TokCombatKeepRoll     = 297;
        public const int TokCombatReroll       = 298;
        public const int TokCombatHoldTactic   = 299;
        public const int TokSinSloth           = 466;
        public const int TokSinGluttony        = 467;
        public const int TokSinLust            = 468;
        public const int TokChalTier3          = 469;
        public const int TokGateBoonBlood      = 510;
        public const int TokGateBoonTransfer   = 511;

        public static bool Active;
        public static UltraProfile LoadedProfile { get; private set; } = UltraProfile.Max;
        public static int LoadedBand { get; private set; } = -1;
        public static string LoadedResourceName { get; private set; } = "";
        public static bool IsLoaded => _loaded;
        public static bool IsAttLoaded => _attLoaded;
        public static bool HasAttention => _attLoaded;
        public static int AttFlags => _attLoaded ? _attFlags : 0;
        public static bool UnshackledShop => _attLoaded && (_attFlags & AttFlagShop) != 0;
        public static bool UnshackledShopFull => _attLoaded && (_attFlags & AttFlagShopFull) != 0;
        public static bool UnshackledShopTermExch => _attLoaded && (_attFlags & AttFlagShopTermExch) != 0;
        public static bool UnshackledRest => _attLoaded && (_attFlags & AttFlagRest) != 0;
        public static bool UnshackledGate => _attLoaded && (_attFlags & AttFlagGate) != 0;
        public static bool UnshackledChallenge => _attLoaded && (_attFlags & AttFlagChallenge) != 0;

        private static bool _loaded;
        private static int _vocab, _emb, _msd, _mcd, _h;
        private static float[] _itemEmb, _enc0W, _enc0B, _enc2W, _enc2B, _sc0W, _sc0B, _sc2W, _sc2B;

        private static bool _attLoaded;
        private static int _attFlags;
        private static float[] _aAK, _aAV, _aSqW, _aSqB, _aEnc0W, _aEnc0B, _aEnc1W, _aEnc1B;
        private static float[] _aCqW, _aCqU, _aCqB, _aSc0W, _aSc0B, _aSc1W, _aSc1B, _aSc2W, _aSc2B;

        // Pre-allocated scratch buffers for zero-GC inference
        private static float[] _umacEncIn, _umacH1, _umacE, _umacScIn, _logitsBuf;
        private static float[] _qSt, _encAIn, _hA0, _hSt, _qCtx, _cqIn, _qC, _scAIn, _sA0, _sA1;
        private static int[] _consCntBuf;

        private static Dictionary<string, int> _passiveIdx;
        private static Dictionary<string, int> _weaponOrd;
        private static Dictionary<string, int> _dieOrd;
        private static Dictionary<string, int> _terminalIdx;
        private static Dictionary<string, int> _consumableIdx;
        private static int _numConsTypes;

        private sealed class CachedModel
        {
            public int Vocab, Emb, Msd, Mcd, H;
            public float[] ItemEmb, Enc0W, Enc0B, Enc2W, Enc2B, Sc0W, Sc0B, Sc2W, Sc2B;
            public bool AttLoaded;
            public int AttFlags;
            public float[] AAK, AAV, ASqW, ASqB, AEnc0W, AEnc0B, AEnc1W, AEnc1B;
            public float[] ACqW, ACqU, ACqB, ASc0W, ASc0B, ASc1W, ASc1B, ASc2W, ASc2B;
            public UltraWirePolicy.WeightBundle Wire;
            public UltraNavPolicy.WeightBundle Nav;
        }

        private static readonly Dictionary<string, CachedModel> _modelCache = new Dictionary<string, CachedModel>(StringComparer.Ordinal);
        private static readonly HashSet<string> _missingResources = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>難易度 0..10 を 5 つの帯 (0=d0, 1=d1_3, 2=d4_6, 3=d7_9, 4=d10) に写像する。</summary>
        public static int DifficultyBandOf(int difficulty)
        {
            if (difficulty <= 0) return 0;
            if (difficulty <= 3) return 1;
            if (difficulty <= 6) return 2;
            if (difficulty <= 9) return 3;
            return 4;
        }

        public static string BandResourceName(int band)
        {
            switch (band)
            {
                case 0:  return "rl_macro_ultra_d0";
                case 1:  return "rl_macro_ultra_d1_3";
                case 2:  return "rl_macro_ultra_d4_6";
                case 3:  return "rl_macro_ultra_d7_9";
                case 4:  return "rl_macro_ultra_d10";
                default: return "rl_macro_ultra_max";
            }
        }

        public static string ResourceNameOf(UltraProfile p)
        {
            switch (p)
            {
                case UltraProfile.HighMax:  return "rl_macro_ultra_high_max";
                case UltraProfile.Low:      return "rl_macro_ultra_low";
                case UltraProfile.Band0:    return "rl_macro_ultra_d0";
                case UltraProfile.Band1_3:  return "rl_macro_ultra_d1_3";
                case UltraProfile.Band4_6:  return "rl_macro_ultra_d4_6";
                case UltraProfile.Band7_9:  return "rl_macro_ultra_d7_9";
                case UltraProfile.Band10:   return "rl_macro_ultra_d10";
                case UltraProfile.ForceMax: return "rl_macro_ultra_max";
                default:                    return "rl_macro_ultra_max";
            }
        }

        /// <summary>キャッシュを破棄する (テストやランタイム重み差し替え用)。</summary>
        public static void ClearCache()
        {
            _modelCache.Clear();
            _missingResources.Clear();
        }

        private static CachedModel CaptureCurrentModel()
        {
            return new CachedModel
            {
                Vocab = _vocab, Emb = _emb, Msd = _msd, Mcd = _mcd, H = _h,
                ItemEmb = _itemEmb, Enc0W = _enc0W, Enc0B = _enc0B, Enc2W = _enc2W, Enc2B = _enc2B,
                Sc0W = _sc0W, Sc0B = _sc0B, Sc2W = _sc2W, Sc2B = _sc2B,
                AttLoaded = _attLoaded, AttFlags = _attFlags,
                AAK = _aAK, AAV = _aAV, ASqW = _aSqW, ASqB = _aSqB,
                AEnc0W = _aEnc0W, AEnc0B = _aEnc0B, AEnc1W = _aEnc1W, AEnc1B = _aEnc1B,
                ACqW = _aCqW, ACqU = _aCqU, ACqB = _aCqB,
                ASc0W = _aSc0W, ASc0B = _aSc0B, ASc1W = _aSc1W, ASc1B = _aSc1B, ASc2W = _aSc2W, ASc2B = _aSc2B,
                Wire = UltraWirePolicy.CaptureBundle(),
                Nav = UltraNavPolicy.CaptureBundle(),
            };
        }

        private static void ApplyCachedModel(CachedModel m)
        {
            _vocab = m.Vocab; _emb = m.Emb; _msd = m.Msd; _mcd = m.Mcd; _h = m.H;
            _itemEmb = m.ItemEmb; _enc0W = m.Enc0W; _enc0B = m.Enc0B; _enc2W = m.Enc2W; _enc2B = m.Enc2B;
            _sc0W = m.Sc0W; _sc0B = m.Sc0B; _sc2W = m.Sc2W; _sc2B = m.Sc2B;
            EnsureUmacScratch();
            _attLoaded = m.AttLoaded; _attFlags = m.AttFlags;
            _aAK = m.AAK; _aAV = m.AAV; _aSqW = m.ASqW; _aSqB = m.ASqB;
            _aEnc0W = m.AEnc0W; _aEnc0B = m.AEnc0B; _aEnc1W = m.AEnc1W; _aEnc1B = m.AEnc1B;
            _aCqW = m.ACqW; _aCqU = m.ACqU; _aCqB = m.ACqB;
            _aSc0W = m.ASc0W; _aSc0B = m.ASc0B; _aSc1W = m.ASc1W; _aSc1B = m.ASc1B; _aSc2W = m.ASc2W; _aSc2B = m.ASc2B;
            if (_attLoaded) EnsureUattScratch();
            UltraWirePolicy.ApplyBundle(m.Wire);
            UltraNavPolicy.ApplyBundle(m.Nav);
            _loaded = true;
        }

        private static void EnsureUmacScratch()
        {
            int encDim = _msd + 2 * _emb;
            if (_umacEncIn == null || _umacEncIn.Length != encDim) _umacEncIn = new float[encDim];
            if (_umacH1 == null || _umacH1.Length != _h) _umacH1 = new float[_h];
            if (_umacE == null || _umacE.Length != _h) _umacE = new float[_h];
            int scDim = _h + _emb + _mcd;
            if (_umacScIn == null || _umacScIn.Length != scDim) _umacScIn = new float[scDim];
            if (_logitsBuf == null || _logitsBuf.Length < 64) _logitsBuf = new float[64];
        }

        private static void EnsureUattScratch()
        {
            if (_qSt == null) _qSt = new float[AttD];
            if (_encAIn == null) _encAIn = new float[AttEncIn];
            if (_hA0 == null) _hA0 = new float[AttHEnc];
            if (_hSt == null) _hSt = new float[AttHCtx];
            if (_qCtx == null) _qCtx = new float[AttD];
            if (_cqIn == null) _cqIn = new float[AttCqIn];
            if (_qC == null) _qC = new float[AttD];
            if (_scAIn == null) _scAIn = new float[AttScIn];
            if (_sA0 == null) _sA0 = new float[AttHEnc];
            if (_sA1 == null) _sA1 = new float[AttHSc1];
        }

        private static string[] ResolveCandidateResources(UltraProfile profile, int band)
        {
            switch (profile)
            {
                case UltraProfile.ForceMax:
                    return new[] { "rl_macro_ultra_max" };
                case UltraProfile.Low:
                    return new[] { "rl_macro_ultra_low", "rl_macro_ultra_max" };
                case UltraProfile.HighMax:
                case UltraProfile.Band10:
                    return new[] { "rl_macro_ultra_d10", "rl_macro_ultra_high_max", "rl_macro_ultra_max" };
                case UltraProfile.Band0:
                    return new[] { "rl_macro_ultra_d0", "rl_macro_ultra_max" };
                case UltraProfile.Band1_3:
                    return new[] { "rl_macro_ultra_d1_3", "rl_macro_ultra_max" };
                case UltraProfile.Band4_6:
                    return new[] { "rl_macro_ultra_d4_6", "rl_macro_ultra_max" };
                case UltraProfile.Band7_9:
                    return new[] { "rl_macro_ultra_d7_9", "rl_macro_ultra_max" };
                default: // UltraProfile.Max = 難易度帯自動選択
                    if (band == 4)
                        return new[] { "rl_macro_ultra_d10", "rl_macro_ultra_high_max", "rl_macro_ultra_max" };
                    return new[] { BandResourceName(band), "rl_macro_ultra_max" };
            }
        }

        /// <summary>指定プロファイルの重みを読み込む (difficulty=0 互換エントリ)。未配置なら Max へフォールバック。成功時 true。</summary>
        public static bool EnsureLoaded(UltraProfile profile = UltraProfile.Max)
            => EnsureLoadedForDifficulty(profile, 0);

        /// <summary>プロファイルと難易度 (0..10) に対応する帯別重みをロードする (RAM キャッシュにより周回中の帯切替はゼロ割当・O(1))。</summary>
        public static bool EnsureLoadedForDifficulty(UltraProfile profile, int difficulty)
        {
            int band = DifficultyBandOf(difficulty);
            string[] candidates = ResolveCandidateResources(profile, band);
            for (int i = 0; i < candidates.Length; i++)
            {
                string resName = candidates[i];
                if (_missingResources.Contains(resName)) continue;

                if (_modelCache.TryGetValue(resName, out var cached))
                {
                    if (!_loaded || !string.Equals(LoadedResourceName, resName, StringComparison.Ordinal))
                        ApplyCachedModel(cached);
                    LoadedProfile = profile;
                    LoadedBand = band;
                    LoadedResourceName = resName;
                    return true;
                }

                byte[] raw = ReadBytes(resName);
                if (raw == null || raw.Length < UltraWirePolicy.ExpectedUmacBytes)
                {
                    _missingResources.Add(resName);
                    continue;
                }
                if (!LoadFromRawBytes(raw, 0))
                {
                    Debug.LogError($"[UltraMacroPolicy] 重みヘッダ不正: {resName}.bytes");
                    _missingResources.Add(resName);
                    continue;
                }
                _modelCache[resName] = CaptureCurrentModel();
                LoadedProfile = profile;
                LoadedBand = band;
                LoadedResourceName = resName;
                return true;
            }
            Debug.LogWarning($"[UltraMacroPolicy] 重みファイルが見つからない: {candidates[0]}.bytes (profile={profile}, diff={difficulty})");
            return false;
        }

        /// <summary>メモリ上の複合 .bytes (UMAC + 任意順の UWIR / UNAV / UATT) を一括ロードする。</summary>
        public static bool LoadFromRawBytes(byte[] raw, int version = 0)
        {
            if (raw == null || raw.Length < UltraWirePolicy.ExpectedUmacBytes) return false;
            if (raw[0] != (byte)'U' || raw[1] != (byte)'M' || raw[2] != (byte)'A' || raw[3] != (byte)'C') return false;
            raw = MaybeRemapLegacyVocabBytes(raw);
            int vocab, emb, msd, mcd, h;
            float[] itemEmb, enc0W, enc0B, enc2W, enc2B, sc0W, sc0B, sc2W, sc2B;
            try
            {
                using (var ms = new MemoryStream(raw))
                using (var br = new BinaryReader(ms))
                {
                    br.ReadBytes(4);
                    vocab = br.ReadInt32();
                    emb   = br.ReadInt32();
                    msd   = br.ReadInt32();
                    mcd   = br.ReadInt32();
                    h     = br.ReadInt32();
                    if (vocab != 512 || emb != 32 || msd != 28 || mcd != 20 || h != 128) return false;
                    itemEmb = ReadFloats(br, vocab * emb);
                    enc0W   = ReadFloats(br, h * (msd + 2 * emb));
                    enc0B   = ReadFloats(br, h);
                    enc2W   = ReadFloats(br, h * h);
                    enc2B   = ReadFloats(br, h);
                    sc0W    = ReadFloats(br, h * (h + emb + mcd));
                    sc0B    = ReadFloats(br, h);
                    sc2W    = ReadFloats(br, h);
                    sc2B    = ReadFloats(br, 1);
                }
            }
            catch (EndOfStreamException)
            {
                return false;
            }

            // 検証・全読込が完了してから static 状態へ一括コミットする (破損ヘッダで既存正常重みを壊さない)
            _vocab = vocab; _emb = emb; _msd = msd; _mcd = mcd; _h = h;
            _itemEmb = itemEmb;
            _enc0W = enc0W; _enc0B = enc0B; _enc2W = enc2W; _enc2B = enc2B;
            _sc0W = sc0W; _sc0B = sc0B; _sc2W = sc2W; _sc2B = sc2B;

            EnsureUmacScratch();

            UltraWirePolicy.Clear();
            UltraNavPolicy.Clear();
            _attLoaded = false;
            _attFlags = 0;

            int off = UltraWirePolicy.ExpectedUmacBytes;
            while (off + 32 <= raw.Length)
            {
                byte b0 = raw[off], b1 = raw[off + 1], b2 = raw[off + 2], b3 = raw[off + 3];
                if (b0 == (byte)'U' && b1 == (byte)'W' && b2 == (byte)'I' && b3 == (byte)'R')
                {
                    if (off + UltraWirePolicy.ExpectedUwirBytes > raw.Length) break;
                    UltraWirePolicy.LoadFromBytes(raw, off, version);
                    off += UltraWirePolicy.ExpectedUwirBytes;
                }
                else if (b0 == (byte)'U' && b1 == (byte)'N' && b2 == (byte)'A' && b3 == (byte)'V')
                {
                    if (off + UltraNavPolicy.ExpectedUnavBytes > raw.Length) break;
                    UltraNavPolicy.LoadFromBytes(raw, off, version);
                    off += UltraNavPolicy.ExpectedUnavBytes;
                }
                else if (b0 == (byte)'U' && b1 == (byte)'A' && b2 == (byte)'T' && b3 == (byte)'T')
                {
                    if (off + ExpectedUattBytes > raw.Length) break;
                    if (!LoadUattChunk(raw, off)) break;
                    off += ExpectedUattBytes;
                }
                else break;
            }

            LoadedResourceName = "<raw>";
            LoadedBand = -1;
            _loaded = true;
            return true;
        }

        private static bool LoadUattChunk(byte[] raw, int offset)
        {
            using (var ms = new MemoryStream(raw, offset, ExpectedUattBytes, false))
            using (var br = new BinaryReader(ms))
            {
                br.ReadBytes(4);
                int fmtVer = br.ReadInt32();
                int flags  = br.ReadInt32();
                int vocab  = br.ReadInt32();
                int dModel = br.ReadInt32();
                int nHeads = br.ReadInt32();
                int hEnc   = br.ReadInt32();
                int hCtx   = br.ReadInt32();
                if (fmtVer != 1 || vocab != 512 || dModel != AttD || nHeads != AttHeads || hEnc != AttHEnc || hCtx != AttHCtx)
                    return false;
                _attFlags = flags;
                _aAK    = ReadFloats(br, 512 * AttD);
                _aAV    = ReadFloats(br, 512 * AttD);
                _aSqW   = ReadFloats(br, AttD * 28);
                _aSqB   = ReadFloats(br, AttD);
                _aEnc0W = ReadFloats(br, AttHEnc * AttEncIn);
                _aEnc0B = ReadFloats(br, AttHEnc);
                _aEnc1W = ReadFloats(br, AttHCtx * AttHEnc);
                _aEnc1B = ReadFloats(br, AttHCtx);
                _aCqW   = ReadFloats(br, AttD * AttCqIn);
                _aCqU   = ReadFloats(br, AttD * AttHCtx);
                _aCqB   = ReadFloats(br, AttD);
                _aSc0W  = ReadFloats(br, AttHEnc * AttScIn);
                _aSc0B  = ReadFloats(br, AttHEnc);
                _aSc1W  = ReadFloats(br, AttHSc1 * AttHEnc);
                _aSc1B  = ReadFloats(br, AttHSc1);
                _aSc2W  = ReadFloats(br, AttHSc1);
                _aSc2B  = ReadFloats(br, 1);
            }
            _qSt    = new float[AttD];
            _encAIn = new float[AttEncIn];
            _hA0    = new float[AttHEnc];
            _hSt    = new float[AttHCtx];
            _qCtx   = new float[AttD];
            _cqIn   = new float[AttCqIn];
            _qC     = new float[AttD];
            _scAIn  = new float[AttScIn];
            _sA0    = new float[AttHEnc];
            _sA1    = new float[AttHSc1];
            _attLoaded = true;
            return true;
        }

        private static float[] ReadFloats(BinaryReader br, int count)
        {
            var a = new float[count];
            for (int i = 0; i < count; i++) a[i] = br.ReadSingle();
            return a;
        }

        private static byte[] ReadBytes(string resName)
        {
            string file = resName + ".bytes";
            string p1 = Path.Combine(AppContext.BaseDirectory ?? "", "Resources", file);
            if (File.Exists(p1)) return File.ReadAllBytes(p1);
#if !HEADLESS
            var ta = Resources.Load<TextAsset>(resName);
            if (ta != null && ta.bytes != null && ta.bytes.Length > 0) return ta.bytes;
#endif
            if (!string.IsNullOrEmpty(Application.dataPath))
            {
                string p2 = Path.Combine(Application.dataPath, "Resources", file);
                if (File.Exists(p2)) return File.ReadAllBytes(p2);
            }
            return null;
        }

        // =====================================================================
        //  [C2] Legacy meta-board (73f5081b) -> Support-Axis 512-Vocab Remapper
        //  冪等性保証: 未使用パッシブ拡張スロット (503..509) が全て 0 なら既に新語彙とみなし無変換。
        //  旧 4 段階 GateRelicBoon (470..509) を持つ旧重みのみ 1 回だけ厳密パーミュテーションする。
        // =====================================================================

        private static readonly string[] LegacyRemovedPassives =
        {
            "万象の賽盆", "宿命の音叉", "小口の錠前", "揃いのメトロノーム", "擦り切れた賽袋",
            "曇りの合わせ鏡", "欠け目の見立て", "潮目の木札", "煙玉", "連勝の銀杯",
        };
        private static readonly HashSet<string> LegacyReusedSupportNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "轟きの鉄球", "追撃の弾帯", "進軍の角笛",
        };
        private static readonly string[] LegacyRemovedTerminals = { "役落とし", "賽振り台" };
        private static readonly HashSet<string> LegacyAddedTerminals = new HashSet<string>(StringComparer.Ordinal)
        {
            "号令の一矢", "装填台",
        };

        /// <summary>
        /// 旧 meta-board (73f5081b) 512 語彙で学習済みの 4 頭 .bytes を検出した場合のみ、
        /// 現 512 語彙 ID へ埋め込み行パーミュテーション再配置したコピーを返す (冪等: 既に新語彙なら無変換)。
        /// 継続パッシブ 216 品・継続端子 68×2 枚・武器/賽/消耗品・継続門恩恵 9×2 枠を完全移植し、
        /// 援護 26 秘宝・新端子 2×2 枚・門恩恵 rk=8 (484..485)・空き枠 503..509 をゼロ化する。
        /// </summary>
        public static byte[] MaybeRemapLegacyVocabBytes(byte[] raw)
        {
            if (raw == null || raw.Length < UltraWirePolicy.ExpectedUmacBytes) return raw;
            if (raw[0] != (byte)'U' || raw[1] != (byte)'M' || raw[2] != (byte)'A' || raw[3] != (byte)'C') return raw;
            var db = ItemSystem.ItemDatabase.Instance;
            if (db == null) return raw;

            var newPassives = new List<ItemSystem.CompleteItemData>();
            foreach (var it in db.GetAllItems())
                if (it != null && it.IsPassive && !string.IsNullOrEmpty(it.id)) newPassives.Add(it);
            newPassives.Sort((a, b) => StringComparer.Ordinal.Compare(a.id, b.id));
            int nPass = newPassives.Count;
            if (nPass <= 229) return raw;
            int freeStart = PassiveOverflowStart + (nPass - 229);
            if (freeStart >= PassiveOverflowEnd) return raw;

            // 冪等チェック: 空きスロット [freeStart..509] (現行 503..509) に非ゼロ埋め込みが残っていなければ既に新語彙
            bool isLegacy = HasNonZeroRows(raw, 24, 32, freeStart, PassiveOverflowEnd);
            if (!isLegacy)
            {
                int scan = UltraWirePolicy.ExpectedUmacBytes;
                while (scan + 32 <= raw.Length)
                {
                    byte b0 = raw[scan], b1 = raw[scan + 1], b2 = raw[scan + 2], b3 = raw[scan + 3];
                    if (b0 == (byte)'U' && b1 == (byte)'W' && b2 == (byte)'I' && b3 == (byte)'R' && scan + UltraWirePolicy.ExpectedUwirBytes <= raw.Length)
                    {
                        if (HasNonZeroRows(raw, scan + 32, 32, freeStart, PassiveOverflowEnd)) { isLegacy = true; break; }
                        scan += UltraWirePolicy.ExpectedUwirBytes;
                    }
                    else if (b0 == (byte)'U' && b1 == (byte)'N' && b2 == (byte)'A' && b3 == (byte)'V' && scan + UltraNavPolicy.ExpectedUnavBytes <= raw.Length)
                    {
                        if (HasNonZeroRows(raw, scan + 32, 32, freeStart, PassiveOverflowEnd)) { isLegacy = true; break; }
                        scan += UltraNavPolicy.ExpectedUnavBytes;
                    }
                    else if (b0 == (byte)'U' && b1 == (byte)'A' && b2 == (byte)'T' && b3 == (byte)'T' && scan + ExpectedUattBytes <= raw.Length)
                    {
                        if (HasNonZeroRows(raw, scan + 32, AttD, freeStart, PassiveOverflowEnd)
                            || HasNonZeroRows(raw, scan + 32 + 512 * AttD * 4, AttD, freeStart, PassiveOverflowEnd)) { isLegacy = true; break; }
                        scan += ExpectedUattBytes;
                    }
                    else break;
                }
            }
            if (!isLegacy) return raw;

            BuildLegacyVocabRemapPlan(newPassives, out int[] singleSrc, out int[] avgSrcA, out int[] avgSrcB);

            var dst = (byte[])raw.Clone();
            RemapEmbeddingMatrix(raw, dst, 24, 32, singleSrc, avgSrcA, avgSrcB);
            int off = UltraWirePolicy.ExpectedUmacBytes;
            while (off + 32 <= raw.Length)
            {
                byte b0 = raw[off], b1 = raw[off + 1], b2 = raw[off + 2], b3 = raw[off + 3];
                if (b0 == (byte)'U' && b1 == (byte)'W' && b2 == (byte)'I' && b3 == (byte)'R' && off + UltraWirePolicy.ExpectedUwirBytes <= raw.Length)
                {
                    RemapEmbeddingMatrix(raw, dst, off + 32, 32, singleSrc, avgSrcA, avgSrcB);
                    off += UltraWirePolicy.ExpectedUwirBytes;
                }
                else if (b0 == (byte)'U' && b1 == (byte)'N' && b2 == (byte)'A' && b3 == (byte)'V' && off + UltraNavPolicy.ExpectedUnavBytes <= raw.Length)
                {
                    RemapEmbeddingMatrix(raw, dst, off + 32, 32, singleSrc, avgSrcA, avgSrcB);
                    off += UltraNavPolicy.ExpectedUnavBytes;
                }
                else if (b0 == (byte)'U' && b1 == (byte)'A' && b2 == (byte)'T' && b3 == (byte)'T' && off + ExpectedUattBytes <= raw.Length)
                {
                    RemapEmbeddingMatrix(raw, dst, off + 32, AttD, singleSrc, avgSrcA, avgSrcB);
                    RemapEmbeddingMatrix(raw, dst, off + 32 + 512 * AttD * 4, AttD, singleSrc, avgSrcA, avgSrcB);
                    off += ExpectedUattBytes;
                }
                else break;
            }
            return dst;
        }

        private static bool HasNonZeroRows(byte[] raw, int matByteOff, int dim, int rowStart, int rowEnd)
        {
            int stride = dim * 4;
            for (int r = rowStart; r < rowEnd; r++)
            {
                int pos = matByteOff + r * stride;
                for (int j = 0; j < dim; j++)
                {
                    if (BitConverter.ToSingle(raw, pos + j * 4) != 0f) return true;
                }
            }
            return false;
        }

        private static void BuildLegacyVocabRemapPlan(
            List<ItemSystem.CompleteItemData> newPassives,
            out int[] singleSrc, out int[] avgSrcA, out int[] avgSrcB)
        {
            singleSrc = new int[512];
            avgSrcA = new int[512];
            avgSrcB = new int[512];
            for (int i = 0; i < 512; i++) singleSrc[i] = avgSrcA[i] = avgSrcB[i] = -1;

            // 1. 旧 73f5081b パッシブ 229 品の Ordinal ID (1..229) を再構成
            var oldPassiveSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var it in newPassives)
            {
                bool isSup = it.axis == ItemSystem.PassiveSkills.AxisRules.Support;
                if (!isSup || LegacyReusedSupportNames.Contains(it.id)) oldPassiveSet.Add(it.id);
            }
            foreach (var rem in LegacyRemovedPassives) oldPassiveSet.Add(rem);
            var oldPassList = new List<string>(oldPassiveSet);
            oldPassList.Sort(StringComparer.Ordinal);
            var oldPassTok = new Dictionary<string, int>(oldPassList.Count, StringComparer.Ordinal);
            for (int i = 0; i < oldPassList.Count && i < 229; i++) oldPassTok[oldPassList[i]] = i + 1;

            for (int i = 0; i < newPassives.Count; i++)
            {
                int dstTok = i < 229 ? (i + 1) : (PassiveOverflowStart + (i - 229));
                if (dstTok >= PassiveOverflowEnd) break;
                var it = newPassives[i];
                // 援護軸 26 秘宝 (新規 23 + 旧役から完全刷新の 3 品) はゼロ化、継続 216 品は完全移植
                if (it.axis == ItemSystem.PassiveSkills.AxisRules.Support) continue;
                if (oldPassTok.TryGetValue(it.id, out int srcTok)) singleSrc[dstTok] = srcTok;
            }

            // 2. 武器 (230..255)・賽 (256..275)・固定トークン (276..299, 466..469, 510..511)・消耗品 (440..465) は旧新同一順序
            for (int t = 230; t < 300; t++) singleSrc[t] = t;
            for (int t = 440; t < 470; t++) singleSrc[t] = t;
            singleSrc[510] = 510;
            singleSrc[511] = 511;

            // 3. 端子カード base (300..369) および強化＋ (370..439)
            var newTermSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in CombatSystem.TerminalCards.All)
                if (d != null && !string.IsNullOrEmpty(d.baseId)) newTermSet.Add(d.baseId);
            var newTermList = new List<string>(newTermSet);
            newTermList.Sort(StringComparer.Ordinal);

            var oldTermSet = new HashSet<string>(newTermSet, StringComparer.Ordinal);
            foreach (var addT in LegacyAddedTerminals) oldTermSet.Remove(addT);
            foreach (var remT in LegacyRemovedTerminals) oldTermSet.Add(remT);
            var oldTermList = new List<string>(oldTermSet);
            oldTermList.Sort(StringComparer.Ordinal);
            var oldTermTok = new Dictionary<string, int>(oldTermList.Count, StringComparer.Ordinal);
            for (int i = 0; i < oldTermList.Count && 300 + i < 370; i++) oldTermTok[oldTermList[i]] = 300 + i;

            for (int i = 0; i < newTermList.Count && 300 + i < 370; i++)
            {
                if (oldTermTok.TryGetValue(newTermList[i], out int srcTok))
                {
                    singleSrc[300 + i] = srcTok;
                    singleSrc[370 + i] = srcTok + 70;
                }
            }

            // 4. 門恩恵 GateRelicBoon: 旧 4 段階 470..509 -> 新 2 帯 470..489 (rk=8 役->援護のみゼロ化)
            for (int rk = 1; rk <= 10; rk++)
            {
                if (rk == GameLoop.GateBoons.KindRole) continue;
                int oldBase = 470 + (rk - 1) * 4;
                int newBase = 470 + (rk - 1) * 2;
                avgSrcA[newBase]     = oldBase;
                avgSrcB[newBase]     = oldBase + 1;
                avgSrcA[newBase + 1] = oldBase + 2;
                avgSrcB[newBase + 1] = oldBase + 3;
            }
        }

        private static void RemapEmbeddingMatrix(
            byte[] src, byte[] dst, int matByteOff, int dim,
            int[] singleSrc, int[] avgSrcA, int[] avgSrcB)
        {
            int stride = dim * 4;
            var tmp = new float[dim];
            for (int tok = 0; tok < 512; tok++)
            {
                int dstPos = matByteOff + tok * stride;
                int s = singleSrc[tok];
                if (s >= 0)
                {
                    Buffer.BlockCopy(src, matByteOff + s * stride, dst, dstPos, stride);
                }
                else if (avgSrcA[tok] >= 0 && avgSrcB[tok] >= 0)
                {
                    int posA = matByteOff + avgSrcA[tok] * stride;
                    int posB = matByteOff + avgSrcB[tok] * stride;
                    for (int j = 0; j < dim; j++)
                    {
                        float a = BitConverter.ToSingle(src, posA + j * 4);
                        float b = BitConverter.ToSingle(src, posB + j * 4);
                        tmp[j] = (a + b) * 0.5f;
                    }
                    Buffer.BlockCopy(tmp, 0, dst, dstPos, stride);
                }
                else
                {
                    Array.Clear(dst, dstPos, stride);
                }
            }
        }

        // =====================================================================
        //  512-Token Vocabulary Indexers (100% Ordinal-deterministic with GpuSim)
        // =====================================================================

        /// <summary>全パッシブ ID を Ordinal 昇順で 1..229 および 490..509 (最大 249 品) に割り当てる。</summary>
        public static int PassiveIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_passiveIdx == null)
            {
                _passiveIdx = new Dictionary<string, int>(StringComparer.Ordinal);
                var db = ItemSystem.ItemDatabase.Instance;
                var list = new List<string>();
                if (db != null)
                {
                    foreach (var it in db.GetAllItems())
                        if (it != null && it.IsPassive && !string.IsNullOrEmpty(it.id)) list.Add(it.id);
                }
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count; i++)
                {
                    if (i < 229)
                    {
                        _passiveIdx[list[i]] = i + 1;
                    }
                    else
                    {
                        int tok = PassiveOverflowStart + (i - 229);
                        if (tok >= PassiveOverflowEnd) break;
                        _passiveIdx[list[i]] = tok;
                    }
                }
            }
            return _passiveIdx.TryGetValue(id, out int idx) ? idx : 0;
        }

        /// <summary>全武器 ID × plus (0/1) を Ordinal 昇順で 230..255 に割り当てる。</summary>
        public static int WeaponTokenIndex(string id, int plus)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_weaponOrd == null)
            {
                _weaponOrd = new Dictionary<string, int>(StringComparer.Ordinal);
                var db = ItemSystem.ItemDatabase.Instance;
                var list = new List<string>();
                if (db != null)
                {
                    foreach (var it in db.GetAllItems())
                        if (it != null && it.category == ItemSystem.ItemCategory.Weapon && !string.IsNullOrEmpty(it.id)) list.Add(it.id);
                }
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count && 230 + i * 2 + 1 < 256; i++) _weaponOrd[list[i]] = i;
            }
            return _weaponOrd.TryGetValue(id, out int ord) ? (230 + ord * 2 + (plus > 0 ? 1 : 0)) : 0;
        }

        /// <summary>全賽 ID を Ordinal 昇順で 256..275 に割り当てる。</summary>
        public static int DieTokenIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_dieOrd == null)
            {
                _dieOrd = new Dictionary<string, int>(StringComparer.Ordinal);
                var db = ItemSystem.ItemDatabase.Instance;
                var list = new List<string>();
                if (db != null)
                {
                    foreach (var it in db.GetAllItems())
                        if (it != null && it.category == ItemSystem.ItemCategory.Dice && !string.IsNullOrEmpty(it.id)) list.Add(it.id);
                }
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count && 256 + i < 280; i++) _dieOrd[list[i]] = 256 + i;
            }
            return _dieOrd.TryGetValue(id, out int tok) ? tok : 0;
        }

        /// <summary>全端子 baseId を Ordinal 昇順で 300..369 に割り当てる。</summary>
        public static int TerminalIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_terminalIdx == null)
            {
                _terminalIdx = new Dictionary<string, int>(StringComparer.Ordinal);
                var set = new HashSet<string>(StringComparer.Ordinal);
                foreach (var d in CombatSystem.TerminalCards.All)
                    if (d != null && !string.IsNullOrEmpty(d.baseId)) set.Add(d.baseId);
                var list = new List<string>(set);
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count && 300 + i < 370; i++) _terminalIdx[list[i]] = 300 + i;
            }
            var def = CombatSystem.TerminalCards.Get(id);
            string key = def != null && !string.IsNullOrEmpty(def.baseId) ? def.baseId : id;
            return _terminalIdx.TryGetValue(key, out int idx) ? idx : 0;
        }

        /// <summary>素の端子は 300..369、強化済み「＋」端子は 370..439 に割り当てる。</summary>
        public static int TerminalFullIndex(string id)
        {
            int bIdx = TerminalIndex(id);
            if (bIdx < 300 || bIdx >= 370) return 0;
            var def = CombatSystem.TerminalCards.Get(id);
            return (def != null && def.upgraded) ? (bIdx + 70) : bIdx;
        }

        /// <summary>全消耗品 ID を Ordinal 昇順で 440..465 に割り当てる。</summary>
        public static int ConsumableIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            EnsureConsumableTable();
            return _consumableIdx.TryGetValue(id, out int idx) ? idx : 0;
        }

        private static void EnsureConsumableTable()
        {
            if (_consumableIdx != null) return;
            _consumableIdx = new Dictionary<string, int>(StringComparer.Ordinal);
            var db = ItemSystem.ItemDatabase.Instance;
            var list = new List<string>();
            if (db != null)
            {
                foreach (var it in db.GetAllItems())
                    if (it != null && it.IsConsumable && !string.IsNullOrEmpty(it.id)) list.Add(it.id);
            }
            list.Sort(StringComparer.Ordinal);
            _numConsTypes = Math.Min(list.Count, 26); // 440..465 (466..469 reserved for Challenge/Sin tokens)
            for (int i = 0; i < _numConsTypes; i++) _consumableIdx[list[i]] = 440 + i;
        }

        public static int GateRelicBoonToken(int rk, int rt)
        {
            if (rk < 1 || rk > 10) return 0;
            int band = rt >= 2 ? 1 : 0; // 0: BRONZE/SILVER, 1: GOLD/LEGENDARY -> 470..489
            return 470 + (rk - 1) * 2 + band;
        }

        public static int SinTokenOf(string kind)
        {
            switch (kind)
            {
                case MetaProgression.ChallengeCards.SinPride:    return TokSinPride;
                case MetaProgression.ChallengeCards.SinEnvy:     return TokSinEnvy;
                case MetaProgression.ChallengeCards.SinGreed:    return TokSinGreed;
                case MetaProgression.ChallengeCards.SinWrath:    return TokSinWrath;
                case MetaProgression.ChallengeCards.SinSloth:    return TokSinSloth;
                case MetaProgression.ChallengeCards.SinGluttony: return TokSinGluttony;
                case MetaProgression.ChallengeCards.SinLust:     return TokSinLust;
                default: return 0;
            }
        }

        /// <summary>
        /// 所持中の大罪 (276..279, 466..468) と Tier III 圧力トークン (469) を正規順で追記する。
        /// diff == 0 では 0 トークン (1 ビット無変更)。 GpuSim.UltraGpu / UltraWireGpu / UltraNavGpu と要素・順序とも 1 ビット完全一致。
        /// </summary>
        public static void AppendChallengeTokens(GameLoop.RunState run, List<int> owned, int cap)
        {
            if (run == null || run.challengeDifficulty <= 0 || run.challengePicks == null || run.challengePicks.Count == 0) return;
            int sinMask = 0;
            bool hasTier3 = false;
            for (int i = 0; i < run.challengePicks.Count; i++)
            {
                MetaProgression.ChallengeCards.Split(run.challengePicks[i], out var deb, out _);
                if (deb == null) continue;
                if (deb.tier == 3 && !deb.isBuff) hasTier3 = true;
                switch (deb.kind)
                {
                    case MetaProgression.ChallengeCards.SinPride:    sinMask |= 1 << 0; break;
                    case MetaProgression.ChallengeCards.SinEnvy:     sinMask |= 1 << 1; break;
                    case MetaProgression.ChallengeCards.SinGreed:    sinMask |= 1 << 2; break;
                    case MetaProgression.ChallengeCards.SinWrath:    sinMask |= 1 << 3; break;
                    case MetaProgression.ChallengeCards.SinSloth:    sinMask |= 1 << 4; break;
                    case MetaProgression.ChallengeCards.SinGluttony: sinMask |= 1 << 5; break;
                    case MetaProgression.ChallengeCards.SinLust:     sinMask |= 1 << 6; break;
                }
            }
            if ((sinMask & (1 << 0)) != 0 && owned.Count < cap) owned.Add(TokSinPride);
            if ((sinMask & (1 << 1)) != 0 && owned.Count < cap) owned.Add(TokSinEnvy);
            if ((sinMask & (1 << 2)) != 0 && owned.Count < cap) owned.Add(TokSinGreed);
            if ((sinMask & (1 << 3)) != 0 && owned.Count < cap) owned.Add(TokSinWrath);
            if ((sinMask & (1 << 4)) != 0 && owned.Count < cap) owned.Add(TokSinSloth);
            if ((sinMask & (1 << 5)) != 0 && owned.Count < cap) owned.Add(TokSinGluttony);
            if ((sinMask & (1 << 6)) != 0 && owned.Count < cap) owned.Add(TokSinLust);
            if (hasTier3 && owned.Count < cap) owned.Add(TokChalTier3);
        }

        /// <summary>
        /// 所持トークン列を構築する。includeExtended=false なら従来通りパッシブのみ (最大 64)、
        /// includeExtended=true なら パッシブ + 武器 + 賽 + [挑戦/大罪(FlagChallenge&diff>0)] + 消耗品 (Ordinal順・各4個上限) + 山札端子(＋識別) + 門恩恵 (最大 128)。
        /// GpuSim.UltraGpu.PutState と要素・順序とも 1 ビット完全一致する。
        /// </summary>
        public static List<int> BuildOwnedIds(GameLoop.RunState run, bool includeExtended)
        {
            int cap = includeExtended ? 128 : 64;
            var owned = new List<int>(includeExtended ? 64 : 32);
            if (run == null) return owned;

            if (run.ownedPassiveItems != null)
            {
                for (int i = 0; i < run.ownedPassiveItems.Count; i++)
                {
                    int idx = PassiveIndex(run.ownedPassiveItems[i]);
                    if (idx > 0 && owned.Count < cap) owned.Add(idx);
                }
            }
            if (!includeExtended) return owned;

            int wTok = WeaponTokenIndex(run.equippedWeaponId, run.weaponPlus);
            if (wTok > 0 && owned.Count < cap) owned.Add(wTok);

            int dTok = DieTokenIndex(GameLoop.EquippedDie.IdOf(run));
            if (dTok > 0 && owned.Count < cap) owned.Add(dTok);

            if (UnshackledChallenge && run.challengeDifficulty > 0)
                AppendChallengeTokens(run, owned, cap);

            EnsureConsumableTable();
            if (run.ownedConsumables != null && run.ownedConsumables.Count > 0 && _numConsTypes > 0)
            {
                if (_consCntBuf == null || _consCntBuf.Length < _numConsTypes) _consCntBuf = new int[32];
                else Array.Clear(_consCntBuf, 0, _numConsTypes);
                for (int i = 0; i < run.ownedConsumables.Count; i++)
                {
                    if (_consumableIdx.TryGetValue(run.ownedConsumables[i], out int cTok))
                    {
                        int ord = cTok - 440;
                        if (ord >= 0 && ord < _numConsTypes) _consCntBuf[ord]++;
                    }
                }
                for (int ord = 0; ord < _numConsTypes; ord++)
                {
                    int c = _consCntBuf[ord];
                    if (c > 4) c = 4;
                    for (int k = 0; k < c && owned.Count < cap; k++) owned.Add(440 + ord);
                }
            }

            if (run.terminalDeck != null)
            {
                for (int i = 0; i < run.terminalDeck.Count && owned.Count < cap; i++)
                {
                    int tTok = TerminalFullIndex(run.terminalDeck[i]);
                    if (tTok > 0) owned.Add(tTok);
                }
            }

            if (run.gateBoon != 0)
            {
                if (GameLoop.GateBoons.BloodAtk(run.gateBoon) > 0 && owned.Count < cap)
                    owned.Add(TokGateBoonBlood);
                int rk = GameLoop.GateBoons.RelicKind(run.gateBoon);
                if (rk >= 1 && rk <= 10 && owned.Count < cap)
                    owned.Add(GateRelicBoonToken(rk, GameLoop.GateBoons.RelicTier(run.gateBoon)));
                if ((GameLoop.GateBoons.StageShield(run.gateBoon) > 0 || GameLoop.GateBoons.StageCharge(run.gateBoon) > 0) && owned.Count < cap)
                    owned.Add(TokGateBoonTransfer);
            }
            return owned;
        }

        // =====================================================================
        //  1-Bit Deterministic Math (GpuSim.UltraMath.ExpD / TanhF と同一式)
        // =====================================================================
        private const double InvLn2 = 1.44269504088896340736;
        private const double Ln2H   = 0.6931471805599453094;
        private const double Ln2L   = 2.319046813846299558e-17;

        public static double ExpD(double x)
        {
            if (x < -708.0) return 0.0;
            if (x > 709.0) return double.PositiveInfinity;
            if (x == 0.0) return 1.0;
            double kf = Math.Floor(x * InvLn2 + 0.5);
            int k = (int)kf;
            double r = (x - kf * Ln2H) - kf * Ln2L;
            double p = 1.0 + r * (1.0 + r * (0.5 + r * (0.16666666666666666 + r * (0.041666666666666664
                + r * (0.008333333333333333 + r * (0.001388888888888889 + r * (0.0001984126984126984
                + r * (2.48015873015873e-5 + r * (2.7557319223985893e-6 + r * (2.755731922398589e-7
                + r * (2.505210838544172e-8 + r * (2.08767569878681e-9 + r * 1.6059043836821613e-10))))))))))));
            return p * BitConverter.Int64BitsToDouble((long)(((ulong)(k + 1023)) << 52));
        }

        private static double TanhD(double x)
        {
            if (x >= 19.1) return 1.0;
            if (x <= -19.1) return -1.0;
            double u = 2.0 * x;
            double au = u < 0.0 ? -u : u;
            if (au <= 0.35)
            {
                double em1 = u * (1.0 + u * (0.5 + u * (0.16666666666666666 + u * (0.041666666666666664
                    + u * (0.008333333333333333 + u * (0.001388888888888889 + u * (0.0001984126984126984
                    + u * (2.48015873015873e-5 + u * (2.7557319223985893e-6 + u * (2.755731922398589e-7
                    + u * (2.505210838544172e-8 + u * 2.08767569878681e-9)))))))))));
                return em1 / (em1 + 2.0);
            }
            if (u > 0.0) { double e = ExpD(-u); return (1.0 - e) / (1.0 + e); }
            else         { double e = ExpD(u);  return (e - 1.0) / (e + 1.0); }
        }

        public static float TanhF(float x)
        {
            if (x >= 10.0f) return 1.0f;
            if (x <= -10.0f) return -1.0f;
            return (float)TanhD((double)x);
        }

        /// <summary>候補ごとのロジットを logits[0..cands.Count-1] に書き出す (UMAC + UATT 残差統合)。</summary>
        public static void EvalLogits(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, float[] logits)
        {
            int nCand = cands.Count;
            int emb = _emb, msd = _msd, mcd = _mcd, h = _h;

            // ── 1. UMAC 基幹 (パッシブ 1..229, 490..509 のみ mean+max 集約で既存重みと完全互換) ──
            var encIn = _umacEncIn;
            Array.Clear(encIn, 0, encIn.Length);
            int stCopy = Math.Min(msd, state.Length);
            for (int i = 0; i < stCopy; i++) encIn[i] = state[i];

            int oCnt = 0;
            int nOwnedRaw = ownedIds != null ? Math.Min(ownedIds.Count, _attLoaded ? 128 : 64) : 0;
            if (nOwnedRaw > 0)
            {
                for (int j = 0; j < emb; j++) encIn[msd + emb + j] = float.NegativeInfinity;
                for (int k = 0; k < nOwnedRaw; k++)
                {
                    int oid = ownedIds[k];
                    bool umacValidOwn = _attLoaded ? IsPassiveToken(oid) : (oid > 0 && oid < _vocab);
                    if (!umacValidOwn) continue;
                    int off = oid * emb;
                    for (int j = 0; j < emb; j++)
                    {
                        float v = _itemEmb[off + j];
                        encIn[msd + j] += v;
                        if (v > encIn[msd + emb + j]) encIn[msd + emb + j] = v;
                    }
                    oCnt++;
                }
            }
            if (oCnt > 0)
            {
                float inv = 1f / oCnt;
                for (int j = 0; j < emb; j++) encIn[msd + j] *= inv;
            }
            else
            {
                for (int j = 0; j < emb; j++) encIn[msd + emb + j] = 0f;
            }

            int encInDim = msd + 2 * emb;
            for (int r = 0; r < h; r++)
            {
                float acc = _enc0B[r];
                int row = r * encInDim;
                for (int c = 0; c < encInDim; c++) acc += _enc0W[row + c] * encIn[c];
                _umacH1[r] = TanhF(acc);
            }
            for (int r = 0; r < h; r++)
            {
                float acc = _enc2B[r];
                int row = r * h;
                for (int c = 0; c < h; c++) acc += _enc2W[row + c] * _umacH1[c];
                _umacE[r] = TanhF(acc);
            }

            int scInDim = h + emb + mcd;
            var scIn = _umacScIn;
            for (int i = 0; i < h; i++) scIn[i] = _umacE[i];

            for (int ci = 0; ci < nCand; ci++)
            {
                var cf = cands[ci];
                float f0 = cf.Length > 0 ? cf[0] : 0f;
                float f19 = cf.Length > 19 ? cf[19] : 0f;

                if (_attLoaded && (f0 < -1.1f || f0 == 0.125f))
                {
                    logits[ci] = f19;
                    continue;
                }

                int cid = (candIds != null && ci < candIds.Count) ? candIds[ci] : 0;
                bool umacValidCid = !_attLoaded
                    ? (cid > 0 && cid < _vocab)
                    : IsUmacCandToken(cid);
                if (umacValidCid)
                {
                    int off = cid * emb;
                    for (int j = 0; j < emb; j++) scIn[h + j] = _itemEmb[off + j];
                }
                else
                {
                    for (int j = 0; j < emb; j++) scIn[h + j] = 0f;
                }

                int cfLen = Math.Min(mcd, cf.Length);
                int maskAfter = (_attLoaded && f0 > 0f) ? 14 : mcd;
                for (int j = 0; j < mcd; j++)
                    scIn[h + emb + j] = (j < cfLen && j < maskAfter) ? cf[j] : 0f;

                float logit = _sc2B[0];
                for (int r = 0; r < h; r++)
                {
                    float acc = _sc0B[r];
                    int row = r * scInDim;
                    for (int c = 0; c < scInDim; c++) acc += _sc0W[row + c] * scIn[c];
                    logit += _sc2W[r] * TanhF(acc);
                }
                if (_attLoaded && f0 == 0.25f) logit += f19;
                logits[ci] = logit;
            }

            if (!_attLoaded) return;

            // ── 2. UATT Multi-Head Inventory Self-Summary + Candidate Cross-Attention ──
            for (int i = 0; i < 28; i++) _encAIn[i] = i < state.Length ? state[i] : 0f;
            for (int r = 0; r < AttD; r++)
            {
                float acc = _aSqB[r];
                int row = r * 28;
                for (int c = 0; c < 28; c++) acc += _aSqW[row + c] * _encAIn[c];
                _qSt[r] = acc * AttScale;
            }

            int validOwn = 0;
            for (int k = 0; k < nOwnedRaw; k++)
            {
                int oid = ownedIds[k];
                if (oid > 0 && oid < 512) validOwn++;
            }

            for (int hd = 0; hd < AttHeads; hd++)
            {
                int hBase = hd * AttHD;
                if (validOwn == 0)
                {
                    for (int d = 0; d < AttHD; d++) _encAIn[28 + hBase + d] = 0f;
                    _encAIn[28 + AttD + hd] = 0f;
                    continue;
                }
                float mx = float.NegativeInfinity;
                for (int k = 0; k < nOwnedRaw; k++)
                {
                    int oid = ownedIds[k];
                    if (oid <= 0 || oid >= 512) continue;
                    int ko = oid * AttD + hBase;
                    float s = 0f;
                    for (int d = 0; d < AttHD; d++) s += _qSt[hBase + d] * _aAK[ko + d];
                    if (s > mx) mx = s;
                }
                double z = 0.0;
                double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
                for (int k = 0; k < nOwnedRaw; k++)
                {
                    int oid = ownedIds[k];
                    if (oid <= 0 || oid >= 512) continue;
                    int ko = oid * AttD + hBase;
                    float s = 0f;
                    for (int d = 0; d < AttHD; d++) s += _qSt[hBase + d] * _aAK[ko + d];
                    double w = ExpD((double)(s - mx));
                    z += w;
                    a0 += w * _aAV[ko + 0]; a1 += w * _aAV[ko + 1]; a2 += w * _aAV[ko + 2]; a3 += w * _aAV[ko + 3];
                    a4 += w * _aAV[ko + 4]; a5 += w * _aAV[ko + 5]; a6 += w * _aAV[ko + 6]; a7 += w * _aAV[ko + 7];
                }
                double invZ = 1.0 / z;
                _encAIn[28 + hBase + 0] = (float)(a0 * invZ);
                _encAIn[28 + hBase + 1] = (float)(a1 * invZ);
                _encAIn[28 + hBase + 2] = (float)(a2 * invZ);
                _encAIn[28 + hBase + 3] = (float)(a3 * invZ);
                _encAIn[28 + hBase + 4] = (float)(a4 * invZ);
                _encAIn[28 + hBase + 5] = (float)(a5 * invZ);
                _encAIn[28 + hBase + 6] = (float)(a6 * invZ);
                _encAIn[28 + hBase + 7] = (float)(a7 * invZ);
                _encAIn[28 + AttD + hd] = mx;
            }

            for (int r = 0; r < AttHEnc; r++)
            {
                float acc = _aEnc0B[r];
                int row = r * AttEncIn;
                for (int c = 0; c < AttEncIn; c++) acc += _aEnc0W[row + c] * _encAIn[c];
                _hA0[r] = acc > 0f ? acc : 0f;
            }
            for (int r = 0; r < AttHCtx; r++)
            {
                float acc = _aEnc1B[r];
                int row = r * AttHEnc;
                for (int c = 0; c < AttHEnc; c++) acc += _aEnc1W[row + c] * _hA0[c];
                _hSt[r] = acc > 0f ? acc : 0f;
            }
            for (int r = 0; r < AttD; r++)
            {
                float acc = _aCqB[r];
                int row = r * AttHCtx;
                for (int c = 0; c < AttHCtx; c++) acc += _aCqU[row + c] * _hSt[c];
                _qCtx[r] = acc;
            }

            for (int i = 0; i < AttHCtx; i++) _scAIn[i] = _hSt[i];

            for (int ci = 0; ci < nCand; ci++)
            {
                int cid = (candIds != null && ci < candIds.Count) ? candIds[ci] : 0;
                if (cid > 0 && cid < 512)
                {
                    int vo = cid * AttD;
                    for (int j = 0; j < AttD; j++)
                    {
                        float v = _aAV[vo + j];
                        _cqIn[j] = v;
                        _scAIn[AttHCtx + j] = v;
                    }
                }
                else
                {
                    for (int j = 0; j < AttD; j++) { _cqIn[j] = 0f; _scAIn[AttHCtx + j] = 0f; }
                }

                var cf = cands[ci];
                int cfLen = Math.Min(20, cf.Length);
                for (int j = 0; j < 20; j++)
                {
                    float fv = j < cfLen ? cf[j] : 0f;
                    _cqIn[AttD + j] = fv;
                    _scAIn[AttHCtx + AttD + j] = fv;
                }

                for (int r = 0; r < AttD; r++)
                {
                    float acc = _qCtx[r];
                    int row = r * AttCqIn;
                    for (int c = 0; c < AttCqIn; c++) acc += _aCqW[row + c] * _cqIn[c];
                    _qC[r] = acc * AttScale;
                }

                int attOutOff = AttHCtx + AttD + 20;      // 212
                int maxSynOff = attOutOff + AttD;         // 276
                int sumSynOff = maxSynOff + AttHeads;     // 284

                for (int hd = 0; hd < AttHeads; hd++)
                {
                    int hBase = hd * AttHD;
                    if (validOwn == 0)
                    {
                        for (int d = 0; d < AttHD; d++) _scAIn[attOutOff + hBase + d] = 0f;
                        _scAIn[maxSynOff + hd] = 0f;
                        _scAIn[sumSynOff + hd] = 0f;
                        continue;
                    }
                    float mx = float.NegativeInfinity;
                    float posSum = 0f;
                    for (int k = 0; k < nOwnedRaw; k++)
                    {
                        int oid = ownedIds[k];
                        if (oid <= 0 || oid >= 512) continue;
                        int ko = oid * AttD + hBase;
                        float s = 0f;
                        for (int d = 0; d < AttHD; d++) s += _qC[hBase + d] * _aAK[ko + d];
                        if (s > mx) mx = s;
                        if (s > 0f) posSum += s;
                    }
                    double z = 0.0;
                    double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
                    for (int k = 0; k < nOwnedRaw; k++)
                    {
                        int oid = ownedIds[k];
                        if (oid <= 0 || oid >= 512) continue;
                        int ko = oid * AttD + hBase;
                        float s = 0f;
                        for (int d = 0; d < AttHD; d++) s += _qC[hBase + d] * _aAK[ko + d];
                        double w = ExpD((double)(s - mx));
                        z += w;
                        a0 += w * _aAV[ko + 0]; a1 += w * _aAV[ko + 1]; a2 += w * _aAV[ko + 2]; a3 += w * _aAV[ko + 3];
                        a4 += w * _aAV[ko + 4]; a5 += w * _aAV[ko + 5]; a6 += w * _aAV[ko + 6]; a7 += w * _aAV[ko + 7];
                    }
                    double invZ = 1.0 / z;
                    _scAIn[attOutOff + hBase + 0] = (float)(a0 * invZ);
                    _scAIn[attOutOff + hBase + 1] = (float)(a1 * invZ);
                    _scAIn[attOutOff + hBase + 2] = (float)(a2 * invZ);
                    _scAIn[attOutOff + hBase + 3] = (float)(a3 * invZ);
                    _scAIn[attOutOff + hBase + 4] = (float)(a4 * invZ);
                    _scAIn[attOutOff + hBase + 5] = (float)(a5 * invZ);
                    _scAIn[attOutOff + hBase + 6] = (float)(a6 * invZ);
                    _scAIn[attOutOff + hBase + 7] = (float)(a7 * invZ);
                    _scAIn[maxSynOff + hd] = mx;
                    _scAIn[sumSynOff + hd] = posSum * 0.1f;
                }

                for (int r = 0; r < AttHEnc; r++)
                {
                    float acc = _aSc0B[r];
                    int row = r * AttScIn;
                    for (int c = 0; c < AttScIn; c++) acc += _aSc0W[row + c] * _scAIn[c];
                    _sA0[r] = acc > 0f ? acc : 0f;
                }
                for (int r = 0; r < AttHSc1; r++)
                {
                    float acc = _aSc1B[r];
                    int row = r * AttHEnc;
                    for (int c = 0; c < AttHEnc; c++) acc += _aSc1W[row + c] * _sA0[c];
                    _sA1[r] = acc > 0f ? acc : 0f;
                }
                float delta = _aSc2B[0];
                for (int r = 0; r < AttHSc1; r++) delta += _aSc2W[r] * _sA1[r];
                logits[ci] += delta;
            }
        }

        /// <summary>候補集合から greedy (argmax) で 1 つ選ぶ。未ロード時は botBest を返す。</summary>
        public static int Choose(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, int botBest)
        {
            if (!_loaded || cands == null || cands.Count == 0) return botBest;
            int n = cands.Count;
            if (_logitsBuf == null || _logitsBuf.Length < n) _logitsBuf = new float[n * 2];
            EvalLogits(state, ownedIds, candIds, cands, _logitsBuf);
            int best = 0;
            float bestLogit = _logitsBuf[0];
            for (int ci = 1; ci < n; ci++)
            {
                if (_logitsBuf[ci] > bestLogit) { bestLogit = _logitsBuf[ci]; best = ci; }
            }
            return best;
        }
    }
}
