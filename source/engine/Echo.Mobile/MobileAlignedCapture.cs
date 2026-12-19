using Echo.Models;

namespace Echo.Mobile;

public sealed class MobileAlignedCapture
{
    public MobileAlignedCapture(ProjectData project, MobileAlignmentResult alignment, MobilePreview preview)
    {
        Project = project;
        Scene = alignment.Scene;
        Checkpoint = alignment.Checkpoint;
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
    public MobileAlignmentCheckpoint Checkpoint
    {
        get;
    }
    public MobilePreview Preview
    {
        get;
    }
}
