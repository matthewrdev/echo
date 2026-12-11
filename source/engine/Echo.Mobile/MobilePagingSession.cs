using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Pages;
using Echo.Storage.Records;
using Echo.Storage.Resources;

namespace Echo.Mobile;

public sealed class MobilePagingSession : IDisposable
{
    private readonly BulkDataSession session;
    private readonly string directory;
    private bool disposed;

    public MobilePagingSession(BulkDataSession session, string directory)
    {
        this.session = session;
        this.directory = Path.Combine(directory, "paging-" + Guid.NewGuid().ToString("N"));
        try
        {
            Work = new WorkBuffers(session, this.directory);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public WorkBuffers Work
    {
        get;
    }
    public PagingStatistics Statistics => session.Statistics;

    public DepthMap PageDepth(DepthMap source, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var depths = (PagedList<float>)Work.List(new FloatRecordCodec());
        var confidence = (PagedList<float>)Work.List(new FloatRecordCodec());
        var buffer = new float[Math.Min(16384, source.SampleCount)];
        for (var start = 0; start < source.SampleCount; start += buffer.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var block = buffer.AsSpan(0, Math.Min(buffer.Length, source.SampleCount - start));
            source.ReadDepth(start, block);
            depths.AddRange(block);
            source.ReadConfidence(start, block);
            confidence.AddRange(block);
        }

        return new DepthMap
        {
            ImageId = source.ImageId,
            Width = source.Width,
            Height = source.Height,
            Samples = new PagedDepthSamples(depths, confidence)
        };
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        try
        {
            Work.Dispose();
        }
        finally
        {
            try
            {
                session.Dispose();
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
