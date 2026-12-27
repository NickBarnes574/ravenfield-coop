// Internet co-op through Steam (27 Dec): which Steam friends host a co-op session now. The host marks itself with a Steam
// rich presence value; Steam shares it with friends who run the same game. Nothing is sent when nobody hosts.
using System;
using System.Collections.Generic;
using Steamworks;

namespace RavenM.DevSession
{
    public static class SteamFriendsList
    {
        const string Key = "rl_coop_host";

        public static void Announce(bool hosting)
        {
            try { SteamFriends.SetRichPresence(Key, hosting ? "1" : ""); }
            catch (Exception e) { Plugin.logger.LogWarning("[DevSession] Steam presence not set: " + e.Message); }
        }

        public static bool IsFriend(ulong id)
        {
            try { return SteamFriends.HasFriend(new CSteamID(id), EFriendFlags.k_EFriendFlagImmediate); }
            catch { return false; }
        }

        // "address|name" for each friend who hosts now.
        public static string[] Hosting()
        {
            var list = new List<string>();
            try
            {
                int n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                for (int i = 0; i < n; i++)
                {
                    var id = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                    if (SteamFriends.GetFriendRichPresence(id, Key) != "1") continue;
                    list.Add(SteamRoute.Address(id.m_SteamID) + "|" + SteamFriends.GetFriendPersonaName(id));
                }
            }
            catch (Exception e) { if (!told) { told = true; Plugin.logger.LogWarning("[DevSession] Steam friends not read: " + e.Message); } }
            return list.ToArray();
        }
        static bool told;
    }
}
