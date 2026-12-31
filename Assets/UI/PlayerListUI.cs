using System.Collections.Generic;
using Archeology.Networking;
using Archeology.Shop;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Hold-TAB Expedition Player List overlay showing all connected players' Steam names,
    /// player colors, Host/Explorer roles, active Camp Code, and shared Team Gold / cost multiplier.
    /// Does not unlock the cursor. Auto-bootstraps at runtime.
    /// </summary>
    public class PlayerListUI : MonoBehaviour
    {
        public static PlayerListUI Instance { get; private set; }

        private static readonly Color InkBlack = new Color(0.055f, 0.039f, 0.027f, 0.94f);
        private static readonly Color DeepUmber = new Color(0.135f, 0.092f, 0.060f, 0.95f);
        private static readonly Color RowBg = new Color(0.20f, 0.14f, 0.09f, 0.90f);
        private static readonly Color GoldBright = new Color(0.96f, 0.80f, 0.36f, 1f);
        private static readonly Color GoldMid = new Color(0.80f, 0.58f, 0.19f, 1f);
        private static readonly Color SoftText = new Color(0.92f, 0.86f, 0.74f, 1f);

        private Font uiFont;
        private GameObject panelRoot;
        private Text headerText;
        private Text subHeaderText;
        private Transform rowsContainer;
        private ConnectionManager connectionManager;
        private float nextRefreshTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null)
                return;

            GameObject go = new GameObject("PlayerListUI");
            DontDestroyOnLoad(go);
            go.AddComponent<PlayerListUI>();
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
            bool tabHeld = Keyboard.current != null &&
                           Keyboard.current.tabKey.isPressed &&
                           Cursor.lockState == CursorLockMode.Locked;

            if (panelRoot.activeSelf != tabHeld)
            {
                panelRoot.SetActive(tabHeld);
                if (tabHeld)
                {
                    RefreshRoster();
                    nextRefreshTime = Time.unscaledTime + 0.35f;
                }
            }
            else if (tabHeld && Time.unscaledTime >= nextRefreshTime)
            {
                nextRefreshTime = Time.unscaledTime + 0.35f;
                RefreshRoster();
            }
        }

        private void RefreshRoster()
        {
            if (connectionManager == null)
                connectionManager = FindFirstObjectByType<ConnectionManager>();

            EconomyManager econ = EconomyManager.Instance;
            int gold = econ != null ? econ.Gold : 0;
            float scale = econ != null ? econ.GetCostScaleMultiplier() : 1f;

            List<NetworkPlayerAvatar> players = NetworkPlayerAvatar.ActivePlayers;
            int count = Mathf.Max(1, players.Count);

            string codeStr = (connectionManager != null && connectionManager.IsConnected && !string.IsNullOrEmpty(connectionManager.ActiveJoinCode))
                ? $"CAMP CODE: {connectionManager.ActiveJoinCode}"
                : "SOLO EXPEDITION";

            headerText.text = $"EXPEDITION CREW  ({count})";
            subHeaderText.text = $"{codeStr}   ◆   TEAM GOLD: {gold}   ◆   SHOP COST: {scale:0.0}x";

            for (int i = rowsContainer.childCount - 1; i >= 0; i--)
                Destroy(rowsContainer.GetChild(i).gameObject);

            if (players.Count == 0)
            {
                string soloName = SteamManager.Initialized && !string.IsNullOrEmpty(SteamManager.PersonaName)
                    ? SteamManager.PersonaName
                    : "Solo Explorer";
                AddPlayerRow(soloName, "SOLO", new Color(0.28f, 0.85f, 0.42f, 1f), true);
                return;
            }

            for (int i = 0; i < players.Count; i++)
            {
                NetworkPlayerAvatar p = players[i];
                if (p == null) continue;

                string role = p.IsHostPlayer ? "HOST" : "EXPLORER";
                string suffix = p.IsOwner ? " (YOU)" : string.Empty;
                AddPlayerRow($"{p.PlayerDisplayName}{suffix}", role, p.AssignedColor, p.IsOwner);
            }
        }

        private void AddPlayerRow(string playerName, string roleLabel, Color swatchColor, bool isLocal)
        {
            GameObject row = new GameObject($"Row_{playerName}", typeof(RectTransform));
            row.transform.SetParent(rowsContainer, false);
            row.AddComponent<Image>().color = isLocal ? new Color(0.27f, 0.18f, 0.11f, 0.96f) : RowBg;
            row.AddComponent<LayoutElement>().preferredHeight = 46f;
            AddOutline(row, isLocal ? GoldBright : GoldMid, 1.2f);

            // Player color swatch square
            GameObject swatch = CreateRect("Swatch", row.transform, new Vector2(0f, 0.22f), new Vector2(0f, 0.78f), new Vector2(14f, 0f), new Vector2(40f, 0f));
            swatch.AddComponent<Image>().color = swatchColor;

            // Player Name
            Text nameTxt = CreateText("Name", row.transform, playerName, 20, FontStyle.Bold, isLocal ? GoldBright : SoftText, TextAnchor.MiddleLeft);
            SetAnchors(nameTxt.rectTransform, new Vector2(0f, 0f), new Vector2(0.72f, 1f), new Vector2(54f, 0f), Vector2.zero);

            // Role badge
            Text roleTxt = CreateText("Role", row.transform, roleLabel, 16, FontStyle.Bold, GoldMid, TextAnchor.MiddleRight);
            SetAnchors(roleTxt.rectTransform, new Vector2(0.72f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(-16f, 0f));
        }

        private void BuildUI()
        {
            GameObject canvasObj = new GameObject("PlayerListCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 130;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            panelRoot = CreateRect("PlayerListOuter", canvasObj.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-310f, -190f), new Vector2(310f, 190f));
            panelRoot.AddComponent<Image>().color = InkBlack;

            GameObject inner = CreateRect("PlayerListInner", panelRoot.transform, Vector2.zero, Vector2.one, new Vector2(5f, 5f), new Vector2(-5f, -5f));
            inner.AddComponent<Image>().color = DeepUmber;
            AddOutline(inner, GoldMid, 2f);

            headerText = CreateText("Header", inner.transform, "EXPEDITION CREW", 26, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(headerText.rectTransform, new Vector2(0f, 0.80f), new Vector2(1f, 0.98f), Vector2.zero, Vector2.zero);

            subHeaderText = CreateText("SubHeader", inner.transform, string.Empty, 16, FontStyle.Bold, SoftText, TextAnchor.MiddleCenter);
            SetAnchors(subHeaderText.rectTransform, new Vector2(0f, 0.69f), new Vector2(1f, 0.81f), new Vector2(12f, 0f), new Vector2(-12f, 0f));

            GameObject rule = CreateRect("Rule", inner.transform, new Vector2(0.05f, 0.67f), new Vector2(0.95f, 0.67f), Vector2.zero, new Vector2(0f, 2f));
            rule.AddComponent<Image>().color = GoldMid;

            GameObject listGo = CreateRect("Rows", inner.transform, new Vector2(0.05f, 0.06f), new Vector2(0.95f, 0.64f), Vector2.zero, Vector2.zero);
            VerticalLayoutGroup vLayout = listGo.AddComponent<VerticalLayoutGroup>();
            vLayout.spacing = 8f;
            vLayout.childControlWidth = true;
            vLayout.childControlHeight = true;
            vLayout.childForceExpandWidth = true;
            vLayout.childForceExpandHeight = false;
            rowsContainer = listGo.transform;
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
            txt.raycastTarget = false;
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
