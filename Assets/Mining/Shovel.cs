using System;
using UnityEngine;

namespace Archeology.Mining
{
    /// <summary>
    /// Held shovel tool component. Encapsulates mining stats, cooldowns,
    /// procedural first-person digging swing animation, and subtle idle sway.
    /// </summary>
    public class Shovel : MonoBehaviour
    {
        [Header("Mining Stats")]
        [SerializeField, Min(0.1f)] private float miningPower = 25f;
        [SerializeField, Min(0.5f)] private float miningRange = 3.5f;
        [SerializeField, Min(1)] private int toolTier = 1;
        [SerializeField, Min(0.05f)] private float swingCooldown = 0.45f;

        [Header("Swing Animation")]
        [SerializeField, Min(0.05f)] private float swingDuration = 0.32f;
        [SerializeField, Range(0f, 1f)] private float hitNormalizedTime = 0.42f;
        [SerializeField] private Vector3 windupPositionOffset = new Vector3(0.04f, 0.10f, -0.06f);
        [SerializeField] private Vector3 windupRotationOffset = new Vector3(-25f, 8f, -10f);
        [SerializeField] private Vector3 strikePositionOffset = new Vector3(-0.08f, -0.14f, 0.24f);
        [SerializeField] private Vector3 strikeRotationOffset = new Vector3(58f, -18f, 14f);

        [Header("Idle Sway")]
        [SerializeField] private bool enableIdleSway = true;
        [SerializeField, Min(0f)] private float swayFrequency = 1.6f;
        [SerializeField, Min(0f)] private float swayAmplitude = 0.006f;

        [Header("Walk Bob")]
        [SerializeField] private bool enableWalkBob = true;
        [SerializeField, Min(0f)] private float walkBobFrequency = 8.5f;
        [SerializeField, Min(0f)] private float walkBobHorizontalAmplitude = 0.032f;
        [SerializeField, Min(0f)] private float walkBobVerticalAmplitude = 0.026f;
        [SerializeField, Min(0f)] private float walkBobTiltDegrees = 3.2f;
        [SerializeField, Min(1f)] private float walkBobBlendSpeed = 10f;

        public float MiningPower => miningPower;
        public float MiningRange => miningRange;
        public int ToolTier => toolTier;
        public float SwingCooldown => swingCooldown;
        public bool IsSwinging => isSwinging;
        public bool CanSwing => !isSwinging && Time.time >= nextSwingTime;

        public void SetSwingCooldown(float seconds)
        {
            swingCooldown = Mathf.Clamp(seconds, 0.08f, 2f);
        }

        private Vector3 restLocalPosition;
        private Quaternion restLocalRotation;
        private bool hasCapturedRestPose;

        private bool isSwinging;
        private bool hasTriggeredHit;
        private float swingElapsed;
        private float nextSwingTime;
        private Action pendingStrikeCallback;

        private PlayerMovement playerMovement;
        private float walkBobPhase;
        private float walkBobWeight;

        private void Awake()
        {
            CaptureRestPose();
            playerMovement = GetComponentInParent<PlayerMovement>() ?? FindFirstObjectByType<PlayerMovement>();
        }

        private void OnDisable()
        {
            CancelSwing();
        }

        private void Update()
        {
            if (isSwinging)
            {
                walkBobWeight = Mathf.Lerp(walkBobWeight, 0f, 1f - Mathf.Exp(-walkBobBlendSpeed * Time.deltaTime));
                UpdateSwing();
            }
            else if (hasCapturedRestPose)
            {
                UpdateIdleAndWalkBob();
            }
        }

        /// <summary>
        /// Parents this shovel to the specified holder transform and resets its local pose.
        /// </summary>
        public void AttachToHolder(Transform holder)
        {
            if (holder == null)
                return;

            CancelSwing();
            transform.SetParent(holder, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;
            CaptureRestPose();
        }

        /// <summary>
        /// Captures the shovel's current local position and rotation as its resting hold pose.
        /// </summary>
        public void CaptureRestPose()
        {
            restLocalPosition = transform.localPosition;
            restLocalRotation = transform.localRotation;
            hasCapturedRestPose = true;
        }

        /// <summary>
        /// Begins a digging swing if off cooldown. <paramref name="onStrike"/> is invoked at
        /// <see cref="hitNormalizedTime"/> during the swing arc.
        /// </summary>
        public bool TryStartSwing(Action onStrike = null)
        {
            if (!CanSwing)
                return false;

            if (!hasCapturedRestPose)
                CaptureRestPose();

            isSwinging = true;
            hasTriggeredHit = false;
            swingElapsed = 0f;
            nextSwingTime = Time.time + Mathf.Max(swingCooldown, swingDuration);
            pendingStrikeCallback = onStrike;

            if (hitNormalizedTime <= 0f)
            {
                TriggerPendingStrike();
            }

            return true;
        }

        /// <summary>
        /// Aborts any active swing and restores the resting local pose.
        /// </summary>
        public void CancelSwing()
        {
            isSwinging = false;
            hasTriggeredHit = false;
            swingElapsed = 0f;
            pendingStrikeCallback = null;

            if (hasCapturedRestPose)
            {
                transform.localPosition = restLocalPosition;
                transform.localRotation = restLocalRotation;
            }
        }

        private void UpdateSwing()
        {
            swingElapsed += Time.deltaTime;
            float normalizedTime = Mathf.Clamp01(swingElapsed / swingDuration);

            if (!hasTriggeredHit && normalizedTime >= hitNormalizedTime)
            {
                TriggerPendingStrike();
            }

            EvaluateSwingPose(normalizedTime, out Vector3 posOffset, out Vector3 rotOffset);
            transform.localPosition = restLocalPosition + posOffset;
            transform.localRotation = restLocalRotation * Quaternion.Euler(rotOffset);

            if (normalizedTime >= 1f)
            {
                isSwinging = false;
                pendingStrikeCallback = null;
                transform.localPosition = restLocalPosition;
                transform.localRotation = restLocalRotation;
            }
        }

        private void EvaluateSwingPose(float t, out Vector3 posOffset, out Vector3 rotOffset)
        {
            // Three-phase arc: quick wind-up (0..0.25), forceful strike (0.25..0.5), smooth return (0.5..1.0)
            const float windupEnd = 0.25f;
            const float strikeEnd = 0.50f;

            if (t < windupEnd)
            {
                float u = SmoothStep01(t / windupEnd);
                posOffset = Vector3.LerpUnclamped(Vector3.zero, windupPositionOffset, u);
                rotOffset = Vector3.LerpUnclamped(Vector3.zero, windupRotationOffset, u);
            }
            else if (t < strikeEnd)
            {
                float u = SmoothStep01((t - windupEnd) / (strikeEnd - windupEnd));
                posOffset = Vector3.LerpUnclamped(windupPositionOffset, strikePositionOffset, u);
                rotOffset = Vector3.LerpUnclamped(windupRotationOffset, strikeRotationOffset, u);
            }
            else
            {
                float u = SmoothStep01((t - strikeEnd) / (1f - strikeEnd));
                posOffset = Vector3.LerpUnclamped(strikePositionOffset, Vector3.zero, u);
                rotOffset = Vector3.LerpUnclamped(strikeRotationOffset, Vector3.zero, u);
            }
        }

        private void UpdateIdleAndWalkBob()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Vector3 totalOffset = Vector3.zero;
            Quaternion totalRotOffset = Quaternion.identity;

            if (enableIdleSway)
            {
                float time = Time.time * swayFrequency;
                totalOffset += new Vector3(
                    Mathf.Cos(time * 0.5f) * swayAmplitude * 0.5f,
                    Mathf.Sin(time) * swayAmplitude,
                    0f
                );
            }

            if (enableWalkBob)
            {
                if (playerMovement == null)
                    playerMovement = GetComponentInParent<PlayerMovement>() ?? FindFirstObjectByType<PlayerMovement>();

                float targetWeight = 0f;
                float speedRatio = 1f;
                if (playerMovement != null && playerMovement.enabled && playerMovement.IsGrounded && !playerMovement.IsClimbingRope)
                {
                    float speed = playerMovement.HorizontalSpeed;
                    if (speed > 0.25f)
                    {
                        speedRatio = Mathf.Clamp(speed / Mathf.Max(1f, playerMovement.MoveSpeed), 0.35f, 1.5f);
                        targetWeight = Mathf.Clamp01(speed / Mathf.Max(1f, playerMovement.MoveSpeed));
                    }
                }

                float blend = 1f - Mathf.Exp(-walkBobBlendSpeed * dt);
                walkBobWeight = Mathf.Lerp(walkBobWeight, targetWeight, blend);

                if (walkBobWeight > 0.001f)
                {
                    walkBobPhase += dt * walkBobFrequency * Mathf.Lerp(0.75f, 1.15f, speedRatio - 0.35f);

                    // Classic Lissajous figure-8 stride: side-to-side at 1x frequency, vertical dip at 2x frequency
                    float bobX = Mathf.Cos(walkBobPhase) * walkBobHorizontalAmplitude * walkBobWeight;
                    float bobY = Mathf.Sin(walkBobPhase * 2f) * walkBobVerticalAmplitude * walkBobWeight;
                    float bobZ = Mathf.Sin(walkBobPhase) * (walkBobHorizontalAmplitude * 0.35f) * walkBobWeight;
                    totalOffset += new Vector3(bobX, bobY, bobZ);

                    float roll = -Mathf.Cos(walkBobPhase) * walkBobTiltDegrees * walkBobWeight;
                    float pitch = Mathf.Sin(walkBobPhase * 2f) * (walkBobTiltDegrees * 0.65f) * walkBobWeight;
                    totalRotOffset = Quaternion.Euler(pitch, 0f, roll);
                }
            }

            transform.localPosition = restLocalPosition + totalOffset;
            transform.localRotation = restLocalRotation * totalRotOffset;
        }

        private void TriggerPendingStrike()
        {
            hasTriggeredHit = true;
            Action callback = pendingStrikeCallback;
            pendingStrikeCallback = null;
            callback?.Invoke();
        }

        private static float SmoothStep01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }
}
