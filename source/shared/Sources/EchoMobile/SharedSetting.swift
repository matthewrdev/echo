import Foundation

// Keep advanced desktop settings intact when a phone edits a single field.
public enum SharedSetting: Codable, Equatable, Sendable {
    case number(Double)
    case flag(Bool)
    case text(String)
    case array([Self])
    case object([String: Self])
    case null

    public init(from decoder: Decoder) throws {
        let value = try decoder.singleValueContainer()
        if value.decodeNil() {
            self = .null
        } else if let flag = try? value.decode(Bool.self) {
            self = .flag(flag)
        } else if let number = try? value.decode(Double.self) {
            self = .number(number)
        } else if let text = try? value.decode(String.self) {
            self = .text(text)
        } else if let items = try? value.decode([Self].self) {
            self = .array(items)
        } else {
            self = .object(try value.decode([String: Self].self))
        }
    }

    public func encode(to encoder: Encoder) throws {
        var value = encoder.singleValueContainer()
        switch self {
        case .number(let number): try value.encode(number)
        case .flag(let flag): try value.encode(flag)
        case .text(let text): try value.encode(text)
        case .array(let items): try value.encode(items)
        case .object(let items): try value.encode(items)
        case .null: try value.encodeNil()
        }
    }
}
