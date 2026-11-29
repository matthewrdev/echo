import Foundation

public struct QuickTransferCredentials: Sendable {
    public let ssid: String
    public let password: String

    public init(ssid: String, password: String) {
        self.ssid = ssid
        self.password = password
    }
}
