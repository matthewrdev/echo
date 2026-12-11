import Foundation

public struct QuickTransferPhotoFilter: Equatable, Sendable {
    public var start: Date?
    public var end: Date?
    public var center: QuickTransferPhotoLocation?
    public var radiusMeters: Double

    public init(
        start: Date? = nil, end: Date? = nil, center: QuickTransferPhotoLocation? = nil, radiusMeters: Double = 1000
    ) {
        self.start = start
        self.end = end
        self.center = center
        self.radiusMeters = radiusMeters
    }

    public var isActive: Bool { start != nil || end != nil || center != nil }

    public func includes(_ photo: QuickTransferPhoto, location: QuickTransferPhotoLocation?) -> Bool {
        if let start {
            guard let date = photo.capturedAt, date >= start else { return false }
        }
        if let end {
            guard let date = photo.capturedAt, date <= end else { return false }
        }
        if let center {
            guard let location, radiusMeters.isFinite, radiusMeters > 0,
                center.distance(to: location) <= radiusMeters
            else { return false }
        }
        return true
    }
}
