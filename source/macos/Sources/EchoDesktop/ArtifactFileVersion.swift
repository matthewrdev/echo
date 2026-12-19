import Darwin
import Foundation

struct ArtifactFileVersion: Equatable {
    let file: URL
    private let inode: ino_t?
    private let size: off_t?
    private let seconds: Int?
    private let nanoseconds: Int?

    init(file: URL) {
        self.file = file
        var info = stat()
        let found = file.withUnsafeFileSystemRepresentation { path in
            path.map { stat($0, &info) == 0 } ?? false
        }
        inode = found ? info.st_ino : nil
        size = found ? info.st_size : nil
        seconds = found ? info.st_ctimespec.tv_sec : nil
        nanoseconds = found ? info.st_ctimespec.tv_nsec : nil
    }

    var isCurrent: Bool { self == ArtifactFileVersion(file: file) }
}
