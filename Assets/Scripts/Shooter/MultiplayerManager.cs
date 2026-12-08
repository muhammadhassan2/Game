using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Multiplayer;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace Shooter
{
    /// <summary>
    /// Multiplayer rooms: hosting, joining, the team lobby, the 3 v 3 match HUD and results.
    /// One player hosts a room; up to five others join it by the host's address.
    /// </summary>
    public class MultiplayerManager : MonoBehaviour
    {
        public static MultiplayerManager Instance { get; private set; }
        public static string LocalName = "Player";
        public const int TeamSize = 3;
        public const ushort Port = 7777;

        [Header("Assigned by the scene builder")]
        public GameObject netPlayerPrefab;
        public GameObject netMatchPrefab;
        public GameObject corpsePrefab;

        private enum Screen { Entry, Connecting, Room }

        private Screen screen = Screen.Entry;
        private bool active;
        private bool prepared;
        private bool matchMenuOpen;
        private string addressText = "127.0.0.1";
        private string codeText = "";
        private string roomCode = "";
        private string onlineProfile;
        private bool onlineBusy;
        /// <summary>
        /// How this PC reaches the online relay. Web sockets (WSS) is the default because it works on
        /// networks that block the relay's UDP traffic; start with -mpUdp to use DTLS over UDP instead.
        /// </summary>
        private RelayProtocol relayProtocol = RelayProtocol.WSS;
        private ISession session;
        private string status = "";
        private string localAddress = "";
        private float connectStartedAt;
        private bool leaving;
        private readonly List<FeedLine> feed = new List<FeedLine>();

        // Automation for testing from the command line.
        private bool botMode;
        private bool autoStart;
        private float autoStartAt = -1f;
        private float botAngle;

        private GUIStyle titleStyle, headingStyle, bodyStyle, smallStyle, buttonStyle, centreStyle, fieldStyle;
        private Texture2D white;
        private float uiWidth;
        private static readonly Color Accent = new Color(1f, 0.62f, 0.16f);
        private static readonly Color AlphaColour = new Color(0.35f, 0.65f, 1f);
        private static readonly Color BravoColour = new Color(1f, 0.45f, 0.35f);

        private struct FeedLine
        {
            public string text;
            public Color colour;
            public float until;
        }

        private static NetworkManager Network => NetworkManager.Singleton;
        public static bool Connected => Network != null && Network.IsListening && NetPlayer.Local != null;
        public static bool InMatch => Connected && NetMatch.Instance != null && NetMatch.Instance.IsPlaying;

        // ---------- Lifecycle ----------

        private void Awake()
        {
            Instance = this;
            LocalName = PlayerPrefs.GetString("Kingfisher.PlayerName", "Player" + Random.Range(10, 99));
            localAddress = FindLocalAddress();
        }

        private void Start()
        {
            // Optional command-line switches, used for automated tests:
            //   -mpHost [-mpAutoStart]   host a room (and start the match once a second player joins)
            //   -mpJoin <address>        join a room
            //   -mpName <name>  -mpBot   set the name; move in circles during the match
            string[] args = System.Environment.GetCommandLineArgs();
            string join = null;
            string joinCode = null;
            bool host = false;
            bool hostOnline = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-mpHost") host = true;
                else if (args[i] == "-mpHostOnline") hostOnline = true;
                else if (args[i] == "-mpJoinCode" && i + 1 < args.Length) joinCode = args[i + 1];
                else if (args[i] == "-mpProfile" && i + 1 < args.Length) onlineProfile = args[i + 1];
                else if (args[i] == "-mpUdp") relayProtocol = RelayProtocol.DTLS;
                else if (args[i] == "-mpAutoStart") autoStart = true;
                else if (args[i] == "-mpBot") botMode = true;
                else if (args[i] == "-mpJoin" && i + 1 < args.Length) join = args[i + 1];
                else if (args[i] == "-mpName" && i + 1 < args.Length) LocalName = args[i + 1];
            }
            if (host || join != null)
            {
                Open();
                if (host) Host();
                else { addressText = join; Join(); }
            }
            else if (hostOnline || joinCode != null)
            {
                Open();
                if (hostOnline) HostOnline();
                else { codeText = joinCode; JoinOnline(); }
            }
        }

        private static string FindLocalAddress()
        {
            try
            {
                foreach (System.Net.IPAddress address in System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName()))
                    if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !System.Net.IPAddress.IsLoopback(address))
                        return address.ToString();
            }
            catch (System.Exception) { }
            return "unknown";
        }

        /// <summary>Opens the multiplayer screen from the home page.</summary>
        public void Open()
        {
            active = true;
            status = "";
            screen = Connected ? Screen.Room : Screen.Entry;
            if (MissionManager.Instance != null) MissionManager.Instance.ShowMultiplayer(false);
        }

        private void Close()
        {
            active = false;
            if (MissionManager.Instance != null) MissionManager.Instance.ShowMainMenu();
        }

        // ---------- Connecting ----------

        private bool Prepare()
        {
            if (Network == null)
            {
                status = "Networking is not set up in this scene.";
                return false;
            }
            if (!prepared)
            {
                prepared = true;
                // Unity registers network prefabs automatically; only add ours if that list is missing them.
                foreach (GameObject prefab in new[] { netPlayerPrefab, netMatchPrefab })
                    if (prefab != null && !Network.NetworkConfig.Prefabs.Contains(prefab)) Network.AddNetworkPrefab(prefab);
                Network.OnClientConnectedCallback += OnClientConnected;
                Network.OnClientDisconnectCallback += OnClientDisconnected;
                Network.OnClientStopped += _ => OnStopped();
                Network.OnServerStopped += _ => OnStopped();
            }
            PlayerPrefs.SetString("Kingfisher.PlayerName", LocalName);
            return true;
        }

        private void Host()
        {
            if (!Prepare()) return;
            UnityTransport transport = Network.GetComponent<UnityTransport>();
            transport.UseWebSockets = false;
            transport.SetConnectionData("127.0.0.1", Port, "0.0.0.0");
            Network.ConnectionApprovalCallback = Approve;
            if (!Network.StartHost())
            {
                status = "Could not host a room. Is port " + Port + " already in use?";
                return;
            }
            GameObject match = Instantiate(netMatchPrefab);
            match.GetComponent<NetworkObject>().Spawn();
            screen = Screen.Room;
            status = "";
            Debug.Log("[MP] Hosting room on port " + Port);
        }

        private void Join()
        {
            if (!Prepare()) return;
            string address = string.IsNullOrWhiteSpace(addressText) ? "127.0.0.1" : addressText.Trim();
            UnityTransport transport = Network.GetComponent<UnityTransport>();
            transport.UseWebSockets = false;
            transport.SetConnectionData(address, Port);
            if (!Network.StartClient())
            {
                status = "Could not start the connection.";
                return;
            }
            screen = Screen.Connecting;
            connectStartedAt = Time.unscaledTime;
            status = "";
            Debug.Log("[MP] Joining " + address + ":" + Port);
        }

        /// <summary>Signs in to Unity's services anonymously so a room can be relayed over the internet.</summary>
        private async System.Threading.Tasks.Task SignInAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                Debug.Log("[MP] Starting online services");
                InitializationOptions options = new InitializationOptions();
                // A separate profile lets two copies on one PC count as two different players.
                if (!string.IsNullOrEmpty(onlineProfile)) options.SetProfile(onlineProfile);
                await UnityServices.InitializeAsync(options);
            }
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
            Debug.Log("[MP] Signed in to online services");
        }

        /// <summary>Hosts a room that players anywhere can join with a short code.</summary>
        private async void HostOnline()
        {
            if (onlineBusy || !Prepare()) return;
            onlineBusy = true;
            status = "";
            screen = Screen.Connecting;
            connectStartedAt = Time.unscaledTime + 30f; // Online setup gets extra time before timing out.
            try
            {
                await SignInAsync();
                Network.ConnectionApprovalCallback = Approve;
                Network.GetComponent<UnityTransport>().UseWebSockets = relayProtocol == RelayProtocol.WSS;
                SessionOptions options = new SessionOptions { MaxPlayers = TeamSize * 2, Name = LocalName + "'s room" }
                    .WithRelayNetwork((string)null)
                    .WithNetworkOptions(new NetworkOptions { RelayProtocol = relayProtocol });
                session = await MultiplayerService.Instance.CreateSessionAsync(options);
                roomCode = session.Code;
                if (NetMatch.Instance == null)
                {
                    GameObject match = Instantiate(netMatchPrefab);
                    match.GetComponent<NetworkObject>().Spawn();
                }
                screen = Screen.Room;
                Debug.Log("[MP] Hosting online room, code " + roomCode + " via " + relayProtocol);
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[MP] Online host failed: " + exception.Message);
                status = "Could not create an online room: " + Shorten(exception.Message);
                session = null;
                roomCode = "";
                screen = Screen.Entry;
                if (Network != null && Network.IsListening) Network.Shutdown();
            }
            onlineBusy = false;
        }

        private async void JoinOnline()
        {
            if (onlineBusy || !Prepare()) return;
            string code = (codeText ?? "").Trim().ToUpperInvariant();
            if (code.Length == 0) { status = "Enter the room code first."; return; }
            onlineBusy = true;
            status = "";
            screen = Screen.Connecting;
            connectStartedAt = Time.unscaledTime + 30f;
            try
            {
                await SignInAsync();
                Debug.Log("[MP] Joining online room " + code + " via " + relayProtocol);
                Network.GetComponent<UnityTransport>().UseWebSockets = relayProtocol == RelayProtocol.WSS;
                JoinSessionOptions joinOptions = new JoinSessionOptions().WithNetworkOptions(new NetworkOptions { RelayProtocol = relayProtocol });
                session = await MultiplayerService.Instance.JoinSessionByCodeAsync(code, joinOptions);
                roomCode = session.Code;
                connectStartedAt = Time.unscaledTime;
                Debug.Log("[MP] Joined online room " + roomCode);
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[MP] Online join failed: " + exception.Message);
                status = "Could not join room " + code + ": " + Shorten(exception.Message);
                session = null;
                roomCode = "";
                screen = Screen.Entry;
                if (Network != null && Network.IsListening) Network.Shutdown();
            }
            onlineBusy = false;
        }

        private static string Shorten(string message)
        {
            if (string.IsNullOrEmpty(message)) return "unknown error";
            message = message.Replace("\n", " ").Replace("\r", " ");
            return message.Length > 150 ? message.Substring(0, 150) + "..." : message;
        }

        private void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            bool room = Network.ConnectedClientsIds.Count < TeamSize * 2;
            response.Approved = room;
            response.CreatePlayerObject = room;
            response.Reason = room ? "" : "The room is full.";
        }

        /// <summary>Server: the team with fewer players, so sides stay balanced.</summary>
        public static int PickTeam(NetPlayer joining)
        {
            int alpha = 0, bravo = 0;
            foreach (NetPlayer player in NetPlayer.All)
            {
                if (player == joining) continue;
                if (player.Team == 0) alpha++; else bravo++;
            }
            return alpha <= bravo ? 0 : 1;
        }

        private void OnClientConnected(ulong clientId)
        {
            Debug.Log("[MP] Client connected: " + clientId + " (players: " + NetPlayer.All.Count + ")");
            if (!Network.IsServer) return;

            // Someone who joins mid-match goes straight to their team's spawn.
            NetMatch match = NetMatch.Instance;
            if (match != null && match.IsPlaying)
                foreach (NetPlayer player in NetPlayer.All)
                    if (player.OwnerClientId == clientId) player.ServerResetForMatch((int)clientId);

            if (autoStart && Network.ConnectedClientsIds.Count >= 2 && autoStartAt < 0f) autoStartAt = Time.time + 2f;
        }

        private void OnClientDisconnected(ulong clientId)
        {
            Debug.Log("[MP] Client disconnected: " + clientId);
            if (Network != null && !Network.IsServer && !leaving)
            {
                string reason = Network.DisconnectReason;
                status = string.IsNullOrEmpty(reason) ? "Disconnected from the room." : reason;
            }
        }

        private void OnStopped()
        {
            bool wasInGame = MissionManager.Instance != null && MissionManager.Instance.CurrentView == MissionManager.View.MultiplayerMatch;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.NetworkMode = false;
                GameManager.Instance.SetDead(false);
            }
            matchMenuOpen = false;
            feed.Clear();
            if (session != null && !onlineBusy)
            {
                ISession closing = session;
                session = null;
                try { _ = closing.LeaveAsync(); } catch (System.Exception) { }
            }
            if (!onlineBusy) roomCode = "";
            if (screen != Screen.Entry && string.IsNullOrEmpty(status) && !leaving) status = "The room was closed.";
            screen = Screen.Entry;
            leaving = false;
            if (active && MissionManager.Instance != null && (wasInGame || MissionManager.Instance.CurrentView == MissionManager.View.Multiplayer))
                MissionManager.Instance.ShowMultiplayer(false);
        }

        private void Leave()
        {
            leaving = true;
            if (session != null)
            {
                ISession closing = session;
                session = null;
                roomCode = "";
                try { _ = closing.LeaveAsync(); } catch (System.Exception) { }
            }
            if (Network != null && Network.IsListening) Network.Shutdown();
            else OnStopped();
        }

        // ---------- Match events ----------

        public void OnPhaseChanged(NetMatch.Phase phase)
        {
            Debug.Log("[MP] Match phase: " + phase);
            BuildController.ClearAll();
            Vehicle.ResetAll();
            LootManager.ClearAll();
            if (phase == NetMatch.Phase.Playing) BeginLocalMatch();
            else
            {
                matchMenuOpen = false;
                if (GameManager.Instance != null) GameManager.Instance.SetDead(false);
                if (MissionManager.Instance != null) MissionManager.Instance.ShowMultiplayer(false);
            }
        }

        private void BeginLocalMatch()
        {
            feed.Clear();
            matchMenuOpen = false;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.ResetForMission(false);
                GameManager.Instance.NetworkMode = true;
            }
            if (EnemySpawner.Instance != null) EnemySpawner.Instance.ClearEnemies();
            if (NetMatch.Instance != null) NetMatch.Instance.ApplyMap();
            if (Killstreaks.Instance != null) Killstreaks.Instance.ResetStreak();
            if (WeaponController.Instance != null)
            {
                WeaponController.Instance.ResetAll(false);
                WeaponController.Instance.UnlockAll();
            }
            if (MissionManager.Instance != null) MissionManager.Instance.ShowMultiplayer(true);
        }

        public void AddKillFeed(string killer, string victim, int killerTeam, bool headshot)
        {
            feed.Add(new FeedLine
            {
                text = killer + (headshot ? "  [headshot]  " : "  >  ") + victim,
                colour = killerTeam == 0 ? AlphaColour : BravoColour,
                until = Time.time + 6f,
            });
            if (feed.Count > 6) feed.RemoveAt(0);
            Debug.Log("[MP] Kill: " + killer + " -> " + victim);
        }

        /// <summary>Drops a ragdoll body where a player died.</summary>
        public void SpawnCorpse(Vector3 position, Quaternion rotation, Vector3 direction, int team)
        {
            if (corpsePrefab == null) return;
            GameObject corpse = Instantiate(corpsePrefab, position, rotation);
            Enemy enemy = corpse.GetComponent<Enemy>();
            if (enemy != null) { enemy.enabled = false; Destroy(enemy); }
            NavMeshAgent agent = corpse.GetComponent<NavMeshAgent>();
            if (agent != null) agent.enabled = false;
            foreach (Collider collider in corpse.GetComponentsInChildren<Collider>()) collider.enabled = false;

            if (team == 1)
            {
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", new Color(0.78f, 0.58f, 0.42f));
                foreach (SkinnedMeshRenderer skin in corpse.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.SetPropertyBlock(block);
            }

            SoldierRig rig = corpse.GetComponent<SoldierRig>();
            if (rig != null) rig.Ragdoll(direction.normalized * 4f + Vector3.up * 1.2f);
            Destroy(corpse, 7f);
        }

        private void Update()
        {
            if (!active) return;
            Keyboard keyboard = Keyboard.current;

            if (screen == Screen.Connecting)
            {
                if (Connected && NetMatch.Instance != null)
                {
                    screen = Screen.Room;
                    Debug.Log("[MP] Joined room as " + LocalName + ", team " + NetPlayer.Local.Team);
                    if (NetMatch.Instance.IsPlaying) BeginLocalMatch();
                }
                else if (!onlineBusy && Time.unscaledTime - connectStartedAt > 10f)
                {
                    status = session != null ? "Could not connect to the online room." : "Could not reach the room at " + addressText + ".";
                    Leave();
                }
            }

            if (autoStartAt > 0f && Time.time >= autoStartAt && NetMatch.Instance != null && !NetMatch.Instance.IsPlaying)
            {
                autoStartAt = -1f;
                NetMatch.Instance.ServerStartMatch();
            }

            if (!InMatch) return;

            // Esc opens a small menu without stopping the match for everyone else.
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                matchMenuOpen = !matchMenuOpen;
                if (MissionManager.Instance != null) MissionManager.Instance.ShowMultiplayer(!matchMenuOpen);
            }

            if (botMode && PlayerController.Instance != null && NetPlayer.Local != null && !NetPlayer.Local.IsDead)
            {
                // Test bot: jog in a circle around its spawn.
                botAngle += Time.deltaTime * 0.8f;
                NetMatch.SpawnPoint(NetPlayer.Local.Team, 0, out Vector3 centre, out float yaw);
                float x = centre.x + Mathf.Cos(botAngle) * 4f;
                float z = centre.z + Mathf.Sin(botAngle) * 4f;
                PlayerController.Instance.TeleportTo(new Vector3(x, MissionManager.GroundHeight(x, z) + 0.15f, z), yaw);
            }
        }

        // ---------- GUI ----------

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            white = Texture2D.whiteTexture;
            MissionManager missions = MissionManager.Instance;
            Font title = missions != null ? missions.titleFont : null;
            Font body = missions != null ? missions.bodyFont : null;

            titleStyle = new GUIStyle(GUI.skin.label) { font = title, fontSize = 64, wordWrap = false };
            titleStyle.normal.textColor = Color.white;
            headingStyle = new GUIStyle(titleStyle) { fontSize = 40 };
            bodyStyle = new GUIStyle(GUI.skin.label) { font = body, fontSize = 30, wordWrap = true };
            bodyStyle.normal.textColor = Color.white;
            smallStyle = new GUIStyle(bodyStyle) { fontSize = 24, wordWrap = false };
            buttonStyle = new GUIStyle(bodyStyle) { fontSize = 36, wordWrap = false, alignment = TextAnchor.MiddleLeft };
            centreStyle = new GUIStyle(bodyStyle) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
            fieldStyle = new GUIStyle(GUI.skin.textField) { font = body, fontSize = 32, alignment = TextAnchor.MiddleLeft };
            fieldStyle.padding = new RectOffset(16, 16, 6, 6);
            fieldStyle.normal.textColor = Color.white;
            fieldStyle.focused.textColor = Color.white;
            fieldStyle.hover.textColor = Color.white;
        }

        private void Fill(Rect rect, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(rect, white);
            GUI.color = previous;
        }

        private void Text(Rect rect, string text, GUIStyle style, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.Label(rect, text, style);
            GUI.color = previous;
        }

        private bool Button(Rect rect, string label, bool enabled = true)
        {
            bool hover = enabled && rect.Contains(Event.current.mousePosition);
            Fill(rect, hover ? new Color(Accent.r, Accent.g, Accent.b, 0.92f) : new Color(1f, 1f, 1f, enabled ? 0.08f : 0.03f));
            Fill(new Rect(rect.x, rect.y, 6f, rect.height), enabled ? Accent : new Color(1f, 1f, 1f, 0.2f));
            Text(new Rect(rect.x + 26f, rect.y, rect.width - 36f, rect.height), label, buttonStyle,
                !enabled ? new Color(1f, 1f, 1f, 0.35f) : hover ? new Color(0.08f, 0.08f, 0.08f) : Color.white);
            if (!enabled) return false;
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                Effects.Play2D(Effects.ClickClip, 0.6f);
                return true;
            }
            return false;
        }

        private void OnGUI()
        {
            MissionManager missions = MissionManager.Instance;
            if (!active || missions == null || SettingsMenu.IsOpen) return;
            MissionManager.View view = missions.CurrentView;
            if (view != MissionManager.View.Multiplayer && view != MissionManager.View.MultiplayerMatch) return;

            EnsureStyles();
            float scale = UnityEngine.Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            uiWidth = UnityEngine.Screen.width / scale;

            if (view == MissionManager.View.MultiplayerMatch) DrawMatchHud(scale);
            else if (InMatch) DrawMatchMenu();
            else if (screen == Screen.Room && Connected) DrawRoom();
            else if (screen == Screen.Connecting) DrawConnecting();
            else DrawEntry();

            GUI.matrix = Matrix4x4.identity;
        }

        private void Backdrop(float width)
        {
            Fill(new Rect(0, 0, width, 1080f), new Color(0.03f, 0.04f, 0.04f, 0.88f));
            const int strips = 24;
            for (int i = 0; i < strips; i++)
                Fill(new Rect(width + i * 14f, 0, 14f, 1080f), new Color(0.03f, 0.04f, 0.04f, 0.88f * (1f - (i + 1f) / strips)));
        }

        private void DrawEntry()
        {
            Backdrop(1000f);
            bool named = LocalName.Trim().Length > 0;
            Text(new Rect(90, 60, 900, 36), "KINGFISHER PROTOCOL  //  MULTIPLAYER", smallStyle, Accent);
            Text(new Rect(86, 95, 900, 80), "3 v 3 TEAM DEATHMATCH", titleStyle, Color.white);
            Text(new Rect(90, 180, 860, 70),
                "One player hosts a room and the others join it. First team to " + NetMatch.ScoreLimit + " kills wins, or the team ahead after 8 minutes.",
                new GUIStyle(bodyStyle) { fontSize = 24 }, new Color(1f, 1f, 1f, 0.75f));

            Text(new Rect(90, 262, 400, 34), "YOUR NAME", smallStyle, Accent);
            LocalName = GUI.TextField(new Rect(90, 298, 520, 56), LocalName, 16, fieldStyle);

            // Online: works across the internet with a short code.
            Text(new Rect(90, 384, 800, 34), "ONLINE ROOM  -  PLAY FROM ANYWHERE", smallStyle, Accent);
            if (Button(new Rect(90, 422, 520, 64), "HOST ONLINE ROOM", named && !onlineBusy)) HostOnline();
            codeText = GUI.TextField(new Rect(90, 498, 250, 60), codeText, 12, fieldStyle).ToUpperInvariant();
            if (Button(new Rect(352, 498, 258, 60), "JOIN WITH CODE", named && !onlineBusy)) JoinOnline();
            Text(new Rect(630, 498, 360, 60), "Type the host's room code", smallStyle, new Color(1f, 1f, 1f, 0.5f));

            // Local: same Wi-Fi or cable network, no internet needed.
            Text(new Rect(90, 594, 800, 34), "LOCAL NETWORK ROOM  -  SAME WI-FI", smallStyle, Accent);
            if (Button(new Rect(90, 632, 520, 64), "HOST LOCAL ROOM", named && !onlineBusy)) Host();
            addressText = GUI.TextField(new Rect(90, 708, 250, 60), addressText, 40, fieldStyle);
            if (Button(new Rect(352, 708, 258, 60), "JOIN BY ADDRESS", named && !onlineBusy)) Join();
            Text(new Rect(630, 708, 380, 60), "Your address: " + localAddress, smallStyle, new Color(1f, 1f, 1f, 0.5f));

            if (!string.IsNullOrEmpty(status)) Text(new Rect(90, 790, 880, 110), status, new GUIStyle(bodyStyle) { fontSize = 24 }, new Color(1f, 0.5f, 0.4f));
            if (Button(new Rect(90, 930, 360, 70), "BACK")) Close();
        }

        private void DrawConnecting()
        {
            Backdrop(1000f);
            Text(new Rect(86, 115, 900, 80), "CONNECTING", titleStyle, Color.white);
            Text(new Rect(90, 210, 860, 40), onlineBusy || session != null ? "Contacting the online room service ..." : "Looking for the room at " + addressText + " ...",
                bodyStyle, new Color(1f, 1f, 1f, 0.75f));
            if (Button(new Rect(90, 930, 360, 70), "CANCEL")) Leave();
        }

        private void DrawRoom()
        {
            NetMatch match = NetMatch.Instance;
            Backdrop(1320f);
            bool host = Network.IsServer;
            bool ended = match != null && match.CurrentPhase == NetMatch.Phase.Ended;

            Text(new Rect(90, 60, 900, 36), "MULTIPLAYER ROOM  //  " + (host ? "YOU ARE THE HOST" : "JOINED"), smallStyle, Accent);
            if (ended && match != null)
            {
                string result = match.ScoreAlpha == match.ScoreBravo ? "DRAW" : match.ScoreAlpha > match.ScoreBravo ? "ALPHA WINS" : "BRAVO WINS";
                Text(new Rect(86, 95, 1200, 80), result + "   " + match.ScoreAlpha + " - " + match.ScoreBravo, titleStyle, Color.white);
            }
            else
            {
                Text(new Rect(86, 95, 1200, 80), "TEAM LOBBY", titleStyle, Color.white);
            }
            Text(new Rect(90, 180, 1200, 34),
                !string.IsNullOrEmpty(roomCode) ? "ROOM CODE:  " + roomCode + "     " + (host ? "Give this code to the other players." : "Waiting for the host to start the match.")
                    : host ? "Other players join with this address: " + localAddress + "   (port " + Port + ")" : "Waiting for the host to start the match.",
                smallStyle, new Color(1f, 1f, 1f, 0.65f));

            DrawTeam(0, new Rect(90, 250, 560, 420), ended);
            DrawTeam(1, new Rect(690, 250, 560, 420), ended);

            int players = NetPlayer.All.Count;
            if (!ended)
            {
                if (Button(new Rect(90, 720, 400, 70), "SWITCH TEAM") && NetPlayer.Local != null) NetPlayer.Local.RequestSwitchTeamRpc();
                if (host)
                {
                    if (Button(new Rect(510, 720, 400, 70), "START MATCH", players >= 1) && match != null) match.ServerStartMatch();
                    Text(new Rect(930, 720, 380, 70), players + " / " + TeamSize * 2 + " players", centreStyle, new Color(1f, 1f, 1f, 0.7f));
                }
            }
            else
            {
                Text(new Rect(90, 720, 1100, 60), "Returning to the lobby shortly...", bodyStyle, new Color(1f, 1f, 1f, 0.7f));
            }
            if (!ended && match != null && MapManager.Instance != null)
            {
                string mapName = MapManager.Instance.NameOf(match.Map);
                bool lobby = match.CurrentPhase == NetMatch.Phase.Lobby;
                if (host)
                {
                    if (Button(new Rect(90, 800, 400, 62), "MAP:   " + mapName, lobby)) match.ServerCycleMap();
                    Text(new Rect(510, 800, 700, 62), "Click to change the map for everyone", centreStyle, new Color(1f, 1f, 1f, 0.5f));
                }
                else Text(new Rect(90, 800, 800, 62), "MAP:   " + mapName, bodyStyle, new Color(1f, 1f, 1f, 0.8f));
            }
            if (!string.IsNullOrEmpty(status)) Text(new Rect(90, 872, 1100, 40), status, bodyStyle, new Color(1f, 0.5f, 0.4f));
            if (Button(new Rect(90, 930, 360, 70), "LEAVE ROOM")) Leave();
        }

        private void DrawTeam(int team, Rect area, bool showScores)
        {
            Color colour = team == 0 ? AlphaColour : BravoColour;
            Fill(area, new Color(1f, 1f, 1f, 0.05f));
            Fill(new Rect(area.x, area.y, area.width, 6), colour);
            Text(new Rect(area.x + 24, area.y + 16, 400, 50), team == 0 ? "TEAM ALPHA" : "TEAM BRAVO", headingStyle, colour);
            if (showScores) Text(new Rect(area.x + area.width - 180, area.y + 24, 160, 40), "K  /  D", new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleRight }, new Color(1f, 1f, 1f, 0.6f));

            int row = 0;
            foreach (NetPlayer player in NetPlayer.All)
            {
                if (player.Team != team) continue;
                Rect line = new Rect(area.x + 24, area.y + 90 + row * 100, area.width - 48, 84);
                Fill(line, new Color(1f, 1f, 1f, player.IsOwner ? 0.16f : 0.07f));
                Text(new Rect(line.x + 20, line.y, 380, line.height), player.PlayerName + (player.IsOwner ? "  (you)" : ""),
                    new GUIStyle(buttonStyle) { fontSize = 32 }, Color.white);
                if (showScores || InMatch)
                    Text(new Rect(line.x + line.width - 200, line.y, 180, line.height), player.Kills + "  /  " + player.Deaths,
                        new GUIStyle(buttonStyle) { fontSize = 32, alignment = TextAnchor.MiddleRight }, Color.white);
                row++;
            }
            for (; row < TeamSize; row++)
            {
                Rect line = new Rect(area.x + 24, area.y + 90 + row * 100, area.width - 48, 84);
                Fill(line, new Color(1f, 1f, 1f, 0.03f));
                Text(new Rect(line.x + 20, line.y, 380, line.height), "Open slot", new GUIStyle(buttonStyle) { fontSize = 28 }, new Color(1f, 1f, 1f, 0.3f));
            }
        }

        private void DrawMatchMenu()
        {
            Fill(new Rect(0, 0, uiWidth, 1080), new Color(0f, 0f, 0f, 0.72f));
            float cx = uiWidth / 2f;
            Text(new Rect(0, 90, uiWidth, 70), "MATCH MENU", new GUIStyle(titleStyle) { alignment = TextAnchor.MiddleCenter }, Color.white);
            DrawTeam(0, new Rect(cx - 580, 190, 560, 420), true);
            DrawTeam(1, new Rect(cx + 20, 190, 560, 420), true);
            if (Button(new Rect(cx - 250, 660, 500, 70), "RESUME"))
            {
                matchMenuOpen = false;
                MissionManager.Instance.ShowMultiplayer(true);
            }
            if (Button(new Rect(cx - 250, 744, 500, 70), "SETTINGS")) SettingsMenu.Open();
            if (Button(new Rect(cx - 250, 828, 500, 70), "LEAVE ROOM")) Leave();
        }

        private void DrawMatchHud(float scale)
        {
            NetMatch match = NetMatch.Instance;
            NetPlayer local = NetPlayer.Local;
            if (match == null || local == null) return;
            float cx = uiWidth / 2f;

            // Score and clock.
            Fill(new Rect(cx - 250, 16, 500, 76), new Color(0f, 0f, 0f, 0.45f));
            int seconds = Mathf.CeilToInt(match.TimeLeft);
            Text(new Rect(cx - 250, 20, 180, 68), match.ScoreAlpha.ToString(), new GUIStyle(titleStyle) { fontSize = 52, alignment = TextAnchor.MiddleCenter }, AlphaColour);
            Text(new Rect(cx + 70, 20, 180, 68), match.ScoreBravo.ToString(), new GUIStyle(titleStyle) { fontSize = 52, alignment = TextAnchor.MiddleCenter }, BravoColour);
            Text(new Rect(cx - 70, 20, 140, 40), (seconds / 60) + ":" + (seconds % 60).ToString("00"), centreStyle, Color.white);
            Text(new Rect(cx - 70, 54, 140, 30), "FIRST TO " + NetMatch.ScoreLimit, new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 18 }, new Color(1f, 1f, 1f, 0.6f));

            // Which side you are on.
            Fill(new Rect(20, 20, 330, 64), new Color(0f, 0f, 0f, 0.4f));
            Fill(new Rect(20, 20, 6, 64), local.Team == 0 ? AlphaColour : BravoColour);
            Text(new Rect(44, 22, 300, 30), local.Team == 0 ? "TEAM ALPHA" : "TEAM BRAVO", smallStyle, local.Team == 0 ? AlphaColour : BravoColour);
            Text(new Rect(44, 50, 300, 30), local.Kills + " kills   " + local.Deaths + " deaths", smallStyle, Color.white);

            // Kill feed.
            float y = 110f;
            for (int i = feed.Count - 1; i >= 0; i--)
            {
                if (Time.time > feed[i].until) { feed.RemoveAt(i); continue; }
                Fill(new Rect(uiWidth - 520, y, 500, 36), new Color(0f, 0f, 0f, 0.4f));
                Text(new Rect(uiWidth - 510, y, 480, 36), feed[i].text, new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleRight }, feed[i].colour);
                y += 42f;
            }

            // Names above teammates.
            Camera cam = Camera.main;
            if (cam != null)
            {
                foreach (NetPlayer player in NetPlayer.All)
                {
                    if (player == local || player.Team != local.Team || player.IsDead) continue;
                    Vector3 point = cam.WorldToScreenPoint(player.transform.position + Vector3.up * 2.05f);
                    if (point.z <= 0f) continue;
                    float px = point.x / scale, py = (UnityEngine.Screen.height - point.y) / scale;
                    Text(new Rect(px - 150, py - 30, 300, 28), player.PlayerName, new GUIStyle(smallStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 22 },
                        local.Team == 0 ? AlphaColour : BravoColour);
                }
            }

            // Scoreboard while Tab is held.
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.tabKey.isPressed)
            {
                Fill(new Rect(cx - 600, 180, 1200, 460), new Color(0f, 0f, 0f, 0.7f));
                DrawTeam(0, new Rect(cx - 580, 200, 560, 420), true);
                DrawTeam(1, new Rect(cx + 20, 200, 560, 420), true);
            }

            if (local.IsDead)
            {
                Fill(new Rect(0, 0, uiWidth, 1080), new Color(0.15f, 0f, 0f, 0.55f));
                Text(new Rect(0, 400, uiWidth, 80), "YOU WERE KILLED", new GUIStyle(titleStyle) { alignment = TextAnchor.MiddleCenter }, Color.white);
                Text(new Rect(0, 490, uiWidth, 40), "Respawning in " + Mathf.CeilToInt(local.RespawnIn) + " ...", centreStyle, new Color(1f, 1f, 1f, 0.8f));
            }
        }
    }
}
