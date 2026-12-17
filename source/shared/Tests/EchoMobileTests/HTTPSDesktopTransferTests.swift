import AppKit
import EchoDiagnostics
import EchoMobile
import XCTest

final class HTTPSDesktopTransferTests: XCTestCase {
    private func verifyMetadataSync(_ client: HTTPSDesktopTransferClient, pairing: DesktopPairing) async throws {
        let first = try await client.sharedProject(pairing: pairing, changes: nil)
        var local = CaptureOutputs()
        local.accept(first, name: pairing.projectName)
        local.settings["featureLimit"] = .number(2300)
        var configuration = CaptureProcessingConfiguration()
        configuration.polygon = ProcessingPolygon(vertices: [
            ProcessingCoordinate(latitude: 1, longitude: 1),
            ProcessingCoordinate(latitude: 1, longitude: 2),
            ProcessingCoordinate(latitude: 2, longitude: 1),
        ])
        try local.add(name: "Offline boundary", configuration: configuration)
        var filter = SharedFilter(kind: "geographic")
        filter.polygonIds = try XCTUnwrap(local.active?.geoPolygonIds)
        let index = local.outputs.count - 1
        var exclusion = SharedFilter(kind: "excludeArea")
        exclusion.polygonMode = "cameraLocation"
        exclusion.imageSets = ["DJI", "Flight 2"]
        exclusion.bufferMetres = 3
        let boundary = """
            {"name":"Park","source":"Test survey","retrieved":"2026-11-30","rings":[[
                {"latitude":-36.7,"longitude":141.8},{"latitude":-36.71,"longitude":141.8},
                {"latitude":-36.71,"longitude":141.81}]]}
            """
        exclusion.boundary = try JSONDecoder().decode(BoundarySnapshot.self, from: Data(boundary.utf8))
        local.outputs[index].filters = [filter, exclusion]
        local.outputs[index].settings = first.settings
        local.outputs[index].settings?["faceLimit"] = .number(50000)
        let track = try PlannedTrack(
            name: "Trail",
            segments: [
                [
                    FlightCoordinate(latitude: 1, longitude: 1), FlightCoordinate(latitude: 1.001, longitude: 1.002),
                ]
            ])
        let merge = try SharedProjectMerge(local: local, remote: first, track: track)
        let saved = try await client.sharedProject(pairing: pairing, changes: merge.changes)
        XCTAssertEqual(saved.settings["featureLimit"], .number(2300))
        XCTAssertEqual(saved.outputs.last, local.active)
        let next = try await client.sharedProject(pairing: pairing, changes: nil)
        local.accept(saved, name: pairing.projectName)
        XCTAssertTrue(try SharedProjectMerge(local: local, remote: next, track: track).changes.isEmpty)
        XCTAssertEqual(next.track, track)
        var key = ""
        XCTAssertThrowsError(try SharedProjectMerge(local: local, remote: next, track: nil)) { error in
            key = (error as? SharedSettingsConflict)?.key ?? ""
        }
        let removal = try SharedProjectMerge(local: local, remote: next, track: nil, resolutions: [key: true])
        let removed = try await client.sharedProject(pairing: pairing, changes: removal.changes)
        XCTAssertNil(removed.track)
        XCTAssertEqual(next.outputs.last?.filters, [filter, exclusion])
        XCTAssertEqual(next.polygons.last?.vertices, configuration.polygon?.vertices)
    }

    func testRealReceiverAndCertificatePinning() async throws {
        guard let executable = ProcessInfo.processInfo.environment["ECHO_TEST_CLI"] else {
            throw XCTSkip("Set ECHO_TEST_CLI to the built Echo CLI to run the Swift-to-C# HTTPS integration test.")
        }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let initialize = Process()
        let fixtures = ProcessInfo.processInfo.environment["ECHO_TEST_FIXTURES"]
        initialize.executableURL = URL(fileURLWithPath: fixtures ?? executable)
        initialize.arguments =
            fixtures == nil
            ? ["project", "init", root.path, "--name", "Swift handoff test"]
            : ["--mobile-review-fixture", root.path]
        initialize.standardOutput = FileHandle.nullDevice
        try initialize.run()
        initialize.waitUntilExit()
        XCTAssertEqual(initialize.terminationStatus, 0)
        let receiver = Process()
        receiver.executableURL = URL(fileURLWithPath: executable)
        receiver.arguments = ["--project", root.path, "mobile", "receive", "--stdio"]
        let input = Pipe()
        let output = Pipe()
        receiver.standardInput = input
        receiver.standardOutput = output
        try receiver.run()
        defer {
            try? input.fileHandleForWriting.close()
            receiver.waitUntilExit()
        }
        var received = Data()
        while !received.contains(10) {
            let chunk = output.fileHandleForReading.availableData
            guard !chunk.isEmpty else {
                throw MobileError("Receiver exited before pairing.")
            }
            received.append(chunk)
        }
        let record = try JSONDecoder().decode(ReceiverRecord.self, from: received)
        let port = try XCTUnwrap(URL(string: record.addresses[0])?.port)
        let pairing = DesktopPairing(
            projectId: record.projectId, projectName: record.projectName, address: "https://127.0.0.1:\(port)",
            token: record.token, certificateSha256: record.certificateSha256)
        let logger = ConsoleEchoLogger(subsystem: "echo.tests")
        let client = HTTPSDesktopTransferClient(logger: logger)
        let project = try await client.project(pairing: pairing)
        XCTAssertEqual(project.id, record.projectId)
        for address in [record.addresses[0], "https://[::1]:\(port)"] {
            let advertised = DesktopPairing(
                projectId: record.projectId, projectName: record.projectName, address: address,
                token: record.token, certificateSha256: record.certificateSha256)
            let scanned = try JSONDecoder().decode(DesktopPairing.self, from: Data(try advertised.encoded().utf8))
            let verified = try await client.project(pairing: scanned)
            XCTAssertEqual(verified.id, record.projectId)
        }
        let alternate = DesktopPairing(
            projectId: record.projectId, projectName: record.projectName, address: "https://[::1]:\(port)",
            token: record.token, certificateSha256: record.certificateSha256,
            alternateAddresses: [pairing.address])
        let decoded = try DesktopPairing.decodeCode(alternate.encoded())
        let verified = try await client.connect(to: decoded)
        XCTAssertEqual(verified.address, alternate.address)
        let stale = DesktopPairing(
            projectId: record.projectId, projectName: record.projectName,
            address: "https://unreachable.invalid:\(port)",
            token: record.token, certificateSha256: record.certificateSha256,
            alternateAddresses: [alternate.address])
        let recovered = try await client.connect(to: stale)
        XCTAssertEqual(recovered.address, alternate.address)
        XCTAssertEqual(recovered.certificateSha256, record.certificateSha256)
        try await verifyMetadataSync(client, pairing: pairing)
        let image = root.appendingPathComponent("test.png")
        let bitmap = try XCTUnwrap(
            NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: 32, pixelsHigh: 32,
                bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                colorSpaceName: .deviceRGB, bytesPerRow: 128, bitsPerPixel: 32))
        bitmap.bitmapData?.initialize(repeating: 127, count: bitmap.bytesPerRow * bitmap.pixelsHigh)
        try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(to: image)
        let receipt = try await client.upload(file: image, captureSet: "Swift phone", pairing: pairing)
        let retry = try await client.upload(file: image, captureSet: "Swift phone", pairing: pairing)
        XCTAssertEqual(receipt.imageId, retry.imageId)
        let reviews = HTTPSDesktopReviewClient(logger: logger)
        let catalog = try await reviews.photos(pairing: pairing)
        XCTAssertEqual(catalog.projectId, project.id)
        let photo = try XCTUnwrap(catalog.photos.first { $0.id == receipt.imageId })
        XCTAssertTrue(photo.available)
        XCTAssertTrue(photo.sets.contains("Mobile Swift phone"))
        let original = try await reviews.original(photo: photo, pairing: pairing)
        XCTAssertEqual(original, try Data(contentsOf: image))
        XCTAssertThrowsError(try photo.verify(Data("corrupt".utf8)))
        let mobileLibrary = FileCaptureLibrary(root: root.appendingPathComponent("mobile-captures"), files: .default)
        let destination = try mobileLibrary.create(name: "Mac import")
        _ = try mobileLibrary.add(original, extension: photo.extension, to: destination)
        _ = try mobileLibrary.add(original, extension: photo.extension, to: destination)
        XCTAssertEqual(try mobileLibrary.photos(in: destination).count, 1)
        let runs = try await reviews.runs(pairing: pairing)
        if fixtures != nil {
            let run = try XCTUnwrap(runs.first)
            let review = try await reviews.review(run: run.id, pairing: pairing)
            XCTAssertEqual(review.cameras.count, 1)
            XCTAssertEqual(review.points.count, 20000)
            XCTAssertEqual(review.photos.filter { !$0.placed }.count, 1)
            let library = FileReviewLibrary(root: root.appendingPathComponent("phone-cache"), files: .default)
            let saved = try library.save(review)
            try await reviews.model(review: review, pairing: pairing, destination: saved.modelURL)
            let mesh = try MobileMeshReader().read(saved.modelURL)
            XCTAssertEqual(mesh.triangleCount, 6)
            let verifiedModel = try Data(contentsOf: saved.modelURL)
            let desktopModel = root.appendingPathComponent("artifacts/export/mobile/cliff.glb")
            var corruptModel = verifiedModel
            corruptModel[corruptModel.count - 1] ^= 1
            try corruptModel.write(to: desktopModel)
            do {
                try await reviews.model(review: review, pairing: pairing, destination: saved.modelURL)
                XCTFail("A changed model must not replace the verified offline copy")
            } catch { XCTAssertTrue(error is MobileError) }
            XCTAssertEqual(try Data(contentsOf: saved.modelURL), verifiedModel)
            try verifiedModel.write(to: desktopModel)
            let photo = try XCTUnwrap(review.photos.first)
            let thumbnail = try await reviews.thumbnail(run: run.id, photo: photo.id, pairing: pairing)
            XCTAssertNotNil(NSImage(data: thumbnail))
            XCTAssertEqual(try library.reviews().first?.review.runId, run.id)
            do {
                _ = try await reviews.review(run: "../escape", pairing: pairing)
                XCTFail("Path traversal must fail")
            } catch { XCTAssertTrue(error is MobileError) }
        } else {
            XCTAssertTrue(runs.isEmpty)
        }
        var files = [URL]()
        for index in 0..<9 {
            bitmap.bitmapData?[0] = UInt8(index)
            let file = root.appendingPathComponent("batch-\(index).png")
            try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(to: file)
            files.append(file)
        }
        let captureSet = "Hill + Valley & Creek"
        try await client.upload(files: files, captureSet: captureSet, pairing: pairing) { progress in
            XCTAssertEqual(progress.skipped, 0)
        }
        let afterBatch = try await reviews.photos(pairing: pairing)
        XCTAssertEqual(afterBatch.photos.filter { $0.sets.contains("Mobile " + captureSet) }.count, files.count)
        try await client.upload(files: files, captureSet: captureSet, pairing: pairing) { progress in
            XCTAssertEqual(progress.skipped, progress.confirmed)
        }
        let interrupted = Task {
            try await client.upload(files: files, captureSet: "Interrupted", pairing: pairing) { progress in
                if progress.confirmed == 1 { withUnsafeCurrentTask { $0?.cancel() } }
            }
        }
        do {
            try await interrupted.value
            XCTFail("A cancelled transfer must stop scheduling files")
        } catch is CancellationError {
            // The first four requests can finish after cancellation. Resume must handle any committed subset.
        }
        try await client.upload(files: files, captureSet: "Interrupted", pairing: pairing) { _ in }
        try await client.upload(files: files, captureSet: "Second set", pairing: pairing) { progress in
            XCTAssertEqual(progress.skipped, 0)
        }
        let regrouped = try await reviews.photos(pairing: pairing)
        XCTAssertEqual(regrouped.photos.count, afterBatch.photos.count)
        XCTAssertEqual(regrouped.photos.filter { $0.sets.contains("Mobile Interrupted") }.count, files.count)
        XCTAssertEqual(regrouped.photos.filter { $0.sets.contains("Mobile Second set") }.count, files.count)

        let untrusted = DesktopPairing(
            projectId: record.projectId, projectName: record.projectName, address: pairing.address, token: record.token,
            certificateSha256: String(repeating: "0", count: 64))
        do {
            _ = try await client.project(pairing: untrusted)
            XCTFail("A different certificate must never be accepted")
        } catch {
            XCTAssertTrue(error is URLError)
        }
        do {
            _ = try await reviews.runs(pairing: untrusted)
            XCTFail("Streamed reviews must reject a different certificate")
        } catch { XCTAssertTrue(error is URLError) }
    }
}
