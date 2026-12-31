#if UNITY_EDITOR
using System.IO;
using Archeology.Artifacts;
using Archeology.Mining;
using UnityEditor;
using UnityEngine;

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
        private const string ConsumablesFolder = "Assets/Resources/Consumables";
        private const string ArtifactsFolder = "Assets/Resources/Artifacts";
        private const string MaterialsFolder = "Assets/Prefabs/Materials";
        private const string VersionKey = "Archeology_ExpeditionPrefabs_v2";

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
                           !File.Exists($"{ArtifactsFolder}/Artifact_Legendary.prefab");

            if (missing)
            {
                GenerateAllPrefabs();
                EditorPrefs.SetBool(VersionKey, true);
            }
        }

        [MenuItem("Tools/Archeology/Generate Consumable & Artifact Rarity Prefabs")]
        public static void GenerateAllPrefabs()
        {
            EnsureFolder(MaterialsFolder);
            EnsureFolder(ConsumablesFolder);
            EnsureFolder(ArtifactsFolder);

            BuildTntPrefab();
            BuildCaveFlarePrefab();
            BuildEspressoPrefab();

            BuildArtifactRarityPrefab(ArtifactRarity.Common, PrimitiveType.Cube, new Vector3(0.45f, 0.45f, 0.45f), "Clay Tablet", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Uncommon, PrimitiveType.Cylinder, new Vector3(0.42f, 0.42f, 0.42f), "Jade Idol", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Rare, PrimitiveType.Capsule, new Vector3(0.40f, 0.40f, 0.40f), "Sapphire Relic", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Epic, PrimitiveType.Sphere, new Vector3(0.46f, 0.46f, 0.46f), "Amethyst Crown", false);
            BuildArtifactRarityPrefab(ArtifactRarity.Legendary, PrimitiveType.Sphere, new Vector3(0.48f, 0.48f, 0.48f), "Golden Sun Artifact", true);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Archeology] Generated editable prefabs in Assets/Resources/Consumables/ (TNT, CaveFlare, Espresso) and Assets/Resources/Artifacts/ (Common..Legendary)!");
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
