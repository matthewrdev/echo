using Echo.Cli;
using Echo.Cli.Commands.Processing;
using Echo.Meshing.Boundary;
using Echo.Geometry;
using Echo.Meshing.Geometry;
using Echo.Meshing.Visibility;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class BoundaryTrimTests
{
    private readonly RunOptionsFixture fixture;
    private readonly IArgumentParser parser;

    public BoundaryTrimTests(RunOptionsFixture fixture, IArgumentParser parser)
    {
        this.fixture = fixture;
        this.parser = parser;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Boundary trim overrides are validated and apply to one run", () =>
        {
            BoundaryTrimMode? Parse(string value) =>
                BoundaryTrimRunOptionParser.Parse(parser.Parse(["run", "start", "--boundary-trim", value]));

            Check(Parse("conservative") == BoundaryTrimMode.Balanced, "Conservative");
            Check(Parse("balanced") == BoundaryTrimMode.Balanced, "Legacy conservative");
            Check(Parse("AGGRESSIVE") == BoundaryTrimMode.Aggressive, "Aggressive");
            Check(Parse("subject") == BoundaryTrimMode.Subject, "Subject");
            Check(Parse("subject-and-surroundings") == BoundaryTrimMode.Guide, "Subject & Surroundings");
            Check(Parse("guide") == BoundaryTrimMode.Guide, "Legacy surroundings");
            Expect<EchoException>(() => Parse("4"));
            Expect<EchoException>(() => parser.Parse(["run", "start", "--boundary-trim"]));
            fixture.Verify(["--boundary-trim", "off"], ["--boundary-trim", "subject"], (first, second) =>
            {
                Check(first.MeshBoundaryTrim == BoundaryTrimMode.Off, "Explicit off");
                Check(second.MeshBoundaryTrim == BoundaryTrimMode.Guide, "New project default restored");
            });
        });

        tests.Run("Boundary trimming preserves clearly observed narrow features and interior holes", () =>
        {
            var mesh = Promontory();
            using var context = Observations(128);
            var result = SurfaceBoundaryTrimmer.Trim(mesh, context, new Settings { MeshBoundaryTrim = BoundaryTrimMode.Balanced }, .05, default);
            Check(ReferenceEquals(result, mesh), "A measured promontory must survive");
        });
        tests.Run("Boundary trimming removes a weak branch without cutting through the body", () =>
        {
            var mesh = Promontory();
            using var context = Observations(88);
            var result = SurfaceBoundaryTrimmer.Trim(mesh, context, new Settings { MeshBoundaryTrim = BoundaryTrimMode.Balanced }, .05, default);
            Check(result.Faces.Count < mesh.Faces.Count, "The weak outer branch survived");
            Check(result.Faces.Count >= 2 * (64 * 44 - 4), "Main body lost measured geometry");
            Check(result.SourceImages.Count == result.Faces.Count && result.SourceImages.All(id => id == "source"),
                "Photographic assignments were lost");
            Check(result.Vertices.All(p => p[1] < 44), "A disconnected branch was left behind");
            Check(result.Vertices.Any(p => p[0] == 1 && p[1] == 1), "The enclosed hole rim was damaged");
        });
        tests.Run("Boundary trimming respects bypass modes and missing depth", () =>
        {
            var mesh = Promontory();
            using var context = Observations(88);
            using var missing = Observations(0);
            var off = new Settings { MeshBoundaryTrim = BoundaryTrimMode.Off };
            var tiled = new Settings { ProcessingKind = ProcessingKind.Lod, MeshBoundaryTrim = BoundaryTrimMode.Balanced };
            Check(ReferenceEquals(mesh, SurfaceBoundaryTrimmer.Trim(mesh, context, off, .05, default)), "Off");
            Check(ReferenceEquals(mesh, SurfaceBoundaryTrimmer.Trim(mesh, context, tiled, .05, default)), "Tiled");
            Check(ReferenceEquals(mesh, SurfaceBoundaryTrimmer.Trim(mesh, missing, new Settings { MeshBoundaryTrim = BoundaryTrimMode.Balanced }, .05, default)), "Unknown");
        });
        tests.Run("Subject continuity preserves an isolated face but opens a coherent contradicted patch", () =>
        {
            var mesh = Promontory();
            var topology = SurfaceTopologyBuilder.Build(mesh, default);
            var reader = new SurfaceGeometryReader(mesh);
            var flags = new byte[mesh.Faces.Count];
            var middle = 64 * 10 * 2 + 40;
            flags[middle] = BoundaryFaceFlags.Remove;
            BoundaryCut.Regularize(reader, topology, flags, 500, 1, default, null);
            Check(flags[middle] == 0, "One contradictory sample perforated a sheet");
            for (var y = 7; y <= 13; y++)
            {
                Array.Fill(flags, BoundaryFaceFlags.Remove, y * 128 + 34, 14);
            }

            BoundaryCut.Regularize(reader, topology, flags, 500, 1, default, null);
            Check(flags[middle] == BoundaryFaceFlags.Remove, "A corroborated opening was sealed");
            Check(flags[middle - 7] == 0, "The cut consumed an uncontradicted neighbour");
        });
        tests.Run("Guide preserves adjacent terrain without admitting remote or unsupported surfaces", () =>
        {
            using var context = WideObservations(3);
            var guide = SubjectObservations.Estimate(context, default, guide: true);
            Check(guide != null && guide.Contains(new V3(180, 0, 100)), "Approach terrain was cut");
            Check(!guide!.Contains(new V3(340, 0, 100)), "Far terrain survived");
            using var missing = Observations(0);
            Check(SubjectObservations.Estimate(missing, default, guide: true) == null, "Empty maps created a subject");
        });
        tests.Run("Off-axis subject support requires three independent photographs", () =>
        {
            using var strong = WideObservations(3);
            using var weak = WideObservations(2);
            var shoulder = new V3(110, 0, 100);
            var kept = SubjectObservations.Estimate(strong, default);
            var clipped = SubjectObservations.Estimate(weak, default);
            Check(kept != null && kept.Contains(shoulder), "The well-observed lateral slab was lost");
            Check(clipped != null && !clipped.Contains(shoulder), "Two cameras extended the boundary");
            Check(!kept!.Contains(new V3(180, 0, 100)), "Unseen terrain survived the extension");
        });
        tests.Run("Subject cropping follows overlapping camera footprints and leaves enclosed holes alone", () =>
        {
            var mesh = Promontory();
            foreach (var vertex in mesh.Vertices)
            {
                if (vertex[1] > 22)
                {
                    vertex[1] += 6 * (vertex[1] - 22);
                }
            }

            var settings = new Settings { MeshBoundaryTrim = BoundaryTrimMode.Subject };
            using var context = Observations(128);
            using var missing = Observations(0);
            var result = SurfaceBoundaryTrimmer.Trim(mesh, context, settings, .05, default);
            Check(result.Vertices.All(v => v[1] < 130), "Distant branch survived");
            Check(result.Vertices.Any(v => v[0] == 1 && v[1] == 1), "Interior rim was cut");
            Check(result.Faces.Count >= 2 * (64 * 44 - 4), "Lost the photographed slab");
            Check(result.SourceImages.Count == result.Faces.Count, "Missing source labels");
            Check(ReferenceEquals(mesh, SurfaceBoundaryTrimmer.Trim(mesh, missing, settings, .05, default)), "Unknown aim");
        });
        tests.Run("Aggressive boundary trimming is shared with phone processing", () =>
        {
            var options = new Echo.Mobile.MobileProcessingSettings { MeshBoundaryTrim = BoundaryTrimMode.Aggressive };
            var settings = new Echo.Mobile.MobileProcessingPolicy().Settings(options);
            Check(settings.MeshBoundaryTrim == BoundaryTrimMode.Aggressive, "Phone ignored explicit trim mode");
            using var context = Observations(88);
            var mesh = Promontory();
            var result = SurfaceBoundaryTrimmer.Trim(mesh, context, settings, .05, default);
            Check(result.Faces.Count < mesh.Faces.Count, "Phone mesh retained the unsupported tip");
        });
        tests.Run("Boundary modes persist while earlier project snapshots retain their perimeter", () =>
        {
            var codec = new ProjectSnapshotCodec();
            var path = Path.GetTempFileName();
            try
            {
                foreach (var mode in Enum.GetValues<BoundaryTrimMode>())
                {
                    using var stream = new MemoryStream();
                    codec.Write(stream, new ProjectData { Settings = new Settings { MeshBoundaryTrim = mode } });
                    File.WriteAllBytes(path, stream.ToArray());
                    Check(codec.Read(path).Settings.MeshBoundaryTrim == mode, "Mode round trip");
                    if (mode != BoundaryTrimMode.Off)
                    {
                        File.WriteAllBytes(path, stream.ToArray()[..^1]);
                    }

                    Check(codec.Read(path).Settings.MeshBoundaryTrim == BoundaryTrimMode.Off, "Legacy snapshot");
                }
            }
            finally
            {
                File.Delete(path);
            }
        });
    }

    private MeshDepthContext WideObservations(int fullViews)
    {
        var project = new ProjectData();
        var scene = new ReconstructionScene();
        var maps = new List<DepthMap>();
        for (var i = 0; i < 4; i++)
        {
            var id = $"wide{i}";
            project.Images.Add(new Photo { Id = id, Width = 256, Height = 128, FocalPixels = 100 });
            scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [i - 2, 0, 0], FocalPixels = 100 });
            var samples = new float[256 * 128];
            for (var row = 0; row < 128; row++)
            {
                Array.Fill(samples, 100f, row * 256, i < fullViews ? 256 : 176);
            }

            maps.Add(new DepthMap { ImageId = id, Width = 256, Height = 128, Depth = samples });
        }

        return new MeshDepthContext(project, scene, maps);
    }

    private MeshDepthContext Observations(int rows)
    {
        var project = new ProjectData();
        var scene = new ReconstructionScene();
        var maps = new List<DepthMap>();
        foreach (var x in new[] { -1, 0, 1 })
        {
            var id = $"camera{x}";
            project.Images.Add(new Photo { Id = id, Width = 128, Height = 128, FocalPixels = 100 });
            scene.Cameras.Add(new CameraPose { ImageId = id, Centre = [x, 0, 0], FocalPixels = 100 });
            var samples = new float[128 * 128];
            Array.Fill(samples, 100f, 0, rows * 128);
            maps.Add(new DepthMap { ImageId = id, Width = 128, Height = 128, Depth = samples });
        }

        return new MeshDepthContext(project, scene, maps);
    }

    private Surface Promontory()
    {
        var mesh = new Surface();
        var ids = new Dictionary<int, int>();
        int Vertex(int x, int y)
        {
            var key = y * 100 + x;
            if (!ids.TryGetValue(key, out var i))
            {
                i = mesh.Vertices.Count;
                mesh.Vertices.Add([x, y, 100]);
                ids.Add(key, i);
            }

            return i;
        }

        for (var y = -22; y < 46; y++)
        {
            var width = y < 22 ? 32 : 2;
            for (var x = -width; x < width; x++)
            {
                if (x is -1 or 0 && y is -1 or 0)
                {
                    continue;
                }

                var a = Vertex(x, y);
                var b = Vertex(x + 1, y);
                var c = Vertex(x + 1, y + 1);
                var d = Vertex(x, y + 1);
                mesh.Faces.Add([a, c, b]);
                mesh.Faces.Add([a, d, c]);
                mesh.SourceImages.Add("source");
                mesh.SourceImages.Add("source");
            }
        }

        return mesh;
    }
}
