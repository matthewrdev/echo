import Foundation

public struct RenderingTraceDocument: Encodable {
    let traceEvents: [RenderingTraceEvent]
    let displayTimeUnit = "ms"
    let otherData = ["measurement": "Frame intervals and SceneKit CPU submission callbacks; no GPU execution timing."]

    public init(samples: [RenderingFrameSample]) {
        traceEvents = samples.flatMap { sample in
            [
                RenderingTraceEvent(
                    name: "Frame interval",
                    ts: max(0, sample.elapsedSeconds * 1_000_000 - sample.frameIntervalMilliseconds * 1000),
                    dur: sample.frameIntervalMilliseconds * 1000, tid: 1),
                RenderingTraceEvent(
                    name: "SceneKit CPU submission", ts: sample.elapsedSeconds * 1_000_000,
                    dur: sample.cpuSubmissionMilliseconds * 1000, tid: 2),
            ]
        }
    }
}
