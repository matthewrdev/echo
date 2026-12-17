import XCTest

final class CaptureFlowTests: XCTestCase {
    func testGuidedSettingsPreserveOutputBeyondAlignment() {
        let app = XCUIApplication()
        app.launch()
        let name = "Output \(UUID().uuidString.prefix(6))"
        app.buttons["New capture"].tap()
        let field = app.alerts.textFields["Capture name"]
        field.tap()
        field.typeText(name)
        app.alerts.buttons["Create"].tap()
        findRow(app, named: name).tap()
        app.buttons["Process"].tap()
        XCTAssertTrue(app.staticTexts["processing-foreground-reminder"].waitForExistence(timeout: 5))
        toggle("Output", in: app)
        app.buttons["Sparse preview (Alignment)"].tap()
        XCTAssertTrue(app.buttons["Process through Alignment"].exists)
        app.buttons["Through Depth"].tap()
        XCTAssertTrue(app.buttons["Process through Depth"].exists)
        toggle("Output", in: app)
        toggle("Quality", in: app)
        let recommended = app.buttons["Use recommended starting settings"]
        for _ in 0..<4 {
            if recommended.isHittable { break }
            app.swipeUp()
        }
        recommended.tap()
        XCTAssertTrue(app.buttons["Process through Depth"].exists)
        app.swipeDown()
        toggle("Quality", in: app)
        toggle("Output", in: app)
        app.buttons["Textured model"].tap()
        XCTAssertTrue(app.buttons["Reconstruct model"].exists)
    }

    func testReconstructionPerformanceTracePersistsWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "Native alignment validation")
        guard fixture.exists else { throw XCTSkip("Install the overlapping photo fixture") }
        fixture.tap()
        app.buttons["Process"].tap()
        toggle("Reconstruction", in: app)
        app.buttons["Local"].tap()
        toggle("Quality", in: app)
        app.buttons["quick-model-preset"].tap()
        app.buttons["Reconstruct model"].tap()
        XCTAssertTrue(app.buttons["Run information"].waitForExistence(timeout: 330))
        app.buttons["Run information"].tap()
        for _ in 0..<8 {
            if app.descendants(matching: .any)["reconstruction-elapsed"].exists { break }
            app.swipeUp()
        }
        XCTAssertTrue(app.descendants(matching: .any)["reconstruction-elapsed"].waitForExistence(timeout: 10))
        for stage in ["features", "matching", "alignment", "depth", "cloud", "fusion", "mesh", "texture", "export"] {
            let row = app.buttons["trace-stage-" + stage]
            for _ in 0..<5 {
                if row.exists { break }
                app.swipeUp()
            }
            XCTAssertTrue(row.exists, stage)
        }
        app.buttons["trace-stage-texture"].tap()
        XCTAssertTrue(app.staticTexts["Total work"].firstMatch.waitForExistence(timeout: 5))
        let operation = XCTAttachment(screenshot: app.screenshot())
        operation.name = "Reconstruction texture operation timings"
        operation.lifetime = .keepAlways
        add(operation)
        app.terminate()
        app.launch()
        findRow(app, named: "Native alignment validation").tap()
        app.tabBars.buttons["Results"].tap()
        let card = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH %@", "saved-result-")).firstMatch
        XCTAssertTrue(card.waitForExistence(timeout: 10))
        card.tap()
        app.buttons["Run information"].tap()
        for _ in 0..<8 {
            if app.descendants(matching: .any)["reconstruction-elapsed"].exists { break }
            app.swipeUp()
        }
        XCTAssertTrue(app.buttons["trace-stage-features"].waitForExistence(timeout: 10))
        let capture = XCTAttachment(screenshot: app.screenshot())
        capture.name = "Persisted reconstruction performance trace after relaunch"
        capture.lifetime = .keepAlways
        add(capture)
    }

    func testModelRenderingTraceWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = findRow(app, named: "Mobile review fixture")
        guard fixture.exists else { throw XCTSkip("Install the saved review fixture") }
        fixture.tap()
        XCTAssertTrue(app.buttons["Run information"].waitForExistence(timeout: 10))
        app.buttons["Run information"].tap()
        app.swipeUp()
        app.buttons["Viewer diagnostics"].tap()
        app.buttons["Record rendering trace"].tap()
        let stop = app.buttons["Stop rendering trace"]
        XCTAssertTrue(stop.waitForExistence(timeout: 5))
        let viewport = app.descendants(matching: .any).matching(identifier: "reconstruction-viewport").firstMatch
        for _ in 0..<3 {
            viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.4, dy: 0.4))
                .press(
                    forDuration: 0.1, thenDragTo: viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.6, dy: 0.5)))
        }
        stop.tap()
        let summary = app.staticTexts["rendering-trace-summary"]
        XCTAssertTrue(summary.waitForExistence(timeout: 5))
        XCTAssertTrue(summary.label.contains("FPS average"))
        XCTAssertTrue(app.buttons["Export rendering trace"].exists)
        let capture = XCTAttachment(screenshot: app.screenshot())
        capture.name = "Recorded live SceneKit rendering performance"
        capture.lifetime = .keepAlways
        add(capture)
    }

    func testResultLongPressManagementWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let project = findRow(app, named: "Result management validation")
        guard project.exists else { throw XCTSkip("Install the disposable result management fixture") }
        project.tap()
        app.tabBars.buttons["Results"].tap()
        let card = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH %@", "saved-result-")).firstMatch
        guard card.waitForExistence(timeout: 5) else { throw XCTSkip("Restore the disposable saved run") }
        card.press(forDuration: 0.7)
        app.buttons["Rename model"].tap()
        let field = app.alerts.textFields["Model name"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap()
        field.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: (field.value as? String ?? "").count))
        field.typeText("North face validation")
        app.alerts.buttons["Save"].tap()
        XCTAssertTrue(app.staticTexts["North face validation"].waitForExistence(timeout: 5))
        card.press(forDuration: 0.7)
        app.buttons["Use as project banner"].tap()
        XCTAssertTrue(app.staticTexts["Project banner"].waitForExistence(timeout: 5))
        app.terminate()
        app.launch()
        XCTAssertTrue(app.staticTexts["North face validation"].waitForExistence(timeout: 5))
        findRow(app, named: "Result management validation").tap()
        app.tabBars.buttons["Results"].tap()
        XCTAssertTrue(app.staticTexts["North face validation"].waitForExistence(timeout: 5))
        card.press(forDuration: 0.7)
        app.buttons["Delete intermediate artifacts"].tap()
        app.buttons["Delete intermediates"].tap()
        XCTAssertTrue(card.waitForExistence(timeout: 5))
        card.press(forDuration: 0.7)
        app.buttons["Delete model and artifacts"].tap()
        app.buttons["Delete model and artifacts"].tap()
        XCTAssertTrue(app.staticTexts["No saved results"].waitForExistence(timeout: 5))
        app.tabBars.buttons["Photos"].tap()
        XCTAssertTrue(app.buttons.matching(identifier: "capture-photo-detail").firstMatch.waitForExistence(timeout: 5))
    }

    func testProjectResultGridOpensModelDirectly() throws {
        let app = XCUIApplication()
        app.launch()
        let project = findRow(app, named: "Native alignment validation")
        guard project.exists else { throw XCTSkip("Install the saved-run capture fixture") }
        project.tap()
        app.tabBars.buttons["Results"].tap()
        let result = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH %@", "saved-result-")).firstMatch
        XCTAssertTrue(result.waitForExistence(timeout: 5))
        let grid = XCTAttachment(screenshot: app.screenshot())
        grid.name = "Project results preview grid"
        grid.lifetime = .keepAlways
        add(grid)
        result.tap()
        let viewport = app.descendants(matching: .any).matching(identifier: "reconstruction-viewport").firstMatch
        XCTAssertTrue(viewport.waitForExistence(timeout: 10))
        XCTAssertGreaterThan(viewport.frame.height, app.frame.height * 0.7)
        XCTAssertFalse(app.buttons["View textured model"].exists)
        app.buttons["Run information"].tap()
        XCTAssertTrue(app.staticTexts["review-summary"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.buttons["Reconstruction stages"].exists)
        app.buttons["close-run-information"].tap()
        app.buttons["close-saved-result"].tap()
        XCTAssertTrue(result.waitForExistence(timeout: 5))
    }

    func testBlueLakeLowReconstructionWhenCaptureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "Blue Lake · Northern Buttress · 141 photos")
        guard capture.exists else { throw XCTSkip("Install the Blue Lake capture") }
        capture.tap()
        app.buttons["Process"].tap()
        toggle("Quality", in: app)
        app.buttons["processing-preset-low"].tap()
        assertQuality("Low", in: app)
        XCTAssertTrue(app.buttons["Select photos (40 of 141)"].waitForExistence(timeout: 10))
        app.buttons["Reconstruct model"].tap()
        let result = app.staticTexts["model-summary"]
        let finished = NSPredicate { _, _ in
            app.buttons["Run information"].exists || app.staticTexts["processing-state"].value as? String == "stopped"
        }
        expectation(for: finished, evaluatedWith: app)
        waitForExpectations(timeout: 360)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Blue Lake Low processing result"
        screenshot.lifetime = .keepAlways
        add(screenshot)
        XCTAssertTrue(result.exists, app.debugDescription)
        if result.exists { XCTAssertTrue(result.label.contains("9 completed stages"), result.label) }
    }

    func testProcessingPresetsPersistAcrossNavigationAndRelaunch() {
        let app = XCUIApplication()
        app.launch()
        let name = "Preset save \(UUID().uuidString.prefix(6))"
        app.buttons["New capture"].tap()
        let field = app.alerts.textFields["Capture name"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap()
        field.typeText(name)
        app.alerts.buttons["Create"].tap()
        XCTAssertTrue(app.staticTexts[name].waitForExistence(timeout: 5))
        app.staticTexts[name].tap()
        XCTAssertFalse(app.buttons["Processing settings"].exists)
        app.buttons["Process"].tap()
        toggle("Quality", in: app)
        app.buttons["processing-preset-ultra"].tap()
        app.buttons["Done"].tap()
        app.buttons["Process"].tap()
        assertQuality("Ultra", in: app)
        toggle("Quality", in: app)
        app.buttons["processing-preset-low"].tap()
        assertQuality("Low", in: app)
        XCTAssertTrue(app.buttons["Reconstruct model"].exists)
        XCTAssertFalse(app.buttons["Reconstruct model"].isEnabled)
        app.buttons["Done"].tap()
        app.terminate()
        app.launch()
        app.staticTexts[name].tap()
        app.buttons["Process"].tap()
        assertQuality("Low", in: app)
    }

    func testRunProcessingPresetPersistsWhenCaptureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "GPU room validation · 14 photos")
        guard capture.exists else { throw XCTSkip("Install the room validation capture") }
        capture.tap()
        app.buttons["Process"].tap()
        toggle("Quality", in: app)
        app.buttons["processing-preset-ultra"].tap()
        app.buttons["processing-preset-low"].tap()
        assertQuality("Low", in: app)
        XCTAssertTrue(app.buttons["Reconstruct model"].isEnabled)
        app.buttons["Done"].tap()
        app.buttons["Process"].tap()
        assertQuality("Low", in: app)
        XCTAssertTrue(app.buttons["Reconstruct model"].isEnabled)
    }

    func testRoomReconstructionUsesMetalWhenCaptureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "GPU room validation · 14 photos")
        guard capture.exists else { throw XCTSkip("Install the room GPU validation capture") }
        capture.tap()
        app.buttons["Process"].tap()
        toggle("Reconstruction", in: app)
        app.buttons["Local"].tap()
        toggle("Quality", in: app)
        app.buttons["processing-preset-ultra"].tap()
        app.buttons["Final refinement"].tap()
        let started = Date()
        app.buttons["Reconstruct model"].tap()
        let result = app.staticTexts["model-summary"]
        let finished = NSPredicate { _, _ in
            let status = app.staticTexts["engine-status"]
            let state = app.staticTexts["processing-state"]
            if status.exists { print("Room GPU status: \(status.label)") }
            return app.buttons["Run information"].exists
                || (status.exists && !state.exists)
                || (app.staticTexts["processing-state"].exists
                    && app.staticTexts["processing-state"].value as? String == "stopped")
        }
        expectation(for: finished, evaluatedWith: app)
        waitForExpectations(timeout: 330)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(result.exists, app.staticTexts["engine-status"].label)
        guard result.exists else { return }
        XCTAssertTrue(result.label.contains("9 completed stages"))
        let backends = app.staticTexts["processing-backends"]
        XCTAssertTrue(backends.exists)
        XCTAssertTrue(backends.label.contains("Metal GPU"), backends.label)
        XCTAssertTrue(backends.label.contains("Depth"), backends.label)
        XCTAssertTrue(
            app.staticTexts.matching(NSPredicate(format: "label CONTAINS %@", "Surface gaps were completed")).firstMatch
                .exists)
        let report = XCTAttachment(
            string: "\(result.label). \(backends.label). Elapsed \(Date().timeIntervalSince(started)) seconds.")
        report.name = "Room reconstruction on Metal"
        report.lifetime = .keepAlways
        add(report)
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "GPU reconstructed room"
        screenshot.lifetime = .keepAlways
        add(screenshot)
    }

    func testRoomIncrementalReuseWhenCaptureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "GPU room validation · 14 photos")
        guard capture.exists else { throw XCTSkip("Install the room GPU validation capture") }
        capture.tap()
        app.buttons["Process"].tap()
        toggle("Reconstruction", in: app)
        app.buttons["Incremental"].tap()
        let started = Date()
        app.buttons["Reconstruct model"].tap()
        let result = app.staticTexts["model-summary"]
        XCTAssertTrue(app.buttons["Run information"].waitForExistence(timeout: 330))
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(result.waitForExistence(timeout: 5), app.staticTexts["engine-status"].label)
        guard result.exists else { return }
        let reuse = app.staticTexts["processing-reuse-summary"]
        XCTAssertTrue(reuse.exists)
        XCTAssertTrue(reuse.label.contains("Alignment reused"), reuse.label)
        XCTAssertTrue(reuse.label.contains("14 feature sets"), reuse.label)
        let cameras = app.staticTexts["review-summary"].label.components(separatedBy: " ").first ?? "unknown"
        XCTAssertTrue(reuse.label.contains("\(cameras) depth maps"), reuse.label)
        let report = XCTAttachment(string: "\(reuse.label). Elapsed \(Date().timeIntervalSince(started)) seconds.")
        report.name = "Incremental room reconstruction"
        report.lifetime = .keepAlways
        add(report)
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Incremental room result"
        screenshot.lifetime = .keepAlways
        add(screenshot)
    }

    func testBlueLake141WorkflowAndMetadataWhenInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "Blue Lake · Northern Buttress · 141 photos")
        guard capture.exists else { throw XCTSkip("Install the full Northern Buttress capture") }
        capture.tap()
        app.tabBars.buttons["Photos"].tap()
        XCTAssertTrue(app.buttons["Camera"].exists)
        XCTAssertTrue(app.buttons["Photo library"].exists)
        app.tabBars.buttons["Workflow"].tap()
        XCTAssertFalse(app.buttons["Object preview"].exists)
        app.buttons["Process"].tap()
        app.buttons["Run limits"].tap()
        XCTAssertTrue(app.staticTexts["Photo limit: 150"].waitForExistence(timeout: 5))
        let settings = XCTAttachment(screenshot: app.screenshot())
        settings.name = "Higher processing settings"
        settings.lifetime = .keepAlways
        add(settings)
        app.buttons["Done"].tap()
        app.tabBars.buttons["Map"].tap()
        let mapLayers = app.buttons["map-layers"]
        XCTAssertTrue(mapLayers.waitForExistence(timeout: 30))
        mapLayers.tap()
        XCTAssertTrue(app.switches["map-frustum-settings"].firstMatch.waitForExistence(timeout: 5))
        app.buttons["Satellite"].tap()
        app.buttons["Close map layers"].tap()
        let map = XCTAttachment(screenshot: app.screenshot())
        map.name = "Satellite map with projected camera frustums"
        map.lifetime = .keepAlways
        add(map)
        app.tabBars.buttons["Photos"].tap()
        let photo = app.buttons.matching(identifier: "capture-photo-detail").firstMatch
        XCTAssertTrue(photo.waitForExistence(timeout: 5))
        photo.tap()
        XCTAssertTrue(app.staticTexts["Image metadata"].waitForExistence(timeout: 5))
        let search = app.textFields["photo-metadata-search"]
        search.tap()
        search.typeText("GimbalPitchDegree")
        XCTAssertTrue(
            app.staticTexts.matching(NSPredicate(format: "label CONTAINS %@", "GimbalPitchDegree")).firstMatch
                .waitForExistence(timeout: 10))
        let metadata = XCTAttachment(screenshot: app.screenshot())
        metadata.name = "Original photograph XMP metadata"
        metadata.lifetime = .keepAlways
        add(metadata)
    }

    func testBlueLake141FullReconstructionWhenInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "Blue Lake · Northern Buttress · 141 photos")
        guard capture.exists else { throw XCTSkip("Install the full Northern Buttress capture") }
        capture.tap()
        app.buttons["Process"].tap()
        XCTAssertTrue(app.buttons["Select photos (141 of 141)"].exists)
        let started = Date()
        app.buttons["Reconstruct model"].tap()
        let result = app.staticTexts["model-summary"]
        let finished = NSPredicate { _, _ in
            app.buttons["Run information"].exists
                || (app.staticTexts["processing-state"].exists
                    && app.staticTexts["processing-state"].value as? String == "stopped")
        }
        expectation(for: finished, evaluatedWith: app)
        waitForExpectations(timeout: 940)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(result.exists, app.staticTexts["engine-status"].label)
        guard result.exists else { return }
        let elapsed = Date().timeIntervalSince(started)
        let summary = app.staticTexts["model-summary"]
        XCTAssertTrue(summary.waitForExistence(timeout: 30))
        XCTAssertTrue(summary.label.contains("9 completed stages"))
        let report = XCTAttachment(
            string:
                "141 original photographs, balanced quality with 150-photo limit. \(summary.label). Elapsed \(elapsed) seconds."
        )
        report.name = "Full 141-photo phone processing result"
        report.lifetime = .keepAlways
        add(report)
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "141-photo Blue Lake textured model"
        screenshot.lifetime = .keepAlways
        add(screenshot)
    }

    func testBlueLakeFullReconstructionWhenCaptureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = findRow(app, named: "Blue Lake · Northern Buttress · 30 photos")
        guard capture.exists else { throw XCTSkip("Install the Blue Lake photo selection on the target device.") }
        capture.tap()
        app.buttons["Process"].tap()
        let started = Date()
        app.buttons["Reconstruct model"].tap()
        let result = app.staticTexts["model-summary"]
        let finished = NSPredicate { _, _ in
            app.buttons["Run information"].exists
                || (app.staticTexts["processing-state"].exists
                    && app.staticTexts["processing-state"].value as? String == "stopped")
        }
        expectation(for: finished, evaluatedWith: app)
        waitForExpectations(timeout: 330)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(result.exists, app.staticTexts["engine-status"].label)
        guard result.exists else { return }
        let elapsed = Date().timeIntervalSince(started)
        let summary = app.staticTexts["model-summary"]
        XCTAssertTrue(summary.waitForExistence(timeout: 15))
        XCTAssertTrue(summary.label.contains("9 completed stages"), summary.label)
        XCTAssertTrue(app.buttons["Share GLB model"].exists)
        let report = XCTAttachment(
            string: "Blue Lake full Echo reconstruction: \(summary.label). Elapsed \(elapsed) seconds.")
        report.name = "Full on-phone reconstruction result"
        report.lifetime = .keepAlways
        add(report)
        let rendered = XCTAttachment(screenshot: app.screenshot())
        rendered.name = "Blue Lake textured model reconstructed on phone"
        rendered.lifetime = .keepAlways
        add(rendered)
    }

    func testSavedBlueLakeReviewWhenInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let branding = XCTAttachment(screenshot: app.screenshot())
        branding.name = "Echo mobile branding on iPhone"
        branding.lifetime = .keepAlways
        add(branding)
        app.buttons["Saved results"].tap()
        let result = findRow(app, named: "Blue Lake · Northern Buttress · 30 photos · on-device")
        guard result.exists else { throw XCTSkip("Run the Blue Lake phone reconstruction first.") }
        result.tap()
        XCTAssertTrue(app.buttons["Run information"].waitForExistence(timeout: 10))
        app.buttons["Run information"].tap()
        XCTAssertTrue(app.staticTexts["review-summary"].waitForExistence(timeout: 10))
        let rendered = XCTAttachment(screenshot: app.screenshot())
        rendered.name = "Blue Lake saved preview framing on iPhone"
        rendered.lifetime = .keepAlways
        add(rendered)
    }

    func testBlueLakeReconstructionWhenCaptureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let capture = app.staticTexts["Blue Lake · Northern Buttress · 30 photos"]
        guard capture.waitForExistence(timeout: 5) else {
            throw XCTSkip("Install a 30-photo Northern Buttress capture to run the real-data device check.")
        }
        capture.tap()
        app.tabBars.buttons["Photos"].tap()
        XCTAssertTrue(app.buttons.matching(identifier: "capture-photo-detail").firstMatch.waitForExistence(timeout: 5))
        app.tabBars.buttons["Workflow"].tap()
        app.buttons["Process"].tap()
        let started = Date()
        toggle("Output", in: app)
        app.buttons["Sparse preview (Alignment)"].tap()
        app.buttons["Process through Alignment"].tap()
        let result = app.staticTexts["review-summary"]
        XCTAssertTrue(app.buttons["Run information"].waitForExistence(timeout: 330))
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(result.waitForExistence(timeout: 5), app.staticTexts["engine-status"].label)
        guard result.exists else { return }
        let elapsed = Date().timeIntervalSince(started)
        let summary = app.staticTexts["review-summary"]
        XCTAssertTrue(summary.waitForExistence(timeout: 10))
        XCTAssertFalse(summary.label.hasPrefix("0 cameras"))
        let report = XCTAttachment(
            string: "Northern Buttress, 30 original photographs. \(summary.label). Wall time: \(elapsed) seconds.")
        report.name = "Blue Lake on-device reconstruction result"
        report.lifetime = .keepAlways
        add(report)
        let rendered = XCTAttachment(screenshot: app.screenshot())
        rendered.name = "Blue Lake reconstructed on device"
        rendered.lifetime = .keepAlways
        add(rendered)
    }

    func testFullRunStageViewsWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "Native alignment validation")
        guard fixture.exists else { throw XCTSkip("Install the overlapping photo fixture") }
        fixture.tap()
        app.buttons["Process"].tap()
        toggle("Reconstruction", in: app)
        app.buttons["Local"].tap()
        toggle("Quality", in: app)
        app.buttons["quick-model-preset"].tap()
        XCTAssertTrue(app.buttons["Local"].isSelected)
        app.buttons["Reconstruct model"].tap()
        let result = app.staticTexts["model-summary"]
        XCTAssertTrue(app.buttons["Run information"].waitForExistence(timeout: 330))
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(result.waitForExistence(timeout: 5))
        guard result.exists else { return }
        app.buttons["Done"].tap()
        app.buttons["Done"].tap()
        for title in [
            "Image features", "Matched images", "Sparse cloud & cameras", "Depth maps", "Dense point cloud",
            "Fused volume", "Surface mesh", "Texture atlas", "Exported GLB",
        ] {
            let row = findRow(app, named: title)
            XCTAssertTrue(row.exists, title)
            row.tap()
            let rendered = XCTAttachment(screenshot: app.screenshot())
            rendered.name = "Saved stage · " + title
            rendered.lifetime = .keepAlways
            add(rendered)
            app.navigationBars.buttons.element(boundBy: 0).tap()
        }
        app.tabBars.buttons["Results"].tap()
        XCTAssertTrue(app.staticTexts["Textured model"].firstMatch.waitForExistence(timeout: 5))
    }

    func testEmbeddedEchoPreviewWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "Native alignment validation")
        guard fixture.waitForExistence(timeout: 3) else {
            throw XCTSkip("Install the generated overlapping-photo fixture to test the embedded engine.")
        }
        fixture.tap()
        app.buttons["Process"].tap()
        toggle("Output", in: app)
        app.buttons["Sparse preview (Alignment)"].tap()
        app.buttons["Process through Alignment"].tap()
        let result = app.staticTexts["review-summary"]
        XCTAssertTrue(result.waitForExistence(timeout: 310), app.staticTexts["engine-status"].label)
        guard result.exists else { return }
        let summary = app.staticTexts["review-summary"]
        XCTAssertTrue(summary.waitForExistence(timeout: 10))
        XCTAssertFalse(summary.label.hasPrefix("0 cameras"))
        let rendered = XCTAttachment(screenshot: app.screenshot())
        rendered.name = "Embedded Echo reconstructed cameras and sparse points"
        rendered.lifetime = .keepAlways
        add(rendered)
        app.terminate()
        app.launch()
        app.buttons["Saved results"].tap()
        XCTAssertTrue(
            app.staticTexts["Native alignment validation · on-device"].firstMatch.waitForExistence(timeout: 5))
    }

    func testEmbeddedPreviewCancellationWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "Cancellation validation")
        guard fixture.waitForExistence(timeout: 3) else { throw XCTSkip("Install the 50-photo cancellation fixture.") }
        fixture.tap()
        app.buttons["Process"].tap()
        toggle("Output", in: app)
        app.buttons["Sparse preview (Alignment)"].tap()
        app.buttons["Process through Alignment"].tap()
        let cancel = app.buttons["Cancel processing"]
        XCTAssertTrue(cancel.waitForExistence(timeout: 5))
        cancel.tap()
        let stopped = NSPredicate(format: "label CONTAINS %@", "Preview stopped")
        expectation(for: stopped, evaluatedWith: app.staticTexts["engine-status"])
        waitForExpectations(timeout: 30)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(app.buttons["Process through Alignment"].isEnabled)
    }

    func testLargeCaptureWorkflowRespondsWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "400 photo validation")
        guard fixture.exists else { throw XCTSkip("Install the 400-photo capture fixture.") }
        fixture.tap()
        let add = app.buttons["add-images"]
        XCTAssertTrue(add.waitForExistence(timeout: 3))
        add.tap()
        XCTAssertTrue(app.buttons["Camera"].waitForExistence(timeout: 2))
        app.buttons["Import from Mac"].tap()
        XCTAssertTrue(app.navigationBars["Import from Mac"].waitForExistence(timeout: 3))
        app.buttons["Done"].tap()
        app.tabBars.buttons["Photos"].tap()
        XCTAssertTrue(app.buttons["capture-photo-detail"].firstMatch.waitForExistence(timeout: 4))
        app.tabBars.buttons["Workflow"].tap()
        app.buttons["Link to Mac project"].tap()
        XCTAssertTrue(app.buttons["Connect"].waitForExistence(timeout: 3))
        app.buttons["Done"].tap()
    }

    func testLargeCaptureUsesASelectableProcessingSubsetWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "51 photo validation")
        guard fixture.waitForExistence(timeout: 3) else { throw XCTSkip("Install the 51-photo capture fixture.") }
        fixture.tap()
        app.tabBars.buttons["Photos"].tap()
        XCTAssertTrue(app.buttons["Send to Mac"].isEnabled)
        app.buttons["Send to Mac"].tap()
        XCTAssertTrue(app.buttons["Connect"].waitForExistence(timeout: 5))
        app.buttons["Done"].tap()
        app.tabBars.buttons["Workflow"].tap()
        app.buttons["Process"].tap()
        XCTAssertTrue((app.buttons["Reconstruct model"].exists && app.buttons["Reconstruct model"].isEnabled))
        for _ in 0..<5 {
            if app.buttons["select-processing-photos"].exists { break }
            app.swipeUp()
        }
        XCTAssertEqual(app.buttons["select-processing-photos"].label, "Select photos (50 of 51)")
    }

    func testPhotoTabDeletionAndInlineMetadataWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "Photo actions validation")
        guard fixture.waitForExistence(timeout: 5) else {
            throw XCTSkip("Install the disposable photo-actions fixture.")
        }
        fixture.tap()
        app.tabBars.buttons["Photos"].tap()
        let photos = app.buttons.matching(identifier: "capture-photo-detail")
        XCTAssertEqual(photos.count, 2)
        XCTAssertTrue(app.buttons["Camera"].exists)
        photos.firstMatch.press(forDuration: 1)
        XCTAssertTrue(app.staticTexts["1 selected"].waitForExistence(timeout: 5))
        photos.element(boundBy: 1).tap()
        XCTAssertTrue(app.staticTexts["2 selected"].exists)
        app.buttons["Delete photos"].tap()
        app.buttons["Cancel"].tap()
        XCTAssertEqual(photos.count, 2)
        XCTAssertTrue(app.staticTexts["2 selected"].exists)
        app.buttons["Add to group"].tap()
        app.buttons["New group"].tap()
        app.alerts.textFields.firstMatch.typeText("Flight")
        app.alerts.buttons["Save"].tap()
        let header = app.buttons.matching(
            NSPredicate(format: "label CONTAINS 'Flight' AND label CONTAINS '2 photographs'")
        ).firstMatch
        XCTAssertTrue(header.waitForExistence(timeout: 5))
        header.tap()
        XCTAssertEqual(photos.count, 0)
        header.tap()
        photos.firstMatch.press(forDuration: 1)
        app.buttons["Delete photos"].tap()
        app.buttons.matching(identifier: "confirm-delete-photo").firstMatch.tap()
        expectation(for: NSPredicate { _, _ in photos.count == 1 }, evaluatedWith: nil)
        waitForExpectations(timeout: 5)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        photos.firstMatch.tap()
        let metadata = app.textFields["photo-metadata-search"]
        XCTAssertTrue(metadata.waitForExistence(timeout: 5))
        let picture = app.images["Photograph. Double tap to zoom."]
        XCTAssertTrue(picture.exists)
        XCTAssertGreaterThanOrEqual(metadata.frame.minY, picture.frame.maxY)
        metadata.tap()
        metadata.typeText("PixelWidth")
        XCTAssertTrue(app.staticTexts["PixelWidth"].waitForExistence(timeout: 5))
        let screenshot = XCTAttachment(screenshot: app.screenshot())
        screenshot.name = "Photo with inline searchable metadata"
        screenshot.lifetime = .keepAlways
        add(screenshot)
        app.buttons["delete-photo"].tap()
        app.buttons.matching(identifier: "confirm-delete-photo").firstMatch.tap()
        XCTAssertTrue(app.staticTexts["No photographs"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.tabBars.buttons["Photos"].isSelected)
    }

    func testCaptureControlsAndProjectManagement() throws {
        defer { XCUIDevice.shared.orientation = .portrait }
        let app = XCUIApplication()
        app.launch()
        XCTAssertFalse(app.staticTexts["Capture here"].exists)
        app.buttons["about-echo"].tap()
        XCTAssertTrue(app.navigationBars["About Echo"].waitForExistence(timeout: 5))
        let connect = app.buttons["connect-ansight"]
        if !connect.exists || !connect.isHittable { app.swipeUp() }
        XCTAssertTrue(connect.isHittable)
        app.buttons["Done"].tap()
        let name = "Controls \(UUID().uuidString.prefix(6))"
        app.buttons["New capture"].tap()
        app.alerts.textFields["Capture name"].tap()
        app.alerts.textFields["Capture name"].typeText(name)
        app.alerts.buttons["Create"].tap()
        app.staticTexts[name].tap()
        app.tabBars.buttons["Photos"].tap()
        app.buttons["Camera"].tap()
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        for label in ["Allow While Using App", "Allow", "OK"] {
            let button = springboard.alerts.buttons[label].firstMatch
            if button.waitForExistence(timeout: 1) { button.tap() }
        }
        let guidance = app.buttons["capture-guidance-toggle"]
        XCTAssertTrue(guidance.waitForExistence(timeout: 10))
        XCTAssertFalse(app.buttons["capture-ghost-toggle"].isEnabled)
        for mode in ["Off", "Ghost", "Guided"] {
            guidance.tap()
            app.buttons[mode].tap()
            XCTAssertEqual(guidance.value as? String, mode)
        }
        if app.buttons["show-capture-mini-map"].exists { app.buttons["show-capture-mini-map"].tap() }
        let handle = app.descendants(matching: .any).matching(identifier: "capture-map-drag-handle").firstMatch
        XCTAssertTrue(handle.waitForExistence(timeout: 5))
        let oldX = handle.frame.minX
        let start = handle.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        let horizontal = oldX > 100 ? -100.0 : 100.0
        start.press(forDuration: 0.2, thenDragTo: start.withOffset(CGVector(dx: horizontal, dy: 30)))
        XCTAssertEqual(handle.frame.minX - oldX, horizontal, accuracy: 5)
        let camera = XCTAttachment(screenshot: app.screenshot())
        camera.name = "Draggable camera map and switchable guidance"
        camera.lifetime = .keepAlways
        add(camera)
        let grid = app.buttons["capture-grid-toggle"]
        let oldGrid = grid.value as? String
        grid.tap()
        XCTAssertNotEqual(grid.value as? String, oldGrid)
        XCUIDevice.shared.orientation = .landscapeLeft
        let rotated = NSPredicate { _, _ in app.windows.firstMatch.frame.width > app.windows.firstMatch.frame.height }
        expectation(for: rotated, evaluatedWith: nil)
        waitForExpectations(timeout: 10)
        if app.buttons["Run information"].exists { app.buttons["Run information"].tap() }
        XCTAssertTrue(app.buttons["close-camera"].isHittable)
        XCTAssertTrue(app.buttons["capture-guidance-toggle"].isHittable)
        let landscape = XCTAttachment(screenshot: app.screenshot())
        landscape.name = "Full screen landscape camera with optional grid"
        landscape.lifetime = .keepAlways
        add(landscape)
        app.buttons["hide-capture-mini-map"].tap()
        XCTAssertTrue(app.buttons["show-capture-mini-map"].exists)
        app.buttons["close-camera"].tap()
        XCTAssertTrue(app.buttons["Camera"].waitForExistence(timeout: 5))
        app.buttons["Camera"].tap()
        XCTAssertTrue(app.buttons["show-capture-mini-map"].waitForExistence(timeout: 5))
        XCTAssertEqual(app.buttons["capture-guidance-toggle"].value as? String, "Guided")
        app.buttons["show-capture-mini-map"].tap()
        XCTAssertNotEqual(app.buttons["capture-grid-toggle"].value as? String, oldGrid)
        XCUIDevice.shared.orientation = .portrait
        app.buttons["close-camera"].tap()
        XCTAssertTrue(app.buttons["Camera"].waitForExistence(timeout: 5))
        app.buttons["Project actions"].tap()
        app.buttons["Rename project"].tap()
        let field = app.textFields["rename-project-field"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap()
        field.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: name.count) + name + " renamed")
        app.buttons["Save name"].tap()
        XCTAssertTrue(app.navigationBars[name + " renamed"].waitForExistence(timeout: 5))
        app.buttons["Project actions"].tap()
        app.buttons["Manage storage"].tap()
        XCTAssertTrue(app.staticTexts["No processing files to clean up."].waitForExistence(timeout: 5))
        app.buttons["Done"].tap()
        app.buttons["Project actions"].tap()
        app.buttons["Delete project"].tap()
        app.buttons["Delete project"].tap()
        app.buttons["Delete project and all local files"].tap()
        XCTAssertTrue(app.buttons["New capture"].waitForExistence(timeout: 5))
        XCTAssertFalse(app.staticTexts[name + " renamed"].exists)
    }

    func testProjectInfoLocationActions() {
        let app = XCUIApplication()
        app.launch()
        let name = "Index \(UUID().uuidString.prefix(6))"
        app.buttons["New capture"].tap()
        let field = app.alerts.textFields["Capture name"]
        field.tap()
        field.typeText(name)
        app.alerts.buttons["Create"].tap()
        XCTAssertTrue(app.staticTexts[name].waitForExistence(timeout: 5))
        app.staticTexts[name].tap()
        app.buttons["Project actions"].tap()
        app.buttons["Project info"].tap()
        XCTAssertTrue(app.staticTexts["With GPS"].waitForExistence(timeout: 5))
        app.buttons["Refresh index"].tap()
        XCTAssertTrue(app.staticTexts["Index refreshed"].waitForExistence(timeout: 5))
        app.buttons["Rebuild index"].tap()
        let confirm = app.buttons["Rebuild now"].firstMatch
        XCTAssertTrue(confirm.waitForExistence(timeout: 5))
        confirm.tap()
        XCTAssertTrue(app.staticTexts["Index rebuilt"].waitForExistence(timeout: 5))
        app.buttons["Done"].tap()
        XCTAssertTrue(app.buttons["Process"].waitForExistence(timeout: 5))
    }

    func testCaptureCreationAndPersistence() {
        let app = XCUIApplication()
        app.launch()
        let name = "Field \(UUID().uuidString.prefix(6))"
        app.buttons["New capture"].tap()
        let nameField = app.alerts.textFields["Capture name"]
        XCTAssertTrue(nameField.waitForExistence(timeout: 5))
        nameField.tap()
        nameField.typeText(name)
        app.alerts.buttons["Create"].tap()
        XCTAssertTrue(app.staticTexts[name].waitForExistence(timeout: 5))
        app.staticTexts[name].tap()
        XCTAssertTrue(app.buttons["Process"].waitForExistence(timeout: 5))
        XCTAssertFalse(app.staticTexts["0 photographs"].exists)
        XCTAssertFalse(app.buttons["capture-photo"].exists)
        app.tabBars.buttons["Photos"].tap()
        XCTAssertTrue(app.buttons["Send to Mac"].exists)
        XCTAssertFalse(app.buttons["Send to Mac"].isEnabled)
        XCTAssertFalse(app.staticTexts["0 photographs"].exists)
        XCTAssertTrue(app.staticTexts["No photographs"].waitForExistence(timeout: 5))
        for action in ["Camera", "Photo library", "import-from-dji", "Import from Mac"] {
            XCTAssertTrue(app.buttons[action].isHittable, action)
        }
        app.tabBars.buttons["Workflow"].tap()
        XCTAssertFalse(app.buttons["Send to Mac"].exists)
        app.tabBars.buttons["Map"].tap()
        let layers = app.buttons["map-layers"]
        XCTAssertTrue(layers.waitForExistence(timeout: 10))
        XCTAssertFalse(app.buttons["map-edit-polygon"].exists)
        XCTAssertFalse(app.buttons["follow-planned-track"].exists)
        XCTAssertFalse(app.buttons["Offline download"].exists)
        app.buttons["Project actions"].tap()
        app.buttons["Offline download"].tap()
        XCTAssertTrue(app.navigationBars["Offline download"].waitForExistence(timeout: 5))
        app.buttons["Done"].tap()
        layers.tap()
        let frustums = app.switches["map-frustum-settings"].firstMatch
        XCTAssertTrue(frustums.waitForExistence(timeout: 5))
        let initial = frustums.value as? String
        frustums.tap()
        XCTAssertNotEqual(frustums.value as? String, initial)
        app.buttons["Close map layers"].tap()
        layers.tap()
        XCTAssertTrue(frustums.waitForExistence(timeout: 5))
        XCTAssertNotEqual(frustums.value as? String, initial)
        app.buttons["Close map layers"].tap()
        app.tabBars.buttons["Workflow"].tap()
        app.terminate()
        app.launch()
        XCTAssertTrue(app.staticTexts[name].waitForExistence(timeout: 5))
    }

    func testSavedDesktopReviewWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        app.buttons["Saved results"].tap()
        let fixture = findRow(app, named: "Mobile review fixture")
        guard fixture.waitForExistence(timeout: 3) else { throw XCTSkip("Install the saved review fixture") }
        fixture.tap()
        let viewport = app.descendants(matching: .any).matching(identifier: "reconstruction-viewport").firstMatch
        XCTAssertTrue(viewport.waitForExistence(timeout: 10))
        XCTAssertGreaterThan(viewport.frame.height, app.frame.height * 0.7)
        XCTAssertFalse(app.segmentedControls["Drag mode"].exists)
        XCTAssertFalse(app.staticTexts["review-summary"].exists)
        for _ in 0..<3 {
            viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.3, dy: 0.4))
                .press(
                    forDuration: 0.05, thenDragTo: viewport.coordinate(withNormalizedOffset: CGVector(dx: 0.7, dy: 0.6))
                )
        }
        let rendered = XCTAttachment(screenshot: app.screenshot())
        rendered.name = "Full-screen model after repeated turntable drags"
        rendered.lifetime = .keepAlways
        add(rendered)
        app.buttons["Fit reconstruction"].tap()
        app.buttons["Visible layers"].tap()
        app.buttons["Model"].tap()
        app.buttons["Run information"].tap()
        XCTAssertTrue(app.staticTexts["review-summary"].waitForExistence(timeout: 5))
        app.swipeUp()
        app.switches["Only unregistered photos (1)"].tap()
        let unregistered = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "Unregistered photograph"))
            .firstMatch
        XCTAssertTrue(unregistered.waitForExistence(timeout: 5))
        unregistered.tap()
        XCTAssertTrue(app.staticTexts["No camera pose in this reconstruction"].waitForExistence(timeout: 5))
        app.buttons["close-review-photo"].tap()
        app.buttons["close-run-information"].tap()
        XCTAssertTrue(viewport.waitForExistence(timeout: 5))
    }

    func testCaptureMapWhenFixtureInstalled() throws {
        let app = XCUIApplication()
        app.launch()
        let fixture = findRow(app, named: "Map validation")
        guard fixture.waitForExistence(timeout: 3) else {
            throw XCTSkip("Install GPS test photographs to inspect the capture map.")
        }
        fixture.tap()
        app.tabBars.buttons["Map"].tap()
        XCTAssertTrue(app.buttons["map-layers"].waitForExistence(timeout: 10))
        let pin = app.descendants(matching: .any).matching(identifier: "Photo location").firstMatch
        if pin.waitForExistence(timeout: 3) {
            pin.tap()
            XCTAssertTrue(app.buttons["Photograph & metadata"].waitForExistence(timeout: 5))
        }
        let map = XCTAttachment(screenshot: app.screenshot())
        map.name = "Capture map with saved GPS photographs"
        map.lifetime = .keepAlways
        add(map)
    }

    private func toggle(_ section: String, in app: XCUIApplication) {
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", section + ",")).firstMatch.tap()
    }

    private func assertQuality(_ name: String, in app: XCUIApplication) {
        let quality = app.buttons["Quality, " + name]
        XCTAssertTrue(quality.waitForExistence(timeout: 5))
    }

    private func findRow(_ app: XCUIApplication, named name: String) -> XCUIElement {
        let row = app.staticTexts[name].firstMatch
        for _ in 0..<8 {
            if row.exists { break }
            app.swipeUp()
        }
        return row
    }
}
