using Echo.Models;
using Echo.Projects;

namespace Echo.Pipeline.DepthEstimation;

public interface IDepthRangePreviewService
{
    DepthRangePreview Estimate(IProjectStore store, string runId, Settings? settings, CancellationToken cancellation);
}
