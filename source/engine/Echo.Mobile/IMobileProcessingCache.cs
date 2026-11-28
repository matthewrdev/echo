using Echo.Models;

namespace Echo.Mobile;

public interface IMobileProcessingCache
{
    string FeatureKey(MobileAlignmentRequest request, MobilePhotoInput photo);
    T? Read<T>(MobileAlignmentRequest request, string key) where T : class;
    void Write<T>(MobileAlignmentRequest request, string key, T value, CancellationToken cancellation) where T : class;
    MobileAlignmentCheckpoint? ReadAlignment(MobileAlignmentRequest request);
    void SaveAlignment(MobileAlignmentRequest request, MobileAlignmentCheckpoint checkpoint,
        ReconstructionScene scene, CancellationToken cancellation);
}
