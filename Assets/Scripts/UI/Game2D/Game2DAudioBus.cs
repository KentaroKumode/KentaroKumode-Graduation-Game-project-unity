using UnityEngine;
using UnityEngine.Audio;

namespace UI.Game2D
{
    /// <summary>
    /// BGM / SFX の AudioMixer バス解決の単一窓口。
    /// <c>Assets/Resources/Game2D/Audio/Game2DAudioMixer.mixer</c>（Master に安全用 Compressor、配下に BGM / SFX グループ）を遅延ロードして共有する。
    /// </summary>
    public static class Game2DAudioBus
    {
        public const string MixerResourcePath = "Game2D/Audio/Game2DAudioMixer";

        private static bool _loaded;
        private static AudioMixer _mixer;
        private static AudioMixerGroup _bgmGroup;
        private static AudioMixerGroup _sfxGroup;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _loaded = false;
            _mixer = null;
            _bgmGroup = null;
            _sfxGroup = null;
        }

        private static void Ensure()
        {
            if (_loaded) return;
            _loaded = true;
            _mixer = Resources.Load<AudioMixer>(MixerResourcePath);
            if (_mixer == null) return;
            var bgm = _mixer.FindMatchingGroups("BGM");
            if (bgm != null && bgm.Length > 0) _bgmGroup = bgm[0];
            var sfx = _mixer.FindMatchingGroups("SFX");
            if (sfx != null && sfx.Length > 0) _sfxGroup = sfx[0];
        }

        public static AudioMixer Mixer { get { Ensure(); return _mixer; } }
        public static AudioMixerGroup BgmGroup { get { Ensure(); return _bgmGroup; } }
        public static AudioMixerGroup SfxGroup { get { Ensure(); return _sfxGroup; } }
    }
}
