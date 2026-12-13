import Foundation

public struct FlightDocument: Sendable {
    public let name: String
    public let geometries: [FlightGeometry]
    public let warnings: [String]
    public let original: Data?
    public let fileExtension: String
    public init(
        name: String, geometries: [FlightGeometry], warnings: [String] = [], original: Data? = nil,
        fileExtension: String = "kml"
    ) {
        self.name = name
        self.geometries = geometries
        self.warnings = warnings
        self.original = original
        self.fileExtension = fileExtension
    }
    public static func captureLocations(_ review: DesktopReview) -> FlightDocument? {
        guard review.georeferenced, let origin = review.origin else { return nil }
        let transform = MobileGeographicTransform(origin: origin)
        return FlightDocument(
            name: "Estimated capture locations",
            geometries: review.cameras.map { camera in
                let point = transform.geographic(camera.centre)
                return FlightGeometry(
                    name: camera.id, kind: "point",
                    coordinates: [FlightCoordinate(latitude: point.latitude, longitude: point.longitude)])
            },
            warnings: [
                "Reconstructed camera centres are estimated capture locations, not an actual flight track. No path or flight timing is inferred."
            ])
    }
}
