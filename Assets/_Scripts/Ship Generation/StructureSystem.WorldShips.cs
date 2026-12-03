using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;

public sealed partial class StructureSystem
{
    private static readonly ProfilerMarker GenerateShipMarker = new("Ships.GenerateSite");
    private readonly HashSet<Vector2Int> generatedSites = new();
    private readonly HashSet<Vector2Int> queuedSites = new();
    private readonly Queue<Vector2Int> readySites = new();
    private string shipSitePrefix;

    private void ResetShipSites()
    {
        generatedSites.Clear();
        queuedSites.Clear();
        readySites.Clear();
        shipSitePrefix = null;
        if (world == null || !world.IsTerrainReady) return;

        shipSitePrefix = WorldShipLayout.IdPrefix(world.mapSeedOffset);
        GetComponentsInChildren(false, loaded);
        foreach (VoxelStructure ship in loaded) RememberShipSite(ship.Id);
        loaded.Clear();
        foreach (var ship in unloaded) RememberShipSite(ship.data.id);
        QueueShipSite(Vector2Int.zero);
        foreach (Vector3Int chunk in world.worldData.chunkDictionary.Keys) OnShipTerrainRendered(chunk, null);
    }

    private void RememberShipSite(string id)
    {
        if (!id.StartsWith(shipSitePrefix, StringComparison.Ordinal)) return;
        var key = id.AsSpan(shipSitePrefix.Length);
        int separator = key.IndexOf(':');
        if (separator >= 0 && int.TryParse(key[..separator], out int x) && int.TryParse(key[(separator + 1)..], out int z))
            generatedSites.Add(new Vector2Int(x, z));
    }

    private void OnShipTerrainRendered(Vector3Int chunk, ChunkRenderer _)
    {
        if (chunk.y != 0 || shipSitePrefix == null || !world.IsTerrainReady) return;
        Vector2Int first = WorldShipLayout.RegionAt(chunk);
        Vector2Int last = WorldShipLayout.RegionAt(chunk + new Vector3Int(world.chunkSize - 1, 0, world.chunkSize - 1));
        for (int x = first.x; x <= last.x; x++)
        for (int z = first.y; z <= last.y; z++)
            QueueShipSite(new Vector2Int(x, z));
    }

    private void QueueShipSite(Vector2Int site)
    {
        if (generatedSites.Contains(site) || queuedSites.Contains(site)) return;
        if (!IsShipSiteReady(WorldShipLayout.Center(world.mapSeedOffset, site))) return;
        queuedSites.Add(site);
        readySites.Enqueue(site);
    }

    private bool IsShipSiteReady(Vector2Int center)
    {
        Vector3Int location = new(center.x, 0, center.y);
        if (!world.worldData.chunkDictionary.ContainsKey(WorldDataHelper.ChunkPositionFromVoxelCoords(world, location)))
            return false;
        Vector3Int radius = new(WorldShipLayout.Radius, 0, WorldShipLayout.Radius);
        Vector3Int first = WorldDataHelper.ChunkPositionFromVoxelCoords(world, location - radius);
        Vector3Int last = WorldDataHelper.ChunkPositionFromVoxelCoords(world, location + radius);
        for (int x = first.x; x <= last.x; x += world.chunkSize)
        for (int z = first.z; z <= last.z; z += world.chunkSize)
            if (!world.worldData.chunkDataDictionary.ContainsKey(new Vector3Int(x, 0, z))) return false;
        return true;
    }

    private void LateUpdate()
    {
        if (readySites.Count == 0 || world == null || !world.IsTerrainReady) return;
        Vector2Int site = readySites.Dequeue();
        queuedSites.Remove(site);
        Vector2Int center = WorldShipLayout.Center(world.mapSeedOffset, site);
        if (!IsShipSiteReady(center)) return;

        using var timer = GenerateShipMarker.Auto();
        try
        {
            int turn = 0;
            StructureData ship = site == Vector2Int.zero ? ReadShipCatalog().BuildStarter()
                : WorldShipLayout.Generate(world.mapSeedOffset, site, out turn);
            ship.id = WorldShipLayout.SiteId(shipSitePrefix, site);
            ship.rotation = Quaternion.Euler(0, 90 * turn, 0);
            if (!TrySetShipElevation(ship, center, turn)) return;
            SpawnStructure(ship, transform);
            generatedSites.Add(site);
        }
        catch (Exception error)
        {
            generatedSites.Add(site);
            Debug.LogError($"Could not generate ship at {site}. {error.Message}", this);
        }
    }

    private bool TrySetShipElevation(StructureData ship, Vector2Int center, int turn)
    {
        int size = FrameBlueprint.Size;
        Span<Vector3Int> bays = stackalloc Vector3Int[ship.frameOrigins.Count + 1];
        Vector3Int min = bays[0] = WorldShipLayout.RotatedMin(Vector3Int.zero, turn), max = min;
        for (int i = 1; i < bays.Length; i++)
        {
            bays[i] = WorldShipLayout.RotatedMin(ship.frameOrigins[i - 1], turn);
            min = Vector3Int.Min(min, bays[i]);
            max = Vector3Int.Max(max, bays[i]);
        }
        max += new Vector3Int(size - 1, 0, size - 1);
        Vector3Int anchor = new(center.x - (min.x + max.x) / 2, 0, center.y - (min.z + max.z) / 2);
        int highest = -1;
        foreach (Vector3Int bay in bays)
        {
            Vector3Int start = anchor + bay;
            for (int x = start.x; x < start.x + size; x++)
            for (int z = start.z; z < start.z + size; z++)
            {
                Vector3Int chunk = WorldDataHelper.ChunkPositionFromVoxelCoords(world, new Vector3Int(x, 0, z));
                ChunkData terrain = world.worldData.chunkDataDictionary[chunk];
                highest = Mathf.Max(highest, terrain.GetFarSurfaceColumn(x - chunk.x, z - chunk.z).topY);
            }
        }
        if (highest < 0) return false;
        anchor.y = highest + 1;
        ship.position = (Vector3)anchor * VoxelMetrics.Size;

        // Use the authoritative terrain columns for height and existing colliders for occupancy.
        Vector3 bayCenter = Vector3.one * ((size - 1) * VoxelMetrics.Size * .5f);
        Vector3 halfSize = Vector3.one * (size * VoxelMetrics.Size * .5f - .005f);
        Physics.SyncTransforms();
        foreach (Vector3Int bay in bays)
            if (!IsSpaceFree((Vector3)(anchor + bay) * VoxelMetrics.Size + bayCenter, Quaternion.identity, halfSize))
                return false;
        return true;
    }
}
