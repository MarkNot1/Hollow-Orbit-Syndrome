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
            VerifyInterior(cells, frames);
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
                if (p.y != 0) continue; // The dividers, posts, and beams can be asymmetric.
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
                staggered |= delta[2 - axis] != 0;
            }
            Assert.That(staggered, Is.True);
            int turn = (int)args[2];
            Assert.That(JsonUtility.ToJson(generate.Invoke(null, args)), Is.EqualTo(JsonUtility.ToJson(ship)));
            Assert.That(args[2], Is.EqualTo(turn));
        }
        Assert.That(corridorLengths, Is.EquivalentTo(new[] { 2, 3 }));
        Assert.That(layouts.Count, Is.GreaterThanOrEqualTo(45));
        Assert.That(crossbars, Is.GreaterThan(0));
        Assert.That(splitHeads, Is.GreaterThan(0));
        Assert.That(sweptHeads, Is.GreaterThan(0));
        Assert.That(outriggers, Is.GreaterThan(0));
    }

    [Test]
    public void FlatDecksGetMultipleRoomsAndOnlyTheDoorsTheyNeed()
    {
        var type = typeof(StructureSystem).Assembly.GetType("ShipCompartments");
        var plan = type.GetMethod("Plan", StaticMethod);
        bool angled = false, sealedSharedWall = false, hullPost = false;
        foreach (var (width, length) in new[] { (6, 42), (16, 36), (12, 10) })
        {
            var floor = new HashSet<Vector3Int>();
            for (int z = 0; z < length; z++)
            for (int x = 0; x < width; x++) floor.Add(new Vector3Int(x, 0, z));
            for (uint seed = 0; seed < 16; seed++)
            {
                var deck = plan.Invoke(null, new object[] { floor, Vector3Int.zero, new Vector3Int(width - 1, 0, length - 1), seed, 8 });
                var rooms = (byte[])deck.GetType().GetField("Rooms", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(deck);
                var reserved = (byte[])deck.GetType().GetField("Reserved", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(deck);
                int count = rooms.Where(IsRoom).Distinct().Count();
                Assert.That(count, Is.GreaterThanOrEqualTo(length >= 36 ? 4 : 2), $"Deck {width}x{length}, seed {seed}");
                Assert.That(reserved.Count(r => r == 3), Is.EqualTo(2 * (count - 1)));
                var doors = new HashSet<(byte, byte)>();
                var walls = new HashSet<(byte, byte)>();
                for (int z = 0; z < length; z++)
                for (int x = 0; x < width; x++)
                {
                    int i = x + z * width;
                    hullPost |= reserved[i] == 3 && (x == 0 || x == width - 1 || z == 0 || z == length - 1);
                    if (reserved[i] == 2)
                    {
                        int neighbors = (x > 0 && reserved[i - 1] == 2 ? 1 : 0) + (x + 1 < width && reserved[i + 1] == 2 ? 1 : 0) +
                            (z > 0 && reserved[i - width] == 2 ? 1 : 0) + (z + 1 < length && reserved[i + width] == 2 ? 1 : 0);
                        Assert.That(neighbors, Is.EqualTo(1), "Two doorway openings touch.");
                    }
                    if (rooms[i] == byte.MaxValue)
                    {
                        if (x > 0 && x + 1 < width) AddLink(walls, rooms[i - 1], rooms[i + 1]);
                        if (z > 0 && z + 1 < length) AddLink(walls, rooms[i - width], rooms[i + width]);
                    }
                    if (x + 1 < width && z + 1 < length && IsRoom(rooms[i]) && IsRoom(rooms[i + 1]) &&
                        IsRoom(rooms[i + width]) && IsRoom(rooms[i + width + 1]))
                    {
                        AddLink(doors, rooms[i], rooms[i + 1]);
                        AddLink(doors, rooms[i], rooms[i + width]);
                        AddLink(doors, rooms[i + width], rooms[i + width + 1]);
                        AddLink(doors, rooms[i + 1], rooms[i + width + 1]);
                    }
                }
                Assert.That(doors.Count, Is.EqualTo(count - 1));
                sealedSharedWall |= walls.Except(doors).Any();
                if (count != 2) continue;
                var wall = Enumerable.Range(0, rooms.Length).Where(i => rooms[i] == byte.MaxValue).ToArray();
                angled |= wall.Select(i => i % width).Distinct().Count() > 1 &&
                    wall.Select(i => i / width).Distinct().Count() > 1;
            }
        }
        Assert.That(angled, Is.True, "An angled partition was never generated.");
        Assert.That(sealedSharedWall, Is.True, "Every shared wall was opened.");
        Assert.That(hullPost, Is.True, "No doorway had a post on the hull edge.");
    }

    private static bool IsRoom(byte value) => value > 0 && value < byte.MaxValue;

    private static void AddLink(HashSet<(byte, byte)> links, byte a, byte b)
    {
        if (a != b && IsRoom(a) && IsRoom(b)) links.Add(a < b ? (a, b) : (b, a));
    }

    [Test]
    public void UpperDividerRowExactlyCopiesLowerRow()
    {
        const int width = 16, length = 36;
        var floor = new HashSet<Vector3Int>();
        for (int z = 0; z < length; z++)
        for (int x = 0; x < width; x++) floor.Add(new Vector3Int(x, 0, z));
        var type = typeof(StructureSystem).Assembly.GetType("ShipCompartments");
        var deck = type.GetMethod("Plan", StaticMethod).Invoke(null,
            new object[] { floor, Vector3Int.zero, new Vector3Int(width - 1, 0, length - 1), 0u, 8 });
        var ship = new StructureData { hasMasterFrame = true, voxels = floor.Select(p => new StructureVoxelData(p, VoxelType.Ship_Metal)).ToList() };
        deck.GetType().GetMethod("Write", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(deck, new object[] { ship, floor });

        int upper = FrameBlueprint.Size - 1;
        var lower = ship.voxels.Where(v => v.position.y == 1).Select(v => v.position + Vector3Int.up * (upper - 1)).ToArray();
        Assert.That(lower, Is.Not.Empty);
        Assert.That(ship.voxels.Where(v => v.position.y == upper).Select(v => v.position), Is.EquivalentTo(lower));
        Assert.That(ship.ConnectedCopy(out _).voxels.Count, Is.EqualTo(ship.voxels.Count));
    }

    [Test]
    public void WallCleanupFillsSingleVoxelGapsAndKeepsDoorwayOpen()
    {
        Assembly assembly = typeof(StructureSystem).Assembly;
        Type type = assembly.GetType("ShipDeckPlan"), bulkhead = assembly.GetType("ShipBulkhead");
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const int size = 10, wall = 6;
        var floor = new HashSet<Vector3Int>();
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++) floor.Add(new Vector3Int(x, 0, z));
        var deck = Activator.CreateInstance(type, instance, null,
            new object[] { floor, Vector3Int.zero, new Vector3Int(size - 1, 0, size - 1) }, null);
        var cut = Activator.CreateInstance(bulkhead.GetNestedType("Cut", BindingFlags.NonPublic), instance, null,
            new object[] { true, wall, 0, size, 0 }, null);
        var door = Activator.CreateInstance(assembly.GetType("ShipDoorway"), instance, null, new[] { cut, (object)2 }, null);
        var trial = (byte[])type.GetField("Trial", instance).GetValue(deck);
        Array.Fill(trial, (byte)1);
        foreach (int lane in new[] { 1, 4, 6, 9 }) trial[wall + lane * size] = byte.MaxValue;
        bulkhead.GetMethod("CloseGaps", StaticMethod).Invoke(null, new object[] { deck, new RectInt(0, 0, size, size), (byte)1, door });
        Assert.That(trial[wall + 5 * size], Is.EqualTo(byte.MaxValue));
        foreach (int lane in new[] { 2, 3, 7, 8 }) Assert.That(trial[wall + lane * size], Is.EqualTo(1));
    }

    [TestCase(2, false)]
    [TestCase(3, true)]
    public void HullEdgeDoesNotCountTowardPassageWidth(int opening, bool reachable)
    {
        Assembly assembly = typeof(StructureSystem).Assembly;
        Type type = assembly.GetType("ShipDeckPlan"), routesType = assembly.GetType("ShipDeckRoutes");
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const int width = 8, length = 10, divider = 5;
        var floor = new HashSet<Vector3Int>();
        for (int z = 0; z < length; z++)
        for (int x = 0; x < width; x++) floor.Add(new Vector3Int(x, 0, z));
        var deck = Activator.CreateInstance(type, instance, null,
            new object[] { floor, Vector3Int.zero, new Vector3Int(width - 1, 0, length - 1) }, null);
        var routes = Activator.CreateInstance(routesType, instance, null, new[] { deck }, null);
        var trial = (byte[])type.GetField("Trial", instance).GetValue(deck);
        for (int z = 0; z < length; z++)
        for (int x = 0; x < width; x++)
            trial[x + z * width] = z < divider ? (byte)1 : z == divider && x < width - opening ? byte.MaxValue : (byte)2;
        Assert.That(routesType.GetMethod("KeepsAccess", instance).Invoke(routes, new object[] { 1 + width, 2 }),
            Is.EqualTo(reachable));
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(3, true)]
    public void ParallelDividersAndHullRequireThreeClearVoxels(int gap, bool fits)
    {
        Assembly assembly = typeof(StructureSystem).Assembly;
        Type type = assembly.GetType("ShipDeckPlan"), bulkhead = assembly.GetType("ShipBulkhead");
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const int row = 4, start = 4, end = 8, length = 12;
        var check = bulkhead.GetMethod("HasClearance", StaticMethod);
        foreach (bool hull in new[] { false, true })
        {
            int width = hull ? row + gap + 2 : 12;
            var cells = new HashSet<Vector3Int>();
            for (int z = 0; z < length; z++)
            for (int x = 0; x < width; x++) cells.Add(new Vector3Int(x, 0, z));
            if (!hull)
                for (int z = start; z < end; z++) cells.Add(new Vector3Int(row + gap + 1, 1, z));
            var deck = Activator.CreateInstance(type, instance, null,
                new object[] { cells, Vector3Int.zero, new Vector3Int(width - 1, 0, length - 1) }, null);
            var rooms = (byte[])type.GetField("Rooms", instance).GetValue(deck);
            var trial = (byte[])type.GetField("Trial", instance).GetValue(deck);
            Array.Copy(rooms, trial, rooms.Length);
            for (int z = start; z < end; z++) trial[row + z * width] = byte.MaxValue;
            Assert.That(check.Invoke(null, new object[] { deck, new RectInt(0, 0, width, length) }), Is.EqualTo(fits));
        }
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
        Assert.That(data.frameOrigins, Has.Count.EqualTo(4), "The starter has four attached frames and one Master Frame.");
        StructureData blueprint = structures.ReadBuiltInShips().Single(ship => ship.id == "builtin.kestrel-starter.v1");
        Assert.That(data.voxels, Is.EquivalentTo(blueprint.voxels));
        Assert.That(data.name, Is.EqualTo(blueprint.name));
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
        var entrances = FindDividerEntrances(data.voxels.ToDictionary(v => v.position, v => v.type)).ToArray();
        Assert.That(entrances, Has.Length.EqualTo(2), "The three-room starter should have two doorways.");
        var (axis, seam, across) = entrances[0];
        Vector3 localStart = new(0, 2.5f, 0);
        localStart[axis] = seam - 1.5f;
        localStart[2 - axis] = across;
        localStart *= VoxelMetrics.Size;
        Vector3 start = starter.transform.TransformPoint(localStart);
        player.transform.position = body.position = start;
        body.linearVelocity = Vector3.zero;
        Physics.SyncTransforms();
        Vector3 direction = axis == 0 ? starter.transform.right : starter.transform.forward;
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

    internal static void VerifyInterior(Dictionary<Vector3Int, VoxelType> cells, Vector3Int[] frames)
    {
        int size = FrameBlueprint.Size;
        foreach (Vector3Int frame in frames)
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            Vector3Int p = frame + new Vector3Int(x, 0, z);
            Assert.That(cells.TryGetValue(p, out VoxelType material), Is.True);
            if (FrameBlueprint.ContainsEdge(p)) Assert.That(material, Is.EqualTo(FrameBlueprint.MasterVoxelType(p)));
            else if (material != VoxelType.Ship_Metal)
            {
                Assert.That(material, Is.EqualTo(VoxelType.Dark_Ship_Metal));
                Assert.That(FrameBlueprint.ContainsEdge(p - frame), Is.True);
            }
        }
        Vector3Int outer = frames.OrderBy(p => p.x).ThenBy(p => p.z).First();
        Assert.That(cells[outer], Is.EqualTo(VoxelType.Dark_Ship_Metal));

        var dividers = ReadDividerCells(cells, frames);
        Assert.That(dividers, Is.Not.Empty);
        Assert.That(dividers.All(v => v.Key.y > 0 && v.Key.y < size && v.Value == VoxelType.Dark_Ship_Metal), Is.True);
        Assert.That(FindDividerEntrances(cells), Is.Not.Empty);
        foreach (var divider in dividers.Where(v => v.Key.y == 1 || v.Key.y == size - 1))
        {
            Vector3Int mirror = divider.Key;
            mirror.y = size - mirror.y;
            Assert.That(cells.TryGetValue(mirror, out VoxelType metal) && metal == VoxelType.Dark_Ship_Metal, Is.True);
        }
        foreach (var divider in dividers.Where(v => v.Key.y == 1))
        foreach (Vector3Int tangent in new[] { Vector3Int.right, Vector3Int.forward, Vector3Int.left, Vector3Int.back })
        {
            Vector3Int a = divider.Key, b = a + tangent;
            if (!cells.ContainsKey(b)) continue;
            var normal = new Vector3Int(tangent.z, 0, tangent.x);
            VerifyWallSide(cells, a, b, normal);
            VerifyWallSide(cells, a, b, -normal);
        }
    }

    private static void VerifyWallSide(Dictionary<Vector3Int, VoxelType> cells, Vector3Int a, Vector3Int b, Vector3Int normal)
    {
        for (int distance = 1; distance <= 4; distance++)
        {
            a += normal;
            b += normal;
            bool aOnDeck = cells.ContainsKey(a - Vector3Int.up), bOnDeck = cells.ContainsKey(b - Vector3Int.up);
            if (!aOnDeck || !bOnDeck)
            {
                Assert.That(aOnDeck || bOnDeck, Is.True, $"Hallway beside the hull is narrower than three at {a} and {b}");
                return;
            }
            if (distance <= 3)
                Assert.That(cells.ContainsKey(a) && cells.ContainsKey(b), Is.False,
                    $"Hallway between walls is narrower than three at {a} and {b}");
        }
    }

    private static KeyValuePair<Vector3Int, VoxelType>[] ReadDividerCells(Dictionary<Vector3Int, VoxelType> cells,
        Vector3Int[] frames) => cells.Where(v => v.Key.y > 0 && !frames.Any(f => FrameBlueprint.ContainsEdge(v.Key - f))).ToArray();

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

    internal static IEnumerable<(int axis, float seam, float center)> FindDividerEntrances(Dictionary<Vector3Int, VoxelType> cells)
    {
        foreach (Vector3Int wall in cells.Keys)
        {
            if (wall.y != 1 || !HasDoorPost(cells, wall)) continue;
            for (int axis = 0; axis <= 2; axis += 2)
            {
                int across = 2 - axis, seam = wall[axis], start = wall[across] + 1;
                Vector3Int far = wall;
                far[across] += 3;
                if (!HasDoorPost(cells, far)) continue;
                bool open = true;
                for (int a = start; a <= start + 1 && open; a++)
                for (int d = seam - 2; d <= seam + 1 && open; d++)
                {
                    Vector3Int floor = default;
                    floor[axis] = d;
                    floor[across] = a;
                    open = cells.ContainsKey(floor) && cells.ContainsKey(floor + Vector3Int.left) &&
                        cells.ContainsKey(floor + Vector3Int.right) && cells.ContainsKey(floor + Vector3Int.forward) &&
                        cells.ContainsKey(floor + Vector3Int.back);
                    for (int y = 1; y <= 4 && open; y++)
                        open = !cells.ContainsKey(floor + Vector3Int.up * y);
                }
                if (open) yield return (axis, seam - .5f, start + .5f);
            }
        }
    }

    private static bool HasDoorPost(Dictionary<Vector3Int, VoxelType> cells, Vector3Int post)
    {
        for (int y = 0; y < 5; y++)
            if (!cells.TryGetValue(post + Vector3Int.up * y, out VoxelType voxel) || voxel != VoxelType.Dark_Ship_Metal)
                return false;
        return true;
    }
}
