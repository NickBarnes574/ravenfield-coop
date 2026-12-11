// COOP-01a (Milestone 03): one co-op session state machine. Pure (no Unity, no Steam) so it can be tested.
// The adapter (CoopSession.cs) reads facts from the dev transport, the lobby shim and the game every frame and
// feeds them to Step(); Reloaded reads the resulting phase through CoopApi. Solo play never leaves Off.
using System;

namespace RavenM.Coop
{
    public enum CoopPhase { Off, Hosting, Connecting, Lobby, Checking, Loading, Deploying, Playing, Results, Returning, Closing }
    public enum CoopRole { None, Host, Guest }
    public enum CoopTransport { Off, Hosting, Connecting, Connected, Failed }
    public enum CoopScene { Menu, Loading, Level }

    // What the adapter saw this frame.
    public struct CoopFacts
    {
        public CoopTransport Transport;
        public bool IsHost;
        public int Peers;            // other players connected (host side); 1 for a connected guest
        public bool LobbyActive;     // the match lobby is open (guest: joined after the content check)
        public CoopScene Scene;
        public bool Deployed;        // the local player has spawned at least once in this level
        public bool GameOver;
        public bool ReturningToMenu; // someone called ReturnToMenu and the menu hasn't loaded yet
        public bool Leaving;         // the local player asked to leave or close
        public string Error;         // transport's last error (used when Failed)
    }

    public class CoopSessionModel
    {
        public CoopPhase Phase { get; private set; }
        public CoopRole Role { get; private set; }
        public string LastError { get; private set; }
        public int Peers { get; private set; }

        public CoopSessionModel() { Phase = CoopPhase.Off; Role = CoopRole.None; LastError = ""; }

        public static bool InMatch(CoopPhase p)
        {
            return p == CoopPhase.Loading || p == CoopPhase.Deploying || p == CoopPhase.Playing || p == CoopPhase.Results || p == CoopPhase.Returning;
        }

        // Returns true when the phase changed.
        public bool Step(CoopFacts f)
        {
            var before = Phase;
            Phase = Next(Phase, f);
            if (Phase == CoopPhase.Off)
            {
                if (f.Transport == CoopTransport.Failed && !string.IsNullOrEmpty(f.Error)) LastError = f.Error;
                Role = CoopRole.None; Peers = 0;
            }
            else
            {
                Role = f.IsHost ? CoopRole.Host : CoopRole.Guest;
                Peers = f.Peers;
                if (before == CoopPhase.Off) LastError = "";
            }
            return Phase != before;
        }

        static CoopPhase Next(CoopPhase cur, CoopFacts f)
        {
            if (f.Transport == CoopTransport.Off || f.Transport == CoopTransport.Failed) return CoopPhase.Off;
            if (f.Leaving) return CoopPhase.Closing;
            if (cur == CoopPhase.Closing) return CoopPhase.Closing;   // stays until the transport is Off

            if (f.Transport == CoopTransport.Connecting) return CoopPhase.Connecting;

            bool host = f.IsHost;
            // Guest: connected but not (yet) in the lobby = the content check is running (or refused, then Off).
            if (!host && f.Transport == CoopTransport.Connected && !f.LobbyActive && f.Scene == CoopScene.Menu && !InMatch(cur)) return CoopPhase.Checking;

            if (f.ReturningToMenu && (InMatch(cur) || f.Scene != CoopScene.Menu)) return CoopPhase.Returning;

            switch (f.Scene)
            {
                case CoopScene.Loading:
                    return CoopPhase.Loading;
                case CoopScene.Level:
                    if (f.GameOver) return CoopPhase.Results;
                    if (f.Deployed) return CoopPhase.Playing;
                    return cur == CoopPhase.Playing ? CoopPhase.Playing : CoopPhase.Deploying;
                default:   // menu
                    if (host && f.Transport == CoopTransport.Hosting && f.Peers == 0) return CoopPhase.Hosting;
                    return CoopPhase.Lobby;
            }
        }

        public string Describe()
        {
            return Phase + (Role == CoopRole.None ? "" : " " + Role.ToString().ToLowerInvariant()) + (Peers > 0 ? " peers " + Peers : "")
                + (string.IsNullOrEmpty(LastError) ? "" : " (last error: " + LastError + ")");
        }
    }
}
