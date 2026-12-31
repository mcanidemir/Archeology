using System;
using Archeology.Artifacts;
using Archeology.Mining;
using Archeology.Player;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Full-screen / modal Bean Customization Menu featuring a live rotating 3D Bean Preview
    /// (Cyclops Eye, Butt Cheeks, Shovel, Santa Hat, Top Hat, Eyeglass, Monocle, and Bean Color).
    /// Used both before entering a lobby and in-game via the Courtyard Wardrobe.
    /// </summary>
    public class CustomizationUI : MonoBehaviour
    {
        public static CustomizationUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.isOpen;
        public static int LastClosedFrame { get; private set; } = -1;

        private bool isOpen;
        private bool isPreLobbyMode;
        private Action onContinueCallback;
        private Action onBackCallback;

        private Canvas canvas;
        private GameObject panelRoot;
        private Font uiFont;

        private Text headerTitleText;
        private Text headerSubtitleText;
        private Text continueBtnText;
        private GameObject backBtnObj;

        private Image[] hatBtnBgs;
        private Image[] eyewearBtnBgs;
        private Image[] colorBtnBgs;

        // Live 3D studio preview rig (only renders while UI is open -> 0 FPS overhead during gameplay)
        private GameObject previewRigRoot;
        private Camera previewCamera;
        private RenderTexture previewRT;
        private Transform previewBeanPivot;
        private MeshRenderer previewBodyMr;
        private MeshRenderer[] previewCheekMrs;
        private Material previewBodyMat;
        private RawImage previewRawImage;
        private float previewYaw = 25f;
        private bool isDraggingPreview;
        private Vector2 lastDragMousePos;

        // Cached references for wardrobe pause/resume
        private PlayerMovement playerMovement;
        private PlayerCam playerCam;
        private Mining.Mining playerMining;
        private PlayerInteraction playerInteraction;

        private static readonly Color ColBackdrop = new Color(0.08f, 0.06f, 0.04f, 0.84f);
        private static readonly Color ColCardBg = new Color(0.16f, 0.12f, 0.08f, 0.98f);
        private static readonly Color ColGoldBorder = new Color(0.86f, 0.67f, 0.28f, 1f);
        private static readonly Color ColGoldText = new Color(0.96f, 0.82f, 0.45f, 1f);
        private static readonly Color ColCreamText = new Color(0.95f, 0.91f, 0.82f, 1f);
        private static readonly Color ColBtnIdle = new Color(0.24f, 0.19f, 0.13f, 1f);
        private static readonly Color ColBtnSelected = new Color(0.68f, 0.46f, 0.14f, 1f);
        private static readonly Color ColContinueBtn = new Color(0.20f, 0.56f, 0.28f, 1f);

        public static CustomizationUI EnsureExists()
        {
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("CustomizationUI");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CustomizationUI>();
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
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null)
                uiFont = Font.CreateDynamicFontFromOSFont("Georgia", 18);

            BuildPreviewStudio();
            BuildUI();
            panelRoot.SetActive(false);
            SetPreviewActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;

            if (previewRigRoot != null) Destroy(previewRigRoot);
            if (previewRT != null) { previewRT.Release(); Destroy(previewRT); }
            if (previewBodyMat != null) Destroy(previewBodyMat);
        }

        private void Update()
        {
            if (!isOpen)
                return;

            // Rotate the 3D bean preview smoothly (or spin manually while dragging)
            if (previewBeanPivot != null)
            {
                if (Mouse.current != null && Mouse.current.leftButton.isPressed && previewRawImage != null)
                {
                    Vector2 mp = Mouse.current.position.ReadValue();
                    if (!isDraggingPreview && RectTransformUtility.RectangleContainsScreenPoint(previewRawImage.rectTransform, mp))
                    {
                        isDraggingPreview = true;
                        lastDragMousePos = mp;
                    }
                    else if (isDraggingPreview)
                    {
                        float dx = mp.x - lastDragMousePos.x;
                        previewYaw -= dx * 0.65f;
                        lastDragMousePos = mp;
                    }
                }
                else
                {
                    isDraggingPreview = false;
                    previewYaw += Time.unscaledDeltaTime * 34f;
                }

                previewBeanPivot.localRotation = Quaternion.Euler(0f, previewYaw, 0f);
            }

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                if (isPreLobbyMode)
                {
                    HandleBackClicked();
                }
                else
                {
                    CloseWardrobe();
                }
            }
        }

        /// <summary>
        /// Opens the Customization Menu right before entering a lobby (Solo, Local Host, Steam Host, or Join).
        /// </summary>
        public void OpenPreLobby(string continueButtonLabel, Action onContinue, Action onBack)
        {
            isPreLobbyMode = true;
            onContinueCallback = onContinue;
            onBackCallback = onBack;

            if (headerTitleText != null) headerTitleText.text = "CUSTOMIZE YOUR EXPLORER";
            if (headerSubtitleText != null) headerSubtitleText.text = "Dress up your bean before heading into the expedition! Drag the preview to inspect both sides.";
            if (continueBtnText != null) continueBtnText.text = string.IsNullOrEmpty(continueButtonLabel) ? "CONTINUE TO LOBBY" : continueButtonLabel;
            if (backBtnObj != null) backBtnObj.SetActive(onBack != null);

            OpenInternal();
        }

        /// <summary>
        /// Opens the Customization Menu from the Courtyard Wardrobe during gameplay.
        /// </summary>
        public void OpenFromWardrobe()
        {
            if (isOpen)
                return;

            isPreLobbyMode = false;
            onContinueCallback = null;
            onBackCallback = null;

            ResolveLocalPlayerRefs();
            SetLocalGameplayEnabled(false);

            if (headerTitleText != null) headerTitleText.text = "EXPEDITION WARDROBE";
            if (headerSubtitleText != null) headerSubtitleText.text = "Swap hats, eyewear, and bean colors anytime — friends see your changes live!";
            if (continueBtnText != null) continueBtnText.text = "DONE";
            if (backBtnObj != null) backBtnObj.SetActive(false);

            OpenInternal();
        }

        private void OpenInternal()
        {
            isOpen = true;
            previewYaw = 20f;
            panelRoot.SetActive(true);
            SetPreviewActive(true);

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            RefreshSelectionHighlights();
            RefreshPreviewBean();
        }

        public void CloseWardrobe()
        {
            if (!isOpen)
                return;

            isOpen = false;
            LastClosedFrame = Time.frameCount;
            panelRoot.SetActive(false);
            SetPreviewActive(false);

            if (!isPreLobbyMode)
            {
                SetLocalGameplayEnabled(true);
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void HandleContinueClicked()
        {
            if (isPreLobbyMode)
            {
                Action cb = onContinueCallback;
                onContinueCallback = null;
                onBackCallback = null;
                isOpen = false;
                LastClosedFrame = Time.frameCount;
                panelRoot.SetActive(false);
                SetPreviewActive(false);
                cb?.Invoke();
            }
            else
            {
                CloseWardrobe();
            }
        }

        private void HandleBackClicked()
        {
            Action cb = onBackCallback;
            onContinueCallback = null;
            onBackCallback = null;
            isOpen = false;
            LastClosedFrame = Time.frameCount;
            panelRoot.SetActive(false);
            SetPreviewActive(false);
            cb?.Invoke();
        }

        private void ResolveLocalPlayerRefs()
        {
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (playerCam == null) playerCam = FindFirstObjectByType<PlayerCam>();
            if (playerMining == null) playerMining = FindFirstObjectByType<Mining.Mining>();
            if (playerInteraction == null) playerInteraction = FindFirstObjectByType<PlayerInteraction>();
        }

        private void SetLocalGameplayEnabled(bool enabled)
        {
            if (playerMovement != null)
            {
                playerMovement.enabled = enabled;
                if (!enabled) playerMovement.ResetVelocity();
            }
            if (playerCam != null) playerCam.enabled = enabled;
            if (playerMining != null) playerMining.enabled = enabled;
            if (playerInteraction != null) playerInteraction.enabled = enabled;
        }

        private void SetPreviewActive(bool active)
        {
            if (previewRigRoot != null) previewRigRoot.SetActive(active);
            if (previewCamera != null) previewCamera.enabled = active;
        }

        private void RefreshSelectionHighlights()
        {
            int hatIdx = (int)BeanCosmetics.LocalHat;
            if (hatBtnBgs != null)
            {
                for (int i = 0; i < hatBtnBgs.Length; i++)
                    hatBtnBgs[i].color = i == hatIdx ? ColBtnSelected : ColBtnIdle;
            }

            int eyeIdx = (int)BeanCosmetics.LocalEyewear;
            if (eyewearBtnBgs != null)
            {
                for (int i = 0; i < eyewearBtnBgs.Length; i++)
                    eyewearBtnBgs[i].color = i == eyeIdx ? ColBtnSelected : ColBtnIdle;
            }

            int colIdx = BeanCosmetics.LocalColorIndex + 1; // 0 = AUTO, 1..6 = palette
            if (colorBtnBgs != null)
            {
                for (int i = 0; i < colorBtnBgs.Length; i++)
                    colorBtnBgs[i].color = i == colIdx ? ColBtnSelected : ColBtnIdle;
            }
        }

        private void RefreshPreviewBean()
        {
            if (previewBeanPivot == null)
                return;

            Color c = BeanCosmetics.ResolveColor(BeanCosmetics.LocalColorIndex, 0);
            if (previewBodyMat != null)
            {
                if (previewBodyMat.HasProperty("_BaseColor"))
                    previewBodyMat.SetColor("_BaseColor", c);
                previewBodyMat.color = c;
            }

            BeanCosmetics.ApplyCosmeticsToAvatar(previewBeanPivot, BeanCosmetics.LocalHat, BeanCosmetics.LocalEyewear, shadowsOnlyForLocal: false);

            // Also update the live local scene Player's cosmetics immediately so 3rd-person / Shadows stay in sync
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (playerMovement != null)
            {
                Transform localVisuals = playerMovement.transform.Find("PlayerObj/BeanAvatarVisuals");
                if (localVisuals != null)
                {
                    bool shadowsOnly = !MoveCamera.IsThirdPerson;
                    BeanCosmetics.ApplyCosmeticsToAvatar(localVisuals, BeanCosmetics.LocalHat, BeanCosmetics.LocalEyewear, shadowsOnlyForLocal: shadowsOnly);
                }

                // Also tint the local bean body & cheeks so F5 third-person reflects your chosen bean color
                Color chosenCol = BeanCosmetics.ResolveColor(BeanCosmetics.LocalColorIndex, 0);
                Transform playerObj = playerMovement.transform.Find("PlayerObj");
                if (playerObj != null)
                {
                    MeshRenderer bodyMr = playerObj.GetComponent<MeshRenderer>();
                    if (bodyMr != null && bodyMr.material != null)
                    {
                        if (bodyMr.material.HasProperty("_BaseColor"))
                            bodyMr.material.SetColor("_BaseColor", chosenCol);
                        bodyMr.material.color = chosenCol;

                        Transform cheeks = playerObj.Find("BeanAvatarVisuals/BeanCheeks");
                        if (cheeks != null)
                        {
                            MeshRenderer[] cheekMrs = cheeks.GetComponentsInChildren<MeshRenderer>(true);
                            for (int i = 0; i < cheekMrs.Length; i++)
                                cheekMrs[i].sharedMaterial = bodyMr.material;
                        }
                    }
                }
            }
        }

        #region 3D Studio Preview Builder

        private void BuildPreviewStudio()
        {
            previewRigRoot = new GameObject("BeanCustomizationPreviewStudio");
            DontDestroyOnLoad(previewRigRoot);
            previewRigRoot.transform.position = new Vector3(0f, -400f, 0f);

            previewRT = new RenderTexture(512, 512, 24, RenderTextureFormat.ARGB32);
            previewRT.antiAliasing = 4;
            previewRT.Create();

            // Studio Camera
            GameObject camObj = new GameObject("PreviewCamera");
            camObj.transform.SetParent(previewRigRoot.transform, false);
            camObj.transform.localPosition = new Vector3(0f, 0.35f, 3.15f);
            camObj.transform.localRotation = Quaternion.Euler(4f, 180f, 0f);
            previewCamera = camObj.AddComponent<Camera>();
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(0.11f, 0.08f, 0.05f, 1f);
            previewCamera.fieldOfView = 36f;
            previewCamera.nearClipPlane = 0.1f;
            previewCamera.farClipPlane = 20f;
            previewCamera.targetTexture = previewRT;

            // Warm key light + cool rim light
            GameObject keyLightObj = new GameObject("PreviewKeyLight");
            keyLightObj.transform.SetParent(previewRigRoot.transform, false);
            keyLightObj.transform.localPosition = new Vector3(2.2f, 2.5f, 2.5f);
            Light keyLight = keyLightObj.AddComponent<Light>();
            keyLight.type = LightType.Point;
            keyLight.range = 12f;
            keyLight.intensity = 24f;
            keyLight.color = new Color(1f, 0.94f, 0.84f);

            GameObject fillLightObj = new GameObject("PreviewFillLight");
            fillLightObj.transform.SetParent(previewRigRoot.transform, false);
            fillLightObj.transform.localPosition = new Vector3(-2.5f, 1.0f, -1.8f);
            Light fillLight = fillLightObj.AddComponent<Light>();
            fillLight.type = LightType.Point;
            fillLight.range = 10f;
            fillLight.intensity = 10f;
            fillLight.color = new Color(0.70f, 0.85f, 1f);

            // Rotating pedestal platform
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material pedMat = new Material(litShader);
            pedMat.color = new Color(0.28f, 0.21f, 0.13f, 1f);
            if (pedMat.HasProperty("_BaseColor")) pedMat.SetColor("_BaseColor", pedMat.color);
            GameObject ped = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ped.name = "PreviewPedestal";
            Destroy(ped.GetComponent<Collider>());
            ped.transform.SetParent(previewRigRoot.transform, false);
            ped.transform.localPosition = new Vector3(0f, -1.08f, 0f);
            ped.transform.localScale = new Vector3(1.5f, 0.08f, 1.5f);
            ped.GetComponent<MeshRenderer>().sharedMaterial = pedMat;

            // Rotating Bean Pivot
            GameObject beanPivotObj = new GameObject("PreviewBeanPivot");
            previewBeanPivot = beanPivotObj.transform;
            previewBeanPivot.SetParent(previewRigRoot.transform, false);
            previewBeanPivot.localPosition = new Vector3(0f, 0f, 0f);

            previewBodyMat = new Material(litShader);
            Color initialCol = BeanCosmetics.ResolveColor(BeanCosmetics.LocalColorIndex, 0);
            previewBodyMat.color = initialCol;
            if (previewBodyMat.HasProperty("_BaseColor")) previewBodyMat.SetColor("_BaseColor", initialCol);

            // Bean Capsule Body
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "PreviewBeanBody";
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(previewBeanPivot, false);
            body.transform.localPosition = Vector3.zero;
            previewBodyMr = body.GetComponent<MeshRenderer>();
            previewBodyMr.sharedMaterial = previewBodyMat;

            // Cyclops Eye on +Z
            Material rimMat = MakeMat(litShader, new Color(0.12f, 0.11f, 0.14f, 1f), 0.30f);
            Material scleraMat = MakeMat(litShader, new Color(0.98f, 0.97f, 0.94f, 1f), 0.70f);
            Material pupilMat = MakeMat(litShader, new Color(0.05f, 0.05f, 0.07f, 1f), 0.90f);
            Material glintMat = MakeMat(litShader, Color.white, 0.95f);

            GameObject eyeGroup = new GameObject("CyclopsEye");
            eyeGroup.transform.SetParent(previewBeanPivot, false);
            eyeGroup.transform.localPosition = new Vector3(0f, 0.42f, 0.44f);
            MakePart(PrimitiveType.Sphere, eyeGroup.transform, new Vector3(0f, 0f, -0.02f), new Vector3(0.50f, 0.42f, 0.22f), rimMat);
            MakePart(PrimitiveType.Sphere, eyeGroup.transform, new Vector3(0f, 0f, 0.01f), new Vector3(0.42f, 0.34f, 0.22f), scleraMat);
            MakePart(PrimitiveType.Sphere, eyeGroup.transform, new Vector3(0f, 0f, 0.08f), new Vector3(0.20f, 0.20f, 0.12f), pupilMat);
            MakePart(PrimitiveType.Sphere, eyeGroup.transform, new Vector3(0.055f, 0.055f, 0.125f), new Vector3(0.06f, 0.06f, 0.045f), glintMat);

            // Bean Butt Cheeks on -Z
            GameObject buttGroup = new GameObject("BeanCheeks");
            buttGroup.transform.SetParent(previewBeanPivot, false);
            buttGroup.transform.localPosition = new Vector3(0f, -0.34f, -0.36f);
            GameObject lc = MakePart(PrimitiveType.Sphere, buttGroup.transform, new Vector3(-0.17f, 0f, 0f), new Vector3(0.46f, 0.42f, 0.44f), previewBodyMat);
            GameObject rc = MakePart(PrimitiveType.Sphere, buttGroup.transform, new Vector3(0.17f, 0f, 0f), new Vector3(0.46f, 0.42f, 0.44f), previewBodyMat);
            previewCheekMrs = new[] { lc.GetComponent<MeshRenderer>(), rc.GetComponent<MeshRenderer>() };
        }

        private static Material MakeMat(Shader shader, Color color, float smoothness)
        {
            Material m = new Material(shader);
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            return m;
        }

        private static GameObject MakePart(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        #endregion

        #region UI Construction

        private void BuildUI()
        {
            GameObject canvasObj = new GameObject("CustomizationCanvas");
            canvasObj.transform.SetParent(transform, false);
            canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 180;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();

            // Full-screen dim backdrop
            panelRoot = new GameObject("CustomizationBackdrop");
            panelRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rootRt = panelRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            panelRoot.AddComponent<Image>().color = ColBackdrop;

            // Main gilded center modal (1140 x 720)
            GameObject card = new GameObject("CustomizationCard");
            card.transform.SetParent(panelRoot.transform, false);
            RectTransform cardRt = card.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(1140f, 720f);
            card.AddComponent<Image>().color = ColCardBg;
            Outline cardOutline = card.AddComponent<Outline>();
            cardOutline.effectColor = ColGoldBorder;
            cardOutline.effectDistance = new Vector2(3f, -3f);

            // Header
            headerTitleText = CreateText("HeaderTitle", card.transform, "CUSTOMIZE YOUR EXPLORER", 34, FontStyle.Bold, ColGoldText, TextAnchor.MiddleCenter);
            RectTransform titleRt = headerTitleText.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -20f);
            titleRt.sizeDelta = new Vector2(-40f, 46f);

            headerSubtitleText = CreateText("HeaderSubtitle", card.transform, "Dress up your bean before heading into the expedition!", 17, FontStyle.Normal, ColCreamText, TextAnchor.MiddleCenter);
            RectTransform subRt = headerSubtitleText.rectTransform;
            subRt.anchorMin = new Vector2(0f, 1f);
            subRt.anchorMax = new Vector2(1f, 1f);
            subRt.pivot = new Vector2(0.5f, 1f);
            subRt.anchoredPosition = new Vector2(0f, -66f);
            subRt.sizeDelta = new Vector2(-60f, 28f);

            // Left Column: Live 3D Bean Preview
            GameObject previewFrame = new GameObject("PreviewFrame");
            previewFrame.transform.SetParent(card.transform, false);
            RectTransform pfRt = previewFrame.AddComponent<RectTransform>();
            pfRt.anchorMin = new Vector2(0f, 0.5f);
            pfRt.anchorMax = new Vector2(0f, 0.5f);
            pfRt.pivot = new Vector2(0f, 0.5f);
            pfRt.anchoredPosition = new Vector2(40f, -10f);
            pfRt.sizeDelta = new Vector2(410f, 480f);
            previewFrame.AddComponent<Image>().color = new Color(0.10f, 0.07f, 0.05f, 1f);
            Outline pfOutline = previewFrame.AddComponent<Outline>();
            pfOutline.effectColor = ColGoldBorder;
            pfOutline.effectDistance = new Vector2(2f, -2f);

            GameObject rawObj = new GameObject("PreviewRawImage");
            rawObj.transform.SetParent(previewFrame.transform, false);
            RectTransform rawRt = rawObj.AddComponent<RectTransform>();
            rawRt.anchorMin = Vector2.zero;
            rawRt.anchorMax = Vector2.one;
            rawRt.offsetMin = new Vector2(6f, 34f);
            rawRt.offsetMax = new Vector2(-6f, -6f);
            previewRawImage = rawObj.AddComponent<RawImage>();
            previewRawImage.texture = previewRT;

            Text dragHint = CreateText("DragHint", previewFrame.transform, "DRAG TO SPIN BEAN", 13, FontStyle.Bold, ColGoldText, TextAnchor.MiddleCenter);
            RectTransform dhRt = dragHint.rectTransform;
            dhRt.anchorMin = new Vector2(0f, 0f);
            dhRt.anchorMax = new Vector2(1f, 0f);
            dhRt.pivot = new Vector2(0.5f, 0f);
            dhRt.anchoredPosition = new Vector2(0f, 6f);
            dhRt.sizeDelta = new Vector2(0f, 24f);

            // Right Column: Hat, Eyewear & Color Options
            GameObject optionsCol = new GameObject("OptionsColumn");
            optionsCol.transform.SetParent(card.transform, false);
            RectTransform ocRt = optionsCol.AddComponent<RectTransform>();
            ocRt.anchorMin = new Vector2(1f, 0.5f);
            ocRt.anchorMax = new Vector2(1f, 0.5f);
            ocRt.pivot = new Vector2(1f, 0.5f);
            ocRt.anchoredPosition = new Vector2(-40f, -10f);
            ocRt.sizeDelta = new Vector2(610f, 480f);

            VerticalLayoutGroup vlg = optionsCol.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 18f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Section 1: HATS
            CreateSectionLabel(optionsCol.transform, "HAT");
            hatBtnBgs = CreateOptionRow(optionsCol.transform, new[] { "NONE", "SANTA HAT", "TOP HAT" }, idx =>
            {
                BeanCosmetics.SetLocalHat((BeanHatType)idx);
                RefreshSelectionHighlights();
                RefreshPreviewBean();
            }, 64f);

            // Section 2: EYEWEAR
            CreateSectionLabel(optionsCol.transform, "EYEWEAR");
            eyewearBtnBgs = CreateOptionRow(optionsCol.transform, new[] { "NONE", "EYEGLASS", "MONOCLE" }, idx =>
            {
                BeanCosmetics.SetLocalEyewear((BeanEyewearType)idx);
                RefreshSelectionHighlights();
                RefreshPreviewBean();
            }, 64f);

            // Section 3: BEAN COLOR
            CreateSectionLabel(optionsCol.transform, "BEAN COLOR");
            string[] colorLabels = new string[BeanCosmetics.BeanColorNames.Length + 1];
            colorLabels[0] = "AUTO";
            for (int i = 0; i < BeanCosmetics.BeanColorNames.Length; i++)
                colorLabels[i + 1] = BeanCosmetics.BeanColorNames[i];

            colorBtnBgs = CreateOptionRow(optionsCol.transform, colorLabels, idx =>
            {
                BeanCosmetics.SetLocalColorIndex(idx - 1);
                RefreshSelectionHighlights();
                RefreshPreviewBean();
            }, 56f, fontSize: 13);

            // Bottom Footer Buttons (BACK + CONTINUE TO LOBBY / DONE)
            GameObject footer = new GameObject("Footer");
            footer.transform.SetParent(card.transform, false);
            RectTransform fRt = footer.AddComponent<RectTransform>();
            fRt.anchorMin = new Vector2(0f, 0f);
            fRt.anchorMax = new Vector2(1f, 0f);
            fRt.pivot = new Vector2(0.5f, 0f);
            fRt.anchoredPosition = new Vector2(0f, 24f);
            fRt.sizeDelta = new Vector2(-80f, 64f);

            HorizontalLayoutGroup hlg = footer.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 24f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            backBtnObj = CreateActionButton("BackBtn", footer.transform, "BACK", ColBtnIdle, HandleBackClicked, out _);
            CreateActionButton("ContinueBtn", footer.transform, "CONTINUE TO LOBBY", ColContinueBtn, HandleContinueClicked, out continueBtnText);
        }

        private void CreateSectionLabel(Transform parent, string label)
        {
            Text t = CreateText($"Label_{label}", parent, label, 18, FontStyle.Bold, ColGoldText, TextAnchor.MiddleLeft);
            LayoutElement le = t.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 26f;
        }

        private Image[] CreateOptionRow(Transform parent, string[] labels, Action<int> onClick, float height, int fontSize = 18)
        {
            GameObject row = new GameObject("OptionRow");
            row.transform.SetParent(parent, false);
            LayoutElement rowLe = row.AddComponent<LayoutElement>();
            rowLe.preferredHeight = height;

            HorizontalLayoutGroup hlg = row.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            Image[] bgs = new Image[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int captured = i;
                GameObject btnObj = new GameObject($"Opt_{labels[i]}");
                btnObj.transform.SetParent(row.transform, false);
                Image bg = btnObj.AddComponent<Image>();
                bg.color = ColBtnIdle;
                Outline ol = btnObj.AddComponent<Outline>();
                ol.effectColor = ColGoldBorder;
                ol.effectDistance = new Vector2(1.5f, -1.5f);

                Button btn = btnObj.AddComponent<Button>();
                btn.targetGraphic = bg;
                btn.onClick.AddListener(() => onClick(captured));

                Text txt = CreateText("Text", btnObj.transform, labels[i], fontSize, FontStyle.Bold, ColCreamText, TextAnchor.MiddleCenter);
                RectTransform tRt = txt.rectTransform;
                tRt.anchorMin = Vector2.zero;
                tRt.anchorMax = Vector2.one;
                tRt.offsetMin = new Vector2(4f, 4f);
                tRt.offsetMax = new Vector2(-4f, -4f);

                bgs[i] = bg;
            }
            return bgs;
        }

        private GameObject CreateActionButton(string name, Transform parent, string label, Color bgCol, Action onClick, out Text labelOut)
        {
            GameObject btnObj = new GameObject(name);
            btnObj.transform.SetParent(parent, false);
            Image bg = btnObj.AddComponent<Image>();
            bg.color = bgCol;
            Outline ol = btnObj.AddComponent<Outline>();
            ol.effectColor = ColGoldBorder;
            ol.effectDistance = new Vector2(2f, -2f);

            Button btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => onClick?.Invoke());

            labelOut = CreateText("Label", btnObj.transform, label, 22, FontStyle.Bold, ColCreamText, TextAnchor.MiddleCenter);
            RectTransform rt = labelOut.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return btnObj;
        }

        private Text CreateText(string name, Transform parent, string content, int size, FontStyle style, Color color, TextAnchor align)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            Text t = go.AddComponent<Text>();
            t.font = uiFont;
            t.text = content;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        #endregion
    }
}
