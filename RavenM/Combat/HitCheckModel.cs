// Gate C: the host's check of a hit a guest reports (approved 9 Dec: owner-simulated movement, shooter-reported hits
// validated by the host, which applies them and tells everyone). Pure: no Unity, no Steam, so tests/run.sh covers it.
//
// Deliberately NOT checked: line of sight (splash, penetration and the host's slightly older view of moving actors
// would reject real hits); friendly fire (the game's own Damage rules decide that when the host applies the hit).
using System.Collections.Generic;

namespace RavenM.Combat
{
    public enum HitVerdict { Accept, Duplicate, UnknownTarget, TargetDead, UnknownSource, NotYourActor, TooFar, PointOff, TooMuchDamage, RateLimited }

    public struct HitFacts
    {
        public int HitId;
        public int SourceId;
        public bool TargetKnown, TargetDead, SourceKnown, SourceOwnedBySender;
        public float ShooterToTarget;   // m, host's view
        public float PointToTarget;     // m, reported hit point to the host's target position
        public float HealthDamage;
        public bool Splash;
        public float Now;               // s
    }

    public class HitChecker
    {
        public float MaxRange = 1500f;          // longest vanilla engagement incl. vehicles' guns, with margin
        public float MaxPointOffset = 6f;       // direct hit: host's target position lags the guest's by ~1 RTT
        public float MaxSplashOffset = 20f;     // explosions hit actors well away from the impact point
        public float MaxDamage = 5000f;         // one hit; a vanilla direct rocket hit did 1200 (Gate C run 3), so 1000 was too low
        public int MaxPerSecond = 40;           // per source actor: full-auto + shotgun pellets + splash on a group

        readonly HashSet<long> seen = new HashSet<long>();
        readonly Dictionary<int, Queue<float>> recent = new Dictionary<int, Queue<float>>();
        public readonly int[] Counts = new int[10];

        public void Reset() { seen.Clear(); recent.Clear(); for (int i = 0; i < Counts.Length; i++) Counts[i] = 0; }

        public HitVerdict Check(HitFacts f)
        {
            var v = Judge(f);
            Counts[(int)v]++;
            return v;
        }

        HitVerdict Judge(HitFacts f)
        {
            long key = ((long)f.SourceId << 32) | (uint)f.HitId;
            if (seen.Contains(key)) return HitVerdict.Duplicate;
            if (!f.SourceKnown) return HitVerdict.UnknownSource;
            if (!f.SourceOwnedBySender) return HitVerdict.NotYourActor;
            if (!f.TargetKnown) return HitVerdict.UnknownTarget;
            if (f.TargetDead) return HitVerdict.TargetDead;
            if (float.IsNaN(f.HealthDamage) || f.HealthDamage < 0f || f.HealthDamage > MaxDamage) return HitVerdict.TooMuchDamage;
            if (float.IsNaN(f.ShooterToTarget) || f.ShooterToTarget > MaxRange) return HitVerdict.TooFar;
            if (float.IsNaN(f.PointToTarget) || f.PointToTarget > (f.Splash ? MaxSplashOffset : MaxPointOffset)) return HitVerdict.PointOff;

            Queue<float> q;
            if (!recent.TryGetValue(f.SourceId, out q)) { q = new Queue<float>(); recent[f.SourceId] = q; }
            while (q.Count > 0 && f.Now - q.Peek() >= 1f) q.Dequeue();
            if (q.Count >= MaxPerSecond) return HitVerdict.RateLimited;
            q.Enqueue(f.Now);

            if (seen.Count > 50000) seen.Clear();   // bounded; ids repeat only after ~4 billion hits per source
            seen.Add(key);
            return HitVerdict.Accept;
        }

        public string Summary()
        {
            var sb = new System.Text.StringBuilder("hits accepted " + Counts[0]);
            for (int i = 1; i < Counts.Length; i++) if (Counts[i] > 0) sb.Append(" " + (HitVerdict)i + " " + Counts[i]);
            return sb.ToString();
        }
    }
}
