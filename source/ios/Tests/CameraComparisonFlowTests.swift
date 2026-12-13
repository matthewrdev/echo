import XCTest

final class CameraComparisonFlowTests: XCTestCase {
    func testCameraSelectionComparisonAndConsistentMap() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-camera-ui"]
        guard fixture.waitForExistence(timeout: 10) else { throw XCTSkip("Install the camera comparison UI fixture") }
        fixture.tap()
        let viewport = app.descendants(matching: .any).matching(identifier: "reconstruction-viewport").firstMatch
        XCTAssertTrue(viewport.waitForExistence(timeout: 15))
        viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5)).tap()
        XCTAssertTrue(app.buttons["Deselect camera"].waitForExistence(timeout: 10))
        XCTAssertTrue(app.buttons["Source photograph"].exists)
        XCTAssertTrue(app.images["Reconstructed camera view"].waitForExistence(timeout: 10))
        attach(app, "Selected camera comparison")
        app.buttons["Deselect camera"].tap()
        XCTAssertFalse(app.buttons["Source photograph"].exists)
        viewport.pinch(withScale: 1.3, velocity: 1)
        viewport.pinch(withScale: 0.8, velocity: -1)
        app.buttons["Model on map"].tap()
        let style = app.buttons["map-style-cycle"]
        XCTAssertTrue(style.waitForExistence(timeout: 15))
        let previous = style.label
        style.tap()
        XCTAssertNotEqual(style.label, previous)
        app.buttons["Camera frustums"].tap()
        XCTAssertTrue(app.switches["Show camera frustums"].waitForExistence(timeout: 5))
        app.navigationBars["Camera frustums"].buttons["Done"].tap()
        attach(app, "Consistent result map and frustums")
        app.navigationBars["Model on map"].buttons.element(boundBy: 0).tap()
        app.buttons["Quality report"].tap()
        attach(app, "Grouped quality report")
        let photos = app.buttons["quality-photos"]
        for _ in 0..<12 {
            if photos.isHittable { break }
            app.swipeUp()
        }
        photos.tap()
        XCTAssertTrue(app.navigationBars["Photo details"].waitForExistence(timeout: 5))
        attach(app, "Registered photo gallery")
        app.buttons["quality-photo.jpg"].tap()
        app.swipeUp()
        let observations = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH %@", "Observations,"))
            .firstMatch
        XCTAssertTrue(observations.waitForExistence(timeout: 5))
        attach(app, "Selected photo statistics")
    }

    private func attach(_ app: XCUIApplication, _ name: String) {
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
