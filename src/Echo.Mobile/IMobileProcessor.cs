namespace Echo.Mobile;

public interface IMobileProcessor
{
    MobilePreview Process(MobileAlignmentRequest request, Action<MobileJobStatus> progress, CancellationToken cancellation);
}
