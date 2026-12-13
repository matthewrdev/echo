import Charts
import Foundation
import SwiftUI
import UniformTypeIdentifiers

public struct QualityReportView: View {
    private let review: DesktopReview
    private let photoURL: ((String) -> URL?)?
    private let onPhoto: ((String) -> Void)?
    @State private var showingSettings = false
    @State private var showingUnregistered = false
    @State private var showingPhotos = false
    @State private var selected: String?
    @State private var pdf: URL?
    @State private var pdfDocument: QualityPDFDocument?
    @State private var saving = false
    @State private var exportError: String?
    @State private var exporting = false

    public init(review: DesktopReview, photoURL: ((String) -> URL?)? = nil, onPhoto: ((String) -> Void)? = nil) {
        self.review = review
        self.photoURL = photoURL
        self.onPhoto = onPhoto
    }

    public var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 12) {
                if let exportError { Text(exportError).foregroundStyle(.red) }
                ForEach(Array(QualityReportContent.sections(review).enumerated()), id: \.offset) { index, section in
                    DisclosureGroup(section.title) {
                        VStack(alignment: .leading, spacing: 8) {
                            ForEach(Array(section.rows.enumerated()), id: \.offset) { _, row in
                                HStack(alignment: .top) {
                                    Text(row.label).foregroundStyle(.secondary).frame(
                                        maxWidth: .infinity, alignment: .leading)
                                    Text(row.value).frame(maxWidth: .infinity, alignment: .leading).textSelection(
                                        .enabled)
                                }.font(.callout)
                                Divider()
                            }
                            if !section.note.isEmpty { Text(section.note).font(.caption).foregroundStyle(.secondary) }
                        }
                    }.padding(14)
                        .background(
                            Color.primary.opacity(index.isMultiple(of: 2) ? 0.04 : 0.08),
                            in: RoundedRectangle(cornerRadius: 12))
                    if index == 1 {
                        DisclosureGroup(
                            review.georeferenced && review.origin != nil
                                ? "Camera connections" : "Camera connections · local coordinates"
                        ) {
                            QualityConnectionDiagram(review: review, selected: $selected).frame(height: 280)
                            if let selected, let photo = review.quality?.photos.first(where: { $0.id == selected }) {
                                photoDetail(photo)
                            }
                        }.padding(14).background(Color.primary.opacity(0.06), in: RoundedRectangle(cornerRadius: 12))
                    }
                    if index == 2, let quality = review.quality {
                        DisclosureGroup("Reprojection error distribution") {
                            Chart(Array(quality.errorHistogram.enumerated()), id: \.offset) { index, count in
                                BarMark(
                                    x: .value("Residual", QualityReportContent.errorLabels[index]),
                                    y: .value("Observations", count))
                            }.frame(height: 190)
                            Text(quality.errorUnit).font(.caption).foregroundStyle(.secondary)
                        }.padding(14).background(Color.primary.opacity(0.06), in: RoundedRectangle(cornerRadius: 12))
                    }
                }
                if !unregistered.isEmpty {
                    Button("\(unregistered.count) unregistered photos", systemImage: "photo.on.rectangle") {
                        showingUnregistered = true
                    }.font(.callout).accessibilityIdentifier("quality-unregistered")
                }
                Button("Photo details", systemImage: "photo.on.rectangle") { showingPhotos = true }
                    .accessibilityIdentifier("quality-photos")
                if let survey = review.quality?.survey, !survey.points.isEmpty {
                    DisclosureGroup("Ground control and checkpoints") {
                        ForEach(survey.points) { point in
                            Text("\(point.id) · \(point.usedAsControl ? "Control" : "Checkpoint") · \(point.status)")
                            Text(
                                "E \(QualityReportContent.number(point.eastMetres)) / N \(QualityReportContent.number(point.northMetres)) / U \(QualityReportContent.number(point.upMetres)) m"
                            ).font(.caption)
                        }
                    }
                }
                if review.quality?.settingsJson != nil || review.processingSettings != nil {
                    Button("Saved processing settings", systemImage: "slider.horizontal.3") { showingSettings = true }
                        .accessibilityIdentifier("quality-settings")
                }
            }.padding(20).frame(maxWidth: 1000)
                .frame(maxWidth: .infinity)
        }.navigationTitle("Quality report")
            .toolbar {
                if exporting {
                    ProgressView()
                } else if let pdf {
                    Menu {
                        Button("Save PDF") { saving = true }
                        ShareLink("Share PDF", item: pdf)
                    } label: {
                        Label("Quality report PDF", systemImage: "doc")
                    }
                } else {
                    Button(action: export) { Label("Export PDF", systemImage: "doc") }
                }
            }
            .sheet(isPresented: $showingPhotos) {
                QualityPhotoGallery(
                    photos: review.photos, photoURL: photoURL, title: "Photo details",
                    statistics: review.quality?.photos ?? []
                )
                .presentationDetents([.medium, .large]).presentationDragIndicator(.visible)
            }
            .sheet(isPresented: $showingSettings) {
                SavedProcessingSettingsView(review: review)
                    .presentationDetents([.medium, .large]).presentationDragIndicator(.visible)
            }
            .sheet(isPresented: $showingUnregistered) {
                QualityPhotoGallery(photos: unregistered, photoURL: photoURL)
                    .presentationDetents([.medium, .large]).presentationDragIndicator(.visible)
            }
            .fileExporter(
                isPresented: $saving, document: pdfDocument, contentType: .pdf, defaultFilename: "Echo-quality-report"
            ) { result in
                if case .failure(let error) = result { exportError = error.localizedDescription }
            }
    }

    private var unregistered: [DesktopPhoto] {
        let ids = review.quality.map { Set($0.photos.filter { !$0.registered }.map(\.id)) }
        return review.photos.filter { ids?.contains($0.id) ?? !$0.placed }
    }

    private func photoDetail(_ photo: QualityPhotoStatistics) -> some View {
        VStack(alignment: .leading, spacing: 5) {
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
