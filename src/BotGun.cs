using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace RatzLg
{
    /// <summary>
    /// Bots use the lightning gun in LG mode. Bot AI runs only on the client that owns the
    /// bot (the host), and only that client runs this code. Each bot's own rail is held on
    /// cooldown, and the bot fires LG cells at its current target instead. Each cell hits
    /// with the bot's usual skill-based chance (Hitrate x the "target standing still" bonus,
    /// the same roll RATZ uses for a rail shot). Kills go through the game's own
    /// BotKillPlayer / BotKillBot calls.
    /// </summary>
    [HarmonyPatch(typeof(MoveCube_BOT), "Update")]
    internal static class BotPatch
    {
        private static bool _loggedError;

        [HarmonyPrefix]
        private static void Prefix(MoveCube_BOT __instance)
        {
            try
            {
                if (RoomSettings.Active && BotGun.Owns(__instance))
                    BotGun.LeftMouseDelay(__instance) = 0.5f;   // never reaches 0, so the rail never fires
            }
            catch { }
        }

        [HarmonyPostfix]
        private static void Postfix(MoveCube_BOT __instance)
        {
            try
            {
                if (!RoomSettings.Active) return;
                bool owned = BotGun.Owns(__instance);
                int view = BotGun.ViewId(__instance);
                if (owned) BotGun.Tick(__instance, view);
                Stats.ApplyBot(__instance, owned, view);
            }
            catch (Exception e)
            {
                if (!_loggedError) { _loggedError = true; Plugin.Log.LogError("Bot LG error: " + e); }
            }
        }
    }

    internal static class BotGun
    {
        internal static readonly AccessTools.FieldRef<MoveCube_BOT, float> LeftMouseDelay =
            AccessTools.FieldRefAccess<MoveCube_BOT, float>("LeftMouseDelay");
        private static readonly AccessTools.FieldRef<MoveCube_BOT, float> PlayerJustStanding =
            AccessTools.FieldRefAccess<MoveCube_BOT, float>("PlayerJustStanding");
        private static readonly AccessTools.FieldRef<MoveCube_BOT, int> Load =
            AccessTools.FieldRefAccess<MoveCube_BOT, int>("LOAD");

        private const float BeamSendInterval = 0.05f;

        private sealed class State
        {
            public bool Firing;
            public float Acc, SendT;
            public Vector3 Offset, AimOffset;   // where the beam lands relative to the target
        }
        private static readonly Dictionary<int, State> _states = new Dictionary<int, State>();

        public static bool Owns(MoveCube_BOT bot)
        {
            var pv = bot.GetComponent<PhotonView>();
            return pv != null ? pv.isMine : RoomSettings.IsHost;
        }

        public static int ViewId(MoveCube_BOT bot)
        {
            var pv = bot.GetComponent<PhotonView>();
            return pv != null ? pv.viewID : -1;
        }

        public static void Tick(MoveCube_BOT bot, int view)
        {
            var p = Plugin.Instance;
            if (p == null || view < 0) return;
            int botKey = HealthModel.BotKeyOffset + view;

            State st;
            if (!_states.TryGetValue(view, out st)) _states[view] = st = new State();

            // ---- pick a valid target ----
            GameObject target = bot.Target;
            if (Load(bot) == 0 || bot.IsDeath != 0 || target == null || bot.Controller == null) { Stop(st, botKey); return; }

            var parent = target.transform.parent;
            var pv = target.GetComponent<PhotonView>();
            if (parent == null || pv == null) { Stop(st, botKey); return; }

            bool isPlayer = parent.gameObject.name == "MainNetwork";
            bool isBot = parent.gameObject.name == "BOTS";
            int targetKey, targetId;
            GameObject model;
            if (isPlayer)
            {
                targetId = pv.ownerId;
                var pl = Entities.Player(targetId);
                if (pl == null || pl.IsDeath != 0 || pl.IsFrozen != 0 || Entities.ShieldUp(pl.Shield)) { Stop(st, botKey); return; }
                targetKey = targetId;
                model = pl.Enemy_Rat_anim;
            }
            else if (isBot)
            {
                targetId = pv.viewID;
                var tb = Entities.Bot(targetId);
                if (tb == null || tb.IsDeath != 0 || Entities.ShieldUp(tb.Shield)) { Stop(st, botKey); return; }
                targetKey = HealthModel.BotKeyOffset + targetId;
                model = tb.Enemy_Rat_anim;
            }
            else { Stop(st, botKey); return; }

            Vector3 from = bot.Controller.transform.position;
            Vector3 aimAt = (model != null ? model.transform.position : target.transform.position) + new Vector3(0f, 0.15f, 0f);
            float dist = Vector3.Distance(from, aimAt);
            if (dist > RoomSettings.Range || Physics.Linecast(from, aimAt, bot.mask_Movement.value)) { Stop(st, botKey); return; }

            // ---- fire cells ----
            float interval = RoomSettings.HitInterval;
            if (!st.Firing) { st.Acc = interval; st.SendT = 0f; st.Offset = st.AimOffset = MissOffset(); }
            st.Acc += Time.deltaTime;

            var acc = Stats.Bot(bot, view);
            float chance = Mathf.Clamp(bot.Hitrate * PlayerJustStanding(bot) / 10f * p.BotAccuracyScale, 0.02f, 0.95f);
            for (int n = 0; st.Acc >= interval && n < 4; n++)
            {
                st.Acc -= interval;
                acc.Shot();
                if (UnityEngine.Random.value < chance)
                {
                    acc.Hit();
                    st.AimOffset = UnityEngine.Random.insideUnitSphere * 0.08f;
                    int dmg = RoomSettings.Damage;
                    bool vamp = RoomSettings.Vamp;
                    bool killed = p.Health.ApplyHit(targetKey, dmg, botKey, vamp);
                    Net.SendDamage(targetKey, dmg, vamp, botKey);
                    if (killed) { Kill(bot, view, isPlayer, targetId); Stop(st, botKey); return; }
                }
                else st.AimOffset = MissOffset();
            }
            if (st.Acc > interval) st.Acc = interval;

            // ---- beam: drawn here and broadcast like a player's ----
            st.Offset = Vector3.Lerp(st.Offset, st.AimOffset, 1f - Mathf.Exp(-30f * Time.deltaTime));
            Vector3 end = aimAt + st.Offset;
            Vector3 dir = (end - from).normalized;
            float len = Vector3.Distance(from, end);
            p.Beams.OnRemote(botKey, true, dir, len);

            st.SendT -= Time.deltaTime;
            if (st.SendT <= 0f || !st.Firing)
            {
                Net.SendBeam(botKey, true, dir, len, !st.Firing);
                st.SendT = BeamSendInterval;
            }
            st.Firing = true;
        }

        private static Vector3 MissOffset() => UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(0.45f, 1.2f);

        private static void Stop(State st, int botKey)
        {
            if (!st.Firing) return;
            st.Firing = false;
            var p = Plugin.Instance;
            if (p != null) p.Beams.OnRemote(botKey, false, Vector3.forward, 0f);
            try { Net.SendBeam(botKey, false, Vector3.forward, 0f, true); } catch { }
        }

        /// <summary>Same calls the bot's rail makes on a hit.</summary>
        private static void Kill(MoveCube_BOT bot, int view, bool isPlayer, int targetId)
        {
            var mn = GameObject.Find("MainNetwork");
            var pv = mn != null ? mn.GetComponent<PhotonView>() : null;
            if (pv == null) return;

            if (isPlayer) pv.RPC("BotKillPlayer", PhotonTargets.All, targetId, view);
            else pv.RPC("BotKillBot", PhotonTargets.All, targetId, view);

            if (!Equals(PhotonNetwork.room.CustomProperties["mode"], "Standard")) bot.Kills++;
            bot.Target = null;
        }

        public static void ResetAll() { _states.Clear(); }
    }
}
