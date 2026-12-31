using System;
using System.Threading.Tasks;
using Archeology.Saving;
using FishNet;
using FishNet.Managing;
using FishNet.Transporting;
using Steamworks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Archeology.Networking
{
    /// <summary>
    /// FishNet + Steamworks (Spacewar AppID 480) connection manager.
    /// Supports BOTH short 6-character Join Codes (via Steam Lobby metadata search)
    /// AND native Steam Friend Invites / "Join Game" in Steam.
    /// </summary>
    public class ConnectionManager : MonoBehaviour
    {
        private const string LobbyGameKey = "ArcheologyGame";
        private const string LobbyGameValue = "Archeology_v1";
        private const string LobbyCodeKey = "JoinCode";
        private const string LobbyHostAddressKey = "HostAddress";
        private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        [Header("References")]
        [SerializeField] private NetworkManager networkManager;

        [Header("Steam Lobby Settings")]
        [SerializeField, Min(2)] private int maxPlayers = 4;
        [SerializeField] private bool showHud = false;

        public string StatusMessage => statusMessage;
        public string ActiveJoinCode => activeJoinCode;
        public bool IsBusy => isBusy;
        public bool IsSteamReady => SteamManager.Initialized;
        public bool IsConnected => serverState == LocalConnectionState.Started || clientState == LocalConnectionState.Started;
        public bool IsHosting => serverState == LocalConnectionState.Started;
        public bool HasActiveLobby => currentLobbyId.IsValid();

        /// <summary>Fired when the local player accepts a Steam Friend Invite and enters a lobby.</summary>
        public event Action OnSteamInviteJoined;
        /// <summary>Fired when an active remote client gets kicked or loses connection unexpectedly.</summary>
        public event Action<string> OnUnexpectedDisconnect;

        public void SetShowHud(bool show) => showHud = show;

        private LocalConnectionState serverState = LocalConnectionState.Stopped;
        private LocalConnectionState clientState = LocalConnectionState.Stopped;
        private bool wasClientConnected;
        private bool intentionalDisconnect;

        private CSteamID currentLobbyId = CSteamID.Nil;
        private bool isBusy;
        private string statusMessage = "Initializing Steam...";
        private string activeJoinCode = string.Empty;
        private string pendingHostCode = string.Empty;
        private bool joiningFromSteamInvite;

        // Steamworks Callbacks
        private Callback<LobbyCreated_t> lobbyCreatedCallback;
        private Callback<GameLobbyJoinRequested_t> lobbyJoinRequestedCallback;
        private Callback<LobbyEnter_t> lobbyEnteredCallback;
        private Callback<LobbyMatchList_t> lobbyMatchListCallback;

        // Async completion sources for clean UI awaiting
        private TaskCompletionSource<string> hostTcs;
        private TaskCompletionSource<bool> joinTcs;
        private bool awaitingClientConnect;
        private float clientConnectDeadline;
        private const float ClientConnectTimeoutSeconds = 12f;

        private void Awake()
        {
            SteamManager.EnsureExists();

            if (networkManager == null)
                networkManager = GetComponent<NetworkManager>();
            if (networkManager == null)
                networkManager = InstanceFinder.NetworkManager;
        }

        private void Start()
        {
            if (SteamManager.Initialized)
            {
                RegisterSteamCallbacks();
                statusMessage = $"Steam Ready ({SteamManager.PersonaName})";
            }
            else
            {
                statusMessage = string.IsNullOrEmpty(SteamManager.InitError)
                    ? "Launch Steam first (Spacewar 480)"
                    : SteamManager.InitError;
            }
        }

        private void OnEnable()
        {
            if (networkManager != null)
            {
                networkManager.ServerManager.OnServerConnectionState += OnServerState;
                networkManager.ClientManager.OnClientConnectionState += OnClientState;
            }
        }

        private void OnDisable()
        {
            if (networkManager != null)
            {
                networkManager.ServerManager.OnServerConnectionState -= OnServerState;
                networkManager.ClientManager.OnClientConnectionState -= OnClientState;
            }
        }

        private void OnDestroy()
        {
            LeaveCurrentLobby();
            lobbyCreatedCallback?.Dispose();
            lobbyJoinRequestedCallback?.Dispose();
            lobbyEnteredCallback?.Dispose();
            lobbyMatchListCallback?.Dispose();
        }

        private void Update()
        {
            if (awaitingClientConnect && Time.unscaledTime >= clientConnectDeadline)
            {
                awaitingClientConnect = false;
                isBusy = false;
                statusMessage = "Connection timed out. Make sure Host is in-game on Steam.";
                if (networkManager != null && clientState != LocalConnectionState.Stopped)
                    networkManager.ClientManager.StopConnection();
                LeaveCurrentLobby();
                joinTcs?.TrySetResult(false);
                joinTcs = null;
                joiningFromSteamInvite = false;
            }
        }

        private void RegisterSteamCallbacks()
        {
            lobbyCreatedCallback = Callback<LobbyCreated_t>.Create(OnLobbyCreated);
            lobbyJoinRequestedCallback = Callback<GameLobbyJoinRequested_t>.Create(OnGameLobbyJoinRequested);
            lobbyEnteredCallback = Callback<LobbyEnter_t>.Create(OnLobbyEntered);
            lobbyMatchListCallback = Callback<LobbyMatchList_t>.Create(OnLobbyMatchList);
        }

        /// <summary>
        /// Starts a private local FishNet Host (Server + Client) without creating a public Steam Lobby.
        /// Ideal for offline/local multiplayer testing or LAN play.
        /// </summary>
        public bool StartLocalHost()
        {
            if (isBusy || networkManager == null)
                return false;

            if (networkManager.TransportManager == null || networkManager.TransportManager.Transport == null)
            {
                statusMessage = "Attach FishySteamworks to NetworkManager";
                return false;
            }

            if (IsConnected || currentLobbyId.IsValid())
                StopConnections();

            if (SteamManager.Initialized)
            {
                networkManager.TransportManager.Transport.SetClientAddress(SteamUser.GetSteamID().ToString());
            }

            bool serverOk = networkManager.ServerManager.StartConnection();
            bool clientOk = serverOk && networkManager.ClientManager.StartConnection();

            if (serverOk && clientOk)
            {
                activeJoinCode = "LOCAL";
                statusMessage = "Local Host Active";
                Debug.Log("[Archeology] Started Local Host.");
                return true;
            }

            statusMessage = "Failed to start Local Host.";
            return false;
        }

        /// <summary>
        /// Creates a Steam Lobby tagged with a random 6-character Join Code and starts FishNet as Host.
        /// Friends can join either via the 6-char code OR via Steam Friends / Invite Overlay.
        /// </summary>
        public Task<string> StartHostWithSteamAsync()
        {
            if (isBusy || networkManager == null)
                return Task.FromResult<string>(null);

            if (!SteamManager.Initialized)
            {
                statusMessage = "Launch Steam first (Spacewar 480)";
                return Task.FromResult<string>(null);
            }

            if (networkManager.TransportManager == null || networkManager.TransportManager.Transport == null)
            {
                statusMessage = "Attach FishySteamworks to NetworkManager";
                Debug.LogError("[Archeology] No FishNet Transport found! Run Tools > Archeology > Setup FishySteamworks Transport.");
                return Task.FromResult<string>(null);
            }

            // Cleanly stop any previous host/client session so FishySteamworks never rejects with "Server is already running"
            if (IsConnected || currentLobbyId.IsValid())
                StopConnections();

            isBusy = true;
            pendingHostCode = GenerateJoinCode(6);
            statusMessage = "Creating Steam lobby...";
            hostTcs = new TaskCompletionSource<string>();

            SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePublic, maxPlayers);
            return hostTcs.Task;
        }

        /// <summary>
        /// Searches Steam Lobbies worldwide for a matching 6-character Join Code (or connects directly
        /// if a 17-digit SteamID64 is entered) and waits until FishNet actually connects to the Host.
        /// </summary>
        public Task<bool> StartClientWithSteamAsync(string code)
        {
            if (isBusy || networkManager == null)
                return Task.FromResult(false);

            if (!SteamManager.Initialized)
            {
                statusMessage = "Launch Steam first (Spacewar 480)";
                return Task.FromResult(false);
            }

            string trimmed = (code ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(trimmed))
            {
                statusMessage = "Enter a 6-character code first.";
                return Task.FromResult(false);
            }

            if (networkManager.TransportManager == null || networkManager.TransportManager.Transport == null)
            {
                statusMessage = "Attach FishySteamworks to NetworkManager";
                return Task.FromResult(false);
            }

            if (IsConnected || currentLobbyId.IsValid())
                StopConnections();

            isBusy = true;
            joiningFromSteamInvite = false;
            awaitingClientConnect = false;
            joinTcs = new TaskCompletionSource<bool>();

            // Direct SteamID64 fallback (17-digit numeric ID) if Spacewar lobby search is congested
            if (trimmed.Length >= 15 && ulong.TryParse(trimmed, out _))
            {
                activeJoinCode = "STEAM";
                BeginClientConnectToHost(trimmed);
                return joinTcs.Task;
            }

            statusMessage = $"Searching for camp {trimmed}...";
            SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyGameKey, LobbyGameValue, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyCodeKey, trimmed, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListResultCountFilter(10);
            SteamMatchmaking.RequestLobbyList();

            return joinTcs.Task;
        }

        private void BeginClientConnectToHost(string hostSteamId)
        {
            intentionalDisconnect = false;
            wasClientConnected = false;

            // Clear any previous local save state BEFORE connecting so the client never sees its own save
            SaveManager.ResetWorldForRemoteClient();

            statusMessage = $"Connecting to {activeJoinCode}...";
            networkManager.TransportManager.Transport.SetClientAddress(hostSteamId);

            if (networkManager.ClientManager.StartConnection())
            {
                // Wait for OnClientState(Started) before resolving joinTcs or entering gameplay!
                awaitingClientConnect = true;
                clientConnectDeadline = Time.unscaledTime + ClientConnectTimeoutSeconds;
            }
            else
            {
                isBusy = false;
                awaitingClientConnect = false;
                LeaveCurrentLobby();
                statusMessage = "Failed to start FishNet Steam client.";
                joinTcs?.TrySetResult(false);
                joinTcs = null;
                joiningFromSteamInvite = false;
            }
        }

        /// <summary>
        /// Opens the native Steam Overlay friend-invite dialog for the active lobby.
        /// Falls back to copying the 6-character Camp Code if Steam Overlay is disabled or unavailable.
        /// </summary>
        public void OpenInviteOverlay()
        {
            if (!SteamManager.Initialized || !currentLobbyId.IsValid())
            {
                statusMessage = "Host a Steam camp first before inviting friends.";
                return;
            }

            if (SteamUtils.IsOverlayEnabled())
            {
                SteamFriends.ActivateGameOverlayInviteDialog(currentLobbyId);
            }
            else
            {
                if (!string.IsNullOrEmpty(activeJoinCode))
                    GUIUtility.systemCopyBuffer = activeJoinCode;
                statusMessage = "Steam Overlay unavailable — Code copied! Friends can also right-click you in Steam -> Join Game.";
                Debug.LogWarning("[Archeology] SteamUtils.IsOverlayEnabled() returned false. Copied join code to clipboard instead.");
            }
        }

        public void StopConnections()
        {
            intentionalDisconnect = true;
            wasClientConnected = false;
            awaitingClientConnect = false;

            if (networkManager != null)
            {
                if (clientState != LocalConnectionState.Stopped)
                    networkManager.ClientManager.StopConnection();

                if (serverState != LocalConnectionState.Stopped)
                    networkManager.ServerManager.StopConnection(true);
            }

            LeaveCurrentLobby();
            activeJoinCode = string.Empty;
            pendingHostCode = string.Empty;
            isBusy = false;
            statusMessage = SteamManager.Initialized
                ? $"Steam Ready ({SteamManager.PersonaName})"
                : "Disconnected";
        }

        #region Steamworks Callbacks

        private void OnLobbyCreated(LobbyCreated_t callback)
        {
            if (callback.m_eResult != EResult.k_EResultOK)
            {
                statusMessage = $"Steam lobby error: {callback.m_eResult}";
                Debug.LogError($"[Archeology] Steam CreateLobby failed: {callback.m_eResult}");
                isBusy = false;
                hostTcs?.TrySetResult(null);
                hostTcs = null;
                return;
            }

            currentLobbyId = new CSteamID(callback.m_ulSteamIDLobby);
            string hostSteamId = SteamUser.GetSteamID().ToString();

            SteamMatchmaking.SetLobbyData(currentLobbyId, LobbyGameKey, LobbyGameValue);
            SteamMatchmaking.SetLobbyData(currentLobbyId, LobbyCodeKey, pendingHostCode);
            SteamMatchmaking.SetLobbyData(currentLobbyId, LobbyHostAddressKey, hostSteamId);
            SteamMatchmaking.SetLobbyData(currentLobbyId, "name", $"{SteamManager.PersonaName}'s Dig Camp");

            // Point FishySteamworks to our own SteamID for local host client connection
            networkManager.TransportManager.Transport.SetClientAddress(hostSteamId);

            bool serverOk = networkManager.ServerManager.StartConnection();
            bool clientOk = serverOk && networkManager.ClientManager.StartConnection();

            isBusy = false;

            if (serverOk && clientOk)
            {
                activeJoinCode = pendingHostCode;
                statusMessage = $"Hosting via Steam ({activeJoinCode})";
                Debug.Log($"[Archeology] Steam Host started! Code: {activeJoinCode}, LobbyID: {currentLobbyId.m_SteamID}");
                hostTcs?.TrySetResult(activeJoinCode);
            }
            else
            {
                LeaveCurrentLobby();
                statusMessage = "Failed to start FishNet Steam host.";
                hostTcs?.TrySetResult(null);
            }

            hostTcs = null;
        }

        private void OnLobbyMatchList(LobbyMatchList_t callback)
        {
            if (joinTcs == null)
                return;

            if (callback.m_nLobbiesMatching == 0)
            {
                isBusy = false;
                statusMessage = "Camp code not found. Check the code and try again.";
                joinTcs.TrySetResult(false);
                joinTcs = null;
                return;
            }

            CSteamID targetLobby = SteamMatchmaking.GetLobbyByIndex(0);
            statusMessage = "Joining Steam lobby...";
            SteamMatchmaking.JoinLobby(targetLobby);
        }

        private void OnGameLobbyJoinRequested(GameLobbyJoinRequested_t callback)
        {
            if (!SteamManager.Initialized || networkManager == null)
                return;

            // Leave any existing session cleanly before joining the friend's lobby
            if (IsConnected || currentLobbyId.IsValid())
                StopConnections();

            isBusy = true;
            joiningFromSteamInvite = true;
            statusMessage = "Accepting Steam invite...";
            SteamMatchmaking.JoinLobby(callback.m_steamIDLobby);
        }

        private void OnLobbyEntered(LobbyEnter_t callback)
        {
            // Ignore the automatic LobbyEnter callback when we are the Host who just created it
            if (serverState == LocalConnectionState.Started || hostTcs != null)
                return;

            if ((EChatRoomEnterResponse)callback.m_EChatRoomEnterResponse != EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                isBusy = false;
                statusMessage = "Failed to enter Steam lobby.";
                joinTcs?.TrySetResult(false);
                joinTcs = null;
                joiningFromSteamInvite = false;
                return;
            }

            currentLobbyId = new CSteamID(callback.m_ulSteamIDLobby);

            string hostAddress = SteamMatchmaking.GetLobbyData(currentLobbyId, LobbyHostAddressKey);
            if (string.IsNullOrEmpty(hostAddress))
            {
                hostAddress = SteamMatchmaking.GetLobbyOwner(currentLobbyId).ToString();
            }

            string lobbyCode = SteamMatchmaking.GetLobbyData(currentLobbyId, LobbyCodeKey);
            activeJoinCode = string.IsNullOrEmpty(lobbyCode) ? "STEAM" : lobbyCode;

            BeginClientConnectToHost(hostAddress);
        }

        #endregion

        #region FishNet State Callbacks

        private void OnServerState(ServerConnectionStateArgs args)
        {
            serverState = args.ConnectionState;
            if (serverState == LocalConnectionState.Stopped && clientState == LocalConnectionState.Stopped)
            {
                activeJoinCode = string.Empty;
            }
        }

        private void OnClientState(ClientConnectionStateArgs args)
        {
            clientState = args.ConnectionState;
            if (clientState == LocalConnectionState.Started)
            {
                wasClientConnected = true;
                intentionalDisconnect = false;

                statusMessage = serverState == LocalConnectionState.Started
                    ? $"Hosting via Steam ({activeJoinCode})"
                    : $"Connected via Steam ({activeJoinCode})";

                if (awaitingClientConnect)
                {
                    awaitingClientConnect = false;
                    isBusy = false;
                    joinTcs?.TrySetResult(true);
                    joinTcs = null;

                    if (joiningFromSteamInvite)
                    {
                        joiningFromSteamInvite = false;
                        OnSteamInviteJoined?.Invoke();
                    }
                }
            }
            else if (clientState == LocalConnectionState.Stopped)
            {
                if (awaitingClientConnect)
                {
                    awaitingClientConnect = false;
                    isBusy = false;
                    wasClientConnected = false;
                    LeaveCurrentLobby();
                    statusMessage = "Could not connect to Host over Steam P2P.";
                    joinTcs?.TrySetResult(false);
                    joinTcs = null;
                    joiningFromSteamInvite = false;
                }
                else if (wasClientConnected && !intentionalDisconnect && serverState == LocalConnectionState.Stopped)
                {
                    wasClientConnected = false;
                    LeaveCurrentLobby();
                    activeJoinCode = string.Empty;
                    string reason = "You were kicked or disconnected from the Host.\nMake sure both players are running the exact same game build.";
                    statusMessage = "Disconnected from Host";
                    OnUnexpectedDisconnect?.Invoke(reason);
                }

                if (serverState == LocalConnectionState.Stopped)
                {
                    activeJoinCode = string.Empty;
                }
            }
        }

        #endregion

        private void LeaveCurrentLobby()
        {
            if (SteamManager.Initialized && currentLobbyId.IsValid())
            {
                SteamMatchmaking.LeaveLobby(currentLobbyId);
            }
            currentLobbyId = CSteamID.Nil;
        }

        private static string GenerateJoinCode(int length)
        {
            char[] chars = new char[length];
            for (int i = 0; i < length; i++)
            {
                chars[i] = CodeAlphabet[UnityEngine.Random.Range(0, CodeAlphabet.Length)];
            }
            return new string(chars);
        }
    }
}
