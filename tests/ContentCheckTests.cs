using System;
using System.Collections.Generic;
using RavenM.Content;

static class ContentCheckTests
{
    static int pass, fail;
    static void Check(bool ok, string name) { if (ok) pass++; else { fail++; Console.WriteLine("FAIL " + name); } }

    static int Main()
    {
        var host = new List<ManifestEntry> {
            new ManifestEntry { Id = 111, Stamp = 1000, Title = "Desert: Map; v2" },
            new ManifestEntry { Id = 222, Stamp = 2000, Title = "Gun Pack" },
            new ManifestEntry { Id = 333, Stamp = 0, Title = "" },
        };
        var round = ContentCheck.Decode(ContentCheck.Encode(host));
        Check(round.Count == 3, "round trip count");
        Check(round[0].Id == 111 && round[0].Stamp == 1000, "round trip id/stamp");
        Check(round[0].Title == "Desert  Map, v2", "title cleaned of separators: '" + round[0].Title + "'");
        Check(ContentCheck.Decode("").Count == 0 && ContentCheck.Decode(null).Count == 0, "empty manifest");
        Check(ContentCheck.Decode("abc:1:x;0:5:y;444:zz:t").Count == 1, "bad entries skipped, bad stamp kept as 0");

        var same = new Dictionary<ulong, uint> { { 111, 1000 }, { 222, 2000 }, { 333, 77 } };
        Check(ContentCheck.Compare(host, same).Count == 0, "identical content (unknown host stamp ignored)");

        var local = new Dictionary<ulong, uint> { { 111, 900 }, { 333, 5 }, { 999, 1 } };
        var issues = ContentCheck.Compare(host, local);
        Check(issues.Count == 2, "two issues");
        Check(issues[0].Id == 111 && issues[0].Kind == ContentProblem.Outdated && issues[0].GuestCanFix, "older version, fixable");
        Check(issues[1].Id == 222 && issues[1].Kind == ContentProblem.Missing && issues[1].GuestCanFix, "missing, fixable");

        var newer = ContentCheck.Compare(host, new Dictionary<ulong, uint> { { 111, 1200 }, { 222, 2000 }, { 333, 0 } });
        Check(newer.Count == 1 && newer[0].Kind == ContentProblem.Newer && !newer[0].GuestCanFix, "guest newer: host must update");

        var noTitle = ContentCheck.Compare(new List<ManifestEntry> { new ManifestEntry { Id = 5, Stamp = 1 } }, new Dictionary<ulong, uint>());
        Check(noTitle[0].Title == "Workshop item 5", "fallback title");

        var reason = ContentCheck.Reason(issues);
        Check(reason.Contains("1 not installed") && reason.Contains("1 older version") && reason.Contains("Gun Pack"), "reason text: " + reason);
        Check(ContentCheck.Reason(new List<ContentIssue>()) == "", "no reason when fine");
        Check(ContentCheck.Describe(newer[0]).Contains("host must update"), "describe newer");

        Console.WriteLine("ContentCheck: " + pass + "/" + (pass + fail) + " passed");
        return fail == 0 ? 0 : 1;
    }
}
