// Pure tests for RavenM/Coop/InsertGateModel.cs (COOP-04b). Run: ./tests/run.sh
using System;
using RavenM.Coop;

static class InsertGateTests
{
    static int fails, checks;
    static void T(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

    static InsertFacts F(bool host, bool me, bool peer, bool present = true, bool inserted = false, bool pending = false, bool gate = true)
    { return new InsertFacts { Gate = gate, IsHost = host, LocalReady = me, PeerReady = peer, PeerPresent = present, Inserted = inserted, Pending = pending }; }

    static int Main()
    {
        // Solo / not Spec Ops: deploy is untouched.
        T(InsertGateModel.DeployNow(F(true, false, false, gate: false)), "no gate: deploy at once");
        T(InsertGateModel.Step(F(true, true, false, gate: false)) == InsertAction.None, "no gate: host never inserts");

        // A press before the insert event is held.
        T(!InsertGateModel.DeployNow(F(true, false, false)), "host press before insert is held");
        T(!InsertGateModel.DeployNow(F(false, false, true)), "guest press before insert is held");
        T(InsertGateModel.DeployNow(F(false, false, true, inserted: true)), "guest press after insert goes (guest follows)");

        // Host inserts when everyone is ready, in either order.
        T(InsertGateModel.Step(F(true, true, true)) == InsertAction.HostInsert, "both ready: host inserts");
        T(InsertGateModel.Step(F(true, true, false)) == InsertAction.None, "host ready, guest not: wait");
        T(InsertGateModel.Step(F(true, false, true)) == InsertAction.None, "guest ready, host not: wait");
        T(InsertGateModel.Step(F(false, true, true)) == InsertAction.None, "the guest never issues the insert");
        T(InsertGateModel.Step(F(true, true, true, inserted: true)) == InsertAction.None, "one insert event only");

        // Guest gone: the host alone inserts on READY.
        T(InsertGateModel.Step(F(true, true, false, present: false)) == InsertAction.HostInsert, "no guest: host READY inserts");

        // Held deploys are released by the event, or when the gate stops applying.
        T(InsertGateModel.Step(F(true, true, true, inserted: true, pending: true)) == InsertAction.Release, "host held: released by insert");
        T(InsertGateModel.Step(F(false, true, true, inserted: true, pending: true)) == InsertAction.Release, "guest held: released by insert");
        T(InsertGateModel.Step(F(false, true, false, pending: true)) == InsertAction.None, "guest held: stays held before insert");
        T(InsertGateModel.Step(F(false, true, false, pending: true, gate: false)) == InsertAction.Release, "gate gone: held deploy released");
        T(InsertGateModel.Step(F(true, false, true, pending: false, inserted: true)) == InsertAction.None, "not pending: nothing to release");

        Console.WriteLine("InsertGate: " + (checks - fails) + "/" + checks + " passed");
        return fails == 0 ? 0 : 1;
    }
}
