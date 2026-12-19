using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace RatzLg
{
    [BepInPlugin(Guid, "ratz-lg", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "ratz.lg";
        public const string Version = "0.4.1";

        internal static ManualLogSource Log;
        internal static Plugin Instance;

        internal readonly HealthModel Health = new HealthModel();
        internal Beams Beams;
        internal HitSound HitSound;

        // Host (written to the room when the host turns modes on or off)
        internal ConfigEntry<KeyCode> _toggleKey, _vampKey;
        internal ConfigEntry<int> _maxHealth, _damage, _hitIntervalMs;
        internal ConfigEntry<float> _range, _botAccuracy;

        // Beam (the options of the plusplus QL client)
        internal ConfigEntry<BeamStyle> _beamStyle;
        internal ConfigEntry<Color> _beamColour;
        internal ConfigEntry<int> _beamWidth, _beamOpacity;
        internal ConfigEntry<bool> _hideOthers;

        // Sound / HUD
        internal ConfigEntry<bool> _hitSoundOn, _showHealth;
        internal ConfigEntry<int> _hitSoundVolume, _hitSoundMinInterval;
        internal ConfigEntry<string> _hitSoundFile;

        // Settings window
        internal ConfigEntry<KeyCode> _menuKey;
        internal ConfigEntry<bool> _windowCollapsed;
        internal ConfigEntry<float> _windowX, _windowY;
        private SettingsWindow _window;

        internal BeamStyle Style => _beamStyle.Value;
        internal Color BeamColour => _beamColour.Value;
        internal int BeamWidth => _beamWidth.Value;
        internal int BeamOpacity => _beamOpacity.Value;
        internal bool HideOthers => _hideOthers.Value;
        internal bool HitSoundOn => _hitSoundOn.Value;
        internal int HitSoundVolume => _hitSoundVolume.Value;
        internal int HitSoundMinIntervalMs => _hitSoundMinInterval.Value;
        internal string HitSoundFile => _hitSoundFile.Value;
        internal float BotAccuracyScale => _botAccuracy.Value;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            _toggleKey = Config.Bind("Host", "ToggleKey", KeyCode.F9, "Host only: turn LG mode on/off for the room (private rooms and offline only).");
            _vampKey = Config.Bind("Host", "VampKey", KeyCode.F10, "Host only: turn Vamp on/off (your damage dealt heals you).");
            _maxHealth = Config.Bind("Host", "MaxHealth", 100, new ConfigDescription("Health everyone spawns with.", new AcceptableValueRange<int>(1, 1000)));
            _damage = Config.Bind("Host", "Damage", 6, new ConfigDescription("Damage per beam hit (QL: 6-7).", new AcceptableValueRange<int>(1, 200)));
            _hitIntervalMs = Config.Bind("Host", "HitIntervalMs", 50, new ConfigDescription("Milliseconds between beam hits (QL: 50).", new AcceptableValueRange<int>(10, 1000)));
            _range = Config.Bind("Host", "Range", 100f, "Beam range in game units (the rail is 150).");
            _botAccuracy = Config.Bind("Host", "BotAccuracyScale", 1.0f, new ConfigDescription("Multiplies each bot's chance to hit with every LG cell (1 = their normal rail skill).", new AcceptableValueRange<float>(0.1f, 3f)));

            _beamStyle = Config.Bind("Beam", "Style", BeamStyle.Wide, "Off, Wide, Thin or Custom (a flat beam in your colour). White keeps a bolt's own look.");
            _beamColour = Config.Bind("Beam", "Colour", new Color(1f, 1f, 1f, 1f), "Beam colour (hex RRGGBBAA). Tints Wide/Thin, sets Custom.");
            _beamWidth = Config.Bind("Beam", "WidthPercent", 100, new ConfigDescription("Beam width.", new AcceptableValueRange<int>(20, 300)));
            _beamOpacity = Config.Bind("Beam", "OpacityPercent", 100, new ConfigDescription("Beam opacity.", new AcceptableValueRange<int>(5, 100)));
            _hideOthers = Config.Bind("Beam", "HideOtherPlayersBeams", false, "Hide other players' beams.");

            _hitSoundOn = Config.Bind("Sound", "HitSound", true, "Play a hitsound when your beam deals damage.");
            _hitSoundVolume = Config.Bind("Sound", "HitSoundVolumePercent", 80, new ConfigDescription("Hitsound volume.", new AcceptableValueRange<int>(0, 100)));
            _hitSoundFile = Config.Bind("Sound", "HitSoundFile", "", "A .wav or .ogg in BepInEx/config/ratz-lg/. Empty = built-in.");
            _hitSoundMinInterval = Config.Bind("Sound", "HitSoundMinIntervalMs", 0, new ConfigDescription("Minimum time between hitsounds (0 = every hit).", new AcceptableValueRange<int>(0, 1000)));

            _showHealth = Config.Bind("HUD", "ShowHealth", true, "Show your health at the bottom centre of the screen.");

            _menuKey = Config.Bind("Window", "MenuKey", KeyCode.F8, "Collapse/expand the settings panel (it shows while the Esc menu is open).");
            _windowCollapsed = Config.Bind("Window", "Collapsed", false, "Settings panel collapsed.");
            _windowX = Config.Bind("Window", "X", 99999f, "Settings panel position (large X = right edge).");
            _windowY = Config.Bind("Window", "Y", 80f, "Settings panel position.");

            // The settings window changes values every frame while dragging a slider:
            // keep them in memory and write the file when the menu closes or the game quits.
            Config.SaveOnConfigSet = false;
            Config.Save();

            Directory.CreateDirectory(HitSound.Folder);
            Beams = new Beams(this);
            HitSound = new HitSound(this);
            HitSound.Reload();
            _hitSoundFile.SettingChanged += (s, e) => HitSound.Reload();
            _window = new SettingsWindow(this);

            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(PlayerCamPatch));
            harmony.PatchAll(typeof(BotPatch));
            harmony.PatchAll(typeof(Stats.PlayerHitPercPatch));
            if (PlayerCamPatch.Replaced != 1)
                Log.LogError($"Expected to patch 1 fire check in PlayerCam.LateUpdate, patched {PlayerCamPatch.Replaced}. Game update? Mod is inert.");
            else
                Log.LogInfo("ratz-lg " + Version + " hook installed.");

            Net.Hook();
        }

        private void Update()
        {
            try
            {
                _window.Update();
                HostKeys();
                FlushRoomPush();
                TrackRespawns();
                Stats.Tick();
            }
            catch (Exception e) { Log.LogWarning("Update: " + e.Message); }
        }

        // ---- host controls ------------------------------------------------------------

        private void HostKeys()
        {
            if (MainSettingsV2.Chatting || _window.Rebinding || _window.Typing || !RoomSettings.RoomAllowsMod() || !RoomSettings.IsHost) return;

            bool on = RoomSettings.Active, vamp = RoomSettings.Vamp;
            if (Input.GetKeyDown(_toggleKey.Value)) on = !on;
            else if (Input.GetKeyDown(_vampKey.Value) && on) vamp = !vamp;
            else return;

            PushRoom(on, vamp);
        }

        /// <summary>Host: write the room rules now.</summary>
        internal void PushRoom(bool on, bool vamp)
        {
            if (!RoomSettings.RoomAllowsMod() || !RoomSettings.IsHost) return;
            RoomSettings.Push(on, vamp, _maxHealth.Value, _damage.Value, _hitIntervalMs.Value, _range.Value);
            _pushAt = -1f;
            Log.LogInfo($"LG {(on ? "ON" : "OFF")}, Vamp {(vamp ? "ON" : "OFF")}, {_maxHealth.Value} HP, {_damage.Value} dmg / {_hitIntervalMs.Value} ms, range {_range.Value:0}");
        }

        private float _pushAt = -1f;

        /// <summary>Host: push the rules shortly (sliders call this every frame while dragged).</summary>
        internal void RequestRoomPush() { if (_pushAt < 0f) _pushAt = Time.unscaledTime + 0.25f; }

        private void FlushRoomPush()
        {
            if (_pushAt < 0f || Time.unscaledTime < _pushAt) return;
            PushRoom(RoomSettings.Active, RoomSettings.Vamp);
        }

        internal void SaveConfig()
        {
            try { Config.Save(); } catch (Exception e) { Log.LogWarning("Config save failed: " + e.Message); }
        }

        private void OnApplicationQuit() { SaveConfig(); }

        private bool _chatWasOpen;

        /// <summary>Enter while typing in the sound search would toggle the game's chat
        /// (the game checks the chat key even with the menu open), so undo that.</summary>
        private void LateUpdate()
        {
            try
            {
                bool chat = MainSettingsV2.Chatting;
                if (chat && !_chatWasOpen && _window.Typing)
                {
                    MainSettingsV2.Chatting = false;
                    MainSettingsV2.ChatMessage = string.Empty;
                    chat = false;
                }
                _chatWasOpen = chat;
            }
            catch { }
        }

        // ---- health bookkeeping ---------------------------------------------------------

        private readonly Dictionary<int, bool> _down = new Dictionary<int, bool>();
        private readonly Dictionary<int, float> _zeroSince = new Dictionary<int, float>();
        private bool _wasActive;
        private int _lastMax = -1;

        /// <summary>
        /// Every client resets a player's health when they respawn or thaw, so health tables
        /// agree without extra traffic. Anyone stuck at 0 HP but still alive (their kill was
        /// rejected by the host) is restored after 2 s, so nobody becomes unkillable.
        /// </summary>
        private void TrackRespawns()
        {
            bool active = RoomSettings.Active;
            if (!active)
            {
                if (_wasActive) { Beams.HideAll(); Health.ResetAll(); _down.Clear(); }
                _wasActive = false;
                return;
            }
            int max = RoomSettings.MaxHealth;
            if (!_wasActive) { Stats.ResetAll(); BotGun.ResetAll(); }
            if (!_wasActive || max != _lastMax) { Health.MaxHealth = max; Health.ResetAll(); _down.Clear(); _zeroSince.Clear(); }
            _wasActive = true;
            _lastMax = max;

            var players = MainNetwork.LocalPlayerList;
            if (players != null)
                for (int id = 0; id < players.Length; id++)
                {
                    if (players[id] == null) continue;
                    var p = players[id].GetComponent<MoveCubeV2>();
                    if (p != null) Watch(id, p.IsDeath != 0 || p.IsFrozen != 0);
                }

            var bots = MainNetwork.LocalBotList;
            if (bots != null)
                for (int i = 0; i < bots.Length; i++)
                {
                    if (bots[i] == null) continue;
                    var b = bots[i].GetComponent<MoveCube_BOT>();
                    if (b != null) Watch(HealthModel.BotKeyOffset + i, b.IsDeath != 0);
                }
        }

        private void Watch(int key, bool down)
        {
            bool was;
            _down.TryGetValue(key, out was);
            if (was && !down) { Health.Reset(key); Weapon.ForgetKill(key); }
            _down[key] = down;

            if (!down && Health.Get(key) <= 0)
            {
                float since;
                if (!_zeroSince.TryGetValue(key, out since)) _zeroSince[key] = Time.time;
                else if (Time.time - since > 2f) { Health.Reset(key); _zeroSince.Remove(key); }
            }
            else _zeroSince.Remove(key);
        }

        // ---- HUD ----------------------------------------------------------------------

        private GUIStyle _top, _hp;

        private void OnGUI()
        {
            try { _window.Draw(); } catch (Exception e) { Log.LogWarning("Settings window: " + e.Message); }

            bool allowed, active, host;
            try { allowed = RoomSettings.RoomAllowsMod(); active = RoomSettings.Active; host = RoomSettings.IsHost; }
            catch { return; }
            if (!allowed) return;

            float s = Screen.height / 1080f;
            if (_top == null)
            {
                _top = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter };
                _hp = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.LowerCenter };
            }
            _top.fontSize = Mathf.RoundToInt(18 * s);
            _hp.fontSize = Mathf.RoundToInt(56 * s);

            if (active)
            {
                string label = "LG" + (RoomSettings.Vamp ? "  ·  VAMP" : "");
                Shadowed(new Rect(0, 8 * s, Screen.width, 30 * s), label, _top, new Color(0.75f, 0.9f, 1f));
                if (host) Shadowed(new Rect(0, 30 * s, Screen.width, 26 * s), $"{_toggleKey.Value}: LG off   {_vampKey.Value}: Vamp   Esc: settings", _top, new Color(1, 1, 1, 0.35f));

                if (_showHealth.Value)
                {
                    var me = Entities.Player(PhotonNetwork.player.ID);
                    if (me != null && me.IsDeath == 0)
                    {
                        int hp = Health.Get(PhotonNetwork.player.ID);
                        float f = hp / (float)Mathf.Max(1, RoomSettings.MaxHealth);
                        Color c = f > 0.5f ? Color.white : f > 0.25f ? new Color(1f, 0.85f, 0.2f) : new Color(1f, 0.3f, 0.25f);
                        Shadowed(new Rect(0, Screen.height - 90 * s, Screen.width, 80 * s), hp.ToString(), _hp, c);
                    }
                }
            }
            else if (host)
            {
                Shadowed(new Rect(0, 8 * s, Screen.width, 30 * s), _toggleKey.Value + ": LG mode", _top, new Color(1, 1, 1, 0.35f));
            }
            GUI.color = Color.white;
        }

        private static void Shadowed(Rect r, string text, GUIStyle st, Color c)
        {
            float o = Mathf.Max(1f, st.fontSize / 18f);
            GUI.color = new Color(0, 0, 0, c.a * 0.8f);
            GUI.Label(new Rect(r.x + o, r.y + o, r.width, r.height), text, st);
            GUI.color = c;
            GUI.Label(r, text, st);
        }
    }
}
