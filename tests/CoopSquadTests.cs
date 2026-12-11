// Pure tests for RavenM/Coop/CoopSquadModel.cs (COOP-04c). Run: ./tests/run.sh
using System;
using RavenM.Coop;

static class CoopSquadTests
{
    static int fails, checks;
    static void T(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

    static int Main()
    {
        // Session total split (Nick 11 Dec): 4 = 2 + 2, odd one stays with the host.
        T(CoopSquadModel.GuestShare(4, true) == 2, "4 -> guest 2");
        T(CoopSquadModel.GuestShare(3, true) == 1, "3 -> guest 1, host 2");
        T(CoopSquadModel.GuestShare(1, true) == 0, "1 -> host keeps it");
        T(CoopSquadModel.GuestShare(0, true) == 0, "0 -> none");
        T(CoopSquadModel.GuestShare(4, false) == 0, "no guest -> host keeps all");

        // Squad ids.
        T(CoopSquadModel.EncodeIds(new[] { 3, 17 }) == "3,17", "encode ids");
        var ids = CoopSquadModel.DecodeIds("3,17,x,17");
        T(ids.Count == 2 && ids[0] == 3 && ids[1] == 17, "decode ids skips junk and repeats");
        T(CoopSquadModel.DecodeIds("").Count == 0 && CoopSquadModel.DecodeIds(null).Count == 0, "decode empty");

        // Order round trip.
        var m = new SquadOrderMsg { Seq = 7, Kind = SquadOrderKind.Move, X = 12.5f, Y = -3f, Z = 400.25f, Vehicle = -1 };
        SquadOrderMsg d;
        T(SquadOrderMsg.TryDecode(m.Encode(), out d) && d.Seq == 7 && d.Kind == SquadOrderKind.Move && Math.Abs(d.X - 12.5f) < 0.01f && Math.Abs(d.Z - 400.25f) < 0.01f && d.Vehicle == -1, "move round trip");
        var e = new SquadOrderMsg { Seq = 8, Kind = SquadOrderKind.Enter, Vehicle = 42 };
        T(SquadOrderMsg.TryDecode(e.Encode(), out d) && d.Kind == SquadOrderKind.Enter && d.Vehicle == 42, "enter round trip");
        T(!SquadOrderMsg.TryDecode("", out d), "empty rejected");
        T(!SquadOrderMsg.TryDecode("1|Dance|0|0|0|-1", out d), "unknown kind rejected");
        T(!SquadOrderMsg.TryDecode("1|99|0|0|0|-1", out d), "numeric kind out of range rejected");
        T(!SquadOrderMsg.TryDecode("1|Move|0|0|-1", out d), "short message rejected");
        T(!SquadOrderMsg.TryDecode("a|Move|0|0|0|-1", out d), "bad seq rejected");

        // New-ness and vehicle needs.
        T(CoopSquadModel.IsNew(0, new SquadOrderMsg { Seq = 1 }), "first order is new");
        T(!CoopSquadModel.IsNew(5, new SquadOrderMsg { Seq = 5 }), "same seq not new");
        T(CoopSquadModel.IsNew(9, new SquadOrderMsg { Seq = 1 }), "rejoined guest restarts at 1");
        T(!CoopSquadModel.IsNew(0, new SquadOrderMsg { Seq = 0 }), "seq 0 = nothing sent");
        T(CoopSquadModel.NeedsVehicle(SquadOrderKind.Exit) && !CoopSquadModel.NeedsVehicle(SquadOrderKind.Follow), "vehicle needs");

        Console.WriteLine("CoopSquad: " + (checks - fails) + "/" + checks + " passed");
        return fails == 0 ? 0 : 1;
    }
}
