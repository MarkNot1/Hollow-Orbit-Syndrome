using System;

internal sealed class ShipDeckRoutes
{
    private readonly ShipDeckPlan deck;
    private readonly bool[] baseline, visited;
    private readonly int[] queue;

    internal ShipDeckRoutes(ShipDeckPlan deck)
    {
        this.deck = deck;
        int area = deck.Rooms.Length;
        baseline = new bool[area];
        visited = new bool[area];
        queue = new int[area];
        int start = deck.MasterSpawn;
        if ((uint)start >= area || !CanStand(deck.Rooms, start))
            for (start = 0; start < area && !CanStand(deck.Rooms, start); start++) { }
        if (start < area) Flood(deck.Rooms, start);
        Array.Copy(visited, baseline, area);
    }

    internal bool KeepsAccess(int start, int roomCount)
    {
        int rooms = Flood(deck.Trial, start);
        if (rooms != (1 << roomCount) - 1) return false;
        for (int i = 0; i < baseline.Length; i++)
            if (baseline[i] && !visited[i] && CanStand(deck.Trial, i)) return false;
        return true;
    }

    private int Flood(byte[] cells, int start)
    {
        Array.Clear(visited, 0, visited.Length);
        int count = 0, rooms = 0;
        Enqueue(cells, start, ref count);
        int width = deck.Width;
        for (int i = 0; i < count; i++)
        {
            int p = queue[i], x = p % width;
            byte room = cells[p];
            if (cells[p + 1] == room && cells[p + width] == room && cells[p + width + 1] == room)
                rooms |= 1 << (room - 1);
            if (x > 0) Enqueue(cells, p - 1, ref count);
            if (x + 2 < width) Enqueue(cells, p + 1, ref count);
            if (p >= width) Enqueue(cells, p - width, ref count);
            if (p + 2 * width < cells.Length) Enqueue(cells, p + width, ref count);
        }
        return rooms;
    }

    private void Enqueue(byte[] cells, int p, ref int count)
    {
        if (visited[p] || !CanStand(cells, p)) return;
        visited[p] = true;
        queue[count++] = p;
    }

    private bool CanStand(byte[] cells, int p)
    {
        int width = deck.Width;
        return p % width + 1 < width && p + width + 1 < cells.Length &&
            Open(cells, p) && Open(cells, p + 1) && Open(cells, p + width) && Open(cells, p + width + 1);
    }

    private bool Open(byte[] cells, int p) => deck.Interior[p] && cells[p] != ShipDeckPlan.Wall;
}
