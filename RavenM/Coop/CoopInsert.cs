// COOP-04b (Nick 11 Dec, plan decision 3): coordinated Spec Ops insertion, adapter for InsertGateModel.
// Member data "coop_sops" = "1": this player pressed READY (their first deploy press). Lobby data "coop_insert" = "1":
// the host's one insert event. A held deploy is replayed through LoadoutUi.OnDeployClick when the event arrives.
// Only active when Reloaded asks for it (CoopApi.CoordinatedInsert), so RavenM alone keeps upstream behavior.
using RavenM.DevSession;

namespace RavenM.Coop
{
    public static class CoopInsert
    {
        public const string ReadyKey = "coop_sops", InsertKey = "coop_insert";
        public static bool Enabled;           // set by Reloaded
        public static bool Pending;           // this player's deploy is held
        static bool releasing;                // our own replayed OnDeployClick
        static readonly System.Reflection.FieldInfo fAccepted = typeof(LoadoutUi).GetField("hasAcceptedLoadoutOnce", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        static bool Accepted()
        {
            try { return LoadoutUi.instance != null && (bool)fAccepted.GetValue(LoadoutUi.instance); } catch { return false; }
        }

        // Co-op Spec Ops, before this player's first deploy.
        public static bool Gate
        {
            get
            {
                if (!Enabled || !DevLobby.Active) return false;
                var p = CoopSession.Model.Phase;
                if (p != CoopPhase.Deploying && p != CoopPhase.Playing) return false;
                if (!(GameModeBase.activeGameMode is SpecOpsMode)) return false;
                return !Accepted();
            }
        }
        public static bool LocalReady { get { return DevLobby.Active && DevLobby.Store.GetMember(DevLobby.Store.SelfId, ReadyKey) == "1"; } }
        public static bool PeerReady { get { return DevLobby.Active && DevLobby.Store.OtherPresent && DevLobby.Store.GetMember(DevLobby.Store.OtherId, ReadyKey) == "1"; } }
        public static bool PeerPresent { get { return DevLobby.Active && DevLobby.Store.OtherPresent; } }
        public static bool Inserted { get { return DevLobby.Active && DevLobby.Store.Get(InsertKey) == "1"; } }

        static InsertFacts Facts()
        {
            return new InsertFacts
            {
                Gate = Gate, IsHost = DevLobby.Active && DevLobby.Store.IsHost, LocalReady = LocalReady,
                PeerPresent = PeerPresent, PeerReady = PeerReady, Inserted = Inserted, Pending = Pending,
            };
        }

        // From FirstDeployPatch, after the loading barrier: true = let the deploy run.
        public static bool OnDeployPress()
        {
            if (releasing) return true;
            var f = Facts();
            if (InsertGateModel.DeployNow(f)) return true;
            // Before the insert event a press toggles READY: the deploy is held until the host inserts.
            SetLocalReady(!f.LocalReady);
            Pending = !f.LocalReady;
            return false;
        }

        public static void SetLocalReady(bool ready)
        {
            if (!DevLobby.Active || LocalReady == ready) return;
            try { Steamworks.SteamMatchmaking.SetLobbyMemberData(DevLobby.LobbyId, ReadyKey, ready ? "1" : "0"); }
            catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] insert ready not sent: " + e.Message); return; }
            Plugin.logger.LogInfo("[Coop] " + (DevLobby.Store.IsHost ? "host" : "guest") + (ready ? " READY to insert" : " not ready to insert"));
        }

        // Host: the one insert event. Also what Reloaded's "Insert now" calls when the guest isn't ready.
        public static bool InsertNow()
        {
            if (!DevLobby.Active || !DevLobby.Store.IsHost || Inserted) return false;
            try { Steamworks.SteamMatchmaking.SetLobbyData(DevLobby.LobbyId, InsertKey, "1"); }
            catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] insert not sent: " + e.Message); return false; }
            Plugin.logger.LogInfo("[Coop] host inserts (guest " + (PeerPresent ? (PeerReady ? "ready" : "not ready, follows when ready") : "absent") + ")");
            return true;
        }

        // Every frame from CoopSession.Tick.
        public static void Tick()
        {
            switch (InsertGateModel.Step(Facts()))
            {
                case InsertAction.HostInsert: InsertNow(); break;
                case InsertAction.Release: Release(); break;
            }
        }

        static void Release()
        {
            Pending = false;
            if (LoadoutUi.instance == null || Accepted()) return;
            Plugin.logger.LogInfo("[Coop] inserting");
            releasing = true;
            try { LoadoutUi.instance.OnDeployClick(); }
            catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] insert deploy failed: " + e.Message); }
            finally { releasing = false; }
        }

        // A new level or the end of the session: nothing carries over to the next match.
        public static void Reset()
        {
            Pending = false;
            SetLocalReady(false);
            if (DevLobby.Active && DevLobby.Store.IsHost && Inserted)
                try { Steamworks.SteamMatchmaking.SetLobbyData(DevLobby.LobbyId, InsertKey, "0"); } catch { }
        }
    }
}
