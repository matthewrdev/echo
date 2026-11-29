namespace Echo.Pipeline.Exporting;

public sealed record TerrainBounds(double West, double South, double East, double North)
{
    public bool IsValid
    {
        get
        {
            var finiteLongitude = double.IsFinite(West) && double.IsFinite(East);
            var finiteLatitude = double.IsFinite(South) && double.IsFinite(North);
            var longitudeRange = West >= -180 && East <= 180;
            var latitudeRange = South > -85 && North < 85;
            var longitudeSpan = East > West && East - West < .5;
            var latitudeSpan = North > South && North - South < .5;
            var validLongitude = finiteLongitude && longitudeRange && longitudeSpan;
            var validLatitude = finiteLatitude && latitudeRange && latitudeSpan;
            return validLongitude && validLatitude;
        }
    }
}
