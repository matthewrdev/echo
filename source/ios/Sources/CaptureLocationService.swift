import CoreLocation
import CoreMotion
import EchoDiagnostics
import EchoMobile

@MainActor
final class CaptureLocationService: NSObject, ObservableObject, @preconcurrency CLLocationManagerDelegate {
    private let logger: any EchoLogging
    private let manager: CLLocationManager
    private let motion: CMMotionManager
    private var active = false
    var imageRotationDegrees = 90.0
    var lensFieldOfView = 60.0
    var sensorAspectRatio = 4.0 / 3.0
    @Published private(set) var status = "Location unavailable"
    private var location: CLLocation?

    init(manager: CLLocationManager, motion: CMMotionManager, logger: any EchoLogging) {
        self.logger = logger
        self.manager = manager
        self.motion = motion
        super.init()
        manager.delegate = self
        manager.desiredAccuracy = kCLLocationAccuracyBest
        manager.distanceFilter = kCLDistanceFilterNone
    }

    func start() {
        active = true
        manager.requestWhenInUseAuthorization()
        updateAuthorization()
    }

    func stop() {
        active = false
        manager.stopUpdatingLocation()
        motion.stopDeviceMotionUpdates()
        location = nil
    }

    func snapshot() -> PhotoLocation? {
        guard active, let location, location.horizontalAccuracy >= 0,
            abs(location.timestamp.timeIntervalSinceNow) <= 10
        else { return nil }
        let sample = motion.deviceMotion.flatMap {
            abs(ProcessInfo.processInfo.systemUptime - $0.timestamp) <= 2 ? $0 : nil
        }
        let heading = sample.flatMap { sample -> Double? in
            guard sample.magneticField.accuracy != .uncalibrated else { return nil }
            let matrix = sample.attitude.rotationMatrix
            return RearCameraHeading.degrees(m31: matrix.m31, m32: matrix.m32)
        }
        let pitch = sample.map { asin(max(-1, min(1, -$0.attitude.rotationMatrix.m33))) * 180 / .pi }
        let roll = sample.map { sample in
            let matrix = sample.attitude.rotationMatrix
            let angle = (90 - imageRotationDegrees) * .pi / 180
            let rightUp = cos(angle) * matrix.m13 - sin(angle) * matrix.m23
            let imageUp = sin(angle) * matrix.m13 + cos(angle) * matrix.m23
            return atan2(-rightUp, imageUp) * 180 / .pi
        }
        let shortFov = 2 * atan(tan(lensFieldOfView * .pi / 360) / sensorAspectRatio) * 180 / .pi
        let portrait = abs(sin(imageRotationDegrees * .pi / 180)) > 0.5
        return PhotoLocation(
            latitude: location.coordinate.latitude, longitude: location.coordinate.longitude,
            accuracy: location.horizontalAccuracy, heading: heading,
            horizontalFieldOfView: portrait ? shortFov : lensFieldOfView,
            pitch: pitch, roll: roll, verticalFieldOfView: portrait ? lensFieldOfView : shortFov,
            altitude: location.verticalAccuracy >= 0 ? location.altitude : nil)

    }

    func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) { updateAuthorization() }

    func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        location = locations.last
        status = snapshot().map { "GPS ±\(Int(($0.accuracy ?? 0).rounded())) m" } ?? "Waiting for GPS"
    }

    func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {
        logger.failure("location.update", error: error)
        status = "Location unavailable · photos still save"
    }

    private func updateAuthorization() {
        guard active else { return }
        logger.info("location.authorization", fields: ["status": String(manager.authorizationStatus.rawValue)])
        switch manager.authorizationStatus {
        case .authorizedAlways, .authorizedWhenInUse:
            status = "Waiting for GPS"
            manager.startUpdatingLocation()
            if motion.isDeviceMotionAvailable,
                CMMotionManager.availableAttitudeReferenceFrames().contains(.xTrueNorthZVertical)
            {
                motion.deviceMotionUpdateInterval = 0.1
                motion.startDeviceMotionUpdates(using: .xTrueNorthZVertical)
            }
        case .denied, .restricted:
            location = nil
            motion.stopDeviceMotionUpdates()
            status = "Location off · enable in Settings"
        default: status = "Location optional · photos still save"
        }
    }
}
