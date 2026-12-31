using System;
using UnityEngine;
using UnityEngine.Events;

namespace Archeology.Mining
{
    /// <summary>
    /// Generic mineable world object (e.g., dirt mound, rock, ore node) with durability,
    /// tier gating, hit-punch feedback, and depletion events.
    /// </summary>
    public class MineableObject : MonoBehaviour, IMineable
    {
        [Header("Durability")]
        [SerializeField, Min(1f)] private float maxHealth = 100f;
        [SerializeField, Min(0)] private int requiredToolTier = 1;
        [SerializeField] private bool destroyOnDepleted = true;

        [Header("Hit Feedback")]
        [SerializeField, Range(0f, 0.3f)] private float hitPunchScale = 0.08f;
        [SerializeField, Min(0.01f)] private float hitPunchDuration = 0.12f;

        [Header("Events")]
        [SerializeField] private UnityEvent<MiningHitInfo> onMined;
        [SerializeField] private UnityEvent onDepleted;

        public float CurrentHealth { get; private set; }
        public float MaxHealth => maxHealth;
        public float NormalizedHealth => maxHealth > 0f ? Mathf.Clamp01(CurrentHealth / maxHealth) : 0f;
        public int RequiredToolTier => requiredToolTier;
        public bool IsDepleted => CurrentHealth <= 0f;

        public event Action<MiningHitInfo> Mined;
        public event Action Depleted;

        private Vector3 baseScale;
        private float punchTimer;

        private void Awake()
        {
            CurrentHealth = maxHealth;
            baseScale = transform.localScale;
        }

        private void Update()
        {
            if (punchTimer <= 0f)
                return;

            punchTimer -= Time.deltaTime;
            float t = Mathf.Clamp01(punchTimer / hitPunchDuration);
            float punch = Mathf.Sin(t * Mathf.PI) * hitPunchScale;
            transform.localScale = baseScale * (1f - punch);

            if (punchTimer <= 0f)
            {
                transform.localScale = baseScale;
            }
        }

        public bool CanBeMined(int toolTier)
        {
            return !IsDepleted && toolTier >= requiredToolTier;
        }

        public void Mine(MiningHitInfo hitInfo)
        {
            if (!CanBeMined(hitInfo.ToolTier))
                return;

            CurrentHealth = Mathf.Max(0f, CurrentHealth - Mathf.Max(0f, hitInfo.Damage));
            TriggerHitPunch();

            Mined?.Invoke(hitInfo);
            onMined?.Invoke(hitInfo);

            if (CurrentHealth <= 0f)
            {
                Depleted?.Invoke();
                onDepleted?.Invoke();

                if (destroyOnDepleted)
                {
                    Destroy(gameObject);
                }
            }
        }

        public void ResetDurability()
        {
            CurrentHealth = maxHealth;
            punchTimer = 0f;
            transform.localScale = baseScale;
        }

        private void TriggerHitPunch()
        {
            if (hitPunchScale <= 0f || hitPunchDuration <= 0f)
                return;

            punchTimer = hitPunchDuration;
        }
    }
}
