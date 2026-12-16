import Foundation

public struct SharedFilter: Codable, Identifiable, Equatable, Sendable {
    public var id = UUID().uuidString
    public var kind: String
    public var enabled = true
    public var polygonIds: [String] = []
    public var polygonMode = "frustumIntersection"
    public var imageSets: [String] = []
    public var boundary: BoundarySnapshot?
    public var bufferMetres: Double?
    public var demSourceId: String?
    public var rangeMetres = 2000.0
    public var clearanceMetres = 5.0
    public var cameraHeightOffsetMetres: Double?

    public init(kind: String) { self.kind = kind }
}
