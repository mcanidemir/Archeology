using System.Collections.Generic;
using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Spawns replaceable GameObjects (e.g., cubes, fossils, relics) buried inside a
    /// <see cref="DiggableDirtPatch"/> based on the mound's total volume.
    /// </summary>
    [RequireComponent(typeof(DiggableDirtPatch))]
    public class BuriedItemSpawner : MonoBehaviour
    {
        [Header("Spawnable Items")]
        [Tooltip("Fallback prefabs if per-rarity prefabs are not found in Resources/Artifacts/.")]
        [SerializeField] private GameObject[] itemPrefabs;
        [Tooltip("Optional Inspector overrides per rarity (0=Common, 1=Uncommon, 2=Rare, 3=Epic, 4=Legendary). Auto-loads Resources/Artifacts/Artifact_<Rarity> if empty.")]
        [SerializeField] private GameObject[] rarityPrefabs = new GameObject[5];

        [Header("Volume Density")]
        [Tooltip("Number of items spawned per 25 cubic meters of dirt volume.")]
        [SerializeField, Min(0f)] private float itemsPer25Volume = 0.6f;
        [SerializeField, Min(0)] private int minItems = 1;
        [SerializeField, Min(1)] private int maxItems = 260;
        [Tooltip("Depth (meters from the bottom bedrock) where Dinosaur Bones spawn alongside artifacts (last 20m).")]
        [SerializeField, Min(5f)] private float dinosaurZoneBottomMeters = 20f;
        [SerializeField, Min(10)] private int dinosaurBonesToBury = 85;

        [Header("Placement Inside Mound")]
        [SerializeField] private int randomSeed = 12345;
        [SerializeField, Min(0.1f)] private float sideMargin = 0.65f;
        [SerializeField, Min(0.1f)] private float bottomMargin = 0.45f;
        [SerializeField, Min(0.1f)] private float topMargin = 0.55f;
        [SerializeField, Min(0f)] private float minSpacing = 1.1f;
        [SerializeField] private bool randomizeRotation = true;
        [SerializeField] private bool spawnOnStart = true;

        private const string ContainerName = "BuriedItems";

        private DiggableDirtPatch dirtPatch;
        private readonly List<GameObject> spawnedItems = new List<GameObject>();

        public IReadOnlyList<GameObject> SpawnedItems => spawnedItems;
        public float ItemsPer25Volume => itemsPer25Volume;
        public int RandomSeed => randomSeed;

        public void SetItemsPer25Volume(float value)
        {
            itemsPer25Volume = Mathf.Max(0f, value);
        }

        public void SetSeedAndRespawn(int newSeed)
        {
            randomSeed = newSeed == 0 ? 1 : newSeed;
            SpawnBuriedItems();
        }

        private void Awake()
        {
            dirtPatch = GetComponent<DiggableDirtPatch>();
        }

        private void Start()
        {
            if (spawnOnStart)
            {
                SpawnBuriedItems();
            }
        }

        /// <summary>
        /// Calculates how many items belong in this dirt mound based on its total volume.
        /// </summary>
        public int CalculateItemCount()
        {
            if (dirtPatch == null)
                dirtPatch = GetComponent<DiggableDirtPatch>();

            if (dirtPatch == null || itemsPer25Volume <= 0f)
                return 0;

            int count = Mathf.RoundToInt((dirtPatch.TotalVolume / 25f) * itemsPer25Volume);
            return Mathf.Clamp(count, minItems, maxItems);
        }

        /// <summary>
        /// Clears any previously spawned items and buries a fresh set of GameObjects inside the mound.
        /// </summary>
        [ContextMenu("Respawn Buried Items")]
        public void SpawnBuriedItems()
        {
            if (dirtPatch == null)
                dirtPatch = GetComponent<DiggableDirtPatch>();

            if (dirtPatch == null)
                return;

            ClearSpawnedItems();

            int targetCount = CalculateItemCount();
            if (targetCount <= 0)
                return;

            Transform container = GetOrCreateContainer();

            float halfX = Mathf.Max(0.05f, dirtPatch.Width * 0.5f - sideMargin);
            float halfZ = Mathf.Max(0.05f, dirtPatch.Length * 0.5f - sideMargin);
            float minY = Mathf.Clamp(bottomMargin, 0.1f, dirtPatch.Height * 0.5f);
            float maxY = Mathf.Max(minY + 0.05f, dirtPatch.Height - topMargin);

            List<Vector3> chosenPositions = new List<Vector3>(targetCount);
            float minSpacingSq = minSpacing * minSpacing;
            // Deterministic PRNG so Host and all Clients spawn buried cubes in identical positions
            System.Random rng = new System.Random(randomSeed);

            // 1. Spawn regular stratified Artifacts across the full 100m pit (0m..100m, including the bottom 20m!)
            for (int i = 0; i < targetCount; i++)
            {
                Artifacts.ArtifactRarity rarity = PickRarityForIndex(i, targetCount, rng);
                GetDepthRangeForRarity(rarity, minY, maxY, out float tierMinY, out float tierMaxY);

                Vector3 localPos = PickBuriedPosition(halfX, halfZ, tierMinY, tierMaxY, chosenPositions, minSpacingSq, rng);
                chosenPositions.Add(localPos);

                Quaternion localRot = randomizeRotation
                    ? Quaternion.Euler(NextFloat(rng, 0f, 360f), NextFloat(rng, 0f, 360f), NextFloat(rng, 0f, 360f))
                    : Quaternion.identity;

                GameObject item = CreateItemInstance(container, localPos, localRot, i, rarity, rng);
                spawnedItems.Add(item);
            }

            // 2. Spawn Dinosaur Bones ONLY in the deepest 20 meters (80m..100m depth -> local Y in [minY .. minY + 20m])
            float boneMaxY = Mathf.Clamp(minY + dinosaurZoneBottomMeters, minY + 1.0f, maxY);
            int boneCount = dirtPatch.Height >= 25f ? dinosaurBonesToBury : Mathf.Max(8, dinosaurBonesToBury / 3);
            for (int b = 0; b < boneCount; b++)
            {
                // Weight T-Rex highest since T-Rex needs 100 pieces, Triceratops 45, Velociraptor 30!
                double roll = rng.NextDouble();
                Artifacts.DinosaurSpecies species = roll < 0.56
                    ? Artifacts.DinosaurSpecies.TRex
                    : (roll < 0.82 ? Artifacts.DinosaurSpecies.Triceratops : Artifacts.DinosaurSpecies.Velociraptor);

                Vector3 localPos = PickBuriedPosition(halfX, halfZ, minY, boneMaxY, chosenPositions, minSpacingSq * 0.65f, rng);
                chosenPositions.Add(localPos);

                Quaternion localRot = randomizeRotation
                    ? Quaternion.Euler(NextFloat(rng, 0f, 360f), NextFloat(rng, 0f, 360f), NextFloat(rng, 0f, 360f))
                    : Quaternion.identity;

                bool isRareBone = rng.NextDouble() < 0.14;
                GameObject boneObj = CreateDinosaurBoneInstance(container, localPos, localRot, b, species, isRareBone, rng);
                spawnedItems.Add(boneObj);
            }
        }

        private GameObject CreateDinosaurBoneInstance(Transform parent, Vector3 localPos, Quaternion localRot, int index, Artifacts.DinosaurSpecies species, bool isRare, System.Random rng)
        {
            GameObject prefab = Archeology.Prefabs.PrefabRegistry.GetDinoBone(species, isRare);
            GameObject instance;
            string boneName = isRare
                ? Artifacts.CollectibleArtifact.PickRareBoneNameForSpecies(species, rng.Next(0, 100))
                : Artifacts.CollectibleArtifact.PickBoneNameForSpecies(species, rng.Next(0, 100));

            if (prefab != null)
            {
                instance = Instantiate(prefab, parent);
                instance.name = $"{(isRare ? "RareBone" : "Bone")}_{species}_{index + 1}";
                Artifacts.CollectibleArtifact art = instance.GetComponent<Artifacts.CollectibleArtifact>();
                if (art != null)
                {
                    art.SetSourcePrefab(prefab);
                    art.ConfigureDinosaurBone(species, boneName, dirtPatch, enablePhysics: true, isRare: isRare);
                }
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                instance.name = $"{(isRare ? "RareBone" : "Bone")}_{species}_{index + 1}";
                instance.transform.SetParent(parent, false);
                instance.transform.localScale = new Vector3(0.28f, 0.45f, 0.28f);
                Artifacts.CollectibleArtifact art = instance.AddComponent<Artifacts.CollectibleArtifact>();
                art.ConfigureDinosaurBone(species, boneName, dirtPatch, enablePhysics: true, isRare: isRare);
            }

            instance.transform.localPosition = localPos;
            instance.transform.localRotation = localRot;
            return instance;
        }

        private static Artifacts.ArtifactRarity PickRarityForIndex(int index, int total, System.Random rng)
        {
            double roll = rng.NextDouble();
            if (roll < 0.08) return Artifacts.ArtifactRarity.Legendary;
            if (roll < 0.22) return Artifacts.ArtifactRarity.Epic;
            if (roll < 0.45) return Artifacts.ArtifactRarity.Rare;
            if (roll < 0.72) return Artifacts.ArtifactRarity.Uncommon;
            return Artifacts.ArtifactRarity.Common;
        }

        private static void GetDepthRangeForRarity(Artifacts.ArtifactRarity rarity, float minY, float maxY, out float tierMinY, out float tierMaxY)
        {
            float span = Mathf.Max(0.1f, maxY - minY);
            // Depth 0.0 = top surface (maxY), Depth 1.0 = deep bedrock (minY)
            float minDepth;
            float maxDepth;
            switch (rarity)
            {
                case Artifacts.ArtifactRarity.Common:    minDepth = 0.02f; maxDepth = 0.35f; break;
                case Artifacts.ArtifactRarity.Uncommon:  minDepth = 0.20f; maxDepth = 0.55f; break;
                case Artifacts.ArtifactRarity.Rare:      minDepth = 0.40f; maxDepth = 0.75f; break;
                case Artifacts.ArtifactRarity.Epic:      minDepth = 0.60f; maxDepth = 0.90f; break;
                case Artifacts.ArtifactRarity.Legendary: minDepth = 0.78f; maxDepth = 0.98f; break;
                default:                                 minDepth = 0.02f; maxDepth = 0.98f; break;
            }

            tierMaxY = maxY - minDepth * span;
            tierMinY = maxY - maxDepth * span;
            if (tierMinY > tierMaxY)
            {
                float tmp = tierMinY;
                tierMinY = tierMaxY;
                tierMaxY = tmp;
            }
        }

        /// <summary>
        /// Removes all currently spawned buried item GameObjects.
        /// </summary>
        [ContextMenu("Clear Buried Items")]
        public void ClearSpawnedItems()
        {
            spawnedItems.Clear();

            Transform container = transform.Find(ContainerName);
            if (container == null)
                return;

            for (int i = container.childCount - 1; i >= 0; i--)
            {
                GameObject child = container.GetChild(i).gameObject;
                if (Application.isPlaying)
                    Destroy(child);
                else
                    DestroyImmediate(child);
            }
        }

        private GameObject CreateItemInstance(Transform parent, Vector3 localPos, Quaternion localRot, int index, Artifacts.ArtifactRarity rarity, System.Random rng)
        {
            GameObject prefab = PickPrefabForRarity(rarity, rng);
            GameObject instance;

            if (prefab != null)
            {
                instance = Instantiate(prefab, parent);
                instance.name = $"{rarity}_{prefab.name}_{index + 1}";

                // Pass the actual prefab asset reference so Unity doesn't remap a self-reference to the scene instance
                Artifacts.CollectibleArtifact artifact = instance.GetComponent<Artifacts.CollectibleArtifact>();
                if (artifact != null)
                {
                    artifact.SetSourcePrefab(prefab);
                    string relicName = $"{rarity} {Artifacts.CollectibleArtifact.PickNameForRarity(rarity, rng.Next(0, 100))}";
                    artifact.ConfigureRarity(rarity, relicName, dirtPatch);
                }
            }
            else
            {
                instance = GameObject.CreatePrimitive(PrimitiveType.Cube);
                instance.name = $"{rarity}_BuriedCube_{index + 1}";
                instance.transform.SetParent(parent, false);
                instance.transform.localScale = Vector3.one * 0.45f;
                Artifacts.CollectibleArtifact artifact = instance.AddComponent<Artifacts.CollectibleArtifact>();
                string relicName = $"{rarity} {Artifacts.CollectibleArtifact.PickNameForRarity(rarity, rng.Next(0, 100))}";
                artifact.ConfigureRarity(rarity, relicName, dirtPatch);
            }

            instance.transform.localPosition = localPos;
            instance.transform.localRotation = localRot;
            return instance;
        }

        private GameObject PickPrefabForRarity(Artifacts.ArtifactRarity rarity, System.Random rng)
        {
            int idx = (int)rarity;
            if (rarityPrefabs != null && idx >= 0 && idx < rarityPrefabs.Length && rarityPrefabs[idx] != null)
                return rarityPrefabs[idx];

            GameObject resourcePrefab = Archeology.Prefabs.PrefabRegistry.GetArtifact(rarity);
            if (resourcePrefab != null)
                return resourcePrefab;

            return PickPrefab(rng);
        }

        private GameObject PickPrefab(System.Random rng)
        {
            if (itemPrefabs == null || itemPrefabs.Length == 0)
                return null;

            GameObject candidate = itemPrefabs[rng.Next(0, itemPrefabs.Length)];
            if (candidate != null)
                return candidate;

            for (int i = 0; i < itemPrefabs.Length; i++)
            {
                if (itemPrefabs[i] != null)
                    return itemPrefabs[i];
            }

            return null;
        }

        private Vector3 PickBuriedPosition(
            float halfX,
            float halfZ,
            float minY,
            float maxY,
            List<Vector3> existing,
            float minSpacingSq,
            System.Random rng)
        {
            const int maxAttempts = 30;
            Vector3 bestCandidate = Vector3.zero;
            float bestMinDistSq = -1f;

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                Vector3 candidate = new Vector3(
                    NextFloat(rng, -halfX, halfX),
                    NextFloat(rng, minY, maxY),
                    NextFloat(rng, -halfZ, halfZ)
                );

                float nearestSq = float.MaxValue;
                for (int i = 0; i < existing.Count; i++)
                {
                    float distSq = (candidate - existing[i]).sqrMagnitude;
                    if (distSq < nearestSq)
                        nearestSq = distSq;
                }

                if (nearestSq >= minSpacingSq)
                    return candidate;

                if (nearestSq > bestMinDistSq)
                {
                    bestMinDistSq = nearestSq;
                    bestCandidate = candidate;
                }
            }

            return bestCandidate;
        }

        private static float NextFloat(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }

        private Transform GetOrCreateContainer()
        {
            Transform container = transform.Find(ContainerName);
            if (container != null)
                return container;

            GameObject containerObj = new GameObject(ContainerName);
            containerObj.transform.SetParent(transform, false);
            containerObj.transform.localPosition = Vector3.zero;
            containerObj.transform.localRotation = Quaternion.identity;
            return containerObj.transform;
        }
    }
}
