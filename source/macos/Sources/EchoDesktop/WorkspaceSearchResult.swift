import Foundation

struct WorkspaceSearchResult: Identifiable {
    let id: String
    let title: String
    let path: String
    let symbol: String
    let target: WorkspaceSearchTarget

    static func matches(_ query: String, in catalog: ProjectCatalog) -> [Self] {
        let terms = query.split(whereSeparator: \.isWhitespace).map(String.init)
        guard !terms.isEmpty else { return [] }
        var results: [Self] = []

        func add(
            _ id: String, _ title: String, _ path: String, _ symbol: String, _ target: WorkspaceSearchTarget,
            keywords: String = ""
        ) {
            let text = "\(title) \(path) \(keywords)"
            if terms.allSatisfy({ text.localizedStandardContains($0) }) {
                results.append(Self(id: id, title: title, path: path, symbol: symbol, target: target))
            }
        }

        for artifact in catalog.artifacts {
            let id = artifact.id
            let start = results.count
            add(
                "artifact/" + id, artifact.name, "Artefacts", "cube", .destination(id, .overview), keywords: "artifacts"
            )
            // A name match is already a direct route to the artefact. Avoid listing every child too.
            if results.count != start { continue }
            add(
                "overview/" + id, "Overview", artifact.name, "map", .destination(id, .overview),
                keywords: "output boundary")
            add(
                "images/" + id, "Images", artifact.name, "photo.stack", .destination(id, .regionImages),
                keywords: "photos")
            for group in PipelineGroup.allCases {
                for stage in group.stages {
                    add(
                        "stage/\(id)/\(stage.id)", stage.title, "\(artifact.name) › \(group.title)", stage.symbol,
                        .destination(id, .artifact(stage)),
                        keywords: "processing stages \(stage.shortTitle) \(stage.rawValue)")
                }
            }
            for filter in artifact.filters ?? [] {
                let polygons = catalog.geoPolygons.filter { filter.polygonIds.contains($0.id) }.map(\.name)
                let dem = catalog.demSources?.first { $0.id == filter.demSourceId }?.name
                let names = filter.imageSets + polygons + [filter.boundary?.name, dem].compactMap { $0 }
                add(
                    "filter/\(id)/\(filter.id)", filter.title + (filter.enabled ? "" : " (off)"),
                    "\(artifact.name) › Filters", filter.symbol, .filter(id, filter),
                    keywords: ([filter.kind, filter.polygonMode] + names).joined(separator: " "))
            }
        }

        add("images", "Images", "Assets", "photo.stack", .images, keywords: "photos photographs")
        for polygon in catalog.geoPolygons {
            add("polygon/" + polygon.id, polygon.name, "Assets › Geographic polygons", "map", .polygon(polygon.id))
        }
        for layer in catalog.terrainLayers {
            add(
                "terrain/" + layer.id, layer.name, "Assets › Terrain", "mountain.2", .terrain,
                keywords: layer.elevationSource)
        }
        add("terrain", "Manage terrain…", "Assets", "mountain.2", .terrain)
        for source in catalog.demSources ?? [] {
            add(
                "dem/" + source.id, source.name, "Assets › DEM", "square.3.layers.3d", .dem(source.id),
                keywords: "terrain elevation \(source.source)")
        }
        let tools: [WorkspaceSheet] = [.settings, .georeference, .hints, .storage, .performance, .history, .terrain]
        for tool in tools {
            add(
                "tool/" + tool.id, tool.title, "Project", "wrench.and.screwdriver", .sheet(tool),
                keywords: tool == .terrain ? "stitch terrain" : "")
        }
        return results
    }
}
