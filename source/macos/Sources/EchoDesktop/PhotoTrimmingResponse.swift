struct PhotoTrimmingResponse: Decodable {
    let applied: Bool
    let plan: PhotoTrimmingPlan
}
