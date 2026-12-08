using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(-10)]
public class PlayerCamera : MonoBehaviour
{
    [SerializeField, Min(0f)]
    [Tooltip("Degrees of rotation per pixel of mouse movement.")]
    private float sensitivity = 0.12f;
    [SerializeField, Min(0f)]
    [Tooltip("Look smoothing in seconds. Zero disables smoothing.")]
    private float lookSmoothTime = 0.04f;
    [SerializeField] private Transform playerBody;
    [SerializeField] private PlayerInput playerInput;
    [SerializeField] private bool lockCursorOnStart;
    [SerializeField] private bool lockCursorOnWorldClick = true;

    private Rigidbody playerBodyRb;
    private PlayerMovement movement;
    private VoxelStructure lookDeck;
    private Quaternion deckLookOffset = Quaternion.identity;
    private Vector2 targetAngles, lookAngles, lookVelocity;
    private Vector2 lastProjection;
    private float nearPlaneRadius, nearClipLimit;
    private bool pilotLook;
    private VoxelStructure Deck => movement != null && movement.Deck != null ? movement.Deck : null;
    private bool CanLook => playerInput != null && (pilotLook || !playerInput.IsGameplayInputBlocked) &&
                            Cursor.lockState == CursorLockMode.Locked;

    private void Awake()
    {
        playerInput = GetComponentInParent<PlayerInput>();
        if (playerBody == null) return;
        playerBodyRb = playerBody.GetComponent<Rigidbody>();
        movement = playerBody.GetComponent<PlayerMovement>();
        if (!playerBody.TryGetComponent(out CapsuleCollider capsule) || capsule.direction != 1) return;

        Vector3 scale = playerBody.lossyScale;
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float axisExtent = Mathf.Max(0f, capsule.height * Mathf.Abs(scale.y) * 0.5f - radius);
        Vector3 eyeOffset = Vector3.Scale(playerBody.InverseTransformPoint(transform.position) - capsule.center, scale);
        eyeOffset.y -= Mathf.Clamp(eyeOffset.y, -axisExtent, axisExtent);
        nearPlaneRadius = (radius - eyeOffset.magnitude) * 0.5f; // Leave room for contact overlap.
    }

    private void OnEnable()
    {
        ResetLook();
        if (nearPlaneRadius > 0f) CinemachineCore.CameraUpdatedEvent.AddListener(LimitNearClipPlane);
    }

    private void OnDisable()
    {
        if (nearPlaneRadius > 0f) CinemachineCore.CameraUpdatedEvent.RemoveListener(LimitNearClipPlane);
        ResetLook();
    }

    private void Start() => SetCursorLocked(lockCursorOnStart);

    private void LimitNearClipPlane(CinemachineBrain brain)
    {
        if (brain.ActiveVirtualCamera is not CinemachineVirtualCameraBase active || active.Follow != transform) return;
        Camera camera = brain.OutputCamera;
        if (camera == null || camera.orthographic) return;

        Vector2 projection = new(camera.fieldOfView, camera.aspect);
        if (!projection.Equals(lastProjection))
        {
            lastProjection = projection;
            float slope = Mathf.Tan(projection.x * 0.5f * Mathf.Deg2Rad);
            // Keep the farthest corner of the near plane inside the capsule's clearance at the eyes.
            nearClipLimit = nearPlaneRadius / Mathf.Sqrt(1f + slope * slope * (1f + projection.y * projection.y));
        }
        if (camera.nearClipPlane > nearClipLimit) camera.nearClipPlane = nearClipLimit;
    }

    private void Update()
    {
        if (playerInput == null || (!pilotLook && playerInput.IsGameplayInputBlocked) || !lockCursorOnWorldClick ||
            Cursor.lockState == CursorLockMode.Locked || Mouse.current == null) return;
        if (!Mouse.current.leftButton.wasPressedThisFrame && !Mouse.current.rightButton.wasPressedThisFrame) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        SetCursorLocked(true);
    }

    private void LateUpdate()
    {
        if (!pilotLook) ChangeDeck();
        bool canLook = CanLook;
        if (!canLook)
        {
            if (pilotLook || (lookDeck == null && deckLookOffset == Quaternion.identity)) { ResetLook(); return; }
            targetAngles = lookAngles;
            lookVelocity = Vector2.zero;
        }
        Vector2 mouse = canLook ? (pilotLook ? playerInput.ReadLook() : playerInput.MousePosition) : Vector2.zero;
        UpdateLook(mouse, Time.unscaledDeltaTime);
    }

    private void UpdateLook(Vector2 mouseDelta, float deltaTime)
    {
        if (deltaTime <= 0f) return;
        // Pointer delta already measures this frame's movement; only damping uses time.
        targetAngles.x = Mathf.Clamp(targetAngles.x - mouseDelta.y * sensitivity, -90f, 90f);
        float yaw = targetAngles.y + mouseDelta.x * sensitivity;
        targetAngles.y = pilotLook ? Mathf.Clamp(yaw, -90f, 90f) : Mathf.Repeat(yaw, 360f);
        if (lookSmoothTime <= 0f)
        {
            lookAngles = targetAngles;
            lookVelocity = Vector2.zero;
        }
        else
        {
            lookAngles.x = Mathf.SmoothDamp(lookAngles.x, targetAngles.x, ref lookVelocity.x,
                lookSmoothTime, Mathf.Infinity, deltaTime);
            lookAngles.y = pilotLook
                ? Mathf.SmoothDamp(lookAngles.y, targetAngles.y, ref lookVelocity.y, lookSmoothTime, Mathf.Infinity, deltaTime)
                : Mathf.Repeat(Mathf.SmoothDampAngle(lookAngles.y, targetAngles.y, ref lookVelocity.y,
                    lookSmoothTime, Mathf.Infinity, deltaTime), 360f);
        }
        // World rotation keeps rendered look independent of the body's physics ticks.
        Quaternion rotation = Quaternion.Euler(lookAngles.x, lookAngles.y, 0f);
        if (pilotLook) transform.localRotation = rotation;
        else
        {
            Quaternion frame = lookDeck != null ? lookDeck.transform.rotation : Quaternion.identity;
            deckLookOffset = Quaternion.RotateTowards(deckLookOffset, Quaternion.identity, 720f * deltaTime);
            transform.rotation = frame * rotation * deckLookOffset;
        }
    }

    private void FixedUpdate()
    {
        if (pilotLook) return;
        ChangeDeck();
        if (!CanLook && lookDeck == null && deckLookOffset == Quaternion.identity) return;
        Quaternion rotation = Quaternion.Euler(0f, lookAngles.y, 0f);
        if (lookDeck != null) rotation = lookDeck.PhysicsRotation * rotation;
        if (playerBodyRb != null) playerBodyRb.MoveRotation(rotation);
        else if (playerBody != null) playerBody.rotation = rotation;
    }

    private void ChangeDeck()
    {
        VoxelStructure deck = Deck;
        if (ReferenceEquals(lookDeck, deck)) return;
        lookDeck = deck;
        Quaternion frame = deck != null ? deck.transform.rotation : Quaternion.identity;
        Quaternion toLocal = Quaternion.Inverse(frame);
        Vector3 heading = toLocal * playerBody.forward;
        if (heading.x * heading.x + heading.z * heading.z < .0001f)
            heading = Vector3.Cross(toLocal * playerBody.right, Vector3.up);
        lookAngles.y = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
        targetAngles = lookAngles;
        lookVelocity = Vector2.zero;
        Quaternion target = frame * Quaternion.Euler(lookAngles.x, lookAngles.y, 0f);
        deckLookOffset = Quaternion.Inverse(target) * transform.rotation;
    }

    private void ResetLook()
    {
        if (!pilotLook)
        {
            lookDeck = Deck;
            deckLookOffset = Quaternion.identity;
            Quaternion rotation = lookDeck != null
                ? Quaternion.Inverse(lookDeck.transform.rotation) * transform.rotation : transform.rotation;
            Vector3 angles = rotation.eulerAngles;
            lookAngles = new Vector2(Mathf.DeltaAngle(0f, angles.x), angles.y);
        }
        targetAngles = lookAngles;
        lookVelocity = Vector2.zero;
    }

    internal void SetPilotLook(bool enabled)
    {
        pilotLook = enabled;
        if (enabled)
        {
            transform.localRotation = Quaternion.identity;
            lookAngles = Vector2.zero;
        }
        CaptureCursorForGameplay();
    }

    public void CaptureCursorForGameplay()
    {
        lockCursorOnStart = true;
        ResetLook();
        SetCursorLocked(true);
    }

    private static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}
