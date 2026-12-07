using UnityEditor;
using UnityEngine;

namespace AutoTest.EditorTools
{
    /// <summary><c>Assets/Resources/Game2D/Icons/Items/</c> 配下の png へインポート設定を自動適用する。
    ///
    /// <para><b>なぜ自動か。</b> アイコンは 16x16 (武器のみ 32x32) のドット絵で、
    /// 既定のインポート設定 (Bilinear + 圧縮) だと<b>輪郭がぼやけて色も濁る</b>。
    /// 132 枚を手で設定するのは現実的でなく、 しかも 1 枚でも設定漏れがあると
    /// そこだけ見た目が違うという読みにくい不具合になる。 追加される画像にも自動でかかる。</para>
    ///
    /// <para><b>PPU=32 は規約</b> (CLAUDE.md / docs GAME.md §2-3)。 ここで勝手に変えないこと。
    /// 16x16 のアイコンは 0.5 ユニット、 32x32 の武器は 1 ユニットになる。</para>
    ///
    /// <para>対応表は持たない ── ファイル名 = items.json の <c>name</c> (表示名) が唯一の規約
    /// (<c>Tools/icon_audit.py</c> が 1:1 を検算する)。 <b>id ではない</b>:
    /// 絵を描く側は表示名で認識するため (理由は icon_audit.py の冒頭)。</para></summary>
    public sealed class ItemIconImporter : AssetPostprocessor
    {
        private const string TargetDir = "Assets/Resources/Game2D/Icons/Items/";
        /// <summary>レアリティの枠 (18x18・2026-11-08)。 アイコンと同じ設定にする。</summary>
        private const string FrameDir = "Assets/Resources/Game2D/Icons/Frames/";
        /// <summary>戦闘手札・ショップ端子カード絵 (62x36 NPOT)。 NPOT スケール無効・無圧縮・Read/Write 有効で読込サイズ一致を保証する。</summary>
        private const string CardArtDir = "Assets/Resources/Game2D/CardArt/";
        /// <summary>古地図アイコン (NPOT ドット絵)。 NPOT スケール無効・Point・無圧縮・Read/Write 有効。</summary>
        private const string MapIconDir = "Assets/Resources/Game2D/Icons/Map/";

        /// <summary>ピクセル規約 (PPU=32)。 <b>スケール倍率で見た目を作らない</b>ため、
        /// 解像度と PPU の対応をここで固定する。</summary>
        public const int PixelsPerUnit = 32;

        private void OnPreprocessTexture()
        {
            if (assetPath == null) return;
            bool isItemOrFrame = assetPath.StartsWith(TargetDir) || assetPath.StartsWith(FrameDir);
            bool isCardArt = assetPath.StartsWith(CardArtDir);
            bool isMapIcon = assetPath.StartsWith(MapIconDir);
            if (!isItemOrFrame && !isCardArt && !isMapIcon) return;
            if (!assetPath.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase)) return;

            var ti = (TextureImporter)assetImporter;
            if (isCardArt)
            {
                ti.textureType         = TextureImporterType.Default;
                ti.alphaIsTransparency = true;
            }
            else
            {
                ti.textureType         = TextureImporterType.Sprite;
                ti.spriteImportMode    = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = PixelsPerUnit;
                ti.alphaIsTransparency = true;
            }
            ti.filterMode          = FilterMode.Point;   // ドット絵を補間しない
            ti.mipmapEnabled       = false;
            ti.isReadable          = true;
            ti.wrapMode            = TextureWrapMode.Clamp;
            ti.npotScale           = TextureImporterNPOTScale.None;
            ti.textureCompression  = TextureImporterCompression.Uncompressed;

            // 圧縮なし。 16x16 や 62x36 でも軽量なので、容量のために色を潰さない。
            var settings = ti.GetDefaultPlatformTextureSettings();
            settings.textureCompression = TextureImporterCompression.Uncompressed;
            settings.maxTextureSize = 128;
            ti.SetPlatformTextureSettings(settings);
        }
    }
}
