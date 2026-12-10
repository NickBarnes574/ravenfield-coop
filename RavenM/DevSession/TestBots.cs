// Dev-only test helper (Nick 10 Dec): bring an enemy bot in front of a player so combat tests don't need a hunt.
// Host only (it owns the bots); RavenM's normal actor updates move the bot on the guest too.
using System.Linq;
using UnityEngine;

namespace RavenM.DevSession
{
    public static class TestBots
    {
        public static Actor Guest()
        {
            var n = IngameNetManager.instance;
            return n.ClientActors.Where(kv => !n.OwnedActors.Contains(kv.Key) && kv.Value != null && !kv.Value.aiControlled)
                .Select(kv => kv.Value).FirstOrDefault();
        }

        // Returns a status line for the panel.
        public static string BringEnemy(Actor target, float distance)
        {
            var n = IngameNetManager.instance;
            if (n == null || !n.IsHost || target == null) return "No target (start a shared match first).";
            var bot = n.ClientActors.Where(kv => n.OwnedActors.Contains(kv.Key) && kv.Value != null && kv.Value.aiControlled
                    && !kv.Value.dead && kv.Value.team != target.team && !kv.Value.IsSeated())
                .Select(kv => kv.Value).OrderBy(a => Vector3.Distance(a.Position(), target.Position())).FirstOrDefault();
            if (bot == null) return "No free enemy bot alive.";
            var fwd = target.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();
            var spot = target.Position() + fwd * distance;
            RaycastHit hit;
            if (Physics.Raycast(spot + Vector3.up * 60f, Vector3.down, out hit, 200f)) spot = hit.point + Vector3.up * 0.2f;
            bot.SetPositionAndRotation(spot, Quaternion.LookRotation(-fwd));
            return "Moved " + bot.name + " " + distance.ToString("0") + " m in front of " + target.name + ".";
        }
    }
}
