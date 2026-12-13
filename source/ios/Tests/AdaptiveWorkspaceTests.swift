import XCTest

final class AdaptiveWorkspaceTests: XCTestCase {
    func testCaptureSelectionSurvivesResizeAndGuidedProcessingOpens() {
        XCUIDevice.shared.orientation = .portrait
        defer { XCUIDevice.shared.orientation = .portrait }
        let app = XCUIApplication()
        app.launch()
        let name = "Layout \(UUID().uuidString.prefix(6))"
        app.buttons["New capture"].tap()
        let field = app.alerts.textFields["Capture name"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap()
        field.typeText(name)
        app.alerts.buttons["Create"].tap()
        let row = app.staticTexts[name].firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 5))
        row.tap()
        XCTAssertTrue(app.buttons["Process"].waitForExistence(timeout: 5))
        app.buttons["add-images"].tap()
        XCTAssertTrue(app.buttons["Camera"].exists)
        XCTAssertTrue(app.buttons["Photo library"].exists)
        XCTAssertTrue(app.buttons["Import from drone"].exists)
        XCTAssertTrue(app.buttons["Import from Mac"].exists)
        app.buttons["Import from Mac"].tap()
        XCTAssertTrue(app.navigationBars["Import from Mac"].waitForExistence(timeout: 5))
        app.buttons["Done"].tap()
        XCUIDevice.shared.orientation = .landscapeLeft
        let landscape = XCTNSPredicateExpectation(
            predicate: NSPredicate { _, _ in app.frame.width > app.frame.height }, object: app)
        XCTAssertEqual(XCTWaiter.wait(for: [landscape], timeout: 10), .completed)
        XCTAssertTrue(app.buttons["Process"].waitForExistence(timeout: 5))
        app.buttons["Process"].tap()
        XCTAssertTrue(app.buttons["Use recommended starting settings"].waitForExistence(timeout: 5))
        app.buttons["Process on Mac"].tap()
        XCTAssertTrue(app.buttons["Connect"].waitForExistence(timeout: 5))
        app.navigationBars.buttons.element(boundBy: 0).tap()
        let actionAtBottom = XCTNSPredicateExpectation(
            predicate: NSPredicate { _, _ in
                app.buttons["Reconstruct model"].frame.maxY > app.frame.height * 0.8
            }, object: app)
        XCTAssertEqual(XCTWaiter.wait(for: [actionAtBottom], timeout: 10), .completed)
        let attachment = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        attachment.name = "Adaptive guided reconstruction"
        attachment.lifetime = .keepAlways
        add(attachment)
        app.buttons["Done"].firstMatch.tap()
        XCUIDevice.shared.orientation = .portrait
        XCTAssertTrue(app.buttons["Process"].waitForExistence(timeout: 5))
    }
}
