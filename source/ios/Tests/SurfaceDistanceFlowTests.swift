import XCTest

final class SurfaceDistanceFlowTests: XCTestCase {
    func testHoldAndTapOnSavedModel() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-camera-ui"]
        guard fixture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the camera comparison UI fixture") }
        fixture.tap()
        let viewport = app.descendants(matching: .any)["reconstruction-viewport"].firstMatch
        XCTAssertTrue(viewport.waitForExistence(timeout: 15))
        let first = viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.50, dy: 0.50))
        first.press(forDuration: 0.8)
        let prompt = app.staticTexts["surface-distance-prompt"]
        XCTAssertTrue(prompt.waitForExistence(timeout: 3))
        XCTAssertFalse(app.buttons["Deselect camera"].exists)
        viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.55, dy: 0.50)).tap()
        let result = app.staticTexts["surface-distance"]
        XCTAssertTrue(result.waitForExistence(timeout: 3))
        XCTAssertTrue(result.label.hasSuffix(" m"), result.label)
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = "Final model distance"
        attachment.lifetime = .keepAlways
        add(attachment)
        app.buttons["Clear measurement"].tap()
        XCTAssertFalse(result.exists)
        first.tap()
        XCTAssertTrue(app.buttons["Deselect camera"].waitForExistence(timeout: 5))
    }
}
