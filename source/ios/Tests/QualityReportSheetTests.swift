import XCTest

final class QualityReportSheetTests: XCTestCase {
    func testPhotosAndSettingsOpenAsSheets() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-quality-ui"]
        guard fixture.waitForExistence(timeout: 10) else { throw XCTSkip("Install the quality report UI fixture") }
        fixture.tap()
        app.buttons["Quality report"].tap()
        let photos = app.buttons["quality-unregistered"]
        for _ in 0..<12 {
            if photos.isHittable { break }
            app.swipeUp()
        }
        XCTAssertTrue(photos.isHittable)
        photos.tap()
        XCTAssertTrue(app.navigationBars["Unregistered photos"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.buttons["quality-photo.jpg"].exists)
        attach(app, "Unregistered photo gallery")
        app.navigationBars["Unregistered photos"].buttons["Done"].tap()
        app.buttons["quality-photos"].tap()
        XCTAssertTrue(app.navigationBars["Photo details"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.buttons["quality-photo.jpg"].exists)
        attach(app, "All photo gallery")
        app.navigationBars["Photo details"].buttons["Done"].tap()
        let settings = app.buttons["quality-settings"]
        for _ in 0..<10 {
            if settings.isHittable { break }
            app.swipeUp()
        }
        XCTAssertTrue(settings.isHittable)
        settings.tap()
        XCTAssertTrue(app.navigationBars["Processing settings"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.staticTexts["Feature Limit"].exists)
        attach(app, "Structured saved settings")
        app.navigationBars["Processing settings"].buttons["Done"].tap()
        XCTAssertFalse(app.staticTexts["Findings and Recommended Actions"].exists)
    }

    private func attach(_ app: XCUIApplication, _ name: String) {
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
    }
}
