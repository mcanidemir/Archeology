using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archeology.Saving
{
    [Serializable]
    public class SaveFileData
    {
        public int slotIndex;
        public string slotName;
        public string lastSavedUtc;
        public int worldSeed;
        public int totalDigs;
        public int relicsFound;
        public int relicsCleaned;

        public int gold = 120;
        public List<string> upgradeKeys = new List<string>();
        public List<int> upgradeLevels = new List<int>();

        public int trexBonesAssembled;
        public int trexRareBonesAssembled;
        public int triceratopsBonesAssembled;
        public int triceratopsRareBonesAssembled;
        public int velociraptorBonesAssembled;
        public int velociraptorRareBonesAssembled;

        public Vector3 playerPosition;
        public float playerYaw;
        public float playerPitch;
        public bool hasSavedPlayerPose;

        public List<DigPatchSaveData> dirtPatches = new List<DigPatchSaveData>();
        public List<Vector3> collectedArtifactPositions = new List<Vector3>();
        public List<InventoryItemSaveData> inventoryItems = new List<InventoryItemSaveData>();
        public List<StationSaveData> cleaningStations = new List<StationSaveData>();
        public List<PedestalSaveData> displayPedestals = new List<PedestalSaveData>();
    }

    [Serializable]
    public class DigPatchSaveData
    {
        public Vector3 patchPosition;
        public List<CarveOpSaveData> carves = new List<CarveOpSaveData>();
    }

    [Serializable]
    public struct CarveOpSaveData
    {
        public Vector3 point;
        public Vector3 normal;
        public float damage;
    }

    [Serializable]
    public class InventoryItemSaveData
    {
        public string displayName;
        public bool[] dirtMask;
        public bool hasPaidShowcaseBonus;
    }

    [Serializable]
    public class StationSaveData
    {
        public Vector3 stationPosition;
        public string displayName;
        public bool[] dirtMask;
        public Quaternion localRotation;
    }

    [Serializable]
    public class PedestalSaveData
    {
        public Vector3 pedestalPosition;
        public string displayName;
    }

    public struct SaveSlotSummary
    {
        public int SlotIndex;
        public bool Exists;
        public string SlotName;
        public string LastSavedDisplay;
        public int TotalDigs;
        public int RelicsFound;
        public int RelicsCleaned;
    }
}
