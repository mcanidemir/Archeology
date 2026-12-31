using System;
using Steamworks;
using UnityEngine;

namespace Archeology.Networking
{
    /// <summary>
    /// Minimal Steamworks.NET lifecycle manager (Spacewar AppID 480 for development).
    /// Initializes SteamAPI, pumps Steam callbacks every frame, and shuts down cleanly on exit.
    /// </summary>
    [DisallowMultipleComponent]
    public class SteamManager : MonoBehaviour
    {
        private static SteamManager instance;
        private static bool everInitialized;

        public static bool Initialized { get; private set; }
        public static string InitError { get; private set; } = string.Empty;
        public static string PersonaName => Initialized ? SteamFriends.GetPersonaName() : string.Empty;

        public static void EnsureExists()
        {
            if (instance != null)
                return;

            instance = FindFirstObjectByType<SteamManager>();
            if (instance != null)
                return;

            GameObject go = new GameObject("SteamManager");
            instance = go.AddComponent<SteamManager>();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);

            if (everInitialized)
            {
                Initialized = true;
                return;
            }

            try
            {
                if (!Packsize.Test())
                {
                    InitError = "Steamworks Packsize mismatch";
                    Debug.LogError("[SteamManager] Steamworks.NET Packsize test failed.");
                    return;
                }

                if (!DllCheck.Test())
                {
                    InitError = "Steamworks DLL check failed";
                    Debug.LogError("[SteamManager] Steamworks.NET DllCheck failed.");
                    return;
                }

                Initialized = SteamAPI.Init();
                if (!Initialized)
                {
                    InitError = "Launch Steam first (Spacewar 480)";
                    Debug.LogWarning("[SteamManager] SteamAPI.Init() failed. Make sure the Steam desktop client is running and steam_appid.txt contains 480.");
                    return;
                }

                everInitialized = true;
                InitError = string.Empty;
                Debug.Log($"[SteamManager] Steam initialized as '{SteamFriends.GetPersonaName()}' (AppID {SteamUtils.GetAppID().m_AppId}).");
            }
            catch (Exception ex)
            {
                Initialized = false;
                InitError = ex.Message;
                Debug.LogError($"[SteamManager] Steam initialization exception: {ex}");
            }
        }

        private void Update()
        {
            if (Initialized)
            {
                SteamAPI.RunCallbacks();
            }
        }

        private void OnApplicationQuit()
        {
            ShutdownSteam();
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
                ShutdownSteam();
            }
        }

        private static void ShutdownSteam()
        {
            if (!Initialized)
                return;

            Initialized = false;
            everInitialized = false;
            SteamAPI.Shutdown();
        }
    }
}
