import Foundation

enum CaptureGuidanceMode: String, CaseIterable {
    case off = "Off"
    case ghost = "Ghost"
    case guided = "Guided"

    static func load(from defaults: UserDefaults) -> Self {
        if let value = defaults.string(forKey: "capture-guidance-mode"), let mode = Self(rawValue: value) {
            return mode
        }
        return defaults.object(forKey: "capture-guidance-enabled") as? Bool == false ? .off : .ghost
    }

    func save(to defaults: UserDefaults) {
        defaults.set(rawValue, forKey: "capture-guidance-mode")
    }

    var icon: String {
        switch self {
        case .off: return "viewfinder"
        case .ghost: return "rectangle.on.rectangle"
        case .guided: return "viewfinder.circle.fill"
        }
    }
}
