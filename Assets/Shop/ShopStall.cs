using System.Collections.Generic;
using UnityEngine;

namespace Archeology.Shop
{
    /// <summary>
    /// Interactable Market Stall component placed on each of the 4 Courtyard Shops:
    /// Red = Player Upgrades, Blue = Museum Upgrades, Yellow = Tool Upgrades, Green = Dig Permits.
    /// </summary>
    public class ShopStall : MonoBehaviour
    {
        [Header("Shop Identity")]
        [SerializeField] private ShopType shopType = ShopType.PlayerUpgrades;
        [SerializeField] private string shopTitle = "PLAYER UPGRADES";
        [SerializeField] private string shopSubtitle = "Boost speed, jump, and inventory capacity.";
        [SerializeField] private Color bannerColor = new Color(0.64f, 0.20f, 0.16f, 1f);

        [Header("Optional Custom Catalog (Uses Defaults If Empty)")]
        [SerializeField] private ShopCatalogConfig catalogOverride;

        public ShopType ShopType => catalogOverride != null ? catalogOverride.shopType : shopType;
        public string ShopTitle => catalogOverride != null && !string.IsNullOrEmpty(catalogOverride.shopTitle) ? catalogOverride.shopTitle : shopTitle;
        public string ShopSubtitle => catalogOverride != null && !string.IsNullOrEmpty(catalogOverride.shopSubtitle) ? catalogOverride.shopSubtitle : shopSubtitle;
        public Color BannerColor => catalogOverride != null ? catalogOverride.accentColor : bannerColor;

        private List<ShopUpgradeItem> runtimeDefaults;

        public IReadOnlyList<ShopUpgradeItem> GetUpgrades()
        {
            if (catalogOverride != null && catalogOverride.upgrades != null && catalogOverride.upgrades.Count > 0)
                return catalogOverride.upgrades;

            if (runtimeDefaults == null)
                runtimeDefaults = ShopCatalogConfig.CreateDefaultUpgrades(shopType);

            return runtimeDefaults;
        }

        public string GetPromptText()
        {
            return $"[E] Open {ShopTitle}";
        }

        public void OpenShop()
        {
            EconomyManager.EnsureExists();
            ShopUI.EnsureExists().Open(this);
        }

        public void Configure(ShopType type, string title, string subtitle, Color color)
        {
            shopType = type;
            shopTitle = title;
            shopSubtitle = subtitle;
            bannerColor = color;
            runtimeDefaults = null;
        }
    }
}
