using System.Collections.Generic;
using UnityEngine;

namespace RatzLg
{
    /// <summary>Beam styles from the plusplus Quake Live client: Off, Wide, Thin, Custom (flat colour).</summary>
    public enum BeamStyle { Off, Wide, Thin, Custom }

    /// <summary>
    /// Draws the local beam and one beam per other shooter (players and bots, by shooter key).
    /// Other shooters' beams are anchored to their *visible* model, which RATZ smooths
    /// separately from the raw network position. They start at the model's weapon pivot
    /// (where the game's own rails start) and follow the aim direction the shooter
    /// broadcasts. Positions are updated just before rendering, after the game has moved
    /// the models for this frame.
    /// </summary>
    internal sealed class Beams
    {
        private const float RemoteTimeout = 0.25f;   // hide a remote beam if updates stop
        private const float EyeHeight = 0.33f;       // PlayerCam sits this far above the player
        private const float ModelDrop = 0.1078f;     // RATZ draws the model this far below the player

        private sealed class Remote
        {
            public BeamLine Line;
            public bool Firing;
            public Vector3 Dir, TargetDir;
            public float Length, TargetLength, LastSeen;
        }

        private readonly Plugin _p;
        private BeamLine _local;
        private readonly Dictionary<int, Remote> _remotes = new Dictionary<int, Remote>();

        private int _lastFrame = -1;

        public Beams(Plugin p)
        {
            _p = p;
            Camera.onPreCull += OnPreCull;
        }

        private void OnPreCull(Camera cam)
        {
            if (Time.frameCount == _lastFrame) return;   // once per frame, whatever the camera count
            _lastFrame = Time.frameCount;
            try { Tick(); } catch (System.Exception e) { Plugin.Log.LogWarning("Beams: " + e.Message); }
        }

        public void ShowLocal(Vector3 start, Vector3 end)
        {
            if (_local == null) _local = new BeamLine("ratz-lg local beam");
            _local.Draw(start, end, _p.Style, _p.BeamColour, _p.BeamWidth, _p.BeamOpacity);
        }

        public void HideLocal() { _local?.Hide(); }

        public void OnRemote(int sender, bool firing, Vector3 dir, float length)
        {
            Remote r;
            if (!_remotes.TryGetValue(sender, out r))
            {
                r = new Remote { Line = new BeamLine("ratz-lg beam " + sender), Dir = dir, Length = length };
                _remotes[sender] = r;
            }
            if (firing && !r.Firing) { r.Dir = dir; r.Length = length; }   // no swing-in from an old aim
            r.Firing = firing;
            r.TargetDir = dir.normalized;
            r.TargetLength = length;
            r.LastSeen = Time.time;
        }

        private void Tick()
        {
            bool show = RoomSettings.Active && !_p.HideOthers;
            foreach (var kv in _remotes)
            {
                var r = kv.Value;
                GameObject model;
                bool alive = Entities.Alive(kv.Key, out model);
                if (!show || !r.Firing || !alive || Time.time - r.LastSeen > RemoteTimeout)
                {
                    r.Line.Hide();
                    continue;
                }
                float k = 1f - Mathf.Exp(-25f * Time.deltaTime);
                r.Dir = Vector3.Slerp(r.Dir, r.TargetDir, k).normalized;
                r.Length = Mathf.Lerp(r.Length, r.TargetLength, k);

                Vector3 eye = model.transform.position + Vector3.up * (EyeHeight + ModelDrop);
                var anim = model.GetComponent<Rat_Anim>();
                Vector3 start = anim != null && anim.WeppnFirePivot != null ? anim.WeppnFirePivot.transform.position : eye;
                r.Line.Draw(start, eye + r.Dir * r.Length, _p.Style, _p.BeamColour, _p.BeamWidth, _p.BeamOpacity);
            }
        }

        public void HideAll()
        {
            HideLocal();
            foreach (var r in _remotes.Values) r.Line.Hide();
        }
    }

    /// <summary>One camera-facing, scrolling beam strip.</summary>
    internal sealed class BeamLine
    {
        private readonly LineRenderer _lr;
        private BeamStyle _matStyle = (BeamStyle)(-1);
        private float _flipT;

        public BeamLine(string name)
        {
            var go = new GameObject(name);
            Object.DontDestroyOnLoad(go);
            _lr = go.AddComponent<LineRenderer>();
            _lr.useWorldSpace = true;
            _lr.positionCount = 2;
            _lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _lr.receiveShadows = false;
            _lr.textureMode = LineTextureMode.Stretch;
            _lr.enabled = false;
        }

        public void Hide() { if (_lr != null) _lr.enabled = false; }

        public void Draw(Vector3 start, Vector3 end, BeamStyle style, Color colour, int widthPct, int opacityPct)
        {
            if (style == BeamStyle.Off) { Hide(); return; }
            if (style != _matStyle)
            {
                _lr.material = BeamAssets.MaterialFor(style);
                _matStyle = style;
            }

            float width = BeamAssets.BaseWidth(style) * Mathf.Clamp(widthPct, 20, 300) / 100f;
            float alpha = Mathf.Clamp(opacityPct, 5, 100) / 100f;
            var c = new Color(colour.r, colour.g, colour.b, alpha);

            _lr.SetPosition(0, start);
            _lr.SetPosition(1, end);
            _lr.startWidth = _lr.endWidth = width;
            _lr.startColor = _lr.endColor = c;

            var mat = _lr.material;
            if (mat != null && style != BeamStyle.Custom)
            {
                // Tile the bolt along the beam and scroll it, flipping it now and then like QL's flicker.
                float len = Vector3.Distance(start, end);
                _flipT -= Time.deltaTime;
                float flip = mat.mainTextureScale.y;
                if (_flipT <= 0f) { flip = Random.value < 0.5f ? 1f : -1f; _flipT = 0.05f; }
                mat.mainTextureScale = new Vector2(len / BeamAssets.TileLength(style), flip);
                mat.mainTextureOffset = new Vector2(-Time.time * 6f % 1f, 0f);
            }
            _lr.enabled = true;
        }
    }

    /// <summary>Procedural bolt textures and materials (no Quake Live assets are used).</summary>
    internal static class BeamAssets
    {
        private static Texture2D _wide, _thin, _flat;
        private static Shader _additive, _alpha;
        private static bool _shadersLooked;

        public static float BaseWidth(BeamStyle s) => s == BeamStyle.Wide ? 0.18f : s == BeamStyle.Thin ? 0.08f : 0.035f;
        public static float TileLength(BeamStyle s) => s == BeamStyle.Wide ? 2.5f : 3f;

        public static Material MaterialFor(BeamStyle style)
        {
            if (!_shadersLooked)
            {
                _shadersLooked = true;
                _additive = Shader.Find("Particles/Additive") ?? Shader.Find("Legacy Shaders/Particles/Additive");
                _alpha = Shader.Find("Sprites/Default");
                if (_additive == null) Plugin.Log.LogWarning("Particles/Additive not in build; using Sprites/Default for bolts.");
            }

            Shader sh = style == BeamStyle.Custom ? (_alpha ?? _additive) : (_additive ?? _alpha);
            if (sh == null) { Plugin.Log.LogError("No usable beam shader found."); return null; }

            var m = new Material(sh);
            m.mainTexture = style == BeamStyle.Wide ? Wide() : style == BeamStyle.Thin ? Thin() : Flat();
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f)); // neutral (shader doubles it)
            return m;
        }

        private static Texture2D Wide() => _wide ?? (_wide = Bolt(256, 64, new[] { 0.10f, 0.07f, 0.05f }, 2.2f, 7f, 0.55f));
        private static Texture2D Thin() => _thin ?? (_thin = Bolt(256, 32, new[] { 0.12f }, 1.1f, 3.5f, 0.35f));

        private static Texture2D Flat()
        {
            if (_flat != null) return _flat;
            const int h = 16;
            _flat = new Texture2D(2, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < h; y++)
            {
                float d = Mathf.Abs((y + 0.5f) / h - 0.5f) * 2f;          // 0 centre .. 1 edge
                float a = Mathf.Clamp01((1f - d) * 4f);                   // solid with soft 1px edges
                for (int x = 0; x < 2; x++) _flat.SetPixel(x, y, new Color(1, 1, 1, a));
            }
            _flat.Apply();
            return _flat;
        }

        /// <summary>
        /// A horizontally tileable lightning texture: jagged strands (periodic sums of sines with
        /// integer frequencies, so the left and right edges match), each with a hot core and a glow.
        /// </summary>
        private static Texture2D Bolt(int w, int h, float[] amps, float coreW, float glowW, float glowA)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            var rng = new System.Random(1337);
            float mid = (h - 1) / 2f;

            for (int s = 0; s < amps.Length; s++)
            {
                float a1 = amps[s] * h, ph1 = (float)rng.NextDouble() * 6.283f, ph2 = (float)rng.NextDouble() * 6.283f, ph3 = (float)rng.NextDouble() * 6.283f;
                int f1 = 2 + s, f2 = 7 + 2 * s, f3 = 17 + 3 * s;
                float strength = s == 0 ? 1f : 0.6f;
                for (int x = 0; x < w; x++)
                {
                    float t = x / (float)w * 6.283f;
                    float cy = mid + a1 * (0.6f * Mathf.Sin(f1 * t + ph1) + 0.3f * Mathf.Sin(f2 * t + ph2) + 0.15f * Mathf.Sin(f3 * t + ph3));
                    for (int y = 0; y < h; y++)
                    {
                        float d = Mathf.Abs(y - cy);
                        float core = Mathf.Clamp01(1f - d / coreW);
                        float glow = Mathf.Exp(-(d * d) / (2f * glowW * glowW)) * glowA;
                        float v = Mathf.Clamp01((core + glow) * strength);
                        int i = y * w + x;
                        px[i].a = Mathf.Max(px[i].a, v);
                    }
                }
            }
            for (int i = 0; i < px.Length; i++) { px[i].r = px[i].g = px[i].b = 1f; }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }
    }
}
