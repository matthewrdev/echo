namespace Echo.Handoff;

public sealed class HandoffPhotoCatalog
{
    public string ProjectId { get; init; } = "";
    public IReadOnlyList<HandoffOriginalPhoto> Photos { get; init; } = [];
}
