using System.Text.Json;
using Echo.Cli;
using Echo.Infrastructure;
using Echo.Measurements;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class MeshMeasurementTests
{
    private readonly IProjectStoreFactory stores;
    private readonly IFileOperations files;
    private readonly ICommandApplication application;

    public MeshMeasurementTests(IProjectStoreFactory stores, IFileOperations files, ICommandApplication application)
    {
        this.stores = stores;
        this.files = files;
        this.application = application;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Measurement CLI explicitly separates the visible model from a retained inferred hull", SavedSurfaceSelection);
        tests.Run("Volume is translation invariant and independent of shell winding", () =>
        {
            var mesh = Tetrahedron(1000000);
            var measured = MeshMeasurements.Measure(mesh);
            Check(measured.Closed && measured.Components == 1, "A tetrahedron is one closed shell");
            Close(measured.EnclosedVolume!.Value, 1d / 6);
            Close(measured.SurfaceArea, 1.5 + Math.Sqrt(3) / 2);
            foreach (var face in mesh.Faces)
            {
                Array.Reverse(face);
            }

            Close(MeshMeasurements.Measure(mesh).EnclosedVolume!.Value, 1d / 6);
        });
        tests.Run("Volume welds duplicated texture seam vertices", () =>
        {
            var original = Tetrahedron(0);
            var split = new Surface();
            foreach (var face in original.Faces)
            {
                var start = split.Vertices.Count;
                foreach (var vertex in face)
                {
                    split.Vertices.Add(original.Vertices[vertex].ToArray());
                }

                split.Faces.Add([start, start + 1, start + 2]);
            }

            var measured = MeshMeasurements.Measure(split);
            Check(measured.Closed, "Texture seams must not become open boundaries");
            Close(measured.EnclosedVolume!.Value, 1d / 6);
        });
        tests.Run("Volume rejects open, inconsistent and non-manifold shells", () =>
        {
            var open = Tetrahedron(0);
            open.Faces.RemoveAt(0);
            Check(MeshMeasurements.Measure(open).EnclosedVolume == null, "Open mesh has no volume");
            var inconsistent = Tetrahedron(0);
            Array.Reverse(inconsistent.Faces[0]);
            Check(MeshMeasurements.Measure(inconsistent).WindingConflicts == 3, "Inconsistent edges reported");
            Check(MeshMeasurements.Measure(inconsistent).EnclosedVolume == null, "Conflicting winding has no volume");
            var duplicate = Tetrahedron(0);
            duplicate.Faces.Add(duplicate.Faces[0]);
            Check(MeshMeasurements.Measure(duplicate).NonManifoldEdges == 3, "Nonmanifold edges reported");
            Check(MeshMeasurements.Measure(duplicate).EnclosedVolume == null, "Nonmanifold mesh has no volume");
            Check(MeshMeasurements.Measure(new Surface()).EnclosedVolume == null, "Empty mesh has no volume");
        });
        tests.Run("Disconnected shells of opposite winding do not cancel their volumes", () =>
        {
            var first = Tetrahedron(0);
            var second = Tetrahedron(100000000);
            var offset = first.Vertices.Count;
            foreach (var vertex in second.Vertices)
            {
                first.Vertices.Add(vertex);
            }

            foreach (var face in second.Faces)
            {
                first.Faces.Add(face.Reverse().Select(index => index + offset).ToArray());
            }

            var measured = MeshMeasurements.Measure(first);
            Check(measured.Components == 2, "Separate shells counted");
            Close(measured.EnclosedVolume!.Value, 1d / 3);
        });
        tests.Run("Volume respects cancellation and rejects nonfinite positions", () =>
        {
            var cancelled = false;
            try
            {
                MeshMeasurements.Measure(Tetrahedron(0), new CancellationToken(true));
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }

            Check(cancelled, "Cancellation propagated");
            var invalid = Tetrahedron(double.NaN);
            var rejected = false;
            try
            {
                MeshMeasurements.Measure(invalid);
            }
            catch (ArgumentException)
            {
                rejected = true;
            }

            Check(rejected, "Nonfinite positions rejected");
        });
    }

    private void SavedSurfaceSelection()
    {
        var root = Path.Combine(Path.GetTempPath(), "echo-measure-surfaces-" + Guid.NewGuid().ToString("N"));
        var store = stores.Open(root);
        store.Init("Measurement surfaces");
        try
        {
            const string artifact = "artifacts/mesh/measurement";
            var model = Tetrahedron(0);
            model.Faces.RemoveAt(0);
            files.AtomicData(store.PathFor(artifact + "/mesh.json"), model);
            files.AtomicJson(store.PathFor(artifact + "/mesh.report.json"), new
            {
                closeHull = true
            });
            var run = new RunData
            {
                Id = Guid.NewGuid().ToString("N"),
                Status = "completed",
                Target = "mesh",
                Snapshot = store.Load(),
                Artifacts = new Dictionary<string, string> { ["mesh"] = artifact }
            };
            store.SaveRun(run);
            using var visible = RunCli(store, run, 0);
            var measured = visible.RootElement;
            Check(measured.GetProperty("surfaceKind").GetString() == "model", "The default always measures the visible model");
            Check(measured.GetProperty("sourceArtifact").GetString() == artifact + "/mesh.json", "The result identifies the exact saved surface");
            Check(!measured.GetProperty("closed").GetBoolean() && measured.GetProperty("enclosedVolume").ValueKind == JsonValueKind.Null,
                "An open model has no invented volume");
            Check(measured.GetProperty("lengthUnit").GetString() == "model units", "Unscaled coordinates are not labelled metres");

            using var absent = RunCli(store, run, 2, "--surface", "hull");
            Check(absent.RootElement.GetProperty("error").GetString()!.Contains("no retained measurement hull", StringComparison.Ordinal),
                "A legacy closeHull flag cannot substitute for an actual saved hull");

            files.AtomicData(store.PathFor(artifact + "/hull.json"), Tetrahedron(0));
            using var hull = RunCli(store, run, 0, "--surface", "hull");
            var inferred = hull.RootElement;
            Check(inferred.GetProperty("surfaceKind").GetString() == "inferredHull"
                && inferred.GetProperty("sourceArtifact").GetString() == artifact + "/hull.json", "Explicit hull selection identifies its provenance");
            Close(inferred.GetProperty("enclosedVolume").GetDouble(), 1d / 6);
            Check(inferred.GetProperty("volumeDefinition").GetString()!.Contains("not measured surfaces", StringComparison.Ordinal),
                "The inferred volume states its closure assumptions");
            using var stillVisible = RunCli(store, run, 0, "--surface", "model");
            Check(stillVisible.RootElement.GetProperty("enclosedVolume").ValueKind == JsonValueKind.Null,
                "Saving a hull does not silently change model measurements");
            using var invalid = RunCli(store, run, 2, "--surface", "automatic");
            Check(invalid.RootElement.GetProperty("error").GetString()!.Contains("--surface model or --surface hull", StringComparison.Ordinal),
                "Unknown surface choices fail before reading geometry");
            File.Delete(store.PathFor(artifact + "/hull.json"));
            files.AtomicData(store.PathFor(artifact + "/hull.json"), model);
            using var cutHull = RunCli(store, run, 0, "--surface", "hull");
            Check(cutHull.RootElement.GetProperty("surfaceKind").GetString() == "inferredHull"
                && cutHull.RootElement.GetProperty("enclosedVolume").ValueKind == JsonValueKind.Null,
                "An explicitly selected hull with open crop cuts still has no enclosed volume");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private JsonDocument RunCli(IProjectStore store, RunData run, int expectedCode, params string[] options)
    {
        var previousOut = Console.Out;
        var previousError = Console.Error;
        using var output = new StringWriter();
        using var error = new StringWriter();
        int code;
        try
        {
            Console.SetOut(output);
            Console.SetError(error);
            code = application.Run(["--project", store.Root, "measure", "volume", "--run", run.Id, .. options]);
        }
        finally
        {
            Console.SetOut(previousOut);
            Console.SetError(previousError);
        }

        Check(code == expectedCode, $"Expected measurement exit code {expectedCode}, got {code}: {error}");
        return JsonDocument.Parse(expectedCode == 0 ? output.ToString() : error.ToString());
    }

    private Surface Tetrahedron(double offset) => new()
    {
        Vertices = [[offset, offset, offset], [offset + 1, offset, offset], [offset, offset + 1, offset], [offset, offset, offset + 1]],
        Faces = [[0, 2, 1], [0, 1, 3], [1, 2, 3], [2, 0, 3]]
    };

    private void Close(double actual, double expected) => Check(Math.Abs(actual - expected) < 1e-9, $"Expected {expected}, got {actual}");

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
