using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Archeology.Artifacts
{
    public enum ArtifactRarity
    {
        Common = 0,
        Uncommon = 1,
        Rare = 2,
        Epic = 3,
        Legendary = 4
    }

    /// <summary>
    /// Makes an excavated cube or relic collectible into <see cref="PlayerInventory"/>,
    /// manages encrusted <see cref="ArtifactDirtPart"/> clumps, rarity appearance/value,
    /// and sleeping-to-dynamic Rigidbody physics when dug free from dirt.
    /// </summary>
    public class CollectibleArtifact : MonoBehaviour
    {
        [Header("Artifact Info")]
        [SerializeField] private string displayName = "Relic Cube";
        [SerializeField] private ArtifactRarity rarity = ArtifactRarity.Common;
        [SerializeField] private DinosaurSpecies dinoSpecies = DinosaurSpecies.None;
        [SerializeField] private bool isRareDinoBone = false;
        [SerializeField] private GameObject sourcePrefab;
        [Tooltip("When true (default on Artifact_<Rarity>.prefab), keeps your custom prefab mesh & materials intact.")]
        [SerializeField] private bool preservePrefabMeshAndMaterial = false;

        [Header("Buried Physics")]
        [SerializeField] private bool enableBuriedPhysics = true;

        [Header("Dirty Parts")]
        [SerializeField] private Material dirtMaterial;
        [SerializeField, Range(1, 16)] private int dirtPartCount = 6;
        [SerializeField] private bool includeSideDirtParts = true;

        [Header("Events")]
        [SerializeField] private UnityEvent onFullyCleaned;

        public string DisplayName => displayName;
        public ArtifactRarity Rarity => rarity;
        public DinosaurSpecies DinoSpecies => dinoSpecies;
        public bool IsRareDinoBone => isRareDinoBone && dinoSpecies != DinosaurSpecies.None;
        public bool IsDinosaurBone => dinoSpecies != DinosaurSpecies.None;
        public Color RarityColor => IsDinosaurBone
            ? (isRareDinoBone ? new Color(1.0f, 0.42f, 0.86f, 1f) : GetDinosaurColor(dinoSpecies))
            : GetRarityColor(rarity);
        public float ValueMultiplier => GetRarityValueMultiplier(rarity);
        public GameObject SourcePrefab => sourcePrefab;
        public Material DirtMaterial => dirtMaterial;
        public bool IsOnCleaningStation { get; private set; }
        public int TotalDirtCount => dirtParts.Count;

        private Rigidbody artifactRb;
        private bool isPhysicsAwake;
        private Mining.DiggableDirtPatch hostDirtPatch;
        private static readonly Dictionary<ArtifactRarity, Material> SharedRarityMaterials = new Dictionary<ArtifactRarity, Material>();
        private static readonly Dictionary<PrimitiveType, Mesh> SharedPrimitiveMeshes = new Dictionary<PrimitiveType, Mesh>();
        private static Material sharedFallbackDirtMat;

        private static Material GetFallbackDirtMaterial()
        {
            if (sharedFallbackDirtMat != null)
                return sharedFallbackDirtMat;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            sharedFallbackDirtMat = new Material(shader);
            sharedFallbackDirtMat.name = "ArtifactDirtCrust_Fallback";
            Color dirtCol = new Color(0.26f, 0.17f, 0.10f, 1f);
            if (sharedFallbackDirtMat.HasProperty("_BaseColor"))
                sharedFallbackDirtMat.SetColor("_BaseColor", dirtCol);
            sharedFallbackDirtMat.color = dirtCol;
            if (sharedFallbackDirtMat.HasProperty("_Smoothness"))
                sharedFallbackDirtMat.SetFloat("_Smoothness", 0.08f);
            return sharedFallbackDirtMat;
        }

        private static readonly string[][] RarityNames =
        {
            new[] { "Clay Tablet", "Stone Vessel", "Bronze Coin" },
            new[] { "Jade Idol", "Copper Chalice", "Emerald Scarab" },
            new[] { "Sapphire Relic", "Azure Astrolabe", "Cobalt Urn" },
            new[] { "Amethyst Crown", "Obsidian Scepter", "Royal Diadem" },
            new[] { "Golden Sun Artifact", "Solar Relic", "Mythic Sunstone" }
        };

        public static Color GetRarityColor(ArtifactRarity r)
        {
            switch (r)
            {
                case ArtifactRarity.Uncommon:  return new Color(0.18f, 0.82f, 0.44f, 1f); // Emerald Green
                case ArtifactRarity.Rare:      return new Color(0.20f, 0.62f, 0.96f, 1f); // Sapphire Blue
                case ArtifactRarity.Epic:      return new Color(0.70f, 0.34f, 0.96f, 1f); // Amethyst Purple
                case ArtifactRarity.Legendary: return new Color(0.98f, 0.80f, 0.12f, 1f); // Radiant Gold
                default:                       return new Color(0.78f, 0.54f, 0.35f, 1f); // Common Bronze/Terracotta
            }
        }

        public static float GetRarityValueMultiplier(ArtifactRarity r)
        {
            switch (r)
            {
                case ArtifactRarity.Uncommon:  return 1.5f;
                case ArtifactRarity.Rare:      return 2.5f;
                case ArtifactRarity.Epic:      return 4.0f;
                case ArtifactRarity.Legendary: return 7.0f;
                default:                       return 1.0f;
            }
        }

        public static string PickNameForRarity(ArtifactRarity r, int variantIndex)
        {
            int tier = Mathf.Clamp((int)r, 0, RarityNames.Length - 1);
            string[] pool = RarityNames[tier];
            return pool[Mathf.Abs(variantIndex) % pool.Length];
        }

        private static readonly string[][] DinoBoneNames =
        {
            new[] { "Bone Fragment" },
            new[] { "T-Rex Skull Fragment", "T-Rex Jawbone", "T-Rex Rib", "T-Rex Femur", "T-Rex Vertebra", "T-Rex Claw", "T-Rex Pelvis Shard", "T-Rex Tail Bone" },
            new[] { "Triceratops Horn", "Triceratops Frill Plate", "Triceratops Rib", "Triceratops Leg Bone", "Triceratops Vertebra", "Triceratops Jaw" },
            new[] { "Velociraptor Sickle Claw", "Velociraptor Skull", "Velociraptor Tail Rod", "Velociraptor Rib", "Velociraptor Femur", "Velociraptor Spine" }
        };

        public static Color GetDinosaurColor(DinosaurSpecies species)
        {
            switch (species)
            {
                case DinosaurSpecies.TRex:         return new Color(1.00f, 0.84f, 0.30f, 1f); // Sovereign Fossil Gold
                case DinosaurSpecies.Triceratops:  return new Color(0.94f, 0.72f, 0.48f, 1f); // Warm Sandstone Ivory
                case DinosaurSpecies.Velociraptor: return new Color(0.45f, 0.92f, 0.86f, 1f); // Fossil Teal-Ivory
                default:                           return Color.white;
            }
        }

        public static string PickBoneNameForSpecies(DinosaurSpecies species, int variantIndex)
        {
            int idx = Mathf.Clamp((int)species, 0, DinoBoneNames.Length - 1);
            string[] pool = DinoBoneNames[idx];
            return pool[Mathf.Abs(variantIndex) % pool.Length];
        }

        public static DinosaurSpecies ParseDinosaurSpeciesFromName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return DinosaurSpecies.None;

            if (name.IndexOf("T-Rex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("TRex", StringComparison.OrdinalIgnoreCase) >= 0)
                return DinosaurSpecies.TRex;
            if (name.IndexOf("Triceratops", StringComparison.OrdinalIgnoreCase) >= 0)
                return DinosaurSpecies.Triceratops;
            if (name.IndexOf("Velociraptor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Raptor", StringComparison.OrdinalIgnoreCase) >= 0)
                return DinosaurSpecies.Velociraptor;
            return DinosaurSpecies.None;
        }

        private static readonly string[][] RareDinoBoneNames =
        {
            new[] { "Rare Fossil Core" },
            new[] { "Rare Apex T-Rex Skull Core", "Rare Sovereign T-Rex Crown", "Rare T-Rex Golden Fang" },
            new[] { "Rare Royal Triceratops Tri-Crown", "Rare Triceratops Golden Horn", "Rare Triceratops Crest Core" },
            new[] { "Rare Alpha Velociraptor Skull", "Rare Velociraptor Golden Talon", "Rare Raptor Apex Crest" }
        };

        public static string PickRareBoneNameForSpecies(DinosaurSpecies species, int variantIndex)
        {
            int idx = Mathf.Clamp((int)species, 0, RareDinoBoneNames.Length - 1);
            string[] pool = RareDinoBoneNames[idx];
            return pool[Mathf.Abs(variantIndex) % pool.Length];
        }

        public static bool ParseIsRareDinoBoneFromName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            return ParseDinosaurSpeciesFromName(name) != DinosaurSpecies.None &&
                   (name.IndexOf("Rare", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Apex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Royal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Alpha", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public void ConfigureDinosaurBone(DinosaurSpecies species, string customName = null, Mining.DiggableDirtPatch parentPatch = null, bool enablePhysics = true, bool isRare = false)
        {
            dinoSpecies = species;
            isRareDinoBone = isRare && species != DinosaurSpecies.None;
            rarity = isRareDinoBone
                ? ArtifactRarity.Legendary
                : (species == DinosaurSpecies.TRex ? ArtifactRarity.Legendary
                    : (species == DinosaurSpecies.Triceratops ? ArtifactRarity.Epic : ArtifactRarity.Rare));
            if (!string.IsNullOrEmpty(customName))
                displayName = customName;
            if (parentPatch != null)
                hostDirtPatch = parentPatch;

            EnsureDirtPartsInitialized();
            RepositionDirtPartsForShape();
            if (enablePhysics)
                SetupBuriedRigidbody();
        }

        public static ArtifactRarity ParseRarityFromName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return ArtifactRarity.Common;

            if (name.IndexOf("Legendary", StringComparison.OrdinalIgnoreCase) >= 0) return ArtifactRarity.Legendary;
            if (name.IndexOf("Epic", StringComparison.OrdinalIgnoreCase) >= 0) return ArtifactRarity.Epic;
            if (name.IndexOf("Rare", StringComparison.OrdinalIgnoreCase) >= 0) return ArtifactRarity.Rare;
            if (name.IndexOf("Uncommon", StringComparison.OrdinalIgnoreCase) >= 0) return ArtifactRarity.Uncommon;
            return ArtifactRarity.Common;
        }

        public static Material GetSharedRarityMaterial(ArtifactRarity r)
        {
            if (SharedRarityMaterials.TryGetValue(r, out Material cached) && cached != null)
                return cached;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(shader);
            mat.name = $"ArtifactRarity_{r}";
            Color c = GetRarityColor(r);
            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", c);
            mat.color = c;

            float smoothness = r >= ArtifactRarity.Rare ? 0.72f : 0.35f;
            float metallic = r == ArtifactRarity.Legendary ? 0.85f : (r == ArtifactRarity.Epic ? 0.55f : 0.15f);
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", metallic);

            SharedRarityMaterials[r] = mat;
            return mat;
        }

        public void ConfigureRarity(ArtifactRarity newRarity, string customName = null, Mining.DiggableDirtPatch parentPatch = null, bool enablePhysics = true)
        {
            rarity = newRarity;
            if (!string.IsNullOrEmpty(customName))
                displayName = customName;
            if (parentPatch != null)
                hostDirtPatch = parentPatch;

            ApplyRarityMaterial();
            EnsureDirtPartsInitialized();
            RepositionDirtPartsForShape();
            if (enablePhysics)
                SetupBuriedRigidbody();
        }

        private static Mesh GetSharedPrimitiveMesh(PrimitiveType type)
        {
            if (SharedPrimitiveMeshes.TryGetValue(type, out Mesh cached) && cached != null)
                return cached;

            GameObject temp = GameObject.CreatePrimitive(type);
            Mesh mesh = temp.GetComponent<MeshFilter>()?.sharedMesh;
            Destroy(temp);
            if (mesh != null)
                SharedPrimitiveMeshes[type] = mesh;
            return mesh;
        }

        private void ApplyRarityMaterial()
        {
            if (preservePrefabMeshAndMaterial)
                return;

            Material mat = GetSharedRarityMaterial(rarity);
            MeshRenderer mr = GetComponent<MeshRenderer>();
            if (mr != null)
                mr.sharedMaterial = mat;

            // Give each rarity its own unmistakable 3D silhouette/mesh in pit, station, and pedestal
            MeshFilter mf = GetComponent<MeshFilter>();
            if (mf != null)
            {
                PrimitiveType shape = PrimitiveType.Cube;
                switch (rarity)
                {
                    case ArtifactRarity.Common:    shape = PrimitiveType.Cube;     break;
                    case ArtifactRarity.Uncommon:  shape = PrimitiveType.Cylinder; break;
                    case ArtifactRarity.Rare:      shape = PrimitiveType.Capsule;  break;
                    case ArtifactRarity.Epic:      shape = PrimitiveType.Sphere;   break;
                    case ArtifactRarity.Legendary: shape = PrimitiveType.Sphere;   break;
                }

                Mesh targetMesh = GetSharedPrimitiveMesh(shape);
                if (targetMesh != null)
                    mf.sharedMesh = targetMesh;
            }

            // Add a gleaming golden halo ring around Legendary Sun Artifacts
            Transform existingHalo = transform.Find("LegendaryHalo");
            if (rarity == ArtifactRarity.Legendary)
            {
                if (existingHalo == null)
                {
                    GameObject halo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    halo.name = "LegendaryHalo";
                    Collider col = halo.GetComponent<Collider>();
                    if (col != null) Destroy(col);
                    halo.transform.SetParent(transform, false);
                    halo.transform.localPosition = Vector3.zero;
                    halo.transform.localRotation = Quaternion.Euler(22f, 0f, 18f);
                    halo.transform.localScale = new Vector3(1.42f, 0.045f, 1.42f);
                    MeshRenderer haloMr = halo.GetComponent<MeshRenderer>();
                    if (haloMr != null) haloMr.sharedMaterial = mat;
                }
            }
            else if (existingHalo != null)
            {
                Destroy(existingHalo.gameObject);
            }
        }

        private void SetupBuriedRigidbody()
        {
            if (!enableBuriedPhysics || IsOnCleaningStation)
                return;

            artifactRb = GetComponent<Rigidbody>();
            if (artifactRb == null)
                artifactRb = gameObject.AddComponent<Rigidbody>();

            artifactRb.mass = 2.5f;
            artifactRb.linearDamping = 0.4f;
            artifactRb.angularDamping = 0.6f;
            artifactRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            artifactRb.isKinematic = true;
            artifactRb.useGravity = false;
            isPhysicsAwake = false;
        }

        /// <summary>
        /// Checks whether surrounding dirt voxels have been dug away; if exposed, wakes Rigidbody gravity
        /// so the artifact drops naturally to the pit floor instead of floating in mid-air.
        /// </summary>
        public void EvaluateBuriedSupport(Mining.DiggableDirtPatch patch = null)
        {
            if (!enableBuriedPhysics || IsOnCleaningStation || isPhysicsAwake)
                return;

            Mining.DiggableDirtPatch activePatch = patch != null ? patch : hostDirtPatch;
            if (activePatch == null)
                activePatch = GetComponentInParent<Mining.DiggableDirtPatch>();
            if (activePatch == null)
                return;

            Vector3 pos = transform.position;
            bool centerInDirt = activePatch.IsSolidAtWorldPos(pos);
            bool belowInDirt = activePatch.IsSolidAtWorldPos(pos + Vector3.down * 0.32f);

            if (!centerInDirt && !belowInDirt)
            {
                WakePhysics();
            }
        }

        public void WakePhysics()
        {
            if (IsOnCleaningStation)
                return;

            if (artifactRb == null)
                SetupBuriedRigidbody();

            if (artifactRb != null)
            {
                isPhysicsAwake = true;
                artifactRb.isKinematic = false;
                artifactRb.useGravity = true;
                artifactRb.WakeUp();
            }
        }

        public void SetSourcePrefab(GameObject prefabAsset)
        {
            if (prefabAsset != null && !prefabAsset.scene.IsValid())
            {
                sourcePrefab = prefabAsset;
            }
        }

        public void SetDirtMaterial(Material mat)
        {
            if (mat == null)
                return;

            dirtMaterial = mat;
            for (int i = 0; i < dirtParts.Count; i++)
            {
                MeshRenderer r = dirtParts[i].GetComponent<MeshRenderer>();
                if (r != null)
                    r.sharedMaterial = mat;
            }
        }

        public int RemainingDirtCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < dirtParts.Count; i++)
                {
                    if (!dirtParts[i].IsCleaned)
                        count++;
                }
                return count;
            }
        }

        public bool IsClean => RemainingDirtCount == 0;

        public event Action<CollectibleArtifact, Vector3, Vector3, bool> DirtPartBrushed;
        public event Action<CollectibleArtifact> FullyCleaned;

        private readonly List<ArtifactDirtPart> dirtParts = new List<ArtifactDirtPart>();
        private bool initialized;

        private void Awake()
        {
            EnsureDirtPartsInitialized();
            if (!IsOnCleaningStation && enableBuriedPhysics)
                SetupBuriedRigidbody();
        }

        private void OnDestroy()
        {
            // Shared rarity materials are cached statically so InventoryItems never lose their material on pickup.
        }

        public void SetOnCleaningStation(bool onStation)
        {
            EnsureDirtPartsInitialized();
            IsOnCleaningStation = onStation;

            if (onStation && artifactRb != null)
            {
                artifactRb.isKinematic = true;
                artifactRb.useGravity = false;
            }

            // Enable individual dirt-clump colliders only while resting on the cleaning station
            for (int i = 0; i < dirtParts.Count; i++)
            {
                dirtParts[i].SetCleanableColliderActive(onStation);
            }
        }

        /// <summary>
        /// Snapshots current dirty-part states, rarity, and materials into an <see cref="InventoryItem"/>.
        /// </summary>
        public InventoryItem CreateInventoryItem()
        {
            EnsureDirtPartsInitialized();
            MeshRenderer mainRenderer = GetComponent<MeshRenderer>();
            Material mainMat = mainRenderer != null ? mainRenderer.sharedMaterial : null;
            // Only store sourcePrefab if it is an actual prefab asset (not a scene object about to be destroyed)
            GameObject validPrefab = (sourcePrefab != null && !sourcePrefab.scene.IsValid()) ? sourcePrefab : null;
            return new InventoryItem(displayName, validPrefab, CaptureDirtMask(), mainMat, dirtMaterial, false, rarity, dinoSpecies, isRareDinoBone);
        }

        public bool[] CaptureDirtMask()
        {
            EnsureDirtPartsInitialized();
            bool[] mask = new bool[dirtParts.Count];
            for (int i = 0; i < dirtParts.Count; i++)
            {
                mask[i] = !dirtParts[i].IsCleaned;
            }
            return mask;
        }

        public void ApplyDirtMask(bool[] dirtRemainingMask)
        {
            EnsureDirtPartsInitialized();
            if (dirtRemainingMask == null)
                return;

            int count = Mathf.Min(dirtParts.Count, dirtRemainingMask.Length);
            for (int i = 0; i < count; i++)
            {
                dirtParts[i].SetCleaned(!dirtRemainingMask[i]);
                dirtParts[i].SetCleanableColliderActive(IsOnCleaningStation);
            }
        }

        public void NotifyDirtPartChipped(Vector3 hitPoint, Vector3 hitNormal)
        {
            DirtPartBrushed?.Invoke(this, hitPoint, hitNormal, false);
        }

        public void NotifyDirtPartCleaned(int partIndex, Vector3 hitPoint, Vector3 hitNormal)
        {
            DirtPartBrushed?.Invoke(this, hitPoint, hitNormal, true);

            if (IsClean)
            {
                FullyCleaned?.Invoke(this);
                onFullyCleaned?.Invoke();
            }
        }

        private void EnsureDirtPartsInitialized()
        {
            if (initialized)
                return;

            initialized = true;
            dirtParts.Clear();

            // Support manually authored ArtifactDirtPart children if present on a custom prefab
            ArtifactDirtPart[] existing = GetComponentsInChildren<ArtifactDirtPart>(true);
            if (existing.Length > 0)
            {
                for (int i = 0; i < existing.Length; i++)
                {
                    existing[i].Initialize(this, i);
                    existing[i].SetCleanableColliderActive(IsOnCleaningStation);
                    dirtParts.Add(existing[i]);
                }
                return;
            }

            BuildDefaultDirtParts();
        }

        private void BuildDefaultDirtParts()
        {
            Transform holder = new GameObject("DirtyParts").transform;
            holder.SetParent(transform, false);
            holder.localPosition = Vector3.zero;
            holder.localRotation = Quaternion.identity;

            // Randomize dirt clumps across all 6 faces of the cube (or top face only if includeSideDirtParts is false)
            // with minimum-spacing rejection sampling so every artifact has a unique, natural distribution.
            int faceCount = includeSideDirtParts ? 6 : 1;
            List<Vector3> placedCenters = new List<Vector3>(dirtPartCount);
            const float minClumpSpacingSq = 0.30f * 0.30f;

            for (int i = 0; i < dirtPartCount; i++)
            {
                Vector3 localPos = Vector3.up * 0.5f;
                int chosenFace = 0;

                for (int attempt = 0; attempt < 24; attempt++)
                {
                    // Pick a random face: 0:+Y, 1:-Y, 2:+X, 3:-X, 4:+Z, 5:-Z
                    int face = faceCount == 1 ? 0 : UnityEngine.Random.Range(0, faceCount);
                    float u = UnityEngine.Random.Range(-0.34f, 0.34f);
                    float v = UnityEngine.Random.Range(-0.34f, 0.34f);
                    Vector3 candidate;

                    switch (face)
                    {
                        case 0: candidate = new Vector3(u, 0.50f, v); break;
                        case 1: candidate = new Vector3(u, -0.50f, v); break;
                        case 2: candidate = new Vector3(0.50f, u, v); break;
                        case 3: candidate = new Vector3(-0.50f, u, v); break;
                        case 4: candidate = new Vector3(u, v, 0.50f); break;
                        default: candidate = new Vector3(u, v, -0.50f); break;
                    }

                    bool tooClose = false;
                    for (int p = 0; p < placedCenters.Count; p++)
                    {
                        if ((placedCenters[p] - candidate).sqrMagnitude < minClumpSpacingSq)
                        {
                            tooClose = true;
                            break;
                        }
                    }

                    localPos = candidate;
                    chosenFace = face;
                    if (!tooClose)
                        break;
                }

                placedCenters.Add(localPos);

                float thickness = UnityEngine.Random.Range(0.13f, 0.22f);
                float spanA = UnityEngine.Random.Range(0.24f, 0.42f);
                float spanB = UnityEngine.Random.Range(0.24f, 0.42f);

                Vector3 localScale;
                if (chosenFace <= 1) // ±Y face
                    localScale = new Vector3(spanA, thickness, spanB);
                else if (chosenFace <= 3) // ±X face
                    localScale = new Vector3(thickness, spanA, spanB);
                else // ±Z face
                    localScale = new Vector3(spanA, spanB, thickness);

                GameObject clump = GameObject.CreatePrimitive(PrimitiveType.Cube);
                clump.name = $"DirtPart_{i + 1}";
                clump.transform.SetParent(holder, false);
                clump.transform.localPosition = localPos;
                clump.transform.localRotation = Quaternion.Euler(
                    UnityEngine.Random.Range(-14f, 14f),
                    UnityEngine.Random.Range(-14f, 14f),
                    UnityEngine.Random.Range(-14f, 14f)
                );
                clump.transform.localScale = localScale;

                MeshRenderer renderer = clump.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.sharedMaterial = dirtMaterial != null ? dirtMaterial : GetFallbackDirtMaterial();
                }

                ArtifactDirtPart part = clump.AddComponent<ArtifactDirtPart>();
                part.Initialize(this, i);
                part.SetCleanableColliderActive(IsOnCleaningStation);
                dirtParts.Add(part);
            }
        }

        /// <summary>
        /// Repositions and normal-aligns every dirt clump flush onto the exact outer surface
        /// of this artifact's rarity shape (Cube, Cylinder, Capsule, or Sphere).
        /// </summary>
        private void RepositionDirtPartsForShape()
        {
            if (dirtParts.Count == 0)
                return;

            List<Vector3> placedCenters = new List<Vector3>(dirtParts.Count);
            const float minSpacingSq = 0.28f * 0.28f;

            for (int i = 0; i < dirtParts.Count; i++)
            {
                if (dirtParts[i] == null)
                    continue;

                Vector3 bestPos = Vector3.up * 0.5f;
                Vector3 bestNormal = Vector3.up;

                for (int attempt = 0; attempt < 28; attempt++)
                {
                    SampleSurfaceForRarity(rarity, i, dirtParts.Count, out Vector3 candidatePos, out Vector3 candidateNormal);

                    bool tooClose = false;
                    for (int p = 0; p < placedCenters.Count; p++)
                    {
                        if ((placedCenters[p] - candidatePos).sqrMagnitude < minSpacingSq)
                        {
                            tooClose = true;
                            break;
                        }
                    }

                    bestPos = candidatePos;
                    bestNormal = candidateNormal;
                    if (!tooClose)
                        break;
                }

                placedCenters.Add(bestPos);

                float thickness = UnityEngine.Random.Range(0.10f, 0.16f);
                float spanA = UnityEngine.Random.Range(0.24f, 0.38f);
                float spanB = UnityEngine.Random.Range(0.24f, 0.38f);

                Transform t = dirtParts[i].transform;
                // Offset outward by half thickness so the clump sits cleanly on top of the surface
                t.localPosition = bestPos + bestNormal * (thickness * 0.35f);
                Quaternion align = Quaternion.FromToRotation(Vector3.up, bestNormal);
                Quaternion twist = Quaternion.Euler(
                    UnityEngine.Random.Range(-8f, 8f),
                    UnityEngine.Random.Range(0f, 360f),
                    UnityEngine.Random.Range(-8f, 8f)
                );
                t.localRotation = align * twist;
                t.localScale = new Vector3(spanA, thickness, spanB);

                MeshRenderer partMr = dirtParts[i].GetComponent<MeshRenderer>();
                if (partMr != null && (partMr.sharedMaterial == null || dirtMaterial == null))
                {
                    partMr.sharedMaterial = dirtMaterial != null ? dirtMaterial : GetFallbackDirtMaterial();
                }
            }
        }

        private void SampleSurfaceForRarity(ArtifactRarity r, int partIndex, int totalParts, out Vector3 pos, out Vector3 normal)
        {
            switch (r)
            {
                case ArtifactRarity.Uncommon: // Cylinder (radius = 0.50, y in [-1.0, +1.0])
                {
                    if (partIndex == 0 || partIndex == 1)
                    {
                        float sign = partIndex == 0 ? 1f : -1f;
                        Vector2 disk = UnityEngine.Random.insideUnitCircle * 0.30f;
                        pos = new Vector3(disk.x, sign * 1.0f, disk.y);
                        normal = new Vector3(0f, sign, 0f);
                    }
                    else
                    {
                        float baseAngle = ((partIndex - 2) / (float)Mathf.Max(1, totalParts - 2)) * Mathf.PI * 2f;
                        float angle = baseAngle + UnityEngine.Random.Range(-0.4f, 0.4f);
                        float y = UnityEngine.Random.Range(-0.70f, 0.70f);
                        normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                        pos = new Vector3(normal.x * 0.50f, y, normal.z * 0.50f);
                    }
                    return;
                }

                case ArtifactRarity.Rare: // Capsule (radius = 0.50, barrel y in [-0.50, +0.50], hemi caps at +-0.50)
                {
                    if (partIndex == 0 || partIndex == 1)
                    {
                        float sign = partIndex == 0 ? 1f : -1f;
                        Vector3 dir = UnityEngine.Random.onUnitSphere;
                        dir.y = Mathf.Abs(dir.y) * sign;
                        normal = dir.normalized;
                        pos = new Vector3(0f, sign * 0.50f, 0f) + normal * 0.50f;
                    }
                    else
                    {
                        float baseAngle = ((partIndex - 2) / (float)Mathf.Max(1, totalParts - 2)) * Mathf.PI * 2f;
                        float angle = baseAngle + UnityEngine.Random.Range(-0.4f, 0.4f);
                        float y = UnityEngine.Random.Range(-0.45f, 0.45f);
                        normal = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                        pos = new Vector3(normal.x * 0.50f, y, normal.z * 0.50f);
                    }
                    return;
                }

                case ArtifactRarity.Epic:
                case ArtifactRarity.Legendary: // Sphere (radius = 0.50)
                {
                    // Spread evenly around the sphere using golden-angle longitude + random jitter
                    float y = Mathf.Lerp(0.75f, -0.75f, (partIndex + 0.5f) / Mathf.Max(1, totalParts));
                    float rHoriz = Mathf.Sqrt(Mathf.Max(0.01f, 1f - y * y));
                    float theta = partIndex * 2.39996f + UnityEngine.Random.Range(-0.35f, 0.35f);
                    normal = new Vector3(Mathf.Cos(theta) * rHoriz, y, Mathf.Sin(theta) * rHoriz).normalized;
                    pos = normal * 0.50f;
                    return;
                }

                default: // Common Cube ([-0.50, +0.50]^3) -> guarantee coverage across all 6 faces!
                {
                    int faceCount = includeSideDirtParts ? 6 : 1;
                    int face = faceCount == 1 ? 0 : (partIndex % faceCount);
                    float u = UnityEngine.Random.Range(-0.32f, 0.32f);
                    float v = UnityEngine.Random.Range(-0.32f, 0.32f);
                    switch (face)
                    {
                        case 0: pos = new Vector3(u, 0.50f, v);  normal = Vector3.up;      break;
                        case 1: pos = new Vector3(u, -0.50f, v); normal = Vector3.down;    break;
                        case 2: pos = new Vector3(0.50f, u, v);  normal = Vector3.right;   break;
                        case 3: pos = new Vector3(-0.50f, u, v); normal = Vector3.left;    break;
                        case 4: pos = new Vector3(u, v, 0.50f);  normal = Vector3.forward; break;
                        default: pos = new Vector3(u, v, -0.50f); normal = Vector3.back;   break;
                    }
                    return;
                }
            }
        }
    }
}
