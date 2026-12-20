import Foundation

struct ProjectArtifact: Codable, Identifiable {
    var id = UUID().uuidString
    var name = "Untitled artefact"
    var imageIds: [String]?
    var geoPolygonIds: [String]?
    var usesClipFilters: Bool?
    var filterInputImageIds: [String]? = nil
    var filters: [ProjectArtifactFilter]? = nil
    var settings: ProcessingSettings?
    var metadata: [String: String] = [:]

    var hasExplicitClipping: Bool {
        usesClipFilters == true || (filters ?? []).contains { $0.kind == "clip" }
    }

    func outputPolygons(in polygons: [ProjectGeoPolygon], inherited: [GpsPolygon]) -> [GpsPolygon] {
        if hasExplicitClipping {
            let clips = (filters ?? []).filter { $0.enabled && $0.kind == "clip" }
            let included = Set(clips.filter { $0.polygonMode == "include" }.flatMap(\.polygonIds))
            let excluded = Set(clips.filter { $0.polygonMode == "exclude" }.flatMap(\.polygonIds))
            return polygons.compactMap { polygon in
                guard included.contains(polygon.id) || excluded.contains(polygon.id) else { return nil }
                return GpsPolygon(
                    id: polygon.id, mode: excluded.contains(polygon.id) ? .exclude : .include,
                    vertices: polygon.vertices)
            }
        }
        let selected = polygons.filter { geoPolygonIds?.contains($0.id) ?? true }
        guard geoPolygonIds != nil || !selected.isEmpty else { return inherited }
        let ids = Set(selected.map(\.id))
        return inherited.filter { $0.mode == .exclude && !ids.contains($0.id) }
            + selected.map { GpsPolygon(id: $0.id, mode: .include, vertices: $0.vertices) }
    }

    mutating func excludeImages(_ ids: Set<String>, projectIDs: [String]) {
        imageIds = (imageIds ?? projectIDs).filter { !ids.contains($0) }
        filterInputImageIds = nil
    }
}
