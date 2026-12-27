// COOP-01a: the small co-op API Reloaded finds at runtime (Nick 10 Dec, decision 1: Reloaded owns all co-op UI,
// RavenM owns networking). Reloaded looks up "RavenM.Coop.CoopApi, RavenM" by reflection and only calls members
// listed here, so keep names and signatures stable; add, don't change. Bump ApiVersion on any change Reloaded
// must know about. Only plain types (int, bool, string) cross the boundary.
namespace RavenM.Coop
{
    public static class CoopApi
    {
        public const int ApiVersion = 14;   // v14: SteamCode, FriendsHosting, Join("steam:<code>") (internet co-op through Steam). v13: SetOwnValue, PeerValue, SetSharedValue, SharedValue, VehicleId, VehicleById (Reloaded mailbox, SO-03 vehicle drops). v12: RadioRelays. v11 (COOP-04c): GuestSquad, SetCallsign, PeerCallsign. v10 (COOP-04b): CoordinatedInsert, InsertGate, InsertReady, PeerInsertReady, Inserted, InsertPending, SetInsertReady, InsertNow. v9: HumanActors, IsHuman (HideRavenMUi also stops RavenM name tags). v8 (COOP-04a): PeerLoad, LoadBarrier, StartWithoutPeer. v7 (COOP-03): SetMatchInfo, MatchInfo, HostEditing. v6 (COOP-02b): Content*. v5: AvatarSize/AvatarRgba. v4: HideRavenMUi. v3 (COOP-02a): LocalReady, PeerReady, SetReady, LocalName
        // v2   // v2 (COOP-01b): Available no longer needs the dev panel; Host binds LAN and opens the match lobby; LanAddresses

        // COOP-01b: co-op can be started from Reloaded's screens. [DevSession] Enabled now only shows the diagnostics
        // panel (F10); ordinary startup stays network-inactive until the player presses Host or Join.
        public static bool Available
        {
            get { return DevSession.DevSession.instance != null; }
        }

        // This computer's LAN IPv4 addresses, comma separated: what the host reads out to the guest.
        public static string LanAddresses { get { return DevSession.DevSession.LanAddresses(); } }

        // CoopPhase name: Off, Hosting, Connecting, Lobby, Checking, Loading, Deploying, Playing, Results, Returning, Closing.
        public static string Phase { get { return CoopSession.Model.Phase.ToString(); } }
        public static string Role { get { return CoopSession.Model.Role.ToString(); } }   // None, Host, Guest
        public static int Peers { get { return CoopSession.Model.Peers; } }
        // COOP-02b fix (11 Dec): a content refusal ends the session by leaving the lobby (a clean Off), which dropped
        // the reason; fall back to the content check's reason so Reloaded can show the mod list.
        public static string LastError
        {
            get
            {
                var e = CoopSession.Model.LastError ?? "";
                if (e.Length == 0 && CoopSession.Model.Phase == CoopPhase.Off && !string.IsNullOrEmpty(Content.ContentGate.Reason)) e = Content.ContentGate.Reason;
                return e;
            }
        }
        // Internet co-op through Steam (v14). The host's friend code ("" = this session is not reachable through Steam),
        // and the Steam friends who host now, "address|name" each; Join takes that address.
        public static string SteamCode
        {
            get
            {
                var ds = DevSession.DevSession.instance;
                if (ds == null || !ds.IsHost || !ds.SteamOpen) return "";
                try { return DevSession.SteamRoute.Code(Steamworks.SteamUser.GetSteamID().m_SteamID).ToString(); } catch { return ""; }
            }
        }
        public static string[] FriendsHosting { get { return DevSession.SteamFriendsList.Hosting(); } }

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
            if (ds == null || CoopSession.Model.Phase != CoopPhase.Off) return false;
            // Decision 2 (Nick 10 Dec): direct-IP LAN, so a production host always listens on the LAN, and the match
            // lobby opens at once (a guest that joins later gets the lobby state on welcome).
            ds.Host(true);
            if (ds.Current == DevSession.DevSession.State.Hosting)
            {
                try { DevSession.DevLobby.OpenAsHost(); }
                catch (System.Exception e) { Plugin.logger.LogError("[Coop] opening the match lobby failed: " + e); ds.Disconnect("Lobby failed"); ds.LastError = "Could not open the match lobby"; return false; }
            }
            return true;
        }
        public static bool Join(string address)
        {
            var ds = DevSession.DevSession.instance;
            if (ds == null || CoopSession.Model.Phase != CoopPhase.Off || string.IsNullOrEmpty(address)) return false;
            ds.Connect(address.Trim()); return true;
        }
        // Nick 11 Dec: Reloaded draws the co-op UI, so RavenM's own lobby panel, Multiplayer button, chat window, ping
        // label and startup hint stay hidden (ping markers, name tags and the F10 diagnostics panel remain).
        public static bool HideRavenMUi { get; set; }

        // v6 (COOP-02b): the guest's content check against the host's Workshop mods (Gate F). When it refuses, the
        // session ends with the reason in LastError and these describe each problem: "Missing|Title",
        // "Outdated|Title" (guest can download) or "Newer|Title" (the host must update). Nothing downloads unless
        // the player asks (ContentDownload).
        public static string[] ContentIssues
        {
            get
            {
                var l = Content.ContentGate.Issues; var r = new string[l.Count];
                for (int i = 0; i < l.Count; i++) r[i] = l[i].Kind + "|" + l[i].Title;
                return r;
            }
        }
        public static int ContentFixable { get { return Content.ContentGate.Fixable; } }
        public static bool ContentDownloading { get { return Content.ContentGate.Downloading; } }
        public static bool ContentFinished { get { return Content.ContentGate.Finished; } }
        public static bool ContentNeedsRestart { get { return Content.ContentGate.NeedsRestart; } }
        public static string ContentStatus { get { return Content.ContentGate.Status ?? ""; } }
        public static bool ContentDownload()
        {
            if (Content.ContentGate.Fixable == 0 || Content.ContentGate.Downloading) return false;
            Content.ContentGate.Download(); return true;
        }

        // v5 (Nick 11 Dec): Steam avatars for the lobby roster. RGBA bytes, top row first, AvatarSize x AvatarSize;
        // null while Steam is still fetching it (ask again later). peer = the other player, else this account.
        public static int AvatarSize(bool peer) { uint w, h; int img = AvatarHandle(peer); return img > 0 && Steamworks.SteamUtils.GetImageSize(img, out w, out h) ? (int)w : 0; }
        public static byte[] AvatarRgba(bool peer)
        {
            try
            {
                int img = AvatarHandle(peer); uint w, h;
                if (img <= 0 || !Steamworks.SteamUtils.GetImageSize(img, out w, out h) || w == 0 || w != h) return null;
                var raw = new byte[w * h * 4];
                if (!Steamworks.SteamUtils.GetImageRGBA(img, raw, raw.Length)) return null;
                return raw;
            }
            catch { return null; }
        }
        static int AvatarHandle(bool peer)
        {
            try
            {
                ulong id = 0;
                var ds = DevSession.DevSession.instance;
                if (!peer) id = Steamworks.SteamUser.GetSteamID().m_SteamID;
                else if (ds != null && CoopSession.Model.Phase != CoopPhase.Off) id = ds.IsHost ? ds.GuestSteamId : ds.HostSteamId;
                if (id == 0) return 0;
                var sid = new Steamworks.CSteamID(id);
                int h = Steamworks.SteamFriends.GetMediumFriendAvatar(sid);   // 64 px; -1 = loading, 0 = none yet
                if (h == 0) Steamworks.SteamFriends.RequestUserInformation(sid, false);   // not a friend: ask Steam for it
                return h;
            }
            catch { return 0; }
        }

        // COOP-02a readiness (guest says ready; host launches only with a ready guest). Cleared when a match loads.
        public static bool LocalReady { get { return CoopSession.LocalReady; } }
        public static bool PeerReady { get { return CoopSession.PeerReady; } }
        public static bool SetReady(bool ready) { return CoopSession.SetReady(ready); }
        public static string LocalName { get { try { return Steamworks.SteamFriends.GetPersonaName() ?? ""; } catch { return ""; } } }

        // COOP-03: the host's next match as Reloaded describes it (opaque text, Reloaded owns the format) and whether the
        // host is on its settings tabs. Lobby data, so a guest joining later gets it too. Host only; unchanged = not resent.
        public const string MatchKey = "coop_match", EditingKey = "coop_editing";
        public static bool SetMatchInfo(string info, bool editing)
        {
            if (!DevSession.DevLobby.Active || !DevSession.DevLobby.Store.IsHost) return false;
            Steamworks.SteamMatchmaking.SetLobbyData(DevSession.DevLobby.LobbyId, MatchKey, info ?? "");
            Steamworks.SteamMatchmaking.SetLobbyData(DevSession.DevLobby.LobbyId, EditingKey, editing ? "1" : "0");
            return true;
        }
        public static string MatchInfo { get { return DevSession.DevLobby.Active ? DevSession.DevLobby.Store.Get(MatchKey) : ""; } }
        public static bool HostEditing { get { return DevSession.DevLobby.Active && DevSession.DevLobby.Store.Get(EditingKey) == "1"; } }

        // COOP-04a: the loading barrier before the first deploy. PeerLoad: None, Loading, Ready.
        public static string PeerLoad { get { return CoopSession.PeerLoad; } }
        public static bool LoadBarrier { get { return CoopSession.LoadBarrier; } }
        public static bool StartWithoutPeer() { return CoopSession.StartWithoutPeer(); }

        // v10 (COOP-04b): coordinated Spec Ops insertion. Reloaded sets CoordinatedInsert; then in co-op Spec Ops the
        // first deploy press is READY (pressing again takes it back) and nobody inserts until the host's one insert
        // event: automatic once everyone present is ready, or InsertNow (the guest then follows when they ready).
        // v12 (Nick 11 Dec): squad radioman relays in co-op Spec Ops. Reloaded sets this (it owns the relay words);
        // without it the host never sends the "#relay|" marker lines.
        public static bool RadioRelays { get { return CoopRadio.RelaysEnabled; } set { CoopRadio.RelaysEnabled = value; } }

        public static bool CoordinatedInsert { get { return CoopInsert.Enabled; } set { CoopInsert.Enabled = value; } }
        public static bool InsertGate { get { return CoopInsert.Gate; } }
        public static bool InsertReady { get { return CoopInsert.LocalReady; } }
        public static bool PeerInsertReady { get { return CoopInsert.PeerReady; } }
        public static bool Inserted { get { return CoopInsert.Inserted; } }
        public static bool InsertPending { get { return CoopInsert.Pending; } }
        public static void SetInsertReady(bool ready) { if (CoopInsert.Gate && !CoopInsert.Inserted) { CoopInsert.SetLocalReady(ready); CoopInsert.Pending = ready; } }
        public static bool InsertNow() { return CoopInsert.InsertNow(); }

        // v11 (COOP-04c): squads per human in co-op Spec Ops. GuestSquad = the AI the guest leads (the host runs them;
        // on the guest these are also its local squad). Callsigns are each player's own (member data), so the host can
        // name the guest's squad "<guest callsign>-2.." and both screens agree.
        public static Actor[] GuestSquad { get { return CoopSquads.GuestSquadMembers; } }
        public static void SetCallsign(string callsign) { CoopSquads.SetCallsign(callsign); }
        public static string PeerCallsign { get { return CoopSquads.PeerCallsign; } }

        // v13 (SO-03 vehicle drops, Nick 16 Dec): a small key/value mailbox Reloaded owns, carried by the session's
        // existing lobby data (no new packet type). Keys must start with "rl_". Own = this player's member data (the
        // other player reads it with PeerValue); Shared = lobby data, host writes, everyone reads. Unchanged values are
        // not resent (DevLobbyStore dedups).
        static bool Mailbox(string key) { return DevSession.DevLobby.Active && key != null && key.StartsWith("rl_"); }
        public static bool SetOwnValue(string key, string value)
        {
            if (!Mailbox(key)) return false;
            Steamworks.SteamMatchmaking.SetLobbyMemberData(DevSession.DevLobby.LobbyId, key, value ?? "");
            return true;
        }
        public static string PeerValue(string key)
        {
            if (!Mailbox(key) || !DevSession.DevLobby.Store.OtherPresent) return "";
            return DevSession.DevLobby.Store.GetMember(DevSession.DevLobby.Store.OtherId, key) ?? "";
        }
        public static bool SetSharedValue(string key, string value)
        {
            if (!Mailbox(key) || !DevSession.DevLobby.Store.IsHost) return false;
            Steamworks.SteamMatchmaking.SetLobbyData(DevSession.DevLobby.LobbyId, key, value ?? "");
            return true;
        }
        public static string SharedValue(string key) { return Mailbox(key) ? DevSession.DevLobby.Store.Get(key) ?? "" : ""; }
        // RavenM's network id of a vehicle (the same on both machines), -1 = not networked.
        public static int VehicleId(Vehicle v)
        {
            if (v == null) return -1;
            var g = v.GetComponent<GuidComponent>();
            return g != null ? g.guid : -1;
        }
        public static Vehicle VehicleById(int id)
        {
            var net = IngameNetManager.instance;
            Vehicle v;
            return net != null && net.ClientVehicles != null && net.ClientVehicles.TryGetValue(id, out v) ? v : null;
        }

        // v9: the other human players in this match (remote actors RavenM drives for them; never AI, never the local
        // player). Game Actor objects: position, facing, health (synced in actor packets), dead, seat.
        public static Actor[] HumanActors
        {
            get
            {
                var list = new System.Collections.Generic.List<Actor>();
                var net = IngameNetManager.instance;
                if (net == null || net.ClientActors == null) return list.ToArray();
                foreach (var a in net.ClientActors.Values) if (IsHuman(a)) list.Add(a);
                return list.ToArray();
            }
        }
        public static bool IsHuman(Actor a)
        {
            if (a == null) return false;
            var c = a.controller as NetActorController;
            return c != null && (c.Flags & (int)ActorStateFlags.AiControlled) == 0;
        }

        public static bool Leave()
        {
            var ds = DevSession.DevSession.instance;
            if (ds == null || CoopSession.Model.Phase == CoopPhase.Off) return false;
            CoopSession.Leaving = true;
            bool inLevel = false; try { inLevel = GameManager.IsIngame(out _); } catch { }
            ds.Disconnect(ds.IsHost ? "Host closed the session" : "Left the session");
            // Decision 5 (Nick 11 Dec): a host closing mid-match ends the match for everyone, the host included.
            if (inLevel && ds.IsHost) GameManager.ReturnToMenu();
            return true;
        }
    }
}
