// Gate B (Milestone 02, NET-03): RavenM's lobby flow over the IP dev session, with no Steam lobby.
// RavenM keeps all match setup in Steam lobby data (LobbySystem). While the dev lobby is open, the SteamMatchmaking
// calls RavenM makes for OUR fake lobby id are answered from DevLobbyStore and synced over the dev session; any other
// lobby id goes to Steam as usual. The match traffic itself is RavenM's own (IngameNetManager), except that the guest
// reaches the host by IP (port + 1) instead of Steam P2P. Off unless [DevSession] Enabled and the host opens it.
using System;
using System.Reflection;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace RavenM.DevSession
{
    public static class DevLobby
    {
        // A lobby-type SteamID that Steam never hands out to us (instance bits set to "dev"); only compared, never sent.
        public static readonly CSteamID LobbyId = new CSteamID(0x01860000000DE70FUL);
        public static readonly DevLobbyStore Store = new DevLobbyStore();
        public static bool Active;
        static bool leaving;
        static HSteamListenSocket gameSocket = HSteamListenSocket.Invalid;
        static HSteamListenSocket steamGameSocket = HSteamListenSocket.Invalid;     // the same match through Steam's network

        public static bool Is(CSteamID lobby) { return Active && lobby == LobbyId; }

        static void Log(string s) { Plugin.logger.LogInfo("[DevLobby] " + s); }

        // ---------- open / close ----------
        public static void OpenAsHost()
        {
            if (Active) return;
            Store.Reset(true, SteamUser.GetSteamID().m_SteamID);
            if (DevSession.instance != null && DevSession.instance.GuestName != null) Store.OtherJoined(DevSession.instance.GuestName, DevSession.instance.GuestSteamId);
            Enter(true);
            DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.LobbyOpen, SessionId = DevSession.instance.SessionId });
        }

        // Guest: the host's lobby data arrived first (reliable, in order), then this.
        public static void OpenAsGuest(string hostName)
        {
            if (Active) return;
            // Run 10: a guest still in a level (it reconnected the dev session mid-match) ran OnLobbyEnter there,
            // which opens a main menu page and threw. Go back to the menu first and join from there (Tick).
            if (GameManager.instance != null && !GameManager.IsInMainMenu())
            {
                if (deferredHost == null) { Log("Joining after returning to the menu"); if (GameManager.IsIngame(out _)) GameManager.ReturnToMenu(); }
                deferredHost = hostName; deferredSince = Time.unscaledTime;
                return;
            }
            deferredHost = null;
            Store.Reset(false, SteamUser.GetSteamID().m_SteamID);
            Store.OtherJoined(hostName, DevSession.instance != null ? DevSession.instance.HostSteamId : 0);
            foreach (var kv in pending) Store.ReceiveLobby(kv.Key, kv.Value);
            foreach (var kv in pendingMember) Store.ReceiveMember(kv.Key, kv.Value);
            pending.Clear(); pendingMember.Clear();
            Enter(false);
        }

        static string deferredHost; static float deferredSince;

        // Called every frame by DevSession.
        public static void Tick()
        {
            if (deferredHost == null || Active) { deferredHost = null; return; }
            if (DevSession.instance == null || DevSession.instance.Current != DevSession.State.Connected) { deferredHost = null; return; }
            if (GameManager.IsInMainMenu() && !GameManager.IsInLoadingScreen() && Time.unscaledTime - deferredSince > 1f) OpenAsGuest(deferredHost);
        }

        // The guest gets the host's data before LobbyOpen; it is applied once the guest's store is reset for the lobby.
        static readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> pending =
            new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
        static readonly System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> pendingMember =
            new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();

        static void Enter(bool host)
        {
            var ls = LobbySystem.instance;
            ls.InLobby = true;
            ls.IsLobbyOwner = host;
            if (host) ls.MidgameJoin = true;   // Gate B test 6: a guest that left may rejoin a running match
            Active = true;
            // RavenM's own lobby entry (OnLobbyEnter): host writes owner/build/mods/started; guest reads them, checks
            // mods and reloads content with the host's mod set, then marks itself loaded.
            var enter = new LobbyEnter_t { m_ulSteamIDLobby = LobbyId.m_SteamID, m_EChatRoomEnterResponse = (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess };
            typeof(LobbySystem).GetMethod("OnLobbyEnter", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(ls, new object[] { enter });
            if (DevSession.instance != null) DevSession.instance.Snapshot(host ? "lobby opened" : "lobby joined");
            Log((host ? "Opened" : "Joined") + " the dev match lobby; shim " + (SteamMatchmaking.GetNumLobbyMembers(LobbyId) == Store.MemberCount ? "OK" : "NOT ACTIVE (calls go to Steam)"));
        }

        // Host closes it, the guest hears LobbyClose, or the dev session ends.
        public static void Close(bool tellOthers)
        {
            if (!Active) return;
            deferredHost = null;
            bool guestInMatch = !Store.IsHost && IngameNetManager.instance != null && IngameNetManager.instance.IsClient && GameManager.IsIngame(out _);
            bool hostInMatch = Store.IsHost && IngameNetManager.instance != null && IngameNetManager.instance.IsClient && GameManager.IsIngame(out _);
            if (tellOthers && DevSession.instance != null) DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.LobbyClose, SessionId = DevSession.instance.SessionId });
            leaving = true;
            try { SteamMatchmaking.LeaveLobby(LobbyId); }   // runs RavenM's leave cleanup (OnLobbyLeavePatch); our prefix skips Steam
            finally { leaving = false; }
            Active = false;
            pending.Clear(); pendingMember.Clear();
            CloseGameSocket();
            Log("Closed the dev match lobby");
            // Run 10: a guest left in the level after the lobby closed kept retrying its dead match connection.
            if (guestInMatch) { Log("Lobby closed: leaving the match"); GameManager.ReturnToMenu(); }
            // Gate F test 7: a host that closes the lobby mid-match keeps playing solo. Its net manager kept sending to
            // the closed connections (3437x "Packet failed to send: NoConnection"). Stop networking for this match.
            if (hostInMatch) { Log("Lobby closed: this match continues solo"); var net = IngameNetManager.instance; foreach (var c in net.ServerConnections) SteamNetworkingSockets.CloseConnection(c, 0, "Lobby closed", false); net.ServerConnections.Clear(); SteamNetworkingSockets.CloseConnection(net.C2SConnection, 0, "Lobby closed", false); net.ResetState(); }
            if (DevSession.instance != null) DevSession.instance.Snapshot("lobby closed");
        }

        // ---------- dev session traffic ----------
        public static void OnGuestWelcomed(string name, ulong steamId)
        {
            Store.OtherJoined(name, steamId);
            if (!Active) return;
            foreach (var kv in Store.All) DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.LobbyData, Key = kv.Key, Value = kv.Value });
            foreach (var kv in Store.SelfAll) DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.MemberData, Key = kv.Key, Value = kv.Value });
            DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.LobbyOpen, SessionId = DevSession.instance.SessionId });
        }

        public static void OnGuestLeft()
        {
            Store.OtherLeft();
            // Gate F (content run, test 1): a guest that quit the game mid-match left its soldier on the host as an
            // unhittable ghost; its match connection was never closed cleanly. The dev session knows it left, so drop
            // every match connection whose actors the host does not own.
            var net = IngameNetManager.instance;
            if (net == null || !net.IsHost) return;
            foreach (var c in new System.Collections.Generic.List<HSteamNetConnection>(net.ServerConnections))
            {
                Guid g;
                if (!net.ConnectionGuidMap.TryGetValue(c, out g) || !net.GuidActorOwnership.ContainsKey(g)) continue;
                bool hostOwns = false;
                foreach (var id in net.GuidActorOwnership[g]) if (net.OwnedActors.Contains(id)) { hostOwns = true; break; }
                if (hostOwns) continue;
                Log("Guest left: removing its match connection and " + net.GuidActorOwnership[g].Count + " actor(s)");
                SteamNetworkingSockets.CloseConnection(c, 0, "Guest left", false);
                net.DropPeerConnection(c);
            }
        }

        public static void Receive(DevMessage m, bool fromHost, string hostName)
        {
            switch (m.Type)
            {
                case DevMsg.LobbyData:
                    if (!fromHost) return;
                    if (Active) Store.ReceiveLobby(m.Key, m.Value);
                    else pending.Add(new System.Collections.Generic.KeyValuePair<string, string>(m.Key, m.Value));
                    break;
                case DevMsg.MemberData:
                    if (Active) Store.ReceiveMember(m.Key, m.Value);
                    else if (fromHost) pendingMember.Add(new System.Collections.Generic.KeyValuePair<string, string>(m.Key, m.Value));
                    break;
                case DevMsg.LobbyOpen:
                    if (fromHost) OpenAsGuest(hostName);
                    break;
                case DevMsg.LobbyClose:
                    if (fromHost) Close(false);
                    break;
            }
        }

        // ---------- match connection by IP ----------
        public static void OpenGameSocket()
        {
            CloseGameSocket();
            var s = DevSession.instance;
            var addr = new SteamNetworkingIPAddr();
            addr.Clear();
            ushort port = (ushort)(s.Port + 1);
            // The match connection lives in RavenM's poll group like its own P2P ones.
            if (!s.BindLan) addr.SetIPv4(0x7F000001, port); else addr.m_port = port;
            gameSocket = SteamNetworkingSockets.CreateListenSocketIP(ref addr, 0, null);
            Log(gameSocket == HSteamListenSocket.Invalid ? "Could not listen for the match on port " + port : "Match listens on port " + port);
            if (!s.SteamOpen) return;
            steamGameSocket = SteamNetworkingSockets.CreateListenSocketP2P(SteamRoute.MatchPort, 0, null);
            Log(steamGameSocket == HSteamListenSocket.Invalid ? "Could not listen for the match through Steam" : "Match also listens through Steam");
        }

        public static void CloseGameSocket()
        {
            if (gameSocket != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(gameSocket);
            gameSocket = HSteamListenSocket.Invalid;
            if (steamGameSocket != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(steamGameSocket);
            steamGameSocket = HSteamListenSocket.Invalid;
        }

        // IngameNetManager.OnConnectionStatus: a connection on our match socket is the dev guest (the dev session
        // already checked its build), so the Steam lobby membership check does not apply.
        public static bool IsGameSocket(HSteamListenSocket sock) { return Active && sock != HSteamListenSocket.Invalid && sock == gameSocket; }

        // Through Steam everybody can knock, so the match lets in only the guest this session welcomed.
        public static bool IsGuestThroughSteam(HSteamListenSocket sock, CSteamID who)
        {
            return Active && sock != HSteamListenSocket.Invalid && sock == steamGameSocket && DevSession.instance != null
                && who.m_SteamID != 0 && who.m_SteamID == DevSession.instance.GuestSteamId;
        }

        // Gate B run 7: the host crashed natively inside steamclient a few seconds after RavenM re-created its
        // P2P listen socket and connected to itself over Steam's relay (Replay, and quit to menu in run 4), with
        // two game processes on one Steam account. In a dev lobby the host now uses no Steam P2P at all: its own
        // client connects to the match socket over loopback, and the match socket is RavenM's server socket.
        public static HSteamNetConnection ConnectSelf() { return ConnectGame("127.0.0.1"); }

        public static HSteamNetConnection ConnectGame() { return ConnectGame(DevSession.instance.HostAddress); }

        static HSteamNetConnection ConnectGame(string host)
        {
            if (SteamRoute.Is(host))
            {
                var id = DevSession.Identity(SteamRoute.Parse(host));
                var sc = SteamNetworkingSockets.ConnectP2P(ref id, SteamRoute.MatchPort, 1, new[] { DevSession.InitialTimeout(2 * 60 * 1000) });
                Log("Match connection through Steam" + (sc == HSteamNetConnection.Invalid ? " refused locally" : " started"));
                return sc;
            }
            var addr = new SteamNetworkingIPAddr();
            if (!addr.ParseString(host)) { Log("Bad host address " + host); return HSteamNetConnection.Invalid; }
            if (addr.m_port == 0) addr.m_port = (ushort)DevSession.instance.Port;
            addr.m_port = (ushort)(addr.m_port + 1);
            var timeout = DevSession.InitialTimeout(2 * 60 * 1000);
            var c = SteamNetworkingSockets.ConnectByIPAddress(ref addr, 1, new[] { timeout });
            Log("Match connection to port " + addr.m_port + (c == HSteamNetConnection.Invalid ? " refused locally" : " started"));
            return c;
        }

        // ---------- SteamMatchmaking shim (only for LobbyId while Active) ----------
        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetLobbyData))]
        static class GetData { static bool Prefix(CSteamID steamIDLobby, string pchKey, ref string __result) { if (!Is(steamIDLobby)) return true; __result = Store.Get(pchKey); return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetLobbyDataCount))]
        static class GetCount { static bool Prefix(CSteamID steamIDLobby, ref int __result) { if (!Is(steamIDLobby)) return true; __result = Store.Count; return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.SetLobbyData))]
        static class SetData
        {
            static bool Prefix(CSteamID steamIDLobby, string pchKey, string pchValue, ref bool __result)
            {
                if (!Is(steamIDLobby)) return true;
                __result = Store.IsHost;
                if (Store.SetLocal(pchKey, pchValue) && DevSession.instance != null)
                    DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.LobbyData, Key = pchKey, Value = pchValue ?? "" });
                return false;
            }
        }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetLobbyMemberData))]
        static class GetMember { static bool Prefix(CSteamID steamIDLobby, CSteamID steamIDUser, string pchKey, ref string __result) { if (!Is(steamIDLobby)) return true; __result = Store.GetMember(steamIDUser.m_SteamID, pchKey); return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.SetLobbyMemberData))]
        static class SetMember
        {
            static bool Prefix(CSteamID steamIDLobby, string pchKey, string pchValue)
            {
                if (!Is(steamIDLobby)) return true;
                if (Store.SetSelf(pchKey, pchValue) && DevSession.instance != null)
                    DevSession.instance.SendToOthers(new DevMessage { Type = DevMsg.MemberData, Key = pchKey, Value = pchValue ?? "" });
                return false;
            }
        }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetNumLobbyMembers))]
        static class NumMembers { static bool Prefix(CSteamID steamIDLobby, ref int __result) { if (!Is(steamIDLobby)) return true; __result = Store.MemberCount; return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetLobbyMemberByIndex))]
        static class MemberAt { static bool Prefix(CSteamID steamIDLobby, int iMember, ref CSteamID __result) { if (!Is(steamIDLobby)) return true; __result = new CSteamID(Store.MemberAt(iMember)); return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetLobbyMemberLimit))]
        static class Limit { static bool Prefix(CSteamID steamIDLobby, ref int __result) { if (!Is(steamIDLobby)) return true; __result = 2; return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.GetLobbyOwner))]
        static class Owner { static bool Prefix(CSteamID steamIDLobby, ref CSteamID __result) { if (!Is(steamIDLobby)) return true; __result = new CSteamID(Store.Owner); return false; } }

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.SendLobbyChatMsg))]
        static class Chat { static bool Prefix(CSteamID steamIDLobby, ref bool __result) { if (!Is(steamIDLobby)) return true; __result = true; return false; } }   // menu chat is not carried in Gate B

        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.RequestLobbyData))]
        static class Request { static bool Prefix(CSteamID steamIDLobby, ref bool __result) { if (!Is(steamIDLobby)) return true; __result = true; return false; } }

        // RavenM's Leave button calls LeaveLobby: close the dev lobby for both copies. Our own Close() calls it too
        // (leaving = true) so RavenM's OnLobbyLeavePatch postfix resets its lobby state.
        [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.LeaveLobby))]
        static class Leave
        {
            static bool Prefix(CSteamID steamIDLobby)
            {
                if (!Is(steamIDLobby)) return true;
                if (!leaving) { if (Store.IsHost) Close(true); else { Close(false); DevSession.instance.Disconnect("Left the match lobby"); } }
                return false;
            }
        }

        [HarmonyPatch(typeof(SteamFriends), nameof(SteamFriends.GetFriendPersonaName))]
        static class Name
        {
            static bool Prefix(CSteamID steamIDFriend, ref string __result)
            {
                if (!Active || steamIDFriend.m_SteamID != Store.OtherId) return true;
                __result = (string.IsNullOrEmpty(Store.OtherName) ? (Store.IsHost ? "guest" : "host") : Store.OtherName) + (Store.IsHost ? " (guest)" : " (host)");
                return false;
            }
        }

        // ---------- match connection hooks ----------
        // Run 4 and 5: the host crashed natively inside steamclient a few seconds after the match socket was closed
        // at ReturnToMenu (quit, and Restart). Hypothesis, not proven: closing/reopening the IP listen socket per match.
        // The socket now opens once per lobby and stays until the lobby closes.
        [HarmonyPatch(typeof(IngameNetManager), nameof(IngameNetManager.OpenRelay))]
        static class Relay
        {
            static bool Prefix(IngameNetManager __instance)
            {
                if (!Active || !Store.IsHost) return true;
                if (gameSocket == HSteamListenSocket.Invalid) OpenGameSocket();
                Log("Match server on the dev match socket (no Steam P2P)");
                __instance.ServerConnections.Clear();
                __instance.ConnectionGuidMap.Clear();
                __instance.GuidActorOwnership.Clear();
                __instance.ServerSocket = gameSocket;
                __instance.PollGroup = SteamNetworkingSockets.CreatePollGroup();
                __instance.IsHost = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(IngameNetManager), "ConnectP2P")]
        static class GuestConnect
        {
            static bool Prefix(IngameNetManager __instance)
            {
                if (!Active) return true;
                // Run 8: RavenM's timeout reconnect also ran on the host; with no P2P listener its ConnectP2P to
                // itself failed 30 times and each attempt overwrote the host's working connection handle.
                __instance.C2SConnection = Store.IsHost ? ConnectSelf() : ConnectGame();
                return false;
            }
        }

        // A finished match is no longer joinable: Reloaded's After Action Report keeps the host in the level, and the
        // guest hot-joined an ended match (run 5). RavenM only clears "started" at ReturnToMenu.
        [HarmonyPatch(typeof(VictoryUi), nameof(VictoryUi.EndGame))]
        static class MatchOver
        {
            static void Postfix()
            {
                var ls = LobbySystem.instance;
                if (ls != null && ls.InLobby && ls.IsLobbyOwner && GameManager.gameOver) { ls.SetLobbyDataDedup("started", "false"); Log("Match over: lobby no longer joinable"); }
                // Gate D: both copies record when (and whether) they saw the match end.
                if (Active) { Log("Match ended here (" + (Store.IsHost ? "host" : "guest") + "), game over " + GameManager.gameOver); if (DevSession.instance != null) DevSession.instance.Snapshot("match over"); }
            }
        }
    }
}
