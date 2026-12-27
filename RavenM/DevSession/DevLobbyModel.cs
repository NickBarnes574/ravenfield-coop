// Gate B (Milestone 02, NET-03): the dev match lobby, pure (no Unity, no Steam) so it is unit-tested.
// RavenM runs its whole match setup through Steam lobby data: the host writes map, mode, armies and "started";
// each member writes "loaded", "ready" and "team"; the guest follows. For the IP dev session we keep that flow and
// only replace where the data lives: this store, synced over the dev session (DevLobby.cs shims SteamMatchmaking).
//
// Ids: both copies can run on ONE Steam account, so they have the same real SteamID. Each copy sees itself as its
// real id and the other copy as Other = real id with the lowest bit flipped. Lobby "owner" written by the host is
// rewritten on the guest to that Other id, so "the owner" never resolves to the guest itself.
// Two accounts (COOP-00): Other becomes the peer's real SteamID once the connection reports it.
using System.Collections.Generic;

namespace RavenM.DevSession
{
    public class DevLobbyStore
    {
        public bool IsHost;
        public ulong SelfId, OtherId;
        public bool OtherPresent;
        public string OtherName = "";
        readonly Dictionary<string, string> lobby = new Dictionary<string, string>();
        readonly Dictionary<string, string> self = new Dictionary<string, string>();
        readonly Dictionary<string, string> other = new Dictionary<string, string>();

        public static ulong OtherOf(ulong real) { return real ^ 1UL; }

        public void Reset(bool isHost, ulong selfId)
        {
            IsHost = isHost; SelfId = selfId; OtherId = OtherOf(selfId);
            OtherPresent = false; OtherName = "";
            lobby.Clear(); self.Clear(); other.Clear();
        }

        public ulong Owner { get { return IsHost ? SelfId : OtherId; } }
        public int MemberCount { get { return OtherPresent ? 2 : 1; } }

        // Host lists itself first, the guest lists the host first: index 0 is always the owner, like a Steam lobby.
        public ulong MemberAt(int index)
        {
            if (index < 0 || index >= MemberCount) return 0;
            if (!OtherPresent) return SelfId;
            return index == 0 ? Owner : (IsHost ? OtherId : SelfId);
        }

        public string Get(string key) { string v; return key != null && lobby.TryGetValue(key, out v) ? v : ""; }
        public int Count { get { return lobby.Count; } }
        public IEnumerable<KeyValuePair<string, string>> All { get { return lobby; } }
        public IEnumerable<KeyValuePair<string, string>> SelfAll { get { return self; } }

        // Host writes; returns whether the value changed (only changes are sent). The guest's own writes to lobby
        // data are ignored, as Steam ignores non-owners.
        public bool SetLocal(string key, string value)
        {
            if (!IsHost || key == null) return false;
            value = value ?? "";
            string old;
            if (lobby.TryGetValue(key, out old) && old == value) return false;
            lobby[key] = value;
            return true;
        }

        // Guest receives the host's lobby data.
        public void ReceiveLobby(string key, string value)
        {
            if (IsHost || key == null) return;
            if (key == "owner") value = OtherId.ToString();
            lobby[key] = value ?? "";
        }

        public string GetMember(ulong member, string key)
        {
            if (key == null) return "";
            string v;
            if (member == SelfId) return self.TryGetValue(key, out v) ? v : "";
            if (member == OtherId && OtherPresent) return other.TryGetValue(key, out v) ? v : "";
            return "";
        }

        public bool SetSelf(string key, string value)
        {
            if (key == null) return false;
            value = value ?? "";
            string old;
            if (self.TryGetValue(key, out old) && old == value) return false;
            self[key] = value;
            return true;
        }

        public void ReceiveMember(string key, string value)
        {
            if (key == null) return;
            OtherPresent = true;
            other[key] = value ?? "";
        }

        public void OtherJoined(string name) { OtherJoined(name, 0); }

        // COOP-00: on two Steam accounts the connection tells us the other copy's real SteamID; use it so chat,
        // "owner" and persona lookups name the real account. The same account (or no Steam identity) keeps Other.
        public void OtherJoined(string name, ulong realOther)
        {
            OtherPresent = true; OtherName = name ?? "";
            if (realOther != 0 && realOther != SelfId) OtherId = realOther;
        }
        public bool OtherIsRealAccount { get { return OtherId != OtherOf(SelfId); } }
        public void OtherLeft() { OtherPresent = false; other.Clear(); }
    }
}
