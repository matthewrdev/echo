import Foundation

struct ProjectPolygonMapContext {
    let cameras: [MapCamera]
    let areas: [GpsPolygon]
    let allAreas: [GpsPolygon]

    init(project: ProjectData?, catalog: ProjectCatalog, artifactID: String) {
        allAreas = catalog.geoPolygons.map { GpsPolygon(id: $0.id, mode: .include, vertices: $0.vertices) }
        guard var project else {
            cameras = []
            areas = allAreas
            return
        }
        let savedAreas = project.settings.gpsPolygons
        project.catalog = catalog
        project = project.selectingArtifact(artifactID)
        let filterIDs = Set(
            catalog.artifacts.first { $0.id == artifactID }?.filters?
                .filter { $0.enabled && ($0.kind == "geographic" || $0.kind == "dem") }
                .flatMap(\.polygonIds) ?? [])
        let filterAreas = catalog.geoPolygons.filter { filterIDs.contains($0.id) }
            .map { GpsPolygon(id: $0.id, mode: .include, vertices: $0.vertices) }
        if !filterAreas.isEmpty { project.settings.gpsPolygons = filterAreas }
        let enabled = project.images.filter(\.enabled)
        cameras = MapCameraProjector().cameras(
            photos: enabled.isEmpty ? project.images : enabled, hints: project.hints,
            reconstruction: nil, aligned: false, distance: 20)
        let hasFocalArea = project.settings.gpsPolygons.contains {
            $0.mode == .include && ProjectPolygonGeometry().isValid($0.vertices)
        }
        let fallback = allAreas.filter { ProjectPolygonGeometry().isValid($0.vertices) }
        areas = hasFocalArea ? project.settings.gpsPolygons : (fallback.isEmpty ? savedAreas : fallback)
    }
}
