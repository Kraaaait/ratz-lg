using System.Collections.Generic;

namespace RatzLg
{
    /// <summary>
    /// Engine-agnostic health table. Every modded client applies the same damage events to
    /// its own copy, so all clients agree without a central authority. Keys are Photon
    /// player ids for players and BotKeyOffset + index for bots.
    /// </summary>
    public sealed class HealthModel
    {
        public const int BotKeyOffset = 100000;

        public int MaxHealth = 100;
        private readonly Dictionary<int, int> _hp = new Dictionary<int, int>();

        public int Get(int key)
        {
            int v;
            return _hp.TryGetValue(key, out v) ? v : MaxHealth;
        }

        public void Reset(int key) { _hp[key] = MaxHealth; }
        public void ResetAll() { _hp.Clear(); }

        /// <summary>
        /// Apply one hit. With vamp on, the attacker heals by the damage actually dealt,
        /// up to MaxHealth. Returns true if this hit took the target from above 0 to 0.
        /// </summary>
        public bool ApplyHit(int target, int damage, int attacker, bool vamp)
        {
            int before = Get(target);
            if (before <= 0 || damage <= 0) return false;

            int after = before - damage;
            if (after < 0) after = 0;
            _hp[target] = after;

            if (vamp && attacker != target)
            {
                int dealt = before - after;
                int a = Get(attacker);
                if (a > 0) _hp[attacker] = System.Math.Min(MaxHealth, a + dealt);
            }
            return after == 0;
        }
    }
}
