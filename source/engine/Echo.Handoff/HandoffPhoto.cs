namespace Echo.Handoff;

public sealed class HandoffPhoto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public bool Placed
    {
        get; set;
    }
}
