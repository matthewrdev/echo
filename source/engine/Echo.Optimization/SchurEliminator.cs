using Echo.Models;

namespace Echo.Optimization;

internal sealed class SchurEliminator
{
    private readonly int dimension;
    private readonly bool lowerOnly;
    private readonly ParallelOptions options;
    private readonly int[] offsets;
    private readonly BundleCrossTerm[] transformed;
    private readonly int[] columns;

    public SchurEliminator(PointBlock[] blocks, int dimension, bool lowerOnly, int workers, CancellationToken cancellation)
    {
        this.dimension = dimension;
        this.lowerOnly = lowerOnly;
        options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = cancellation };
        offsets = new int[blocks.Length + 1];
        var capacity = 0;
        for (var i = 0; i < blocks.Length; i++)
        {
            capacity = checked(capacity + blocks[i].SortedSlots.Length);
            offsets[i + 1] = capacity;
        }

        transformed = new BundleCrossTerm[capacity];
        columns = new int[workers + 1];
        for (var i = 0; i <= workers; i++)
        {
            // Earlier columns have more rows in the lower triangle.
            var fraction = (double)i / workers;
            columns[i] = (int)(dimension * (lowerOnly ? 1 - Math.Sqrt(1 - fraction) : fraction));
        }
    }

    // Assembly and elimination never overlap. Reuse only the prefix needed for
    // one batch. Prepare overwrites every active term before Accumulate reads it.
    internal Span<double> AssemblyScratch(int length)
    {
        var prefix = transformed.AsSpan(0, Math.Min(transformed.Length, length));
        var values = System.Runtime.InteropServices.MemoryMarshal.Cast<BundleCrossTerm, double>(prefix);
        return values[..Math.Min(length, values.Length)];
    }

    public void Reduce(PointBlock[] blocks, double lambda, double[] matrix, double[] rhs)
    {
        // Blocks own disjoint inverse matrices and scratch slices. The shared
        // right-hand side is reduced later by the owner of each matrix column.
        const int batch = 256;
        void PrepareBatch(int index)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            var end = Math.Min(blocks.Length, (index + 1) * batch);
            for (var i = index * batch; i < end; i++)
            {
                Prepare(blocks[i], lambda, offsets[i]);
            }
        }

        var batches = (blocks.Length + batch - 1) / batch;
        if (batches < 4 || columns.Length == 2)
        {
            for (var index = 0; index < batches; index++)
            {
                PrepareBatch(index);
            }
        }
        else
        {
            try
            {
                Parallel.For(0, batches, options, PrepareBatch);
            }
            catch (AggregateException error) when (error.InnerExceptions.All(e => e is EchoException))
            {
                // Several point inversions can report degenerate geometry together.
                options.CancellationToken.ThrowIfCancellationRequested();
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error.InnerExceptions[0]);
            }
        }

        // Each column has a single writer. Every entry sees the original track order.
        if (columns.Length == 2)
        {
            Accumulate(blocks, matrix, rhs, 0, dimension);
            return;
        }

        Parallel.For(0, columns.Length - 1, options, worker =>
            Accumulate(blocks, matrix, rhs, columns[worker], columns[worker + 1]));
    }

    private void Prepare(PointBlock block, double lambda, int offset)
    {
        for (var i = 0; i < 3; i++)
        {
            block.H[i * 3 + i] += lambda * Math.Max(1e-5, block.H[i * 3 + i]);
        }

        var inverse = block.Inverse;
        Matrix3Inverter.Invert(block.H, inverse);
        var cross = block.Cross;
        foreach (var slot in block.SortedSlots)
        {
            if (slot < 0)
            {
                continue;
            }

            ref readonly var term = ref cross[slot];
            ref var row = ref transformed[offset++];
            row = new BundleCrossTerm(term.Key)
            {
                X = inverse[0] * term.X + inverse[1] * term.Y + inverse[2] * term.Z,
                Y = inverse[3] * term.X + inverse[4] * term.Y + inverse[5] * term.Z,
                Z = inverse[6] * term.X + inverse[7] * term.Y + inverse[8] * term.Z
            };
        }
    }

    private void Accumulate(PointBlock[] blocks, double[] matrix, double[] rhs, int first, int end)
    {
        for (var i = 0; i < blocks.Length; i++)
        {
            var block = blocks[i];
            var cross = block.Cross;
            var rows = transformed.AsSpan(offsets[i], cross.Length);
            if (rows.IsEmpty || rows[0].Key >= end || rows[^1].Key < first)
            {
                continue;
            }

            var index = 0;
            foreach (var slot in block.SortedSlots)
            {
                if (slot < 0)
                {
                    continue;
                }

                var column = cross[slot];
                if (column.Key >= end)
                {
                    break;
                }

                var start = lowerOnly ? index : 0;
                index++;
                if (column.Key < first)
                {
                    continue;
                }

                ref readonly var transformedColumn = ref rows[index - 1];
                rhs[column.Key] -= transformedColumn.X * block.B[0] + transformedColumn.Y * block.B[1] + transformedColumn.Z * block.B[2];
                var destination = matrix.AsSpan(column.Key * dimension, dimension);
                for (var j = start; j < rows.Length; j++)
                {
                    ref readonly var row = ref rows[j];
                    destination[row.Key] -= row.X * column.X + row.Y * column.Y + row.Z * column.Z;
                }
            }
        }
    }
}
