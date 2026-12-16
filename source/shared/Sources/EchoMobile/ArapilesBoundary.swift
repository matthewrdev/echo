import Foundation

public struct ArapilesBoundary {
    public init() {}

    public func download() async throws -> BoundarySnapshot {
        let url = URL(
            string:
                "https://opendata.maps.vic.gov.au/geoserver/wfs?service=WFS&version=1.0.0&request=GetFeature&typeName=open-data-platform:parkres&outputFormat=application/json&srsName=EPSG:4326&CQL_FILTER=prims_id%3D3342"
        )!
        let request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 30)
        let (data, response) = try await URLSession.shared.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else {
            throw MobileError("Victoria’s PARKRES service is unavailable. Try again later.")
        }
        return try decode(data)
    }

    public func decode(_ data: Data) throws -> BoundarySnapshot {
        let name = "Mount Arapiles-Tooan State Park"
        guard let result = try JSONSerialization.jsonObject(with: data) as? [String: Any],
            let features = result["features"] as? [[String: Any]], !features.isEmpty,
            features.count == result["numberMatched"] as? Int,
            let timestamp = result["timeStamp"] as? String, timestamp.count >= 10
        else { throw MobileError("Incomplete PARKRES download. The saved boundary has been kept.") }

        var rings: [[ProcessingCoordinate]] = []
        for feature in features {
            guard let properties = feature["properties"] as? [String: Any],
                properties["prims_id"] as? Int == 3342, properties["name"] as? String == name,
                let geometry = feature["geometry"] as? [String: Any],
                geometry["type"] as? String == "MultiPolygon",
                let parts = geometry["coordinates"] as? [[[[Double]]]], !parts.isEmpty
            else { throw MobileError("Unexpected PARKRES feature for Mount Arapiles.") }
            for part in parts {
                guard part.count == 1, let ring = part.first, ring.count >= 4, ring.first == ring.last else {
                    throw MobileError("Unsupported park geometry. Check the boundary for holes or incomplete rings.")
                }
                rings.append(
                    try ring.dropLast().map { point in
                        guard point.count >= 2, (141...142).contains(point[0]), (-37 ... -36).contains(point[1]) else {
                            throw MobileError("Unexpected coordinate outside the Arapiles region.")
                        }
                        return ProcessingCoordinate(latitude: point[1], longitude: point[0])
                    })
            }
        }
        return BoundarySnapshot(
            name: name, source: "Victoria DEECA PARKRES 3342 (CC BY 4.0)",
            retrieved: String(timestamp.prefix(10)), rings: rings)
    }
}
