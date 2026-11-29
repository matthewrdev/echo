import EchoDiagnostics
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferWiFiTests: XCTestCase {
    @MainActor
    func testWaitsForRequestedNetworkAfterConfigurationSucceeds() async throws {
        let network = ScriptedWiFiNetwork()
        network.networks = [nil, "home", "drone"]
        let connection = makeConnection(network)
        try await connection.join(credentials)
        XCTAssertEqual(network.reads, 3)
        XCTAssertTrue(network.removed.isEmpty)
        connection.leave()
        XCTAssertEqual(network.removed, ["drone"])
    }

    @MainActor
    func testWrongNetworkTimesOutAndRetryCanSucceed() async throws {
        let network = ScriptedWiFiNetwork()
        network.networks = ["home"]
        let connection = makeConnection(network, timeout: .zero)
        do {
            try await connection.join(credentials)
            XCTFail("Configuring Wi-Fi must not imply association")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("could not confirm"))
        }
        XCTAssertEqual(network.removed, ["drone"])
        network.networks = ["drone"]
        try await connection.join(credentials)
    }

    @MainActor
    func testCancellationCleansUpAnApplyThatFinishesLate() async throws {
        let network = ScriptedWiFiNetwork()
        network.holdApply = true
        let connection = makeConnection(network)
        let task = Task { try await connection.join(credentials) }
        while !network.didApply { await Task.yield() }
        task.cancel()
        network.finishApply()
        do {
            try await task.value
            XCTFail("Cancelled join should fail")
        } catch is CancellationError {}
        XCTAssertEqual(network.reads, 0)
        XCTAssertEqual(network.removed, ["drone"])
    }

    @MainActor
    func testLeavingDuringApplyCannotReportSuccessfulJoin() async throws {
        let network = ScriptedWiFiNetwork()
        network.holdApply = true
        network.networks = ["drone"]
        let connection = makeConnection(network)
        let task = Task { try await connection.join(credentials) }
        while !network.didApply { await Task.yield() }
        connection.leave()
        network.finishApply()
        do {
            try await task.value
            XCTFail("Dismissed join should fail")
        } catch is CancellationError {}
        XCTAssertEqual(network.reads, 0)
        XCTAssertEqual(network.removed, ["drone", "drone"])
    }

    @MainActor
    func testConfigurationFailureDoesNotCheckAssociation() async throws {
        let network = ScriptedWiFiNetwork()
        network.applyError = NSError(domain: "WiFi", code: 7)
        let connection = makeConnection(network)
        do {
            try await connection.join(credentials)
            XCTFail("Rejected configuration should fail")
        } catch {
            XCTAssertEqual((error as NSError).code, 7)
        }
        XCTAssertEqual(network.reads, 0)
        XCTAssertEqual(network.removed, ["drone"])
    }

    private var credentials: QuickTransferCredentials {
        QuickTransferCredentials(ssid: "drone", password: "private-password")
    }

    @MainActor
    private func makeConnection(_ network: ScriptedWiFiNetwork, timeout: Duration = .seconds(1))
        -> QuickTransferWiFiConnection
    {
        QuickTransferWiFiConnection(
            network: network, logger: ConsoleEchoLogger(subsystem: "echo.tests"),
            timeout: timeout, pollInterval: .milliseconds(1))
    }
}
