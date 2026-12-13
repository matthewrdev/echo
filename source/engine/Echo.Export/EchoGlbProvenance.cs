namespace Echo.Export;

public sealed class EchoGlbProvenance
{
    public string ProjectId { get; set; } = "";
    public string RunId { get; set; } = "";
    public DateTimeOffset? CreatedUtc
    {
        get; set;
    }
}
