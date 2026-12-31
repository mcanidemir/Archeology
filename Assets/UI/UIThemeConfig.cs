using UnityEngine;

namespace Archeology.UI
{
    /// <summary>
    /// Centralized ScriptableObject holding all UI colors, fonts, optional custom sprites,
    /// and button/title labels for GameMenuUI and SaveSlotUI.
    /// Create via Assets > Create > Archeology > UI Theme Config and swap values in the Inspector.
    /// </summary>
    [CreateAssetMenu(fileName = "DefaultUITheme", menuName = "Archeology/UI Theme Config")]
    public class UIThemeConfig : ScriptableObject
    {
        [Header("Typography & Custom Sprites (Optional)")]
        [Tooltip("Leave empty to use Unity's built-in LegacyRuntime / Georgia font.")]
        public Font customFont;
        [Tooltip("Optional custom background sprite for Start Screen & Save Slot screen.")]
        public Sprite customBackdropSprite;
        [Tooltip("Optional custom sprite for menu buttons.")]
        public Sprite customButtonSprite;
        [Tooltip("Optional custom sprite for parchment content cards.")]
        public Sprite customCardSprite;

        [Header("Color Palette (Sandy Thieves' Joust)")]
        public Color inkBlack = new Color(0.055f, 0.035f, 0.024f, 1f);
        public Color warmSandTop = new Color(0.76f, 0.56f, 0.28f, 1f);
        public Color warmSandBottom = new Color(0.55f, 0.36f, 0.16f, 1f);
        public Color deepUmber = new Color(0.145f, 0.095f, 0.055f, 0.96f);
        public Color parchmentBg = new Color(0.953f, 0.898f, 0.773f, 0.98f);
        public Color parchmentInk = new Color(0.19f, 0.11f, 0.05f, 1f);
        public Color parchmentAccent = new Color(0.54f, 0.18f, 0.11f, 1f);
        public Color goldBright = new Color(0.945f, 0.773f, 0.345f, 1f);
        public Color goldMid = new Color(0.784f, 0.576f, 0.196f, 1f);
        public Color goldDark = new Color(0.451f, 0.298f, 0.086f, 1f);
        public Color crimsonNormal = new Color(0.56f, 0.15f, 0.11f, 1f);
        public Color crimsonHover = new Color(0.72f, 0.20f, 0.14f, 1f);

        [Header("Title & Main Menu Labels")]
        public string gameTitle = "ARCHEOLOGY";
        public string subtitleText = "A SANDY CO-OP EXCAVATION ADVENTURE";
        public string playButtonLabel = "◆   PLAY";
        public string settingsButtonLabel = "◆   SETTINGS";
        public string quitDesktopLabel = "QUIT TO DESKTOP";

        [Header("Play Mode Submenu Labels")]
        public string soloPlayLabel = "◆   SOLO PLAY";
        public string localHostLabel = "◆   LOCAL HOST";
        public string hostLabel = "◆   HOST";
        public string joinServerLabel = "◆   JOIN A SERVER";
        public string backButtonLabel = "←   BACK";

        [Header("Pause Menu Labels")]
        public string pauseTitle = "PAUSED";
        public string resumeButtonLabel = "◆   RESUME";
        public string saveGameButtonLabel = "◆   SAVE GAME";
        public string exitButtonLabel = "◆   EXIT";

        [Header("Save Slot Screen Labels")]
        public string saveScreenTitle = "SELECT EXPEDITION SAVE";
        public string newSlotButtonLabel = "NEW EXPEDITION";
        public string loadSlotButtonLabel = "LOAD EXPEDITION";
        public string deleteSlotButtonLabel = "DELETE";
        public string confirmDeleteLabel = "CONFIRM DELETE?";

        /// <summary>Creates a runtime instance with default values when no theme asset is assigned.</summary>
        public static UIThemeConfig CreateRuntimeDefault()
        {
            return CreateInstance<UIThemeConfig>();
        }
    }
}
