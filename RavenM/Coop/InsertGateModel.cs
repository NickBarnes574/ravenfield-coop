// COOP-04b (Nick 11 Dec, plan decision 3): coordinated Spec Ops insertion. Pure rules, no game or Steam types.
// In co-op Spec Ops the first deploy press means READY. Nobody inserts until the host issues one insert event;
// the host issues it as soon as everyone present is ready, or when the host chooses "Insert now" (Reloaded asks
// after 15 s). A player who readies after the insert event follows straight away ("guest follows").
namespace RavenM.Coop
{
    public enum InsertAction { None, HostInsert, Release }

    public struct InsertFacts
    {
        public bool Gate;          // co-op Spec Ops, coordinated insertion on, this player not inserted yet
        public bool IsHost;
        public bool LocalReady;    // this player pressed READY
        public bool PeerPresent;   // the other player is in the session
        public bool PeerReady;     // the other player pressed READY
        public bool Inserted;      // the host's insert event (lobby data)
        public bool Pending;       // this player's deploy is being held
    }

    public static class InsertGateModel
    {
        // What a deploy press does: true = deploy now, false = hold it (and mark READY / take READY back).
        public static bool DeployNow(InsertFacts f) { return !f.Gate || f.Inserted; }

        // Once per frame.
        public static InsertAction Step(InsertFacts f)
        {
            // A held deploy goes through once the insert event exists, or when coordination stops applying
            // (session ended, mode changed): nobody is left waiting on a deploy that can never come.
            if (f.Pending && (!f.Gate || f.Inserted)) return InsertAction.Release;
            if (!f.Gate || !f.IsHost || f.Inserted) return InsertAction.None;
            if (f.LocalReady && (!f.PeerPresent || f.PeerReady)) return InsertAction.HostInsert;
            return InsertAction.None;
        }
    }
}
