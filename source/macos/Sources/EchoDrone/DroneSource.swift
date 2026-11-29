import Foundation

package struct DroneSource: Identifiable, Hashable, Sendable {
    package let volume: URL
    let cameraFolders: [URL]
    package let name: String
    let volumeIdentity: String
    package let origin: DroneSourceOrigin

    init(
        volume: URL, cameraFolders: [URL], name: String, volumeIdentity: String,
        origin: DroneSourceOrigin = .mountedStorage
    ) {
        self.volume = volume
        self.cameraFolders = cameraFolders
        self.name = name
        self.volumeIdentity = volumeIdentity
        self.origin = origin
    }

    package var id: String { volume.path + "|" + volumeIdentity }
}
