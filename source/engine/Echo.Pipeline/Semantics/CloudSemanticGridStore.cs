using System.Text;
using Echo.Infrastructure;
using Echo.Models;

namespace Echo.Pipeline.Semantics;

public sealed class CloudSemanticGridStore : ICloudSemanticGridStore
{
    private const int GridV1 = 0x31475343;
    private readonly IFileOperations files;

    public CloudSemanticGridStore(IFileOperations files)
    {
        this.files = files;
    }

    public void Write(string path, CloudSemanticGrid grid, CancellationToken cancellation)
    {
        files.AtomicWrite(path, stream =>
        {
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            writer.Write(GridV1);
            writer.Write(grid.CellSize);
            writer.Write(grid.Keys.Length);
            for (var index = 0; index < grid.Keys.Length; index++)
            {
                if (index % 65536 == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                writer.Write(grid.Keys[index]);
                writer.Write(grid.Counts[index]);
                writer.Write(grid.Vegetation[index]);
                writer.Write(grid.Rock[index]);
                writer.Write(grid.MultipleViews[index]);
            }
        });
    }

    public CloudSemanticGrid Read(string path, CancellationToken cancellation)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != GridV1)
        {
            throw new InvalidDataException("Unsupported cloud semantic grid.");
        }

        var cellSize = reader.ReadDouble();
        var count = reader.ReadInt32();
        const long recordBytes = 8 + 4 + 4 + 4 + 1;
        if (count < 0 || stream.Length - stream.Position != count * recordBytes)
        {
            throw new InvalidDataException("Invalid cloud semantic grid size.");
        }

        var grid = new CloudSemanticGrid
        {
            CellSize = cellSize,
            Keys = new long[count],
            Counts = new int[count],
            Vegetation = new float[count],
            Rock = new float[count],
            MultipleViews = new bool[count]
        };
        for (var index = 0; index < count; index++)
        {
            if (index % 65536 == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            grid.Keys[index] = reader.ReadInt64();
            grid.Counts[index] = reader.ReadInt32();
            grid.Vegetation[index] = reader.ReadSingle();
            grid.Rock[index] = reader.ReadSingle();
            grid.MultipleViews[index] = reader.ReadBoolean();
        }

        return grid;
    }
}
