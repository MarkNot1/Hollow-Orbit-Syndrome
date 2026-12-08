using UnityEngine;

public class PlayerMovement : MonoBehaviour
{
    [SerializeField]
    private Rigidbody rb;

    [SerializeField]
    private float playerSpeed = 5.0f, playerRunSpeed = 8;
    [SerializeField]
    private float jumpHeight = 1.0f;
    [SerializeField]
    private float gravityValue = -9.81f;
    [SerializeField]
    private float flySpeed = 2;

    private Vector3 playerVelocity;

    [Header("Grounded check parameters:")]
    [SerializeField]
    [Tooltip("How far below the probe we search for surfaces (meters). Long casts can hit geometry far below; see Ground snap distance.")]
    private float rayDistance = 0.35f;
    [SerializeField]
    [Tooltip("Start the cast slightly above the collider bottom to avoid starting inside floor mesh.")]
    private float groundProbeSkin = 0.06f;
    [SerializeField]
    [Tooltip("Only treat as grounded (via ray) if the closest hit is within this distance from the probe origin. Keep small so we do not \"rest\" in mid-air.")]
    private float groundSnapDistance = 0.14f;
    [field: SerializeField]
    public bool IsGrounded { get; private set; }
    private PhysicsMaterial glideMaterial;
    private Collider selfCollider;
    /// <summary>Set during the last physics step if a solid contact supports the player from below.</summary>
    private bool physicsGroundedLatch;
    private static readonly RaycastHit[] GroundHits = new RaycastHit[12];
    internal VoxelStructure Deck { get; private set; }
    private Vector3 deckUp, deckVelocity;
    private float deckProbeRange;
    private bool jumpingFromDeck;
    private float ProbeSkin => Mathf.Max(.01f, groundProbeSkin);

    private void Awake()
    {
        if (rb == null)
            rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.useGravity = false; // we apply gravity in HandleGravity to match previous behaviour
            rb.freezeRotation = true;   // prevent tipping over
            rb.interpolation = RigidbodyInterpolation.Interpolate; // smoother movement
        }

        selfCollider = GetComponent<Collider>();
        float jumpRise = jumpHeight * jumpHeight / (2f * Mathf.Max(.01f, -gravityValue));
        deckProbeRange = Mathf.Max(FrameBlueprint.Size * VoxelMetrics.Size, jumpRise + groundSnapDistance);
        if (selfCollider != null)
        {
            glideMaterial = new PhysicsMaterial("PlayerGlide")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            selfCollider.sharedMaterial = glideMaterial;
        }
    }

    private void OnEnable()
    {
        if (rb != null && selfCollider != null) ShipContactResponse.SetPlayer(rb, selfCollider, true);
    }

    private void OnDisable()
    {
        if (rb != null && selfCollider != null) ShipContactResponse.SetPlayer(rb, selfCollider, false);
    }

    /// <summary>
    /// Call from <see cref="FixedUpdate"/> before jump/gravity so <see cref="IsGrounded"/> matches this physics step.
    /// Any non-trigger collider below the feet counts as ground (full layer mask).
    /// </summary>
    public void RefreshGroundState()
    {
        bool fromPhysics = physicsGroundedLatch;
        physicsGroundedLatch = false;
        VoxelStructure previous = Deck;
        if (RefreshDeckGroundState(previous)) return;
        if (Deck != null) SetDeck(null);
        foreach (VoxelStructure ship in VoxelStructure.LoadedStructures)
            if (ship != previous && RefreshDeckGroundState(ship)) return;
        IsGrounded = ComputeGrounded() || fromPhysics;
    }

    private bool RefreshDeckGroundState(VoxelStructure ship)
    {
        if (ship == null || !ship.isActiveAndEnabled || !ship.HasMasterFrame || rb == null) return false;
        Vector3 position = rb.position;
        Quaternion rotation = ship.PhysicsRotation;
        Quaternion toLocal = Quaternion.Inverse(rotation);
        Vector3 origin = ship.PhysicsPosition;
        Vector3 local = toLocal * (position - origin);
        Bounds bounds = ship.LocalBounds;
        Vector3 min = bounds.min, max = bounds.max;
        if (local.x < min.x || local.x > max.x || local.z < min.z || local.z > max.z ||
            local.y < min.y || local.y > max.y + deckProbeRange + FrameBlueprint.Size * VoxelMetrics.Size) return false;

        bool hasFloor = FindDeckFloor(ship, new Pose(position, rb.rotation), out float distance, out Vector3 feet, deckProbeRange);
        // A missing floor voxel inside a bay is airborne space on the ship.
        if (!hasFloor)
        {
            Vector3Int footCell = Vector3Int.RoundToInt(toLocal * (feet - origin) / VoxelMetrics.Size);
            Vector3Int bodyCell = Vector3Int.RoundToInt(local / VoxelMetrics.Size);
            if (!ship.ContainsFrameCell(footCell) && !ship.ContainsFrameCell(bodyCell)) return false;
        }

        if (Deck != ship) SetDeck(ship);
        deckUp = rotation * Vector3.up;
        deckVelocity = ship.DeckVelocityAt(position);
        float relativeVertical = Vector3.Dot(rb.linearVelocity - deckVelocity, deckUp);
        jumpingFromDeck &= relativeVertical > 0f;
        IsGrounded = hasFloor && !jumpingFromDeck && distance <= ProbeSkin + 2f * Physics.defaultContactOffset;
        playerVelocity.y = IsGrounded ? 0f : relativeVertical;
        return true;
    }

    internal void SetDeck(VoxelStructure ship)
    {
        Deck = ship;
        playerVelocity = Vector3.zero;
        jumpingFromDeck = false;
        physicsGroundedLatch = false;
    }

    internal bool FindDeckFloor(VoxelStructure ship, Pose pose, out float distance, out Vector3 feet, float range = .6f)
    {
        distance = range;
        feet = pose.position;
        if (selfCollider is not CapsuleCollider capsule) return false;
        Vector3 scale = transform.lossyScale;
        Vector3 up = ship.PhysicsRotation * Vector3.up;
        feet += pose.rotation * Vector3.Scale(capsule.center, scale) - up * (capsule.height * Mathf.Abs(scale.y) * .5f);
        Vector3 origin = feet + up * ProbeSkin;
        int count = Physics.RaycastNonAlloc(origin, -up, GroundHits, distance, ~0, QueryTriggerInteraction.Ignore);
        Collider floor = null;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = GroundHits[i];
            if (hit.collider == selfCollider || hit.distance >= distance || Vector3.Dot(hit.normal, up) < .5f) continue;
            floor = hit.collider;
            distance = hit.distance;
        }
        return floor != null && floor.transform.IsChildOf(ship.transform);
    }

    private void OnCollisionStay(Collision collision)
    {
        if (collision.collider == null || collision.collider.isTrigger)
            return;
        if (selfCollider != null && collision.collider == selfCollider)
            return;

        for (int i = 0; i < collision.contactCount; i++)
        {
            Vector3 n = collision.GetContact(i).normal;
            if (Vector3.Dot(n, Vector3.up) > 0.25f)
            {
                physicsGroundedLatch = true;
                return;
            }
        }
    }

    private bool ComputeGrounded()
    {
        const int mask = ~0;

        if (selfCollider == null)
            return Physics.Raycast(transform.position, Vector3.down, rayDistance, mask, QueryTriggerInteraction.Ignore);

        float skin = Mathf.Max(0.01f, groundProbeSkin);
        Vector3 origin = new Vector3(selfCollider.bounds.center.x, selfCollider.bounds.min.y + skin, selfCollider.bounds.center.z);
        float maxDist = skin + rayDistance;

        int n = Physics.RaycastNonAlloc(origin, Vector3.down, GroundHits, maxDist, mask, QueryTriggerInteraction.Ignore);
        float closest = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = GroundHits[i];
            Collider c = h.collider;
            if (c == null || c == selfCollider || c.isTrigger)
                continue;
            if (h.distance < closest)
                closest = h.distance;
        }

        return closest <= groundSnapDistance;
    }

    private Vector3 GetMovementDirection(Vector3 movementInput)
    {
        return transform.right * movementInput.x + transform.forward * movementInput.z;
    }

    public void Fly(Vector3 movementInput, bool ascendInput, bool descendInput)
    {
        if (rb == null) return;

        Vector3 movementDirection = GetMovementDirection(movementInput);

        if (ascendInput)
            movementDirection += Vector3.up * flySpeed;
        else if (descendInput)
            movementDirection -= Vector3.up * flySpeed;

        rb.linearVelocity = movementDirection * playerSpeed;
    }

    public void Walk(Vector3 movementInput, bool runningInput)
    {
        if (rb == null) return;

        Vector3 movementDirection = GetMovementDirection(movementInput);
        float speed = runningInput ? playerRunSpeed : playerSpeed;
        Vector3 horizontalVelocity = movementDirection * speed;

        rb.linearVelocity = Deck != null
            ? deckVelocity + Vector3.ProjectOnPlane(horizontalVelocity, deckUp) + deckUp * playerVelocity.y
            : new Vector3(horizontalVelocity.x, playerVelocity.y, horizontalVelocity.z);
    }

    public void HandleGravity(bool isJumping)
    {
        if (rb == null) return;

        if (isJumping && IsGrounded)
        {
            AddJumpForce();
            if (Deck != null)
            {
                jumpingFromDeck = true;
                IsGrounded = false;
            }
        }

        // When supported, do not apply gravity — a tiny downward vy each frame was fighting the solver and caused hover / slow settle.
        if (IsGrounded && playerVelocity.y <= 0f)
            playerVelocity.y = 0f;
        else
            ApplyGravityForce();

        Vector3 vel = rb.linearVelocity;
        rb.linearVelocity = Deck != null
            ? deckVelocity + Vector3.ProjectOnPlane(vel - deckVelocity, deckUp) + deckUp * playerVelocity.y
            : new Vector3(vel.x, playerVelocity.y, vel.z);
    }

    private void AddJumpForce()
    {
        playerVelocity.y = jumpHeight;
    }

    private void ApplyGravityForce()
    {
        playerVelocity.y += gravityValue * Time.fixedDeltaTime;
        playerVelocity.y = Mathf.Clamp(playerVelocity.y, gravityValue, 10);
    }

    private void OnDrawGizmos()
    {
        Collider c = selfCollider != null ? selfCollider : GetComponent<Collider>();
        if (c != null)
        {
            float skin = Mathf.Max(0.01f, groundProbeSkin);
            Vector3 o = new Vector3(c.bounds.center.x, c.bounds.min.y + skin, c.bounds.center.z);
            float castLen = skin + rayDistance;
            Gizmos.color = Color.yellow;
            Gizmos.DrawRay(o, Vector3.down * castLen);
            Gizmos.color = Color.green;
            Gizmos.DrawRay(o, Vector3.down * Mathf.Min(castLen, groundSnapDistance));
        }
        else
            Gizmos.DrawRay(transform.position, Vector3.down * rayDistance);
    }
}
