namespace Echo.Host;

public sealed class HostRegistry
{
    public bool Paused
    {
        get; set;
    }
    public List<HostJob> Jobs { get; set; } = [];
}
