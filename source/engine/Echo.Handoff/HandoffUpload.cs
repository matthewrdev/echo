using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffUpload
{
    public HandoffUpload(VerifiedPhotoImport photo)
    {
        Photo = photo;
    }

    public VerifiedPhotoImport Photo
    {
        get;
    }

    public TaskCompletionSource<HandoffReceipt> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
