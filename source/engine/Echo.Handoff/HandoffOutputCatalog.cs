using Echo.Models;

namespace Echo.Handoff;

public sealed record HandoffOutputCatalog(string ProjectId, int Revision, Settings Settings,
    List<ProjectArtifact> Outputs, List<ProjectGeoPolygon> Polygons, Dictionary<string, string> DemNames, string[] ImageSets, string[] ImageIds,
    HandoffTrack? Track, string TrackVersion);
