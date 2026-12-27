// Pure tests for RavenM/DevSession/HandshakeModel.cs. Run: ./tests/run.sh
using System;
using RavenM.DevSession;

static class HandshakeTests
{
    static int fails, checks;
    static void T(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

    static PeerInfo Host() { return new PeerInfo { RavenMBuild = "INDEV-EA40-0-9-1-abc", ReloadedVersion = "0.68.7", GameBuild = "EA40", Name = "host" }; }

    static int Main()
    {
        // round trips
        var hello = new DevMessage { Type = DevMsg.Hello, Info = Host() };
        var d = Handshake.Decode(Handshake.Encode(hello));
        T(d != null && d.Type == DevMsg.Hello && d.Protocol == Handshake.Protocol, "hello round trip");
        T(d != null && d.Info.RavenMBuild == "INDEV-EA40-0-9-1-abc" && d.Info.ReloadedVersion == "0.68.7" && d.Info.GameBuild == "EA40" && d.Info.Name == "host", "hello fields");
        var w = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.Welcome, SessionId = 0xDEADBEEF, PeerId = 2, Info = Host() }));
        T(w != null && w.SessionId == 0xDEADBEEF && w.PeerId == 2 && w.Info.Name == "host", "welcome round trip");
        var rj = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.Reject, Reason = "Session is full" }));
        T(rj != null && rj.Reason == "Session is full", "reject round trip");
        var p = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.Ping, SessionId = 7, Stamp = 123456 }));
        T(p != null && p.SessionId == 7 && p.Stamp == 123456, "ping round trip");
        T(Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.Bye, Reason = "" })).Type == DevMsg.Bye, "bye round trip");

        // unicode + truncation
        var longName = new string('é', 200);
        var u = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.Hello, Info = new PeerInfo { Name = longName } }));
        T(u != null, "over-long string truncated, still decodes");
        T(u == null || System.Text.Encoding.UTF8.GetByteCount(u.Info.Name) <= Handshake.MaxString, "name bounded");

        // malformed input
        var good = Handshake.Encode(hello);
        T(Handshake.Decode(null) == null, "null");
        T(Handshake.Decode(new byte[0]) == null, "empty");
        T(Handshake.Decode(new byte[] { 1, 2, 3 }) == null, "short");
        var badMagic = (byte[])good.Clone(); badMagic[0] = (byte)'X';
        T(Handshake.Decode(badMagic) == null, "bad magic");
        var badType = (byte[])good.Clone(); badType[6] = 99;
        T(Handshake.Decode(badType) == null, "unknown type");
        var cut = new byte[good.Length - 3]; Array.Copy(good, cut, cut.Length);
        T(Handshake.Decode(cut) == null, "truncated");
        var extra = new byte[good.Length + 1]; Array.Copy(good, extra, good.Length);
        T(Handshake.Decode(extra) == null, "trailing byte");
        T(Handshake.Decode(new byte[Handshake.MaxMessage + 1]) == null, "oversized");
        var lie = (byte[])good.Clone(); lie[7] = 250;   // first string claims 250 bytes
        T(Handshake.Decode(lie) == null, "string length lies");
        var rnd = new Random(42);
        bool threw = false;
        for (int i = 0; i < 2000; i++)
        {
            var b = new byte[rnd.Next(0, 80)]; rnd.NextBytes(b);
            if (b.Length >= 4 && i % 2 == 0) { b[0] = (byte)'R'; b[1] = (byte)'V'; b[2] = (byte)'C'; b[3] = (byte)'O'; }
            try { Handshake.Decode(b); } catch { threw = true; }
        }
        T(!threw, "random bytes never throw");

        // host decision
        T(Handshake.Check(d, Host(), 0, 1) == null, "matching hello accepted");
        T(Handshake.Check(null, Host(), 0, 1) == "Malformed hello", "null hello");
        T(Handshake.Check(new DevMessage { Type = DevMsg.Ping }, Host(), 0, 1) == "Expected hello", "wrong first message");
        var oldProto = Handshake.Decode(Handshake.Encode(hello)); oldProto.Protocol = 0;
        T(Handshake.Check(oldProto, Host(), 0, 1).StartsWith("Protocol 0"), "protocol mismatch");
        T(Handshake.Check(d, Host(), 1, 1) == "Session is full", "full / duplicate connection");
        var g1 = new DevMessage { Type = DevMsg.Hello, Protocol = Handshake.Protocol, Info = Host() }; g1.Info.GameBuild = "EA39";
        var r1 = Handshake.Check(g1, Host(), 0, 1);
        T(r1 != null && r1.Contains("game EA39 vs host EA40"), "game build mismatch: " + r1);
        var g2 = new DevMessage { Type = DevMsg.Hello, Protocol = Handshake.Protocol, Info = Host() }; g2.Info.RavenMBuild = "other";
        T(Handshake.Check(g2, Host(), 0, 1).Contains("RavenM build other"), "RavenM build mismatch");
        var g3 = new DevMessage { Type = DevMsg.Hello, Protocol = Handshake.Protocol, Info = Host() }; g3.Info.ReloadedVersion = "";
        T(Handshake.Check(g3, Host(), 0, 1).Contains("Reloaded (none) vs host 0.68.7"), "Reloaded missing");
        var g4 = new DevMessage { Type = DevMsg.Hello, Protocol = Handshake.Protocol, Info = Host() }; g4.Info.Name = "someone else";
        T(Handshake.Check(g4, Host(), 0, 1) == null, "name is not part of compatibility");

        // connection end reasons (Gate A test 4/8 fix)
        T(Handshake.DescribeEnd(Handshake.EndHostClosed, "Host closed the session: Disconnected", false) == "Host closed the session: Disconnected", "host close keeps reason");
        T(Handshake.DescribeEnd(Handshake.EndHostClosed, "", false) == "Host closed the session", "host close without text");
        T(Handshake.DescribeEnd(Handshake.EndHostClosed, "Host closed the session: Game closed", false).EndsWith("Game closed"), "host quit");
        T(Handshake.DescribeEnd(Handshake.EndRejected, "Rejected: Session is full", false) == "Rejected: Session is full", "reject via close reason");
        T(Handshake.DescribeEnd(Handshake.EndTimeout, "timeout", false) == "Host timed you out", "host timeout");
        T(Handshake.DescribeEnd(5003, "", true) == "Host unreachable (5003)", "unreachable while connecting");
        T(Handshake.DescribeEnd(4000, "Connection dropped", false) == "Connection lost: Connection dropped", "transport loss");
        T(Handshake.DescribeEnd(4000, null, false) == "Connection lost: reason 4000", "loss without text");

        // Gate B lobby messages
        // Internet co-op through Steam
        T(SteamRoute.Address(76561197960265728UL + 123456789UL) == "steam:123456789", "steam address from an id");
        T(SteamRoute.Parse("steam:123456789") == 76561197960265728UL + 123456789UL, "friend code -> id");
        T(SteamRoute.Parse("steam:" + (76561197960265728UL + 5UL)) == 76561197960265728UL + 5UL, "full id accepted");
        T(SteamRoute.Parse("steam:") == 0 && SteamRoute.Parse("steam:0") == 0 && SteamRoute.Parse("steam:abc") == 0 && SteamRoute.Parse("steam:99999999999") == 0, "bad codes refused");
        T(SteamRoute.Parse("192.168.1.20:27515") == 0 && !SteamRoute.Is("192.168.1.20:27515") && !SteamRoute.Is(null), "an IP is no steam address");
        T(SteamRoute.ForLog("steam:123456789") == "steam:...6789" && SteamRoute.ForLog("steam:12") == "steam:...12" && SteamRoute.ForLog("10.0.0.2:1") == "10.0.0.2:1", "log hides the code");
        T(SteamRoute.Refuse(0, true) != null && SteamRoute.Refuse(5, false) != null && SteamRoute.Refuse(5, true) == null, "friends only");
        var ld = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.LobbyData, Key = "map", Value = "Island" }));
        T(ld != null && ld.Type == DevMsg.LobbyData && ld.Key == "map" && ld.Value == "Island", "lobby data round trip");
        var big = new string('w', Handshake.MaxValue);
        var bd = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.MemberData, Key = "0weapons", Value = big }));
        T(bd != null && bd.Value.Length == Handshake.MaxValue, "8 KB value (Steam's lobby limit) round trips");
        var over = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.LobbyData, Key = "k", Value = big + "xyz" }));
        T(over != null && over.Value.Length == Handshake.MaxValue, "over-long value truncated");
        var lo = Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.LobbyOpen, SessionId = 42 }));
        T(lo != null && lo.Type == DevMsg.LobbyOpen && lo.SessionId == 42, "lobby open round trip");
        T(Handshake.Decode(Handshake.Encode(new DevMessage { Type = DevMsg.LobbyClose, SessionId = 42 })).Type == DevMsg.LobbyClose, "lobby close round trip");
        var bad = Handshake.Encode(new DevMessage { Type = DevMsg.LobbyData, Key = "k", Value = "v" });
        bad[bad.Length - 3] = 0xFF;   // value length says 255+ bytes but only 1 follows
        T(Handshake.Decode(bad) == null, "lying value length is malformed");
        var t11 = Handshake.Encode(new DevMessage { Type = DevMsg.Bye }); t11[6] = 11;
        T(Handshake.Decode(t11) == null, "unknown type 11");

        // Gate B lobby store (one account: both copies share a real SteamID)
        const ulong me = 76561198162024667UL;
        var h = new DevLobbyStore(); h.Reset(true, me);
        var g = new DevLobbyStore(); g.Reset(false, me);
        T(h.OtherId != me && g.OtherId != me && h.OtherId == DevLobbyStore.OtherOf(me), "other copy gets a distinct id");
        T(h.Owner == me && g.Owner == g.OtherId, "owner: host is itself, guest sees the other id");
        T(h.MemberCount == 1 && h.MemberAt(0) == me && h.MemberAt(1) == 0, "host alone");
        h.OtherJoined("guest"); g.OtherJoined("host");
        T(h.MemberCount == 2 && h.MemberAt(0) == me && h.MemberAt(1) == h.OtherId, "host lists itself first");
        T(g.MemberAt(0) == g.OtherId && g.MemberAt(1) == me, "guest lists the host first");
        T(h.SetLocal("map", "Island") && !h.SetLocal("map", "Island") && h.SetLocal("map", "Dunes"), "host sends only changes");
        T(!g.SetLocal("map", "x") && g.Get("map") == "", "guest cannot write lobby data");
        g.ReceiveLobby("map", "Dunes"); g.ReceiveLobby("owner", me.ToString());
        T(g.Get("map") == "Dunes" && g.Get("owner") == g.OtherId.ToString(), "guest owner rewritten to the other id");
        T(g.Get("missing") == "" && g.Get(null) == "", "missing key is empty like Steam");

        // COOP-00: two Steam accounts. The connection's real SteamID replaces the derived one; same id or 0 keeps it.
        const ulong guestReal = 76561198000001234UL;
        var coopHost = new DevLobbyStore(); coopHost.Reset(true, me); coopHost.OtherJoined("guest", guestReal);
        T(coopHost.OtherId == guestReal && coopHost.OtherIsRealAccount && coopHost.MemberAt(1) == guestReal, "host uses the guest's real account id");
        var coopGuest = new DevLobbyStore(); coopGuest.Reset(false, guestReal); coopGuest.OtherJoined("host", me); coopGuest.ReceiveLobby("owner", me.ToString());
        T(coopGuest.Owner == me && coopGuest.Get("owner") == me.ToString() && coopGuest.MemberAt(0) == me, "guest sees the host's real id as owner");
        var coopSame = new DevLobbyStore(); coopSame.Reset(true, me); coopSame.OtherJoined("guest", me);
        T(coopSame.OtherId == DevLobbyStore.OtherOf(me) && !coopSame.OtherIsRealAccount, "same account keeps the derived id");
        var coopNoId = new DevLobbyStore(); coopNoId.Reset(true, me); coopNoId.OtherJoined("guest", 0);
        T(coopNoId.OtherId == DevLobbyStore.OtherOf(me), "no Steam identity keeps the derived id");
        T(g.SetSelf("loaded", "yes") && !g.SetSelf("loaded", "yes"), "member data sent only on change");
        h.ReceiveMember("loaded", "yes");
        T(h.GetMember(h.OtherId, "loaded") == "yes" && h.GetMember(me, "loaded") == "", "host reads guest member data by the other id");
        T(g.GetMember(me, "loaded") == "yes", "guest reads its own data by its real id");
        h.OtherLeft();
        T(h.MemberCount == 1 && h.GetMember(h.OtherId, "loaded") == "", "leaving clears the other member");
        T(h.GetMember(12345, "loaded") == "", "unknown member is empty");

        Console.WriteLine("Handshake: " + (checks - fails) + "/" + checks + " passed");
        return fails == 0 ? 0 : 1;
    }
}
