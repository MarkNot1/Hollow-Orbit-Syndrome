using System.Collections.Generic;
using UnityEngine;

internal sealed class ShipFlightColliders
{
    private readonly Dictionary<MeshCollider, List<BoxCollider>> replacements = new();
    private readonly HashSet<Vector3Int> remaining = new();
    private readonly PhysicsMaterial hullContact = new("Ship hull contact")
    {
        staticFriction = .25f,
        dynamicFriction = .15f,
        bounciness = 0f,
        bounceCombine = PhysicsMaterialCombine.Minimum
    };

    public ShipFlightColliders(VoxelStructure ship)
    {
        // Dynamic rigidbodies need primitive or convex colliders. Preserve the hull's open spaces.
        foreach (MeshCollider mesh in ship.GetComponentsInChildren<MeshCollider>())
        {
            if (!mesh.enabled || mesh.convex) continue;
            if (mesh.TryGetComponent(out StructureChunk chunk))
                Refresh(chunk);
            else if (mesh.sharedMesh != null)
                AddBox(Replace(mesh), mesh.gameObject, mesh.sharedMesh.bounds.center, mesh.sharedMesh.bounds.size);
        }
    }

    public void Refresh(StructureChunk chunk)
    {
        MeshCollider mesh = chunk.GetComponent<MeshCollider>();
        if (chunk.Voxels.Count == 0)
        {
            replacements.Remove(mesh);
            return;
        }

        List<BoxCollider> boxes = Replace(mesh);
        remaining.UnionWith(chunk.Voxels.Keys);
        foreach (Vector3Int start in chunk.Voxels.Keys)
        {
            if (!remaining.Contains(start)) continue;
            Vector3Int end = start + Vector3Int.one;
            while (remaining.Contains(new Vector3Int(end.x, start.y, start.z))) end.x++;
            while (Contains(remaining, new Vector3Int(start.x, start.y, end.z), end + Vector3Int.forward)) end.z++;
            while (Contains(remaining, new Vector3Int(start.x, end.y, start.z), end + Vector3Int.up)) end.y++;

            for (int y = start.y; y < end.y; y++)
            for (int z = start.z; z < end.z; z++)
            for (int x = start.x; x < end.x; x++)
                remaining.Remove(new Vector3Int(x, y, z));

            Vector3 center = ((Vector3)(start + end - Vector3Int.one)) * (.5f * VoxelMetrics.Size);
            AddBox(boxes, chunk.gameObject, center, (Vector3)(end - start) * VoxelMetrics.Size);
        }
    }

    private List<BoxCollider> Replace(MeshCollider mesh)
    {
        mesh.enabled = false;
        if (!replacements.TryGetValue(mesh, out var boxes)) replacements.Add(mesh, boxes = new());
        else RemoveBoxes(boxes);
        return boxes;
    }

    private static bool Contains(HashSet<Vector3Int> cells, Vector3Int start, Vector3Int end)
    {
        for (int y = start.y; y < end.y; y++)
        for (int z = start.z; z < end.z; z++)
        for (int x = start.x; x < end.x; x++)
            if (!cells.Contains(new Vector3Int(x, y, z))) return false;
        return true;
    }

    private void AddBox(List<BoxCollider> boxes, GameObject owner, Vector3 center, Vector3 size)
    {
        BoxCollider box = owner.AddComponent<BoxCollider>();
        box.center = center;
        box.size = size;
        box.sharedMaterial = hullContact;
        box.hasModifiableContacts = true;
        boxes.Add(box);
    }

    private static void RemoveBoxes(List<BoxCollider> boxes)
    {
        foreach (BoxCollider box in boxes)
        {
            if (box == null) continue;
            box.enabled = false;
            VoxelStructure.Release(box);
        }
        boxes.Clear();
    }

    public void Restore()
    {
        foreach (var (mesh, boxes) in replacements)
        {
            RemoveBoxes(boxes);
            if (mesh != null) mesh.enabled = true;
        }
        VoxelStructure.Release(hullContact);
    }
}
