using System.Text.Json;
using Echo.Cli;
using Echo.Models;
using Echo.Projects;

namespace Echo.Tests;

public sealed class HumanOutputTests
{
    private readonly ICommandApplication application;
    private readonly IProjectStoreFactory stores;
    private readonly IHumanCommandOutput humanOutput;

    public HumanOutputTests(ICommandApplication application, IProjectStoreFactory stores, IHumanCommandOutput humanOutput)
    {
        this.application = application;
        this.stores = stores;
        this.humanOutput = humanOutput;
    }

    internal void Run(TestSuite tests)
    {
        tests.Run("Human progress throttles updates without hiding stage boundaries or warnings", () =>
        {
            using var writer = new StringWriter();
            var progress = new HumanRunProgress(writer);
            progress.Report(Event("stageStarted", "mesh", 0));
            progress.Report(Event("stageProgress", "mesh", 0, "Meshing", 0, 100));
            for (var second = 1; second <= 10; second++)
            {
                progress.Report(Event("stageProgress", "mesh", second, "Meshing", second * 10, 100));
                progress.Report(Event("stageStarted", "feature-image", second));
                progress.Report(Event("resourceProgress", "mesh", second));
            }

            progress.Report(Event("warning", "mesh", 10, "Keep this warning"));
            progress.Report(Event("artifactCommitted", "mesh", 10));
            progress.Report(Event("artifactReused", "texture", 10));
            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var expectedProgress = lines.Length == 7 && lines[2].Contains("50%", StringComparison.Ordinal)
                && lines[3].Contains("100%", StringComparison.Ordinal);
            if (!expectedProgress)
            {
                throw new InvalidOperationException("Expected three progress updates and all stage boundaries: " + writer);
            }

            if (!lines[4].Contains("Warning: Keep this warning", StringComparison.Ordinal)
                || !lines[6].Contains("reused saved result", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Warning or reuse event was hidden.");
            }
        });

        tests.Run("Human progress accepts journal counts and emits plain text without fabricated percentages", () =>
        {
            using var writer = new StringWriter();
            var progress = new HumanRunProgress(writer);
            progress.Report(Event("stageProgress", "mesh", 0, "Working\r\n\u001b", 5, null));
            progress.Report(Event("stageProgress", "mesh", 5, "Working", 5, 0));
            progress.Report(Event("stageProgress", "texture", 5, "Texturing", 25, 100));
            var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var inventedPercentage = lines.Length != 3 || lines[0].Contains('%') || lines[1].Contains('%');
            if (inventedPercentage)
            {
                throw new InvalidOperationException("Progress with an unknown total must not invent a percentage.");
            }

            if (!lines[2].Contains("25% · 25/100 items", StringComparison.Ordinal) || writer.ToString().Contains('\u001b'))
            {
                throw new InvalidOperationException("Expected readable journal counts and no terminal control characters.");
            }
        });

        tests.Run("Default CLI run progress stays readable while explicit JSON modes stay intact", () =>
        {
            var scratch = Directory.CreateTempSubdirectory("echo-human-output-");
            var previousOut = Console.Out;
            var previousError = Console.Error;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            try
            {
                Console.SetOut(stdout);
                Console.SetError(stderr);
                var store = stores.Open(Path.Combine(scratch.FullName, "test.echo"));
                store.Init("Human output test");
                var result = application.Run(["--project", store.Root, "run", "start", "--target", "features"]);
                var readableFailure = result == 3 && stderr.ToString().Contains("Error: ", StringComparison.Ordinal)
                    && !stderr.ToString().Contains("schemaVersion", StringComparison.Ordinal);
                if (!readableFailure)
                {
                    throw new InvalidOperationException("Expected a readable source-validation error and the original exit code.");
                }

                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                result = application.Run(["project", store.Root, "run", "resume", store.GetRun("latest").Id]);
                var readableResume = result == 3 && stderr.ToString().Contains("Error: ", StringComparison.Ordinal)
                    && !stderr.ToString().Contains("schemaVersion", StringComparison.Ordinal);
                if (!readableResume)
                {
                    throw new InvalidOperationException("Project-path resume must also default to human-readable output.");
                }

                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                result = application.Run(["--project", store.Root, "run", "events", "--events", "human"]);
                if (result != 0 || !stdout.ToString().Contains(": failed (target: features)", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Expected a readable saved-run failure summary.");
                }

                stdout.GetStringBuilder().Clear();
                result = application.Run(["--project", store.Root, "run", "status", "--events", "human", "--json"]);
                using var status = JsonDocument.Parse(stdout.ToString());
                if (result != 0 || status.RootElement.GetProperty("status").GetString() != "failed")
                {
                    throw new InvalidOperationException("Explicit --json must preserve the structured run response.");
                }

                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                result = application.Run(["--project", store.Root, "run", "start", "--target", "features", "--events", "none"]);
                using var quietError = JsonDocument.Parse(stderr.ToString());
                var preservedQuietMode = result == 3 && stdout.ToString().Length == 0 && quietError.RootElement.GetProperty("exitCode").GetInt32() == 3;
                if (!preservedQuietMode)
                {
                    throw new InvalidOperationException("Quiet mode must suppress progress and retain structured errors.");
                }

                stdout.GetStringBuilder().Clear();
                stderr.GetStringBuilder().Clear();
                result = application.Run(["--project", store.Root, "run", "start", "--target", "features", "--events", "ndjson"]);
                var lines = stdout.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (result != 3 || lines.Length == 0)
                {
                    throw new InvalidOperationException("Expected NDJSON run events on stdout.");
                }

                foreach (var line in lines)
                {
                    using var entry = JsonDocument.Parse(line);
                    if (!entry.RootElement.TryGetProperty("type", out _))
                    {
                        throw new InvalidOperationException("NDJSON must contain events without a final run dump.");
                    }
                }
            }
            finally
            {
                Console.SetOut(previousOut);
                Console.SetError(previousError);
                scratch.Delete(recursive: true);
            }
        });

        tests.Run("Human completion summary includes the output path without the settings snapshot", () =>
        {
            var previous = Console.Out;
            using var writer = new StringWriter();
            try
            {
                Console.SetOut(writer);
                humanOutput.Write(new RunData
                {
                    Id = "example",
                    Status = "completed",
                    Target = "export",
                    Artifacts = new Dictionary<string, string> { ["export"] = "artifacts/export/example" }
                }, Path.GetTempPath());
                var expectedPath = Path.Combine(Path.GetTempPath(), "artifacts/export/example");
                var conciseResult = writer.ToString().Contains("completed (target: export)", StringComparison.Ordinal)
                    && writer.ToString().Contains(expectedPath, StringComparison.Ordinal)
                    && writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Length == 2;
                if (!conciseResult)
                {
                    throw new InvalidOperationException("Expected only the result and output directory.");
                }
            }
            finally
            {
                Console.SetOut(previous);
            }
        });
    }

    private RunEvent Event(string type, string stage, int seconds, string message = "", long? completed = null, long? total = null)
    {
        return new RunEvent(seconds, DateTimeOffset.UnixEpoch.AddSeconds(seconds), "test", type, new Dictionary<string, object?>
        {
            ["stage"] = stage,
            ["message"] = message,
            ["completed"] = completed,
            ["total"] = total,
            ["unit"] = "items"
        });
    }
}
