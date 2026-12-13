import SwiftUI

public struct SavedSettingRow: View {
    let name: String
    let value: Any

    public init(name: String, value: Any) {
        self.name = name
        self.value = value
    }

    public var body: some View {
        if let object = value as? [String: Any] {
            DisclosureGroup(name) {
                ForEach(object.keys.sorted(), id: \.self) { key in
                    AnyView(
                        SavedSettingRow(
                            name: key.replacingOccurrences(
                                of: "([a-z0-9])([A-Z])", with: "$1 $2", options: .regularExpression
                            ).capitalized, value: object[key]!))
                }
            }
        } else if let array = value as? [Any] {
            DisclosureGroup("\(name) (\(array.count))") {
                ForEach(array.indices, id: \.self) { index in
                    AnyView(SavedSettingRow(name: "\(index + 1)", value: array[index]))
                }
            }
        } else {
            LabeledContent(name, value: formatted).textSelection(.enabled)
        }
    }

    private var formatted: String {
        if value is NSNull { return "Not set" }
        if let number = value as? NSNumber {
            if CFGetTypeID(number) == CFBooleanGetTypeID() { return number.boolValue ? "Yes" : "No" }
            return number.stringValue
        }
        return String(describing: value)
    }
}
