using System;
using System.Collections.Generic;
using Archeology.Artifacts;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Bottom-left Co-op Chatbox & Join/Leave Event Feed.
    /// Automatically announces when players join or leave the expedition,
    /// and lets players press T (or Enter) during gameplay to type & send chat messages.
    /// </summary>
    public class CoopChatUI : MonoBehaviour
    {
        public static CoopChatUI Instance { get; private set; }
        public static bool IsTyping => Instance != null && Instance.isTyping;
        public static int LastClosedFrame { get; private set; } = -1;

        public static event Action<string> OnLocalChatSubmitted;

        private const int MaxMessages = 8;

        private static readonly Color PanelBg = new Color(0.10f, 0.07f, 0.045f, 0.72f);
        private static readonly Color InputBg = new Color(0.16f, 0.11f, 0.07f, 0.96f);
        private static readonly Color GoldBright = new Color(0.96f, 0.80f, 0.36f, 1f);
        private static readonly Color GoldMid = new Color(0.80f, 0.58f, 0.19f, 0.85f);

        private readonly List<string> messageLines = new List<string>(MaxMessages + 1);
        private Font uiFont;
        private CanvasGroup chatCanvasGroup;
        private Text feedText;
        private GameObject inputBarRoot;
        private InputField chatInputField;

        private bool isTyping;
        private float lastMessageTime = -10f;

        private PlayerMovement playerMovement;
        private PlayerCam playerCam;
        private Mining.Mining playerMining;
        private PlayerInteraction playerInteraction;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null)
                return;

            GameObject go = new GameObject("CoopChatUI");
            DontDestroyOnLoad(go);
            go.AddComponent<CoopChatUI>();
        }

        public static void PostSystemMessage(string text, bool isLeave = false)
        {
            if (Instance == null || string.IsNullOrWhiteSpace(text))
                return;

            string hex = isLeave ? "#F28C66" : "#9EE673";
            Instance.AppendLine($"<color={hex}>★ {EscapeRichText(text)}</color>");
        }

        public static void PostChatMessage(string sender, Color senderColor, string text)
        {
            if (Instance == null || string.IsNullOrWhiteSpace(text))
                return;

            string hex = ColorUtility.ToHtmlStringRGB(senderColor);
            Instance.AppendLine($"<color=#{hex}><b>{EscapeRichText(sender)}:</b></color> {EscapeRichText(text)}");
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
                uiFont = Font.CreateDynamicFontFromOSFont("Georgia", 16);

            BuildUI();
            inputBarRoot.SetActive(false);
        }

        private void Update()
        {
            if (Keyboard.current == null)
                return;

            if (isTyping)
            {
                if (Keyboard.current.escapeKey.wasPressedThisFrame)
                {
                    CloseTyping(submit: false);
                }
                else if (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame)
                {
                    CloseTyping(submit: true);
                }
                return;
            }

            // Open chat input when pressing T during active locked-cursor gameplay
            if (Cursor.lockState == CursorLockMode.Locked && Keyboard.current.tKey.wasPressedThisFrame)
            {
                OpenTyping();
                return;
            }

            // Gentle idle fade when no recent messages arrived (always stays faintly readable)
            if (chatCanvasGroup != null)
            {
                bool hasMessages = messageLines.Count > 0;
                float age = Time.unscaledTime - lastMessageTime;
                float targetAlpha = !hasMessages ? 0f : (age < 8f ? 1f : 0.35f);
                chatCanvasGroup.alpha = Mathf.MoveTowards(chatCanvasGroup.alpha, targetAlpha, Time.unscaledDeltaTime * 2f);
            }
        }

        private void OpenTyping()
        {
            isTyping = true;
            ResolvePlayerRefs();
            SetGameplayPaused(true);

            if (chatCanvasGroup != null) chatCanvasGroup.alpha = 1f;
            inputBarRoot.SetActive(true);
            chatInputField.text = string.Empty;
            chatInputField.ActivateInputField();
            chatInputField.Select();
        }

        private void CloseTyping(bool submit)
        {
            string message = submit && chatInputField != null ? chatInputField.text.Trim() : string.Empty;

            isTyping = false;
            LastClosedFrame = Time.frameCount;
            if (chatInputField != null)
            {
                chatInputField.DeactivateInputField();
                chatInputField.text = string.Empty;
            }
            inputBarRoot.SetActive(false);
            SetGameplayPaused(false);

            if (!string.IsNullOrEmpty(message))
            {
                lastMessageTime = Time.unscaledTime;
                if (OnLocalChatSubmitted != null)
                {
                    OnLocalChatSubmitted.Invoke(message);
                }
                else
                {
                    // Solo fallback so local player can still test chat
                    PostChatMessage("You", GoldBright, message);
                }
            }
        }

        private void AppendLine(string richLine)
        {
            messageLines.Add(richLine);
            while (messageLines.Count > MaxMessages)
                messageLines.RemoveAt(0);

            lastMessageTime = Time.unscaledTime;
            if (chatCanvasGroup != null) chatCanvasGroup.alpha = 1f;
            if (feedText != null) feedText.text = string.Join("\n", messageLines);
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
            GameObject canvasObj = new GameObject("CoopChatCanvas");
            canvasObj.transform.SetParent(transform, false);
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 95;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            canvasObj.AddComponent<GraphicRaycaster>();

            GameObject container = new GameObject("ChatContainer", typeof(RectTransform));
            container.transform.SetParent(canvasObj.transform, false);
            RectTransform rt = container.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.offsetMin = new Vector2(18f, 22f);
            rt.offsetMax = new Vector2(468f, 252f);

            chatCanvasGroup = container.AddComponent<CanvasGroup>();
            chatCanvasGroup.alpha = 0f;
            chatCanvasGroup.blocksRaycasts = true;

            // Message feed box
            GameObject feedBox = CreateRect("FeedBox", container.transform, new Vector2(0f, 0.22f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
            Image feedBg = feedBox.AddComponent<Image>();
            feedBg.color = PanelBg;
            feedBg.raycastTarget = false;
            AddOutline(feedBox, GoldMid, 1.2f);

            feedText = CreateText("FeedText", feedBox.transform, string.Empty, 17, FontStyle.Normal, Color.white, TextAnchor.LowerLeft);
            feedText.supportRichText = true;
            feedText.horizontalOverflow = HorizontalWrapMode.Wrap;
            feedText.verticalOverflow = VerticalWrapMode.Truncate;
            feedText.raycastTarget = false;
            SetAnchors(feedText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 8f), new Vector2(-12f, -8f));

            // Input bar (shown only when pressing T)
            inputBarRoot = CreateRect("InputBar", container.transform, new Vector2(0f, 0f), new Vector2(1f, 0.20f), Vector2.zero, Vector2.zero);
            inputBarRoot.AddComponent<Image>().color = InputBg;
            AddOutline(inputBarRoot, GoldBright, 1.5f);

            chatInputField = inputBarRoot.AddComponent<InputField>();
            chatInputField.characterLimit = 120;

            Text placeholder = CreateText("Placeholder", inputBarRoot.transform, "Type message... (Enter to send, ESC to cancel)", 16, FontStyle.Italic, new Color(0.75f, 0.68f, 0.56f, 0.75f), TextAnchor.MiddleLeft);
            SetAnchors(placeholder.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            Text inputTxt = CreateText("Text", inputBarRoot.transform, string.Empty, 17, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            SetAnchors(inputTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

            chatInputField.placeholder = placeholder;
            chatInputField.textComponent = inputTxt;
        }

        private static string EscapeRichText(string s)
        {
            return string.IsNullOrEmpty(s) ? string.Empty : s.Replace("<", "&lt;").Replace(">", "&gt;");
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
