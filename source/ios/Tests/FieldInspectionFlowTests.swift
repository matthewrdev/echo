import XCTest

final class FieldInspectionFlowTests: XCTestCase {
    func testRecordedPhotoSupport() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-field-support-validation"]
        guard fixture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the field inspection fixture") }
        fixture.tap()
        app.buttons["Coverage"].tap()
        app.buttons["Photo support"].tap()
        XCTAssertTrue(app.segmentedControls.buttons["Viewing angle"].waitForExistence(timeout: 10))
        app.segmentedControls.buttons["Photo count"].tap()
        XCTAssertTrue(app.staticTexts["2 photos"].exists)
        XCTAssertFalse(app.staticTexts["Suggested next viewpoints"].exists)
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Photo support colour legend"
        screenshot.lifetime = .keepAlways
        add(screenshot)
    }

    func testQualityAndOfflineRegion() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "Field inspection validation"))
            .firstMatch
        guard capture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the field capture fixture") }
        capture.tap()
        app.buttons["Map"].firstMatch.tap()
        app.buttons["Project actions"].tap()
        let offline = app.buttons["Offline download"]
        XCTAssertTrue(offline.waitForExistence(timeout: 10))
        offline.tap()
        let download = app.buttons["Download region"]
        let refresh = app.buttons["Refresh download"]
        XCTAssertTrue(download.waitForExistence(timeout: 10) || refresh.exists)
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Offline map download action"
        screenshot.lifetime = .keepAlways
        add(screenshot)
    }
}
