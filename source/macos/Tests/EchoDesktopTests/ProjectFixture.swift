import Foundation

@testable import EchoDesktop

enum ProjectFixture {
    static var catalog: [String: Any] {
        ["artifacts": [["id": "default", "name": "Default", "metadata": [:]]], "geoPolygons": [], "terrainLayers": []]
    }

    static var catalogJSON: String {
        String(decoding: try! JSONEncoder().encode(ProjectCatalog()), as: UTF8.self)
    }
}
