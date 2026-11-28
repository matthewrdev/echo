import Foundation

public struct RenderingFrameSample: Sendable {
    public let elapsedSeconds: Double
    public let frameIntervalMilliseconds: Double
    public let cpuSubmissionMilliseconds: Double

    public init(elapsedSeconds: Double, frameIntervalMilliseconds: Double, cpuSubmissionMilliseconds: Double) {
        self.elapsedSeconds = elapsedSeconds
        self.frameIntervalMilliseconds = frameIntervalMilliseconds
        self.cpuSubmissionMilliseconds = cpuSubmissionMilliseconds
    }
}
