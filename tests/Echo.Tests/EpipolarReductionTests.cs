using Echo.Compute;
using Echo.Models;

namespace Echo.Tests;

public sealed class EpipolarReductionTests
{
    private readonly IComputeService compute;

    public EpipolarReductionTests(IComputeService compute)
    {
        this.compute = compute;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Tiled Metal epipolar counts exactly match the original predicate and reduction", Compare);
    }

    private void Compare()
    {
        using var session = compute.Open(ComputeBackend.Auto, default);
        if (session == null)
        {
            Console.WriteLine("SKIP epipolar reduction: Metal is unavailable");
            return;
        }

        const int hypotheses = 32;
        var random = new Random(120);
        var matrices = new float[hypotheses * 9];
        for (var index = 9; index < matrices.Length; index++)
        {
            matrices[index] = (float)(random.NextDouble() * 2 - 1);
        }

        matrices[9] = float.NaN;
        matrices[18] = float.PositiveInfinity;
        session.Upload<float>(1, matrices);
        foreach (var count in new[] { 1, 255, 256, 1023, 1024, 1025, 32769 })
        {
            var points = new float[count * 4];
            for (var index = 0; index < points.Length; index++)
            {
                points[index] = (float)(random.NextDouble() * 8000 - 2000);
            }

            session.Upload<float>(0, points);
            session.Allocate(2, count * hypotheses * sizeof(int));
            session.Allocate(3, hypotheses * sizeof(int));
            var tiles = (count + 1023) / 1024;
            int[] parameters = [count, hypotheses, BitConverter.SingleToInt32Bits(2), tiles];
            session.Dispatch(ComputeKernel.EpipolarCandidates, count * hypotheses, parameters);
            session.Dispatch(ComputeKernel.EpipolarCounts, hypotheses * 256, parameters);
            var expected = new int[hypotheses];
            session.Read<int>(3, expected);
            session.Allocate(2, tiles * hypotheses * sizeof(int));
            session.Dispatch(ComputeKernel.EpipolarPartialCounts, tiles * hypotheses * 256, parameters);
            session.Dispatch(ComputeKernel.EpipolarReduceCounts, hypotheses * 256, parameters);
            var actual = new int[hypotheses];
            session.Read<int>(3, actual);
            if (!expected.SequenceEqual(actual))
            {
                throw new InvalidOperationException($"Conservative hypothesis counts changed for {count} matches");
            }
        }
    }
}
