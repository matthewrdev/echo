struct PhotoTrimmingGroup: Decodable, Identifiable {
    let keep: Photo
    let duplicates: [Photo]
    var id: String { keep.id }
}
