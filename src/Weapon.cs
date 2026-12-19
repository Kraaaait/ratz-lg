using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace RatzLg
{
    /// <summary>
    /// Replaces `Input.GetKey(MainSettingsV2.InputFire)` in PlayerCam.LateUpdate with
    /// Weapon.Gate(key, this). Without LG mode it returns the key state, so the game is
    /// unchanged. In LG mode it runs the lightning gun and returns false, so the rail never fires.
    /// </summary>
    [HarmonyPatch(typeof(PlayerCam), "LateUpdate")]
    internal static class PlayerCamPatch
    {
        internal static int Replaced;

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var inputFire = AccessTools.Field(typeof(MainSettingsV2), nameof(MainSettingsV2.InputFire));
            var getKey = AccessTools.Method(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) });
            var gate = AccessTools.Method(typeof(Weapon), nameof(Weapon.Gate));

            var list = new List<CodeInstruction>(instructions);
            for (int i = 1; i < list.Count; i++)
            {
                if (list[i].Calls(getKey) && list[i - 1].LoadsField(inputFire))
                {
                    var call = new CodeInstruction(OpCodes.Call, gate);
                    call.labels.AddRange(list[i].labels);
                    list[i].labels.Clear();
                    list[i] = call;
                    list.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));   // stack: key, this
                    Replaced++;
                    i++;
                }
            }
            return list;
        }
    }

    internal static class Weapon
    {
        private const int LayerPlayer = 13, LayerBot = 24;
        private const float BeamSendInterval = 0.05f;   // 20 Hz

        private static float _acc, _sendT;
        private static bool _wasFiring;
        private static readonly List<int> _killQueue = new List<int>();

        public static bool Gate(KeyCode key, PlayerCam cam)
        {
            bool held = Input.GetKey(key);
            var p = Plugin.Instance;
            try
            {
                if (p == null || !RoomSettings.Active)
                {
                    StopFiring(p);
                    return held;
                }

                var me = cam.MyMoveCubeScript;
                bool firing = held && !MainSettingsV2.MenuOpen && !MainSettingsV2.Chatting
                              && me != null && me.IsDeath == 0 && me.IsFrozen == 0;

                ProcessKillQueue();

                if (!firing) { StopFiring(p); return false; }

                Vector3 origin = cam.transform.position, dir = cam.transform.forward;
                float range = RoomSettings.Range, interval = RoomSettings.HitInterval;

                RaycastHit hit;
                bool any = Physics.Raycast(origin, dir, out hit, range, cam.mask.value);
                Vector3 end = any ? hit.point : origin + dir * range;

                // Hits happen on a fixed cadence, starting the moment the trigger goes down (like QL).
                if (!_wasFiring) { _acc = interval; _sendT = 0f; }
                _acc += Time.deltaTime;
                for (int n = 0; _acc >= interval && n < 4; n++)
                {
                    _acc -= interval;
                    Stats.LocalShot();   // QL-style accuracy: every cell fired is a shot
                    if (any) DoHit(p, hit);
                }
                if (_acc > interval) _acc = interval;

                Vector3 start = cam.WeaponMuzzle != null ? cam.WeaponMuzzle.transform.position
                                                         : origin - cam.transform.up * 0.1f;
                p.Beams.ShowLocal(start, end);

                _sendT -= Time.deltaTime;
                if (_sendT <= 0f || !_wasFiring)
                {
                    Net.SendBeam(PhotonNetwork.player.ID, true, dir, Vector3.Distance(origin, end), !_wasFiring);
                    _sendT = BeamSendInterval;
                }
                _wasFiring = true;
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log?.LogError("LG error, falling back to vanilla fire: " + e);
                return held;
            }
        }

        private static void StopFiring(Plugin p)
        {
            if (!_wasFiring) return;
            _wasFiring = false;
            if (p != null) p.Beams.HideLocal();
            try { Net.SendBeam(PhotonNetwork.player.ID, false, Vector3.forward, 0f, true); } catch { }
        }

        private static void DoHit(Plugin p, RaycastHit hit)
        {
            int? target = ResolveTarget(hit);
            if (!target.HasValue) return;

            int key = target.Value, dmg = RoomSettings.Damage, me = PhotonNetwork.player.ID;
            bool vamp = RoomSettings.Vamp;
            Stats.LocalHit();
            bool killed = p.Health.ApplyHit(key, dmg, me, vamp);
            Net.SendDamage(key, dmg, vamp, me);
            p.HitSound.Play();
            if (killed && !_killQueue.Contains(key)) _killQueue.Add(key);
        }

        /// <summary>Hand kills to the game's own pipeline (death effects, SendKill to the host).
        /// MainNetwork handles one PlayerHit per frame, so wait while it is busy.</summary>
        private static void ProcessKillQueue()
        {
            if (_killQueue.Count == 0 || MainNetwork.PlayerHit != 0) return;
            int key = _killQueue[0];
            _killQueue.RemoveAt(0);

            bool bot = key >= HealthModel.BotKeyOffset;
            int id = bot ? key - HealthModel.BotKeyOffset : key;
            if (bot)
            {
                var mn = GameObject.Find("MainNetwork");
                var main = mn != null ? mn.GetComponent<MainNetwork>() : null;
                if (Equals(PhotonNetwork.room.CustomProperties["mode"], "Standard") && main != null && main.PlayVsBot == 1)
                    id = 999;   // same special case as the rail code
            }
            MainNetwork.PlayerHit_IsBot = bot ? 1 : 0;
            MainNetwork.PlayerHitCrotchHead = 0;
            MainNetwork.PlayerHit = id;
        }

        public static void ForgetKill(int key) { _killQueue.Remove(key); }

        /// <summary>Key for a valid enemy under the beam, or null (walls, teammates, shielded, dead, self).</summary>
        private static int? ResolveTarget(RaycastHit hit)
        {
            int layer = hit.transform.gameObject.layer;
            if (layer != LayerPlayer && layer != LayerBot) return null;

            var parent = hit.transform.parent;
            var anim = parent != null ? parent.GetComponent<Rat_Anim>() : null;
            if (anim == null) return null;
            int owner = anim.owner;

            if (layer == LayerBot)
            {
                var bot = Entities.Bot(owner);
                if (bot == null || bot.IsDeath != 0 || Entities.ShieldUp(bot.Shield)) return null;
                return HealthModel.BotKeyOffset + owner;
            }

            if (owner == PhotonNetwork.player.ID) return null;
            var pl = Entities.Player(owner);
            if (pl == null || pl.IsDeath != 0 || pl.IsFrozen != 0 || Entities.ShieldUp(pl.Shield)) return null;

            object type = PhotonNetwork.room.CustomProperties["type"];
            bool ffa = Equals(type, "DM") || Equals(type, "Duel");
            if (!ffa && pl.PlayerTeam > 0 && pl.PlayerTeam == MainNetwork.MyTeam) return null;   // teammate
            return owner;
        }
    }

    internal static class Entities
    {
        public static MoveCubeV2 Player(int id)
        {
            var list = MainNetwork.LocalPlayerList;
            if (list == null || id < 0 || id >= list.Length || list[id] == null) return null;
            return list[id].GetComponent<MoveCubeV2>();
        }

        public static MoveCube_BOT Bot(int id)
        {
            var list = MainNetwork.LocalBotList;
            if (list == null || id < 0 || id >= list.Length || list[id] == null) return null;
            return list[id].GetComponent<MoveCube_BOT>();
        }

        /// <summary>Is the shooter with this key alive, and its visible model.</summary>
        public static bool Alive(int key, out GameObject model)
        {
            model = null;
            if (key >= HealthModel.BotKeyOffset)
            {
                var b = Bot(key - HealthModel.BotKeyOffset);
                if (b == null || b.IsDeath != 0) return false;
                model = b.Enemy_Rat_anim != null ? b.Enemy_Rat_anim : b.gameObject;
                return true;
            }
            var p = Player(key);
            if (p == null || p.IsDeath != 0 || p.IsFrozen != 0) return false;
            model = p.Enemy_Rat_anim != null ? p.Enemy_Rat_anim : p.gameObject;
            return true;
        }

        public static bool ShieldUp(GameObject shield)
        {
            if (shield == null) return false;
            var r = shield.GetComponent<Renderer>();
            return r != null && r.enabled;
        }
    }
}
