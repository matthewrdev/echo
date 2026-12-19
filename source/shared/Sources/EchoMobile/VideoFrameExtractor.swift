import AVFoundation
import Foundation
import ImageIO
import UniformTypeIdentifiers

public struct VideoFrameExtractor {
    public init() {}

    public func extract(
        from url: URL, save: @Sendable (Data) async throws -> Void,
        progress: @Sendable (Double) async -> Void
    ) async throws {
        let asset = AVURLAsset(url: url)
        let duration = try await asset.load(.duration).seconds
        let count = try VideoFrameSelection.intervals(duration: duration)
        let preview = AVAssetImageGenerator(asset: asset)
        let original = AVAssetImageGenerator(asset: asset)
        for generator in [preview, original] {
            generator.appliesPreferredTrackTransform = true
            generator.requestedTimeToleranceBefore = .zero
            generator.requestedTimeToleranceAfter = .zero
        }
        preview.maximumSize = CGSize(width: 256, height: 256)
        var previous: UInt64?
        for interval in 0..<count {
            var times: [CMTime] = []
            var samples: [CaptureQualityResult] = []
            for offset in [0.15, 0.5, 0.85] {
                try Task.checkCancellation()
                let time = CMTime(
                    seconds: (Double(interval) + offset) * duration / Double(count), preferredTimescale: 60000)
                guard let candidate = try? await preview.image(at: time) else { continue }
                samples.append(try CaptureQualityAnalyzer.inspect(candidate.image, url: url))
                times.append(candidate.actualTime)
            }
            try Task.checkCancellation()
            if let index = VideoFrameSelection.bestIndex(in: samples, previous: previous) {
                let frame = try await original.image(at: times[index])
                try Task.checkCancellation()
                try await save(try jpeg(frame.image))
                previous = samples[index].fingerprint
            }
            await progress(Double(interval + 1) / Double(count))
        }
        if previous == nil { throw MobileError("No usable frames found. Choose a sharper, well-lit video.") }
    }

    private func jpeg(_ image: CGImage) throws -> Data {
        let data = NSMutableData()
        guard let output = CGImageDestinationCreateWithData(data, UTType.jpeg.identifier as CFString, 1, nil)
        else { throw MobileError("Cannot encode a video frame.") }
        CGImageDestinationAddImage(output, image, [kCGImageDestinationLossyCompressionQuality: 0.95] as CFDictionary)
        guard CGImageDestinationFinalize(output) else { throw MobileError("Cannot finish encoding a video frame.") }
        return data as Data
    }
}
