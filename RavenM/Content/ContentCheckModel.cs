// Gate F (NET-07): the content check between host and guest. Pure: no Unity, no Steam (tests/run.sh covers it).
// Nick 10 Dec DECIDED: a guest without the host's content is refused with a clear reason that names each mod, and may
// press a button to subscribe to / download the missing ones. Nothing downloads on its own.
//
// The host advertises a manifest: every Workshop mod it has active, with the install timestamp Steam reports
// (GetItemInstallInfo) as the version, and its title for messages. Identical Workshop ids are not trusted on their
// own: a different timestamp means different content. Local (non-Workshop) mods are never shared: RavenM's host turns
// them off when it opens a lobby.
using System.Collections.Generic;
using System.Text;

namespace RavenM.Content
{
    public struct ManifestEntry
    {
        public ulong Id;
        public uint Stamp;      // Steam install timestamp; 0 = unknown
        public string Title;
    }

    public enum ContentProblem { Missing, Outdated, Newer }

    public struct ContentIssue
    {
        public ulong Id;
        public string Title;
        public ContentProblem Kind;
        public bool GuestCanFix { get { return Kind != ContentProblem.Newer; } }
    }

    public static class ContentCheck
    {
        public static string Encode(IList<ManifestEntry> entries)
        {
            var sb = new StringBuilder();
            foreach (var e in entries)
            {
                if (sb.Length > 0) sb.Append(';');
                sb.Append(e.Id).Append(':').Append(e.Stamp).Append(':').Append(Clean(e.Title));
            }
            return sb.ToString();
        }

        public static List<ManifestEntry> Decode(string s)
        {
            var list = new List<ManifestEntry>();
            if (string.IsNullOrEmpty(s)) return list;
            foreach (var part in s.Split(';'))
            {
                var f = part.Split(new[] { ':' }, 3);
                ulong id; uint stamp;
                if (f.Length < 2 || !ulong.TryParse(f[0], out id) || id == 0) continue;
                if (!uint.TryParse(f[1], out stamp)) stamp = 0;
                list.Add(new ManifestEntry { Id = id, Stamp = stamp, Title = f.Length > 2 ? f[2] : "" });
            }
            return list;
        }

        static string Clean(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            t = t.Replace(";", ",").Replace(":", " ").Replace("\n", " ").Replace("\r", " ").Trim();
            return t.Length > 48 ? t.Substring(0, 48) : t;
        }

        // local: Workshop id -> install timestamp for every Workshop mod this copy has installed (enabled or not).
        public static List<ContentIssue> Compare(IList<ManifestEntry> host, IDictionary<ulong, uint> local)
        {
            var issues = new List<ContentIssue>();
            foreach (var h in host)
            {
                uint mine;
                ContentProblem? kind = null;
                if (!local.TryGetValue(h.Id, out mine)) kind = ContentProblem.Missing;
                else if (h.Stamp != 0 && mine != 0 && mine < h.Stamp) kind = ContentProblem.Outdated;
                else if (h.Stamp != 0 && mine != 0 && mine > h.Stamp) kind = ContentProblem.Newer;
                if (kind.HasValue) issues.Add(new ContentIssue { Id = h.Id, Title = string.IsNullOrEmpty(h.Title) ? "Workshop item " + h.Id : h.Title, Kind = kind.Value });
            }
            return issues;
        }

        public static string Describe(ContentIssue i)
        {
            switch (i.Kind)
            {
                case ContentProblem.Missing: return i.Title + ": not installed";
                case ContentProblem.Outdated: return i.Title + ": older version than the host's";
                default: return i.Title + ": newer version than the host's (the host must update)";
            }
        }

        // One line for the refusal: "Missing content: 2 not installed, 1 older version (Map A, Gun B, ...)".
        public static string Reason(IList<ContentIssue> issues)
        {
            if (issues.Count == 0) return "";
            int miss = 0, old = 0, newer = 0;
            var names = new List<string>();
            foreach (var i in issues)
            {
                if (i.Kind == ContentProblem.Missing) miss++; else if (i.Kind == ContentProblem.Outdated) old++; else newer++;
                if (names.Count < 3) names.Add(i.Title);
            }
            var parts = new List<string>();
            if (miss > 0) parts.Add(miss + " not installed");
            if (old > 0) parts.Add(old + " older version");
            if (newer > 0) parts.Add(newer + " newer than the host's");
            return "Content differs from the host: " + string.Join(", ", parts.ToArray()) + " (" + string.Join(", ", names.ToArray()) + (issues.Count > 3 ? ", ..." : "") + ")";
        }
    }
}
