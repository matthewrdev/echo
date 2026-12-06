using Echo.Models;

namespace Echo.Geometry;

public sealed class DemElevationGrid
{
    private readonly float[] elevations;
    public int Columns
    {
        get;
    }
    public int Rows
    {
        get;
    }
    public double West
    {
        get;
    }
    public double North
    {
        get;
    }
    public double LongitudeStep
    {
        get;
    }
    public double LatitudeStep
    {
        get;
    }

    public DemElevationGrid(int columns, int rows, double west, double north, double longitudeStep, double latitudeStep, float[] elevations)
    {
        Columns = columns;
        Rows = rows;
        West = west;
        North = north;
        LongitudeStep = longitudeStep;
        LatitudeStep = latitudeStep;
        this.elevations = elevations;
    }

    public GeoPosition Position(int column, int row) => new()
    {
        Longitude = West + (column + .5) * LongitudeStep,
        Latitude = North - (row + .5) * LatitudeStep,
        Altitude = Elevation(column, row)
    };

    public double? Sample(double latitude, double longitude)
    {
        var column = (int)Math.Floor((longitude - West) / LongitudeStep);
        var row = (int)Math.Floor((North - latitude) / LatitudeStep);
        return Elevation(column, row);
    }

    public double? Elevation(int column, int row)
    {
        var outside = column < 0 || column >= Columns || row < 0 || row >= Rows;
        if (outside)
        {
            return null;
        }

        var value = elevations[row * Columns + column];
        return float.IsFinite(value) && value != -999999 ? value : null;
    }
}
