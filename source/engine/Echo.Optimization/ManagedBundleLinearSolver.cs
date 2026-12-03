using Echo.Models;
using Echo.Telemetry;
using MathNet.Numerics.LinearAlgebra.Double;
using MathNet.Numerics.LinearAlgebra.Factorization;

namespace Echo.Optimization;

public sealed class ManagedBundleLinearSolver : IBundleLinearSolver
{
    private readonly IPerformanceTrace? trace;

    public ManagedBundleLinearSolver(IPerformanceTrace? trace = null)
    {
        this.trace = trace;
    }

    public string Implementation => "mathnet-cholesky-v1";

    /// <summary>Solves the reduced symmetric positive-definite camera system with MathNet Cholesky factorization.</summary>
    public bool TrySolve(int dimension, double[] matrix, double[] rightHandSide, double[] solution, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!BundleLinearSystem.Validate(dimension, matrix, rightHandSide, solution))
        {
            return false;
        }

        try
        {
            Cholesky<double> factor;
            using (trace?.Begin("Factor bundle camera matrix", PerformanceSpanKind.Operation))
            {
                factor = new DenseMatrix(dimension, dimension, matrix).Cholesky();
            }

            cancellation.ThrowIfCancellationRequested();
            using (trace?.Begin("Back-substitute bundle update", PerformanceSpanKind.Operation))
            {
                factor.Solve(new DenseVector(rightHandSide), new DenseVector(solution));
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        cancellation.ThrowIfCancellationRequested();
        return solution.All(double.IsFinite);
    }
}
