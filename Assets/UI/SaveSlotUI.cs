using System;
using Archeology.Saving;
using UnityEngine;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Separate, self-contained uGUI screen for choosing among the 3 save slots
    /// (Load, New Expedition, or 2-step Delete). Styled from a shared UIThemeConfig
    /// so all colors, fonts, sprites, and text labels can be customized in the Inspector.
    /// </summary>
    public class SaveSlotUI : MonoBehaviour
    {
        [Header("Theme (Optional — uses default theme if empty)")]
        [SerializeField] private UIThemeConfig themeOverride;

        public event Action<int, bool> OnSlotSelected;
        public event Action OnBackClicked;

        public bool IsVisible => rootPanel != null && rootPanel.activeSelf;

        private UIThemeConfig theme;
        private Font uiFont;
        private Sprite backdropSprite;
        private Sprite goldBarSprite;

        private GameObject rootPanel;
        private Text headerTitleText;
        private Text modeSubtitleText;

        private readonly Text[] slotNameTexts = new Text[SaveManager.SlotCount];
        private readonly Text[] slotDateTexts = new Text[SaveManager.SlotCount];
        private readonly Text[] slotStatsTexts = new Text[SaveManager.SlotCount];
        private readonly Text[] slotPrimaryBtnTexts = new Text[SaveManager.SlotCount];
        private readonly GameObject[] slotDeleteButtons = new GameObject[SaveManager.SlotCount];
        private readonly Text[] slotDeleteBtnTexts = new Text[SaveManager.SlotCount];
        private readonly bool[] slotExistsCache = new bool[SaveManager.SlotCount];
        private int pendingDeleteSlot = -1;
        private bool isBuilt;

        public void Initialize(Transform canvasParent, UIThemeConfig sharedTheme, Font sharedFont, Sprite sharedBackdrop, Sprite sharedGoldBar)
        {
            theme = themeOverride != null ? themeOverride : (sharedTheme != null ? sharedTheme : UIThemeConfig.CreateRuntimeDefault());
            uiFont = theme.customFont != null ? theme.customFont : sharedFont;
            backdropSprite = theme.customBackdropSprite != null ? theme.customBackdropSprite : sharedBackdrop;
            goldBarSprite = sharedGoldBar;

            if (!isBuilt)
            {
                BuildSaveScreen(canvasParent);
                isBuilt = true;
            }

            Hide();
        }

        public void Show(string modeDisplayName)
        {
            if (rootPanel == null)
                return;

            pendingDeleteSlot = -1;
            if (headerTitleText != null)
                headerTitleText.text = theme.saveScreenTitle;
            if (modeSubtitleText != null)
                modeSubtitleText.text = $"MODE: {modeDisplayName.ToUpperInvariant()}   ◆   CHOOSE ONE OF 3 SAVE SLOTS";

            RefreshSlots();
            rootPanel.SetActive(true);
        }

        public void Hide()
        {
            pendingDeleteSlot = -1;
            if (rootPanel != null)
                rootPanel.SetActive(false);
        }

        public void RefreshSlots()
        {
            for (int i = 0; i < SaveManager.SlotCount; i++)
            {
                SaveSlotSummary summary = SaveManager.GetSlotSummary(i);
                slotExistsCache[i] = summary.Exists;

                if (slotNameTexts[i] != null)
                    slotNameTexts[i].text = summary.SlotName;

                if (slotDateTexts[i] != null)
                    slotDateTexts[i].text = summary.Exists ? $"Last Saved: {summary.LastSavedDisplay}" : "Empty Save Slot";

                if (slotStatsTexts[i] != null)
                {
                    slotStatsTexts[i].text = summary.Exists
                        ? $"Digs Carved: {summary.TotalDigs}\nRelics Found: {summary.RelicsFound}\nRelics Cleaned: {summary.RelicsCleaned}"
                        : "Fresh desert dig site.\nStart a new expedition\nin this slot.";
                }

                if (slotPrimaryBtnTexts[i] != null)
                    slotPrimaryBtnTexts[i].text = summary.Exists ? theme.loadSlotButtonLabel : theme.newSlotButtonLabel;

                if (slotDeleteButtons[i] != null)
                    slotDeleteButtons[i].SetActive(summary.Exists);

                if (slotDeleteBtnTexts[i] != null)
                    slotDeleteBtnTexts[i].text = pendingDeleteSlot == i ? theme.confirmDeleteLabel : theme.deleteSlotButtonLabel;
            }
        }

        private void HandlePrimarySlotClicked(int slotIndex)
        {
            pendingDeleteSlot = -1;
            bool isNew = !slotExistsCache[slotIndex];
            Hide();
            OnSlotSelected?.Invoke(slotIndex, isNew);
        }

        private void HandleDeleteSlotClicked(int slotIndex)
        {
            if (pendingDeleteSlot != slotIndex)
            {
                pendingDeleteSlot = slotIndex;
                RefreshSlots();
                return;
            }

            SaveManager.DeleteSlot(slotIndex);
            pendingDeleteSlot = -1;
            RefreshSlots();
        }

        private void BuildSaveScreen(Transform parent)
        {
            rootPanel = CreateRect("SaveSlotScreen", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            rootPanel.AddComponent<Image>().color = theme.inkBlack;

            GameObject stage = CreateRect("SaveStage", rootPanel.transform, Vector2.zero, Vector2.one, new Vector2(14f, 14f), new Vector2(-14f, -14f));
            Image stageImg = stage.AddComponent<Image>();
            if (backdropSprite != null)
            {
                stageImg.sprite = backdropSprite;
                stageImg.type = Image.Type.Simple;
            }
            else
            {
                stageImg.color = theme.warmSandBottom;
            }

            // Inner gilded container
            GameObject frame = CreateRect("SaveInnerFrame", stage.transform, new Vector2(0.05f, 0.08f), new Vector2(0.95f, 0.92f), Vector2.zero, Vector2.zero);
            frame.AddComponent<Image>().color = new Color(0.11f, 0.07f, 0.04f, 0.55f);
            AddOutline(frame, theme.goldMid, 2f);

            // Header title + mode subtitle + gold divider
            headerTitleText = CreateText("SaveTitle", frame.transform, theme.saveScreenTitle, 52, FontStyle.Bold, theme.goldBright, TextAnchor.MiddleCenter);
            SetAnchors(headerTitleText.rectTransform, new Vector2(0.05f, 0.82f), new Vector2(0.95f, 0.96f), Vector2.zero, Vector2.zero);

            modeSubtitleText = CreateText("ModeSubtitle", frame.transform, string.Empty, 20, FontStyle.Bold, new Color(0.90f, 0.78f, 0.52f, 1f), TextAnchor.MiddleCenter);
            SetAnchors(modeSubtitleText.rectTransform, new Vector2(0.05f, 0.75f), new Vector2(0.95f, 0.83f), Vector2.zero, Vector2.zero);

            GameObject bar = CreateRect("SaveGoldBar", frame.transform, new Vector2(0.06f, 0.73f), new Vector2(0.94f, 0.73f), Vector2.zero, new Vector2(0f, 8f));
            Image barImg = bar.AddComponent<Image>();
            if (goldBarSprite != null) barImg.sprite = goldBarSprite;
            else barImg.color = theme.goldBright;

            // 3 Save Slot Cards side-by-side
            GameObject slotsRow = CreateRect("SlotsRow", frame.transform, new Vector2(0.05f, 0.17f), new Vector2(0.95f, 0.70f), Vector2.zero, Vector2.zero);
            HorizontalLayoutGroup hLayout = slotsRow.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 24f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = true;

            for (int i = 0; i < SaveManager.SlotCount; i++)
            {
                BuildSlotCard(slotsRow.transform, i);
            }

            // Bottom Back Button
            GameObject backWrap = CreateRect("BackButtonWrap", frame.transform, new Vector2(0.36f, 0.04f), new Vector2(0.64f, 0.13f), Vector2.zero, Vector2.zero);
            Image backBg = backWrap.AddComponent<Image>();
            backBg.color = theme.deepUmber;
            if (theme.customButtonSprite != null) backBg.sprite = theme.customButtonSprite;
            AddOutline(backWrap, theme.goldMid, 2f);

            Button backBtn = backWrap.AddComponent<Button>();
            ApplyButtonTint(backBtn);
            backBtn.onClick.AddListener(() =>
            {
                Hide();
                OnBackClicked?.Invoke();
            });

            Text backTxt = CreateText("BackLabel", backWrap.transform, theme.backButtonLabel, 22, FontStyle.Bold, theme.goldBright, TextAnchor.MiddleCenter);
            SetAnchors(backTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        private void BuildSlotCard(Transform parent, int slotIndex)
        {
            GameObject card = new GameObject($"SaveSlotCard_{slotIndex + 1}", typeof(RectTransform));
            card.transform.SetParent(parent, false);
            Image cardBg = card.AddComponent<Image>();
            cardBg.color = theme.parchmentBg;
            if (theme.customCardSprite != null) cardBg.sprite = theme.customCardSprite;
            card.AddComponent<RectMask2D>();
            AddOutline(card, theme.goldMid, 3f);

            VerticalLayoutGroup vLayout = card.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 12f;
            vLayout.padding = new RectOffset(22, 22, 20, 20);
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = true;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;

            // Slot Header
            slotNameTexts[slotIndex] = CreateText("SlotName", card.transform, $"EXPEDITION {slotIndex + 1}", 26, FontStyle.Bold, theme.parchmentAccent, TextAnchor.MiddleCenter);
            slotNameTexts[slotIndex].gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;

            // Thin gold divider
            GameObject rule = CreateLayoutBox("Rule", card.transform, 2f, theme.goldMid);
            rule.GetComponent<LayoutElement>().minHeight = 2f;

            // Date / status
            slotDateTexts[slotIndex] = CreateText("SlotDate", card.transform, "Empty Save Slot", 17, FontStyle.Bold, theme.goldDark, TextAnchor.MiddleCenter);
            slotDateTexts[slotIndex].gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            // Stats box
            GameObject statsBox = CreateLayoutBox("StatsBox", card.transform, 118f, new Color(0.20f, 0.12f, 0.05f, 0.11f));
            AddOutline(statsBox, theme.goldDark, 1.5f);
            slotStatsTexts[slotIndex] = CreateText("SlotStats", statsBox.transform, string.Empty, 19, FontStyle.Normal, theme.parchmentInk, TextAnchor.MiddleCenter);
            SetAnchors(slotStatsTexts[slotIndex].rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 8f), new Vector2(-12f, -8f));

            // Primary CTA (Load / New Expedition)
            GameObject primaryObj = CreateLayoutBox("PrimaryBtn", card.transform, 56f, theme.goldBright);
            if (theme.customButtonSprite != null) primaryObj.GetComponent<Image>().sprite = theme.customButtonSprite;
            AddOutline(primaryObj, theme.goldDark, 2f);
            Button primaryBtn = primaryObj.AddComponent<Button>();
            ApplyButtonTint(primaryBtn);
            int capturedIndex = slotIndex;
            primaryBtn.onClick.AddListener(() => HandlePrimarySlotClicked(capturedIndex));

            slotPrimaryBtnTexts[slotIndex] = CreateText("PrimaryLabel", primaryObj.transform, theme.newSlotButtonLabel, 20, FontStyle.Bold, theme.parchmentInk, TextAnchor.MiddleCenter);
            SetAnchors(slotPrimaryBtnTexts[slotIndex].rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // Delete Button (hidden when slot is empty)
            GameObject deleteObj = CreateLayoutBox("DeleteBtn", card.transform, 42f, theme.crimsonNormal);
            if (theme.customButtonSprite != null) deleteObj.GetComponent<Image>().sprite = theme.customButtonSprite;
            AddOutline(deleteObj, theme.goldDark, 1.5f);
            Button deleteBtn = deleteObj.AddComponent<Button>();
            ApplyButtonTint(deleteBtn);
            deleteBtn.onClick.AddListener(() => HandleDeleteSlotClicked(capturedIndex));

            slotDeleteBtnTexts[slotIndex] = CreateText("DeleteLabel", deleteObj.transform, theme.deleteSlotButtonLabel, 17, FontStyle.Bold, theme.goldBright, TextAnchor.MiddleCenter);
            SetAnchors(slotDeleteBtnTexts[slotIndex].rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            slotDeleteButtons[slotIndex] = deleteObj;
        }

        private GameObject CreateLayoutBox(string name, Transform parent, float preferredHeight, Color color)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            obj.AddComponent<Image>().color = color;
            obj.AddComponent<LayoutElement>().preferredHeight = preferredHeight;
            return obj;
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

        private static void ApplyButtonTint(Button btn)
        {
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.12f, 1.02f, 0.94f, 1f);
            cb.pressedColor = new Color(0.84f, 0.76f, 0.66f, 1f);
            btn.colors = cb;
        }
    }
}
