using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Archeology.Mining.Editor
{
    /// <summary>
    /// Editor utility that wires the <see cref="Mining"/> component, <see cref="CameraShake"/>,
    /// <see cref="DiggableDirtPatch"/>, and an existing Shovel prefab onto the Player in the active scene.
    /// Does not generate shovel geometry in code so the Shovel prefab remains freely replaceable.
    /// </summary>
    public static class ShovelAndMiningSetup
    {
        private const string ShovelPrefabPath = "Assets/Prefabs/Shovel.prefab";
        private const string DirtPatchPrefabPath = "Assets/Prefabs/DiggableDirtPatch.prefab";
        private const string InputActionsPath = "Assets/InputSystem_Actions.inputactions";

        [MenuItem("Tools/Archeology/Wire Player Mining In Active Scene")]
        public static void WirePlayerMiningInActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();

            PlayerMovement movement = Object.FindFirstObjectByType<PlayerMovement>();
            GameObject playerObj = movement != null ? movement.gameObject : GameObject.Find("Player");
            if (playerObj == null)
            {
                Debug.LogWarning("[Archeology] Could not find a 'Player' GameObject in the active scene.");
                return;
            }

            PlayerCam playerCamScript = Object.FindFirstObjectByType<PlayerCam>();
            Camera cam = playerCamScript != null ? playerCamScript.GetComponent<Camera>() : Camera.main;
            if (cam == null)
            {
                cam = Object.FindFirstObjectByType<Camera>();
            }

            Transform holderParent = cam != null ? cam.transform : playerObj.transform;

            // Create or reuse ToolHolder under Camera so any equipped shovel follows pitch & yaw
            Transform toolHolder = holderParent.Find("ToolHolder");
            if (toolHolder == null)
            {
                GameObject holderGo = new GameObject("ToolHolder");
                Undo.RegisterCreatedObjectUndo(holderGo, "Create ToolHolder");
                holderGo.transform.SetParent(holderParent, false);
                holderGo.transform.localPosition = new Vector3(0.42f, -0.35f, 0.72f);
                holderGo.transform.localRotation = Quaternion.Euler(12f, -15f, 4f);
                toolHolder = holderGo.transform;
            }

            // Use an existing scene shovel under ToolHolder if present, otherwise reference the Shovel prefab asset
            Shovel shovelRef = toolHolder.GetComponentInChildren<Shovel>(true);
            if (shovelRef == null)
            {
                GameObject shovelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ShovelPrefabPath);
                if (shovelPrefab != null)
                {
                    shovelRef = shovelPrefab.GetComponent<Shovel>();
                }
            }

            Mining mining = playerObj.GetComponent<Mining>();
            if (mining == null)
            {
                mining = Undo.AddComponent<Mining>(playerObj);
            }

            CameraShake camShake = null;
            if (cam != null)
            {
                camShake = cam.GetComponent<CameraShake>();
                if (camShake == null)
                {
                    camShake = Undo.AddComponent<CameraShake>(cam.gameObject);
                }
            }

            SerializedObject serializedMining = new SerializedObject(mining);
            serializedMining.FindProperty("playerCamera").objectReferenceValue = cam;
            serializedMining.FindProperty("cameraShake").objectReferenceValue = camShake;
            serializedMining.FindProperty("toolHoldPoint").objectReferenceValue = toolHolder;
            if (shovelRef != null)
            {
                serializedMining.FindProperty("equippedShovel").objectReferenceValue = shovelRef;
            }

            InputActionReference attackRef = FindInputActionReference(InputActionsPath, "Player/Attack");
            if (attackRef != null)
            {
                serializedMining.FindProperty("mineAction").objectReferenceValue = attackRef;
            }

            serializedMining.ApplyModifiedProperties();

            // Instantiate the DiggableDirtPatch prefab to the player's right if not already present
            if (Object.FindFirstObjectByType<DiggableDirtPatch>() == null)
            {
                GameObject dirtPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DirtPatchPrefabPath);
                if (dirtPrefab != null)
                {
                    GameObject dirtInstance = (GameObject)PrefabUtility.InstantiatePrefab(dirtPrefab);
                    Undo.RegisterCreatedObjectUndo(dirtInstance, "Instantiate DiggableDirtPatch Prefab");
                    Vector3 playerPos = playerObj.transform.position;
                    dirtInstance.transform.position = new Vector3(playerPos.x + 3.5f, 0f, playerPos.z);
                }
                else
                {
                    Debug.LogWarning($"[Archeology] Could not find DiggableDirtPatch prefab at {DirtPatchPrefabPath}.");
                }
            }

            EditorSceneManager.MarkSceneDirty(activeScene);
            Selection.activeGameObject = playerObj;
            Debug.Log("[Archeology] Wired Mining on Player using the Shovel prefab asset.");
        }

        private static Material GetOrCreateUrpMaterial(string assetPath, Color baseColor, float metallic, float smoothness)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
                return existing;

            EnsureFolder(Path.GetDirectoryName(assetPath));

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(urpLit);
            mat.SetColor("_BaseColor", baseColor);
            mat.SetColor("_Color", baseColor);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);

            AssetDatabase.CreateAsset(mat, assetPath);
            return mat;
        }

        private static InputActionReference FindInputActionReference(string inputActionsAssetPath, string actionNameOrPath)
        {
            Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(inputActionsAssetPath);
            if (subAssets == null)
                return null;

            foreach (Object obj in subAssets)
            {
                if (obj is InputActionReference reference && reference.action != null)
                {
                    string fullPath = reference.action.actionMap != null
                        ? $"{reference.action.actionMap.name}/{reference.action.name}"
                        : reference.action.name;

                    if (fullPath == actionNameOrPath || reference.action.name == actionNameOrPath)
                    {
                        return reference;
                    }
                }
            }

            return null;
        }

        private static void EnsureFolder(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath))
                return;

            string normalized = folderPath.Replace("\\", "/");
            if (AssetDatabase.IsValidFolder(normalized))
                return;

            string[] parts = normalized.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
