// Gate C: host-validated hits (approved by Nick 9 Dec). A guest no longer applies its own hits on actors it does not
// own. It reports them (HitRequest); the host checks them (HitCheckModel), applies accepted ones to its copy and
// RavenM's Damage/Death packets carry the result to everyone, the shooter included. Hits on the guest's own actors,
// the host's own shots and bots' shots are unchanged (the shooter's copy is the host's, or the target's owner's).
// Vehicles and destructibles keep RavenM's shooter-reported model for now (Gate E).
using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using HarmonyLib;
using Steamworks;
using UnityEngine;

namespace RavenM.Combat
{
    public static class HitAuthority
    {
        public static bool ApplyingRemote;   // applying a packet from the network: never re-report or re-send it
        public static bool HostApplying;     // host applying an accepted guest hit: RavenM's patches send the result
        public static readonly HitChecker Checker = new HitChecker();
        static int nextHitId;
        static float lastRejectLog;
        public static int Requested;

        static IngameNetManager Net { get { return IngameNetManager.instance; } }
        public static bool Enabled { get { return Settings.hostValidatedHits == null || Settings.hostValidatedHits.Value; } }

        static int IdOf(Actor a)
        {
            if (a == null) return -1;
            var g = a.GetComponent<GuidComponent>();
            return g == null ? -1 : g.guid;
        }

        // Guest: is this hit one to report instead of apply?
        public static bool ShouldRequest(Actor target, DamageInfo info)
        {
            var n = Net;
            if (n == null || !n.IsClient || n.IsHost || ApplyingRemote || !Enabled) return false;
            int src = IdOf(info.sourceActor), tgt = IdOf(target);
            return src != -1 && tgt != -1 && n.OwnedActors.Contains(src) && !n.OwnedActors.Contains(tgt);
        }

        public static void Request(Actor target, DamageInfo info)
        {
            var p = new DamagePacket
            {
                Type = info.type, HealthDamage = info.healthDamage, BalanceDamage = info.balanceDamage,
                IsSplashDamage = info.isSplashDamage, IsPiercing = info.isPiercing, IsCriticalHit = info.isCriticalHit,
                Point = info.point, Direction = info.direction, ImpactForce = info.impactForce,
                SourceActor = IdOf(info.sourceActor), Target = IdOf(target), Silent = false,
            };
            using (var ms = new MemoryStream())
            {
                using (var w = new ProtocolWriter(ms)) { w.Write(++nextHitId); w.Write(p); }
                Net.SendPacketToServer(ms.ToArray(), PacketType.HitRequest, Constants.k_nSteamNetworkingSend_Reliable);
            }
            Requested++;
        }

        public static void ResetMatch() { Checker.Reset(); nextHitId = 0; Requested = 0; }

        public static string Summary() { return Checker.Summary() + " requested " + Requested; }

        // Host relay: returns true when the message was a HitRequest (handled here, never relayed).
        public static bool HostIntercept(SteamNetworkingMessage_t msg)
        {
            // The packet type is a VarInt (ProtocolWriter): one byte for types below 128 (run 2 read 4 bytes here, so no
            // hit request was ever recognised and they were relayed to everyone and ignored).
            if (msg.m_cbSize < 1 || Marshal.ReadByte(msg.m_pData) != (byte)PacketType.HitRequest) return false;
            try
            {
                var data = new byte[msg.m_cbSize];
                Marshal.Copy(msg.m_pData, data, 0, msg.m_cbSize);
                Packet packet;
                using (var ms = new MemoryStream(data)) using (var r = new ProtocolReader(ms)) packet = r.ReadPacket();
                int hitId; DamagePacket d;
                using (var cs = new MemoryStream(packet.data)) using (var ds = new DeflateStream(cs, CompressionMode.Decompress)) using (var r = new ProtocolReader(ds))
                { hitId = r.ReadInt32(); d = r.ReadDamagePacket(); }
                Judge(msg.m_conn, hitId, d);
            }
            catch (Exception e) { Plugin.logger.LogWarning("[Hits] bad hit request: " + e.Message); }
            return true;
        }

        static void Judge(HSteamNetConnection conn, int hitId, DamagePacket d)
        {
            var n = Net;
            Actor source, target;
            n.ClientActors.TryGetValue(d.SourceActor, out source);
            n.ClientActors.TryGetValue(d.Target, out target);
            Guid sender;
            System.Collections.Generic.List<int> owned;
            bool ownedBySender = n.ConnectionGuidMap.TryGetValue(conn, out sender) && n.GuidActorOwnership.TryGetValue(sender, out owned) && owned.Contains(d.SourceActor);

            var f = new HitFacts
            {
                HitId = hitId, SourceId = d.SourceActor,
                SourceKnown = source != null, SourceOwnedBySender = ownedBySender,
                TargetKnown = target != null, TargetDead = target != null && target.dead,
                ShooterToTarget = source != null && target != null ? Vector3.Distance(source.Position(), target.Position()) : float.NaN,
                PointToTarget = target != null ? Vector3.Distance(d.Point, target.Position()) : float.NaN,
                HealthDamage = d.HealthDamage, Splash = d.IsSplashDamage, Now = Time.unscaledTime,
            };
            var v = Checker.Check(f);
            if (v != HitVerdict.Accept)
            {
                if (v != HitVerdict.TargetDead && Time.unscaledTime - lastRejectLog > 1f)
                {
                    lastRejectLog = Time.unscaledTime;
                    Plugin.logger.LogInfo("[Hits] rejected " + v + " source " + d.SourceActor + " target " + d.Target + " dist " + f.ShooterToTarget.ToString("0") + " off " + f.PointToTarget.ToString("0.0") + " dmg " + d.HealthDamage.ToString("0"));
                }
                return;
            }

            var info = new DamageInfo
            {
                type = d.Type, healthDamage = d.HealthDamage, balanceDamage = d.BalanceDamage, isSplashDamage = d.IsSplashDamage,
                isPiercing = d.IsPiercing, isCriticalHit = d.IsCriticalHit, point = d.Point, direction = d.Direction,
                impactForce = d.ImpactForce, sourceActor = source, sourceWeapon = null,
            };
            HostApplying = true;
            try { target.Damage(info); }
            finally { HostApplying = false; }
        }
    }

    // Guest: report instead of applying. __result stays true so the game still shows its hit feedback (the hit marker is
    // local feedback only; health and death come back from the host).
    [HarmonyPatch(typeof(Actor), nameof(Actor.Damage))]
    [HarmonyPriority(Priority.First)]
    public class GuestHitRequestPatch
    {
        static bool Prefix(Actor __instance, DamageInfo info, ref bool __result)
        {
            if (!HitAuthority.ShouldRequest(__instance, info)) return true;
            if (__instance.dead) { __result = false; return false; }
            HitAuthority.Request(__instance, info);
            __result = true;
            return false;
        }
    }

    // Guest: a kill of an actor it does not own only happens through the host.
    [HarmonyPatch(typeof(Actor), "Die")]
    [HarmonyPriority(Priority.First)]
    public class GuestNoRemoteKillPatch
    {
        static bool Prefix(Actor __instance, DamageInfo info)
        {
            return !HitAuthority.ShouldRequest(__instance, info);
        }
    }
}
