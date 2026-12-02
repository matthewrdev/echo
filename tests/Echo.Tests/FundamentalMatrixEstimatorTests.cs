using Echo.Geometry;
using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Echo.Tests;

public sealed class FundamentalMatrixEstimatorTests
{
    internal void Run(TestSuite tests)
    {
        tests.Run("Reused fundamental-matrix workspace preserves reference arithmetic and result ownership", Equivalence);
        tests.Run("Fundamental-matrix workspace removes most caller matrix allocations", Allocations);
    }

    private void Equivalence()
    {
        var workspace = new FundamentalMatrixWorkspace();
        var random = new Random(411);
        var first = new PixelNormalization(931, 723, .003);
        var second = new PixelNormalization(-140, 810, .002);
        double[]? retained = null;
        double[]? retainedCopy = null;
        for (var index = 0; index < 128; index++)
        {
            var triangular = TriangularSystem(random);
            if (index % 3 == 0)
            {
                // A rejected fit must not leave stale entries in the next SVD.
                Array.Clear(triangular);
                triangular[0] = 1;
            }

            var expected = Reference(triangular, first, second);
            var actual = workspace.Solve(triangular, first, second);
            Check((actual == null) == (expected == null), "Rank rejection changed after workspace reuse");
            if (actual != null)
            {
                EqualBits(expected!, actual);
                if (retained == null)
                {
                    retained = actual;
                    retainedCopy = (double[])actual.Clone();
                }
            }

            if (retained != null)
            {
                EqualBits(retainedCopy!, retained);
            }
        }

        Check(retained != null, "The fixture must include successful fits");
        Parallel.For(0, 8, _ =>
        {
            var independent = new FundamentalMatrixWorkspace();
            var triangular = TriangularSystem(new Random(902));
            EqualBits(Reference(triangular, first, second)!, independent.Solve(triangular, first, second)!);
        });
    }

    private void Allocations()
    {
        var triangular = TriangularSystem(new Random(51));
        var first = new PixelNormalization(931, 723, .003);
        var second = new PixelNormalization(-140, 810, .002);
        var workspace = new FundamentalMatrixWorkspace();
        for (var warmup = 0; warmup < 16; warmup++)
        {
            Reference(triangular, first, second);
            workspace.Solve(triangular, first, second);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var iteration = 0; iteration < 256; iteration++)
        {
            Reference(triangular, first, second);
        }

        var referenceBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (var iteration = 0; iteration < 256; iteration++)
        {
            workspace.Solve(triangular, first, second);
        }

        var workspaceBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"Fundamental fit allocated {referenceBytes / 256} -> {workspaceBytes / 256} bytes per fit.");
        Check(workspaceBytes < referenceBytes * .65, "Reusable fit storage should remove at least 35% of allocations");
    }

    private double[] TriangularSystem(Random random)
    {
        var triangular = new double[81];
        for (var row = 0; row < 8; row++)
        {
            for (var column = row; column < 9; column++)
            {
                triangular[row * 9 + column] = random.NextDouble() * 4 - 2;
            }
        }

        return triangular;
    }

    // The original allocation-heavy expression is an independent numerical oracle.
    // Keeping it here guards operation ordering and column-major SVD buffer layout.
    private double[]? Reference(double[] triangular, PixelNormalization first, PixelNormalization second)
    {
        var compact = DenseMatrix.Create(9, 9, 0);
        for (var row = 0; row < 9; row++)
        {
            for (var column = row; column < 9; column++)
            {
                compact[row, column] = triangular[row * 9 + column];
            }
        }

        var decomposition = compact.Svd(true);
        if (decomposition.S[7] < decomposition.S[0] * 1e-8)
        {
            return null;
        }

        var vector = decomposition.VT.Row(8);
        Matrix<double> matrix = DenseMatrix.Create(3, 3, (row, column) => vector[row * 3 + column]);
        var singular = matrix.Svd(true);
        matrix = singular.U * DenseMatrix.OfDiagonalArray([singular.S[0], singular.S[1], 0]) * singular.VT;
        return (Transform(second).Transpose() * matrix * Transform(first)).ToRowMajorArray();
    }

    private Matrix<double> Transform(PixelNormalization normalization)
    {
        var matrix = DenseMatrix.Create(3, 3, 0);
        matrix[0, 0] = normalization.Scale;
        matrix[0, 2] = -normalization.CentreX * normalization.Scale;
        matrix[1, 1] = normalization.Scale;
        matrix[1, 2] = -normalization.CentreY * normalization.Scale;
        matrix[2, 2] = 1;
        return matrix;
    }

    private void EqualBits(double[] expected, double[] actual)
    {
        Check(expected.Length == actual.Length, "Matrix dimensions changed");
        for (var index = 0; index < expected.Length; index++)
        {
            Check(BitConverter.DoubleToInt64Bits(expected[index]) == BitConverter.DoubleToInt64Bits(actual[index]),
                $"Fundamental matrix entry {index} changed from {expected[index]:R} to {actual[index]:R}");
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
