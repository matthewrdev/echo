import Charts
import Foundation
import SwiftUI
import UniformTypeIdentifiers

public struct QualityReportView: View {
    private let review: DesktopReview
    private let onPhoto: ((String) -> Void)?
    @State private var selected: String?
    @State private var filter = "All"
    @State private var query = ""
    @State private var pdf: URL?
    @State private var pdfDocument: QualityPDFDocument?
    @State private var saving = false
    @State private var exportError: String?
    @State private var exporting = false

    public init(review: DesktopReview, onPhoto: ((String) -> Void)? = nil) {
        self.review = review
        self.onPhoto = onPhoto
    }

    private var photos: [QualityPhotoStatistics] {
        (review.quality?.photos ?? []).filter {
            (query.isEmpty || $0.name.localizedCaseInsensitiveContains(query))
                && (filter == "All" || (filter == "Unregistered" && !$0.registered)
                    || (filter == "High residual" && ($0.p95Error ?? 0) > 4))
        }.sorted { ($0.p95Error ?? -1) > ($1.p95Error ?? -1) }
    }

    public var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 22) {
                HStack {
                    VStack(alignment: .leading) {
                        Text("Echo Quality Report").font(.title.bold())
                        Text(review.projectName).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if let pdf {
                        Button("Save PDF") { saving = true }
                        ShareLink("Share PDF", item: pdf)
                    } else {
                        Button("Export PDF", action: export).disabled(exporting)
                    }
                    if exporting { ProgressView() }
                }
                if let exportError { Text(exportError).foregroundStyle(.red) }
                ForEach(Array(QualityReportContent.sections(review).enumerated()), id: \.offset) { index, section in
                    VStack(alignment: .leading, spacing: 8) {
                        Text(section.title).font(.headline)
                        ForEach(Array(section.rows.enumerated()), id: \.offset) { _, row in
                            HStack(alignment: .top) {
                                Text(row.label).foregroundStyle(.secondary).frame(
                                    maxWidth: .infinity, alignment: .leading)
                                Text(row.value).frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
                            }.font(.callout)
                            Divider()
                        }
                        Text(section.note).font(.caption).foregroundStyle(.secondary)
                    }
                    if index == 1 {
                        Text("Survey Data · Camera Connections").font(.headline)
                        QualityConnectionDiagram(review: review, selected: $selected).frame(height: 280)
                        Text(
                            "Top-down X/Z view. Blue: cameras; grey: sampled sparse geometry. Lines connect cameras sharing retained reconstructed points. This is not a dense surface-overlap map."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                        if let selected, let photo = review.quality?.photos.first(where: { $0.id == selected }) {
                            photoDetail(photo)
                        }
                    }
                    if index == 2, let quality = review.quality {
                        Text("Reprojection Error Distribution").font(.headline)
                        Chart(Array(quality.errorHistogram.enumerated()), id: \.offset) { index, count in
                            BarMark(
                                x: .value("Residual", QualityReportContent.errorLabels[index]),
                                y: .value("Observations", count))
                        }.frame(height: 190)
                        Text(quality.errorUnit).font(.caption).foregroundStyle(.secondary)
                    }
                }
                Text("Camera Models and Photo Details").font(.headline)
                TextField("Find a photograph", text: $query).textFieldStyle(.roundedBorder)
                Picker("Photographs", selection: $filter) {
                    ForEach(["All", "Unregistered", "High residual"], id: \.self) { Text($0) }
                }.pickerStyle(.segmented)
                if review.quality == nil {
                    Text("Detailed photo statistics were not retained in this result.").foregroundStyle(.secondary)
                }
                ForEach(photos) { photo in
                    DisclosureGroup(
                        isExpanded: Binding(get: { selected == photo.id }, set: { selected = $0 ? photo.id : nil })
                    ) {
                        photoDetail(photo)
                    } label: {
                        HStack {
                            Text(photo.name).lineLimit(2)
                            Spacer()
                            Text(
                                photo.registered ? "P95 " + QualityReportContent.number(photo.p95Error) : "Unregistered"
                            ).font(.caption)
                        }
                    }
                    Divider()
                }
                if let survey = review.quality?.survey, !survey.points.isEmpty {
                    Text("Ground Control and Checkpoint Details").font(.headline)
                    ForEach(survey.points) { point in
                        Text("\(point.id) · \(point.usedAsControl ? "Control" : "Checkpoint") · \(point.status)")
                        Text(
                            "E \(QualityReportContent.number(point.eastMetres)) / N \(QualityReportContent.number(point.northMetres)) / U \(QualityReportContent.number(point.upMetres)) m"
                        ).font(.caption)
                    }
                }
                if let settings = review.quality?.settingsJson {
                    DisclosureGroup("Saved processing settings") {
                        Text(settings).font(.system(.caption, design: .monospaced)).textSelection(.enabled)
                    }
                }
            }.padding(20).frame(maxWidth: 1000)
                .frame(maxWidth: .infinity)
        }.navigationTitle("Quality report")
            .fileExporter(
                isPresented: $saving, document: pdfDocument, contentType: .pdf, defaultFilename: "Echo-quality-report"
            ) { result in
                if case .failure(let error) = result { exportError = error.localizedDescription }
            }
    }

    private func photoDetail(_ photo: QualityPhotoStatistics) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(photo.name).font(.headline)
            Text("\(photo.camera) · \(photo.width) × \(photo.height)")
            Text(
                "\(photo.observations) observations · median \(QualityReportContent.number(photo.medianError)) · P95 \(QualityReportContent.number(photo.p95Error))"
            )
            Text("Detected features: \(photo.detectedFeatures.map(String.init) ?? "Not recorded")")
            Text(
                "Focal length: \(QualityReportContent.number(photo.initialFocalPixels)) → \(QualityReportContent.number(photo.refinedFocalPixels)) px"
            )
            Text(photo.calibrationSource).foregroundStyle(.secondary)
            if let onPhoto { Button("Open photograph") { onPhoto(photo.id) } }
        }.font(.caption).padding(.vertical, 5)
    }

    private func export() {
        exporting = true
        exportError = nil
        let review = review
        Task {
            do {
                let result = try await Task.detached {
                    let data = try QualityReportPDF().render(review)
                    let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
                        "EchoQualityReports", isDirectory: true)
                    try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
                    let url = directory.appendingPathComponent("Echo-quality-" + UUID().uuidString + ".pdf")
                    try data.write(to: url, options: .atomic)
                    return url
                }.value
                pdf = result
                pdfDocument = QualityPDFDocument(data: try Data(contentsOf: result))
            } catch { exportError = error.localizedDescription }
            exporting = false
        }
    }
}
