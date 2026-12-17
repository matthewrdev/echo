using Echo.Compute;

namespace Echo.Features;

internal static class GaussianCompute
{
    public static void Apply(IComputeSession session, ReadOnlySpan<float> source, Span<float> destination,
        int width, int height, double sigma, CancellationToken cancellation)
    {
        var radius = (int)Math.Ceiling(4 * sigma);
        Span<float> weights = stackalloc float[2 * radius + 1];
        FillWeights(sigma, radius, weights);
        cancellation.ThrowIfCancellationRequested();
        session.Upload<float>(0, source);
        session.Allocate(1, checked(width * height * sizeof(float)));
        session.Allocate(2, checked(width * height * sizeof(float)));
        session.Upload<float>(3, weights);
        session.Dispatch(ComputeKernel.GaussianHorizontal, width * height, [width, height, radius]);
        session.Dispatch(ComputeKernel.GaussianVertical, width * height, [width, height, radius]);
        session.Read<float>(2, destination);
    }

    public static void BuildOctave(IComputeStreamingSession session, float[][] gaussian, int width, int height,
        Span<byte> mask, CancellationToken cancellation)
    {
        var length = checked(width * height);
        var bytes = checked(length * sizeof(float));
        session.Upload<float>(0, gaussian[0].AsSpan(0, length));
        session.Allocate(6, bytes);
        Span<float> weights = stackalloc float[64];
        for (var layer = 1; layer <= 5; layer++)
        {
            cancellation.ThrowIfCancellationRequested();
            var sigma = LayerSigma(layer);
            var radius = (int)Math.Ceiling(4 * sigma);
            var kernel = weights[..(2 * radius + 1)];
            FillWeights(sigma, radius, kernel);
            session.Upload<float>(6 + layer, kernel);
            session.Allocate(layer, bytes);
            session.DispatchBound(ComputeKernel.GaussianHorizontal, length, [width, height, radius], [layer - 1, 6, layer, 6 + layer]);
            session.DispatchBound(ComputeKernel.GaussianVertical, length, [width, height, radius], [layer - 1, 6, layer, 6 + layer]);
        }

        session.Allocate(12, length);
        session.DispatchBound(ComputeKernel.ScaleExtrema, length, [width, height], [0, 1, 2, 3, 4, 5, 12]);
        session.Read<byte>(12, mask);
        for (var layer = 1; layer <= 5; layer++)
        {
            session.Read<float>(layer, gaussian[layer].AsSpan(0, length));
        }
    }

    public static double LayerSigma(int layer)
    {
        var previous = 1.6 * Math.Pow(2, (layer - 1) / 3.0);
        var next = 1.6 * Math.Pow(2, layer / 3.0);
        return Math.Sqrt(next * next - previous * previous);
    }

    private static void FillWeights(double sigma, int radius, Span<float> weights)
    {
        double total = 0;
        for (var k = -radius; k <= radius; k++)
        {
            total += Math.Exp(-k * k / (2 * sigma * sigma));
        }

        for (var k = -radius; k <= radius; k++)
        {
            weights[k + radius] = (float)(Math.Exp(-k * k / (2 * sigma * sigma)) / total);
        }
    }
}
