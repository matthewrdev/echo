using Echo.Meshing;
using Echo.Models;
using Echo.Projects;

namespace Echo.Texturing.Rasterization;

public interface ILensFlareEstimator
{
    Dictionary<string, LensFlareField> Estimate(IProjectPaths store, Surface mesh,
        IReadOnlyDictionary<string, RestorationPhoto> photos, IMeshRaycaster rays, CancellationToken cancellation);
}
