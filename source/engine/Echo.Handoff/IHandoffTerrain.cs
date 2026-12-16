namespace Echo.Handoff;

public interface IHandoffTerrain
{
    HandoffDem Export(string project, string projectId, string sourceId, string area, CancellationToken cancellation);
}
