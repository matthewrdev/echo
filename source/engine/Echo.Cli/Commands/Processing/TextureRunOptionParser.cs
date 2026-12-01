using System.Globalization;
using Echo.Models;

namespace Echo.Cli.Commands.Processing;

public static class TextureRunOptionParser
{
    public static TextureRunOptions? Parse(Arguments args)
    {
        var packing = args.Get("packing-ratio", null);
        var colour = args.Get("colour-tuning", null);
        var seams = args.Get("edge-softening", null);
        var flare = args.Get("lens-flare-correction", null);
        var reuse = args.Get("reuse-islands", null);
        var match = args.Get("reuse-colour-tolerance", null);
        var variation = args.Get("reuse-variation-tolerance", null);
        var noReuseOverrides = reuse == null && match == null && variation == null;
        var noFinishingOverrides = colour == null && seams == null && flare == null;
        var noOverrides = noFinishingOverrides && noReuseOverrides && packing == null;
        if (noOverrides)
        {
            return null;
        }

        return new TextureRunOptions
        {
            PackingDivisor = packing == null ? null : Packing(packing),
            ReuseIslands = reuse == null ? null : Reuse(reuse),
            ReuseColourTolerance = match == null ? null : Tolerance(match, "reuse-colour-tolerance", 32),
            ReuseVariationTolerance = variation == null ? null : Tolerance(variation, "reuse-variation-tolerance", 64),
            CorrectLensFlare = flare == null ? null : Flare(flare),
            ColourStrength = colour == null ? null : Colour(colour),
            SeamWidth = seams == null ? null : Seams(seams)
        };
    }

    private static int Packing(string value) => value.ToLowerInvariant() switch
    {
        "auto" => 0,
        "1:1" => 1,
        "1:2" => 2,
        "1:4" => 4,
        _ => throw new EchoException("--packing-ratio expects auto, 1:1, 1:2 or 1:4.", 2)
    };

    private static bool Reuse(string value) => value.ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => throw new EchoException("--reuse-islands expects on or off.", 2)
    };

    private static int Tolerance(string value, string option, int maximum)
    {
        var parsed = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tolerance);
        var valid = parsed && tolerance >= 0 && tolerance <= maximum;
        return valid ? tolerance : throw new EchoException($"--{option} expects an integer from 0 to {maximum}.", 2);
    }

    private static bool Flare(string value) => value.ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => throw new EchoException("--lens-flare-correction expects on or off.", 2)
    };

    private static double Colour(string value)
    {
        if (value.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            return .5;
        }

        if (value.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var parsed = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var strength);
        var valid = parsed && double.IsFinite(strength) && strength is >= 0 and <= 1;
        return valid ? strength : throw new EchoException("--colour-tuning expects on, off, or a strength from 0 to 1.", 2);
    }

    private static int Seams(string value)
    {
        if (value.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (value.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var parsed = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width);
        return parsed && width is >= 0 and <= 16 ? width
            : throw new EchoException("--edge-softening expects on, off, or an atlas strip width from 0 to 16 pixels.", 2);
    }
}
