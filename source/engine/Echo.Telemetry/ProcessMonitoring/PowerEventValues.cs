using Echo.Models;

namespace Echo.Telemetry;

public static class PowerEventValues
{
    public static Dictionary<string, object?> Encode(PowerState value) => new()
    {
        ["source"] = value.Source,
        ["batteryState"] = value.BatteryState,
        ["batteryPercent"] = value.BatteryPercent,
        ["batteryCurrentMilliamps"] = value.BatteryCurrentMilliamps,
        ["adapterWatts"] = value.AdapterWatts,
        ["lowPowerMode"] = value.LowPowerMode,
        ["thermalState"] = value.ThermalState,
        ["cpuSpeedLimitPercent"] = value.CpuSpeedLimitPercent,
        ["cpuSchedulerLimitPercent"] = value.CpuSchedulerLimitPercent,
        ["availableProcessors"] = value.AvailableProcessors,
        ["totalProcessors"] = value.TotalProcessors
    };

    internal static PowerState Decode(IReadOnlyDictionary<string, object?> values)
    {
        int? Number(string key) => values.GetValueOrDefault(key) switch
        {
            long n when n is >= int.MinValue and <= int.MaxValue => (int)n,
            int n => n,
            _ => null
        };

        return new PowerState(values.GetValueOrDefault("source") as string,
            values.GetValueOrDefault("batteryState") as string, Number("batteryPercent"),
            Number("batteryCurrentMilliamps"), Number("adapterWatts"), values.GetValueOrDefault("lowPowerMode") as bool?,
            values.GetValueOrDefault("thermalState") as string, Number("cpuSpeedLimitPercent"),
            Number("cpuSchedulerLimitPercent"), Number("availableProcessors"), Number("totalProcessors"));
    }
}
