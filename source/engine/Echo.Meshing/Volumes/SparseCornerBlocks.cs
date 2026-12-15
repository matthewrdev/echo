namespace Echo.Meshing.Volumes;

// Direct-mapped, worker-local 4x4x4 bricks. Only touched sites are fetched.
// Missing sites are cached as NaN, which extraction already rejects. The full
// signed brick coordinate distinguishes collisions, including across zero.
internal readonly ref struct SparseCornerBlocks
{
    public const int Capacity = 16;
    public const int Sites = 64;
    private readonly Span<Grid> tags;
    private readonly Span<ulong> occupied;
    private readonly Span<float> distances;

    public SparseCornerBlocks(Span<Grid> tags, Span<ulong> occupied, Span<float> distances)
    {
        this.tags = tags;
        this.occupied = occupied;
        this.distances = distances;
        occupied.Clear();
    }

    public float Read(IReadOnlyDictionary<Grid, float> samples, Grid position)
    {
        var brick = new Grid(position.X >> 2, position.Y >> 2, position.Z >> 2);
        var slot = (brick.X ^ (brick.Y << 1) ^ (brick.Z << 2)) & (Capacity - 1);
        var site = (position.X & 3) | ((position.Y & 3) << 2) | ((position.Z & 3) << 4);
        var bit = 1UL << site;
        ref var mask = ref occupied[slot];
        ref var value = ref distances[slot * Sites + site];
        if (mask == 0 || tags[slot] != brick)
        {
            tags[slot] = brick;
            mask = 0;
        }
        else if ((mask & bit) != 0)
        {
            return value;
        }

        value = samples.TryGetValue(position, out var sample) ? sample : float.NaN;
        mask |= bit;
        return value;
    }
}
