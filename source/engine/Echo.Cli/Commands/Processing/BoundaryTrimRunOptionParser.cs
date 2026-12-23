using Echo.Models;

namespace Echo.Cli.Commands.Processing;

public static class BoundaryTrimRunOptionParser
{
    public static BoundaryTrimMode? Parse(Arguments args)
    {
        return args.Get("boundary-trim", null)?.ToLowerInvariant() switch
        {
            null => null,
            "off" => BoundaryTrimMode.Off,
            "conservative" or "balanced" => BoundaryTrimMode.Balanced,
            "aggressive" => BoundaryTrimMode.Aggressive,
            "subject" => BoundaryTrimMode.Subject,
            "subject-and-surroundings" or "guide" => BoundaryTrimMode.Guide,
            _ => throw new EchoException("--boundary-trim expects off, conservative, aggressive, subject or subject-and-surroundings.", 2)
        };
    }
}
