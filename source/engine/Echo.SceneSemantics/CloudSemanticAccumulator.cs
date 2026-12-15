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
    private readonly Dictionary<long, CloudSemanticCell> cells = [];
    private readonly object gate = new();

    public CloudSemanticAccumulator(double cellSize, IReadOnlyList<CloudSemanticSource?> sources)
    {
        if (!double.IsFinite(cellSize) || cellSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize));
        }

        this.cellSize = cellSize;
        this.sources = sources;
    }

    public long LabelledPoints
    {
        get; private set;
    }

    public void Add(DenseSample[] samples, int count, CancellationToken cancellation)
    {
        var partitions = Echo.Resources.ResourceSizing.Workers(Math.Max(1, count / 65536));
        var options = new ParallelOptions { CancellationToken = cancellation, MaxDegreeOfParallelism = partitions };
        Parallel.For(0, partitions, options, partition =>
        {
            var start = (int)((long)count * partition / partitions);
            var end = (int)((long)count * (partition + 1) / partitions);
            var local = new Dictionary<long, CloudSemanticCell>();
            long labelled = 0;
            for (var index = start; index < end; index++)
            {
                if (TryLabel(samples[index], local))
                {
                    labelled++;
                }
            }

            Merge(local, labelled);
        });
    }

    public CloudSemanticGrid Build()
    {
        var keys = cells.Keys.ToArray();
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
        for (var index = 0; index < keys.Length; index++)
        {
            var cell = cells[keys[index]];
            grid.Counts[index] = cell.Count;
            grid.Vegetation[index] = (float)(cell.Vegetation / cell.Count);
            grid.Rock[index] = (float)(cell.Rock / cell.Count);
            grid.MultipleViews[index] = cell.MultipleViews;
        }

        return grid;
    }

    private bool TryLabel(DenseSample sample, Dictionary<long, CloudSemanticCell> local)
    {
        var known = sample.View >= 0 && sample.View < sources.Count && sources[sample.View] != null;
        if (!known || !CloudSemanticCellKey.TryPack(sample.X, sample.Y, sample.Z, cellSize, out var key))
        {
            return false;
        }

        var source = sources[sample.View]!;
        var projected = source.Projector.Project(new V3(sample.X, sample.Y, sample.Z));
        if (!projected.HasValue)
        {
            return false;
        }

        var u = projected.Value.X / source.Width;
        var v = projected.Value.Y / source.Height;
        var vegetation = SemanticProbabilities.Sample(source.Map, source.Map.VegetationSamples, u, v);
        var rock = SemanticProbabilities.Sample(source.Map, source.Map.RockSamples, u, v);
        if (!vegetation.HasValue || !rock.HasValue)
        {
            return false;
        }

        ref var cell = ref CollectionsMarshal.GetValueRefOrAddDefault(local, key, out var exists);
        if (!exists)
        {
            cell = new CloudSemanticCell();
        }

        cell.Add(vegetation.Value, rock.Value, sample.View);
        return true;
    }

    private void Merge(Dictionary<long, CloudSemanticCell> local, long labelled)
    {
        lock (gate)
        {
            LabelledPoints += labelled;
            foreach (var pair in local)
            {
                ref var cell = ref CollectionsMarshal.GetValueRefOrAddDefault(cells, pair.Key, out var exists);
                if (!exists)
                {
                    cell = new CloudSemanticCell();
                }

                cell.Merge(pair.Value);
            }
        }
    }
}
