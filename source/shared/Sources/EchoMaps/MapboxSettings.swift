import SwiftUI

@MainActor
public final class MapboxSettings: ObservableObject {
    @Published public private(set) var token: String
    private let defaults: UserDefaults

    public init(defaults: UserDefaults, environment: [String: String]) {
        self.defaults = defaults
        token = defaults.string(forKey: "echo.mapbox.publicToken") ?? environment["ECHO_MAPBOX_TOKEN"] ?? ""
    }

    public func save(_ token: String) {
        self.token = token.trimmingCharacters(in: .whitespacesAndNewlines)
        defaults.set(self.token, forKey: "echo.mapbox.publicToken")
    }
}
