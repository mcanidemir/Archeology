using System;
using System.Collections.Generic;
using System.IO;
using Archeology.Artifacts;
using Archeology.Mining;
using Archeology.Shop;
using UnityEngine;

namespace Archeology.Saving
{
    /// <summary>
    /// JSON save/load manager supporting 3 independent save slots stored in
    /// Application.persistentDataPath/Saves/slot_1.json .. slot_3.json.
    /// Captures and restores 3D dirt dig history, collected buried cubes, player inventory,
    /// cleaning stations, display pedestals, and player pose.
    /// </summary>
    public static class SaveManager
    {
        public const int SlotCount = 3;

        public static int ActiveSlotIndex { get; private set; } = -1;
        public static bool HasActiveSlot => ActiveSlotIndex >= 0 && ActiveSlotIndex < SlotCount;

        private static readonly List<Vector3> SessionCollectedPositions = new List<Vector3>(32);
        private static Vector3 defaultPlayerSpawnPos;
        private static bool hasCapturedDefaultSpawn;

        public static string SavesDirectory => Path.Combine(Application.persistentDataPath, "Saves");

        public static string GetSlotPath(int slotIndex)
        {
            return Path.Combine(SavesDirectory, $"slot_{slotIndex + 1}.json");
        }

        public static bool SlotExists(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SlotCount)
                return false;

            return File.Exists(GetSlotPath(slotIndex));
        }

        public static void RecordCollectedArtifact(Vector3 worldPos)
        {
            for (int i = 0; i < SessionCollectedPositions.Count; i++)
            {
                if ((SessionCollectedPositions[i] - worldPos).sqrMagnitude < 0.04f)
                    return;
            }
            SessionCollectedPositions.Add(worldPos);
        }

        public static SaveSlotSummary GetSlotSummary(int slotIndex)
        {
            SaveSlotSummary summary = new SaveSlotSummary
            {
                SlotIndex = slotIndex,
                Exists = false,
                SlotName = $"EXPEDITION {slotIndex + 1}",
                LastSavedDisplay = "Empty Slot"
            };

            string path = GetSlotPath(slotIndex);
            if (!File.Exists(path))
                return summary;

            try
            {
                string json = File.ReadAllText(path);
                SaveFileData data = JsonUtility.FromJson<SaveFileData>(json);
                if (data == null)
                    return summary;

                summary.Exists = true;
                summary.SlotName = string.IsNullOrEmpty(data.slotName) ? $"EXPEDITION {slotIndex + 1}" : data.slotName;
                summary.TotalDigs = data.totalDigs;
                summary.RelicsFound = data.relicsFound;
                summary.RelicsCleaned = data.relicsCleaned;

                if (DateTime.TryParse(data.lastSavedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime utc))
                {
                    summary.LastSavedDisplay = utc.ToLocalTime().ToString("yyyy-MM-dd  HH:mm");
                }
                else
                {
                    summary.LastSavedDisplay = "Saved";
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[SaveManager] Could not read summary for slot {slotIndex + 1}: {ex.Message}");
            }

            return summary;
        }

        public static int ActiveWorldSeed { get; private set; } = 12345;

        public static int GenerateFreshSeed()
        {
            int seed = Guid.NewGuid().GetHashCode() ^ Environment.TickCount;
            if (seed == 0) seed = 1337;
            return Mathf.Abs(seed);
        }

        public static void StartNewSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SlotCount)
                return;

            CaptureDefaultSpawnIfNeeded();
            int freshSeed = GenerateFreshSeed();
            ResetWorldToFreshState(freshSeed);

            ActiveSlotIndex = slotIndex;
            SaveSlot(slotIndex);
        }

        public static bool LoadSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SlotCount)
                return false;

            string path = GetSlotPath(slotIndex);
            if (!File.Exists(path))
            {
                StartNewSlot(slotIndex);
                return true;
            }

            try
            {
                CaptureDefaultSpawnIfNeeded();

                string json = File.ReadAllText(path);
                SaveFileData data = JsonUtility.FromJson<SaveFileData>(json);
                if (data == null)
                {
                    StartNewSlot(slotIndex);
                    return true;
                }

                int seedToUse = data.worldSeed != 0 ? data.worldSeed : GenerateFreshSeed();
                ResetWorldToFreshState(seedToUse);
                ApplySaveDataToWorld(data);
                ActiveSlotIndex = slotIndex;
                Debug.Log($"[SaveManager] Loaded Slot {slotIndex + 1} (seed {seedToUse}, {data.totalDigs} digs, {data.inventoryItems.Count} inventory items).");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveManager] Failed to load slot {slotIndex + 1}: {ex}");
                return false;
            }
        }

        public static bool SaveActiveSlot()
        {
            if (!HasActiveSlot)
                return false;

            return SaveSlot(ActiveSlotIndex);
        }

        public static bool SaveSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SlotCount)
                return false;

            try
            {
                if (!Directory.Exists(SavesDirectory))
                    Directory.CreateDirectory(SavesDirectory);

                SaveFileData data = CaptureWorldState(slotIndex);
                string json = JsonUtility.ToJson(data, true);
                File.WriteAllText(GetSlotPath(slotIndex), json);

                ActiveSlotIndex = slotIndex;
                Debug.Log($"[SaveManager] Saved Slot {slotIndex + 1} to {GetSlotPath(slotIndex)}");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"[SaveManager] Failed to save slot {slotIndex + 1}: {ex}");
                return false;
            }
        }

        public static void DeleteSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= SlotCount)
                return;

            string path = GetSlotPath(slotIndex);
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            if (ActiveSlotIndex == slotIndex)
            {
                ActiveSlotIndex = -1;
            }
        }

        public static void ClearActiveSlotSelection()
        {
            ActiveSlotIndex = -1;
        }

        /// <summary>
        /// Clears any local save state when joining a remote Host so the client starts from a clean slate
        /// before receiving the Host's synced world seed, digs, stations, and pedestals.
        /// </summary>
        public static void ResetWorldForRemoteClient()
        {
            CaptureDefaultSpawnIfNeeded();
            ActiveSlotIndex = -1;
            ResetWorldToFreshState(12345);
        }

        private static void CaptureDefaultSpawnIfNeeded()
        {
            if (hasCapturedDefaultSpawn)
                return;

            PlayerMovement pm = UnityEngine.Object.FindFirstObjectByType<PlayerMovement>();
            if (pm != null)
            {
                defaultPlayerSpawnPos = pm.transform.position;
                hasCapturedDefaultSpawn = true;
            }
        }

        private static void ResetWorldToFreshState(int worldSeed)
        {
            ActiveWorldSeed = worldSeed;
            SessionCollectedPositions.Clear();

            // 1. Reset all dirt mounds and respawn buried items using this save's unique seed
            DiggableDirtPatch[] patches = UnityEngine.Object.FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int i = 0; i < patches.Length; i++)
            {
                patches[i].ResetDirt();
                BuriedItemSpawner spawner = patches[i].GetComponent<BuriedItemSpawner>();
                if (spawner != null)
                    spawner.SetSeedAndRespawn(worldSeed + i * 97);
            }

            // 2. Clear player inventory
            PlayerInventory inventory = UnityEngine.Object.FindFirstObjectByType<PlayerInventory>();
            if (inventory != null)
                inventory.Clear();

            // 3. Clear cleaning stations
            CleaningStation[] stations = UnityEngine.Object.FindObjectsByType<CleaningStation>(FindObjectsSortMode.None);
            for (int i = 0; i < stations.Length; i++)
            {
                stations[i].ApplyNetworkRemove();
            }

            // 4. Clear display pedestals
            DisplayPedestal[] pedestals = UnityEngine.Object.FindObjectsByType<DisplayPedestal>(FindObjectsSortMode.None);
            for (int i = 0; i < pedestals.Length; i++)
            {
                pedestals[i].ApplyNetworkRemove();
            }

            // 5. Reset economy & upgrades
            EconomyManager econ = EconomyManager.EnsureExists();
            econ.ResetToFreshState();

            // 6. Return player to default spawn pose
            PlayerMovement pm = UnityEngine.Object.FindFirstObjectByType<PlayerMovement>();
            if (pm != null && hasCapturedDefaultSpawn)
            {
                pm.Teleport(defaultPlayerSpawnPos);
            }
        }

        private static SaveFileData CaptureWorldState(int slotIndex)
        {
            SaveFileData data = new SaveFileData
            {
                slotIndex = slotIndex,
                slotName = $"EXPEDITION {slotIndex + 1}",
                lastSavedUtc = DateTime.UtcNow.ToString("O"),
                worldSeed = ActiveWorldSeed
            };

            // Player pose
            PlayerMovement pm = UnityEngine.Object.FindFirstObjectByType<PlayerMovement>();
            if (pm != null)
            {
                data.playerPosition = pm.transform.position;
                data.hasSavedPlayerPose = true;
            }

            PlayerCam cam = UnityEngine.Object.FindFirstObjectByType<PlayerCam>();
            if (cam != null)
            {
                data.playerYaw = cam.Yaw;
                data.playerPitch = cam.Pitch;
            }

            // Dirt patches
            DiggableDirtPatch[] patches = UnityEngine.Object.FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int i = 0; i < patches.Length; i++)
            {
                IReadOnlyList<DiggableDirtPatch.CarveOperation> history = patches[i].CarveHistory;
                DigPatchSaveData patchData = new DigPatchSaveData
                {
                    patchPosition = patches[i].transform.position
                };

                if (history != null)
                {
                    for (int c = 0; c < history.Count; c++)
                    {
                        patchData.carves.Add(new CarveOpSaveData
                        {
                            point = history[c].Point,
                            normal = history[c].Normal,
                            damage = history[c].Damage
                        });
                    }
                    data.totalDigs += history.Count;
                }

                data.dirtPatches.Add(patchData);
            }

            // Collected buried artifacts
            data.collectedArtifactPositions.AddRange(SessionCollectedPositions);

            // Player inventory
            int cleanedCount = 0;
            PlayerInventory inventory = UnityEngine.Object.FindFirstObjectByType<PlayerInventory>();
            if (inventory != null)
            {
                IReadOnlyList<InventoryItem> items = inventory.Items;
                for (int i = 0; i < items.Count; i++)
                {
                    InventoryItem item = items[i];
                    if (item.IsClean) cleanedCount++;
                    data.inventoryItems.Add(new InventoryItemSaveData
                    {
                        displayName = item.DisplayName,
                        dirtMask = item.DirtPartRemaining != null ? (bool[])item.DirtPartRemaining.Clone() : Array.Empty<bool>(),
                        hasPaidShowcaseBonus = item.HasPaidShowcaseBonus
                    });
                }
            }

            // Cleaning stations
            CleaningStation[] stations = UnityEngine.Object.FindObjectsByType<CleaningStation>(FindObjectsSortMode.None);
            for (int i = 0; i < stations.Length; i++)
            {
                if (!stations[i].HasArtifact || stations[i].CurrentArtifact == null)
                    continue;

                CollectibleArtifact art = stations[i].CurrentArtifact;
                bool[] mask = art.CaptureDirtMask();
                bool isClean = art.RemainingDirtCount == 0;
                if (isClean) cleanedCount++;

                data.cleaningStations.Add(new StationSaveData
                {
                    stationPosition = stations[i].transform.position,
                    displayName = art.DisplayName,
                    dirtMask = mask,
                    localRotation = art.transform.localRotation
                });
            }

            // Display pedestals
            DisplayPedestal[] pedestals = UnityEngine.Object.FindObjectsByType<DisplayPedestal>(FindObjectsSortMode.None);
            for (int i = 0; i < pedestals.Length; i++)
            {
                if (!pedestals[i].HasArtifact)
                    continue;

                cleanedCount++;
                string itemName = pedestals[i].DisplayedItem != null
                    ? pedestals[i].DisplayedItem.DisplayName
                    : "Relic Cube";

                data.displayPedestals.Add(new PedestalSaveData
                {
                    pedestalPosition = pedestals[i].transform.position,
                    displayName = itemName
                });
            }

            data.relicsFound = data.inventoryItems.Count + data.cleaningStations.Count + data.displayPedestals.Count;
            data.relicsCleaned = cleanedCount;

            EconomyManager econ = EconomyManager.EnsureExists();
            econ.ExportSaveState(out data.gold, out data.upgradeKeys, out data.upgradeLevels);

            DinosaurExhibit trex = DinosaurExhibit.FindBySpecies(DinosaurSpecies.TRex);
            DinosaurExhibit trike = DinosaurExhibit.FindBySpecies(DinosaurSpecies.Triceratops);
            DinosaurExhibit raptor = DinosaurExhibit.FindBySpecies(DinosaurSpecies.Velociraptor);
            data.trexBonesAssembled = trex != null ? trex.NormalAssembledCount : 0;
            data.trexRareBonesAssembled = trex != null ? trex.RareAssembledCount : 0;
            data.triceratopsBonesAssembled = trike != null ? trike.NormalAssembledCount : 0;
            data.triceratopsRareBonesAssembled = trike != null ? trike.RareAssembledCount : 0;
            data.velociraptorBonesAssembled = raptor != null ? raptor.NormalAssembledCount : 0;
            data.velociraptorRareBonesAssembled = raptor != null ? raptor.RareAssembledCount : 0;
            return data;
        }

        private static void ApplySaveDataToWorld(SaveFileData data)
        {
            // 1. Replay dirt patch carves in one fast batch per patch
            DiggableDirtPatch[] patches = UnityEngine.Object.FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            if (data.dirtPatches != null)
            {
                for (int i = 0; i < data.dirtPatches.Count; i++)
                {
                    DigPatchSaveData savedPatch = data.dirtPatches[i];
                    if (savedPatch.carves == null || savedPatch.carves.Count == 0)
                        continue;

                    DiggableDirtPatch target = FindNearest(patches, savedPatch.patchPosition, 2f);
                    if (target == null)
                        continue;

                    int count = savedPatch.carves.Count;
                    Vector3[] points = new Vector3[count];
                    Vector3[] normals = new Vector3[count];
                    float[] damages = new float[count];
                    for (int c = 0; c < count; c++)
                    {
                        points[c] = savedPatch.carves[c].point;
                        normals[c] = savedPatch.carves[c].normal;
                        damages[c] = savedPatch.carves[c].damage;
                    }

                    target.ApplyNetworkCarveBatch(points, normals, damages);
                }
            }

            // 2. Remove already-collected buried cubes
            if (data.collectedArtifactPositions != null)
            {
                CollectibleArtifact[] sceneArtifacts = UnityEngine.Object.FindObjectsByType<CollectibleArtifact>(FindObjectsSortMode.None);
                for (int i = 0; i < data.collectedArtifactPositions.Count; i++)
                {
                    Vector3 pos = data.collectedArtifactPositions[i];
                    SessionCollectedPositions.Add(pos);

                    CollectibleArtifact closest = null;
                    float bestDistSq = 1.0f;
                    for (int a = 0; a < sceneArtifacts.Length; a++)
                    {
                        if (sceneArtifacts[a] == null || sceneArtifacts[a].IsOnCleaningStation)
                            continue;

                        float dSq = (sceneArtifacts[a].transform.position - pos).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            closest = sceneArtifacts[a];
                        }
                    }

                    if (closest != null)
                        UnityEngine.Object.Destroy(closest.gameObject);
                }
            }

            // 3. Restore player inventory items
            PlayerInventory inventory = UnityEngine.Object.FindFirstObjectByType<PlayerInventory>();
            if (inventory != null && data.inventoryItems != null)
            {
                for (int i = 0; i < data.inventoryItems.Count; i++)
                {
                    InventoryItemSaveData itemData = data.inventoryItems[i];
                    ArtifactRarity restoredRarity = CollectibleArtifact.ParseRarityFromName(itemData.displayName);
                    DinosaurSpecies restoredDino = CollectibleArtifact.ParseDinosaurSpeciesFromName(itemData.displayName);
                    bool restoredRare = CollectibleArtifact.ParseIsRareDinoBoneFromName(itemData.displayName);
                    InventoryItem restored = new InventoryItem(itemData.displayName, null, itemData.dirtMask, null, null, itemData.hasPaidShowcaseBonus, restoredRarity, restoredDino, restoredRare);
                    inventory.TryAddItem(restored);
                }
            }

            // 4. Restore cleaning stations
            CleaningStation[] stations = UnityEngine.Object.FindObjectsByType<CleaningStation>(FindObjectsSortMode.None);
            if (data.cleaningStations != null)
            {
                for (int i = 0; i < data.cleaningStations.Count; i++)
                {
                    StationSaveData stData = data.cleaningStations[i];
                    CleaningStation station = FindNearest(stations, stData.stationPosition, 1.5f);
                    if (station != null)
                    {
                        station.ApplyNetworkPlace(stData.displayName, stData.dirtMask);
                        station.ApplyNetworkRotation(stData.localRotation);
                    }
                }
            }

            // 5. Restore display pedestals
            DisplayPedestal[] pedestals = UnityEngine.Object.FindObjectsByType<DisplayPedestal>(FindObjectsSortMode.None);
            if (data.displayPedestals != null)
            {
                for (int i = 0; i < data.displayPedestals.Count; i++)
                {
                    PedestalSaveData pedData = data.displayPedestals[i];
                    DisplayPedestal pedestal = FindNearest(pedestals, pedData.pedestalPosition, 1.5f);
                    if (pedestal != null)
                    {
                        pedestal.ApplyNetworkPlace(pedData.displayName, false);
                    }
                }
            }

            // 6. Restore gold, purchased upgrades & dinosaur skeleton exhibit progress
            EconomyManager econ = EconomyManager.EnsureExists();
            econ.ImportSaveState(data.gold, data.upgradeKeys, data.upgradeLevels);
            DinosaurExhibit.FindBySpecies(DinosaurSpecies.TRex)?.ApplyNetworkAssembledCounts(data.trexBonesAssembled, data.trexRareBonesAssembled);
            DinosaurExhibit.FindBySpecies(DinosaurSpecies.Triceratops)?.ApplyNetworkAssembledCounts(data.triceratopsBonesAssembled, data.triceratopsRareBonesAssembled);
            DinosaurExhibit.FindBySpecies(DinosaurSpecies.Velociraptor)?.ApplyNetworkAssembledCounts(data.velociraptorBonesAssembled, data.velociraptorRareBonesAssembled);

            // 7. Restore player pose
            if (data.hasSavedPlayerPose)
            {
                PlayerMovement pm = UnityEngine.Object.FindFirstObjectByType<PlayerMovement>();
                if (pm != null)
                    pm.Teleport(data.playerPosition);

                PlayerCam cam = UnityEngine.Object.FindFirstObjectByType<PlayerCam>();
                if (cam != null)
                    cam.SetLookRotation(data.playerPitch, data.playerYaw);
            }
        }

        private static T FindNearest<T>(T[] items, Vector3 position, float maxDist) where T : Component
        {
            T best = null;
            float bestDistSq = maxDist * maxDist;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] == null) continue;
                float dSq = (items[i].transform.position - position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = items[i];
                }
            }
            return best;
        }
    }
}
