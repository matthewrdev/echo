using Echo.Models;

namespace Echo.Pipeline.Filtering;

public interface IArtifactInputFilter
{
    List<TerrainFootprint> Apply(ProjectData project, ProjectArtifact artifact, string root, CancellationToken cancellation,
        Action<string, int>? report = null);
}
