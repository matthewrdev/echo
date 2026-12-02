namespace Echo.Reconstruction;

internal static class RegistrationObservationKeys
{
    public static RegistrationObservationKey Create(string imageId, double[] pixel)
    {
        // Preserve Math.Round(value, 1), including signed zero, from the former
        // formatted-string key. Rounding value * 10 is not equivalent at ties.
        return new RegistrationObservationKey(imageId, Coordinate(pixel[0]), Coordinate(pixel[1]));
    }

    private static long Coordinate(double value)
    {
        var rounded = Math.Round(value, 1);
        return BitConverter.DoubleToInt64Bits(double.IsNaN(rounded) ? double.NaN : rounded);
    }
}
