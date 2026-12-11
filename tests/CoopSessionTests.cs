// Pure tests for RavenM/Coop/CoopSessionModel.cs. Run: ./tests/run.sh
using System;
using RavenM.Coop;

static class CoopSessionTests
{
    static int fails, checks;
    static void T(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL: " + what); } }

    static CoopFacts Solo(CoopScene s = CoopScene.Menu) { return new CoopFacts { Transport = CoopTransport.Off, Scene = s }; }
    static CoopFacts Host(int peers, CoopScene s = CoopScene.Menu)
    { return new CoopFacts { Transport = peers > 0 ? CoopTransport.Connected : CoopTransport.Hosting, IsHost = true, Peers = peers, LobbyActive = true, Scene = s }; }
    static CoopFacts Guest(bool lobby, CoopScene s = CoopScene.Menu)
    { return new CoopFacts { Transport = CoopTransport.Connected, Peers = 1, LobbyActive = lobby, Scene = s }; }

    static CoopPhase Run(CoopSessionModel m, CoopFacts f) { m.Step(f); return m.Phase; }

    static int Main()
    {
        // Solo never leaves Off, whatever the game does.
        var m = new CoopSessionModel();
        T(Run(m, Solo()) == CoopPhase.Off, "solo menu = Off");
        T(Run(m, Solo(CoopScene.Loading)) == CoopPhase.Off, "solo loading = Off");
        var lvl = Solo(CoopScene.Level); lvl.Deployed = true;
        T(Run(m, lvl) == CoopPhase.Off, "solo playing = Off");
        T(m.Role == CoopRole.None && m.Peers == 0, "solo has no role");
        lvl.GameOver = true; T(!m.Step(lvl) && m.Phase == CoopPhase.Off, "solo match end: no change");

        // Host: full loop.
        m = new CoopSessionModel();
        T(Run(m, Host(0)) == CoopPhase.Hosting, "host listening, nobody yet = Hosting");
        T(m.Role == CoopRole.Host, "role host");
        T(Run(m, Host(1)) == CoopPhase.Lobby, "guest joined = Lobby");
        T(m.Peers == 1, "one peer");
        T(Run(m, Host(1, CoopScene.Loading)) == CoopPhase.Loading, "start = Loading");
        T(Run(m, Host(1, CoopScene.Level)) == CoopPhase.Deploying, "level up, not spawned = Deploying");
        var f = Host(1, CoopScene.Level); f.Deployed = true;
        T(Run(m, f) == CoopPhase.Playing, "spawned = Playing");
        f.Deployed = false;   // (the adapter keeps Deployed per level; even if it didn't, Playing sticks)
        T(Run(m, f) == CoopPhase.Playing, "Playing sticks while dead/redeploying");
        f.Deployed = true; f.GameOver = true;
        T(Run(m, f) == CoopPhase.Results, "game over = Results");
        T(Run(m, Host(1, CoopScene.Loading)) == CoopPhase.Loading, "Play again = Loading");
        f = Host(1, CoopScene.Level); f.Deployed = true; f.GameOver = true; Run(m, f);
        f.ReturningToMenu = true;
        T(Run(m, f) == CoopPhase.Returning, "End game = Returning");
        var back = Host(1, CoopScene.Loading); back.ReturningToMenu = true;
        T(Run(m, back) == CoopPhase.Returning, "still Returning while the menu loads");
        T(Run(m, Host(1)) == CoopPhase.Lobby, "menu = back in Lobby");

        // Host: guest leaves mid-match, host plays on; back in the menu = Hosting again.
        f = Host(1, CoopScene.Level); f.Deployed = true; Run(m, f);
        f = Host(0, CoopScene.Level); f.Deployed = true;
        T(Run(m, f) == CoopPhase.Playing, "guest left mid-match: host keeps Playing");
        T(m.Peers == 0, "peer count drops");
        T(Run(m, Host(0)) == CoopPhase.Hosting, "back in menu without guest = Hosting");

        // Host closes.
        var close = Host(1); close.Leaving = true;
        T(Run(m, close) == CoopPhase.Closing, "close = Closing");
        T(Run(m, Host(1)) == CoopPhase.Closing, "Closing sticks until the transport is down");
        T(Run(m, Solo()) == CoopPhase.Off, "transport down = Off");
        T(m.Role == CoopRole.None, "role cleared");

        // Guest: connect, content check, lobby, match.
        m = new CoopSessionModel();
        T(Run(m, new CoopFacts { Transport = CoopTransport.Connecting }) == CoopPhase.Connecting, "connecting");
        T(m.Role == CoopRole.Guest, "role guest");
        T(Run(m, Guest(false)) == CoopPhase.Checking, "connected, lobby not joined = Checking");
        T(Run(m, Guest(true)) == CoopPhase.Lobby, "content ok, lobby joined = Lobby");
        T(Run(m, Guest(true, CoopScene.Loading)) == CoopPhase.Loading, "guest follows host start");
        f = Guest(true, CoopScene.Level); f.Deployed = true;
        T(Run(m, f) == CoopPhase.Playing, "guest playing");
        // host returns to menu: guest's lobby data may blink; in-match guest isn't sent back to Checking
        f = Guest(false, CoopScene.Level); f.Deployed = true;
        T(Run(m, f) == CoopPhase.Playing, "lobby flag blink in match doesn't mean Checking");
        T(Run(m, Guest(false)) == CoopPhase.Lobby, "back in menu straight after a match stays Lobby (not Checking)");

        // Guest: refused content -> transport closed with a reason.
        m = new CoopSessionModel();
        Run(m, Guest(false));
        T(m.Phase == CoopPhase.Checking, "checking");
        T(Run(m, new CoopFacts { Transport = CoopTransport.Failed, Error = "Content differs from the host" }) == CoopPhase.Off, "refused = Off");
        T(m.LastError == "Content differs from the host", "reason kept");
        T(Run(m, new CoopFacts { Transport = CoopTransport.Connecting }) == CoopPhase.Connecting && m.LastError == "", "new attempt clears the old error");

        // Guest: host unreachable / dropped mid-match.
        T(Run(m, new CoopFacts { Transport = CoopTransport.Failed, Error = "Host unreachable (5003)" }) == CoopPhase.Off, "unreachable = Off");
        m = new CoopSessionModel();
        f = Guest(true, CoopScene.Level); f.Deployed = true; Run(m, f);
        f.Transport = CoopTransport.Failed; f.Error = "Connection dropped";
        T(Run(m, f) == CoopPhase.Off && m.LastError == "Connection dropped", "dropped mid-match = Off with reason");

        // Off without an error keeps the previous error text (for the screen that shows it) until a new session.
        T(Run(m, Solo()) == CoopPhase.Off && m.LastError == "Connection dropped", "Off keeps last error");

        // Describe
        m = new CoopSessionModel(); Run(m, Host(1));
        T(m.Describe() == "Lobby host peers 1", "describe: " + m.Describe());

        Console.WriteLine("CoopSession: " + (checks - fails) + "/" + checks + " passed");
        return fails == 0 ? 0 : 1;
    }
}
