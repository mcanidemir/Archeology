#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Archeology.Networking.Editor
{
    /// <summary>
    /// Bakes the Cyclops Bean Eye, Bean Butt Cheeks, and Third-Person Shovel directly into
    /// NetworkPlayer.prefab, Player.prefab, and the live Player in Archeology.unity so they
    /// are immediately visible and editable in the Unity Editor as well as at runtime.
    /// </summary>
    [InitializeOnLoad]
    public static class BeanAvatarPrefabBuilder
    {
        private const string NetworkPlayerPrefabPath = "Assets/Prefabs/Characters/NetworkPlayer.prefab";
        private const string LocalPlayerPrefabPath = "Assets/Prefabs/Characters/Player.prefab";
        private const string ShovelPrefabPath = "Assets/Prefabs/Tools/Shovel.prefab";
        private const string MaterialsFolder = "Assets/Prefabs/Materials";
        private const string BuildVersionKey = "Archeology_BeanPrefabVersion_v3";

        static BeanAvatarPrefabBuilder()
        {
            EditorApplication.delayCall += EnsurePrefabsHaveBeanVisuals;
        }

        private static void EnsurePrefabsHaveBeanVisuals()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            bool needsBuild = !EditorPrefs.GetBool(BuildVersionKey, false);
            GameObject netPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(NetworkPlayerPrefabPath);
            if (netPrefab != null && netPrefab.transform.Find("BeanAvatarVisuals") == null)
                needsBuild = true;

            GameObject playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LocalPlayerPrefabPath);
            if (playerPrefab != null)
            {
                Transform playerObj = playerPrefab.transform.Find("PlayerObj");
                if (playerObj != null && playerObj.Find("BeanAvatarVisuals") == null)
                    needsBuild = true;
            }

            if (needsBuild)
            {
                RebuildAllBeanPrefabs();
                EditorPrefs.SetBool(BuildVersionKey, true);
            }
        }

        [MenuItem("Tools/Archeology/Rebuild Bean Player & NetworkPlayer Prefabs")]
        public static void RebuildAllBeanPrefabs()
        {
            EnsureFolder(MaterialsFolder);

            Material eyeRimMat = GetOrCreateMaterial("Bean_EyeRim.mat", new Color(0.12f, 0.11f, 0.14f, 1f), 0.30f, 0.05f);
            Material scleraMat = GetOrCreateMaterial("Bean_EyeSclera.mat", new Color(0.98f, 0.97f, 0.94f, 1f), 0.70f, 0.0f);
            Material pupilMat = GetOrCreateMaterial("Bean_EyePupil.mat", new Color(0.05f, 0.05f, 0.07f, 1f), 0.90f, 0.0f);
            Material glintMat = GetOrCreateMaterial("Bean_EyeGlint.mat", Color.white, 0.95f, 0.0f);
            Material woodMat = GetOrCreateMaterial("Bean_ShovelWood.mat", new Color(0.46f, 0.27f, 0.13f, 1f), 0.20f, 0.0f);
            Material metalMat = GetOrCreateMaterial("Bean_ShovelMetal.mat", new Color(0.70f, 0.74f, 0.78f, 1f), 0.65f, 0.75f);
            Material gripMat = GetOrCreateMaterial("Bean_ShovelGrip.mat", new Color(0.24f, 0.15f, 0.08f, 1f), 0.25f, 0.0f);

            // 1. Update NetworkPlayer.prefab (Eye + Butt Cheeks + Third-Person Shovel)
            if (File.Exists(NetworkPlayerPrefabPath))
            {
                GameObject root = PrefabUtility.LoadPrefabContents(NetworkPlayerPrefabPath);
                try
                {
                    MeshRenderer bodyMr = root.GetComponent<MeshRenderer>();
                    Material bodyMat = bodyMr != null ? bodyMr.sharedMaterial : null;
                    RebuildVisualsUnder(root.transform, bodyMat, includeShovel: true,
                        eyeRimMat, scleraMat, pupilMat, glintMat, woodMat, metalMat, gripMat);
                    PrefabUtility.SaveAsPrefabAsset(root, NetworkPlayerPrefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            // 2. Update Player.prefab (Eye + Butt Cheeks under PlayerObj)
            if (File.Exists(LocalPlayerPrefabPath))
            {
                GameObject root = PrefabUtility.LoadPrefabContents(LocalPlayerPrefabPath);
                try
                {
                    Transform playerObj = root.transform.Find("PlayerObj") ?? root.transform;
                    MeshRenderer bodyMr = playerObj.GetComponent<MeshRenderer>();
                    Material bodyMat = bodyMr != null ? bodyMr.sharedMaterial : null;
                    RebuildVisualsUnder(playerObj, bodyMat, includeShovel: false,
                        eyeRimMat, scleraMat, pupilMat, glintMat, woodMat, metalMat, gripMat);
                    PrefabUtility.SaveAsPrefabAsset(root, LocalPlayerPrefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }

            // 3. Also update any non-prefab live Player in the currently open scene (Archeology.unity)
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isLoaded)
            {
                PlayerMovement[] scenePlayers = Object.FindObjectsByType<PlayerMovement>(FindObjectsSortMode.None);
                bool sceneDirty = false;
                for (int i = 0; i < scenePlayers.Length; i++)
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(scenePlayers[i].gameObject))
                        continue;

                    Transform playerObj = scenePlayers[i].transform.Find("PlayerObj") ?? scenePlayers[i].transform;
                    MeshRenderer bodyMr = playerObj.GetComponent<MeshRenderer>();
                    Material bodyMat = bodyMr != null ? bodyMr.sharedMaterial : null;
                    RebuildVisualsUnder(playerObj, bodyMat, includeShovel: false,
                        eyeRimMat, scleraMat, pupilMat, glintMat, woodMat, metalMat, gripMat);
                    sceneDirty = true;
                }

                if (sceneDirty)
                {
                    EditorSceneManager.MarkSceneDirty(activeScene);
                    EditorSceneManager.SaveScene(activeScene);
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Archeology] Rebuilt Cyclops Bean Eye, Butt Cheeks & Third-Person Shovel on NetworkPlayer.prefab, Player.prefab, and scene Player!");
        }

        private static void RebuildVisualsUnder(
            Transform parent,
            Material bodyMat,
            bool includeShovel,
            Material eyeRimMat,
            Material scleraMat,
            Material pupilMat,
            Material glintMat,
            Material woodMat,
            Material metalMat,
            Material gripMat)
        {
            Transform existing = parent.Find("BeanAvatarVisuals");
            if (existing != null)
                Object.DestroyImmediate(existing.gameObject);

            GameObject rootObj = new GameObject("BeanAvatarVisuals");
            Transform root = rootObj.transform;
            root.SetParent(parent, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.identity;
            root.localScale = Vector3.one;

            // --- 1. Big Cyclops Bean Eye (+Z front, snugged tightly into capsule r = 0.50) ---
            GameObject eyeGroup = new GameObject("CyclopsEye");
            eyeGroup.transform.SetParent(root, false);
            eyeGroup.transform.localPosition = new Vector3(0f, 0.42f, 0.44f);

            CreatePart(PrimitiveType.Sphere, "EyeRim", eyeGroup.transform,
                new Vector3(0f, 0f, -0.02f), Vector3.zero, new Vector3(0.50f, 0.42f, 0.22f), eyeRimMat);
            CreatePart(PrimitiveType.Sphere, "EyeSclera", eyeGroup.transform,
                new Vector3(0f, 0f, 0.01f), Vector3.zero, new Vector3(0.42f, 0.34f, 0.22f), scleraMat);
            CreatePart(PrimitiveType.Sphere, "EyePupil", eyeGroup.transform,
                new Vector3(0f, 0f, 0.08f), Vector3.zero, new Vector3(0.20f, 0.20f, 0.12f), pupilMat);
            CreatePart(PrimitiveType.Sphere, "EyeGlint", eyeGroup.transform,
                new Vector3(0.055f, 0.055f, 0.125f), Vector3.zero, new Vector3(0.06f, 0.06f, 0.045f), glintMat);

            // --- 2. Bean Butt Cheeks (-Z lower back, snugged seamlessly into capsule r = 0.50) ---
            GameObject buttGroup = new GameObject("BeanCheeks");
            buttGroup.transform.SetParent(root, false);
            buttGroup.transform.localPosition = new Vector3(0f, -0.34f, -0.36f);

            CreatePart(PrimitiveType.Sphere, "LeftCheek", buttGroup.transform,
                new Vector3(-0.17f, 0f, 0f), Vector3.zero, new Vector3(0.46f, 0.42f, 0.44f), bodyMat);
            CreatePart(PrimitiveType.Sphere, "RightCheek", buttGroup.transform,
                new Vector3(0.17f, 0f, 0f), Vector3.zero, new Vector3(0.46f, 0.42f, 0.44f), bodyMat);

            // --- 3. Third-Person Held Shovel (reusing your exact Assets/Prefabs/Shovel.prefab!) ---
            if (includeShovel)
            {
                GameObject shovelPivot = new GameObject("ThirdPersonShovelPivot");
                shovelPivot.transform.SetParent(root, false);
                shovelPivot.transform.localPosition = new Vector3(0.58f, 0.08f, 0.34f);
                shovelPivot.transform.localRotation = Quaternion.Euler(14f, -10f, 4f);

                GameObject shovelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ShovelPrefabPath);
                if (shovelAsset != null)
                {
                    GameObject visualCopy = Object.Instantiate(shovelAsset, shovelPivot.transform);
                    visualCopy.name = "ShovelVisual";
                    visualCopy.transform.localPosition = Vector3.zero;
                    visualCopy.transform.localRotation = Quaternion.identity;
                    visualCopy.transform.localScale = Vector3.one;

                    // Strip gameplay scripts & colliders so this is a pure third-person visual driven by NetworkPlayerAvatar
                    Archeology.Mining.Shovel[] scripts = visualCopy.GetComponentsInChildren<Archeology.Mining.Shovel>(true);
                    for (int i = 0; i < scripts.Length; i++) Object.DestroyImmediate(scripts[i]);

                    Collider[] cols = visualCopy.GetComponentsInChildren<Collider>(true);
                    for (int i = 0; i < cols.Length; i++) Object.DestroyImmediate(cols[i]);
                }
                else
                {
                    // Single-axis fallback (all parts aligned strictly along local +Y inside one parent)
                    GameObject model = new GameObject("ShovelModel");
                    model.transform.SetParent(shovelPivot.transform, false);
                    model.transform.localRotation = Quaternion.Euler(68f, 0f, 0f);
                    CreatePart(PrimitiveType.Cylinder, "ShovelShaft", model.transform, new Vector3(0f, 0.0f, 0f), Vector3.zero, new Vector3(0.055f, 0.48f, 0.055f), woodMat);
                    CreatePart(PrimitiveType.Cylinder, "ShovelGrip", model.transform, new Vector3(0f, -0.48f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.055f, 0.11f, 0.055f), gripMat);
                    CreatePart(PrimitiveType.Cylinder, "ShovelCollar", model.transform, new Vector3(0f, 0.50f, 0f), Vector3.zero, new Vector3(0.075f, 0.09f, 0.075f), metalMat);
                    CreatePart(PrimitiveType.Cube, "ShovelBlade", model.transform, new Vector3(0f, 0.68f, 0f), Vector3.zero, new Vector3(0.26f, 0.30f, 0.032f), metalMat);
                }
            }
        }

        private static void CreatePart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
                Object.DestroyImmediate(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null)
                mr.sharedMaterial = mat;
        }

        private static Material GetOrCreateMaterial(string fileName, Color color, float smoothness, float metallic)
        {
            string path = $"{MaterialsFolder}/{fileName}";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", color);
            mat.color = color;
            if (mat.HasProperty("_Smoothness"))
                mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", metallic);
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
