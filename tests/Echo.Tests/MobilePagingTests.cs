using Echo.Mobile;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Records;

namespace Echo.Tests;

public sealed class MobilePagingTests
{
    internal void Run(TestSuite tests)
    {
        tests.Run("Mobile depth paging preserves samples while evicting pages and cleans scratch", RoundTrip);
        tests.Run("Mobile paging releases scratch on cancellation and disk budget failure", FailureCleanup);
    }

    private void RoundTrip()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-mobile-paging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var checkpoint = Path.Combine(directory, "checkpoint.txt");
        File.WriteAllText(checkpoint, "retained");
        try
        {
            using (var pages = new MobilePagingSession(new BulkDataSession(65536, 8 * 1024 * 1024), directory))
            {
                var source = new DepthMap
                {
                    ImageId = "photo",
                    Width = 256,
                    Height = 256,
                    Depth = Enumerable.Range(0, 65536).Select(index => (float)index).ToArray(),
                    Confidence = Enumerable.Repeat(.75f, 65536).ToArray()
                };
                var result = pages.PageDepth(source, default);
                Check(result.Depth.Length == 0 && result.Confidence.Length == 0 && result.SampleCount == 65536,
                    "Paged maps must not retain resident arrays.");
                for (var index = 65535; index >= 0; index -= 127)
                {
                    Check(result.DepthAt(index) == source.DepthAt(index) && result.ConfidenceAt(index) == .75f,
                        "Samples changed across page eviction.");
                }
                var emptyConfidence = pages.PageDepth(new DepthMap { Depth = [1, 2, 3] }, default);
                Check(emptyConfidence.ConfidenceAt(2) == 0, "Absent confidence must remain zero.");
                Check(pages.Statistics.PeakResidentBytes <= 65536 && pages.Statistics.Evictions > 0 && pages.Statistics.ReadBytes > 0,
                    "The shared resident budget must be enforced with actual disk reads and evictions.");
            }
            Check(!Directory.EnumerateDirectories(directory, "paging-*").Any(), "Scratch survived disposal.");
            Check(File.ReadAllText(checkpoint) == "retained", "Checkpoints must survive scratch cleanup.");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private void FailureCleanup()
    {
        var directory = Path.Combine(Path.GetTempPath(), "echo-mobile-paging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            try
            {
                using var pages = new MobilePagingSession(new BulkDataSession(65536, 1024), directory);
                var buffer = pages.Work.List(new IntRecordCodec());
                for (var index = 0; index < 10000; index++)
                {
                    buffer.Add(index);
                }
                throw new InvalidOperationException("Disk budget was ignored.");
            }
            catch (EchoException error) when (error.Message.Contains("scratch-disk budget"))
            {
            }
            Check(!Directory.EnumerateDirectories(directory, "paging-*").Any(), "Disk failure leaked scratch.");
            try
            {
                using var pages = new MobilePagingSession(new BulkDataSession(65536, 1024 * 1024), directory);
                pages.Work.List(new IntRecordCodec()).Add(1);
                pages.PageDepth(new DepthMap { Depth = [1] }, new CancellationToken(true));
                throw new InvalidOperationException("Cancellation was ignored.");
            }
            catch (OperationCanceledException)
            {
            }
            Check(!Directory.EnumerateDirectories(directory, "paging-*").Any(), "Cancellation leaked scratch.");
        }
        finally
        {
            Directory.Delete(directory, true);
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
