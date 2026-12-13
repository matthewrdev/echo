import XCTest

final class CoverageFlightFlowTests: XCTestCase {
    func testSavedCloudCoverageAndFlightViewer() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Flight plan vs actual"].tap()
        XCTAssertTrue(app.buttons["Import plan"].waitForExistence(timeout: 15))
        XCTAssertTrue(app.buttons["Import actual track"].exists)
        let flight = XCTAttachment(screenshot: app.screenshot())
        flight.name = "Flight comparison viewer"
        flight.lifetime = .keepAlways
        add(flight)
        app.buttons["Done"].tap()
        app.buttons["Saved results"].tap()
        let fixture = app.buttons["saved-result-coverage-ui"]
        guard fixture.waitForExistence(timeout: 10) else { throw XCTSkip("Install the saved coverage UI fixture") }
        fixture.tap()
        app.buttons["Coverage"].tap()
        let strength = app.buttons["Point cloud"]
        XCTAssertTrue(strength.waitForExistence(timeout: 60))
        strength.tap()
        XCTAssertTrue(app.staticTexts["coverage-evidence-counts"].waitForExistence(timeout: 30))
        let points = XCTAttachment(screenshot: app.screenshot())
        points.name = "Point cloud coverage strength"
        points.lifetime = .keepAlways
        add(points)
        app.buttons["Coverage options"].tap()
        app.buttons["On mesh"].tap()
        let triangles = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH %@", "Triangles:")).firstMatch
        XCTAssertTrue(triangles.waitForExistence(timeout: 120))
        let mesh = XCTAttachment(screenshot: app.screenshot())
        mesh.name = "Saved model coverage heatmap"
        mesh.lifetime = .keepAlways
        add(mesh)
    }
}
