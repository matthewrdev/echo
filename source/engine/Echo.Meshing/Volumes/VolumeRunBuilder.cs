using System.Buffers;
using System.Runtime.CompilerServices;
using Echo.Models;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Meshing.Volumes;

internal static class VolumeRunBuilder
{
    public static VolumeRunIndex? TryCreate(IList<VolumeSample> samples, CancellationToken cancellation, WorkBuffers? work)
    {
        cancellation.ThrowIfCancellationRequested();
        var eligible = samples.Count >= 16384 && samples.Count < Array.MaxLength;
        if (!eligible || work == null)
        {
            return null;
        }

        if (work.AvailableMemoryBytes < samples.Count * (long)sizeof(float))
        {
            return null;
        }

        var buffer = ArrayPool<VolumeSample>.Shared.Rent(4096);
        try
        {
            if (Measure(samples, buffer, cancellation) is not { } layout)
            {
                return null;
            }

            var runBytes = layout.RunCount * (long)Unsafe.SizeOf<VolumeRun>();
            var bytes = runBytes + (long)samples.Count * sizeof(float) + (long)layout.Columns * sizeof(int) + 512;
            var reservation = work.TryReserveMemory(bytes);
            if (reservation == null)
            {
                return null;
            }

            try
            {
                return new VolumeRunIndex(layout, samples, reservation, buffer, cancellation);
            }
            catch
            {
                reservation.Dispose();
                throw;
            }
        }
        finally
        {
            ArrayPool<VolumeSample>.Shared.Return(buffer);
        }
    }

    private static VolumeRunLayout? Measure(IList<VolumeSample> samples, VolumeSample[] buffer, CancellationToken cancellation)
    {
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = int.MinValue;
        var maxY = int.MinValue;
        var previous = default(Grid);
        var layout = default(VolumeRunLayout);
        var runs = 0;
        for (var start = 0; start < samples.Count;)
        {
            cancellation.ThrowIfCancellationRequested();
            var block = buffer.AsSpan(0, Math.Min(buffer.Length, samples.Count - start));
            RecordListOperations.Read(samples, start, block);
            if (start == 0)
            {
                layout = layout with
                {
                    Axis = DetectAxis(block)
                };
            }

            foreach (ref readonly var sample in block)
            {
                var key = layout.ToColumn(new Grid(sample.X, sample.Y, sample.Z));
                var sameColumn = runs > 0 && previous.X == key.X && previous.Y == key.Y;
                if (sameColumn)
                {
                    if (key.Z <= previous.Z)
                    {
                        return null;
                    }

                    if (key.Z != previous.Z + 1)
                    {
                        runs++;
                    }
                }
                else
                {
                    var outOfOrder = key.X < previous.X || (key.X == previous.X && key.Y < previous.Y);
                    if (runs > 0 && outOfOrder)
                    {
                        return null;
                    }

                    minX = Math.Min(minX, key.X);
                    minY = Math.Min(minY, key.Y);
                    maxX = Math.Max(maxX, key.X);
                    maxY = Math.Max(maxY, key.Y);
                    runs++;
                }

                previous = key;
            }

            start += block.Length;
        }

        // Bound both tables even for extremely sparse or widely separated data.
        var width = (long)maxX - minX + 1;
        var height = (long)maxY - minY + 1;
        var tooSparse = runs > samples.Count / 4 || width > samples.Count / height;
        if (tooSparse)
        {
            return null;
        }

        return new VolumeRunLayout(layout.Axis, minX, minY, (int)width, (int)height, runs);
    }

    private static VolumeRunAxis DetectAxis(ReadOnlySpan<VolumeSample> block)
    {
        var alongX = 0;
        var alongY = 0;
        var alongZ = 0;
        for (var index = 1; index < block.Length; index++)
        {
            ref readonly var before = ref block[index - 1];
            ref readonly var after = ref block[index];
            if (before.X == after.X && before.Y == after.Y)
            {
                alongZ++;
            }

            if (before.X == after.X && before.Z == after.Z)
            {
                alongY++;
            }

            if (before.Y == after.Y && before.Z == after.Z)
            {
                alongX++;
            }
        }

        return alongX > alongY && alongX > alongZ ? VolumeRunAxis.X
            : alongY > alongZ ? VolumeRunAxis.Y : VolumeRunAxis.Z;
    }
}
