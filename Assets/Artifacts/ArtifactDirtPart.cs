using Archeology.Mining;
using UnityEngine;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Individual dirty crust clump attached to a <see cref="CollectibleArtifact"/>.
    /// Implements <see cref="IMineable"/> so it can be chipped/cleaned off when the
    /// artifact is placed on a <see cref="CleaningStation"/>.
    /// </summary>
    public class ArtifactDirtPart : MonoBehaviour, IMineable
    {
        [SerializeField, Min(1f)] private float durability = 36f;

        public int PartIndex { get; private set; }
        public bool IsCleaned { get; private set; }
        public int RequiredToolTier => 0;

        private CollectibleArtifact parentArtifact;
        private float currentDurability;
        private Vector3 originalScale;
        private Collider partCollider;

        public void Initialize(CollectibleArtifact owner, int index)
        {
            parentArtifact = owner;
            PartIndex = index;
            currentDurability = durability;
            originalScale = transform.localScale;
            partCollider = GetComponent<Collider>();
            SetCleaned(false);
        }

        public void SetCleanableColliderActive(bool active)
        {
            if (partCollider == null)
                partCollider = GetComponent<Collider>();

            if (partCollider != null)
            {
                partCollider.enabled = active && !IsCleaned;
            }
        }

        public void SetCleaned(bool cleaned)
        {
            IsCleaned = cleaned;
            gameObject.SetActive(!cleaned);

            if (!cleaned)
            {
                currentDurability = durability;
                if (originalScale.sqrMagnitude > 0f)
                {
                    transform.localScale = originalScale;
                }
            }
        }

        public bool CanBeMined(int toolTier)
        {
            return !IsCleaned && parentArtifact != null && parentArtifact.IsOnCleaningStation;
        }

        public void Mine(MiningHitInfo hitInfo)
        {
            if (!CanBeMined(hitInfo.ToolTier))
                return;

            currentDurability -= Mathf.Max(1f, hitInfo.Damage);

            if (currentDurability <= 0f)
            {
                SetCleaned(true);
                parentArtifact.NotifyDirtPartCleaned(PartIndex, hitInfo.HitPoint, hitInfo.HitNormal);
            }
            else
            {
                // Visually shrink partially cleaned dirt crust
                float ratio = Mathf.Clamp01(currentDurability / durability);
                transform.localScale = originalScale * Mathf.Lerp(0.45f, 1f, ratio);
                parentArtifact.NotifyDirtPartChipped(hitInfo.HitPoint, hitInfo.HitNormal);
            }
        }
    }
}
