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
        let suggestion = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Region 1")).firstMatch
        XCTAssertTrue(suggestion.waitForExistence(timeout: 5))
        suggestion.tap()
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Recorded support and suggested viewpoint"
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
        app.buttons["Check capture quality"].tap()
        XCTAssertTrue(app.navigationBars["Capture quality"].waitForExistence(timeout: 5))
        XCTAssertTrue(
            app.staticTexts.matching(NSPredicate(format: "label CONTAINS %@", "Possible blur")).firstMatch
                .waitForExistence(timeout: 10))
        app.navigationBars.buttons.element(boundBy: 0).tap()
        app.tabBars.buttons["Map"].tap()
        let offline = app.buttons["Offline field map"]
        XCTAssertTrue(offline.waitForExistence(timeout: 10))
        offline.tap()
        let download = app.buttons["Download region"]
        let refresh = app.buttons["Refresh download"]
        XCTAssertTrue(download.waitForExistence(timeout: 10) || refresh.exists)
        if download.exists { download.tap() } else { refresh.tap() }
        XCTAssertTrue(app.buttons["Refresh download"].waitForExistence(timeout: 120))
        let toggle = app.switches["Use downloaded map only"]
        toggle.coordinate(withNormalizedOffset: CGVector(dx: 0.95, dy: 0.5)).tap()
        XCTAssertTrue(app.staticTexts["Offline mode · downloaded map data only"].waitForExistence(timeout: 5))
        // Move the map with Mapbox networking disabled to exercise downloaded resources.
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.4)).press(
            forDuration: 0.1,
            thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.55, dy: 0.45)))
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Downloaded field map with Mapbox network disabled"
        screenshot.lifetime = .keepAlways
        add(screenshot)
        toggle.tap()
    }
}
