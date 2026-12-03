using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

[Serializable]
public sealed class ShipFrameLayout
{
    public const int MinimumAttachedFrames = 6;
    public string id, name;
    public Vector3Int[] frames; // Module coordinates relative to the Master Frame at zero.
    public int roomCount;

    private static readonly (Vector3Int cell, int edges)[] RegularFrame = CacheFrameEdges();

    internal StructureData BuildShip(int minimumAttachedFrames = MinimumAttachedFrames)
    {
        StructureData ship = Generate(minimumAttachedFrames);
        ShipInterior.Build(ship, roomCount: roomCount);
        return ship;
    }

    public StructureData Generate() => Generate(MinimumAttachedFrames);

    private StructureData Generate(int minimumAttachedFrames)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("A ship frame layout needs an ID and name.");
        if (frames == null || frames.Length < minimumAttachedFrames)
            throw new InvalidDataException($"A ship needs at least {minimumAttachedFrames} attached frames.");
        foreach (Vector3Int frame in frames)
            if (frame.y != 0) throw new InvalidDataException("Ship frames must be on the Master Frame's level.");

        var pending = new HashSet<Vector3Int>(frames);
        if (pending.Count != frames.Length || pending.Contains(Vector3Int.zero))
            throw new InvalidDataException("Ship frames cannot overlap.");

        StructureData ship = FrameBlueprint.Create(true);
        ship.id = id;
        ship.name = name;
        ship.frameOrigins = new(frames.Length);
        ship.voxels.Capacity = ship.voxels.Count + frames.Length * RegularFrame.Length;

        var connected = new List<Vector3Int>(frames.Length + 1) { Vector3Int.zero };
        for (int i = 0; i < connected.Count && pending.Count > 0; i++)
        {
            foreach (Vector3Int direction in VoxelStructure.FaceNormals)
            {
                Vector3Int next = connected[i] + direction;
                if (pending.Remove(next)) connected.Add(next);
            }
        }

        if (pending.Count > 0) throw new InvalidDataException("Every ship frame must connect to the Master Frame by a face.");

        pending.UnionWith(connected);
        for (int i = 1; i < connected.Count; i++)
        {
            Vector3Int module = connected[i];
            int edges = OutlineEdges(module, pending);
            Vector3Int origin = module * FrameBlueprint.Size;
            ship.frameOrigins.Add(origin);
            foreach (var voxel in RegularFrame)
                if ((voxel.edges & edges) != 0)
                    ship.voxels.Add(new StructureVoxelData(origin + voxel.cell, VoxelType.Dark_Ship_Metal));
        }
        JoinDetachedRails(ship, pending);
        ship.voxels.TrimExcess();
        return ship;
    }

    private static int OutlineEdges(Vector3Int module, HashSet<Vector3Int> occupied)
    {
        Vector3Int[] faces = VoxelStructure.FaceNormals;
        int neighbours = 0, edges = 0;
        for (int i = 0; i < faces.Length; i++)
            if (occupied.Contains(module + faces[i])) neighbours |= 1 << i;

        // Around an edge, one or three occupied quadrants make a corner. Two flat neighbours make a seam.
        for (int a = 0; a < 4; a++)
        for (int b = (a / 2 + 1) * 2; b < 6; b++)
        {
            bool sideA = (neighbours & (1 << a)) != 0, sideB = (neighbours & (1 << b)) != 0;
            if ((!sideA && !sideB) || occupied.Contains(module + faces[a] + faces[b]) != (sideA && sideB))
                edges |= EdgeBit(a, b);
        }
        return edges;
    }

    private static (Vector3Int, int)[] CacheFrameEdges()
    {
        Vector3Int[] cells = FrameBlueprint.EdgeCells;
        var cached = new (Vector3Int, int)[cells.Length];
        for (int i = 0; i < cells.Length; i++)
        {
            Vector3Int p = cells[i];
            int x = FaceIndex(p.x, 0), y = FaceIndex(p.y, 2), z = FaceIndex(p.z, 4);
            cached[i] = (p, EdgeBit(x, y) | EdgeBit(x, z) | EdgeBit(y, z));
        }
        return cached;
    }

    // Face indices match VoxelStructure.FaceNormals: -X, +X, -Y, +Y, -Z, +Z.
    private static int FaceIndex(int cell, int first) => cell == 0 ? first : cell == FrameBlueprint.Size - 1 ? first + 1 : -1;
    private static int EdgeBit(int a, int b) => a < 0 || b < 0 ? 0 : 1 << (a * 6 + b);

    private static void JoinDetachedRails(StructureData ship, HashSet<Vector3Int> modules)
    {
        var unjoined = new HashSet<Vector3Int>(ship.voxels.Count);
        foreach (StructureVoxelData voxel in ship.voxels) unjoined.Add(voxel.position);
        var joined = new HashSet<Vector3Int>(ship.voxels.Count);
        var queue = new Queue<Vector3Int>();

        void Flood(Vector3Int seed)
        {
            if (!joined.Add(seed)) return;
            unjoined.Remove(seed);
            queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                Vector3Int cell = queue.Dequeue();
                foreach (Vector3Int face in VoxelStructure.FaceNormals)
                {
                    Vector3Int next = cell + face;
                    if (!unjoined.Remove(next)) continue;
                    joined.Add(next);
                    queue.Enqueue(next);
                }
            }
        }

        Flood(Vector3Int.zero);
        if (unjoined.Count == 0) return;

        // An outline can leave an island on a broad flat face. Bridge it along the original frame rails.
        var previous = new Dictionary<Vector3Int, Vector3Int>();
        for (int i = 1; unjoined.Count > 0; i++)
        {
            Vector3Int start = ship.voxels[i].position;
            if (!unjoined.Contains(start)) continue;
            previous.Add(start, start);
            queue.Enqueue(start);
            Vector3Int cell;
            while (!joined.Contains(cell = queue.Dequeue()))
                foreach (Vector3Int face in VoxelStructure.FaceNormals)
                {
                    Vector3Int next = cell + face;
                    Vector3Int module = new(ModuleIndex(next.x), ModuleIndex(next.y), ModuleIndex(next.z));
                    if (FrameBlueprint.ContainsEdge(next - module * FrameBlueprint.Size) && modules.Contains(module) && previous.TryAdd(next, cell))
                        queue.Enqueue(next);
                }
            queue.Clear();
            for (cell = previous[cell]; cell != start; cell = previous[cell])
            {
                if (!unjoined.Contains(cell) && !joined.Contains(cell))
                    ship.voxels.Add(new StructureVoxelData(cell, VoxelType.Dark_Ship_Metal));
                Flood(cell);
            }
            Flood(start);
            previous.Clear();
        }
    }

    private static int ModuleIndex(int voxel) => voxel >= 0 ? voxel / FrameBlueprint.Size : (voxel + 1) / FrameBlueprint.Size - 1;
}

[Serializable]
internal sealed class ShipFrameCatalog
{
    public int version;
    public ShipFrameLayout starter;
    public ShipFrameLayout[] layouts;

    internal StructureData BuildStarter() => starter.BuildShip(minimumAttachedFrames: 4);
}
