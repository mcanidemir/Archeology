using System;
using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Mining;
using UnityEngine;

namespace Archeology.Shop
{
    /// <summary>
    /// Central player Gold currency & upgrade progression manager.
    /// Awards Gold for cleaning artifacts, placing relics on pedestals, and passive museum tours;
    /// applies purchased upgrades live to player, tool, museum, and dig site components.
    /// </summary>
    public class EconomyManager : MonoBehaviour
    {
        public static EconomyManager Instance { get; private set; }

        [Header("Starting Economy")]
        [SerializeField, Min(0)] private int startingGold = 120;
        [SerializeField, Min(1)] private int baseDirtClumpReward = 10;
        [SerializeField, Min(1)] private int baseCleanReward = 35;
        [SerializeField, Min(1)] private int basePedestalReward = 45;
        [SerializeField, Min(0.25f)] private float passiveIncomeInterval = 1f;
        [SerializeField, Min(0)] private int basePassivePerPedestal = 5;

        public int Gold { get; private set; }
        public bool InfiniteGoldEnabled { get; private set; }
        public event Action<int> GoldChanged;
        public event Action UpgradesChanged;
        /// <summary>Fired on dirt-clump / completion rewards: (amount, worldPos, comboStep, isCompletionBonus).</summary>
        public event Action<int, Vector3, int, bool> GoldFeedbackTriggered;

        // Global static events so NetworkPlayerAvatar replicates shared team Gold, upgrades & dig refills
        public static event Action<int> OnLocalGoldDelta;
        public static event Action<string, int, int> OnLocalUpgradePurchased;
        public static event Action<int, int> OnLocalDigSiteRefilled;

        /// <summary>Active connected player count (updated by NetworkPlayerAvatar; 1 in solo).</summary>
        public static int ActivePlayerCount { get; set; } = 1;
        /// <summary>True when running as a non-host multiplayer client (so only Host ticks passive income).</summary>
        public static bool IsRemoteClientOnly { get; set; }

        public float GetCostScaleMultiplier()
        {
            int players = Mathf.Max(1, ActivePlayerCount);
            return 1f + 0.5f * (players - 1);
        }

        public int GetScaledCost(ShopUpgradeItem item)
        {
            if (item == null)
                return 0;

            int currentLevel = GetUpgradeLevel(item.id);
            int baseLvlCost = item.GetCostForLevel(currentLevel);
            return Mathf.Max(1, Mathf.RoundToInt(baseLvlCost * GetCostScaleMultiplier()));
        }

        private readonly Dictionary<string, int> upgradeLevels = new Dictionary<string, int>();
        private float passiveIncomeTimer;
        private int cleanComboCount;
        private float lastClumpCleanTime;

        // Cached base stat snapshots so upgrades always compute cleanly without stacking drift
        private bool capturedBaseStats;
        private float baseMoveSpeed = 7f;
        private float baseJumpForce = 5.5f;
        private int baseInventoryCap = 8;
        private float baseDigRadius = 0.95f;
        private float baseDigStrength = 0.85f;
        private float baseSwingCooldown = 0.45f;
        private float baseRelicDensity = 0.6f;

        public static EconomyManager EnsureExists()
        {
            if (Instance != null)
                return Instance;

            Instance = FindFirstObjectByType<EconomyManager>();
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("EconomyManager");
            Instance = go.AddComponent<EconomyManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            Gold = startingGold;
            GoldFeedbackEffect.AttachTo(this);
        }

        private void OnEnable()
        {
            CleaningStation.OnAnyStationDirtUpdated += HandleStationDirtUpdated;
            DisplayPedestal.OnAnyPedestalShowcaseAwarded += HandlePedestalShowcaseAwarded;
        }

        private void OnDisable()
        {
            CleaningStation.OnAnyStationDirtUpdated -= HandleStationDirtUpdated;
            DisplayPedestal.OnAnyPedestalShowcaseAwarded -= HandlePedestalShowcaseAwarded;
        }

        private void Start()
        {
            CaptureBaseStatsIfNeeded();
            ApplyAllUpgradesToScene();
        }

        private void Update()
        {
            // Only Solo or the Host ticks passive museum income (Host broadcasts updated Team Gold to all clients)
            if (IsRemoteClientOnly)
                return;

            passiveIncomeTimer += Time.deltaTime;
            if (passiveIncomeTimer < passiveIncomeInterval)
                return;

            passiveIncomeTimer = 0f;
            AwardPassiveMuseumIncome();
        }

        public int GetUpgradeLevel(string upgradeId)
        {
            if (string.IsNullOrEmpty(upgradeId))
                return 0;

            return upgradeLevels.TryGetValue(upgradeId, out int lvl) ? lvl : 0;
        }

        public void AddGold(int amount)
        {
            if (amount <= 0)
                return;

            Gold += amount;
            GoldChanged?.Invoke(Gold);
            OnLocalGoldDelta?.Invoke(amount);
        }

        public void ApplyNetworkGold(int totalGold)
        {
            int clamped = Mathf.Max(0, totalGold);
            if (Gold == clamped)
                return;

            Gold = clamped;
            GoldChanged?.Invoke(Gold);
        }

        public void ApplyNetworkUpgrade(string upgradeId, int newLevel, int syncedGold)
        {
            if (!string.IsNullOrEmpty(upgradeId) && newLevel > 0)
            {
                upgradeLevels[upgradeId] = Mathf.Max(GetUpgradeLevel(upgradeId), newLevel);
            }

            Gold = Mathf.Max(0, syncedGold);
            ApplyAllUpgradesToScene();

            if (upgradeId == "permit_density")
            {
                BuriedItemSpawner[] spawners = FindObjectsByType<BuriedItemSpawner>(FindObjectsSortMode.None);
                for (int i = 0; i < spawners.Length; i++)
                    spawners[i].SpawnBuriedItems();
            }

            GoldChanged?.Invoke(Gold);
            UpgradesChanged?.Invoke();
        }

        public void ApplyNetworkDigSiteRefill(int worldSeed, int syncedGold)
        {
            Gold = Mathf.Max(0, syncedGold);
            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int i = 0; i < patches.Length; i++)
            {
                patches[i].ResetDirt();
                BuriedItemSpawner spawner = patches[i].GetComponent<BuriedItemSpawner>();
                if (spawner != null)
                    spawner.SetSeedAndRespawn(worldSeed + i * 97);
            }

            GoldChanged?.Invoke(Gold);
            UpgradesChanged?.Invoke();
        }

        public void ApplyNetworkEconomySnapshot(int syncedGold, string[] keys, int[] levels)
        {
            upgradeLevels.Clear();
            if (keys != null && levels != null)
            {
                int count = Mathf.Min(keys.Length, levels.Length);
                for (int i = 0; i < count; i++)
                {
                    if (!string.IsNullOrEmpty(keys[i]) && levels[i] > 0)
                        upgradeLevels[keys[i]] = levels[i];
                }
            }

            Gold = Mathf.Max(0, syncedGold);
            ApplyAllUpgradesToScene();
            GoldChanged?.Invoke(Gold);
            UpgradesChanged?.Invoke();
        }

        public void SetInfiniteGold(bool enabled)
        {
            InfiniteGoldEnabled = enabled;
            if (enabled && Gold < 999999)
            {
                Gold = 999999;
                GoldChanged?.Invoke(Gold);
            }
        }

        public void MaxAllUpgrades()
        {
            ShopType[] allTypes =
            {
                ShopType.PlayerUpgrades,
                ShopType.MuseumUpgrades,
                ShopType.ToolUpgrades,
                ShopType.DigPermits
            };

            for (int t = 0; t < allTypes.Length; t++)
            {
                List<ShopUpgradeItem> defaults = ShopCatalogConfig.CreateDefaultUpgrades(allTypes[t]);
                for (int i = 0; i < defaults.Count; i++)
                {
                    if (!defaults[i].IsRepeatable)
                    {
                        upgradeLevels[defaults[i].id] = defaults[i].maxLevel;
                    }
                }
            }

            ApplyAllUpgradesToScene();
            UpgradesChanged?.Invoke();
        }

        public bool TryPurchaseUpgrade(ShopUpgradeItem item)
        {
            if (item == null)
                return false;

            int currentLevel = GetUpgradeLevel(item.id);
            if (!item.IsRepeatable && currentLevel >= item.maxLevel)
                return false;

            int cost = GetScaledCost(item);
            if (!InfiniteGoldEnabled && Gold < cost)
                return false;

            if (!InfiniteGoldEnabled)
                Gold -= cost;
            else if (Gold < 999999)
                Gold = 999999;

            GoldChanged?.Invoke(Gold);

            if (item.effectType == UpgradeEffectType.RefillDigSite)
            {
                int freshSeed = Archeology.Saving.SaveManager.GenerateFreshSeed();
                ApplyNetworkDigSiteRefill(freshSeed, Gold);
                OnLocalDigSiteRefilled?.Invoke(freshSeed, Gold);
                return true;
            }

            int nextLevel = currentLevel + 1;
            if (!item.IsRepeatable)
            {
                upgradeLevels[item.id] = nextLevel;
            }

            ApplySingleEffect(item);
            UpgradesChanged?.Invoke();
            OnLocalUpgradePurchased?.Invoke(item.id, nextLevel, Gold);
            return true;
        }

        public void ResetToFreshState()
        {
            upgradeLevels.Clear();
            Gold = startingGold;
            passiveIncomeTimer = 0f;
            ApplyAllUpgradesToScene();
            GoldChanged?.Invoke(Gold);
            UpgradesChanged?.Invoke();
        }

        public void ExportSaveState(out int savedGold, out List<string> keys, out List<int> levels)
        {
            savedGold = Gold;
            keys = new List<string>(upgradeLevels.Count);
            levels = new List<int>(upgradeLevels.Count);
            foreach (KeyValuePair<string, int> kv in upgradeLevels)
            {
                keys.Add(kv.Key);
                levels.Add(kv.Value);
            }
        }

        public void ImportSaveState(int savedGold, List<string> keys, List<int> levels)
        {
            upgradeLevels.Clear();
            if (keys != null && levels != null)
            {
                int count = Mathf.Min(keys.Count, levels.Count);
                for (int i = 0; i < count; i++)
                {
                    if (!string.IsNullOrEmpty(keys[i]) && levels[i] > 0)
                        upgradeLevels[keys[i]] = levels[i];
                }
            }

            Gold = Mathf.Max(0, savedGold);
            ApplyAllUpgradesToScene();
            GoldChanged?.Invoke(Gold);
            UpgradesChanged?.Invoke();
        }

        private float GetTicketMultiplier()
        {
            return 1f + GetUpgradeLevel("museum_tickets") * 0.25f;
        }

        private void HandleStationDirtUpdated(Vector3 stationPos, bool[] dirtMask, Vector3 hitPoint, Vector3 hitNormal, bool clumpRemoved, bool fullyCleaned)
        {
            float rarityMult = ResolveStationRarityMultiplier(stationPos);

            if (clumpRemoved)
            {
                if (Time.time - lastClumpCleanTime > 4.5f)
                    cleanComboCount = 0;

                lastClumpCleanTime = Time.time;
                cleanComboCount++;

                int clumpReward = Mathf.RoundToInt(baseDirtClumpReward * rarityMult * GetTicketMultiplier());
                AddGold(clumpReward);
                GoldFeedbackTriggered?.Invoke(clumpReward, hitPoint, cleanComboCount, false);
            }

            if (fullyCleaned)
            {
                int bonus = GetUpgradeLevel("museum_curator") * 25;
                int reward = Mathf.RoundToInt((baseCleanReward + bonus) * rarityMult * GetTicketMultiplier());
                AddGold(reward);
                GoldFeedbackTriggered?.Invoke(reward, hitPoint + Vector3.up * 0.14f, cleanComboCount + 1, true);
                cleanComboCount = 0;
            }
        }

        private static float ResolveStationRarityMultiplier(Vector3 stationPos)
        {
            CleaningStation[] stations = FindObjectsByType<CleaningStation>(FindObjectsSortMode.None);
            float bestDistSq = 4f;
            float mult = 1f;
            for (int i = 0; i < stations.Length; i++)
            {
                float dSq = (stations[i].transform.position - stationPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    if (stations[i].CurrentItem != null)
                        mult = CollectibleArtifact.GetRarityValueMultiplier(stations[i].CurrentItem.Rarity);
                }
            }
            return mult;
        }

        private void HandlePedestalShowcaseAwarded(DisplayPedestal pedestal, InventoryItem item, bool isFirstTime)
        {
            if (!isFirstTime)
                return;

            float rarityMult = item != null ? CollectibleArtifact.GetRarityValueMultiplier(item.Rarity) : 1f;
            int reward = Mathf.RoundToInt(basePedestalReward * rarityMult * GetTicketMultiplier());
            AddGold(reward);
        }

        private void AwardPassiveMuseumIncome()
        {
            DisplayPedestal[] pedestals = FindObjectsByType<DisplayPedestal>(FindObjectsSortMode.None);
            int perPedestal = basePassivePerPedestal + GetUpgradeLevel("museum_tours") * 2;
            float totalRaw = 0f;
            for (int i = 0; i < pedestals.Length; i++)
            {
                if (pedestals[i].HasArtifact)
                {
                    float rarityMult = pedestals[i].DisplayedItem != null
                        ? CollectibleArtifact.GetRarityValueMultiplier(pedestals[i].DisplayedItem.Rarity)
                        : 1f;
                    totalRaw += perPedestal * rarityMult;
                }
            }

            if (totalRaw <= 0f)
                return;

            int total = Mathf.RoundToInt(totalRaw * GetTicketMultiplier());
            AddGold(total);
        }

        private void CaptureBaseStatsIfNeeded()
        {
            if (capturedBaseStats)
                return;

            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null)
            {
                baseMoveSpeed = pm.MoveSpeed;
                baseJumpForce = pm.JumpForce;
            }

            // Keep starting satchel capacity at 8 (upgradable via Expanded Relic Satchel)
            baseInventoryCap = 8;

            DiggableDirtPatch patch = FindFirstObjectByType<DiggableDirtPatch>();
            if (patch != null)
            {
                baseDigRadius = patch.DigRadius;
                baseDigStrength = patch.DigStrength;
            }

            BuriedItemSpawner spawner = FindFirstObjectByType<BuriedItemSpawner>();
            if (spawner != null)
                baseRelicDensity = spawner.ItemsPer25Volume;

            Mining.Mining mining = FindFirstObjectByType<Mining.Mining>();
            if (mining != null && mining.EquippedShovel != null)
                baseSwingCooldown = mining.EquippedShovel.SwingCooldown;

            capturedBaseStats = true;
        }

        private void ApplySingleEffect(ShopUpgradeItem item)
        {
            if (item.effectType == UpgradeEffectType.ConsumableTNT)
            {
                ConsumableManager.EnsureExists().AddConsumable(ConsumableType.TNT, 1);
                return;
            }
            if (item.effectType == UpgradeEffectType.ConsumableCaveFlare)
            {
                ConsumableManager.EnsureExists().AddConsumable(ConsumableType.CaveFlare, 1);
                return;
            }
            if (item.effectType == UpgradeEffectType.ConsumableEspresso)
            {
                ConsumableManager.EnsureExists().AddConsumable(ConsumableType.Espresso, 1);
                return;
            }

            if (item.effectType == UpgradeEffectType.RefillDigSite)
            {
                int freshSeed = Archeology.Saving.SaveManager.GenerateFreshSeed();
                DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
                for (int i = 0; i < patches.Length; i++)
                {
                    patches[i].ResetDirt();
                    BuriedItemSpawner spawner = patches[i].GetComponent<BuriedItemSpawner>();
                    if (spawner != null)
                        spawner.SetSeedAndRespawn(freshSeed + i * 97);
                }
                return;
            }

            ApplyAllUpgradesToScene();

            if (item.effectType == UpgradeEffectType.RelicDensity)
            {
                BuriedItemSpawner[] spawners = FindObjectsByType<BuriedItemSpawner>(FindObjectsSortMode.None);
                for (int i = 0; i < spawners.Length; i++)
                    spawners[i].SpawnBuriedItems();
            }
        }

        public void ApplyAllUpgradesToScene()
        {
            CaptureBaseStatsIfNeeded();

            float speedBoost = ConsumableManager.Instance != null ? ConsumableManager.Instance.SpeedMultiplier : 1f;
            float swingBoost = ConsumableManager.Instance != null ? ConsumableManager.Instance.SwingCooldownMultiplier : 1f;

            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null)
            {
                pm.SetMoveSpeed((baseMoveSpeed + GetUpgradeLevel("player_speed") * 1.2f) * speedBoost);
                pm.SetJumpForce(baseJumpForce + GetUpgradeLevel("player_jump") * 0.75f);
            }

            PlayerInventory inv = FindFirstObjectByType<PlayerInventory>();
            if (inv != null)
            {
                inv.SetMaxCapacity(baseInventoryCap + GetUpgradeLevel("player_satchel") * 6);
            }

            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            float newRadius = baseDigRadius + GetUpgradeLevel("tool_radius") * 0.22f;
            float newStrength = baseDigStrength + GetUpgradeLevel("tool_strength") * 0.20f;
            for (int i = 0; i < patches.Length; i++)
            {
                patches[i].SetDigStats(newRadius, newStrength);
            }

            BuriedItemSpawner[] spawners = FindObjectsByType<BuriedItemSpawner>(FindObjectsSortMode.None);
            float newDensity = baseRelicDensity + GetUpgradeLevel("permit_density") * 0.35f;
            for (int i = 0; i < spawners.Length; i++)
            {
                spawners[i].SetItemsPer25Volume(newDensity);
            }

            Mining.Mining mining = FindFirstObjectByType<Mining.Mining>();
            if (mining != null && mining.EquippedShovel != null)
            {
                float newSwingCd = Mathf.Max(0.10f, (baseSwingCooldown - GetUpgradeLevel("tool_swing") * 0.06f) * swingBoost);
                mining.EquippedShovel.SetSwingCooldown(newSwingCd);
            }

            CleaningStation[] stations = FindObjectsByType<CleaningStation>(FindObjectsSortMode.None);
            float newBrushCd = Mathf.Max(0.12f, 0.50f - GetUpgradeLevel("permit_brush") * 0.08f);
            for (int i = 0; i < stations.Length; i++)
            {
                stations[i].SetBrushCooldown(newBrushCd);
            }

            int compassLevel = GetUpgradeLevel("tool_relic_arrow");
            RelicCompassArrow compass = RelicCompassArrow.EnsureOnMainCamera();
            if (compass != null)
            {
                compass.SetCompassLevel(compassLevel);
            }

            // Apply Climbing Rope & Winch upgrade (Lv.0 = locked, Lv.1..3 = unlocked & faster)
            DigPitRopeSystem rope = FindFirstObjectByType<DigPitRopeSystem>();
            if (rope != null)
            {
                rope.SetRopeLevel(GetUpgradeLevel("tool_climbing_rope"));
            }

            // Apply Deep-Dive Oxygen Tank & Headlamp Battery upgrades
            Archeology.Player.OxygenAndHeadlampSystem oxyLamp = FindFirstObjectByType<Archeology.Player.OxygenAndHeadlampSystem>();
            if (oxyLamp != null)
            {
                oxyLamp.ApplyOxygenUpgradeLevel(GetUpgradeLevel("player_oxygen_tank"));
                oxyLamp.ApplyHeadlampUpgradeLevel(GetUpgradeLevel("tool_headlamp_battery"));
            }
        }
    }
}
