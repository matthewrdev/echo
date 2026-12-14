import XCTest

@testable import EchoMobileApp

final class ProcessingThermalPolicyTests: XCTestCase {
    func testThrottlingAndGradualRecovery() throws {
        var policy = ProcessingThermalPolicy()
        XCTAssertEqual(try policy.duty(for: .nominal, at: 0), 100)
        XCTAssertEqual(try policy.duty(for: .fair, at: 1), 65)
        XCTAssertEqual(try policy.duty(for: .serious, at: 2), 0)
        XCTAssertEqual(try policy.duty(for: .serious, at: 100), 0)
        XCTAssertEqual(try policy.duty(for: .fair, at: 101), 40)
        XCTAssertEqual(try policy.duty(for: .fair, at: 140), 65)
        XCTAssertEqual(try policy.duty(for: .nominal, at: 141), 65)
        XCTAssertEqual(try policy.duty(for: .nominal, at: 170), 85)
        XCTAssertEqual(try policy.duty(for: .nominal, at: 200), 100)
        XCTAssertThrowsError(try policy.duty(for: .critical, at: 201))
    }
}
