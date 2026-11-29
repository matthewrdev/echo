import Foundation

struct ProjectCloneResult: Decodable {
    let project: String
    let data: ProjectData
}
