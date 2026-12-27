// COOP-04d (plan decision 6, Nick 11 Dec): vehicle seats with two humans. Seat changes already travel as RavenM
// EnterSeat packets and RavenM never lets a player take or swap a seat a human holds. Left: both humans taking the
// same free seat in the same moment (each saw it free). The host arbitrates: the host's player keeps the seat
// (the guest's packet is ignored on the host); the guest's player yields to the next free seat, or gets out when
// the vehicle is full, and that move goes back to the host as a normal EnterSeat. Seat stepping itself is
// Reloaded's (D-pad left/right, SeatStep.cs), and works unchanged because it only picks free or AI seats.
using RavenM.DevSession;

namespace RavenM.Coop
{
    public static class CoopSeats
    {
        // Called for a remote actor's EnterSeat packet. true = drop the packet.
        public static bool Contested(Actor incoming, Seat seat)
        {
            if (!DevLobby.Active || incoming == null || seat == null || !seat.IsOccupied()) return false;
            var mine = ActorManager.instance != null ? ActorManager.instance.player : null;
            if (mine == null || seat.occupant != mine || !CoopApi.IsHuman(incoming)) return false;

            if (IngameNetManager.instance.IsHost)
            {
                Plugin.logger.LogInfo("[CoopSeats] " + incoming.name + " wanted seat " + seat.vehicle.seats.IndexOf(seat) + " of " + seat.vehicle.name + ": host keeps it");
                return true;
            }

            // Guest: yield.
            var v = seat.vehicle;
            int free = -1;
            for (int i = 0; i < v.seats.Count; i++) if (v.seats[i] != seat && !v.seats[i].IsOccupied()) { free = i; break; }
            try
            {
                if (free >= 0) mine.SwitchSeat(free, false);
                else mine.LeaveSeat(false);
                Plugin.logger.LogInfo("[CoopSeats] host took seat " + v.seats.IndexOf(seat) + " of " + v.name + ": moved to " + (free >= 0 ? "seat " + free : "outside"));
            }
            catch (System.Exception e) { Plugin.logger.LogWarning("[CoopSeats] yield failed: " + e.Message); }
            return false;   // then the host's player enters the seat as usual
        }
    }
}
