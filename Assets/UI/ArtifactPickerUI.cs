using System;
using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Mining;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Gilded modal UI allowing the player to choose which specific artifact from their inventory
    /// to place onto an empty Cleaning Station (dirty relics) or Display Pedestal (clean relics).
    /// </summary>
    public class ArtifactPickerUI : MonoBehaviour
    {
        public static ArtifactPickerUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.isOpen;
        public static int LastClosedFrame { get; private set; } = -1;

        private bool isOpen;
        private bool restoreGameplayOnSelect;
        private Action<InventoryItem> onSelectedCallback;

        private Canvas canvas;
        private GameObject panelRoot;
        private Text titleText;
        private Text subtitleText;
        private Transform listContent;
        private Font uiFont;

        private PlayerMovement playerMovement;
        private PlayerCam playerCam;
        private Mining.Mining playerMining;
        private PlayerInteraction playerInteraction;

        private static readonly Color ColBackdrop = new Color(0.06f, 0.05f, 0.03f, 0.78f);
        private static readonly Color ColCardBg = new Color(0.16f, 0.12f, 0.08f, 0.98f);
        private static readonly Color ColRowBg = new Color(0.22f, 0.17f, 0.11f, 1f);
        private static readonly Color ColGoldBorder = new Color(0.86f, 0.67f, 0.28f, 1f);
        private static readonly Color ColGoldText = new Color(0.96f, 0.82f, 0.45f, 1f);
        private static readonly Color ColCreamText = new Color(0.95f, 0.91f, 0.82f, 1f);
        private static readonly Color ColMutedText = new Color(0.76f, 0.71f, 0.62f, 1f);

        public static ArtifactPickerUI EnsureExists()
        {
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("ArtifactPickerUI");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ArtifactPickerUI>();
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
            panelRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            if (!isOpen)
                return;

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                Close(restoreGameplay: true);
            }
        }

        public void Open(
            string title,
            string subtitle,
            List<InventoryItem> candidates,
            bool forCleaningStation,
            Action<InventoryItem> onSelected)
        {
            if (candidates == null || candidates.Count == 0)
                return;

            ResolveLocalRefs();
            SetGameplayEnabled(false);

            isOpen = true;
            restoreGameplayOnSelect = !forCleaningStation;
            onSelectedCallback = onSelected;

            if (titleText != null) titleText.text = title;
            if (subtitleText != null) subtitleText.text = subtitle;

            // Sort highest rarity first so Legendary/Epic relics appear right at the top
            List<InventoryItem> sorted = new List<InventoryItem>(candidates);
            sorted.Sort((a, b) => b.Rarity.CompareTo(a.Rarity));

            RebuildRows(sorted, forCleaningStation);

            panelRoot.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void Close(bool restoreGameplay)
        {
            if (!isOpen)
                return;

            isOpen = false;
            LastClosedFrame = Time.frameCount;
            onSelectedCallback = null;
            panelRoot.SetActive(false);

            if (restoreGameplay)
            {
                SetGameplayEnabled(true);
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void HandleItemChosen(InventoryItem chosen)
        {
            Action<InventoryItem> cb = onSelectedCallback;
            bool restore = restoreGameplayOnSelect;
            Close(restoreGameplay: restore);
            cb?.Invoke(chosen);
        }

        private void RebuildRows(List<InventoryItem> items, bool forCleaningStation)
        {
            for (int i = listContent.childCount - 1; i >= 0; i--)
            {
                Destroy(listContent.GetChild(i).gameObject);
            }

            for (int i = 0; i < items.Count; i++)
            {
                InventoryItem item = items[i];
                Color rarityCol = CollectibleArtifact.GetRarityColor(item.Rarity);
                float mult = CollectibleArtifact.GetRarityValueMultiplier(item.Rarity);

                GameObject rowObj = new GameObject($"ArtifactRow_{i}");
                rowObj.transform.SetParent(listContent, false);
                LayoutElement le = rowObj.AddComponent<LayoutElement>();
                le.preferredHeight = 72f;

                Image bg = rowObj.AddComponent<Image>();
                bg.color = ColRowBg;
                Outline ol = rowObj.AddComponent<Outline>();
                ol.effectColor = new Color(rarityCol.r, rarityCol.g, rarityCol.b, 0.75f);
                ol.effectDistance = new Vector2(1.5f, -1.5f);

                Button btn = rowObj.AddComponent<Button>();
                btn.targetGraphic = bg;
                ColorBlock cb = btn.colors;
                cb.highlightedColor = new Color(0.32f, 0.25f, 0.16f, 1f);
                cb.pressedColor = new Color(0.42f, 0.31f, 0.14f, 1f);
                btn.colors = cb;
                btn.onClick.AddListener(() => HandleItemChosen(item));

                // Left color-coded rarity bar
                GameObject bar = new GameObject("RarityBar");
                bar.transform.SetParent(rowObj.transform, false);
                RectTransform barRt = bar.AddComponent<RectTransform>();
                barRt.anchorMin = new Vector2(0f, 0f);
                barRt.anchorMax = new Vector2(0f, 1f);
                barRt.pivot = new Vector2(0f, 0.5f);
                barRt.anchoredPosition = Vector2.zero;
                barRt.sizeDelta = new Vector2(12f, 0f);
                bar.AddComponent<Image>().color = rarityCol;

                // Rarity badge label
                Text rarityTxt = CreateText("RarityTag", rowObj.transform, item.Rarity.ToString().ToUpperInvariant(), 13, FontStyle.Bold, rarityCol, TextAnchor.MiddleLeft);
                RectTransform rRt = rarityTxt.rectTransform;
                rRt.anchorMin = new Vector2(0f, 0.5f);
                rRt.anchorMax = new Vector2(0.65f, 1f);
                rRt.offsetMin = new Vector2(26f, 0f);
                rRt.offsetMax = new Vector2(0f, -6f);

                // Artifact Name
                Text nameTxt = CreateText("NameText", rowObj.transform, item.DisplayName, 20, FontStyle.Bold, ColCreamText, TextAnchor.MiddleLeft);
                RectTransform nRt = nameTxt.rectTransform;
                nRt.anchorMin = new Vector2(0f, 0f);
                nRt.anchorMax = new Vector2(0.68f, 0.62f);
                nRt.offsetMin = new Vector2(26f, 6f);
                nRt.offsetMax = Vector2.zero;

                // Right-side status / value readout
                string rightLabel = forCleaningStation
                    ? $"{item.RemainingDirtCount}/{item.TotalDirtCount} DIRT  |  {mult:0.#}x GOLD"
                    : (item.HasPaidShowcaseBonus
                        ? $"CLEAN  |  +{Mathf.RoundToInt(5f * mult)}g/s"
                        : $"CLEAN  |  +{Mathf.RoundToInt(5f * mult)}g/s + BONUS");

                Text infoTxt = CreateText("InfoText", rowObj.transform, rightLabel, 15, FontStyle.Bold, ColGoldText, TextAnchor.MiddleRight);
                RectTransform iRt = infoTxt.rectTransform;
                iRt.anchorMin = new Vector2(0.55f, 0f);
                iRt.anchorMax = new Vector2(1f, 1f);
                iRt.offsetMin = Vector2.zero;
                iRt.offsetMax = new Vector2(-20f, 0f);
            }
        }

        private void ResolveLocalRefs()
        {
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (playerCam == null) playerCam = FindFirstObjectByType<PlayerCam>();
            if (playerMining == null) playerMining = FindFirstObjectByType<Mining.Mining>();
            if (playerInteraction == null) playerInteraction = FindFirstObjectByType<PlayerInteraction>();
        }

        private void SetGameplayEnabled(bool enabled)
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
            GameObject canvasObj = new GameObject("ArtifactPickerCanvas");
            canvasObj.transform.SetParent(transform, false);
            canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 175;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasObj.AddComponent<GraphicRaycaster>();

            // Dim backdrop
            panelRoot = new GameObject("PickerBackdrop");
            panelRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rootRt = panelRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            panelRoot.AddComponent<Image>().color = ColBackdrop;

            // Center modal card (720 x 620)
            GameObject card = new GameObject("PickerCard");
            card.transform.SetParent(panelRoot.transform, false);
            RectTransform cardRt = card.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(720f, 620f);
            card.AddComponent<Image>().color = ColCardBg;
            Outline ol = card.AddComponent<Outline>();
            ol.effectColor = ColGoldBorder;
            ol.effectDistance = new Vector2(3f, -3f);

            // Title
            titleText = CreateText("Title", card.transform, "SELECT ARTIFACT", 30, FontStyle.Bold, ColGoldText, TextAnchor.MiddleCenter);
            RectTransform tRt = titleText.rectTransform;
            tRt.anchorMin = new Vector2(0f, 1f);
            tRt.anchorMax = new Vector2(1f, 1f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0f, -18f);
            tRt.sizeDelta = new Vector2(-40f, 40f);

            // Subtitle
            subtitleText = CreateText("Subtitle", card.transform, "Choose a relic from your satchel.", 16, FontStyle.Normal, ColMutedText, TextAnchor.MiddleCenter);
            RectTransform sRt = subtitleText.rectTransform;
            sRt.anchorMin = new Vector2(0f, 1f);
            sRt.anchorMax = new Vector2(1f, 1f);
            sRt.pivot = new Vector2(0.5f, 1f);
            sRt.anchoredPosition = new Vector2(0f, -60f);
            sRt.sizeDelta = new Vector2(-40f, 26f);

            // ScrollView for artifact list
            GameObject scrollObj = new GameObject("ScrollView");
            scrollObj.transform.SetParent(card.transform, false);
            RectTransform scRt = scrollObj.AddComponent<RectTransform>();
            scRt.anchorMin = new Vector2(0f, 0f);
            scRt.anchorMax = new Vector2(1f, 1f);
            scRt.offsetMin = new Vector2(28f, 88f);
            scRt.offsetMax = new Vector2(-28f, -98f);
            scrollObj.AddComponent<Image>().color = new Color(0.11f, 0.08f, 0.05f, 0.9f);
            scrollObj.AddComponent<RectMask2D>();
            ScrollRect sr = scrollObj.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 32f;

            GameObject contentObj = new GameObject("Content");
            contentObj.transform.SetParent(scrollObj.transform, false);
            RectTransform cRt = contentObj.AddComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = new Vector2(0f, 0f);

            VerticalLayoutGroup vlg = contentObj.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.spacing = 10f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = contentObj.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.content = cRt;
            listContent = contentObj.transform;

            // Cancel button
            GameObject cancelObj = new GameObject("CancelBtn");
            cancelObj.transform.SetParent(card.transform, false);
            RectTransform btnRt = cancelObj.AddComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0.5f, 0f);
            btnRt.anchorMax = new Vector2(0.5f, 0f);
            btnRt.pivot = new Vector2(0.5f, 0f);
            btnRt.anchoredPosition = new Vector2(0f, 20f);
            btnRt.sizeDelta = new Vector2(240f, 50f);
            Image cancelBg = cancelObj.AddComponent<Image>();
            cancelBg.color = new Color(0.28f, 0.16f, 0.12f, 1f);
            Outline cOl = cancelObj.AddComponent<Outline>();
            cOl.effectColor = ColGoldBorder;
            cOl.effectDistance = new Vector2(1.5f, -1.5f);

            Button cancelBtn = cancelObj.AddComponent<Button>();
            cancelBtn.targetGraphic = cancelBg;
            cancelBtn.onClick.AddListener(() => Close(restoreGameplay: true));

            Text cancelTxt = CreateText("Label", cancelObj.transform, "CANCEL (ESC)", 18, FontStyle.Bold, ColCreamText, TextAnchor.MiddleCenter);
            RectTransform ctRt = cancelTxt.rectTransform;
            ctRt.anchorMin = Vector2.zero;
            ctRt.anchorMax = Vector2.one;
            ctRt.offsetMin = Vector2.zero;
            ctRt.offsetMax = Vector2.zero;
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
    }
}
