using Echo.Models;

namespace Echo.Projects;

public interface IPhotoDeduplicator
{
    PhotoDeduplicationPlan Plan(IProjectStore store, PhotoTrimmingOptions? options = null);
    PhotoDeduplicationPlan Plan(IReadOnlyList<Photo> photos, PhotoTrimmingOptions? options = null, CancellationToken cancellation = default);
    void Restore(IProjectStore store, string imageId);
    void Apply(IProjectStore store, PhotoDeduplicationPlan plan);
}
