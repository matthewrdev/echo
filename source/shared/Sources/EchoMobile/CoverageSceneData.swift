import Foundation

struct CoverageSceneData: Sendable {
    let evidence: CoverageEvidence
    let mesh: MobileMesh?
    let bands: [Int]
}
