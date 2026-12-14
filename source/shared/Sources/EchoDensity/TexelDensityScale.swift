import Foundation

public enum TexelDensityScale: Equatable, Sendable {
    case absolute
    case automatic(ClosedRange<Double>)

    public var ticks: [Double] {
        switch self {
        case .absolute: return [1, 10, 100, 1000]
        case .automatic(let range):
            let low = range.lowerBound
            let high = range.upperBound
            guard low < high else { return [low] }
            let step = (log1p(high) - log1p(low)) / 3
            return [low, expm1(log1p(low) + step), expm1(log1p(low) + 2 * step), high]
        }
    }

    public static let colours: [SIMD3<Float>] = [
        SIMD3(0.025, 0.08, 1), SIMD3(0.01, 0.85, 0.12),
        SIMD3(1, 0.8, 0.01), SIMD3(1, 0.025, 0.005),
    ]

    public func colour(_ value: Double) -> SIMD3<Float> {
        guard value.isFinite else { return SIMD3(repeating: 0.5) }
        let position: Double
        switch self {
        case .absolute:
            position = log10(max(1, value))
        case .automatic(let range):
            let low = log1p(range.lowerBound)
            let span = log1p(range.upperBound) - low
            // log1p keeps zero-density faces on the scale.
            guard span > 0 else { return Self.colours[1] }
            position = 3 * (log1p(max(0, value)) - low) / span
        }
        guard position > 0 else { return Self.colours[0] }
        guard position < 3 else { return Self.colours[3] }
        let index = Int(position)
        let fraction = Float(position - Double(index))
        return Self.colours[index] + (Self.colours[index + 1] - Self.colours[index]) * fraction
    }
}
