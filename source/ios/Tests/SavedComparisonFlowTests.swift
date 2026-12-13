import XCTest

final class SavedComparisonFlowTests: XCTestCase {
    func testSavedModelComparisonAndEditingWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-expansion-baseline"]
        guard fixture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the expansion saved-model fixture") }
        app.buttons["Compare saved runs"].tap()
        let viewports = app.descendants(matching: .any)["comparison-viewports"].firstMatch
        XCTAssertTrue(viewports.waitForExistence(timeout: 60))
        XCTAssertFalse(
            app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH %@", "Visual comparison unavailable"))
                .firstMatch.exists)
        let comparison = XCTAttachment(screenshot: app.screenshot())
        comparison.name = "Saved model comparison"
        comparison.lifetime = .keepAlways
        add(comparison)
        app.navigationBars["Compare runs"].buttons.element(boundBy: 0).tap()
        fixture.tap()
        let edit = app.buttons["Edit and measure model"]
        XCTAssertTrue(edit.waitForExistence(timeout: 30))
        app.buttons["Share GLB model"].tap()
        let metadata = app.switches["Include Echo metadata"]
        XCTAssertTrue(metadata.waitForExistence(timeout: 10))
        XCTAssertEqual(metadata.value as? String, "0")
        metadata.coordinate(withNormalizedOffset: CGVector(dx: 0.9, dy: 0.5)).tap()
        XCTAssertTrue(NSPredicate(format: "value == %@", "1").evaluate(with: metadata))
        XCTAssertTrue(app.buttons["Share GLB model"].waitForExistence(timeout: 20))
        let exportScreen = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        exportScreen.name = "Optional GLB metadata export"
        exportScreen.lifetime = .keepAlways
        add(exportScreen)
        app.navigationBars["Export GLB"].buttons.element(boundBy: 0).tap()
        edit.tap()
        let tabs = app.segmentedControls["model-editing-tabs"]
        XCTAssertTrue(tabs.waitForExistence(timeout: 30))
        tabs.buttons["Measure"].tap()
        XCTAssertTrue(app.buttons["Apply scale and orientation"].waitForExistence(timeout: 30))
        let editor = XCTAttachment(screenshot: app.screenshot())
        editor.name = "Saved model editing"
        editor.lifetime = .keepAlways
        add(editor)
        app.buttons["Apply scale and orientation"].tap()
        tabs.buttons["Export"].tap()
        XCTAssertTrue(app.buttons["Undo edit"].isEnabled)
        app.buttons["Undo edit"].tap()
        XCTAssertTrue(app.buttons["Redo edit"].isEnabled)
    }
}
