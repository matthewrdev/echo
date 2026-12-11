import EchoMobile
import Foundation

struct PhotoMetadataGroup: Identifiable {
    let name: String
    let entries: [ImageMetadataEntry]
    var id: String { name }

    func label(for entry: ImageMetadataEntry) -> String {
        let components = entry.key.components(separatedBy: " / ")
        let prefixCount = components.count > 2 && components[0].hasPrefix("Image") ? 2 : 1
        return components.dropFirst(prefixCount).joined(separator: " / ")
    }

    static func groups(_ entries: [ImageMetadataEntry]) -> [PhotoMetadataGroup] {
        let grouped = Dictionary(grouping: entries) { entry in
            let components = entry.key.components(separatedBy: " / ")
            if components.count > 2, components[0].hasPrefix("Image") {
                return components[1].trimmingCharacters(in: CharacterSet(charactersIn: "{}"))
            }
            return components.first ?? "Other"
        }
        return grouped.keys.sorted().map { PhotoMetadataGroup(name: $0, entries: grouped[$0] ?? []) }
    }
}
