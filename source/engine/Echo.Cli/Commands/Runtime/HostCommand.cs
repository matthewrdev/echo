using System.Text.Json;
using Echo.Cli.Commands.Processing;
using Echo.Host;
using Echo.Handoff;
using Echo.Projects;

namespace Echo.Cli.Commands.Runtime;

public sealed class HostCommand : ICliCommand
{
    private readonly IHandoffReviews reviews;
    private readonly IHostServer server;
    private readonly IHostClient client;
    private readonly IProjectStoreFactory projects;

    public HostCommand(IHostServer server, IHostClient client, IProjectStoreFactory projects, IHandoffReviews reviews)
    {
        this.reviews = reviews;
        this.server = server;
        this.client = client;
        this.projects = projects;
    }

    public IReadOnlyCollection<string> Names => ["host", "jobs"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        .. new[] { "start", "serve", "status", "pause", "resume", "stop" }.Select(action =>
            new CommandUsage("host " + action, "host " + action, "Manage local processing. Pause defers new jobs. Stop requires an empty queue.")),
        new("jobs submit", "jobs submit --project PATH [--follow] [--run RUN_ID] [run start options]", "Queue an isolated worker. Follow streams NDJSON."),
        new("jobs preview", "jobs preview ID", "Sample up to 4096 points from the latest committed 3D stage of an active job."),
        new("jobs list", "jobs list", "Show the durable job registry."),
        new("jobs watch", "jobs watch", "Stream registry changes."),
        .. new[] { "inspect", "follow", "pause", "resume", "cancel" }.Select(action =>
            new CommandUsage("jobs " + action, "jobs " + action + " ID", "Inspect, follow or control a job by UUID."))
    ];

    public int Execute(Arguments arguments)
    {
        var group = arguments.Word(0, "");
        var action = arguments.RequiredWord(1);
        if (!Usage.Any(item => item.Path == group + " " + action))
        {
            throw new ArgumentException("Unknown host action.");
        }

        var hasId = group == "jobs" && action is "preview" or "inspect" or "follow" or "pause" or "resume" or "cancel";
        var invalidOptions = action != "submit" && arguments.Options.Keys.Any(key => key != "json");
        if (invalidOptions || arguments.Words.Count != (hasId ? 3 : 2))
        {
            throw new ArgumentException("Invalid arguments. Use " + group + " " + action + " --help.");
        }

        if (group == "host")
        {
            if (action == "serve")
            {
                server.Serve();
            }
            else
            {
                Console.WriteLine(client.Send(new HostRequest(action)));
            }

            return 0;
        }

        switch (action)
        {
            case "submit":
                return Submit(arguments);
            case "list":
            case "watch":
                return List(action == "watch");
            case "preview":
            case "inspect":
                var id = arguments.RequiredWord(2);
                var job = client.Jobs().SingleOrDefault(item => item.Id == id) ?? throw new ArgumentException("Unknown job.");
                if (action == "preview")
                {
                    var run = job.RunId ?? throw new ArgumentException("The worker has not started a run yet.");
                    var project = projects.Open(job.Project).Load();
                    var preview = reviews.Preview(job.Project, project.Id, run, CancellationToken.None);
                    Console.WriteLine(JsonSerializer.Serialize(preview, JsonSerializerOptions.Web));
                }
                else
                {
                    Console.WriteLine(JsonSerializer.Serialize(job, JsonSerializerOptions.Web));
                }

                return 0;
            case "follow":
                return client.Follow(arguments.RequiredWord(2));
            default:
                Console.WriteLine(client.Send(new HostRequest("jobs." + action, arguments.RequiredWord(2))));
                return 0;
        }
    }

    private int List(bool watch)
    {
        string? previous = null;
        do
        {
            var current = JsonSerializer.Serialize(client.Jobs(), JsonSerializerOptions.Web);
            if (current != previous)
            {
                Console.WriteLine(current);
                previous = current;
            }

            if (watch)
            {
                Thread.Sleep(500);
            }
        }
        while (watch);

        return 0;
    }

    private int Submit(Arguments arguments)
    {
        var root = arguments.Get("project", null) ?? throw new ArgumentException("Missing --project.");
        var store = projects.Open(Path.GetFullPath(root));
        var snapshot = store.Load();
        var job = WorkerRequest.Create(store.ProjectFile, arguments, arguments.Get("run", null));
        if (job.RunId == null)
        {
            WorkerRequest.Pin(job, snapshot);
        }

        var result = client.Send(new HostRequest("submit", Job: job));
        if (arguments.Options.ContainsKey("follow"))
        {
            return client.Follow(job.Id);
        }

        Console.WriteLine(result);
        return 0;
    }
}
