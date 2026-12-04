struct PhotoTrimmingPlan: Decodable {
    let projectId: String
    let revision: Int
    let enabledBefore: Int
    let enabledAfter: Int
    let duplicateCount: Int
    let groups: [PhotoTrimmingGroup]
    let scale: PhotoTrimmingScale?
}
