// COOP-04c radio (Nick 11 Dec): "if player 1 encounters a patrol, comms notifies player 1; if player 2 encounters a
// vehicle, comms notifies player 2". Adapter for CoopRadioModel, host only, co-op Spec Ops only.
// The host runs every radio routine (the guest skips them). Each routine now runs wrapped so the audience is known
// whenever it prints: All = shown on the host and sent to the guest, Host = host only, Guest = sent only (the host
// keeps a second dialog slot so a guest line never cuts the host's line). The text goes out RAW (this prefix runs
// first) so the guest's Reloaded writes it with the guest's own callsign.
// The game only checks its squad (attackerSquad) for "spotted defenders" / "taking fire"; the guest's squad gets the
// same check in a second pass with the guest as audience. The guest's soldier alone (no AI) isn't checked: the game
// has no such check for its own player either.
using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Ravenfield.SpecOps;
using RavenM.DevSession;
using UnityEngine;

namespace RavenM.Coop
{
    public static class CoopRadio
    {
        static readonly FieldInfo specOpsF = AccessTools.Field(typeof(SpecOpsDialog), "specOps");
        static readonly FieldInfo currentF = AccessTools.Field(typeof(SpecOpsDialog), "currentDialog");
        static readonly FieldInfo muteF = AccessTools.Field(typeof(SpecOpsDialog), "muteAllDialog");
        static readonly FieldInfo firedF = AccessTools.Field(typeof(SpecOpsDialog), "reportedTakingFire");
        static readonly MethodInfo updateM = AccessTools.Method(typeof(SpecOpsDialog), "Update");

        // Audience of the routine step running right now (null = not inside a routine: everyone).
        internal static RadioAudience? Current;
        static RadioAudience? forced;            // set during the game's squad checks
        static RadioAudience hostSlot = RadioAudience.All;
        static Coroutine guestDialog;
        static AudienceRoutine hostRun, guestRun;   // what each slot is playing (Done once finished)
        static readonly System.Collections.Generic.Dictionary<string, float> lastRelay = new System.Collections.Generic.Dictionary<string, float>();
        public static bool RelaysEnabled;
        static float lastAnyRelay = -1f;
        static bool guestPass, guestFired;
        static SpecOpsDialog seen;

        public static bool Active
        {
            get { return CoopSquads.InCoopSpecOps && DevLobby.Store.IsHost; }
        }

        public static RadioAudience Now { get { return Current ?? RadioAudience.All; } }

        // ---------- routine start (the 4 PlayDialog overloads) ----------
        public static bool HostPlay(SpecOpsDialog d, Delegate routine, object target, bool targeted)
        {
            if (!Active || d == null || routine == null) return true;
            try
            {
                if (!ReferenceEquals(seen, d)) { seen = d; guestDialog = null; guestFired = false; hostSlot = RadioAudience.All; hostRun = guestRun = null; lastRelay.Clear(); lastAnyRelay = -1f; }
                if ((bool)muteF.GetValue(d)) return false;
                if (targeted && GameManager.instance != null && !GameManager.instance.gameModeUIEnabled) return false;
                var mode = specOpsF.GetValue(d) as MonoBehaviour;
                if (mode == null) return true;

                string name = routine.Method.Name;
                float hs = -1f, gs = -1f;
                RadioAudience aud;
                if (forced.HasValue) aud = forced.Value;
                else
                {
                    var route = CoopRadioModel.RouteOf(name);
                    Vector3 at;
                    if (route == RadioRoute.Nearest && TargetPos(target, out at)) { hs = HostSqr(at); gs = GuestSqr(at); }
                    aud = CoopRadioModel.Decide(route == RadioRoute.Nearest && hs < 0f && gs < 0f ? RadioRoute.All : route, hs, gs);
                }

                var inner = (IEnumerator)(target == null ? routine.DynamicInvoke() : routine.DynamicInvoke(target));
                var wrapped = new AudienceRoutine(inner, aud);
                if (RelaysEnabled && CoopRadioModel.Relays(name, aud)) wrapped.RelayOf = name;
                StartIn(d, mode, wrapped, aud);
                Plugin.logger.LogInfo("[CoopRadio] " + name + " -> " + aud
                    + (hs >= 0f || gs >= 0f ? " (host " + Dist(hs) + ", guest " + Dist(gs) + ")" : "") + (forced.HasValue ? " (squad check)" : ""));
                return false;
            }
            catch (Exception e)
            {
                Plugin.logger.LogWarning("[CoopRadio] routing failed, game's own dialog: " + e.Message);
                return true;
            }
        }

        static void StartIn(SpecOpsDialog d, MonoBehaviour mode, AudienceRoutine wrapped, RadioAudience aud)
        {
            if (aud == RadioAudience.Guest)
            {
                if (guestDialog != null) mode.StopCoroutine(guestDialog);
                guestRun = wrapped;
                guestDialog = mode.StartCoroutine(wrapped);
            }
            else
            {
                var cur = currentF.GetValue(d) as Coroutine;
                if (cur != null) mode.StopCoroutine(cur);
                // An interrupted everyone-line would stay on the guest's screen: clear it there.
                if (cur != null && hostSlot == RadioAudience.All && aud == RadioAudience.Host) SendDialog(true, "", "", "");
                if (aud == RadioAudience.All && guestDialog != null) { mode.StopCoroutine(guestDialog); guestDialog = null; guestRun = null; }
                hostSlot = aud;
                hostRun = wrapped;
                currentF.SetValue(d, mode.StartCoroutine(wrapped));
            }
        }

        // ---------- squad radioman relays ----------
        // Called when a routine heard by one player finishes: the other player's squad gets it relayed.
        static void QueueRelay(string routine, RadioAudience heardBy)
        {
            try
            {
                var d = seen; var mode = d != null ? specOpsF.GetValue(d) as MonoBehaviour : null;
                if (mode == null || !Active || !DevLobby.Store.OtherPresent) return;
                float last; if (!lastRelay.TryGetValue(routine, out last)) last = -1f;
                if (!CoopRadioModel.RelayDue(Time.time, last, lastAnyRelay)) return;
                lastRelay[routine] = Time.time; lastAnyRelay = Time.time;
                mode.StartCoroutine(RelayRoutine(d, mode, routine, heardBy, CoopRadioModel.Other(heardBy)));
            }
            catch (Exception e) { Plugin.logger.LogWarning("[CoopRadio] relay not queued: " + e.Message); }
        }

        static IEnumerator RelayRoutine(SpecOpsDialog d, MonoBehaviour mode, string routine, RadioAudience from, RadioAudience to)
        {
            yield return new WaitForSeconds(CoopRadioModel.RelayDelay);
            float waited = 0f;
            while (SlotBusy(to))
            {
                if (waited >= CoopRadioModel.RelayWaitMax) { Plugin.logger.LogInfo("[CoopRadio] relay " + routine + " dropped (" + to + " busy)"); yield break; }
                waited += 0.25f;
                yield return new WaitForSeconds(0.25f);
            }
            if (!Active || !ReferenceEquals(seen, d)) yield break;
            Actor speaker = Radioman(from), listener = Radioman(to);
            if (speaker == null || listener == null) yield break;
            string text = CoopRadioModel.RelayText(routine, listener.name);
            Plugin.logger.LogInfo("[CoopRadio] relay " + routine + ": " + speaker.name + " -> " + listener.name + " (" + to + ")");
            StartIn(d, mode, new AudienceRoutine(RelayLine(speaker, listener, text), to), to);
        }

        static string Pose(Actor a) { return a.team == 1 ? "p gruntred" : "p grunt"; }

        // Relay, then the listener's radioman acknowledges (Nick 11 Dec).
        static IEnumerator RelayLine(Actor speaker, Actor listener, string text)
        {
            IngameDialog.PrintActorText(Pose(speaker), text, speaker.name);
            yield return new WaitForSeconds(CoopRadioModel.RelayHold);
            IngameDialog.Hide();
            yield return new WaitForSeconds(CoopRadioModel.AckGap);
            if (listener != null && !listener.dead)
            {
                IngameDialog.PrintActorText(Pose(listener), CoopRadioModel.AckText(speaker.name), listener.name);
                yield return new WaitForSeconds(CoopRadioModel.AckHold);
                IngameDialog.Hide();
            }
        }

        static bool SlotBusy(RadioAudience a)
        {
            var r = a == RadioAudience.Guest ? guestRun : hostRun;
            return r != null && !r.Done;
        }

        // The side's radioman: its first living squad AI, else the player.
        static Actor Radioman(RadioAudience side)
        {
            if (side == RadioAudience.Guest)
            {
                foreach (var a in CoopSquads.GuestSquadMembers) if (a != null && !a.dead) return a;
                var h = CoopApi.HumanActors;
                return h.Length > 0 ? h[0] : null;
            }
            var mode = GameModeBase.activeGameMode as SpecOpsMode;
            var me = ActorManager.instance != null ? ActorManager.instance.player : null;
            if (mode != null && mode.attackerSquad != null)
                foreach (var c in mode.attackerSquad.members)
                    if (c != null && c.actor != null && c.actor != me && !c.actor.dead && c.actor.aiControlled) return c.actor;
            return me;
        }

        static string Dist(float sqr) { return sqr < 0f ? "-" : Mathf.RoundToInt(Mathf.Sqrt(sqr)) + " m"; }

        static bool TargetPos(object target, out Vector3 at)
        {
            at = Vector3.zero;
            var sp = target as SpawnPoint;
            if (sp != null) { at = sp.transform.position; return true; }
            var v = target as Vehicle;
            if (v != null) { at = v.transform.position; return true; }
            var p = target as SpecOpsPatrol;
            if (p != null && p.squad != null)
            {
                foreach (var c in p.squad.members)
                    if (c != null && c.actor != null && !c.actor.dead) { at = c.actor.Position(); return true; }
            }
            return false;
        }

        static float Near(Vector3 at, Actor a, float best)
        {
            if (a == null || a.dead) return best;
            float s = (a.Position() - at).sqrMagnitude;
            return best < 0f || s < best ? s : best;
        }

        static float HostSqr(Vector3 at)
        {
            float best = -1f;
            if (ActorManager.instance != null) best = Near(at, ActorManager.instance.player, best);
            var mode = GameModeBase.activeGameMode as SpecOpsMode;
            if (mode != null && mode.attackerSquad != null)
                foreach (var c in mode.attackerSquad.members) if (c != null) best = Near(at, c.actor, best);
            return best;
        }

        static float GuestSqr(Vector3 at)
        {
            float best = -1f;
            var h = CoopApi.HumanActors;
            if (h.Length > 0) best = Near(at, h[0], best);
            foreach (var a in CoopSquads.GuestSquadMembers) best = Near(at, a, best);
            return best;
        }

        // ---------- the game's squad checks (SpecOpsDialog.Update) ----------
        public static void BeforeUpdate() { if (!guestPass && Active) forced = RadioAudience.Host; }

        public static void AfterUpdate(SpecOpsDialog d)
        {
            if (guestPass) return;
            forced = null;
            if (!Active || d == null) return;
            var squad = CoopSquads.GuestSquad;
            var mode = specOpsF.GetValue(d) as SpecOpsMode;
            if (squad == null || mode == null || squad.aiMembers == null || squad.aiMembers.Count == 0) return;
            var mine = mode.attackerSquad;
            bool fired = (bool)firedF.GetValue(d);
            guestPass = true;
            try
            {
                mode.attackerSquad = squad;
                firedF.SetValue(d, guestFired);
                forced = RadioAudience.Guest;
                updateM.Invoke(d, null);
                guestFired = (bool)firedF.GetValue(d);
            }
            catch (Exception e) { Plugin.logger.LogWarning("[CoopRadio] guest squad check failed: " + (e.InnerException ?? e).Message); }
            finally
            {
                mode.attackerSquad = mine;
                firedF.SetValue(d, fired);
                forced = null;
                guestPass = false;
            }
        }

        // ---------- delivery (IngameDialog.PrintActorText / Hide on the host) ----------
        public static void SendDialog(bool hide, string pose, string text, string overrideName)
        {
            using (var ms = new System.IO.MemoryStream())
            {
                var packet = new SpecOpsDialogPacket { Hide = hide, ActorPose = pose ?? "", Text = text ?? "", OverrideName = overrideName ?? "" };
                using (var writer = new ProtocolWriter(ms)) writer.Write(packet);
                IngameNetManager.instance.SendPacketToServer(ms.ToArray(), PacketType.SpecOpsDialog, Steamworks.Constants.k_nSteamNetworkingSend_Reliable);
            }
        }

        public static void Reset() { lastAnyRelay = -1f; hostRun = guestRun = null; lastRelay.Clear(); seen = null; guestDialog = null; guestFired = false; forced = null; Current = null; hostSlot = RadioAudience.All; }

        // Sets the audience around each step of a routine (the routines print synchronously inside MoveNext and
        // don't start other coroutines; a yielded IEnumerator is wrapped too).
        class AudienceRoutine : IEnumerator
        {
            readonly IEnumerator inner; readonly RadioAudience aud;
            public string RelayOf; public bool Done;
            public AudienceRoutine(IEnumerator inner, RadioAudience aud) { this.inner = inner; this.aud = aud; }
            public object Current
            {
                get { var c = inner.Current; var e = c as IEnumerator; return e != null && !(e is AudienceRoutine) ? new AudienceRoutine(e, aud) : c; }
            }
            public bool MoveNext()
            {
                var prev = CoopRadio.Current;
                CoopRadio.Current = aud;
                bool more = false;
                try { more = inner.MoveNext(); return more; }
                finally
                {
                    CoopRadio.Current = prev;
                    if (!more && !Done) { Done = true; if (RelayOf != null) QueueRelay(RelayOf, aud); }
                }
            }
            public void Reset() { inner.Reset(); }
        }
    }
}
