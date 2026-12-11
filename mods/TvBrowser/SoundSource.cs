using System;
using UnityEngine;

namespace TvBrowser
{
    /// A TV's sound source: a child of the screen, so the TV's own sounds (its button) keep theirs. Muffled when the TV is
    /// behind the player: the game's 3D sound only pans left and right, so in front and behind would sound alike.
    internal sealed class TvSound : MonoBehaviour
    {
        private static AudioClip _one;
        internal AudioSource Src;
        internal volatile Sound.Buffer Buffer;
        internal bool Quiet;   // muted by Probe.Quiet (tests)
        private int _outRate;
        private AudioLowPassFilter _muffle;   // after this component: it filters what OnAudioFilterRead put out
        public const float Clear = 22000f, Behind = 5000f;

        public static TvSound Make(Transform screen)
        {
            var go = new GameObject("TvBrowserSound");
            go.transform.SetParent(screen, false);
            var src = go.AddComponent<AudioSource>();
            src.outputAudioMixerGroup = mainscript.s != null ? mainscript.s.defGroup : null;
            src.spatialBlend = 1f; src.dopplerLevel = 0f; src.priority = 32;
            src.rolloffMode = AudioRolloffMode.Linear; src.minDistance = 2f;
            src.loop = true;
            int rate = AudioSettings.outputSampleRate;
            if (_one == null)
            {
                _one = AudioClip.Create("TvBrowserCarrier", rate, 1, rate, false);
                var ones = new float[rate]; for (int i = 0; i < ones.Length; i++) ones[i] = 1f;
                _one.SetData(ones, 0);
            }
            src.clip = _one;
            var s = go.AddComponent<TvSound>();
            s.Src = src; s._outRate = rate;
            s._muffle = go.AddComponent<AudioLowPassFilter>();
            s._muffle.cutoffFrequency = Clear; s._muffle.lowpassResonanceQ = 1f;
            s.Settings(100);
            src.Play();
            return s;
        }

        public float Cutoff => _muffle != null ? _muffle.cutoffFrequency : Clear;

        /// The player's settings (Plugin: Sound) and the TV's own volume (percent, TvState.Volume).
        public void Settings(int tvVolume)
        {
            Src.volume = Plugin.Volume.Value * Mathf.Clamp01(tvVolume / 100f);
            Src.maxDistance = Mathf.Max(Src.minDistance + 1f, Plugin.HearWithin.Value);
        }

        /// Towards fully muffled as the TV goes from beside the listener to straight behind; eased, so turning round
        /// doesn't click.
        public void Muffle(Transform ear)
        {
            if (_muffle == null || ear == null) return;
            Vector3 to = transform.position - ear.position;
            float d = to.magnitude;
            float behind = d < 0.5f ? 0f : Mathf.Clamp01(-Vector3.Dot(to / d, ear.forward));
            float target = Mathf.Lerp(Clear, Behind, behind);
            _muffle.cutoffFrequency = Mathf.Lerp(_muffle.cutoffFrequency, target, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var b = Buffer;
            if (b == null || _outRate <= 0) { Array.Clear(data, 0, data.Length); return; }
            Sound.Fill(b, data, channels, _outRate);
        }
    }
}
