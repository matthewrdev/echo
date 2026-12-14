import EchoMobile
import Foundation

struct ProcessingThermalPolicy {
    private var lastSerious: TimeInterval?
    private var lastWarm: TimeInterval?

    // Targets for cooperative work slices, independent of reconstruction quality.
    mutating func duty(for state: ProcessInfo.ThermalState, at uptime: TimeInterval) throws -> Int32 {
        switch state {
        case .critical:
            throw MobileError("Processing stopped at critical temperature. Let the device cool before continuing.")
        case .serious:
            lastSerious = uptime
            lastWarm = uptime
            return 0
        case .fair:
            lastWarm = uptime
        case .nominal:
            break
        @unknown default:
            lastWarm = uptime
        }

        if let lastSerious, uptime - lastSerious < 30 { return 40 }
        if let lastWarm {
            let recovery = uptime - lastWarm
            if recovery < 30 { return 65 }
            if recovery < 60 { return 85 }
        }
        return 100
    }
}
