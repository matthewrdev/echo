import Foundation

struct RegionPreview: Decodable {
    let revision: Int
    let initial: Int
    let steps: [RegionFilterStep]
    let included: Set<String>

    func photos(in photos: [Photo], scope: RegionPhotoScope, query: String) -> [Photo] {
        photos.filter { photo in
            let matches = scope == .all || included.contains(photo.id) == (scope == .included)
            return matches
                && (query.isEmpty || photo.name.localizedCaseInsensitiveContains(query)
                    || photo.camera.localizedCaseInsensitiveContains(query)
                    || photo.sets.contains { $0.localizedCaseInsensitiveContains(query) })
        }
    }
}
