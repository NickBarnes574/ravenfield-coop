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
            if (Model.Step(f))
            {
                Plugin.logger.LogInfo("[Coop] " + before + " -> " + Model.Describe());
                // COOP-02a: readiness is for one launch. A match starting (or the session ending) clears it, so after
                // the match the guest readies again for the next one.
                if (Model.Phase == CoopPhase.Loading || Model.Phase == CoopPhase.Off) { SetReady(false); SkipLoadWait = false; CoopInsert.Reset(); CoopSquads.Reset(); CoopRadio.Reset(); }
            }
            CoopInsert.Tick();
            CoopSquads.Tick();
        }

        // ---------- COOP-04a loading barrier ----------
        // RavenM's first deploy waits until every member's "ready" (set when its level has started) is "yes".
        public static bool SkipLoadWait;
        // The other player's level state: None (no other player), Loading, Ready.
        public static string PeerLoad
        {
            get
            {
                if (!DevLobby.Active || !DevLobby.Store.OtherPresent) return "None";
                return DevLobby.Store.GetMember(DevLobby.Store.OtherId, "ready") == "yes" ? "Ready" : "Loading";
            }
        }
        static readonly System.Reflection.FieldInfo fAccepted = typeof(LoadoutUi).GetField("hasAcceptedLoadoutOnce", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        // True while this player's first deploy would be held because the other player is still loading.
        public static bool LoadBarrier
        {
            get
            {
                if (SkipLoadWait || PeerLoad != "Loading") return false;
                if (Model.Phase != CoopPhase.Deploying && Model.Phase != CoopPhase.Playing) return false;
                try { if (LoadoutUi.instance == null || (bool)fAccepted.GetValue(LoadoutUi.instance)) return false; } catch { return false; }
                return true;
            }
        }
        public static bool StartWithoutPeer()
        {
            if (!DevLobby.Active || !DevLobby.Store.IsHost) return false;
            SkipLoadWait = true;
            Plugin.logger.LogInfo("[Coop] host starts without the guest (still loading)");
            return true;
        }

        // ---------- COOP-02a readiness: guest member data "coop_ready" = "1", synced through the lobby shim ----------
        public const string ReadyKey = "coop_ready";
        public static bool LocalReady { get { return DevLobby.Active && DevLobby.Store.GetMember(DevLobby.Store.SelfId, ReadyKey) == "1"; } }
        public static bool PeerReady { get { return DevLobby.Active && DevLobby.Store.OtherPresent && DevLobby.Store.GetMember(DevLobby.Store.OtherId, ReadyKey) == "1"; } }
        public static bool SetReady(bool ready)
        {
            if (!DevLobby.Active) return false;
            if (LocalReady == ready) return true;
            try { Steamworks.SteamMatchmaking.SetLobbyMemberData(DevLobby.LobbyId, ReadyKey, ready ? "1" : "0"); }
            catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] ready not sent: " + e.Message); return false; }
            Plugin.logger.LogInfo("[Coop] " + (DevLobby.Store.IsHost ? "host" : "guest") + (ready ? " ready" : " not ready"));
            return true;
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ReturnToMenu))]
    static class CoopReturnToMenuPatch
    {
        static void Prefix() { if (CoopSession.Model.Phase != CoopPhase.Off) CoopSession.ReturningToMenu = true; }
    }
}
