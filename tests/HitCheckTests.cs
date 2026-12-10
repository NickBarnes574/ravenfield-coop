// Pure tests for RavenM/Combat/HitCheckModel.cs. Run: ./tests/run.sh
using System;
using RavenM.Combat;

static class HitCheckTests
{
    static int fails, checks;
    static void T(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

    static HitFacts Good(int id, float now = 0f)
    {
        return new HitFacts { HitId = id, SourceId = 13337, TargetKnown = true, SourceKnown = true, SourceOwnedBySender = true,
            ShooterToTarget = 80f, PointToTarget = 0.5f, HealthDamage = 40f, Now = now };
    }

    static int Main()
    {
        var c = new HitChecker();
        T(c.Check(Good(1)) == HitVerdict.Accept, "plain hit accepted");
        T(c.Check(Good(1)) == HitVerdict.Duplicate, "same id twice = duplicate (applied once)");
        var other = Good(1); other.SourceId = 99;
        T(c.Check(other) == HitVerdict.Accept, "same id from another source is a different hit");

        var f = Good(2); f.SourceKnown = false; T(c.Check(f) == HitVerdict.UnknownSource, "unknown source");
        f = Good(3); f.SourceOwnedBySender = false; T(c.Check(f) == HitVerdict.NotYourActor, "shooting as someone else's actor");
        f = Good(4); f.TargetKnown = false; T(c.Check(f) == HitVerdict.UnknownTarget, "unknown target");
        f = Good(5); f.TargetDead = true; T(c.Check(f) == HitVerdict.TargetDead, "already dead (late hit)");
        f = Good(6); f.HealthDamage = 50000f; T(c.Check(f) == HitVerdict.TooMuchDamage, "absurd damage");
        f = Good(60); f.HealthDamage = 1200f; T(c.Check(f) == HitVerdict.Accept, "direct rocket hit (1200) accepted");
        f = Good(7); f.HealthDamage = -1f; T(c.Check(f) == HitVerdict.TooMuchDamage, "negative damage");
        f = Good(8); f.HealthDamage = float.NaN; T(c.Check(f) == HitVerdict.TooMuchDamage, "NaN damage");
        f = Good(9); f.ShooterToTarget = 3000f; T(c.Check(f) == HitVerdict.TooFar, "too far");
        f = Good(10); f.PointToTarget = 10f; T(c.Check(f) == HitVerdict.PointOff, "direct hit far from target");
        f = Good(11); f.PointToTarget = 10f; f.Splash = true; T(c.Check(f) == HitVerdict.Accept, "splash 10 m away is fine");
        f = Good(12); f.PointToTarget = 30f; f.Splash = true; T(c.Check(f) == HitVerdict.PointOff, "splash 30 m away is not");
        f = Good(13); f.ShooterToTarget = float.NaN; T(c.Check(f) == HitVerdict.TooFar, "NaN range");

        // a rejected hit is not remembered: a later valid report with the same id still counts
        f = Good(14); f.TargetDead = true; c.Check(f);
        T(c.Check(Good(14)) == HitVerdict.Accept, "rejected id not burned");

        // rate: 40 per source per second
        var r = new HitChecker();
        int ok = 0;
        for (int i = 0; i < 60; i++) if (r.Check(Good(100 + i, 5.0f + i * 0.01f)) == HitVerdict.Accept) ok++;
        T(ok == 40, "40 accepted within one second, got " + ok);
        T(r.Check(Good(500, 6.1f)) == HitVerdict.Accept, "accepted again after the window");
        T(r.Counts[(int)HitVerdict.RateLimited] == 20, "20 rate limited counted");
        T(r.Summary().StartsWith("hits accepted 41") && r.Summary().Contains("RateLimited 20"), "summary: " + r.Summary());

        r.Reset();
        T(r.Check(Good(100, 0f)) == HitVerdict.Accept && r.Counts[0] == 1, "reset clears ids and counts");

        Console.WriteLine("HitCheck: " + (checks - fails) + "/" + checks + " passed");
        return fails == 0 ? 0 : 1;
    }
}
