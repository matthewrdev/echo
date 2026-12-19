import Foundation

enum VideoFrameSelection {
    static func intervals(duration: Double) throws -> Int {
        guard duration.isFinite, duration > 0 else { throw MobileError("This video has no usable duration.") }
        return Int(min(180, max(3, ceil(duration))))
    }

    static func bestIndex(in samples: [CaptureQualityResult], previous: UInt64?) -> Int? {
        samples.indices.filter { index in
            let sample = samples[index]
            guard sample.failure == nil, sample.sharpness >= 60,
                sample.darkFraction <= 0.35, sample.brightFraction <= 0.35
            else { return false }
            guard let previous else { return true }
            return (previous ^ sample.fingerprint).nonzeroBitCount > 4
        }.max { samples[$0].sharpness < samples[$1].sharpness }
    }
}
