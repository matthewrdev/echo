using Echo.Projects;

namespace Echo.Handoff;

public interface IHandoffTrackStore
{
    HandoffTrack? Read(IProjectStore store);
    string Version(HandoffTrack? track);
    void Replace(IProjectStore store, string expectedVersion, HandoffTrack? track);
}
