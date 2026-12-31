using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Handheld Relic Radar tool unlocked at the Yellow Tool Upgrades shop (Lv.1: 12m, Lv.2: 25m, Lv.3: Unlimited).
    /// Press '2' to equip the Radar in your hand (hiding the Shovel) and '1' to switch back to the Shovel.
    /// Beeps faster and higher-pitched—with a synchronized blinking LED—the closer you get to a buried artifact.
    /// </summary>
    public class RelicCompassArrow : MonoBehaviour
    {
        public static RelicCompassArrow Instance { get; private set; }
        public static bool IsRadarEquipped => Instance != null && Instance.radarEquipped && Instance.compassLevel > 0;

        [Header("Handheld Model (Replaceable)")]
        [Tooltip("Optional custom 3D radar/detector prefab to hold in hand instead of the default procedural detector.")]
        [SerializeField] private GameObject customRadarPrefab;
        [SerializeField] private Vector3 handLocalPosition = new Vector3(0.36f, -0.28f, 0.62f);
        [SerializeField] private Vector3 handLocalEuler = new Vector3(10f, -16f, 0f);

        [Header("Beep Timing, Aim Cone & Pitch")]
        [Tooltip("Half-angle (degrees) around the crosshair within which the radar detects and beeps at the closest artifact.")]
        [SerializeField, Range(5f, 75f)] private float detectionConeAngle = 28f;
        [SerializeField] private float maxBeepInterval = 1.20f;
        [SerializeField] private float minBeepInterval = 0.09f;
        [SerializeField] private float minPitch = 0.90f;
        [SerializeField] private float maxPitch = 1.55f;
        [SerializeField, Range(0f, 1f)] private float beepVolume = 0.55f;

        public int CompassLevel => compassLevel;
        public float DetectionRange => compassLevel <= 0 ? 0f : (compassLevel == 1 ? 12f : (compassLevel == 2 ? 25f : float.MaxValue));

        private int compassLevel;
        private bool radarEquipped;

        private GameObject radarVisualRoot;
        private MeshRenderer ledRenderer;
        private Material ledMat;
        private Material bodyMat;
        private Material brassMat;
        private Material screenMat;

        private AudioSource audioSource;
        private AudioClip radarBeepClip;

        private Mining.Mining playerMining;
        private CollectibleArtifact currentTarget;
        private float nextScanTime;
        private float beepTimer;
        private float ledFlashTimer;

        // Compact bottom-center tool hotbar ([1] Shovel | [2] Radar)
        private GameObject hotbarRoot;
        private Image slot1Bg;
        private Image slot2Bg;
        private Text slot2Label;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color LedIdleColor = new Color(0.08f, 0.25f, 0.12f, 1f);
        private static readonly Color LedFarColor = new Color(0.95f, 0.78f, 0.20f, 1f);
        private static readonly Color LedCloseColor = new Color(0.18f, 1.0f, 0.35f, 1f);
        private static readonly Color SlotActiveColor = new Color(0.58f, 0.16f, 0.13f, 0.95f);
        private static readonly Color SlotInactiveColor = new Color(0.13f, 0.09f, 0.06f, 0.88f);

        public static RelicCompassArrow EnsureOnMainCamera()
        {
            if (Instance != null)
                return Instance;

            RelicCompassArrow existing = FindFirstObjectByType<RelicCompassArrow>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }

            Camera cam = Camera.main;
            if (cam == null)
            {
                PlayerCam playerCam = FindFirstObjectByType<PlayerCam>();
                if (playerCam != null)
                    cam = playerCam.GetComponent<Camera>();
            }
            if (cam == null)
                cam = FindFirstObjectByType<Camera>();
            if (cam == null)
                return null;

            GameObject holder = new GameObject("RelicRadarTool");
            holder.transform.SetParent(cam.transform, false);
            Instance = holder.AddComponent<RelicCompassArrow>();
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
            playerMining = FindFirstObjectByType<Mining.Mining>();
            BuildHandheldVisual();
            BuildProceduralBeepAudio();
            BuildHotbarUI();
            SetEquipped(false);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (radarBeepClip != null) Destroy(radarBeepClip);
            if (ledMat != null) Destroy(ledMat);
            if (bodyMat != null) Destroy(bodyMat);
            if (brassMat != null) Destroy(brassMat);
            if (screenMat != null) Destroy(screenMat);
        }

        public void SetCompassLevel(int level)
        {
            compassLevel = Mathf.Clamp(level, 0, 3);
            if (compassLevel <= 0 && radarEquipped)
            {
                SetEquipped(false);
            }
            RefreshHotbarUI();
        }

        private void Update()
        {
            bool inActiveGameplay = Cursor.lockState == CursorLockMode.Locked;
            if (hotbarRoot != null)
            {
                bool showHotbar = compassLevel > 0 && inActiveGameplay;
                if (hotbarRoot.activeSelf != showHotbar)
                    hotbarRoot.SetActive(showHotbar);
            }

            if (compassLevel <= 0 || !inActiveGameplay)
            {
                if (radarVisualRoot != null && radarVisualRoot.activeSelf && !inActiveGameplay)
                    radarVisualRoot.SetActive(false);
                return;
            }

            // Re-show radar visual if returning from menu/shop while slot 2 is selected
            if (radarEquipped && radarVisualRoot != null && !radarVisualRoot.activeSelf)
                radarVisualRoot.SetActive(true);

            // Hotbar switching: [1] = Shovel, [2] = Relic Radar
            if (Keyboard.current != null)
            {
                if (Keyboard.current.digit1Key.wasPressedThisFrame && radarEquipped)
                {
                    SetEquipped(false);
                }
                else if (Keyboard.current.digit2Key.wasPressedThisFrame && !radarEquipped)
                {
                    SetEquipped(true);
                }
            }

            if (!radarEquipped)
                return;

            UpdateHandheldSway();
            UpdateRadarScanAndBeep();
        }

        private void SetEquipped(bool equipRadar)
        {
            radarEquipped = equipRadar && compassLevel > 0;
            beepTimer = 0f;
            ledFlashTimer = 0f;

            if (radarVisualRoot != null)
                radarVisualRoot.SetActive(radarEquipped);

            if (playerMining == null)
                playerMining = FindFirstObjectByType<Mining.Mining>();

            if (playerMining != null && playerMining.EquippedShovel != null)
            {
                playerMining.EquippedShovel.gameObject.SetActive(!radarEquipped);
            }

            RefreshHotbarUI();
        }

        private void UpdateHandheldSway()
        {
            if (radarVisualRoot == null)
                return;

            float t = Time.time * 1.8f;
            Vector3 sway = new Vector3(Mathf.Cos(t * 0.5f) * 0.004f, Mathf.Sin(t) * 0.006f, 0f);
            radarVisualRoot.transform.localPosition = handLocalPosition + sway;
        }

        private void UpdateRadarScanAndBeep()
        {
            if (Time.time >= nextScanTime || currentTarget == null || currentTarget.IsOnCleaningStation)
            {
                nextScanTime = Time.time + 0.18f;
                currentTarget = FindNearestArtifactInRange(DetectionRange);
            }

            if (ledFlashTimer > 0f)
            {
                ledFlashTimer -= Time.deltaTime;
                if (ledFlashTimer <= 0f)
                    SetLedColor(LedIdleColor, 0f);
            }

            if (currentTarget == null)
                return;

            Transform camTf = transform.parent != null ? transform.parent : transform;
            Vector3 toTarget = currentTarget.transform.position - camTf.position;
            float dist = toTarget.magnitude;
            if (dist <= 0.001f)
                return;

            // Only beep when the player is looking toward the closest artifact within the directional cone
            Vector3 dirToTarget = toTarget / dist;
            float minDot = Mathf.Cos(detectionConeAngle * Mathf.Deg2Rad);
            float lookDot = Vector3.Dot(camTf.forward, dirToTarget);
            if (lookDot < minDot)
            {
                // Keep beepTimer primed slightly so sweeping onto the relic pings responsively
                beepTimer = Mathf.Min(beepTimer, 0.06f);
                return;
            }

            // Smooth exponential proximity curve: slow beeps at edge of range, rapid frantic beeps right over relic
            float effectiveMax = compassLevel == 1 ? 18f : (compassLevel == 2 ? 45f : 115f);
            float proximity = Mathf.Clamp01(Mathf.InverseLerp(effectiveMax, 1.0f, dist));
            float curved = proximity * proximity;
            float interval = Mathf.Lerp(maxBeepInterval, minBeepInterval, curved);

            beepTimer -= Time.deltaTime;
            if (beepTimer <= 0f)
            {
                beepTimer = interval;

                float pitch = Mathf.Lerp(minPitch, maxPitch, proximity);
                if (audioSource != null && radarBeepClip != null)
                {
                    audioSource.pitch = pitch;
                    audioSource.PlayOneShot(radarBeepClip, beepVolume);
                }

                // Flash the handheld radar's LED in the exact rarity color of the detected artifact!
                Color targetCol = currentTarget.RarityColor;
                SetLedColor(targetCol, Mathf.Lerp(2.0f, 3.2f, proximity));
                ledFlashTimer = Mathf.Min(0.14f, interval * 0.62f);
            }
        }

        private void SetLedColor(Color color, float emissionIntensity)
        {
            if (ledMat == null)
                return;

            if (ledMat.HasProperty(BaseColorId)) ledMat.SetColor(BaseColorId, color);
            ledMat.color = color;
            if (ledMat.HasProperty(EmissionColorId)) ledMat.SetColor(EmissionColorId, color * emissionIntensity);

            if (screenMat != null)
            {
                Color screenTint = emissionIntensity > 0.05f
                    ? Color.Lerp(new Color(0.06f, 0.14f, 0.10f, 1f), color, 0.35f)
                    : new Color(0.06f, 0.14f, 0.10f, 1f);
                if (screenMat.HasProperty(BaseColorId)) screenMat.SetColor(BaseColorId, screenTint);
                screenMat.color = screenTint;
            }
        }

        private CollectibleArtifact FindNearestArtifactInRange(float maxRange)
        {
            CollectibleArtifact[] all = FindObjectsByType<CollectibleArtifact>(FindObjectsSortMode.None);
            Vector3 origin = transform.parent != null ? transform.parent.position : transform.position;
            float bestDistSq = maxRange >= float.MaxValue * 0.5f ? float.MaxValue : maxRange * maxRange;
            CollectibleArtifact best = null;

            for (int i = 0; i < all.Length; i++)
            {
                CollectibleArtifact art = all[i];
                if (art == null || art.IsOnCleaningStation || !art.gameObject.activeInHierarchy)
                    continue;

                float dSq = (art.transform.position - origin).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = art;
                }
            }

            return best;
        }

        private void RefreshHotbarUI()
        {
            if (slot1Bg != null) slot1Bg.color = !radarEquipped ? SlotActiveColor : SlotInactiveColor;
            if (slot2Bg != null) slot2Bg.color = radarEquipped ? SlotActiveColor : SlotInactiveColor;
            if (slot2Label != null)
            {
                string rangeTxt = compassLevel == 1 ? "12m" : (compassLevel == 2 ? "25m" : "MAX");
                slot2Label.text = $"[2] RADAR ({rangeTxt})";
            }
        }

        private void BuildHandheldVisual()
        {
            radarVisualRoot = new GameObject("HandheldRelicRadar");
            radarVisualRoot.transform.SetParent(transform, false);
            radarVisualRoot.transform.localPosition = handLocalPosition;
            radarVisualRoot.transform.localRotation = Quaternion.Euler(handLocalEuler);

            if (customRadarPrefab != null)
            {
                GameObject custom = Instantiate(customRadarPrefab, radarVisualRoot.transform);
                custom.transform.localPosition = Vector3.zero;
                custom.transform.localRotation = Quaternion.identity;
                DisableColliders(custom);
                return;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            bodyMat = MakeMat(shader, new Color(0.18f, 0.19f, 0.22f, 1f), 0.45f, 0.5f);
            brassMat = MakeMat(shader, new Color(0.86f, 0.68f, 0.26f, 1f), 0.75f, 0.85f);
            screenMat = MakeMat(shader, new Color(0.06f, 0.14f, 0.10f, 1f), 0.85f, 0.1f);
            ledMat = MakeMat(shader, LedIdleColor, 0.8f, 0.1f);
            ledMat.EnableKeyword("_EMISSION");

            // Handle grip
            CreatePart("Grip", PrimitiveType.Cylinder, new Vector3(0f, -0.10f, -0.02f), new Vector3(0.042f, 0.09f, 0.042f), Vector3.zero, bodyMat);
            // Main detector body box
            CreatePart("Body", PrimitiveType.Cube, new Vector3(0f, 0.02f, 0.02f), new Vector3(0.13f, 0.14f, 0.06f), new Vector3(-12f, 0f, 0f), bodyMat);
            // Brass frame around radar display
            CreatePart("BrassFrame", PrimitiveType.Cube, new Vector3(0f, 0.03f, -0.012f), new Vector3(0.115f, 0.095f, 0.012f), new Vector3(-12f, 0f, 0f), brassMat);
            // Dark green radar screen
            CreatePart("Screen", PrimitiveType.Cube, new Vector3(0f, 0.03f, -0.018f), new Vector3(0.095f, 0.075f, 0.008f), new Vector3(-12f, 0f, 0f), screenMat);
            // Front antenna stem + brass sensor coil
            CreatePart("AntennaStem", PrimitiveType.Cylinder, new Vector3(0f, 0.12f, 0.04f), new Vector3(0.014f, 0.06f, 0.014f), new Vector3(25f, 0f, 0f), brassMat);
            CreatePart("SensorDish", PrimitiveType.Cylinder, new Vector3(0f, 0.17f, 0.07f), new Vector3(0.085f, 0.010f, 0.085f), new Vector3(70f, 0f, 0f), brassMat);

            // Blinking proximity LED right on top of the detector!
            GameObject led = CreatePart("ProximityLED", PrimitiveType.Sphere, new Vector3(0f, 0.075f, -0.018f), Vector3.one * 0.028f, Vector3.zero, ledMat);
            ledRenderer = led.GetComponent<MeshRenderer>();
        }

        private GameObject CreatePart(string name, PrimitiveType type, Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(radarVisualRoot.transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(euler);
            go.transform.localScale = scale;
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return go;
        }

        private static Material MakeMat(Shader shader, Color col, float smoothness, float metallic)
        {
            Material m = new Material(shader);
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, col);
            m.color = col;
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", metallic);
            return m;
        }

        private void BuildProceduralBeepAudio()
        {
            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
                audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            audioSource.spatialBlend = 0f;

            // Crisp electronic radar ping (~0.075s)
            const int sampleRate = 44100;
            const float duration = 0.075f;
            int samples = Mathf.RoundToInt(sampleRate * duration);
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / sampleRate;
                float attack = Mathf.Clamp01(t / 0.003f);
                float decay = Mathf.Exp(-t * 34f);
                float tone = Mathf.Sin(2f * Mathf.PI * 920f * t) + Mathf.Sin(2f * Mathf.PI * 1840f * t) * 0.25f;
                data[i] = tone * attack * decay * 0.45f;
            }

            radarBeepClip = AudioClip.Create("ProceduralRadarBeep", samples, 1, sampleRate, false);
            radarBeepClip.SetData(data, 0);
        }

        private void BuildHotbarUI()
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) font = Font.CreateDynamicFontFromOSFont("Georgia", 16);

            GameObject canvasObj = new GameObject("ToolHotbarCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 90;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            hotbarRoot = new GameObject("ToolHotbar", typeof(RectTransform));
            hotbarRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rt = hotbarRoot.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.offsetMin = new Vector2(-190f, 22f);
            rt.offsetMax = new Vector2(190f, 68f);

            HorizontalLayoutGroup hLayout = hotbarRoot.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 10f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = true;

            slot1Bg = CreateHotbarSlot(hotbarRoot.transform, font, "[1] SHOVEL", out _);
            slot2Bg = CreateHotbarSlot(hotbarRoot.transform, font, "[2] RADAR", out slot2Label);
            hotbarRoot.SetActive(false);
        }

        private static Image CreateHotbarSlot(Transform parent, Font font, string text, out Text labelOut)
        {
            GameObject slot = new GameObject(text, typeof(RectTransform));
            slot.transform.SetParent(parent, false);
            Image bg = slot.AddComponent<Image>();
            bg.color = SlotInactiveColor;
            bg.raycastTarget = false;

            Outline outline = slot.AddComponent<Outline>();
            outline.effectColor = new Color(0.80f, 0.58f, 0.19f, 1f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            GameObject txtGo = new GameObject("Label", typeof(RectTransform));
            txtGo.transform.SetParent(slot.transform, false);
            RectTransform trt = txtGo.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;

            Text txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.text = text;
            txt.fontSize = 18;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(0.96f, 0.84f, 0.45f, 1f);
            txt.raycastTarget = false;
            labelOut = txt;
            return bg;
        }

        private static void DisableColliders(GameObject go)
        {
            Collider[] cols = go.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
                cols[i].enabled = false;
        }
    }
}
