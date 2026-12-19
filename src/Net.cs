using System;
using UnityEngine;

namespace RatzLg
{
    /// <summary>
    /// Mod traffic over Photon custom events. RATZ never sets PhotonNetwork.OnEventCall,
    /// so these codes are free and unmodded clients drop them.
    /// Shooter keys: a Photon player id, or HealthModel.BotKeyOffset + bot view id.
    /// </summary>
    internal static class Net
    {
        public const byte EvBeam = 171;      // [firing(bool), dir x,y,z (float), length (float), shooterKey(int)]
        public const byte EvDamage = 172;    // [targetKey(int), damage(int), vamp(bool), attackerKey(int)]
        public const byte EvBotAcc = 173;    // int[] { botViewId, accuracy%, botViewId, accuracy%, ... }

        private static readonly RaiseEventOptions ToOthers = new RaiseEventOptions { Receivers = ReceiverGroup.Others };

        public static void Hook()
        {
            PhotonNetwork.OnEventCall -= OnEvent;
            PhotonNetwork.OnEventCall += OnEvent;
        }

        private static bool Online => PhotonNetwork.room != null && !PhotonNetwork.offlineMode;

        public static void SendBeam(int shooterKey, bool firing, Vector3 dir, float length, bool reliable)
        {
            if (!Online) return;
            PhotonNetwork.RaiseEvent(EvBeam, new object[] { firing, dir.x, dir.y, dir.z, length, shooterKey }, reliable, ToOthers);
        }

        public static void SendDamage(int targetKey, int damage, bool vamp, int attackerKey)
        {
            if (!Online) return;
            PhotonNetwork.RaiseEvent(EvDamage, new object[] { targetKey, damage, vamp, attackerKey }, true, ToOthers);
        }

        public static void SendBotAccuracy(int[] pairs)
        {
            if (!Online || pairs.Length == 0) return;
            PhotonNetwork.RaiseEvent(EvBotAcc, pairs, false, ToOthers);
        }

        private static void OnEvent(byte code, object content, int sender)
        {
            try
            {
                var p = Plugin.Instance;
                if (p == null || !RoomSettings.Active) return;

                if (code == EvBotAcc)
                {
                    var pairs = content as int[];
                    if (pairs != null) Stats.OnBotAccuracy(pairs);
                    return;
                }

                var a = content as object[];
                if (a == null) return;

                if (code == EvBeam && a.Length >= 5)
                {
                    int shooter = a.Length >= 6 ? Convert.ToInt32(a[5]) : sender;
                    p.Beams.OnRemote(shooter, (bool)a[0],
                        new Vector3(Convert.ToSingle(a[1]), Convert.ToSingle(a[2]), Convert.ToSingle(a[3])),
                        Convert.ToSingle(a[4]));
                }
                else if (code == EvDamage && a.Length >= 3)
                {
                    int attacker = a.Length >= 4 ? Convert.ToInt32(a[3]) : sender;
                    p.Health.ApplyHit(Convert.ToInt32(a[0]), Convert.ToInt32(a[1]), attacker, (bool)a[2]);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bad event " + code + ": " + e.Message); }
        }
    }
}
