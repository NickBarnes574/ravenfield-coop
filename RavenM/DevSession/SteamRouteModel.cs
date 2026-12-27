// Internet co-op through Steam (27 Dec): pure rules. A host address is either an IP ("192.168.1.20:27515") or a Steam
// account ("steam:<friend code>"), which Steam's own network carries: no open ports, no VPN. Tests: tests/HandshakeTests.cs.
namespace RavenM.DevSession
{
    public static class SteamRoute
    {
        public const string Prefix = "steam:";
        // Steam asks for small numbers, one per listen socket. 0 is RavenM's own match listener.
        public const int SessionPort = 71, MatchPort = 72;
        const ulong Individual = 0x0110000100000000UL;      // public universe, individual account, desktop instance

        // The friend code is the account number: the short part of a SteamID, the one Steam shows under Add a Friend.
        public static uint Code(ulong steamId) { return (uint)(steamId & 0xFFFFFFFFUL); }
        public static string Address(ulong steamId) { return Prefix + Code(steamId); }
        public static bool Is(string address) { return address != null && address.StartsWith(Prefix); }

        // "steam:<friend code>" or "steam:<full SteamID>" -> SteamID; 0 = not a Steam address.
        public static ulong Parse(string address)
        {
            ulong n;
            if (!Is(address) || !ulong.TryParse(address.Substring(Prefix.Length).Trim(), out n) || n == 0) return 0;
            if (n <= uint.MaxValue) return Individual | n;
            return (n & 0xFFFFFFFF00000000UL) == Individual && (uint)n != 0 ? n : 0;
        }

        // Logs carry the last 4 digits only, as DevSession.ShortId.
        public static string ForLog(string address)
        {
            if (!Is(address)) return address;
            return Prefix + "..." + address.Substring(System.Math.Max(Prefix.Length, address.Length - 4));
        }

        // The host's answer to someone knocking through Steam, null = let him in. Friends only: a friend code is public.
        public static string Refuse(ulong who, bool friend)
        {
            return who == 0 ? "No Steam account" : friend ? null : "You need to be Steam friends with the host";
        }
    }
}
