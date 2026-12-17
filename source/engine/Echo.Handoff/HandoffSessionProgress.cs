namespace Echo.Handoff;

internal sealed class HandoffSessionProgress
{
    private readonly Action<HandoffProgress> report;
    private readonly Lock gate = new();
    private readonly HashSet<string> confirmed = [];
    private long sequence;
    private long receivedBytes;
    private long lastUpdate;
    private int activeRequests;
    private int activeUploads;
    private int failedUploads;

    public HandoffSessionProgress(Action<HandoffProgress> report)
    {
        this.report = report;
    }

    public void Begin(string activity)
    {
        lock (gate)
        {
            activeRequests++;
            if (activity == "upload")
            {
                activeUploads++;
            }

            Publish(activity, false);
        }
    }

    public void Receive(int count)
    {
        lock (gate)
        {
            receivedBytes += count;
            if (Environment.TickCount64 - lastUpdate >= 250)
            {
                Publish("upload", false);
            }
        }
    }

    public void Confirm(string hash)
    {
        lock (gate)
        {
            confirmed.Add(hash);
        }
    }

    public void End(string activity, bool failed)
    {
        lock (gate)
        {
            activeRequests--;
            if (activity == "upload")
            {
                activeUploads--;
                if (failed)
                {
                    failedUploads++;
                }
            }

            Publish(activity, failed);
        }
    }

    private void Publish(string activity, bool failed)
    {
        lastUpdate = Environment.TickCount64;
        sequence++;
        report(new HandoffProgress(sequence, activeRequests, activeUploads, receivedBytes, confirmed.Count,
            failedUploads, activity, failed));
    }
}
