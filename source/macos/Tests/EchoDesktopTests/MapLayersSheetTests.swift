import AppKit
import EchoMaps
import SwiftUI
import XCTest

final class MapLayersSheetTests: XCTestCase {
    @MainActor
    func testLayerButtonPresentsWindowModalSheet() async throws {
        try WindowedTests.requireOptIn()
        let button = MapLayersButton {
            MapCameraLayers(count: 10, cameras: .constant(true), frustums: .constant(true), distance: .constant(20))
            MapLayerToggle("Output boundary", symbol: "pentagon", color: .green, isOn: .constant(true))
        }
        let view = NSHostingView(rootView: button.frame(width: 720, height: 600))
        let window = NSWindow(
            contentRect: CGRect(x: 0, y: 0, width: 720, height: 600),
            styleMask: [.titled], backing: .buffered, defer: false)
        window.contentView = view
        window.makeKeyAndOrderFront(nil)
        defer {
            if let sheet = window.attachedSheet { window.endSheet(sheet) }
            window.orderOut(nil)
        }
        try await Task.sleep(for: .milliseconds(250))
        let point = view.convert(CGPoint(x: view.bounds.midX, y: view.bounds.midY), to: nil)
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            window.sendEvent(
                try XCTUnwrap(
                    NSEvent.mouseEvent(
                        with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                        windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)))
        }
        for _ in 0..<40 where window.attachedSheet == nil {
            try await Task.sleep(for: .milliseconds(50))
        }
        let sheet = try XCTUnwrap(window.attachedSheet)
        XCTAssertTrue(sheet.sheetParent === window)
    }
}
