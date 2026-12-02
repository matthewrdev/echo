namespace Echo.Measurements;

internal struct CompensatedSum
{
    private double correction;
    public double Value
    {
        get; private set;
    }

    public void Add(double value)
    {
        var adjusted = value - correction;
        var total = Value + adjusted;
        correction = (total - Value) - adjusted;
        Value = total;
    }
}
