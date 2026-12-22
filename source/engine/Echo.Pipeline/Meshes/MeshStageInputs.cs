using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Meshes;

// Shared only by the phases of one mesh build. Paged data belongs to the stage's data session.
public sealed class MeshStageInputs
{
    private readonly RunContext context;
    private readonly IReadOnlyList<string> depthUnits;
    private IReadOnlyList<DepthMap>? maps;
    private IReadOnlyDictionary<string, SemanticMap>? semantics;

    public MeshStageInputs(RunContext context, IReadOnlyList<string> depthUnits)
    {
        this.context = context;
        this.depthUnits = depthUnits;
        Scene = context.Scene();
    }

    public ReconstructionScene Scene
    {
        get;
    }

    public IReadOnlyList<DepthMap> Maps => maps ??= context.DepthMaps(depthUnits, coverage: context.SubjectDistances?.Geometry);

    public IReadOnlyDictionary<string, SemanticMap> Semantics => semantics ??= LoadSemantics();

    private IReadOnlyDictionary<string, SemanticMap> LoadSemantics()
    {
        if (!context.ProcessingProject.Settings.OptimiseVegetation)
        {
            return new Dictionary<string, SemanticMap>();
        }

        var units = context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json");
        return units.ToDictionary(pair => pair.Key,
            pair => context.ReadData<SemanticMap>(context.Store.PathFor(pair.Value + "/semantics.json")));
    }
}
