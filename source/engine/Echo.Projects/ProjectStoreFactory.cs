using Echo.Infrastructure;

namespace Echo.Projects;

public sealed class ProjectStoreFactory : IProjectStoreFactory
{
    private readonly IProjectLocationResolver locations;
    private readonly IFileOperations fileOperations;
    private readonly IJsonCodec jsonCodec;
    private readonly IPhotoImportPreparer preparer;

    public ProjectStoreFactory(IProjectLocationResolver locations, IFileOperations fileOperations,
        IJsonCodec jsonCodec,
        IPhotoImportPreparer preparer)
    {
        this.locations = locations;
        this.fileOperations = fileOperations;
        this.jsonCodec = jsonCodec;
        this.preparer = preparer;
    }

    public IProjectStore Open(string root)
    {
        return new ProjectStore(locations.Resolve(root), fileOperations, jsonCodec, preparer);
    }
}
