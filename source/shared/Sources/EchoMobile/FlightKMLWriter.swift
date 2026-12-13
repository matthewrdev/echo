import Foundation

public enum FlightKMLWriter {
    public static func comparison(plan: FlightDocument?, actual: FlightDocument?) throws -> Data {
        var body = ""
        for (label, document, colour) in [
            ("Planned", plan, "ffff8800"), ("Actual / capture locations", actual, "ff44bb44"),
        ] {
            guard let document else { continue }
            body += "<Folder><name>\(escape(label))</name>"
            for item in document.geometries {
                let coordinates = item.coordinates.map { "\($0.longitude),\($0.latitude),0" }.joined(separator: " ")
                let geometry: String
                switch item.kind {
                case "point": geometry = "<Point><coordinates>\(coordinates)</coordinates></Point>"
                case "polygon":
                    var ring = item.coordinates
                    if ring.first != ring.last, let first = ring.first { ring.append(first) }
                    let text = ring.map { "\($0.longitude),\($0.latitude),0" }.joined(separator: " ")
                    geometry =
                        "<Polygon><outerBoundaryIs><LinearRing><coordinates>\(text)</coordinates></LinearRing></outerBoundaryIs></Polygon>"
                default:
                    geometry =
                        "<LineString><tessellate>1</tessellate><coordinates>\(coordinates)</coordinates></LineString>"
                }
                body +=
                    "<Placemark><name>\(escape(item.name))</name><description>Horizontal comparison overlay; source altitude reference: \(escape(item.altitudeMode)). Export the original file to retain altitude and mission settings.</description><Style><LineStyle><color>\(colour)</color><width>3</width></LineStyle><IconStyle><color>\(colour)</color></IconStyle><PolyStyle><fill>0</fill></PolyStyle></Style>\(geometry)</Placemark>"
            }
            body += "</Folder>"
        }
        return try KMZArchive.pack(
            kml: Data(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?><kml xmlns=\"http://www.opengis.net/kml/2.2\"><Document><name>Echo flight comparison</name>\(body)</Document></kml>"
                    .utf8))
    }
    private static func escape(_ value: String) -> String {
        value.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;").replacingOccurrences(of: "\"", with: "&quot;")
    }
}
