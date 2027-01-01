using Archeology.Artifacts;
using Archeology.Debugging;
using Archeology.Networking;
using Archeology.Saving;
using Archeology.Shop;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Archeology.UI
{
    /// <summary>
    /// Thieves' Joust-inspired sandy graphic-novel Start Screen and ESC Pause Menu built on uGUI.
    /// Supports customizable UIThemeConfig, Play submenu (Solo Play / Local Host / Host / Join a Server),
    /// separate 3-slot SaveSlotUI, Steam (Spacewar 480) hosting/joining, and live Settings.
    /// </summary>
    public class GameMenuUI : MonoBehaviour
    {
        private enum MenuState
        {
            StartScreen,
            SaveSelect,
            Playing,
            Paused
        }

        private enum StartTab
        {
            Overview,
            Host,
            Join,
            Settings
        }

        private enum PendingPlayMode
        {
            None,
            Solo,
            LocalHost,
            SteamHost
        }

        [Header("Customizable UI Theme & Save Screen")]
        [Tooltip("Assign a UIThemeConfig asset to customize all colors, fonts, sprites, and labels in the Inspector.")]
        [SerializeField] private UIThemeConfig themeConfig;
        [SerializeField] private SaveSlotUI saveSlotUI;

        [Header("Scene References (Auto-Resolved If Empty)")]
        [SerializeField] private PlayerMovement playerMovement;
        [SerializeField] private PlayerCam playerCam;
        [SerializeField] private Mining.Mining playerMining;
        [SerializeField] private PlayerInteraction playerInteraction;
        [SerializeField] private ArchaeologyHUD archaeologyHud;
        [SerializeField] private ConnectionManager connectionManager;

        // Active runtime theme properties (driven by UIThemeConfig so everything is Inspector-editable)
        private UIThemeConfig theme;
        private Color InkBlack => theme.inkBlack;
        private Color DeepUmber => theme.deepUmber;
        private Color WarmSandTop => theme.warmSandTop;
        private Color WarmSandBottom => theme.warmSandBottom;
        private Color GoldBright => theme.goldBright;
        private Color GoldMid => theme.goldMid;
        private Color GoldDark => theme.goldDark;
        private Color CrimsonNormal => theme.crimsonNormal;
        private Color CrimsonHover => theme.crimsonHover;
        private Color ParchmentBg => theme.parchmentBg;
        private Color ParchmentInk => theme.parchmentInk;
        private Color ParchmentAccent => theme.parchmentAccent;

        private MenuState state = MenuState.StartScreen;
        private StartTab activeStartTab = StartTab.Overview;
        private PendingPlayMode pendingPlayMode = PendingPlayMode.None;
        private bool playSubmenuOpen;
        private bool pauseSettingsOpen;

        private Font uiFont;
        private Texture2D sandyBackdropTex;
        private Sprite sandyBackdropSprite;
        private Texture2D goldBarTex;
        private Sprite goldBarSprite;

        private Canvas rootCanvas;
        private GameObject startScreenRoot;
        private GameObject pauseMenuRoot;
        private GameObject pauseMainPanel;
        private GameObject pauseSettingsPanel;
        private GameObject disconnectNoticeRoot;
        private Text disconnectNoticeBodyText;
        private GameObject inGameCodeBadge;
        private Text inGameCodeText;

        // Top-right FPS & frame-time counter
        private GameObject fpsBadge;
        private Text fpsText;
        private int fpsFrameCount;
        private float fpsElapsed;
        private float fpsMaxFrameTime;
        private const float FpsRefreshInterval = 0.25f;
        private static readonly Color FpsGoodColor = new Color(0.62f, 0.90f, 0.45f, 1f);
        private static readonly Color FpsWarnColor = new Color(0.97f, 0.78f, 0.34f, 1f);
        private static readonly Color FpsLowColor = new Color(0.95f, 0.35f, 0.30f, 1f);

        // Start screen dynamic elements
        private RectTransform startNavContainerRect;
        private GameObject startParchmentCard;
        private GameObject mainNavPanel;
        private GameObject playModesNavPanel;
        private Image mainPlayBtnBg;
        private Image mainSettingsBtnBg;
        private Image modeJoinBtnBg;
        private Image modeHostBtnBg;

        private GameObject tabHostPanel;
        private GameObject tabJoinPanel;
        private GameObject tabSettingsPanel;
        private Text startFooterStatusText;
        private Text hostCodeDisplayText;
        private Text hostActionButtonText;
        private Button hostCopyButton;
        private Text hostCopyButtonText;
        private Button hostInviteButton;
        private Button hostEnterButton;
        private InputField joinCodeField;
        private Text joinFeedbackText;

        // Settings sliders & buttons (synced between Start Screen and ESC Pause Menu)
        private Slider startSensSlider;
        private Text startSensValueText;
        private Slider startVolSlider;
        private Text startVolValueText;
        private Slider startBrightnessSlider;
        private Text startBrightnessValueText;
        private Slider startBloomSlider;
        private Text startBloomValueText;
        private Image[] startFpsButtonBgs;
        private Text startFpsValueText;
        private Image startVSyncOnBg;
        private Image startVSyncOffBg;
        private Image[] startMonitorButtonBgs;
        private int[] startMonitorButtonValues;

        private Slider pauseSensSlider;
        private Text pauseSensValueText;
        private Slider pauseVolSlider;
        private Text pauseVolValueText;
        private Slider pauseBrightnessSlider;
        private Text pauseBrightnessValueText;
        private Slider pauseBloomSlider;
        private Text pauseBloomValueText;
        private Image[] pauseFpsButtonBgs;
        private Text pauseFpsValueText;
        private Image pauseVSyncOnBg;
        private Image pauseVSyncOffBg;
        private Image[] pauseMonitorButtonBgs;
        private int[] pauseMonitorButtonValues;
        private GameObject pauseSaveButtonObj;
        private Text pauseSaveButtonText;
        private GameObject pauseCodeSection;
        private Text pauseCodeValueText;
        private Text pauseCopyBtnText;

        private bool syncingSliders;
        private string lastFooterStatusMessage;
        private string lastBadgeJoinCode;
        private bool lastBadgeVisible;

        private void Awake()
        {
            theme = themeConfig != null ? themeConfig : UIThemeConfig.CreateRuntimeDefault();

            ResolveSceneReferences();
            uiFont = theme.customFont != null
                ? theme.customFont
                : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null)
                uiFont = Font.CreateDynamicFontFromOSFont("Georgia", 18);

            GameSettings.LoadAndApply(playerCam);
            EnsureEventSystem();
            BuildTextures();
            BuildUI();
        }

        private void Start()
        {
            if (connectionManager != null)
            {
                connectionManager.SetShowHud(false);
                connectionManager.OnSteamInviteJoined += HandleSteamInviteJoined;
                connectionManager.OnUnexpectedDisconnect += HandleUnexpectedDisconnect;
            }

            if (playerInteraction != null)
            {
                playerInteraction.ArtifactCollectedAtPosition += SaveManager.RecordCollectedArtifact;
            }

            EnterStartScreen();
        }

        private void OnApplicationQuit()
        {
            if (state == MenuState.Playing || state == MenuState.Paused)
            {
                SaveManager.SaveActiveSlot();
            }
        }

        private void OnDestroy()
        {
            if (connectionManager != null)
            {
                connectionManager.OnSteamInviteJoined -= HandleSteamInviteJoined;
                connectionManager.OnUnexpectedDisconnect -= HandleUnexpectedDisconnect;
            }

            if (playerInteraction != null)
                playerInteraction.ArtifactCollectedAtPosition -= SaveManager.RecordCollectedArtifact;

            if (saveSlotUI != null)
            {
                saveSlotUI.OnSlotSelected -= HandleSaveSlotSelected;
                saveSlotUI.OnBackClicked -= HandleSaveScreenBack;
            }

            if (sandyBackdropSprite != null) Destroy(sandyBackdropSprite);
            if (sandyBackdropTex != null) Destroy(sandyBackdropTex);
            if (goldBarSprite != null) Destroy(goldBarSprite);
            if (goldBarTex != null) Destroy(goldBarTex);
        }

        private void Update()
        {
            UpdateFpsCounter();
            UpdateRelayStatusReadouts();

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                if (CustomizationUI.IsOpen || CustomizationUI.LastClosedFrame == Time.frameCount)
                    return;

                if (state == MenuState.SaveSelect)
                {
                    HandleSaveScreenBack();
                    return;
                }

                if (state == MenuState.StartScreen)
                {
                    if (activeStartTab != StartTab.Overview)
                        SelectStartTab(StartTab.Overview);
                    else if (playSubmenuOpen)
                        SetPlaySubmenuOpen(false);
                    return;
                }

                if (state == MenuState.Playing)
                {
                    // Do not open ESC menu if player is at the Cleaning Station, a Market Shop, Dev Cheat Menu, or typing in Chat
                    if ((playerInteraction != null && playerInteraction.IsInCleaningMode) ||
                        CleaningStation.LastExitedCleaningFrame == Time.frameCount ||
                        ShopUI.IsAnyShopOpen ||
                        ShopUI.LastClosedFrame == Time.frameCount ||
                        CheatMenu.IsOpen ||
                        CheatMenu.LastClosedFrame == Time.frameCount ||
                        CoopChatUI.IsTyping ||
                        CoopChatUI.LastClosedFrame == Time.frameCount ||
                        CustomizationUI.IsOpen ||
                        CustomizationUI.LastClosedFrame == Time.frameCount ||
                        ArtifactPickerUI.IsOpen ||
                        ArtifactPickerUI.LastClosedFrame == Time.frameCount ||
                        InventoryUI.IsOpen ||
                        InventoryUI.LastClosedFrame == Time.frameCount)
                    {
                        return;
                    }

                    EnterPauseMenu();
                }
                else if (state == MenuState.Paused)
                {
                    if (pauseSettingsOpen)
                    {
                        SetPauseSettingsVisible(false);
                    }
                    else
                    {
                        ResumeGameplay();
                    }
                }
            }
        }

        private void ResolveSceneReferences()
        {
            if (playerMovement == null) playerMovement = FindFirstObjectByType<PlayerMovement>();
            if (playerCam == null) playerCam = FindFirstObjectByType<PlayerCam>();
            if (playerMining == null) playerMining = FindFirstObjectByType<Mining.Mining>();
            if (playerInteraction == null) playerInteraction = FindFirstObjectByType<PlayerInteraction>();
            if (archaeologyHud == null) archaeologyHud = FindFirstObjectByType<ArchaeologyHUD>();
            if (connectionManager == null) connectionManager = FindFirstObjectByType<ConnectionManager>();
        }

        private void EnsureEventSystem()
        {
            EventSystem es = FindFirstObjectByType<EventSystem>();
            if (es == null)
            {
                GameObject esObj = new GameObject("EventSystem");
                es = esObj.AddComponent<EventSystem>();
                esObj.AddComponent<InputSystemUIInputModule>();
            }
            else if (es.GetComponent<InputSystemUIInputModule>() == null)
            {
                es.gameObject.AddComponent<InputSystemUIInputModule>();
            }
        }

        #region State Transitions

        private void EnterStartScreen()
        {
            state = MenuState.StartScreen;
            pauseSettingsOpen = false;
            pendingPlayMode = PendingPlayMode.None;

            startScreenRoot.SetActive(true);
            if (saveSlotUI != null) saveSlotUI.Hide();
            pauseMenuRoot.SetActive(false);
            inGameCodeBadge.SetActive(false);

            SetGameplayControlsEnabled(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            SetPlaySubmenuOpen(false);
            SelectStartTab(StartTab.Overview);
            RefreshAllSettingSliders();
        }

        private void OpenSaveSlotScreen(PendingPlayMode mode, string modeLabel)
        {
            state = MenuState.SaveSelect;
            pendingPlayMode = mode;
            startScreenRoot.SetActive(false);
            pauseMenuRoot.SetActive(false);
            inGameCodeBadge.SetActive(false);

            if (saveSlotUI != null)
                saveSlotUI.Show(modeLabel);
        }

        private void ResumeGameplay()
        {
            state = MenuState.Playing;
            pauseSettingsOpen = false;

            startScreenRoot.SetActive(false);
            if (saveSlotUI != null) saveSlotUI.Hide();
            pauseMenuRoot.SetActive(false);

            SetGameplayControlsEnabled(true);
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            RefreshInGameCodeBadge();
        }

        private void EnterPauseMenu()
        {
            state = MenuState.Paused;
            pauseSettingsOpen = false;

            startScreenRoot.SetActive(false);
            if (saveSlotUI != null) saveSlotUI.Hide();
            pauseMenuRoot.SetActive(true);
            inGameCodeBadge.SetActive(false);
            SetPauseSettingsVisible(false);

            SetGameplayControlsEnabled(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            RefreshAllSettingSliders();
            RefreshPauseCodeSection();
            RefreshPauseSaveButton();
        }

        private void SetGameplayControlsEnabled(bool enabled)
        {
            if (playerMovement != null)
            {
                playerMovement.enabled = enabled;
                if (!enabled)
                {
                    playerMovement.ResetVelocity();
                }
            }

            if (playerCam != null) playerCam.enabled = enabled;
            if (playerMining != null) playerMining.enabled = enabled;
            if (playerInteraction != null) playerInteraction.enabled = enabled;
            if (archaeologyHud != null) archaeologyHud.enabled = enabled;
        }

        #endregion

        #region Button Handlers

        private void HandleSteamInviteJoined()
        {
            SaveManager.ClearActiveSlotSelection();
            ResumeGameplay();
        }

        private void HandleUnexpectedDisconnect(string reason)
        {
            SaveManager.ClearActiveSlotSelection();
            EnterStartScreen();
            ShowDisconnectNotice(reason);
        }

        private void ShowDisconnectNotice(string message)
        {
            if (disconnectNoticeRoot == null)
                return;

            if (disconnectNoticeBodyText != null)
                disconnectNoticeBodyText.text = string.IsNullOrEmpty(message) ? "Disconnected from server." : message;

            disconnectNoticeRoot.SetActive(true);
        }

        private void HandleSaveScreenBack()
        {
            state = MenuState.StartScreen;
            pendingPlayMode = PendingPlayMode.None;
            if (saveSlotUI != null) saveSlotUI.Hide();
            startScreenRoot.SetActive(true);
            SetPlaySubmenuOpen(true);
            SelectStartTab(StartTab.Overview);
        }

        private void HandleSaveSlotSelected(int slotIndex, bool isNewSlot)
        {
            if (isNewSlot)
                SaveManager.StartNewSlot(slotIndex);
            else
                SaveManager.LoadSlot(slotIndex);

            PendingPlayMode chosenMode = pendingPlayMode;
            pendingPlayMode = PendingPlayMode.None;

            switch (chosenMode)
            {
                case PendingPlayMode.Solo:
                    if (saveSlotUI != null) saveSlotUI.Hide();
                    CustomizationUI.EnsureExists().OpenPreLobby(
                        "ENTER SOLO EXPEDITION",
                        onContinue: () =>
                        {
                            if (connectionManager != null && connectionManager.IsConnected)
                                connectionManager.StopConnections();
                            ResumeGameplay();
                        },
                        onBack: EnterStartScreen);
                    break;

                case PendingPlayMode.LocalHost:
                    if (saveSlotUI != null) saveSlotUI.Hide();
                    CustomizationUI.EnsureExists().OpenPreLobby(
                        "START LOCAL HOST",
                        onContinue: () =>
                        {
                            if (connectionManager != null)
                                connectionManager.StartLocalHost();
                            ResumeGameplay();
                        },
                        onBack: EnterStartScreen);
                    break;

                case PendingPlayMode.SteamHost:
                    if (saveSlotUI != null) saveSlotUI.Hide();
                    CustomizationUI.EnsureExists().OpenPreLobby(
                        "HOST STEAM LOBBY",
                        onContinue: () =>
                        {
                            state = MenuState.StartScreen;
                            startScreenRoot.SetActive(true);
                            SetPlaySubmenuOpen(true);
                            SelectStartTab(StartTab.Host);
                            OnHostClicked();
                        },
                        onBack: EnterStartScreen);
                    break;

                default:
                    ResumeGameplay();
                    break;
            }
        }

        private void OnPauseSaveClicked()
        {
            if (!SaveManager.HasActiveSlot)
                return;

            bool ok = SaveManager.SaveActiveSlot();
            if (pauseSaveButtonText != null)
            {
                pauseSaveButtonText.text = ok
                    ? $"SAVED!  (SLOT {SaveManager.ActiveSlotIndex + 1})"
                    : "SAVE FAILED";
            }
        }

        private void RefreshPauseSaveButton()
        {
            if (pauseSaveButtonObj == null)
                return;

            bool canSave = SaveManager.HasActiveSlot;
            pauseSaveButtonObj.SetActive(canSave);
            if (canSave && pauseSaveButtonText != null)
            {
                pauseSaveButtonText.text = $"{theme.saveGameButtonLabel}  (SLOT {SaveManager.ActiveSlotIndex + 1})";
            }
        }

        private void OnPlaySoloClicked()
        {
            OpenSaveSlotScreen(PendingPlayMode.Solo, "SOLO PLAY");
        }

        private void OnLocalHostClicked()
        {
            OpenSaveSlotScreen(PendingPlayMode.LocalHost, "LOCAL HOST");
        }

        private void OnSteamHostModeClicked()
        {
            OpenSaveSlotScreen(PendingPlayMode.SteamHost, "HOST (STEAM)");
        }

        private async void OnHostClicked()
        {
            if (connectionManager == null || connectionManager.IsBusy)
                return;

            hostActionButtonText.text = "CREATING STEAM CAMP...";
            string code = await connectionManager.StartHostWithSteamAsync();

            if (!string.IsNullOrEmpty(code))
            {
                hostCodeDisplayText.text = code;
                hostActionButtonText.text = "CAMP ACTIVE";
                hostCopyButton.gameObject.SetActive(true);
                if (hostInviteButton != null) hostInviteButton.gameObject.SetActive(true);
                hostEnterButton.gameObject.SetActive(true);
                GUIUtility.systemCopyBuffer = code;
                hostCopyButtonText.text = "COPIED!";
            }
            else
            {
                hostActionButtonText.text = "HOST & GET CODE";
                hostCodeDisplayText.text = "STEAM ERROR";
            }
        }

        private void OnJoinClicked()
        {
            if (connectionManager == null || connectionManager.IsBusy)
                return;

            string code = joinCodeField != null ? joinCodeField.text.Trim().ToUpperInvariant() : string.Empty;
            if (string.IsNullOrEmpty(code))
            {
                joinFeedbackText.text = "Enter a 6-character code first.";
                return;
            }

            startScreenRoot.SetActive(false);
            CustomizationUI.EnsureExists().OpenPreLobby(
                $"JOIN LOBBY ({code})",
                onContinue: () => JoinLobbyWithCodeAsync(code),
                onBack: () =>
                {
                    startScreenRoot.SetActive(true);
                    SetPlaySubmenuOpen(true);
                    SelectStartTab(StartTab.Join);
                });
        }

        private async void JoinLobbyWithCodeAsync(string code)
        {
            startScreenRoot.SetActive(true);
            SetPlaySubmenuOpen(true);
            SelectStartTab(StartTab.Join);

            joinFeedbackText.text = $"Searching Steam for {code}...";
            bool ok = await connectionManager.StartClientWithSteamAsync(code);
            if (ok)
            {
                SaveManager.ClearActiveSlotSelection();
                joinFeedbackText.text = string.Empty;
                ResumeGameplay();
            }
            else
            {
                joinFeedbackText.text = connectionManager.StatusMessage;
            }
        }

        private void OnExitToStartScreenClicked()
        {
            SaveManager.SaveActiveSlot();
            SaveManager.ClearActiveSlotSelection();

            if (connectionManager != null && connectionManager.IsConnected)
                connectionManager.StopConnections();

            if (hostCodeDisplayText != null) hostCodeDisplayText.text = "------";
            if (hostActionButtonText != null) hostActionButtonText.text = "HOST & GET CODE";
            if (hostCopyButton != null) hostCopyButton.gameObject.SetActive(false);
            if (hostInviteButton != null) hostInviteButton.gameObject.SetActive(false);
            if (hostEnterButton != null) hostEnterButton.gameObject.SetActive(false);

            EnterStartScreen();
        }

        private void OnQuitDesktopClicked()
        {
            SaveManager.SaveActiveSlot();

            if (connectionManager != null && connectionManager.IsConnected)
                connectionManager.StopConnections();

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnSensitivitySliderChanged(float value)
        {
            if (syncingSliders)
                return;

            GameSettings.SetSensitivity(value, playerCam);
            RefreshAllSettingSliders();
        }

        private void OnVolumeSliderChanged(float value)
        {
            if (syncingSliders)
                return;

            GameSettings.SetMasterVolume(value);
            RefreshAllSettingSliders();
        }

        private void OnBrightnessSliderChanged(float value)
        {
            if (syncingSliders)
                return;

            GameSettings.SetBrightness(value);
            RefreshAllSettingSliders();
        }

        private void OnBloomSliderChanged(float value)
        {
            if (syncingSliders)
                return;

            GameSettings.SetBloomIntensity(value);
            RefreshAllSettingSliders();
        }

        private void OnTargetFpsSelected(int fps)
        {
            GameSettings.SetTargetFps(fps);
            RefreshAllSettingSliders();
        }

        private void OnVSyncSelected(bool enabled)
        {
            GameSettings.SetVSync(enabled);
            RefreshAllSettingSliders();
        }

        private void OnMonitorSelected(int monitorIndex)
        {
            GameSettings.SetMonitorIndex(monitorIndex);
            RefreshAllSettingSliders();
        }

        private void RefreshAllSettingSliders()
        {
            syncingSliders = true;
            float sens = GameSettings.Sensitivity;
            float vol = GameSettings.MasterVolume;
            float brightness = GameSettings.Brightness;
            float bloom = GameSettings.BloomIntensity;
            int targetFps = GameSettings.TargetFps;
            bool vsync = GameSettings.VSyncEnabled;
            int monitorIdx = GameSettings.SelectedMonitorIndex;
            string fpsLabel = vsync ? "VSYNC ACTIVE" : GameSettings.FormatFpsLabel(targetFps);
            string brightnessLabel = brightness >= 0f ? $"+{brightness:0.00} EV" : $"{brightness:0.00} EV";
            string bloomLabel = $"{Mathf.RoundToInt(bloom * 100f)}%";

            if (startSensSlider != null) startSensSlider.SetValueWithoutNotify(sens);
            if (startSensValueText != null) startSensValueText.text = Mathf.RoundToInt(sens).ToString();
            if (startVolSlider != null) startVolSlider.SetValueWithoutNotify(vol);
            if (startVolValueText != null) startVolValueText.text = $"{Mathf.RoundToInt(vol * 100f)}%";
            if (startBrightnessSlider != null) startBrightnessSlider.SetValueWithoutNotify(brightness);
            if (startBrightnessValueText != null) startBrightnessValueText.text = brightnessLabel;
            if (startBloomSlider != null) startBloomSlider.SetValueWithoutNotify(bloom);
            if (startBloomValueText != null) startBloomValueText.text = bloomLabel;
            if (startFpsValueText != null) startFpsValueText.text = fpsLabel;
            RefreshFpsButtonHighlights(startFpsButtonBgs, targetFps);
            RefreshVSyncButtonHighlights(startVSyncOnBg, startVSyncOffBg, vsync);
            RefreshMonitorButtonHighlights(startMonitorButtonBgs, startMonitorButtonValues, monitorIdx);

            if (pauseSensSlider != null) pauseSensSlider.SetValueWithoutNotify(sens);
            if (pauseSensValueText != null) pauseSensValueText.text = Mathf.RoundToInt(sens).ToString();
            if (pauseVolSlider != null) pauseVolSlider.SetValueWithoutNotify(vol);
            if (pauseVolValueText != null) pauseVolValueText.text = $"{Mathf.RoundToInt(vol * 100f)}%";
            if (pauseBrightnessSlider != null) pauseBrightnessSlider.SetValueWithoutNotify(brightness);
            if (pauseBrightnessValueText != null) pauseBrightnessValueText.text = brightnessLabel;
            if (pauseBloomSlider != null) pauseBloomSlider.SetValueWithoutNotify(bloom);
            if (pauseBloomValueText != null) pauseBloomValueText.text = bloomLabel;
            if (pauseFpsValueText != null) pauseFpsValueText.text = fpsLabel;
            RefreshFpsButtonHighlights(pauseFpsButtonBgs, targetFps);
            RefreshVSyncButtonHighlights(pauseVSyncOnBg, pauseVSyncOffBg, vsync);
            RefreshMonitorButtonHighlights(pauseMonitorButtonBgs, pauseMonitorButtonValues, monitorIdx);
            syncingSliders = false;
        }

        private void RefreshMonitorButtonHighlights(Image[] bgs, int[] values, int activeMonitor)
        {
            if (bgs == null || values == null)
                return;

            for (int i = 0; i < bgs.Length && i < values.Length; i++)
            {
                if (bgs[i] != null)
                {
                    bgs[i].color = values[i] == activeMonitor ? CrimsonNormal : DeepUmber;
                }
            }
        }

        private void RefreshVSyncButtonHighlights(Image onBg, Image offBg, bool enabled)
        {
            if (onBg != null) onBg.color = enabled ? CrimsonNormal : DeepUmber;
            if (offBg != null) offBg.color = !enabled ? CrimsonNormal : DeepUmber;
        }

        private void RefreshFpsButtonHighlights(Image[] buttonBgs, int activeFps)
        {
            if (buttonBgs == null)
                return;

            int[] presets = GameSettings.FpsPresets;
            for (int i = 0; i < buttonBgs.Length && i < presets.Length; i++)
            {
                if (buttonBgs[i] != null)
                {
                    buttonBgs[i].color = presets[i] == activeFps ? CrimsonNormal : DeepUmber;
                }
            }
        }

        private void SetPlaySubmenuOpen(bool open)
        {
            playSubmenuOpen = open;
            if (mainNavPanel != null) mainNavPanel.SetActive(!open);
            if (playModesNavPanel != null) playModesNavPanel.SetActive(open);
            RefreshStartNavHighlights();
        }

        private void SelectStartTab(StartTab tab)
        {
            activeStartTab = tab;
            bool showRightCard = tab != StartTab.Overview;

            if (startParchmentCard != null)
                startParchmentCard.SetActive(showRightCard);

            if (startNavContainerRect != null)
            {
                if (showRightCard)
                    SetAnchors(startNavContainerRect, new Vector2(0.05f, 0.06f), new Vector2(0.38f, 0.71f), Vector2.zero, Vector2.zero);
                else
                    SetAnchors(startNavContainerRect, new Vector2(0.31f, 0.06f), new Vector2(0.69f, 0.71f), Vector2.zero, Vector2.zero);
            }

            if (tabHostPanel != null) tabHostPanel.SetActive(tab == StartTab.Host);
            if (tabJoinPanel != null) tabJoinPanel.SetActive(tab == StartTab.Join);
            if (tabSettingsPanel != null) tabSettingsPanel.SetActive(tab == StartTab.Settings);
            RefreshStartNavHighlights();
        }

        private void RefreshStartNavHighlights()
        {
            if (mainPlayBtnBg != null) mainPlayBtnBg.color = (playSubmenuOpen || activeStartTab == StartTab.Overview) ? CrimsonNormal : DeepUmber;
            if (mainSettingsBtnBg != null) mainSettingsBtnBg.color = (!playSubmenuOpen && activeStartTab == StartTab.Settings) ? CrimsonNormal : DeepUmber;
            if (modeHostBtnBg != null) modeHostBtnBg.color = (playSubmenuOpen && activeStartTab == StartTab.Host) ? CrimsonNormal : DeepUmber;
            if (modeJoinBtnBg != null) modeJoinBtnBg.color = (playSubmenuOpen && activeStartTab == StartTab.Join) ? CrimsonNormal : DeepUmber;
        }

        private void SetPauseSettingsVisible(bool showSettings)
        {
            pauseSettingsOpen = showSettings;
            pauseMainPanel.SetActive(!showSettings);
            pauseSettingsPanel.SetActive(showSettings);
            if (showSettings) RefreshAllSettingSliders();
        }

        private void UpdateFpsCounter()
        {
            if (fpsText == null)
                return;

            float dt = Time.unscaledDeltaTime;
            fpsFrameCount++;
            fpsElapsed += dt;
            if (dt > fpsMaxFrameTime)
                fpsMaxFrameTime = dt;

            if (fpsElapsed < FpsRefreshInterval)
                return;

            int fps = Mathf.RoundToInt(fpsFrameCount / fpsElapsed);
            float spikeMs = fpsMaxFrameTime * 1000f;
            fpsText.text = $"{fps} FPS | {spikeMs:0.0}ms";
            fpsText.color = fps >= 55 ? FpsGoodColor : (fps >= 30 ? FpsWarnColor : FpsLowColor);

            fpsFrameCount = 0;
            fpsElapsed = 0f;
            fpsMaxFrameTime = 0f;
        }

        private void UpdateRelayStatusReadouts()
        {
            if (connectionManager == null)
                return;

            string statusMsg = connectionManager.StatusMessage;
            if (startFooterStatusText != null && statusMsg != lastFooterStatusMessage)
            {
                lastFooterStatusMessage = statusMsg;
                startFooterStatusText.text = $"Steam (480): {statusMsg}   ◆   v0.1";
            }

            if (state == MenuState.Playing)
            {
                RefreshInGameCodeBadge();
            }
        }

        private void RefreshInGameCodeBadge()
        {
            if (inGameCodeBadge == null || connectionManager == null)
                return;

            string code = connectionManager.ActiveJoinCode;
            bool hasCode = connectionManager.IsConnected && !string.IsNullOrEmpty(code);

            if (hasCode != lastBadgeVisible || inGameCodeBadge.activeSelf != hasCode)
            {
                lastBadgeVisible = hasCode;
                inGameCodeBadge.SetActive(hasCode);
            }

            if (hasCode && code != lastBadgeJoinCode)
            {
                lastBadgeJoinCode = code;
                inGameCodeText.text = $"CAMP CODE: {code}   (ESC)";
            }
        }

        private void RefreshPauseCodeSection()
        {
            if (pauseCodeSection == null || connectionManager == null)
                return;

            bool hasCode = connectionManager.IsConnected && !string.IsNullOrEmpty(connectionManager.ActiveJoinCode);
            pauseCodeSection.SetActive(hasCode);
            if (hasCode)
            {
                pauseCodeValueText.text = $"CAMP CODE: {connectionManager.ActiveJoinCode}";
                pauseCopyBtnText.text = "COPY";
            }
        }

        #endregion

        #region Procedural Textures & UI Construction

        private void BuildTextures()
        {
            // Sandy damask wallpaper texture (echoing Thieves' Joust patterned background in warm desert tones)
            const int w = 256;
            const int h = 256;
            sandyBackdropTex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Repeat
            };

            for (int y = 0; y < h; y++)
            {
                float v = (float)y / (h - 1);
                Color grad = Color.Lerp(WarmSandBottom, WarmSandTop, v);

                for (int x = 0; x < w; x++)
                {
                    // Subtle repeating diamond/feather damask motif
                    int px = x % 32;
                    int py = y % 48;
                    float nx = Mathf.Abs(px - 16f) / 16f;
                    float ny = Mathf.Abs(py - 24f) / 24f;
                    float diamond = Mathf.Abs((nx + ny) - 0.85f);
                    float motif = diamond < 0.06f ? 0.055f : 0f;
                    float grain = (Mathf.PerlinNoise(x * 0.14f, y * 0.14f) - 0.5f) * 0.04f;

                    Color c = new Color(
                        Mathf.Clamp01(grad.r + motif + grain),
                        Mathf.Clamp01(grad.g + motif * 0.85f + grain),
                        Mathf.Clamp01(grad.b + motif * 0.55f + grain),
                        1f
                    );
                    sandyBackdropTex.SetPixel(x, y, c);
                }
            }
            sandyBackdropTex.Apply();
            sandyBackdropSprite = Sprite.Create(sandyBackdropTex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));

            // Signature brushed metallic-gold horizontal bar texture
            goldBarTex = new Texture2D(256, 4, TextureFormat.RGBA32, false);
            for (int x = 0; x < 256; x++)
            {
                float u = x / 255f;
                float sheen = Mathf.Sin(u * Mathf.PI);
                Color col = Color.Lerp(GoldDark, GoldBright, 0.35f + sheen * 0.65f);
                for (int y = 0; y < 4; y++)
                    goldBarTex.SetPixel(x, y, col);
            }
            goldBarTex.Apply();
            goldBarSprite = Sprite.Create(goldBarTex, new Rect(0, 0, 256, 4), new Vector2(0.5f, 0.5f));
        }

        private void BuildUI()
        {
            GameObject canvasObj = new GameObject("GameMenuCanvas");
            canvasObj.transform.SetParent(transform, false);
            rootCanvas = canvasObj.AddComponent<Canvas>();
            rootCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            rootCanvas.sortingOrder = 100;

            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            canvasObj.AddComponent<GraphicRaycaster>();

            BuildStartScreen(canvasObj.transform);
            BuildSaveSlotScreen(canvasObj.transform);
            BuildPauseMenu(canvasObj.transform);
            BuildDisconnectNoticeModal(canvasObj.transform);
            BuildInGameCodeBadge(canvasObj.transform);
            BuildFpsBadge(canvasObj.transform);
        }

        private void BuildDisconnectNoticeModal(Transform parent)
        {
            disconnectNoticeRoot = CreateRect("DisconnectNoticeOverlay", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            disconnectNoticeRoot.AddComponent<Image>().color = new Color(0.05f, 0.03f, 0.02f, 0.78f);

            GameObject outer = CreateRect("NoticeOuter", disconnectNoticeRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-310f, -150f), new Vector2(310f, 150f));
            outer.AddComponent<Image>().color = InkBlack;

            GameObject inner = CreateRect("NoticeInner", outer.transform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            inner.AddComponent<Image>().color = DeepUmber;
            AddGoldOutline(inner, GoldBright, 2f);

            Text title = CreateText("NoticeTitle", inner.transform, "DISCONNECTED FROM SERVER", 26, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(title.rectTransform, new Vector2(0.05f, 0.70f), new Vector2(0.95f, 0.94f), Vector2.zero, Vector2.zero);

            disconnectNoticeBodyText = CreateText("NoticeBody", inner.transform, string.Empty, 19, FontStyle.Normal, ParchmentBg, TextAnchor.MiddleCenter);
            disconnectNoticeBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetAnchors(disconnectNoticeBodyText.rectTransform, new Vector2(0.06f, 0.28f), new Vector2(0.94f, 0.68f), Vector2.zero, Vector2.zero);

            GameObject okBtnObj = CreateRect("OkBtn", inner.transform, new Vector2(0.32f, 0.08f), new Vector2(0.68f, 0.24f), Vector2.zero, Vector2.zero);
            okBtnObj.AddComponent<Image>().color = GoldBright;
            AddGoldOutline(okBtnObj, GoldDark, 2f);
            Button okBtn = okBtnObj.AddComponent<Button>();
            okBtn.onClick.AddListener(() => disconnectNoticeRoot.SetActive(false));

            Text okTxt = CreateText("OkLabel", okBtnObj.transform, "OK", 20, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleCenter);
            SetAnchors(okTxt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            disconnectNoticeRoot.SetActive(false);
        }

        private void BuildSaveSlotScreen(Transform canvasParent)
        {
            if (saveSlotUI == null)
                saveSlotUI = GetComponent<SaveSlotUI>();
            if (saveSlotUI == null)
                saveSlotUI = gameObject.AddComponent<SaveSlotUI>();

            saveSlotUI.Initialize(canvasParent, theme, uiFont, sandyBackdropSprite, goldBarSprite);
            saveSlotUI.OnSlotSelected += HandleSaveSlotSelected;
            saveSlotUI.OnBackClicked += HandleSaveScreenBack;
        }

        private void BuildStartScreen(Transform parent)
        {
            startScreenRoot = CreateRect("StartScreen", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // Bold black ink outer frame
            Image outerInk = startScreenRoot.AddComponent<Image>();
            outerInk.color = InkBlack;

            // Inner sandy damask canvas (12px ink margin)
            GameObject stage = CreateRect("Stage", startScreenRoot.transform, Vector2.zero, Vector2.one, new Vector2(14f, 14f), new Vector2(-14f, -14f));
            Image stageBg = stage.AddComponent<Image>();
            stageBg.sprite = theme.customBackdropSprite != null ? theme.customBackdropSprite : sandyBackdropSprite;
            stageBg.type = Image.Type.Simple;

            // Lower dark plaque (bottom 12% of screen)
            GameObject lowerPlaque = CreateRect("LowerPlaque", stage.transform, new Vector2(0f, 0f), new Vector2(1f, 0.11f), Vector2.zero, Vector2.zero);
            lowerPlaque.AddComponent<Image>().color = DeepUmber;

            // Thick brushed-gold divider bar sitting right on top of the lower plaque
            GameObject goldBar = CreateRect("GoldDividerBar", stage.transform, new Vector2(0f, 0.11f), new Vector2(1f, 0.11f), new Vector2(0f, 0f), new Vector2(0f, 14f));
            goldBar.AddComponent<Image>().sprite = goldBarSprite;

            // Lower plaque subtitle & Steam status
            Text plaqueLeft = CreateText("Subtitle", lowerPlaque.transform, theme.subtitleText, 24, FontStyle.Bold, GoldBright, TextAnchor.MiddleLeft);
            SetAnchors(plaqueLeft.rectTransform, new Vector2(0f, 0f), new Vector2(0.6f, 1f), new Vector2(48f, 0f), Vector2.zero);

            startFooterStatusText = CreateText("SteamStatus", lowerPlaque.transform, "Steam (480): Initializing...", 20, FontStyle.Normal, new Color(0.84f, 0.72f, 0.48f, 1f), TextAnchor.MiddleRight);
            SetAnchors(startFooterStatusText.rectTransform, new Vector2(0.55f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(-48f, 0f));

            // Inner thin gold framed container above the gold bar
            GameObject innerFrame = CreateRect("InnerGoldFrame", stage.transform, new Vector2(0.05f, 0.16f), new Vector2(0.95f, 0.94f), Vector2.zero, Vector2.zero);
            Image innerBorder = innerFrame.AddComponent<Image>();
            innerBorder.color = new Color(0.11f, 0.07f, 0.04f, 0.45f);
            AddGoldOutline(innerFrame, GoldMid, 2f);

            // Sculpted Gold Title at top center
            Text titleShadow = CreateText("TitleShadow", innerFrame.transform, theme.gameTitle, 82, FontStyle.Bold, GoldDark, TextAnchor.MiddleCenter);
            SetAnchors(titleShadow.rectTransform, new Vector2(0.1f, 0.79f), new Vector2(0.9f, 0.96f), new Vector2(4f, -5f), new Vector2(4f, -5f));

            Text title = CreateText("Title", innerFrame.transform, theme.gameTitle, 82, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(title.rectTransform, new Vector2(0.1f, 0.79f), new Vector2(0.9f, 0.96f), Vector2.zero, Vector2.zero);

            // Diamond hairline divider under title
            GameObject ruleRow = CreateRect("DiamondRule", innerFrame.transform, new Vector2(0.25f, 0.74f), new Vector2(0.75f, 0.79f), Vector2.zero, Vector2.zero);
            GameObject leftRule = CreateRect("LeftRule", ruleRow.transform, new Vector2(0f, 0.48f), new Vector2(0.46f, 0.52f), Vector2.zero, Vector2.zero);
            leftRule.AddComponent<Image>().color = GoldMid;
            Text diamond = CreateText("Diamond", ruleRow.transform, "◆", 22, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(diamond.rectTransform, new Vector2(0.46f, 0f), new Vector2(0.54f, 1f), Vector2.zero, Vector2.zero);
            GameObject rightRule = CreateRect("RightRule", ruleRow.transform, new Vector2(0.54f, 0.48f), new Vector2(1f, 0.52f), Vector2.zero, Vector2.zero);
            rightRule.AddComponent<Image>().color = GoldMid;

            // Left/Center Navigation Column container (centers when no right card is open; shifts left for Settings/Join/Host)
            GameObject navContainer = CreateRect("NavContainer", innerFrame.transform, new Vector2(0.31f, 0.06f), new Vector2(0.69f, 0.71f), Vector2.zero, Vector2.zero);
            startNavContainerRect = navContainer.GetComponent<RectTransform>();

            // 1) Main Menu Buttons: PLAY, SETTINGS, QUIT TO DESKTOP
            mainNavPanel = CreateRect("MainNavPanel", navContainer.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            VerticalLayoutGroup mainNavLayout = mainNavPanel.AddComponent<VerticalLayoutGroup>();
            mainNavLayout.spacing = 16f;
            mainNavLayout.childControlWidth = true;
            mainNavLayout.childControlHeight = true;
            mainNavLayout.childForceExpandWidth = true;
            mainNavLayout.childForceExpandHeight = false;

            mainPlayBtnBg = CreateJoustButton(mainNavPanel.transform, theme.playButtonLabel, 68f, () =>
            {
                SetPlaySubmenuOpen(true);
                SelectStartTab(StartTab.Overview);
            }).GetComponent<Image>();
            mainSettingsBtnBg = CreateJoustButton(mainNavPanel.transform, theme.settingsButtonLabel, 64f, () =>
            {
                SelectStartTab(activeStartTab == StartTab.Settings ? StartTab.Overview : StartTab.Settings);
            }).GetComponent<Image>();
            CreateJoustButton(mainNavPanel.transform, theme.quitDesktopLabel, 54f, OnQuitDesktopClicked);

            // 2) Play Modes Submenu: SOLO PLAY, LOCAL HOST, HOST, JOIN A SERVER, BACK
            playModesNavPanel = CreateRect("PlayModesNavPanel", navContainer.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            VerticalLayoutGroup modesLayout = playModesNavPanel.AddComponent<VerticalLayoutGroup>();
            modesLayout.spacing = 12f;
            modesLayout.childControlWidth = true;
            modesLayout.childControlHeight = true;
            modesLayout.childForceExpandWidth = true;
            modesLayout.childForceExpandHeight = false;

            CreateJoustButton(playModesNavPanel.transform, theme.soloPlayLabel, 58f, OnPlaySoloClicked);
            CreateJoustButton(playModesNavPanel.transform, theme.localHostLabel, 58f, OnLocalHostClicked);
            modeHostBtnBg = CreateJoustButton(playModesNavPanel.transform, theme.hostLabel, 58f, OnSteamHostModeClicked).GetComponent<Image>();
            modeJoinBtnBg = CreateJoustButton(playModesNavPanel.transform, theme.joinServerLabel, 58f, () =>
            {
                SelectStartTab(activeStartTab == StartTab.Join ? StartTab.Overview : StartTab.Join);
            }).GetComponent<Image>();
            CreateJoustButton(playModesNavPanel.transform, theme.backButtonLabel, 48f, () =>
            {
                SetPlaySubmenuOpen(false);
                SelectStartTab(StartTab.Overview);
            });
            playModesNavPanel.SetActive(false);

            // Right Gilded Sandy Parchment Card (hidden on Main Menu & Play Modes; shown only for Settings / Join / Active Host)
            startParchmentCard = CreateRect("ParchmentCard", innerFrame.transform, new Vector2(0.43f, 0.06f), new Vector2(0.95f, 0.71f), Vector2.zero, Vector2.zero);
            Image cardBg = startParchmentCard.AddComponent<Image>();
            cardBg.color = ParchmentBg;
            if (theme.customCardSprite != null) cardBg.sprite = theme.customCardSprite;
            startParchmentCard.AddComponent<RectMask2D>();
            AddGoldOutline(startParchmentCard, GoldMid, 3f);

            tabHostPanel = BuildHostTab(startParchmentCard.transform);
            tabJoinPanel = BuildJoinTab(startParchmentCard.transform);
            tabSettingsPanel = BuildStartSettingsTab(startParchmentCard.transform);
            startParchmentCard.SetActive(false);
        }

        private GameObject BuildHostTab(Transform parent)
        {
            GameObject root = CreatePaddedPanel("TabHost", parent);
            CreateCardHeader(root.transform, "HOST CO-OP CAMP");
            CreateCardBody(root.transform, "Open a Steam lobby (Spacewar 480, up to 4 players). Friends can join via the 6-character code or Steam Friends.");

            // Code display box
            GameObject codeBox = CreateLayoutBox("CodeBox", root.transform, 78f, new Color(0.20f, 0.12f, 0.05f, 0.15f));
            AddGoldOutline(codeBox, GoldDark, 2f);
            hostCodeDisplayText = CreateText("CodeText", codeBox.transform, "------", 38, FontStyle.Bold, ParchmentAccent, TextAnchor.MiddleCenter);
            SetAnchors(hostCodeDisplayText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            Button hostBtn = CreateGildedCtaButton(root.transform, "HOST & GET CODE", 56f, OnHostClicked);
            hostActionButtonText = hostBtn.GetComponentInChildren<Text>();

            // Side-by-side row for Copy Code, Invite Friends & Enter Dig Site
            GameObject actionRow = new GameObject("HostActionRow", typeof(RectTransform));
            actionRow.transform.SetParent(root.transform, false);
            actionRow.AddComponent<LayoutElement>().preferredHeight = 54f;
            HorizontalLayoutGroup rowLayout = actionRow.AddComponent<HorizontalLayoutGroup>();
            rowLayout.spacing = 10f;
            rowLayout.childControlWidth = true;
            rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = true;
            rowLayout.childForceExpandHeight = true;

            hostCopyButton = CreateJoustButton(actionRow.transform, "COPY CODE", 54f, () =>
            {
                if (connectionManager != null && !string.IsNullOrEmpty(connectionManager.ActiveJoinCode))
                {
                    GUIUtility.systemCopyBuffer = connectionManager.ActiveJoinCode;
                    hostCopyButtonText.text = "COPIED!";
                }
            });
            hostCopyButtonText = hostCopyButton.GetComponentInChildren<Text>();
            hostCopyButton.gameObject.SetActive(false);

            hostInviteButton = CreateJoustButton(actionRow.transform, "INVITE FRIENDS", 54f, () =>
            {
                connectionManager?.OpenInviteOverlay();
            });
            hostInviteButton.gameObject.SetActive(false);

            hostEnterButton = CreateGildedCtaButton(actionRow.transform, "ENTER DIG SITE", 54f, ResumeGameplay);
            hostEnterButton.gameObject.SetActive(false);

            return root;
        }

        private GameObject BuildJoinTab(Transform parent)
        {
            GameObject root = CreatePaddedPanel("TabJoin", parent);
            CreateCardHeader(root.transform, "JOIN FRIEND'S CAMP");
            CreateCardBody(root.transform, "Enter the 6-character Steam Camp Code shared by your host, or accept a Steam Friend invite directly.");

            // Join code input field
            GameObject inputObj = CreateLayoutBox("JoinCodeInput", root.transform, 64f, new Color(1f, 0.97f, 0.90f, 1f));
            AddGoldOutline(inputObj, GoldDark, 2f);

            joinCodeField = inputObj.AddComponent<InputField>();
            joinCodeField.characterLimit = 20;

            Text placeholder = CreateText("Placeholder", inputObj.transform, "ENTER CODE (E.G. K4M9QP)", 24, FontStyle.Italic, new Color(0.55f, 0.42f, 0.28f, 0.8f), TextAnchor.MiddleCenter);
            SetAnchors(placeholder.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 4f), new Vector2(-14f, -4f));

            Text inputText = CreateText("Text", inputObj.transform, string.Empty, 30, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleCenter);
            SetAnchors(inputText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14f, 4f), new Vector2(-14f, -4f));

            joinCodeField.placeholder = placeholder;
            joinCodeField.textComponent = inputText;
            joinCodeField.onValueChanged.AddListener(v =>
            {
                string upper = v.ToUpperInvariant();
                if (upper != v) joinCodeField.text = upper;
            });

            CreateGildedCtaButton(root.transform, "JOIN CAMP", 62f, OnJoinClicked);

            joinFeedbackText = CreateText("JoinFeedback", root.transform, string.Empty, 20, FontStyle.Bold, ParchmentAccent, TextAnchor.MiddleCenter);
            joinFeedbackText.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

            return root;
        }

        private GameObject BuildStartSettingsTab(Transform parent)
        {
            GameObject root = CreatePaddedPanel("TabSettings", parent);
            VerticalLayoutGroup vLayout = root.GetComponent<VerticalLayoutGroup>();
            if (vLayout != null)
            {
                vLayout.spacing = 6f;
                vLayout.padding = new RectOffset(28, 28, 10, 10);
            }

            CreateCardHeader(root.transform, "SETTINGS");

            CreateSliderRow(root.transform, "Mouse Sensitivity", GameSettings.MinSensitivity, GameSettings.MaxSensitivity, GameSettings.Sensitivity,
                OnSensitivitySliderChanged, out startSensSlider, out startSensValueText);

            CreateSliderRow(root.transform, "Master Audio Volume", 0f, 1f, GameSettings.MasterVolume,
                OnVolumeSliderChanged, out startVolSlider, out startVolValueText);

            CreateSliderRow(root.transform, "Brightness (Exposure)", GameSettings.MinBrightness, GameSettings.MaxBrightness, GameSettings.Brightness,
                OnBrightnessSliderChanged, out startBrightnessSlider, out startBrightnessValueText);

            CreateSliderRow(root.transform, "Bloom Intensity", GameSettings.MinBloom, GameSettings.MaxBloom, GameSettings.BloomIntensity,
                OnBloomSliderChanged, out startBloomSlider, out startBloomValueText);

            CreateFpsSelectorRow(root.transform, out startFpsButtonBgs, out startFpsValueText);
            CreateVSyncToggleRow(root.transform, out startVSyncOnBg, out startVSyncOffBg);
            CreateMonitorSelectorRow(root.transform, out startMonitorButtonBgs, out startMonitorButtonValues);

            CreateGildedCtaButton(root.transform, "BACK", 40f, () => SelectStartTab(StartTab.Overview));

            return root;
        }

        private void BuildPauseMenu(Transform parent)
        {
            pauseMenuRoot = CreateRect("PauseMenuOverlay", parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            pauseMenuRoot.AddComponent<Image>().color = new Color(0.06f, 0.04f, 0.02f, 0.72f);

            // Centered Thieves' Joust framed pause plaque (generous height so all buttons, settings, and Steam code fit cleanly)
            GameObject cardOuter = CreateRect("PauseCardOuter", pauseMenuRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-310f, -415f), new Vector2(310f, 415f));
            cardOuter.AddComponent<Image>().color = InkBlack;

            GameObject cardInner = CreateRect("PauseCardInner", cardOuter.transform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));
            cardInner.AddComponent<Image>().color = DeepUmber;
            cardInner.AddComponent<RectMask2D>();
            AddGoldOutline(cardInner, GoldMid, 2f);

            // Top header + brushed gold divider bar
            Text pauseTitle = CreateText("PauseTitle", cardInner.transform, "PAUSED", 38, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(pauseTitle.rectTransform, new Vector2(0f, 0.84f), new Vector2(1f, 0.98f), Vector2.zero, Vector2.zero);

            GameObject pauseGoldBar = CreateRect("PauseGoldBar", cardInner.transform, new Vector2(0f, 0.81f), new Vector2(1f, 0.81f), Vector2.zero, new Vector2(0f, 10f));
            pauseGoldBar.AddComponent<Image>().sprite = goldBarSprite;

            // Main Pause Buttons Panel (strictly ordered top to bottom: Resume, Settings, Exit)
            pauseMainPanel = CreateRect("PauseMainPanel", cardInner.transform, new Vector2(0.08f, 0.05f), new Vector2(0.92f, 0.77f), Vector2.zero, Vector2.zero);
            VerticalLayoutGroup mainLayout = pauseMainPanel.AddComponent<VerticalLayoutGroup>();
            mainLayout.spacing = 16f;
            mainLayout.padding = new RectOffset(8, 8, 12, 8);
            mainLayout.childControlWidth = true;
            mainLayout.childControlHeight = true;
            mainLayout.childForceExpandWidth = true;
            mainLayout.childForceExpandHeight = false;

            CreateGildedCtaButton(pauseMainPanel.transform, theme.resumeButtonLabel, 60f, ResumeGameplay);
            CreateJoustButton(pauseMainPanel.transform, theme.settingsButtonLabel, 60f, () => SetPauseSettingsVisible(true));
            CreateJoustButton(pauseMainPanel.transform, theme.exitButtonLabel, 60f, OnExitToStartScreenClicked);

            // Compact Save Expedition button (shown whenever an active save slot is loaded)
            Button saveBtn = CreateJoustButton(pauseMainPanel.transform, theme.saveGameButtonLabel, 50f, OnPauseSaveClicked);
            pauseSaveButtonObj = saveBtn.gameObject;
            pauseSaveButtonText = saveBtn.GetComponentInChildren<Text>();
            pauseSaveButtonObj.SetActive(false);

            // Optional active Steam Camp Code + Invite strip at bottom of pause menu
            pauseCodeSection = CreateLayoutBox("PauseCodeSection", pauseMainPanel.transform, 74f, new Color(0.20f, 0.13f, 0.08f, 0.85f));
            AddGoldOutline(pauseCodeSection, GoldDark, 1.5f);
            pauseCodeValueText = CreateText("PauseCodeText", pauseCodeSection.transform, "CAMP CODE: ------", 20, FontStyle.Bold, GoldBright, TextAnchor.MiddleLeft);
            SetAnchors(pauseCodeValueText.rectTransform, new Vector2(0f, 0f), new Vector2(0.48f, 1f), new Vector2(12f, 0f), Vector2.zero);

            GameObject copyBtnObj = CreateRect("PauseCopyBtn", pauseCodeSection.transform, new Vector2(0.49f, 0.18f), new Vector2(0.73f, 0.82f), Vector2.zero, Vector2.zero);
            copyBtnObj.AddComponent<Image>().color = CrimsonNormal;
            Button copyBtn = copyBtnObj.AddComponent<Button>();
            pauseCopyBtnText = CreateText("CopyLabel", copyBtnObj.transform, "COPY", 16, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(pauseCopyBtnText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            copyBtn.onClick.AddListener(() =>
            {
                if (connectionManager != null && !string.IsNullOrEmpty(connectionManager.ActiveJoinCode))
                {
                    GUIUtility.systemCopyBuffer = connectionManager.ActiveJoinCode;
                    pauseCopyBtnText.text = "COPIED!";
                }
            });

            GameObject inviteBtnObj = CreateRect("PauseInviteBtn", pauseCodeSection.transform, new Vector2(0.75f, 0.18f), new Vector2(0.97f, 0.82f), Vector2.zero, Vector2.zero);
            inviteBtnObj.AddComponent<Image>().color = GoldBright;
            Button inviteBtn = inviteBtnObj.AddComponent<Button>();
            Text inviteBtnText = CreateText("InviteLabel", inviteBtnObj.transform, "INVITE", 16, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleCenter);
            SetAnchors(inviteBtnText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            inviteBtn.onClick.AddListener(() => connectionManager?.OpenInviteOverlay());
            pauseCodeSection.SetActive(false);

            // Pause Settings Panel (Parchment card inside Pause Menu)
            pauseSettingsPanel = CreateRect("PauseSettingsPanel", cardInner.transform, new Vector2(0.05f, 0.04f), new Vector2(0.95f, 0.79f), Vector2.zero, Vector2.zero);
            pauseSettingsPanel.AddComponent<Image>().color = ParchmentBg;
            AddGoldOutline(pauseSettingsPanel, GoldMid, 2f);

            VerticalLayoutGroup settingsLayout = pauseSettingsPanel.AddComponent<VerticalLayoutGroup>();
            settingsLayout.spacing = 6f;
            settingsLayout.padding = new RectOffset(22, 22, 10, 10);
            settingsLayout.childControlWidth = true;
            settingsLayout.childControlHeight = true;
            settingsLayout.childForceExpandWidth = true;
            settingsLayout.childForceExpandHeight = false;

            CreateCardHeader(pauseSettingsPanel.transform, "SETTINGS");
            CreateSliderRow(pauseSettingsPanel.transform, "Mouse Sensitivity", GameSettings.MinSensitivity, GameSettings.MaxSensitivity, GameSettings.Sensitivity,
                OnSensitivitySliderChanged, out pauseSensSlider, out pauseSensValueText);
            CreateSliderRow(pauseSettingsPanel.transform, "Master Audio Volume", 0f, 1f, GameSettings.MasterVolume,
                OnVolumeSliderChanged, out pauseVolSlider, out pauseVolValueText);
            CreateSliderRow(pauseSettingsPanel.transform, "Brightness (Exposure)", GameSettings.MinBrightness, GameSettings.MaxBrightness, GameSettings.Brightness,
                OnBrightnessSliderChanged, out pauseBrightnessSlider, out pauseBrightnessValueText);
            CreateSliderRow(pauseSettingsPanel.transform, "Bloom Intensity", GameSettings.MinBloom, GameSettings.MaxBloom, GameSettings.BloomIntensity,
                OnBloomSliderChanged, out pauseBloomSlider, out pauseBloomValueText);
            CreateFpsSelectorRow(pauseSettingsPanel.transform, out pauseFpsButtonBgs, out pauseFpsValueText);
            CreateVSyncToggleRow(pauseSettingsPanel.transform, out pauseVSyncOnBg, out pauseVSyncOffBg);
            CreateMonitorSelectorRow(pauseSettingsPanel.transform, out pauseMonitorButtonBgs, out pauseMonitorButtonValues);
            CreateGildedCtaButton(pauseSettingsPanel.transform, "BACK", 40f, () => SetPauseSettingsVisible(false));

            pauseSettingsPanel.SetActive(false);
            pauseMenuRoot.SetActive(false);
        }

        private void BuildInGameCodeBadge(Transform parent)
        {
            // Positioned to the left of the top-right FPS/ms badge (10px gap) so they never overlap
            inGameCodeBadge = CreateRect("InGameCodeBadge", parent, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-514f, -64f), new Vector2(-212f, -18f));
            inGameCodeBadge.AddComponent<Image>().color = DeepUmber;
            AddGoldOutline(inGameCodeBadge, GoldMid, 1.5f);

            inGameCodeText = CreateText("BadgeText", inGameCodeBadge.transform, "CAMP CODE: ------", 18, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(inGameCodeText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            inGameCodeBadge.SetActive(false);
        }

        private void BuildFpsBadge(Transform parent)
        {
            fpsBadge = CreateRect("FpsBadge", parent, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-202f, -64f), new Vector2(-18f, -18f));
            Image bg = fpsBadge.AddComponent<Image>();
            bg.color = DeepUmber;
            bg.raycastTarget = false;
            AddGoldOutline(fpsBadge, GoldMid, 1.5f);

            fpsText = CreateText("FpsText", fpsBadge.transform, "-- FPS | --ms", 17, FontStyle.Bold, FpsGoodColor, TextAnchor.MiddleCenter);
            fpsText.raycastTarget = false;
            SetAnchors(fpsText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        #endregion

        #region uGUI Builder Helpers

        private GameObject CreatePaddedPanel(string name, Transform parent)
        {
            GameObject obj = CreateRect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            VerticalLayoutGroup layout = obj.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 14f;
            layout.padding = new RectOffset(28, 28, 20, 20);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return obj;
        }

        private void CreateCardHeader(Transform parent, string text)
        {
            Text header = CreateText("Header", parent, text, 26, FontStyle.Bold, ParchmentAccent, TextAnchor.MiddleLeft);
            header.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;

            GameObject rule = CreateLayoutBox("Rule", parent, 2f, GoldMid);
            rule.GetComponent<LayoutElement>().minHeight = 2f;
        }

        private void CreateCardBody(Transform parent, string text)
        {
            Text body = CreateText("Body", parent, text, 20, FontStyle.Normal, ParchmentInk, TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.verticalOverflow = VerticalWrapMode.Truncate;
            body.gameObject.AddComponent<LayoutElement>().preferredHeight = 76f;
        }

        private Button CreateJoustButton(Transform parent, string label, float height, UnityEngine.Events.UnityAction onClick)
        {
            GameObject obj = CreateLayoutBox(label, parent, height, DeepUmber);
            if (theme.customButtonSprite != null) obj.GetComponent<Image>().sprite = theme.customButtonSprite;
            AddGoldOutline(obj, GoldMid, 2f);

            Button btn = obj.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.22f, 0.92f, 0.85f, 1f);
            cb.pressedColor = new Color(0.85f, 0.72f, 0.65f, 1f);
            btn.colors = cb;
            btn.onClick.AddListener(onClick);

            Text txt = CreateText("Label", obj.transform, label, 22, FontStyle.Bold, GoldBright, TextAnchor.MiddleLeft);
            SetAnchors(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(22f, 0f), new Vector2(-18f, 0f));
            return btn;
        }

        private Button CreateGildedCtaButton(Transform parent, string label, float height, UnityEngine.Events.UnityAction onClick)
        {
            GameObject obj = CreateLayoutBox(label, parent, height, GoldBright);
            if (theme.customButtonSprite != null) obj.GetComponent<Image>().sprite = theme.customButtonSprite;
            AddGoldOutline(obj, GoldDark, 2f);

            Button btn = obj.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.06f, 1.04f, 0.94f, 1f);
            cb.pressedColor = new Color(0.85f, 0.78f, 0.62f, 1f);
            btn.colors = cb;
            btn.onClick.AddListener(onClick);

            Text txt = CreateText("Label", obj.transform, label, 23, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleCenter);
            SetAnchors(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            return btn;
        }

        private void CreateSliderRow(
            Transform parent,
            string title,
            float min,
            float max,
            float initial,
            UnityEngine.Events.UnityAction<float> onChanged,
            out Slider slider,
            out Text valueText)
        {
            GameObject container = new GameObject($"{title}Row", typeof(RectTransform));
            container.transform.SetParent(parent, false);
            container.AddComponent<LayoutElement>().preferredHeight = 50f;

            Text label = CreateText("Label", container.transform, title, 19, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleLeft);
            SetAnchors(label.rectTransform, new Vector2(0f, 0.55f), new Vector2(0.75f, 1f), Vector2.zero, Vector2.zero);

            valueText = CreateText("Value", container.transform, string.Empty, 19, FontStyle.Bold, ParchmentAccent, TextAnchor.MiddleRight);
            SetAnchors(valueText.rectTransform, new Vector2(0.75f, 0.55f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

            GameObject sliderObj = CreateRect("Slider", container.transform, new Vector2(0f, 0.08f), new Vector2(1f, 0.48f), Vector2.zero, Vector2.zero);
            slider = sliderObj.AddComponent<Slider>();

            // Track background
            GameObject bg = CreateRect("Background", sliderObj.transform, new Vector2(0f, 0.30f), new Vector2(1f, 0.70f), Vector2.zero, Vector2.zero);
            bg.AddComponent<Image>().color = new Color(0.32f, 0.20f, 0.10f, 0.6f);

            // Fill area
            GameObject fillArea = CreateRect("FillArea", sliderObj.transform, new Vector2(0f, 0.30f), new Vector2(1f, 0.70f), new Vector2(4f, 0f), new Vector2(-4f, 0f));
            GameObject fill = CreateRect("Fill", fillArea.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            fill.AddComponent<Image>().color = CrimsonHover;

            // Handle slide area
            GameObject handleArea = CreateRect("HandleArea", sliderObj.transform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            GameObject handle = CreateRect("Handle", handleArea.transform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-12f, 0f), new Vector2(12f, 0f));
            Image handleImg = handle.AddComponent<Image>();
            handleImg.color = GoldBright;
            AddGoldOutline(handle, GoldDark, 2f);

            // Assign visual rects BEFORE setting min/max/value so Unity positions the handle & fill immediately
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.handleRect = handle.GetComponent<RectTransform>();
            slider.targetGraphic = handleImg;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(initial);
            slider.onValueChanged.AddListener(onChanged);
        }

        private void CreateFpsSelectorRow(Transform parent, out Image[] buttonBgs, out Text valueText)
        {
            GameObject container = new GameObject("FpsLimitRow", typeof(RectTransform));
            container.transform.SetParent(parent, false);
            container.AddComponent<LayoutElement>().preferredHeight = 66f;

            Text label = CreateText("Label", container.transform, "FPS Limit", 21, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleLeft);
            SetAnchors(label.rectTransform, new Vector2(0f, 0.56f), new Vector2(0.65f, 1f), Vector2.zero, Vector2.zero);

            valueText = CreateText("Value", container.transform, GameSettings.FormatFpsLabel(GameSettings.TargetFps), 21, FontStyle.Bold, ParchmentAccent, TextAnchor.MiddleRight);
            SetAnchors(valueText.rectTransform, new Vector2(0.65f, 0.56f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

            GameObject rowObj = CreateRect("ButtonsRow", container.transform, new Vector2(0f, 0f), new Vector2(1f, 0.52f), Vector2.zero, Vector2.zero);
            HorizontalLayoutGroup hLayout = rowObj.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 8f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = true;

            int[] presets = GameSettings.FpsPresets;
            buttonBgs = new Image[presets.Length];

            for (int i = 0; i < presets.Length; i++)
            {
                int preset = presets[i];
                string btnLabel = preset <= 0 ? "MAX" : preset.ToString();

                GameObject btnObj = new GameObject($"FpsBtn_{btnLabel}", typeof(RectTransform));
                btnObj.transform.SetParent(rowObj.transform, false);
                Image bg = btnObj.AddComponent<Image>();
                bg.color = preset == GameSettings.TargetFps ? CrimsonNormal : DeepUmber;
                AddGoldOutline(btnObj, GoldMid, 1.5f);
                buttonBgs[i] = bg;

                Button btn = btnObj.AddComponent<Button>();
                ColorBlock cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.18f, 0.94f, 0.86f, 1f);
                cb.pressedColor = new Color(0.85f, 0.72f, 0.65f, 1f);
                btn.colors = cb;
                btn.onClick.AddListener(() => OnTargetFpsSelected(preset));

                Text txt = CreateText("Label", btnObj.transform, btnLabel, 18, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
                SetAnchors(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            }
        }

        private void CreateVSyncToggleRow(Transform parent, out Image onBg, out Image offBg)
        {
            GameObject container = new GameObject("VSyncRow", typeof(RectTransform));
            container.transform.SetParent(parent, false);
            container.AddComponent<LayoutElement>().preferredHeight = 46f;

            Text label = CreateText("Label", container.transform, "VSync (Smooth Frame Pacing)", 19, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleLeft);
            SetAnchors(label.rectTransform, new Vector2(0f, 0f), new Vector2(0.62f, 1f), Vector2.zero, Vector2.zero);

            GameObject rowObj = CreateRect("ToggleButtons", container.transform, new Vector2(0.64f, 0.08f), new Vector2(1f, 0.92f), Vector2.zero, Vector2.zero);
            HorizontalLayoutGroup hLayout = rowObj.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 8f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = true;

            onBg = CreateToggleOptionButton(rowObj.transform, "ON", GameSettings.VSyncEnabled, () => OnVSyncSelected(true));
            offBg = CreateToggleOptionButton(rowObj.transform, "OFF", !GameSettings.VSyncEnabled, () => OnVSyncSelected(false));
        }

        private void CreateMonitorSelectorRow(Transform parent, out Image[] buttonBgs, out int[] buttonValues)
        {
            GameObject container = new GameObject("MonitorRow", typeof(RectTransform));
            container.transform.SetParent(parent, false);
            container.AddComponent<LayoutElement>().preferredHeight = 44f;

            Text label = CreateText("Label", container.transform, "Display Monitor", 19, FontStyle.Bold, ParchmentInk, TextAnchor.MiddleLeft);
            SetAnchors(label.rectTransform, new Vector2(0f, 0f), new Vector2(0.45f, 1f), Vector2.zero, Vector2.zero);

            GameObject rowObj = CreateRect("MonitorButtons", container.transform, new Vector2(0.47f, 0.08f), new Vector2(1f, 0.92f), Vector2.zero, Vector2.zero);
            HorizontalLayoutGroup hLayout = rowObj.AddComponent<HorizontalLayoutGroup>();
            hLayout.spacing = 6f;
            hLayout.childControlWidth = true;
            hLayout.childControlHeight = true;
            hLayout.childForceExpandWidth = true;
            hLayout.childForceExpandHeight = true;

            int displayCount = Mathf.Clamp(GameSettings.GetDisplayCount(), 1, 3);
            int totalButtons = 1 + displayCount; // MAIN + 1..N
            buttonBgs = new Image[totalButtons];
            buttonValues = new int[totalButtons];

            buttonValues[0] = -1;
            buttonBgs[0] = CreateToggleOptionButton(rowObj.transform, "MAIN", GameSettings.SelectedMonitorIndex == -1, () => OnMonitorSelected(-1));

            for (int i = 0; i < displayCount; i++)
            {
                int monitorIdx = i;
                buttonValues[i + 1] = monitorIdx;
                buttonBgs[i + 1] = CreateToggleOptionButton(
                    rowObj.transform,
                    (i + 1).ToString(),
                    GameSettings.SelectedMonitorIndex == monitorIdx,
                    () => OnMonitorSelected(monitorIdx)
                );
            }
        }

        private Image CreateToggleOptionButton(Transform parent, string label, bool active, UnityEngine.Events.UnityAction onClick)
        {
            GameObject btnObj = new GameObject($"ToggleBtn_{label}", typeof(RectTransform));
            btnObj.transform.SetParent(parent, false);
            Image bg = btnObj.AddComponent<Image>();
            bg.color = active ? CrimsonNormal : DeepUmber;
            AddGoldOutline(btnObj, GoldMid, 1.5f);

            Button btn = btnObj.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.18f, 0.94f, 0.86f, 1f);
            cb.pressedColor = new Color(0.85f, 0.72f, 0.65f, 1f);
            btn.colors = cb;
            btn.onClick.AddListener(onClick);

            Text txt = CreateText("Label", btnObj.transform, label, 17, FontStyle.Bold, GoldBright, TextAnchor.MiddleCenter);
            SetAnchors(txt.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            return bg;
        }

        private GameObject CreateLayoutBox(string name, Transform parent, float preferredHeight, Color color)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            obj.transform.SetParent(parent, false);
            obj.AddComponent<Image>().color = color;
            LayoutElement le = obj.AddComponent<LayoutElement>();
            le.preferredHeight = preferredHeight;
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

        private static void AddGoldOutline(GameObject obj, Color color, float thickness)
        {
            Outline outline = obj.AddComponent<Outline>();
            outline.effectColor = color;
            outline.effectDistance = new Vector2(thickness, -thickness);
        }

        #endregion
    }
}
