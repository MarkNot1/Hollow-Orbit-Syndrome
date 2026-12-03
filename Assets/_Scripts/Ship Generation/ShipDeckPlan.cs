using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class ShipDeckPlan
{
    internal const byte Wall = byte.MaxValue;
    private const byte LooseBeam = 1, AttachedBeam = 2;
    private const int BeamHeight = FrameBlueprint.Size - 1;
    internal readonly int Width, Length;
    internal readonly byte[] Rooms, Trial, Staged, Reserved;
    internal readonly bool[] Clear, Interior;
    internal readonly int[] Queue;
    internal int RoomCount { get; set; }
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
        Queue = new int[area];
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
        for (int z = 0; z < Length; z++)
        for (int x = 0; x < Width; x++)
        {
            int i = At(x, z);
            Vector3Int cell = origin + new Vector3Int(x, 0, z);
            Vector3Int top = cell + Vector3Int.up * BeamHeight;
            Staged[i] = occupied.Contains(top) ? AttachedBeam : (byte)0;
            if (Rooms[i] != Wall) continue;
            bool post = Reserved[i] == ShipDoorway.Post;
            if (Staged[i] == 0) Staged[i] = post || occupied.Contains(top - Vector3Int.up) ? AttachedBeam : LooseBeam;
            for (int y = 1, height = post ? BeamHeight - 1 : 1; y <= height; y++)
                AddMetal(ship, occupied, cell + Vector3Int.up * y);
            AddMetal(ship, occupied, top);
        }
        SupportDetachedBeams(ship, occupied);
    }

    private void SupportDetachedBeams(StructureData ship, HashSet<Vector3Int> occupied)
    {
        // A post on an existing divider tile supports each isolated beam without changing either row.
        for (int start = 0; start < Staged.Length; start++)
        {
            if (Staged[start] != LooseBeam) continue;
            int count = 0;
            VisitBeam(start, ref count);
            bool attached = false;
            for (int i = 0; i < count; i++)
            {
                int p = Queue[i], x = p % Width;
                if (x > 0) attached |= VisitBeam(p - 1, ref count);
                if (x + 1 < Width) attached |= VisitBeam(p + 1, ref count);
                if (p >= Width) attached |= VisitBeam(p - Width, ref count);
                if (p + Width < Staged.Length) attached |= VisitBeam(p + Width, ref count);
            }
            if (attached) continue;
            Vector3Int cell = origin + new Vector3Int(start % Width, 0, start / Width);
            for (int y = 2; y < BeamHeight; y++) AddMetal(ship, occupied, cell + Vector3Int.up * y);
        }
    }

    private bool VisitBeam(int i, ref int count)
    {
        if (Staged[i] == AttachedBeam) return true;
        if (Staged[i] != LooseBeam) return false;
        Staged[i] = 0;
        Queue[count++] = i;
        return false;
    }

    private static void AddMetal(StructureData ship, HashSet<Vector3Int> occupied, Vector3Int cell)
    {
        if (occupied.Add(cell)) ship.voxels.Add(new StructureVoxelData(cell, VoxelType.Dark_Ship_Metal));
    }
}
