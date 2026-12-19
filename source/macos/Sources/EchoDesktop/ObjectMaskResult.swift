struct ObjectMaskResult: Decodable {
    let imageId: String
    let mask: SourceObjectMask
    let exclusionRegions: [ExclusionRegion]
}
