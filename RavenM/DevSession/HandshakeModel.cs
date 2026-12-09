// Gate A (Milestone 02, NET-01/02): the dev session handshake, pure (no Unity, no Steam) so it is unit-tested.
// Wire format, little endian: "RVCO" magic, u16 protocol, u8 type, then the type's fields. Strings are
// u8 length + UTF-8, at most MaxString bytes. A message is at most MaxMessage bytes. Anything else is malformed
// and is dropped; nothing here ever creates objects from remote type names, paths or commands.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RavenM.DevSession
{
    // 7-10 (Gate B): the dev match lobby. LobbyData = a lobby key (host -> guest), MemberData = the sender's own member
    // key, LobbyOpen / LobbyClose = the host opened or closed the match lobby. Only accepted after the welcome.
    public enum DevMsg : byte { Hello = 1, Welcome = 2, Reject = 3, Ping = 4, Pong = 5, Bye = 6, LobbyData = 7, MemberData = 8, LobbyOpen = 9, LobbyClose = 10 }

    // What a peer says about itself. Every field must match the host for the join to be accepted.
    public class PeerInfo
    {
        public string RavenMBuild = "";     // RavenM BuildGUID (includes the DLL's module version id)
        public string ReloadedVersion = ""; // "" = Reloaded not loaded
        public string GameBuild = "";       // e.g. "EA40"
        public string Name = "";            // display name only, never trusted for anything
    }

    public class DevMessage
    {
        public DevMsg Type;
        public ushort Protocol;
        public PeerInfo Info;               // Hello, Welcome
        public uint SessionId;              // Welcome, Ping/Pong (as the session it belongs to)
        public byte PeerId;                 // Welcome
        public string Reason = "";          // Reject, Bye
        public uint Stamp;                  // Ping/Pong: sender's ms clock
        public string Key = "";             // LobbyData, MemberData (at most MaxString bytes)
        public string Value = "";           // LobbyData, MemberData (at most MaxValue bytes, Steam's own lobby value limit)
    }

    public static class Handshake
    {
        public const ushort Protocol = 2;    // 2 = Gate B lobby messages
        public const int MaxString = 96, MaxValue = 8192, MaxMessage = 8448;
        static readonly byte[] Magic = { (byte)'R', (byte)'V', (byte)'C', (byte)'O' };

        // ---------- encode ----------
        public static byte[] Encode(DevMessage m)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Magic); w.Write(Protocol); w.Write((byte)m.Type);
            switch (m.Type)
            {
                case DevMsg.Hello: WriteInfo(w, m.Info); break;
                case DevMsg.Welcome: w.Write(m.SessionId); w.Write(m.PeerId); WriteInfo(w, m.Info); break;
                case DevMsg.Reject: case DevMsg.Bye: Str(w, m.Reason); break;
                case DevMsg.Ping: case DevMsg.Pong: w.Write(m.SessionId); w.Write(m.Stamp); break;
                case DevMsg.LobbyData: case DevMsg.MemberData: Str(w, m.Key); LongStr(w, m.Value); break;
                case DevMsg.LobbyOpen: case DevMsg.LobbyClose: w.Write(m.SessionId); break;
            }
            w.Flush();
            var b = ms.ToArray();
            if (b.Length > MaxMessage) throw new InvalidOperationException("dev message too large");
            return b;
        }

        static void WriteInfo(BinaryWriter w, PeerInfo i)
        {
            i = i ?? new PeerInfo();
            Str(w, i.RavenMBuild); Str(w, i.ReloadedVersion); Str(w, i.GameBuild); Str(w, i.Name);
        }

        static void Str(BinaryWriter w, string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            if (b.Length > MaxString) { Array.Resize(ref b, MaxString); }
            w.Write((byte)b.Length); w.Write(b);
        }

        static void LongStr(BinaryWriter w, string s)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            if (b.Length > MaxValue) { Array.Resize(ref b, MaxValue); }
            w.Write((ushort)b.Length); w.Write(b);
        }

        // ---------- decode: null for anything malformed (wrong magic, unknown type, short, oversized, trailing bytes) ----------
        public static DevMessage Decode(byte[] data)
        {
            if (data == null || data.Length < 7 || data.Length > MaxMessage) return null;
            for (int i = 0; i < 4; i++) if (data[i] != Magic[i]) return null;
            try
            {
                var r = new BinaryReader(new MemoryStream(data, 4, data.Length - 4, false));
                var m = new DevMessage { Protocol = r.ReadUInt16() };
                byte t = r.ReadByte();
                if (t < 1 || t > 10) return null;
                m.Type = (DevMsg)t;
                switch (m.Type)
                {
                    case DevMsg.Hello: m.Info = ReadInfo(r); break;
                    case DevMsg.Welcome: m.SessionId = r.ReadUInt32(); m.PeerId = r.ReadByte(); m.Info = ReadInfo(r); break;
                    case DevMsg.Reject: case DevMsg.Bye: m.Reason = ReadStr(r); break;
                    case DevMsg.Ping: case DevMsg.Pong: m.SessionId = r.ReadUInt32(); m.Stamp = r.ReadUInt32(); break;
                    case DevMsg.LobbyData: case DevMsg.MemberData: m.Key = ReadStr(r); m.Value = ReadLongStr(r); break;
                    case DevMsg.LobbyOpen: case DevMsg.LobbyClose: m.SessionId = r.ReadUInt32(); break;
                }
                if (r.BaseStream.Position != r.BaseStream.Length) return null;
                return m;
            }
            catch (EndOfStreamException) { return null; }
            catch (ArgumentException) { return null; }
        }

        static PeerInfo ReadInfo(BinaryReader r)
        {
            return new PeerInfo { RavenMBuild = ReadStr(r), ReloadedVersion = ReadStr(r), GameBuild = ReadStr(r), Name = ReadStr(r) };
        }

        static string ReadLongStr(BinaryReader r)
        {
            int n = r.ReadUInt16();
            if (n > MaxValue) throw new ArgumentException("value too long");
            var b = r.ReadBytes(n);
            if (b.Length != n) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(b);
        }

        static string ReadStr(BinaryReader r)
        {
            int n = r.ReadByte();
            if (n > MaxString) throw new ArgumentException("string too long");
            var b = r.ReadBytes(n);
            if (b.Length != n) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(b);
        }

        // ---------- host decision ----------
        // Returns null to accept, or the reason shown to both players.
        public static string Check(DevMessage hello, PeerInfo host, int guestsNow, int maxGuests)
        {
            if (hello == null) return "Malformed hello";
            if (hello.Type != DevMsg.Hello) return "Expected hello";
            if (hello.Protocol != Protocol) return "Protocol " + hello.Protocol + " (host uses " + Protocol + ")";
            if (guestsNow >= maxGuests) return "Session is full";
            var g = hello.Info ?? new PeerInfo();
            var diffs = new List<string>();
            if (g.GameBuild != host.GameBuild) diffs.Add("game " + Show(g.GameBuild) + " vs host " + Show(host.GameBuild));
            if (g.RavenMBuild != host.RavenMBuild) diffs.Add("RavenM build " + Show(g.RavenMBuild) + " vs host " + Show(host.RavenMBuild));
            if (g.ReloadedVersion != host.ReloadedVersion) diffs.Add("Reloaded " + Show(g.ReloadedVersion) + " vs host " + Show(host.ReloadedVersion));
            return diffs.Count == 0 ? null : "Incompatible: " + string.Join("; ", diffs.ToArray());
        }

        static string Show(string s) { return string.IsNullOrEmpty(s) ? "(none)" : s; }

        // ---------- connection end reasons ----------
        // Steam carries an app end reason (1000-1999) and a debug string in its own close packet, which arrives
        // even when a goodbye message queued just before the close is lost (Gate A test 4: closing the listen
        // socket dropped the host's Bye, so the guest only saw "Connection dropped").
        public const int EndHostClosed = 1001, EndGuestLeft = 1002, EndRejected = 1003, EndTimeout = 1004;

        // What the guest shows when its connection to the host ends. connecting = no transport link yet.
        public static string DescribeEnd(int reason, string debug, bool connecting)
        {
            string d = string.IsNullOrEmpty(debug) ? "" : debug;
            switch (reason)
            {
                case EndHostClosed: return d.StartsWith("Host closed") ? d : "Host closed the session";
                case EndRejected: return d.StartsWith("Rejected") ? d : "Rejected by host";
                case EndTimeout: return "Host timed you out";
            }
            if (connecting) return "Host unreachable (" + reason + ")";
            return "Connection lost: " + (d == "" ? "reason " + reason : d);
        }
    }
}
