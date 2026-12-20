using Echo.Geometry;
using Echo.Models;
using Echo.Pipeline.Alignment;
using Echo.Pipeline.Filtering;
using Echo.Projects;

namespace Echo.Tests;

public sealed class ArtifactInputFilterTests
{
    private readonly IArtifactInputFilter filters;

    public ArtifactInputFilterTests(IArtifactInputFilter filters)
    {
        this.filters = filters;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Output clipping and camera filters share polygons independently", Clipping);
        tests.Run("Terrain footprints reject disjoint views and retain explicit or unknown links", SharedTerrain);
        tests.Run("Sparse neighbourhoods count distinct landmarks and preserve supported observations", SparseSupport);
        tests.Run("Camera-location and frustum polygon filters distinguish looking toward an area from being inside it", GeographicModes);
        tests.Run("DEM visibility rejects a ridge but retains clear, unknown and mismatched-datum views", Visibility);
        tests.Run("Image-set filters combine, preserve disabled photos and include future members", ImageSets);
        tests.Run("Area exclusions apply only to selected sets and preserve unknown GPS", Exclusions);
        tests.Run("DEM sources and default artefact filters survive binary snapshots", RoundTrip);
        tests.Run("DEM raster sources drive actual artefact image selection", RasterSelection);
        tests.Run("Filter validation rejects missing sources and invalid modes", Validation);
    }

    private void Clipping()
    {
        var project = new ProjectData { Images = [Camera()] };
        project.Catalog.GeoPolygons.Add(Area());
        var artifact = project.Catalog.Artifacts[0];
        artifact.UsesClipFilters = true;
        var clip = new ProjectArtifactFilter { Kind = "clip", PolygonMode = "include", PolygonIds = ["area"] };
        artifact.Filters.Add(clip);
        ProjectCatalogValidation.Validate(project.Catalog);
        ProjectArtifactSelection.ApplyPolygon(project, artifact);
        filters.Apply(project, artifact, "", default);
        Check(project.Images[0].Enabled && artifact.FilterInputImageIds == null, "Clipping keeps outside cameras");
        Check(project.Settings.GpsPolygons is [{ Mode: CropRegionMode.Include }], "Include crop resolved");
        var cutout = new ProjectArtifactFilter { Kind = "clip", PolygonMode = "exclude", PolygonIds = ["area"] };
        artifact.Filters.Add(cutout);
        Reject(project.Catalog);
        artifact.Filters.Remove(cutout);
        clip.PolygonMode = "exclude";
        ProjectArtifactSelection.ApplyPolygon(project, artifact);
        Check(project.Settings.GpsPolygons is [{ Mode: CropRegionMode.Exclude }], "Cutout resolved");
        clip.Enabled = false;
        artifact.Filters.Add(new ProjectArtifactFilter { PolygonMode = "cameraLocation", PolygonIds = ["area"] });
        ProjectArtifactSelection.ApplyPolygon(project, artifact);
        filters.Apply(project, artifact, "", default);
        Check(!project.Images[0].Enabled && project.Settings.GpsPolygons!.Count == 0, "Only camera selection applies");
        clip.PolygonMode = "cameraLocation";
        Reject(project.Catalog);
        artifact.Filters.Remove(clip);
        ProjectArtifactSelection.ApplyPolygon(project, artifact);
        Check(project.Settings.GpsPolygons!.Count == 0, "Removing the last clip does not restore implicit crops");
    }

    private void SharedTerrain()
    {
        var area = new TerrainFootprint();
        area.Visible.Add("a", [3, 0]);
        area.Visible.Add("b", [4, 1]);
        var pair = new PhotoLink { A = "a", B = "b" };
        Check(!area.Allows(pair), "Separate parts of a polygon do not establish overlap");
        pair.Reasons.Add("tie");
        Check(area.Allows(pair), "An explicit tie wins");
        pair.Reasons.Clear();
        area.Visible["b"] = [2, 1];
        Check(area.Allows(pair), "Shared terrain retained");
        area.Visible.Remove("b");
        Check(area.Allows(pair), "Unknown visibility is inconclusive");
    }

    private void SparseSupport()
    {
        var scene = new ReconstructionScene
        {
            Bundle = new BundleReport(),
            Cameras = [new CameraPose { ImageId = "a" }, new CameraPose { ImageId = "b", Centre = [2, 0, 0] }]
        };
        for (var index = 0; index < 120; index++)
        {
            scene.Points.Add(new CloudPoint { Position = [index % 12 * .1, index / 12 * .1, 10], ImageA = "a", ImageB = "b" });
        }

        for (var index = 0; index < 12; index++)
        {
            scene.Points.Add(new CloudPoint { Position = [8, 0, 10], ImageA = "a", ImageB = "b" });
        }

        scene.Points.Add(new CloudPoint { Position = [.01, .01, 10], ImageA = "a", ImageB = "a" });
        Check(SparsePointFilter.Apply(scene, default) == 13, "Isolated duplicates and coincident rays rejected");
        Check(scene.Points.Count == 120, "Supported surface retained");
    }

    private void GeographicModes()
    {
        var photo = Camera();
        var polygon = Area();
        Check(!ArtifactGeographicFilter.Includes(photo, [polygon], "cameraLocation", 2000), "Camera is outside focal area");
        Check(ArtifactGeographicFilter.Includes(photo, [polygon], "frustumIntersection", 2000), "North-facing camera sees the focal prism");
        photo.Attitude!.Yaw = 180;
        Check(!ArtifactGeographicFilter.Includes(photo, [polygon], "frustumIntersection", 2000), "South-facing camera points away");
        photo.Attitude = null;
        Check(ArtifactGeographicFilter.Includes(photo, [polygon], "frustumIntersection", 2000), "Missing pose is retained");
        photo.Gps = null;
        Check(ArtifactGeographicFilter.Includes(photo, [polygon], "cameraLocation", 2000), "Missing GPS is retained");
    }

    private void Visibility()
    {
        var heights = new float[100];
        var grid = new DemElevationGrid(10, 10, -.005, .01, .001, .001, heights);
        var photo = Camera();
        var source = new ProjectDemSource { VerticalDatum = "EGM96" };
        var filter = new ProjectArtifactFilter { Kind = "dem", RangeMetres = 2000, ClearanceMetres = 5 };
        var target = new GeoPosition { Latitude = .0085, Longitude = .0005, Altitude = 0 };
        Check(DemVisibilityFilter.Includes(photo, grid, [target], source, filter), "Clear line of sight stays enabled");
        for (var column = 0; column < 10; column++)
        {
            heights[5 * 10 + column] = 200;
        }

        Check(!DemVisibilityFilter.Includes(photo, grid, [target], source, filter), "Ridge blocks all targets in view");
        var nearby = new GeoPosition { Latitude = .0025, Longitude = .0005, Altitude = 0 };
        Check(DemVisibilityFilter.Includes(photo, grid, [target, nearby], source, filter), "One visible focal target retains a photo");
        photo.Gps!.AltitudeDatum = "unknown";
        Check(DemVisibilityFilter.Includes(photo, grid, [target], source, filter), "Unknown vertical datum is retained");
        filter.CameraHeightOffsetMetres = 0;
        Check(!DemVisibilityFilter.Includes(photo, grid, [target], source, filter), "Explicit known conversion permits visibility testing");
        heights[7 * 10 + 5] = -999999;
        Check(DemVisibilityFilter.Includes(photo, grid, [target], source, filter), "NoData along sight line is inconclusive");
        Check(DemVisibilityFilter.Includes(photo, grid, [], source, filter), "No target samples is inconclusive");
        target.Altitude = null;
        Check(DemVisibilityFilter.Includes(photo, grid, [target], source, filter), "Missing focal elevation is retained");
    }

    private void ImageSets()
    {
        var project = new ProjectData
        {
            Images = [
                new Photo { Id = "both", Sets = ["north", "survey"] },
                new Photo { Id = "north", Sets = ["north"] },
                new Photo { Id = "off", Sets = ["north", "survey"], Enabled = false }
            ]
        };
        var artifact = project.Catalog.Artifacts[0];
        artifact.Filters = [
            new ProjectArtifactFilter { Kind = "imageSet", ImageSets = ["north"] },
            new ProjectArtifactFilter { Kind = "imageSet", ImageSets = ["survey"] },
            new ProjectArtifactFilter { Kind = "imageSet", ImageSets = ["ignored"], Enabled = false }
        ];
        var counts = new List<int>();
        filters.Apply(project, artifact, Path.GetTempPath(), default, (id, count) => counts.Add(count));
        Check(counts.SequenceEqual([2, 1]), "Preview reports remaining inputs after each enabled filter");
        Check(project.Images.Where(photo => photo.Enabled).Select(photo => photo.Id).SequenceEqual(["both"]), "Filters intersect and preserve disabled input");
        Check(artifact.FilterInputImageIds!.SequenceEqual(["both", "north"]), "Run saves original enabled inputs for status comparison");
        project.Images.Add(new Photo { Id = "future", Sets = ["north", "survey"] });
        filters.Apply(project, artifact, Path.GetTempPath(), default);
        Check(project.Images[^1].Enabled, "New set membership is evaluated dynamically");
    }

    private void Exclusions()
    {
        var inside = new GeoPosition { Latitude = .0085, Longitude = .0005 };
        var project = new ProjectData
        {
            Images = [
                new Photo { Id = "inside", Gps = inside, Sets = ["survey", "flight"] },
                new Photo { Id = "ground", Gps = inside, Sets = ["ground"] },
                new Photo { Id = "unknown", Sets = ["flight"] },
                new Photo { Id = "near", Gps = new GeoPosition { Latitude = .00797, Longitude = .0005 }, Sets = ["other"] },
                new Photo { Id = "outside", Gps = new GeoPosition { Latitude = .007, Longitude = .0005 }, Sets = ["flight"] }
            ]
        };
        var filter = new ProjectArtifactFilter { Kind = "excludeArea", ImageSets = ["flight", "other"] };
        var artifact = project.Catalog.Artifacts[0];
        artifact.Filters.Add(filter);
        Reject(project.Catalog);
        filter.Boundary = new BoundarySnapshot
        {
            Name = "Park",
            Source = "Survey",
            Retrieved = "2026-11-30",
            Rings = [Area().Vertices]
        };
        filter.BufferMetres = -1;
        Reject(project.Catalog);
        filter.BufferMetres = 5;
        ProjectCatalogValidation.Validate(project.Catalog);
        using var stream = new MemoryStream();
        var codec = new ProjectSnapshotCodec();
        codec.Write(stream, project);
        var restored = ReadSnapshot(codec, stream);
        filters.Apply(restored, restored.Catalog.Artifacts[0], Path.GetTempPath(), default);
        var retained = restored.Images.Where(photo => photo.Enabled).Select(photo => photo.Id);
        Check(retained.SequenceEqual(["ground", "unknown", "outside"]), "Only scoped park and buffer hits are removed");
        Check(project.Images.All(photo => photo.Enabled), "Original assets remain enabled");

        project.Catalog.GeoPolygons.Add(Area());
        filter.Boundary = null;
        filter.PolygonIds = ["area"];
        filter.ImageSets.Clear();
        filter.BufferMetres = 0;
        filters.Apply(project, artifact, Path.GetTempPath(), default);
        Check(!project.Images[1].Enabled && project.Images[3].Enabled, "All sets with zero buffer");
    }

    private void RoundTrip()
    {
        var project = new ProjectData();
        project.Settings.TextureJointSolve = false;
        project.Catalog.DemSources.Add(new ProjectDemSource { Id = "dem", Name = "Survey", Source = "survey.tif", VerticalDatum = "AHD" });
        project.Catalog.GeoPolygons.Add(Area());
        project.Catalog.Artifacts[0].Filters.Add(new ProjectArtifactFilter { Kind = "dem", DemSourceId = "dem", PolygonIds = ["area"] });
        using var stream = new MemoryStream();
        var codec = new ProjectSnapshotCodec();
        codec.Write(stream, project);
        stream.Position = 0;
        var restored = ReadSnapshot(codec, stream);
        Check(restored.Catalog.DemSources.Single().VerticalDatum == "AHD", "DEM datum round trips");
        Check(restored.Catalog.Artifacts[0].Filters.Single().DemSourceId == "dem", "Default filter round trips");
        project.Catalog.Artifacts[0].Filters = [new ProjectArtifactFilter { Kind = "imageSet", ImageSets = ["flight"] }];
        project.Catalog.DemSources.Clear();
        project.Catalog.GeoPolygons.Clear();
        using var onlyFilter = new MemoryStream();
        codec.Write(onlyFilter, project);
        onlyFilter.Position = 0;
        Check(ReadSnapshot(codec, onlyFilter).Catalog.Artifacts[0].Filters.Count == 1, "A filter alone triggers catalogue storage");
    }

    private void RasterSelection()
    {
        var work = Path.Combine(Path.GetTempPath(), "echo-dem-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var path = Path.Combine(work, "ridge.asc");
            var header = "ncols 10\nnrows 10\nxllcorner -0.005\nyllcorner 0\ncellsize 0.001\nNODATA_value -999999\n";
            var rows = Enumerable.Range(0, 10).Select(row => string.Join(" ", Enumerable.Repeat(row == 5 ? "200" : "0", 10)));
            File.WriteAllText(path, header + string.Join("\n", rows) + "\n");
            File.WriteAllText(Path.ChangeExtension(path, ".prj"),
                "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]");
            var project = new ProjectData { Images = [Camera()] };
            project.Catalog.GeoPolygons.Add(Area());
            project.Catalog.DemSources.Add(new ProjectDemSource { Id = "ridge", Source = path, VerticalDatum = "EGM96" });
            var artifact = project.Catalog.Artifacts[0];
            artifact.Filters.Add(new ProjectArtifactFilter { Kind = "dem", DemSourceId = "ridge", PolygonIds = ["area"] });
            filters.Apply(project, artifact, work, default);
            Check(!project.Images[0].Enabled, "A real georeferenced DEM excludes a ridge-occluded camera");

            artifact.Filters = [new ProjectArtifactFilter { PolygonIds = ["area"] }];
            project.Images = [Camera()];
            filters.Apply(project, artifact, work, default);
            Check(!project.Images[0].Enabled, "The sole local DEM refines a geographic filter");

            var sky = Camera();
            sky.Attitude!.Pitch = 55;
            project.Images = [sky];
            filters.Apply(project, artifact, work, default);
            Check(!sky.Enabled, "A view above the terrain is excluded");
            sky.Enabled = true;
            sky.Gps!.AltitudeDatum = "unknown";
            filters.Apply(project, artifact, work, default);
            Check(sky.Enabled, "Incompatible heights do not reject a camera");
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private void Validation()
    {
        var catalog = new ProjectCatalog();
        catalog.GeoPolygons.Add(Area());
        var filter = new ProjectArtifactFilter { Kind = "dem", DemSourceId = "missing", PolygonIds = ["area"] };
        catalog.Artifacts[0].Filters.Add(filter);
        Reject(catalog);
        filter.Kind = "geographic";
        filter.PolygonMode = "invalid";
        Reject(catalog);
        filter.PolygonMode = "cameraLocation";
        filter.RangeMetres = double.NaN;
        Reject(catalog);
    }

    private Photo Camera() => new()
    {
        Width = 2000,
        Height = 2000,
        FocalPixels = 1000,
        Gps = new GeoPosition { Latitude = .0005, Longitude = .0005, Altitude = 100, AltitudeDatum = "EGM96" },
        Attitude = new Attitude { Yaw = 0, Pitch = -10, Roll = 0 }
    };

    private ProjectGeoPolygon Area() => new()
    {
        Id = "area",
        Name = "Area",
        Vertices = [
            new GpsPolygonVertex(.008, 0),
            new GpsPolygonVertex(.009, 0),
            new GpsPolygonVertex(.009, .001),
            new GpsPolygonVertex(.008, .001)
        ]
    };

    private ProjectData ReadSnapshot(ProjectSnapshotCodec codec, MemoryStream stream)
    {
        var path = Path.Combine(Path.GetTempPath(), "echo-filter-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllBytes(path, stream.ToArray());
            return codec.Read(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private void Reject(ProjectCatalog catalog)
    {
        try
        {
            ProjectCatalogValidation.Validate(catalog);
        }
        catch (EchoException)
        {
            return;
        }

        throw new InvalidOperationException("Expected invalid filter rejection");
    }
}
