using System;
using UnityEngine;

namespace Archeology.Player
{
    /// <summary>
    /// Player Health pool displayed on the Top-Left Vitals HUD above the Stamina bar and Gold counter.
    /// Ready for fall damage, TNT blast damage, or environmental hazards.
    /// </summary>
    public class HealthSystem : MonoBehaviour
    {
        public static HealthSystem Instance { get; private set; }

        [Header("Health Stats")]
        [SerializeField, Min(10f)] private float maxHealth = 100f;

        public float CurrentHealth => currentHealth;
        public float MaxHealth => maxHealth;
        public float Normalized => maxHealth > 0.01f ? Mathf.Clamp01(currentHealth / maxHealth) : 1f;
        public bool IsDead => currentHealth <= 0f;

        public event Action<float, float> HealthChanged;

        private float currentHealth;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoAttach()
        {
            PlayerMovement pm = FindFirstObjectByType<PlayerMovement>();
            if (pm != null && pm.GetComponent<HealthSystem>() == null)
            {
                pm.gameObject.AddComponent<HealthSystem>();
            }
        }

        private void Awake()
        {
            Instance = this;
            currentHealth = maxHealth;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetMaxHealth(float newMax)
        {
            float clamped = Mathf.Max(20f, newMax);
            float delta = clamped - maxHealth;
            maxHealth = clamped;
            if (delta > 0f)
                currentHealth = Mathf.Min(maxHealth, currentHealth + delta);
            else
                currentHealth = Mathf.Min(maxHealth, currentHealth);
            HealthChanged?.Invoke(currentHealth, maxHealth);
        }

        public void TakeDamage(float amount)
        {
            if (amount <= 0f || currentHealth <= 0f)
                return;

            currentHealth = Mathf.Max(0f, currentHealth - amount);
            HealthChanged?.Invoke(currentHealth, maxHealth);
        }

        public void Heal(float amount)
        {
            if (amount <= 0f)
                return;

            currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
            HealthChanged?.Invoke(currentHealth, maxHealth);
        }

        public void RestoreFull()
        {
            currentHealth = maxHealth;
            HealthChanged?.Invoke(currentHealth, maxHealth);
        }
    }
}
