using UnityEngine;

[DisallowMultipleComponent]
public sealed class PilotSeat : MonoBehaviour, IPlayerInteractable
{
    [SerializeField] private Vector3 seatedPosition = new(0f, .65f, -.23f);

    private ShipFlight flight;
    private PlayerInput input;
    private Character character;
    private PlayerMovement movement;
    private PlayerCamera playerCamera;
    private Rigidbody playerBody;
    private CapsuleCollider capsule;
    private RigidbodyInterpolation interpolation;
    private Pose exitPose;
    private Quaternion exitLook;

    public SpecialPrefabInteractionType InteractionType => SpecialPrefabInteractionType.Activate;
    public string InteractionPrompt => "Pilot ship";

    public bool TryActivate(GameObject interactor)
    {
        if (!Application.isPlaying || !isActiveAndEnabled || flight != null || interactor == null ||
            GetComponentInParent<VoxelStructure>() is not { HasMasterFrame: true } ship ||
            !interactor.TryGetComponent(out PlayerInput playerInput) || playerInput.IsGameplayInputBlocked ||
            !interactor.TryGetComponent(out Character playerCharacter) || !playerCharacter.isActiveAndEnabled ||
            !interactor.TryGetComponent(out PlayerMovement playerMovement) ||
            !interactor.TryGetComponent(out Rigidbody body) || body.isKinematic ||
            !interactor.TryGetComponent(out CapsuleCollider playerCapsule) || !playerCapsule.enabled) return false;

        if (!ship.TryGetComponent(out ShipFlight controller))
            controller = ship.gameObject.AddComponent<ShipFlight>();
        if (!controller.TryStart(this, playerInput, ship)) return false;

        flight = controller;
        input = playerInput;
        character = playerCharacter;
        movement = playerMovement;
        playerCamera = interactor.GetComponentInChildren<PlayerCamera>();
        playerBody = body;
        capsule = playerCapsule;
        interpolation = body.interpolation;
        exitPose = new(transform.InverseTransformPoint(body.position), Quaternion.Inverse(transform.rotation) * body.rotation);

        input.SetGameplayInputBlocked(true, this);
        input.OnInteract += TryExit;
        input.OnCancel += TryExit;
        character.enabled = false;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
        body.interpolation = RigidbodyInterpolation.None;
        body.isKinematic = true;
        capsule.enabled = false;
        UpdatePilotPose();
        if (playerCamera != null)
        {
            exitLook = playerCamera.transform.localRotation;
            playerCamera.SetPilotLook(true);
        }
        return true;
    }

    internal void UpdatePilotPose()
    {
        if (input == null || !input.isActiveAndEnabled)
        {
            Exit();
            return;
        }
        playerBody.transform.SetPositionAndRotation(transform.TransformPoint(seatedPosition), transform.rotation);
    }

    private void TryExit()
    {
        // Check the boarding spot in its new position before returning control to the player.
        VoxelStructure deck = flight.Hull;
        Vector3 up = deck.PhysicsRotation * Vector3.up;
        Pose pose = GetExitPose(up);
        Physics.SyncTransforms();
        if (!movement.FindDeckFloor(deck, pose, out _, out _))
        {
            deck = null;
            up = Vector3.up;
            pose = GetExitPose(up);
        }
        Vector3 scale = playerBody.transform.lossyScale;
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float halfSegment = Mathf.Max(0f, capsule.height * Mathf.Abs(scale.y) * .5f - radius);
        Vector3 center = pose.position + pose.rotation * Vector3.Scale(capsule.center, scale);
        Vector3 segment = up * halfSegment;
        if (!Physics.CheckCapsule(center - segment, center + segment, radius * .95f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) Dismount(pose, deck);
    }

    private void OnDisable() => Exit();

    private Pose GetExitPose(Vector3 up)
    {
        Quaternion heading = transform.rotation * exitPose.rotation;
        Vector3 forward = Vector3.ProjectOnPlane(heading * Vector3.forward, up);
        if (forward.sqrMagnitude < .0001f) forward = Vector3.Cross(heading * Vector3.right, up);
        return new Pose(transform.TransformPoint(exitPose.position), Quaternion.LookRotation(forward, up));
    }

    internal void Exit()
    {
        if (flight != null) Dismount(GetExitPose(Vector3.up), null);
    }

    private void Dismount(Pose pose, VoxelStructure deck)
    {
        if (flight == null) return;
        ShipFlight controller = flight;
        flight = null;
        controller.StopPiloting(this);
        if (input != null)
        {
            input.OnInteract -= TryExit;
            input.OnCancel -= TryExit;
            input.SetGameplayInputBlocked(false, this);
        }
        if (playerBody != null)
        {
            playerBody.transform.SetPositionAndRotation(pose.position, pose.rotation);
            playerBody.position = pose.position;
            playerBody.rotation = pose.rotation;
            playerBody.isKinematic = false;
            movement.SetDeck(deck);
            playerBody.linearVelocity = deck != null ? deck.DeckVelocityAt(pose.position) : Vector3.zero;
            playerBody.interpolation = interpolation;
            capsule.enabled = true;
            character.enabled = true;
            if (playerCamera != null)
            {
                playerCamera.transform.localRotation = exitLook;
                playerCamera.SetPilotLook(false);
            }
        }
        playerBody = null;
        capsule = null;
        character = null;
        movement = null;
        playerCamera = null;
        input = null;
    }
}
