import Foundation

public struct MonitorPreferences: Codable, Sendable {
    public let login: Bool
    public let requiresApproval: Bool
    public let notifications: Bool
    public let alerts: [String: Bool]
    public let permission: String

    public init(login: Bool, requiresApproval: Bool, defaults: UserDefaults) {
        self.login = login
        self.requiresApproval = requiresApproval
        notifications = defaults.bool(forKey: "monitorNotifications")
        permission = defaults.string(forKey: "monitorPermission") ?? "unknown"
        alerts = Dictionary(
            uniqueKeysWithValues: MonitorAlert.allCases.map {
                ($0.rawValue, defaults.object(forKey: "monitorAlert." + $0.rawValue) as? Bool ?? true)
            })
    }
}
