using Echo.Models;
using Echo.Telemetry;

namespace Echo.Pipeline.Runs;

internal sealed class RunTraceRecorder : IDisposable
{
    private readonly IPerformanceTraceStore traces;
    private readonly string directory;
    private readonly Action<string, Dictionary<string, object?>> report;
    private readonly object traceSaveGate = new();
    private bool traceWriteWarning;

    public RunTraceRecorder(IPerformanceTraceStore traces, string directory, Action<string, Dictionary<string, object?>> report)
    {
        this.traces = traces;
        this.directory = directory;
        this.report = report;
    }

    public PerformanceTraceSession? Session
    {
        get; private set;
    }

    public void Start(PerformanceTraceSession? session)
    {
        Session = session;
        Save();
    }

    public void Finish(PerformanceStatus status)
    {
        Session?.Finish(status);
        Save();
    }

    public void Dispose() => Session?.Dispose();

    public void Save()
    {
        if (Session == null)
        {
            return;
        }

        try
        {
            lock (traceSaveGate)
            {
                var checkpoint = Session.CaptureCheckpoint();
                traces.Save(directory, checkpoint.Document);
                Session.Acknowledge(checkpoint);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!traceWriteWarning)
            {
                traceWriteWarning = true;
                report("warning", new Dictionary<string, object?>
                {
                    ["message"] = "Performance trace could not be saved: " + error.Message
                });
            }
        }
    }
}
