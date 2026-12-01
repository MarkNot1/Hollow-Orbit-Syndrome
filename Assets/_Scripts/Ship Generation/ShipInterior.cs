using System;
using System.Collections.Generic;
using UnityEngine;

internal static class ShipInterior
{
    internal static void Build(StructureData ship, HashSet<Vector3Int> occupied = null, uint seed = 0)
    {
        int count = ship.frameOrigins.Count + 1;
        Span<Vector3Int> frames = count <= 64 ? stackalloc Vector3Int[count] : new Vector3Int[count];
        frames[0] = Vector3Int.zero;
        for (int i = 1; i < count; i++)
        {
            frames[i] = ship.frameOrigins[i - 1];
            seed = unchecked((seed ^ (uint)frames[i].GetHashCode()) * 16777619u);
        }
        occupied ??= new HashSet<Vector3Int>(ship.voxels.Count + count * FrameBlueprint.Size * FrameBlueprint.Size);
        ShipFloor.Fill(ship, frames, occupied);
        var (min, max) = ship.VoxelBounds();
        ShipCompartments.Plan(occupied, min, max, seed).Write(ship, occupied);
    }
}
