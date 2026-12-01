using System.Diagnostics;
using Echo.Infrastructure;
using Echo.Optimization;

namespace Echo.Benchmarks;

public sealed class BundleSolverBenchmark
{
    private readonly IBundleLinearSolver solver;
    private readonly IJsonCodec json;

    public BundleSolverBenchmark(IBundleLinearSolver solver, IJsonCodec json)
    {
        this.solver = solver;
        this.json = json;
    }

    public int Run()
    {
        foreach (var dimension in new[] { 64, 256, 768, 1536 })
        {
            Measure(dimension);
        }

        return 0;
    }

    private void Measure(int dimension)
    {
        var matrix = new double[dimension * dimension];
        var scratch = new double[matrix.Length];
        var expected = Enumerable.Range(0, dimension).Select(index => Math.Sin(index + .25)).ToArray();
        var rightHandSide = new double[dimension];
        var solution = new double[dimension];
        for (var column = 0; column < dimension; column++)
        {
            for (var row = 0; row < dimension; row++)
            {
                var value = (row == column ? 2 + row * .1 : 0) + Math.Cos(row) * Math.Cos(column);
                matrix[column * dimension + row] = value;
                rightHandSide[row] += value * expected[column];
            }
        }

        var milliseconds = new double[7];
        var allocations = new long[7];
        double maximumError = 0;
        for (var iteration = -2; iteration < milliseconds.Length; iteration++)
        {
            matrix.CopyTo(scratch, 0);
            var allocated = GC.GetTotalAllocatedBytes(true);
            var start = Stopwatch.GetTimestamp();
            if (!solver.TrySolve(dimension, scratch, rightHandSide, solution, default))
            {
                throw new InvalidOperationException("Benchmark camera system could not be solved.");
            }

            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            if (iteration >= 0)
            {
                milliseconds[iteration] = elapsed;
                allocations[iteration] = allocated;
            }

            for (var index = 0; index < dimension; index++)
            {
                maximumError = Math.Max(maximumError, Math.Abs(expected[index] - solution[index]));
            }
        }

        Array.Sort(milliseconds);
        Array.Sort(allocations);
        Console.WriteLine(json.Encode(new
        {
            solver = solver.Implementation,
            dimension,
            medianMilliseconds = milliseconds[milliseconds.Length / 2],
            medianAllocatedBytes = allocations[allocations.Length / 2],
            maximumError
        }));
    }
}
