using System;
using System.IO;
using FishNet.Managing;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Archeology.Networking.Editor
{
    /// <summary>
    /// 1) Automatically copies steam_appid.txt (480 / Spacewar) next to every standalone build.
    /// 2) Provides a one-click menu item (and automatic check on scene load) to attach FishySteamworks
    ///    to the scene's NetworkManager.
    /// </summary>
    [InitializeOnLoad]
    public class SteamBuildPostProcessor : IPostprocessBuildWithReport
    {
        public int callbackOrder => 100;

        static SteamBuildPostProcessor()
        {
            EditorApplication.delayCall += TryAutoWireFishySteamworks;
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string sourceAppId = Path.Combine(projectRoot, "steam_appid.txt");
            string buildDir = Path.GetDirectoryName(report.summary.outputPath);

            if (string.IsNullOrEmpty(buildDir))
                return;

            string destAppId = Path.Combine(buildDir, "steam_appid.txt");
            if (File.Exists(sourceAppId))
            {
                File.Copy(sourceAppId, destAppId, true);
            }
            else
            {
                File.WriteAllText(destAppId, "480\n");
            }

            Debug.Log($"[Archeology] Copied steam_appid.txt (480) to build folder: {destAppId}");
        }

        [MenuItem("Tools/Archeology/Setup FishySteamworks Transport")]
        public static void SetupFishySteamworksMenu()
        {
            if (AttachFishySteamworksIfNeeded(true))
            {
                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
                EditorSceneManager.SaveOpenScenes();
                Debug.Log("[Archeology] Attached FishySteamworks to NetworkManager and saved the scene.");
            }
        }

        private static void TryAutoWireFishySteamworks()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            if (AttachFishySteamworksIfNeeded(false))
            {
                EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
                EditorSceneManager.SaveOpenScenes();
                Debug.Log("[Archeology] Auto-attached FishySteamworks to NetworkManager and saved the scene.");
            }
        }

        private static bool AttachFishySteamworksIfNeeded(bool logIfAlreadyPresent)
        {
            Type fishyType = FindTypeByName("FishySteamworks.FishySteamworks");
            if (fishyType == null)
            {
                if (logIfAlreadyPresent)
                    Debug.LogWarning("[Archeology] FishySteamworks package not yet compiled. Wait for UPM import to finish, then re-run.");
                return false;
            }

            NetworkManager nm = UnityEngine.Object.FindFirstObjectByType<NetworkManager>();
            if (nm == null)
            {
                if (logIfAlreadyPresent)
                    Debug.LogWarning("[Archeology] No FishNet NetworkManager found in the active scene.");
                return false;
            }

            if (nm.GetComponent(fishyType) != null)
            {
                if (logIfAlreadyPresent)
                    Debug.Log("[Archeology] FishySteamworks is already attached to NetworkManager.");
                return false;
            }

            nm.gameObject.AddComponent(fishyType);
            return true;
        }

        private static Type FindTypeByName(string fullName)
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type t = assemblies[i].GetType(fullName);
                if (t != null)
                    return t;
            }
            return null;
        }
    }
}
