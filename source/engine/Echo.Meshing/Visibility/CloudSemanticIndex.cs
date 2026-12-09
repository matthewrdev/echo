using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Models;
using Echo.SceneSemantics;
using Echo.Storage;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Visibility;

/// <summary>
/// Looks up vegetation for mesh vertices in the dense cloud's semantic grid. Lookup costs one
/// hash probe per vertex, so the large pre-budget meshes no longer need a projection and
/// occlusion pass through every photograph.
/// </summary>
public sealed class CloudSemanticIndex
{
    private const int MinimumPoints = 4;

    private readonly CloudSemanticGrid grid;
    private readonly Dictionary<long, int> cells;

    public CloudSemanticIndex(CloudSemanticGrid grid)
    {
        var consistent = grid.Counts.Length == grid.Keys.Length && grid.Vegetation.Length == grid.Keys.Length
            && grid.Rock.Length == grid.Keys.Length && grid.MultipleViews.Length == grid.Keys.Length;
        if (!consistent || !double.IsFinite(grid.CellSize) || grid.CellSize <= 0)
        {
            throw new ArgumentException("The cloud semantic grid is inconsistent.", nameof(grid));
        }

        this.grid = grid;
        cells = new Dictionary<long, int>(grid.Keys.Length);
        for (var index = 0; index < grid.Keys.Length; index++)
        {
            cells.Add(grid.Keys[index], index);
        }
    }

    public int CellCount => grid.Keys.Length;

    /// <summary>
    /// Returns the evidence at a position: its own cell when it holds enough points, otherwise
    /// the surrounding 3 × 3 × 3 cells. Positions without cloud points (completed holes) stay
    /// unknown rather than inheriting a label.
    /// </summary>
    public CloudSemanticEvidence Evidence(V3 point)
    {
        var x = (long)Math.Floor(point.X / grid.CellSize);
        var y = (long)Math.Floor(point.Y / grid.CellSize);
        var z = (long)Math.Floor(point.Z / grid.CellSize);
        var own = Gather(x, y, z, 0);
        return own.Points >= MinimumPoints ? own : Gather(x, y, z, 1);
    }

    /// <summary>
    /// Labels vertices whose cloud evidence is mostly vegetation, has little rock and comes from
    /// at least two photographs, matching the photograph classifier's acceptance rule.
    /// </summary>
    public IReadOnlyList<bool> Label(Surface surface, CancellationToken cancellation, WorkBuffers? work = null)
    {
        IList<bool> result = work?.Filled(surface.Vertices.Count, false, new BoolRecordCodec()) ?? new bool[surface.Vertices.Count];
        var reader = new SurfaceGeometryReader(surface);
        var batch = new V3[4096];
        var labels = new bool[batch.Length];
        for (var start = 0; start < surface.Vertices.Count; start += batch.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var count = Math.Min(batch.Length, surface.Vertices.Count - start);
            reader.ReadVertices(start, batch.AsSpan(0, count));
            Parallel.For(0, count, index => labels[index] = Evidence(batch[index]).IsVegetation);
            RecordListOperations.Write(result, start, labels.AsSpan(0, count));
        }

        return (IReadOnlyList<bool>)result;
    }

    private CloudSemanticEvidence Gather(long x, long y, long z, int radius)
    {
        long points = 0;
        double vegetation = 0;
        double rock = 0;
        var multipleViews = false;
        for (var dz = -radius; dz <= radius; dz++)
        {
            for (var dy = -radius; dy <= radius; dy++)
            {
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var index = -1;
                    var found = CloudSemanticCellKey.TryPack(x + dx, y + dy, z + dz, out var key)
                        && cells.TryGetValue(key, out index);
                    if (!found)
                    {
                        continue;
                    }

                    var count = grid.Counts[index];
                    points += count;
                    vegetation += grid.Vegetation[index] * count;
                    rock += grid.Rock[index] * count;
                    multipleViews |= grid.MultipleViews[index];
                }
            }
        }

        return points == 0
            ? new CloudSemanticEvidence(0, 0, 0, false)
            : new CloudSemanticEvidence(points, vegetation / points, rock / points, multipleViews);
    }
}
