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

        // ---------- squad radioman relays (Nick 11 Dec) ----------
        // When a line went to one player only, the other player's squad hears it relayed by the first player's
        // radioman ("Red-2, Blue-2. Misfit-3 spotted enemy activity in our AO."). The words live in Reloaded's radio
        // script: RavenM sends the marker "#relay|<routine>|<to>" spoken by <from>.
        public const string RelayTag = "#relay|";
        public const string AckTag = "#ack|";
        // Hold = relay on screen; AckGap then the listener's radioman acknowledges (AckHold). AnyCooldown = at most one
        // relay exchange every 8 s of any kind, on top of 20 s per kind.
        public const float RelayDelay = 1.5f, RelayWaitMax = 10f, RelayHold = 4f, AckGap = 0.4f, AckHold = 2.2f, RelayCooldown = 20f, AnyCooldown = 8f;
        static readonly HashSet<string> relays = new HashSet<string>
        {
            "IncomingPatrol", "IncomingHelicopter", "PatrolInvestigating", "SpottedDefenders", "AreaClear", "TakingFire",
        };

        public static bool Relays(string routine, RadioAudience heardBy)
        {
            return heardBy != RadioAudience.All && !string.IsNullOrEmpty(routine) && relays.Contains(routine);
        }

        public static RadioAudience Other(RadioAudience a)
        {
            return a == RadioAudience.Host ? RadioAudience.Guest : a == RadioAudience.Guest ? RadioAudience.Host : RadioAudience.All;
        }

        public static string RelayText(string routine, string to) { return RelayTag + routine + "|" + (to ?? ""); }

        // last < 0 = never relayed.
        public static bool RelayDue(float now, float last) { return last < 0f || now - last >= RelayCooldown; }
        public static bool RelayDue(float now, float last, float lastAny) { return RelayDue(now, last) && (lastAny < 0f || now - lastAny >= AnyCooldown); }

        // The listener's radioman answers the relayer: "#ack|<relayer>".
        public static string AckText(string relayer) { return AckTag + (relayer ?? ""); }

        public static bool ShowOnHost(RadioAudience a) { return a != RadioAudience.Guest; }
        public static bool SendToGuest(RadioAudience a) { return a != RadioAudience.Host; }
    }
}
