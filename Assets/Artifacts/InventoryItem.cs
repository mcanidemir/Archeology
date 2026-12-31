using System;
using UnityEngine;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Represents a collected artifact stored in the player's inventory,
    /// preserving its source prefab and per-clump dirt state across collection and cleaning.
    /// </summary>
    [Serializable]
    public class InventoryItem
    {
        public string Id { get; }
        public string DisplayName { get; }
        public ArtifactRarity Rarity { get; }
        public GameObject SourcePrefab { get; }
        public Material ArtifactMaterial { get; }
        public Material DirtMaterial { get; }
        public bool[] DirtPartRemaining { get; private set; }
        public bool HasPaidShowcaseBonus { get; private set; }

        public int TotalDirtCount => DirtPartRemaining != null ? DirtPartRemaining.Length : 0;

        public int RemainingDirtCount
        {
            get
            {
                if (DirtPartRemaining == null)
                    return 0;

                int count = 0;
                for (int i = 0; i < DirtPartRemaining.Length; i++)
                {
                    if (DirtPartRemaining[i])
                        count++;
                }
                return count;
            }
        }

        public bool IsClean => RemainingDirtCount == 0;

        public InventoryItem(
            string displayName,
            GameObject sourcePrefab,
            bool[] dirtPartRemaining,
            Material artifactMaterial = null,
            Material dirtMaterial = null,
            bool hasPaidShowcaseBonus = false,
            ArtifactRarity rarity = ArtifactRarity.Common)
        {
            Id = Guid.NewGuid().ToString("N");
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Artifact" : displayName;
            Rarity = rarity;
            SourcePrefab = sourcePrefab;
            ArtifactMaterial = artifactMaterial;
            DirtMaterial = dirtMaterial;
            DirtPartRemaining = dirtPartRemaining != null ? (bool[])dirtPartRemaining.Clone() : Array.Empty<bool>();
            HasPaidShowcaseBonus = hasPaidShowcaseBonus;
        }

        public void MarkShowcaseBonusPaid()
        {
            HasPaidShowcaseBonus = true;
        }

        public void UpdateDirtState(bool[] dirtPartRemaining)
        {
            DirtPartRemaining = dirtPartRemaining != null ? (bool[])dirtPartRemaining.Clone() : Array.Empty<bool>();
        }
    }
}
