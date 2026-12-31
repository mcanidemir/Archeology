using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Mining;
using Archeology.Player;
using Archeology.Shop;
using Archeology.UI;
using FishNet.Connection;
using FishNet.Object;
using UnityEngine;

namespace Archeology.Networking
{
    /// <summary>
    /// Synchronizes each FishNet player's position, rotation, distinct player color,
    /// 3D dirt digging (including late-join replay), and buried cube pickups across Host and Clients.
    /// </summary>
    public class NetworkPlayerAvatar : NetworkBehaviour
    {
        private struct DigRecord
        {
            public Vector3 Point;
            public Vector3 Normal;
            public float Damage;
        }

        private struct StationRecord
        {
            public Vector3 StationPos;
            public string DisplayName;
            public bool[] DirtMask;
            public Quaternion LocalRot;
        }

        private struct PedestalRecord
        {
            public Vector3 PedestalPos;
            public string DisplayName;
        }

        private static readonly Color[] PlayerPalette =
        {
            new Color(0.28f, 0.85f, 0.42f, 1f), // Client 0 (Host) - Green
            new Color(0.95f, 0.42f, 0.18f, 1f), // Client 1 - Orange
            new Color(0.22f, 0.68f, 0.96f, 1f), // Client 2 - Sky Blue
            new Color(0.95f, 0.82f, 0.20f, 1f), // Client 3 - Gold
            new Color(0.78f, 0.35f, 0.92f, 1f), // Client 4 - Purple
        };

        // Live roster of all connected players (used by PlayerListUI and EconomyManager cost scaling)
        public static readonly List<NetworkPlayerAvatar> ActivePlayers = new List<NetworkPlayerAvatar>(8);

        public string PlayerDisplayName { get; private set; } = "Explorer";
        public Color AssignedColor { get; private set; } = Color.white;
        public bool IsHostPlayer => OwnerId == 0;

        // Server-side history so late-joining clients immediately receive existing holes, pickups, stations & pedestals
        private static readonly List<DigRecord> ServerDigHistory = new List<DigRecord>(128);
        private static readonly List<Vector3> ServerCollectedPositions = new List<Vector3>(32);
        private static readonly List<StationRecord> ServerStationStates = new List<StationRecord>(8);
        private static readonly List<PedestalRecord> ServerPedestalStates = new List<PedestalRecord>(16);

        [Header("Sync Tuning")]
        [SerializeField, Min(5f)] private float sendRateHz = 25f;
        [SerializeField, Min(1f)] private float remoteLerpSpeed = 16f;

        private Material runtimeMat;
        private readonly List<Material> extraRuntimeMaterials = new List<Material>(8);
        private Transform localPlayerTransform;
        private Transform localOrientationTransform;
        private PlayerCam localPlayerCam;
        private Mining.Mining localMining;
        private PlayerInteraction localInteraction;

        // Remote bean avatar visuals & third-person shovel animation
        private Transform remoteVisualRoot;
        private Transform remoteShovelPivot;
        private Vector3 remoteShovelRestLocalPos;
        private Quaternion remoteShovelRestLocalRot = Quaternion.identity;
        private bool isRemoteSwinging;
        private float remoteSwingElapsed;
        private const float RemoteSwingDuration = 0.32f;
        private float remoteWalkPhase;
        private Vector3 lastRemotePos;

        private Vector3 syncedTargetPos;
        private Quaternion syncedTargetRot = Quaternion.identity;
        private bool hasReceivedRemotePose;
        private bool hasAnnouncedJoin;
        private float nextSendTime;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public override void OnStartServer()
        {
            base.OnStartServer();

            // Clear old session history when the very first player (Host) starts a new session
            if (ServerManager.Clients.Count <= 1)
            {
                ServerDigHistory.Clear();
                ServerCollectedPositions.Clear();
                ServerStationStates.Clear();
                ServerPedestalStates.Clear();
            }
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            AssignedColor = PlayerPalette[Mathf.Abs(OwnerId) % PlayerPalette.Length];
            ApplyColor(AssignedColor);
            BuildBeanVisualsAndShovel();

            PlayerDisplayName = IsHostPlayer ? $"Host (Id {OwnerId})" : $"Explorer (Id {OwnerId})";
            if (!ActivePlayers.Contains(this))
                ActivePlayers.Add(this);
            RefreshActivePlayerEconomyFlags();

            gameObject.name = IsOwner
                ? $"NetworkPlayer_Local (Id {OwnerId})"
                : $"NetworkPlayer_Remote (Id {OwnerId})";

            syncedTargetPos = transform.position;
            syncedTargetRot = transform.rotation;
            lastRemotePos = transform.position;

            if (IsOwner)
            {
                SetAvatarVisualsVisible(false);

                string myName = SteamManager.Initialized && !string.IsNullOrEmpty(SteamManager.PersonaName)
                    ? SteamManager.PersonaName
                    : (IsServerInitialized ? "Host" : $"Explorer {OwnerId + 1}");
                PlayerDisplayName = myName;
                ServerRpc_SetPlayerName(myName);
                SendLocalCosmetics();

                BindToLocalPlayerRig();

                // Request full world state AFTER this client's scene and NetworkObject are initialized
                if (!IsServerInitialized)
                {
                    ServerRpc_RequestWorldSync();
                }
            }
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            if (!IsOwner && !string.IsNullOrEmpty(PlayerDisplayName))
            {
                CoopChatUI.PostSystemMessage($"{PlayerDisplayName} left the expedition.", isLeave: true);
            }
            ActivePlayers.Remove(this);
            RefreshActivePlayerEconomyFlags();
            UnbindLocalPlayerEvents();
        }

        private void OnDestroy()
        {
            ActivePlayers.Remove(this);
            RefreshActivePlayerEconomyFlags();
            UnbindLocalPlayerEvents();
            if (runtimeMat != null)
                Destroy(runtimeMat);
            for (int i = 0; i < extraRuntimeMaterials.Count; i++)
            {
                if (extraRuntimeMaterials[i] != null)
                    Destroy(extraRuntimeMaterials[i]);
            }
            extraRuntimeMaterials.Clear();
        }

        private void RefreshActivePlayerEconomyFlags()
        {
            EconomyManager.ActivePlayerCount = Mathf.Max(1, ActivePlayers.Count);
            bool anyLocalClientOnly = false;
            for (int i = 0; i < ActivePlayers.Count; i++)
            {
                if (ActivePlayers[i] != null && ActivePlayers[i].IsOwner && !ActivePlayers[i].IsServerInitialized)
                {
                    anyLocalClientOnly = true;
                    break;
                }
            }
            EconomyManager.IsRemoteClientOnly = anyLocalClientOnly;
        }

        private void Update()
        {
            if (!IsClientInitialized)
                return;

            if (IsOwner)
            {
                if (localPlayerTransform == null)
                    return;

                Vector3 pos = localPlayerTransform.position;
                Quaternion rot = localOrientationTransform != null
                    ? localOrientationTransform.rotation
                    : (localPlayerCam != null
                        ? Quaternion.Euler(0f, localPlayerCam.Yaw, 0f)
                        : localPlayerTransform.rotation);

                transform.SetPositionAndRotation(pos, rot);

                if (Time.time >= nextSendTime)
                {
                    nextSendTime = Time.time + (1f / sendRateHz);
                    ServerRpc_UpdatePose(pos, rot);
                }
            }
            else if (hasReceivedRemotePose)
            {
                float t = 1f - Mathf.Exp(-remoteLerpSpeed * Time.deltaTime);
                transform.position = Vector3.Lerp(transform.position, syncedTargetPos, t);
                transform.rotation = Quaternion.Slerp(transform.rotation, syncedTargetRot, t);
                UpdateRemoteShovelAndBob();
            }
            else
            {
                UpdateRemoteShovelAndBob();
            }
        }

        private void BindToLocalPlayerRig()
        {
            PlayerMovement localMovement = FindFirstObjectByType<PlayerMovement>();
            if (localMovement == null)
                return;

            localPlayerTransform = localMovement.transform;
            localOrientationTransform = localMovement.Orientation != null
                ? localMovement.Orientation
                : localPlayerTransform.Find("Orientation");
            localPlayerCam = FindFirstObjectByType<PlayerCam>();

            // Move the local first-person player to this client's assigned FishNet spawn point
            localMovement.Teleport(transform.position);

            // Hide our own networked avatar mesh, bean features, shovel & collider so they don't block our local camera
            SetAvatarVisualsVisible(false);
            Collider col = GetComponent<Collider>();
            if (col != null) col.enabled = false;

            // Subscribe to local digging & cube collection so they replicate to all other players
            localMining = localMovement.GetComponent<Mining.Mining>();
            if (localMining != null)
            {
                localMining.SwingStarted += OnLocalSwingStarted;
                localMining.MineHit += OnLocalMineHit;
            }

            localInteraction = localMovement.GetComponent<PlayerInteraction>();
            if (localInteraction != null)
            {
                localInteraction.ArtifactCollectedAtPosition += OnLocalArtifactCollected;
            }

            CleaningStation.OnAnyStationPlaced += OnLocalStationPlaced;
            CleaningStation.OnAnyStationDirtUpdated += OnLocalStationDirtUpdated;
            CleaningStation.OnAnyStationRotated += OnLocalStationRotated;
            CleaningStation.OnAnyStationRemoved += OnLocalStationRemoved;

            DisplayPedestal.OnAnyPedestalPlaced += OnLocalPedestalPlaced;
            DisplayPedestal.OnAnyPedestalRemoved += OnLocalPedestalRemoved;

            EconomyManager.OnLocalGoldDelta += OnLocalGoldDelta;
            EconomyManager.OnLocalUpgradePurchased += OnLocalUpgradePurchased;
            EconomyManager.OnLocalDigSiteRefilled += OnLocalDigSiteRefilled;
            CoopChatUI.OnLocalChatSubmitted += OnLocalChatSubmitted;
            BeanCosmetics.OnLocalCosmeticsChanged += SendLocalCosmetics;
            TntProjectile.OnAnyLocalTntDetonated += OnLocalTntDetonated;
            DinosaurExhibit.OnLocalExhibitUpdated += OnLocalDinoExhibitUpdated;
        }

        private void UnbindLocalPlayerEvents()
        {
            if (localMining != null)
            {
                localMining.SwingStarted -= OnLocalSwingStarted;
                localMining.MineHit -= OnLocalMineHit;
                localMining = null;
            }

            if (localInteraction != null)
            {
                localInteraction.ArtifactCollectedAtPosition -= OnLocalArtifactCollected;
                localInteraction = null;
            }

            CleaningStation.OnAnyStationPlaced -= OnLocalStationPlaced;
            CleaningStation.OnAnyStationDirtUpdated -= OnLocalStationDirtUpdated;
            CleaningStation.OnAnyStationRotated -= OnLocalStationRotated;
            CleaningStation.OnAnyStationRemoved -= OnLocalStationRemoved;

            DisplayPedestal.OnAnyPedestalPlaced -= OnLocalPedestalPlaced;
            DisplayPedestal.OnAnyPedestalRemoved -= OnLocalPedestalRemoved;

            EconomyManager.OnLocalGoldDelta -= OnLocalGoldDelta;
            EconomyManager.OnLocalUpgradePurchased -= OnLocalUpgradePurchased;
            EconomyManager.OnLocalDigSiteRefilled -= OnLocalDigSiteRefilled;
            CoopChatUI.OnLocalChatSubmitted -= OnLocalChatSubmitted;
            BeanCosmetics.OnLocalCosmeticsChanged -= SendLocalCosmetics;
            TntProjectile.OnAnyLocalTntDetonated -= OnLocalTntDetonated;
            DinosaurExhibit.OnLocalExhibitUpdated -= OnLocalDinoExhibitUpdated;
        }

        private void OnLocalSwingStarted()
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_PlayShovelSwing();
        }

        private void OnLocalDinoExhibitUpdated(DinosaurSpecies species, int newNormal, int newRare)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_SyncDinoExhibit((int)species, newNormal, newRare);
        }

        [ServerRpc]
        private void ServerRpc_SyncDinoExhibit(int speciesId, int newNormal, int newRare)
        {
            DinosaurExhibit ex = DinosaurExhibit.FindBySpecies((DinosaurSpecies)speciesId);
            if (ex != null && !IsOwner)
                ex.ApplyNetworkAssembledCounts(newNormal, newRare);

            ObserversRpc_SyncDinoExhibit(speciesId, newNormal, newRare);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_SyncDinoExhibit(int speciesId, int newNormal, int newRare)
        {
            DinosaurExhibit ex = DinosaurExhibit.FindBySpecies((DinosaurSpecies)speciesId);
            if (ex != null)
                ex.ApplyNetworkAssembledCounts(newNormal, newRare);
        }

        private void OnLocalTntDetonated(Vector3 blastPos, float blastRadius)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_ReportTntBlast(blastPos, blastRadius);
        }

        [ServerRpc]
        private void ServerRpc_ReportTntBlast(Vector3 blastPos, float blastRadius)
        {
            ObserversRpc_ApplyTntBlast(blastPos, blastRadius);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_ApplyTntBlast(Vector3 blastPos, float blastRadius)
        {
            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int i = 0; i < patches.Length; i++)
                patches[i].CarveExplosion(blastPos, blastRadius, playChips: true);
        }

        private void OnLocalMineHit(MiningHitInfo hitInfo)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_ReportDig(hitInfo.HitPoint, hitInfo.HitNormal, hitInfo.Damage);
        }

        private void OnLocalArtifactCollected(Vector3 worldPos)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_ReportCubeCollected(worldPos);
        }

        private void OnLocalStationPlaced(Vector3 stationPos, string displayName, bool[] dirtMask)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_StationPlace(stationPos, displayName, dirtMask);
        }

        private void OnLocalStationDirtUpdated(Vector3 stationPos, bool[] dirtMask, Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved, bool fullyCleaned)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_StationDirtUpdated(stationPos, dirtMask, hitPoint, hitNormal, clumpRemoved, fullyCleaned);
        }

        private void OnLocalStationRotated(Vector3 stationPos, Quaternion localRot)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_StationRotated(stationPos, localRot);
        }

        private void OnLocalStationRemoved(Vector3 stationPos)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_StationRemove(stationPos);
        }

        private void OnLocalPedestalPlaced(Vector3 pedestalPos, string displayName)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_PedestalPlace(pedestalPos, displayName);
        }

        private void OnLocalPedestalRemoved(Vector3 pedestalPos)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_PedestalRemove(pedestalPos);
        }

        private void OnLocalGoldDelta(int delta)
        {
            if (!IsOwner || !IsClientInitialized || delta <= 0)
                return;

            ServerRpc_AddTeamGold(delta);
        }

        private void OnLocalUpgradePurchased(string upgradeId, int newLevel, int newGold)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_SyncUpgrade(upgradeId, newLevel, newGold);
        }

        private void OnLocalDigSiteRefilled(int newWorldSeed, int newGold)
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_SyncDigRefill(newWorldSeed, newGold);
        }

        private void OnLocalChatSubmitted(string message)
        {
            if (!IsOwner || !IsClientInitialized || string.IsNullOrWhiteSpace(message))
                return;

            ServerRpc_SendChat(message);
        }

        private void SendLocalCosmetics()
        {
            if (!IsOwner || !IsClientInitialized)
                return;

            ServerRpc_SetCosmetics((int)BeanCosmetics.LocalHat, (int)BeanCosmetics.LocalEyewear, BeanCosmetics.LocalColorIndex);
        }

        [ServerRpc]
        private void ServerRpc_SetCosmetics(int hatId, int eyewearId, int colorIndex)
        {
            ObserversRpc_SetCosmetics(hatId, eyewearId, colorIndex);
        }

        [ObserversRpc(BufferLast = true)]
        private void ObserversRpc_SetCosmetics(int hatId, int eyewearId, int colorIndex)
        {
            AssignedColor = BeanCosmetics.ResolveColor(colorIndex, OwnerId);
            ApplyColor(AssignedColor);

            if (remoteVisualRoot == null)
                BuildBeanVisualsAndShovel();

            if (remoteVisualRoot != null)
            {
                Transform cheeks = remoteVisualRoot.Find("BeanCheeks");
                if (cheeks != null && runtimeMat != null)
                {
                    MeshRenderer[] cheekMrs = cheeks.GetComponentsInChildren<MeshRenderer>(true);
                    for (int i = 0; i < cheekMrs.Length; i++)
                        cheekMrs[i].sharedMaterial = runtimeMat;
                }

                BeanCosmetics.ApplyCosmeticsToAvatar(
                    remoteVisualRoot,
                    (BeanHatType)Mathf.Clamp(hatId, 0, 2),
                    (BeanEyewearType)Mathf.Clamp(eyewearId, 0, 2),
                    shadowsOnlyForLocal: false);
            }

            if (IsOwner)
            {
                SetAvatarVisualsVisible(false);
            }
        }

        [ServerRpc]
        private void ServerRpc_SetPlayerName(string displayName)
        {
            PlayerDisplayName = string.IsNullOrWhiteSpace(displayName) ? $"Explorer {OwnerId + 1}" : displayName.Trim();
            ObserversRpc_SetPlayerName(PlayerDisplayName);
        }

        [ObserversRpc(BufferLast = true)]
        private void ObserversRpc_SetPlayerName(string displayName)
        {
            PlayerDisplayName = displayName;
            if (!hasAnnouncedJoin)
            {
                hasAnnouncedJoin = true;
                CoopChatUI.PostSystemMessage($"{PlayerDisplayName} joined the expedition.", isLeave: false);
            }
        }

        [ServerRpc]
        private void ServerRpc_SendChat(string message)
        {
            string clean = message.Length > 120 ? message.Substring(0, 120) : message;
            ObserversRpc_ReceiveChat(PlayerDisplayName, AssignedColor, clean);
        }

        [ObserversRpc]
        private void ObserversRpc_ReceiveChat(string senderName, Color senderColor, string message)
        {
            CoopChatUI.PostChatMessage(senderName, senderColor, message);
        }

        [ServerRpc]
        private void ServerRpc_AddTeamGold(int delta)
        {
            EconomyManager econ = EconomyManager.EnsureExists();
            if (!IsOwner)
            {
                // Client earned gold -> add to Host's authoritative team wallet without re-firing OnLocalGoldDelta
                econ.ApplyNetworkGold(econ.Gold + delta);
            }
            ObserversRpc_SyncTeamGold(econ.Gold);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_SyncTeamGold(int totalGold)
        {
            EconomyManager.EnsureExists().ApplyNetworkGold(totalGold);
        }

        [ServerRpc]
        private void ServerRpc_SyncUpgrade(string upgradeId, int newLevel, int newGold)
        {
            if (!IsOwner)
            {
                EconomyManager.EnsureExists().ApplyNetworkUpgrade(upgradeId, newLevel, newGold);
            }
            ObserversRpc_SyncUpgrade(upgradeId, newLevel, newGold);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_SyncUpgrade(string upgradeId, int newLevel, int newGold)
        {
            EconomyManager.EnsureExists().ApplyNetworkUpgrade(upgradeId, newLevel, newGold);
        }

        [ServerRpc]
        private void ServerRpc_SyncDigRefill(int newWorldSeed, int newGold)
        {
            ServerDigHistory.Clear();
            ServerCollectedPositions.Clear();

            if (!IsOwner)
            {
                EconomyManager.EnsureExists().ApplyNetworkDigSiteRefill(newWorldSeed, newGold);
            }
            ObserversRpc_SyncDigRefill(newWorldSeed, newGold);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_SyncDigRefill(int newWorldSeed, int newGold)
        {
            EconomyManager.EnsureExists().ApplyNetworkDigSiteRefill(newWorldSeed, newGold);
        }

        [ServerRpc]
        private void ServerRpc_UpdatePose(Vector3 pos, Quaternion rot)
        {
            transform.SetPositionAndRotation(pos, rot);
            ObserversRpc_ReceivePose(pos, rot);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_ReceivePose(Vector3 pos, Quaternion rot)
        {
            syncedTargetPos = pos;
            syncedTargetRot = rot;
            hasReceivedRemotePose = true;
        }

        [ServerRpc]
        private void ServerRpc_RequestWorldSync()
        {
            if (Owner == null || !Owner.IsValid)
                return;

            // 0. Sync Host's active world seed first so buried relics spawn in identical spots before removing collected ones
            BuriedItemSpawner[] spawners = FindObjectsByType<BuriedItemSpawner>(FindObjectsSortMode.None);
            if (spawners.Length > 0)
            {
                TargetRpc_SyncWorldSeed(Owner, spawners[0].RandomSeed);
            }

            // 1. Replay every dirt patch's live CarveHistory in safe MTU-sized chunks (80 digs per RPC)
            //    so massive dig sites never overflow a single Steam/FishNet packet and kick the client!
            const int maxCarvesPerPacket = 80;
            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int p = 0; p < patches.Length; p++)
            {
                IReadOnlyList<DiggableDirtPatch.CarveOperation> history = patches[p].CarveHistory;
                if (history == null || history.Count == 0)
                    continue;

                int total = history.Count;
                for (int offset = 0; offset < total; offset += maxCarvesPerPacket)
                {
                    int batchCount = Mathf.Min(maxCarvesPerPacket, total - offset);
                    Vector3[] points = new Vector3[batchCount];
                    Vector3[] normals = new Vector3[batchCount];
                    float[] damages = new float[batchCount];
                    for (int i = 0; i < batchCount; i++)
                    {
                        points[i] = history[offset + i].Point;
                        normals[i] = history[offset + i].Normal;
                        damages[i] = history[offset + i].Damage;
                    }

                    TargetRpc_ReplayDigBatch(Owner, patches[p].transform.position, points, normals, damages);
                }
            }

            // 2. Replay collected cubes
            for (int i = 0; i < ServerCollectedPositions.Count; i++)
            {
                TargetRpc_ReplayCubeRemoved(Owner, ServerCollectedPositions[i]);
            }

            // 3. Replay active cleaning stations
            for (int i = 0; i < ServerStationStates.Count; i++)
            {
                StationRecord st = ServerStationStates[i];
                TargetRpc_ReplayStationPlace(Owner, st.StationPos, st.DisplayName, st.DirtMask, st.LocalRot);
            }

            // 4. Replay showcased pedestals
            for (int i = 0; i < ServerPedestalStates.Count; i++)
            {
                PedestalRecord ped = ServerPedestalStates[i];
                TargetRpc_ReplayPedestalPlace(Owner, ped.PedestalPos, ped.DisplayName);
            }

            // 5. Sync shared Team Gold & all unlocked upgrades
            EconomyManager econ = EconomyManager.EnsureExists();
            econ.ExportSaveState(out int savedGold, out List<string> keys, out List<int> levels);
            TargetRpc_SyncEconomySnapshot(Owner, savedGold, keys.ToArray(), levels.ToArray());

            // 6. Sync all 3 Dinosaur Skeleton Exhibits (normal + rare counts)
            for (int i = 0; i < DinosaurExhibit.AllExhibits.Count; i++)
            {
                DinosaurExhibit ex = DinosaurExhibit.AllExhibits[i];
                if (ex != null && ex.AssembledCount > 0)
                    TargetRpc_SyncDinoExhibit(Owner, (int)ex.Species, ex.NormalAssembledCount, ex.RareAssembledCount);
            }
        }

        [TargetRpc]
        private void TargetRpc_SyncDinoExhibit(NetworkConnection target, int speciesId, int normalCount, int rareCount)
        {
            DinosaurExhibit ex = DinosaurExhibit.FindBySpecies((DinosaurSpecies)speciesId);
            if (ex != null)
                ex.ApplyNetworkAssembledCounts(normalCount, rareCount);
        }

        [TargetRpc]
        private void TargetRpc_SyncEconomySnapshot(NetworkConnection target, int totalGold, string[] keys, int[] levels)
        {
            EconomyManager.EnsureExists().ApplyNetworkEconomySnapshot(totalGold, keys, levels);
        }

        [TargetRpc]
        private void TargetRpc_SyncWorldSeed(NetworkConnection target, int worldSeed)
        {
            BuriedItemSpawner[] spawners = FindObjectsByType<BuriedItemSpawner>(FindObjectsSortMode.None);
            for (int i = 0; i < spawners.Length; i++)
            {
                spawners[i].SetSeedAndRespawn(worldSeed + i * 97);
            }
        }

        [TargetRpc]
        private void TargetRpc_ReplayDigBatch(NetworkConnection target, Vector3 patchPos, Vector3[] points, Vector3[] normals, float[] damages)
        {
            DiggableDirtPatch patch = FindNearestPatch(patchPos);
            if (patch != null)
            {
                patch.ApplyNetworkCarveBatch(points, normals, damages);
            }
        }

        [ServerRpc]
        private void ServerRpc_PlayShovelSwing()
        {
            ObserversRpc_PlayShovelSwing();
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_PlayShovelSwing()
        {
            isRemoteSwinging = true;
            remoteSwingElapsed = 0f;
        }

        [ServerRpc]
        private void ServerRpc_ReportDig(Vector3 hitPoint, Vector3 hitNormal, float damage)
        {
            ServerDigHistory.Add(new DigRecord { Point = hitPoint, Normal = hitNormal, Damage = damage });
            ObserversRpc_ApplyDig(hitPoint, hitNormal, damage);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_ApplyDig(Vector3 hitPoint, Vector3 hitNormal, float damage)
        {
            ApplyDigToNearestPatch(hitPoint, hitNormal, damage, true);
        }

        [TargetRpc]
        private void TargetRpc_ReplayDig(NetworkConnection target, Vector3 hitPoint, Vector3 hitNormal, float damage)
        {
            ApplyDigToNearestPatch(hitPoint, hitNormal, damage, false);
        }

        [ServerRpc]
        private void ServerRpc_ReportCubeCollected(Vector3 worldPos)
        {
            ServerCollectedPositions.Add(worldPos);
            ObserversRpc_RemoveCubeNear(worldPos);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_RemoveCubeNear(Vector3 worldPos)
        {
            RemoveCubeNear(worldPos);
        }

        [TargetRpc]
        private void TargetRpc_ReplayCubeRemoved(NetworkConnection target, Vector3 worldPos)
        {
            RemoveCubeNear(worldPos);
        }

        [ServerRpc]
        private void ServerRpc_StationPlace(Vector3 stationPos, string displayName, bool[] dirtMask)
        {
            UpsertStationRecord(stationPos, displayName, dirtMask, Quaternion.identity);
            ObserversRpc_StationPlace(stationPos, displayName, dirtMask);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_StationPlace(Vector3 stationPos, string displayName, bool[] dirtMask)
        {
            CleaningStation st = FindNearestStation(stationPos);
            if (st != null) st.ApplyNetworkPlace(displayName, dirtMask);
        }

        [TargetRpc]
        private void TargetRpc_ReplayStationPlace(NetworkConnection target, Vector3 stationPos, string displayName, bool[] dirtMask, Quaternion localRot)
        {
            CleaningStation st = FindNearestStation(stationPos);
            if (st != null)
            {
                st.ApplyNetworkPlace(displayName, dirtMask);
                st.ApplyNetworkRotation(localRot);
            }
        }

        [ServerRpc]
        private void ServerRpc_StationDirtUpdated(Vector3 stationPos, bool[] dirtMask, Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved, bool fullyCleaned)
        {
            for (int i = 0; i < ServerStationStates.Count; i++)
            {
                if ((ServerStationStates[i].StationPos - stationPos).sqrMagnitude < 0.25f)
                {
                    StationRecord rec = ServerStationStates[i];
                    rec.DirtMask = dirtMask;
                    ServerStationStates[i] = rec;
                    break;
                }
            }
            ObserversRpc_StationDirtUpdated(stationPos, dirtMask, hitPoint, hitNormal, clumpRemoved, fullyCleaned);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_StationDirtUpdated(Vector3 stationPos, bool[] dirtMask, Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved, bool fullyCleaned)
        {
            CleaningStation st = FindNearestStation(stationPos);
            if (st != null) st.ApplyNetworkDirtUpdate(dirtMask, hitPoint, hitNormal, clumpRemoved, fullyCleaned, true, false);
        }

        [ServerRpc]
        private void ServerRpc_StationRotated(Vector3 stationPos, Quaternion localRot)
        {
            for (int i = 0; i < ServerStationStates.Count; i++)
            {
                if ((ServerStationStates[i].StationPos - stationPos).sqrMagnitude < 0.25f)
                {
                    StationRecord rec = ServerStationStates[i];
                    rec.LocalRot = localRot;
                    ServerStationStates[i] = rec;
                    break;
                }
            }
            ObserversRpc_StationRotated(stationPos, localRot);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_StationRotated(Vector3 stationPos, Quaternion localRot)
        {
            CleaningStation st = FindNearestStation(stationPos);
            if (st != null) st.ApplyNetworkRotation(localRot);
        }

        [ServerRpc]
        private void ServerRpc_StationRemove(Vector3 stationPos)
        {
            for (int i = ServerStationStates.Count - 1; i >= 0; i--)
            {
                if ((ServerStationStates[i].StationPos - stationPos).sqrMagnitude < 0.25f)
                    ServerStationStates.RemoveAt(i);
            }
            ObserversRpc_StationRemove(stationPos);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_StationRemove(Vector3 stationPos)
        {
            CleaningStation st = FindNearestStation(stationPos);
            if (st != null) st.ApplyNetworkRemove();
        }

        [ServerRpc]
        private void ServerRpc_PedestalPlace(Vector3 pedestalPos, string displayName)
        {
            UpsertPedestalRecord(pedestalPos, displayName);
            ObserversRpc_PedestalPlace(pedestalPos, displayName);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_PedestalPlace(Vector3 pedestalPos, string displayName)
        {
            DisplayPedestal ped = FindNearestPedestal(pedestalPos);
            if (ped != null) ped.ApplyNetworkPlace(displayName, false);
        }

        [TargetRpc]
        private void TargetRpc_ReplayPedestalPlace(NetworkConnection target, Vector3 pedestalPos, string displayName)
        {
            DisplayPedestal ped = FindNearestPedestal(pedestalPos);
            if (ped != null) ped.ApplyNetworkPlace(displayName, false);
        }

        [ServerRpc]
        private void ServerRpc_PedestalRemove(Vector3 pedestalPos)
        {
            for (int i = ServerPedestalStates.Count - 1; i >= 0; i--)
            {
                if ((ServerPedestalStates[i].PedestalPos - pedestalPos).sqrMagnitude < 0.25f)
                    ServerPedestalStates.RemoveAt(i);
            }
            ObserversRpc_PedestalRemove(pedestalPos);
        }

        [ObserversRpc(ExcludeOwner = true)]
        private void ObserversRpc_PedestalRemove(Vector3 pedestalPos)
        {
            DisplayPedestal ped = FindNearestPedestal(pedestalPos);
            if (ped != null) ped.ApplyNetworkRemove();
        }

        private static void UpsertStationRecord(Vector3 stationPos, string displayName, bool[] dirtMask, Quaternion localRot)
        {
            for (int i = 0; i < ServerStationStates.Count; i++)
            {
                if ((ServerStationStates[i].StationPos - stationPos).sqrMagnitude < 0.25f)
                {
                    ServerStationStates[i] = new StationRecord
                    {
                        StationPos = stationPos,
                        DisplayName = displayName,
                        DirtMask = dirtMask,
                        LocalRot = localRot
                    };
                    return;
                }
            }

            ServerStationStates.Add(new StationRecord
            {
                StationPos = stationPos,
                DisplayName = displayName,
                DirtMask = dirtMask,
                LocalRot = localRot
            });
        }

        private static void UpsertPedestalRecord(Vector3 pedestalPos, string displayName)
        {
            for (int i = 0; i < ServerPedestalStates.Count; i++)
            {
                if ((ServerPedestalStates[i].PedestalPos - pedestalPos).sqrMagnitude < 0.25f)
                {
                    ServerPedestalStates[i] = new PedestalRecord { PedestalPos = pedestalPos, DisplayName = displayName };
                    return;
                }
            }

            ServerPedestalStates.Add(new PedestalRecord { PedestalPos = pedestalPos, DisplayName = displayName });
        }

        private static CleaningStation FindNearestStation(Vector3 pos)
        {
            CleaningStation[] stations = FindObjectsByType<CleaningStation>(FindObjectsSortMode.None);
            CleaningStation closest = null;
            float bestDistSq = 1.5f;
            for (int i = 0; i < stations.Length; i++)
            {
                float dSq = (stations[i].transform.position - pos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    closest = stations[i];
                }
            }
            return closest;
        }

        private static DisplayPedestal FindNearestPedestal(Vector3 pos)
        {
            DisplayPedestal[] pedestals = FindObjectsByType<DisplayPedestal>(FindObjectsSortMode.None);
            DisplayPedestal closest = null;
            float bestDistSq = 1.5f;
            for (int i = 0; i < pedestals.Length; i++)
            {
                float dSq = (pedestals[i].transform.position - pos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    closest = pedestals[i];
                }
            }
            return closest;
        }

        private static void ApplyDigToNearestPatch(Vector3 hitPoint, Vector3 hitNormal, float damage, bool playEffects)
        {
            DiggableDirtPatch closest = FindNearestPatch(hitPoint);
            if (closest != null)
            {
                closest.ApplyNetworkCarve(hitPoint, hitNormal, damage, playEffects, false);
            }
        }

        private static DiggableDirtPatch FindNearestPatch(Vector3 worldPos)
        {
            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            DiggableDirtPatch closest = null;
            float closestDistSq = float.MaxValue;

            for (int i = 0; i < patches.Length; i++)
            {
                float dSq = (patches[i].transform.position - worldPos).sqrMagnitude;
                if (dSq < closestDistSq)
                {
                    closestDistSq = dSq;
                    closest = patches[i];
                }
            }

            return closest;
        }

        private static void RemoveCubeNear(Vector3 worldPos)
        {
            CollectibleArtifact[] artifacts = FindObjectsByType<CollectibleArtifact>(FindObjectsSortMode.None);
            CollectibleArtifact closest = null;
            float bestDistSq = 1.0f; // within 1m tolerance

            for (int i = 0; i < artifacts.Length; i++)
            {
                if (artifacts[i].IsOnCleaningStation)
                    continue;

                float dSq = (artifacts[i].transform.position - worldPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    closest = artifacts[i];
                }
            }

            if (closest != null)
            {
                Destroy(closest.gameObject);
            }
        }

        private void ApplyColor(Color color)
        {
            MeshRenderer meshRenderer = GetComponent<MeshRenderer>();
            if (meshRenderer == null)
                return;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            runtimeMat = meshRenderer.sharedMaterial != null
                ? new Material(meshRenderer.sharedMaterial)
                : new Material(shader);

            if (runtimeMat.HasProperty(BaseColorId))
                runtimeMat.SetColor(BaseColorId, color);
            runtimeMat.color = color;
            meshRenderer.material = runtimeMat;
        }

        private void SetAvatarVisualsVisible(bool visible)
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].enabled = visible;
            }
        }

        private Material CreatePartMaterial(Color color, float smoothness = 0.25f, float metallic = 0f)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(shader);
            if (mat.HasProperty(BaseColorId))
                mat.SetColor(BaseColorId, color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", metallic);
            extraRuntimeMaterials.Add(mat);
            return mat;
        }

        private static GameObject CreateVisualPrimitive(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
                mr.sharedMaterial = mat;

            return go;
        }

        /// <summary>
        /// Uses the serialized BeanAvatarVisuals baked into NetworkPlayer.prefab (re-tinting the
        /// bean butt cheeks to match AssignedColor), or falls back to building them at runtime.
        /// </summary>
        private void BuildBeanVisualsAndShovel()
        {
            if (remoteVisualRoot != null)
                return;

            Transform existing = transform.Find("BeanAvatarVisuals");
            if (existing != null)
            {
                remoteVisualRoot = existing;
                remoteShovelPivot = existing.Find("ThirdPersonShovelPivot");
                if (remoteShovelPivot != null)
                {
                    remoteShovelRestLocalPos = remoteShovelPivot.localPosition;
                    remoteShovelRestLocalRot = remoteShovelPivot.localRotation;
                }

                // Tint the serialized bean butt cheeks to match this player's AssignedColor
                Transform cheeks = existing.Find("BeanCheeks");
                if (cheeks != null && runtimeMat != null)
                {
                    MeshRenderer[] cheekRenderers = cheeks.GetComponentsInChildren<MeshRenderer>(true);
                    for (int i = 0; i < cheekRenderers.Length; i++)
                        cheekRenderers[i].sharedMaterial = runtimeMat;
                }
                return;
            }

            GameObject rootObj = new GameObject("BeanAvatarVisuals");
            remoteVisualRoot = rootObj.transform;
            remoteVisualRoot.SetParent(transform, false);
            remoteVisualRoot.localPosition = Vector3.zero;
            remoteVisualRoot.localRotation = Quaternion.identity;

            // --- 1. Big Cyclops Bean Eye (+Z front face, protruding past capsule r = 0.50) ---
            Material eyeRimMat = CreatePartMaterial(new Color(0.12f, 0.11f, 0.14f, 1f), 0.3f, 0.05f);
            Material scleraMat = CreatePartMaterial(new Color(0.98f, 0.97f, 0.94f, 1f), 0.70f, 0f);
            Material pupilMat = CreatePartMaterial(new Color(0.05f, 0.05f, 0.07f, 1f), 0.90f, 0f);
            Material glintMat = CreatePartMaterial(Color.white, 0.95f, 0f);

            GameObject eyeGroup = new GameObject("CyclopsEye");
            eyeGroup.transform.SetParent(remoteVisualRoot, false);
            eyeGroup.transform.localPosition = new Vector3(0f, 0.42f, 0.48f);

            CreateVisualPrimitive(PrimitiveType.Sphere, "EyeRim", eyeGroup.transform,
                new Vector3(0f, 0f, -0.01f), Vector3.zero, new Vector3(0.52f, 0.44f, 0.22f), eyeRimMat);
            CreateVisualPrimitive(PrimitiveType.Sphere, "EyeSclera", eyeGroup.transform,
                new Vector3(0f, 0f, 0.03f), Vector3.zero, new Vector3(0.44f, 0.36f, 0.22f), scleraMat);
            CreateVisualPrimitive(PrimitiveType.Sphere, "EyePupil", eyeGroup.transform,
                new Vector3(0f, 0f, 0.11f), Vector3.zero, new Vector3(0.21f, 0.21f, 0.12f), pupilMat);
            CreateVisualPrimitive(PrimitiveType.Sphere, "EyeGlint", eyeGroup.transform,
                new Vector3(0.06f, 0.06f, 0.16f), Vector3.zero, new Vector3(0.065f, 0.065f, 0.045f), glintMat);

            // --- 2. Bean Butt Cheeks (-Z lower back, protruding past capsule r = 0.50) ---
            Material cheekMat = runtimeMat != null ? runtimeMat : CreatePartMaterial(AssignedColor, 0.25f, 0f);
            GameObject buttGroup = new GameObject("BeanCheeks");
            buttGroup.transform.SetParent(remoteVisualRoot, false);
            buttGroup.transform.localPosition = new Vector3(0f, -0.34f, -0.44f);

            CreateVisualPrimitive(PrimitiveType.Sphere, "LeftCheek", buttGroup.transform,
                new Vector3(-0.18f, 0f, 0f), Vector3.zero, new Vector3(0.48f, 0.44f, 0.48f), cheekMat);
            CreateVisualPrimitive(PrimitiveType.Sphere, "RightCheek", buttGroup.transform,
                new Vector3(0.18f, 0f, 0f), Vector3.zero, new Vector3(0.48f, 0.44f, 0.48f), cheekMat);

            // --- 3. Third-Person Held Shovel (right side of the bean) ---
            GameObject shovelPivotObj = new GameObject("ThirdPersonShovelPivot");
            remoteShovelPivot = shovelPivotObj.transform;
            remoteShovelPivot.SetParent(remoteVisualRoot, false);
            remoteShovelRestLocalPos = new Vector3(0.58f, 0.02f, 0.34f);
            remoteShovelRestLocalRot = Quaternion.Euler(26f, -10f, 6f);
            remoteShovelPivot.localPosition = remoteShovelRestLocalPos;
            remoteShovelPivot.localRotation = remoteShovelRestLocalRot;

            Material woodMat = CreatePartMaterial(new Color(0.46f, 0.27f, 0.13f, 1f), 0.2f, 0f);
            Material metalMat = CreatePartMaterial(new Color(0.68f, 0.72f, 0.76f, 1f), 0.65f, 0.75f);
            Material gripMat = CreatePartMaterial(new Color(0.24f, 0.15f, 0.08f, 1f), 0.25f, 0f);

            // Single-axis aligned fallback shovel (all parts strictly connected along local +Y)
            GameObject model = new GameObject("ShovelModel");
            model.transform.SetParent(remoteShovelPivot, false);
            model.transform.localRotation = Quaternion.Euler(68f, 0f, 0f);

            CreateVisualPrimitive(PrimitiveType.Cylinder, "ShovelShaft", model.transform,
                new Vector3(0f, 0.0f, 0f), Vector3.zero, new Vector3(0.055f, 0.48f, 0.055f), woodMat);
            CreateVisualPrimitive(PrimitiveType.Cylinder, "ShovelGrip", model.transform,
                new Vector3(0f, -0.48f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.055f, 0.11f, 0.055f), gripMat);
            CreateVisualPrimitive(PrimitiveType.Cylinder, "ShovelCollar", model.transform,
                new Vector3(0f, 0.50f, 0f), Vector3.zero, new Vector3(0.075f, 0.09f, 0.075f), metalMat);
            CreateVisualPrimitive(PrimitiveType.Cube, "ShovelBlade", model.transform,
                new Vector3(0f, 0.68f, 0f), Vector3.zero, new Vector3(0.26f, 0.30f, 0.032f), metalMat);
        }

        private void UpdateRemoteShovelAndBob()
        {
            if (remoteShovelPivot == null)
                return;

            // Gentle walk bob for remote players so movement looks lively
            float dt = Mathf.Max(0.0001f, Time.deltaTime);
            Vector3 horizontalDelta = transform.position - lastRemotePos;
            horizontalDelta.y = 0f;
            float speed = horizontalDelta.magnitude / dt;
            lastRemotePos = transform.position;

            float walkBobY = 0f;
            if (speed > 0.25f)
            {
                remoteWalkPhase += dt * Mathf.Clamp(speed * 2.1f, 5f, 13f);
                walkBobY = Mathf.Sin(remoteWalkPhase) * 0.035f;
            }
            else
            {
                remoteWalkPhase = Mathf.Lerp(remoteWalkPhase, 0f, dt * 6f);
            }

            if (isRemoteSwinging)
            {
                remoteSwingElapsed += dt;
                float t = Mathf.Clamp01(remoteSwingElapsed / RemoteSwingDuration);

                const float windupEnd = 0.25f;
                const float strikeEnd = 0.50f;
                Vector3 windupPos = new Vector3(0.05f, 0.18f, -0.10f);
                Vector3 windupRot = new Vector3(-38f, 10f, -12f);
                Vector3 strikePos = new Vector3(-0.08f, -0.16f, 0.26f);
                Vector3 strikeRot = new Vector3(66f, -16f, 14f);

                Vector3 posOffset;
                Vector3 rotOffset;
                if (t < windupEnd)
                {
                    float u = SmoothStep01(t / windupEnd);
                    posOffset = Vector3.LerpUnclamped(Vector3.zero, windupPos, u);
                    rotOffset = Vector3.LerpUnclamped(Vector3.zero, windupRot, u);
                }
                else if (t < strikeEnd)
                {
                    float u = SmoothStep01((t - windupEnd) / (strikeEnd - windupEnd));
                    posOffset = Vector3.LerpUnclamped(windupPos, strikePos, u);
                    rotOffset = Vector3.LerpUnclamped(windupRot, strikeRot, u);
                }
                else
                {
                    float u = SmoothStep01((t - strikeEnd) / (1f - strikeEnd));
                    posOffset = Vector3.LerpUnclamped(strikePos, Vector3.zero, u);
                    rotOffset = Vector3.LerpUnclamped(strikeRot, Vector3.zero, u);
                }

                remoteShovelPivot.localPosition = remoteShovelRestLocalPos + posOffset + new Vector3(0f, walkBobY, 0f);
                remoteShovelPivot.localRotation = remoteShovelRestLocalRot * Quaternion.Euler(rotOffset);

                if (t >= 1f)
                {
                    isRemoteSwinging = false;
                    remoteShovelPivot.localPosition = remoteShovelRestLocalPos;
                    remoteShovelPivot.localRotation = remoteShovelRestLocalRot;
                }
            }
            else
            {
                float idleSway = Mathf.Sin(Time.time * 1.7f + OwnerId) * 0.012f;
                remoteShovelPivot.localPosition = remoteShovelRestLocalPos + new Vector3(0f, idleSway + walkBobY, 0f);
                remoteShovelPivot.localRotation = remoteShovelRestLocalRot * Quaternion.Euler(walkBobY * 140f, 0f, 0f);
            }
        }

        private static float SmoothStep01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }
}
