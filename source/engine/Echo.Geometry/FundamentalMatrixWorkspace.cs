using MathNet.Numerics.LinearAlgebra.Double;
using MathNet.Numerics.Providers.LinearAlgebra;

namespace Echo.Geometry;

/// <summary>
/// Scratch storage owned by one estimate, reused across hypotheses and refinements.
/// Uses the same SVD provider and matrix products as DenseMatrix.Svd without
/// allocating its input clones, factorization wrappers and intermediate matrices.
/// </summary>
internal sealed class FundamentalMatrixWorkspace
{
    private readonly double[] compact = new double[81];
    private readonly double[] compactSingular = new double[9];
    private readonly double[] compactLeft = new double[81];
    private readonly double[] compactRight = new double[81];
    private readonly double[] matrix = new double[9];
    private readonly double[] singular = new double[3];
    private readonly DenseMatrix left = new(3);
    private readonly DenseMatrix right = new(3);
    private readonly DenseMatrix diagonal = new(3);
    private readonly DenseMatrix firstProduct = new(3);
    private readonly DenseMatrix rankTwo = new(3);
    private readonly DenseMatrix leftTransform = new(3);
    private readonly DenseMatrix rightTransform = new(3);
    private readonly DenseMatrix transformed = new(3);
    private readonly DenseMatrix result = new(3);

    public double[]? Solve(ReadOnlySpan<double> triangular, PixelNormalization first, PixelNormalization second)
    {
        Array.Clear(compact);
        for (var row = 0; row < 9; row++)
        {
            for (var column = row; column < 9; column++)
            {
                compact[column * 9 + row] = triangular[row * 9 + column];
            }
        }

        // Match the zero-initialized outputs passed by DenseSvd.Create, including
        // degenerate fits following a successful hypothesis in this workspace.
        Array.Clear(compactSingular);
        Array.Clear(compactLeft);
        Array.Clear(compactRight);
        LinearAlgebraControl.Provider.SingularValueDecomposition(true, compact, 9, 9, compactSingular, compactLeft, compactRight);
        if (compactSingular[7] < compactSingular[0] * 1e-8)
        {
            return null;
        }

        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                matrix[column * 3 + row] = compactRight[(row * 3 + column) * 9 + 8];
            }
        }

        Array.Clear(singular);
        left.Clear();
        right.Clear();
        LinearAlgebraControl.Provider.SingularValueDecomposition(true, matrix, 3, 3, singular, left.Values, right.Values);
        diagonal[0, 0] = singular[0];
        diagonal[1, 1] = singular[1];
        left.Multiply(diagonal, firstProduct);
        firstProduct.Multiply(right, rankTwo);
        SetTransform(first, leftTransform);
        SetTransform(second, rightTransform);
        rightTransform.Transpose(transformed);
        transformed.Multiply(rankTwo, firstProduct);
        firstProduct.Multiply(leftTransform, result);

        // A returned matrix must outlive subsequent fits, including the remaining
        // hypotheses in a GPU batch and a refinement that fails to improve it.
        return result.ToRowMajorArray();
    }

    private void SetTransform(PixelNormalization normalization, DenseMatrix transform)
    {
        transform[0, 0] = normalization.Scale;
        transform[0, 2] = -normalization.CentreX * normalization.Scale;
        transform[1, 1] = normalization.Scale;
        transform[1, 2] = -normalization.CentreY * normalization.Scale;
        transform[2, 2] = 1;
    }
}
