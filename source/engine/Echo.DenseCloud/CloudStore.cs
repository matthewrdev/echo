using System.Buffers;
using System.Globalization;
using System.Text;
using Echo.Models;
using Echo.Storage;
using Echo.Storage.Artifacts;
using Echo.Storage.Pages;
using Echo.Storage.Records;

namespace Echo.DenseCloud;

internal sealed class CloudStore : ICloudStore
{
    private readonly IArtifactWriteObserver writes;

    public CloudStore(IArtifactWriteObserver writes)
    {
        this.writes = writes;
    }

    public void Write(string path, DenseCloudData cloud)
    {
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan);
        using var stream = new ChecksummedWriteStream(output);
        stream.Write(Encoding.ASCII.GetBytes($"ply\nformat binary_little_endian 1.0\nelement vertex {cloud.Samples.Count}\nproperty float x\nproperty float y\nproperty float z\nproperty uchar red\nproperty uchar green\nproperty uchar blue\nproperty int view\nproperty float confidence\nend_header\n"));
        if (cloud.Samples is PagedList<DenseSample> paged && paged.Codec is DenseRecordCodec)
        {
            paged.CopyEncodedRecordsTo(stream);
        }
        else
        {
            WriteSamples(stream, cloud.Samples);
        }

        output.Flush(true);
        var checksum = stream.CompleteChecksum();
        if (checksum != null)
        {
            writes.Record(path, checksum);
        }
    }

    private void WriteSamples(Stream stream, IList<DenseSample> samples)
    {
        var codec = new DenseRecordCodec();
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            var capacity = buffer.Length / codec.Size;
            for (var start = 0; start < samples.Count;)
            {
                var count = Math.Min(capacity, samples.Count - start);
                for (var index = 0; index < count; index++)
                {
                    codec.Encode(samples[start + index], buffer.AsSpan(index * codec.Size, codec.Size));
                }

                stream.Write(buffer.AsSpan(0, count * codec.Size));
                start += count;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Stream(string path, DenseCloudReport report, Action<DenseSample[], int> block, CancellationToken cancellation)
    {
        const int blockSamples = 1 << 20;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var count = ReadHeader(stream, report);
        var codec = new DenseRecordCodec();
        var bytes = new byte[blockSamples * codec.Size];
        var samples = new DenseSample[blockSamples];
        var remaining = count;
        while (remaining > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var length = Math.Min(blockSamples, remaining);
            stream.ReadExactly(bytes, 0, length * codec.Size);
            for (var index = 0; index < length; index++)
            {
                samples[index] = codec.Decode(bytes.AsSpan(index * codec.Size, codec.Size));
            }

            block(samples, length);
            remaining -= length;
        }
    }

    public DenseCloudData Read(string path, DenseCloudReport report, BulkDataSession? session = null)
    {
        using var stream = File.OpenRead(path);
        var count = ReadHeader(stream, report);
        using var reader = new BinaryReader(stream);
        var cloud = new DenseCloudData
        {
            ImageIds = report.ImageIds,
            InputSamples = report.InputSamples
        };
        if (session != null)
        {
            cloud.Samples = session.Open(path, new DenseRecordCodec(), offset: stream.Position, count: count);
            return cloud;
        }

        if (cloud.Samples is List<DenseSample> samples)
        {
            samples.EnsureCapacity(count);
        }

        for (var i = 0; i < count; i++)
        {
            cloud.Samples.Add(new DenseSample(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadInt32(), reader.ReadSingle()));
        }

        return cloud;
    }

    private int ReadHeader(Stream stream, DenseCloudReport report)
    {
        var line = new StringBuilder();
        var count = 0;
        while (stream.Position < stream.Length)
        {
            var value = stream.ReadByte();
            if (value < 0)
            {
                break;
            }

            if (value != 10)
            {
                line.Append((char)value);
                continue;
            }

            var text = line.ToString();
            line.Clear();
            if (text.StartsWith("element vertex ", StringComparison.Ordinal))
            {
                count = int.Parse(text[15..], CultureInfo.InvariantCulture);
            }

            if (text == "end_header")
            {
                break;
            }
        }

        if (count != report.RetainedSamples || stream.Length - stream.Position != count * 23L)
        {
            throw new EchoException("Invalid dense cloud checkpoint.");
        }

        return count;
    }
}
