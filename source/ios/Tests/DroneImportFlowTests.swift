import XCTest

final class DroneImportFlowTests: XCTestCase {
    func testDirectDroneImportEntryAndDismissal() {
        let app = XCUIApplication()
        app.launch()
        app.buttons["New capture"].tap()
        let name = "DJI test \(UUID().uuidString.prefix(6))"
        let field = app.alerts.textFields["Capture name"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap()
        field.typeText(name)
        app.alerts.buttons["Create"].tap()
        let capture = app.staticTexts[name]
        XCTAssertTrue(capture.waitForExistence(timeout: 5))
        capture.tap()
        app.tabBars.buttons["Photos"].tap()
        let entry = app.buttons["import-from-dji"]
        XCTAssertTrue(entry.waitForExistence(timeout: 5))
        entry.tap()
        XCTAssertTrue(app.buttons["Scan again"].waitForExistence(timeout: 5))
        XCTAssertFalse(app.staticTexts["Experimental Mini 3 Pro support · JPEG photos"].exists)
        XCTAssertFalse(
            app.staticTexts["Connect directly to your landed drone to copy photos into this capture."].exists)
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Direct DJI import"
        screenshot.lifetime = .keepAlways
        add(screenshot)
        app.buttons["Done"].tap()
        XCTAssertTrue(entry.waitForExistence(timeout: 5))
    }
}
