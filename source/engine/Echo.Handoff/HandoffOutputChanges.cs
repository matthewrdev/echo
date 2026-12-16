using Echo.Models;

namespace Echo.Handoff;

public sealed record HandoffOutputChanges(string ProjectId, int Revision, Settings? Settings,
    ProjectArtifact[] Outputs, ProjectGeoPolygon[] NewPolygons, string? ExpectedTrackVersion = null, HandoffTrack? Track = null);
