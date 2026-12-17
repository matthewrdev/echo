using System.Buffers;
using System.Numerics;
using Echo.Models;
using Echo.Compute;

namespace Echo.Features;

public static class ScaleSpaceFeatures
{
    /// <summary>Detects SIFT-style keypoints and descriptors across Gaussian scale-space octaves.</summary>
    /// <seealso href="https://www.cs.ubc.ca/~lowe/papers/ijcv04.pdf">Lowe (2004), SIFT</seealso>
    public static List<Feature> Detect(ReadOnlySpan<float> pixels, int width, int height, int limit, CancellationToken cancellation, IComputeService? compute = null, ComputeBackend backend = ComputeBackend.Auto)
    {
        var invalid = width < 1 || height < 1 || pixels.Length != checked(width * height) || limit < 1;
        if (invalid)
        {
            throw new ArgumentException("Scale-space input dimensions and feature limit must be valid.");
        }

        cancellation.ThrowIfCancellationRequested();
        var candidates = new PriorityQueue<ScaleFeatureCandidate, double>();
        var basis = ArrayPool<float>.Shared.Rent(width * height);
        try
        {
            Blur(pixels, basis.AsSpan(0, width * height), width, height, Math.Sqrt(1.6 * 1.6 - .5 * .5), cancellation, compute, backend);
            var octaveScale = 1.0;
            while (Math.Min(width, height) >= 32)
            {
                var next = ProcessOctave(basis, width, height, octaveScale, limit, candidates, cancellation, compute, backend);
                ArrayPool<float>.Shared.Return(basis);
                basis = next;
                width /= 2;
                height /= 2;
                octaveScale *= 2;
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(basis);
        }

        var ordered = new List<ScaleFeatureCandidate>(candidates.Count);
        while (candidates.TryDequeue(out var candidate, out _))
        {
            ordered.Add(candidate);
        }

        ordered.Sort(Compare);
        var result = new List<Feature>(ordered.Count);
        foreach (var candidate in ordered)
        {
            result.Add(candidate.Feature);
        }

        return result;
    }

    private static void Blur(ReadOnlySpan<float> source, Span<float> destination, int width, int height, double sigma,
        CancellationToken cancellation, IComputeService? compute, ComputeBackend backend)
    {
        // Release the device before CPU differences, extrema and descriptors. Other
        // image workers can build their pyramids while this image describes points.
        using var acceleration = source.Length >= 16384 ? compute?.Open(backend, cancellation) : null;
        GaussianBlur.Apply(source, destination, width, height, sigma, cancellation, acceleration);
    }

    private static int Compare(ScaleFeatureCandidate left, ScaleFeatureCandidate right)
    {
        var response = right.Response.CompareTo(left.Response);
        return response != 0 ? response : left.Order.CompareTo(right.Order);
    }

    private static float[] ProcessOctave(float[] basis, int width, int height, double octaveScale, int limit,
        PriorityQueue<ScaleFeatureCandidate, double> candidates, CancellationToken cancellation, IComputeService? compute, ComputeBackend backend)
    {
        var length = width * height;
        var gaussian = new float[6][];
        var differences = new float[5][];
        gaussian[0] = basis;
        byte[]? mask = null;
        try
        {
            for (var layer = 1; layer < gaussian.Length; layer++)
            {
                gaussian[layer] = ArrayPool<float>.Shared.Rent(length);
            }

            var eligible = compute != null && length >= 16384 && 29L * length + 1024 <= compute.MemoryBudgetBytes;
            if (eligible)
            {
                using var session = compute!.Open(backend, cancellation);
                if (session is IComputeStreamingSession { SupportsStreaming: true } streaming)
                {
                    mask = ArrayPool<byte>.Shared.Rent(length);
                    GaussianCompute.BuildOctave(streaming, gaussian, width, height, mask.AsSpan(0, length), cancellation);
                }
            }

            var planes = new ScaleDifferencePlane[5];
            for (var layer = 1; layer < gaussian.Length; layer++)
            {
                if (mask != null)
                {
                    planes[layer - 1] = new ScaleDifferencePlane(gaussian[layer], gaussian[layer - 1]);
                    continue;
                }

                var previous = gaussian[layer - 1].AsSpan(0, length);
                var current = gaussian[layer].AsSpan(0, length);
                Blur(previous, current, width, height, GaussianCompute.LayerSigma(layer), cancellation, compute, backend);
                var buffer = ArrayPool<float>.Shared.Rent(length);
                differences[layer - 1] = buffer;
                Difference(current, previous, buffer.AsSpan(0, length));
                planes[layer - 1] = new ScaleDifferencePlane(buffer, null);
            }

            var keypoints = ScaleSpaceExtrema.Find(planes, width, height, cancellation, mask);
            Span<double> angles = stackalloc double[36];
            Span<float> descriptor = stackalloc float[128];
            var order = (int)Math.Log2(octaveScale) * limit * 36;
            foreach (var point in keypoints)
            {
                cancellation.ThrowIfCancellationRequested();
                if (candidates.Count >= limit && candidates.TryPeek(out _, out var minimum) && point.Response <= minimum)
                {
                    break;
                }

                var pixels = gaussian[point.Layer].AsSpan(0, length);
                var count = GradientDescriptor.Orientations(pixels, width, height, point, angles);
                for (var orientation = 0; orientation < count; orientation++)
                {
                    if (!GradientDescriptor.Describe(pixels, width, height, point, angles[orientation], descriptor))
                    {
                        continue;
                    }

                    var feature = new Feature
                    {
                        Kind = "scale-space",
                        X = point.X * octaveScale,
                        Y = point.Y * octaveScale,
                        Descriptor = descriptor.ToArray()
                    };
                    candidates.Enqueue(new ScaleFeatureCandidate(feature, point.Response, order++), point.Response);
                    if (candidates.Count > limit)
                    {
                        candidates.Dequeue();
                    }
                }
            }

            var nextWidth = width / 2;
            var nextHeight = height / 2;
            var next = ArrayPool<float>.Shared.Rent(nextWidth * nextHeight);
            for (var y = 0; y < nextHeight; y++)
            {
                for (var x = 0; x < nextWidth; x++)
                {
                    next[y * nextWidth + x] = gaussian[3][2 * y * width + 2 * x];
                }
            }

            return next;
        }
        finally
        {
            if (mask != null)
            {
                ArrayPool<byte>.Shared.Return(mask);
            }

            for (var layer = 1; layer < gaussian.Length; layer++)
            {
                if (gaussian[layer] != null)
                {
                    ArrayPool<float>.Shared.Return(gaussian[layer]);
                }

                if (differences[layer - 1] != null)
                {
                    ArrayPool<float>.Shared.Return(differences[layer - 1]);
                }
            }
        }
    }

    private static void Difference(ReadOnlySpan<float> current, ReadOnlySpan<float> previous, Span<float> result)
    {
        var index = 0;
        for (; index <= result.Length - Vector<float>.Count; index += Vector<float>.Count)
        {
            var difference = new Vector<float>(current[index..]) - new Vector<float>(previous[index..]);
            difference.CopyTo(result[index..]);
        }

        for (; index < result.Length; index++)
        {
            result[index] = current[index] - previous[index];
        }
    }
}
