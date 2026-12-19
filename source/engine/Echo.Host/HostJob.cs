using System.Text.Json;

namespace Echo.Host;

public sealed class HostJob
{
    public required string Id
    {
        get; init;
    }
    public required string Project
    {
        get; init;
    }
    public required List<string> Arguments
    {
        get; init;
    }
    public string? MobileProjectId
    {
        get; init;
    }
    public DateTimeOffset? StartedAt
    {
        get; set;
    }
    public DateTimeOffset? FinishedAt
    {
        get; set;
    }
    public long? WorkingSetBytes
    {
        get; set;
    }
    public int? ThreadCount
    {
        get; set;
    }
    public string State { get; set; } = "queued";
    public DateTimeOffset SubmittedAt { get; init; } = DateTimeOffset.UtcNow;
    public int? Pid
    {
        get; set;
    }
    public long? StartedTicks
    {
        get; set;
    }
    public string? RunId
    {
        get; set;
    }
    public string Stage { get; set; } = "";
    public string Message { get; set; } = "";
    public double Progress
    {
        get; set;
    }
    public int? ExitCode
    {
        get; set;
    }

    public void Report(string line)
    {
        using var document = JsonDocument.Parse(line);
        var item = document.RootElement;
        if (item.TryGetProperty("runId", out var id))
        {
            RunId = id.GetString();
        }

        if (!item.TryGetProperty("payload", out var payload))
        {
            return;
        }

        if (payload.TryGetProperty("resources", out var resources) && resources.ValueKind == JsonValueKind.Object)
        {
            WorkingSetBytes = (long?)Number(resources, "workingSetBytes");
            if (resources.TryGetProperty("processor", out var processor) && processor.ValueKind == JsonValueKind.Object)
            {
                if (processor.TryGetProperty("threads", out var threads) && threads.ValueKind == JsonValueKind.Array)
                {
                    ThreadCount = threads.GetArrayLength();
                }
            }
        }

        var hasStage = payload.TryGetProperty("stage", out var stage) && stage.ValueKind == JsonValueKind.String;
        if (hasStage && Stage != stage.GetString())
        {
            Stage = stage.GetString()!;
            Progress = 0;
        }

        if (payload.TryGetProperty("message", out var message))
        {
            Message = message.GetString() ?? "";
        }

        if (Number(payload, "total") is > 0 and var total && Number(payload, "completed") is double done)
        {
            Progress = Math.Clamp(done / total, 0, 1);
        }
    }

    private double? Number(JsonElement payload, string key)
    {
        if (payload.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number)
        {
            return value.GetDouble();
        }

        return null;
    }
}
