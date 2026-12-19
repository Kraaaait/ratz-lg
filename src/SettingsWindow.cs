using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RatzLg
{
    /// <summary>
    /// In-game settings (Unity IMGUI). The panel shows beside the game's own Esc menu, and in
    /// the main menu, where the game has already freed the cursor and blocked mouse look and
    /// firing. The menu key (F8) collapses or expands it. Changes apply live. Host settings
    /// are pushed to the room as they change.
    /// </summary>
    internal sealed class SettingsWindow
    {
        private const int WindowId = 0x7A1C;
        private const float W = 400f, H = 640f;

        private static readonly string[] StyleNames = { "Off", "Wide", "Thin", "Custom" };
        private static readonly Color[] Presets =
        {
            Color.white, new Color(0.55f, 0.8f, 1f), new Color(0.2f, 0.45f, 1f), new Color(0.7f, 0.35f, 1f),
            new Color(1f, 0.3f, 0.3f), new Color(1f, 0.6f, 0.15f), new Color(1f, 0.95f, 0.25f), new Color(0.35f, 1f, 0.4f),
        };

        private readonly Plugin _p;
        private Rect _rect;
        private Vector2 _scroll;
        private bool _wasVisible;
        private ConfigEntry<KeyCode> _rebinding;
        private string[] _sounds = new string[0];
        private List<string> _filtered;
        private string _search = "", _pendingSearch = "";
        private int _first;   // first visible row, fixed at the Layout pass
        private bool _rescanned;
        private Vector2 _listScroll;
        private bool _typing;
        private GUIStyle _header, _small, _swatch, _row, _rowSel;

        public SettingsWindow(Plugin p)
        {
            _p = p;
            _rect = new Rect(p._windowX.Value, p._windowY.Value, W, H);
            RefreshSounds();
        }

        private static bool GameMenuUp
        {
            get
            {
                try { return MainSettingsV2.MenuOpen || SceneManager.GetActiveScene().name == "MainMenu"; }
                catch { return false; }
            }
        }

        public bool Rebinding => _rebinding != null;

        /// <summary>The sound search box has keyboard focus (and the panel is on screen).</summary>
        public bool Typing => _typing && GameMenuUp && !_p._windowCollapsed.Value;

        /// <summary>Called from Plugin.Update.</summary>
        public void Update()
        {
            if (!Typing && _rebinding == null && Input.GetKeyDown(_p._menuKey.Value) && !MainSettingsV2.Chatting)
                _p._windowCollapsed.Value = !_p._windowCollapsed.Value;

            bool visible = GameMenuUp;
            if (_wasVisible && !visible) { _rebinding = null; _typing = false; _p.SaveConfig(); }   // persist when the menu closes
            _wasVisible = visible;
        }

        /// <summary>Called from Plugin.OnGUI.</summary>
        public void Draw()
        {
            if (!GameMenuUp) return;

            float s = Mathf.Max(1f, Screen.height / 1080f);
            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            EnsureStyles();

            if (_p._windowCollapsed.Value)
            {
                var b = new Rect(Screen.width / s - 190f, 8f, 180f, 28f);
                if (GUI.Button(b, "LG settings (" + _p._menuKey.Value + ")")) _p._windowCollapsed.Value = false;
            }
            else
            {
                // Keep the window on screen if the resolution changed.
                _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width / s - _rect.width));
                _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height / s - 40f));
                _rect = GUI.Window(WindowId, _rect, DrawWindow, "ratz-lg " + Plugin.Version);
                if ((int)_rect.x != (int)_p._windowX.Value || (int)_rect.y != (int)_p._windowY.Value)
                {
                    _p._windowX.Value = _rect.x;
                    _p._windowY.Value = _rect.y;
                }
            }
            GUI.matrix = saved;
        }

        private void EnsureStyles()
        {
            if (_header != null) return;
            _header = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, fontSize = 13 };
            _header.normal.textColor = new Color(0.75f, 0.9f, 1f);
            _small = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true };
            _small.normal.textColor = new Color(1f, 1f, 1f, 0.6f);
            _swatch = new GUIStyle(GUI.skin.box);
            _swatch.normal.background = Texture2D.whiteTexture;

            _row = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(6, 4, 2, 2), margin = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Clip };
            _row.hover.background = Solid(new Color(1f, 1f, 1f, 0.08f));
            _row.hover.textColor = Color.white;
            _rowSel = new GUIStyle(_row);
            _rowSel.normal.background = _rowSel.hover.background = Solid(new Color(0.35f, 0.6f, 1f, 0.45f));
            _rowSel.normal.textColor = _rowSel.hover.textColor = Color.white;
        }

        private void DrawWindow(int id)
        {
            CaptureRebind();

            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Hide (" + _p._menuKey.Value + ")", GUILayout.Width(110))) _p._windowCollapsed.Value = true;
            GUILayout.EndHorizontal();

            _scroll = GUILayout.BeginScrollView(_scroll);

            // ---------------- Beam ----------------
            Header("LIGHTNING BEAM");
            int style = GUILayout.Toolbar((int)_p._beamStyle.Value, StyleNames);
            if (style != (int)_p._beamStyle.Value) _p._beamStyle.Value = (BeamStyle)style;
            Note("White keeps a bolt's own look. Custom: a flat beam in your colour.");
            ColourPicker(_p._beamColour);
            IntSlider("Beam width", _p._beamWidth, 20, 300, "%");
            IntSlider("Beam opacity", _p._beamOpacity, 5, 100, "%");
            Toggle("Hide other players' beams", _p._hideOthers);

            // ---------------- Sound ----------------
            Header("HIT SOUND");
            Toggle("Hit sound", _p._hitSoundOn);
            IntSlider("Volume", _p._hitSoundVolume, 0, 100, "%");
            IntSlider("Min. time between", _p._hitSoundMinInterval, 0, 200, " ms");
            SoundPicker();

            // ---------------- HUD ----------------
            Header("HUD");
            Toggle("Show health", _p._showHealth);

            // ---------------- Host ----------------
            Header("HOST");
            DrawHost();

            // ---------------- Keys ----------------
            Header("KEYS");
            KeyRow("LG mode (host)", _p._toggleKey);
            KeyRow("Vamp (host)", _p._vampKey);
            KeyRow("This window", _p._menuKey);

            GUILayout.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, 10000, 22));
        }

        // ---- host section -------------------------------------------------------------

        private void DrawHost()
        {
            bool allowed = RoomSettings.RoomAllowsMod(), host = RoomSettings.IsHost;
            bool inRoom = PhotonNetwork.room != null;

            if (inRoom && !allowed) Note("Public room: LG mode can't be used here.");
            else if (inRoom && !host) Note("Only the host can change these. Current room rules:");
            else if (!inRoom) Note("Defaults for when you host. They're sent to the room when you turn LG on.");

            bool editable = !inRoom || (allowed && host);
            if (inRoom && allowed && !host)
            {
                Note($"LG {(RoomSettings.Active ? "on" : "off")} · Vamp {(RoomSettings.Vamp ? "on" : "off")} · {RoomSettings.MaxHealth} HP · " +
                     $"{RoomSettings.Damage} dmg / {Mathf.RoundToInt(RoomSettings.HitInterval * 1000f)} ms · range {RoomSettings.Range:0}");
                return;
            }

            if (inRoom && editable)
            {
                GUILayout.BeginHorizontal();
                bool on = GUILayout.Toggle(RoomSettings.Active, " LG mode");
                GUI.enabled = on;
                bool vamp = GUILayout.Toggle(RoomSettings.Vamp, " Vamp (damage heals you)");
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                if (on != RoomSettings.Active || vamp != RoomSettings.Vamp) _p.PushRoom(on, vamp);
            }

            bool changed = false;
            changed |= IntSlider("Max health", _p._maxHealth, 1, 500, "");
            changed |= IntSlider("Damage per hit", _p._damage, 1, 50, "");
            changed |= IntSlider("Time between hits", _p._hitIntervalMs, 10, 200, " ms");
            changed |= FloatSlider("Range", _p._range, 10f, 150f, "0");
            FloatSlider("Bot accuracy", _p._botAccuracy, 0.1f, 3f, "0.00x");   // host-local, not a room rule
            if (changed && inRoom && RoomSettings.Active) _p.RequestRoomPush();

            if (GUILayout.Button("Quake Live defaults (100 HP, 6 dmg / 50 ms)"))
            {
                _p._maxHealth.Value = 100; _p._damage.Value = 6; _p._hitIntervalMs.Value = 50;
                if (inRoom && RoomSettings.Active) _p.RequestRoomPush();
            }
        }

        // ---- widgets ------------------------------------------------------------------

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void Header(string t) { GUILayout.Space(8); GUILayout.Label(t, _header); }
        private void Note(string t) { GUILayout.Label(t, _small); }

        private static void Toggle(string label, ConfigEntry<bool> e)
        {
            bool v = GUILayout.Toggle(e.Value, " " + label);
            if (v != e.Value) e.Value = v;
        }

        private static bool IntSlider(string label, ConfigEntry<int> e, int min, int max, string unit)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(130));
            int v = Mathf.RoundToInt(GUILayout.HorizontalSlider(e.Value, min, max));
            GUILayout.Label(v + unit, GUILayout.Width(60));
            GUILayout.EndHorizontal();
            if (v == e.Value) return false;
            e.Value = v;
            return true;
        }

        private static bool FloatSlider(string label, ConfigEntry<float> e, float min, float max, string fmt)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(130));
            float v = GUILayout.HorizontalSlider(e.Value, min, max);
            v = fmt.StartsWith("0.00") ? Mathf.Round(v * 20f) / 20f : Mathf.Round(v);
            GUILayout.Label(v.ToString(fmt), GUILayout.Width(60));
            GUILayout.EndHorizontal();
            if (Mathf.Approximately(v, e.Value)) return false;
            e.Value = v;
            return true;
        }

        private void ColourPicker(ConfigEntry<Color> e)
        {
            Color c = e.Value;
            GUILayout.BeginHorizontal();
            GUILayout.Label("Colour", GUILayout.Width(130));
            var old = GUI.backgroundColor;
            foreach (var preset in Presets)
            {
                GUI.backgroundColor = preset;
                if (GUILayout.Button("", _swatch, GUILayout.Width(22), GUILayout.Height(18))) c = preset;
            }
            GUI.backgroundColor = old;
            GUILayout.EndHorizontal();

            c.r = Channel("  Red", c.r);
            c.g = Channel("  Green", c.g);
            c.b = Channel("  Blue", c.b);
            c.a = 1f;

            GUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(130));
            GUI.backgroundColor = c;
            GUILayout.Box("", _swatch, GUILayout.Height(10), GUILayout.ExpandWidth(true));
            GUI.backgroundColor = old;
            GUILayout.EndHorizontal();

            if (c != e.Value) e.Value = c;
        }

        private static float Channel(string label, float v)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(130));
            int i = Mathf.RoundToInt(GUILayout.HorizontalSlider(v * 255f, 0f, 255f));
            GUILayout.Label(i.ToString(), GUILayout.Width(60));
            GUILayout.EndHorizontal();
            return i / 255f;
        }

        private const string SearchControl = "ratz-lg sound search";
        private const float RowH = 22f;
        private const int MaxRows = 5;
        private const string BuiltInLabel = "Built-in";

        /// <summary>Search box over a scrolling list of at most 5 rows. Clicking a row selects
        /// the sound and plays it. Only the visible rows are drawn, so big libraries stay fast.</summary>
        private void SoundPicker()
        {
            string current = _p._hitSoundFile.Value;
            bool layout = Event.current.type == EventType.Layout;

            // IMGUI needs the same controls in every pass of a frame, so the filter and the
            // visible range only change at the Layout pass.
            if (layout && _pendingSearch != _search) { _search = _pendingSearch; _filtered = null; _listScroll = Vector2.zero; }
            if (layout && _rescanned) { _rescanned = false; _filtered = null; }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Sound", GUILayout.Width(130));
            GUILayout.Label(current.Length == 0 ? BuiltInLabel : current);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Search", GUILayout.Width(60));
            GUI.SetNextControlName(SearchControl);
            _pendingSearch = GUILayout.TextField(_pendingSearch, 64);
            if (GUILayout.Button("x", GUILayout.Width(24))) { _pendingSearch = ""; GUI.FocusControl(null); }
            GUILayout.EndHorizontal();
            if (Event.current.type == EventType.Repaint) _typing = GUI.GetNameOfFocusedControl() == SearchControl;

            var items = Filtered();
            int rows = Mathf.Clamp(items.Count, 1, MaxRows);
            _listScroll = GUILayout.BeginScrollView(_listScroll, false, true, GUILayout.Height(rows * RowH + 4f));
            if (items.Count == 0) GUILayout.Label("No sounds match.", _small);
            else
            {
                // Draw only the rows in view, with spacers standing in for the rest.
                if (layout) _first = Mathf.Clamp(Mathf.FloorToInt(_listScroll.y / RowH), 0, Mathf.Max(0, items.Count - 1));
                int first = Mathf.Min(_first, Mathf.Max(0, items.Count - 1));
                int last = Mathf.Min(items.Count, first + MaxRows + 1);
                GUILayout.Space(first * RowH);
                for (int i = first; i < last; i++)
                {
                    string file = items[i];
                    bool sel = file == current;
                    if (GUILayout.Button(file.Length == 0 ? BuiltInLabel : file, sel ? _rowSel : _row, GUILayout.Height(RowH)))
                    {
                        if (!sel) _p._hitSoundFile.Value = file;
                        _p.HitSound.Preview();
                    }
                }
                GUILayout.Space((items.Count - last) * RowH);
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            int files = items.Count > 0 && items[0].Length == 0 ? items.Count - 1 : items.Count;   // don't count Built-in
            GUILayout.Label(files + " of " + _sounds.Length + " sounds", _small);
            if (GUILayout.Button("Test", GUILayout.Width(60))) _p.HitSound.PlayTest();
            if (GUILayout.Button("Rescan", GUILayout.Width(70))) { RefreshSounds(); _rescanned = true; }
            GUILayout.EndHorizontal();
            if (_sounds.Length == 0) Note("Drop .wav or .ogg files in BepInEx/config/ratz-lg/ and press Rescan.");
        }

        /// <summary>Built-in first, then files whose name contains every word typed.</summary>
        private List<string> Filtered()
        {
            if (_filtered != null) return _filtered;
            var words = _search.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            _filtered = new List<string>();
            if (Matches(BuiltInLabel.ToLowerInvariant(), words)) _filtered.Add("");
            foreach (var f in _sounds) if (Matches(f.ToLowerInvariant(), words)) _filtered.Add(f);
            return _filtered;
        }

        private static bool Matches(string name, string[] words)
        {
            foreach (var w in words) if (name.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        private void RefreshSounds()
        {
            try
            {
                var list = new List<string>();
                foreach (var f in Directory.GetFiles(HitSound.Folder))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".wav" || ext == ".ogg") list.Add(Path.GetFileName(f));
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
                _sounds = list.ToArray();
            }
            catch { _sounds = new string[0]; }
        }

        private void KeyRow(string label, ConfigEntry<KeyCode> e)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(130));
            string text = _rebinding == e ? "press a key… (Esc cancels)" : e.Value.ToString();
            if (GUILayout.Button(text)) _rebinding = _rebinding == e ? null : e;
            GUILayout.EndHorizontal();
        }

        private void CaptureRebind()
        {
            var ev = Event.current;
            if (_rebinding == null || ev.type != EventType.KeyDown || ev.keyCode == KeyCode.None) return;
            if (ev.keyCode != KeyCode.Escape) _rebinding.Value = ev.keyCode;
            _rebinding = null;
            ev.Use();
        }
    }
}
