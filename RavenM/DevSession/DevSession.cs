// Gate A (Milestone 02, NET-01/02): developer-only connection harness. Host / Connect by IP / Disconnect over
// SteamNetworkingSockets in IP mode (the same library RavenM's P2P path uses), so two game copies can connect
// without a Steam lobby or a second account. Gate A carries only the handshake, pings and teardown: no gameplay.
//
// Off by default: nothing listens and no state exists until the player opens the panel (Ctrl+F10, only when
// [DevSession] Enabled = true) and presses Host or Connect. The host listens on 127.0.0.1 unless BindLan = true.
// Connections are owned here; IngameNetManager.OnConnectionStatus skips them (see Owns), so closing a dev
// connection never sends the game back to the menu.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx.Configuration;
using Steamworks;
using UnityEngine;

namespace RavenM.DevSession
{
    public class DevSession : MonoBehaviour
    {
        public static DevSession instance;

        public enum State { Off, Hosting, Connecting, Handshaking, Connected, Failed }
        public State Current = State.Off;
        public bool IsHost;
        public string LastError = "";

        ConfigEntry<bool> cfgEnabled, cfgBindLan, cfgAllowWithoutAuth;
        ConfigEntry<int> cfgPort, cfgFakeRtt;
        ConfigEntry<KeyCode> cfgPanelKey; ConfigEntry<bool> cfgPanelCtrl;
        ConfigEntry<float> cfgFakeLoss;
        ConfigEntry<string> cfgAddress;

        HSteamListenSocket listen = HSteamListenSocket.Invalid;
        HSteamListenSocket steamListen = HSteamListenSocket.Invalid;      // the same session through Steam's network (friends only)
        HSteamNetPollGroup poll = HSteamNetPollGroup.Invalid;
        HSteamNetConnection toHost = HSteamNetConnection.Invalid;          // guest side
        class Peer { public HSteamNetConnection Conn; public bool Welcomed; public float Since; public byte Id; public string Name = ""; public ulong SteamId; public float LastHeard, LastPing; public int RttMs = -1; }
        readonly List<Peer> peers = new List<Peer>();                    // host side
        Callback<SteamNetConnectionStatusChangedCallback_t> statusCb;

        uint sessionId; byte myPeerId; string hostName = "";
        float stateSince, lastPing, lastHeard; int rttMs = -1;
        int msgsIn, msgsOut, dropped;
        bool show; Rect win = new Rect(40, 120, 460, 10);
        string addressField;
        const int MaxGuests = 1;                // Gate A/B: one guest
        const float SteamConnectSeconds = 40f, HandshakeTimeout = 10f, PingEvery = 1f, SilenceTimeout = 60f;   // was 15 s: a guest loading a level blocks its main thread ~17 s on one laptop (Gate C, 10 Dec)
        static readonly System.Random rng = new System.Random();

        // Used by DevLobby (Gate B).
        public uint SessionId { get { return sessionId; } }
        public int Port { get { return cfgPort.Value; } }
        public bool BindLan { get { return IsHost && Current != State.Off ? hostLan : cfgBindLan.Value; } }   // COOP-01b: the match socket follows how this session was hosted
        public string HostAddress { get { return cfgAddress.Value; } }
        public string GuestName { get { var p = peers.Find(x => x.Welcomed); return p != null ? p.Name : null; } }
        public ulong GuestSteamId { get { var p = peers.Find(x => x.Welcomed); return p != null ? p.SteamId : 0; } }
        public ulong HostSteamId { get { return hostSteamId; } }
        // COOP-01a (CoopApi)
        public bool IsEnabled { get { return cfgEnabled != null && cfgEnabled.Value; } }
        public string HostName { get { return hostName; } }
        public int RoundTripMs { get { if (!IsHost) return rttMs; var p = peers.Find(x => x.Welcomed); return p != null ? p.RttMs : -1; } }
        ulong hostSteamId;

        // The remote end's SteamID as the connection authenticated it (0 = no Steam identity, e.g. an IP-only peer).
        static ulong RemoteSteamId(HSteamNetConnection c)
        {
            try
            {
                SteamNetConnectionInfo_t info;
                if (!SteamNetworkingSockets.GetConnectionInfo(c, out info)) return 0;
                var id = info.m_identityRemote.GetSteamID();
                return id.IsValid() ? id.m_SteamID : 0;
            }
            catch { return 0; }
        }

        // Last 4 digits only: enough to tell two accounts apart in a shared log.
        public static string ShortId(ulong id) { if (id == 0) return "none"; var s = id.ToString(); return "..." + s.Substring(Math.Max(0, s.Length - 4)); }

        public void SendToOthers(DevMessage m)
        {
            if (Current != State.Connected) return;
            byte[] b;
            try { b = Handshake.Encode(m); } catch (Exception e) { Log("Not sent: " + e.Message); return; }
            if (IsHost) { foreach (var p in peers) if (p.Welcomed) Send(p.Conn, b); }
            else if (toHost != HSteamNetConnection.Invalid) Send(toHost, b);
        }

        public static void Init(GameObject host, ConfigFile c)
        {
            instance = host.AddComponent<DevSession>();
            // COOP-00 (11 Dec): the game's GameManager.OnApplicationQuit shuts the Steam API down, and Unity runs
            // OnApplicationQuit in no fixed order. When it ran first, our goodbye called SteamNetworkingSockets after
            // shutdown: the desktop froze on quit and the host saw "SteamNetworkingSockets shutdown" instead of
            // "Game closed". wantsToQuit fires before any OnApplicationQuit, while Steam is still up.
            Application.wantsToQuit += QuitFirst;
            var s = instance;
            s.cfgEnabled = c.Bind("DevSession", "Enabled", false, "Developer diagnostics panel (F10, see PanelKey). Co-op itself starts from Reloaded's Instant Action > Co-op screens; nothing listens until you Host or Join.");
            s.cfgPort = c.Bind("DevSession", "Port", 27515, "UDP port the host listens on.");
            s.cfgBindLan = c.Bind("DevSession", "BindLan", false, "Host listens on all interfaces (LAN) instead of 127.0.0.1 only. Unauthenticated dev traffic: only on a trusted network.");
            s.cfgAddress = c.Bind("DevSession", "HostAddress", "127.0.0.1:27515", "Address the guest connects to.");
            s.cfgAllowWithoutAuth = c.Bind("DevSession", "AllowWithoutAuth", false, "Let IP connections skip Steam certificate auth (needed if two copies on one account fail to authenticate). Dev only.");
            // COOP-00: KDE Plasma (Bazzite) takes Ctrl+F10 for its own window overview, so the key is configurable.
            s.cfgPanelKey = c.Bind("DevSession", "PanelKey", KeyCode.F10, "Key that opens the dev panel (with Ctrl if PanelNeedsCtrl).");
            s.cfgPanelCtrl = c.Bind("DevSession", "PanelNeedsCtrl", true, "The panel key needs Ctrl held. Set false (or pick another PanelKey) if your desktop uses Ctrl+F10 itself, e.g. KDE.");
            s.cfgFakeRtt = c.Bind("DevSession", "FakeExtraRttMs", 0, "COOP-00 test only: Steam networking adds this much round-trip delay (half each way) to every connection this copy makes. 0 = off. Applied when you press Host or Connect.");
            s.cfgFakeLoss = c.Bind("DevSession", "FakeLossPercent", 0f, "COOP-00 test only: Steam networking drops this percentage of packets in each direction on this copy. 0 = off. Applied when you press Host or Connect.");
            s.addressField = s.cfgAddress.Value;
        }

        // COOP-00 latency/loss tests: Steam's own fake lag and loss (global, so the RavenM match connections made
        // later get it too). Values are read again at each Host/Connect; 0 turns it off.
        void ApplyNetSim()
        {
            int half = Math.Max(0, cfgFakeRtt.Value) / 2;
            float loss = Mathf.Clamp(cfgFakeLoss.Value, 0f, 50f);
            try
            {
                SetGlobalInt(4 /* FakePacketLag_Send */, half); SetGlobalInt(5 /* FakePacketLag_Recv */, half);
                SetGlobalFloat(2 /* FakePacketLoss_Send */, loss); SetGlobalFloat(3 /* FakePacketLoss_Recv */, loss);
                if (half > 0 || loss > 0) Log("Simulated network: +" + (half * 2) + " ms round trip, " + loss + "% loss each way");
            }
            catch (Exception e) { Log("Simulated network not applied: " + e.Message); }
        }
        public string NetSimText { get { return (cfgFakeRtt.Value <= 0 && cfgFakeLoss.Value <= 0f) ? "off" : "+" + cfgFakeRtt.Value + " ms rtt, " + cfgFakeLoss.Value + "% loss"; } }

        static unsafe void SetGlobalFloat(int key, float value)
        {
            SteamNetworkingUtils.SetConfigValue((ESteamNetworkingConfigValue)key, ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global, IntPtr.Zero,
                ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Float, (IntPtr)(&value));
        }

        // This computer's LAN IPv4 addresses, so the host can read out what the guest types.
        public static string LanAddresses()
        {
            try
            {
                var list = new List<string>();
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (var a in ni.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(a.Address))
                            list.Add(a.Address.ToString());
                }
                return list.Count > 0 ? string.Join(", ", list.ToArray()) : "none found";
            }
            catch (Exception e) { return "unknown (" + e.Message + ")"; }
        }

        // Steam's live view of one connection: ping, delivered fraction each way (1 = no loss), bytes/s, queue.
        static string LinkStats(HSteamNetConnection c)
        {
            if (c == HSteamNetConnection.Invalid) return "-";
            try
            {
                var st = new SteamNetConnectionRealTimeStatus_t(); var lanes = new SteamNetConnectionRealTimeLaneStatus_t();
                if (SteamNetworkingSockets.GetConnectionRealTimeStatus(c, ref st, 0, ref lanes) != EResult.k_EResultOK) return "no status";
                return "ping " + st.m_nPing + " quality_local " + Math.Round(st.m_flConnectionQualityLocal, 3) + " quality_remote " + Math.Round(st.m_flConnectionQualityRemote, 3)
                    + " out_Bps " + Math.Round(st.m_flOutBytesPerSec) + " in_Bps " + Math.Round(st.m_flInBytesPerSec) + " queue_us " + (long)st.m_usecQueueTime;
            }
            catch (Exception e) { return "error " + e.Message; }
        }

        HSteamNetConnection ControlConn() { return IsHost ? (peers.Exists(x => x.Welcomed) ? peers.Find(x => x.Welcomed).Conn : HSteamNetConnection.Invalid) : toHost; }
        static HSteamNetConnection MatchConn()
        {
            var net = IngameNetManager.instance;
            if (net == null) return HSteamNetConnection.Invalid;
            if (!net.IsHost) return net.C2SConnection;
            var me = net.C2SConnection;
            foreach (var c in net.ServerConnections) if (c != me) return c;   // the guest's match connection, not the host's self-connection
            return HSteamNetConnection.Invalid;
        }

        // IngameNetManager.OnConnectionStatus calls this first and ignores what we own.
        public static bool Owns(HSteamNetConnection conn, HSteamListenSocket sock)
        {
            var s = instance;
            if (s == null || s.Current == State.Off) return false;
            if (sock != HSteamListenSocket.Invalid && (sock == s.listen || sock == s.steamListen)) return true;
            if (conn == s.toHost && conn != HSteamNetConnection.Invalid) return true;
            foreach (var p in s.peers) if (p.Conn == conn) return true;
            return false;
        }

        // ---------- identity of this copy ----------
        static PeerInfo Me()
        {
            var i = new PeerInfo();
            try { i.RavenMBuild = Plugin.BuildGUID; } catch { }
            try
            {
                BepInEx.PluginInfo p;
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("nick.ravenfield.controller", out p)) i.ReloadedVersion = p.Metadata.Version.ToString();
            }
            catch { }
            i.GameBuild = GameManager.instance != null ? "EA" + GameManager.instance.buildNumber : "";
            try { i.Name = SteamFriends.GetPersonaName(); } catch { i.Name = "player"; }
            // Test hook for the refusal path: start one copy with "-devsession-fake-build EA0".
            var args = Environment.GetCommandLineArgs();
            for (int k = 0; k + 1 < args.Length; k++) if (args[k] == "-devsession-fake-build") i.GameBuild = args[k + 1];
            return i;
        }

        // ---------- actions ----------
        void Log(string s) { Plugin.logger.LogInfo("[DevSession] " + s); }

        void SetState(State st, string err = null)
        {
            bool changed = st != Current;
            if (changed) Log(Current + " -> " + st + (string.IsNullOrEmpty(err) ? "" : " (" + err + ")"));
            Current = st; stateSince = Time.unscaledTime;
            if (err != null) LastError = err;
            if (changed) Snapshot("state " + st + (string.IsNullOrEmpty(err) ? "" : ": " + err));
        }

        // Nick 9 Dec: copying diagnostics by hand from two windows was too slow. Each copy appends its diagnostics
        // to BepInEx/DevSession/devsession-<host|guest>.log (own file per role: both copies share the game folder
        // and LogOutput.log) on every state change, lobby event and every 10 s while connected.
        string lastRole = "idle"; float lastSnapshot;
        string botStatus;
        // COOP-00 (11 Dec): the desktop's game was killed by the system for low memory while idle in the menu, and
        // mono_mb (~200) couldn't explain it. Whole-process resident memory, from /proc on Linux.
        static string RssMb()
        {
            try
            {
                foreach (var line in System.IO.File.ReadAllLines("/proc/self/status"))
                    if (line.StartsWith("VmRSS:")) { long kb; var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); if (parts.Length > 1 && long.TryParse(parts[1], out kb)) return (kb / 1024).ToString(); }
            }
            catch { }
            try { return (System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576).ToString(); } catch { return "?"; }
        }

        public void Snapshot(string reason)
        {
            try
            {
                if (Current != State.Off && Current != State.Failed) lastRole = IsHost ? "host" : "guest";
                var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "DevSession");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "devsession-" + lastRole + ".log"),
                    "--- " + DateTime.Now.ToString("HH:mm:ss") + " " + reason + " (pid " + System.Diagnostics.Process.GetCurrentProcess().Id + ")\n" + Diagnostics() + "\n");
                lastSnapshot = Time.unscaledTime;
            }
            catch (Exception e) { Log("Snapshot failed: " + e.Message); }
        }

        void EnsureCallback()
        {
            if (statusCb == null) statusCb = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnStatus);
            if (cfgAllowWithoutAuth.Value) SetGlobalInt(23 /* k_ESteamNetworkingConfig_IP_AllowWithoutAuth (missing from this Steamworks.NET) */, 1);
        }

        static unsafe void SetGlobalInt(int key, int value)
        {
            SteamNetworkingUtils.SetConfigValue((ESteamNetworkingConfigValue)key, ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global, IntPtr.Zero,
                ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32, (IntPtr)(&value));
        }

        public void Host() { Host(cfgBindLan.Value); }
        bool hostLan;
        public void Host(bool lan)
        {
            if (Current != State.Off && Current != State.Failed) return;
            try
            {
                EnsureCallback(); ApplyNetSim();
                var addr = new SteamNetworkingIPAddr();
                addr.Clear();
                if (!lan) addr.SetIPv4(0x7F000001, (ushort)cfgPort.Value);   // 127.0.0.1
                else addr.m_port = (ushort)cfgPort.Value;
                listen = SteamNetworkingSockets.CreateListenSocketIP(ref addr, 0, null);
                if (listen == HSteamListenSocket.Invalid) { SetState(State.Failed, "Could not listen on port " + cfgPort.Value + " (in use?)"); return; }
                poll = SteamNetworkingSockets.CreatePollGroup();
                if (lan) OpenSteam();
                sessionId = (uint)rng.Next(1, int.MaxValue);
                IsHost = true; hostLan = lan; peers.Clear(); msgsIn = msgsOut = dropped = 0; LastError = "";
                SetState(State.Hosting);
                Log("Hosting session " + sessionId.ToString("X8") + " on " + (lan ? "all interfaces" : "127.0.0.1") + ":" + cfgPort.Value);
            }
            catch (Exception e) { SetState(State.Failed, "Host failed: " + e.Message); Teardown(); }
        }

        // Also reachable through Steam. Without it the session still works on the local network.
        public bool SteamOpen { get { return steamListen != HSteamListenSocket.Invalid; } }
        void OpenSteam()
        {
            try
            {
                SteamNetworkingUtils.InitRelayNetworkAccess();
                steamListen = SteamNetworkingSockets.CreateListenSocketP2P(SteamRoute.SessionPort, 0, null);
                Log(SteamOpen ? "Also reachable through Steam (friends only)" : "Steam route not available: local network only");
                if (SteamOpen) SteamFriendsList.Announce(true);
            }
            catch (Exception e) { Log("Steam route failed, local network only: " + e.Message); }
        }

        public static SteamNetworkingIdentity Identity(ulong steamId)
        {
            var id = new SteamNetworkingIdentity { m_eType = ESteamNetworkingIdentityType.k_ESteamNetworkingIdentityType_SteamID };
            id.SetSteamID(new CSteamID(steamId));
            return id;
        }

        public static SteamNetworkingConfigValue_t InitialTimeout(int ms)
        {
            return new SteamNetworkingConfigValue_t
            {
                m_eValue = ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutInitial,
                m_eDataType = ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32,
                m_val = new SteamNetworkingConfigValue_t.OptionValue { m_int32 = ms },
            };
        }

        bool viaSteam;      // guest: this attempt goes through Steam
        public void Connect(string address)
        {
            if (Current != State.Off && Current != State.Failed) return;
            var addr = new SteamNetworkingIPAddr();
            ulong hostId = SteamRoute.Parse(address);
            viaSteam = SteamRoute.Is(address);
            if (viaSteam)
            {
                if (hostId == 0) { SetState(State.Failed, "Not an address: " + address); return; }
                if (hostId == SteamUser.GetSteamID().m_SteamID) { SetState(State.Failed, "That is your own Steam friend code"); return; }
            }
            else if (!addr.ParseString(address ?? "")) { SetState(State.Failed, "Not an address: " + address); return; }
            if (addr.m_port == 0) addr.m_port = (ushort)cfgPort.Value;
            try
            {
                EnsureCallback(); ApplyNetSim();
                cfgAddress.Value = address;
                Content.ContentGate.Reason = "";   // a new attempt: an old content refusal no longer applies
                IsHost = false; msgsIn = msgsOut = dropped = 0; LastError = ""; rttMs = -1;
                if (viaSteam)
                {
                    SteamNetworkingUtils.InitRelayNetworkAccess();
                    var id = Identity(hostId);
                    toHost = SteamNetworkingSockets.ConnectP2P(ref id, SteamRoute.SessionPort, 1, new[] { InitialTimeout((int)(SteamConnectSeconds * 1000f)) });
                    Log("Connecting through Steam to " + ShortId(hostId));
                }
                else toHost = SteamNetworkingSockets.ConnectByIPAddress(ref addr, 0, null);
                if (toHost == HSteamNetConnection.Invalid) { SetState(State.Failed, "Connect refused locally"); return; }
                SetState(State.Connecting);
            }
            catch (Exception e) { SetState(State.Failed, "Connect failed: " + e.Message); Teardown(); }
        }

        public void Disconnect(string reason = "Disconnected")
        {
            if (Current == State.Off) return;
            // Gate A test 4: closing the listen socket dropped the queued Bye, so the guest only saw "Connection
            // dropped". The reason now rides in Steam's own close packet (end reason + debug text) as well.
            var bye = Handshake.Encode(new DevMessage { Type = DevMsg.Bye, Reason = reason });
            if (IsHost)
                foreach (var p in peers) { Send(p.Conn, bye); SteamNetworkingSockets.CloseConnection(p.Conn, Handshake.EndHostClosed, "Host closed the session: " + reason, false); }
            else if (toHost != HSteamNetConnection.Invalid)
            { Send(toHost, bye); SteamNetworkingSockets.CloseConnection(toHost, Handshake.EndGuestLeft, "Guest left: " + reason, false); toHost = HSteamNetConnection.Invalid; }
            peers.Clear();
            Teardown();
            SetState(State.Off, Current == State.Failed ? LastError : "");
            Log("Disconnected: " + reason);
        }

        void Teardown()
        {
            try { DevLobby.Close(false); } catch (Exception e) { Log("Lobby close: " + e.Message); }
            foreach (var p in peers) SteamNetworkingSockets.CloseConnection(p.Conn, 0, "dev session closed", true);
            peers.Clear();
            if (toHost != HSteamNetConnection.Invalid) SteamNetworkingSockets.CloseConnection(toHost, 0, "dev session closed", true);
            toHost = HSteamNetConnection.Invalid;
            if (listen != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(listen);
            listen = HSteamListenSocket.Invalid;
            if (SteamOpen) { SteamNetworkingSockets.CloseListenSocket(steamListen); SteamFriendsList.Announce(false); }
            steamListen = HSteamListenSocket.Invalid;
            if (poll != HSteamNetPollGroup.Invalid) SteamNetworkingSockets.DestroyPollGroup(poll);
            poll = HSteamNetPollGroup.Invalid;
            sessionId = 0; myPeerId = 0; rttMs = -1; hostName = "";
        }

        static bool QuitFirst()
        {
            try { if (instance != null && instance.Current != State.Off) instance.Disconnect("Game closed"); } catch { }
            return true;
        }

        // ---------- Steam connection events ----------
        void OnStatus(SteamNetConnectionStatusChangedCallback_t cb)
        {
            if (!Owns(cb.m_hConn, cb.m_info.m_hListenSocket)) return;
            var st = cb.m_info.m_eState;
            if (IsHost)
            {
                if (st == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting)
                {
                    if (cb.m_info.m_hListenSocket == steamListen)
                    {
                        ulong who = RemoteSteamId(cb.m_hConn);
                        string no = SteamRoute.Refuse(who, who != 0 && SteamFriendsList.IsFriend(who));
                        if (no != null)
                        {
                            Log("Refused a Steam connection from " + ShortId(who) + ": " + no);
                            SteamNetworkingSockets.CloseConnection(cb.m_hConn, Handshake.EndRejected, "Rejected: " + no, false);
                            return;
                        }
                    }
                    // Transport accept only; the hello decides. Cap half-open connections too.
                    if (peers.Count >= MaxGuests + 2 || SteamNetworkingSockets.AcceptConnection(cb.m_hConn) != EResult.k_EResultOK)
                    { SteamNetworkingSockets.CloseConnection(cb.m_hConn, 0, "busy", false); return; }
                    SteamNetworkingSockets.SetConnectionPollGroup(cb.m_hConn, poll);
                    peers.Add(new Peer { Conn = cb.m_hConn, Since = Time.unscaledTime, LastHeard = Time.unscaledTime });
                    Log("Transport connection accepted, waiting for hello");
                }
                else if (st == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer || st == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
                {
                    var p = peers.Find(x => x.Conn == cb.m_hConn);
                    if (p != null) { Log("Guest " + (p.Welcomed ? p.Name : "(no hello)") + " left: " + cb.m_info.m_eEndReason + " " + cb.m_info.m_szEndDebug); peers.Remove(p); if (p.Welcomed) DevLobby.OnGuestLeft(); }
                    SteamNetworkingSockets.CloseConnection(cb.m_hConn, 0, null, false);
                }
            }
            else
            {
                if (st == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected && Current == State.Connecting)
                {
                    SetState(State.Handshaking);
                    Send(toHost, Handshake.Encode(new DevMessage { Type = DevMsg.Hello, Info = Me() }));
                }
                else if (st == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer || st == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally)
                {
                    string why = Handshake.DescribeEnd((int)cb.m_info.m_eEndReason, cb.m_info.m_szEndDebug, Current == State.Connecting);
                    Teardown();
                    SetState(State.Failed, LastError.StartsWith("Rejected") || LastError.StartsWith("Host closed") ? LastError : why);
                    if (!LastError.StartsWith("Rejected") && !LastError.StartsWith("Host closed")) LastError = why;
                }
            }
        }

        // ---------- messages ----------
        unsafe void Send(HSteamNetConnection c, byte[] data)
        {
            fixed (byte* p = data)
            {
                var r = SteamNetworkingSockets.SendMessageToConnection(c, (IntPtr)p, (uint)data.Length, Constants.k_nSteamNetworkingSend_Reliable, out long _);
                if (r == EResult.k_EResultOK) msgsOut++;
            }
        }

        bool coopTickFailed;
        void Update()
        {
            if (cfgEnabled == null) return;
            if (cfgEnabled.Value && Input.GetKeyDown(cfgPanelKey.Value) && (!cfgPanelCtrl.Value || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) show = !show;
            Content.ContentGate.Tick();
            try { Coop.CoopSession.Tick(); } catch (Exception e) { if (!coopTickFailed) { coopTickFailed = true; Log("Coop tick failed: " + e); } }
            if (Current == State.Off || Current == State.Failed) return;
            // Gate F: frame times for the perf line (worst and average since the last snapshot).
            perfFrames++; perfTime += Time.unscaledDeltaTime; if (Time.unscaledDeltaTime > perfWorst) perfWorst = Time.unscaledDeltaTime;

            try { SteamNetworkingSockets.RunCallbacks(); } catch { }
            float now = Time.unscaledTime;
            if (Current == State.Connected && now - lastSnapshot > 10f) Snapshot("periodic");
            if (IsHost) PumpHost(now); else PumpGuest(now);
            try { DevLobby.Tick(); } catch (Exception e) { Log("Lobby: " + e.Message); }
        }

        int Receive(Func<IntPtr[], int, int> recv, Action<HSteamNetConnection, byte[]> handle)
        {
            var ptrs = new IntPtr[32];
            int n = recv(ptrs, ptrs.Length);
            for (int i = 0; i < n; i++)
            {
                var msg = Marshal.PtrToStructure<SteamNetworkingMessage_t>(ptrs[i]);
                byte[] data = null;
                if (msg.m_cbSize > 0 && msg.m_cbSize <= Handshake.MaxMessage) { data = new byte[msg.m_cbSize]; Marshal.Copy(msg.m_pData, data, 0, msg.m_cbSize); }
                Release(ptrs[i]);
                msgsIn++;
                if (data == null) { dropped++; continue; }
                handle(msg.m_conn, data);
            }
            return n;
        }

        static void Release(IntPtr p)
        {
            var rel = IngameNetManager.instance != null ? IngameNetManager.instance.SteamAPI_SteamNetworkingMessage_t_Release : null;
            if (rel != null) rel.Invoke(null, new object[] { p });
        }

        void PumpHost(float now)
        {
            Receive((b, n) => SteamNetworkingSockets.ReceiveMessagesOnPollGroup(poll, b, n), (conn, data) =>
            {
                var p = peers.Find(x => x.Conn == conn);
                if (p == null) { dropped++; return; }
                var m = Handshake.Decode(data);
                if (m == null) { dropped++; Log("Dropped malformed message from a guest"); return; }
                p.LastHeard = now;
                if (!p.Welcomed)
                {
                    int welcomed = peers.FindAll(x => x.Welcomed).Count;
                    var reason = Handshake.Check(m, Me(), welcomed, MaxGuests);
                    if (reason != null) { Reject(p, reason); return; }
                    p.Welcomed = true; p.Id = (byte)(welcomed + 1); p.Name = m.Info.Name; p.SteamId = RemoteSteamId(conn);
                    Send(conn, Handshake.Encode(new DevMessage { Type = DevMsg.Welcome, SessionId = sessionId, PeerId = p.Id, Info = Me() }));
                    Log("Welcomed " + p.Name + " as peer " + p.Id + " (steam " + ShortId(p.SteamId) + ", me " + ShortId(SteamUser.GetSteamID().m_SteamID) + ")");
                    SetState(State.Connected);
                    DevLobby.OnGuestWelcomed(p.Name, p.SteamId);
                    return;
                }
                if (m.Type == DevMsg.Ping) Send(conn, Handshake.Encode(new DevMessage { Type = DevMsg.Pong, SessionId = m.SessionId, Stamp = m.Stamp }));
                else if (m.Type == DevMsg.Pong) { if (m.SessionId == sessionId) p.RttMs = (int)((uint)(now * 1000f) - m.Stamp); else dropped++; }
                else if (m.Type == DevMsg.Bye) { Log("Guest said bye: " + m.Reason); SteamNetworkingSockets.CloseConnection(conn, 0, "bye", false); peers.Remove(p); DevLobby.OnGuestLeft(); }
                else if (m.Type == DevMsg.MemberData) DevLobby.Receive(m, false, null);
                else dropped++;
            });
            for (int i = peers.Count - 1; i >= 0; i--)
            {
                var p = peers[i];
                if (!p.Welcomed && now - p.Since > HandshakeTimeout) Reject(p, "No hello within " + HandshakeTimeout + " s");
                else if (p.Welcomed && now - p.LastHeard > SilenceTimeout) { Log("Guest " + p.Name + " timed out"); SteamNetworkingSockets.CloseConnection(p.Conn, Handshake.EndTimeout, "timeout", false); peers.RemoveAt(i); DevLobby.OnGuestLeft(); }
                else if (p.Welcomed && now - p.LastPing > PingEvery) { p.LastPing = now; Send(p.Conn, Handshake.Encode(new DevMessage { Type = DevMsg.Ping, SessionId = sessionId, Stamp = (uint)(now * 1000f) })); }
            }
            if (Current == State.Connected && !peers.Exists(x => x.Welcomed)) SetState(State.Hosting);
        }

        void Reject(Peer p, string reason)
        {
            Log("Rejected a guest: " + reason);
            LastError = "Rejected a guest: " + reason;
            Send(p.Conn, Handshake.Encode(new DevMessage { Type = DevMsg.Reject, Reason = reason }));
            SteamNetworkingSockets.CloseConnection(p.Conn, Handshake.EndRejected, "Rejected: " + reason, true);   // linger so the reject arrives; the close reason repeats it
            peers.Remove(p);
        }

        void PumpGuest(float now)
        {
            if (toHost == HSteamNetConnection.Invalid) return;
            Receive((b, n) => SteamNetworkingSockets.ReceiveMessagesOnConnection(toHost, b, n), (conn, data) =>
            {
                var m = Handshake.Decode(data);
                if (m == null) { dropped++; return; }
                lastHeard = now;
                switch (m.Type)
                {
                    case DevMsg.Welcome:
                        if (Current != State.Handshaking) { dropped++; return; }
                        sessionId = m.SessionId; myPeerId = m.PeerId; hostName = m.Info != null ? m.Info.Name : "";
                        hostSteamId = RemoteSteamId(toHost);
                        SetState(State.Connected); lastPing = 0;
                        Log("Joined session " + sessionId.ToString("X8") + " as peer " + myPeerId + " (host " + hostName + ", steam " + ShortId(hostSteamId) + ", me " + ShortId(SteamUser.GetSteamID().m_SteamID) + ")");
                        break;
                    case DevMsg.Reject:
                        LastError = "Rejected: " + m.Reason; Teardown(); SetState(State.Failed, LastError); break;
                    case DevMsg.Pong:
                        if (m.SessionId == sessionId) rttMs = (int)((uint)(now * 1000f) - m.Stamp); else dropped++;   // stale session: ignore
                        break;
                    case DevMsg.LobbyData: case DevMsg.MemberData: case DevMsg.LobbyOpen: case DevMsg.LobbyClose:
                        if (Current != State.Connected) { dropped++; return; }
                        try { DevLobby.Receive(m, true, hostName); } catch (Exception e) { Log("Lobby: " + e); }
                        break;
                    case DevMsg.Ping:
                        Send(toHost, Handshake.Encode(new DevMessage { Type = DevMsg.Pong, SessionId = m.SessionId, Stamp = m.Stamp })); break;
                    case DevMsg.Bye:
                        LastError = "Host closed the session: " + m.Reason; Teardown(); SetState(State.Failed, LastError); break;
                    default: dropped++; break;
                }
            });
            float limit = viaSteam ? SteamConnectSeconds : 20f;      // the first time, Steam has to find its relays
            if (Current == State.Connecting && now - stateSince > limit) { Teardown(); SetState(State.Failed, "Host unreachable (timed out after " + limit + " s)"); }
            else if (Current == State.Handshaking && now - stateSince > HandshakeTimeout) { Teardown(); SetState(State.Failed, "No answer to hello"); }
            else if (Current == State.Connected)
            {
                if (now - lastPing > PingEvery) { lastPing = now; Send(toHost, Handshake.Encode(new DevMessage { Type = DevMsg.Ping, SessionId = sessionId, Stamp = (uint)(now * 1000f) })); }
                if (now - lastHeard > SilenceTimeout) { Teardown(); SetState(State.Failed, "Host stopped answering"); }
            }
        }

        // ---------- panel ----------
        // Nick 9 Dec: the panel was see-through (hard to read) and clicks went through to the menu behind it.
        // Dev-only IMGUI, so a plain opaque dark window; an invisible uGUI blocker covers it (LateUpdate).
        GUIStyle winStyle; bool placed;

        void OnGUI()
        {
            if (!show || cfgEnabled == null || !cfgEnabled.Value) return;
            if (winStyle == null)
            {
                var tex = new Texture2D(1, 1); tex.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.1f, 1f)); tex.Apply();   // opaque on purpose: readability over any menu
                winStyle = new GUIStyle(GUI.skin.window);
                winStyle.normal.background = tex; winStyle.onNormal.background = tex;
                winStyle.focused.background = tex; winStyle.onFocused.background = tex;
                winStyle.normal.textColor = winStyle.onNormal.textColor = Color.white;
            }
            if (!placed) { placed = true; win.x = Mathf.Max(0, Screen.width - 520); }   // right side: RavenM's own lobby window sits top-left
            win = GUILayout.Window(0x5243, win, DrawWindow, "Co-op dev session (Gate B)", winStyle, GUILayout.Width(460));
        }

        // v2 (Nick 9 Dec): turning the EventSystem off left the menus dead. Instead an invisible uGUI image on a
        // top canvas covers exactly the panel, so uGUI clicks under it hit nothing; controller and IMGUI are untouched.
        GameObject blocker; RectTransform blockerRect;

        void LateUpdate()
        {
            bool on = show && cfgEnabled != null && cfgEnabled.Value;
            if (on && blocker == null)
            {
                blocker = new GameObject("RavenM DevSession Click Blocker");
                DontDestroyOnLoad(blocker);
                var canvas = blocker.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 32000;
                blocker.AddComponent<UnityEngine.UI.GraphicRaycaster>();
                var img = new GameObject("Area");
                img.transform.SetParent(blocker.transform, false);
                var image = img.AddComponent<UnityEngine.UI.Image>();
                image.color = new Color(0f, 0f, 0f, 0f); image.raycastTarget = true;
                blockerRect = img.GetComponent<RectTransform>();
                blockerRect.anchorMin = blockerRect.anchorMax = blockerRect.pivot = Vector2.zero;
            }
            if (blocker == null) return;
            if (blocker.activeSelf != on) blocker.SetActive(on);
            if (!on) return;
            blockerRect.anchoredPosition = new Vector2(win.x, Screen.height - win.y - win.height);
            blockerRect.sizeDelta = new Vector2(win.width, win.height);
        }

        void DrawWindow(int id)
        {
            GUILayout.Label("State: " + Current + (IsHost && Current != State.Off ? " (host)" : Current != State.Off && Current != State.Failed ? " (guest)" : ""));
            if (sessionId != 0) GUILayout.Label("Session " + sessionId.ToString("X8") + (IsHost ? "  ·  guests " + peers.FindAll(x => x.Welcomed).Count + "/" + MaxGuests : "  ·  peer " + myPeerId + "  ·  host " + hostName));
            if (Current == State.Connected) GUILayout.Label("Round trip: " + RttText() + "  ·  Steam ping " + SteamPing() + " ms");
            if (IsHost && Current != State.Off && Current != State.Failed && hostLan) GUILayout.Label("Guest connects to: " + LanAddresses() + " (port " + cfgPort.Value + ")");
            if (cfgFakeRtt.Value > 0 || cfgFakeLoss.Value > 0f) GUILayout.Label("Simulated network: " + NetSimText);
            GUILayout.Label("Messages in " + msgsIn + "  ·  out " + msgsOut + "  ·  dropped " + dropped);
            if (!string.IsNullOrEmpty(LastError)) GUILayout.Label("Last: " + LastError);
            Content.ContentGate.DrawPanel();
            GUILayout.Space(6);
            bool idle = Current == State.Off || Current == State.Failed;
            GUI.enabled = idle;
            if (GUILayout.Button("Host  (" + (cfgBindLan.Value ? "LAN" : "this computer only") + ", port " + cfgPort.Value + ")")) Host();
            GUILayout.BeginHorizontal();
            addressField = GUILayout.TextField(addressField ?? "", GUILayout.Width(260));
            if (GUILayout.Button("Connect")) Connect(addressField);
            GUILayout.EndHorizontal();
            GUI.enabled = !idle || Current == State.Failed;
            if (GUILayout.Button(Current == State.Connecting || Current == State.Handshaking ? "Cancel" : Current == State.Failed ? "Clear" : "Disconnect"))
            { if (Current == State.Failed) { Teardown(); SetState(State.Off); LastError = ""; } else Disconnect(); }
            GUI.enabled = true;
            // Gate B: the host opens RavenM's match lobby over this session; the guest follows automatically.
            if (Current == State.Connected)
            {
                GUILayout.Label("Match lobby: " + (DevLobby.Active ? "open" + (IsHost ? "  ·  guest loaded: " + (DevLobby.Store.GetMember(DevLobby.Store.OtherId, "loaded") == "yes" ? "yes" : "not yet") : "  ·  follows the host's match") : "closed"));
                if (IsHost && GUILayout.Button(DevLobby.Active ? "Close match lobby" : "Open match lobby"))
                { try { if (DevLobby.Active) DevLobby.Close(true); else DevLobby.OpenAsHost(); } catch (Exception e) { Log("Lobby: " + e); LastError = "Lobby: " + e.Message; } }
            }
            // Dev test helper: bring an enemy bot in front of a player (host, in a shared match).
            if (IsHost && Current == State.Connected && DevLobby.Active && IngameNetManager.instance != null && IngameNetManager.instance.IsHost && GameManager.IsIngame(out _))
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Enemy bot to me")) { botStatus = TestBots.BringEnemy(ActorManager.instance.player, 20f); Log(botStatus); }
                if (GUILayout.Button("Enemy bot to guest")) { botStatus = TestBots.BringEnemy(TestBots.Guest(), 20f); Log(botStatus); }
                GUILayout.EndHorizontal();
                if (GUILayout.Button(BotFreeze.Frozen ? "Resume bots (frozen)" : "Freeze bots")) { BotFreeze.Frozen = !BotFreeze.Frozen; botStatus = BotFreeze.Frozen ? "Bots frozen: no moving or shooting until you resume." : "Bots resumed."; Log(botStatus); }
                if (!string.IsNullOrEmpty(botStatus)) GUILayout.Label(botStatus);
            }
            else if (IsHost) GUILayout.Label("Bot test buttons appear here in a shared match (guest connected, lobby open).");
            if (GUILayout.Button("Copy diagnostics")) { GUIUtility.systemCopyBuffer = Diagnostics(); Log("Diagnostics copied"); Snapshot("copy button"); }
            GUILayout.Label(DevLobby.Active ? "Host: pick a vanilla map and start from Instant Action." : "No match is shared until the host opens the match lobby.");
            GUI.DragWindow();
        }

        // Our round trip is measured in game frames (both copies read messages once per frame), so on one machine it
        // shows frame time, not network time. Steam's own ping is the transport's view for comparison.
        int Rtt() { if (!IsHost) return rttMs; var p = peers.Find(x => x.Welcomed); return p != null ? p.RttMs : -1; }
        string RttText() { int r = Rtt(); return r < 0 ? "measuring" : r + " ms"; }
        int SteamPing()
        {
            var c = IsHost ? (peers.Exists(x => x.Welcomed) ? peers.Find(x => x.Welcomed).Conn : HSteamNetConnection.Invalid) : toHost;
            if (c == HSteamNetConnection.Invalid) return -1;
            try
            {
                var st = new SteamNetConnectionRealTimeStatus_t(); var lanes = new SteamNetConnectionRealTimeLaneStatus_t();
                return SteamNetworkingSockets.GetConnectionRealTimeStatus(c, ref st, 0, ref lanes) == EResult.k_EResultOK ? st.m_nPing : -1;
            }
            catch { return -1; }
        }

        int perfFrames; float perfTime, perfWorst;

        // Gate F evidence: frame rate and network load since the last snapshot (reset each time it is written).
        string PerfLine()
        {
            var net = IngameNetManager.instance;
            float avg = perfFrames > 0 ? perfTime / perfFrames : 0f;
            var line = "perf fps_avg " + (avg > 0 ? Math.Round(1f / avg, 1) : 0) + " frame_worst_ms " + Math.Round(perfWorst * 1000f)
                + " frames " + perfFrames
                + (net != null ? " pkts_in_s " + net._pps + " pkts_out_s " + net._ppsOut + " bytes_out_s " + net._bytesOut + " actors " + net.ClientActors.Count : "")
                + " mono_mb " + Math.Round(GC.GetTotalMemory(false) / 1048576.0) + " rss_mb " + RssMb();
            perfFrames = 0; perfTime = 0f; perfWorst = 0f;
            return line;
        }

        public string Diagnostics()
        {
            var me = Me();
            var sb = new StringBuilder();
            sb.AppendLine("RavenM dev session diagnostics");
            sb.AppendLine("time " + DateTime.UtcNow.ToString("u"));
            sb.AppendLine("state " + Current + " role " + (IsHost ? "host" : "guest") + " session " + sessionId.ToString("X8") + " peer " + myPeerId);
            sb.AppendLine("protocol " + Handshake.Protocol + " ravenm " + me.RavenMBuild + " reloaded " + (me.ReloadedVersion == "" ? "(none)" : me.ReloadedVersion) + " game " + me.GameBuild);
            sb.AppendLine("guests " + peers.FindAll(x => x.Welcomed).Count + " rtt_ms " + Rtt() + " steam_ping_ms " + SteamPing() + " in " + msgsIn + " out " + msgsOut + " dropped " + dropped);
            sb.AppendLine("bind_lan " + BindLan + " allow_without_auth " + cfgAllowWithoutAuth.Value + " transport " + (IsHost ? (SteamOpen ? "direct-ip+steam" : "direct-ip") : viaSteam ? "steam" : "direct-ip") + " port " + cfgPort.Value + "/" + (cfgPort.Value + 1)
                + (IsHost ? "" : " host_address " + SteamRoute.ForLog(cfgAddress.Value)) + " lan_ipv4 " + LanAddresses() + " net_sim " + NetSimText);
            ulong selfSteam = 0; try { selfSteam = SteamUser.GetSteamID().m_SteamID; } catch { }
            ulong peerSteam = IsHost ? GuestSteamId : hostSteamId;
            sb.AppendLine("identity me " + ShortId(selfSteam) + " (" + me.Name + ") peer " + ShortId(peerSteam) + " (" + (IsHost ? (GuestName ?? "-") : hostName) + ")"
                + (peerSteam == 0 ? "" : peerSteam == selfSteam ? " SAME ACCOUNT" : " distinct accounts") + " lobby_other " + ShortId(DevLobby.Store.OtherId) + (DevLobby.Store.OtherIsRealAccount ? " (real)" : " (derived)"));
            sb.AppendLine("link control " + LinkStats(ControlConn()) + " | match " + LinkStats(MatchConn()));
            sb.AppendLine(MatchFacts.Line());
            sb.AppendLine(MatchFacts.Vehicles());
            var specOpsLine = MatchFacts.SpecOps(); if (specOpsLine != null) sb.AppendLine(specOpsLine);
            sb.AppendLine("state packets sent " + IngameNetManager.StateSent + " received " + IngameNetManager.StateReceived
                + " (mode " + LobbySystem.ActiveMode() + ", name '" + (GameModeBase.activeGameMode != null ? GameModeBase.activeGameMode.gameModeName : "-") + "')");
            sb.AppendLine("combat " + RavenM.Combat.HitAuthority.Summary() + (RavenM.Combat.HitAuthority.Enabled ? "" : " (host validated hits OFF)"));
            sb.AppendLine("coop " + Coop.CoopSession.Model.Describe() + " api v" + Coop.CoopApi.ApiVersion);
            sb.AppendLine("lobby " + (DevLobby.Active ? "open" : "closed") + " members " + DevLobby.Store.MemberCount + " started " + DevLobby.Store.Get("started") + " guest_loaded " + DevLobby.Store.GetMember(DevLobby.Store.OtherId, "loaded"));
            if (DevLobby.Active && !DevLobby.Store.IsHost && LobbySystem.instance != null)
            {
                // Why a guest in the menu is (not) following the host's start (COOP-00 G3).
                var ls = LobbySystem.instance;
                sb.AppendLine("follow in_menu " + GameManager.IsInMainMenu() + " ia_menu " + (InstantActionConfigMenu.instance != null) + " data_ready " + ls.LobbyDataReady
                    + " chat_only " + ls.isChatOnlyLobby + " own_loaded " + DevLobby.Store.GetMember(DevLobby.Store.SelfId, "loaded") + " content_ready " + (ModManager.instance != null && ModManager.instance.contentHasFinishedLoading));
            }
            sb.AppendLine(PerfLine());
            sb.AppendLine("last " + LastError);
            return sb.ToString();
        }
    }
}
