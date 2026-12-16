import Foundation

public struct CapturePhotoGroups: Codable, Equatable {
    private var memberships: [String: Set<String>] = [:]

    public init() {}

    private func key(_ photo: URL) -> String {
        String(photo.deletingPathExtension().lastPathComponent.suffix(64))
    }

    public func sections(for photos: [URL]) -> [CapturePhotoGroup] {
        var grouped: [String: [URL]] = [:]
        var ungrouped: [URL] = []
        for photo in photos {
            if let names = memberships[key(photo)], !names.isEmpty {
                for name in names { grouped[name, default: []].append(photo) }
            } else {
                ungrouped.append(photo)
            }
        }
        var sections = grouped.keys.sorted().map { CapturePhotoGroup(name: $0, photos: grouped[$0] ?? []) }
        if !ungrouped.isEmpty { sections.append(CapturePhotoGroup(name: nil, photos: ungrouped)) }
        return sections
    }

    public mutating func include(_ photos: Set<URL>, in name: String) {
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        for photo in photos { memberships[key(photo), default: []].insert(name) }
    }

    public mutating func merge(_ photo: DesktopOriginalPhoto) {
        guard !photo.sets.isEmpty else { return }
        memberships[photo.sha256, default: []].formUnion(photo.sets)
    }

    public mutating func remove(_ photos: Set<URL>, from name: String? = nil) {
        for photo in photos {
            let id = key(photo)
            if let name {
                memberships[id]?.remove(name)
                if memberships[id]?.isEmpty == false { continue }
            }
            memberships[id] = nil
        }
    }
}
