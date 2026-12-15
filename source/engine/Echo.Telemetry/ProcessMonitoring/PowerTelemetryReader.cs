using Echo.Models;

namespace Echo.Telemetry;

public sealed class PowerTelemetryReader : IPowerTelemetryReader
{
    public PowerState? Read()
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(13, 3))
        {
            return null;
        }

        try
        {
            MacProcessNative.ReadPower(out var reading);
            return reading.ToState();
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // A missing native telemetry library must never interrupt reconstruction.
            return null;
        }
    }
}
