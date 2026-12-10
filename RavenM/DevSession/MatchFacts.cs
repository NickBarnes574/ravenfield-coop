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

        static readonly FieldInfo SoRunning = typeof(SpecOpsMode).GetField("gameIsRunning", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo SoExfil = typeof(SpecOpsMode).GetField("exfiltrationSpawned", BindingFlags.Instance | BindingFlags.NonPublic);

        // Gate E evidence: the Spec Ops mission as this copy sees it (scenarios by type with done/detected, objectives,
        // exfil, attackers alive), so host and guest can be compared by timestamp.
        public static string SpecOps()
        {
            try
            {
                var so = GameModeBase.activeGameMode as SpecOpsMode;
                if (so == null) return null;
                var sb = new StringBuilder("specops running " + (SoRunning != null && (bool)SoRunning.GetValue(so) ? "yes" : "no"));
                sb.Append(" scenarios");
                if (so.activeScenarios == null) sb.Append(" none");
                else foreach (var sc in so.activeScenarios)
                {
                    if (sc == null) { sb.Append(" ?"); continue; }
                    var name = sc.GetType().Name.Replace("Scenario", "");
                    bool done = sc.objective != null && sc.objective.isCompleted;
                    sb.Append(" " + name + "@" + (sc.spawn != null ? Array.IndexOf(ActorManager.instance.spawnPoints, sc.spawn).ToString() : "?")
                        + (done ? ":done" : ":open") + (sc.detected ? ":detected" : ""));
                }
                if (so.activeObjectives != null)
                {
                    int d = 0; foreach (var o in so.activeObjectives) if (o != null && o.objective != null && o.objective.isCompleted) d++;
                    sb.Append(" objectives " + d + "/" + so.activeObjectives.Count);
                }
                sb.Append(" exfil " + (SoExfil != null && (bool)SoExfil.GetValue(so) ? "yes" : "no"));
                if (so.attackerActors != null)
                {
                    int alive = 0; foreach (var a in so.attackerActors) if (a != null && !a.dead) alive++;
                    sb.Append(" attackers alive " + alive + "/" + so.attackerActors.Length);
                }
                return sb.ToString();
            }
            catch (Exception e) { return "specops ? (" + e.Message + ")"; }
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
