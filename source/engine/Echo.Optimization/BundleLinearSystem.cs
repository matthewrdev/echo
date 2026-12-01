namespace Echo.Optimization;

public static class BundleLinearSystem
{
    public static bool Validate(int dimension, double[] matrix, double[] rightHandSide, double[] solution)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(dimension);
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(rightHandSide);
        ArgumentNullException.ThrowIfNull(solution);

        var validDimensions = matrix.Length == checked(dimension * dimension)
            && rightHandSide.Length == dimension && solution.Length == dimension;
        if (!validDimensions)
        {
            throw new ArgumentException("Camera system buffers must match the matrix dimension.");
        }

        var buffersAlias = ReferenceEquals(matrix, solution) || ReferenceEquals(rightHandSide, solution)
            || ReferenceEquals(matrix, rightHandSide);
        if (buffersAlias)
        {
            throw new ArgumentException("Camera system buffers must not alias.");
        }

        return matrix.All(double.IsFinite) && rightHandSide.All(double.IsFinite);
    }
}
