namespace Echo.Models;

public static class BoundaryTrimModes
{
    public static bool UsesSubjectField(this BoundaryTrimMode mode) =>
        mode is BoundaryTrimMode.Subject or BoundaryTrimMode.Guide;
}
