namespace Echo.Infrastructure;

public interface IAtomicFileWriter
{
    string? AtomicWrite(string path, Action<Stream> write, bool durable = true);
}
