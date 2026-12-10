// Gate D evidence: one line describing the match state as this copy sees it (mode, tickets, battalions, flag owners,
// game over), written into every diagnostics snapshot so host and guest can be compared by timestamp without screenshots.
using System;
using System.Reflection;
using System.Text;

namespace RavenM.DevSession
{
    public static class MatchFacts
    {
        static readonly FieldInfo Tickets = typeof(BattleMode).GetField("tickets", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo Battalions = typeof(BattleMode).GetField("remainingBattalions", BindingFlags.Instance | BindingFlags.NonPublic);

        public static string Line()
        {
            try
            {
                if (GameManager.instance == null || !GameManager.IsIngame(out _)) return "match none";
                var mode = GameModeBase.activeGameMode;
                var sb = new StringBuilder("match " + (mode == null ? "?" : mode.GetType().Name));
                var battle = mode as BattleMode;
                if (battle != null)
                {
                    var t = Tickets.GetValue(battle) as int[]; var b = Battalions.GetValue(battle) as int[];
                    if (t != null) sb.Append(" tickets " + t[0] + "/" + t[1]);
                    if (b != null) sb.Append(" battalions " + b[0] + "/" + b[1]);
                }
                var sp = ActorManager.instance != null ? ActorManager.instance.spawnPoints : null;
                if (sp != null)
                {
                    sb.Append(" flags ");
                    foreach (var p in sp) sb.Append(p == null ? '?' : p.owner == 0 ? 'E' : p.owner == 1 ? 'R' : '-');
                }
                sb.Append(" game_over " + (GameManager.gameOver ? "yes" : "no"));
                return sb.ToString();
            }
            catch (Exception e) { return "match ? (" + e.Message + ")"; }
        }

        // Gate E evidence: vehicles this copy knows and drives (owns), and where its own player sits.
        public static string Vehicles()
        {
            try
            {
                var net = IngameNetManager.instance;
                if (net == null || GameManager.instance == null || !GameManager.IsIngame(out _)) return "vehicles none";
                var sb = new StringBuilder("vehicles known " + net.ClientVehicles.Count + " owned " + net.OwnedVehicles.Count);
                var me = ActorManager.instance != null ? ActorManager.instance.player : null;
                if (me != null && me.IsSeated() && me.seat != null && me.seat.vehicle != null)
                {
                    var v = me.seat.vehicle; int id = 0; var g = v.GetComponent<GuidComponent>(); if (g != null) id = g.guid;
                    sb.Append(" me " + v.name + " seat " + v.seats.IndexOf(me.seat) + (me.seat.IsDriverSeat() ? " (driver)" : "")
                        + " owned " + (net.OwnedVehicles.Contains(id) ? "yes" : "no") + " health " + Math.Round(v.health));
                }
                else sb.Append(" me on foot");
                return sb.ToString();
            }
            catch (Exception e) { return "vehicles ? (" + e.Message + ")"; }
        }
    }
}
