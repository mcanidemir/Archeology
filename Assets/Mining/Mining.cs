using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace Archeology.Mining
{
    /// <summary>
    /// Player-mounted mining controller. Manages the held <see cref="Shovel"/>,
    /// reads mining input (Input System action with mouse fallback), raycasts from
    /// the player's camera, and applies mining hits to <see cref="IMineable"/> targets.
    /// </summary>
    public class Mining : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera playerCamera;
        [SerializeField] private CameraShake cameraShake;
        [SerializeField] private Transform toolHoldPoint;
        [SerializeField] private Shovel equippedShovel;

        [Header("Feedback")]
        [SerializeField, Min(0f)] private float hitShakeIntensity = 0.045f;
        [SerializeField, Min(0.01f)] private float hitShakeDuration = 0.14f;

        [Header("Input")]
        [SerializeField] private InputActionReference mineAction;
        [SerializeField] private bool allowHoldToMine = true;

        [Header("Mining Detection")]
        [SerializeField] private LayerMask mineableLayers = ~0;
        [SerializeField] private bool allowDrySwing = true;

        [Header("Events")]
        [SerializeField] private UnityEvent onSwingStarted;
        [SerializeField] private UnityEvent<MiningHitInfo> onMineHit;

        public Shovel EquippedShovel => equippedShovel;
        public Transform ToolHoldPoint => toolHoldPoint;
        public bool IsMiningSwinging => equippedShovel != null && equippedShovel.IsSwinging;

        public event Action SwingStarted;
        public event Action<MiningHitInfo> MineHit;

        private readonly RaycastHit[] raycastBuffer = new RaycastHit[8];
        private bool minePressedThisFrame;

        private void Awake()
        {
            if (playerCamera == null)
            {
                playerCamera = Camera.main;
            }

            if (cameraShake == null && playerCamera != null)
            {
                cameraShake = playerCamera.GetComponent<CameraShake>();
            }

            InitializeEquippedShovel();
        }

        private void OnEnable()
        {
            if (mineAction != null)
            {
                mineAction.action.Enable();
                mineAction.action.performed += OnMinePerformed;
            }
        }

        private void OnDisable()
        {
            if (mineAction != null)
            {
                mineAction.action.performed -= OnMinePerformed;
                mineAction.action.Disable();
            }

            minePressedThisFrame = false;
        }

        private void Update()
        {
            if (equippedShovel == null || Archeology.Artifacts.RelicCompassArrow.IsRadarEquipped)
                return;

            bool wantsToMine = IsMineInputActive();
            minePressedThisFrame = false;

            if (wantsToMine && equippedShovel.CanSwing)
            {
                TryMine();
            }
        }

        /// <summary>
        /// Equips a shovel instance (or instantiates it if a prefab asset is passed)
        /// and attaches it to <see cref="toolHoldPoint"/>.
        /// </summary>
        public void EquipShovel(Shovel shovel)
        {
            if (shovel == null)
            {
                UnequipShovel();
                return;
            }

            if (equippedShovel != null && equippedShovel != shovel)
            {
                equippedShovel.CancelSwing();
                equippedShovel.gameObject.SetActive(false);
            }

            if (!shovel.gameObject.scene.IsValid())
            {
                Transform parent = ResolveToolHoldPoint();
                equippedShovel = Instantiate(shovel, parent);
                equippedShovel.name = shovel.name;
                equippedShovel.AttachToHolder(parent);
            }
            else
            {
                equippedShovel = shovel;
                equippedShovel.gameObject.SetActive(true);

                Transform parent = ResolveToolHoldPoint();
                if (parent != null && equippedShovel.transform.parent != parent)
                {
                    equippedShovel.AttachToHolder(parent);
                }
            }
        }

        /// <summary>
        /// Unequips and hides the currently held shovel.
        /// </summary>
        public void UnequipShovel()
        {
            if (equippedShovel == null)
                return;

            equippedShovel.CancelSwing();
            equippedShovel.gameObject.SetActive(false);
            equippedShovel = null;
        }

        /// <summary>
        /// Attempts to start a mining swing with the currently equipped shovel.
        /// </summary>
        public bool TryMine()
        {
            if (equippedShovel == null || !equippedShovel.CanSwing)
                return false;

            if (!allowDrySwing && !TryFindMineableTarget(out _, out _))
                return false;

            bool started = equippedShovel.TryStartSwing(PerformMiningStrike);
            if (!started)
                return false;

            SwingStarted?.Invoke();
            onSwingStarted?.Invoke();
            return true;
        }

        private void PerformMiningStrike()
        {
            if (equippedShovel == null)
                return;

            if (!TryFindMineableTarget(out IMineable mineable, out RaycastHit hit))
                return;

            if (!mineable.CanBeMined(equippedShovel.ToolTier))
                return;

            MiningHitInfo hitInfo = new MiningHitInfo(
                equippedShovel.MiningPower,
                equippedShovel.ToolTier,
                hit.point,
                hit.normal,
                gameObject
            );

            mineable.Mine(hitInfo);

            if (cameraShake != null)
            {
                cameraShake.Shake(hitShakeIntensity, hitShakeDuration);
            }

            MineHit?.Invoke(hitInfo);
            onMineHit?.Invoke(hitInfo);
        }

        private bool TryFindMineableTarget(out IMineable mineable, out RaycastHit closestHit)
        {
            mineable = null;
            closestHit = default;

            if (playerCamera == null || equippedShovel == null)
                return false;

            Transform camTransform = playerCamera.transform;
            Ray ray = new Ray(camTransform.position, camTransform.forward);
            int hitCount = Physics.RaycastNonAlloc(
                ray,
                raycastBuffer,
                equippedShovel.MiningRange,
                mineableLayers,
                QueryTriggerInteraction.Ignore
            );

            float closestDistance = float.MaxValue;
            int closestIndex = -1;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit candidate = raycastBuffer[i];
                if (candidate.collider == null || candidate.collider.transform.IsChildOf(transform))
                    continue;

                if (candidate.distance < closestDistance)
                {
                    closestDistance = candidate.distance;
                    closestIndex = i;
                }
            }

            if (closestIndex < 0)
                return false;

            closestHit = raycastBuffer[closestIndex];
            mineable = closestHit.collider.GetComponentInParent<IMineable>();
            return mineable != null;
        }

        private bool IsMineInputActive()
        {
            if (mineAction != null)
            {
                return allowHoldToMine
                    ? mineAction.action.IsPressed()
                    : minePressedThisFrame;
            }

            if (Mouse.current == null)
                return false;

            return allowHoldToMine
                ? Mouse.current.leftButton.isPressed
                : Mouse.current.leftButton.wasPressedThisFrame;
        }

        private void OnMinePerformed(InputAction.CallbackContext context)
        {
            minePressedThisFrame = true;
        }

        private void InitializeEquippedShovel()
        {
            if (equippedShovel == null)
                return;

            if (!equippedShovel.gameObject.scene.IsValid())
            {
                Shovel prefab = equippedShovel;
                equippedShovel = null;
                EquipShovel(prefab);
            }
            else if (toolHoldPoint != null && equippedShovel.transform.parent != toolHoldPoint)
            {
                equippedShovel.AttachToHolder(toolHoldPoint);
            }
        }

        private Transform ResolveToolHoldPoint()
        {
            if (toolHoldPoint != null)
                return toolHoldPoint;

            Transform parent = playerCamera != null ? playerCamera.transform : transform;
            GameObject holder = new GameObject("ToolHolder");
            holder.transform.SetParent(parent, false);
            holder.transform.localPosition = new Vector3(0.42f, -0.35f, 0.72f);
            holder.transform.localRotation = Quaternion.Euler(12f, -15f, 4f);
            toolHoldPoint = holder.transform;
            return toolHoldPoint;
        }

        private void OnDrawGizmosSelected()
        {
            Camera cam = playerCamera != null ? playerCamera : Camera.main;
            if (cam == null)
                return;

            float range = equippedShovel != null ? equippedShovel.MiningRange : 3.5f;
            Gizmos.color = Color.yellow;
            Gizmos.DrawRay(cam.transform.position, cam.transform.forward * range);
        }
    }
}
