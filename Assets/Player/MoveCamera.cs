using Archeology.Artifacts;
using Archeology.Debugging;
using Archeology.Mining;
using Archeology.Shop;
using Archeology.UI;
using UnityEngine;
using UnityEngine.InputSystem;

public enum CameraViewMode
{
    FirstPerson = 0,
    ThirdPersonBack = 1,
    ThirdPersonFront = 2
}

public class MoveCamera : MonoBehaviour
{
    public static CameraViewMode CurrentViewMode { get; private set; } = CameraViewMode.FirstPerson;
    public static bool IsThirdPerson => CurrentViewMode != CameraViewMode.FirstPerson;

    [SerializeField] private Transform cameraPos;

    [Header("Third-Person (F5)")]
    [SerializeField, Min(1.5f)] private float thirdPersonBackDistance = 3.8f;
    [SerializeField, Min(1.5f)] private float thirdPersonFrontDistance = 3.4f;
    [SerializeField] private float thirdPersonHeightOffset = 0.25f;
    [SerializeField, Min(0.05f)] private float collisionRadius = 0.22f;
    [SerializeField] private LayerMask collisionMask = ~0;

    private PlayerMovement playerMovement;
    private PlayerCam playerCam;
    private PlayerInteraction playerInteraction;
    private Mining playerMining;
    private bool hidShovelForThirdPerson;

    private void Awake()
    {
        CurrentViewMode = CameraViewMode.FirstPerson;
    }

    private void Update()
    {
        if (Keyboard.current == null || !Keyboard.current.f5Key.wasPressedThisFrame)
            return;

        // Ignore F5 while in menus, typing in chat, or at the Cleaning Station
        if (Cursor.lockState != CursorLockMode.Locked ||
            ShopUI.IsAnyShopOpen ||
            CustomizationUI.IsOpen ||
            ArtifactPickerUI.IsOpen ||
            InventoryUI.IsOpen ||
            CheatMenu.IsOpen ||
            CoopChatUI.IsTyping)
        {
            return;
        }

        ResolveReferences();
        if (playerInteraction != null && playerInteraction.IsInCleaningMode)
            return;

        int next = ((int)CurrentViewMode + 1) % 3;
        SetViewMode((CameraViewMode)next);
    }

    public void SetViewMode(CameraViewMode mode)
    {
        CurrentViewMode = mode;
        ResolveReferences();

        bool thirdPerson = CurrentViewMode != CameraViewMode.FirstPerson;
        if (playerMovement != null)
        {
            playerMovement.SetLocalBeanVisible(thirdPerson);
        }

        // Hide the camera-mounted first-person shovel viewmodel in Third-Person so it doesn't float in mid-air
        if (playerMining != null && playerMining.EquippedShovel != null)
        {
            if (thirdPerson)
            {
                if (playerMining.EquippedShovel.gameObject.activeSelf)
                {
                    playerMining.EquippedShovel.gameObject.SetActive(false);
                    hidShovelForThirdPerson = true;
                }
            }
            else if (hidShovelForThirdPerson)
            {
                if (!RelicCompassArrow.IsRadarEquipped)
                    playerMining.EquippedShovel.gameObject.SetActive(true);
                hidShovelForThirdPerson = false;
            }
        }
    }

    private void LateUpdate()
    {
        ResolveReferences();
        if (cameraPos == null)
            return;

        // Never fight the Cleaning Station's top-down camera override
        if (playerInteraction != null && playerInteraction.IsInCleaningMode)
            return;

        if (CurrentViewMode == CameraViewMode.FirstPerson)
        {
            transform.position = cameraPos.position;
            return;
        }

        float yaw = playerCam != null ? playerCam.Yaw : cameraPos.eulerAngles.y;
        float pitch = playerCam != null ? playerCam.Pitch : 0f;
        Quaternion lookRot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 lookForward = lookRot * Vector3.forward;

        Vector3 pivot = cameraPos.position + Vector3.up * thirdPersonHeightOffset;
        Vector3 desiredDir = CurrentViewMode == CameraViewMode.ThirdPersonBack
            ? -lookForward
            : lookForward;
        float desiredDist = CurrentViewMode == CameraViewMode.ThirdPersonBack
            ? thirdPersonBackDistance
            : thirdPersonFrontDistance;

        float safeDist = ResolveSafeCameraDistance(pivot, desiredDir, desiredDist);
        transform.position = pivot + desiredDir * safeDist;
    }

    private float ResolveSafeCameraDistance(Vector3 origin, Vector3 direction, float maxDist)
    {
        RaycastHit[] hits = Physics.SphereCastAll(
            origin,
            collisionRadius,
            direction,
            maxDist,
            collisionMask,
            QueryTriggerInteraction.Ignore);

        float bestDist = maxDist;
        Transform playerRoot = playerMovement != null ? playerMovement.transform : null;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (col == null)
                continue;
            if (playerRoot != null && col.transform.IsChildOf(playerRoot))
                continue;

            float d = Mathf.Max(0.35f, hits[i].distance - 0.08f);
            if (d < bestDist)
                bestDist = d;
        }

        return bestDist;
    }

    private void ResolveReferences()
    {
        if (playerMovement == null)
            playerMovement = FindFirstObjectByType<PlayerMovement>();

        if (cameraPos == null && playerMovement != null)
            cameraPos = playerMovement.transform.Find("CameraPos");

        if (playerCam == null)
            playerCam = GetComponentInChildren<PlayerCam>() ?? FindFirstObjectByType<PlayerCam>();

        if (playerInteraction == null && playerMovement != null)
            playerInteraction = playerMovement.GetComponent<PlayerInteraction>();

        if (playerMining == null && playerMovement != null)
            playerMining = playerMovement.GetComponent<Mining>();
    }
}
