using Archeology.Artifacts;
using UnityEngine;

namespace Archeology.Prefabs
{
    /// <summary>
    /// Centralized runtime registry referencing all runtime-spawned prefabs stored cleanly
    /// inside Assets/Prefabs/<Category>/. Lives at Assets/Resources/PrefabRegistry.asset so
    /// Unity automatically bundles every referenced prefab into Standalone builds.
    /// </summary>
    [CreateAssetMenu(fileName = "PrefabRegistry", menuName = "Archeology/Prefab Registry")]
    public class PrefabRegistry : ScriptableObject
    {
        private static PrefabRegistry cachedInstance;

        public static PrefabRegistry Instance
        {
            get
            {
                if (cachedInstance == null)
                    cachedInstance = Resources.Load<PrefabRegistry>("PrefabRegistry");
                return cachedInstance;
            }
        }

        [Header("Consumables")]
        public GameObject tntPrefab;
        public GameObject caveFlarePrefab;
        public GameObject espressoPrefab;

        [Header("Artifacts (By Rarity)")]
        public GameObject artifactCommon;
        public GameObject artifactUncommon;
        public GameObject artifactRare;
        public GameObject artifactEpic;
        public GameObject artifactLegendary;

        [Header("Dinosaur Fossils (Normal)")]
        public GameObject boneTRex;
        public GameObject boneTriceratops;
        public GameObject boneVelociraptor;

        [Header("Dinosaur Fossils (Rare)")]
        public GameObject rareBoneTRex;
        public GameObject rareBoneTriceratops;
        public GameObject rareBoneVelociraptor;

        [Header("Museum Props")]
        public GameObject museumLectern;

        public static GameObject GetConsumable(ConsumableType type)
        {
            PrefabRegistry reg = Instance;
            if (reg != null)
            {
                switch (type)
                {
                    case ConsumableType.TNT:       if (reg.tntPrefab != null) return reg.tntPrefab; break;
                    case ConsumableType.CaveFlare: if (reg.caveFlarePrefab != null) return reg.caveFlarePrefab; break;
                    case ConsumableType.Espresso:  if (reg.espressoPrefab != null) return reg.espressoPrefab; break;
                }
            }
            return Resources.Load<GameObject>($"Consumables/{type}");
        }

        public static GameObject GetArtifact(ArtifactRarity rarity)
        {
            PrefabRegistry reg = Instance;
            if (reg != null)
            {
                GameObject hit = rarity switch
                {
                    ArtifactRarity.Common    => reg.artifactCommon,
                    ArtifactRarity.Uncommon  => reg.artifactUncommon,
                    ArtifactRarity.Rare      => reg.artifactRare,
                    ArtifactRarity.Epic      => reg.artifactEpic,
                    ArtifactRarity.Legendary => reg.artifactLegendary,
                    _                        => null
                };
                if (hit != null) return hit;
            }
            return Resources.Load<GameObject>($"Artifacts/Artifact_{rarity}");
        }

        public static GameObject GetDinoBone(DinosaurSpecies species, bool isRare)
        {
            PrefabRegistry reg = Instance;
            if (reg != null)
            {
                GameObject hit = isRare
                    ? species switch
                    {
                        DinosaurSpecies.TRex         => reg.rareBoneTRex,
                        DinosaurSpecies.Triceratops  => reg.rareBoneTriceratops,
                        DinosaurSpecies.Velociraptor => reg.rareBoneVelociraptor,
                        _                            => null
                    }
                    : species switch
                    {
                        DinosaurSpecies.TRex         => reg.boneTRex,
                        DinosaurSpecies.Triceratops  => reg.boneTriceratops,
                        DinosaurSpecies.Velociraptor => reg.boneVelociraptor,
                        _                            => null
                    };
                if (hit != null) return hit;
            }

            string resPath = isRare ? $"Fossils/RareBone_{species}" : $"Fossils/Bone_{species}";
            return Resources.Load<GameObject>(resPath) ?? Resources.Load<GameObject>($"Fossils/Bone_{species}");
        }

        public static GameObject GetMuseumLectern()
        {
            PrefabRegistry reg = Instance;
            if (reg != null && reg.museumLectern != null)
                return reg.museumLectern;

            return Resources.Load<GameObject>("Museum/MuseumLectern");
        }
    }
}
