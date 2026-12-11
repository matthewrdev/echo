namespace Echo.Handoff;

public interface IHandoffPhotos
{
    HandoffPhotoCatalog Catalog(string project, string projectId);
    byte[] Thumbnail(string project, string projectId, string imageId);
    string Original(string project, string projectId, string imageId);
}
