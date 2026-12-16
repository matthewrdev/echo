using Echo.Models;
using Echo.Projects;

namespace Echo.Handoff;

public sealed class HandoffOutputs : IHandoffOutputs
{
    private readonly IProjectStoreFactory stores;
    private readonly IHandoffTrackStore tracks;

    public HandoffOutputs(IProjectStoreFactory stores, IHandoffTrackStore tracks)
    {
        this.stores = stores;
        this.tracks = tracks;
    }

    public HandoffOutputCatalog Read(string project, string projectId)
    {
        var store = stores.Open(project);
        return Describe(store, store.Load(), projectId);
    }

    public HandoffOutputCatalog Apply(string project, string projectId, HandoffOutputChanges changes)
    {
        if (changes.ProjectId != projectId)
        {
            throw new EchoException("Pair with the linked project before syncing.", 6);
        }

        var invalidArrays = changes.Outputs is not { Length: <= 1000 } || changes.NewPolygons is not { Length: <= 1000 };
        if (invalidArrays)
        {
            throw new EchoException("Invalid shared project update.", 2);
        }

        var store = stores.Open(project);
        var saved = store.Edit(data =>
        {
            if (data.Id != projectId || data.Revision != changes.Revision)
            {
                throw new EchoException("The Mac project changed during sync. Retry to merge the changes.", 6);
            }

            if (changes.Settings != null)
            {
                changes.Settings.Validate();
                data.Settings = changes.Settings;
            }

            var catalog = data.Catalog;
            UpdateOutputs(catalog, changes.Outputs);
            AddPolygons(catalog, changes.NewPolygons);
            ProjectCatalogValidation.Validate(catalog, data.Images.Select(photo => photo.Id).ToHashSet());
            if (changes.ExpectedTrackVersion != null)
            {
                tracks.Replace(store, changes.ExpectedTrackVersion, changes.Track);
            }
        });
        return Describe(store, saved, projectId);
    }

    private HandoffOutputCatalog Describe(IProjectStore store, ProjectData data, string projectId)
    {
        if (data.Id != projectId)
        {
            throw new EchoException("The desktop project changed. Pair again.", 6);
        }

        var catalog = data.Catalog;
        var names = catalog.DemSources.ToDictionary(source => source.Id, source => source.Name);
        var sets = data.Images.SelectMany(photo => photo.Sets).Distinct().Order(StringComparer.Ordinal).ToArray();
        var track = tracks.Read(store);
        return new HandoffOutputCatalog(data.Id, data.Revision, data.Settings, catalog.Artifacts, catalog.GeoPolygons, names, sets,
            data.Images.Select(photo => photo.Id).ToArray(), track, tracks.Version(track));
    }

    private void AddPolygons(ProjectCatalog catalog, ProjectGeoPolygon[] polygons)
    {
        if (polygons.Length == 0)
        {
            return;
        }

        // A mobile crop belongs to its output. Keep existing implicit selections unchanged.
        foreach (var item in catalog.Artifacts.Where(item => item.GeoPolygonIds == null && item.GeoPolygonId == null))
        {
            item.GeoPolygonIds = catalog.GeoPolygons.Select(polygon => polygon.Id).ToList();
        }

        catalog.GeoPolygons.AddRange(polygons);
    }

    private void UpdateOutputs(ProjectCatalog catalog, ProjectArtifact[] outputs)
    {
        var seen = new HashSet<string>();
        foreach (var output in outputs)
        {
            if (output == null || !seen.Add(output.Id))
            {
                throw new EchoException("Invalid or duplicate shared output.", 2);
            }

            output.FilterInputImageIds = null;
            var index = catalog.Artifacts.FindIndex(item => item.Id == output.Id);
            if (index >= 0)
            {
                catalog.Artifacts[index] = output;
            }
            else
            {
                if (!Guid.TryParse(output.Id, out _))
                {
                    throw new EchoException("Invalid new output identifier.", 2);
                }

                catalog.Artifacts.Add(output);
            }
        }
    }
}
