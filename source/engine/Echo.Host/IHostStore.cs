namespace Echo.Host;

public interface IHostStore
{
    void Prepare();
    string PathFor(string name);
    long ReadEvents(string id, long offset, Action<string> report);
    HostRegistry Load();
    void Save(HostRegistry registry);
    IDisposable Lock();
}
