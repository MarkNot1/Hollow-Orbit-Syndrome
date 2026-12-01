using System;
using System.Collections.Generic;
using UnityEngine;

internal static class ShipFloor
{
    internal static void Fill(StructureData ship, ReadOnlySpan<Vector3Int> frames, HashSet<Vector3Int> occupied)
    {
        var voxels = ship.voxels;
        int size = FrameBlueprint.Size;
        int existing = 0;
        for (int i = 0; i < voxels.Count; i++)
        {
            Vector3Int cell = voxels[i].position;
            occupied.Add(cell);
            if (cell.y == 0) existing++;
        }
        voxels.Capacity = Math.Max(voxels.Capacity, voxels.Count + frames.Length * size * size - existing);
        foreach (Vector3Int frame in frames)
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            Vector3Int cell = frame + new Vector3Int(x, 0, z);
            if (occupied.Add(cell)) voxels.Add(new StructureVoxelData(cell, VoxelType.Ship_Metal));
        }
    }
}
