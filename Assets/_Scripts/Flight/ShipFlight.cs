using UnityEngine;

[DefaultExecutionOrder(-5)]
[DisallowMultipleComponent]
public sealed class ShipFlight : MonoBehaviour
{
    private const float ForwardSpeed = 8f;
    private const float TurnSpeed = 1.2f;
    private const float TurnResponse = 10f;
    private const float IdleSteering = .18f;
    private const float ReboundImpactSpeed = .7f;
    private const float DriftSpeed = 1.25f;
    private const float GravityScale = .1f;
    private const float Drag = .65f;
    private const float ClimbResponse = 3f;

    private PilotSeat seat;
    private PlayerInput input;
    private Rigidbody body;
    private VoxelStructure hull;
    private ShipFlightColliders colliders;
    private Vector3 incomingVelocity;
    private bool supported, hullChanged;
    public bool IsPiloted => seat != null;
    internal VoxelStructure Hull => hull;

    internal bool TryStart(PilotSeat pilotSeat, PlayerInput playerInput, VoxelStructure ship)
    {
        if (IsPiloted) return false;

        if (colliders == null)
        {
            ship.RebuildMeshes();
            colliders = new ShipFlightColliders(ship);
            hull = ship;
            hull.ChunkChanged += RefreshHull;
            if (!TryGetComponent(out body))
                body = gameObject.AddComponent<Rigidbody>();
            hull.FlightBody = body;
            ShipContactResponse.SetShip(body, true);
            body.useGravity = false;
            body.constraints = RigidbodyConstraints.None;
            body.angularDamping = 2f;
            body.maxDepenetrationVelocity = 2f;
            body.solverIterations = 10;
            body.solverVelocityIterations = 3;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = false;
            hullChanged = true;
        }
        seat = pilotSeat;
        input = playerInput;
        enabled = true;
        body.WakeUp();
        return true;
    }

    private void FixedUpdate()
    {
        if (body == null) return;
        if (hullChanged) LimitHullRotation();
        bool onSurface = supported;
        supported = false;
        Vector3 velocity = incomingVelocity = body.linearVelocity;
        if (!IsPiloted && body.IsSleeping()) return;
        if (!IsPiloted || input == null || !input.isActiveAndEnabled)
        {
            body.AddForce((Vector3.ClampMagnitude(velocity, DriftSpeed) - velocity) * Drag, ForceMode.Acceleration);
            return;
        }

        Quaternion heading = body.rotation * seat.transform.localRotation;
        var (turn, throttle) = input.ReadShipControls();
        Vector3 turnAxis = onSurface && Mathf.Abs(throttle) < .01f ? Vector3.up * turn.y : heading * turn;
        float authority = Mathf.Lerp(IdleSteering, 1f, velocity.magnitude / ForwardSpeed);
        Vector3 steering = turnAxis * (TurnSpeed * authority) - body.angularVelocity;
        body.AddTorque(Vector3.ClampMagnitude(steering * TurnResponse, TurnResponse * authority), ForceMode.Acceleration);
        Vector3 gravity = Physics.gravity;
        Vector3 correction = heading * Vector3.forward * (throttle * ForwardSpeed) - velocity;
        // Respond faster to climb and dive commands while keeping momentum in turns.
        Vector3 vertical = Vector3.Project(correction, gravity);
        body.AddForce(correction * Drag + vertical * (ClimbResponse - Drag) +
            gravity * (GravityScale * (1f - Mathf.Abs(throttle))), ForceMode.Acceleration);
    }

    private void RefreshHull(StructureChunk chunk)
    {
        colliders.Refresh(chunk);
        hullChanged = true;
    }

    private void LimitHullRotation()
    {
        Bounds bounds = hull.LocalBounds;
        Vector3 offset = bounds.center - body.centerOfMass;
        Vector3 reach = bounds.extents + new Vector3(Mathf.Abs(offset.x), Mathf.Abs(offset.y), Mathf.Abs(offset.z));
        // Limit the distance a hull corner can swing in one physics step.
        body.maxAngularVelocity = Mathf.Min(1.5f, .25f * VoxelMetrics.Size / (reach.magnitude * Time.fixedDeltaTime));
        hullChanged = false;
    }

    private void OnCollisionEnter(Collision collision) => ResolveHullContact(collision);
    private void OnCollisionStay(Collision collision) => ResolveHullContact(collision);

    private void ResolveHullContact(Collision collision)
    {
        Rigidbody other = collision.rigidbody;
        if (ShipContactResponse.IsPlayer(other)) return;
        Vector3 otherVelocity = other != null ? other.linearVelocity : Vector3.zero;
        Vector3 velocity = body.linearVelocity;
        bool impact = false;
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            if (contact.normal.y > .55f && contact.separation < .025f) supported = true;
            if (Vector3.Dot(incomingVelocity - otherVelocity, contact.normal) > -ReboundImpactSpeed) continue;
            float rebound = Vector3.Dot(velocity - otherVelocity, contact.normal);
            if (rebound > 0f) velocity -= contact.normal * rebound;
            impact = true;
        }
        if (!impact) return;
        body.linearVelocity = velocity;
        body.angularVelocity *= .2f;
    }

    private void LateUpdate()
    {
        if (seat != null) seat.UpdatePilotPose();
    }

    internal void StopPiloting(PilotSeat pilot)
    {
        if (seat != pilot) return;
        if (pilot != null) body.linearVelocity = Vector3.ProjectOnPlane(body.linearVelocity, Physics.gravity);
        seat = null;
        input = null;
    }

    private void OnDisable()
    {
        if (colliders == null) return;
        PilotSeat pilot = seat;
        StopPiloting(pilot);
        if (hull != null) hull.ChunkChanged -= RefreshHull;
        ShipContactResponse.SetShip(body, false);
        body.isKinematic = true;
        body.interpolation = RigidbodyInterpolation.None;
        colliders.Restore();
        colliders = null;
        if (pilot != null) pilot.Exit();
    }
}
