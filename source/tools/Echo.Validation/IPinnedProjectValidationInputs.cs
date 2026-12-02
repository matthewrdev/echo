using Echo.Projects;

namespace Echo.Validation;

public interface IPinnedProjectValidationInputs
{
    IProjectStore Prepare(ReconstructionCase fixture, string dataset, string output, CancellationToken cancellation);
}
