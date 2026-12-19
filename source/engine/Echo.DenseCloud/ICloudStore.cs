using Echo.Models;
using Echo.Storage.Artifacts;

namespace Echo.DenseCloud;

public interface ICloudStore
{
    void Write(string path, DenseCloudData cloud);
    DenseCloudData Read(string path, DenseCloudReport report, BulkDataSession? session = null);

    /// <summary>Reads the saved cloud in blocks without holding every sample in memory.</summary>
    void Stream(string path, DenseCloudReport report, Action<DenseSample[], int> block, CancellationToken cancellation);
}
