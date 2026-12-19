using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;

namespace Echo.Host;

public sealed class HostProcess : IHostProcess, IDisposable
{
    private readonly IHostStore store;
    private Process? current;

    public HostProcess(IHostStore store)
    {
        this.store = store;
    }

    public void StartHost()
    {
        var start = Command("exec \"$@\" </dev/null >/dev/null 2>\"$ECHO_HOST_ERROR\"");
        store.Prepare();
        start.Environment["ECHO_HOST_ERROR"] = store.PathFor("host.error");
        start.ArgumentList.Add("host");
        start.ArgumentList.Add("serve");
        using var child = Process.Start(start) ?? throw new IOException("Could not start Echo Host.");
    }

    public void StartWorker(HostJob job)
    {
        // Redirect to durable files so neither a disconnected client nor a host restart closes the worker's pipes.
        var start = Command("exec \"$@\" </dev/null >\"$ECHO_JOB_LOG\" 2>\"$ECHO_JOB_ERROR\"");
        start.Environment["ECHO_JOB_LOG"] = store.PathFor(job.Id + ".events");
        start.Environment["ECHO_JOB_ERROR"] = store.PathFor(job.Id + ".error");
        start.Environment["ECHO_WORKER_ID"] = job.Id;
        start.ArgumentList.Add("--project");
        start.ArgumentList.Add(job.Project);
        start.ArgumentList.Add("run");
        start.ArgumentList.Add(job.RunId == null ? "start" : "resume");
        if (job.RunId != null)
        {
            start.ArgumentList.Add(job.RunId);
        }

        foreach (var argument in job.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.ArgumentList.Add("--events");
        start.ArgumentList.Add("ndjson");
        current?.Dispose();
        current = Process.Start(start) ?? throw new IOException("Could not start Echo Worker.");
        job.StartedAt = DateTimeOffset.UtcNow;
        job.Pid = current.Id;
        try
        {
            job.StartedTicks = current.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            // A short-lived worker may already have exited. Retain its original process handle.
        }
        job.State = "running";
    }

    private ProcessStartInfo Command(string script)
    {
        var path = Environment.ProcessPath ?? throw new IOException("Missing Echo executable.");
        var start = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = "/" };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        start.ArgumentList.Add("echo");
        start.ArgumentList.Add(path);
        if (Path.GetFileName(path) == "dotnet")
        {
            start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        }

        return start;
    }

    public bool Alive(HostJob job)
    {
        if (job.Pid is not int pid)
        {
            return false;
        }

        if (current?.Id == pid)
        {
            return !current.HasExited;
        }

        // Reconnect only after a host restart. Verify start time as the OS can recycle PIDs.
        try
        {
            using var worker = Process.GetProcessById(pid);
            return !worker.HasExited && worker.StartTime.ToUniversalTime().Ticks == job.StartedTicks;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    public void Dispose() => current?.Dispose();

    public void Signal(HostJob job, string signal)
    {
        if (!Alive(job))
        {
            throw new InvalidOperationException("Worker already exited.");
        }

        using var command = Process.Start("/bin/kill", new[] { "-" + signal, job.Pid.ToString()! })!;
        command.WaitForExit();
        if (command.ExitCode != 0)
        {
            throw new IOException("Worker did not accept " + signal);
        }
    }
}
