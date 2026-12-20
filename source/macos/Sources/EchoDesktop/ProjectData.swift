import Foundation

struct ProjectData: Decodable {
    let id: String
    let name: String
    let revision: Int
    var images: [Photo]
    var settings: ProcessingSettings
    let hints: [ImageHint]
    var stageRevisions: [String: String]? = nil
    var catalog = ProjectCatalog()

    // Freeze legacy selections before the user adds any new shared polygons.
    var editableCatalog: ProjectCatalog {
        var result = catalog
        for index in catalog.artifacts.indices {
            let artifact = catalog.artifacts[index]
            result.artifacts[index].usesClipFilters = true
            result.artifacts[index].geoPolygonIds = []
            guard !artifact.hasExplicitClipping else { continue }
            let crops = artifact.outputPolygons(
                in: catalog.geoPolygons,
                inherited: (artifact.settings ?? settings).gpsPolygons)
            for mode in CropRegionMode.allCases {
                let ids = crops.filter { $0.mode == mode }.map { result.registerCrop($0) }
                guard !ids.isEmpty else { continue }
                var filters = result.artifacts[index].filters ?? []
                var id = "legacy-clip-" + mode.rawValue
                while filters.contains(where: { $0.id == id }) { id += "-" }
                filters.append(ProjectArtifactFilter(id: id, kind: "clip", polygonIds: ids, polygonMode: mode.rawValue))
                result.artifacts[index].filters = filters
            }
        }
        return result
    }

    func selectingArtifact(_ id: String) -> ProjectData {
        var project = self
        guard let index = catalog.artifacts.firstIndex(where: { $0.id == id }) else { return project }
        let artifact = catalog.artifacts[index]
        project.catalog.activeArtifactId = id
        project.catalog.artifacts[index].filterInputImageIds = nil
        project.settings = artifact.settings ?? settings
        if let imageIDs = artifact.imageIds {
            let selected = Set(imageIDs)
            for index in project.images.indices {
                project.images[index].enabled =
                    project.images[index].enabled && selected.contains(project.images[index].id)
            }
        }
        project.settings.gpsPolygons = artifact.outputPolygons(
            in: catalog.geoPolygons, inherited: project.settings.gpsPolygons)
        return project
    }
}
