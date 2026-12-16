namespace Echo.Handoff;

public interface IHandoffOutputs
{
    HandoffOutputCatalog Read(string project, string projectId);
    HandoffOutputCatalog Apply(string project, string projectId, HandoffOutputChanges changes);
}
