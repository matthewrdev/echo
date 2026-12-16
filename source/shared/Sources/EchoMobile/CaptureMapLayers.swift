import Foundation

public struct CaptureMapLayers {
    public let boundaries: [SharedPolygon]
    public let focal: [SharedPolygon]
    public let exclusions: [ExclusionLayer]

    public init(outputs: CaptureOutputs, allRegions: Bool) {
        let selected = allRegions ? nil : outputs.active
        boundaries = selected?.crops(in: outputs.polygons) ?? outputs.polygons
        let filters = (selected?.filters ?? outputs.outputs.flatMap(\.filters)).filter(\.enabled)
        let ids = Set(filters.filter { $0.kind == "geographic" || $0.kind == "dem" }.flatMap(\.polygonIds))
        focal = outputs.polygons.filter { ids.contains($0.id) }

        // A project may reuse the same park exclusion in every region.
        var unique: [SharedFilter] = []
        for filter in filters where filter.kind == "excludeArea" {
            if unique.contains(where: {
                $0.polygonIds == filter.polygonIds && $0.imageSets == filter.imageSets
                    && $0.bufferMetres == filter.bufferMetres && $0.boundary == filter.boundary
            }) {
                continue
            }
            unique.append(filter)
        }
        exclusions = unique.compactMap { ExclusionLayer(filter: $0, polygons: outputs.polygons) }
    }
}
