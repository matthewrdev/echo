import Foundation

public struct MatchInspection: Codable, Sendable {
    public let a: String
    public let b: String
    public let widthA: Int
    public let widthB: Int
    public let height: Int
    public let total: Int
    public let matches: [InspectionMatch]

    public func validate() throws {
        guard widthA > 0, widthA <= 32768, widthB > 0, widthB <= 32768,
            height > 0, height <= 32768, matches.count <= 2000,
            matches.allSatisfy({ $0.a.count == 2 && $0.b.count == 2 && ($0.a + $0.b).allSatisfy(\.isFinite) })
        else { throw MobileError("Invalid saved match inspection.") }
    }
}
