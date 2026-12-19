using Echo.Models;
using Echo.Projects;

namespace Echo.Handoff;

public interface IReconstructionReviewBuilder
{
    HandoffReview Build(IProjectStore store, RunData run, ReconstructionScene scene, Func<string, string> validatePath);
}
