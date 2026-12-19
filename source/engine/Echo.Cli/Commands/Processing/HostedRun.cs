using System.Text.Json;
using Echo.Host;
using Echo.Models;
using Echo.Projects;

namespace Echo.Cli.Commands.Processing;

public sealed class HostedRun
{
    private readonly IHostClient host;
    private readonly IHumanCommandOutput human;
    private readonly ICommandOutput output;

    public HostedRun(IHostClient host, IHumanCommandOutput human, ICommandOutput output)
    {
        this.host = host;
        this.human = human;
        this.output = output;
    }

    public int Execute(IProjectStore store, Arguments args)
    {
        var resume = args.Word(1, "") == "resume";
        var job = WorkerRequest.Create(store.ProjectFile, args, resume ? args.RequiredWord(2) : null);
        if (!resume)
        {
            WorkerRequest.Pin(job, store.Load());
        }

        host.Send(new HostRequest("submit", Job: job));
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, signal) =>
        {
            signal.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            var progress = args.IsHuman ? human.CreateProgress() : null;
            var result = host.Follow(job.Id, line => Report(line, args, progress), cancellation.Token);
            var summary = args.Get("events", null) != "none" || args.Options.ContainsKey("json");
            if (result == 0 && !args.IsNdjson && summary)
            {
                var saved = host.Jobs().Single(item => item.Id == job.Id);
                var run = store.GetRun(saved.RunId ?? throw new IOException("Worker returned no run identifier."));
                if (args.IsHuman && !args.Options.ContainsKey("json"))
                {
                    human.Write(run, store.Root);
                }
                else
                {
                    output.Write(run);
                }
            }

            return result;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    private void Report(string line, Arguments args, HumanRunProgress? progress)
    {
        if (args.IsNdjson)
        {
            Console.WriteLine(line);
        }
        else if (progress != null && JsonSerializer.Deserialize<RunEvent>(line, JsonSerializerOptions.Web) is RunEvent entry)
        {
            foreach (var key in entry.Payload.Keys)
            {
                if (entry.Payload[key] is JsonElement element)
                {
                    entry.Payload[key] = element.ValueKind switch
                    {
                        JsonValueKind.String => element.GetString(),
                        JsonValueKind.Number when element.TryGetInt64(out var integer) => integer,
                        _ => null
                    };
                }
            }

            progress.Report(entry);
        }
    }
}
