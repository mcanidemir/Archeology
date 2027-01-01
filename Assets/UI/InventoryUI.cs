using System;
using System.Collections.Generic;
using Archeology.Artifacts;
using Archeology.Debugging;
using Archeology.Mining;
using Archeology.Prefabs;
using Archeology.Shop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Openable Satchel &amp; Artifact Management UI toggled by the [I] key.
    /// Lets players inspect, filter, sort, drop (physically onto the ground), or discard
    /// collected Artifacts and Dinosaur Bones.
    /// </summary>
    public class InventoryUI : MonoBehaviour
    {
        private enum FilterTab { All, Dirty, Clean, DinoBones }

        public static InventoryUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.isOpen;
        public static int LastClosedFrame { get; private set; } = -1;

        private bool isOpen;
        private FilterTab activeFilter = FilterTab.All;

        private GameObject panelRoot;
        private Text capacityText;
        private Text summaryText;
        private Transform listContent;
        private Image[] tabBgs;
        private Font uiFont;

        private PlayerInventory inventory;
        private PlayerMovement playerMovement;
        private PlayerCam playerCam;
        private Mining.Mining playerMining;
        private PlayerInteraction playerInteraction;

        private static readonly Color ColBackdrop = new Color(0.06f, 0.05f, 0.03f, 0.80f);
        private static readonly Color ColCardBg = new Color(0.16f, 0.12f, 0.08f, 0.98f);
        private static readonly Color ColRowBg = new Color(0.22f, 0.17f, 0.11f, 1f);
        private static readonly Color ColGoldBorder = new Color(0.86f, 0.67f, 0.28f, 1f);
        private static readonly Color ColGoldText = new Color(0.96f, 0.82f, 0.45f, 1f);
        private static readonly Color ColCreamText = new Color(0.95f, 0.91f, 0.82f, 1f);
        private static readonly Color ColTabIdle = new Color(0.23f, 0.18f, 0.12f, 1f);
        private static readonly Color ColTabActive = new Color(0.62f, 0.42f, 0.14f, 1f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            EnsureExists();
        }

        public static InventoryUI EnsureExists()
        {
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("InventoryUI");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<InventoryUI>();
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
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (Keyboard.current == null)
                return;

            if (isOpen)
            {
                if (Keyboard.current.iKey.wasPressedThisFrame || Keyboard.current.escapeKey.wasPressedThisFrame)
                {
                    Close();
                }
                return;
            }

            if (Keyboard.current.iKey.wasPressedThisFrame)
            {
                // Only open during active locked-cursor gameplay when no other modal is open
                if (Cursor.lockState != CursorLockMode.Locked ||
                    ShopUI.IsAnyShopOpen ||
                    CustomizationUI.IsOpen ||
                    ArtifactPickerUI.IsOpen ||
                    CheatMenu.IsOpen ||
                    CoopChatUI.IsTyping)
                {
                    return;
                }

                ResolveRefs();
                if (playerInteraction != null && playerInteraction.IsInCleaningMode)
                    return;

                Open();
            }
        }

        public void Open()
        {
            ResolveRefs();
            isOpen = true;
            SetGameplayEnabled(false);

            panelRoot.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            RefreshTabHighlights();
            RebuildItemList();
        }

        public void Close()
        {
            if (!isOpen)
                return;

            isOpen = false;
            LastClosedFrame = Time.frameCount;
            panelRoot.SetActive(false);

            SetGameplayEnabled(true);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        /// <summary>
        /// Physically spawns an <see cref="InventoryItem"/> back into the 3D world with active
        /// Rigidbody physics and its exact dirt state, rarity, and dinosaur species preserved.
        /// Used both by the Inventory [DROP] button and the Unstuck [R] 1/3 inventory drop.
        /// </summary>
        public static GameObject SpawnDroppedWorldItem(InventoryItem item, Vector3 worldPos)
        {
            if (item == null)
                return null;

            GameObject prefab = item.SourcePrefab;
            if (prefab == null)
            {
                prefab = item.IsDinosaurBone
                    ? PrefabRegistry.GetDinoBone(item.DinoSpecies, item.IsRareDinoBone)
                    : PrefabRegistry.GetArtifact(item.Rarity);
            }

            GameObject instance = prefab != null
                ? Instantiate(prefab, worldPos, UnityEngine.Random.rotation)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            if (prefab == null)
            {
                instance.transform.position = worldPos;
                instance.transform.localScale = Vector3.one * 0.45f;
            }

            instance.name = $"Dropped_{item.DisplayName}";

            CollectibleArtifact art = instance.GetComponent<CollectibleArtifact>();
            if (art == null)
                art = instance.AddComponent<CollectibleArtifact>();

            art.SetOnCleaningStation(false);
            if (item.IsDinosaurBone)
                art.ConfigureDinosaurBone(item.DinoSpecies, item.DisplayName, enablePhysics: true, isRare: item.IsRareDinoBone);
            else
                art.ConfigureRarity(item.Rarity, item.DisplayName, enablePhysics: true);

            if (item.DirtPartRemaining != null && item.DirtPartRemaining.Length > 0)
                art.ApplyDirtMask(item.DirtPartRemaining);

            art.WakePhysics();
            Rigidbody rb = instance.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = new Vector3(
                    UnityEngine.Random.Range(-1.2f, 1.2f),
                    UnityEngine.Random.Range(1.2f, 2.4f),
                    UnityEngine.Random.Range(-1.2f, 1.2f));
            }

            return instance;
        }

        private void DropItemInFrontOfPlayer(InventoryItem item)
        {
            if (inventory == null || !inventory.RemoveItem(item))
                return;

            Vector3 dropPos = Vector3.up;
            Camera cam = Camera.main ?? (playerCam != null ? playerCam.GetComponent<Camera>() : null);
            if (cam != null)
            {
                dropPos = cam.transform.position + cam.transform.forward * 1.35f;
            }
            else if (playerMovement != null)
            {
                dropPos = playerMovement.transform.position + playerMovement.transform.forward * 1.2f + Vector3.up * 0.4f;
            }

            SpawnDroppedWorldItem(item, dropPos);
            RebuildItemList();
        }

        private void DiscardItem(InventoryItem item)
        {
            if (inventory == null || !inventory.RemoveItem(item))
                return;

            RebuildItemList();
        }

        private void SortInventoryByRarity()
        {
            if (inventory == null || inventory.Count <= 1)
                return;

            List<InventoryItem> copy = new List<InventoryItem>(inventory.Items);
            copy.Sort((a, b) =>
            {
                int dinoCmp = b.IsDinosaurBone.CompareTo(a.IsDinosaurBone);
                if (dinoCmp != 0) return dinoCmp;
                int rareBoneCmp = b.IsRareDinoBone.CompareTo(a.IsRareDinoBone);
                if (rareBoneCmp != 0) return rareBoneCmp;
                int rarityCmp = b.Rarity.CompareTo(a.Rarity);
                if (rarityCmp != 0) return rarityCmp;
                return b.IsClean.CompareTo(a.IsClean);
            });

            inventory.Clear();
            for (int i = 0; i < copy.Count; i++)
                inventory.TryAddItem(copy[i]);

            RebuildItemList();
        }

        private void RebuildItemList()
        {
            for (int i = listContent.childCount - 1; i >= 0; i--)
                Destroy(listContent.GetChild(i).gameObject);

            if (inventory == null)
                return;

            if (capacityText != null)
                capacityText.text = $"SATCHEL  {inventory.Count} / {inventory.MaxCapacity}";

            if (summaryText != null)
                summaryText.text = $"Dirty: {inventory.DirtyCount}   |   Clean: {inventory.CleanCount}";

            int shown = 0;
            for (int i = 0; i < inventory.Items.Count; i++)
            {
                InventoryItem item = inventory.Items[i];
                if (!MatchesFilter(item))
                    continue;

                shown++;
                CreateItemRow(item, shown);
            }

            if (shown == 0)
            {
                Text emptyTxt = CreateText("EmptyMsg", listContent, "No matching items in your satchel.", 20, FontStyle.Italic, new Color(0.72f, 0.67f, 0.58f, 1f), TextAnchor.MiddleCenter);
                emptyTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 80f;
            }
        }

        private bool MatchesFilter(InventoryItem item)
        {
            switch (activeFilter)
            {
                case FilterTab.Dirty:     return !item.IsClean;
                case FilterTab.Clean:     return item.IsClean;
                case FilterTab.DinoBones: return item.IsDinosaurBone;
                default:                  return true;
            }
        }

        private void CreateItemRow(InventoryItem item, int index)
        {
            Color accent = item.IsDinosaurBone
                ? (item.IsRareDinoBone ? new Color(1.0f, 0.42f, 0.86f, 1f) : CollectibleArtifact.GetDinosaurColor(item.DinoSpecies))
                : CollectibleArtifact.GetRarityColor(item.Rarity);

            GameObject row = new GameObject($"SatchelRow_{index}");
            row.transform.SetParent(listContent, false);
            row.AddComponent<LayoutElement>().preferredHeight = 68f;
            row.AddComponent<Image>().color = ColRowBg;
            Outline ol = row.AddComponent<Outline>();
            ol.effectColor = new Color(accent.r, accent.g, accent.b, 0.72f);
            ol.effectDistance = new Vector2(1.5f, -1.5f);

            // Left rarity stripe
            GameObject stripe = new GameObject("Stripe");
            stripe.transform.SetParent(row.transform, false);
            RectTransform sRt = stripe.AddComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0f, 0f);
            sRt.anchorMax = new Vector2(0f, 1f);
            sRt.pivot = new Vector2(0f, 0.5f);
            sRt.anchoredPosition = Vector2.zero;
            sRt.sizeDelta = new Vector2(10f, 0f);
            stripe.AddComponent<Image>().color = accent;

            string tagLabel = item.IsDinosaurBone
                ? (item.IsRareDinoBone ? $"RARE {item.DinoSpecies.ToString().ToUpperInvariant()} BONE" : $"{item.DinoSpecies.ToString().ToUpperInvariant()} BONE")
                : item.Rarity.ToString().ToUpperInvariant();

            Text tagTxt = CreateText("Tag", row.transform, tagLabel, 12, FontStyle.Bold, accent, TextAnchor.MiddleLeft);
            RectTransform tagRt = tagTxt.rectTransform;
            tagRt.anchorMin = new Vector2(0f, 0.52f);
            tagRt.anchorMax = new Vector2(0.55f, 1f);
            tagRt.offsetMin = new Vector2(22f, 0f);
            tagRt.offsetMax = new Vector2(0f, -4f);

            Text nameTxt = CreateText("Name", row.transform, item.DisplayName, 19, FontStyle.Bold, ColCreamText, TextAnchor.MiddleLeft);
            RectTransform nRt = nameTxt.rectTransform;
            nRt.anchorMin = new Vector2(0f, 0f);
            nRt.anchorMax = new Vector2(0.55f, 0.60f);
            nRt.offsetMin = new Vector2(22f, 4f);
            nRt.offsetMax = Vector2.zero;

            string statusLabel = item.IsClean ? "CLEAN" : $"DIRTY ({item.RemainingDirtCount}/{item.TotalDirtCount})";
            Color statusCol = item.IsClean ? new Color(0.45f, 0.92f, 0.55f, 1f) : new Color(0.95f, 0.72f, 0.34f, 1f);
            Text statTxt = CreateText("Status", row.transform, statusLabel, 14, FontStyle.Bold, statusCol, TextAnchor.MiddleCenter);
            RectTransform stRt = statTxt.rectTransform;
            stRt.anchorMin = new Vector2(0.55f, 0f);
            stRt.anchorMax = new Vector2(0.73f, 1f);
            stRt.offsetMin = Vector2.zero;
            stRt.offsetMax = Vector2.zero;

            // DROP button (spawns item physically on the ground)
            CreateRowButton("DropBtn", row.transform, "DROP", new Color(0.28f, 0.38f, 0.20f, 1f), new Vector2(0.74f, 0.16f), new Vector2(0.86f, 0.84f), () => DropItemInFrontOfPlayer(item));
            // DISCARD button (deletes item to free space)
            CreateRowButton("DiscardBtn", row.transform, "TRASH", new Color(0.48f, 0.16f, 0.14f, 1f), new Vector2(0.87f, 0.16f), new Vector2(0.98f, 0.84f), () => DiscardItem(item));
        }

        private void CreateRowButton(string name, Transform parent, string label, Color bgCol, Vector2 minA, Vector2 maxA, Action onClick)
        {
            GameObject btnObj = new GameObject(name);
            btnObj.transform.SetParent(parent, false);
            RectTransform rt = btnObj.AddComponent<RectTransform>();
            rt.anchorMin = minA;
            rt.anchorMax = maxA;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image bg = btnObj.AddComponent<Image>();
            bg.color = bgCol;
            Outline ol = btnObj.AddComponent<Outline>();
            ol.effectColor = ColGoldBorder;
            ol.effectDistance = new Vector2(1f, -1f);

            Button btn = btnObj.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => onClick?.Invoke());

            Text txt = CreateText("Txt", btnObj.transform, label, 13, FontStyle.Bold, ColCreamText, TextAnchor.MiddleCenter);
            RectTransform tRt = txt.rectTransform;
            tRt.anchorMin = Vector2.zero;
            tRt.anchorMax = Vector2.one;
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;
        }

        private void RefreshTabHighlights()
        {
            if (tabBgs == null) return;
            for (int i = 0; i < tabBgs.Length; i++)
                tabBgs[i].color = i == (int)activeFilter ? ColTabActive : ColTabIdle;
        }

        private void ResolveRefs()
        {
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (inventory == null) inventory = FindFirstObjectByType<PlayerInventory>();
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
            GameObject canvasObj = new GameObject("InventoryUICanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas c = canvasObj.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 172;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasObj.AddComponent<GraphicRaycaster>();

            panelRoot = new GameObject("InventoryBackdrop");
            panelRoot.transform.SetParent(canvasObj.transform, false);
            RectTransform rootRt = panelRoot.AddComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            panelRoot.AddComponent<Image>().color = ColBackdrop;

            GameObject card = new GameObject("InventoryCard");
            card.transform.SetParent(panelRoot.transform, false);
            RectTransform cardRt = card.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(920f, 680f);
            card.AddComponent<Image>().color = ColCardBg;
            Outline ol = card.AddComponent<Outline>();
            ol.effectColor = ColGoldBorder;
            ol.effectDistance = new Vector2(3f, -3f);

            // Header
            capacityText = CreateText("CapacityTitle", card.transform, "SATCHEL  0 / 24", 30, FontStyle.Bold, ColGoldText, TextAnchor.MiddleLeft);
            RectTransform capRt = capacityText.rectTransform;
            capRt.anchorMin = new Vector2(0f, 1f);
            capRt.anchorMax = new Vector2(0.6f, 1f);
            capRt.pivot = new Vector2(0f, 1f);
            capRt.anchoredPosition = new Vector2(30f, -18f);
            capRt.sizeDelta = new Vector2(0f, 40f);

            summaryText = CreateText("SummaryText", card.transform, "Dirty: 0   |   Clean: 0", 17, FontStyle.Bold, ColCreamText, TextAnchor.MiddleRight);
            RectTransform sumRt = summaryText.rectTransform;
            sumRt.anchorMin = new Vector2(0.45f, 1f);
            sumRt.anchorMax = new Vector2(1f, 1f);
            sumRt.pivot = new Vector2(1f, 1f);
            sumRt.anchoredPosition = new Vector2(-30f, -24f);
            sumRt.sizeDelta = new Vector2(0f, 30f);

            // Filter Tabs + Sort Button row
            GameObject tabRow = new GameObject("TabRow");
            tabRow.transform.SetParent(card.transform, false);
            RectTransform trRt = tabRow.AddComponent<RectTransform>();
            trRt.anchorMin = new Vector2(0f, 1f);
            trRt.anchorMax = new Vector2(1f, 1f);
            trRt.pivot = new Vector2(0.5f, 1f);
            trRt.anchoredPosition = new Vector2(0f, -70f);
            trRt.sizeDelta = new Vector2(-60f, 42f);

            HorizontalLayoutGroup hlg = tabRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            string[] tabLabels = { "ALL", "DIRTY", "CLEAN", "DINO BONES" };
            tabBgs = new Image[tabLabels.Length];
            for (int i = 0; i < tabLabels.Length; i++)
            {
                int captured = i;
                GameObject tabObj = new GameObject($"Tab_{tabLabels[i]}");
                tabObj.transform.SetParent(tabRow.transform, false);
                Image bg = tabObj.AddComponent<Image>();
                bg.color = ColTabIdle;
                tabObj.AddComponent<Outline>().effectColor = ColGoldBorder;
                Button btn = tabObj.AddComponent<Button>();
                btn.targetGraphic = bg;
                btn.onClick.AddListener(() =>
                {
                    activeFilter = (FilterTab)captured;
                    RefreshTabHighlights();
                    RebuildItemList();
                });
                Text t = CreateText("Txt", tabObj.transform, tabLabels[i], 15, FontStyle.Bold, ColCreamText, TextAnchor.MiddleCenter);
                t.rectTransform.anchorMin = Vector2.zero;
                t.rectTransform.anchorMax = Vector2.one;
                t.rectTransform.offsetMin = Vector2.zero;
                t.rectTransform.offsetMax = Vector2.zero;
                tabBgs[i] = bg;
            }

            // Sort by Rarity button
            GameObject sortObj = new GameObject("SortBtn");
            sortObj.transform.SetParent(tabRow.transform, false);
            Image sortBg = sortObj.AddComponent<Image>();
            sortBg.color = new Color(0.18f, 0.34f, 0.44f, 1f);
            sortObj.AddComponent<Outline>().effectColor = ColGoldBorder;
            Button sortBtn = sortObj.AddComponent<Button>();
            sortBtn.targetGraphic = sortBg;
            sortBtn.onClick.AddListener(SortInventoryByRarity);
            Text st = CreateText("Txt", sortObj.transform, "SORT: RARITY", 14, FontStyle.Bold, ColGoldText, TextAnchor.MiddleCenter);
            st.rectTransform.anchorMin = Vector2.zero;
            st.rectTransform.anchorMax = Vector2.one;
            st.rectTransform.offsetMin = Vector2.zero;
            st.rectTransform.offsetMax = Vector2.zero;

            // ScrollView
            GameObject scrollObj = new GameObject("ScrollView");
            scrollObj.transform.SetParent(card.transform, false);
            RectTransform scRt = scrollObj.AddComponent<RectTransform>();
            scRt.anchorMin = Vector2.zero;
            scRt.anchorMax = Vector2.one;
            scRt.offsetMin = new Vector2(30f, 84f);
            scRt.offsetMax = new Vector2(-30f, -124f);
            scrollObj.AddComponent<Image>().color = new Color(0.10f, 0.08f, 0.05f, 0.92f);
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
            cRt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = contentObj.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = contentObj.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.content = cRt;
            listContent = contentObj.transform;

            // Close button
            GameObject closeObj = new GameObject("CloseBtn");
            closeObj.transform.SetParent(card.transform, false);
            RectTransform clRt = closeObj.AddComponent<RectTransform>();
            clRt.anchorMin = new Vector2(0.5f, 0f);
            clRt.anchorMax = new Vector2(0.5f, 0f);
            clRt.pivot = new Vector2(0.5f, 0f);
            clRt.anchoredPosition = new Vector2(0f, 20f);
            clRt.sizeDelta = new Vector2(240f, 48f);
            Image closeBg = closeObj.AddComponent<Image>();
            closeBg.color = new Color(0.28f, 0.16f, 0.12f, 1f);
            closeObj.AddComponent<Outline>().effectColor = ColGoldBorder;
            Button closeBtn = closeObj.AddComponent<Button>();
            closeBtn.targetGraphic = closeBg;
            closeBtn.onClick.AddListener(Close);
            Text clTxt = CreateText("Txt", closeObj.transform, "CLOSE  (I / ESC)", 18, FontStyle.Bold, ColCreamText, TextAnchor.MiddleCenter);
            clTxt.rectTransform.anchorMin = Vector2.zero;
            clTxt.rectTransform.anchorMax = Vector2.one;
            clTxt.rectTransform.offsetMin = Vector2.zero;
            clTxt.rectTransform.offsetMax = Vector2.zero;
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
