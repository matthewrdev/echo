import AppKit
import EchoDiagnostics
import EchoDrone
import EchoQuickTransfer
import SwiftUI
import XCTest

@testable import EchoDesktop

final class WirelessDroneViewTests: XCTestCase {
    @MainActor
    func testNativeWirelessImportLayoutWithLoadedAlbum() async throws {
        try WindowedTests.requireOptIn()
        let suite = "EchoTests.Wireless.\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let cli = TestPhotoImportCLIClient()
        let imports = DroneImportViewModel(
            service: DroneImportService(cli: cli, reader: DroneSourceReader(), grouping: DroneImportGrouping()))
        let workspace = WorkspaceViewModel(
            client: CLIProjectClient(cli: cli), project: "",
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard(),
            fileDialogLocations: FileDialogLocations(defaults: defaults))
        let drone = ScriptedWirelessDrone()
        drone.pages = [
            [
                QuickTransferPhoto(id: 1, byteCount: 8_000_000, capturedAt: Date(timeIntervalSince1970: 1_796_000_000)),
                QuickTransferPhoto(id: 2, byteCount: 9_000_000, capturedAt: Date(timeIntervalSince1970: 1_796_000_005)),
            ]
        ]
        let model = WirelessDroneImportModel(
            bluetooth: drone, wifi: drone, session: drone, downloader: drone,
            downloads: WirelessDroneDownloadStore(
                files: .default, root: FileManager.default.temporaryDirectory, reader: DroneSourceReader()),
            logger: ConsoleEchoLogger(subsystem: "echo.tests"))
        model.scan()
        while model.busy { try await Task.sleep(for: .milliseconds(1)) }
        model.connect(try XCTUnwrap(model.devices.first))
        while model.busy { try await Task.sleep(for: .milliseconds(1)) }
        model.selection = [1]
        let host = NSHostingView(
            rootView: WirelessDroneImportView(model: model, imports: imports, workspace: workspace)
                .environment(\.colorScheme, .light).background(Color.white))
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: 1100, height: 700),
            styleMask: [.titled, .resizable], backing: .buffered, defer: false)
        window.contentView = host
        window.orderFront(nil)
        defer { window.orderOut(nil) }
        host.layoutSubtreeIfNeeded()
        try await Task.sleep(for: .milliseconds(300))
        XCTAssertGreaterThanOrEqual(host.bounds.width, 940)
        let bitmap = try XCTUnwrap(host.bitmapImageRepForCachingDisplay(in: host.bounds))
        host.cacheDisplay(in: host.bounds, to: bitmap)
        let data = try XCTUnwrap(bitmap.representation(using: .png, properties: [:]))
        try data.write(to: URL(fileURLWithPath: "/tmp/echo-wireless-import-preview.png"))
    }
}
