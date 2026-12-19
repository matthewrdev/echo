using System.Net.Sockets;
using System.Text.Json;

namespace Echo.Host;

public sealed class HostServer : IHostServer
{
    private readonly IHostStore store;
    private readonly IHostProcess process;
    private HostRegistry registry = new();
    private bool stopping;
    private long offset;

    public HostServer(IHostStore store, IHostProcess process)
    {
        this.store = store;
        this.process = process;
    }

    public void Serve()
    {
        using var lease = store.Lock();
        registry = store.Load();
        var path = store.PathFor("host.sock");
        File.Delete(path);
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen(16);
        while (!stopping && File.Exists(path))
        {
            Schedule();
            if (socket.Poll(250000, SelectMode.SelectRead))
            {
                using var client = socket.Accept();
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;
                try
                {
                    Respond(client);
                }
                catch (Exception error) when (error is IOException or SocketException)
                {
                    // A disconnected client does not own the job.
                }
            }
        }
    }

    private void Respond(Socket client)
    {
        using var stream = new NetworkStream(client);
        using var reader = new StreamReader(stream);
        using var writer = new StreamWriter(stream);
        try
        {
            var request = JsonSerializer.Deserialize<HostRequest>(reader.ReadLine() ?? "", JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("Missing request.");
            var result = Execute(request);
            if (request.Action != "status")
            {
                try
                {
                    store.Save(registry);
                }
                catch (IOException)
                {
                    // Never launch an in-memory submission after reporting a failed registry write.
                    stopping = true;
                    throw;
                }
            }

            writer.WriteLine(JsonSerializer.Serialize(result, JsonSerializerOptions.Web));
        }
        catch (Exception error)
        {
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                error = error.Message
            }));
        }
    }

    private object Execute(HostRequest request)
    {
        switch (request.Action)
        {
            case "status":
                break;
            case "stop":
                if (registry.Jobs.Any(job => job.ExitCode == null))
                {
                    throw new InvalidOperationException("Finish or cancel pending jobs before stopping Echo Host.");
                }

                stopping = true;
                break;
            case "pause":
                registry.Paused = true;
                break;
            case "resume":
                registry.Paused = false;
                break;
            case "submit":
                return Submit(request.Job ?? throw new ArgumentException("Missing job."));
            default:
                return Control(request);
        }

        return new
        {
            running = !stopping,
            registry.Paused
        };
    }

    private HostJob Submit(HostJob job)
    {
        if (!Guid.TryParseExact(job.Id, "D", out _) || !File.Exists(job.Project))
        {
            throw new ArgumentException("Expected a UUID and an existing project file.");
        }

        if (registry.Jobs.Any(item => string.Equals(item.Id, job.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Job already exists.");
        }

        var settings = job.Arguments.IndexOf("--settings");
        if (settings >= 0)
        {
            var copy = store.PathFor(job.Id + ".settings");
            File.Copy(job.Arguments[settings + 1], copy);
            job.Arguments[settings + 1] = copy;
        }

        var queued = new HostJob
        {
            Id = job.Id,
            Project = job.Project,
            Arguments = job.Arguments,
            RunId = job.RunId,
            MobileProjectId = job.MobileProjectId
        };
        registry.Jobs.Add(queued);
        return queued;
    }

    private HostJob Control(HostRequest request)
    {
        var job = registry.Jobs.SingleOrDefault(item => item.Id == request.Id)
            ?? throw new ArgumentException("Unknown job.");
        switch (request.Action)
        {
            case "jobs.pause" when job.State == "running":
                process.Signal(job, "STOP");
                job.State = "paused";
                break;
            case "jobs.resume" when job.State == "paused":
                process.Signal(job, "CONT");
                job.State = "running";
                break;
            case "jobs.cancel" when job.State == "queued":
                Finish(job, 130);
                break;
            case "jobs.cancel" when job.State is "paused" or "running":
                if (job.State == "paused")
                {
                    process.Signal(job, "CONT");
                }

                process.Signal(job, "INT");
                job.State = "cancelling";
                break;
            default:
                throw new InvalidOperationException("Unsupported action for " + job.State + " job.");
        }

        return job;
    }

    private void Schedule()
    {
        var active = registry.Jobs.FirstOrDefault(job => job.Pid != null);
        if (active != null)
        {
            var alive = process.Alive(active);
            var changed = ReadEvents(active);
            if (!alive)
            {
                var result = store.PathFor(active.Id + ".result");
                var code = File.Exists(result) && int.TryParse(File.ReadAllText(result), out var value) ? value : 4;
                Finish(active, active.State == "cancelling" ? 130 : code);
                offset = 0;
                changed = true;
            }

            if (changed)
            {
                store.Save(registry);
            }

            return;
        }

        if (registry.Paused || registry.Jobs.FirstOrDefault(job => job.State == "queued") is not HostJob next)
        {
            return;
        }

        try
        {
            process.StartWorker(next);
        }
        catch (Exception error)
        {
            next.Message = error.Message;
            Finish(next, 4);
        }

        store.Save(registry);
    }

    private void Finish(HostJob job, int code)
    {
        job.FinishedAt = DateTimeOffset.UtcNow;
        job.ExitCode = code;
        job.Pid = null;
        job.State = code switch
        {
            0 => "completed",
            130 => "cancelled",
            _ => "failed"
        };
        if (code == 0)
        {
            job.Progress = 1;
        }
        else if (job.State == "failed")
        {
            var path = store.PathFor(job.Id + ".error");
            if (File.Exists(path))
            {
                job.Message = File.ReadLines(path).LastOrDefault() ?? "Worker exited unexpectedly.";
            }
        }
    }

    private bool ReadEvents(HostJob job)
    {
        var previous = offset;
        offset = store.ReadEvents(job.Id, offset, line =>
        {
            try
            {
                job.Report(line);
            }
            catch (Exception error) when (error is JsonException or InvalidOperationException)
            {
                // Preserve non-event output for followers.
            }
        });
        return previous != offset;
    }
}
