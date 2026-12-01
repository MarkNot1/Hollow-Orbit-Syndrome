using System;
using UnityEngine;

internal static class ShipBulkhead
{
    private const int HallwayWidth = 3;

    internal readonly struct Cut
    {
        internal readonly bool AlongX;
        internal readonly int Position, AcrossStart, AcrossEnd, Slope;

        internal Cut(bool alongX, int position, int start, int end, int slope) =>
            (AlongX, Position, AcrossStart, AcrossEnd, Slope) = (alongX, position, start, end, slope);

        internal int At(int across) =>
            Position + Slope * Mathf.Clamp((across - AcrossStart) / 3 - (AcrossEnd - AcrossStart) / 6, -2, 2);

        internal bool High(int x, int z) => AlongX ? x >= At(z) : z >= At(x);
    }

    internal static bool Stage(ShipDeckPlan deck, RectInt bounds, byte room, byte next, Cut cut)
    {
        Array.Copy(deck.Rooms, deck.Trial, deck.Rooms.Length);
        int solid = 0;
        for (int z = bounds.yMin; z < bounds.yMax; z++)
        for (int x = bounds.xMin; x < bounds.xMax; x++)
        {
            int i = deck.At(x, z);
            if (deck.Rooms[i] != room || !cut.High(x, z)) continue;
            bool boundary = LowNeighbor(deck, x - 1, z, room, cut) || LowNeighbor(deck, x + 1, z, room, cut) ||
                LowNeighbor(deck, x, z - 1, room, cut) || LowNeighbor(deck, x, z + 1, room, cut);
            if (boundary && deck.Reserved[i] != 0) return false;
            deck.Trial[i] = boundary ? ShipDeckPlan.Wall : next;
            if (boundary && deck.Clear[i]) solid++;
        }
        return solid > 2;
    }

    private static bool LowNeighbor(ShipDeckPlan deck, int x, int z, byte room, Cut cut) =>
        (uint)x < deck.Width && (uint)z < deck.Length && deck.Rooms[deck.At(x, z)] == room && !cut.High(x, z);

    internal static bool HasClearance(ShipDeckPlan deck, RectInt bounds)
    {
        for (int z = bounds.yMin; z < bounds.yMax; z++)
        for (int x = bounds.xMin; x < bounds.xMax; x++)
        {
            int i = deck.At(x, z);
            if (deck.Trial[i] != ShipDeckPlan.Wall || deck.Rooms[i] == ShipDeckPlan.Wall) continue;
            if (CrowdsRun(deck, x, z, 1, 0) || CrowdsRun(deck, x, z, -1, 0) ||
                CrowdsRun(deck, x, z, 0, 1) || CrowdsRun(deck, x, z, 0, -1)) return false;
        }
        return true;
    }

    private static bool CrowdsRun(ShipDeckPlan deck, int x, int z, int dx, int dz) =>
        Cell(deck, x + dx, z + dz) == ShipDeckPlan.Wall &&
        (CrowdsSide(deck, x, z, dx, dz, dz, dx) || CrowdsSide(deck, x, z, dx, dz, -dz, -dx));

    private static bool CrowdsSide(ShipDeckPlan deck, int x, int z, int dx, int dz, int nx, int nz)
    {
        // The extra row accounts for the hull occupying the last row of deck.
        for (int step = 0; step <= HallwayWidth; step++)
        {
            x += nx;
            z += nz;
            byte a = Cell(deck, x, z), b = Cell(deck, x + dx, z + dz);
            if (a == 0 || b == 0) return a == b;
            if (step < HallwayWidth && a == ShipDeckPlan.Wall && b == ShipDeckPlan.Wall) return true;
        }
        return false;
    }

    private static byte Cell(ShipDeckPlan deck, int x, int z)
    {
        if ((uint)x >= deck.Width || (uint)z >= deck.Length) return 0;
        int i = deck.At(x, z);
        byte cell = deck.Trial[i];
        return cell != 0 && !deck.Clear[i] ? ShipDeckPlan.Wall : cell;
    }

    internal static void CloseGaps(ShipDeckPlan deck, RectInt bounds, byte room, ShipDoorway door)
    {
        bool filled;
        do
        {
            filled = false;
            for (int z = bounds.yMin; z < bounds.yMax; z++)
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                int i = deck.At(x, z);
                if (deck.Rooms[i] != room || deck.Trial[i] == ShipDeckPlan.Wall || !deck.Clear[i] ||
                    deck.Reserved[i] != 0 || door.Protects(x, z)) continue;
                if (!BridgesGap(deck, x, z, 1, 0) && !BridgesGap(deck, x, z, 0, 1)) continue;
                deck.Trial[i] = ShipDeckPlan.Wall;
                filled = true;
            }
        } while (filled);
    }

    private static bool BridgesGap(ShipDeckPlan deck, int x, int z, int dx, int dz)
    {
        if (Cell(deck, x - dx, z - dz) != ShipDeckPlan.Wall || Cell(deck, x + dx, z + dz) != ShipDeckPlan.Wall)
            return false;
        return deck.Trial[deck.At(x - dx, z - dz)] == ShipDeckPlan.Wall ||
            deck.Trial[deck.At(x + dx, z + dz)] == ShipDeckPlan.Wall;
    }
}
