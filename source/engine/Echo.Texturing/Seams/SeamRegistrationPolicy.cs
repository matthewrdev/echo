using Echo.Models;
using Echo.Storage.Resources;

namespace Echo.Texturing.Seams;

public static class SeamRegistrationPolicy
{
    public static bool Enabled(Settings settings, WorkBuffers? work)
    {
        // Use the stable stage plan for both fingerprinting and execution.
        // At most three distinct photographic corners per triangle, with
        // a 17x17 patch, two projected axes, solver vectors and lookup tables.
        var model = settings.ProcessingKind == ProcessingKind.Model && settings.TextureSize >= 2048;
        var budget = work?.Resources?.Plan.WorkingBytes ?? long.MaxValue;
        return model && 2048L * settings.FaceLimit <= budget;
    }
}
