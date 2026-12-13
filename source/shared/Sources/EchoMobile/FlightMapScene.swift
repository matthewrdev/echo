import EchoMaps
import Foundation

public enum FlightMapScene {
    public static func make(plan: FlightDocument?, actual: FlightDocument?, identity: String) -> MapScene {
        var markers: [MapMarker] = []
        var shapes: [MapShape] = []
        append(plan, prefix: "plan", color: "#1686ff", markers: &markers, shapes: &shapes)
        append(actual, prefix: "actual", color: "#30b050", markers: &markers, shapes: &shapes)
        return MapScene(
            identity: identity, style: "outdoors-v12", markers: markers, shapes: shapes, controlBottomInset: 180)
    }

    private static func append(
        _ document: FlightDocument?, prefix: String, color: String,
        markers: inout [MapMarker], shapes: inout [MapShape]
    ) {
        guard let document else { return }
        let points = document.geometries.filter { $0.kind == "point" }
        let step = max(1, Int(ceil(Double(points.count) / 1000)))
        let visible =
            document.geometries.filter { $0.kind != "point" }
            + stride(from: 0, to: points.count, by: step).map { points[$0] }
        for item in visible {
            let coordinates = item.coordinates.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            if item.kind == "point", let first = coordinates.first {
                markers.append(MapMarker(id: prefix + item.id, coordinate: first, color: color))
            } else {
                shapes.append(MapShape(coordinates: coordinates, color: color, closed: item.kind == "polygon"))
            }
        }
    }
}
