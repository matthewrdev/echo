using System.Text.Json;

namespace Echo.Host;

public sealed class HostStore : IHostStore
{
    private readonly string directory;

    public HostStore()
    {
        directory = Path.GetFullPath(Environment.GetEnvironmentVariable("ECHO_HOST_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".echo", "host"));
    }

    public string PathFor(string name) => Path.Combine(directory, name);

    public void Prepare()
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Echo Host requires a Unix system.");
        }

        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(directory, owner);
        if ((File.GetUnixFileMode(directory) & ~owner) != 0)
        {
            throw new IOException("Echo Host requires a private directory (permissions 0700).");
        }
    }

    public IDisposable Lock()
    {
        Prepare();
        return File.Open(PathFor("host.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public long ReadEvents(string id, long offset, Action<string> report)
    {
        var path = PathFor(id + ".events");
        if (!File.Exists(path))
        {
            return offset;
        }

        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Position = offset;
        using var reader = new StreamReader(stream);
        var length = stream.Length;
        while (reader.ReadLine() is string line)
        {
            // Worker output is UTF-8 NDJSON with LF terminators. Retry the unfinished last line.
            var end = offset + System.Text.Encoding.UTF8.GetByteCount(line) + 1;
            if (end > length)
            {
                break;
            }

            offset = end;
            report(line);
        }

        return offset;
    }

    public HostRegistry Load()
    {
        var path = PathFor("jobs.json");
        return File.Exists(path)
            ? JsonSerializer.Deserialize<HostRegistry>(File.ReadAllText(path), JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("Invalid Echo Host registry.")
            : new HostRegistry();
    }

    public void Save(HostRegistry registry)
    {
        var temporary = PathFor("jobs.tmp");
        File.WriteAllText(temporary, JsonSerializer.Serialize(registry, JsonSerializerOptions.Web));
        File.Move(temporary, PathFor("jobs.json"), true);
    }
}
