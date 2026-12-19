using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace RatzLg
{
    /// <summary>
    /// Puts LG accuracy into the scoreboard. The scoreboard reads HitPerc on each player and
    /// bot. RATZ already sends a player's HitPerc from their own client to everyone, so we
    /// override it on the owner. Bot HitPerc isn't synced by the game, so the host sends it.
    /// Counters reset when LG mode turns on or the player/bot object is recreated.
    /// </summary>
    internal static class Stats
    {
        private const float BotSendInterval = 1f;

        private static readonly Accuracy _local = new Accuracy();
        private static int _localInstance;

        private sealed class BotEntry { public int Instance; public readonly Accuracy Acc = new Accuracy(); }
        private static readonly Dictionary<int, BotEntry> _bots = new Dictionary<int, BotEntry>();
        private static readonly Dictionary<int, byte> _remoteBots = new Dictionary<int, byte>();
        private static float _sendT;

        public static void ResetAll()
        {
            _local.Reset();
            _localInstance = 0;
            _bots.Clear();
            _remoteBots.Clear();
        }

        // ---- local player ----

        private static void SyncLocalInstance()
        {
            var me = Entities.Player(PhotonNetwork.player.ID);
            int id = me != null ? me.GetInstanceID() : 0;
            if (id != _localInstance) { _local.Reset(); _localInstance = id; }
        }

        public static void LocalShot() { SyncLocalInstance(); _local.Shot(); }
        public static void LocalHit() { SyncLocalInstance(); _local.Hit(); }

        // ---- bots (host) ----

        public static Accuracy Bot(MoveCube_BOT bot, int viewId)
        {
            BotEntry e;
            int inst = bot.GetInstanceID();
            if (!_bots.TryGetValue(viewId, out e) || e.Instance != inst)
            {
                e = new BotEntry { Instance = inst };
                _bots[viewId] = e;
            }
            return e.Acc;
        }

        public static void OnBotAccuracy(int[] pairs)
        {
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                _remoteBots[pairs[i]] = (byte)Mathf.Clamp(pairs[i + 1], 0, 100);
        }

        /// <summary>Host: send bot accuracies to the room once a second.</summary>
        public static void Tick()
        {
            if (!RoomSettings.Active || !RoomSettings.IsHost || _bots.Count == 0) return;
            _sendT -= Time.unscaledDeltaTime;
            if (_sendT > 0f) return;
            _sendT = BotSendInterval;

            var pairs = new int[_bots.Count * 2];
            int i = 0;
            foreach (var kv in _bots) { pairs[i++] = kv.Key; pairs[i++] = kv.Value.Acc.Percent; }
            Net.SendBotAccuracy(pairs);
        }

        // ---- scoreboard hooks ----

        [HarmonyPatch(typeof(MoveCubeV2), "Update")]
        internal static class PlayerHitPercPatch
        {
            [HarmonyPostfix]
            private static void Postfix(MoveCubeV2 __instance)
            {
                try
                {
                    if (!RoomSettings.Active) return;
                    if (__instance != Entities.Player(PhotonNetwork.player.ID)) return;   // only our own; others arrive by sync
                    SyncLocalInstance();
                    __instance.HitPerc = _local.Percent;
                }
                catch { }
            }
        }

        public static void ApplyBot(MoveCube_BOT bot, bool owned, int viewId)
        {
            if (owned)
            {
                BotEntry e;
                if (_bots.TryGetValue(viewId, out e) && e.Instance == bot.GetInstanceID()) bot.HitPerc = e.Acc.Percent;
                else bot.HitPerc = 0;
            }
            else
            {
                byte pct;
                if (_remoteBots.TryGetValue(viewId, out pct)) bot.HitPerc = pct;
            }
        }
    }
}
