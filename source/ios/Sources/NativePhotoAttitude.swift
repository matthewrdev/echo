import EchoMobile

struct NativePhotoAttitude: Encodable, Sendable {
    let yaw: Double
    let pitch: Double
    let roll: Double

    init?(_ location: PhotoLocation) {
        guard let heading = location.heading, let pitch = location.pitch,
            heading.isFinite, pitch.isFinite
        else { return nil }
        yaw = heading
        self.pitch = pitch
        roll = location.roll ?? 0
    }
}
