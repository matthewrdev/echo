import EchoMobile
import Foundation

struct DenseCloudCoverage {
    func review(bytes: Data, expectedCount: Int, source: DesktopReview) throws -> DesktopReview {
        let layout = try DenseCloudLayout(
            prefix: bytes.prefix(8192), expectedCount: expectedCount, fileSize: bytes.count)
        let count = min(20000, expectedCount)
        var points: [[Double]] = []
        var confidence: [Double?] = []
        try bytes.withUnsafeBytes { buffer in
            for sample in 0..<count {
                if sample.isMultiple(of: 4096) { try Task.checkCancellation() }
                let index = Int((Int64(sample) * 2 + 1) * Int64(expectedCount) / (Int64(count) * 2))
                let offset = layout.offset + index * DenseCloudLayout.stride
                func value(_ component: Int) -> Double {
                    Double(
                        Float(
                            bitPattern: UInt32(
                                littleEndian: buffer.loadUnaligned(fromByteOffset: offset + component, as: UInt32.self))
                        ))
                }
                let point = [value(0), value(4), value(8)]
                guard point.allSatisfy({ $0.isFinite && abs($0) < 1e10 }) else { continue }
                let support = value(19)
                points.append(point)
                confidence.append(support.isFinite && support >= 0 && support <= 1 ? support : nil)
            }
        }
        var review = source
        review.points = points
        review.pointConfidence = confidence
        review.pointPhotos = nil
        return review
    }
}
