namespace Echo.Models;

public sealed record PowerState(
    string? Source,
    string? BatteryState,
    int? BatteryPercent,
    int? BatteryCurrentMilliamps,
    int? AdapterWatts,
    bool? LowPowerMode,
    string? ThermalState,
    int? CpuSpeedLimitPercent,
    int? CpuSchedulerLimitPercent,
    int? AvailableProcessors,
    int? TotalProcessors)
{
    // A partial report can prove a limit, but cannot rule one out.
    public bool? CpuLimited
    {
        get
        {
            var reducedCapacity = AvailableProcessors < TotalProcessors;
            var reducedRate = CpuSpeedLimitPercent < 100 || CpuSchedulerLimitPercent < 100;
            if (reducedCapacity || reducedRate)
            {
                return true;
            }

            var hasCounts = AvailableProcessors.HasValue && TotalProcessors.HasValue;
            var hasRates = CpuSpeedLimitPercent.HasValue && CpuSchedulerLimitPercent.HasValue;
            return hasCounts && hasRates ? false : null;
        }
    }
}
