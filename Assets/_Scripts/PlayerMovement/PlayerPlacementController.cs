using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(200)]
public class PlayerPlacementController : MonoBehaviour
{
    [SerializeField] private World world;
    [SerializeField] private Inventory inventory;
    private PlayerInput playerInput;
    private StructureSystem structures;
    private ItemSO equippedItem;
    private SpecialPrefabData floorEquipment;
    private int quarterTurns, lastRotationFrame = -1;

    private void Awake()
    {
        playerInput = GetComponent<PlayerInput>();
        if (world == null) world = FindFirstObjectByType<World>();
        if (inventory == null) inventory = FindFirstObjectByType<Inventory>();
        structures = FindFirstObjectByType<StructureSystem>();
    }

    private void LateUpdate()
    {
        if (inventory == null) inventory = FindFirstObjectByType<Inventory>();
        if (structures != null && structures.SelectedShip != null)
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) structures.SelectSavedShip(null);
            if (structures.SelectedShip != null && inventory != null && !inventory.IsOpen && playerInput != null &&
                !playerInput.IsGameplayInputBlocked && playerInput.TryGetReticleHit(out RaycastHit shipHit))
                structures.ShowSavedShipPreview(shipHit);
            else structures.HideBlueprintPreview();
            return;
        }
        if (structures == null) return;
        if (inventory == null || inventory.IsOpen || playerInput == null || playerInput.IsGameplayInputBlocked)
        { structures.HideBlueprintPreview(); return; }
        ItemSO item = GetPlacementItem();
        if (item == null || inventory.GetAmount(item) <= 0 ||
            (floorEquipment == null && item.placementKind != ItemPlacementKind.StructureBlueprint) ||
            !playerInput.TryGetReticleHit(out RaycastHit hit))
        { structures.HideBlueprintPreview(); return; }
        if (floorEquipment != null) structures.ShowEquipmentPreview(hit, floorEquipment, quarterTurns);
        else structures.ShowBlueprintPreview(hit, item.structureBlueprint);
    }

    private ItemSO GetPlacementItem()
    {
        ItemSO item = inventory.EquippedItem;
        if (item != equippedItem)
        {
            equippedItem = item;
            floorEquipment = item != null && item.placementKind == ItemPlacementKind.SpecialPrefab
                ? structures?.GetFloorEquipment(item.specialPrefabId) : null;
            quarterTurns = 0;
        }
        if (floorEquipment != null && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame &&
            lastRotationFrame != Time.frameCount)
        {
            quarterTurns = (quarterTurns + 1) & 3;
            lastRotationFrame = Time.frameCount;
        }
        return item;
    }

    private void OnDisable()
    {
        if (structures != null) structures.HideBlueprintPreview();
    }

    public bool TryPlaceEquippedVoxel()
    {
        if (inventory == null) inventory = FindFirstObjectByType<Inventory>();
        if (inventory == null || inventory.IsOpen || playerInput == null ||
            playerInput.IsGameplayInputBlocked) return false;
        if (structures != null && structures.SelectedShip != null)
            return playerInput.TryGetReticleHit(out RaycastHit shipHit) && structures.TryPlaceSavedShip(shipHit);
        ItemSO item = GetPlacementItem();
        if (item == null || inventory.GetAmount(item) <= 0 || item.placementKind == ItemPlacementKind.None ||
            !playerInput.TryGetReticleHit(out RaycastHit hit)) return false;

        VoxelStructure structure = hit.collider.GetComponent<StructureChunk>()?.Structure;
        bool terrain = hit.collider.GetComponent<ChunkRenderer>() != null && world != null;

        bool placed = item.placementKind switch
        {
            ItemPlacementKind.TerrainVoxel => structure != null
                ? structure.TryPlaceVoxel(hit, item.voxelType) : terrain && world.PlaceVoxel(hit, item.voxelType),
            ItemPlacementKind.SpecialPrefab => structure != null
                ? structure.TryPlacePrefab(hit, item.specialPrefabId, quarterTurns) : terrain && world.PlaceSpecialPrefab(hit, item.specialPrefabId),
            ItemPlacementKind.StructureBlueprint => structures != null && structures.TryPlaceBlueprint(hit, item.structureBlueprint),
            _ => false
        };
        if (placed && !item.unlimited) inventory.RemoveItem(item, 1);
        return placed;
    }
}
