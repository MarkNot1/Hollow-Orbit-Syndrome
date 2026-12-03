using System;
using System.Collections.Generic;
using UnityEngine;

internal static class ShipCompartments
{
    internal const int MaxRooms = 8;

    internal static ShipDeckPlan Plan(HashSet<Vector3Int> occupied, Vector3Int min, Vector3Int max, uint seed, int roomLimit)
    {
        var deck = new ShipDeckPlan(occupied, min, max);
        var routes = new ShipDeckRoutes(deck);
        var random = new System.Random(unchecked((int)seed));
        byte count = 1, equipmentRoom = 1;
        for (byte room = 1; room <= count && count < roomLimit; room++)
            while (count < roomLimit && TrySplit(deck, routes, room, (byte)(count + 1), random, ref equipmentRoom))
                count++;
        deck.RoomCount = count;
        return deck;
    }

    private static bool TrySplit(ShipDeckPlan deck, ShipDeckRoutes routes, byte room, byte next, System.Random random,
        ref byte equipmentRoom)
    {
        RectInt bounds = deck.Bounds(room);
        bool large = room == equipmentRoom && ShipRoomSpace.FitsLarge(deck, deck.Rooms, bounds, room);
        bool alongX = bounds.width > bounds.height;
        if (bounds.width >= 9 && bounds.height >= 9 && random.Next(3) == 0) alongX = !alongX;
        int slope = random.Next(2) == 0 ? 1 : -1;
        bool angledFirst = random.Next(2) == 0;
        for (int axis = 0; axis < 2; axis++, alongX = !alongX)
        {
            int low = alongX ? bounds.xMin : bounds.yMin, high = alongX ? bounds.xMax : bounds.yMax;
            int start = alongX ? bounds.yMin : bounds.xMin, end = alongX ? bounds.yMax : bounds.xMax;
            if (high - low < 9 || end - start < 4) continue;
            bool canAngle = end - start >= 9;
            int passes = canAngle ? 2 : 1;
            int middle = (low + high) / 2 + random.Next(-1, 2);
            int side = random.Next(2) == 0 ? -1 : 1;
            for (int pass = 0; pass < passes; pass++)
            for (int step = 0; step < 7; step++)
            {
                int position = middle + side * ((step + 1) / 2) * (step % 2 == 0 ? -1 : 1);
                if (position < low + 4 || position > high - 4) continue;
                int angle = canAngle && (pass == 0) == angledFirst ? slope : 0;
                var cut = new ShipBulkhead.Cut(alongX, position, start, end, angle);
                if (!TryCut(deck, routes, bounds, cut, room, next, large, random, out byte keepLarge)) continue;
                if (large) equipmentRoom = keepLarge;
                return true;
            }
        }
        return false;
    }

    private static bool TryCut(ShipDeckPlan deck, ShipDeckRoutes routes, RectInt bounds, ShipBulkhead.Cut cut,
        byte room, byte next, bool large, System.Random random, out byte keepLarge)
    {
        keepLarge = room;
        if (!ShipBulkhead.Stage(deck, bounds, room, next, cut) || !FitsRooms(deck, bounds, room, next)) return false;

        Array.Copy(deck.Trial, deck.Staged, deck.Trial.Length);
        var limits = new RectInt(0, 0, deck.Width, deck.Length);
        int slots = cut.AcrossEnd - cut.AcrossStart - 1;
        int first = random.Next(slots);
        for (int i = 0; i < slots; i++)
        {
            var door = new ShipDoorway(cut, cut.AcrossStart + (first + i) % slots);
            if (!door.Fits(deck, room, cut)) continue;
            door.Carve(deck, next);
            ShipBulkhead.CloseGaps(deck, bounds, room, door);
            bool keepRoom = !large || ShipRoomSpace.FitsLarge(deck, deck.Trial, bounds, room);
            if ((keepRoom || ShipRoomSpace.FitsLarge(deck, deck.Trial, bounds, next)) &&
                FitsRooms(deck, bounds, room, next) && ShipBulkhead.HasClearance(deck, limits) &&
                routes.KeepsAccess(door.Entry(deck), next))
            {
                keepLarge = keepRoom ? room : next;
                door.Reserve(deck);
                Array.Copy(deck.Trial, deck.Rooms, deck.Rooms.Length);
                return true;
            }
            Array.Copy(deck.Staged, deck.Trial, deck.Trial.Length);
        }
        return false;
    }

    private static bool FitsRooms(ShipDeckPlan deck, RectInt bounds, byte room, byte next) =>
        ShipRoomSpace.Fits(deck, deck.Trial, bounds, room, 4, 4) && ShipRoomSpace.Fits(deck, deck.Trial, bounds, next, 4, 4);
}
