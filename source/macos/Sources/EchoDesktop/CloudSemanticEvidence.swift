import Foundation

/// Point-weighted label evidence gathered from one or more dense-cloud cells.
struct CloudSemanticEvidence {
    var points = 0
    var vegetation = 0.0
    var rock = 0.0
    var multipleViews = false
}
