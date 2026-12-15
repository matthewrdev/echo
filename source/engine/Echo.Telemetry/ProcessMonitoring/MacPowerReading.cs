using System.Runtime.InteropServices;
using Echo.Models;

namespace Echo.Telemetry;

[StructLayout(LayoutKind.Sequential)]
internal struct MacPowerReading
{
    public int source;
    public int battery;
    public int percent;
    public int current;
    public int adapterWatts;
    public int lowPower;
    public int thermal;
    public int speedLimit;
    public int schedulerLimit;
    public int availableCpus;
    public int totalCpus;

    public readonly PowerState ToState() => new(
        source switch
        {
            1 => "AC",
            2 => "Battery",
            3 => "UPS",
            _ => null
        },
        battery switch
        {
            1 => "Charging",
            2 => "Discharging",
            3 => "Full",
            4 => "Not charging",
            _ => null
        },
        percent is >= 0 and <= 100 ? percent : null,
        current == int.MinValue ? null : current,
        adapterWatts > 0 ? adapterWatts : null,
        lowPower < 0 ? null : lowPower != 0,
        thermal switch
        {
            0 => "Nominal",
            1 => "Fair",
            2 => "Serious",
            3 => "Critical",
            _ => null
        },
        speedLimit is >= 0 and <= 100 ? speedLimit : null,
        schedulerLimit is >= 0 and <= 100 ? schedulerLimit : null,
        availableCpus >= 0 ? availableCpus : null,
        totalCpus > 0 ? totalCpus : null);
}
