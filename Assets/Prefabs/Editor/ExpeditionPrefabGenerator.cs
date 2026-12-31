#if UNITY_EDITOR
using System.IO;
using Archeology.Artifacts;
using Archeology.Mining;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Archeology.Prefabs.Editor
{
    /// <summary>
    /// Automatically generates editable prefabs for all 3 Consumables (TNT, CaveFlare, Espresso)
    /// and all 5 Artifact Rarities (Common, Uncommon, Rare, Epic, Legendary) under Assets/Resources/
    /// so you can freely replace their 3D models, materials, or colliders in the Unity Editor.
    /// </summary>
    [InitializeOnLoad]
    public static class ExpeditionPrefabGenerator
    {
        private const string ConsumablesFolder = "Assets/Prefabs/Consumables";
        private const string ArtifactsFolder = "Assets/Prefabs/Artifacts";
        private const string FossilsFolder = "Assets/Prefabs/Fossils";
        private const string MuseumFolder = "Assets/Prefabs/Museum";
        private const string MaterialsFolder = "Assets/Prefabs/Materials";
        private const string VersionKey = "Archeology_ExpeditionPrefabs_v7";

        static ExpeditionPrefabGenerator()
        {
            EditorApplication.delayCall += EnsurePrefabsExist;
        }

        private static void EnsurePrefabsExist()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            bool missing = !EditorPrefs.GetBool(VersionKey, false) ||
                           !File.Exists($"{ConsumablesFolder}/TNT.prefab") ||
                           !File.Exists($"{ConsumablesFolder}/CaveFlare.prefab") ||
                           !File.Exists($"{ConsumablesFolder}/Espresso.prefab") ||
                           !File.Exists($"{ArtifactsFolder}/Artifact_Legendary.prefab") ||
                           !File.Exists($"{FossilsFolder}/Bone_TRex.prefab") ||
                           !File.Exists($"{MuseumFolder}/MuseumLectern.prefab");

            if (missing)
            {
                GenerateAllPrefabs();
                EditorPrefs.SetBool(VersionKey, true);
            }
        }

        [MenuItem("Tools/Archeology/Generate Consumable, Artifact & Dino Bone Prefabs")]
        public static void GenerateAllPrefabs()
        {
            EnsureFolder(MaterialsFolder);
            EnsureFolder(ConsumablesFolder);
            EnsureFolder(ArtifactsFolder);
            EnsureFolder(FossilsFolder);
            EnsureFolder(MuseumFolder);

            BuildTntPrefab();
            BuildCaveFlarePrefab();
            BuildEspressoPrefab();

            BuildArtifactRarityPrefab(ArtifactRarity.Common, PrimitiveType.Cube, new Vector3(0.45f, 0.45f, 0.45f), "Clay Tablet", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Uncommon, PrimitiveType.Cylinder, new Vector3(0.42f, 0.42f, 0.42f), "Jade Idol", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Rare, PrimitiveType.Capsule, new Vector3(0.40f, 0.40f, 0.40f), "Sapphire Relic", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Epic, PrimitiveType.Sphere, new Vector3(0.46f, 0.46f, 0.46f), "Amethyst Crown", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Legendary, PrimitiveType.Sphere, new Vector3(0.48f, 0.48f, 0.48f), "Golden Sun Artifact", true);

            BuildDinosaurBonePrefab(DinosaurSpecies.TRex, "T-Rex Jawbone", new Vector3(0.46f, 0.46f, 0.46f), new Color(0.95f, 0.87f, 0.64f, 1f));
            BuildDinosaurBonePrefab(DinosaurSpecies.Triceratops, "Triceratops Horn", new Vector3(0.44f, 0.44f, 0.44f), new Color(0.92f, 0.76f, 0.56f, 1f));
            BuildDinosaurBonePrefab(DinosaurSpecies.Velociraptor, "Velociraptor Sickle Claw", new Vector3(0.40f, 0.40f, 0.40f), new Color(0.76f, 0.92f, 0.88f, 1f));

            BuildRareDinosaurBonePrefab(DinosaurSpecies.TRex, "Rare Apex T-Rex Skull Core", new Vector3(0.50f, 0.50f, 0.50f), new Color(1.0f, 0.76f, 0.18f, 1f));
            BuildRareDinosaurBonePrefab(DinosaurSpecies.Triceratops, "Rare Royal Triceratops Tri-Crown", new Vector3(0.48f, 0.48f, 0.48f), new Color(1.0f, 0.62f, 0.22f, 1f));
            BuildRareDinosaurBonePrefab(DinosaurSpecies.Velociraptor, "Rare Alpha Velociraptor Skull", new Vector3(0.44f, 0.44f, 0.44f), new Color(0.95f, 0.42f, 0.82f, 1f));

            BuildMuseumLecternPrefab();
            PrefabOrganizerTool.SyncPrefabRegistryAsset();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Archeology] Generated editable prefabs under Assets/Prefabs/ (Consumables, Artifacts, Fossils, Museum) and synced PrefabRegistry!");
        }

        private static void BuildTntPrefab()
        {
            string path = $"{ConsumablesFolder}/TNT.prefab";
            Material redMat = GetOrCreateMat("Consumable_TntRed.mat", new Color(0.84f, 0.12f, 0.10f, 1f), 0.25f, 0f);
            Material bandMat = GetOrCreateMat("Consumable_TntBand.mat", new Color(0.12f, 0.12f, 0.14f, 1f), 0.30f, 0.1f);
            Material fuseMat = GetOrCreateMat("Consumable_TntFuse.mat", new Color(0.85f, 0.76f, 0.52f, 1f), 0.10f, 0f);

            GameObject root = new GameObject("TNT");
            CapsuleCollider col = root.AddComponent<CapsuleCollider>();
            col.radius = 0.14f;
            col.height = 0.44f;

            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.8f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            root.AddComponent<TntProjectile>();

            // 3 bundled dynamite sticks
            Vector3[] offsets =
            {
                new Vector3(0f, 0f, 0.055f),
                new Vector3(-0.05f, 0f, -0.04f),
                new Vector3(0.05f, 0f, -0.04f)
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                CreateChildPart(PrimitiveType.Cylinder, $"Stick_{i + 1}", root.transform,
                    offsets[i], Vector3.zero, new Vector3(0.095f, 0.20f, 0.095f), redMat);
            }

            // Two black binding bands
            CreateChildPart(PrimitiveType.Cylinder, "BandTop", root.transform,
                new Vector3(0f, 0.09f, 0f), Vector3.zero, new Vector3(0.21f, 0.025f, 0.21f), bandMat);
            CreateChildPart(PrimitiveType.Cylinder, "BandBottom", root.transform,
                new Vector3(0f, -0.09f, 0f), Vector3.zero, new Vector3(0.21f, 0.025f, 0.21f), bandMat);

            // Top fuse cord
            CreateChildPart(PrimitiveType.Cylinder, "FuseCord", root.transform,
                new Vector3(0.02f, 0.24f, 0f), new Vector3(0f, 0f, -18f), new Vector3(0.022f, 0.08f, 0.022f), fuseMat);

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void BuildCaveFlarePrefab()
        {
            string path = $"{ConsumablesFolder}/CaveFlare.prefab";
            Material bodyMat = GetOrCreateMat("Consumable_FlareBody.mat", new Color(0.92f, 0.32f, 0.08f, 1f), 0.35f, 0.1f);
            Material capMat = GetOrCreateMat("Consumable_FlareTip.mat", new Color(1.0f, 0.80f, 0.22f, 1f), 0.85f, 0.2f);
            Material brassMat = GetOrCreateMat("Consumable_FlareBrass.mat", new Color(0.84f, 0.66f, 0.24f, 1f), 0.75f, 0.8f);

            GameObject root = new GameObject("CaveFlare");
            CapsuleCollider col = root.AddComponent<CapsuleCollider>();
            col.radius = 0.06f;
            col.height = 0.38f;

            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 0.4f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            root.AddComponent<CaveFlareProjectile>();

            CreateChildPart(PrimitiveType.Cylinder, "FlareTube", root.transform,
                Vector3.zero, Vector3.zero, new Vector3(0.08f, 0.16f, 0.08f), bodyMat);
            CreateChildPart(PrimitiveType.Cylinder, "BrassCollar", root.transform,
                new Vector3(0f, 0.13f, 0f), Vector3.zero, new Vector3(0.09f, 0.02f, 0.09f), brassMat);
            CreateChildPart(PrimitiveType.Sphere, "GlowingTip", root.transform,
                new Vector3(0f, 0.17f, 0f), Vector3.zero, new Vector3(0.085f, 0.085f, 0.085f), capMat);

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void BuildEspressoPrefab()
        {
            string path = $"{ConsumablesFolder}/Espresso.prefab";
            Material cupMat = GetOrCreateMat("Consumable_EspressoCup.mat", new Color(0.95f, 0.92f, 0.86f, 1f), 0.75f, 0.05f);
            Material coffeeMat = GetOrCreateMat("Consumable_EspressoCrema.mat", new Color(0.28f, 0.14f, 0.06f, 1f), 0.80f, 0f);
            Material goldMat = GetOrCreateMat("Consumable_EspressoGold.mat", new Color(0.88f, 0.68f, 0.22f, 1f), 0.80f, 0.85f);

            GameObject root = new GameObject("Espresso");
            CreateChildPart(PrimitiveType.Cylinder, "Saucer", root.transform,
                new Vector3(0f, -0.09f, 0f), Vector3.zero, new Vector3(0.26f, 0.015f, 0.26f), goldMat);
            CreateChildPart(PrimitiveType.Cylinder, "CupBody", root.transform,
                Vector3.zero, Vector3.zero, new Vector3(0.16f, 0.09f, 0.16f), cupMat);
            CreateChildPart(PrimitiveType.Cylinder, "CoffeeSurface", root.transform,
                new Vector3(0f, 0.075f, 0f), Vector3.zero, new Vector3(0.135f, 0.012f, 0.135f), coffeeMat);
            CreateChildPart(PrimitiveType.Cube, "CupHandle", root.transform,
                new Vector3(0.10f, 0f, 0f), Vector3.zero, new Vector3(0.06f, 0.09f, 0.025f), goldMat);

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void BuildArtifactRarityPrefab(ArtifactRarity rarity, PrimitiveType primitive, Vector3 scale, string baseName, bool addHalo)
        {
            string path = $"{ArtifactsFolder}/Artifact_{rarity}.prefab";
            Color col = CollectibleArtifact.GetRarityColor(rarity);
            float smoothness = rarity >= ArtifactRarity.Rare ? 0.72f : 0.35f;
            float metallic = rarity == ArtifactRarity.Legendary ? 0.85f : (rarity == ArtifactRarity.Epic ? 0.55f : 0.15f);
            Material mat = GetOrCreateMat($"Artifact_{rarity}.mat", col, smoothness, metallic);
            Material dirtMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Material/BreakableDirt.mat");

            GameObject root = GameObject.CreatePrimitive(primitive);
            root.name = $"Artifact_{rarity}";
            root.layer = 6;
            root.transform.localScale = scale;

            MeshRenderer mr = root.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;

            if (addHalo)
            {
                CreateChildPart(PrimitiveType.Cylinder, "LegendaryHalo", root.transform,
                    Vector3.zero, new Vector3(22f, 0f, 18f), new Vector3(1.42f, 0.045f, 1.42f), mat);
            }

            CollectibleArtifact art = root.AddComponent<CollectibleArtifact>();
            SerializedObject so = new SerializedObject(art);
            so.FindProperty("displayName").stringValue = $"{rarity} {baseName}";
            so.FindProperty("rarity").enumValueIndex = (int)rarity;
            so.FindProperty("preservePrefabMeshAndMaterial").boolValue = true;
            if (dirtMat != null)
                so.FindProperty("dirtMaterial").objectReferenceValue = dirtMat;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void BuildDinosaurBonePrefab(DinosaurSpecies species, string defaultName, Vector3 scale, Color boneColor)
        {
            string path = $"{FossilsFolder}/Bone_{species}.prefab";
            Material mat = GetOrCreateMat($"Bone_{species}.mat", boneColor, 0.25f, 0.05f);
            Material toothMat = GetOrCreateMat("Bone_ToothWhite.mat", new Color(0.98f, 0.97f, 0.92f, 1f), 0.70f, 0.05f);
            Material dirtMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Material/BreakableDirt.mat");

            GameObject root;
            if (species == DinosaurSpecies.TRex)
            {
                // T-Rex: Thick curved fossilized Jawbone with 4 jagged ivory fangs!
                root = GameObject.CreatePrimitive(PrimitiveType.Cube);
                root.name = "Bone_TRex";
                root.transform.localScale = scale;
                root.GetComponent<MeshRenderer>().sharedMaterial = mat;

                // Replace root cube visual with jaw proportions via child parts, keeping root collider clean
                root.GetComponent<MeshRenderer>().enabled = false;
                CreateChildPart(PrimitiveType.Cube, "JawMain", root.transform, new Vector3(0f, -0.10f, 0f), new Vector3(0f, 0f, 6f), new Vector3(1.15f, 0.34f, 0.42f), mat);
                CreateChildPart(PrimitiveType.Cube, "JawHinge", root.transform, new Vector3(-0.46f, 0.14f, 0f), new Vector3(0f, 0f, 28f), new Vector3(0.42f, 0.44f, 0.38f), mat);
                CreateChildPart(PrimitiveType.Cylinder, "Fang_1", root.transform, new Vector3(-0.18f, 0.22f, 0.11f), new Vector3(0f, 0f, -8f), new Vector3(0.11f, 0.22f, 0.11f), toothMat);
                CreateChildPart(PrimitiveType.Cylinder, "Fang_2", root.transform, new Vector3(0.06f, 0.25f, -0.10f), new Vector3(0f, 0f, -5f), new Vector3(0.12f, 0.26f, 0.12f), toothMat);
                CreateChildPart(PrimitiveType.Cylinder, "Fang_3", root.transform, new Vector3(0.28f, 0.22f, 0.10f), new Vector3(0f, 0f, -10f), new Vector3(0.11f, 0.22f, 0.11f), toothMat);
                CreateChildPart(PrimitiveType.Cylinder, "Fang_4", root.transform, new Vector3(0.48f, 0.18f, -0.06f), new Vector3(0f, 0f, -14f), new Vector3(0.09f, 0.18f, 0.09f), toothMat);
            }
            else if (species == DinosaurSpecies.Triceratops)
            {
                // Triceratops: Sweeping curved Brow Horn mounted on a scalloped bony frill crest!
                root = GameObject.CreatePrimitive(PrimitiveType.Cube);
                root.name = "Bone_Triceratops";
                root.transform.localScale = scale;
                root.GetComponent<MeshRenderer>().enabled = false;

                CreateChildPart(PrimitiveType.Cylinder, "FrillShieldBase", root.transform, new Vector3(0f, -0.26f, -0.12f), new Vector3(32f, 0f, 0f), new Vector3(0.92f, 0.14f, 0.72f), mat);
                CreateChildPart(PrimitiveType.Cylinder, "HornBase", root.transform, new Vector3(0f, 0.04f, 0.08f), new Vector3(28f, 0f, 0f), new Vector3(0.32f, 0.34f, 0.32f), mat);
                CreateChildPart(PrimitiveType.Cylinder, "HornMid", root.transform, new Vector3(0f, 0.32f, 0.26f), new Vector3(44f, 0f, 0f), new Vector3(0.22f, 0.32f, 0.22f), mat);
                CreateChildPart(PrimitiveType.Cylinder, "HornTip", root.transform, new Vector3(0f, 0.54f, 0.48f), new Vector3(58f, 0f, 0f), new Vector3(0.11f, 0.24f, 0.11f), toothMat);
            }
            else
            {
                // Velociraptor: Iconic razor-curved Sickle Claw & slender toe knuckle!
                root = GameObject.CreatePrimitive(PrimitiveType.Cube);
                root.name = "Bone_Velociraptor";
                root.transform.localScale = scale;
                root.GetComponent<MeshRenderer>().enabled = false;

                CreateChildPart(PrimitiveType.Sphere, "ToeKnuckle", root.transform, new Vector3(0f, -0.20f, -0.26f), Vector3.zero, new Vector3(0.36f, 0.34f, 0.42f), mat);
                CreateChildPart(PrimitiveType.Cube, "ClawBase", root.transform, new Vector3(0f, 0.05f, -0.05f), new Vector3(-32f, 0f, 0f), new Vector3(0.14f, 0.42f, 0.32f), mat);
                CreateChildPart(PrimitiveType.Cube, "ClawCurve", root.transform, new Vector3(0f, 0.28f, 0.22f), new Vector3(-68f, 0f, 0f), new Vector3(0.11f, 0.42f, 0.22f), toothMat);
                CreateChildPart(PrimitiveType.Cube, "ClawTip", root.transform, new Vector3(0f, 0.18f, 0.48f), new Vector3(-118f, 0f, 0f), new Vector3(0.08f, 0.34f, 0.14f), toothMat);
            }

            root.layer = 6;

            CollectibleArtifact art = root.AddComponent<CollectibleArtifact>();
            SerializedObject so = new SerializedObject(art);
            so.FindProperty("displayName").stringValue = defaultName;
            so.FindProperty("dinoSpecies").enumValueIndex = (int)species;
            so.FindProperty("rarity").enumValueIndex = (int)(species == DinosaurSpecies.TRex ? ArtifactRarity.Legendary : (species == DinosaurSpecies.Triceratops ? ArtifactRarity.Epic : ArtifactRarity.Rare));
            so.FindProperty("preservePrefabMeshAndMaterial").boolValue = true;
            if (dirtMat != null)
                so.FindProperty("dirtMaterial").objectReferenceValue = dirtMat;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void BuildRareDinosaurBonePrefab(DinosaurSpecies species, string defaultName, Vector3 scale, Color accentColor)
        {
            string path = $"{FossilsFolder}/RareBone_{species}.prefab";
            Material goldMat = GetOrCreateMat($"RareBone_{species}.mat", accentColor, 0.82f, 0.85f);
            Material gemMat = GetOrCreateMat("RareBone_GemCore.mat", new Color(0.98f, 0.30f, 0.68f, 1f), 0.92f, 0.25f);
            Material dirtMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Material/BreakableDirt.mat");

            GameObject root = GameObject.CreatePrimitive(PrimitiveType.Cube);
            root.name = $"RareBone_{species}";
            root.layer = 6;
            root.transform.localScale = scale;
            root.GetComponent<MeshRenderer>().enabled = false;

            if (species == DinosaurSpecies.TRex)
            {
                // Apex Golden T-Rex Crown Skull Core
                CreateChildPart(PrimitiveType.Cube, "ApexCranium", root.transform, new Vector3(0f, 0.12f, -0.08f), new Vector3(8f, 0f, 0f), new Vector3(0.88f, 0.64f, 0.92f), goldMat);
                CreateChildPart(PrimitiveType.Cube, "ApexSnout", root.transform, new Vector3(0f, 0.04f, 0.52f), new Vector3(12f, 0f, 0f), new Vector3(0.62f, 0.42f, 0.65f), goldMat);
                CreateChildPart(PrimitiveType.Sphere, "EmberEyeGemL", root.transform, new Vector3(-0.38f, 0.24f, 0.18f), Vector3.zero, Vector3.one * 0.24f, gemMat);
                CreateChildPart(PrimitiveType.Sphere, "EmberEyeGemR", root.transform, new Vector3(0.38f, 0.24f, 0.18f), Vector3.zero, Vector3.one * 0.24f, gemMat);
                CreateChildPart(PrimitiveType.Cylinder, "CrownHalo", root.transform, new Vector3(0f, 0.48f, -0.06f), Vector3.zero, new Vector3(0.75f, 0.06f, 0.75f), goldMat);
            }
            else if (species == DinosaurSpecies.Triceratops)
            {
                // Royal Tri-Horned Golden Frill Crown
                CreateChildPart(PrimitiveType.Cylinder, "RoyalFrill", root.transform, new Vector3(0f, 0.10f, -0.25f), new Vector3(48f, 0f, 0f), new Vector3(1.18f, 0.12f, 0.95f), goldMat);
                CreateChildPart(PrimitiveType.Cylinder, "GoldHornL", root.transform, new Vector3(-0.36f, 0.24f, 0.34f), new Vector3(60f, -14f, 0f), new Vector3(0.14f, 0.55f, 0.14f), goldMat);
                CreateChildPart(PrimitiveType.Cylinder, "GoldHornR", root.transform, new Vector3(0.36f, 0.24f, 0.34f), new Vector3(60f, 14f, 0f), new Vector3(0.14f, 0.55f, 0.14f), goldMat);
                CreateChildPart(PrimitiveType.Cylinder, "GoldNoseHorn", root.transform, new Vector3(0f, -0.08f, 0.54f), new Vector3(36f, 0f, 0f), new Vector3(0.13f, 0.28f, 0.13f), goldMat);
                CreateChildPart(PrimitiveType.Sphere, "CrownGem", root.transform, new Vector3(0f, 0.28f, -0.04f), Vector3.zero, Vector3.one * 0.28f, gemMat);
            }
            else
            {
                // Alpha Raptor Skull & Twin Golden Sickle Talons
                CreateChildPart(PrimitiveType.Cube, "AlphaSkull", root.transform, new Vector3(0f, 0.10f, 0.08f), new Vector3(10f, 0f, 0f), new Vector3(0.56f, 0.42f, 0.96f), goldMat);
                CreateChildPart(PrimitiveType.Cube, "TwinTalonL", root.transform, new Vector3(-0.34f, -0.14f, 0.22f), new Vector3(-55f, 0f, 0f), new Vector3(0.11f, 0.56f, 0.18f), goldMat);
                CreateChildPart(PrimitiveType.Cube, "TwinTalonR", root.transform, new Vector3(0.34f, -0.14f, 0.22f), new Vector3(-55f, 0f, 0f), new Vector3(0.11f, 0.56f, 0.18f), goldMat);
                CreateChildPart(PrimitiveType.Sphere, "AlphaCrestGem", root.transform, new Vector3(0f, 0.34f, 0.05f), Vector3.zero, Vector3.one * 0.26f, gemMat);
            }

            CollectibleArtifact art = root.AddComponent<CollectibleArtifact>();
            SerializedObject so = new SerializedObject(art);
            so.FindProperty("displayName").stringValue = defaultName;
            so.FindProperty("dinoSpecies").enumValueIndex = (int)species;
            so.FindProperty("isRareDinoBone").boolValue = true;
            so.FindProperty("rarity").enumValueIndex = (int)ArtifactRarity.Legendary;
            so.FindProperty("preservePrefabMeshAndMaterial").boolValue = true;
            if (dirtMat != null)
                so.FindProperty("dirtMaterial").objectReferenceValue = dirtMat;
            so.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void BuildMuseumLecternPrefab()
        {
            string path = $"{MuseumFolder}/MuseumLectern.prefab";
            Material woodMat = GetOrCreateMat("Museum_LecternWood.mat", new Color(0.30f, 0.17f, 0.09f, 1f), 0.38f, 0.05f);
            Material brassMat = GetOrCreateMat("Museum_LecternBrass.mat", new Color(0.88f, 0.70f, 0.25f, 1f), 0.75f, 0.85f);

            GameObject root = new GameObject("MuseumLectern");
            BoxCollider col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.72f, 0f);
            col.size = new Vector3(1.15f, 1.45f, 0.85f);

            CreateChildPart(PrimitiveType.Cube, "LecternBase", root.transform, new Vector3(0f, 0.06f, 0f), Vector3.zero, new Vector3(0.76f, 0.12f, 0.56f), woodMat);
            CreateChildPart(PrimitiveType.Cube, "LecternBaseTrim", root.transform, new Vector3(0f, 0.13f, 0f), Vector3.zero, new Vector3(0.66f, 0.04f, 0.46f), brassMat);
            CreateChildPart(PrimitiveType.Cube, "LecternPost", root.transform, new Vector3(0f, 0.58f, 0f), Vector3.zero, new Vector3(0.28f, 0.90f, 0.24f), woodMat);
            CreateChildPart(PrimitiveType.Cube, "LecternCollar", root.transform, new Vector3(0f, 1.00f, 0f), Vector3.zero, new Vector3(0.36f, 0.06f, 0.30f), brassMat);

            GameObject deskPivot = new GameObject("DeskPivot");
            deskPivot.transform.SetParent(root.transform, false);
            deskPivot.transform.localPosition = new Vector3(0f, 1.12f, 0.04f);
            deskPivot.transform.localRotation = Quaternion.Euler(36f, 0f, 0f);

            CreateChildPart(PrimitiveType.Cube, "DeskBoard", deskPivot.transform, Vector3.zero, Vector3.zero, new Vector3(1.12f, 0.07f, 0.68f), woodMat);
            CreateChildPart(PrimitiveType.Cube, "DeskBrassFrame", deskPivot.transform, new Vector3(0f, 0.01f, 0f), Vector3.zero, new Vector3(1.16f, 0.045f, 0.72f), brassMat);
            CreateChildPart(PrimitiveType.Cube, "DeskLip", deskPivot.transform, new Vector3(0f, 0.055f, 0.33f), Vector3.zero, new Vector3(1.14f, 0.05f, 0.045f), brassMat);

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
            CreateLecternText("Title", bgObj.transform, font, "DINOSAUR EXHIBIT", 32, new Color(0.98f, 0.84f, 0.42f, 1f), new Vector2(0f, 0.56f), new Vector2(1f, 0.96f));
            CreateLecternText("Count", bgObj.transform, font, "NORMAL: 0/90  •  RARE: 0/10", 24, new Color(0.96f, 0.90f, 0.74f, 1f), new Vector2(0f, 0.08f), new Vector2(1f, 0.54f));

            PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
        }

        private static void CreateLecternText(string name, Transform parent, Font font, string content, int size, Color col, Vector2 minA, Vector2 maxA)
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
        }

        private static void CreateChildPart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;
        }

        private static Material GetOrCreateMat(string fileName, Color color, float smoothness, float metallic)
        {
            string path = $"{MaterialsFolder}/{fileName}";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            EditorUtility.SetDirty(mat);
            return mat;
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
