using Echo.Resources;
using System.Text;
using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.SurfaceCompletion;

public sealed class EmbeddedPoissonWorker : IPoissonWorker
{
    public void Execute(string input, string output, int depth, CancellationToken cancellation,
        Action<string>? progress = null, ProcessingMemoryTracker? memory = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var error = new StringBuilder(2048);
        Exception? callbackError = null;
        PoissonCancellationCallback cancelled = () => cancellation.IsCancellationRequested || callbackError != null ? 1 : 0;
        PoissonProgressCallback report = message =>
        {
            try
            {
                progress?.Invoke(message);
            }
            catch (Exception failure)
            {
                callbackError = failure;
            }
        };
        var result = PoissonNative.Reconstruct(input, output, depth, error, error.Capacity, cancelled, report);
        GC.KeepAlive(cancelled);
        GC.KeepAlive(report);
        cancellation.ThrowIfCancellationRequested();
        if (callbackError != null)
        {
            throw new EchoException("Surface completion callback failed: " + callbackError.Message, 5);
        }

        if (result != 0)
        {
            throw new EchoException("Surface completion failed: " + error, 5);
        }
    }
}
