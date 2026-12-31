using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Lightweight damped camera shake applied to <see cref="Transform.localPosition"/> in LateUpdate
    /// so it layers cleanly on top of MoveCamera and PlayerCam without fighting position or rotation.
    /// </summary>
    public class CameraShake : MonoBehaviour
    {
        [Header("Defaults")]
        [SerializeField, Min(0f)] private float defaultIntensity = 0.045f;
        [SerializeField, Min(0.01f)] private float defaultDuration = 0.14f;
        [SerializeField, Min(1f)] private float frequency = 32f;

        private Vector3 restLocalPosition;
        private float remainingDuration;
        private float totalDuration;
        private float currentIntensity;
        private float noiseSeed;

        private void Awake()
        {
            restLocalPosition = transform.localPosition;
            noiseSeed = Random.Range(0f, 100f);
        }

        private void OnDisable()
        {
            remainingDuration = 0f;
            transform.localPosition = restLocalPosition;
        }

        private void LateUpdate()
        {
            if (remainingDuration <= 0f)
                return;

            remainingDuration -= Time.deltaTime;
            if (remainingDuration <= 0f)
            {
                remainingDuration = 0f;
                transform.localPosition = restLocalPosition;
                return;
            }

            float normalized = Mathf.Clamp01(remainingDuration / totalDuration);
            float damper = normalized * normalized;
            float time = Time.time * frequency;

            float offsetX = (Mathf.PerlinNoise(noiseSeed, time) * 2f - 1f) * currentIntensity * damper;
            float offsetY = (Mathf.PerlinNoise(noiseSeed + 17.3f, time) * 2f - 1f) * currentIntensity * damper;

            transform.localPosition = restLocalPosition + new Vector3(offsetX, offsetY, 0f);
        }

        /// <summary>
        /// Triggers a shake using the component's default intensity and duration.
        /// </summary>
        public void Shake()
        {
            Shake(defaultIntensity, defaultDuration);
        }

        /// <summary>
        /// Triggers a damped camera shake with the given intensity and duration.
        /// </summary>
        public void Shake(float intensity, float duration)
        {
            if (intensity <= 0f || duration <= 0f)
                return;

            currentIntensity = Mathf.Max(currentIntensity, intensity);
            totalDuration = Mathf.Max(duration, 0.01f);
            remainingDuration = Mathf.Max(remainingDuration, totalDuration);
            noiseSeed = Random.Range(0f, 100f);
        }
    }
}
