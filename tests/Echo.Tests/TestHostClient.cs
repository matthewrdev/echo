using Echo.Host;

namespace Echo.Tests;

internal sealed class TestHostClient : IHostClient
{
    private readonly List<HostJob> jobs = [];

    public IReadOnlyList<HostJob> Jobs() => jobs;

    public string Send(HostRequest request)
    {
        if (request.Action == "submit" && request.Job != null)
        {
            jobs.Add(request.Job);
        }
        else if (request.Action == "jobs.cancel")
        {
            var job = jobs.Single(entry => entry.Id == request.Id);
            job.State = "cancelled";
            job.ExitCode = 130;
        }
        else
        {
            throw new InvalidOperationException(request.Action);
        }

        return "{}";
    }

    public int Follow(string id, Action<string>? report = null, CancellationToken cancellation = default)
        => throw new InvalidOperationException("The receiver must not block on processing.");
}
