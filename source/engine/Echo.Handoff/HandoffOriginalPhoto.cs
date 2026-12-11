namespace Echo.Handoff;

public sealed class HandoffOriginalPhoto
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public IReadOnlyList<string> Sets { get; init; } = [];
    public string Sha256 { get; init; } = "";
    public string Extension { get; init; } = "";
    public long Bytes
    {
        get; init;
    }
    public string? UnavailableReason
    {
        get; init;
    }
}
