import XCTest

final class ModelEditorFlowTests: XCTestCase {
    func testEditorTabsAndCropAnchorWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-mobile-gaps-validation"]
        guard fixture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the mobile editing fixture") }
        fixture.tap()
        app.buttons["Edit and measure model"].tap()
        XCTAssertTrue(app.segmentedControls["model-editing-tabs"].waitForExistence(timeout: 5))
        let tabs = app.segmentedControls["model-editing-tabs"]
        tabs.buttons["Measure"].tap()
        XCTAssertTrue(app.staticTexts["Triangles"].waitForExistence(timeout: 5))
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.47, dy: 0.29)).tap()
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.60, dy: 0.32)).tap()
        XCTAssertTrue(app.staticTexts["Distance"].waitForExistence(timeout: 5))
        tabs.buttons["Colour"].tap()
        XCTAssertTrue(app.sliders["Exposure"].waitForExistence(timeout: 5))
        app.buttons["Preview colour changes"].tap()
        let comparison = app.switches["Show before colour changes"]
        XCTAssertTrue(comparison.waitForExistence(timeout: 5))
        comparison.tap()
        comparison.tap()
        tabs.buttons["Export"].tap()
        XCTAssertTrue(app.buttons["Save edited copy"].waitForExistence(timeout: 5))
        tabs.buttons["Crop"].tap()
        let maximumWidth = app.sliders["Maximum width"]
        XCTAssertTrue(maximumWidth.waitForExistence(timeout: 5))
        let before = maximumWidth.value as? String
        // The dedicated fixture is framed identically on the iPhone Pro Max validation simulator.
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.694, dy: 0.335))
            .press(forDuration: 0.1, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.61, dy: 0.335)))
        XCTAssertNotEqual(maximumWidth.value as? String, before, "Dragging the right crop anchor must change its bound")
        let attachment = XCTAttachment(screenshot: app.screenshot())
        attachment.name = "Crop anchor adjusted"
        attachment.lifetime = .keepAlways
        add(attachment)
    }
    func testCoverageHistogramWithSavedModelWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-mobile-gaps-validation"]
        guard fixture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the mobile editing fixture") }
        fixture.tap()
        app.buttons["Coverage"].tap()
        XCTAssertTrue(
            app.staticTexts.matching(NSPredicate(format: "label CONTAINS %@", "Triangle-centre area")).firstMatch
                .waitForExistence(timeout: 10))
        app.buttons["Low"].tap()
        app.buttons["All"].tap()
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Saved model coverage histogram"
        screenshot.lifetime = .keepAlways
        add(screenshot)
        let map = app.segmentedControls.buttons["Map"]
        if map.exists {
            map.tap()
            XCTAssertTrue(app.buttons["map-style-cycle"].waitForExistence(timeout: 5))
            let mapShot = XCTAttachment(screenshot: app.screenshot())
            mapShot.name = "Georeferenced coverage map"
            mapShot.lifetime = .keepAlways
            add(mapShot)
        }
    }

}
