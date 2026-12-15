using Echo.Models;
using Echo.Resources;
using Echo.Telemetry;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Echo.Compute;

/// <summary>Selects compute devices and admits operation sessions under the configured memory budget.</summary>
public sealed class ComputeService : IComputeService
{
    private readonly IComputeDevice[] devices;
    private readonly IProcessingResourcePlanner? planner;
    private readonly long defaultBudget;
    private readonly IPerformanceTrace trace;
    private readonly ILogger<ComputeService> logger;
    private readonly AsyncLocal<ComputeScope?> scope = new();

    public ComputeService(IEnumerable<IComputeDevice> devices, IPerformanceTrace trace, ILogger<ComputeService>? logger = null, IProcessingResourcePlanner? planner = null)
    {
        this.planner = planner;
        var hardware = planner?.Hardware ?? ResourceSizing.Host();
        defaultBudget = ResourceSizing.AcceleratorBudget(hardware, AutomaticMemoryBudget.ResolveBytes(hardware.MemoryBytes), "compute");
        this.devices = devices.ToArray();
        this.trace = trace;
        this.logger = logger ?? NullLogger<ComputeService>.Instance;
    }

    public int MatchingConcurrency => devices.Length == 0 ? 1 : devices[0].MatchingConcurrency;

    public string GetImplementation(ComputeOperation operation) => string.Join(";", devices.Select(device => device.GetImplementation(operation)));

    public ResourceSession? Resources => planner?.Current;
    public long MaximumBufferBytes => planner?.Hardware.MaximumBufferBytes ?? int.MaxValue;
    public long MemoryBudgetBytes => scope.Value?.MemoryBudgetBytes ?? Resources?.AcceleratorBytes ?? defaultBudget;

    public bool CanAllocate(long byteCount, ComputeBackend backend)
    {
        if (backend == ComputeBackend.Cpu)
        {
            return false;
        }

        if (byteCount >= 0 && byteCount <= MemoryBudgetBytes)
        {
            return true;
        }

        Resources?.Measure("Compute request exceeds budget", byteCount, "bytes");
        if (backend == ComputeBackend.Metal)
        {
            throw new ComputeException("The requested compute operation exceeds the Metal session memory budget.");
        }

        return false;
    }

    public void RecordExecution(ComputeExecution execution) => scope.Value?.Record(execution);

    public ComputeScope BeginScope(long memoryBudgetBytes)
    {
        var previous = scope.Value;
        var current = new ComputeScope(Math.Clamp(memoryBudgetBytes, 4, previous?.MemoryBudgetBytes ?? Resources?.AcceleratorBytes ?? long.MaxValue), previous, () => scope.Value = previous);
        scope.Value = current;
        return current;
    }

    public IComputeSession? Open(ComputeBackend backend, CancellationToken cancellation) => OpenSession(backend, cancellation, null);

    public IComputeSession? OpenForMatching(ComputeBackend backend, long requiredBytes, CancellationToken cancellation) =>
        OpenSession(backend, cancellation, requiredBytes);

    private IComputeSession? OpenSession(ComputeBackend backend, CancellationToken cancellation, long? matchingBytes)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(backend))
        {
            throw new ArgumentOutOfRangeException(nameof(backend));
        }

        if (backend == ComputeBackend.Cpu)
        {
            return null;
        }

        foreach (var device in devices)
        {
            try
            {
                using var opening = trace.Begin("Acquire Metal session", PerformanceSpanKind.Wait, PerformanceBackend.Metal);
                var session = matchingBytes is long requiredBytes
                    ? device.OpenForMatching(cancellation, MemoryBudgetBytes, requiredBytes)
                    : device.Open(cancellation, MemoryBudgetBytes);
                opening?.Complete();
                if (session != null)
                {
                    var executions = new Dictionary<ComputeOperation, ComputeExecution>();
                    return new ObservedComputeSession(session, kernel =>
                    {
                        var operation = ComputeKernelOperation.For(kernel);
                        if (!executions.TryGetValue(operation, out var execution))
                        {
                            execution = new ComputeExecution
                            {
                                Operation = operation,
                                Backend = ComputeBackend.Metal,
                                Precision = kernel is ComputeKernel.LodBoundaryClear or ComputeKernel.LodBoundaryCount or ComputeKernel.LodBoundaryMark
                                    ? ComputePrecision.IntegerExact : ComputePrecision.Float32,
                                Device = session.Device,
                                Implementation = device.GetImplementation(operation)
                            };
                            executions.Add(operation, execution);
                        }

                        RecordExecution(execution);
                    }, trace, Resources);
                }
            }
            catch (ComputeException error) when (backend == ComputeBackend.Auto)
            {
                Resources?.Measure("Accelerator unavailable", 1, "fallbacks");
                logger.LogDebug(error, "Could not open {DeviceType} for automatic compute", device.GetType().Name);
            }
        }

        if (backend == ComputeBackend.Metal)
        {
            throw new ComputeException("Metal processing was requested but no Metal compute device is available.");
        }

        return null;
    }
}
