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
            if (inventory == null)
                return;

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

            float panelHeight = 92f + cachedVisibleCount * 20f;
            Rect panelRect = new Rect(16f, 16f, 250f, panelHeight);

            GUI.Box(panelRect, GUIContent.none, panelStyle);
            bool flashing = goldFlashTimer > 0f;
            GUI.Label(new Rect(28f, 24f, 160f, 22f), cachedGoldText, flashing ? goldFlashStyle : titleStyle);
            if (flashing && !string.IsNullOrEmpty(cachedGoldDeltaText))
            {
                GUI.Label(new Rect(186f, 24f, 68f, 22f), cachedGoldDeltaText, goldFlashStyle);
            }
            GUI.Label(new Rect(28f, 46f, 226f, 22f), cachedHeaderText, titleStyle);
            GUI.Label(new Rect(28f, 68f, 226f, 20f), cachedCountsText, bodyStyle);

            for (int i = 0; i < cachedVisibleCount; i++)
            {
                GUI.Label(new Rect(28f, 94f + i * 20f, 226f, 18f), cachedItemLines[i], bodyStyle);
            }
        }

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
                fontSize = 13,
                normal = { textColor = new Color(0.92f, 0.92f, 0.92f, 1f) }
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
