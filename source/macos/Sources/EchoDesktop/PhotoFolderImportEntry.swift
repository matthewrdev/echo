import Foundation

struct PhotoFolderImportEntry: Identifiable {
    let directory: URL
    var setName: String
    var id: String { directory.path }
}
