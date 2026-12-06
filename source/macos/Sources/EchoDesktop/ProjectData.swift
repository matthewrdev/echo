import Foundation

struct ProjectData: Decodable {
    let id: String
    let name: String
    let revision: Int
    var images: [Photo]
    var settings: ProcessingSettings
    let hints: [ImageHint]
    var stageRevisions: [String: String]? = nil
    var catalog: ProjectCatalog? = nil

    func selectingArtifact(_ id: String) -> ProjectData {
        var project = self
        guard let artifact = catalog?.artifacts.first(where: { $0.id == id }) else { return project }
        project.catalog?.activeArtifactId = id
        if let index = project.catalog?.artifacts.firstIndex(where: { $0.id == id }) {
            project.catalog?.artifacts[index].filterInputImageIds = nil
        }
        project.settings = artifact.settings ?? settings
        if let imageIDs = artifact.imageIds {
            let selected = Set(imageIDs)
            for index in project.images.indices {
                project.images[index].enabled =
                    project.images[index].enabled && selected.contains(project.images[index].id)
            }
        }
        let selectedIDs = artifact.geoPolygonIds ?? artifact.geoPolygonId.map { [$0] }
        let polygons = (catalog?.geoPolygons ?? []).filter { selectedIDs?.contains($0.id) ?? true }
        if selectedIDs != nil || !polygons.isEmpty {
            let cropIDs = Set(polygons.map(\.id))
            project.settings.gpsPolygons.removeAll { $0.mode == .include || cropIDs.contains($0.id) }
            project.settings.gpsPolygons += polygons.map {
                GpsPolygon(id: $0.id, mode: .include, vertices: $0.vertices)
            }
        }
        return project
    }
}
