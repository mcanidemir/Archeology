using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Archeology.UI
{
    /// <summary>
    /// Persists and applies player-configurable settings (mouse sensitivity and master audio volume)
    /// across both the Start Screen and the in-game ESC Pause Menu.
    /// </summary>
    public static class GameSettings
    {
        private const string SensitivityKey = "Archeology_MouseSensitivity";
        private const string VolumeKey = "Archeology_MasterVolume";
        private const string TargetFpsKey = "Archeology_TargetFps";
        private const string VSyncKey = "Archeology_VSync";
        private const string MonitorIndexKey = "Archeology_MonitorIndex";
        private const string BrightnessKey = "Archeology_Brightness";
        private const string BloomKey = "Archeology_Bloom";

        public const float MinSensitivity = 1f;
        public const float MaxSensitivity = 100f;
        public const float DefaultSensitivity = 40f;
        public const float DefaultVolume = 0.8f;
        public const float MinBrightness = -1.5f;
        public const float MaxBrightness = 1.5f;
        public const float DefaultBrightness = 0f;
        public const float MinBloom = 0f;
        public const float MaxBloom = 1.5f;
        public const float DefaultBloom = 0.35f;

        /// <summary>Supported FPS lock presets (-1 = Unlimited).</summary>
        public static readonly int[] FpsPresets = { 30, 60, 144, -1 };
        public const int DefaultTargetFps = 60;
        public const bool DefaultVSync = true;
        /// <summary>-1 = Windows Main Display, 0..N-1 = specific monitor index.</summary>
        public const int DefaultMonitorIndex = -1;

        public static float Sensitivity { get; private set; } = DefaultSensitivity;
        public static float MasterVolume { get; private set; } = DefaultVolume;
        public static int TargetFps { get; private set; } = DefaultTargetFps;
        public static bool VSyncEnabled { get; private set; } = DefaultVSync;
        public static int SelectedMonitorIndex { get; private set; } = DefaultMonitorIndex;
        public static float Brightness { get; private set; } = DefaultBrightness;
        public static float BloomIntensity { get; private set; } = DefaultBloom;

        private static readonly List<DisplayInfo> CachedDisplays = new List<DisplayInfo>(4);
        private static Volume runtimePostVolume;
        private static Tonemapping runtimeTonemapping;
        private static ColorAdjustments runtimeColorAdj;
        private static Bloom runtimeBloom;

        public static void LoadAndApply(PlayerCam playerCam)
        {
            float fallbackSens = playerCam != null ? playerCam.Sensitivity : DefaultSensitivity;
            Sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, fallbackSens), MinSensitivity, MaxSensitivity);
            MasterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, DefaultVolume));
            TargetFps = SanitizeTargetFps(PlayerPrefs.GetInt(TargetFpsKey, DefaultTargetFps));
            VSyncEnabled = PlayerPrefs.GetInt(VSyncKey, DefaultVSync ? 1 : 0) != 0;
            SelectedMonitorIndex = PlayerPrefs.GetInt(MonitorIndexKey, DefaultMonitorIndex);
            Brightness = Mathf.Clamp(PlayerPrefs.GetFloat(BrightnessKey, DefaultBrightness), MinBrightness, MaxBrightness);
            BloomIntensity = Mathf.Clamp(PlayerPrefs.GetFloat(BloomKey, DefaultBloom), MinBloom, MaxBloom);

            ApplySensitivity(playerCam, Sensitivity);
            AudioListener.volume = MasterVolume;
            ApplyDisplayTiming();
            ApplyMonitorSelection();
            ApplyPostProcessing();
        }

        public static void SetBrightness(float evOffset)
        {
            Brightness = Mathf.Clamp(evOffset, MinBrightness, MaxBrightness);
            PlayerPrefs.SetFloat(BrightnessKey, Brightness);
            PlayerPrefs.Save();
            ApplyPostProcessing();
        }

        public static void SetBloomIntensity(float intensity)
        {
            BloomIntensity = Mathf.Clamp(intensity, MinBloom, MaxBloom);
            PlayerPrefs.SetFloat(BloomKey, BloomIntensity);
            PlayerPrefs.Save();
            ApplyPostProcessing();
        }

        public static void ApplyPostProcessing()
        {
            if (runtimePostVolume == null)
            {
                GameObject volObj = new GameObject("GameSettings_GlobalPostVolume");
                Object.DontDestroyOnLoad(volObj);
                runtimePostVolume = volObj.AddComponent<Volume>();
                runtimePostVolume.isGlobal = true;
                runtimePostVolume.priority = 50f;

                VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
                runtimeTonemapping = profile.Add<Tonemapping>(true);
                runtimeTonemapping.mode.overrideState = true;
                runtimeTonemapping.mode.value = TonemappingMode.ACES;

                runtimeColorAdj = profile.Add<ColorAdjustments>(true);
                runtimeColorAdj.postExposure.overrideState = true;

                runtimeBloom = profile.Add<Bloom>(true);
                runtimeBloom.threshold.overrideState = true;
                runtimeBloom.threshold.value = 1.15f;
                runtimeBloom.intensity.overrideState = true;
                runtimeBloom.scatter.overrideState = true;
                runtimeBloom.scatter.value = 0.58f;
                runtimeBloom.clamp.overrideState = true;
                runtimeBloom.clamp.value = 6.0f;

                runtimePostVolume.profile = profile;
            }

            if (runtimeColorAdj != null)
            {
                runtimeColorAdj.active = true;
                runtimeColorAdj.postExposure.value = Brightness;
            }

            if (runtimeBloom != null)
            {
                runtimeBloom.active = BloomIntensity > 0.01f;
                runtimeBloom.intensity.value = BloomIntensity;
            }

            // Ensure URP post-processing is enabled on the player's camera
            Camera[] cams = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
            for (int i = 0; i < cams.Length; i++)
            {
                if (cams[i] == null || cams[i].targetTexture != null)
                    continue;
                UniversalAdditionalCameraData camData = cams[i].GetUniversalAdditionalCameraData();
                if (camData != null && !camData.renderPostProcessing)
                    camData.renderPostProcessing = true;
            }
        }

        public static void SetSensitivity(float value, PlayerCam playerCam)
        {
            Sensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
            PlayerPrefs.SetFloat(SensitivityKey, Sensitivity);
            PlayerPrefs.Save();
            ApplySensitivity(playerCam, Sensitivity);
        }

        public static void SetMasterVolume(float value)
        {
            MasterVolume = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(VolumeKey, MasterVolume);
            PlayerPrefs.Save();
            AudioListener.volume = MasterVolume;
        }

        public static void SetTargetFps(int fps)
        {
            TargetFps = SanitizeTargetFps(fps);
            PlayerPrefs.SetInt(TargetFpsKey, TargetFps);
            PlayerPrefs.Save();
            ApplyDisplayTiming();
        }

        public static void SetVSync(bool enabled)
        {
            VSyncEnabled = enabled;
            PlayerPrefs.SetInt(VSyncKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            ApplyDisplayTiming();
        }

        public static int GetDisplayCount()
        {
            CachedDisplays.Clear();
            Screen.GetDisplayLayout(CachedDisplays);
            return Mathf.Max(1, CachedDisplays.Count);
        }

        public static void SetMonitorIndex(int monitorIndex)
        {
            SelectedMonitorIndex = monitorIndex < 0 ? -1 : monitorIndex;
            PlayerPrefs.SetInt(MonitorIndexKey, SelectedMonitorIndex);
            PlayerPrefs.Save();
            ApplyMonitorSelection();
        }

        public static void ApplyMonitorSelection()
        {
#if !UNITY_EDITOR
            CachedDisplays.Clear();
            Screen.GetDisplayLayout(CachedDisplays);
            if (CachedDisplays.Count == 0)
                return;

            int targetIndex = SelectedMonitorIndex < 0
                ? FindPrimaryDisplayIndex(CachedDisplays)
                : Mathf.Clamp(SelectedMonitorIndex, 0, CachedDisplays.Count - 1);

            DisplayInfo target = CachedDisplays[targetIndex];
            DisplayInfo current = Screen.mainWindowDisplayInfo;

            if (current.name != target.name || current.workArea != target.workArea)
            {
                // Keep Unity's saved monitor preference aligned and move window to the chosen display
                PlayerPrefs.SetInt("UnitySelectMonitor", targetIndex);
                PlayerPrefs.Save();
                Screen.MoveMainWindowTo(target, Vector2Int.zero);
            }
#endif
        }

        private static int FindPrimaryDisplayIndex(List<DisplayInfo> displays)
        {
            // On Windows, the Primary (Main) Display always starts at virtual desktop origin (0, 0).
            for (int i = 0; i < displays.Count; i++)
            {
                RectInt wa = displays[i].workArea;
                if (wa.x >= 0 && wa.x < displays[i].width && wa.y >= 0 && wa.y < displays[i].height)
                    return i;
            }
            return 0;
        }

        public static string FormatFpsLabel(int fps)
        {
            return fps <= 0 ? "UNLIMITED" : $"{fps} FPS";
        }

        private static int SanitizeTargetFps(int fps)
        {
            for (int i = 0; i < FpsPresets.Length; i++)
            {
                if (FpsPresets[i] == fps)
                    return fps;
            }
            return DefaultTargetFps;
        }

        private static void ApplyDisplayTiming()
        {
            if (VSyncEnabled)
            {
                // Sync frame presentation directly to monitor refresh rate for smooth frame pacing
                QualitySettings.vSyncCount = 1;
                Application.targetFrameRate = -1;
            }
            else
            {
                // Disable VSync so Application.targetFrameRate actually takes effect
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = TargetFps;
            }
        }

        private static void ApplySensitivity(PlayerCam playerCam, float value)
        {
            if (playerCam != null)
            {
                playerCam.SetSensitivity(value);
            }
        }
    }
}
