// Pure tests for RavenM/Coop/CoopRadioModel.cs (COOP-04c radio). Run: ./tests/run.sh
using System;
using RavenM.Coop;

static class CoopRadioTests
{
    static int fails, checks;
    static void T(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

    static int Main()
    {
        // Routes by the game's routine name.
        T(CoopRadioModel.RouteOf("IncomingPatrol") == RadioRoute.Nearest, "incoming patrol: nearest player");
        T(CoopRadioModel.RouteOf("IncomingHelicopter") == RadioRoute.Nearest, "incoming vehicle: nearest player");
        T(CoopRadioModel.RouteOf("PatrolInvestigating") == RadioRoute.Nearest, "patrol investigating: nearest player");
        T(CoopRadioModel.RouteOf("SpottedDefenders") == RadioRoute.Nearest, "spotted defenders: nearest player");
        T(CoopRadioModel.RouteOf("AreaClear") == RadioRoute.Nearest, "area clear: nearest player");
        T(CoopRadioModel.RouteOf("C4Planted") == RadioRoute.Host, "C4 planted: host's order");
        T(CoopRadioModel.RouteOf("TakingFire") == RadioRoute.Host, "taking fire outside the squad pass: host");
        T(CoopRadioModel.RouteOf("StartPlaying") == RadioRoute.All, "mission start: both");
        T(CoopRadioModel.RouteOf("ClearCompleted") == RadioRoute.All, "objective done: both");
        T(CoopRadioModel.RouteOf("StartExfil") == RadioRoute.All, "exfil: both");
        T(CoopRadioModel.RouteOf("TeamWipe") == RadioRoute.All, "team wipe: both");
        T(CoopRadioModel.RouteOf("PlayerDied") == RadioRoute.All, "man down: both");
        T(CoopRadioModel.RouteOf(null) == RadioRoute.All, "unknown: both");
        T(CoopRadioModel.RouteOf("SomethingNew") == RadioRoute.All, "new routine: both");

        // Nearest side.
        T(CoopRadioModel.Nearest(100f, 400f) == RadioAudience.Host, "host nearer");
        T(CoopRadioModel.Nearest(400f, 100f) == RadioAudience.Guest, "guest nearer");
        T(CoopRadioModel.Nearest(100f, 100f) == RadioAudience.Host, "tie goes to the host");
        T(CoopRadioModel.Nearest(-1f, 100f) == RadioAudience.Guest, "host side all dead: guest");
        T(CoopRadioModel.Nearest(100f, -1f) == RadioAudience.Host, "no guest side: host");
        T(CoopRadioModel.Nearest(-1f, -1f) == RadioAudience.All, "nobody alive: both");
        T(CoopRadioModel.Nearest(0f, 5f) == RadioAudience.Host, "zero distance counts");

        // Decide + delivery.
        T(CoopRadioModel.Decide(RadioRoute.All, 1f, 0f) == RadioAudience.All, "all ignores distance");
        T(CoopRadioModel.Decide(RadioRoute.Host, 9f, 0f) == RadioAudience.Host, "host route ignores distance");
        T(CoopRadioModel.Decide(RadioRoute.Nearest, 9f, 1f) == RadioAudience.Guest, "nearest uses distance");
        T(CoopRadioModel.ShowOnHost(RadioAudience.All) && CoopRadioModel.SendToGuest(RadioAudience.All), "all: both show");
        T(CoopRadioModel.ShowOnHost(RadioAudience.Host) && !CoopRadioModel.SendToGuest(RadioAudience.Host), "host: host only");
        T(!CoopRadioModel.ShowOnHost(RadioAudience.Guest) && CoopRadioModel.SendToGuest(RadioAudience.Guest), "guest: guest only");

        // Radioman relays.
        T(CoopRadioModel.Relays("IncomingPatrol", RadioAudience.Guest), "patrol heard by guest: relayed to host");
        T(CoopRadioModel.Relays("TakingFire", RadioAudience.Host), "taking fire heard by host: relayed to guest");
        T(!CoopRadioModel.Relays("IncomingPatrol", RadioAudience.All), "a line both heard is never relayed");
        T(!CoopRadioModel.Relays("C4Planted", RadioAudience.Host), "C4 is not relayed");
        T(!CoopRadioModel.Relays(null, RadioAudience.Host), "relay lines themselves are not relayed");
        T(CoopRadioModel.Other(RadioAudience.Host) == RadioAudience.Guest && CoopRadioModel.Other(RadioAudience.Guest) == RadioAudience.Host, "other side");
        T(CoopRadioModel.RelayText("AreaClear", "RED-2") == "#relay|AreaClear|RED-2", "relay marker");
        T(CoopRadioModel.RelayDue(5f, -1f), "first relay is due");
        T(!CoopRadioModel.RelayDue(15f, 0f), "same relay within 20 s is skipped");
        T(CoopRadioModel.RelayDue(20f, 0f), "after 20 s it relays again");
        T(!CoopRadioModel.RelayDue(30f, -1f, 25f), "another kind within 8 s of any relay is skipped");
        T(CoopRadioModel.RelayDue(33f, -1f, 25f), "8 s after any relay a new kind relays");
        T(!CoopRadioModel.RelayDue(33f, 20f, 25f), "per-kind cooldown still applies");
        T(CoopRadioModel.AckText("BLUE-2") == "#ack|BLUE-2", "ack marker");

        Console.WriteLine("CoopRadio: " + (checks - fails) + "/" + checks + " passed");
        return fails == 0 ? 0 : 1;
    }
}
