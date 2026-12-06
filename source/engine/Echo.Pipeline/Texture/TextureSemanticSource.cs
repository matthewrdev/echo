using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Texture;

public sealed class TextureSemanticSource : ITextureSemanticSource
{
    public IReadOnlyDictionary<string, SemanticMap> Read(RunContext context)
    {
        var settings = context.Run.Snapshot.Settings;
        var needsSemantics = settings.TextureSuppressSky || settings.OptimiseVegetation;
        if (!needsSemantics || !context.Run.Artifacts.ContainsKey("semantics"))
        {
            return new Dictionary<string, SemanticMap>();
        }

        var units = context.ReadArtifact<Dictionary<string, string>>("semantics", "units.json");
        var maps = new Dictionary<string, SemanticMap>();
        foreach (var unit in units)
        {
            context.Cancellation.ThrowIfCancellationRequested();
            maps.Add(unit.Key, context.ReadData<SemanticMap>(context.Store.PathFor(unit.Value + "/semantics.json")));
        }

        return maps;
    }
}
