// COOP-04c (Nick 11 Dec, plan decision 4): squads per human in co-op Spec Ops, adapter for CoopSquadModel.
// Host: once the Spec Ops team exists and the guest's soldier is in the level, a second Squad led by the guest's
// soldier takes the guest's share of the AI teammates; its RavenM ids go to lobby data "coop_gsquad". The guest's
// orders arrive in its member data "coop_order" and are applied to that squad with the game's own Squad methods.
// Guest: its local player squad holds exactly the ids in "coop_gsquad" (never the host, never the host's AI) and
// each order given through the game's squad order functions is also sent to the host. Bots stay host-run.
using System.Collections.Generic;
using HarmonyLib;
using RavenM.DevSession;
using UnityEngine;

namespace RavenM.Coop
{
    public static class CoopSquads
    {
        public const string SquadKey = "coop_gsquad", OrderKey = "coop_order", CallsignKey = "coop_callsign";

        // ---------- host ----------
        static Squad guestSquad; static Actor guestLeader; static SpecOpsMode splitIn;
        static int lastOrderSeq; static string published = "";
        // ---------- guest ----------
        static int orderSeq; static object sentRule;

        internal static Squad GuestSquad { get { return guestSquad; } }
        internal static bool InCoopSpecOps { get { return InCoopMatch && GameModeBase.activeGameMode is SpecOpsMode; } }

        // COOP-04c step 2: squads per human in every mode (Battle etc.): the guest recruits host bots by calling them.
        internal static bool InCoopMatch
        {
            get
            {
                if (!DevLobby.Active || IngameNetManager.instance == null) return false;
                var p = CoopSession.Model.Phase;
                return (p == CoopPhase.Deploying || p == CoopPhase.Playing) && GameModeBase.activeGameMode != null;
            }
        }

        static int IdOf(Actor a) { var g = a != null ? a.GetComponent<GuidComponent>() : null; return g != null ? g.guid : -1; }

        static Actor GuestActor()
        {
            var h = CoopApi.HumanActors;
            return h.Length > 0 ? h[0] : null;
        }

        // The guest squad's members as the host sees them (AI only).
        public static Actor[] GuestSquadMembers
        {
            get
            {
                var l = new List<Actor>();
                if (DevLobby.Active && DevLobby.Store.IsHost)
                {
                    if (guestSquad != null) foreach (var c in guestSquad.members) if (c != null && c.actor != null && c.actor != guestLeader) l.Add(c.actor);
                }
                else if (DevLobby.Active && IngameNetManager.instance != null)
                {
                    foreach (var id in CoopSquadModel.DecodeIds(DevLobby.Store.Get(SquadKey)))
                    { Actor a; if (IngameNetManager.instance.ClientActors.TryGetValue(id, out a) && a != null) l.Add(a); }
                }
                return l.ToArray();
            }
        }

        public static string PeerCallsign { get { return DevLobby.Active && DevLobby.Store.OtherPresent ? DevLobby.Store.GetMember(DevLobby.Store.OtherId, CallsignKey) : ""; } }
        public static void SetCallsign(string cs)
        {
            if (!DevLobby.Active || DevLobby.Store.GetMember(DevLobby.Store.SelfId, CallsignKey) == (cs ?? "")) return;
            try { Steamworks.SteamMatchmaking.SetLobbyMemberData(DevLobby.LobbyId, CallsignKey, cs ?? ""); } catch { }
        }

        public static void Tick()
        {
            if (!InCoopMatch) { if (guestSquad != null || splitIn != null || published != "") ResetLevel(); return; }
            if (DevLobby.Store.IsHost) HostTick(); else GuestTick();
        }

        static void ResetLevel()
        {
            guestSquad = null; guestLeader = null; splitIn = null; lastOrderSeq = 0; sentRule = null;
            if (DevLobby.Active && DevLobby.Store.IsHost && published != "")
                try { Steamworks.SteamMatchmaking.SetLobbyData(DevLobby.LobbyId, SquadKey, ""); } catch { }
            published = "";
        }

        // ---------- host ----------
        static void HostTick()
        {
            var so = GameModeBase.activeGameMode as SpecOpsMode;
            var mine = FpsActorController.instance != null ? FpsActorController.instance.playerSquad : null;
            var guest = GuestActor();

            // The guest left: their AI rejoin the host's squad.
            if (guestSquad != null && (guest == null || guest != guestLeader))
            {
                Plugin.logger.LogInfo("[Coop] guest squad dissolved (guest " + (guest == null ? "left" : "changed") + ")");
                if (mine != null) foreach (var c in new List<ActorController>(guestSquad.members)) if (c != null && c.actor != guestLeader && c.actor != null && !c.actor.dead) c.ChangeToSquad(mine);
                guestSquad = null; guestLeader = null;
            }

            // Spec Ops: split once per mission, when the team exists and the guest is in the level.
            if (so != null && splitIn != so && so.attackerSquad != null && so.attackerActors != null && mine != null && guest != null && !guest.dead)
            {
                splitIn = so;
                var ai = new List<Actor>();
                foreach (var a in so.attackerActors) if (a != null && a.aiControlled && !a.dead && mine.members.Contains(a.controller)) ai.Add(a);
                int share = CoopSquadModel.GuestShare(ai.Count, true);
                if (share > 0)
                {
                    MakeGuestSquad(guest, mine);
                    for (int i = ai.Count - share; i < ai.Count; i++) ai[i].controller.ChangeToSquad(guestSquad);
                    Plugin.logger.LogInfo("[Coop] squads split: host " + (ai.Count - share) + " AI, guest " + share + " AI");
                }
            }

            // Publish the guest squad (alive AI members) when it changes.
            var ids = new List<int>();
            if (guestSquad != null) foreach (var c in guestSquad.members) if (c != null && c.actor != null && c.actor != guestLeader && !c.actor.dead) ids.Add(IdOf(c.actor));
            string enc = CoopSquadModel.EncodeIds(ids);
            if (enc != published)
            {
                published = enc;
                try { Steamworks.SteamMatchmaking.SetLobbyData(DevLobby.LobbyId, SquadKey, enc); } catch { }
            }

            // The guest's orders.
            if (!DevLobby.Store.OtherPresent) return;
            SquadOrderMsg m;
            if (!SquadOrderMsg.TryDecode(DevLobby.Store.GetMember(DevLobby.Store.OtherId, OrderKey), out m) || !CoopSquadModel.IsNew(lastOrderSeq, m)) return;
            lastOrderSeq = m.Seq;
            if (guestSquad == null && m.Kind != SquadOrderKind.Recruit) return;
            Apply(m);
        }

        static void MakeGuestSquad(Actor guest, Squad like)
        {
            guestSquad = new Squad(new List<Actor> { guest }, null, null, null, 0f);
            guestLeader = guest;
            if (like != null)
            {
                guestSquad.engagementRule = like.engagementRule;
                guestSquad.followersInvisibleToUnalertedSquads = like.followersInvisibleToUnalertedSquads;
            }
        }

        // Battle recruiting: the soldier the guest called joins the guest's squad (made on the first recruit).
        static void Recruit(int id)
        {
            Actor a;
            var guest = GuestActor();
            var mine = FpsActorController.instance != null ? FpsActorController.instance.playerSquad : null;
            if (guest == null || guest.dead) { Plugin.logger.LogInfo("[Coop] guest recruit " + id + ": guest not in the level"); return; }
            if (!IngameNetManager.instance.ClientActors.TryGetValue(id, out a) || a == null) { Plugin.logger.LogInfo("[Coop] guest recruit " + id + ": unknown soldier"); return; }
            if (a.dead || !a.aiControlled || a.team != guest.team || a.controller == null) { Plugin.logger.LogInfo("[Coop] guest recruit " + a.name + ": not a living friendly bot"); return; }
            if (mine != null && mine.members.Contains(a.controller)) { Plugin.logger.LogInfo("[Coop] guest recruit " + a.name + ": already in the host's squad"); return; }
            if (guestSquad == null || guestLeader != guest) MakeGuestSquad(guest, null);
            if (guestSquad.members.Contains(a.controller)) return;
            a.controller.ChangeToSquad(guestSquad);
            Plugin.logger.LogInfo("[Coop] guest recruited " + a.name + " (" + (guestSquad.members.Count - 1) + " AI)");
        }

        static void Apply(SquadOrderMsg m)
        {
            if (m.Kind == SquadOrderKind.Recruit) { try { Recruit(m.Vehicle); } catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] guest recruit failed: " + e.Message); } return; }
            Vehicle v = null;
            if (CoopSquadModel.NeedsVehicle(m.Kind))
            {
                if (!IngameNetManager.instance.ClientVehicles.TryGetValue(m.Vehicle, out v) || v == null) { Plugin.logger.LogInfo("[Coop] guest order " + m.Kind + ": vehicle " + m.Vehicle + " unknown"); return; }
            }
            var sq = guestSquad;
            try
            {
                switch (m.Kind)
                {
                    case SquadOrderKind.Follow: sq.Regroup(); break;
                    case SquadOrderKind.Move: sq.Ungroup(); sq.PlayerOrderMoveTo(new Vector3(m.X, m.Y, m.Z)); break;
                    case SquadOrderKind.Enter: sq.PlayerOrderEnterVehicle(v); break;
                    case SquadOrderKind.Commandeer:
                        if (v.claimingSquad != null && v.claimingSquad != sq) sq.PlayerSquadTakeOverSquadVehicle(v); else sq.PlayerOrderEnterVehicle(v);
                        break;
                    case SquadOrderKind.Exit: sq.PlayerOrderExitVehicle(v); break;
                    case SquadOrderKind.HoldFire: sq.engagementRule = Squad.EngagementRule.HoldFire; break;
                    case SquadOrderKind.FireAtWill: sq.engagementRule = Squad.EngagementRule.FireAtWill; break;
                }
                Plugin.logger.LogInfo("[Coop] guest order " + m.Seq + " " + m.Kind + " applied");
            }
            catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] guest order " + m.Kind + " failed: " + e.Message); }
        }

        // ---------- guest ----------
        static void GuestTick()
        {
            var ctrl = FpsActorController.instance;
            var sq = ctrl != null ? ctrl.playerSquad : null;
            if (sq == null) return;
            // Membership: me + the AI the host gave me. Nobody else (not the host, not the host's AI).
            var want = new HashSet<ActorController>();
            foreach (var a in GuestSquadMembers) if (!a.dead && a.controller != null) want.Add(a.controller);
            foreach (var c in new List<ActorController>(sq.members))
                if (c != null && c != ctrl && !want.Contains(c)) sq.DropMember(c);
            foreach (var c in want) if (!sq.members.Contains(c)) sq.AddMember(c);

            // Hold fire is a field the squad wheel sets directly: send it when it changes.
            var rule = (object)sq.engagementRule;
            if (sentRule == null) sentRule = rule;
            else if (!Equals(rule, sentRule)) { sentRule = rule; SendOrder(Equals(rule, Squad.EngagementRule.HoldFire) ? SquadOrderKind.HoldFire : SquadOrderKind.FireAtWill, Vector3.zero, null); }
        }

        internal static void SendOrder(SquadOrderKind k, Vector3 p, Vehicle v) { SendOrder(k, p, v, -1); }

        internal static void SendOrder(SquadOrderKind k, Vector3 p, Vehicle v, int actorId)
        {
            if (!InCoopMatch || DevLobby.Store.IsHost) return;
            var m = new SquadOrderMsg { Seq = ++orderSeq, Kind = k, X = p.x, Y = p.y, Z = p.z, Vehicle = -1 };
            if (v != null) { var g = v.GetComponent<GuidComponent>(); if (g == null) return; m.Vehicle = g.guid; }
            if (actorId >= 0) m.Vehicle = actorId;
            try { Steamworks.SteamMatchmaking.SetLobbyMemberData(DevLobby.LobbyId, OrderKey, m.Encode()); }
            catch (System.Exception e) { Plugin.logger.LogWarning("[Coop] squad order not sent: " + e.Message); return; }
            Plugin.logger.LogInfo("[Coop] squad order sent: " + m.Encode());
        }

        // Guest: the game's "call to squad" only takes its own AI, and every bot here is the host's. Pick the friendly
        // bot the guest aims at (same rule as the game) and ask the host. Returns false = nobody aimed at.
        internal static bool GuestCallToSquad()
        {
            if (!InCoopMatch || DevLobby.Store.IsHost) return false;
            var ctrl = FpsActorController.instance;
            var cam = GameManager.GetMainCamera();
            if (ctrl == null || ctrl.actor == null || cam == null) return false;
            Vector3 o = cam.transform.position, f = cam.transform.forward;
            Actor best = null; float bestScore = float.MaxValue;
            var mine = new HashSet<Actor>(GuestSquadMembers);
            foreach (var kv in IngameNetManager.instance.ClientActors)
            {
                var a = kv.Value;
                if (a == null || a.dead || a == ctrl.actor || a.team != ctrl.actor.team || mine.Contains(a) || CoopApi.IsHuman(a)) continue;
                Vector3 c = a.CenterPosition();
                float along = Vector3.Dot(c - o, f);
                float off = Vector3.Distance(o + f * along, c);
                if (!CoopSquadModel.RecruitCandidate(along, off)) continue;
                float sc = CoopSquadModel.RecruitScore(along, off);
                if (sc >= bestScore) continue;
                if (Physics.Linecast(o, c, 1)) continue;   // same check as the game (default layer)
                best = a; bestScore = sc;
            }
            if (best == null) return false;
            var g = best.GetComponent<GuidComponent>();
            if (g == null) return false;
            SendOrder(SquadOrderKind.Recruit, best.Position(), null, g.guid);
            return true;
        }

        // A session ending or a new level: forget everything (CoopSession phase change).
        public static void Reset() { ResetLevel(); orderSeq = 0; }
    }

    [HarmonyPatch(typeof(FpsActorController), "CallToSquad")]
    static class CoopCallToSquadPatch
    {
        static bool Prefix(ref bool __result)
        {
            if (!CoopSquads.GuestCallToSquad()) return true;
            __result = true;
            return false;
        }
    }

    // Guest: every way the game gives a squad order ends in one of these (keys, squad wheel, maps).
    [HarmonyPatch]
    static class CoopSquadOrderPatches
    {
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderRegroup)), HarmonyPostfix]
        static void Regroup() { CoopSquads.SendOrder(SquadOrderKind.Follow, Vector3.zero, null); }
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderGoto)), HarmonyPostfix]
        static void Goto(Vector3 point) { CoopSquads.SendOrder(SquadOrderKind.Move, point, null); }
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderAttack)), HarmonyPostfix]
        static void Attack(SpawnPoint point) { if (point != null) CoopSquads.SendOrder(SquadOrderKind.Move, point.transform.position, null); }
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderDefend)), HarmonyPostfix]
        static void Defend(SpawnPoint point) { if (point != null) CoopSquads.SendOrder(SquadOrderKind.Move, point.transform.position, null); }
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderEnterVehicle)), HarmonyPostfix]
        static void Enter(Vehicle vehicle) { if (vehicle != null) CoopSquads.SendOrder(SquadOrderKind.Enter, vehicle.transform.position, vehicle); }
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderCommandeerVehicle)), HarmonyPostfix]
        static void Commandeer(Vehicle vehicle) { if (vehicle != null) CoopSquads.SendOrder(SquadOrderKind.Commandeer, vehicle.transform.position, vehicle); }
        [HarmonyPatch(typeof(FpsActorController), nameof(FpsActorController.SquadOrderExitVehicle)), HarmonyPostfix]
        static void Exit(Vehicle vehicle) { if (vehicle != null) CoopSquads.SendOrder(SquadOrderKind.Exit, vehicle.transform.position, vehicle); }
    }
}
