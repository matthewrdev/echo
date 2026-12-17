using Echo.Handoff;
using Echo.Models;

namespace Echo.Cli.Commands.Images;

public sealed class MobileCommand : ICliCommand
{
    private readonly IHandoffServer server;
    private readonly ICommandOutput output;

    public MobileCommand(IHandoffServer server, ICommandOutput output)
    {
        this.server = server;
        this.output = output;
    }

    public IReadOnlyCollection<string> Names => ["mobile"];
    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("mobile receive", "--project PATH mobile receive [--stdio] [--events ndjson]",
            "Receive photos from Echo iOS into this project over paired HTTPS. Prints a temporary pairing record. Stop with Ctrl-C; --stdio also stops when stdin closes or receives a line.")
    ];

    public int Execute(Arguments args)
    {
        var valid = args.Words.Count == 2 && args.Word(1, "") == "receive"
            && args.Options.Keys.All(key => key is "project" or "stdio" or "events");
        if (!valid)
        {
            throw new EchoException("Invalid mobile arguments. Use mobile --help.", 2);
        }

        var project = args.Get("project", null) ?? throw new EchoException("--project PATH is required.", 2);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            RunAsync(project, args.Options.ContainsKey("stdio"), args.IsNdjson, cancellation).GetAwaiter().GetResult();
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }

        return 0;
    }

    private async Task RunAsync(string project, bool stdio, bool events, CancellationTokenSource cancellation)
    {
        var hosting = server.RunAsync(project, pairing => output.Progress(pairing, ndjson: true), cancellation.Token,
            events ? progress => output.Progress(progress, ndjson: true) : null);
        if (stdio)
        {
            await Task.WhenAny(hosting, Console.In.ReadLineAsync(cancellation.Token).AsTask());
            cancellation.Cancel();
        }

        await hosting;
    }
}
