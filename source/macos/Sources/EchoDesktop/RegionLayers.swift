import EchoMaps
import Foundation

struct RegionLayers {
    let output: [GpsPolygon]
    let focal: [ProjectGeoPolygon]
    let exclusions: [MapShape]

    init(project: ProjectData, artifact: ProjectArtifact) {
        output = project.selectingArtifact(artifact.id).settings.gpsPolygons
        let filters = (artifact.filters ?? []).filter(\.enabled)
        let polygons = project.catalog?.geoPolygons ?? []
        let ids = Set(filters.filter { $0.kind == "geographic" || $0.kind == "dem" }.flatMap(\.polygonIds))
        focal = polygons.filter { ids.contains($0.id) }
        exclusions = filters.filter { $0.kind == "excludeArea" }.flatMap { filter in
            AreaExclusionPreview(filter: filter, polygons: polygons, photos: []).scene.shapes
        }
    }

    var focus: [GpsPolygonVertex] {
        let boundary = output.filter { $0.mode == .include }.flatMap(\.vertices)
        return boundary.isEmpty ? focal.flatMap(\.vertices) : boundary
    }

    var focalShapes: [MapShape] {
        focal.map { polygon in
            MapShape(
                coordinates: polygon.vertices.map {
                    MapCoordinate(latitude: $0.latitude, longitude: $0.longitude)
                }, color: "#ffb431", opacity: 0.12, lineWidth: 6)
        }
    }
}
