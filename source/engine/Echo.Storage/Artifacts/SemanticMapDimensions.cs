namespace Echo.Storage.Artifacts;

internal static class SemanticMapDimensions
{
    public static void Validate(int width, int height, int vegetation, int rock, int sky)
    {
        var validSize = width > 0 && height > 0;
        var matchingLayers = vegetation == rock && vegetation == sky;
        var validSamples = matchingLayers && (long)width * height == vegetation;
        if (!validSize || !validSamples)
        {
            throw new InvalidDataException("Invalid semantic map dimensions.");
        }
    }
}
