using System.Collections.Concurrent;
using System.Threading.Channels;
using Echo.Models;
using Echo.Pipeline.Runs;
using Echo.Resources;
using Echo.Storage.Pages;

namespace Echo.Pipeline.DepthEstimation;

/// <summary>Overlaps independent camera searches with inference without delaying the classifier.</summary>
internal sealed class DepthSearchWindow : IDisposable
{
    private readonly ConcurrentDictionary<string, PreparedDepth> prepared = new(StringComparer.Ordinal);
    private readonly Channel<SemanticMap> pending;
    private readonly CancellationTokenSource lifetime;
    private readonly Task searches;
    private readonly PageMemoryReservation reservation;
    private readonly ResourceLease lease;

    internal DepthSearchWindow(RunContext context, ReconstructionScene scene, ResourceLease lease,
        PageMemoryReservation reservation, Func<CameraPose, SemanticMap, List<ProcessingExecution>, CancellationToken, DepthMap> estimate)
    {
        this.reservation = reservation;
        this.lease = lease;
        var cameras = scene.Cameras.ToDictionary(camera => camera.ImageId, StringComparer.Ordinal);
        var workers = lease.Allocation.Workers;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.Cancellation);
        pending = Channel.CreateBounded<SemanticMap>(workers * 2);
        var options = new ParallelOptions { CancellationToken = lifetime.Token, MaxDegreeOfParallelism = workers };
        searches = Parallel.ForEachAsync(pending.Reader.ReadAllAsync(lifetime.Token), options, (map, token) =>
        {
            if (cameras.TryGetValue(map.ImageId, out var camera))
            {
                using var span = context.Trace.Begin("Overlapped stereo search", PerformanceSpanKind.Operation, PerformanceBackend.Mixed, "depth");
                using var scope = context.BeginComputeScope();
                var executions = new List<ProcessingExecution>();
                var depth = estimate(camera, map, executions, token);
                RunComputeReporting.Append(context.Run.Snapshot.Settings.ComputeBackend, "depth-image", scope, executions);
                prepared.TryAdd(map.ImageId, new PreparedDepth(depth, executions));
            }

            return ValueTask.CompletedTask;
        });
    }

    // If inference outruns this bounded queue, the normal depth pass handles that image.
    public void Offer(SemanticMap map) => pending.Writer.TryWrite(map);

    public void Finish()
    {
        pending.Writer.TryComplete();
        searches.GetAwaiter().GetResult();
        lease.Dispose();
    }

    public DepthMap? Take(string imageId, List<ProcessingExecution> executions)
    {
        if (!prepared.TryRemove(imageId, out var result))
        {
            return null;
        }

        executions.AddRange(result.Executions);
        return result.Map;
    }

    public void Dispose()
    {
        pending.Writer.TryComplete();
        lifetime.Cancel();
        searches.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
        lifetime.Dispose();
        lease.Dispose();
        prepared.Clear();
        reservation.Dispose();
    }
}
