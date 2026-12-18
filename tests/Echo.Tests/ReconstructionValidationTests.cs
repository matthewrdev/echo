using System.Text.Json;
using Echo.Infrastructure;
using Echo.Meshing.Topology;
using Echo.Meshing;
using Echo.Models;
using Echo.Projects;
using Echo.Validation;

namespace Echo.Tests;

public sealed class ReconstructionValidationTests
{
    private readonly IJsonCodec json;
    private readonly IFileOperations files;
    private readonly IProjectStoreFactory stores;
    private readonly IValidationInputs inputs;

    public ReconstructionValidationTests(IJsonCodec json, IFileOperations files, IProjectStoreFactory stores, IValidationInputs inputs)
    {
        this.json = json;
        this.files = files;
        this.stores = stores;
        this.inputs = inputs;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Pinned project validation preserves input identity and starts without saved checkpoints", PinnedProjectInputs);
        tests.Run("Bombo acceptance pins its project and independently gates visible surfaces, hull closure and texture quality", () =>
        {
            var fixture = json.Read<ReconstructionCase>(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reconstruction", "bombo.json"));
            Check(fixture.ProjectSnapshotSha256?.Length == 64 && fixture.PhotoManifestSha256 == null, "Bombo uses the pinned project mode");
            Check(fixture.PhotoHashes.Count == 169 && fixture.PhotoHashes.Distinct().Count() == 169, "Every selected photograph is pinned once");
            Check(!Path.IsPathRooted(fixture.Dataset), "Case files do not contain machine-specific project paths");
            fixture.Settings.Validate();
            QualityGate.Validate(fixture.Limits);
            Check(fixture.Limits[QualityMetric.PhotographedColourArea].Minimum >= 54000, "Photographic area cannot be traded for closure");
            Check(fixture.Limits[QualityMetric.DepthSupportedPhotographedArea].Minimum >= 47000,
                "Most of the baseline depth-supported photographic area must survive cleanup");
            Check(fixture.Limits[QualityMetric.DepthSupportedPhotographedFraction].Minimum >= .84,
                "Depth evidence must improve alongside removal of unsupported hull colour");
            Check(fixture.Limits[QualityMetric.InferredColourAreaFraction].Maximum <= .3, "Visible inferred area has an independent limit");
            Check(fixture.Limits[QualityMetric.TextureCharts].Maximum < 29216
                && fixture.Limits[QualityMetric.TextureCoverageFraction].Minimum > .4517, "Atlas goals are fixed before the acceptance run");
        });
        tests.Run("Optional texture gates preserve historical cases and fail when requested evidence is missing", () =>
        {
            var fixture = json.Read<ReconstructionCase>(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reconstruction", "can-lolo.json"));
            var measurements = fixture.Limits.ToDictionary(entry => entry.Key, entry => entry.Value.Minimum);
            Check(QualityGate.Evaluate(measurements, fixture.Limits).All(check => check.Passed), "Historic limits require only their original measurements");
            fixture.Limits.Add(QualityMetric.TextureCoverageFraction, new MetricBounds(.5, 1));
            Check(QualityGate.Evaluate(measurements, fixture.Limits).Single(check => check.Metric == QualityMetric.TextureCoverageFraction).Actual == null,
                "Missing optional evidence fails once a case explicitly requires it");
            measurements[QualityMetric.TextureCoverageFraction] = .6;
            Check(QualityGate.Evaluate(measurements, fixture.Limits).All(check => check.Passed), "The requested texture measurement satisfies its own gate");
            fixture.Limits[QualityMetric.TextureCoverageFraction] = new MetricBounds(double.NaN, 1);
            Expect<InvalidDataException>(() => QualityGate.Validate(fixture.Limits));
        });
        tests.Run("Balanced keeps reviewed reconstruction settings except vegetation and output budgets", () =>
        {
            string[] fields = ["depthSuppressSky", "textureSuppressSky", "optimiseVegetation", "recoverCliffDepth",
                "bundleIterations", "gpsPairNeighbours", "frustumPairNeighbours",
                "featureWidth", "featureLimit", "depthPlanes", "depthRefinementSamples", "depthNeighbours", "depthRangeAutomatic",
                "subjectDistanceMode", "cloudNeighbours", "cloudMinimumSupport", "cloudDepthTolerance",
                "cloudReprojectionTolerancePixels", "cloudMinimumParallaxDegrees", "fusionIslandMode",
                "faceLimit", "meshCompleteSurface", "meshIslandMode", "textureSize"];
            using var defaults = JsonDocument.Parse(json.Encode(new Settings()));
            using var legacy = JsonDocument.Parse(json.Encode(JsonSerializer.Deserialize<Settings>("{}", json.Options)!));
            foreach (var name in new[] { "can-lolo", "northern-buttress", "je-taime" })
            {
                var fixture = json.Read<ReconstructionCase>(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reconstruction", name + ".json"));
                using var reviewed = JsonDocument.Parse(json.Encode(fixture.Settings));
                foreach (var field in fields)
                {
                    var expected = reviewed.RootElement.GetProperty(field).GetRawText();
                    Check(legacy.RootElement.GetProperty(field).GetRawText() == expected, $"Legacy {field} changed");
                    if (field is "optimiseVegetation" or "faceLimit" or "textureSize")
                    {
                        continue;
                    }

                    Check(defaults.RootElement.GetProperty(field).GetRawText() == expected,
                        $"{field} must retain the reviewed {name} quality setting");
                }
            }
        });
        tests.Run("Balanced depth defaults preserve saved resolutions", () =>
        {
            Check(new Settings().DepthWidth == 2048, "New scans must retain 2048-pixel depth detail");
            Check(JsonSerializer.Deserialize<Settings>("{}", json.Options)!.DepthWidth == 2048, "Missing depth width must use the quality default");
            Check(JsonSerializer.Deserialize<Settings>("{\"depthWidth\":1024}", json.Options)!.DepthWidth == 1024, "Saved processing inputs must remain reproducible");
        });
        tests.Run("Saved higher processing budgets survive decoding", () =>
        {
            const string settings = """
                {"featureWidth":2560,"featureLimit":8000,"depthWidth":2560,"depthPlanes":128,
                 "depthRefinementSamples":13,"depthNeighbours":4,"fusionDetailMultiplier":1,"faceLimit":500000}
                """;
            var saved = JsonSerializer.Deserialize<Settings>(settings, json.Options)!;
            Check(saved.FeatureWidth == 2560 && saved.FeatureLimit == 8000, "Saved feature discovery");
            Check(saved.DepthWidth == 2560 && saved.DepthPlanes == 128, "Saved depth search");
            Check(saved.DepthRefinementSamples == 13 && saved.DepthNeighbours == 4, "Saved stereo refinement");
            Check(saved.FusionDetailMultiplier == 1 && saved.FaceLimit == 500000, "Saved surface settings");
        });
        tests.Run("Pinned reconstruction cases decode with complete limits and explicit source hashes", () =>
        {
            foreach (var name in new[] { "can-lolo", "northern-buttress", "je-taime" })
            {
                var fixture = json.Read<ReconstructionCase>(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reconstruction", name + ".json"));
                Check(fixture.Name == name, "The fixture retains its identity");
                Check(fixture.PhotoHashes.Count >= 3 && fixture.PhotoHashes.Distinct().Count() == fixture.PhotoHashes.Count, "Pinned originals are distinct");
                Check(fixture.PhotoHashes.All(hash => hash.Length == 64 && hash.All(Uri.IsHexDigit)), "Each original has a SHA-256 hash");
                fixture.Settings.Validate();
                QualityGate.Validate(fixture.Limits);
                Check(fixture.Limits[QualityMetric.MainHullBoundaryEdges].Maximum == 0, "Main hull closure is an acceptance requirement");
                Check(json.Clone(fixture.Settings).MeshCloseHull, "Cloned pipeline settings retain hull closure");
                Check(fixture.Limits[QualityMetric.PhotographedColourArea].Minimum > 0,
                    "Closing unseen surfaces cannot discard the photograph-covered area");
            }
        });
        tests.Run("Reconstruction gates reject missing, nonfinite and regressed measurements", () =>
        {
            var limits = Enum.GetValues<QualityMetric>().ToDictionary(metric => metric, _ => new MetricBounds(1, 2));
            var measurements = limits.Keys.ToDictionary(metric => metric, _ => 1.5);
            Check(QualityGate.Evaluate(measurements, limits).All(check => check.Passed), "Within reviewed intervals");
            measurements.Remove(QualityMetric.DenseSamples);
            measurements[QualityMetric.MeshArea] = double.NaN;
            measurements[QualityMetric.MeanDepthCoverage] = 0;
            measurements[QualityMetric.MedianReprojectionErrorPixels] = double.PositiveInfinity;
            var failures = QualityGate.Evaluate(measurements, limits).Where(check => !check.Passed).ToArray();
            Check(failures.Length == 4, "Missing and invalid data cannot quietly pass");
            Check(failures.Count(check => check.Actual == null) == 3, "Unavailable numbers remain serializable as null");
            limits.Remove(QualityMetric.MeshArea);
            Expect<InvalidDataException>(() => QualityGate.Validate(limits));
            limits[QualityMetric.MeshArea] = new MetricBounds(2, 1);
            Expect<InvalidDataException>(() => QualityGate.Validate(limits));
        });
        tests.Run("Validation memory falls back to sampled native-worker usage without inventing a zero peak", () =>
        {
            var result = new ValidationResult();
            Check(result.PeakWorkingSetBytes == null, "Unavailable memory remains unknown");
            result.PeakRegisteredWorkingSetBytes = 4096;
            Check(result.PeakWorkingSetBytes == 4096, "Sampled process and worker usage survives an unavailable OS counter");
            result.PeakProcessWorkingSetBytes = 8192;
            Check(result.PeakWorkingSetBytes == 8192, "The larger available peak wins");
            result.PeakRegisteredWorkingSetBytes = 16384;
            Check(result.PeakWorkingSetBytes == 16384, "Native workers are not dropped from the reported peak");
        });
        tests.Run("Main hull topology welds photograph seams without hiding missing triangles", () =>
        {
            var tetrahedron = Tetrahedron();
            Check(SurfaceTopology.Measure(tetrahedron, default).Closed, "A complete tetrahedron is closed");
            var split = new Surface();
            foreach (var face in tetrahedron.Faces)
            {
                var first = split.Vertices.Count;
                foreach (var vertex in face)
                {
                    split.Vertices.Add(tetrahedron.Vertices[vertex].ToArray());
                }

                split.Faces.Add([first, first + 1, first + 2]);
            }

            Check(SurfaceTopology.Measure(split, default).Closed, "Texture seams do not become holes");
            split.Faces.RemoveAt(0);
            var open = SurfaceTopology.Measure(split, default);
            Check(!open.Closed && open.BoundaryEdges == 3, "A missing triangle remains a real boundary");
            Check(open.Boundaries.Count == 1, "The missing face makes one boundary cycle");
            var reversed = Tetrahedron();
            Array.Reverse(reversed.Faces[0]);
            var inconsistent = SurfaceTopology.Measure(reversed, default);
            Check(inconsistent.BoundaryEdges == 0 && inconsistent.WindingConflicts == 3 && !inconsistent.Closed,
                "Zero open edges do not hide inconsistent winding");
            var collapsed = Tetrahedron();
            collapsed.Vertices[3] = [.5, 0, 0];
            var degenerate = SurfaceTopology.Measure(collapsed, default);
            Check(degenerate.DegenerateFaces > 0 && !degenerate.Closed, "Zero-area triangles cannot pass as a valid hull");
        });
        tests.Run("Main hull topology distinguishes detached fragments and nonmanifold edges", () =>
        {
            var surface = Tetrahedron();
            surface.Vertices.Add([10, 0, 0]);
            surface.Vertices.Add([10.01, 0, 0]);
            surface.Vertices.Add([10, .01, 0]);
            surface.Faces.Add([4, 5, 6]);
            var main = SurfaceTopology.Measure(surface, default);
            Check(main.Closed && main.MainHullFaces == 4, "A tiny detached fragment is not the main hull");
            surface.Faces.Add(surface.Faces[0].ToArray());
            var nonmanifold = SurfaceTopology.Measure(surface, default);
            Check(!nonmanifold.Closed && nonmanifold.NonManifoldEdges == 3, "Duplicate faces do not fake a closed manifold");
            Expect<OperationCanceledException>(() => SurfaceTopology.Measure(surface, new CancellationToken(true)));
        });
        tests.Run("Validation inputs cannot escape the selected dataset", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "echo-validation-paths");
            Expect<InvalidDataException>(() => ValidationPaths.ContainedPath(root, "../outside.jpg"));
            Expect<InvalidDataException>(() => ValidationPaths.ContainedPath(root, Path.GetFullPath("outside.jpg")));
            Check(ValidationPaths.ContainedPath(root, "photos/original.jpg").StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal), "Nested originals stay inside their dataset");
        });
    }

    private void PinnedProjectInputs()
    {
        var root = Path.Combine(Path.GetTempPath(), "echo-pinned-validation-" + Guid.NewGuid().ToString("N"));
        var source = stores.Open(Path.Combine(root, "dataset"));
        source.Init("Pinned inputs");
        try
        {
            var photos = new List<Photo>();
            for (var index = 0; index < 4; index++)
            {
                var sourcePath = $"sources/input-{index}.jpg";
                var previewPath = $"previews/input-{index}.jpg";
                files.AtomicBytes(source.PathFor(sourcePath), [(byte)index, 10, 20, 30]);
                files.AtomicBytes(source.PathFor(previewPath), [(byte)index, 11, 21]);
                photos.Add(new Photo
                {
                    Id = "kept-id-" + index,
                    Name = "Capture " + index,
                    Source = sourcePath,
                    Preview = previewPath,
                    Hash = files.Hash(new { original = index }),
                    SourceHash = files.HashFile(source.PathFor(sourcePath)),
                    FocalPixels = 1000 + index,
                    Camera = "Pinned camera",
                    Gps = new GeoPosition { Latitude = -34, Longitude = 150 + index * .001 },
                    Metadata = new Dictionary<string, JsonElement> { ["cameraSetting"] = JsonSerializer.SerializeToElement(index) }
                });
            }

            source.Edit(project =>
            {
                project.Images = photos;
                project.Catalog.Artifacts[0].Settings = new Settings { DepthWidth = 4096 };
            });
            files.AtomicBytes(source.PathFor("artifacts/mesh/stale/sentinel"), [1]);
            files.AtomicBytes(source.PathFor("runs/stale/sentinel"), [2]);
            var snapshotHash = files.HashFile(source.ProjectFile);
            var fixture = new ReconstructionCase
            {
                Name = "pinned-test",
                Dataset = "dataset",
                ProjectSnapshotSha256 = snapshotHash,
                PhotoHashes = photos.Take(3).Select(photo => photo.Hash).Reverse().ToList(),
                Settings = new Settings { DepthWidth = 1024 },
                Limits = [],
                BaselineDescription = "Test fixture"
            };
            var destination = Path.Combine(root, "fresh");
            var prepared = inputs.Prepare(fixture, root, destination, default);
            var project = prepared.Load();
            Check(project.Images.Select(photo => photo.Id).SequenceEqual(photos.Take(3).Select(photo => photo.Id)),
                "Source ordering and stable IDs survive a differently ordered selection list");
            Check(project.Images.All(photo => photo.Camera == "Pinned camera" && photo.Metadata.ContainsKey("cameraSetting")),
                "Camera metadata survives without reimporting or decoding photographs");
            Check(project.Images[1].FocalPixels == 1001 && project.Images[1].Gps!.Latitude == -34, "Camera calibration and GPS remain pinned");
            Check(project.Settings.DepthWidth == 1024 && project.Catalog.Artifacts[0].Settings!.DepthWidth == 4096,
                "Fixture processing settings are applied without rewriting the copied catalogue");
            Check(!Directory.Exists(prepared.PathFor("artifacts")) && !Directory.Exists(prepared.PathFor("runs")),
                "Saved checkpoints and runs never enter a fresh validation project");
            Check(!File.Exists(prepared.PathFor(photos[3].Source)) && !File.Exists(prepared.PathFor(photos[3].Preview)), "Unselected photographs are not copied");
            foreach (var photo in project.Images)
            {
                Check(files.HashFile(prepared.PathFor(photo.Source)) == photo.SourceHash, "Prepared photograph bytes match the pinned source hash");
                Check(files.HashFile(prepared.PathFor(photo.Preview)) == files.HashFile(source.PathFor(photo.Preview)), "The matching preview is retained");
            }

            Check(files.HashFile(source.ProjectFile) == snapshotHash,
                "Preparing validation leaves the source snapshot unchanged");
            Expect<IOException>(() => inputs.Prepare(fixture, root, destination, default));
            fixture.ProjectSnapshotSha256 = new string('0', 64);
            Expect<InvalidDataException>(() => inputs.Prepare(fixture, root, Path.Combine(root, "changed-snapshot"), default));
            fixture.ProjectSnapshotSha256 = snapshotHash;
            File.WriteAllBytes(source.PathFor("project.import.bin"), [1]);
            Expect<InvalidDataException>(() => inputs.Prepare(fixture, root, Path.Combine(root, "journal"), default));
            File.Delete(source.PathFor("project.import.bin"));
            File.WriteAllBytes(source.PathFor(photos[0].Source), [99]);
            var corrupted = Path.Combine(root, "corrupted");
            Expect<InvalidDataException>(() => inputs.Prepare(fixture, root, corrupted, default));
            Check(!Directory.Exists(Path.Combine(corrupted, "model")), "A rejected preparation removes its incomplete destination only");
            Check(files.HashFile(source.ProjectFile) == snapshotHash, "Rejected input preparation never edits the source snapshot");
            Expect<OperationCanceledException>(() => inputs.Prepare(fixture, root, Path.Combine(root, "cancelled"), new CancellationToken(true)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private Surface Tetrahedron() => new()
    {
        Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]],
        Faces = [[0, 2, 1], [0, 1, 3], [1, 2, 3], [2, 0, 3]]
    };

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private void Expect<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
}
