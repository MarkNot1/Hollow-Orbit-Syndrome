using System;
using System.Collections.Generic;
using UnityEngine;

internal static class WorldShipLayout
{
    private const int Size = FrameBlueprint.Size;
    private const int MinFrames = 9, MaxFrames = 13;
    internal const int RegionSize = 128;
    internal const int Radius = 7 * Size / 2 + 1; // Half of the longest keel plus its stagger.
    private static readonly int[] BayPositions = { Size, Size + 1, Size + 2, 2 * Size };
    private enum Bow { Split, Crossbar, Swept, Narrow }

    internal static Vector2Int RegionAt(Vector3Int position) => new(RegionIndex(position.x), RegionIndex(position.z));
    private static int RegionIndex(int cell) => cell < 0 ? (cell + 1) / RegionSize - 1 : cell / RegionSize;

    internal static string IdPrefix(Vector2Int seed) => FormattableString.Invariant($"worldship:{seed.x}:{seed.y}:");
    internal static string SiteId(string prefix, Vector2Int region) =>
        prefix + FormattableString.Invariant($"{region.x}:{region.y}");

    internal static Vector2Int Center(Vector2Int seed, Vector2Int region)
    {
        if (region == Vector2Int.zero) return new Vector2Int(48, 32);
        uint random = Seed(seed, region);
        return region * RegionSize + new Vector2Int(32 + Next(ref random, 64), 32 + Next(ref random, 64));
    }

    internal static StructureData Generate(Vector2Int seed, Vector2Int region, out int turn)
    {
        uint random = Seed(seed, region) ^ 0xD1B54A35u;
        turn = Next(ref random, 4);
        Span<Vector3Int> frames = stackalloc Vector3Int[MaxFrames];
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int count = Grow(frames, ref random, simpler: attempt == 3);
            if (count < MinFrames) continue;
            StructureData ship = Bake(frames[..count], random);
            if (ship == null) continue;
            ship.name = "Generated Ship Frame";
            return ship;
        }
        throw new InvalidOperationException("Invalid generated ship layout.");
    }

    private static int Grow(Span<Vector3Int> frames, ref uint random, bool simpler)
    {
        int corridorLength = simpler ? 2 : 2 + Next(ref random, 2);
        int keelLength = corridorLength + 4 + Next(ref random, 4 - corridorLength);
        bool aft = Next(ref random, 2) == 0;
        int stern = -1 - Next(ref random, keelLength - corridorLength - 3) - (aft ? corridorLength : 0);
        int tip = stern + keelLength - 1;
        Bow bow = simpler ? Bow.Narrow : (Bow)Mathf.Min(Next(ref random, 6), (int)Bow.Narrow);
        // Keep the Master Frame on the keel and leave a centered neck at both corridor ends.
        int corridorStart = aft ? stern + 1 + Next(ref random, -stern - corridorLength)
            : 1 + Next(ref random, tip - corridorLength - 1);
        int corridorEnd = corridorStart + corridorLength;
        int count = 0;
        frames[count++] = Vector3Int.zero;
        for (int z = stern; z <= tip; z++)
        {
            if ((z >= corridorStart && z < corridorEnd) || (z == tip && bow == Bow.Split))
                AddPair(frames, ref count, new Vector3Int(Size / 2, 0, z * Size));
            else if (z != 0)
                frames[count++] = Vector3Int.forward * (z * Size);
        }

        if (bow == Bow.Crossbar) AddPair(frames, ref count, new Vector3Int(Size, 0, tip * Size));
        if (bow == Bow.Swept) AddPair(frames, ref count, new Vector3Int(Size, 0, tip * Size + 1 + Next(ref random, 2)));
        else if (count + 2 <= MaxFrames && (count < MinFrames || (!simpler && Next(ref random, 2) == 0)))
            AddPair(frames, ref count, new Vector3Int(Size, 0, stern * Size - 1 - Next(ref random, 2)));

        int minimumPairs = Mathf.Max(0, (MinFrames - count + 1) / 2);
        int room = (MaxFrames - count) / 2;
        int pairs = simpler ? minimumPairs : minimumPairs + Next(ref random, room - minimumPairs + 1);
        // Leave a narrow neck behind a hammerhead and grow each remaining bay from an open side.
        int lastRow = tip - (bow is Bow.Split or Bow.Crossbar ? 2 : 1);
        for (int i = 0; i < pairs; i++)
        {
            int weight = 0;
            Vector3Int pick = default;
            for (int row = stern + 1; row <= lastRow; row++)
            {
                bool corridor = row >= corridorStart && row < corridorEnd;
                if (row == corridorStart - 1 || row == corridorEnd || (corridor && simpler)) continue;
                int variants = simpler || corridor ? 1 : BayPositions.Length;
                for (int variant = 0; variant < variants; variant++)
                {
                    int x = corridor ? Size + Size / 2 : BayPositions[variant];
                    Vector3Int candidate = new(x, 0, row * Size);
                    if (!Fits(candidate, frames[..count])) continue;
                    int chance = x == Size ? 3 : 1;
                    weight += chance;
                    if (Next(ref random, weight) < chance) pick = candidate;
                }
            }
            if (weight == 0) break;
            AddPair(frames, ref count, pick);
        }
        return count;
    }

    private static void AddPair(Span<Vector3Int> frames, ref int count, Vector3Int bay)
    {
        frames[count++] = bay;
        frames[count++] = new Vector3Int(-bay.x, 0, bay.z);
    }

    private static bool Fits(Vector3Int bay, ReadOnlySpan<Vector3Int> frames)
    {
        bool joined = false;
        foreach (Vector3Int frame in frames)
        {
            int dx = Mathf.Abs(bay.x - frame.x), dz = Mathf.Abs(bay.z - frame.z);
            if (dx < Size && dz < Size) return false;
            if (!(dx == Size && dz < Size || dz == Size && dx < Size)) continue;
            if (Mathf.Min(dx, dz) > Size - 4) return false;
            joined = true;
        }
        return joined;
    }

    private static StructureData Bake(ReadOnlySpan<Vector3Int> frames, uint interiorSeed)
    {
        StructureData ship = FrameBlueprint.Create(true);
        ship.frameOrigins = new List<Vector3Int>(frames.Length - 1);
        ship.voxels.Capacity = frames.Length * FrameBlueprint.EdgeVoxelCount;
        for (int i = 1; i < frames.Length; i++)
        {
            Vector3Int origin = frames[i];
            ship.frameOrigins.Add(origin);
            foreach (Vector3Int edge in FrameBlueprint.EdgeCells)
                if (ShipFrameMerger.KeepEdge(origin + edge, edge, frames))
                    ship.voxels.Add(new StructureVoxelData(origin + edge, VoxelType.Dark_Ship_Metal));
        }

        var cells = new HashSet<Vector3Int>(ship.voxels.Count + frames.Length * Size * Size);
        foreach (var voxel in ship.voxels) cells.Add(voxel.position);
        for (int i = 0; i < frames.Length; i++)
        for (int j = 0; j < i; j++)
        {
            Vector3Int a = frames[i], b = frames[j];
            int dx = Mathf.Abs(a.x - b.x), dz = Mathf.Abs(a.z - b.z);
            if (dx < Size && dz < Size) return null;
            if (dx == Size && dz < Size && !HasPassage(cells, a, b, 0)) return null;
            if (dz == Size && dx < Size && !HasPassage(cells, a, b, 2)) return null;
        }

        // A valid set of bays can still lose a connection when its interior rails are trimmed.
        var connected = new Queue<Vector3Int>();
        connected.Enqueue(Vector3Int.zero);
        cells.Remove(Vector3Int.zero);
        while (connected.Count > 0 && cells.Count > 0)
        {
            Vector3Int cell = connected.Dequeue();
            foreach (Vector3Int face in VoxelStructure.FaceNormals)
                if (cells.Remove(cell + face)) connected.Enqueue(cell + face);
        }
        if (cells.Count != 0) return null;
        ShipInterior.Build(ship, cells, interiorSeed);
        return ship;
    }

    private static bool HasPassage(HashSet<Vector3Int> cells, Vector3Int a, Vector3Int b, int axis)
    {
        int across = 2 - axis, seam = Mathf.Max(a[axis], b[axis]);
        int start = Mathf.Max(a[across], b[across]), end = Mathf.Min(a[across], b[across]) + Size - 1;
        int run = 0;
        for (int i = start; i <= end; i++)
        {
            bool clear = true;
            for (int y = 1; y < Size - 1 && clear; y++)
            {
                Vector3Int cell = new(0, y, 0);
                cell[across] = i;
                cell[axis] = seam - 1;
                clear = !cells.Contains(cell);
                cell[axis] = seam;
                clear &= !cells.Contains(cell);
            }
            run = clear ? run + 1 : 0;
            if (run >= 2) return true;
        }
        return false;
    }

    internal static Vector3Int RotatedMin(Vector3Int origin, int turn)
    {
        int last = Size - 1;
        return turn switch
        {
            1 => new Vector3Int(origin.z, 0, -origin.x - last),
            2 => new Vector3Int(-origin.x - last, 0, -origin.z - last),
            3 => new Vector3Int(-origin.z - last, 0, origin.x),
            _ => origin
        };
    }

    private static uint Seed(Vector2Int seed, Vector2Int region) => unchecked(
        (((2166136261u ^ (uint)seed.x) * 16777619u ^ (uint)seed.y) * 16777619u ^ (uint)region.x)
        * 16777619u ^ (uint)region.y);

    private static int Next(ref uint state, int range)
    {
        unchecked
        {
            uint value = state += 0x9E3779B9u;
            value = (value ^ (value >> 16)) * 0x85EBCA6Bu;
            value = (value ^ (value >> 13)) * 0xC2B2AE35u;
            return (int)((value ^ (value >> 16)) % (uint)range);
        }
    }
}
