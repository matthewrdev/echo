using Echo.Models;
using Echo.Compute;

namespace Echo.Pipeline.Runs;

internal static class RunComputeReporting
{
    private static ProcessingExecution DescribeCompute(ComputeBackend backend, string component, ComputeScope? scope)
    {
        var devices = scope?.Devices ?? [];
        var accelerated = devices.Length > 0;
        return new ProcessingExecution
        {
            Component = component,
            RequestedBackend = backend.ToString().ToLowerInvariant(),
            ActualBackend = accelerated ? "cpu+metal" : "cpu",
            Device = accelerated ? string.Join("; ", devices) : null,
            Implementation = accelerated ? string.Join("; ", scope!.Executions.Select(execution => execution.Implementation).Distinct(StringComparer.Ordinal)) : "Echo managed processing",
            Precision = accelerated ? "see operation executions; stage-defined CPU" : "stage-defined"
        };
    }

    public static void Append(ComputeBackend backend, string stage, ComputeScope? scope, List<ProcessingExecution> executions)
    {
        if (scope?.Devices.Length > 0)
        {
            executions.AddRange(Describe(backend, stage + ".compute", scope));
        }
    }

    public static List<ProcessingExecution> Describe(ComputeBackend backend, string component, ComputeScope? scope)
    {
        var result = new List<ProcessingExecution> { DescribeCompute(backend, component, scope) };
        foreach (var execution in scope?.Executions ?? [])
        {
            result.Add(new ProcessingExecution
            {
                Component = component + "." + execution.Operation.ToString().ToLowerInvariant(),
                RequestedBackend = backend.ToString().ToLowerInvariant(),
                ActualBackend = execution.Backend.ToString().ToLowerInvariant(),
                Device = execution.Device,
                Implementation = execution.Implementation,
                Precision = execution.Precision == ComputePrecision.IntegerExact ? "integer-exact" : "float32"
            });
        }

        return result;
    }
}
