namespace Echo.Models;

public static class ProjectSettingsDefaults
{
    // Older settings files without a trimming field must still decode as Off.
    public static Settings Create()
    {
        return new Settings { MeshBoundaryTrim = BoundaryTrimMode.Guide };
    }
}
