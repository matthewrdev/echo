using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Repair;
using Echo.Meshing.Visibility;
using Echo.Meshing;
using Echo.Models;

namespace Echo.Tests;

public sealed class FinalHoleRepairTests
{
    private readonly IMeshBuilder meshes;
    private readonly ISurfaceDetailRefitter refitter;

    public FinalHoleRepairTests(IMeshBuilder meshes, ISurfaceDetailRefitter refitter)
    {
        this.meshes = meshes;
        this.refitter = refitter;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Detail refitting recovers an observed interior without moving the scan boundary", () =>
        {
            var mesh = new Surface
            {
                Vertices = [[-1, -1, 0], [1, -1, 0], [1, 1, 0], [-1, 1, 0], [0, 0, 0]],
                Faces = [[0, 1, 4], [1, 2, 4], [2, 3, 4], [3, 0, 4]],
                SourceImages = ["first", "second", "third", "fourth"]
            };
            var observed = new Surface
            {
                Vertices = mesh.Vertices.Select(point => new[] { point[0], point[1], .2 }).ToArray(),
                Faces = mesh.Faces
            };
            var result = refitter.Refit(mesh, observed, .3, default);
            Check(Math.Abs(result.Vertices[4][2] - .2) < 1e-8 && mesh.Vertices[4][2] == 0,
                "Only the result's interior moves to the observed height");
            Check(result.Vertices.Take(4).Zip(mesh.Vertices).All(pair => pair.First.SequenceEqual(pair.Second)),
                "The scan boundary stays fixed");
            Check(result.Faces.SequenceEqual(mesh.Faces) && result.SourceImages.SequenceEqual(mesh.SourceImages),
                "Refitting preserves face connectivity and photograph assignments");
            var tooFar = refitter.Refit(mesh, observed, .1, default);
            Check(tooFar.Vertices[4][2] == 0, "An observation outside the distance limit leaves the coarse surface intact");
        });
        tests.Run("Curved cave gaps use bounded inference without moving measured rock at different scales", () =>
        {
            foreach (var scale in new[] { .001, 1.0, 1000.0 })
            {
                var surface = CurvedRing(scale);
                var vertices = surface.Vertices.Select(point => point.ToArray()).ToArray();
                var faces = surface.Faces.Select(face => face.ToArray()).ToArray();
                var project = new ProjectData { Settings = new Settings { MeshCompleteSurface = false } };
                Check(meshes.RepairFinalHoles(project, new ReconstructionScene(), [], surface, .1 * scale, default).AddedFaces == 0,
                    "Turning off inference preserves the original conservative repair policy");
                project.Settings.MeshCompleteSurface = true;
                var repair = meshes.RepairFinalHoles(project, new ReconstructionScene(), [], surface, .1 * scale, default);
                Check(repair.RepairedHoles == 1 && repair.AddedFaces == 2,
                    "A bounded curved hole closes even when its interior has no measured depth");
                Check(surface.Vertices.Select((point, index) => point.SequenceEqual(vertices[index])).All(equal => equal)
                    && surface.Faces.Take(faces.Length).Select((face, index) => face.SequenceEqual(faces[index])).All(equal => equal),
                    "All measured vertex coordinates and triangles remain exactly fixed");
                Check(SurfaceBoundaryLoops.Find(surface, default).Count() == 1,
                    "The exterior scan boundary stays open");
            }
        });
        tests.Run("Explicit closure fills a folded interior boundary while preserving each scan perimeter", () =>
        {
            var surface = FoldedRing();
            var second = FoldedRing();
            var offset = surface.Vertices.Count;
            foreach (var point in second.Vertices)
            {
                surface.Vertices.Add([point[0] + 20, point[1], point[2]]);
            }

            foreach (var face in second.Faces)
            {
                surface.Faces.Add(face.Select(vertex => vertex + offset).ToArray());
            }

            var originalFaces = surface.Faces.Count;
            var originalVertices = surface.Vertices.Select(point => point.ToArray()).ToArray();
            var project = new ProjectData { Settings = new Settings { MeshCloseInteriorHoles = false } };
            Check(meshes.RepairFinalHoles(project, new ReconstructionScene(), [], surface, .1, default).RepairedHoles == 0,
                "The surrounding fold rejects these holes under the conservative orientation policy");
            project.Settings.MeshCloseInteriorHoles = true;
            using var original = new SurfaceTriangleIndex(surface, default);
            var repaired = meshes.RepairFinalHoles(project, new ReconstructionScene(), [], surface, .1, default);
            Check(repaired.RepairedHoles == 2 && repaired.AddedFaces == 4,
                "Explicit closure fills both inward-facing gaps");
            var boundaries = SurfaceBoundaryLoops.Find(surface, default).ToArray();
            Check(boundaries.Length == 2 && boundaries.All(boundary => boundary.Vertices.All(vertex => vertex % 12 < 4)),
                "Each disconnected scan retains its own outside perimeter");
            Check(surface.Vertices.Take(originalVertices.Length).Select((point, index) => point.SequenceEqual(originalVertices[index])).All(equal => equal),
                "Closing folded boundaries does not move measured vertices");
            Check(repaired.InferredSurface?.Faces.Count == repaired.AddedFaces,
                "The invented geometry is retained independently for later photographic masking");
            Check(surface.Faces.Skip(originalFaces).All(face => !original.Intersects(new SurfaceTriangle(
                new V3(surface.Vertices[face[0]]), new V3(surface.Vertices[face[1]]), new V3(surface.Vertices[face[2]])))),
                "The new faces do not cross the measured folded collar");
        });
        tests.Run("Invented faces reject background photographs even when missing depth permits ordinary fallback", () =>
        {
            var project = new ProjectData();
            project.Images.Add(new Photo { Id = "photo", Width = 100, Height = 100, FocalPixels = 100 });
            var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "photo" }] };
            var maps = new[] { new DepthMap { ImageId = "photo", Width = 100, Height = 100, Depth = new float[10000] } };
            var geometry = new Surface
            {
                Vertices = [[-2, -2, 10], [2, -2, 10], [2, 2, 10], [-2, 2, 10]],
                Faces = [[0, 1, 2], [0, 2, 3]]
            };
            var fallback = meshes.AssignCameras(project, scene, maps, geometry, default, retainUnobserved: true);
            Check(fallback.SourceImages.All(source => source == "photo"),
                "The fixture allows photographic fallback when no depth observations exist");
            using var context = new MeshDepthContext(project, scene, maps)
            {
                InferredSurface = SurfaceInferredRegions.Capture(geometry, 1, default)
            };
            var repaired = meshes.AssignCameras(project, scene, maps, geometry, default, retainUnobserved: true, depthContext: context);
            Check(repaired.SourceImages.SequenceEqual(new[] { "photo", "" }),
                "Only the invented face uses boundary colour; its measured neighbour retains the photograph");
            Check(repaired.Faces.Count == geometry.Faces.Count,
                "Rejecting an unrelated photograph does not remove the filled surface");

            Array.Fill(maps[0].Depth, 10f);
            var verified = meshes.AssignCameras(project, scene, maps, geometry, default, retainUnobserved: true, depthContext: context);
            Check(verified.SourceImages.All(source => source == "photo"),
                "A completed face keeps real photographic detail when measured depth verifies its surface");
        });
        tests.Run("Curved inference preserves real cave openings and rejects deep folds", () =>
        {
            var project = new ProjectData { Settings = new Settings { MeshCloseInteriorHoles = false } };
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            for (var index = 0; index < 3; index++)
            {
                var id = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                project.Images.Add(new Photo { Id = id, Width = 100, Height = 100, FocalPixels = 100 });
                scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [(index - 1) * .1, 0, 0] });
                maps.Add(new DepthMap { ImageId = id, Width = 100, Height = 100, Depth = Enumerable.Repeat(12f, 10000).ToArray() });
            }

            Check(meshes.RepairFinalHoles(project, scene, maps, CurvedRing(1), .1, default).AddedFaces == 0,
                "Three independent views through an opening prevent a curved cap");
            var folded = CurvedRing(1);
            folded.Vertices[4][2] = 8;
            folded.Vertices[6][2] = 8;
            Check(meshes.RepairFinalHoles(project, new ReconstructionScene(), [], folded, .1, default).AddedFaces == 0,
                "A deep fold cannot be flattened into a local hole patch");
            Expect<ArgumentException>(() => SurfaceHoleRepair.Fill(CurvedRing(1), .1, default, allowCurvedInference: true));
        });
        tests.Run("Final repair closes internal gaps without moving the surface or capping the scan perimeter", () =>
        {
            var surface = Ring();
            var originalVertices = surface.Vertices.Select(point => point.ToArray()).ToArray();
            var result = meshes.RepairFinalHoles(new ProjectData(), new ReconstructionScene(), [], surface, .25, default);
            Check(result.RepairedHoles == 1 && result.AddedFaces == 2, "The enclosed square receives one complete patch");
            Check(surface.Faces.Count == 10 && SurfaceBoundaryLoops.Find(surface, default).Count() == 1,
                "Only the outer scan perimeter remains open");
            Check(surface.Vertices.Count == originalVertices.Length
                && surface.Vertices.Select((point, index) => point.SequenceEqual(originalVertices[index])).All(equal => equal),
                "Repair reuses the boundary and preserves the measured geometry");
            Check(surface.SourceImages.Count == 0, "Repair happens before texture photograph assignment");
            Check(meshes.RepairFinalHoles(new ProjectData(), new ReconstructionScene(), [], surface, .25, default).AddedFaces == 0,
                "A repeated final pass does not duplicate the cap");
        });
        tests.Run("Completion repairs large enclosed gaps independently of fusion resolution", () =>
        {
            foreach (var voxelSize in new[] { .01, .001 })
            {
                var surface = CurvedRing(1);
                var originalVertices = surface.Vertices.Select(point => point.ToArray()).ToArray();
                var project = new ProjectData();
                var result = meshes.RepairFinalHoles(project, new ReconstructionScene(), [], surface, voxelSize, default);
                Check(result.RepairedHoles == 1 && result.AddedFaces == 2,
                    "Completion fills a curved gap beyond the former 24-voxel radius and six-voxel deviation limits");
                Check(SurfaceBoundaryLoops.Find(surface, default).Count() == 1,
                    "The outer scan boundary remains open");
                Check(surface.Vertices.Select((point, index) => point.SequenceEqual(originalVertices[index])).All(equal => equal),
                    "Large patches preserve every measured vertex");
            }

            var limited = new ProjectData { Settings = new Settings { MeshMaximumHoleRadius = .5 } };
            Check(meshes.RepairFinalHoles(limited, new ReconstructionScene(), [], Ring(), .01, default).AddedFaces == 0,
                "A user-specified radius limits closure in metres");
            limited.Settings.MeshMaximumHoleRadius = 1;
            Check(meshes.RepairFinalHoles(limited, new ReconstructionScene(), [], Ring(), .01, default).RepairedHoles == 1,
                "A gap inside the chosen limit closes");
            foreach (var invalid in new[] { -1, double.NaN, double.PositiveInfinity })
            {
                Expect<EchoException>(() => new Settings { MeshMaximumHoleRadius = invalid }.Validate());
            }

            Expect<ArgumentException>(() => SurfaceHoleRepair.Fill(Ring(), .01, default, allowLargeInference: true));
        });
        tests.Run("Interior closure retries irregular curved gaps without intersecting their surrounding surface", () =>
        {
            var random = new Random(195);
            const int Count = 12;
            var surface = new Surface();
            for (var index = 0; index < Count; index++)
            {
                var angle = 2 * Math.PI * index / Count;
                var radius = .6 + random.NextDouble() * .8;
                var height = (random.NextDouble() - .5) * 1.2;
                surface.Vertices.Add([Math.Cos(angle) * radius, Math.Sin(angle) * radius, height]);
            }

            for (var index = 0; index < Count; index++)
            {
                var point = surface.Vertices[index];
                surface.Vertices.Add([point[0] * 1.2, point[1] * 1.2, point[2] + (random.NextDouble() - .5) * 2]);
            }

            for (var index = 0; index < Count; index++)
            {
                var next = (index + 1) % Count;
                surface.Faces.Add([index, next + Count, index + Count]);
                surface.Faces.Add([index, next, next + Count]);
            }

            using var original = new SurfaceTriangleIndex(surface, default);
            var repair = meshes.RepairFinalHoles(new ProjectData(), new ReconstructionScene(), [], surface, .001, default);
            Check(repair.RepairedHoles == 1 && repair.AddedFaces == Count - 2,
                "The irregular gap closes when the initial curved order stalls and the planar patch crosses the collar");
            Check(SurfaceBoundaryLoops.Find(surface, default).Count() == 1,
                "Only the outer scan boundary remains");
            Check(surface.Faces.Skip(Count * 2).All(face => !original.Intersects(new SurfaceTriangle(
                new V3(surface.Vertices[face[0]]), new V3(surface.Vertices[face[1]]), new V3(surface.Vertices[face[2]])))),
                "The completed patch does not cross the measured collar");
        });
        tests.Run("Final repair respects disabled completion and rejects patches crossing existing geometry", () =>
        {
            var large = Ring();
            var observedOnly = new ProjectData { Settings = new Settings { MeshCompleteSurface = false } };
            Check(meshes.RepairFinalHoles(observedOnly, new ReconstructionScene(), [], large, .01, default).AddedFaces == 0,
                "Large openings remain open when inferred completion is disabled");
            var crossing = Ring();
            crossing.Vertices = [.. crossing.Vertices, [0, -.4, 9], [0, .4, 9], [0, 0, 11]];
            crossing.Faces.Add([8, 9, 10]);
            Check(meshes.RepairFinalHoles(new ProjectData(), new ReconstructionScene(), [], crossing, .25, default).AddedFaces == 0,
                "The cap cannot intersect an existing folded surface");
        });
        tests.Run("Final repair preserves a small opening when multiple depth views prove it is empty space", () =>
        {
            var project = new ProjectData { Settings = new Settings { MeshCloseInteriorHoles = false } };
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            foreach (var id in new[] { "a", "b", "c" })
            {
                project.Images.Add(new Photo { Id = id, Width = 100, Height = 100, FocalPixels = 100 });
                scene.Cameras.Add(new CameraPose { ImageId = id });
                maps.Add(new DepthMap { ImageId = id, Width = 100, Height = 100, Depth = Enumerable.Repeat(12f, 10000).ToArray() });
            }

            var surface = Ring();
            Check(meshes.RepairFinalHoles(project, scene, maps, surface, .25, default).AddedFaces == 0,
                "Hole repair cannot reverse a coherent free-space rejection");
            project.Settings.MeshCloseInteriorHoles = true;
            Check(meshes.RepairFinalHoles(project, scene, maps, Ring(), .01, default).AddedFaces == 0,
                "Explicit closure must not recreate a patch contradicted by measured empty space");
            project.Settings.MeshCloseInteriorHoles = false;
            foreach (var map in maps)
            {
                Array.Fill(map.Depth, 10f);
            }

            Check(meshes.RepairFinalHoles(project, scene, maps, surface, .25, default).RepairedHoles == 1,
                "The same opening closes when measured depths agree with its surface");
        });
        tests.Run("Completed faces need the same three witnesses across the opening", () =>
        {
            var project = new ProjectData();
            project.Settings.ComputeBackend = ComputeBackend.Cpu;
            var scene = new ReconstructionScene();
            var maps = new List<DepthMap>();
            var surface = new Surface { Vertices = [[-2, -2, 10], [2, -2, 10], [0, 2, 10]], Faces = [[0, 1, 2]] };
            // Each camera misses one different part of the triangle.
            foreach (var pixel in new[] { 4350, 3050, 5060, 5040 })
            {
                var id = pixel.ToString(System.Globalization.CultureInfo.InvariantCulture);
                project.Images.Add(new Photo { Id = id, Width = 100, Height = 100, FocalPixels = 100 });
                scene.Cameras.Add(new CameraPose { ImageId = id });
                var map = new DepthMap { ImageId = id, Width = 100, Height = 100, Depth = Enumerable.Repeat(12f, 10000).ToArray() };
                map.Depth[pixel] = 0;
                maps.Add(map);
            }

            Surface Filter() => SurfaceVegetationVisibilityFilter.Filter(surface, project, scene, maps,
                new Dictionary<string, SemanticMap>(), .3, default);
            Check(SurfaceVisibilityFilter.Filter(surface, project, scene, maps, default).Faces.Count == 0,
                "The independent point tests reproduce the original perforation");
            Check(Filter().Faces.Count == 1, "Different camera groups cannot jointly drill through a completed face");
            project.Settings.MeshCloseInteriorHoles = false;
            Check(Filter().Faces.Count == 0, "Disabling interior closure preserves strict visibility");
            project.Settings.MeshCloseInteriorHoles = true;
            foreach (var map in maps)
            {
                Array.Fill(map.Depth, 10.5f);
            }

            Check(Filter().Faces.Count == 1, "A small surface offset within two voxels does not make a through-hole");
            foreach (var map in maps)
            {
                Array.Fill(map.Depth, 12f);
            }

            Check(Filter().Faces.Count == 0, "Continuous views through the face preserve a genuine opening");

            for (var index = 0; index < maps.Count; index++)
            {
                Array.Fill(maps[index].Depth, 12f + index);
            }

            Check(Filter().Faces.Count == 1, "Unrelated depths behind a face cannot confirm a common background");
            Array.Fill(maps[1].Depth, 12f);
            Array.Fill(maps[2].Depth, 12f);
            Check(Filter().Faces.Count == 0, "Three consistent background observations suffice despite an outlier");

            foreach (var map in maps)
            {
                Array.Fill(map.Depth, 12f);
                map.Depth[3030] = 0;
            }

            Check(Filter().Faces.Count == 1, "Missing depth at a corner protects the edge of a shelf");

            foreach (var photo in project.Images)
            {
                photo.FocalPixels = 20;
            }

            foreach (var pose in scene.Cameras)
            {
                pose.Centre = [-20, 0, 0];
            }

            foreach (var map in maps)
            {
                // At this focal length four pixels span two depth units.
                // Keep the background beyond that tolerance in every view.
                Array.Fill(map.Depth, 14f);
            }

            Check(SurfaceVisibilityFilter.Filter(surface, project, scene, maps, default).Faces.Count == 0,
                "Shallow views can satisfy the ordinary empty-space test");
            Check(Filter().Faces.Count == 1, "Cameras looking along a crest cannot drill through it");
        });
        tests.Run("Visibility cleanup requires spatially coherent evidence instead of drilling holes at noisy depth pixels", () =>
        {
            var photo = new Photo { Width = 100, Height = 100, FocalPixels = 100 };
            var views = new List<DepthView>();
            for (var camera = 0; camera < 3; camera++)
            {
                var map = new DepthMap { Width = 100, Height = 100, Depth = Enumerable.Repeat(10f, 10000).ToArray() };
                for (var y = 42; y <= 45; y++)
                {
                    for (var x = 49; x <= 51; x++)
                    {
                        map.Depth[y * 100 + x] = 12;
                    }
                }

                views.Add(new DepthView(photo, new CameraPose(), map));
            }

            var surface = new Surface { Vertices = [[-2, -2, 10], [2, -2, 10], [0, 2, 10]], Faces = [[0, 1, 2]] };
            Check(views.All(view => view.Observe(new V3(0, -2.0 / 3, 10), .01).Distance > 1),
                "All three depth maps disagree at the triangle centre");
            Check(SurfaceVisibilityFilter.Filter(surface, views, .01, default).Faces.Count == 1,
                "A centre-only depth spike does not delete an otherwise supported triangle");
            foreach (var view in views)
            {
                Array.Fill(view.Map.Depth, 12f);
            }

            Check(SurfaceVisibilityFilter.Filter(surface, views, .01, default).Faces.Count == 0,
                "A real sheet in front of the observed cliff is still removed");
        });
        tests.Run("Final repair validates geometry ordering and supports cancellation", () =>
        {
            var project = new ProjectData { Settings = new Settings { MeshCloseInteriorHoles = false } };
            var scene = new ReconstructionScene();
            Expect<OperationCanceledException>(() => meshes.RepairFinalHoles(project, scene, [], Ring(), .25, new CancellationToken(true)));
            Expect<ArgumentOutOfRangeException>(() => meshes.RepairFinalHoles(project, scene, [], Ring(), double.NaN, default));
            var textured = Ring();
            textured.SourceImages = Enumerable.Repeat("photo", textured.Faces.Count).ToList();
            Expect<EchoException>(() => meshes.RepairFinalHoles(project, scene, [], textured, .25, default));
        });
    }

    private Surface Ring() => new()
    {
        Vertices = [[-2, -2, 10], [2, -2, 10], [2, 2, 10], [-2, 2, 10],
            [-.5, -.5, 10], [.5, -.5, 10], [.5, .5, 10], [-.5, .5, 10]],
        Faces = [[0, 1, 5], [0, 5, 4], [1, 2, 6], [1, 6, 5],
            [2, 3, 7], [2, 7, 6], [3, 0, 4], [3, 4, 7]]
    };

    private Surface FoldedRing()
    {
        var surface = new Surface
        {
            Vertices = [[-3, -3, -2], [3, -3, -2], [3, 3, -2], [-3, 3, -2],
                [-.5, -.5, -1], [.5, -.5, -1], [.5, .5, -1], [-.5, .5, -1],
                [-1, -1, 0], [1, -1, 0], [1, 1, 0], [-1, 1, 0]]
        };
        for (var ring = 0; ring < 2; ring++)
        {
            for (var corner = 0; corner < 4; corner++)
            {
                var first = ring * 4 + corner;
                var next = ring * 4 + (corner + 1) % 4;
                surface.Faces.Add([first, next, next + 4]);
                surface.Faces.Add([first, next + 4, first + 4]);
            }
        }

        return surface;
    }

    private Surface CurvedRing(double scale)
    {
        var surface = Ring();
        for (var index = 0; index < surface.Vertices.Count; index++)
        {
            surface.Vertices[index][2] += index % 2 == 0 ? -.3 : .3;
            for (var axis = 0; axis < 3; axis++)
            {
                surface.Vertices[index][axis] *= scale;
            }
        }

        return surface;
    }
}
