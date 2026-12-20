using Echo.Geometry;

namespace Echo.Depth;

public interface IDepthCostSession : IDisposable
{
    string Device
    {
        get;
    }
    string Implementation
    {
        get;
    }

    // Write one row-major cost per sample/hypothesis and return the written count.
    // Calls may arrive concurrently. Input and output buffers belong to the caller
    // and must not be retained after this synchronous call completes.
    int Calculate(V3 centre, IReadOnlyList<DepthSearchSample> samples, float[] costs, CancellationToken cancellation);

    // A shared-plane search may return compact rows instead. The buffer must
    // still fit the full matrix for backends and batches requiring exact replay.
    // If every score in the requested support window fails acceptance, the
    // whole row may be +infinity. Otherwise return the complete search.
    int CalculateGlobal(V3 centre, IReadOnlyList<DepthSearchSample> samples, float[] costs, CancellationToken cancellation, out bool summarized)
    {
        summarized = false;
        return Calculate(centre, samples, costs, cancellation);
    }
}
