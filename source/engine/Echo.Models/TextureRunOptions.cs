namespace Echo.Models;

public sealed class TextureRunOptions
{
    public int? PackingDivisor
    {
        get; init;
    }
    public bool? ReuseIslands
    {
        get; init;
    }
    public int? ReuseColourTolerance
    {
        get; init;
    }
    public int? ReuseVariationTolerance
    {
        get; init;
    }
    public bool? CorrectLensFlare
    {
        get; init;
    }

    public double? ColourStrength
    {
        get; init;
    }
    public int? SeamWidth
    {
        get; init;
    }

    public void Apply(Settings settings)
    {
        if (PackingDivisor.HasValue)
        {
            settings.TexturePackingDivisor = PackingDivisor.Value;
        }

        if (ReuseIslands.HasValue)
        {
            settings.TextureReuseIslands = ReuseIslands.Value;
        }

        if (ReuseColourTolerance.HasValue)
        {
            settings.TextureReuseColourTolerance = ReuseColourTolerance.Value;
        }

        if (ReuseVariationTolerance.HasValue)
        {
            settings.TextureReuseVariationTolerance = ReuseVariationTolerance.Value;
        }

        if (CorrectLensFlare.HasValue)
        {
            settings.TextureCorrectLensFlare = CorrectLensFlare.Value;
        }

        if (ColourStrength.HasValue)
        {
            settings.TextureColourEnhancement = ColourStrength.Value;
        }

        if (SeamWidth.HasValue)
        {
            settings.TextureSeamBlendPixels = SeamWidth.Value;
        }
    }
}
