using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GrannyMP
{
    /// <summary>One player known to this session (local, host, or remote).</summary>
    public class MpPlayerInfo
    {
        public int Id;
        public string Name;
        public int ColorIndex;
        public bool IsLocal;
        public int CaughtCount;
        public bool CaughtToday;
        public bool Spectator;
        public float LastCaughtAt = -100f;
        public float SpawnedAt;

        // Latest network state (position is at the character controller origin / feet).
        public Vector3 Pos;
        public float Yaw;
        public float Pitch;
        public bool Crouch;
        public float Speed;
        public bool Running;
        public int HideMode; // 0 none, 1 bed1, 2 bed2, 3 bed3, 4 coffin, 5 coffinBY, 6 car, 7 closet
        public float LastStateAt;

        public MpPlayerModel Model;
    }

    /// <summary>
    /// Host-authoritative co-op session manager.
    ///
    /// Topology: one player HOSTS (usually the PC, or a phone). Everyone else
    /// connects to the host over TCP. With ZeroTier every device is on the same
    /// virtual network, so the host address is simply its ZeroTier IP.
    ///
    /// Authority split:
    ///  - Host runs the original EnemyAIGranny AI (retargeted by MpGrannyDirector),
    ///    decides catches, the team day counter, spectators and escape.
    ///  - Each client simulates only its own player locally and streams STATE.
    ///  - Items / doors are reconciled by MpWorldSync (last-writer-wins + host relay).
    ///
    /// Single-player is untouched: if nobody hosts/joins, IsMultiplayerActive is
    /// false and every patched original script behaves exactly as before.
    /// </summary>
    public class NetManager : MonoBehaviour
    {
        public const string ProtocolVersion = "GRANNYMP1";
        public const int DefaultPort = 7777;
        public const int HostPlayerId = 1;
        public const string GameSceneName = "Scene";
        public const string MenuSceneName = "Menu";

        public static NetManager Instance;

        public bool IsHost;
        public bool IsClient;
        public int LocalId;
        public string LocalName = "Player";
        public int LocalColorIndex;
        public int BoundPort = DefaultPort;
        public string HostName = "";
        public int TeamDay = 1;
        public int TeamDifficulty;

        public readonly Dictionary<int, MpPlayerInfo> Players = new Dictionary<int, MpPlayerInfo>();

        // Host-side connection bookkeeping.
        private NetHostTransport hostTransport;
        private readonly Dictionary<int, NetConnection> connByPlayerId = new Dictionary<int, NetConnection>();
        private readonly Dictionary<NetConnection, int> playerIdByConn = new Dictionary<NetConnection, int>();
        private NetConnection serverConn; // client side
        private int nextPlayerId = 2;

        // Scene-side systems (created lazily, parented to this DontDestroyOnLoad object).
        public MpGrannySync GrannySync;
        public MpWorldSync WorldSync;
        public MpTouchControls Touch;
        public MpGrannyDirector Director;
        public MpLobbyUI LobbyUI;
        public MpChatUI ChatUI;

        public GameObject LocalPlayerObj;
        public EnemyAIGranny LocalGranny;
        public PickUp LocalPickUp;
        public string CurrentScene = "";
        public GameObject RemotePlayersRoot;

        private float stateTimer;
        private float pollTimer;
        private bool lastHitByGun;
        private bool lastHitByArrow;
        private float lastLocalCaughtReport = -100f;
        private bool localCaughtRespawning;
        private bool spectatorLocal;
        private float localInvulnerableUntil;
        private bool winnerHandled;
        private bool setupInGameRunning;
        private readonly List<int> idsToRemove = new List<int>();

        public bool Connected
        {
            get { return IsHost || IsClient; }
        }

        public bool IsMultiplayerActive
        {
            get { return Connected; }
        }

        public bool IsInGameScene
        {
            get { return CurrentScene == GameSceneName; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void AutoCreate()
        {
            if (Instance != null) return;
            GameObject go = new GameObject("GrannyMP_NetManager");
            go.AddComponent<NetManager>();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            LocalName = PlayerPrefs.GetString("MPName", "");
            if (string.IsNullOrEmpty(LocalName))
            {
                string fallback = "Player" + UnityEngine.Random.Range(100, 999);
                try
                {
                    string machine = Environment.MachineName;
                    if (!string.IsNullOrEmpty(machine)) fallback = machine;
                }
                catch (Exception) { }
                LocalName = MpMsg.SanitizeName(fallback, "Player");
            }
            LocalColorIndex = PlayerPrefs.GetInt("MPColorIndex", 0);
            CurrentScene = SceneManager.GetActiveScene().name;

            LobbyUI = MpLobbyUI.Create(this);
            ChatUI = MpChatUI.Create(this);
            GrannySync = GetOrAdd<MpGrannySync>();
            WorldSync = GetOrAdd<MpWorldSync>();
            Touch = GetOrAdd<MpTouchControls>();

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private T GetOrAdd<T>() where T : Component
        {
            T c = GetComponent<T>();
            if (c == null) c = gameObject.AddComponent<T>();
            return c;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                StopAllTransports();
                Instance = null;
            }
        }

        // ---------------------------------------------------------------- hosting / joining

        public string StartHost(int preferredPort)
        {
            if (Connected) return "Already connected. Leave the current session first.";
            hostTransport = new NetHostTransport();
            hostTransport.OnAccept = OnClientAccepted;
            if (!hostTransport.Start(preferredPort))
            {
                hostTransport = null;
                return "Could not open a port (tried " + preferredPort + ".." + (preferredPort + 9) + "). Is the game already hosting?";
            }
            BoundPort = hostTransport.BoundPort;
            IsHost = true;
            IsClient = false;
            LocalId = HostPlayerId;
            TeamDifficulty = PlayerPrefs.GetInt("DiffData", 1);
            winnerHandled = false;
            nextPlayerId = 2;
            Players.Clear();
            connByPlayerId.Clear();
            playerIdByConn.Clear();
            RegisterPlayer(HostPlayerId, LocalName, LocalColorIndex, true);
            HostName = LocalName;
            TeamDay = 1;
            if (ChatUI != null) ChatUI.AddSystem("You are hosting on port " + BoundPort + ". Friends join with your ZeroTier IP.");
            return "";
        }

        public void ConnectToHost(string ip, int port)
        {
            if (Connected) return;
            if (string.IsNullOrEmpty(ip)) ip = "127.0.0.1";
            string hostIp = ip.Trim();
            // Run the blocking connect off the main thread.
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    TcpClient tcp = new TcpClient();
                    tcp.Connect(hostIp, port);
                    NetConnection conn = new NetConnection();
                    conn.Init(tcp);
                    // Hand over on the main thread next Update via a pending field.
                    pendingServerConn = conn;
                    pendingConnectError = "";
                }
                catch (Exception e)
                {
                    pendingConnectError = "Connect failed (" + e.GetType().Name + "): check the host IP/port and that you share a ZeroTier network.";
                    pendingServerConn = null;
                }
            });
        }

        private NetConnection pendingServerConn;
        private string pendingConnectError = "";

        private void OnClientAccepted(NetConnection conn)
        {
            // Handled list-wise in Update; nothing thread-sensitive here.
        }

        public void LeaveSession(bool notifyPeers)
        {
            if (IsHost)
            {
                if (notifyPeers) Broadcast(MpMsg.Join("HOST_END"));
            }
            else if (IsClient && serverConn != null && notifyPeers)
            {
                serverConn.SendLine(MpMsg.Join("BYE", LocalId.ToString()));
            }
            StopAllTransports();
            IsHost = false;
            IsClient = false;
            LocalId = 0;
            Players.Clear();
            DestroyAllRemoteModels();
            localCaughtRespawning = false;
            spectatorLocal = false;
            winnerHandled = false;
            if (ChatUI != null) ChatUI.AddSystem("Disconnected.");
            if (LobbyUI != null) LobbyUI.Refresh();
        }

        private void StopAllTransports()
        {
            if (hostTransport != null)
            {
                hostTransport.Stop();
                hostTransport = null;
            }
            if (serverConn != null)
            {
                serverConn.Close();
                serverConn = null;
            }
            pendingServerConn = null;
        }

        // ---------------------------------------------------------------- roster / models

        public MpPlayerInfo RegisterPlayer(int id, string name, int colorIndex, bool isLocal)
        {
            MpPlayerInfo info;
            if (Players.TryGetValue(id, out info))
            {
                info.Name = name;
                info.ColorIndex = colorIndex;
                return info;
            }
            info = new MpPlayerInfo();
            info.Id = id;
            info.Name = name;
            info.ColorIndex = colorIndex;
            info.IsLocal = isLocal;
            info.SpawnedAt = Time.time;
            Players[id] = info;
            return info;
        }

        public MpPlayerModel EnsureModel(MpPlayerInfo info)
        {
            if (info == null || info.IsLocal) return null;
            if (!IsInGameScene) return null;
            if (info.Model == null)
            {
                info.Model = MpPlayerModel.Build(info, GetRemoteRoot());
            }
            if (info.Model != null)
            {
                info.Model.ApplyInfoVisuals();
                info.Model.SetDown(info.CaughtToday && !info.Spectator, true);
            }
            return info.Model;
        }

        public GameObject GetRemoteRoot()
        {
            if (RemotePlayersRoot == null)
            {
                RemotePlayersRoot = new GameObject("MP_RemotePlayers");
                SceneManager.MoveGameObjectToScene(RemotePlayersRoot, SceneManager.GetActiveScene());
            }
            return RemotePlayersRoot;
        }

        public void DestroyAllRemoteModels()
        {
            foreach (MpPlayerInfo info in Players.Values)
            {
                if (info.Model != null)
                {
                    Destroy(info.Model.gameObject);
                    info.Model = null;
                }
            }
            if (RemotePlayersRoot != null)
            {
                Destroy(RemotePlayersRoot);
                RemotePlayersRoot = null;
            }
        }

        public bool TryGetPlayer(int id, out MpPlayerInfo info)
        {
            return Players.TryGetValue(id, out info);
        }

        public Transform GetPlayerTransform(int id)
        {
            MpPlayerInfo info;
            if (!Players.TryGetValue(id, out info)) return null;
            if (info.IsLocal) return LocalPlayerObj != null ? LocalPlayerObj.transform : null;
            if (info.Model != null) return info.Model.transform;
            return null;
        }

        public Transform GetPlayerEyeTransform(int id)
        {
            MpPlayerInfo info;
            if (!Players.TryGetValue(id, out info)) return null;
            if (info.IsLocal)
            {
                GameObject cam = GameObject.Find("Main Camera");
                return cam != null ? cam.transform : GetPlayerTransform(id);
            }
            if (info.Model != null) return info.Model.EyeProxy;
            return GetPlayerTransform(id);
        }

        public bool IsPlayerAliveTargetable(int id)
        {
            MpPlayerInfo info;
            if (!Players.TryGetValue(id, out info)) return false;
            if (info.Spectator) return false;
            if (Time.time < localInvulnerableUntil && info.IsLocal) return false;
            return true;
        }

        public string GetPlayerDisplayName(int id)
        {
            MpPlayerInfo info;
            if (Players.TryGetValue(id, out info)) return info.Name;
            return "Player " + id;
        }

        // ---------------------------------------------------------------- sending

        public void SendToHost(string line)
        {
            if (IsClient && serverConn != null) serverConn.SendLine(line);
        }

        public void SendToPlayer(int id, string line)
        {
            if (!IsHost) return;
            NetConnection conn;
            if (connByPlayerId.TryGetValue(id, out conn)) conn.SendLine(line);
        }

        public void Broadcast(string line)
        {
            Broadcast(line, null);
        }

        public void Broadcast(string line, NetConnection exclude)
        {
            if (!IsHost || hostTransport == null) return;
            foreach (NetConnection c in hostTransport.SnapshotConnections())
            {
                if (exclude != null && c == exclude) continue;
                c.SendLine(line);
            }
        }

        public void SendChat(string text)
        {
            if (!Connected) return;
            string clean = MpMsg.SanitizeName(text, "");
            if (clean.Length == 0) return;
            // Keep the raw (space-trimmed) text but strip protocol breakers.
            string body = text.Trim().Replace("|", " ").Replace("\n", " ").Replace("\r", " ");
            if (body.Length > 220) body = body.Substring(0, 220);
            if (body.Length == 0) return;
            if (IsHost)
            {
                Broadcast(MpMsg.Join("CHAT", LocalId.ToString(), LocalName, body));
                if (ChatUI != null) ChatUI.AddChat(LocalId, LocalName, body);
            }
            else
            {
                SendToHost(MpMsg.Join("CHAT", LocalId.ToString(), LocalName, body));
            }
        }

        // ---------------------------------------------------------------- scene lifecycle

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CurrentScene = scene.name;
            MpUIUtil.DedupeEventSystems();
            if (scene.name == GameSceneName)
            {
                winnerHandled = false;
                if (!setupInGameRunning) StartCoroutine(SetupInGameScene());
            }
            else
            {
                // Leaving the game scene: remote models belong to that scene.
                DestroyAllRemoteModels();
                RemotePlayersRoot = null;
                LocalPlayerObj = null;
                LocalGranny = null;
                LocalPickUp = null;
            }

            if (scene.name == "EndScene" && Connected && !winnerHandled)
            {
                winnerHandled = true;
                if (IsHost)
                {
                    Broadcast(MpMsg.Join("WINNER", HostPlayerId.ToString(), LocalName));
                    if (ChatUI != null) ChatUI.AddSystem("You escaped! " + LocalName + " wins the co-op run.");
                }
                else
                {
                    SendToHost(MpMsg.Join("ESCAPE", LocalId.ToString()));
                }
            }
            if (LobbyUI != null) LobbyUI.Refresh();
        }

        private IEnumerator SetupInGameScene()
        {
            setupInGameRunning = true;
            yield return null;
            yield return null;

            LocalPlayerObj = GameObject.Find("Player");
            LocalGranny = FindObjectOfType<EnemyAIGranny>();
            LocalPickUp = FindObjectOfType<PickUp>();
            lastHitByGun = LocalGranny != null && LocalGranny.hitByGun;
            lastHitByArrow = LocalGranny != null && LocalGranny.hitByArrow;

            MpPlayerInfo self;
            if (LocalId != 0 && Players.TryGetValue(LocalId, out self)) self.IsLocal = true;

            if (IsClient)
            {
                // The host copy of Granny is authoritative; our local AI must not fight it.
                if (LocalGranny != null)
                {
                    LocalGranny.enabled = false;
                    if (LocalGranny.navComponent != null) LocalGranny.navComponent.enabled = false;
                }
                EnemyEye[] eyes = FindObjectsOfType<EnemyEye>();
                foreach (EnemyEye e in eyes) e.enabled = false;
                UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen[] clients = FindObjectsOfType<UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen>();
                // Spider AI is host-simulated on clients too.
                MonoBehaviour[] all = FindObjectsOfType<MonoBehaviour>();
                foreach (MonoBehaviour mb in all)
                {
                    if (mb != null && mb.GetType().Name == "spiderControll") mb.enabled = false;
                }
                clients = null; // (local controller obviously stays enabled)
            }

            if (GrannySync != null) GrannySync.AttachToScene(this);
            if (WorldSync != null) WorldSync.AttachToScene(this);
            if (Touch != null) Touch.AttachToScene(this);
            if (ChatUI != null) ChatUI.AttachToScene(this);

            if (IsHost)
            {
                if (Director == null) Director = GetOrAdd<MpGrannyDirector>();
                Director.AttachToScene(this);
            }
            else
            {
                Director = null;
            }

            foreach (MpPlayerInfo info in Players.Values)
            {
                if (!info.IsLocal) EnsureModel(info);
            }

            if (IsClient)
            {
                SendToHost(MpMsg.Join("READY", LocalId.ToString()));
            }
            if (IsHost)
            {
                // Clients may have entered the house before us and changed items:
                // ask everyone to re-send their current world state.
                StartCoroutine(HostRequestResyncDelayed());
            }
            ApplySpectatorLocal();
            setupInGameRunning = false;
        }

        // ---------------------------------------------------------------- main loop

        private void Update()
        {
            // Pending client connection finished on a pool thread.
            if (pendingServerConn != null)
            {
                serverConn = pendingServerConn;
                pendingServerConn = null;
                IsClient = true;
                LocalId = 0;
                serverConn.SendLine(MpMsg.Join("HELLO", ProtocolVersion, LocalName, LocalColorIndex.ToString()));
                if (ChatUI != null) ChatUI.AddSystem("Connecting to host...");
                if (LobbyUI != null) LobbyUI.RefreshStatus("Connecting...");
            }
            if (!string.IsNullOrEmpty(pendingConnectError))
            {
                if (ChatUI != null) ChatUI.AddSystem(pendingConnectError);
                if (LobbyUI != null) LobbyUI.RefreshStatus(pendingConnectError);
                pendingConnectError = "";
            }

            if (IsHost && hostTransport != null)
            {
                List<NetConnection> conns = hostTransport.SnapshotConnections();
                idsToRemove.Clear();
                foreach (NetConnection conn in conns)
                {
                    string line;
                    while (conn.Inbox.TryDequeue(out line)) HandleHostMessage(conn, line);
                    if (conn.Closed)
                    {
                        int pid;
                        if (playerIdByConn.TryGetValue(conn, out pid)) idsToRemove.Add(pid);
                        hostTransport.Remove(conn);
                    }
                }
                foreach (int pid in idsToRemove) HandlePlayerLeft(pid);
            }

            if (IsClient && serverConn != null)
            {
                string line;
                while (serverConn.Inbox.TryDequeue(out line)) HandleClientMessage(line);
                if (serverConn.Closed && IsClient)
                {
                    LeaveSession(false);
                    if (ChatUI != null)
                    {
                        ChatUI.AddSystem("Connection to host lost.");
                        ChatUI.ShowToast("Host disconnected");
                    }
                    if (IsInGameScene) SceneManager.LoadScene(MenuSceneName);
                }
            }

            if (!IsInGameScene || !Connected) return;

            stateTimer -= Time.deltaTime;
            if (stateTimer <= 0f)
            {
                stateTimer = 0.05f; // 20 Hz transform stream (LAN / ZeroTier is plenty capable)
                SendLocalState();
                if (IsHost && GrannySync != null) GrannySync.HostSendGrannyState();
            }

            pollTimer -= Time.deltaTime;
            if (pollTimer <= 0f)
            {
                pollTimer = 0.12f;
                PollLocalEvents();
            }
        }

        private void SendLocalState()
        {
            if (LocalPlayerObj == null) LocalPlayerObj = GameObject.Find("Player");
            if (LocalPlayerObj == null || LocalId == 0) return;

            Transform t = LocalPlayerObj.transform;
            Vector3 p = t.position;
            float yaw = t.eulerAngles.y;
            float pitch = 0f;
            GameObject cam = GameObject.Find("Main Camera");
            if (cam != null) pitch = cam.transform.localEulerAngles.x;
            if (pitch > 180f) pitch -= 360f;

            bool crouch = false;
            playerCrawl crawl = FindObjectOfType<playerCrawl>();
            if (crawl != null) crouch = crawl.PlayerHukarSig;

            float speed = 0f;
            CharacterController cc = LocalPlayerObj.GetComponent<CharacterController>();
            if (cc != null) speed = cc.velocity.magnitude;
            bool running = speed > 5.8f && !crouch;

            int hideMode = 0;
            if (LocalGranny != null)
            {
                if (LocalGranny.hidingUnderBed1 || LocalGranny.playerHidingUnderBed) hideMode = 1;
                if (LocalGranny.hidingUnderBed2) hideMode = 2;
                if (LocalGranny.hidingUnderBed3) hideMode = 3;
                if (LocalGranny.hidingInCoffin4 || LocalGranny.playerHidingInCoffin) hideMode = 4;
                if (LocalGranny.hidingInCoffinBY || LocalGranny.playerHidingInCoffinBackyard) hideMode = 5;
                if (LocalGranny.hidingInCar || LocalGranny.playerHidingInCar) hideMode = 6;
                if (LocalGranny.playerHiding) hideMode = 7;
            }

            string msg = MpMsg.Join("STATE", LocalId.ToString(),
                MpMsg.F(p.x), MpMsg.F(p.y), MpMsg.F(p.z),
                MpMsg.F(yaw), MpMsg.F(pitch),
                crouch ? "1" : "0", MpMsg.F(speed), running ? "1" : "0", hideMode.ToString());
            if (IsHost) Broadcast(msg);
            else SendToHost(msg);

            // Store our own state locally too (director / eye consult it).
            MpPlayerInfo self;
            if (Players.TryGetValue(LocalId, out self))
            {
                self.Pos = p; self.Yaw = yaw; self.Pitch = pitch;
                self.Crouch = crouch; self.Speed = speed; self.Running = running;
                self.HideMode = hideMode; self.LastStateAt = Time.time;
            }
        }

        private void PollLocalEvents()
        {
            if (LocalGranny == null) return;

            // Crossbow / shotgun stun happened on MY copy? Tell the host so its
            // authoritative Granny gets stunned too (and then synced to everyone).
            bool gunNow = LocalGranny.hitByGun;
            bool arrowNow = LocalGranny.hitByArrow;
            if (IsClient)
            {
                if (gunNow && !lastHitByGun)
                {
                    SendToHost(MpMsg.Join("STUN", LocalId.ToString(), "gun",
                        MpMsg.F(LocalPlayerObj != null ? LocalPlayerObj.transform.position.x : 0f),
                        MpMsg.F(LocalPlayerObj != null ? LocalPlayerObj.transform.position.y : 0f),
                        MpMsg.F(LocalPlayerObj != null ? LocalPlayerObj.transform.position.z : 0f)));
                }
                if (arrowNow && !lastHitByArrow)
                {
                    SendToHost(MpMsg.Join("STUN", LocalId.ToString(), "arrow",
                        MpMsg.F(LocalPlayerObj != null ? LocalPlayerObj.transform.position.x : 0f),
                        MpMsg.F(LocalPlayerObj != null ? LocalPlayerObj.transform.position.y : 0f),
                        MpMsg.F(LocalPlayerObj != null ? LocalPlayerObj.transform.position.z : 0f)));
                }
            }
            lastHitByGun = gunNow;
            lastHitByArrow = arrowNow;

            // Backup catch detector for clients (patched endDay is the primary path).
            if (IsClient && LocalPlayerObj != null)
            {
                UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen ctrl =
                    LocalPlayerObj.GetComponent<UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen>();
                if (ctrl != null && ctrl.playerGetCaught && !localCaughtRespawning
                    && Time.time - lastLocalCaughtReport > 4f)
                {
                    OnLocalPlayerCaught("granny");
                }
            }
        }

        private void HandlePlayerLeft(int playerId)
        {
            NetConnection conn;
            if (connByPlayerId.TryGetValue(playerId, out conn))
            {
                playerIdByConn.Remove(conn);
                connByPlayerId.Remove(playerId);
            }
            MpPlayerInfo info;
            if (Players.TryGetValue(playerId, out info))
            {
                if (info.Model != null) { Destroy(info.Model.gameObject); info.Model = null; }
                Players.Remove(playerId);
            }
            Broadcast(MpMsg.Join("PLAYER_LEAVE", playerId.ToString()));
            if (ChatUI != null) ChatUI.AddSystem("A player left the game.");
            if (Director != null) Director.RefreshTargets();
            if (LobbyUI != null) LobbyUI.Refresh();
        }

        // ---------------------------------------------------------------- host-side messages

        private void HandleHostMessage(NetConnection conn, string line)
        {
            string[] p = MpMsg.Split(line);
            if (p.Length == 0) return;
            string type = p[0];

            if (type == "HELLO")
            {
                if (p.Length < 4) return;
                if (p[1] != ProtocolVersion)
                {
                    conn.SendLine(MpMsg.Join("REJECT", "Version mismatch. Both players need the same Granny MP build."));
                    conn.Close();
                    return;
                }
                string name = MpMsg.SanitizeName(p[2], "Player");
                int wishedColor;
                if (!MpMsg.TryInt(p[3], out wishedColor)) wishedColor = 0;

                int id = nextPlayerId++;
                int color = wishedColor;
                // First free colour at/after the wish.
                for (int tries = 0; tries < MpPlayerModel.PaletteSize; tries++)
                {
                    int candidate = ((wishedColor + tries) % MpPlayerModel.PaletteSize + MpPlayerModel.PaletteSize) % MpPlayerModel.PaletteSize;
                    bool taken = false;
                    foreach (MpPlayerInfo other in Players.Values) if (other.ColorIndex == candidate && !other.IsLocal) taken = true;
                    foreach (MpPlayerInfo other in Players.Values) if (other.ColorIndex == candidate && other.IsLocal && other.Id != HostPlayerId) taken = true;
                    if (!taken) { color = candidate; break; }
                }

                MpPlayerInfo info = RegisterPlayer(id, name, color, false);
                info.SpawnedAt = Time.time;
                connByPlayerId[id] = conn;
                playerIdByConn[conn] = id;

                conn.SendLine(MpMsg.Join("WELCOME", id.ToString(), LocalName, color.ToString(),
                    TeamDifficulty.ToString(), TeamDay.ToString(), LocalColorIndex.ToString()));
                foreach (MpPlayerInfo other in Players.Values)
                {
                    if (other.Id == id) continue;
                    conn.SendLine(MpMsg.Join("ROSTER", other.Id.ToString(), other.Name, other.ColorIndex.ToString(),
                        other.Spectator ? "1" : "0"));
                }
                Broadcast(MpMsg.Join("PLAYER_JOIN", id.ToString(), name, color.ToString()), conn);
                if (ChatUI != null) ChatUI.AddSystem(name + " joined the game.");
                if (LobbyUI != null) LobbyUI.Refresh();
                return;
            }

            int fromId;
            if (!playerIdByConn.TryGetValue(conn, out fromId)) return; // unknown connection: ignore gameplay traffic

            if (type == "BYE")
            {
                HandlePlayerLeft(fromId);
                conn.Close();
            }
            else if (type == "STATE" && p.Length >= 11)
            {
                ApplyStateMessage(p);
                Broadcast(line, conn); // relay verbatim to everyone else
            }
            else if (type == "CHAT" && p.Length >= 4)
            {
                string body = string.Join(" ", p, 3, p.Length - 3);
                Broadcast(MpMsg.Join("CHAT", fromId.ToString(), GetPlayerDisplayName(fromId), body), conn);
                if (ChatUI != null) ChatUI.AddChat(fromId, GetPlayerDisplayName(fromId), body);
            }
            else if (type == "READY")
            {
                // Client has loaded the game scene: give it the world snapshot,
                // everyone's latest positions, and a spawn point.
                MpPlayerInfo info;
                if (Players.TryGetValue(fromId, out info))
                {
                    foreach (MpPlayerInfo other in Players.Values)
                    {
                        if (other.Id == fromId) continue;
                        if (other.LastStateAt <= 0f) continue; // never streamed yet (e.g. host still in Menu)
                        if (Time.time - other.LastStateAt > 30f && other.Id != HostPlayerId) continue;
                        conn.SendLine(MpMsg.Join("STATE", other.Id.ToString(),
                            MpMsg.F(other.Pos.x), MpMsg.F(other.Pos.y), MpMsg.F(other.Pos.z),
                            MpMsg.F(other.Yaw), MpMsg.F(other.Pitch),
                            other.Crouch ? "1" : "0", MpMsg.F(other.Speed), other.Running ? "1" : "0", other.HideMode.ToString()));
                        conn.SendLine(MpMsg.Join("ROSTER", other.Id.ToString(), other.Name, other.ColorIndex.ToString(), other.Spectator ? "1" : "0"));
                    }
                    Vector3 spawnPos;
                    float spawnYaw;
                    GetSpawnPointForPlayer(fromId, out spawnPos, out spawnYaw);
                    conn.SendLine(MpMsg.Join("RESPAWN", fromId.ToString(), MpMsg.F(spawnPos.x), MpMsg.F(spawnPos.y), MpMsg.F(spawnPos.z), MpMsg.F(spawnYaw)));
                    if (WorldSync != null) StartCoroutine(WorldSync.SendSnapshotDelayed(conn, 0.4f));
                    if (GrannySync != null) GrannySync.HostSendGrannyStateTo(conn);
                }
            }
            else if (type == "NOISE" && p.Length >= 6)
            {
                float x, y, z; int kind;
                if (MpMsg.TryFloat(p[3], out x) && MpMsg.TryFloat(p[4], out y) && MpMsg.TryFloat(p[5], out z) && MpMsg.TryInt(p[2], out kind))
                {
                    if (Director != null) Director.OnNoise(fromId, new Vector3(x, y, z), kind);
                }
            }
            else if (type == "STUN" && p.Length >= 6)
            {
                if (Director != null) Director.OnRemoteStun(fromId, p[2]);
                else if (LocalGranny != null)
                {
                    if (p[2] == "gun") LocalGranny.hitByGun = true;
                    else if (p[2] == "arrow") LocalGranny.hitByArrow = true;
                }
            }
            else if (type == "CAUGHT")
            {
                string reason = p.Length > 2 ? p[2] : "granny";
                RegisterCaught(fromId, reason, false);
            }
            else if (type == "ESCAPE")
            {
                Broadcast(MpMsg.Join("WINNER", fromId.ToString(), GetPlayerDisplayName(fromId)));
                if (ChatUI != null) ChatUI.AddSystem(GetPlayerDisplayName(fromId) + " escaped!");
            }
            else if (type == "ITEM" || type == "DOOR" || type == "TRAP" || type == "TRAPDEL")
            {
                if (WorldSync != null) WorldSync.OnHostRelay(p, fromId, conn);
                else Broadcast(line, conn);
            }
            else if (type == "RESYNC")
            {
                if (WorldSync != null) StartCoroutine(WorldSync.SendSnapshotDelayed(conn, 0.1f));
            }
        }

        // ---------------------------------------------------------------- client-side messages

        private void HandleClientMessage(string line)
        {
            string[] p = MpMsg.Split(line);
            if (p.Length == 0) return;
            string type = p[0];

            if (type == "WELCOME" && p.Length >= 6)
            {
                int id, color, diff, day;
                if (MpMsg.TryInt(p[1], out id)) LocalId = id;
                HostName = p[2];
                if (MpMsg.TryInt(p[3], out color)) LocalColorIndex = color;
                if (MpMsg.TryInt(p[4], out diff)) TeamDifficulty = diff;
                if (MpMsg.TryInt(p[5], out day)) TeamDay = day;
                PlayerPrefs.SetInt("DiffData", TeamDifficulty);
                PlayerPrefs.SetInt("MPColorIndex", LocalColorIndex);
                PlayerPrefs.Save();
                RegisterPlayer(LocalId, LocalName, LocalColorIndex, true);
                int hostColor = 0;
                if (p.Length >= 7) MpMsg.TryInt(p[6], out hostColor);
                RegisterPlayer(HostPlayerId, HostName, hostColor, false);
                if (ChatUI != null) ChatUI.AddSystem("Connected! Host: " + HostName + ". Loading the house...");
                if (LobbyUI != null) LobbyUI.Refresh();
                SceneManager.LoadScene(GameSceneName);
            }
            else if (type == "REJECT")
            {
                string why = p.Length > 1 ? p[1] : "Rejected by host.";
                if (LobbyUI != null) LobbyUI.RefreshStatus(why);
                if (ChatUI != null) ChatUI.AddSystem(why);
                LeaveSession(false);
            }
            else if (type == "ROSTER" && p.Length >= 5)
            {
                int id, color;
                if (!MpMsg.TryInt(p[1], out id) || !MpMsg.TryInt(p[2 + 1], out color)) return;
                MpPlayerInfo info = RegisterPlayer(id, p[2], color, id == LocalId);
                int spec;
                if (MpMsg.TryInt(p[4], out spec)) info.Spectator = spec == 1;
                if (!info.IsLocal) EnsureModel(info);
                if (LobbyUI != null) LobbyUI.Refresh();
            }
            else if (type == "PLAYER_JOIN" && p.Length >= 4)
            {
                int id, color;
                if (!MpMsg.TryInt(p[1], out id) || !MpMsg.TryInt(p[3], out color)) return;
                MpPlayerInfo info = RegisterPlayer(id, p[2], color, id == LocalId);
                EnsureModel(info);
                if (ChatUI != null) ChatUI.AddSystem(info.Name + " joined the game.");
                if (LobbyUI != null) LobbyUI.Refresh();
            }
            else if (type == "PLAYER_LEAVE" && p.Length >= 2)
            {
                int id;
                if (!MpMsg.TryInt(p[1], out id)) return;
                MpPlayerInfo info;
                if (Players.TryGetValue(id, out info))
                {
                    if (info.Model != null) { Destroy(info.Model.gameObject); info.Model = null; }
                    Players.Remove(id);
                }
                if (LobbyUI != null) LobbyUI.Refresh();
            }
            else if (type == "STATE" && p.Length >= 11)
            {
                ApplyStateMessage(p);
            }
            else if (type == "GRANNY" || type == "SPIDER")
            {
                if (GrannySync != null) GrannySync.ApplyActorMessage(p);
            }
            else if (type == "CHAT" && p.Length >= 4)
            {
                int id;
                if (!MpMsg.TryInt(p[1], out id)) id = 0;
                string body = string.Join(" ", p, 3, p.Length - 3);
                if (ChatUI != null) ChatUI.AddChat(id, p[2], body);
            }
            else if (type == "CAUGHTYOU" && p.Length >= 3)
            {
                int id;
                if (MpMsg.TryInt(p[1], out id) && id == LocalId)
                {
                    OnHostSaysICaughtYou(p[2]);
                }
            }
            else if (type == "CAUGHT_NOTICE" && p.Length >= 4)
            {
                int id, count;
                if (!MpMsg.TryInt(p[1], out id)) return;
                if (!MpMsg.TryInt(p[3], out count)) count = 0;
                MpPlayerInfo info;
                if (Players.TryGetValue(id, out info))
                {
                    info.CaughtCount = count;
                    if (info.Model != null) info.Model.SetDown(true, false);
                    if (ChatUI != null)
                    {
                        ChatUI.AddSystem(info.Name + " was caught by Granny! (caught x" + count + ")");
                        if (id == LocalId) ChatUI.ShowToast("Granny caught you!");
                        else ChatUI.ShowToast(info.Name + " was caught!");
                    }
                }
            }
            else if (type == "RESPAWN" && p.Length >= 6)
            {
                int id;
                if (!MpMsg.TryInt(p[1], out id) || id != LocalId) return;
                if (Time.time - lastLocalCaughtReport < 2.5f && localCaughtRespawning) return; // already handling it locally
                float x, y, z, yaw;
                if (MpMsg.TryFloat(p[2], out x) && MpMsg.TryFloat(p[3], out y) && MpMsg.TryFloat(p[4], out z) && MpMsg.TryFloat(p[5], out yaw))
                {
                    StartCoroutine(RespawnLocalPlayer(new Vector3(x, y, z), yaw));
                }
            }
            else if (type == "DAY_START" && p.Length >= 2)
            {
                int day;
                if (MpMsg.TryInt(p[1], out day)) TeamDay = day;
                StartCoroutine(TeamDayEndLocal(1.2f));
            }
            else if (type == "SPECTATE" && p.Length >= 3)
            {
                int id, on;
                if (!MpMsg.TryInt(p[1], out id) || !MpMsg.TryInt(p[2], out on)) return;
                MpPlayerInfo info;
                if (Players.TryGetValue(id, out info))
                {
                    info.Spectator = on == 1;
                    if (info.Model != null) info.Model.ApplyInfoVisuals();
                }
                if (id == LocalId)
                {
                    spectatorLocal = on == 1;
                    ApplySpectatorLocal();
                    if (ChatUI != null)
                    {
                        ChatUI.AddSystem(spectatorLocal
                            ? "You were caught 5 times - you are spectating until the next day. Chat still works!"
                            : "You are back in the game!");
                    }
                }
                if (LobbyUI != null) LobbyUI.Refresh();
            }
            else if (type == "WINNER")
            {
                string who = p.Length > 2 ? p[2] : "Someone";
                if (ChatUI != null)
                {
                    ChatUI.AddSystem(who + " escaped the house! Everyone wins this run.");
                    ChatUI.ShowToast(who + " escaped!");
                }
                winnerHandled = true;
                if (CurrentScene != "EndScene") SceneManager.LoadScene("EndScene");
            }
            else if (type == "LOADSCENE" && p.Length >= 2)
            {
                if (!IsInGameScene) SceneManager.LoadScene(p[1]);
            }
            else if (type == "HOST_END")
            {
                if (ChatUI != null)
                {
                    ChatUI.AddSystem("The host ended the session.");
                    ChatUI.ShowToast("Host disconnected");
                }
                LeaveSession(false);
                if (IsInGameScene) SceneManager.LoadScene(MenuSceneName);
            }
            else if (type == "RESYNC")
            {
                if (WorldSync != null) WorldSync.SendAllToHost();
            }
            else if (type == "ITEM" || type == "SNAPBEGIN" || type == "SNAPEND" || type == "DOOR" || type == "TRAP" || type == "TRAPDEL")
            {
                if (WorldSync != null) WorldSync.ApplyRemote(p);
            }
        }

        private void ApplyStateMessage(string[] p)
        {
            int id;
            if (!MpMsg.TryInt(p[1], out id)) return;
            MpPlayerInfo info;
            if (!Players.TryGetValue(id, out info)) return;

            float x, y, z, yaw, pitch, speed;
            if (!MpMsg.TryFloat(p[2], out x) || !MpMsg.TryFloat(p[3], out y) || !MpMsg.TryFloat(p[4], out z)) return;
            if (!MpMsg.TryFloat(p[5], out yaw)) yaw = 0f;
            if (!MpMsg.TryFloat(p[6], out pitch)) pitch = 0f;
            if (!MpMsg.TryFloat(p[8], out speed)) speed = 0f;
            int hideMode;
            if (!MpMsg.TryInt(p[10], out hideMode)) hideMode = 0;

            Vector3 oldPos = info.Pos;
            bool hadPos = info.LastStateAt > 0f;
            info.Pos = new Vector3(x, y, z);
            // Teleported back to the bedroom after a catch -> stand back up.
            if (info.CaughtToday && !info.IsLocal && hadPos && Vector3.Distance(oldPos, info.Pos) > 6f)
            {
                info.CaughtToday = false;
                if (info.Model != null) info.Model.SetDown(false, false);
            }
            info.Yaw = yaw;
            info.Pitch = pitch;
            info.Crouch = p[7] == "1";
            info.Speed = speed;
            info.Running = p[9] == "1";
            info.HideMode = hideMode;
            info.LastStateAt = Time.time;

            if (!info.IsLocal)
            {
                MpPlayerModel model = EnsureModel(info);
                if (model != null) model.SetState(info.Pos, info.Yaw, info.Pitch, info.Crouch, info.Speed, info.Running, info.HideMode);
            }
        }

        // ---------------------------------------------------------------- co-op rules

        /// <summary>
        /// Called from patched original scripts (endDay / playerCaughtUnderBed)
        /// whenever the LOCAL player is caught. In multiplayer this becomes a
        /// per-player respawn instead of ending everyone's day.
        /// </summary>
        public void OnLocalPlayerCaught(string reason)
        {
            if (!Connected || !IsInGameScene) return;
            if (Time.time - lastLocalCaughtReport < 1.5f) return;
            lastLocalCaughtReport = Time.time;

            if (IsHost)
            {
                RegisterCaught(LocalId, reason, true);
            }
            else
            {
                SendToHost(MpMsg.Join("CAUGHT", LocalId.ToString(), reason));
                Vector3 pos; float yaw;
                GetSpawnPointForPlayer(LocalId, out pos, out yaw);
                StartCoroutine(RespawnLocalPlayer(pos, yaw));
            }
        }

        /// <summary>Host says Granny caught ME (seen on the host's authoritative copy).</summary>
        private void OnHostSaysICaughtYou(string reason)
        {
            if (localCaughtRespawning) return;
            // Reuse the original faceGranny sequence on this client (sound, FOV
            // zoom, controller stop). It ends in endDay.EndDay(), which our patch
            // routes back into OnLocalPlayerCaught -> respawn. 
            playerCaught pc = FindObjectOfType<playerCaught>();
            if (pc != null && reason != "spider" && reason != "bed")
            {
                StartCoroutine(pc.faceGranny());
                // faceGranny ends the day itself; make sure the host hears about
                // it even if the patched EndDay path is bypassed for any reason.
                StartCoroutine(ReportCaughtDelayed(reason, 1.2f));
                return;
            }
            // Bed / spider / fallback: report + respawn directly.
            lastLocalCaughtReport = Time.time;
            SendToHost(MpMsg.Join("CAUGHT", LocalId.ToString(), reason));
            Vector3 pos; float yaw;
            GetSpawnPointForPlayer(LocalId, out pos, out yaw);
            StartCoroutine(RespawnLocalPlayer(pos, yaw));
        }

        private IEnumerator ReportCaughtDelayed(string reason, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (Connected && !IsHost) SendToHost(MpMsg.Join("CAUGHT", LocalId.ToString(), reason));
        }

        /// <summary>Host-authoritative catch registration + team-wipe check.</summary>
        public void RegisterCaught(int playerId, string reason, bool caughtPlayerIsHost)
        {
            if (!IsHost) return;
            MpPlayerInfo info;
            if (!Players.TryGetValue(playerId, out info)) return;
            if (Time.time - info.LastCaughtAt < 2.5f) return; // de-duplicate double reports
            info.LastCaughtAt = Time.time;
            info.CaughtCount++;
            info.CaughtToday = true;

            Broadcast(MpMsg.Join("CAUGHT_NOTICE", playerId.ToString(), reason, info.CaughtCount.ToString()));
            if (ChatUI != null)
            {
                ChatUI.AddSystem(info.Name + " was caught by Granny! (caught x" + info.CaughtCount + ")");
                if (info.IsLocal) ChatUI.ShowToast("Granny caught you!");
            }
            if (info.Model != null) info.Model.SetDown(true, false);

            // Personal limit: caught 5 times -> spectate until the next team day.
            if (info.CaughtCount >= 5 && !info.Spectator)
            {
                info.Spectator = true;
                Broadcast(MpMsg.Join("SPECTATE", playerId.ToString(), "1"));
                if (info.IsLocal)
                {
                    spectatorLocal = true;
                    ApplySpectatorLocal();
                }
                if (ChatUI != null) ChatUI.AddSystem(info.Name + " has been caught 5 times and is spectating.");
            }
            else if (!info.IsLocal)
            {
                Vector3 pos; float yaw;
                GetSpawnPointForPlayer(playerId, out pos, out yaw);
                SendToPlayer(playerId, MpMsg.Join("RESPAWN", playerId.ToString(),
                    MpMsg.F(pos.x), MpMsg.F(pos.y), MpMsg.F(pos.z), MpMsg.F(yaw)));
            }

            if (caughtPlayerIsHost)
            {
                Vector3 pos; float yaw;
                GetSpawnPointForPlayer(playerId, out pos, out yaw);
                StartCoroutine(RespawnLocalPlayer(pos, yaw));
            }

            if (Director != null) Director.OnAnyPlayerCaught(playerId);
            if (LobbyUI != null) LobbyUI.Refresh();
            CheckTeamWipe();
        }

        private void CheckTeamWipe()
        {
            if (!IsHost) return;
            bool anyTargetable = false;
            bool allCaught = true;
            foreach (MpPlayerInfo info in Players.Values)
            {
                if (info.Spectator) continue;
                // Players still in the menu lobby don't block the day ending.
                if (CurrentScene == GameSceneName && info.LastStateAt > 0f && Time.time - info.LastStateAt > 20f && !info.IsLocal) continue;
                anyTargetable = true;
                if (!info.CaughtToday) allCaught = false;
            }
            if (anyTargetable && allCaught)
            {
                TeamDay++;
                foreach (MpPlayerInfo info in Players.Values)
                {
                    info.CaughtCount = 0;
                    if (info.Spectator)
                    {
                        info.Spectator = false;
                        Broadcast(MpMsg.Join("SPECTATE", info.Id.ToString(), "0"));
                        if (info.IsLocal) { spectatorLocal = false; ApplySpectatorLocal(); }
                    }
                }
                Broadcast(MpMsg.Join("DAY_START", TeamDay.ToString()));
                if (ChatUI != null) ChatUI.AddSystem("Everyone was caught! Day " + TeamDay + " begins for the whole team.");
                StartCoroutine(TeamDayEndLocal(1.5f));
            }
        }

        /// <summary>
        /// Runs the ORIGINAL end-day reset (items back, doors closed, day counter
        /// incremented by startNewDay) on this machine, synchronised by the host.
        /// </summary>
        public IEnumerator TeamDayEndLocal(float delay)
        {
            yield return new WaitForSeconds(delay);
            foreach (MpPlayerInfo info in Players.Values) info.CaughtToday = false;
            if (spectatorLocal) { spectatorLocal = false; ApplySpectatorLocal(); }

            endDay ed = FindObjectOfType<endDay>();
            startNewDay snd = FindObjectOfType<startNewDay>();
            if (snd != null)
            {
                // startNewDay.newDay() increments daysCounter; line it up with the host day.
                snd.daysCounter = TeamDay - 1;
            }
            if (ed != null)
            {
                ed.mpTeamDayEnd = true;
                StartCoroutine(ed.EndDay());
                StartCoroutine(ClearTeamDayFlag(ed, 6f));
            }
            if (IsHost)
            {
                StartCoroutine(HostResyncAfterDay());
            }
            if (LobbyUI != null) LobbyUI.Refresh();
        }

        private IEnumerator ClearTeamDayFlag(endDay ed, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (ed != null) ed.mpTeamDayEnd = false;
        }

        private IEnumerator HostRequestResyncDelayed()
        {
            yield return new WaitForSeconds(1.2f);
            if (!IsHost) yield break;
            foreach (NetConnection conn in connByPlayerId.Values) conn.SendLine("RESYNC");
        }

        private IEnumerator HostResyncAfterDay()
        {
            yield return new WaitForSeconds(3f);
            if (WorldSync != null) WorldSync.BroadcastSnapshot();
        }

        public IEnumerator RespawnLocalPlayer(Vector3 pos, float yaw)
        {
            if (localCaughtRespawning) yield break;
            localCaughtRespawning = true;
            localInvulnerableUntil = Time.time + 4f;

            // Fade out/in with our own overlay (no scene dependencies).
            if (ChatUI != null) StartCoroutine(ChatUI.FadeBlack(1f, 0.35f));

            // Drop whatever we are holding where we were caught (original behaviour).
            if (LocalPickUp != null)
            {
                LocalPickUp.playerTaken = false;
                LocalPickUp.dropObject = true;
            }

            yield return new WaitForSeconds(0.5f);

            if (LocalPlayerObj == null) LocalPlayerObj = GameObject.Find("Player");
            if (LocalPlayerObj != null)
            {
                CharacterController cc = LocalPlayerObj.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                LocalPlayerObj.transform.position = pos;
                LocalPlayerObj.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                if (cc != null) cc.enabled = true;
                LocalPlayerObj.SetActive(true);

                UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen ctrl =
                    LocalPlayerObj.GetComponent<UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen>();
                if (ctrl != null)
                {
                    ctrl.playerGetCaught = false;
                    if (ctrl.m_WalkSpeed < 0.1f) ctrl.m_WalkSpeed = 6f;
                }
                playerCaught pc = LocalPlayerObj.GetComponent<playerCaught>();
                if (pc != null) { pc.grannyTakePlayer = false; pc.soundPlaying = false; }
            }

            GameObject cam = GameObject.Find("Main Camera");
            if (cam != null)
            {
                Camera c = cam.GetComponent<Camera>();
                if (c != null) c.fieldOfView = 60f;
            }

            MpPlayerInfo self;
            if (Players.TryGetValue(LocalId, out self))
            {
                self.CaughtToday = false;
                self.Pos = pos;
            }
            if (ChatUI != null) ChatUI.FadeBlack(0f, 0.6f);
            yield return new WaitForSeconds(0.4f);
            localCaughtRespawning = false;
        }

        public void GetSpawnPointForPlayer(int playerId, out Vector3 pos, out float yaw)
        {
            GameObject spawn = GameObject.Find("PlayerStartPos");
            if (spawn == null) spawn = GameObject.Find("PlayerSpawn");
            if (spawn != null)
            {
                pos = spawn.transform.position;
                yaw = spawn.transform.eulerAngles.y;
            }
            else
            {
                pos = new Vector3(13.75f, 20.41f, -7.16f);
                yaw = 90f;
            }
            // Stagger joiners a little so bodies don't overlap in the bedroom.
            int slot = 0;
            foreach (int id in Players.Keys) { if (id < playerId) slot++; }
            if (slot > 0) pos += new Vector3(slot * 1.4f, 0f, slot * 0.6f);
        }

        private void ApplySpectatorLocal()
        {
            if (LocalPlayerObj == null) return;
            UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen ctrl =
                LocalPlayerObj.GetComponent<UnityStandardAssets.Characters.FirstPerson.FirstPersonController_Egen>();
            if (ctrl != null) ctrl.enabled = !spectatorLocal;
            CharacterController cc = LocalPlayerObj.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = !spectatorLocal;
        }

        public void SetSpectatorLocalFromUi(bool on)
        {
            spectatorLocal = on;
            ApplySpectatorLocal();
        }

        // ---------------------------------------------------------------- misc helpers

        /// <summary>IPv4 candidates for the lobby, ZeroTier interfaces first.</summary>
        public static List<string> GetLocalIpCandidates()
        {
            List<string> zt = new List<string>();
            List<string> lan = new List<string>();
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    string name = (nic.Name ?? "") + " " + (nic.Description ?? "");
                    bool isZT = name.IndexOf("ZeroTier", StringComparison.OrdinalIgnoreCase) >= 0;
                    foreach (IPAddress addr in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (addr.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = addr.ToString();
                        if (ip == "127.0.0.1") continue;
                        if (isZT) zt.Add(ip);
                        else lan.Add(ip);
                    }
                }
            }
            catch (Exception) { }
            zt.AddRange(lan);
            return zt;
        }

        public void HostStartGame()
        {
            if (!IsHost) return;
            Broadcast(MpMsg.Join("LOADSCENE", GameSceneName));
            SceneManager.LoadScene(GameSceneName);
        }

        public void ReportNoise(Vector3 pos, int kind)
        {
            // kind: 1 footsteps/running, 2 dropped object, 3 thrown object, 4 gunshot, 5 crossbow
            if (!Connected) return;
            string msg = MpMsg.Join("NOISE", LocalId.ToString(), kind.ToString(),
                MpMsg.F(pos.x), MpMsg.F(pos.y), MpMsg.F(pos.z));
            if (IsHost)
            {
                if (Director != null) Director.OnNoise(LocalId, pos, kind);
            }
            else SendToHost(msg);
        }

        public void OnApplicationPause(bool paused)
        {
            // Phones love killing backgrounded sockets; nothing to do - TCP will
            // surface a clean disconnect and the lobby explains what happened.
        }
    }
}
