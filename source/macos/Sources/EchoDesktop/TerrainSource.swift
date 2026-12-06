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
    var accessNotes: String? = nil

    var isOnline: Bool { source.hasPrefix("https://") || source.hasPrefix("http://") }

    func matchesSearch(_ query: String) -> Bool {
        let terms = query.split(whereSeparator: \.isWhitespace)
        let text = [
            name, region, kind.title, verticalDatum, attribution, accessNotes ?? "",
            isOnline ? "online" : "download raster",
        ].joined(separator: " ")
        return terms.allSatisfy { text.localizedStandardContains(String($0)) }
    }
}
