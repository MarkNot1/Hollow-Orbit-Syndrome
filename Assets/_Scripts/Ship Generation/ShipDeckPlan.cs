using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class ShipDeckPlan
{
    internal const byte Wall = byte.MaxValue;
    internal readonly int Width, Length;
    internal readonly byte[] Rooms, Trial, Staged, Reserved;
    internal readonly bool[] Clear, Interior;
    private readonly Vector3Int origin;

    internal ShipDeckPlan(HashSet<Vector3Int> occupied, Vector3Int min, Vector3Int max)
    {
        origin = new Vector3Int(min.x, 0, min.z);
        Width = max.x - min.x + 1;
        Length = max.z - min.z + 1;
        int area = Width * Length;
        Rooms = new byte[area];
        Trial = new byte[area];
        Staged = new byte[area];
        Reserved = new byte[area];
        Clear = new bool[area];
        Interior = new bool[area];
        for (int z = 0; z < Length; z++)
        for (int x = 0; x < Width; x++)
        {
            Vector3Int cell = origin + new Vector3Int(x, 0, z);
            if (!occupied.Contains(cell)) continue;
            int i = At(x, z);
            Rooms[i] = 1;
            Clear[i] = true;
            for (int y = 1; y <= 4; y++)
                if (occupied.Contains(cell + Vector3Int.up * y)) { Clear[i] = false; break; }
        }
        for (int z = 1; z < Length - 1; z++)
        for (int x = 1; x < Width - 1; x++)
        {
            int i = At(x, z);
            // Exposed deck edges are the footprint of the future hull walls.
            Interior[i] = Clear[i] && Rooms[i - 1] != 0 && Rooms[i + 1] != 0 &&
                Rooms[i - Width] != 0 && Rooms[i + Width] != 0;
        }
    }

    internal int At(int x, int z) => x + z * Width;
    internal int At(bool alongX, int along, int across) => alongX ? At(along, across) : At(across, along);

    internal RectInt Bounds(byte room)
    {
        int left = Width, right = -1, start = Length, end = -1;
        for (int z = 0; z < Length; z++)
        for (int x = 0; x < Width; x++)
        {
            if (Rooms[At(x, z)] != room) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            start = Math.Min(start, z); end = Math.Max(end, z);
        }
        return new RectInt(left, start, right - left + 1, end - start + 1);
    }

    internal int MasterSpawn => At(1 - origin.x, 1 - origin.z);

    internal void Write(StructureData ship, HashSet<Vector3Int> occupied)
    {
        const int beamY = FrameBlueprint.Size - 1;
        for (int z = 0; z < Length; z++)
        for (int x = 0; x < Width; x++)
        {
            int i = At(x, z);
            if (!HasBeam(i)) continue;
            Vector3Int cell = origin + new Vector3Int(x, 0, z);
            if (Rooms[i] == Wall)
                for (int y = 1, height = Reserved[i] == ShipDoorway.Post ? beamY - 1 : 1; y <= height; y++)
                    AddMetal(ship, occupied, cell + Vector3Int.up * y);
            AddMetal(ship, occupied, cell + Vector3Int.up * beamY);
        }
        // A stepped divider can touch diagonally. Join its beam at the roof level.
        for (int z = 0; z < Length - 1; z++)
        for (int x = 0; x < Width - 1; x++)
        {
            int i = At(x, z);
            Vector3Int corner = origin + new Vector3Int(x, beamY, z);
            JoinBeamCorner(ship, occupied, i, corner, 1, Vector3Int.right);
            JoinBeamCorner(ship, occupied, i + 1, corner + Vector3Int.right, -1, Vector3Int.left);
        }
    }

    private bool HasBeam(int i) => Rooms[i] == Wall || Reserved[i] == ShipDoorway.Opening;

    private void JoinBeamCorner(StructureData ship, HashSet<Vector3Int> occupied, int i, Vector3Int start, int dx, Vector3Int side)
    {
        if (!HasBeam(i) && !HasBeam(i + Width + dx)) return;
        Vector3Int across = start + side, ahead = start + Vector3Int.forward;
        if (!occupied.Contains(start) || !occupied.Contains(ahead + side) || occupied.Contains(across) || occupied.Contains(ahead)) return;
        if (Rooms[i + dx] != 0) AddMetal(ship, occupied, across);
        else if (Rooms[i + Width] != 0) AddMetal(ship, occupied, ahead);
    }

    private static void AddMetal(StructureData ship, HashSet<Vector3Int> occupied, Vector3Int cell)
    {
        if (occupied.Add(cell)) ship.voxels.Add(new StructureVoxelData(cell, VoxelType.Dark_Ship_Metal));
    }
}
