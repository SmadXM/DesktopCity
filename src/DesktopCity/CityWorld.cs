namespace DesktopCity;

/// <summary>Compact deterministic city map. Road and water topology belongs to the seed and stays immutable.</summary>
public sealed class CityWorld
{
    public int Width { get; } = 18;
    public int Height { get; } = 18;
    public int Seed { get; }
    public string Layout { get; }
    public int Revision { get; private set; }

    private readonly Tile[] _baseTiles;
    private Tile[] _tiles;
    private static readonly Tile Outside = new(TileKind.Grass, 1, 0);

    public CityWorld(int seed, string layout = "riverside")
    {
        Seed = seed;
        Layout = layout is "garden" or "harbor" ? layout : "riverside";
        _baseTiles = new Tile[Width * Height];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            _baseTiles[Index(x, y)] = Layout switch
            {
                "garden" => GenerateGarden(x, y),
                "harbor" => GenerateHarbor(x, y),
                _ => Generate(x, y)
            };
        _tiles = (Tile[])_baseTiles.Clone();
    }

    private bool InBounds(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;
    private int Index(int x, int y) => y * Width + x;
    private static bool IsBuilding(TileKind kind) => kind is TileKind.Home or TileKind.Shop or TileKind.Office;
    private static bool IsProtected(TileKind kind) => kind is TileKind.Road or TileKind.Water;
    private static bool IsBuildable(TileKind kind) => kind is TileKind.Grass or TileKind.Home or TileKind.Shop or TileKind.Office or TileKind.Park or TileKind.Plaza;

    // Out-of-map is visual grass, never a buildable cell. This also keeps neighbor queries cheap and safe.
    public Tile GetTile(int x, int y) => InBounds(x, y) ? _tiles[Index(x, y)] : Outside;

    public bool TrySetTile(int x, int y, TileKind kind)
    {
        if (!InBounds(x, y) || !IsBuildable(kind)) return false;
        int index = Index(x, y);
        Tile old = _tiles[index];
        if (IsProtected(_baseTiles[index].Kind) || old.Kind == kind) return false;
        _tiles[index] = MakeTile(x, y, kind);
        Revision++;
        return true;
    }

    public bool TryUpgrade(int x, int y)
    {
        if (!InBounds(x, y)) return false;
        int index = Index(x, y);
        Tile old = _tiles[index];
        if (!IsBuilding(old.Kind) || old.Level >= 4) return false;
        _tiles[index] = old with { Level = old.Level + 1 };
        Revision++;
        return true;
    }

    public bool CanCycleVariant(int x, int y)
    {
        if (!InBounds(x, y)) return false;
        int index = Index(x, y);
        return !IsProtected(_baseTiles[index].Kind) && IsBuildable(_tiles[index].Kind);
    }

    public bool TryCycleVariant(int x, int y, int delta = 1)
    {
        if (!CanCycleVariant(x, y)) return false;
        // Reduce first to avoid overflow for int.MinValue/int.MaxValue; normalize negative steps.
        int step = delta % 8;
        if (step == 0) return false;
        int index = Index(x, y);
        Tile old = _tiles[index];
        int variant = (old.Variant + step + 8) % 8;
        _tiles[index] = old with { Variant = variant };
        Revision++;
        return true;
    }

    /// <summary>A detached row-major snapshot, so callers cannot mutate the live map.</summary>
    public Tile[] SnapshotTiles() => (Tile[])_tiles.Clone();

    /// <summary>Restore transactionally. A corrupt or mismatched snapshot cannot modify any cells.</summary>
    public bool TryRestoreTiles(Tile[] tiles)
    {
        if (tiles is null || tiles.Length != _baseTiles.Length) return false;
        // Validate the copy, not the caller's mutable storage.
        Tile[] copy = (Tile[])tiles.Clone();
        for (int i = 0; i < copy.Length; i++)
        {
            Tile tile = copy[i];
            Tile baseTile = _baseTiles[i];
            if (IsProtected(baseTile.Kind))
            {
                if (tile != baseTile) return false;
                continue;
            }
            if (!IsBuildable(tile.Kind) || tile.Variant is < 0 or > 7 ||
                (IsBuilding(tile.Kind) ? tile.Level is < 1 or > 4 : tile.Level != 1))
                return false;
        }
        _tiles = copy;
        Revision++;
        return true;
    }

    private uint Hash(int x, int y, int salt)
    {
        unchecked
        {
            uint n = (uint)Seed ^ ((uint)x * 0x9E3779B9u) ^ ((uint)y * 0x85EBCA6Bu) ^ ((uint)salt * 0xC2B2AE35u);
            n ^= n >> 16;
            n *= 0x7FEB352Du;
            n ^= n >> 15;
            n *= 0x846CA68Bu;
            return n ^ (n >> 16);
        }
    }

    private Tile MakeTile(int x, int y, TileKind kind, int level = 1)
        => new(kind, level, (int)(Hash(x, y, (int)kind + 31) % 8));

    private Tile GenerateGarden(int x, int y)
    {
        uint h = Hash(x, y, 13);
        // Two connected square rings, with deliberately offset approach streets.
        // This leaves a large, uninterrupted six-by-six public garden in the middle.
        bool outerRing = ((x is 2 or 15) && y is >= 2 and <= 15) ||
            ((y is 2 or 15) && x is >= 2 and <= 15);
        bool innerRing = ((x is 5 or 12) && y is >= 5 and <= 12) ||
            ((y is 5 or 12) && x is >= 5 and <= 12);
        bool approaches = (x == 8 && y is >= 2 and <= 5) ||
            (x == 9 && y is >= 12 and <= 15) ||
            (y == 8 && x is >= 2 and <= 5) ||
            (y == 9 && x is >= 12 and <= 15);
        if (outerRing || innerRing || approaches) return MakeTile(x, y, TileKind.Road);

        // The garden is crossed by broad, paved walking paths, with green quadrants.
        if (x is >= 6 and <= 11 && y is >= 6 and <= 11)
        {
            if (x is 8 or 9 || y is 8 or 9) return MakeTile(x, y, TileKind.Plaza);
            return MakeTile(x, y, (x is 6 or 11) && (y is 6 or 11) ? TileKind.Grass : TileKind.Park);
        }

        // Greenbelt with occasional detached homes facing the outer street.
        if (x < 2 || x > 15 || y < 2 || y > 15)
        {
            bool alongWestEast = (x is 1 or 16) && y is >= 3 and <= 14;
            bool alongNorthSouth = (y is 1 or 16) && x is >= 3 and <= 14;
            if ((alongWestEast && y is 4 or 5 or 7 or 10 or 12 or 13) ||
                (alongNorthSouth && x is 4 or 5 or 7 or 10 or 12 or 13))
                return MakeTile(x, y, TileKind.Home);
            // Open spaces at the ring corners and street approaches keep the outer gardens connected.
            return MakeTile(x, y, h % 3 == 0 ? TileKind.Grass : TileKind.Park);
        }

        // The four corner courts between the rings stay open, with cafes at the road-facing ends.
        bool cornerX = x is 3 or 4 or 13 or 14;
        bool cornerY = y is 3 or 4 or 13 or 14;
        if (cornerX && cornerY)
        {
            bool outerCorner = x is 3 or 14 && y is 3 or 14;
            if (outerCorner) return MakeTile(x, y, TileKind.Shop);
            return MakeTile(x, y, x is 4 or 13 && y is 4 or 13 ? TileKind.Park : TileKind.Plaza);
        }

        // Facing rows of modest homes, separated by pocket gardens and corner shops.
        // Every open cell at the side of a ring touches a street or another open court.
        if (x is 3 or 4 or 13 or 14)
        {
            if (y is 6 or 11 && x is 4 or 13) return MakeTile(x, y, TileKind.Shop);
            if (y is 7 or 10 && x is 3 or 14) return MakeTile(x, y, TileKind.Park);
            if (y is 5 or 12) return MakeTile(x, y, TileKind.Plaza);
            return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
        }
        if (x is 6 or 11 && y is 4 or 13) return MakeTile(x, y, TileKind.Shop);
        if (x is 7 or 10 && y is 3 or 14) return MakeTile(x, y, TileKind.Park);
        if (x is 5 or 12) return MakeTile(x, y, TileKind.Plaza);
        return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
    }

    private Tile GenerateHarbor(int x, int y)
    {
        uint h = Hash(x, y, 17);
        // A wide, stepped southern bay, not the riverside layout's narrow eastern channel.
        // The northmost inlet has a terrace immediately above it; every water cell joins the bay.
        if (y >= 15 || (y == 14 && x is >= 3 and <= 14) ||
            (y == 13 && x is >= 5 and <= 12) || (y == 12 && x is >= 7 and <= 10))
            return MakeTile(x, y, TileKind.Water);

        // Parallel avenues and four north-south streets stop at the inland quay.
        // All road terminals are intersections, and none cross the bay.
        if (((x is 2 or 7 or 12 or 15) && y is >= 3 and <= 11) ||
            ((y is 3 or 7 or 11) && x is >= 2 and <= 15))
            return MakeTile(x, y, TileKind.Road);

        // The harbor promenade follows the shoreline. Broad plazas stay accessible off the avenue;
        // landscaped tips on both sides frame the water without blocking the quay.
        if (y >= 12)
        {
            if (y == 12 && x is 1 or 16) return MakeTile(x, y, TileKind.Park);
            if (y >= 13 && x is 0 or 17) return MakeTile(x, y, TileKind.Park);
            return MakeTile(x, y, TileKind.Plaza);
        }

        // Low houses and green framing away from the waterfront commercial strip.
        if (x <= 1 || x >= 16)
        {
            if (x is 1 or 16 && y is 4 or 5 or 8 or 9)
                return MakeTile(x, y, TileKind.Home);
            if (x is 1 or 16 && y is 6 or 10)
                return MakeTile(x, y, TileKind.Shop);
            return MakeTile(x, y, h % 4 == 0 ? TileKind.Grass : TileKind.Park);
        }
        if (y <= 2)
        {
            if (y == 2 && x is 3 or 4 or 5 or 6 or 8 or 9 or 10 or 11 or 13 or 14)
                return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
            if (y == 1 && x is 4 or 6 or 9 or 11 or 14)
                return MakeTile(x, y, TileKind.Home);
            return MakeTile(x, y, h % 3 == 0 ? TileKind.Grass : TileKind.Park);
        }

        // Narrow open passages run through each block between streets, rather than enclosed courts.
        if (y is 5 or 9)
            return MakeTile(x, y, x is 4 or 5 && y == 5 ? TileKind.Park : TileKind.Plaza);

        // Northwest: townhouses and a market. Elsewhere: modest commercial blocks,
        // with a stronger office skyline facing the bay and a few small waterfront stores.
        if (x < 7 && y < 7)
        {
            if (x is 3 or 6 && y == 6) return MakeTile(x, y, TileKind.Shop);
            return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
        }
        if (y == 10 && x is 3 or 6 or 8 or 11 or 13 or 14)
            return MakeTile(x, y, TileKind.Shop, 1 + (int)(h % 2));
        if (y == 8 && x is 3 or 6) return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
        return MakeTile(x, y, TileKind.Office, 2 + (int)(h % 2));
    }

    private Tile Generate(int x, int y)
    {
        uint h = Hash(x, y, 7);
        // River against the eastern edge, with broad, vegetated bends at the ends.
        if (x >= 16 || (x == 15 && (y <= 1 || y >= 16)))
            return MakeTile(x, y, TileKind.Water);

        // Three north-south streets connect four east-west streets, all of which
        // terminate at another intersection. The shorter lower block has a pedestrian quay.
        if (((x is 3 or 8 or 13) && y is >= 3 and <= 15) ||
            ((y is 3 or 8 or 13 or 15) && x is >= 3 and <= 13))
            return MakeTile(x, y, TileKind.Road);

        // Continuous riverside promenade with a couple of cafes opening onto it.
        if (x >= 14)
        {
            if (x == 14 && y is 6 or 11) return MakeTile(x, y, TileKind.Shop);
            if (x == 15 && y is >= 3 and <= 14) return MakeTile(x, y, TileKind.Park);
            return MakeTile(x, y, y is 3 or 8 or 13 or 15 ? TileKind.Plaza : TileKind.Park);
        }

        // Quiet garden district on the back of the west street; larger green edge, not a featureless grid.
        if (x <= 2)
        {
            if (x == 2 && y is 4 or 5 or 6 or 9 or 10 or 11 or 14 or 16)
                return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
            if (x == 1 && y is 5 or 10 or 14) return MakeTile(x, y, TileKind.Home);
            if (x == 2 && y is 3 or 8 or 13 or 15) return MakeTile(x, y, TileKind.Plaza);
            return MakeTile(x, y, h % 5 == 0 ? TileKind.Grass : TileKind.Park);
        }

        // A low-rise north fringe faces the first avenue; grass and trees frame it from behind.
        if (y <= 2)
        {
            if (y == 2 && x is 4 or 5 or 6 or 7 or 9 or 10 or 11 or 12)
                return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
            if (y == 1 && x is 5 or 7 or 10 or 12)
                return MakeTile(x, y, TileKind.Home);
            return MakeTile(x, y, h % 4 == 0 ? TileKind.Grass : TileKind.Park);
        }

        if (y >= 16)
        {
            if (y == 16 && x is 4 or 5 or 7 or 9 or 11 or 12)
                return MakeTile(x, y, TileKind.Home);
            return MakeTile(x, y, h % 4 == 0 ? TileKind.Grass : TileKind.Park);
        }

        // This southern strip forms a compact row of corner stores and detached homes.
        if (y == 14)
        {
            if (x is 4 or 7 or 9 or 12) return MakeTile(x, y, TileKind.Shop);
            return MakeTile(x, y, x is 5 or 10 ? TileKind.Home : TileKind.Plaza);
        }

        // Four main blocks, each with a distinct use and interior breathing room.
        // Residential northwest courtyard.
        if (x < 8 && y < 8)
        {
            if ((x is 5 or 6) && (y is 5 or 6))
                return MakeTile(x, y, TileKind.Park);
            if ((x is 4 or 7) && (y is 4 or 7))
                return MakeTile(x, y, TileKind.Shop, 1 + (int)(h % 2));
            return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
        }

        // Northeast market and office square, taller perimeter separated by a bright plaza.
        if (x > 8 && y < 8)
        {
            if ((x is 10 or 11) && (y is 5 or 6))
                return MakeTile(x, y, TileKind.Plaza);
            if (x is 9 or 12 && y is 4 or 7)
                return MakeTile(x, y, TileKind.Office, 2 + (int)(h % 2));
            return MakeTile(x, y, TileKind.Shop, 1 + (int)(h % 2));
        }

        // Southwest mixed housing with an internal garden and a small shop corner.
        if (x < 8)
        {
            if ((x is 5 or 6) && (y is 10 or 11))
                return MakeTile(x, y, TileKind.Park);
            if ((x is 4 or 7) && y is 9 or 12)
                return MakeTile(x, y, TileKind.Shop);
            return MakeTile(x, y, TileKind.Home, 1 + (int)(h % 2));
        }

        // Southeast civic park: large lawn with plaza access in every direction.
        if ((x is 10 or 11) && (y is 10 or 11)) return MakeTile(x, y, TileKind.Park);
        if ((x is 9 or 12) && (y is 9 or 12)) return MakeTile(x, y, TileKind.Shop, 1 + (int)(h % 2));
        return MakeTile(x, y, TileKind.Plaza);
    }
}
