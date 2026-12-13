import Foundation

public struct FlightDocumentReader {
    public init() {}
    public func read(url: URL) throws -> FlightDocument {
        let access = url.startAccessingSecurityScopedResource()
        defer { if access { url.stopAccessingSecurityScopedResource() } }
        let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        guard size <= 64 * 1024 * 1024 else { throw MobileError("Flight files must be under 64 MB.") }
        return try read(data: Data(contentsOf: url), name: url.lastPathComponent)
    }
    public func read(data: Data, name: String) throws -> FlightDocument {
        let ext = (name as NSString).pathExtension.lowercased()
        let sources: [String: Data]
        if ext == "kmz" {
            let documents = try KMZArchive.documents(data)
            sources = documents.filter {
                ($0.key as NSString).pathExtension.lowercased() == "kml"
                    || $0.key.lowercased().hasSuffix("waylines.wpml")
            }
        } else if ["kml", "gpx", "wpml"].contains(ext) {
            sources = [name: data]
        } else {
            throw MobileError("Choose a KMZ, KML, WPML or GPX file.")
        }
        var geometries: [FlightGeometry] = []
        var warnings: [String] = []
        for key in sources.keys.sorted() {
            let root = try FlightXMLParser().read(sources[key]!)
            let boundaryOnly =
                key.lowercased().hasSuffix("template.kml")
                && sources.keys.contains { $0.lowercased().hasSuffix("waylines.wpml") }

            if root.name == "gpx" {
                geometries += try gpx(root)
            } else if root.name == "kml" {
                for placemark in root.descendants("Placemark") {
                    let label =
                        placemark.child("name")?.text.trimmingCharacters(in: .whitespacesAndNewlines) ?? "Placemark"
                    for kind in boundaryOnly ? ["Polygon"] : ["Point", "LineString", "Polygon", "Track"] {
                        for geometry in placemark.descendants(kind) {
                            let nodes =
                                kind == "Polygon"
                                ? geometry.descendants("outerBoundaryIs").flatMap { $0.descendants("coordinates") }
                                : geometry.descendants(kind == "Track" ? "coord" : "coordinates")
                            let points = try nodes.flatMap { try coordinates($0.text, track: kind == "Track") }
                            guard !points.isEmpty else { continue }
                            let mode =
                                geometry.child("altitudeMode")?.text.trimmingCharacters(in: .whitespacesAndNewlines)
                                ?? "clampToGround"
                            geometries.append(
                                FlightGeometry(
                                    name: label,
                                    kind: kind == "Point" ? "point" : kind == "Polygon" ? "polygon" : "line",
                                    coordinates: points, altitudeMode: mode))
                        }
                    }
                }
                // Connect only explicitly indexed DJI waypoints within the same folder.
                for folder in !boundaryOnly && root.attributes.values.contains(where: { $0.contains("dji.com/wpmz/") })
                    ? root.descendants("Folder") : []
                {
                    var waypoints: [FlightWaypoint] = []
                    for placemark in folder.children where placemark.name == "Placemark" {
                        guard let raw = placemark.child("index")?.text.trimmingCharacters(in: .whitespacesAndNewlines),
                            let index = Int(raw),
                            let node = placemark.child("Point")?.child("coordinates"),
                            let point = try coordinates(node.text, track: false).first
                        else { continue }
                        let heightText = placemark.child("executeHeight")?.text ?? placemark.child("height")?.text
                        let height = heightText.flatMap { Double($0.trimmingCharacters(in: .whitespacesAndNewlines)) }
                        waypoints.append(
                            FlightWaypoint(
                                index: index,
                                coordinate: FlightCoordinate(
                                    latitude: point.latitude, longitude: point.longitude,
                                    altitude: height ?? point.altitude)))
                    }
                    if waypoints.count >= 2 {
                        guard Set(waypoints.map(\.index)).count == waypoints.count else {
                            throw MobileError("Duplicate DJI waypoint indices.")
                        }
                        geometries.append(
                            FlightGeometry(
                                name: "DJI planned wayline", kind: "line",
                                coordinates: waypoints.sorted { $0.index < $1.index }.map(\.coordinate),
                                altitudeMode: folder.child("executeHeightMode")?.text ?? "DJI height reference"))
                    }
                }
                if !root.descendants("Model").isEmpty || !root.descendants("NetworkLink").isEmpty
                    || !root.descendants("GroundOverlay").isEmpty || !root.descendants("innerBoundaryIs").isEmpty
                {
                    warnings.append(
                        "3D models, remote links, image overlays and polygon holes are not rendered. The original file is preserved for export."
                    )
                }
            } else {
                throw MobileError("This file is not KML or GPX.")
            }
        }
        let count = geometries.reduce(0) { $0 + $1.coordinates.count }
        guard count > 0, count <= 100000 else {
            throw MobileError("No supported flight geometry, or more than 100,000 coordinates.")
        }
        return FlightDocument(
            name: name, geometries: geometries, warnings: Array(Set(warnings)).sorted(), original: data,
            fileExtension: ext)
    }

    private func coordinates(_ text: String, track: Bool) throws -> [FlightCoordinate] {
        let tuples = track ? [text] : text.split(whereSeparator: { $0.isWhitespace }).map(String.init)
        return try tuples.map { tuple in
            let parts = tuple.split(whereSeparator: { track ? $0.isWhitespace : $0 == "," }).map(String.init)
            guard parts.count == 2 || parts.count == 3, let longitude = Double(parts[0]),
                let latitude = Double(parts[1])
            else { throw MobileError("Invalid flight coordinates.") }
            let altitude = parts.count == 3 ? Double(parts[2]) : nil
            let point = FlightCoordinate(latitude: latitude, longitude: longitude, altitude: altitude)
            guard point.valid, parts.count != 3 || altitude != nil else {
                throw MobileError("Flight coordinates are outside their valid range.")
            }
            return point
        }
    }
    private func gpx(_ root: FlightXMLNode) throws -> [FlightGeometry] {
        var result: [FlightGeometry] = []
        for segment in root.descendants("trkseg") + root.descendants("rte") {
            let points = try segment.children.filter { ["trkpt", "rtept"].contains($0.name) }.map { try gpxPoint($0) }
            if !points.isEmpty {
                result.append(
                    FlightGeometry(
                        name: "Recorded track", kind: "line", coordinates: points, altitudeMode: "GPX elevation"))
            }
        }
        for waypoint in root.descendants("wpt") {
            result.append(
                FlightGeometry(
                    name: waypoint.child("name")?.text ?? "Waypoint", kind: "point",
                    coordinates: [try gpxPoint(waypoint)]))
        }
        return result
    }
    private func gpxPoint(_ node: FlightXMLNode) throws -> FlightCoordinate {
        guard let latitude = Double(node.attributes["lat"] ?? ""), let longitude = Double(node.attributes["lon"] ?? "")
        else { throw MobileError("Invalid GPX coordinates.") }
        let point = FlightCoordinate(
            latitude: latitude, longitude: longitude,
            altitude: node.child("ele").flatMap { Double($0.text.trimmingCharacters(in: .whitespacesAndNewlines)) })
        guard point.valid else { throw MobileError("Invalid GPX coordinates.") }
        return point
    }
}
