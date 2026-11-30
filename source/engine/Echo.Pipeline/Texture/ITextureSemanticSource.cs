using Echo.Models;
using Echo.Pipeline.Runs;

namespace Echo.Pipeline.Texture;

public interface ITextureSemanticSource
{
    IReadOnlyDictionary<string, SemanticMap> Read(RunContext context);
}
