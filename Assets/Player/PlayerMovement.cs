using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField] private float moveSpeed = 7f;
    [SerializeField, Min(1f)] private float sprintSpeedMultiplier = 1.48f;
    [SerializeField] private float groundAcceleration = 55f;
    [Tooltip("Exponential damping rate when releasing movement keys on the ground (lower = longer momentum glide).")]
    [SerializeField, Min(0.5f)] private float stopDamping = 6.5f;

    [Header("Jumping & Gravity")]
    [SerializeField] private float jumpForce = 5.5f;
    [SerializeField] private float gravity = -14f;
    [SerializeField] private float jumpCooldown = 0.25f;
    [SerializeField] private float airMultiplier = 0.4f;
    private bool readyToJump = true;

    [Header("Ground Check")]
    [SerializeField] private float playerHeight = 2f;
    [SerializeField] private float groundCheckRadius = 0.42f;
    [SerializeField] private float groundCheckExtraDistance = 0.25f;
    [SerializeField] private LayerMask whatIsGround;
    private bool grounded;

    [Header("References")]
    [SerializeField] private Transform orientation;

    [Header("Input Actions")]
    [SerializeField] private InputActionReference moveAction;
    [SerializeField] private InputActionReference jumpAction;

    private CharacterController controller;
    private Transform playerObj;
    private bool localBeanVisible;
    private bool isClimbingRope;
    private bool isSprinting;
    private float horizontalInput;
    private float verticalInput;
    private Vector3 horizontalVelocity;
    private float verticalVelocity;
    private bool jumpRequested;

    public Transform Orientation => orientation;
    public float MoveSpeed => moveSpeed;
    public float JumpForce => jumpForce;
    public float HorizontalSpeed => horizontalVelocity.magnitude;
    public bool IsGrounded => grounded;

    public void SetMoveSpeed(float value) => moveSpeed = Mathf.Max(1f, value);
    public void SetJumpForce(float value) => jumpForce = Mathf.Max(1f, value);

    private void Awake()
    {
        controller = GetComponent<CharacterController>();

        if (orientation == null)
        {
            Transform foundOrientation = transform.Find("Orientation");
            if (foundOrientation != null)
                orientation = foundOrientation;
        }

        playerObj = transform.Find("PlayerObj");

        // Start in First-Person: keep the entire local bean (capsule, eye, butt cheeks, cosmetics)
        // in ShadowsOnly so looking straight down never shows your own butt or body, while keeping shadows.
        SetLocalBeanVisible(false);
    }

    public bool IsLocalBeanVisible => localBeanVisible;
    public bool IsClimbingRope => isClimbingRope;

    public void SetClimbingRope(bool climbing)
    {
        isClimbingRope = climbing;
        if (climbing)
        {
            horizontalVelocity = Vector3.zero;
            verticalVelocity = 0f;
            jumpRequested = false;
        }
    }

    public void MoveExternal(Vector3 displacement)
    {
        if (controller != null && controller.enabled)
            controller.Move(displacement);
    }

    /// <summary>
    /// Toggles every MeshRenderer on the local player's bean body (capsule, CyclopsEye, BeanCheeks,
    /// and worn cosmetics) between ShadowsOnly (First-Person) and On (Third-Person F5).
    /// </summary>
    public void SetLocalBeanVisible(bool visible)
    {
        localBeanVisible = visible;
        if (playerObj == null)
            playerObj = transform.Find("PlayerObj");
        if (playerObj == null)
            return;

        UnityEngine.Rendering.ShadowCastingMode mode = visible
            ? UnityEngine.Rendering.ShadowCastingMode.On
            : UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;

        MeshRenderer[] renderers = playerObj.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].shadowCastingMode = mode;
        }
    }

    private void LateUpdate()
    {
        // Rotate the visual bean capsule (and its eye, butt cheeks & cosmetics) to match the player's facing yaw
        if (playerObj != null && orientation != null)
        {
            playerObj.rotation = orientation.rotation;
        }
    }

    private void OnEnable()
    {
        if (moveAction != null)
            moveAction.action.Enable();

        if (jumpAction != null)
        {
            jumpAction.action.Enable();
            jumpAction.action.performed += OnJumpPerformed;
        }
    }

    private void OnDisable()
    {
        if (jumpAction != null)
        {
            jumpAction.action.performed -= OnJumpPerformed;
            jumpAction.action.Disable();
        }

        if (moveAction != null)
            moveAction.action.Disable();

        jumpRequested = false;
    }

    private void Update()
    {
        if (isClimbingRope)
            return;

        // Clamp dt so window drags or alt-tab pauses never launch the player
        float dt = Mathf.Min(Time.deltaTime, 0.05f);

        UpdateGroundCheck();
        ReadMoveInput();
        UpdateHorizontalVelocity(dt);
        UpdateVerticalVelocity(dt);

        Vector3 displacement = (horizontalVelocity + Vector3.up * verticalVelocity) * dt;
        CollisionFlags flags = controller.Move(displacement);

        // Cancel upward velocity cleanly on ceiling hit
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
        {
            verticalVelocity = 0f;
        }
    }

    /// <summary>Zeros all horizontal and vertical momentum (used when pausing or opening menus).</summary>
    public void ResetVelocity()
    {
        horizontalVelocity = Vector3.zero;
        verticalVelocity = 0f;
        jumpRequested = false;
    }

    /// <summary>Safely teleports a CharacterController to a new world position without fighting physics.</summary>
    public void Teleport(Vector3 worldPosition)
    {
        ResetVelocity();
        if (controller != null)
        {
            bool wasEnabled = controller.enabled;
            controller.enabled = false;
            transform.position = worldPosition;
            controller.enabled = wasEnabled;
        }
        else
        {
            transform.position = worldPosition;
        }
    }

    private void UpdateGroundCheck()
    {
        float castDistance = Mathf.Max(0.05f, playerHeight * 0.5f - groundCheckRadius + groundCheckExtraDistance);
        bool sphereGrounded = Physics.SphereCast(
            transform.position,
            groundCheckRadius,
            Vector3.down,
            out _,
            castDistance,
            whatIsGround,
            QueryTriggerInteraction.Ignore
        );

        grounded = controller.isGrounded || sphereGrounded;
    }

    private void ReadMoveInput()
    {
        if (moveAction == null)
        {
            horizontalInput = 0f;
            verticalInput = 0f;
            return;
        }

        Vector2 input = moveAction.action.ReadValue<Vector2>();
        horizontalInput = input.x;
        verticalInput = input.y;
    }

    private void OnJumpPerformed(InputAction.CallbackContext context)
    {
        if (readyToJump && grounded)
        {
            jumpRequested = true;
        }
    }

    private void UpdateHorizontalVelocity(float dt)
    {
        Transform basis = orientation != null ? orientation : transform;
        Vector3 moveDirection = basis.forward * verticalInput + basis.right * horizontalInput;
        moveDirection.y = 0f;
        if (moveDirection.sqrMagnitude > 1f)
            moveDirection.Normalize();

        bool hasInput = moveDirection.sqrMagnitude > 0.0001f;
        isSprinting = hasInput && grounded && Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed;
        float effectiveSpeed = isSprinting ? moveSpeed * sprintSpeedMultiplier : moveSpeed;
        Vector3 targetHorizVel = moveDirection * effectiveSpeed;

        if (grounded)
        {
            if (hasInput)
            {
                horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetHorizVel, groundAcceleration * dt);
            }
            else
            {
                // Smooth exponential damping so stopping carries natural momentum instead of snapping to 0
                float damp = Mathf.Exp(-stopDamping * dt);
                horizontalVelocity *= damp;
                if (horizontalVelocity.sqrMagnitude < 0.0025f)
                    horizontalVelocity = Vector3.zero;
            }
        }
        else if (hasInput)
        {
            // Air steering while preserving air momentum when no directional key is held
            horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, targetHorizVel, groundAcceleration * airMultiplier * dt);
        }
    }

    private void UpdateVerticalVelocity(float dt)
    {
        if (grounded && verticalVelocity < 0f)
        {
            // Keep light downward contact so walking down slopes stays grounded without hopping
            verticalVelocity = -2f;
        }

        if (jumpRequested)
        {
            jumpRequested = false;
            if (readyToJump && grounded)
            {
                readyToJump = false;
                verticalVelocity = jumpForce;
                grounded = false;
                Invoke(nameof(ResetJump), jumpCooldown);
            }
        }

        verticalVelocity += gravity * dt;
    }

    private void ResetJump()
    {
        readyToJump = true;
    }
}
