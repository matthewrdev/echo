using Echo.Geometry;
using Echo.Imaging;
using Echo.Models;
using Echo.Pipeline.Texture;
using Echo.Projects;
using Echo.Texturing;
using Echo.Texturing.Charts;
using Echo.Texturing.Layout;
using SkiaSharp;

namespace Echo.Tests;

public sealed class TextureChartSeamTests
{
    private readonly ITexturePatchBuilder builder;
    private readonly ITextureLayoutStore layouts;
    private readonly ITextureBaker baker;
    private readonly IProjectStoreFactory stores;
    private readonly IRasterImageService images;

    public TextureChartSeamTests(ITexturePatchBuilder builder, ITextureLayoutStore layouts, ITextureBaker baker,
        IProjectStoreFactory stores, IRasterImageService images)
    {
        this.builder = builder;
        this.layouts = layouts;
        this.baker = baker;
        this.stores = stores;
        this.images = images;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Joint solving welds the entire shared boundary without mutating input charts", () =>
        {
            var mesh = Grid();
            var geometry = new TextureChartGeometry(mesh, default);
            var patches = PlanarHalves(geometry);
            var original = patches.SelectMany(patch => patch.Coordinates.Values.SelectMany(point => point)).ToArray();
            var originalTriangles = patches.SelectMany(patch => patch.Triangles.SelectMany(triangle => triangle)).ToArray();
            TexturePatch? Solve() => TextureChartJointSolver.Join(geometry, patches[0], patches[1], new TextureLinearSystem(0),
                false, new TextureChartDiagnostics(), default, backend: ComputeBackend.Cpu);
            var joined = Solve();
            Check(joined != null, "Two mildly warped maps can be jointly solved");
            Check(joined!.Coordinates.Count == mesh.Vertices.Count, "Every shared boundary vertex is identified, not only one edge");
            Check(joined.Faces.Order().SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)), "Joint solving retains every source face once");
            Check(original.SequenceEqual(patches.SelectMany(patch => patch.Coordinates.Values.SelectMany(point => point))),
                "Joint solving leaves both original maps unchanged");
            Check(originalTriangles.SequenceEqual(patches.SelectMany(patch => patch.Triangles.SelectMany(triangle => triangle))),
                "Joint solving leaves both original UV topologies unchanged");
            var repeated = Solve();
            Check(repeated != null && joined.Coordinates.Values.SelectMany(point => point)
                .SequenceEqual(repeated.Coordinates.Values.SelectMany(point => point)), "Identical inputs produce identical joint coordinates");
            CheckCorners(mesh, joined);
        });
        tests.Run("Joint solving preserves existing internal cylinder cuts", () =>
        {
            var mesh = Ring(false);
            var geometry = new TextureChartGeometry(mesh, default);
            var patches = new List<TexturePatch>();
            for (var half = 0; half < 2; half++)
            {
                var faces = Enumerable.Range(half * 512, 512).ToList();
                var sources = faces.SelectMany(face => mesh.Faces[face]).Distinct().ToArray();
                var keys = sources.Select((source, index) => new KeyValuePair<int, int>(source, index)).ToDictionary();
                var triangles = faces.Select(face => mesh.Faces[face].Select(source => keys[source]).ToArray()).ToList();
                var chart = new TextureChartMesh(sources.Select(source => new V3(mesh.Vertices[source])).ToArray(),
                    triangles, sources, faces.Sum(face => geometry.Areas[face]));
                var coordinates = sources.SelectMany(source => new[] { source % 33 * 2 * Math.Sin(Math.PI / 32), source / 33 * .25 }).ToArray();
                Check(TextureChartValidation.Accept(chart, coordinates, default), "Each half has a valid pre-existing longitudinal cut");
                patches.Add(TextureChartPatch.Create(chart, faces, coordinates));
            }

            var joined = TextureChartJointSolver.Join(geometry, patches[0], patches[1], new TextureLinearSystem(0),
                false, new TextureChartDiagnostics(), default, backend: ComputeBackend.Cpu);
            Check(joined != null && joined.Faces.Count == mesh.Faces.Count, "The two cut cylinder sections form one island");
            Check(joined!.SourceVertices.Values.Select(source => geometry.WeldedVertices[source]).Distinct().Count() < joined.Coordinates.Count,
                "Joint solving retains distinct UV identities across the longitudinal cut");
            CheckCorners(mesh, joined);
        });
        tests.Run("Joint solving respects every hard allocation edge and honours cancellation", () =>
        {
            var mesh = Grid();
            mesh.SourceImages = Enumerable.Range(0, mesh.Faces.Count).Select(face => face % 40 < 20 ? "photo" : "").ToArray();
            var sources = mesh.SourceImages.ToArray();
            var geometry = new TextureChartGeometry(mesh, default);
            var patches = PlanarHalves(geometry);
            foreach (var group in new[] { 1, 2, 4 })
            {
                var groups = Enumerable.Range(0, mesh.Faces.Count).Select(face => face % 40 < 20 ? 0 : group).ToArray();
                var separated = TextureChartJointMerger.Merge(geometry, patches, groups, default,
                    new TextureChartDiagnostics(), false, null, backend: ComputeBackend.Cpu);
                Check(separated.Count == 2, "Allocation, vegetation and priority boundaries remain separate");
            }

            var mixed = new int[mesh.Faces.Count];
            mixed[21] = 1;
            var blocked = TextureChartJointMerger.Merge(geometry, patches, mixed, default,
                new TextureChartDiagnostics(), false, null, backend: ComputeBackend.Cpu);
            Check(blocked.Count == 2, "One conflicting shared edge blocks a pair even when other edges match");
            Check(mesh.SourceImages.SequenceEqual(sources), "Joint decisions never alter colour provenance");
            var cancelled = new CancellationToken(true);
            Expect<OperationCanceledException>(() => TextureChartJointMerger.Merge(geometry, patches, null, cancelled,
                new TextureChartDiagnostics(), false, null));
            Expect<OperationCanceledException>(() => TextureChartJointSolver.Join(geometry, patches[0], patches[1],
                new TextureLinearSystem(0), false, new TextureChartDiagnostics(), cancelled));
        });
        tests.Run("Joint solving is configurable and can grow beyond the stitch growth limit", () =>
        {
            var mesh = Grid();
            var project = Project();
            project.Settings.TextureChartFaces = 64;
            project.Settings.TextureJointSolve = false;
            TextureChartReport? originalReport = null;
            var original = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: report => originalReport = report);
            Check(original.Count > 1 && originalReport!.Attempts.All(attempt => attempt.Phase != "joint"),
                "The disabled option retains the existing bounded stitch/growth path");
            project.Settings.TextureJointSolve = true;
            TextureChartReport? joinedReport = null;
            var joined = builder.Build(project, new ReconstructionScene(), mesh, default,
                chartReport: report => joinedReport = report);
            Check(joined.Count == 1 && joinedReport!.Attempts.Any(attempt => attempt.Phase == "joint"),
                "The enabled option jointly solves the remaining compatible islands");
            Check(joined[0].Faces.Order().SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)), "The additional pass preserves complete coverage");
        });
        tests.Run("Stitching cylinder charts retains an open seam and preserves the input maps", () =>
        {
            var mesh = Ring(false);
            var geometry = new TextureChartGeometry(mesh, default);
            var patches = new List<TexturePatch>();
            for (var side = 0; side < 2; side++)
            {
                var faces = Enumerable.Range(0, mesh.Faces.Count).Where(face => face / 2 % 32 / 16 == side).ToList();
                var chart = new TextureChartMesh(geometry, faces);
                var coordinates = new double[chart.Points.Length * 2];
                for (var vertex = 0; vertex < chart.Points.Length; vertex++)
                {
                    var source = chart.SourceVertices[vertex];
                    coordinates[vertex * 2] = source % 33 * 2 * Math.Sin(Math.PI / 32);
                    coordinates[vertex * 2 + 1] = source / 33 * .25;
                }

                Check(TextureChartValidation.Accept(chart, coordinates, default), "Each half-cylinder has a valid isometric map");
                patches.Add(TextureChartPatch.Create(chart, faces, coordinates));
            }

            var original = patches.SelectMany(patch => patch.Coordinates.Values.SelectMany(point => point)).ToArray();
            var joined = TextureChartStitcher.Join(geometry, patches[0], patches[1], default, false,
                new TextureChartDiagnostics(), "test");
            Check(joined != null && joined.Faces.Count == mesh.Faces.Count, "Both curved halves form one validated island");
            Check(joined!.SourceVertices.Values.Select(source => geometry.WeldedVertices[source]).Distinct().Count() < joined.Coordinates.Count,
                "The cylinder retains distinct UV vertices along its open seam");
            Check(original.SequenceEqual(patches.SelectMany(patch => patch.Coordinates.Values.SelectMany(point => point))),
                "Trying a merged map never mutates either source chart");
            for (var face = 0; face < joined.Faces.Count; face++)
            {
                for (var corner = 0; corner < 3; corner++)
                {
                    var source = mesh.Faces[joined.Faces[face]][corner];
                    var mapped = joined.SourceVertex(joined.Triangles[face][corner]);
                    Check(mesh.Vertices[source].SequenceEqual(mesh.Vertices[mapped]), "Stitching preserves every original geometric corner");
                }
            }
        });
        tests.Run("Connected cylinders and handles open UV seams without losing source faces", () =>
        {
            foreach (var torus in new[] { false, true })
            {
                var mesh = Ring(torus);
                var geometry = new TextureChartGeometry(mesh, default);
                var chart = new TextureChartMesh(geometry, Enumerable.Range(0, mesh.Faces.Count).ToArray());
                var cut = TextureChartCutter.Cut(chart, default);
                Check(cut != null && cut.BoundaryLoops.Length == 1, "A connected cut chart has one simple boundary");
                Check(cut!.Points.Length > chart.Points.Length && cut.Triangles.Count == mesh.Faces.Count, "Cuts duplicate UV vertices, not triangles");
                var patches = builder.Build(Project(), new ReconstructionScene(), mesh, default);
                Check(patches.Count == 1, $"Expected one {(torus ? "torus" : "cylinder")} island; got {patches.Count}");
                var patch = patches.Single();
                Check(patch.SourceVertices.Values.Distinct().Count() < patch.Coordinates.Count, "At least one geometric vertex has distinct UV identities");
                Check(patch.Faces.Order().SequenceEqual(Enumerable.Range(0, mesh.Faces.Count)), "Every source face survives exactly once");
                for (var face = 0; face < patch.Faces.Count; face++)
                {
                    for (var corner = 0; corner < 3; corner++)
                    {
                        var source = mesh.Faces[patch.Faces[face]][corner];
                        var mapped = patch.SourceVertex(patch.Triangles[face][corner]);
                        Check(mesh.Vertices[source].SequenceEqual(mesh.Vertices[mapped]), "UV corners retain their geometric positions");
                    }
                }
            }
        });
        tests.Run("A steep cone opens an interior dart instead of fragmenting its disk", () =>
        {
            var mesh = new Surface { Vertices = [[0, 0, 8]] };
            for (var index = 0; index < 32; index++)
            {
                var angle = index * Math.PI / 16;
                mesh.Vertices.Add([Math.Cos(angle), Math.Sin(angle), 0]);
                mesh.Faces.Add([0, index + 1, (index + 1) % 32 + 1]);
                mesh.SourceImages.Add("photo");
            }

            var patches = builder.Build(Project(), new ReconstructionScene(), mesh, default);
            Check(patches.Count == 1, "A developable cone should remain one island");
            Check(patches[0].Coordinates.Count > mesh.Vertices.Count, "The disk opens a real internal UV seam");
        });
        tests.Run("Distortion cuts preserve two connected children instead of isolated scraps", () =>
        {
            var mesh = Grid();
            var geometry = new TextureChartGeometry(mesh, default);
            var faces = Enumerable.Range(0, mesh.Faces.Count).ToList();
            var chart = new TextureChartMesh(geometry, faces);
            var coordinates = new double[chart.Points.Length * 2];
            for (var vertex = 0; vertex < chart.Points.Length; vertex++)
            {
                var point = chart.Points[vertex];
                coordinates[vertex * 2] = point.X == 10 ? 9.01 : point.X;
                coordinates[vertex * 2 + 1] = point.Y;
            }

            var scores = TextureChartDistortion.Measure(chart, coordinates, default);
            Check(scores.Count(score => score > 1) == 40, "Locate the stretched strip without treating unaffected faces as defects");
            var parts = TextureChartSplitter.Split(geometry, chart, faces, coordinates, default);
            Check(parts.Count == 2 && parts.All(part => part.Count > 16), "A local defect does not create tiny scraps");
            Check(parts.SelectMany(part => part).Order().SequenceEqual(faces), "Children cover every face once");
            Check(parts.Min(part => part.Count(face => scores[face] > 1)) == 0, "Keep the distorted strip together instead of cutting blindly through it");
            foreach (var part in parts)
            {
                var remaining = part.ToHashSet();
                var queue = new Queue<int>();
                queue.Enqueue(part[0]);
                remaining.Remove(part[0]);
                while (queue.TryDequeue(out var face))
                {
                    for (var edge = 0; edge < 3; edge++)
                    {
                        var next = geometry.Neighbours[face * 3 + edge];
                        if (remaining.Remove(next))
                        {
                            queue.Enqueue(next);
                        }
                    }
                }

                Check(remaining.Count == 0, "Both children remain connected");
            }
        });
        tests.Run("Allocation boundaries absorb small gaps within a bounded area budget", () =>
        {
            var mesh = Grid();
            mesh.SourceImages = Enumerable.Repeat("photo", mesh.Faces.Count).ToList();
            var gaps = Enumerable.Range(0, 25).Select(index => 31 + index * 30).ToArray();
            foreach (var face in gaps)
            {
                mesh.SourceImages[face] = "";
            }

            var sources = mesh.SourceImages.ToArray();
            var geometry = new TextureChartGeometry(mesh, default);
            var diagnostics = new TextureChartDiagnostics();
            var groups = TextureAllocationGroups.Create(geometry, TextureCompletionBudget.Classify(mesh)!, diagnostics, default);
            Check(diagnostics.PromotedInferredFaces > 0, "Small isolated gaps can join photographic allocation");
            Check(diagnostics.PromotedInferredArea <= (mesh.Faces.Count - gaps.Length) * .5 * .025, "Extra full-density area stays within 2.5 percent of photographic area");
            Check(mesh.SourceImages.SequenceEqual(sources), "Allocation never changes colour provenance");
            Check(groups.Count(value => value) > 0, "The allocation budget can stop before every gap is promoted");
            var strict = builder.Build(Project(), new ReconstructionScene(), mesh, default, boundaryPolicy: TextureChartBoundaryPolicy.Source);
            var allocated = builder.Build(Project(), new ReconstructionScene(), mesh, default);
            Check(allocated.Count < strict.Count, "The default chart builder removes unnecessary gap seams");
        });
        tests.Run("Speckled vegetation labels join neighbouring charts while large regions stay separate", () =>
        {
            var mesh = Grid();
            var vegetation = new bool[mesh.Faces.Count];
            for (var y = 2; y < 8; y++)
            {
                for (var x = 2; x < 8; x++)
                {
                    vegetation[2 * (y * 20 + x)] = true;
                    vegetation[2 * (y * 20 + x) + 1] = true;
                }
            }

            var speckles = new[] { 2 * (15 * 20 + 15), 2 * (4 * 20 + 12) + 1 };
            foreach (var face in speckles)
            {
                vegetation[face] = true;
            }

            var block = Enumerable.Range(0, mesh.Faces.Count).Where(face => vegetation[face] && !speckles.Contains(face)).ToHashSet();
            var compact = new ProjectData { Settings = new Settings { TextureChartFaces = 2048, TextureSize = 256, ComputeBackend = ComputeBackend.Cpu } };
            var patches = builder.Build(compact, new ReconstructionScene(), mesh, default, vegetation);
            foreach (var face in speckles)
            {
                var owner = patches.Single(patch => patch.Faces.Contains(face));
                Check(owner.Vegetation == false && owner.Faces.Count > 1, "A speckled vegetation face joins its rock neighbours' chart");
            }

            Check(patches.Where(patch => patch.Vegetation == true).SelectMany(patch => patch.Faces).ToHashSet().SetEquals(block),
                "The large vegetation region keeps its own vegetation charts");
            Check(TextureVegetationBudget.Apply(patches, vegetation, .5) == patches.Count(patch => patch.Vegetation == true),
                "The vegetation budget follows the smoothed chart class");

            var detailed = builder.Build(Project(), new ReconstructionScene(), mesh, default, vegetation);
            Check(speckles.All(face => detailed.Single(patch => patch.Faces.Contains(face)).Vegetation == true),
                "A larger atlas can afford separate charts for the same speckles");

            var geometry = new TextureChartGeometry(mesh, default);
            var groups = new int[mesh.Faces.Count];
            groups[speckles[0]] = 4;
            groups[speckles[1]] = 2;
            var absorbed = TextureChartLabelSmoothing.Smooth(geometry, groups, 10, default);
            Check(absorbed == 1 && groups[speckles[0]] == 4 && groups[speckles[1]] == 0,
                "Smoothing never crosses painted priority bands");
        });
        tests.Run("Cut UV layouts round-trip and bake both sides of a seam", () =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "echo-cut-layout-" + Guid.NewGuid().ToString("N"));
            var store = stores.Open(directory);
            store.Init("cut layout");
            try
            {
                var mesh = Ring(false);
                var patches = builder.Build(Project(), new ReconstructionScene(), mesh, default);
                Check(patches.Count == 1, "The fixture must exercise an internal cut");
                var patch = patches.Single();
                patch.AtlasBounds = new SKRect(8, 8, 248, 248);
                var scale = 220 / Math.Max(patch.Bounds.Width, patch.Bounds.Height);
                var layout = new TextureLayout { Patches = patches, MinimumAtlasSize = 256, GutterPixels = 4, TexelsPerWorldUnit = scale };
                var path = Path.Combine(directory, "layout.bin");
                layouts.Write(path, layout, default);
                var restored = layouts.Read(path, mesh, default);
                var copy = restored.Patches.Single();
                Check(copy.SourceVertices.OrderBy(entry => entry.Key).SequenceEqual(patch.SourceVertices.OrderBy(entry => entry.Key)), "Source mappings round-trip");
                Check(copy.Triangles.SelectMany(face => face).SequenceEqual(patch.Triangles.SelectMany(face => face)), "UV topology round-trips");
                using var photo = new SKBitmap(64, 64);
                photo.Erase(new SKColor(110, 105, 100));
                images.Save(photo, store.PathFor("photo.png"), SKEncodedImageFormat.Png);
                var project = Project();
                project.Settings.TextureSize = 256;
                project.Settings.TextureReuseIslands = false;
                project.Settings.TextureSuppressSky = false;
                project.Images = [new Photo { Id = "photo", Source = "photo.png", Width = 64, Height = 64, FocalPixels = 32 }];
                var scene = new ReconstructionScene { Cameras = [new CameraPose { ImageId = "photo" }] };
                var result = baker.Bake(store, project, scene, mesh, store.PathFor("texture.jpg"), default, preparedLayout: restored,
                    correctionForCorner: _ => default, writeAtlasVariants: false);
                Check(result.Surface!.Vertices.Count == patch.Coordinates.Count, "Baking retains duplicate seam vertices");
                Check(result.Surface.SourceImages.SequenceEqual(patch.Faces.Select(face => mesh.SourceImages[face])), "Baking retains face provenance");
                for (var face = 0; face < patch.Faces.Count; face++)
                {
                    for (var corner = 0; corner < 3; corner++)
                    {
                        var source = mesh.Vertices[mesh.Faces[patch.Faces[face]][corner]];
                        var baked = result.Surface.Vertices[result.Surface.Faces[face][corner]];
                        Check(source.SequenceEqual(baked), "Baking preserves every geometric corner across the cut");
                    }
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        });
        tests.Run("UV seam operations honour cancellation and reject broken saved topology", () =>
        {
            var mesh = Grid();
            var geometry = new TextureChartGeometry(mesh, default);
            var faces = Enumerable.Range(0, mesh.Faces.Count).ToList();
            var chart = new TextureChartMesh(geometry, faces);
            var cancelled = new CancellationToken(true);
            Expect<OperationCanceledException>(() => TextureChartCutter.Cut(chart, cancelled));
            Expect<OperationCanceledException>(() => TextureChartSplitter.Split(geometry, chart, faces, null, cancelled));
            Expect<OperationCanceledException>(() => TextureAllocationGroups.Create(geometry, new bool[faces.Count], new TextureChartDiagnostics(), cancelled));

            var path = Path.Combine(Path.GetTempPath(), "echo-invalid-cut-layout-" + Guid.NewGuid().ToString("N"));
            try
            {
                var patches = builder.Build(Project(), new ReconstructionScene(), mesh, default);
                var layout = new TextureLayout { Patches = patches };
                layouts.Write(path, layout, default);
                Expect<OperationCanceledException>(() => layouts.Read(path, mesh, cancelled));
                Expect<OperationCanceledException>(() => layouts.Write(path, layout, cancelled));
                Check(layouts.Read(path, mesh, default).Patches.Count == patches.Count, "Cancelled writes preserve the previous checkpoint");
                foreach (var label in new bool?[] { null, false, true })
                {
                    patches[0].Vegetation = label;
                    patches[0].Inferred = label;
                    layouts.Write(path, layout, default);
                    var restored = layouts.Read(path, mesh, default).Patches[0];
                    Check(restored.Vegetation == label && restored.Inferred == label, "Allocation labels round-trip including unknown");
                }

                var original = patches[0].Triangles[0][0];
                patches[0].Triangles[0][0] = int.MaxValue;
                layouts.Write(path, layout, default);
                Expect<InvalidDataException>(() => layouts.Read(path, mesh, default));
                patches[0].Triangles[0][0] = original;
                patches[0].SourceVertices[original] = mesh.Vertices.Count - 1;
                layouts.Write(path, layout, default);
                Expect<InvalidDataException>(() => layouts.Read(path, mesh, default));
            }
            finally
            {
                File.Delete(path);
            }
        });
        tests.Run("Legacy UV layouts still read with geometric vertex keys", () =>
        {
            var path = Path.Combine(Path.GetTempPath(), "echo-legacy-layout-" + Guid.NewGuid().ToString("N"));
            try
            {
                var mesh = new Surface { Vertices = [[0, 0, 0], [1, 0, 0], [0, 1, 0]], Faces = [[0, 1, 2]] };
                using (var writer = new BinaryWriter(File.Create(path)))
                {
                    writer.Write(0x31594c54);
                    writer.Write(256);
                    writer.Write(4);
                    writer.Write(0);
                    writer.Write(1d);
                    writer.Write(1d);
                    writer.Write(1);
                    writer.Write(0);
                    for (var i = 0; i < 8; i++)
                    {
                        writer.Write(0f);
                    }
                    writer.Write(1);
                    writer.Write(0);
                    writer.Write(3);
                    for (var vertex = 0; vertex < 3; vertex++)
                    {
                        writer.Write(vertex);
                        writer.Write(mesh.Vertices[vertex][0]);
                        writer.Write(mesh.Vertices[vertex][1]);
                    }
                }
                var patch = layouts.Read(path, mesh, default).Patches.Single();
                Check(patch.Triangles.Single().SequenceEqual(new[] { 0, 1, 2 }) && patch.SourceVertex(2) == 2, "Legacy identity mapping remains valid");
            }
            finally
            {
                File.Delete(path);
            }
        });
    }

    private ProjectData Project() => new() { Settings = new Settings { TextureChartFaces = 2048, TextureSize = 8192, ComputeBackend = ComputeBackend.Cpu } };

    private List<TexturePatch> PlanarHalves(TextureChartGeometry geometry)
    {
        var patches = new List<TexturePatch>();
        for (var half = 0; half < 2; half++)
        {
            var faces = Enumerable.Range(0, geometry.Surface.Faces.Count).Where(face => face % 40 / 20 == half).ToList();
            var chart = new TextureChartMesh(geometry, faces);
            var coordinates = chart.Points.SelectMany(point => new[]
            {
                point.X + (half == 0 ? 0 : .12 * Math.Sin(point.Y)), point.Y
            }).ToArray();
            Check(TextureChartValidation.Accept(chart, coordinates, default), "Both slightly warped planar halves start valid");
            patches.Add(TextureChartPatch.Create(chart, faces, coordinates));
        }

        return patches;
    }

    private void CheckCorners(Surface mesh, TexturePatch patch)
    {
        for (var face = 0; face < patch.Faces.Count; face++)
        {
            for (var corner = 0; corner < 3; corner++)
            {
                var original = mesh.Faces[patch.Faces[face]][corner];
                var mapped = patch.SourceVertex(patch.Triangles[face][corner]);
                Check(mesh.Vertices[original].SequenceEqual(mesh.Vertices[mapped]), "Joint solving preserves every original geometric corner");
            }
        }
    }

    private Surface Ring(bool torus)
    {
        const int columns = 32;
        const int rows = 16;
        var mesh = new Surface();
        for (var y = 0; y <= rows; y++)
        {
            var minor = 2 * Math.PI * (y % rows) / rows;
            for (var x = 0; x <= columns; x++)
            {
                var angle = 2 * Math.PI * (x % columns) / columns;
                var radius = torus ? 3 + .5 * Math.Cos(minor) : 1;
                mesh.Vertices.Add([radius * Math.Cos(angle), torus ? .5 * Math.Sin(minor) : 4d * y / rows, 10 + radius * Math.Sin(angle)]);
            }
        }
        for (var y = 0; y < rows; y++)
        {
            for (var x = 0; x < columns; x++)
            {
                var a = y * (columns + 1) + x;
                mesh.Faces.Add([a, a + 1, a + columns + 2]);
                mesh.Faces.Add([a, a + columns + 2, a + columns + 1]);
                mesh.SourceImages.Add("photo");
                mesh.SourceImages.Add("photo");
            }
        }
        return mesh;
    }

    private Surface Grid()
    {
        var mesh = new Surface();
        for (var y = 0; y <= 20; y++)
        {
            for (var x = 0; x <= 20; x++)
            {
                mesh.Vertices.Add([x, y, 0]);
            }
        }
        for (var y = 0; y < 20; y++)
        {
            for (var x = 0; x < 20; x++)
            {
                var a = y * 21 + x;
                mesh.Faces.Add([a, a + 1, a + 22]);
                mesh.Faces.Add([a, a + 22, a + 21]);
            }
        }
        return mesh;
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

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
