namespace RatzLg
{
    /// <summary>
    /// Quake Live-style LG accuracy: every cell the gun fires is a shot, every cell that
    /// damages an enemy is a hit. Kills don't count extra.
    /// </summary>
    public sealed class Accuracy
    {
        public int Shots, Hits;

        public void Shot() { Shots++; }
        public void Hit() { if (Hits < Shots) Hits++; }
        public void Reset() { Shots = Hits = 0; }

        /// <summary>Rounded percentage, 0 before the first shot.</summary>
        public byte Percent
        {
            get
            {
                if (Shots <= 0) return 0;
                int p = (int)System.Math.Round(Hits * 100.0 / Shots, System.MidpointRounding.AwayFromZero);
                return (byte)(p < 0 ? 0 : p > 100 ? 100 : p);
            }
        }
    }
}
