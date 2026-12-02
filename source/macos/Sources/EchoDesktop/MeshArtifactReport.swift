struct MeshArtifactReport: Decodable {
    let topology: MeshTopologySummary?
    let closeHull: Bool?
    let measurementHull: Bool?
    let hullArtifact: String?

    var detail: String? {
        guard let topology else { return nil }
        if measurementHull == true {
            return topology.detail + " · separate inferred measurement hull saved"
        }
        return topology.detail + (closeHull == true ? " · includes inferred surfaces" : "")
    }
}
