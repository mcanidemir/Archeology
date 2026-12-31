using System.Collections.Generic;
using System.IO;
using Archeology.Artifacts;
using Archeology.Mining;
using Archeology.Shop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Archeology.Museum.Editor
{
    /// <summary>
    /// Modular Unity Editor builder for the Grand Archeology Museum:
    /// - Generates procedural tileable URP Limestone, Veined Marble, Travertine, Iron, Brass, and Glass materials
    /// - Generates standalone swappable modular prefabs (ClassicalColumn, MarketStall)
    /// - Builds the full Musée d'Orsay + AMNH museum, 2-story branching wings with golden exhibit frames,
    ///   and the 12-square North Excavation Courtyard (4 Market Stalls + flush connected Dig Pit).
    /// </summary>
    [InitializeOnLoad]
    public static class GrandMuseumBuilder
    {
        private const string ConfigPath = "Assets/Museum/DefaultMuseumConfig.asset";
        private const string PitDepth100mVersionKey = "Archeology_PitDepth100mExpanded_v1";

        static GrandMuseumBuilder()
        {
            EditorApplication.delayCall += EnsureExistingScenePitIs100mDeep;
        }

        private static void EnsureExistingScenePitIs100mDeep()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorPrefs.GetBool(PitDepth100mVersionKey, false))
                return;

            ApplyPitDepth100mToActiveScene();
            EditorPrefs.SetBool(PitDepth100mVersionKey, true);
        }

        [MenuItem("Tools/Archeology/Expand Courtyard Dig Pit to 100m Deep & Outer Walls")]
        public static void ApplyPitDepth100mToActiveScene()
        {
            const float digDepth = 100.0f;
            const float digW = 21.5f;      // X = -2.5 .. +19.0 (flush to East outer wall!)
            const float digD = 32.45f;     // Z = 35.0 .. +67.45 (flush to North outer wall!)
            const float digCenterX = 8.25f;
            const float digCenterZ = 51.225f;
            bool modified = false;

            // Hide old narrow East & North walkways/curbs so dirt fills flush to the outer walls
            string[] disableNames = { "CourtyardFloor_EastEdge", "CourtyardFloor_NorthEdge", "Curb_East", "Curb_North" };
            for (int i = 0; i < disableNames.Length; i++)
            {
                GameObject obj = GameObject.Find(disableNames[i]);
                if (obj != null && obj.activeSelf)
                {
                    obj.SetActive(false);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
                    modified = true;
                }
            }

            // Update South & West curbs to match expanded pit span
            GameObject curbSouth = GameObject.Find("Curb_South");
            if (curbSouth != null)
            {
                curbSouth.transform.localPosition = new Vector3(digCenterX, 0.30f, 34.80f);
                curbSouth.transform.localScale = new Vector3(digW + 0.6f, 0.24f, 0.35f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(curbSouth.transform);
                modified = true;
            }
            GameObject curbWest = GameObject.Find("Curb_West");
            if (curbWest != null)
            {
                curbWest.transform.localPosition = new Vector3(-2.70f, 0.30f, digCenterZ);
                curbWest.transform.localScale = new Vector3(0.35f, 0.24f, digD + 0.6f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(curbWest.transform);
                modified = true;
            }

            GameObject bedrock = GameObject.Find("DigPit_BedrockFloor");
            if (bedrock != null)
            {
                bedrock.transform.localPosition = new Vector3(digCenterX, -digDepth, digCenterZ);
                bedrock.transform.localScale = new Vector3(digW + 2.0f, 0.4f, digD + 2.0f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(bedrock.transform);
                modified = true;
            }

            UpdateWall("DigPitWall_West",  new Vector3(-2.75f, 0.20f - digDepth * 0.5f, digCenterZ), new Vector3(0.5f, digDepth + 0.4f, digD + 0.6f), ref modified);
            UpdateWall("DigPitWall_East",  new Vector3(19.25f, 0.20f - digDepth * 0.5f, digCenterZ), new Vector3(0.5f, digDepth + 0.4f, digD + 0.6f), ref modified);
            UpdateWall("DigPitWall_South", new Vector3(digCenterX, 0.20f - digDepth * 0.5f, 34.75f), new Vector3(digW + 1.0f, digDepth + 0.4f, 0.5f), ref modified);
            UpdateWall("DigPitWall_North", new Vector3(digCenterX, 0.20f - digDepth * 0.5f, 67.70f), new Vector3(digW + 1.0f, digDepth + 0.4f, 0.5f), ref modified);

            GameObject dirtObj = GameObject.Find("CourtyardDigSite_Main");
            if (dirtObj != null)
            {
                dirtObj.transform.localPosition = new Vector3(digCenterX, 0.20f - digDepth, digCenterZ);
                PrefabUtility.RecordPrefabInstancePropertyModifications(dirtObj.transform);

                DiggableDirtPatch dirtComp = dirtObj.GetComponent<DiggableDirtPatch>();
                if (dirtComp != null)
                {
                    SerializedObject so = new SerializedObject(dirtComp);
                    if (so.FindProperty("width") != null) so.FindProperty("width").floatValue = digW + 0.4f;
                    if (so.FindProperty("length") != null) so.FindProperty("length").floatValue = digD + 0.4f;
                    if (so.FindProperty("height") != null) so.FindProperty("height").floatValue = digDepth;
                    if (so.FindProperty("voxelSize") != null) so.FindProperty("voxelSize").floatValue = 0.80f;
                    if (so.FindProperty("chunksPerAxis") != null) so.FindProperty("chunksPerAxis").intValue = 4;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(dirtComp);
                    dirtComp.ResetDirt();
                }
                modified = true;
            }

            if (modified)
            {
                UnityEngine.SceneManagement.Scene scene = EditorSceneManager.GetActiveScene();
                if (scene.IsValid())
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                }
                Debug.Log("[Archeology] Expanded Courtyard Dig Pit to 100m deep and flush to the East & North outer walls!");
            }
        }

        private static void UpdateWall(string wallName, Vector3 pos, Vector3 scale, ref bool modified)
        {
            GameObject wall = GameObject.Find(wallName);
            if (wall != null)
            {
                wall.transform.localPosition = pos;
                wall.transform.localScale = scale;
                PrefabUtility.RecordPrefabInstancePropertyModifications(wall.transform);
                modified = true;
            }
        }
        private const string MaterialsFolder = "Assets/Material/Museum";
        private const string TexturesFolder = "Assets/Material/Museum/Textures";
        private const string PrefabsFolder = "Assets/Prefabs/Museum";
        private const string MeshesFolder = "Assets/Museum/GeneratedMeshes";
        private const string MuseumRootName = "GrandMuseum";

        [MenuItem("Tools/Archeology/Build Grand Museum in Scene", priority = 10)]
        public static void BuildGrandMuseumInScene()
        {
            MuseumLayoutConfig config = EnsureConfigAndAssets();
            BuildFromConfig(config);
        }

        [MenuItem("Tools/Archeology/Rebuild Museum Materials & Modular Prefabs", priority = 11)]
        public static void RebuildAssetsOnly()
        {
            MuseumLayoutConfig config = EnsureConfigAndAssets(forceRegenerateAssets: true);
            EditorUtility.FocusProjectWindow();
            Selection.activeObject = config;
            Debug.Log("[GrandMuseumBuilder] Regenerated museum materials, procedural meshes, and modular prefabs.");
        }

        public static MuseumLayoutConfig EnsureConfigAndAssets(bool forceRegenerateAssets = false)
        {
            EnsureFolder("Assets/Museum");
            EnsureFolder(MaterialsFolder);
            EnsureFolder(TexturesFolder);
            EnsureFolder(PrefabsFolder);
            EnsureFolder(MeshesFolder);

            MuseumLayoutConfig config = AssetDatabase.LoadAssetAtPath<MuseumLayoutConfig>(ConfigPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<MuseumLayoutConfig>();
                AssetDatabase.CreateAsset(config, ConfigPath);
            }

            // Generate procedural URP materials (Warm Parisian Limestone + Veined Carrara Marble)
            if (forceRegenerateAssets || config.limestoneMain == null)
                config.limestoneMain = CreateOrLoadStoneMaterial("Museum_LimestoneMain", new Color(0.89f, 0.83f, 0.72f), 0.18f, 0f, true, false);
            if (forceRegenerateAssets || config.limestoneTrim == null)
                config.limestoneTrim = CreateOrLoadStoneMaterial("Museum_LimestoneTrim", new Color(0.80f, 0.73f, 0.60f), 0.22f, 0f, true, false);
            if (forceRegenerateAssets || config.marbleFloor == null)
                config.marbleFloor = CreateOrLoadStoneMaterial("Museum_MarbleFloor", new Color(0.93f, 0.90f, 0.83f), 0.62f, 0f, false, true);
            if (forceRegenerateAssets || config.travertineRoad == null)
                config.travertineRoad = CreateOrLoadStoneMaterial("Museum_TravertineRoad", new Color(0.75f, 0.64f, 0.47f), 0.35f, 0f, true, false);
            if (forceRegenerateAssets || config.wroughtIron == null)
                config.wroughtIron = CreateSimpleUrpMaterial("Museum_WroughtIron", new Color(0.20f, 0.22f, 0.25f), 0.45f, 0.82f, false);
            if (forceRegenerateAssets || config.gildedBrass == null)
                config.gildedBrass = CreateSimpleUrpMaterial("Museum_GildedBrass", new Color(0.88f, 0.70f, 0.27f), 0.78f, 0.88f, false);
            if (forceRegenerateAssets || config.skylightGlass == null)
                config.skylightGlass = CreateSimpleUrpMaterial("Museum_SkylightGlass", new Color(0.72f, 0.86f, 0.95f, 0.34f), 0.92f, 0.05f, true);
            if (forceRegenerateAssets || config.courtyardSand == null)
                config.courtyardSand = CreateOrLoadStoneMaterial("Museum_CourtyardSand", new Color(0.76f, 0.64f, 0.46f), 0.08f, 0f, false, false);
            if (forceRegenerateAssets || config.woodTimber == null)
                config.woodTimber = CreateSimpleUrpMaterial("Museum_WoodTimber", new Color(0.45f, 0.28f, 0.15f), 0.22f, 0f, false);

            if (forceRegenerateAssets || config.marketAwningMaterials == null || config.marketAwningMaterials.Length < 4)
            {
                config.marketAwningMaterials = new[]
                {
                    CreateSimpleUrpMaterial("Museum_AwningCrimson", new Color(0.64f, 0.20f, 0.16f), 0.12f, 0f, false),
                    CreateSimpleUrpMaterial("Museum_AwningSlate",   new Color(0.22f, 0.44f, 0.56f), 0.12f, 0f, false),
                    CreateSimpleUrpMaterial("Museum_AwningOchre",   new Color(0.72f, 0.54f, 0.22f), 0.12f, 0f, false),
                    CreateSimpleUrpMaterial("Museum_AwningOlive",   new Color(0.26f, 0.48f, 0.32f), 0.12f, 0f, false)
                };
            }

            // Generate standalone swappable modular prefabs
            if (forceRegenerateAssets || config.columnPrefab == null)
                config.columnPrefab = CreateClassicalColumnPrefab(config);
            if (forceRegenerateAssets || config.marketStallPrefab == null)
                config.marketStallPrefab = CreateMarketStallPrefab(config);

            // Auto-wire existing gameplay prefabs
            if (config.displayPedestalPrefab == null)
                config.displayPedestalPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Excavation/Pedestal.prefab")
                    ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Pedestal.prefab");
            if (config.cleaningStationPrefab == null)
                config.cleaningStationPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Excavation/CleaningStation.prefab")
                    ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/CleaningStation.prefab");
            if (config.diggableDirtPatchPrefab == null)
                config.diggableDirtPatchPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Excavation/DiggableDirtPatch.prefab")
                    ?? AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/DiggableDirtPatch.prefab");

            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return config;
        }

        public static void BuildFromConfig(MuseumLayoutConfig cfg)
        {
            // Remove previous GrandMuseum instance if rebuilding
            GameObject existing = GameObject.Find(MuseumRootName);
            if (existing != null)
                Object.DestroyImmediate(existing);

            // Disable legacy standalone flat Plane / old test props if present so they don't overlap the museum
            DisableLegacyTestObject("Plane");
            DisableLegacyTestObject("DiggableDirtPatch");
            DisableLegacyTestObject("CleaningStation");
            DisableLegacyTestObject("Pedestal");

            GameObject root = new GameObject(MuseumRootName);
            root.transform.position = cfg.museumOrigin;
            Undo.RegisterCreatedObjectUndo(root, "Build Grand Museum");

            Mesh semicircleMesh = CreateOrLoadSemicircleMesh("Museum_SemicircleLunette", 14.3f, 1.2f, 28);
            Mesh vaultRibMesh = CreateOrLoadVaultRibMesh("Museum_VaultRib", 14.3f, 0.68f, 0.55f, 24);
            Mesh vaultGlassMesh = CreateOrLoadVaultGlassMesh("Museum_VaultGlass", 14.45f, 47.6f, 24);
            Mesh domeMesh = CreateOrLoadDomeMesh("Museum_RotundaDome", 12.6f, 8.2f, 10, 24);
            Mesh cupolaMesh = CreateOrLoadDomeMesh("Museum_RotundaCupola", 2.5f, 1.6f, 5, 16);

            BuildGrandNave(root.transform, cfg, semicircleMesh, vaultRibMesh, vaultGlassMesh);
            BuildSouthRotunda(root.transform, cfg, domeMesh, cupolaMesh);
            BuildBranchingWings(root.transform, cfg);
            BuildNorthCourtyardAndMarket(root.transform, cfg);

            // Save a standalone editable GrandMuseum.prefab as well
            string prefabOut = $"{PrefabsFolder}/GrandMuseum.prefab";
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, prefabOut, InteractionMode.AutomatedAction);

            if (cfg.repositionPlayerAndSpawns)
            {
                RepositionPlayerAndSpawns(cfg.museumOrigin);
            }

            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Selection.activeGameObject = root;
            Debug.Log($"[GrandMuseumBuilder] Built Grand Museum in scene and saved prefab to {prefabOut}.");
        }

        #region Section Builders

        private static void BuildGrandNave(Transform parent, MuseumLayoutConfig cfg, Mesh semicircleMesh, Mesh vaultRibMesh, Mesh vaultGlassMesh)
        {
            Transform nave = CreateGroup("01_GrandNave", parent);

            // Main marble floor (walkable Layer 6)
            CreateBox("MarbleFloor", nave, new Vector3(0f, 0.16f, 0f), new Vector3(28f, 0.32f, 48f), cfg.marbleFloor, cfg.walkableGroundLayer, true);

            // Unbroken Travertine promenade road leading to Dig Courtyard + framing the open T-Rex Hero Exhibit bay
            CreateBox("Road_South", nave, new Vector3(0f, 0.33f, -17.5f), new Vector3(5.4f, 0.04f, 13.5f), cfg.travertineRoad, cfg.walkableGroundLayer, false);
            CreateBox("Road_North", nave, new Vector3(0f, 0.33f, 17.5f), new Vector3(5.4f, 0.04f, 13.5f), cfg.travertineRoad, cfg.walkableGroundLayer, false);
            CreateBox("Road_WestSide", nave, new Vector3(-7.5f, 0.33f, 0f), new Vector3(2.6f, 0.04f, 22f), cfg.travertineRoad, cfg.walkableGroundLayer, false);
            CreateBox("Road_EastSide", nave, new Vector3(7.5f, 0.33f, 0f), new Vector3(2.6f, 0.04f, 22f), cfg.travertineRoad, cfg.walkableGroundLayer, false);

            // Open Center T-Rex / Hero Exhibit Golden Floor Frame
            BuildGoldenFloorFrame("HeroExhibitFrame_Center", nave, new Vector3(0f, 0.35f, 0f), cfg.heroExhibitFrameSize.x, cfg.heroExhibitFrameSize.y, 0.35f, cfg.gildedBrass);

            // Colonnade Columns (no interior arches!) + Structural Outer Piers
            Transform cols = CreateGroup("Colonnade", nave);
            for (int z = -20; z <= 20; z += 8)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    PlaceColumn(cols, cfg, new Vector3(s * 10.0f, 0.32f, z), 5.1f, 1.0f);
                    PlaceColumn(cols, cfg, new Vector3(s * 10.6f, 5.65f, z), 4.75f, 0.82f);
                    CreateBox($"Pier_{(s < 0 ? "W" : "E")}_{z}", cols, new Vector3(s * 13.8f, 6.45f, z), new Vector3(1.4f, 12.7f, 1.6f), cfg.limestoneTrim, 0, true);
                }
            }

            // Solid, sealed exterior Nave walls (exact openings for West/East Wings Z = -8..8)
            Transform walls = CreateGroup("ExteriorWalls", nave);
            for (int s = -1; s <= 1; s += 2)
            {
                string sideName = s < 0 ? "West" : "East";
                CreateBox($"{sideName}Wall_South", walls, new Vector3(s * 14.3f, 6.45f, -16.25f), new Vector3(1.0f, 12.7f, 16.5f), cfg.limestoneMain, 0, true);
                CreateBox($"{sideName}Wall_North", walls, new Vector3(s * 14.3f, 6.45f, 16.25f), new Vector3(1.0f, 12.7f, 16.5f), cfg.limestoneMain, 0, true);
                CreateBox($"{sideName}Wall_WingHeader", walls, new Vector3(s * 14.3f, 11.7f, 0f), new Vector3(1.0f, 2.2f, 16.6f), cfg.limestoneMain, 0, true);
                CreateBox($"{sideName}UpperCornice", walls, new Vector3(s * 13.8f, 12.85f, 0f), new Vector3(2.2f, 0.65f, 48.5f), cfg.limestoneTrim, 0, false);
            }

            // Floor 2 Mezzanine & Floor 3 Clerestory Balconies + Brass-Topped Balustrades
            Transform balconies = CreateGroup("Balconies", nave);
            for (int s = -1; s <= 1; s += 2)
            {
                string sideName = s < 0 ? "West" : "East";
                CreateBox($"Floor2_{sideName}", balconies, new Vector3(s * 11.7f, 5.45f, 0f), new Vector3(4.8f, 0.48f, 47f), cfg.marbleFloor, cfg.walkableGroundLayer, true);
                CreateBox($"Floor2Rail_{sideName}", balconies, new Vector3(s * 9.35f, 6.55f, 0f), new Vector3(0.36f, 0.14f, 47f), cfg.gildedBrass, 0, true);
                // Invisible low collision rail so players don't accidentally walk off balcony edge
                CreateBox($"Floor2Barrier_{sideName}", balconies, new Vector3(s * 9.35f, 6.1f, 0f), new Vector3(0.28f, 0.85f, 47f), cfg.limestoneTrim, 0, true);

                CreateBox($"Floor3_{sideName}", balconies, new Vector3(s * 12.4f, 10.5f, 0f), new Vector3(3.4f, 0.45f, 47f), cfg.limestoneMain, cfg.walkableGroundLayer, true);
                CreateBox($"Floor3Rail_{sideName}", balconies, new Vector3(s * 10.75f, 11.45f, 0f), new Vector3(0.32f, 0.12f, 47f), cfg.gildedBrass, 0, true);
            }

            // Twin Symmetrical Carved Marble Staircases at South end of Nave (keeping central road open!)
            Transform stairs = CreateGroup("TwinStaircases", nave);
            for (int s = -1; s <= 1; s += 2)
            {
                string sideName = s < 0 ? "West" : "East";
                for (int step = 0; step < 14; step++)
                {
                    float sy = 0.35f + step * 0.37f;
                    float sz = -14.5f - step * 0.55f;
                    CreateBox($"Step_{sideName}_{step}", stairs, new Vector3(s * 7.6f, sy, sz), new Vector3(2.8f, 0.38f, 0.65f), cfg.marbleFloor, cfg.walkableGroundLayer, true);
                }
                CreateBox($"StairWallInner_{sideName}", stairs, new Vector3(s * 6.1f, 2.7f, -18.2f), new Vector3(0.35f, 4.8f, 8.2f), cfg.limestoneTrim, 0, true);
                CreateBox($"StairWallOuter_{sideName}", stairs, new Vector3(s * 9.1f, 2.7f, -18.2f), new Vector3(0.35f, 4.8f, 8.2f), cfg.limestoneTrim, 0, true);
                CreateBox($"UpperLanding_{sideName}", stairs, new Vector3(s * 9.6f, 5.45f, -22.2f), new Vector3(6.8f, 0.48f, 3.4f), cfg.marbleFloor, cfg.walkableGroundLayer, true);
            }

            // Semicircular Clock Walls on BOTH North (Z = +24) and South (Z = -24) Ends
            BuildVaultEndClockWall("NorthClockWall", nave, cfg, semicircleMesh, 24.0f, -1f);
            BuildVaultEndClockWall("SouthClockWall", nave, cfg, semicircleMesh, -24.0f, 1f);

            // Vaulted Wrought-Iron Skylight Ribs & Translucent Glass Barrel Vault
            Transform roof = CreateGroup("VaultedSkylightRoof", nave);
            for (float z = -22f; z <= 22.1f; z += 4.4f)
            {
                CreateMeshObject($"VaultRib_{z:0.0}", roof, vaultRibMesh, new Vector3(0f, 12.7f, z), cfg.wroughtIron, false);
            }
            CreateMeshObject("SkylightGlassVault", roof, vaultGlassMesh, new Vector3(0f, 12.7f, 0f), cfg.skylightGlass, false);

            // Separated Display Pedestals tucked along the outer Nave arcades & Floor 2 balconies
            Transform pedestals = CreateGroup("NavePedestals", nave);
            float[] groundZ = { -12f, 12f, 18f };
            foreach (float z in groundZ)
            {
                for (int s = -1; s <= 1; s += 2)
                    PlaceGameplayPrefab(pedestals, cfg.displayPedestalPrefab, $"Pedestal_1F_{(s < 0 ? "W" : "E")}_{z}", new Vector3(s * 11.4f, 0.32f, z), Quaternion.identity);
            }
            float[] upperZ = { -12f, 0f, 12f };
            foreach (float z in upperZ)
            {
                for (int s = -1; s <= 1; s += 2)
                    PlaceGameplayPrefab(pedestals, cfg.displayPedestalPrefab, $"Pedestal_2F_{(s < 0 ? "W" : "E")}_{z}", new Vector3(s * 11.8f, 5.70f, z), Quaternion.identity);
            }
        }

        private static void BuildVaultEndClockWall(string name, Transform parent, MuseumLayoutConfig cfg, Mesh semicircleMesh, float zPos, float faceDir)
        {
            Transform wall = CreateGroup(name, parent);
            CreateBox("WallLeft", wall, new Vector3(-9.8f, 6.45f, zPos), new Vector3(10.0f, 12.7f, 1.4f), cfg.limestoneMain, 0, true);
            CreateBox("WallRight", wall, new Vector3(9.8f, 6.45f, zPos), new Vector3(10.0f, 12.7f, 1.4f), cfg.limestoneMain, 0, true);
            CreateBox("PortalHeader", wall, new Vector3(0f, 10.1f, zPos), new Vector3(10.2f, 5.4f, 1.4f), cfg.limestoneMain, 0, true);
            CreateBox("PortalLintel", wall, new Vector3(0f, 7.5f, zPos), new Vector3(10.4f, 0.45f, 1.7f), cfg.limestoneTrim, 0, false);

            // Smooth semicircular lunette wall behind the clock
            CreateMeshObject("SemicircleLunette", wall, semicircleMesh, new Vector3(0f, 12.7f, zPos), cfg.limestoneMain, false);

            // Monumental Gilded Clock
            Transform clock = CreateGroup("MonumentalClock", wall);
            float clockY = 18.8f;
            for (int i = 0; i < 24; i++)
            {
                float ang = (i / 24f) * Mathf.PI * 2f;
                CreateBox($"Rim_{i}", clock, new Vector3(Mathf.Cos(ang) * 4.5f, clockY + Mathf.Sin(ang) * 4.5f, zPos), new Vector3(0.58f, 0.58f, 1.55f), cfg.gildedBrass, 0, false);
                if (i % 2 == 0)
                {
                    CreateBox($"Hour_{i}", clock, new Vector3(Mathf.Cos(ang) * 3.5f, clockY + Mathf.Sin(ang) * 3.5f, zPos + faceDir * 0.72f), new Vector3(0.22f, 0.62f, 0.16f), cfg.wroughtIron, 0, false);
                }
            }
            CreateBox("DialFace", clock, new Vector3(0f, clockY, zPos + faceDir * 0.64f), new Vector3(7.6f, 7.6f, 0.10f), cfg.marbleFloor, 0, false);
            CreateBox("MinuteHand", clock, new Vector3(0f, clockY + 1.25f, zPos + faceDir * 0.78f), new Vector3(0.26f, 2.8f, 0.16f), cfg.wroughtIron, 0, false);
            CreateBox("HourHand", clock, new Vector3(1.15f, clockY, zPos + faceDir * 0.78f), new Vector3(2.4f, 0.26f, 0.16f), cfg.wroughtIron, 0, false);
        }

        private static void BuildSouthRotunda(Transform parent, MuseumLayoutConfig cfg, Mesh domeMesh, Mesh cupolaMesh)
        {
            Transform rot = CreateGroup("02_SouthRotunda", parent);

            CreateBox("RotundaFloor", rot, new Vector3(0f, 0.20f, -33.5f), new Vector3(28f, 0.4f, 21f), cfg.marbleFloor, cfg.walkableGroundLayer, true);
            CreateBox("RotundaRoad", rot, new Vector3(0f, 0.41f, -33.5f), new Vector3(5.4f, 0.04f, 19f), cfg.travertineRoad, cfg.walkableGroundLayer, false);

            // Front entry steps
            for (int s = 0; s < 4; s++)
                CreateBox($"EntryStep_{s}", rot, new Vector3(0f, 0.08f + s * 0.09f, -45.2f + s * 0.65f), new Vector3(24f, 0.16f, 0.7f), cfg.limestoneTrim, cfg.walkableGroundLayer, true);

            // Classical Portico Columns
            for (float x = -11f; x <= 11.1f; x += 4.4f)
                PlaceColumn(rot, cfg, new Vector3(x, 0.4f, -43.2f), 10.6f, 1.35f);

            // Entablature & Side Walls
            CreateBox("PorticoEntablature", rot, new Vector3(0f, 11.6f, -43.2f), new Vector3(26.8f, 1.4f, 2.4f), cfg.limestoneMain, 0, false);
            CreateBox("PorticoCrown", rot, new Vector3(0f, 12.45f, -43.2f), new Vector3(27.6f, 0.45f, 2.8f), cfg.limestoneTrim, 0, false);
            CreateBox("RotundaWall_West", rot, new Vector3(-14.3f, 6.45f, -33.5f), new Vector3(1.2f, 12.7f, 20.5f), cfg.limestoneMain, 0, true);
            CreateBox("RotundaWall_East", rot, new Vector3(14.3f, 6.45f, -33.5f), new Vector3(1.2f, 12.7f, 20.5f), cfg.limestoneMain, 0, true);

            // Roof slab + Limestone Dome + Gilded Cupola
            CreateBox("RotundaRoofDeck", rot, new Vector3(0f, 13.0f, -33.5f), new Vector3(27.5f, 1.0f, 20.5f), cfg.limestoneTrim, 0, false);
            CreateMeshObject("RotundaDome", rot, domeMesh, new Vector3(0f, 13.4f, -33.5f), cfg.limestoneMain, false);
            CreateMeshObject("RotundaCupola", rot, cupolaMesh, new Vector3(0f, 21.2f, -33.5f), cfg.gildedBrass, false);
        }

        private static void BuildBranchingWings(Transform parent, MuseumLayoutConfig cfg)
        {
            // West Wing: 2-Story Hall of Ancient Relics (3 golden frames on 1F, 3 on 2F)
            Transform west = CreateGroup("03_WestWing_Relics", parent);
            BuildWingShell(west, cfg, -1);
            foreach (float gx in new[] { -19.5f, -27.5f, -35.5f })
                BuildGoldenFloorFrame($"WestFrame_1F_{gx:0}", west, new Vector3(gx, 0.36f, 0f), 5.2f, 5.6f, 0.24f, cfg.gildedBrass);
            foreach (float gx in new[] { -20.5f, -28.0f, -35.5f })
                BuildGoldenFloorFrame($"WestFrame_2F_{gx:0}", west, new Vector3(gx, 5.68f, 0f), 4.6f, 5.0f, 0.22f, cfg.gildedBrass);

            // East Wing: 2-Story Restoration & Cleaning Lab (Cleaning Stations + 2 golden frames on 1F, 3 on 2F)
            Transform east = CreateGroup("04_EastWing_Lab", parent);
            BuildWingShell(east, cfg, 1);
            foreach (float cx in new[] { 21f, 28f, 35f })
                PlaceGameplayPrefab(east, cfg.cleaningStationPrefab, $"CleaningStation_{cx:0}", new Vector3(cx, 0.32f, 5.2f), Quaternion.Euler(0f, 180f, 0f));
            foreach (float gx in new[] { 22.0f, 32.5f })
                BuildGoldenFloorFrame($"EastFrame_1F_{gx:0}", east, new Vector3(gx, 0.36f, -1.6f), 5.2f, 5.2f, 0.24f, cfg.gildedBrass);
            foreach (float gx in new[] { 20.5f, 28.0f, 35.5f })
                BuildGoldenFloorFrame($"EastFrame_2F_{gx:0}", east, new Vector3(gx, 5.68f, 0f), 4.6f, 5.0f, 0.22f, cfg.gildedBrass);
        }

        private static void BuildWingShell(Transform wing, MuseumLayoutConfig cfg, int side)
        {
            float cx = side * 27.5f;
            float endX = side * 41.0f;

            // Ground Floor + 2nd Floor Marble Decks (walkable Layer 6)
            CreateBox("Floor_1F", wing, new Vector3(cx, 0.16f, 0f), new Vector3(27f, 0.32f, 16.5f), cfg.marbleFloor, cfg.walkableGroundLayer, true);
            CreateBox("Walkway_1F", wing, new Vector3(cx, 0.33f, 0f), new Vector3(26f, 0.04f, 12.0f), cfg.travertineRoad, cfg.walkableGroundLayer, false);
            CreateBox("Floor_2F", wing, new Vector3(cx, 5.45f, 0f), new Vector3(27f, 0.42f, 16.2f), cfg.marbleFloor, cfg.walkableGroundLayer, true);

            // Sealed 2-story exterior limestone walls
            CreateBox("Wall_South", wing, new Vector3(cx, 5.4f, -8.4f), new Vector3(27.4f, 10.8f, 1.0f), cfg.limestoneMain, 0, true);
            CreateBox("Wall_North", wing, new Vector3(cx, 5.4f, 8.4f), new Vector3(27.4f, 10.8f, 1.0f), cfg.limestoneMain, 0, true);
            CreateBox("Wall_End", wing, new Vector3(endX, 5.4f, 0f), new Vector3(1.1f, 10.8f, 17.8f), cfg.limestoneMain, 0, true);

            // Pilasters
            for (int i = 0; i < 4; i++)
            {
                float px = side * (19f + i * 6f);
                CreateBox($"Pilaster_S_{i}", wing, new Vector3(px, 5.4f, -7.8f), new Vector3(0.9f, 10.4f, 0.5f), cfg.limestoneTrim, 0, false);
                CreateBox($"Pilaster_N_{i}", wing, new Vector3(px, 5.4f, 7.8f), new Vector3(0.9f, 10.4f, 0.5f), cfg.limestoneTrim, 0, false);
            }

            // Roof & Skylight strip
            CreateBox("RoofSlab", wing, new Vector3(cx, 10.85f, 0f), new Vector3(28f, 0.65f, 18.2f), cfg.limestoneTrim, 0, false);
            CreateBox("SkylightGlass", wing, new Vector3(cx, 11.25f, 0f), new Vector3(19f, 0.35f, 6.8f), cfg.skylightGlass, 0, false);
        }

        private static void BuildNorthCourtyardAndMarket(Transform parent, MuseumLayoutConfig cfg)
        {
            Transform yard = CreateGroup("05_NorthCourtyard_DigAndMarket", parent);

            const float yardZ0 = 25.0f;
            const float plotSize = 9.0f;
            const float step = 10.0f;
            const float yardDepth = 44.0f;
            const float yardCenterZ = 24.0f + yardDepth * 0.5f; // 46.0

            // Perimeter walls + coping stone cap
            CreateBox("YardWall_West", yard, new Vector3(-19.5f, 2.0f, yardCenterZ), new Vector3(1.1f, 4.0f, yardDepth + 1.0f), cfg.limestoneMain, 0, true);
            CreateBox("YardCap_West", yard, new Vector3(-19.5f, 4.1f, yardCenterZ), new Vector3(1.4f, 0.3f, yardDepth + 1.3f), cfg.limestoneTrim, 0, false);
            CreateBox("YardWall_East", yard, new Vector3(19.5f, 2.0f, yardCenterZ), new Vector3(1.1f, 4.0f, yardDepth + 1.0f), cfg.limestoneMain, 0, true);
            CreateBox("YardCap_East", yard, new Vector3(19.5f, 4.1f, yardCenterZ), new Vector3(1.4f, 0.3f, yardDepth + 1.3f), cfg.limestoneTrim, 0, false);
            CreateBox("YardWall_North", yard, new Vector3(0f, 2.0f, 68.0f), new Vector3(40.0f, 4.0f, 1.1f), cfg.limestoneMain, 0, true);
            CreateBox("YardCap_North", yard, new Vector3(0f, 4.1f, 68.0f), new Vector3(40.4f, 0.3f, 1.4f), cfg.limestoneTrim, 0, false);

            // Walkable courtyard floor slabs surrounding the sunken/flush Dig Pit (leaving the dig pit cavity open below!)
            // Left Market + Road strip (X = -19..-2.5, Z = 24..68)
            CreateBox("CourtyardFloor_WestMarket", yard, new Vector3(-10.75f, 0.08f, yardCenterZ), new Vector3(16.5f, 0.24f, yardDepth), cfg.courtyardSand, cfg.walkableGroundLayer, true);
            // Front staging plaza where the 2 front-most dig squares were removed (X = -2.5..19, Z = 24..35)
            CreateBox("CourtyardFloor_FrontPlaza", yard, new Vector3(8.25f, 0.08f, 29.5f), new Vector3(21.5f, 0.24f, 11.0f), cfg.courtyardSand, cfg.walkableGroundLayer, true);
            // Deep bedrock floor beneath the 100m-deep expanded dig pit (at Y = -100.0m, flush to East & North outer walls!)
            CreateBox("DigPit_BedrockFloor", yard, new Vector3(8.25f, -100.0f, 51.225f), new Vector3(23.5f, 0.4f, 34.5f), cfg.limestoneTrim, cfg.walkableGroundLayer, true);

            // 4 Solid underground stone retaining walls lining the 100m-deep expanded dig pit perimeter
            CreateBox("DigPitWall_West", yard, new Vector3(-2.75f, -49.8f, 51.225f), new Vector3(0.5f, 100.4f, 33.0f), cfg.limestoneTrim, cfg.walkableGroundLayer, true);
            CreateBox("DigPitWall_East", yard, new Vector3(19.25f, -49.8f, 51.225f), new Vector3(0.5f, 100.4f, 33.0f), cfg.limestoneTrim, cfg.walkableGroundLayer, true);
            CreateBox("DigPitWall_South", yard, new Vector3(8.25f, -49.8f, 34.75f), new Vector3(22.5f, 100.4f, 0.5f), cfg.limestoneTrim, cfg.walkableGroundLayer, true);
            CreateBox("DigPitWall_North", yard, new Vector3(8.25f, -49.8f, 67.70f), new Vector3(22.5f, 100.4f, 0.5f), cfg.limestoneTrim, cfg.walkableGroundLayer, true);

            // Field Cleaning Station placed right on the Courtyard Staging Plaza beside the Dig Pit entrance
            PlaceGameplayPrefab(yard, cfg.cleaningStationPrefab, "CleaningStation_Courtyard", new Vector3(13.5f, 0.24f, 29.5f), Quaternion.Euler(0f, 180f, 0f));

            // Travertine roads & staging plaza paving
            CreateBox("CourtyardRoad_Main", yard, new Vector3(-5.5f, 0.22f, yardCenterZ), new Vector3(3.6f, 0.04f, yardDepth - 2.0f), cfg.travertineRoad, cfg.walkableGroundLayer, false);
            CreateBox("CourtyardApron_Door", yard, new Vector3(0f, 0.22f, 26.2f), new Vector3(12.0f, 0.04f, 4.2f), cfg.travertineRoad, cfg.walkableGroundLayer, false);
            CreateBox("CourtyardPlaza_Staging", yard, new Vector3(7.0f, 0.22f, 29.5f), new Vector3(19.0f, 0.04f, 9.5f), cfg.travertineRoad, cfg.walkableGroundLayer, false);

            // Left 4 Squares: 4 Replaceable Market Stalls with 3D Overhead Shop Signs & Interactive ShopStall!
            // Red = Player Upgrades, Blue = Museum Upgrades, Yellow = Tool Upgrades, Green = Dig Permits
            Transform market = CreateGroup("ExcavationMarket", yard);
            ShopType[] shopTypes =
            {
                ShopType.PlayerUpgrades,
                ShopType.MuseumUpgrades,
                ShopType.ToolUpgrades,
                ShopType.DigPermits
            };
            string[] shopObjectNames =
            {
                "Shop_Red_PlayerUpgrades",
                "Shop_Blue_MuseumUpgrades",
                "Shop_Yellow_ToolUpgrades",
                "Shop_Green_DigPermits"
            };
            string[] shopSignTitles =
            {
                "PLAYER UPGRADES",
                "MUSEUM UPGRADES",
                "TOOL UPGRADES",
                "DIG PERMITS"
            };
            string[] shopSubtitles =
            {
                "Boost explorer movement speed, jump power, and satchel capacity.",
                "Increase museum ticket income, guided tours, and cleaning grants.",
                "Upgrade shovel width, digging depth, and swing speed.",
                "Refill the courtyard dig pit, boost relic density, and speed up brushing."
            };
            Color[] shopColors =
            {
                new Color(0.64f, 0.20f, 0.16f, 1f), // Red
                new Color(0.22f, 0.44f, 0.56f, 1f), // Blue
                new Color(0.72f, 0.54f, 0.22f, 1f), // Yellow
                new Color(0.26f, 0.48f, 0.32f, 1f)  // Green
            };

            for (int row = 0; row < 4; row++)
            {
                float pz = yardZ0 + 4.5f + row * step;
                CreateBox($"MarketPad_{row + 1}", market, new Vector3(-13.0f, 0.21f, pz), new Vector3(plotSize, 0.06f, plotSize), cfg.travertineRoad, cfg.walkableGroundLayer, false);

                if (cfg.marketStallPrefab != null)
                {
                    GameObject stall = (GameObject)PrefabUtility.InstantiatePrefab(cfg.marketStallPrefab, market);
                    stall.name = shopObjectNames[row];
                    stall.transform.localPosition = new Vector3(-13.0f, 0.24f, pz);

                    // Tint awning with shop color (recorded as Prefab override)
                    Transform awning = stall.transform.Find("AwningRoof");
                    if (awning != null && cfg.marketAwningMaterials != null && row < cfg.marketAwningMaterials.Length)
                    {
                        MeshRenderer mr = awning.GetComponent<MeshRenderer>();
                        if (mr != null)
                        {
                            mr.sharedMaterial = cfg.marketAwningMaterials[row];
                            PrefabUtility.RecordPrefabInstancePropertyModifications(mr);
                        }
                    }

                    // Update World-Space Canvas Signboard text (recorded as Prefab override)
                    Transform signTextTf = stall.transform.Find("OverheadSign/SignCanvas/SignText");
                    if (signTextTf != null)
                    {
                        Text uiText = signTextTf.GetComponent<Text>();
                        if (uiText != null)
                        {
                            SerializedObject textSo = new SerializedObject(uiText);
                            SerializedProperty textProp = textSo.FindProperty("m_Text");
                            if (textProp != null) textProp.stringValue = shopSignTitles[row];
                            textSo.ApplyModifiedPropertiesWithoutUndo();
                            PrefabUtility.RecordPrefabInstancePropertyModifications(uiText);
                        }
                    }

                    // Wire interactive ShopStall component via SerializedObject so overrides persist inside GrandMuseum.prefab!
                    ShopStall shopComp = stall.GetComponent<ShopStall>();
                    if (shopComp == null) shopComp = stall.AddComponent<ShopStall>();
                    SerializedObject shopSo = new SerializedObject(shopComp);
                    shopSo.FindProperty("shopType").enumValueIndex = (int)shopTypes[row];
                    shopSo.FindProperty("shopTitle").stringValue = shopSignTitles[row];
                    shopSo.FindProperty("shopSubtitle").stringValue = shopSubtitles[row];
                    shopSo.FindProperty("bannerColor").colorValue = shopColors[row];
                    shopSo.ApplyModifiedPropertiesWithoutUndo();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(shopComp);
                }
            }

            // Right Connected Flush Dig Pit (21.5m x 100m x 32.45m, flush to East & North outer walls!)
            Transform digArea = CreateGroup("ConnectedDigPit", yard);
            const float digCenterX = 8.25f;
            const float digCenterZ = 51.225f;
            const float digW = 21.5f;
            const float digD = 32.45f;

            // Low timber excavation curb on South & West walkways (East & North flush to outer walls)
            CreateBox("Curb_South", digArea, new Vector3(digCenterX, 0.30f, 34.80f), new Vector3(digW + 0.6f, 0.24f, 0.35f), cfg.woodTimber, cfg.walkableGroundLayer, true);
            CreateBox("Curb_West", digArea, new Vector3(-2.70f, 0.30f, digCenterZ), new Vector3(0.35f, 0.24f, digD + 0.6f), cfg.woodTimber, cfg.walkableGroundLayer, true);

            // Spawn the connected 21.5m x 100m x 32.45m DiggableDirtPatch flush with floor Y = +0.20m (extends down to Y = -99.80m!)
            if (cfg.diggableDirtPatchPrefab != null)
            {
                GameObject dirtObj = (GameObject)PrefabUtility.InstantiatePrefab(cfg.diggableDirtPatchPrefab, digArea);
                dirtObj.name = "CourtyardDigSite_Main";
                const float digDepth = 100.0f;
                dirtObj.transform.localPosition = new Vector3(digCenterX, 0.20f - digDepth, digCenterZ);
                PrefabUtility.RecordPrefabInstancePropertyModifications(dirtObj.transform);

                DiggableDirtPatch dirtComp = dirtObj.GetComponent<DiggableDirtPatch>();
                if (dirtComp != null)
                {
                    SerializedObject so = new SerializedObject(dirtComp);
                    if (so.FindProperty("width") != null) so.FindProperty("width").floatValue = digW + 0.4f;
                    if (so.FindProperty("length") != null) so.FindProperty("length").floatValue = digD + 0.4f;
                    if (so.FindProperty("height") != null) so.FindProperty("height").floatValue = digDepth;
                    if (so.FindProperty("voxelSize") != null) so.FindProperty("voxelSize").floatValue = 0.80f;
                    if (so.FindProperty("chunksPerAxis") != null) so.FindProperty("chunksPerAxis").intValue = 4;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(dirtComp);
                    dirtComp.ResetDirt();
                }
            }
        }

        private static void BuildGoldenFloorFrame(string name, Transform parent, Vector3 center, float w, float d, float barThick, Material mat)
        {
            Transform grp = CreateGroup(name, parent);
            grp.localPosition = center;
            CreateBox("Bar_South", grp, new Vector3(0f, 0f, -d * 0.5f), new Vector3(w + barThick, 0.08f, barThick), mat, 0, false);
            CreateBox("Bar_North", grp, new Vector3(0f, 0f, d * 0.5f), new Vector3(w + barThick, 0.08f, barThick), mat, 0, false);
            CreateBox("Bar_West", grp, new Vector3(-w * 0.5f, 0f, 0f), new Vector3(barThick, 0.08f, d + barThick), mat, 0, false);
            CreateBox("Bar_East", grp, new Vector3(w * 0.5f, 0f, 0f), new Vector3(barThick, 0.08f, d + barThick), mat, 0, false);
        }

        #endregion

        #region Modular Prefab & Material Generators

        private static GameObject CreateClassicalColumnPrefab(MuseumLayoutConfig cfg)
        {
            string path = $"{PrefabsFolder}/Museum_ClassicalColumn.prefab";
            GameObject root = new GameObject("Museum_ClassicalColumn");
            // Unit height = 1m (scaled along Y when placed!)
            CreateBox("Plinth", root.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1.45f, 0.12f, 1.45f), cfg.limestoneTrim, 0, true);
            GameObject shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shaft.name = "Shaft";
            shaft.transform.SetParent(root.transform, false);
            shaft.transform.localPosition = new Vector3(0f, 0.5f, 0f);
            shaft.transform.localScale = new Vector3(0.95f, 0.40f, 0.95f);
            shaft.GetComponent<MeshRenderer>().sharedMaterial = cfg.limestoneMain;
            CreateBox("GoldNeckRing", root.transform, new Vector3(0f, 0.89f, 0f), new Vector3(1.12f, 0.04f, 1.12f), cfg.gildedBrass, 0, false);
            CreateBox("Capital", root.transform, new Vector3(0f, 0.96f, 0f), new Vector3(1.48f, 0.08f, 1.48f), cfg.limestoneTrim, 0, false);

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject CreateMarketStallPrefab(MuseumLayoutConfig cfg)
        {
            string path = $"{PrefabsFolder}/Museum_MarketStall.prefab";
            GameObject root = new GameObject("Museum_MarketStall");
            CreateBox("Counter", root.transform, new Vector3(-1.2f, 0.55f, 0f), new Vector3(2.0f, 1.1f, 5.4f), cfg.woodTimber, 0, true);
            foreach (float pz in new[] { -2.4f, 2.4f })
            {
                CreateBox($"PostBack_{pz}", root.transform, new Vector3(-2.1f, 1.8f, pz), new Vector3(0.24f, 3.6f, 0.24f), cfg.woodTimber, 0, true);
                CreateBox($"PostFront_{pz}", root.transform, new Vector3(0.1f, 1.6f, pz), new Vector3(0.24f, 3.2f, 0.24f), cfg.woodTimber, 0, true);
            }
            GameObject awning = CreateBox("AwningRoof", root.transform, new Vector3(-1.0f, 3.55f, 0f), new Vector3(3.2f, 0.20f, 6.2f), cfg.marketAwningMaterials[0], 0, false);
            awning.transform.localRotation = Quaternion.Euler(0f, 0f, -8f);
            CreateBox("AwningTrim", root.transform, new Vector3(0.55f, 3.35f, 0f), new Vector3(0.16f, 0.28f, 6.2f), cfg.gildedBrass, 0, false);
            CreateBox("CrateLarge", root.transform, new Vector3(1.8f, 0.45f, -1.8f), new Vector3(1.1f, 0.9f, 1.1f), cfg.woodTimber, 0, true);
            CreateBox("CrateSmall", root.transform, new Vector3(1.9f, 0.35f, -0.5f), new Vector3(0.8f, 0.7f, 0.8f), cfg.woodTimber, 0, true);

            // 3D Overhead Framed Shop Signboard using World-Space uGUI Canvas (ZTest LEqual -> never visible through walls!)
            Transform signGroup = CreateGroup("OverheadSign", root.transform);
            signGroup.localPosition = new Vector3(0.45f, 4.15f, 0f);
            CreateBox("SignFrame", signGroup, Vector3.zero, new Vector3(0.18f, 0.92f, 4.9f), cfg.gildedBrass, 0, false);
            CreateBox("SignBoard", signGroup, new Vector3(0.03f, 0f, 0f), new Vector3(0.16f, 0.76f, 4.72f), cfg.woodTimber, 0, false);

            GameObject canvasGo = new GameObject("SignCanvas", typeof(RectTransform));
            canvasGo.transform.SetParent(signGroup, false);
            canvasGo.transform.localPosition = new Vector3(0.125f, 0f, 0f);
            canvasGo.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
            canvasGo.transform.localScale = Vector3.one * 0.01f;
            RectTransform canvasRt = canvasGo.GetComponent<RectTransform>();
            canvasRt.sizeDelta = new Vector2(460f, 72f);

            Canvas signCanvas = canvasGo.AddComponent<Canvas>();
            signCanvas.renderMode = RenderMode.WorldSpace;

            GameObject textGo = new GameObject("SignText", typeof(RectTransform));
            textGo.transform.SetParent(canvasGo.transform, false);
            RectTransform textRt = textGo.GetComponent<RectTransform>();
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = Vector2.zero;
            textRt.offsetMax = Vector2.zero;

            Text signText = textGo.AddComponent<Text>();
            Font builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (builtinFont != null) signText.font = builtinFont;
            signText.text = "MARKET SHOP";
            signText.fontSize = 44;
            signText.fontStyle = FontStyle.Bold;
            signText.alignment = TextAnchor.MiddleCenter;
            signText.color = new Color(0.98f, 0.85f, 0.45f, 1f);
            signText.raycastTarget = false;

            root.AddComponent<ShopStall>();

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static Material CreateOrLoadStoneMaterial(string name, Color baseColor, float smoothness, float metallic, bool ashlarBlocks, bool marbleVeins)
        {
            string texPath = $"{TexturesFolder}/{name}_Albedo.png";
            GenerateProceduralStoneTexture(texPath, baseColor, ashlarBlocks, marbleVeins);

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            Material mat = CreateSimpleUrpMaterial(name, Color.white, smoothness, metallic, false);
            if (tex != null)
            {
                mat.SetTexture("_BaseMap", tex);
                mat.mainTexture = tex;
                mat.mainTextureScale = new Vector2(4f, 4f);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void GenerateProceduralStoneTexture(string assetPath, Color baseCol, bool ashlarBlocks, bool marbleVeins)
        {
            const int size = 256;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                float v = (float)y / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float n = (Mathf.PerlinNoise(u * 8f, v * 8f) - 0.5f) * 0.08f
                            + (Mathf.PerlinNoise(u * 24f, v * 24f) - 0.5f) * 0.04f;
                    Color c = new Color(baseCol.r + n, baseCol.g + n, baseCol.b + n, 1f);

                    if (ashlarBlocks)
                    {
                        int row = Mathf.FloorToInt(v * 6f);
                        float bu = (u * 3f + (row % 2) * 0.5f) % 1f;
                        float bv = (v * 6f) % 1f;
                        bool mortar = bu < 0.025f || bv < 0.035f;
                        if (mortar) c *= 0.86f;
                    }
                    else if (marbleVeins)
                    {
                        float warp = Mathf.PerlinNoise(u * 4f + 1.3f, v * 4f + 2.7f) * 1.4f;
                        float vein = Mathf.Abs(Mathf.Sin((u * 3.5f + v * 2.2f + warp) * Mathf.PI));
                        if (vein < 0.14f)
                        {
                            float t = 1f - (vein / 0.14f);
                            c = Color.Lerp(c, c * 0.76f, t * 0.55f);
                        }
                        if ((u * 2f) % 1f < 0.015f || (v * 2f) % 1f < 0.015f)
                            c *= 0.90f;
                    }

                    tex.SetPixel(x, y, new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f));
                }
            }
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath);
            TextureImporter ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (ti != null)
            {
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.SaveAndReimport();
            }
        }

        private static Material CreateSimpleUrpMaterial(string name, Color color, float smoothness, float metallic, bool transparent)
        {
            string matPath = $"{MaterialsFolder}/{name}.mat";
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = shader;
            }

            mat.SetColor("_BaseColor", color);
            mat.color = color;
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);

            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = 3000;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        #endregion

        #region Procedural Curved Architectural Meshes

        private static Mesh CreateOrLoadSemicircleMesh(string name, float radius, float thickness, int segs)
        {
            string path = $"{MeshesFolder}/{name}.asset";
            Mesh mesh = new Mesh { name = name };
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();
            float z0 = -thickness * 0.5f, z1 = thickness * 0.5f;

            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI;
                Vector3 p0f = new Vector3(Mathf.Cos(a0) * radius, Mathf.Sin(a0) * radius, z1);
                Vector3 p1f = new Vector3(Mathf.Cos(a1) * radius, Mathf.Sin(a1) * radius, z1);
                Vector3 p0b = new Vector3(p0f.x, p0f.y, z0);
                Vector3 p1b = new Vector3(p1f.x, p1f.y, z0);
                AddTri(verts, tris, new Vector3(0, 0, z1), p0f, p1f);
                AddTri(verts, tris, new Vector3(0, 0, z0), p1b, p0b);
                AddQuad(verts, tris, p0b, p0f, p1f, p1b);
            }

            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return SaveMeshAsset(mesh, path);
        }

        private static Mesh CreateOrLoadVaultRibMesh(string name, float radius, float thickness, float depth, int segs)
        {
            string path = $"{MeshesFolder}/{name}.asset";
            Mesh mesh = new Mesh { name = name };
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();
            float z0 = -depth * 0.5f, z1 = depth * 0.5f;
            float rIn = radius - thickness, rOut = radius;

            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI;
                Vector3 i0f = new Vector3(Mathf.Cos(a0) * rIn, Mathf.Sin(a0) * rIn, z1);
                Vector3 o0f = new Vector3(Mathf.Cos(a0) * rOut, Mathf.Sin(a0) * rOut, z1);
                Vector3 o1f = new Vector3(Mathf.Cos(a1) * rOut, Mathf.Sin(a1) * rOut, z1);
                Vector3 i1f = new Vector3(Mathf.Cos(a1) * rIn, Mathf.Sin(a1) * rIn, z1);
                Vector3 i0b = new Vector3(i0f.x, i0f.y, z0);
                Vector3 o0b = new Vector3(o0f.x, o0f.y, z0);
                Vector3 o1b = new Vector3(o1f.x, o1f.y, z0);
                Vector3 i1b = new Vector3(i1f.x, i1f.y, z0);

                AddQuad(verts, tris, i0f, o0f, o1f, i1f);
                AddQuad(verts, tris, i1b, o1b, o0b, i0b);
                AddQuad(verts, tris, o0b, o0f, o1f, o1b);
                AddQuad(verts, tris, i1b, i1f, i0f, i0b);
            }

            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return SaveMeshAsset(mesh, path);
        }

        private static Mesh CreateOrLoadVaultGlassMesh(string name, float radius, float length, int segs)
        {
            string path = $"{MeshesFolder}/{name}.asset";
            Mesh mesh = new Mesh { name = name };
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();
            float z0 = -length * 0.5f, z1 = length * 0.5f;

            for (int i = 0; i < segs; i++)
            {
                float a0 = (i / (float)segs) * Mathf.PI;
                float a1 = ((i + 1) / (float)segs) * Mathf.PI;
                Vector3 p00 = new Vector3(Mathf.Cos(a0) * radius, Mathf.Sin(a0) * radius, z0);
                Vector3 p01 = new Vector3(p00.x, p00.y, z1);
                Vector3 p11 = new Vector3(Mathf.Cos(a1) * radius, Mathf.Sin(a1) * radius, z1);
                Vector3 p10 = new Vector3(p11.x, p11.y, z0);
                AddQuad(verts, tris, p00, p01, p11, p10);
                AddQuad(verts, tris, p10, p11, p01, p00);
            }

            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return SaveMeshAsset(mesh, path);
        }

        private static Mesh CreateOrLoadDomeMesh(string name, float radius, float height, int rings, int segs)
        {
            string path = $"{MeshesFolder}/{name}.asset";
            Mesh mesh = new Mesh { name = name };
            List<Vector3> verts = new List<Vector3>();
            List<int> tris = new List<int>();

            for (int j = 0; j < rings; j++)
            {
                float p0 = (j / (float)rings) * Mathf.PI * 0.5f;
                float p1 = ((j + 1) / (float)rings) * Mathf.PI * 0.5f;
                float r0 = Mathf.Cos(p0) * radius, y0 = Mathf.Sin(p0) * height;
                float r1 = Mathf.Cos(p1) * radius, y1 = Mathf.Sin(p1) * height;

                for (int i = 0; i < segs; i++)
                {
                    float a0 = (i / (float)segs) * Mathf.PI * 2f;
                    float a1 = ((i + 1) / (float)segs) * Mathf.PI * 2f;
                    Vector3 v00 = new Vector3(Mathf.Cos(a0) * r0, y0, Mathf.Sin(a0) * r0);
                    Vector3 v10 = new Vector3(Mathf.Cos(a1) * r0, y0, Mathf.Sin(a1) * r0);
                    Vector3 v11 = new Vector3(Mathf.Cos(a1) * r1, y1, Mathf.Sin(a1) * r1);
                    Vector3 v01 = new Vector3(Mathf.Cos(a0) * r1, y1, Mathf.Sin(a0) * r1);
                    AddQuad(verts, tris, v00, v10, v11, v01);
                    AddQuad(verts, tris, v01, v11, v10, v00);
                }
            }

            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return SaveMeshAsset(mesh, path);
        }

        private static Mesh SaveMeshAsset(Mesh mesh, string path)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        #endregion

        #region Helpers

        private static void PlaceColumn(Transform parent, MuseumLayoutConfig cfg, Vector3 localPos, float height, float widthScale)
        {
            if (cfg.columnPrefab == null) return;
            GameObject col = (GameObject)PrefabUtility.InstantiatePrefab(cfg.columnPrefab, parent);
            col.transform.localPosition = localPos;
            col.transform.localScale = new Vector3(widthScale, height, widthScale);
        }

        private static void PlaceGameplayPrefab(Transform parent, GameObject prefab, string name, Vector3 localPos, Quaternion localRot)
        {
            if (prefab == null) return;
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = name;
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, int layer, bool withCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (!withCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Object.DestroyImmediate(col);
            }
            return go;
        }

        private static GameObject CreateMeshObject(string name, Transform parent, Mesh mesh, Vector3 localPos, Material mat, bool withCollider)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (withCollider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }

        private static Transform CreateGroup(string name, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void AddTri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            int idx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
        }

        private static void AddQuad(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddTri(verts, tris, a, b, c);
            AddTri(verts, tris, a, c, d);
        }

        private static void DisableLegacyTestObject(string name)
        {
            GameObject go = GameObject.Find(name);
            if (go != null && go.transform.parent == null)
                go.SetActive(false);
        }

        private static void RepositionPlayerAndSpawns(Vector3 origin)
        {
            PlayerMovement pm = Object.FindFirstObjectByType<PlayerMovement>();
            if (pm != null)
            {
                pm.transform.position = origin + new Vector3(0f, 1.4f, -16f);
                EditorUtility.SetDirty(pm.transform);
            }

            GameObject nm = GameObject.Find("NetworkManager");
            if (nm != null)
            {
                for (int i = 0; i < nm.transform.childCount; i++)
                {
                    Transform spawn = nm.transform.GetChild(i);
                    spawn.position = origin + new Vector3((i == 0 ? -1.8f : 1.8f), 1.4f, -16f);
                    EditorUtility.SetDirty(spawn);
                }
            }
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
                return;

            string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folderPath);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);

            if (!string.IsNullOrEmpty(parent))
                AssetDatabase.CreateFolder(parent, leaf);
        }

        #endregion
    }
}
