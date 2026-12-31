using System.Collections.Generic;
using Archeology.Artifacts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.Shop
{
    /// <summary>
    /// Clean Thieves' Joust-styled uGUI Shop modal for buying upgrades at any of the 4 Courtyard Market Stalls.
    /// Automatically pauses player movement/mining while open and closes on ESC or Close button.
    /// </summary>
    public class ShopUI : MonoBehaviour
    {
        public static ShopUI Instance { get; private set; }
        public static bool IsAnyShopOpen => Instance != null && Instance.isOpen;
        public static int LastClosedFrame { get; private set; } = -1;

        private static readonly Color InkBlack = new Color(0.055f, 0.039f, 0.027f, 1f);
        private static readonly Color DeepUmber = new Color(0.135f, 0.092f, 0.060f, 0.97f);
        private static readonly Color ParchmentBg = new Color(0.945f, 0.885f, 0.755f, 0.98f);
        private static readonly Color ParchmentInk = new Color(0.18f, 0.10f, 0.04f, 1f);
        private static readonly Color GoldBright = new Color(0.96f, 0.80f, 0.36f, 1f);
        private static readonly Color GoldMid = new Color(0.80f, 0.58f, 0.19f, 1f);
        private static readonly Color GoldDark = new Color(0.44f, 0.27f, 0.08f, 1f);
        private static readonly Color DisabledBg = new Color(0.35f, 0.30f, 0.25f, 0.85f);

        private bool isOpen;
        private int openedFrame = -1;
        private ShopStall currentStall;

        private Font uiFont;
        private GameObject overlayRoot;
        private Image headerBannerImg;
        private Text titleText;
        private Text subtitleText;
        private Text goldText;
        private Transform itemsContainer;

        private PlayerMovement playerMovement;
        private PlayerCam playerCam;
        private Mining.Mining playerMining;
        private PlayerInteraction playerInteraction;

        public static ShopUI EnsureExists()
        {
            if (Instance != null)
                return Instance;

            Instance = FindFirstObjectByType<ShopUI>();
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("ShopUI");
            Instance = go.AddComponent<ShopUI>();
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

            BuildUI();
            overlayRoot.SetActive(false);
        }

        private void Update()
        {
            if (!isOpen || Time.frameCount == openedFrame)
                return;

            if (Keyboard.current != null &&
                (Keyboard.current.escapeKey.wasPressedThisFrame || Keyboard.current.eKey.wasPressedThisFrame))
            {
                Close();
            }
        }

        public void Open(ShopStall stall)
        {
            if (stall == null)
                return;

            currentStall = stall;
            isOpen = true;
            openedFrame = Time.frameCount;

            ResolvePlayerRefs();
            SetGameplayPaused(true);

            overlayRoot.SetActive(true);
            EconomyManager econ = EconomyManager.EnsureExists();
            econ.GoldChanged += HandleEconomyLiveUpdate;
            econ.UpgradesChanged += HandleEconomyLiveUpdateVoid;
            RefreshView();
        }

        public void Close()
        {
            if (!isOpen)
                return;

            isOpen = false;
            LastClosedFrame = Time.frameCount;
            currentStall = null;

            if (EconomyManager.Instance != null)
            {
                EconomyManager.Instance.GoldChanged -= HandleEconomyLiveUpdate;
                EconomyManager.Instance.UpgradesChanged -= HandleEconomyLiveUpdateVoid;
            }

            if (overlayRoot != null)
                overlayRoot.SetActive(false);

            SetGameplayPaused(false);
        }

        private void HandleEconomyLiveUpdate(int _)
        {
            if (isOpen) RefreshView();
        }

        private void HandleEconomyLiveUpdateVoid()
        {
            if (isOpen) RefreshView();
        }

        private void RefreshView()
        {
            if (currentStall == null)
                return;

            EconomyManager econ = EconomyManager.EnsureExists();
            headerBannerImg.color = currentStall.BannerColor;
            titleText.text = currentStall.ShopTitle;
            int players = Mathf.Max(1, EconomyManager.ActivePlayerCount);
            subtitleText.text = players > 1
                ? $"{currentStall.ShopSubtitle}   [{players} Players • {econ.GetCostScaleMultiplier():0.0}x Shared Cost]"
                : currentStall.ShopSubtitle;
            goldText.text = $"GOLD: {econ.Gold}";

            for (int i = itemsContainer.childCount - 1; i >= 0; i--)
                Destroy(itemsContainer.GetChild(i).gameObject);

            IReadOnlyList<ShopUpgradeItem> upgrades = currentStall.GetUpgrades();
            for (int i = 0; i < upgrades.Count; i++)
            {
                BuildUpgradeRow(upgrades[i], econ);
            }
        }

        private void BuildUpgradeRow(ShopUpgradeItem item, EconomyManager econ)
        {
            int level = econ.GetUpgradeLevel(item.id);
            bool maxed = !item.IsRepeatable && level >= item.maxLevel;
            int cost = econ.GetScaledCost(item);
            bool canAfford = !maxed && (econ.InfiniteGoldEnabled || econ.Gold >= cost);

            GameObject row = new GameObject($"Upgrade_{item.id}", typeof(RectTransform));
            row.transform.SetParent(itemsContainer, false);
            row.AddComponent<Image>().color = new Color(0.99f, 0.96f, 0.89f, 0.95f);
            row.AddComponent<LayoutElement>().preferredHeight = 90f;
            AddOutline(row, GoldMid, 1.5f);

            // Title & Level
            string levelTag = item.IsRepeatable ? "[REPEATABLE]" : $"LV. {level} / {item.maxLevel}";
            Text nameTxt = CreateText("Name", row.transform, $"{item.displayName}   <color=#7A4018>{levelTag}</color>", 21, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleLeft);
            nameTxt.supportRichText = true;
            SetAnchors(nameTxt.rectTransform, new Vector2(0f, 0.56f), new Vector2(0.72f, 0.96f), new Vector2(18f, 0f), Vector2.zero);

            // Description
            Text descTxt = CreateText("Desc", row.transform, item.description, 17, FontStyle.Normal, new Color(0.28f, 0.18f, 0.10f, 1f), TextAnchor.UpperLeft);
            descTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetAnchors(descTxt.rectTransform, new Vector2(0f, 0.08f), new Vector2(0.72f, 0.56f), new Vector2(18f, 0f), Vector2.zero);

            // Buy Button
            GameObject btnObj = CreateRect("BuyBtn", row.transform, new Vector2(0.74f, 0.18f), new Vector2(0.97f, 0.82f), Vector2.zero, Vector2.zero);
            Image btnBg = btnObj.AddComponent<Image>();
            btnBg.color = maxed ? DisabledBg : (canAfford ? GoldBright : DisabledBg);
            AddOutline(btnObj, GoldDark, 2f);

            Button btn = btnObj.AddComponent<Button>();
            btn.interactable = canAfford;
            btn.onClick.AddListener(() =>
            {
                if (econ.TryPurchaseUpgrade(item))
                {
                    RefreshView();
                }
            });

            string btnLabel = maxed ? "MAXED" : $"BUY\n{cost} GOLD";
            Text btnTxt = CreateText("BuyLabel", btnObj.transform, btnLabel, 18, FontStyle.Bold, canAfford ? ParchmentInk : GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(btnTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        private void ResolvePlayerRefs()
        {
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (playerCam == null) playerCam = FindFirstObjectByType<PlayerCam>();
            if (playerMining == null) playerMining = FindFirstObjectByType<Mining.Mining>();
            if (playerInteraction == null) playerInteraction = FindFirstObjectByType<PlayerInteraction>();
        }

        private void SetGameplayPaused(bool paused)
        {
            if (playerMovement != null)
            {
                playerMovement.enabled = !paused;
                if (paused) playerMovement.ResetVelocity();
            }
            if (playerCam != null) playerCam.enabled = !paused;
            if (playerMining != null) playerMining.enabled = !paused;
            if (playerInteraction != null) playerInteraction.enabled = !paused;

            Cursor.lockState = paused ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = paused;
        }

        private void BuildUI()
        {
            GameObject canvasObj = new GameObject("ShopCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 110;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            canvasObj.AddComponent<GraphicRaycaster>();

            overlayRoot = CreateRect("ShopOverlay", canvasObj.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            overlayRoot.AddComponent<Image>().color = new Color(0.05f, 0.03f, 0.02f, 0.72f);

            GameObject outer = CreateRect("ShopCardOuter", overlayRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-440f, -340f), new Vector2(440f, 340f));
            outer.AddComponent<Image>().color = InkBlack;

            GameObject inner = CreateRect("ShopCardInner", outer.transform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            inner.AddComponent<Image>().color = ParchmentBg;
            AddOutline(inner, GoldMid, 2.5f);

            // Colored Shop Banner Header
            GameObject banner = CreateRect("HeaderBanner", inner.transform, new Vector2(0f, 0.80f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            headerBannerImg = banner.AddComponent<Image>();
            headerBannerImg.color = DeepUmber;

            titleText = CreateText("ShopTitle", banner.transform, "SHOP", 34, FontStyle.Bold, GoldBright, TextAnchor.MiddleLeft);
            SetAnchors(titleText.rectTransform, new Vector2(0f, 0.35f), new Vector2(0.68f, 0.96f), new Vector2(26f, 0f), Vector2.zero);

            subtitleText = CreateText("ShopSubtitle", banner.transform, string.Empty, 17, FontStyle.Normal, new Color(0.96f, 0.90f, 0.78f, 1f), TextAnchor.MiddleLeft);
            SetAnchors(subtitleText.rectTransform, new Vector2(0f, 0.05f), new Vector2(0.68f, 0.42f), new Vector2(26f, 0f), Vector2.zero);

            GameObject goldBadge = CreateRect("GoldBadge", banner.transform, new Vector2(0.70f, 0.22f), new Vector2(0.96f, 0.78f), Vector2.zero, Vector2.zero);
            goldBadge.AddComponent<Image>().color = DeepUmber;
            AddOutline(goldBadge, GoldBright, 2f);
            goldText = CreateText("GoldText", goldBadge.transform, "GOLD: 0", 22, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(goldText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // Upgrade rows list
            GameObject listObj = CreateRect("UpgradesList", inner.transform, new Vector2(0.04f, 0.15f), new Vector2(0.96f, 0.78f), Vector2.zero, Vector2.zero);
            VerticalLayoutGroup vLayout = listObj.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 10f;
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = true;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;
            itemsContainer = listObj.transform;

            // Close Button
            GameObject closeObj = CreateRect("CloseBtn", inner.transform, new Vector2(0.32f, 0.03f), new Vector2(0.68f, 0.13f), Vector2.zero, Vector2.zero);
            closeObj.AddComponent<Image>().color = DeepUmber;
            AddOutline(closeObj, GoldMid, 2f);
            Button closeBtn = closeObj.AddComponent<Button>();
            closeBtn.onClick.AddListener(Close);
            Text closeTxt = CreateText("CloseLabel", closeObj.transform, "CLOSE  (ESC / E)", 20, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(closeTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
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
