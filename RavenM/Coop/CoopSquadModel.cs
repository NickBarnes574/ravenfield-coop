// COOP-04c (Nick 11 Dec, plan decision 4): squads per human. Pure rules, no game or Steam types.
// The AI teammates setting is the session total, split between the humans: the guest leads floor(n/2) of the
// host's AI teammates, the host keeps the rest. The host runs every bot; the guest's orders travel as text in the
// guest's lobby member data ("seq|kind|x|y|z|vehicle") and the host applies them to the guest's squad only.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace RavenM.Coop
{
    public enum SquadOrderKind { Follow, Move, Enter, Commandeer, Exit, HoldFire, FireAtWill, Recruit }

    public struct SquadOrderMsg
    {
        public int Seq;
        public SquadOrderKind Kind;
        public float X, Y, Z;
        public int Vehicle;      // RavenM vehicle id (Recruit: the soldier's actor id), -1 = none

        public string Encode()
        {
            var c = CultureInfo.InvariantCulture;
            return Seq.ToString(c) + "|" + Kind + "|" + X.ToString("0.##", c) + "|" + Y.ToString("0.##", c) + "|" + Z.ToString("0.##", c) + "|" + Vehicle.ToString(c);
        }

        public static bool TryDecode(string s, out SquadOrderMsg m)
        {
            m = new SquadOrderMsg { Vehicle = -1 };
            if (string.IsNullOrEmpty(s)) return false;
            var p = s.Split('|');
            if (p.Length != 6) return false;
            var c = CultureInfo.InvariantCulture;
            SquadOrderKind k;
            try { k = (SquadOrderKind)Enum.Parse(typeof(SquadOrderKind), p[1]); } catch { return false; }
            if (!Enum.IsDefined(typeof(SquadOrderKind), k)) return false;
            if (!int.TryParse(p[0], NumberStyles.Integer, c, out m.Seq)) return false;
            if (!float.TryParse(p[2], NumberStyles.Float, c, out m.X) || !float.TryParse(p[3], NumberStyles.Float, c, out m.Y) || !float.TryParse(p[4], NumberStyles.Float, c, out m.Z)) return false;
            if (!int.TryParse(p[5], NumberStyles.Integer, c, out m.Vehicle)) return false;
            m.Kind = k;
            return true;
        }
    }

    public static class CoopSquadModel
    {
        // How many of the host's AI teammates the guest leads (session total split; the host keeps the odd one).
        public static int GuestShare(int aiTeammates, bool guestPresent) { return guestPresent && aiTeammates > 1 ? aiTeammates / 2 : 0; }

        // Lobby data "coop_gsquad": the guest squad's RavenM actor ids.
        public static string EncodeIds(IList<int> ids) { return ids == null ? "" : string.Join(",", ids); }
        public static List<int> DecodeIds(string s)
        {
            var l = new List<int>();
            if (string.IsNullOrEmpty(s)) return l;
            foreach (var p in s.Split(','))
            {
                int v;
                if (int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && !l.Contains(v)) l.Add(v);
            }
            return l;
        }

        // Host: an order message is new when its sequence number moved on (a rejoining guest restarts at 1).
        public static bool IsNew(int lastApplied, SquadOrderMsg m) { return m.Seq != lastApplied && m.Seq > 0; }

        // Orders that need a vehicle are dropped without one.
        // Battle recruiting (COOP-04c step 2): the guest aims at a friendly bot and calls it, like the game's own
        // "call to squad": within 60 m, within 2 m of the aim line. along = distance along the aim line,
        // off = distance from it. Lower score = better pick (the game takes the nearest along the line).
        public const float RecruitRange = 60f, RecruitOff = 2f;
        public static bool RecruitCandidate(float along, float off) { return along > 0.5f && along <= RecruitRange && off <= RecruitOff; }
        public static float RecruitScore(float along, float off) { return along + off * 4f; }

        public static bool NeedsVehicle(SquadOrderKind k) { return k == SquadOrderKind.Enter || k == SquadOrderKind.Commandeer || k == SquadOrderKind.Exit; }
    }
}
