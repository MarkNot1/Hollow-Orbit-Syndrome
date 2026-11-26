using System;
using System.Collections.Generic;
using UnityEngine;

internal static class ShipFrameMerger
{
    private const int Size = FrameBlueprint.Size;
    private const int Last = Size - 1;
    internal static bool IsNear(Vector3Int a, Vector3Int b, int radius) =>
        Mathf.Abs(a.x - b.x) <= radius && Mathf.Abs(a.z - b.z) <= radius;

    internal static bool Contains(Vector3Int origin, int x, int z) =>
        (uint)(x - origin.x) < Size && (uint)(z - origin.z) < Size;

    internal static void Trim(VoxelStructure ship, List<Vector3Int> frames, Vector3Int added)
    {
        // Only neighbors of the new footprint can change. Their coverage tests need one more frame's reach.
        Span<Vector3Int> nearby = stackalloc Vector3Int[25]; // Non-overlapping 6x6 frames in a 30x30 area.
        int count = 0;
        if (ship.HasMasterFrame && IsNear(Vector3Int.zero, added, 2 * Size)) nearby[count++] = Vector3Int.zero;
        foreach (Vector3Int origin in frames)
            if (IsNear(origin, added, 2 * Size)) nearby[count++] = origin;
        if (count < 2) return;
        nearby = nearby[..count];

        var removed = new HashSet<Vector3Int>();
        foreach (Vector3Int origin in nearby)
        {
            if (!IsNear(origin, added, Size) || (ship.HasMasterFrame && origin == Vector3Int.zero)) continue;
            foreach (Vector3Int edge in FrameBlueprint.EdgeCells)
            {
                Vector3Int cell = origin + edge;
                if (!KeepEdge(cell, edge, nearby) && ship.GetVoxel(cell) == VoxelType.Dark_Ship_Metal)
                    removed.Add(cell);
            }
        }
        foreach (StructureAttachment attachment in ship.Attachments)
        {
            Vector3Int anchor = attachment.Data.surfaceVoxel;
            removed.Remove(anchor);
            foreach (Vector3Int face in VoxelStructure.FaceNormals) removed.Remove(anchor + face);
        }
        if (removed.Count == 0) return;
        if (!KeepsConnections(ship, removed))
        {
            removed.RemoveWhere(cell => SupportsCustomVoxel(ship, cell));
            if (!KeepsConnections(ship, removed)) return;
        }
        foreach (Vector3Int cell in removed) ship.SetVoxel(cell, VoxelType.Air);
    }

    internal static bool KeepEdge(Vector3Int cell, Vector3Int edge, ReadOnlySpan<Vector3Int> frames)
    {
        int x = cell.x, z = cell.z;
        int dx = edge.x == 0 ? -1 : edge.x == Last ? 1 : 0;
        int dz = edge.z == 0 ? -1 : edge.z == Last ? 1 : 0;
        bool xCovered = dx != 0 && Covered(frames, x + dx, z);
        bool zCovered = dz != 0 && Covered(frames, x, z + dz);
        if (edge.y != 0 && edge.y != Last)
            return (!xCovered && !zCovered) || Covered(frames, x + dx, z + dz) != (xCovered && zCovered);

        // Keep a short step across staggered seams so the top and bottom rails stay face-connected.
        return (dx != 0 && (!xCovered || !Covered(frames, x + dx, z - 1) || !Covered(frames, x + dx, z + 1)))
            || (dz != 0 && (!zCovered || !Covered(frames, x - 1, z + dz) || !Covered(frames, x + 1, z + dz)));
    }

    private static bool Covered(ReadOnlySpan<Vector3Int> frames, int x, int z)
    {
        foreach (Vector3Int origin in frames)
            if (Contains(origin, x, z)) return true;
        return false;
    }

    private static bool SupportsCustomVoxel(VoxelStructure ship, Vector3Int cell)
    {
        foreach (Vector3Int face in VoxelStructure.FaceNormals)
        {
            Vector3Int next = cell + face;
            if (ship.GetVoxel(next) is not (VoxelType.Air or VoxelType.Dark_Ship_Metal) && !ship.IsProtectedVoxel(next))
                return true;
        }
        return false;
    }

    private static bool KeepsConnections(VoxelStructure ship, HashSet<Vector3Int> removed)
    {
        // If the remaining voxels around the cut can still reach each other, nothing else can be severed.
        var remaining = new HashSet<Vector3Int>();
        Vector3Int start = default;
        foreach (Vector3Int cell in removed)
            foreach (Vector3Int face in VoxelStructure.FaceNormals)
            {
                Vector3Int next = cell + face;
                if (!removed.Contains(next) && ship.GetVoxel(next) != VoxelType.Air && remaining.Add(next)) start = next;
            }
        if (remaining.Count <= 1) return true;

        var visited = new HashSet<Vector3Int> { start };
        var queue = new Queue<Vector3Int>();
        queue.Enqueue(start);
        remaining.Remove(start);
        while (queue.Count > 0 && remaining.Count > 0)
        {
            Vector3Int cell = queue.Dequeue();
            foreach (Vector3Int face in VoxelStructure.FaceNormals)
            {
                Vector3Int next = cell + face;
                if (removed.Contains(next) || ship.GetVoxel(next) == VoxelType.Air || !visited.Add(next)) continue;
                remaining.Remove(next);
                queue.Enqueue(next);
            }
        }
        return remaining.Count == 0;
    }
}
