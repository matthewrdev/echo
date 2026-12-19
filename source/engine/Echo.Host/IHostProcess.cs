namespace Echo.Host;

public interface IHostProcess
{
    void StartHost();
    void StartWorker(HostJob job);
    bool Alive(HostJob job);
    void Signal(HostJob job, string signal);
}
