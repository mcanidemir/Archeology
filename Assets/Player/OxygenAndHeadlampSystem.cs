using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Debugging;
using Archeology.Mining;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Archeology.Player
{
    /// <summary>
    /// Manages deep-pit Oxygen (O2) supply and a toggleable [L] Headlamp with rechargeable Battery.
    /// - Surface &amp; shallow depths (&lt; 20m): O2 &amp; Battery recharge rapidly.
    /// - Deep pit (20m..100m): O2 drains faster with depth (suffocating Health at 0 O2,
    ///   with emergency Base rescue dropping 1/3 inventory if Health hits 0).
    /// - Headlamp ([L]): casts a real SpotLight beam from the player camera into dark shafts.
    /// </summary>
    public class OxygenAndHeadlampSystem : MonoBehaviour
    {
        public static OxygenAndHeadlampSystem Instance { get; private set; }

        [Header("Oxygen (O2)")]
        [SerializeField, Min(20f)] private float maxOxygen = 100f;
        [SerializeField, Min(5f)] private float oxygenDrainStartDepth = 20f;
        [SerializeField, Min(0.5f)] private float minOxygenDrainPerSec = 2.0f;
        [SerializeField, Min(1f)] private float maxOxygenDrainPerSec = 6.2f;
        [SerializeField, Min(5f)] private float oxygenRefillPerSec = 28f;
        [SerializeField, Min(1f)] private float suffocationDamagePerSec = 8f;

        [Header("Headlamp Battery ([F] Toggle)")]
        [SerializeField, Min(20f)] private float maxBattery = 100f;
        [SerializeField, Min(0.2f)] private float batteryDrainPerSec = 1.8f;
        [SerializeField, Min(2f)] private float batteryRechargePerSec = 22f;
        [SerializeField, Min(6f)] private float baseLampRange = 26f;
        [SerializeField, Min(2f)] private float baseLampIntensity = 20f;

        public float CurrentOxygen => currentOxygen;
        public float MaxOxygen => maxOxygen;
        public float OxygenNormalized => maxOxygen > 0.01f ? Mathf.Clamp01(currentOxygen / maxOxygen) : 1f;

        public float CurrentBattery => currentBattery;
        public float MaxBattery => maxBattery;
        public float BatteryNormalized => maxBattery > 0.01f ? Mathf.Clamp01(currentBattery / maxBattery) : 1f;
        public bool IsLampOn => lampOn && currentBattery > 0.5f;
        public float CurrentDepthMeters => currentDepthMeters;

        private float currentOxygen;
        private float currentBattery;
        private bool lampOn = false;
        private float currentDepthMeters;
        private float surfaceY = 0.20f;

        private Light headlampLight;
        private Light sunLight;
        private GameObject sunVisualDisc;
        private HealthSystem healthSystem;
        private PlayerMovement playerMovement;
        private PlayerInventory playerInventory;
        private PlayerInteraction playerInteraction;
        private float baseAmbientIntensity;
        private float baseReflectionIntensity;
        private float baseSunIntensity = 1.38f;
        private float currentAdaptiveLampScale = 1f;
        private bool capturedAmbient;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null && pm.GetComponent<OxygenAndHeadlampSystem>() == null)
            {
                pm.gameObject.AddComponent<OxygenAndHeadlampSystem>();
            }
        }

        private void Awake()
        {
            Instance = this;
            currentOxygen = maxOxygen;
            currentBattery = maxBattery;

            playerMovement = GetComponent<PlayerMovement>();
            playerInventory = GetComponent<PlayerInventory>();
            playerInteraction = GetComponent<PlayerInteraction>();
            healthSystem = GetComponent<HealthSystem>();

            baseAmbientIntensity = RenderSettings.ambientIntensity;
            baseReflectionIntensity = RenderSettings.reflectionIntensity;
            capturedAmbient = true;

            // Steady -15% surface/museum ambient (underground darkening is now handled in world-space by VoxelLitDirt!)
            RenderSettings.ambientIntensity = baseAmbientIntensity * 0.85f;
            RenderSettings.reflectionIntensity = baseReflectionIntensity * 0.85f;

            EnsureOverheadSun();
            AttachHeadlampToCamera();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (capturedAmbient)
            {
                RenderSettings.ambientIntensity = baseAmbientIntensity;
                RenderSettings.reflectionIntensity = baseReflectionIntensity;
            }
            if (headlampLight != null)
                Destroy(headlampLight.gameObject);
            if (sunVisualDisc != null)
                Destroy(sunVisualDisc);
        }

        public void ApplyOxygenUpgradeLevel(int level)
        {
            float newMax = 100f + Mathf.Max(0, level) * 35f;
            float delta = newMax - maxOxygen;
            maxOxygen = newMax;
            if (delta > 0f) currentOxygen = Mathf.Min(maxOxygen, currentOxygen + delta);
            else currentOxygen = Mathf.Min(maxOxygen, currentOxygen);
        }

        public void ApplyHeadlampUpgradeLevel(int level)
        {
            float newMax = 100f + Mathf.Max(0, level) * 35f;
            float delta = newMax - maxBattery;
            maxBattery = newMax;
            if (delta > 0f) currentBattery = Mathf.Min(maxBattery, currentBattery + delta);
            else currentBattery = Mathf.Min(maxBattery, currentBattery);

            if (headlampLight != null)
            {
                headlampLight.range = baseLampRange + Mathf.Max(0, level) * 6f;
                headlampLight.intensity = (baseLampIntensity + Mathf.Max(0, level) * 3.5f) * currentAdaptiveLampScale;
            }
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (healthSystem == null) healthSystem = GetComponent<HealthSystem>() ?? HealthSystem.Instance;
            if (headlampLight == null) AttachHeadlampToCamera();

            // Compute current depth below courtyard surface (Y = +0.20m)
            float feetY = transform.position.y - 1.0f;
            currentDepthMeters = Mathf.Max(0f, surfaceY - feetY);

            bool gameplayActive = Cursor.lockState == CursorLockMode.Locked &&
                                  !ShopUI.IsAnyShopOpen &&
                                  !CustomizationUI.IsOpen &&
                                  !ArtifactPickerUI.IsOpen &&
                                  !InventoryUI.IsOpen &&
                                  !CheatMenu.IsOpen &&
                                  !CoopChatUI.IsTyping &&
                                  (playerInteraction == null || !playerInteraction.IsInCleaningMode);

            // Toggle headlamp / flashlight on/off with [F]
            if (gameplayActive && Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
            {
                lampOn = !lampOn;
            }

            UpdateOxygen(dt, gameplayActive);
            UpdateHeadlamp(dt, gameplayActive);
        }

        private void UpdateOxygen(float dt, bool gameplayActive)
        {
            if (currentDepthMeters >= oxygenDrainStartDepth)
            {
                if (!gameplayActive)
                    return;

                float depth01 = Mathf.Clamp01((currentDepthMeters - oxygenDrainStartDepth) / 80f);
                float drain = Mathf.Lerp(minOxygenDrainPerSec, maxOxygenDrainPerSec, depth01);
                currentOxygen = Mathf.Max(0f, currentOxygen - drain * dt);

                if (currentOxygen <= 0.01f && healthSystem != null)
                {
                    healthSystem.TakeDamage(suffocationDamagePerSec * dt);
                    if (healthSystem.IsDead)
                    {
                        HandleEmergencyPassOut();
                    }
                }
            }
            else
            {
                currentOxygen = Mathf.Min(maxOxygen, currentOxygen + oxygenRefillPerSec * dt);
                // Gently recover health back at the surface
                if (healthSystem != null && currentDepthMeters < 5f && healthSystem.CurrentHealth < healthSystem.MaxHealth)
                {
                    healthSystem.Heal(10f * dt);
                }
            }
        }

        private void UpdateHeadlamp(float dt, bool gameplayActive)
        {
            bool atSurface = currentDepthMeters < 8f;
            if (atSurface)
            {
                currentBattery = Mathf.Min(maxBattery, currentBattery + batteryRechargePerSec * dt);
            }
            else if (lampOn && currentBattery > 0f && gameplayActive)
            {
                currentBattery = Mathf.Max(0f, currentBattery - batteryDrainPerSec * dt);
            }

            if (headlampLight != null)
            {
                bool activeLight = lampOn && currentBattery > 0.5f;
                headlampLight.enabled = activeLight;

                if (activeLight)
                {
                    // Distance-adaptive auto-dimming: prevents inverse-square whiteout when facing close dirt blocks
                    Vector3 origin = headlampLight.transform.position + headlampLight.transform.forward * 0.35f;
                    float targetScale = 1f;
                    if (Physics.SphereCast(origin, 0.25f, headlampLight.transform.forward, out RaycastHit hit, 6.5f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        float surfaceDist = hit.distance + 0.35f;
                        float dist01 = Mathf.Clamp01((surfaceDist - 0.85f) / 5.5f);
                        targetScale = Mathf.Lerp(0.16f, 1.0f, Mathf.SmoothStep(0f, 1f, dist01));
                    }
                    currentAdaptiveLampScale = Mathf.Lerp(currentAdaptiveLampScale, targetScale, 1f - Mathf.Exp(-10f * dt));

                    // Subtle realistic flicker when battery drops below 15%
                    float norm = BatteryNormalized;
                    float flicker = norm < 0.15f
                        ? (Mathf.PerlinNoise(Time.time * 18f, 1.3f) > 0.35f ? 1f : 0.25f)
                        : 1f;
                    int lvl = EconomyManager.Instance != null ? EconomyManager.Instance.GetUpgradeLevel("tool_headlamp_battery") : 0;
                    headlampLight.intensity = (baseLampIntensity + lvl * 3.5f) * currentAdaptiveLampScale * flicker;
                }
            }
        }

        /// <summary>
        /// Ensures a high-overhead Realtime shadow-casting Sun (Directional Light) and visible glowing sun disc
        /// exist above the world. Underground darkness and tunnel sky-spill are computed in world-space per voxel
        /// inside DiggableDirtPatch + VoxelLitDirt.shader (no camera-based ambient dimming).
        /// </summary>
        private void EnsureOverheadSun()
        {
            Light[] existingLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < existingLights.Length; i++)
            {
                if (existingLights[i].type == LightType.Directional)
                {
                    sunLight = existingLights[i];
                    break;
                }
            }

            if (sunLight == null)
            {
                GameObject sunObj = new GameObject("OverheadSun_DirectionalLight");
                sunLight = sunObj.AddComponent<Light>();
                sunLight.type = LightType.Directional;
            }

            // Angled overhead sunlight (72 deg) so sunbeams pour straight down shafts and bend around tunnel mouths
            sunLight.transform.rotation = Quaternion.Euler(72f, -28f, 0f);
            sunLight.color = new Color(1.0f, 0.94f, 0.82f, 1f);
            sunLight.intensity = baseSunIntensity;
            sunLight.shadows = LightShadows.Soft;
            sunLight.shadowStrength = 0.90f;
            sunLight.shadowBias = 0.015f;
            sunLight.shadowNormalBias = 0.08f;
            sunLight.renderMode = LightRenderMode.ForcePixel;

            // Visible glowing Sun disc high in the sky along the reverse light direction
            sunVisualDisc = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sunVisualDisc.name = "OverheadSun_VisualDisc";
            Collider col = sunVisualDisc.GetComponent<Collider>();
            if (col != null) Destroy(col);

            Vector3 sunDir = -sunLight.transform.forward;
            sunVisualDisc.transform.position = new Vector3(8f, 0f, 50f) + sunDir * 240f;
            sunVisualDisc.transform.localScale = Vector3.one * 22f;

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard");
            Material sunMat = new Material(unlit);
            Color sunGlow = new Color(1.0f, 0.96f, 0.78f, 1f);
            if (sunMat.HasProperty("_BaseColor")) sunMat.SetColor("_BaseColor", sunGlow);
            sunMat.color = sunGlow;
            MeshRenderer mr = sunVisualDisc.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = sunMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
        }

        private void HandleEmergencyPassOut()
        {
            Vector3 passOutPos = transform.position;
            if (playerInventory != null && playerInventory.Count > 0)
            {
                int dropCount = Mathf.Max(1, Mathf.FloorToInt(playerInventory.Count / 3f));
                List<InventoryItem> pool = new List<InventoryItem>(playerInventory.Items);
                for (int i = 0; i < dropCount && pool.Count > 0; i++)
                {
                    int idx = Random.Range(0, pool.Count);
                    InventoryItem item = pool[idx];
                    pool.RemoveAt(idx);
                    if (playerInventory.RemoveItem(item))
                    {
                        InventoryUI.SpawnDroppedWorldItem(item, passOutPos + new Vector3(Random.Range(-0.6f, 0.6f), 0.3f, Random.Range(-0.6f, 0.6f)));
                    }
                }
            }

            if (healthSystem != null) healthSystem.RestoreFull();
            currentOxygen = maxOxygen;
            currentBattery = maxBattery;

            CleaningStation station = FindFirstObjectByType<CleaningStation>();
            Vector3 safePos = station != null
                ? station.transform.position + station.transform.forward * 2.2f + Vector3.up * 1.15f
                : new Vector3(7.0f, 1.45f, 29.5f);

            if (playerMovement != null)
                playerMovement.Teleport(safePos);
        }

        private void AttachHeadlampToCamera()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                PlayerCam pc = FindFirstObjectByType<PlayerCam>();
                if (pc != null) cam = pc.GetComponent<Camera>();
            }
            if (cam == null)
                cam = FindFirstObjectByType<Camera>();
            if (cam == null)
                return;

            GameObject lampObj = new GameObject("PlayerHeadlampLight");
            lampObj.transform.SetParent(cam.transform, false);
            lampObj.transform.localPosition = new Vector3(0f, 0.14f, 0.15f);
            lampObj.transform.localRotation = Quaternion.identity;

            headlampLight = lampObj.AddComponent<Light>();
            headlampLight.type = LightType.Spot;
            headlampLight.spotAngle = 64f;
            headlampLight.innerSpotAngle = 22f;
            headlampLight.range = baseLampRange;
            headlampLight.intensity = baseLampIntensity;
            headlampLight.color = new Color(1.0f, 0.94f, 0.80f, 1f);
            headlampLight.shadows = LightShadows.None;
            headlampLight.enabled = lampOn;
        }
    }
}
