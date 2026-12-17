using Echo.Models;

namespace Echo.Pipeline.DepthEstimation;

internal sealed record PreparedDepth(DepthMap Map, List<ProcessingExecution> Executions);
