namespace Echo.Host;

public interface IHostClient
{
    string Send(HostRequest request);
    IReadOnlyList<HostJob> Jobs();
    int Follow(string id, Action<string>? report = null, CancellationToken cancellation = default);
}
