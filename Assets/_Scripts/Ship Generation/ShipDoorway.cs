internal readonly struct ShipDoorway
{
    private const byte Approach = 1;
    internal const byte Opening = 2, Post = 3;
    private readonly bool alongX;
    private readonly int seam, lane;

    internal ShipDoorway(ShipBulkhead.Cut cut, int lane) =>
        (alongX, seam, this.lane) = (cut.AlongX, cut.At(lane), lane);

    internal int Entry(ShipDeckPlan deck) => deck.At(alongX, seam - 1, lane);

    internal bool Fits(ShipDeckPlan deck, byte room, ShipBulkhead.Cut cut)
    {
        int length = alongX ? deck.Width : deck.Length, width = alongX ? deck.Length : deck.Width;
        if (seam < 2 || seam + 1 >= length || lane < 1 || lane + 2 >= width || seam != cut.At(lane + 1) ||
            !FitsPost(deck, room, lane - 1) || !FitsPost(deck, room, lane + 2)) return false;
        for (int across = lane; across <= lane + 1; across++)
        for (int along = seam - 2; along <= seam + 1; along++)
        {
            int i = deck.At(alongX, along, across);
            if (!deck.Interior[i] || deck.Rooms[i] != room ||
                (deck.Trial[i] == ShipDeckPlan.Wall) != (along == seam) ||
                (along != seam - 2 && deck.Reserved[i] == Opening)) return false;
        }
        return true;
    }

    private bool FitsPost(ShipDeckPlan deck, byte room, int across)
    {
        int i = deck.At(alongX, seam, across);
        byte cell = deck.Rooms[i];
        return deck.Reserved[i] == 0 && (cell == room || cell == ShipDeckPlan.Wall || cell != 0 && !deck.Interior[i]);
    }

    internal bool Protects(int x, int z)
    {
        int along = alongX ? x : z, across = alongX ? z : x;
        return (uint)(across - lane) < 2 && (uint)(along - seam + 2) < 4;
    }

    internal void Carve(ShipDeckPlan deck, byte room)
    {
        deck.Trial[deck.At(alongX, seam, lane - 1)] = ShipDeckPlan.Wall;
        deck.Trial[deck.At(alongX, seam, lane)] = room;
        deck.Trial[deck.At(alongX, seam, lane + 1)] = room;
        deck.Trial[deck.At(alongX, seam, lane + 2)] = ShipDeckPlan.Wall;
    }

    internal void Reserve(ShipDeckPlan deck)
    {
        deck.Reserved[deck.At(alongX, seam, lane - 1)] = Post;
        deck.Reserved[deck.At(alongX, seam, lane + 2)] = Post;
        for (int across = lane; across <= lane + 1; across++)
        for (int along = seam - 2; along <= seam + 1; along++)
        {
            int i = deck.At(alongX, along, across);
            if (along == seam) deck.Reserved[i] = Opening;
            else if (deck.Reserved[i] == 0) deck.Reserved[i] = Approach;
        }
    }
}
