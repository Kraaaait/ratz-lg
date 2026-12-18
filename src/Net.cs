using System;
using UnityEngine;

namespace RatzLg
{
    /// <summary>
    /// Mod traffic over Photon custom events. RATZ never sets PhotonNetwork.OnEventCall,
    /// so these codes are free and unmodded clients drop them.
    /// </summary>
    internal static class Net
    {
        public const byte EvBeam = 171;     // [firing(bool), dir x,y,z (float), length (float)]
        public const byte EvDamage = 172;   // [targetKey(int), damage(int), vamp(bool)]

        private static readonly RaiseEventOptions ToOthers = new RaiseEventOptions { Receivers = ReceiverGroup.Others };

        public static void Hook()
        {
            PhotonNetwork.OnEventCall -= OnEvent;
            PhotonNetwork.OnEventCall += OnEvent;
        }

        private static bool Online => PhotonNetwork.room != null && !PhotonNetwork.offlineMode;

        public static void SendBeam(bool firing, Vector3 dir, float length, bool reliable)
        {
            if (!Online) return;
            PhotonNetwork.RaiseEvent(EvBeam, new object[] { firing, dir.x, dir.y, dir.z, length }, reliable, ToOthers);
        }

        public static void SendDamage(int targetKey, int damage, bool vamp)
        {
            if (!Online) return;
            PhotonNetwork.RaiseEvent(EvDamage, new object[] { targetKey, damage, vamp }, true, ToOthers);
        }

        private static void OnEvent(byte code, object content, int sender)
        {
            try
            {
                var p = Plugin.Instance;
                if (p == null || !RoomSettings.Active) return;
                var a = content as object[];
                if (a == null) return;

                if (code == EvBeam && a.Length >= 5)
                {
                    p.Beams.OnRemote(sender, (bool)a[0],
                        new Vector3(Convert.ToSingle(a[1]), Convert.ToSingle(a[2]), Convert.ToSingle(a[3])),
                        Convert.ToSingle(a[4]));
                }
                else if (code == EvDamage && a.Length >= 3)
                {
                    p.Health.ApplyHit(Convert.ToInt32(a[0]), Convert.ToInt32(a[1]), sender, (bool)a[2]);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bad event " + code + ": " + e.Message); }
        }
    }
}
