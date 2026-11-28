namespace Echo.Handoff;

public sealed class HandoffPairing
{
    public int Version { get; init; } = 1;
    public string ProjectId { get; init; } = "";
    public string ProjectName { get; init; } = "";
    public string Token { get; init; } = "";
    public string CertificateSha256 { get; init; } = "";
    public string[] Addresses { get; init; } = [];
}
