import Foundation
import XCTest

@testable import EchoDesktop

final class ExclusionShapeTests: XCTestCase {
    func testCurrentAndLegacyShapeNamesDecodeAndEncodeCanonicalNames() throws {
        for shape in ExclusionShape.allCases {
            let legacy = shape.rawValue.prefix(1).uppercased() + shape.rawValue.dropFirst()
            for name in [shape.rawValue, legacy] {
                let data = try JSONEncoder().encode(name)
                XCTAssertEqual(try JSONDecoder().decode(ExclusionShape.self, from: data), shape)
            }
            let encoded = try JSONEncoder().encode(shape)
            XCTAssertEqual(try JSONDecoder().decode(String.self, from: encoded), shape.rawValue)
        }
    }

    func testUnsupportedShapesStillFailDecoding() {
        for value in [#""sphere""#, "0", "null"] {
            XCTAssertThrowsError(try JSONDecoder().decode(ExclusionShape.self, from: Data(value.utf8)))
        }
    }

    func testSavedProjectInspectionAndRunDecodeThroughCLI() async throws {
        let environment = ProcessInfo.processInfo.environment
        guard let path = environment["ECHO_TEST_OPEN_PROJECT"], let cli = environment["ECHO_TEST_CLI"] else {
            throw XCTSkip("Set ECHO_TEST_OPEN_PROJECT and ECHO_TEST_CLI to check a saved project")
        }
        let client = CLIProjectClient(cli: ProcessCLIClient(executable: URL(fileURLWithPath: cli)))
        let inspection = try await client.inspect(root: path, run: "latest")
        let run = try XCTUnwrap(inspection.run)
        XCTAssertFalse(inspection.project.images.isEmpty)
        XCTAssertFalse(run.artifacts.isEmpty)
        let saved = try await client.run(root: path, id: run.id)
        XCTAssertEqual(saved.snapshot.settings.exclusionRegions, run.snapshot.settings.exclusionRegions)
        let refreshed = try await client.inspect(root: path, run: "latest", cached: inspection)
        XCTAssertEqual(refreshed.project.id, inspection.project.id)
        XCTAssertEqual(refreshed.run?.id, run.id)
    }
}
