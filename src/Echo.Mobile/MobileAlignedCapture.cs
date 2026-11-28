using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileAlignedCapture
{
    public MobileAlignedCapture(ProjectData project, ReconstructionScene scene, MobilePreview preview)
    {
        Project = project;
        Scene = scene;
        Preview = preview;
    }

    public ProjectData Project
    {
        get;
    }
    public ReconstructionScene Scene
    {
        get;
    }
    public MobilePreview Preview
    {
        get;
    }
}
