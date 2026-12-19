import EchoMobile
import Foundation
import PDFKit
import XCTest

final class QualityReportTests: XCTestCase {
    func testPreviewWithoutQualityExportsSearchablePDFWithUnavailableMeasurements() throws {
        let review = try JSONDecoder().decode(
            DesktopReview.self,
            from: Data(
                """
                {"version":1,"projectId":"p","projectName":"Field preview","runId":"preview-run","frame":"local","georeferenced":false,"cameras":[],"points":[],"photos":[],"modelBytes":0}
                """.utf8))
        let sections = QualityReportContent.sections(review)
        XCTAssertTrue(
            sections.flatMap(\.rows).contains {
                $0.label == "Independent horizontal RMSE" && $0.value == "Not available"
            })
        let pdf = try XCTUnwrap(PDFDocument(data: QualityReportPDF().render(review)))
        XCTAssertGreaterThanOrEqual(pdf.pageCount, 5)
        let text = (0..<pdf.pageCount).compactMap { pdf.page(at: $0)?.string }.joined(separator: "\n")
        XCTAssertTrue(text.contains("preview-run"))
        XCTAssertTrue(text.contains("Reconstruction Details"))
        XCTAssertTrue(text.contains("Not available"))
    }

    func testRealEngineReportContractAndPDF() throws {
        guard let path = ProcessInfo.processInfo.environment["ECHO_QUALITY_REPORT_JSON"] else {
            throw XCTSkip("Provide the CLI-generated report fixture")
        }
        let review = try JSONDecoder().decode(DesktopReview.self, from: Data(contentsOf: URL(fileURLWithPath: path)))
        try review.validate()
        let quality = try XCTUnwrap(review.quality)
        XCTAssertEqual(quality.errorHistogram.count, 9)
        XCTAssertEqual(quality.errorHistogram.reduce(0, +), quality.evaluatedObservations)
        let data = try QualityReportPDF().render(review)
        let pdf = try XCTUnwrap(PDFDocument(data: data))
        XCTAssertGreaterThanOrEqual(pdf.pageCount, 5)
        let text = (0..<pdf.pageCount).compactMap { pdf.page(at: $0)?.string }.joined(separator: "\n")
        XCTAssertTrue(text.contains(review.runId))
        XCTAssertTrue(text.contains("Camera Models and Photo Details"))
        XCTAssertFalse(text.contains("nan"))
        for index in 0..<pdf.pageCount {
            XCTAssertTrue(pdf.page(at: index)?.string?.contains("ECHO / QUALITY REPORT") == true)
        }
        if let output = ProcessInfo.processInfo.environment["ECHO_QUALITY_REPORT_PDF"] {
            try data.write(to: URL(fileURLWithPath: output), options: .atomic)
        }
    }
}
