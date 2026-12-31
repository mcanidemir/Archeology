#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Archeology.Prefabs.Editor
{
    /// <summary>
    /// Moves every prefab in the project into one unified root folder (Assets/Prefabs/<Category>/)
    /// using AssetDatabase.MoveAsset (preserving 100% of .meta GUIDs) and populates
    /// Assets/Resources/PrefabRegistry.asset so all runtime-loaded prefabs bundle into builds.
    /// </summary>
    [InitializeOnLoad]
    public static class PrefabOrganizerTool
    {
        private const string VersionKey = "Archeology_UnifiedPrefabsFolder_v1";
        private const string RegistryPath = "Assets/Resources/PrefabRegistry.asset";

        static PrefabOrganizerTool()
        {
            EditorApplication.delayCall += EnsureUnifiedOnce;
        }

        private static void EnsureUnifiedOnce()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            bool needsRun = !EditorPrefs.GetBool(VersionKey, false) ||
                            AssetDatabase.LoadAssetAtPath<PrefabRegistry>(RegistryPath) == null ||
                            File.Exists("Assets/Prefabs/Player.prefab") ||
                            Directory.Exists("Assets/Resources/Consumables");

            if (needsRun)
            {
                OrganizeAllPrefabsAndSyncRegistry();
                EditorPrefs.SetBool(VersionKey, true);
            }
        }

        [MenuItem("Tools/Archeology/Organize All Prefabs into Assets/Prefabs/")]
        public static void OrganizeAllPrefabsAndSyncRegistry()
        {
            EnsureFolder("Assets/Prefabs/Characters");
            EnsureFolder("Assets/Prefabs/Tools");
            EnsureFolder("Assets/Prefabs/Excavation");
            EnsureFolder("Assets/Prefabs/Museum");
            EnsureFolder("Assets/Prefabs/Artifacts");
            EnsureFolder("Assets/Prefabs/Fossils");
            EnsureFolder("Assets/Prefabs/Consumables");
            EnsureFolder("Assets/Resources");

            // 1. Characters
            MoveIfPresent("Assets/Prefabs/Player.prefab", "Assets/Prefabs/Characters/Player.prefab");
            MoveIfPresent("Assets/Prefabs/NetworkPlayer.prefab", "Assets/Prefabs/Characters/NetworkPlayer.prefab");

            // 2. Tools
            MoveIfPresent("Assets/Prefabs/Shovel.prefab", "Assets/Prefabs/Tools/Shovel.prefab");
            MoveIfPresent("Assets/Prefabs/Brush.prefab", "Assets/Prefabs/Tools/Brush.prefab");

            // 3. Excavation
            MoveIfPresent("Assets/Prefabs/DiggableDirtPatch.prefab", "Assets/Prefabs/Excavation/DiggableDirtPatch.prefab");
            MoveIfPresent("Assets/Prefabs/CleaningStation.prefab", "Assets/Prefabs/Excavation/CleaningStation.prefab");
            MoveIfPresent("Assets/Prefabs/Pedestal.prefab", "Assets/Prefabs/Excavation/Pedestal.prefab");
            MoveIfPresent("Assets/Prefabs/BuriedCube.prefab", "Assets/Prefabs/Excavation/BuriedCube.prefab");

            // 4. Museum
            MoveIfPresent("Assets/Resources/Museum/MuseumLectern.prefab", "Assets/Prefabs/Museum/MuseumLectern.prefab");

            // 5. Artifacts
            string[] rarities = { "Common", "Uncommon", "Rare", "Epic", "Legendary" };
            for (int i = 0; i < rarities.Length; i++)
            {
                MoveIfPresent($"Assets/Resources/Artifacts/Artifact_{rarities[i]}.prefab", $"Assets/Prefabs/Artifacts/Artifact_{rarities[i]}.prefab");
            }

            // 6. Fossils (Normal & Rare Dinosaur Bones)
            string[] species = { "TRex", "Triceratops", "Velociraptor" };
            for (int i = 0; i < species.Length; i++)
            {
                MoveIfPresent($"Assets/Resources/Fossils/Bone_{species[i]}.prefab", $"Assets/Prefabs/Fossils/Bone_{species[i]}.prefab");
                MoveIfPresent($"Assets/Resources/Fossils/RareBone_{species[i]}.prefab", $"Assets/Prefabs/Fossils/RareBone_{species[i]}.prefab");
            }

            // 7. Consumables
            MoveIfPresent("Assets/Resources/Consumables/TNT.prefab", "Assets/Prefabs/Consumables/TNT.prefab");
            MoveIfPresent("Assets/Resources/Consumables/CaveFlare.prefab", "Assets/Prefabs/Consumables/CaveFlare.prefab");
            MoveIfPresent("Assets/Resources/Consumables/Espresso.prefab", "Assets/Prefabs/Consumables/Espresso.prefab");

            // Remove old empty prefab folders inside Assets/Resources/
            DeleteFolderIfEmpty("Assets/Resources/Artifacts");
            DeleteFolderIfEmpty("Assets/Resources/Consumables");
            DeleteFolderIfEmpty("Assets/Resources/Fossils");
            DeleteFolderIfEmpty("Assets/Resources/Museum");

            SyncPrefabRegistryAsset();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Archeology] Unified all prefabs cleanly under Assets/Prefabs/<Category>/ and updated PrefabRegistry.asset!");
        }

        public static void SyncPrefabRegistryAsset()
        {
            EnsureFolder("Assets/Resources");

            PrefabRegistry reg = AssetDatabase.LoadAssetAtPath<PrefabRegistry>(RegistryPath);
            if (reg == null)
            {
                reg = ScriptableObject.CreateInstance<PrefabRegistry>();
                AssetDatabase.CreateAsset(reg, RegistryPath);
            }

            reg.tntPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Consumables/TNT.prefab");
            reg.caveFlarePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Consumables/CaveFlare.prefab");
            reg.espressoPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Consumables/Espresso.prefab");

            reg.artifactCommon = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Artifacts/Artifact_Common.prefab");
            reg.artifactUncommon = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Artifacts/Artifact_Uncommon.prefab");
            reg.artifactRare = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Artifacts/Artifact_Rare.prefab");
            reg.artifactEpic = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Artifacts/Artifact_Epic.prefab");
            reg.artifactLegendary = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Artifacts/Artifact_Legendary.prefab");

            reg.boneTRex = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fossils/Bone_TRex.prefab");
            reg.boneTriceratops = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fossils/Bone_Triceratops.prefab");
            reg.boneVelociraptor = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fossils/Bone_Velociraptor.prefab");

            reg.rareBoneTRex = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fossils/RareBone_TRex.prefab");
            reg.rareBoneTriceratops = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fossils/RareBone_Triceratops.prefab");
            reg.rareBoneVelociraptor = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Fossils/RareBone_Velociraptor.prefab");

            reg.museumLectern = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Museum/MuseumLectern.prefab");

            EditorUtility.SetDirty(reg);
        }

        private static void MoveIfPresent(string oldPath, string newPath)
        {
            if (oldPath == newPath || !File.Exists(oldPath))
                return;

            if (File.Exists(newPath))
            {
                AssetDatabase.DeleteAsset(oldPath);
                return;
            }

            string err = AssetDatabase.MoveAsset(oldPath, newPath);
            if (!string.IsNullOrEmpty(err))
                Debug.LogWarning($"[PrefabOrganizerTool] Could not move {oldPath} -> {newPath}: {err}");
        }

        private static void DeleteFolderIfEmpty(string assetFolderPath)
        {
            if (!AssetDatabase.IsValidFolder(assetFolderPath))
                return;

            string[] entries = Directory.GetFileSystemEntries(assetFolderPath);
            bool hasRealFiles = false;
            for (int i = 0; i < entries.Length; i++)
            {
                if (!entries[i].EndsWith(".meta"))
                {
                    hasRealFiles = true;
                    break;
                }
            }

            if (!hasRealFiles)
                AssetDatabase.DeleteAsset(assetFolderPath);
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath))
                return;

            string parent = Path.GetDirectoryName(assetPath)?.Replace("\\", "/");
            string name = Path.GetFileName(assetPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
#endif
