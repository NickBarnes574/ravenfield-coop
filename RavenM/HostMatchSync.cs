// Fork fix (Milestone 02 Gate B, 9 Dec): the host advertises the match it ACTUALLY starts.
// RavenM's host fills the lobby from the stock Instant Action menu fields every frame. Reloaded's Match screen
// starts matches itself (GameManager.StartLevel with its own map and parameters), so the lobby kept the stale menu
// map and the guest loaded a different map (Nick's run 3). At StartLevel the host now records the real map, mode
// and settings and keeps advertising them until it starts another match or leaves the lobby.
using System.Collections.Generic;
using HarmonyLib;
using Steamworks;

namespace RavenM
{
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.StartLevel))]
    [HarmonyPriority(Priority.First)]   // before OnStartPatch writes "started"
    public static class HostMatchSync
    {
        internal static readonly Dictionary<string, string> Overrides = new Dictionary<string, string>();

        static void Prefix(MapEntryData entry, GameModeParameters parameters)
        {
            var ls = LobbySystem.instance;
            if (ls == null || !ls.InLobby || !ls.IsLobbyOwner || entry == null) return;
            Overrides.Clear();
            Put("map", entry.GetName());
            Put("isOfficalMap", entry.IsOfficial().ToString());
            // Gate D: guests end the match the way the host does (MatchEndSync), not by their own option.
            Put("neverending", Options.GetToggle(OptionToggle.Id.NeverendingBattles).ToString());
            if (parameters == null) return;
            if (parameters.gameMode != null)
                foreach (var kv in ls.BuiltInGameModeDict)
                    if (kv.Key != BuiltInGameMode.None && ls.GetGameModeInfo(kv.Key) == parameters.gameMode) { ls.currentGameMode = kv.Key; Put("gameMode", kv.Value); break; }
            Put("nightMode", parameters.nightMode.ToString());
            // Gate E: Spec Ops guests join the host's (attacking) team; same index as the menu's team dropdown.
            if (parameters.playerTeam == 0 || parameters.playerTeam == 1) Put("team", parameters.playerTeam.ToString());
            var ints = parameters.configuration != null ? parameters.configuration.integers : null;
            if (ints == null) return;
            if (ints.Has("countTeam0")) Put("botAmountEagle", ints.Get("countTeam0").ToString());
            if (ints.Has("countTeam1")) Put("botAmountRaven", ints.Get("countTeam1").ToString());
            if (ints.Has("respawnTime")) Put("respawnTime", ints.Get("respawnTime").ToString());
            if (ints.Has("gameLength")) Put("gameLength", ints.Get("gameLength").ToString());   // same 0-3 index as the menu dropdown
            Plugin.logger.LogInfo("[HostMatchSync] advertising " + entry.GetName() + " (" + (Overrides.ContainsKey("gameMode") ? Overrides["gameMode"] : "?") + ")");
        }

        static void Put(string key, string value)
        {
            Overrides[key] = value;
            LobbySystem.instance.SetLobbyDataDedup(key, value);
        }
    }

    [HarmonyPatch(typeof(LobbySystem), nameof(LobbySystem.SetLobbyDataDedup))]
    public static class HostMatchSyncOverride
    {
        static void Prefix(string key, ref string value)
        {
            string v;
            if (HostMatchSync.Overrides.TryGetValue(key, out v)) value = v;
        }
    }

    [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.LeaveLobby))]
    public static class HostMatchSyncClear
    {
        static void Postfix() { HostMatchSync.Overrides.Clear(); }
    }
}
