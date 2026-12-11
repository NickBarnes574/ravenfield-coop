// COOP-01a: the small co-op API Reloaded finds at runtime (Nick 10 Dec, decision 1: Reloaded owns all co-op UI,
// RavenM owns networking). Reloaded looks up "RavenM.Coop.CoopApi, RavenM" by reflection and only calls members
// listed here, so keep names and signatures stable; add, don't change. Bump ApiVersion on any change Reloaded
// must know about. Only plain types (int, bool, string) cross the boundary.
namespace RavenM.Coop
{
    public static class CoopApi
    {
        public const int ApiVersion = 1;

        // The dev transport exists and is switched on in RavenM.cfg ([DevSession] Enabled). Until COOP-01b the
        // co-op UI only shows when this is true.
        public static bool Available
        {
            get { var ds = DevSession.DevSession.instance; return ds != null && ds.IsEnabled; }
        }

        // CoopPhase name: Off, Hosting, Connecting, Lobby, Checking, Loading, Deploying, Playing, Results, Returning, Closing.
        public static string Phase { get { return CoopSession.Model.Phase.ToString(); } }
        public static string Role { get { return CoopSession.Model.Role.ToString(); } }   // None, Host, Guest
        public static int Peers { get { return CoopSession.Model.Peers; } }
        public static string LastError { get { return CoopSession.Model.LastError ?? ""; } }
        public static string Describe() { return CoopSession.Model.Describe(); }

        public static string PeerName
        {
            get
            {
                var ds = DevSession.DevSession.instance;
                if (ds == null || CoopSession.Model.Phase == CoopPhase.Off) return "";
                return (ds.IsHost ? ds.GuestName : ds.HostName) ?? "";
            }
        }
        public static int RoundTripMs { get { var ds = DevSession.DevSession.instance; return ds != null ? ds.RoundTripMs : -1; } }
        public static int Port { get { var ds = DevSession.DevSession.instance; return ds != null ? ds.Port : 0; } }
        public static string LastAddress { get { var ds = DevSession.DevSession.instance; return ds != null ? ds.HostAddress : ""; } }

        // Actions. Each returns false when it can't start now (wrong phase, transport off); the reason, if any,
        // then shows in LastError on the next frame.
        public static bool Host()
        {
            var ds = DevSession.DevSession.instance;
            if (ds == null || !ds.IsEnabled || CoopSession.Model.Phase != CoopPhase.Off) return false;
            ds.Host(); return true;
        }
        public static bool Join(string address)
        {
            var ds = DevSession.DevSession.instance;
            if (ds == null || !ds.IsEnabled || CoopSession.Model.Phase != CoopPhase.Off || string.IsNullOrEmpty(address)) return false;
            ds.Connect(address.Trim()); return true;
        }
        public static bool Leave()
        {
            var ds = DevSession.DevSession.instance;
            if (ds == null || CoopSession.Model.Phase == CoopPhase.Off) return false;
            CoopSession.Leaving = true;
            ds.Disconnect(ds.IsHost ? "Host closed the session" : "Left the session");
            return true;
        }
    }
}
