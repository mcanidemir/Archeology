using System;
using System.Collections.Generic;
using UnityEngine;

namespace Archeology.Shop
{
    public enum ShopType
    {
        PlayerUpgrades = 0, // Red Stall
        MuseumUpgrades = 1, // Blue Stall
        ToolUpgrades = 2,   // Yellow Stall
        DigPermits = 3      // Green Stall
    }

    public enum UpgradeEffectType
    {
        PlayerMoveSpeed,
        PlayerJumpForce,
        InventoryCapacity,
        MuseumTicketMultiplier,
        PassiveMuseumIncome,
        CleanRewardBonus,
        DigRadius,
        DigStrength,
        BrushSpeed,
        RefillDigSite,
        RelicDensity,
        ShovelSwingSpeed,
        RelicCompassArrow,
        ConsumableTNT,
        ConsumableCaveFlare,
        ConsumableEspresso,
        ClimbingRope,
        PlayerOxygenTank,
        ToolHeadlampBattery
    }

    [Serializable]
    public class ShopUpgradeItem
    {
        public string id;
        public string displayName;
        [TextArea(1, 3)] public string description;
        public UpgradeEffectType effectType;
        public int baseCost = 50;
        public float costMultiplier = 1.55f;
        [Tooltip("0 = Repeatable one-shot action (e.g. Refill Dig Site).")]
        public int maxLevel = 5;
        public float valuePerLevel = 1f;

        public bool IsRepeatable => maxLevel <= 0;

        public int GetCostForLevel(int currentLevel)
        {
            if (IsRepeatable)
                return Mathf.Max(1, baseCost);

            return Mathf.RoundToInt(baseCost * Mathf.Pow(Mathf.Max(1f, costMultiplier), currentLevel));
        }
    }

    /// <summary>
    /// Inspector-editable catalog of upgrades for any Market Stall.
    /// Create via Assets > Create > Archeology > Shop Catalog Config to customize items, prices, and descriptions.
    /// </summary>
    [CreateAssetMenu(fileName = "ShopCatalog", menuName = "Archeology/Shop Catalog Config")]
    public class ShopCatalogConfig : ScriptableObject
    {
        public ShopType shopType = ShopType.PlayerUpgrades;
        public string shopTitle = "PLAYER UPGRADES";
        public string shopSubtitle = "Enhance your explorer's speed, agility, and satchel.";
        public Color accentColor = new Color(0.64f, 0.20f, 0.16f, 1f);
        public List<ShopUpgradeItem> upgrades = new List<ShopUpgradeItem>();

        public static List<ShopUpgradeItem> CreateDefaultUpgrades(ShopType type)
        {
            switch (type)
            {
                case ShopType.PlayerUpgrades:
                    return new List<ShopUpgradeItem>
                    {
                        new ShopUpgradeItem
                        {
                            id = "player_speed",
                            displayName = "Swift Explorer Boots",
                            description = "Increase walking & strafing speed by +1.2 m/s per level.",
                            effectType = UpgradeEffectType.PlayerMoveSpeed,
                            baseCost = 40,
                            costMultiplier = 1.55f,
                            maxLevel = 5,
                            valuePerLevel = 1.2f
                        },
                        new ShopUpgradeItem
                        {
                            id = "player_jump",
                            displayName = "Spring-Sole Laces",
                            description = "Boost jump height (+0.75 jump power per level) for climbing deep dig pits.",
                            effectType = UpgradeEffectType.PlayerJumpForce,
                            baseCost = 45,
                            costMultiplier = 1.55f,
                            maxLevel = 4,
                            valuePerLevel = 0.75f
                        },
                        new ShopUpgradeItem
                        {
                            id = "player_satchel",
                            displayName = "Expanded Relic Satchel",
                            description = "Carry +6 more artifacts in your inventory per level.",
                            effectType = UpgradeEffectType.InventoryCapacity,
                            baseCost = 55,
                            costMultiplier = 1.6f,
                            maxLevel = 5,
                            valuePerLevel = 6f
                        },
                        new ShopUpgradeItem
                        {
                            id = "player_oxygen_tank",
                            displayName = "Deep-Dive Oxygen Tank",
                            description = "Increase Max Oxygen by +35 per level for deep 80m–100m dinosaur bone expeditions.",
                            effectType = UpgradeEffectType.PlayerOxygenTank,
                            baseCost = 55,
                            costMultiplier = 1.6f,
                            maxLevel = 5,
                            valuePerLevel = 35f
                        },
                        new ShopUpgradeItem
                        {
                            id = "consumable_espresso",
                            displayName = "Expedition Espresso  [Key 5]",
                            description = "Consumable! Press 5 to drink for +40% walk speed & +35% faster digging for 25s.",
                            effectType = UpgradeEffectType.ConsumableEspresso,
                            baseCost = 35,
                            costMultiplier = 1f,
                            maxLevel = 0, // Repeatable consumable!
                            valuePerLevel = 1f
                        }
                    };

                case ShopType.MuseumUpgrades:
                    return new List<ShopUpgradeItem>
                    {
                        new ShopUpgradeItem
                        {
                            id = "museum_tickets",
                            displayName = "Grand Admission Tickets",
                            description = "Increase all Gold earned from cleaning & showcasing by +25% per level.",
                            effectType = UpgradeEffectType.MuseumTicketMultiplier,
                            baseCost = 75,
                            costMultiplier = 1.65f,
                            maxLevel = 5,
                            valuePerLevel = 0.25f
                        },
                        new ShopUpgradeItem
                        {
                            id = "museum_tours",
                            displayName = "Guided Museum Tours",
                            description = "Each showcased pedestal generates +2 extra passive Gold every second.",
                            effectType = UpgradeEffectType.PassiveMuseumIncome,
                            baseCost = 85,
                            costMultiplier = 1.65f,
                            maxLevel = 5,
                            valuePerLevel = 2f
                        },
                        new ShopUpgradeItem
                        {
                            id = "museum_curator",
                            displayName = "Curator's Appraisal Grant",
                            description = "Earn +25 bonus Gold every time you finish cleaning an artifact.",
                            effectType = UpgradeEffectType.CleanRewardBonus,
                            baseCost = 60,
                            costMultiplier = 1.6f,
                            maxLevel = 5,
                            valuePerLevel = 25f
                        }
                    };

                case ShopType.ToolUpgrades:
                    return new List<ShopUpgradeItem>
                    {
                        new ShopUpgradeItem
                        {
                            id = "tool_radius",
                            displayName = "Wider Shovel Blade",
                            description = "Carve a wider excavation radius (+0.22m per level) with every swing.",
                            effectType = UpgradeEffectType.DigRadius,
                            baseCost = 60,
                            costMultiplier = 1.65f,
                            maxLevel = 5,
                            valuePerLevel = 0.22f
                        },
                        new ShopUpgradeItem
                        {
                            id = "tool_strength",
                            displayName = "Tempered Steel Edge",
                            description = "Dig deeper per strike (+0.20 dig strength per level).",
                            effectType = UpgradeEffectType.DigStrength,
                            baseCost = 65,
                            costMultiplier = 1.65f,
                            maxLevel = 5,
                            valuePerLevel = 0.20f
                        },
                        new ShopUpgradeItem
                        {
                            id = "tool_swing",
                            displayName = "Balanced Ash Handle",
                            description = "Swing your shovel faster (-0.06s cooldown per level).",
                            effectType = UpgradeEffectType.ShovelSwingSpeed,
                            baseCost = 55,
                            costMultiplier = 1.6f,
                            maxLevel = 4,
                            valuePerLevel = 0.06f
                        },
                        new ShopUpgradeItem
                        {
                            id = "tool_relic_arrow",
                            displayName = "Relic Radar Tool  [Key 2]",
                            description = "Handheld detector (press 2 to equip, 1 for Shovel). Beeps faster near buried relics. Lv.1: 12m | Lv.2: 25m | Lv.3: Unlimited.",
                            effectType = UpgradeEffectType.RelicCompassArrow,
                            baseCost = 80,
                            costMultiplier = 1.8f,
                            maxLevel = 3,
                            valuePerLevel = 1f
                        },
                        new ShopUpgradeItem
                        {
                            id = "tool_climbing_rope",
                            displayName = "Climbing Rope & Winch  [Key C]",
                            description = "Unlocks the pit safety rope! Hold [C] to reel up from deep shafts. Lv.1: 11m/s | Lv.2: 17m/s | Lv.3: 25m/s.",
                            effectType = UpgradeEffectType.ClimbingRope,
                            baseCost = 90,
                            costMultiplier = 1.85f,
                            maxLevel = 3,
                            valuePerLevel = 1f
                        },
                        new ShopUpgradeItem
                        {
                            id = "tool_headlamp_battery",
                            displayName = "Expedition Headlamp Cell  [Key F]",
                            description = "Increase Flashlight Battery (+35) & beam distance (+6m) per level for dark deep shafts.",
                            effectType = UpgradeEffectType.ToolHeadlampBattery,
                            baseCost = 50,
                            costMultiplier = 1.55f,
                            maxLevel = 5,
                            valuePerLevel = 35f
                        },
                        new ShopUpgradeItem
                        {
                            id = "consumable_tnt",
                            displayName = "TNT Bundle  [Key 3]",
                            description = "Consumable! Press 3 to throw a lit TNT stick that blasts a 3.6m crater without harming buried relics.",
                            effectType = UpgradeEffectType.ConsumableTNT,
                            baseCost = 45,
                            costMultiplier = 1f,
                            maxLevel = 0, // Repeatable consumable!
                            valuePerLevel = 1f
                        },
                        new ShopUpgradeItem
                        {
                            id = "consumable_flare",
                            displayName = "Cave Flare  [Key 4]",
                            description = "Consumable! Press 4 to toss a bright warm flare that lights up deep 32m shafts for 90s.",
                            effectType = UpgradeEffectType.ConsumableCaveFlare,
                            baseCost = 25,
                            costMultiplier = 1f,
                            maxLevel = 0, // Repeatable consumable!
                            valuePerLevel = 1f
                        }
                    };

                case ShopType.DigPermits:
                default:
                    return new List<ShopUpgradeItem>
                    {
                        new ShopUpgradeItem
                        {
                            id = "permit_refill",
                            displayName = "Fresh Soil Delivery",
                            description = "Refill the Courtyard Dig Pit with fresh dirt and bury a brand-new set of relics.",
                            effectType = UpgradeEffectType.RefillDigSite,
                            baseCost = 50,
                            costMultiplier = 1f,
                            maxLevel = 0, // Repeatable!
                            valuePerLevel = 1f
                        },
                        new ShopUpgradeItem
                        {
                            id = "permit_density",
                            displayName = "Rich Relic Veins Permit",
                            description = "Increases buried relic density (+0.35 per 25m³) and immediately buries fresh relics.",
                            effectType = UpgradeEffectType.RelicDensity,
                            baseCost = 90,
                            costMultiplier = 1.75f,
                            maxLevel = 5,
                            valuePerLevel = 0.35f
                        },
                        new ShopUpgradeItem
                        {
                            id = "permit_brush",
                            displayName = "Fine Restoration License",
                            description = "Faster precision brushing at the Cleaning Lab (-0.08s brush cooldown per level).",
                            effectType = UpgradeEffectType.BrushSpeed,
                            baseCost = 50,
                            costMultiplier = 1.55f,
                            maxLevel = 4,
                            valuePerLevel = 0.08f
                        }
                    };
            }
        }
    }
}
