using Echo.Models;

namespace Echo.Telemetry;

public interface IPowerTelemetryReader
{
    PowerState? Read();
}
