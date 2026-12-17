import Foundation

package struct DroneImportEntry: Encodable {
    package let path: String
    package let set: String

    package init(path: String, set: String) {
        self.path = path
        self.set = set
    }
}
