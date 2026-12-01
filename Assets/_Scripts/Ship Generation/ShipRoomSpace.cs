using System;
using UnityEngine;

internal static class ShipRoomSpace
{
    internal static bool Fits(ShipDeckPlan deck, byte[] cells, RectInt bounds, byte room, int width, int depth)
    {
        if (bounds.width < width || bounds.height < depth) return false;
        Span<int> rows = bounds.width <= 64 ? stackalloc int[bounds.width] : new int[bounds.width];
        rows.Clear();
        for (int z = bounds.yMin; z < bounds.yMax; z++)
        {
            int run = 0;
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                int i = deck.At(x, z);
                run = cells[i] == room && deck.Interior[i] ? run + 1 : 0;
                ref int row = ref rows[x - bounds.xMin];
                row = run >= width ? row + 1 : 0;
                if (row >= depth) return true;
            }
        }
        return false;
    }

    internal static bool FitsLarge(ShipDeckPlan deck, byte[] cells, RectInt bounds, byte room) =>
        Fits(deck, cells, bounds, room, 6, 4) || Fits(deck, cells, bounds, room, 4, 6);
}
