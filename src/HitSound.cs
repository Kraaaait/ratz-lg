using System.Collections;
using System.IO;
using UnityEngine;

namespace RatzLg
{
    /// <summary>
    /// Client-side hitsound. It plays the instant your beam deals damage. The built-in sound
    /// is a short synthesized "tink". Put a .wav or .ogg in BepInEx/config/ratz-lg/ and name it
    /// in the config to use your own (any hitsound from a QL client's library works).
    /// </summary>
    internal sealed class HitSound
    {
        private readonly Plugin _p;
        private readonly AudioSource _src;
        private AudioClip _builtIn, _custom;
        private string _loadedName;
        private bool _loading, _previewWhenLoaded;
        private float _last = -10f;

        public HitSound(Plugin p)
        {
            _p = p;
            _src = p.gameObject.AddComponent<AudioSource>();
            _src.playOnAwake = false;
            _src.spatialBlend = 0f;   // 2D, like QL's local hitsound
            _builtIn = Synthesize();
        }

        public static string Folder => Path.Combine(BepInEx.Paths.ConfigPath, "ratz-lg");

        /// <summary>Load (or reload) the custom sound named in the config. Empty = built-in.</summary>
        public void Reload()
        {
            string name = (_p.HitSoundFile ?? "").Trim();
            if (name == _loadedName) return;
            _loadedName = name;
            _custom = null;
            _loading = false;
            if (name.Length == 0) return;

            string path = Path.Combine(Folder, name);
            if (!File.Exists(path)) { Plugin.Log.LogWarning("Hitsound not found: " + path + " (using built-in)"); return; }
            _loading = true;
            _p.StartCoroutine(Load(path, name));
        }

        private IEnumerator Load(string path, string name)
        {
            var www = new WWW("file:///" + path.Replace('\\', '/'));
            yield return www;
            if (name != _loadedName) yield break;   // a newer pick replaced this one while it loaded
            _loading = false;
            if (!string.IsNullOrEmpty(www.error)) { Plugin.Log.LogWarning("Hitsound load failed: " + www.error); _previewWhenLoaded = false; yield break; }
            var clip = www.GetAudioClip(false, false);
            if (clip == null || clip.length <= 0f) { Plugin.Log.LogWarning("Hitsound unreadable (use 16-bit .wav or .ogg): " + path); _previewWhenLoaded = false; yield break; }
            _custom = clip;
            Plugin.Log.LogInfo("Hitsound loaded: " + Path.GetFileName(path));
            if (_previewWhenLoaded) { _previewWhenLoaded = false; PlayTest(); }
        }

        /// <summary>Play the selected sound now, or as soon as it has finished loading.</summary>
        public void Preview()
        {
            if (_loading) _previewWhenLoaded = true;
            else PlayTest();
        }

        public void Play()
        {
            if (!_p.HitSoundOn) return;
            float now = Time.unscaledTime;
            if ((now - _last) * 1000f < _p.HitSoundMinIntervalMs) return;
            _last = now;
            _src.PlayOneShot(_custom ?? _builtIn, Mathf.Clamp(_p.HitSoundVolume, 0, 100) / 100f);
        }

        /// <summary>Preview from the settings window: ignores the on/off switch and spacing.</summary>
        public void PlayTest()
        {
            _src.PlayOneShot(_custom ?? _builtIn, Mathf.Clamp(_p.HitSoundVolume, 0, 100) / 100f);
        }

        /// <summary>A short bright tink: two decaying partials with a 1 ms attack.</summary>
        private static AudioClip Synthesize()
        {
            const int rate = 44100;
            int n = (int)(rate * 0.09f);
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float attack = Mathf.Clamp01(t / 0.001f);
                float f = 1500f - 250f * t / 0.09f;   // slight downward glide
                float v = Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t / 0.022f)
                        + 0.45f * Mathf.Sin(2f * Mathf.PI * 2.0f * f * t) * Mathf.Exp(-t / 0.012f);
                data[i] = 0.6f * attack * v;
            }
            var clip = AudioClip.Create("ratz-lg hit", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
