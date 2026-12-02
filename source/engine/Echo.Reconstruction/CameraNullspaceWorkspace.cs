using MathNet.Numerics.Providers.LinearAlgebra;

namespace Echo.Reconstruction;

// Owned by one registration worker. Minimal samples retain the original SVD
// arithmetic; large refits use QR so storage does not grow with observations.
public sealed class CameraNullspaceWorkspace
{
    private readonly int columns;
    private readonly double[] triangular;
    private readonly double[] equation;
    private readonly double[] right;
    private readonly double[] result;
    private double[] matrix = [];
    private double[] left = [];
    private double[] singular = [];
    private int rows;
    private int nextRow;
    private bool reduce;

    public CameraNullspaceWorkspace(int columns)
    {
        this.columns = columns;
        triangular = new double[columns * columns];
        equation = new double[columns];
        right = new double[columns * columns];
        result = new double[columns];
    }

    public void Reset(int observationCount)
    {
        reduce = observationCount > 6;
        var requiredRows = reduce ? columns : observationCount * 2;
        if (rows != requiredRows)
        {
            rows = requiredRows;
            matrix = new double[rows * columns];
            left = new double[rows * rows];
            singular = new double[Math.Min(rows, columns)];
        }

        nextRow = 0;
        Array.Clear(matrix);
        Array.Clear(triangular);
    }

    public void AddEquation(ReadOnlySpan<double> values)
    {
        if (!reduce)
        {
            for (var column = 0; column < columns; column++)
            {
                matrix[column * rows + nextRow] = values[column];
            }

            nextRow++;
            return;
        }

        values.CopyTo(equation);
        for (var column = 0; column < columns; column++)
        {
            var diagonal = triangular[column * columns + column];
            var incoming = equation[column];
            var magnitude = Math.Sqrt(diagonal * diagonal + incoming * incoming);
            if (magnitude < 1e-30)
            {
                continue;
            }

            var cosine = diagonal / magnitude;
            var sine = incoming / magnitude;
            for (var target = column; target < columns; target++)
            {
                var index = column * columns + target;
                var upper = triangular[index];
                var lower = equation[target];
                triangular[index] = cosine * upper + sine * lower;
                equation[target] = -sine * upper + cosine * lower;
            }
        }
    }

    public ReadOnlySpan<double> SingularValues => singular;

    public double[] Solve()
    {
        if (reduce)
        {
            for (var row = 0; row < columns; row++)
            {
                for (var column = row; column < columns; column++)
                {
                    matrix[column * rows + row] = triangular[row * columns + column];
                }
            }
        }

        Array.Clear(left);
        Array.Clear(right);
        Array.Clear(singular);
        LinearAlgebraControl.Provider.SingularValueDecomposition(true, matrix, rows, columns, singular, left, right);
        for (var column = 0; column < columns; column++)
        {
            result[column] = right[column * columns + columns - 1];
        }

        return result;
    }
}
