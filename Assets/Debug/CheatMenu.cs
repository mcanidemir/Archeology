using Archeology.Artifacts;
using Archeology.Mining;
using Archeology.Shop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.Debugging
{
    /// <summary>
    /// Developer Cheat Menu toggled by the backquote (`) key.
    /// Provides Infinite Money, Full Upgrades, and Clear All Dirt for rapid playtesting.
    /// Auto-bootstraps at runtime with zero scene setup required.
    /// </summary>
    public class CheatMenu : MonoBehaviour
    {
        public static CheatMenu Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.isOpen;
        public static int LastClosedFrame { get; private set; } = -1;

        private static readonly Color InkBlack = new Color(0.055f, 0.039f, 0.027f, 1f);
        private static readonly Color DeepUmber = new Color(0.135f, 0.092f, 0.060f, 0.97f);
        private static readonly Color GoldBright = new Color(0.96f, 0.80f, 0.36f, 1f);
        private static readonly Color GoldMid = new Color(0.80f, 0.58f, 0.19f, 1f);
        private static readonly Color GoldDark = new Color(0.44f, 0.27f, 0.08f, 1f);
        private static readonly Color CrimsonActive = new Color(0.62f, 0.18f, 0.14f, 1f);
        private static readonly Color ParchmentInk = new Color(0.18f, 0.10f, 0.04f, 1f);

        private bool isOpen;
        private Font uiFont;
        private GameObject panelRoot;
        private Image infiniteMoneyBtnBg;
        private Text infiniteMoneyBtnText;
        private Text statusFeedbackText;

        private PlayerMovement playerMovement;
        private PlayerCam playerCam;
        private Mining.Mining playerMining;
        private PlayerInteraction playerInteraction;
        private bool savedCursorVisible;
        private CursorLockMode savedCursorLock;
        private bool pausedGameplayControls;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null)
                return;

            GameObject go = new GameObject("CheatMenu");
            DontDestroyOnLoad(go);
            go.AddComponent<CheatMenu>();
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

            BuildUI();
            panelRoot.SetActive(false);
        }

        private void Update()
        {
            if (Keyboard.current == null)
                return;

            if (Keyboard.current.backquoteKey.wasPressedThisFrame)
            {
                if (isOpen) Close();
                else Open();
                return;
            }

            if (isOpen && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Close();
            }
        }

        private void Open()
        {
            if (isOpen)
                return;

            isOpen = true;
            ResolvePlayerRefs();

            savedCursorVisible = Cursor.visible;
            savedCursorLock = Cursor.lockState;

            // Pause gameplay controls only if we were actively in locked-cursor gameplay
            pausedGameplayControls = Cursor.lockState == CursorLockMode.Locked;
            if (pausedGameplayControls)
                SetGameplayControlsEnabled(false);

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            RefreshButtonStates();
            if (statusFeedbackText != null) statusFeedbackText.text = "Ready";
            panelRoot.SetActive(true);
        }

        private void Close()
        {
            if (!isOpen)
                return;

            isOpen = false;
            LastClosedFrame = Time.frameCount;
            if (panelRoot != null) panelRoot.SetActive(false);

            if (pausedGameplayControls)
            {
                SetGameplayControlsEnabled(true);
                pausedGameplayControls = false;
            }

            Cursor.lockState = savedCursorLock;
            Cursor.visible = savedCursorVisible;
        }

        private void OnToggleInfiniteMoney()
        {
            EconomyManager econ = EconomyManager.EnsureExists();
            bool next = !econ.InfiniteGoldEnabled;
            econ.SetInfiniteGold(next);
            RefreshButtonStates();
            if (statusFeedbackText != null)
                statusFeedbackText.text = next ? "Infinite Money ENABLED (999,999 Gold)" : "Infinite Money DISABLED";
        }

        private void OnFullUpgrades()
        {
            EconomyManager econ = EconomyManager.EnsureExists();
            econ.MaxAllUpgrades();
            if (statusFeedbackText != null)
                statusFeedbackText.text = "All 4 Shops Maxed & Applied!";
        }

        private void OnClearAllDirt()
        {
            DiggableDirtPatch[] patches = FindObjectsByType<DiggableDirtPatch>(FindObjectsSortMode.None);
            for (int i = 0; i < patches.Length; i++)
            {
                patches[i].ClearAllDirt();
            }

            if (statusFeedbackText != null)
                statusFeedbackText.text = $"Cleared dirt from {patches.Length} dig site(s)!";
        }

        private void OnGrantConsumables()
        {
            ConsumableManager cm = ConsumableManager.EnsureExists();
            cm.AddConsumable(ConsumableType.TNT, 5);
            cm.AddConsumable(ConsumableType.CaveFlare, 5);
            cm.AddConsumable(ConsumableType.Espresso, 5);
            if (statusFeedbackText != null)
                statusFeedbackText.text = "Granted +5 TNT, +5 Flares, +5 Espresso!";
        }

        private void OnGrantDinoBones()
        {
            PlayerInventory inv = FindFirstObjectByType<PlayerInventory>();
            if (inv == null)
                return;

            // Ensure satchel has room for testing
            if (inv.MaxCapacity < inv.Count + 36)
                inv.SetMaxCapacity(inv.Count + 36);

            DinosaurSpecies[] allSpecies = { DinosaurSpecies.TRex, DinosaurSpecies.Triceratops, DinosaurSpecies.Velociraptor };
            int added = 0;
            for (int s = 0; s < allSpecies.Length; s++)
            {
                DinosaurSpecies sp = allSpecies[s];
                GameObject bonePrefab = Archeology.Prefabs.PrefabRegistry.GetDinoBone(sp, isRare: false);
                GameObject rareBonePrefab = Archeology.Prefabs.PrefabRegistry.GetDinoBone(sp, isRare: true) ?? bonePrefab;
                ArtifactRarity rar = sp == DinosaurSpecies.TRex ? ArtifactRarity.Legendary
                    : (sp == DinosaurSpecies.Triceratops ? ArtifactRarity.Epic : ArtifactRarity.Rare);

                for (int i = 0; i < 10; i++)
                {
                    string boneName = CollectibleArtifact.PickBoneNameForSpecies(sp, i);
                    InventoryItem cleanBone = new InventoryItem(boneName, bonePrefab, new bool[6], null, null, false, rar, sp, isRareDinoBone: false);
                    if (inv.TryAddItem(cleanBone))
                        added++;
                }

                for (int r = 0; r < 2; r++)
                {
                    string rareName = CollectibleArtifact.PickRareBoneNameForSpecies(sp, r);
                    InventoryItem cleanRare = new InventoryItem(rareName, rareBonePrefab, new bool[6], null, null, false, ArtifactRarity.Legendary, sp, isRareDinoBone: true);
                    if (inv.TryAddItem(cleanRare))
                        added++;
                }
            }

            if (statusFeedbackText != null)
                statusFeedbackText.text = $"Added {added} Clean Bones (10 Normal + 2 Rare of each Dino)!";
        }

        private void RefreshButtonStates()
        {
            EconomyManager econ = EconomyManager.Instance;
            bool inf = econ != null && econ.InfiniteGoldEnabled;
            if (infiniteMoneyBtnBg != null)
                infiniteMoneyBtnBg.color = inf ? CrimsonActive : DeepUmber;
            if (infiniteMoneyBtnText != null)
                infiniteMoneyBtnText.text = inf ? "INFINITE MONEY: ON" : "INFINITE MONEY: OFF";
        }

        private void ResolvePlayerRefs()
        {
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (playerCam == null) playerCam = FindFirstObjectByType<PlayerCam>();
            if (playerMining == null) playerMining = FindFirstObjectByType<Mining.Mining>();
            if (playerInteraction == null) playerInteraction = FindFirstObjectByType<PlayerInteraction>();
        }

        private void SetGameplayControlsEnabled(bool enabled)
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

        private void BuildUI()
        {
            GameObject canvasObj = new GameObject("CheatMenuCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            canvasObj.AddComponent<GraphicRaycaster>();

            panelRoot = CreateRect("CheatPanelOuter", canvasObj.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-240f, -270f), new Vector2(240f, 270f));
            panelRoot.AddComponent<Image>().color = InkBlack;

            GameObject inner = CreateRect("CheatPanelInner", panelRoot.transform, Vector2.zero, Vector2.one, new Vector2(5f, 5f), new Vector2(-5f, -5f));
            inner.AddComponent<Image>().color = DeepUmber;
            AddOutline(inner, GoldMid, 2f);

            VerticalLayoutGroup vLayout = inner.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 12f;
            vLayout.padding = new RectOffset(22, 22, 18, 18);
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = true;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;

            Text header = CreateText("CheatTitle", inner.transform, "DEV CHEAT MENU  (`)", 26, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            header.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;

            Button infBtn = CreateCheatButton(inner.transform, "INFINITE MONEY: OFF", DeepUmber, GoldBright, 54f, OnToggleInfiniteMoney);
            infiniteMoneyBtnBg = infBtn.GetComponent<Image>();
            infiniteMoneyBtnText = infBtn.GetComponentInChildren<Text>();

            CreateCheatButton(inner.transform, "FULL UPGRADES", DeepUmber, GoldBright, 54f, OnFullUpgrades);
            CreateCheatButton(inner.transform, "CLEAR ALL DIRT", DeepUmber, GoldBright, 54f, OnClearAllDirt);
            CreateCheatButton(inner.transform, "+5 ALL CONSUMABLES", DeepUmber, GoldBright, 54f, OnGrantConsumables);
            CreateCheatButton(inner.transform, "+10 EACH DINO BONE (CLEAN)", DeepUmber, GoldBright, 54f, OnGrantDinoBones);

            statusFeedbackText = CreateText("Status", inner.transform, "Ready", 16, FontStyle.Italic, new Color(0.88f, 0.78f, 0.56f, 1f), TextAnchor.MiddleCenter);
            statusFeedbackText.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            CreateCheatButton(inner.transform, "CLOSE  (` / ESC)", GoldBright, ParchmentInk, 46f, Close);
        }

        private Button CreateCheatButton(Transform parent, string label, Color bgCol, Color textCol, float height, UnityEngine.Events.UnityAction onClick)
        {
            GameObject obj = new GameObject(label, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            obj.AddComponent<Image>().color = bgCol;
            obj.AddComponent<LayoutElement>().preferredHeight = height;
            AddOutline(obj, GoldDark, 1.5f);

            Button btn = obj.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.15f, 1.05f, 0.94f, 1f);
            cb.pressedColor = new Color(0.82f, 0.75f, 0.65f, 1f);
            btn.colors = cb;
            btn.onClick.AddListener(onClick);

            Text txt = CreateText("Label", obj.transform, label, 20, FontStyle.Bold, textCol, TextAnchor.MiddleCenter);
            SetAnchors(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            return btn;
        }

        private GameObject CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            SetAnchors(obj.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            return obj;
        }

        private static void SetAnchors(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }

        private Text CreateText(string name, Transform parent, string content, int fontSize, FontStyle style, Color color, TextAnchor alignment)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            Text txt = obj.AddComponent<Text>();
            txt.font = uiFont;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = color;
            txt.alignment = alignment;
            return txt;
        }

        private static void AddOutline(GameObject obj, Color color, float thickness)
        {
            Outline outline = obj.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(thickness, -thickness);
        }
    }
}
