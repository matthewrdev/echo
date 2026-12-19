using System.Net.Sockets;
using System.Text.Json;

namespace Echo.Host;

public sealed class HostClient : IHostClient
{
    private readonly IHostStore store;
    private readonly IHostProcess process;

    public HostClient(IHostStore store, IHostProcess process)
    {
        this.store = store;
        this.process = process;
    }

    public IReadOnlyList<HostJob> Jobs() => store.Load().Jobs;

    public string Send(HostRequest request)
    {
        var endpoint = new UnixDomainSocketEndPoint(store.PathFor("host.sock"));
        for (var attempt = 0; attempt < 60; attempt++)
        {
            using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                client.Connect(endpoint);
            }
            catch (SocketException)
            {
                if (request.Action is "status" or "stop")
                {
                    return JsonSerializer.Serialize(new
                    {
                        running = false,
                        paused = store.Load().Paused
                    });
                }

                if (attempt == 0)
                {
                    process.StartHost();
                }

                Thread.Sleep(100);
                continue;
            }

            var command = request.Action == "start" ? new HostRequest("status") : request;
            client.ReceiveTimeout = 10000;
            using var stream = new NetworkStream(client);
            using var writer = new StreamWriter(stream) { AutoFlush = true };
            using var reader = new StreamReader(stream);
            writer.WriteLine(JsonSerializer.Serialize(command, JsonSerializerOptions.Web));
            var response = reader.ReadLine() ?? throw new IOException("Echo Host disconnected.");
            using var document = JsonDocument.Parse(response);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                throw new InvalidOperationException(error.GetString());
            }

            return response;
        }

        throw new IOException("Echo Host did not start. Run echo host serve for diagnostics.");
    }

    public int Follow(string id, Action<string>? report = null, CancellationToken cancellation = default)
    {
        long position = 0;
        var heartbeat = Environment.TickCount64;
        var requested = false;
        while (true)
        {
            var job = Jobs().SingleOrDefault(entry => entry.Id == id) ?? throw new ArgumentException("Unknown job.");
            position = store.ReadEvents(id, position, report ?? Console.WriteLine);
            if (job.ExitCode == null && Environment.TickCount64 - heartbeat > 5000)
            {
                Send(new HostRequest("start"));
                heartbeat = Environment.TickCount64;
            }

            if (job.ExitCode is int code)
            {
                var errors = store.PathFor(id + ".error");
                if (File.Exists(errors))
                {
                    Console.Error.Write(File.ReadAllText(errors));
                }
                else if (code != 0)
                {
                    Console.Error.WriteLine(job.Message);
                }

                return code;
            }

            if (!requested && cancellation.IsCancellationRequested)
            {
                requested = true;
                Send(new HostRequest("jobs.cancel", id));
            }

            Thread.Sleep(250);
        }
    }
}
