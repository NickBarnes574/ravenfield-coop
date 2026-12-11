// COOP-04c radio (Nick 11 Dec): Spec Ops radio events go to the player they concern. Pure rules, no Unity.
// The host runs every radio routine. Each routine gets an audience: All (both players), Host or Guest.
using System.Collections.Generic;

namespace RavenM.Coop
{
    public enum RadioAudience { All, Host, Guest }

    public enum RadioRoute { All, Host, Nearest }

    public static class CoopRadioModel
    {
        // Routines about something near one player (a patrol, a vehicle, a defended area): the nearer player's.
        static readonly HashSet<string> nearest = new HashSet<string>
        {
            "IncomingPatrol", "IncomingHelicopter", "PatrolInvestigating", "AreaClear", "SpottedDefenders",
        };
        // Routines only the host's own actions start (C4 orders come from the host's squad order menu).
        static readonly HashSet<string> host = new HashSet<string> { "C4Planted", "C4CannotComply", "TakingFire" };

        // Everything else is mission-wide (start, objectives done, exfil, victory, team wipe, man down): both hear it.
        public static RadioRoute RouteOf(string routine)
        {
            if (string.IsNullOrEmpty(routine)) return RadioRoute.All;
            if (nearest.Contains(routine)) return RadioRoute.Nearest;
            if (host.Contains(routine)) return RadioRoute.Host;
            return RadioRoute.All;
        }

        // Squared distances from the event to each side's nearest living soldier (player or own squad AI);
        // negative = that side has nobody alive. Ties go to the host. Nobody on either side = All.
        public static RadioAudience Nearest(float hostSqr, float guestSqr)
        {
            bool h = hostSqr >= 0f, g = guestSqr >= 0f;
            if (!h && !g) return RadioAudience.All;
            if (!g) return RadioAudience.Host;
            if (!h) return RadioAudience.Guest;
            return guestSqr < hostSqr ? RadioAudience.Guest : RadioAudience.Host;
        }

        public static RadioAudience Decide(RadioRoute route, float hostSqr, float guestSqr)
        {
            switch (route)
            {
                case RadioRoute.Host: return RadioAudience.Host;
                case RadioRoute.Nearest: return Nearest(hostSqr, guestSqr);
                default: return RadioAudience.All;
            }
        }

        public static bool ShowOnHost(RadioAudience a) { return a != RadioAudience.Guest; }
        public static bool SendToGuest(RadioAudience a) { return a != RadioAudience.Host; }
    }
}
