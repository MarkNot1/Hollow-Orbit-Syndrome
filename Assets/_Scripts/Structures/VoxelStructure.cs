using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class VoxelStructure : MonoBehaviour
{
    internal static readonly List<VoxelStructure> LoadedStructures = new();
    internal static readonly Vector3Int[] FaceNormals =
        { Vector3Int.left, Vector3Int.right, Vector3Int.down, Vector3Int.up, Vector3Int.back, Vector3Int.forward };
    internal static readonly Direction[] FaceDirections =
        { Direction.left, Direction.right, Direction.down, Direction.up, Direction.backwards, Direction.forward };

    private readonly Dictionary<Vector3Int, StructureChunk> chunks = new();
    private readonly HashSet<StructureChunk> dirtyChunks = new();
    private readonly List<StructureAttachment> attachments = new();
    private List<Vector3Int> frameOrigins;
    private Material material;
    private SpecialPrefabDatabaseSO prefabDatabase;
    private Bounds localBounds;
    private bool boundsDirty = true;
    public string Id { get; private set; } = Guid.NewGuid().ToString("N");
    public bool HasMasterFrame { get; private set; }
    public int VoxelCount => chunks.Values.Sum(chunk => chunk.Voxels.Count);
    public IReadOnlyList<StructureAttachment> Attachments => attachments;
    internal event Action<StructureChunk> ChunkChanged;
    internal Rigidbody FlightBody { get; set; }
    internal Quaternion PhysicsRotation => FlightBody != null ? FlightBody.rotation : transform.rotation;
    internal Vector3 PhysicsPosition => FlightBody != null ? FlightBody.position : transform.position;
    internal Vector3 DeckVelocityAt(Vector3 position) =>
        FlightBody != null && !FlightBody.isKinematic ? FlightBody.GetPointVelocity(position) : Vector3.zero;

    private void OnEnable() => LoadedStructures.Add(this);
    private void OnDisable() => LoadedStructures.Remove(this);

    internal Bounds LocalBounds
    {
        get
        {
            if (!boundsDirty) return localBounds;
            bool first = !HasMasterFrame;
            localBounds = HasMasterFrame ? FrameBounds(Vector3Int.zero) : default;
            if (frameOrigins != null)
                foreach (Vector3Int origin in frameOrigins) localBounds.Encapsulate(FrameBounds(origin));
            foreach (StructureChunk chunk in chunks.Values)
            {
                Bounds bounds = chunk.LocalBounds;
                bounds.center += (Vector3)chunk.Origin * VoxelMetrics.Size;
                if (first) localBounds = bounds;
                else localBounds.Encapsulate(bounds);
                first = false;
            }
            boundsDirty = false;
            return localBounds;
        }
    }

    private static Bounds FrameBounds(Vector3Int origin)
    {
        float size = FrameBlueprint.Size * VoxelMetrics.Size;
        return new Bounds((Vector3)origin * VoxelMetrics.Size + Vector3.one * ((size - VoxelMetrics.Size) * .5f),
            Vector3.one * size);
    }

    public void Configure(Material voxelMaterial, SpecialPrefabDatabaseSO prefabs)
    {
        material = voxelMaterial;
        prefabDatabase = prefabs;
    }

    public VoxelType GetVoxel(Vector3Int position)
    {
        Vector3Int origin = ChunkOrigin(position);
        return chunks.TryGetValue(origin, out StructureChunk chunk) &&
               chunk.Voxels.TryGetValue(position - origin, out VoxelType type) ? type : VoxelType.Air;
    }

    public bool SetVoxel(Vector3Int position, VoxelType type)
    {
        if (IsProtectedVoxel(position)) return false;
        if (type != VoxelType.Air && !VoxelRuntimeData.IsSolid(type)) return false;
        VoxelType previous = GetVoxel(position);
        if (previous == type) return false;
        Vector3Int origin = ChunkOrigin(position);
        if (!chunks.TryGetValue(origin, out StructureChunk chunk))
        {
            GameObject child = new($"Voxels {origin}");
            child.transform.SetParent(transform, false);
            chunk = child.AddComponent<StructureChunk>();
            chunk.Initialize(this, origin, material);
            chunks.Add(origin, chunk);
        }
        if (type == VoxelType.Air)
        {
            chunk.Voxels.Remove(position - origin);
            for (int i = attachments.Count - 1; i >= 0; i--)
                if (attachments[i].Data.surfaceVoxel == position) RemoveAttachment(attachments[i]);
        }
        else chunk.Voxels[position - origin] = type;
        dirtyChunks.Add(chunk);
        foreach (Vector3Int normal in FaceNormals)
            if (chunks.TryGetValue(ChunkOrigin(position + normal), out StructureChunk neighbour))
                dirtyChunks.Add(neighbour);
        return true;
    }

    public bool IsProtectedVoxel(Vector3Int position) => HasMasterFrame && FrameBlueprint.ContainsEdge(position);

    internal void ProtectMasterFrame()
    {
        HasMasterFrame = true;
        boundsDirty = true;
    }

    internal bool ContainsFrameCell(Vector3Int cell)
    {
        if (HasMasterFrame && (uint)cell.y < FrameBlueprint.Size &&
            ShipFrameMerger.Contains(Vector3Int.zero, cell.x, cell.z)) return true;
        if (frameOrigins != null)
            foreach (Vector3Int origin in frameOrigins)
                if ((uint)(cell.y - origin.y) < FrameBlueprint.Size &&
                    ShipFrameMerger.Contains(origin, cell.x, cell.z)) return true;
        return false;
    }

    internal bool HasFrameSpace(Vector3Int offset)
    {
        int radius = FrameBlueprint.Size - 1;
        if (HasMasterFrame && ShipFrameMerger.IsNear(offset, Vector3Int.zero, radius)) return false;
        if (frameOrigins != null)
            foreach (Vector3Int origin in frameOrigins)
                if (ShipFrameMerger.IsNear(offset, origin, radius)) return false;
        return true;
    }

    internal void AttachFrame(Vector3Int offset)
    {
        (frameOrigins ??= new()).Add(offset);
        boundsDirty = true;
        ShipFrameMerger.Trim(this, frameOrigins, offset);
    }

    public void RemoveVoxel(Vector3Int cell)
    {
        if (!SetVoxel(cell, VoxelType.Air) || frameOrigins == null || (uint)cell.y >= FrameBlueprint.Size) return;
        for (int i = 0; i < frameOrigins.Count; i++)
        {
            Vector3Int origin = frameOrigins[i];
            if (!ShipFrameMerger.Contains(origin, cell.x, cell.z)) continue;
            foreach (Vector3Int edge in FrameBlueprint.EdgeCells)
                if (GetVoxel(origin + edge) != VoxelType.Air) return;
            frameOrigins.RemoveAt(i);
            boundsDirty = true;
            return;
        }
    }

    public bool TryGetHitCell(RaycastHit hit, out Vector3Int surface, out Vector3Int normal)
    {
        surface = normal = default;
        StructureChunk chunk = hit.collider != null ? hit.collider.GetComponent<StructureChunk>() : null;
        if (chunk == null || chunk.Structure != this) return false;
        Vector3 localNormal = transform.InverseTransformDirection(hit.normal);
        normal = VoxelMetrics.FaceNormal(localNormal);
        if (normal == Vector3Int.zero) return false;
        Vector3 cell = transform.InverseTransformPoint(hit.point) / VoxelMetrics.Size - (Vector3)normal * 0.01f;
        surface = Vector3Int.RoundToInt(cell);
        if (HasHitFace(chunk, surface, normal)) return true;

        // At a seam, rounding can pick the empty cell beside the face that was hit.
        Vector3Int corner = surface;
        for (int axis = 0; axis < 3; axis++)
        {
            float delta = cell[axis] - surface[axis];
            if (normal[axis] != 0 || Mathf.Abs(delta) < 0.495f) continue;
            Vector3Int adjacent = surface;
            adjacent[axis] += delta < 0f ? -1 : 1;
            if (HasHitFace(chunk, adjacent, normal)) { surface = adjacent; return true; }
            corner[axis] = adjacent[axis];
        }
        if (corner == surface || !HasHitFace(chunk, corner, normal)) return false;
        surface = corner;
        return true;
    }

    private bool HasHitFace(StructureChunk chunk, Vector3Int cell, Vector3Int normal) =>
        chunk.Voxels.TryGetValue(cell - chunk.Origin, out VoxelType type) &&
        VoxelRuntimeData.IsFaceVisible(type, GetVoxel(cell + normal));

    public bool TryPlaceVoxel(RaycastHit hit, VoxelType type)
    {
        if (!VoxelRuntimeData.IsSolid(type) || !TryGetHitCell(hit, out var surface, out var normal)) return false;
        Physics.SyncTransforms();
        Vector3Int destination = surface + normal;
        return CanOccupy(destination) && SetVoxel(destination, type);
    }

    public bool CanOccupy(Vector3Int position)
    {
        return GetVoxel(position) == VoxelType.Air && StructureSystem.IsSpaceFree(
            transform.TransformPoint((Vector3)position * VoxelMetrics.Size), transform.rotation,
            Vector3.one * (VoxelMetrics.Size * 0.5f - 0.005f), this);
    }

    internal bool TryGetFloorEquipmentPlacement(RaycastHit hit, SpecialPrefabData prefab, int turns, out BlueprintPlacement placement)
    {
        placement = default;
        if (!HasMasterFrame || !TryGetHitCell(hit, out var surface, out var normal) || normal != Vector3Int.up) return false;

        Vector3Int size = prefab.SizeInVoxels;
        Vector3 half = (Vector3)size * (VoxelMetrics.Size * .5f);
        if ((turns & 1) != 0) (size.x, size.z) = (size.z, size.x);
        Vector3 aim = transform.InverseTransformPoint(hit.point) / VoxelMetrics.Size;
        var anchor = new Vector3Int(Mathf.FloorToInt(aim.x + 1f - size.x * .5f), surface.y,
            Mathf.FloorToInt(aim.z + 1f - size.z * .5f));
        Vector3 position = transform.TransformPoint(((Vector3)anchor + new Vector3((size.x - 1) * .5f, .5f,
            (size.z - 1) * .5f)) * VoxelMetrics.Size);
        Quaternion rotation = transform.rotation * Quaternion.Euler(0, 90 * (turns & 3), 0);
        bool clear = FitsEquipmentFloor(anchor, size);
        if (clear)
        {
            Physics.SyncTransforms();
            clear = StructureSystem.IsSpaceFree(position + transform.up * half.y, rotation, half - Vector3.one * .005f);
        }
        placement = new BlueprintPlacement { structure = this, offset = anchor, position = position,
            rotation = rotation, canPlace = clear };
        return true;
    }

    private bool FitsEquipmentFloor(Vector3Int anchor, Vector3Int size)
    {
        for (int z = 0; z < size.z; z++)
        for (int x = 0; x < size.x; x++)
        {
            Vector3Int floor = anchor + new Vector3Int(x, 0, z);
            if (!VoxelRuntimeData.IsSolid(GetVoxel(floor))) return false;
            for (int y = 1; y <= size.y; y++)
                if (GetVoxel(floor + Vector3Int.up * y) != VoxelType.Air) return false;
        }
        return true;
    }

    public bool TryPlacePrefab(RaycastHit hit, string prefabId, int quarterTurns = 0)
    {
        if (prefabDatabase == null || !prefabDatabase.TryGetPrefab(prefabId, out SpecialPrefabData prefab) ||
            prefab.Prefab == null) return false;
        if (prefab.ShipFloorMounted)
        {
            RebuildMeshes();
            if (!TryGetFloorEquipmentPlacement(hit, prefab, quarterTurns, out var placement) || !placement.canPlace)
                return false;
            var equipment = SpecialVoxelManager.CreateInstance(prefab, transform, placement.offset, Vector3Int.up);
            equipment.transform.SetPositionAndRotation(placement.position, placement.rotation);
            AttachPrefab(equipment, prefab, placement.offset, Vector3Int.up);
            return true;
        }
        Physics.SyncTransforms();
        if (!TryGetHitCell(hit, out var surface, out var normal) || !CanOccupy(surface + normal)) return false;
        foreach (StructureAttachment existing in attachments)
            if (existing.Data.surfaceVoxel == surface && existing.Data.normal == normal) return false;
        RebuildMeshes();
        GameObject instance = SpecialVoxelManager.CreateInstance(prefab, transform, surface, normal);
        if (instance == null) return false;
        Bounds bounds = SpecialVoxelManager.GetLocalRenderBounds(instance);
        Physics.SyncTransforms();
        Vector3 halfSize = Vector3.Max(Vector3.one * 0.001f,
            Vector3.Scale(bounds.extents, instance.transform.localScale) - Vector3.one * 0.005f);
        if (!StructureSystem.IsSpaceFree(instance.transform.TransformPoint(bounds.center), instance.transform.rotation,
                halfSize, null, instance.transform))
        {
            instance.SetActive(false);
            Release(instance);
            return false;
        }
        AttachPrefab(instance, prefab, surface, normal);
        return true;
    }

    private void AttachPrefab(GameObject instance, SpecialPrefabData prefab, Vector3Int surface, Vector3Int normal)
    {
        StructureAttachment attachment = instance.AddComponent<StructureAttachment>();
        attachment.Data = new StructurePrefabData { id = Guid.NewGuid().ToString("N"),
            prefabId = prefab.ItemId, surfaceVoxel = surface, normal = normal };
        attachments.Add(attachment);
    }

    public bool RemoveAttachment(StructureAttachment attachment)
    {
        if (attachment == null || !attachments.Remove(attachment)) return false;
        attachment.gameObject.SetActive(false);
        Release(attachment.gameObject);
        return true;
    }

    public StructureData Capture(bool connectedOnly = true)
    {
        StructureData data = new() { id = Id, name = name, hasMasterFrame = HasMasterFrame,
            position = transform.position, rotation = transform.rotation,
            frameOrigins = connectedOnly || frameOrigins == null ? frameOrigins : new(frameOrigins) };
        foreach (var chunk in chunks.Values)
            foreach (var voxel in chunk.Voxels)
                data.voxels.Add(new StructureVoxelData(chunk.Origin + voxel.Key, voxel.Value));
        HashSet<Vector3Int> connected = null;
        if (connectedOnly) data = data.ConnectedCopy(out connected);
        if (!connectedOnly) data.voxels.Sort((a, b) => ComparePosition(a.position, b.position));
        foreach (StructureAttachment attachment in attachments)
            if (!connectedOnly || connected.Contains(attachment.Data.surfaceVoxel)) data.prefabs.Add(attachment.Capture());
        return data;
    }

    public Bounds WorldBounds()
    {
        Bounds bounds = new(transform.position, Vector3.zero);
        // Chunk bounds are conservative and cheap; a ship stays loaded until all of it leaves.
        foreach (StructureChunk chunk in chunks.Values)
            for (int corner = 0; corner < 8; corner++)
                bounds.Encapsulate(transform.TransformPoint(((Vector3)chunk.Origin + new Vector3(
                    (corner & 1) == 0 ? -0.5f : StructureChunk.Size - 0.5f,
                    (corner & 2) == 0 ? -0.5f : StructureChunk.Size - 0.5f,
                    (corner & 4) == 0 ? -0.5f : StructureChunk.Size - 0.5f)) * VoxelMetrics.Size));
        return bounds;
    }

    public void Restore(StructureData data)
    {
        if (chunks.Count != 0 || attachments.Count != 0) throw new InvalidOperationException("Restore requires an empty structure.");
        StructureSystem.Validate(data, prefabDatabase);
        Id = string.IsNullOrWhiteSpace(data.id) ? Guid.NewGuid().ToString("N") : data.id;
        name = data.name;
        transform.SetPositionAndRotation(data.position, data.rotation.normalized);
        foreach (var voxel in data.voxels) SetVoxel(voxel.position, voxel.type);
        HasMasterFrame = data.hasMasterFrame;
        frameOrigins = data.frameOrigins == null ? null : new(data.frameOrigins);
        RebuildMeshes();
        foreach (StructurePrefabData record in data.prefabs)
        {
            prefabDatabase.TryGetPrefab(record.prefabId, out SpecialPrefabData prefab);
            GameObject instance = SpecialVoxelManager.CreateInstance(prefab, transform, record.surfaceVoxel, record.normal);
            instance.transform.SetLocalPositionAndRotation(record.position, record.rotation.normalized);
            instance.transform.localScale = record.scale;
            StructureAttachment attachment = instance.AddComponent<StructureAttachment>();
            attachment.Data = record;
            attachments.Add(attachment);
            if (!string.IsNullOrEmpty(record.state))
            {
                IStructurePrefabState state = instance.GetComponent<IStructurePrefabState>();
                if (state == null) throw new InvalidOperationException($"Prefab '{record.prefabId}' cannot restore its saved state.");
                state.RestoreState(record.state);
            }
        }
    }

    private void LateUpdate() => RebuildMeshes();

    public void RebuildMeshes()
    {
        if (dirtyChunks.Count == 0) return;
        foreach (StructureChunk chunk in dirtyChunks)
        {
            ChunkChanged?.Invoke(chunk);
            if (chunk.Voxels.Count == 0)
            {
                chunks.Remove(chunk.Origin);
                chunk.gameObject.SetActive(false);
                Release(chunk.gameObject);
            }
            else chunk.Rebuild();
        }
        dirtyChunks.Clear();
        boundsDirty = true;
    }

    internal static Vector3Int ChunkOrigin(Vector3Int p) => new(
        Mathf.FloorToInt((float)p.x / StructureChunk.Size) * StructureChunk.Size,
        Mathf.FloorToInt((float)p.y / StructureChunk.Size) * StructureChunk.Size,
        Mathf.FloorToInt((float)p.z / StructureChunk.Size) * StructureChunk.Size);

    internal static int ComparePosition(Vector3Int a, Vector3Int b)
    {
        int x = a.x.CompareTo(b.x);
        if (x != 0) return x;
        int y = a.y.CompareTo(b.y);
        return y != 0 ? y : a.z.CompareTo(b.z);
    }

    public static void Release(UnityEngine.Object value)
    {
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }

    public void Unload()
    {
        gameObject.SetActive(false);
        foreach (StructureChunk chunk in chunks.Values) chunk.ReleaseMesh();
        Release(gameObject);
    }
}
