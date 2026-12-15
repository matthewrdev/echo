using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using Echo.Models;
using Echo.Infrastructure;
using Echo.Storage.Journals;

namespace Echo.Telemetry;

public sealed class PerformanceTraceExporter : IPerformanceTraceExporter
{
    private readonly IPerformanceTraceStore traces;
    private readonly IJsonCodec json;

    public PerformanceTraceExporter(IPerformanceTraceStore traces, IJsonCodec json)
    {
        this.traces = traces;
        this.json = json;
    }

    public PerformanceTraceExport Export(string runDirectory, string attemptId, string destination, string format)
    {
        if (format is not ("json" or "html"))
        {
            throw new EchoException("Trace export format must be json or html.", 2);
        }

        var path = System.IO.Path.GetFullPath(destination);
        if (System.IO.Path.Exists(path))
        {
            throw new EchoException("Trace export output already exists. Choose a new file.", 2);
        }

        var document = traces.Read(runDirectory, attemptId);
        if (document.Measurements.Exists(value => value.Unit is "priority" or "power-sample"))
        {
            ReadResourceHistory(runDirectory, document);
        }

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (format == "json")
                {
                    json.Write(stream, document);
                }
                else
                {
                    WriteHtml(stream, document);
                }

                stream.Flush(true);
            }

            File.Move(temporary, path, overwrite: false);
            return new PerformanceTraceExport(path, format, document.Summary.RunId, document.Summary.Id,
                document.Spans.Count, document.Summary.DroppedSpans, new FileInfo(path).Length);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // Use the timestamped resource events during export. Regular trace
    // checkpoints only carry per-stage aggregates, never a growing time series.
    internal void ReadResourceHistory(string runDirectory, PerformanceTraceDocument document)
    {
        var reader = new BinaryJournalReader<RunEvent>(new RunEventRecordCodec());
        using var stream = reader.OpenRead(Path.Combine(runDirectory, "events.bin"));
        if (stream == null)
        {
            return;
        }

        var summary = document.Summary;
        foreach (var entry in reader.Read(stream))
        {
            var belongsToAttempt = entry.RunId == summary.RunId && entry.Timestamp >= summary.StartedAt
                && entry.Timestamp <= summary.UpdatedAt;
            if (!belongsToAttempt || entry.Type != "resourceProgress")
            {
                continue;
            }

            if (entry.Payload.GetValueOrDefault("stage") is not string stage)
            {
                continue;
            }

            var elapsed = (entry.Timestamp - summary.StartedAt).TotalMilliseconds;
            if (entry.Payload.GetValueOrDefault("power") is IReadOnlyDictionary<string, object?> power)
            {
                document.PowerSamples ??= [];
                document.PowerSamples.Add(new PerformancePowerSample(elapsed, stage, PowerEventValues.Decode(power)));
            }

            if (entry.Payload.GetValueOrDefault("highestThreadPriority") is long priority)
            {
                document.PrioritySamples ??= [];
                document.PrioritySamples.Add(new PerformancePrioritySample(elapsed, stage, checked((int)priority)));
            }
        }
    }

    private void WriteHtml(Stream output, PerformanceTraceDocument document)
    {
        using var resource = typeof(PerformanceTraceExporter).Assembly.GetManifestResourceStream("Echo.Telemetry.PerformanceTraceViewer.html")
            ?? throw new InvalidOperationException("The embedded trace viewer is missing.");
        using var reader = new StreamReader(resource);
        var template = reader.ReadToEnd();
        const string marker = "__ECHO_TRACE_DATA__";
        var location = template.IndexOf(marker, StringComparison.Ordinal);
        if (location < 0)
        {
            throw new InvalidOperationException("The trace viewer has no data placeholder.");
        }

        output.Write(Encoding.UTF8.GetBytes(template[..location]));
        // Keep script end tags, HTML and Unicode line separators inside JSON data.
        // The viewer inserts all user-provided labels with textContent, never HTML.
        var options = new JsonSerializerOptions(json.Options) { WriteIndented = false, Encoder = JavaScriptEncoder.Default };
        JsonSerializer.Serialize(output, document, new CoreJsonReadContext(options).PerformanceTraceDocument);
        output.Write(Encoding.UTF8.GetBytes(template[(location + marker.Length)..]));
    }
}
