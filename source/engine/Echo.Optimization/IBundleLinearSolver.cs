namespace Echo.Optimization;

public interface IBundleLinearSolver
{
    bool UsesLowerTriangleOnly => false;
    string Implementation
    {
        get;
    }

    // Solves a symmetric positive-definite camera system in column-major order.
    // The matrix is scratch storage and may be overwritten, including on failure.
    // The right-hand side is preserved; solution must be a separate buffer.
    // Returns false for non-finite or non-positive-definite systems.
    bool TrySolve(int dimension, double[] matrix, double[] rightHandSide, double[] solution, CancellationToken cancellation);
}
