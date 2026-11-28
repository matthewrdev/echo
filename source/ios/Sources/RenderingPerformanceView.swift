import Charts
import EchoMobile
import SwiftUI
import UniformTypeIdentifiers

struct RenderingPerformanceView: View {
    @ObservedObject var profiler: ModelRenderingProfiler
    let startRecording: () -> Void
    @State private var exporting = false
    @State private var document = RenderingTraceFile(data: Data())
    @State private var error: String?

    private var intervals: [Double] { profiler.samples.map(\.frameIntervalMilliseconds).filter { $0 > 0 }.sorted() }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Rendering performance").font(.headline)
            Toggle("Live rendering statistics", isOn: $profiler.showStatistics)
            if profiler.recording {
                Button("Stop rendering trace", systemImage: "stop.circle") { profiler.stop() }
            } else {
                Button("Record rendering trace", systemImage: "record.circle", action: startRecording)
            }
            Text(
                "Records up to 30 seconds while you orbit, pan and zoom. Frame intervals and CPU submission time are measured; GPU execution time is not included."
            )
            .font(.caption).foregroundStyle(.secondary)
            if !intervals.isEmpty {
                let average = intervals.reduce(0, +) / Double(intervals.count)
                let p95 = intervals[min(intervals.count - 1, Int(Double(intervals.count) * 0.95))]
                Text(String(format: "%.1f FPS average · %.1f ms p95 frame interval", 1000 / average, p95))
                    .font(.subheadline).accessibilityIdentifier("rendering-trace-summary")
                Chart(Array(profiler.samples.enumerated()), id: \.offset) { entry in
                    LineMark(
                        x: .value("Seconds", entry.element.elapsedSeconds),
                        y: .value("Frame interval (ms)", entry.element.frameIntervalMilliseconds))
                }.frame(height: 170).chartYAxisLabel("ms")
                Button("Export rendering trace", systemImage: "square.and.arrow.up") {
                    do {
                        document = RenderingTraceFile(
                            data: try JSONEncoder().encode(RenderingTraceDocument(samples: profiler.samples)))
                        exporting = true
                    } catch { self.error = error.localizedDescription }
                }
                Text("Chrome Trace JSON · open in Perfetto to inspect individual frames.").font(.caption)
                    .foregroundStyle(.secondary)
            }
            if let error { Text(error).font(.caption).foregroundStyle(.red) }
        }
        .fileExporter(
            isPresented: $exporting, document: document, contentType: .json, defaultFilename: "Echo-rendering-trace"
        ) { result in
            if case .failure(let failure) = result { error = failure.localizedDescription }
        }
    }
}
