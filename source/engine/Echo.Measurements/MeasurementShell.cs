using Echo.Geometry;

namespace Echo.Measurements;

internal struct MeasurementShell
{
    private CompensatedSum volume;
    public V3 Origin
    {
        get; set;
    }
    public double Volume => volume.Value;

    public void Add(double value) => volume.Add(value);
}
