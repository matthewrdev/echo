using Echo.Pipeline.Runs;
using Echo.Models;

namespace Echo.Pipeline.Meshes;

public interface IMeshPhotographRefiner
{
    IReadOnlyDictionary<string, PhotographSharpnessMap> Refine(RunContext context, string directory, Action<OperationProgress> progress, string? geometryDirectory = null);
}
