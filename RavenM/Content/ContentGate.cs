// Gate F (NET-07): the game side of the content check (pure rules in ContentCheckModel.cs).
// Host: advertises a manifest of its active Workshop mods with install timestamps (lobby key "manifest").
// Guest: compares it with its installed Workshop mods. On any difference it is refused with a reason naming the mods
// (it leaves the lobby; in the dev harness that also ends the session) and NOTHING downloads. The dev panel then lists
// the problems and offers "Download N mods from the Workshop" (subscribe + download); afterwards the guest connects
// again. Replaces RavenM's automatic download (Nick 10 Dec).
using System.Collections.Generic;
using System.Reflection;
using Steamworks;
using UnityEngine;

namespace RavenM.Content
{
    public static class ContentGate
    {
        public static List<ContentIssue> Issues = new List<ContentIssue>();
        public static string Reason = "";
        static bool refusePending;
        static readonly List<ulong> downloading = new List<ulong>();
        static bool downloadStarted, hadUpdates;
        public static string Status = "";

        static uint Stamp(PublishedFileId_t id)
        {
            ulong size; string folder; uint stamp;
            try { return SteamUGC.GetItemInstallInfo(id, out size, out folder, 1024, out stamp) ? stamp : 0u; } catch { return 0u; }
        }

        public static string HostManifest()
        {
            var list = new List<ManifestEntry>();
            foreach (var mod in ModManager.instance.GetActiveMods())
            {
                if (mod.workshopItemId.m_PublishedFileId == 0) continue;
                list.Add(new ManifestEntry { Id = mod.workshopItemId.m_PublishedFileId, Stamp = Stamp(mod.workshopItemId), Title = mod.title });
            }
            return ContentCheck.Encode(list);
        }

        // Guest, on entering the lobby. True = refused (the caller skips RavenM's download path).
        public static bool GuestRefuses(string manifest, IList<PublishedFileId_t> serverMods)
        {
            Issues.Clear(); Reason = ""; downloading.Clear(); downloadStarted = false; hadUpdates = false; Status = ""; Finished = false; NeedsRestart = false;
            if (string.IsNullOrEmpty(manifest))
            {
                // Host without a manifest (upstream RavenM): ids only, no versions, still no automatic download.
                var ids = new List<ManifestEntry>();
                foreach (var id in serverMods) ids.Add(new ManifestEntry { Id = id.m_PublishedFileId });
                manifest = ContentCheck.Encode(ids);
                if (manifest == "") return false;
            }
            var local = new Dictionary<ulong, uint>();
            foreach (var mod in ModManager.instance.mods)
            {
                var id = mod.workshopItemId.m_PublishedFileId;
                if (id != 0 && !local.ContainsKey(id)) local[id] = Stamp(mod.workshopItemId);
            }
            // Dev only: both test copies share one Workshop install, so content can't really differ on one machine.
            // -devsession-hide-mod <id> pretends that mod is not installed, -devsession-old-mod <id> that it is older.
            var args = System.Environment.GetCommandLineArgs();
            for (int a = 0; a + 1 < args.Length; a++)
            {
                ulong fake;
                if (!ulong.TryParse(args[a + 1], out fake)) continue;
                if (args[a] == "-devsession-hide-mod") { local.Remove(fake); Plugin.logger.LogWarning("[Content] dev: pretending " + fake + " is not installed"); }
                if (args[a] == "-devsession-old-mod" && local.ContainsKey(fake)) { local[fake] = 1; Plugin.logger.LogWarning("[Content] dev: pretending " + fake + " is older"); }
            }
            Issues = ContentCheck.Compare(ContentCheck.Decode(manifest), local);
            if (Issues.Count == 0) { Plugin.logger.LogInfo("[Content] matches the host (" + ContentCheck.Decode(manifest).Count + " Workshop mods)"); return false; }
            Reason = ContentCheck.Reason(Issues);
            foreach (var i in Issues) Plugin.logger.LogWarning("[Content] " + i.Id + " " + ContentCheck.Describe(i));
            Plugin.logger.LogWarning("[Content] refused: " + Reason);
            refusePending = true;
            return true;
        }

        // Every frame (DevSession.Update). Leaves the lobby outside RavenM's lobby-enter call; tracks downloads.
        public static void Tick()
        {
            if (refusePending)
            {
                refusePending = false;
                var ls = LobbySystem.instance;
                if (ls != null && ls.InLobby && !ls.IsLobbyOwner)
                {
                    SteamMatchmaking.LeaveLobby(ls.ActualLobbyID);
                    if (DevSession.DevSession.instance != null) DevSession.DevSession.instance.LastError = Reason;
                    ls.NotificationText = Reason;
                }
            }
            if (!downloadStarted || downloading.Count == 0) return;
            int done = 0;
            foreach (var id in downloading)
            {
                var state = (EItemState)SteamUGC.GetItemState(new PublishedFileId_t(id));
                bool installed = (state & EItemState.k_EItemStateInstalled) != 0;
                bool busy = (state & (EItemState.k_EItemStateDownloading | EItemState.k_EItemStateDownloadPending | EItemState.k_EItemStateNeedsUpdate)) != 0;
                if (installed && !busy) done++;
            }
            if (done < downloading.Count) { Status = "Downloading " + done + "/" + downloading.Count + " ..."; return; }
            // Same as RavenM after its own downloads: make a newly installed item known to the game (hidden, off).
            var add = typeof(ModManager).GetMethod("AddWorkshopItemAsMod", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var id in downloading)
            {
                bool known = false;
                foreach (var mod in ModManager.instance.mods) if (mod.workshopItemId.m_PublishedFileId == id) { known = true; break; }
                if (!known && add != null)
                    try { var mod = (ModInformation)add.Invoke(ModManager.instance, new object[] { new PublishedFileId_t(id) }); mod.hideInModList = true; mod.enabled = false; }
                    catch (System.Exception e) { Plugin.logger.LogWarning("[Content] could not add " + id + ": " + e.InnerException?.Message); }
            }
            Plugin.logger.LogInfo("[Content] downloads finished (" + downloading.Count + ")");
            Finished = true; NeedsRestart = hadUpdates;
            Status = hadUpdates ? "Downloaded. Restart this game copy (updated mods load at start), then Connect." : "Downloaded. Press Connect to join again.";
            downloading.Clear(); Issues.Clear();
        }

        // COOP-02b (CoopApi): download progress for Reloaded's screen.
        public static bool Downloading { get { return downloadStarted && downloading.Count > 0; } }
        public static bool Finished, NeedsRestart;

        public static int Fixable { get { int n = 0; foreach (var i in Issues) if (i.GuestCanFix) n++; return n; } }

        // The guest's own choice (panel button): subscribe to missing mods, download missing + older ones.
        public static void Download()
        {
            downloading.Clear(); hadUpdates = false;
            foreach (var i in Issues)
            {
                if (!i.GuestCanFix) continue;
                var id = new PublishedFileId_t(i.Id);
                if (i.Kind == ContentProblem.Missing) SteamUGC.SubscribeItem(id); else hadUpdates = true;
                bool ok = SteamUGC.DownloadItem(id, true);
                Plugin.logger.LogInfo("[Content] download " + i.Id + " " + i.Title + " -> " + ok);
                downloading.Add(i.Id);
            }
            downloadStarted = true;
            Status = "Downloading 0/" + downloading.Count + " ...";
        }

        public static void DrawPanel()
        {
            if (Issues.Count == 0 && Status == "") return;
            if (Issues.Count > 0)
            {
                GUILayout.Label("Content check: refused");
                int shown = 0;
                foreach (var i in Issues) { if (shown++ == 6) { GUILayout.Label("  ... and " + (Issues.Count - 6) + " more"); break; } GUILayout.Label("  " + ContentCheck.Describe(i)); }
                if (!downloadStarted && Fixable > 0 && GUILayout.Button("Download " + Fixable + " mod" + (Fixable == 1 ? "" : "s") + " from the Workshop")) Download();
            }
            if (Status != "") GUILayout.Label(Status);
        }
    }
}
