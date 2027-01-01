using Archeology.Debugging;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Minimal runtime HUD displaying a center crosshair, look-at interaction prompts,
    /// and the player's artifact inventory (dirty vs. clean counts and item list).
    /// Caches formatted inventory strings to avoid per-frame GC allocations in OnGUI.
    /// </summary>
    public class ArchaeologyHUD : MonoBehaviour
    {
        private const int MaxVisibleItems = 6;

        [SerializeField] private PlayerInventory inventory;
        [SerializeField] private PlayerInteraction interaction;

        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle goldFlashStyle;
        private GUIStyle bodyStyle;
        private GUIStyle promptStyle;
        private Texture2D darkBgTexture;
        private Texture2D crosshairTexture;

        // Cached HUD strings (rebuilt only when inventory or gold changes)
        private string cachedHeaderText = "INVENTORY (0/0)";
        private string cachedCountsText = "Dirty: 0    |    Clean: 0";
        private string cachedGoldText = "GOLD: 120";
        private string cachedGoldDeltaText = string.Empty;
        private int lastKnownGold = -1;
        private float goldFlashTimer;
        private readonly string[] cachedItemLines = new string[MaxVisibleItems];
        private int cachedVisibleCount;
        private bool inventoryCacheDirty = true;

        private string lastPromptText = string.Empty;
        private readonly GUIContent promptContent = new GUIContent();

        private void Awake()
        {
            if (inventory == null)
                inventory = GetComponent<PlayerInventory>();

            if (interaction == null)
                interaction = GetComponent<PlayerInteraction>();
        }

        private void OnEnable()
        {
            if (inventory != null)
                inventory.InventoryChanged += MarkInventoryDirty;
            inventoryCacheDirty = true;
        }

        private void OnDisable()
        {
            if (inventory != null)
                inventory.InventoryChanged -= MarkInventoryDirty;
        }

        private void OnDestroy()
        {
            if (darkBgTexture != null) Destroy(darkBgTexture);
            if (crosshairTexture != null) Destroy(crosshairTexture);
        }

        private void MarkInventoryDirty()
        {
            inventoryCacheDirty = true;
        }

        private void RefreshInventoryCacheIfNeeded()
        {
            if (!inventoryCacheDirty || inventory == null)
                return;

            inventoryCacheDirty = false;
            cachedHeaderText = $"INVENTORY ({inventory.Count}/{inventory.MaxCapacity})";
            cachedCountsText = $"Dirty: {inventory.DirtyCount}    |    Clean: {inventory.CleanCount}";
            cachedVisibleCount = Mathf.Min(inventory.Count, MaxVisibleItems);

            for (int i = 0; i < cachedVisibleCount; i++)
            {
                InventoryItem item = inventory.Items[i];
                string status = item.IsClean
                    ? "CLEAN"
                    : $"Dirty ({item.RemainingDirtCount}/{item.TotalDirtCount})";

                cachedItemLines[i] = $"• {item.DisplayName} — {status}";
            }
        }

        private void OnGUI()
        {
            EnsureStyles();

            bool modalOpen = ShopUI.IsAnyShopOpen ||
                             CustomizationUI.IsOpen ||
                             ArtifactPickerUI.IsOpen ||
                             InventoryUI.IsOpen ||
                             CheatMenu.IsOpen;

            if (!modalOpen && (interaction == null || !interaction.IsInCleaningMode))
            {
                DrawCrosshair();
            }

            if (!modalOpen)
            {
                DrawInventoryPanel();
                DrawInteractionPrompt();
            }
        }

        private void DrawCrosshair()
        {
            const float size = 6f;
            Rect rect = new Rect((Screen.width - size) * 0.5f, (Screen.height - size) * 0.5f, size, size);
            GUI.DrawTexture(rect, crosshairTexture);
        }

        private void DrawInventoryPanel()
        {
            RefreshInventoryCacheIfNeeded();

            EconomyManager econ = EconomyManager.Instance;
            int gold = econ != null ? econ.Gold : 0;
            if (gold != lastKnownGold)
            {
                if (lastKnownGold >= 0 && gold > lastKnownGold)
                {
                    cachedGoldDeltaText = $"+{gold - lastKnownGold}";
                    goldFlashTimer = 0.75f;
                }
                lastKnownGold = gold;
                cachedGoldText = $"GOLD: {gold}";
            }

            if (goldFlashTimer > 0f && Event.current.type == EventType.Repaint)
            {
                goldFlashTimer = Mathf.Max(0f, goldFlashTimer - Time.unscaledDeltaTime);
            }

            // Unified Top-Left Health, Oxygen, Headlamp & Gold Card (278 x 166)
            const float x = 16f;
            const float y = 16f;
            const float w = 278f;
            const float h = 166f;

            // Gilded outer border + dark umber card fill
            DrawSolidRect(new Rect(x - 2f, y - 2f, w + 4f, h + 4f), new Color(0.83f, 0.65f, 0.27f, 0.95f));
            DrawSolidRect(new Rect(x, y, w, h), new Color(0.10f, 0.07f, 0.05f, 0.90f));

            // 1. HEALTH BAR
            Archeology.Player.HealthSystem health = Archeology.Player.HealthSystem.Instance;
            float hpCur = health != null ? health.CurrentHealth : 100f;
            float hpMax = health != null ? health.MaxHealth : 100f;
            float hpNorm = health != null ? health.Normalized : 1f;
            DrawVitalBar(x + 12f, y + 10f, w - 24f, "HEALTH", $"{Mathf.RoundToInt(hpCur)} / {Mathf.RoundToInt(hpMax)}", hpNorm, new Color(0.84f, 0.19f, 0.18f, 1f));

            // 2. OXYGEN (O2) BAR + DEPTH INDICATOR
            Archeology.Player.OxygenAndHeadlampSystem oxy = Archeology.Player.OxygenAndHeadlampSystem.Instance;
            float o2Cur = oxy != null ? oxy.CurrentOxygen : 100f;
            float o2Max = oxy != null ? oxy.MaxOxygen : 100f;
            float o2Norm = oxy != null ? oxy.OxygenNormalized : 1f;
            int depthM = oxy != null ? Mathf.RoundToInt(oxy.CurrentDepthMeters) : 0;
            string o2Label = depthM >= 5 ? $"OXYGEN  ({depthM}m)" : "OXYGEN";
            Color o2Col = o2Norm < 0.25f
                ? Color.Lerp(new Color(0.92f, 0.20f, 0.18f, 1f), new Color(0.28f, 0.82f, 0.98f, 1f), Mathf.PingPong(Time.time * 5f, 1f))
                : new Color(0.24f, 0.78f, 0.96f, 1f);
            DrawVitalBar(x + 12f, y + 48f, w - 24f, o2Label, $"{Mathf.RoundToInt(o2Cur)} / {Mathf.RoundToInt(o2Max)}", o2Norm, o2Col);

            // 3. HEADLAMP BATTERY ([L]) BAR
            float batCur = oxy != null ? oxy.CurrentBattery : 100f;
            float batMax = oxy != null ? oxy.MaxBattery : 100f;
            float batNorm = oxy != null ? oxy.BatteryNormalized : 1f;
            bool lampOn = oxy == null || oxy.IsLampOn;
            string lampLabel = lampOn ? "LAMP [F] ON" : "LAMP [F] OFF";
            Color lampCol = lampOn
                ? new Color(0.98f, 0.78f, 0.22f, 1f)
                : new Color(0.45f, 0.40f, 0.30f, 1f);
            DrawVitalBar(x + 12f, y + 86f, w - 24f, lampLabel, $"{Mathf.RoundToInt(batCur)} / {Mathf.RoundToInt(batMax)}", batNorm, lampCol);

            // Thin gold divider
            DrawSolidRect(new Rect(x + 12f, y + 128f, w - 24f, 1f), new Color(0.83f, 0.65f, 0.27f, 0.40f));

            // 4. GOLD & COMPACT [I] SATCHEL BADGE UNDERNEATH THE BARS
            bool flashing = goldFlashTimer > 0f;
            GUI.Label(new Rect(x + 12f, y + 135f, 145f, 24f), cachedGoldText, flashing ? goldFlashStyle : titleStyle);
            if (flashing && !string.IsNullOrEmpty(cachedGoldDeltaText))
            {
                GUI.Label(new Rect(x + 116f, y + 135f, 60f, 24f), cachedGoldDeltaText, goldFlashStyle);
            }

            if (inventory != null)
            {
                string satchelBadge = $"[I] {inventory.Count}/{inventory.MaxCapacity}";
                Rect badgeRect = new Rect(x + w - 92f, y + 135f, 80f, 22f);
                DrawSolidRect(badgeRect, new Color(0.83f, 0.65f, 0.27f, 0.20f));
                GUI.Label(badgeRect, satchelBadge, promptStyle);
            }
        }

        private void DrawVitalBar(float x, float y, float width, string label, string readout, float fill01, Color fillColor)
        {
            GUI.Label(new Rect(x, y, width * 0.55f, 16f), label, bodyStyle);

            Color prev = GUI.color;
            GUI.color = new Color(0.96f, 0.90f, 0.76f, 1f);
            GUI.Label(new Rect(x + width * 0.45f, y, width * 0.55f, 16f), readout, rightAlignStyle);
            GUI.color = prev;

            Rect trackRect = new Rect(x, y + 18f, width, 14f);
            DrawSolidRect(new Rect(trackRect.x - 1f, trackRect.y - 1f, trackRect.width + 2f, trackRect.height + 2f), new Color(0.55f, 0.42f, 0.18f, 0.9f));
            DrawSolidRect(trackRect, new Color(0.06f, 0.04f, 0.03f, 0.95f));

            float fillW = Mathf.Clamp01(fill01) * (trackRect.width - 2f);
            if (fillW > 0.5f)
            {
                DrawSolidRect(new Rect(trackRect.x + 1f, trackRect.y + 1f, fillW, trackRect.height - 2f), fillColor);
            }
        }

        private void DrawSolidRect(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, crosshairTexture);
            GUI.color = prev;
        }

        private GUIStyle rightAlignStyle;

        private void DrawInteractionPrompt()
        {
            if (interaction == null)
                return;

            string current = interaction.CurrentPrompt;
            if (string.IsNullOrEmpty(current))
                return;

            if (current != lastPromptText)
            {
                lastPromptText = current;
                promptContent.text = current;
            }

            Vector2 size = promptStyle.CalcSize(promptContent);
            float width = Mathf.Max(220f, size.x + 28f);
            float height = size.y + 14f;

            bool cleaningMode = interaction.IsInCleaningMode;
            float yPos = cleaningMode
                ? Screen.height - height - 28f
                : Screen.height * 0.5f + 28f;

            Rect rect = new Rect(
                (Screen.width - width) * 0.5f,
                yPos,
                width,
                height
            );

            GUI.Box(rect, promptContent, promptStyle);
        }

        private void EnsureStyles()
        {
            if (panelStyle != null)
                return;

            darkBgTexture = MakeSolidTexture(new Color(0.08f, 0.09f, 0.11f, 0.78f));
            crosshairTexture = MakeSolidTexture(new Color(1f, 1f, 1f, 0.85f));

            panelStyle = new GUIStyle(GUI.skin.box)
            {
                normal = { background = darkBgTexture }
            };

            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.95f, 0.86f, 0.62f, 1f) }
            };

            goldFlashStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.94f, 0.35f, 1f) }
            };

            bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.95f, 0.90f, 0.78f, 1f) }
            };

            rightAlignStyle = new GUIStyle(bodyStyle)
            {
                alignment = TextAnchor.MiddleRight
            };

            promptStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                normal =
                {
                    background = darkBgTexture,
                    textColor = Color.white
                }
            };
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }
    }
}
