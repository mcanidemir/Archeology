using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Immutable payload passed to an <see cref="IMineable"/> target when struck by a mining tool.
    /// </summary>
    public readonly struct MiningHitInfo
    {
        public float Damage { get; }
        public int ToolTier { get; }
        public Vector3 HitPoint { get; }
        public Vector3 HitNormal { get; }
        public GameObject Source { get; }

        public MiningHitInfo(float damage, int toolTier, Vector3 hitPoint, Vector3 hitNormal, GameObject source)
        {
            Damage = damage;
            ToolTier = toolTier;
            HitPoint = hitPoint;
            HitNormal = hitNormal;
            Source = source;
        }
    }

    /// <summary>
    /// Contract for any world object, deposit, or terrain node that can be mined or excavated.
    /// </summary>
    public interface IMineable
    {
        int RequiredToolTier { get; }
        bool CanBeMined(int toolTier);
        void Mine(MiningHitInfo hitInfo);
    }
}
