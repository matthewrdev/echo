import Foundation

struct TerrainSource: Codable, Identifiable {
    let id: String
    var name: String
    var kind: TerrainSourceKind
    var region: String
    var source: String
    var verticalDatum: String
    var attribution: String
    var informationURL: String

    var isOnline: Bool { source.hasPrefix("https://") || source.hasPrefix("http://") }
}
