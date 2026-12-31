using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerCam : MonoBehaviour
{
    [SerializeField] private float sensX = 40f;
    [SerializeField] private float sensY = 40f;
    [SerializeField] private float sensitivityScale = 0.006f;

    [Header("Smoothing")]
    [Tooltip("Exponential look smoothing speed to bridge mouse polling gaps at high FPS (0 = raw).")]
    [SerializeField, Min(0f)] private float lookSmoothing = 40f;
    [Tooltip("Rejects abnormal single-frame pixel jumps caused by OS cursor-lock warps.")]
    [SerializeField, Min(10f)] private float maxMouseDeltaPerFrame = 200f;

    [SerializeField] private Transform orientation;

    private float targetXRotation;
    private float targetYRotation;
    private float currentXRotation;
    private float currentYRotation;

    public float Sensitivity => sensX;
    public float Pitch => targetXRotation;
    public float Yaw => targetYRotation;

    public void SetLookRotation(float pitch, float yaw)
    {
        float clampedPitch = Mathf.Clamp(pitch, -90f, 90f);
        targetXRotation = clampedPitch;
        currentXRotation = clampedPitch;
        targetYRotation = yaw;
        currentYRotation = yaw;

        if (MoveCamera.CurrentViewMode == CameraViewMode.ThirdPersonFront)
        {
            transform.rotation = Quaternion.Euler(-currentXRotation, currentYRotation + 180f, 0f);
        }
        else
        {
            transform.rotation = Quaternion.Euler(currentXRotation, currentYRotation, 0f);
        }

        if (orientation != null)
        {
            orientation.rotation = Quaternion.Euler(0f, currentYRotation, 0f);
        }
    }

    public void SetSensitivity(float value)
    {
        float clamped = Mathf.Clamp(value, 1f, 100f);
        sensX = clamped;
        sensY = clamped;
    }

    private void Start()
    {
        if (orientation == null)
        {
            PlayerMovement player = FindFirstObjectByType<PlayerMovement>();
            if (player != null)
                orientation = player.Orientation != null ? player.Orientation : player.transform.Find("Orientation");
        }

        Vector3 initialEuler = transform.eulerAngles;
        targetYRotation = initialEuler.y;
        currentYRotation = initialEuler.y;
        float pitch = initialEuler.x > 180f ? initialEuler.x - 360f : initialEuler.x;
        targetXRotation = Mathf.Clamp(pitch, -90f, 90f);
        currentXRotation = targetXRotation;

        // Only auto-lock cursor when running without the Start/Pause GameMenuUI
        if (FindFirstObjectByType<Archeology.UI.GameMenuUI>() == null)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    private void Update()
    {
        if (Mouse.current == null || Cursor.lockState != CursorLockMode.Locked)
            return;

        Vector2 mouseDelta = Mouse.current.delta.ReadValue();

        // Guard against occasional OS cursor-lock warp spikes
        mouseDelta.x = Mathf.Clamp(mouseDelta.x, -maxMouseDeltaPerFrame, maxMouseDeltaPerFrame);
        mouseDelta.y = Mathf.Clamp(mouseDelta.y, -maxMouseDeltaPerFrame, maxMouseDeltaPerFrame);

        // Mouse.current.delta is already per-frame pixel displacement, so omit Time.deltaTime
        // for identical look sensitivity across Editor and high-FPS builds.
        targetYRotation += mouseDelta.x * sensX * sensitivityScale;
        targetXRotation -= mouseDelta.y * sensY * sensitivityScale;
        targetXRotation = Mathf.Clamp(targetXRotation, -90f, 90f);
    }

    private void LateUpdate()
    {
        if (Cursor.lockState != CursorLockMode.Locked)
            return;

        if (lookSmoothing > 0f)
        {
            float t = 1f - Mathf.Exp(-lookSmoothing * Time.unscaledDeltaTime);
            currentXRotation = Mathf.Lerp(currentXRotation, targetXRotation, t);
            currentYRotation = Mathf.Lerp(currentYRotation, targetYRotation, t);
        }
        else
        {
            currentXRotation = targetXRotation;
            currentYRotation = targetYRotation;
        }

        if (MoveCamera.CurrentViewMode == CameraViewMode.ThirdPersonFront)
        {
            transform.rotation = Quaternion.Euler(-currentXRotation, currentYRotation + 180f, 0f);
        }
        else
        {
            transform.rotation = Quaternion.Euler(currentXRotation, currentYRotation, 0f);
        }

        if (orientation != null)
        {
            orientation.rotation = Quaternion.Euler(0f, currentYRotation, 0f);
        }
    }
}
