using Echo.Geometry;
using Echo.Meshing.Photographs;
using Echo.Meshing.Geometry;
using Echo.Meshing.Repair;
using Echo.Meshing.Visibility;
using Echo.Meshing;
using Echo.Models;
using Echo.Storage.Artifacts;
using Echo.Storage.Resources;
using Echo.Storage;

namespace Echo.Tests;

public sealed class PhotographSelectionTests
{
    private readonly IMeshBuilder meshes;

    public PhotographSelectionTests(IMeshBuilder meshes)
    {
        this.meshes = meshes;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Source detail measures the least resolved direction instead of grazing projected area", () =>
        {
            var frontal = new Photo { Id = "frontal", Width = 1000, Height = 1000, FocalPixels = 100 };
            var grazing = new Photo { Id = "grazing", Width = 1000, Height = 1000, FocalPixels = 300 };
            var angle = 80 * Math.PI / 180;
            var sine = Math.Sin(angle);
            var cosine = Math.Cos(angle);
            var scene = new ReconstructionScene
            {
                Cameras =
                [
                    new CameraPose { ImageId = frontal.Id },
                    new CameraPose
                    {
                        ImageId = grazing.Id,
                        Centre = [-10 * sine, 0, 10 - 10 * cosine],
                        Rotation = [cosine, 0, sine, 0, 1, 0, -sine, 0, cosine]
                    }
                ]
            };
            var project = new ProjectData { Images = [frontal, grazing] };
            var maps = new[] { Map(frontal.Id, 100, 0), Map(grazing.Id, 100, 0) };
            var views = MeshDepthViews.Build(project, scene, maps);
            var mesh = Triangle();
            var a = new V3(mesh.Vertices[0]);
            var b = new V3(mesh.Vertices[1]);
            var c = new V3(mesh.Vertices[2]);
            var projectedA = views[1].Projection.Project(a)!.Value;
            var projectedB = views[1].Projection.Project(b)!.Value;
            var projectedC = views[1].Projection.Project(c)!.Value;
            var projectedU = projectedB - projectedA;
            var projectedV = projectedC - projectedA;
            var projectedArea = Math.Abs(projectedU.X * projectedV.Y - projectedU.Y * projectedV.X);
            Check(projectedArea / (b - a).Cross(c - a).Length > 100, "The grazing photograph must win the old area score");
            Check(FaceViewResolution.Density(views[1], grazing, a, b, c) < 100, "Grazing foreshortening must reduce minimum directional detail");
            var selected = FaceViewSelection.Select(mesh, views, project.Images.ToDictionary(photo => photo.Id), default);
            Check(selected.Single() == 0, "The high-magnification grazing image hid detail loss across the surface");
            selected = FaceViewSelection.Select(mesh, [views[1]], project.Images.ToDictionary(photo => photo.Id), default);
            Check(selected.Single() == 0, "A cliff must retain its only geometrically valid photo regardless of incidence angle");

            var measured = Map(grazing.Id, 100, 0);
            var pose = scene.Cameras[1];
            for (var y = 0; y < measured.Height; y++)
            {
                for (var x = 0; x < measured.Width; x++)
                {
                    var ray = CameraGeometry.Rotate(pose.Rotation, new V3((x - 50) / 30.0, (y - 50) / 30.0, 1));
                    var depth = (10 - pose.Centre[2]) / ray.Z;
                    measured.Depth[y * measured.Width + x] = depth > 0 ? (float)depth : 0;
                }
            }

            var observed = new DepthView(grazing, pose, measured);
            var centre = (a + b + c) / 3;
            Check(!observed.Observe(centre, .025).IsValid, "The steep plane must exceed a generic depth-gradient limit");
            Check(FaceViewSelection.Score(observed, a, b, c, centre, 100) > 0,
                "Plane-consistent measured cliff depth was rejected as a discontinuity");
            selected = FaceViewSelection.Select(mesh, [observed], project.Images.ToDictionary(photo => photo.Id), default);
            Check(selected.Single() == 0, "An accurately measured steep cliff lost its only usable photograph");
        });
        tests.Run("A visible centre cannot hide foreground depth elsewhere in the photo footprint", () =>
        {
            var preferred = new Photo { Id = "preferred", Width = 100, Height = 100, FocalPixels = 100 };
            var reliable = new Photo { Id = "reliable", Width = 100, Height = 100, FocalPixels = 90 };
            var project = new ProjectData { Images = [preferred, reliable] };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = preferred.Id }, new CameraPose { ImageId = reliable.Id }] };
            foreach (var missingCentre in new[] { false, true })
            {
                var map = Map(preferred.Id, 100, 5);
                for (var y = 44; y <= 49; y++)
                {
                    for (var x = 48; x <= 52; x++)
                    {
                        map.Depth[y * 100 + x] = missingCentre ? 0 : 10;
                    }
                }

                var views = MeshDepthViews.Build(project, scene, [map, Map(reliable.Id, 100, 10)]);
                var selected = FaceViewSelection.Select(Triangle(), views, project.Images.ToDictionary(photo => photo.Id), default);
                Check(selected.Single() == 1, "Centre agreement or a missing centre bypassed contradictory boundary depths");
            }
        });
        tests.Run("Interpolated foreground and background depths cannot invent photographic support", () =>
        {
            var photo = new Photo { Id = "photo", Width = 100, Height = 100, FocalPixels = 100 };
            var map = Map(photo.Id, 100, 0);
            for (var index = 0; index < map.Depth.Length; index++)
            {
                map.Depth[index] = index % 100 < 51 ? 5 : 15;
            }

            var view = new DepthView(photo, new CameraPose { ImageId = photo.Id }, map);
            var centre = new V3(.05, 0, 10);
            Check(Math.Abs(view.Difference(centre)) < 1e-8, "The test must interpolate a false centre match");
            var score = FaceViewSelection.Score(view, new V3(-1, -1, 10), new V3(1.1, -1, 10), new V3(.05, 2, 10), centre, 100);
            Check(score == 0, "Depth discontinuity interpolation invented an observed surface");
        });
        tests.Run("Photo footprint rays reject an occluded corner with a clear centre", () =>
        {
            var detailed = new Photo { Id = "detailed", Width = 400, Height = 400, FocalPixels = 200 };
            var coarse = new Photo { Id = "coarse", Width = 100, Height = 100, FocalPixels = 50 };
            var project = new ProjectData { Images = [detailed, coarse] };
            var scene = new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = detailed.Id }, new CameraPose { ImageId = coarse.Id, Centre = [-5, 0, 0] }]
            };
            var surface = Triangle();
            surface.Vertices = [.. surface.Vertices, [-.55, -.55, 5], [-.25, -.55, 5], [-.4, -.25, 5]];
            surface.Faces.Add([3, 4, 5]);
            using var visibility = new SurfaceTriangleIndex(surface, default);
            Check(!visibility.HasOccluder(new V3(0, 0, 0), new V3(0, -1.0 / 3, 10)), "The central ray must be clear");
            foreach (var measured in new[] { false, true })
            {
                var maps = project.Images.Select(photo => Map(photo.Id, 100, measured ? 10 : 0)).ToArray();
                var views = MeshDepthViews.Build(project, scene, maps);
                var selected = FaceViewSelection.Select(surface, views, project.Images.ToDictionary(photo => photo.Id), default);
                Check(selected[0] == 1, "The clear centre hid a foreground object over the triangle corner");
            }
        });
        tests.Run("Connected observed faces retain a coherent source despite small local sharpness changes", () =>
        {
            var project = new ProjectData
            {
                Images = [new Photo { Id = "left", Width = 100, Height = 100, FocalPixels = 100 },
                    new Photo { Id = "right", Width = 100, Height = 100, FocalPixels = 100 }]
            };
            var scene = new ReconstructionScene { Cameras = project.Images.Select(photo => new CameraPose { ImageId = photo.Id }).ToList() };
            var views = MeshDepthViews.Build(project, scene, project.Images.Select(photo => Map(photo.Id, 100, 10)).ToArray());
            var mesh = new Surface
            {
                Vertices = [[-2, -2, 10], [2, -2, 10], [2, 2, 10], [-2, 2, 10]],
                Faces = [[0, 1, 2], [0, 2, 3]]
            };
            var focus = new Dictionary<string, PhotographSharpnessMap>
            {
                ["left"] = new(2, 2, [1, .9f, 1, .9f]),
                ["right"] = new(2, 2, [.9f, 1, .9f, 1])
            };
            var photos = project.Images.ToDictionary(photo => photo.Id);
            var individual = FaceViewSelection.Select(mesh, views, photos, default, optimizeSeams: false, sharpness: focus);
            Check(individual[0] != individual[1], "The fixture must prefer different photos before coherence");
            var coherent = FaceViewSelection.Select(mesh, views, photos, default, sharpness: focus);
            Check(coherent[0] >= 0 && coherent[0] == coherent[1], "Small sharpness differences fragmented a connected observed surface");
        });
        tests.Run("High-camera visibility batches preserve measured and gap selection under a small memory budget", () =>
        {
            var photos = Enumerable.Range(0, 439).Select(index => new Photo
            {
                Id = index.ToString(),
                Width = 100,
                Height = 100,
                FocalPixels = 100
            }).ToArray();
            var project = new ProjectData { Images = photos.ToList() };
            var scene = new ReconstructionScene
            {
                Cameras = photos.Select((photo, index) => new CameraPose
                {
                    ImageId = photo.Id,
                    Centre = [index < 4 ? 0 : 100, 0, 0]
                }).ToList()
            };
            var maps = photos.Select(photo => new DepthMap
            {
                ImageId = photo.Id,
                Width = 100,
                Height = 100,
                Depth = Enumerable.Range(0, 10000).Select(index => index % 100 < 50 ? 10f : 0f).ToArray()
            }).ToArray();
            var mesh = new Surface();
            for (var face = 0; face < 513; face++)
            {
                var x = face % 27 * .12 - 1.5;
                var y = face / 27 * .12 - 1;
                var first = mesh.Vertices.Count;
                mesh.Vertices.Add([x, y, 10]);
                mesh.Vertices.Add([x + .1, y, 10]);
                mesh.Vertices.Add([x, y + .1, 10]);
                mesh.Faces.Add([first, first + 1, first + 2]);
            }

            var views = MeshDepthViews.Build(project, scene, maps);
            var byId = photos.ToDictionary(photo => photo.Id);
            var expected = FaceViewSelection.Select(mesh, views, byId, default, optimizeSeams: false);
            Check(expected.All(view => view == 0), "Measured and inferred faces must retain the first equally detailed visible photograph");
            var completed = FaceViewSelection.Select(mesh, views, byId, default, optimizeSeams: false, forCompletion: true);
            Check(completed.SequenceEqual(expected), "Completion changed the first visible camera on equal-density gaps");
            using var indexForGaps = new SurfaceTriangleIndex(mesh, default);
            var baseline = new int[mesh.Faces.Count];
            var inferred = new bool[baseline.Length];
            for (var face = 0; face < baseline.Length; face++)
            {
                baseline[face] = face % 5 == 0 ? 3 : -1;
                inferred[face] = face % 11 == 0;
            }

            var direct = (int[])baseline.Clone();
            var reporter = new PhotographSelectionProgress(null);
            FaceViewEvaluation.Evaluate(indexForGaps, null, views, photos, null, null, baseline, true, reporter,
                default, inferredFaces: inferred, forCompletion: true);
            CompletionGapSelection.Select(indexForGaps, views, photos, direct, inferred, reporter, default);
            Check(direct.AsSpan().SequenceEqual(baseline), "Direct gap selection changed measured or excluded faces");
            var directory = Path.Combine(Path.GetTempPath(), "echo-visibility-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var data = new BulkDataSession(65536, 0);
                using var work = new WorkBuffers(data, directory);
                var actual = FaceViewSelection.Select(mesh, views, byId, default, work: work, optimizeSeams: false);
                Check(actual.SequenceEqual(expected), "Memory-dependent visibility batches changed photograph assignments");
                Check(data.Statistics.PeakResidentBytes <= 65536, "Visibility reservations exceeded the shared page budget");
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        });
        tests.Run("Spatial camera batches prune distant views and preserve large face batches and tails", () =>
        {
            const int faces = 16391;
            var mesh = new Surface();
            var views = new List<DepthView>();
            for (var camera = 0; camera < 64; camera++)
            {
                var id = camera.ToString();
                var photo = new Photo { Id = id, Width = 100, Height = 100, FocalPixels = 100 };
                var pose = new CameraPose { ImageId = id, Centre = [camera * 20, 0, 0] };
                views.Add(new DepthView(photo, pose, new DepthMap { ImageId = id, Width = 1, Height = 1, Depth = [10f] }));
            }

            for (var face = 0; face < faces; face++)
            {
                var x = face % views.Count * 20d;
                var first = mesh.Vertices.Count;
                mesh.Vertices.Add([x, 0, 10]);
                mesh.Vertices.Add([x + .1, 0, 10]);
                mesh.Vertices.Add([x, .1, 10]);
                mesh.Faces.Add([first, first + 1, first + 2]);
            }

            using var index = new SurfaceTriangleIndex(mesh, default);
            using var batch = new SpatialCameraBatch(faces, views.Count, null);
            var seen = new bool[faces];
            var sizes = new List<int>();
            var pairs = 0;
            batch.Visit(index, views, new int[faces], false, null, default, count =>
            {
                sizes.Add(count);
                pairs += batch.Offsets[count];
                for (var i = 0; i < count; i++)
                {
                    var face = batch.Faces[i];
                    var cameras = batch.Cameras.AsSpan(batch.Offsets[i], batch.Offsets[i + 1] - batch.Offsets[i]);
                    Check(!seen[face] && cameras.Contains(face % views.Count), "Lost a camera or revisited a face");
                    seen[face] = true;
                }
            });
            Check(sizes.SequenceEqual(new[] { 8192, 8192, 7 }), "Sparse visibility reverted to small batches");
            Check(pairs < faces * 6 && seen.All(value => value), "Expected conservative spatial pruning and full coverage");
        });
        tests.Run("Completion verifies photographs without running seam optimization", () =>
        {
            var project = new ProjectData { Images = [new Photo { Id = "photo", Width = 100, Height = 100, FocalPixels = 50 }] };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "photo" }] };
            var operations = new List<string>();
            var observed = meshes.AssignCameras(project, scene, [Map("photo", 100, 10)], Triangle(), default,
                operationProgress: operation => operations.Add(operation.Operation), forCompletion: true);
            Check(observed.SourceImages.SequenceEqual(["photo"]) && observed.Vertices.Count == 3, "Completion lost verified geometry");
            Check(!operations.Contains("Choose coherent photographs") && !operations.Contains("Build seam neighbours"), "Completion still paid for texture seam optimization");
        });
        tests.Run("Completion preserves a measured face when its photographic corner is occluded", () =>
        {
            var project = new ProjectData { Images = [new Photo { Id = "photo", Width = 400, Height = 400, FocalPixels = 200 }] };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "photo" }] };
            var surface = Triangle();
            surface.Vertices = [.. surface.Vertices, [-.55, -.55, 5], [-.25, -.55, 5], [-.4, -.25, 5]];
            surface.Faces.Add([3, 4, 5]);
            foreach (var foregroundDepth in new[] { false, true })
            {
                var map = Map("photo", 100, 10);
                if (foregroundDepth)
                {
                    for (var y = 43; y <= 47; y++)
                    {
                        for (var x = 43; x <= 47; x++)
                        {
                            map.Depth[y * 100 + x] = 5;
                        }
                    }
                }

                var views = MeshDepthViews.Build(project, scene, [map]);
                var photos = project.Images.ToDictionary(photo => photo.Id);
                var textured = FaceViewSelection.Select(surface, views, photos, default);
                var oriented = FaceViewSelection.Select(surface, views, photos, default, forCompletion: true);
                Check(textured[0] < 0, "Texture projection must reject the occluded corner");
                Check(oriented[0] == 0, "A visible, depth-verified centre must preserve the measured face for reconstruction");
                var observed = meshes.AssignCameras(project, scene, [map], surface, default, forCompletion: true);
                Check(observed.Vertices.Any(point => point.SequenceEqual(surface.Vertices[0])),
                    "Normal orientation must not discard valid cliff geometry because an edge is hidden");
            }

            surface.Vertices[3] = [-.2, -.4, 5];
            surface.Vertices[4] = [.2, -.4, 5];
            surface.Vertices[5] = [0, 0, 5];
            var hiddenViews = MeshDepthViews.Build(project, scene, [Map("photo", 100, 10)]);
            var hidden = FaceViewSelection.Select(surface, hiddenViews, project.Images.ToDictionary(photo => photo.Id), default, forCompletion: true);
            Check(hidden[0] < 0, "An occluded centre cannot orient a reconstructed surface");
        });
        tests.Run("Completion can orient a face whose verified centre is inside a cropped photograph", () =>
        {
            var photo = new Photo { Id = "photo", Width = 20, Height = 20, FocalPixels = 100 };
            var project = new ProjectData { Images = [photo] };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = photo.Id }] };
            var surface = Triangle();
            var views = MeshDepthViews.Build(project, scene, [Map(photo.Id, 20, 10)]);
            var photos = project.Images.ToDictionary(image => image.Id);
            Check(FaceViewSelection.Select(surface, views, photos, default).Single() < 0,
                "A cropped photograph cannot texture the full triangle");
            Check(FaceViewSelection.Select(surface, views, photos, default, forCompletion: true).Single() == 0,
                "The verified central ray still supplies the reconstruction normal orientation");
        });
        tests.Run("Photograph candidate pruning applies density before the top-32 score limit", () =>
        {
            var options = Enumerable.Range(0, 64).Select(view => new FaceViewCandidate(view, 1000 - view, 10)).ToList();
            options.Add(new FaceViewCandidate(64, 1, 100));
            FaceViewSelection.RetainDetail(options);
            Check(options.Count == 1 && options[0].View == 64, "Early score pruning discarded the detailed photograph");
            options = Enumerable.Range(0, 64).Reverse().Select(view => new FaceViewCandidate(view, 1, 100)).ToList();
            FaceViewSelection.RetainDetail(options);
            Check(options.Select(option => option.View).SequenceEqual(Enumerable.Range(0, 32)), "Tied candidates lost camera ordering");
        });
        tests.Run("Occluded detailed views cannot prune a visible coarse photograph across a gap", () =>
        {
            var detailed = new Photo { Id = "detailed", Width = 400, Height = 400, FocalPixels = 200 };
            var coarse = new Photo { Id = "coarse", Width = 100, Height = 100, FocalPixels = 50 };
            var scene = new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "detailed" }, new CameraPose { ImageId = "coarse", Centre = [-5, 0, 0] }]
            };
            var surface = Triangle();
            surface.Vertices = [.. surface.Vertices, [-.2, -.4, 5], [.2, -.4, 5], [0, 0, 5]];
            surface.Faces.Add([3, 4, 5]);
            foreach (var measured in new[] { false, true })
            {
                foreach (var reverse in new[] { false, true })
                {
                    var project = new ProjectData { Images = reverse ? [coarse, detailed] : [detailed, coarse] };
                    var maps = project.Images.Select(photo => Map(photo.Id, 100, measured ? 10 : 0)).ToArray();
                    var views = MeshDepthViews.Build(project, scene, maps);
                    var selected = FaceViewSelection.Select(surface, views, project.Images.ToDictionary(photo => photo.Id), default);
                    Check(selected[0] >= 0 && views[selected[0]].Camera.ImageId == "coarse",
                        "An occluded high-detail view removed the visible source, or view ordering changed the choice");
                }
            }
        });
        tests.Run("Photo selection reports gap counts and all phases without duplicate text spam", () =>
        {
            var project = new ProjectData { Images = [new Photo { Id = "photo", Width = 100, Height = 100, FocalPixels = 50 }] };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "photo" }] };
            var updates = new List<OperationProgress>();
            var text = new List<string>();
            var result = meshes.AssignCameras(project, scene, [Map("photo", 100, 0)], Triangle(), default,
                progress: text.Add, operationProgress: updates.Add);
            Check(result.SourceImages.Single() == "photo", "Missing depth should use verified geometric visibility");
            Check(updates.Select(update => update.StepIndex).Distinct().SequenceEqual(Enumerable.Range(0, 6).Select(index => (int?)index)),
                "Photograph selection must expose index, measured, gap, neighbours, coherence and assembly phases");
            var gaps = updates.Where(update => update.Operation == "Check completed gaps").ToArray();
            Check(gaps.First().Completed == 0 && gaps.Last().Completed == 1 && gaps.Last().Total == 1,
                "Completed-gap visibility must report its actual face count");
            Check(updates.Last().Completed == 1 && updates.Last().Total == 1 && text.Count == 0,
                "Counted progress was duplicated as text or assembly completion was lost");
        });
        tests.Run("Concurrent photograph progress is monotonic and rate limited", () =>
        {
            var updates = new List<OperationProgress>();
            var reporter = new PhotographSelectionProgress(null, updates.Add);
            reporter.Start(PhotographSelectionPhase.CheckMeasuredVisibility, 100000);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Parallel.For(0, 100000, _ => reporter.Increment());
            reporter.Complete();
            Check(updates.Count <= 2 + Math.Ceiling(clock.Elapsed.TotalSeconds * 8), "Photo selection emitted per-face progress spam");
            Check(updates.Select(update => update.Completed).SequenceEqual(updates.Select(update => update.Completed).Order()),
                "Parallel photo progress moved backwards");
            Check(updates.Last().Completed == 100000, "Parallel progress lost completed faces");
        });
        tests.Run("Photograph detail is independent of supporting depth-map resolution", () =>
        {
            var project = new ProjectData
            {
                Images =
                [
                    new Photo { Id = "small", Width = 100, Height = 100, FocalPixels = 100 },
                    new Photo { Id = "large", Width = 400, Height = 400, FocalPixels = 400 }
                ]
            };
            var scene = new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "small" }, new CameraPose { ImageId = "large" }]
            };
            var maps = new[] { Map("small", 100, 10), Map("large", 100, 10) };
            var mesh = Triangle();
            var selected = meshes.AssignCameras(project, scene, maps, mesh, default);
            Check(selected.SourceImages.Single() == "large", "Same depth resolution must not hide a four-times finer photo sampling grid");

            maps[1] = Map("large", 50, 10);
            selected = meshes.AssignCameras(project, scene, maps, mesh, default);
            Check(selected.SourceImages.Single() == "large", "Reducing depth-map size cannot reduce the texture-photo score");
        });

        tests.Run("Close photographs win when they resolve more of a visible surface", () =>
        {
            var project = new ProjectData
            {
                Images = [new Photo { Id = "far", Width = 100, Height = 100, FocalPixels = 100 },
                    new Photo { Id = "close", Width = 100, Height = 100, FocalPixels = 100 }]
            };
            var scene = new ReconstructionScene
            {
                Cameras = [new CameraPose { ImageId = "far" }, new CameraPose { ImageId = "close", Centre = [0, 0, 5] }]
            };
            var maps = new[] { Map("far", 100, 10), Map("close", 100, 5) };
            var selected = meshes.AssignCameras(project, scene, maps, Triangle(), default);
            Check(selected.SourceImages.Single() == "close", "The closer photograph supplies four times as many source pixels");

            Array.Fill(maps[1].Depth, 2f);
            selected = meshes.AssignCameras(project, scene, maps, Triangle(), default);
            Check(selected.SourceImages.Single() == "far", "Higher resolution cannot override measured foreground occlusion");
        });

        tests.Run("Seam smoothing cannot replace a detailed photograph with a coarse neighbour", () =>
        {
            var candidates = new List<FaceViewCandidate>
            {
                new(0, 100, 100), new(1, 90, 81), new(2, 80, 80), new(3, 60, 25)
            };
            FaceViewSelection.RetainDetail(candidates);
            Check(candidates.Select(candidate => candidate.View).SequenceEqual([0, 1]),
                "Retain at least 90% linear resolution before graph-cut seam optimisation");
        });

        tests.Run("Removing floating islands before photo assignment releases valid source views", () =>
        {
            var project = new ProjectData { Images = [new Photo { Id = "photo", Width = 100, Height = 100, FocalPixels = 50 }] };
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "photo" }] };
            var map = Map("photo", 100, 10);
            var mesh = Triangle();
            mesh.Vertices = [.. mesh.Vertices, [-.2, -.4, 5], [.2, -.4, 5], [0, 0, 5]];
            mesh.Faces.Add([3, 4, 5]);
            var views = MeshDepthViews.Build(project, scene, [map]);
            var before = FaceViewSelection.Select(mesh, views, project.Images.ToDictionary(photo => photo.Id), default);
            Check(before[0] < 0, "The floating foreground triangle really blocks the source view");
            var trimmed = SurfaceIslandTrimmer.Trim(mesh, IslandTrimMode.Main, .1, default).Surface;
            var after = meshes.AssignCameras(project, scene, [map], trimmed, default, retainUnobserved: true);
            Check(after.Faces.Count == 1 && after.SourceImages.Single() == "photo", "Assignment must use the final surviving geometry");
        });

        tests.Run("Photographic coverage reports surface area separately from triangle counts", () =>
        {
            var mesh = Triangle();
            mesh.Vertices = [.. mesh.Vertices, [-2, -2, 20], [2, -2, 20], [0, 2, 20]];
            mesh.Faces.Add([3, 4, 5]);
            mesh.SourceImages = ["", "photo"];
            var coverage = SurfacePhotographCoverage.Measure(mesh, default);
            Check(coverage.InferredFaces == 1 && coverage.Faces == 2, "Half the triangles have inferred colour");
            Check(Math.Abs(coverage.InferredAreaPercent - 20) < 1e-10, "Only one fifth of the surface area has inferred colour");
        });
    }

    private Surface Triangle() => new()
    {
        Vertices = [[-1, -1, 10], [1, -1, 10], [0, 1, 10]],
        Faces = [[0, 1, 2]]
    };

    private DepthMap Map(string id, int size, float depth) => new()
    {
        ImageId = id,
        Width = size,
        Height = size,
        Depth = Enumerable.Repeat(depth, size * size).ToArray()
    };

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
