// COOP-01a: adapter that feeds the pure CoopSessionModel from the dev transport (DevSession), the lobby shim
// (DevLobby) and the game, once per frame. Read-only towards the game: it never starts or ends anything.
using HarmonyLib;
using RavenM.DevSession;

namespace RavenM.Coop
{
    public static class CoopSession
    {
        public static readonly CoopSessionModel Model = new CoopSessionModel();
        internal static bool Leaving, ReturningToMenu;
        static bool deployedThisLevel; static ActorManager seenLevel;

        public static CoopFacts Read()
        {
            var ds = DevSession.DevSession.instance;
            var f = new CoopFacts();
            if (ds == null) return f;
            switch (ds.Current)
            {
                case DevSession.DevSession.State.Hosting: f.Transport = CoopTransport.Hosting; break;
                case DevSession.DevSession.State.Connecting:
                case DevSession.DevSession.State.Handshaking: f.Transport = CoopTransport.Connecting; break;
                case DevSession.DevSession.State.Connected: f.Transport = CoopTransport.Connected; break;
                case DevSession.DevSession.State.Failed: f.Transport = CoopTransport.Failed; break;
                default: f.Transport = CoopTransport.Off; break;
            }
            f.IsHost = ds.IsHost;
            f.Peers = ds.IsHost ? (ds.GuestName != null ? 1 : 0) : (f.Transport == CoopTransport.Connected ? 1 : 0);
            f.LobbyActive = DevLobby.Active;
            f.Error = ds.LastError;
            f.Leaving = Leaving;
            f.ReturningToMenu = ReturningToMenu;
            f.GameOver = GameManager.gameOver;

            bool loading = false, level = false;
            try { loading = GameManager.IsInLoadingScreen(); bool noGameplay; level = !loading && GameManager.IsIngame(out noGameplay) && !noGameplay; } catch { }
            f.Scene = loading ? CoopScene.Loading : level ? CoopScene.Level : CoopScene.Menu;

            // "Deployed" latches per level: the first time the local player is alive in this level.
            var am = level ? ActorManager.instance : null;
            if (!ReferenceEquals(am, seenLevel)) { seenLevel = am; deployedThisLevel = false; }
            if (am != null && !deployedThisLevel)
            {
                var p = am.player;
                if (p != null && !p.dead) deployedThisLevel = true;
            }
            f.Deployed = deployedThisLevel;
            return f;
        }

        // Every frame from DevSession.Update.
        public static void Tick()
        {
            var f = Read();
            if (f.Transport == CoopTransport.Off || f.Transport == CoopTransport.Failed) Leaving = false;
            if (f.Scene == CoopScene.Menu && ReturningToMenu && GameManager.IsInMainMenu()) { ReturningToMenu = false; f.ReturningToMenu = false; }
            var before = Model.Phase;
            if (Model.Step(f)) Plugin.logger.LogInfo("[Coop] " + before + " -> " + Model.Describe());
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ReturnToMenu))]
    static class CoopReturnToMenuPatch
    {
        static void Prefix() { if (CoopSession.Model.Phase != CoopPhase.Off) CoopSession.ReturningToMenu = true; }
    }
}
