using Echo.Geometry;
using Echo.Models;

namespace Echo.Optimization;

internal sealed class BundleAssembler
{
    private const int BatchTracks = 2048;
    private const int PartitionTracks = 64;
    private readonly Photo[] photos;
    private readonly List<CameraPose> cameras;
    private readonly List<Track> tracks;
    private readonly PointBlock[] blocks;
    private readonly int[][] parameters;
    private readonly int dimension;
    private readonly int stride;
    private readonly SchurEliminator eliminator;
    private readonly bool lowerOnly;
    private readonly IWorkPacing? pacing;
    private readonly ParallelOptions options;
    private readonly int[] offsets = new int[BatchTracks + 1];
    private readonly Evaluation[] evaluations;
    private readonly int capacity;

    public BundleAssembler(Photo[] photos, List<CameraPose> cameras, List<Track> tracks, PointBlock[] blocks,
        int[][] cameraIndices, int[] focalIndices, int radialIndex, int dimension, SchurEliminator eliminator,
        bool lowerOnly, int workers, IWorkPacing? pacing, CancellationToken cancellation)
    {
        this.photos = photos;
        this.cameras = cameras;
        this.tracks = tracks;
        this.blocks = blocks;
        this.dimension = dimension;
        this.eliminator = eliminator;
        this.lowerOnly = lowerOnly;
        this.pacing = pacing;
        options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        evaluations = Enumerable.Range(0, BatchTracks / PartitionTracks).Select(_ => new Evaluation()).ToArray();
        parameters = new int[cameras.Count][];
        for (var i = 0; i < cameras.Count; i++)
        {
            var indices = new int[dimension];
            cameraIndices[i].CopyTo(indices, 0);
            indices[6] = focalIndices[i];
            if (dimension == 9)
            {
                indices[7] = radialIndex;
                indices[8] = radialIndex + 1;
            }

            parameters[i] = indices;
        }

        // Weight, two residuals and the two camera Jacobians per observation.
        stride = 3 + 2 * dimension;
        capacity = eliminator.AssemblyScratch(checked(stride * Math.Max(16384, cameras.Count))).Length;
    }

    public void Assemble(RadialLens lens, double[] matrix, double[] rhs)
    {
        var first = 0;
        while (first < tracks.Count)
        {
            var count = 0;
            while (count < BatchTracks && first + count < tracks.Count)
            {
                var next = checked(offsets[count] + tracks[first + count].Observations.Count * stride);
                if (next > capacity)
                {
                    break;
                }

                offsets[++count] = next;
            }

            if (count == 0)
            {
                throw new InvalidOperationException("Insufficient Schur workspace for one bundle track.");
            }

            var partitions = (count + PartitionTracks - 1) / PartitionTracks;
            if (options.MaxDegreeOfParallelism == 1 || partitions == 1)
            {
                Prepare(first, 0, count, lens);
            }
            else
            {
                Parallel.For(0, partitions, options, partition =>
                    Prepare(first, partition, Math.Min(count, (partition + 1) * PartitionTracks), lens));
            }

            Accumulate(first, count, matrix, rhs);
            first += count;
        }
    }

    private void Prepare(int first, int partition, int end, RadialLens lens)
    {
        var evaluation = evaluations[partition];
        var scratch = eliminator.AssemblyScratch(capacity);
        var start = partition * PartitionTracks;
        var offset = offsets[start];
        Span<double> pu = stackalloc double[3];
        Span<double> pv = stackalloc double[3];
        for (var trackIndex = first + start; trackIndex < first + end; trackIndex++)
        {
            if (trackIndex % 256 == 0)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                pacing?.Checkpoint(options.CancellationToken);
            }

            var track = tracks[trackIndex];
            var block = blocks[trackIndex];
            block.Reset();
            for (var observationIndex = 0; observationIndex < track.Observations.Count; observationIndex++)
            {
                var observation = track.Observations[observationIndex];
                var ci = observation.Camera;
                var sample = scratch.Slice(offset, stride);
                offset += stride;
                sample[0] = 0;
                var ju = sample.Slice(3, dimension);
                var jv = sample.Slice(3 + dimension, dimension);
                if (!evaluation.Project(photos[ci], cameras[ci], track.Point))
                {
                    continue;
                }

                var scale = 1000.0 / photos[ci].Width;
                if (dimension == 9)
                {
                    evaluation.ApplyLens(lens, cameras[ci].FocalPixels, scale, ju, jv);
                }

                var ru = (observation.Pixel[0] - evaluation.U) * scale;
                var rv = (observation.Pixel[1] - evaluation.V) * scale;
                var error = Math.Sqrt(ru * ru + rv * rv);
                var weight = Math.Min(1, 3 / Math.Max(error, 1e-9));
                sample[0] = weight;
                sample[1] = ru;
                sample[2] = rv;
                var indices = parameters[ci];
                for (var j = 0; j < 6; j++)
                {
                    ju[j] = evaluation.CameraU[j] * scale;
                    jv[j] = evaluation.CameraV[j] * scale;
                }

                ju[6] = evaluation.FocalU * scale;
                jv[6] = evaluation.FocalV * scale;
                for (var j = 0; j < 3; j++)
                {
                    pu[j] = evaluation.PointU[j] * scale;
                    pv[j] = evaluation.PointV[j] * scale;
                }

                for (var j = 0; j < 3; j++)
                {
                    block.B[j] += weight * (pu[j] * ru + pv[j] * rv);
                    for (var k = 0; k < 3; k++)
                    {
                        block.H[j * 3 + k] += weight * (pu[j] * pu[k] + pv[j] * pv[k]);
                    }
                }

                for (var j = 0; j < indices.Length; j++)
                {
                    var row = indices[j];
                    if (row < 0)
                    {
                        continue;
                    }

                    ref var cross = ref block.GetCross(observationIndex * dimension + j, row);
                    cross.X += weight * (ju[j] * pu[0] + jv[j] * pv[0]);
                    cross.Y += weight * (ju[j] * pu[1] + jv[j] * pv[1]);
                    cross.Z += weight * (ju[j] * pu[2] + jv[j] * pv[2]);
                }
            }
        }
    }

    // Shared focal and radial entries must receive exactly the serial sequence
    // of additions, even when a projection disappears between iterations.
    private void Accumulate(int first, int count, double[] matrix, double[] rhs)
    {
        var scratch = eliminator.AssemblyScratch(capacity);
        var offset = 0;
        for (var index = first; index < first + count; index++)
        {
            foreach (var observation in tracks[index].Observations)
            {
                var sample = scratch.Slice(offset, stride);
                offset += stride;
                var weight = sample[0];
                if (weight == 0)
                {
                    continue;
                }

                var indices = parameters[observation.Camera];
                var ju = sample.Slice(3, dimension);
                var jv = sample.Slice(3 + dimension, dimension);
                for (var j = 0; j < dimension; j++)
                {
                    var row = indices[j];
                    if (row < 0)
                    {
                        continue;
                    }

                    rhs[row] += weight * (ju[j] * sample[1] + jv[j] * sample[2]);
                    // Pose indices precede focal and radial parameters.
                    var columns = lowerOnly ? j + 1 : dimension;
                    for (var k = 0; k < columns; k++)
                    {
                        if (indices[k] >= 0)
                        {
                            matrix[indices[k] * rhs.Length + row] += weight * (ju[j] * ju[k] + jv[j] * jv[k]);
                        }
                    }
                }
            }
        }
    }
}
