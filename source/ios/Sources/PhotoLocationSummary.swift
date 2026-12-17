import Foundation

struct PhotoLocationSummary: Sendable {
    let bytes: Int64
    let refreshed: Date?
    let count: Int
    let located: Int
    let latitude: ClosedRange<Double>
    let longitude: ClosedRange<Double>
}
