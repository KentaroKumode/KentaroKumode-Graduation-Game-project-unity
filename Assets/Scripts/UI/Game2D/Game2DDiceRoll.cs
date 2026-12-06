using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>出目の面の絵と、 振る動き (2026-11-15・作者の案)。
    ///
    /// <para><b>面の絵</b>: 18×18 の板 (左右対称に点が並ぶ) に、 丸い点で目を打つ。 1〜9 まで。 形と点は全部の賽で同じで、 板の材質 (色と模様と照り) だけが
    /// いま装備している賽の種類で変わる (<see cref="DiceSkin"/>・表は Game2DDiceSkins)。 最初の賽は欠け・しみのある象牙色の板。
    /// 元は Game2D/Gui/battle_ui/die.png を取った 17×17 + 右と下の影。 影があると点が板の中心から半ドットずれ、 回すとぶれるので、
    /// 2026-11-16 に影をやめて 18×18 へ広げた (作者「右辺と下辺にシェーディング」「左右対称じゃない」)。</para>
    ///
    /// <para><b>振る動き</b> (2026-12-06・作者「3D 回転っぽく・目は正確でなくてよい・回る間は 2 倍」): 立方体を斜めの軸で回す。
    /// 回っている間は 2 倍の大きさで、 最後の 4 割で縮みながら止まる目が正面へ回り込む。 振っている間は画面の中央に並べる (BattleLcdLayout.RollPos)。
    /// 絵は描かず、 1 画素ごとに立方体へ線を飛ばして、 当たった面の絵 (<see cref="FaceImg"/>) から色を拾う。 色は板にある色だけ (混色なし)。
    /// 見本は Captures/dice_roll3d/ (big_b_hi)。 止まったら、 いつもの 18×18 の絵に戻る。</para></summary>
    public static class Game2DDiceRoll
    {
        public const int Face = 18;
        /// <summary>回っている立方体が届く範囲 (中心から・dot)。 2 倍の立方体 (辺 36) の対角の半分 31.2 より大きく。</summary>
        public const int Reach = 32;
        public const int TexSize = Reach * 2;

        // 動きの値 (見本 Captures/dice_roll3d/big_b_hi・2026-12-06)
        /// <summary>目の列の長さ − 1 (<see cref="MakeSeq"/>)。 最後が止まる目、 その前の 5 つが残りの 5 面の目。</summary>
        public const int Quarters = 7;
        /// <summary>最初のダイスが止まるまで (秒)。</summary>
        public const float Dur = 0.8f;
        /// <summary>後のダイスほど遅く止まる (秒・4 個目からは同じ)。</summary>
        public const float Stagger = 0.125f;
        /// <summary>減速の強さ。</summary>
        public const float Ease = 2.2f;
        /// <summary>コマ/秒。 作風の決まりは 8 だが、 この振りは作者の指定で 24 (2026-11-16)。</summary>
        public const int Fps = 24;
        /// <summary>回る回数。</summary>
        public const float Turns = 2f;
        /// <summary>回っている間の大きさ (倍) と、 縮み始める時 (0〜1)。</summary>
        public const float BigScale = 2f, ShrinkFrom = 0.6f;
        /// <summary>この時 (0〜1) まで残像でぼかす / この時から目の点を出す。 どちらも 0 = くっきり (作者の決定・2026-12-06。 見本の big_b_hi)。 残像の見本 (big_d_hi) は 0.8 と 0.55。</summary>
        public const float BlurUntil = 0f, PipsFrom = 0f;
        public static float DurOf(int i) => Dur + Stagger * Mathf.Clamp(i, 0, 3);

        // ── 面の絵 ──
        internal static readonly int[][] Pips =
        {
            new int[0], new[] { 4 }, new[] { 0, 8 }, new[] { 0, 4, 8 }, new[] { 0, 2, 6, 8 }, new[] { 0, 2, 4, 6, 8 },
            new[] { 0, 2, 3, 5, 6, 8 }, new[] { 0, 2, 3, 4, 5, 6, 8 }, new[] { 0, 1, 2, 3, 5, 6, 7, 8 }, new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 },
        };
        /// <summary>点 (4×4) の左上。 2・7・12 で、 左右の余白が 2 ドットずつ・真ん中の点の中心が板の中心 (9, 9)。</summary>
        internal static readonly int[] PipAt = { 2, 7, 12 };

        /// <summary>いま装備している賽の材質。</summary>
        private static DiceSkin Skin() => Game2DDiceSkins.Of(GameLoop.EquippedDie.IdOf(GameLoop.GameManager.Instance?.Run));

        /// <summary>出目 v (1〜9) の面の絵 (18×18・上の行から)。 板はいま装備している賽の材質。 範囲の外の v は点の無い板。</summary>
        public static Color32[] FaceImg(int v) => Skin().Img(v);

        // ── 振る動き ──

        /// <summary>振る間に見せる目の列を作る (長さ <see cref="Quarters"/> + 1)。 最後が止まる目 final、 その前は faces からランダム (同じ目を続けない)。
        /// <see cref="Render"/> は最後を正面の面に、 先頭の 5 つを残りの面に使う。
        /// 見た目だけの乱数なので UnityEngine.Random を使う (GameRng は引かない)。</summary>
        public static int[] MakeSeq(int[] faces, int final)
        {
            var seq = new int[Quarters + 1]; seq[Quarters] = final; int next = final;
            for (int k = Quarters - 1; k >= 0; k--)
            {
                int v = next;
                for (int tries = 0; tries < 8; tries++)
                {
                    v = faces != null && faces.Length > 0 ? faces[Random.Range(0, faces.Length)] : Random.Range(1, 7);
                    if (v != next || (faces != null && faces.Length == 1)) break;
                }
                seq[k] = v; next = v;
            }
            return seq;
        }

        // 4×4 の並べ方 (ベイヤー)
        private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        private static readonly Vector3 Axis = new Vector3(1f, 0.8f, 0.25f).normalized;            // 回る軸 (斜め・3 面が見える)
        private static readonly Vector3 Light = new Vector3(-0.25f, -0.6f, -0.76f).normalized;    // 光の来る向き (上・少し左・手前)。 正面で止まった面は元の色のまま
        private static readonly Quaternion[] _rot = new Quaternion[4];

        /// <summary>残りの回転 (度)。 止まる時に 0 (止まる目が正面)。</summary>
        private static float AngleLeft(float tt, float dur) => Turns * 360f * Mathf.Pow(1f - Mathf.Clamp01(tt / dur), Ease);

        /// <summary>振っている 1 コマを dst (<see cref="TexSize"/> 四方・Texture2D の並び = 下の行から) へ描く。 t = 振り始めからの秒 (コマに丸めた値)、 dur = このダイスが止まるまでの秒。
        /// seq = <see cref="MakeSeq"/> の目の列 (最後が正面で止まる目・先頭の 5 つが残りの面)。 ccw = 逆に回す。
        ///
        /// <para><b>立方体</b>: 画素ごとに奥へ線を飛ばし、 回した箱のどの面のどこに当たるかを求めて、 その面の絵から色を拾う (最近傍)。
        /// 面の向きと光で明るさを 4 段: 元の色 / しみ色と灰の市松 / 灰 / 濃い灰。 板の欠けと点の色は変えない。</para>
        /// <para><b>残像</b>: 1 コマの間を 4 つに刻んだ姿のうち、 どれを見せるかを画素ごとに網点の順で決める (混色しない)。 粒は 2 dot。</para></summary>
        public static void Render(Color32[] dst, int[] seq, float t, float dur, bool ccw)
        {
            int n = TexSize, r = Reach; float k = Mathf.Clamp01(t / dur);
            float edge = Face * (k < ShrinkFrom ? BigScale : BigScale - (BigScale - 1f) * (k - ShrinkFrom) / (1f - ShrinkFrom)), h = edge * 0.5f;
            bool blur = k > 0f && k < BlurUntil, pips = k >= PipsFrom;
            for (int i = 0; i < 4; i++) _rot[i] = Quaternion.AngleAxis((ccw ? 1f : -1f) * AngleLeft(blur ? t - i / (3f * Fps) : t, dur), Axis);
            var skin = Skin(); var plate = skin.Cls(0); int last = seq.Length - 1;
            for (int py = -r; py < r; py++)
                for (int px = -r; px < r; px++)
                {
                    int o = (n - 1 - (py + r)) * n + (px + r); dst[o] = new Color32(0, 0, 0, 0);
                    var q = _rot[blur ? Bayer[(((py + r) >> 1) & 3) * 4 + (((px + r) >> 1) & 3)] / 4 : 0]; var qi = Quaternion.Inverse(q);
                    Vector3 org = qi * new Vector3(px + 0.5f, py + 0.5f, -200f), dir = qi * Vector3.forward;
                    float tn = float.NegativeInfinity, tf = float.PositiveInfinity; int ax = -1, sg = 0; bool miss = false;
                    for (int a = 0; a < 3; a++)
                    {
                        float oa = org[a], da = dir[a];
                        if (Mathf.Abs(da) < 1e-6f) { if (Mathf.Abs(oa) > h) miss = true; continue; }
                        float t1 = (-h - oa) / da, t2 = (h - oa) / da; int sign = -1;
                        if (t1 > t2) { float sw = t1; t1 = t2; t2 = sw; sign = 1; }
                        if (t1 > tn) { tn = t1; ax = a; sg = sign; }
                        if (t2 < tf) tf = t2;
                    }
                    if (miss || ax < 0 || tn > tf) continue;
                    Vector3 p = org + dir * tn;
                    // 面: 正面 (−z) が止まる目。 残りの 5 面は目の列の先頭から
                    int face = ax == 2 ? (sg < 0 ? last : 0) : ax == 0 ? (sg < 0 ? 1 : 2) : (sg < 0 ? 3 : 4);
                    float pu = ax == 0 ? p.z : p.x, pv = ax == 1 ? p.z : p.y;
                    int u = Mathf.Clamp((int)((pu + h) / edge * Face), 0, Face - 1), w = Mathf.Clamp((int)((pv + h) / edge * Face), 0, Face - 1);
                    int cls = skin.Cls(seq[Mathf.Min(face, last)])[w * Face + u];
                    if (!pips && (cls == DiceSkin.Pip || cls == DiceSkin.PipHi)) cls = plate[w * Face + u];
                    Vector3 nrm = Vector3.zero; nrm[ax] = sg; float lam = Vector3.Dot(q * nrm, Light);
                    dst[o] = skin.Color(cls, lam > 0.62f ? 0 : lam > 0.4f ? 1 : lam > 0.15f ? 2 : 3, ((((px + r) >> 1) + ((py + r) >> 1)) & 1) != 0);
                }
        }
    }

    /// <summary>賽 1 種類の材質 = 板の画素の種類 (18×18) と色。 表は <see cref="Game2DDiceSkins"/> (自動生成)。
    /// 画素の種類: 0 板 / 1 模様 / 2 影 / 3 欠け / 4 点 / 5 点の照り / 6 照り (光の当たる面だけ) / 7 光る所 (影の面でも光る)。</summary>
    public sealed class DiceSkin
    {
        public const int Pip = 4, PipHi = 5;
        private readonly bool _matte; private readonly string _plate;
        private readonly Color32[] _c = new Color32[9];      // 板・模様・影・濃い影・欠け・点・点の照り・照り・光る所
        private readonly Color32 _stain2;                      // 影の面の模様
        private readonly byte[][] _cls = new byte[10][]; private readonly Color32[][] _img = new Color32[10][];

        public DiceSkin(bool matte, string plate, params byte[] rgb)
        {
            _matte = matte; _plate = plate;
            for (int i = 0; i < 9; i++) _c[i] = new Color32(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2], 255);
            _stain2 = new Color32((byte)(_c[1].r * 0.62f), (byte)(_c[1].g * 0.62f), (byte)(_c[1].b * 0.62f), 255);
        }

        /// <summary>出目 v の面の画素の種類 (18×18・上の行から)。 範囲の外の v は点の無い板。</summary>
        public byte[] Cls(int v)
        {
            if (v < 1 || v >= _cls.Length) v = 0;
            if (_cls[v] != null) return _cls[v];
            int n = Game2DDiceRoll.Face; var a = new byte[n * n];
            for (int i = 0; i < a.Length; i++) a[i] = (byte)(_plate[i] - '0');
            foreach (int k in Game2DDiceRoll.Pips[v])
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        if ((x == 0 || x == 3) && (y == 0 || y == 3)) continue;      // 角を落として丸く
                        a[(Game2DDiceRoll.PipAt[k / 3] + y) * n + Game2DDiceRoll.PipAt[k % 3] + x] = (byte)(x == 2 && y == 2 ? PipHi : Pip);      // 右下に 1 dot の照り
                    }
            return _cls[v] = a;
        }

        /// <summary>止まった出目 v の絵 (正面 = いちばん明るい段)。</summary>
        public Color32[] Img(int v)
        {
            if (v < 1 || v >= _img.Length) v = 0;
            if (_img[v] != null) return _img[v];
            var cl = Cls(v); var a = new Color32[cl.Length];
            for (int i = 0; i < a.Length; i++) a[i] = Color(cl[i], 0, false);
            return _img[v] = a;
        }

        /// <summary>画素の色。 tier = 面の暗さ (0 明るい 〜 3 暗い)、 odd = 2 dot の市松のどちらか (ざらついた面の影の境目)。 混色はしない。</summary>
        public Color32 Color(int cls, int tier, bool odd)
        {
            switch (cls)
            {
                case 3: return _c[4];
                case Pip: return _c[5];
                case PipHi: return _c[6];
                case 6: return tier == 0 ? _c[7] : _c[tier - 1];
                case 7: return _c[8];
            }
            if (_matte)
            {
                if (cls == 2 || tier == 2) return _c[2];
                return tier == 0 ? _c[cls] : tier == 1 ? (odd ? _c[1] : _c[2]) : _c[3];
            }
            // 硬い面: 影は平塗り。 模様の色を板の影に使わない (色相の違う模様で影の面が丸ごと染まる)
            if (cls == 1) return tier == 0 ? _c[1] : tier == 1 ? _stain2 : _c[3];
            return _c[cls == 0 ? (tier == 0 ? 0 : tier == 1 ? 2 : 3) : (tier == 0 ? 2 : 3)];
        }
    }
}
