using UnityEngine;

namespace Archeology.Artifacts
{
    /// <summary>
    /// Cursor-driven cleaning brush used at a <see cref="CleaningStation"/>.
    /// Follows the player's actual mouse movement directly (no auto-wiggle) and defines
    /// how much physical brush movement is required per cleaning stroke.
    /// </summary>
    public class BrushTool : MonoBehaviour
    {
        [Header("Cleaning Stats")]
        [SerializeField, Min(1f)] private float scrubPower = 5.5f;
        [SerializeField, Min(0f)] private float brushCooldown = 0.5f;
        [SerializeField, Min(0.005f)] private float scrubDistancePerStroke = 0.045f;
        [SerializeField, Min(0.01f)] private float brushRadius = 0.065f;
        [SerializeField, Min(0f)] private float surfaceOffset = 0.015f;

        [Header("Brush Feel")]
        [SerializeField, Min(0f)] private float pressDepth = 0.012f;
        [SerializeField, Min(0f)] private float dragTiltAmount = 14f;
        [SerializeField] private Vector3 baseEulerAngle = new Vector3(28f, 25f, 0f);

        public float ScrubPower => scrubPower;
        public float BrushCooldown => brushCooldown;
        public float ScrubDistancePerStroke => scrubDistancePerStroke;
        public float BrushRadius => brushRadius;
        public float SurfaceOffset => surfaceOffset;
        public bool CanScrubNow => Time.time >= nextScrubTime;

        private float nextScrubTime;
        private Vector3 lastWorldPos;
        private bool hasLastPos;

        public void SetBrushCooldown(float seconds)
        {
            brushCooldown = Mathf.Clamp(seconds, 0.05f, 2f);
        }

        public void ConsumeScrubCooldown()
        {
            nextScrubTime = Time.time + brushCooldown;
        }

        /// <summary>
        /// Directly tracks the player's cursor position on the artifact surface.
        /// Presses slightly closer while <paramref name="isPressing"/> is true and tilts subtly
        /// based on the player's own drag direction.
        /// </summary>
        public void UpdateBrushPose(Vector3 targetWorldPoint, Vector3 surfaceNormal, bool isPressing)
        {
            Vector3 normal = surfaceNormal.sqrMagnitude > 0.001f ? surfaceNormal.normalized : Vector3.up;
            float offset = isPressing ? Mathf.Max(0f, surfaceOffset - pressDepth) : surfaceOffset + 0.035f;
            Vector3 desiredPos = targetWorldPoint + normal * offset;

            if (!hasLastPos)
            {
                lastWorldPos = desiredPos;
                hasLastPos = true;
                transform.position = desiredPos;
                transform.rotation = Quaternion.Euler(baseEulerAngle);
                return;
            }

            Vector3 velocity = (desiredPos - lastWorldPos) / Mathf.Max(Time.deltaTime, 0.0001f);
            lastWorldPos = desiredPos;

            transform.position = Vector3.Lerp(transform.position, desiredPos, 1f - Mathf.Exp(-35f * Time.deltaTime));

            // Align local +Y (handle) outward along the surface normal so the bristle tip (y=0)
            // always points directly into the cube face, with a natural hand-tilt angle
            Quaternion surfaceAlign = Quaternion.FromToRotation(Vector3.up, normal);
            float tiltX = Mathf.Clamp(-velocity.z * dragTiltAmount * 0.25f, -15f, 15f);
            float tiltZ = Mathf.Clamp(velocity.x * dragTiltAmount * 0.25f, -15f, 15f);
            Quaternion targetRot = surfaceAlign * Quaternion.Euler(baseEulerAngle + new Vector3(tiltX, 0f, tiltZ));
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-20f * Time.deltaTime));
        }
    }
}
