import Foundation

public struct EchoGlbMetadata: Codable, Sendable {
    public let format: String
    public let schemaVersion: Int
    public let coordinateSpace: String
    public let frame: String
    public let axisConvention: String
    public let units: String
    public let scaleKnown: Bool
    public let georeferenced: Bool
    public let origin: MobileGeographicOrigin?
    public let localToEcefRowMajor: [Double]?
    public let verticalDatum: String
    public let absoluteElevationKnown: Bool
    public let provenance: EchoGlbProvenance
    public var quality: EchoGlbQuality
    public let warnings: [String]

    public init(review: DesktopReview) {
        format = "echo-model-metadata"
        schemaVersion = 1
        coordinateSpace = "model-local"
        frame = review.frame
        let referenced =
            review.georeferenced && review.origin != nil && !review.frame.lowercased().contains("arbitrary")
        georeferenced = referenced
        scaleKnown = referenced
        units = referenced ? "metres" : "unknown"
        axisConvention = referenced ? "X east, Y up, Z south; right-handed" : "Y up; right-handed"
        origin = referenced ? review.origin : nil
        verticalDatum = origin?.altitudeDatum ?? "unreferenced"
        let datum = verticalDatum.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        absoluteElevationKnown =
            origin?.altitude != nil && ["wgs84 ellipsoid", "wgs84 ellipsoidal", "epsg:4979"].contains(datum)
        localToEcefRowMajor =
            absoluteElevationKnown ? origin.map { MobileGeographicTransform(origin: $0).localToEcefRowMajor } : nil
        provenance = EchoGlbProvenance(projectId: review.projectId, runId: review.runId, createdUtc: review.createdUtc)
        quality = EchoGlbQuality(
            selectedPhotographs: review.photos.count,
            registeredPhotographs: review.quality?.photos.filter(\.registered).count ?? review.cameras.count,
            triangleCount: nil, medianResidual: review.quality?.medianReprojectionError,
            residualUnit: review.quality?.errorUnit)
        warnings = [
            referenced
                ? "Placement inherits input accuracy; residuals do not establish survey accuracy."
                : "Local coordinates have no verified geographic placement or physical scale.",
            "Absolute elevation is valid only when absoluteElevationKnown is true.",
        ]
    }
}
