// Gate D (10 Dec): a guest ends the match the way the host does.
// VictoryUi.EndGame keeps the battle going ("neverending") when the LOCAL option is on, and then never sets
// GameManager.gameOver, so there is no victory camera and no After Action Report. Both test copies share one prefs
// file, and the guest ended its match with gameOver false (run 2). The host now advertises its own setting in the
// lobby ("neverending", HostMatchSync) and a guest uses that instead of its own.
// A guest also cannot restart the match by itself: the host decides (its Restart brings the guest along).
using HarmonyLib;

namespace RavenM
{
    static class GuestMatch
    {
        internal static bool Active
        {
            get
            {
                var net = IngameNetManager.instance; var ls = LobbySystem.instance;
                return net != null && net.IsClient && !net.IsHost && ls != null && ls.InLobby && !ls.IsLobbyOwner;
            }
        }
    }

    [HarmonyPatch(typeof(VictoryUi), nameof(VictoryUi.EndGame))]
    [HarmonyPriority(Priority.First)]
    static class MatchEndSync
    {
        static void Prefix(int winner, ref bool allowContinueBattle)
        {
            if (!GuestMatch.Active || VictoryUi.GameHasEnded()) return;
            var host = LobbySystem.instance.GetLobbyData("neverending");
            bool own = Options.GetToggle(OptionToggle.Id.NeverendingBattles);
            bool spectating = GameManager.IsSpectating();
            if (host == "False") allowContinueBattle = false;
            Plugin.logger.LogInfo("[Match] guest end: winner " + winner + ", host neverending '" + host + "', own option " + own
                + ", spectating " + spectating + " -> continue " + allowContinueBattle);
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RestartLevel))]
    static class GuestNoRestart
    {
        static bool Prefix()
        {
            if (!GuestMatch.Active) return true;
            Plugin.logger.LogInfo("[Match] guest Play again ignored: the host restarts the match");
            return false;
        }
    }
}
