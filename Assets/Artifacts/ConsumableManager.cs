using System;
using Archeology.Debugging;
using Archeology.Mining;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.Artifacts
{
    public enum ConsumableType
    {
        TNT = 0,
        CaveFlare = 1,
        Espresso = 2
    }

    /// <summary>
    /// Manages stackable expedition consumables ([3] TNT, [4] Cave Flare, [5] Espresso),
    /// spawns their editable prefabs from Resources/Consumables (with procedural fallbacks),
    /// and renders a compact gilded bottom-center consumable hotbar.
    /// </summary>
    public class ConsumableManager : MonoBehaviour
    {
        public static ConsumableManager Instance { get; private set; }

        [Header("Replaceable Prefabs (Auto-loaded from Resources/Consumables)")]
        [SerializeField] private GameObject tntPrefab;
        [SerializeField] private GameObject caveFlarePrefab;
        [SerializeField] private GameObject espressoPrefab;

        [Header("Throw & Boost Tuning")]
        [SerializeField, Min(2f)] private float throwSpeed = 12.5f;
        [SerializeField, Min(0f)] private float throwUpwardBoost = 2.6f;
        [SerializeField, Min(5f)] private float espressoDuration = 25f;

        public int TntCount { get; private set; }
        public int FlareCount { get; private set; }
        public int EspressoCount { get; private set; }
        public bool IsEspressoActive => espressoTimeRemaining > 0f;
        public float SpeedMultiplier => IsEspressoActive ? 1.40f : 1.0f;
        public float SwingCooldownMultiplier => IsEspressoActive ? 0.65f : 1.0f;

        private float espressoTimeRemaining;
        private bool wasEspressoActive;

        // Compact HUD bar
        private GameObject barRoot;
        private Text tntLabel;
        private Text flareLabel;
        private Text espressoLabel;
        private Image tntBg;
        private Image flareBg;
        private Image espressoBg;

        private AudioSource audioSource;
        private AudioClip gulpClip;

        private static readonly Color ColSlotIdle = new Color(0.13f, 0.09f, 0.06f, 0.88f);
        private static readonly Color ColSlotReady = new Color(0.24f, 0.17f, 0.10f, 0.94f);
        private static readonly Color ColSlotActive = new Color(0.56f, 0.36f, 0.08f, 0.96f);
        private static readonly Color ColGoldBorder = new Color(0.86f, 0.67f, 0.28f, 0.92f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            EnsureExists();
        }

        public static ConsumableManager EnsureExists()
        {
            if (Instance != null)
                return Instance;

            Instance = FindFirstObjectByType<ConsumableManager>();
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("ConsumableManager");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ConsumableManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            LoadPrefabsIfNeeded();
            BuildAudio();
            BuildHUD();
            RefreshHUD();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (gulpClip != null) Destroy(gulpClip);
        }

        private void LoadPrefabsIfNeeded()
        {
            if (tntPrefab == null) tntPrefab = Archeology.Prefabs.PrefabRegistry.GetConsumable(ConsumableType.TNT);
            if (caveFlarePrefab == null) caveFlarePrefab = Archeology.Prefabs.PrefabRegistry.GetConsumable(ConsumableType.CaveFlare);
            if (espressoPrefab == null) espressoPrefab = Archeology.Prefabs.PrefabRegistry.GetConsumable(ConsumableType.Espresso);
        }

        public void AddConsumable(ConsumableType type, int amount = 1)
        {
            if (amount <= 0)
                return;

            switch (type)
            {
                case ConsumableType.TNT:       TntCount += amount;      break;
                case ConsumableType.CaveFlare: FlareCount += amount;    break;
                case ConsumableType.Espresso:  EspressoCount += amount; break;
            }

            RefreshHUD();
        }

        public int GetCount(ConsumableType type)
        {
            switch (type)
            {
                case ConsumableType.TNT:       return TntCount;
                case ConsumableType.CaveFlare: return FlareCount;
                case ConsumableType.Espresso:  return EspressoCount;
                default:                       return 0;
            }
        }

        private void Update()
        {
            // Tick Espresso speed & dig boost
            if (espressoTimeRemaining > 0f)
            {
                espressoTimeRemaining -= Time.deltaTime;
                if (espressoTimeRemaining <= 0f)
                {
                    espressoTimeRemaining = 0f;
                    wasEspressoActive = false;
                    EconomyManager.Instance?.ApplyAllUpgradesToScene();
                }
                RefreshHUD();
            }
            else if (wasEspressoActive)
            {
                wasEspressoActive = false;
                EconomyManager.Instance?.ApplyAllUpgradesToScene();
                RefreshHUD();
            }

            bool inGameplay = Cursor.lockState == CursorLockMode.Locked &&
                              !ShopUI.IsAnyShopOpen &&
                              !CustomizationUI.IsOpen &&
                              !ArtifactPickerUI.IsOpen &&
                              !CheatMenu.IsOpen &&
                              !CoopChatUI.IsTyping;

            bool hasAny = TntCount > 0 || FlareCount > 0 || EspressoCount > 0 || IsEspressoActive;
            if (barRoot != null)
            {
                bool show = inGameplay && hasAny;
                if (barRoot.activeSelf != show)
                    barRoot.SetActive(show);
            }

            if (!inGameplay || Keyboard.current == null)
                return;

            PlayerInteraction interaction = FindFirstObjectByType<PlayerInteraction>();
            if (interaction != null && interaction.IsInCleaningMode)
                return;

            if (Keyboard.current.digit3Key.wasPressedThisFrame && TntCount > 0)
            {
                TntCount--;
                ThrowProjectile(ConsumableType.TNT);
                RefreshHUD();
            }
            else if (Keyboard.current.digit4Key.wasPressedThisFrame && FlareCount > 0)
            {
                FlareCount--;
                ThrowProjectile(ConsumableType.CaveFlare);
                RefreshHUD();
            }
            else if (Keyboard.current.digit5Key.wasPressedThisFrame && EspressoCount > 0)
            {
                EspressoCount--;
                DrinkEspresso();
                RefreshHUD();
            }
        }

        private void ThrowProjectile(ConsumableType type)
        {
            Camera cam = ResolvePlayerCamera();
            if (cam == null)
                return;

            Vector3 spawnPos = cam.transform.position + cam.transform.forward * 0.85f + Vector3.down * 0.12f;
            Quaternion spawnRot = cam.transform.rotation;

            GameObject prefab = type == ConsumableType.TNT ? tntPrefab : caveFlarePrefab;
            GameObject instance = prefab != null
                ? Instantiate(prefab, spawnPos, spawnRot)
                : BuildFallbackProjectile(type, spawnPos, spawnRot);

            if (type == ConsumableType.TNT && instance.GetComponent<TntProjectile>() == null)
                instance.AddComponent<TntProjectile>();
            else if (type == ConsumableType.CaveFlare && instance.GetComponent<CaveFlareProjectile>() == null)
                instance.AddComponent<CaveFlareProjectile>();

            Rigidbody rb = instance.GetComponent<Rigidbody>();
            if (rb == null)
                rb = instance.AddComponent<Rigidbody>();

            rb.mass = 0.8f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.linearVelocity = cam.transform.forward * throwSpeed + Vector3.up * throwUpwardBoost;
            rb.angularVelocity = UnityEngine.Random.onUnitSphere * 6f;
        }

        private void DrinkEspresso()
        {
            espressoTimeRemaining = espressoDuration;
            wasEspressoActive = true;

            if (audioSource != null && gulpClip != null)
            {
                audioSource.pitch = 1.05f;
                audioSource.PlayOneShot(gulpClip, 0.7f);
            }

            EconomyManager.Instance?.ApplyAllUpgradesToScene();
        }

        private static Camera ResolvePlayerCamera()
        {
            if (Camera.main != null) return Camera.main;
            PlayerCam pc = FindFirstObjectByType<PlayerCam>();
            if (pc != null) return pc.GetComponent<Camera>();
            return FindFirstObjectByType<Camera>();
        }

        private static GameObject BuildFallbackProjectile(ConsumableType type, Vector3 pos, Quaternion rot)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.transform.SetPositionAndRotation(pos, rot);
            Material mat = new Material(s);
            if (type == ConsumableType.TNT)
            {
                go.name = "TNT_Bundle";
                go.transform.localScale = new Vector3(0.24f, 0.22f, 0.24f);
                mat.color = new Color(0.84f, 0.14f, 0.12f, 1f);
            }
            else
            {
                go.name = "CaveFlare_Stick";
                go.transform.localScale = new Vector3(0.09f, 0.20f, 0.09f);
                mat.color = new Color(1.0f, 0.55f, 0.12f, 1f);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", mat.color);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private void RefreshHUD()
        {
            if (tntLabel != null) tntLabel.text = $"[3] TNT  x{TntCount}";
            if (flareLabel != null) flareLabel.text = $"[4] FLARE  x{FlareCount}";
            if (espressoLabel != null)
            {
                espressoLabel.text = IsEspressoActive
                    ? $"[5] BOOST {Mathf.CeilToInt(espressoTimeRemaining)}s (x{EspressoCount})"
                    : $"[5] ESPRESSO  x{EspressoCount}";
            }

            if (tntBg != null) tntBg.color = TntCount > 0 ? ColSlotReady : ColSlotIdle;
            if (flareBg != null) flareBg.color = FlareCount > 0 ? ColSlotReady : ColSlotIdle;
            if (espressoBg != null) espressoBg.color = IsEspressoActive ? ColSlotActive : (EspressoCount > 0 ? ColSlotReady : ColSlotIdle);
        }

        private void BuildHUD()
        {
            GameObject canvasObj = new GameObject("ConsumablesHudCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas c = canvasObj.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 55;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            barRoot = new GameObject("ConsumablesBar");
            barRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rt = barRoot.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0f, 74f);
            rt.sizeDelta = new Vector2(540f, 40f);

            HorizontalLayoutGroup hlg = barRoot.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            CreateSlot("SlotTNT", barRoot.transform, font, new Color(1f, 0.58f, 0.45f, 1f), out tntBg, out tntLabel);
            CreateSlot("SlotFlare", barRoot.transform, font, new Color(1f, 0.80f, 0.36f, 1f), out flareBg, out flareLabel);
            CreateSlot("SlotEspresso", barRoot.transform, font, new Color(0.62f, 0.95f, 0.62f, 1f), out espressoBg, out espressoLabel);

            barRoot.SetActive(false);
        }

        private static void CreateSlot(string name, Transform parent, Font font, Color textColor, out Image bgOut, out Text txtOut)
        {
            GameObject slot = new GameObject(name);
            slot.transform.SetParent(parent, false);
            bgOut = slot.AddComponent<Image>();
            bgOut.color = ColSlotIdle;
            Outline ol = slot.AddComponent<Outline>();
            ol.effectColor = ColGoldBorder;
            ol.effectDistance = new Vector2(1.2f, -1.2f);

            GameObject tObj = new GameObject("Label");
            tObj.transform.SetParent(slot.transform, false);
            txtOut = tObj.AddComponent<Text>();
            if (font != null) txtOut.font = font;
            txtOut.fontSize = 15;
            txtOut.fontStyle = FontStyle.Bold;
            txtOut.color = textColor;
            txtOut.alignment = TextAnchor.MiddleCenter;
            RectTransform tRt = txtOut.rectTransform;
            tRt.anchorMin = Vector2.zero;
            tRt.anchorMax = Vector2.one;
            tRt.offsetMin = new Vector2(4f, 0f);
            tRt.offsetMax = new Vector2(-4f, 0f);
        }

        private void BuildAudio()
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;

            const int sr = 44100;
            const float dur = 0.28f;
            int len = Mathf.CeilToInt(sr * dur);
            float[] samples = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                float env = Mathf.Exp(-t * 8f) * Mathf.Min(1f, t * 80f);
                float freq = Mathf.Lerp(320f, 880f, t / dur);
                samples[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.45f;
            }

            gulpClip = AudioClip.Create("ProceduralEspressoChime", len, 1, sr, false);
            gulpClip.SetData(samples, 0);
        }
    }
}
