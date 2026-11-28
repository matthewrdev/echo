namespace Echo.Handoff;

public sealed class HandoffRun
{
    public string Id { get; set; } = "";
    public string Target { get; set; } = "";
    public DateTimeOffset Created
    {
        get; set;
    }
}
