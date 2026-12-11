import EchoMobile
import Foundation
import Security

struct KeychainDesktopPairingStore: DesktopPairingStore {
    private var query: [String: Any] {
        [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: "com.alphaoutdoors.echo.mobile.desktop-pairing",
            kSecAttrAccount as String: "last-project",
        ]
    }

    func load() throws -> DesktopPairing? {
        var request = query
        request[kSecReturnData as String] = true
        request[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(request as CFDictionary, &result)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = result as? Data else {
            throw MobileError("The saved desktop connection could not be read.")
        }
        let pairing = try JSONDecoder().decode(DesktopPairing.self, from: data)
        _ = try pairing.validatedURL()
        return pairing
    }

    func save(_ pairing: DesktopPairing) throws {
        _ = try pairing.validatedURL()
        let data = try JSONEncoder().encode(pairing)
        var status = SecItemUpdate(query as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        if status == errSecItemNotFound {
            var request = query
            request[kSecValueData as String] = data
            request[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
            status = SecItemAdd(request as CFDictionary, nil)
        }
        guard status == errSecSuccess else { throw MobileError("The desktop connection could not be saved.") }
    }

    func remove() throws {
        let status = SecItemDelete(query as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else {
            throw MobileError("The saved desktop connection could not be removed.")
        }
    }
}
