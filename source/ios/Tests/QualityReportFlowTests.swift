import XCTest

final class QualityReportFlowTests: XCTestCase {
    func testQualityReportAndPDFExport() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-quality-report-validation"]
        guard fixture.waitForExistence(timeout: 5) else { throw XCTSkip("Install the quality report fixture") }
        fixture.tap()
        app.buttons["Quality report"].tap()
        XCTAssertTrue(app.staticTexts["Dataset Summary"].waitForExistence(timeout: 10))
        XCTAssertTrue(app.staticTexts["Reconstructed images"].exists)
        app.buttons["Export PDF"].tap()
        XCTAssertTrue(app.buttons["Share PDF"].waitForExistence(timeout: 20))
        XCTAssertTrue(app.buttons["Save PDF"].exists)
        let summary = XCTAttachment(screenshot: app.screenshot())
        summary.name = "Quality report summary and PDF controls"
        summary.lifetime = .keepAlways
        add(summary)
        let distribution = app.staticTexts["Reprojection Error Distribution"]
        for _ in 0..<10 {
            if distribution.isHittable { break }
            app.swipeUp()
        }
        XCTAssertTrue(distribution.isHittable)
        let histogram = XCTAttachment(screenshot: app.screenshot())
        histogram.name = "Quality report reconstruction diagnostics"
        histogram.lifetime = .keepAlways
        add(histogram)
        let filter = app.segmentedControls.buttons["Unregistered"]
        for _ in 0..<14 {
            if filter.isHittable { break }
            app.swipeUp()
        }
        XCTAssertTrue(filter.isHittable)
        filter.tap()
        XCTAssertTrue(
            app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "Unregistered photograph")).firstMatch.exists)
    }
}
