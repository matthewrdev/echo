using Echo.Models;
using System.Text.Json.Serialization;

namespace Echo.Mobile;

public sealed record MobileJobStatus(string State, string Message, long Completed = 0, long Total = 0, string Stage = "", string Unit = "items")
{
    [JsonIgnore]
    public OperationProgress? Operation
    {
        get; init;
    }

    public MobileJobStatus(string stage, OperationProgress update)
        : this("running", update.Message, update.Completed ?? 0, update.Total ?? 0, stage, update.Unit)
    {
        Operation = update;
    }
}
