namespace Echo.Handoff;

public sealed class HandoffReceipt
{
    public string ProjectId { get; init; } = "";
    public string ImageId { get; init; } = "";
    public string Sha256 { get; init; } = "";
}
