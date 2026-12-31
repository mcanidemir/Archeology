using System;
using System.Collections.Generic;
using Archeology.Shop;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Reconstructible 3D Dinosaur Skeleton Exhibit placed in the center of each of the 3 museum rooms:
    /// - Center Grand Nave: T-Rex (100 pieces)
    /// - West Wing: Triceratops (45 pieces)
    /// - East Wing: Velociraptor (30 pieces)
    /// Displays a glowing translucent hologram + piece counter as soon as the player owns 1 bone
    /// of that species, and snaps all matching cleaned bones into solid fossil pieces on [E].
    /// </summary>
    public class DinosaurExhibit : MonoBehaviour
    {
        public static readonly List<DinosaurExhibit> AllExhibits = new List<DinosaurExhibit>(3);
        public static event Action<DinosaurSpecies, int, int> OnLocalExhibitUpdated;

        [SerializeField] private DinosaurSpecies species = DinosaurSpecies.TRex;
        [SerializeField] private string exhibitTitle = "T-REX SKELETON";
        [SerializeField] private int targetPieceCount = 100;

        public DinosaurSpecies Species => species;
        public string SpeciesDisplayName => species == DinosaurSpecies.TRex ? "T-Rex" : species.ToString();
        public string ExhibitTitle => exhibitTitle;
        public int TargetPieceCount => boneRenderers.Count > 0 ? boneRenderers.Count : targetPieceCount;
        /// <summary>10:1 ratio rounded down (e.g. 100 -> 10, 45 -> 4, 30 -> 3).</summary>
        public int RareRequiredCount => Mathf.FloorToInt(TargetPieceCount / 10f);
        public int NormalRequiredCount => Mathf.Max(0, TargetPieceCount - RareRequiredCount);
        public int NormalAssembledCount => normalAssembled;
        public int RareAssembledCount => rareAssembled;
        public int AssembledCount => normalAssembled + rareAssembled;
        public int RemainingNormalCount => Mathf.Max(0, NormalRequiredCount - normalAssembled);
        public int RemainingRareCount => Mathf.Max(0, RareRequiredCount - rareAssembled);
        public int RemainingCount => Mathf.Max(0, TargetPieceCount - AssembledCount);
        public bool IsComplete => normalAssembled >= NormalRequiredCount && rareAssembled >= RareRequiredCount;
        public bool IsHologramActive => isHologramVisible;

        private readonly List<MeshRenderer> boneRenderers = new List<MeshRenderer>(104);
        private readonly List<int> normalSlotIndices = new List<int>(96);
        private readonly List<int> rareSlotIndices = new List<int>(16);
        private int lastAppliedWorldSeed = int.MinValue;
        private int normalAssembled;
        private int rareAssembled;
        private bool isHologramVisible;

        private GameObject skeletonRoot;
        private GameObject lecternRoot;
        private Text plaqueTitleText;
        private Text plaqueCountText;
        private Material fossilBoneMat;
        private Material rareFossilBoneMat;
        private Material hologramMat;
        private Material rareHologramMat;
        private Material lecternWoodMat;
        private Material lecternBrassMat;
        private AudioSource audioSource;
        private AudioClip snapClip;
        private PlayerInventory cachedInventory;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void SpawnAllThreeMuseumExhibits()
        {
            if (FindFirstObjectByType<DinosaurExhibit>() != null)
                return;

            // 1. Center Grand Nave (Big Room) -> T-Rex (100 pieces)
            Vector3 trexPos = ResolveAnchorPos("HeroExhibitFrame_Center", new Vector3(0f, 0.36f, 0f));
            CreateExhibit(DinosaurSpecies.TRex, "T-REX SKELETON", 100, trexPos, Quaternion.Euler(0f, 180f, 0f));

            // 2. West Wing -> Triceratops (45 pieces)
            Vector3 trikePos = ResolveAnchorPos("WestFrame_1F_-28", new Vector3(-27.5f, 0.36f, 0f));
            CreateExhibit(DinosaurSpecies.Triceratops, "TRICERATOPS SKELETON", 45, trikePos, Quaternion.Euler(0f, 90f, 0f));

            // 3. East Wing -> Velociraptor (30 pieces)
            Vector3 raptorPos = ResolveAnchorPos("EastFrame_1F_22", new Vector3(22.0f, 0.36f, -1.6f));
            CreateExhibit(DinosaurSpecies.Velociraptor, "VELOCIRAPTOR SKELETON", 30, raptorPos, Quaternion.Euler(0f, -90f, 0f));
        }

        private static Vector3 ResolveAnchorPos(string frameName, Vector3 fallback)
        {
            GameObject frame = GameObject.Find(frameName);
            return frame != null ? frame.transform.position : fallback;
        }

        private static DinosaurExhibit CreateExhibit(
            DinosaurSpecies sp,
            string title,
            int pieces,
            Vector3 worldPos,
            Quaternion worldRot)
        {
            GameObject root = new GameObject($"DinosaurExhibit_{sp}");
            root.transform.SetPositionAndRotation(worldPos, worldRot);

            // Note: NO collider on root — interaction collider lives strictly on the front Museum Lectern!
            DinosaurExhibit ex = root.AddComponent<DinosaurExhibit>();
            ex.species = sp;
            ex.exhibitTitle = title;
            ex.targetPieceCount = pieces;
            ex.InitializeExhibit();
            return ex;
        }

        private void OnEnable()
        {
            if (!AllExhibits.Contains(this))
                AllExhibits.Add(this);
        }

        private void OnDisable()
        {
            AllExhibits.Remove(this);
        }

        private void OnDestroy()
        {
            AllExhibits.Remove(this);
            if (fossilBoneMat != null) Destroy(fossilBoneMat);
            if (rareFossilBoneMat != null) Destroy(rareFossilBoneMat);
            if (hologramMat != null) Destroy(hologramMat);
            if (rareHologramMat != null) Destroy(rareHologramMat);
            if (lecternWoodMat != null) Destroy(lecternWoodMat);
            if (lecternBrassMat != null) Destroy(lecternBrassMat);
            if (snapClip != null) Destroy(snapClip);
        }

        private void InitializeExhibit()
        {
            BuildMaterials();
            BuildAudio();
            BuildSkeletonGeometry();
            BuildMuseumLectern();
            EnsureRareSlotsShuffledForCurrentSeed();
            RefreshVisualState();
        }

        private void Update()
        {
            // Keep randomized rare bone slots synced whenever a new save or co-op worldSeed loads
            if (EnsureRareSlotsShuffledForCurrentSeed() && (isHologramVisible || AssembledCount > 0))
            {
                RefreshVisualState();
            }

            // Pulse the cyan (normal) & gold (rare) holograms gently so missing pieces feel alive
            if (isHologramVisible && !IsComplete)
            {
                float pulse = 0.80f + 0.35f * Mathf.Sin(Time.time * 2.8f);
                if (hologramMat != null && hologramMat.HasProperty(EmissionColorId))
                    hologramMat.SetColor(EmissionColorId, new Color(0.18f, 0.85f, 1.0f, 1f) * (1.2f * pulse));
                if (rareHologramMat != null && rareHologramMat.HasProperty(EmissionColorId))
                    rareHologramMat.SetColor(EmissionColorId, new Color(1.0f, 0.72f, 0.16f, 1f) * (1.5f * pulse));
            }

            // Activate hologram automatically as soon as the player has >= 1 bone of this species in their inventory!
            if (!isHologramVisible)
            {
                if (cachedInventory == null)
                    cachedInventory = FindFirstObjectByType<PlayerInventory>();

                if (cachedInventory != null && CountPlayerBones(cachedInventory, includeDirty: true) > 0)
                {
                    isHologramVisible = true;
                    RefreshVisualState();
                }
            }
        }

        public string GetPromptText(PlayerInventory inventory)
        {
            // Info is displayed directly on the Museum Lectern plaque — no HUD popup bar needed.
            return string.Empty;
        }

        /// <summary>
        /// Snaps ALL matching cleaned Normal and Rare dinosaur bones from the player's inventory into this skeleton at once.
        /// </summary>
        public bool TryAssembleAllMatchingBones(PlayerInventory inventory)
        {
            if (inventory == null || IsComplete)
                return false;

            List<InventoryItem> toAssemble = new List<InventoryItem>();
            int addedNormal = 0;
            int addedRare = 0;

            for (int i = 0; i < inventory.Items.Count; i++)
            {
                InventoryItem item = inventory.Items[i];
                if (item.DinoSpecies != species || !item.IsClean)
                    continue;

                if (item.IsRareDinoBone)
                {
                    if (rareAssembled + addedRare < RareRequiredCount)
                    {
                        toAssemble.Add(item);
                        addedRare++;
                    }
                }
                else
                {
                    if (normalAssembled + addedNormal < NormalRequiredCount)
                    {
                        toAssemble.Add(item);
                        addedNormal++;
                    }
                }
            }

            if (toAssemble.Count == 0)
                return false;

            for (int i = 0; i < toAssemble.Count; i++)
            {
                inventory.RemoveItem(toAssemble[i]);
            }

            normalAssembled = Mathf.Min(NormalRequiredCount, normalAssembled + addedNormal);
            rareAssembled = Mathf.Min(RareRequiredCount, rareAssembled + addedRare);
            isHologramVisible = true;
            RefreshVisualState();

            if (audioSource != null && snapClip != null)
            {
                audioSource.pitch = IsComplete ? 1.25f : (addedRare > 0 ? 1.15f : 1.0f);
                audioSource.PlayOneShot(snapClip, 0.8f);
            }

            int goldPerNormal = species == DinosaurSpecies.TRex ? 150 : (species == DinosaurSpecies.Triceratops ? 110 : 85);
            int goldPerRare = Mathf.RoundToInt(goldPerNormal * 2.5f);
            int totalReward = addedNormal * goldPerNormal + addedRare * goldPerRare + (IsComplete ? goldPerNormal * 12 : 0);
            EconomyManager.EnsureExists().AddGold(totalReward);

            OnLocalExhibitUpdated?.Invoke(species, normalAssembled, rareAssembled);
            return true;
        }

        public void ApplyNetworkAssembledCounts(int newNormal, int newRare)
        {
            normalAssembled = Mathf.Clamp(newNormal, 0, NormalRequiredCount);
            rareAssembled = Mathf.Clamp(newRare, 0, RareRequiredCount);
            if (AssembledCount > 0)
                isHologramVisible = true;
            RefreshVisualState();
        }

        public static DinosaurExhibit FindBySpecies(DinosaurSpecies sp)
        {
            for (int i = 0; i < AllExhibits.Count; i++)
            {
                if (AllExhibits[i] != null && AllExhibits[i].species == sp)
                    return AllExhibits[i];
            }
            return null;
        }

        private int CountPlayerBones(PlayerInventory inv, bool includeDirty, bool rareOnly = false, bool normalOnly = false)
        {
            if (inv == null)
                return 0;

            int count = 0;
            for (int i = 0; i < inv.Items.Count; i++)
            {
                InventoryItem item = inv.Items[i];
                if (item.DinoSpecies != species)
                    continue;
                if (!includeDirty && !item.IsClean)
                    continue;
                if (rareOnly && !item.IsRareDinoBone)
                    continue;
                if (normalOnly && item.IsRareDinoBone)
                    continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Deterministically shuffles which bones on this skeleton are Rare Golden Keystone slots
        /// using the active worldSeed (so every new save is different, while Host &amp; Clients match 100%).
        /// </summary>
        private bool EnsureRareSlotsShuffledForCurrentSeed()
        {
            if (boneRenderers.Count == 0)
                return false;

            int activeSeed = 12345;
            Mining.BuriedItemSpawner spawner = FindFirstObjectByType<Mining.BuriedItemSpawner>();
            if (spawner != null)
                activeSeed = spawner.RandomSeed;

            if (activeSeed == lastAppliedWorldSeed && (normalSlotIndices.Count + rareSlotIndices.Count) == boneRenderers.Count)
                return false;

            lastAppliedWorldSeed = activeSeed;
            int total = boneRenderers.Count;
            int[] order = new int[total];
            for (int i = 0; i < total; i++)
                order[i] = i;

            // Deterministic Fisher-Yates shuffle seeded per save + dinosaur species
            System.Random rng = new System.Random(activeSeed ^ ((int)species * 7919 + 313));
            for (int i = total - 1; i > 0; i--)
            {
                int j = rng.Next(0, i + 1);
                int tmp = order[i];
                order[i] = order[j];
                order[j] = tmp;
            }

            int rareCount = RareRequiredCount;
            rareSlotIndices.Clear();
            normalSlotIndices.Clear();

            for (int i = 0; i < rareCount && i < total; i++)
                rareSlotIndices.Add(order[i]);

            for (int i = rareCount; i < total; i++)
                normalSlotIndices.Add(order[i]);

            // Keep normal bone assembly visually progressive from tail/legs up while rare bones pop randomly across the body
            normalSlotIndices.Sort();
            return true;
        }

        private void RefreshVisualState()
        {
            bool showSkeleton = isHologramVisible || AssembledCount > 0;
            if (skeletonRoot != null) skeletonRoot.SetActive(showSkeleton);
            // Lectern stays permanently visible in front of each golden frame so players always know what belongs there!
            if (lecternRoot != null) lecternRoot.SetActive(true);

            if (plaqueTitleText != null)
                plaqueTitleText.text = exhibitTitle;

            if (plaqueCountText != null)
            {
                if (IsComplete)
                {
                    plaqueCountText.text = $"COMPLETE!  {TargetPieceCount} / {TargetPieceCount} PIECES";
                    plaqueCountText.color = new Color(1.0f, 0.85f, 0.25f, 1f);
                }
                else if (showSkeleton)
                {
                    plaqueCountText.text = $"NORMAL: {normalAssembled}/{NormalRequiredCount}  •  RARE: {rareAssembled}/{RareRequiredCount}";
                    plaqueCountText.color = new Color(0.98f, 0.90f, 0.68f, 1f);
                }
                else
                {
                    plaqueCountText.text = $"UNDISCOVERED  (0 / {TargetPieceCount})\nFind a {SpeciesDisplayName} bone 80m–100m deep!";
                    plaqueCountText.color = new Color(0.78f, 0.72f, 0.62f, 1f);
                }
            }

            if (!showSkeleton)
                return;

            EnsureRareSlotsShuffledForCurrentSeed();

            for (int i = 0; i < normalSlotIndices.Count; i++)
            {
                int boneIdx = normalSlotIndices[i];
                if (boneIdx >= 0 && boneIdx < boneRenderers.Count && boneRenderers[boneIdx] != null)
                {
                    boneRenderers[boneIdx].sharedMaterial = i < normalAssembled ? fossilBoneMat : hologramMat;
                }
            }

            for (int i = 0; i < rareSlotIndices.Count; i++)
            {
                int boneIdx = rareSlotIndices[i];
                if (boneIdx >= 0 && boneIdx < boneRenderers.Count && boneRenderers[boneIdx] != null)
                {
                    boneRenderers[boneIdx].sharedMaterial = i < rareAssembled ? rareFossilBoneMat : rareHologramMat;
                }
            }
        }

        #region Procedural Articulated Skeleton Generators (100-piece T-Rex, 45-piece Triceratops, 30-piece Velociraptor)

        private void BuildSkeletonGeometry()
        {
            skeletonRoot = new GameObject("SkeletonModel");
            skeletonRoot.transform.SetParent(transform, false);
            boneRenderers.Clear();

            switch (species)
            {
                case DinosaurSpecies.TRex:
                    BuildTRex100Pieces(skeletonRoot.transform);
                    break;
                case DinosaurSpecies.Triceratops:
                    BuildTriceratops45Pieces(skeletonRoot.transform);
                    break;
                case DinosaurSpecies.Velociraptor:
                    BuildVelociraptor30Pieces(skeletonRoot.transform);
                    break;
            }
        }

        private void AddBone(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = hologramMat;
                boneRenderers.Add(mr);
            }
        }

        /// <summary>
        /// Towering 100-piece Tyrannosaurus Rex skeleton (~11m long, ~4.6m tall) for the Center Grand Nave.
        /// Breakdown: 14 Skull/Jaw/Teeth + 10 Neck + 14 Dorsal Spine + 24 Ribs + 2 Pelvis + 20 Tail + 12 Hind Legs + 4 Tiny Arms = 100 pieces!
        /// </summary>
        private void BuildTRex100Pieces(Transform root)
        {
            // 1. Pelvis & Hip Core (2 pieces)
            AddBone(PrimitiveType.Cube, "Pelvis_Main", root, new Vector3(0f, 2.70f, -0.35f), new Vector3(8f, 0f, 0f), new Vector3(1.15f, 0.72f, 1.35f));
            AddBone(PrimitiveType.Cube, "Pelvis_Pubis", root, new Vector3(0f, 2.15f, -0.10f), new Vector3(-28f, 0f, 0f), new Vector3(0.55f, 0.90f, 0.45f));

            // 2. Towering Hind Legs & Clawed Feet (12 pieces: 6 per side)
            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side < 0 ? "L" : "R";
                float x = side * 0.68f;
                float strideZ = side < 0 ? 0.35f : -0.35f;
                AddBone(PrimitiveType.Cylinder, $"Femur_{tag}", root, new Vector3(x, 2.05f, -0.25f + strideZ * 0.4f), new Vector3(18f * side, 0f, 0f), new Vector3(0.32f, 0.78f, 0.32f));
                AddBone(PrimitiveType.Cylinder, $"Tibia_{tag}", root, new Vector3(x, 1.05f, -0.55f + strideZ * 0.7f), new Vector3(-22f, 0f, 0f), new Vector3(0.24f, 0.72f, 0.24f));
                AddBone(PrimitiveType.Cylinder, $"Metatarsus_{tag}", root, new Vector3(x, 0.42f, -0.25f + strideZ), new Vector3(24f, 0f, 0f), new Vector3(0.18f, 0.38f, 0.18f));
                AddBone(PrimitiveType.Cube, $"ToeCenter_{tag}", root, new Vector3(x, 0.10f, 0.18f + strideZ), Vector3.zero, new Vector3(0.16f, 0.14f, 0.65f));
                AddBone(PrimitiveType.Cube, $"ToeInner_{tag}", root, new Vector3(x - side * 0.22f, 0.10f, 0.12f + strideZ), new Vector3(0f, -18f * side, 0f), new Vector3(0.14f, 0.13f, 0.52f));
                AddBone(PrimitiveType.Cube, $"ToeOuter_{tag}", root, new Vector3(x + side * 0.22f, 0.10f, 0.12f + strideZ), new Vector3(0f, 18f * side, 0f), new Vector3(0.14f, 0.13f, 0.52f));
            }

            // 3. Dorsal Spine Vertebrae (14 pieces)
            for (int i = 0; i < 14; i++)
            {
                float t = i / 13f;
                float z = Mathf.Lerp(0.15f, 3.05f, t);
                float y = 2.85f + Mathf.Sin(t * Mathf.PI) * 0.38f + t * 0.35f;
                AddBone(PrimitiveType.Cube, $"DorsalVert_{i}", root, new Vector3(0f, y, z), new Vector3(-8f, 0f, 0f), new Vector3(0.36f, 0.44f, 0.20f));
            }

            // 4. Curved Ribcage (24 pieces: 12 paired ribs)
            for (int i = 0; i < 12; i++)
            {
                float t = i / 11f;
                float z = Mathf.Lerp(0.35f, 2.85f, t);
                float ribHeight = Mathf.Lerp(1.15f, 0.72f, Mathf.Abs(t - 0.45f) * 1.8f);
                float ribWidth = Mathf.Lerp(0.75f, 0.48f, Mathf.Abs(t - 0.45f) * 1.8f);
                float spineY = 2.85f + Mathf.Sin(t * Mathf.PI) * 0.38f + t * 0.35f;

                for (int side = -1; side <= 1; side += 2)
                {
                    AddBone(PrimitiveType.Cylinder, $"Rib_{i}_{(side < 0 ? "L" : "R")}", root,
                        new Vector3(side * ribWidth, spineY - ribHeight * 0.52f, z),
                        new Vector3(6f, 0f, side * 16f),
                        new Vector3(0.11f, ribHeight * 0.58f, 0.11f));
                }
            }

            // 5. Iconic Tiny T-Rex Arms (4 pieces: 2 per side)
            for (int side = -1; side <= 1; side += 2)
            {
                string tag = side < 0 ? "L" : "R";
                AddBone(PrimitiveType.Cylinder, $"Humerus_{tag}", root, new Vector3(side * 0.62f, 2.55f, 2.75f), new Vector3(32f, 0f, side * 12f), new Vector3(0.12f, 0.30f, 0.12f));
                AddBone(PrimitiveType.Cylinder, $"Forearm_{tag}", root, new Vector3(side * 0.56f, 2.32f, 3.08f), new Vector3(68f, 0f, 0f), new Vector3(0.09f, 0.24f, 0.09f));
            }

            // 6. S-Curved Neck Vertebrae (10 pieces)
            for (int i = 0; i < 10; i++)
            {
                float t = i / 9f;
                float z = Mathf.Lerp(3.20f, 4.45f, t);
                float y = Mathf.Lerp(3.25f, 4.25f, t) + Mathf.Sin(t * Mathf.PI) * 0.18f;
                AddBone(PrimitiveType.Cube, $"NeckVert_{i}", root, new Vector3(0f, y, z), new Vector3(-28f, 0f, 0f), new Vector3(0.32f, 0.36f, 0.18f));
            }

            // 7. Massive T-Rex Skull, Jaw & Teeth (14 pieces)
            Vector3 skullBase = new Vector3(0f, 4.35f, 4.95f);
            AddBone(PrimitiveType.Cube, "Skull_Cranium", root, skullBase + new Vector3(0f, 0.22f, -0.15f), new Vector3(6f, 0f, 0f), new Vector3(0.95f, 0.72f, 0.90f));
            AddBone(PrimitiveType.Cube, "Skull_SnoutUpper", root, skullBase + new Vector3(0f, 0.16f, 0.68f), new Vector3(10f, 0f, 0f), new Vector3(0.72f, 0.52f, 1.05f));
            AddBone(PrimitiveType.Cube, "Skull_BrowL", root, skullBase + new Vector3(-0.46f, 0.44f, 0.10f), Vector3.zero, new Vector3(0.22f, 0.18f, 0.55f));
            AddBone(PrimitiveType.Cube, "Skull_BrowR", root, skullBase + new Vector3(0.46f, 0.44f, 0.10f), Vector3.zero, new Vector3(0.22f, 0.18f, 0.55f));
            AddBone(PrimitiveType.Cube, "Skull_LowerJaw", root, skullBase + new Vector3(0f, -0.44f, 0.45f), new Vector3(26f, 0f, 0f), new Vector3(0.66f, 0.24f, 1.48f));
            AddBone(PrimitiveType.Cube, "Skull_Chin", root, skullBase + new Vector3(0f, -0.68f, 1.02f), new Vector3(26f, 0f, 0f), new Vector3(0.56f, 0.22f, 0.36f));
            // 8 fearsome teeth (4 upper, 4 lower)
            for (int t = 0; t < 4; t++)
            {
                float tz = 0.35f + t * 0.24f;
                float tx = (t % 2 == 0 ? -1f : 1f) * 0.28f;
                AddBone(PrimitiveType.Cylinder, $"UpperTooth_{t}", root, skullBase + new Vector3(tx, -0.14f, tz), new Vector3(8f, 0f, 0f), new Vector3(0.065f, 0.14f, 0.065f));
                AddBone(PrimitiveType.Cylinder, $"LowerTooth_{t}", root, skullBase + new Vector3(tx * 0.88f, -0.38f - t * 0.06f, tz + 0.05f), new Vector3(24f, 0f, 0f), new Vector3(0.055f, 0.11f, 0.055f));
            }

            // 8. Long Sweeping Counterbalance Tail (20 pieces)
            for (int i = 0; i < 20; i++)
            {
                float t = i / 19f;
                float z = Mathf.Lerp(-0.95f, -6.15f, t);
                float y = 2.75f + Mathf.Sin(t * Mathf.PI * 0.85f) * 0.45f - t * 0.20f;
                float s = Mathf.Lerp(0.42f, 0.10f, t);
                AddBone(PrimitiveType.Cube, $"TailVert_{i}", root, new Vector3(Mathf.Sin(t * 2.4f) * 0.28f, y, z), new Vector3(6f, 0f, 0f), new Vector3(s, s * 1.15f, 0.24f));
            }
        }

        /// <summary>
        /// Sturdy 45-piece Triceratops skeleton (~4.8m long, ~2.2m tall) for the West Wing.
        /// Breakdown: 9 Skull/Frill/3 Horns + 10 Spine + 10 Ribs + 8 Four Legs + 8 Tail = 45 pieces!
        /// </summary>
        private void BuildTriceratops45Pieces(Transform root)
        {
            // 1. Spine (10 pieces)
            for (int i = 0; i < 10; i++)
            {
                float t = i / 9f;
                float z = Mathf.Lerp(-0.85f, 1.45f, t);
                float y = 1.55f + Mathf.Sin(t * Mathf.PI) * 0.22f;
                AddBone(PrimitiveType.Cube, $"TrikeSpine_{i}", root, new Vector3(0f, y, z), Vector3.zero, new Vector3(0.32f, 0.36f, 0.24f));
            }

            // 2. Barrel Ribcage (10 pieces: 5 pairs)
            for (int i = 0; i < 5; i++)
            {
                float t = i / 4f;
                float z = Mathf.Lerp(-0.45f, 1.10f, t);
                for (int side = -1; side <= 1; side += 2)
                {
                    AddBone(PrimitiveType.Cylinder, $"TrikeRib_{i}_{(side < 0 ? "L" : "R")}", root,
                        new Vector3(side * 0.54f, 1.24f, z), new Vector3(0f, 0f, side * 18f), new Vector3(0.11f, 0.44f, 0.11f));
                }
            }

            // 3. Four Stout Pillar Legs (8 pieces: upper + lower per leg)
            Vector2[] legCoords = { new Vector2(-0.58f, 1.05f), new Vector2(0.58f, 1.05f), new Vector2(-0.62f, -0.65f), new Vector2(0.62f, -0.65f) };
            for (int l = 0; l < 4; l++)
            {
                AddBone(PrimitiveType.Cylinder, $"TrikeLegUpper_{l}", root, new Vector3(legCoords[l].x, 0.98f, legCoords[l].y), Vector3.zero, new Vector3(0.24f, 0.42f, 0.24f));
                AddBone(PrimitiveType.Cylinder, $"TrikeLegLower_{l}", root, new Vector3(legCoords[l].x, 0.34f, legCoords[l].y + 0.06f), Vector3.zero, new Vector3(0.22f, 0.34f, 0.22f));
            }

            // 4. Iconic Triceratops Skull, Broad Frill Shield & 3 Horns (9 pieces)
            Vector3 head = new Vector3(0f, 1.62f, 1.95f);
            AddBone(PrimitiveType.Cube, "Trike_Cranium", root, head, new Vector3(12f, 0f, 0f), new Vector3(0.72f, 0.58f, 0.85f));
            AddBone(PrimitiveType.Cube, "Trike_Beak", root, head + new Vector3(0f, -0.18f, 0.62f), new Vector3(22f, 0f, 0f), new Vector3(0.46f, 0.38f, 0.58f));
            AddBone(PrimitiveType.Cube, "Trike_Jaw", root, head + new Vector3(0f, -0.34f, 0.32f), new Vector3(15f, 0f, 0f), new Vector3(0.44f, 0.18f, 0.72f));
            // Broad iconic neck frill shield (3 overlapping plates)
            AddBone(PrimitiveType.Cylinder, "Trike_FrillCenter", root, head + new Vector3(0f, 0.48f, -0.42f), new Vector3(52f, 0f, 0f), new Vector3(1.55f, 0.10f, 1.25f));
            AddBone(PrimitiveType.Sphere, "Trike_FrillCrestL", root, head + new Vector3(-0.62f, 0.72f, -0.52f), Vector3.zero, new Vector3(0.36f, 0.36f, 0.22f));
            AddBone(PrimitiveType.Sphere, "Trike_FrillCrestR", root, head + new Vector3(0.62f, 0.72f, -0.52f), Vector3.zero, new Vector3(0.36f, 0.36f, 0.22f));
            // 3 Horns! (2 long brow horns + 1 nose horn)
            AddBone(PrimitiveType.Cylinder, "Trike_BrowHornL", root, head + new Vector3(-0.32f, 0.42f, 0.55f), new Vector3(62f, -10f, 0f), new Vector3(0.11f, 0.52f, 0.11f));
            AddBone(PrimitiveType.Cylinder, "Trike_BrowHornR", root, head + new Vector3(0.32f, 0.42f, 0.55f), new Vector3(62f, 10f, 0f), new Vector3(0.11f, 0.52f, 0.11f));
            AddBone(PrimitiveType.Cylinder, "Trike_NoseHorn", root, head + new Vector3(0f, 0.06f, 0.88f), new Vector3(36f, 0f, 0f), new Vector3(0.10f, 0.22f, 0.10f));

            // 5. Tapering Tail (8 pieces)
            for (int i = 0; i < 8; i++)
            {
                float t = i / 7f;
                float z = Mathf.Lerp(-1.15f, -2.65f, t);
                float y = Mathf.Lerp(1.45f, 0.92f, t);
                float s = Mathf.Lerp(0.32f, 0.10f, t);
                AddBone(PrimitiveType.Cube, $"TrikeTail_{i}", root, new Vector3(0f, y, z), new Vector3(14f, 0f, 0f), new Vector3(s, s, 0.22f));
            }
        }

        /// <summary>
        /// Sleek 30-piece Velociraptor skeleton (~3.4m long, ~1.7m tall) for the East Wing.
        /// Breakdown: 4 Skull/Jaw + 4 S-Neck + 5 Spine + 4 Ribs + 6 Sickle-Clawed Legs + 2 Arms + 5 Stiff Tail = 30 pieces!
        /// </summary>
        private void BuildVelociraptor30Pieces(Transform root)
        {
            // 1. Agile Spine (5 pieces)
            for (int i = 0; i < 5; i++)
            {
                float t = i / 4f;
                AddBone(PrimitiveType.Cube, $"RaptorSpine_{i}", root, new Vector3(0f, 1.15f + t * 0.12f, Mathf.Lerp(-0.35f, 0.65f, t)), Vector3.zero, new Vector3(0.18f, 0.22f, 0.22f));
            }

            // 2. Ribcage (4 pieces: 2 pairs)
            for (int i = 0; i < 2; i++)
            {
                float z = 0.05f + i * 0.35f;
                for (int side = -1; side <= 1; side += 2)
                    AddBone(PrimitiveType.Cylinder, $"RaptorRib_{i}_{side}", root, new Vector3(side * 0.26f, 0.98f, z), new Vector3(0f, 0f, side * 14f), new Vector3(0.07f, 0.26f, 0.07f));
            }

            // 3. Sickle-Clawed Hind Legs (6 pieces: 3 per side)
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.28f;
                float sz = side < 0 ? 0.18f : -0.18f;
                AddBone(PrimitiveType.Cylinder, $"RaptorFemur_{side}", root, new Vector3(x, 0.84f, -0.18f + sz * 0.4f), new Vector3(24f, 0f, 0f), new Vector3(0.12f, 0.34f, 0.12f));
                AddBone(PrimitiveType.Cylinder, $"RaptorShin_{side}", root, new Vector3(x, 0.38f, -0.26f + sz), new Vector3(-18f, 0f, 0f), new Vector3(0.09f, 0.34f, 0.09f));
                AddBone(PrimitiveType.Cube, $"RaptorSickleClaw_{side}", root, new Vector3(x, 0.10f, 0.04f + sz), new Vector3(-28f, 0f, 0f), new Vector3(0.12f, 0.16f, 0.36f));
            }

            // 4. Slashing Forearms (2 pieces)
            for (int side = -1; side <= 1; side += 2)
                AddBone(PrimitiveType.Cylinder, $"RaptorArm_{side}", root, new Vector3(side * 0.32f, 0.92f, 0.72f), new Vector3(52f, 0f, side * 14f), new Vector3(0.07f, 0.30f, 0.07f));

            // 5. S-Curved Neck (4 pieces)
            for (int i = 0; i < 4; i++)
            {
                float t = i / 3f;
                AddBone(PrimitiveType.Cube, $"RaptorNeck_{i}", root, new Vector3(0f, Mathf.Lerp(1.30f, 1.72f, t), Mathf.Lerp(0.75f, 1.18f, t)), new Vector3(-35f, 0f, 0f), new Vector3(0.14f, 0.16f, 0.16f));
            }

            // 6. Narrow Hunter Skull & Jaw (4 pieces)
            Vector3 sk = new Vector3(0f, 1.76f, 1.48f);
            AddBone(PrimitiveType.Cube, "Raptor_Cranium", root, sk, new Vector3(6f, 0f, 0f), new Vector3(0.28f, 0.24f, 0.34f));
            AddBone(PrimitiveType.Cube, "Raptor_Snout", root, sk + new Vector3(0f, -0.02f, 0.32f), new Vector3(8f, 0f, 0f), new Vector3(0.18f, 0.15f, 0.44f));
            AddBone(PrimitiveType.Cube, "Raptor_Jaw", root, sk + new Vector3(0f, -0.16f, 0.22f), new Vector3(18f, 0f, 0f), new Vector3(0.16f, 0.09f, 0.56f));
            AddBone(PrimitiveType.Cube, "Raptor_Crest", root, sk + new Vector3(0f, 0.14f, 0.08f), Vector3.zero, new Vector3(0.14f, 0.08f, 0.24f));

            // 7. Long Stiffened Balancing Tail (5 pieces)
            for (int i = 0; i < 5; i++)
            {
                float t = i / 4f;
                float s = Mathf.Lerp(0.16f, 0.06f, t);
                AddBone(PrimitiveType.Cube, $"RaptorTail_{i}", root, new Vector3(0f, 1.22f + t * 0.18f, Mathf.Lerp(-0.62f, -1.95f, t)), Vector3.zero, new Vector3(s, s, 0.32f));
            }
        }

        #endregion

        #region Museum Lectern, Materials & Audio

        /// <summary>
        /// Builds a gilded wooden Museum Lectern right outside the front edge of the golden floor frame.
        /// Displays the non-mirrored World-Space exhibit plaque and serves as the sole [E] interaction point
        /// for assembling dinosaur bones.
        /// </summary>
        private void BuildMuseumLectern()
        {
            // Position on the FRONT edge (+Z), slid all the way to the right-hand end of the golden border (local -X),
            // facing straight toward visitors approaching from the front!
            float rightEndX = species == DinosaurSpecies.TRex ? -4.70f : -2.10f;
            float frontZ = species == DinosaurSpecies.TRex ? 8.85f : 3.15f;

            // Use the editable prefab Assets/Prefabs/Museum/MuseumLectern.prefab via PrefabRegistry!
            GameObject lecternPrefab = Archeology.Prefabs.PrefabRegistry.GetMuseumLectern();
            if (lecternPrefab != null)
            {
                lecternRoot = Instantiate(lecternPrefab, transform);
                lecternRoot.name = "ExhibitLectern";
                lecternRoot.transform.localPosition = new Vector3(rightEndX, 0f, frontZ);
                lecternRoot.transform.localRotation = Quaternion.identity;

                Text[] texts = lecternRoot.GetComponentsInChildren<Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i].name == "Title") plaqueTitleText = texts[i];
                    else if (texts[i].name == "Count") plaqueCountText = texts[i];
                }

                if (plaqueTitleText != null && plaqueCountText != null)
                    return;
            }

            // Procedural fallback if MuseumLectern.prefab hasn't been generated yet
            lecternRoot = new GameObject("ExhibitLectern");
            lecternRoot.transform.SetParent(transform, false);
            lecternRoot.transform.localPosition = new Vector3(rightEndX, 0f, frontZ);
            lecternRoot.transform.localRotation = Quaternion.identity;

            // Solid interaction collider ONLY on the lectern so bones are placed strictly via the lectern
            BoxCollider col = lecternRoot.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.72f, 0f);
            col.size = new Vector3(1.15f, 1.45f, 0.85f);

            // Stepped plinth base
            CreateLecternPart(PrimitiveType.Cube, "LecternBase", lecternRoot.transform, new Vector3(0f, 0.06f, 0f), Vector3.zero, new Vector3(0.76f, 0.12f, 0.56f), lecternWoodMat);
            CreateLecternPart(PrimitiveType.Cube, "LecternBaseTrim", lecternRoot.transform, new Vector3(0f, 0.13f, 0f), Vector3.zero, new Vector3(0.66f, 0.04f, 0.46f), lecternBrassMat);
            // Tapered central pedestal column
            CreateLecternPart(PrimitiveType.Cube, "LecternPost", lecternRoot.transform, new Vector3(0f, 0.58f, 0f), Vector3.zero, new Vector3(0.28f, 0.90f, 0.24f), lecternWoodMat);
            CreateLecternPart(PrimitiveType.Cube, "LecternCollar", lecternRoot.transform, new Vector3(0f, 1.00f, 0f), Vector3.zero, new Vector3(0.36f, 0.06f, 0.30f), lecternBrassMat);

            // Angled reading desk tilted 36 degrees toward the visitor standing at +Z
            GameObject deskPivot = new GameObject("DeskPivot");
            deskPivot.transform.SetParent(lecternRoot.transform, false);
            deskPivot.transform.localPosition = new Vector3(0f, 1.12f, 0.04f);
            deskPivot.transform.localRotation = Quaternion.Euler(36f, 0f, 0f);

            CreateLecternPart(PrimitiveType.Cube, "DeskBoard", deskPivot.transform, Vector3.zero, Vector3.zero, new Vector3(1.12f, 0.07f, 0.68f), lecternWoodMat);
            CreateLecternPart(PrimitiveType.Cube, "DeskBrassFrame", deskPivot.transform, new Vector3(0f, 0.01f, 0f), Vector3.zero, new Vector3(1.16f, 0.045f, 0.72f), lecternBrassMat);
            // Raised bottom lip so the plaque feels framed like a museum reading stand
            CreateLecternPart(PrimitiveType.Cube, "DeskLip", deskPivot.transform, new Vector3(0f, 0.055f, 0.33f), Vector3.zero, new Vector3(1.14f, 0.05f, 0.045f), lecternBrassMat);

            // Crisp non-mirrored World-Space Canvas lying flat on top of the tilted lectern desk!
            // Rotating (90, 180, 0) inside DeskPivot makes local -Z (Canvas front) point straight up (+Y) off the tilted desk
            // and local +X point right from the visitor's perspective standing in front at +Z!
            GameObject canvasObj = new GameObject("LecternPlaqueCanvas");
            canvasObj.transform.SetParent(deskPivot.transform, false);
            canvasObj.transform.localPosition = new Vector3(0f, 0.042f, 0f);
            canvasObj.transform.localRotation = Quaternion.Euler(90f, 180f, 0f);
            canvasObj.transform.localScale = Vector3.one * 0.0022f;

            Canvas c = canvasObj.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            RectTransform cRt = canvasObj.GetComponent<RectTransform>();
            cRt.sizeDelta = new Vector2(470f, 260f);

            GameObject bgObj = new GameObject("PlaqueBg");
            bgObj.transform.SetParent(canvasObj.transform, false);
            RectTransform bgRt = bgObj.AddComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            bgObj.AddComponent<Image>().color = new Color(0.11f, 0.08f, 0.05f, 0.96f);
            Outline ol = bgObj.AddComponent<Outline>();
            ol.effectColor = new Color(0.88f, 0.70f, 0.28f, 1f);
            ol.effectDistance = new Vector2(4f, -4f);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            plaqueTitleText = CreatePlaqueText("Title", bgObj.transform, font, exhibitTitle, 32, new Color(0.98f, 0.84f, 0.42f, 1f), new Vector2(0f, 0.56f), new Vector2(1f, 0.96f));
            plaqueCountText = CreatePlaqueText("Count", bgObj.transform, font, "0 / 100 PIECES", 24, new Color(0.96f, 0.90f, 0.74f, 1f), new Vector2(0f, 0.08f), new Vector2(1f, 0.54f));
        }

        private static void CreateLecternPart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;
        }

        private static Text CreatePlaqueText(string name, Transform parent, Font font, string content, int size, Color col, Vector2 minA, Vector2 maxA)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Text t = go.AddComponent<Text>();
            if (font != null) t.font = font;
            t.text = content;
            t.fontSize = size;
            t.fontStyle = FontStyle.Bold;
            t.color = col;
            t.alignment = TextAnchor.MiddleCenter;
            RectTransform rt = t.rectTransform;
            rt.anchorMin = minA;
            rt.anchorMax = maxA;
            rt.offsetMin = new Vector2(12f, 4f);
            rt.offsetMax = new Vector2(-12f, -4f);
            return t;
        }

        private void BuildMaterials()
        {
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // Solid warm ivory fossil bone material (Normal bones)
            fossilBoneMat = new Material(litShader);
            fossilBoneMat.name = $"FossilBone_{species}";
            Color ivory = new Color(0.90f, 0.85f, 0.72f, 1f);
            fossilBoneMat.color = ivory;
            if (fossilBoneMat.HasProperty(BaseColorId)) fossilBoneMat.SetColor(BaseColorId, ivory);
            if (fossilBoneMat.HasProperty("_Smoothness")) fossilBoneMat.SetFloat("_Smoothness", 0.28f);

            // Solid gleaming golden-ivory keystone bone material (Rare bones)
            rareFossilBoneMat = new Material(litShader);
            rareFossilBoneMat.name = $"RareFossilBone_{species}";
            Color goldIvory = new Color(0.98f, 0.80f, 0.26f, 1f);
            rareFossilBoneMat.color = goldIvory;
            if (rareFossilBoneMat.HasProperty(BaseColorId)) rareFossilBoneMat.SetColor(BaseColorId, goldIvory);
            if (rareFossilBoneMat.HasProperty("_Smoothness")) rareFossilBoneMat.SetFloat("_Smoothness", 0.78f);
            if (rareFossilBoneMat.HasProperty("_Metallic")) rareFossilBoneMat.SetFloat("_Metallic", 0.72f);

            // Translucent glowing cyan hologram material for missing normal bones
            hologramMat = CreateTransparentHologramMat(litShader, $"HologramBone_{species}", new Color(0.22f, 0.88f, 1.0f, 0.34f), new Color(0.18f, 0.85f, 1.0f, 1f) * 1.3f);
            // Translucent glowing gold/amber hologram material for missing rare keystone bones
            rareHologramMat = CreateTransparentHologramMat(litShader, $"RareHologramBone_{species}", new Color(1.0f, 0.75f, 0.18f, 0.44f), new Color(1.0f, 0.72f, 0.16f, 1f) * 1.5f);

            // Museum lectern mahogany & gilded brass materials
            lecternWoodMat = new Material(litShader);
            Color mahogany = new Color(0.30f, 0.17f, 0.09f, 1f);
            lecternWoodMat.color = mahogany;
            if (lecternWoodMat.HasProperty(BaseColorId)) lecternWoodMat.SetColor(BaseColorId, mahogany);
            if (lecternWoodMat.HasProperty("_Smoothness")) lecternWoodMat.SetFloat("_Smoothness", 0.38f);

            lecternBrassMat = new Material(litShader);
            Color brass = new Color(0.88f, 0.70f, 0.25f, 1f);
            lecternBrassMat.color = brass;
            if (lecternBrassMat.HasProperty(BaseColorId)) lecternBrassMat.SetColor(BaseColorId, brass);
            if (lecternBrassMat.HasProperty("_Metallic")) lecternBrassMat.SetFloat("_Metallic", 0.85f);
            if (lecternBrassMat.HasProperty("_Smoothness")) lecternBrassMat.SetFloat("_Smoothness", 0.75f);
        }

        private static Material CreateTransparentHologramMat(Shader litShader, string matName, Color baseCol, Color emissionCol)
        {
            Material mat = new Material(litShader);
            mat.name = matName;
            mat.color = baseCol;
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, baseCol);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.EnableKeyword("_EMISSION");
            if (mat.HasProperty(EmissionColorId)) mat.SetColor(EmissionColorId, emissionCol);
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        private void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0.7f;

            const int sr = 44100;
            const float dur = 0.42f;
            int len = Mathf.CeilToInt(sr * dur);
            float[] samples = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float env = Mathf.Exp(-t * 6.5f) * Mathf.Min(1f, t * 100f);
                float c1 = Mathf.Sin(2f * Mathf.PI * 523.25f * t);
                float c2 = Mathf.Sin(2f * Mathf.PI * 659.25f * t);
                float c3 = Mathf.Sin(2f * Mathf.PI * 783.99f * t);
                samples[i] = (c1 + c2 + c3) * 0.25f * env;
            }

            snapClip = AudioClip.Create("ProceduralFossilSnap", len, 1, sr, false);
            snapClip.SetData(samples, 0);
        }

        #endregion
    }
}
