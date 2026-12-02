using Echo.Cli;
using Echo.Imaging;
using Echo.Infrastructure;
using Echo.Models;
using Echo.Projects;
using SkiaSharp;

namespace Echo.Tests;

public sealed class ProjectCatalogTests
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;
    private readonly IJsonCodec json;
    private readonly IFileOperations files;
    private readonly IRasterImageService images;

    public ProjectCatalogTests(ICommandApplication application, IProjectStoreFactory stores, IJsonCodec json,
        IFileOperations files, IRasterImageService images)
    {
        this.application = application;
        this.stores = stores;
        this.json = json;
        this.files = files;
        this.images = images;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Legacy projects gain a default artefact without changing their snapshot format", LegacyDefault);
        tests.Run("Project catalogue round trips named artefacts, polygons, terrain and settings", RoundTrip);
        tests.Run("Invalid catalogue imports preserve the saved project", RejectInvalid);
        tests.Run("Named artefact runs freeze settings and share image checkpoints", ArtifactRun);
        tests.Run("Artefact input selections preserve shared assets and default to all", InputSelections);
        tests.Run("Default artefact input selections survive binary snapshots", DefaultSelectionsRoundTrip);
        tests.Run("Map crop polygons become reusable project areas without dropping saved regions", MapPolygons);
        tests.Run("Map crop imports preserve exclusions and replace the default artefact boundary", MapPolygonModes);
    }

    private void LegacyDefault()
    {
        InProject(store =>
        {
            var original = File.ReadAllBytes(store.PathFor("project.bin"));
            Check(BitConverter.ToUInt32(original) == 0x38525045, "Default catalogue should retain EPR8 compatibility");
            var loaded = store.Load();
            Check(loaded.Catalog.Artifacts.Single().Id == "default", "Old projects need a default artefact");
            using var stream = new MemoryStream();
            new ProjectSnapshotCodec().Write(stream, loaded);
            Check(original.SequenceEqual(stream.ToArray()), "Reading an old project must not change its serialized settings");
        });
    }

    private void RoundTrip()
    {
        InProject(store =>
        {
            var catalog = Catalog();
            store.Edit(project => project.Catalog = catalog);
            var saved = store.Load().Catalog;
            var artifact = saved.Artifacts.Single(item => item.Id == "cliff");
            Check(artifact.Name == "Cliff" && artifact.GeoPolygonId == "area", "Artefact identity and area round trip");
            Check(artifact.Settings!.TexturePackingDivisor == 4 && artifact.Settings.TextureSize == 1024,
                "All artefact processing settings round trip");
            Check(artifact.Metadata["owner"] == "survey" && saved.TerrainLayers[0].ElevationSource == "terrain.tif",
                "Metadata and terrain sources round trip");
            var snapshot = store.Load();
            snapshot.Settings = json.Clone(artifact.Settings);
            ProjectArtifactSelection.ApplyPolygon(snapshot, artifact);
            Check(snapshot.Settings.GpsPolygons!.Single().Mode == CropRegionMode.Include, "Artefact area becomes an include crop");
            Check((store.Load().Settings.GpsPolygons?.Count ?? 0) == 0, "Selecting an artefact cannot mutate saved project settings");
        });
    }

    private void RejectInvalid()
    {
        InProject(store =>
        {
            var original = File.ReadAllBytes(store.PathFor("project.bin"));
            var catalog = Catalog();
            catalog.Artifacts.RemoveAt(0);
            ImportRejected(catalog);
            catalog = Catalog();
            catalog.Artifacts[1].GeoPolygonId = "missing";
            ImportRejected(catalog);
            catalog = Catalog();
            catalog.Artifacts[1].Id = "default";
            ImportRejected(catalog);
            catalog = Catalog();
            catalog.Artifacts[1].ImageIds = ["missing"];
            ImportRejected(catalog);
            catalog = Catalog();
            catalog.Artifacts[1].GeoPolygonIds = ["missing"];
            ImportRejected(catalog);
            catalog = Catalog();
            catalog.Artifacts[1].GeoPolygonIds = ["area", "area"];
            ImportRejected(catalog);
            Check(original.SequenceEqual(File.ReadAllBytes(store.PathFor("project.bin"))), "Rejected imports must be atomic");

            void ImportRejected(ProjectCatalog value)
            {
                var path = store.PathFor("invalid.json");
                files.AtomicJson(path, value);
                Check(application.Run(["--project", store.Root, "project-catalog", "import", path]) == 2,
                    "Invalid catalogue should fail validation");
            }
        });
    }

    private void InputSelections()
    {
        var project = new ProjectData
        {
            Catalog = Catalog(),
            Images =
            [
                new() { Id = "a" }, new() { Id = "b" }, new() { Id = "disabled", Enabled = false }
            ]
        };
        var second = json.Clone(project.Catalog.GeoPolygons[0]);
        second.Id = "second";
        project.Catalog.GeoPolygons.Add(second);
        var artifact = project.Catalog.Artifacts[0];
        var all = json.Clone(project);
        ProjectArtifactSelection.ApplyImages(all, artifact);
        ProjectArtifactSelection.ApplyPolygon(all, artifact);
        Check(all.Images.Count(photo => photo.Enabled) == 2, "Unspecified images include all enabled images");
        Check(all.Settings.GpsPolygons!.Count == 2, "Unspecified polygons include all named areas");
        artifact.ImageIds = ["a", "disabled"];
        artifact.GeoPolygonIds = ["area", "second"];
        var selected = json.Clone(project);
        ProjectArtifactSelection.ApplyImages(selected, artifact);
        ProjectArtifactSelection.ApplyPolygon(selected, artifact);
        Check(selected.Images.Single(photo => photo.Enabled).Id == "a", "Selected images cannot enable globally disabled photos");
        Check(selected.Images.Count == 3 && project.Images.Count(photo => photo.Enabled) == 2,
            "Selection keeps shared assets intact and only disables unselected run inputs");
        Check(selected.Settings.GpsPolygons!.Count == 2, "Multiple chosen polygons become include crops");
        artifact.GeoPolygonIds = ["second"];
        ProjectArtifactSelection.ApplyPolygon(selected, artifact);
        Check(selected.Settings.GpsPolygons!.Single().Id == "second", "Unselected areas are not applied");
        artifact.ImageIds = [];
        artifact.GeoPolygonIds = [];
        ProjectArtifactSelection.ApplyImages(selected, artifact);
        ProjectArtifactSelection.ApplyPolygon(selected, artifact);
        Check(!selected.Images.Any(photo => photo.Enabled), "Explicitly empty images do not mean all images");
        Check(selected.Settings.GpsPolygons!.Count == 0, "Explicitly empty polygons remove named boundaries");
    }

    private void DefaultSelectionsRoundTrip()
    {
        InProject(store =>
        {
            store.Edit(project =>
            {
                project.Images = [new Photo { Id = "a" }];
                project.Catalog.Artifacts[0].ImageIds = ["a"];
                project.Catalog.Artifacts[0].GeoPolygonIds = [];
            });
            var saved = store.Load().Catalog.Artifacts[0];
            Check(saved.ImageIds!.SequenceEqual(["a"]), "Default artefact image selection survives the binary snapshot");
            Check(saved.GeoPolygonIds is { Count: 0 }, "Empty polygon selection remains distinct from unspecified");
        });
    }

    private void MapPolygons()
    {
        InProject(store =>
        {
            var area = Catalog().GeoPolygons[0];
            var polygons = new List<GpsPolygon>
            {
                new() { Id = area.Id, Mode = CropRegionMode.Include, Vertices = area.Vertices }
            };
            var path = store.PathFor("polygons.json");
            files.AtomicJson(path, polygons);
            Check(application.Run(["--project", store.Root, "gps-polygons", "import", path]) == 0, "Map polygon saves");
            Check(store.Load().Catalog.GeoPolygons.Single().Id == area.Id, "Map area is available to artefacts");
            files.AtomicJson(path, new List<GpsPolygon>());
            Check(application.Run(["--project", store.Root, "gps-polygons", "import", path]) == 0, "Global crop can be cleared");
            Check(store.Load().Catalog.GeoPolygons.Single().Id == area.Id, "Clearing the global crop keeps the reusable area");
            var cleared = store.Load();
            ProjectArtifactSelection.ApplyPolygon(cleared, ProjectArtifactSelection.Resolve(cleared, null));
            Check(cleared.Settings.GpsPolygons is { Count: 0 }, "Clearing the global crop also clears the default artefact boundary");
        });
    }

    private void MapPolygonModes()
    {
        InProject(store =>
        {
            var catalog = Catalog();
            store.Edit(project => project.Catalog = catalog);
            var area = catalog.GeoPolygons[0];
            var include = new GpsPolygon { Id = "new-area", Mode = CropRegionMode.Include, Vertices = area.Vertices };
            var exclude = new GpsPolygon { Id = "cutout", Mode = CropRegionMode.Exclude, Vertices = area.Vertices };
            var path = store.PathFor("polygons.json");
            files.AtomicJson(path, new List<GpsPolygon> { include, exclude });
            Check(application.Run(["--project", store.Root, "gps-polygons", "import", path]) == 0,
                "Mixed map crops import successfully");
            var saved = store.Load();
            Check(saved.Catalog.GeoPolygons.Select(polygon => polygon.Id).SequenceEqual(["area", "new-area"]),
                "Only include polygons become reusable artefact boundaries");
            Check(saved.Catalog.Artifacts.Single(artifact => artifact.Id == "cliff").GeoPolygonId == "area",
                "Importing a global crop preserves named artefact selections");
            ProjectArtifactSelection.ApplyPolygon(saved, ProjectArtifactSelection.Resolve(saved, null));
            Check(saved.Settings.GpsPolygons!.Single(polygon => polygon.Id == "cutout").Mode == CropRegionMode.Exclude,
                "An imported exclusion remains an exclusion in the effective default inputs");
            Check(saved.Settings.GpsPolygons!.Where(polygon => polygon.Mode == CropRegionMode.Include)
                .Select(polygon => polygon.Id).SequenceEqual(["new-area"]),
                "A global crop selects only imported areas, not unrelated catalogue boundaries");

            files.AtomicJson(path, new List<GpsPolygon> { exclude });
            Check(application.Run(["--project", store.Root, "gps-polygons", "import", path]) == 0,
                "Exclusion-only map crops import successfully");
            saved = store.Load();
            ProjectArtifactSelection.ApplyPolygon(saved, ProjectArtifactSelection.Resolve(saved, null));
            Check(saved.Settings.GpsPolygons!.Single().Mode == CropRegionMode.Exclude,
                "Exclusion-only imports do not activate retained catalogue boundaries");

            files.AtomicJson(path, new List<GpsPolygon>());
            Check(application.Run(["--project", store.Root, "gps-polygons", "import", path]) == 0, "Map crops clear");
            files.AtomicJson(path, new List<GpsPolygon> { include });
            Check(application.Run(["--project", store.Root, "gps-polygons", "import", path]) == 0, "A crop can be reimported after clearing");
            saved = store.Load();
            ProjectArtifactSelection.ApplyPolygon(saved, ProjectArtifactSelection.Resolve(saved, null));
            Check(saved.Settings.GpsPolygons!.Single().Id == "new-area", "Reimported boundaries become effective after clearing");
            Check(saved.Catalog.GeoPolygons.Count == 2, "Replacing map crops retains reusable catalogue boundaries");
        });
    }

    private void ArtifactRun()
    {
        InProject(store =>
        {
            var photos = new List<Photo>();
            for (var index = 0; index < 3; index++)
            {
                using var bitmap = new SKBitmap(64, 64);
                bitmap.Erase(new SKColor(80, 100, 120));
                var source = $"sources/{index}.png";
                images.Save(bitmap, store.PathFor(source), SKEncodedImageFormat.Png);
                photos.Add(new Photo
                {
                    Id = index.ToString(),
                    Name = source,
                    Source = source,
                    SourceHash = files.HashFile(store.PathFor(source)),
                    Width = 64,
                    Height = 64,
                    FocalPixels = 64,
                    Sets = ["shared", "capture-" + index]
                });
            }

            store.Edit(project =>
            {
                project.Images = photos;
                project.Settings.FeatureWidth = 64;
                project.Settings.FeatureLimit = 32;
                project.Settings.DetectLines = false;
                project.Settings.ComputeBackend = ComputeBackend.Cpu;
                var settings = json.Clone(project.Settings);
                settings.TextureSize = 1024;
                project.Catalog.Artifacts.Add(new ProjectArtifact { Id = "small", Name = "Small output", Settings = settings });
            });
            var original = File.ReadAllBytes(store.PathFor("project.bin"));
            Check(application.Run(["--project", store.Root, "run", "start", "--target", "features", "--artifact", "small", "--events", "none"]) == 0,
                "Named artefact starts successfully");
            var small = store.GetRun();
            Check(small.Snapshot.Catalog.ActiveArtifactId == "small" && small.Snapshot.Settings.TextureSize == 1024,
                "Run freezes artefact identity and settings");
            Check(small.Snapshot.Images.Count == 3 && small.Snapshot.Images.All(photo => photo.Sets.Contains("shared")),
                "All image sets contribute to an artefact");
            Check(application.Run(["--project", store.Root, "run", "start", "--target", "features", "--events", "none"]) == 0,
                "Default artefact starts successfully");
            var normal = store.GetRun();
            Check(normal.Snapshot.Settings.TextureSize == 8192 && normal.Snapshot.Catalog.ActiveArtifactId == "default",
                "Default artefact inherits saved project settings");
            Check(normal.Artifacts["features"] == small.Artifacts["features"], "Artefacts reuse identical image feature work");
            Check(original.SequenceEqual(File.ReadAllBytes(store.PathFor("project.bin"))), "Artefact runs never modify the project catalogue");
            store.Edit(project => project.Catalog.Artifacts.Single(item => item.Id == "small").ImageIds = ["0", "1"]);
            Check(application.Run(["--project", store.Root, "run", "start", "--target", "features", "--artifact", "small", "--events", "none"]) == 0,
                "An artefact can process a subset of shared images");
            var subset = store.GetRun();
            Check(subset.Snapshot.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).SequenceEqual(["0", "1"]),
                "The saved run freezes only the selected enabled image inputs");
            Check(subset.Artifacts["features"] != normal.Artifacts["features"], "A different image selection changes the stage fingerprint");
            Check(store.Load().Images.All(photo => photo.Enabled), "Artefact selection cannot disable shared project images");
            Check(application.Run(["--project", store.Root, "run", "start", "--artifact", "missing"]) == 2,
                "Unknown artefacts are rejected");
        });
    }

    private ProjectCatalog Catalog() => new()
    {
        Artifacts =
        [
            new() { Id = "default", Name = "Default" },
            new()
            {
                Id = "cliff", Name = "Cliff", GeoPolygonId = "area",
                Settings = new Settings { TexturePackingDivisor = 4, TextureSize = 1024 },
                Metadata = new() { ["owner"] = "survey" }
            }
        ],
        GeoPolygons =
        [
            new()
            {
                Id = "area", Name = "Cliff boundary",
                Vertices = [new(-33, 151), new(-33, 151.001), new(-33.001, 151)]
            }
        ],
        TerrainLayers = [new() { Id = "dem", Name = "Survey terrain", ElevationSource = "terrain.tif" }]
    };

    private void InProject(Action<IProjectStore> action)
    {
        var directory = Directory.CreateTempSubdirectory("echo-catalog-");
        try
        {
            var store = stores.Open(directory.FullName);
            store.Init("Catalogue tests");
            action(store);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
