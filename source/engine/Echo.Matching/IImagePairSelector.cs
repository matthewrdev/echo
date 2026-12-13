using Echo.Models;

namespace Echo.Matching;

public interface IImagePairSelector
{
    IReadOnlyList<PhotoLink> Select(ProjectData project, IReadOnlyList<Photo> images, IReadOnlyDictionary<string, string> featureUnits);
}
