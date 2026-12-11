namespace Echo.Mobile;

public interface IMobilePhotoSubsetPlanner
{
    MobilePhotoSubsetResult Plan(MobilePhotoSubsetRequest request, CancellationToken cancellation);
}
