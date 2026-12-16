import XCTest

final class ViewerCleanupTests: XCTestCase {
    func testFullScreenEditorAndMetadataGroups() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-quality-ui"]
        guard fixture.waitForExistence(timeout: 10) else { throw XCTSkip("Install the quality UI fixture") }
        fixture.tap()
        app.buttons["Edit and measure model"].tap()
        let viewport = app.descendants(matching: .any).matching(identifier: "reconstruction-viewport").firstMatch
        XCTAssertTrue(viewport.waitForExistence(timeout: 30))
        XCTAssertGreaterThan(viewport.frame.height, app.frame.height * 0.75)
        app.buttons["Editing tools"].tap()
        app.buttons["Crop"].tap()
        XCTAssertTrue(app.buttons["Apply crop"].waitForExistence(timeout: 5))
        XCTAssertFalse(app.sliders["Minimum width"].exists)
        attach(app, "Full-screen model editor")
        app.buttons["Finish tool"].tap()
        app.buttons["Editing tools"].tap()
        app.buttons["Colour"].tap()
        XCTAssertTrue(app.sliders["Exposure"].waitForExistence(timeout: 5))
        attach(app, "Colour adjustment sheet")
        app.navigationBars["Colour"].buttons["Done"].tap()
        app.navigationBars.buttons.element(boundBy: 0).tap()
        app.buttons["Share GLB model"].tap()
        toggle(app.switches["Include Echo metadata"])
        XCTAssertTrue(app.switches["Location and coordinates"].waitForExistence(timeout: 15))
        XCTAssertTrue(app.switches["Project and run"].exists)
        toggle(app.switches["Project and run"])
        app.buttons["Values"].firstMatch.tap()
        attach(app, "Selectable GLB metadata")
    }

    func testOfflineDownloadIsAMapAction() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = app.staticTexts["Map validation"].firstMatch
        guard fixture.waitForExistence(timeout: 10) else { throw XCTSkip("Install the GPS map fixture") }
        fixture.tap()
        app.buttons["Map"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Offline download"].waitForExistence(timeout: 15))
        let offline = app.buttons["Offline download"]
        XCTAssertFalse(app.buttons["Fit capture"].exists)
        XCTAssertFalse(app.buttons["map-style-cycle"].exists)
        XCTAssertFalse(app.buttons["Sample terrain"].exists)
        let layers = app.buttons["map-layers"]
        XCTAssertEqual(offline.frame.midX, layers.frame.midX, accuracy: 3)
        XCTAssertGreaterThan(layers.frame.midX, app.frame.width * 0.7)
        attach(app, "Unified capture map controls")
        offline.tap()
        XCTAssertTrue(app.buttons["Download region"].waitForExistence(timeout: 5))
        attach(app, "Offline download sheet")
    }

    private func toggle(_ element: XCUIElement) {
        element.coordinate(withNormalizedOffset: CGVector(dx: 1, dy: 0.5))
            .withOffset(CGVector(dx: -25, dy: 0)).tap()
    }

    private func attach(_ app: XCUIApplication, _ name: String) {
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
