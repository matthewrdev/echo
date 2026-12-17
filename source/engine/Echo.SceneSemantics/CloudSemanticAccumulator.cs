using System.Runtime.InteropServices;
using Echo.Geometry;
using Echo.Models;

namespace Echo.SceneSemantics;

/// <summary>
/// Streams dense-cloud points into a sparse semantic grid. A point is labelled from its own
/// source photograph at the pixel it was measured from, so it never borrows the label of a
/// foreground object the way a mesh vertex projected into an arbitrary photo can.
/// </summary>
public sealed class CloudSemanticAccumulator
{
    private readonly double cellSize;
    private readonly IReadOnlyList<CloudSemanticSource?> sources;
    private const int stripeCount = 16;
    private readonly Dictionary<long, CloudSemanticCell>[] cells = new Dictionary<long, CloudSemanticCell>[stripeCount];
    private long labelledPoints;

    public CloudSemanticAccumulator(double cellSize, IReadOnlyList<CloudSemanticSource?> sources)
    {
        if (!double.IsFinite(cellSize) || cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize));
        }

        this.cellSize = cellSize;
        this.sources = sources;
        for (var index = 0; index < cells.Length; index++)
        {
            cells[index] = [];
        }
    }

    public long LabelledPoints => Interlocked.Read(ref labelledPoints);

    public void Add(DenseSample[] samples, int count, CancellationToken cancellation)
    {
        var partitions = Echo.Resources.ResourceSizing.Workers(Math.Max(1, count / 65536));
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = partitions };
        var totals = new Dictionary<long, CloudSemanticCell>[partitions][];
        var counts = new long[partitions];
        Parallel.For(0, partitions, options, partition =>
        {
            var start = (int)((long)count * partition / partitions);
            var end = (int)((long)count * (partition + 1) / partitions);
            var local = new Dictionary<long, CloudSemanticCell>[stripeCount];
            for (var index = 0; index < local.Length; index++)
            {
                local[index] = [];
            }

            totals[partition] = local;
            long labelled = 0;
            for (var index = start; index < end; index++)
            {
                var sample = samples[index];
                if ((uint)sample.View >= sources.Count || sources[sample.View] is not { } source)
                {
                    continue;
                }

                var point = new V3(sample.X, sample.Y, sample.Z);
                var pair = index + 1 < end && samples[index + 1].View == sample.View;
                if (pair && System.Runtime.Intrinsics.Vector128.IsHardwareAccelerated)
                {
                    var next = samples[++index];
                    source.Projector.ProjectPair(point, new V3(next.X, next.Y, next.Z), out var a, out var b);
                    labelled += TryLabel(sample, source, a, local) ? 1 : 0;
                    labelled += TryLabel(next, source, b, local) ? 1 : 0;
                }
                else if (source.Projector.Project(point) is { } projected)
                {
                    labelled += TryLabel(sample, source, projected, local) ? 1 : 0;
                }
            }

            counts[partition] = labelled;
        });

        // Each key has one owner. Keep the same partition boundaries and
        // accumulate each cell in input order, independent of worker timing.
        Parallel.For(0, stripeCount, options, stripe =>
        {
            var target = cells[stripe];
            lock (target)
            {
                foreach (var partition in totals)
                {
                    Merge(target, partition[stripe]);
                }
            }
        });
        Interlocked.Add(ref labelledPoints, counts.Sum());
    }

    public CloudSemanticGrid Build()
    {
        var keys = GC.AllocateUninitializedArray<long>(cells.Sum(stripe => stripe.Count));
        var offset = 0;
        foreach (var stripe in cells)
        {
            stripe.Keys.CopyTo(keys, offset);
            offset += stripe.Count;
        }

        Array.Sort(keys);
        var grid = new CloudSemanticGrid
        {
            CellSize = cellSize,
            Keys = keys,
            Counts = new int[keys.Length],
            Vegetation = new float[keys.Length],
            Rock = new float[keys.Length],
            MultipleViews = new bool[keys.Length]
        };
        var workers = Echo.Resources.ResourceSizing.Workers(Math.Max(1, keys.Length / 65536));
        Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, worker =>
        {
            var start = (int)((long)keys.Length * worker / workers);
            var end = (int)((long)keys.Length * (worker + 1) / workers);
            for (var index = start; index < end; index++)
            {
                var key = keys[index];
                var cell = cells[Stripe(key)][key];
                grid.Counts[index] = cell.Count;
                grid.Vegetation[index] = (float)(cell.Vegetation / cell.Count);
                grid.Rock[index] = (float)(cell.Rock / cell.Count);
                grid.MultipleViews[index] = cell.MultipleViews;
            }
        });

        return grid;
    }

    private bool TryLabel(DenseSample sample, CloudSemanticSource source, V3 projected, Dictionary<long, CloudSemanticCell>[] local)
    {
        if (!(projected.Z > 1e-8) || !CloudSemanticCellKey.TryPack(sample.X, sample.Y, sample.Z, cellSize, out var key))
        {
            return false;
        }

        var u = projected.X / source.Width;
        var v = projected.Y / source.Height;
        if (!SemanticProbabilities.TrySampleMaterials(source.Map, u, v, out var vegetation, out var rock))
        {
            return false;
        }

        ref var cell = ref CollectionsMarshal.GetValueRefOrAddDefault(local[Stripe(key)], key, out var exists);
        if (!exists)
        {
            cell = new CloudSemanticCell();
        }

        cell.Add(vegetation, rock, sample.View);
        return true;
    }

    private int Stripe(long key) => (int)((key ^ (key >> 21) ^ (key >> 42)) & (stripeCount - 1));

    private void Merge(Dictionary<long, CloudSemanticCell> target, Dictionary<long, CloudSemanticCell> local)
    {
        foreach (var pair in local)
        {
            ref var cell = ref CollectionsMarshal.GetValueRefOrAddDefault(target, pair.Key, out var exists);
            if (!exists)
            {
                cell = new CloudSemanticCell();
            }

            cell.Merge(pair.Value);
        }
    }
}
