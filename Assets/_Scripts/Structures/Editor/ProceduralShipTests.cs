using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class ProceduralShipTests
{
    private static readonly Type Layout = typeof(StructureSystem).Assembly.GetType("WorldShipLayout");
    private const BindingFlags StaticMethod = BindingFlags.NonPublic | BindingFlags.Static;

    [Test]
    public void SeededLayoutsHaveConnectedRailsAndClearSameLevelPassages()
    {
        var generate = Layout.GetMethod("Generate", StaticMethod);
        var openings = new HashSet<int>();
        var layouts = new HashSet<string>();
        var corridorLengths = new HashSet<int>();
        int crossbars = 0, splitHeads = 0, sweptHeads = 0, outriggers = 0;
        int size = FrameBlueprint.Size, last = size - 1;
        for (int i = -64; i < 64; i++)
        {
            object[] args = { new Vector2Int(0, 17), new Vector2Int(-i, i), null };
            var ship = (StructureData)generate.Invoke(null, args);
            Assert.That(ship.frameOrigins.Count, Is.InRange(8, 12));
            Assert.That(ship.hasMasterFrame, Is.True);
            Assert.That(ship.ConnectedCopy(out _).voxels.Count, Is.EqualTo(ship.voxels.Count));
            Assert.That(ship.voxels.All(v => v.position.y is >= 0 and <= 5), Is.True);
            var cells = ship.voxels.ToDictionary(v => v.position, v => v.type);
            Vector3Int[] frames = ship.frameOrigins.Prepend(Vector3Int.zero).ToArray();
            var (corridorStart, corridorLength) = FindCorridor(frames);
            corridorLengths.Add(corridorLength);
            Assert.That(frames.Where(p => p.z == corridorStart - size).Select(p => p.x), Is.EqualTo(new[] { 0 }));
            Assert.That(frames.Where(p => p.z == corridorStart + corridorLength * size).Select(p => p.x),
                Is.EqualTo(new[] { 0 }));
            int stern = frames.Min(p => p.z), bow = frames.Max(p => p.z);
            layouts.Add(string.Join(";", frames.OrderBy(p => p.z).ThenBy(p => p.x)
                .Select(p => new Vector2Int(p.x, p.z - stern))));
            int[] tip = frames.Where(p => p.z == bow).Select(p => p.x).OrderBy(x => x).ToArray();
            if (tip.SequenceEqual(new[] { -size, 0, size })) crossbars++;
            if (tip.SequenceEqual(new[] { -size / 2, size / 2 }))
            {
                splitHeads++;
                Assert.That(frames.Where(p => p.z == bow - size).Select(p => p.x), Is.EqualTo(new[] { 0 }));
            }
            if (tip.SequenceEqual(new[] { -size, size })) sweptHeads++;
            if (frames.Any(p => p.x > size + 2)) outriggers++;
            foreach (Vector3Int frame in frames)
                Assert.That(frames.Contains(new Vector3Int(-frame.x, 0, frame.z)), Is.True);
            foreach (var cell in cells)
            {
                Vector3Int p = cell.Key;
                Assert.That(cells.TryGetValue(new Vector3Int(last - p.x, p.y, p.z), out VoxelType mirror), Is.True);
                Assert.That(mirror, Is.EqualTo(cell.Value));
            }
            foreach (var edge in FrameBlueprint.Create(true).voxels)
                Assert.That(cells.ContainsKey(edge.position), Is.True);
            bool staggered = false;
            for (int a = 0; a < frames.Length; a++)
            for (int b = 0; b < a; b++)
            {
                Vector3Int delta = frames[a] - frames[b];
                int dx = Mathf.Abs(delta.x), dz = Mathf.Abs(delta.z);
                Assert.That(dx < size && dz < size, Is.False);
                int axis = dx == size && dz < size ? 0 : dz == size && dx < size ? 2 : -1;
                if (axis < 0) continue;
                int width = MeasurePassage(cells, frames[a], frames[b], axis).width;
                Assert.That(width, Is.GreaterThanOrEqualTo(2));
                openings.Add(width);
                staggered |= delta[2 - axis] != 0;
            }
            Assert.That(staggered, Is.True);
            int turn = (int)args[2];
            Assert.That(JsonUtility.ToJson(generate.Invoke(null, args)), Is.EqualTo(JsonUtility.ToJson(ship)));
            Assert.That(args[2], Is.EqualTo(turn));
        }
        Assert.That(openings, Does.Contain(2));
        Assert.That(corridorLengths, Is.EquivalentTo(new[] { 2, 3 }));
        Assert.That(layouts.Count, Is.GreaterThanOrEqualTo(45));
        Assert.That(crossbars, Is.GreaterThan(0));
        Assert.That(splitHeads, Is.GreaterThan(0));
        Assert.That(sweptHeads, Is.GreaterThan(0));
        Assert.That(outriggers, Is.GreaterThan(0));
    }

    [TestCase(-129, -2)]
    [TestCase(-128, -1)]
    [TestCase(-1, -1)]
    [TestCase(0, 0)]
    [TestCase(127, 0)]
    [TestCase(128, 1)]
    public void RegionsUseFloorDivision(int cell, int expected)
    {
        var key = (Vector2Int)Layout.GetMethod("RegionAt", StaticMethod)
            .Invoke(null, new object[] { new Vector3Int(cell, 0, cell) });
        Assert.That(key, Is.EqualTo(new Vector2Int(expected, expected)));
    }

    [UnityTearDown]
    public IEnumerator ExitScene()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator StarterShipSupportsTraversalAndEditsSurviveStreamingAndSave()
    {
        yield return new EnterPlayMode();
        AsyncOperation load = SceneManager.LoadSceneAsync("SampleScene", LoadSceneMode.Single);
        while (!load.isDone) yield return null;
        World world = Object.FindFirstObjectByType<World>();
        var game = Object.FindFirstObjectByType<GameManager>();
        var structures = Object.FindFirstObjectByType<StructureSystem>();
        Assert.That(world, Is.Not.Null);
        Assert.That(game, Is.Not.Null);
        Assert.That(structures, Is.Not.Null);
        const string starterId = "worldship:0:0:0:0";
        yield return null;
        world.mapSeedOffset = Vector2Int.zero;
        world.GenerateWorld();
        Assert.That(FindShip(structures, starterId), Is.Null);
        float deadline = Time.realtimeSinceStartup + 15f;
        VoxelStructure starter;
        while ((starter = FindShip(structures, starterId)) == null && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(starter, Is.Not.Null, "Starter ship did not spawn.");
        Assert.That(game.PlayerObject, Is.Not.Null);
        Assert.That(Vector2.Distance(new(24, 16), new(starter.transform.position.x, starter.transform.position.z)), Is.LessThan(10f));

        StructureData data = starter.Capture();
        int highest = -1;
        foreach (Vector3Int bay in data.frameOrigins.Prepend(Vector3Int.zero))
        for (int x = 0; x < 6; x++)
        for (int z = 0; z < 6; z++)
        {
            Vector3Int cell = VoxelMetrics.WorldToVoxelCoord(starter.transform.TransformPoint((Vector3)(bay + new Vector3Int(x, 0, z)) * VoxelMetrics.Size));
            Vector3Int key = WorldDataHelper.ChunkPositionFromVoxelCoords(world, new Vector3Int(cell.x, 0, cell.z));
            highest = Mathf.Max(highest, world.worldData.chunkDataDictionary[key].GetFarSurfaceColumn(cell.x - key.x, cell.z - key.z).topY);
        }
        Assert.That(starter.transform.position.y, Is.EqualTo((highest + 1) * VoxelMetrics.Size));

        GameObject player = game.PlayerObject;
        var character = player.GetComponent<Character>();
        character.fly = true;
        character.enabled = false;
        var body = player.GetComponent<Rigidbody>();
        var movement = player.GetComponent<PlayerMovement>();
        var (seam, across) = FindCorridorEntrance(data);
        const int axis = 2;
        Vector3 floor = Vector3.up * .20f;
        floor[axis] = seam * VoxelMetrics.Size;
        floor[2 - axis] = across * VoxelMetrics.Size;
        // Give the frame-only test a flat walking surface at the future deck height.
        BoxCollider footing = new GameObject("Passage test footing").AddComponent<BoxCollider>();
        footing.transform.SetPositionAndRotation(starter.transform.TransformPoint(floor), starter.transform.rotation);
        footing.size = new Vector3(1f, .1f, 2.5f);
        Vector3 localStart = floor;
        localStart[axis] -= 1.5f * VoxelMetrics.Size;
        localStart.y = 2.5f * VoxelMetrics.Size;
        Vector3 start = starter.transform.TransformPoint(localStart);
        player.transform.position = body.position = start;
        body.linearVelocity = Vector3.zero;
        Physics.SyncTransforms();
        Vector3 direction = starter.transform.forward;
        deadline = Time.realtimeSinceStartup + 3f;
        while (Time.realtimeSinceStartup < deadline &&
            starter.transform.InverseTransformPoint(body.position)[axis] / VoxelMetrics.Size < seam + 1.5f)
        {
            movement.RefreshGroundState();
            Assert.That(movement.IsGrounded, Is.True);
            movement.HandleGravity(false);
            movement.Walk(player.transform.InverseTransformDirection(direction), false);
            yield return null;
        }
        Object.Destroy(footing.gameObject);
        body.linearVelocity = Vector3.zero;
        Assert.That(starter.transform.InverseTransformPoint(body.position)[axis] / VoxelMetrics.Size,
            Is.GreaterThanOrEqualTo(seam + 1.5f));

        Vector3Int edit = Vector3Int.up * FrameBlueprint.Size;
        Assert.That(starter.SetVoxel(edit, VoxelType.Window), Is.True);
        string path = Path.Combine(Path.GetTempPath(), "procedural-ships-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            structures.SaveToFile(path);
            Vector3 returnPoint = body.position + Vector3.up * 15f;
            body.position = new Vector3(144, 70, 24);
            deadline = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < deadline &&
                (FindShip(structures, starterId) != null || FindShip(structures, "worldship:0:0:2:0") == null))
                yield return null;
            Assert.That(FindShip(structures, starterId) == null, Is.True, "Starter did not stream out.");
            Assert.That(FindShip(structures, "worldship:0:0:2:0"), Is.Not.Null, "Distant ship did not spawn.");
            body.position = returnPoint;
            deadline = Time.realtimeSinceStartup + 15f;
            while ((starter = FindShip(structures, starterId)) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(starter, Is.Not.Null, "Starter did not stream back in.");
            Assert.That(starter.GetVoxel(edit), Is.EqualTo(VoxelType.Window));
            structures.LoadFromFile(path);
            yield return null;
            Assert.That(structures.GetComponentsInChildren<VoxelStructure>().Count(ship => ship.Id == starterId), Is.EqualTo(1));
            Assert.That(FindShip(structures, starterId).GetVoxel(edit), Is.EqualTo(VoxelType.Window));
        }
        finally
        {
            foreach (string suffix in new[] { "", ".bak", ".tmp", ".library", ".library.bak", ".library.tmp" })
                File.Delete(path + suffix);
        }
        yield return new ExitPlayMode();
    }

    private static VoxelStructure FindShip(StructureSystem structures, string id) =>
        structures.GetComponentsInChildren<VoxelStructure>().FirstOrDefault(ship => ship.Id == id);

    private static (int start, int length) FindCorridor(Vector3Int[] frames)
    {
        var origins = frames.ToHashSet();
        int size = FrameBlueprint.Size, half = size / 2;
        foreach (Vector3Int frame in frames)
        {
            if (frame.x != half || origins.Contains(frame - Vector3Int.forward * size)) continue;
            int z = frame.z;
            while (origins.Contains(new Vector3Int(half, 0, z)) && origins.Contains(new Vector3Int(-half, 0, z)))
                z += size;
            if (z - frame.z >= 2 * size) return (frame.z, (z - frame.z) / size);
        }
        throw new InvalidOperationException("No 2x2 frame area was generated.");
    }

    private static (float seam, float center) FindCorridorEntrance(StructureData ship)
    {
        int size = FrameBlueprint.Size;
        var (start, _) = FindCorridor(ship.frameOrigins.Prepend(Vector3Int.zero).ToArray());
        var cells = ship.voxels.ToDictionary(v => v.position, v => v.type);
        Vector3Int neck = new(0, 0, start - size);
        var (width, center) = MeasurePassage(cells, neck, new Vector3Int(size / 2, 0, start), 2);
        Assert.That(width, Is.GreaterThanOrEqualTo(2));
        return (start - .5f, center);
    }

    private static (int width, float center) MeasurePassage(Dictionary<Vector3Int, VoxelType> cells,
        Vector3Int a, Vector3Int b, int axis)
    {
        int size = FrameBlueprint.Size, across = 2 - axis, seam = Mathf.Max(a[axis], b[axis]);
        int from = Mathf.Max(a[across], b[across]), to = Mathf.Min(a[across], b[across]) + size - 1;
        int run = 0, width = 0;
        float center = 0;
        for (int x = from; x <= to; x++)
        {
            bool open = true;
            for (int y = 1; y < size - 1; y++)
                open &= !cells.ContainsKey(axis == 0 ? new(seam - 1, y, x) : new(x, y, seam - 1))
                    && !cells.ContainsKey(axis == 0 ? new(seam, y, x) : new(x, y, seam));
            run = open ? run + 1 : 0;
            if (run <= width) continue;
            width = run;
            center = x - (run - 1) * .5f;
        }
        return (width, center);
    }
}
