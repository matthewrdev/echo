namespace Echo.Pipeline.Texture;

public static class TextureJointSolveFingerprint
{
    public static void AddInputs(Dictionary<string, object?> inputs, bool enabled)
    {
        // Do not add a false field: old independent-layout inputs must hash identically.
        if (enabled)
        {
            inputs["textureJointSolve"] = true;
            inputs["textureJointSolveVersion"] = 1;
        }
    }

    public static string TextureVersion(bool enabled) => enabled
        ? "echo-0.1.0-charts25-joint-solve"
        : "echo-0.1.0-charts24-seam-stitching";

    public static string LayoutVersion(bool enabled) => enabled
        ? "echo-texture-layout-v13-joint-solve"
        : "echo-texture-layout-v12-seam-stitching";

    public static string TileVersion(bool enabled) => enabled
        ? "echo-tile-texture17-joint-solve"
        : "echo-tile-texture16-seam-stitching";
}
