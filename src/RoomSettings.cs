using System;
using PhotonHashtable = ExitGames.Client.Photon.Hashtable;

namespace RatzLg
{
    /// <summary>
    /// Host-controlled settings stored as Photon room properties, so every modded client
    /// plays by the same rules. Unmodded clients ignore unknown room properties.
    /// </summary>
    internal static class RoomSettings
    {
        public const string KeyOn = "lgmod", KeyVamp = "lgvamp", KeyHp = "lghp",
                            KeyDmg = "lgdmg", KeyRate = "lgrate", KeyRange = "lgrange";

        /// <summary>Private (unlisted) rooms or offline play only, never public lobbies.</summary>
        public static bool RoomAllowsMod()
        {
            var room = PhotonNetwork.room;
            return room != null && (PhotonNetwork.offlineMode || !room.IsVisible);
        }

        public static bool Active => RoomAllowsMod() && Int(KeyOn, 0) == 1;
        public static bool Vamp => Int(KeyVamp, 0) == 1;
        public static int MaxHealth => Math.Max(1, Int(KeyHp, 100));
        public static int Damage => Math.Max(1, Int(KeyDmg, 6));
        public static float HitInterval => Math.Max(10, Int(KeyRate, 50)) / 1000f;
        public static float Range => Math.Max(1f, Float(KeyRange, 100f));

        public static bool IsHost
        {
            get { try { return PhotonNetwork.isMasterClient; } catch { return false; } }
        }

        public static void Push(bool on, bool vamp, int hp, int dmg, int rateMs, float range)
        {
            PhotonNetwork.room.SetCustomProperties(new PhotonHashtable
            {
                { KeyOn, on ? 1 : 0 }, { KeyVamp, vamp ? 1 : 0 }, { KeyHp, hp },
                { KeyDmg, dmg }, { KeyRate, rateMs }, { KeyRange, range },
            });
        }

        private static object Raw(string key)
        {
            var room = PhotonNetwork.room;
            return room == null ? null : room.CustomProperties[key];
        }

        private static int Int(string key, int def)
        {
            var v = Raw(key);
            try { return v == null ? def : Convert.ToInt32(v); } catch { return def; }
        }

        private static float Float(string key, float def)
        {
            var v = Raw(key);
            try { return v == null ? def : Convert.ToSingle(v); } catch { return def; }
        }
    }
}
