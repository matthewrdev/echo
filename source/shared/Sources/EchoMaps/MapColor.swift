import SwiftUI

public struct MapColor {
    public init() {}

    public func hex(_ color: Color) -> String {
        #if os(macOS)
            let value = NSColor(color).usingColorSpace(.deviceRGB) ?? .systemBlue
            let red = value.redComponent
            let green = value.greenComponent
            let blue = value.blueComponent
        #else
            var red: CGFloat = 0
            var green: CGFloat = 0
            var blue: CGFloat = 0
            var alpha: CGFloat = 0
            UIColor(color).getRed(&red, green: &green, blue: &blue, alpha: &alpha)
        #endif
        return String(format: "#%02x%02x%02x", Int(red * 255), Int(green * 255), Int(blue * 255))
    }
}
