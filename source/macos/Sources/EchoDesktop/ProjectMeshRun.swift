import Foundation

struct ProjectMeshRun: Decodable {
    let created: String
    let artifacts: [String: String]
    let progress: ProjectRunTimestamp?

    var lastProcessed: Date? {
        for timestamp in [progress?.updated, created].compactMap({ $0 }) {
            if let date = (try? Date.ISO8601FormatStyle(includingFractionalSeconds: true).parse(timestamp))
                ?? (try? Date.ISO8601FormatStyle().parse(timestamp))
            {
                return date
            }
        }
        return nil
    }
}
