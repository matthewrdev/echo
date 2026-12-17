import Foundation

struct MobileReceiverProgress: Decodable, Sendable {
    let sequence: Int
    let activeRequests: Int
    let activeUploads: Int
    let receivedBytes: Int64
    let confirmedPhotos: Int
    let failedUploads: Int
    let activity: String
    let failed: Bool

    var status: String {
        if activeUploads > 0 {
            return activeUploads == 1 ? "Receiving 1 photo…" : "Receiving \(activeUploads) photos…"
        }
        if activeRequests > 0 { return "Syncing with iPhone…" }
        if failed { return "Request failed. Check your iPhone." }
        switch activity {
        case "settings": return "Project settings sent"
        case "save": return "Project changes saved"
        case "catalog": return "Photo list checked"
        case "download": return "Photo sent to iPhone"
        case "upload": return "Ready for more photos"
        default: return "iPhone contacted this Mac"
        }
    }

    var summary: String {
        let size = ByteCountFormatter.string(fromByteCount: receivedBytes, countStyle: .decimal)
        let count = confirmedPhotos == 1 ? "1 photo" : "\(confirmedPhotos) photos"
        return "\(count) confirmed · \(size) received"
    }
}
