using System.Diagnostics;
using Echo.Models;

namespace Echo.Cli.Commands.Runtime;

public sealed class MonitorCommand : ICliCommand
{
    public IReadOnlyCollection<string> Names => ["monitor"];

    public IReadOnlyList<CommandUsage> Usage =>
    [
        new("monitor settings", "monitor settings [SETTING on|off]",
            "Mac settings: login, notifications, started, completed, failed, cancelled, stalled, queue-completed, disconnected, low-disk. Notifications is the master switch.")
    ];

    public int Execute(Arguments arguments)
    {
        var read = arguments.Words.Count == 2;
        var known = arguments.Word(2, "") is "login" or "notifications" or "started" or "completed" or "failed"
            or "cancelled" or "stalled" or "queue-completed" or "disconnected" or "low-disk";
        var validSetting = known && arguments.Word(3, "") is "on" or "off";
        var write = arguments.Words.Count == 4 && validSetting;
        var validAction = arguments.Word(1, "") == "settings" && (read || write);
        if (!validAction || arguments.Options.Keys.Any(key => key != "json"))
        {
            throw new ArgumentException("Use echo monitor settings --help.");
        }

        var directory = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        var executable = Environment.GetEnvironmentVariable("ECHO_MONITOR")
            ?? Path.GetFullPath(Path.Combine(directory, "..", "Helpers", "EchoMonitor.app", "Contents", "MacOS", "EchoMonitor"));
        if (!File.Exists(executable))
        {
            throw new EchoException("Use the CLI in Echo.app on Mac or set ECHO_MONITOR to the bundled EchoMonitor executable.", 5);
        }

        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add("--settings");
        foreach (var argument in arguments.Words.Skip(2))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new IOException("Cannot start EchoMonitor.");
        process.WaitForExit();
        return process.ExitCode;
    }
}
