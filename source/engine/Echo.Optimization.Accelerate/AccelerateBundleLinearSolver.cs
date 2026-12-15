using Echo.Models;
using Echo.Telemetry;

namespace Echo.Optimization.Accelerate;

public sealed class AccelerateBundleLinearSolver : IBundleLinearSolver
{
    private readonly ManagedBundleLinearSolver fallback;
    private readonly IPerformanceTrace? trace;
    private readonly bool available;

    public AccelerateBundleLinearSolver(ManagedBundleLinearSolver fallback, IPerformanceTrace? trace = null)
    {
        this.fallback = fallback;
        this.trace = trace;
        available = Probe();
    }

    public bool UsesLowerTriangleOnly => available;
    public string Implementation => available ? "accelerate-cholesky-v1" : fallback.Implementation;

    public unsafe bool TrySolve(int dimension, double[] matrix, double[] rightHandSide, double[] solution, CancellationToken cancellation)
    {
        if (!available)
        {
            return fallback.TrySolve(dimension, matrix, rightHandSide, solution, cancellation);
        }

        cancellation.ThrowIfCancellationRequested();
        if (!BundleLinearSystem.Validate(dimension, matrix, rightHandSide, solution))
        {
            return false;
        }

        // Factor the caller's scratch matrix in place, avoiding an additional N² allocation.
        fixed (double* matrixPointer = matrix)
        fixed (double* solutionPointer = solution)
        {
            using (trace?.Begin("Factor bundle camera matrix", PerformanceSpanKind.Operation))
            {
                if (!CheckStatus(AccelerateNative.Factor(dimension, matrixPointer)))
                {
                    return false;
                }
            }

            cancellation.ThrowIfCancellationRequested();
            rightHandSide.CopyTo(solution, 0);
            using (trace?.Begin("Back-substitute bundle update", PerformanceSpanKind.Operation))
            {
                if (!CheckStatus(AccelerateNative.Solve(dimension, matrixPointer, solutionPointer)))
                {
                    return false;
                }
            }
        }

        cancellation.ThrowIfCancellationRequested();
        return solution.All(double.IsFinite);
    }

    private bool CheckStatus(int status)
    {
        if (status < 0)
        {
            throw new InvalidOperationException($"Accelerate rejected camera-system argument {-status}.");
        }

        return status == 0;
    }

    private unsafe bool Probe()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(13, 3))
        {
            return false;
        }

        try
        {
            double matrix = 4;
            double solution = 8;
            var factored = AccelerateNative.Factor(1, &matrix) == 0;
            var solved = factored && AccelerateNative.Solve(1, &matrix, &solution) == 0;
            return solved && solution == 2;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }
}
