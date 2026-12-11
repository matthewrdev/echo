import EchoMobile

struct CoverageInspectionData: Sendable {
    let coverage: SpatialCoverage
    let review: DesktopReview
    let mesh: MobileMesh?
}
